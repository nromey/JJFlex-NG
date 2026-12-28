using System.Linq;
using System.Windows.Forms;
using Radios;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// The parser that turns the leader inventory's human-readable chord
    /// strings into the <see cref="Keys"/> values the dispatcher switches on.
    /// Two consumers stand on it: the #206 near-miss lookup at runtime, and
    /// the #183 leader-layer consistency sweep — so a parsing hole here would
    /// quietly blind both.
    /// </summary>
    public class LeaderChordParserTests
    {
        // ── Single chords ───────────────────────────────────────────────

        [Theory]
        [InlineData("N", Keys.N)]
        [InlineData("Shift+N", Keys.N | Keys.Shift)]
        [InlineData("Ctrl+A", Keys.A | Keys.Control)]
        [InlineData("Control+A", Keys.A | Keys.Control)]
        [InlineData("Ctrl+Shift+T", Keys.T | Keys.Control | Keys.Shift)]
        [InlineData("Escape", Keys.Escape)]
        [InlineData("Ctrl+J, Shift+F", Keys.F | Keys.Shift)]   // prefix stripped
        [InlineData("/", Keys.Oem2)]                            // the explorer's door (#519)
        [InlineData("Ctrl+J, /", Keys.Oem2)]
        [InlineData("=", Keys.Oemplus)]                         // add an equaliser band (#1316)
        public void A_chord_string_parses_to_its_keys_value(string text, Keys expected)
        {
            Assert.True(LeaderChordParser.TryParseChord(text, out Keys chord), text);
            Assert.Equal(expected, chord);
        }

        [Fact]
        public void The_question_mark_parses_as_its_us_layout_arrival_form()
        {
            // "?" reaches the dispatcher as Oem2|Shift on a US keyboard —
            // the exact fact whose absence kept JJ ? dead (#183's origin).
            Assert.True(LeaderChordParser.TryParseChord("?", out Keys chord));
            Assert.Equal(Keys.Oem2 | Keys.Shift, chord);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("Frob+N")]
        [InlineData("NotAKeyName")]
        [InlineData("Shift+")]
        public void Garbage_is_refused_not_guessed(string text)
        {
            Assert.False(LeaderChordParser.TryParseChord(text, out _), text);
        }

        // ── Display strings ─────────────────────────────────────────────

        [Fact]
        public void A_plain_entry_yields_one_chord()
        {
            var chords = LeaderChordParser.ParseDisplay("Ctrl+J, N");
            Assert.Equal(new[] { Keys.N }, chords);
        }

        [Fact]
        public void An_alternate_entry_yields_every_alternate()
        {
            // "H or ?" — and "?" contributes BOTH its shifted arrival form and
            // the bare key, because the dispatcher deliberately accepts both.
            var chords = LeaderChordParser.ParseDisplay("Ctrl+J, H or ?");

            Assert.Contains(Keys.H, chords);
            Assert.Contains(Keys.Oem2 | Keys.Shift, chords);
            Assert.Contains(Keys.Oem2, chords);
            Assert.Equal(3, chords.Count);
        }

        [Fact]
        public void The_slash_key_yields_both_arrival_forms_like_the_question_mark()
        {
            // "/" is the explorer's door (#519). It is the same physical key
            // as "?", the dispatcher carries both cases, and the consistency
            // sweep must see both advertised — or the Shift form would read as
            // handled-but-unadvertised on every run.
            var chords = LeaderChordParser.ParseDisplay("Ctrl+J, /");

            Assert.Contains(Keys.Oem2, chords);
            Assert.Contains(Keys.Oem2 | Keys.Shift, chords);
            Assert.Equal(2, chords.Count);
        }

        [Fact]
        public void The_equals_key_yields_both_arrival_forms()
        {
            Assert.Equal(new[] { Keys.Oemplus, Keys.Oemplus | Keys.Shift }, LeaderChordParser.ParseDisplay("="));
        }

        [Fact]
        public void A_range_expands_and_honours_its_exclusions()
        {
            var chords = LeaderChordParser.ParseDisplay(
                "Ctrl+J, Shift+A through Shift+H", new[] { "Ctrl+J, Shift+F" });

            Assert.Equal(7, chords.Count);
            Assert.Contains(Keys.A | Keys.Shift, chords);
            Assert.Contains(Keys.H | Keys.Shift, chords);
            Assert.DoesNotContain(Keys.F | Keys.Shift, chords);
        }

        [Fact]
        public void An_unparseable_display_contributes_nothing_rather_than_throwing()
        {
            Assert.Empty(LeaderChordParser.ParseDisplay("Ctrl+J, V is the fast route"));
            Assert.Empty(LeaderChordParser.ParseDisplay(""));
        }

        // ── Near-miss candidates (#206) ─────────────────────────────────

        [Fact]
        public void Candidates_lead_with_the_bare_form()
        {
            // The task's rule verbatim: bare first, it is the most likely
            // intent. Ctrl+G was the press that motivated all of this — and
            // since Sprint 48 Track C it is simply the tone chord, so a slipped
            // Alt+G is the press that would ask this question now.
            var c = LeaderChordParser.NearMissCandidates(Keys.G | Keys.Alt);

            Assert.Equal(new[] { Keys.G, Keys.G | Keys.Control, Keys.G | Keys.Shift }, c);
        }

        [Fact]
        public void The_pressed_chord_is_never_its_own_candidate()
        {
            var c = LeaderChordParser.NearMissCandidates(Keys.G);

            Assert.DoesNotContain(Keys.G, c);
            Assert.Equal(new[] { Keys.G | Keys.Control, Keys.G | Keys.Alt, Keys.G | Keys.Shift }, c);
        }

        [Theory]
        [InlineData("1", Keys.D1)]
        [InlineData("7", Keys.D7)]
        [InlineData("0", Keys.D0)]
        [InlineData("Ctrl+J, 3", Keys.D3)]
        public void A_bare_digit_parses_to_its_D_key_not_to_the_enum_value(string text, Keys expected)
        {
            // Sprint 48 Track C, for the digit tier. Without the explicit
            // case, Enum.TryParse("1") succeeds and yields Keys.LButton — the
            // enum's value 1 — so a "Ctrl+J, 1" inventory row would advertise a
            // mouse button and the consistency test would report the digit arm
            // as unadvertised. The negative control is what the fallthrough
            // would have produced.
            Assert.True(LeaderChordParser.TryParseChord(text, out Keys chord));
            Assert.Equal(expected, chord);
            Assert.NotEqual(Keys.LButton, chord);
        }

        [Fact]
        public void The_slice_jump_is_the_last_candidate_for_a_bare_letter()
        {
            // Sprint 48 Track C. Shift+letter is bound for every letter A to H
            // (the slice row), so if Shift came before Ctrl or Alt a bare E
            // would always recover to "jump to slice E" and never to the CW
            // echo on Alt+E. The bare press is the one that matters: the
            // grammar moved the one-shots OFF the plain letters, so a bare
            // letter is now the commonest slip of all.
            var c = LeaderChordParser.NearMissCandidates(Keys.E).ToList();

            Assert.Equal(Keys.E | Keys.Shift, c[^1]);
            Assert.True(c.IndexOf(Keys.E | Keys.Alt) < c.IndexOf(Keys.E | Keys.Shift));
            Assert.True(c.IndexOf(Keys.E | Keys.Control) < c.IndexOf(Keys.E | Keys.Shift));
        }

        [Fact]
        public void A_modifier_only_press_has_no_candidates()
        {
            Assert.Empty(LeaderChordParser.NearMissCandidates(Keys.Control));
            Assert.Empty(LeaderChordParser.NearMissCandidates(Keys.None));
        }

        // ── Layer candidates (#547) ─────────────────────────────────────

        [Fact]
        public void A_layer_offers_the_ctrl_form_before_the_shift_form()
        {
            // The whole reason the second ordering exists. Inside a value
            // layer Ctrl+B is binaural — the same subject as a bare B, one
            // modifier away — while Shift+B jumps to slice B, which is a
            // different subject and is advertised as one range row covering
            // eight letters. Under the leader's order the slice jump would
            // win every bare letter A through H, and the recovery line for
            // the press this task was reported for would name the wrong key.
            var c = LeaderChordParser.LayerNearMissCandidates(Keys.B);

            Assert.Equal(new[] { Keys.B | Keys.Control, Keys.B | Keys.Shift }, c);
        }

        [Fact]
        public void Both_orderings_agree_once_the_pressed_chord_carries_a_modifier()
        {
            // The bare form leads in either ordering, so a Ctrl or Shift press
            // gets the same first answer from both. Only the tail differs, and
            // the tail is only reached when the bare form is unbound.
            foreach (var pressed in new[] { Keys.V | Keys.Control, Keys.S | Keys.Shift })
            {
                Assert.Equal(
                    LeaderChordParser.NearMissCandidates(pressed)[0],
                    LeaderChordParser.LayerNearMissCandidates(pressed)[0]);
            }
        }

        [Fact]
        public void A_layer_candidate_list_never_contains_the_pressed_chord()
        {
            Assert.DoesNotContain(Keys.B | Keys.Control,
                LeaderChordParser.LayerNearMissCandidates(Keys.B | Keys.Control));
            Assert.Empty(LeaderChordParser.LayerNearMissCandidates(Keys.None));
        }
    }
}
