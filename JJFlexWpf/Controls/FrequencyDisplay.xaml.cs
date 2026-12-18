using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;

namespace JJFlexWpf.Controls;

/// <summary>
/// TextBox subclass that suppresses NVDA's automatic text change reading.
/// FreqOut is a custom multi-field display where all screen reader speech is
/// managed by our Speak() calls — NVDA's default TextBox change announcements
/// are meaningless noise (reads the entire concatenated field string).
/// Uses FrameworkElementAutomationPeer instead of TextBoxAutomationPeer to
/// avoid ValuePattern/TextPattern change events.
/// </summary>
public class SilentTextBox : TextBox
{
    // Sprint 28 Phase 3.12 experiments (2026-04-21) attempted to enable braille
    // cursor routing by exposing DisplayBox as a standard editable TextBox to
    // NVDA. Two experiments were run and reverted: swapping to the default
    // TextBoxAutomationPeer, and setting IsReadOnly=False. Neither was
    // sufficient — NVDA saw the control as an edit but still didn't route
    // cursor events to our SelectionChanged handler.
    //
    // Decision after exhausting the vanilla-WPF-and-NVDA path: braille cursor
    // routing will be implemented in Sprint 29 via a dedicated NVDA add-on
    // (Python) + JAWS script, bundled with the JJFlex installer, which hook
    // the screen reader's own braille routing events and forward them to
    // JJFlex via IPC. That path is known to work and supports capabilities
    // beyond just cursor routing (other braille inputs, chord commands, etc.).
    // Users on other screen readers will not get cursor routing; they'll get
    // a "not available on your screen reader" note explaining what they'd
    // have with NVDA or JAWS.
    //
    // SilentTextBoxPeer restored to its original behavior: hide TextPattern/
    // ValuePattern change events so NVDA doesn't chatter on every rig-state
    // update. All speech for Home navigation is handled by our own Speak()
    // calls, not by NVDA's default text-control reading.
    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return new SilentTextBoxPeer(this);
    }

    private class SilentTextBoxPeer : FrameworkElementAutomationPeer
    {
        public SilentTextBoxPeer(FrameworkElement owner) : base(owner) { }

        protected override string GetClassNameCore() => "FrequencyDisplay";

        protected override AutomationControlType GetAutomationControlTypeCore()
            => AutomationControlType.Custom;
    }
}

/// <summary>
/// WPF replacement for RadioBoxes.MainBox — multi-field frequency/status display.
/// Used for FreqOut (frequency, RIT, XIT, split, VOX, S-meter, slice indicators)
/// and StatusBox (power, memories, scan, knob, log file).
///
/// Maintains the same Field-based architecture as the WinForms version:
/// - Fields are defined with key, length, delimiters, and handler delegates
/// - Write(key, text) updates a field value
/// - Display() renders all fields into the TextBox
/// - PositionToField() maps cursor position to a Field for keyboard routing
///
/// Sprint 8 Phase 8.2: Core control structure. Radio wiring in Phase 8.4+.
/// </summary>
public partial class FrequencyDisplay : UserControl
{
    #region Field System

    /// <summary>
    /// Delegate for field-specific keyboard/action handlers.
    /// Matches RadioBoxes.MainBox.HandlerDel signature.
    /// </summary>
    public delegate void FieldHandlerDelegate(object? parameter);

    /// <summary>
    /// A single field within the multi-field display.
    /// Mirrors RadioBoxes.MainBox.Field.
    /// </summary>
    public class DisplayField
    {
        public string Key { get; }
        public int Length { get; }
        public string LeftDelim { get; }
        public string RightDelim { get; }
        public FieldHandlerDelegate? Handler { get; set; }

        /// <summary>
        /// Human-readable label for screen reader announcements (e.g. "Frequency", "Slice 0").
        /// Falls back to Key if not set.
        /// </summary>
        public string? Label { get; set; }

        /// <summary>
        /// Default cursor offset within the field when navigating to it.
        /// Used to set a reasonable tune step (e.g. position 8 in Freq = 1 kHz step).
        /// </summary>
        public int DefaultCursorOffset { get; set; }

        /// <summary>
        /// Context-sensitive help items for F1. List of (key, description) pairs.
        /// </summary>
        public List<(string key, string description)> HelpItems { get; set; } = new();

        internal string Text { get; set; } = "";
        internal int Position { get; set; }

        /// <summary>
        /// Width of a marker shown straight after the field's value, 0 for
        /// none (#1288: the Frequency field's "+" or "-" while a repeater
        /// offset is in force). The marker is NOT part of the field: it is
        /// counted in the row like a delimiter, so the caret skips it, the
        /// field's text and every digit position stay as they were, and tuning
        /// by the digit under the caret is unchanged whether it shows or not.
        /// </summary>
        public int MarkWidth { get; init; }

        /// <summary>The marker's text, padded to <see cref="MarkWidth"/> when the row is built.</summary>
        internal string Mark { get; set; } = "";

        public DisplayField(string key, int length, string leftDelim, string rightDelim,
                           FieldHandlerDelegate? handler = null)
        {
            Key = key;
            Length = key == "Recorded" ? length : System.Math.Min(length, 20);
            LeftDelim = leftDelim;
            RightDelim = rightDelim;
            Handler = handler;
        }
    }

    private DisplayField[] _fields = System.Array.Empty<DisplayField>();
    private readonly Dictionary<string, DisplayField> _fieldDict = new();

    /// <summary>
    /// True if any field value has changed since last Display() call.
    /// </summary>
    public bool Changed { get; private set; }

    #endregion

    // StepNameOverride and IsModernMode stood here: Modern tuning's spoken
    // step override and the switch that made the Frequency field a single
    // stop. Both went with the tuning modes (#1430, 2026-12-16); the
    // Frequency field is always position-sensitive now.

    #region Events

    /// <summary>
    /// Fired when a key is pressed while focus is in a field.
    /// Matches RadioBoxes.MainBox BoxKeydown event pattern.
    /// </summary>
    public event System.Action<DisplayField, KeyEventArgs>? FieldKeyDown;

    /// <summary>
    /// The caret has left a field: the first argument is the field it left,
    /// the second where it went, or null when the keyboard focus left the
    /// display altogether. Raised after a key has moved the caret to another
    /// field, and when the display loses the keyboard focus. Lets the
    /// Frequency field end a number nobody finished typing (Noel, 2026-10-25
    /// 20:49).
    /// </summary>
    public event System.Action<DisplayField, DisplayField?>? FieldLeft;

    #endregion

    public FrequencyDisplay()
    {
        InitializeComponent();
        DisplayBox.SelectionChanged += (_, _) =>
        {
            NoteCaretField();
            NoteFrequencyPlace();
        };
        // Every key on its way to the row, taken earlier or not (#1429, repair
        // round 1): the window's own hooks and the command registry handle a
        // key on the main window, before the field's handler would see it.
        AddHandler(PreviewKeyDownEvent, new KeyEventHandler(OnAnyKeyToRow), handledEventsToo: true);
    }

    /// <summary>
    /// Raised for every key that reaches the row while the keyboard is in it,
    /// including keys a window hook or the command registry has already
    /// taken. A key down only; the key is the real key, not Key.System.
    /// </summary>
    public event Action<Key>? KeyReachedRow;

    private void OnAnyKeyToRow(object sender, KeyEventArgs e) =>
        KeyReachedRow?.Invoke(e.Key == Key.System ? e.SystemKey : e.Key);

    // The field the caret was last seen in, outside a rebuild of the row.
    private DisplayField? _caretField;

    // True while a key is being routed: the key's own before-and-after
    // comparison raises FieldLeft for a move the key makes.
    private bool _routingKey;

    /// <summary>
    /// A caret that leaves the Frequency field by any means other than a key
    /// (a pointer, an automation client, code) has left it, exactly as a key
    /// or a Tab does (#1429, Q8: "yes cancel"; repair round 1). The row's own
    /// rebuilds move the caret and put it back, and are not a departure; a
    /// key's move is raised once, by the key.
    /// </summary>
    private void NoteCaretField()
    {
        if (_composingRow) return;
        var was = _caretField;
        var now = PositionToField(DisplayBox.SelectionStart);
        _caretField = now;
        if (_routingKey) return;
        if (was is { Key: "Freq" } && !ReferenceEquals(was, now))
            FieldLeft?.Invoke(was, now);
    }

    #region The Frequency field's place last worked on

    // The place the cursor last rested on in the Frequency field (#1429,
    // design 4.1): one memory for the field, not one per slice. Set whenever
    // the caret comes to rest on a Frequency place by ANY means, by watching
    // the caret and not the keys, so an arrow, a jump, the return after an
    // entry and a braille routing press, if one ever arrives, all count. A jump
    // to the field (F2, the JJ key's Home chord) lands here. A connect puts it
    // back to the 1 kHz place.
    private int _frequencyPlace = Radios.FrequencyFieldPlaces.KilohertzPlace;

    // True while Display() rebuilds the row: setting the text moves the caret
    // and putting it back moves it again, and neither is the operator resting
    // on a place.
    private bool _composingRow;

    /// <summary>The Frequency place last worked on, as an offset within the field.</summary>
    public int RememberedFrequencyPlace => _frequencyPlace;

    /// <summary>Back to the 1 kHz place: called each time a radio connects.</summary>
    public void ResetFrequencyPlace() => _frequencyPlace = Radios.FrequencyFieldPlaces.KilohertzPlace;

    private void NoteFrequencyPlace()
    {
        if (_composingRow) return;
        int caret = DisplayBox.SelectionStart;
        var field = PositionToField(caret);
        if (field == null || field.Key != "Freq") return;
        int offset = caret - (field.Position + field.LeftDelim.Length);
        if (!Radios.FrequencyFieldPlaces.IsPlace(offset))
        {
            // The caret never rests off a digit place (#1429, design 4.1;
            // repair round 1): a pointer, an automation client or a
            // programmatic set that puts it on the unused first character or a
            // separator is moved to the place it reads as, and that place is
            // named, before any key can act on it. Unsnapped, a caret at the
            // first character stepped 100 MHz on the next Up, unannounced.
            SnapFrequencyCaret(field, offset, speak: true);
            return;
        }
        _frequencyPlace = offset;
        FrequencyPlaceRested?.Invoke(offset);
    }

    /// <summary>
    /// Move a caret that sits in the Frequency field off a digit place onto
    /// the place it reads as (<see cref="Radios.FrequencyFieldPlaces.Snap"/>),
    /// unless the field is cleared for a whole frequency, where the caret
    /// follows the typed text. Re-entering the selection watch records the
    /// place as any rest does.
    /// </summary>
    private void SnapFrequencyCaret(DisplayField field, int offset, bool speak)
    {
        if (FrequencyTextIsFree?.Invoke() == true) return;
        int place = Radios.FrequencyFieldPlaces.Snap(offset);
        DisplayBox.SelectionStart = field.Position + field.LeftDelim.Length + place;
        if (speak) SpeakDigitAndPlace(field, place);
    }

    /// <summary>
    /// True while the Frequency field shows typed text (cleared for a whole
    /// frequency): its caret follows the text and is not snapped to a place.
    /// </summary>
    public System.Func<bool>? FrequencyTextIsFree { get; set; }

    /// <summary>
    /// The caret came to rest on a Frequency place, by any means: the place,
    /// as an offset within the field. A typed change follows its cursor with
    /// it and restarts its pause (#1429).
    /// </summary>
    public event System.Action<int>? FrequencyPlaceRested;

    #endregion

    #region Public API (matches RadioBoxes.MainBox)

    /// <summary>
    /// Initialize the display with an array of field definitions.
    /// Calculates field positions and renders initial display.
    /// </summary>
    public void Populate(DisplayField[] fields)
    {
        _fields = fields;
        _fieldDict.Clear();

        foreach (var field in _fields)
        {
            field.Text = new string(' ', field.Length);
            field.Mark = "";
            _fieldDict[field.Key] = field;
        }
        AssignPositions(_fields);

        Display();
    }

    /// <summary>
    /// Each field's start in the row: its left delimiter, value, marker and
    /// right delimiter, one after another. Pure apart from the fields' own
    /// <c>Position</c>.
    /// </summary>
    internal static void AssignPositions(IEnumerable<DisplayField> fields)
    {
        int pos = 0;
        foreach (var field in fields)
        {
            field.Position = pos;
            pos += field.LeftDelim.Length + field.Length + field.MarkWidth + field.RightDelim.Length;
        }
    }

    /// <summary>
    /// The row as shown: for each field, its left delimiter, value, marker
    /// (padded or cut to its width) and right delimiter. Pure.
    /// </summary>
    internal static string ComposeRow(IEnumerable<DisplayField> fields)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var field in fields)
        {
            sb.Append(field.LeftDelim);
            sb.Append(field.Text);
            if (field.MarkWidth > 0)
            {
                string mark = field.Mark ?? "";
                sb.Append(mark.Length > field.MarkWidth ? mark[..field.MarkWidth] : mark.PadRight(field.MarkWidth));
            }
            sb.Append(field.RightDelim);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Set the marker shown after a field's value (#1288); "" for none. Sets
    /// Changed when it changed. A field without a marker width ignores it.
    /// </summary>
    public void WriteMark(string key, string mark)
    {
        if (!_fieldDict.TryGetValue(key, out var field) || field.MarkWidth <= 0) return;
        mark ??= "";
        if (mark != field.Mark)
        {
            field.Mark = mark;
            Changed = true;
        }
    }

    /// <summary>
    /// Update a field's screen reader label. Used to make labels dynamic
    /// (e.g., "Slice B Operations" instead of static "Slice Audio").
    /// </summary>
    public void SetFieldLabel(string key, string label)
    {
        if (_fieldDict.TryGetValue(key, out var field))
            field.Label = label;
    }

    /// <summary>
    /// Update a field's value. Right-justifies within field width.
    /// Sets Changed = true if the value actually changed.
    /// </summary>
    public void Write(string key, string text)
    {
        if (!_fieldDict.TryGetValue(key, out var field))
            return;

        // Right-justify and truncate to field width (matches WinForms behavior)
        string padded = text.Length > field.Length
            ? text[..field.Length]
            : text.PadLeft(field.Length);

        if (padded != field.Text)
        {
            field.Text = padded;
            Changed = true;
        }
    }

    /// <summary>
    /// Read a field's current text value.
    /// </summary>
    public string Read(string key)
    {
        return _fieldDict.TryGetValue(key, out var field) ? field.Text : "";
    }

    /// <summary>
    /// Get a field's starting position in the display string.
    /// </summary>
    public int GetFieldPosition(string key)
    {
        if (!_fieldDict.TryGetValue(key, out var field))
            return 0;
        return field.Position + field.LeftDelim.Length;
    }

    /// <summary>
    /// Get a field's width.
    /// </summary>
    public int GetFieldLength(string key)
    {
        return _fieldDict.TryGetValue(key, out var field) ? field.Length : 0;
    }

    /// <summary>
    /// Execute a field's handler delegate.
    /// </summary>
    public void InvokeHandler(string key, object? parameter = null)
    {
        if (_fieldDict.TryGetValue(key, out var field))
            field.Handler?.Invoke(parameter);
    }

    /// <summary>
    /// Check if a field is empty (all spaces).
    /// </summary>
    public bool IsEmpty(string key)
    {
        return !_fieldDict.TryGetValue(key, out var field) || string.IsNullOrWhiteSpace(field.Text);
    }

    /// <summary>
    /// Clear all field values to spaces.
    /// </summary>
    public void Clear()
    {
        foreach (var field in _fields)
            field.Text = new string(' ', field.Length);
        Changed = true;
        Display();
    }

    /// <summary>
    /// Render all fields into the TextBox. Preserves cursor position.
    /// Thread-safe via Dispatcher.
    /// </summary>
    public void Display()
    {
        Changed = false;

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(Display);
            return;
        }

        // Build display string from all fields
        string row = ComposeRow(_fields);

        // Preserve cursor position
        int savedPos = DisplayBox.SelectionStart;
        int savedLen = DisplayBox.SelectionLength;

        _composingRow = true;
        try
        {
            DisplayBox.Text = row;

            // Restore cursor
            if (savedPos <= DisplayBox.Text.Length)
            {
                DisplayBox.SelectionStart = savedPos;
                DisplayBox.SelectionLength = savedLen;
            }
        }
        finally
        {
            _composingRow = false;
        }

        // A rebuild never leaves the caret off a Frequency place. Only the end
        // of a cleared field can leave it there (its caret followed the typed
        // text); the entry puts its own caret back where that matters, so this
        // is silent rather than a second announcement.
        int caret = DisplayBox.SelectionStart;
        if (PositionToField(caret) is { Key: "Freq" } freq)
        {
            int offset = caret - (freq.Position + freq.LeftDelim.Length);
            if (!Radios.FrequencyFieldPlaces.IsPlace(offset))
                SnapFrequencyCaret(freq, offset, speak: false);
        }
    }

    /// <summary>
    /// Find which field the cursor is currently in.
    /// Returns null if cursor is in a delimiter area.
    /// </summary>
    public DisplayField? PositionToField(int position)
    {
        foreach (var field in _fields)
        {
            int fieldStart = field.Position + field.LeftDelim.Length;
            int fieldEnd = fieldStart + field.Length;
            if (position >= fieldStart && position < fieldEnd)
                return field;
        }
        return null;
    }

    /// <summary>
    /// Get the field that currently has the cursor, or null.
    /// </summary>
    public DisplayField? GetFocusedField()
    {
        return PositionToField(DisplayBox.SelectionStart);
    }

    #endregion

    #region Keyboard Routing

    /// <summary>
    /// Route keyboard events to the field under the cursor.
    /// Left/Right move cursor one position at a time (character-by-character).
    /// Home/End jump to first/last field (on Frequency, to the first or last digit place
    /// first). PgUp/PgDn go to the field, which says where pan went.
    /// Other keys route to field-specific handlers.
    /// </summary>
    private void DisplayBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Every way a key can move the caret to another field (the arrows,
        // Home, End, Page Down, a field handler of its own) runs inside
        // RouteKey, so comparing the field before and after it sees them all.
        var before = PositionToField(DisplayBox.SelectionStart);
        _routingKey = true;
        try
        {
            RouteKey(e);
        }
        finally
        {
            _routingKey = false;
            var after = PositionToField(DisplayBox.SelectionStart);
            if (before != null && !ReferenceEquals(before, after))
                FieldLeft?.Invoke(before, after);
        }
    }

    /// <summary>
    /// The keyboard focus left the display: whatever field the caret was on
    /// has been left too.
    /// </summary>
    private void DisplayBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var field = PositionToField(DisplayBox.SelectionStart);
        if (field != null) FieldLeft?.Invoke(field, null);
    }

    private void RouteKey(KeyEventArgs e)
    {
        // Left/Right: character-by-character cursor movement.
        //
        // Shift+Left / Shift+Right go to the field handler FIRST — the
        // Frequency field sizes its fine step with them (#302) — and fall back
        // to navigating when nothing claims the chord. Same shape as Home and
        // End below, and for the same reason.
        //
        // Until 2026-08-27 this branch tested the key and ignored modifiers
        // entirely, so Shift+Left and Shift+Right were not bound anywhere and
        // not rejected anywhere: they navigated, silently, exactly as the bare
        // keys do. That is a modifier doing nothing, which from the chair is
        // indistinguishable from a modifier that is unsupported — an operator
        // cannot tell which they are in. Reading this handler is the only way
        // to tell "ignored" from "bound", because pressing them cannot.
        //
        // Plain Left and Right are offered to the Frequency field first too
        // (#1429): a field cleared for entry has no cursor to move and refuses
        // them. Unclaimed, they navigate as ever.
        if (e.Key == Key.Left || e.Key == Key.Right)
        {
            var arrowField = PositionToField(DisplayBox.SelectionStart);
            if (arrowField != null
                && ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 || arrowField.Key == "Freq"))
            {
                FieldKeyDown?.Invoke(arrowField, e);
                if (e.Handled) return;
            }

            NavigateCharacter(e.Key == Key.Right ? 1 : -1);
            e.Handled = true;
            return;
        }

        // Home and End: let the field handler try first (the Slice field uses
        // Home for pan center — QB Track H 2026-08-07: that binding was
        // documented but dead because this navigation consumed Home
        // unconditionally). End is offered too since #1429: it never was,
        // so no field could have claimed it.
        //
        // Unclaimed, on the Frequency field they go to the first or last
        // digit place first (#1429, design 4.2), and only from there on to
        // the first or last field. The second step depends on where the
        // cursor is, not on timing, so it is the same under every screen
        // reader. Elsewhere they jump straight to the first or last field.
        if (e.Key == Key.Home || e.Key == Key.End)
        {
            bool toStart = e.Key == Key.Home;
            var edgeField = PositionToField(DisplayBox.SelectionStart);
            if (edgeField != null)
            {
                FieldKeyDown?.Invoke(edgeField, e);
                if (e.Handled) return;
            }
            if (edgeField != null && edgeField.Key == "Freq")
            {
                int edge = toStart ? Radios.FrequencyFieldPlaces.FirstPlace : Radios.FrequencyFieldPlaces.LastPlace;
                int fieldStart = edgeField.Position + edgeField.LeftDelim.Length;
                if (DisplayBox.SelectionStart - fieldStart != edge)
                {
                    DisplayBox.SelectionStart = fieldStart + edge;
                    SpeakDigitAndPlace(edgeField, edge);
                    e.Handled = true;
                    return;
                }
            }
            if (_fields.Length > 0)
                NavigateToField(toStart ? _fields[0] : _fields[_fields.Length - 1]);
            e.Handled = true;
            return;
        }

        // Page Up and Page Down: the field handlers answer them, saying where
        // pan went (#517). The Page Down jump to the Frequency field that sat
        // here is GONE, by the same ruling (Noel, 2026-09-21): a key that used
        // to pan must not quietly become a focus jump. Not passed on to the
        // text box either, whose own paging would move the caret between
        // fields with nothing said.
        if (e.Key == Key.PageDown || e.Key == Key.PageUp)
        {
            var pageField = PositionToField(DisplayBox.SelectionStart);
            if (pageField != null) FieldKeyDown?.Invoke(pageField, e);
            e.Handled = true;
            return;
        }

        // All other keys: route to field handler
        var field = PositionToField(DisplayBox.SelectionStart);
        if (field != null)
        {
            FieldKeyDown?.Invoke(field, e);
        }
    }

    /// <summary>
    /// Suppress all direct text input — content is managed by field handlers.
    /// The TextBox is non-readonly so it can receive focus and cursor positioning,
    /// but typed characters go to the handler (e.g. digit entry in frequency field)
    /// instead of modifying the text directly.
    /// </summary>
    private void DisplayBox_PreviewTextInput(object sender, System.Windows.Input.TextCompositionEventArgs e)
    {
        e.Handled = true;
    }

    #endregion

    #region Field Navigation

    /// <summary>
    /// Position-sensitive fields where Left/Right navigates character-by-character
    /// with per-position step size announcements.
    /// The Frequency field always is: the cursor walks its digit places (#1430).
    /// RIT and XIT lose position-sensitivity when inactive ("off") — there's no
    /// value to step through, so arrow keys skip out to the adjacent field
    /// instead of moving the cursor silently within the off-field.
    /// </summary>
    private bool IsPositionSensitive(DisplayField field)
        => field.Key switch
        {
            "Freq" => true,
            "RIT" or "XIT" => GetSpeechText(field) != Radios.Lexicon.Get("settings.home.value_off"),
            _ => false
        };

    /// <summary>
    /// Fields that arrow-nav passes over entirely, as if collapsed. Stronger
    /// than non-position-sensitive (which still lands on the field once) —
    /// the field is treated as not present in the nav order at all.
    ///
    /// SquelchLevel collapses when Squelch is off: the level is irrelevant
    /// then, and the adjacent Squelch field already carries the off state.
    /// Per Noel 2026-04-28: "when off move on to next field." The shortcut
    /// keys (Q toggle, menu adjust) still reach the value when needed.
    /// </summary>
    private bool ShouldSkipField(DisplayField field)
    {
        if (field.Key == "SquelchLevel"
            && _fieldDict.TryGetValue("Squelch", out var squelch))
        {
            return GetSpeechText(squelch) == Radios.Lexicon.Get("settings.home.value_off");
        }
        return false;
    }

    /// <summary>
    /// Move cursor in the given direction (+1 = right, -1 = left).
    /// For position-sensitive fields (Freq, RIT, XIT): moves one digit position.
    /// For non-position-sensitive fields: jumps to the next/previous field.
    /// On field boundary crossing, announces the new field label + value.
    /// Within Freq/RIT/XIT, announces the step size at the new position.
    /// </summary>
    private void NavigateCharacter(int direction)
    {
        if (_fields.Length == 0) return;

        int currentPos = DisplayBox.SelectionStart;
        var currentField = PositionToField(currentPos);
        int totalLen = DisplayBox.Text?.Length ?? 0;
        if (totalLen == 0) return;

        int newPos = currentPos + direction;

        // Track whether we've entered a new field (to avoid double-announce)
        DisplayField? firstNewField = null;

        while (newPos >= 0 && newPos < totalLen)
        {
            var fieldAtPos = PositionToField(newPos);
            if (fieldAtPos == null)
            {
                // On a delimiter — skip
                newPos += direction;
                continue;
            }

            // In the Freq field the cursor rests only on the nine digit
            // places, blank leading ones included (#1429, design 4.1): an
            // operator gets from 7 MHz to 14 MHz by going to the 10 MHz place
            // and typing. The separators and the unused first character are
            // stepped over.
            if (fieldAtPos.Key == "Freq")
            {
                int fs = fieldAtPos.Position + fieldAtPos.LeftDelim.Length;
                if (!Radios.FrequencyFieldPlaces.IsPlace(newPos - fs))
                {
                    newPos += direction;
                    continue;
                }
            }

            // Skip sign position (pos 0) in RIT/XIT
            if (fieldAtPos.Key == "RIT" || fieldAtPos.Key == "XIT")
            {
                int fs = fieldAtPos.Position + fieldAtPos.LeftDelim.Length;
                int pif = newPos - fs;
                if (pif == 0)
                {
                    newPos += direction;
                    continue;
                }
            }

            // Collapsed fields (e.g. SquelchLevel when Squelch is off) drop out
            // of the nav order entirely — pass through as if they weren't here.
            // Different from non-position-sensitive, which still lands once.
            if (fieldAtPos != currentField && ShouldSkipField(fieldAtPos))
            {
                newPos += direction;
                continue;
            }

            // Same field we started in
            if (currentField != null && fieldAtPos == currentField)
            {
                if (IsPositionSensitive(fieldAtPos))
                {
                    // Position-sensitive: stop at each digit position
                    break;
                }
                // Non-position-sensitive: skip through to next field
                newPos += direction;
                continue;
            }

            // Different field from where we started
            if (firstNewField == null)
                firstNewField = fieldAtPos;

            if (IsPositionSensitive(fieldAtPos))
            {
                // Entering a position-sensitive field — stop at first valid digit
                break;
            }

            // Non-position-sensitive field: if this is a new field we haven't
            // skipped yet, stop here (one field per keypress)
            if (fieldAtPos == firstNewField)
            {
                // Land at the DefaultCursorOffset of this field
                int fs = fieldAtPos.Position + fieldAtPos.LeftDelim.Length;
                int offset = System.Math.Min(fieldAtPos.DefaultCursorOffset, fieldAtPos.Length - 1);
                newPos = fs + offset;
                break;
            }

            // We've passed through firstNewField and are in yet another field — stop
            break;
        }

        // Clamp check — announce boundary instead of silently stopping
        if (newPos < 0 || newPos >= totalLen)
        {
            Radios.ScreenReaderOutput.Speak(
                direction < 0
                    ? Radios.Lexicon.Get("settings.home.nav_beginning")
                    : Radios.Lexicon.Get("settings.home.nav_end"),
                Radios.VerbosityLevel.Terse, true);
            return;
        }

        var newField = PositionToField(newPos);
        if (newField == null) return;

        DisplayBox.SelectionStart = newPos;

        if (newField != currentField)
        {
            // Crossed into a new field — announce label + value (+ step for position-sensitive fields)
            string value = GetSpeechText(newField);
            string speech = FormatFieldAnnouncement(newField);

            if (value != Radios.Lexicon.Get("settings.home.value_off"))
            {
                int fieldStart = newField.Position + newField.LeftDelim.Length;
                int posInField = newPos - fieldStart;
                string? stepName = GetStepName(newField.Key, posInField, newField.Length, newField.Text);
                if (stepName != null)
                    speech += Radios.Lexicon.Get("settings.home.step_suffix", ("step", stepName));
            }

            Radios.ScreenReaderOutput.Speak(speech, Radios.VerbosityLevel.Terse, true);
        }
        else
        {
            // Same field — announce digit + step for position-sensitive fields.
            // Sprint 28 Phase 3.9.4 (2026-04-21) — skip the step-name announcement
            // when the field's value is "off" (RIT/XIT inactive). Without this gate,
            // arrowing within an inactive RIT/XIT announced "r, 10 hertz" and the
            // rest of the step sizes, which is meaningless and confusing when
            // there's no offset to adjust. Matches the gate on the cross-field
            // branch above (line 514). Cursor still moves silently within the
            // inactive field; user can continue arrowing to the next field or
            // press R/X to activate.
            string valueForGate = GetSpeechText(newField);
            if (valueForGate == Radios.Lexicon.Get("settings.home.value_off")) return;

            int fieldStart = newField.Position + newField.LeftDelim.Length;
            SpeakDigitAndPlace(newField, newPos - fieldStart);
        }
    }

    /// <summary>
    /// Say the digit under the cursor and the place it stands for ("5, 10
    /// kilohertz"). On the Frequency field a blank place holds zero and is
    /// read as zero (#1429, ruled by ear on the build: Noel's question 19).
    /// Silent where the field has no stepping at that position.
    /// </summary>
    private static void SpeakDigitAndPlace(DisplayField field, int posInField)
    {
        string? stepName = GetStepName(field.Key, posInField, field.Length, field.Text);
        if (stepName == null) return;
        char digit = field.Key == "Freq"
            ? Radios.FrequencyFieldPlaces.DigitAt(field.Text, posInField)
            : (posInField < field.Text.Length ? field.Text[posInField] : ' ');
        Radios.ScreenReaderOutput.Speak(
            Radios.Lexicon.Get("settings.home.digit_and_step", ("digit", digit), ("step", stepName)),
            Radios.VerbosityLevel.Terse, true);
    }

    /// <summary>
    /// Move cursor to the given field and announce it for the screen reader.
    /// For position-sensitive fields (Freq, RIT, XIT), also announces the current step size.
    /// </summary>
    private void NavigateToField(DisplayField field)
    {
        int fieldStart = field.Position + field.LeftDelim.Length;
        // A jump to the Frequency field lands on the place last worked on (#1429).
        int offset = field.Key == "Freq"
            ? _frequencyPlace
            : System.Math.Min(field.DefaultCursorOffset, field.Length - 1);
        DisplayBox.SelectionStart = fieldStart + offset;

        string value = GetSpeechText(field);
        string speech = FormatFieldAnnouncement(field);

        // Announce step size for position-sensitive fields, but not when RIT/XIT is "off"
        if (value != Radios.Lexicon.Get("settings.home.value_off"))
        {
            string? stepName = GetStepName(field.Key, offset, field.Length, field.Text);
            if (stepName != null)
                speech += Radios.Lexicon.Get("settings.home.step_suffix", ("step", stepName));
        }

        Radios.ScreenReaderOutput.Speak(speech, Radios.VerbosityLevel.Terse, true);
    }

    /// <summary>
    /// Get the human-readable step name for a cursor position within a field.
    /// Returns null for fields that don't have position-sensitive stepping.
    /// Also accessible via GetStepNameForKey for use by FreqOutHandlers.
    /// </summary>
    internal static string? GetStepNameForKey(string fieldKey, int posInField, int fieldLen, string? fieldText = null)
        => GetStepName(fieldKey, posInField, fieldLen, fieldText);

    /// <summary>
    /// The step name for the digit the cursor is standing on RIGHT NOW in the
    /// given field, e.g. "1 kilohertz" — the same position arithmetic
    /// AdjustFreq performs before tuning, extracted so context help (#184)
    /// reports the digit the keys would actually act on. Null when the field
    /// has no position-sensitive stepping or does not exist.
    /// </summary>
    public string? CurrentStepName(string fieldKey)
    {
        if (!_fieldDict.ContainsKey(fieldKey)) return null;
        int fieldStart = GetFieldPosition(fieldKey);
        int fieldLen = GetFieldLength(fieldKey);
        if (fieldLen <= 0) return null;
        int pos = DisplayBox.SelectionStart - fieldStart;
        if (pos < 0) pos = 0;
        if (pos >= fieldLen) pos = fieldLen - 1;
        return GetStepName(fieldKey, pos, fieldLen, Read(fieldKey));
    }

    private static string? GetStepName(string fieldKey, int posInField, int fieldLen, string? fieldText = null)
    {
        if (fieldKey == "Freq")
        {
            // By position, never by the digits shown (#1429): the field is
            // right-aligned, so each offset is always the same place, and a
            // blank leading place is named for what it is. The old count of
            // the digits to the cursor's right called both blank places on
            // 7.150.000 "10 megahertz". A caret off a place (a separator) is
            // read as the place to its left, which is what the old count gave.
            return Radios.FrequencyFieldPlaces.PlaceName(Radios.FrequencyFieldPlaces.Snap(posInField));
        }

        if (fieldKey == "RIT" || fieldKey == "XIT")
        {
            // RIT/XIT field is 5 chars: sign + 4 digits (+0150)
            // Skip sign at pos 0
            int exponent = fieldLen - 1 - posInField;
            return exponent switch
            {
                >= 4 => null, // sign position
                3 => Radios.Lexicon.Get("settings.tuning.step_name_1000_hertz"),
                2 => Radios.Lexicon.Get("settings.tuning.step_name_100_hertz"),
                1 => Radios.Lexicon.Get("settings.tuning.step_name_10_hertz"),
                0 => Radios.Lexicon.Get("settings.tuning.step_name_1_hertz"),
                _ => null
            };
        }

        return null;
    }

    /// <summary>
    /// Announce a field's name and value via the screen reader.
    /// Uses interrupt to override NVDA's raw character reading — FreqOut is a custom
    /// multi-field display where NVDA's native reading is meaningless without the field label.
    /// </summary>
    private static void AnnounceField(DisplayField field)
    {
        Radios.ScreenReaderOutput.Speak(
            FormatFieldAnnouncement(field), Radios.VerbosityLevel.Terse, true);
    }

    /// <summary>
    /// Build the focus-landing announcement for a field. Default is
    /// "&lt;label&gt; &lt;value&gt;" (or just label when value is empty), but
    /// purpose-named fields (Sprint 28 bug bundle 2026-04-28) override the
    /// format so the announcement leads with the field's role.
    ///
    /// Slice → "Slice selector: slice A active" (label + role-aware value).
    /// SliceOps → "Slice operations: slice A controls" (label carries the
    /// active slice letter; volume value is announced on adjustment, not
    /// on focus landing).
    /// </summary>
    internal static string FormatFieldAnnouncement(DisplayField field)
    {
        string value = GetSpeechText(field);

        if (field.Key == "Slice")
        {
            return string.IsNullOrEmpty(value)
                ? Radios.Lexicon.Get("settings.home.slice_selector")
                : Radios.Lexicon.Get("settings.home.slice_selector_active", ("letter", value));
        }

        if (field.Key == "SliceOps")
        {
            // Label is set dynamically in MainWindow.ShowFrequency to include
            // the active slice letter. Volume value intentionally omitted from
            // focus-landing speech — it's announced when arrow up/down adjusts.
            return field.Label ?? Radios.Lexicon.Get("settings.home.slice_operations");
        }

        if (field.Key is "Record" or "Recorded") return value;
        string label = field.Label ?? field.Key;
        return string.IsNullOrEmpty(value)
            ? label
            : Radios.Lexicon.Get("settings.home.field_announcement", ("label", label), ("value", value));
    }

    /// <summary>
    /// Translate braille display text into speech-friendly text.
    /// Braille display shows "rrrr" for inactive RIT and "xxxx" for inactive XIT —
    /// these are meaningful on a braille display but nonsensical as speech.
    /// Toggle fields (Split, VOX, Mute, Offset) translate single-character indicators to words.
    /// </summary>
    private static string GetSpeechText(DisplayField field)
    {
        string raw = field.Text.Trim();
        string key = field.Key;

        // NOTE (Sprint 34 Track A): these words are BOTH spoken and used as
        // control sentinels — IsPositionSensitive and ShouldSkipField compare
        // against the "off" value. Both sides go through the same key so an
        // operator overlay moves them together and behaviour is unchanged.
        string on = Radios.Lexicon.Get("settings.home.value_on");
        string off = Radios.Lexicon.Get("settings.home.value_off");

        // RIT inactive shows as "rrrr" on braille — speak "off"
        if (key == "RIT" && raw.Replace("r", "").Length == 0 && raw.Length > 0)
            return off;

        // XIT inactive shows as "xxxx" on braille — speak "off"
        if (key == "XIT" && raw.Replace("x", "").Length == 0 && raw.Length > 0)
            return off;

        // Toggle fields: translate display characters to speech
        if (key == "Split")
            return raw == "S" ? on : off;

        if (key == "Record") return raw == "R" ? Radios.Lexicon.Get("audio.recorder.stop_strip") : "Record";

        if (key == "VOX")
            return raw == "V" ? on : off;

        if (key == "Mute")
            return raw == "M" ? on : off;

        if (key == "Offset")
        {
            if (raw == "+") return Radios.Lexicon.Get("settings.home.value_plus");
            if (raw == "-") return Radios.Lexicon.Get("settings.home.value_minus");
            return off;
        }

        // Sprint 28 Phase 3.9.3 — Squelch speech translation.
        // Squelch field shows "Q" when on, blank when off. Speak as "on" / "off".
        // SquelchLevel field always carries a numeric value (since 2026-04-24 —
        // the active/inactive signal lives on the adjacent Squelch field), so no
        // translation is needed; the default `return raw` at the end reads the
        // number directly.
        if (key == "Squelch")
            return raw == "Q" ? on : off;

        // QB Track I — Transmit slice: shows the TX slice letter, "-" when no
        // slice keys the radio. "Dash" as speech would be meaningless.
        if (key == "TXSlice")
            return raw == "-" ? Radios.Lexicon.Get("settings.home.value_none") : raw;

        // The mode as every announcement says it (#942 repair one, Codex B1):
        // the display and braille keep the radio's letters, the speech says
        // the ones a synthesizer mangles in words, from the one vocabulary.
        if (key == "Mode")
            return Radios.ModeWords.Spoken(raw);

        return raw;
    }

    #endregion

    #region Selection Helpers

    /// <summary>
    /// Get/set cursor position in the display. Used by Form1 polling logic.
    /// </summary>
    public int SelectionStart
    {
        get => DisplayBox.SelectionStart;
        set => DisplayBox.SelectionStart = value;
    }

    public int SelectionLength
    {
        get => DisplayBox.SelectionLength;
        set => DisplayBox.SelectionLength = value;
    }

    /// <summary>
    /// Focus the inner DisplayBox TextBox. Use this instead of Focus()/Keyboard.Focus()
    /// on the outer UserControl, which is Focusable=False.
    /// </summary>
    public void FocusDisplay()
    {
        DisplayBox.Focus();
        System.Windows.Input.Keyboard.Focus(DisplayBox);
    }

    /// <summary>
    /// Sprint 28 Phase 3.7 — on focus landing, announce the Home region plus the
    /// current sub-field so users know WHERE in Home they are (not just "Home").
    /// Respects speech verbosity: Terse = "home, &lt;field&gt;", Moderate = same,
    /// Chatty = "JJ Flexible Home, &lt;field&gt;, &lt;frequency&gt;".
    ///
    /// Fires only on focus landing (entry from outside the control). Subsequent
    /// arrow-key navigation within the control announces via existing per-field
    /// handlers — so this doesn't double up with arrow-nav announcements.
    /// </summary>
    // Set by FocusFrequencyField (F2) so the GotKeyboardFocus event below skips
    // its prefix announcement on this transition — F2 speaks the prefix itself.
    private bool _suppressNextFocusPrefix;

    /// <summary>
    /// Sprint 42 Track D (#395) — asked before every focus-landing prefix.
    /// MainWindow wires this to its connect-flow quiet scope: during a connect,
    /// window closes and activation churn restore focus to the display several
    /// times in one second, and each landing spoke "JJ Flexible Home, slice"
    /// into the middle of the connect narration. The operator did not move;
    /// re-telling them where they stand is noise. Only the automatic
    /// GotKeyboardFocus path consults this — an explicit F2 always speaks,
    /// because that one the operator asked for.
    /// </summary>
    public System.Func<bool>? SuppressFocusPrefix { get; set; }

    private void DisplayBox_GotKeyboardFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        if (_suppressNextFocusPrefix)
        {
            _suppressNextFocusPrefix = false;
            return;
        }

        // #511 — decided one dispatcher beat later, not now. When a native
        // menu closes on a command, Windows restores keyboard focus to this
        // box and raises this event BEFORE the command's WM_COMMAND is
        // handled: on 2026-09-01 the prefix spoke "JJ Flexible Home, XIT"
        // one millisecond before the Connect command opened the connect
        // flow — Home announcing itself and then jumping to the radio list,
        // in Noel's words. Posting the decision lets the command run first;
        // the callback re-checks that focus is still here and that no flow
        // has since claimed the operator's ears. For an ordinary Tab into
        // Home the beat is a few milliseconds and inaudible. Normal
        // priority: it runs as soon as the current message returns, ahead
        // of any further input.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new System.Action(() =>
        {
            if (!DisplayBox.IsKeyboardFocused) return;
            // A send's transmit-slice notice is due: it is what the operator
            // needs to hear now, and this prefix would cut it (rulings round
            // three, the second 8600 bench). Likewise a send's own sentence,
            // which it cut on a plain split send on the fourth bench.
            if (Radios.TransmitSliceNotice.HomeArrivalHeld)
            {
                JJTrace.Tracing.TraceLine("FrequencyDisplay: focus prefix held; a send's transmit notice is due or its sentence is being said",
                    System.Diagnostics.TraceLevel.Info);
                return;
            }
            if (SuppressFocusPrefix?.Invoke() == true)
            {
                JJTrace.Tracing.TraceLine(
                    "FrequencyDisplay: focus prefix suppressed (connect quiet scope)",
                    System.Diagnostics.TraceLevel.Info);
                return;
            }
            try
            {
                SpeakHomeDestinationPrefix();
            }
            catch (System.Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"DisplayBox_GotKeyboardFocus failed: {ex.Message}");
            }
        }));
    }

    /// <summary>
    /// Speak the "JJ Flexible Home, [field], [freq]" destination prefix announcement.
    /// Called from `DisplayBox_GotKeyboardFocus` (when focus arrives from outside) AND
    /// from `FocusFrequencyField` (F2) so the prefix fires reliably regardless of
    /// whether keyboard focus was already on the DisplayBox before F2 was pressed.
    /// 2026-04-28: extracted from inline event handler after C.4i regression check
    /// found that focus-already-on-DisplayBox paths skipped the prefix because
    /// `GotKeyboardFocus` only fires on focus arrival, not on "F2 was pressed."
    /// </summary>
    private void SpeakHomeDestinationPrefix()
    {
        var field = GetFocusedField();
        if (field == null) return;

        string fieldLabel = FieldKeyToLabel(field.Key);
        bool chatty = Radios.ScreenReaderOutput.CurrentVerbosity == Radios.VerbosityLevel.Chatty;
        string freq = _fieldDict.TryGetValue("Freq", out var freqField) ? freqField.Text.Trim() : "";

        // On the Frequency field the place the cursor landed on is named at
        // every verbosity, since it now varies (#1429, design 4.1).
        string? placeName = null;
        if (field.Key == "Freq")
            placeName = GetStepName("Freq", DisplayBox.SelectionStart - (field.Position + field.LeftDelim.Length), field.Length, field.Text);

        string announcement = DestinationAnnouncement(chatty, fieldLabel, freq, placeName);

        // Keyed as "where you are" (#511): an arrival or an earlier prefix
        // still unheard when this one speaks is covered by it, rather than
        // expiring on a word-count timer.
        Radios.ScreenReaderOutput.Speak(
            announcement, Radios.Speech.SpeechIntent.Interrupt, Radios.VerbosityLevel.Terse,
            subject: Radios.Speech.SpeechSubject.WhereYouAre);
    }

    /// <summary>
    /// The arrival sentence for a field of the slice row: "Home, frequency"
    /// (Chatty: "JJ Flexible Home, frequency, 14.195.000"), and on the
    /// Frequency field the place the cursor is on after it ("…, 1 kilohertz").
    /// Pure.
    /// </summary>
    internal static string DestinationAnnouncement(bool chatty, string fieldLabel, string? freq, string? placeName)
    {
        string announcement = !chatty
            ? Radios.Lexicon.Get("settings.home.destination_terse", ("field", fieldLabel))
            : string.IsNullOrEmpty(freq)
                ? Radios.Lexicon.Get("settings.home.destination_chatty", ("field", fieldLabel))
                : Radios.Lexicon.Get("settings.home.destination_chatty_with_freq", ("field", fieldLabel), ("freq", freq));
        if (!string.IsNullOrEmpty(placeName))
            announcement += Radios.Lexicon.Get("settings.home.step_suffix", ("step", placeName));
        return announcement;
    }

    /// <summary>
    /// Sprint 28 Phase 3.7 — translate DisplayField internal Keys to speech-
    /// friendly labels. Most Keys are already fine; this just smooths a few
    /// (e.g., "Freq" → "frequency") for natural reading.
    /// </summary>
    private static string FieldKeyToLabel(string key)
    {
        return key switch
        {
            "Freq" => Radios.Lexicon.Get("settings.home.field_label_freq"),
            "SMeter" => Radios.Lexicon.Get("settings.home.field_label_smeter"),
            "Slice" => Radios.Lexicon.Get("settings.home.field_label_slice"),
            "TXSlice" => Radios.Lexicon.Get("settings.home.field_label_txslice"),
            "Mute" => Radios.Lexicon.Get("settings.home.field_label_mute"),
            "Mode" => Radios.Lexicon.Get("settings.home.field_label_mode"),   // #753
            "Volume" => Radios.Lexicon.Get("settings.home.field_label_volume"),
            "Split" => Radios.Lexicon.Get("settings.home.field_label_split"),
            "VOX" => Radios.Lexicon.Get("settings.home.field_label_vox"),
            "Offset" => Radios.Lexicon.Get("settings.home.field_label_offset"),
            "RIT" => Radios.Lexicon.Get("settings.home.field_label_rit"),
            "XIT" => Radios.Lexicon.Get("settings.home.field_label_xit"),
            _ => key.ToLower()
        };
    }

    /// <summary>
    /// Focus the display and navigate to the Frequency field specifically.
    /// Lands on the place last worked on (#1429; the 1 kHz place after a
    /// connect) and speaks the field and that place.
    /// </summary>
    public void FocusFrequencyField()
    {
        // Suppress the GotKeyboardFocus prefix announcement for this F2 transition —
        // we'll speak the prefix explicitly below so it fires regardless of whether
        // focus was already on DisplayBox (the C.4i regression case 2026-04-28).
        _suppressNextFocusPrefix = true;
        DisplayBox.Focus();
        System.Windows.Input.Keyboard.Focus(DisplayBox);
        if (_fieldDict.TryGetValue("Freq", out var freqField))
        {
            // The place last worked on (#1429; inlined from NavigateToField,
            // whose speech would duplicate the prefix announcement below).
            int fieldStart = freqField.Position + freqField.LeftDelim.Length;
            DisplayBox.SelectionStart = fieldStart + _frequencyPlace;

            // Speak the destination prefix unconditionally — this is the F2
            // announcement the user expects ("JJ Flexible Home, frequency, 3.961.000"
            // at Chatty, "Home, frequency" at Terse).
            SpeakHomeDestinationPrefix();
            return;
        }

        // No radio connected — _fieldDict empty because Populate() hasn't been called.
        // Don't go silent: the dispatcher announces for KeyTable-routed paths, but
        // direct/menu invocations of "Go to Home" land here without going through it.
        Radios.ScreenReaderOutput.SpeakNoRadioConnected();
    }

    #endregion
}
