using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1535: no two controls on one Settings tab share an access key. The Audio
    /// tab had Alt+D twice, on "Audio Devices..." and on the noise group's "Move
    /// down", so the letter only moved focus between them and pressed neither.
    /// OK, Apply and Cancel sit under every tab and take their letters on all of
    /// them. Read from source: the dialog is a window, and a window is not built
    /// on a live desk.
    /// </summary>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class SettingsTabAccessKeyTests
    {
        /// <summary>
        /// Clashes known and left alone, in the words the test reports them. #1535
        /// was ruled for Move down only; fixing one of these means deleting its line.
        /// </summary>
        private static readonly string[] Known =
        {
            "Audio Alt+O: \"_OK\" and \"Favourites in _order:\"",
            "Network Alt+L: \"App_ly to radio\" and \"Forget what has been _learned...\"",
        };

        private static string Dialogs => Path.Combine(FieldKeyMapScan.RepoRoot(), "JJFlexWpf", "Dialogs");

        private static string Markup(string path) =>
            Regex.Replace(File.ReadAllText(path), "<!--.*?-->", "", RegexOptions.Singleline);

        /// <summary>Every label with an access key, by the tab it is on. "" is the window's own buttons.</summary>
        private static Dictionary<string, List<string>> Labels()
        {
            var tabs = new Dictionary<string, List<string>> { [""] = new() };
            string xaml = Markup(Path.Combine(Dialogs, "SettingsDialog.xaml"));
            // A control of ours stands on the tab with its own labels, so read it in place.
            xaml = Regex.Replace(xaml, "<controls:(\\w+)", m =>
            {
                string own = Path.Combine(Dialogs, "..", "Controls", m.Groups[1].Value + ".xaml");
                return File.Exists(own) ? Markup(own) + m.Value : m.Value;
            });
            var marks = Regex.Matches(xaml,
                "<TabItem\\s+Header=\"(?<tab>[^\"]+)\"|(?<end></TabItem>)|\\b(?:Content|Header)=\"(?<label>[^\"{]*)\"");
            string at = "";
            foreach (Match m in marks)
            {
                if (m.Groups["tab"].Success) tabs[at = m.Groups["tab"].Value] = new();
                else if (m.Groups["end"].Success) at = "";
                else Add(tabs, at, System.Net.WebUtility.HtmlDecode(m.Groups["label"].Value));
            }
            // Labels the code gives its controls, from the Lexicon. The answers of
            // a question box are that box's own; anything else has to be placed here.
            foreach (string file in Directory.GetFiles(Dialogs, "SettingsDialog*.cs").Append(Path.Combine(Dialogs, "SystemWideKeysPanel.cs")))
            {
                string code = File.ReadAllText(file);
                int advanced = code.IndexOf("private void InitializeAdvancedTab()", StringComparison.Ordinal);
                foreach (Match m in Regex.Matches(code, "\"([a-z0-9_]+(?:\\.[a-z0-9_]+)+)\""))
                {
                    string key = m.Groups[1].Value;
                    if (!Lexicon.Contains(key) || ConfirmDialogAccessKeyTests.AccessKey(Lexicon.Get(key)) == null) continue;
                    if (Regex.IsMatch(key, "_(yes|no)$")) continue;
                    Assert.True(Path.GetFileName(file) == "SettingsDialog.Noise.cs",
                        key + " in " + Path.GetFileName(file) + " has an access key: say here which tab it is on");
                    Add(tabs, m.Index < advanced ? "Audio" : Lexicon.Get("audio.noise_advanced.tab"), Lexicon.Get(key));
                }
            }
            return tabs;
        }

        private static void Add(Dictionary<string, List<string>> tabs, string tab, string label)
        {
            if (ConfirmDialogAccessKeyTests.AccessKey(label) == null) return;
            if (!tabs.TryGetValue(tab, out var list)) tabs[tab] = list = new();
            list.Add(label);
        }

        [Fact]
        public void No_two_controls_on_one_settings_tab_share_an_access_key()
        {
            var tabs = Labels();
            Assert.Equal(new[] { "_OK", "_Apply", "_Cancel" }, tabs[""]);
            var clashes = tabs.Where(t => t.Key != "")
                .SelectMany(t => tabs[""].Concat(t.Value).GroupBy(ConfirmDialogAccessKeyTests.AccessKey).Where(g => g.Count() > 1)
                    .Select(g => t.Key + " Alt+" + g.Key + ": " + string.Join(" and ", g.Select(l => "\"" + l + "\""))))
                .ToArray();
            Assert.Equal(Known, clashes);
        }

        /// <summary>The scan sees both halves: a label from the XAML and one the code builds, each on its tab.</summary>
        [Fact]
        public void The_scan_reads_the_labels_it_claims_to_read()
        {
            var tabs = Labels();
            Assert.Contains("Audio _Devices...", tabs["Audio"]);
            Assert.Contains(Lexicon.Get("audio.noise_settings.move_down_button"), tabs["Audio"]);
            Assert.Contains("Test _network", tabs["Network"]);
            Assert.Contains("App_ly to radio", tabs["Network"]);   // inside StaticIpControl
            Assert.Contains("_Return to defaults", tabs["Advanced"]);
        }
    }
}
