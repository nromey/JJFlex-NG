using JJFlexWpf.Controls;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// The shown frequency carries a plain "+" or "-" while a repeater offset is in
/// force (#1288, decision 7 and Noel's notes of 2026-11-24 06:00 and 06:01), on
/// Home and on braille. The frequency itself stays the slice's, the repeater's.
/// </summary>
/// <remarks>
/// <para><b>Desk safety.</b> Pure functions only: the field records and the
/// row and braille composers. No control, window or element is built, and every
/// test asserts it runs on an MTA thread, where WPF cannot build one.</para>
/// <para>The marker sits OUTSIDE the field, counted in the row like a
/// delimiter, so the caret skips it and every digit position is unchanged:
/// tuning by the digit under the caret cannot be moved by a "+".</para>
/// </remarks>
public sealed class OffsetMarkRowTests
{
    private static void AssertWindowless() => NoiseReductionPerChannelTests.AssertWindowless();

    private static FrequencyDisplay.DisplayField[] Row(string freqText, string mark)
    {
        var slice = new FrequencyDisplay.DisplayField("SliceOps", 3, "", "") { Text = "A  " };
        var freq = new FrequencyDisplay.DisplayField("Freq", 12, "", "") { MarkWidth = 1, Text = freqText, Mark = mark };
        var smeter = new FrequencyDisplay.DisplayField("SMeter", 4, "", "") { Text = "S9  " };
        var fields = new[] { slice, freq, smeter };
        FrequencyDisplay.AssignPositions(fields);
        return fields;
    }

    [Fact]
    public void The_plus_follows_the_frequency_on_Home()
    {
        AssertWindowless();
        Assert.Equal("A   147.135.000+S9  ", FrequencyDisplay.ComposeRow(Row(" 147.135.000", "+")));
        Assert.Equal("A   147.135.000-S9  ", FrequencyDisplay.ComposeRow(Row(" 147.135.000", "-")));
    }

    [Fact]
    public void With_no_offset_the_place_is_a_space()
    {
        AssertWindowless();
        Assert.Equal("A   147.135.000 S9  ", FrequencyDisplay.ComposeRow(Row(" 147.135.000", "")));
    }

    [Fact]
    public void The_mark_never_moves_a_digit_or_the_field_after_it()
    {
        AssertWindowless();
        var off = Row(" 147.135.000", "");
        var on = Row(" 147.135.000", "+");
        Assert.Equal(off[1].Position, on[1].Position);
        Assert.Equal(off[2].Position, on[2].Position);
        // The frequency field's text is the slice's frequency alone.
        Assert.Equal(" 147.135.000", on[1].Text);
        // The meter starts one place after the frequency's last digit plus the mark.
        Assert.Equal(on[1].Position + on[1].Length + 1, on[2].Position);
        // The mark's own place belongs to no field: the row has it, the fields do not.
        string row = FrequencyDisplay.ComposeRow(on);
        Assert.Equal('+', row[on[1].Position + on[1].Length]);
    }

    [Fact]
    public void A_field_with_no_mark_width_is_unchanged()
    {
        AssertWindowless();
        var plain = new FrequencyDisplay.DisplayField("RIT", 6, "", "") { Text = "  off ", Mark = "+" };
        var next = new FrequencyDisplay.DisplayField("XIT", 6, "", "") { Text = "  off " };
        var fields = new[] { plain, next };
        FrequencyDisplay.AssignPositions(fields);
        Assert.Equal("  off   off ", FrequencyDisplay.ComposeRow(fields));
        Assert.Equal(6, next.Position);
    }

    [Fact]
    public void Braille_shows_the_mark_after_the_frequency()
    {
        AssertWindowless();
        Assert.Equal("147.135+", BrailleStatusEngine.FrequencyCells(147_135_000UL, wide: false, "+"));
        Assert.Equal("147.13500-", BrailleStatusEngine.FrequencyCells(147_135_000UL, wide: true, "-"));
        Assert.Equal("147.135", BrailleStatusEngine.FrequencyCells(147_135_000UL, wide: false, ""));
    }
}
