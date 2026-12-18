#nullable enable
using System.IO;
using System.Xml.Serialization;
using HamBands;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// The power ceiling judge (the transmit power caps design, section 4.1), its
/// full matrix: every place, class, figure and mode, the Aurora scale and
/// Dummy Load mode, the transmit slice only, and no transmit slice of ours.
/// </summary>
/// <remarks>
/// Every Part 97 figure is retyped here (channels 5332, 5348, 5373 and 5405 kHz
/// with the phone dial 1.5 kHz below; segment 5351.5 to 5366.5 kHz; 30 m 10.100
/// to 10.150 MHz; the Novice and Technician segments of 97.313(c)(2)), never
/// read back from the judge. Pure and windowless: no radio, no settings file.
/// </remarks>
public sealed class PowerCeilingTests
{
    private static LicenseConfig Us(Bands.Licenses cls = Bands.Licenses.extra, bool lockout = false, bool rules = true) =>
        new() { LicenseClass = cls, TxLockout = lockout, EnforceTxRules = rules, Country = "US" };

    private static TransmitSliceReading At(ulong hz, string mode = "USB", int txLow = 100, int txHigh = 2900) =>
        new(hz, mode, 100, 2800) { TxFilterLow = txLow, TxFilterHigh = txHigh };

    private static PowerCeiling Judge(TransmitSliceReading? transmit, LicenseConfig? license = null,
        PowerCeilingFigures? figures = null, string? model = "FLEX-8600", int? reportedMax = null, bool dummyLoad = false) =>
        PowerCeiling.For(new PowerCeilingInputs
        {
            DummyLoad = dummyLoad,
            Model = model,
            Scale = PowerScale.For(model, reportedMax),
            License = license ?? Us(),
            Transmit = transmit,
            Figures = figures ?? PowerCeilingFigures.Part97,
        });

    // ---- the 60 m places ----

    [Theory]
    [InlineData(5_330_500UL, "USB")]
    [InlineData(5_346_500UL, "DIGU")]
    [InlineData(5_373_000UL, "CW")]
    [InlineData(5_403_500UL, "RTTY")]
    public void A_channel_takes_the_channel_figure(ulong hz, string mode)
    {
        var c = Judge(At(hz, mode));
        Assert.Equal(PowerCeilingReason.SixtyMeterChannel, c.Reason);
        Assert.Equal(100, c.Watts);
        Assert.Equal(100, c.Units);
    }

    [Theory]
    [InlineData("USB")]
    [InlineData("LSB")]
    [InlineData("DIGU")]
    [InlineData("DIGL")]
    [InlineData("CW")]
    [InlineData("AM")]
    [InlineData("RTTY")]   // let through by the 60 m rule, capped all the same
    [InlineData("")]       // no mode: judged at its dial
    public void The_segment_takes_the_segment_figure_in_every_mode(string mode)
    {
        var c = Judge(At(5_357_000, mode));
        Assert.Equal(PowerCeilingReason.SixtyMeterSegment, c.Reason);
        Assert.Equal(9, c.Watts);
        Assert.Equal(9, c.Units);
        Assert.True(c.IsSixtyMeter);
        Assert.True(c.IsExceededBy(10));
        Assert.False(c.IsExceededBy(9));
    }

    [Fact]
    public void On_60_metres_between_the_places_the_lower_figure_applies()
    {
        var c = Judge(At(5_340_000));
        Assert.Equal(PowerCeilingReason.SixtyMeterOutside, c.Reason);
        Assert.Equal(9, c.Watts);
        // With the segment figure empty, the channel's is the lower one there is.
        Assert.Equal(100, Judge(At(5_340_000), figures: new PowerCeilingFigures(100, null)).Watts);
        // Both empty: no cap.
        Assert.False(Judge(At(5_340_000), figures: new PowerCeilingFigures(null, null)).Applies);
    }

    [Fact]
    public void The_operators_figures_are_what_applies()
    {
        var figures = new PowerCeilingFigures(50, 5);
        Assert.Equal(50, Judge(At(5_330_500), figures: figures).Units);
        Assert.Equal(5, Judge(At(5_357_000), figures: figures).Units);
    }

    [Fact]
    public void An_empty_figure_is_no_cap_for_that_place_only()
    {
        var noSegment = new PowerCeilingFigures(100, null);
        Assert.False(Judge(At(5_357_000), figures: noSegment).Applies);
        Assert.True(Judge(At(5_330_500), figures: noSegment).Applies);
        var noChannel = new PowerCeilingFigures(null, 9);
        Assert.False(Judge(At(5_330_500), figures: noChannel).Applies);
        Assert.True(Judge(At(5_357_000), figures: noChannel).Applies);
    }

    [Fact]
    public void Off_60_metres_a_100_watt_radio_has_no_cap()
    {
        Assert.False(Judge(At(14_200_000)).Applies);
        Assert.False(Judge(At(7_200_000, "LSB")).Applies);
        Assert.False(Judge(At(3_900_000, "LSB")).Applies);
    }

    [Fact]
    public void The_60_metre_rules_box_off_takes_every_60_and_30_metre_cap_away()
    {
        var off = Us(rules: false);
        Assert.False(Judge(At(5_357_000), off).Applies);
        Assert.False(Judge(At(5_330_500), off).Applies);
        Assert.False(Judge(At(10_120_000, "CW"), off, model: "AU-510").Applies);
        Assert.True(Judge(At(5_357_000)).Applies);   // positive control: the box on
    }

    [Fact]
    public void A_country_with_no_60_metre_allocation_has_no_60_metre_cap()
    {
        var elsewhere = new LicenseConfig { Country = "XX", EnforceTxRules = true };
        Assert.False(Judge(At(5_357_000), elsewhere).Applies);
    }

    // ---- the transmit slice only ----

    [Fact]
    public void No_transmit_slice_of_ours_is_no_cap()
    {
        Assert.False(Judge(null).Applies);
        Assert.False(Judge(At(0)).Applies);
    }

    [Fact]
    public void A_split_with_the_receive_slice_in_the_segment_does_not_lower_20_metres()
    {
        // The judge takes the TRANSMIT slice's reading only; the selected
        // slice has no input to give. A transmit slice on 20 m is uncapped
        // wherever the receive slice is.
        Assert.False(Judge(At(14_200_000)).Applies);
        Assert.True(Judge(At(5_357_000)).Applies);   // positive control: the transmit slice there
    }

    [Fact]
    public void Every_frequency_the_transmit_slice_may_use_is_judged_and_the_lowest_wins()
    {
        var both = At(14_200_000) with { AlsoJudgeHz = 5_357_000 };
        var c = Judge(both);
        Assert.Equal(PowerCeilingReason.SixtyMeterSegment, c.Reason);
        var third = At(14_200_000) with { ThirdJudgeHz = 5_330_500 };
        Assert.Equal(PowerCeilingReason.SixtyMeterChannel, Judge(third).Reason);
        // Two caps at once: the lower one, whichever frequency carries it.
        var twoCaps = At(5_330_500) with { AlsoJudgeHz = 5_357_000 };
        Assert.Equal(9, Judge(twoCaps).Units);
        var twoCapsTheOtherWay = At(5_357_000) with { AlsoJudgeHz = 5_330_500 };
        Assert.Equal(9, Judge(twoCapsTheOtherWay).Units);
    }

    // ---- Dummy Load mode ----

    [Fact]
    public void Dummy_load_mode_is_zero_on_a_radio_that_runs_at_zero()
    {
        var c = Judge(At(14_200_000), dummyLoad: true);
        Assert.Equal(PowerCeilingReason.DummyLoad, c.Reason);
        Assert.Equal(0, c.Watts);
        Assert.Equal(0, c.Units);
        Assert.False(c.AtFloor);
    }

    [Fact]
    public void Dummy_load_mode_is_the_floor_on_a_floored_radio()
    {
        var c = Judge(At(14_200_000), model: "FLEX-6300", dummyLoad: true);
        Assert.Equal(PowerCeilingReason.DummyLoad, c.Reason);
        Assert.Equal(1, c.Watts);
        Assert.Equal(1, c.Units);
        Assert.True(c.AtFloor);
    }

    [Fact]
    public void Dummy_load_mode_needs_no_rules_box_no_licence_and_no_transmit_slice()
    {
        Assert.Equal(PowerCeilingReason.DummyLoad,
            Judge(null, Us(rules: false, lockout: false), dummyLoad: true).Reason);
        Assert.Equal(PowerCeilingReason.DummyLoad,
            PowerCeiling.For(new PowerCeilingInputs { DummyLoad = true, Model = "FLEX-8600" }).Reason);
        Assert.Equal(PowerCeilingReason.DummyLoad, Judge(At(5_357_000), dummyLoad: true).Reason);
    }

    // ---- Dummy Load mode never hides an independent limit (repair round 6, item 1) ----

    private static PowerCeiling Independent(TransmitSliceReading? transmit, LicenseConfig? license = null,
        PowerCeilingFigures? figures = null, string? model = "FLEX-8600", bool dummyLoad = true, bool atZero = false) =>
        PowerCeiling.IndependentOfDummyLoad(new PowerCeilingInputs
        {
            DummyLoad = dummyLoad,
            DummyLoadAtZero = atZero,
            Model = model,
            Scale = PowerScale.For(model, null),
            License = license ?? Us(),
            Transmit = transmit,
            Figures = figures ?? PowerCeilingFigures.Part97,
        });

    /// <summary>
    /// What the key-down backstop judges: every limit beside Dummy Load mode, as
    /// if Dummy Load mode were off. Codex's re-check of round 5 had the segment's
    /// 9 W hidden behind the Dummy Load reason.
    /// </summary>
    [Fact]
    public void Beside_dummy_load_mode_the_segment_figure_and_the_class_limit_are_still_judged()
    {
        var segment = Independent(At(5_357_000));
        Assert.Equal(PowerCeilingReason.SixtyMeterSegment, segment.Reason);
        Assert.Equal(9, segment.Units);
        Assert.Equal(PowerCeilingReason.ThirtyMeter, Independent(At(10_120_000, "CW"), model: "AU-520").Reason);
        Assert.Equal(PowerCeilingReason.ClassSegment,
            Independent(At(7_100_000, "CW"), Us(Bands.Licenses.technition, lockout: true), model: "AU-520").Reason);
        // Zero through Test your microphone's way changes nothing beside it.
        Assert.Equal(PowerCeilingReason.SixtyMeterSegment, Independent(At(5_357_000), model: "FLEX-6300", atZero: true).Reason);
        // Control: with no band or class limit where the slice is, nothing beside Dummy Load mode.
        Assert.False(Independent(At(14_200_000)).Applies);
        Assert.False(Independent(null).Applies);
        // And the same reading with Dummy Load mode off is the same limit.
        Assert.Equal(segment, Independent(At(5_357_000), dummyLoad: false));
    }

    /// <summary>
    /// The stricter ceiling wins for the hold's target: Dummy Load mode's is never
    /// above the limit beside it, on any model, place, figure or class, because
    /// every limit is floored at the same floor (a FLEX-6300's 1 watt). If this ever
    /// fails, <see cref="PowerCeiling.For"/>'s Dummy Load branch must take the lower.
    /// </summary>
    [Fact]
    public void Dummy_load_modes_ceiling_is_never_above_the_limit_beside_it()
    {
        var places = new[]
        {
            At(14_200_000), At(5_330_500), At(5_357_000), At(5_357_000, "DIGU"), At(5_380_000),
            At(10_120_000, "CW"), At(7_100_000, "CW"), At(28_400_000),
        };
        var figures = new int?[] { null, 0, 1, 4, 5, 9, 100, 500 };
        var licences = new[] { Us(), Us(Bands.Licenses.technition, lockout: true), Us(rules: false) };
        int compared = 0;
        foreach (var model in new[] { "FLEX-8600", "FLEX-6300", "AU-510", "AU-520", "" })
            foreach (var place in places)
                foreach (int? channel in figures)
                    foreach (int? segment in figures)
                        foreach (var licence in licences)
                        {
                            var inputs = new PowerCeilingInputs
                            {
                                DummyLoad = true, Model = model, Scale = PowerScale.For(model, null),
                                License = licence, Transmit = place, Figures = new PowerCeilingFigures(channel, segment),
                            };
                            var held = PowerCeiling.For(inputs);
                            var beside = PowerCeiling.IndependentOfDummyLoad(inputs);
                            Assert.Equal(PowerCeilingReason.DummyLoad, held.Reason);
                            if (!beside.Applies) continue;
                            compared++;
                            Assert.True(held.Units <= beside.Units,
                                model + " " + place.Hz + " " + channel + "/" + segment + ": Dummy Load " + held.Units + " above " + beside.Units);
                        }
        Assert.True(compared > 1000, "the matrix compared only " + compared);
    }

    // ---- 30 m and the class limits ----

    [Fact]
    public void Thirty_metres_is_200_watts_for_every_class_and_never_binds_a_100_watt_radio()
    {
        var c = Judge(At(10_120_000, "CW"));
        Assert.Equal(PowerCeilingReason.ThirtyMeter, c.Reason);
        Assert.Equal(200, c.Watts);
        Assert.Equal(100, c.Units);
        Assert.False(c.IsExceededBy(100));
        Assert.False(Judge(At(10_200_000, "CW")).Applies);   // above 30 m
    }

    [Theory]
    [InlineData(Bands.Licenses.novice, 7_050_000UL)]
    [InlineData(Bands.Licenses.technition, 28_400_000UL)]
    [InlineData(Bands.Licenses.technition, 3_550_000UL)]
    [InlineData(Bands.Licenses.novice, 21_100_000UL)]
    public void Novice_and_Technician_have_200_watts_on_their_segments_under_the_lockout(Bands.Licenses cls, ulong hz)
    {
        var c = Judge(At(hz, "CW"), Us(cls, lockout: true), model: "AU-520");
        Assert.Equal(PowerCeilingReason.ClassSegment, c.Reason);
        Assert.Equal(40, c.Units);
        Assert.False(Judge(At(hz, "CW"), Us(cls, lockout: false), model: "AU-520").Applies);   // the lockout off
        Assert.False(Judge(At(hz, "CW"), Us(Bands.Licenses.general, lockout: true), model: "AU-520").Applies);
    }

    [Fact]
    public void The_class_limit_is_Part_97s_and_applies_to_a_US_operator_only()
    {
        var abroad = new LicenseConfig { LicenseClass = Bands.Licenses.technition, TxLockout = true, Country = "XX" };
        Assert.False(Judge(At(28_400_000), abroad, model: "AU-520").Applies);
    }

    // ---- the Aurora scale ----

    [Fact]
    public void On_an_Aurora_the_caps_are_percent_of_500_watts_rounded_down()
    {
        Assert.Equal(20, Judge(At(5_330_500), model: "AU-510").Units);   // 100 W
        Assert.Equal(1, Judge(At(5_357_000), model: "AU-510").Units);    // 9 W
        Assert.Equal(40, Judge(At(10_120_000, "CW"), model: "AU-510M").Units);   // 200 W
        Assert.Equal(0, Judge(At(5_357_000), figures: new PowerCeilingFigures(100, 4), model: "AU-520").Units);
    }

    [Fact]
    public void An_Aurora_report_may_only_raise_the_maximum()
    {
        Assert.Equal(500, PowerScale.For("AU-510", 100).MaxWatts);   // FlexLib's 100 default, or a stale 6 m report
        Assert.Equal(500, PowerScale.For("AU-510", 200).MaxWatts);
        Assert.Equal(600, PowerScale.For("AU-510", 600).MaxWatts);
        Assert.Equal(100, PowerScale.For("FLEX-8600", 50).MaxWatts);
        Assert.Equal(100, PowerScale.For("FLEX-8600", null).MaxWatts);
        Assert.Equal(500, PowerScale.For("AU-520M", null).MaxWatts);
    }

    [Fact]
    public void Units_round_down_and_stop_at_100()
    {
        var aurora = PowerScale.For("AU-510", null);
        Assert.Equal(1, aurora.UnitsFor(9));
        Assert.Equal(0, aurora.UnitsFor(4));
        Assert.Equal(100, aurora.UnitsFor(900));
        Assert.Equal(45.0, aurora.WattsAt(9));
        Assert.Equal(9, PowerScale.Standard.UnitsFor(9));
    }

    // ---- the floor ----

    [Fact]
    public void The_floor_wins_over_a_cap_below_it()
    {
        var c = Judge(At(5_357_000), figures: new PowerCeilingFigures(100, 0), model: "FLEX-6300");
        Assert.Equal(PowerCeilingReason.SixtyMeterSegment, c.Reason);
        Assert.Equal(1, c.Units);
        Assert.True(c.AtFloor);
        Assert.False(Judge(At(5_357_000), model: "FLEX-6300").AtFloor);   // 9 W is above the floor
    }

    // ---- the figures as settings ----

    [Fact]
    public void The_figures_default_to_Part_97_and_an_empty_one_survives_saving()
    {
        var fresh = new RadioConfig();
        Assert.Equal(100, fresh.SixtyMeterChannelCapWatts);
        Assert.Equal(9, fresh.SixtyMeterSegmentCapWatts);
        Assert.Equal(PowerCeilingFigures.Part97, PowerCeilingFigures.From(fresh));

        fresh.SixtyMeterSegmentCapWatts = null;
        fresh.SixtyMeterChannelCapWatts = 50;
        var serializer = new XmlSerializer(typeof(RadioConfig));
        using var stream = new MemoryStream();
        serializer.Serialize(stream, fresh);
        stream.Position = 0;
        var back = (RadioConfig)serializer.Deserialize(stream)!;
        Assert.Null(back.SixtyMeterSegmentCapWatts);
        Assert.Equal(50, back.SixtyMeterChannelCapWatts);
    }

    [Fact]
    public void A_settings_file_from_before_the_figures_reads_the_Part_97_defaults()
    {
        var serializer = new XmlSerializer(typeof(RadioConfig));
        using var stream = new MemoryStream();
        serializer.Serialize(stream, new RadioConfig());
        string xml = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        xml = System.Text.RegularExpressions.Regex.Replace(xml, @"\s*<SixtyMeter(Channel|Segment)CapWatts>[^<]*</SixtyMeter(Channel|Segment)CapWatts>", "");
        Assert.DoesNotContain("CapWatts", xml);
        var back = (RadioConfig)serializer.Deserialize(new StringReader(xml))!;
        Assert.Equal(PowerCeilingFigures.Part97, PowerCeilingFigures.From(back));
    }
}
