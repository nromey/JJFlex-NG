#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Flex.Smoothlake.FlexLib;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// #1288: Home's Offset field set only the repeater direction, which the radio
/// stores and never acts on, so "Offset plus" read as done and the radio
/// transmitted simplex. Measured on an 8600 (2026-11-23 and 2026-11-24): only
/// the slice's <c>tx_offset_freq</c> moves the transmit frequency. These drive
/// the real vendored Radio and Slice over the house fake transport and count
/// what is sent; no radio, no window.
/// </summary>
/// <remarks>
/// Noel's rulings, 2026-11-24: the size is typed in the Offset field in
/// kilohertz (decision 1); with no size, the band's customary one, and on 6 m
/// none, so the size is said to be unset and the radio stays simplex
/// (decision 2); leaving FM leaves the offset alone (decision 4).
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class RepeaterOffsetTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(RepeaterOffsetTests));
    public void Dispose() => _scope.Dispose();

    /// <summary>The fixture's selected slice (1, active) moved to <paramref name="mhz"/> in
    /// <paramref name="mode"/>, with any further status for it.</summary>
    private static RadioCase Selected(double mhz, string mode = "FM", string status = "")
    {
        var c = new RadioCase();
        VendorRadioFixture.SetFrequencyCache(c.Tx, mhz);
        c.F.Vendor.Status(("slice 1 mode=" + mode + " " + status).Trim());
        c.F.Vendor.Transport.Written.Clear();
        return c;
    }

    private static void Drain(RadioCase c)
    {
        while (c.F.Rig.q.Count > 0) c.F.Rig.RunQueuedItem(c.F.Rig.q.Dequeue());
    }

    private static List<string> Sent(RadioCase c, string field) =>
        c.F.Vendor.Transport.Commands.Where(x => x.Contains(" " + field + "=")).ToList();

    // ---- the pure rules ----

    [Theory]
    [InlineData(28_000_000UL, 100)]
    [InlineData(29_620_000UL, 100)]
    [InlineData(29_700_000UL, 100)]
    [InlineData(144_000_000UL, 600)]
    [InlineData(146_940_000UL, 600)]
    [InlineData(148_000_000UL, 600)]
    [InlineData(420_000_000UL, 5_000)]
    [InlineData(442_100_000UL, 5_000)]
    public void Each_band_with_a_custom_has_its_customary_size(ulong hz, int khz) =>
        Assert.Equal(khz, FlexBase.BandDefaultRepeaterOffsetKHz(hz));

    [Theory]
    [InlineData(52_525_000UL)]    // 6 m: ruled no default
    [InlineData(50_000_000UL)]
    [InlineData(14_250_000UL)]
    [InlineData(27_999_999UL)]
    [InlineData(29_700_001UL)]
    [InlineData(222_000_000UL)]
    public void Six_meters_and_the_rest_have_no_customary_size(ulong hz) =>
        Assert.Null(FlexBase.BandDefaultRepeaterOffsetKHz(hz));

    [Fact]
    public void The_transmit_offset_is_the_size_with_the_direction_s_sign()
    {
        Assert.Equal(0.6, FlexBase.SignedTxOffsetMhz(FlexBase.OffsetDirections.plus, 600), 9);
        Assert.Equal(-0.6, FlexBase.SignedTxOffsetMhz(FlexBase.OffsetDirections.minus, 600), 9);
        Assert.Equal(0d, FlexBase.SignedTxOffsetMhz(FlexBase.OffsetDirections.off, 600));
        Assert.Equal(5d, FlexBase.SignedTxOffsetMhz(FlexBase.OffsetDirections.plus, 5_000), 9);
    }

    [Fact]
    public void A_size_of_the_slice_s_own_wins_over_the_band_s_custom()
    {
        var o = FlexBase.PlanRepeaterOffset(FlexBase.OffsetDirections.minus, 170, 29_620_000UL);
        Assert.Equal(new RepeaterOffsetOutcome(FlexBase.OffsetDirections.minus, 170, false, false), o);
    }

    [Fact]
    public void With_no_size_and_no_custom_plus_is_refused_as_simplex()
    {
        var o = FlexBase.PlanRepeaterOffset(FlexBase.OffsetDirections.plus, 0, 52_525_000UL);
        Assert.True(o.SizeNotSet);
        Assert.Equal(FlexBase.OffsetDirections.off, o.Direction);
        Assert.Equal(0, o.SizeKHz);
    }

    // ---- what reaches the radio ----

    /// <summary>
    /// The defect: plus sent only <c>repeater_offset_dir</c>. It sends the
    /// transmit offset now, and on 10 m with no size of the slice's own, the
    /// band's 100 kHz, stored on the slice too.
    /// </summary>
    [Fact]
    public void Plus_on_ten_meters_with_no_size_moves_the_transmit_frequency_up_100_kilohertz()
    {
        using var c = Selected(29.62);
        var outcome = c.F.Rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus);
        Drain(c);

        Assert.Equal(new RepeaterOffsetOutcome(FlexBase.OffsetDirections.plus, 100, true, false), outcome);
        Assert.Equal(new[] { "slice set 1 tx_offset_freq=0.100000" }, Sent(c, "tx_offset_freq"));
        Assert.Equal(new[] { "slice set 1 fm_repeater_offset_freq=0.100000" }, Sent(c, "fm_repeater_offset_freq"));
        Assert.Equal(new[] { "slice set 1 repeater_offset_dir=up" }, Sent(c, "repeater_offset_dir"));
    }

    /// <summary>The Offset field's own route, the property it always set, now carries the offset too.</summary>
    [Fact]
    public void Setting_the_direction_property_sets_the_transmit_offset()
    {
        using var c = Selected(29.62, status: "fm_repeater_offset_freq=0.100000");
        c.F.Rig.OffsetDirection = FlexBase.OffsetDirections.minus;
        Drain(c);

        Assert.Equal(new[] { "slice set 1 tx_offset_freq=-0.100000" }, Sent(c, "tx_offset_freq"));
        Assert.Equal(new[] { "slice set 1 repeater_offset_dir=down" }, Sent(c, "repeater_offset_dir"));
    }

    [Fact]
    public void Minus_with_the_slice_s_own_600_kilohertz_sends_minus_600_and_leaves_the_size()
    {
        using var c = Selected(146.94, status: "fm_repeater_offset_freq=0.600000");
        var outcome = c.F.Rig.SetRepeaterOffset(FlexBase.OffsetDirections.minus);
        Drain(c);

        Assert.Equal(new RepeaterOffsetOutcome(FlexBase.OffsetDirections.minus, 600, false, false), outcome);
        Assert.Equal(new[] { "slice set 1 tx_offset_freq=-0.600000" }, Sent(c, "tx_offset_freq"));
        Assert.Empty(Sent(c, "fm_repeater_offset_freq"));
    }

    [Fact]
    public void Off_clears_the_transmit_offset()
    {
        using var c = Selected(29.62, status: "fm_repeater_offset_freq=0.100000 repeater_offset_dir=UP tx_offset_freq=0.100000");
        var outcome = c.F.Rig.SetRepeaterOffset(FlexBase.OffsetDirections.off);
        Drain(c);

        Assert.Equal(FlexBase.OffsetDirections.off, outcome!.Value.Direction);
        Assert.Equal(new[] { "slice set 1 tx_offset_freq=0.000000" }, Sent(c, "tx_offset_freq"));
        Assert.Equal(new[] { "slice set 1 repeater_offset_dir=simplex" }, Sent(c, "repeater_offset_dir"));
        Assert.Empty(Sent(c, "fm_repeater_offset_freq"));   // the size is kept for the next plus or minus
    }

    /// <summary>
    /// 6 m with no size: refused, said as such, and the radio left simplex.
    /// A transmit offset left over from elsewhere is cleared rather than kept
    /// under a direction the operator was just told is simplex.
    /// </summary>
    [Fact]
    public void Plus_on_six_meters_with_no_size_leaves_the_radio_simplex()
    {
        using var c = Selected(52.525, status: "tx_offset_freq=0.500000");
        var outcome = c.F.Rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus);
        Drain(c);

        Assert.True(outcome!.Value.SizeNotSet);
        Assert.Empty(Sent(c, "repeater_offset_dir"));   // already simplex: FlexLib sends nothing equal
        Assert.Equal(new[] { "slice set 1 tx_offset_freq=0.000000" }, Sent(c, "tx_offset_freq"));
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.Contains("repeater_offset_dir=up"));
    }

    [Fact]
    public void A_typed_size_with_plus_set_moves_the_transmit_offset_to_it()
    {
        using var c = Selected(146.94, status: "repeater_offset_dir=UP");
        var outcome = c.F.Rig.SetRepeaterOffsetSize(600);
        Drain(c);

        Assert.Equal(new RepeaterOffsetOutcome(FlexBase.OffsetDirections.plus, 600, false, false), outcome);
        Assert.Equal(new[] { "slice set 1 fm_repeater_offset_freq=0.600000" }, Sent(c, "fm_repeater_offset_freq"));
        Assert.Equal(new[] { "slice set 1 tx_offset_freq=0.600000" }, Sent(c, "tx_offset_freq"));
    }

    [Fact]
    public void A_typed_size_with_no_direction_is_stored_and_the_radio_stays_simplex()
    {
        using var c = Selected(146.94);
        var outcome = c.F.Rig.SetRepeaterOffsetSize(600);
        Drain(c);

        Assert.Equal(new RepeaterOffsetOutcome(FlexBase.OffsetDirections.off, 600, false, false), outcome);
        Assert.Equal(new[] { "slice set 1 fm_repeater_offset_freq=0.600000" }, Sent(c, "fm_repeater_offset_freq"));
        // Simplex, said to the radio whatever its cache holds (decision 8).
        Assert.Equal(new[] { "slice set 1 tx_offset_freq=0.000000" }, Sent(c, "tx_offset_freq"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(FlexBase.MaxRepeaterOffsetKHz + 1)]
    public void A_size_outside_the_field_s_range_sends_nothing(int khz)
    {
        using var c = Selected(146.94, status: "repeater_offset_dir=UP");
        Assert.Null(c.F.Rig.SetRepeaterOffsetSize(khz));
        Drain(c);
        Assert.Empty(c.F.Vendor.Transport.Commands);
    }

    /// <summary>
    /// The plus is written onto the slice it was pressed on, even when another
    /// slice is selected before the queue runs.
    /// </summary>
    [Fact]
    public void The_offset_lands_on_the_slice_it_was_set_on()
    {
        using var c = Selected(29.62);
        c.F.Rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus);
        var other = c.Add(0, 29.66);
        Field(c.Tx, "_active", false);
        Field(other, "_active", true);
        Drain(c);

        Assert.Equal(new[] { "slice set 1 tx_offset_freq=0.100000" }, Sent(c, "tx_offset_freq"));
    }

    /// <summary>
    /// Decision 4: leaving FM leaves the offset alone. Nothing on the mode
    /// path touches it, so the repeater setup is intact on return to FM.
    /// </summary>
    [Fact]
    public void Leaving_FM_sends_nothing_about_the_offset()
    {
        using var c = Selected(29.62);
        c.F.Rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus);
        Drain(c);
        Assert.Single(Sent(c, "tx_offset_freq"));   // positive control: the offset was set

        c.F.Rig.Mode = "USB";
        Drain(c);
        Assert.Contains(c.F.Vendor.Transport.Commands, x => x.Contains("mode=USB"));   // the mode change went out
        Assert.Single(Sent(c, "tx_offset_freq"));
        Assert.Single(Sent(c, "repeater_offset_dir"));
    }

    // ---- the slice copy ----

    /// <summary>
    /// Found on the way (research, 2026-11-24): the copy carried the direction
    /// and the size but not the transmit offset, so a copy read "plus" and
    /// transmitted simplex.
    /// </summary>
    [Fact]
    public void A_slice_copy_carries_the_transmit_offset()
    {
        using var c = new RadioCase();
        var target = c.Add(0, 7.15);
        c.F.Vendor.Status("slice 1 mode=FM RF_frequency=29.620000 fm_repeater_offset_freq=0.100000 repeater_offset_dir=UP tx_offset_freq=0.100000");
        c.F.Vendor.Transport.Written.Clear();

        c.F.Rig.CopyVFO(1, 0);   // slice 1 (the selected one) onto slice 0
        // Item by item, past the copy's last step: it tells the filter
        // adapter, which this fixture has none of (as TuningSliceBindingTests).
        while (c.F.Rig.q.Count > 0)
        {
            try { c.F.Rig.RunQueuedItem(c.F.Rig.q.Dequeue()); }
            catch (NullReferenceException) { }
        }

        Assert.Contains("slice set 0 tx_offset_freq=0.100000", c.F.Vendor.Transport.Commands);
        Assert.Contains("slice set 0 repeater_offset_dir=up", c.F.Vendor.Transport.Commands);   // control: as before
        Assert.Equal(0.1, target.TXOffsetFreq, 9);
    }

    // ---- repair 1, B1: a typed size, then a direction key ----

    /// <summary>The last transmit offset and size sent to slice 1, as the radio would hold them.</summary>
    private static (string? Tx, string? Size) Final(RadioCase c) =>
        (Sent(c, "tx_offset_freq").LastOrDefault(), Sent(c, "fm_repeater_offset_freq").LastOrDefault());

    /// <summary>
    /// Opus's three probes. The typed size goes with the direction in one
    /// call and is planned from; before repair 1 the size was queued first
    /// and the direction then planned from the slice's OLD size.
    /// </summary>
    [Theory]
    [InlineData(52.525, "", 500, FlexBase.OffsetDirections.minus, "-0.500000", "0.500000")]        // 6 m: no default; the typed size is the size
    [InlineData(146.94, "fm_repeater_offset_freq=0.600000", 1000, FlexBase.OffsetDirections.plus, "1.000000", "1.000000")]
    [InlineData(29.62, "", 600, FlexBase.OffsetDirections.plus, "0.600000", "0.600000")]           // 10 m: not the band's 100
    public void A_typed_size_then_a_direction_key_sets_the_typed_size(
        double mhz, string status, int typedKHz, FlexBase.OffsetDirections asked, string tx, string size)
    {
        using var c = Selected(mhz, status: status);
        var outcome = c.F.Rig.SetRepeaterOffset(asked, typedKHz);
        Drain(c);

        Assert.Equal(new RepeaterOffsetOutcome(asked, typedKHz, false, false), outcome);
        Assert.Equal(("slice set 1 tx_offset_freq=" + tx, "slice set 1 fm_repeater_offset_freq=" + size), Final(c));
    }

    /// <summary>The class: the size set alone (Enter) and then a direction,
    /// the queue NOT run between them, as on the UI thread. The direction is
    /// planned from the size still in the queue.</summary>
    [Fact]
    public void A_direction_right_after_a_size_plans_from_the_size_still_in_the_queue()
    {
        using var c = Selected(146.94, status: "fm_repeater_offset_freq=0.600000");
        c.F.Rig.SetRepeaterOffsetSize(1000);
        var outcome = c.F.Rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus);   // the queue has not run
        Drain(c);

        Assert.Equal(1000, outcome!.Value.SizeKHz);
        Assert.Equal(("slice set 1 tx_offset_freq=1.000000", "slice set 1 fm_repeater_offset_freq=1.000000"), Final(c));
    }

    [Fact]
    public void Control_with_the_queue_run_between_the_same_comes_out()
    {
        using var c = Selected(146.94, status: "fm_repeater_offset_freq=0.600000");
        c.F.Rig.SetRepeaterOffsetSize(1000);
        Drain(c);
        c.F.Rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus);
        Drain(c);
        Assert.Equal(("slice set 1 tx_offset_freq=1.000000", "slice set 1 fm_repeater_offset_freq=1.000000"), Final(c));
    }

    /// <summary>The other order: a direction and then a size, the queue not
    /// run between; the size is signed by the direction still in the queue.</summary>
    [Fact]
    public void A_size_right_after_a_direction_takes_the_direction_still_in_the_queue()
    {
        using var c = Selected(146.94, status: "fm_repeater_offset_freq=0.600000");
        c.F.Rig.SetRepeaterOffset(FlexBase.OffsetDirections.minus);
        var outcome = c.F.Rig.SetRepeaterOffsetSize(700);
        Drain(c);

        Assert.Equal(FlexBase.OffsetDirections.minus, outcome!.Value.Direction);
        Assert.Equal("slice set 1 tx_offset_freq=-0.700000", Final(c).Tx);
    }

    /// <summary>Space pressed twice before the queue runs cycles off, plus,
    /// minus: the second press reads the direction the first one queued.</summary>
    [Fact]
    public void Two_quick_cycles_read_the_direction_still_in_the_queue()
    {
        using var c = Selected(146.94, status: "fm_repeater_offset_freq=0.600000");
        c.F.Rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus);
        Assert.Equal(FlexBase.OffsetDirections.plus, c.F.Rig.OffsetDirection);   // before the queue runs
        Assert.Equal(600, c.F.Rig.OffsetFrequency);
        Drain(c);
        Assert.Equal(FlexBase.OffsetDirections.plus, c.F.Rig.OffsetDirection);
    }

    /// <summary>N6: the old size wrapper goes through the size path, so it
    /// sets the transmit offset with the size.</summary>
    [Fact]
    public void The_offset_frequency_property_sets_the_transmit_offset_with_the_size()
    {
        using var c = Selected(146.94, status: "repeater_offset_dir=UP fm_repeater_offset_freq=0.600000");
        c.F.Rig.OffsetFrequency = 1000;
        Drain(c);
        Assert.Equal(("slice set 1 tx_offset_freq=1.000000", "slice set 1 fm_repeater_offset_freq=1.000000"), Final(c));
    }

    /// <summary>The Offset field's handler passes the typed size with the
    /// direction in one call, and never sets the size first.</summary>
    [Fact]
    public void Home_passes_a_typed_size_with_the_direction_in_one_call()
    {
        string handlers = System.IO.File.ReadAllText(System.IO.Path.Combine(IntegrationPassTree.Root, "JJFlexWpf", "FreqOutHandlers.cs"));
        // Repair 7: the field's keys are in OffsetEntryKey, which AdjustOffset calls.
        string adjust = SourceMember.CSharp(handlers, "internal bool OffsetEntryKey(");
        Assert.Contains("rig.SetRepeaterOffset(asked, typed)", adjust);
        Assert.DoesNotContain("CommitOffsetSize(", adjust.Substring(adjust.IndexOf("ch == '+'", System.StringComparison.Ordinal)));
    }

    /// <summary>N5: Escape with a size typed on the Offset field reaches the
    /// field, which drops the size, instead of closing an open field group
    /// and leaving the digits for a later plus to set.</summary>
    [Fact]
    public void Escape_with_a_size_typed_is_not_taken_by_an_open_field_group()
    {
        string main = System.IO.File.ReadAllText(System.IO.Path.Combine(IntegrationPassTree.Root, "JJFlexWpf", "MainWindow.xaml.cs"));
        int close = main.IndexOf("FieldsPanel.TryCloseExpandedGroups())", StringComparison.Ordinal);
        Assert.True(close > 0);
        string condition = main[main.LastIndexOf("if (rawKey == Key.Escape", close, StringComparison.Ordinal)..close];
        // One question since #1429: a number pending on the focused
        // slice-row field, the Offset field's size or a Frequency entry.
        Assert.Contains("_freqOutHandlers?.SliceRowEntryPending == true", condition);
        string handlers = System.IO.File.ReadAllText(System.IO.Path.Combine(IntegrationPassTree.Root, "JJFlexWpf", "FreqOutHandlers.cs"));
        Assert.Contains("internal bool SliceRowEntryPending => OffsetSizeBeingTyped || FrequencyEntryPending;", handlers);
    }
}
