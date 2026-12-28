using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// The radio's own per-slice recorder, as ONE surface behind every door
/// (#787, Tape Deck track 2). What these hold that round 8's tests did not:
/// each slice has its own recorder, a slice that is not the active one can be
/// recorded, record and play on one slice exclude each other, a recording
/// started anywhere can be stopped, keying stops playback, the two-minute
/// warning belongs to the surface, and a door stops only what it started.
/// </summary>
/// <remarks>
/// What these cannot see: the radio itself. The vendor fixture echoes each
/// command as status and replies OK; whether a 6300 really keeps two slices'
/// recordings apart, or records two slices at once, is a bench question and is
/// in the track report's bench steps.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class SliceRecorderSurfaceTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(SliceRecorderSurfaceTests));
    public void Dispose() => _scope.Dispose();

    private static string Text(string key, string letter) => Lexicon.Get(key, ("letter", letter));

    // ── Under tune, at the sink (#860) ──────────────────────────────────

    [Fact]
    public async Task A_tune_asked_for_before_the_press_stops_record_at_the_sink()
    {
        using var c = new RadioCase();
        c.F.Rig.TxTune = true;              // queued: nothing has run it
        var outcome = await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice));
        Assert.False(outcome.Success);
        Assert.Equal(Lexicon.Get("audio.tune.turn_off_first"), outcome.Message);
        Assert.Equal(RecorderCue.TuneRefused, outcome.Cue);
        Assert.DoesNotContain("slice set 1 record=1", c.F.Vendor.Transport.Commands);
    }

    [Fact]
    public async Task A_tune_during_the_wait_for_the_playback_to_stop_stops_record_at_the_sink()
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("slice 1 play=0");
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        var respond = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command == "slice set 1 play=0") c.F.Rig.TxTune = true;
            respond(command);
        };
        var outcome = await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice));
        Assert.Contains("slice set 1 play=0", c.F.Vendor.Transport.Commands);   // the wait really happened
        Assert.False(outcome.Success);
        Assert.DoesNotContain("slice set 1 record=1", c.F.Vendor.Transport.Commands);
    }

    [Fact]
    public async Task A_tune_after_the_record_was_queued_stops_it_in_the_queue_and_says_why()
    {
        using var c = new RadioCase();
        var pending = c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice);
        c.F.Rig.TxTune = true;              // after the method's own read, before the queue runs
        var outcome = await c.Pump(pending);
        Assert.False(outcome.Success);
        Assert.Equal(Lexicon.Get("audio.tune.turn_off_first"), outcome.Message);
        Assert.DoesNotContain("slice set 1 record=1", c.F.Vendor.Transport.Commands);
    }

    [Fact]
    public async Task With_no_tune_record_goes_out_and_stopping_is_never_refused()
    {
        using var c = new RadioCase();
        Assert.True((await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.Contains("slice set 1 record=1", c.F.Vendor.Transport.Commands);   // the positive control
        c.F.Rig.TxTune = true;
        Assert.True((await c.Pump(c.F.Rig.StopSliceRecordAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.Contains("slice set 1 record=0", c.F.Vendor.Transport.Commands);
    }

    private static async Task<int> Settle() { await Task.Delay(50); return 0; }

    [Fact]
    public async Task A_playback_started_under_tune_ends_when_tune_ends_though_the_radio_stays_keyed()
    {
        using var c = new RadioCase();
        OwnTransmission(c);
        c.F.Rig.TxTune = true;
        await c.Pump(Settle());
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.Contains("slice set 1 play=1", c.F.Vendor.Transport.Commands);

        c.F.Rig.TxTune = false;             // no transmit edge: the radio is still keyed
        Assert.True(c.F.Rig.Transmit);
        Assert.True(await c.Pump(WaitUntil(() => c.F.Vendor.Transport.Commands.Contains("slice set 1 play=0"))));
    }

    [Fact]
    public async Task A_delayed_tune_stop_does_nothing_to_a_newer_playback_on_the_same_key()
    {
        using var c = new RadioCase();
        OwnTransmission(c);
        c.F.Rig.TxTune = true;
        await c.Pump(Settle());
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);

        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var states = (System.Collections.IDictionary)typeof(FlexBase).GetField("_sliceRecorders", Flags)!.GetValue(c.F.Rig)!;
        object state = states.Values.Cast<object>().Single();
        var intentField = state.GetType().GetField("Intent", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        object underTune = intentField.GetValue(state)!;
        long generation = (long)underTune.GetType().GetProperty("Generation")!.GetValue(underTune)!;

        // The first stop lands: tune off, the radio still keyed.
        c.F.Rig.TxTune = false;
        Assert.True(await c.Pump(WaitUntil(() => c.F.Vendor.Transport.Commands.Contains("slice set 1 play=0"))));
        Assert.True(await c.Pump(WaitUntil(() => !c.F.Rig.IsSlicePlaying(SliceRecorderTarget.ActiveSlice))));

        // A fresh ordinary play on the same key: no transmit edge, so the same generation.
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        object newer = intentField.GetValue(state)!;
        Assert.NotSame(underTune, newer);
        Assert.Equal(generation, (long)newer.GetType().GetProperty("Generation")!.GetValue(newer)!);
        int stopsBefore = c.F.Vendor.Transport.Commands.Count(x => x == "slice set 1 play=0");

        // The second stop, queued behind the first and now out of date.
        var stop = typeof(FlexBase).GetMethod("StopPlayingForTransmitAsync", Flags)!;
        await c.Pump(Stale((Task)stop.Invoke(c.F.Rig, new object[] { state, long.MaxValue, underTune })!));

        Assert.Equal(stopsBefore, c.F.Vendor.Transport.Commands.Count(x => x == "slice set 1 play=0"));
        Assert.True(c.F.Rig.IsSlicePlaying(SliceRecorderTarget.ActiveSlice));
    }

    private static async Task<int> Stale(Task stop) { await stop; return 0; }

    [Fact]
    public async Task A_playback_started_on_a_real_key_is_not_touched_by_a_tune_falling()
    {
        using var c = new RadioCase();
        OwnTransmission(c);
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        c.F.Rig.TxTune = true;
        await c.Pump(Settle());
        c.F.Rig.TxTune = false;
        await c.Pump(Settle());
        Assert.DoesNotContain("slice set 1 play=0", c.F.Vendor.Transport.Commands);
    }

    [Fact]
    public async Task A_slice_you_are_not_listening_to_can_be_recorded_by_its_letter()
    {
        using var c = new RadioCase();
        c.Add(0, 7.1); // slice A, not active; the active slice is B
        var outcome = await c.Pump(c.F.Rig.ToggleSliceRecordAsync(SliceRecorderTarget.Letter('A')));
        Assert.True(outcome.Success, outcome.Message);
        Assert.Equal(Text("audio.recorder.recording", "A"), outcome.Message);
        Assert.Contains("slice set 0 record=1", c.F.Vendor.Transport.Commands);
        Assert.DoesNotContain("slice set 1 record=1", c.F.Vendor.Transport.Commands);
        Assert.True(c.F.Rig.IsSliceRecording(SliceRecorderTarget.Letter('A')));
        Assert.False(c.F.Rig.IsSliceRecording(SliceRecorderTarget.ActiveSlice));
        Assert.Equal(Speech.SpeechSubject.SliceRecorder("A"), outcome.Subject);
    }

    [Fact]
    public async Task Recording_one_slice_leaves_another_slice_playing()
    {
        using var c = new RadioCase();
        c.Add(0, 7.1);
        c.F.Vendor.Status("slice 0 play=0"); // slice A holds a recording
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.Letter('A')))).Success);
        Assert.True((await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.Contains("slice set 1 record=1", c.F.Vendor.Transport.Commands);
        Assert.DoesNotContain("slice set 0 play=0", c.F.Vendor.Transport.Commands);
        Assert.True(c.F.Rig.IsSlicePlaying(SliceRecorderTarget.Letter('A')));
    }

    [Fact]
    public async Task Play_on_a_recording_slice_stops_the_recording_first_and_then_plays_it()
    {
        using var c = new RadioCase();
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            c.Respond(command);
            // The radio reports the buffer playable once a recording stops.
            if (command == "slice set 1 record=0") c.F.Vendor.Status("slice 1 play=0");
        };
        c.F.Vendor.Status("slice 1 play=disabled"); // empty until the recording stops
        Assert.True((await c.Pump(c.F.Rig.ToggleSliceRecordAsync(SliceRecorderTarget.ActiveSlice))).Success);
        var played = await c.Pump(c.F.Rig.ToggleSlicePlayAsync(SliceRecorderTarget.ActiveSlice));
        Assert.True(played.Success, played.Message);
        Assert.Equal(Text("audio.recorder.playing", "B"), played.Message);
        var commands = c.F.Vendor.Transport.Commands.ToList();
        int stop = commands.IndexOf("slice set 1 record=0");
        int play = commands.IndexOf("slice set 1 play=1");
        Assert.True(stop >= 0 && play > stop, string.Join(" | ", commands));
        Assert.False(c.F.Rig.IsSliceRecording(SliceRecorderTarget.ActiveSlice));
    }

    [Fact]
    public async Task Record_on_a_playing_slice_stops_the_playback_first()
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("slice 1 play=0");
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.True((await c.Pump(c.F.Rig.ToggleSliceRecordAsync(SliceRecorderTarget.ActiveSlice))).Success);
        var commands = c.F.Vendor.Transport.Commands.ToList();
        int stop = commands.IndexOf("slice set 1 play=0");
        int record = commands.IndexOf("slice set 1 record=1");
        Assert.True(stop >= 0 && record > stop, string.Join(" | ", commands));
        Assert.False(c.F.Rig.IsSlicePlaying(SliceRecorderTarget.ActiveSlice));
    }

    [Fact]
    public async Task A_recording_started_somewhere_else_can_still_be_stopped()
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("slice 1 record=1"); // the front panel, an earlier session, a crash
        Assert.True(c.F.Rig.IsSliceRecording(SliceRecorderTarget.ActiveSlice));
        var outcome = await c.Pump(c.F.Rig.ToggleSliceRecordAsync(SliceRecorderTarget.ActiveSlice));
        Assert.True(outcome.Success, outcome.Message);
        Assert.Equal(Text("audio.recorder.recording_stopped", "B"), outcome.Message);
        Assert.Contains("slice set 1 record=0", c.F.Vendor.Transport.Commands);
        Assert.DoesNotContain("slice set 1 record=1", c.F.Vendor.Transport.Commands);
    }

    [Fact]
    public async Task Starting_a_recording_that_is_already_running_does_not_rearm_it()
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("slice 1 record=1");
        var outcome = await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice));
        Assert.True(outcome.Success);
        Assert.True(outcome.AlreadyInState);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.StartsWith("slice set 1 record=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Local_play_stops_on_a_transmit_edge()
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("slice 1 play=0");
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.StartsWith("xmit", StringComparison.Ordinal));
        var handler = (Delegate?)typeof(FlexBase).GetField("TransmitChange", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.F.Rig);
        Assert.NotNull(handler);
        handler!.DynamicInvoke(c.F.Rig, true);
        await c.Pump(WaitUntil(() => c.F.Vendor.Transport.Commands.Contains("slice set 1 play=0")));
        Assert.Contains("slice set 1 play=0", c.F.Vendor.Transport.Commands);
        Assert.False(c.F.Rig.IsSlicePlaying(SliceRecorderTarget.ActiveSlice));
    }

    private static void Key(RadioCase c, bool keyed)
    {
        Field(c.F.Vendor.Radio, "_mox", keyed);
        typeof(FlexBase).GetMethod("noteRadioMox", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(c.F.Rig, new object[] { keyed });
    }

    private static void VoxRadio(RadioCase c)
    {
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            c.Respond(command);
            if (command.EndsWith(" play=1") && c.F.Vendor.Radio.SimpleVOXEnable) Key(c, true);
        };
    }

    private static void OwnTransmission(RadioCase c)
    {
        c.F.Rig.CanTransmit = true;
        c.F.Rig.SlicePlaybackTransmitAllowed = () => true;
        Property(c.F.Vendor.Radio, "TXClientHandle", c.F.Vendor.Radio.ClientHandle);
        c.F.Vendor.Status("slice 1 play=0");
        Key(c, true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Direct_play_cannot_join_a_check_even_if_it_starts_at_the_write(bool late)
    {
        using var c = new RadioCase();
        OwnTransmission(c);
        var radio = c.F.Vendor.Radio;
        CheckPowerClaim? claim = null;
        void Hold() => claim ??= new CheckPowerClaim(c.F.Rig, radio, radio.CurrentCommandConnection, "play test");
        if (!late) Hold();
        else c.F.Vendor.Transport.BeforeTheBytes = line => { if (line.EndsWith(" play=1")) Hold(); };
        try
        {
            var result = await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice));
            Assert.NotNull(claim);
            Assert.False(result.Success);
            Assert.DoesNotContain("slice set 1 play=1", c.F.Vendor.Transport.Commands);
            Assert.DoesNotContain("slice set 1 play=0", c.F.Vendor.Transport.Commands);
        }
        finally { claim?.Close(); }
    }

    [Fact]
    public async Task Cw_break_in_is_paused_for_local_play_and_restored_after_stop()
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("slice 1 mode=CW play=0");
        Field(c.F.Vendor.Radio, "_cwBreakIn", true);
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            c.Respond(command);
            if (command == "cw break_in 0") c.F.Vendor.Status("transmit break_in=0");
        };
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.False(c.F.Vendor.Radio.CWBreakIn);
        Assert.True((await c.Pump(c.F.Rig.StopSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        await c.Pump(WaitUntil(() => c.F.Vendor.Radio.CWBreakIn));
        Assert.True(c.F.Vendor.Radio.CWBreakIn);
    }

    [Theory]
    [InlineData("safety")]
    [InlineData("owner")]
    [InlineData("unkey")]
    public async Task An_on_air_play_cannot_survive_a_stop_or_resume_in_the_next_transmission(string reason)
    {
        using var c = new RadioCase();
        OwnTransmission(c);
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        if (reason == "safety") TransmitKillSwitch.DisarmSources(c.F.Rig);
        else if (reason == "owner") Property(c.F.Vendor.Radio, "TXClientHandle", (uint)123);
        else Key(c, false);
        Assert.True(await c.Pump(WaitUntil(() => c.F.Vendor.Transport.Commands.Contains("slice set 1 play=0"))));
        Key(c, false);
        Key(c, true);
        Assert.False(c.F.Rig.IsSlicePlaying(SliceRecorderTarget.ActiveSlice));
        Assert.Single(c.F.Vendor.Transport.Commands.Where(x => x == "slice set 1 play=1"));
    }

    /// <summary>
    /// The emergency drop over a recording playing on the air: stopping the
    /// playback is the key drop's first step, and with the recorder's gate free
    /// it runs on the dropping thread up to its first real wait. Its trace line
    /// sat in that stretch, so a blocked trace listener held the drop with no
    /// unkey asked. Now the key's off and the tune's off are both asked while
    /// the listener is blocked for the dropping thread, and the playback's own
    /// stop still goes out.
    /// </summary>
    [Fact]
    public async Task An_emergency_drop_during_an_on_air_play_asks_both_offs_while_the_trace_listener_is_blocked()
    {
        using var c = new RadioCase();
        OwnTransmission(c);
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.True(c.F.Rig.IsSlicePlaying(SliceRecorderTarget.ActiveSlice));   // positive control: it plays on the air

        bool onWas = JJTrace.Tracing.On;
        var levelWas = JJTrace.Tracing.TheSwitch.Level;
        JJTrace.Tracing.On = true;
        JJTrace.Tracing.TheSwitch.Level = System.Diagnostics.TraceLevel.Verbose;
        var listener = new BlockingTraceListener();
        System.Diagnostics.Trace.Listeners.Add(listener);
        try
        {
            // Positive control: the listener really holds a direct line from the thread it watches.
            var control = new Thread(() => JJTrace.Tracing.TraceLine("SliceRecorderSurfaceTests: control", System.Diagnostics.TraceLevel.Info)) { IsBackground = true };
            listener.Watch(control);
            control.Start();
            Assert.True(listener.WaitEntered(TimeSpan.FromSeconds(10)), "positive control: the listener saw the direct line");
            Assert.False(control.Join(200), "positive control: the direct line is held by the listener");
            listener.Release();
            Assert.True(control.Join(TimeSpan.FromSeconds(10)));
            listener.Reset();

            long releasesBefore = c.F.Rig.KeyReleasesAsked;
            int queuedBefore = c.F.Rig.q.Count;
            var dropper = new Thread(() =>
            {
                TransmitKillSwitch.DropCarrier(c.F.Rig, TransmitKillSwitch.Carrier.Mox);
                TransmitKillSwitch.DropCarrier(c.F.Rig, TransmitKillSwitch.Carrier.Tune);
            }) { IsBackground = true };
            listener.Watch(dropper);
            dropper.Start();
            bool returned = dropper.Join(TimeSpan.FromSeconds(2));
            long released = c.F.Rig.KeyReleasesAsked - releasesBefore;
            int queued = c.F.Rig.q.Count - queuedBefore;
            bool entered = listener.Entered;
            listener.Release();
            Assert.True(dropper.Join(TimeSpan.FromSeconds(10)), "the drop never finished after the listener let go");

            Assert.True(returned, "the drop waited on the trace listener");
            Assert.False(entered, "the dropping thread reached the trace listener");
            Assert.Equal(1, released);   // the key's off
            Assert.Equal(3, queued);     // the playback's stop, the key's off and the tune's off
        }
        finally
        {
            listener.Release();
            System.Diagnostics.Trace.Listeners.Remove(listener);
            listener.Dispose();
            JJTrace.Tracing.On = onWas;
            JJTrace.Tracing.TheSwitch.Level = levelWas;
        }
        // And the playback's own stop still reaches the radio.
        Assert.True(await c.Pump(WaitUntil(() => c.F.Vendor.Transport.Commands.Contains("slice set 1 play=0"))));
    }

    /// <summary>
    /// #1470, repair round 3: the wait a DIFFERENT thread holds. An emergency
    /// drop used to wait at the recorder dictionary's lock in
    /// <c>CancelSlicePlayback</c> with neither unkey asked while the radio's
    /// status thread held it over a stalled trace line (measured by both
    /// rechecks at <c>f0c5d7b7</c>). The drop now finds its playback from a list
    /// no other thread can hold. No line is waited for under that lock any more
    /// (#1486), so a thread of this test holds it.
    /// </summary>
    [Fact]
    public async Task An_emergency_drop_asks_both_offs_while_another_thread_holds_the_recorder_lock()
    {
        using var c = new RadioCase();
        c.F.Rig.AttachSliceRecorderStatus(c.F.Vendor.Radio);
        OwnTransmission(c);
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.True(c.F.Rig.IsSlicePlaying(SliceRecorderTarget.ActiveSlice));   // positive control: it plays on the air
        object recorders = typeof(FlexBase).GetField("_sliceRecorders", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.F.Rig)!;

        using var held = new ManualResetEventSlim(false);
        using var letGo = new ManualResetEventSlim(false);
        Thread? holder = null, dropper = null;
        try
        {
            holder = new Thread(() => { lock (recorders) { held.Set(); letGo.Wait(TimeSpan.FromSeconds(30)); } }) { IsBackground = true };
            holder.Start();
            Assert.True(held.Wait(TimeSpan.FromSeconds(10)), "positive control: the holder took the recorder lock");
            bool lockFree = Monitor.TryEnter(recorders);
            if (lockFree) Monitor.Exit(recorders);
            Assert.False(lockFree, "positive control: another thread holds the recorder lock the old drop took");

            long releasesBefore = c.F.Rig.KeyReleasesAsked;
            int queuedBefore = c.F.Rig.q.Count;
            dropper = new Thread(() =>
            {
                TransmitKillSwitch.DropCarrier(c.F.Rig, TransmitKillSwitch.Carrier.Mox);
                TransmitKillSwitch.DropCarrier(c.F.Rig, TransmitKillSwitch.Carrier.Tune);
            }) { IsBackground = true };
            dropper.Start();
            bool returned = dropper.Join(TimeSpan.FromSeconds(2));
            long released = c.F.Rig.KeyReleasesAsked - releasesBefore;
            int queued = c.F.Rig.q.Count - queuedBefore;
            bool stillHeld = holder.IsAlive;
            letGo.Set();
            Assert.True(holder.Join(TimeSpan.FromSeconds(10)));
            Assert.True(dropper.Join(TimeSpan.FromSeconds(10)), "the drop never finished after the lock was let go");

            Assert.True(stillHeld, "the lock was let go before the drop was measured, so this proves nothing");
            Assert.True(returned, "the drop waited on the recorder lock");
            Assert.Equal(1, released);   // the key's off
            Assert.Equal(3, queued);     // the playback's stop, the key's off and the tune's off
        }
        finally
        {
            letGo.Set();
            holder?.Join(TimeSpan.FromSeconds(10));
            dropper?.Join(TimeSpan.FromSeconds(10));
        }
        Assert.True(await c.Pump(WaitUntil(() => c.F.Vendor.Transport.Commands.Contains("slice set 1 play=0"))));
    }

    /// <summary>
    /// #1486: the drop's first item stops the playback, and its command takes the
    /// recorder's lock on the worker. The radio's record_time report takes that
    /// lock on the status thread and writes a line inside it. Both offs are at
    /// the bytes with that thread's log still stalled.
    /// </summary>
    [Fact]
    public async Task Both_emergency_offs_are_written_while_a_record_time_report_with_the_log_stalled_takes_the_recorder_lock()
    {
        using var c = new RadioCase();
        c.F.Rig.AttachSliceRecorderStatus(c.F.Vendor.Radio);
        OwnTransmission(c);
        c.F.Rig.TxTune = true;
        await c.Pump(Settle());
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.True(c.F.Rig.IsSlicePlaying(SliceRecorderTarget.ActiveSlice));   // positive control: it plays on the air
        var recorders = (System.Collections.IDictionary)typeof(FlexBase).GetField("_sliceRecorders", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.F.Rig)!;
        int before = c.F.Vendor.Transport.Commands.Count();          // only the commands from here on: the stop's own

        bool onWas = JJTrace.Tracing.On;
        var levelWas = JJTrace.Tracing.TheSwitch.Level;
        var probeWas = JJTrace.Tracing.DeferredLineProbeForTests;
        JJTrace.Tracing.On = true;
        JJTrace.Tracing.TheSwitch.Level = System.Diagnostics.TraceLevel.Verbose;
        bool? underTheLock = null;
        JJTrace.Tracing.DeferredLineProbeForTests = s => { if (s.Contains("record_time=12.5")) underTheLock ??= Monitor.IsEntered(recorders); };
        try
        {
            string[] written = QueuedCommandTraceTests.WhileTheLogIsStalled(() => c.F.Vendor.Status("slice 1 record_time=12.5"), () =>
            {
                TransmitKillSwitch.DropCarrier(c.F.Rig, TransmitKillSwitch.Carrier.Mox);
                TransmitKillSwitch.DropCarrier(c.F.Rig, TransmitKillSwitch.Carrier.Tune);
                var worker = new Thread(() => { while (c.F.Rig.q.Count > 0) c.F.Rig.RunQueuedItem(c.F.Rig.q.Dequeue()); }) { IsBackground = true };
                worker.Start();
                worker.Join(TimeSpan.FromSeconds(2));
                return c.F.Vendor.Transport.Commands.Skip(before).Where(x => x is "slice set 1 play=0" or "xmit 0" or "transmit tune 0").ToArray();
            }, out _);
            Assert.Equal(new[] { "slice set 1 play=0", "xmit 0", "transmit tune 0" }, written);
            Assert.True(underTheLock, "control: that line is written holding the recorder's lock");
        }
        finally
        {
            JJTrace.Tracing.DeferredLineProbeForTests = probeWas;
            JJTrace.Tracing.On = onWas;
            JJTrace.Tracing.TheSwitch.Level = levelWas;
        }
    }

    /// <summary>The same lock, held by the radio's report that a playback ended: what it gives back there writes a line.</summary>
    [Fact]
    public async Task What_a_playbacks_end_gives_back_never_holds_the_recorder_lock_on_the_log()
    {
        using var c = new RadioCase();
        OwnTransmission(c);
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        var recorders = (System.Collections.IDictionary)typeof(FlexBase).GetField("_sliceRecorders", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.F.Rig)!;
        object state = recorders.Values.Cast<object>().Single();
        var monitor = state.GetType().GetField("PlaybackMonitor", BindingFlags.Instance | BindingFlags.NonPublic)!;
        monitor.SetValue(state, new WritesALine());

        bool onWas = JJTrace.Tracing.On;
        var levelWas = JJTrace.Tracing.TheSwitch.Level;
        JJTrace.Tracing.On = true;
        JJTrace.Tracing.TheSwitch.Level = System.Diagnostics.TraceLevel.Verbose;
        try
        {
            bool free = QueuedCommandTraceTests.WhileTheLogIsStalled(() => c.F.Vendor.Status("slice 1 play=0"), () =>
            {
                bool got = Monitor.TryEnter(recorders);
                if (got) Monitor.Exit(recorders);
                return got;
            }, out _);
            Assert.Null(monitor.GetValue(state));                    // control: it was given back
            Assert.True(free, "the status thread holds the recorder lock and waits on the log");
        }
        finally
        {
            JJTrace.Tracing.On = onWas;
            JJTrace.Tracing.TheSwitch.Level = levelWas;
        }
    }

    private sealed class WritesALine : IDisposable
    {
        public void Dispose() => JJTrace.Tracing.TraceLine("a monitor's own line", System.Diagnostics.TraceLevel.Info);
    }

    /// <summary>
    /// #1470, repair round 3: a playback asked for but neither playing nor
    /// reported (its intent set, the radio's play off) is let go on the
    /// drop's own thread, before its unkey, and used to give back its
    /// on-air monitor there; that put-back can write a trace line. With the
    /// monitor's give-back stalled, both offs are still asked.
    /// </summary>
    [Fact]
    public async Task An_emergency_drop_asks_both_offs_while_a_stopped_playbacks_monitor_give_back_is_stalled()
    {
        using var c = new RadioCase();
        OwnTransmission(c);
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        var dictionary = (System.Collections.IDictionary)typeof(FlexBase).GetField("_sliceRecorders", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.F.Rig)!;
        object state = dictionary.Values.Cast<object>().Single();
        var stateType = state.GetType();
        Assert.NotNull(stateType.GetField("Intent", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(state));   // positive control: a playback is intended
        // Neither playing by our account nor by the radio's: the early road.
        stateType.GetField("Playing", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(state, false);
        Field(c.Tx, "_playOn", false);
        var monitor = new StalledGiveBack();
        stateType.GetField("PlaybackMonitor", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(state, monitor);

        long releasesBefore = c.F.Rig.KeyReleasesAsked;
        int queuedBefore = c.F.Rig.q.Count;
        var dropper = new Thread(() =>
        {
            TransmitKillSwitch.DropCarrier(c.F.Rig, TransmitKillSwitch.Carrier.Mox);
            TransmitKillSwitch.DropCarrier(c.F.Rig, TransmitKillSwitch.Carrier.Tune);
        }) { IsBackground = true };
        try
        {
            dropper.Start();
            bool returned = dropper.Join(TimeSpan.FromSeconds(2));
            long released = c.F.Rig.KeyReleasesAsked - releasesBefore;
            int queued = c.F.Rig.q.Count - queuedBefore;
            bool entered = monitor.Entered.Wait(TimeSpan.FromSeconds(5));
            bool onTheDropper = monitor.Thread == dropper.ManagedThreadId;
            monitor.Release();
            Assert.True(dropper.Join(TimeSpan.FromSeconds(10)), "the drop never finished after the give-back let go");

            Assert.True(entered, "positive control: the stopped playback's monitor was given back");
            Assert.False(onTheDropper, "the monitor was given back on the dropping thread, before its unkey");
            Assert.True(returned, "the drop waited on the monitor's give-back");
            Assert.Equal(1, released);   // the key's off
            Assert.Equal(2, queued);     // the key's off and the tune's off; nothing was playing to stop
        }
        finally
        {
            monitor.Release();
            dropper.Join(TimeSpan.FromSeconds(10));
        }
    }

    /// <summary>
    /// #1470, repair round 5: a stopped playback's monitor and VOX lease are
    /// given back on a thread of their own, the monitor first. A monitor whose
    /// put-back throws (a throwing trace listener is enough) left the lease
    /// held, so VOX stayed paused. Now the lease is given back whatever the
    /// monitor does; on the drop's own road and on the ordinary one.
    /// </summary>
    [Theory]
    [InlineData("ReleasePlaybackVoxOffThisThread")]
    [InlineData("ReleasePlaybackVox")]
    public async Task A_monitor_whose_give_back_throws_still_gives_back_the_playbacks_VOX_lease(string road)
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("slice 1 play=0");
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        var dictionary = (System.Collections.IDictionary)typeof(FlexBase).GetField("_sliceRecorders", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.F.Rig)!;
        object state = dictionary.Values.Cast<object>().Single();
        var stateType = state.GetType();
        FieldInfo leaseField = stateType.GetField("PlaybackVoxLease", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var lease = (VoxPauseOwner.Lease?)leaseField.GetValue(state) ?? c.F.Rig.VoxPauses.Acquire(FlexBase.VoxSetting.SimpleVox);
        Assert.NotNull(lease);
        leaseField.SetValue(state, lease);
        var monitor = new ThrowingGiveBack();
        stateType.GetField("PlaybackMonitor", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(state, monitor);
        Assert.False(Released(lease!));   // positive control: the lease is still held

        MethodInfo giveBack = typeof(FlexBase).GetMethod(road, BindingFlags.Instance | BindingFlags.NonPublic)!;
        Exception? thrown = null;
        try { giveBack.Invoke(c.F.Rig, new[] { state }); }
        catch (TargetInvocationException ex) { thrown = ex.InnerException; }

        Assert.True(monitor.Entered.Wait(TimeSpan.FromSeconds(5)), "positive control: the monitor's give-back ran, and threw");
        // The ordinary road still throws to its caller, as before; the drop's road gives back off its thread.
        if (road == "ReleasePlaybackVox") Assert.IsType<InvalidOperationException>(thrown);
        else Assert.Null(thrown);
        Assert.True(await c.Pump(WaitUntil(() => Released(lease!))), "the VOX lease was never given back after the monitor's give-back threw");
        Assert.Null(leaseField.GetValue(state));
    }

    private static bool Released(VoxPauseOwner.Lease lease) =>
        (bool)typeof(VoxPauseOwner.Lease).GetField("_released", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(lease)!;

    /// <summary>A monitor hold whose give-back throws, as a throwing trace listener makes it.</summary>
    private sealed class ThrowingGiveBack : IDisposable
    {
        internal readonly ManualResetEventSlim Entered = new(false);
        public void Dispose()
        {
            Entered.Set();
            throw new InvalidOperationException("a test monitor's give-back throws");
        }
    }

    /// <summary>A monitor hold whose give-back blocks until released, recording the thread it ran on.</summary>
    private sealed class StalledGiveBack : IDisposable
    {
        private readonly ManualResetEventSlim _release = new(false);
        internal readonly ManualResetEventSlim Entered = new(false);
        internal volatile int Thread = -1;
        internal void Release() => _release.Set();
        public void Dispose()
        {
            Thread = Environment.CurrentManagedThreadId;
            Entered.Set();
            _release.Wait(TimeSpan.FromSeconds(15));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_queued_play_keeps_its_press_intent_across_unkey_and_rekey(bool initiallyKeyed)
    {
        using var c = new RadioCase();
        if (initiallyKeyed) OwnTransmission(c);
        else c.F.Vendor.Status("slice 1 play=0");
        var request = c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice);
        Key(c, !initiallyKeyed);
        Key(c, initiallyKeyed);
        Assert.False((await c.Pump(request)).Success);
        Assert.DoesNotContain("slice set 1 play=1", c.F.Vendor.Transport.Commands);
    }

    [Fact]
    public async Task Losing_the_transmit_slice_stops_playback_on_a_different_slice()
    {
        using var c = new RadioCase();
        c.Add(0, 7.1);
        c.F.Vendor.Status("slice 0 play=0");
        OwnTransmission(c); // B transmits; A holds the recording.
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.Letter('A')))).Success);
        c.F.Vendor.Status("slice 1 in_use=0");
        Assert.True(await c.Pump(WaitUntil(() => c.F.Vendor.Transport.Commands.Contains("slice set 0 play=0"))));
        Assert.False(c.F.Rig.IsSlicePlaying(SliceRecorderTarget.Letter('A')));
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("gate")]
    [InlineData("vox")]
    public async Task Dispatch_rechecks_admission_after_the_press(string changed)
    {
        using var c = new RadioCase();
        if (changed != "vox") OwnTransmission(c);
        else c.F.Vendor.Status("slice 1 play=0");
        var request = c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice);
        if (changed == "owner") Property(c.F.Vendor.Radio, "TXClientHandle", (uint)123);
        else if (changed == "gate") c.F.Rig.SlicePlaybackTransmitAllowed = () => false;
        else Field(c.F.Vendor.Radio, "_simpleVOXEnable", true);
        Assert.False((await c.Pump(request)).Success);
        Assert.DoesNotContain("slice set 1 play=1", c.F.Vendor.Transport.Commands);
    }

    [Fact]
    public async Task Lengths_are_per_slice_replace_the_previous_take_and_leave_old_takes_unknown()
    {
        using var c = new RadioCase();
        var a = c.Add(0, 7.1);
        c.F.Vendor.Status("slice 0 play=0 audio_mute=1");
        c.F.Vendor.Status("slice 1 play=0");
        double now = 100;
        c.F.Rig.SliceRecorderClock = () => now;
        Assert.Null(c.F.Rig.SliceRecordingSeconds(SliceRecorderTarget.ActiveSlice));
        Assert.True((await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.Letter('A')))).Success);
        now += 12;
        Assert.True((await c.Pump(c.F.Rig.StopSliceRecordAsync(SliceRecorderTarget.Letter('A')))).Success);
        Assert.Equal(12, c.F.Rig.SliceRecordingSeconds(SliceRecorderTarget.Letter('A')));
        Assert.Null(c.F.Rig.SliceRecordingSeconds(SliceRecorderTarget.ActiveSlice));
        Assert.True((await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.Letter('A')))).Success);
        now += 3;
        Assert.True((await c.Pump(c.F.Rig.StopSliceRecordAsync(SliceRecorderTarget.Letter('A')))).Success);
        Assert.Equal(3, c.F.Rig.SliceRecordingSeconds(SliceRecorderTarget.Letter('A')));
    }

    [Fact]
    public void Radio_record_time_survives_a_late_slice_state_creation_and_updates()
    {
        using var c = new RadioCase();
        c.F.Rig.AttachSliceRecorderStatus(c.F.Vendor.Radio);
        c.F.Vendor.Status("slice 1 play=0");
        var slice = c.F.Vendor.Radio.ActiveSlice;
        int rawChanges = 0;
        slice.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Slice.RecordTimeRaw)) rawChanges++;
        };
        c.F.Vendor.Status("slice 1 record_time=12.5 play=0");
        Assert.Equal("12.5", slice.RecordTimeRaw);
        Assert.Equal(12.5, c.F.Rig.SliceRecordingSeconds(SliceRecorderTarget.ActiveSlice));
        c.F.Vendor.Status("slice 1 record_time=12.5 play=0");
        Assert.Equal(1, rawChanges);
        c.F.Vendor.Status("slice 1 record_time=120.0 play=0");
        Assert.Equal(120, c.F.Rig.SliceRecordingSeconds(SliceRecorderTarget.ActiveSlice));
        Assert.Equal(2, rawChanges);
    }

    [Fact]
    public async Task App_take_time_is_saved_and_rejected_when_radio_duration_changes()
    {
        const string serial = "1234-5678-6300-0001";
        using var c = new RadioCase(serial);
        c.F.Rig.AttachSliceRecorderStatus(c.F.Vendor.Radio);
        c.F.Vendor.Status("slice 1 play=disabled");
        Assert.True((await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.True((await c.Pump(c.F.Rig.StopSliceRecordAsync(SliceRecorderTarget.ActiveSlice))).Success);
        c.F.Vendor.Status("slice 1 record_time=12.5 play=0");
        Assert.True(await c.Pump(WaitUntil(() =>
            RadioConfig.LoadForRadio(serial).TrustedSliceTakeTime("B", 12.5) != null)));
        Assert.NotNull(c.F.Rig.SliceTakeTime(SliceRecorderTarget.ActiveSlice));
        c.F.Vendor.Status("slice 1 record_time=19.0 play=0");
        Assert.Null(c.F.Rig.SliceTakeTime(SliceRecorderTarget.ActiveSlice));
    }

    [Fact]
    public void Recorder_attach_does_not_enable_the_telnet_trace_that_breaks_space_less_commands()
    {
        using var c = new RadioCase();
        int before = c.F.Vendor.Radio.SelectedTelnetTraceTopics.Count;
        c.F.Rig.AttachSliceRecorderStatus(c.F.Vendor.Radio);
        Assert.Equal(before, c.F.Vendor.Radio.SelectedTelnetTraceTopics.Count);
        Assert.Empty(c.F.Vendor.Radio.TelnetTraceOutput);
    }

    [Fact]
    public async Task Recorder_commands_confirm_without_enabling_telnet_tracing()
    {
        using var c = new RadioCase();
        int before = c.F.Vendor.Radio.SelectedTelnetTraceTopics.Count;
        Assert.True((await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.Equal(before, c.F.Vendor.Radio.SelectedTelnetTraceTopics.Count);
        Assert.True((await c.Pump(c.F.Rig.StopSliceRecordAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.Equal(before, c.F.Vendor.Radio.SelectedTelnetTraceTopics.Count);
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-1")]
    [InlineData("garbled")]
    public void Invalid_radio_record_time_does_not_invent_an_old_takes_length(string value)
    {
        using var c = new RadioCase();
        c.F.Rig.AttachSliceRecorderStatus(c.F.Vendor.Radio);
        c.F.Vendor.Status("slice 1 play=0");
        Assert.Null(c.F.Rig.SliceRecordingSeconds(SliceRecorderTarget.ActiveSlice));
        c.F.Vendor.Status("slice 1 record_time=" + value);
        Assert.Null(c.F.Rig.SliceRecordingSeconds(SliceRecorderTarget.ActiveSlice));
    }

    [Fact]
    public async Task Transmit_target_records_A_even_while_B_is_active()
    {
        using var c = new RadioCase();
        c.Add(0, 7.1);
        c.F.Vendor.Status("slice 1 tx=0");
        c.F.Vendor.Status("slice 0 tx=1");
        Assert.Equal("B", c.F.Rig.SliceRecorderLetter(SliceRecorderTarget.ActiveSlice));
        Assert.True((await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.TransmitSlice))).Success);
        Assert.Contains("slice set 0 record=1", c.F.Vendor.Transport.Commands);
        Assert.DoesNotContain("slice set 1 record=1", c.F.Vendor.Transport.Commands);
    }

    [Fact]
    public void The_fake_radio_keys_on_play_with_VOX_enabled_positive_control()
    {
        using var c = new RadioCase();
        Field(c.F.Vendor.Radio, "_simpleVOXEnable", true);
        VoxRadio(c);
        c.F.Vendor.Radio.SendReplyCommand((_, _, _) => { }, "slice set 1 play=1");
        Assert.True(c.F.Rig.Transmit);
    }

    [Fact]
    public async Task Local_play_with_VOX_on_pauses_and_restores_without_keying_the_fake_radio()
    {
        using var c = new RadioCase();
        Field(c.F.Vendor.Radio, "_simpleVOXEnable", true);
        c.F.Vendor.Status("slice 1 play=0");
        VoxRadio(c);
        var result = await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice));
        Assert.True(result.Success, result.Message);
        Assert.False(c.F.Rig.Transmit);
        Assert.False(c.F.Vendor.Radio.SimpleVOXEnable);
        Assert.Contains("slice set 1 play=1", c.F.Vendor.Transport.Commands);
        Assert.True((await c.Pump(c.F.Rig.StopSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        await c.Pump(WaitUntil(() => c.F.Vendor.Radio.SimpleVOXEnable));
        Assert.True(c.F.Vendor.Radio.SimpleVOXEnable);
        Assert.False(c.F.Rig.Transmit);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Slice_play_and_cut_hold_restore_vox_only_after_both_release(bool holdReleasesFirst)
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("transmit vox_enable=1");
        c.F.Vendor.Status("slice 1 play=0");
        VoxRadio(c);
        var hold = new ReflectedCutHold(() => 0);
        void BeginHold() => hold.Begin(ReflectedCutNotice.WithoutReading("ANT1"),
            ReflectedCutHold.Snapshot(c.F.Rig), 0,
            ReflectedCutHold.LeversFor(c.F.Rig, null), voxNoteNow: false);
        if (holdReleasesFirst) BeginHold();
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        if (!holdReleasesFirst) BeginHold();
        Assert.False(c.F.Vendor.Radio.SimpleVOXEnable);
        if (holdReleasesFirst) hold.Abandon("test release", 0);
        else Assert.True((await c.Pump(c.F.Rig.StopSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.False(c.F.Vendor.Radio.SimpleVOXEnable);
        if (holdReleasesFirst)
            Assert.True((await c.Pump(c.F.Rig.StopSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        else hold.Abandon("test release", 0);
        Assert.True(await c.Pump(WaitUntil(() => c.F.Vendor.Radio.SimpleVOXEnable)));
        Assert.False(c.F.Rig.Transmit);
    }

    [Fact]
    public async Task Local_play_waits_for_a_radio_vox_off_reply_not_the_setters_local_cache()
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("transmit vox_enable=1");
        c.F.Vendor.Status("slice 1 play=0");
        c.F.Rig.SliceVoxOffWait = TimeSpan.FromMilliseconds(100);
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command != "transmit set vox_enable=0") c.Respond(command);
        };
        var result = await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice));
        Assert.False(result.Success);
        Assert.Equal(Text("audio.recorder.play_vox_unconfirmed", "B"), result.Message);
        Assert.DoesNotContain("slice set 1 play=1", c.F.Vendor.Transport.Commands);
    }

    [Fact]
    public async Task Local_play_accepts_a_vox_off_reply_without_a_status_echo()
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("transmit vox_enable=1");
        c.F.Vendor.Status("slice 1 play=0");
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith("transmit set vox_enable="))
                c.F.Vendor.ReplyOk(c.F.Vendor.LastSequence);
            else c.Respond(command);
        };

        var result = await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice));
        Assert.True(result.Success, result.Message);
        Assert.False(c.F.Vendor.Radio.SimpleVOXEnable);
        Assert.Contains("slice set 1 play=1", c.F.Vendor.Transport.Commands);
    }

    [Theory]
    [InlineData("natural")]
    [InlineData("transmit")]
    [InlineData("removed")]
    public async Task A_local_play_releases_its_vox_lease_on_each_external_end(string end)
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("transmit vox_enable=1");
        c.F.Vendor.Status("slice 1 play=0");
        VoxRadio(c);
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.False(c.F.Vendor.Radio.SimpleVOXEnable);
        if (end == "natural") c.F.Vendor.Status("slice 1 play=0");
        else if (end == "transmit")
        {
            var handler = (Delegate)typeof(FlexBase).GetField("TransmitChange", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.F.Rig)!;
            handler.DynamicInvoke(c.F.Rig, true);
        }
        else c.F.Vendor.Status("slice 1 in_use=0");
        Assert.True(await c.Pump(WaitUntil(() => c.F.Vendor.Radio.SimpleVOXEnable)));
        Assert.False(c.F.Rig.Transmit);
    }

    [Fact]
    public async Task Natural_play_end_reports_one_stop_and_manual_stop_does_not_duplicate_it()
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("slice 1 play=0");
        var finished = new List<RecorderOutcome>();
        c.F.Rig.SlicePlaybackFinished += finished.Add;
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        c.F.Vendor.Status("slice 1 play=0");
        Assert.Single(finished);
        Assert.Equal(RecorderCue.PlayStop, finished[0].Cue);
        Assert.Equal(Text("audio.recorder.playing_stopped", "B"), finished[0].Message);
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.True((await c.Pump(c.F.Rig.StopSlicePlayAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.Single(finished);
    }

    [Fact]
    public async Task Audio_check_transmit_slice_replay_pauses_vox_and_never_keys()
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("transmit vox_enable=1");
        c.F.Vendor.Status("slice 1 play=0");
        VoxRadio(c);
        var take = await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.TransmitSlice));
        Assert.True(take.Success, take.Message);
        Assert.False(c.F.Rig.Transmit);
        Assert.False(c.F.Vendor.Radio.SimpleVOXEnable);
        Assert.True((await c.Pump(c.F.Rig.StopSlicePlayAsync(SliceRecorderTarget.TransmitSlice))).Success);
        Assert.True(await c.Pump(WaitUntil(() => c.F.Vendor.Radio.SimpleVOXEnable)));
        Assert.False(c.F.Rig.Transmit);
    }

    [Fact]
    public async Task A_play_pressed_during_our_transmission_continues_until_unkey()
    {
        using var c = new RadioCase();
        Field(c.F.Vendor.Radio, "_simpleVOXEnable", true);
        VoxRadio(c);
        c.F.Rig.CanTransmit = true;
        c.F.Rig.SlicePlaybackTransmitAllowed = () => true;
        Property(c.F.Vendor.Radio, "TXClientHandle", c.F.Vendor.Radio.ClientHandle);
        c.F.Vendor.Status("slice 1 play=0");
        Key(c, true);
        var result = await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice));
        Assert.True(result.Success, result.Message);
        Assert.DoesNotContain("slice set 1 play=0", c.F.Vendor.Transport.Commands);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.StartsWith("xmit") || x.Contains("tx=1"));
        Key(c, false);
        Assert.True(await c.Pump(WaitUntil(() => c.F.Vendor.Transport.Commands.Contains("slice set 1 play=0"))));
        Key(c, true);
        Assert.Single(c.F.Vendor.Transport.Commands.Where(x => x == "slice set 1 play=1"));
    }

    [Fact]
    public async Task Nothing_recorded_and_not_your_slice_are_refused_without_a_command()
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("slice 1 play=disabled"); // how the radio says the buffer is empty
        var nothing = await c.Pump(c.F.Rig.ToggleSlicePlayAsync(SliceRecorderTarget.ActiveSlice));
        Assert.False(nothing.Success);
        Assert.Equal(Text("audio.recorder.nothing_to_play", "B"), nothing.Message);
        var notOurs = await c.Pump(c.F.Rig.ToggleSliceRecordAsync(SliceRecorderTarget.Letter('C')));
        Assert.False(notOurs.Success);
        Assert.Equal(Text("audio.recorder.not_your_slice", "C"), notOurs.Message);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.Contains(" record=") || x.Contains(" play="));
    }

    [Fact]
    public async Task The_two_minute_warning_belongs_to_the_surface_and_a_stop_cancels_it()
    {
        using var c = new RadioCase();
        c.Add(0, 7.1);
        typeof(FlexBase).GetProperty("SliceRecordWarningAfter", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(c.F.Rig, TimeSpan.FromMilliseconds(150));
        var warned = new List<string>();
        c.F.Rig.SliceRecordingNearlyFull += letter => { lock (warned) warned.Add(letter); };

        Assert.True((await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.Letter('A')))).Success);
        Assert.True((await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice))).Success);
        Assert.True((await c.Pump(c.F.Rig.StopSliceRecordAsync(SliceRecorderTarget.ActiveSlice))).Success);
        await c.Pump(WaitUntil(() => { lock (warned) return warned.Count > 0; }));
        await Task.Delay(300);
        lock (warned) Assert.Equal(new[] { "A" }, warned);
    }

    [Fact]
    public async Task A_door_stops_only_what_it_started()
    {
        using var c = new RadioCase();
        c.Add(0, 7.1);
        var workshop = new object();
        Assert.True((await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice, workshop))).Success);
        Assert.True((await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.Letter('A')))).Success); // from Home
        Assert.True(await c.Pump(c.F.Rig.StopSliceRecorderOwnedByAsync(workshop)));
        Assert.Contains("slice set 1 record=0", c.F.Vendor.Transport.Commands);
        Assert.DoesNotContain("slice set 0 record=0", c.F.Vendor.Transport.Commands);
        Assert.True(c.F.Rig.IsSliceRecording(SliceRecorderTarget.Letter('A')));
    }

    [Fact]
    public async Task A_success_reply_without_record_status_does_not_confirm_start()
    {
        using var c = new RadioCase();
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command == "slice set 1 record=1") c.F.Vendor.ReplyOk(c.F.Vendor.LastSequence);
            else c.Respond(command);
        };
        var result = await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice));
        Assert.False(result.Success);
        Assert.Contains("slice set 1 record=0", c.F.Vendor.Transport.Commands);
    }

    [Fact]
    public async Task Record_stopped_before_its_start_reply_is_not_resurrected()
    {
        using var c = new RadioCase();
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command == "slice set 1 record=1")
            {
                c.F.Vendor.Status("slice 1 record=1");
                c.F.Vendor.Status("slice 1 record=0");
                c.F.Vendor.ReplyOk(c.F.Vendor.LastSequence);
            }
            else c.Respond(command);
        };
        var result = await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice));
        Assert.False(result.Success);
        Assert.False(c.F.Rig.IsSliceRecording(SliceRecorderTarget.ActiveSlice));
    }

    [Fact]
    public async Task A_slow_other_slice_cannot_hold_up_the_transmit_playback_stop()
    {
        using var c = new RadioCase();
        c.Add(0, 7.1);
        c.F.Vendor.Status("slice 0 play=0");
        Assert.True((await c.Pump(c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.Letter('A')))).Success);
        int held = 0;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command == "slice set 1 record=1") held = c.F.Vendor.LastSequence;
            else c.Respond(command);
        };
        var record = c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice);
        Assert.True(await c.Pump(WaitUntil(() => held != 0)));
        var handler = (Delegate)typeof(FlexBase).GetField("TransmitChange", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.F.Rig)!;
        handler.DynamicInvoke(c.F.Rig, true);
        // Deadline shorter than the recorder reply timeout. The held reply is
        // released only AFTER we have observed whether A's stop was sent.
        var until = DateTime.UtcNow.AddMilliseconds(300);
        async Task<bool> Stopped()
        {
            while (DateTime.UtcNow < until && !c.F.Vendor.Transport.Commands.Contains("slice set 0 play=0")) await Task.Delay(5);
            return c.F.Vendor.Transport.Commands.Contains("slice set 0 play=0");
        }
        bool stopped = await c.Pump(Stopped());
        c.F.Vendor.Status("slice 1 record=1");
        c.F.Vendor.ReplyOk(held);
        await c.Pump(record);
        Assert.True(stopped, "A's transmit stop waited for B's held reply");
    }

    [Fact]
    public async Task Removing_a_recording_slice_retires_its_state_subscription_and_warning()
    {
        using var c = new RadioCase();
        int warned = 0;
        c.F.Rig.SliceRecordingNearlyFull += _ => System.Threading.Interlocked.Increment(ref warned);
        Assert.True((await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice))).Success);
        var states = (System.Collections.IDictionary)typeof(FlexBase).GetField("_sliceRecorders", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.F.Rig)!;
        var state = states[c.Tx]!;
        // The warning keeps its ordinary time and is asked to come at once, after the
        // removal. A short time here raced the start of the recording: on a busy
        // computer the warning came first, and rightly.
        var warning = (System.Threading.Timer)state.GetType().GetField("CapWarning", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(state)!;
        c.F.Vendor.Status("slice 1 in_use=0");
        Assert.True(await WaitUntil(() => !states.Keys.Cast<object>().Any()));
        bool stillArmed;
        try { stillArmed = warning.Change(TimeSpan.Zero, System.Threading.Timeout.InfiniteTimeSpan); }
        catch (ObjectDisposedException) { stillArmed = false; }
        Assert.False(stillArmed);
        Assert.Equal(0, warned);
        Assert.Empty(states.Keys.Cast<object>());
        Assert.False(c.F.Rig.IsSliceRecording(SliceRecorderTarget.Letter('B')));
        Assert.False(c.F.Rig.IsSlicePlaying(SliceRecorderTarget.Letter('B')));
        Assert.Null(state.GetType().GetField("Status", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(state));
        Assert.Null(state.GetType().GetField("CapWarning", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(state));
    }

    [Fact]
    public async Task Removing_a_slice_while_a_recorder_query_checks_liveness_does_not_deadlock()
    {
        using var c = new RadioCase();
        Assert.True((await c.Pump(c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice))).Success);
        var radio = c.F.Vendor.Radio;
        var slices = typeof(Radio).GetField("_slices", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(radio)!;
        var recorders = typeof(FlexBase).GetField("_sliceRecorders", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.F.Rig)!;
        var state = ((System.Collections.IDictionary)recorders)[c.Tx]!;
        var live = typeof(FlexBase).GetMethod("StateIsLive", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var removed = typeof(Radio).GetMethod("OnSliceRemoved", BindingFlags.Instance | BindingFlags.NonPublic)!;
        using var sliceHeld = new ManualResetEventSlim();
        using var recorderHeld = new ManualResetEventSlim();
        var disconnect = Task.Run(() =>
        {
            lock (slices)
            {
                sliceHeld.Set();
                Assert.True(recorderHeld.Wait(TimeSpan.FromSeconds(2)));
                removed.Invoke(radio, new object[] { c.Tx });
            }
        });
        var query = Task.Run(() =>
        {
            Assert.True(sliceHeld.Wait(TimeSpan.FromSeconds(2)));
            lock (recorders)
            {
                recorderHeld.Set();
                live.Invoke(c.F.Rig, new[] { state });
            }
        });
        await Task.WhenAll(disconnect, query).WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Theory]
    [InlineData("record", true)]
    [InlineData("record", false)]
    [InlineData("play", true)]
    [InlineData("play", false)]
    public async Task Reply_and_status_are_independent_requirements(string property, bool start)
    {
        using var c = new RadioCase();
        // Both answers come, so nothing here waits this long; 250 ms was too short on a busy computer (#1561).
        c.F.Rig.SliceRecorderConfirmationWait = TimeSpan.FromSeconds(10);
        c.F.Vendor.Status("slice 1 play=0");
        if (!start) c.F.Vendor.Status($"slice 1 {property}=1");
        int sequence = 0;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command == $"slice set 1 {property}={(start ? 1 : 0)}")
            { sequence = c.F.Vendor.LastSequence; c.F.Vendor.ReplyOk(sequence); }
            else c.Respond(command);
        };
        var request = property == "record"
            ? (start ? c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice) : c.F.Rig.StopSliceRecordAsync(SliceRecorderTarget.ActiveSlice))
            : (start ? c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice) : c.F.Rig.StopSlicePlayAsync(SliceRecorderTarget.ActiveSlice));
        Assert.True(await c.Pump(WaitUntil(() => sequence != 0)));
        Assert.False(request.IsCompleted); // OK alone cannot complete it
        c.F.Vendor.Status($"slice 1 {property}={(start ? 1 : 0)}");
        Assert.True((await c.Pump(request)).Success);
    }

    [Theory]
    [InlineData("transmit", "play")]
    [InlineData("close", "record")]
    [InlineData("close", "play")]
    [InlineData("rollback", "record")]
    [InlineData("rollback", "play")]
    public async Task Automatic_failed_stops_report_the_specific_failure(string reason, string property)
    {
        using var c = new RadioCase();
        c.F.Rig.SliceRecorderConfirmationWait = TimeSpan.FromMilliseconds(100);
        var heard = new System.Collections.Concurrent.ConcurrentQueue<RecorderOutcome>();
        c.F.Rig.RecorderStopFailureOutput = heard.Enqueue;
        var owner = new object();
        c.F.Vendor.Status("slice 1 play=0");
        if (reason != "rollback")
        {
            var started = property == "record" ? c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice, owner)
                : c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice, owner);
            Assert.True((await c.Pump(started)).Success);
        }
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            // A missing status after an OK is still an unconfirmed stop.
            if (command.Contains(property + "=")) c.F.Vendor.ReplyOk(c.F.Vendor.LastSequence);
            else c.Respond(command);
        };
        if (reason == "transmit")
        {
            var handler = (Delegate)typeof(FlexBase).GetField("TransmitChange", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.F.Rig)!;
            handler.DynamicInvoke(c.F.Rig, true);
            Assert.True(await c.Pump(WaitUntil(() => !heard.IsEmpty)));
        }
        else if (reason == "close") Assert.False(await c.Pump(c.F.Rig.StopSliceRecorderOwnedByAsync(owner)));
        else
        {
            var result = property == "record" ? c.F.Rig.StartSliceRecordAsync(SliceRecorderTarget.ActiveSlice, owner)
                : c.F.Rig.StartSlicePlayAsync(SliceRecorderTarget.ActiveSlice, owner);
            var outcome = await c.Pump(result);
            Assert.False(outcome.Success);
            // This path has a caller awaiting its outcome: return the failed
            // STOP, so a generic start refusal cannot supersede that warning.
            Assert.Equal(Text(property == "record" ? "audio.recorder.record_stop_unconfirmed" : "audio.recorder.play_stop_unconfirmed", "B")
                + (property == "play" ? " VOX remains off until playback stops." : ""), outcome.Message);
            Assert.Empty(heard);
            return;
        }
        var failure = Assert.Single(heard);
        Assert.False(failure.Success);
        Assert.Equal(Text(property == "record" ? "audio.recorder.record_stop_unconfirmed" : "audio.recorder.play_stop_unconfirmed", "B"), failure.Message);
    }

    private static async Task<bool> WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10);
        return condition();
    }
}

/// <summary>
/// ONE code path sets a slice's record or play (#787). Until Tape Deck track
/// 2 the Audio Check drove the radio's recorder through setters that read no
/// reply and did not refuse playback while transmitting, beside a second,
/// reply-checked path that did both. This reads the authored source and fails
/// if anything outside the recorder surface sets <c>RecordOn</c> or
/// <c>PlayOn</c>, sends <c>record=</c> or <c>play=</c> to a slice, or names
/// the retired setters.
/// </summary>
public sealed class SliceRecorderOneSurfaceTests
{
    private const string Surface = "Radios/FlexBase.SliceRecorder.cs";

    private static readonly Regex[] Forbidden =
    {
        new(@"\.\s*RecordOn\s*=(?!=)", RegexOptions.Compiled),
        new(@"\.\s*PlayOn\s*=(?!=)", RegexOptions.Compiled),
        new(@"\b(SliceRecordOn|SlicePlayOn|SlicePlayEnabled)\b", RegexOptions.Compiled),
        new(@"slice set [^""]*\b(record|play)=", RegexOptions.Compiled),
    };

    [Fact]
    public void Only_the_recorder_surface_drives_the_radios_slice_recorder()
    {
        var offenders = new List<string>();
        int scanned = 0;
        foreach (string file in IntegrationPassTree.AuthoredSource.Concat(IntegrationPassTree.UntrackedSource()))
        {
            string rel = IntegrationPassTree.Relative(file).Replace('\\', '/');
            if (IntegrationPassTree.IsTest(file) || rel == Surface) continue;
            scanned++;
            string[] lines = IntegrationPassTree.Read(file).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimStart();
                if (line.StartsWith("//") || line.StartsWith("///") || line.StartsWith("'") || line.StartsWith("*")) continue;
                foreach (var pattern in Forbidden)
                    if (pattern.IsMatch(lines[i])) offenders.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
            }
        }
        Assert.True(scanned > 300, "only " + scanned + " source files were scanned; the tree was not found");
        Assert.True(offenders.Count == 0,
            "Something other than " + Surface + " drives the radio's slice recorder. Every door goes "
            + "through FlexBase.StartSliceRecordAsync and its siblings, which check the radio's reply "
            + "and refuse playback while transmitting (#787):\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void The_scan_sees_each_shape_it_forbids()
    {
        // Positive controls: each pattern must catch the shape it exists for,
        // or a green run above means nothing.
        string[] shapes =
        {
            "theRadio.ActiveSlice.RecordOn = value;",
            "slice.PlayOn = true;",
            "if (rig.SlicePlayOn) rig.SlicePlayOn = false;",
            "bool radioHasTake = _rig?.SlicePlayEnabled == true;",
            "string command = $\"slice set {slice.Index} record=1\";",
        };
        foreach (string shape in shapes)
            Assert.True(Forbidden.Any(p => p.IsMatch(shape)), "No pattern catches: " + shape);
        Assert.False(Forbidden.Any(p => p.IsMatch("if (slice.PlayOn == true) return;")),
            "Reading PlayOn must not count as driving it");
    }
}

/// <summary>
/// Every recorder DOOR — Home, the Slice and Audio menus, the JJ key, the
/// registry commands, the Workshop's buttons — toggles through
/// <c>JJFlexWpf/RecorderControls.cs</c>, so a press is spoken the same way
/// from every door (#787). A door that called the rig's toggle directly would
/// have to word and speak the outcome itself, which is how a second
/// vocabulary for one press starts. The Audio Check is not a door in this
/// sense: it starts and stops the recorder as steps of its own flow, and
/// calls the Start and Stop methods, which this does not police.
/// </summary>
public sealed class RecorderDoorsTests
{
    private static readonly System.Text.RegularExpressions.Regex DirectToggle =
        new(@"(?<!RecorderControls)\.\s*ToggleSlice(Record|Play)Async\s*\(", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly string[] Allowed =
    {
        "Radios/FlexBase.SliceRecorder.cs",
        "JJFlexWpf/RecorderControls.cs",
    };

    [Fact]
    public void Doors_toggle_the_recorder_through_RecorderControls()
    {
        var offenders = new List<string>();
        int scanned = 0;
        foreach (string file in IntegrationPassTree.AuthoredSource.Concat(IntegrationPassTree.UntrackedSource()))
        {
            string rel = IntegrationPassTree.Relative(file).Replace('\\', '/');
            if (IntegrationPassTree.IsTest(file) || Allowed.Contains(rel)) continue;
            scanned++;
            string[] lines = IntegrationPassTree.Read(file).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].TrimStart().StartsWith("//")) continue;
                if (DirectToggle.IsMatch(lines[i])) offenders.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
            }
        }
        Assert.True(scanned > 300, "only " + scanned + " source files were scanned; the tree was not found");
        Assert.True(offenders.Count == 0,
            "A recorder door toggles the rig directly instead of through RecorderControls, so it words and "
            + "speaks the outcome on its own (#787):\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void The_door_scan_tells_a_direct_toggle_from_a_RecorderControls_one()
    {
        Assert.Matches(DirectToggle, "var o = await _rig.ToggleSliceRecordAsync(target);");
        Assert.Matches(DirectToggle, "await rig.ToggleSlicePlayAsync(SliceRecorderTarget.ActiveSlice);");
        Assert.DoesNotMatch(DirectToggle, "await RecorderControls.ToggleSliceRecordAsync(_rig, target);");
    }
}
