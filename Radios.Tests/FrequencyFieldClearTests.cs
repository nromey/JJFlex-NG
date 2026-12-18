using System;
using System.Collections.Generic;
using System.Linq;
using Radios.Speech;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// Delete, Backspace and the cleared field on the Frequency field (#1429,
    /// design 4.5, 4.6 and 4.11). Delete zeroes the digit under the cursor and
    /// stays; Backspace zeroes the digit to its left and moves onto it; both
    /// start or join a typed change and play one clunk. A second Delete,
    /// pressed (not repeated) within the operator's double-tap tolerance with
    /// no other key between, clears the field for entry: the record scratch, a
    /// sentence, no pause, and the typed text read as the Ctrl+F box reads it
    /// when Enter is pressed. The four guards against a forgotten entry (the
    /// deliberate double press, focus leaving, F's report, and the whole entry
    /// said after a long gap, Q14) and Enter on an empty field cancelling
    /// (Q20) are each held here.
    /// </summary>
    /// <remarks>
    /// Pure, as <see cref="FrequencyFieldEntryTests"/>: every side effect is a
    /// recorded hook, and the clock is the test's.
    /// </remarks>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class FrequencyFieldClearTests : IDisposable
    {
        private readonly RadioConfigStaticsScope _scope = new(nameof(FrequencyFieldClearTests));

        private ulong _radioHz = 14_195_000;
        private readonly object _connection = new();
        private long _now = 10_000;
        private int _tolerance = 500;

        private readonly List<ulong> _shown = new();
        private readonly List<string> _text = new();
        private readonly List<int> _caret = new();
        private readonly List<ulong> _applied = new();
        private readonly List<(ulong From, ulong To)> _stepped = new();
        private readonly List<string> _sounds = new();
        private readonly List<(string Text, bool Interrupt, string Subject)> _said = new();
        private readonly List<(int Ms, Action Run)> _timers = new();

        private readonly FrequencyFieldEntry _entry;

        public FrequencyFieldClearTests()
        {
            Lexicon.Load(Lexicon.Partitions);
            _entry = new FrequencyFieldEntry(new FrequencyFieldEntry.Hooks
            {
                RadioHz = () => _radioHz,
                Connection = () => _connection,
                Slice = () => 0,
                Show = hz => _shown.Add(hz),
                ShowText = t => _text.Add(t),
                PutCaret = place => { _caret.Add(place); _entry!.CaretRested(place); },
                Apply = hz => _applied.Add(hz),
                StepTune = (from, to) => _stepped.Add((from, to)),
                TypingSound = d => _sounds.Add("type " + d),
                AcceptSound = () => _sounds.Add("accept"),
                RefuseSound = () => _sounds.Add("refuse"),
                ClunkSound = () => _sounds.Add("clunk"),
                ClearSound = () => _sounds.Add("scratch"),
                Say = (text, interrupt, subject) => _said.Add((text, interrupt, subject)),
                PauseMs = () => 2000,
                After = (ms, run) => _timers.Add((ms, run)),
                Spoken = hz => hz.ToString(),
                DoubleTapMs = () => _tolerance,
                NowMs = () => _now,
                ReadTyped = ReadAsTheBoxDoes,
            });
        }

        public void Dispose() => _scope.Dispose();

        // A stand-in for the shared reader: a period means megahertz, none
        // means kilohertz, a comma groups thousands of kilohertz.
        private static ulong? ReadAsTheBoxDoes(string text)
        {
            if (text.Length == 0) return null;
            bool grouped = text.Contains(',');
            if (!double.TryParse(text.Replace(",", ""), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double v)) return null;
            double mhz = grouped || !text.Contains('.') ? v / 1000.0 : v;
            if (mhz <= 0.1 || mhz >= 500) return null;
            return (ulong)Math.Round(mhz * 1_000_000);
        }

        private static string Cancelled => Lexicon.Get("settings.tuning.quick_type_cancelled");
        private static string ClearedSentence => Lexicon.Get("settings.tuning.entry_cleared");

        private void Clear(int place = 6)
        {
            _entry.Delete(place, repeat: false);
            _now += 200;
            _entry.Delete(place, repeat: false);
        }

        private void TypeText(string text)
        {
            foreach (char c in text)
            {
                if (c == '.' || c == ',') _entry.Punctuation(c);
                else _entry.Digit(1, c);
            }
        }

        // ---- Delete and Backspace (4.5) ----

        [Fact]
        public void Delete_zeroes_the_digit_under_the_cursor_and_the_cursor_stays()
        {
            _entry.Delete(6, repeat: false);                 // the 10 kHz place, a 9
            Assert.True(_entry.Pending);
            Assert.False(_entry.Cleared);
            Assert.Equal(14_105_000UL, _entry.WorkingHz);
            Assert.Equal(6, _entry.Cursor);
            Assert.Equal(new ulong[] { 14_105_000 }, _shown);
            Assert.Equal(new[] { "clunk" }, _sounds);
            Assert.Equal(new[] { ("0", true, SpeechSubject.FrequencyEntryEcho) }, _said);
            Assert.Single(_timers);
            Assert.Empty(_applied);
        }

        [Fact]
        public void Delete_joins_a_pending_change_and_restarts_its_pause()
        {
            _entry.Digit(5, '2');                             // 14.295.000, cursor on 10 kHz
            _entry.Delete(_entry.Cursor, repeat: false);
            Assert.Equal(14_205_000UL, _entry.WorkingHz);
            Assert.Equal(2, _timers.Count);
            _timers[0].Run();
            Assert.Empty(_applied);                           // the older pause does nothing
            _timers[1].Run();
            Assert.Equal(new ulong[] { 14_205_000 }, _applied);
            Assert.Equal(5, _caret[^1]);                      // back where the typing began
        }

        [Fact]
        public void Backspace_walks_left_zeroing_and_steps_over_the_separator()
        {
            _entry.Backspace(7);                              // 1 kHz place: zero the 10 kHz 9
            Assert.Equal(14_105_000UL, _entry.WorkingHz);
            Assert.Equal(6, _entry.Cursor);
            _entry.Backspace(_entry.Cursor);                  // the 100 kHz 1
            Assert.Equal(14_005_000UL, _entry.WorkingHz);
            Assert.Equal(5, _entry.Cursor);
            _entry.Backspace(_entry.Cursor);                  // over the separator: the 1 MHz 4
            Assert.Equal(10_005_000UL, _entry.WorkingHz);
            Assert.Equal(3, _entry.Cursor);
            Assert.All(_sounds, s => Assert.Equal("clunk", s));
            Assert.All(_said, s => Assert.Equal(("0", true, SpeechSubject.FrequencyEntryEcho), s));
            Assert.Equal(new[] { 6, 5, 3 }, _caret);
            Assert.Equal(7, _entry.StartPlace);
        }

        [Fact]
        public void Backspace_on_the_first_place_is_refused_and_starts_nothing()
        {
            _entry.Backspace(1);
            Assert.False(_entry.Pending);
            Assert.Equal(new[] { "refuse" }, _sounds);
            Assert.Equal(new[] { (Lexicon.Get("settings.tuning.entry_nothing_left"), true, SpeechSubject.FrequencyEntryState) }, _said);
            Assert.Empty(_timers);
            Assert.Empty(_shown);
        }

        [Fact]
        public void Backspace_on_the_first_place_during_a_change_leaves_its_pause_alone()
        {
            _entry.Digit(5, '2');
            _entry.CaretRested(1);
            int timers = _timers.Count;
            _entry.Backspace(1);
            Assert.True(_entry.Pending);
            Assert.Equal(timers, _timers.Count);
            Assert.Equal(14_295_000UL, _entry.WorkingHz);
            Assert.Equal("refuse", _sounds[^1]);
        }

        // ---- The double Delete (4.6) ----

        [Fact]
        public void A_second_Delete_within_the_tolerance_clears_the_field()
        {
            _entry.Delete(6, repeat: false);
            _now += 400;
            _entry.Delete(6, repeat: false);
            Assert.True(_entry.Pending);
            Assert.True(_entry.Cleared);
            Assert.Equal("", _entry.TypedText);
            Assert.Equal(new[] { "" }, _text);
            Assert.Equal(new[] { "clunk", "scratch" }, _sounds);
            Assert.Equal((ClearedSentence, true, SpeechSubject.FrequencyEntryState), _said[^1]);
            // The first Delete's pause does nothing now, and the cleared field has none.
            Assert.Single(_timers);
            _timers[0].Run();
            Assert.Empty(_applied);
            Assert.True(_entry.Cleared);
            // Its start is the frequency before the first Delete.
            Assert.Equal(14_195_000UL, _entry.StartHz);
        }

        [Fact]
        public void A_slow_second_Delete_only_zeroes()
        {
            _entry.Delete(6, repeat: false);
            _now += 600;
            _entry.Delete(6, repeat: false);
            Assert.False(_entry.Cleared);
            Assert.Equal(new[] { "clunk", "clunk" }, _sounds);
        }

        [Fact]
        public void A_held_Delete_never_clears_and_makes_no_sound_of_its_own()
        {
            _entry.Delete(6, repeat: false);
            _now += 50;
            _entry.Delete(6, repeat: true);
            _now += 50;
            _entry.Delete(6, repeat: true);
            Assert.False(_entry.Cleared);
            Assert.Equal(new[] { "clunk" }, _sounds);
        }

        [Fact]
        public void Another_key_between_two_Deletes_is_not_a_double_press()
        {
            _entry.Delete(6, repeat: false);
            _now += 100;
            _entry.OtherKey();
            _now += 100;
            _entry.Delete(6, repeat: false);
            Assert.False(_entry.Cleared);
        }

        [Fact]
        public void The_tolerance_is_read_at_the_press()
        {
            _tolerance = 1000;
            _entry.Delete(6, repeat: false);
            _now += 900;
            _entry.Delete(6, repeat: false);
            Assert.True(_entry.Cleared);
        }

        // ---- The cleared field ----

        [Theory]
        [InlineData("14.225", 14_225_000UL)]
        [InlineData("14225", 14_225_000UL)]
        [InlineData("7.0", 7_000_000UL)]
        [InlineData("14,225", 14_225_000UL)]
        public void The_cleared_field_reads_what_is_typed_on_Enter(string typed, ulong hz)
        {
            Clear();
            _sounds.Clear();
            TypeText(typed);
            Assert.Equal(typed, _entry.TypedText);
            Assert.Equal(typed, _text[^1]);
            Assert.Empty(_timers.Skip(1));                    // no pause: the cleared field waits
            Assert.True(_entry.Enter());
            Assert.Equal(new[] { hz }, _applied);
            Assert.Equal("accept", _sounds[^1]);
            Assert.False(_entry.Pending);
            Assert.Equal(6, _caret[^1]);
        }

        [Fact]
        public void The_period_and_comma_are_said_as_words()
        {
            Clear();
            _said.Clear();
            TypeText("1,4.");
            Assert.Equal(new[] { "1", Lexicon.Get("settings.tuning.entry_comma"), "4", Lexicon.Get("settings.tuning.quick_type_point") },
                _said.Select(s => s.Text));
            Assert.All(_said, s => Assert.Equal(SpeechSubject.FrequencyEntryEcho, s.Subject));
        }

        [Fact]
        public void Period_and_comma_do_nothing_outside_the_cleared_field()
        {
            _entry.Punctuation('.');
            _entry.Digit(5, '2');
            _sounds.Clear(); _said.Clear();
            _entry.Punctuation(',');
            _entry.Punctuation('.');
            Assert.Empty(_sounds);
            Assert.Empty(_said);
            Assert.Equal(14_295_000UL, _entry.WorkingHz);
        }

        [Fact]
        public void Enter_on_an_empty_cleared_field_cancels()
        {
            Clear();
            Assert.True(_entry.Enter());
            Assert.Empty(_applied);
            Assert.False(_entry.Pending);
            Assert.Equal((Cancelled, true, SpeechSubject.FrequencyEntryState), _said[^1]);
            Assert.Equal(14_195_000UL, _shown[^1]);
        }

        [Fact]
        public void Text_that_does_not_read_as_a_frequency_is_refused_and_the_old_one_returns()
        {
            Clear();
            TypeText("9999999");
            Assert.True(_entry.Enter());
            Assert.Empty(_applied);
            Assert.False(_entry.Pending);
            Assert.Equal("refuse", _sounds[^1]);
            Assert.Equal(Lexicon.Get("settings.tuning.quick_type_invalid"), _said[^1].Text);
            Assert.Equal(14_195_000UL, _shown[^1]);
            Assert.Equal(6, _caret[^1]);
        }

        [Fact]
        public void Escape_puts_back_the_frequency_from_before_the_first_Delete()
        {
            Clear();
            TypeText("7");
            Assert.True(_entry.Escape());
            Assert.Empty(_applied);
            Assert.False(_entry.Pending);
            Assert.Equal(14_195_000UL, _shown[^1]);
            Assert.Equal(6, _caret[^1]);
            Assert.Equal((Cancelled, true, SpeechSubject.FrequencyEntryState), _said[^1]);
        }

        [Fact]
        public void Backspace_in_the_cleared_field_removes_the_last_character_and_refuses_when_empty()
        {
            Clear();
            TypeText("14");
            _sounds.Clear();
            _entry.Backspace(1);
            Assert.Equal("1", _entry.TypedText);
            Assert.Equal(new[] { "clunk" }, _sounds);
            _entry.Backspace(1);
            _entry.Backspace(1);
            Assert.Equal("", _entry.TypedText);
            Assert.Equal(new[] { "clunk", "clunk", "refuse" }, _sounds);
            Assert.True(_entry.Cleared);
        }

        [Fact]
        public void Delete_in_the_cleared_field_empties_it_and_then_does_nothing_at_all()
        {
            Clear();
            TypeText("14");
            _sounds.Clear(); _said.Clear();
            _now += 5000;
            _entry.Delete(1, repeat: false);
            Assert.Equal("", _entry.TypedText);
            Assert.Equal(new[] { "scratch" }, _sounds);
            _now += 100;
            _entry.Delete(1, repeat: false);                  // a third bounce of a double press
            Assert.Equal(new[] { "scratch" }, _sounds);
            Assert.Single(_said);
            Assert.True(_entry.Cleared);
        }

        [Fact]
        public void A_thirteenth_character_is_refused()
        {
            Clear();
            TypeText("123456789012");
            _sounds.Clear();
            _entry.Digit(1, '3');
            Assert.Equal("123456789012", _entry.TypedText);
            Assert.Equal(new[] { "refuse" }, _sounds);
        }

        [Fact]
        public void Tuning_and_moving_keys_are_refused_and_the_field_stays_cleared()
        {
            Clear();
            TypeText("14");
            _sounds.Clear();
            Assert.True(_entry.TuningKey(1000));
            Assert.True(_entry.NavigationKey());
            Assert.Empty(_stepped);
            Assert.Equal(new[] { "refuse", "refuse" }, _sounds);
            Assert.True(_entry.Cleared);
            Assert.Equal("14", _entry.TypedText);
        }

        [Fact]
        public void Moving_keys_are_the_fields_own_outside_the_cleared_field()
        {
            Assert.False(_entry.NavigationKey());
            _entry.Digit(5, '2');
            Assert.False(_entry.NavigationKey());
            Assert.DoesNotContain("refuse", _sounds);
        }

        // ---- The four guards ----

        [Fact]
        public void Leaving_the_field_cancels_a_cleared_field()
        {
            Clear();
            TypeText("7");
            _entry.FieldLeft();
            Assert.False(_entry.Pending);
            Assert.Empty(_applied);
            Assert.Equal(Cancelled, _said[^1].Text);
        }

        [Fact]
        public void After_a_long_gap_a_digit_says_the_whole_entry_so_far()
        {
            Clear();
            _entry.Digit(1, '1');
            Assert.Equal("1", _said[^1].Text);
            _now += 2500;                                     // longer than the apply pause
            _entry.Digit(1, '4');
            Assert.Equal(Lexicon.Get("settings.tuning.entry_so_far", ("typed", "14")), _said[^1].Text);
            _now += 300;
            _entry.Digit(1, '2');
            Assert.Equal("2", _said[^1].Text);
        }

        [Fact]
        public void F_reports_a_cleared_field_what_is_typed_and_where_the_radio_is()
        {
            Clear();
            string empty = _entry.Report()!;
            Assert.Contains("14195000", empty);
            TypeText("7.1");
            string typed = _entry.Report()!;
            Assert.Contains("7.1", typed);
            Assert.Contains("14195000", typed);
            Assert.NotEqual(empty, typed);
        }

        [Fact]
        public void A_cleared_field_ends_when_the_radio_moves_underneath()
        {
            Clear();
            TypeText("7");
            _radioHz = 7_150_000;
            _entry.Watch();
            Assert.False(_entry.Pending);
            Assert.Equal(Cancelled, _said[^1].Text);
            Assert.Empty(_applied);
        }

        [Fact]
        public void The_new_sentences_are_DRAFT_strings_with_no_holes()
        {
            foreach (string key in new[] { "settings.tuning.entry_cleared", "settings.tuning.entry_nothing_left",
                         "settings.tuning.entry_comma", "settings.tuning.entry_cleared_report",
                         "settings.tuning.entry_cleared_report_empty", "settings.tuning.entry_so_far" })
            {
                string text = Lexicon.Get(key, ("typed", "7"), ("radio", "14"));
                Assert.False(string.IsNullOrWhiteSpace(text) || text == key, key);
                Assert.DoesNotContain("{", text);
            }
        }
    }
}
