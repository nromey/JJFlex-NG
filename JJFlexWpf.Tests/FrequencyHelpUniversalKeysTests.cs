using System;
using System.IO;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Ctrl+F1 on Home's Frequency field composes its own answer around the live
/// tuning map, and until the 2026-12-12 words repair it named only the field's
/// own rows, so the slice volume and pan chords every other Home help answer
/// lists were missing there, in Classic and in Modern. These read the composed
/// answer itself, with the '?' answer on the same field as the positive
/// control. No window is built.
/// </summary>
public sealed class FrequencyHelpUniversalKeysTests
{
    public FrequencyHelpUniversalKeysTests() => Lexicon.Load(Lexicon.Partitions);

    private static readonly string[] Chords = { "Ctrl+Shift+Up", "Ctrl+Shift+Down", "Ctrl+Shift+Left", "Ctrl+Shift+Right" };

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Ctrl_F1_on_Frequency_names_the_slice_volume_and_pan_chords(bool modern, bool chatty)
    {
        NoiseReductionPerChannelTests.AssertWindowless();

        // Positive control: the '?' answer on the same field already names them.
        string question = KeyInventory.SpeakTextFor("Freq", "Frequency", modern);
        foreach (string chord in Chords)
            Assert.Contains(chord, question, StringComparison.Ordinal);

        string answer = MainWindow.ComposeFrequencyFieldHelp(modern, chatty, null, 5000, 100,
            modern ? null : "hundreds");
        foreach (string chord in Chords)
            Assert.Contains(chord, answer, StringComparison.Ordinal);
        Assert.Contains(KeyInventory.AnywhereInHomeText(), answer, StringComparison.Ordinal);
    }

    /// <summary>
    /// The live Ctrl+F1 path hands the Frequency field to that composer, so the
    /// answer tested above is the one the key speaks.
    /// </summary>
    [Fact]
    public void The_live_Frequency_answer_is_the_composed_one()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "MainWindow.xaml.cs"));
        int method = src.IndexOf("private string? ComposeFreqOutContextHelp()", StringComparison.Ordinal);
        Assert.True(method >= 0);
        int end = src.IndexOf("internal static string ComposeFrequencyFieldHelp(", method, StringComparison.Ordinal);
        Assert.True(end > method);
        Assert.Contains("return ComposeFrequencyFieldHelp(modern, chatty, switchDisplay, coarseHz, fineHz,",
            src.Substring(method, end - method), StringComparison.Ordinal);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }
}
