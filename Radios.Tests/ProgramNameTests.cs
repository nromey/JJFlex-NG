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
        private const string Full = "JJ Flexible Radio Access";

        /// <summary>
        /// Every way the name has been written, in any case, for a scan to
        /// compare with "JJ Flexible". It passes over what is not the program's
        /// name: code names that go on (JJFlexWpf, JJFLEX_CONFIG_DIR), file names
        /// (jjflexible.exe) and our own links (jjflex-help:, jjflex://whats-new,
        /// jjflex:close), which have no space after the colon.
        /// </summary>
        private static readonly Regex Name = new(
            @"\b(?!(?-i:jjflex:\S))JJ[ -]?Flex(?:ible)?(?:[ -]?Radio(?:[ -]?Access)?|[ -]?Access)?\b(?!\.\w|-\w)",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        /// <summary>What stands before a string that is plainly shown or spoken, on its own line.</summary>
        private static readonly Regex Shown = new(
            @"\b(?:Text|Title|Caption|Content|Header|AccessibleName)\s*=\s*$|\b(?:SetName|Speak|Say)\([^()]*$",
            RegexOptions.CultureInvariant);

        /// <summary>
        /// The only other spellings, file by file and in order, so an allowed file
        /// cannot gain one or change one. The full name is the main window's title,
        /// About, and what other programs are told; the rest are identities.
        /// </summary>
        private static readonly Dictionary<string, string[]> Allowed = new(StringComparer.OrdinalIgnoreCase)
        {
            ["BridgeForm.vb"] = new[] { Full, Full },                       // the main window's title, and its host
            ["Radios/MainWindowTitle.cs"] = new[] { Full },                 // the title with no radio
            ["JJFlexWpf/MainWindow.xaml.cs"] = new[] { Full },              // the title with a slice on it
            ["JJFlexWpf/Dialogs/AboutDialog.xaml"] = new[] { Full },
            ["JJFlexWpf/Dialogs/AboutDialog.xaml.cs"] = new[] { Full, Full, Full },
            ["JJFlexWpf/Resources/AboutGeneral.html"] = new[] { Full, Full },
            ["My Project/AssemblyInfo.vb"] = new[] { Full, Full },          // the file properties Windows shows
            ["globals.vb"] = new[] { Full },                                // ProgramName, given to the radio and SmartLink
            ["Radios/RecordedQsoOggWriter.cs"] = new[] { "JJ Flexible Radio" }, // the encoder's name inside a recorded file
            ["Radios/DiagnosticSnapshot.cs"] = new[] { "JJFlexRadio" },     // the settings folder's name
            ["Radios/ProfileStewardship.cs"] = new[] { "JJFlex" },          // how a restore point on a radio is recognised
            ["JJFlexWpf/Dialogs/FixerDialog.cs"] = new[] { "jjflex" },      // the test page's own script object
            ["JJFlexWpf/KeyboardHookThread.cs"] = new[] { "JJFlex" },       // thread names, from here down
            ["JJPortaudio/JJPortaudio/TxSelfClockedSource.cs"] = new[] { "JJFlex" },
            ["JJTrace/OffAudioDrainer.cs"] = new[] { "JJFlex", "JJFlex" },
            ["Radios/Speech/PacedSpeechDelivery.cs"] = new[] { "JJFlex" },
        };

        /// <summary>The spellings on a line that are not "JJ Flexible". In code, one without a space counts only inside a string that has a space, or one plainly shown or spoken (<see cref="Shown"/>): a folder, a registry key or a mutex is neither.</summary>
        private static IEnumerable<string> OtherSpellings(string line, bool code, bool vb = false)
        {
            foreach (Match m in Name.Matches(line))
            {
                if (m.Value == "JJ Flexible") continue;
                if (code && !m.Value.Contains(' ')
                    && !Regex.Matches(line, vb ? "\"(?:[^\"]|\"\")*\"" : "\"(?:[^\"\\\\]|\\\\.)*\"")
                        .Any(s => s.Index < m.Index && m.Index < s.Index + s.Length
                            && (s.Value.Contains(' ') || Shown.IsMatch(line[..s.Index]))))
                    continue;
                yield return m.Value;
            }
        }

        /// <summary>The scan itself: what it must catch and what it must pass over.</summary>
        [Theory]
        [InlineData("Me.ImportButton.Text = \"Import JJFlexRadio Configuration\"", "JJFlexRadio")]
        [InlineData("Say(\"JJ Flexible Access disconnected\")", "JJ Flexible Access")]
        [InlineData("Say(\"JJ Flex is ready\")", "JJ Flex")]
        [InlineData("Say(\"jj flexible is ready\")", "jj flexible")]
        [InlineData("Say(\"JJ Flex: Ready\")", "JJ Flex")]
        [InlineData("Me.Text = \"JJFlexRadio\"", "JJFlexRadio")]
        [InlineData("AutomationProperties.SetName(button, \"jjflexible\");", "jjflexible")]
        [InlineData("ScreenReaderOutput.Speak(\"JJFlex\");", "JJFlex")]
        [InlineData("Say(\"JJ Flexible: Ready\")", null)]
        [InlineData("Say(\"JJ Flexible is ready\")", null)]
        [InlineData("Say(\"JJ Flexible Home is ready\")", null)]
        [InlineData("Path.Combine(root, \"JJFlexRadio\")", null)]
        [InlineData("Text = Path.Combine(root, \"JJFlexRadio\")", null)]
        [InlineData("Open(\"see jjflex-help:mode and jjflex://whats-new\")", null)]
        [InlineData("Post(\"postMessage('jjflex:close'); return\")", null)]
        [InlineData("Say(\"Run jjflexible.exe again\")", null)]
        [InlineData("Trace(\"set by JJFLEX_CONFIG_DIR in JJFlexWpf.KeyManifest\")", null)]
        public void The_scan_tells_a_name_from_an_identity(string line, string? caught) =>
            Assert.Equal(caught == null ? Array.Empty<string>() : new[] { caught }, OtherSpellings(line, code: true));

        /// <summary>The main window's inner name, which a screen reader can meet after the title, is short (#1606). The title keeps the full name: the list above holds it.</summary>
        [Fact]
        public void The_main_windows_inner_name_is_Main_window() =>
            Assert.Equal(new[] { "Main window" }, Regex.Matches(
                    File.ReadAllText(Path.Combine(IntegrationPassTree.Root, "JJFlexWpf", "MainWindow.xaml")).Split('>')[0],
                    "AutomationProperties\\.Name=\"([^\"]*)\"").Select(m => m.Groups[1].Value));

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
                    if (OtherSpellings(lines[i], code: false).Any()) found.Add(Path.GetFileName(file) + " line " + (i + 1));
                }
            }
            Assert.True(shortForm > 50, "Only " + shortForm + " lines name the program, so the search did not work.");
            Assert.True(found.Count == 0, found.Count + " entries say the full or the retired name:\n" + string.Join("\n", found));
        }

        [Fact]
        public void Source_says_another_name_only_where_the_list_allows_it()
        {
            var found = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var lineOf = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            var source = IntegrationPassTree.AuthoredSource
                .Concat(IntegrationPassTree.AllFiles.Where(f => f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)
                    || Relative(f) == "Welcome.txt"))
                .Append(Path.Combine(IntegrationPassTree.Root, "JJFlexWpf", "Resources", "AboutGeneral.html"))
                .Where(f => !Relative(f).Split('/')[0].EndsWith("Tests", StringComparison.Ordinal))
                .ToArray();
            foreach (string file in source)
            {
                string rel = Relative(file);
                bool vb = file.EndsWith(".vb", StringComparison.OrdinalIgnoreCase);
                bool code = vb || file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
                // A comment keeps its line breaks, so the numbers below stay true.
                string text = Regex.Replace(File.ReadAllText(file), "<!--.*?-->", m => new string('\n', m.Value.Count(c => c == '\n')), RegexOptions.Singleline);
                string[] lines = text.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].TrimStart();
                    if (code && (line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("*", StringComparison.Ordinal)
                        || vb && line.StartsWith("'", StringComparison.Ordinal))) continue;
                    foreach (string name in OtherSpellings(line, code, vb))
                    {
                        if (!found.TryGetValue(rel, out var names)) { found[rel] = names = new List<string>(); lineOf[rel] = new List<int>(); }
                        names.Add(name);
                        lineOf[rel].Add(i + 1);
                    }
                }
            }

            var wrong = found.Where(f => !Allowed.TryGetValue(f.Key, out string[]? may) || !may.SequenceEqual(f.Value))
                .Select(f => f.Key + ": " + string.Join(", ", f.Value.Zip(lineOf[f.Key], (n, at) => "\"" + n + "\" on line " + at)))
                .Concat(Allowed.Keys.Where(k => !found.ContainsKey(k)).Select(k => k + ": the name allowed there is gone"))
                .OrderBy(s => s, StringComparer.Ordinal).ToList();
            Assert.True(wrong.Count == 0, wrong.Count + " files name the program in a way the list does not allow. Words a person reads say \"JJ Flexible\":\n" + string.Join("\n", wrong));
        }
    }
}
