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
            /// <summary>
            /// What the field tunes now, as an identity compared with
            /// <see cref="object.Equals(object?)"/>: receive or transmit, the
            /// slice objects, the connection (repair round 1). An entry
            /// belongs to the target it began on and ends, "Cancelled", when it
            /// changes, at an equal frequency too. Null when there is none to
            /// compare, which compares equal to null.
            /// </summary>
            public Func<object?> Target { get; init; } = () => null;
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
            /// <summary>Show the cleared field's typed text in the field, in place of a frequency.</summary>
            public Action<string> ShowText { get; init; } = _ => { };
            /// <summary>The one mechanical clunk of Delete and Backspace (design 4.11).</summary>
            public Action ClunkSound { get; init; } = () => { };
            /// <summary>The record scratch of a cleared field (design 4.11).</summary>
            public Action ClearSound { get; init; } = () => { };
            /// <summary>
            /// The double-tap tolerance, read at each Delete: the operator's own
            /// setting (Settings, Accessibility) unless a test supplies one. Read
            /// here and not in the window's handler file, whose filter keys
            /// retired their double tap and are held to having no tolerance read.
            /// </summary>
            public Func<int> DoubleTapMs { get; init; } = () => AccessibilityConfig.Current.DoubleTapToleranceMs;
            /// <summary>The clock, in milliseconds.</summary>
            public Func<long> NowMs { get; init; } = () => Environment.TickCount64;
            /// <summary>The cleared field's text read as a frequency in hertz, as the Ctrl+F box reads it; null when it does not read.</summary>
            public Func<string, ulong?> ReadTyped { get; init; } = _ => null;
        }

        /// <summary>The most the cleared field takes: the field is twelve characters wide.</summary>
        public const int ClearedFieldWidth = FrequencyFieldPlaces.FieldWidth;

        /// <summary>The highest frequency the field can show is 999.999.999 Hz.</summary>
        public const ulong FieldLimitHz = 1_000_000_000UL;

        private readonly Hooks _h;
        private long _lastId;
        private long _generation;
        private object? _connection;
        private int _slice;
        private object? _target;
        private bool _movingCaret;
        private long? _lastDeleteMs;
        private long _lastClearedKeyMs;
        private string _amountDigits = "";
        private bool _amountValid = true;

        /// <summary>The most digits an amount takes.</summary>
        public const int AmountMaxDigits = 6;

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

        /// <summary>
        /// The field was cleared for entry by a double Delete (design 4.6): it
        /// shows what is typed, has no pause, and waits for Enter or Escape.
        /// </summary>
        public bool Cleared { get; private set; }

        /// <summary>What has been typed into the cleared field.</summary>
        public string TypedText { get; private set; } = "";

        /// <summary>
        /// Amounts (design 4.7): 0 off, +1 adding, -1 subtracting. While they
        /// are on, digits gather into one amount counted in the place under
        /// the cursor. They stay on until underscore, a leading zero, leaving
        /// the field or a connect turns them off (Q6).
        /// </summary>
        public int AmountSign { get; private set; }

        /// <summary>A pending entry is an amount, not a typed change.</summary>
        public bool AmountPending => Pending && _amountDigits.Length > 0;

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
            _lastDeleteMs = null;
            if (Pending && !StillValid()) Drop();
            if (Cleared) { ClearedCharacter(digit); return; }
            if (AmountSign != 0) { AmountDigit(caretPlace, digit); return; }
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
            if (!Pending || _movingCaret || Cleared) return;
            Cursor = FrequencyFieldPlaces.Snap(place);
            if (AmountPending) ShowAmount();
            RestartPause();
        }

        /// <summary>Enter: apply now. False when nothing is pending, so the key is not claimed.</summary>
        public bool Enter()
        {
            if (!Pending) return false;
            _lastDeleteMs = null;
            if (Cleared) ApplyTyped();
            else ApplyNow();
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
            AmountSign = 0;
        }

        /// <summary>
        /// Plus: amounts on, adding (or the sign of a pending amount turned
        /// round). Refused while a typed change or a cleared field is open.
        /// </summary>
        public void Plus() => SetSign(+1);

        /// <summary>Minus: amounts on, subtracting. Refused as plus is.</summary>
        public void Minus() => SetSign(-1);

        /// <summary>
        /// Underscore: amounts off, and said. A pending amount is dropped
        /// unsent. Refused while a typed change or a cleared field is open.
        /// </summary>
        public void Underscore()
        {
            _lastDeleteMs = null;
            if (Pending && !StillValid()) Drop();
            if (Pending && !AmountPending) { _h.RefuseSound(); return; }
            if (AmountPending) { ulong start = StartHz; End(); _h.Show(start); }
            AmountSign = 0;
            _h.Say(Lexicon.Get("settings.tuning.amounts_off"), true, SpeechSubject.FrequencyEntryState);
        }

        /// <summary>
        /// Amounts off without a word, and any pending amount dropped unsent:
        /// on a connect (Q6), when nobody is listening for it.
        /// </summary>
        public void AmountsOff()
        {
            if (AmountPending) End();
            AmountSign = 0;
        }

        /// <summary>
        /// A tuning key by <paramref name="deltaHz"/> during a pending change
        /// (Q10): the entry ends and ONE tune goes out, to the typed value plus
        /// the step, so nothing depends on the order of two answers. False at
        /// rest, so the key tunes as it always does. The key applies the
        /// change, so the cursor goes back to where the typing began, as after
        /// Enter or the pause (design 4.4); after a refusal too.
        /// </summary>
        public bool TuningKey(long deltaHz)
        {
            if (!Pending) return false;
            _lastDeleteMs = null;
            if (!StillValid()) { Drop(); return false; }
            if (Cleared) { _h.RefuseSound(); return true; }
            ulong start = StartHz;
            int startPlace = StartPlace;
            if (AmountPending && !_amountValid)
            {
                End();
                _h.RefuseSound();
                _h.Show(start);
                MoveCaret(startPlace);
                return true;
            }
            long target = (long)WorkingHz + deltaHz;
            End();
            if (target <= 0 || (ulong)target >= FieldLimitHz)
            {
                _h.RefuseSound();
                _h.Show(start);
                MoveCaret(startPlace);
                return true;
            }
            _h.StepTune(_h.RadioHz(), (ulong)target);
            MoveCaret(startPlace);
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
            : !Cleared ? Lexicon.Get("settings.tuning.entry_pending_report",
                ("typed", _h.Spoken(WorkingHz)), ("radio", _h.Spoken(_h.RadioHz())))
            : TypedText.Length == 0 ? Lexicon.Get("settings.tuning.entry_cleared_report_empty",
                ("radio", _h.Spoken(_h.RadioHz())))
            : Lexicon.Get("settings.tuning.entry_cleared_report",
                ("typed", TypedText), ("radio", _h.Spoken(_h.RadioHz())));

        /// <summary>
        /// Any key on the field that is not Delete: two Deletes with another
        /// key between them are not a double press.
        /// </summary>
        public void OtherKey() => _lastDeleteMs = null;

        /// <summary>
        /// Delete (design 4.5 and 4.6): sets the digit under the cursor to zero
        /// and the cursor stays, starting or joining a typed change. A second
        /// press within the double-tap tolerance, with no other key between,
        /// clears the field for entry. An auto-repeat is never the second
        /// press and does nothing at all, so a key held down under NVDA zeroes
        /// one digit. In the cleared field it empties what is typed, and with
        /// nothing typed does nothing and says nothing.
        /// </summary>
        public void Delete(int caretPlace, bool repeat)
        {
            if (repeat) return;
            if (Pending && !StillValid()) Drop();
            // No digit is being set while amounts are on, so there is none to
            // zero; underscore first (design 4.7).
            if (AmountSign != 0) { _lastDeleteMs = null; _h.RefuseSound(); return; }
            long now = _h.NowMs();
            if (Cleared)
            {
                _lastDeleteMs = null;
                if (TypedText.Length == 0) return;
                TypedText = "";
                _lastClearedKeyMs = now;
                _h.ShowText(TypedText);
                _h.ClearSound();
                _h.Say(Lexicon.Get("settings.tuning.entry_cleared"), true, SpeechSubject.FrequencyEntryState);
                return;
            }
            if (Pending && _lastDeleteMs is long last && now - last <= _h.DoubleTapMs())
            {
                _lastDeleteMs = null;
                BecomeCleared(now);
                return;
            }
            int place = FrequencyFieldPlaces.Snap(caretPlace);
            if (!Pending) Begin(place);
            WorkingHz = WithDigit(WorkingHz, place, 0);
            Cursor = place;
            _h.Show(WorkingHz);
            MoveCaret(place);
            _h.ClunkSound();
            _h.Say("0", true, SpeechSubject.FrequencyEntryEcho);
            // The zero is shown and said at once, but a Delete never tunes
            // before the window for its second press has closed (repair round
            // 1, the Codex check's blocker 2): the apply pause and the
            // double-tap tolerance are separate settings, and with a 500 ms
            // pause under a 1000 ms tolerance the first Delete used to tune
            // before the second could clear. Enter still applies at once.
            RestartPause(atLeastMs: _h.DoubleTapMs());
            _lastDeleteMs = now;
        }

        /// <summary>
        /// Backspace (design 4.5): sets the digit to the LEFT of the cursor to
        /// zero and moves onto it, so repeated presses walk left. On the first
        /// place there is nothing to the left: refused, and nothing starts or
        /// restarts. In the cleared field it removes the last character typed,
        /// and with nothing typed is refused.
        /// </summary>
        public void Backspace(int caretPlace)
        {
            _lastDeleteMs = null;
            if (Pending && !StillValid()) Drop();
            if (Cleared)
            {
                if (TypedText.Length == 0) { _h.RefuseSound(); return; }
                TypedText = TypedText.Substring(0, TypedText.Length - 1);
                _lastClearedKeyMs = _h.NowMs();
                _h.ShowText(TypedText);
                _h.ClunkSound();
                return;
            }
            if (AmountSign != 0)
            {
                // Backspace removes the last digit of a pending amount; with
                // none pending there is nothing to remove.
                if (!AmountPending) { _h.RefuseSound(); return; }
                _amountDigits = _amountDigits.Substring(0, _amountDigits.Length - 1);
                _h.ClunkSound();
                if (_amountDigits.Length == 0)
                {
                    ulong start = StartHz;
                    End();
                    _h.Show(start);
                    MoveCaret(Cursor);
                    return;
                }
                ShowAmount();
                RestartPause();
                return;
            }
            int place = FrequencyFieldPlaces.Snap(caretPlace);
            if (FrequencyFieldPlaces.Next(place, -1) is not int left)
            {
                _h.RefuseSound();
                _h.Say(Lexicon.Get("settings.tuning.entry_nothing_left"), true, SpeechSubject.FrequencyEntryState);
                return;
            }
            if (!Pending) Begin(place);
            WorkingHz = WithDigit(WorkingHz, left, 0);
            Cursor = left;
            _h.Show(WorkingHz);
            MoveCaret(left);
            _h.ClunkSound();
            _h.Say("0", true, SpeechSubject.FrequencyEntryEcho);
            RestartPause();
        }

        /// <summary>
        /// Period or comma. They do nothing on the Frequency field (ruled by
        /// Noel 2026-12-16 17:23) except in the cleared field, which reads its
        /// text as the Ctrl+F box does: there the period is the decimal point
        /// and the comma groups thousands.
        /// </summary>
        public void Punctuation(char ch)
        {
            if (ch != '.' && ch != ',') return;
            _lastDeleteMs = null;
            if (Pending && !StillValid()) Drop();
            if (Cleared) ClearedCharacter(ch);
        }

        /// <summary>
        /// Left, Right, Home or End on the field: refused in the cleared field,
        /// which has no cursor to move. False otherwise, so they move the
        /// cursor as they always do.
        /// </summary>
        public bool NavigationKey()
        {
            _lastDeleteMs = null;
            if (!Pending || !Cleared) return false;
            if (!StillValid()) { Drop(); return false; }
            _h.RefuseSound();
            return true;
        }

        private void Begin(int place)
        {
            Pending = true;
            Id = ++_lastId;
            StartHz = WorkingHz = _h.RadioHz();
            StartPlace = place;
            _connection = _h.Connection();
            _slice = _h.Slice();
            _target = _h.Target();
        }

        private bool StillValid()
        {
            var now = _h.Connection();
            return now != null && ReferenceEquals(now, _connection)
                && _h.Slice() == _slice && Equals(_h.Target(), _target)
                && _h.RadioHz() == StartHz;
        }

        private void RestartPause(int atLeastMs = 0)
        {
            long id = Id;
            long generation = ++_generation;
            int ms = System.Math.Max(FrequencyApplyPause.Normalize(_h.PauseMs()), atLeastMs);
            // While a first Delete's mark is live its second press may still
            // come, so no re-arm of the pause may fall before the first
            // Delete's own deadline (repair round 2, the Codex entry
            // recheck's blocker): a caret move used to restart the plain
            // pause and let the zero tune before the second Delete could
            // clear. A genuine key clears the mark first and is unaffected.
            if (_lastDeleteMs is long mark)
            {
                long untilWindowCloses = mark + _h.DoubleTapMs() - _h.NowMs();
                if (untilWindowCloses > ms) ms = (int)untilWindowCloses;
            }
            _h.After(ms, () => PauseElapsed(id, generation));
        }

        private void PauseElapsed(long id, long generation)
        {
            if (!Pending || id != Id || generation != _generation) return;
            ApplyNow();
        }

        private void ApplyNow()
        {
            if (!StillValid()) { Drop(); return; }
            if (AmountPending && !_amountValid)
            {
                ulong was = StartHz;
                int wasPlace = StartPlace;
                End();
                _h.RefuseSound();
                _h.Say(Lexicon.Get("settings.tuning.quick_type_invalid"), true, SpeechSubject.FrequencyEntryState);
                _h.Show(was);
                MoveCaret(wasPlace);
                return;
            }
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

        private void SetSign(int sign)
        {
            _lastDeleteMs = null;
            if (Pending && !StillValid()) Drop();
            if (Pending && !AmountPending) { _h.RefuseSound(); return; }
            AmountSign = sign;
            _h.Say(Lexicon.Get(sign > 0 ? "settings.tuning.amounts_adding" : "settings.tuning.amounts_subtracting"),
                true, SpeechSubject.FrequencyEntryState);
            if (AmountPending) { ShowAmount(); RestartPause(); }
        }

        /// <summary>
        /// A digit while amounts are on: it joins the amount, the cursor does
        /// not move, and the field shows the result. The first digit of every
        /// amount is said with its sign; a leading zero turns amounts off
        /// instead (Q6), since an amount never needs one.
        /// </summary>
        private void AmountDigit(int caretPlace, char digit)
        {
            if (!AmountPending && digit == '0')
            {
                AmountSign = 0;
                _h.Say(Lexicon.Get("settings.tuning.amounts_off"), true, SpeechSubject.FrequencyEntryState);
                return;
            }
            if (_amountDigits.Length >= AmountMaxDigits) { _h.RefuseSound(); return; }
            bool first = !AmountPending;
            if (first)
            {
                Begin(FrequencyFieldPlaces.Snap(caretPlace));
                Cursor = StartPlace;
            }
            _amountDigits += digit;
            ShowAmount();
            _h.TypingSound(digit);
            string echo = !first ? digit.ToString()
                : Lexicon.Get(AmountSign > 0 ? "settings.tuning.amount_first_plus" : "settings.tuning.amount_first_minus",
                    ("digit", digit.ToString()));
            _h.Say(echo, true, SpeechSubject.FrequencyEntryEcho);
            RestartPause();
        }

        /// <summary>The pending amount's result, from the starting frequency, shown with the cursor held.</summary>
        private void ShowAmount()
        {
            long amount = long.Parse(_amountDigits, System.Globalization.CultureInfo.InvariantCulture);
            long target = (long)StartHz + AmountSign * amount * (long)FrequencyFieldPlaces.PlaceValueHz(Cursor);
            _amountValid = target > 0 && (ulong)target < FieldLimitHz;
            WorkingHz = _amountValid ? (ulong)target : StartHz;
            _h.Show(WorkingHz);
            MoveCaret(Cursor);
        }

        private void BecomeCleared(long now)
        {
            Cleared = true;
            TypedText = "";
            ++_generation;                  // the cleared field has no pause
            _lastClearedKeyMs = now;
            _h.ShowText(TypedText);
            _h.ClearSound();
            _h.Say(Lexicon.Get("settings.tuning.entry_cleared"), true, SpeechSubject.FrequencyEntryState);
        }

        /// <summary>
        /// A digit, period or comma typed into the cleared field. After a gap
        /// longer than the apply pause the whole entry so far is said, not the
        /// character alone (Q14): the guard against an entry left open and
        /// forgotten, which has no clock of its own.
        /// </summary>
        private void ClearedCharacter(char ch)
        {
            if (TypedText.Length >= ClearedFieldWidth) { _h.RefuseSound(); return; }
            long now = _h.NowMs();
            bool longGap = now - _lastClearedKeyMs > FrequencyApplyPause.Normalize(_h.PauseMs());
            _lastClearedKeyMs = now;
            TypedText += ch;
            _h.ShowText(TypedText);
            _h.TypingSound(ch);
            string echo = longGap ? Lexicon.Get("settings.tuning.entry_so_far", ("typed", TypedText))
                : ch == '.' ? Lexicon.Get("settings.tuning.quick_type_point")
                : ch == ',' ? Lexicon.Get("settings.tuning.entry_comma")
                : ch.ToString();
            _h.Say(echo, true, SpeechSubject.FrequencyEntryEcho);
        }

        /// <summary>
        /// Enter in the cleared field: nothing typed cancels (Q20); text that
        /// does not read as a frequency is refused and the old frequency
        /// returns; otherwise it applies as a typed change does.
        /// </summary>
        private void ApplyTyped()
        {
            if (!StillValid()) { Drop(); return; }
            if (TypedText.Length == 0) { Cancel(returnCaret: true, interrupt: true); return; }
            ulong? hz = _h.ReadTyped(TypedText);
            ulong start = StartHz;
            int startPlace = StartPlace;
            End();
            if (hz is not ulong typed || !Acceptable(typed))
            {
                _h.RefuseSound();
                _h.Say(Lexicon.Get("settings.tuning.quick_type_invalid"), true, SpeechSubject.FrequencyEntryState);
                _h.Show(start);
                MoveCaret(startPlace);
                return;
            }
            _h.AcceptSound();
            _h.Apply(typed);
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
            Cleared = false;
            TypedText = "";
            _amountDigits = "";
            _amountValid = true;
            _lastDeleteMs = null;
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
