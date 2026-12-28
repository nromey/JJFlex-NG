using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using Radios;

namespace JJFlexWpf.Controls;

/// <summary>
/// Focusable value control for ScreenFieldsPanel.
/// Shows "Label: Value" text, adjustable via Up/Down arrow keys.
/// NVDA reads AutomationProperties.Name on focus; Speak() announces value changes.
/// </summary>
public partial class ValueFieldControl : UserControl, ValueFieldControl.ReaderAway.IStaleName
{
    private string _label = "";
    private int _value;
    private int _min;
    private int _max = 100;
    private int _step = 5;
    private bool _suppressEvents;
    private bool _numberEntryMode;
    private string _numberBuffer = "";
    // QB Track I — sign state for typed entry on negative-capable fields.
    // Minus toggles this; it applies to the whole buffer at confirm time.
    private bool _numberNegative;

    // The field a number is waiting in, or null. One at a time: a field that
    // loses the keyboard drops its number (#1574).
    [ThreadStatic] private static ValueFieldControl? t_numberWaitingIn;

    /// <summary>
    /// A number has been typed and not finished in the field with the
    /// keyboard. A window asks before it gives Escape a meaning of its own.
    /// </summary>
    internal static bool ANumberIsWaiting => t_numberWaitingIn != null;

    /// <summary>
    /// A window with keys of its own calls this before it acts on any: a key
    /// that is no part of a number drops a waiting one first. Never for Escape,
    /// held with a modifier or not: unkeying and stopping come before anything
    /// a field does, and the field drops its number when the key reaches it.
    /// </summary>
    internal static void BeforeAWindowActsOn(KeyEventArgs e)
    {
        if (RealKey(e) != Key.Escape && t_numberWaitingIn is { } field && !PartOfANumber(RealKey(e), Keyboard.Modifiers))
            field.DropTypedNumber("a key that is no part of a number");
    }

    /// <summary>
    /// This Escape is on its way to a field with a number half typed, which
    /// cancels the number with it. A window that closes on Escape asks first
    /// and leaves this one alone. It asks about the field the key is going to,
    /// not only whether a number waits, so no number left behind anywhere can
    /// ever keep a window from closing.
    /// </summary>
    internal static bool EscapeIsForANumber(KeyEventArgs e) =>
        t_numberWaitingIn is { } field && e.Key == Key.Escape && PartOfANumber(e.Key, Keyboard.Modifiers)
        && e.OriginalSource is System.Windows.Media.Visual at && field.IsAncestorOf(at);

    private static Key RealKey(KeyEventArgs e) => e.Key == Key.System ? e.SystemKey : e.Key;

    /// <summary>Fired when user adjusts the value via keyboard.</summary>
    public event EventHandler<int>? ValueChanged;

    public ValueFieldControl()
    {
        InitializeComponent();
        // Taken keys too: a key a window took on its way here (talk, Escape
        // that unkeyed, a command) ends a number half typed (#1574).
        AddHandler(PreviewKeyDownEvent, new KeyEventHandler(OnPreviewKeyDown), handledEventsToo: true);
    }

    /// <summary>Human-readable label (e.g., "Volume").</summary>
    public string Label
    {
        get => _label;
        set
        {
            _label = value;
            // During typed entry the field shows, and is named by, the digits
            // being typed; a label change keeps that rather than putting the
            // old value back on screen and in the name mid-entry.
            if (_numberEntryMode) UpdateNumberEntryDisplay();
            else UpdateDisplay();
        }
    }

    /// <summary>Current value.</summary>
    public int Value
    {
        get => _value;
        set
        {
            if (_value == value) return;
            _value = Math.Clamp(value, _min, _max);

            // This setter is the POLLING path - the radio echoes its own value
            // back for every step of a sweep, many times a second.
            //
            // UpdateDisplay() renames the control, and renaming a FOCUSED
            // control makes the screen reader announce it unprompted. So while
            // the operator swept a value, the radio's echo drove a second voice
            // on top of our own coalesced announcement - heard as clicks and
            // ticks, and invisible in our trace because we never called Speak
            // for it. Diagnosed 2026-08-18 after three wrong guesses at the
            // coalescer.
            //
            // While focused: visual only. The name is refreshed on focus entry
            // (OnGotFocus) and by our own announcements, which are the moments
            // it is safe to change it.
            //
            // While unfocused: rename freely. Nobody is listening to this
            // control, and leaving the name stale would mean the next focus
            // landing announced an out-of-date value.
            //
            // And while a native menu holds the reader (#980): WPF keyboard
            // focus never leaves this field when the menu bar or a native
            // popup menu opens, so OnGotFocus does not run when the menu
            // closes, yet the reader reads this field again then. See
            // ReaderAway.
            // During typed entry the field shows the digits being typed: a
            // value arriving now (the radio's echo, a poll) is taken, and shown
            // when the entry ends, but it does not put the old number back on
            // screen or in the name between the operator's digits.
            if (_numberEntryMode) ReaderAway.Stale(this);
            else if (IsKeyboardFocusWithin && !ReaderAway.RenameWhileFocused) UpdateVisual();
            else UpdateDisplay();
        }
    }

    /// <summary>Minimum allowed value.</summary>
    public int Min
    {
        get => _min;
        set { _min = value; }
    }

    /// <summary>Maximum allowed value.</summary>
    public int Max
    {
        get => _max;
        set { _max = value; }
    }

    /// <summary>Step size for Up/Down adjustment.</summary>
    public int Step
    {
        get => _step;
        set { _step = value; }
    }

    /// <summary>
    /// Step size for Shift+Up / Shift+Down. Defaults to 1, which every
    /// field had hardcoded until #565. A field whose radio-side resolution
    /// is coarser than 1 — VOX delay moves in 20 ms steps — sets this to
    /// that resolution, so a fine press never shows a number the radio
    /// rounds away and the next poll snaps back.
    /// </summary>
    public int FineStep { get; set; } = 1;

    /// <summary>
    /// When true, Up, Page Up and End move the number DOWN, and Down, Page Down
    /// and Home move it up. False (the default) is what every field has always
    /// done. For a field whose direction follows a switch elsewhere: the noise
    /// floor's (#1019, <see cref="NoiseController.UpRaisesFloor"/>), so the
    /// transmit floor and the Noise Profiles floors turn around with the noise
    /// layer and Home when that switch is flipped.
    /// </summary>
    public bool UpLowers { get; set; }

    /// <summary>
    /// QB Track I — decimal display mode. 0 (default) keeps legacy integer
    /// behavior. N &gt; 0 means Value is carried in scaled integer units
    /// (e.g. 2 → hundredths: Value 550 displays and speaks as "5.50"). Typed
    /// entry accepts a decimal point in this mode. Used for transverter drive
    /// power in centi-dBm.
    /// </summary>
    public int DecimalPlaces { get; set; }

    /// <summary>
    /// QB Track I — unit suffix appended to display and speech (e.g. "dBm").
    /// Empty (default) keeps legacy unlabeled output. The unit rides every
    /// announcement so the operator always hears which scale they're on.
    /// </summary>
    public string Unit { get; set; } = "";

    /// <summary>Format the scaled integer value for display/speech per DecimalPlaces.</summary>
    private string FormatValue(int value)
    {
        if (DecimalPlaces <= 0) return value.ToString();
        double scale = System.Math.Pow(10, DecimalPlaces);
        return (value / scale).ToString("F" + DecimalPlaces,
            System.Globalization.CultureInfo.InvariantCulture);
    }

    private string UnitSuffix => string.IsNullOrEmpty(Unit) ? "" : " " + ValueFieldRules.UnitFor(FormatValue(_value), Unit);

    /// <summary>
    /// The lowest value an OPERATOR can reach, asked at each press; null is the
    /// field's minimum. It can sit above <see cref="Min"/> so the field can
    /// still show what a radio reports below it: <see cref="Value"/> clamps to
    /// Min, not to this, and nothing here writes to the radio because of what
    /// it reads.
    /// </summary>
    public Func<int>? OperatorFloor { get; set; }

    private int LowestForOperator => Math.Max(_min, OperatorFloor?.Invoke() ?? _min);

    /// <summary>
    /// The highest value an OPERATOR can reach, asked at each press; null is the
    /// field's maximum (the transmit power caps, #1161). The arrows, Page Up and
    /// End stop there and a typed value above it is not taken; the field still
    /// shows whatever the radio reports. The floor wins where the two cross.
    /// </summary>
    public Func<int>? OperatorCeiling { get; set; }

    /// <summary>Why the field stops at <see cref="OperatorCeiling"/>, as a clause the
    /// field adds to its own sentence there; null adds nothing.</summary>
    public Func<string?>? OperatorCeilingReason { get; set; }

    private int HighestForOperator => Math.Max(LowestForOperator, Math.Min(_max, OperatorCeiling?.Invoke() ?? _max));

    /// <summary>
    /// Asked about a typed value before it is clamped: return a sentence to
    /// refuse the value, or null to take it. A refused entry is said aloud and
    /// the field keeps the value it had. Null, the default, is what every field
    /// has always done: a value past either end clamps to that end.
    /// </summary>
    public Func<int, string?>? TypedValueRefusal { get; set; }

    /// <summary>
    /// For a field whose write goes through an applied write and is said from
    /// what the radio set (#747, round nine of the 2026-11-06 junk box: the
    /// transmit filter fields on Home and in the Audio Workshop). The field
    /// still moves its display at once, but never announces the number it
    /// asked for: not on a step, not on a held key, not on typed entry. Its
    /// host says the applied result instead, so there is one speaker and the
    /// last word cannot be a number the radio did not take. Arriving against
    /// an end still speaks, because nothing is written then.
    /// </summary>
    public bool SpeaksOnlyTheAppliedResult { get; set; }

    private bool _changeRefused;

    /// <summary>
    /// Called by a host from inside its <see cref="ValueChanged"/> handler when
    /// the change it was just handed was refused and the reason has been said
    /// (#1530): the field shows <paramref name="actual"/> again and says
    /// nothing about this change, now or later. A value still waiting to be
    /// spoken from the press before goes too: it would land on the reason.
    /// </summary>
    public void ShowRefusedChange(int actual)
    {
        _changeRefused = true;
        ScreenReaderOutput.RetireLatest(ValueSubject);
        Value = actual;
    }

    /// <summary>Hand the operator's change to the host. False when the host refused it.</summary>
    private bool HostTookTheChange()
    {
        _changeRefused = false;
        ValueChanged?.Invoke(this, _value);
        return !_changeRefused;
    }

    /// <summary>
    /// For a <see cref="SpeaksOnlyTheAppliedResult"/> field: what a press
    /// against the end says, given whether it is the minimum. The host says
    /// the APPLIED value with the boundary word (round eleven of the
    /// 2026-11-06 junk box, Codex's end-stop blocker): the field's own value
    /// can be optimistic, ahead of what the radio took.
    /// </summary>
    public Action<bool>? AppliedEndStop { get; set; }

    /// <summary>
    /// Set to true during poll updates to suppress ValueChanged events and speech.
    /// </summary>
    public bool SuppressEvents
    {
        get => _suppressEvents;
        set => _suppressEvents = value;
    }

    /// <summary>
    /// Configure all properties at once. Use during initialization — and for
    /// live re-configuration when a field changes personality (the TX power
    /// field flips between integer watts and decimal dBm when the TX antenna
    /// moves on/off the transverter port).
    /// </summary>
    public void Setup(string label, int min, int max, int step, int initialValue = 0,
                      int decimalPlaces = 0, string unit = "")
    {
        _label = label;
        _min = min;
        _max = max;
        _step = step;
        DecimalPlaces = decimalPlaces;
        Unit = unit;
        // Cancel any in-flight typed entry — the old buffer's scale no longer applies.
        ForgetTypedNumber();
        _value = Math.Clamp(initialValue, min, max);
        UpdateDisplay();
    }

    /// <summary>
    /// Full update: visual text + AutomationProperties.Name.
    /// Use on setup and focus entry. Avoid during value changes (causes double-speak).
    /// </summary>
    private void UpdateDisplay()
    {
        string text = Lexicon.Get("audio.field.display",
            ("label", _label), ("value", FormatValue(_value)), ("unit", UnitSuffix));
        DisplayText.Text = text;
        AutomationProperties.SetName(this, text);
        ReaderAway.Fresh(this);
    }

    /// <summary>
    /// Visual-only update: changes the TextBlock but NOT AutomationProperties.Name,
    /// so NVDA doesn't auto-announce the Name change (Speak() handles it instead).
    /// </summary>
    private void UpdateVisual()
    {
        DisplayText.Text = Lexicon.Get("audio.field.display",
            ("label", _label), ("value", FormatValue(_value)), ("unit", UnitSuffix));
        // The name now trails the number; it is brought up to date the next
        // time it is safe to rename (focus entry, or a native menu, below).
        ReaderAway.Stale(this);
    }

    /// <summary>Bring a trailing name up to date. Not during typed entry,
    /// whose name is the digits being typed.</summary>
    void ReaderAway.IStaleName.RefreshStaleName()
    {
        if (_numberEntryMode) return;
        UpdateDisplay();
    }

    /// <summary>
    /// The shell calls this when a native menu loop starts (the menu bar, or a
    /// native popup menu): <c>WM_ENTERMENULOOP</c> in BridgeForm.
    /// </summary>
    public static void NativeMenuLoopStarted()
    {
        ReaderAway.MenuStarted();
        s_settle ??= CreateSettleTimer();
        s_settle.Stop();
        s_settle.Start();
    }

    /// <summary>The shell calls this when the native menu loop ends
    /// (<c>WM_EXITMENULOOP</c>).</summary>
    public static void NativeMenuLoopEnded()
    {
        s_settle?.Stop();
        ReaderAway.MenuEnded();
    }

    private static System.Windows.Threading.DispatcherTimer? s_settle;

    private static System.Windows.Threading.DispatcherTimer CreateSettleTimer()
    {
        // The native menu loop dispatches posted and timer messages, which is
        // how the radio's values keep arriving while a menu is open, so this
        // ticks inside the loop too.
        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(ReaderAway.SettleMs),
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            ReaderAway.Settled();
        };
        return timer;
    }

    /// <summary>
    /// #980: when the reader is somewhere else while WPF keyboard focus stays
    /// on a field, so the field's name can be brought up to date silently.
    /// </summary>
    /// <remarks>
    /// <para><b>The hole.</b> A focused field updates only its visible text as
    /// values arrive (an arrow press, or the radio's echo), because renaming a
    /// focused control makes the reader speak it unprompted. The name is
    /// refreshed on focus entry. But a native menu does not move WPF keyboard
    /// focus: the field stays focused throughout, <see cref="OnGotFocus"/>
    /// never runs, and when the menu closes the reader reads the field's
    /// name again, still carrying the old number.</para>
    /// <para><b>The fix, ruled shape (b), Noel 2026-11-07:</b> the name stays
    /// "label: number" and is current when focus comes back from the menu. It
    /// is brought up to date WHILE the menu holds the reader, once the reader
    /// has had <see cref="SettleMs"/> to move into it, and any value arriving
    /// after that renames at once. A menu closed before it settled (a quick
    /// open and cancel) is brought up to date as its loop ends, in the
    /// shell's exit message and before focus is given back, while the reader
    /// is still in the menu (<see cref="MenuEnded"/>, repair one). Renaming
    /// later than that, once the reader is back on the field, is what would
    /// be heard twice. A value that arrives after the menu has closed still
    /// waits for the next safe moment, as it did before.</para>
    /// <para><b>Switching to shape (a)</b> (the label as the name, the number
    /// as a UIA value) would change <see cref="UpdateDisplay"/> to set the
    /// label alone, give <c>LeafControlAutomationPeer</c> a value provider and
    /// raise its value-changed event, and retire this class and the two calls
    /// in BridgeForm's menu-loop handling.</para>
    /// <para>Every member runs on the UI thread: the value setter, the
    /// WinForms window procedure and the dispatcher timer share it.</para>
    /// </remarks>
    internal static class ReaderAway
    {
        /// <summary>How long after a menu opens the reader is taken to be in
        /// it. A menu item's focus event follows the loop's start within a
        /// frame or two; this is generous so the rename is never heard.</summary>
        internal const int SettleMs = 250;

        internal interface IStaleName
        {
            void RefreshStaleName();
        }

        private static WeakReference<IStaleName>? s_stale;
        private static bool s_inMenu;
        private static bool s_settled;

        /// <summary>A focused field may rename now: a menu holds the reader.</summary>
        internal static bool RenameWhileFocused => s_inMenu && s_settled;

        internal static void Stale(IStaleName field) => s_stale = new WeakReference<IStaleName>(field);

        internal static void Fresh(IStaleName field)
        {
            if (s_stale != null && s_stale.TryGetTarget(out IStaleName? held) && ReferenceEquals(held, field))
                s_stale = null;
        }

        internal static void MenuStarted()
        {
            s_inMenu = true;
            s_settled = false;
        }

        internal static void Settled()
        {
            if (!s_inMenu) return;
            s_settled = true;
            if (s_stale != null && s_stale.TryGetTarget(out IStaleName? field))
            {
                s_stale = null;
                field.RefreshStaleName();
            }
        }

        /// <summary>
        /// The menu loop ended. A name still trailing here belongs to a menu
        /// closed before it settled, and is brought up to date NOW (#980
        /// repair one, Codex's blocker): a quick open and cancel otherwise
        /// left the old number for the reader to read on its way back.
        /// </summary>
        /// <remarks>
        /// This runs in the shell's <c>WM_EXITMENULOOP</c>, before the shell
        /// hands the message on and before it gives focus back, so the reader
        /// is still in the menu: it reads the field only once the menu's end
        /// reaches it, and that read cannot be answered until this has
        /// returned, so it reads the current number. A settled menu leaves
        /// nothing trailing (values arriving after the settle rename at once),
        /// so this renames only after a short menu.
        /// </remarks>
        internal static void MenuEnded()
        {
            bool wasInMenu = s_inMenu;
            s_inMenu = false;
            s_settled = false;
            if (wasInMenu && s_stale != null && s_stale.TryGetTarget(out IStaleName? field))
            {
                s_stale = null;
                field.RefreshStaleName();
            }
        }

        /// <summary>
        /// Keyboard focus has left this field (#1013): a dialog opened over
        /// it, the app lost the foreground (Alt+Tab), or focus moved on. Its
        /// name, if it trails the number, is brought up to date now, while the
        /// reader is somewhere else, by the rule <see cref="StatusTextName"/>
        /// uses (<see cref="StatusTextName.RenamesNow"/>). Logical focus stays
        /// on the field across a dialog or Alt+Tab, so <c>OnGotFocus</c> does
        /// not run on the way back and could not refresh it then.
        /// </summary>
        internal static void KeyboardFocusLeft(IStaleName field, bool hasKeyboardFocus)
        {
            if (!StatusTextName.RenamesNow(hasKeyboardFocus)) return;
            if (s_stale != null && s_stale.TryGetTarget(out IStaleName? held) && ReferenceEquals(held, field))
            {
                s_stale = null;
                field.RefreshStaleName();
            }
        }

        /// <summary>For tests: forget everything.</summary>
        internal static void Reset()
        {
            s_stale = null;
            s_inMenu = false;
            s_settled = false;
        }
    }

    /// <summary>
    /// Whether a key belongs to a number being typed: the keys that build it,
    /// Enter and Escape that end it, and a modifier or lock key on its own,
    /// which has not done anything yet.
    /// </summary>
    internal static bool PartOfANumber(Key key, ModifierKeys mods)
    {
        if (DoesNothingAlone(key)) return true;
        if ((mods & ~ModifierKeys.Shift) != 0) return false;
        return key is (>= Key.D0 and <= Key.D9) or (>= Key.NumPad0 and <= Key.NumPad9)
            or Key.OemMinus or Key.Subtract or Key.OemPeriod or Key.Decimal
            or Key.Back or Key.Enter or Key.Escape;
    }

    private static bool DoesNothingAlone(Key key) => key is Key.LeftShift or Key.RightShift
        or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin
        or Key.CapsLock or Key.NumLock;

    private void ForgetTypedNumber()
    {
        _numberEntryMode = false;
        _numberBuffer = "";
        _numberNegative = false;
        if (ReferenceEquals(t_numberWaitingIn, this)) t_numberWaitingIn = null;
    }

    /// <summary>
    /// Drop a number typed and not finished, so it can never join the next one
    /// (#1574: 3, Escape, 5 was taken as 35). Nothing is written, and only
    /// Escape says so.
    /// </summary>
    private void DropTypedNumber(string how, bool say = false)
    {
        if (!_numberEntryMode) return;
        ForgetTypedNumber();
        EndEntryEchoes(how);
        if (say) ScreenReaderOutput.Speak(Lexicon.Get("audio.field.cancelled"), VerbosityLevel.Terse);
        UpdateDisplay();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled)
        {
            if (!DoesNothingAlone(RealKey(e))) DropTypedNumber("a key taken before the field");
            return;
        }

        // Number entry mode: intercept digits, backspace, enter, escape
        if (_numberEntryMode)
        {
            if (!PartOfANumber(RealKey(e), Keyboard.Modifiers))
                DropTypedNumber("a key that is no part of a number");
            else if (HandleNumberEntryKey(e.Key))
            {
                e.Handled = true;
                return;
            }
        }

        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        // A key that could not continue a number cannot start one (#1574):
        // Ctrl+7 dropped the number waiting and then began the next with a 7.
        bool ofANumber = PartOfANumber(RealKey(e), Keyboard.Modifiers);
        int up = UpLowers ? -1 : 1;

        switch (e.Key)
        {
            case Key.Up:
                // Up = configured Step (default 5); Shift+Up = FineStep (default 1) as fine-grain escape hatch.
                AdjustValue(up * (shift ? FineStep : _step));
                e.Handled = true;
                break;

            case Key.Down:
                // Down = configured Step (default 5); Shift+Down = FineStep (default 1) as fine-grain escape hatch.
                AdjustValue(-up * (shift ? FineStep : _step));
                e.Handled = true;
                break;

            case Key.PageUp:
                AdjustValue(up * 10);
                e.Handled = true;
                break;

            case Key.PageDown:
                AdjustValue(-up * 10);
                e.Handled = true;
                break;

            case Key.Home:
                SetValue(UpLowers ? _max : LowestForOperator);
                e.Handled = true;
                break;

            case Key.End:
                SetValue(UpLowers ? LowestForOperator : _max);
                e.Handled = true;
                break;

            // Digit keys auto-enter number mode (4.4)
            case Key.D0: case Key.D1: case Key.D2: case Key.D3: case Key.D4:
            case Key.D5: case Key.D6: case Key.D7: case Key.D8: case Key.D9:
            case Key.NumPad0: case Key.NumPad1: case Key.NumPad2: case Key.NumPad3: case Key.NumPad4:
            case Key.NumPad5: case Key.NumPad6: case Key.NumPad7: case Key.NumPad8: case Key.NumPad9:
                if (!shift && ofANumber) // Don't trigger on Shift+digit (special chars)
                {
                    BeginNumberEntry(e.Key);
                    e.Handled = true;
                }
                break;

            // Minus can START entry on negative-capable fields ("-8" must be
            // typeable from the first keystroke — QB Track A, Noel live find on
            // RX RF gain; refusal speech per QB Track I). OemMinus with Shift
            // is underscore, so only the unshifted key counts.
            case Key.OemMinus:
                if (!shift && ofANumber)
                {
                    if (_min < 0)
                        BeginNumberEntry(e.Key);
                    else
                        RejectEntryKey(Lexicon.Get("audio.field.no_negative", ("label", _label)));
                    e.Handled = true;
                }
                break;

            // NumPad Subtract is minus regardless of Shift (QB Track A).
            case Key.Subtract:
                if (!ofANumber) break;
                if (_min < 0)
                    BeginNumberEntry(e.Key);
                else
                    RejectEntryKey(Lexicon.Get("audio.field.no_negative", ("label", _label)));
                e.Handled = true;
                break;

            // QB Track I — decimal point can START entry on decimal fields
            // (".5" dBm). Integer fields speak the refusal.
            case Key.OemPeriod: case Key.Decimal:
                if (!shift && ofANumber)
                {
                    if (DecimalPlaces > 0)
                        BeginNumberEntry(e.Key);
                    else
                        RejectEntryKey(Lexicon.Get("audio.field.whole_numbers_only", ("label", _label)));
                    e.Handled = true;
                }
                break;
        }
    }

    /// <summary>
    /// Begin typed-entry mode and process the triggering key (a digit, minus
    /// on signed fields, or point on decimal fields). Rejection of
    /// inapplicable starters happens at the call sites so every refusal
    /// speaks — the one surviving copy of the Track A / Track I seam.
    /// </summary>
    private void BeginNumberEntry(Key firstKey)
    {
        _numberEntryMode = true;
        t_numberWaitingIn = this;
        _numberBuffer = "";
        _numberNegative = false;
        // A value still owed from before (the last entry's "Bench level 150",
        // a swept value) describes a number about to be replaced. Retired
        // before the interrupt below, or the interrupt cuts it and the
        // arbiter replays it between the new digits: typing 100 over 150 was
        // heard as "entering 10", "Bench level 150", "0" (#1023 item 5).
        // Both stages (repair one): a swept value still WAITING in the
        // coalescer is not handed over yet, so Supersede cannot see it, and
        // its timer later spoke the old number between the new digits. The
        // field's Latest key is its value subject.
        ScreenReaderOutput.RetireLatest(ValueSubject);
        ScreenReaderOutput.Supersede(ValueSubject, "a new value being typed");
        ScreenReaderOutput.Speak(Lexicon.Get("audio.field.enter_value", ("label", _label)), interrupt: true);
        HandleNumberEntryKey(firstKey);
    }

    /// <summary>
    /// What an announcement of this field's VALUE is about, for the speech
    /// arbiter (#503): the committed value and the swept value carry it, so
    /// a committed value still queued when a sweep starts is covered by the
    /// sweep. It is also this field's Latest coalesce key; the two were
    /// always the same identity and now have one spelling.
    /// </summary>
    private string ValueSubject => Radios.Speech.SpeechSubject.ValueField(_label);

    /// <summary>
    /// What a keystroke echo during number entry is about. Its own subject,
    /// not <see cref="ValueSubject"/>: a digit must not supersede the digit
    /// before it, or an interrupt mid-entry would re-speak a lone "5" over a
    /// field that reads 15. The echoes are retired together when the entry
    /// ends — see <see cref="EndEntryEchoes"/> — which is what makes a queued
    /// "1" and "5" worthless once "Tune Power 15" has been handed over. On
    /// 2026-09-01 that pair was dropped fifteen times, correctly, by luck of
    /// arithmetic against a 1,600 ms bound; now it is dropped because the
    /// value covers it, whatever the clock says.
    /// </summary>
    private string EntrySubject => Radios.Speech.SpeechSubject.ValueEntry(_label);

    /// <summary>
    /// Echo a keystroke the operator just made while typing a value.
    /// Queued behind whatever is speaking, and past the verbosity gate on
    /// purpose — the same rule the S-meter replay follows: the operator asked
    /// for this by pressing a key, so the setting that governs how much the
    /// application volunteers has no bearing on it. (This was the legacy
    /// ungated form before #503; the level here keeps that exactly.)
    /// </summary>
    private void EchoEntryKey(string text) =>
        ScreenReaderOutput.Speak(text, Radios.Speech.SpeechIntent.Queue,
            VerbosityLevel.Critical, subject: EntrySubject, additive: true);

    /// <summary>
    /// The entry is over — committed, rejected or cancelled — so every
    /// keystroke echo still unheard describes typing that no longer exists.
    /// Said to the arbiter in words, so the trace can name what ended it.
    /// </summary>
    private void EndEntryEchoes(string how) =>
        ScreenReaderOutput.Supersede(EntrySubject, how);

    /// <summary>
    /// Toggle the pending typed value's sign (Track A's seam name; one copy
    /// survives the merge).
    /// </summary>
    private void ToggleBufferSign()
    {
        _numberNegative = !_numberNegative;
        EchoEntryKey(Lexicon.Get(
            _numberNegative ? "audio.field.minus" : "audio.field.minus_removed"));
        UpdateNumberEntryDisplay();
    }

    /// <summary>Audible rejection — every bound key speaks in every state.</summary>
    private static void RejectEntryKey(string message)
    {
        EarconPlayer.Warning1Beep();
        ScreenReaderOutput.Speak(message, VerbosityLevel.Terse, interrupt: true);
    }

    /// <summary>
    /// Handle key presses during number entry mode.
    /// Returns true if the key was consumed.
    /// </summary>
    private bool HandleNumberEntryKey(Key key)
    {
        // QB Track I — minus toggles the pending value's sign (so a stray
        // minus is recoverable by pressing it again). Gated on the field
        // actually reaching below zero; otherwise it speaks its refusal.
        if (key == Key.OemMinus || key == Key.Subtract)
        {
            if (_min >= 0)
            {
                RejectEntryKey(Lexicon.Get("audio.field.no_negative", ("label", _label)));
                return true;
            }
            ToggleBufferSign();
            return true;
        }

        // QB Track I — decimal point, on decimal-capable fields only, one per value.
        if (key == Key.OemPeriod || key == Key.Decimal)
        {
            if (DecimalPlaces <= 0)
            {
                RejectEntryKey(Lexicon.Get("audio.field.whole_numbers_only", ("label", _label)));
                return true;
            }
            if (_numberBuffer.Contains('.'))
            {
                RejectEntryKey(Lexicon.Get("audio.field.already_has_point"));
                return true;
            }
            _numberBuffer += '.';
            EchoEntryKey(Lexicon.Get("audio.field.point"));
            UpdateNumberEntryDisplay();
            return true;
        }

        // Digit keys (top row)
        if (key >= Key.D0 && key <= Key.D9)
        {
            char digit = (char)('0' + (key - Key.D0));
            _numberBuffer += digit;
            EchoEntryKey(digit.ToString());
            UpdateNumberEntryDisplay();
            return true;
        }

        // Numpad digit keys
        if (key >= Key.NumPad0 && key <= Key.NumPad9)
        {
            char digit = (char)('0' + (key - Key.NumPad0));
            _numberBuffer += digit;
            EchoEntryKey(digit.ToString());
            UpdateNumberEntryDisplay();
            return true;
        }

        // Backspace: delete last digit
        if (key == Key.Back && _numberBuffer.Length > 0)
        {
            _numberBuffer = _numberBuffer.Substring(0, _numberBuffer.Length - 1);
            EchoEntryKey(Lexicon.Get("audio.field.delete"));
            UpdateNumberEntryDisplay();
            return true;
        }

        // Enter: confirm entry
        if (key == Key.Enter)
        {
            ConfirmNumberEntry();
            return true;
        }

        // Escape: cancel entry
        if (key == Key.Escape)
        {
            DropTypedNumber("the entry being cancelled", say: true);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Finish a typed entry as Enter would, for a window that takes the key
    /// before the field sees it. True when there was none, or the value set is
    /// the value typed. False when it was refused, was not a number, or was
    /// clamped to something else: each has said so, and a press that would act
    /// on the value must stop and let the operator hear what it now is.
    /// </summary>
    internal bool CommitPendingEntry() => !_numberEntryMode || ConfirmNumberEntry() == TypedEntry.Taken;

    /// <summary>
    /// Confirm the number entry buffer and apply the value.
    /// Integer fields parse the buffer directly; decimal fields (DecimalPlaces
    /// &gt; 0) parse a decimal number and scale it to integer units (e.g.
    /// "5.5" dBm → 550 centi-dBm). The sign toggle applies at the end.
    /// </summary>
    private TypedEntry ConfirmNumberEntry()
    {
        _numberEntryMode = false;
        t_numberWaitingIn = null;
        bool parsed;
        int val = 0;
        if (DecimalPlaces > 0)
        {
            parsed = double.TryParse(_numberBuffer,
                System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture, out double d);
            if (parsed)
                val = (int)System.Math.Round(d * System.Math.Pow(10, DecimalPlaces));
        }
        else
        {
            parsed = int.TryParse(_numberBuffer, out val);
        }
        if (parsed && _numberNegative) val = -val;

        TypedEntry entry = ValueFieldRules.Judge(parsed, val, _min, _max, TypedValueRefusal,
            out int value, out string? refusal, HighestForOperator);
        switch (entry)
        {
            case TypedEntry.Refused:
                EndEntryEchoes("the entry being refused");
                RejectEntryKey(refusal!);
                UpdateDisplay();
                break;
            case TypedEntry.NotANumber:
                EndEntryEchoes("the entry being rejected as not a number");
                ScreenReaderOutput.Speak(Lexicon.Get("audio.field.invalid_cancelled"),
                    Radios.Speech.SpeechIntent.Queue, VerbosityLevel.Terse, subject: ValueSubject);
                UpdateDisplay();
                break;
            default:
                _value = value;
                // Renamed only once the host has taken it: renaming a focused
                // control is itself announced, and a refused number must not
                // be (#1530). A field whose host speaks the applied result is
                // not renamed at all.
                UpdateVisual();
                if (_suppressEvents)
                {
                    if (!SpeaksOnlyTheAppliedResult) UpdateDisplay();
                }
                else
                {
                    // The committed value covers every digit that built it: a
                    // queued "1" and "5" are worthless once "Tune Power 15" has
                    // been handed over, and the arbiter will not re-speak them.
                    // Before the host is asked: its refusal interrupts, and the
                    // arbiter would replay the digits after it.
                    EndEntryEchoes("the entry ending as " + FormatValue(_value));
                    if (!HostTookTheChange())
                    {
                        entry = TypedEntry.Refused;
                        break;
                    }
                    if (!SpeaksOnlyTheAppliedResult) UpdateDisplay();
                    string spoken = Lexicon.Get("audio.field.spoken_value",
                        ("label", _label), ("value", FormatValue(_value)), ("unit", UnitSuffix));
                    if (!SpeaksOnlyTheAppliedResult)
                        ScreenReaderOutput.Speak(
                            spoken,
                            Radios.Speech.SpeechIntent.Queue,
                            VerbosityLevel.Terse,
                            subject: ValueSubject);
                    EarconPlayer.ConfirmTone();
                }
                break;
        }
        ForgetTypedNumber();
        return entry;
    }

    /// <summary>
    /// Show the current number entry buffer in the display.
    /// </summary>
    private void UpdateNumberEntryDisplay()
    {
        string signed = (_numberNegative ? "-" : "") + _numberBuffer;
        DisplayText.Text = Lexicon.Get("audio.field.entry_display",
            ("label", _label), ("signed", signed));
        AutomationProperties.SetName(this, Lexicon.Get("audio.field.entry_name",
            ("label", _label), ("signed", signed)));
    }

    private void AdjustValue(int delta)
    {
        int newValue = ValueFieldRules.Adjusted(_value, delta, _min, _max, LowestForOperator, HighestForOperator);

        if (newValue == _value)
        {
            // Already at a limit, so the press changed nothing. Say so rather
            // than going silent: holding an arrow down to zero used to end in
            // no announcement at all, because the last utterance belonged to
            // the last value that actually CHANGED and the operator kept
            // pressing past it. Reported 2026-08-18.
            //
            // Coalesced under the same key as ordinary adjustment, so holding
            // at the limit says it once rather than once per repeat.
            if (!_suppressEvents) EndStop();
            return;
        }

        _value = newValue;
        UpdateVisual();

        if (!_suppressEvents)
        {
            if (HostTookTheChange() && !SpeaksOnlyTheAppliedResult) AnnounceValue(atLimit: false);
        }
    }

    private void SetValue(int newValue)
    {
        newValue = Math.Clamp(newValue, LowestForOperator, HighestForOperator);
        if (newValue == _value)
        {
            if (!_suppressEvents) EndStop();
            return;
        }

        _value = newValue;
        UpdateVisual();

        if (!_suppressEvents)
        {
            if (HostTookTheChange() && !SpeaksOnlyTheAppliedResult) AnnounceValue(atLimit: false);
        }
    }

    /// <summary>How often the end-stop tone repeats while the key is held.</summary>
    ///
    /// 500 ms reads as a periodic "still here". The first attempt used 250 ms,
    /// which at four a second reads as a BUZZ rather than a repeat - a
    /// continuous texture the ear stops parsing as a signal. Set by ear on
    /// 2026-08-18.
    ///
    /// It has to repeat at all: a single tone on arrival is indistinguishable
    /// from the tone of a quick tap, and says nothing about the state the
    /// operator is now stuck in. The repetition IS the "you can stop pressing".
    private static DateTime _lastEndStop = DateTime.MinValue;
    private const int EndStopThrottleMs = 500;

    /// <summary>Low for the bottom of the range, high for the top.</summary>
    private const int EndStopLowHz = 320;
    private const int EndStopHighHz = 1180;
    private const int EndStopMs = 110;

    /// <summary>
    /// The key is being held against an end of the range and nothing is
    /// moving. Say so with a TONE rather than words.
    ///
    /// **Why not repeat the sentence.** It was tried, on 2026-08-18, and it
    /// clobbered itself: "TX Power 0, minimum" takes longer to speak than any
    /// gap short enough to be useful as an end-stop signal, so each repeat
    /// landed on the tail of the last one. Spacing the repeats far enough apart
    /// to be clean makes them too late to tell the operator to let go, which is
    /// the entire purpose. A fixed gap cannot win: it is a constant guarding
    /// something whose duration depends on the phrase AND on the operator's
    /// speech rate, which varies several-fold between people.
    ///
    /// A tone has none of those problems. It is ~110 ms, so it physically
    /// cannot collide at any plausible repeat rate; it does not compete with
    /// speech for the same channel; and "you are at the end" is a STATE, which
    /// a sound conveys faster than four words already heard. Noel's suggestion.
    ///
    /// Low pitch for minimum, high for maximum, so the direction is audible
    /// without counting.
    ///
    /// Falls back to speech when earcons are switched off - an operator who
    /// silenced tones should still learn there is nowhere left to go, even at
    /// the cost of the clobbering the tone exists to avoid.
    /// </summary>
    private void EndStop()
    {
        // Re-arm the spoken announcement on EVERY refused press, even the ones
        // the tone throttle swallows.
        //
        // This is what defers the words until after the key is RELEASED. The
        // coalescer restarts its wait each time it is handed a value, and
        // refused presses arrive far faster than that wait - so while the key
        // is down the phrase never comes due, and it speaks a beat after the
        // operator lets go. Tones while holding, words when you stop, which is
        // exactly the order the information is wanted in.
        //
        // No extra timer needed: the debounce we already have IS the "slight
        // delay after release".
        //
        // A field that speaks only the applied result never says its own
        // value here either: its host says the radio's (#747 round eleven).
        if (SpeaksOnlyTheAppliedResult) AppliedEndStop?.Invoke(_value <= LowestForOperator);
        else AnnounceValue(atLimit: true);

        // ALWAYS sounds, even with earcons switched off.
        //
        // The earcons setting silences decoration - confirmation chirps, arrival
        // tones, the pleasant furniture. This is not that. While the key is held
        // it is the ONLY signal that the value has stopped moving, because the
        // spoken phrase is deliberately deferred until release. Gating it would
        // mean an operator who turned off decorative sounds silently lost the
        // one piece of information they cannot get any other way.
        //
        // Noel's call, on exactly that reasoning: end stops are accessibility,
        // not flavour.
        var now = DateTime.UtcNow;
        if ((now - _lastEndStop).TotalMilliseconds < EndStopThrottleMs) return;
        _lastEndStop = now;

        EarconPlayer.Beep(_value <= LowestForOperator ? EndStopLowHz : EndStopHighHz, EndStopMs);
    }

    /// <summary>
    /// Speak the current value, coalesced per field.
    ///
    /// LATEST, keyed by label. Holding an arrow key sweeps the value many times
    /// a second; announcing every step produced a stutter of half-spoken
    /// numbers and never finished saying the one the operator stopped on. The
    /// coalescer waits for the sweep to stop and says only where it landed.
    ///
    /// Keyed by label so two different fields adjusted in quick succession do
    /// not silence each other - only the SAME field supersedes itself.
    ///
    /// This control has 48 field declarations across four hosts
    /// (ScreenFieldsPanel, Audio Workshop, Noise Profiles, Audio Levels), so
    /// this covers every adjustable value in the application.
    /// </summary>
    /// <param name="atLimit">
    /// True when the operator pressed against an end of the range and nothing
    /// moved. Worth saying: at the limit the value alone is ambiguous - "zero
    /// watts" sounds identical whether it just arrived there or has been stuck
    /// there for a second of held key.
    /// </param>
    private void AnnounceValue(bool atLimit)
    {
        // Say "minimum" / "maximum" whenever the value IS at an end, not only
        // when a press was refused for being there already. Arriving at zero
        // used to say "TX Power 0", and only a further press said "TX Power 0,
        // minimum" - so the operator heard the same state described two
        // different ways and had to press again to learn which end they were
        // on. The value alone does not say whether there is anywhere left to
        // go. Reported 2026-08-18.
        //
        // Three whole phrases rather than a base phrase with ", minimum"
        // appended: a stored string starting with a comma is not something an
        // operator can read back, and the end-stop wording is exactly the kind
        // of thing worth being able to change.
        string key = "audio.field.spoken_value";
        int lowest = LowestForOperator;
        int highest = HighestForOperator;
        if (atLimit || _value <= lowest || _value >= highest)
        {
            key = _value <= lowest
                ? "audio.field.spoken_value_minimum"
                : "audio.field.spoken_value_maximum";
        }

        string text = Lexicon.Get(key,
            ("label", _label), ("value", FormatValue(_value)), ("unit", UnitSuffix));
        // At an operator ceiling under the field's own maximum, why (#1161).
        if (ValueFieldRules.SaysCeilingReason(_value, lowest, highest, _max) && OperatorCeilingReason?.Invoke() is string why)
            text = Lexicon.Get(_value == highest ? "audio.transmit_hold.field_at_cap" : "audio.transmit_hold.field_above_cap",
                ("label", _label), ("value", FormatValue(_value)), ("unit", UnitSuffix), ("reason", why));

        // Not repeated while held - see EndStop. Arriving at an end says so
        // once, in words; continuing to press against it is a tone.
        ScreenReaderOutput.Speak(
            text,
            Radios.Speech.SpeechIntent.Latest,
            VerbosityLevel.Terse,
            coalesceKey: ValueSubject);
    }
    /// Hide child TextBlock from UIA tree so NVDA reads only AutomationProperties.Name,
    /// not the TextBlock content as well (which causes double-speak).
    /// </summary>
    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return new LeafControlAutomationPeer(this);
    }

    private class LeafControlAutomationPeer : FrameworkElementAutomationPeer
    {
        public LeafControlAutomationPeer(FrameworkElement owner) : base(owner) { }
        protected override List<AutomationPeer>? GetChildrenCore() => null;
    }

    private void OnGotFocus(object sender, RoutedEventArgs e)
    {
        OuterBorder.BorderBrush = System.Windows.SystemColors.HighlightBrush;
        // Refresh the accessible name so NVDA reads the current value on focus entry.
        UpdateDisplay();
    }

    protected override void OnLostFocus(RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        OuterBorder.BorderBrush = System.Windows.Media.Brushes.Gray;
    }

    /// <summary>
    /// #1013: a name that trailed the number while the field held keyboard
    /// focus is brought up to date as that focus leaves (a dialog, Alt+Tab, or
    /// Tab), so the reader reads the current number when it comes back. A
    /// number not finished goes first (#1574): its digits are the name.
    /// </summary>
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        DropTypedNumber("the keyboard leaving the field");
        ReaderAway.KeyboardFocusLeft(this, IsKeyboardFocusWithin);
    }
}
