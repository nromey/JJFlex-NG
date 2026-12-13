#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1383: every changelog piece carries front matter naming the tasks it
    /// describes and the settings, keys and spoken lines it names, and every
    /// one of those names still exists in the code. A recorded default that no
    /// longer matches the code fails until the piece is re-confirmed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Why: on 2026-12-11 a tester list drafted from these pieces carried a pan
    /// line older than the ruling that reversed it, two lines copied from a
    /// mistaken commit title, and two that overstated. Nothing connected a piece
    /// to what it described, so nothing could notice when that moved.
    /// </para>
    /// <para>
    /// The half of the check that needs JJFlexWpf loaded, the defaults of
    /// settings owned by a JJFlexWpf type, is
    /// <c>JJFlexWpf.Tests/ChangelogPieceDefaultsTests</c>. Here, such a setting
    /// is checked to exist by parsing JJFlexWpf's source as syntax; its default
    /// is read there.
    /// </para>
    /// </remarks>
    public sealed class ChangelogPieceFrontMatterTests
    {
        private static readonly Lazy<List<ChangelogPiece>> Corpus =
            new(() => ChangelogPieces.LoadAll(FlexBasePartials.RepoRoot()));

        private static readonly Lazy<HashSet<string>> LexiconKeys =
            new(() => new HashSet<string>(LexiconBaseline.AllShipped().Keys, StringComparer.Ordinal));

        private static readonly Lazy<HashSet<System.Windows.Forms.Keys>> LeaderChords =
            new(() => LeaderSourceScan.RealAdvertised(out _));

        private static readonly Lazy<Dictionary<string, HashSet<string>>> WpfTypeProperties =
            new(ReadWpfTypeProperties);

        // ── The corpus ─────────────────────────────────────────────────

        [Fact]
        public void The_reader_finds_exactly_the_pieces_git_knows()
        {
            // Not a count floor: a fold may leave a few pieces or none, and git
            // drops an empty folder. What must hold is that the reader sees every
            // piece git sees and nothing else, so a moved folder, a broken glob or
            // a reader that stops early fails whatever the corpus's size.
            var known = ChangelogPieces.PieceNamesGitKnows(FlexBasePartials.RepoRoot());
            var read = Corpus.Value.Select(p => p.Name).ToList();
            Assert.Equal(known, read);
        }

        [Fact]
        public void Every_piece_opens_with_front_matter_naming_at_least_one_task()
        {
            AssertNone(Corpus.Value.SelectMany(p => p.FormatProblems.Select(x => p.Name + ": " + x)));
        }

        [Fact]
        public void Every_spoken_line_a_piece_names_is_in_the_Lexicon()
        {
            AssertNone(Corpus.Value.SelectMany(SpokenProblems));
        }

        [Fact]
        public void Every_key_a_piece_names_is_a_command_or_a_JJ_key_chord_the_inventory_lists()
        {
            AssertNone(Corpus.Value.SelectMany(KeyProblems));
        }

        [Fact]
        public void Every_setting_a_piece_names_exists_and_a_Radios_setting_keeps_its_recorded_default()
        {
            AssertNone(Corpus.Value.SelectMany(SettingProblems));
        }

        [Fact]
        public void The_drop_window_piece_still_reads_whole_with_its_front_matter()
        {
            // DropWindowClaimsTests reads junkbox-625.md whole; its front matter
            // must not plant a phrase that guard refuses.
            string text = File.ReadAllText(Path.Combine(ChangelogPieces.Folder(FlexBasePartials.RepoRoot()), "junkbox-625.md"));
            Assert.True(ChangelogPieces.Parse("junkbox-625.md", text).HasFrontMatter);
        }

        // ── After a fold: empty, sparse and absent corpora are valid ──

        [Fact]
        public void An_absent_folder_is_an_empty_corpus_with_no_problems()
        {
            string dir = Path.Combine(Path.GetTempPath(), "jjf-1383-absent-" + Guid.NewGuid().ToString("N"));
            Assert.False(Directory.Exists(dir));
            Assert.Empty(ChangelogPieces.LoadFolder(dir));
        }

        [Fact]
        public void An_empty_folder_is_an_empty_corpus_with_no_problems()
        {
            string dir = TempFolder();
            try { Assert.Empty(ChangelogPieces.LoadFolder(dir)); }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void A_sparse_folder_with_no_settings_has_no_problems()
        {
            string dir = TempFolder();
            try
            {
                File.WriteAllText(Path.Combine(dir, "a.md"), "---\ntasks: [1306]\n---\n- Text.\n");
                File.WriteAllText(Path.Combine(dir, "b.md"), "---\ntasks: [1020]\nspoken: [audio.ptt.hold_limit_soon]\n---\n- Text.\n");
                var pieces = ChangelogPieces.LoadFolder(dir);
                Assert.Equal(new[] { "a.md", "b.md" }, pieces.Select(p => p.Name));
                Assert.Empty(AllProblems(pieces));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void The_example_header_in_the_failure_hint_passes_every_check()
        {
            Assert.Contains(ChangelogPieces.ExampleHeader, ChangelogPieces.WhatAPieceNeeds, StringComparison.Ordinal);
            var piece = ChangelogPieces.Parse("example.md", ChangelogPieces.ExampleHeader + "- Text.\n");
            Assert.True(piece.HasFrontMatter);
            Assert.NotEmpty(piece.Tasks);
            Assert.NotEmpty(piece.Settings);
            Assert.NotEmpty(piece.Keys);
            Assert.NotEmpty(piece.Spoken);
            Assert.Empty(AllProblems(new[] { piece }));
        }

        [Fact]
        public void A_trailing_space_after_a_field_value_is_the_same_field()
        {
            var piece = ChangelogPieces.Parse("control.md", "---\ntasks: [1307] \n---\n- Text.\n");
            Assert.Empty(piece.FormatProblems);
            Assert.Equal(new[] { 1307 }, piece.Tasks);
        }

        // ── Positive controls: each kind of fault fails ───────────────

        [Fact]
        public void A_piece_with_no_front_matter_fails_and_the_message_says_what_a_piece_needs()
        {
            var piece = ChangelogPieces.Parse("control.md", "- A line of text.\n");
            Assert.False(piece.HasFrontMatter);
            Assert.Single(piece.FormatProblems);
            Assert.Contains("tasks:", ChangelogPieces.WhatAPieceNeeds, StringComparison.Ordinal);
        }

        [Fact]
        public void A_piece_whose_front_matter_names_no_task_fails()
        {
            var piece = ChangelogPieces.Parse("control.md", "---\nmenus: [\"Radio, Operators\"]\n---\n- A line of text.\n");
            Assert.Contains(piece.FormatProblems, p => p.Contains("names no task", StringComparison.Ordinal));
        }

        [Fact]
        public void A_block_list_fails_because_its_items_read_as_changelog_bullets()
        {
            var piece = ChangelogPieces.Parse("control.md", "---\ntasks:\n  - 1297\n---\n- A line of text.\n");
            Assert.NotEmpty(piece.FormatProblems);
        }

        [Fact]
        public void A_task_number_in_the_text_fails()
        {
            var piece = ChangelogPieces.Parse("control.md", "---\ntasks: [1297]\n---\n- Fixed in #1297.\n");
            Assert.Contains(piece.FormatProblems, p => p.Contains("#1297", StringComparison.Ordinal));
        }

        [Fact]
        public void A_well_formed_piece_has_no_problems()
        {
            var piece = ChangelogPieces.Parse("control.md",
                "---\ntasks: [1297, 1306]\nsettings: [PttConfig.TimeoutSeconds = 180]\nkeys: [\"JJ key, Alt+O\"]\nmenus: [\"Radio, Operators\"]\nconfirmed: 2026-12-12\n---\n- A line of text.\n");
            Assert.Empty(piece.FormatProblems);
            Assert.Equal(new[] { 1297, 1306 }, piece.Tasks);
            Assert.Empty(SettingProblems(piece));
            Assert.Empty(KeyProblems(piece));
        }

        [Fact]
        public void A_spoken_line_missing_from_the_Lexicon_fails()
        {
            string real = LexiconKeys.Value.First();
            var good = ChangelogPieces.Parse("control.md", "---\ntasks: [1]\nspoken: [" + real + "]\n---\n- Text.\n");
            Assert.Empty(SpokenProblems(good));
            var bad = ChangelogPieces.Parse("control.md", "---\ntasks: [1]\nspoken: [settings.no_such_key_1383]\n---\n- Text.\n");
            Assert.Single(SpokenProblems(bad));
        }

        [Fact]
        public void A_missing_command_and_a_missing_JJ_key_chord_each_fail()
        {
            string real = Enum.GetNames(typeof(CommandValues)).Last();
            var good = ChangelogPieces.Parse("control.md", "---\ntasks: [1]\nkeys: [" + real + "]\n---\n- Text.\n");
            Assert.Empty(KeyProblems(good));

            Assert.True(LeaderChordParser.TryParseChord("Ctrl+Alt+Shift+F12", out var unbound));
            Assert.DoesNotContain(unbound, LeaderChords.Value);   // the control needs a chord nobody bound
            var bad = ChangelogPieces.Parse("control.md",
                "---\ntasks: [1]\nkeys: [NoSuchCommand1383, \"JJ key, Ctrl+Alt+Shift+F12\"]\n---\n- Text.\n");
            Assert.Equal(2, KeyProblems(bad).Count());
        }

        [Fact]
        public void A_changed_default_fails_until_the_piece_is_re_confirmed()
        {
            // PttConfig.TimeoutSeconds is 180 in code. A piece that recorded
            // another value stands for a piece written before the default moved.
            var stale = ChangelogPieces.Parse("control.md",
                "---\ntasks: [1]\nsettings: [PttConfig.TimeoutSeconds = 120]\nconfirmed: 2026-11-01\n---\n- Text.\n");
            string problem = Assert.Single(SettingProblems(stale));
            Assert.Contains("defaults to 180 in code", problem, StringComparison.Ordinal);

            var reconfirmed = ChangelogPieces.Parse("control.md",
                "---\ntasks: [1]\nsettings: [PttConfig.TimeoutSeconds = 180]\nconfirmed: 2026-12-12\n---\n- Text.\n");
            Assert.Empty(SettingProblems(reconfirmed));
        }

        [Fact]
        public void A_setting_with_no_confirmed_date_fails()
        {
            var piece = ChangelogPieces.Parse("control.md",
                "---\ntasks: [1]\nsettings: [PttConfig.TimeoutSeconds = 180]\n---\n- Text.\n");
            Assert.Contains(piece.FormatProblems, p => p.Contains("no confirmed:", StringComparison.Ordinal));
        }

        [Fact]
        public void A_setting_whose_owner_or_property_does_not_exist_fails()
        {
            var noType = ChangelogPieces.Parse("control.md",
                "---\ntasks: [1]\nsettings: [NoSuchConfig1383.Thing = true]\nconfirmed: 2026-12-12\n---\n- Text.\n");
            Assert.Single(SettingProblems(noType));
            var noProperty = ChangelogPieces.Parse("control.md",
                "---\ntasks: [1]\nsettings: [PttConfig.NoSuchProperty1383 = true]\nconfirmed: 2026-12-12\n---\n- Text.\n");
            Assert.Single(SettingProblems(noProperty));
            var noWpfProperty = ChangelogPieces.Parse("control.md",
                "---\ntasks: [1]\nsettings: [AudioOutputConfig.NoSuchProperty1383 = true]\nconfirmed: 2026-12-12\n---\n- Text.\n");
            Assert.Single(SettingProblems(noWpfProperty));
            var realWpfProperty = ChangelogPieces.Parse("control.md",
                "---\ntasks: [1]\nsettings: [AudioOutputConfig.RequireCallsignToTransmit = false]\nconfirmed: 2026-12-12\n---\n- Text.\n");
            Assert.Empty(SettingProblems(realWpfProperty));
        }

        // ── The checks ─────────────────────────────────────────────────

        private static string TempFolder()
        {
            string dir = Path.Combine(Path.GetTempPath(), "jjf-1383-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static IEnumerable<string> AllProblems(IEnumerable<ChangelogPiece> pieces) =>
            pieces.SelectMany(p => p.FormatProblems.Select(x => p.Name + ": " + x)
                .Concat(SpokenProblems(p)).Concat(KeyProblems(p)).Concat(SettingProblems(p)));

        private static IEnumerable<string> SpokenProblems(ChangelogPiece piece) =>
            piece.Spoken.Where(k => !LexiconKeys.Value.Contains(k))
                .Select(k => piece.Name + ": spoken: " + k + " is not a key in Radios/Lexicon/*.json");

        private static IEnumerable<string> KeyProblems(ChangelogPiece piece)
        {
            foreach (string key in piece.Keys)
            {
                if (key.StartsWith(ChangelogPieces.JjKeyPrefix, StringComparison.Ordinal))
                {
                    string letters = key.Substring(ChangelogPieces.JjKeyPrefix.Length);
                    if (!LeaderChordParser.TryParseChord(letters, out var chord))
                        yield return piece.Name + ": keys: \"" + key + "\" is not a chord LeaderChordParser can read";
                    else if (!LeaderChords.Value.Contains(chord))
                        yield return piece.Name + ": keys: \"" + key + "\" is not a JJ key chord KeyInventory.LeaderCommands lists";
                }
                else if (!Enum.IsDefined(typeof(CommandValues), key))
                {
                    yield return piece.Name + ": keys: " + key + " is not a CommandValues name (Radios/KeyCommandTypes.cs)";
                }
            }
        }

        private static IEnumerable<string> SettingProblems(ChangelogPiece piece)
        {
            foreach (string item in piece.Settings)
            {
                PieceSetting s = ChangelogPieces.SplitSetting(item)!;
                Type? owner = ChangelogPieces.FindType(s.TypeName, new[] { typeof(FlexBase).Assembly }, out _);
                if (owner != null)
                {
                    string? problem = ChangelogPieces.CheckSetting(piece, s, owner);
                    if (problem != null) yield return problem;
                    continue;
                }
                // Not a Radios type: it must be a JJFlexWpf type declaring the
                // property. Its default is read in JJFlexWpf.Tests.
                if (!WpfTypeProperties.Value.TryGetValue(s.TypeName, out var properties))
                    yield return piece.Name + ": setting " + s.TypeName + "." + s.Property + ": no type named " + s.TypeName +
                                 " in Radios or JJFlexWpf (settings owned by the VB app cannot be checked; name the Radios or JJFlexWpf owner)";
                else if (!properties.Contains(s.Property))
                    yield return piece.Name + ": setting " + s.TypeName + "." + s.Property + ": " + s.TypeName + " (JJFlexWpf) declares no property " + s.Property;
            }
        }

        /// <summary>
        /// Every class in JJFlexWpf's source and the properties it declares, read
        /// as syntax: Radios.Tests cannot load the WPF assembly.
        /// </summary>
        private static Dictionary<string, HashSet<string>> ReadWpfTypeProperties()
        {
            var map = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            string root = Path.Combine(FlexBasePartials.RepoRoot(), "JJFlexWpf");
            foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string rel = file.Substring(root.Length);
                if (rel.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                    rel.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    continue;
                var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file));
                foreach (var type in tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>())
                {
                    string name = type.Identifier.ValueText;
                    if (!map.TryGetValue(name, out var props)) map[name] = props = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var p in type.Members.OfType<PropertyDeclarationSyntax>())
                        props.Add(p.Identifier.ValueText);
                }
            }
            return map;
        }

        private static void AssertNone(IEnumerable<string> problems)
        {
            var list = problems.ToList();
            Assert.True(list.Count == 0,
                list.Count + " changelog piece problem(s):\n" + string.Join("\n", list) + "\n" + ChangelogPieces.WhatAPieceNeeds);
        }
    }
}
