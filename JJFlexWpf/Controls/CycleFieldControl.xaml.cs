using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;

namespace JJFlexWpf.Controls;

/// <summary>
/// Focusable cycle control for ScreenFieldsPanel and the Audio Workshop.
/// Shows "Label: Option" text, cycles through options via Up/Down arrow keys.
///
/// Track Speech (2026-08-13): the control announces itself through the
/// accessibility tree, not through Speak() calls. The automation peer is a
/// UIA combo box whose Name is the label and whose Value pattern carries the
/// current option; changing the option raises a Value property-changed
/// event, so the screen reader announces the new value natively — in the
/// operator's own voice, rate and verbosity, and on the braille display too.
/// The old interrupting Speak on focus talked over whatever else was being
/// announced (it cut off the Audio Workshop's group names the day they
/// shipped); nothing here can talk over anything now, because nothing here
/// talks. The "arrows to change" interaction hint lives in
/// AutomationProperties.HelpText, available on request rather than pushed.
/// </summary>
public partial class CycleFieldControl : UserControl
{
    private string _label = "";
    private string[] _options = Array.Empty<string>();
    private int _selectedIndex;
    private bool _suppressEvents;

    /// <summary>Fired when user cycles to a new option.</summary>
    public event EventHandler<int>? SelectionChanged;

    public CycleFieldControl()
    {
        InitializeComponent();
        // Interaction hint the tree cannot otherwise carry. HelpText is the
        // on-request home for it (NVDA: object description), not a forced
        // utterance on every focus.
        AutomationProperties.SetHelpText(this, "Arrows to change");
    }

    /// <summary>Human-readable label (e.g., "AGC Mode").</summary>
    public string Label
    {
        get => _label;
        set { _label = value; UpdateDisplay(); }
    }

    /// <summary>Available options to cycle through.</summary>
    public string[] Options
    {
        get => _options;
        set
        {
            string oldValue = SelectedOption;
            _options = value ?? Array.Empty<string>();
            UpdateDisplay();
            RaiseValueAutomationEvent(oldValue);
        }
    }

    /// <summary>Index of the currently selected option.</summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (_options.Length == 0) return;
            int clamped = Math.Clamp(value, 0, _options.Length - 1);
            if (_selectedIndex == clamped) return;
            string oldValue = SelectedOption;
            _selectedIndex = clamped;
            UpdateDisplay();
            // Poll-driven updates raise the UIA event too: the screen reader
            // only announces value changes on the focused control, so an
            // unfocused background update stays silent while a change under
            // the operator's focus (another client moved the setting) is
            // honestly announced.
            RaiseValueAutomationEvent(oldValue);
        }
    }

    /// <summary>The currently selected option text.</summary>
    public string SelectedOption =>
        _options.Length > 0 && _selectedIndex < _options.Length
            ? _options[_selectedIndex]
            : "";

    /// <summary>
    /// Set to true during poll updates to suppress SelectionChanged events.
    /// (UIA value-changed events still fire — the accessibility tree stays
    /// truthful; screen readers ignore value changes on unfocused controls.)
    /// </summary>
    public bool SuppressEvents
    {
        get => _suppressEvents;
        set => _suppressEvents = value;
    }

    /// <summary>
    /// Configure all properties at once. Use during initialization.
    /// </summary>
    public void Setup(string label, string[] options, int initialIndex = 0)
    {
        string oldValue = SelectedOption;
        _label = label;
        _options = options ?? Array.Empty<string>();
        _selectedIndex = Math.Clamp(initialIndex, 0, Math.Max(0, _options.Length - 1));
        UpdateDisplay();
        RaiseValueAutomationEvent(oldValue);
    }

    /// <summary>
    /// Replace the option list at runtime (e.g., dynamic antenna lists from the radio).
    /// Resets selection to 0.
    /// </summary>
    public void SetOptions(string[] options)
    {
        string oldValue = SelectedOption;
        _options = options ?? Array.Empty<string>();
        _selectedIndex = 0;
        UpdateDisplay();
        RaiseValueAutomationEvent(oldValue);
    }

    /// <summary>
    /// Refresh the visual text and the accessible name. The name is the label
    /// alone — the current option rides the UIA Value pattern instead, so the
    /// screen reader composes "label, combo box, value" itself and there is
    /// exactly one source of truth for each piece.
    /// </summary>
    private void UpdateDisplay()
    {
        string optionText = SelectedOption;
        DisplayText.Text = string.IsNullOrEmpty(optionText) ? _label : $"{_label}: {optionText}";
        AutomationProperties.SetName(this, _label);
    }

    /// <summary>
    /// Raise the UIA Value property-changed event if the option text actually
    /// changed. This is what makes arrowing announce natively: the screen
    /// reader hears the event on the focused control and speaks the new value
    /// itself. No-op when no automation client ever asked for a peer.
    /// </summary>
    private void RaiseValueAutomationEvent(string oldValue)
    {
        string newValue = SelectedOption;
        if (oldValue == newValue) return;
        if (UIElementAutomationPeer.FromElement(this) is CycleFieldAutomationPeer peer)
            peer.RaisePropertyChangedEvent(
                ValuePatternIdentifiers.ValueProperty, oldValue, newValue);
    }

    // ── Options for a field that is a SEQUENCE rather than a cycle (#835,
    // fix round 2026-10-28). Every default is the behaviour this control has
    // always had, so the other users of it do not move under the operator:
    // Up forward, Down backward, wrapping at both ends, Home and End untouched.
    // Check your audio's method field sets all four, because its methods are an
    // escalation with a first and a last step (ruled by Noel 20:32 and 21:20).

    /// <summary>When false, an arrow at either end stays put and <see cref="AtBoundary"/> is told. Default true: wrap.</summary>
    public bool Wraps { get; set; } = true;

    /// <summary>When true, Down goes to the NEXT option and Up back. Default false: Up goes forward.</summary>
    public bool DownMovesForward { get; set; }

    /// <summary>When true, Home goes to the first option and End to the last. Default false: they pass through.</summary>
    public bool HomeEndJump { get; set; }

    /// <summary>
    /// Called when a key would move past an end and the field does not wrap,
    /// with true at the first option and false at the last. The owner plays the
    /// boundary sound; the control knows no sounds.
    /// </summary>
    public Action<bool>? AtBoundary { get; set; }

    /// <summary>
    /// When true, a key that ARRIVES at the first or the last option also
    /// tells <see cref="AtBoundary"/>, after the option has changed, so the end
    /// is heard on the way in and not only on the press that cannot move
    /// (#835, ruled by Noel 2026-10-29 01:17). Default false.
    /// </summary>
    public bool BoundaryOnArrival { get; set; }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (HandleKey(e.Key, e.IsRepeat)) e.Handled = true;
    }

    /// <summary>
    /// Asked before the field's own keys: true when the owner took the key.
    /// For a field whose value moves somewhere else first and is shown here
    /// after, such as Home's Band field (#1429 step 7), whose Up and Down go
    /// through the band keys' own code. Null, the default, leaves every key to
    /// the field, so the other users of this control do not move.
    /// </summary>
    public Func<Key, bool>? KeyFirst { get; set; }

    /// <summary>True while <see cref="KeyFirst"/> is asked about a key held down rather than pressed (#1542).</summary>
    public bool KeyIsRepeat { get; private set; }

    /// <summary>
    /// True when the value only shows something set elsewhere (Home's Band
    /// field, whose band is the radio's: the steps 6 to 8 repair round, repair
    /// 6). The value pattern then says it is read-only and refuses a value
    /// set through it, so an assistive technology or a script cannot make the
    /// field show a band the radio never moved to. Its keys are unchanged:
    /// <see cref="KeyFirst"/> still takes them. False, the default, leaves
    /// every other field settable as before.
    /// </summary>
    public bool ValueReadOnly { get; set; }

    /// <summary>The key handling itself, separate from the event so it can be driven without a window. True when the key was the field's.</summary>
    internal bool HandleKey(Key key, bool isRepeat = false)
    {
        KeyIsRepeat = isRepeat;
        if (KeyFirst?.Invoke(key) == true) return true;
        if (_options.Length == 0) return false;

        switch (key)
        {
            case Key.Up:
                if (DownMovesForward) Step(-1); else Step(+1);
                return true;

            case Key.Down:
                if (DownMovesForward) Step(+1); else Step(-1);
                return true;

            case Key.Home when HomeEndJump:
                if (_selectedIndex == 0) AtBoundary?.Invoke(true);
                else { SetIndex(0); NoteArrival(); }
                return true;

            case Key.End when HomeEndJump:
                if (_selectedIndex == _options.Length - 1) AtBoundary?.Invoke(false);
                else { SetIndex(_options.Length - 1); NoteArrival(); }
                return true;
        }
        return false;
    }

    /// <summary>One option along: +1 is the next, -1 the previous.</summary>
    private void Step(int direction)
    {
        if (Wraps)
        {
            if (direction > 0) CycleForward(); else CycleBackward();
            return;
        }
        int target = _selectedIndex + direction;
        if (target < 0 || target >= _options.Length)
        {
            AtBoundary?.Invoke(target < 0);
            return;
        }
        SetIndex(target);
        NoteArrival();
    }

    /// <summary>With <see cref="BoundaryOnArrival"/>, a key that has just landed on an end says so.</summary>
    private void NoteArrival()
    {
        if (!BoundaryOnArrival || _options.Length < 2) return;
        if (_selectedIndex == 0) AtBoundary?.Invoke(true);
        else if (_selectedIndex == _options.Length - 1) AtBoundary?.Invoke(false);
    }

    private void CycleForward()
    {
        if (_options.Length == 0) return;
        int newIndex = (_selectedIndex + 1) % _options.Length;
        SetIndex(newIndex);
    }

    private void CycleBackward()
    {
        if (_options.Length == 0) return;
        int newIndex = (_selectedIndex - 1 + _options.Length) % _options.Length;
        SetIndex(newIndex);
    }

    private void SetIndex(int newIndex)
    {
        if (newIndex == _selectedIndex) return;
        string oldValue = SelectedOption;
        _selectedIndex = newIndex;
        UpdateDisplay();
        // Announce first (the screen reader speaks the new value from this
        // event), then let handlers react — any speech a handler adds queues
        // after the value announcement instead of racing it.
        RaiseValueAutomationEvent(oldValue);

        if (!_suppressEvents)
            SelectionChanged?.Invoke(this, _selectedIndex);
    }

    /// <summary>
    /// UIA peer: a combo box exposing the current option through the Value
    /// pattern. Children are hidden so the display TextBlock is not read in
    /// addition to the Name/Value this peer reports.
    ///
    /// A combo box, NOT a Spinner (#853, measured 2026-10-29). As a Spinner,
    /// JAWS 2026 called the field an "edit spin box" and on every arrow spoke
    /// the value from BEFORE the press, then nothing: it read its own cached
    /// value at the keystroke and did not speak the change event that updates
    /// it, so it was always one step behind. Read-only, a Slider role, a
    /// delayed event and an extra notification were each measured and none
    /// cured it (the notification made JAWS say the old value AND the new).
    /// As a combo box JAWS speaks the change event, so every arrow reads the
    /// new value once. NVDA reads it correctly either way. Measured through
    /// JAWS's own speech history and NVDA's, not by ear.
    /// </summary>
    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return new CycleFieldAutomationPeer(this);
    }

    private sealed class CycleFieldAutomationPeer : FrameworkElementAutomationPeer, IValueProvider
    {
        public CycleFieldAutomationPeer(CycleFieldControl owner) : base(owner) { }

        private CycleFieldControl Control => (CycleFieldControl)Owner;

        // Leaf peer: the child TextBlock's text duplicates Name + Value.
        protected override List<AutomationPeer>? GetChildrenCore() => null;

        protected override AutomationControlType GetAutomationControlTypeCore()
            => AutomationControlType.ComboBox;

        protected override string GetClassNameCore() => nameof(CycleFieldControl);

        public override object? GetPattern(PatternInterface patternInterface)
            => patternInterface == PatternInterface.Value
                ? this
                : base.GetPattern(patternInterface);

        bool IValueProvider.IsReadOnly => Control.ValueReadOnly;

        string IValueProvider.Value => Control.SelectedOption;

        void IValueProvider.SetValue(string value)
        {
            var ctl = Control;
            // UI Automation's rule for a read-only value: refuse.
            if (ctl.ValueReadOnly)
                throw new InvalidOperationException("This field shows a value set elsewhere; it cannot be set here.");
            for (int i = 0; i < ctl._options.Length; i++)
            {
                if (string.Equals(ctl._options[i], value, StringComparison.OrdinalIgnoreCase))
                {
                    // Same path as a user keystroke so the rig follows the change.
                    ctl.SetIndex(i);
                    return;
                }
            }
            throw new ArgumentException(
                $"'{value}' is not one of the available options.", nameof(value));
        }
    }

    private void OnGotFocus(object sender, RoutedEventArgs e)
    {
        // Visual focus ring only. The screen reader reads name, role and
        // value from the tree on focus; speaking here would talk over
        // whatever is already being announced (group names, for one).
        OuterBorder.BorderBrush = System.Windows.SystemColors.HighlightBrush;
    }

    protected override void OnLostFocus(RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        OuterBorder.BorderBrush = System.Windows.Media.Brushes.Gray;
    }
}
