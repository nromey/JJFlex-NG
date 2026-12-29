using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Threading;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1567: once a box send has keyed the radio, an error in the steps between the
/// key and the send's timer no longer leaves it keyed with nothing watching. The
/// timer is what sees the recording end and lets the key go. On both roads the send
/// is recorded and timed first of all, before anything that can throw or wait.
/// </summary>
/// <remarks>
/// The production box road, <c>BeginBoxAsync</c>, with an unconnected
/// <see cref="FlexBase"/> whose writes go nowhere and a fake recording. The timer's
/// own tick is invoked; no dispatcher is pumped. No window: an MTA thread, asserted.
/// </remarks>
[Collection("TuneDoors")]
public sealed class SendKeyedAlwaysGetsItsTimerTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly Type Sender = typeof(VoiceMessageSender);

    private readonly FlexBase _rig = new(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
    private readonly Func<PttSafetyController?>? _sourceWas = AudioWorkshopDialog.PttControllerSource;
    private readonly FakeRecording _recording = new();

    public SendKeyedAlwaysGetsItsTimerTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Lexicon.Load(Lexicon.Partitions);
        TuneDoors.UpOverride = _ => false;
        VoiceMessageSender.WhoseOverride = _ => TransmissionOwner.Nobody;   // no radio here to read (#1590)
        ZeroPowerDoors.AtZeroOverride = (_, _) => false;
        ZeroPowerDoors.NoCallsignOverride = _ => false;
        AudioWorkshopDialog.PttControllerSource = null;
    }

    public void Dispose()
    {
        VoiceMessageSender.MakeTimerForTests = null;
        VoiceMessageSender.EndForConnection("the test is over");
        Assert.Null(Static("_send").GetValue(null));
        Static("_timer").SetValue(null, null);
        TuneDoors.UpOverride = null;
        VoiceMessageSender.WhoseOverride = null;
        ZeroPowerDoors.AtZeroOverride = null;
        ZeroPowerDoors.NoCallsignOverride = null;
        ZeroPowerDoors.Forget();
        AudioWorkshopDialog.PttControllerSource = _sourceWas;
        SpeechStateReset.Now();
        _rig.Dispose();
    }

    private sealed class FakeRecording : IVoiceMessageRig
    {
        public readonly List<string> Calls = new();
        public bool Transmit { get; set; }          // the radio's own report, the test's to set
        public bool FilePlaying { get; set; }
        public bool FileReachedEnd { get; set; }
        public double FileSeconds => 60.0;
        public bool VoxOn => false;
        public Action? Started;
        public void FileStart() { Calls.Add("start"); FilePlaying = true; Started?.Invoke(); }
        public void FileStartForVox() => FileStart();
        public void StopOwnStart() => FileStop();
        public void LetGoOfOwnKey() => Transmit = false;
        public Exception? StopThrows;
        public void FileStop()
        {
            Calls.Add("stop");
            FilePlaying = false;
            if (StopThrows != null) throw StopThrows;
        }
    }

    private static FieldInfo Static(string name)
    {
        var f = Sender.GetField(name, Any);
        Assert.True(f != null, "production field VoiceMessageSender." + name + " is missing");
        return f!;
    }

    private object Info(FlexBase rig, Action handOff)
    {
        var infoType = Sender.GetNestedType("SendInfo", Any)!;
        object info = Activator.CreateInstance(infoType, true)!;
        infoType.GetField("Kind", Any)!.SetValue(info, Enum.Parse(Sender.GetNestedType("SendKind", Any)!, "ComputerRecording"));
        infoType.GetField("What", Any)!.SetValue(info, "the computer recording test");
        infoType.GetField("Session", Any)!.SetValue(info, new SendSession(60));
        infoType.GetField("Rig", Any)!.SetValue(info, rig);
        infoType.GetField("HandOff", Any)!.SetValue(info, handOff);
        return info;
    }

    private Task KeyABoxSend(Action handOff, FlexBase? on = null) => KeyABoxSend(on ?? _rig, Info(on ?? _rig, handOff));

    private async Task KeyABoxSend(FlexBase rig, object info)
    {
        var begin = Sender.GetMethod("BeginBoxAsync", Any);
        Assert.True(begin != null, "production road VoiceMessageSender.BeginBoxAsync is missing");
        await (Task)begin!.Invoke(null, new object?[]
            { rig, info, _recording, false, (Action)(() => Assert.Fail("the send joined instead of keying")) })!;
    }

    /// <summary>The road of a send that does not key through the box: the radio is keyed by the send itself.</summary>
    private void KeyAPlainSend(ReportingRadio r, Action handOff)
    {
        r.QueueByHand();
        var begin = Sender.GetMethod("BeginAndLaunch", Any);
        Assert.True(begin != null, "production road VoiceMessageSender.BeginAndLaunch is missing");
        try
        {
            begin!.Invoke(null, new object[] { r.Rig, Info(r.Rig, handOff), "test",
                new TxAudioFile.Loaded { Mono = new float[4800], SampleRate = 48000, Name = "the test" } });
        }
        catch (TargetInvocationException ex) { throw ex.InnerException!; }
    }

    private static bool Sent(ReportingRadio r, string command)
    {
        lock (r.Transport.Written) return r.Transport.Written.Exists(w => w.Contains(command, StringComparison.Ordinal));
    }

    private static void Tick() => Sender.GetMethod("OnTick", Any)!.Invoke(null, new object?[] { null, EventArgs.Empty });

    private static bool Timed => ((DispatcherTimer?)Static("_timer").GetValue(null))?.IsEnabled == true;

    /// <summary>What was said while <paramref name="work"/> ran.</summary>
    private static async Task<List<string>> Said(Func<Task> work)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        await work();
        return ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).ToList();
    }

    private static string Sending => Lexicon.Get("audio.send.sending", ("what", "the computer recording test"),
        ("length", RecordingStore.DescribeLength(60)));

    private void TheSendRunsAndItsEndComes()
    {
        var send = (VoiceMessageSend?)Static("_send").GetValue(null);
        Assert.True(send != null, "the send keyed the radio and nothing is watching it");
        Assert.True(send!.WeKeyed);
        Assert.True(((DispatcherTimer?)Static("_timer").GetValue(null))?.IsEnabled == true, "the send has no timer");

        var tick = Sender.GetMethod("OnTick", Any)!;
        _recording.Transmit = true;                       // the radio reports the key
        tick.Invoke(null, new object?[] { null, EventArgs.Empty });
        Assert.False(send.Finished);
        _recording.FileReachedEnd = true;
        _recording.FilePlaying = false;
        for (int i = 0; i < 3 && !send.Finished; i++) tick.Invoke(null, new object?[] { null, EventArgs.Empty });
        Assert.Equal(VoiceMessageOutcome.Sent, send.Outcome);
        Assert.Null(Static("_send").GetValue(null));      // settled: the key let go, VOX given back
    }

    /// <summary>
    /// Codex's probe: the log's own listener throws at one of the sender's lines.
    /// A listener that throws and one that stalls are met the same way: no line
    /// written after the key reaches a listener on this thread.
    /// </summary>
    private sealed class ThrowsAt : TraceListener
    {
        private readonly string _at;
        internal ThrowsAt(string at) => _at = at;
        internal int Threw;
        public override void Write(string? message) { }
        public override void WriteLine(string? message)
        {
            if (message?.Contains(_at, StringComparison.Ordinal) != true) return;
            Threw++;
            throw new InvalidOperationException("the log would not take it");
        }
    }

    private static async Task WithTheLogRefusing(string line, Func<Task> work)
    {
        var listener = new ThrowsAt(line);
        bool on = JJTrace.Tracing.On;
        var level = JJTrace.Tracing.TheSwitch.Level;
        JJTrace.Tracing.On = true;
        JJTrace.Tracing.TheSwitch.Level = TraceLevel.Info;
        Trace.Listeners.Add(listener);
        try
        {
            Assert.Throws<InvalidOperationException>(() => JJTrace.Tracing.TraceLine("control: " + line, TraceLevel.Info));
            Assert.Equal(1, listener.Threw);
            await work();
            Assert.Equal(1, listener.Threw);                  // and the sender's own line never came this way
        }
        finally
        {
            Trace.Listeners.Remove(listener);
            JJTrace.Tracing.On = on;
            JJTrace.Tracing.TheSwitch.Level = level;
        }
    }

    [Fact]
    public Task A_log_that_throws_at_the_sending_line_leaves_a_box_send_running() =>
        WithTheLogRefusing("VoiceMessageSender: sending", async () =>
        {
            Assert.Equal(new[] { Sending }, await Said(() => KeyABoxSend(() => { })));
            TheSendRunsAndItsEndComes();
        });

    /// <summary>The lines of the two steps before it, written when what they took over from, or the notice, fails.</summary>
    [Theory]
    [InlineData("took over from did not stop")]
    [InlineData("its notice step failed")]
    public Task A_log_that_throws_at_a_failed_steps_own_line_leaves_a_box_send_running(string line) =>
        WithTheLogRefusing(line, async () =>
        {
            bool keyed = false, threw = false;
            AudioWorkshopDialog.PttControllerSource = () =>
            {
                if (keyed && !threw) { threw = true; throw new InvalidOperationException("no controller to ask"); }
                return null;
            };
            List<string> said = await Said(() => KeyABoxSend(() => { keyed = true; throw new InvalidOperationException("it would not stop"); }));
            Assert.True(threw, "control: both steps threw");
            Assert.Equal(new[] { Sending }, said);
            TheSendRunsAndItsEndComes();
        });

    [Fact]
    public Task A_log_that_throws_when_the_timer_will_not_start_does_not_keep_the_key() =>
        WithTheLogRefusing("its timer could not be started", async () =>
        {
            Static("_timer").SetValue(null, null);
            VoiceMessageSender.MakeTimerForTests = () => throw new InvalidOperationException("no timer to be had");
            await KeyABoxSend(() => { });
            Assert.Contains("stop", _recording.Calls);
            Assert.False(VoiceMessageSender.InFlight);
        });

    [Fact]
    public Task A_log_that_throws_at_the_sending_line_leaves_a_send_that_keyed_the_radio_itself_running() =>
        WithTheLogRefusing("VoiceMessageSender: sending", () =>
        {
            using var r = new ReportingRadio();
            KeyAPlainSend(r, () => { });
            try
            {
                Assert.True(((VoiceMessageSend?)Static("_send").GetValue(null))?.WeKeyed == true, "the send keyed the radio and nothing is watching it");
                Assert.True(Timed, "the send has no timer");
            }
            finally { VoiceMessageSender.Stop(); }
            return Task.CompletedTask;
        });

    /// <summary>A USB transmit slice with VOX on: a recording that flows to the radio may key it.</summary>
    private static void VoxOnAUsbTransmitSlice(ReportingRadio r)
    {
        const uint ours = 0x1A2B3C4D;
        static void Set(object of, string field, object value)
        {
            var f = of.GetType().GetField(field, Any);
            Assert.True(f != null, field + " is not where this test reaches it");
            f!.SetValue(of, value);
        }
        var slice = (Slice)Activator.CreateInstance(typeof(Slice), Any, null, new object[] { r.Radio }, null)!;
        typeof(Slice).GetProperty(nameof(Slice.Index))!.GetSetMethod(true)!.Invoke(slice, new object[] { 0 });
        typeof(Slice).GetProperty(nameof(Slice.ClientHandle))!.GetSetMethod(true)!.Invoke(slice, new object[] { ours });
        Set(slice, "_demodMode", "USB");
        Set(slice, "_isTransmitSlice", true);
        Set(r.Rig, "clientHandle", ours);
        var mine = (List<Slice>)typeof(FlexBase).GetField("mySlices", Any)!.GetValue(r.Rig)!;
        lock (mine) mine.Add(slice);
        Set(r.Rig, "_TXVFO", 0);
        Set(r.Radio, "_simpleVOXEnable", true);
        Assert.Equal(FlexBase.OffOnValues.on, r.Rig.Vox);
    }

    /// <summary>
    /// Codex's probe: the first line of all is the recording's own start, and with
    /// VOX on the recording is flowing to the radio by then. That line, too, never
    /// stands between the recording and the send being watched.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_log_that_throws_as_the_recording_starts_leaves_a_plain_send_watched(bool vox) =>
        WithTheLogRefusing("TxFileStart: ", () =>
        {
            using var r = new ReportingRadio();
            if (vox) VoxOnAUsbTransmitSlice(r);
            KeyAPlainSend(r, () => { });
            try
            {
                Assert.Equal(vox, r.Rig.TxFileFlowsWhileReceiving);
                Assert.True(((VoiceMessageSend?)Static("_send").GetValue(null))?.ViaVox == vox, "the recording is going out and nothing is watching it");
                Assert.True(Timed, "the send has no timer");
            }
            finally { VoiceMessageSender.Stop(); }
            Assert.False(r.Rig.TxFilePlaying);
            return Task.CompletedTask;
        });

    [Fact]
    public Task A_log_that_throws_as_the_recording_starts_leaves_a_box_send_running() =>
        WithTheLogRefusing("the test's recording starts", async () =>
        {
            _recording.Started = () => JJTrace.Tracing.TraceLine("the test's recording starts", TraceLevel.Info);
            await KeyABoxSend(() => { });
            TheSendRunsAndItsEndComes();
        });

    /// <summary>A box send that fails as it begins: the recording is stopped, and all the send held is given back.</summary>
    [Fact]
    public async Task A_box_send_that_fails_as_it_begins_gives_back_all_it_held()
    {
        object info = Info(_rig, () => Assert.Fail("handed off"));
        bool armed = false;
        _recording.Started = () =>
        {
            armed = TransmitKillSwitch.Armed;
            throw new InvalidOperationException("on purpose");
        };
        Assert.False(TransmitKillSwitch.Armed);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => KeyABoxSend(_rig, info));
        Assert.Equal("on purpose", error.Message);
        Assert.True(armed, "control: the kill switch watched this send");
        Assert.Equal(new[] { "start", "stop" }, _recording.Calls);
        Assert.Null(info.GetType().GetField("VoxPause", Any)!.GetValue(info));
        Assert.Null(info.GetType().GetField("Owned", Any)!.GetValue(info));
        Assert.False(TransmitKillSwitch.Armed);
        Assert.False(VoiceMessageSender.InFlight);
    }

    /// <summary>The controller asked for in the last step throws: the send is recorded and timed already.</summary>
    [Fact]
    public void A_last_step_that_throws_leaves_a_send_that_keyed_the_radio_itself_running()
    {
        using var r = new ReportingRadio();
        bool keyed = false, threw = false;
        AudioWorkshopDialog.PttControllerSource = () =>
        {
            if (!keyed || threw) return null;
            threw = true;
            throw new InvalidOperationException("no controller to ask");
        };
        KeyAPlainSend(r, () => keyed = true);
        try
        {
            Assert.True(threw, "control: the last step threw");
            Assert.True(((VoiceMessageSend?)Static("_send").GetValue(null))?.WeKeyed == true, "the send keyed the radio and nothing is watching it");
            Assert.True(Timed, "the send has no timer");
        }
        finally { VoiceMessageSender.Stop(); }
    }

    /// <summary>On both roads the send is on record, and timed, before the first step that is not its own.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_send_is_recorded_and_timed_before_anything_else_runs(bool box)
    {
        using var r = new ReportingRadio();
        bool recorded = false, timed = false;
        void HandOff()
        {
            recorded = Static("_send").GetValue(null) != null && VoiceMessageSender.InFlight;
            timed = Timed;
        }
        if (box) await KeyABoxSend(HandOff); else KeyAPlainSend(r, HandOff);
        VoiceMessageSender.Stop();
        Assert.True(recorded, "nothing was on record: Escape would have found nothing to stop");
        Assert.True(timed, "no timer was running");
    }

    /// <summary>
    /// No timer can be had: a send nobody can watch is stopped at once, and the
    /// key it put up goes down again, whether or not its recording stops cleanly.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task A_send_whose_timer_will_not_start_is_stopped_and_lets_its_key_go(bool box, bool theStopThrows)
    {
        using var r = new ReportingRadio();
        r.QueueByHand();
        Static("_timer").SetValue(null, null);
        bool keyedByThen = false, handedOff = false;
        VoiceMessageSender.MakeTimerForTests = () =>
        {
            r.RunQueued();                                    // the key is out on the air by now
            keyedByThen = Sent(r, "xmit 1");
            throw new InvalidOperationException("no timer to be had");
        };
        if (theStopThrows) _recording.StopThrows = new InvalidOperationException("the player would not stop");
        List<string> said = await Said(async () =>
        {
            if (box) await KeyABoxSend(() => handedOff = true, r.Rig); else KeyAPlainSend(r, () => handedOff = true);
        });
        Assert.True(keyedByThen, "control: the radio was keyed");
        r.RunQueued();
        Assert.True(Sent(r, "xmit 0"), "the radio was left keyed");
        if (box) Assert.Contains("stop", _recording.Calls); else Assert.False(r.Rig.TxFilePlaying, "the recording is still going out");
        Assert.False(VoiceMessageSender.InFlight);
        Assert.Null(Static("_current").GetValue(null));
        Assert.False(handedOff);
        Assert.DoesNotContain(Sending, said);
        Assert.Contains(Lexicon.Get("audio.send.stopped", ("what", "the computer recording test")), said);
    }

    /// <summary>
    /// The timer now runs while the rest of the start does. A tick that ends the
    /// send there, or a press that pauses it there, is not undone by that rest:
    /// nothing is watched or ridden for it, and "sending" is not said after its end.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_send_that_ends_before_its_start_is_done_stays_ended(bool box)
    {
        using var r = new ReportingRadio();
        var ptt = new PttSafetyController(() => r.Rig, () => true, new PttConfig { ChirpEnabled = false, SpeechEnabled = false });
        AudioWorkshopDialog.PttControllerSource = () => ptt;
        VoiceMessageSend? send = null;
        void EndIt()
        {
            send = (VoiceMessageSend?)Static("_send").GetValue(null);
            Assert.True(send != null, "nothing is on record yet");
            if (box) { _recording.Transmit = true; Tick(); _recording.FileReachedEnd = true; Tick(); }
            else { r.MoxCache(true); Tick(); r.MoxCache(false); Tick(); }        // interrupted
            Assert.True(send!.Finished, "control: the ticks ended it");
        }
        List<string> said = await Said(async () =>
        {
            if (box) await KeyABoxSend(EndIt); else KeyAPlainSend(r, EndIt);
        });
        Assert.NotNull(send);
        Assert.Equal(box ? VoiceMessageOutcome.Sent : VoiceMessageOutcome.Interrupted, send!.Outcome);
        Assert.Null(Static("_send").GetValue(null));
        Assert.Null(Static("_current").GetValue(null));
        Assert.Null(Static("_watchedBy").GetValue(null));
        Assert.Null(Static("_riddenBy").GetValue(null));
        Assert.False(VoiceMessageSender.InFlight);
        Assert.False(Timed);
        Assert.DoesNotContain(Sending, said);
        Assert.Single(said);                                  // how it ended, and nothing after it
    }

    /// <summary>
    /// The rising tone of a key on another slice, and the falling one it owes,
    /// belong to a send still going out: one already settled would owe a falling
    /// tone nobody plays.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_send_that_has_already_ended_owes_no_tone_for_the_other_slice(bool stillGoing)
    {
        object info = Info(_rig, () => { });
        var notice = typeof(TransmitSliceNotice.Notice).GetConstructors(Any)[0].Invoke(new object?[]
            { _rig, "a test", new SliceRoles("A", 14_200_000, true, "B", 14_210_000, false), false, false, null, null });
        Static("_current").SetValue(null, stillGoing ? info : null);
        try { Sender.GetMethod("KeyedWithNotice", Any)!.Invoke(null, new[] { info, notice }); }
        finally { Static("_current").SetValue(null, null); }
        Assert.Equal(stillGoing, info.GetType().GetField("KeyedElsewhere", Any)!.GetValue(info));
    }

    [Fact]
    public async Task A_send_paused_before_its_start_is_done_keeps_its_place()
    {
        List<string> said = await Said(() => KeyABoxSend(() => Sender.GetMethod("PauseRunning", Any)!.Invoke(null, null)));
        try
        {
            Assert.True(VoiceMessageSender.Paused, "its paused place was lost");
            Assert.Null(Static("_send").GetValue(null));
            Assert.DoesNotContain(Sending, said);
        }
        finally { VoiceMessageSender.Stop(); }
    }

    [Fact]
    public async Task Control_the_sentence_is_said_once_when_nothing_ends_the_send_early()
    {
        List<string> said = await Said(() => KeyABoxSend(() => { }));
        Assert.Equal(new[] { Sending }, said);
        VoiceMessageSender.Stop();
    }

    [Fact]
    public async Task Control_a_hand_off_that_works_runs_once_and_the_send_ends_at_its_end()
    {
        int handed = 0;
        await KeyABoxSend(() => handed++);
        Assert.Equal(1, handed);
        TheSendRunsAndItsEndComes();
    }

    [Fact]
    public async Task A_hand_off_that_throws_leaves_the_send_running_and_its_end_still_comes()
    {
        bool ran = false;
        await KeyABoxSend(() => { ran = true; throw new InvalidOperationException("the speakers would not stop"); });
        Assert.True(ran);
        TheSendRunsAndItsEndComes();
    }

    /// <summary>The other step between the key and the timer: noting what the send's notice said, and its tone.</summary>
    [Fact]
    public async Task A_notice_step_that_throws_after_the_key_leaves_the_send_running_too()
    {
        bool keyed = false, threw = false;
        AudioWorkshopDialog.PttControllerSource = () =>
        {
            if (keyed && !threw) { threw = true; throw new InvalidOperationException("no controller to ask"); }
            return null;
        };
        await KeyABoxSend(() => keyed = true);
        Assert.True(threw, "control: the step after the key threw");
        TheSendRunsAndItsEndComes();
    }
}
