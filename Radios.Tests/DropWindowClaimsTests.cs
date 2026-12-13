using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #625, repair round two: the drop window and the changelog may not claim
    /// that every kind of line in the saved file explains itself. Round one
    /// took that claim out of the file's opening, where
    /// <see cref="TraceSelfDescriptionTests.OverclaimingPhrases"/> guards it;
    /// that guard reads only the opening, so the window and the changelog
    /// fragment kept it. This applies the same list to them.
    /// </summary>
    /// <remarks>
    /// #1383 repair 2: the changelog's claim lives in the piece
    /// <c>docs/changelog.d/junkbox-625.md</c> until a fold moves it into
    /// <c>docs/CHANGELOG.md</c> and deletes the piece, which must not fail this
    /// test. So the claim is read from the piece while it exists, and after a
    /// fold from every Unreleased paragraph that names "Capture Note", the phrase
    /// the line tells the reader to search for. A fold that drops that phrase
    /// leaves nothing to anchor on, and the check then has nothing to read; the
    /// test says which source it read so a reader can see that.
    /// </remarks>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class DropWindowClaimsTests
    {
        internal const string Anchor = "Capture Note";

        private static string Piece(string root) => Path.Combine(root, "docs", "changelog.d", "junkbox-625.md");
        private static string Changelog(string root) => Path.Combine(root, "docs", "CHANGELOG.md");

        /// <summary>
        /// The changelog's text about the capture file: the piece while it exists,
        /// else each paragraph of CHANGELOG.md's Unreleased section that names
        /// <see cref="Anchor"/>. Empty when neither holds it.
        /// </summary>
        internal static List<string> ClaimTexts(string piecePath, string changelogPath)
        {
            if (File.Exists(piecePath)) return new List<string> { File.ReadAllText(piecePath) };
            if (!File.Exists(changelogPath)) return new List<string>();
            string text = File.ReadAllText(changelogPath).Replace("\r\n", "\n");
            int start = text.IndexOf("\n## Unreleased", StringComparison.Ordinal);
            if (start < 0) return new List<string>();
            int end = text.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
            string section = end < 0 ? text.Substring(start) : text.Substring(start, end - start);
            return Regex.Split(section, @"\n(?=\s*\n)|\n(?=[-*] )")
                .Where(p => p.Contains(Anchor, StringComparison.Ordinal))
                .Select(p => p.Trim())
                .ToList();
        }

        internal static IEnumerable<string> Overclaims(string text) =>
            TraceSelfDescriptionTests.OverclaimingPhrases.Where(phrase => text.Contains(phrase, StringComparison.OrdinalIgnoreCase));

        [Fact]
        public void No_drop_window_sentence_claims_every_kind_of_line_explains_itself()
        {
            string[] keys = LexiconBaseline.FromShipped("logging").Keys
                .Where(k => k.StartsWith("logging.capture.dropped.", StringComparison.Ordinal)).ToArray();
            Assert.True(keys.Length >= 15, "the drop window's keys were not found; this guard would be vacuous");
            foreach (string key in keys)
            {
                string text = Lexicon.Get(key);
                foreach (string phrase in TraceSelfDescriptionTests.OverclaimingPhrases)
                    Assert.False(text.Contains(phrase, StringComparison.OrdinalIgnoreCase),
                        key + " claims more than the file guarantees (\"" + phrase + "\"): " + text);
            }
        }

        [Fact]
        public void The_changelog_line_does_not_claim_it_either()
        {
            string root = FlexBasePartials.RepoRoot();
            bool fromPiece = File.Exists(Piece(root));
            var texts = ClaimTexts(Piece(root), Changelog(root));
            if (fromPiece)
                Assert.Contains(Anchor, texts.Single(), StringComparison.Ordinal);   // the right file
            foreach (string text in texts)
            {
                string phrase = Overclaims(text).FirstOrDefault()!;
                Assert.True(phrase == null,
                    (fromPiece ? "junkbox-625.md" : "the Unreleased line naming \"" + Anchor + "\"") +
                    " claims more than the file guarantees (\"" + phrase + "\"): " + text);
            }
        }

        [Fact]
        public void Before_a_fold_the_claim_is_read_from_the_piece_and_after_it_from_the_changelog()
        {
            string dir = Path.Combine(Path.GetTempPath(), "jjf-625-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string piece = Path.Combine(dir, "junkbox-625.md");
                string changelog = Path.Combine(dir, "CHANGELOG.md");
                File.WriteAllText(changelog,
                    "# Changelog\n\n## Unreleased\n\n- An unrelated line that explains everything.\n\n" +
                    "- The saved file explains every kind of line. Search for \"Capture Note\".\n\n## 4.1.16\n\n- Capture Note in an old release.\n");

                // No piece: the Unreleased paragraph naming the anchor, and only it.
                var folded = ClaimTexts(piece, changelog);
                string line = Assert.Single(folded);
                Assert.Contains("every kind", line, StringComparison.Ordinal);
                Assert.NotEmpty(Overclaims(line));                         // the overclaim is caught after a fold

                // The piece, while it exists, is what is read.
                File.WriteAllText(piece, "---\ntasks: [625]\n---\n- The saved file explains itself. Search for \"Capture Note\".\n");
                string fromPiece = Assert.Single(ClaimTexts(piece, changelog));
                Assert.Contains("tasks: [625]", fromPiece, StringComparison.Ordinal);
                Assert.Empty(Overclaims(fromPiece));

                // Neither holds it: nothing to read, and no exception.
                File.Delete(piece);
                File.WriteAllText(changelog, "# Changelog\n\n## Unreleased\n\n- Nothing about captures.\n");
                Assert.Empty(ClaimTexts(piece, changelog));
                Assert.Empty(ClaimTexts(piece, Path.Combine(dir, "absent.md")));
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
