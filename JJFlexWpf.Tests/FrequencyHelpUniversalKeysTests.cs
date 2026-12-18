using System;
using System.IO;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Ctrl+F1 on Home's Frequency field composes its own answer around the live
/// tuning map, and until the 2026-12-12 words repair it named only the field's
/// own rows, so the slice volume and pan chords every other Home help answer
/// lists were missing there (then in Classic and in Modern, one field since
/// #1430). These read the composed
/// answer itself, with the '?' answer on the same field as the positive
/// control. No window is built.
/// </summary>
public sealed class FrequencyHelpUniversalKeysTests
{
    public FrequencyHelpUniversalKeysTests() => Lexicon.Load(Lexicon.Partitions);

    private static readonly string[] Chords = { "Ctrl+Shift+Up", "Ctrl+Shift+Down", "Ctrl+Shift+Left", "Ctrl+Shift+Right" };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ctrl_F1_on_Frequency_names_the_slice_volume_and_pan_chords(bool chatty)
    {
        NoiseReductionPerChannelTests.AssertWindowless();

        // Positive control: the '?' answer on the same field already names them.
        string question = KeyInventory.SpeakTextFor("Freq", "Frequency");
        foreach (string chord in Chords)
            Assert.Contains(chord, question, StringComparison.Ordinal);

        string answer = MainWindow.ComposeFrequencyFieldHelp(chatty, 5000, 100, "hundreds");
        foreach (string chord in Chords)
            Assert.Contains(chord, answer, StringComparison.Ordinal);
        Assert.Contains(KeyInventory.AnywhereInHomeText("Freq"), answer, StringComparison.Ordinal);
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
        Assert.Contains("return ComposeFrequencyFieldHelp(chatty, coarseHz, fineHz,",
            src.Substring(method, end - method), StringComparison.Ordinal);
    }

    /// <summary>
    /// #1429 step 8, the keyboard audit: on the Frequency field Shift+S was
    /// said twice (its own row, then the universal one) and Period and Comma
    /// said two meanings, "do nothing" and the universal slice keys. A field's
    /// own row now replaces the universal row for the same key in all three of
    /// its lists, and the other fields keep every universal row they do not
    /// name themselves.
    /// </summary>
    [Fact]
    public void A_field_s_own_key_is_said_once_and_with_its_own_meaning()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        static int Count(string text, string part)
        {
            int n = 0;
            for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0;
                 at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal)) n++;
            return n;
        }

        string question = KeyInventory.SpeakTextFor("Freq", "Frequency");
        string answer = MainWindow.ComposeFrequencyFieldHelp(false, 5000, 100, "hundreds");
        var items = KeyInventory.HelpItemsFor("Freq");
        foreach (string text in new[] { question, answer })
        {
            Assert.Equal(1, Count(text, "Speak the coarse and fine step sizes"));
            Assert.DoesNotContain("Create a new slice", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Release the current slice", text, StringComparison.Ordinal);
            Assert.Contains("Do nothing on this field", text, StringComparison.Ordinal);
        }
        Assert.Single(items, i => i.description == "Speak the coarse and fine step sizes");
        Assert.DoesNotContain(items, i => i.description.StartsWith("Create a new slice", StringComparison.Ordinal));

        // Positive control: a field that names none of these keeps them all.
        string mode = KeyInventory.SpeakTextFor("Mode", "Mode");
        Assert.Contains("Create a new slice", mode, StringComparison.Ordinal);
        Assert.Contains("Release the current slice", mode, StringComparison.Ordinal);
        Assert.Equal(1, Count(mode, "Speak the coarse and fine step sizes"));
        Assert.Equal(KeyInventory.AnywhereInHomeText(), KeyInventory.AnywhereInHomeText("Mode"));
        // And the RIT field's = is its own (copy RIT to XIT), not transceive.
        Assert.DoesNotContain("Transceive", KeyInventory.SpeakTextFor("RIT", "RIT"), StringComparison.Ordinal);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }
}
