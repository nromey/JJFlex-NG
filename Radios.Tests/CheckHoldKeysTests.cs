using System;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;
using Radios.Tests.StationConnect;

namespace Radios.Tests;

/// <summary>
/// While an Audio Check holds the transmitter, no key that is not the check's
/// own goes out (#1444, repair round nine, Codex's twelfth recheck, blocking 1).
/// A key asked during the hold is refused at its ask and is never recorded as a
/// key of ours; one asked before the hold and still queued when it began is
/// held at its run; and a refused key leaves nothing behind: FlexLib's Mox
/// cache, our own key request, and our key record are as they were.
/// </summary>
/// <remarks>
/// On the in-memory 8600 (<see cref="RadioCase"/>) with the real key path and a
/// real check power claim; the queue is drained by hand. Nothing keys a radio.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class CheckHoldKeysTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private readonly RadioConfigStaticsScope _scope = new(nameof(CheckHoldKeysTests));
    public void Dispose() => _scope.Dispose();

    private static void Drain(RadioCase c)
    {
        while (c.F.Rig.q.Count > 0) c.F.Rig.RunQueuedItem(c.F.Rig.q.Dequeue());
    }

    private static int Sent(RadioCase c, string command) => c.F.Vendor.Transport.Commands.Count(x => x == command);

    private static CheckPowerClaim OpenClaim(RadioCase c) =>
        new(c.F.Rig, c.F.Vendor.Radio, c.F.Vendor.Radio.CurrentCommandConnection, "key hold test");

    /// <summary>A check's claim held open until disposed, whatever the test's asserts do.</summary>
    private sealed class Held : IDisposable
    {
        internal readonly CheckPowerClaim Claim;
        internal Held(RadioCase c) => Claim = OpenClaim(c);
        public void Dispose() => Claim.Close();
    }

    /// <summary>Unkey whatever keyed and undo what the way armed, whatever the test's asserts do.</summary>
    private sealed class Asked : IDisposable
    {
        private readonly RadioCase _c;
        private readonly Action _undo;
        internal Asked(RadioCase c, string way) { _c = c; _undo = Ask(c, way); }
        public void Dispose()
        {
            _c.F.Rig.Transmit = false;
            Drain(_c);
            _undo();
        }
    }

    private static bool OwnKeyRequested(RadioCase c) =>
        (bool)typeof(FlexBase).GetField("_ownKeyRequested", Any)!.GetValue(c.F.Rig)!;

    /// <summary>Every way the app asks an ordinary key, as the operator's paths reach the rig.</summary>
    public static TheoryData<string> Ways => new() { "transmit", "kill switch", "voice message", "box send" };

    /// <summary>Ask a key the <paramref name="way"/> way; what it armed is undone by the returned action.</summary>
    private static Action Ask(RadioCase c, string way)
    {
        var rig = c.F.Rig;
        switch (way)
        {
            case "transmit":
                rig.Transmit = true;
                return () => { };
            case "kill switch":
            {
                var arm = TransmitKillSwitch.Arm(rig, "a key hold test", escapeStops: false);
                TransmitKillSwitch.RaiseCarrier(rig, TransmitKillSwitch.Carrier.Mox);
                return arm.Dispose;
            }
            case "voice message":
                new FlexBaseVoiceMessageRig(rig).Transmit = true;
                return () => { };
            case "box send":
            {
                var owned = BoxSendOwnedRig.Own(rig, new FlexBaseVoiceMessageRig(rig), "a key hold test");
                owned.Transmit = true;
                return owned.Dispose;
            }
        }
        throw new ArgumentException(way);
    }

    private static bool Keyed(RadioCase c, string way) => Sent(c, "xmit 1") > 0;

    [Theory]
    [MemberData(nameof(Ways))]
    public void A_key_asked_while_a_check_holds_the_transmitter_is_refused_at_its_ask_and_leaves_nothing(string way)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var latest = c.F.Rig.LatestOwnKey;
        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());          // positive control: the hold is up

        using var asked = new Asked(c, way);
        Drain(c);

        Assert.False(Keyed(c, way), way + " keyed under the check's hold");
        Assert.Same(latest, c.F.Rig.LatestOwnKey);                     // never recorded as a key of ours
        Assert.False(c.F.Vendor.Radio.Mox, "FlexLib's Mox cache was left on");
        Assert.False(OwnKeyRequested(c), "our own key request was left set");
        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());          // the hold stands
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public void Codexs_queued_key_asked_before_the_check_and_still_queued_when_its_claim_opens_is_held_at_its_run(string way)
    {
        using var c = new RadioCase();
        using var asked = new Asked(c, way);                            // asked with no check: admitted and queued
        Assert.True(c.F.Rig.q.Count > 0, "positive control: the key is queued");
        using var held = new Held(c);                                   // the check's claim opens

        Drain(c);

        Assert.False(Keyed(c, way), way + " asked before the check keyed under its hold");
        Assert.False(c.F.Vendor.Radio.Mox, "FlexLib's Mox cache was left on");
        Assert.False(OwnKeyRequested(c), "our own key request was left set");
        var key = c.F.Rig.LatestOwnKey;
        Assert.NotNull(key);
        Assert.True(key!.NeverWent, "the held key was not settled as never gone out");
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public void Control_with_no_check_each_way_keys_as_it_always_has(string way)
    {
        using var c = new RadioCase();
        Assert.Null(c.F.Rig.CheckHoldingTransmitterWhy());
        using (new Asked(c, way))
        {
            Drain(c);
            Assert.True(Keyed(c, way), way + " did not key with no check");
        }
        Assert.True(Sent(c, "xmit 0") >= 1);
    }

    [Fact]
    public void Control_after_the_claim_is_released_a_key_and_its_unkey_go_out()
    {
        using var c = new RadioCase();
        OpenClaim(c).Close();
        Assert.Null(c.F.Rig.CheckHoldingTransmitterWhy());
        c.F.Rig.Transmit = true;
        Drain(c);
        Assert.Equal(1, Sent(c, "xmit 1"));
        c.F.Rig.Transmit = false;
        Drain(c);
        Assert.True(Sent(c, "xmit 0") >= 1);
    }

    [Fact]
    public void The_kill_switch_refuses_a_MOX_raise_under_the_hold_and_says_why()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        using (TransmitKillSwitch.Arm(c.F.Rig, "a key hold test", escapeStops: false))
        {
            Assert.False(TransmitKillSwitch.RaiseCarrier(c.F.Rig, TransmitKillSwitch.Carrier.Mox));
            Assert.Equal(FlexBase.CheckHoldsTransmitterRefusal, TransmitKillSwitch.LastRaiseRefusal);
        }
        Drain(c);
        Assert.Equal(0, Sent(c, "xmit 1"));
    }

    [Fact]
    public void A_box_send_refused_under_the_hold_says_its_key_was_refused()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        using var owned = BoxSendOwnedRig.Own(c.F.Rig, new FlexBaseVoiceMessageRig(c.F.Rig), "a key hold test");
        owned.Transmit = true;
        Drain(c);
        Assert.True(owned.KeyRefused);
        Assert.Equal(0, Sent(c, "xmit 1"));
    }

    [Fact]
    public void A_CW_message_or_character_is_refused_at_its_ask_under_the_hold_and_accepted_without_it()
    {
        using var c = new RadioCase();
        int queued = c.F.Rig.q.Count;
        using (new Held(c))
        {
            Assert.False(c.F.Rig.SendCW("CQ"));
            Assert.False(c.F.Rig.SendCW('E'));
            Assert.Equal(queued, c.F.Rig.q.Count);
        }
        Assert.True(c.F.Rig.SendCW("CQ"));                              // control: no hold, accepted
    }

    // ── Step 2: the hold follows the check's own key (blocking 2) ─────────

    /// <summary>The check's own key, bound to <paramref name="held"/>'s claim, written and on the air.</summary>
    private static FlexBase.OwnKey CheckKeyOnTheAir(RadioCase c, Held held, bool radioReportsIt = true)
    {
        using (c.F.Rig.KeyBoundToPowerClaim(held.Claim)) c.F.Rig.Transmit = true;
        var key = c.F.Rig.KeyAskedOnThisThread;
        Drain(c);
        Assert.NotNull(key);
        Assert.Equal(1, Sent(c, "xmit 1"));                             // positive control: the check keyed
        if (radioReportsIt)
            c.F.Vendor.Status("interlock state=TRANSMITTING source=SW tx_client_handle=0x" + RigOnVendorRadio.OurHandle.ToString("X8"));
        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());           // the hold is the key's now
        return key!;
    }

    /// <summary>A later key record of ours, published as the latest, as a key asked after the check's would be.</summary>
    private static FlexBase.OwnKey NewerRecord(RadioCase c, FlexBase.OwnKey previous, bool wentOut)
    {
        var conn = c.F.Vendor.Radio.CurrentCommandConnection as Flex.Smoothlake.FlexLib.CommandConnection;
        var newer = (FlexBase.OwnKey)Activator.CreateInstance(typeof(FlexBase.OwnKey), BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object?[] { 0L, previous, conn }, null)!;
        typeof(FlexBase).GetField("_latestOwnKey", Any)!.SetValue(c.F.Rig, newer);
        var settle = typeof(FlexBase.OwnKey).GetMethod(wentOut ? "NoteOnWritten" : "NoteNeverWent", Any)!;
        settle.Invoke(newer, wentOut ? new object?[] { conn, 0L } : Array.Empty<object>());   // NoteOnWritten(connection, onMark) since lane A's carrier mark (#1419)
        return newer;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Codexs_replaced_record_a_newer_key_of_ours_never_ends_the_checks_hold(bool newerWentOut)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var key = CheckKeyOnTheAir(c, held);
        NewerRecord(c, key, newerWentOut);
        Assert.NotSame(key, c.F.Rig.LatestOwnKey);                     // positive control: replaced as the latest

        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());
        Assert.True(c.F.Rig.RefusedWhileCheckHolds("a test's power", new CheckPowerClaim.PowerRoute.Change(100, null, null)));
    }

    [Fact]
    public void The_checks_own_OFF_written_ends_the_hold()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        CheckKeyOnTheAir(c, held);
        c.F.Rig.Transmit = false;
        Drain(c);
        Assert.True(Sent(c, "xmit 0") >= 1);
        Assert.Null(c.F.Rig.CheckHoldingTransmitterWhy());
    }

    [Fact]
    public void The_kill_switchs_drop_ends_the_hold_with_its_OFF()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        CheckKeyOnTheAir(c, held);
        using (TransmitKillSwitch.Arm(c.F.Rig, "a key hold test", escapeStops: false))
            TransmitKillSwitch.DropCarrier(c.F.Rig, TransmitKillSwitch.Carrier.Mox);
        Drain(c);
        Assert.True(Sent(c, "xmit 0") >= 1);
        Assert.Null(c.F.Rig.CheckHoldingTransmitterWhy());
    }

    [Fact]
    public void A_new_connection_ends_the_hold()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        CheckKeyOnTheAir(c, held);
        c.F.Vendor.Transport.Reconnect();
        Assert.Null(c.F.Rig.CheckHoldingTransmitterWhy());
    }

    [Fact]
    public void An_OFF_that_fails_on_the_same_connection_keeps_the_hold_until_the_radio_reports_the_carrier_ended()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        CheckKeyOnTheAir(c, held);
        c.F.Vendor.Transport.FailEveryWriteOf = "xmit 0";
        try
        {
            c.F.Rig.Transmit = false;
            Drain(c);
        }
        finally { c.F.Vendor.Transport.FailEveryWriteOf = null; }
        Assert.Equal(0, Sent(c, "xmit 0"));                             // positive control: the OFF failed
        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());           // the carrier may still be up

        c.F.Vendor.Status("interlock state=READY");
        Assert.Null(c.F.Rig.CheckHoldingTransmitterWhy());
    }

    // ── Repair round ten, Step 4a: the ended hold is terminal ──

    /// <summary>The check key on the air, its OFF failed, then the radio's READY: the hold has ended.</summary>
    private static FlexBase.OwnKey CheckCarrierEndedAfterAFailedOff(RadioCase c, Held held)
    {
        var key = CheckKeyOnTheAir(c, held);
        c.F.Vendor.Transport.FailEveryWriteOf = "xmit 0";
        try
        {
            c.F.Rig.Transmit = false;
            Drain(c);
        }
        finally { c.F.Vendor.Transport.FailEveryWriteOf = null; }
        Assert.Equal(0, Sent(c, "xmit 0"));                             // positive control: the OFF failed
        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());
        c.F.Vendor.Status("interlock state=READY");
        return key;
    }

    private const string OurSoftwareKeyTransmitting = "interlock state=TRANSMITTING source=SW tx_client_handle=0x";

    [Theory]
    [InlineData("asked between")]
    [InlineData("ordinary key")]
    [InlineData("report only")]
    public void Codexs_ended_hold_stays_ended_when_an_ordinary_key_of_ours_transmits_after_it(string way)
    {
        // Codex's thirteenth recheck, blocking 4a: after the READY ended the
        // hold, an ordinary software key's TRANSMITTING brought it back, because
        // the end was re-read from the connection's latest report. "report
        // only" is a software transmit of ours that asked nothing here first, so
        // the end must have been recorded at the READY itself.
        using var c = new RadioCase();
        using var held = new Held(c);
        var key = CheckCarrierEndedAfterAFailedOff(c, held);
        if (way == "asked between") Assert.Null(c.F.Rig.CheckHoldingTransmitterWhy());
        if (way != "report only")
        {
            c.F.Rig.Transmit = true;                                    // an ordinary key, not the check's
            Drain(c);
            Assert.Equal(2, Sent(c, "xmit 1"));                         // positive control: it went out
        }
        c.F.Vendor.Status(OurSoftwareKeyTransmitting + RigOnVendorRadio.OurHandle.ToString("X8"));
        Assert.Null(c.F.Rig.CheckHoldingTransmitterWhy());
        Assert.False(c.F.Rig.RefusedWhileCheckHolds("a test's power", new CheckPowerClaim.PowerRoute.Change(100, null, null)));
        c.F.Rig.Transmit = false;
        Drain(c);
        GC.KeepAlive(key);
    }

    [Fact]
    public void Control_with_no_receive_report_a_failed_OFF_still_holds_through_a_later_transmitting_report()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        CheckKeyOnTheAir(c, held);
        c.F.Vendor.Transport.FailEveryWriteOf = "xmit 0";
        try
        {
            c.F.Rig.Transmit = false;
            Drain(c);
        }
        finally { c.F.Vendor.Transport.FailEveryWriteOf = null; }
        c.F.Vendor.Status(OurSoftwareKeyTransmitting + RigOnVendorRadio.OurHandle.ToString("X8"));
        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());           // never ended, so it holds
    }

    /// <summary>
    /// Repair round eleven (Codex's fourteenth recheck, blocking 3): the radio's
    /// interlock lines name no carrier. When the check's key reaches its bytes
    /// with the radio's last report on the connection a TRANSMITTING (an earlier
    /// carrier not yet reported ended), a TRANSMITTING and a READY after the mark
    /// may both be that carrier's late reports, so they end nothing: the hold
    /// lasts until the check's own OFF is written.
    /// </summary>
    [Fact]
    public void A_check_key_marked_while_an_earlier_carrier_was_unreported_ended_holds_until_its_own_OFF()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        c.F.Vendor.Status(OurSoftwareKeyTransmitting + RigOnVendorRadio.OurHandle.ToString("X8"));   // an earlier carrier, not reported ended
        var key = CheckKeyOnTheAir(c, held, radioReportsIt: false);
        Assert.True(key.EarlierReportsMayFollow);                       // positive control: marked as such at its bytes
        c.F.Vendor.Status(OurSoftwareKeyTransmitting + RigOnVendorRadio.OurHandle.ToString("X8"));
        c.F.Vendor.Status("interlock state=READY");
        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());           // the earlier carrier's end, maybe: nothing ended
        Assert.True(c.F.Rig.RefusedWhileCheckHolds("a test's power", new CheckPowerClaim.PowerRoute.Change(100, null, null)));
        c.F.Rig.Transmit = false;                                       // the check's own OFF
        Drain(c);
        Assert.Equal(1, Sent(c, "xmit 0"));
        Assert.Null(c.F.Rig.CheckHoldingTransmitterWhy());
    }

    [Fact]
    public void Control_a_check_key_marked_after_a_receive_report_ends_on_its_own_carriers_reports()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        c.F.Vendor.Status(OurSoftwareKeyTransmitting + RigOnVendorRadio.OurHandle.ToString("X8"));
        c.F.Vendor.Status("interlock state=READY");                     // the earlier carrier reported ended
        var key = CheckKeyOnTheAir(c, held, radioReportsIt: false);
        Assert.False(key.EarlierReportsMayFollow);
        c.F.Vendor.Status(OurSoftwareKeyTransmitting + RigOnVendorRadio.OurHandle.ToString("X8"));
        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());
        c.F.Vendor.Status("interlock state=READY");
        Assert.Null(c.F.Rig.CheckHoldingTransmitterWhy());
        c.F.Rig.Transmit = false;
        Drain(c);
    }

    /// <summary>
    /// The rise, for the same key (repair round eleven): with an earlier carrier
    /// unreported ended at the bytes, a TRANSMITTING after the mark does not
    /// confirm the check's key; one after a receive after the mark does.
    /// </summary>
    [Fact]
    public void A_check_key_marked_while_an_earlier_carrier_was_unreported_ended_is_confirmed_only_after_a_receive()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        c.F.Rig.CheckKeyConfirmWait = TimeSpan.FromMilliseconds(150);
        c.F.Vendor.Status(OurSoftwareKeyTransmitting + RigOnVendorRadio.OurHandle.ToString("X8"));
        var key = CheckKeyOnTheAir(c, held, radioReportsIt: false);
        Assert.True(key.EarlierReportsMayFollow);
        key.NoteReply(0);
        c.F.Vendor.Status(OurSoftwareKeyTransmitting + RigOnVendorRadio.OurHandle.ToString("X8"));
        Assert.False(c.F.Rig.OwnKeyConfirmedAsync(key).GetAwaiter().GetResult(), "a TRANSMITTING that may be the earlier carrier's confirmed the check's key");
        c.F.Vendor.Status("interlock state=READY");
        c.F.Vendor.Status(OurSoftwareKeyTransmitting + RigOnVendorRadio.OurHandle.ToString("X8"));
        Assert.True(c.F.Rig.OwnKeyConfirmedAsync(key).GetAwaiter().GetResult());
        c.F.Rig.Transmit = false;
        Drain(c);
    }

    [Fact]
    public void Control_a_receive_report_with_no_transmitting_report_of_our_key_before_it_ends_nothing()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        CheckKeyOnTheAir(c, held, radioReportsIt: false);
        c.F.Vendor.Status("interlock state=READY");
        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());
        c.F.Vendor.Status("interlock state=TRANSMITTING source=RCA");  // a hardware line, not our key
        c.F.Vendor.Status("interlock state=READY");
        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());
    }

    [Fact]
    public void A_check_key_that_never_went_out_holds_nothing()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        using (c.F.Rig.KeyBoundToPowerClaim(held.Claim)) c.F.Rig.Transmit = true;
        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());           // positive control: asked, it holds
        c.F.Rig.RevokeAdmittedTransmitWork("a test's revocation after admission");   // withheld at its run
        Drain(c);
        Assert.Equal(0, Sent(c, "xmit 1"));
        Assert.Null(c.F.Rig.CheckHoldingTransmitterWhy());
    }
    // ── Repair round twelve, Step 3: one snapshot for the mark and the earlier-carrier question ──

    private static readonly string OurSoftwareKey = "interlock state=TRANSMITTING source=SW tx_client_handle=0x";

    /// <summary>
    /// Codex's fifteenth recheck, probe
    /// <c>Round15_prior_tune_carriers_delayed_reports_must_not_end_the_check</c>:
    /// our own tune carrier, on and off once each, with the radio's last report
    /// a READY from before it. The check's key asked only its key predecessor
    /// and the last report, so it was marked unambiguous; the tune's delayed
    /// TRANSMITTING and READY then read as the check's carrier risen and ended,
    /// and the hold was lost as the check's own carrier began. Codex injected a
    /// software source for the tune's report, which no radio was measured to
    /// send (a tune reports TUNE); the decision here attributes nothing to the
    /// tune, it only asks whether our own tune carrier was reported ended.
    /// </summary>
    [Fact]
    public void Round15_prior_tune_carriers_delayed_reports_must_not_end_the_check()
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("interlock state=READY");                     // the last report, before our tune
        c.F.Rig.TxTune = true;
        Drain(c);
        c.F.Rig.TxTune = false;
        Drain(c);
        Assert.Equal(1, Sent(c, "transmit tune 1"));                    // positive control: one tune carrier of ours
        Assert.Equal(1, Sent(c, "transmit tune 0"));
        Assert.NotNull(c.F.Rig.OwnCarrierNotEnded(c.F.Vendor.Radio.CurrentCommandConnection));   // never reported ended
        using var held = new Held(c);
        var key = CheckKeyOnTheAir(c, held, radioReportsIt: false);
        Assert.True(key.EarlierReportsMayFollow, "the check's key was marked unambiguous over our own tune carrier");
        c.F.Vendor.Status(OurSoftwareKey + RigOnVendorRadio.OurHandle.ToString("X8"));   // delayed, maybe the tune's
        c.F.Vendor.Status("interlock state=READY");
        c.F.Vendor.Status(OurSoftwareKey + RigOnVendorRadio.OurHandle.ToString("X8"));   // the check's own
        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());
        c.F.Rig.Transmit = false;
        Drain(c);
    }

    [Fact]
    public void Control_a_tune_carrier_of_ours_reported_ended_leaves_the_check_key_unambiguous()
    {
        using var c = new RadioCase();
        c.F.Rig.TxTune = true;
        Drain(c);
        c.F.Rig.TxTune = false;
        Drain(c);
        c.F.Vendor.Status("interlock state=READY");                     // the tune's end, after its off
        Assert.Null(c.F.Rig.OwnCarrierNotEnded(c.F.Vendor.Radio.CurrentCommandConnection));
        using var held = new Held(c);
        var key = CheckKeyOnTheAir(c, held, radioReportsIt: false);
        Assert.False(key.EarlierReportsMayFollow);
        c.F.Vendor.Status(OurSoftwareKey + RigOnVendorRadio.OurHandle.ToString("X8"));
        c.F.Vendor.Status("interlock state=READY");
        Assert.Null(c.F.Rig.CheckHoldingTransmitterWhy());             // its own carrier's end ends it
        c.F.Rig.Transmit = false;
        Drain(c);
    }

    /// <summary>
    /// Codex's fifteenth recheck, blocking 3: an earlier carrier's TRANSMITTING
    /// and READY published while the check's key is at its bytes, between the
    /// reads. The record is read first and the mark after it, so those two are
    /// before the mark and end nothing; read the other way round (the
    /// mutation this pins), they are after a mark taken before them, the
    /// record then reads READY, the key is marked unambiguous, and they end the
    /// check's hold before its own carrier has risen.
    /// </summary>
    [Fact]
    public void Reports_published_between_the_record_and_the_mark_at_the_bytes_never_end_the_checks_hold()
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("interlock state=READY");
        using var held = new Held(c);
        int fired = 0;
        InterlockReports.BetweenRecordAndMarkForTests = () =>
        {
            if (fired++ > 0) return;
            c.F.Vendor.Status(OurSoftwareKey + RigOnVendorRadio.OurHandle.ToString("X8"));   // an earlier carrier's
            c.F.Vendor.Status("interlock state=READY");
        };
        try
        {
            CheckKeyOnTheAir(c, held, radioReportsIt: false);
        }
        finally { InterlockReports.BetweenRecordAndMarkForTests = null; }
        Assert.Equal(1, fired);                                         // positive control: published between the reads
        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());           // nothing ended
        c.F.Vendor.Status(OurSoftwareKey + RigOnVendorRadio.OurHandle.ToString("X8"));   // the check's own
        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());
        c.F.Rig.Transmit = false;
        Drain(c);
    }

    [Fact]
    public void A_report_numbered_but_not_yet_in_the_record_makes_the_key_ambiguous()
    {
        // The reader numbers a report on the connection before it takes its
        // sequence and publishes after: a count ahead of the record's is a report
        // half published, and the key is marked ambiguous rather than guessed.
        using var c = new RadioCase();
        c.F.Vendor.Status("interlock state=READY");
        var connection = (CommandConnection)c.F.Vendor.Radio.CurrentCommandConnection;
        var settled = InterlockReports.AtTheBytesOn(connection);
        Assert.True(settled.Settled);                                   // positive control
        var books = typeof(InterlockReports).GetField("Reports", Any)!.GetValue(null)!;
        object?[] args = { connection, null };
        Assert.True((bool)books.GetType().GetMethod("TryGetValue")!.Invoke(books, args)!);
        var numbered = args[1]!.GetType().GetField("Numbered")!;
        numbered.SetValue(args[1], (long)numbered.GetValue(args[1])! + 1);   // numbered, not yet published
        Assert.False(InterlockReports.AtTheBytesOn(connection).Settled);
        Assert.True(FlexBase.CheckKeyEarlierReportsMayFollow(c.F.Rig.LatestOwnKey ?? NewKey(c), null, connection, out _));
    }

    private static FlexBase.OwnKey NewKey(RadioCase c)
    {
        var conn = c.F.Vendor.Radio.CurrentCommandConnection as CommandConnection;
        return (FlexBase.OwnKey)Activator.CreateInstance(typeof(FlexBase.OwnKey), BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object?[] { 0L, null, conn }, null)!;
    }

    // ── Repair round twelve: a check key leaves the early-return set when it settles ──

    private static bool MayStillHold(FlexBase.OwnKey key)
    {
        var set = typeof(FlexBase).GetField("s_keysThatMayHold", Any)!.GetValue(null)!;
        return (bool)set.GetType().GetMethod("ContainsKey")!.Invoke(set, new object[] { key })!;
    }

    [Fact]
    public void A_check_key_that_never_went_out_leaves_the_set_at_once()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        using (c.F.Rig.KeyBoundToPowerClaim(held.Claim)) c.F.Rig.Transmit = true;
        var key = c.F.Rig.KeyAskedOnThisThread!;
        Assert.True(MayStillHold(key));                                 // positive control: bound, it may hold
        c.F.Rig.RevokeAdmittedTransmitWork("a test's revocation after admission");
        Drain(c);
        Assert.True(key.NeverWent);
        Assert.False(MayStillHold(key), "a key that never went out stayed in the set with no report to retire it");
    }

    [Fact]
    public void A_check_key_whose_OFF_is_written_leaves_the_set_at_once()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var key = CheckKeyOnTheAir(c, held);
        Assert.True(MayStillHold(key));
        c.F.Rig.Transmit = false;
        Drain(c);
        Assert.Equal(1, Sent(c, "xmit 0"));
        Assert.False(MayStillHold(key));
    }

    [Fact]
    public void A_check_key_on_a_connection_that_fell_leaves_the_set_with_no_later_report()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var key = CheckKeyOnTheAir(c, held);
        Assert.True(MayStillHold(key));
        c.F.Vendor.Transport.Fall();                                    // and then silence
        Assert.False(MayStillHold(key), "a key on a fallen connection was kept, with its claim and radio, until a report that never comes");
    }
}
