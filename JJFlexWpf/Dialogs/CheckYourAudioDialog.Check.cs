using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using JJFlexWpf.Controls;
using Radios;

namespace JJFlexWpf.Dialogs;

/// <summary>
/// Check your audio: the layout, the methods, and the session engine behind
/// Start. Every keying path here rides the PTT safety controller; nothing in
/// this file sets Transmit directly.
///
/// Moved from the Audio Workshop's Hear Yourself page (<c>AudioWorkshopDialog.AudioCheck.cs</c>)
/// in #835. The session engine is the same one; what changed is which methods
/// exist and when each control is shown.
/// </summary>
public partial class CheckYourAudioDialog
{
    #region Layout

    private Button? _startCheckButton;
    private CycleFieldControl? _listenMethodControl;
    private TextBox? _methodStatus;
    private GroupBox? _powerSection;
    private CycleFieldControl? _checkPowerControl;
    private ValueFieldControl? _checkWattsControl;
    private TextBox? _micReadingBox;
    private GroupBox? _resultsSection;
    private Button? _playTakeButton;
    private Button? _closeButton;
    private Button? _fixToolButton;

    /// <summary>
    /// Open the Fix tool, the way Tools, Fix, "Transmit problems..." does. Not
    /// while a check is starting, running or making a take: the Fix tool runs
    /// transmit tests of its own, and two owners of the transmitter is the
    /// thing every refusal in this window exists to prevent. A computer
    /// microphone check is stopped first, because the Fix tool opens the same
    /// microphone for its own test.
    /// </summary>
    private void OpenFixTool()
    {
        if (!HandOffToFixTool("Check your audio")) return;
        FixerDialog.Show(() => LiveRig ?? RigSource?.Invoke(), this);
    }

    /// <summary>What a Fix tool door may do, given what else is using the transmitter or the microphone.</summary>
    internal enum FixToolHandoff
    {
        /// <summary>Nothing else is using either: open it.</summary>
        Open,
        /// <summary>The computer microphone check is listening: stop it (the Fix tool opens the same microphone), then open.</summary>
        StopComputerMicThenOpen,
        /// <summary>A check is starting or running, a take is running, or the Workshop's diagnostic take is: refuse, saying so.</summary>
        RefuseCheckRunning,
    }

    /// <summary>
    /// The ONE decision both Fix tool doors make (Codex round 1, follow-up 1).
    /// Until this each door asked its own question: Check your audio's stopped
    /// its computer check but did not see the Workshop's diagnostic take, and
    /// the Workshop's saw the take but opened the Fix tool with the other
    /// window's microphone check still holding the device.
    /// </summary>
    internal static FixToolHandoff DecideFixToolHandoff(bool checkStartingOrActive, bool takeRunning,
        bool benchTakeRunning, bool computerMicListening)
    {
        if (checkStartingOrActive || takeRunning || benchTakeRunning) return FixToolHandoff.RefuseCheckRunning;
        return computerMicListening ? FixToolHandoff.StopComputerMicThenOpen : FixToolHandoff.Open;
    }

    /// <summary>
    /// Ask whether the Fix tool may open now, from either door, and do the
    /// hand-off: refuse (spoken) while a check, a take or the Workshop's
    /// diagnostic take runs; stop a listening computer microphone check. True
    /// when the caller may open it. Call on the UI thread.
    /// </summary>
    /// <param name="door">The door asking, for the trace.</param>
    internal static bool HandOffToFixTool(string door)
    {
        var inst = _instance;
        var decision = DecideFixToolHandoff(
            inst != null && (inst._checkStarts.IsBusy || inst._session?.Active == true),
            inst != null && (inst._iqBusy || inst._iqRun != null),
            AudioWorkshopDialog.ABenchTakeIsRunning,
            // The audition's recording holds the same microphone (#262).
            inst?.ComputerMicCheckRunning == true || inst?.AuditionRecording == true);
        JJTrace.Tracing.TraceLine("Fix tool from " + door + ": " + decision, System.Diagnostics.TraceLevel.Info);
        if (decision == FixToolHandoff.RefuseCheckRunning)
        {
            // DRAFT PROSE (#835): awaiting Noel.
            ScreenReaderOutput.Speak(Lexicon.Get("audio.fix_tool.wait_for_check"), VerbosityLevel.Critical, interrupt: true);
            return false;
        }
        if (decision == FixToolHandoff.StopComputerMicThenOpen)
        {
            inst!.StopComputerMicCheck(speak: false);
            if (inst.AuditionRecording) inst._audition!.StopRecording();
        }
        return true;
    }

    /// <summary>The methods in the cycle right now, in its order. Index into this, never cast a SelectedIndex to the enum.</summary>
    private List<AudioCheckListenMethods> _offered = new(AudioCheckMethods.Offered(false, false, "", false));

    /// <summary>The method shown, which is what Start runs.</summary>
    private AudioCheckListenMethods SelectedMethod
    {
        get
        {
            int i = _listenMethodControl?.SelectedIndex ?? -1;
            return i >= 0 && i < _offered.Count ? _offered[i] : AudioCheckListenMethods.Monitor;
        }
    }

    /// <summary>
    /// Build the window, in tab order (ruled 13:45): Start alone; the method and
    /// its own options; the sources; check power; the gain and the reading; the
    /// results once a take exists.
    /// </summary>
    private void BuildCheckDialog()
    {
        // DRAFT PROSE (#835): awaiting Noel — section names.
        // Start and Method are NOT radio-only (fix round 2026-10-28): with no
        // radio the window offers this computer's microphone check, which
        // needs neither (ruled 20:34). A radio method refuses at Start, saying so.
        _sections.Open(CheckContent, "Start");
        _startCheckButton = new Button
        {
            Content = "Start Audio Check",
            Padding = new Thickness(8, 4, 8, 4),
            MinWidth = 200,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(2)
        };
        AutomationProperties.SetName(_startCheckButton, "Start Audio Check");
        AutomationProperties.SetAcceleratorKey(_startCheckButton, "Ctrl+Enter");
        _startCheckButton.Click += (s, e) => ToggleAudioCheck();
        _sections.Add(CheckContent, _startCheckButton);
        // Hidden until a start is refused for a missing callsign (#1306).
        BuildCallsignCheckOffButton();

        _sections.Open(CheckContent, "Method");
        _listenMethodControl = MakeCycle("Method", MethodNames(_offered));
        // The methods are an escalation (ruled by Noel 2026-10-28 20:32 and
        // 21:20): Down goes to the NEXT step and Up back, Home and End jump to
        // the first and the last, and at either end the arrow stays put and
        // the existing boundary sound plays. Only this field; the control's
        // defaults, used by every other cycle field, are unchanged.
        _listenMethodControl.Wraps = false;
        _listenMethodControl.DownMovesForward = true;
        _listenMethodControl.HomeEndJump = true;
        _listenMethodControl.AtBoundary = atFirst => EarconPlayer.FilterBoundaryHitTone(isLowEdge: atFirst);
        // And on ARRIVING at the first or last method, with its name, not only
        // on the press after (ruled by Noel 2026-10-29 01:17: "It should play
        // when you get to the top most and bottom most items").
        _listenMethodControl.BoundaryOnArrival = true;
        // Before a radio is known, show the local default rather than the
        // first row; SetRig resolves the real choice.
        _listenMethodControl.SuppressEvents = true;
        // With no radio the only offer is this computer's microphone, which is
        // not the local default; never leave the cycle on no row at all.
        _listenMethodControl.SelectedIndex = Math.Max(0, _offered.IndexOf(AudioCheckMethods.DefaultFor(remote: false)));
        _listenMethodControl.SuppressEvents = false;
        _listenMethodControl.SelectionChanged += (s, idx) =>
        {
            if (_polling) return;
            SavePerRadioPrefs(AudioCheckPref.ListenMethod);
            // A take's sentence describes the take it was about; a method the
            // operator has just chosen starts from its own description.
            _offAirStatus = "";
            ApplyMethodLayout();
            // The control announces its own value; this adds only what the tree
            // cannot carry, and only where it matters.
            if (SelectedMethod == AudioCheckListenMethods.Monitor && _rig?.RemoteRig == true)
                ScreenReaderOutput.Speak(
                    Lexicon.Get("audio.check.remote_monitor_advice"),
                    VerbosityLevel.Terse);
        };
        // Its Ctrl+F1 text follows the method shown: ApplyMethodLayout, below.
        _sections.Add(CheckContent, _listenMethodControl);

        // One status line that describes the chosen method, and says in one
        // sentence why a method is missing (13:57). A read-only edit, so it is
        // a tab stop a review command can read, and it carries no live region.
        _methodStatus = new TextBox
        {
            IsReadOnly = true,
            IsReadOnlyCaretVisible = true,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2),
            MinWidth = 300
        };
        AutomationProperties.SetName(_methodStatus, Lexicon.Get("audio.check.method_status_label"));
        _sections.Add(CheckContent, _methodStatus);

        // Off the air's own options sit in the method's section and appear only
        // while it is chosen.
        BuildOffAirOptions();
        // "Save each playback as a take" (Unified takes; SaveTakes.cs).
        BuildSavePlaybackTakesOption();

        // The sources. Arming never transmits; the operator keys.
        BuildTestToneSection();
        BuildReferenceAudioSection();

        // Track C-2 (Noel at the radio, 2026-08-11): the check defaults to DUMMY
        // LOAD, not low power. Every meter the check reads sits upstream of the
        // power amplifier, and with a tone armed a transmitting check puts a
        // steady carrier on whatever frequency the operator is tuned to. Low
        // power remains for confirming RF leaves the radio, with the cap
        // choosable. Shown only for the methods that obey it.
        _powerSection = _sections.OpenRadio(CheckContent, "Check power");
        _checkPowerControl = MakeCycle("Transmit power during checks", new[]
        {
            Lexicon.Get("audio.check.power.dummy_load"),
            Lexicon.Get("audio.check.power.low_power"),
        });
        _checkPowerControl.SelectionChanged += (s, idx) =>
        {
            if (_polling) return;
            UpdateCheckWattsVisibility();
            SavePerRadioPrefs(AudioCheckPref.PowerMode);
        };
        _sections.Add(CheckContent, _checkPowerControl);

        _checkWattsControl = new ValueFieldControl();
        // A CAP, not a target (#567): the label says so. DRAFT words, AudioCheckPowerRule.
        _checkWattsControl.Setup(AudioCheckPowerRule.LowPowerLevelLabel, 1, 100, 1, 10, 0, "watts");
        // The arrows, the Page keys and Home already stop at this field's 1. A
        // typed 0 would clamp to it in silence, so on a radio that cannot check
        // at zero it is refused aloud instead (#859, Noel 2026-11-01 07:54).
        _checkWattsControl.TypedValueRefusal = typed => AudioCheckPowerRule.TypedWattsRefusal(_rig?.RadioModel, typed);
        _checkWattsControl.Visibility = Visibility.Collapsed; // dummy load is the default
        _checkWattsControl.ValueChanged += (s, v) =>
        {
            if (_polling) return;
            SavePerRadioPrefs(AudioCheckPref.LowPowerWatts);
        };
        _sections.Add(CheckContent, _checkWattsControl);

        // The gain and the reading: ONE LOOP — speak, read what arrived, nudge,
        // speak again. During a check focus sits on the gain, and the reading is
        // the very next Tab. Mic Gain and the Windows level are the same
        // settings, and the same implementation, as the Workshop's.
        _sections.Open(CheckContent, "Levels");
        _sections.AddRadio(CheckContent, _gain.MicGain);
        _sections.Add(CheckContent, _gain.PcLevel);
        _sections.Add(CheckContent, _gain.PcLevelNote);

        // The reading, as a read-only EDIT (Noel, 2026-08-11): focusable and
        // review-readable, so the screen reader's own read-current-control
        // command IS the "speak my level" feature. Multi-line since #835: Off
        // the air's measurements land here too, in the same shape (13:57).
        _micReadingBox = new TextBox
        {
            Text = "Mic audio: transmit to measure",
            IsReadOnly = true,
            IsReadOnlyCaretVisible = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2),
            FontSize = 12
        };
        // Static accessible name, set ONCE. The 2 Hz refresh touches only the
        // text — no name changes, no live region — so NVDA stays quiet while the
        // value moves and a review command always reads fresh.
        AutomationProperties.SetName(_micReadingBox, "Mic audio reading");
        _sections.Add(CheckContent, _micReadingBox);

        // Results: only once a take exists (13:57).
        _resultsSection = _sections.OpenRadio(CheckContent, "Results");
        _playTakeButton = new Button
        {
            Content = "Play last take",
            Padding = new Thickness(8, 4, 8, 4),
            MinWidth = 200,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(2),
            Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetName(_playTakeButton, "Play last take");
        // DRAFT PROSE: awaiting Noel. Says the saved take too (Unified takes).
        JJFlexHelp.SetText(_playTakeButton, Lexicon.Get("audio.takes.help.play_last"));
        // The press is read as what the button said when it was pressed (#913),
        // taken here, before anything can await: a playback that began between
        // the label and the press must not turn a Play into a Stop.
        _playTakeButton.Click += (s, e) => PlayLastTake(pressedAsStop: _playTakeOffersStop);
        _playTakeButton.GotFocus += (s, e) => SyncPlayTakeLabel();
        _sections.Add(CheckContent, _playTakeButton);
        AddPlayTakesDoor();

        // The audition's three play buttons and Keep (#262), in the same section.
        BuildAuditionResults();

        BuildOffAirResults();

        // The Fix tool, for when a check fails spectacularly or the transmit
        // path is broken (ruled by Noel 2026-10-28 21:41 and 21:46). It opens
        // FixerDialog.Show the way Tools, Fix, "Transmit problems..." does. The
        // label is short; Ctrl+F1 carries the explanation, in Noel's words. A
        // failed check's sentence names this button.
        _fixToolButton = new Button
        {
            Content = Lexicon.Get("audio.fix_tool.label"),
            Padding = new Thickness(8, 4, 8, 4),
            MinWidth = 120,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(2, 12, 2, 2)
        };
        AutomationProperties.SetName(_fixToolButton, Lexicon.Get("audio.fix_tool.label"));
        // DRAFT PROSE (#835): awaiting Noel. His words, 21:46.
        JJFlexHelp.SetText(_fixToolButton, Lexicon.Get("audio.fix_tool.help"));
        _fixToolButton.Click += (s, e) => OpenFixTool();
        CheckContent.Children.Add(_fixToolButton);

        // A tabbable Close, last in the ring (#835, fix round 2026-10-28; Noel
        // 20:36). It takes the title bar's route: closing this window, by any
        // route, stops a running check and puts back what it changed. Not a
        // cancel button, so Escape keeps its two-stage route. Outside every section,
        // so F6 does not count it.
        _closeButton = new Button
        {
            Content = "Close",
            Padding = new Thickness(16, 4, 16, 4),
            MinWidth = 80,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(2, 12, 2, 2)
        };
        AutomationProperties.SetName(_closeButton, "Close");
        // DRAFT PROSE (#835): awaiting Noel.
        JJFlexHelp.SetText(_closeButton,
            "Closes Check your audio, the same as its title bar. A running check stops, and "
            + "everything it changed on the radio is restored.");
        _closeButton.Click += (s, e) => Close();
        CheckContent.Children.Add(_closeButton);

        // Follow local playback so the button says what pressing it will do.
        RecordingPlayer.StateChanged += OnTakePlaybackStateChanged;

        ApplyMethodLayout();
    }

    /// <summary>The ruled names, in the order given. Each says what you hear and whether anything goes out.</summary>
    internal static string[] MethodNames(IReadOnlyList<AudioCheckListenMethods> methods) =>
        methods.Select(MethodName).ToArray();

    internal static string MethodName(AudioCheckListenMethods method) => method switch
    {
        // Ruled by Noel 2026-10-27 13:51, 13:57 and 14:57.
        // Ruled 2026-10-28 20:30; named by Noel 2026-10-29 00:45.
        AudioCheckListenMethods.ComputerMic => Lexicon.Get("audio.check.method.computer_mic"),
        AudioCheckListenMethods.MicTest => Lexicon.Get("audio.check.method.mic_test"),
        AudioCheckListenMethods.Monitor => Lexicon.Get("audio.check.method.monitor"),
        AudioCheckListenMethods.RecordPlayback => Lexicon.Get("audio.check.method.record"),
        AudioCheckListenMethods.OffAir => Lexicon.Get("audio.check.method.off_air"),
        AudioCheckListenMethods.Loopback => Lexicon.Get("audio.check.method.loopback"),
        // #262, X7 ruled 2026-11-19 07:03. WORDING PLACEHOLDER for Codex.
        AudioCheckListenMethods.Audition => Lexicon.Get("audio.check.method.audition"),
        _ => method.ToString()
    };

    /// <summary>
    /// Rebuild the method cycle when what the radio and connection offer has
    /// changed, keeping the shown method where it can.
    /// </summary>
    private void RefreshOfferedMethods()
    {
        if (_listenMethodControl == null) return;
        var rig = _rig;
        var offered = AudioCheckMethods.Offered(rig != null, rig?.RemoteRig == true,
            rig?.OffAirListenbackRefusalReason ?? "no-radio", rig?.LoopbackSupported == true);
        if (offered.SequenceEqual(_offered)) { UpdateMethodStatus(); return; }

        var wanted = SelectedMethod;
        // A method that left mid-check is not taken out from under the check:
        // the cycle is rebuilt when it ends.
        if (_session?.Active == true || _checkStarts.IsBusy) return;
        _offered = new List<AudioCheckListenMethods>(offered);
        // A computer microphone check that is listening keeps its method and
        // keeps listening, whatever the radio does; but the OFFER still follows
        // the radio (Codex round 1, follow-up 2): returning early here left
        // every radio method on offer after a disconnect, with no radio.
        // ComputerMic leads every offer, so it is always there to keep.
        if (ComputerMicCheckRunning)
        {
            SetMethodSilently(AudioCheckListenMethods.ComputerMic);
            return;
        }
        // An audition take that is recording keeps its method the same way: it
        // is offered with or without a radio (Noel 2026-11-19 12:23), so a
        // radio coming or going never takes it out from under the take.
        if (AuditionRecording)
        {
            SetMethodSilently(AudioCheckListenMethods.Audition);
            return;
        }
        // Every choice the operator makes is saved at once, so the saved
        // choice IS the operator's choice: resolving it again is what brings a
        // saved Off the air back once a late antenna list makes it offerable,
        // and what drops a connection's fallback when the connection changes.
        // Only with nowhere to save (no serial yet) does the shown one win.
        var show = _radioCfg == null && _offered.Contains(wanted) ? wanted : ResolvedSavedMethod();
        SetMethodSilently(show);
    }

    /// <summary>The saved method if it was chosen and this connection offers it; otherwise this connection's default. Never writes.</summary>
    private AudioCheckListenMethods ResolvedSavedMethod()
    {
        var cfg = _radioCfg;
        bool remote = _rig?.RemoteRig == true;
        if (cfg == null) return AudioCheckMethods.Resolve(AudioCheckListenMethods.Monitor, false, _offered, remote);
        return AudioCheckMethods.Resolve(cfg.AudioCheckListenMethod,
            AudioCheckMethods.WasChosen(cfg.AudioCheckListenMethod, cfg.AudioCheckListenMethodChosen),
            _offered, remote);
    }

    private void SetMethodSilently(AudioCheckListenMethods method)
    {
        if (_listenMethodControl == null) return;
        int index = Math.Max(0, _offered.IndexOf(method));
        bool focused = _listenMethodControl.IsKeyboardFocusWithin;
        _listenMethodControl.SuppressEvents = true;
        try { _listenMethodControl.Setup("Method", MethodNames(_offered), index); }
        finally { _listenMethodControl.SuppressEvents = false; }
        if (focused) _listenMethodControl.Focus();
        ApplyMethodLayout();
    }

    /// <summary>
    /// Show what belongs to the chosen method and nothing else (13:57). A
    /// collapsed control is out of the tab order, which is the house rule for
    /// controls that currently do nothing.
    /// </summary>
    private void ApplyMethodLayout()
    {
        var method = SelectedMethod;
        // The computer microphone check runs only while its method is shown.
        if (method != AudioCheckListenMethods.ComputerMic) StopComputerMicCheck(speak: false);
        if (_powerSection != null)
        {
            // Moving focus off a section about to collapse, before it collapses.
            if (!AudioCheckMethods.UsesCheckPower(method) && _powerSection.IsKeyboardFocusWithin)
                _listenMethodControl?.Focus();
            _powerSection.Visibility = AudioCheckMethods.UsesCheckPower(method) ? Visibility.Visible : Visibility.Collapsed;
        }
        ApplyOffAirLayout(method);
        ApplySavePlaybackTakesLayout(method);
        ApplyAuditionLayout(method);
        SyncPlayTakeLabel();
        UpdateMethodStatus();
        UpdateMethodHelp(method);
        UpdateMicReading();
    }

    /// <summary>
    /// Ctrl+F1 on the method says what the control is and what the method
    /// shown right now does (Noel 2026-10-28 00:15, ruled 00:20). Set here
    /// because both the operator's arrow press and a silent change of the
    /// offered methods come through this layout. JJFlexHelp.Text, never
    /// AutomationProperties.HelpText: NVDA reads HelpText on every focus change
    /// (#91), and the method must not get chattier on focus.
    /// </summary>
    private void UpdateMethodHelp(AudioCheckListenMethods method)
    {
        if (_listenMethodControl == null) return;
        // The one sentence on why a method is missing moved here from the
        // "About this method" line (fix round 2026-10-28): that line is now
        // one short sentence (ruled 21:20), and Ctrl+F1 on the method is where
        // the fuller account lives.
        string missing = _rig == null ? "" : MissingMethodsSentence(_rig);
        JJFlexHelp.SetText(_listenMethodControl,
            AudioCheckMethods.ContextHelp(method) + (missing.Length > 0 ? " " + missing : ""));
    }

    /// <summary>
    /// The "About this method" line: ONE SHORT SENTENCE about the method shown
    /// (ruled by Noel 2026-10-28 21:20). The full description, and the sentence
    /// on why a method is missing, are Ctrl+F1's and the help's.
    /// </summary>
    /// <remarks>
    /// <b>The sentence rides in the accessible NAME as well as the text</b>
    /// (fix round 2026-10-28, bench step 45). On focus NVDA spoke only "About
    /// this method, edit, read only" and none of the text, though UIA's Value
    /// and Text patterns both held it. The name is what NVDA always speaks on
    /// focus, and it is the shape the Windows level note already uses
    /// (<c>TransmitGainControls.SetPcLevelNoteText</c>). The name changes only
    /// with the method, so nothing here speaks while it is read.
    /// </remarks>
    private void UpdateMethodStatus()
    {
        if (_methodStatus == null) return;
        // The live radio: after a Disconnect the line says what the power-off
        // path says, never the departed radio's method (#1043 F1).
        var rig = LiveRig;
        string text;
        // This computer's microphone and the audition need no radio, so their
        // sentence comes first (the audition with no radio: Noel 2026-11-19 12:23).
        if (!AudioCheckMethods.NeedsARadio(SelectedMethod)) text = AudioCheckMethods.About(SelectedMethod);
        // An off-air take's own sentence (preparing, recording, its result)
        // takes the line while Off the air is chosen; after a Disconnect, only
        // a take still finishing on the departed radio keeps it.
        else if (SelectedMethod == AudioCheckListenMethods.OffAir && _offAirStatus.Length > 0
                 && (rig != null || (RigHasDeparted && OffAirTakeKeepsItsLines(_offAirStatusAfterDeparture))))
            text = _offAirStatus;
        else if (rig == null) text = Lexicon.Get("audio.no_radio_connected") + ".";
        else text = AudioCheckMethods.About(SelectedMethod);
        if (_methodStatus.Text == text) return;
        _methodStatus.Text = text;
        AutomationProperties.SetName(_methodStatus, Lexicon.Get("audio.check.about_named",
            ("label", Lexicon.Get("audio.check.method_status_label")), ("about", text)));
    }

    /// <summary>One sentence for the methods this radio or connection leaves out, or empty when none is missing.</summary>
    /// <remarks>
    /// Off the air and Loopback are left out together or not at all: both need
    /// two receivers and a transverter port (<c>OffAirListenbackRefusalReason</c>
    /// and <c>LoopbackSupported</c> ask the same two facts), so one sentence
    /// covers both.
    /// </remarks>
    private string MissingMethodsSentence(FlexBase rig)
    {
        if (rig.RemoteRig) return Lexicon.Get("audio.check.missing.smartlink");
        if (_offered.Contains(AudioCheckListenMethods.OffAir) && _offered.Contains(AudioCheckListenMethods.Loopback)) return "";
        bool noPort = rig.OffAirListenbackRefusalReason == NoTransverterPort;
        string key = noPort ? "audio.check.missing.no_transverter" : "audio.check.missing.one_receiver";
        return Lexicon.Get(key);
    }

    /// <summary>FlexBase's refusal reason for a radio with no transverter transmit port.</summary>
    private const string NoTransverterPort = "no-transverter-port";

    #endregion

    #region Per-radio preferences

    /// <summary>
    /// Load per-radio Audio Check preferences (listen method, power mode and
    /// watts, and the "compare with my last take" tick) from the serial-keyed
    /// RadioConfig store and reflect them in the controls.
    /// </summary>
    private void LoadPerRadioPrefs()
    {
        if (_rig == null) return;
        string serial = _rig.SelectedRadioSerial;
        if (string.IsNullOrEmpty(serial)) return;
        if (_radioCfg != null && _radioCfgSerial == serial) return;

        _radioCfg = RadioConfig.LoadForRadio(serial);
        _radioCfgSerial = serial;

        // The offered set first, so the saved method is resolved against what
        // THIS connection offers. A saved method it does not offer falls back
        // to its default quietly, for this session, and is not overwritten.
        var rig = _rig;
        _offered = new List<AudioCheckListenMethods>(AudioCheckMethods.Offered(true, rig.RemoteRig,
            rig.OffAirListenbackRefusalReason, rig.LoopbackSupported));
        // A computer microphone check already listening keeps its method: a
        // radio arriving does not stop it out from under the operator.
        // An audition take recording keeps its method too (Track Q2).
        SetMethodSilently(ComputerMicCheckRunning ? AudioCheckListenMethods.ComputerMic
            : AuditionRecording ? AudioCheckListenMethods.Audition : ResolvedSavedMethod());

        if (_checkPowerControl != null)
        {
            // A saved dummy load shows as Low power on a radio that cannot run
            // at zero, and the file keeps it (#859): SuppressEvents saves nothing.
            _checkPowerControl.SuppressEvents = true;
            _checkPowerControl.SelectedIndex = (int)AudioCheckPowerRule.ShownPowerMode(_rig.RadioModel, _radioCfg.AudioCheckPowerMode);
            _checkPowerControl.SuppressEvents = false;
        }
        if (_checkWattsControl != null)
        {
            _checkWattsControl.SuppressEvents = true;
            _checkWattsControl.Value = AudioCheckPowerRule.ShownWatts(_rig.RadioModel,
                _radioCfg.AudioCheckPowerMode, _radioCfg.AudioCheckLowPowerWatts);
            _checkWattsControl.SuppressEvents = false;
        }
        if (_iqAutoCompare != null)
        {
            // A CheckBox has no SuppressEvents; _polling is how every checkbox
            // here is set without its handler saving the value straight back.
            _polling = true;
            try { _iqAutoCompare.IsChecked = _radioCfg.AudioCheckCompareWithLastTake; }
            finally { _polling = false; }
        }
        UpdateCheckWattsVisibility();
        LoadSavePlaybackTakesPref();
    }

    /// <summary>
    /// Save the one preference the operator just edited, and leave the others
    /// as the file holds them (#847 repair, carried over from the Workshop
    /// when the merge brought this window to main): a value shown as a
    /// fallback, a method a connection cannot use or a power mode a newer
    /// build wrote, must not be saved over the real one by a neighbouring
    /// change. Choosing the method is a decision, and replaces it.
    /// </summary>
    private void SavePerRadioPrefs(AudioCheckPref edited)
    {
        if (_radioCfg == null || string.IsNullOrEmpty(_radioCfgSerial)) return;
        var method = _listenMethodControl == null ? _radioCfg.AudioCheckListenMethod : SelectedMethod;
        var power = _checkPowerControl == null ? _radioCfg.AudioCheckPowerMode
            : (AudioCheckPowerModes)_checkPowerControl.SelectedIndex;
        int watts = _checkWattsControl?.Value ?? _radioCfg.AudioCheckLowPowerWatts;
        bool compare = _iqAutoCompare?.IsChecked == true;
        RadioConfig.RecordAudioCheckPref(_radioCfgSerial, edited, method, power, watts, compare, _savePlaybackTakes);
        // Setting a level on a radio with only Low power IS choosing Low power
        // (#859): without this, a saved dummy load would show 1 watt again at
        // the next open and lose the level the operator just set.
        if (edited == AudioCheckPref.LowPowerWatts && RadioPowerFloor.Applies(_rig?.RadioModel))
            RadioConfig.RecordAudioCheckPref(_radioCfgSerial, AudioCheckPref.PowerMode, method, power, watts, compare, _savePlaybackTakes);
        // Keep the in-memory copy in step, so a rebuild of the cycle resolves
        // against what was just saved.
        if (edited == AudioCheckPref.ListenMethod && _listenMethodControl != null)
        {
            _radioCfg.AudioCheckListenMethod = method;
            _radioCfg.AudioCheckListenMethodChosen = true;
        }
    }

    /// <summary>
    /// The watts field exists only while Low power is the selected check mode.
    /// On a radio that cannot run at zero (#859) Low power is all there is, so
    /// the choice itself is out of the tab order and only the field remains.
    /// </summary>
    private void UpdateCheckWattsVisibility()
    {
        if (_checkWattsControl == null) return;
        bool lowPower = _checkPowerControl?.SelectedIndex == (int)AudioCheckPowerModes.LowPower;
        _checkWattsControl.Visibility = lowPower ? Visibility.Visible : Visibility.Collapsed;
        if (_checkPowerControl == null) return;
        bool onlyChoice = RadioPowerFloor.Applies(_rig?.RadioModel);
        if (onlyChoice && _checkPowerControl.IsKeyboardFocusWithin) _checkWattsControl.Focus();
        _checkPowerControl.Visibility = onlyChoice ? Visibility.Collapsed : Visibility.Visible;
    }

    #endregion

    #region Start and stop

    private bool _loopbackStarting;
    private string? _lastAudioCheckSource;
    private readonly AudioCheckStartGate _checkStarts = new();

    private void CancelCheckStart()
    {
        _checkStarts.Cancel();
        _iqCancellation?.Cancel();
        // A count still playing stops where it is (#835); one that has ended is left alone.
        _startCountdown?.Cancel();
        // And this start's own notice, still queued, is taken back; only one
        // start is ever pending, so no newer attempt's notice can go with it
        // (repair round 3, Codex's second re-check F1).
        TransmitSliceNotice.Retire(_transmitSliceNotice, "the check was stopped before it keyed");
    }

    /// <summary>
    /// The Loopback method: apply the verified recipe (full duplex on, TX to one
    /// XVT port, a listening slice on the other receive port, 1 watt, monitor
    /// off), then key through the same PttSafetyController path as every other
    /// check. Since #835 it records the listening slice while keyed and plays it
    /// back after the unkey, the way Record yourself does; that was the one job
    /// of the Workshop's Record and Play slice buttons that nothing else did.
    /// Teardown restores every saved value and removes the listening slice once
    /// the playback has finished or been stopped.
    /// </summary>
    /// <summary>
    /// Tell the radio's restore owner a start is under way (#835, fix round
    /// 4). Dispose when the start has finished, its own rollback included: a
    /// teardown that began mid-start waits for it, since the start registers
    /// what it changed only as it ends or rolls back.
    /// </summary>
    private static IDisposable TrackStart(FlexBase rig, string name) => rig.CheckRestorations.TrackStart(name);

    private async Task StartLoopbackCheckAsync()
    {
        if (_checkStarts.IsBusy)
        {
            ScreenReaderOutput.Speak(Lexicon.Get("audio.check.stop_current_first"),
                VerbosityLevel.Critical, interrupt: true);
            return;
        }
        if (_iqBusy || _iqRun != null) { IqStatus(Lexicon.Get("audio.iq.stop_other"), true); return; }
        if (_session != null && _session.Active)
        {
            ScreenReaderOutput.Speak(Lexicon.Get("audio.check.stop_current_first"),
                VerbosityLevel.Critical, interrupt: true);
            return;
        }
        if (_rig == null)
        {
            ScreenReaderOutput.Speak(Lexicon.Get("audio.no_radio_connected"), VerbosityLevel.Critical);
            return;
        }
        var ptt = PttControllerSource?.Invoke();
        if (ptt == null)
        {
            ScreenReaderOutput.Speak(Lexicon.Get("audio.radio_not_powered_on"), VerbosityLevel.Critical);
            return;
        }
        if (ptt.IsTransmitting)
        {
            ScreenReaderOutput.Speak(Lexicon.Get("audio.already_transmitting"),
                VerbosityLevel.Critical, interrupt: true);
            return;
        }

        using var start = _checkStarts.TryBegin();
        if (start == null) return;
        var rig = _rig;
        // A teardown that begins mid-start waits for this, rollback included.
        using var tracking = TrackStart(rig, "loopback check start");
        _loopbackStarting = true;
        SetStartButtonLabel("Stop Audio Check");
        // The count plays while the arrangement goes up (#835, 21:35).
        BeginStartCountdown(AudioCheckListenMethods.Loopback);
        try
        {
        if (!await rig.StartLoopbackArrangementAsync())
        {
            string reason = rig.LoopbackUnavailableReason;
            if (string.IsNullOrEmpty(reason))
            {
                ScreenReaderOutput.Speak(Lexicon.Get("audio.check.loopback_setup_unconfirmed"),
                    VerbosityLevel.Critical, interrupt: true);
                return;
            }
            ScreenReaderOutput.Speak(
                Lexicon.Get("audio.check.loopback_setup_failed", ("reason", reason)),
                VerbosityLevel.Critical, interrupt: true);
            return;
        }
        if (!start.IsCurrent || _iqClosing || !ReferenceEquals(rig, _rig))
        {
            string trouble = await rig.EndLoopbackArrangementAsync();
            if (!string.IsNullOrEmpty(trouble))
                ScreenReaderOutput.Speak(trouble, VerbosityLevel.Critical);
            return;
        }

        // Power mode is irrelevant here — the loopback arrangement owns power
        // (1 W into the transverter port) and the session's power handling is
        // bypassed entirely in loopback mode.
        var session = new AudioCheckSession(this, rig, ptt,
            AudioCheckListenMethods.Loopback, AudioCheckPowerModes.LowPower, 1,
            loopback: true);
        if (await session.StartAsync(start))
        {
            _session = session;
            SetStartButtonLabel("Stop Audio Check");
            FocusGain();
        }
        else
        {
            // Keying refused — take the arrangement back down.
            string trouble = await rig.EndLoopbackArrangementAsync();
            if (!string.IsNullOrEmpty(trouble))
                ScreenReaderOutput.Speak(trouble, VerbosityLevel.Terse);
        }
        }
        catch (Exception ex)
        {
            JJTrace.Tracing.TraceLine("Loopback Check setup: " + ex, System.Diagnostics.TraceLevel.Error);
            if (rig.LoopbackArranged)
                try { await rig.EndLoopbackArrangementAsync(); }
                catch (Exception restore) { JJTrace.Tracing.TraceLine("Loopback Check rollback: " + restore, System.Diagnostics.TraceLevel.Error); }
            ScreenReaderOutput.Speak(Lexicon.Get("audio.check.loopback_setup_unconfirmed"),
                VerbosityLevel.Critical, interrupt: true);
        }
        finally
        {
            EndStartCountdown();
            _loopbackStarting = false;
            if (_session?.Active != true) SetStartButtonLabel("Start Audio Check");
        }
    }

    /// <summary>
    /// Start button, Ctrl+Enter and the Command Finder. Starts the chosen method
    /// when idle, stops the current check when one is running.
    /// </summary>
    public void ToggleAudioCheck()
    {
        // #999: set only by the overwrite warning's own go-ahead, and spent here.
        bool overwriteAnswered = _overwriteAnsweredForNextStart;
        _overwriteAnsweredForNextStart = false;
        if (_checkStarts.IsBusy)
        {
            if (!_checkStarts.IsCancelled)
            {
                CancelCheckStart();
                // DRAFT PROSE (#787): awaiting Noel.
                ScreenReaderOutput.Speak(Lexicon.Get("audio.check.start_cancelled"), VerbosityLevel.Terse);
            }
            return;
        }
        if (_iqBusy) { _iqCancellation?.Cancel(); return; }
        if (_session != null && _session.Active)
        {
            _session.StopCheck();
            return;
        }

        // This computer's microphone: no radio, nothing keyed (ruled 20:30).
        if (ComputerMicCheckRunning || SelectedMethod == AudioCheckListenMethods.ComputerMic)
        {
            ToggleComputerMicCheck();
            return;
        }

        // The audition records this computer's microphone and keys nothing
        // (#262): decided here, before anything below asks for the push-to-talk
        // controller.
        if (AuditionRecording || SelectedMethod == AudioCheckListenMethods.Audition)
        {
            ToggleAudition();
            return;
        }

        // A radio the shell has disposed is no radio (#897, repair two): it
        // keeps _rig only so a take already finishing on it can finish.
        if (LiveRig == null)
        {
            ScreenReaderOutput.Speak(Lexicon.Get("audio.no_radio_connected"), VerbosityLevel.Critical);
            return;
        }
        // A teardown has shut admission (fix round 3): nothing starts until it is done.
        if (RefusedForTeardown(_rig)) return;

        var ptt = PttControllerSource?.Invoke();
        if (ptt == null)
        {
            ScreenReaderOutput.Speak(Lexicon.Get("audio.radio_not_powered_on"), VerbosityLevel.Critical);
            return;
        }
        if (ptt.IsTransmitting)
        {
            ScreenReaderOutput.Speak(Lexicon.Get("audio.already_transmitting"),
                VerbosityLevel.Critical, interrupt: true);
            return;
        }

        // Every method from here keys the radio (the computer microphone left
        // above, keying nothing), so the two refusals that keyed checks used
        // to meet only after the countdown are said BEFORE it, once each, with
        // their own sentence, and before any question about this start: no
        // callsign (#335, J1), and another station holding the transmitter
        // (#910), whose keyed gate a check's own key skips. Test your
        // microphone keys too, at zero, so it is asked both. The keyed gates
        // stay where they are.
        // #1306: refused with this window's own sentence and a button that
        // turns the check off (CheckYourAudioDialog.CallsignCheck.cs).
        if (RefuseStartForNoCallsign()) return;
        if (ptt.RefuseWhileAnotherStationTransmits("Check your audio's start")) return;

        // A check keys the radio, so it cannot start over a tune carrier. It used
        // to run its countdown and then stop at the session's own transmit test
        // without a word (#860).
        if (TuneDoors.Up(_rig))
        {
            TuneDoors.RefuseStart();
            return;
        }
        // Until the radio has said what its power is, a 0 here is not a reading.
        // Refused rather than waited for: the wait is a second or so after a
        // connect, a press this early is rare, and a report that never comes
        // must not end in keying on a guess (#859). Both powers, because a dummy
        // load saves both, so Test your microphone asks too. The two methods
        // left out run an arrangement that owns power.
        if (!_rig.CheckPowersReported && SelectedMethod is not (AudioCheckListenMethods.OffAir or AudioCheckListenMethods.Loopback))
        {
            SayPowerNotReported();
            return;
        }
        if (_iqRun != null) { IqStatus(Lexicon.Get("audio.iq.stop_other"), true); return; }
        // The Workshop's diagnostic take is a take too; the radio would refuse
        // the off-air one with "another IQ take is running", but an ordinary
        // check would key straight into it.
        if (AudioWorkshopDialog.ABenchTakeIsRunning) { IqStatus(Lexicon.Get("audio.iq.stop_other"), true); return; }
        // #999: the Radio recording method records into the slice recorder, so
        // the warning F11 gives comes first here too, before the countdown and
        // never while keyed. Answered, the start runs again from the top, so
        // everything above is asked again of the radio as it is then.
        if (!overwriteAnswered && SelectedMethod == AudioCheckListenMethods.RecordPlayback
            && RecorderControls.NeedsOverwriteQuestion(_rig, CheckRecorderTarget(_rig)))
        {
            _ = AskBeforeCheckOverwritesAsync(_rig);
            return;
        }
        // Unified takes: "start a new test or add to this one", before the
        // countdown and never while keyed (CheckYourAudioDialog.SaveTakes.cs).
        if (!AdmitTakeBeforeCountdown(SelectedMethod, ptt)) return;
        _lastAudioCheckSource = null;
        var method = SelectedMethod;
        if (method == AudioCheckListenMethods.OffAir) { _ = StartOffAirAsync(ptt); return; }
        if (method == AudioCheckListenMethods.Loopback) { _ = StartLoopbackCheckAsync(); return; }
        // Test your microphone ALWAYS runs at zero power, whatever the check
        // power says, so its name stays true (ruled 14:57).
        var powerMode = method == AudioCheckListenMethods.MicTest ? AudioCheckPowerModes.DummyLoad
            : (AudioCheckPowerModes)(_checkPowerControl?.SelectedIndex ?? (int)AudioCheckPowerModes.DummyLoad);
        int lowPowerWatts = Math.Clamp(_checkWattsControl?.Value ?? 10, 1, 100);

        _ = StartAudioCheckSessionAsync(new AudioCheckSession(this, _rig, ptt, method, powerMode, lowPowerWatts));
    }

    /// <summary>
    /// Start a session and adopt it. Async since #787: Record and play back
    /// waits for the radio to confirm its recorder before keying. A second
    /// Stop while that answer is pending cancels its right to key. All start
    /// doors share admission until the pending start has finished rollback.
    /// </summary>
    private async Task StartAudioCheckSessionAsync(AudioCheckSession session)
    {
        using var start = _checkStarts.TryBegin();
        if (start == null || _session?.Active == true) return;
        SetStartButtonLabel("Stop Audio Check");
        // The count plays while the session sets up (#835).
        BeginStartCountdown(session.Method);
        try
        {
            if (await session.StartAsync(start))
            {
                _session = session;
                SetStartButtonLabel("Stop Audio Check");
                // Land on the gain — arrows adjust immediately, one Tab reads
                // the live reading, Shift+Tab walks back to Start.
                FocusGain();
            }
        }
        catch (Exception ex)
        {
            JJTrace.Tracing.TraceLine("Audio Check start: " + ex, System.Diagnostics.TraceLevel.Error);
            ScreenReaderOutput.Speak(Lexicon.Get("audio.check.could_not_start"), VerbosityLevel.Critical);
        }
        finally
        {
            EndStartCountdown();
            if (_session?.Active != true) SetStartButtonLabel("Start Audio Check");
        }
    }

    /// <summary>Focus whichever gain applies to the current source.</summary>
    private void FocusGain()
    {
        if (_gain.MicGain.IsVisible && _gain.MicGain.Focus()) return;
        if (_gain.PcLevel.IsVisible && _gain.PcLevel.Focus()) return;
        if (_gain.PcLevelNote.IsVisible) _gain.PcLevelNote.Focus();
    }

    private void SetStartButtonLabel(string label)
    {
        if (_startCheckButton == null) return;
        _startCheckButton.Content = label;
        AutomationProperties.SetName(_startCheckButton, label);
    }

    // DRAFT PROSE (#859): awaiting Noel.
    private static void SayPowerNotReported()
    {
        EarconPlayer.LeaderInvalidTone();
        ScreenReaderOutput.Speak(Lexicon.Get("audio.check.power_not_reported"), VerbosityLevel.Critical, interrupt: true);
    }

    /// <summary>
    /// Session ended (any path) — restore the button label, and if a loopback
    /// arrangement is up, tear it down and say so. Runs on every exit path
    /// because every exit path funnels through the session's End.
    /// </summary>
    /// <remarks>
    /// A teardown does not wait on this task (fix round 3): what the ending puts
    /// back, the Loopback arrangement included, is registered with the radio's
    /// own restore owner, and the teardown waits on that.
    /// </remarks>
    private async Task OnSessionEndedAsync()
    {
        CancelCheckStart();
        UpdateMicReading();
        if (_micReadingBox?.IsVisible == true) _micReadingBox.Focus();
        SetStartButtonLabel("Start Audio Check");
        // A method that left the offer while the check ran comes off now.
        RefreshOfferedMethods();
        if (_iqWasOffAir && _iqRun != null) { await FinishIqAsync(_tearingDown ? "connection-ending" : "operator-stop"); return; }
        // The radio as the check ended: a saved Looped back playback drains
        // before the arrangement comes down (Unified takes, part 4d).
        var endedRig = _rig;
        await DrainEndingTakeAsync(endedRig);
        if (endedRig != null && endedRig.LoopbackArranged)
        {
            try
            {
                // Says only what was really put back (#835, 2026-10-29 item 2):
                // after a disconnect while still transmitting, every restore was
                // abandoned and this still said "settings restored".
                var outcome = await endedRig.EndLoopbackArrangementWithOutcomeAsync();
                ScreenReaderOutput.Speak(outcome.Sentence(),
                    outcome.NotRestored.Count == 0 ? VerbosityLevel.Terse : VerbosityLevel.Critical);
            }
            catch (Exception ex)
            {
                JJTrace.Tracing.TraceLine("Loopback Check restore: " + ex, System.Diagnostics.TraceLevel.Error);
                ScreenReaderOutput.Speak(Lexicon.Get("audio.check.loopback_restore_unconfirmed"),
                    VerbosityLevel.Critical, interrupt: true);
            }
        }
    }

    #endregion

    #region Play last take

    /// <summary>
    /// The slice the last check recorded on. Also tracks the slice chosen for
    /// playback so a second press stops the same buffer.
    /// </summary>
    private SliceRecorderTarget? _radioTakeTarget;
    private SliceRecorderTarget RadioTakeTarget => _radioTakeTarget ?? SliceRecorderTarget.TransmitSlice;

    /// <summary>
    /// What the Play last take button offered when it was last labelled: true
    /// while it read "Stop playing". A press means this, whatever has changed
    /// since (#913). Set only by <see cref="SyncPlayTakeLabel"/>, beside the label.
    /// </summary>
    private bool _playTakeOffersStop;

    /// <summary>What a press of Play last take does.</summary>
    internal enum PlayTakePress { Nothing, Play, Stop }

    /// <summary>
    /// A press does what the button said when it was pressed (#913). A Play
    /// press that finds a take playing, or one on its way, leaves it playing and
    /// starts nothing; a Stop press that finds nothing playing does nothing. A
    /// Play press never becomes a Stop, and a Stop press never becomes a Play.
    /// </summary>
    /// <remarks>
    /// Until #913 the press asked only "is a take playing now?". After Stop the
    /// check's automatic playback starts about 1.4 s later while the button
    /// still read "Play last take", so a press dispatched just after it began
    /// stopped the take 51 ms in (the junk box's harness, 2026-11-09, check 7).
    /// </remarks>
    internal static PlayTakePress DecidePlayTakePress(bool pressedAsStop, bool takePlayingOrOnItsWay) =>
        pressedAsStop
            ? (takePlayingOrOnItsWay ? PlayTakePress.Stop : PlayTakePress.Nothing)
            : (takePlayingOrOnItsWay ? PlayTakePress.Nothing : PlayTakePress.Play);

    /// <summary>
    /// Play the take for the selected method, or stop the one playing, as the
    /// button said when it was pressed (<paramref name="pressedAsStop"/>, #913).
    /// Record yourself chooses a slice buffer; Off the air chooses an IQ take.
    /// The others leave nothing to play, and the button is not shown for them.
    /// </summary>
    private void PlayLastTake(bool pressedAsStop)
    {
        switch (DecidePlayTakePress(pressedAsStop, TakePlayingOrOnItsWay))
        {
            case PlayTakePress.Stop:
                StopTakePlayback();
                return;
            case PlayTakePress.Nothing:
                // The label was behind the state; it catches up, and nothing else changes.
                SyncPlayTakeLabel();
                return;
        }
        if (!AudioCheckMethods.MakesTake(SelectedMethod, SavedPlaybackOffered(SelectedMethod))) return;

        if (RefusePlayWhileTransmitting()) return;

        var selected = SelectTakeForPlayback();
        switch (selected.Choice)
        {
            case TakePlaybackChoice.Slice:
                _radioTakeTarget = selected.RadioTarget;
                _ = PlayRadioTakeAsync();
                return;
            case TakePlaybackChoice.OffAir:
                _ = PlayIqAsync(selected.IqDirectory, 0);
                return;
            case TakePlaybackChoice.Saved:
                _ = PlaySavedTakeAsync(selected.IqDirectory!);
                return;
            default:
                if (selected.Method == AudioCheckListenMethods.Loopback) SayNoSavedTake();
                else if (selected.Method == AudioCheckListenMethods.RecordPlayback) SayNoTake("slice");
                else if (selected.Method == AudioCheckListenMethods.OffAir) SayNoTake("off-air");
                return;
        }
    }

    /// <summary>
    /// Play refuses while the check's session reads transmitting, and says
    /// what to wait for. True when it refused.
    /// </summary>
    /// <remarks>
    /// Ruled by Noel 2026-11-06 17:42 (question C6, task 903). The refusal
    /// stays; the sentence asks whose key is up. Until then it said "Still
    /// transmitting. Stop the check first." whenever the session read
    /// transmitting, which was false over the operator's own lock, a hardware
    /// push to talk line or VOX, and the moment after Stop before the radio
    /// reports receive: none of those is the check.
    /// </remarks>
    internal bool RefusePlayWhileTransmitting()
    {
        string? key = PlayRefusalKey();
        if (key == null) return false;
        ScreenReaderOutput.Speak(Lexicon.Get(key), Radios.Speech.SpeechIntent.Interrupt,
            VerbosityLevel.Critical, subject: Radios.Speech.SpeechSubject.CheckPlayRefused);
        return true;
    }

    /// <summary>
    /// The sentence Play refuses with, or null when it may play: the check's
    /// own key up (<c>AudioCheckSession.OwnKeyUp</c>, the one authority for
    /// that question since part 7j) waits for the check to complete; any
    /// other transmission the session sees waits for the radio to stop.
    /// </summary>
    /// <remarks>
    /// The radio is asked as well as the app (repair 7o, task 903): just after
    /// the app lets go, its cache and the controller read receive while a
    /// hardware push to talk line or VOX still holds the radio's interlock in
    /// transmit, and C6 names exactly those among the cases that wait for the
    /// radio. Only while a session is open, the scope this gate always had.
    /// </remarks>
    internal string? PlayRefusalKey()
    {
        var session = _session;
        if (session == null) return null;
        if (session.EscapeStopsTransmit)
            return session.OwnKeyUp ? "audio.check.play_after_check" : "audio.check.play_after_transmit";
        return session.RadioReportsTransmit ? "audio.check.play_after_transmit" : null;
    }

    private (AudioCheckListenMethods Method, TakePlaybackChoice Choice,
        SliceRecorderTarget? RadioTarget, string? IqDirectory, DateTime? MadeUtc) SelectTakeForPlayback()
    {
        var method = SelectedMethod;
        if (!AudioCheckMethods.MakesTake(method, SavedPlaybackOffered(method)))
            return (method, TakePlaybackChoice.None, null, null, null);
        var (radioTarget, radioTime) = method == AudioCheckListenMethods.RecordPlayback
            ? NewestRadioTake() : (null, null);
        string? iqDirectory = method == AudioCheckListenMethods.OffAir ? ListenbackTakes.NewestDirectory(ListenbackTakes.OffAirOnly) : null;
        DateTime? iqAt = iqDirectory != null && File.Exists(Path.Combine(iqDirectory, "take.txt"))
            ? File.GetLastWriteTimeUtc(Path.Combine(iqDirectory, "take.txt")) : null;
        // A saved playback take is preferred, the radio's slot the fallback
        // (Unified takes, part 4d). Its folder rides in the directory slot.
        string? saved = SavedTakeFor(method);
        var choice = TakePlaybackSelector.Choose(method, radioTarget != null, iqDirectory != null, saved != null);
        DateTime? madeUtc = choice switch
        {
            TakePlaybackChoice.Slice => radioTime,
            TakePlaybackChoice.OffAir => iqAt,
            TakePlaybackChoice.Saved => Radios.Listenback.TakeSession.MadeUtc(saved!),
            _ => null
        };
        return (method, choice, radioTarget, choice == TakePlaybackChoice.Saved ? saved : iqDirectory, madeUtc);
    }

    private (SliceRecorderTarget? Target, DateTime? MadeUtc) NewestRadioTake()
    {
        if (_rig == null) return (null, null);
        SliceRecorderTarget? fallback = null;
        SliceRecorderTarget? newest = null;
        DateTime? newestAt = null;
        for (char letter = 'A'; letter <= 'Z'; letter++)
        {
            var target = SliceRecorderTarget.Letter(letter);
            if (!_rig.SliceHasRecording(target)) continue;
            fallback ??= target;
            if (target == RadioTakeTarget) fallback = target;
            DateTime? made = _rig.SliceTakeTime(target);
            if (made != null && (newestAt == null || made > newestAt))
            { newest = target; newestAt = made; }
        }
        return (newest ?? fallback, newestAt);
    }

    private static void SayNoTake(string kind) => ScreenReaderOutput.Speak(
        "There is no " + kind + " take to play.", Radios.Speech.SpeechIntent.Interrupt,
        VerbosityLevel.Terse);

    /// <summary>
    /// Play the radio's take through the one recorder surface (#787), which
    /// checks the radio's reply and pauses VOX for local playback.
    /// </summary>
    /// <remarks>
    /// <b>The request is the window's from the press, not from the radio's
    /// reply</b> (Track Q2 repair 4, Codex's second re-check of <c>b9afa71f</c>).
    /// It joins <see cref="RadioPlayRequests"/> before it waits for the radio,
    /// so the audition's gate can see it and keep the microphone shut until it
    /// has been answered; it used to become visible only once the radio had
    /// said yes, so a take started inside that wait opened capture first and
    /// the playback, and its sentence, then started inside the take. A start
    /// admitted while it waits makes it void (the same count the renders'
    /// requests use): a void request says nothing, whether the radio played or
    /// refused it, and a playback the radio did start is stopped again, saying
    /// only a stop the radio refuses, before the gate lets the take open.
    /// </remarks>
    private async Task PlayRadioTakeAsync()
    {
        if (_rig == null) return;
        var rig = _rig;
        var target = FixedRecorderTarget(rig, RadioTakeTarget);
        if (_closing || !ReferenceEquals(rig, _rig)) return;
        // The audition's gate (#262): a request made before a take start voids it.
        int asked = Volatile.Read(ref _auditionPlaybackGeneration);
        var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (RadioPlayRequests) RadioPlayRequests.Add(answered.Task);
        var start = BeginTakeStart();
        try
        {
            RecorderControls.Observe(rig);
            RecorderControls.PlayStartClick();
            bool underTune = TuneDoors.Up(rig);
            var outcome = await rig.StartSlicePlayAsync(target);
            // A Stop press while it was on its way (#913) stops it, quietly.
            if (outcome.Success && (_closing || !ReferenceEquals(rig, _rig) || start.Cancelled))
            {
                await RecorderControls.ReportStopFailureAsync(rig.StopSlicePlayAsync(target));
                return;
            }
            if (asked != Volatile.Read(ref _auditionPlaybackGeneration))
            {
                // Void: a take start was admitted while the radio answered.
                if (outcome.Success)
                    await RecorderControls.ReportStopFailureAsync(rig.StopSlicePlayAsync(target));
                // One the radio would not stop stays on the list, so the gate
                // asks again and the take stays shut while it plays.
                if (rig.IsSlicePlaying(target)) _checkPlayTargets.Add(target);
                else _checkPlayTargets.Remove(target);
                return;
            }
            if (outcome.Success)
            {
                _checkPlayTargets.Add(target);
                // Said only of a playback still running as it is said (#913).
                if (rig.IsSlicePlaying(target))
                    ScreenReaderOutput.Speak(TuneDoors.ForPlay(Lexicon.Get("audio.check.playing_take"), underTune),
                        Radios.Speech.SpeechIntent.Interrupt, VerbosityLevel.Terse, subject: outcome.Subject);
            }
            else RecorderControls.Speak(outcome);
        }
        finally
        {
            EndTakeStart(start);   // relabels Play last take
            lock (RadioPlayRequests) RadioPlayRequests.Remove(answered.Task);
            answered.TrySetResult();
        }
    }

    /// <summary>
    /// Radio playback requests this window has sent and the radio has not yet
    /// answered, each until <see cref="PlayRadioTakeAsync"/> has finished with
    /// it. Created on first use, so a dialog built without its constructor (the
    /// windowless tests) has one too.
    /// </summary>
    private HashSet<Task> RadioPlayRequests => _radioPlayRequests ??= new();
    private HashSet<Task>? _radioPlayRequests;

    /// <summary>True while a radio playback request of this window's is still waiting for the radio's answer.</summary>
    private bool RadioPlayRequested
    {
        get { lock (RadioPlayRequests) return RadioPlayRequests.Count > 0; }
    }

    /// <summary>
    /// Every radio playback request still waiting is made void and waited for,
    /// until none is left: each then either said no, saying nothing, or was
    /// stopped again, or is on <see cref="_checkPlayTargets"/> as one that
    /// would not stop. The audition's gate, before the microphone opens.
    /// </summary>
    private async Task RadioPlayRequestsAnsweredAsync()
    {
        while (true)
        {
            Task[] waiting;
            lock (RadioPlayRequests) waiting = RadioPlayRequests.ToArray();
            if (waiting.Length == 0) return;
            VoidAuditionPlaybackRequests();
            await Task.WhenAll(waiting);
        }
    }

    /// <summary>
    /// A take this window has asked to play and that is not yet sounding: a
    /// slice playback awaiting the radio's reply, or a local one being prepared
    /// (#913). While it exists the button reads "Stop playing", and a Stop press
    /// cancels it.
    /// </summary>
    private sealed class TakeStart
    {
        public bool Cancelled { get; set; }
    }

    private TakeStart? _takeStart;

    private TakeStart BeginTakeStart()
    {
        var start = new TakeStart();
        _takeStart = start;
        SyncPlayTakeLabel();
        return start;
    }

    private void EndTakeStart(TakeStart start)
    {
        if (ReferenceEquals(_takeStart, start)) _takeStart = null;
        SyncPlayTakeLabel();
    }

    /// <summary>
    /// The one answer to "is a take playing, or on its way?" for Play last take
    /// (#913): a local playback or one being prepared, the check's automatic
    /// playback from the moment Stop commits it, and a slice playback this
    /// window started or that is on the take's slice. The label and the press
    /// both ask this, so they cannot disagree about what a press means.
    /// </summary>
    private bool TakePlayingOrOnItsWay
    {
        get
        {
            if (RecordingPlayer.IsPlaying || _takeStart != null) return true;
            if (_session?.AutoPlaybackOnItsWay == true) return true;
            var rig = _rig;
            if (rig == null) return false;
            if (rig.IsSlicePlaying(RadioTakeTarget)) return true;
            if (_checkPlayTargets != null)
                foreach (var target in _checkPlayTargets)
                    if (rig.IsSlicePlaying(target)) return true;
            return false;
        }
    }

    /// <summary>
    /// <see cref="SyncPlayTakeLabel"/> on this window's thread, whichever thread
    /// asks (#913): the session relabels from its unkey and its end, and a
    /// reference's end reaches the unkey from a continuation. On the window's
    /// thread it runs at once, so a press after the unkey reads the new label;
    /// from elsewhere it is posted ahead of input.
    /// </summary>
    private void RelabelPlayTake()
    {
        var ui = Dispatcher;
        if (ui == null || ui.CheckAccess()) SyncPlayTakeLabel();
        else ui.BeginInvoke(new Action(SyncPlayTakeLabel));
    }

    /// <summary>
    /// A Stop press on Play last take (#913): cancel a take on its way, stop a
    /// local playback, abandon or stop the check's automatic playback, or stop
    /// the slice take playing. Starts nothing.
    /// </summary>
    private void StopTakePlayback()
    {
        bool cancelledAStart = false;
        if (_takeStart != null)
        {
            _takeStart.Cancelled = true;
            _takeStart = null;
            cancelledAStart = true;
        }
        if (RecordingPlayer.IsPlaying) RecordingPlayer.Stop();
        bool sessionHadIt = _session?.AbandonAutoPlayback() == true;
        if (!sessionHadIt && !cancelledAStart && _rig != null && _rig.IsSlicePlaying(RadioTakeTarget))
            _ = StopRadioTakeAsync();
        SyncPlayTakeLabel();
    }

    private async Task StopRadioTakeAsync()
    {
        if (_rig == null) return;
        var target = FixedRecorderTarget(_rig, RadioTakeTarget);
        RecorderControls.Speak(await _rig.StopSlicePlayAsync(target));
        _checkPlayTargets.Remove(target);
        SyncPlayTakeLabel();
    }

    /// <summary>Slice playbacks this window started, so closing it or a fresh Ctrl+Enter stops exactly those.</summary>
    private readonly HashSet<SliceRecorderTarget> _checkPlayTargets = new();

    private static SliceRecorderTarget FixedRecorderTarget(FlexBase rig, SliceRecorderTarget target)
    {
        string letter = rig.SliceRecorderLetter(target);
        return letter.Length > 0 ? SliceRecorderTarget.Letter(letter[0]) : target;
    }

    /// <summary>True while audio this window started is sounding, the same list <see cref="StopCheckPlayback"/> stops.</summary>
    private bool CheckPlaybackRunning
    {
        get
        {
            // A take on its way from a Play press counts (#913): Ctrl+Enter then
            // stops it rather than starting a check it would sound over.
            if (RecordingPlayer.IsPlaying || _toneMonitorSounding || _takeStart != null) return true;
            if (_rig == null) return false;
            foreach (var target in _checkPlayTargets)
                if (_rig.IsSlicePlaying(target)) return true;
            return false;
        }
    }

    /// <summary>Stop the audio this window started before another Ctrl+Enter can start a check.</summary>
    private bool StopCheckPlayback()
    {
        bool stopped = false;
        if (_takeStart != null)
        {
            // A take on its way (#913) is cancelled, and stops itself if it sounds.
            _takeStart.Cancelled = true;
            _takeStart = null;
            stopped = true;
        }
        if (RecordingPlayer.IsPlaying)
        {
            RecordingPlayer.Stop();
            stopped = true;
        }
        if (_checkPlayTargets.Count > 0 && _rig != null)
        {
            var targets = new List<SliceRecorderTarget>(_checkPlayTargets);
            _checkPlayTargets.Clear();
            // Nothing takes a Record yourself take off this list when it plays
            // to its end. So only one still playing counts as stopped: a take
            // that had finished used to swallow the next Ctrl+Enter whole, with
            // nothing started and nothing said.
            foreach (var target in targets)
            {
                if (!_rig.IsSlicePlaying(target)) continue;
                _ = RecorderControls.ReportStopFailureAsync(_rig.StopSlicePlayAsync(target));
                stopped = true;
            }
        }
        if (_toneMonitorSounding)
        {
            EarconPlayer.StopTxToneMonitor();
            _toneMonitorSounding = false;
            stopped = true;
        }
        return stopped;
    }

    /// <summary>
    /// Local playback started or stopped. Relabel on the UI thread — the player
    /// raises this from whatever thread noticed, including the audio thread at
    /// end of file.
    /// </summary>
    private void OnTakePlaybackStateChanged()
    {
        Dispatcher.BeginInvoke(new Action(SyncPlayTakeLabel));
    }

    /// <summary>
    /// Make the button say what pressing it will do, and show it only when the
    /// method makes takes AND a take exists to play (13:57: results appear only
    /// once a take exists). A button that says "Play last take" while a take is
    /// playing would be a control describing something other than what it does.
    /// </summary>
    /// <remarks>
    /// "Playing" includes a take on its way (#913): from the moment Stop commits
    /// the check's automatic playback, and from a press until the take sounds.
    /// <see cref="_playTakeOffersStop"/> is set here, beside the label, so a
    /// press reads what the operator was shown.
    /// </remarks>
    private void SyncPlayTakeLabel()
    {
        bool playing = TakePlayingOrOnItsWay;
        _playTakeOffersStop = playing;
        if (_playTakeButton == null) return;
        var selected = SelectTakeForPlayback();
        bool available = AudioCheckMethods.MakesTake(SelectedMethod, SavedPlaybackOffered(SelectedMethod))
            && (playing || selected.Choice != TakePlaybackChoice.None);
        if (!available && _playTakeButton.IsKeyboardFocusWithin) _startCheckButton?.Focus();
        _playTakeButton.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        SyncResultsSection();
        if (!available) return;
        string label = playing ? "Stop playing" : TakePlaybackSelector.PlayLabel(selected.MadeUtc, DateTime.Now);
        if ((_playTakeButton.Content as string) == label &&
            AutomationProperties.GetName(_playTakeButton) == label) return;
        _playTakeButton.Content = label;
        AutomationProperties.SetName(_playTakeButton, label);
    }

    /// <summary>The Results section is shown only while something in it is.</summary>
    private void SyncResultsSection()
    {
        if (_resultsSection?.Content is not Panel panel) return;
        bool any = panel.Children.OfType<UIElement>().Any(c => c.Visibility == Visibility.Visible);
        _resultsSection.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Stop following the player, and stop any playback this window started.
    /// A closed window must not go on relabelling a button that is gone, and a
    /// take must not outlive the window that played it.
    /// </summary>
    private void DetachTakePlayback()
    {
        CloseListenback();
        RecordingPlayer.StateChanged -= OnTakePlaybackStateChanged;
        StopCheckPlayback();
    }

    /// <summary>
    /// Refresh the reading: live recent-peak while transmitting, the whole
    /// transmit's peak after unkey, honest wording before any transmit, and
    /// since #835 Off the air's measurements underneath, in the same shape.
    /// Text only, assigned only on change: the name was set once and there is
    /// no live region, so a value moving twice a second never floods NVDA.
    /// </summary>
    private void UpdateMicReading()
    {
        if (_micReadingBox == null) return;
        // The computer microphone method's reading is its own words, not the
        // radio's mic meter, which knows nothing about a check that keyed nothing.
        if (ShowingComputerMicReading()) return;
        if (ShowingAuditionReading()) return;
        // The live radio (#1043 F1): a departed radio's meter is not read.
        var rig = LiveRig;
        string text;
        if (rig == null)
        {
            text = "Mic audio: no radio connected";
            // An off-air take still finishing on a departed radio keeps its
            // measurements beside its status line.
            if (RigHasDeparted && SelectedMethod == AudioCheckListenMethods.OffAir && _offAirReading.Length > 0
                && OffAirTakeKeepsItsLines(_offAirReadingAfterDeparture))
                text += Environment.NewLine + _offAirReading;
        }
        else
        {
            float recent = rig.ScMicRecentDb;
            float max = rig.ScMicMaxDb;
            if (rig.Transmit && recent > -140f)
                text = MicAudioReport.Compose(rig, "Mic audio now:", recent, live: true);
            else if (max > -140f)
                text = MicAudioReport.Compose(rig, "Mic audio last transmit:", max, live: false);
            else
                text = "Mic audio: transmit to measure";
            if (!rig.Transmit && _lastAudioCheckSource != null)
                text += Environment.NewLine + "Source: " + _lastAudioCheckSource;
            if (!rig.Transmit && SelectedMethod == AudioCheckListenMethods.OffAir && _offAirReading.Length > 0)
                text += Environment.NewLine + _offAirReading;
        }
        if (_micReadingBox.Text != text)
            _micReadingBox.Text = text;
    }

    #endregion

    #region Audio Check Session engine

    /// <summary>
    /// One "hear yourself" session: key the transmitter through the PTT
    /// safety controller, hold the adjust-and-listen loop open, and restore
    /// every state the session changed on the way out — unconditionally, on
    /// every exit path (Escape, Stop button, timeout, hard kill, ALC
    /// release, dialog close, radio disconnect).
    ///
    /// Safety architecture: the controller owns ALL keying and safety timers
    /// (warning ladder, license lockout, 15-minute hard kill). This class
    /// adds only session bookkeeping on a 1-second watcher: spoken elapsed
    /// reminders, the record/auto-play flow, state restoration, and the
    /// still-transmitting honesty check. This session alone stops a recording
    /// check (Record yourself, Loopback) at the radio's two-minute buffer limit.
    /// </summary>
    private sealed partial class AudioCheckSession
    {
        private enum Phase { Idle, Keyed, AwaitPlayback, PlayingBack, Done }

        private readonly CheckYourAudioDialog _owner;
        private readonly PttSafetyController _ptt;
        private readonly AudioCheckListenMethods _method;
        private readonly AudioCheckPowerModes _powerMode;
        private readonly int _lowPowerWatts;
        private readonly bool _loopback;
        private readonly DispatcherTimer _watcher;

        private Phase _phase = Phase.Idle;

        /// <summary>
        /// When the check keyed, on <see cref="KeyedClockMs"/> (#1271, repair
        /// round 2). It was <see cref="DateTime.UtcNow"/>, which counts sleep
        /// but which the operator or the time service can set back, stretching
        /// a recording check's two-minute stop.
        /// </summary>
        private long _keyedAtMs;

        /// <summary>
        /// The clock the check's own limits read: a recording check's stop at
        /// <see cref="FlexBase.SliceRecordBufferSeconds"/> and its minute
        /// reminders. Monotonic and counting time asleep, so the watcher's
        /// first tick after a wake ends a recording check that slept past its
        /// stop. Replaced by tests.
        /// </summary>
        internal static Func<long> KeyedClockMs { get; set; } = SleepInclusiveClock.NowMs;

        /// <summary>How long the check has been keyed, in seconds, by <see cref="KeyedClockMs"/>.</summary>
        private double KeyedSeconds => (KeyedClockMs() - _keyedAtMs) / 1000.0;

        /// <summary>
        /// The transmission this check keyed, taken the moment it keyed: the
        /// controller, its count of keyings, the connection (round five repair
        /// 2, 7i-2). The same identity a reference's tail plans with
        /// (<see cref="ReferenceKeying"/>), asked the same way.
        /// </summary>
        private ReferenceKeying? _ownKeying;

        /// <summary>
        /// True while the controller still transmits the key this check made:
        /// transmitting, the same controller, no keying since, on the same
        /// connection. <b>The one answer to "is the check's key up"</b> (part
        /// 7j): the watcher, the stop, the close, the reference's end and its
        /// holder all ask this, and nothing in the session asks "is the
        /// controller transmitting" to mean the check's key.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>"The controller is transmitting" is not the same question</b>
        /// (round five repair 2, 7i-2). The watcher samples once a second, so
        /// an operator who unlocks the check's key and locks again between two
        /// ticks left it reading the new key as the check's own: the elapsed
        /// minutes went on, and a recording check's two-minute limit then
        /// ended the operator's transmission ("Check stopped at the
        /// recorder's two-minute limit").
        /// </para>
        /// <para>
        /// Round five repair 3 (7j) found the same question asked the old way
        /// by every other consumer: the stop, the close and a radio change,
        /// which then ended the operator's new key; and the reference's holder,
        /// which took a key made before its end poll for the check's own. They
        /// all ask this now. The controller's own speech and its warning ladder
        /// ask the controller's record of the same keying, because the
        /// controller cannot see the session (<c>PttSafetyController.AudioCheckNarration</c>).
        /// </para>
        /// </remarks>
        private bool OwnKeyHeld => _ptt.IsTransmitting && _ownKeying?.StillCurrent(_changedRig, _ptt) == true;
        private int _lastMinuteSpoken;
        private bool _noKeyWarned;
        private bool _hardwareWarned;
        private int _postUnkeyTicks;
        private int _awaitPlaybackTicks;
        private int _playingBackTicks;
        private bool _sawPlaying;

        // Record and play back rides the one recorder surface (#787). The
        // slice is fixed at the start by its LETTER, so a slice change during
        // the check still stops and plays the slice that recorded. The Loopback
        // method records its listening slice, which the radio layer resolves by
        // the slice object it created, not by letter.
        private SliceRecorderTarget _recorderTarget = SliceRecorderTarget.TransmitSlice;
        private Task<RecorderOutcome>? _recordStop;
        private Task<RecorderOutcome>? _playStart;

        // State the session changed and must restore.
        // What this check changed, each registered with the radio's own
        // restore owner (FlexBase.CheckRestorations, fix round 3) and held
        // there until the check releases it at unkey. The owner, not this
        // session, carries out the restores, so they survive the session and
        // the window, and it runs each only while the radio reports receive.
        private readonly List<CheckRestorations.Entry> _restores = new();

        public bool Active { get; private set; }
        public bool IsLoopback => _loopback;
        /// <summary>The method this session runs; its countdown names it (#835).</summary>
        public AudioCheckListenMethods Method => _method;

        /// <summary>True for the methods that record while keyed and play back after.</summary>
        private bool Records => _method == AudioCheckListenMethods.RecordPlayback
            || _method == AudioCheckListenMethods.Loopback;

        /// <summary>
        /// True while Escape must unkey rather than close the dialog. Covers
        /// the hardware-keying edge: if a hardware PTT line holds the rig in
        /// TX after software unkey, Escape keeps warning instead of closing.
        /// </summary>
        public bool EscapeStopsTransmit =>
            Active && (_ptt.IsTransmitting || Rig?.Transmit == true);

        /// <summary>
        /// True while the session is open and its radio's own word is that it
        /// is transmitting (<see cref="FlexBase.RadioReportsTransmitNow"/>):
        /// the interlock, which a hardware push to talk line or VOX holds after
        /// the app's cache has fallen. Play asks it (repair 7o, task 903).
        /// </summary>
        public bool RadioReportsTransmit =>
            Active && Rig?.RadioReportsTransmitNow == true;

        /// <summary>
        /// The radio this check changed, held for the life of the session, so
        /// its restoration reaches THAT radio even after the window has let go
        /// of it (fix round 1). Until then the session read the window's
        /// current radio, which <c>SetRig(null)</c> had already cleared, and the
        /// restore was skipped on every disconnect.
        /// </summary>
        private readonly FlexBase _changedRig;

        /// <summary>The session's radio while the window still has it; null once the window has moved on, which the watcher reads as the radio gone.</summary>
        private FlexBase? Rig => ReferenceEquals(_owner._rig, _changedRig) ? _changedRig : null;

        public AudioCheckSession(CheckYourAudioDialog owner, FlexBase rig,
            PttSafetyController ptt, AudioCheckListenMethods method,
            AudioCheckPowerModes powerMode, int lowPowerWatts,
            bool loopback = false)
        {
            _owner = owner;
            _changedRig = rig;
            _ptt = ptt;
            _method = method;
            _powerMode = powerMode;
            _lowPowerWatts = Math.Clamp(lowPowerWatts, 1, 100);
            _loopback = loopback;
            _watcher = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _watcher.Tick += Watcher_Tick;
        }

        /// <summary>
        /// Start the check. Returns false (with everything restored and a
        /// spoken explanation) when keying did not happen.
        /// </summary>
        public async Task<bool> StartAsync(AudioCheckStartGate.Lease start)
        {
            var rig = Rig;
            if (rig == null || !start.IsCurrent || _owner._iqClosing || _ptt.IsTransmitting || rig.Transmit) return false;

            // The countdown (#835, Noel 21:35). The arrangement before this
            // call (Loopback's, the off-air take's) ran while it counted, and
            // reaching here confirms it: a slow one has held the last beat. The
            // rest of the setup waits for the count to END, on purpose: a
            // recorder armed now would record the whole count's worth of
            // receiver noise ahead of the operator, and the dummy load and
            // monitor below are instant. A count called off (Escape, Stop, the
            // window closing) returns false with nothing here changed; the
            // caller takes its arrangement down as it does for a refused key.
            if (!await _owner.CountdownLetsKeyAsync()) return false;
            if (!start.IsCurrent || _owner._iqClosing || !ReferenceEquals(rig, Rig)) return false;
            if (_ptt.IsTransmitting || rig.Transmit)
            {
                // Keyed by something else while it counted: say so, rather than
                // end a count on nothing.
                ScreenReaderOutput.Speak(Lexicon.Get("audio.already_transmitting"),
                    VerbosityLevel.Critical, interrupt: true);
                return false;
            }
            // A tune or ATU cycle that came up during the count (#860). rig.Transmit
            // above does not cover a request still on its way.
            if (TuneDoors.Up(rig))
            {
                TuneDoors.RefuseStart();
                return false;
            }
            // Another station took the transmitter during the count (#910).
            // The controller leaves a check's own key to this start path, so
            // it is asked here, after the count and before the recorder arms.
            if (_ptt.RefuseWhileAnotherStationTransmits("Check your audio, after its count")) return false;
            // The door asked before the count; a reconnect can have happened
            // since, and nothing below may treat this power as a reading until
            // the radio has given one (#859). Before the recorder arms, so a
            // refused start has changed nothing.
            if (!_loopback && !rig.CheckPowersReported)
            {
                SayPowerNotReported();
                return false;
            }

            // Loopback mode: the arrangement (FlexBase) already owns power
            // (1 W), monitor (off), antennas and full duplex — the session
            // must not double-manage them.
            bool recorderAlreadyRunning = false;

            // A recording check arms the radio's recorder FIRST, through the one
            // reply-checked surface (#787), and waits for the radio to say yes. A
            // recorder that did not start would make a take with nothing to
            // play, so the check refuses before anything is changed or keyed.
            if (Records)
            {
                if (_method == AudioCheckListenMethods.Loopback)
                    _recorderTarget = SliceRecorderTarget.LoopbackEars;
                else
                {
                    string letter = rig.SliceRecorderLetter(SliceRecorderTarget.TransmitSlice);
                    if (letter.Length > 0) _recorderTarget = SliceRecorderTarget.Letter(letter[0]);
                }
                var armed = await rig.StartSliceRecordAsync(_recorderTarget);
                if (!armed.Success)
                {
                    if (start.IsCurrent && !_owner._iqClosing && ReferenceEquals(rig, Rig))
                        RecorderControls.Speak(armed);
                    return false;
                }
                // Never blind-toggle a recorder that is already running: a
                // live re-arm race once nearly wiped an operator's takes.
                recorderAlreadyRunning = armed.AlreadyInState;
                if (!start.IsCurrent || _owner._iqClosing || !ReferenceEquals(rig, Rig) || _ptt.IsTransmitting || rig.Transmit)
                {
                    // The dialog closed, the radio changed, or something else
                    // keyed while the radio was answering. Put the recorder back.
                    if (!recorderAlreadyRunning) await RecorderControls.ReportStopFailureAsync(rig.StopSliceRecordAsync(_recorderTarget));
                    if (_ptt.IsTransmitting)
                        ScreenReaderOutput.Speak(Lexicon.Get("audio.already_transmitting"),
                            VerbosityLevel.Critical, interrupt: true);
                    return false;
                }
                // Unified takes, part 4b: the take's facts as the radio
                // records; nothing is on disk until the playback (SaveTakes.cs).
                AdmitTake(rig);
            }
            bool capChangesNothing = false;
            int capUnchangedPower = 0;
            // The radio's answer to the power write below (#1444): nothing keys
            // until it has accepted it. Null when the check writes no power.
            Task<CheckPowerWriteAnswer>? powerAnswer = null;
            // That power, held until the key goes out (#1444, repair round two):
            // the key is written only while it still governs it. Loopback and the
            // off-air take hold their arrangement's 1 W the same way.
            CheckPowerClaim? powerClaim = _loopback ? rig.LoopbackPowerClaim : null;
            if (!_loopback)
            {
                // Power handling BEFORE keying, decided by one rule
                // (AudioCheckPowerRule, #859). Dummy load (the default, and
                // ALWAYS for Test your microphone) rides FlexBase.DummyLoadMode:
                // it zeroes transmit and tune power and restores both on
                // disable. If the operator engaged dummy load themselves, we
                // leave it theirs: the check neither re-engages nor releases it.
                // Low power is a CAP: it only ever lowers power, and it cannot
                // override an active dummy load. On a radio that cannot run at
                // zero the check instead writes that radio's floor, raising if
                // it has to; the rule says when, and Test your microphone alone
                // still rides the dummy load there (RadioPowerFloor.IsZeroWattException).
                int currentPower = rig.XmitPower;
                bool theirDummyLoad = rig.DummyLoadMode;
                // What a setting means on this radio (#1444, repair round four):
                // an Aurora's 0 to 100 is a percentage of 500 W, so every watt
                // below is turned into settings through this one scale.
                var scale = rig.CurrentPowerScale();
                var power = AudioCheckPowerRule.Plan(rig.RadioModel, _method, _powerMode, _lowPowerWatts,
                    currentPower, theirDummyLoad, scale);
                // What this check promises to key at (#1444, repair round three):
                // zero, the floor, or at or under the cap, in watts at the antenna
                // connector. Never read from the app. And the radio's settings
                // that keep it (repair round four).
                var promise = AudioCheckPowerRule.Promise(rig.RadioModel, _method, _powerMode, _lowPowerWatts);
                var promisedSettings = AudioCheckPowerRule.Settings(promise, scale);
                // A level above the radio's power changes nothing, and that is
                // said once the check is on the air (#567), in watts.
                capChangesNothing = AudioCheckPowerRule.CapLeavesPowerUnchanged(rig.RadioModel, _method,
                    _powerMode, _lowPowerWatts, currentPower, theirDummyLoad, scale);
                if (capChangesNothing) capUnchangedPower = (int)Math.Round(scale.WattsAt(currentPower));
                JJTrace.Tracing.TraceLine("AudioCheck: power " + _powerMode + " on " + rig.RadioModel + " (" + scale.Source
                    + "), at setting " + currentPower + (theirDummyLoad ? " in dummy load" : "") + ": " + power
                    + "; promise " + promise + " is " + promisedSettings,
                    System.Diagnostics.TraceLevel.Info);
                // A promise this radio cannot keep is refused before anything is
                // written (#1444, repair round four): a Low power level under an
                // Aurora's 5 W step would have to become no power at all.
                // WORDS ITEM for Codex (#1444): round one's stopgap again; the
                // true sentence says the level is under this radio's smallest step.
                if (AudioCheckPowerRule.Unkeepable(rig.RadioModel, _method, _powerMode, _lowPowerWatts,
                        currentPower, theirDummyLoad, scale) is { } unkeepable)
                {
                    JJTrace.Tracing.TraceLine("AudioCheck: nothing written and nothing keyed: " + unkeepable,
                        System.Diagnostics.TraceLevel.Warning);
                    RestoreWhenReceiving(rig);
                    if (Records && !recorderAlreadyRunning)
                        await RecorderControls.ReportStopFailureAsync(rig.StopSliceRecordAsync(_recorderTarget));
                    if (start.IsCurrent && !_owner._iqClosing && ReferenceEquals(rig, Rig))
                        ScreenReaderOutput.Speak(Lexicon.Get("audio.check.could_not_start"),
                            VerbosityLevel.Critical);
                    return false;
                }
                if (power.Act == AudioCheckPowerAct.EngageDummyLoad)
                {
                    // The powers the dummy load will put back, kept here too:
                    // a restore whose queued writes meet a keyed radio runs
                    // again at receive (fix round 4), and by then the dummy
                    // load is already released, so the retry writes them.
                    int rf = rig.XmitPower, tune = rig.TunePower;
                    bool released = false;
                    // Written with each power's reply (#1444); awaited below,
                    // once the put-back is registered.
                    powerAnswer = rig.CheckPowerWriteAcceptedAsync("audio check: dummy load", () =>
                    {
                        using (rig.ZeroWattException(_method))
                            rig.DummyLoadMode = true;
                    });
                    // Releasing the dummy load restores transmit AND tune power.
                    Remember(rig, "audio check: dummy load", () =>
                    {
                        if (!released)
                        {
                            // An operator who released it during the check
                            // has had both powers back already.
                            if (!rig.DummyLoadMode) return;
                            released = true;
                            rig.DummyLoadMode = false;
                            return;
                        }
                        using (rig.AppInitiatedSettingChanges())
                        {
                            rig.XmitPower = rf;
                            rig.TunePower = tune;
                        }
                    }, CheckPutBack.Power(rf, 0), CheckPutBack.Tune(tune, 0));
                }
                else if (power.Act == AudioCheckPowerAct.SetPower)
                {
                    int saved = currentPower, checkPower = power.Watts;
                    // The write is the check's own mechanical act, not an
                    // operator settings change (#225). Same for the restores.
                    // Written with its reply (#1444); awaited below.
                    powerAnswer = rig.CheckPowerWriteAcceptedAsync("audio check: power", () =>
                    {
                        using (rig.AppInitiatedSettingChanges())
                            rig.XmitPower = checkPower;
                    });
                    Remember(rig, "audio check: power", () =>
                    {
                        // An operator who released their own dummy load during
                        // the check has had their power back already, and the
                        // zero saved here is not theirs any more.
                        if (theirDummyLoad && !rig.DummyLoadMode) return;
                        using (rig.AppInitiatedSettingChanges()) rig.XmitPower = saved;
                    }, CheckPutBack.Power(saved, checkPower));
                }
                else
                {
                    // Nothing to change by the rule (#1444, repair round two). The
                    // rule judged the app's reading, and a reading is not the radio's
                    // word: the operator's own Dummy Load, the power under a cap, or a
                    // floor already met may be a value the radio refused (FlexLib
                    // caches a setter's value before the radio answers). So the power
                    // the check will key at is asserted again, with its reply, and
                    // must be accepted like any other.
                    //
                    // The PROMISED power, never "whatever the app reads now"
                    // (repair round three): under the operator's own Dummy Load
                    // whose zero the radio refused, the radio's report of 50 makes
                    // the reading 50, and asserting that keyed Test your microphone
                    // at 50. Under a Dummy Load it is the promise's lowest (zero, or
                    // the floor); otherwise the reading, which the plan has already
                    // found inside the promise. Nothing is put back: the operator's
                    // Dummy Load stays theirs (never released, never re-engaged), and
                    // its zero is what it already asks of the radio. Refused, the
                    // radio is as it was and nothing keys.
                    int asserted = AudioCheckPowerRule.ReassertSetting(promisedSettings, currentPower, theirDummyLoad);
                    // Under the operator's own Dummy Load a refused zero is asked
                    // once more (#1444, repair round six, S4), only while this
                    // start, this radio and its connection stand, the Dummy Load
                    // is still on, and nothing has changed a power since; never
                    // more than once, and nothing is put back either way.
                    powerAnswer = theirDummyLoad && asserted == 0
                        ? rig.CheckZeroUnderOperatorsDummyLoadAsync("audio check: power as it stands",
                            () => start.IsCurrent && !_owner._iqClosing && ReferenceEquals(rig, Rig))
                        : rig.CheckPowerWriteAcceptedAsync("audio check: power as it stands", () =>
                        {
                            using (rig.AppInitiatedSettingChanges())
                                rig.XmitPower = asserted;
                        });
                }
                // The take's header says the power the check commanded (not a
                // power the radio acknowledged; round five repair, 7h-4), not the
                // power before this block (Unified takes, round five, 7f).
                _take?.NoteCheckPower(_powerMode, power, currentPower, theirDummyLoad);

                // Nothing keys until the radio has ACCEPTED that power (#1444).
                // Test your microphone promises nothing goes on the air, and the
                // power caps of the other methods promise a ceiling; FlexLib's
                // setters cache before the radio answers, so a power the radio
                // refused used to key at the power it still had. Refused, not
                // answered in time, or the link fell while waiting: everything
                // this check changed is put back exactly as a refused key puts
                // it back, and nothing is keyed. Awaited, never blocked on.
                var answer = powerAnswer == null ? default : await powerAnswer;
                powerClaim = answer.Claim;
                // Accepted is not enough (repair round three): the power the radio
                // accepted must keep this check's promise, or nothing keys on it.
                string? promiseBroken = powerAnswer != null && answer.Accepted
                    ? rig.CheckPowerKeepsPromise(powerClaim, promise)
                    : null;
                if (powerAnswer != null && (!answer.Accepted || promiseBroken != null))
                {
                    if (promiseBroken != null)
                        JJTrace.Tracing.TraceLine("AudioCheck: the power the radio accepted does not keep the check's promise of "
                            + promise + ", so nothing keys: " + promiseBroken, System.Diagnostics.TraceLevel.Warning);
                    rig.ReleaseCheckPowerClaim(powerClaim);
                    powerClaim = null;
                    RestoreWhenReceiving(rig);
                    if (Records && !recorderAlreadyRunning)
                        await RecorderControls.ReportStopFailureAsync(rig.StopSliceRecordAsync(_recorderTarget));
                    // Said only while this start is still the window's, as the
                    // recorder's refusal above: a closed window or another radio
                    // has nobody here to tell. No other reason has been said for
                    // this refusal, so #1023 item 2 does not apply.
                    // WORDS ITEM for Codex (#1444): a stopgap. It is true but
                    // vague; the sentence should say the radio did not take the
                    // check's power, so nothing was keyed.
                    // WORDS ITEM for Codex (#1444, repair round six, S4): when
                    // answer.RadioReportsPowerUnderDummyLoad is set, a second line
                    // belongs after this one, saying the Dummy Load is on but the
                    // radio reports power above zero. Its reason is traced by the
                    // rig; no lexicon key exists for it yet.
                    if (start.IsCurrent && !_owner._iqClosing && ReferenceEquals(rig, Rig))
                        ScreenReaderOutput.Speak(Lexicon.Get("audio.check.could_not_start"),
                            VerbosityLevel.Critical);
                    return false;
                }

                if (_method == AudioCheckListenMethods.Monitor &&
                    rig.Monitor != FlexBase.OffOnValues.on)
                {
                    rig.Monitor = FlexBase.OffOnValues.on;
                    Remember(rig, "audio check: monitor", () => rig.Monitor = FlexBase.OffOnValues.off,
                        CheckPutBack.MonitorOn(false, true));
                }
            }

            // Key through the controller. Its own key-down announcement fires
            // first. Key-down is never silent even if this class faults.
            if (_method == AudioCheckListenMethods.OffAir) _owner._iqRun?.OwnKeying(true);
            if (_method == AudioCheckListenMethods.OffAir)
                ScreenReaderOutput.Supersede("audio.iq.preparing", "off-air take ready to start");
            _ptt.AudioCheckNarration = true;
            _ptt.PlannedStopSeconds = Records ? FlexBase.SliceRecordBufferSeconds : null;
            bool placeChanged = false;
            string? placeRefusal = null;
            string? powerNotHeld = null;
            bool admitted = start.TryRun(() =>
            {
                // And the link it set up on must still be up (#596, Codex's
                // check, B2): a start that outlived a dropped connection keys
                // nothing, whatever came back.
                if (_owner._iqClosing || !ReferenceEquals(rig, Rig) || _ptt.IsTransmitting || rig.Transmit
                    || rig.TeardownInProgress || !rig.IsConnected)
                    return false;
                // And the power the radio accepted for this check still governs
                // the key (#1444, repair round two): nothing has written or
                // reported another transmit power since, and the radio and its
                // command connection are the ones that accepted it. The queued key
                // asks the same again at its write, after whatever was queued
                // ahead of it has run.
                if (rig.CheckPowerClaimRefusal(powerClaim) is { } notHeld)
                {
                    powerNotHeld = notHeld;
                    return false;
                }
                // And it keys the place it announced, read again now (#863,
                // Codex's check, B2): a slice or frequency changed during the
                // count is refused, never keyed unannounced.
                if (!_owner.StillTheAnnouncedPlace(out placeRefusal))
                {
                    placeChanged = true;
                    return false;
                }
                using (rig.KeyBoundToPowerClaim(powerClaim))
                    _ptt.KeyForCheck();
                return true;
            });
            // Taken by the queued key when there was one, which releases it at its
            // write; otherwise released here.
            rig.ReleaseCheckPowerClaim(powerClaim);
            // The key this start asked for, and which keying is the check's (7i-2),
            // both taken now, with nothing awaited since KeyForCheck (repair round
            // three): the key's own answer is waited for below, before anything
            // confirms it.
            var askedKey = admitted ? rig.KeyAskedOnThisThread : null;
            var keyingAtKey = ReferenceKeying.Now(rig, _ptt);
            // The transmit slice notice is committed as keyed only once the key is
            // confirmed below (#1444, repair round four): a withheld key leaves the
            // split's sentence owed, so the next key still says it.
            if (!admitted)
            {
                if (placeChanged) RefuseTransmit(placeRefusal, _owner._transmitSliceNotice);
                _ptt.AudioCheckNarration = false;
                _ptt.PlannedStopSeconds = null;
                if (_method == AudioCheckListenMethods.OffAir) _owner._iqRun?.OwnKeying(false);
                RestoreWhenReceiving(rig);
                if (Records && !recorderAlreadyRunning)
                    await RecorderControls.ReportStopFailureAsync(rig.StopSliceRecordAsync(_recorderTarget));
                // The accepted power no longer governs the key: refused as a power
                // the radio did not take is (#1444), with the same stopgap.
                // WORDS ITEM for Codex (#1444), as above.
                if (powerNotHeld != null && start.IsCurrent && !_owner._iqClosing && ReferenceEquals(rig, Rig))
                    ScreenReaderOutput.Speak(Lexicon.Get("audio.check.could_not_start"),
                        VerbosityLevel.Critical);
                return false;
            }
            if (_ptt.IsTransmitting)
            {
                // The key is asked its power claim again at the bytes (#1444,
                // repair round three), under the transport's write gate, and a key
                // withheld there must never be confirmed: no "Transmitting", the
                // check's lock let go, and the start ended as a refusal, put back
                // with nothing keyed. Awaited, never blocked on; the queued key's
                // own record answers within one pass of the command loop.
                bool keyWritten = await rig.OwnKeyWrittenAsync(askedKey);
                // Written is not transmitting (#1444, repair round five; #1419,
                // ruled 2026-12-16): the radio must answer the key with 0 and
                // report TRANSMITTING for it, within a bound, or the check
                // refuses below, its OFF forced, and never says "Transmitting".
                bool keyConfirmed = keyWritten && await rig.OwnKeyConfirmedAsync(askedKey);
                bool startGone = !start.IsCurrent || _owner._iqClosing || !ReferenceEquals(rig, Rig);
                // The wait is an await, so the keying is asked again: one the
                // check did not make since is never confirmed as the check's.
                bool stillOurs = keyingAtKey.StillCurrent(rig, _ptt);
                if (!keyConfirmed || startGone || !stillOurs)
                {
                    JJTrace.Tracing.TraceLine("AudioCheck: " + (!keyWritten
                            ? "the check's key was not written (withheld at its write, or never sent), so nothing is confirmed"
                            : !keyConfirmed
                            ? "the radio refused the check's key or did not report transmitting for it, so nothing is confirmed and the key is let go"
                            : startGone ? "the start was ended while its key went out; the check's key is let go"
                            : "the check's keying ended while its key went out; nothing is confirmed"),
                        System.Diagnostics.TraceLevel.Warning);
                    // Only the check's own keying is let go, quietly (its
                    // narration is still on): a key the operator made since is
                    // theirs, and a controller that keys another radio now is
                    // not this check's to unkey (#1444, repair round four).
                    if (stillOurs && _ptt.KeysRadio(rig)) _ptt.EscapeUnlock();
                    // The controller's check settings and the take's keying mark
                    // are shared with whatever keys through that controller now
                    // (repair round four): cleared only while the keying is still
                    // this check's (repair round five, Codex's eighth recheck).
                    // A start that is still the window's is not enough: a lock
                    // made during the wait owns them now, whoever's start this is.
                    if (stillOurs)
                    {
                        _ptt.AudioCheckNarration = false;
                        _ptt.PlannedStopSeconds = null;
                        _ptt.SessionTimeoutOverrideSeconds = null;
                        if (_method == AudioCheckListenMethods.OffAir) _owner._iqRun?.OwnKeying(false);
                    }
                    // This session's own put-backs and its own recorder target:
                    // always its own to undo, whoever holds the window now.
                    RestoreWhenReceiving(rig);
                    if (Records && !recorderAlreadyRunning)
                        await RecorderControls.ReportStopFailureAsync(rig.StopSliceRecordAsync(_recorderTarget));
                    // Round one's stopgap sentence, as for a power the radio did
                    // not take (WORDS ITEM for Codex, #1444); nobody to tell when
                    // the start itself has gone.
                    if (!startGone)
                        ScreenReaderOutput.Speak(Lexicon.Get("audio.check.could_not_start"),
                            VerbosityLevel.Critical);
                    return false;
                }
                // Confirmed: the transmit slice notice is committed now.
                _owner.TransmitSliceNoticeKeyed();
            }
            if (!_ptt.IsTransmitting)
            {
                _ptt.AudioCheckNarration = false;
                _ptt.PlannedStopSeconds = null;
                // Refused (license lockout spoke its own warning, or no
                // power). Roll back everything we touched.
                _ptt.SessionTimeoutOverrideSeconds = null;
                RestoreWhenReceiving(rig);
                if (Records && !recorderAlreadyRunning)
                    await RecorderControls.ReportStopFailureAsync(rig.StopSliceRecordAsync(_recorderTarget));
                // The reason was said, or is said now, and "could not start ...
                // the Fix tool" is not added behind it: it cut the callsign
                // sentence 78 ms in and pointed at a tool that refuses for the
                // same reason (#1023 item 2). The state changed during the
                // count, so the two questions are asked again here: a missing
                // callsign was said by the lock key's own gate; another station
                // is said now, since the controller skips it for a check.
                if (ZeroPowerDoors.NoCallsign(rig)) { }
                else if (_ptt.RefuseWhileAnotherStationTransmits("Check your audio, at its key")) { }
                // The radio's own reading refused the key at the press and its
                // reason was said there (#1419, repair round 2).
                else if (_ptt.LastPressRefusedByTheRadio) { }
                else
                    ScreenReaderOutput.Speak(Lexicon.Get("audio.check.could_not_start"),
                        VerbosityLevel.Critical);
                return false;
            }

            _take?.NoteKeyed();
            _owner._lastAudioCheckSource = rig.TxToneEngaged
                ? $"{(int)rig.TxToneFrequency} hertz test tone"
                : rig.TxFilePlaying ? "reference recording" : "microphone";

            // AudioCheckNarration quiets the controller's own key-down line
            // during a check, so this short confirmation is what is heard.
            // Until #835 this method also assembled a longer safety line that
            // nothing has spoken since recorder round 5 (c7c6539b); it is gone.
            // "Transmitting" is a claim (#1419, repair round 3): it waits for the
            // radio's own report of this key, as push to talk's line does, and
            // a key the radio refuses or never answers does not say it. Here
            // that report is already in: the check awaited OwnKeyConfirmedAsync
            // above (#1444, repair round five), which reads the radio's
            // TRANSMITTING for this key on its connection, from our software
            // key and our handle, and a key it did not confirm never reaches
            // this line. So it is said now. Waiting again on the push to talk
            // controller's own watch (SayWhenTheRadioConfirms, lane A) asked the
            // same question a second time, on a timer, after the answer had
            // already come (Sprint 49's merge into main).
            int capWatts = _lowPowerWatts;
            bool sayCap = capChangesNothing;
            int capPower = capUnchangedPower;
            bool SayConfirmation()
            {
                ScreenReaderOutput.Speak("Transmitting", Radios.Speech.SpeechIntent.Queue,
                    VerbosityLevel.Critical);
                // The cap above the radio's power was a silent no-op (#567); it is
                // said here, behind the confirmation, once per check.
                if (sayCap)
                    ScreenReaderOutput.Speak(AudioCheckPowerRule.CapAboveCurrentNotice(capWatts, capPower),
                        Radios.Speech.SpeechIntent.Queue, VerbosityLevel.Critical);
                return true;
            }
            SayConfirmation();

            _keyedAtMs = KeyedClockMs();
            // Which transmission is the check's (7i-2): taken with no await since
            // KeyForCheck, so nothing can have keyed in between (repair round
            // three moved the taking above the wait for the key's own answer).
            _ownKeying = keyingAtKey;
            _phase = Phase.Keyed;
            Active = true;
            _watcher.Start();
            return true;
        }

        /// <summary>
        /// Operator-initiated stop (Escape stage one, Stop button, Ctrl+Enter,
        /// Escape in another window). Unkeys through the controller and
        /// restores session state. The dialog stays open.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>The check's own key</b> stops exactly as ever, through
        /// <see cref="StopOwnKey"/>, which the reference's end calls too.
        /// </para>
        /// <para>
        /// <b>A key that is not the check's</b> (the operator unlocked the
        /// check's key and locked again, between two of its watcher's ticks or
        /// after one) is ended too, like Escape: the press is the operator's
        /// own, their explicit choice, and Escape here with no check running
        /// lets go of the app's key the same way (<c>UnkeyOutsideACheck</c>).
        /// Nothing is said beyond the release's own "Receiving". Ruled by Noel
        /// 2026-11-06 12:26 (night question C4, task 864): until then this path
        /// added "Still transmitting. Stop the check first.", which was false
        /// the moment it was said, because the press had just let the key go.
        /// Only a press comes here; nothing automatic does: the reference's end
        /// and an off-air capture's end call <see cref="StopOwnKey"/>, and a
        /// close or a radio change <see cref="ForceEnd"/>, none of which ends a
        /// key that is not the check's.
        /// </para>
        /// </remarks>
        public void StopCheck(bool escape = false)
        {
            _owner.CancelCheckStart();
            if (!Active) return;
            if (_phase == Phase.Keyed)
            {
                // The check's key, stopped; or its key had already ended and
                // the session is told so. Either way the press is spent, unless
                // a key that is not the check's is up.
                if (StopOwnKey() || !_ptt.IsTransmitting) return;
            }
            if (_ptt.IsTransmitting)
            {
                // Not the check's key: the operator's explicit choice, ended as
                // Escape ends it; the release's "Receiving" is all that is said
                // (ruled 2026-11-06, C4; see remarks).
                _ptt.EscapeUnlock();
            }
            else if (escape && _owner.EscapeOurTune())
            {
                // Escape, with a tune of ours as the transmit (2026-11-02):
                // turned off, or an ATU cycle named. Not the hardware sentence.
            }
            else if (!escape && _owner.OurTuneHolds())
            {
                // The Stop button stops the check, not a tune the operator
                // started on Home; it says what holds the radio instead of
                // blaming a hardware line. Escape is the one that turns it off.
                // DRAFT PROSE (#860): awaiting Noel.
                ScreenReaderOutput.Speak(Lexicon.Get("audio.tune.turn_off_first"),
                    VerbosityLevel.Critical, interrupt: true);
            }
            else if (Rig?.Transmit == true)
            {
                // The app has let go and the radio is still keyed: a hardware
                // line or VOX. Software cannot release it; say so, plainly, in
                // the audio check's ruled words (Noel 2026-11-06 17:40, C5,
                // task 904). The first release already said it once the radio
                // had had its time to report receive; this press asks again.
                ScreenReaderOutput.Speak(
                    PttSafetyController.RadioStillTransmittingSentence(audioCheck: true, ScreenReaderOutput.CurrentVerbosity),
                    Radios.Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical,
                    subject: Radios.Speech.SpeechSubject.RadioStillTransmitting);
            }
            else ForceEnd(null);
        }

        /// <summary>
        /// Stop the check's own key, if it is up: what the Stop button does
        /// while the check is keyed, and what a reference's end and an off-air
        /// capture's end do (part 7j). If the check's key has already ended,
        /// the session is told so (<see cref="KeyEndedElsewhere"/>) and nothing
        /// is unkeyed, whatever else is on the air. True when it stopped the
        /// check's key. Only while keyed.
        /// </summary>
        internal bool StopOwnKey()
        {
            if (!Active || _phase != Phase.Keyed) return false;
            if (!OwnKeyHeld)
            {
                KeyEndedElsewhere();
                return false;
            }
            HandleUnkey(external: false);
            return true;
        }

        /// <summary>
        /// Terminal teardown: dialog closing or radio gone. Unkeys the check's
        /// own key if it is still up, restores what can be restored, stops
        /// playback, ends the session. Safe to call repeatedly.
        /// </summary>
        /// <remarks>
        /// <b>A key that is not the check's is left alone</b> (part 7j). Until
        /// then a close, a radio change or a disconnect while the session still
        /// read keyed ended whatever the controller was transmitting, so an
        /// operator who had unlocked the check's key and locked again between
        /// two ticks lost their transmission when the window closed (Codex,
        /// round five repair 2, B3). A window closing with no check running
        /// never ends the app's key either.
        /// </remarks>
        /// <param name="reason">Said when the session ends, or null.</param>
        /// <param name="connectionEnding">
        /// True when the connection is going (a drop, a disconnect, a radio
        /// switch, the radio gone): the unkey touches only this client's own
        /// carrier, checked as it goes out (#596 N1, repair round 3), the
        /// same release the push-to-talk controller makes at a teardown. A
        /// check ended by its window closing keeps Escape's ordinary unkey.
        /// </param>
        public void ForceEnd(string? reason, bool connectionEnding = false)
        {
            _owner.CancelCheckStart();
            if (!Active)
            {
                _watcher.Stop();
                return;
            }

            // The radio this check changed, whether or not the window still has
            // it: a disconnect is exactly when the restore matters most.
            if (_phase == Phase.Keyed)
            {
                if (OwnKeyHeld)
                {
                    if (_method == AudioCheckListenMethods.OffAir) _owner._iqRun?.OwnKeying(false);
                    // Codex's second re-check, N1: on a drop this ran BEFORE the
                    // controller's own-carrier release and queued the ordinary
                    // xmit 0, which then reached whoever transmits on the
                    // reconnected radio. Every route by which the connection
                    // ends now releases through the one scoped path.
                    if (connectionEnding) _ptt.ReleaseForTeardown();
                    else _ptt.EscapeUnlock();
                }
                // "Transmit off" would be false over the operator's own key.
                if (!_ptt.IsTransmitting)
                    ScreenReaderOutput.Speak(Lexicon.Get("audio.check.transmit_off"), VerbosityLevel.Critical);
                if (Records)
                    _ = RecorderControls.ReportStopFailureAsync(_changedRig.StopSliceRecordAsync(_recorderTarget));
            }
            RestoreWhenReceiving(_changedRig);
            // Only the take THIS check started is stopped; a playback started
            // from Home or a menu on another slice is left alone. The Loopback
            // method's listening slice is still arranged here, so this reaches
            // it; the arrangement comes down after End.
            if (Records)
                _ = RecorderControls.ReportStopFailureAsync(_changedRig.StopSlicePlayAsync(_recorderTarget));
            _take?.StopRequested("check-ended");
            End(reason);
        }

        /// <summary>
        /// True from the unkey of a check that plays back (Record and play back,
        /// Looped back) until its automatic playback has ended or been
        /// abandoned (#913). The playback is committed at the unkey: from then
        /// it starts on its own about a second and a half later, so Play last
        /// take reads "Stop playing" throughout, not only once it sounds.
        /// </summary>
        /// <remarks>
        /// Every way the playback is abandoned ends the session (a Stop press,
        /// Stop or a new Ctrl+Enter, the window closing, the radio going, a
        /// start that failed), and <see cref="End"/> relabels the button.
        /// </remarks>
        internal bool AutoPlaybackOnItsWay =>
            Active && !_playbackAbandoned &&
            ((_phase == Phase.AwaitPlayback && _awaitPlaybackTicks != int.MinValue) || _phase == Phase.PlayingBack);

        /// <summary>Set by a Stop press on Play last take (#913): this check's automatic playback is not wanted.</summary>
        private bool _playbackAbandoned;

        /// <summary>
        /// A Stop press on Play last take while this check's automatic playback
        /// is on its way or playing (#913). Not yet started, or started but not
        /// yet taken up by the watcher: the check ends here, as Stop ends it in
        /// that phase, and the stop it sends waits on the radio's recorder
        /// behind a start already sent, so nothing plays on afterwards and
        /// "Playing your take." is never said. Already playing back (Looped back,
        /// or a saved playback): the playback is stopped as a press stops any
        /// take, and the watcher ends the check once its take has closed.
        /// True when there was such a playback.
        /// </summary>
        internal bool AbandonAutoPlayback()
        {
            if (!AutoPlaybackOnItsWay) return false;
            _playbackAbandoned = true;
            if (_phase == Phase.PlayingBack && Rig is FlexBase rig)
            {
                _ = StopPlayingBackAsync(rig);
                return true;
            }
            ForceEnd(null);
            return true;
        }

        private async Task StopPlayingBackAsync(FlexBase rig)
        {
            _owner._checkPlayTargets.Remove(_recorderTarget);
            RecorderControls.Speak(await rig.StopSlicePlayAsync(_recorderTarget));
            _owner.RelabelPlayTake();
        }

        private void End(string? reason)
        {
            _owner._endingTake = _take;
            _phase = Phase.Done;
            Active = false;
            // Every ending abandons a playback still on its way (#913): the
            // button stops offering to stop it.
            _owner.RelabelPlayTake();
            _watcher.Stop();
            _ptt.SessionTimeoutOverrideSeconds = null;
            _ptt.AudioCheckNarration = false;
            _ptt.PlannedStopSeconds = null;
            if (!string.IsNullOrEmpty(reason))
                ScreenReaderOutput.Speak(reason, VerbosityLevel.Terse);
            _ = _owner.OnSessionEndedAsync();
        }

        /// <summary>
        /// The check's own key has ended without the check ending it, and what
        /// is on the air now, if anything, is not the check's: the watcher's
        /// external unkey, and <see cref="StopOwnKey"/> finding the check's key
        /// gone (a stop, a reference's end, an off-air capture's end; round five
        /// repair 2, 7i-1, and part 7j). Restores come back at receive, and a
        /// recording check stops its recorder and plays back, exactly as after
        /// a timeout; nothing is unkeyed. Only while keyed; safe to call twice.
        /// </summary>
        internal void KeyEndedElsewhere()
        {
            if (Active && _phase == Phase.Keyed) HandleUnkey(external: true);
        }

        /// <summary>
        /// The unkey path every stop flows through: restores power and
        /// monitor, and hands recording checks to the auto-play flow. The
        /// verdict is the reading box's, which every method fills (13:50);
        /// key-up itself is quiet since recorder round 5.
        /// </summary>
        /// <param name="external">
        /// False only from <see cref="StopOwnKey"/>, which has just found the
        /// check's own key up: that key is let go here. True when the key has
        /// ended already, or was ended by the caller (the recorder's limit);
        /// nothing is unkeyed. The question is asked once, by the caller
        /// (part 7j), so there is no second answer here to drift from it.
        /// </param>
        private void HandleUnkey(bool external)
        {
            if (!external)
            {
                if (_method == AudioCheckListenMethods.OffAir) _owner._iqRun?.OwnKeying(false);
                _ptt.EscapeUnlock();
            } // controller speaks its own key-up line

            var rig = Rig;
            if (rig != null)
            {
                // Power, the dummy load and the monitor come back only once the
                // radio says it is receiving (fix round 2). They were restored
                // right here, straight after the SOFTWARE unkey, so a hardware
                // PTT line still holding the radio got the operator's full
                // power the moment the check let go of it.
                RestoreWhenReceiving(rig);
                if (Records)
                {
                    _recordStop = rig.StopSliceRecordAsync(_recorderTarget);
                    if (_method == AudioCheckListenMethods.RecordPlayback)
                        _owner._radioTakeTarget = _recorderTarget;
                }
            }

            _postUnkeyTicks = 0;
            if (Records && rig != null)
            {
                _phase = Phase.AwaitPlayback;
                _awaitPlaybackTicks = 0;
            }
            else
            {
                // Stay alive briefly for the hardware-keying honesty check.
                _phase = Phase.AwaitPlayback; // reuse the post-unkey path
                _awaitPlaybackTicks = int.MinValue; // sentinel: no playback wanted
            }
            // The automatic playback is committed from here (#913): Play last
            // take says "Stop playing" now, not a second and a half from now.
            _owner.RelabelPlayTake();
        }

        private void Watcher_Tick(object? sender, EventArgs e)
        {
            var rig = Rig;
            if (rig == null)
            {
                ForceEnd(Lexicon.Get("audio.check.radio_disconnected"), connectionEnding: true);
                return;
            }

            switch (_phase)
            {
                case Phase.Keyed:
                    TickKeyed(rig);
                    break;
                case Phase.AwaitPlayback:
                    TickPostUnkey(rig);
                    break;
                case Phase.PlayingBack:
                    TickPlayingBack(rig);
                    break;
                default:
                    _watcher.Stop();
                    break;
            }
        }

        private void TickKeyed(FlexBase rig)
        {
            // External unkey: timeout, hard kill, ALC auto-release, or a PTT
            // chord outside this dialog. The controller already spoke; we
            // restore state and finish the flow. Also a key the operator made
            // since, between two ticks: the check's own key ended first, and
            // the new one is not the check's to time or to stop (7i-2).
            if (!OwnKeyHeld)
            {
                KeyEndedElsewhere();
                return;
            }

            var elapsed = KeyedSeconds;

            if (Records && elapsed >= FlexBase.SliceRecordBufferSeconds)
            {
                _ptt.RecorderLimitUnlock();
                HandleUnkey(external: true);
                return;
            }

            // Radio stopped transmitting under the check's key: say so once.
            // Since repair round five (#1444) the check keys only on the radio's
            // own TRANSMITTING report, so this no longer catches a radio that
            // never keyed (the start refuses that); it is the backstop for a
            // radio that reported transmitting and then dropped out of it while
            // the check still holds its key (an interlock opening, a fault).
            // WORDS ITEM for Codex: its sentence still says the radio "did not key".
            if (!_noKeyWarned && elapsed >= 3 && !rig.Transmit)
            {
                _noKeyWarned = true;
                ScreenReaderOutput.Speak(
                    Lexicon.Get("audio.check.radio_did_not_key"),
                    VerbosityLevel.Critical, interrupt: true);
            }

            // Spoken elapsed reminders, once per minute.
            int minutes = (int)(elapsed / 60);
            if (minutes > _lastMinuteSpoken)
            {
                _lastMinuteSpoken = minutes;
                ScreenReaderOutput.Speak(
                    minutes == 1
                        ? Lexicon.Get("audio.check.elapsed_one_minute")
                        : Lexicon.Get("audio.check.elapsed_minutes", ("minutes", minutes)),
                    VerbosityLevel.Terse);
            }
        }

        private void TickPostUnkey(FlexBase rig)
        {
            _postUnkeyTicks++;

            // The radio may still be keyed after our unkey. PTTSource SW also
            // names VOX, so it cannot establish a hardware line by itself.
            // The controller asks the radio after every release and says the
            // ruled sentence once the radio has had its time (task 904): while
            // it is still asking, this waits; when it has said it, this does
            // not say it again, but still watches for the release.
            if (!_hardwareWarned && _postUnkeyTicks >= 2 && rig.Transmit && !_ptt.IsTransmitting
                && !_ptt.AwaitingRadioReceive)
            {
                _hardwareWarned = true;
                if (!_ptt.LastReleaseFoundRadioTransmitting)
                {
                    ScreenReaderOutput.Speak(
                        rig.CurrentVoxSettingIfOn() == FlexBase.VoxSetting.SimpleVox
                            ? "Warning: the radio is still transmitting. VOX is on and may be keying it. Check the radio before continuing."
                            : "Warning: the radio is still transmitting after the app unkeyed. Check P T T and the radio before continuing.",
                        VerbosityLevel.Critical, interrupt: true);
                }
                return; // keep watching until the radio releases
            }
            if (_hardwareWarned && rig.Transmit)
                return; // still keyed — stay alive, Escape keeps warning
            if (_hardwareWarned && !rig.Transmit)
            {
                ScreenReaderOutput.Speak(Lexicon.Get("audio.check.transmitter_released"), VerbosityLevel.Critical);
                _hardwareWarned = false;
            }

            if (_awaitPlaybackTicks == int.MinValue)
            {
                // The off-air file has its own playback path. Once both the
                // controller and radio confirm key-up, waiting for two more
                // timer ticks cannot make teardown safer.
                if (_method == AudioCheckListenMethods.OffAir)
                {
                    if (CheckTransmissionOver(rig)) End(null);
                    return;
                }
                // Other no-playback methods retain their post-unkey grace.
                if (_postUnkeyTicks >= 3)
                    End(null);
                return;
            }

            // Auto-play-on-unkey: unkey to playback within a second — never
            // demands talking and listening at once. Both halves ride the
            // recorder surface (#787): the stop sent at unkey must be confirmed
            // before playback is asked for, and the playback itself is
            // reply-checked and refused while transmitting.
            _awaitPlaybackTicks++;
            if (_playStart != null)
            {
                if (!_playStart.IsCompleted && _awaitPlaybackTicks < 8) return;
                var played = _playStart.IsCompletedSuccessfully ? _playStart.Result : null;
                if (played?.Success == true)
                {
                    _owner._checkPlayTargets.Add(_recorderTarget);
                    // Said only of a playback running as it is said (#913). The
                    // watcher takes the start up to a second after the radio
                    // answered, and a playback stopped in that second (a press,
                    // another door, a short take at its end) used to be
                    // announced over silence.
                    if (rig.IsSlicePlaying(_recorderTarget))
                        ScreenReaderOutput.Speak(
                            "Playing your take.",
                            Radios.Speech.SpeechIntent.Queue, VerbosityLevel.Terse, subject: played.Subject);
                    // The Loopback method's take lives on the listening slice,
                    // which goes when the arrangement does. So the check stays
                    // up while it plays, and comes down when it finishes or is
                    // stopped; Record yourself's take stays on the radio and the
                    // check can end now.
                    // A saved playback keeps Radio recording attached too,
                    // until its capture closes (Unified takes, part 4d).
                    if (_method == AudioCheckListenMethods.Loopback || _take?.Capturing == true)
                    {
                        _phase = Phase.PlayingBack;
                        _playingBackTicks = 0;
                        _sawPlaying = false;
                        return;
                    }
                    End(null);
                }
                else
                {
                    _take?.End("play-refused");
                    End(played?.Message ?? Lexicon.Get("audio.check.no_recording_available"));
                }
                return;
            }
            if (_recordStop != null && !_recordStop.IsCompleted)
            {
                if (_awaitPlaybackTicks >= 6) End(Lexicon.Get("audio.check.no_recording_available"));
                return;
            }
            if (_recordStop != null && _recordStop.IsCompletedSuccessfully && !_recordStop.Result.Success)
            {
                End(_recordStop.Result.Message);
                return;
            }
            if (rig.SliceHasRecording(_recorderTarget))
            {
                // Unified takes: the capture is armed BEFORE the playback is
                // asked for, so a short one cannot end unheard (SaveTakes.cs).
                if (!TakeReadyForPlayback(rig)) return;
                RecorderControls.Observe(rig);
                RecorderControls.PlayStartClick();
                _playStart = rig.StartSlicePlayAsync(_recorderTarget);
                _ = StopLatePlaybackAfterCloseAsync(_playStart, rig);
            }
            else if (_awaitPlaybackTicks >= 6)
            {
                End(Lexicon.Get("audio.check.no_recording_available"));
            }
        }

        /// <summary>
        /// The check's own transmission is over on the radio: its key is no
        /// longer up, and the radio is receiving or carries a key that is not
        /// the check's (part 7j). Until then the off-air check waited for "the
        /// controller is not transmitting", so a key the operator made after
        /// the check's ended held the session open, the window's push to talk
        /// and lock refused, for as long as they transmitted. A radio still
        /// keyed with the app holding nothing (a hardware line, VOX) still
        /// waits, as before.
        /// </summary>
        private bool CheckTransmissionOver(FlexBase rig) =>
            !OwnKeyHeld && (!rig.Transmit || _ptt.IsTransmitting);

        /// <summary>
        /// The Loopback method's playback: watch it to its end, then end the
        /// check so the arrangement comes down. Capped just past the radio's
        /// two-minute buffer, so a playback the radio never reports finished
        /// cannot hold the transverter arrangement up forever.
        /// </summary>
        private void TickPlayingBack(FlexBase rig)
        {
            _playingBackTicks++;
            bool playing = rig.IsSlicePlaying(_recorderTarget);
            _sawPlaying |= playing;
            // A radio that has said yes to playback but not yet reported it
            // playing gets three seconds, so the arrangement is not torn down
            // under a playback that is just starting.
            if (!_sawPlaying && _playingBackTicks < 3) return;
            if (playing && _playingBackTicks <= FlexBase.SliceRecordBufferSeconds + 5)
                return;
            _owner._checkPlayTargets.Remove(_recorderTarget);
            if (rig.IsSlicePlaying(_recorderTarget))
                _ = RecorderControls.ReportStopFailureAsync(rig.StopSlicePlayAsync(_recorderTarget));
            // A saved playback's capture closes first (Unified takes, part 4d).
            if (!TakeDrained()) return;
            End(null);
        }

        private async Task StopLatePlaybackAfterCloseAsync(Task<RecorderOutcome> start, FlexBase rig)
        {
            try
            {
                var outcome = await start;
                if (outcome.Success && _owner._closing)
                    await RecorderControls.ReportStopFailureAsync(rig.StopSlicePlayAsync(_recorderTarget));
            }
            catch (Exception ex)
            {
                JJTrace.Tracing.TraceLine("Check your audio late playback stop: " + ex.Message,
                    System.Diagnostics.TraceLevel.Warning);
            }
        }

        /// <summary>Register a change this check made, held until the check releases it.</summary>
        /// <summary>
        /// Register a change this check made, held until the check unkeys.
        /// <paramref name="restore"/> calls ordinary setters; each queued write
        /// asks the radio again when it runs (fix round 4), and a write that
        /// meets a keyed radio makes the owner run the whole restore again at
        /// receive, so every restore given here must be safe to repeat.
        /// </summary>
        /// <remarks><paramref name="putBacks"/> say which station-wide settings the
        /// restore puts back, their original values and what the check set, so a
        /// disconnect that comes before the restore has run can put them back at
        /// the next connect (#835, fix round 1030).</remarks>
        private void Remember(FlexBase rig, string name, Action restore, params CheckPutBack[] putBacks)
        {
            var entry = rig.CheckRestorations.Register(name,
                () => rig.RestoreWritesAtReceiveAsync(name, restore), held: true);
            _restores.Add(entry);
            rig.DescribeCheckPutBack(entry, putBacks);
        }

        /// <summary>
        /// Hand this check's changes to the radio's owner to put back (fix
        /// rounds 2 and 3). The owner runs each only while the radio reports
        /// receive, asking again before each write, and retries on the receive
        /// report and a slow poll; so a hardware PTT line still holding the
        /// radio keyed never gets the operator's power back while it is held.
        /// Safe to call more than once.
        /// </summary>
        private void RestoreWhenReceiving(FlexBase rig)
        {
            foreach (var entry in _restores) rig.CheckRestorations.Release(entry);
        }

        /// <summary>True while something this check changed has not been put back yet.</summary>
        internal bool RestorePending => _restores.Exists(e => !e.Finished);
    }

    #endregion
}
