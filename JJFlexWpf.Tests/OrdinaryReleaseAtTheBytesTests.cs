using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1442 and #1419, repair round 8: the ORDINARY ends of our own carrier ask
/// about another station's carrier at the bytes too. Codex's re-check of round
/// 7 found push to talk's release, the lock's, the Tune carrier button's stop
/// and F12's clear still going out through the plain setters with no question.
/// Each route here meets Codex's schedule (a report naming another station
/// lands between the write's admission at the transport and its bytes) and its
/// control (no such report, and the write goes). The safety stops are the
/// exception, and a test holds them unconditional.
/// </summary>
/// <remarks>
/// <b>Windowless.</b> Every test asserts
/// <see cref="NoiseReductionPerChannelTests.AssertWindowless"/>, that the run
/// is silenced and that settings are isolated. The controller is real, with
/// speech and chirps off; the radio is a vendored <see cref="Radio"/> on a
/// fake transport that writes nowhere (<see cref="ReportingRadio"/>), its
/// queue run by hand.
/// </remarks>
public sealed class OrdinaryReleaseAtTheBytesTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const uint OtherStation = 0x7777;

    private readonly ReportingRadio _r = new();
    private readonly PttSafetyController _controller;
    private readonly List<string> _status = new();

    public OrdinaryReleaseAtTheBytesTests()
    {
        Lexicon.Load(Lexicon.Partitions);
        _controller = new PttSafetyController(() => _r.Rig, () => true,
            new PttConfig { ChirpEnabled = false, SpeechEnabled = false }, _status.Add);
        _r.Rig.SuppressSpeech = true;
        _r.QueueByHand();
    }

    public void Dispose()
    {
        _controller.Dispose();
        _r.Dispose();
    }

    private static void AssertTheDeskIsSafe()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
    }

    private void TxClient(uint handle) => typeof(Radio).GetField("_txClientHandle", Any)!.SetValue(_r.Radio, handle);

    private void AnotherStationReportsTransmitting()
    {
        TxClient(OtherStation);
        _r.Interlock(InterlockState.Transmitting);
    }

    private int WrittenCount(string command)
    {
        lock (_r.Transport.Written)
            return _r.Transport.Written.Count(w => w.Substring(w.IndexOf('|') + 1).Trim() == command);
    }

    private int Owed => (int)typeof(FlexBase).GetProperty("OwedOwnReleases", Any)!.GetValue(_r.Rig)!;

    /// <summary>
    /// Codex's schedule: <paramref name="release"/> is asked with no other
    /// station reported; between its admission at the transport and its bytes,
    /// <paramref name="foreign"/> decides whether another station's report
    /// lands. True when the write reached that window (the control).
    /// </summary>
    private bool TheReleaseMeetsAReportBetweenItsAdmissionAndItsBytes(string command, bool foreign, Action release)
    {
        bool reached = false, otherAtAdmission = true;
        _r.Transport.BeforeTheBytes = m =>
        {
            if (reached || m.Substring(m.IndexOf('|') + 1).Trim() != command) return;
            reached = true;
            otherAtAdmission = _r.Rig.ReadTuneStanding().AnotherStationTransmitting;
            if (foreign) AnotherStationReportsTransmitting();
        };
        try
        {
            release();
            _r.RunQueued();
        }
        finally { _r.Transport.BeforeTheBytes = null; }
        Assert.False(reached && otherAtAdmission, "control: the write's admission saw no other station");
        return reached;
    }

    private void OurPushToTalkKeyed()
    {
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        _r.RunQueued();
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);
        Assert.Equal(1, WrittenCount("xmit 1"));                             // control: our key went out
    }

    private void OurLockKeyed()
    {
        _r.Interlock(InterlockState.Ready);
        _controller.ToggleLock();
        _r.RunQueued();
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);
        Assert.Equal(1, WrittenCount("xmit 1"));
    }

    private void OurTuneUp()
    {
        _r.Interlock(InterlockState.Ready);
        _r.Rig.TxTune = true;
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("transmit tune 1"));                    // control: our tune went out
    }

    private void OurKeyUp()
    {
        _r.Interlock(InterlockState.Ready);
        _r.Rig.Transmit = true;
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("xmit 1"));
    }

    private void CwSentThisConnection()
    {
        typeof(FlexBase).GetField("cwx", Any)!.SetValue(_r.Rig, _r.Radio.GetCWX());
        typeof(FlexBase).GetField("_cwSentThisConnection", Any)!.SetValue(_r.Rig, true);
        _r.Interlock(InterlockState.Ready);
    }

    // ── Push to talk's ordinary release (PttUp → GoIdle → SetTx(false) → Transmit) ──

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Push_to_talk_released_over_another_stations_report_at_the_bytes_is_held_and_owed(bool foreign)
    {
        AssertTheDeskIsSafe();
        OurPushToTalkKeyed();
        Assert.True(TheReleaseMeetsAReportBetweenItsAdmissionAndItsBytes("xmit 0", foreign, _controller.PttUp),
            "control: the release reached its bytes");
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
        Assert.Equal(foreign ? 0 : 1, WrittenCount("xmit 0"));
        Assert.Equal(foreign ? 1 : 0, Owed);
    }

    // ── The lock's release (ToggleLock from Locked) ──

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_lock_released_over_another_stations_report_at_the_bytes_is_held_and_owed(bool foreign)
    {
        AssertTheDeskIsSafe();
        OurLockKeyed();
        Assert.True(TheReleaseMeetsAReportBetweenItsAdmissionAndItsBytes("xmit 0", foreign, _controller.ToggleLock));
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
        Assert.Equal(foreign ? 0 : 1, WrittenCount("xmit 0"));
        Assert.Equal(foreign ? 1 : 0, Owed);
    }

    // ── The Transmit setter itself (the Transmit button, the automatic tuner's stop, a voice message's key) ──

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_transmit_setters_off_over_another_stations_report_at_the_bytes_is_held_and_owed(bool foreign)
    {
        AssertTheDeskIsSafe();
        OurKeyUp();
        Assert.True(TheReleaseMeetsAReportBetweenItsAdmissionAndItsBytes("xmit 0", foreign, () => _r.Rig.Transmit = false));
        Assert.Equal(foreign ? 0 : 1, WrittenCount("xmit 0"));
        Assert.Equal(foreign ? 1 : 0, Owed);
    }

    [Fact]
    public void The_held_transmit_off_goes_when_the_other_stations_carrier_is_reported_gone()
    {
        AssertTheDeskIsSafe();
        OurKeyUp();
        TheReleaseMeetsAReportBetweenItsAdmissionAndItsBytes("xmit 0", foreign: true, () => _r.Rig.Transmit = false);
        Assert.Equal(1, Owed);
        _r.Interlock(InterlockState.Ready);                                  // its carrier gone; the handle left as it was
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("xmit 0"));
        Assert.Equal(0, Owed);
    }

    // ── The Tune carrier button's stop (the TxTune setter) ──

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_tune_carrier_buttons_stop_over_another_stations_report_at_the_bytes_is_held_and_owed(bool foreign)
    {
        AssertTheDeskIsSafe();
        OurTuneUp();
        Assert.True(TheReleaseMeetsAReportBetweenItsAdmissionAndItsBytes("transmit tune 0", foreign, () => _r.Rig.TxTune = false));
        Assert.Equal(foreign ? 0 : 1, WrittenCount("transmit tune 0"));
        Assert.Equal(foreign ? 1 : 0, Owed);
    }

    // ── F12 (StopCW → the queue's stop → the clear of our CW queue) ──

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void F12s_clear_over_another_stations_report_at_the_bytes_is_held_and_owed(bool foreign)
    {
        AssertTheDeskIsSafe();
        CwSentThisConnection();
        Assert.True(TheReleaseMeetsAReportBetweenItsAdmissionAndItsBytes("cwx clear", foreign, _r.Rig.StopCW));
        Assert.Equal(foreign ? 0 : 1, WrittenCount("cwx clear"));
        Assert.Equal(foreign ? 1 : 0, Owed);
    }

    // ── The Fix tool's ordinary end (TransmitKillSwitch.ReleaseCarrier) ──

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_fix_tools_own_end_over_another_stations_report_at_the_bytes_is_held(bool foreign)
    {
        AssertTheDeskIsSafe();
        OurKeyUp();
        Assert.True(TheReleaseMeetsAReportBetweenItsAdmissionAndItsBytes("xmit 0", foreign,
            () => TransmitKillSwitch.ReleaseCarrier(_r.Rig, TransmitKillSwitch.Carrier.Mox)));
        Assert.Equal(foreign ? 0 : 1, WrittenCount("xmit 0"));
    }

    // ── The named list: the safety stops stay unconditional ──

    [Fact]
    public void The_emergency_drop_still_sends_over_another_stations_carrier()
    {
        AssertTheDeskIsSafe();
        OurKeyUp();
        AnotherStationReportsTransmitting();
        TransmitKillSwitch.DropCarrier(_r.Rig, TransmitKillSwitch.Carrier.Mox);
        TransmitKillSwitch.DropCarrier(_r.Rig, TransmitKillSwitch.Carrier.Tune);
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("xmit 0"));                             // unconditional, as before this round
        Assert.Equal(0, Owed);
    }

    [Fact]
    public void A_safety_stop_of_push_to_talk_still_sends_over_another_stations_carrier()
    {
        AssertTheDeskIsSafe();
        OurPushToTalkKeyed();
        AnotherStationReportsTransmitting();
        // The time limits' and the reflected-power cut's GoIdle, safetyStop set.
        typeof(PttSafetyController).GetMethod("GoIdle", Any)!.Invoke(_controller,
            new object?[] { "", false, null, false, false, true });
        _r.RunQueued();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
        Assert.Equal(1, WrittenCount("xmit 0"));
        Assert.Equal(0, Owed);
    }

    [Fact]
    public void Control_the_same_push_to_talk_idle_without_safetyStop_is_held()
    {
        AssertTheDeskIsSafe();
        OurPushToTalkKeyed();
        AnotherStationReportsTransmitting();
        typeof(PttSafetyController).GetMethod("GoIdle", Any)!.Invoke(_controller,
            new object?[] { "", false, null, false, false, false });
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("xmit 0"));
        Assert.Equal(1, Owed);
    }

    [Fact]
    public void The_controllers_safety_stops_are_exactly_its_time_limits_and_its_reflected_power_cut()
    {
        AssertTheDeskIsSafe();
        string text = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "JJFlexWpf", "PttSafetyController.cs"));
        // The four stops, plus the one helper the time limits and the cut call to
        // ask that same unkey before their trace line and earcon.
        Assert.Equal(5, CountOf(text, "safetyStop: true"));
        Assert.Contains("private void AskTheSafetyStopsUnkeyFirst() => SetTx(false, safetyStop: true);", text);
        foreach (string member in new[] { "EnterHardKillFromTimeout", "EndHoldAtLimit" })
        {
            int at = text.IndexOf("private void " + member + "()", StringComparison.Ordinal);
            Assert.True(at > 0, member);
            Assert.Contains("safetyStop: true", text.Substring(at, 800));
        }
        // Split so the Lexicon coverage scan does not read a test's pin as a key.
        Assert.Contains("GoIdle(Lexicon" + ".Get(\"audio.ptt.hard_limit\"), forceSpeech: true, safetyStop: true);", text);
        Assert.Contains("subject: Radios.Speech.SpeechSubject.ReflectedPowerCut, safetyStop: true);", text);
    }

    private static int CountOf(string text, string what)
    {
        int n = 0, at = 0;
        while ((at = text.IndexOf(what, at, StringComparison.Ordinal)) >= 0) { n++; at += what.Length; }
        return n;
    }

    private static string RepoRoot()
    {
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
