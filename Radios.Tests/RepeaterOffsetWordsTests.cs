#nullable enable

using System;
using System.IO;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// #1288, decision 3 (Noel, 2026-11-24): setting the offset says the direction
/// and the size, never the transmit frequency; "Offset positive, 600
/// kilohertz", or "0.6 megahertz" when the "Speak offset in" setting says so;
/// Terse says only "Offset positive 600". The words are DRAFT, so these pin
/// the shape (which pieces, in which unit, at which verbosity), assembled
/// from the Lexicon's own pieces, never the wording itself.
/// </summary>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class RepeaterOffsetWordsTests
{
    private static readonly RepeaterOffsetOutcome Plus600 = new(FlexBase.OffsetDirections.plus, 600, false, false);
    private static readonly RepeaterOffsetOutcome Minus5000 = new(FlexBase.OffsetDirections.minus, 5_000, true, false);

    private static string Words(RepeaterOffsetOutcome o, RepeaterOffsetUnit unit, VerbosityLevel level) =>
        FlexBase.RepeaterOffsetWords(o, unit, level);

    private static string Kilohertz => Lexicon.Get("settings.offset.unit_kilohertz");
    private static string Megahertz => Lexicon.Get("settings.offset.unit_megahertz");
    private static string Positive => Lexicon.Get("settings.offset.word_plus");
    private static string Negative => Lexicon.Get("settings.offset.word_minus");

    [Fact]
    public void The_lexicon_has_every_piece()
    {
        foreach (var key in new[] { "settings.offset.set", "settings.offset.off", "settings.offset.size_not_set",
                     "settings.offset.size_set_simplex", "settings.offset.unit_kilohertz", "settings.offset.unit_megahertz",
                     "settings.offset.word_plus", "settings.offset.word_minus", "settings.offset.speak_in_label",
                     "settings.offset.speak_in_kilohertz", "settings.offset.speak_in_megahertz",
                     "settings.offset.size_cancelled", "settings.offset.size_refused",
                     "settings.offset.size_digit_limit", "settings.offset.size_entry_required", "settings.offset.write_unavailable" })
            Assert.NotEqual(key, Lexicon.Get(key));
    }

    [Fact]
    public void Chatty_in_kilohertz_says_the_direction_the_size_and_the_unit()
    {
        string said = Words(Plus600, RepeaterOffsetUnit.Kilohertz, VerbosityLevel.Chatty);
        Assert.Equal(Lexicon.Get("settings.offset.set", VerbosityLevel.Chatty,
            ("direction", Positive), ("size", "600"), ("unit", Kilohertz)), said);
        Assert.Contains("600", said);
        Assert.Contains(Kilohertz, said);
        Assert.DoesNotContain("{", said);
    }

    [Fact]
    public void Chatty_in_megahertz_says_the_size_in_megahertz()
    {
        string said = Words(Plus600, RepeaterOffsetUnit.Megahertz, VerbosityLevel.Chatty);
        Assert.Contains("0.6", said);
        Assert.Contains(Megahertz, said);
        Assert.DoesNotContain("600", said);
    }

    [Fact]
    public void Terse_drops_the_unit()
    {
        string said = Words(Plus600, RepeaterOffsetUnit.Kilohertz, VerbosityLevel.Terse);
        Assert.Contains(Positive, said);
        Assert.Contains("600", said);
        Assert.DoesNotContain(Kilohertz, said);
        Assert.True(said.Length < Words(Plus600, RepeaterOffsetUnit.Kilohertz, VerbosityLevel.Chatty).Length);

        string mhz = Words(Plus600, RepeaterOffsetUnit.Megahertz, VerbosityLevel.Terse);
        Assert.Contains("0.6", mhz);
        Assert.DoesNotContain(Megahertz, mhz);
    }

    [Fact]
    public void Minus_says_negative()
    {
        string said = Words(Minus5000, RepeaterOffsetUnit.Megahertz, VerbosityLevel.Chatty);
        Assert.Contains(Negative, said);
        Assert.Contains("5 ", said + " ");
        Assert.DoesNotContain(Positive, said);
    }

    [Theory]
    [InlineData(600, "0.6")]
    [InlineData(5_000, "5")]
    [InlineData(1_250, "1.25")]
    [InlineData(100, "0.1")]
    [InlineData(7_600, "7.6")]
    public void A_size_in_megahertz_has_no_trailing_zeros(int khz, string said) =>
        Assert.Equal(said, FlexBase.SpokenOffsetSize(khz, RepeaterOffsetUnit.Megahertz));

    [Fact]
    public void Off_a_typed_size_and_no_size_each_have_their_own_sentence()
    {
        var off = Words(new(FlexBase.OffsetDirections.off, 0, false, false), RepeaterOffsetUnit.Kilohertz, VerbosityLevel.Chatty);
        var stored = Words(new(FlexBase.OffsetDirections.off, 600, false, false), RepeaterOffsetUnit.Kilohertz, VerbosityLevel.Chatty);
        var notSet = Words(new(FlexBase.OffsetDirections.off, 0, false, true), RepeaterOffsetUnit.Kilohertz, VerbosityLevel.Chatty);
        Assert.Equal(Lexicon.Get("settings.offset.off"), off);
        Assert.Contains("600", stored);
        Assert.Equal(Lexicon.Get("settings.offset.size_not_set", VerbosityLevel.Chatty), notSet);
        Assert.NotEqual(Lexicon.Get("settings.offset.size_not_set", VerbosityLevel.Terse), notSet);   // Terse is shorter
    }

    // ---- the setting ----

    [Fact]
    public void Kilohertz_is_the_default_and_megahertz_survives_a_save_and_load()
    {
        Assert.Equal(RepeaterOffsetUnit.Kilohertz, new AccessibilityConfig().RepeaterOffsetSpokenIn);
        string dir = Path.Combine(Path.GetTempPath(), "jjflex-offset-unit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            new AccessibilityConfig { RepeaterOffsetSpokenIn = RepeaterOffsetUnit.Megahertz }.Save(dir, "tester");
            Assert.Equal(RepeaterOffsetUnit.Megahertz, AccessibilityConfig.Load(dir, "tester").RepeaterOffsetSpokenIn);
            new AccessibilityConfig { RepeaterOffsetSpokenIn = RepeaterOffsetUnit.Kilohertz }.Save(dir, "tester");
            Assert.Equal(RepeaterOffsetUnit.Kilohertz, AccessibilityConfig.Load(dir, "tester").RepeaterOffsetSpokenIn);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* temp dir */ }
            AccessibilityConfig.Load(dir, "tester-absent");
        }
    }

    [Fact]
    public void A_file_from_before_the_setting_speaks_kilohertz()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jjflex-offset-unit-legacy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "tester_accessibilityConfig.xml"),
                "<?xml version=\"1.0\"?>\r\n<AccessibilityConfig>\r\n"
                + "  <SliceArrowOrder>BottomToTop</SliceArrowOrder>\r\n"
                + "  <HoldsEverySetting>true</HoldsEverySetting>\r\n</AccessibilityConfig>\r\n");
            var loaded = AccessibilityConfig.Load(dir, "tester");
            Assert.Equal(SliceArrowOrder.BottomToTop, loaded.SliceArrowOrder);   // positive control: the file loaded
            Assert.Equal(RepeaterOffsetUnit.Kilohertz, loaded.RepeaterOffsetSpokenIn);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* temp dir */ }
            AccessibilityConfig.Load(dir, "tester-absent");
        }
    }

    /// <summary>
    /// The two wiring facts a refactor could silently undo, read from source
    /// because both live behind a window: the Offset field speaks in the
    /// operator's unit at their verbosity, keyed by its subject; and Settings
    /// loads and commits the choice.
    /// </summary>
    [Fact]
    public void Home_and_Settings_are_wired_to_the_setting()
    {
        string handlers = File.ReadAllText(Path.Combine(IntegrationPassTree.Root, "JJFlexWpf", "FreqOutHandlers.cs"));
        string sentence = SourceMember.CSharp(handlers, "private static string RepeaterOffsetSentence(");
        Assert.Contains("AccessibilityConfig.Current.RepeaterOffsetSpokenIn", sentence, StringComparison.Ordinal);
        Assert.Contains("ScreenReaderOutput.CurrentVerbosity", sentence, StringComparison.Ordinal);
        string say = SourceMember.CSharp(handlers, "private static void SayRepeaterOffset(");
        Assert.Contains("SpeechSubject.RepeaterOffset", say, StringComparison.Ordinal);

        string dialog = File.ReadAllText(Path.Combine(IntegrationPassTree.Root, "JJFlexWpf", "Dialogs", "SettingsDialog.xaml.cs"));
        Assert.Contains("LoadRepeaterOffsetUnit();", dialog, StringComparison.Ordinal);
        Assert.Contains("AccessibilityConfig.Current.RepeaterOffsetSpokenIn = SelectedRepeaterOffsetUnit();", dialog, StringComparison.Ordinal);
    }
}
