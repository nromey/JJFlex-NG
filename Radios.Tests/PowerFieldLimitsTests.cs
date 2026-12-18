#nullable enable
using System;
using System.IO;
using Radios;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// The power fields stop at the power ceiling as they stop at a rig's floor
/// (the transmit power caps design, section 4.2; #1161 lane B, piece 5). The
/// control itself cannot be built on a live desk, so its rules are tested pure
/// and its wiring is read from source, as the floor's are.
/// </summary>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class PowerFieldLimitsTests
{
    private const string Six = "FLEX-6300";
    private const string Eight = "FLEX-8600";

    private static readonly PowerCeiling Segment = new(PowerCeilingReason.SixtyMeterSegment, 9, 9);
    private static readonly PowerCeiling Thirty = new(PowerCeilingReason.ThirtyMeter, 200, 40);
    private static readonly PowerCeiling DummyZero = new(PowerCeilingReason.DummyLoad, 0, 0);
    private static readonly PowerCeiling SegmentAtFloor = new(PowerCeilingReason.SixtyMeterSegment, 0, 1, AtFloor: true);
    private static readonly PowerScale Aurora = PowerScale.For("AU-520", null);

    private static string Src(params string[] path) =>
        File.ReadAllText(Path.Combine(IntegrationPassTree.Root, Path.Combine(path)));

    // ---- the arrows, Page Up and End ----

    [Theory]
    [InlineData(5, 5, 9)]      // up a step from 5 stops at the 9 watt cap
    [InlineData(9, 1, 9)]      // at the cap, up stays put
    [InlineData(5, 10, 9)]     // Page Up stops there too
    [InlineData(9, -5, 4)]     // down moves as before
    public void An_arrow_stops_at_the_ceiling(int value, int delta, int landed) =>
        Assert.Equal(landed, ValueFieldRules.Adjusted(value, delta, 0, 100, 0, 9));

    [Fact]
    public void A_reported_value_above_the_ceiling_stays_on_up_and_lands_on_the_ceiling_on_down()
    {
        // The radio reports 100 while the cap is 9: an Up press writes nothing,
        // and a Down press lowers it to the cap.
        Assert.Equal(100, ValueFieldRules.Adjusted(100, 5, 0, 100, 0, 9));
        Assert.Equal(9, ValueFieldRules.Adjusted(100, -5, 0, 100, 0, 9));
    }

    [Fact]
    public void Control_with_no_ceiling_the_arrows_reach_the_fields_own_maximum() =>
        Assert.Equal(100, ValueFieldRules.Adjusted(95, 10, 0, 100, 0));

    [Fact]
    public void The_floor_wins_where_it_crosses_the_ceiling() =>
        // A 6300 with a cap of 0: the field neither goes under 1 nor over it.
        Assert.Equal(1, ValueFieldRules.Adjusted(1, 5, 0, 100, 1, 0));

    [Fact]
    public void A_typed_value_with_no_refusal_still_never_passes_the_ceiling()
    {
        Assert.Equal(TypedEntry.Clamped, ValueFieldRules.Judge(true, 50, 0, 100, null, out int value, out _, 9));
        Assert.Equal(9, value);
        // Control: no ceiling, taken as typed.
        Assert.Equal(TypedEntry.Taken, ValueFieldRules.Judge(true, 50, 0, 100, null, out value, out _));
        Assert.Equal(50, value);
    }

    // ---- the typed value: one refusal, the floor's first ----

    [Fact]
    public void A_typed_value_above_a_60_meter_figure_is_refused_naming_it_and_where_it_is_set()
    {
        string? said = PowerFieldLimits.TypedRefusal(Eight, Segment, PowerScale.Standard, 15);
        Assert.Equal("The limit for the 60 meter segment is 9 watts. You can change it under 60 meter power limits, on the Per-radio settings tab in Settings.", said);
        Assert.Null(PowerFieldLimits.TypedRefusal(Eight, Segment, PowerScale.Standard, 9));
    }

    [Fact]
    public void The_floors_refusal_survives_the_ceiling()
    {
        // A 6300 in the segment: zero is the floor's to refuse, not the ceiling's.
        Assert.Equal(RadioPowerFloor.TypedPowerRefusal(Six, 0), PowerFieldLimits.TypedRefusal(Six, Segment, PowerScale.Standard, 0));
        Assert.NotNull(PowerFieldLimits.TypedRefusal(Six, Segment, PowerScale.Standard, 0));
        // And above the cap, the ceiling's.
        Assert.StartsWith("The limit for the 60 meter segment", PowerFieldLimits.TypedRefusal(Six, Segment, PowerScale.Standard, 50));
    }

    [Fact]
    public void Dummy_load_and_the_rules_and_the_floor_each_say_their_own_reason()
    {
        Assert.Equal("Dummy Load mode is on. Power is held at zero, so nothing goes out.",
            PowerFieldLimits.TypedRefusal(Eight, DummyZero, PowerScale.Standard, 5, confirmed: 0, mayBeAt: 0));
        Assert.Equal("The limit for 30 meters is 200 watts.",
            PowerFieldLimits.TypedRefusal("AU-520", Thirty, Aurora, 50));
        Assert.Equal("The limit for the 60 meter segment is below what this rig can run at, so it is held at 1 watt.",
            PowerFieldLimits.TypedRefusal(Six, SegmentAtFloor, PowerScale.Standard, 5, confirmed: 1, mayBeAt: 1));
    }

    [Fact]
    public void With_no_ceiling_nothing_is_refused_and_the_field_has_no_limit()
    {
        Assert.Null(PowerFieldLimits.TypedRefusal(Eight, PowerCeiling.None, PowerScale.Standard, 100));
        Assert.Null(PowerFieldLimits.TypedRefusal(Eight, null, PowerScale.Standard, 100));
        Assert.Equal(int.MaxValue, PowerFieldLimits.Highest(PowerCeiling.None));
        Assert.Equal(int.MaxValue, PowerFieldLimits.Highest(null));
        Assert.Null(PowerFieldLimits.CeilingReason(PowerCeiling.None));
    }

    [Fact]
    public void The_fields_highest_is_the_ceiling_in_the_fields_own_units()
    {
        Assert.Equal(9, PowerFieldLimits.Highest(Segment));
        Assert.Equal(40, PowerFieldLimits.Highest(Thirty));   // an Aurora's 200 W is 40 of 100
        Assert.Equal("the limit for the 60 meter segment", PowerFieldLimits.CeilingReason(Segment));
        Assert.Equal("Dummy Load mode's limit of zero", PowerFieldLimits.CeilingReason(DummyZero));
    }

    // ---- repair round 2, item 6: never "held" above the limit; a collapsed range says why ----

    [Fact]
    public void A_refusal_never_says_held_while_the_field_reads_more_than_the_limit()
    {
        string? dl = PowerFieldLimits.TypedRefusal(Eight, DummyZero, PowerScale.Standard, 5, confirmed: 40);
        Assert.Equal("Dummy Load mode is on. Its limit is zero, but the radio is at 40 watts.", dl);
        string? floor = PowerFieldLimits.TypedRefusal(Six, SegmentAtFloor, PowerScale.Standard, 5, confirmed: 50);
        Assert.Equal("The limit for the 60 meter segment is below what this rig can run at, so its lowest is 1 watt, but the radio is at 50 watts.", floor);
        Assert.DoesNotContain("held", dl + floor, StringComparison.Ordinal);
    }

    [Fact]
    public void Control_at_or_under_the_limit_the_refusal_says_held()
    {
        Assert.Equal("Dummy Load mode is on. Power is held at zero, so nothing goes out.",
            PowerFieldLimits.TypedRefusal(Eight, DummyZero, PowerScale.Standard, 5, confirmed: 0));
        Assert.StartsWith("The limit for the 60 meter segment is below what this rig can run at, so it is held at 1 watt",
            PowerFieldLimits.TypedRefusal(Six, SegmentAtFloor, PowerScale.Standard, 5, confirmed: 1));
    }

    // ---- repair round 3, item 3: "held" only on the radio's word ----

    [Fact]
    public void With_no_word_from_the_radio_the_refusal_says_the_limit_and_never_held()
    {
        string? dl = PowerFieldLimits.TypedRefusal(Eight, DummyZero, PowerScale.Standard, 5);
        Assert.Equal("Dummy Load mode is on. Its limit is zero.", dl);
        string? floor = PowerFieldLimits.TypedRefusal(Six, SegmentAtFloor, PowerScale.Standard, 5);
        Assert.Equal("The limit for the 60 meter segment is below what this rig can run at, so its lowest is 1 watt.", floor);
        Assert.DoesNotContain("held", dl + floor, StringComparison.Ordinal);
    }

    [Fact]
    public void A_write_of_ours_still_out_above_the_limit_is_not_said_as_held()
    {
        // The radio's word is at the limit, but a write that may raise it is not answered yet.
        string? dl = PowerFieldLimits.TypedRefusal(Eight, DummyZero, PowerScale.Standard, 5, confirmed: 0, mayBeAt: 40);
        Assert.Equal("Dummy Load mode is on. Its limit is zero.", dl);
    }

    [Fact]
    public void The_field_reads_the_radios_word_into_its_refusal_never_its_own_display()
    {
        string src = Src("JJFlexWpf", "Controls", "PowerFieldFloor.cs");
        Assert.Contains("rig()?.PowerTheRadioConfirmed(tune), rig()?.PowerTheRadioMayBeAt(tune));", src);
        Assert.DoesNotContain("field.Value", src);
        Assert.Contains("PowerFieldFloor.Apply(_tunePowerControl, () => _rig, tune: true);", Src("JJFlexWpf", "Controls", "ScreenFieldsPanel.xaml.cs"));
        Assert.Contains("PowerFieldFloor.Apply(TunePowerField, () => _rig, tune: true);", Src("JJFlexWpf", "Dialogs", "PowerDialog.xaml.cs"));
    }

    // ---- repair round 4, item 2: "nothing goes out" only on the radio's word of zero ----

    [Fact]
    public void Nothing_goes_out_is_said_only_when_the_radio_has_confirmed_zero()
    {
        // Every combination of the radio's word and a write still out, against Dummy
        // Load mode's zero: the assurance only where the word is zero and nothing higher is out.
        int?[] words = { null, 0, 1, 40, 100 };
        foreach (var confirmed in words)
            foreach (var may in words)
            {
                if (may is int m && confirmed is int w && m < w) continue;   // the highest is never under the word
                string said = PowerFieldLimits.TypedRefusal(Eight, DummyZero, PowerScale.Standard, 5, confirmed, may)!;
                bool zeroConfirmed = confirmed == 0 && (may ?? 0) == 0;
                Assert.Equal(zeroConfirmed, said.Contains("nothing goes out", StringComparison.Ordinal));
            }
        // The end-stop clause and a 60 m limit of zero (an Aurora's figure under 5 W) never promise it.
        Assert.DoesNotContain("nothing goes out", PowerFieldLimits.CeilingReason(DummyZero), StringComparison.Ordinal);
        var auroraSegmentZero = new PowerCeiling(PowerCeilingReason.SixtyMeterSegment, 0, 0);
        Assert.DoesNotContain("nothing goes out", PowerFieldLimits.TypedRefusal("AU-510", auroraSegmentZero, Aurora, 5, confirmed: 0)!, StringComparison.Ordinal);
        Assert.DoesNotContain("nothing goes out", PowerFieldLimits.FigureWords(0), StringComparison.Ordinal);
    }

    [Fact]
    public void A_word_under_the_floor_with_the_floor_not_yet_answered_is_not_held()
    {
        // Codex's 6300 case: Test your microphone's zero was the last word, and the
        // floor's put-back of 1 W is still out. The radio is not held at 1 watt yet.
        var dlFloor = new PowerCeiling(PowerCeilingReason.DummyLoad, 1, 1, AtFloor: true);
        string? said = PowerFieldLimits.TypedRefusal(Six, dlFloor, PowerScale.Standard, 5, confirmed: 0, mayBeAt: 1);
        Assert.Equal("Dummy Load mode is on. Its limit is 1 watt.", said);
        string? floor = PowerFieldLimits.TypedRefusal(Six, SegmentAtFloor, PowerScale.Standard, 5, confirmed: 0, mayBeAt: 1);
        Assert.DoesNotContain("held", said + floor, StringComparison.Ordinal);
        // Control: the radio's word at the floor is held.
        Assert.Equal("Dummy Load mode is on. Power is held at 1 watt.",
            PowerFieldLimits.TypedRefusal(Six, dlFloor, PowerScale.Standard, 5, confirmed: 1, mayBeAt: 1));
    }

    [Fact]
    public void Above_the_limit_the_fields_own_sentence_names_the_limit()
    {
        // Was "Transmit power 40 watts, above held there by Dummy Load mode".
        string? why = PowerFieldLimits.CeilingReason(new PowerCeiling(PowerCeilingReason.DummyLoad, 1, 1, AtFloor: true));
        string said = Lexicon.Get("audio.transmit_hold.field_above_cap", ("label", "Transmit power"), ("value", "40"), ("unit", " watts"), ("reason", why!));
        Assert.Equal("Transmit power 40 watts, above Dummy Load mode's limit of 1 watt", said);
    }

    [Theory]
    [InlineData(0, 0, 0, 100, true)]     // Dummy Load mode at zero: the range is one value
    [InlineData(1, 1, 1, 100, true)]     // a 6300 held at its 1 watt floor
    [InlineData(9, 0, 9, 100, true)]     // at the cap
    [InlineData(40, 0, 9, 100, true)]    // a report above it
    [InlineData(5, 0, 9, 100, false)]    // under it
    [InlineData(0, 0, 9, 100, false)]    // at the bottom of an open range
    [InlineData(100, 0, 100, 100, false)] // no ceiling under the field's maximum
    public void A_field_at_its_ceiling_says_why_even_when_the_range_is_one_value(int value, int lowest, int highest, int max, bool says) =>
        Assert.Equal(says, ValueFieldRules.SaysCeilingReason(value, lowest, highest, max));

    [Fact]
    public void The_field_asks_the_rule_before_saying_its_ceiling()
    {
        string src = Src("JJFlexWpf", "Controls", "ValueFieldControl.xaml.cs");
        Assert.Contains("if (ValueFieldRules.SaysCeilingReason(_value, lowest, highest, _max) && OperatorCeilingReason?.Invoke() is string why)", src);
    }

    // ---- the wiring, read from source ----

    [Fact]
    public void One_refusal_carries_both_limits_and_the_ceiling_is_asked_at_each_press()
    {
        string src = Src("JJFlexWpf", "Controls", "PowerFieldFloor.cs");
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(src, @"field\.TypedValueRefusal\s*="));
        Assert.Contains("PowerFieldLimits.TypedRefusal(rig()?.RadioModel, Ceiling(rig()), Scale(rig()), typed,", src);
        Assert.Contains("field.OperatorCeiling = () => inWatts?.Invoke() == false ? int.MaxValue : PowerFieldLimits.Highest(Ceiling(rig()));", src);
        Assert.Contains("r?.CurrentPowerCeiling()", src);
    }

    [Fact]
    public void The_field_stops_every_raising_key_at_the_ceiling()
    {
        string src = Src("JJFlexWpf", "Controls", "ValueFieldControl.xaml.cs");
        // The arrows and Page Up go through Adjusted; End and Home go through SetValue.
        Assert.Contains("ValueFieldRules.Adjusted(_value, delta, _min, _max, LowestForOperator, HighestForOperator);", src);
        Assert.Contains("newValue = Math.Clamp(newValue, LowestForOperator, HighestForOperator);", src);
        Assert.Contains("out int value, out string? refusal, HighestForOperator);", src);
        int end = src.IndexOf("case Key.End:", StringComparison.Ordinal);
        Assert.True(end > 0 && src.IndexOf("SetValue(", end, StringComparison.Ordinal) - end < 80, "End must go through SetValue");
    }
}
