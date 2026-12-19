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
        /// <param name="underDummyLoad">The operator's Dummy Load mode is on: since the
        /// merge into main it is a power ceiling (lane B, #1161, ruled by Noel
        /// 2026-12-15), so the check's own 10 is clamped to it at the setter and no
        /// 10 goes out; the hold still stands on what was written.</param>
        internal Held(RadioCase c, bool underDummyLoad = false)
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
            int expected = underDummyLoad ? 0 : 1;
            Assert.Equal(expected, Sent(c, "transmit set rfpower=10"));  // positive control: the check's own writes
            Assert.Equal(expected, Sent(c, "transmit set tunepower=10"));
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
    /// Codex's fifteenth recheck, failed typed send: a drive write refused
    /// before its writer was called never reached the radio, so it is no
    /// evidence and leaves the bound where the radio last put it. Round
    /// eleven's typed road recorded the setter's own cache (-5) though no byte
    /// went, so after the radio reported +5 a genuine lowering to 0 was
    /// refused. Now 0 goes, and +7 is still a raise.
    /// <para>
    /// Repair round thirteen: this used the fake's writer failure
    /// (<c>FailEveryWriteOf</c>), which is now UNCERTAIN (the writer was
    /// called; see <see cref="Round16_a_writer_failure_after_bytes_were_accepted_does_not_prove_nothing_went"/>),
    /// so it moved to a refusal before the writer (<c>RefuseBeforeWriterOf</c>),
    /// the case it describes.
    /// </para>
    /// </summary>
    [Fact]
    public void A_typed_drive_whose_send_failed_leaves_the_bound_alone_and_a_later_genuine_lowering_goes()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        c.F.Vendor.Transport.RefuseBeforeWriterOf = "xvtr set 0 max_power=-5";
        try
        {
            c.F.Rig.XvtrDrivePowerCentiDbm = -500;
            Drain(c);
        }
        finally { c.F.Vendor.Transport.RefuseBeforeWriterOf = null; }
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

    // ── Repair round thirteen, Step 1: FlexLib's cache follows each drive the radio accepts ──

    /// <summary>
    /// The fake radio takes every <c>xvtr set</c> and answers none; every other
    /// command is answered as before. Returns each drive command's sequence
    /// number, in the order written.
    /// </summary>
    private static List<int> DrivesWithheld(RadioCase c)
    {
        var sequences = new List<int>();
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith("xvtr set ", StringComparison.Ordinal)) { sequences.Add(c.F.Vendor.LastSequence); return; }
            answer?.Invoke(command);
        };
        return sequences;
    }

    /// <summary>Cache 0 dBm; typed +5 then +7, each written once, both replies withheld.</summary>
    private static List<int> FiveThenSevenWritten(RadioCase c)
    {
        var sequences = DrivesWithheld(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = 500;
        c.F.Rig.XvtrDrivePowerCentiDbm = 700;
        Drain(c);
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=5.00"));         // positive control: each sent once
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=7.00"));
        Assert.Equal(2, sequences.Distinct().Count());                    // with its own sequence number
        return sequences;
    }

    private static TransverterDriveEvidence.Drive Book(RadioCase c) =>
        TransverterDriveEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).Of(0);

    /// <summary>
    /// Codex's sixteenth recheck, blocking 1, probe
    /// <c>Round16_an_accepted_drive_followed_by_a_refusal_must_remain_the_readback</c>:
    /// +5 accepted, then +7 refused. Round twelve moved FlexLib's cache only
    /// when an acceptance was the last word with nothing pending, so the +5's
    /// acceptance (with +7 pending) moved nothing, and the refusal never did:
    /// the getter Home and the Power dialog poll read 0, and under a hold a
    /// genuine lowering to +3 was refused against that stale 0.
    /// </summary>
    [Theory]
    [InlineData("readback")]
    [InlineData("held lowering")]
    public void Round16_an_accepted_drive_followed_by_a_refusal_must_remain_the_readback(string part)
    {
        using var c = new RadioCase();
        var x = Transverter(c, 0.0);
        var sequences = FiveThenSevenWritten(c);
        c.F.Vendor.ReplyOk(sequences[0]);
        c.F.Vendor.Reply(sequences[1], 0x50000015, "");
        Assert.Equal(5.0, Book(c).LastWord);                              // the radio's acknowledged word
        Assert.Empty(Book(c).Pending);
        if (part == "readback")
        {
            Assert.Equal(500, c.F.Rig.XvtrDrivePowerCentiDbm);
            return;
        }
        using var held = new Held(c);                                     // its own writes and standing hold are its positive control
        c.F.Rig.XvtrDrivePowerCentiDbm = 300;
        Drain(c);
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=3.00"));           // a genuine lowering from +5
        GC.KeepAlive(x);
    }

    /// <summary>
    /// +5 written, then +7 refused before its writer was called (withdrawn),
    /// with +5's acceptance arriving while +7 was still pending: the readback
    /// is +5. Round twelve's acceptance found +7 pending, and the withdrawal
    /// moved nothing, so the getter stayed at 0.
    /// </summary>
    [Fact]
    public void An_accepted_drive_then_one_withdrawn_before_its_writer_leaves_the_readback_at_the_accepted()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 0.0);
        var sequences = DrivesWithheld(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = 500;
        Drain(c);
        Assert.Single(sequences);
        c.F.Vendor.Transport.BeforeAdmission = text =>
        {
            // +7 is recorded and pending as it reaches the transport: +5's acceptance lands now.
            if (text.StartsWith("xvtr set 0 max_power=7", StringComparison.Ordinal))
            {
                Assert.Equal(2, Book(c).Pending.Count);              // +5 waiting, +7 at the transport
                c.F.Vendor.ReplyOk(sequences[0]);
            }
        };
        c.F.Vendor.Transport.RefuseBeforeWriterOf = "xvtr set 0 max_power=7";
        try
        {
            c.F.Rig.XvtrDrivePowerCentiDbm = 700;
            Drain(c);
        }
        finally
        {
            c.F.Vendor.Transport.RefuseBeforeWriterOf = null;
            c.F.Vendor.Transport.BeforeAdmission = null;
        }
        Assert.Equal(0, Sent(c, "xvtr set 0 max_power=7.00"));           // positive control: +7 never went
        Assert.Equal(5.0, Book(c).LastWord);
        Assert.Empty(Book(c).Pending);
        Assert.Equal(500, c.F.Rig.XvtrDrivePowerCentiDbm);
        GC.KeepAlive(x);
    }

    /// <summary>
    /// A raw drive (the Loopback arrangement's road) moves the book, not the
    /// cache. A typed drive's refusal, or its withdrawal before its writer,
    /// then leaves the last word different from the cache, and the cache is
    /// moved to it: the radio's acknowledged word, which its own echo of the
    /// raw drive would have put there anyway.
    /// </summary>
    [Theory]
    [InlineData("refused")]
    [InlineData("withdrawn")]
    public void A_typed_drives_refusal_or_withdrawal_moves_the_cache_to_the_radios_last_word(string how)
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        FlexBase.SendReplyCommandRecorded(c.F.Vendor.Radio, (_, _, _) => { }, "xvtr set 0 max_power=-2.00", "a raw test road");
        Assert.Equal(-2.0, Book(c).LastWord);                             // the raw drive, accepted
        Assert.Equal(500, c.F.Rig.XvtrDrivePowerCentiDbm);                // the cache where it was
        if (how == "refused")
        {
            var sequences = DrivesWithheld(c);
            c.F.Rig.XvtrDrivePowerCentiDbm = 700;
            Drain(c);
            c.F.Vendor.Reply(sequences[0], 0x50000015, "");
        }
        else
        {
            c.F.Vendor.Transport.RefuseBeforeWriterOf = "xvtr set 0 max_power=7";
            try
            {
                c.F.Rig.XvtrDrivePowerCentiDbm = 700;
                Drain(c);
            }
            finally { c.F.Vendor.Transport.RefuseBeforeWriterOf = null; }
            Assert.Equal(0, Sent(c, "xvtr set 0 max_power=7.00"));       // positive control: it never went
        }
        Assert.Empty(Book(c).Pending);
        Assert.Equal(-200, c.F.Rig.XvtrDrivePowerCentiDbm);
        GC.KeepAlive(x);
    }

    /// <summary>
    /// Two accepted drives: the readback is each acknowledged word as it comes,
    /// while the hold's bound stays the lowest of the last word and what is
    /// still pending (+5 while +7 waits: a held +6 is a raise, +4 a lowering).
    /// </summary>
    [Fact]
    public void Two_accepted_drives_the_readback_is_each_acknowledged_word_and_the_bound_stays_the_lowest()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 0.0);
        var sequences = FiveThenSevenWritten(c);
        c.F.Vendor.ReplyOk(sequences[0]);
        Assert.Equal(500, c.F.Rig.XvtrDrivePowerCentiDbm);                // +5 acknowledged, +7 still waiting
        Assert.Equal(5.0, Book(c).Bound);
        using (new Held(c))
        {
            c.F.Rig.XvtrDrivePowerCentiDbm = 600;
            c.F.Rig.XvtrDrivePowerCentiDbm = 400;
            Drain(c);
            Assert.Equal(0, Sent(c, "xvtr set 0 max_power=6.00"));
            Assert.Equal(1, Sent(c, "xvtr set 0 max_power=4.00"));
        }
        c.F.Vendor.ReplyOk(sequences[1]);
        Assert.Equal(7.0, Book(c).LastWord);
        Assert.Equal(4.0, Book(c).Bound);                                 // the +4 is written and still pending
        Assert.Equal(700, c.F.Rig.XvtrDrivePowerCentiDbm);
        GC.KeepAlive(x);
    }

    /// <summary>
    /// Controls (green on round twelve too): +7 accepted first supersedes +5,
    /// so +5's late acceptance changes nothing and the readback stays +7; a
    /// genuine later status is then the readback; and a refusal after it moves
    /// nothing, the cache already being the radio's last word.
    /// </summary>
    [Fact]
    public void Control_a_superseded_late_reply_changes_nothing_and_a_genuine_later_status_is_the_readback()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 0.0);
        var sequences = FiveThenSevenWritten(c);
        c.F.Vendor.ReplyOk(sequences[1]);
        Assert.Equal(700, c.F.Rig.XvtrDrivePowerCentiDbm);
        Assert.Empty(Book(c).Pending);                                    // +5, written before +7 was recorded, resolved by it
        c.F.Vendor.ReplyOk(sequences[0]);                                 // late: its token is gone
        Assert.Equal(7.0, Book(c).LastWord);
        Assert.Equal(700, c.F.Rig.XvtrDrivePowerCentiDbm);
        c.F.Rig.XvtrDrivePowerCentiDbm = 900;
        Drain(c);
        c.F.Vendor.Status("xvtr 0 max_power=6.00");                       // a genuine later status, while +9 waits
        Assert.Equal(600, c.F.Rig.XvtrDrivePowerCentiDbm);
        c.F.Vendor.Reply(sequences[2], 0x50000015, "");                  // +9 refused
        Assert.Equal(6.0, Book(c).LastWord);
        Assert.Equal(600, c.F.Rig.XvtrDrivePowerCentiDbm);
        GC.KeepAlive(x);
    }

    /// <summary>
    /// The cache follows the book the drive was recorded on, and only while
    /// that connection is still the radio's: a late acceptance from a replaced
    /// connection moves nothing. Round twelve's reply handler read a book it
    /// had captured separately and moved the cache to +5 here.
    /// </summary>
    [Fact]
    public void A_late_acceptance_from_a_replaced_connection_moves_no_cache()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 0.0);
        var sequences = DrivesWithheld(c);
        var old = c.F.Vendor.Radio.CurrentCommandConnection;
        c.F.Rig.XvtrDrivePowerCentiDbm = 500;
        Drain(c);
        c.F.Vendor.Transport.Reconnect();
        Assert.NotSame(old, c.F.Vendor.Radio.CurrentCommandConnection);   // positive control: a new connection
        c.F.Vendor.ReplyOk(sequences[0]);
        Assert.Equal(5.0, TransverterDriveEvidence.On(old).Of(0).LastWord);   // the old book heard it
        Assert.Equal(0, c.F.Rig.XvtrDrivePowerCentiDbm);                   // the cache did not
        GC.KeepAlive(x);
    }

    // ── Repair round thirteen, Step 3: a writer that was called and failed proves nothing ──

    /// <summary>
    /// Codex's sixteenth recheck, probe
    /// <c>Round16_a_writer_failure_after_bytes_were_accepted_does_not_prove_nothing_went</c>:
    /// the typed -5's bytes reach the radio, then its writer reports a failure;
    /// the radio accepts -5. Round twelve withdrew the -5 on the failure, so
    /// its later acceptance was no evidence, the cache stayed +5, and under a
    /// hold +3 went as a "lowering" from +5 while the radio was at -5.
    /// </summary>
    [Fact]
    public void Round16_a_writer_failure_after_bytes_were_accepted_does_not_prove_nothing_went()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        c.F.Vendor.Transport.FailAfterBytesOf = "xvtr set 0 max_power=-5";
        try
        {
            c.F.Rig.XvtrDrivePowerCentiDbm = -500;
            Drain(c);
        }
        finally { c.F.Vendor.Transport.FailAfterBytesOf = null; }
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=-5.00"));          // positive control: its bytes went
        Assert.Single(Book(c).Pending);                                   // kept: the writer was called
        c.F.Vendor.ReplyOk(c.F.Vendor.LastSequence);
        Assert.Equal(-5.0, Book(c).LastWord);
        Assert.Equal(-500, c.F.Rig.XvtrDrivePowerCentiDbm);
        using var held = new Held(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = 300;
        Drain(c);
        Assert.Equal(0, Sent(c, "xvtr set 0 max_power=3.00"));
        GC.KeepAlive(x);
    }

    /// <summary>
    /// A writer that failed with nothing on the wire (the fake's
    /// <c>FailEveryWriteOf</c>) is just as uncertain from here: the -5 bounds
    /// the hold until a reply that never comes, and a new connection drops it.
    /// </summary>
    [Fact]
    public void An_uncertain_drive_bounds_the_hold_until_the_connection_changes()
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
        Assert.Equal(0, Sent(c, "xvtr set 0 max_power=-5.00"));          // nothing appended
        Assert.Equal(-5.0, Book(c).Bound);
        using (new Held(c))
        {
            c.F.Rig.XvtrDrivePowerCentiDbm = 300;
            c.F.Rig.XvtrDrivePowerCentiDbm = -600;
            Drain(c);
            Assert.Equal(0, Sent(c, "xvtr set 0 max_power=3.00"));       // a raise from -5
            Assert.Equal(1, Sent(c, "xvtr set 0 max_power=-6.00"));
        }
        c.F.Vendor.Transport.Reconnect();
        Assert.Empty(Book(c).Pending);
        Assert.Null(Book(c).LastWord);
        GC.KeepAlive(x);
    }

    /// <summary>
    /// A drive refused by a pinned step's question at the bytes, after its
    /// admission, never reached its writer: withdrawn, as a refusal before
    /// admission is. Only the step's counted question tells it from a writer
    /// failure, which the pin reports alike.
    /// </summary>
    [Fact]
    public void A_drive_refused_by_its_steps_question_at_the_bytes_is_withdrawn()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        var connection = c.F.Vendor.Radio.CurrentCommandConnection;
        string? why = c.F.Rig.StepOnPinnedTarget(c.F.Vendor.Radio, connection, () =>
        {
            FlexBase.SendReplyCommandRecorded(c.F.Vendor.Radio, (_, _, _) => { }, "xvtr set 0 max_power=-5.00", "a raw test road");
            return null;
        }, atTheBytes: () => "not now (test)");
        Assert.Equal("not now (test)", why);                              // positive control: refused at the bytes
        Assert.Equal(0, Sent(c, "xvtr set 0 max_power=-5.00"));
        Assert.Empty(Book(c).Pending);
        Assert.Null(Book(c).Bound);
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
        using (var held = new Held(c, underDummyLoad: true))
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

    /// <summary>
    /// Codex's seventeenth recheck, probe
    /// <c>Round17_withdrawal_between_vendor_status_and_book_can_overwrite_the_new_cache</c>,
    /// rebuilt in repair round fourteen. The book and the cache start at +5; the
    /// real <c>Xvtr.StatusUpdate</c> parses a -5 and, inside its PropertyChanged
    /// (under the reader's ConnectionSync, as in production), another thread
    /// withdraws a pinned -6 refused at the bytes. That withdrawal read the older
    /// +5 book and restored the +5 cache after the status had moved it to -5. The
    /// cache's follow now runs only under ConnectionSync, so the withdrawal waits
    /// out its bound and leaves the status's -5 alone; the minimum still refuses a
    /// held +3. Red on 7a5bf6c5 (the getter read +500).
    /// </summary>
    [Fact]
    public void Round17_withdrawal_between_vendor_status_and_book_can_overwrite_the_new_cache()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5);
        var radio = c.F.Vendor.Radio;
        var connection = radio.CurrentCommandConnection;
        c.F.Vendor.Status("xvtr 0 max_power=5.00");
        Assert.Equal(5.0, Book(c).LastWord);
        bool raced = false;
        x.PropertyChanged += (senderObject, e) =>
        {
            if (e.PropertyName != "MaxPower" || x.MaxPower != -5 || raced) return;
            raced = true;
            var sender = System.Threading.Tasks.Task.Run(() =>
            {
                const string command = "xvtr set 0 max_power=-6.00";
                var why = c.F.Rig.StepOnPinnedTarget(radio, connection, () =>
                {
                    FlexBase.SendReplyCommandRecorded(radio, (_, _, _) => { }, command, "withdrawal probe", out bool written, x);
                    Assert.False(written);
                    return null;
                }, atTheBytes: () => "probe withdraw");
                Assert.Equal("probe withdraw", why);
                Assert.Equal(0, Sent(c, command));
            });
            Assert.True(sender.Wait(TimeSpan.FromSeconds(5)));
        };
        c.F.Vendor.Status("xvtr 0 max_power=-5.00");
        Assert.True(raced);
        Assert.Equal(-5.0, Book(c).LastWord);
        Assert.Empty(Book(c).Pending);
        using (new Held(c))
        {
            c.F.Rig.XvtrDrivePowerCentiDbm = 300;
            Drain(c);
            Assert.Equal(0, Sent(c, "xvtr set 0 max_power=3.00"));
        }
        Assert.Equal(-500, c.F.Rig.XvtrDrivePowerCentiDbm);
        GC.KeepAlive(x);
    }
}
