#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Radios;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// #1161 lane B, B2 pieces 6 and 8c: each radio's two 60 meter power figures
/// in Settings, the per-operator switch for the hold's sentences, and Settings
/// asking the connected radio's holds to look again after a commit.
/// </summary>
/// <remarks>
/// The dialog itself is a window, so its wiring is read from source here (the
/// pattern <see cref="SpokenNameContainsLabelTests"/> uses); the figures' rules
/// are pure and tested directly. What a re-evaluation may DO when a figure
/// changes in place is the hold's business, and is held by PowerHoldTests and
/// PowerHoldRigTests (a higher figure saved while staying in the segment is
/// never written; a lower one is).
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public class SixtyMeterFiguresSettingsTests
{
    private static string Source(string file) =>
        Regex.Replace(File.ReadAllText(Path.Combine(FieldKeyMapScan.RepoRoot(), "JJFlexWpf", "Dialogs", file)), @"\s+", " ");

    [Theory]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("0", 0)]
    [InlineData("9", 9)]
    [InlineData(" 100 ", 100)]
    [InlineData("500", 500)]
    public void A_figure_is_empty_for_no_limit_or_whole_watts_up_to_an_Auroras_500(string text, int? watts)
    {
        Assert.True(PowerCeilingFigures.TryParseFigure(text, out int? parsed));
        Assert.Equal(watts, parsed);
    }

    [Theory]
    [InlineData("501")]
    [InlineData("-1")]
    [InlineData("9.15")]
    [InlineData("9 W")]
    [InlineData("nine")]
    [InlineData("+9")]
    public void Anything_else_is_refused_and_never_guessed_at(string text)
    {
        Assert.False(PowerCeilingFigures.TryParseFigure(text, out int? parsed));
        Assert.Null(parsed);
    }

    [Fact]
    public void A_figure_shows_as_its_number_or_empty_and_reads_back_the_same()
    {
        foreach (int? w in new int?[] { null, 0, 9, 100, 500 })
        {
            Assert.True(PowerCeilingFigures.TryParseFigure(PowerCeilingFigures.FigureText(w), out int? back));
            Assert.Equal(w, back);
        }
    }

    [Fact]
    public void The_receipt_says_watts_or_no_limit()
    {
        Lexicon.Load(Lexicon.Partitions);
        Assert.Equal("9 watts", PowerFieldLimits.FigureWords(9));
        Assert.Equal(Lexicon.Get("settings.profile.sixty_power_no_limit"), PowerFieldLimits.FigureWords(null));
    }

    [Fact]
    public void A_figure_under_what_the_rig_can_run_at_says_it_is_held_at_the_floor()
    {
        Lexicon.Load(Lexicon.Partitions);
        string? note = PowerFieldLimits.BelowFloorNote("FLEX-6300", new PowerCeilingFigures(100, 0));
        Assert.NotNull(note);
        Assert.Contains("1 watt", note!, StringComparison.Ordinal);
        // Control: at the floor, empty, or a radio with no floor says nothing.
        Assert.Null(PowerFieldLimits.BelowFloorNote("FLEX-6300", new PowerCeilingFigures(100, 1)));
        Assert.Null(PowerFieldLimits.BelowFloorNote("FLEX-6300", new PowerCeilingFigures(null, null)));
        Assert.Null(PowerFieldLimits.BelowFloorNote("FLEX-8600", new PowerCeilingFigures(100, 0)));
    }

    [Fact]
    public void The_Part_97_button_fills_in_100_and_9()
    {
        string src = Source("SettingsDialog.PowerCaps.cs");
        Assert.Contains("SixtyMeterChannelCapBox.Text = PowerCeilingFigures.FigureText(PowerCeilingFigures.Part97ChannelCeilingWatts);", src, StringComparison.Ordinal);
        Assert.Contains("SixtyMeterSegmentCapBox.Text = PowerCeilingFigures.FigureText(PowerCeilingFigures.Part97SegmentCeilingWatts);", src, StringComparison.Ordinal);
        Assert.Equal(100, PowerCeilingFigures.Part97ChannelCeilingWatts);
        Assert.Equal(9, PowerCeilingFigures.Part97SegmentCeilingWatts);
    }

    [Fact]
    public void The_figures_ride_the_per_radio_stash_validation_and_commit_with_no_radio_needed()
    {
        string profile = Source("SettingsDialog.RadioProfile.cs");
        // Stashed when the picker moves, loaded as saved or stashed.
        Assert.Contains("SixtyChannelText = SixtyMeterChannelCapBox.Text?.Trim() ?? \"\",", profile, StringComparison.Ordinal);
        Assert.Contains("SixtySegmentText = SixtyMeterSegmentCapBox.Text?.Trim() ?? \"\",", profile, StringComparison.Ordinal);
        Assert.Contains("LoadSixtyMeterFigures(cfg, stashed);", profile, StringComparison.Ordinal);
        // Validated before anything is committed, with the punch port.
        Assert.Contains("if (!SixtyMeterFiguresValid(radioId, edit)) return false;", profile, StringComparison.Ordinal);
        // Committed through the same per-radio update as every other choice,
        // with the before-and-after copy, so a concurrent writer is not undone.
        Assert.Contains("CommitSixtyMeterFigures(cfg, edit, connected, disp, notesQueued, notesApplied)", profile, StringComparison.Ordinal);
        Assert.Contains("cfg.SixtyMeterChannelCapWatts, cfg.SixtyMeterSegmentCapWatts);", profile, StringComparison.Ordinal);
        Assert.Contains("if (before.SixtyMeterChannelCapWatts != cfg.SixtyMeterChannelCapWatts) fresh.SixtyMeterChannelCapWatts = cfg.SixtyMeterChannelCapWatts;", profile, StringComparison.Ordinal);
        Assert.Contains("if (before.SixtyMeterSegmentCapWatts != cfg.SixtyMeterSegmentCapWatts) fresh.SixtyMeterSegmentCapWatts = cfg.SixtyMeterSegmentCapWatts;", profile, StringComparison.Ordinal);
        // Not gated on a connection: the commit's receipt says queued or applied.
        string caps = Source("SettingsDialog.PowerCaps.cs");
        Assert.Contains("connected ? \"settings.profile.sixty_power_saved\" : \"settings.profile.sixty_power_saved_queued\"", caps, StringComparison.Ordinal);
    }

    [Fact]
    public void The_switch_is_loaded_and_saved_with_the_licence_and_never_needs_a_radio()
    {
        string main = Source("SettingsDialog.xaml.cs");
        Assert.Contains("LoadTransmitHoldSettings();", main, StringComparison.Ordinal);
        Assert.Contains("SaveTransmitHoldSwitch();", main, StringComparison.Ordinal);
        string caps = Source("SettingsDialog.PowerCaps.cs");
        Assert.Contains("SayTransmitHoldChangesCheckbox.IsChecked = _licenseConfig.SayTransmitHoldChanges;", caps, StringComparison.Ordinal);
        Assert.Contains("_licenseConfig.SayTransmitHoldChanges = SayTransmitHoldChangesCheckbox.IsChecked != false;", caps, StringComparison.Ordinal);
    }

    /// <summary>
    /// Piece 8c: every licence-box, class, figure and switch change asks the
    /// connected radio's holds to look again, after the licence is live.
    /// </summary>
    [Fact]
    public void A_commit_that_changed_what_the_holds_read_asks_them_to_look_again()
    {
        string main = Source("SettingsDialog.xaml.cs");
        int before = main.IndexOf("string holdsBefore = TransmitHoldSettingsKey();", StringComparison.Ordinal);
        int save = main.IndexOf("if (!SaveSettings()) return false;", StringComparison.Ordinal);
        int applied = main.IndexOf("SettingsApplied?.Invoke();", StringComparison.Ordinal);
        int again = main.IndexOf("ReevaluateTransmitHoldsIfChanged(holdsBefore);", StringComparison.Ordinal);
        Assert.True(before > 0 && before < save, "the key is taken before the licence is written");
        Assert.True(again > applied, "the holds look again after the licence is live");

        string caps = Source("SettingsDialog.PowerCaps.cs");
        var key = Regex.Match(caps, @"private string TransmitHoldSettingsKey\(\) => string\.Join\(""\|"", (.*?)\);").Groups[1].Value;
        foreach (var field in new[] { "LicenseClass", "Country", "TxLockout", "EnforceTxRules", "SayTransmitHoldChanges" })
            Assert.Contains("_licenseConfig." + field, key, StringComparison.Ordinal);
        Assert.Contains("if (connected) _sixtyFiguresChangedForConnected = true;", caps, StringComparison.Ordinal);
        Assert.Contains("_rig.ReevaluateTransmitHolds(", caps, StringComparison.Ordinal);
    }
}
