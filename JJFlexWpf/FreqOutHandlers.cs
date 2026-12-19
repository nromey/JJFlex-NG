using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using HamBands;
using JJFlexWpf.Controls;
using JJFlexWpf.Modes;
using JJTrace;
using Radios;

namespace JJFlexWpf;

/// <summary>
/// Field handler methods for FreqOut interactive tuning.
/// Ported from Form1.vb FreqOut handlers (pre-WPF migration).
/// Each handler receives a FieldAction with field key, WPF key event, and cursor position.
///
/// Sprint 12 Phase 12.6.
/// </summary>
public class FreqOutHandlers
{
    private readonly MainWindow _window;

    public void AdjustRecord(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        if (Keyboard.Modifiers == ModifierKeys.None && (e.Key == Key.Space || e.Key == Key.Enter))
        {
            if (!e.IsRepeat) _ = RecorderControls.ToggleSliceRecordAsync(_window.RigControl, SliceRecorderTarget.ActiveSlice);
            e.Handled = true;
        }
        if (!e.Handled) TryHandleUniversalHomeKey(e);
    }

    public void AdjustRecorded(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        if (Keyboard.Modifiers == ModifierKeys.None && (e.Key == Key.Space || e.Key == Key.Enter))
        {
            if (!e.IsRepeat) _ = RecorderControls.ToggleSlicePlayAsync(_window.RigControl, SliceRecorderTarget.ActiveSlice);
            e.Handled = true;
        }
        if (!e.Handled) TryHandleUniversalHomeKey(e);
    }

    // Delegate properties for VB.NET globals access
    public Func<bool>? GetSplitVFOs { get; set; }
    public Action<bool>? SetSplitVFOs { get; set; }
    public Func<bool>? GetShowXmitFrequency { get; set; }
    public Action<bool>? SetShowXmitFrequency { get; set; }
    // GetMemoryMode / SetMemoryMode WERE HERE AND ARE DELETED (#357), with
    // their assignments in ApplicationEvents.vb and the `MemoryMode` global
    // they wrote to. The whole chain was inert: SetMemoryMode's only callers
    // were AdjustVFO's M and V keys, which no keystroke could reach, and
    // GetMemoryMode was never invoked from anywhere at all. The global itself
    // had a setter, a getter, and no reader in the entire tree — so even on
    // the four days in February when AdjustVFO WAS routed, pressing M there
    // set a value nothing ever looked at.
    public Func<ulong>? GetRXFrequency { get; set; }
    public Action<ulong>? SetRXFrequency { get; set; }
    public Func<string, string>? FormatFreq { get; set; }
    public Func<string, ulong>? FreqInt64 { get; set; }

    // Step multiplier for +N/-N step size override
    private int _stepMultiplier = 1;
    private string _stepBuffer = "";
    private bool _inStepEntry;

    // Frequency readout toggle — when off, tuning doesn't speak the new frequency
    private bool _freqReadout = true;

    /// <summary>Whether frequency readout is currently enabled.</summary>
    public bool FreqReadoutEnabled => _freqReadout;

    // Filter edge mode: Alt+Shift+[ grabs the low edge, Alt+Shift+] the high
    // edge, and plain brackets then move that edge alone (#748, Noel's rulings
    // of 2026-10-17). The bracket double-tap that used to enter it is retired:
    // a held bracket repeats at about the speed of a deliberate double-tap, so
    // widening a filter entered the mode by accident. The grammar lives in
    // Radios.FilterBracketKeys, where it is tested without a window.
    private Radios.FilterEdge _filterEdgeMode = Radios.FilterEdge.None;
    // First consumer of the StickyAnnouncedMode helper (Sprint 29 Track F).
    // Owns the entry/exit speech, ascending/descending earcons, and the 10s
    // inactivity watchdog. The held edge (Low / High) stays in
    // _filterEdgeMode above — the helper handles the shell, not the variant.
    private StickyAnnouncedMode? _filterEdgeSticky;

    // RIT/XIT scale-adjust mode — Don-driven Sprint 29 Track F. Digit 1/2/3/4
    // on the RIT or XIT field enters scale-adjust at 1 / 10 / 100 / 1000 Hz;
    // Up/Down then apply that scale to the offset until the user navigates
    // away, presses Escape, presses 0, or retoggles R/X. Memory:
    // project_sprint29_rit_xit_adjust_mode.md.
    private enum RitXitScaleField { None, RIT, XIT }
    private RitXitScaleField _ritXitScaleField = RitXitScaleField.None;
    private int _ritXitScale;  // 1, 10, 100, or 1000 Hz
    private StickyAnnouncedMode? _ritXitSticky;

    // Memory of the prior TX slice when transceive was last entered via the
    // universal '=' key. Used to support the symmetric "exit transceive
    // back to where I was" workflow: first '=' from split saves prior TX
    // and sets transceive; second '=' restores the saved TX (split). null
    // means "no prior split saved, just behave as one-way set transceive."
    // Stored as the RADIO slice index (identity — letters survive roster
    // churn; list positions don't). (QB Track J)
    private int? _priorSplitTxSliceIndex;

    /// <summary>
    /// Universal '=' handler with memory of prior split TX. Toggles between
    /// transceive (TX = RX) and the previously-saved split TX.
    ///
    /// First press from split: save current TX into _priorSplitTxSliceIndex, set
    /// TX = RX, announce "Slice X transceive."
    /// Second press from transceive (with valid prior): restore TX to the
    /// saved slice, announce "Split, RX slice X, TX slice Y." Clear prior.
    /// Press from transceive with no prior (or invalid prior): just
    /// re-announce "Slice X transceive" (matches today's no-op-but-safe
    /// behavior).
    /// </summary>
    private void ToggleTransceive()
    {
        if (Rig == null) return;
        int rx = Rig.RXVFO;
        if (!Rig.ValidVFO(rx)) return;
        int tx = Rig.TXVFO;
        bool currentlyTransceive = (tx == rx);

        // Resolve the saved IDENTITY to a current position; the saved slice
        // may have moved (or been released) since the split was saved.
        int restored = _priorSplitTxSliceIndex.HasValue
            ? Rig.SliceIndexToVFO(_priorSplitTxSliceIndex.Value)
            : -1;
        bool priorIsValid = (restored >= 0) && (restored != rx);

        if (currentlyTransceive && priorIsValid)
        {
            // #1444 repair round eight: a designation an Audio Check holding the transmitter refused says nothing more; the rig has said why.
            if (Rig.CanTransmit && Rig.OperatorWriteRefusedByCheck(() => Rig.TXVFO = restored)) return;
            string rxLetter = Rig.VFOToLetter(rx);
            string txLetter = Rig.VFOToLetter(restored);
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.slice.split_rx_tx", ("rxLetter", rxLetter), ("txLetter", txLetter)),
                VerbosityLevel.Terse, true);
            _priorSplitTxSliceIndex = null;
        }
        else
        {
            // Save current TX (by identity) iff we're actually in split.
            // No-op if we're already transceive (nothing meaningful to save).
            if (tx != rx && Rig.ValidVFO(tx))
                _priorSplitTxSliceIndex = Rig.VFOToSliceIndex(tx);
            // #1444 repair round eight: a designation an Audio Check holding the transmitter refused says nothing more; the rig has said why.
            if (Rig.CanTransmit && Rig.OperatorWriteRefusedByCheck(() => Rig.TXVFO = rx)) return;
            string letter = Rig.VFOToLetter(rx);
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.slice.transceive", ("letter", letter)), VerbosityLevel.Terse, true);
        }
    }

    /// <summary>
    /// Toggle frequency readout on/off (Ctrl+Shift+F global hotkey).
    /// When off, Up/Down tuning doesn't auto-speak the new frequency.
    /// </summary>
    public void ToggleFreqReadout()
    {
        _freqReadout = !_freqReadout;
        ToggleFeedback.Announce("Frequency readout", _freqReadout);
    }

    // Tuning speech debounce — rate-limits frequency announcements during rapid tuning
    private CancellationTokenSource? _tuneDebounce;
    private bool _firstTuneStep = true;

    /// <summary>
    /// Suppression window for ShowFrequency speech. When tuning speech fires via
    /// SpeakTuningDebounced, ShowFrequency's FreqOut.Write should skip writing to
    /// avoid double-speaking the frequency. Checked by MainWindow.ShowFrequency().
    /// </summary>
    public DateTime TuningSpeechUntil { get; private set; } = DateTime.MinValue;

    // Modern mode tuning — single coarse step (Up/Down) + single fine step
    // (Shift+Up/Down). The pre-Sprint-29 design carried lists of candidate
    // steps with a coarse/fine mode toggle on `C`; that silent-modal shape
    // is what tuning unity replaces. Defaults match the prior coarse/fine
    // defaults so muscle memory survives.
    //
    // #302 (2026-08-27) gave both values keys of their own — Alt+Left/Right
    // sizes coarse, Shift+Left/Right sizes fine, S opens a picker for both.
    // Every route in and out of these two fields goes through ApplyStepSizes,
    // so there is exactly one place that writes them and exactly one place
    // that persists them.
    //
    // THESE ARE THE OPERATOR'S CHOICE. #199's flywheel wants an ADAPTIVE step
    // that scales with how fast the knob is turning, because the radio will
    // not accept an unbounded command rate. That is the machine choosing a
    // step, and it must not silently overwrite these — an operator whose
    // deliberate choice vanishes mid-spin will report it as a bug and be
    // right. Whichever of the two lands second decides precedence out loud.
    private int _coarseStep = 5000;  // 5 kHz coarse default
    private int _fineStep = 100;     // 100 Hz fine default

    /// <summary>Current coarse tuning step in Hz (Up / Down).</summary>
    public int CoarseTuneStep
    {
        get => _coarseStep;
        set { if (value > 0) _coarseStep = value; }
    }

    /// <summary>Current fine tuning step in Hz (Shift+Up / Shift+Down).</summary>
    public int FineTuneStep
    {
        get => _fineStep;
        set { if (value > 0) _fineStep = value; }
    }

    /// <summary>
    /// Callback to persist step sizes to the operator profile.
    /// </summary>
    /// <remarks>
    /// Wired by ApplicationEvents.vb's FreqOutHandlersWireCallback to
    /// <see cref="StepSizeMemory.Note"/> (#346 J2, ruled by Noel 2026-11-09
    /// 20:38: the step last chosen, by any route, is the step the operator
    /// starts with next time, on every radio). The operator's saved steps
    /// (<c>PersonalData.CoarseTuneStep</c> and <c>FineTuneStep</c>) are loaded
    /// through <see cref="ApplyStepSizes"/> BEFORE this is assigned, and with
    /// it unassigned at an operator switch, because <see cref="ApplyStepSizes"/>
    /// always invokes it. The write is debounced there, so a key-repeat walk
    /// does not serialise the operator record on every repeat. Until
    /// 2026-11-09 nothing assigned this, and a chosen step was gone at exit.
    /// </remarks>
    public Action<int, int>? SaveStepSizes { get; set; }

    /// <summary>
    /// The one place the two step sizes change. Applies both, persists them
    /// through <see cref="SaveStepSizes"/>, and optionally says what they are
    /// now.
    /// </summary>
    /// <remarks>
    /// Single entry point on purpose. Three surfaces set these values — the
    /// Settings dialog, the step picker, and the ladder keys — and this
    /// project's dominant defect is two homes for one idea. A fourth surface
    /// should call this too rather than assigning the properties.
    /// </remarks>
    public void ApplyStepSizes(int coarseHz, int fineHz, bool speak)
    {
        CoarseTuneStep = coarseHz;
        FineTuneStep = fineHz;
        SaveStepSizes?.Invoke(_coarseStep, _fineStep);
        if (speak)
        {
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.tuning.steps_coarse_fine",
                    ("coarse", FormatStepForSpeech(_coarseStep)),
                    ("fine", FormatStepForSpeech(_fineStep))),
                VerbosityLevel.Terse, true);
        }
    }

    /// <summary>
    /// Walk the coarse or fine step one rung and say where it landed (#302).
    /// </summary>
    /// <param name="coarse">True for the coarse step, false for the fine one.</param>
    /// <param name="direction">Above zero for a larger step, below for smaller.</param>
    /// <remarks>
    /// <para>The end of the ladder SPEAKS. It does not wrap, and it does not
    /// go quiet: a key that leaves the value where it was is indistinguishable
    /// from a key that is not bound at all, which is the exact defect #302 was
    /// raised about one level up.</para>
    /// <para><b>A SWEPT VALUE, so it speaks through Latest with a coalesce
    /// key</b> — the same shape as slice volume, the gain keys, and
    /// ValueFieldControl. Holding an arrow walks several rungs; coalescing
    /// means the operator hears WHERE IT LANDED rather than every value on
    /// the way, and identical repeats against the wall are dropped by the
    /// arbiter, so arriving at the end says so once. This is emphatically not
    /// the Query case — a step key is not asking a question that must be
    /// answered again on re-press, it is a value being swept, where the settle
    /// is correct and the tail is the right answer.</para>
    /// <para>Coarse and fine carry SEPARATE keys on purpose. One shared key
    /// would let a fine announcement replace a pending coarse one while the
    /// operator alternated between them, and they would hear only half of
    /// what they changed.</para>
    /// <para><b>repeatWhileHeld is deliberately not set.</b> It exists for a
    /// range whose end is worth restating while you lean on it; here the
    /// sentence already names the value AND says "largest" or "smallest", and
    /// ValueFieldControl settled the same question the same way — arriving at
    /// an end says so once, in words. Leaving it off also keeps the
    /// anti-clip gap doing its job of turning a held key into a cadence
    /// instead of a stutter.</para>
    /// </remarks>
    public void WalkStep(bool coarse, int direction)
    {
        var ladder = coarse ? Radios.TuningSteps.Coarse : Radios.TuningSteps.Fine;
        int current = coarse ? _coarseStep : _fineStep;
        var move = Radios.TuningSteps.Step(ladder, current, direction);

        ApplyStepSizes(
            coarse ? move.Hz : _coarseStep,
            coarse ? _fineStep : move.Hz,
            speak: false);

        string key = move.AtLimit
            ? (direction > 0
                ? (coarse ? "settings.tuning.coarse_step_largest" : "settings.tuning.fine_step_largest")
                : (coarse ? "settings.tuning.coarse_step_smallest" : "settings.tuning.fine_step_smallest"))
            : (coarse ? "settings.tuning.coarse_step_now" : "settings.tuning.fine_step_now");

        Radios.ScreenReaderOutput.Speak(
            Lexicon.Get(key, ("step", FormatStepForSpeech(move.Hz))),
            Radios.Speech.SpeechIntent.Latest,
            VerbosityLevel.Terse,
            coalesceKey: coarse ? "tuning-step:coarse" : "tuning-step:fine");
    }

    /// <summary>
    /// Tune the slice you are on by one coarse or fine step (#703, #877).
    /// </summary>
    /// <param name="coarse">True for the coarse step, false for the fine one.</param>
    /// <param name="direction">Above zero tunes up, below zero tunes down.</param>
    /// <remarks>
    /// <para><b>The four tuning commands and the slice row's Control and
    /// Shift arrows all land here</b>, and this lands on <see cref="TuneFreq"/>,
    /// the path the Frequency field's own arrows use. One tuning path: the
    /// readout, the debounce, the band-edge notices and the "a locked slice
    /// does not move" rule come with it rather than being copied.</para>
    /// <para>Ends a Classic step-multiplier entry the way a plain Up or Down
    /// on the Frequency field does: a tuning key means the entry is over.</para>
    /// <para>A held key writes once per key repeat, exactly as a held plain Up
    /// does today; the write path is not this method's to change.</para>
    /// </remarks>
    public void TuneByStep(bool coarse, int direction)
    {
        if (Rig == null || direction == 0) return;
        _inStepEntry = false;
        long step = coarse ? _coarseStep : _fineStep;
        TuneFreq(direction > 0 ? (ulong)step : unchecked((ulong)(-step)));
    }

    /// <summary>
    /// Filter presets for the current operator. Set by ApplicationEvents.vb during radio connect.
    /// </summary>
    public Radios.FilterPresets? FilterPresets { get; set; }

    // Quick-type frequency entry — accumulate digits, confirm with Enter
    private string _quickTypeBuffer = "";
    private DateTime _lastDigitTime = DateTime.MinValue;
    private CancellationTokenSource? _quickTypeTimeout;
    private bool _inQuickType;

    public FreqOutHandlers(MainWindow window)
    {
        _window = window;
    }

    private FlexBase? Rig => _window.RigControl;

    /// <summary>
    /// The bare character a Home field handler dispatches on, or <c>'\0'</c>
    /// when the chord is not a bare key.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The invariant, and #546 is why it is one:</b> a non-zero result
    /// means NO modifier is held. Every <c>ch == 'M'</c>, <c>ch &gt;= 'A'
    /// &amp;&amp; ch &lt;= 'H'</c> and <c>ch &gt;= '0'</c> test in this file
    /// is therefore a bare-key test by construction — in every handler
    /// written so far and in every one written next. Until 2026-09-05 this
    /// blanked only Alt, so on the Slice field <c>A</c>, <c>Shift+A</c> and
    /// <c>Ctrl+A</c> were the same value down the same branch (Noel, at the
    /// keyboard: "a, shift, and ctrl a all do slice changes") and
    /// <c>Ctrl+1</c> on the frequency field typed a digit. The author had
    /// seen the hazard: <c>Shift+M</c> and <c>Shift+Comma</c> carried
    /// explicit modifier guards, added one collision at a time, while the
    /// general letter and digit paths never got one. This is the general
    /// case, so the next collision cannot be silent.
    /// </para>
    /// <para>
    /// <b>The one Shift exception is a character, not a chord.</b> The
    /// physical <c>=</c>/<c>+</c> key (<c>Key.OemPlus</c> on US layouts)
    /// yields <c>'='</c> unshifted and <c>'+'</c> shifted, because those are
    /// two characters the field maps both use: <c>=</c> is transceive and
    /// <c>+</c> opens step entry. Before 2026-04 it mapped to <c>'+'</c>
    /// unconditionally, which silently killed every <c>ch == '='</c> branch.
    /// Nothing else is shifted into a different character — Shift+comma is
    /// <c>'&lt;'</c> on a US keyboard, not <c>','</c>.
    /// </para>
    /// <para>
    /// <b>Where a field's own Shift chord goes:</b> test the raw key,
    /// <c>key == Key.M &amp;&amp; Keyboard.Modifiers == ModifierKeys.Shift</c>,
    /// exactly as the Shift+Comma guard always did. A <c>ch == 'M'</c> test
    /// ANDed with a Shift check is dead code under this invariant, and
    /// <c>Radios.Tests.HomeFieldModifierTierTests</c> refuses it.
    /// </para>
    /// </remarks>
    private static char KeyToChar(KeyEventArgs e) => CharFor(RawKey(e), Keyboard.Modifiers);

    /// <summary>
    /// <see cref="KeyToChar"/> as a pure function of the key and the
    /// modifier state, so the rule can be asserted without a keyboard
    /// (<c>JJFlexWpf.Tests.HomeFieldChordTests</c>).
    /// </summary>
    internal static char CharFor(Key key, ModifierKeys mods)
    {
        // Ctrl chords belong to the key table, which ran at window level
        // before any field handler saw the key; Alt chords are the menu
        // bar's and the mode keys'; the Windows key is the shell's. None of
        // them can be a Home field key, so none of them is a character here.
        if ((mods & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0)
            return '\0';

        bool shift = (mods & ModifierKeys.Shift) != 0;
        return key switch
        {
            >= Key.D0 and <= Key.D9 => shift ? '\0' : (char)('0' + (key - Key.D0)),
            >= Key.NumPad0 and <= Key.NumPad9 => shift ? '\0' : (char)('0' + (key - Key.NumPad0)),
            >= Key.A and <= Key.Z => shift ? '\0' : (char)('A' + (key - Key.A)),
            Key.OemPlus => shift ? '+' : '=',
            // Numpad '+' is its own physical key with no shifted variant.
            Key.Add => shift ? '\0' : '+',
            Key.OemMinus or Key.Subtract => shift ? '\0' : '-',
            Key.OemPeriod or Key.Decimal => shift ? '\0' : '.',
            Key.OemComma => shift ? '\0' : ',',
            Key.Space => shift ? '\0' : ' ',
            _ => '\0'
        };
    }

    private static Key RawKey(KeyEventArgs e) => e.Key == Key.System ? e.SystemKey : e.Key;

    /// <summary>
    /// The letter a key names, <c>'A'</c> to <c>'Z'</c>, regardless of the
    /// modifiers held — or <c>'\0'</c> for anything that is not a letter
    /// key. For naming a chord back to the operator, where the modifier is
    /// part of the name rather than a reason to say nothing.
    /// </summary>
    private static char LetterOf(Key key)
        => key >= Key.A && key <= Key.Z ? (char)('A' + (key - Key.A)) : '\0';

    /// <summary>
    /// Whether a key is one the Home field maps use at all — a letter, a
    /// digit, Space, Up or Down, or the field punctuation — read from the
    /// key itself so the answer does not change with the modifier held.
    /// </summary>
    private static bool IsFieldActionKey(Key key)
        => LetterOf(key) != '\0'
        || (key >= Key.D0 && key <= Key.D9)
        || (key >= Key.NumPad0 && key <= Key.NumPad9)
        || key == Key.Space || key == Key.Up || key == Key.Down
        || key == Key.OemPlus || key == Key.Add
        || key == Key.OemMinus || key == Key.Subtract
        || key == Key.OemPeriod || key == Key.Decimal
        || key == Key.OemComma;

    /// <summary>
    /// A chord as it is spoken: "A", "Shift A", "Control A", "Control Shift
    /// A". Words, not glyphs, and no plus sign — this goes straight to a
    /// screen reader, and the keystroke-naming convention (#303) says name
    /// what the hands do in words that survive a low punctuation setting.
    /// "Control", not "Ctrl", because that is the word the lexicon already
    /// speaks for the JJ key ("Control J then Alt Q").
    /// </summary>
    private static string SpokenChord(ModifierKeys mods, char letter)
    {
        string name = letter.ToString();
        if ((mods & ModifierKeys.Shift) != 0) name = "Shift " + name;
        if ((mods & ModifierKeys.Control) != 0) name = "Control " + name;
        return name;
    }

    #region AdjustFreq

    /// <summary>
    /// Frequency field handler — digit-by-digit tuning.
    /// Up/Down tune by position (with optional step multiplier), digits enter frequency, K rounds to KHz.
    /// +N/-N sets a step multiplier (e.g. +25 at 1kHz position → Up/Down tunes by 25kHz).
    /// </summary>
    public void AdjustFreq(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        if (Rig == null) { AnnounceDeadHomeKey(field, e); return; }
        var key = RawKey(e);
        char ch = KeyToChar(e);

        // The two Shift chords every Home field owns, tested by KEY: `ch` is
        // never a letter while Shift is held (KeyToChar, #546), so a Shift
        // chord is a binding in its own right here, not a guard on the plain
        // letter. Kept inline because this handler implements the universal
        // keys itself instead of falling through to TryHandleUniversalHomeKey.
        if (key == Key.M && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            ToggleMuteAllSlices();
            e.Handled = true;
            return;
        }
        if (key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            ReleaseAllExtraSlicesAndAnnounce();
            e.Handled = true;
            return;
        }

        // Position within frequency field (0 = leftmost digit = highest significance)
        int fieldStart = _window.FreqOut.GetFieldPosition("Freq");
        int posInField = _window.FreqOut.SelectionStart - fieldStart;
        int fieldLen = _window.FreqOut.GetFieldLength("Freq");
        if (posInField < 0) posInField = 0;
        if (posInField >= fieldLen) posInField = fieldLen - 1;

        // Tune step: count actual digits to the right of cursor position.
        // Freq field text has dots and leading spaces (e.g. "   3.828.750"),
        // so we can't use fieldLen - skipping non-digit chars gives the correct exponent.
        string fieldText = _window.FreqOut.Read("Freq");
        int digitsToRight = 0;
        for (int i = posInField + 1; i < fieldText.Length; i++)
        {
            char c = fieldText[i];
            if (c != '.' && c != ' ')
                digitsToRight++;
        }
        ulong baseStep = 1;
        for (int i = 0; i < digitsToRight; i++)
            baseStep *= 10;
        ulong step = baseStep * (ulong)_stepMultiplier;

        // In step-entry mode, digits accumulate into the step buffer instead of entering frequency
        if (_inStepEntry && ch >= '0' && ch <= '9')
        {
            _stepBuffer += ch;
            if (int.TryParse(_stepBuffer, out int mult) && mult > 0)
            {
                _stepMultiplier = mult;
                string? stepUnit = Controls.FrequencyDisplay.GetStepNameForKey("Freq", posInField, fieldLen, fieldText);
                // stepUnit is like "1 kilohertz", "10 kilohertz" — strip the leading number
                // so "Step 5 1 kilohertz" becomes "Step 5 kilohertz"
                string unit = StripLeadingNumber(stepUnit) ?? "";
                Radios.ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.tuning.step_multiplier", ("mult", mult), ("unit", unit)).Trim(),
                    VerbosityLevel.Terse);
            }
            e.Handled = true;
            return;
        }

        // Quick-type frequency entry: digits, dot, Enter, Escape
        if (HandleQuickTypeKey(key, ch, e)) return;

        // Reset tune debounce on non-tuning keys (Up/Down/U/D are tuning keys)
        if (key != Key.Up && key != Key.Down && ch != 'U' && ch != 'D')
            ResetTuneDebounce();

        switch (key)
        {
            case Key.Up:
                _inStepEntry = false;
                TuneFreq(step);
                e.Handled = true;
                break;

            case Key.Down:
                _inStepEntry = false;
                TuneFreq(unchecked((ulong)(-(long)step)));
                e.Handled = true;
                break;

            default:
                if (ch == '+')
                {
                    _inStepEntry = true;
                    _stepBuffer = "";
                    _stepMultiplier = 1;
                    Radios.ScreenReaderOutput.Speak(Lexicon.Get("settings.tuning.step_entry"));
                    e.Handled = true;
                }
                else if (ch == '-')
                {
                    Radios.ScreenReaderOutput.Speak(
                        Lexicon.Get("settings.tuning.step_entry_plus_only"), VerbosityLevel.Terse);
                    e.Handled = true;
                }
                else if (ch == 'K')
                {
                    RoundToKHz();
                    // Also reset step multiplier
                    if (_stepMultiplier != 1)
                    {
                        _stepMultiplier = 1;
                        _inStepEntry = false;
                        _stepBuffer = "";
                        Radios.ScreenReaderOutput.Speak(
                            Lexicon.Get("settings.tuning.step_reset"), VerbosityLevel.Terse);
                    }
                    e.Handled = true;
                }
                else if (ch == 'P' && Keyboard.Modifiers == ModifierKeys.None)
                {
                    // P toggles split — same letter in both tuning modes, and
                    // a real toggle, not just "on" (#344). This was Jim-era S,
                    // which only turned split ON and meant something entirely
                    // different in Modern (the step picker), so one letter
                    // taught two lessons across a mode boundary. Noel's
                    // ruling: steps keep S, split gets one letter that works
                    // the same everywhere, both directions.
                    ToggleSplitAndAnnounce();
                    e.Handled = true;
                }
                else if (ch == 'T')
                {
                    // Toggle ShowXmitFrequency
                    if (GetShowXmitFrequency != null && SetShowXmitFrequency != null)
                    {
                        SetShowXmitFrequency(!GetShowXmitFrequency());
                        e.Handled = true;
                    }
                }
                else if (ch == 'V')
                {
                    // Cycle to next slice (VFO) — matches AdjustFreqModern and
                    // the universal-Home-key promise. Memory-mode access remains
                    // available via the JJ key: Ctrl+J then Alt+M.
                    // 2026-04-24: was delegating to AdjustVFO, which opened memory
                    // mode — inconsistent with Modern tuning mode and the docs.
                    CycleVFO(1, wrap: true);
                    e.Handled = true;
                }
                else if (ch == 'U')
                {
                    _inStepEntry = false;
                    TuneFreq(step);
                    e.Handled = true;
                }
                else if (ch == 'D')
                {
                    _inStepEntry = false;
                    TuneFreq(unchecked((ulong)(-(long)step)));
                    e.Handled = true;
                }
                else if (ch == 'F' && Keyboard.Modifiers == ModifierKeys.None)
                {
                    // F: One-shot read current frequency
                    _window.SpeakFrequency();
                    e.Handled = true;
                }
                // 2026-04-24: universal Home keys — same set as AdjustFreqModern,
                // so M/R/X/Q/= work from the Frequency field regardless of tuning
                // mode. Originally shipped only in AdjustFreqModern (Sprint 28
                // Phase 3.9 and Phase 5); Classic tuning mode was missing them
                // until Don found that F2 + M didn't mute in Classic.
                else if (ch == 'M')
                {
                    // Mute / unmute the active slice
                    ToggleSliceMuteAndAnnounce(interrupt: true);
                    e.Handled = true;
                }
                else if (ch == 'R')
                {
                    // Toggle RIT
                    var rit = new FlexBase.RITData(Rig.RIT);
                    rit.Active = !rit.Active;
                    Rig.RIT = rit;
                    ToggleFeedback.Announce("RIT", rit.Active, sentence: rit.Active
                        ? Lexicon.Get("settings.rit.on") : Lexicon.Get("settings.rit.off"));
                    e.Handled = true;
                }
                else if (ch == 'X')
                {
                    // Toggle XIT
                    var xit = new FlexBase.RITData(Rig.XIT);
                    xit.Active = !xit.Active;
                    Rig.XIT = xit;
                    ToggleFeedback.Announce("XIT", xit.Active, sentence: xit.Active
                        ? Lexicon.Get("settings.xit.on") : Lexicon.Get("settings.xit.off"));
                    e.Handled = true;
                }
                else if (ch == 'Q')
                {
                    // Toggle squelch (universal Home key, Sprint 28 Phase 3.9)
                    ToggleSquelch();
                    e.Handled = true;
                }
                else if (ch == '=')
                {
                    // Universal transceive toggle with memory of prior split TX.
                    ToggleTransceive();
                    e.Handled = true;
                }
                break;
        }

        // Period and comma: create and release a slice, unless number entry
        // owns them. Quick-type ran above and has already taken a period
        // that is a decimal point; this passes it the same state so a comma
        // typed mid-number releases nothing either (Noel, 2026-10-25 19:31).
        if (!e.Handled) TryHandleUniversalHomeKey(e, numberEntryActive: _inQuickType);
        // A letter nothing above claimed must not vanish in silence (#338).
        if (!e.Handled) AnnounceDeadHomeKey(field, e);
    }

    private void TuneFreq(ulong delta)
    {
        if (Rig == null || GetRXFrequency == null || SetRXFrequency == null) return;
        ulong current = GetRXFrequency();
        ulong newFreq = current + delta;
        if (newFreq > 0 && newFreq < 100_000_000_000UL) // sanity limit
        {
            // Spoken only when the rig admitted the tune (integration fix): a
            // locked or gone slice did not move, so its number is not said.
            if (!TuneTo(newFreq)) { SayStepRefusedWhileTransmitting(); return; }
            if (_freqReadout)
            {
                SpeakTuningDebounced(FormatFreqForSpeech(newFreq));
            }
            // A step is judged from where it started, not from the band
            // remembered at the last notice: a 60 m channel stop, a slice
            // change or a band jump elsewhere can leave that memory on another
            // band, and every step then said "Entering 60 meter band" again.
            CheckBandBoundary(newFreq, fromHz: current);
        }
    }

    /// <summary>
    /// Preferred frequency units for speech announcements. Set from PttConfig.
    /// </summary>
    public Radios.FrequencyUnits FrequencyUnits { get; set; } = Radios.FrequencyUnits.Hz;

    /// <summary>
    /// Format a frequency in Hz to a spoken string, respecting the units preference.
    /// Hz: "14.250.000", kHz: "14,225 kilohertz", MHz: "14.225 megahertz"
    /// </summary>
    private string FormatFreqForSpeech(ulong freqHz)
    {
        switch (FrequencyUnits)
        {
            case Radios.FrequencyUnits.kHz:
                double khz = freqHz / 1000.0;
                // The numeric format stays in code; only the wording is in the
                // store, so a change of wording can never change the rounding.
                return Lexicon.Get("settings.tuning.freq_kilohertz",
                    ("khz", khz.ToString(freqHz % 1000 == 0 ? "N0" : "N1")));

            case Radios.FrequencyUnits.MHz:
                double mhz = freqHz / 1_000_000.0;
                // Show enough decimals to represent the actual frequency
                // 3.806.000 → "3.806", 3.806.250 → "3.806250"
                return Lexicon.Get("settings.tuning.freq_megahertz",
                    ("mhz", mhz.ToString(freqHz % 1000 == 0 ? "N3" : "N6")));

            default: // Hz — original dotted format
                string s = freqHz.ToString();
                while (s.Length < 7) s = "0" + s;
                int len = s.Length;
                return s.Substring(0, len - 6) + "." + s.Substring(len - 6, 3) + "." + s.Substring(len - 3);
        }
    }

    /// <summary>
    /// Speak a tuning frequency with debounce. First step speaks immediately;
    /// subsequent steps within the debounce window reset a timer. When the timer fires,
    /// the current frequency is spoken (not the value from when the timer started).
    /// Debounce can be disabled via AudioOutputConfig.TuneDebounceEnabled.
    /// </summary>
    private void SpeakTuningDebounced(string message)
    {
        // Set suppression window so ShowFrequency doesn't double-speak
        TuningSpeechUntil = DateTime.UtcNow.AddMilliseconds(500);

        // Check debounce config — when disabled, speak every step
        var config = _window.CurrentAudioConfig;
        if (config != null && !config.TuneDebounceEnabled)
        {
            Radios.ScreenReaderOutput.Speak(message, VerbosityLevel.Terse, interrupt: true);
            return;
        }

        if (_firstTuneStep)
        {
            Radios.ScreenReaderOutput.Speak(message, VerbosityLevel.Terse, interrupt: true);
            _firstTuneStep = false;
            return; // Already spoke — don't also start debounce timer
        }

        _tuneDebounce?.Cancel();
        _tuneDebounce = new CancellationTokenSource();
        var token = _tuneDebounce.Token;

        var debounceMs = config?.TuneDebounceMs ?? 300;
        debounceMs = Math.Clamp(debounceMs, 50, 1000);

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(debounceMs, token);
                if (!token.IsCancellationRequested)
                {
                    var freqGetter = GetRXFrequency;
                    if (freqGetter != null)
                    {
                        var currentFreq = FormatFreqForSpeech(freqGetter());
                        Radios.ScreenReaderOutput.Speak(currentFreq, VerbosityLevel.Terse, interrupt: true);
                    }
                    _firstTuneStep = true;
                }
            }
            catch (TaskCanceledException) { }
        }, token);
    }

    /// <summary>
    /// Reset the tuning debounce state so the next tune step speaks immediately.
    /// Call on focus leave, field change, or non-tuning key press.
    /// </summary>
    public void ResetTuneDebounce()
    {
        _firstTuneStep = true;
        _tuneDebounce?.Cancel();
        _tuneDebounce = null;
    }

    /// <summary>
    /// Strip leading number from step names like "1 kilohertz" → "kilohertz".
    /// </summary>
    private static string? StripLeadingNumber(string? s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        int i = 0;
        while (i < s.Length && (char.IsDigit(s[i]) || s[i] == ' '))
            i++;
        return i > 0 && i < s.Length ? s.Substring(i) : s;
    }

    private void EnterFreqDigit(char digit, int posInField, int fieldLen)
    {
        if (Rig == null || FreqInt64 == null || SetRXFrequency == null) return;
        string fieldText = _window.FreqOut.Read("Freq");
        // Convert posInField (raw position with dots/spaces) to digit-only index
        int digitIndex = 0;
        for (int i = 0; i < posInField && i < fieldText.Length; i++)
        {
            if (fieldText[i] != '.' && fieldText[i] != ' ')
                digitIndex++;
        }
        // Strip formatting (spaces, dots)
        string clean = fieldText.Trim().Replace(" ", "").Replace(".", "");
        if (digitIndex >= 0 && digitIndex < clean.Length)
        {
            char[] chars = clean.ToCharArray();
            chars[digitIndex] = digit;
            string newText = new string(chars);
            try
            {
                ulong newFreq = FreqInt64(newText);
                if (newFreq > 0)
                {
                    if (!TuneTo(newFreq)) return;
                    if (FormatFreq != null)
                        Radios.ScreenReaderOutput.Speak(FormatFreq(newFreq.ToString()), VerbosityLevel.Terse);
                }
            }
            catch { /* ignore parse errors */ }
        }
        // Advance cursor
        if (posInField < fieldLen - 1)
            _window.FreqOut.SelectionStart++;
    }

    /// <summary>
    /// Ask the rig for <paramref name="hz"/> and say whether it was admitted
    /// (integration fix). A rig that reports nothing about it (no answer on
    /// this thread) counts as admitted, as before.
    /// </summary>
    private bool TuneTo(ulong hz)
    {
        SetRXFrequency!(hz);
        return Rig?.TuneAdmittedHere != false;
    }

    /// <summary>
    /// How long a run of refused tuning steps must pause before the next one
    /// counts as a new press (#1419, repair round 1). Longer than a screen
    /// reader's synthesised key pairs (about 250 ms) and the Windows repeat
    /// delay (about 500 ms, up to a second), so a held arrow is one burst.
    /// </summary>
    internal const int StepRefusalBurstGapMs = 1000;

    private long _lastTransmitStepRefusalMs = long.MinValue / 2;

    /// <summary>
    /// A tuning step refused because the radio is transmitting (the lock, or a
    /// held push to talk): said once per press burst, not per key repeat
    /// (#1419, repair round 1). The bench of 2026-12-16 found the arrows
    /// refused in silence while locked, with this sentence written and never
    /// reached. A step refused on a locked SLICE stays silent, as it always
    /// has.
    /// </summary>
    private void SayStepRefusedWhileTransmitting()
    {
        if (Rig?.TuneRefusedBecause != FlexBase.TuneRefusal.Transmitting) return;
        if (!StepRefusalStartsABurst(ref _lastTransmitStepRefusalMs, Environment.TickCount64)) return;   // more of the same press
        SayTuneRefused("a tuning step");
    }

    /// <summary>
    /// Whether a refused step at <paramref name="nowMs"/> begins a new press
    /// burst: the last refused step was at least
    /// <see cref="StepRefusalBurstGapMs"/> ago. Every refused step moves the
    /// mark, so a held arrow's repeats stay one burst however long it is held.
    /// </summary>
    internal static bool StepRefusalStartsABurst(ref long lastMs, long nowMs)
    {
        bool fresh = nowMs - lastMs >= StepRefusalBurstGapMs;
        lastMs = nowMs;
        return fresh;
    }

    /// <summary>
    /// A band jump or a 60 m channel stop the radio was not given: the refusal
    /// sound and a sentence, and nothing about where it would have gone. On a
    /// locked slice, or while the radio is transmitting, the sentence names
    /// that cause (#1043 F3); otherwise it is the typed entry's "Unable to tune
    /// this frequency". A single tuning STEP refused on a locked slice says
    /// nothing, as it always has; one refused while the radio is transmitting
    /// is said once per press (<see cref="SayStepRefusedWhileTransmitting"/>).
    /// </summary>
    internal void SayTuneRefused(string what)
    {
        var why = Rig?.TuneRefusedBecause ?? FlexBase.TuneRefusal.Other;
        // The gate refuses on our own key, which is down before the radio
        // transmits and stays down while the radio refuses it (#1419, repair
        // round 2): "the radio is transmitting" only when it reports so.
        bool keyDownOnly = why == FlexBase.TuneRefusal.Transmitting && !RadioReportsTransmitting();
        Tracing.TraceLine("FreqOut: " + what + " was not admitted (" + why + (keyDownOnly ? ", our key down, the radio not transmitting" : "")
            + "); no arrival, band memory or mode change", TraceLevel.Info);
        SayTypedTuneSpeech(RefusedTuneSpeech(why, Radios.ScreenReaderOutput.CurrentVerbosity, keyDownOnly));
    }

    /// <summary>The radio's own interlock reads Transmitting; false with no radio or when it cannot be read.</summary>
    private bool RadioReportsTransmitting()
    {
        try { return Rig?.ReadTuneStanding().Transmitting == true; }
        catch { return false; }
    }

    /// <summary>
    /// What a refused band jump or 60 m channel stop says, by its cause: the
    /// refusal sound always, and a sentence naming a locked slice or a
    /// transmitting radio, else the typed entry's own refusal.
    /// </summary>
    /// <param name="keyDownOnly">Refused because our key is down while the
    /// radio does not report transmitting (#1419, repair round 2): a refused or
    /// not yet answered key. Said as the key being down, not as transmitting.</param>
    internal static (bool Beep, string? Sentence, bool Arrived) RefusedTuneSpeech(FlexBase.TuneRefusal why, VerbosityLevel level,
        bool keyDownOnly = false)
        => why switch
        {
            FlexBase.TuneRefusal.SliceLocked => (true, Lexicon.Get("settings.tuning.refused_slice_locked"), false),
            FlexBase.TuneRefusal.Transmitting when keyDownOnly => (true, Lexicon.Get("settings.tuning.refused_key_down"), false),
            FlexBase.TuneRefusal.Transmitting => (true, Lexicon.Get("settings.tuning.refused_transmitting"), false),
            // An Audio Check holds the transmitter and the jump would leave the
            // transmit slice's band (#1444, repair round nine): the check's sentence.
            FlexBase.TuneRefusal.CheckHoldsTransmitter => (true, Lexicon.Get("audio.tune.not_during_check"), false),
            _ => TypedTuneSpeech(FlexBase.TuneAnswer.Refused, level),
        };

    private void RoundToKHz()
    {
        if (Rig == null || GetRXFrequency == null || SetRXFrequency == null) return;
        ulong freq = GetRXFrequency();
        ulong rounded = ((freq + 500) / 1000) * 1000;
        SetRXFrequency(rounded);
    }

    #endregion

    #region QuickType

    /// <summary>
    /// Accumulate a digit into the quick-type frequency entry buffer.
    /// After a 1-second pause, prompts for confirmation.
    /// </summary>
    private void QuickTypeDigit(char digit)
    {
        var now = DateTime.Now;
        if (!_inQuickType || (now - _lastDigitTime).TotalMilliseconds > 1500)
        {
            // Start new quick-type session
            _quickTypeBuffer = "";
            _inQuickType = true;
        }

        _quickTypeBuffer += digit;
        _lastDigitTime = now;

        // Play typing sound
        EarconPlayer.PlayTypingSound(digit, TypingSound);

        // Speak the digit for feedback
        Radios.ScreenReaderOutput.Speak(digit.ToString(), VerbosityLevel.Terse, true);

        // Cancel any pending timeout
        _quickTypeTimeout?.Cancel();
        _quickTypeTimeout = new CancellationTokenSource();
        var token = _quickTypeTimeout.Token;

        // Prompt after 1 second of no input
        Task.Delay(1000, token).ContinueWith(t =>
        {
            if (!t.IsCanceled)
                _window.Dispatcher.BeginInvoke(new Action(PromptQuickType));
        });
    }

    /// <summary>
    /// Accept a decimal point during quick-type entry.
    /// </summary>
    private void QuickTypeDot()
    {
        if (!_inQuickType) return;
        if (_quickTypeBuffer.Contains('.')) return; // only one decimal allowed

        _quickTypeBuffer += '.';
        _lastDigitTime = DateTime.Now;
        Radios.ScreenReaderOutput.Speak(
            Lexicon.Get("settings.tuning.quick_type_point"), VerbosityLevel.Terse, true);

        // Reset the timeout
        _quickTypeTimeout?.Cancel();
        _quickTypeTimeout = new CancellationTokenSource();
        var token = _quickTypeTimeout.Token;
        Task.Delay(1000, token).ContinueWith(t =>
        {
            if (!t.IsCanceled)
                _window.Dispatcher.BeginInvoke(new Action(PromptQuickType));
        });
    }

    /// <summary>
    /// A comma during quick-type entry: a thousands separator, accepted and
    /// otherwise ignored (Noel, 2026-10-25 20:35: "if you're typing
    /// frequencies, it could be a thousands separator"). It is kept in the
    /// buffer only so the parse can see that the whole part was grouped, which
    /// makes the number kilohertz: "14,225.000" is 14.225 megahertz. After the
    /// decimal point a comma groups nothing and is dropped. Says nothing: it
    /// changes no digit, and the digits already speak. A separator setting is
    /// #825, not this.
    /// </summary>
    private void QuickTypeSeparator()
    {
        if (!_inQuickType) return;
        if (!_quickTypeBuffer.Contains('.')) _quickTypeBuffer += ',';
        _lastDigitTime = DateTime.Now;

        // Reset the timeout, as a digit or the point does, so the
        // confirmation prompt does not land in the middle of the number.
        _quickTypeTimeout?.Cancel();
        _quickTypeTimeout = new CancellationTokenSource();
        var token = _quickTypeTimeout.Token;
        Task.Delay(1000, token).ContinueWith(t =>
        {
            if (!t.IsCanceled)
                _window.Dispatcher.BeginInvoke(new Action(PromptQuickType));
        });
    }

    /// <summary>
    /// Speak confirmation prompt after typing pause.
    /// </summary>
    private void PromptQuickType()
    {
        if (!_inQuickType || string.IsNullOrEmpty(_quickTypeBuffer)) return;

        double? freqMhz = ParseQuickTypeFreq(_quickTypeBuffer);
        if (freqMhz == null)
        {
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.tuning.quick_type_invalid_prompt"), VerbosityLevel.Critical, true);
            return;
        }

        string display = FormatFreqForSpeech(freqMhz.Value);
        Radios.ScreenReaderOutput.Speak(
            Lexicon.Get("settings.tuning.quick_type_confirm", ("freq", display)),
            VerbosityLevel.Terse, true);
    }

    /// <summary>
    /// Parse the quick-type buffer into a frequency in MHz.
    /// Digits without decimal = kHz. With decimal = MHz. A thousands separator
    /// in the whole part (a comma, see <see cref="QuickTypeSeparator"/>) means
    /// the number was written in kHz, decimal or not: "14,225.000" and
    /// "14,225" are both 14.225 MHz.
    /// </summary>
    internal static double? ParseQuickTypeFreq(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;

        int point = input.IndexOf('.');
        string whole = point < 0 ? input : input.Substring(0, point);
        if (whole.Contains(','))
        {
            // Grouped thousands: kilohertz, with the decimal (if any) a
            // fraction of a kilohertz.
            if (double.TryParse(input.Replace(",", ""), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double groupedKhz)
                && groupedKhz > 100 && groupedKhz < 500000)
                return groupedKhz / 1000.0;
            return null;
        }
        input = input.Replace(",", "");

        if (input.Contains('.'))
        {
            // Contains decimal — treat as MHz
            if (double.TryParse(input, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double mhz)
                && mhz > 0.1 && mhz < 500)
                return mhz;
        }
        else
        {
            // No decimal — treat as kHz, convert to MHz
            if (double.TryParse(input, out double khz) && khz > 100 && khz < 500000)
                return khz / 1000.0;
        }
        return null;
    }

    /// <summary>
    /// Format a frequency in MHz for spoken output.
    /// </summary>
    private static string FormatFreqForSpeech(double mhz)
    {
        if (mhz >= 1.0)
            return Lexicon.Get("settings.tuning.freq_megahertz", ("mhz", mhz.ToString("F3")));
        return Lexicon.Get("settings.tuning.freq_kilohertz", ("khz", (mhz * 1000).ToString("F0")));
    }

    /// <summary>
    /// Commit the quick-type frequency entry.
    /// </summary>
    private void CommitQuickType()
    {
        if (!_inQuickType || string.IsNullOrEmpty(_quickTypeBuffer)) return;
        _quickTypeTimeout?.Cancel();

        // Check for calibration reference before frequency parsing
        string? calibRef = CalibrationEngine.VerifyCalibration(_quickTypeBuffer);
        if (calibRef != null)
        {
            HandleCalibrationUnlock(calibRef);
            CancelQuickType();
            return;
        }

        double? freqMhz = ParseQuickTypeFreq(_quickTypeBuffer);
        if (freqMhz == null)
        {
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.tuning.quick_type_invalid"), VerbosityLevel.Critical, true);
            CancelQuickType();
            return;
        }

        // Convert MHz to Hz (ulong, our internal format)
        ulong freqHz = (ulong)(freqMhz.Value * 1_000_000);

        // Typewriter bell in mechanical mode, regular ding otherwise: the
        // entry is taken. It claims nothing about the radio.
        if (TypingSound == TypingSoundMode.Mechanical)
            EarconPlayer.TypewriterBellTone();
        else
            EarconPlayer.DingTone();
        string display = FormatFreqForSpeech(freqMhz.Value);
        // J28 (ruled by Noel 2026-11-06 16:52): nothing is said about the
        // frequency until the radio has answered THIS tune. The second bench
        // typed 60 MHz and heard "Frequency set to 60.000 megahertz", then the
        // frequency the radio kept. The tune goes out exactly as before
        // (VirtualRXFrequency), and the answer is said on the window's thread.
        // The answer comes with the typed tune it belongs to, and is said only
        // if that tune is still what the radio is doing when the window gets to
        // it (round five, Codex's re-check T1).
        var rig = Rig;
        if (rig == null)
            SayTypedTuneSpeech(TypedTuneSpeech(FlexBase.TuneAnswer.Refused, Radios.ScreenReaderOutput.CurrentVerbosity));
        else
            rig.TuneAwaitingAnswer(freqHz, (answer, tune) =>
                _window.Dispatcher.BeginInvoke(new Action(() => SayTypedTuneAnswer(answer, tune, display))));
        CancelQuickType();
    }

    /// <summary>
    /// Why an answer to <paramref name="tune"/> must not be said or acted on now,
    /// or null (round five, Codex's re-check T1). The window's rig must still be
    /// the one the frequency was typed on, and the tune must still be what that
    /// rig's radio is doing: its radio, connection, slice and request, and for
    /// an acceptance, its frequency. Pure but for the tune's own question.
    /// </summary>
    internal static string? TypedTuneAnswerStale(FlexBase? windowRig, FlexBase.TypedTune tune, FlexBase.TuneAnswer answer)
    {
        if (tune == null) return "it carries no typed tune";
        if (!ReferenceEquals(windowRig, tune.Rig)) return "the window's radio is no longer the one the frequency was typed on";
        return tune.WhyNoLongerCurrent(answer);
    }

    /// <summary>
    /// What a typed frequency's answer is said as (J28). Pure, so it can be
    /// tested without a window. Refused: the refusal sound and "Unable to tune
    /// this frequency" (Terse and Chatty both, Noel's wording; Chatty's slot is
    /// DRAFT for the keyboard audit). No answer yet: says so, once, without the
    /// refusal sound, since nothing was refused. Accepted: the arrival, as it
    /// always was.
    /// </summary>
    internal static (bool Beep, string? Sentence, bool Arrived) TypedTuneSpeech(FlexBase.TuneAnswer answer, VerbosityLevel level)
        => answer switch
        {
            FlexBase.TuneAnswer.Accepted => (false, null, true),
            FlexBase.TuneAnswer.Refused => (true, Lexicon.Get("settings.tuning.unable_to_tune", level), false),
            _ => (false, Lexicon.Get("settings.tuning.tune_no_answer"), false),
        };

    /// <summary>The refusal sound and sentence, or the no-answer sentence. True when one was said.</summary>
    private static bool SayTypedTuneSpeech((bool Beep, string? Sentence, bool Arrived) said)
    {
        // The refusal sound the app already uses for a key or command it cannot
        // carry out (the JJ key's "not recognised"): there is no other error earcon.
        if (said.Beep) EarconPlayer.LeaderInvalidTone();
        if (said.Sentence == null) return false;
        Radios.ScreenReaderOutput.Speak(said.Sentence, VerbosityLevel.Terse, true,
            subject: Radios.Speech.SpeechSubject.TypedTuneAnswer);
        return true;
    }

    /// <summary>
    /// The radio's answer to a typed frequency, on the window's thread (J28).
    /// Only an accepted tune says where it landed, crosses a band boundary, or
    /// asks 60 m for its mode: a refused one changed nothing.
    /// </summary>
    private void SayTypedTuneAnswer(FlexBase.TuneAnswer answer, FlexBase.TypedTune tune, string display)
    {
        // Asked HERE, as the window runs it (round five, T1): a valid answer to
        // an old request never describes or reconfigures the radio now.
        string? stale = TypedTuneAnswerStale(Rig, tune, answer);
        if (stale != null)
        {
            Tracing.TraceLine("CommitQuickType: the radio's " + answer + " is not said - " + stale, TraceLevel.Info);
            return;
        }
        var said = TypedTuneSpeech(answer, Radios.ScreenReaderOutput.CurrentVerbosity);
        if (SayTypedTuneSpeech(said)) return;
        if (!said.Arrived) return;
        ulong freqHz = tune.Hz;
        // The typed tune's own rig, never whatever the window holds by now
        // (round five, T1); with no mode known, no correction (#312). And its
        // side effects act on the SELECTED slice, so they run only when that is
        // the slice it was tuned on (round six, Codex's re-check T2).
        var rig = tune.Rig;
        if (!tune.TypedOnTheSelectedSlice)
        {
            Radios.ScreenReaderOutput.Speak(QuickTypeCommitOutcome(License?.Country ?? "US", freqHz, null, display).Arrival,
                VerbosityLevel.Terse, true, subject: Radios.Speech.SpeechSubject.TypedTuneAnswer);
            return;
        }
        CheckBandBoundary(freqHz);
        var outcome = QuickTypeCommitOutcome(License?.Country ?? "US", freqHz, rig?.Mode, display);
        if (rig != null && outcome.Correction != null)
        {
            _window.AskRadioForMode(() => SixtyMeterModeDelivery.Deliver(rig, outcome.Arrival, outcome.Correction,
                Radios.Speech.SpeechIntent.Interrupt));
        }
        else
            Radios.ScreenReaderOutput.Speak(outcome.Arrival, VerbosityLevel.Terse, true,
                subject: Radios.Speech.SpeechSubject.TypedTuneAnswer);
    }

    /// <summary>
    /// What a committed typed frequency owes the mode, and the arrival sentence
    /// (#312). Pure, so it can be tested without a window.
    /// </summary>
    /// <remarks>
    /// Typed entry is the second path #312's report named. Landing on a 60m
    /// frequency now asks for the same correction the band jump and the channel
    /// rotation ask for, through <see cref="SixtyMeterChannels.GetModeCorrection"/>:
    /// into the segment on a mode it does not keep (AM, FM, FreeDV), USB; onto
    /// a channel on anything but USB, DIGU or CW, USB or DIGU. A typed dial is
    /// never moved: a typed 5332.0 in USB stays there. The arrival carries NO mode clause: what may be said
    /// depends on whether the request left, which
    /// <see cref="SixtyMeterModeDelivery"/> knows and says (repair round two).
    /// With no current mode known (no rig) there is no correction.
    /// </remarks>
    internal static (SixtyMeterChannels.ModeCorrection? Correction, string Arrival) QuickTypeCommitOutcome(
        string country, ulong freqHz, string? currentMode, string display)
    {
        string arrival = Lexicon.Get("settings.tuning.freq_set", ("freq", display));
        if (currentMode == null) return (null, arrival);
        return (SixtyMeterChannels.GetModeCorrection(country, freqHz, currentMode), arrival);
    }

    /// <summary>
    /// The caret left a Home field. Leaving the Frequency field cancels an
    /// unfinished number (Noel, 2026-10-25 20:49), so that coming back later,
    /// a period there is a slice create again and not the decimal point of a
    /// number typed and abandoned minutes ago.
    /// </summary>
    /// <param name="fromKey">The field left.</param>
    /// <param name="toKey">Where the caret went, or null when focus left the display.</param>
    public void FieldLeft(string fromKey, string? toKey)
    {
        OffsetFieldLeft(fromKey, toKey);
        if (!LeavingEndsNumberEntry(fromKey, toKey) || !_inQuickType) return;
        Tracing.TraceLine("FreqOutHandlers: left the Frequency field with an unfinished number ("
            + _quickTypeBuffer + "); cancelled", TraceLevel.Info);
        CancelQuickType();
    }

    /// <summary>
    /// Whether moving from <paramref name="fromKey"/> to
    /// <paramref name="toKey"/> leaves the Frequency field, which is what
    /// ends number entry. A move that stays on it does not.
    /// </summary>
    internal static bool LeavingEndsNumberEntry(string fromKey, string? toKey)
        => fromKey == "Freq" && toKey != "Freq";

    /// <summary>
    /// Cancel quick-type entry and restore previous state.
    /// </summary>
    private void CancelQuickType()
    {
        _inQuickType = false;
        _quickTypeBuffer = "";
        _quickTypeTimeout?.Cancel();
    }

    /// <summary>
    /// Handle Enter/Escape/digit/dot keys during quick-type mode in a frequency field.
    /// Returns true if the key was consumed by quick-type.
    /// </summary>
    private bool HandleQuickTypeKey(Key key, char ch, KeyEventArgs e)
    {
        if (key == Key.Escape && _inQuickType)
        {
            CancelQuickType();
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.tuning.quick_type_cancelled"), VerbosityLevel.Terse, true);
            e.Handled = true;
            return true;
        }
        if (key == Key.Enter && _inQuickType)
        {
            CommitQuickType();
            e.Handled = true;
            return true;
        }
        if (ch >= '0' && ch <= '9')
        {
            QuickTypeDigit(ch);
            e.Handled = true;
            return true;
        }
        if (ch == '.' && _inQuickType)
        {
            QuickTypeDot();
            e.Handled = true;
            return true;
        }
        // Once a digit is typed, number entry owns the comma too: a thousands
        // separator (Noel, 2026-10-25 20:35). A bare comma, with no digit
        // typed, never gets here and releases a slice instead.
        if (ch == ',' && _inQuickType)
        {
            QuickTypeSeparator();
            e.Handled = true;
            return true;
        }
        // Letters: accumulate only when ALREADY in quick-type mode (for calibration references).
        // Do NOT start quick-type with letters — that would eat C (coarse/fine), F (speak freq), etc.
        if (_inQuickType && (ch >= 'A' && ch <= 'Z' || ch >= 'a' && ch <= 'z'))
        {
            _quickTypeBuffer += ch;
            _lastDigitTime = DateTime.Now;
            e.Handled = true;
            return true;
        }
        return false;
    }

    #endregion

    #region Slice cycling

    // AdjustVFO WAS HERE AND IS DELETED (#357).
    //
    // It was born wired: a5e55501 (2026-02-15) added the handler and the
    // `case "VFO":` in the same commit. Four days later 7f3fd111 renamed the
    // Home strip's "VFO" field to "Slice", wrote AdjustSlice for it, and
    // correctly removed the route — and left the method. It has been
    // unreachable since 2026-02-19. AdjustSlice (below) is its SUCCESSOR, not
    // its sibling; anything AdjustVFO did that still matters lives there.
    //
    // Dead handlers in this file are worse than ordinary dead code because
    // THEY READ AS EVIDENCE. This one carried a full letter map, and anyone
    // reading FreqOutHandlers.cs to learn the Home key layout found bindings
    // no keystroke could reach. That already happened: AdjustSliceOps was
    // written to mirror AdjustVFO's letter jump, and its comment still says so.
    //
    // Two of those bindings were actively wrong. AdjustVFO bound M to
    // memory-mode ON and V to memory-mode OFF, while M means mute and V means
    // cycle-slice from EVERY field in the Home strip (KeyInventory's
    // UniversalHome table, and TryHandleUniversalHomeKey below). V was
    // deliberately taken away from AdjustVFO on 2026-04-24 for exactly that
    // reason - see the comment in AdjustFreq - and memory-mode access moved to
    // the JJ key chord Ctrl+J, Alt+M. So the last copy of a semantic the project
    // had already ruled against was sitting one `case` away from being live.
    // Restoring a VFO or memory field by pattern-matching this file must NOT
    // bring M and V back with it.

    /// <summary>
    /// The slice step Down-arrow means on the Slice field while its arrows
    /// switch slices, and Up-arrow's negation of it: the slice arrow order
    /// setting (#318). Read by the Slice field only; the Slice operations
    /// field's arrows never walked the slice list.
    /// </summary>
    private static int SliceStepForDownArrow =>
        Radios.AccessibilityConfig.Current.SliceStepForDownArrow;

    private static int SliceStepForUpArrow => -SliceStepForDownArrow;

    private void CycleVFO(int direction, bool wrap = false)
    {
        if (Rig == null) return;
        int current = Rig.RXVFO;
        int total = Rig.MyNumSlices;
        if (total <= 0) return;

        Tracing.TraceLine($"CycleVFO:dir={direction} current={current} total={total} wrap={wrap}", TraceLevel.Info);

        int next = current + direction;
        if (wrap)
        {
            if (next >= total) next = 0;
            if (next < 0) next = total - 1;
        }
        else
        {
            if (next >= total)
            {
                string letter = Rig.VFOToLetter(current);
                Radios.ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.slice.at_last", ("letter", letter)), VerbosityLevel.Terse, true);
                return;
            }
            if (next < 0)
            {
                string letter = Rig.VFOToLetter(current);
                Radios.ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.slice.at_first", ("letter", letter)), VerbosityLevel.Terse, true);
                return;
            }
        }

        // Find next valid VFO
        int attempts = 0;
        while (!Rig.ValidVFO(next) && attempts < total)
        {
            next += direction;
            if (wrap)
            {
                if (next >= total) next = 0;
                if (next < 0) next = total - 1;
            }
            if (!wrap && (next >= total || next < 0))
            {
                string letter = Rig.VFOToLetter(current);
                // Keys stay literal at the call site so the static coverage
                // check can see them; the branch picks between two calls
                // rather than building one key.
                Radios.ScreenReaderOutput.Speak(
                    direction > 0
                        ? Lexicon.Get("settings.slice.at_last", ("letter", letter))
                        : Lexicon.Get("settings.slice.at_first", ("letter", letter)),
                    VerbosityLevel.Terse, true);
                return;
            }
            attempts++;
        }

        if (Rig.ValidVFO(next))
        {
            Rig.RXVFO = next;
            string letter = Rig.VFOToLetter(next);
            double freqMhz = Rig.GetVFOFrequency(next);
            string mode = Rig.GetVFOMode(next);
            string owner = Rig.GetSliceOwnerForVFO(next);
            string ownerSuffix = owner != null
                ? Lexicon.Get("settings.slice.owner_suffix", ("owner", owner))
                : "";
            string freqSuffix = freqMhz > 0
                ? Lexicon.Get("settings.slice.freq_suffix", ("freq", freqMhz.ToString("F3")), ("mode", Radios.ModeWords.Spoken(mode)))
                : "";
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.slice.with_detail",
                    ("letter", letter), ("freqSuffix", freqSuffix), ("ownerSuffix", ownerSuffix)),
                VerbosityLevel.Terse);
        }
        else
        {
            Tracing.TraceLine($"CycleVFO:no valid VFO found after {attempts} attempts, next={next}", TraceLevel.Warning);
        }
    }

    /// <summary>
    /// Direct slice select by letter — the letter is the radio's IDENTITY
    /// (A = radio slice index 0), never a position in our slice list; the two
    /// diverge after slice create/release churn. Pressing 'D' reaches radio
    /// slice D or speaks an honest miss (not created / in use by another
    /// station / beyond this radio). It never silently acts on a different
    /// slice, and never silently swallows the keystroke.
    /// </summary>
    private void SelectSliceByLetter(char ch)
    {
        if (Rig == null) return;
        int radioIndex = ch - 'A';
        int target = Rig.SliceIndexToVFO(radioIndex);
        if (target >= 0)
        {
            Rig.RXVFO = target;
            // Announce the TRUE letter read back from the slice itself.
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.slice.active", ("letter", Rig.VFOToLetter(target))),
                VerbosityLevel.Terse, true);
        }
        else if (radioIndex >= Rig.TotalMaxSlices)
        {
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.slice.not_available", ("letter", ch)),
                VerbosityLevel.Critical, true);
        }
        else if (Rig.SliceIndexOwnedByOther(radioIndex))
        {
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.slice.in_use_by_other", ("letter", ch)),
                VerbosityLevel.Critical, true);
        }
        else
        {
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.slice.not_created", ("letter", ch)),
                VerbosityLevel.Critical, true);
        }
    }

    #endregion

    #region AdjustSlice

    /// <summary>
    /// Single slice field handler — Space cycles active slice, M toggles mute,
    /// T sets transmit, digit keys jump to specific slice.
    /// Period (.) creates a new slice, comma (,) releases the current slice.
    /// </summary>
    public void AdjustSlice(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        if (Rig == null) { AnnounceDeadHomeKey(field, e); return; }
        var key = RawKey(e);
        char ch = KeyToChar(e);
        int vfo = Rig.RXVFO;

        // Shift+M and Shift+Comma used to be claimed here, ahead of the
        // switch, so the 'M' and ',' cases would not eat them. KeyToChar no
        // longer yields a character for a shifted letter or comma (#546), so
        // the switch cannot see them and the universal fall-through at the
        // bottom binds both — one home for the pair instead of five.

        switch (ch)
        {
            case ' ':
                // Cycle to next valid slice (wraps around)
                CycleVFO(1, wrap: true);
                e.Handled = true;
                break;
            case 'M':
                // Toggle mute on current slice — same property as menu checkmark
                ToggleSliceMuteAndAnnounce(interrupt: false);
                e.Handled = true;
                break;
            case 'T':
                if (Rig.CanTransmit && Rig.ValidVFO(vfo))
                {
                    // #1444 repair round eight: a designation an Audio Check holding the transmitter refused says nothing more; the rig has said why.
                    if (!Rig.OperatorWriteRefusedByCheck(() => Rig.TXVFO = vfo))
                        Radios.ScreenReaderOutput.Speak(
                            Lexicon.Get("settings.slice.transmit", ("letter", Rig.VFOToLetter(vfo))),
                            VerbosityLevel.Terse);
                }
                e.Handled = true;
                break;
            // Sprint 28 Phase 5 — X rebound from transceive to XIT toggle for
            // cross-field consistency. Transceive moved to '=' (mnemonic: RX = TX).
            case '=':
                // Transceive: set both RX and TX to current slice (formerly X)
                if (Rig.ValidVFO(vfo))
                {
                    Rig.RXVFO = vfo;
                    // #1444 repair round eight: a designation an Audio Check holding the transmitter refused says nothing more; the rig has said why.
                    if (!(Rig.CanTransmit && Rig.OperatorWriteRefusedByCheck(() => Rig.TXVFO = vfo)))
                        Radios.ScreenReaderOutput.Speak(
                            Lexicon.Get("settings.slice.transceive", ("letter", Rig.VFOToLetter(vfo))),
                            VerbosityLevel.Terse);
                }
                e.Handled = true;
                break;
            case 'X':
                // Sprint 28 Phase 5 — X is now XIT toggle on all three home
                // fields (Slice, SliceOps, Home). Matches the frequency field's
                // existing X=XIT semantic.
                {
                    var xit = new FlexBase.RITData(Rig.XIT);
                    xit.Active = !xit.Active;
                    Rig.XIT = xit;
                    ToggleFeedback.Announce("XIT", xit.Active, sentence: xit.Active
                        ? Lexicon.Get("settings.xit.on") : Lexicon.Get("settings.xit.off"));
                }
                e.Handled = true;
                break;
            case 'R':
                // Sprint 28 Phase 5 — R is now RIT toggle on all three home
                // fields. Was pan-right on the Slice field; pan moved to
                // PageUp/Home/PageDown, and with #517 to the audio layer
                // (those keys now say so).
                {
                    var rit = new FlexBase.RITData(Rig.RIT);
                    rit.Active = !rit.Active;
                    Rig.RIT = rit;
                    ToggleFeedback.Announce("RIT", rit.Active, sentence: rit.Active
                        ? Lexicon.Get("settings.rit.on") : Lexicon.Get("settings.rit.off"));
                }
                e.Handled = true;
                break;
            case 'Q':
                // Sprint 28 Phase 3.9 — Q is squelch toggle on all three home fields.
                // Matches the M/V/R/X universal-hotkey pattern.
                ToggleSquelch();
                e.Handled = true;
                break;
            // Period and comma, create and release, are universal Home keys
            // now (Noel, 2026-10-25 19:31): they fall through to
            // TryHandleUniversalHomeKey at the bottom, which owns them for
            // every field, this one included.
            default:
                switch (key)
                {
                    // The bare arrows are the operator's choice (#517, ruled by
                    // Noel 2026-11-09 21:01): "Tune with Up and Down on the Slice field"
                    // in Settings, Accessibility, Slice list. Unchecked (the
                    // default, AccessibilityConfig's initialiser) they switch
                    // slices in the slice arrow order, as before the
                    // 2026-11-09 batch; checked, they tune by the coarse step
                    // through the same TuneByStep the tuning commands run. The
                    // box is read in this one branch, so flipping the default
                    // later is one line there.
                    case Key.Up:
                    case Key.Down:
                        if (Radios.AccessibilityConfig.Current.SliceFieldArrowsTune)
                            TuneByStep(coarse: true, key == Key.Up ? 1 : -1);
                        else
                            CycleVFO(key == Key.Up ? SliceStepForUpArrow : SliceStepForDownArrow);
                        e.Handled = true;
                        break;
                    // Pan is back on this field whatever the box says (Noel,
                    // 2026-11-09 20:51), exactly as before the 2026-11-09
                    // batch: Page Down hard left, Home centre, Page Up hard
                    // right. The audio layer's P stays as well.
                    case Key.PageDown:
                        if (Rig.ValidVFO(vfo))
                        {
                            Rig.SetVFOPan(vfo, FlexBase.MinPan);
                            Radios.ScreenReaderOutput.Speak(
                                Lexicon.Get("settings.pan.left"), VerbosityLevel.Terse);
                        }
                        e.Handled = true;
                        break;
                    case Key.Home:
                        if (Rig.ValidVFO(vfo))
                        {
                            Rig.SetVFOPan(vfo, (FlexBase.MaxPan - FlexBase.MinPan) / 2);
                            Radios.ScreenReaderOutput.Speak(
                                Lexicon.Get("settings.pan.center"), VerbosityLevel.Terse);
                        }
                        e.Handled = true;
                        break;
                    case Key.PageUp:
                        if (Rig.ValidVFO(vfo))
                        {
                            Rig.SetVFOPan(vfo, FlexBase.MaxPan);
                            Radios.ScreenReaderOutput.Speak(
                                Lexicon.Get("settings.pan.right"), VerbosityLevel.Terse);
                        }
                        e.Handled = true;
                        break;
                }

                if (ch >= '0' && ch <= '9')
                {
                    // QB Track H (2026-08-07): a jump to a slice that isn't
                    // created used to be silent — no-silent-keystrokes says
                    // the miss must speak too.
                    int target = ch - '0';
                    if (Rig.ValidVFO(target))
                    {
                        Rig.RXVFO = target;
                        Radios.ScreenReaderOutput.Speak(
                            Lexicon.Get("settings.slice.active", ("letter", Rig.VFOToLetter(target))),
                            VerbosityLevel.Terse);
                    }
                    else if (target < 8)
                    {
                        Radios.ScreenReaderOutput.Speak(
                            Lexicon.Get("settings.slice.not_created", ("letter", (char)('A' + target))),
                            VerbosityLevel.Terse, true);
                    }
                    else
                    {
                        Radios.ScreenReaderOutput.Speak(
                            Lexicon.Get("settings.slice.no_such"), VerbosityLevel.Terse, true);
                    }
                    e.Handled = true;
                }
                else if (ch >= 'A' && ch <= 'H')
                {
                    // Direct slice select by letter — identity, not position.
                    SelectSliceByLetter(ch);
                    e.Handled = true;
                }
                break;
        }

        // Universal Home keys fall-through — QB Track H (2026-08-07): the
        // Slice field handled M/R/X/Q/= inline but was missing V (cycle
        // slice), breaking the "works from ANY Home field" promise.
        if (!e.Handled) TryHandleUniversalHomeKey(e);
        if (!e.Handled) AnnounceDeadHomeKey(field, e);
    }

    private void AdjustGain(int vfo, int delta)
    {
        if (Rig == null) return;
        int current = Rig.GetVFOGain(vfo);
        int newVal = Math.Clamp(current + delta, FlexBase.MinGain, FlexBase.MaxGain);
        Rig.SetVFOGain(vfo, newVal);
        // interrupt=true to cut off NVDA's TextBox content change reading
        Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.volume.level", ("level", newVal)),
                Radios.Speech.SpeechIntent.Latest,
                VerbosityLevel.Terse,
                coalesceKey: "slice-volume");
    }

    private void AdjustPan(int vfo, int delta)
    {
        if (Rig == null) return;
        int current = Rig.GetVFOPan(vfo);
        int newVal = Math.Clamp(current + delta, FlexBase.MinPan, FlexBase.MaxPan);
        Rig.SetVFOPan(vfo, newVal);
        Radios.ScreenReaderOutput.Speak(
            Lexicon.Get("settings.pan.level", ("level", newVal)), VerbosityLevel.Terse);
    }

    /// <summary>
    /// One step of the active slice's volume (#1377): above zero louder,
    /// below zero quieter.
    /// </summary>
    /// <remarks>
    /// <para>The seam for the SliceVolumeUp and SliceVolumeDown commands
    /// (Ctrl+Shift+Up and Ctrl+Shift+Down by default; Noel, 2026-12-11 12:35).
    /// It is <see cref="AdjustGain"/> with <see cref="FlexBase.GainIncrement"/>,
    /// exactly what the Slice operations field's Up and Down run when its
    /// arrows are set to volume, so the step, the clamp and the spoken value
    /// are one path, not two. Like that field, it does nothing when there is
    /// no valid active slice.</para>
    /// </remarks>
    public void StepActiveSliceVolume(int direction)
    {
        if (Rig == null || direction == 0) return;
        int vfo = Rig.RXVFO;
        if (Rig.ValidVFO(vfo))
            AdjustGain(vfo, direction > 0 ? FlexBase.GainIncrement : -FlexBase.GainIncrement);
    }

    /// <summary>
    /// One step of the active slice's pan (#1377): above zero to the right,
    /// below zero to the left.
    /// </summary>
    /// <remarks>
    /// <para>The seam for the SlicePanRight and SlicePanLeft commands
    /// (Ctrl+Shift+Right and Ctrl+Shift+Left by default; Noel, 2026-12-11
    /// 12:39). It is <see cref="AdjustPan"/> with <see cref="FlexBase.PanIncrement"/>,
    /// exactly what Page Up (right) and Page Down (left) run on the Slice
    /// operations field, with the same spoken position. Like that field, it
    /// does nothing when there is no valid active slice.</para>
    /// </remarks>
    public void StepActiveSlicePan(int direction)
    {
        if (Rig == null || direction == 0) return;
        int vfo = Rig.RXVFO;
        if (Rig.ValidVFO(vfo))
            AdjustPan(vfo, direction > 0 ? FlexBase.PanIncrement : -FlexBase.PanIncrement);
    }

    #endregion

    #region AdjustSliceOps

    /// <summary>
    /// Slice Operations field handler — tuning or volume, pan, and mute.
    /// Up/Down tune by the coarse step or change the slice's volume, the
    /// operator's choice (#517), PageUp/PageDown = pan, Space = mute toggle.
    ///
    /// <para>
    /// Sprint 26 Phase 8 Jim-parity: letter shortcuts match Jim's original
    /// slice-status-row vocabulary. <c>M</c> and <c>Space</c> both toggle
    /// mute.
    /// </para>
    /// <para>
    /// <b>Until 2026-09-21 <c>M</c> here only ever muted, and this comment
    /// said that was "the point (#345, ruled by Noel 2026-08-28)". It was
    /// not his ruling.</b> What he said that day, in full: <i>"what's slice
    /// sounding anyway, it doesn't do anything"</i> and <i>"I'd just delete
    /// slice sounding, makes no damn sense to me. We already have mute."</i>
    /// He ruled <c>S</c> deleted and nothing else; the pileup rationale for
    /// an idempotent <c>M</c> was written by whoever recorded the task and
    /// signed with his name. Meanwhile <c>M</c> TOGGLED on the Frequency
    /// field, the Slice field, the Mute field and the universal Home key —
    /// five sites to this one — so the same key meant two things depending
    /// on where focus was, and the attribution is what kept a sweep from
    /// fixing it. Noel found it at the radio: <i>"pressing m says slice a
    /// muted and then doesn't toggle."</i> There is still no <c>S</c>, and
    /// that part of #345 stands.
    /// </para>
    /// </summary>
    public void AdjustSliceOps(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        if (Rig == null) { AnnounceDeadHomeKey(field, e); return; }
        var key = RawKey(e);
        char ch = KeyToChar(e);
        int vfo = Rig.RXVFO;

        // #583 evidence, diagnostic only. This is where Down becomes a gain
        // change; viaSystem=true here means the key arrived while Alt owned the
        // keyboard, i.e. the menu bar was selected and the field got it anyway.
        Tracing.TraceLine($"KEYROUTE wpf.AdjustSliceOps key={key} viaSystem={e.Key == Key.System} mods={Keyboard.Modifiers} handledOnEntry={e.Handled}", TraceLevel.Info);

        // Shift+M and Shift+Comma used to be claimed here too; see the note
        // at the top of AdjustSlice. The universal fall-through below binds
        // both, and nothing in this switch can see a shifted character.

        switch (key)
        {
            // The bare arrows are the operator's choice (#517, ruled by Noel
            // 2026-11-09 21:01): "Tune with Up and Down in Slice operations"
            // in Settings, Accessibility, Slice list. Checked (the default,
            // AccessibilityConfig's initialiser) they tune by the coarse step;
            // unchecked they change this slice's volume, as before the
            // 2026-11-09 batch. Read in this one branch.
            case Key.Up:
            case Key.Down:
                if (Radios.AccessibilityConfig.Current.SliceOpsFieldArrowsTune)
                    TuneByStep(coarse: true, key == Key.Up ? 1 : -1);
                else if (Rig.ValidVFO(vfo))
                    AdjustGain(vfo, key == Key.Up ? FlexBase.GainIncrement : -FlexBase.GainIncrement);
                e.Handled = true;
                break;
            // Pan is back on this field whatever the box says (Noel,
            // 2026-11-09 20:51), exactly as before the 2026-11-09 batch.
            // TryHandleSliceRowKey lets Page Up and Page Down through to here.
            case Key.PageUp:
                if (Rig.ValidVFO(vfo))
                    AdjustPan(vfo, FlexBase.PanIncrement);
                e.Handled = true;
                break;
            case Key.PageDown:
                if (Rig.ValidVFO(vfo))
                    AdjustPan(vfo, -FlexBase.PanIncrement);
                e.Handled = true;
                break;
            default:
                if (ch == ' ')
                {
                    // Toggle mute — fastest path, Jim's "space bar" pattern.
                    // This site already named its slice; it now shares the one
                    // helper with the other five so a future wording change
                    // cannot land on some of them (#313).
                    ToggleSliceMuteAndAnnounce(interrupt: true);
                    e.Handled = true;
                }
                else if (ch == 'M')
                {
                    // M mutes AND unmutes, the same as Space just above and the
                    // same as M on every other Home surface. See the summary
                    // on this method for why it did not until 2026-09-21.
                    ToggleSliceMuteAndAnnounce(interrupt: true);
                    e.Handled = true;
                }
                else if (ch >= 'A' && ch <= 'H')
                {
                    // Direct slice select by letter — identity, not position.
                    // Mirrors AdjustVFO's letter-jump so the Slice Operations
                    // field behaves consistently with the Slice selector.
                    SelectSliceByLetter(ch);
                    e.Handled = true;
                }
                else if (ch == 'T')
                {
                    // Jim parity: make this slice the TX slice.
                    if (Rig.CanTransmit && Rig.ValidVFO(vfo))
                    {
                        // #1444 repair round eight: a designation an Audio Check holding the transmitter refused says nothing more; the rig has said why.
                        if (!Rig.OperatorWriteRefusedByCheck(() => Rig.TXVFO = vfo))
                            Radios.ScreenReaderOutput.Speak(
                                Lexicon.Get("settings.slice.transmit", ("letter", Rig.VFOToLetter(vfo))),
                                VerbosityLevel.Terse, true);
                    }
                    e.Handled = true;
                }
                else if (ch == '=')
                {
                    // Sprint 28 Phase 5 — transceive rebound from X to '=' (RX = TX)
                    // so X can carry XIT toggle on all three home fields consistently.
                    // Preserves Jim-parity (a dedicated transceive hotkey still exists);
                    // just a different key, same semantic.
                    if (Rig.ValidVFO(vfo))
                    {
                        Rig.RXVFO = vfo;
                        // #1444 repair round eight: a designation an Audio Check holding the transmitter refused says nothing more; the rig has said why.
                        if (!(Rig.CanTransmit && Rig.OperatorWriteRefusedByCheck(() => Rig.TXVFO = vfo)))
                            Radios.ScreenReaderOutput.Speak(
                                Lexicon.Get("settings.slice.transceive", ("letter", Rig.VFOToLetter(vfo))),
                                VerbosityLevel.Terse, true);
                    }
                    e.Handled = true;
                }
                else if (ch == 'X')
                {
                    // Sprint 28 Phase 5 — X is XIT toggle on all three home fields.
                    var xit = new FlexBase.RITData(Rig.XIT);
                    xit.Active = !xit.Active;
                    Rig.XIT = xit;
                    ToggleFeedback.Announce("XIT", xit.Active, sentence: xit.Active
                        ? Lexicon.Get("settings.xit.on") : Lexicon.Get("settings.xit.off"));
                    e.Handled = true;
                }
                else if (ch == 'R')
                {
                    // Sprint 28 Phase 5 — R is RIT toggle on all three home fields.
                    var rit = new FlexBase.RITData(Rig.RIT);
                    rit.Active = !rit.Active;
                    Rig.RIT = rit;
                    ToggleFeedback.Announce("RIT", rit.Active, sentence: rit.Active
                        ? Lexicon.Get("settings.rit.on") : Lexicon.Get("settings.rit.off"));
                    e.Handled = true;
                }
                else if (ch == 'Q')
                {
                    // Sprint 28 Phase 3.9 — Q is squelch toggle on all three home fields
                    // (SliceOps). Matches the M/V/R/X universal-hotkey pattern.
                    ToggleSquelch();
                    e.Handled = true;
                }
                break;
        }

        // Universal Home keys fall-through — QB Track H (2026-08-07): the
        // Slice operations field was missing V (cycle slice) from the
        // universal set. Its own M/T/=/X/R/Q claims above win first.
        if (!e.Handled) TryHandleUniversalHomeKey(e);
        if (!e.Handled) AnnounceDeadHomeKey(field, e);
    }

    #endregion

    #region AdjustSplit

    /// <summary>
    /// The one split toggle. Flips split and says which way it went — used by
    /// the Split field's Space/Up/Down and by <c>P</c> on the frequency field
    /// in both tuning modes (#344). One implementation on purpose: two homes
    /// for one idea is this project's dominant defect, and split's wording
    /// lives in settings.split.on / settings.split.off and nowhere else.
    /// </summary>
    /// <remarks>
    /// <b>Which way a toggle asks</b> (#1468 repair 1): the opposite of what
    /// split reads now, EXCEPT when the transmit position names no slice of
    /// ours. Split reads off then, so asking for on was refused and left the
    /// broken position where it was; asking for off brings transmit back to
    /// the receive slice, which is the repair. The deliberate No Transmit
    /// Slice is not a broken position, and is left alone either way.
    /// </remarks>
    internal void ToggleSplitAndAnnounce()
    {
        if (GetSplitVFOs == null || SetSplitVFOs == null) return;
        bool requested = !GetSplitVFOs() && Rig?.TransmitPositionNamesNoSlice != true;
        SetSplitAndAnnounce(requested);
    }

    /// <summary>
    /// Ask for split <paramref name="requested"/> and say what is TRUE
    /// afterwards (#1468 repair 1): every split key comes here, the Split
    /// field's S, Space, Up, Down and P, and P on the frequency field. The S
    /// key said "Split on" whatever happened until then.
    /// </summary>
    /// <remarks>
    /// <para>When the rig refused and said why itself (an Audio Check holds
    /// the transmitter, or the radio is keyed, #1474), nothing more is
    /// said.</para>
    /// <para>Otherwise the state is read back. When it is what was asked, it
    /// is said ("Split on", "Split off"). When it is not, the reason is said
    /// with the tone of the state it is in: transmit is not available on this
    /// connection, no transmit slice is set (the operator's own No Transmit
    /// Slice, left alone), or only one slice is active (nothing to split
    /// onto). Any other miss says the state read back.</para>
    /// </remarks>
    internal void SetSplitAndAnnounce(bool requested)
    {
        if (GetSplitVFOs == null || SetSplitVFOs == null) return;
        var rig = Rig;
        bool refusedAndSaid = rig != null
            ? rig.OperatorWriteRefusedByCheck(() => SetSplitVFOs(requested))
            : Do(() => SetSplitVFOs(requested));
        if (refusedAndSaid) return;
        bool now = GetSplitVFOs();
        string? why = now == requested || rig == null ? null : SplitRefusalSentence(rig, requested);
        ToggleFeedback.Announce("Split", now, speak: SpeakSplit,
            sentence: why ?? Lexicon.Get(now ? "settings.split.on" : "settings.split.off"));

        static bool Do(Action a) { a(); return false; }
    }

    /// <summary>Why a split request changed nothing, or null to say the state read back.</summary>
    internal static string? SplitRefusalSentence(FlexBase rig, bool requested)
    {
        if (!rig.CanTransmit) return Lexicon.Get("settings.txslice.transmit_unavailable");
        if (!requested) return null;
        if (!rig.HasTransmitSlice && !rig.TransmitPositionNamesNoSlice) return Lexicon.Get("settings.slice.no_transmit_slice");
        if (rig.MyNumSlices < 2) return Lexicon.Get("settings.slice.only_one_active");
        return null;
    }

    private static void SpeakSplit(string said) =>
        Radios.ScreenReaderOutput.Speak(said, VerbosityLevel.Terse, interrupt: true, subject: Radios.Speech.SpeechSubject.Split);

    /// <summary>
    /// Split field handler — toggle split mode.
    /// </summary>
    public void AdjustSplit(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        if (Rig == null) { AnnounceDeadHomeKey(field, e); return; }
        var key = RawKey(e);
        char ch = KeyToChar(e);

        switch (key)
        {
            case Key.Space:
            case Key.Up:
            case Key.Down:
                ToggleSplitAndAnnounce();
                e.Handled = true;
                break;
            default:
                if (ch == 'S')
                {
                    // S asks for split on, and says what is true afterwards
                    // (#1468 repair 1): it said "Split on" whatever happened.
                    SetSplitAndAnnounce(true);
                    e.Handled = true;
                }
                else if (ch == 'T')
                {
                    // Show TX frequency
                    SetShowXmitFrequency?.Invoke(true);
                    Radios.ScreenReaderOutput.Speak(
                        Lexicon.Get("settings.split.showing_tx_freq"), VerbosityLevel.Terse);
                    e.Handled = true;
                }
                else if (ch == 'P' && Keyboard.Modifiers == ModifierKeys.None)
                {
                    // P toggles split here too (#361, Noel's ruling: "Should
                    // it not at least toggle split on the split field?"). P is
                    // THE split letter — it toggles from the frequency field
                    // in both tuning modes (#344) — and the field named Split
                    // is the first place an operator who has learned it will
                    // try it. Same toggle, same announcement, everywhere.
                    ToggleSplitAndAnnounce();
                    e.Handled = true;
                }
                break;
        }

        // Universal Home keys fall-through (M/V/R/X/Q/=, Shift+M, Shift+,)
        if (!e.Handled) TryHandleUniversalHomeKey(e);
        if (!e.Handled) AnnounceDeadHomeKey(field, e);
    }

    #endregion

    #region AdjustRit / AdjustXit / AdjustRITXIT

    public void AdjustRit(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        if (Rig == null) { AnnounceDeadHomeKey(field, e); return; }
        AdjustRITXIT(Rig.RIT, true, field, e);
    }

    public void AdjustXit(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        if (Rig == null) { AnnounceDeadHomeKey(field, e); return; }
        AdjustRITXIT(Rig.XIT, false, field, e);
    }

    /// <summary>
    /// Shared RIT/XIT handler — toggle, adjust by position, digit entry.
    /// </summary>
    private void AdjustRITXIT(FlexBase.RITData data, bool isRIT,
        FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (Rig == null) return;
        var key = RawKey(e);
        char ch = KeyToChar(e);

        string fieldKey = isRIT ? "RIT" : "XIT";
        int fieldStart = _window.FreqOut.GetFieldPosition(fieldKey);
        int posInField = _window.FreqOut.SelectionStart - fieldStart;
        int fieldLen = _window.FreqOut.GetFieldLength(fieldKey);
        if (posInField < 0) posInField = 0;
        if (posInField >= fieldLen) posInField = fieldLen - 1;

        // If scale-adjust mode is active for the OTHER RIT/XIT field, exit it
        // before handling this one — the user has navigated between RIT and
        // XIT, which counts as leaving the field.
        var thisField = isRIT ? RitXitScaleField.RIT : RitXitScaleField.XIT;
        if (_ritXitScaleField != RitXitScaleField.None && _ritXitScaleField != thisField)
            CancelRitXitScaleAdjust();

        // Escape always exits scale-adjust mode (still in same field).
        if (key == Key.Escape && _ritXitScaleField == thisField)
        {
            CancelRitXitScaleAdjust();
            e.Handled = true;
            return;
        }

        // Digit 1/2/3/4 enters or switches scale-adjust mode at 1/10/100/1000 Hz.
        // Digit 0 exits. The mode pre-empts the legacy digit-entry-at-position
        // behaviour for 1-4 only — 5-9 still type at the cursor.
        if (ch >= '1' && ch <= '4')
        {
            int newScale = ch == '1' ? 1 : ch == '2' ? 10 : ch == '3' ? 100 : 1000;
            EnterOrSwitchRitXitScaleAdjust(thisField, newScale);
            e.Handled = true;
            return;
        }
        if (ch == '0' && _ritXitScaleField == thisField)
        {
            CancelRitXitScaleAdjust();
            e.Handled = true;
            return;
        }

        // While in scale-adjust mode, Up/Down apply the chosen scale (instead
        // of the position-based step). Other keys fall through to the legacy
        // handlers — including the R/X universal toggles, which auto-exit
        // scale-adjust as a side effect when they switch RIT/XIT off.
        bool inScaleAdjust = _ritXitScaleField == thisField;
        int step;
        if (inScaleAdjust)
        {
            step = _ritXitScale;
        }
        else
        {
            // Step by position (field is 5 chars: sign + 4 digits like +0150)
            step = 1;
            for (int i = 0; i < (fieldLen - 1 - posInField); i++)
                step *= 10;
        }

        switch (key)
        {
            case Key.Space:
                // Toggle active
                var toggled = new FlexBase.RITData(data);
                toggled.Active = !toggled.Active;
                if (isRIT) Rig.RIT = toggled;
                else Rig.XIT = toggled;
                // fieldKey is the FreqOut field name, not speech — it is also
                // used for GetFieldPosition/GetFieldLength above, so it stays
                // a plain literal and the announcement branches instead.
                ToggleFeedback.Announce(isRIT ? "RIT" : "XIT", toggled.Active,
                    sentence: isRIT
                        ? (toggled.Active ? Lexicon.Get("settings.rit.on") : Lexicon.Get("settings.rit.off"))
                        : (toggled.Active ? Lexicon.Get("settings.xit.on") : Lexicon.Get("settings.xit.off")),
                    speak: said => Radios.ScreenReaderOutput.Speak(said, VerbosityLevel.Terse));
                if (!toggled.Active && inScaleAdjust) CancelRitXitScaleAdjust();
                e.Handled = true;
                break;

            case Key.Up:
                AdjustRITXITValue(data, isRIT, step);
                if (inScaleAdjust) _ritXitSticky?.ResetInactivityTimer();
                e.Handled = true;
                break;

            case Key.Down:
                AdjustRITXITValue(data, isRIT, -step);
                if (inScaleAdjust) _ritXitSticky?.ResetInactivityTimer();
                e.Handled = true;
                break;

            default:
                if (ch == 'U')
                {
                    AdjustRITXITValue(data, isRIT, step);
                    e.Handled = true;
                }
                else if (ch == 'D')
                {
                    AdjustRITXITValue(data, isRIT, -step);
                    e.Handled = true;
                }
                else if (ch >= '5' && ch <= '9')
                {
                    // Digit entry at position. 0-4 are handled above (0/Escape
                    // exits scale-adjust, 1-4 enters or switches scale).
                    EnterRITXITDigit(data, isRIT, ch, posInField, fieldLen);
                    e.Handled = true;
                }
                else if (ch == '+')
                {
                    var pos = new FlexBase.RITData(data);
                    int oldValue = pos.Value;
                    pos.Value = Math.Abs(pos.Value);
                    if (isRIT) Rig.RIT = pos;
                    else Rig.XIT = pos;
                    string label = isRIT
                        ? Lexicon.Get("settings.ritxit.label_rit")
                        : Lexicon.Get("settings.ritxit.label_xit");
                    string sign = pos.Value >= 0 ? "+" : "";
                    Radios.ScreenReaderOutput.Speak(
                        Lexicon.Get("settings.ritxit.made_positive",
                            ("label", label), ("sign", sign), ("value", pos.Value)),
                        VerbosityLevel.Terse);
                    if (oldValue != pos.Value)
                    {
                        string oldSign = oldValue >= 0 ? "+" : "";
                        Radios.ScreenReaderOutput.Speak(
                            Lexicon.Get("settings.ritxit.was_value", ("sign", oldSign), ("value", oldValue)),
                            VerbosityLevel.Chatty);
                    }
                    e.Handled = true;
                }
                else if (ch == '-')
                {
                    var neg = new FlexBase.RITData(data);
                    int oldValue = neg.Value;
                    neg.Value = -Math.Abs(neg.Value);
                    if (isRIT) Rig.RIT = neg;
                    else Rig.XIT = neg;
                    string label = isRIT
                        ? Lexicon.Get("settings.ritxit.label_rit")
                        : Lexicon.Get("settings.ritxit.label_xit");
                    Radios.ScreenReaderOutput.Speak(
                        Lexicon.Get("settings.ritxit.made_negative", ("label", label), ("value", neg.Value)),
                        VerbosityLevel.Terse);
                    if (oldValue != neg.Value)
                    {
                        string oldSign = oldValue >= 0 ? "+" : "";
                        Radios.ScreenReaderOutput.Speak(
                            Lexicon.Get("settings.ritxit.was_value", ("sign", oldSign), ("value", oldValue)),
                            VerbosityLevel.Chatty);
                    }
                    e.Handled = true;
                }
                else if (ch == '=' && isRIT)
                {
                    // Copy RIT to XIT (domain-specific; preserved over universal '=' transceive
                    // because field-specific handler runs first and sets e.Handled = true)
                    var copy = new FlexBase.RITData(Rig.RIT);
                    Rig.XIT = copy;
                    Radios.ScreenReaderOutput.Speak(
                        Lexicon.Get("settings.ritxit.copied_rit_to_xit"), VerbosityLevel.Terse);
                    e.Handled = true;
                }
                break;
        }

        // Universal Home keys fall-through. The RIT '=' (RIT→XIT copy) above
        // already set e.Handled, so universal '=' (transceive) won't fire here.
        // R/X from RIT/XIT are mostly redundant with the field's own Space-toggle
        // but safe — they always toggle Rig.RIT / Rig.XIT regardless of which
        // field has focus, which is the universal-keys promise.
        if (!e.Handled) TryHandleUniversalHomeKey(e);
        if (!e.Handled) AnnounceDeadHomeKey(field, e);
    }

    private void AdjustRITXITValue(FlexBase.RITData data, bool isRIT, int delta)
    {
        if (Rig == null) return;
        var updated = new FlexBase.RITData(data);
        updated.Value += delta;
        updated.Active = true;
        if (isRIT) Rig.RIT = updated;
        else Rig.XIT = updated;
        string label = isRIT
            ? Lexicon.Get("settings.ritxit.label_rit")
            : Lexicon.Get("settings.ritxit.label_xit");
        string sign = updated.Value >= 0 ? "+" : "";
        Radios.ScreenReaderOutput.Speak(
            Lexicon.Get("settings.ritxit.value",
                ("label", label), ("sign", sign), ("value", updated.Value)),
            VerbosityLevel.Terse);
    }

    private void EnterRITXITDigit(FlexBase.RITData data, bool isRIT, char digit, int posInField, int fieldLen)
    {
        if (Rig == null) return;
        // Value displayed as sign + 4 digits (e.g. +0150)
        string absText = Math.Abs(data.Value).ToString("d4");
        if (posInField > 0 && posInField <= absText.Length)
        {
            char[] chars = absText.ToCharArray();
            chars[posInField - 1] = digit; // skip sign position
            if (int.TryParse(new string(chars), out int newVal))
            {
                var updated = new FlexBase.RITData(data);
                updated.Value = data.Value < 0 ? -newVal : newVal;
                updated.Active = true;
                if (isRIT) Rig.RIT = updated;
                else Rig.XIT = updated;
            }
        }
    }

    #endregion

    #region AdjustVox

    /// <summary>
    /// VOX field handler — toggle VOX on/off. V toggles too (#361): it is the
    /// field's own mnemonic, claimed here BEFORE the universal fall-through
    /// can spend it on slice cycling.
    /// Uses FlexBase.Vox property (handles both SimpleVOX and CW break-in).
    /// </summary>
    public void AdjustVox(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        if (Rig == null) { AnnounceDeadHomeKey(field, e); return; }
        var key = RawKey(e);
        char ch = KeyToChar(e);

        // V claims the field's own concept ahead of universal V (cycle slice),
        // the same shape AdjustMute uses for plain M. Noel, from the chair:
        // "I hit the letter v and it moved between slices, that's on the vox
        // field cause I figured ... vox." Four of the five universal letters
        // already agree with their own field (M/R/X/Q); this makes V the
        // fifth. V still cycles slices from every other Home field. The
        // modifier check keeps Shift+V and chorded V out — same reasoning as
        // AdjustMute's M.
        if (key == Key.Space || key == Key.Up || key == Key.Down
            || (ch == 'V' && Keyboard.Modifiers == ModifierKeys.None))
        {
            var newState = Rig.ToggleOffOn(Rig.Vox);
            // No callsign, no VOX (#335, J8), and in CW no break-in (J4):
            // asked before the write, so the field does not then announce
            // "VOX on", and before the tone refusal, because the callsign
            // refusal comes first at every door. Turning VOX off is never asked.
            if (newState == FlexBase.OffOnValues.on && ZeroPowerDoors.RefuseVoxOn(Rig, "the VOX field"))
            {
                e.Handled = true;
                return;
            }
            if (newState == FlexBase.OffOnValues.on && (Rig.TxToneEngaged || Rig.TxReferenceArmed))
            {
                Radios.ScreenReaderOutput.Speak(Rig.TxReferenceArmed
                    ? "VOX disabled when reference is enabled."
                    : "VOX disabled when tone is enabled.", VerbosityLevel.Critical, interrupt: true);
                e.Handled = true;
                return;
            }
            Rig.Vox = newState;
            ToggleFeedback.Announce("VOX", newState == FlexBase.OffOnValues.on);
            e.Handled = true;
        }

        // Universal Home keys fall-through (M/R/X/Q/=, Shift+M, Shift+,).
        // Plain V never reaches it here — the field's own toggle claims it
        // above (#361).
        if (!e.Handled) TryHandleUniversalHomeKey(e);
        if (!e.Handled) AnnounceDeadHomeKey(field, e);
    }

    #endregion

    #region AdjustTxSlice — QB Track I

    /// <summary>
    /// Transmit-slice field handler. Space or T sets transmit to the active
    /// slice (T is the transmit letter the Slice and Slice Operations fields
    /// already teach — #361 makes it work on the field that owns the concept),
    /// Up/Down moves the transmit designation between our slices, A-H sets it
    /// by letter (matched against Slice.Letter via VFOToLetter — the radio's
    /// truth, never positional arithmetic), Delete/Backspace clears it
    /// entirely (no slice keys the radio — doubles as a soft TX lockout).
    /// </summary>
    public void AdjustTxSlice(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        if (Rig == null) { AnnounceDeadHomeKey(field, e); return; }
        var key = RawKey(e);
        char ch = KeyToChar(e);
        bool unmodified = Keyboard.Modifiers == ModifierKeys.None;

        if (!Rig.CanTransmit)
        {
            // Every bound key speaks in every state — a receive-only session
            // hears why nothing changed instead of silence.
            if (key == Key.Space || key == Key.Up || key == Key.Down
                || key == Key.Delete || key == Key.Back
                || (ch >= 'A' && ch <= 'H' && unmodified)
                || (ch == 'T' && unmodified))
            {
                Radios.ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.txslice.transmit_unavailable"), VerbosityLevel.Terse, true);
                e.Handled = true;
                return;
            }
        }
        else if (key == Key.Space || (ch == 'T' && unmodified))
        {
            // Set transmit to the active (RX) slice — same semantics as the
            // T key on the Slice field.
            int vfo = Rig.RXVFO;
            if (Rig.ValidVFO(vfo))
            {
                // #1444 repair round eight: a designation an Audio Check holding the transmitter refused says nothing more; the rig has said why.
                if (!Rig.OperatorWriteRefusedByCheck(() => Rig.TXVFO = vfo))
                    Radios.ScreenReaderOutput.Speak(
                        Lexicon.Get("settings.slice.transmit", ("letter", Rig.VFOToLetter(vfo))),
                        VerbosityLevel.Terse, true);
            }
            e.Handled = true;
            return;
        }
        else if (key == Key.Up || key == Key.Down)
        {
            MoveTxSlice(key == Key.Up ? 1 : -1);
            e.Handled = true;
            return;
        }
        else if (key == Key.Delete || key == Key.Back)
        {
            if (Rig.HasTransmitSlice)
            {
                // #1444 repair round eight: a designation an Audio Check holding the transmitter refused says nothing more; the rig has said why.
                if (!Rig.OperatorWriteRefusedByCheck(Rig.ClearTransmitSlice))
                    Radios.ScreenReaderOutput.Speak(
                        Lexicon.Get("settings.txslice.cleared"),
                        VerbosityLevel.Terse, true);
            }
            else
            {
                Radios.ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.txslice.none_set"), VerbosityLevel.Terse, true);
            }
            e.Handled = true;
            return;
        }
        else if (ch >= 'A' && ch <= 'H' && unmodified)
        {
            // Set by letter — match the radio-reported slice letter.
            int target = -1;
            for (int vfo = 0; vfo < Rig.MyNumSlices; vfo++)
            {
                if (string.Equals(Rig.VFOToLetter(vfo), ch.ToString(),
                        StringComparison.OrdinalIgnoreCase))
                {
                    target = vfo;
                    break;
                }
            }
            if (target >= 0)
            {
                // #1444 repair round eight: a designation an Audio Check holding the transmitter refused says nothing more; the rig has said why.
                if (!Rig.OperatorWriteRefusedByCheck(() => Rig.TXVFO = target))
                    Radios.ScreenReaderOutput.Speak(
                        Lexicon.Get("settings.slice.transmit", ("letter", ch)), VerbosityLevel.Terse, true);
            }
            else
            {
                Radios.ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.slice.no_slice_letter", ("letter", ch)),
                    VerbosityLevel.Terse, true);
            }
            e.Handled = true;
            return;
        }

        // Universal Home keys fall-through (M/V/R/X/Q/=, Shift+M, Shift+,)
        if (!e.Handled) TryHandleUniversalHomeKey(e);
        if (!e.Handled) AnnounceDeadHomeKey(field, e);
    }

    /// <summary>
    /// Move the transmit designation to the next/previous of our slices,
    /// wrapping. Starts from the current TX slice, or from the active slice
    /// when no transmit slice is set.
    /// </summary>
    private void MoveTxSlice(int direction)
    {
        if (Rig == null) return;
        int total = Rig.MyNumSlices;
        if (total <= 0) return;

        if (total == 1 && Rig.HasTransmitSlice)
        {
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.txslice.only_slice", ("letter", Rig.VFOToLetter(Rig.TXVFO))),
                VerbosityLevel.Terse, true);
            return;
        }

        int start = Rig.HasTransmitSlice ? Rig.TXVFO : Rig.RXVFO;
        if (start < 0) start = 0;
        int next = start;
        for (int attempts = 0; attempts < total; attempts++)
        {
            next = (next + direction + total) % total;
            if (Rig.ValidVFO(next)) break;
        }
        if (!Rig.ValidVFO(next)) return;

        // #1444 repair round eight: a designation an Audio Check holding the transmitter refused says nothing more; the rig has said why.
        if (Rig.OperatorWriteRefusedByCheck(() => Rig.TXVFO = next)) return;
        Radios.ScreenReaderOutput.Speak(
            Lexicon.Get("settings.slice.transmit", ("letter", Rig.VFOToLetter(next))),
            VerbosityLevel.Terse, true);
    }

    #endregion

    #region AdjustSquelch / AdjustSquelchLevel (Sprint 28 Phase 3.9)

    /// <summary>
    /// Squelch field handler — Space or Q toggles squelch on/off. Pattern
    /// matches AdjustVox (toggle field, single-key space-or-Q toggle). Q
    /// works here and also from AdjustFreq for quick-toggle from the Home
    /// frequency context, mirroring how M, V, R, X work universally.
    /// </summary>
    public void AdjustSquelch(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        if (Rig == null) { AnnounceDeadHomeKey(field, e); return; }
        var key = RawKey(e);
        char ch = KeyToChar(e);

        if (key == Key.Space || key == Key.Up || key == Key.Down || ch == 'Q')
        {
            ToggleSquelch();
            e.Handled = true;
        }

        // Universal Home keys fall-through — QB Track H (2026-08-07).
        if (!e.Handled) TryHandleUniversalHomeKey(e);
        if (!e.Handled) AnnounceDeadHomeKey(field, e);
    }

    /// <summary>
    /// Squelch Level field handler — Up/Down adjusts the level by the rig's
    /// configured increment. Q toggles squelch on/off (so you can flip it
    /// without moving to the adjacent Squelch field). Level changes are
    /// pre-loaded when squelch is off — they take effect when squelch is
    /// turned on.
    /// </summary>
    public void AdjustSquelchLevel(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        if (Rig == null) { AnnounceDeadHomeKey(field, e); return; }
        var key = RawKey(e);
        char ch = KeyToChar(e);

        if (key == Key.Up)
        {
            AdjustSquelchLevelBy(FlexBase.SquelchLevelIncrement);
            e.Handled = true;
        }
        else if (key == Key.Down)
        {
            AdjustSquelchLevelBy(-FlexBase.SquelchLevelIncrement);
            e.Handled = true;
        }
        else if (ch == 'Q')
        {
            ToggleSquelch();
            e.Handled = true;
        }

        // Universal Home keys fall-through — QB Track H (2026-08-07).
        if (!e.Handled) TryHandleUniversalHomeKey(e);
        if (!e.Handled) AnnounceDeadHomeKey(field, e);
    }

    /// <summary>
    /// Shared squelch toggle — used by AdjustSquelch, AdjustSquelchLevel, and
    /// by AdjustFreq's Q-universal shortcut. Centralizes the announcement
    /// wording + earcon.
    /// </summary>
    private void ToggleSquelch()
    {
        if (Rig == null) return;
        var newState = Rig.ToggleOffOn(Rig.Squelch);
        Rig.Squelch = newState;
        ToggleFeedback.Announce("Squelch", newState == FlexBase.OffOnValues.on);
    }

    /// <summary>
    /// Universal Home keys — M/V/R/X/Q/= and Shift+M / Shift+, work from ANY
    /// Home field, regardless of which field has focus. Returns true if the
    /// key matched a universal pattern and was handled. Caller convention:
    /// invoke as a fall-through at the END of a field-specific handler with
    /// `if (!e.Handled) TryHandleUniversalHomeKey(e);` so field-specific
    /// behaviour wins for keys it claims (e.g. RIT field's '=' for RIT→XIT
    /// copy is preserved because the field handler runs first).
    ///
    /// Originally these keys were inline-implemented in AdjustFreq and
    /// AdjustFreqModern (Sprint 28 Phase 3.9 / Phase 5 / 2026-04-24 fix).
    /// This helper extracts the same patterns for the universal-keys field
    /// audit (Split, VOX, Offset, Mute, Volume, RIT, XIT) so the doc claim
    /// "M/V/R/X/Q/= work from any Home field" matches reality.
    /// </summary>
    /// <param name="numberEntryActive">
    /// The Frequency field's own number-entry state, <c>_inQuickType</c>,
    /// passed only by the two Frequency handlers: true from the first digit
    /// typed until Enter commits the entry or Escape cancels it. While it
    /// holds, period and comma belong to number entry. Every other field
    /// passes nothing, because on them a period has never been a number.
    /// </param>
    private bool TryHandleUniversalHomeKey(KeyEventArgs e, bool numberEntryActive = false)
    {
        if (e.Handled) return false;
        if (Rig == null) return false;
        var key = RawKey(e);
        char ch = KeyToChar(e);

        // The two Shift chords, tested by KEY: `ch` is never a letter while
        // Shift is held (KeyToChar, #546), so a shifted binding names the key
        // it is on, the way the Shift+Comma line below always has.
        if (key == Key.M && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            ToggleMuteAllSlices();
            e.Handled = true;
            return true;
        }
        if (key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            ReleaseAllExtraSlicesAndAnnounce();
            e.Handled = true;
            return true;
        }
        // Shift+S speaks both step sizes from any Home field, where it
        // applies: in Modern tuning, which has coarse and fine steps (Noel,
        // 2026-10-25 20:51: "I'd allow it to work anywhere if it applies").
        // In Classic it is not claimed, so the caller's dead-key answer says
        // "Shift S does nothing on" the field, as he ruled. Once only the
        // Modern Frequency field had it; the menu's "Speak Current Step"
        // promised it everywhere.
        if (key == Key.S && Keyboard.Modifiers == ModifierKeys.Shift && _window.FreqOut.IsModernMode)
        {
            SpeakCurrentStepFromMenu();
            e.Handled = true;
            return true;
        }

        // Single-key universals require no modifier so Ctrl+M, Alt+R, etc.
        // (used by other commands) don't accidentally trigger here.
        if (Keyboard.Modifiers != ModifierKeys.None) return false;

        if (ch == 'M')
        {
            ToggleSliceMuteAndAnnounce(interrupt: true);
            e.Handled = true;
            return true;
        }
        if (ch == 'V')
        {
            CycleVFO(1, wrap: true);
            e.Handled = true;
            return true;
        }
        if (ch == 'R')
        {
            var rit = new FlexBase.RITData(Rig.RIT);
            rit.Active = !rit.Active;
            Rig.RIT = rit;
            ToggleFeedback.Announce("RIT", rit.Active, sentence: rit.Active
                ? Lexicon.Get("settings.rit.on") : Lexicon.Get("settings.rit.off"));
            // Retoggling R while in RIT scale-adjust mode auto-exits the
            // mode regardless of which way the toggle went, so a user with
            // muscle memory can press R-R to bail.
            if (_ritXitScaleField == RitXitScaleField.RIT) CancelRitXitScaleAdjust();
            e.Handled = true;
            return true;
        }
        if (ch == 'X')
        {
            var xit = new FlexBase.RITData(Rig.XIT);
            xit.Active = !xit.Active;
            Rig.XIT = xit;
            ToggleFeedback.Announce("XIT", xit.Active, sentence: xit.Active
                ? Lexicon.Get("settings.xit.on") : Lexicon.Get("settings.xit.off"));
            if (_ritXitScaleField == RitXitScaleField.XIT) CancelRitXitScaleAdjust();
            e.Handled = true;
            return true;
        }
        if (ch == 'Q')
        {
            ToggleSquelch();
            e.Handled = true;
            return true;
        }
        if (ch == '=')
        {
            ToggleTransceive();
            e.Handled = true;
            return true;
        }

        // Period creates a slice and comma releases the current one, from
        // EVERY field on the slice row, Frequency included, decided by
        // context (Noel, 2026-10-25 19:31). Once a digit has been typed on
        // the Frequency field, number entry owns both keys and period is the
        // decimal point; quick-type takes that period before this runs. A
        // period with no digit before it is never a decimal: "you should
        // always type a zero first."
        if (ch == '.' && !numberEntryActive)
        {
            CreateSliceAndAnnounce();
            e.Handled = true;
            return true;
        }
        if (ch == ',' && !numberEntryActive)
        {
            ReleaseActiveSliceAndAnnounce();
            e.Handled = true;
            return true;
        }

        return false;
    }

    /// <summary>
    /// The keys every field on the slice row answers the same way, asked
    /// FIRST, before the field's own map (#703, #877).
    /// </summary>
    /// <remarks>
    /// <para><b>Control with Up or Down tunes by the coarse step, Shift with
    /// Up or Down by the fine step, on every field</b> (Noel, 2026-11-08
    /// 16:24-16:27: "ctrl up and down does coarse, shift up and down does
    /// fine", everywhere including Frequency). They run the same code as the
    /// four tuning commands, <see cref="TuneByStep"/>, so the Hotkey Editor's
    /// binding and this key cannot disagree. Asked first because most field
    /// maps test only the KEY on the arrows, so a modifier used to fall into
    /// the bare arrow's meaning: Shift+Up changed the slice on Slice (#877),
    /// toggled VOX on VOX and moved transmit on Transmit slice.</para>
    /// <para><b>The class, not two modifiers.</b> Any other modifier set on
    /// an arrow (Control and Shift together, Alt with either, Alt alone when
    /// the band keys are unbound) is not the bare arrow either: it says it
    /// does nothing on this field, the promise the letters already keep
    /// (<see cref="AnnounceDeadHomeKey"/>). A chord the registry binds is
    /// left alone; the registry runs before this and normally takes it
    /// first. Control and Shift together are bound by default since #1377
    /// (the active slice's volume), so this answer is theirs only when the
    /// operator has moved that command to another key.</para>
    /// <para>The bare arrows are NOT claimed here: they stay each field's own
    /// (Classic Frequency's digit tuning included).</para>
    /// </remarks>
    private bool TryHandleSliceRowKey(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (e.Handled) return false;
        var key = RawKey(e);

        if ((key == Key.Up || key == Key.Down) && Keyboard.Modifiers == ModifierKeys.Control)
        {
            TuneByStepFromField(coarse: true, key == Key.Up ? 1 : -1);
            e.Handled = true;
            return true;
        }
        if ((key == Key.Up || key == Key.Down) && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            TuneByStepFromField(coarse: false, key == Key.Up ? 1 : -1);
            e.Handled = true;
            return true;
        }
        // Page Up and Page Down on the OTHER fields of the slice row say where
        // pan went, and pan nothing (#517; Noel, 2026-09-21: "pagedown
        // speaking pan in audio is fine, that's what we had planned for
        // anyway"). FrequencyDisplay's Page Down jump to Frequency is gone, so
        // without this Page Down would fall silent there. On the Slice and
        // Slice operations fields they pan again (Noel, 2026-11-09 20:51), so
        // those two are let through to their own handlers.
        if ((key == Key.PageUp || key == Key.PageDown) && !PageKeysPan(field.Key))
        {
            SayWherePanWent();
            e.Handled = true;
            return true;
        }
        if (IsUnboundArrowChord(key, Keyboard.Modifiers) && !IsRegistryBound(e))
        {
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.home.key_unbound",
                    ("key", SpokenArrowChord(Keyboard.Modifiers, key)), ("field", field.Label ?? field.Key)),
                VerbosityLevel.Terse, true);
            e.Handled = true;
            return true;
        }
        return false;
    }

    /// <summary>
    /// The two slice-row fields whose Page Up and Page Down pan (#517, ruled by
    /// Noel 2026-11-09 20:51): Slice and Slice operations. Pure.
    /// </summary>
    internal static bool PageKeysPan(string? fieldKey) => fieldKey == "Slice" || fieldKey == "SliceOps";

    /// <summary>
    /// The relocation answer for the keys that panned on the slice row (#517).
    /// Says where pan is now; pans nothing. Needs no radio: it describes the
    /// key map, not the radio.
    /// </summary>
    private static void SayWherePanWent() =>
        Radios.ScreenReaderOutput.Speak(
            Lexicon.Get("settings.pan.moved_to_audio_layer"),   // DRAFT wording, awaiting Noel
            VerbosityLevel.Terse, true);

    /// <summary>The slice row's tuning chord, with the no-radio answer every Home key gives.</summary>
    private void TuneByStepFromField(bool coarse, int direction)
    {
        if (Rig == null)
        {
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("connect.command_needs_radio"),
                VerbosityLevel.Critical, true);
            return;
        }
        TuneByStep(coarse, direction);
    }

    /// <summary>
    /// An arrow held with a modifier set the slice row gives no meaning to:
    /// anything but none, Control alone or Shift alone, and never the
    /// Windows key (the shell's). Pure, so a test can hold the whole class
    /// (#877).
    /// </summary>
    internal static bool IsUnboundArrowChord(Key key, ModifierKeys mods)
    {
        if (key != Key.Up && key != Key.Down) return false;
        if ((mods & ModifierKeys.Windows) != 0) return false;
        return mods != ModifierKeys.None
            && mods != ModifierKeys.Control
            && mods != ModifierKeys.Shift;
    }

    /// <summary>
    /// An arrow chord as it is spoken, in the words <see cref="SpokenChord"/>
    /// uses: "Control Shift Up arrow", "Control Alt Down arrow". DRAFT
    /// wording, filled into the existing does-nothing sentence.
    /// </summary>
    internal static string SpokenArrowChord(ModifierKeys mods, Key key)
    {
        string name = key == Key.Up ? "Up arrow" : "Down arrow";
        if ((mods & ModifierKeys.Shift) != 0) name = "Shift " + name;
        if ((mods & ModifierKeys.Alt) != 0) name = "Alt " + name;
        if ((mods & ModifierKeys.Control) != 0) name = "Control " + name;
        return name;
    }

    /// <summary>
    /// The last stop for a Home key nothing claimed — a key that does nothing
    /// must SAY so, because from the chair it is indistinguishable from a key
    /// that is broken (#338, and the project's founding accessibility rule).
    ///
    /// <para><b>Two causes, one vocabulary.</b> With no rig, every field
    /// handler used to open with a silent <c>return</c>, so a disconnected
    /// Home surface was a wall of dead keys; any action key now answers with
    /// the missing connection — the honest subject — in the same words the
    /// registry commands already use. With a rig, a letter with no entry in
    /// this field's map names itself and points at the instrument that
    /// already exists: Shift slash speaks the field's keys from KeyInventory,
    /// so the recovery can never drift from the real map.</para>
    ///
    /// <para><b>What it deliberately does NOT claim.</b> Anything carrying
    /// Alt (the menu bar and the mode chords) or the Windows key, navigation
    /// keys (Left/Right/Home/End belong to FrequencyDisplay's cursor
    /// movement; Page Up and Page Down are answered earlier, by
    /// TryHandleSliceRowKey, with where pan went, #517), Escape, Tab, Enter,
    /// function keys — and any chord
    /// the KeyCommands registry has bound in the current scope. A user keymap
    /// can bind a Shift or Ctrl letter, so the registry is asked, not
    /// assumed.</para>
    ///
    /// <para><b>Ctrl letters ARE claimed when connected, since 2026-09-05
    /// (#546), and the reason is the order things run in.</b> The registry
    /// dispatches from the window's PreviewKeyDown, which tunnels and so runs
    /// BEFORE this handler — the #338 bench capture shows a Home key arriving
    /// as <c>DoCommand:key not found:R</c> — so a Ctrl letter that reaches
    /// here is one the registry has already declined. (This paragraph used
    /// to say bound chords "must keep bubbling up to window-level dispatch";
    /// dispatch is upstream, not downstream, and the exclusion rested on
    /// that.) Left unclaimed, the chord falls to the read-only TextBox under
    /// the fields, where Ctrl+A is Select All: the caret lands at position
    /// zero and the field tracking reads that as a jump to the first field.
    /// Naming it back — "Control A does nothing on the Slice field" — is the
    /// same promise the plain letter already keeps, on the tier the fix
    /// newly exposed.</para>
    ///
    /// <para>Connected, the claim is LETTERS only (bare, Shift or Ctrl): that
    /// is the class Noel hit — "s and shift s in the vfo do nothing ... this
    /// shows the keys aren't actually working" — and widening it to every
    /// unclaimed key would swallow keys that legitimately belong to other
    /// layers. Disconnected, the claim widens to the whole action-key set
    /// the fields would otherwise use (letters, digits, Space, Up/Down, and
    /// the field punctuation), because with no rig none of them can mean
    /// anything and all of them were silent — but only bare and Shift
    /// presses, because a Ctrl chord with no radio is the registry's to
    /// explain, and it already does.</para>
    /// </summary>
    private void AnnounceDeadHomeKey(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (e.Handled) return;
        var key = RawKey(e);
        var mods = Keyboard.Modifiers;

        switch (DeadHomeKeyAnswerFor(key, mods, haveRig: Rig != null, registryBound: () => IsRegistryBound(e)))
        {
            case DeadHomeKeyAnswer.NeedsRadio:
                // Same sentence, same key, as every registry command that needs a
                // radio and has none — one vocabulary for one situation.
                Radios.ScreenReaderOutput.Speak(
                    Lexicon.Get("connect.command_needs_radio"),
                    VerbosityLevel.Critical, true);
                e.Handled = true;
                return;
            case DeadHomeKeyAnswer.Unbound:
                Radios.ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.home.key_unbound",
                        ("key", SpokenChord(mods, LetterOf(key))), ("field", field.Label ?? field.Key)),
                    VerbosityLevel.Terse, true);
                e.Handled = true;
                return;
        }
    }

    /// <summary>What <see cref="AnnounceDeadHomeKey"/> says, if anything.</summary>
    internal enum DeadHomeKeyAnswer
    {
        /// <summary>Nothing: the key is somebody else's, or not a field key.</summary>
        None,
        /// <summary>"No radio connected" (connect.command_needs_radio).</summary>
        NeedsRadio,
        /// <summary>"{key} does nothing on the {field} field..." (settings.home.key_unbound).</summary>
        Unbound,
    }

    /// <summary>
    /// The decision behind <see cref="AnnounceDeadHomeKey"/>, pure, so a test
    /// can hold every case without a window or a key event (#338).
    /// </summary>
    /// <param name="registryBound">Asked only when the answer turns on it:
    /// a chord the registry binds is the window dispatcher's, never declared
    /// dead here.</param>
    internal static DeadHomeKeyAnswer DeadHomeKeyAnswerFor(Key key, ModifierKeys mods, bool haveRig,
        Func<bool> registryBound)
    {
        // Alt chords are the menu bar's and the mode keys'; the Windows key
        // is the shell's. Neither can be a field key, and claiming either
        // would take it from its owner.
        if ((mods & (ModifierKeys.Alt | ModifierKeys.Windows)) != 0) return DeadHomeKeyAnswer.None;

        if (!haveRig)
        {
            if ((mods & ModifierKeys.Control) != 0) return DeadHomeKeyAnswer.None;
            if (!IsFieldActionKey(key)) return DeadHomeKeyAnswer.None;
            return registryBound() ? DeadHomeKeyAnswer.None : DeadHomeKeyAnswer.NeedsRadio;
        }

        // Classified from the KEY, not from KeyToChar: a shifted or
        // controlled letter is still a letter for the purpose of naming it
        // back, even though it is no longer a character the field maps use.
        if (LetterOf(key) == '\0') return DeadHomeKeyAnswer.None;
        return registryBound() ? DeadHomeKeyAnswer.None : DeadHomeKeyAnswer.Unbound;
    }

    /// <summary>
    /// True when the pressed chord is bound in the KeyCommands registry for
    /// the current scope — in which case the Home surface must let it bubble
    /// to window-level dispatch rather than declare it dead.
    /// </summary>
    private bool IsRegistryBound(KeyEventArgs e)
    {
        var commands = _window.KeyCommandsRef;
        if (commands == null) return false;
        return commands.Lookup(WpfKeyConverter.ToWinFormsKeys(e)) != null;
    }

    /// <summary>
    /// Shared Shift+M handler — toggle mute across every slice this client
    /// owns. If any of my slices is currently unmuted, the action is
    /// mute-all; if all my slices are already muted, the action is
    /// unmute-all. Plays the tri-tone multi-slice earcon so the user can
    /// distinguish a fleet-wide action from a single-slice toggle.
    /// </summary>
    private void ToggleMuteAllSlices()
    {
        if (Rig == null) return;
        bool target = !Rig.AllMySlicesMuted;
        Rig.SetAllMySlicesMute(target);
        ToggleFeedback.Announce("All slices mute", target,
            sentence: target ? Lexicon.Get("settings.slice.all_muted") : Lexicon.Get("settings.slice.all_unmuted"),
            speak: said => Radios.ScreenReaderOutput.Speak(said, VerbosityLevel.Terse, interrupt: true),
            tone: EarconPlayer.ToggleAllTone);
    }

    /// <summary>
    /// Shared Shift+Comma handler — release every slice except the one the
    /// user is ON, so the operator ends up cleanly on their active slice
    /// (which keeps its letter; it does NOT become slice A). The radio
    /// requires at least one slice, so "release all" strictly means "release
    /// all the extras." Speaks a no-op announcement when only one slice is
    /// active. Reuses the multi-slice tri-tone earcon per user request.
    /// </summary>
    /// <summary>
    /// Create a slice and say so, or say the radio has no more. The body the
    /// Slice field's period ran before it became a universal Home key.
    /// </summary>
    private void CreateSliceAndAnnounce()
    {
        if (Rig == null) return;
        int countBefore = Rig.MyNumSlices;
        if (Rig.NewSlice())
        {
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.slice.created", ("count", countBefore + 1)),
                VerbosityLevel.Terse, true);
        }
        else
        {
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.slice.max_reached"), VerbosityLevel.Critical, true);
        }
    }

    /// <summary>
    /// Release the receive slice, moving receive (and transmit, if it was
    /// there) to another slice first, and say so; refuses the last slice. The
    /// body the Slice field's comma ran before it became a universal Home key.
    /// </summary>
    private void ReleaseActiveSliceAndAnnounce()
    {
        if (Rig == null) return;
        int vfo = Rig.RXVFO;
        if (Rig.MyNumSlices <= 1)
        {
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.slice.cannot_release_last"), VerbosityLevel.Critical, true);
            return;
        }

        int toRemove = vfo;
        int countBefore = Rig.MyNumSlices;
        string removedLetter = Rig.VFOToLetter(toRemove);
        // Find another slice to switch to
        int switchTo = -1;
        for (int i = 0; i < countBefore; i++)
        {
            if (i != toRemove)
            {
                switchTo = i;
                break;
            }
        }
        if (switchTo < 0) return;

        // Move TX away from the slice being removed if needed
        if (Rig.CanTransmit && toRemove == Rig.TXVFO)
            Rig.TXVFO = switchTo;
        Rig.RXVFO = switchTo;
        if (Rig.RemoveSlice(toRemove))
        {
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.slice.released",
                    ("letter", removedLetter), ("count", countBefore - 1)),
                VerbosityLevel.Terse, true);
        }
        else
        {
            Rig.RXVFO = toRemove; // revert
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.slice.cannot_release"), VerbosityLevel.Critical, true);
        }
    }

    private void ReleaseAllExtraSlicesAndAnnounce()
    {
        if (Rig == null) return;
        int before = Rig.MyNumSlices;
        if (before <= 1)
        {
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.slice.only_one_active"), VerbosityLevel.Terse, interrupt: true);
            return;
        }
        if (Rig.ReleaseAllExtraSlices())
        {
            EarconPlayer.MuteAllOnTone();
            int removed = before - 1;
            string keptLetter = Rig.VFOToLetter(Rig.RXVFO);
            Radios.ScreenReaderOutput.Speak(
                removed == 1
                    ? Lexicon.Get("settings.slice.released_extras_one",
                        ("removed", removed), ("keptLetter", keptLetter))
                    : Lexicon.Get("settings.slice.released_extras_many",
                        ("removed", removed), ("keptLetter", keptLetter)),
                VerbosityLevel.Terse, interrupt: true);
        }
    }

    private void AdjustSquelchLevelBy(int delta)
    {
        if (Rig == null) return;
        int newLevel = Math.Clamp(
            Rig.SquelchLevel + delta,
            FlexBase.SquelchLevelMin,
            FlexBase.SquelchLevelMax);
        Rig.SquelchLevel = newLevel;
        Radios.ScreenReaderOutput.Speak(
            Lexicon.Get("settings.squelch.level", ("level", newLevel)),
            VerbosityLevel.Terse, interrupt: true);
    }

    #endregion

    #region AdjustSMeter

    /// <summary>
    /// S-Meter field handler — read-only, no interactive keys.
    /// </summary>
    public void AdjustSMeter(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        // Disconnected, the displayed reading is a leftover from the last
        // connection — speaking it as current would be a stale value in a
        // fresh sentence, so the honest answer is the missing radio (#338).
        if (Rig == null) { AnnounceDeadHomeKey(field, e); return; }

        // S-meter is display only — announce current reading
        var key = RawKey(e);
        if (key == Key.Space)
        {
            // ASK THE METER, DO NOT READ THE SCREEN BACK (#353).
            //
            // This used to speak whatever string the display happened to be
            // showing. On transmit that was "S meter .050" while the radio
            // put out 50 milliwatts; in dBm it was "S meter -97", a
            // hyphen-minus whose reading depends entirely on the operator's
            // punctuation level — "minus 97", "dash 97", or "97"; and above
            // S9 it was "S meter plus 4", four of what over what.
            //
            // Same composer as Ctrl+S, so the two surfaces cannot answer the
            // same question differently again. dBm PERSISTS per radio now
            // (#337), so an operator who prefers it lives there and paid for
            // this on every press.
            string spoken = Radios.SMeterReading.Spoken(
                Rig.Transmit,
                Radios.FlexBase.FormatForwardPowerSpoken(Rig.ForwardPowerWatts),
                Rig.SmeterInDBM,
                Rig.RawSMeter,
                (int)Rig.SMeter);
            Radios.ScreenReaderOutput.Speak(spoken, VerbosityLevel.Terse);
            e.Handled = true;
        }

        // Universal Home keys fall-through — QB Track H (2026-08-07): the
        // S Meter field had NO universal keys at all, breaking the
        // "works from ANY Home field" promise.
        if (!e.Handled) TryHandleUniversalHomeKey(e);
        if (!e.Handled) AnnounceDeadHomeKey(field, e);
    }

    #endregion

    #region AdjustMode — #753

    /// <summary>
    /// Mode field handler (#753, ruled by Noel 2026-10-17): read the active
    /// slice's mode by arrowing to it, and change it there. Space or Up moves
    /// to the next mode and Down to the previous one, through
    /// <see cref="MainWindow.CycleMode"/> - the same path, the same mode list
    /// and the same spoken answer as Alt+M and Alt+Shift+M, never a write of
    /// its own.
    /// </summary>
    public void AdjustMode(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        if (Rig == null) { AnnounceDeadHomeKey(field, e); return; }
        var key = RawKey(e);

        if (key == Key.Space || key == Key.Up)
        {
            _window.CycleMode(1);
            e.Handled = true;
        }
        else if (key == Key.Down)
        {
            _window.CycleMode(-1);
            e.Handled = true;
        }

        // Universal Home keys fall-through (M/V/R/X/Q/=, Shift+M, Shift+,).
        if (!e.Handled) TryHandleUniversalHomeKey(e);
        if (!e.Handled) AnnounceDeadHomeKey(field, e);
    }

    #endregion

    #region AdjustMute

    /// <summary>
    /// Toggle mute on the active slice, tone it, and say WHICH SLICE it
    /// happened to.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Five copies of this were writing a bare "Muted" (#313).</b> On a
    /// multi-slice radio "which one" is the whole question the operator is
    /// asking, and "Muted" answers the one they did not ask. Worse, the
    /// answer depended on the door: the mute HOTKEY has named its slice since
    /// it was written, and the Slice Operations field's Space key named its
    /// slice too, so the same operation announced itself two different ways
    /// depending on how it was invoked.
    /// </para>
    /// <para>
    /// <b>The named strings already existed.</b> <c>settings.slice.muted_named</c>
    /// and <c>settings.slice.unmuted_named</c> were sitting in the lexicon
    /// unused by four of these five sites — somebody added the right string
    /// and did not finish the sweep. Nothing new is written here; the fix is
    /// to stop reaching past what is already there.
    /// </para>
    /// <para>
    /// <b>The slice is read BEFORE the write.</b> <c>SliceMute</c> queues its
    /// command, so the announcement must name the slice the operator
    /// addressed rather than whatever is active by the time the queue runs —
    /// the same identity-at-set-time rule <c>RXVFO</c> follows.
    /// </para>
    /// </remarks>
    private void ToggleSliceMuteAndAnnounce(bool interrupt)
    {
        if (Rig == null) return;
        bool newMute = !Rig.SliceMute;
        string letter = Rig.VFOToLetter(Rig.RXVFO);
        Rig.SliceMute = newMute;
        ToggleFeedback.Announce("Slice " + letter + " mute", newMute,
            sentence: newMute
                ? Lexicon.Get("settings.slice.muted_named", ("letter", letter))
                : Lexicon.Get("settings.slice.unmuted_named", ("letter", letter)),
            speak: said => Radios.ScreenReaderOutput.Speak(said, VerbosityLevel.Terse, interrupt));
    }

    /// <summary>
    /// Mute field handler — Space/M toggles mute on the current active slice.
    /// </summary>
    public void AdjustMute(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        if (Rig == null) { AnnounceDeadHomeKey(field, e); return; }
        var key = RawKey(e);
        char ch = KeyToChar(e);

        // The modifier check on M is belt and braces since #546 — KeyToChar
        // no longer yields 'M' for Shift+M or Ctrl+M — and stays as the local
        // statement that this is the bare letter. Before 2026-09-05 it was
        // the only thing keeping Shift+M (mute all) out of this branch.
        if (key == Key.Space || (ch == 'M' && Keyboard.Modifiers == ModifierKeys.None))
        {
            ToggleSliceMuteAndAnnounce(interrupt: false);
            e.Handled = true;
        }

        // Universal Home keys fall-through (V/R/X/Q/=, Shift+M, Shift+,).
        // Plain M is already handled above (same single-slice mute behaviour
        // as the universal helper would do; the explicit handler is kept so
        // the field's "primary action" is obvious in code review).
        if (!e.Handled) TryHandleUniversalHomeKey(e);
        if (!e.Handled) AnnounceDeadHomeKey(field, e);
    }

    #endregion

    #region AdjustVolume

    /// <summary>
    /// Volume field handler — Up/Down adjusts gain by GainIncrement (10).
    /// Reuses the existing AdjustGain helper.
    /// </summary>
    public void AdjustVolume(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        if (Rig == null) { AnnounceDeadHomeKey(field, e); return; }
        var key = RawKey(e);
        int vfo = Rig.RXVFO;

        switch (key)
        {
            case Key.Up:
                if (Rig.ValidVFO(vfo))
                    AdjustGain(vfo, FlexBase.GainIncrement);
                e.Handled = true;
                break;
            case Key.Down:
                if (Rig.ValidVFO(vfo))
                    AdjustGain(vfo, -FlexBase.GainIncrement);
                e.Handled = true;
                break;
        }

        // Universal Home keys fall-through (M/V/R/X/Q/=, Shift+M, Shift+,)
        if (!e.Handled) TryHandleUniversalHomeKey(e);
        if (!e.Handled) AnnounceDeadHomeKey(field, e);
    }

    #endregion

    #region AdjustOffset

    /// <summary>The offset size typed so far on the Offset field, in kilohertz
    /// digits; empty when no size is being typed (#1288, decision 1).</summary>
    private string _offsetSizeBuffer = "";

    /// <summary>
    /// Enter on the Offset field, as presses (#1288 repair 9): the answer to
    /// Enter with nothing typed is said once per press, not once per down/up
    /// pair a screen reader sends for a held Enter. The project's door gate,
    /// with its window (<see cref="Radios.FreshPressGate.SameChordWindowMs"/>).
    /// Null until the first Enter, and again after any other key.
    /// </summary>
    private Radios.FreshPressGate? _offsetEnterPress;

    /// <summary>The monotonic clock the Offset field's Enter gate reads; a test sets it.</summary>
    internal static Func<long> OffsetPressClock { get; set; } = () => Environment.TickCount64;

    /// <summary>True while an offset size is typed on the Offset field and not
    /// yet set or dropped (#1288 repair 1, N5: Escape must reach the field).</summary>
    internal bool OffsetSizeBeingTyped => _offsetSizeBuffer.Length > 0;

    /// <summary>
    /// FM offset field handler (#1288). Plus and Minus set the direction,
    /// Space, Up and Down cycle it off, plus, minus, as before; each now sets
    /// the transmit offset the radio acts on (<see cref="FlexBase.SetRepeaterOffset"/>).
    /// Digits type the offset size in kilohertz, as RIT and XIT take a value
    /// (ruled by Noel 2026-11-24, decision 1): Enter sets it; Plus, Minus,
    /// Space, Up or Down set it and then the direction; Escape, or leaving the
    /// field, drops it.
    /// </summary>
    public void AdjustOffset(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        var rig = Rig;
        if (rig == null) { AnnounceDeadHomeKey(field, e); return; }
        if (OffsetEntryKey(rig, RawKey(e), KeyToChar(e), Keyboard.Modifiers, e.IsRepeat, () => IsRegistryBound(e), e))
            e.Handled = true;

        // Universal Home keys fall-through (M/V/R/X/Q/=, Shift+M, Shift+,)
        if (!e.Handled) TryHandleUniversalHomeKey(e);
        if (!e.Handled) AnnounceDeadHomeKey(field, e);
    }

    /// <summary>
    /// The Offset field's own keys, for a connected rig: true when the key
    /// was the field's (#1288). Split from <see cref="AdjustOffset"/> so a
    /// test can press a key with no window and no key event (repair 7).
    /// <paramref name="repeat"/> is the key event's auto-repeat flag.
    /// <paramref name="e"/> is the key event, null from a test; it is passed so
    /// the field key map (Radios.Tests, FieldKeyMapScan) follows this call as
    /// it follows <c>HandleQuickTypeKey(key, ch, e)</c>, and nothing here reads it.
    /// </summary>
    internal bool OffsetEntryKey(FlexBase rig, Key key, char ch, ModifierKeys mods, bool repeat, Func<bool> registryBound, KeyEventArgs? e)
    {
        // Any other key ends a run of Enters (repair 9): a reader's down/up
        // pairs for a held Enter never have another key between them, so an
        // Enter after a digit, Escape or a direction is a new press.
        if (key != Key.Enter) _offsetEnterPress = null;
        if (ch >= '0' && ch <= '9')
        {
            // A sixth digit is refused rather than echoed and dropped (#1288
            // repair 3), and says that the first five are kept, as they are:
            // Enter still sets them (repair 7; the size refusal said the size
            // was wrong, and it was not).
            string? typed = FlexBase.AppendOffsetSizeDigit(_offsetSizeBuffer, ch);
            // The limit sentence interrupts (repair 9), as the digit echoes
            // do: it is the answer to the key just pressed. Queued, it waited
            // behind the fifth digit's echo, and the reader's own cut of that
            // echo for this same key withdrew it unspoken (8600 bench,
            // 2026-12-12: "5" cancelled by key D6, the limit withdrawn behind it).
            if (typed == null)
                SayRepeaterOffset(Lexicon.Get("settings.offset.size_digit_limit"), interrupt: true);
            else
            {
                _offsetSizeBuffer = typed;
                Radios.ScreenReaderOutput.Speak(ch.ToString(), VerbosityLevel.Terse, true);
            }
            return true;
        }
        if (key == Key.Escape && _offsetSizeBuffer.Length > 0)
        {
            _offsetSizeBuffer = "";
            SayRepeaterOffset(Lexicon.Get("settings.offset.size_cancelled"));
            return true;
        }
        if (key == Key.Enter && _offsetSizeBuffer.Length > 0)
        {
            // This press is answered by what the commit says; marked, so the
            // pairs a reader sends while Enter stays down are more of it.
            OffsetEnterPress.NewRefusal(OffsetPressClock());
            CommitOffsetSize(rig);
            return true;
        }
        if (key == Key.Enter && _offsetSizeBuffer.Length == 0 && !repeat && mods == ModifierKeys.None && !registryBound())
        {
            // Enter with nothing typed (repair 7): nothing else answers it here
            // (no Home or window binding takes a bare Enter, and the dead-key
            // answer names letters only), so it said nothing. A binding the
            // operator gave Enter keeps it. Gated on the entry, as the commit
            // above is: Enter is the Digits row's second half, not a binding
            // of its own (the field key map reads both as state-gated).
            // Not on an auto-repeat (repair 8): a held Enter commits on its
            // key-down and clears the entry, and its repeats would then ask
            // for a size right after, sharing the commit line's subject. A
            // screen reader that sends a held key as separate presses (JAWS's
            // down/up pairs, about 250 ms apart, none flagged a repeat) is
            // answered once per press by the door gate (repair 9): an Enter
            // inside its window of the last one, with no other key between,
            // is more of that press and says nothing; one after it is asked.
            if (!OffsetEnterPress.NewRefusal(OffsetPressClock())) return true;
            SayRepeaterOffset(Lexicon.Get("settings.offset.size_entry_required"));
            return true;
        }
        if (ch == '+' || ch == '-' || key == Key.Space || key == Key.Up || key == Key.Down)
        {
            // A size typed first goes with the direction in ONE call, planned
            // from the typed size, so "600 plus" is one repeater setup
            // (repair 1, B1: committing the size first and then planning the
            // direction from the slice read the old size, because the size
            // was still in the queue). A size refused stops there: nothing
            // half-set.
            int? typed = null;
            if (_offsetSizeBuffer.Length > 0)
            {
                typed = TakeTypedOffsetSize();
                if (typed == null) return true;
            }
            FlexBase.OffsetDirections asked = ch == '+' ? FlexBase.OffsetDirections.plus
                : ch == '-' ? FlexBase.OffsetDirections.minus
                : rig.OffsetDirection switch
                {
                    // Cycle offset direction: off → plus → minus → off
                    FlexBase.OffsetDirections.off => FlexBase.OffsetDirections.plus,
                    FlexBase.OffsetDirections.plus => FlexBase.OffsetDirections.minus,
                    _ => FlexBase.OffsetDirections.off
                };
            SayRepeaterOffset(OffsetOutcomeSentence(rig.SetRepeaterOffset(asked, typed)));
            return true;
        }
        return false;
    }

    /// <summary>
    /// Set the typed size alone (Enter), and say what it came to. The typed
    /// digits are dropped either way.
    /// </summary>
    private void CommitOffsetSize(FlexBase rig)
    {
        int? sizeKHz = TakeTypedOffsetSize();
        if (sizeKHz == null) return;
        SayRepeaterOffset(OffsetOutcomeSentence(rig.SetRepeaterOffsetSize(sizeKHz.Value)));
    }

    /// <summary>
    /// What a valid size or direction says: the outcome, or, when the setter
    /// returned null (no slice, or the command queue declined the write), that
    /// the offset could not be set (repair 7; it said nothing). The typed size
    /// is not kept for a retry: digits typed next would join it into a
    /// different size, and a size moves the transmit frequency.
    /// </summary>
    internal static string OffsetOutcomeSentence(Radios.RepeaterOffsetOutcome? outcome) =>
        outcome == null ? Lexicon.Get("settings.offset.write_unavailable") : RepeaterOffsetSentence(outcome);

    /// <summary>
    /// The size typed on the Offset field, in kilohertz, with the digits
    /// dropped; null, with the refusal said, when it is not 1 to
    /// <see cref="FlexBase.MaxRepeaterOffsetKHz"/>.
    /// </summary>
    private int? TakeTypedOffsetSize()
    {
        string typed = _offsetSizeBuffer;
        _offsetSizeBuffer = "";
        if (int.TryParse(typed, out int sizeKHz) && sizeKHz >= 1 && sizeKHz <= FlexBase.MaxRepeaterOffsetKHz)
            return sizeKHz;
        SayRepeaterOffset(Lexicon.Get("settings.offset.size_refused", ("max", FlexBase.MaxRepeaterOffsetKHz)));
        return null;
    }

    /// <summary>
    /// What a repeater offset change says (#1288, decision 3): the direction
    /// and the size in the operator's "Speak offset in" unit, shorter at
    /// Terse; never the transmit frequency.
    /// </summary>
    private static string RepeaterOffsetSentence(Radios.RepeaterOffsetOutcome? outcome) =>
        outcome is { } o
            ? FlexBase.RepeaterOffsetWords(o, Radios.AccessibilityConfig.Current.RepeaterOffsetSpokenIn,
                Radios.ScreenReaderOutput.CurrentVerbosity)
            : "";

    private Radios.FreshPressGate OffsetEnterPress => _offsetEnterPress ??= new Radios.FreshPressGate();

    private static void SayRepeaterOffset(string sentence, bool interrupt = false)
    {
        if (string.IsNullOrEmpty(sentence)) return;
        Radios.ScreenReaderOutput.Speak(sentence, VerbosityLevel.Terse, interrupt,
            subject: Radios.Speech.SpeechSubject.RepeaterOffset);
    }

    /// <summary>
    /// Leaving the Offset field drops a size typed and not set (#1288), as
    /// leaving the Frequency field drops a number (see <see cref="FieldLeft"/>).
    /// </summary>
    private void OffsetFieldLeft(string fromKey, string? toKey)
    {
        if (fromKey != "Offset" || toKey == "Offset" || _offsetSizeBuffer.Length == 0) return;
        Tracing.TraceLine("FreqOutHandlers: left the Offset field with an offset size typed and not set ("
            + _offsetSizeBuffer + "); dropped", TraceLevel.Info);
        _offsetSizeBuffer = "";
    }

    #endregion

    // AdjustMem WAS HERE AND IS DELETED (#357).
    //
    // Dead from birth, and provably so: a5e55501 (2026-02-15) is the only
    // commit in this repository's entire history that contains the string
    // AdjustMem, and the dispatch switch it added in that same commit did not
    // route it. `git log --all -S 'AdjustMem(field'` returns nothing on any
    // branch. No "Mem" field key has ever been constructed by
    // SetupFreqoutClassic or SetupFreqoutModern, so it was written for a Home
    // strip field that was planned and never built, and was unreachable for
    // every one of its six and a half months.
    //
    // Memory is not lost with it. Ctrl+J then Alt+M opens the memories dialog
    // (KeyCommands' unbound roster records the chord against
    // CommandValues.ShowMemory), and the Radio menu reaches the same dialog.
    //
    // See also the comment above CycleVFO: the two deletions are one finding.

    #region Modern Mode Tuning — Sprint 13B

    /// <summary>
    /// Modern mode frequency handler — tuning unity (Sprint 29 Track F).
    /// Up/Down tune by Coarse step (single value). Shift+Up/Down tune by Fine
    /// step (single value). The pre-Sprint-29 silent-modal `C` toggle is gone
    /// — there's no mode to switch any more, so there's nothing to toggle.
    /// PageUp/PageDown is intentionally unbound here (was step cycling, which
    /// became meaningless once the lists collapsed to single values).
    /// F = one-shot read frequency. Shift+S = announce both step sizes.
    /// P = toggle split, the same letter Classic uses (#344).
    ///
    /// <para><b>The step sizes are no longer Settings-only (#302).</b> One
    /// rule covers the whole field: <b>vertical tunes, horizontal sizes;
    /// plain is coarse, modified is fine.</b> Up/Down tune by the coarse step
    /// and Shift+Up/Down by the fine one; Alt+Left/Right size the coarse step
    /// and Shift+Left/Right size the fine one; S opens a picker that sets both
    /// at once. Bare Left/Right stays cursor movement across the Home fields,
    /// which is why the coarse pair carries Alt — the plain horizontal pair
    /// was already spoken for in both tuning modes.</para>
    /// </summary>
    public void AdjustFreqModern(FrequencyDisplay.DisplayField field, KeyEventArgs e)
    {
        if (TryHandleSliceRowKey(field, e)) return;
        if (Rig == null) { AnnounceDeadHomeKey(field, e); return; }
        var key = RawKey(e);
        char ch = KeyToChar(e);

        // The two Shift chords every Home field owns, tested by KEY — see the
        // same block in AdjustFreq. Kept inline for the same reason: this
        // handler implements the universal keys itself.
        if (key == Key.M && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            ToggleMuteAllSlices();
            e.Handled = true;
            return;
        }
        if (key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            ReleaseAllExtraSlicesAndAnnounce();
            e.Handled = true;
            return;
        }

        // Quick-type frequency entry: digits, dot, Enter, Escape
        if (HandleQuickTypeKey(key, ch, e)) return;

        // Tuning unity: Up = +coarse, Down = -coarse. Shift with the arrows
        // (the fine step) and Control with them (the coarse step) belong to
        // every field on the slice row now, so TryHandleSliceRowKey takes
        // them before this switch, through the same TuneByStep the four
        // tuning commands run (#703). This field used to test only Shift, so
        // Control+Up was the coarse step by accident and Control+Shift+Up
        // the fine step; the first is now deliberate, and the second is the
        // active slice's volume (#1377), which the registry runs before any
        // field handler sees the key.
        switch (key)
        {
            case Key.Up:
                TuneByStep(coarse: true, 1);
                e.Handled = true;
                break;

            case Key.Down:
                TuneByStep(coarse: true, -1);
                e.Handled = true;
                break;

            // Sizing the steps, the horizontal half of the rule (#302).
            //
            // BARE Left/Right never arrives here: FrequencyDisplay consumes it
            // for cursor movement across the Home fields, in both tuning
            // modes. Alt+Left/Right reaches us because WPF reports Alt chords
            // as Key.System (RawKey unwraps them) and that navigation branch
            // tests e.Key. Shift+Left/Right reaches us because
            // FrequencyDisplay now OFFERS the shifted pair to the field first
            // and falls back to navigating when nothing claims it — the same
            // shape it already used for Home and Page Down.
            //
            // Exact-modifier tests, not bit checks: Ctrl+Left and
            // Ctrl+Alt+Left must keep falling through rather than quietly
            // resizing a step the operator did not ask about.
            case Key.Left:
            case Key.Right:
            {
                int direction = key == Key.Right ? 1 : -1;
                if (Keyboard.Modifiers == ModifierKeys.Alt)
                {
                    WalkStep(coarse: true, direction);
                    e.Handled = true;
                }
                else if (Keyboard.Modifiers == ModifierKeys.Shift)
                {
                    WalkStep(coarse: false, direction);
                    e.Handled = true;
                }
                break;
            }

            default:
                // Shift+S, both step sizes, is a universal Home key in Modern
                // tuning now and reaches this field through the fall-through
                // at the bottom (Noel, 2026-10-25 20:51).
                if (ch == 'S' && Keyboard.Modifiers == ModifierKeys.None)
                {
                    // S — set both steps deliberately, instead of walking the
                    // ladder to them (#302). Paired with Shift+S on purpose:
                    // S sets your steps, Shift+S speaks them. Split, which was
                    // Classic's S, now rides P in both tuning modes (#344).
                    _window.ShowTuningStepsDialog();
                    e.Handled = true;
                }
                else if (ch == 'P' && Keyboard.Modifiers == ModifierKeys.None)
                {
                    // P toggles split — the same letter, the same toggle, in
                    // both tuning modes (#344). Split was never reachable
                    // from the Modern frequency field at all; S was already
                    // spoken for by the steps, so split gets its own letter
                    // rather than a different meaning per mode.
                    ToggleSplitAndAnnounce();
                    e.Handled = true;
                }
                else if (ch == 'F' && Keyboard.Modifiers == ModifierKeys.None)
                {
                    // F: One-shot read current frequency
                    _window.SpeakFrequency();
                    e.Handled = true;
                }
                else if (ch == 'M')
                {
                    // Mute/unmute active slice
                    ToggleSliceMuteAndAnnounce(interrupt: true);
                    e.Handled = true;
                }
                else if (ch == 'V')
                {
                    // Cycle to next slice (VFO)
                    CycleVFO(1, wrap: true);
                    e.Handled = true;
                }
                else if (ch == 'R')
                {
                    // Toggle RIT
                    if (Rig != null)
                    {
                        var rit = new FlexBase.RITData(Rig.RIT);
                        rit.Active = !rit.Active;
                        Rig.RIT = rit;
                        ToggleFeedback.Announce("RIT", rit.Active, sentence: rit.Active
                            ? Lexicon.Get("settings.rit.on") : Lexicon.Get("settings.rit.off"));
                    }
                    e.Handled = true;
                }
                else if (ch == 'X')
                {
                    // Toggle XIT
                    if (Rig != null)
                    {
                        var xit = new FlexBase.RITData(Rig.XIT);
                        xit.Active = !xit.Active;
                        Rig.XIT = xit;
                        ToggleFeedback.Announce("XIT", xit.Active, sentence: xit.Active
                            ? Lexicon.Get("settings.xit.on") : Lexicon.Get("settings.xit.off"));
                    }
                    e.Handled = true;
                }
                else if (ch == 'Q')
                {
                    // Sprint 28 Phase 3.9 — Q toggles squelch from Home frequency
                    // field. Universal pattern: M mutes, V cycles VFO, R toggles
                    // RIT, X toggles XIT, Q toggles squelch. All reachable from
                    // any home field without navigating to the specific toggle field.
                    ToggleSquelch();
                    e.Handled = true;
                }
                else if (ch == '=')
                {
                    // Universal transceive toggle with memory of prior split TX.
                    ToggleTransceive();
                    e.Handled = true;
                }
                break;
        }

        // Period and comma, by context — see the same line in AdjustFreq.
        if (!e.Handled) TryHandleUniversalHomeKey(e, numberEntryActive: _inQuickType);
        // A letter nothing above claimed must not vanish in silence (#338).
        if (!e.Handled) AnnounceDeadHomeKey(field, e);
    }

    // Menu caller for "Speak Current Step" — announces both coarse and fine
    // steps. Survives tuning unity because step values are still configurable
    // and operators want a one-press way to hear what they're set to. Also
    // Shift+S from any Home field in Modern tuning (TryHandleUniversalHomeKey),
    // so the menu's hint and the key say one sentence from one place.
    public void SpeakCurrentStepFromMenu()
    {
        Radios.ScreenReaderOutput.Speak(
            Lexicon.Get("settings.tuning.steps_coarse_fine",
                ("coarse", FormatStepForSpeech(_coarseStep)), ("fine", FormatStepForSpeech(_fineStep))),
            VerbosityLevel.Terse, true);
    }

    /// <summary>
    /// Format a step size in Hz to a spoken string like "5 kilohertz" or "100 hertz".
    /// </summary>
    /// <remarks>
    /// The implementation moved to <see cref="Radios.TuningSteps.FormatForSpeech"/>
    /// with #302, so the ladder, the picker and Settings all say a step size
    /// the same way and Radios.Tests can read the sentence without a window.
    /// This stays as the name five call sites already use.
    /// </remarks>
    internal static string FormatStepForSpeech(int hz) => Radios.TuningSteps.FormatForSpeech(hz);

    /// <summary>
    /// The narrowest a receive filter may be squeezed, in hertz — the
    /// bracket chords' rail and the filter layer's (Sprint 44 Track I).
    /// </summary>
    internal const int MinFilterWidthHz = 50;

    /// <summary>
    /// Adaptive filter step, by the filter's current width: 10 Hz under 200,
    /// 25 under 500, 50 under 3,500, 100 under 5,000, 200 above.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Internal since Sprint 44 Track I: the filter layer (JJ key F, #516)
    /// walks the same receive edges these bracket chords do, and the two
    /// doors must step by the same rule or an operator learns two. Since
    /// #527 the TRANSMIT edges walk by this rule too, so pressing T inside
    /// the layer no longer silently changes what an arrow is worth.
    /// </para>
    /// <para>
    /// The step is chosen by the current WIDTH, never by how fast a key
    /// repeats — an edge is placed by number, and the number must not
    /// accelerate. Acceleration belongs where the EAR is the feedback;
    /// explicit steps belong where the NUMBER is.
    /// </para>
    /// <para>
    /// <b>The 50 Hz rung reached 3,500 in #526, and it had been 2,000.</b>
    /// The intent of the ladder was always right — wider filter, coarser
    /// step — but that one boundary sat below every ordinary SSB filter: a
    /// 100–2,800 passband is 2.7 kHz wide, so the mode an operator is in
    /// most of the time fell into the 100 Hz rung and every SSB edge moved
    /// twice as far as it should. Noel found it by pressing the layer. CW
    /// and AM are untouched — CW filters live under 500 and AM above 5,000.
    /// </para>
    /// </remarks>
    internal static int GetAdaptiveFilterStep(int low, int high)
    {
        int width = high - low;
        if (width < 200) return 10;
        if (width < 500) return 25;
        if (width < 3500) return 50;
        if (width < 5000) return 100;
        return 200;
    }

    /// <summary>
    /// How far one press moves a TRANSMIT filter edge, for every door that
    /// reads the edges off the radio: the flat Ctrl+Shift and Ctrl+Alt
    /// bracket chords and the Radio menu's TX Filter submenu (#527).
    /// </summary>
    /// <remarks>
    /// The filter layer does NOT call this — while it is live its own shadow
    /// of the pair is authoritative, not a radio read-back, so it asks
    /// <see cref="GetAdaptiveFilterStep"/> about that shadow. Same rule,
    /// different source for the two numbers, which is the whole reason the
    /// rule takes them as arguments.
    /// </remarks>
    internal static int TxFilterStep(Radios.FlexBase rig)
        => GetAdaptiveFilterStep(rig.TXFilterLow, rig.TXFilterHigh);

    /// <summary>
    /// Handle bracket keys for filter adjustment.
    /// Sprint 15 key scheme:
    ///   [ = low edge down (expand low side)
    ///   ] = high edge up (expand high side)
    ///   Ctrl+[ = squeeze (narrow both edges equally)
    ///   Ctrl+] = pull (widen both edges equally)
    ///   Shift+[ = shift passband down (slide)
    ///   Shift+] = shift passband up (slide)
    ///   Alt+[ = previous preset, Alt+] = next preset (handled separately)
    ///   Alt+Shift+[ = grab the low edge, Alt+Shift+] = grab the high edge
    ///     (#748); the held edge's key again lets go, the other one switches.
    ///     While an edge is held, plain brackets move it alone and Shift or
    ///     Ctrl with a bracket change nothing and say which edge is held.
    /// The decision is Radios.FilterBracketKeys.Decide; this method carries it out.
    /// Uses SetFilter() to set both edges atomically (Sprint 14 race fix).
    /// </summary>
    public void HandleFilterHotkey(KeyEventArgs e)
    {
        if (Rig == null) return;
        var key = RawKey(e);
        var mods = System.Windows.Input.Keyboard.Modifiers;
        bool shift = (mods & ModifierKeys.Shift) != 0;
        bool ctrl = (mods & ModifierKeys.Control) != 0;
        bool alt = (mods & ModifierKeys.Alt) != 0;
        int minWidth = MinFilterWidthHz;

        if (key != Key.OemOpenBrackets && key != Key.OemCloseBrackets) return;
        var decision = Radios.FilterBracketKeys.Decide(_filterEdgeMode,
            closeBracket: key == Key.OemCloseBrackets, shift: shift, ctrl: ctrl, alt: alt);

        switch (decision.Action)
        {
            case Radios.BracketAction.NotOurs:
                // Unmatched combos fall through (unhandled) so the window-level
                // registry dispatch gets its turn: Ctrl+Shift and Ctrl+Alt with
                // a bracket are the transmit filter's edges.
                return;
            case Radios.BracketAction.PresetCycle:
                // Alt+bracket = preset cycling (handled in Phase 4)
                HandlePresetCycle(key, e);
                return;
            case Radios.BracketAction.GrabEdge:
                _filterEdgeMode = decision.Edge;
                EnsureFilterEdgeStickyMode().Enter(
                    Radios.FilterBracketKeys.EntrySentence(decision.Edge, Radios.ScreenReaderOutput.CurrentVerbosity));
                e.Handled = true;
                return;
            case Radios.BracketAction.LeaveEdgeMode:
                CancelFilterEdgeMode();
                e.Handled = true;
                return;
            case Radios.BracketAction.SwitchEdge:
                // Seamless (Noel, 2026-11-06): the mode stays, so no exit and
                // entry earcons; only the edge now held is said.
                _filterEdgeMode = decision.Edge;
                _filterEdgeSticky?.ResetInactivityTimer();
                Radios.ScreenReaderOutput.Speak(Radios.FilterBracketKeys.HeldSentence(decision.Edge), VerbosityLevel.Terse, true);
                e.Handled = true;
                return;
            case Radios.BracketAction.RefusedWhileHeld:
                // Shift and Ctrl with a bracket used to move the whole filter
                // here as if edge mode were not on. Now they change nothing and
                // say which edge is held, and at Chatty how to do what the key
                // pressed suggests.
                _filterEdgeSticky?.ResetInactivityTimer();
                Radios.ScreenReaderOutput.Speak(
                    Radios.FilterBracketKeys.RefusalSentence(decision.Edge, decision.WouldHaveDone, Radios.ScreenReaderOutput.CurrentVerbosity),
                    VerbosityLevel.Terse, true);
                e.Handled = true;
                return;
        }

        int low = Rig.FilterLow;
        int high = Rig.FilterHigh;
        int origLow = low, origHigh = high;
        int step = GetAdaptiveFilterStep(low, high);
        var (lowMin, highMax) = GetFilterBounds();

        // QB Track H (2026-08-07): the Shift and Ctrl branches below must be
        // modifier-STRICT. The old `ctrl && !shift` check ignored Alt, so
        // Ctrl+Alt+[ and Ctrl+Alt+] — the registry's TX-filter high-edge
        // chords — were silently swallowed here as an RX squeeze/pull before
        // registry dispatch ever saw them. Unmatched combos now fall through
        // (unhandled) so the window-level registry dispatch gets its turn.
        if (decision.Action == Radios.BracketAction.Slide) // Shift = slide passband (unchanged from Sprint 14)
        {
            if (key == Key.OemOpenBrackets)
            {
                low -= step;
                high -= step;
            }
            else
            {
                low += step;
                high += step;
            }
        }
        else if (decision.Action == Radios.BracketAction.Squeeze || decision.Action == Radios.BracketAction.Pull) // Ctrl = squeeze/pull (both edges equally)
        {
            if (decision.Action == Radios.BracketAction.Squeeze)
            {
                // Squeeze: narrow both edges inward
                int newLow = low + step;
                int newHigh = high - step;
                if (newHigh - newLow >= minWidth) { low = newLow; high = newHigh; }
                else
                {
                    Radios.ScreenReaderOutput.Speak(Lexicon.Get("settings.filter.at_minimum"), VerbosityLevel.Terse, true);
                    e.Handled = true;
                    return;
                }
            }
            else
            {
                // Pull: widen both edges outward
                low -= step;
                high += step;
            }
        }
        else if (decision.Action == Radios.BracketAction.MoveHeldEdge) // Edge mode: the held edge alone
        {
            _filterEdgeSticky?.ResetInactivityTimer();
            if (_filterEdgeMode == Radios.FilterEdge.Low)
            {
                if (key == Key.OemOpenBrackets) low -= step;
                else low += step;
            }
            else // High
            {
                if (key == Key.OemOpenBrackets) high -= step;
                else high += step;
            }
            if (high - low < minWidth) { Radios.ScreenReaderOutput.Speak(Lexicon.Get("settings.filter.at_minimum"), VerbosityLevel.Terse, true); e.Handled = true; return; }
            EarconPlayer.FilterEdgeMoveTone(_filterEdgeMode == Radios.FilterEdge.Low);
        }
        else // Widen: unmodified, not in edge mode, expands in one direction
        {
            if (key == Key.OemOpenBrackets)
                low -= step;
            else
                high += step;
        }

        // Clamp to mode-specific bounds — track what was requested vs what survived clamping
        int requestedLow = low, requestedHigh = high;
        low = Math.Max(low, lowMin);
        high = Math.Min(high, highMax);
        if (high - low < minWidth) high = low + minWidth; // safety

        // Boundary announcements — only announce "at limit" when clamping actually
        // restricted movement, not just because an edge sits at a mode boundary.
        // In LSB, high is naturally 0 == highMax; the old OR check falsely said
        // "at limit" on every adjustment even when the low edge had room to move.
        if (low == origLow && high == origHigh)
        {
            Radios.ScreenReaderOutput.Speak(Lexicon.Get("settings.filter.at_limit"), VerbosityLevel.Terse, true);
        }
        else
        {
            bool lowClamped = low != requestedLow;
            bool highClamped = high != requestedHigh;
            string atLimit = "";
            if (lowClamped && highClamped)
                atLimit = Lexicon.Get("settings.filter.suffix_at_limit");
            else if (lowClamped)
                atLimit = Lexicon.Get("settings.filter.suffix_lower_limit");
            else if (highClamped)
                atLimit = Lexicon.Get("settings.filter.suffix_upper_limit");
            // The readout is said once FlexLib has run the write, from the
            // edges it produced (#747 round six): in FM it changes nothing,
            // and in RTTY and other modes it may stop short of this handler's
            // own bounds, so the edges asked for are never what is said. One
            // formatter for the width: "2.75 k" at Terse, "width 2750 hertz"
            // at Chatty (J15). In edge mode the held edge leads at Chatty
            // (#748), so the mode is said WHILE you are in it.
            var held = decision.Action == Radios.BracketAction.MoveHeldEdge ? _filterEdgeMode : Radios.FilterEdge.None;
            Rig.SetFilter(low, high, applied => Radios.ScreenReaderOutput.Speak(
                Radios.FilterReadouts.Bracket(applied, atLimit, held, Radios.ScreenReaderOutput.CurrentVerbosity),
                VerbosityLevel.Terse, true));
        }
        e.Handled = true;
    }

    /// <summary>
    /// Handle Alt+[ / Alt+] for filter preset cycling.
    /// Alt+[ = previous (narrower) preset, Alt+] = next (wider) preset.
    /// </summary>
    private void HandlePresetCycle(Key key, KeyEventArgs e)
    {
        if (Rig == null || FilterPresets == null)
        {
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.filter.no_presets"), VerbosityLevel.Critical, true);
            e.Handled = true;
            return;
        }

        string mode = Rig.Mode ?? "USB";
        int direction = key == Key.OemCloseBrackets ? 1 : -1;

        // The cursor steps by the operator's own position in the list, so a
        // preset the radio refused (FM refuses them all) still moves the next
        // press on to the next name (bench item 7, 2026-11-06). Each preset's
        // one announcement is made once the write has run, from what the
        // filter BECAME (#747 rounds four and five), so a refusal says
        // "unchanged".
        _presetCursor.Cycle(Rig, FilterPresets, mode, direction,
            said => Radios.ScreenReaderOutput.Speak(said, VerbosityLevel.Terse, true),
            widest => Radios.ScreenReaderOutput.Speak(
                Lexicon.Get(widest ? "settings.filter.preset_widest" : "settings.filter.preset_narrowest"),
                VerbosityLevel.Terse, true));
        e.Handled = true;
    }

    private readonly Radios.PresetCycleCursor _presetCursor = new Radios.PresetCycleCursor();

    // Lazily build the StickyAnnouncedMode wrapping the filter-edge state. We
    // can't construct it eagerly because _window.Dispatcher isn't available
    // during field-initializer phase. Once built it's reused for the lifetime
    // of FreqOutHandlers.
    private StickyAnnouncedMode EnsureFilterEdgeStickyMode()
    {
        if (_filterEdgeSticky != null) return _filterEdgeSticky;

        _filterEdgeSticky = new StickyAnnouncedMode(
            name: "Filter edge",
            dispatcher: _window.Dispatcher,
            inactivityTimeout: TimeSpan.FromSeconds(10),
            entryEarcon: EarconPlayer.FilterEdgeEnterTone,
            exitEarcon: EarconPlayer.FilterEdgeExitTone)
        {
            // When the watchdog fires, drop the per-edge state alongside the
            // shell state so a stale Lower / Upper marker doesn't survive.
            OnTimeout = () =>
            {
                _filterEdgeMode = Radios.FilterEdge.None;
                // "Off", as every other way out says (round two, Codex F3-R):
                // the edge that moved is kept here too.
                Radios.ScreenReaderOutput.Speak(
                    Radios.FilterBracketKeys.OffSentence(), VerbosityLevel.Terse);
            }
        };
        return _filterEdgeSticky;
    }

    // Leave filter edge mode: Escape (called from MainWindow) and the held
    // edge's own grab key (#748). "Filter edge mode off", not "cancelled":
    // the edge you moved is kept, and "cancelled" said it was thrown away
    // (Noel, 2026-11-04).
    public void CancelFilterEdgeMode()
    {
        if (_filterEdgeMode != Radios.FilterEdge.None)
        {
            _filterEdgeMode = Radios.FilterEdge.None;
            _filterEdgeSticky?.Exit(Radios.FilterBracketKeys.OffSentence());
        }
    }

    public bool InFilterEdgeMode => _filterEdgeMode != Radios.FilterEdge.None;

    public string? FilterEdgeStatus =>
        _filterEdgeMode == Radios.FilterEdge.Low ? Lexicon.Get("settings.filter.edge_status_lower") :
        _filterEdgeMode == Radios.FilterEdge.High ? Lexicon.Get("settings.filter.edge_status_upper") :
        null;

    // RIT/XIT scale-adjust mode helpers — second consumer of the
    // StickyAnnouncedMode helper. The shell behaviour (entry/exit speech +
    // ascending/descending earcons) reuses the same wav files as filter-edge
    // because the design intent is one consistent mode-enter/mode-exit
    // family across the app.
    private StickyAnnouncedMode EnsureRitXitStickyMode()
    {
        if (_ritXitSticky != null) return _ritXitSticky;
        _ritXitSticky = new StickyAnnouncedMode(
            name: "RIT/XIT scale adjust",
            dispatcher: _window.Dispatcher,
            // No inactivity timeout — exit is focus-bound per memo.
            inactivityTimeout: TimeSpan.Zero,
            entryEarcon: EarconPlayer.FilterEdgeEnterTone,
            exitEarcon: EarconPlayer.FilterEdgeExitTone);
        return _ritXitSticky;
    }

    private static string FormatScaleForSpeech(int hz) =>
        hz >= 1000
            ? Lexicon.Get("settings.ritxit.scale_kilohertz", ("value", hz / 1000))
            : Lexicon.Get("settings.ritxit.scale_hertz", ("value", hz));

    private void EnterOrSwitchRitXitScaleAdjust(RitXitScaleField field, int scale)
    {
        string fieldLabel = field == RitXitScaleField.RIT
            ? Lexicon.Get("settings.ritxit.label_rit")
            : Lexicon.Get("settings.ritxit.label_xit");
        string scaleSpeech = FormatScaleForSpeech(scale);

        if (_ritXitScaleField == field && _ritXitSticky?.IsActive == true)
        {
            // Switching scale within the mode — reset timer, brief speech, no
            // earcon (this is a sub-state change, not entry).
            _ritXitScale = scale;
            _ritXitSticky.ResetInactivityTimer();
            ScreenReaderOutput.Speak(
                Lexicon.Get("settings.ritxit.adjust_mode", ("label", fieldLabel), ("scale", scaleSpeech)),
                VerbosityLevel.Terse, true);
            return;
        }

        // Fresh entry. The memo wants the announcement to lead with the mode
        // name so screen-reader users know they've entered a sticky state.
        _ritXitScaleField = field;
        _ritXitScale = scale;
        EnsureRitXitStickyMode().Enter(
            Lexicon.Get("settings.ritxit.adjust_mode", ("label", fieldLabel), ("scale", scaleSpeech)));
    }

    public void CancelRitXitScaleAdjust()
    {
        if (_ritXitScaleField == RitXitScaleField.None) return;
        _ritXitScaleField = RitXitScaleField.None;
        _ritXitScale = 0;
        _ritXitSticky?.Exit();
    }

    public bool InRitXitScaleAdjustMode => _ritXitScaleField != RitXitScaleField.None;

    public string? RitXitScaleAdjustStatus
    {
        get
        {
            if (_ritXitScaleField == RitXitScaleField.None) return null;
            string label = _ritXitScaleField == RitXitScaleField.RIT
                ? Lexicon.Get("settings.ritxit.label_rit")
                : Lexicon.Get("settings.ritxit.label_xit");
            return Lexicon.Get("settings.ritxit.adjust_mode_status",
                ("label", label), ("scale", FormatScaleForSpeech(_ritXitScale)));
        }
    }

    /// <summary>
    /// Returns active filter preset description, or null if not on a named preset.
    /// </summary>
    public string? ActiveFilterPresetStatus
    {
        get
        {
            if (FilterPresets == null || Rig == null) return null;
            string mode = Rig.Mode ?? "USB";
            // One reading of the live filter, for recognising the preset AND
            // for the numbers said: a preset within 20 Hz is named, but its
            // saved edges are not said as current (#747 round five).
            int low = Rig.FilterLow, high = Rig.FilterHigh;
            return FilterPresets.ActiveStatus(mode, low, high, Radios.ScreenReaderOutput.CurrentVerbosity);
        }
    }

    /// <summary>
    /// The active filter preset as the Status window shows it: the same
    /// recognition and the same live edges as <see cref="ActiveFilterPresetStatus"/>,
    /// in a form that does not follow the speech verbosity dial (#983). Null
    /// when not on a named preset.
    /// </summary>
    public string? ActiveFilterPresetDisplayedStatus
    {
        get
        {
            if (FilterPresets == null || Rig == null) return null;
            string mode = Rig.Mode ?? "USB";
            int low = Rig.FilterLow, high = Rig.FilterHigh;
            return FilterPresets.ActiveDisplayedStatus(mode, low, high);
        }
    }

    /// <summary>
    /// Get mode-specific filter bounds for boundary detection.
    /// Matches Slice.UpdateFilter() clamping logic.
    /// </summary>
    private (int lowMin, int highMax) GetFilterBounds()
    {
        if (Rig == null) return (0, 12000);
        return FilterBoundsForMode(Rig.Mode);
    }

    /// <summary>
    /// The receive filter's outer bounds for a mode — the same table the
    /// bracket chords clamp against, made reachable so the filter layer
    /// (Sprint 44 Track I, #516) clamps against it too rather than carrying
    /// a second copy.
    /// </summary>
    internal static (int lowMin, int highMax) FilterBoundsForMode(string? rigMode)
    {
        string mode = rigMode?.ToUpperInvariant() ?? "USB";
        return mode switch
        {
            "LSB" or "DIGL" => (-12000, 0),
            "CW" => (-12000, 12000), // actual CW bounds depend on pitch, this is the outer limit
            "USB" or "DIGU" or "FDV" => (0, 12000),
            _ => (-12000, 12000) // AM, DSB, SAM, etc.
        };
    }

    #endregion

    #region Band Navigation

    /// <summary>
    /// Ordered list of bands supported by FlexRadio transceivers.
    /// Used for BandUp/BandDown navigation.
    /// </summary>
    private static readonly Bands.BandNames[] FlexBands =
    {
        Bands.BandNames.m160,
        Bands.BandNames.m80,
        Bands.BandNames.m60,
        Bands.BandNames.m40,
        Bands.BandNames.m30,
        Bands.BandNames.m20,
        Bands.BandNames.m17,
        Bands.BandNames.m15,
        Bands.BandNames.m12,
        Bands.BandNames.m10,
        Bands.BandNames.m6,
    };

    /// <summary>
    /// Human-readable band names for speech output: every band in the table
    /// (#1312), so a notice never says the raw enum name ("Entering m2190
    /// band"). Band memory's enum names (m2190 is 2200 m, m560 is 630 m) are
    /// kept for its sake; only the words are right.
    /// </summary>
    internal static string BandDisplayName(Bands.BandNames band) => band switch
    {
        Bands.BandNames.m2190 => Lexicon.Get("settings.band.name_2200m"),
        Bands.BandNames.m560 => Lexicon.Get("settings.band.name_630m"),
        Bands.BandNames.m160 => Lexicon.Get("settings.band.name_160m"),
        Bands.BandNames.m80 => Lexicon.Get("settings.band.name_80m"),
        Bands.BandNames.m60 => Lexicon.Get("settings.band.name_60m"),
        Bands.BandNames.m40 => Lexicon.Get("settings.band.name_40m"),
        Bands.BandNames.m30 => Lexicon.Get("settings.band.name_30m"),
        Bands.BandNames.m20 => Lexicon.Get("settings.band.name_20m"),
        Bands.BandNames.m17 => Lexicon.Get("settings.band.name_17m"),
        Bands.BandNames.m15 => Lexicon.Get("settings.band.name_15m"),
        Bands.BandNames.m12 => Lexicon.Get("settings.band.name_12m"),
        Bands.BandNames.m10 => Lexicon.Get("settings.band.name_10m"),
        Bands.BandNames.m6 => Lexicon.Get("settings.band.name_6m"),
        Bands.BandNames.m2 => Lexicon.Get("settings.band.name_2m"),
        Bands.BandNames.m125 => Lexicon.Get("settings.band.name_125m"),
        Bands.BandNames.m70 => Lexicon.Get("settings.band.name_70cm"),
        Bands.BandNames.m35 => Lexicon.Get("settings.band.name_33cm"),
        Bands.BandNames.m23 => Lexicon.Get("settings.band.name_23cm"),
        Bands.BandNames.m13 => Lexicon.Get("settings.band.name_13cm"),
        Bands.BandNames.m9 => Lexicon.Get("settings.band.name_9cm"),
        Bands.BandNames.m6c => Lexicon.Get("settings.band.name_5cm"),
        Bands.BandNames.m3c => Lexicon.Get("settings.band.name_3cm"),
        Bands.BandNames.m125c => Lexicon.Get("settings.band.name_1_2cm"),
        Bands.BandNames.m6m => Lexicon.Get("settings.band.name_6mm"),
        Bands.BandNames.m4m => Lexicon.Get("settings.band.name_4mm"),
        Bands.BandNames.m25m => Lexicon.Get("settings.band.name_2_5mm"),
        Bands.BandNames.m2m => Lexicon.Get("settings.band.name_2mm"),
        Bands.BandNames.m1m => Lexicon.Get("settings.band.name_1mm"),
        Bands.BandNames.mAbove275g => Lexicon.Get("settings.band.name_above_275ghz"),
        _ => band.ToString()
    };

    /// <summary>
    /// The band whose spoken name reads after the word "band" rather than
    /// before it (#1312, the words approved 2026-12-11, item 23): "above 275
    /// gigahertz" in "Entering {band} band" would say "Entering above 275
    /// gigahertz band", so that one band takes the templates that put "band"
    /// first. Every other band keeps the ordinary templates.
    /// </summary>
    internal static bool BandWordComesFirst(Bands.BandNames band) => band == Bands.BandNames.mAbove275g;

    /// <summary>The band-entry notice for <paramref name="band"/>, in its spoken name.</summary>
    internal static string BandEnteringSentence(Bands.BandNames band) =>
        Lexicon.Get(BandWordComesFirst(band) ? "settings.band.entering_band_first" : "settings.band.entering",
            ("band", BandDisplayName(band)));

    /// <summary>
    /// Band memory — remembers last frequency per band per mode.
    /// Loaded when radio connects, saved when band changes.
    /// </summary>
    public BandMemory? BandMem { get; set; }

    /// <summary>
    /// When true, band jumps save/recall frequency per band+mode.
    /// When false, band jumps always go to band center.
    /// </summary>
    public bool BandMemoryEnabled { get; set; } = true;

    /// <summary>
    /// License configuration for boundary notifications and TX lockout.
    /// </summary>
    public LicenseConfig? License { get; set; }

    /// <summary>
    /// Delegate to get the config directory path for saving band memory.
    /// </summary>
    public Func<string>? GetConfigDirectory { get; set; }

    /// <summary>
    /// Delegate to get the current operator name for saving band memory.
    /// </summary>
    public Func<string>? GetOperatorName { get; set; }

    /// <summary>
    /// Current typing sound mode for frequency entry keystrokes.
    /// </summary>
    public TypingSoundMode TypingSound { get; set; } = TypingSoundMode.Beep;

    /// <summary>
    /// Handle a successful calibration reference unlock.
    /// Plays verification tone, saves state, speaks confirmation.
    /// </summary>
    /// <summary>Public entry point for calibration unlock from JJ Ctrl+F.</summary>
    public void HandleCalibrationPublic(string referenceName) => HandleCalibrationUnlock(referenceName);

    private void HandleCalibrationUnlock(string referenceName)
    {
        // Reset handler — clear all unlocks
        if (referenceName == CalibrationEngine.ResetRef)
        {
            string configDir2 = GetConfigDirectory?.Invoke() ?? "";
            if (!string.IsNullOrEmpty(configDir2))
            {
                // One load, one save. This used to clear the Radios\ copy as
                // well; audioConfig.xml has one canonical home now and
                // Load/Save normalize the directory themselves (see
                // AudioOutputConfig.CanonicalDir).
                var config2 = AudioOutputConfig.Load(configDir2);
                config2.TuningHash = "";
                config2.TypingSound = TypingSoundMode.Beep;
                config2.Save(configDir2);
            }
            TypingSound = TypingSoundMode.Beep;
            EarconPlayer.ReverseBoomTone();
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.tuning.calibration_reset"), VerbosityLevel.Critical, true);
            return;
        }

        CalibrationEngine.PlayVerificationTone(referenceName);

        string configDir = GetConfigDirectory?.Invoke() ?? "";
        if (!string.IsNullOrEmpty(configDir))
        {
            // One load, one save — the "also save to Radios subdirectory"
            // patch that used to follow this is gone; audioConfig.xml has one
            // canonical home now and Load/Save normalize the directory
            // themselves (see AudioOutputConfig.CanonicalDir).
            var config = AudioOutputConfig.Load(configDir);
            var unlocked = new HashSet<string>(
                (config.TuningHash ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries));
            unlocked.Add(referenceName);
            config.TuningHash = string.Join(",", unlocked);
            config.Save(configDir);
        }

        // Load extended sounds based on which reference was unlocked
        if (referenceName == CalibrationEngine.Ref2)
        {
            CalibrationEngine.LoadKeyboardSounds();
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.tuning.calibration_mechanical_unlocked"), VerbosityLevel.Critical, true);
        }
        else if (referenceName == CalibrationEngine.Ref1)
        {
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.tuning.calibration_touchtone_unlocked"), VerbosityLevel.Critical, true);
        }
    }

    /// <summary>
    /// Check if a specific calibration reference has been unlocked.
    /// </summary>
    public static bool IsCalibrationUnlocked(string referenceName, string tuningHash)
    {
        if (string.IsNullOrEmpty(tuningHash)) return false;
        return tuningHash.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Any(s => s.Equals(referenceName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Tracks the last band the user was on, for boundary detection.
    /// </summary>
    private Bands.BandNames? _lastBand;
    private string? _lastSubBandKey; // tracks license sub-band division for boundary notifications

    /// <summary>
    /// What a band jump owes the mode, and its arrival sentence with no mode
    /// clause (#312, repair round two). Pure, so it can be tested without a
    /// window. A correction is only asked for on 60 m with a rig.
    /// </summary>
    internal static (SixtyMeterChannels.ModeCorrection? Correction, string Arrival) BandJumpOutcome(
        string bandName, string freqStr, bool sixtyMetersWithRig, string country, ulong targetFreq, string mode,
        bool bandWordFirst = false)
    {
        // bandWordFirst: see BandWordComesFirst (the band above 275 gigahertz).
        string arrival = Lexicon.Get(bandWordFirst ? "settings.band.jump_band_first" : "settings.band.jump",
            ("band", bandName), ("freq", freqStr), ("advisory", ""));
        return sixtyMetersWithRig
            ? (SixtyMeterChannels.GetModeCorrection(country, targetFreq, mode), arrival)
            : (null, arrival);
    }

    /// <summary>
    /// Jump to a specific band. Uses band memory to restore last frequency
    /// for the current mode on that band.
    /// </summary>
    public void BandJump(Bands.BandNames targetBand)
    {
        if (Rig == null || SetRXFrequency == null || GetRXFrequency == null) return;

        // Save current frequency to band memory before jumping
        if (BandMemoryEnabled) SaveCurrentToBandMemory();

        string mode = Rig.Mode ?? "USB";
        ulong targetFreq;

        if (BandMemoryEnabled && BandMem != null)
        {
            targetFreq = BandMem.GetFrequency(targetBand, mode);
        }
        else
        {
            // No band memory — for channelized bands (60m), use Channel 1;
            // otherwise use band center.
            if (targetBand == Bands.BandNames.m60)
            {
                // Channel 1's dial for the mode the slice will end in there.
                targetFreq = SixtyMeterChannels.DefaultDialHz(License?.Country ?? "US", mode);
            }
            else
            {
                var bandInfo = Bands.Query(targetBand);
                targetFreq = bandInfo != null ? (bandInfo.Low + bandInfo.High) / 2 : 0;
            }
        }

        if (targetFreq == 0) return;

        // 60m: snap a dial that is not lawful for the mode the slice will end
        // in onto the one that is (a channel's CW centre or its phone and data
        // dial 1.5 kHz below, or inside the segment with the whole emission in).
        // Catches stale band memory, including the centre-frequency USB dials
        // the old channel stops saved, and leaves a correct dial alone.
        if (targetBand == Bands.BandNames.m60)
            targetFreq = SixtyMeterChannels.SnapToDial(License?.Country ?? "US", targetFreq, mode);

        // Only an admitted tune names its arrival, moves the band memory or
        // asks 60 m for its mode, the rule SayTypedTuneAnswer states: a band
        // jump refused (a locked slice, the radio transmitting, no slice)
        // changed nothing, and used to say a band the operator was not on.
        // The current frequency saved above stays saved; it is true.
        // Every band jump counts as a mode choice before its write: the radio's
        // band memory can answer it with another mode, and a late reply about an
        // older mode choice must not follow it (#1117, repair round 3, the
        // harness's R3-5 and Codex). Counted before TuneTo, so a refused jump
        // also retires a pending menu reply, which is harmless (merge note).
        _window.NoteModeChoice();
        if (!TuneTo(targetFreq))
        {
            SayTuneRefused("band jump to " + targetBand);
            return;
        }
        _lastBand = targetBand;

        string bandName = BandDisplayName(targetBand);
        string freqStr = FormatFreqForSpeech(targetFreq);

        // 60m mode advisory: auto-correct mode if inappropriate for the target
        // segment. The correction is shared with the channel rotation and
        // typed frequency entry since #312, and so, since #312's repair
        // rounds, is the way it is said: "switching" when the request went
        // out, "mode not changed" when it was refused (transmitting, or no
        // slice of ours), and never "mode set", because nothing here hears the
        // radio agree. Until then this path assigned Rig.Mode and claimed the
        // change on the next line, which Mode's silent refusals made false.
        var jump = BandJumpOutcome(bandName, freqStr,
            targetBand == Bands.BandNames.m60 && Rig != null, License?.Country ?? "US", targetFreq, mode,
            BandWordComesFirst(targetBand));
        if (jump.Correction != null && Rig != null)
        {
            _window.AskRadioForMode(() => SixtyMeterModeDelivery.Deliver(Rig, jump.Arrival, jump.Correction, Radios.Speech.SpeechIntent.Interrupt));
        }
        else
            Radios.ScreenReaderOutput.Speak(jump.Arrival, VerbosityLevel.Terse, interrupt: true);
        EarconPlayer.BandBoundaryBeep();

        // Save band memory
        if (BandMemoryEnabled) SaveBandMemory();
    }

    /// <summary>
    /// Navigate to the next (+1) or previous (-1) band in the FlexBands list.
    /// </summary>
    public void BandNavigate(int direction)
    {
        if (Rig == null || GetRXFrequency == null) return;

        ulong currentFreq = GetRXFrequency();
        var currentBandInfo = Bands.Query(currentFreq);

        int currentIndex = -1;
        if (currentBandInfo != null)
        {
            currentIndex = Array.IndexOf(FlexBands, currentBandInfo.Band);
        }

        // If not on a known band, start from the beginning or end
        if (currentIndex < 0)
        {
            currentIndex = direction > 0 ? -1 : FlexBands.Length;
        }

        int nextIndex = currentIndex + direction;
        if (nextIndex < 0 || nextIndex >= FlexBands.Length)
        {
            string edge = direction > 0
                ? Lexicon.Get("settings.band.list_top")
                : Lexicon.Get("settings.band.list_bottom");
            Radios.ScreenReaderOutput.Speak(
                Lexicon.Get("settings.band.list_edge", ("edge", edge)),
                VerbosityLevel.Terse, interrupt: true);
            return;
        }

        BandJump(FlexBands[nextIndex]);
    }

    /// <summary>
    /// Save the current frequency to band memory for the current band+mode.
    /// </summary>
    private void SaveCurrentToBandMemory()
    {
        if (BandMem == null || Rig == null || GetRXFrequency == null) return;

        ulong freq = GetRXFrequency();
        var bandInfo = Bands.Query(freq);
        if (bandInfo == null) return;

        string mode = Rig.Mode ?? "USB";
        BandMem.SetFrequency(bandInfo.Band, mode, freq);
    }

    /// <summary>
    /// Persist band memory to disk.
    /// </summary>
    private void SaveBandMemory()
    {
        if (BandMem == null || GetConfigDirectory == null || GetOperatorName == null) return;
        try
        {
            BandMem.Save(GetConfigDirectory(), GetOperatorName());
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"SaveBandMemory failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Check band boundaries after a frequency change. Speaks band entry
    /// notifications and license boundary crossings if enabled.
    /// Called from TuneFreq after frequency changes.
    /// </summary>
    /// <summary>
    /// Initialize band tracking from current frequency so the first tune
    /// doesn't trigger a false boundary notification.
    /// </summary>
    public void InitializeBandTracking(ulong currentFreq)
    {
        var bandInfo = Bands.Query(currentFreq);
        _lastBand = bandInfo?.Band;
        if (_lastBand != null)
            _lastSubBandKey = GetSubBandKey(currentFreq, _lastBand.Value);
    }

    /// <summary>
    /// The band notices' memory after a 60 m channel stop: moved to the stop
    /// only when the slice is now in the stop's band, read back after the
    /// write as <paramref name="nowHz"/>. A refused stop (a locked slice, a
    /// press while transmitting) leaves the memory on the band the operator
    /// never left, so a typed frequency there afterwards says nothing.
    /// </summary>
    public void FollowChannelStop(ulong stopHz, ulong nowHz)
    {
        if (ChannelStopWasTaken(stopHz, nowHz)) InitializeBandTracking(stopHz);
    }

    /// <summary>
    /// Whether a channel stop to <paramref name="stopHz"/> was taken, judged
    /// from the frequency read back after the write. Compared by band, not by
    /// hertz, so a radio's rounding of the echo cannot read as a refusal.
    /// </summary>
    internal static bool ChannelStopWasTaken(ulong stopHz, ulong nowHz)
    {
        var stopBand = Bands.Query(stopHz)?.Band;
        return stopBand != null && Bands.Query(nowHz)?.Band == stopBand;
    }

    /// <summary>The band the notices remember, for the windowless tests.</summary>
    internal Bands.BandNames? RememberedBand => _lastBand;

    /// <summary>
    /// The band a boundary notice compares against: the band of the
    /// frequency a tune started from when the caller knows it, otherwise the
    /// band remembered at the last notice. Pure, so it can be tested without
    /// a window.
    /// </summary>
    /// <remarks>
    /// A tuning step knows where it started, so it never relies on the memory.
    /// The memory goes stale whenever something tunes without passing through
    /// <see cref="CheckBandBoundary"/>: a 60 m channel stop did exactly that,
    /// so after a band jump to 40 m and a channel stop, every step inside
    /// 60 m said "Entering 60 meter band" (and the speech arbiter replayed it
    /// after the frequency readout cut it, so it was heard twice). Typed
    /// entry has no reliable starting frequency by the time the radio
    /// answers, so it keeps the memory.
    /// </remarks>
    internal static Bands.BandNames? BandBefore(ulong? fromHz, Bands.BandNames? remembered)
        => fromHz.HasValue ? Bands.Query(fromHz.Value)?.Band : remembered;

    /// <summary>
    /// Whether a tune said "Entering {band} band": only when both ends are on
    /// a known band and they differ. Leaving a band for no band says nothing,
    /// as before. Pure.
    /// </summary>
    internal static bool SaysBandEntry(Bands.BandNames? before, Bands.BandNames? after)
        => before != null && after != null && after != before;

    public void CheckBandBoundary(ulong newFreq, ulong? fromHz = null)
    {
        if (License == null || !License.BoundaryNotifications) return;

        var newBandInfo = Bands.Query(newFreq);
        var newBand = newBandInfo?.Band;

        // Judged from where the tune started when that is known (see
        // BandBefore); the sub-band notice below uses the same starting point.
        var before = BandBefore(fromHz, _lastBand);
        if (fromHz.HasValue && before != null)
            _lastSubBandKey = GetSubBandKey(fromHz.Value, before.Value);
        _lastBand = before;

        if (SaysBandEntry(_lastBand, newBand))
        {
            Radios.ScreenReaderOutput.Speak(BandEnteringSentence(newBand.Value), VerbosityLevel.Terse);
            EarconPlayer.BandBoundaryBeep();

            // Save band memory on band change
            SaveBandMemory();
        }

        // Check license sub-band boundaries within the same band
        if (newBand != null)
        {
            string? newSubKey = GetSubBandKey(newFreq, newBand.Value);
            if (newSubKey != _lastSubBandKey
                && (_lastBand == null || _lastBand == newBand)) // only within same band
            {
                // Beep always fires; speech only at Normal+ verbosity so Terse
                // users just hear the tone without tuning speech getting chatty.
                EarconPlayer.BandBoundaryBeep();
                if (newSubKey != null)
                    Radios.ScreenReaderOutput.Speak(
                        Lexicon.Get("settings.band.entering_subband", ("subband", newSubKey)),
                        VerbosityLevel.Chatty, interrupt: true);
                else if (_lastSubBandKey != null)
                    Radios.ScreenReaderOutput.Speak(
                        Lexicon.Get("settings.band.leaving_subband", ("subband", _lastSubBandKey)),
                        VerbosityLevel.Chatty, interrupt: true);
            }
            _lastSubBandKey = newSubKey;
        }

        _lastBand = newBand;
    }

    /// <summary>
    /// Get a key identifying which license sub-band division the frequency is in.
    /// Returns a descriptive string like "Extra CW" or "General Phone", or null.
    /// </summary>
    private string? GetSubBandKey(ulong freq, Bands.BandNames band)
    {
        // 60m: detect the segment's boundaries only.
        // The channels get no boundary notice: each is a 2.8 kHz allocation in the
        // band table now, but a slice sits on a channel's own dial, and the notice
        // only marks entering and leaving the segment.
        // The segment (5351.5 to 5366.5 kHz) has real edges.
        if (band == Bands.BandNames.m60)
        {
            return Radios.SixtyMeterChannels.IsInSegment(License?.Country ?? "US", freq)
                ? Radios.SixtyMeterChannels.SegmentLabel
                : null;
        }

        if (License == null) return null;
        return SubBandLabel(freq, band, JudgedLicenseClass());
    }

    /// <summary>
    /// The sub-band notice's words for <paramref name="freq"/> on
    /// <paramref name="band"/>, for an operator of class
    /// <paramref name="operatorClass"/>: the division of that class the
    /// frequency is in, named with the OPERATOR's class and the division's
    /// first mode ("Technician CW"), or null when it is in none. Pure.
    /// </summary>
    /// <remarks>#1312: it named the division's FIRST listed class, so a
    /// Technician at 3.525 MHz heard "Novice CW" and an Extra at 7.200 MHz
    /// "Advanced Phone and CW".</remarks>
    internal static string? SubBandLabel(ulong freq, Bands.BandNames band, Bands.Licenses operatorClass)
    {
        var bandInfo = Bands.Query(band, operatorClass);
        if (bandInfo?.Divisions == null) return null;

        foreach (var div in bandInfo.Divisions)
        {
            if (freq >= div.Low && freq <= div.High)
            {
                string licStr = FormatLicense(operatorClass);
                string modeStr = div.Mode != null && div.Mode.Length > 0
                    ? FormatMode(div.Mode[0]) : "";
                return string.IsNullOrEmpty(modeStr)
                    ? licStr
                    : Lexicon.Get("settings.band.subband_label", ("license", licStr), ("mode", modeStr));
            }
        }
        return null;
    }

    /// <summary>A licence class's spoken name, for the notices and the Band Plans result (#1312).</summary>
    internal static string FormatLicense(Bands.Licenses lic) => lic switch
    {
        Bands.Licenses.novice => Lexicon.Get("settings.band.license_novice"),
        Bands.Licenses.technition => Lexicon.Get("settings.band.license_technician"),
        Bands.Licenses.general => Lexicon.Get("settings.band.license_general"),
        Bands.Licenses.advanced => Lexicon.Get("settings.band.license_advanced"),
        Bands.Licenses.extra => Lexicon.Get("settings.band.license_extra"),
        _ => Lexicon.Get("settings.band.license_all")
    };

    /// <summary>A band division's mode in words, for the notices and the Band Plans result (#1312).</summary>
    internal static string FormatMode(Bands.Modes mode) => mode switch
    {
        Bands.Modes.CW => Lexicon.Get("settings.band.mode_cw"),
        Bands.Modes.MCW => Lexicon.Get("settings.band.mode_mcw"),   // repair round 1: never shown as CW
        Bands.Modes.PhoneCW => Lexicon.Get("settings.band.mode_phone_cw"),
        Bands.Modes.USB => Lexicon.Get("settings.band.mode_usb"),
        Bands.Modes.Image => Lexicon.Get("settings.band.mode_image"),
        Bands.Modes.RTTYData => Lexicon.Get("settings.band.mode_rtty_data"),
        // Item 24 of the words approved 2026-12-11: the same words as the Band
        // Plans picker's choice, so the result and the picker agree.
        Bands.Modes.M60Data => Lexicon.Get("settings.band.mode_60m_data"),
        Bands.Modes.SSB => Lexicon.Get("settings.band.mode_ssb"),
        Bands.Modes.Data => Lexicon.Get("settings.band.mode_data"),
        _ => ""
    };

    /// <summary>
    /// Check if the transmitted signal is within the operator's licensed band
    /// segment. Returns true if TX is allowed, false if blocked: the yes or no
    /// of <see cref="JudgeTransmitHere"/>, kept so its existing wiring
    /// (<c>PttSafetyController.CanTransmitHereCheck</c>) is untouched.
    /// </summary>
    public bool CanTransmitHere() => JudgeTransmitHere().IsAllowed;

    /// <summary>
    /// The one judge of the rules JJ Flexible adds on top of the radio's own,
    /// returning why a transmission is refused, not only whether (ruled by Noel
    /// 2026-11-19 for #1161): the TX band lockout's frequency and, since #1310,
    /// its mode, and the 60 m rules (#1161). Every door and the radio's own
    /// chokepoints ask this (<see cref="FlexBase.TransmitRulesVerdict"/>). The
    /// judgement itself is <see cref="TransmitRules.Judge"/>; this gathers its
    /// inputs and traces.
    /// </summary>
    /// <param name="sixtyMeterRule">Whether the 60 m rule is asked as well. No
    /// product caller passes false since repair round 4 of junk box batch 31 (the
    /// antenna tuner, which did, is no longer asked the rules).</param>
    /// <remarks>
    /// <para>#1173: the TRANSMIT slice is judged, its frequency with its own
    /// filter signed per mode (<see cref="TransmitBandLockout"/>), so a split
    /// checks the signal that goes out rather than the one being listened to.
    /// With no transmit slice of ours it judges the selected slice as it always
    /// did, on frequency alone, and traces that once.</para>
    /// <para><b>It fails open, as it always has.</b> No licence, no radio, an
    /// unwired frequency question or a slice that cannot be read admits and is
    /// traced; a mode the table does not know is judged on frequency alone and
    /// traced once, never refused for its mode alone.</para>
    /// <para><b>Off the UI thread:</b> the radio's chokepoints ask this from a
    /// send's own thread. Every input is a plain field or property read
    /// (<see cref="License"/>, the rig, <c>GetRXFrequency</c> reading the rig's
    /// <c>VirtualRXFrequency</c>, and <see cref="FlexBase.TransmitSliceSignal"/>,
    /// which takes the slice list's lock); nothing touches a window.</para>
    /// </remarks>
    public TransmitVerdict JudgeTransmitHere(bool sixtyMeterRule = true)
    {
        var license = License;
        if (license == null || (!license.TxLockout && !(sixtyMeterRule && license.EnforceTxRules)))
            return TransmitVerdict.Allowed;
        var rig = Rig;
        var getRx = GetRXFrequency;
        if (rig == null || getRx == null)
        {
            TraceAdmittedOnce("the radio or its frequency is not wired");
            return TransmitVerdict.Allowed;
        }

        TransmitVerdict verdict;
        bool judgedSelected, modeUnrecognised, rttyLetThrough;
        TransmitSliceReading? reading;
        try
        {
            int selectedLow, selectedHigh;
            if (TransmitReadingForTests is { } supplied)
                (reading, selectedLow, selectedHigh) = supplied();
            else
            {
                reading = rig.TransmitSliceSignal();
                selectedLow = rig.FilterLow;
                selectedHigh = rig.FilterHigh;
            }
            if (license.TxLockout) JudgedLicenseClass();   // traces a stored "none" judged as Extra, once
            verdict = TransmitRules.Judge(license, reading, getRx(), selectedLow, selectedHigh, sixtyMeterRule,
                out judgedSelected, out modeUnrecognised, out rttyLetThrough);
            // The power caps' key-down backstop (#1161, #1390): power above the ceiling
            // where the transmit slice is, which the power hold could not keep down.
            verdict = TransmitPowerBackstop.Merge(verdict, rig.TransmitPowerVerdict(license, reading, sixtyMeterRule));
        }
        catch (Exception ex)
        {
            TraceAdmittedOnce("the transmit slice could not be read: " + ex.Message);
            return TransmitVerdict.Allowed;
        }
        if (judgedSelected != _lockoutJudgedSelected)
        {
            _lockoutJudgedSelected = judgedSelected;
            if (judgedSelected)
                Tracing.TraceLine("CanTransmitHere: no transmit slice of ours, so the TX band lockout judges the selected slice", TraceLevel.Info);
        }
        string? unknownMode = modeUnrecognised ? reading?.Mode : null;
        if (unknownMode != _lastUnrecognisedModeTraced)
        {
            _lastUnrecognisedModeTraced = unknownMode;
            if (unknownMode != null)
                Tracing.TraceLine($"TX band lockout: mode {unknownMode} is not in the mode table, so it is judged on frequency alone", TraceLevel.Info);
        }
        if (rttyLetThrough != _rttyLetThroughTraced)
        {
            _rttyLetThroughTraced = rttyLetThrough;
            if (rttyLetThrough)
                Tracing.TraceLine("60 m rules: an RTTY transmission on 60 m is let through unjudged (what a Flex RTTY slice frequency means is not established)", TraceLevel.Info);
        }
        if (!verdict.IsAllowed)
            Tracing.TraceLine($"Transmit rules refused: lockout {verdict.Lockout}, 60 m {verdict.SixtyMeter}"
                + (reading is { } r ? $" ({r.Hz} Hz {r.Mode}, transmit filter {r.TxFilterLow} to {r.TxFilterHigh})" : " (the selected slice)"),
                TraceLevel.Info);
        return verdict;
    }

    /// <summary>
    /// TEST-ONLY: supplies the transmit slice's reading and the selected slice's
    /// filter edges in place of the radio's, so a windowless test can drive
    /// <see cref="JudgeTransmitHere"/> itself (repair round 1 of junk box batch 31:
    /// no test reached this gate, and restoring its old lockout-only early return
    /// switched the 60 m rule off in the app with every test green). A radio object
    /// built for a test has no slices to read. Set by nothing but tests; null in the
    /// app, where the radio is read.
    /// </summary>
    internal Func<(TransmitSliceReading? Reading, int SelectedLow, int SelectedHigh)>? TransmitReadingForTests { get; set; }

    private bool _rttyLetThroughTraced;

    private string? _lastUnrecognisedModeTraced;
    private string? _lastAdmittedReason;

    /// <summary>The lockout admitted without judging; traced once per reason.</summary>
    private void TraceAdmittedOnce(string why)
    {
        if (why == _lastAdmittedReason) return;
        _lastAdmittedReason = why;
        Tracing.TraceLine("TX band lockout: admitted without a judgement, " + why, TraceLevel.Warning);
    }

    /// <summary>
    /// The class the lockout and the band notices judge: the stored class,
    /// except a stored <c>none</c>, which is judged as the Extra Settings shows
    /// for it (#1309, <see cref="LicenseConfig.JudgedClass"/>), traced once.
    /// </summary>
    private Bands.Licenses JudgedLicenseClass()
    {
        var stored = License?.LicenseClass ?? Bands.Licenses.extra;
        var judged = LicenseConfig.JudgedClass(stored);
        if (judged != stored && !_storedClassReadAsShownTraced)
        {
            _storedClassReadAsShownTraced = true;
            Tracing.TraceLine($"TX band lockout: the stored licence class {stored} is judged as {judged}, the class Settings shows for it", TraceLevel.Info);
        }
        return judged;
    }

    private bool _storedClassReadAsShownTraced;

    /// <summary>Whether the lockout's last judgement had no transmit slice to judge,
    /// so its trace line is written once per change, not on every check.</summary>
    private bool _lockoutJudgedSelected;

    #endregion

}
