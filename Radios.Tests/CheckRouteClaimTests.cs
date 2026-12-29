using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// The transmit route held in the check's power claim (#1444, repair round
/// five). Loopback and the off-air take hold setting 1 as a SETTING only
/// because they transmit on a transverter port, where it is a share of the
/// port's drive; on the amplifier it is a share of the amplifier's maximum,
/// about 5 W on an Aurora. So the port is part of the claim: selected with a
/// write that has a reply, confirmed by the radio's own slice report, and
/// broken by anything that moves it. Codex's eighth recheck found all three
/// holes these pin: a refused XVT selection that still keyed on ANT1, an
/// antenna moved back to ANT1 after admission, and a re-used arrangement
/// that asked again only for its power.
/// </summary>
/// <remarks>
/// On the in-memory 8600 or AU-520 (<see cref="RadioCase"/>), with the real
/// arrangement, the real claim and the real key path; nothing keys a radio.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class CheckRouteClaimTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(CheckRouteClaimTests));
    public void Dispose() => _scope.Dispose();

    private const string Route = "slice set 1 txant=XVT-A";
    private const uint Refused = 0x50000016;

    /// <summary>The Loopback bench radio (as <c>LoopbackCheckBenchTests</c>), with the radio's answers to the route steerable.</summary>
    private sealed class RouteRadio : IDisposable
    {
        internal readonly RadioCase C;
        /// <summary>Answer a command here instead, when this returns true.</summary>
        internal Func<string, bool>? Override;
        /// <summary>The slices' report to "sub slice all" carries their transmit antenna (a real radio's does).</summary>
        internal bool ReadbackReportsTxAnt = true;

        internal RouteRadio(string model)
        {
            C = new RadioCase("route-" + Guid.NewGuid().ToString("N"));
            Property(C.F.Vendor.Radio, "Model", model);
            Field(C.Tx.Panadapter, "_rx_antenna_list", new[] { "ANT1", "XVT-A", "XVT-B" });
            C.F.Vendor.Status("transmit rfpower=50 sb_monitor=0");
            C.F.Rig.ListenbackConfirmationWait = TimeSpan.FromMilliseconds(600);
            C.F.Vendor.Transport.CommandWritten = Answer;
        }

        private void Answer(string command)
        {
            if (Override?.Invoke(command) == true) return;
            if (command.StartsWith("display panafall create", StringComparison.Ordinal))
            {
                C.Ears = C.Add(0, 1.8);
                Field(C.F.Rig, "mySliceAdded", true);
                Field(C.F.Rig, "_RXVFO", 1); Field(C.F.Rig, "_TXVFO", 1);
                C.F.Vendor.Reply(C.F.Vendor.LastSequence, 0, "0x40000000,0x42000000");
                return;
            }
            if (command.StartsWith("display pan rfgain_info 0x", StringComparison.Ordinal))
            {
                C.F.Vendor.Reply(C.F.Vendor.LastSequence, 0, "0,32,8");
                return;
            }
            if (command == "sub slice all" && !ReadbackReportsTxAnt)
            {
                foreach (var slice in C.F.Vendor.Radio.SliceList)
                    C.F.Vendor.Status($"slice {slice.Index} audio_mute={(slice.Mute ? 1 : 0)}");
                C.F.Vendor.ReplyOk(C.F.Vendor.LastSequence);
                return;
            }
            C.Respond(command);
        }

        internal FlexBase Rig => C.F.Rig;
        internal IReadOnlyList<string> Commands => C.F.Vendor.Transport.Commands;

        internal Task<bool> Loopback() => C.Pump(Rig.StartLoopbackArrangementAsync());

        /// <summary>The off-air take's arrangement (raw writes, the prior full duplex already confirmed off).</summary>
        internal Task<bool> OffAir()
        {
            var arrange = typeof(FlexBase).GetMethod("ArrangeLoopbackAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            return C.Pump((Task<bool>)arrange.Invoke(Rig, new object?[] { false, false })!);
        }

        /// <summary>The radio refuses the XVT route and leaves ANT1 where it was.</summary>
        internal void RefuseTheRoute() => Override = command =>
        {
            if (command != Route) return false;
            C.F.Vendor.Reply(C.F.Vendor.LastSequence, Refused, "");
            return true;
        };

        /// <summary>The radio takes <paramref name="command"/> with its reply and sends no status (its echo is late, or never).</summary>
        internal void AnswerWithoutEcho(string command) => Override = c =>
        {
            if (c != command) return false;
            C.F.Vendor.ReplyOk(C.F.Vendor.LastSequence);
            return true;
        };

        internal void Drain()
        {
            while (Rig.q.Count > 0) if (Rig.q.Dequeue().Item is FlexBase.FunctionDel action) action();
        }

        /// <summary>
        /// Key the session as the window does: refused at its admission when the
        /// claim no longer holds; otherwise the key is queued bound to the claim,
        /// <paramref name="afterAdmission"/> runs, and the queue writes it or
        /// withholds it. True when "xmit 1" went out.
        /// </summary>
        internal bool Keys(CheckPowerClaim? claim, Action? afterAdmission = null)
        {
            if (Rig.CheckPowerClaimRefusal(claim) != null) return false;
            int before = Commands.Count;
            using (Rig.KeyBoundToPowerClaim(claim)) Rig.Transmit = true;
            afterAdmission?.Invoke();
            Drain();
            bool keyed = Commands.Skip(before).Contains("xmit 1");
            Rig.Transmit = false;
            Drain();
            return keyed;
        }

        public void Dispose() => C.Dispose();
    }

    // ── Codex's AU-520 Loopback: the XVT selection refused ─────────────────

    [Fact]
    public async Task An_Aurora_Loopback_whose_XVT_selection_is_refused_writes_no_power_and_never_keys()
    {
        using var r = new RouteRadio("AU-520");
        r.RefuseTheRoute();

        Assert.False(await r.Loopback());

        Assert.Contains(Route, r.Commands); // positive control: the route was asked for, with its reply
        Assert.DoesNotContain("transmit set rfpower=1", r.Commands);
        Assert.Equal("ANT1", r.C.Tx.TXAnt); // the radio's word, not FlexLib's optimistic cache
        Assert.Null(r.Rig.LoopbackPowerClaim);
        Assert.False(r.Keys(r.Rig.LoopbackPowerClaim));
    }

    [Fact]
    public async Task Control_an_Aurora_Loopback_whose_route_the_radio_confirms_keys_at_setting_1()
    {
        using var r = new RouteRadio("AU-520");

        Assert.True(await r.Loopback());

        Assert.Contains(Route, r.Commands);
        Assert.Contains("transmit set rfpower=1", r.Commands);
        var claim = r.Rig.LoopbackPowerClaim;
        Assert.NotNull(claim);
        Assert.True(claim!.RouteHeld, "the radio's report of XVT-A did not confirm the route");
        Assert.True(r.Keys(claim), "a confirmed route at setting 1 must key: " + string.Join(" / ", r.Commands));
    }

    [Fact]
    public async Task An_Aurora_route_the_radio_took_but_never_reported_is_no_route_and_keys_nothing()
    {
        // Without the radio's word on the port, setting 1 is a share of the
        // amplifier's 500 W: about 5 W, which no 1 W promise keeps.
        using var r = new RouteRadio("AU-520");
        r.ReadbackReportsTxAnt = false;
        r.Override = command =>
        {
            if (command != Route) return false;
            r.C.F.Vendor.ReplyOk(r.C.F.Vendor.LastSequence);   // accepted, and no status at all
            return true;
        };

        Assert.True(await r.Loopback());

        Assert.DoesNotContain("transmit set rfpower=1", r.Commands);
        var claim = r.Rig.LoopbackPowerClaim;
        Assert.NotNull(claim);
        Assert.False(claim!.RouteHeld);
        Assert.Contains("no setting", r.Rig.CheckPowerClaimRefusal(claim));
        Assert.False(r.Keys(claim));
    }

    [Fact]
    public async Task Control_an_8600_route_never_reported_keys_at_setting_1_which_is_1_watt_on_its_scale()
    {
        using var r = new RouteRadio("FLEX-8600");
        r.ReadbackReportsTxAnt = false;
        r.Override = command =>
        {
            if (command != Route) return false;
            r.C.F.Vendor.ReplyOk(r.C.F.Vendor.LastSequence);
            return true;
        };

        Assert.True(await r.Loopback());

        var claim = r.Rig.LoopbackPowerClaim;
        Assert.False(claim!.RouteHeld);
        Assert.Contains("transmit set rfpower=1", r.Commands);
        Assert.True(r.Keys(claim));
    }

    // ── The off-air take, its antenna moved back after admission ──────────

    [Fact]
    public async Task An_off_air_take_whose_antenna_the_app_setter_would_move_back_to_ANT1_after_admission_keeps_its_route()
    {
        // Repair round eight (#1444): the check holds the transmitter from its
        // claim's opening, so the app's move is refused and never sent, and the
        // take keys on the route it holds. Round five sent the move and broke
        // the claim, which kept the key down but let the route move.
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.OffAir());
        var claim = r.Rig.LoopbackPowerClaim;
        Assert.NotNull(claim);
        Assert.True(claim!.RouteHeld); // positive control: the take holds its route
        r.AnswerWithoutEcho("slice set 1 txant=ANT1");

        bool keyed = r.Keys(claim, afterAdmission: () => r.Rig.TXAntennaName = "ANT1");

        Assert.DoesNotContain("slice set 1 txant=ANT1", r.Commands); // the move never went out
        Assert.Equal("XVT-A", r.C.Tx.TXAnt);
        Assert.True(keyed, "the take did not key on its held route: " + string.Join(" / ", r.Commands));
    }

    // ── Step 3 of repair round eight: the route stays held only when its key was written ──

    [Fact]
    public async Task A_claim_taken_by_a_key_that_was_then_never_written_holds_no_route()
    {
        // Codex's eleventh recheck: Close cleared the held route only when no
        // key had taken the claim, so a key that took it and was then withheld
        // left RouteHeld true, and a take could be labelled by a route nothing
        // went out on.
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.OffAir());
        var claim = r.Rig.LoopbackPowerClaim;
        Assert.True(claim!.RouteHeld);   // positive control

        bool keyed = r.Keys(claim, afterAdmission: () => r.Rig.RevokeAdmittedTransmitWork("a test's revocation after admission"));

        Assert.False(keyed);
        Assert.False(claim.RouteHeld, "a key that never went out left the route held");
    }

    [Fact]
    public async Task Control_a_claim_whose_key_was_written_keeps_its_route_held()
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.OffAir());
        var claim = r.Rig.LoopbackPowerClaim;

        Assert.True(r.Keys(claim));
        Assert.True(claim!.RouteHeld);
    }

    [Fact]
    public async Task Control_an_off_air_take_left_alone_keys()
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.OffAir());
        Assert.True(r.Keys(r.Rig.LoopbackPowerClaim));
    }

    [Fact]
    public async Task A_route_the_app_would_move_is_refused_and_never_sent_and_the_claim_stands()
    {
        // Repair round eight (#1444): the app's own paths are refused at their
        // common send path while the check holds the transmitter.
        foreach (var move in new Action<RouteRadio>[]
        {
            r => r.C.F.Rig.TXAntennaName = "ANT1",                                   // the app's setter
            r => FlexBase.SendReplyCommandNoticed(r.C.F.Vendor.Radio, (_, _, _) => { }, "slice set 1 txant=ANT1", "a raw command"), // the raw helper
        })
        {
            using var r = new RouteRadio("AU-520");
            Assert.True(await r.OffAir());
            r.AnswerWithoutEcho("slice set 1 txant=ANT1");
            var claim = r.Rig.LoopbackPowerClaim;
            Assert.Null(r.Rig.CheckPowerClaimRefusal(claim));
            move(r);
            r.Drain();
            Assert.DoesNotContain("slice set 1 txant=ANT1", r.Commands);
            Assert.Null(r.Rig.CheckPowerClaimRefusal(claim));
            Assert.True(r.Keys(claim));
        }
    }

    [Fact]
    public async Task A_route_moved_by_FlexLibs_own_setter_or_by_the_radio_breaks_the_claim()
    {
        // The radio's own echo of a local move is held back, so each path is
        // caught by its own guard: the at-the-bytes read of FlexLib's record
        // (which its setter writes first), or the radio's report. FlexLib's
        // setter sends without a notice, so the hold cannot refuse it; no
        // production path writes Slice.TXAnt directly (repair round eight).
        foreach (var move in new Action<RouteRadio>[]
        {
            r => r.C.Tx.TXAnt = "ANT1",                                              // FlexLib's, no notice: the cache
            r => r.C.F.Vendor.Status("slice 1 txant=ANT1"),                           // another client, on the radio's word
            r => r.C.F.Vendor.Status("slice 0 tx=1"),                                 // another slice now transmits
        })
        {
            using var r = new RouteRadio("AU-520");
            Assert.True(await r.OffAir());
            r.AnswerWithoutEcho("slice set 1 txant=ANT1");
            var claim = r.Rig.LoopbackPowerClaim;
            Assert.Null(r.Rig.CheckPowerClaimRefusal(claim));
            move(r);
            r.Drain();
            Assert.NotNull(r.Rig.CheckPowerClaimRefusal(claim));
            Assert.False(r.Keys(claim));
        }
    }

    [Fact]
    public async Task Control_a_route_command_that_keeps_the_route_breaks_nothing()
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.OffAir());
        var claim = r.Rig.LoopbackPowerClaim;
        FlexBase.SendReplyCommandNoticed(r.C.F.Vendor.Radio, (_, _, _) => { }, "slice set 1 txant=XVT-A", "the same route");
        r.C.F.Vendor.Status("slice 1 txant=XVT-A");
        r.C.F.Vendor.Status("slice 0 rxant=XVT-B");
        Assert.Null(r.Rig.CheckPowerClaimRefusal(claim));
        Assert.True(r.Keys(claim));
    }

    // ── The re-used arrangement asks for its route again ──────────────────

    [Fact]
    public async Task An_arranged_Loopback_whose_route_moved_and_is_refused_on_reuse_never_keys()
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.Loopback());
        // Another client moves the transmit antenna back to ANT1 between sessions.
        r.C.F.Vendor.Status("slice 1 txant=ANT1");
        r.RefuseTheRoute();

        Assert.False(await r.Loopback());

        Assert.Equal(2, r.Commands.Count(c => c == Route)); // asked for again on reuse
        Assert.Null(r.Rig.LoopbackPowerClaim);
        Assert.False(r.Keys(r.Rig.LoopbackPowerClaim));
    }

    [Fact]
    public async Task Control_an_arranged_Loopback_whose_route_moved_is_routed_again_on_reuse_and_keys()
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.Loopback());
        r.C.F.Vendor.Status("slice 1 txant=ANT1");

        Assert.True(await r.Loopback());

        Assert.Equal(2, r.Commands.Count(c => c == Route));
        Assert.Equal("XVT-A", r.C.Tx.TXAnt);
        Assert.True(r.Rig.LoopbackPowerClaim!.RouteHeld);
        Assert.True(r.Keys(r.Rig.LoopbackPowerClaim));
    }

    // ── Codex's reply-to-claim race ────────────────────────────────────────

    [Fact]
    public async Task A_power_reported_after_the_off_air_1_watt_was_accepted_and_before_the_claim_armed_keys_nothing()
    {
        using var r = new RouteRadio("FLEX-8600");
        r.Override = command =>
        {
            if (command != "transmit set rfpower=1") return false;
            // Accepted at 1; then, on the same connection, the radio reports 50.
            r.C.F.Vendor.ReplyOk(r.C.F.Vendor.LastSequence);
            r.C.F.Vendor.Status("transmit rfpower=50");
            return true;
        };

        await r.OffAir();

        Assert.Contains("transmit set rfpower=1", r.Commands); // positive control
        var claim = r.Rig.LoopbackPowerClaim;
        Assert.True(claim == null || r.Rig.CheckPowerClaimRefusal(claim) != null,
            "the take holds a 1 W claim the radio has since reported as 50");
        Assert.False(r.Keys(claim));
    }

    // ── The transmit designation and the slice's lifetime (#1444, repair round six) ──
    //
    // Codex's ninth recheck: the claim held the original XVT slice OBJECT, and
    // read only that object's TXAnt and IsTransmitSlice. A designation move or
    // a removal leaves that object's cached flag true until the radio's status
    // arrives, so a move held back by the radio passed at admission and at the
    // bytes, and xmit 1 went out with the transmitter possibly on ANT1.

    /// <summary>
    /// Codex's arrangement: the off-air take on a fake AU-520, XVT-A on slice 1
    /// (the route), ANT1 on the ears slice 0, and the radio accepting the next
    /// <paramref name="held"/> command with its status held back.
    /// </summary>
    private static async Task<(RouteRadio R, CheckPowerClaim Claim)> OffAirHeldBack(string held)
    {
        var r = new RouteRadio("AU-520");
        Assert.True(await r.OffAir());
        var claim = r.Rig.LoopbackPowerClaim;
        Assert.NotNull(claim);
        Assert.True(claim!.RouteHeld);                 // positive control: the route is held
        Assert.Equal("ANT1", r.C.Ears.TXAnt);          // and the ears slice is on ANT1
        Assert.Null(r.Rig.CheckPowerClaimRefusal(claim));
        r.Override = c =>
        {
            if (c != held) return false;
            r.C.F.Vendor.ReplyOk(r.C.F.Vendor.LastSequence);   // accepted, its status held back
            if (c.StartsWith("slice remove ", StringComparison.Ordinal)) Field(r.Rig, "mySliceRemoved", true);
            return true;
        };
        return (r, claim);
    }

    [Fact]
    public async Task An_off_air_take_whose_transmit_designation_the_app_setter_would_move_to_the_ANT1_slice_keeps_its_route()
    {
        // Repair round eight (#1444): refused at the setter while the check
        // holds the transmitter, so nothing is queued and nothing is sent.
        var (r, claim) = await OffAirHeldBack("slice set 0 tx=1");
        using var _ = r;
        r.Rig.TXVFO = 0;
        r.Drain();
        Assert.DoesNotContain("slice set 0 tx=1", r.Commands);
        Assert.Equal(1, r.Rig.TXVFO);
        Assert.Null(r.Rig.CheckPowerClaimRefusal(claim));
        Assert.True(r.Keys(claim), "the take did not key on its held route: " + string.Join(" / ", r.Commands));
    }

    [Fact]
    public async Task An_off_air_take_whose_transmit_designation_FlexLibs_setter_moves_after_admission_never_keys()
    {
        var (r, claim) = await OffAirHeldBack("slice set 0 tx=1");
        using var _ = r;
        bool keyed = r.Keys(claim, afterAdmission: () => r.C.Ears.IsTransmitSlice = true);
        // Repair round fourteen (#1444, S4 Route A): FlexLib's own setter's line is
        // refused at the bytes while the check holds, so the radio never hears it;
        // FlexLib's cache still moved, and the check still does not key on it.
        Assert.DoesNotContain("slice set 0 tx=1", r.Commands);
        Assert.False(keyed, "the key went out after FlexLib's setter moved the designation: " + string.Join(" / ", r.Commands));
    }

    [Fact]
    public async Task An_off_air_take_whose_designation_FlexLibs_setter_moves_before_the_key_never_keys()
    {
        var (r, claim) = await OffAirHeldBack("slice set 0 tx=1");
        using var _ = r;
        r.C.Ears.IsTransmitSlice = true;
        // Repair round fourteen (#1444, S4 Route A): FlexLib's own setter's line is
        // refused at the bytes while the check holds, so the radio never hears it;
        // FlexLib's cache still moved, and the check still does not key on it.
        Assert.DoesNotContain("slice set 0 tx=1", r.Commands);
        Assert.NotNull(r.Rig.CheckPowerClaimRefusal(claim));
        Assert.False(r.Keys(claim));
    }

    [Fact]
    public async Task A_raw_slice_set_tx_1_on_the_ANT1_slice_after_admission_is_not_sent_and_the_route_holds()
    {
        var (r, claim) = await OffAirHeldBack("slice set 0 tx=1");
        using var _ = r;
        bool keyed = r.Keys(claim, afterAdmission: () =>
            FlexBase.SendReplyCommandNoticed(r.C.F.Vendor.Radio, (_, _, _) => { }, "slice set 0 tx=1", "a raw command"));
        Assert.DoesNotContain("slice set 0 tx=1", r.Commands);   // repair round eight: refused at the raw helper
        Assert.True(keyed);
    }

    [Fact]
    public async Task A_raw_slice_remove_of_the_route_slice_after_admission_is_not_sent_and_the_route_holds()
    {
        var (r, claim) = await OffAirHeldBack("slice remove 1");
        using var _ = r;
        bool keyed = r.Keys(claim, afterAdmission: () =>
            FlexBase.SendReplyCommandNoticed(r.C.F.Vendor.Radio, (_, _, _) => { }, "slice remove 1", "a raw command"));
        Assert.DoesNotContain("slice remove 1", r.Commands);   // repair round eight: refused at the raw helper
        Assert.True(keyed);
    }

    [Fact]
    public async Task FlexLibs_Slice_Close_on_the_route_slice_after_admission_never_keys()
    {
        var (r, claim) = await OffAirHeldBack("slice remove 1");
        using var _ = r;
        bool keyed = r.Keys(claim, afterAdmission: () => r.C.Tx.Close());
        // Repair round fourteen (#1444, S4 Route A): Slice.Close's line is refused
        // at the bytes while the check holds, so the radio keeps the slice; FlexLib
        // has already dropped it from its list, and the check still does not key.
        Assert.DoesNotContain("slice remove 1", r.Commands);
        Assert.True(r.C.Tx.IsTransmitSlice);   // the stale object still says it transmits
        Assert.False(keyed, "the key went out after Slice.Close: " + string.Join(" / ", r.Commands));
    }

    [Fact]
    public async Task A_RemoveSlice_of_the_route_slice_is_refused_when_asked_and_nothing_is_closed()
    {
        // Repair round eight (#1444): the route's slice is refused when the
        // removal is asked, while the check holds the transmitter, and again
        // at the queued close (CloseSliceNoticed): its panadapter stays too.
        var (r, claim) = await OffAirHeldBack("slice remove 1");
        using var _ = r;
        Field(r.Rig, "_RXVFO", 0); Field(r.Rig, "_TXVFO", 0);
        Assert.False(r.Rig.RemoveSlice(r.C.Tx));
        Field(r.Rig, "_RXVFO", 1); Field(r.Rig, "_TXVFO", 1);
        bool keyed = r.Keys(claim);
        Assert.DoesNotContain("slice remove 1", r.Commands);
        Assert.DoesNotContain(r.Commands, c => c.StartsWith("display pan remove", StringComparison.Ordinal));
        Assert.True(keyed, "the take did not key on its held route: " + string.Join(" / ", r.Commands));
    }

    [Fact]
    public async Task A_TXVFO_move_refused_while_the_check_holds_leaves_the_place_check_on_the_held_slice()
    {
        var (r, claim) = await OffAirHeldBack("slice set 0 tx=1");
        using var _ = r;
        Property(r.C.Tx, "Letter", "B");
        Property(r.C.Ears, "Letter", "A");
        var before = SliceRoles.Of(r.Rig);
        Assert.True(before.HasTransmit);                 // positive control: letters present
        Assert.Equal("B", before.TransmitLetter);
        // Repair round eight (#1444): refused at the setter while the check
        // holds the transmitter, so the place check still reads B.
        r.Rig.TXVFO = 0;
        var now = SliceRoles.Of(r.Rig);
        Assert.Equal("B", now.TransmitLetter);
        Assert.True(r.Keys(claim));
    }

    // ── Whose transmit slice (#1444, repair round six, blocking 2) ─────────
    //
    // Every client sees every slice's status, and in MultiFlex each GUI client
    // designates its own transmit slice. Round five broke the claim on ANY
    // other slice's tx=1, so another operator's ordinary designation refused
    // every check here. Only a slice of this client's breaks it.

    private const uint OtherClient = 0x0BADBEEF;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Another_clients_transmit_slice_reported_during_a_good_start_keys(bool afterAdmission)
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.OffAir());
        var claim = r.Rig.LoopbackPowerClaim;
        Assert.True(claim!.RouteHeld);
        string line = "slice 7 client_handle=0x" + OtherClient.ToString("X8") + " tx=1 txant=ANT1 RF_frequency=7.100000 mode=LSB";
        if (!afterAdmission) r.C.F.Vendor.Status(line);
        bool keyed = r.Keys(claim, afterAdmission: afterAdmission ? () => r.C.F.Vendor.Status(line) : null);
        Assert.True(keyed, "another client's transmit slice refused this check: " + r.Rig.CheckPowerClaimRefusal(claim));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_same_line_naming_this_client_never_keys(bool afterAdmission)
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.OffAir());
        var claim = r.Rig.LoopbackPowerClaim;
        Assert.True(claim!.RouteHeld);
        string line = "slice 7 client_handle=0x" + Radios.Tests.StationConnect.RigOnVendorRadio.OurHandle.ToString("X8") + " tx=1 txant=ANT1 RF_frequency=7.100000 mode=LSB";
        if (!afterAdmission) r.C.F.Vendor.Status(line);
        bool keyed = r.Keys(claim, afterAdmission: afterAdmission ? () => r.C.F.Vendor.Status(line) : null);
        Assert.False(keyed, "a transmit slice of this client's own was reported and the check keyed");
    }

    [Fact]
    public async Task A_transmit_slice_whose_owner_was_never_reported_never_keys()
    {
        // The conservative side: no client_handle on this line or any before
        // it for slice 7, so it may be ours.
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.OffAir());
        var claim = r.Rig.LoopbackPowerClaim;
        r.C.F.Vendor.Status("slice 7 tx=1");
        string? why = r.Rig.CheckPowerClaimRefusal(claim);
        Assert.True(why != null && why.Contains("never reported"), "refusal: " + why);
        Assert.False(r.Keys(claim));
    }

    [Fact]
    public async Task A_later_tx_line_without_a_handle_is_read_by_the_owner_the_radio_reported_earlier()
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.OffAir());
        var claim = r.Rig.LoopbackPowerClaim;
        // tx=0 said outright (repair round eighteen): a designation the radio
        // never reported is unknown, and refuses the key, as a real slice's
        // full status never leaves it.
        r.C.F.Vendor.Status("slice 7 client_handle=0x" + OtherClient.ToString("X8") + " tx=0 RF_frequency=7.100000 mode=LSB");
        Assert.True(r.Keys(claim, afterAdmission: () => r.C.F.Vendor.Status("slice 7 tx=1")));
    }

    // ── Another client's only on positive evidence (#1444, repair round seven) ──
    //
    // Codex's tenth recheck: the roster skipped every other designated slice
    // whose CACHED owner differed from ours, and FlexLib's cache defaults to
    // zero; the report path skipped an explicit client_handle=0x00000000. Zero
    // is no evidence of another GUI client, so both let the old Aurora
    // over-power key out. Now a designation is another client's only on a
    // non-zero owner the radio reported in that slice's lifetime, on the
    // claim's connection, that is not our known handle.

    [Fact]
    public async Task Codexs_probe_the_ears_slice_with_its_cached_owner_zero_designated_after_admission_never_keys()
    {
        var (r, claim) = await OffAirHeldBack("slice set 0 tx=1");
        using var _ = r;
        bool keyed = r.Keys(claim, afterAdmission: () =>
        {
            Field(r.C.Ears, "_clientHandle", 0u);       // the ownership cache made unknown
            r.C.Ears.IsTransmitSlice = true;            // FlexLib's ordinary setter
        });
        Assert.Equal(0u, r.C.Ears.ClientHandle);        // positive control: the probe's state
        // Repair round fourteen (#1444, S4 Route A): FlexLib's own setter's line is
        // refused at the bytes while the check holds, so the radio never hears it;
        // FlexLib's cache still moved, and the check still does not key on it.
        Assert.DoesNotContain("slice set 0 tx=1", r.Commands);
        Assert.False(keyed, "the key went out with the ears slice's owner unknown: " + string.Join(" / ", r.Commands));
    }

    [Fact]
    public async Task An_explicit_zero_owner_with_tx_1_reported_after_admission_never_keys()
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.OffAir());
        var claim = r.Rig.LoopbackPowerClaim;
        Assert.True(claim!.RouteHeld);
        bool keyed = r.Keys(claim, afterAdmission: () =>
            r.C.F.Vendor.Status("slice 7 client_handle=0x00000000 tx=1 txant=ANT1 RF_frequency=7.100000 mode=LSB"));
        Assert.False(keyed, "a transmit slice reported with owner zero was read as another client's");
    }

    [Fact]
    public async Task A_slice_reported_as_another_clients_then_removed_and_reused_with_no_owner_never_keys()
    {
        // Before the arrangement, so only the roster can see it at the key:
        // the report path counts lines after the route was accepted.
        using var r = new RouteRadio("AU-520");
        r.C.F.Vendor.Status("slice 7 in_use=1 client_handle=0x" + OtherClient.ToString("X8") + " RF_frequency=7.100000 mode=LSB");
        r.C.F.Vendor.Status("slice 7 in_use=0");
        r.C.F.Vendor.Status("slice 7 in_use=1 tx=1 txant=ANT1 RF_frequency=7.150000 mode=LSB");
        var reused = r.C.F.Vendor.Radio.SliceList.Single(s => s.Index == 7);
        Assert.True(reused.IsTransmitSlice);            // positive control: a designated slice at the reused index
        Assert.Equal(0u, reused.ClientHandle);
        Assert.Null(TransmitRouteReports.OwnerOf(r.C.F.Vendor.Radio.CurrentCommandConnection, 7));
        // The arrangement itself may refuse here (its claim is asked as it is
        // made); either way nothing keys.
        bool arranged = await r.OffAir();
        var claim = r.Rig.LoopbackPowerClaim;
        bool keyed = arranged && claim != null && r.Keys(claim);
        Assert.False(keyed, "the reused slice's earlier owner, or its zero cache, let the key out");
        Assert.DoesNotContain("xmit 1", r.Commands);
    }

    [Fact]
    public async Task Control_a_slice_reused_by_another_client_whose_owner_is_reported_again_keys()
    {
        using var r = new RouteRadio("AU-520");
        r.C.F.Vendor.Status("slice 7 in_use=1 client_handle=0x" + OtherClient.ToString("X8") + " RF_frequency=7.100000 mode=LSB");
        r.C.F.Vendor.Status("slice 7 in_use=0");
        r.C.F.Vendor.Status("slice 7 in_use=1 client_handle=0x0BADF00D tx=1 txant=ANT1 RF_frequency=7.150000 mode=LSB");
        Assert.True(await r.OffAir());
        var claim = r.Rig.LoopbackPowerClaim;
        Assert.True(r.Keys(claim), "another client's reported transmit slice refused this check: " + r.Rig.CheckPowerClaimRefusal(claim));
    }

    [Fact]
    public void The_ownership_rule_counts_only_a_non_zero_reported_owner_that_is_not_our_known_handle()
    {
        const uint ours = 0x1A2B3C4D;
        Assert.True(TransmitRouteReports.IsAnotherClients(OtherClient, ours));
        Assert.False(TransmitRouteReports.IsAnotherClients(null, ours));
        Assert.False(TransmitRouteReports.IsAnotherClients(0, ours));
        Assert.False(TransmitRouteReports.IsAnotherClients(ours, ours));
        Assert.False(TransmitRouteReports.IsAnotherClients(OtherClient, FlexBase.NoClientHandle));
        Assert.False(TransmitRouteReports.IsAnotherClients(OtherClient, 0));
    }

    // ── A check holds the transmitter: no tune carrier starts (#1444, repair round seven) ──
    //
    // Codex's tenth recheck: a tune carrier, at the TUNE power, could start
    // while a check started or held the transmitter, from every door but the
    // check's own window. One gate at the rig: the TxTune and FlexTunerOn
    // setters, their queued writes at the run, the kill switch's tune carrier
    // (the Fix tool's tune check) and a raw tune start sent noticed. Stopping
    // is never refused.

    private static bool TuneStarted(RouteRadio r, int from) =>
        r.Commands.Skip(from).Any(c => c == "transmit tune 1" || c == "atu start" || c == "xmit 1");

    /// <summary>The automatic tuner, as an 8600 with its ATU reports it.</summary>
    private static void AutoTuner(RouteRadio r) => Field(r.Rig, "_FlexTunerType", FlexBase.FlexTunerTypes.auto);

    [Fact]
    public async Task While_a_checks_claim_is_open_no_tune_carrier_or_tuner_start_goes_out_from_any_door()
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.Loopback());
        Assert.NotNull(r.Rig.LoopbackPowerClaim);
        Assert.True(r.Rig.CheckHoldsTransmitter, "the check's open claim was not read as holding the transmitter");
        AutoTuner(r);
        int from = r.Commands.Count;

        r.Rig.TxTune = true;                                                    // Home's Tune button, menu, Ctrl+Shift+T
        r.Rig.FlexTunerOn = true;                                               // the ATU tune
        bool raised;
        using (TransmitKillSwitch.Arm(r.Rig, "the transmitter check"))         // the Fix tool's tune check
            raised = TransmitKillSwitch.RaiseCarrier(r.Rig, TransmitKillSwitch.Carrier.Tune);
        int raw = FlexBase.SendReplyCommandNoticed(r.C.F.Vendor.Radio, (_, _, _) => { }, "transmit tune 1", "a raw route");
        r.Drain();

        Assert.False(raised, "the Fix tool's tune carrier was raised during a check");
        Assert.Equal(FlexBase.CheckHoldsTransmitterRefusal, TransmitKillSwitch.LastRaiseRefusal);
        Assert.Equal(0, raw);
        Assert.False(r.Rig.FlexTunerOn, "the tuner's latch was left set by a refused start");
        Assert.False(TuneStarted(r, from), "a tune start went out during the check: " + string.Join(" / ", r.Commands.Skip(from)));
    }

    [Fact]
    public void A_tune_or_tuner_start_queued_before_the_check_opened_is_held_at_its_run()
    {
        using var r = new RouteRadio("AU-520");
        AutoTuner(r);
        int from = r.Commands.Count;
        r.Rig.TxTune = true;            // queued, not yet run
        r.Rig.FlexTunerOn = true;
        var radio = r.C.F.Vendor.Radio;
        var claim = new CheckPowerClaim(r.Rig, radio, radio.CurrentCommandConnection, "a check starting");
        try
        {
            r.Drain();
            Assert.False(TuneStarted(r, from), "a tune start queued before the check ran during it: " + string.Join(" / ", r.Commands.Skip(from)));
            Assert.False(r.Rig.FlexTunerOn);
        }
        finally { claim.Close(); }
    }

    [Fact]
    public async Task While_the_checks_own_key_is_on_the_air_no_tune_carrier_starts_and_after_its_off_one_does()
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.Loopback());
        var claim = r.Rig.LoopbackPowerClaim;
        Assert.Null(r.Rig.CheckPowerClaimRefusal(claim));
        using (r.Rig.KeyBoundToPowerClaim(claim)) r.Rig.Transmit = true;
        r.Drain();
        Assert.Contains("xmit 1", r.Commands);                                  // positive control: the check keyed
        Assert.True(r.Rig.CheckHoldsTransmitter, "the check's key on the air was not read as holding the transmitter");

        int from = r.Commands.Count;
        r.Rig.TxTune = true;
        r.Drain();
        Assert.DoesNotContain("transmit tune 1", r.Commands.Skip(from));

        r.Rig.Transmit = false;
        r.Drain();
        Assert.False(r.Rig.CheckHoldsTransmitter, "the hold outlived the check key's off");
    }

    [Fact]
    public async Task A_check_does_not_key_over_a_file_already_flowing_for_vox()
    {
        using var r = new RouteRadio("AU-520");
        r.Rig.TxFilePlayer.Load(new float[4800], 48000, "message");
        r.Rig.TxFileStartForVox();
        Assert.True(r.Rig.TxFilePlaying);
        try
        {
            Assert.True(await r.Loopback());
            using (r.Rig.KeyBoundToPowerClaim(r.Rig.LoopbackPowerClaim)) r.Rig.Transmit = true;
            r.Drain();
            Assert.DoesNotContain("xmit 1", r.Commands);
            Assert.True(r.Rig.TxFilePlaying);
        }
        finally { r.Rig.TxFileStop(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_file_cannot_replace_the_microphone_through_the_checks_release(bool vox)
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.Loopback());
        using (r.Rig.KeyBoundToPowerClaim(r.Rig.LoopbackPowerClaim)) r.Rig.Transmit = true;
        r.Drain();
        Assert.Contains("xmit 1", r.Commands);
        r.C.F.Vendor.Status("interlock state=TRANSMITTING source=SW");
        r.Rig.TxFilePlayer.Load(new float[4800], 48000, "message");
        void Start() { if (vox) r.Rig.TxFileStartForVox(); else r.Rig.TxFileStart(); }
        Start();
        bool during = r.Rig.TxFilePlaying;
        r.Rig.TxFileStop();
        r.Rig.Transmit = false;
        r.Drain();
        Assert.Contains("xmit 0", r.Commands);
        Start();
        bool tail = r.Rig.TxFilePlaying;
        r.Rig.TxFileStop();
        r.C.F.Vendor.Status("interlock state=READY");
        r.C.F.Vendor.Status("interlock state=TRANSMITTING source=MIC");
        Start();
        Assert.True(r.Rig.TxFilePlaying);
        r.Rig.TxFileStop();
        Assert.False(tail);
        Assert.False(during);
    }

    /// <summary>
    /// A check the radio never put on the air: with nothing left to report, the
    /// radio sends no receive after the release, and every file was refused as
    /// though a check still ran, until one came.
    /// </summary>
    [Theory]
    [InlineData("refused, nothing ever reported")]
    [InlineData("refused, receive already known")]
    [InlineData("asked to transmit, then not ready")]
    [InlineData("accepted, never reported")]
    public async Task A_check_the_radio_never_put_on_the_air_does_not_go_on_refusing_files(string radio)
    {
        using var r = new RouteRadio("AU-520");
        if (radio != "refused, nothing ever reported") r.C.F.Vendor.Status("interlock state=READY");
        Assert.True(await r.Loopback());
        r.Override = command =>
        {
            if (command != "xmit 1") return false;
            r.C.F.Vendor.Reply(r.C.F.Vendor.LastSequence, radio.StartsWith("refused") ? Refused : 0, "");
            return true;
        };
        using (r.Rig.KeyBoundToPowerClaim(r.Rig.LoopbackPowerClaim)) r.Rig.Transmit = true;
        r.Drain();
        Assert.Contains("xmit 1", r.Commands);
        if (radio == "asked to transmit, then not ready")
        {
            r.C.F.Vendor.Status("interlock state=PTT_REQUESTED source=SW");
            r.C.F.Vendor.Status("interlock state=NOT_READY");
        }
        r.Rig.Transmit = false;
        r.Drain();
        Assert.Contains("xmit 0", r.Commands);
        await r.C.Pump(r.Rig.EndLoopbackArrangementWithOutcomeAsync());

        r.Rig.TxFilePlayer.Load(new float[4800], 48000, "message");
        r.Rig.TxFileStart();
        bool played = r.Rig.TxFilePlaying;
        r.Rig.TxFileStop();
        Assert.True(played, "a message was refused for a check that is over");
    }

    [Fact]
    public async Task Control_stopping_a_tune_carrier_during_a_check_is_never_refused()
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.Loopback());
        Assert.True(r.Rig.CheckHoldsTransmitter);
        Field(r.C.F.Vendor.Radio, "_txTune", true);       // a tune carrier is up
        int from = r.Commands.Count;
        r.Rig.TxTune = false;
        r.Drain();
        Assert.Contains("transmit tune 0", r.Commands.Skip(from));
        int raw = FlexBase.SendReplyCommandNoticed(r.C.F.Vendor.Radio, (_, _, _) => { }, "transmit tune 0", "a raw route");
        Assert.NotEqual(0, raw);
    }

    [Fact]
    public void Control_tune_with_no_check_starts()
    {
        using var r = new RouteRadio("AU-520");
        Assert.False(r.Rig.CheckHoldsTransmitter);
        int from = r.Commands.Count;
        r.Rig.TxTune = true;
        r.Drain();
        Assert.Contains("transmit tune 1", r.Commands.Skip(from));
    }

    [Theory]
    [InlineData("transmit tune 1", true)]
    [InlineData("transmit tune on", true)]
    [InlineData("transmit tune=1", true)]
    [InlineData("  ATU START ", true)]
    [InlineData("transmit tune 0", false)]
    [InlineData("transmit set tunepower=10", false)]
    [InlineData("atu bypass", false)]
    public void What_a_raw_tune_start_is(string command, bool start) =>
        Assert.Equal(start, FlexBase.IsRawTuneStart(command));

    // ── Repair round seven, step 5: three cleanups ─────────────────────────

    private static void QueueDesignation(RouteRadio r, Slice s, bool transmit) =>
        typeof(FlexBase).GetMethod("QueueTransmitDesignationUnless", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(r.Rig, new object?[] { s, transmit, "a test", null });

    [Fact]
    public void A_designation_the_queue_refuses_leaves_no_pending_record()
    {
        using var r = new RouteRadio("AU-520");
        r.Rig.q.MainLoop = false;                        // the queue refuses every item
        QueueDesignation(r, r.C.Tx, true);
        Assert.Null(r.Rig.PendingTransmitDesignation);
    }

    [Fact]
    public void A_designation_the_queue_drops_unrun_leaves_no_pending_record()
    {
        using var r = new RouteRadio("AU-520");
        QueueDesignation(r, r.C.Tx, true);
        Assert.NotNull(r.Rig.PendingTransmitDesignation);  // positive control: recorded while it waits
        r.Rig.CloseCommandQueue();                          // dropped, never run
        Assert.Null(r.Rig.PendingTransmitDesignation);
    }

    [Fact]
    public async Task A_claim_broken_after_its_route_was_held_holds_no_route_and_a_take_is_not_labelled_from_it()
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.OffAir());
        var claim = r.Rig.LoopbackPowerClaim;
        Assert.True(claim!.RouteHeld);                      // positive control: the route was held
        claim.Refuse("a test break");
        Assert.False(claim.RouteHeld);
        Field(r.C.Tx, "_txant", "ANT1");                    // and the slice is on the amplifier now
        Assert.False(r.Rig.TakePowerFactsFor(r.C.Tx, 1).Transverter,
            "a take was labelled a transverter take from a claim that no longer holds");
    }

    [Fact]
    public async Task A_claim_released_with_no_key_holds_no_route()
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.OffAir());
        var claim = r.Rig.LoopbackPowerClaim;
        Assert.True(claim!.RouteHeld);
        r.Rig.ReleaseCheckPowerClaim(claim);
        Assert.False(claim.RouteHeld);
    }

    [Fact]
    public async Task Control_a_claim_closed_by_its_own_key_keeps_its_route_for_the_take_of_that_carrier()
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.OffAir());
        var claim = r.Rig.LoopbackPowerClaim;
        using (r.Rig.KeyBoundToPowerClaim(claim)) r.Rig.Transmit = true;
        r.Drain();
        Assert.Contains("xmit 1", r.Commands);
        Assert.True(claim!.RouteHeld, "the route the key went out on was dropped from the take's label");
        Assert.True(r.Rig.TakePowerFactsFor(r.C.Tx, 1).Transverter);
        r.Rig.Transmit = false;
        r.Drain();
    }

    [Fact]
    public void The_bounded_roster_read_finds_FlexLibs_own_list()
    {
        using var r = new RouteRadio("AU-520");
        var roster = FlexBase.SliceRosterOf(r.C.F.Vendor.Radio);
        Assert.NotNull(roster);
        Assert.Same(r.C.F.Vendor.Radio.SliceList, roster);
    }

    [Fact]
    public async Task A_roster_held_by_another_thread_is_refused_within_the_bound_not_waited_on()
    {
        using var r = new RouteRadio("AU-520");
        Assert.True(await r.OffAir());
        var claim = r.Rig.LoopbackPowerClaim;
        Assert.Null(r.Rig.CheckPowerClaimRefusal(claim));   // positive control: it holds
        var roster = FlexBase.SliceRosterOf(r.C.F.Vendor.Radio)!;
        using var held = new System.Threading.ManualResetEventSlim();
        using var release = new System.Threading.ManualResetEventSlim();
        var holder = new System.Threading.Thread(() =>
        {
            lock (roster) { held.Set(); release.Wait(TimeSpan.FromSeconds(5)); }
        }) { IsBackground = true };
        holder.Start();
        Assert.True(held.Wait(TimeSpan.FromSeconds(5)));
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            string? refusal = r.Rig.CheckPowerClaimRefusal(claim);
            long ms = clock.ElapsedMilliseconds;
            Assert.True(ms < 1500, "the claim's question waited " + ms + " ms on a roster another thread held");
            Assert.NotNull(refusal);
            Assert.Contains("could not be read", refusal);
        }
        finally { release.Set(); holder.Join(TimeSpan.FromSeconds(5)); }
    }

    // ── What a route command is ───────────────────────────────────────────

    [Theory]
    [InlineData("slice set 1 txant=XVT-A", 1, "XVT-A", null)]
    [InlineData("slice set 0 tx=1", 0, null, true)]
    [InlineData("slice set 2 tx=0 txant=ANT1", 2, "ANT1", false)]
    public void A_transmit_route_command_is_seen_with_what_it_moves(string command, int slice, string? ant, bool? tx)
    {
        var change = CheckPowerClaim.PowerRoute.Classify(command);
        Assert.NotNull(change);
        Assert.Equal(slice, change!.Value.RouteSlice);
        Assert.Equal(ant, change.Value.RouteAnt);
        Assert.Equal(tx, change.Value.RouteTransmit);
        Assert.Null(change.Value.Rf);
        Assert.Null(change.Value.Other);
    }

    [Theory]
    [InlineData("slice set 1 audio_mute=1")]
    [InlineData("slice set 1 rxant=XVT-B")]
    public void A_slice_command_that_moves_no_route_is_no_route(string command)
    {
        Assert.Null(CheckPowerClaim.PowerRoute.Classify(command));
    }

    // ── Repair round six, blocking 3: a Loopback take's power is a setting ──

    /// <summary>
    /// Codex's ninth recheck (#1444, repair round six): a Loopback playback take
    /// on an Aurora wrote setting 1 as 5 W, the amplifier's scale, while the
    /// setting drove the XVT port. Created state: the arrangement confirmed and
    /// its route held, the take's facts read as its admission reads them.
    /// </summary>
    [Theory]
    [InlineData("AU-520")]
    [InlineData("FLEX-8600")]
    public async Task A_Loopback_playback_take_with_its_XVT_route_held_records_setting_1_on_the_transverter_route(string model)
    {
        using var r = new RouteRadio(model);
        Assert.True(await r.Loopback());
        Assert.True(r.Rig.LoopbackPowerClaim!.RouteHeld);   // positive control: the route is held
        Assert.Equal(1, r.C.F.Vendor.Radio.RFPower);          // positive control: the radio's setting is 1

        var facts = r.Rig.PlaybackTakeFacts("looped-back", SliceRecorderTarget.LoopbackEars, "loopback");
        string? Get(string key) => facts.LastOrDefault(f => f.Key == key).Value;
        Assert.Equal("1", Get("rf-power"));
        Assert.Equal(Radios.Listenback.TakePowerFacts.Transverter, Get(Radios.Listenback.TakePowerFacts.RouteKey));
        Assert.Equal(Radios.Listenback.TakePowerFacts.Setting, Get(Radios.Listenback.TakePowerFacts.UnitKey));
        Assert.Equal("1", Get(Radios.Listenback.TakePowerFacts.SettingKey));
        Assert.Single(facts, f => f.Key == "rf-power");
    }

    /// <summary>The control: an AU-520 on HF, the amplifier at setting 2 (a 10 W cap), records 10 W on the amplifier route.</summary>
    [Fact]
    public void Control_an_Aurora_HF_amplifier_take_at_a_10_W_cap_records_10_watts_on_the_amplifier_route()
    {
        using var r = new RouteRadio("AU-520");
        r.C.F.Vendor.Status("transmit rfpower=2");
        Assert.False(Radios.Listenback.TakePowerFacts.IsTransverterPort(r.C.Tx.TXAnt), r.C.Tx.TXAnt);   // positive control: an amplifier port
        var facts = r.Rig.PlaybackTakeFacts("playback", SliceRecorderTarget.TransmitSlice, "playback");
        string? Get(string key) => facts.LastOrDefault(f => f.Key == key).Value;
        Assert.Equal("10", Get("rf-power"));
        Assert.Equal(Radios.Listenback.TakePowerFacts.Amplifier, Get(Radios.Listenback.TakePowerFacts.RouteKey));
        Assert.Equal(Radios.Listenback.TakePowerFacts.Watts, Get(Radios.Listenback.TakePowerFacts.UnitKey));
        Assert.Equal("2", Get(Radios.Listenback.TakePowerFacts.SettingKey));
    }

    // ── Repair round ten, Step 2: the check's accepted drive is the evidence ──

    /// <summary>One valid transverter, index 0, FlexLib's cache reading <paramref name="dbm"/>, the rig's active one.</summary>
    private static Xvtr ValidTransverter(RouteRadio r, double dbm)
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var radio = r.C.F.Vendor.Radio;
        var x = new Xvtr(radio);
        typeof(Xvtr).GetField("_index", any)!.SetValue(x, 0);
        typeof(Xvtr).GetField("_maxPower", any)!.SetValue(x, dbm);
        typeof(Xvtr).GetField("_valid", any)!.SetValue(x, true);
        typeof(Radio).GetMethod("AddXvtr", any)!.Invoke(radio, new object[] { x });
        var mine = (List<Xvtr>)typeof(FlexBase).GetField("myXvtrs", any)!.GetValue(r.Rig)!;
        lock (mine) mine.Add(x);
        Assert.Same(x, r.Rig.ActiveXvtr);                   // positive control: the drive setter's transverter
        return x;
    }

    /// <summary>The off-air arrangement with a transverter whose cache reads +5 dBm, its check key written and reported transmitting.</summary>
    private static async Task<(RouteRadio R, Xvtr X)> OffAirKeyedOverAStaleDriveCache(bool radioReportsTheDrive)
    {
        var r = new RouteRadio("AU-520");
        var x = ValidTransverter(r, 5.0);
        Assert.True(await r.OffAir());
        Assert.Contains("xvtr set 0 max_power=-10", r.Commands);   // positive control: the check's own drive, raw, answered
        Assert.Equal(5.0, x.MaxPower);                             // and FlexLib's cache never saw it
        if (radioReportsTheDrive) r.C.F.Vendor.Status("xvtr 0 max_power=-10");
        var claim = r.Rig.LoopbackPowerClaim;
        Assert.NotNull(claim);
        using (r.Rig.KeyBoundToPowerClaim(claim)) r.Rig.Transmit = true;
        r.Drain();
        Assert.Contains("xmit 1", r.Commands);
        r.C.F.Vendor.Status("interlock state=TRANSMITTING source=SW");
        Assert.NotNull(r.Rig.CheckHoldingTransmitterWhy());          // the check holds the transmitter
        return (r, x);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Codexs_off_air_drive_raised_from_the_checks_accepted_minus_10_dBm_is_refused_whatever_FlexLibs_cache_says(bool radioReportsTheDrive)
    {
        // Codex's thirteenth recheck, blocking 2: the cache read +5, the check's
        // accepted -10 never reached it, and -5 went out as a "lowering": 5 dB up.
        var (r, x) = await OffAirKeyedOverAStaleDriveCache(radioReportsTheDrive);
        using (r)
        {
            r.Rig.XvtrDrivePowerCentiDbm = -500;
            r.Drain();
            Assert.DoesNotContain(r.Commands, c => c.StartsWith("xvtr set 0 max_power=-5", StringComparison.Ordinal));
            r.Rig.Transmit = false;
            r.Drain();
        }
    }

    [Fact]
    public async Task Control_the_off_air_drive_at_the_checks_accepted_minus_10_dBm_still_goes_while_it_holds()
    {
        var (r, x) = await OffAirKeyedOverAStaleDriveCache(radioReportsTheDrive: false);
        using (r)
        {
            r.Rig.XvtrDrivePowerCentiDbm = -1000;
            r.Drain();
            Assert.Contains("xvtr set 0 max_power=-10.00", r.Commands);
            r.Rig.Transmit = false;
            r.Drain();
        }
    }

    // ── Repair round eleven, Step 1: the drive evidence lives on the connection ──

    [Fact]
    public async Task Codexs_remade_claim_still_sees_the_arrangements_earlier_drive_lowering()
    {
        // ReassertArrangedPowerAsync makes a fresh claim for a new start. Round
        // ten's evidence lived in the arrangement's first claim, so the new one
        // judged -5 against FlexLib's +5 and let it go.
        using var r = new RouteRadio("AU-520");
        var x = ValidTransverter(r, 5.0);
        Assert.True(await r.OffAir());
        Assert.Contains("xvtr set 0 max_power=-10", r.Commands);   // positive control: the arrangement's raw drive, answered
        var first = r.Rig.LoopbackPowerClaim;
        Assert.True(await r.OffAir());                                // arranged already: the 1 W asked again, a fresh claim
        var claim = r.Rig.LoopbackPowerClaim;
        Assert.NotNull(claim);
        Assert.NotSame(first, claim);
        Assert.Equal(5.0, x.MaxPower);                                // FlexLib's cache never saw the -10
        using (r.Rig.KeyBoundToPowerClaim(claim)) r.Rig.Transmit = true;
        r.Drain();
        Assert.Contains("xmit 1", r.Commands);
        r.C.F.Vendor.Status("interlock state=TRANSMITTING source=SW");
        Assert.NotNull(r.Rig.CheckHoldingTransmitterWhy());
        r.Rig.XvtrDrivePowerCentiDbm = -500;
        r.Drain();
        Assert.DoesNotContain(r.Commands, c => c.StartsWith("xvtr set 0 max_power=-5", StringComparison.Ordinal));
        r.Rig.Transmit = false;
        r.Drain();
    }

    [Fact]
    public async Task Control_a_report_above_the_accepted_lowering_is_the_radios_word_and_a_genuine_lowering_from_it_goes()
    {
        // The radio accepted the check's -10 by its reply; a report after that
        // reply of +3 is a later change, so 0 dBm is a lowering from it.
        var (r, x) = await OffAirKeyedOverAStaleDriveCache(radioReportsTheDrive: false);
        using (r)
        {
            r.C.F.Vendor.Status("xvtr 0 max_power=3.00");
            Assert.Equal(3.0, x.MaxPower);
            r.Rig.XvtrDrivePowerCentiDbm = 0;
            r.Drain();
            Assert.Contains("xvtr set 0 max_power=0.00", r.Commands);
            r.Rig.XvtrDrivePowerCentiDbm = 300;
            r.Drain();
            Assert.Equal(1, r.Commands.Count(c => c == "xvtr set 0 max_power=0.00"));
            Assert.DoesNotContain("xvtr set 0 max_power=3.00", r.Commands);   // and the raise back is still refused
            r.Rig.Transmit = false;
            r.Drain();
        }
    }
}
