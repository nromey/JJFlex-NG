using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using Flex.Smoothlake.FlexLib;
using JJPortaudio;
using JJTrace;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// While a transmit refusal applies, this computer's microphone is not sent to
/// the radio (#1385, ruled by Noel 2026-12-11 14:55, option 1): with the
/// callsign check on and no callsign, no microphone frame reaches the radio's
/// transmit stream; a callsign entered, or the check turned off, lets them
/// through again with no reconnect; capture and receive audio carry on.
/// </summary>
/// <remarks>
/// <para>Runs the real <c>sendOpusInput</c>, the one place encoded transmit
/// frames go to the radio, on a real <see cref="FlexBase"/> holding a real
/// FlexLib <see cref="TXRemoteAudioStream"/>. That stream counts every byte it
/// is handed before it tries the network (there is none here, and FlexLib
/// catches the failure), so its count is "frames sent to the radio".</para>
/// <para>The callsign in these tests is the conventional placeholder N0CALL.
/// The check is one process-wide static, so this class shares
/// <see cref="RadioConfigStaticsCollection"/> with every other class that sets
/// it.</para>
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class MicFrameHoldTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(MicFrameHoldTests));
    private readonly CallsignCheckScope _check = new(on: true);
    public void Dispose()
    {
        _check.Dispose();
        _scope.Dispose();
    }

    private const string FakeCall = "N0CALL";
    private static readonly byte[] Frame = MicHoldStation.Frame;

    /// <summary>A rig whose callsign is <see cref="Call"/>, counting its reads
    /// and the thread of each.</summary>
    /// <remarks>A primary constructor, so <see cref="Call"/> holds the starting
    /// callsign BEFORE the base constructor hands the source in and takes the
    /// first reading (#1407).</remarks>
    private sealed class Station(string call = "", bool provider = true, bool handSourceIn = true)
        : MicHoldStation(null, provider, handSourceIn)
    {
        internal string Call = call;
        internal int CallsignReads;
        internal readonly System.Collections.Generic.List<int> ReadThreads = new();
        internal Func<int, string>? OnRead;

        protected override string ReadCallsign()
        {
            CallsignReads++;
            ReadThreads.Add(Environment.CurrentManagedThreadId);
            return OnRead != null ? OnRead(CallsignReads) : Call;
        }
    }

    // ── The hold ────────────────────────────────────────────────────────

    [Fact]
    public void With_the_check_on_and_no_callsign_no_microphone_frame_reaches_the_radio()
    {
        using var s = new Station();
        s.Send(10);
        Assert.Equal(0, s.BytesToRadio);
    }

    [Fact]
    public void Control_with_a_callsign_every_microphone_frame_reaches_the_radio()
    {
        using var s = new Station(FakeCall);
        s.Send(10);
        Assert.Equal(10 * Frame.Length, s.BytesToRadio);
    }

    [Fact]
    public void Control_with_the_check_off_the_hold_never_engages_even_with_no_callsign()
    {
        FlexBase.CallsignCheckOn = false;   // the ruled default (#1306); the scope puts it back
        using var s = new Station();
        s.Send(10);
        Assert.Equal(10 * Frame.Length, s.BytesToRadio);
    }

    [Fact]
    public void Control_with_no_callsign_provider_installed_nothing_is_held()
    {
        using var s = new Station(provider: false);
        s.Send(10);
        Assert.Equal(10 * Frame.Length, s.BytesToRadio);
    }

    [Fact]
    public void With_a_gate_installed_but_no_callsign_source_handed_in_the_microphone_is_held()
    {
        // #1407: nothing to read reads as missing, the hold's safe side. The
        // control is the test above it with a callsign: the same station with
        // the source handed in and a callsign sends every frame.
        var was = FlexBase.MicHoldCallsignSource;
        FlexBase.MicHoldCallsignSource = null;
        try
        {
            using var s = new Station(FakeCall, handSourceIn: false);
            s.Send(10);
            Assert.Equal(0, s.BytesToRadio);
            Assert.Equal(0, s.CallsignReads);
        }
        finally { FlexBase.MicHoldCallsignSource = was; }
    }

    [Fact]
    public void A_callsign_reading_that_throws_holds_the_microphone_until_a_reading_succeeds()
    {
        using var s = new Station(FakeCall);
        Assert.Equal(5 * Frame.Length, s.SendAndCount(5));   // positive control: admitted with a callsign

        s.OnRead = n => throw new ArgumentOutOfRangeException("index", "the list changed under the read");
        FlexBase.NoteTransmitRefusalMayHaveChanged();
        Assert.Equal(0, s.SendAndCount(5));                  // unreadable reads as missing: held

        s.OnRead = null;
        FlexBase.NoteTransmitRefusalMayHaveChanged();
        Assert.Equal(5 * Frame.Length, s.SendAndCount(5));   // a reading that succeeds lets it through again
    }

    [Fact]
    public void The_send_never_reads_the_callsign_on_its_own_thread()
    {
        // #1407: the audio thread reads one flag the last notice left; the
        // callsign itself is read only on the thread that raised the notice.
        using var s = new Station();
        int testThread = Environment.CurrentManagedThreadId;

        FlexBase.NoteTransmitRefusalMayHaveChanged();
        Assert.Equal(0, SendOnAnotherThread(s));                  // held: no callsign
        s.Call = FakeCall;
        FlexBase.NoteTransmitRefusalMayHaveChanged();
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));   // admitted: the notice's reading reached the send

        Assert.Equal(3, s.CallsignReads);                         // handed in, then two notices; no read per send
        Assert.All(s.ReadThreads, t => Assert.Equal(testThread, t));
    }

    // ── Release, with no reconnect ──────────────────────────────────────

    [Fact]
    public void Entering_a_callsign_releases_the_microphone_at_the_operator_lists_notice()
    {
        using var s = new Station();
        s.Send(5);
        Assert.Equal(0, s.BytesToRadio);

        // What the operator list does when the current operator is saved with a
        // callsign (PersonalData.reportEvent; pinned below).
        s.Call = FakeCall;
        FlexBase.NoteTransmitRefusalMayHaveChanged();

        s.Send(5);
        Assert.Equal(5 * Frame.Length, s.BytesToRadio);
    }

    [Fact]
    public void Turning_the_check_off_releases_the_microphone_with_no_other_step()
    {
        using var s = new Station();
        s.Send(5);
        Assert.Equal(0, s.BytesToRadio);

        // The switch's own setter is the notice (Settings, the turn-off button,
        // the connect push all write it).
        FlexBase.CallsignCheckOn = false;

        s.Send(5);
        Assert.Equal(5 * Frame.Length, s.BytesToRadio);
    }

    [Fact]
    public void Turning_the_check_on_engages_the_hold_mid_session()
    {
        FlexBase.CallsignCheckOn = false;
        using var s = new Station();
        s.Send(5);
        Assert.Equal(5 * Frame.Length, s.BytesToRadio);

        FlexBase.CallsignCheckOn = true;
        s.Send(5);
        Assert.Equal(5 * Frame.Length, s.BytesToRadio);
    }

    [Fact]
    public void The_callsign_is_read_once_per_notice_not_once_per_frame()
    {
        using var s = new Station();
        Assert.Equal(1, s.CallsignReads);   // handing the source in takes the first reading
        s.Send(50);
        Assert.Equal(1, s.CallsignReads);
        FlexBase.NoteTransmitRefusalMayHaveChanged();
        s.Send(50);
        Assert.Equal(2, s.CallsignReads);
    }

    [Fact]
    public void A_reading_overtaken_by_a_later_notice_never_puts_the_older_answer_back()
    {
        // The lost-notice race (the Opus check's N1), where the reading now
        // lives (#1407): the operator saves a callsign while an earlier
        // notice's reading is still in progress and has seen the old, blank
        // one. The later reading lands first; the earlier one, finishing
        // after it, must not overwrite it, or the stale answer would stand
        // until some later, unrelated notice.
        using var s = new Station();
        s.OnRead = n =>
        {
            if (n != 2) return s.Call;
            s.Call = FakeCall;                            // the save lands...
            FlexBase.NoteTransmitRefusalMayHaveChanged(); // ...and says so, reading FakeCall
            return "";                                    // but this earlier reading saw the old value
        };

        FlexBase.NoteTransmitRefusalMayHaveChanged();
        Assert.Equal(3, s.CallsignReads);                   // positive control: both readings ran, nested
        Assert.Equal(5 * Frame.Length, s.SendAndCount(5));  // the later reading stands: admitted
    }

    // ── While a reading is in progress (#1407, repair 1) ────────────────
    //
    // The operator has already changed when the notice runs, so the last
    // reading's permit no longer describes them. Each test stretches the
    // reading with a ManualResetEventSlim inside the source, sends frames from
    // ANOTHER thread while it waits, and counts them at the real send.

    [Fact]
    public void A_change_to_a_missing_callsign_holds_every_frame_while_its_reading_is_still_in_progress()
    {
        using var s = new Station(FakeCall);
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));   // positive control: the permit admits

        s.Call = "";   // the operator list has committed a blank operator
        using var reading = new WaitingReading(s, answer: () => "");
        Assert.Equal(0, SendOnAnotherThread(s));                  // pending: the old permit no longer stands
        reading.Finish();
        Assert.Equal(0, SendOnAnotherThread(s));                  // and the completed reading holds
    }

    [Fact]
    public void A_later_valid_reading_releases_the_microphone_once_it_is_kept()
    {
        using var s = new Station();
        Assert.Equal(0, SendOnAnotherThread(s));                  // no callsign: held

        s.Call = FakeCall;
        using var reading = new WaitingReading(s, answer: () => FakeCall);
        Assert.Equal(0, SendOnAnotherThread(s));                  // still held while it is read
        reading.Finish();
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));   // kept: released, no other step
    }

    [Fact]
    public void A_newer_missing_reading_overtaking_an_older_valid_one_holds_every_frame_while_frames_flow()
    {
        using var s = new Station(FakeCall);
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));   // positive control: the permit admits

        // The older notice's reading saw a callsign and is slow to return; the
        // operator then changes to a blank one and that notice reads at once.
        using var older = new WaitingReading(s, answer: () => FakeCall);
        Assert.Equal(0, SendOnAnotherThread(s));                  // the older reading is pending: held
        s.Call = "";
        FlexBase.NoteTransmitRefusalMayHaveChanged();             // the newer reading completes first
        Assert.Equal(0, SendOnAnotherThread(s));
        older.Finish();                                           // the older permit arrives last...
        Assert.Equal(0, SendOnAnotherThread(s));                  // ...and is never kept
        Assert.Equal(3, s.CallsignReads);                         // positive control: handed in, older, newer
    }

    [Fact]
    public void A_failing_reading_whose_warning_listener_blocks_holds_and_never_waits_on_it()
    {
        using var tracing = new TracingOnScope();
        using var s = new Station(FakeCall);
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));   // positive control: the permit admits

        using var listener = new BlockingTraceListener();
        Trace.Listeners.Add(listener);
        try
        {
            // Positive control: the listener really holds a direct warning from
            // the thread it watches (the doors' route still writes directly).
            var control = new Thread(() => FlexBase.CallsignMissing(() => throw new InvalidOperationException("control")))
                { IsBackground = true };
            listener.Watch(control);
            control.Start();
            Assert.True(listener.WaitEntered(TimeSpan.FromSeconds(10)), "positive control: the listener saw the direct warning");
            Assert.False(control.Join(200), "positive control: the direct warning is held by the listener");
            listener.Release();
            Assert.True(control.Join(TimeSpan.FromSeconds(10)));
            listener.Reset();

            s.OnRead = n => throw new ArgumentOutOfRangeException("index", "the list changed under the read");
            var notice = new Thread(FlexBase.NoteTransmitRefusalMayHaveChanged) { IsBackground = true };
            listener.Watch(notice);
            notice.Start();
            bool returned = notice.Join(TimeSpan.FromSeconds(2));
            Assert.Equal(0, SendOnAnotherThread(s));              // held, whether or not the notice has returned
            listener.Release();
            Assert.True(returned, "the notice waited on the trace listener: the hold's warning is written directly");
            Assert.False(listener.Entered, "the notice's thread reached the listener");
            Assert.True(notice.Join(TimeSpan.FromSeconds(10)));
            Assert.Equal(0, SendOnAnotherThread(s));
        }
        finally
        {
            listener.Release();
            Trace.Listeners.Remove(listener);
        }
    }

    [Fact]
    public void A_failing_reading_whose_warning_listener_throws_holds_and_the_notice_does_not_throw()
    {
        using var tracing = new TracingOnScope();
        using var s = new Station(FakeCall);
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));   // positive control: the permit admits

        using var listener = new ThrowingTraceListener(Environment.CurrentManagedThreadId);
        Trace.Listeners.Add(listener);
        try
        {
            // Positive control: the listener really throws out of a direct
            // warning on this thread.
            Assert.Throws<InvalidOperationException>(() =>
                FlexBase.CallsignMissing(() => throw new InvalidOperationException("control")));

            s.OnRead = n => throw new ArgumentOutOfRangeException("index", "the list changed under the read");
            var thrown = Record.Exception(FlexBase.NoteTransmitRefusalMayHaveChanged);
            Assert.Equal(0, SendOnAnotherThread(s));              // the old permit is gone
            Assert.Null(thrown);
        }
        finally { Trace.Listeners.Remove(listener); }
    }

    [Fact]
    public void Control_with_the_check_off_frames_still_flow_while_a_reading_is_in_progress()
    {
        FlexBase.CallsignCheckOn = false;   // the ruled default (#1306); the scope puts it back
        using var s = new Station(FakeCall);
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));

        s.Call = "";
        using var reading = new WaitingReading(s, answer: () => "");
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));   // pending, but the check is off
        reading.Finish();
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));
    }

    [Fact]
    public void Control_with_no_rig_provider_frames_still_flow_while_a_reading_is_in_progress()
    {
        // The unconfigured or test rig's exemption: the gate is not installed.
        using var bare = new Station(provider: false);
        using var s = new Station(FakeCall);                       // supplies the source the reading waits in
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(bare));

        using var reading = new WaitingReading(s, answer: () => "");
        Assert.Equal(0, SendOnAnotherThread(s));                   // positive control: an installed gate holds
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(bare)); // the bare rig is not held
        reading.Finish();
    }

    [Fact]
    public void Control_a_frame_carrying_the_test_tone_flows_while_a_reading_is_in_progress()
    {
        // The injected-source exemption (#1385): the tone passes its own door.
        using var s = new Station(FakeCall);
        using var reading = new WaitingReading(s, answer: () => "");
        Assert.Equal(0, SendOnAnotherThread(s));                   // positive control: the microphone is held
        s.Tone.Start();
        Assert.True(s.Tone.Engaged, "positive control: the tone engaged");
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));
        s.Tone.Stop();
        reading.Finish();
    }

    // ── One publication (#1407, repair 2) ───────────────────────────────
    //
    // Repair 1 marked a reading pending and invalidated the rigs' cached
    // permits as two increments; both checkers stopped a notice between them
    // and the warm cache admitted every new frame. Now starting a reading is
    // ONE compare-and-swap on the word the cache is keyed on. These tests stop
    // the producer at exactly that boundary: BeginCallsignReading and nothing
    // else, which is the first and only thing the notice publishes before it
    // reads.

    [Fact]
    public void A_reading_marked_pending_withdraws_a_warm_permit_with_nothing_else_published()
    {
        using var s = new Station(FakeCall);
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));   // positive control: a valid permit, cache warm
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));   // and still warm on a second run

        int switchBefore = MicHoldStation.SwitchNotices;
        long reading = FlexBase.BeginCallsignReading();           // the producer, stopped right after its start
        Assert.Equal(switchBefore, MicHoldStation.SwitchNotices); // positive control: no other counter moved
        Assert.NotNull(s.Rig.MicHoldReason());                    // positive control: the decision says pending

        Assert.Equal(0, SendOnAnotherThread(s));                  // every new frame is held, from another thread
        Assert.Equal(0, SendOnAnotherThread(s));

        FlexBase.KeepCallsignReading(reading, missing: false);    // the producer resumes and keeps a valid reading
        Assert.Equal(switchBefore, MicHoldStation.SwitchNotices);
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));   // the keep alone re-opens it
    }

    [Fact]
    public void Only_the_newest_reading_to_start_can_reopen_the_microphone_at_the_boundary()
    {
        using var s = new Station(FakeCall);
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));   // positive control: a valid permit, cache warm

        long older = FlexBase.BeginCallsignReading();
        long newer = FlexBase.BeginCallsignReading();
        Assert.True(newer > older, "positive control: readings are numbered as they start");
        Assert.Equal(0, SendOnAnotherThread(s));

        FlexBase.KeepCallsignReading(older, missing: false);      // the older valid answer, finishing first
        Assert.Equal(0, SendOnAnotherThread(s));                  // a newer reading is pending: held
        FlexBase.KeepCallsignReading(newer, missing: true);       // the newest finds no callsign
        Assert.Equal(0, SendOnAnotherThread(s));
        FlexBase.KeepCallsignReading(older, missing: false);      // a late repeat of the older answer
        Assert.Equal(0, SendOnAnotherThread(s));                  // never kept

        long valid = FlexBase.BeginCallsignReading();
        FlexBase.KeepCallsignReading(valid, missing: false);
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));   // a newer valid reading, kept, admits
    }

    [Fact]
    public void Frames_flowing_on_another_thread_stop_at_the_start_of_a_reading_and_none_pass_while_it_is_pending()
    {
        // The producer stopped at the boundary while the audio thread sends
        // continuously: every frame that begins after the start reads pending.
        using var s = new Station(FakeCall);
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));   // positive control: admitted, cache warm

        using var stop = new ManualResetEventSlim(false);
        int sentWhileOpen = 0;
        using var started = new ManualResetEventSlim(false);
        var audio = new Thread(() =>
        {
            started.Set();
            while (!stop.IsSet) { sentWhileOpen += s.SendAndCount(1); Thread.Yield(); }
        }) { IsBackground = true };
        audio.Start();
        Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
        SpinWait.SpinUntil(() => Volatile.Read(ref sentWhileOpen) > 0, TimeSpan.FromSeconds(10));
        Assert.True(Volatile.Read(ref sentWhileOpen) > 0, "positive control: frames flowed on the audio thread");

        long reading = FlexBase.BeginCallsignReading();
        Thread.Sleep(20);                                         // any frame in flight at the start finishes
        int atStart = s.BytesToRadio;
        Thread.Sleep(200);                                        // the producer stays stopped; frames keep coming
        int during = s.BytesToRadio - atStart;
        stop.Set();
        Assert.True(audio.Join(TimeSpan.FromSeconds(10)), "the send did not return");
        Assert.Equal(0, during);

        FlexBase.KeepCallsignReading(reading, missing: false);
        Assert.Equal(5 * Frame.Length, SendOnAnotherThread(s));
    }

    /// <summary>The audio callback's thread: the production send, from a
    /// thread that is neither the test's nor the notice's.</summary>
    private static int SendOnAnotherThread(MicHoldStation s, int frames = 5)
    {
        int bytes = -1;
        var audio = new Thread(() => bytes = s.SendAndCount(frames)) { IsBackground = true };
        audio.Start();
        Assert.True(audio.Join(TimeSpan.FromSeconds(10)), "the send did not return");
        return bytes;
    }

    /// <summary>
    /// A notice raised on its own thread whose callsign reading waits inside
    /// the source until <see cref="Finish"/>, then answers. Constructing it
    /// returns only once the reading has started and is waiting.
    /// </summary>
    private sealed class WaitingReading : IDisposable
    {
        private readonly ManualResetEventSlim _entered = new(false);
        private readonly ManualResetEventSlim _release = new(false);
        private readonly Thread _notice;

        internal WaitingReading(Station s, Func<string> answer)
        {
            int waitOn = s.CallsignReads + 1;
            Func<int, string>? earlier = s.OnRead;
            s.OnRead = n =>
            {
                if (n != waitOn) return earlier != null ? earlier(n) : s.Call;
                _entered.Set();
                _release.Wait(TimeSpan.FromSeconds(15));
                return answer();
            };
            _notice = new Thread(FlexBase.NoteTransmitRefusalMayHaveChanged) { IsBackground = true };
            _notice.Start();
            Assert.True(_entered.Wait(TimeSpan.FromSeconds(10)), "positive control: the reading started and is waiting");
            Assert.False(_notice.Join(50), "positive control: the notice is still in its reading");
        }

        internal void Finish()
        {
            _release.Set();
            Assert.True(_notice.Join(TimeSpan.FromSeconds(10)), "the notice did not finish");
        }

        public void Dispose()
        {
            _release.Set();
            _notice.Join(TimeSpan.FromSeconds(10));
        }
    }

    /// <summary>Tracing on at Verbose for one test, put back after.</summary>
    private sealed class TracingOnScope : IDisposable
    {
        private readonly bool _onWas = Tracing.On;
        private readonly TraceLevel _levelWas = Tracing.TheSwitch.Level;
        internal TracingOnScope()
        {
            Tracing.On = true;
            Tracing.TheSwitch.Level = TraceLevel.Verbose;
        }
        public void Dispose()
        {
            Tracing.On = _onWas;
            Tracing.TheSwitch.Level = _levelWas;
        }
    }

    /// <summary>A listener that throws on the callsign gate's warning, only on
    /// the one thread it watches, so every other line passes.</summary>
    private sealed class ThrowingTraceListener(int watched) : TraceListener
    {
        public override void Write(string? message) => Throw(message);
        public override void WriteLine(string? message) => Throw(message);
        private void Throw(string? message)
        {
            if (Environment.CurrentManagedThreadId == watched && message != null
                && message.Contains("CallsignGate:", StringComparison.Ordinal))
                throw new InvalidOperationException("the trace listener failed");
        }
    }

    // ── Only the microphone's frames ────────────────────────────────────

    [Fact]
    public void A_frame_made_while_the_test_tone_is_engaged_is_not_held_and_the_microphone_is_held_again_after()
    {
        using var s = new Station();
        s.Tone.Start();
        Assert.True(s.Tone.Engaged, "positive control: the tone engaged");
        s.Send(5);
        Assert.Equal(5 * Frame.Length, s.BytesToRadio);

        s.Tone.Stop();   // its release ramp brings the microphone back in: held
        s.Send(5);
        Assert.Equal(5 * Frame.Length, s.BytesToRadio);
    }

    // ── Capture carries on (#565) ───────────────────────────────────────

    [Fact]
    public void Local_capture_metering_and_the_sent_audio_tap_keep_receiving_samples_during_the_hold()
    {
        using var s = new Station();
        int tapped = 0, encoded = 0;
        var meter = new LufsMeter();
        var pipeline = new TxFramePipeline
        {
            Meter = meter,
            Encode = b => { encoded++; return Frame; },
            Handler = s.SendAsHandler,
        };
        pipeline.BeforeEncode += (b, n, r) => tapped++;

        Assert.False(meter.HasRecentData, "positive control: the meter has measured nothing yet");
        var buffer = new float[480];
        for (int i = 0; i < 20; i++)
        {
            for (int j = 0; j < buffer.Length; j++) buffer[j] = 0.25f * (float)Math.Sin(j * 0.1);
            pipeline.Emit(buffer, buffer.Length, 24000);
        }

        Assert.True(meter.HasRecentData, "the loudness meter stopped measuring during the hold");
        Assert.Equal(20, tapped);
        Assert.Equal(20, encoded);
        Assert.Equal(0, s.BytesToRadio);
    }

    // ── Where the hold lives, and where the notices come from ───────────

    private static string Source(params string[] parts) =>
        File.ReadAllText(Path.Combine(FlexBasePartials.RepoRoot(), Path.Combine(parts)));

    [Fact]
    public void The_hold_is_asked_at_exactly_one_place_the_send_and_never_on_the_receive_path()
    {
        int calls = 0;
        foreach (var (path, text) in FlexBasePartials.Files())
        {
            if (path.EndsWith("FlexBase.MicFrameHold.cs", StringComparison.Ordinal)) continue;
            calls += Regex.Matches(text, @"\bMicFrameHeld\(\)").Count;
        }
        Assert.Equal(1, calls);

        string remote = Source("Radios", "FlexBase.RemoteAudio.cs");
        Match send = Regex.Match(remote, @"private void sendOpusInput\(byte\[\] data\)\s*\{\s*if \(MicFrameHeld\(\)\) return;");
        Assert.True(send.Success, "the hold must be the first line of sendOpusInput");
    }

    [Fact]
    public void The_hold_never_stops_the_capture_or_touches_receive_audio()
    {
        string hold = Source("Radios", "FlexBase.MicFrameHold.cs");
        foreach (string forbidden in new[] { "stopOpusInputChannel", "opusOutputChannel", "PortAudioStream",
                                             "TXInhibit", "SimpleVOXEnable", "Vox =" })
            Assert.DoesNotContain(forbidden, hold, StringComparison.Ordinal);
    }

    [Fact]
    public void The_application_hands_the_hold_its_callsign_source_once_the_operator_list_exists()
    {
        // #1407: the same reading the doors use, handed in right after the
        // list is built, so every notice the list raises can read it.
        //
        // Read as CODE, not text (repair 1): comment lines and trailing
        // comments are dropped first, so a commented-out assignment is not an
        // assignment, and the assignment must be the very next statement after
        // the list is built, at the same indent, so no If, Return or Exit can
        // sit between them and make it unreachable or conditional.
        //
        // Repair 2: and both lines sit at their method's TOP level, with no
        // Return, Exit, Throw or GoTo at that level before them, so a block
        // wrapping BOTH lines (Codex's If False mutation) or an early exit
        // above them is refused too. One predicate, StartupHandsTheSourceIn,
        // serves this pin and its control below.
        string[] code = VbCodeLines(Source("globals.vb"));
        Assert.True(Array.FindIndex(code, l => l.Trim() == "Operators = New PersonalData(BaseConfigDir)") >= 0,
            "positive control: the operator list is built in globals.vb");
        Assert.True(StartupHandsTheSourceIn(code, out string why), why);
        Assert.Equal(1, code.Count(l => Regex.IsMatch(l, @"MicHoldCallsignSource\s*=")));
    }

    [Fact]
    public void Control_the_startup_pin_rejects_a_commented_out_conditional_or_unreachable_assignment()
    {
        // The SAME predicate as the pin above, on shapes of the same lines:
        // only the first is wired.
        const string method = "    Friend Sub GetConfigInfo()\n        Foo()\n";
        const string built = "        Operators = New PersonalData(BaseConfigDir)\n";
        const string handed = "Radios.FlexBase.MicHoldCallsignSource = AddressOf currentOperatorCallsign";
        Assert.True(Wired(method + built + "        ' a comment\n\n        " + handed + " ' trailing\n    End Sub\n"));
        Assert.False(Wired(method + built + "        ' " + handed + "\n        Foo()\n    End Sub\n"));
        Assert.False(Wired(method + built + "        If False Then\n            " + handed + "\n        End If\n    End Sub\n"));
        // Repair 2, the shapes Codex's recheck found passing: one block around
        // both lines, and an exit before both.
        Assert.False(Wired(method + "        If False Then\n    " + built + "            " + handed + "\n        End If\n    End Sub\n"));
        Assert.False(Wired(method + "        If False Then\n" + built + "        " + handed + "\n        End If\n    End Sub\n"));
        // A block opened and closed above the list leaves it unconditional.
        Assert.True(Wired(method + "        If x Then\n            Foo()\n        End If\n        Try\n            Foo()\n        Catch\n        End Try\n" + built + "        " + handed + "\n    End Sub\n"));
        Assert.False(Wired(method + "        Return\n" + built + "        " + handed + "\n    End Sub\n"));
        Assert.False(Wired(method + "        Exit Sub\n" + built + "        " + handed + "\n    End Sub\n"));
        // A lambda's own Return, deeper than the method's top level, is not an exit.
        Assert.True(Wired(method + "        X = Sub()\n                Return\n            End Sub\n" + built + "        " + handed + "\n    End Sub\n"));

        static bool Wired(string vb) => StartupHandsTheSourceIn(VbCodeLines(vb), out _);
    }

    /// <summary>
    /// The startup wiring, read as code: the assignment is the very next
    /// statement after the list is built, at the same indent; both sit at their
    /// method's top level (the nearest less-indented code line above them is
    /// the method's own declaration); and nothing at that level above them
    /// leaves the method first.
    /// </summary>
    private static bool StartupHandsTheSourceIn(string[] code, out string why)
    {
        const string handed = "Radios.FlexBase.MicHoldCallsignSource = AddressOf currentOperatorCallsign";
        int built = Array.FindIndex(code, l => l.Trim() == "Operators = New PersonalData(BaseConfigDir)");
        if (built < 0) { why = "the operator list is not built"; return false; }
        if (built + 1 >= code.Length || code[built + 1].Trim() != handed)
        { why = "the assignment is not the next statement after the list is built"; return false; }
        int level = Indent(code[built]);
        if (Indent(code[built + 1]) != level) { why = "the assignment is not at the list's indent"; return false; }
        // Find the method: the nearest less-indented code line above must be
        // its declaration, or the list is built inside a block.
        int declared = -1;
        for (int i = built - 1; i >= 0 && declared < 0; i--)
        {
            if (Indent(code[i]) >= level) continue;
            string line = code[i].Trim();
            if (!Regex.IsMatch(line, @"^((Public|Private|Friend|Protected|Shared|Overrides|Overridable|Async)\s+)*(Sub|Function)\s+\w+\s*\("))
            { why = "the list is built inside a block, not at its method's top level: " + line; return false; }
            declared = i;
        }
        if (declared < 0) { why = "no method declaration above the list"; return false; }
        // Walk the method's top level down to the list. A block opened at that
        // indent and not yet closed (an If False Then at the same indent as the
        // lines it wraps) means the lines are conditional; an exit at that
        // indent outside any block means they may never run. Multi-line lambdas
        // close deeper, so only these statement blocks are counted.
        int depth = 0;
        for (int i = declared + 1; i < built; i++)
        {
            if (Indent(code[i]) != level) continue;
            string line = code[i].Trim();
            if (Regex.IsMatch(line, @"^End\s+(If|While|Select|Try|Using|With|SyncLock)\b") || Regex.IsMatch(line, @"^(Next|Loop)\b"))
                depth--;
            else if (Regex.IsMatch(line, @"^(ElseIf\b|Else\b|Catch\b|Finally\b|Case\b)"))
                continue;
            else if ((Regex.IsMatch(line, @"^If\b") && Regex.IsMatch(line, @"\bThen$"))
                     || Regex.IsMatch(line, @"^(For|Do|While|Select\s+Case|Try|Using|With|SyncLock)\b"))
                depth++;
            else if (depth == 0 && Regex.IsMatch(line, @"^(Return\b|Exit\s+(Sub|Function)\b|Throw\b|GoTo\b)"))
            { why = "the method can leave before the list is built: " + line; return false; }
        }
        if (depth != 0) { why = "the list is built inside a block opened at its own indent (depth " + depth + ")"; return false; }
        why = "";
        return true;
    }

    /// <summary>VB source as its statements' lines: comment lines and blank
    /// lines dropped, and a trailing <c>'</c> comment cut, outside string
    /// literals.</summary>
    private static string[] VbCodeLines(string vb)
    {
        var lines = new System.Collections.Generic.List<string>();
        foreach (string raw in vb.Replace("\r\n", "\n").Split('\n'))
        {
            bool inString = false;
            int cut = raw.Length;
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '"') inString = !inString;
                else if (raw[i] == '\'' && !inString) { cut = i; break; }
            }
            string line = raw.Substring(0, cut).TrimEnd();
            if (line.Trim().Length > 0) lines.Add(line);
        }
        return lines.ToArray();
    }

    private static int Indent(string line) => line.Length - line.TrimStart().Length;

    [Fact]
    public void The_hold_itself_never_asks_the_operator_list_or_the_rigs_provider_for_the_callsign()
    {
        string hold = Source("Radios", "FlexBase.MicFrameHold.cs");
        Match reason = Regex.Match(hold, @"internal string MicHoldReason\(\)\s*\{(?<body>.*?)\n        \}", RegexOptions.Singleline);
        Assert.True(reason.Success, "positive control: MicHoldReason was found");
        string body = Regex.Replace(reason.Groups["body"].Value, @"//[^\n]*", "");
        Assert.DoesNotContain("OperatorCallsignMissing", body, StringComparison.Ordinal);
        Assert.DoesNotContain("CallsignMissing(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("GetOperatorCallsign(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("GetOperatorCallsign?.Invoke", body, StringComparison.Ordinal);
    }

    [Fact]
    public void The_Fix_tools_quiet_callsign_question_refuses_when_it_cannot_be_answered()
    {
        // #1407: its catch said "a callsign is present", the sending side. The
        // line is pinned here; the next test reaches the catch in behaviour,
        // because OperatorCallsignMissing CAN throw (its warning is direct).
        string fixer = Source("Radios", "ChainChecks", "FixerTransmitAudioBoundary.cs");
        Match quiet = Regex.Match(fixer, @"private static bool CallsignMissingSilently\(FlexBase rig\)\s*\{(?<body>.*?)\n        \}", RegexOptions.Singleline);
        Assert.True(quiet.Success, "positive control: CallsignMissingSilently was found");
        string body = Regex.Replace(quiet.Groups["body"].Value, @"//[^\n]*", "");
        Assert.Contains("try { return rig.OperatorCallsignMissing; } catch { return true; }", body, StringComparison.Ordinal);
    }

    [Fact]
    public void The_Fix_tools_quiet_callsign_question_is_reached_and_refuses_when_the_warning_throws()
    {
        using var tracing = new TracingOnScope();
        using var s = new Station(FakeCall);
        var quiet = typeof(Radios.ChainChecks.FixerTransmitAudioBoundary)
            .GetMethod("CallsignMissingSilently", BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.False((bool)quiet.Invoke(null, new object[] { s.Rig })!);   // positive control: a callsign is present

        using var listener = new ThrowingTraceListener(Environment.CurrentManagedThreadId);
        Trace.Listeners.Add(listener);
        try
        {
            s.OnRead = n => throw new ArgumentOutOfRangeException("index", "the list changed under the read");
            // Positive control: the property itself throws, so the catch is reached.
            Assert.Throws<InvalidOperationException>(() => s.Rig.OperatorCallsignMissing);
            Assert.True((bool)quiet.Invoke(null, new object[] { s.Rig })!);
        }
        finally { Trace.Listeners.Remove(listener); }
    }

    [Fact]
    public void The_operator_list_tells_the_hold_when_the_operator_changes_or_is_edited()
    {
        string data = Source("PersonalData.vb");
        Match currentId = Regex.Match(data,
            @"Public Property CurrentID As Integer.*?Set\(value As Integer\)(?<body>.*?)End Set", RegexOptions.Singleline);
        Assert.True(currentId.Success);
        Assert.Contains("Radios.FlexBase.NoteTransmitRefusalMayHaveChanged()", currentId.Groups["body"].Value, StringComparison.Ordinal);

        Match report = Regex.Match(data, @"Friend Sub reportEvent\(\)(?<body>.*?)End Sub", RegexOptions.Singleline);
        Assert.True(report.Success);
        Assert.Contains("Radios.FlexBase.NoteTransmitRefusalMayHaveChanged()", report.Groups["body"].Value, StringComparison.Ordinal);
    }
}

/// <summary>
/// A real <see cref="FlexBase"/> holding a real FlexLib
/// <see cref="TXRemoteAudioStream"/>, with the production <c>sendOpusInput</c>
/// bound for a test to call as the audio callback does (#1385). The stream
/// counts every byte it is handed before it tries the network (there is none
/// here, and FlexLib catches the failure), so its count is "bytes sent to the
/// radio".
/// </summary>
internal class MicHoldStation : IDisposable
{
    internal static readonly byte[] Frame = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };

    internal readonly FlexBase Rig;
    internal readonly TXRemoteAudioStream Tx = new TXRemoteAudioStream(null);
    private readonly Func<string>? _callsign;
    private readonly Action<byte[]> _send;
    private readonly bool _handedSourceIn;
    private readonly Func<string>? _sourceBefore;

    /// <param name="callsign">Where the operator's callsign is read, or null to
    /// use <see cref="ReadCallsign"/>.</param>
    /// <param name="provider">False: no callsign provider installed at all.</param>
    /// <param name="handSourceIn">Also hand the same reading to the hold as
    /// <see cref="FlexBase.MicHoldCallsignSource"/>, as the application does at
    /// start (#1407), which takes the first reading; put back on dispose.</param>
    internal MicHoldStation(Func<string>? callsign, bool provider = true, bool handSourceIn = true)
    {
        _callsign = callsign;
        var parms = new FlexBase.OpenParms { ProgramName = "JJFlexTests", StationName = "MicFrameHold" };
        if (provider) parms.GetOperatorCallsign = () => _callsign != null ? _callsign() : ReadCallsign();
        if (provider && handSourceIn)
        {
            _handedSourceIn = true;
            _sourceBefore = FlexBase.MicHoldCallsignSource;
            FlexBase.MicHoldCallsignSource = parms.GetOperatorCallsign;
        }
        Rig = new FlexBase(parms);
        typeof(FlexBase).GetField("opusInputChannel", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(Rig, new FlexBase.audioChannelData(Tx, "MicHoldStation"));
        var m = typeof(FlexBase).GetMethod("sendOpusInput", BindingFlags.Instance | BindingFlags.NonPublic)!;
        _send = (Action<byte[]>)Delegate.CreateDelegate(typeof(Action<byte[]>), Rig, m);
    }

    protected virtual string ReadCallsign() => "";

    /// <summary>The production send, as the audio callback calls it.</summary>
    internal void Send(int frames = 5)
    {
        for (int i = 0; i < frames; i++) _send(Frame);
    }

    /// <summary>Send <paramref name="frames"/> and return how many bytes reached the radio's stream.</summary>
    internal int SendAndCount(int frames = 5)
    {
        int before = BytesToRadio;
        Send(frames);
        return BytesToRadio - before;
    }

    internal Audio.OpusCallback SendAsHandler => d => _send(d);

    /// <summary>Bytes handed to the radio's transmit stream so far.</summary>
    internal int BytesToRadio =>
        (int)typeof(TXRemoteAudioStream).GetField("_byteSumTX", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(Tx)!;

    internal TxToneGenerator Tone =>
        (TxToneGenerator)typeof(FlexBase).GetField("txToneGen", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(Rig)!;

    /// <summary>The process-wide count of callsign readings started, read for
    /// positive controls: every notice starts one (#1407, repair 2: the
    /// reading's own word, no longer a separate counter, is what moves).</summary>
    internal static long ReadingsStarted =>
        FlexBase.ReadingNumber((long)typeof(FlexBase).GetField("_callsignReading", BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null)!);

    /// <summary>The callsign check switch's counter, read for positive
    /// controls that nothing else was published.</summary>
    internal static int SwitchNotices =>
        (int)typeof(FlexBase).GetField("_transmitRefusalNotices", BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null)!;

    public void Dispose()
    {
        Rig.Dispose();
        if (_handedSourceIn) FlexBase.MicHoldCallsignSource = _sourceBefore;
    }
}
