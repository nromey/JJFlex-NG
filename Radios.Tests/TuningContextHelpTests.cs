using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// The Ctrl+F1 answer for the Frequency field (#184), proven as pure
    /// lookup and assembly — no window is ever constructed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The key rows come from KeyInventory SOURCE on every run</b>, in the
    /// LeaderLayerConsistencyTests family, because Radios.Tests cannot load
    /// the WPF assembly and because the thing being verified is literal text
    /// people wrote. The composed strings asserted here are therefore the
    /// strings the shipping build assembles from the same table — if an
    /// inventory row changes, these tests fail and the change is made
    /// consciously, in one place, with the spoken result read back.
    /// </para>
    /// <para>
    /// <b>The exact-string assertions are the review surface.</b> Everything
    /// in them is read aloud to an operator who is already lost; a failing
    /// diff here is a wording change Noel has not heard yet.
    /// </para>
    /// </remarks>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class TuningContextHelpTests : IDisposable
    {
        private readonly RadioConfigStaticsScope _scope = new(nameof(TuningContextHelpTests));

        public TuningContextHelpTests()
        {
            Lexicon.Load(Lexicon.Partitions);
        }

        public void Dispose() => _scope.Dispose();

        // ────────────────────────────────────────────────────────────────
        //  Reading the inventory out of source
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// Matches the four-string FixedKeyEntry constructor rows:
        /// new("context", "label", "key", "description", ...).
        /// </summary>
        private static readonly Regex RowPattern = new(
            "new\\(\\s*\"(?<ctx>[^\"]+)\"\\s*,\\s*\"(?<label>[^\"]+)\"\\s*,\\s*\"(?<key>[^\"]+)\"\\s*,\\s*\\n?\\s*\"(?<desc>[^\"]+)\"",
            RegexOptions.Compiled | RegexOptions.Singleline);

        private static List<(string Key, string Description)> RowsFor(string context)
        {
            string source = ReadSource(Path.Combine("JJFlexWpf", "KeyInventory.cs"));
            return RowPattern.Matches(source)
                .Where(m => m.Groups["ctx"].Value == context)
                .Select(m => (m.Groups["key"].Value, m.Groups["desc"].Value))
                .ToList();
        }

        [Fact]
        public void The_row_parser_reads_a_known_sample()
        {
            // Positive control: a negative result from RowsFor also claims the
            // parser would have SEEN a row, so first make it find one we wrote.
            var rows = RowPattern.Matches(
                "new(\"Freq.Test\", \"Test field\", \"Up / Down\",\n" +
                "    \"Tune by something\",\n" +
                "    new[] { \"tune\" }),")
                .Select(m => (m.Groups["ctx"].Value, m.Groups["key"].Value, m.Groups["desc"].Value))
                .ToList();
            Assert.Single(rows);
            Assert.Equal(("Freq.Test", "Up / Down", "Tune by something"), rows[0]);
        }

        // The Classic and Modern maps were two contexts, nine rows each, and
        // these tests pinned each map's own shape. Both went with the tuning
        // modes (#1430, ruled 2026-12-16): one Frequency context, Classic's
        // digit keys with Modern's step keys for everyone (design 4.2). The
        // tests that pinned a mode's map are rewritten to the one map below,
        // on purpose; the rows Step 3 and Step 5 change (Plus, Minus) are
        // still here because those steps have not run yet.

        [Fact]
        public void The_one_frequency_map_holds_its_eighteen_rows()
        {
            var rows = RowsFor("Freq");
            // Eighteen since #1429: Enter, Escape, period and comma doing nothing,
            // Delete and Backspace.
            Assert.Equal(18, rows.Count);
            Assert.Equal("Up / Down", rows[0].Key);
            Assert.Empty(RowsFor("Freq.Classic"));
            Assert.Empty(RowsFor("Freq.Modern"));
        }

        /// <summary>
        /// Plain Up and Down tune by the digit under the cursor, and the
        /// horizontal pairs size the two steps (#302). Both halves survive the
        /// merge: the digit keys are Classic's, the sizing keys Modern's, and
        /// a map that lost either half would teach an operator that the step
        /// sizes are a Settings trip again.
        /// </summary>
        [Fact]
        public void The_one_map_teaches_the_digit_and_the_two_steps()
        {
            var rows = RowsFor("Freq");

            Assert.Contains(rows, r => r.Key == "Up / Down"
                && r.Description == "Tune by the digit under the cursor");
            Assert.Contains(rows, r => r.Key == "Alt+Left / Alt+Right"
                && r.Description == "Make your coarse step smaller or larger");
            Assert.Contains(rows, r => r.Key == "Shift+Left / Shift+Right"
                && r.Description == "Make your fine step smaller or larger");
            Assert.Contains(rows, r => r.Key == "S"
                && r.Description == "Choose both step sizes from a list");
            Assert.Contains(rows, r => r.Key == "Shift+S");
            Assert.Contains(rows, r => r.Key == "K");
            Assert.Contains(rows, r => r.Key == "T");
            // Modern's plain-arrow coarse rows must not come back: plain Up and
            // Down are the digit now, and Ctrl and Shift with them tune by the
            // steps everywhere (design 5).
            Assert.DoesNotContain(rows, r => r.Description == "Tune by your coarse step");
            Assert.DoesNotContain(rows, r => r.Key == "Shift+Up / Shift+Down");
        }

        /// <summary>
        /// Bare Left / Right must NOT appear in the field's own rows. It is a
        /// HomeNav row — cursor movement across the whole Home surface — and
        /// the sizing pairs deliberately carry a modifier to leave it alone.
        /// FrequencyContextRows borrows it up front instead.
        /// </summary>
        [Fact]
        public void The_map_leaves_the_bare_cursor_pair_to_home_navigation()
        {
            Assert.DoesNotContain(RowsFor("Freq"), r => r.Key == "Left / Right");
            Assert.Contains(RowsFor("HomeNav"), r => r.Key == "Left / Right");
        }

        [Fact]
        public void The_cursor_movement_row_still_exists_for_the_map_to_borrow()
        {
            // KeyInventory.FrequencyContextRows prepends the HomeNav
            // "Left / Right" row, looked up by its key display. Two things
            // must hold or that lookup silently returns nothing: the row
            // exists, and the method still asks for it.
            var nav = RowsFor("HomeNav");
            Assert.Contains(nav, r => r.Key == "Left / Right");

            string source = ReadSource(Path.Combine("JJFlexWpf", "KeyInventory.cs"));
            Assert.Contains("FrequencyContextRows", source);
            int method = source.IndexOf("FrequencyContextRows", StringComparison.Ordinal);
            Assert.Contains("e.KeyDisplay == \"Left / Right\"",
                source.Substring(method));
        }

        /// <summary>
        /// The rows exactly as MainWindow hands them to the composer: the
        /// cursor-movement row up front, then the field's own. Mirrors
        /// KeyInventory.FrequencyContextRows, whose shape the test above pins
        /// to source.
        /// </summary>
        private static List<(string Key, string Description)> ContextRows()
        {
            var rows = RowsFor("Freq");
            rows.Insert(0, RowsFor("HomeNav").First(r => r.Key == "Left / Right"));
            return rows;
        }

        // ────────────────────────────────────────────────────────────────
        //  The assembled sentences — the review surface
        //
        //  The state sentences are DRAFT (#1430 sweep, 2026-12-17), awaiting
        //  Codex's words: help.tuning.state_chatty and state_terse.
        // ────────────────────────────────────────────────────────────────

        [Fact]
        public void At_chatty_it_reads_the_cursor_and_both_steps_then_the_map()
        {
            string text = TuningContextHelp.ComposeFrequencyField(
                chatty: true, coarseStep: "5 kilohertz", fineStep: "100 hertz",
                cursorStepName: "1 kilohertz", liveKeys: ContextRows());

            Assert.Equal(
                "Your cursor is on the 1 kilohertz digit. Coarse step 5 kilohertz, fine step 100 hertz. " +
                "Left / Right, Move one character at a time across the fields. " +
                "Up / Down, Tune by the digit under the cursor. " +
                "U / D, Tune up or down (same as Up and Down). " +
                "Alt+Left / Alt+Right, Make your coarse step smaller or larger. " +
                "Shift+Left / Shift+Right, Make your fine step smaller or larger. " +
                "Digits, Type over the digit under the cursor; the change applies after a pause or on Enter. " +
                "Enter, Apply a typed change now. " +
                "Escape, Cancel a typed change. " +
                "Period / Comma, Do nothing on this field. " +
                "Delete, Set the digit under the cursor to zero; press twice quickly to clear the field and type a whole frequency. " +
                "Backspace, Set the digit to the left of the cursor to zero and move onto it. " +
                "K, Round to the nearest kilohertz. " +
                "Plus / Minus, Turn amounts on, adding or subtracting: digits then tune by that many of the place under the cursor. " +
                "Shift+Minus, Underscore: turn amounts off (so does 0 typed as an amount's first digit). " +
                "F, Speak the current frequency (with a split, choose which slice in Settings, Verbosity and notifications settings, F reads). " +
                "S, Choose both step sizes from a list. " +
                "Shift+S, Speak the coarse and fine step sizes. " +
                "P, Toggle split on or off. " +
                "T, Toggle showing the transmit frequency. " +
                "Press Shift slash for every key on this field.",
                text);
        }

        [Fact]
        public void At_terse_it_keeps_the_whole_map_and_trims_only_ceremony()
        {
            string text = TuningContextHelp.ComposeFrequencyField(
                chatty: false, coarseStep: "5 kilohertz", fineStep: "100 hertz",
                cursorStepName: "1 kilohertz", liveKeys: ContextRows());

            Assert.Equal(
                "Cursor on the 1 kilohertz digit. Coarse 5 kilohertz, fine 100 hertz. " +
                "Left / Right, Move one character at a time across the fields. " +
                "Up / Down, Tune by the digit under the cursor. " +
                "U / D, Tune up or down (same as Up and Down). " +
                "Alt+Left / Alt+Right, Make your coarse step smaller or larger. " +
                "Shift+Left / Shift+Right, Make your fine step smaller or larger. " +
                "Digits, Type over the digit under the cursor; the change applies after a pause or on Enter. " +
                "Enter, Apply a typed change now. " +
                "Escape, Cancel a typed change. " +
                "Period / Comma, Do nothing on this field. " +
                "Delete, Set the digit under the cursor to zero; press twice quickly to clear the field and type a whole frequency. " +
                "Backspace, Set the digit to the left of the cursor to zero and move onto it. " +
                "K, Round to the nearest kilohertz. " +
                "Plus / Minus, Turn amounts on, adding or subtracting: digits then tune by that many of the place under the cursor. " +
                "Shift+Minus, Underscore: turn amounts off (so does 0 typed as an amount's first digit). " +
                "F, Speak the current frequency (with a split, choose which slice in Settings, Verbosity and notifications settings, F reads). " +
                "S, Choose both step sizes from a list. " +
                "Shift+S, Speak the coarse and fine step sizes. " +
                "P, Toggle split on or off. " +
                "T, Toggle showing the transmit frequency.",
                text);
        }

        [Fact]
        public void No_sentence_names_a_tuning_mode_or_a_switch()
        {
            foreach (bool chatty in new[] { true, false })
            {
                string text = TuningContextHelp.ComposeFrequencyField(
                    chatty: chatty, coarseStep: "5 kilohertz", fineStep: "100 hertz",
                    cursorStepName: "1 kilohertz", liveKeys: ContextRows());
                Assert.DoesNotContain("Classic", text, StringComparison.Ordinal);
                Assert.DoesNotContain("Modern", text, StringComparison.Ordinal);
                Assert.DoesNotContain("tuning mode", text, StringComparison.Ordinal);
                Assert.DoesNotContain("Ctrl+Shift+M", text, StringComparison.Ordinal);
            }
        }

        // ────────────────────────────────────────────────────────────────
        //  Degraded inputs must degrade to true sentences
        // ────────────────────────────────────────────────────────────────

        [Fact]
        public void A_missing_cursor_name_still_says_both_steps_without_a_hole()
        {
            string text = TuningContextHelp.ComposeFrequencyField(
                chatty: true, coarseStep: "5 kilohertz", fineStep: "100 hertz",
                cursorStepName: null, liveKeys: ContextRows());

            Assert.StartsWith("Coarse step 5 kilohertz, fine step 100 hertz. Left / Right,", text);
            Assert.DoesNotContain("{digit}", text);
        }

        // ────────────────────────────────────────────────────────────────
        //  The doc stays in agreement (#274's promise)
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// Every inventory row of the two Frequency maps must be visible in
        /// its KeyboardReference.md section. The Modern map has drifted from
        /// its spoken copy once already (#274, the deleted 'C' key taught for
        /// five sprints); context help now composes from the inventory at
        /// runtime, and this pin makes the remaining hand-written rendering —
        /// the doc — fail a build instead of failing an operator.
        /// </summary>
        // ONE map since #1430, but the doc still has its two sections, one
        // per tuning mode, until Codex writes the Frequency field's page for
        // the one model (Claude does not write help prose). Until then every
        // row of the one map must be visible in the Frequency sections taken
        // together; the test names the heading prefix, so it keeps working
        // when the two become one.
        [Fact]
        public void The_keyboard_reference_shows_every_row_of_the_live_map()
        {
            const string context = "Freq";
            const string headingPrefix = "## JJ Flexible Home — Frequency Field Keys";
            string doc = HelpPages.Read("KeyboardReference.md");
            var sections = new List<string>();
            int start = doc.IndexOf(headingPrefix, StringComparison.Ordinal);
            while (start >= 0)
            {
                int end = doc.IndexOf("\n## ", start + headingPrefix.Length, StringComparison.Ordinal);
                sections.Add(end < 0 ? doc.Substring(start) : doc.Substring(start, end - start));
                start = end < 0 ? -1 : doc.IndexOf(headingPrefix, end, StringComparison.Ordinal);
            }
            Assert.True(sections.Count > 0, "section heading not found: " + headingPrefix);
            string section = Normalize(string.Join("\n", sections));

            foreach (var (key, description) in RowsFor(context))
            {
                Assert.True(
                    ContainsAnyFragment(section, description),
                    $"the doc section for {context} does not mention the action of '{key}' " +
                    $"(\"{description}\") — update KeyboardReference.md or the inventory, " +
                    "whichever is now wrong");
                foreach (string token in key.Split('/', StringSplitOptions.TrimEntries))
                {
                    Assert.True(section.Contains(Normalize(token), StringComparison.Ordinal),
                        $"the doc section for {context} does not mention the key '{token}'");
                }
            }
        }

        /// <summary>
        /// True when the section carries the description, one of its
        /// parenthesized asides, or its first or last four words — enough
        /// slack for the doc's fuller phrasings ("Tune up by your coarse
        /// step") without letting a genuinely absent action pass.
        /// </summary>
        private static bool ContainsAnyFragment(string normalizedSection, string description)
        {
            var candidates = new List<string> { description };
            foreach (Match m in Regex.Matches(description, "\\(([^)]+)\\)"))
                candidates.Add(m.Groups[1].Value);
            string bare = Regex.Replace(description, "\\([^)]*\\)", " ");
            var words = bare.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 4)
            {
                candidates.Add(string.Join(' ', words.Take(4)));
                candidates.Add(string.Join(' ', words.Skip(words.Length - 4)));
            }
            return candidates.Any(c =>
                normalizedSection.Contains(Normalize(c), StringComparison.Ordinal));
        }

        /// <summary>Lowercase, "+" spelled out, punctuation gone, spaces collapsed.</summary>
        private static string Normalize(string text)
        {
            string t = text.ToLowerInvariant().Replace("+", " plus ");
            t = Regex.Replace(t, "[^a-z0-9 ]", " ");
            return Regex.Replace(t, "\\s+", " ").Trim();
        }

        // ────────────────────────────────────────────────────────────────
        //  Plumbing
        // ────────────────────────────────────────────────────────────────

        private static string ReadSource(string relative)
        {
            string path = Path.Combine(RepoRoot(), relative);
            Assert.True(File.Exists(path), "source not found: " + path);
            return File.ReadAllText(path);
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) return dir.FullName;
                dir = dir.Parent;
            }
            return AppContext.BaseDirectory;
        }
    }
}
