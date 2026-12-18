using System;
using Radios.Speech;

namespace Radios
{
    /// <summary>
    /// A typed change on Home's Frequency field (#1429, design 4.3, 4.4 and
    /// 4.8). A digit overtypes the place under the cursor in a working copy of
    /// the frequency and the cursor moves one place right; the radio is not
    /// tuned. The change applies when the apply pause runs out
    /// (<see cref="FrequencyApplyPause"/>) or on Enter; Escape cancels it, and
    /// so does leaving the field (Q8, ruled by Noel 2026-12-16 17:30).
    /// </summary>
    /// <remarks>
    /// <para><b>No entry outlives the situation it was typed in.</b> An entry
    /// is valid only while the connection and the active slice are the ones it
    /// began on and the slice is still on the frequency it began from; it is
    /// checked at every key, at its pause and by <see cref="Watch"/>, so a
    /// door nobody listed (a band jump, a memory recall, another client, a
    /// knob) still ends it. Every pause callback carries the entry and the key
    /// it belongs to, and does nothing for any other (#1414's check found a
    /// queued prompt that carried no identity). A tuning key pressed while a
    /// change is pending sends ONE tune, to the typed value plus that key's
    /// step (Q10).</para>
    /// <para><b>Letters never join an entry.</b> There is no letter here at
    /// all: the field's letters keep their Home meanings, and F asks
    /// <see cref="Report"/> (#1414's third blocker was F swallowed into the
    /// number).</para>
    /// <para>Pure: the window, the radio, the sounds, the speech and the timer
    /// are <see cref="Hooks"/>, so every rule here runs without a window.</para>
    /// </remarks>
    public sealed class FrequencyFieldEntry
    {
        /// <summary>What an entry reads and does, supplied by the field's handler.</summary>
        public sealed class Hooks
        {
            /// <summary>The active slice's frequency now, in hertz.</summary>
            public Func<ulong> RadioHz { get; init; } = () => 0;
            /// <summary>The connection now, or null when there is none.</summary>
            public Func<object?> Connection { get; init; } = () => null;
            /// <summary>Which slice is active now.</summary>
            public Func<int> Slice { get; init; } = () => -1;
            /// <summary>Show a frequency in the field.</summary>
            public Action<ulong> Show { get; init; } = _ => { };
            /// <summary>Put the cursor on a place.</summary>
            public Action<int> PutCaret { get; init; } = _ => { };
            /// <summary>Send the typed frequency through the path that waits for the radio's answer, and say that answer.</summary>
            public Action<ulong> Apply { get; init; } = _ => { };
            /// <summary>An ordinary tuning step, from the first frequency to the second, said as a step is.</summary>
            public Action<ulong, ulong> StepTune { get; init; } = (_, _) => { };
            /// <summary>The typing sound for a digit.</summary>
            public Action<char> TypingSound { get; init; } = _ => { };
            /// <summary>The entry was taken (the ding, or the typewriter bell).</summary>
            public Action AcceptSound { get; init; } = () => { };
            /// <summary>The entry was refused before anything was sent.</summary>
            public Action RefuseSound { get; init; } = () => { };
            /// <summary>Say a sentence: its text, whether it interrupts, and its subject.</summary>
            public Action<string, bool, string> Say { get; init; } = (_, _, _) => { };
            /// <summary>The apply pause, read at each key.</summary>
            public Func<int> PauseMs { get; init; } = () => FrequencyApplyPause.DefaultMs;
            /// <summary>Run something after a delay, on the window's thread.</summary>
            public Action<int, Action> After { get; init; } = (_, _) => { };
            /// <summary>A frequency as it is spoken.</summary>
            public Func<ulong, string> Spoken { get; init; } = hz => hz.ToString();
        }

        /// <summary>The highest frequency the field can show is 999.999.999 Hz.</summary>
        public const ulong FieldLimitHz = 1_000_000_000UL;

        private readonly Hooks _h;
        private long _lastId;
        private long _generation;
        private object? _connection;
        private int _slice;
        private bool _movingCaret;

        public FrequencyFieldEntry(Hooks hooks) => _h = hooks ?? throw new ArgumentNullException(nameof(hooks));

        /// <summary>A typed change is waiting to apply.</summary>
        public bool Pending { get; private set; }

        /// <summary>The live entry's identity; a new entry gets a new one.</summary>
        public long Id { get; private set; }

        /// <summary>The frequency the slice was on when the entry began.</summary>
        public ulong StartHz { get; private set; }

        /// <summary>The place the typing began on, where the cursor returns.</summary>
        public int StartPlace { get; private set; }

        /// <summary>The frequency as typed so far.</summary>
        public ulong WorkingHz { get; private set; }

        /// <summary>The place under the cursor.</summary>
        public int Cursor { get; private set; }

        /// <summary><paramref name="hz"/> with the digit at <paramref name="place"/> replaced. Pure.</summary>
        public static ulong WithDigit(ulong hz, int place, int digit)
        {
            ulong value = FrequencyFieldPlaces.PlaceValueHz(place);
            if (value == 0 || digit < 0 || digit > 9) return hz;
            ulong old = (hz / value) % 10;
            return hz - old * value + (ulong)digit * value;
        }

        /// <summary>Whether a typed frequency may be sent: more than zero and one the field can show.</summary>
        public static bool Acceptable(ulong hz) => hz > 0 && hz < FieldLimitHz;

        /// <summary>A digit typed with the cursor on <paramref name="caretPlace"/>.</summary>
        public void Digit(int caretPlace, char digit)
        {
            if (digit < '0' || digit > '9') return;
            if (Pending && !StillValid()) Drop();
            int place = FrequencyFieldPlaces.Snap(caretPlace);
            if (!Pending) Begin(place);
            WorkingHz = WithDigit(WorkingHz, place, digit - '0');
            Cursor = FrequencyFieldPlaces.Next(place, +1) ?? place;
            _h.Show(WorkingHz);
            MoveCaret(Cursor);
            _h.TypingSound(digit);
            _h.Say(digit.ToString(), true, SpeechSubject.FrequencyEntryEcho);
            RestartPause();
        }

        /// <summary>
        /// The cursor came to rest on a place by any means (an arrow, Home,
        /// End, a routing press). During an entry it moves the entry's cursor
        /// and restarts the pause; at rest it does nothing.
        /// </summary>
        public void CaretRested(int place)
        {
            if (!Pending || _movingCaret) return;
            Cursor = FrequencyFieldPlaces.Snap(place);
            RestartPause();
        }

        /// <summary>Enter: apply now. False when nothing is pending, so the key is not claimed.</summary>
        public bool Enter()
        {
            if (!Pending) return false;
            ApplyNow();
            return true;
        }

        /// <summary>Escape: cancel. False when nothing is pending, so the key goes on to the window.</summary>
        public bool Escape()
        {
            if (!Pending) return false;
            Cancel(returnCaret: true, interrupt: true);
            return true;
        }

        /// <summary>The cursor or the keyboard focus left the Frequency field: cancel (Q8).</summary>
        public void FieldLeft()
        {
            if (Pending) Cancel(returnCaret: false, interrupt: true);
        }

        /// <summary>
        /// A tuning key by <paramref name="deltaHz"/> during a pending change
        /// (Q10): the entry ends and ONE tune goes out, to the typed value plus
        /// the step, so nothing depends on the order of two answers. False at
        /// rest, so the key tunes as it always does.
        /// </summary>
        public bool TuningKey(long deltaHz)
        {
            if (!Pending) return false;
            if (!StillValid()) { Drop(); return false; }
            long target = (long)WorkingHz + deltaHz;
            End();
            if (target <= 0 || (ulong)target >= FieldLimitHz)
            {
                _h.RefuseSound();
                _h.Show(StartHz);
                return true;
            }
            _h.StepTune(_h.RadioHz(), (ulong)target);
            return true;
        }

        /// <summary>Called on every poll: ends an entry the slice has moved out from under.</summary>
        public void Watch()
        {
            if (Pending && !StillValid()) Drop();
        }

        /// <summary>
        /// What F says during an entry: what has been typed and where the radio
        /// actually is. Null at rest.
        /// </summary>
        public string? Report() => !Pending ? null
            : Lexicon.Get("settings.tuning.entry_pending_report",
                ("typed", _h.Spoken(WorkingHz)), ("radio", _h.Spoken(_h.RadioHz())));

        private void Begin(int place)
        {
            Pending = true;
            Id = ++_lastId;
            StartHz = WorkingHz = _h.RadioHz();
            StartPlace = place;
            _connection = _h.Connection();
            _slice = _h.Slice();
        }

        private bool StillValid()
        {
            var now = _h.Connection();
            return now != null && ReferenceEquals(now, _connection)
                && _h.Slice() == _slice && _h.RadioHz() == StartHz;
        }

        private void RestartPause()
        {
            long id = Id;
            long generation = ++_generation;
            _h.After(FrequencyApplyPause.Normalize(_h.PauseMs()), () => PauseElapsed(id, generation));
        }

        private void PauseElapsed(long id, long generation)
        {
            if (!Pending || id != Id || generation != _generation) return;
            ApplyNow();
        }

        private void ApplyNow()
        {
            if (!StillValid()) { Drop(); return; }
            ulong hz = WorkingHz;
            ulong start = StartHz;
            int startPlace = StartPlace;
            End();
            if (!Acceptable(hz))
            {
                _h.RefuseSound();
                _h.Say(Lexicon.Get("settings.tuning.quick_type_invalid"), true, SpeechSubject.FrequencyEntryState);
                _h.Show(start);
                MoveCaret(startPlace);
                return;
            }
            _h.AcceptSound();
            _h.Apply(hz);
            MoveCaret(startPlace);
        }

        private void Cancel(bool returnCaret, bool interrupt)
        {
            ulong start = StartHz;
            int startPlace = StartPlace;
            End();
            _h.Show(start);
            if (returnCaret) MoveCaret(startPlace);
            _h.Say(Lexicon.Get("settings.tuning.quick_type_cancelled"), interrupt, SpeechSubject.FrequencyEntryState);
        }

        /// <summary>
        /// The slice moved out from under the entry: nothing is sent, and
        /// "Cancelled" is queued behind whatever the thing that moved it says.
        /// </summary>
        private void Drop()
        {
            End();
            _h.Say(Lexicon.Get("settings.tuning.quick_type_cancelled"), false, SpeechSubject.FrequencyEntryState);
        }

        private void End()
        {
            Pending = false;
            ++_generation;
        }

        private void MoveCaret(int place)
        {
            _movingCaret = true;
            try { _h.PutCaret(place); }
            finally { _movingCaret = false; }
        }
    }
}
