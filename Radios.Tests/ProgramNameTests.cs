#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// One name (#851, ruled by Noel 2026-12-27 11:55): "JJ Flexible Radio
    /// Access" on the main window's title, in the installer and in About;
    /// "JJ Flexible" everywhere else, speech included; no third form.
    /// </summary>
    /// <remarks>
    /// Reads the shipped word files and our own source as text. A comment may
    /// say either name; a string or a label may not. The installer, the help
    /// pages, the changelog and the README are not read here.
    /// </remarks>
    public class ProgramNameTests
    {
        /// <summary>The full name, the retired middle name, and the full name cut short. "JJ Flexible Home" and "JJ Flexible" alone do not match.</summary>
        private static readonly Regex LongerThanJJFlexible = new(@"JJ Flexible (Radio|Access)\b", RegexOptions.CultureInvariant);

        /// <summary>Where the full name belongs, or where it is an identity another program reads. Each with its reason; no entry of the word files is among them.</summary>
        private static readonly Dictionary<string, string> FullNameBelongs = new(StringComparer.OrdinalIgnoreCase)
        {
            ["BridgeForm.vb"] = "the main window's title, and the name of the host that fills it",
            ["Radios/MainWindowTitle.cs"] = "the main window's title with no radio",
            ["JJFlexWpf/MainWindow.xaml.cs"] = "the main window's title with a slice on it",
            ["JJFlexWpf/MainWindow.xaml"] = "the main window's own name",
            ["JJFlexWpf/Dialogs/AboutDialog.xaml"] = "About",
            ["JJFlexWpf/Dialogs/AboutDialog.xaml.cs"] = "About",
            ["My Project/AssemblyInfo.vb"] = "the file properties Windows shows",
            ["globals.vb"] = "ProgramName, which the radio and SmartLink are given",
            ["Radios/RecordedQsoOggWriter.cs"] = "the encoder's name inside a recorded file, which is file data",
        };

        /// <summary>How many lines of each may carry it, so a sentence added to one of these files is still caught.</summary>
        private static readonly Dictionary<string, int> LinesAllowed = new(StringComparer.OrdinalIgnoreCase)
        {
            ["BridgeForm.vb"] = 2,
            ["Radios/MainWindowTitle.cs"] = 1,
            ["JJFlexWpf/MainWindow.xaml.cs"] = 1,
            ["JJFlexWpf/MainWindow.xaml"] = 1,
            ["JJFlexWpf/Dialogs/AboutDialog.xaml"] = 1,
            ["JJFlexWpf/Dialogs/AboutDialog.xaml.cs"] = 3,
            ["My Project/AssemblyInfo.vb"] = 2,
            ["globals.vb"] = 1,
            ["Radios/RecordedQsoOggWriter.cs"] = 1,
        };

        private static string Relative(string file) => Path.GetRelativePath(IntegrationPassTree.Root, file).Replace('\\', '/');

        [Fact]
        public void No_entry_of_the_word_files_says_more_than_JJ_Flexible()
        {
            string[] files = Directory.GetFiles(Path.Combine(IntegrationPassTree.Root, "Radios", "Lexicon"), "*.json");
            Assert.True(files.Length >= 8, "Only " + files.Length + " word files were found.");
            var found = new List<string>();
            int shortForm = 0;
            foreach (string file in files)
            {
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].Contains("JJ Flexible", StringComparison.Ordinal)) shortForm++;
                    if (LongerThanJJFlexible.IsMatch(lines[i])) found.Add(Path.GetFileName(file) + " line " + (i + 1));
                }
            }
            Assert.True(shortForm > 50, "Only " + shortForm + " lines name the program, so the search did not work.");
            Assert.True(found.Count == 0, found.Count + " entries say the full or the retired name:\n" + string.Join("\n", found));
        }

        [Fact]
        public void Source_says_the_full_name_only_in_the_title_and_About()
        {
            var found = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            var source = IntegrationPassTree.AuthoredSource
                .Concat(IntegrationPassTree.AllFiles.Where(f => f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) || Relative(f) == "Welcome.txt"))
                .Where(f => !Relative(f).Split('/')[0].EndsWith("Tests", StringComparison.Ordinal))
                .ToArray();
            foreach (string file in source)
            {
                string rel = Relative(file);
                // A comment keeps its line breaks, so the numbers below stay true.
                string text = Regex.Replace(File.ReadAllText(file), "<!--.*?-->", m => new string('\n', m.Value.Count(c => c == '\n')), RegexOptions.Singleline);
                string[] lines = text.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].TrimStart();
                    bool comment = line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("*", StringComparison.Ordinal)
                        || file.EndsWith(".vb", StringComparison.OrdinalIgnoreCase) && line.StartsWith("'", StringComparison.Ordinal);
                    if (comment || !LongerThanJJFlexible.IsMatch(line)) continue;
                    if (!found.TryGetValue(rel, out var at)) found[rel] = at = new List<int>();
                    at.Add(i + 1);
                }
            }

            // The control: the title is one hit nobody may take away.
            Assert.True(found.ContainsKey("Radios/MainWindowTitle.cs"), "The search did not find the main window's title.");
            var wrong = found.Where(f => !FullNameBelongs.ContainsKey(f.Key) || f.Value.Count != LinesAllowed[f.Key])
                .Select(f => f.Key + " line " + string.Join(", ", f.Value)).OrderBy(s => s, StringComparer.Ordinal).ToList();
            Assert.True(wrong.Count == 0, wrong.Count + " files say the full or the retired name where \"JJ Flexible\" belongs:\n" + string.Join("\n", wrong));
            Assert.Equal(LinesAllowed.Keys.OrderBy(k => k, StringComparer.Ordinal), found.Keys.OrderBy(k => k, StringComparer.Ordinal));
        }
    }
}
