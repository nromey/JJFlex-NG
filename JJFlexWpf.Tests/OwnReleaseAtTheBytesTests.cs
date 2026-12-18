using System;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1442 and #1419, repair round 7: no key-up or clear of ours goes on the
/// wire over another station's carrier, on any route. Codex's re-check of
/// round 6 delivered a report naming another station between a release's
/// admission at the transport and its bytes, and the send release, the owned
/// MOX release, the teardown's tune off and the clear of our CW queue each
/// still went out. Every one now goes through one helper that asks at the
/// bytes; a release that question refuses is owed until the radio reports
/// that carrier gone, and a leftover handle with the radio reporting receive
/// does not hold it.
/// </summary>
/// <remarks>
/// <b>Windowless.</b> Every test asserts
/// <see cref="NoiseReductionPerChannelTests.AssertWindowless"/>, that the run
/// is silenced and that settings are isolated. The radio is a vendored
/// <see cref="Radio"/> on a fake transport that writes nowhere
/// (<see cref="ReportingRadio"/>), its queue run by hand.
/// </remarks>
public sealed class OwnReleaseAtTheBytesTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const uint OtherStation = 0x7777;

    private readonly ReportingRadio _r = new();

    public OwnReleaseAtTheBytesTests()
    {
        Lexicon.Load(Lexicon.Partitions);
        _r.Rig.SuppressSpeech = true;
        _r.QueueByHand();
    }

    public void Dispose() => _r.Dispose();

    private static void AssertTheDeskIsSafe()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
    }

    private void TxClient(uint handle) => typeof(Radio).GetField("_txClientHandle", Any)!.SetValue(_r.Radio, handle);

    /// <summary>Another station takes the transmitter: its report on this connection.</summary>
    private void AnotherStationReportsTransmitting()
    {
        TxClient(OtherStation);
        _r.Interlock(InterlockState.Transmitting);
    }

    /// <summary>Every command written whose text is <paramref name="command"/>, in order.</summary>
    private int WrittenCount(string command)
    {
        lock (_r.Transport.Written)
            return _r.Transport.Written.Count(w => w.Substring(w.IndexOf('|') + 1).Trim() == command);
    }

    private int RigInt(string name) => (int)typeof(FlexBase).GetField(name, Any)!.GetValue(_r.Rig)!;
    private int Owed => (int)typeof(FlexBase).GetProperty("OwedOwnReleases", Any)!.GetValue(_r.Rig)!;

    /// <summary>Our own key, through a send's admission, written: the control that a key of ours is up.</summary>
    private object OurSendKeyed()
    {
        _r.Interlock(InterlockState.Ready);
        object admission = _r.Rig.TransmitAdmissionNow();
        _r.Rig.TransmitAdmitted(admission, true, "test: a send's key");
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("xmit 1"));                             // control: our key went out
        return admission;
    }

    /// <summary>Our own tune carrier, written.</summary>
    private void OurTuneUp()
    {
        _r.Interlock(InterlockState.Ready);
        _r.Rig.TxTune = true;
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("transmit tune 1"));                    // control: our tune went out
    }

    /// <summary>The teardown's own tune release (ownCarrierOnly), as UnkeyBeforePuttingBack queues it.</summary>
    private void TeardownTuneOff() =>
        typeof(FlexBase).GetMethod("EnqueueTuneWrite", Any, new[] { typeof(bool), typeof(string), typeof(Action), typeof(bool) })!
            .Invoke(_r.Rig, new object?[] { false, "teardown tune", null, true });

    /// <summary>The teardown's clear of our CW queue, on a connection that has sent CW.</summary>
    private void TeardownCwClear()
    {
        typeof(FlexBase).GetField("cwx", Any)!.SetValue(_r.Rig, _r.Radio.GetCWX());
        typeof(FlexBase).GetField("_cwSentThisConnection", Any)!.SetValue(_r.Rig, true);
        _r.Interlock(InterlockState.Ready);
        typeof(FlexBase).GetMethod("EnqueueOwnCwClear", Any)!.Invoke(_r.Rig, new object[] { _r.Radio, "test teardown" });
    }

    /// <summary>
    /// Codex's schedule: <paramref name="release"/> is asked with no other
    /// station reported; between its admission at the transport and its bytes,
    /// <paramref name="foreign"/> decides whether another station's report
    /// lands. Returns whether the write reached that window (the control).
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

    // ── The send release (voice message, slice send, box send: TransmitAdmitted) ──

    [Fact]
    public void A_sends_release_meeting_another_stations_report_before_its_bytes_is_not_written()
    {
        AssertTheDeskIsSafe();
        object admission = OurSendKeyed();
        Assert.True(TheReleaseMeetsAReportBetweenItsAdmissionAndItsBytes("xmit 0", foreign: true,
            () => _r.Rig.TransmitAdmitted(admission, false, "test: a send's unkey")), "control: the release reached its bytes");
        Assert.Equal(0, WrittenCount("xmit 0"));                             // no key-up over the other station's carrier
        Assert.Equal(1, Owed);                                                // owed, not forgotten
    }

    [Fact]
    public void Control_a_sends_release_with_no_other_station_is_written()
    {
        AssertTheDeskIsSafe();
        object admission = OurSendKeyed();
        Assert.True(TheReleaseMeetsAReportBetweenItsAdmissionAndItsBytes("xmit 0", foreign: false,
            () => _r.Rig.TransmitAdmitted(admission, false, "test: a send's unkey")));
        Assert.Equal(1, WrittenCount("xmit 0"));
        Assert.Equal(0, Owed);
    }

    // ── The owned MOX release (Disconnect's and the push to talk controller's: UnkeyOwnCarrier) ──

    [Fact]
    public void The_owned_unkey_meeting_another_stations_report_before_its_bytes_is_not_written()
    {
        AssertTheDeskIsSafe();
        OurSendKeyed();
        Assert.True(TheReleaseMeetsAReportBetweenItsAdmissionAndItsBytes("xmit 0", foreign: true,
            () => _r.Rig.UnkeyOwnCarrier("test teardown")), "control: the unkey reached its bytes");
        Assert.Equal(0, WrittenCount("xmit 0"));
        Assert.Equal(1, Owed);
    }

    [Fact]
    public void Control_the_owned_unkey_with_no_other_station_is_written()
    {
        AssertTheDeskIsSafe();
        OurSendKeyed();
        Assert.True(TheReleaseMeetsAReportBetweenItsAdmissionAndItsBytes("xmit 0", foreign: false,
            () => _r.Rig.UnkeyOwnCarrier("test teardown")));
        Assert.Equal(1, WrittenCount("xmit 0"));
    }

    // ── The teardown's own tune release (EnqueueTuneWrite, ownCarrierOnly) ──

    [Fact]
    public void The_teardowns_tune_off_meeting_another_stations_report_before_its_bytes_is_not_written()
    {
        AssertTheDeskIsSafe();
        OurTuneUp();
        Assert.True(TheReleaseMeetsAReportBetweenItsAdmissionAndItsBytes("transmit tune 0", foreign: true, TeardownTuneOff),
            "control: the tune off reached its bytes");
        Assert.Equal(0, WrittenCount("transmit tune 0"));
        Assert.Equal(1, Owed);
    }

    [Fact]
    public void Control_the_teardowns_tune_off_with_no_other_station_is_written()
    {
        AssertTheDeskIsSafe();
        OurTuneUp();
        Assert.True(TheReleaseMeetsAReportBetweenItsAdmissionAndItsBytes("transmit tune 0", foreign: false, TeardownTuneOff));
        Assert.Equal(1, WrittenCount("transmit tune 0"));
    }

    // ── The clear of our CW queue (EnqueueOwnCwClear) ──

    [Fact]
    public void The_cw_clear_meeting_another_stations_report_before_its_bytes_is_not_written()
    {
        AssertTheDeskIsSafe();
        Assert.True(TheReleaseMeetsAReportBetweenItsAdmissionAndItsBytes("cwx clear", foreign: true, TeardownCwClear),
            "control: the clear reached its bytes");
        Assert.Equal(0, WrittenCount("cwx clear"));
        Assert.Equal(1, Owed);
    }

    [Fact]
    public void Control_the_cw_clear_with_no_other_station_is_written()
    {
        AssertTheDeskIsSafe();
        Assert.True(TheReleaseMeetsAReportBetweenItsAdmissionAndItsBytes("cwx clear", foreign: false, TeardownCwClear));
        Assert.Equal(1, WrittenCount("cwx clear"));
    }

    // ── A stale handle does not hold our release forever (Codex's note) ──

    [Fact]
    public void A_leftover_handle_with_the_radio_reporting_receive_does_not_hold_our_release()
    {
        AssertTheDeskIsSafe();
        object admission = OurSendKeyed();
        // Another station's transmission ended; the radio reports READY and has
        // not replaced the handle it named then.
        TxClient(OtherStation);
        _r.Interlock(InterlockState.Ready);
        _r.Rig.TransmitAdmitted(admission, false, "test: a send's unkey");
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("xmit 0"));
        Assert.Equal(0, RigInt("OwnReleasesRefusedForAnotherStation"));
    }

    [Fact]
    public void A_release_refused_for_another_station_goes_when_the_radio_reports_that_carrier_gone()
    {
        AssertTheDeskIsSafe();
        object admission = OurSendKeyed();
        AnotherStationReportsTransmitting();                                  // before the release: refused at its first question
        _r.Rig.TransmitAdmitted(admission, false, "test: a send's unkey");
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("xmit 0"));
        Assert.Equal(1, Owed);

        _r.Interlock(InterlockState.Transmitting);                            // the other station still transmitting
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("xmit 0"));
        Assert.Equal(1, Owed);

        _r.Interlock(InterlockState.Ready);                                   // its carrier gone; the handle left as it was
        Assert.Equal(1, RigInt("OwedOwnReleasesQueuedAgain"));
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("xmit 0"));                             // our release, at last
        Assert.Equal(0, Owed);
    }

    [Fact]
    public void An_owed_release_queued_ahead_of_a_newer_key_goes_first_and_the_newer_key_follows()
    {
        // Until repair round 9 this pinned the owed release DROPPED at its run
        // because the newer key had been ASKED. Codex's re-check of round 8
        // showed that rule losing the release outright when the newer request
        // never went out, and round 9's rule is that only a request that
        // reached the bytes voids one. The newer key here was asked after the
        // owed release was queued, so it is queued behind it: our OFF goes,
        // and its ON follows, so it is not cut. The newer key that DOES go out
        // first voids the release (the test below, and
        // OwedReleaseNewestTests' controls).
        AssertTheDeskIsSafe();
        object admission = OurSendKeyed();
        AnotherStationReportsTransmitting();
        _r.Rig.TransmitAdmitted(admission, false, "test: a send's unkey");
        _r.RunQueued();
        Assert.Equal(1, Owed);

        _r.Interlock(InterlockState.Ready);
        TxClient(0);
        object again = _r.Rig.TransmitAdmissionNow();
        Assert.Equal(1, RigInt("OwedOwnReleasesQueuedAgain"));               // the Ready above queued it
        _r.Rig.TransmitAdmitted(again, true, "test: a newer send's key");
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("xmit 0"));                             // the owed release went
        Assert.Equal(2, WrittenCount("xmit 1"));                             // and the newer key after it
        lock (_r.Transport.Written)
        {
            var commands = _r.Transport.Written.Select(w => w.Substring(w.IndexOf('|') + 1).Trim()).ToList();
            Assert.Equal("xmit 1", commands.Last(c => c is "xmit 0" or "xmit 1"));   // the newer key is not cut
        }
    }

    [Fact]
    public void An_owed_release_is_not_queued_again_after_a_newer_key_of_ours()
    {
        AssertTheDeskIsSafe();
        object admission = OurSendKeyed();
        AnotherStationReportsTransmitting();
        _r.Rig.TransmitAdmitted(admission, false, "test: a send's unkey");
        _r.RunQueued();
        Assert.Equal(1, Owed);

        TxClient(0);
        object again = _r.Rig.TransmitAdmissionNow();
        _r.Rig.TransmitAdmitted(again, true, "test: a newer send's key");
        _r.RunQueued();
        _r.Interlock(InterlockState.Transmitting);                            // our newer key, reported
        _r.RunQueued();
        Assert.Equal(0, RigInt("OwedOwnReleasesQueuedAgain"));
        Assert.Equal(0, WrittenCount("xmit 0"));
        Assert.Equal(0, Owed);
    }

    [Fact]
    public void An_owed_teardown_tune_off_goes_when_the_other_stations_carrier_is_reported_gone()
    {
        AssertTheDeskIsSafe();
        OurTuneUp();
        AnotherStationReportsTransmitting();
        TeardownTuneOff();
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("transmit tune 0"));
        Assert.Equal(1, Owed);
        _r.Interlock(InterlockState.Ready);
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("transmit tune 0"));
        Assert.Equal(0, Owed);
    }

    [Fact]
    public void Every_own_release_and_clear_in_the_source_goes_through_the_one_helper()
    {
        // A source pin, beside the behaviour above: the four routes Codex named
        // and the two tune refusal offs all call ReleaseOwnCarrier, and nothing
        // outside the helper makes a pinned write that contention cannot refuse.
        AssertTheDeskIsSafe();
        string root = RepoRoot();
        string Read(string f) => System.IO.File.ReadAllText(System.IO.Path.Combine(root, "Radios", f));
        string pinned = Read("FlexBase.PinnedWrites.cs"), teardown = Read("FlexBase.TeardownUnkey.cs"), tune = Read("FlexBase.TuneAnswer.cs");
        Assert.Contains("ReleaseOwnCarrier(owner, connection, \"a send's own release", pinned);
        Assert.Contains("ReleaseOwnCarrier(owner, connection, \"the own-carrier unkey", teardown);
        Assert.Contains("ReleaseOwnCarrier(owner, connection, \"the clear of our CW queue\"", teardown);
        Assert.Contains("ReleaseOwnCarrier(owner, connection, \"the \" + what + \" off\"", tune);
        Assert.Contains("ReleaseOwnCarrier(radio, connection, \"the tune off behind a refused tune\"", tune);
        foreach (var file in System.IO.Directory.GetFiles(System.IO.Path.Combine(root, "Radios"), "*.cs"))
        {
            if (file.EndsWith("FlexBase.OwnRelease.cs", StringComparison.Ordinal) || file.EndsWith("FlexBase.PinnedWrites.cs", StringComparison.Ordinal)) continue;
            string text = System.IO.File.ReadAllText(file);
            Assert.DoesNotContain("unkeyOfOurs: true", text);
        }
    }

    private static string RepoRoot()
    {
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
