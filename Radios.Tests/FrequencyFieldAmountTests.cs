using System;
using System.Collections.Generic;
using System.Linq;
using Radios.Speech;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// Amounts on the Frequency field (#1429, design 4.7, with Q6 taken as
    /// recommended on 2026-12-16 17:23). Plus turns amounts on, adding; minus
    /// turns them on, subtracting; underscore turns them off. While they are
    /// on, digits gather into one amount counted in the place under the
    /// cursor (plus, 1, 5 on the 1 kHz place is up 15 kHz), applied after the
    /// apply pause or on Enter. The sign is said with the first digit of every
    /// amount. Amounts stay on until turned off, by underscore, by a leading
    /// zero, by leaving the field, or by a connect. They replace the step
    /// multiplier.
    /// </summary>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class FrequencyFieldAmountTests : IDisposable
    {
        private readonly RadioConfigStaticsScope _scope = new(nameof(FrequencyFieldAmountTests));

        private ulong _radioHz = 14_195_000;
        private readonly object _connection = new();

        private readonly List<ulong> _shown = new();
        private readonly List<int> _caret = new();
        private readonly List<ulong> _applied = new();
        private readonly List<(ulong From, ulong To)> _stepped = new();
        private readonly List<string> _sounds = new();
        private readonly List<(string Text, bool Interrupt, string Subject)> _said = new();
        private readonly List<(int Ms, Action Run)> _timers = new();

        private readonly FrequencyFieldEntry _entry;

        public FrequencyFieldAmountTests()
        {
            Lexicon.Load(Lexicon.Partitions);
            _entry = new FrequencyFieldEntry(new FrequencyFieldEntry.Hooks
            {
                RadioHz = () => _radioHz,
                Connection = () => _connection,
                Slice = () => 0,
                Show = hz => _shown.Add(hz),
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
            });
        }

        public void Dispose() => _scope.Dispose();

        private static string Adding => Lexicon.Get("settings.tuning.amounts_adding");
        private static string Subtracting => Lexicon.Get("settings.tuning.amounts_subtracting");
        private static string Off => Lexicon.Get("settings.tuning.amounts_off");
        private static string Cancelled => Lexicon.Get("settings.tuning.quick_type_cancelled");

        [Fact]
        public void Plus_then_digits_tunes_up_by_that_many_of_the_place_under_the_cursor()
        {
            _entry.Plus();
            Assert.Equal(1, _entry.AmountSign);
            Assert.Equal((Adding, true, SpeechSubject.FrequencyEntryState), _said[^1]);
            _entry.Digit(7, '1');                             // the 1 kHz place
            _entry.Digit(7, '5');
            Assert.Equal(14_210_000UL, _entry.WorkingHz);
            Assert.Equal(7, _entry.Cursor);                   // the cursor does not move
            Assert.Equal(14_210_000UL, _shown[^1]);
            Assert.Empty(_applied);
            _timers[^1].Run();
            Assert.Equal(new ulong[] { 14_210_000 }, _applied);
            Assert.Equal("accept", _sounds[^1]);
            Assert.Equal(7, _caret[^1]);
        }

        [Fact]
        public void Minus_subtracts_and_either_sign_switches_the_other()
        {
            _entry.Minus();
            Assert.Equal(-1, _entry.AmountSign);
            Assert.Equal(Subtracting, _said[^1].Text);
            _entry.Digit(6, '2');                             // the 10 kHz place
            Assert.Equal(14_175_000UL, _entry.WorkingHz);
            _entry.Plus();
            Assert.Equal(1, _entry.AmountSign);
            Assert.Equal(14_215_000UL, _entry.WorkingHz);     // the pending amount turns round
            Assert.True(_entry.Enter());
            Assert.Equal(new ulong[] { 14_215_000 }, _applied);
        }

        [Fact]
        public void The_sign_is_said_with_the_first_digit_of_every_amount()
        {
            _entry.Plus();
            _said.Clear();
            _entry.Digit(7, '1');
            _entry.Digit(7, '5');
            Assert.Equal(new[] { Lexicon.Get("settings.tuning.amount_first_plus", ("digit", "1")), "5" }, _said.Select(s => s.Text));
            Assert.All(_said, s => Assert.Equal(SpeechSubject.FrequencyEntryEcho, s.Subject));
            _timers[^1].Run();
            _radioHz = 14_210_000;
            _said.Clear();
            _entry.Digit(7, '5');                             // amounts stayed on
            Assert.Equal(Lexicon.Get("settings.tuning.amount_first_plus", ("digit", "5")), _said[0].Text);
            Assert.Equal(14_215_000UL, _entry.WorkingHz);
        }

        [Fact]
        public void Amounts_stay_on_until_underscore_turns_them_off()
        {
            _entry.Plus();
            _entry.Digit(7, '5');
            _timers[^1].Run();
            Assert.Equal(1, _entry.AmountSign);
            _entry.Underscore();
            Assert.Equal(0, _entry.AmountSign);
            Assert.Equal((Off, true, SpeechSubject.FrequencyEntryState), _said[^1]);
            _radioHz = 14_200_000;
            _entry.Digit(7, '3');                             // a digit is a digit again
            Assert.Equal(14_203_000UL, _entry.WorkingHz);
            Assert.Equal(9, _entry.Cursor);
        }

        [Fact]
        public void A_leading_zero_turns_amounts_off_and_sends_nothing()
        {
            _entry.Minus();
            _entry.Digit(7, '0');
            Assert.Equal(0, _entry.AmountSign);
            Assert.False(_entry.Pending);
            Assert.Equal(Off, _said[^1].Text);
            Assert.Empty(_timers);
            Assert.Empty(_applied);
        }

        [Fact]
        public void A_zero_after_the_first_digit_is_part_of_the_amount()
        {
            _entry.Plus();
            _entry.Digit(7, '1');
            _entry.Digit(7, '0');
            Assert.Equal(1, _entry.AmountSign);
            Assert.Equal(14_205_000UL, _entry.WorkingHz);
        }

        [Fact]
        public void Escape_cancels_a_pending_amount_and_amounts_stay_on()
        {
            _entry.Plus();
            _entry.Digit(7, '5');
            Assert.True(_entry.Escape());
            Assert.Empty(_applied);
            Assert.Equal(Cancelled, _said[^1].Text);
            Assert.Equal(14_195_000UL, _shown[^1]);
            Assert.Equal(1, _entry.AmountSign);
        }

        [Fact]
        public void Signs_are_refused_while_a_typed_change_is_pending()
        {
            _entry.Digit(5, '2');
            _sounds.Clear();
            _entry.Plus();
            _entry.Minus();
            _entry.Underscore();
            Assert.Equal(new[] { "refuse", "refuse", "refuse" }, _sounds);
            Assert.Equal(0, _entry.AmountSign);
            Assert.True(_entry.Pending);
            Assert.Equal(14_295_000UL, _entry.WorkingHz);
        }

        [Fact]
        public void Delete_is_refused_while_amounts_are_on()
        {
            _entry.Plus();
            _sounds.Clear();
            _entry.Delete(7, repeat: false);
            _entry.Delete(7, repeat: false);
            Assert.Equal(new[] { "refuse", "refuse" }, _sounds);
            Assert.False(_entry.Pending);
            Assert.False(_entry.Cleared);
        }

        [Fact]
        public void Backspace_removes_the_last_digit_of_a_pending_amount()
        {
            _entry.Plus();
            _entry.Digit(7, '1');
            _entry.Digit(7, '5');
            _sounds.Clear();
            _entry.Backspace(7);
            Assert.Equal(14_196_000UL, _entry.WorkingHz);
            Assert.Equal(new[] { "clunk" }, _sounds);
            _entry.Backspace(7);
            Assert.False(_entry.Pending);                     // nothing left to apply
            Assert.Equal(14_195_000UL, _shown[^1]);
            _entry.Backspace(7);
            Assert.Equal("refuse", _sounds[^1]);              // and nothing to remove
        }

        [Fact]
        public void A_tuning_key_during_a_pending_amount_sends_one_tune_from_its_result()
        {
            _entry.Plus();
            _entry.Digit(7, '5');
            Assert.True(_entry.TuningKey(100));
            Assert.Equal(new[] { (14_195_000UL, 14_200_100UL) }, _stepped);
            Assert.Empty(_applied);
            Assert.False(_entry.Pending);
        }

        [Fact]
        public void An_amount_past_the_bottom_is_refused_and_nothing_is_sent()
        {
            _entry.Minus();
            _entry.Digit(3, '2');                             // 2 MHz under 14 is fine
            _entry.Digit(3, '0');                             // 20 MHz under 14 is not
            Assert.True(_entry.Enter());
            Assert.Empty(_applied);
            Assert.Equal("refuse", _sounds[^1]);
            Assert.Equal(14_195_000UL, _shown[^1]);
        }

        [Fact]
        public void Leaving_the_field_cancels_a_pending_amount_and_turns_amounts_off()
        {
            _entry.Plus();
            _entry.Digit(7, '5');
            _entry.FieldLeft();
            Assert.Empty(_applied);
            Assert.False(_entry.Pending);
            Assert.Equal(0, _entry.AmountSign);
            Assert.Equal(Cancelled, _said[^1].Text);
        }

        [Fact]
        public void A_connect_turns_amounts_off()
        {
            _entry.Minus();
            _entry.AmountsOff();
            Assert.Equal(0, _entry.AmountSign);
        }

        [Fact]
        public void The_new_sentences_are_DRAFT_strings_with_no_holes()
        {
            foreach (string key in new[] { "settings.tuning.amounts_adding", "settings.tuning.amounts_subtracting",
                         "settings.tuning.amounts_off", "settings.tuning.amount_first_plus", "settings.tuning.amount_first_minus" })
            {
                string text = Lexicon.Get(key, ("digit", "5"));
                Assert.False(string.IsNullOrWhiteSpace(text) || text == key, key);
                Assert.DoesNotContain("{", text);
            }
        }
    }
}
