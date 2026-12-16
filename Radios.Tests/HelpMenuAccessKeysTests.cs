using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1428, ruled by Noel 2026-12-16: in the Help menu About opens with A
    /// and Key Assignments with K, each item's own first letter, and no two
    /// items share an access key. Read from the menu's source, because the
    /// native menu is built only inside a running window.
    /// </summary>
    public sealed class HelpMenuAccessKeysTests
    {
        private static string HelpPopup()
        {
            string? dir = AppContext.BaseDirectory;
            while (dir != null && !File.Exists(Path.Combine(dir, "JJFlexRadio.sln"))) dir = Path.GetDirectoryName(dir);
            Assert.True(dir != null, "repository root not found above " + AppContext.BaseDirectory);
            string src = File.ReadAllText(Path.Combine(dir!, "JJFlexWpf", "NativeMenuBar.cs"));
            return SourceMember.CSharp(src, "private void BuildHelpPopup(IntPtr bar)");
        }

        /// <summary>The label of every item the Help menu adds, in order.</summary>
        private static string[] Labels() =>
            Regex.Matches(HelpPopup(), @"AddWired\(help,\s*""(?<label>[^""]+)""")
                .Select(m => m.Groups["label"].Value.Split('\t')[0])
                .ToArray();

        private static char AccessKey(string label)
        {
            int at = label.IndexOf('&');
            Assert.True(at >= 0 && at + 1 < label.Length, "no access key on Help item \"" + label + "\"");
            return char.ToUpperInvariant(label[at + 1]);
        }

        [Fact]
        public void About_and_Key_Assignments_take_their_own_first_letters()
        {
            string[] labels = Labels();
            Assert.Contains("&About", labels);
            Assert.Contains("&Key Assignments", labels);
        }

        [Fact]
        public void Every_Help_item_has_an_access_key_and_none_is_shared()
        {
            string[] labels = Labels();
            Assert.True(labels.Length >= 6, "the Help menu's items were not read: " + string.Join(", ", labels));   // control
            var keys = labels.Select(AccessKey).ToArray();
            var shared = keys.GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key).ToArray();
            Assert.True(shared.Length == 0, "Help items share an access key: " + string.Join(", ", shared)
                + " (" + string.Join(", ", labels) + ")");
        }
    }
}
