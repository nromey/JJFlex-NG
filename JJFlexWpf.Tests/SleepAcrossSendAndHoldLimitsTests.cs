using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Time asleep counts toward the transmit limits outside the push-to-talk
/// controller too (#1271, repair round 2). On .NET 11
/// <c>Environment.TickCount64</c> leaves out time asleep, so each of these
/// limits stopped counting while the computer slept: a recording send's
/// run-long limit, the system-wide push to talk watchdog's fifteen-minute
/// ceiling on a held key, a recording check's two-minute stop, and the tune
/// reminder that tells the operator a carrier is still up. Each now reads a
/// clock that counts sleep (<see cref="SleepInclusiveClock"/>), and each is
/// polled often enough that its first tick after a wake sees the time asleep.
/// </summary>
/// <remarks>
/// <para><b>A sleep, simulated.</b> Each limit's injectable clock is moved
/// forward with no tick in between, which is what a sleep looks like to the
/// app, and then the limit's own production tick runs once. The clocks start
/// at the real <c>Environment.TickCount64</c>, so a tick that read the
/// sleep-excluding clock instead would count only the few milliseconds the test
/// takes, and the test goes red.</para>
/// <para><b>Desk safety.</b> No window: every test asserts an MTA thread
/// first, where WPF refuses to build any element. <see cref="QuietRun"/> has
/// render off. The rig is an unconnected <see cref="FlexBase"/> whose transmit
/// writes go nowhere; the send's rig is a fake; the check's dialog is an
/// uninitialized object; no hook is installed.</para>
/// </remarks>
[Collection("SliceOverwriteWarning")]
public sealed class SleepAcrossSendAndHoldLimitsTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    private readonly FlexBase _rig;
    private readonly PttSafetyController _controller;
    private readonly long _start = Environment.TickCount64;
    private long _now;

    private readonly Func<long> _sendClockWas = VoiceMessageSender.ClockMs;
    private readonly Func<long> _watchClockWas = SystemWideKeys.WatchClockMs;
    private readonly Func<long> _checkClockWas;
    private readonly SystemWideKeySet _keysWere = SystemWideKeys.Current;
    private readonly Func<PttSafetyController?>? _sourceWas = SystemWideKeys.PttControllerSource;
    private CheckYourAudioDialog? _dialog;

    public SleepAcrossSendAndHoldLimitsTests()
    {
        Guard();
        Lexicon.Load(Lexicon.Partitions);
        _now = _start;
        _rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
        _controller = new PttSafetyController(() => _rig, () => true,
            new PttConfig { ChirpEnabled = false, SpeechEnabled = false });
        _checkClockWas = CheckClock;
    }

    public void Dispose()
    {
        VoiceMessageSender.ClockMs = _sendClockWas;
        SetSendField("_send", null);
        SystemWideKeys.WatchClockMs = _watchClockWas;
        Watch().Reset();
        SystemWideKeys.PttControllerSource = _sourceWas;
        SystemWideKeys.Apply(_keysWere);
        CheckClock = _checkClockWas;
        if (_dialog != null) DialogField("_session").SetValue(_dialog, null);
        if (_controller.IsTransmitting) _controller.EscapeUnlock();
        _controller.Dispose();
        _rig.Dispose();
    }

    // ---- plumbing, by name: a missing production member is a red test ----

    private static void Guard()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
    }

    /// <summary>The computer sleeps for <paramref name="ms"/>: the clocks move, nothing ticks.</summary>
    private void Sleep(long ms) => _now += ms;

    /// <summary>The computer is awake for <paramref name="ms"/> (the same clock, a tick follows).</summary>
    private void Awake(long ms) => _now += ms;

    private static void SetSendField(string name, object? value)
    {
        var f = typeof(VoiceMessageSender).GetField(name, AnyStatic);
        Assert.True(f != null, "production field VoiceMessageSender." + name + " is missing");
        f!.SetValue(null, value);
    }

    private static void SendTick()
    {
        var m = typeof(VoiceMessageSender).GetMethod("OnTick", AnyStatic);
        Assert.True(m != null, "production tick VoiceMessageSender.OnTick is missing");
        m!.Invoke(null, new object?[] { null, EventArgs.Empty });
    }

    private static SystemWidePttWatch Watch()
    {
        var f = typeof(SystemWideKeys).GetField("_watch", AnyStatic);
        Assert.True(f != null, "production field SystemWideKeys._watch is missing");
        return (SystemWidePttWatch)f!.GetValue(null)!;
    }

    private static void WatchTick()
    {
        var m = typeof(SystemWideKeys).GetMethod("WatchTick", AnyStatic);
        Assert.True(m != null, "production poll SystemWideKeys.WatchTick is missing");
        m!.Invoke(null, new object?[] { null });
    }

    private static readonly Type SessionType =
        typeof(CheckYourAudioDialog).GetNestedType("AudioCheckSession", BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("production type CheckYourAudioDialog.AudioCheckSession is missing");

    private static PropertyInfo CheckClockProperty()
    {
        var p = SessionType.GetProperty("KeyedClockMs", AnyStatic);
        Assert.True(p != null, "production clock AudioCheckSession.KeyedClockMs is missing");
        return p!;
    }

    private static Func<long> CheckClock
    {
        get => (Func<long>)CheckClockProperty().GetValue(null)!;
        set => CheckClockProperty().SetValue(null, value);
    }

    private static FieldInfo SessionField(string name)
    {
        var f = SessionType.GetField(name, Any);
        Assert.True(f != null, "production field AudioCheckSession." + name + " is missing");
        return f!;
    }

    private static FieldInfo DialogField(string name)
    {
        var f = typeof(CheckYourAudioDialog).GetField(name, Any);
        Assert.True(f != null, "production field CheckYourAudioDialog." + name + " is missing");
        return f!;
    }

    /// <summary>A recording's rig: the radio's transmit report is the test's to set.</summary>
    private sealed class FakeSendRig : IVoiceMessageRig
    {
        public readonly List<string> Calls = new();
        public bool RadioSaysTransmitting;
        public bool Transmit
        {
            get => RadioSaysTransmitting;
            set => Calls.Add(value ? "Transmit=true" : "Transmit=false");
        }
        public bool FilePlaying { get; set; }
        public bool FileReachedEnd { get; set; }
        public double FileSeconds { get; set; } = 60.0;
        public void FileStart() { Calls.Add("FileStart"); FilePlaying = true; }
        public void FileStartForVox() { Calls.Add("FileStartForVox"); FilePlaying = true; }
        public void FileStop() { Calls.Add("FileStop"); FilePlaying = false; }
        public void StopOwnStart() => FileStop();
        public void LetGoOfOwnKey() => Transmit = false;
        public bool VoxOn { get; set; }
    }

    /// <summary>A send of a 60-second recording, keyed by the send, going out on the sender's own timer.</summary>
    private (VoiceMessageSend Send, FakeSendRig Rig) ASendGoesOut()
    {
        VoiceMessageSender.ClockMs = () => _now;
        var rig = new FakeSendRig();
        var send = VoiceMessageSend.Begin(rig, "sleep test", VoiceMessageSender.ClockMs());
        Assert.True(send.WeKeyed, "positive control: the send keyed the radio");
        rig.RadioSaysTransmitting = true;   // the radio's echo
        SetSendField("_send", send);
        Awake(100);
        SendTick();
        Assert.False(send.Finished, "positive control: the send is going out");
        return (send, rig);
    }

    // ---- a recording send's run-long limit ----

    [Fact]
    public void A_send_the_computer_slept_through_is_ended_by_the_first_tick_after_waking()
    {
        Guard();
        var (send, rig) = ASendGoesOut();
        Awake(20_000);
        SendTick();
        Assert.False(send.Finished, "20 seconds into a 60-second recording, awake");
        Sleep(300_000);
        SendTick();
        Assert.True(send.Finished, "a send that slept 300 s past a 60-second recording is still going out");
        Assert.Equal(VoiceMessageOutcome.RanLong, send.Outcome);
        Assert.Equal("Transmit=false", rig.Calls[^1]);   // the send unkeyed what it keyed
    }

    [Fact]
    public void A_send_waking_inside_its_length_carries_on()
    {
        Guard();
        var (send, _) = ASendGoesOut();
        Sleep(30_000);
        SendTick();
        Assert.False(send.Finished, "a short sleep inside the recording's length must not end the send");
    }

    // ---- the system-wide push to talk watchdog ----

    private void AHeldKeyTheWatchSees()
    {
        SystemWideKeys.Apply(new SystemWideKeySet(false, true, System.Windows.Forms.Keys.None,
                                                  System.Windows.Forms.Keys.F24, System.Windows.Forms.Keys.None));
        SystemWideKeys.PttControllerSource = () => _controller;
        SystemWideKeys.WatchClockMs = () => _now;
        _controller.PttDown();
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);   // positive control: held
        var watch = Watch();
        watch.Reset();
        watch.NoteDown(SystemWideKeys.WatchClockMs());   // as the hook stamps a press
        Awake(SystemWidePttWatch.PollMs);
        WatchTick();
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);   // positive control: the poll leaves a fresh hold
    }

    [Fact]
    public void A_held_key_that_sleeps_past_the_watchdogs_ceiling_is_dropped_by_the_first_poll_after_waking()
    {
        Guard();
        Assert.False(SystemWideKeys.Installed, "precondition: no hook is installed in the test process");
        AHeldKeyTheWatchSees();
        Sleep(SystemWidePttWatch.MaxHoldMs);
        WatchTick();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
    }

    [Fact]
    public void A_held_key_waking_inside_the_watchdogs_ceiling_is_left_alone()
    {
        Guard();
        Assert.False(SystemWideKeys.Installed, "precondition: no hook is installed in the test process");
        AHeldKeyTheWatchSees();
        Sleep(SystemWidePttWatch.MaxHoldMs / 2);
        WatchTick();
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);
    }

    // ---- a recording check's own stop ----

    /// <summary>
    /// A Record and play back check, keyed as StartAsync leaves it, as the
    /// window's session (the pattern of <see cref="ReferenceEndSpeechTests"/>),
    /// keyed <paramref name="keyedSecondsAgo"/> ago on the check's clock.
    /// </summary>
    private object ARecordingCheckIsKeyed(double keyedSecondsAgo)
    {
        CheckClock = () => _now;
        _dialog = (CheckYourAudioDialog)RuntimeHelpers.GetUninitializedObject(typeof(CheckYourAudioDialog));
        DialogField("_rig").SetValue(_dialog, _rig);
        DialogField("_checkPlayTargets").SetValue(_dialog, new HashSet<SliceRecorderTarget>());
        DialogField("_checkStarts").SetValue(_dialog, new AudioCheckStartGate());
        var session = RuntimeHelpers.GetUninitializedObject(SessionType);
        SessionField("_owner").SetValue(session, _dialog);
        SessionField("_ptt").SetValue(session, _controller);
        SessionField("_changedRig").SetValue(session, _rig);
        SessionField("_method").SetValue(session, AudioCheckListenMethods.RecordPlayback);
        SessionField("_recorderTarget").SetValue(session, SliceRecorderTarget.Letter('A'));
        SessionField("_restores").SetValue(session, Activator.CreateInstance(SessionField("_restores").FieldType));
        SessionField("_keyedAtMs").SetValue(session, _now - (long)(keyedSecondsAgo * 1000));
        SessionField("_watcher").SetValue(session, Activator.CreateInstance(SessionField("_watcher").FieldType));
        _controller.KeyForCheck();
        Assert.True(_controller.IsTransmitting, "positive control: the check keyed");
        SessionField("_ownKeying").SetValue(session, CheckYourAudioDialog.ReferenceKeying.Now(_rig, _controller));
        SessionField("_phase").SetValue(session, Enum.Parse(SessionField("_phase").FieldType, "Keyed"));
        SessionType.GetProperty("Active", Any)!.SetValue(session, true);
        DialogField("_session").SetValue(_dialog, session);
        return session;
    }

    private static void CheckTick(object session)
    {
        var m = SessionType.GetMethod("Watcher_Tick", Any);
        Assert.True(m != null, "production tick AudioCheckSession.Watcher_Tick is missing");
        m!.Invoke(session, new object?[] { null, EventArgs.Empty });
    }

    [Fact]
    public void A_recording_check_that_sleeps_past_its_stop_is_unkeyed_by_the_first_tick_after_waking()
    {
        Guard();
        var session = ARecordingCheckIsKeyed(keyedSecondsAgo: 20);
        CheckTick(session);
        Assert.True(_controller.IsTransmitting, "positive control: 20 seconds into a two-minute recording check, awake");
        Sleep(300_000);
        CheckTick(session);
        Assert.False(_controller.IsTransmitting, "a recording check that slept 300 s past its two-minute stop is still keyed");
    }

    [Fact]
    public void A_recording_check_waking_inside_its_stop_stays_keyed()
    {
        Guard();
        var session = ARecordingCheckIsKeyed(keyedSecondsAgo: 20);
        Sleep(60_000);
        CheckTick(session);
        Assert.True(_controller.IsTransmitting, "a sleep that ends inside the two minutes must not end the check");
    }

    // ---- every one of these clocks counts sleep by default ----

    public static IEnumerable<object[]> TransmitClocks() => new[]
    {
        new object[] { "VoiceMessageSender.ClockMs" },
        new object[] { "SystemWideKeys.WatchClockMs" },
        new object[] { "MainWindow.TuneReminderClock" },
        new object[] { "AudioCheckSession.KeyedClockMs" },
    };

    [Theory]
    [MemberData(nameof(TransmitClocks))]
    public void Every_transmit_clock_outside_the_controller_counts_sleep_by_default(string clock)
    {
        Guard();
        Func<long> value = clock switch
        {
            "VoiceMessageSender.ClockMs" => _sendClockWas,
            "SystemWideKeys.WatchClockMs" => _watchClockWas,
            "MainWindow.TuneReminderClock" => (Func<long>)(typeof(MainWindow).GetProperty("TuneReminderClock", AnyStatic)
                ?? throw new InvalidOperationException("production clock MainWindow.TuneReminderClock is missing")).GetValue(null)!,
            "AudioCheckSession.KeyedClockMs" => _checkClockWas,
            _ => throw new ArgumentOutOfRangeException(nameof(clock)),
        };
        Assert.Equal(typeof(SleepInclusiveClock).GetMethod(nameof(SleepInclusiveClock.NowMs)), value.Method);
    }
}
