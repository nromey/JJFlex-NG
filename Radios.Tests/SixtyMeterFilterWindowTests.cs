#nullable enable
using Xunit;

namespace Radios.Tests;

/// <summary>
/// Where a signal sits for the 60 m power caps
/// (<see cref="SixtyMeterChannels.PlaceOf"/>), and the lawful transmit filter
/// window for each place and mode (<see cref="SixtyMeterChannels.TransmitFilterWindowFor"/>).
/// </summary>
/// <remarks>
/// Figures retyped from 97.303(h)(3): channel 1's centre 5332.0 kHz, its phone
/// dial 5330.5; the segment 5351.5 to 5366.5 kHz; 2.8 kHz. Pure and windowless.
/// </remarks>
public sealed class SixtyMeterFilterWindowTests
{
    // ---- places ----

    [Theory]
    [InlineData(5_330_500UL, "USB", SixtyMeterPlace.Channel)]
    [InlineData(5_332_000UL, "CW", SixtyMeterPlace.Channel)]
    [InlineData(5_357_000UL, "LSB", SixtyMeterPlace.Segment)]
    [InlineData(5_357_000UL, "RTTY", SixtyMeterPlace.Segment)]
    [InlineData(5_340_000UL, "USB", SixtyMeterPlace.Outside)]
    [InlineData(14_200_000UL, "USB", SixtyMeterPlace.OffBand)]
    [InlineData(0UL, "USB", SixtyMeterPlace.OffBand)]
    public void Each_place_is_named_at_its_dial(ulong hz, string mode, SixtyMeterPlace expected) =>
        Assert.Equal(expected, SixtyMeterChannels.PlaceOf("US", hz, mode, 100, 2900));

    [Fact]
    public void A_country_with_no_allocation_is_off_the_band() =>
        Assert.Equal(SixtyMeterPlace.OffBand, SixtyMeterChannels.PlaceOf("XX", 5_357_000, "USB", 100, 2900));

    // ---- the channel window ----

    [Theory]
    [InlineData("USB")]
    [InlineData("DIGU")]
    public void On_a_channel_dial_the_window_is_100_to_2900(string mode)
    {
        var w = SixtyMeterChannels.TransmitFilterWindowFor("US", 5_330_500, mode);
        Assert.Equal(new TransmitFilterWindow(100, 2_900, 2_800), w);
    }

    [Theory]
    [InlineData("CW")]
    [InlineData("LSB")]
    [InlineData("DIGL")]
    [InlineData("AM")]
    [InlineData("FM")]
    [InlineData("RTTY")]
    public void On_a_channel_every_other_mode_has_no_window(string mode) =>
        Assert.Null(SixtyMeterChannels.TransmitFilterWindowFor("US", 5_330_500, mode));

    // ---- the segment window ----

    [Theory]
    [InlineData("USB")]
    [InlineData("DIGU")]
    public void In_the_segment_an_upper_sideband_mode_is_2800_wide_and_inside_the_edges(string mode)
    {
        var w = SixtyMeterChannels.TransmitFilterWindowFor("US", 5_357_000, mode)!.Value;
        Assert.Equal(0, w.LowMin);                     // 5351.5 is below the carrier
        Assert.Equal(5_366_500 - 5_357_000, w.HighMax); // 9,500 Hz to the top edge
        Assert.Equal(2_800, w.MaxWidth);
    }

    [Theory]
    [InlineData("LSB")]
    [InlineData("DIGL")]
    public void In_the_segment_a_lower_sideband_mode_is_mirrored(string mode)
    {
        var w = SixtyMeterChannels.TransmitFilterWindowFor("US", 5_353_000, mode)!.Value;
        Assert.Equal(0, w.LowMin);
        Assert.Equal(5_353_000 - 5_351_500, w.HighMax);  // 1,500 Hz down to the bottom edge
        Assert.Equal(2_800, w.MaxWidth);
    }

    [Theory]
    [InlineData("CW")]
    [InlineData("RTTY")]
    [InlineData("AM")]
    [InlineData("FM")]
    [InlineData("FDV")]
    public void In_the_segment_the_non_sideband_modes_have_no_window(string mode) =>
        Assert.Null(SixtyMeterChannels.TransmitFilterWindowFor("US", 5_357_000, mode));

    /// <summary>Ruled by Noel 2026-12-16: on a channel the hold narrows only at the
    /// dial. 5.3320 USB (the bench's spot, 1.5 kHz above channel 1's dial) had a
    /// 0 to 1,400 window, so the hold made an unlawful dial fit and the radio keyed.</summary>
    [Theory]
    [InlineData(5_332_000UL, "USB")]
    [InlineData(5_330_550UL, "USB")]
    [InlineData(5_332_000UL, "DIGU")]
    public void On_a_channel_off_its_dial_there_is_no_window(ulong hz, string mode)
    {
        Assert.False(SixtyMeterChannels.IsValidSixtyMeterFrequency("US", hz, mode));
        Assert.Null(SixtyMeterChannels.TransmitFilterWindowFor("US", hz, mode));
    }

    [Fact]
    public void Off_60_metres_and_between_the_places_there_is_no_window()
    {
        Assert.Null(SixtyMeterChannels.TransmitFilterWindowFor("US", 14_200_000, "USB"));
        Assert.Null(SixtyMeterChannels.TransmitFilterWindowFor("US", 5_340_000, "USB"));
    }

    // ---- narrowing moves the outer edge ----

    [Fact]
    public void Narrowing_on_a_channel_brings_the_high_edge_down_and_raises_a_low_edge_under_100()
    {
        var w = SixtyMeterChannels.TransmitFilterWindowFor("US", 5_330_500, "USB")!.Value;
        Assert.Equal((100, 2_900), w.Narrow(100, 3_200));   // Noel's 3.2 kHz test
        Assert.Equal((100, 2_900), w.Narrow(50, 3_300));
        Assert.Equal((200, 2_900), w.Narrow(200, 3_000));   // the operator's low cut kept
        Assert.True(w.Holds(100, 2_900));
        Assert.False(w.Holds(100, 3_200));
    }

    [Fact]
    public void Narrowing_in_the_segment_keeps_the_low_cut_and_cuts_the_width_to_2800()
    {
        var w = SixtyMeterChannels.TransmitFilterWindowFor("US", 5_357_000, "DIGU")!.Value;
        Assert.Equal((100, 2_900), w.Narrow(100, 3_200));
        Assert.Equal((300, 3_100), w.Narrow(300, 4_000));
        Assert.True(w.Holds(100, 2_900));
        Assert.False(w.Holds(100, 2_950));
    }

    /// <summary>
    /// No room is not a narrowing (repair round 1, item 8, Codex's blocker): a
    /// filter that shares less than 50 Hz with the window has nothing to keep,
    /// and nothing is chosen in its place. The old fallback to the whole window
    /// widened a 0 to 100 Hz filter to 100 to 2,900 on a channel, and opened the
    /// inner edge near the top of the segment.
    /// </summary>
    [Fact]
    public void A_filter_with_no_room_in_the_window_is_not_narrowed_and_never_widened()
    {
        Assert.Null(new TransmitFilterWindow(100, 2_900, 2_800).Narrow(3_000, 3_500));   // wholly past
        var channel = SixtyMeterChannels.TransmitFilterWindowFor("US", 5_330_500, "USB")!.Value;
        Assert.Null(channel.Narrow(0, 100));                                              // 100 Hz wide stays its own
        var nearTheTop = SixtyMeterChannels.TransmitFilterWindowFor("US", 5_366_400, "USB")!.Value;
        Assert.Equal(0, nearTheTop.LowMin);
        Assert.Equal(100, nearTheTop.HighMax);
        Assert.Null(nearTheTop.Narrow(100, 3_300));                                       // the inner edge is never opened
        Assert.Equal((50, 100), nearTheTop.Narrow(50, 3_300));                            // control: 50 Hz shared is kept
    }

    [Theory]
    [InlineData(5_366_455UL, "USB", true)]    // the segment's top: 45 Hz left
    [InlineData(5_340_000UL, "USB", true)]    // on 60 m between channels, outside the segment
    [InlineData(5_357_000UL, "USB", false)]   // a window exists
    [InlineData(5_357_000UL, "CW", false)]    // a mode with no window is not this case
    [InlineData(5_330_500UL, "LSB", false)]   // nor is LSB on a channel
    [InlineData(5_332_000UL, "USB", false)]   // nor off the dial on a channel: that is leaving (ruled 2026-12-16)
    [InlineData(14_200_000UL, "USB", false)]  // off 60 m
    public void No_room_on_60_metres_is_told_apart_from_leaving(ulong hz, string mode, bool noRoom) =>
        Assert.Equal(noRoom, SixtyMeterChannels.TransmitFilterHasNoRoom("US", hz, mode, 100, 2_900));

    // ---- the Digital pins the rule had none of (#1418, Noel 16:31) ----

    [Theory]
    [InlineData("DIGU", 5_357_000UL)]
    [InlineData("DIGL", 5_360_000UL)]
    public void A_reported_wide_digital_filter_in_the_segment_is_refused_and_a_narrow_one_is_not(string mode, ulong hz)
    {
        Assert.Equal(SixtyMeterReason.Emission,
            SixtyMeterChannels.JudgeTransmission("US", hz, mode, 100, 3_500, out _));
        Assert.Equal(SixtyMeterReason.None,
            SixtyMeterChannels.JudgeTransmission("US", hz, mode, 100, 2_900, out _));
    }

    [Theory]
    [InlineData("DIGU", 5_357_000UL)]
    [InlineData("DIGL", 5_360_000UL)]
    public void A_digital_filter_narrowed_by_the_window_is_lawful(string mode, ulong hz)
    {
        var w = SixtyMeterChannels.TransmitFilterWindowFor("US", hz, mode)!.Value;
        var (low, high) = w.Narrow(100, 3_500)!.Value;
        Assert.Equal(SixtyMeterReason.None, SixtyMeterChannels.JudgeTransmission("US", hz, mode, low, high, out _));
    }

    [Fact]
    public void Every_narrowed_channel_filter_is_one_the_rule_admits()
    {
        foreach (var (hz, mode) in new[] { (5_330_500UL, "USB"), (5_346_500UL, "DIGU"), (5_371_500UL, "USB"), (5_403_500UL, "DIGU") })
        {
            var w = SixtyMeterChannels.TransmitFilterWindowFor("US", hz, mode)!.Value;
            var (low, high) = w.Narrow(0, 4_000)!.Value;
            Assert.Equal(SixtyMeterReason.None, SixtyMeterChannels.JudgeTransmission("US", hz, mode, low, high, out _));
        }
    }
}
