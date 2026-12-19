using System;
using System.IO;
using HamBands;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// #1173: the TX band lockout judges the transmit slice, with that slice's own
/// filter signed per mode, not the receive frequency and the selected slice's
/// filter. On a split the two differ, so the lockout used to let a transmit
/// slice outside the licence key, and refuse one inside it.
/// </summary>
/// <remarks>
/// Tests <see cref="TransmitBandLockout"/>, through
/// <see cref="TransmitBandLockout.JudgeReason"/>, the judgement
/// <see cref="TransmitRules"/> makes for every transmit door, and the FlexBase reading of
/// the transmit slice on the vendor radio fixture. Not refusals only: a split
/// whose transmit slice is in privileges now keys where it used to refuse, so
/// both directions are pinned.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class TransmitBandLockoutTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(TransmitBandLockoutTests));
    public void Dispose() => _scope.Dispose();

    // 40 m for a General: CW and data 7.025 to 7.125 MHz, phone 7.175 to 7.300 MHz.
    private const ulong InPhone = 7_200_000;    // an LSB signal here is in a General's phone segment
    private const ulong OutOfPhone = 7_150_000; // and here it is in the gap a General may not use

    // The transmit filter as well as the slice's: the lockout judges a sideband
    // signal by the radio's transmit filter (TransmitBandLockout.JudgedEdges),
    // here the same 2.7 kHz the slice's filter describes.
    private static TransmitSliceReading Lsb(ulong hz) =>
        new(hz, "LSB", -2800, -100) { TxFilterLow = 100, TxFilterHigh = 2800 };

    // ---- the mode table ----

    [Theory]
    [InlineData("LSB", -2800, -100, 7_197_200, 7_199_900)]   // FlexLib's signed edges: as before
    [InlineData("LSB", 100, 2800, 7_197_200, 7_199_900)]     // written without the sign: still below
    [InlineData("DIGL", -3000, 0, 7_197_000, 7_200_000)]
    [InlineData("DIGL", 0, 3000, 7_197_000, 7_200_000)]
    [InlineData("USB", 100, 2800, 7_200_100, 7_202_800)]
    [InlineData("USB", -2800, -100, 7_200_100, 7_202_800)]   // written below zero: still above
    [InlineData("DIGU", 0, 3000, 7_200_000, 7_203_000)]
    [InlineData("CW", -300, 300, 7_199_700, 7_200_300)]
    [InlineData("AM", -5000, 5000, 7_195_000, 7_205_000)]
    [InlineData("FM", -8000, 8000, 7_192_000, 7_208_000)]
    [InlineData("RTTY", -285, 115, 7_199_715, 7_200_115)]    // the rest: carrier plus each edge, as before
    [InlineData("lsb", -2800, -100, 7_197_200, 7_199_900)]   // the mode's case does not matter
    public void Each_mode_puts_the_signal_on_its_own_side(string mode, int low, int high, long expectLow, long expectHigh) =>
        Assert.Equal((expectLow, expectHigh), TransmitBandLockout.SignalExtent(7_200_000, mode, low, high));

    [Fact]
    public void No_mode_is_the_arithmetic_the_lockout_always_used() =>
        Assert.Equal((7_197_200L, 7_199_900L), TransmitBandLockout.SignalExtent(7_200_000, null, -2800, -100));

    [Fact]
    public void The_extent_is_clamped_at_zero() =>
        Assert.Equal((0L, 0L), TransmitBandLockout.SignalExtent(0, "LSB", -2800, -100));

    [Fact]
    public void A_lower_sideband_just_above_a_segment_edge_is_refused_whichever_way_its_edges_are_written()
    {
        // 7.176 LSB puts the signal at 7.1732 to 7.1759 MHz: under a General's
        // 7.175 phone edge. Judged on the wrong side it would read 7.1761 to
        // 7.1788 and be allowed: the reason the radio's unsigned transmit
        // filter must never be used here.
        Assert.False(TransmitBandLockout.Allows(7_176_000, "LSB", -2800, -100, Bands.Licenses.general));
        Assert.False(TransmitBandLockout.Allows(7_176_000, "LSB", 100, 2800, Bands.Licenses.general));
        Assert.True(TransmitBandLockout.Allows(7_176_000, "USB", 100, 2800, Bands.Licenses.general),
            "positive control: the mirror image of that signal is allowed");
    }

    // ---- which slice is judged ----

    [Fact]
    public void A_split_whose_transmit_slice_is_outside_the_licence_is_refused()
    {
        // Receive in the phone segment, transmit in the gap: this used to key.
        var reason = TransmitBandLockout.JudgeReason(Lsb(OutOfPhone), InPhone, -2800, -100, Bands.Licenses.general, out bool judgedSelected, out _);
        Assert.Equal(LockoutReason.Frequency, reason);
        Assert.False(judgedSelected);
        Assert.True(TransmitBandLockout.Allows(InPhone, null, -2800, -100, Bands.Licenses.general),
            "positive control: the receive slice alone is allowed, which is what used to be judged");
    }

    [Fact]
    public void A_split_whose_transmit_slice_is_inside_the_licence_keys()
    {
        // Receive in the gap, transmit in the phone segment: this used to refuse.
        var reason = TransmitBandLockout.JudgeReason(Lsb(InPhone), OutOfPhone, -2800, -100, Bands.Licenses.general, out bool judgedSelected, out _);
        Assert.Equal(LockoutReason.None, reason);
        Assert.False(judgedSelected);
        Assert.False(TransmitBandLockout.Allows(OutOfPhone, null, -2800, -100, Bands.Licenses.general),
            "positive control: the receive slice alone is refused, which is what used to be judged");
    }

    [Fact]
    public void The_transmit_slice_s_own_filter_is_judged_not_the_selected_slice_s()
    {
        // Transmit 7.176 LSB with its own 2.7 kHz filter reaches under the
        // edge; the selected slice's narrow filter would not.
        var transmit = new TransmitSliceReading(7_176_000, "LSB", -2800, -100) { TxFilterLow = 100, TxFilterHigh = 2800 };
        Assert.Equal(LockoutReason.Frequency,
            TransmitBandLockout.JudgeReason(transmit, 7_176_000, -900, -100, Bands.Licenses.general, out _, out _));
    }

    [Fact]
    public void With_no_transmit_slice_of_ours_the_selected_slice_is_judged_as_before()
    {
        Assert.Equal(LockoutReason.None,
            TransmitBandLockout.JudgeReason(null, InPhone, -2800, -100, Bands.Licenses.general, out bool judgedSelected, out _));
        Assert.True(judgedSelected);
        Assert.Equal(LockoutReason.Frequency,
            TransmitBandLockout.JudgeReason(null, OutOfPhone, -2800, -100, Bands.Licenses.general, out _, out _));
    }

    [Fact]
    public void A_transmit_frequency_of_zero_is_never_a_refusal_it_judges_the_selected_slice()
    {
        var zero = new TransmitSliceReading(0, "LSB", -2800, -100);
        Assert.Equal(LockoutReason.None,
            TransmitBandLockout.JudgeReason(zero, InPhone, -2800, -100, Bands.Licenses.general, out bool judgedSelected, out _));
        Assert.True(judgedSelected);
    }

    // ---- the reading, on the fake radio ----

    [Fact]
    public void The_reading_is_the_designated_transmit_slice_s_frequency_mode_and_own_filter()
    {
        using var c = new RadioCase();
        c.Add(0, 7.15);
        c.F.Vendor.Status("slice 1 tx=0");
        c.F.Vendor.Status("slice 0 mode=LSB filter_lo=-2700 filter_hi=-150 tx=1");
        c.F.Vendor.Status("slice 1 mode=USB filter_lo=100 filter_hi=2800");

        var reading = c.F.Rig.TransmitSliceSignal();

        Assert.NotNull(reading);
        Assert.Equal(7_150_000UL, reading!.Value.Hz);
        Assert.Equal("LSB", reading.Value.Mode);
        Assert.Equal(-2700, reading.Value.FilterLow);
        Assert.Equal(-150, reading.Value.FilterHigh);
    }

    [Fact]
    public void With_no_slice_of_ours_designated_for_transmit_there_is_no_reading()
    {
        using var c = new RadioCase();
        Assert.NotNull(c.F.Rig.TransmitSliceSignal());   // positive control: the fixture's slice transmits
        c.F.Vendor.Status("slice 1 tx=0");
        Assert.Null(c.F.Rig.TransmitSliceSignal());
    }

    // ---- #1194: XIT moves the transmitted frequency ----

    /// <summary>
    /// The fixture's transmit slice moved to slice 0 at <paramref name="mhz"/>
    /// in <paramref name="mode"/>, with XIT as given; returns the lockout's
    /// verdict for a General on that slice's reading.
    /// </summary>
    private static (bool Allowed, ulong Hz) JudgeWithXit(double mhz, string mode, int low, int high, bool xitOn, int xitHz)
    {
        using var c = new RadioCase();
        c.Add(0, mhz);
        c.F.Vendor.Status("slice 1 tx=0");
        c.F.Vendor.Status("slice 0 mode=" + mode + " filter_lo=" + low + " filter_hi=" + high
            + " tx=1 xit_on=" + (xitOn ? "1" : "0") + " xit_freq=" + xitHz);
        var reading = c.F.Rig.TransmitSliceSignal();
        Assert.NotNull(reading);
        bool allowed = TransmitBandLockout.JudgeReason(reading, 0, 0, 0, Bands.Licenses.general, out bool judgedSelected, out _)
            == LockoutReason.None;
        Assert.False(judgedSelected);
        return (allowed, reading!.Value.Hz);
    }

    [Fact]
    public void A_negative_XIT_that_carries_the_signal_under_a_licence_edge_is_refused()
    {
        // 7.178 LSB is 7.1752 to 7.1779 MHz, inside a General's phone; XIT
        // -2,000 Hz transmits at 7.176, whose signal reaches under 7.175.
        var on = JudgeWithXit(7.178, "LSB", -2800, -100, xitOn: true, xitHz: -2000);
        Assert.Equal(7_176_000UL, on.Hz);
        Assert.False(on.Allowed);
    }

    [Fact]
    public void The_same_offset_with_XIT_off_is_allowed()
    {
        var off = JudgeWithXit(7.178, "LSB", -2800, -100, xitOn: false, xitHz: -2000);
        Assert.Equal(7_178_000UL, off.Hz);
        Assert.True(off.Allowed);
    }

    [Fact]
    public void A_positive_XIT_that_carries_the_signal_over_a_licence_edge_is_refused()
    {
        // 7.297 USB is 7.2971 to 7.2998 MHz, inside; XIT +2,000 Hz puts its top over 7.300.
        Assert.True(JudgeWithXit(7.297, "USB", 100, 2800, xitOn: false, xitHz: 2000).Allowed);
        var on = JudgeWithXit(7.297, "USB", 100, 2800, xitOn: true, xitHz: 2000);
        Assert.Equal(7_299_000UL, on.Hz);
        Assert.False(on.Allowed);
    }

    [Fact]
    public void An_XIT_that_carries_the_signal_back_inside_the_licence_keys()
    {
        // 7.174 LSB is outside a General's phone; XIT +4,000 Hz transmits at 7.178, inside.
        Assert.False(JudgeWithXit(7.174, "LSB", -2800, -100, xitOn: false, xitHz: 4000).Allowed);
        Assert.True(JudgeWithXit(7.174, "LSB", -2800, -100, xitOn: true, xitHz: 4000).Allowed);
    }

    [Fact]
    public void The_XIT_offset_is_the_slice_s_XIT_frequency_only_when_XIT_is_on()
    {
        Assert.Equal(-2000L, FlexBase.XitOffsetHz(true, -2000));
        Assert.Equal(99_999L, FlexBase.XitOffsetHz(true, 99_999));
        Assert.Equal(0L, FlexBase.XitOffsetHz(false, -2000));
    }

    // ---- #1207: the slice's transmit offset moves the transmitted frequency, in FM ----

    /// <summary>
    /// The fixture's transmit slice moved to slice 0 at <paramref name="mhz"/>
    /// in <paramref name="mode"/>, with the slice's status as given (a
    /// <c>tx_offset_freq</c> and anything else); returns the lockout's verdict
    /// for a General on that slice's reading, and the frequency it judged.
    /// </summary>
    private static (bool Allowed, ulong Hz, ulong? AlsoHz) JudgeWithStatus(double mhz, string mode, int low, int high, string status)
    {
        var (reason, hz, alsoHz) = ReasonWithStatus(mhz, mode, low, high, status);
        return (reason == LockoutReason.None, hz, alsoHz);
    }

    /// <summary><see cref="JudgeWithStatus"/>, with the reason the lockout gives.</summary>
    private static (LockoutReason Reason, ulong Hz, ulong? AlsoHz) ReasonWithStatus(double mhz, string mode, int low, int high, string status)
    {
        using var c = new RadioCase();
        c.Add(0, mhz);
        c.F.Vendor.Status("slice 1 tx=0");
        c.F.Vendor.Status("slice 0 mode=" + mode + " filter_lo=" + low + " filter_hi=" + high + " tx=1 " + status);
        var reading = c.F.Rig.TransmitSliceSignal();
        Assert.NotNull(reading);
        var reason = TransmitBandLockout.JudgeReason(reading, 0, 0, 0, Bands.Licenses.general, out bool judgedSelected, out _);
        Assert.False(judgedSelected);
        return (reason, reading!.Value.Hz, reading.Value.AlsoJudgeHz);
    }

    private static (bool Allowed, ulong Hz, ulong? AlsoHz) JudgeFmWithOffset(double mhz, string txOffsetMhz) =>
        JudgeWithStatus(mhz, "FM", -8000, 8000, "tx_offset_freq=" + txOffsetMhz);

    [Fact]
    public void A_simplex_FM_slice_is_judged_at_its_own_frequency()
    {
        var simplex = JudgeFmWithOffset(29.6, "0.000000");
        Assert.Equal(29_600_000UL, simplex.Hz);
        Assert.True(simplex.Allowed);
    }

    [Fact]
    public void A_plus_transmit_offset_is_judged_above_the_slice()
    {
        var plus = JudgeFmWithOffset(29.52, "0.100000");
        Assert.Equal(29_620_000UL, plus.Hz);
        Assert.True(plus.Allowed);
    }

    [Fact]
    public void A_minus_transmit_offset_is_judged_below_the_slice()
    {
        var minus = JudgeFmWithOffset(29.62, "-0.100000");
        Assert.Equal(29_520_000UL, minus.Hz);
        Assert.True(minus.Allowed);
    }

    [Fact]
    public void A_plus_offset_that_carries_the_transmitter_over_the_band_edge_is_refused()
    {
        // 29.680 FM is 29.672 to 29.688 MHz, inside 10 m; +100 kHz transmits
        // at 29.780, above the band's 29.700 edge.
        Assert.True(JudgeFmWithOffset(29.68, "0.000000").Allowed, "positive control: simplex there is allowed");
        var over = JudgeFmWithOffset(29.68, "0.100000");
        Assert.Equal(29_780_000UL, over.Hz);
        Assert.False(over.Allowed);
    }

    [Fact]
    public void A_minus_offset_that_carries_the_transmitter_under_the_band_edge_is_refused()
    {
        // 28.050 FM is inside 10 m, in the segment where a General may not use
        // FM, so simplex there is refused for its MODE; -100 kHz transmits at
        // 27.950, under the band's 28.000 edge, and is refused for its
        // FREQUENCY. (Until the yes-or-no judge was retired this test judged
        // frequency alone and read simplex as allowed.)
        Assert.Equal(LockoutReason.Mode, ReasonWithStatus(28.05, "FM", -8000, 8000, "tx_offset_freq=0.000000").Reason);
        var under = ReasonWithStatus(28.05, "FM", -8000, 8000, "tx_offset_freq=-0.100000");
        Assert.Equal(27_950_000UL, under.Hz);
        Assert.Equal(LockoutReason.Frequency, under.Reason);
    }

    [Fact]
    public void An_offset_that_carries_the_transmitter_back_inside_the_band_keys()
    {
        // 29.750 is above 10 m and refused simplex; -100 kHz transmits at 29.650, inside.
        Assert.False(JudgeFmWithOffset(29.75, "0.000000").Allowed);
        var inside = JudgeFmWithOffset(29.75, "-0.100000");
        Assert.Equal(29_650_000UL, inside.Hz);
        Assert.True(inside.Allowed);
    }

    [Fact]
    public void FM_adds_XIT_and_the_offset_each_with_its_sign()
    {
        // Measured on an 8600 at rest: 29.640 FM, +0.05 MHz and XIT +1,000 Hz
        // transmitted on 29.691; with XIT -1,000, on 29.689.
        Assert.Equal(29_691_000UL, JudgeWithStatus(29.64, "FM", -8000, 8000, "xit_on=1 xit_freq=1000 tx_offset_freq=0.050000").Hz);
        Assert.Equal(29_689_000UL, JudgeWithStatus(29.64, "FM", -8000, 8000, "xit_on=1 xit_freq=-1000 tx_offset_freq=0.050000").Hz);
    }

    [Fact]
    public void The_repeater_offset_and_its_direction_move_nothing_on_their_own()
    {
        // Measured on an 8600: only tx_offset_freq moves the transmit frequency.
        var stored = JudgeWithStatus(29.68, "FM", -8000, 8000,
            "fm_repeater_offset_freq=0.100000 repeater_offset_dir=UP tx_offset_freq=0.000000");
        Assert.Equal(29_680_000UL, stored.Hz);
        Assert.True(stored.Allowed);
    }

    [Fact]
    public void An_FM_offset_that_carries_the_transmitter_below_zero_is_refused_not_judged_on_the_selected_slice()
    {
        // -40 MHz on a 29.600 FM slice: no frequency the radio could key lawfully.
        // Judged at 1 Hz, outside every band; never a null reading, which
        // would hand the judgement to the selected slice.
        var below = JudgeFmWithOffset(29.6, "-40.000000");
        Assert.Equal(1UL, below.Hz);
        Assert.Null(below.AlsoHz);
        Assert.False(below.Allowed);
    }

    // USB: measured, the radio keeps the offset but transmits on the dial.

    [Fact]
    public void In_USB_the_stored_offset_is_not_judged_the_dial_is()
    {
        // 14.230 USB is inside a General's phone. A -10 kHz offset would put it
        // at 14.220, under the 14.225 edge, but in USB the radio transmits on
        // the dial, so the slice keys.
        var usb = JudgeWithStatus(14.23, "USB", 100, 2800, "tx_offset_freq=-0.010000");
        Assert.Equal(14_230_000UL, usb.Hz);
        Assert.Null(usb.AlsoHz);
        Assert.True(usb.Allowed);
    }

    [Fact]
    public void In_USB_an_offset_over_the_band_edge_is_not_refused()
    {
        // 29.680 USB is inside 10 m; +100 kHz would be above it, and is idle in USB.
        var usb = JudgeWithStatus(29.68, "USB", 100, 2800, "tx_offset_freq=0.100000");
        Assert.Equal(29_680_000UL, usb.Hz);
        Assert.True(usb.Allowed);
    }

    [Fact]
    public void In_USB_XIT_still_moves_the_judged_frequency_and_the_offset_does_not()
    {
        var usb = JudgeWithStatus(14.25, "USB", 100, 2800, "xit_on=1 xit_freq=1000 tx_offset_freq=0.050000");
        Assert.Equal(14_251_000UL, usb.Hz);
    }

    [Fact]
    public void In_LSB_the_stored_offset_is_not_judged_presumed_from_USB()
    {
        // Not measured: LSB is presumed to follow USB's firmware path.
        var lsb = JudgeWithStatus(7.178, "LSB", -2800, -100, "tx_offset_freq=-0.010000");
        Assert.Equal(7_178_000UL, lsb.Hz);
        Assert.Null(lsb.AlsoHz);
        Assert.True(lsb.Allowed);
    }

    // NFM, DFM and DSTR: nobody has read them, so both frequencies are judged.

    [Theory]
    [InlineData("NFM")]
    [InlineData("DFM")]
    [InlineData("DSTR")]
    public void In_an_unmeasured_FM_like_mode_an_offset_over_the_edge_is_refused(string mode)
    {
        // 29.680 is inside 10 m; +100 kHz is 29.780, above it. Refused on the offset frequency.
        var r = JudgeWithStatus(29.68, mode, -8000, 8000, "tx_offset_freq=0.100000");
        Assert.Equal(29_780_000UL, r.Hz);
        Assert.Equal(29_680_000UL, r.AlsoHz);
        Assert.False(r.Allowed);
    }

    [Theory]
    [InlineData("NFM")]
    [InlineData("DFM")]
    [InlineData("DSTR")]
    public void In_an_unmeasured_FM_like_mode_an_offset_back_inside_still_refuses_while_the_dial_is_outside(string mode)
    {
        // 29.750 is above 10 m; -100 kHz is 29.650, inside. In FM this keys
        // (the radio applies the offset); here the radio may transmit on the
        // dial, so it is refused.
        Assert.True(JudgeFmWithOffset(29.75, "-0.100000").Allowed, "positive control: in FM it keys");
        var r = JudgeWithStatus(29.75, mode, -8000, 8000, "tx_offset_freq=-0.100000");
        Assert.Equal(29_650_000UL, r.Hz);
        Assert.Equal(29_750_000UL, r.AlsoHz);
        Assert.False(r.Allowed);
    }

    [Theory]
    [InlineData("NFM")]
    [InlineData("DFM")]
    [InlineData("DSTR")]
    public void In_an_unmeasured_FM_like_mode_an_offset_with_both_ends_inside_keys(string mode)
    {
        var r = JudgeWithStatus(29.52, mode, -8000, 8000, "tx_offset_freq=0.100000");
        Assert.Equal(29_620_000UL, r.Hz);
        Assert.Equal(29_520_000UL, r.AlsoHz);
        Assert.True(r.Allowed);
    }

    [Fact]
    public void In_an_unmeasured_FM_like_mode_with_no_offset_there_is_one_frequency()
    {
        var r = JudgeWithStatus(29.6, "NFM", -8000, 8000, "tx_offset_freq=0.000000");
        Assert.Equal(29_600_000UL, r.Hz);
        Assert.Null(r.AlsoHz);
        Assert.True(r.Allowed);
    }

    [Theory]
    [InlineData("FM", "Applied")]
    [InlineData("fm", "Applied")]
    [InlineData("NFM", "NotMeasured")]
    [InlineData("DFM", "NotMeasured")]
    [InlineData("DSTR", "NotMeasured")]
    [InlineData("", "NotMeasured")]
    [InlineData(null, "NotMeasured")]
    [InlineData("USB", "Ignored")]
    [InlineData("LSB", "Ignored")]
    [InlineData("CW", "Ignored")]
    [InlineData("AM", "Ignored")]
    [InlineData("SAM", "Ignored")]
    [InlineData("DIGU", "Ignored")]
    [InlineData("DIGL", "Ignored")]
    [InlineData("RTTY", "Ignored")]
    [InlineData("FDV", "Ignored")]
    public void Each_mode_has_its_offset_rule(string? mode, string rule) =>
        Assert.Equal(rule, FlexBase.TxOffsetRuleFor(mode).ToString());

    [Fact]
    public void The_judgement_refuses_when_the_second_frequency_is_outside_and_keys_when_both_are_inside()
    {
        var inside = new TransmitSliceReading(29_650_000, "NFM", -8000, 8000);
        Assert.True(TransmitBandLockout.JudgeReason(inside, 0, 0, 0, Bands.Licenses.general, out _, out _) == LockoutReason.None,
            "positive control: one frequency, inside");
        Assert.Equal(LockoutReason.Frequency,
            TransmitBandLockout.JudgeReason(inside with { AlsoJudgeHz = 29_750_000 }, 0, 0, 0, Bands.Licenses.general, out _, out _));
        Assert.Equal(LockoutReason.None,
            TransmitBandLockout.JudgeReason(inside with { AlsoJudgeHz = 29_550_000 }, 0, 0, 0, Bands.Licenses.general, out _, out _));
    }

    [Theory]
    [InlineData(0.05, 50_000L)]
    [InlineData(-0.05, -50_000L)]
    [InlineData(0.6, 600_000L)]
    [InlineData(-0.6, -600_000L)]
    [InlineData(5.0, 5_000_000L)]
    [InlineData(0.000001, 1L)]
    [InlineData(0.0, 0L)]
    public void The_transmit_offset_is_the_slice_s_signed_megahertz_in_hertz(double mhz, long hz) =>
        Assert.Equal(hz, FlexBase.TxOffsetHz(mhz));

    [Fact]
    public void A_transmit_offset_that_is_not_a_number_or_absurdly_large_cannot_wrap()
    {
        Assert.Equal(0L, FlexBase.TxOffsetHz(double.NaN));
        Assert.Equal(0L, FlexBase.TxOffsetHz(double.PositiveInfinity));
        Assert.Equal(1_000_000_000_000L, FlexBase.TxOffsetHz(1e12));
        Assert.Equal(-1_000_000_000_000L, FlexBase.TxOffsetHz(-1e12));
    }

    // ---- the wiring ----

    [Fact]
    public void CanTransmitHere_judges_the_transmit_slice_through_the_one_judgement()
    {
        string src = File.ReadAllText(Path.Combine(FieldKeyMapScan.RepoRoot(), "JJFlexWpf", "FreqOutHandlers.cs")).Replace("\r\n", "\n");
        int start = src.IndexOf("public bool CanTransmitHere()", StringComparison.Ordinal);
        Assert.True(start > 0);
        // The method that followed it, GetTxLockoutMessage, had no caller and
        // was removed (#1307); the body now ends at the next member.
        int end = src.IndexOf("private bool _lockoutJudgedSelected;", start, StringComparison.Ordinal);
        string body = src.Substring(start, end - start);
        // #1310 (batch 31): CanTransmitHere is now the yes or no of
        // JudgeTransmitHere, which follows it and calls the reason-returning
        // JudgeReason (mode as well as frequency); still one judgement.
        Assert.Contains("public bool CanTransmitHere() => JudgeTransmitHere().IsAllowed;", body, StringComparison.Ordinal);
        Assert.Contains("rig.TransmitSliceSignal()", body, StringComparison.Ordinal);
        // #1161: the lockout and the 60 m rules are judged together by TransmitRules.Judge.
        Assert.Contains("TransmitRules.Judge(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Bands.Query", body, StringComparison.Ordinal);   // no second copy of the arithmetic
        Assert.DoesNotContain("TXFilterLow", body, StringComparison.Ordinal);   // never the radio's unsigned transmit filter
    }
}
