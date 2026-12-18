using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1429, repair round 1: a first Delete never tunes before the
    /// double-Delete window has closed (design 4.5 and 4.6; Q9, Q13). The zero
    /// is shown and said at once; the automatic apply waits for the longer of
    /// the apply pause and the operator's double-tap tolerance. Enter still
    /// applies at once.
    /// </summary>
    /// <remarks>
    /// The Codex check of 2026-12-18 reproduced it with the settings crossed
    /// (pause 500 ms, tolerance 1000 ms): the first Delete's pause fired at
    /// 500 ms and tuned the zeroed digit, and a second Delete at 700 ms then
    /// zeroed again instead of clearing. Pure: the clock and the timers are the
    /// test's, and a timer runs only when the clock passes its due time.
    /// </remarks>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class FrequencyDeleteWindowTests : IDisposable
    {
        private readonly RadioConfigStaticsScope _scope = new(nameof(FrequencyDeleteWindowTests));

        private ulong _radioHz = 14_195_000;
        private readonly object _connection = new();
        private long _now = 10_000;
        private readonly List<ulong> _applied = new();
        private readonly List<(long Due, Action Run)> _timers = new();
        private readonly List<string> _said = new();
        private int _pause;
        private int _tolerance;

        public FrequencyDeleteWindowTests() => Lexicon.Load(Lexicon.Partitions);

        public void Dispose() => _scope.Dispose();

        private FrequencyFieldEntry Entry(int pauseMs, int toleranceMs)
        {
            _pause = pauseMs;
            _tolerance = toleranceMs;
            FrequencyFieldEntry? entry = null;
            entry = new FrequencyFieldEntry(new FrequencyFieldEntry.Hooks
            {
                RadioHz = () => _radioHz,
                Connection = () => _connection,
                Slice = () => 0,
                Show = _ => { },
                ShowText = _ => { },
                PutCaret = place => entry!.CaretRested(place),
                Apply = hz => { _applied.Add(hz); _radioHz = hz; },
                StepTune = (_, to) => _applied.Add(to),
                TypingSound = _ => { },
                AcceptSound = () => { },
                RefuseSound = () => { },
                ClunkSound = () => { },
                ClearSound = () => { },
                Say = (text, _, _) => _said.Add(text),
                PauseMs = () => _pause,
                After = (ms, run) => _timers.Add((_now + ms, run)),
                Spoken = hz => hz.ToString(),
                DoubleTapMs = () => _tolerance,
                NowMs = () => _now,
                ReadTyped = _ => null,
            });
            return entry;
        }

        /// <summary>Move the clock on, running every timer that falls due on the way, in order.</summary>
        private void AdvanceTo(long t)
        {
            while (true)
            {
                var due = _timers.Where(x => x.Due <= t).OrderBy(x => x.Due).FirstOrDefault();
                if (due.Run == null) break;
                _timers.Remove(due);
                _now = due.Due;
                due.Run();
            }
            _now = t;
        }

        private const int Place100k = 5;

        [Fact]
        public void Crossed_settings_two_Deletes_inside_the_tolerance_clear_and_never_tune_the_zeroed_digit()
        {
            var entry = Entry(pauseMs: 500, toleranceMs: 1000);
            long t0 = _now;
            entry.Delete(Place100k, repeat: false);
            Assert.Equal(14_095_000UL, entry.WorkingHz);       // shown and said at once
            Assert.Contains("0", _said);

            AdvanceTo(t0 + 700);                               // past the pause, inside the tolerance
            Assert.Empty(_applied);
            entry.Delete(Place100k, repeat: false);

            Assert.True(entry.Cleared);
            Assert.Empty(_applied);
        }

        [Fact]
        public void Crossed_settings_one_Delete_alone_applies_once_the_tolerance_has_passed()
        {
            var entry = Entry(pauseMs: 500, toleranceMs: 1000);
            long t0 = _now;
            entry.Delete(Place100k, repeat: false);
            AdvanceTo(t0 + 999);
            Assert.Empty(_applied);
            AdvanceTo(t0 + 1001);
            Assert.Equal(new[] { 14_095_000UL }, _applied);
        }

        [Fact]
        public void Reverse_settings_the_pause_is_the_longer_and_a_late_second_Delete_only_zeroes()
        {
            var entry = Entry(pauseMs: 1000, toleranceMs: 500);
            long t0 = _now;
            entry.Delete(Place100k, repeat: false);
            AdvanceTo(t0 + 700);                               // outside the tolerance, inside the pause
            Assert.Empty(_applied);
            entry.Delete(Place100k, repeat: false);            // a second, separate zero, not a clear
            Assert.False(entry.Cleared);
            Assert.True(entry.Pending);
            AdvanceTo(t0 + 700 + 999);
            Assert.Empty(_applied);
            AdvanceTo(t0 + 700 + 1001);
            Assert.Equal(new[] { 14_095_000UL }, _applied);
        }

        [Fact]
        public void Reverse_settings_two_Deletes_inside_the_tolerance_clear()
        {
            var entry = Entry(pauseMs: 1000, toleranceMs: 500);
            long t0 = _now;
            entry.Delete(Place100k, repeat: false);
            AdvanceTo(t0 + 300);
            entry.Delete(Place100k, repeat: false);
            Assert.True(entry.Cleared);
            AdvanceTo(t0 + 10_000);
            Assert.Empty(_applied);
        }

        [Fact]
        public void Enter_after_one_Delete_applies_at_once()
        {
            var entry = Entry(pauseMs: 500, toleranceMs: 1000);
            entry.Delete(Place100k, repeat: false);
            Assert.True(entry.Enter());
            Assert.Equal(new[] { 14_095_000UL }, _applied);
        }

        [Fact]
        public void A_digit_keeps_the_ordinary_pause()
        {
            // Control: only a Delete waits out the tolerance.
            var entry = Entry(pauseMs: 500, toleranceMs: 1000);
            long t0 = _now;
            entry.Digit(Place100k, '2');
            AdvanceTo(t0 + 501);
            Assert.Equal(new[] { 14_295_000UL }, _applied);
        }
    }
}
