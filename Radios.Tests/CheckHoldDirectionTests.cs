using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;
using Radios.Tests.StationConnect;

namespace Radios.Tests;

/// <summary>
/// While an Audio Check holds the transmitter, a write that can only lower what
/// the check holds goes, and one that raises it is refused (#1444, repair round
/// nine, Codex's twelfth recheck, blocking 3). A transverter's drive at or under
/// the drive in force goes; tune power at or under the tune power the check
/// holds goes; the Dummy Load's engage (transmit 0, tune 0) goes; its release,
/// which raises the power back, is still refused.
/// </summary>
/// <remarks>
/// On the in-memory 8600 (<see cref="RadioCase"/>) with a real check power
/// claim holding transmit 10 and tune 10, written as the check's own; the queue
/// is drained by hand. Nothing keys a radio.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class CheckHoldDirectionTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private readonly RadioConfigStaticsScope _scope = new(nameof(CheckHoldDirectionTests));
    public void Dispose() => _scope.Dispose();

    private static void Drain(RadioCase c)
    {
        while (c.F.Rig.q.Count > 0) c.F.Rig.RunQueuedItem(c.F.Rig.q.Dequeue());
    }

    private static int Sent(RadioCase c, string command) => c.F.Vendor.Transport.Commands.Count(x => x == command);

    /// <summary>A check's claim holding transmit 10 and tune 10, its own writes, open until disposed.</summary>
    private sealed class Held : IDisposable
    {
        internal readonly CheckPowerClaim Claim;
        internal Held(RadioCase c)
        {
            Claim = new CheckPowerClaim(c.F.Rig, c.F.Vendor.Radio, c.F.Vendor.Radio.CurrentCommandConnection, "direction test");
            Claim.BeginOwnWrites();
            try
            {
                c.F.Rig.XmitPower = 10;
                c.F.Rig.TunePower = 10;
            }
            finally { Claim.EndOwnWrites(); }
            Drain(c);
            Assert.Equal(1, Sent(c, "transmit set rfpower=10"));         // positive control: the check's own writes
            Assert.Equal(1, Sent(c, "transmit set tunepower=10"));
            Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());           // and the hold stands
        }
        public void Dispose() => Claim.Close();
    }

    // ── Tune power ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData(5)]
    [InlineData(0)]
    public void Tune_power_at_or_under_the_checks_goes_while_it_holds(int tune)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        int before = Sent(c, "transmit set tunepower=" + tune);
        c.F.Rig.TunePower = tune;
        Drain(c);
        Assert.Equal(before + 1, Sent(c, "transmit set tunepower=" + tune));
    }

    [Fact]
    public void Tune_power_raised_above_the_checks_is_refused_while_it_holds()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        c.F.Rig.TunePower = 30;
        Drain(c);
        Assert.Equal(0, Sent(c, "transmit set tunepower=30"));
    }

    // ── Transverter drive ───────────────────────────────────────────────────

    /// <summary>One transverter, index 0, its drive in force <paramref name="dbm"/>, the rig's active one.</summary>
    private static Xvtr Transverter(RadioCase c, double dbm)
    {
        var x = new Xvtr(c.F.Vendor.Radio);
        typeof(Xvtr).GetField("_index", Any)!.SetValue(x, 0);
        typeof(Xvtr).GetField("_maxPower", Any)!.SetValue(x, dbm);
        typeof(Radio).GetMethod("AddXvtr", Any)!.Invoke(c.F.Vendor.Radio, new object[] { x });
        var mine = (List<Xvtr>)typeof(FlexBase).GetField("myXvtrs", Any)!.GetValue(c.F.Rig)!;
        lock (mine) mine.Add(x);
        Assert.Same(x, c.F.Rig.ActiveXvtr);                              // positive control: the drive setter's transverter
        Assert.Same(x, c.F.Vendor.Radio.FindXvtrByIndex(0));
        return x;
    }

    [Theory]
    [InlineData(-500, "xvtr set 0 max_power=-5.00")]
    [InlineData(0, "xvtr set 0 max_power=0.00")]
    public void Codexs_transverter_drive_lowered_from_5_dBm_goes_while_the_check_holds(int centiDbm, string command)
    {
        using var c = new RadioCase();
        Transverter(c, 5.0);
        using var held = new Held(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = centiDbm;
        Drain(c);
        Assert.Equal(1, Sent(c, command));
    }

    [Fact]
    public void Codexs_transverter_drive_raised_from_5_to_10_dBm_is_refused_while_the_check_holds()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        using var held = new Held(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = 1000;
        Drain(c);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, s => s.StartsWith("xvtr set 0 max_power=", StringComparison.Ordinal));
        Assert.Equal(5.0, x.MaxPower);
    }

    /// <summary>
    /// Repair round ten (Codex's thirteenth recheck, blocking 2): the claim's
    /// accepted drive is evidence beside FlexLib's cache, and the lower rules.
    /// With the cache at +5 and the check's accepted 0 dBm, +2 is a raise and
    /// refused; -5 is genuinely lower and goes.
    /// </summary>
    [Theory]
    [InlineData(200, false)]
    [InlineData(-500, true)]
    public void A_drive_is_judged_against_the_checks_accepted_drive_when_it_is_under_FlexLibs_cache(int centiDbm, bool goes)
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        using var held = new Held(c);
        // The check's own drive, raw, accepted by its reply: the connection's evidence (repair round eleven).
        var connection = c.F.Vendor.Radio.CurrentCommandConnection;
        TransverterDriveEvidence.Answered(connection, TransverterDriveEvidence.Writing(connection, 0, 0.0, "the check's own drive"), accepted: true);
        Assert.Equal(5.0, x.MaxPower);                                   // positive control: the cache still reads +5
        string command = "xvtr set 0 max_power=" + (centiDbm / 100.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        c.F.Rig.XvtrDrivePowerCentiDbm = centiDbm;
        Drain(c);
        Assert.Equal(goes ? 1 : 0, Sent(c, command));
    }

    [Fact]
    public void A_lowered_drive_of_ours_that_went_out_is_the_drive_a_later_change_is_judged_against()
    {
        // Our -5 went out under the hold; FlexLib's setter cached it, then a
        // report of the old +5 already in flight put the cache back. A later +3
        // is a raise from -5, not a lowering from +5.
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        using var held = new Held(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = -500;
        Drain(c);
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=-5.00"));         // positive control: the lowering went
        typeof(Xvtr).GetField("_maxPower", Any)!.SetValue(x, 5.0);      // the old report lands
        c.F.Rig.XvtrDrivePowerCentiDbm = 300;
        Drain(c);
        Assert.Equal(0, Sent(c, "xvtr set 0 max_power=3.00"));
    }

    // ── Repair round eleven, Step 1: the drive evidence lives on the connection ──

    /// <summary>
    /// Codex's fourteenth recheck, blocking 1, probe one: the typed setter took
    /// the drive from +5 to -5 with no check holding, and a report of the old
    /// +5, already in flight, landed after it. A claim opened after that judged
    /// a +3 against the cache and sent it: an 8 dB raise.
    /// </summary>
    /// <remarks>
    /// Repair round twelve: the typed drive is now a reply-bearing command, so
    /// the in-flight report is delivered where it belongs, before the lowering's
    /// own reply (a report the radio sent after that reply is genuinely newer:
    /// one connection, one order). Round eleven delivered it after a setter
    /// whose reply FlexLib kept.
    /// </remarks>
    [Fact]
    public void Codexs_typed_lowering_written_before_the_claim_still_bounds_a_later_drive_after_an_older_report()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        var lastDrive = DriveRepliesWithheld(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = -500;
        Drain(c);
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=-5.00"));         // positive control: the lowering went, no check holding
        c.F.Vendor.Status("xvtr 0 max_power=5.00");                       // the old report lands
        Assert.Equal(5.0, x.MaxPower);                                    // and FlexLib's cache reads +5
        c.F.Vendor.ReplyOk(lastDrive());                         // then the lowering's own reply
        using var held = new Held(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = 300;
        Drain(c);
        Assert.Equal(0, Sent(c, "xvtr set 0 max_power=3.00"));
    }

    /// <summary>
    /// Codex's probe two: a raw, noticed -10 dBm before the claim, accepted by
    /// its reply with no status, so FlexLib's cache never left +5. A claim opened
    /// after it sent -5 as a lowering: 5 dB up.
    /// </summary>
    [Fact]
    public void Codexs_raw_lowering_accepted_before_the_claim_still_bounds_a_later_drive()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        int seq = FlexBase.SendReplyCommandNoticed(c.F.Vendor.Radio, (_, _, _) => { }, "xvtr set 0 max_power=-10", "a raw test road");
        Assert.NotEqual(0, seq);                                          // positive control: it went
        c.F.Vendor.ReplyOk(seq);
        Assert.Equal(5.0, x.MaxPower);                                    // and the cache never saw it
        using var held = new Held(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = -500;
        Drain(c);
        Assert.Equal(0, Sent(c, "xvtr set 0 max_power=-5.00"));
    }

    /// <summary>
    /// Control for both probes (repair round twelve): a typed lowering's own
    /// reply resolves it, the radio's last word is then the lowering, and
    /// FlexLib's cache follows it, so a lowering to -7 goes while a +3 is still
    /// refused.
    /// </summary>
    [Fact]
    public void Control_the_typed_lowerings_own_reply_resolves_it_and_a_genuine_lowering_still_goes()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        c.F.Rig.XvtrDrivePowerCentiDbm = -500;                            // answered at once by the fake radio
        Drain(c);
        var drive = TransverterDriveEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).Of(0);
        Assert.Empty(drive.Pending);                                      // resolved by its reply
        Assert.Equal(-5.0, drive.LastWord);
        Assert.Equal(-5.0, x.MaxPower);                                   // and the cache followed the radio's acceptance
        using var held = new Held(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = -700;
        c.F.Rig.XvtrDrivePowerCentiDbm = 300;
        Drain(c);
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=-7.00"));
        Assert.Equal(0, Sent(c, "xvtr set 0 max_power=3.00"));
    }

    /// <summary>
    /// The evidence is the connection's: a new connection starts with none, so
    /// a drive written on the old one says nothing about the new.
    /// </summary>
    [Fact]
    public void The_drive_evidence_belongs_to_its_connection()
    {
        using var c = new RadioCase();
        var connection = c.F.Vendor.Radio.CurrentCommandConnection;
        TransverterDriveEvidence.Writing(connection, 0, -10.0, "a test road");
        Assert.Equal(-10.0, TransverterDriveEvidence.On(connection).Bound(0));
        Assert.Null(TransverterDriveEvidence.On(new object()).Bound(0));
        Assert.Null(TransverterDriveEvidence.On(null).Bound(0));
    }

    /// <summary>
    /// Repair round twelve: a drive of ours is resolved only by its own reply,
    /// a later accepted drive of ours that superseded it, or a new connection.
    /// Refused by its reply, it changed nothing and is dropped; accepted, it is
    /// the radio's word. A report, at, above or under it, only updates the last
    /// word: it may have left the radio before the write was run.
    /// </summary>
    [Fact]
    public void A_drive_is_resolved_only_by_its_own_reply_or_a_later_accepted_drive_never_by_a_report()
    {
        using var c = new RadioCase();
        var connection = c.F.Vendor.Radio.CurrentCommandConnection;
        long refused = TransverterDriveEvidence.Writing(connection, 1, -8.0, "a test road");
        TransverterDriveEvidence.Answered(connection, refused, accepted: false);
        Assert.Null(TransverterDriveEvidence.On(connection).Bound(1));       // a refused write leaves no evidence
        long six = TransverterDriveEvidence.Writing(connection, 1, -6.0, "a test road");
        TransverterDriveEvidence.WriteReturned(connection, six);
        TransverterDriveEvidence.Reported(connection, 1, 2.0);               // above it
        TransverterDriveEvidence.Reported(connection, 1, -6.0);              // at it
        TransverterDriveEvidence.Reported(connection, 1, 4.0);               // and above again
        var drive = TransverterDriveEvidence.On(connection).Of(1);
        Assert.Equal(4.0, drive.LastWord);                                   // the reports are the last word
        Assert.Equal(new[] { six }, drive.Pending.Select(w => w.Token).ToArray());   // and resolve nothing
        Assert.Equal(-6.0, drive.Bound);
        // A later drive of ours, recorded after -6's write had returned, accepted:
        // the radio ran -6 first, so -6 is resolved by it.
        long beside = TransverterDriveEvidence.Writing(connection, 1, -9.0, "a concurrent test road");   // not yet returned
        long later = TransverterDriveEvidence.Writing(connection, 1, -2.0, "a test road");
        TransverterDriveEvidence.WriteReturned(connection, later);
        Assert.True(TransverterDriveEvidence.Answered(connection, later, accepted: true));
        drive = TransverterDriveEvidence.On(connection).Of(1);
        Assert.Equal(-2.0, drive.LastWord);
        Assert.Equal(new[] { beside }, drive.Pending.Select(w => w.Token).ToArray());   // written beside it: still open
        Assert.Equal(-9.0, drive.Bound);
        Assert.True(TransverterDriveEvidence.Answered(connection, beside, accepted: true));
        Assert.Equal(-9.0, TransverterDriveEvidence.On(connection).Bound(1));
        Assert.False(TransverterDriveEvidence.Answered(connection, six, accepted: true));   // a reply whose token is gone changes nothing
        Assert.Equal(-9.0, TransverterDriveEvidence.On(connection).Of(1).LastWord);
        long accepted = TransverterDriveEvidence.Writing(connection, 1, -20.0, "a test road");
        Assert.Equal(-10.0, TransverterDriveEvidence.On(connection).Bound(1));   // FlexLib's floor, as the radio applies it
        TransverterDriveEvidence.Answered(connection, accepted, accepted: true);
        Assert.Equal(-10.0, TransverterDriveEvidence.On(connection).Of(1).LastWord);
    }

    // ── Repair round twelve: the typed drive's own bytes, and every drive resolved by its own outcome ──

    /// <summary>
    /// The fake radio takes every <c>xvtr set</c> and answers none, running
    /// <paramref name="atTheWrite"/> instead, inside the write; every other
    /// command is answered as before. Returns a reader of the last drive
    /// command's sequence number.
    /// </summary>
    private static Func<int> DriveRepliesWithheld(RadioCase c, Action<string>? atTheWrite = null)
    {
        int last = 0;
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith("xvtr set ", StringComparison.Ordinal))
            {
                last = c.F.Vendor.LastSequence;
                atTheWrite?.Invoke(command);
                return;
            }
            answer?.Invoke(command);
        };
        return () => last;
    }

    /// <summary>
    /// Codex's fifteenth recheck, blocking 1, probe <c>Round15_typed_drive_overwritten_before_setter_returns_must_still_count</c>:
    /// cache +5, no check, the rig's typed setter to -5. On the actual
    /// <c>xvtr set 0 max_power=-5.00</c> write an older +5 status, through the
    /// vendor parser, lands before the setter returns, then the reply. Round
    /// eleven compared FlexLib's cache before and after the setter, read +5 both
    /// times, and recorded nothing, so a +3 went out under a later hold: possibly
    /// an 8 dB raise.
    /// </summary>
    [Fact]
    public void Round15_typed_drive_overwritten_before_setter_returns_must_still_count()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        DriveRepliesWithheld(c, command =>
        {
            c.F.Vendor.Status("xvtr 0 max_power=5.00");                   // older, in flight, before the setter returns
            c.F.Vendor.ReplyOk(c.F.Vendor.LastSequence);                  // then the lowering's own reply
        });
        c.F.Rig.XvtrDrivePowerCentiDbm = -500;
        Drain(c);
        Assert.Equal(1, c.F.Vendor.Transport.Commands.Count(s => s.StartsWith("xvtr set 0 max_power=", StringComparison.Ordinal)));
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=-5.00"));         // positive control: one lowering on the wire
        using var held = new Held(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = 300;
        Drain(c);
        Assert.Equal(0, Sent(c, "xvtr set 0 max_power=3.00"));
        GC.KeepAlive(x);
    }

    /// <summary>
    /// Codex's fifteenth recheck, failed typed send: a drive write whose writer
    /// fails never reached the radio, so it is no evidence and leaves the bound
    /// where the radio last put it. Round eleven's typed road recorded the
    /// setter's own cache (-5) though no byte went, so after the radio reported
    /// +5 a genuine lowering to 0 was refused. Now 0 goes, and +7 is still a raise.
    /// </summary>
    [Fact]
    public void A_typed_drive_whose_send_failed_leaves_the_bound_alone_and_a_later_genuine_lowering_goes()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        c.F.Vendor.Transport.FailEveryWriteOf = "xvtr set 0 max_power=-5";
        try
        {
            c.F.Rig.XvtrDrivePowerCentiDbm = -500;
            Drain(c);
        }
        finally { c.F.Vendor.Transport.FailEveryWriteOf = null; }
        Assert.Equal(0, Sent(c, "xvtr set 0 max_power=-5.00"));         // positive control: no byte of it went
        c.F.Vendor.Status("xvtr 0 max_power=5.00");
        Assert.Equal(5.0, x.MaxPower);
        Assert.Equal(5.0, TransverterDriveEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).Bound(0));   // only the radio's word
        using var held = new Held(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = 0;
        c.F.Rig.XvtrDrivePowerCentiDbm = 700;
        Drain(c);
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=0.00"));
        Assert.Equal(0, Sent(c, "xvtr set 0 max_power=7.00"));
    }

    /// <summary>
    /// The typed drive is sent as FlexLib's setter would build it (repair round
    /// twelve): clamped as the setter clamps, in its format, and always sent,
    /// where the setter sent nothing when the value equalled its cache.
    /// </summary>
    [Fact]
    public void The_typed_drive_is_built_with_FlexLibs_clamp_and_format_and_always_sent()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        typeof(Xvtr).GetField("_ifFreq", Any)!.SetValue(x, 28.0);
        c.F.Rig.XvtrDrivePowerCentiDbm = 2000;                            // an 8600, IF under 80 MHz: at most +15
        c.F.Rig.XvtrDrivePowerCentiDbm = -2000;                           // and never under -10
        Drain(c);
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=15.00"));
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=-10.00"));
        Assert.Equal(-10.0, x.MaxPower);                                  // the cache follows the radio's acceptance
        c.F.Rig.XvtrDrivePowerCentiDbm = -1000;                           // equal to the cache: sent all the same
        Drain(c);
        Assert.Equal(2, Sent(c, "xvtr set 0 max_power=-10.00"));
        typeof(Xvtr).GetField("_ifFreq", Any)!.SetValue(x, 144.0);
        c.F.Rig.XvtrDrivePowerCentiDbm = 1200;                            // IF at or over 80 MHz: at most +8
        Drain(c);
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=8.00"));
    }

    /// <summary>
    /// Codex's fifteenth recheck, blocking 2, probe
    /// <c>Round15_an_older_matching_drive_report_cannot_discard_the_inflight_write</c>:
    /// cache +5, a raw noticed -10 goes out once, its reply withheld. An older
    /// -10 report and then +5 land, then the -10's own acceptance. Round eleven
    /// let the first report erase the write's token, the second set the last
    /// word to +5, and the reply, finding no token, changed nothing: a -5 went
    /// out under the hold, a possible 5 dB raise.
    /// </summary>
    [Fact]
    public void Round15_an_older_matching_drive_report_cannot_discard_the_inflight_write()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        AnOlderMatchingReportThenTheReply(c);
        using var held = new Held(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = -500;
        Drain(c);
        Assert.Equal(0, Sent(c, "xvtr set 0 max_power=-5.00"));
        GC.KeepAlive(x);
    }

    /// <summary>The raw -10, its reply withheld; older -10 then +5 reports; then its own acceptance.</summary>
    private static void AnOlderMatchingReportThenTheReply(RadioCase c)
    {
        DriveRepliesWithheld(c);
        int seq = FlexBase.SendReplyCommandNoticed(c.F.Vendor.Radio, (_, _, _) => { }, "xvtr set 0 max_power=-10", "a raw test road");
        Assert.NotEqual(0, seq);
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=-10"));            // positive control: it went out once
        c.F.Vendor.Status("xvtr 0 max_power=-10.00");                     // older, matching
        c.F.Vendor.Status("xvtr 0 max_power=5.00");                       // older still in flight
        c.F.Vendor.ReplyOk(seq);                                          // the -10's own acceptance
        Assert.Equal(-10.0, TransverterDriveEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).Bound(0));
    }

    /// <summary>
    /// The same probe during an actual key hold
    /// (<c>Round15_lost_drive_evidence_can_raise_the_drive_during_an_actual_key_hold</c>):
    /// the check's own key written once, its software TRANSMITTING reported,
    /// the hold standing; -5 is still refused.
    /// </summary>
    [Fact]
    public void Round15_lost_drive_evidence_can_raise_the_drive_during_an_actual_key_hold()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        AnOlderMatchingReportThenTheReply(c);
        using var held = new Held(c);
        try
        {
            using (c.F.Rig.KeyBoundToPowerClaim(held.Claim)) c.F.Rig.Transmit = true;
            Drain(c);
            Assert.Equal(1, Sent(c, "xmit 1"));                           // positive control: the check keyed
            c.F.Vendor.Status("interlock state=TRANSMITTING source=SW tx_client_handle=0x" + RigOnVendorRadio.OurHandle.ToString("X8"));
            Assert.True(c.F.Rig.CheckHoldsTransmitter);
            c.F.Rig.XvtrDrivePowerCentiDbm = -500;
            Drain(c);
            Assert.Equal(0, Sent(c, "xvtr set 0 max_power=-5.00"));
        }
        finally
        {
            c.F.Rig.Transmit = false;
            Drain(c);
        }
        GC.KeepAlive(x);
    }

    /// <summary>
    /// Control (repair round twelve): a drive's own reply resolves it after an
    /// older report above it, and a genuine lowering from it then goes while a
    /// raise from it is refused; a refused drive leaves no evidence at all.
    /// </summary>
    [Fact]
    public void Control_a_drives_own_reply_resolves_it_and_a_genuine_lowering_from_it_goes()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        DriveRepliesWithheld(c);
        var radio = c.F.Vendor.Radio;
        int refused = FlexBase.SendReplyCommandNoticed(radio, (_, _, _) => { }, "xvtr set 0 max_power=-9", "a raw test road");
        c.F.Vendor.Reply(refused, 0x50000015, "");                       // refused by the radio
        Assert.Null(TransverterDriveEvidence.On(radio.CurrentCommandConnection).Bound(0));
        int seq = FlexBase.SendReplyCommandNoticed(radio, (_, _, _) => { }, "xvtr set 0 max_power=-6", "a raw test road");
        c.F.Vendor.Status("xvtr 0 max_power=2.00");                       // older, above it
        Assert.Equal(-6.0, TransverterDriveEvidence.On(radio.CurrentCommandConnection).Bound(0));
        c.F.Vendor.ReplyOk(seq);
        var drive = TransverterDriveEvidence.On(radio.CurrentCommandConnection).Of(0);
        Assert.Empty(drive.Pending);
        Assert.Equal(-6.0, drive.LastWord);
        using var held = new Held(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = -800;
        c.F.Rig.XvtrDrivePowerCentiDbm = -300;
        Drain(c);
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=-8.00"));
        Assert.Equal(0, Sent(c, "xvtr set 0 max_power=-3.00"));
        GC.KeepAlive(x);
    }

    [Fact]
    public void A_raw_drive_on_a_transverter_the_radio_does_not_hold_is_refused_while_the_check_holds()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());
        Assert.NotNull(CheckPowerClaim.TransverterDriveGoingOut(c.F.Vendor.Radio, 3, -10.0, "a direction test"));
    }

    [Fact]
    public void Control_with_no_check_a_raised_drive_goes()
    {
        using var c = new RadioCase();
        Transverter(c, 5.0);
        c.F.Rig.XvtrDrivePowerCentiDbm = 1000;
        Drain(c);
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=10.00"));
    }

    [Theory]
    [InlineData("xvtr set 2 max_power=-3.50", 2, -3.5)]
    [InlineData("xvtr set 0 max_power=10.00", 0, 10.0)]
    public void A_drive_command_is_classified_with_its_transverter_and_dBm(string command, int index, double dbm)
    {
        var change = CheckPowerClaim.PowerRoute.Classify(command);
        Assert.NotNull(change);
        Assert.Equal(index, change!.Value.DriveIndex);
        Assert.Equal(dbm, change.Value.Drive);
        Assert.Equal("a transverter's drive", change.Value.Other);        // still a power change for an open claim
    }

    // ── The Dummy Load ──────────────────────────────────────────────────────

    [Fact]
    public void Codexs_Dummy_Load_engage_goes_while_the_check_holds()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        Assert.True(c.F.Rig.DummyLoadMode);
        Assert.Equal(1, Sent(c, "transmit set rfpower=0"));
        Assert.Equal(1, Sent(c, "transmit set tunepower=0"));
    }

    [Fact]
    public void A_Dummy_Load_release_is_refused_while_the_check_holds_and_goes_after()
    {
        using var c = new RadioCase();
        c.F.Rig.XmitPower = 5;
        c.F.Rig.TunePower = 5;
        Drain(c);
        c.F.Rig.DummyLoadMode = true;                                    // saved 5 and 5, under the check's 10
        Drain(c);
        Assert.True(c.F.Rig.DummyLoadMode);
        using (var held = new Held(c))
        {
            int rf5 = Sent(c, "transmit set rfpower=5");
            c.F.Rig.DummyLoadMode = false;
            Drain(c);
            Assert.True(c.F.Rig.DummyLoadMode);                          // never half applied
            Assert.Equal(rf5, Sent(c, "transmit set rfpower=5"));
        }
        c.F.Rig.DummyLoadMode = false;                                   // control: after the hold it goes
        Drain(c);
        Assert.False(c.F.Rig.DummyLoadMode);
    }
}
