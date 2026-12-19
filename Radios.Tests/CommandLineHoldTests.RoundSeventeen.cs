using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// Repair round seventeen (#1444, Codex's twentieth recheck at 2ddb8346): the
/// check at the bytes reads the claim's rosters lock-free, and FlexLib changes
/// its lists and raises its events in the middle of its own parse. A new slice
/// was published before its first status (receive, 0 MHz by default), and a
/// removed transverter's word stood until the claim's own handler ran, after
/// the rig's. Since this round FlexLib marks the lifetime boundary itself (a
/// slice awaiting its first status, a status being applied, an object whose
/// life has ended; a transverter's word ended in the parse of its removal),
/// and the check reads anything short of a settled, living object as unknown.
/// First Codex's probe files as written (the three new probes red on
/// 2ddb8346, the nested-token and lowerer controls green), then one test per
/// window, asked from a subscriber registered before the claim, after it, and
/// from inside the parse, in both the open-claim and written-key phases. In
/// memory only; nothing keys.
/// </summary>
public sealed partial class CommandLineHoldTests
{
    // ── Codex's twentieth recheck, as written (Review20_*) ──────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Review20_new_slice_between_add_and_status(bool writtenKey)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var connection = Connection(c);
        const string command = "slice tune 6 7.100000";
        int sequence = -1;
        bool observedDefault = false;
        System.ComponentModel.PropertyChangedEventHandler after = (_, e) =>
        {
            if (e.PropertyName != "SliceList") return;
            var slice = SliceRoster(held.Claim).FirstOrDefault(s => s.Index == 6);
            if (slice == null) return;
            observedDefault = !slice.IsTransmitSlice && slice.Freq == 0;
            sequence = Send(radio, command);
        };
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            Assert.Equal(0, Send(radio, command));
            radio.PropertyChanged += after;
            c.F.Vendor.Status("slice 6 in_use=1 RF_frequency=14.100000 mode=USB tx=1");
            radio.PropertyChanged -= after;
            Assert.True(observedDefault);
            Assert.True(radio.FindSliceByIndex(6).IsTransmitSlice);
            Assert.Equal(0, Send(radio, command));
            Assert.Equal(0, sequence);
            Assert.Equal(0, Sent(c, command));
        }
        finally { radio.PropertyChanged -= after; c.F.Rig.Transmit = false; Drain(c); }
    }

    [Fact]
    public void Review20_nested_identical_recorded_send_has_its_own_token()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var connection = Connection(c);
        const string command = "xvtr set 0 max_power=2.00";
        Transverter(c, 5);
        c.F.Vendor.Status("xvtr 0 max_power=5.00");
        int depth = 0;
        long outer = 0, inner = 0;
        bool innerWritten = false;
        c.F.Vendor.Transport.BeforeAdmission = text =>
        {
            if (text != command) return;
            if (depth++ == 0)
            {
                outer = FlexBase.RecordedLine.OwnDrive(CommandWriteAuthority.Current, command);
                FlexBase.SendReplyCommandRecorded(radio, (_, _, _) => { }, command, "nested", out innerWritten);
            }
            else inner = FlexBase.RecordedLine.OwnDrive(CommandWriteAuthority.Current, command);
        };
        try
        {
            FlexBase.SendReplyCommandRecorded(radio, (_, _, _) => { }, command, "outer", out bool outerWritten);
            Assert.True(outerWritten);
            Assert.True(innerWritten);
        }
        finally { c.F.Vendor.Transport.BeforeAdmission = null; }
        Assert.NotEqual(0, outer);
        Assert.NotEqual(0, inner);
        Assert.NotEqual(outer, inner);
        Assert.Equal(2, Sent(c, command));
    }

    [Fact]
    public void Review20_early_removal_handler_before_claim_sees_dead_drive()
    {
        using var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        c.F.Vendor.Status("xvtr 3 max_power=5.00");
        const string command = "xvtr set 3 max_power=2.00";
        int seen = -1;
        bool removed = false;
        Radio.XvtrRemovedEventHandler early = _ =>
        {
            removed = radio.FindXvtrByIndex(3) == null;
            seen = Send(radio, command);
        };
        radio.XvtrRemoved += early;
        try
        {
            using var held = new Held(c);
            Assert.Null(Ask(Line(Connection(c), command)));
            c.F.Vendor.Status("xvtr 3 in_use=0");
            Assert.True(removed);
            Assert.Equal(0, Send(radio, command));
            Assert.Equal(0, seen);
        }
        finally { radio.XvtrRemoved -= early; }
    }

    [Fact]
    public void Review20_accepted_old_drive_keeps_bound_after_new_word()
    {
        using var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        var connection = Connection(c);
        c.F.Vendor.Status("xvtr 3 max_power=5.00");
        var reply = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = null;
        int seq = FlexBase.SendReplyCommandRecorded(radio, (_, _, _) => { },
            "xvtr set 3 max_power=2.00", "old object", out bool written);
        c.F.Vendor.Transport.CommandWritten = reply;
        Assert.True(written);
        Assert.Single(TransverterDriveEvidence.On(connection).Of(3).Pending);
        Assert.NotEqual(0, seq);
        c.F.Vendor.Status("xvtr 3 in_use=0");
        c.F.Vendor.Reply(seq, 0, "");
        c.F.Vendor.Status("xvtr 3 max_power=8.00");
        Assert.Equal(8, radio.FindXvtrByIndex(3).MaxPower);
        Assert.Equal(8, TransverterDriveEvidence.On(connection).Of(3).LastWord);
        Assert.Equal(2, TransverterDriveEvidence.On(connection).Bound(3));
        using (var held = new Held(c))
        {
            Assert.Equal(0, Send(radio, "xvtr set 3 max_power=7.00"));
            Assert.NotEqual(0, Send(radio, "xvtr set 3 max_power=1.00"));
        }
        Assert.NotEqual(0, Send(radio, "xvtr set 3 max_power=7.00"));
    }

    // ── Window 1: a new slice, published before its first status ────────────

    /// <summary>
    /// What was asked from inside a window: the sequence a raw send got (0 is
    /// refused), and the check's answer to the same line.
    /// </summary>
    private sealed record Asked(string Where, int Sequence, string? Refusal);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_new_slice_is_unknown_to_every_subscriber_and_inside_its_own_first_status_until_that_status_is_applied(bool subscriberFirst, bool writtenKey)
    {
        // FlexLib's parse of a new slice: AddSlice (the "SliceList" change,
        // raised synchronously) BEFORE slc.StatusUpdate, which then applies the
        // status key by key, raising each property as it goes. In that whole
        // span the slice reads receive at 0 MHz, then receive at 14.1 MHz, and
        // only at "tx=1" the transmit slice. A tune to another band asked
        // anywhere in it is refused while held.
        using var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        const string command = "slice tune 6 7.100000";
        var asked = new List<Asked>();
        Held? held = null;
        CommandConnection connection = Connection(c);
        Slice? created = null;
        PropertyChangedEventHandler inside = (_, e) =>
            asked.Add(new Asked("inside its status, at " + e.PropertyName, Send(radio, command), Ask(Line(connection, command))));
        PropertyChangedEventHandler onList = (_, e) =>
        {
            if (e.PropertyName != "SliceList" || created != null) return;
            created = radio.SliceList.FirstOrDefault(s => s.Index == 6);
            if (created == null) return;
            asked.Add(new Asked("SliceList", Send(radio, command), Ask(Line(connection, command))));
            created.PropertyChanged += inside;
        };
        if (subscriberFirst) radio.PropertyChanged += onList;
        try
        {
            held = new Held(c);
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            if (!subscriberFirst) radio.PropertyChanged += onList;
            c.F.Vendor.Status("slice 6 in_use=1 RF_frequency=14.100000 mode=USB tx=1");
            Assert.NotNull(created);                                       // the window was reached
            Assert.Contains(asked, a => a.Where == "SliceList");
            Assert.Contains(asked, a => a.Where == "inside its status, at Freq");
            foreach (var a in asked)
            {
                Assert.True(a.Sequence == 0, "a tune went from " + a.Where);
                Assert.True(a.Refusal != null, "the check passed a tune asked from " + a.Where);
            }
            Assert.True(radio.FindSliceByIndex(6).IsTransmitSlice);
            Assert.Equal(0, Send(radio, command));                         // settled: the transmit slice, another band
            Assert.Equal(0, Sent(c, command));
            Assert.NotEqual(0, Send(radio, "slice tune 6 14.150000"));     // positive control: its own band goes
        }
        finally
        {
            radio.PropertyChanged -= onList;
            if (created != null) created.PropertyChanged -= inside;
            c.F.Rig.Transmit = false; Drain(c); held?.Dispose();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_existing_slices_status_read_half_applied_is_unknown_and_its_settled_status_is_read_whole(bool writtenKey)
    {
        // The same partial status on a slice FlexLib already holds: a receive
        // slice at 14.1 whose next status moves it to 7.1 AND makes it the
        // transmit slice, frequency first. In between it reads receive at 7.1.
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var connection = Connection(c);
        const string command = "slice tune 6 21.200000";
        var asked = new List<Asked>();
        c.F.Vendor.Status("slice 6 in_use=1 RF_frequency=14.100000 mode=USB tx=0");
        var six = radio.FindSliceByIndex(6);
        PropertyChangedEventHandler inside = (_, e) =>
            asked.Add(new Asked("inside its status, at " + e.PropertyName, Send(radio, command), Ask(Line(connection, command))));
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            Assert.Null(Ask(Line(connection, command)));                    // positive control: a receive slice's tune goes
            six.PropertyChanged += inside;
            c.F.Vendor.Status("slice 6 RF_frequency=7.100000 tx=1");
            six.PropertyChanged -= inside;
            Assert.Contains(asked, a => a.Where == "inside its status, at Freq");
            foreach (var a in asked)
            {
                Assert.True(a.Sequence == 0, "a tune went from " + a.Where);
                Assert.True(a.Refusal != null, "the check passed a tune asked from " + a.Where);
            }
            Assert.True(six.IsTransmitSlice);
            Assert.NotNull(Ask(Line(connection, command)));                 // settled: the transmit slice, another band
            Assert.Null(Ask(Line(connection, "slice tune 6 7.150000")));    // and its own band goes
        }
        finally { six.PropertyChanged -= inside; c.F.Rig.Transmit = false; Drain(c); }
    }

    // ── Window 2: a removed slice, before the roster drops it ───────────────

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_removed_slice_is_unknown_to_every_removal_subscriber_before_or_after_the_claim(bool subscriberFirst, bool writtenKey)
    {
        // FlexLib's RemoveSlice: out of the list, then SliceRemoved, then the
        // "SliceList" change. A subscriber before the claim's still sees the
        // claim's copy holding the dead receive slice.
        using var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        const string command = "slice tune 6 21.200000";
        var asked = new List<Asked>();
        Held? held = null;
        CommandConnection connection = Connection(c);
        bool rosterStillHeldIt = false;
        Radio.SliceRemovedEventHandler onRemoved = s =>
        {
            if (s?.Index != 6) return;
            if (held != null) rosterStillHeldIt |= SliceRoster(held.Claim).Any(r => ReferenceEquals(r, s));
            asked.Add(new Asked("SliceRemoved", Send(radio, command), Ask(Line(connection, command))));
        };
        PropertyChangedEventHandler onList = (_, e) =>
        {
            if (e.PropertyName != "SliceList" || radio.FindSliceByIndex(6) != null) return;
            asked.Add(new Asked("SliceList", Send(radio, command), Ask(Line(connection, command))));
        };
        c.F.Vendor.Status("slice 6 in_use=1 RF_frequency=14.100000 mode=USB tx=0");
        if (subscriberFirst) { radio.SliceRemoved += onRemoved; radio.PropertyChanged += onList; }
        try
        {
            held = new Held(c);
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            Assert.Null(Ask(Line(connection, command)));                    // positive control: a receive slice's tune goes
            if (!subscriberFirst) { radio.SliceRemoved += onRemoved; radio.PropertyChanged += onList; }
            c.F.Vendor.Status("slice 6 in_use=0");
            Assert.Contains(asked, a => a.Where == "SliceRemoved");
            Assert.Contains(asked, a => a.Where == "SliceList");
            if (subscriberFirst) Assert.True(rosterStillHeldIt);           // the window was reached
            foreach (var a in asked)
            {
                Assert.True(a.Sequence == 0, "a tune went from " + a.Where);
                Assert.True(a.Refusal != null, "the check passed a tune asked from " + a.Where);
            }
            Assert.Equal(0, Sent(c, command));
        }
        finally
        {
            radio.SliceRemoved -= onRemoved; radio.PropertyChanged -= onList;
            c.F.Rig.Transmit = false; Drain(c); held?.Dispose();
        }
    }

    // ── Window 3: a removed transverter's word ──────────────────────────────

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_removed_transverters_word_ends_before_every_removal_subscriber_before_or_after_the_claim(bool subscriberFirst, bool writtenKey)
    {
        using var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        const string command = "xvtr set 3 max_power=2.00";
        var asked = new List<Asked>();
        Held? held = null;
        CommandConnection connection = Connection(c);
        long removedAt = -1;
        Radio.XvtrRemovedEventHandler onRemoved = x =>
        {
            if (x?.Index != 3) return;
            removedAt = TransverterDriveEvidence.On(connection).Of(3).RemovedAt;
            asked.Add(new Asked("XvtrRemoved", Send(radio, command), Ask(Line(connection, command))));
        };
        c.F.Vendor.Status("xvtr 3 max_power=5.00");
        if (subscriberFirst) radio.XvtrRemoved += onRemoved;
        try
        {
            held = new Held(c);
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            Assert.Null(Ask(Line(connection, command)));                    // positive control: a lowering goes
            if (!subscriberFirst) radio.XvtrRemoved += onRemoved;
            c.F.Vendor.Status("xvtr 3 in_use=0");
            var a = Assert.Single(asked);
            Assert.True(removedAt > 0, "the drive book's word was still standing at XvtrRemoved");
            Assert.True(a.Sequence == 0, "a drive went from " + a.Where);
            Assert.True(a.Refusal != null, "the check passed a drive asked from " + a.Where);
            Assert.Equal(0, Sent(c, command));
            // One place ends the word: the book's own reader of the line after it changes nothing.
            Assert.Equal(removedAt, TransverterDriveEvidence.On(connection).Of(3).RemovedAt);
        }
        finally { radio.XvtrRemoved -= onRemoved; c.F.Rig.Transmit = false; Drain(c); held?.Dispose(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Inside_FlexLibs_parse_of_a_removal_the_ended_transverter_is_unknown_before_and_after_its_word_ends(bool writtenKey)
    {
        // The two marks are made in the parse, in order: the object ended, then
        // its word ended (Radio.XvtrLifeEnding), then the list loses it. Asked
        // at the hook, the object is ended and still listed, and the book's word
        // has not ended yet: neither may authorise the drive.
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var connection = Connection(c);
        const string command = "xvtr set 3 max_power=2.00";
        var asked = new List<Asked>();
        var installed = Radio.XvtrLifeEnding;
        Assert.NotNull(installed);
        bool endedAndListed = false;
        c.F.Vendor.Status("xvtr 3 max_power=5.00");
        Radio.XvtrLifeEnding = (r, conn, index) =>
        {
            if (ReferenceEquals(r, radio) && index == 3)
            {
                var x = radio.FindXvtrByIndex(3);
                endedAndListed = x != null && x.LifeEnded && XvtrRoster(held.Claim).Contains(x)
                    && TransverterDriveEvidence.On(connection).Of(3).LastWord == 5;
                asked.Add(new Asked("before the word ends", Send(radio, command), Ask(Line(connection, command))));
            }
            installed!(r, conn, index);
            if (ReferenceEquals(r, radio) && index == 3)
                asked.Add(new Asked("after the word ends", Send(radio, command), Ask(Line(connection, command))));
        };
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            Assert.Null(Ask(Line(connection, command)));                    // positive control: a lowering goes
            c.F.Vendor.Status("xvtr 3 in_use=0");
            Assert.True(endedAndListed, "the window (object ended, still listed, word standing) was not reached");
            Assert.Equal(2, asked.Count);
            foreach (var a in asked)
            {
                Assert.True(a.Sequence == 0, "a drive went from " + a.Where);
                Assert.True(a.Refusal != null, "the check passed a drive asked from " + a.Where);
            }
        }
        finally { Radio.XvtrLifeEnding = installed; c.F.Rig.Transmit = false; Drain(c); }
    }

    // ── Window 4: the key's own route question, at its bytes ────────────────

    /// <summary>Make the claim hold a confirmed route on <paramref name="slice"/> at XVTA, as the route write's acceptance and report would.</summary>
    private static void HoldRouteOn(CheckPowerClaim claim, Slice slice)
    {
        typeof(Slice).GetField("_txant", Any)!.SetValue(slice, "XVTA");
        typeof(CheckPowerClaim).GetField("_routeSlice", Any)!.SetValue(claim, slice);
        typeof(CheckPowerClaim).GetField("_routeAnt", Any)!.SetValue(claim, "XVTA");
        typeof(CheckPowerClaim).GetField("_routeHeld", Any)!.SetValue(claim, true);
    }

    private static string? RouteRefusalNow(CheckPowerClaim claim) =>
        (string?)typeof(CheckPowerClaim).GetMethod("RouteRefusalNow", Any)!.Invoke(claim, null);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_keys_route_question_reads_a_new_slice_as_unknown_until_its_first_status_is_applied(bool writtenKey)
    {
        // A slice of ours the radio creates as the transmit slice moves the
        // transmitter off the route's slice. Until its first status is applied
        // it reads receive, so the key's pin question used to pass it.
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var answers = new List<(string Where, string? Refusal)>();
        Slice? created = null;
        PropertyChangedEventHandler inside = (_, e) => answers.Add(("inside its status, at " + e.PropertyName, RouteRefusalNow(held.Claim)));
        PropertyChangedEventHandler onList = (_, e) =>
        {
            if (e.PropertyName != "SliceList" || created != null) return;
            created = radio.SliceList.FirstOrDefault(s => s.Index == 6);
            if (created == null) return;
            answers.Add(("SliceList", RouteRefusalNow(held.Claim)));
            created.PropertyChanged += inside;
        };
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            HoldRouteOn(held.Claim, c.Tx);
            Assert.Null(RouteRefusalNow(held.Claim));                       // positive control: the route stands
            radio.PropertyChanged += onList;
            c.F.Vendor.Status("slice 6 in_use=1 RF_frequency=14.100000 mode=USB tx=1");
            Assert.NotNull(created);
            Assert.Contains(answers, a => a.Where == "SliceList");
            foreach (var a in answers) Assert.True(a.Refusal != null, "the route stood at " + a.Where);
            Assert.NotNull(RouteRefusalNow(held.Claim));                    // settled: another transmit slice, unproven
        }
        finally
        {
            radio.PropertyChanged -= onList;
            if (created != null) created.PropertyChanged -= inside;
            c.F.Rig.Transmit = false; Drain(c);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_keys_route_question_never_reads_the_route_slice_half_way_through_a_status(bool writtenKey)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var answers = new List<(string Where, string? Refusal)>();
        PropertyChangedEventHandler inside = (_, e) => answers.Add(("inside its status, at " + e.PropertyName, RouteRefusalNow(held.Claim)));
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            HoldRouteOn(held.Claim, c.Tx);
            Assert.Null(RouteRefusalNow(held.Claim));                       // positive control: the route stands
            c.Tx.PropertyChanged += inside;
            c.F.Vendor.Status("slice 1 RF_frequency=14.250000 txant=XVTA tx=1");
            c.Tx.PropertyChanged -= inside;
            Assert.Contains(answers, a => a.Where == "inside its status, at Freq");
            foreach (var a in answers) Assert.True(a.Refusal != null, "the route was read half way through a status, at " + a.Where);
            Assert.Null(RouteRefusalNow(held.Claim));                       // settled, and unchanged in substance: the route stands
        }
        finally { c.Tx.PropertyChanged -= inside; c.F.Rig.Transmit = false; Drain(c); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_routes_rules_follow_the_route_slices_object_not_its_index(bool writtenKey)
    {
        // The hold's rules judged a route command by the route slice's index,
        // which outlives the object: once the route's slice is removed and
        // another is created at the index, "slice set 1 tx=1" designated the
        // new object transmit and was read as the check re-asserting its own.
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var connection = Connection(c);
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            HoldRouteOn(held.Claim, c.Tx);
            var gate = typeof(CheckPowerClaim).GetField("_gate", Any)!.GetValue(held.Claim)!;
            lock (gate) typeof(CheckPowerClaim).GetMethod("PublishRulesLocked", Any)!.Invoke(held.Claim, null);
            Assert.Same(c.Tx, held.Claim.Rules.RouteObject);
            Assert.Null(Ask(Line(connection, "slice set 1 tx=1")));            // positive control: re-asserting its own route goes
            Assert.Null(Ask(Line(connection, "slice set 1 txant=XVTA")));
            Assert.NotNull(Ask(Line(connection, "slice remove 1")));           // and removing its slice is refused
            c.F.Vendor.Status("slice 1 in_use=0");
            Assert.True(c.Tx.LifeEnded);
            c.F.Vendor.Status("slice 1 in_use=1 RF_frequency=14.200000 mode=USB");
            Assert.NotSame(c.Tx, radio.FindSliceByIndex(1));
            Assert.NotNull(Ask(Line(connection, "slice set 1 tx=1")));         // the new object is not the route
            Assert.NotNull(Ask(Line(connection, "slice set 1 txant=XVTA")));
            Assert.Null(Ask(Line(connection, "slice remove 1")));              // nor is removing it the route's removal
        }
        finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    // ── Controls ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Control_an_ordinary_receive_slice_tune_still_goes_once_its_status_is_applied_in_either_creation_order(bool writtenKey)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            // Status before the creating command's reply: known at its status.
            // Its statuses say tx=0 outright (repair round eighteen): a receive
            // slice is one the radio reported as receive, never FlexLib's default.
            c.F.Vendor.Status("slice 6 in_use=1 RF_frequency=14.100000 mode=USB tx=0");
            Assert.False(radio.FindSliceByIndex(6).FirstStatusPending);
            Assert.NotEqual(0, Send(radio, "slice tune 6 21.200000"));
            // Reply before the status: an index FlexLib does not hold yet is unknown and refused while held (round fifteen's rule, unchanged)...
            Assert.Null(radio.FindSliceByIndex(7));
            Assert.Equal(0, Send(radio, "slice tune 7 21.200000"));
            // ...and goes once its status arrives.
            c.F.Vendor.Status("slice 7 in_use=1 RF_frequency=7.100000 mode=LSB tx=0");
            Assert.NotEqual(0, Send(radio, "slice tune 7 21.200000"));
        }
        finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    [Fact]
    public void Control_outside_a_hold_a_tune_or_drive_asked_inside_any_window_goes_as_it_always_did()
    {
        using var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        var sent = new List<(string Where, int Sequence)>();
        Slice? created = null;
        PropertyChangedEventHandler onList = (_, e) =>
        {
            if (e.PropertyName != "SliceList" || created != null) return;
            created = radio.SliceList.FirstOrDefault(s => s.Index == 6);
            if (created != null) sent.Add(("new slice", Send(radio, "slice tune 6 7.100000")));
        };
        Radio.XvtrRemovedEventHandler onRemoved = x => sent.Add(("removed transverter", Send(radio, "xvtr set 3 max_power=9.00")));
        Radio.SliceRemovedEventHandler onSliceRemoved = s => sent.Add(("removed slice", Send(radio, "slice tune 6 21.200000")));
        radio.PropertyChanged += onList; radio.XvtrRemoved += onRemoved; radio.SliceRemoved += onSliceRemoved;
        try
        {
            c.F.Vendor.Status("slice 6 in_use=1 RF_frequency=14.100000 mode=USB tx=1");
            c.F.Vendor.Status("xvtr 3 max_power=5.00");
            c.F.Vendor.Status("xvtr 3 in_use=0");
            c.F.Vendor.Status("slice 6 in_use=0");
            Assert.Equal(3, sent.Count);
            foreach (var s in sent) Assert.True(s.Sequence != 0, "outside a hold a command was refused from " + s.Where);
        }
        finally { radio.PropertyChanged -= onList; radio.XvtrRemoved -= onRemoved; radio.SliceRemoved -= onSliceRemoved; }
    }

    [Fact]
    public void FlexLibs_lifetime_marks_are_made_where_this_round_puts_them()
    {
        // Positive controls for the marks themselves, so a test above that
        // passes cannot be passing because a mark is never made.
        using var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        Slice? created = null;
        bool pendingAtList = false, beingAppliedInside = false;
        PropertyChangedEventHandler inside = (_, e) => beingAppliedInside |= created!.StatusBeingApplied;
        PropertyChangedEventHandler onList = (_, e) =>
        {
            if (e.PropertyName != "SliceList" || created != null) return;
            created = radio.SliceList.FirstOrDefault(s => s.Index == 6);
            if (created == null) return;
            pendingAtList = created.FirstStatusPending && !created.StatusBeingApplied;
            created.PropertyChanged += inside;
        };
        radio.PropertyChanged += onList;
        try { c.F.Vendor.Status("slice 6 in_use=1 RF_frequency=14.100000 mode=USB"); }
        finally { radio.PropertyChanged -= onList; if (created != null) created.PropertyChanged -= inside; }
        Assert.True(pendingAtList);
        Assert.True(beingAppliedInside);
        var six = radio.FindSliceByIndex(6);
        Assert.False(six.FirstStatusPending);
        Assert.False(six.StatusBeingApplied);
        Assert.Equal(0, six.StatusSequence & 1);
        Assert.False(six.LifeEnded);
        c.F.Vendor.Status("slice 6 in_use=0");
        Assert.True(six.LifeEnded);
        c.F.Vendor.Status("xvtr 3 max_power=5.00");
        var x = radio.FindXvtrByIndex(3);
        Assert.False(x.LifeEnded);
        c.F.Vendor.Status("xvtr 3 in_use=0");
        Assert.True(x.LifeEnded);
        // Any first status ends the first-status mark (another client's slice is often first heard of by
        // a partial line); only a waveform_status line, applied to no field, leaves it pending. Since repair
        // round eighteen that mark no longer makes a field known: each field waits for its own key.
        c.F.Vendor.Status("slice 5 RF_frequency=14.100000");
        Assert.False(radio.FindSliceByIndex(5).FirstStatusPending);
        c.F.Vendor.Status("slice 4 waveform_status test");
        Assert.True(radio.FindSliceByIndex(4).FirstStatusPending);
        c.F.Vendor.Status("slice 4 RF_frequency=14.100000");
        Assert.False(radio.FindSliceByIndex(4).FirstStatusPending);
    }
}
