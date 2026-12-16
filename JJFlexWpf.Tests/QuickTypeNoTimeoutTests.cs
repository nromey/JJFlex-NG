using System;
using System.IO;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// A frequency typed on Home's Frequency field has no timeout: the entry stays
/// open, keeping every digit, until Enter, Escape or leaving the field, and a
/// partial entry that more typing could still make a frequency is not called
/// invalid (ruled by Noel 2026-12-15 15:24, "it should pause until you press
/// enter or escape"). Until then a digit more than 1.5 s after the last
/// silently began a new entry, and the one-second prompt said "Invalid
/// frequency" for "2" and "29".
/// </summary>
/// <remarks>
/// Pure decisions and a source read: NO WINDOW, no FreqOutHandlers instance,
/// so this class is desk-safe (asserted in every test). What it cannot see:
/// the prompt's one-second timer and the speech, which the bench trace shows
/// (a "QuickType: a key after ... ms joins the open entry" line for a slow key).
/// </remarks>
public sealed class QuickTypeNoTimeoutTests
{
    private static void AssertWindowless() => NoiseReductionPerChannelTests.AssertWindowless();

    [Theory]
    [InlineData(0)]
    [InlineData(1_000)]
    [InlineData(1_510)]     // the bench's lost 0 came 1.51 s after the 4
    [InlineData(1_850)]     // and its lost 2, 1.85 s before the 9
    [InlineData(60_000)]
    [InlineData(3_600_000)]
    public void A_digit_after_any_pause_joins_the_open_entry(int pauseMs)
    {
        AssertWindowless();
        Assert.False(FreqOutHandlers.QuickTypeDigitBeginsEntry(true, TimeSpan.FromMilliseconds(pauseMs)));
    }

    [Fact]
    public void Only_a_digit_with_no_entry_open_begins_one()
    {
        AssertWindowless();
        Assert.True(FreqOutHandlers.QuickTypeDigitBeginsEntry(false, TimeSpan.Zero));
        Assert.True(FreqOutHandlers.QuickTypeDigitBeginsEntry(false, TimeSpan.FromHours(1)));
    }

    [Fact]
    public void The_Frequency_field_asks_the_rule_and_reads_no_timeout_of_its_own()
    {
        AssertWindowless();
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "FreqOutHandlers.cs"));
        string digit = Body(src, "private void QuickTypeDigit(char digit)");
        Assert.Contains("if (QuickTypeDigitBeginsEntry(_inQuickType, now - _lastQuickTypeKeyAt))", digit);
        Assert.DoesNotContain("TotalMilliseconds", digit);
        foreach (string method in new[] { "private void QuickTypeDot()", "private void QuickTypeSeparator()",
                                          "private bool HandleQuickTypeKey(Key key, char ch, KeyEventArgs e)" })
            Assert.DoesNotContain("_quickTypeBuffer = \"\"", Body(src, method));

        // The one-second prompt says "Invalid" only for a number no typing can save.
        string prompt = Body(src, "private void PromptQuickType()");
        int judge = prompt.IndexOf("if (QuickTypeCanNeverParse(_quickTypeBuffer))", StringComparison.Ordinal);
        int invalid = prompt.IndexOf("settings.tuning.quick_type_invalid_prompt", StringComparison.Ordinal);
        Assert.True(judge >= 0 && invalid > judge, "the prompt calls a partial entry invalid without asking whether more typing could save it");
    }

    [Theory]
    [InlineData("2")]
    [InlineData("29")]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("14")]
    [InlineData("0.0")]       // cannot reach 0.1 MHz, but the rule stays conservative
    [InlineData("14,")]
    [InlineData("05")]
    public void A_partial_entry_more_typing_could_save_is_not_judged_invalid(string buffer)
    {
        AssertWindowless();
        Assert.Null(FreqOutHandlers.ParseQuickTypeFreq(buffer));
        Assert.False(FreqOutHandlers.QuickTypeCanNeverParse(buffer));
    }

    [Theory]
    [InlineData("29.")]
    [InlineData("29.6")]
    [InlineData("29.64")]
    [InlineData("29.640")]
    [InlineData("14225")]
    [InlineData("14,225")]
    public void A_buffer_that_parses_is_never_judged_invalid(string buffer)
    {
        AssertWindowless();
        Assert.NotNull(FreqOutHandlers.ParseQuickTypeFreq(buffer));
        Assert.False(FreqOutHandlers.QuickTypeCanNeverParse(buffer));
    }

    [Theory]
    [InlineData("500000")]      // kilohertz past the ceiling; more digits only grow it
    [InlineData("14225000")]    // the point forgotten
    [InlineData("500.")]        // megahertz past the ceiling
    [InlineData("600.5")]
    [InlineData("1,000,000")]   // grouped kilohertz past the ceiling
    [InlineData("99999999999999999999")]
    public void A_number_no_typing_can_save_is_judged_at_the_prompt(string buffer)
    {
        AssertWindowless();
        Assert.Null(FreqOutHandlers.ParseQuickTypeFreq(buffer));
        Assert.True(FreqOutHandlers.QuickTypeCanNeverParse(buffer));
    }

    [Theory]
    [InlineData("2C")]
    [InlineData("ABC")]
    public void A_buffer_holding_a_letter_is_a_calibration_reference_and_is_left_to_Enter(string buffer)
    {
        AssertWindowless();
        Assert.False(FreqOutHandlers.QuickTypeCanNeverParse(buffer));
    }

    private static string Body(string src, string signature)
    {
        int at = src.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at >= 0, signature + " was not found");
        int open = src.IndexOf('{', at);
        int depth = 0;
        for (int i = open; i < src.Length; i++)
        {
            if (src[i] == '{') depth++;
            else if (src[i] == '}' && --depth == 0) return src.Substring(open, i - open + 1);
        }
        throw new InvalidOperationException("unbalanced braces after " + signature);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln")))
            dir = dir.Parent;
        Assert.True(dir != null, "JJFlexRadio.sln was not found above " + AppContext.BaseDirectory);
        return dir!.FullName;
    }
}
