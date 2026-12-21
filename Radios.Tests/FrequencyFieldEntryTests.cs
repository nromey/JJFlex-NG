using System;
using System.Collections.Generic;
using System.Linq;
using Radios.Speech;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// A typed change on the Frequency field (#1429, design 4.3, 4.4, 4.8 and
    /// 7): a digit overtypes the place under the cursor in a working copy and
    /// moves on, nothing is sent until the apply pause runs out or Enter is
    /// pressed, Escape and leaving the field cancel, a tuning key sends ONE
    /// tune to the typed value plus its step, and anything that moves the slice
    /// underneath ends the entry. #1414's three blockers are each pinned here or
    /// in the window's source test below.
    /// </summary>
    /// <remarks>
    /// Pure: the entry's side effects are hooks, recorded here. No window, no
    /// radio, no sound and no speech reaches a device.
    /// </remarks>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class FrequencyFieldEntryTests : IDisposable
    {
        private readonly RadioConfigStaticsScope _scope = new(nameof(FrequencyFieldEntryTests));

        // The radio and the field, as the hooks see them.
        private ulong _radioHz = 21_295_000;
        private object? _connection = new object();
        private int _slice = 0;
        private int _pauseMs = 2000;

        // What the entry did.
        private readonly List<ulong> _shown = new();
        private readonly List<int> _caret = new();
        private readonly List<ulong> _applied = new();
        private readonly List<(ulong From, ulong To)> _stepped = new();
        private readonly List<string> _sounds = new();
        private readonly List<(string Text, bool Interrupt, string Subject)> _said = new();
        private readonly List<(int Ms, Action Run)> _timers = new();

        private readonly FrequencyFieldEntry _entry;

        public FrequencyFieldEntryTests()
        {
            Lexicon.Load(Lexicon.Partitions);
            _entry = new FrequencyFieldEntry(new FrequencyFieldEntry.Hooks
            {
                RadioHz = () => _radioHz,
                Connection = () => _connection,
                Slice = () => _slice,
                Show = hz => _shown.Add(hz),
                PutCaret = place => { _caret.Add(place); _entry!.CaretRested(place); },
                Apply = hz => _applied.Add(hz),
                StepTune = (from, to) => _stepped.Add((from, to)),
                TypingSound = d => _sounds.Add("type " + d),
                AcceptSound = () => _sounds.Add("accept"),
                RefuseSound = () => _sounds.Add("refuse"),
                Say = (text, interrupt, subject) => _said.Add((text, interrupt, subject)),
                PauseMs = () => _pauseMs,
                After = (ms, run) => _timers.Add((ms, run)),
                Spoken = hz => hz.ToString(),
            });
        }

        public void Dispose() => _scope.Dispose();

        private static string Cancelled => Lexicon.Get("settings.tuning.quick_type_cancelled");

        private void Type(int place, string digits)
        {
            foreach (char d in digits)
            {
                _entry.Digit(place, d);
                place = _entry.Cursor;
            }
        }

        private void RunLatestPause() => _timers[^1].Run();

        // ---- Typing ----

        [Fact]
        public void A_digit_overtypes_the_place_moves_on_and_sends_nothing()
        {
            _radioHz = 14_195_000;
            Type(5, "2");                                     // the 100 kHz place
            Assert.True(_entry.Pending);
            Assert.Equal(14_295_000UL, _entry.WorkingHz);
            Assert.Equal(6, _entry.Cursor);
            Assert.Equal(new ulong[] { 14_295_000 }, _shown);
            Assert.Empty(_applied);
            Assert.Empty(_stepped);
            Assert.Equal(new[] { ("2", true, SpeechSubject.FrequencyEntryEcho) }, _said);
            Assert.Equal(new[] { "type 2" }, _sounds);
        }

        [Fact]
        public void The_cursor_steps_over_a_separator_and_stays_on_the_last_place()
        {
            _radioHz = 14_195_000;
            Type(3, "4");
            Assert.Equal(5, _entry.Cursor);
            Type(7, "1");
            Assert.Equal(9, _entry.Cursor);
            Type(11, "7");
            Assert.Equal(11, _entry.Cursor);
            Type(11, "8");
            Assert.Equal(14_191_008UL, _entry.WorkingHz);   // 1 on the 1 kHz place, then 8 over the 7
        }

        [Fact]
        public void A_leading_zero_typed_on_the_10_MHz_place_simply_disappears()
        {
            Type(2, "0");
            Assert.Equal(1_295_000UL, _entry.WorkingHz);
            Assert.Equal(3, _entry.Cursor);
        }

        [Fact]
        public void From_7_MHz_to_14_MHz_by_going_to_the_10_MHz_place_and_typing()
        {
            _radioHz = 7_150_000;
            Type(2, "14");
            Assert.Equal(14_150_000UL, _entry.WorkingHz);
        }

        // ---- Applying ----

        [Fact]
        public void The_pause_applies_with_the_acceptance_sound_and_the_cursor_goes_back()
        {
            Type(2, "29");
            Assert.Equal(2000, _timers[^1].Ms);
            RunLatestPause();
            Assert.Equal(new ulong[] { 29_295_000 }, _applied);
            Assert.False(_entry.Pending);
            Assert.Equal("accept", _sounds[^1]);
            Assert.Equal(2, _caret[^1]);                        // where the typing began
        }

        /// <summary>
        /// The callback rule (#1414's check): a pause callback that belongs to
        /// an earlier key, or to an earlier entry, does nothing.
        /// </summary>
        [Fact]
        public void Only_the_last_keys_pause_applies_and_never_an_older_entrys()
        {
            Type(2, "2");
            var first = _timers[^1].Run;
            Type(3, "9");
            first();                                            // the first digit's pause, overtaken
            Assert.Empty(_applied);
            Assert.True(_entry.Pending);
            Assert.True(_entry.Escape());
            first();                                            // and after the entry is gone
            Assert.Empty(_applied);
            Type(2, "1");
            var third = _timers[^1].Run;
            first();                                            // an old entry's callback, a new entry live
            Assert.Empty(_applied);
            third();
            Assert.Single(_applied);
        }

        [Fact]
        public void Enter_applies_at_once_and_the_pause_then_does_nothing()
        {
            Type(2, "2");
            Assert.True(_entry.Enter());
            Assert.Equal(new ulong[] { 21_295_000 }, _applied);
            RunLatestPause();
            Assert.Single(_applied);
            Assert.False(_entry.Enter());                       // nothing pending: not claimed
        }

        [Fact]
        public void The_pause_is_read_at_each_key()
        {
            Type(2, "2");
            _pauseMs = 5000;
            Type(3, "9");
            Assert.Equal(new[] { 2000, 5000 }, _timers.Select(t => t.Ms));
        }

        [Fact]
        public void A_frequency_the_field_cannot_hold_is_refused_and_nothing_is_sent()
        {
            _radioHz = 7_000_000;
            Type(3, "0");                                        // 0 Hz
            Assert.Equal(0UL, _entry.WorkingHz);
            Assert.True(_entry.Enter());
            Assert.Empty(_applied);
            Assert.Equal("refuse", _sounds[^1]);
            Assert.Equal(Lexicon.Get("settings.tuning.quick_type_invalid"), _said[^1].Text);
            Assert.Equal(7_000_000UL, _shown[^1]);               // back to where it started
            Assert.Equal(3, _caret[^1]);
        }

        // ---- Cancelling ----

        [Fact]
        public void Escape_sends_nothing_restores_the_frequency_says_Cancelled_and_returns_the_cursor()
        {
            Type(5, "45");
            Assert.True(_entry.Escape());
            Assert.Empty(_applied);
            Assert.Equal(21_295_000UL, _shown[^1]);
            Assert.Equal(5, _caret[^1]);
            Assert.Equal((Cancelled, true, SpeechSubject.FrequencyEntryState), _said[^1]);
            RunLatestPause();
            Assert.Empty(_applied);
            Assert.False(_entry.Escape());                      // nothing pending: not claimed
        }

        /// <summary>Q8, ruled by Noel 2026-12-16 17:30: leaving cancels.</summary>
        [Fact]
        public void Leaving_the_field_cancels_and_leaves_the_cursor_where_it_went()
        {
            Type(5, "4");
            int carets = _caret.Count;
            _entry.FieldLeft();
            Assert.False(_entry.Pending);
            Assert.Empty(_applied);
            Assert.Equal(Cancelled, _said[^1].Text);
            Assert.Equal(carets, _caret.Count);
            RunLatestPause();
            Assert.Empty(_applied);
        }

        [Fact]
        public void Moving_the_cursor_inside_the_field_keeps_the_entry_and_restarts_the_pause()
        {
            Type(5, "4");
            int timers = _timers.Count;
            _entry.CaretRested(9);
            Assert.True(_entry.Pending);
            Assert.Equal(9, _entry.Cursor);
            Assert.Equal(timers + 1, _timers.Count);
            Type(9, "7");
            Assert.Equal(21_495_700UL, _entry.WorkingHz);

            _entry.Escape();
            int atRest = _timers.Count;
            _entry.CaretRested(3);                             // control: at rest it starts nothing
            Assert.Equal(atRest, _timers.Count);
        }

        // ---- What ends an entry ----

        /// <summary>
        /// #1414 blocker 1: a digit typed and left must never join a number
        /// typed later. It applies when its pause runs out, and the next digit
        /// starts a new entry from where the radio then is.
        /// </summary>
        [Fact]
        public void An_abandoned_digit_applies_on_its_own_and_never_joins_the_next_number()
        {
            Type(3, "5");                                        // 25.295.000
            RunLatestPause();
            Assert.Equal(new ulong[] { 25_295_000 }, _applied);
            _radioHz = 25_295_000;                               // the radio took it
            Type(5, "3");
            Assert.Equal(25_395_000UL, _entry.WorkingHz);
            Assert.Equal(25_295_000UL, _entry.StartHz);
        }

        /// <summary>Q10: one tune, to the typed value plus the key's step.</summary>
        [Fact]
        public void A_tuning_key_during_a_typed_change_sends_one_tune_to_the_typed_value_plus_its_step()
        {
            Type(2, "14");
            Assert.True(_entry.TuningKey(+1000));
            Assert.Equal(new[] { (21_295_000UL, 14_296_000UL) }, _stepped);
            Assert.Empty(_applied);
            Assert.False(_entry.Pending);
            RunLatestPause();
            Assert.Empty(_applied);
            Assert.False(_entry.TuningKey(+1000));             // control: at rest the key is the caller's
            Assert.Single(_stepped);
        }

        /// <summary>
        /// Design 4.4 (repair round 1): a tuning key applies the change, so
        /// the cursor goes back to where the typing began, as after Enter or
        /// the pause; after a refusal too.
        /// </summary>
        [Fact]
        public void A_tuning_key_that_applies_a_typed_change_returns_the_cursor_to_where_typing_began()
        {
            Type(2, "14");                                       // the cursor has moved on, past the separator
            Assert.Equal(5, _entry.Cursor);
            Assert.True(_entry.TuningKey(+1000));
            Assert.Equal(2, _caret[^1]);
        }

        [Fact]
        public void A_tuning_key_refused_for_the_field_also_returns_the_cursor()
        {
            Type(1, "9");                                        // 914.195.000 on the 100 MHz place
            Assert.True(_entry.TuningKey(+100_000_000));         // past what the field can show
            Assert.Empty(_stepped);
            Assert.Equal(1, _caret[^1]);
        }

        [Theory]
        [InlineData("frequency")]
        [InlineData("slice")]
        [InlineData("connection")]
        public void Anything_that_moves_the_slice_underneath_ends_the_entry_and_sends_nothing(string what)
        {
            Type(5, "4");
            switch (what)
            {
                case "frequency": _radioHz = 21_300_000; break;
                case "slice": _slice = 1; break;
                default: _connection = null; break;
            }
            _entry.Watch();
            Assert.False(_entry.Pending);
            Assert.Equal((Cancelled, false, SpeechSubject.FrequencyEntryState), _said[^1]);
            RunLatestPause();
            Assert.Empty(_applied);
        }

        [Fact]
        public void The_watch_leaves_a_live_entry_alone()
        {
            Type(5, "4");
            _entry.Watch();
            Assert.True(_entry.Pending);
            RunLatestPause();
            Assert.Single(_applied);
        }

        [Fact]
        public void An_entry_found_stale_at_its_pause_sends_nothing()
        {
            Type(5, "4");
            _radioHz = 21_300_000;                               // a knob, before the watch ran
            RunLatestPause();
            Assert.Empty(_applied);
            Assert.False(_entry.Pending);
        }

        /// <summary>
        /// #1414 blocker 3: F is never swallowed into the number. While an
        /// entry is open it says both what has been typed and where the radio
        /// is; at rest it has nothing to add.
        /// </summary>
        [Fact]
        public void F_reports_an_open_entry_and_where_the_radio_is()
        {
            Assert.Null(_entry.Report());
            Type(5, "4");
            string report = _entry.Report()!;
            Assert.Contains("21495000", report);
            Assert.Contains("21295000", report);
            Assert.True(_entry.Pending);
        }

        // ---- The apply pause setting (design 7) ----

        [Fact]
        public void The_apply_pause_offers_half_a_second_to_five_seconds_and_defaults_to_two()
        {
            Assert.Equal(new[] { 500, 1000, 1500, 2000, 3000, 4000, 5000 }, FrequencyApplyPause.ChoicesMs.ToArray());
            Assert.Equal(2000, FrequencyApplyPause.DefaultMs);
            Assert.Equal(2000, FrequencyApplyPause.Normalize(0));
            Assert.Equal(2000, FrequencyApplyPause.Normalize(-5));
            Assert.Equal(500, FrequencyApplyPause.Normalize(100));
            Assert.Equal(5000, FrequencyApplyPause.Normalize(60_000));
            Assert.Equal(3000, FrequencyApplyPause.Normalize(3000));
            Assert.Equal(1500, FrequencyApplyPause.Normalize(1400));
        }

        [Fact]
        public void Each_apply_pause_choice_is_said_whole()
        {
            var labels = FrequencyApplyPause.ChoicesMs.Select(FrequencyApplyPause.Label).ToList();
            Assert.Equal(labels.Count, labels.Distinct().Count());
            Assert.All(labels, l => Assert.DoesNotContain("{", l));
            Assert.Contains("1.5", labels[2]);
            Assert.Contains("5", labels[^1]);
        }
    }
}
