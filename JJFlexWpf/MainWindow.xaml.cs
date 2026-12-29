using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using JJFlexWpf.Controls;
using JJTrace;
using Radios;

namespace JJFlexWpf;

/// <summary>
/// Bridge interface for LogPanel commands — allows KeyCommands to call
/// LogPanel methods through WpfMainWindow without direct type dependency.
/// The main app implements this on its LogPanel and sets the LoggingLogPanel property.
/// </summary>
public interface ILogPanelCommands
{
    void FocusField(string fieldName);
    void NewEntry();
    bool WriteEntry();
}

/// <summary>
/// JJFlexRadio main window — WPF replacement for WinForms Form1.
/// Sprint 8: Full WPF conversion, code-behind pattern (not MVVM).
///
/// Layout:
///   DockPanel
///     ├─ Menu (Top)           — 3 mode-specific menu sets (Classic/Modern/Logging)
///     ├─ StatusBar (Bottom)   — Radio status fields (Power, Memories, Scan, Knob, LogFile)
///     └─ Grid (Fill)
///          Row 0: RadioControlsPanel  — Frequency, mode, tuner, TX/antenna buttons
///          Row 1: ContentArea         — Received/Sent text, rig fields display
///          Row 2: LoggingPanel        — Logging Mode overlay (collapsed by default)
/// </summary>
public partial class MainWindow : UserControl
{
    /// <summary>
    /// Flag to prevent re-entrant close attempts (mirrors Form1.Ending).
    /// </summary>
    private bool _isClosing;

    /// <summary>
    /// Callback to route UI mode changes to the WinForms MenuStripBuilder.
    /// Set by ShellForm constructor after building menus.
    /// </summary>
    public Action<UIMode>? MenuModeCallback { get; set; }


    public MainWindow()
    {
        InitializeComponent();

        Loaded += MainWindow_Loaded;

        // Ctrl+F1 on the Home fields (#184). Focus in the Home display always
        // sits on the same SilentTextBox whichever FIELD the cursor is in, so
        // a static help string cannot answer — and the Frequency field's
        // answer additionally depends on which tuning mode is live, where the
        // cursor stands, and the step values. A provider resolves all of that
        // at the moment the key is pressed.
        JJFlexHelp.SetProvider(FreqOut, ComposeFreqOutContextHelp);

        // Focus-return: when any JJFlexDialog closes, put keyboard focus back
        // inside the application and then speak compact status.
        //
        // The focus half is new on 2026-08-18. This callback only ever SPOKE,
        // and nothing restored focus - so closing Settings left the screen
        // reader announcing "pane" (the ElementHost, not a control), and
        // Insert+T still read a Settings window that no longer existed. The
        // operator had to Alt-Tab out and back to recover. Reported live.
        //
        // The cause is the hybrid shell: MainWindow is a WPF UserControl hosted
        // in a WinForms ElementHost, so WPF's ordinary "restore focus to the
        // element that opened the dialog" never spans the boundary. Nothing
        // owns putting it back, so it lands on the host pane.
        JJFlexDialog.FocusReturnCallback = () =>
        {
            // Sprint 42 Track D (#395): while a connect flow is running, the
            // dialogs closing are STAGES of the flow, not returns to the app.
            // The #348 foreground guard inside the landing catches most of
            // that, but it races the Connecting window's arrival — the rig
            // picker can close BEFORE that window takes the foreground, and
            // the guard then reads "nothing else is up" and drags focus, the
            // foreground and a landing announcement into mid-connect. The
            // scope has no race: it is raised before the picker opens and the
            // flow's finish runs this same landing if nothing powered on.
            //
            // BUT THE STAND-DOWN MUST NEVER BE TOTAL. This callback carries
            // two jobs — restore keyboard focus, then speak — and the scope
            // only has business suppressing the second. On 2026-08-30 this
            // branch was a bare return, and three times in one day the
            // discovering-window → picker hand-off lost the foreground with
            // nothing left to repair it: keyboard dead, screen reader silent,
            // a total lockout for a blind operator until the failsafe's
            // landing ran two minutes later. He killed the process rather
            // than wait. So the announcement stands down here, and a SILENT
            // focus check is scheduled instead — deferred long enough for the
            // flow's next window to arrive and take the foreground, so the
            // mid-connect race above stays closed.
            if (_connectQuiet.IsQuiet)
            {
                Tracing.TraceLine(
                    "FocusReturnCallback: connect quiet scope active - landing "
                    + "stands down; scheduling the silent focus check",
                    System.Diagnostics.TraceLevel.Info);
                // No landing runs for this close, so the replayed-arrival mark
                // is spent here rather than left for a later, unrelated one.
                TakeArrivalJustReplayed();
                ScheduleQuietScopeFocusRescue();
                return;
            }
            RunReturnToAppLanding();
        };

        // #1453: a cancelled connect's sentence is said by Home's guarded
        // landing once the Connecting window that carried it is gone, and,
        // when a landing could not say it yet, when keyboard focus comes back
        // to Home. Both are events; neither is a delay.
        Radios.ConnectBriefing.Current.CarriedLandable += () =>
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                SayCarriedAtConfirmedLanding("once its Connecting window was gone")));
        IsKeyboardFocusWithinChanged += (s, e) =>
        {
            if (e.NewValue is true && CarriedLandingOwed)
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                    SayCarriedAtConfirmedLanding("once keyboard focus came back to Home")));
        };
        // Repairs 4 and 5: and when Home's window really gets the foreground
        // back. Neither event above fires then if the shell was activated in
        // the background while the operator was in another program (the bench
        // at 6d284b3e4), and the system's foreground event did not either (the
        // bench at 6b26e2bab), so the watch also samples the foreground; see
        // Radios.ForegroundReturnWatch. Only while a sentence is owed.
        _foregroundReturn = new Radios.ForegroundReturnWatch(
            Radios.ForegroundReturnWatch.InstallSystemForegroundHook,
            StartForegroundSampling,
            ForegroundProbe.GetForegroundWindow,
            IsShellWindow,
            () => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                SayCarriedAtConfirmedLanding("once Home's window had the foreground back"))));
        // Repair 6: and it stops the moment the sentence stops existing, by any
        // route, with no foreground change needed.
        _foregroundReturn.Follow(Radios.ConnectBriefing.Current, RunOnThisThread);

        // Sprint 42 Track D (#395): the frequency display asks before speaking
        // its focus-landing prefix. During a connect the activation churn
        // restores focus to it repeatedly, and each landing said "JJ Flexible
        // Home, slice" into the middle of the connect narration.
        // #511: and while the connect briefing is in flight — which outlives
        // the scope's door on the menu route (the door closes with the
        // Connecting window; power-on and the settle come seconds later) and
        // covers the discovery a menu command starts.
        FreqOut.SuppressFocusPrefix = () =>
        {
            if (_suppressLoggingHomePrefix)
            {
                _suppressLoggingHomePrefix = false;
                return true;
            }
            return _connectQuiet.IsQuiet || Radios.ConnectBriefing.Current.InFlight;
        };

        // Audio Workshop hooks that must NOT wait for a radio (2026-08-12).
        // The workshop's "This Computer" section and its preset toolbar both
        // work with no rig connected — choosing a sound card is a property of
        // the computer, and a saved preset is a file. Wiring these alongside
        // PttControllerSource in PowerNowOn would have left them dead until
        // the first connect. Every lambda resolves at call time, because both
        // of the values they read are set later, during startup.
        Dialogs.AudioWorkshopDialog.OpenAudioDevices = () => AudioSetupCallback?.Invoke();
        // The Workshop's PC Cleanup door (Sprint 49 Track H2): the controls live on Home now.
        Dialogs.AudioWorkshopDialog.OpenTransmitNoiseOnHome = () => OpenTransmitNoiseOnHome(null, advanced: false);
        // The Workshop's preset buttons carry the noise sections (Track H2 repair round 1, item 6).
        Dialogs.AudioWorkshopDialog.NoiseSource = () => Noise;
        Dialogs.AudioWorkshopDialog.AudioDevicesPath = () => AudioDevicesFilePath;
        // #835: where Check your audio finds the radio when a door has none
        // to hand (the Workshop opened from Settings carries no radio).
        Dialogs.CheckYourAudioDialog.RigSource = () => RigControl;
        // 2026-11-02: the tune key works in Check your audio, and Escape there
        // turns a tune carrier off, both through Home's own toggle.
        Dialogs.CheckYourAudioDialog.ToggleTuneSource = () => ToggleTuneCarrier();
        Dialogs.CheckYourAudioDialog.TuneOffSource = () => TurnTuneCarrierOff();
        // Sprint 33 Track I: the recorder records the microphone the operator
        // already chose. Pointing it at the same setting the rest of the audio
        // path reads is what stops "which microphone am I recording" from
        // becoming a second thing to configure and a second thing to get wrong.
        RecordingNarrator.AudioDevicesPath = () => AudioDevicesFilePath;

        // Preset persistence — the operator-scoped store the presets model has
        // always assumed and nothing ever connected (see the note on
        // GetPresetsCallback). Falls back to the built-in defaults when there
        // is no operator yet, so Load offers Ragchew/Contest/DX on a fresh
        // install rather than claiming there are no presets.
        Dialogs.AudioWorkshopDialog.GetPresetsCallback = () =>
        {
            if (OpenParms == null)
                return Radios.AudioChainPresets.CreateDefaults();
            var loaded = Radios.AudioChainPresets.Load(
                OpenParms.ConfigDirectory, OpenParms.GetOperatorName(),
                out string? corruptPath);
            // #49 — a corrupt preset file must never silently become the
            // three defaults. That is the operator's tuning disappearing
            // with no notification. The store has already moved the
            // unreadable file aside so nothing overwrites it; this is where
            // the operator hears about it, once per occurrence.
            if (corruptPath != null)
            {
                Radios.ScreenReaderOutput.Speak(
                    Radios.Lexicon.Get("audio.presets.file_unreadable",
                        ("kept", System.IO.Path.GetFileName(corruptPath))),
                    Radios.VerbosityLevel.Critical);
            }
            return loaded;
        };
        // Returns whether the save actually landed. With no operator there is
        // no per-operator file to write, and a silent no-op here would put the
        // dialog straight back to announcing saves that did not happen. The
        // store's Save reports disk-level failure for the same reason.
        Dialogs.AudioWorkshopDialog.SavePresetsCallback = presets =>
        {
            if (OpenParms == null || presets == null) return false;
            bool landed = presets.Save(OpenParms.ConfigDirectory, OpenParms.GetOperatorName());
            // The Radio menu's Which Transmit Audio rows are built from these
            // names, so a saved change rebuilds it: a deleted profile must not
            // stay on offer there (#680, defect 3, repair two). The rebuild is
            // queued and coalesced, and speaks nothing.
            if (landed) RebuildMenuCallback?.Invoke();
            // The Workshop's writes reach the same store the noise menus list
            // from, so the menus follow them as they follow the noise
            // controller's own (Sprint 49 Track N2).
            if (landed) Noise.PresetsChangedElsewhere();
            return landed;
        };

        // Microphone profiles (Track F) — operator-scoped like the presets
        // (a microphone travels with the person; each profile's per-radio
        // bindings live inside it), same honest contracts: a corrupt file is
        // sidelined and spoken, a save reports whether it landed.
        Dialogs.AudioWorkshopDialog.GetMicProfilesCallback = () =>
        {
            if (OpenParms == null)
                return new Radios.MicrophoneProfileStore();
            var store = Radios.MicrophoneProfileStore.Load(
                OpenParms.ConfigDirectory, OpenParms.GetOperatorName(),
                out string? corruptPath);
            if (corruptPath != null)
            {
                Radios.ScreenReaderOutput.Speak(
                    Radios.Lexicon.Get("audio.mic_profiles.file_unreadable",
                        ("kept", System.IO.Path.GetFileName(corruptPath))),
                    Radios.VerbosityLevel.Critical);
            }
            return store;
        };
        Dialogs.AudioWorkshopDialog.SaveMicProfilesCallback = store =>
        {
            if (OpenParms == null || store == null) return false;
            return store.Save(OpenParms.ConfigDirectory, OpenParms.GetOperatorName());
        };

        // Wire braille display focus events
        FreqOut.GotKeyboardFocus += (s, e) => _brailleEngine.OnHomePositionFocused();
        FreqOut.LostKeyboardFocus += (s, e) => _brailleEngine.OnHomePositionBlurred();

        // Wire ScreenFieldsPanel Escape handler (Sprint 14) — once, not per-connect
        FieldsPanel.EscapePressed += (s, e) => FocusHome();
        FieldsPanel.ReturnFocusToFreqOut = () => FocusHome();
        // Home's Band field (#1429 step 7, design 10) steps through the band keys' own code.
        (FieldsPanel.BandStep, FieldsPanel.BandToEnd) = BandFieldDoors(() => _freqOutHandlers);

        // Wire MetersPanel Escape handler (Sprint 22 Phase 9)
        MetersPanel.EscapePressed += (s, e) => FocusHome();
        MetersPanel.ReturnFocusToFreqOut = () => FocusHome();

        // Wire CW notification delegates once at construction so they're available
        // during connect (AS fires on "Connecting to X", which happens BEFORE PowerOn).
        // Previously these were wired inside PowerOn, which raced with the connect path --
        // AS and BT delegates were null on first-connect and silently skipped.
        // The delegates only need _morseNotifier, which is field-initialized.
        Radios.ScreenReaderOutput.PlayCwAS = () => _morseNotifier.PlayAS();
        Radios.ScreenReaderOutput.PlayCwBT = () => _morseNotifier.PlayBT();
        // PlayCwSK signs off with proper ham etiquette at any speed: "73" + prosign SK
        // always; at speed >= 25 WPM, extend with "de JJF" app-callsign signature. Bare SK
        // is never sent -- feels abrupt, not how real operators sign off.
        //
        // Sprint 26 Phase 6 (BUG-061): single-utterance via bracket syntax so
        // "73 SK ee" renders as one continuous PARIS-spaced waveform. Previously
        // separate PlayString + PlaySK queue entries produced a small gap at
        // the queue boundary that didn't match standard word spacing.
        //
        // 2026-04-28 bug bundle: trailing " ee" (two dits) added so the no-radio
        // exit path also fires the friendly hand-wave close. This is the ONLY
        // wiring of these delegates — the vestigial PowerOn duplicate (which
        // re-introduced the BUG-061 inter-utterance gap on every connect) was
        // removed 2026-08-07 (QB Track A).
        Radios.ScreenReaderOutput.PlayCwSK = () =>
            _morseNotifier.PlayString(FarewellText(_morseNotifier.SpeedWpm));

        // #143 — how long the waiters should allow. Computed HERE, from the
        // same string PlayCwSK is about to send and at the speed it will send
        // it, because this is the only place that can see all three: the text,
        // the speed, and the output's own latency.
        //
        // The waiters (FlexBase.Disconnect and ApplicationEvents' shutdown)
        // both used a flat 5000 ms, chosen for the long farewell and short by
        // about a second for it. Two speed bands were being cut: roughly 10-15
        // WPM on the short string, and 25-31 on the long one, with everything
        // between and above fitting comfortably. Noel runs 20, which is why he
        // never saw it.
        Radios.ScreenReaderOutput.CwFarewellBudgetMs = () =>
        {
            int sending = _morseNotifier.DurationMsOf(FarewellText(_morseNotifier.SpeedWpm));

            // Past the sending duration the sound still has to get through the
            // device. EarconCwOutput bounds its own drain at roughly the output
            // latency twice over plus its grace; allow more than that, so the
            // OUTER wait never expires first and tears the device down while
            // the inner one is still legitimately waiting for the tail. That
            // failure destroys the final dit, which is exactly the symptom
            // Sprint 32 Track H fixed from the other end.
            return sending + (EarconPlayer.AlertOutputLatencyMs * 3) + 750;
        };
        Radios.ScreenReaderOutput.PlayCwMode = (mode) => _morseNotifier.PlayString(mode);
        // Sprint 32 Track H (#58): the slice vocabulary sends text, not mode
        // names — "3/4" for the census and "SL A USB" for a slice or mode
        // change — so it gets its own honestly-named delegate rather than
        // pushing sentences through PlayCwMode.
        Radios.ScreenReaderOutput.PlayCwText = (text) => _morseNotifier.PlayString(text);
        // Sprint 33 Track F (#153): the CW repeat cancels what is keying before
        // it re-sends, exactly as the speech repeat emits with interrupt. This
        // reaches EarconCwOutput and nothing else — a continuous earcon such as
        // the ATU progress tone is a separate input on the alert mixer and
        // keeps running, which was verified rather than assumed.
        Radios.ScreenReaderOutput.CancelCw = () => _morseNotifier.Cancel();
        // #182 (Noel's ruling): notifications CLOSE, they do not queue. Each
        // new SendCwText message supersedes the pending one — dropped from
        // the queue if unstarted, closed at the next CHARACTER boundary if
        // keying (#88: a half-sent character is a different character). The
        // session prosigns and the SK farewell are exempt and play out.
        Radios.ScreenReaderOutput.SupersedePendingCw = () => _morseNotifier.CloseForNewMessage();
        // #182's other half: Ctrl silences CW the way it already silences
        // speech. The hook OBSERVES the key — the reader still receives it
        // and still silences itself — and the busy check is one volatile
        // read, so the hook thread never does real work. The cancel is the
        // same one the repeat key uses: CW output only, continuous earcons
        // untouched. Since #402 the hook lives on KeyboardHookThread's own
        // pump, not this thread — this call only hands the install over, so
        // a blocked UI thread can no longer stall typing machine-wide.
        CwCtrlInterrupt.Install(() => _cwOutput.IsBusy, () => _morseNotifier.Cancel());
        // #307 (Sprint 48 Track B): the JJ key, push to talk and the transmit
        // lock from ANOTHER program — Don logs in N3FJP, and during a contest
        // his hands are there. Same hook thread as the two installs above
        // (#402), same hand-over-and-return. The PTT edges come back through
        // HandleSystemWidePttEdge into the one pipeline Ctrl+Space uses; the
        // leader's second key goes through KeyCommands' own switch. The
        // chords are app-level configuration, loaded here because the hook
        // exists before any operator or radio does.
        // #778c: the THIRD door, Ctrl+Space pressed in any WPF dialog
        // (Shift+Space there is consumed and refused inside the door until
        // the dialog lock has been measured at the bench; round three, Noel
        // 10:55). Same shape as the system-wide wiring below: the door
        // decides, these callers gate on a powered radio, and the edges are
        // shared. Wired outside the try because it needs no hook and must
        // not fall with one.
        WireDialogTransmitKeys();
        StartTuneReminder();
        try
        {
            var systemWide = Radios.SystemWideKeysConfig.Load(Radios.RadioConfig.AppDataRoot);
            foreach (var repair in systemWide.Repairs)
                Tracing.TraceLine("SystemWideKeys: config repaired on load: " + repair, TraceLevel.Warning);
            SystemWideKeys.PttControllerSource = () => _pttController;
            SystemWideKeys.PttEdge = HandleSystemWidePttEdge;
            SystemWideKeys.ToggleLock = HandleSystemWideLockToggle;
            SystemWideKeys.LeaderArmed = KeyCommands.SystemWideLeaderArmed;
            SystemWideKeys.LeaderCancelled = KeyCommands.SystemWideLeaderCancelled;
            SystemWideKeys.LayerCalledOff = KeyCommands.SystemWideLayerCalledOff;
            SystemWideKeys.LeaderKey = KeyCommands.SystemWideLeaderKey;
            SystemWideKeys.LeaderHelpLetGo = KeyCommands.SystemWideLeaderHelpLetGo;
            Dialogs.SystemWideKeysDialog.InAppConflictsSource =
                key => KeyCommandsRef?.DescribeBindingsOf(key) ?? Array.Empty<string>();
            SystemWideKeys.Install(SystemWideKeys.LeaveTakenKeys(systemWide.ToKeySet(), HotkeyOwnershipProbe.Probe), Dispatcher);
            SystemWideKeys.HoldKeysForLayerWindow();
        }
        catch (Exception ex)
        {
            Tracing.TraceLine("SystemWideKeys: install failed, the three keys work only inside the window: " + ex.Message,
                TraceLevel.Error);
        }
        // (#146) The radio announces its CW sidetone pitch on connect, on every
        // change, and as null on disconnect. Whether the notifier USES it is the
        // operator's setting; the notifier holds both numbers and picks.
        Radios.ScreenReaderOutput.RadioCwPitchChanged = (hz) =>
        {
            _lastRadioCwPitchHz = hz;
            _morseNotifier.RadioSidetoneHz = hz;
        };

        // Load user-scope CW settings from BaseConfigDir (root of %AppData%\JJFlexRadio\)
        // so CwNotificationsEnabled + speed + sidetone are set before any connect
        // triggers AS. Per-radio PowerOn and Settings OK also re-apply these, but this
        // is the earliest point where they must be correct for the first-connect AS
        // prosign to actually fire.
        try
        {
            string baseConfigDir = System.IO.Path.Combine(
                Radios.RadioConfig.AppDataRoot);
            if (System.IO.Directory.Exists(baseConfigDir))
            {
                var userConfig = AudioOutputConfig.Load(baseConfigDir);
                ApplyCwNotifierSettings(userConfig);
                Radios.ScreenReaderOutput.SpeakConnectionProgressEnabled = userConfig.SpeakConnectionProgress;
                // Sprint 33 Track K. Loaded here, from ROOT, for the same
                // reason the CW flags above are: it has to be in place before
                // the first disconnect, and the per-radio config that would
                // otherwise carry it is not read until PowerOn.
                // Since #1113 this is the Windows account's value, in use only
                // while no operator is chosen; each operator has their own.
                Radios.StationSaveOffer.AccountValue =
                    userConfig.OfferStationSaveOnDisconnect;
                // #147, and here for the same reason the CW settings are:
                // AudioOutputConfig.Apply() runs on CONNECT, so an operator who
                // chose the Simple set would hear the Rich one on every
                // dialog ding and JJ-key tone between launch and their first
                // connect — including the whole of a session that never
                // connects at all.
                EarconVoices.ActiveSet =
                    userConfig.EarconVoiceSet == (int)EarconVoiceSet.Simple
                        ? EarconVoiceSet.Simple
                        : EarconVoiceSet.Rich;
                // #835/#856, 2026-10-30: the countdown too. The computer
                // microphone check counts down with no radio at all, and
                // without this a session that never connects used the
                // defaults instead of the operator's countdown.
                Radios.CountdownSettings.Current = userConfig.Countdown;
                // #855, for the same reason as the tone set: the alert sound
                // delay describes this computer, and Apply() waits for a
                // connect, so a session that never connects would otherwise
                // play every sound at the default whatever was chosen.
                EarconPlayer.SetAlertBuffer(userConfig.AlertBufferMs, userConfig.AlertBufferCount);
                // #642 and #863: what F reads and what a door says before it
                // keys elsewhere are this operator's choices, decided in root.
                Radios.FrequencyKeyReadout.Setting =
                    (Radios.FrequencyKeySlices)Math.Clamp(userConfig.FrequencyKeyReads, 0, 2);
                Radios.TransmitSliceNotice.Setting =
                    (Radios.TransmitElsewhereNotice)Math.Clamp(userConfig.TransmitElsewhereNotice, 0, 2);
                // #979: "hertz" on spoken filter widths, so a session that
                // never connects reads widths the way the operator chose.
                Radios.HertzSpeech.SpeakUnits = userConfig.FilterWidthUnits;
                // #1306: the callsign check, before any radio can be opened.
                Radios.FlexBase.CallsignCheckOn = userConfig.RequireCallsignToTransmit;
                userConfig.NoteShownValuesApplied();
                // #1339 repair 1: the statics Settings and its Audio Devices
                // picker show and edit live (the trims, the duck, the PC output
                // volume, the transmit sample rate). Left at their defaults
                // until the first connect, Settings opened before it showed
                // the defaults, and its OK saved them over the operator's.
                userConfig.ApplyValuesEditedLive();
                // S17 (Sprint 49 Track H2, rulings round): the transmit noise
                // choices are back from the last session, here at launch and
                // not at connect, because the transmit chain lives for the whole
                // session with or without a radio (#1077).
                TransmitNoiseConfig.Restore(userConfig);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"MainWindow ctor: user-scope CW config load failed: {ex.Message}");
        }
        // S17: every transmit noise choice is saved as it is made, as receive's
        // are (PersistDspSettings). Subscribed after the restore above.
        TxAudioConditioning.IntentChanged += OnTransmitNoiseIntentChanged;

        // Sprint 26 Phase 3: announce SmartLink session status transitions via screen
        // reader. The coordinator lives behind SmartLinkServices; we subscribe to its
        // ActiveSessionChanged event so that as sessions come and go (N=1 today, N>1
        // with tabs in Sprint 28+) we rebind the per-session StatusChanged handler.
        // All speech is marshalled to the UI thread because StatusChanged fires on
        // the session owner's monitor thread.
        _sessionStatusHandler = (s, status) =>
        {
            // Routine bring-up of the BACKGROUND SmartLink session is not news.
            // It happens on its own schedule - token refresh, account session,
            // radio list - and it happened even when Noel had deliberately
            // connected to his 8600 over the LAN, narrating "Connecting to
            // SmartLink... Connected" on top of the real connect announcements
            // (found 2026-08-17 in a verbose speech trace).
            //
            // Trouble still speaks, and so does RECOVERY from trouble: having
            // been told the session was reconnecting, silence about it coming
            // back would be the worse defect. So Connecting/Connected are
            // suppressed only when arriving from a healthy state.
            var prev = _lastSessionStatus;
            _lastSessionStatus = status;
            bool routineBringUp =
                (status == Radios.SmartLink.SessionStatus.Connecting
                 || status == Radios.SmartLink.SessionStatus.Connected)
                && prev != Radios.SmartLink.SessionStatus.Reconnecting
                && prev != Radios.SmartLink.SessionStatus.AuthorizationExpired
                && prev != Radios.SmartLink.SessionStatus.Disconnected;
            if (routineBringUp) return;

            // Routine tear-DOWN is not news either (#360, 2026-08-28). By
            // construction in WanSessionOwner, Disconnected is only ever
            // reached when the app itself asked (_userWantsConnected false —
            // the monitor turns network trouble into Reconnecting, never
            // straight Disconnected), and ShutDown only on a requested
            // shutdown. Every one of those deliberate paths narrates itself:
            // Radio ▸ Disconnect speaks "Disconnected from X", SelectRadio
            // hands its lead to the arriving picker, exit has the farewell,
            // and FlexBase's mid-connect WAN session cycling is plumbing
            // inside a connect that is being narrated by the Connecting
            // window. So "Disconnected" and "Session closed" from HERE were
            // always a second and third voice describing an event whose first
            // voice was already speaking — the #360 capture shows exactly
            // that: both were queued and then cancelled by the deliberate
            // path's own sentence 510 ms later, and the operator heard none
            // of the three. One event, one sentence: this channel defers to
            // the path that acted. Trouble (Reconnecting), the operator's
            // one actionable state (AuthorizationExpired), and recovery from
            // either still speak.
            bool routineTearDown =
                status == Radios.SmartLink.SessionStatus.Disconnected
                || status == Radios.SmartLink.SessionStatus.ShutDown;
            if (routineTearDown)
            {
                Tracing.TraceLine(
                    $"SessionStatus: {prev} -> {status} suppressed as routine tear-down",
                    System.Diagnostics.TraceLevel.Info);
                return;
            }

            var session = Radios.SmartLink.SmartLinkServices.Coordinator.ActiveSession;
            int attempts = session?.ReconnectAttemptCount ?? 0;
            var lastErr = session?.LastError;
            // Sprint 27 Track D — pass NetworkTest context + account mode into
            // the richer message resolver so failure states get specific
            // overlays instead of a generic "Reconnecting" line.
            // The tiers work, Track C: PAIRED. The report is the radio's own
            // last test, and only when this session's account brokers that
            // radio; the tier is this session's account's, not the current
            // account's. Until then this used the session's newest test of
            // ANY radio, so one radio's trouble was explained by another's.
            (Radios.SmartLink.NetworkDiagnosticReport? Report, Radios.SmartLinkConnectionMode Tier, bool? RadioForwardingOn) overlay =
                RigControl != null
                    ? RigControl.SessionOverlayInputs(session)
                    : (null, Radios.SmartLinkConnectionMode.ManualPortForwardOnly, null);
            bool verbose = Radios.SmartLink.DiagnosticVerbosityPreference.Verbose;
            string message = Radios.SmartLink.SessionStatusMessages.ForStatusRich(
                status, attempts, lastErr, overlay.Report, overlay.Tier, verbose, overlay.RadioForwardingOn);
            // StatusChanged runs on the session monitor thread; marshal to UI.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                Radios.ScreenReaderOutput.Speak(message, Radios.VerbosityLevel.Terse);
            }));
        };
        Radios.SmartLink.SmartLinkServices.Coordinator.ActiveSessionChanged += (s, newSession) =>
        {
            if (_subscribedSession != null)
            {
                _subscribedSession.StatusChanged -= _sessionStatusHandler;
                _subscribedSession = null;
            }
            if (newSession != null)
            {
                _subscribedSession = newSession;
                newSession.StatusChanged += _sessionStatusHandler;
            }
        };
    }

    /// <summary>
    /// The exit farewell, at a given keying speed. ONE definition, because two
    /// callers need it: the delegate that sends it, and the one that says how
    /// long to wait for it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Proper ham etiquette at any speed — "73" plus the SK prosign, never a
    /// bare SK, which feels abrupt and is not how operators sign off. At 25 WPM
    /// and above it extends with the "de JJF" app-callsign signature, which
    /// there is time for once the code is moving. The trailing "ee" is the
    /// friendly hand-wave close.
    /// </para>
    /// <para>
    /// <b>The 25 WPM step is a cliff, and it is why #143 could not be fixed
    /// with a bigger constant.</b> The string roughly DOUBLES in length at one
    /// word per minute faster, so the farewell gets longer exactly where the
    /// keying got quicker. Anything sizing a timeout has to ask this method
    /// rather than assume; a duration derived from speed alone is wrong on one
    /// side of the step whichever side it was measured on.
    /// </para>
    /// <para>
    /// One utterance, not two calls — bracket syntax renders it as a single
    /// continuous PARIS-spaced waveform. Sending "73" and then the prosign
    /// separately puts a queue-boundary gap in the middle that does not match
    /// standard word spacing (BUG-061).
    /// </para>
    /// </remarks>
    private static string FarewellText(int speedWpm)
        => (speedWpm >= 25 ? "73 de JJF" : "73") + " <SK> ee";

    // Sprint 26 Phase 3: tracks the session we're currently subscribed to so we can
    // unsubscribe cleanly when ActiveSession changes. Only one subscription at a time
    // (matches the N=1 coordinator reality for Sprint 26; Sprint 28+ tabbed UI will
    // need per-session subscriptions for each tab).
    private Radios.SmartLink.IWanSessionOwner? _subscribedSession;
    /// <summary>
    /// Previous SmartLink session status, so a transition can be judged by
    /// where it came FROM. Connected arriving after Reconnecting is news;
    /// Connected arriving after nothing is plumbing.
    /// </summary>
    /// Null until the first transition: "never seen" is NOT the same as "was
    /// disconnected". Initialising this to Disconnected would have made the
    /// very first bring-up look like a recovery and announce itself, which is
    /// the exact noise this suppression exists to remove.
    private Radios.SmartLink.SessionStatus? _lastSessionStatus;

    private readonly EventHandler<Radios.SmartLink.SessionStatus> _sessionStatusHandler;

    /// <summary>
    /// Main initialization sequence — replaces Form1_Load.
    /// Called once when the window first renders.
    ///
    /// Init order (matches Form1_Load):
    ///   1. Screen reader greeting
    ///   2. Status bar setup              — Phase 8.2
    ///   3. Config load (GetConfigInfo)   — Phase 8.1 (wired here)
    ///   4. UI Mode upgrade prompt        — Phase 8.5
    ///   5. Station name / window title   — Phase 8.1 (wired here)
    ///   6. Operator change handler       — Phase 8.1
    ///   7. Radio open                    — Phase 8.2+
    ///   8. Menu construction             — Phase 8.5
    ///   9. Logging panel build           — Phase 8.8
    ///  10. Apply UI mode                 — Phase 8.5
    /// </summary>
    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Tracing.TraceLine("MainWindow_Loaded: starting init", System.Diagnostics.TraceLevel.Info);

        // Welcome speech is now triggered by ShellForm.OnShown() calling SpeakWelcome(),
        // so it fires after the window is visible and the screen reader can hear it.

        // Update status
        StatusText.Text = Radios.Lexicon.Get("connect.home.status_ready_no_radio");

        // Sprint 29 Track D — auto-update launch + periodic check.
        StartUpdaterAutoCheck();

        Tracing.TraceLine("MainWindow_Loaded: init complete", System.Diagnostics.TraceLevel.Info);
    }

    /// <summary>
    /// Called by ShellForm.OnShown() after the window is visible on screen.
    /// Screen reader speech only works reliably after the window is visible.
    /// </summary>
    public void SpeakWelcome()
    {
        _homeWelcomed = true;   // #1453: Home's landings may say a cancelled connect's sentence from here on

        // First moment the application owns a visible top-level window, which
        // is the precondition the UI Automation speech channel cannot do
        // without. Speech itself came up long before this, during startup, so
        // this is the earliest point a Narrator user can be reached at all.
        //
        // No-op whenever we already have a real screen reader — this only
        // rescues the case where we settled for a raw synthesiser that would
        // otherwise talk over the reader that IS running.
        if (Radios.ScreenReaderOutput.TryUpgradeChannel())
        {
            JJTrace.Tracing.TraceLine(
                "Speech channel upgraded once the main window was shown.",
                System.Diagnostics.TraceLevel.Info);
        }

        // An ARRIVAL, not a greeting. By the time this is heard the operator
        // has navigated the connect dialog and connected a radio, so "welcome"
        // would be describing a moment well past. What is useful here is where
        // they landed and in which tuning mode. The greeting proper is spoken
        // at launch - see ScreenReaderOutput.SpeakGreeting.
        //
        // Fires whenever Home becomes visible, INCLUDING when the connect
        // dialog was cancelled and there is no radio at all, which is another
        // reason it cannot be a connect announcement.
        // Sprint 30 Track A — the first moment "no radio" is a fact rather than
        // "not yet": the connect flow ran synchronously during startup and has
        // returned by the time the shell is shown. If it produced no radio,
        // Home becomes the rescue page before anything below moves focus.
        EnterRescueModeIfNoRadio();

        // The arrival named the tuning mode until #1430 (2026-12-16) removed
        // the modes. DRAFT wording, awaiting Codex.
        string message = Radios.Lexicon.Get(
            _rescueMode ? "connect.home.arrival_no_radio" : "connect.home.arrival");

        // Ordering policy (live find 2026-08-04): with a startup advisory on
        // screen, this line used to talk over the dialog — and worse, the
        // FreqOut focus grab below yanked keyboard focus OUT of the modal and
        // back into the main window, which is how a Tab came to speak slice
        // state behind an open advisory. While the advisory chain is active,
        // BOTH the speech and the focus grab wait their turn; the chain
        // replays them when the last advisory closes.
        // #194, served by #253's register rather than by a second list of its
        // own: if instrumentation the operator cannot see is switched on, this
        // is the moment to say so. Null whenever nothing silent-and-costly is
        // running, which is the ordinary case, so an ordinary launch is
        // unchanged.
        //
        // HERE and not at launch proper, for the reason InitializeApplication
        // already records: a screen reader flushes its queue on every window
        // change, the whole connect flow is window changes, and an utterance
        // made before Home arrives would never survive to be heard. This is
        // the first announcement that does survive, so the notice rides
        // directly behind it — and inherits the advisory-parking policy for
        // free rather than inventing a second one.
        string? runningNotice = ReadRunningNotice();

        // #1306: the no-callsign reminder is decided here, once per launch.
        // When it takes the turn now, Home's focus grab and arrival wait
        // behind it like an advisory's (MainWindow.CallsignReminder.cs).
        bool reminderFirst = TakeCallsignReminderTurnAtWelcome();

        // Land on the frequency display at startup — or on the rescue page's
        // first button when there is no radio and the display is collapsed.
        // The grab waits while an advisory is up (it would yank keyboard
        // focus out of the modal); the chain replays it when the last
        // advisory closes.
        if (_advisorySequenceActive)
            _welcomeFocusPending = true;
        else
            FocusHome();

        // #511 — Home arrives LAST, once the connect settles. With a connect
        // in flight the arrival is held by the briefing and released behind
        // the composed connect statement, and the running-instrumentation
        // notice becomes one clause of that statement (its size and start
        // time stay in the reference). With no connect in flight — the
        // startup connect was cancelled or failed and Home is the rescue
        // page — both speak now, because Home IS the settled place the
        // operator is. Until 2026-09-02 the arrival spoke here, 250 ms after
        // the shell was shown, which put it in the MIDDLE of the connect
        // narration with profile talk on both sides of it.
        bool Arrive() => RequestWelcomeArrival(message, runningNotice);
        // #1306: behind the reminder when it has the floor, replayed when it closes.
        if (reminderFirst) _pendingArrival = Arrive;
        else
        {
            // #1453: a cancelled connect's sentence, after the focus above.
            SayCarriedAtConfirmedLanding("ahead of Home's arrival");
            Arrive();
        }
    }

    /// <summary>
    /// Home's arrival at the welcome, and the running-instrumentation notice
    /// behind it. True only when the where-you-are sentence was admitted for
    /// speech now (<see cref="Radios.ConnectBriefing.RequestHomeArrival"/>):
    /// not when it is held for a connect settle, not when it waits for the
    /// operator to come back from another program (#1550), and not when the
    /// operator's verbosity setting keeps it back.
    /// </summary>
    private bool RequestWelcomeArrival(string message, string? runningNotice)
    {
        // Read again when it is said: the recording may have ended or begun by then.
        if (ArrivalWaitsForReturn(message, NoteInstrumentationOnReturn))
        {
            // These wait with it, and outlive it if it is never said (#1578, #1445).
            DamagedAudioSettingsNotice.SayIfDue();
            NoteSystemWideKeysLeft();
            return false;
        }
        bool admitted = Radios.ConnectBriefing.Current.RequestHomeArrival(message, Radios.VerbosityLevel.Terse);
        NoteRunningInstrumentation(runningNotice);
        DamagedAudioSettingsNotice.SayIfDue();   // #1445
        NoteSystemWideKeysLeft();
        return admitted;
    }

    private static void NoteInstrumentationOnReturn() => NoteRunningInstrumentation(ReadRunningNotice());

    /// <summary>
    /// A system-wide key left to another program at start is said behind
    /// Home's arrival, once a launch (#1578). Critical, because the key will
    /// do nothing for us and nothing else would say so. It belongs to the
    /// program, so a connect that fails or another radio chosen does not lose
    /// it, and it is not said for a key the operator has changed by then.
    /// </summary>
    private static void NoteSystemWideKeysLeft()
    {
        if (SystemWideKeys.TakeLeftNotice() is not { } left) return;
        Radios.ConnectBriefing.Current.Note(new Radios.ConnectFact(
            Radios.ConnectFactKind.SystemWideKeyLeft, left, left,
            Radios.VerbosityLevel.Critical, Radios.Speech.SpeechSubject.SystemWideKeyLeft) { OfTheProgram = SystemWideKeys.LeftNotice });
    }

    private static string? ReadRunningNotice()
    {
        try { return Radios.RunningCostRegister.DescribeNotableForSpeech(); }
        catch { return null; /* never let a diagnostics read cost somebody their arrival announcement */ }
    }

    private static void NoteRunningInstrumentation(string? runningNotice)
    {
        if (runningNotice == null) return;
        // Critical because the operator did not ask and cannot see it.
        // Brief at connect because "Recording is on." is the part that
        // changes what they do next; the rest is reference.
        Radios.ConnectBriefing.Current.Note(new Radios.ConnectFact(
            Radios.ConnectFactKind.RunningInstrumentation,
            runningNotice,
            Radios.Lexicon.Get("logging.running.startup_brief"),
            Radios.VerbosityLevel.Critical,
            Radios.Speech.SpeechSubject.RunningInstrumentation));
    }

    /// <summary>
    /// Home's where-you-are sentence after a connect cancelled with another
    /// program now in front: nothing is said over that program, and the
    /// sentence joins the cancelled one for the return (#1550). False, and the
    /// caller says it, in every other case.
    /// </summary>
    private bool ArrivalWaitsForReturn(string sentence, Action? behind = null) =>
        AwayWithACancelledConnect() && Radios.ConnectBriefing.Current.HoldArrivalForReturn(sentence, behind);

    /// <summary>A cancelled connect's sentence waits, and another program is in front.</summary>
    private bool AwayWithACancelledConnect() =>
        Radios.ConnectBriefing.Current.CarriedState != Radios.ConnectBriefing.CarriedEndingState.None
        && ForegroundForTheCarriedSentence() == Radios.CarriedLanding.Front.Elsewhere;

    /// <summary>
    /// Sprint 22 Phase 8: Speak radio status after connect. Delayed 1.5s to let
    /// FlexLib populate slice data. Called at the end of PowerNowOn().
    /// </summary>
    private void SpeakConnectStatus()
    {
        FlexBase? arrived = RigControl;
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            await System.Threading.Tasks.Task.Delay(1500);
            Dispatcher.Invoke(() =>
            {
                if (RigControl == null || !ReferenceEquals(RigControl, arrived)) return;
                if (!arrived.IsConnected)
                {
                    arrived.ConnectSentenceFellBackToConnectionOnly();
                    BriefingEndsWithoutRadio();
                    return;
                }

                string model = RigControl.RadioModel;
                string connType = Radios.Lexicon.Get(RigControl.RemoteRig
                    ? "connect.home.link_smartlink" : "connect.home.link_local");

                // #510 — this is the SETTLE moment, and the briefing composes
                // from here. The lead names the radio, the link and the slice
                // count; the four-slice census it used to carry (267
                // characters, 21 seconds of speech this morning) is a
                // reference, not an announcement — it goes into the
                // briefing's reference and stays a keypress away in Speak
                // Status and the Status dialog.
                //
                // Slices may not have populated yet even after the 1.5s delay
                // (until #348 the fallback also said "no active slice" — untrue
                // within two seconds). Name the connection alone in that case
                // and trust subsequent operations to reveal slice state as the
                // user navigates.
                string lead;
                string? censusFull = null;
                int numSlices = RigControl.MyNumSlices;
                if (numSlices > 0)
                {
                    string slices = numSlices == 1
                        ? Radios.Lexicon.Get("connect.briefing.slice_one")
                        : Radios.Lexicon.Get("connect.briefing.slices", ("count", numSlices));
                    lead = Radios.Lexicon.Get("connect.briefing.lead",
                        ("model", model), ("connType", connType), ("slices", slices));
                    // Displayed, never spoken: the briefing keeps it for the
                    // Status dialog's At connect section, so the radio's letters.
                    censusFull = Radios.RadioStatusBuilder.BuildConnectCensusForDisplay(RigControl, model, connType);
                }
                else
                {
                    lead = Radios.Lexicon.Get("connect.briefing.lead_no_slices",
                        ("model", model), ("connType", connType));

                    // #359 — this sentence carries no slice information, so
                    // the census it would have covered becomes the only slice
                    // announcement there will be. Release it. The release
                    // always beats the settle it must un-suppress: reaching
                    // this branch means no slice had arrived by now, so no
                    // settle timer has started yet.
                    RigControl.ConnectSentenceFellBackToConnectionOnly();
                }

                // A startup advisory may be up (or about to be) — settling now
                // would speak the whole statement over the dialog the user is
                // reading. Park the settle; RunStartupAdvisories runs it when
                // the last advisory closes. One policy for every bring-up
                // path: the Home arrival and the instrumentation notice are
                // already inside the briefing, so parking the settle parks
                // them with it.
                if (_advisorySequenceActive)
                {
                    _pendingSettle = (lead, censusFull);
                    return;
                }
                Radios.ConnectBriefing.Current.Settle(lead, censusFull);
            });
        });
    }

    /// <summary>
    /// The radio that arrived has gone before the connect was summed up
    /// (#1596): that is not said, and Home speaks for itself again.
    /// </summary>
    private static void BriefingEndsWithoutRadio()
    {
        Radios.ConnectBriefing.Current.RadioGone();
        Radios.ConnectBriefing.Current.FlowEndedWithoutRadio();
    }

    /// <summary>
    /// Called by the parent ShellForm before closing to run the VB-side exit sequence.
    /// Returns true to allow close, false to cancel (e.g., unsaved QSO).
    /// </summary>
    public bool RequestShutdown()
    {
        if (_isClosing)
            return true;

        Tracing.TraceLine("MainWindow.RequestShutdown: starting shutdown", System.Diagnostics.TraceLevel.Info);

        // Run VB-side exit sequence (prompts, cleanup, radio close)
        if (AppExitCallback != null && !AppExitCallback())
        {
            Tracing.TraceLine("MainWindow.RequestShutdown: exit cancelled by user", System.Diagnostics.TraceLevel.Info);
            return false;
        }

        _isClosing = true;
        CloseCarriedLanding("the application is shutting down");   // #1453 repair 6

        try
        {
            UnwireRadioEvents();
            Tracing.TraceLine("MainWindow.RequestShutdown: shutdown complete", System.Diagnostics.TraceLevel.Info);
        }
        catch (System.Exception ex)
        {
            Tracing.TraceLine($"MainWindow.RequestShutdown error: {ex.Message}", System.Diagnostics.TraceLevel.Error);
        }

        return true;
    }

    /// <summary>
    /// Delegate to close the parent ShellForm. Set by ApplicationEvents.vb.
    /// </summary>
    public Action? CloseShellCallback { get; set; }

    /// <summary>
    /// Callback to wire FreqOutHandlers delegate properties from VB.NET globals.
    /// Set by ApplicationEvents.vb. Called when handlers are first created in
    /// SetupFreqout(), or, when they were created first, at the moment it is set.
    /// </summary>
    /// <remarks>
    /// #346 repair one (Codex N1): ApplicationEvents.vb sets this after
    /// InitializeApplication returns, and that call starts the first connect,
    /// whose power-on can reach the UI thread and create the handlers before
    /// it does. The handlers were then never wired for the whole session: no
    /// saved steps loaded, nothing saved, no filter presets, no band memory.
    /// Replaying on assignment makes the order not matter; the callback still
    /// runs exactly once per handler object.
    /// </remarks>
    public Action<FreqOutHandlers>? FreqOutHandlersWireCallback
    {
        get => _freqOutHandlersWireCallback;
        set
        {
            _freqOutHandlersWireCallback = value;
            if (value != null && _freqOutHandlers != null) value(_freqOutHandlers);
        }
    }

    private Action<FreqOutHandlers>? _freqOutHandlersWireCallback;

    /// <summary>
    /// The operator's remembered tuning steps (#346), set by ApplicationEvents.vb
    /// at startup, before any connect. With a radio the handlers' steps are the
    /// live ones and save through it; with none, Settings reads and writes the
    /// steps here, on the operator's record, which the next connect loads.
    /// </summary>
    public StepSizeMemory? StepMemory { get; set; }

    /// <summary>Settings' fallback when there is neither a radio nor an operator: as before.</summary>
    internal const int SettingsFallbackCoarseStep = 1000, SettingsFallbackFineStep = 10;

    /// <summary>
    /// The steps Settings shows: the handlers' with a radio, the operator's
    /// saved ones without (#346 repair one, Codex B1: this was the handlers'
    /// or 1000 Hz and 10 Hz, so with no radio Settings showed numbers nobody
    /// chose and the next connect would not use).
    /// </summary>
    internal (int Coarse, int Fine) StepSizesForSettings()
    {
        if (_freqOutHandlers != null) return (_freqOutHandlers.CoarseTuneStep, _freqOutHandlers.FineTuneStep);
        return StepMemory?.CurrentSteps() ?? (SettingsFallbackCoarseStep, SettingsFallbackFineStep);
    }

    /// <summary>
    /// The steps Settings committed: to the handlers with a radio (which saves
    /// them), else onto the operator's record, which the next connect loads
    /// (#346 repair one, Codex B1; settings are intents, kept with or without
    /// a radio). A step that is not positive keeps what was there, as the
    /// handlers' own setters do.
    /// </summary>
    internal void ApplyStepSizesFromSettings(int coarseStep, int fineStep)
    {
        if (_freqOutHandlers != null)
        {
            _freqOutHandlers.ApplyStepSizes(coarseStep, fineStep, speak: false);
            return;
        }
        var saved = StepMemory?.CurrentSteps();
        if (saved == null) return;   // no operator: nowhere to keep them
        StepMemory!.Note(coarseStep > 0 ? coarseStep : saved.Value.Coarse,
                         fineStep > 0 ? fineStep : saved.Value.Fine);
    }

    /// <summary>
    /// Callback to set filter presets on the NativeMenuBar.
    /// Set by ShellForm constructor. Called from FreqOutHandlersWireCallback
    /// so presets are available before the menu rebuild in PowerNowOn.
    /// </summary>
    public Action<Radios.FilterPresets>? SetNativeMenuFilterPresetsCallback { get; set; }

    #region PollTimer — Phase 8.4

    /// <summary>
    /// Poll interval in milliseconds. Matches Form1.pollTimerInterval (100ms = 10 FPS).
    /// </summary>
    private const int PollTimerIntervalMs = 100;

    /// <summary>
    /// WPF DispatcherTimer replacing System.Windows.Forms.Timer.
    /// Fires on UI thread — no InvokeRequired checks needed.
    /// </summary>
    private DispatcherTimer? _pollTimer;

    /// <summary>
    /// List of RadioComboBox controls to poll each tick.
    /// Matches Form1.combos list pattern.
    /// </summary>
    private readonly List<RadioComboBox> _comboControls = new();

    /// <summary>
    /// List of controls to enable/disable based on radio power state.
    /// Matches Form1.enableDisableControls pattern.
    /// </summary>
    private readonly List<UIElement> _enableDisableControls = new();

    /// <summary>
    /// Track whether radio power is on — gates the update cycle.
    /// </summary>
    private bool _radioPowerOn;

    /// <summary>
    /// Whether the radio session is up and taking commands: FlexBase's power
    /// status, kept by <c>PowerNowOn</c>, <c>PowerNowOffInternal</c> and
    /// <c>UnwireRadioEvents</c>. Read-only, and the one source for the VB
    /// side's <c>Power</c> (#1364), which nothing had set since February:
    /// a second copy is exactly what broke, so the VB side reads this one.
    /// </summary>
    public bool RadioPowerOn => RadioIsOnHome;

    /// <summary>
    /// The radio is powered on and its connection has not fallen: the question
    /// for anything that would ask the radio to do something. After a drop the
    /// flag alone stays set, because nobody has closed the radio, and a second
    /// power-on would be read as a new connect. What ends a transmission asks the flag,
    /// or nothing at all.
    /// </summary>
    private bool RadioIsOnHome => _radioPowerOn && !HomeRadioFell;

    /// <summary>
    /// A key that would start a transmission has no radio to start one on: the
    /// connection fell and nothing is being sent. Letting a key go, and ending
    /// a transmission still up, are not this.
    /// </summary>
    private bool NothingToKeyAfterDrop =>
        HomeRadioFell && _pttController?.State is null or PttSafetyController.PttState.Idle;

    /// <summary>
    /// PTT safety controller — manages TX hold, lock, timeout warnings, hard kill.
    /// Created when radio connects, disposed on disconnect.
    /// </summary>
    private PttSafetyController? _pttController;

    /// <summary>
    /// Guards against repeated PttDown calls from key-repeat.
    /// Set true on first Ctrl+Space down, cleared on key-up.
    /// </summary>
    private bool _pttKeyDown;

    /// <summary>
    /// Absorbs the synthetic key-release pairs a screen reader may substitute
    /// for a held Ctrl+Space, so a held PTT stays keyed (#216). Inert until it
    /// has seen the synthetic signature — under NVDA, which passes real holds
    /// through, every release is immediate exactly as before. See
    /// <see cref="Radios.PttHoldFilter"/> for the whole story.
    /// </summary>
    private readonly Radios.PttHoldFilter _pttHoldFilter = BuildPttHoldFilter();

    /// <summary>
    /// A push-to-talk key held when the radio's connection fell stays dead
    /// until it is let go (#596): a reconnect never inherits a transmit intent
    /// from before the drop. Consulted by every door before its own gate, so
    /// a held key's repeats and a screen reader's synthesised pairs are
    /// swallowed while the radio is gone and after it comes back alike. Never
    /// disarmed at teardown, because what it remembers is the operator's
    /// finger, not the rig.
    /// </summary>
    private readonly Radios.PttHeldThroughDrop _pttHeldThroughDrop = new Radios.PttHeldThroughDrop();

    /// <summary>
    /// Hand the filter the two things it cannot work out for itself: this
    /// machine's keyboard repeat delay, and a way to ask Windows whether the
    /// space bar is physically down.
    ///
    /// The repeat delay is the load-bearing half. The first shipped version of
    /// the filter used one learned window for both the first gap of a press
    /// (the repeat delay) and the gaps inside a repeat stream (about half
    /// that), so it trained itself down to the smaller number and then chopped
    /// the start of every press — measured three times on one held key,
    /// 2026-08-26. Reading the operator's own setting is what makes the fix
    /// something other than a constant that happened to work on one desk.
    /// </summary>
    private static Radios.PttHoldFilter BuildPttHoldFilter()
    {
        var f = new Radios.PttHoldFilter();
        f.SetKeyRepeatDelay(Radios.KeyRepeatTiming.DelayMs());
        f.PhysicalKeyDown = () => Radios.PhysicalKeyState.IsDown(Radios.PhysicalKeyState.VkSpace);
        return f;
    }

    /// <summary>
    /// Runs a deferred PTT release to ground when no synthetic re-down
    /// arrived to cancel it. One timer, restarted per deferral.
    /// </summary>
    private DispatcherTimer? _pttDeferTimer;

    /// <summary>One Error-level trace line when the filter first arms.</summary>
    private bool _pttFilterArmTraced;

    /// <summary>
    /// One Error-level trace line the first time the physical key state
    /// contradicts the reader's release. It answers a question this design
    /// deliberately does not depend on — whether Windows' own key state
    /// survives a synthesising reader — so it is worth saying loudly once.
    /// </summary>
    private bool _pttProbeExtensionTraced;

    /// <summary>
    /// The app ended a push-to-talk hold the operator may still be pressing
    /// (Unified takes, round five, 7a): a reference recording reached its end
    /// under Ctrl+Space, and the app let go of its own key. Until the
    /// operator really lets go, the hold filter goes on reading the key as
    /// held, so a down it reads as the hold continuing keys nothing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why it is needed under one reader and not the other.</b> NVDA passes
    /// a held key through, and its repeats never reach the edges as presses,
    /// so a hold the app ended stays ended until a real release and a new
    /// press. JAWS delivers a held key as down/up PAIRS about 250 ms apart
    /// (<see cref="Radios.PttHoldFilter"/>), each down a fresh event. Without
    /// this, the next synthetic up only cleared the repeat guard once the
    /// controller had left the hold, and the next synthetic down was a new
    /// press: the radio keyed again about a quarter of a second after the
    /// reference ended, and once the radio had received, on the desk
    /// microphone.
    /// </para>
    /// <para>
    /// <b>The filter decides, as it does for every hold.</b> While this is
    /// set, ups go to the filter exactly as they do in a hold; a down the
    /// filter reads as <c>ContinueHold</c> is swallowed, as it always was. The
    /// latch ends silently at the release the filter confirms (an up passed
    /// straight through, or a deferral no re-down claimed), and a down the
    /// filter reads as a fresh <c>Press</c> keys as normal. No second
    /// synthetic-pair test is written here.
    /// </para>
    /// <para>
    /// <b>It is set wherever the app ends a HOLD the operator may still be
    /// pressing, and forgotten only where nothing is held.</b> A reference's
    /// end, a dialog's window loss (#900), the fifteen-minute limit, the kill
    /// and the reflected-power cut (#1020, #1089), and Escape on Home or in a dialog and the radio
    /// turning transmit off on its own (#1089, through
    /// <see cref="EndTransmitOutsideTheEdges"/>) all LATCH a hold, because
    /// under JAWS the next synthetic down of the same held key would otherwise
    /// key again. <see cref="ResetPttInput"/> clears it, and runs where no key
    /// is held (those same doors ending a lock) and where the radio closes or
    /// drops.
    /// </para>
    /// </remarks>
    private bool _pttHoldEndedByApp;

    /// <summary>
    /// The door whose hold <see cref="_pttHoldEndedByApp"/> latched (round five
    /// repair, 7h-3), so a dialog's window loss clears only its own door's
    /// latch. Read with the latch, never alone.
    /// </summary>
    private PttDoor _pttLatchDoor;

    /// <summary>
    /// Current PTT configuration. Set during radio connect, used by Settings dialog.
    /// </summary>
    internal PttConfig? CurrentPttConfig { get; private set; }

    /// <summary>
    /// Audio output configuration (earcon device, meter tones). Loaded at radio connect.
    /// </summary>
    public AudioOutputConfig? CurrentAudioConfig { get; set; }

    private NoiseController? _noise;
    private FlexNoiseRadio? _noiseRadio;
    private FlexBase? _noiseRadioRig;

    /// <summary>
    /// The one noise reduction controller (Sprint 49 Track E, E4): the Audio
    /// menu, the Home expander and the JJ key's noise layer all call this,
    /// so the four roads agree. Created once and kept for the app's life; it
    /// reaches the radio, the pipeline and the config through these lambdas,
    /// so it never holds a stale one.
    /// </summary>
    public NoiseController Noise => _noise ??= CreateNoiseController();

    private NoiseController CreateNoiseController()
    {
        var noise = new NoiseController(new DenoiseEngineCatalog(),
            () =>
            {
                var rig = RigControl;
                if (rig == null) return null;
                if (!ReferenceEquals(rig, _noiseRadioRig)) { _noiseRadio = new FlexNoiseRadio(rig); _noiseRadioRig = rig; }
                return _noiseRadio;
            },
            () => FieldsPanel?.AudioPipeline,
            () => CurrentAudioConfig,
            PersistDspSettings,
            new ScreenReaderNoiseSpeaker(),
            new RadioConfigNoiseIntents(),
            new TimerNoiseScheduler(a => Dispatcher.BeginInvoke(a)),
            new MeasuredNnrCwCost());
        noise.PresetStore = new FilePresetStore(() => OpenParms == null ? null : (OpenParms.ConfigDirectory, OpenParms.GetOperatorName()));
        noise.TransmitChain = new RigTransmitChain(() => RigControl);
        // The favourites are shared, the same for every radio (Sprint 49 words, S2): every change lands in the
        // settings root's one audioConfig.xml, with a radio or without (PersistDspSettings needs the pipeline),
        // through the one writer, which applies only the change and keeps another instance's (the words repair).
        noise.PersistFavourites = (before, after) => AudioOutputConfig.WriteNoiseFavourites(Radios.RadioConfig.AppDataRoot, before, after);
        // A dialog's answer as it closes is said once focus has landed (Sprint 49
        // Track H2 bench round, item 2).
        noise.AfterWindowSettles = say => WindowSettledSpeech.After(Dispatcher, say);
        // A renamed transmit noise setup: every microphone that named it follows
        // (Track H's contract, Sprint 49 Track H2's Manage setups).
        noise.RepointMicrophones = (radioId, from, to) =>
        {
            if (OpenParms == null) return 0;
            string dir = OpenParms.ConfigDirectory, op = OpenParms.GetOperatorName();
            var store = Radios.MicrophoneProfileStore.Load(dir, op);
            int changed = store.RepointNoiseSetup(radioId, from, to);
            // The save's answer matters (repair round 1, item 10): a microphone
            // store that did not land leaves the old pointer on disk, so the
            // controller puts the rename back.
            if (changed > 0 && !store.Save(dir, op)) return NoiseController.RepointNotSaved;
            return changed;
        };
        WdspHost.Default.StateChanged += (s, e) =>
            Dispatcher.BeginInvoke(() => noise.OnHelperStateChanged(e.Change, e.Engines));
        // This machine's model costs remembered: a CW model chosen before the
        // first measurement is looked at once more (Sprint 49 Track K2, X1).
        WdspHost.Default.ModelCostsRemembered += (s, e) =>
            Dispatcher.BeginInvoke(() => noise.OnModelCostsRemembered());
        return noise;
    }

    /// <summary>The transmit chain's half of a preset, through the live radio.</summary>
    private sealed class RigTransmitChain : ITransmitChainAccess
    {
        private readonly Func<FlexBase?> _rig;
        public RigTransmitChain(Func<FlexBase?> rig) => _rig = rig;
        public void Apply(Radios.AudioChainPreset preset) { if (_rig() is { } rig) preset.ApplyTo(rig); }
        public Radios.AudioChainPreset Capture(string name) =>
            _rig() is { } rig ? Radios.AudioChainPreset.CaptureFrom(rig, name) : new Radios.AudioChainPreset(name);
    }

    /// <summary>
    /// Persist the current PC output volume (Audio Arc Track A). Called by the
    /// menu handler and the leader volume mode after an adjustment so the
    /// setting survives a restart and a crash. Deliberately writes just this
    /// one value plus the existing config — no full engine capture from a hot
    /// path.
    /// </summary>
    /// <remarks>
    /// Nothing else saves it later: there is no save at power-off or at app
    /// close (#1339, the J7 reading). Settings' OK keeps its own slider's value
    /// itself (the commit captures it, then the connected save or
    /// <see cref="AudioOutputConfig.PersistUserScope"/>). With no live config,
    /// before the first power-on of a launch, this saves nothing.
    /// </remarks>
    public void PersistPcOutputVolume()
    {
        if (CurrentAudioConfig == null || OpenParms == null) return;
        int volume = Radios.FlexBase.PcOutputVolumeDbSetting;
        _volumeNotSaved.Note(AudioOutputConfig.UpdateSaved(OpenParms.ConfigDirectory, c => c.PcOutputVolumeDb = volume, CurrentAudioConfig));
    }

    private readonly ChoiceNotSavedNotice _volumeNotSaved = new();
    private readonly ChoiceNotSavedNotice _audioChoiceNotSaved = new();

    /// <summary>Save what was changed in the settings in use, now. A save that does not land is said once the changes stop.</summary>
    private void SaveAudioChoices()
    {
        if (CurrentAudioConfig != null && OpenParms != null)
            _audioChoiceNotSaved.Note(CurrentAudioConfig.Save(OpenParms.ConfigDirectory));
    }

    /// <summary>
    /// S17 (ruled 2026-11-18 21:35): a transmit noise choice changed; save the
    /// live choices the way <see cref="PersistDspSettings"/> saves receive's,
    /// immediately, into the same app-wide file. Works with no radio: before
    /// the first connect the root file itself is updated.
    /// </summary>
    private void OnTransmitNoiseIntentChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(OnTransmitNoiseIntentChanged)); return; }
        PersistTransmitNoiseSettings();
    }

    /// <summary>Save the live transmit noise choices (S17). Nothing is written when they are unchanged.</summary>
    public void PersistTransmitNoiseSettings()
    {
        try { TransmitNoiseConfig.Persist(CurrentAudioConfig, Radios.RadioConfig.AppDataRoot); }
        catch (Exception ex) { Trace.WriteLine("PersistTransmitNoiseSettings failed: " + ex.Message); }
    }

    /// <summary>
    /// DSP controls track (2026-08-11): capture the PC-side noise reduction
    /// state (toggles, strengths, floor, voice-only) from the live pipeline
    /// into the audio config and save it, so the settings survive a restart —
    /// the six config fields existed since Phase 20 but nothing ever wrote
    /// them. Called from every surface that changes a PC NR value (panel
    /// fields, leader toggles, menu items, Noise Profiles dialog). Same
    /// hot-path discipline as PersistPcOutputVolume: one small file, saved
    /// immediately so a crash doesn't lose the operator's dialed-in DSP.
    /// </summary>
    public void PersistDspSettings()
    {
        if (CurrentAudioConfig == null || OpenParms == null) return;
        // With no pipeline (after a disconnect) the config still holds the choice
        // just made, the processor's for one, and nothing else would save it.
        if (FieldsPanel?.AudioPipeline is { } pipeline) ReceiveDenoiseConfig.TakeForSaving(CurrentAudioConfig, pipeline);
        SaveAudioChoices();
    }

    /// <summary>
    /// Returns PTT status text for the Speak Status hotkey, or null if PTT is idle.
    /// </summary>
    public string? GetPttStatusText() => _pttController?.GetSpokenStatus();
    /// <summary>Push to talk, for the Speak Status key's whole sentence (#1419, repair round 5): its lead follows the radio's report of our key.</summary>
    internal PttSafetyController? PttControllerForStatus => _pttController;
    public string? GetFilterEdgeStatus() => _freqOutHandlers?.FilterEdgeStatus;

    // Menu → handler bridge for the Slice > Tuning submenu. After tuning unity
    // (Sprint 29 Track F) the only remaining bridge is "Speak Current Step",
    // since coarse/fine no longer toggle and the step lists no longer cycle.
    // The Settings dialog is the canonical place to change step values.

    /// <summary>Menu: announce current coarse + fine step sizes.</summary>
    public void TuningMenuSpeakStep() => _freqOutHandlers?.SpeakCurrentStepFromMenu();

    /// <summary>
    /// The tuning part of Speak Status and the Status dialog: the two step
    /// sizes, e.g. "Coarse 5 kilohertz, fine 100 hertz".
    /// </summary>
    /// <remarks>
    /// It named the tuning mode until #1430 (2026-12-16) removed the modes, in
    /// two hardcoded English sentences; the design puts the two step sizes in
    /// its place, said with the sentence Shift+S and the menu already say. The
    /// name is kept so its two callers are untouched; it no longer describes a
    /// mode, and the report says so.
    /// </remarks>
    public string? GetTuningModeStatus()
    {
        if (_freqOutHandlers == null) return null;
        return Radios.Lexicon.Get("settings.tuning.steps_coarse_fine",
            ("coarse", FreqOutHandlers.FormatStepForSpeech(_freqOutHandlers.CoarseTuneStep)),
            ("fine", FreqOutHandlers.FormatStepForSpeech(_freqOutHandlers.FineTuneStep)));
    }

    /// <summary>
    /// The Ctrl+F1 answer for the Home display (#184), resolved live for the
    /// field the cursor is standing in.
    ///
    /// The Frequency field leads with STATE — the digit under the cursor and
    /// the two step values — then reads the field's key map and the universal
    /// Home keys every other Home help answer names. The map rows
    /// come verbatim from KeyInventory, the same table behind the '?' key,
    /// the per-field help dialog, the Keys dialog, the Command Finder and the
    /// exported manifest, so this is not a new hand-maintained copy (#274 is
    /// what the last extra copy cost). Every other field answers with its
    /// '?' text for the same reason: one source, zero new prose.
    /// </summary>
    private string? ComposeFreqOutContextHelp()
    {
        var field = FreqOut.GetFocusedField();
        if (field == null) return null;

        if (field.Key == "Mode") return ModeHelp.ForField(field.Label ?? field.Key, RigControl?.RadioModeList);   // #942
        if (field.Key != "Freq")
            return KeyInventory.SpeakTextFor(field.Key, field.Label ?? field.Key);

        // Binary CurrentVerbosity ternary — Chatty gets connective coaching,
        // everyone gets the full map. The answer itself always speaks: the
        // operator explicitly asked.
        bool chatty = Radios.ScreenReaderOutput.CurrentVerbosity == VerbosityLevel.Chatty;

        // Step values mirror FreqOutHandlers' own defaults if the handler is
        // somehow not built yet — the help must not invent numbers.
        int coarseHz = _freqOutHandlers?.CoarseTuneStep ?? 5000;
        int fineHz = _freqOutHandlers?.FineTuneStep ?? 100;

        return ComposeFrequencyFieldHelp(chatty, coarseHz, fineHz, FreqOut.CurrentStepName("Freq"));
    }

    /// <summary>
    /// The Frequency field's whole Ctrl+F1 answer from the live values
    /// <see cref="ComposeFreqOutContextHelp"/> reads: state, the field's own
    /// map, then the universal Home keys the '?' key and every other field's
    /// Ctrl+F1 name. Static so it can be heard without a window.
    /// </summary>
    internal static string ComposeFrequencyFieldHelp(bool chatty,
        int coarseHz, int fineHz, string? cursorStepName)
        => Radios.TuningContextHelp.ComposeFrequencyField(
            chatty,
            FreqOutHandlers.FormatStepForSpeech(coarseHz),
            FreqOutHandlers.FormatStepForSpeech(fineHz),
            cursorStepName,
            KeyInventory.FrequencyContextRows(),
            KeyInventory.AnywhereInHomeText("Freq"));

    /// <summary>
    /// Returns "frequency readout off" if readout is disabled, null otherwise.
    /// Only report when off — "on" is the default and not notable.
    /// </summary>
    public string? GetFreqReadoutStatus()
    {
        if (_freqOutHandlers == null) return null;
        return _freqOutHandlers.FreqReadoutEnabled ? null : "frequency readout off";
    }

    /// <summary>
    /// Returns meter tone status for Speak Status, e.g. "meter tones on, RX Monitor".
    /// </summary>
    public string? GetMeterStatus()
    {
        if (!MeterToneEngine.Enabled) return null;
        return $"meter tones {MeterToneEngine.CurrentPreset}";
    }

    /// <summary>
    /// Returns active filter preset name, or null if not on a preset.
    /// </summary>
    public string? GetFilterPresetStatus() => _freqOutHandlers?.ActiveFilterPresetStatus;

    /// <summary>
    /// The active filter preset as the Status window SHOWS it, off the
    /// verbosity dial (#983), or null if not on a preset. Speak Status keeps
    /// <see cref="GetFilterPresetStatus"/>, which follows the dial.
    /// </summary>
    public string? GetFilterPresetDisplayedStatus() => _freqOutHandlers?.ActiveFilterPresetDisplayedStatus;

    /// <summary>
    /// The operator changed while a radio is on (#1072): the PTT tab's settings
    /// (time limits, band memory, frequency units) are the new operator's from
    /// now on. They were read once, at power-on, so after Radio, Operators the
    /// previous operator's went on governing the transmitter and the next
    /// Settings OK saved them into the new operator's file. With no radio there
    /// is nothing held: power-on reads the operator in use then. A transmission
    /// under way at the switch keeps the limits it was keyed under: the
    /// controller holds the new settings until it ends (#1072 repair).
    /// </summary>
    public void FollowOperatorPttConfig()
    {
        if (CurrentPttConfig == null || OpenParms == null) return;
        CurrentPttConfig = PttConfig.Load(OpenParms.ConfigDirectory, OpenParms.GetOperatorName());
        _pttController?.UpdateConfig(CurrentPttConfig);
        if (_freqOutHandlers != null)
        {
            _freqOutHandlers.BandMemoryEnabled = CurrentPttConfig.BandMemoryEnabled;
            _freqOutHandlers.FrequencyUnits = CurrentPttConfig.FrequencyDisplayUnits;
        }
        Tracing.TraceLine("FollowOperatorPttConfig: the PTT settings are now " + OpenParms.GetOperatorName() + "'s", TraceLevel.Info);
    }

    /// <summary>
    /// Apply settings changes from the Settings dialog.
    /// Propagates PttConfig to controller, tuning steps to handler, and saves to disk.
    /// </summary>
    /// <param name="committed">The settings the dialog just committed. Used only
    /// when no radio has loaded a config into this window yet: until #1378 the
    /// Morse and braille choices then waited for the first connect, and the
    /// Morse heard during that connect used the old ones.</param>
    internal void ApplySettingsChanges(int coarseStep, int fineStep, AudioOutputConfig? committed = null)
    {
        // Update PttSafetyController with modified config
        if (CurrentPttConfig != null)
            _pttController?.UpdateConfig(CurrentPttConfig);

        // Through ApplyStepSizes rather than assigning the two properties
        // and invoking the save callback here: #302 gave the steps a
        // picker and a pair of ladder keys, and three surfaces writing the
        // same two fields is how one of them quietly grows a different
        // idea of what "apply" means. Settings does not speak — the dialog
        // just closed and the operator knows what they chose. With no radio
        // the steps go onto the operator's record (#346 repair one).
        ApplyStepSizesFromSettings(coarseStep, fineStep);

        // Band memory setting
        if (_freqOutHandlers != null)
        {
            _freqOutHandlers.BandMemoryEnabled = CurrentPttConfig?.BandMemoryEnabled ?? true;
            _freqOutHandlers.FrequencyUnits = CurrentPttConfig?.FrequencyDisplayUnits ?? Radios.FrequencyUnits.Hz;
        }

        // Save PttConfig to disk
        if (CurrentPttConfig != null && OpenParms != null)
            CurrentPttConfig.Save(OpenParms.ConfigDirectory, OpenParms.GetOperatorName());

        // Save LicenseConfig to disk
        if (_freqOutHandlers?.License != null && OpenParms != null)
            _freqOutHandlers.License.Save(OpenParms.ConfigDirectory, OpenParms.GetOperatorName());

        // Save AudioOutputConfig to disk
        if (CurrentAudioConfig != null && OpenParms != null)
        {
            if (committed == null || ReferenceEquals(committed, CurrentAudioConfig))
            {
                CurrentAudioConfig.CaptureFromEngine();
                CurrentAudioConfig.Save(OpenParms.ConfigDirectory);
            }
            // A power-on replaced these while Settings was open. Settings holds, and has just put
            // in use, the older ones: only what was changed there is taken, and the save that
            // follows this (PersistUserScope) writes only that.
            else CurrentAudioConfig.TakeChangesOf(committed);
        }

        // Re-apply braille config to the engine so Settings changes take effect
        // without requiring a reconnect. PowerOn also applies these at connect
        // time; this covers the Settings-while-running case.
        var applied = CurrentAudioConfig ?? committed;
        if (applied != null)
        {
            _brailleEngine.Enabled = applied.BrailleEnabled;
            _brailleEngine.CellCount = applied.BrailleCellCount;
            _brailleEngine.EnabledFields = (BrailleFields)applied.BrailleFields;
            _brailleEngine.UpdateTimerState();
        }

        // Re-apply CW notification config so Settings changes (speed WPM,
        // sidetone frequency, enable toggle, mode-announce toggle) take effect
        // at runtime. PowerOn applies these at connect; this covers the
        // Settings-while-running case, same as the braille pattern above.
        if (applied != null)
        {
            ApplyCwNotifierSettings(applied);
            Radios.ScreenReaderOutput.SpeakConnectionProgressEnabled = applied.SpeakConnectionProgress;
        }

        // Reflect any "Show panadapter" change immediately (toggle acts live)
        ApplyPanadapterVisibility();
    }

    /// <summary>
    /// Push the operator's CW notification preferences at the notifier and the
    /// screen-reader layer.
    ///
    /// Three call sites used to hold their own copy of these lines — the
    /// constructor, the Settings-while-running path and the connect path — and
    /// Sprint 33 Track F was about to make it nine. Copies of a settings
    /// application drift silently: the one that gets forgotten does not fail,
    /// it quietly keeps yesterday's value, which is the description-drift
    /// defect wearing a different hat. One method, three callers.
    ///
    /// The clamps are deliberately different from each other. Sidetone is
    /// 400–1200 because that is what the settings field promises. Speed is
    /// 10–60: Sprint 26 raised the cap from 30 because CW experts operate at
    /// 35–45 and the PARIS math handles anything decodable, and the floor stays
    /// at 10 because below that the dit lengths are distracting rather than
    /// slow. The RADIO's pitch is deliberately not clamped to the same band —
    /// see MorseNotifier.EffectiveSidetoneHz.
    /// </summary>
    private void ApplyCwNotifierSettings(AudioOutputConfig cfg)
    {
        if (cfg == null) return;
        _morseNotifier.SidetoneHz = Math.Clamp(cfg.CwSidetoneHz, 400, 1200);
        _morseNotifier.SpeedWpm = Math.Clamp(cfg.CwSpeedWpm, 10, 60);
        _morseNotifier.FollowRadioSidetone = cfg.CwPitchFollowsRadio;
        _morseNotifier.MarkVoice = EarconVoices.ResolveCwWaveform(cfg.CwWaveform).Voice;
        Radios.ScreenReaderOutput.CwNotificationsEnabled = cfg.CwNotificationsEnabled;
        Radios.ScreenReaderOutput.CwModeAnnounceEnabled = cfg.CwModeAnnounce;
    }

    /// <summary>
    /// Sync PanadapterPanel.Visibility to CurrentAudioConfig.ShowPanadapter.
    /// Collapsed removes the panel from layout AND the tab order so users
    /// who don't use the waterfall aren't forced to Tab through it. Called
    /// at power-on and after Settings OK.
    /// </summary>
    private void ApplyPanadapterVisibility()
    {
        PanadapterPanel.Visibility = PanadapterShown(RadioIsOnHome, CurrentAudioConfig?.ShowPanadapter)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Is the panadapter on Home? Only with a radio powered on: without one it is
    /// an empty panel to Tab through (#1379). The radio decides first because the
    /// last radio's settings are still held after a disconnect. Pure.
    /// </summary>
    /// <param name="wanted">The operator's setting, or null when none has loaded: shown.</param>
    internal static bool PanadapterShown(bool radioPoweredOn, bool? wanted) => radioPoweredOn && (wanted ?? true);

    /// <summary>
    /// Previous SWR text for change detection.
    /// </summary>
    private string _oldSwr = "";

    /// <summary>
    /// ATU tune timeout timer — stops progress earcon after 15 seconds if no result.
    /// </summary>
    private System.Windows.Threading.DispatcherTimer? _atuTuneTimer;

    /// <summary>
    /// Start or stop the poll timer.
    /// Matches Form1.PollTimer property pattern.
    /// </summary>
    public bool PollTimerEnabled
    {
        get => _pollTimer?.IsEnabled ?? false;
        set
        {
            if (value)
            {
                if (_pollTimer == null)
                {
                    _pollTimer = new DispatcherTimer(DispatcherPriority.Normal)
                    {
                        Interval = TimeSpan.FromMilliseconds(PollTimerIntervalMs)
                    };
                    _pollTimer.Tick += PollTimer_Tick;
                }
                _pollTimer.Start();
                Tracing.TraceLine("PollTimer: started", TraceLevel.Info);
            }
            else
            {
                if (_pollTimer != null)
                {
                    _pollTimer.Stop();
                    _pollTimer.Tick -= PollTimer_Tick;
                    _pollTimer = null;
                    Tracing.TraceLine("PollTimer: stopped", TraceLevel.Info);
                }
            }
        }
    }

    /// <summary>
    /// 100ms poll tick — calls UpdateStatus().
    /// Mirrors Form1.PollTimer_Tick.
    /// </summary>
    private void PollTimer_Tick(object? sender, EventArgs e)
    {
        UpdateStatus();
    }

    /// <summary>
    /// Main status update — called every 100ms when radio is connected.
    /// Reads current rig state and updates all UI controls.
    /// Matches Form1.UpdateStatus() flow.
    /// </summary>
    public void UpdateStatus()
    {
        if (_isClosing)
            return;

        if (RigControl == null || !RigControl.IsConnected)
            return;

        try
        {
            if (_radioPowerOn)
            {
                // Update frequency display
                ShowFrequency();

                // Update all combo controls (Mode, Tuner, etc.)
                foreach (var combo in _comboControls)
                {
                    if (combo.IsEnabled)
                    {
                        combo.UpdateDisplay();
                    }
                }

                // Update rig-dependent fields (DSP controls via WpfFilterAdapter)
                if (RigControl.RigFields != null)
                {
                    RigControl.RigFields.RigUpdate?.Invoke();
                }

                // #1123 (Sprint 49 Track H2): receive noise reduction follows the
                // active slice's mode even when Home's fields are hidden, so it
                // cannot wait for the fields' own poll below.
                _noise?.FollowReceiveMode("the main window's poll");

                // Update screen fields panel (Sprint 14)
                if (FieldsPanel.Visibility == Visibility.Visible)
                {
                    FieldsPanel.PollUpdate();
                }

                // The Logging pane follows the radio and the steps in use
                // (#1429, the steps 6 to 8 repair round, repair 2).
                RefreshLoggingPane();

                // SWR update during manual tuning
                if (OpenParms?.GetSWRText != null &&
                    RigControl.FlexTunerOn &&
                    RigControl.FlexTunerType == FlexBase.FlexTunerTypes.manual)
                {
                    string swrText = OpenParms.GetSWRText();
                    if (swrText != _oldSwr)
                    {
                        _oldSwr = swrText;
                        SetButtonText(AntennaTuneButton, _oldSwr);
                    }
                }
            }

            // Update status bar if FreqOut has changes
            if (FreqOut.Changed)
            {
                FreqOut.Display();
            }
        }
        catch (Exception ex)
        {
            if (!_radioPowerOn)
            {
                Tracing.TraceLine("UpdateStatus: power is off", TraceLevel.Error);
            }
            else
            {
                Tracing.TraceLine($"UpdateStatus error: {ex.Message}", TraceLevel.Error);
                _powerOffCauses.Once(Radios.PowerOffStatus.Cause.StatusUnreadable);   // #564
                PowerNowOffInternal();
            }
        }

    }

    /// <summary>
    /// Enable or disable radio-dependent controls based on power state.
    /// Matches Form1.enableDisableWindowControls().
    /// </summary>
    public void EnableDisableWindowControls(bool enabled)
    {
        // This method used to ALSO write _radioPowerOn, and that side effect
        // is why the connect earcon, the PC-audio policy and the REM ON queued
        // intent never ran once (#369, 2026-08-28): PowerNowOn calls this with
        // true BEFORE its own off→on transition guard, so the guard read a
        // flag this method had already raised and skipped its block on every
        // connect there has ever been. A method named "enable controls" must
        // not own the power lifecycle. The flag is now written only where the
        // power state actually changes: PowerNowOn (up), PowerNowOffInternal
        // and UnwireRadioEvents (down).
        foreach (var control in _enableDisableControls)
        {
            control.IsEnabled = enabled;
        }
        Tracing.TraceLine($"EnableDisableWindowControls: {enabled}", TraceLevel.Info);
    }

    #endregion

    #region Rescue Home — Sprint 30 Track A

    /// <summary>
    /// True while Home is the limited no-radio page.
    ///
    /// <para>The rescue page supersedes per-control gating on Home by
    /// construction: instead of a full Home whose every control has to remember
    /// to check for a radio, the page simply does not offer what cannot work.
    /// A control that is absent cannot lie, and — the part that matters over
    /// time — a control added to Home next year inherits the rule for free,
    /// because it is not on this page at all.</para>
    ///
    /// <para>It is up when the program has started with no radio
    /// (<see cref="EnterRescueModeIfNoRadio"/>), at once after the operator's
    /// own Disconnect (<see cref="DisconnectForOperator"/>), when he asks for it
    /// (<see cref="EnterRescueMode"/>), and three minutes after any other loss of
    /// the radio, a dropped connection included
    /// (<see cref="BeginRescueCountdown"/>). A radio that arrives, or comes
    /// back, takes it down (<see cref="ExitRescueMode"/>).</para>
    /// </summary>
    private bool _rescueMode;

    /// <summary>True while Home is showing the limited no-radio page.</summary>
    public bool InRescueMode => _rescueMode;

    /// <summary>
    /// Become the rescue page if the app finished starting up with no radio.
    /// Called from <see cref="SpeakWelcome"/>, which is the first moment the
    /// answer is knowable: the connect flow runs synchronously during startup,
    /// so before it returns, "no radio" only means "not yet".
    ///
    /// <para>Idempotent. Later in the session the page has roads of its own:
    /// see <see cref="_rescueMode"/>.</para>
    /// </summary>
    public void EnterRescueModeIfNoRadio()
    {
        if (_rescueMode || RigControl != null) return;
        _rescueMode = true;
        _rescueReason = "startup finished with no radio";
        Tracing.TraceLine(
            "Rescue Home: startup finished with no radio — showing the limited page",
            TraceLevel.Info);
        ApplyRescueVisibility();
    }

    /// <summary>
    /// Hide everything on Home that needs a radio and show the rescue page.
    /// Re-applied at the end of <see cref="ApplyUIMode"/> so a tuning-mode
    /// switch made while disconnected cannot quietly un-hide the radio
    /// controls behind the page.
    /// </summary>
    /// <summary>
    /// Why rescue mode engaged, for the trace. Set by whichever entry point
    /// raised <see cref="_rescueMode"/>.
    /// <para>#500 — the collapse had no reason attached to it anywhere, so even
    /// if a line had been written it could only have said THAT panels went, not
    /// why.</para>
    /// </summary>
    private string _rescueReason = "not recorded";

    /// <summary>
    /// Name the Home panels a screen-reader user can no longer Tab to, for the
    /// trace. Sprint 44 Track E (#500).
    /// <para>Reports the panels' ACTUAL state rather than what a method
    /// intended, so a line written after a collapse and a line written after a
    /// reconnect are directly comparable.</para>
    /// </summary>
    private string DescribeHomePanelVisibility()
    {
        static string One(string name, UIElement e)
            => name + "=" + (e.Visibility == Visibility.Visible ? "visible" : "collapsed");
        try
        {
            return One("RadioControls", RadioControlsPanel)
                + " " + One("Fields", FieldsPanel)
                + " " + One("Meters", MetersPanel)
                + " " + One("Panadapter", PanadapterPanel)
                + " " + One("Content", ContentArea)
                + " " + One("Logging", LoggingPanel);
        }
        catch (Exception ex)
        {
            // Never let the instrument be the thing that throws.
            return "unreadable: " + ex.Message;
        }
    }

    /// <summary>
    /// True when a radio is present but the operating surface is not. This is
    /// the #500 state exactly: a working radio and roughly a third of the
    /// interface missing, with nothing said and nothing logged.
    /// </summary>
    private bool HomePanelsCollapsedWithRadio =>
        RigControl != null
        && ActiveUIMode != UIMode.Logging
        && FieldsPanel.Visibility != Visibility.Visible
        && FieldsPanelUserVisible;

    /// <summary>
    /// A panel that vanishes without a word is indistinguishable from a crash
    /// to someone who cannot see the screen. Sprint 44 Track E (#500).
    /// </summary>
    /// <remarks>
    /// <para>Two instruments, because they answer different questions and one
    /// of them is not always available. The TRACE always runs and is what makes
    /// the state diagnosable after the fact; the SPEECH only runs when the
    /// operator is actually the one affected, and tells them the way back.</para>
    /// <para><b>Why the speech is deferred to Background priority.</b> This is
    /// reached from OnRadioStarted, in the middle of the connect flow, and the
    /// connect flow is a sequence of window changes — every one of which
    /// flushes a screen reader's queue. An utterance made on this line would be
    /// discarded before anyone heard it, which is the exact trap
    /// project_speech_flushes_on_window_change describes and the reason the
    /// rescue page carries its lead on a panel name instead of speaking it.
    /// Deferring lets the connect narration finish and the windows settle.</para>
    /// <para><b>And the condition is re-tested at that point</b>, so if
    /// anything did restore the panels in between, nothing is said. An
    /// announcement that is wrong by the time it is heard is worse than
    /// silence.</para>
    /// </remarks>
    private void ReportHomePanelsMissing(HomeLayoutRestore.Route route)
    {
        // Wrapped because this sits on the connect path. An instrument that can
        // take down the thing it is watching is worse than no instrument, and
        // this one runs inside ExitRescueMode, which OnRadioStarted calls before
        // the rest of the radio is wired up.
        try
        {
            ReportHomePanelsMissingCore(route);
        }
        catch (Exception ex)
        {
            Tracing.TraceLine("ReportHomePanelsMissing: " + ex.Message, TraceLevel.Warning);
        }
    }

    private void ReportHomePanelsMissingCore(HomeLayoutRestore.Route route)
    {
        if (!HomePanelsCollapsedWithRadio) return;

        // Until #410 this line named its own cause — "ExitRescueMode returned
        // early ... so ApplyUIMode never ran" — which was true then and would
        // be false now, because that early return restores. So it states the
        // state and the route taken, and leaves the cause to the trace lines
        // around it rather than asserting one it can no longer know.
        Tracing.TraceLine(
            "Home panels missing with a radio present, after the arrival's restore decision"
            + " (route: " + route + "). Something collapsed the fields panel that no restore on this arrival covered."
            + " | state: " + DescribeHomePanelVisibility()
            + " | FieldsPanelUserVisible=" + FieldsPanelUserVisible,
            TraceLevel.Error);

        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (!HomePanelsCollapsedWithRadio)
            {
                Tracing.TraceLine(
                    "Home panels missing: recovered before the announcement — saying nothing",
                    TraceLevel.Info);
                return;
            }
            string msg = Radios.Lexicon.Get("connect.home.fields_panel_missing");
            Tracing.TraceLine("Home panels missing: announcing — " + msg, TraceLevel.Info);
            // Critical so a quiet verbosity cannot filter out the one message
            // that explains a third of the interface being gone. Not an
            // interrupt: it must never cut the connect narration it follows.
            Radios.ScreenReaderOutput.Speak(msg, VerbosityLevel.Critical);
        }));
    }

    private void ApplyRescueVisibility()
    {
        if (!_rescueMode) return;

        // Logging mode outranks the rescue page, and must. The log is a
        // logbook: entering QSOs, searching, importing and exporting all work
        // perfectly well with no radio attached, and an operator who pressed
        // Ctrl+Shift+L asked for that surface deliberately. Hiding it behind a
        // page whose whole claim is "only what works offline" would make the
        // page wrong about itself. Leaving Logging mode restores the page,
        // because ApplyUIMode runs this again on the way back.
        if (ActiveUIMode == UIMode.Logging)
        {
            RescuePanel.Visibility = Visibility.Collapsed;
            return;
        }

        // #500 — SAY WHAT IS ABOUT TO GO, AND WHY.
        //
        // On 2026-09-01 this method removed all five expanders of the fields
        // panel from Noel's reach mid-session and the capture recorded
        // NOTHING: no exception, no line about the panel, nothing spoken. The
        // register's words are "the app lost roughly a third of its operating
        // surface and said nothing, and the diagnostic log cannot even confirm
        // it happened." Collapsing a panel is not an error, so nothing
        // reported it — which is exactly why it has to be reported on purpose.
        //
        // Before AND after, deliberately: the "before" state is the only record
        // of what the operator actually lost, and it is gone the moment the
        // next line runs.
        Tracing.TraceLine(
            "Rescue Home: collapsing the operating surface — reason: " + _rescueReason
            + " | before: " + DescribeHomePanelVisibility(),
            TraceLevel.Info);

        RescuePanel.Visibility = Visibility.Visible;
        RadioControlsPanel.Visibility = Visibility.Collapsed;
        FieldsPanel.Visibility = Visibility.Collapsed;
        MetersPanel.Visibility = Visibility.Collapsed;
        PanadapterPanel.Visibility = Visibility.Collapsed;
        ContentArea.Visibility = Visibility.Collapsed;
        LoggingPanel.Visibility = Visibility.Collapsed;
        StatusText.Text = Radios.Lexicon.Get("connect.home.status_ready_no_radio");

        Tracing.TraceLine(
            "Rescue Home: collapsed — after: " + DescribeHomePanelVisibility()
            + " | route back: a radio connecting, which runs ExitRescueMode",
            TraceLevel.Info);
    }

    /// <summary>
    /// A radio arrived: retire the rescue page if it is up, and hand Home back
    /// to the UI mode whenever anything collapsed it — the rescue page, or the
    /// disconnect shell a reconnect inside the grace period finds still in
    /// place (#410). Both routes restore through
    /// <see cref="RestoreConnectedHomeLayout"/>, so <see cref="ApplyUIMode"/>
    /// stays the single source of truth for the connected layout.
    /// </summary>
    public void ExitRescueMode()
    {
        CancelRescueCountdown();
        var route = HomeLayoutRestore.Decide(_rescueMode, _disconnectShellUp);
        if (route != HomeLayoutRestore.Route.FromRescuePage)
        {
            // #410 — A RECONNECT INSIDE THE GRACE PERIOD OWES THE SAME RESTORE.
            //
            // A disconnect runs RestoreNoRadioShell, which collapses Fields,
            // Meters and Panadapter WITHOUT entering rescue mode, and starts
            // the three-minute countdown. A radio arriving before it fires
            // reaches here with _rescueMode still false. Until #410 this branch
            // only reported and returned, and ApplyUIMode — the only thing that
            // un-collapses those panels — never ran, so the operator got a
            // working radio with a third of the interface out of the tab order,
            // and reconnecting, the obvious remedy, was the path that left it
            // that way (#500 caught it on 2026-09-01 and made it visible).
            //
            // Now it restores exactly as the rescue exit does, through the one
            // shared method, so ApplyUIMode stays the single source of the
            // layout. Nothing is spoken and focus is not moved: the disconnect
            // put focus on the frequency display, which never collapsed, and
            // the connect flow's own narration is what the operator hears.
            //
            // Route.None is the first connect of a session, before any
            // disconnect: startup already applied the layout, so nothing runs.
            if (route == HomeLayoutRestore.Route.FromDisconnectShell)
            {
                Tracing.TraceLine(
                    "Home: radio arrived inside the rescue grace period — restoring the panels the disconnect collapsed"
                    + " | before: " + DescribeHomePanelVisibility(),
                    TraceLevel.Info);
                RestoreConnectedHomeLayout();
            }

            // #500's instrument stays on this path and still reports the state
            // it was built to see — a radio present and the fields panel gone —
            // now as a defect in whatever collapsed it after this restore, or
            // in a route nobody has found yet, rather than as this early return.
            ReportHomePanelsMissing(route);
            return;
        }
        _rescueMode = false;
        Tracing.TraceLine("Rescue Home: radio arrived — restoring the full page", TraceLevel.Info);

        // Sprint 31 Track R — the reverse transition, and it has a real bug in
        // it. Read BEFORE anything collapses: if the operator's focus is sitting
        // on a rescue button and that button is about to disappear, WPF hands
        // focus to whatever happens to be next, which is the "keyboard stopped
        // working" failure FocusHome exists to prevent, arriving from the other
        // direction.
        bool pageHadFocus = RescuePanel.IsKeyboardFocusWithin;

        RescuePanel.Visibility = Visibility.Collapsed;
        RestoreConnectedHomeLayout();

        // Reset the page's name so a lead that was never heard cannot outlive
        // the situation that produced it and greet the operator next time.
        RescuePanel.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, RescuePanelBaseName);

        if (!pageHadFocus) return;

        // The operator was standing ON the page when the radio came back. Put
        // them on the frequency display, which is where Home keeps focus once
        // there is a radio.
        FreqOut.FocusDisplay();

        // Speech is correct in THIS branch specifically, and the guard above is
        // what makes it correct. pageHadFocus can only be true when no window
        // took focus away — an auto-reconnect, not an operator-driven connect —
        // so there is no window change to flush it. On an operator-driven
        // connect the picker holds focus, this branch does not run, and the
        // connect flow's own "Connected to X" is the announcement.
        //
        // Deferred to Background so it lands after WPF has finished the focus
        // change and the screen reader has read where focus went, rather than
        // racing it.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("connect.home.radio_back"), VerbosityLevel.Critical, interrupt: false));
    }

    /// <summary>
    /// True from the moment <see cref="RestoreNoRadioShell"/> collapses Home's
    /// operating surface until <see cref="RestoreConnectedHomeLayout"/> puts it
    /// back. What tells <see cref="ExitRescueMode"/> that a reconnect inside
    /// the grace period owes a restore (#410).
    /// </summary>
    private bool _disconnectShellUp;

    // #788: a disconnect hides the panel; it is not an operator choice.
    // Null means no restore is pending. Keep Visibility separate from the
    // expander, whose state the shell never changes (a folded header stays folded).
    private Visibility? _metersVisibilityBeforeDisconnect;

    /// <summary>
    /// Hand Home back to the UI mode after either collapse — the rescue page
    /// or the disconnect shell. One method for both routes so the two can
    /// never restore differently (#410).
    /// </summary>
    /// <remarks>
    /// <para>Restoring through <see cref="ApplyUIMode"/> rather than by
    /// un-collapsing each panel means the connected layout is never rebuilt
    /// from a memory of what it used to look like; the mode builders stay the
    /// single source of truth.</para>
        /// <para><c>ApplyUIMode</c> also restores the meters visibility captured
        /// at disconnect. Ctrl+M cannot change that choice while offline.
    /// It does not toggle the panel, speak, or move focus. The panadapter
    /// still comes back on the first pan line through <c>PanDisplayCallback</c>
    /// if the operator's Show-panadapter setting is on.</para>
    /// </remarks>
    private void RestoreConnectedHomeLayout()
    {
        // ContentArea is the one panel the mode builders never touch; its
        // children carry their own CW-mode visibility rules from there. The
        // disconnect shell never collapses it, so on that route this is a
        // no-op kept for symmetry rather than a repair.
        ContentArea.Visibility = Visibility.Visible;
        _disconnectShellUp = false;
        ApplyUIMode(ActiveUIMode);
    }

    #region Mid-session rescue — Sprint 31 Track R

    /// <summary>
    /// How long Home tolerates having no radio before it becomes the rescue
    /// page. Noel's number, and the delay is the design rather than a detail:
    /// a momentary drop that recovers on its own must not tear the operator's
    /// context away, and three minutes is long enough that the session is
    /// genuinely over. Radio ▸ Radio Rescue exists so nobody has to wait it out.
    /// </summary>
    private static readonly TimeSpan RescueGracePeriod = TimeSpan.FromMinutes(3);

    /// <summary>
    /// The page's resting accessible name. A rescue arrival temporarily
    /// replaces it with itself plus a lead; the first focus into the page
    /// consumes the lead and puts this back.
    /// </summary>
    private const string RescuePanelBaseName = "Home, no radio connected";

    private DispatcherTimer? _rescueGraceTimer;

    /// <summary>
    /// Home has no radio: start the countdown to the rescue page.
    ///
    /// <para>Called from <see cref="RestoreNoRadioShell"/>, which is the single
    /// point where Home becomes a no-radio Home.
    /// A failed connect waits here, and so does any close that is not the
    /// operator's own Disconnect. A connection that falls on its own waits here
    /// too, with its radio not closed yet (<see cref="RadioFellFromHome"/>,
    /// #1596). His own Disconnect does not wait (#1337, ruled by Noel 2026-12-07): see
    /// <see cref="DisconnectForOperator"/>.</para>
    /// </summary>
    private void BeginRescueCountdown()
    {
        if (_rescueMode) return;

        _rescueGraceTimer ??= new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = RescueGracePeriod
        };
        _rescueGraceTimer.Tick -= RescueGraceTimer_Tick;
        _rescueGraceTimer.Tick += RescueGraceTimer_Tick;
        _rescueGraceTimer.Stop();   // restart the full three minutes
        _rescueGraceTimer.Start();
        Tracing.TraceLine(
            $"Rescue Home: no radio on Home — rescue page in {RescueGracePeriod.TotalMinutes} minutes unless one arrives",
            TraceLevel.Info);
    }

    /// <summary>This radio has been on since it was chosen: its connection falling is a loss, not a connect that failed.</summary>
    private bool _radioWasOnHome;

    /// <summary>The radio whose connection fell under Home. It stays assigned until something closes it.</summary>
    private FlexBase? _fallenRig;

    /// <summary>
    /// Home's radio is still assigned but its connection fell, and it has not
    /// come back (#1596). To the no-radio page that is no radio. A radio still
    /// being connected is not this: it never was on Home.
    /// </summary>
    private bool HomeRadioFell =>
        _fallenRig != null && ReferenceEquals(_fallenRig, RigControl) && !_fallenRig.IsConnected;

    /// <summary>
    /// The no-radio Home is up and no radio is connected: a change of UI mode
    /// during the wait must not bring the radio's fields back (#1596). A radio
    /// still there, after a Disconnect that failed, is not this.
    /// </summary>
    private bool NoRadioHomeHeld => _disconnectShellUp && RigControl?.IsConnected != true;

    /// <summary>
    /// The field panel stays away until a radio is there: the no-radio Home, or
    /// the page that offers a connection. <see cref="FieldsPanelUserVisible"/>
    /// keeps the operator's choice for it.
    /// </summary>
    internal bool FieldPanelWaitsForARadio => NoRadioHomeHeld || _rescueMode;

    /// <summary>
    /// The connection fell with nobody closing the radio (#1596): Home becomes
    /// the no-radio Home every close makes, and the wait for the page starts.
    /// Layout only. The radio is not closed, and nothing that releases a key or
    /// says so is touched here: the radio's own notice of the fall, queued
    /// ahead of this one, has done that (<see cref="TransmitDroppedWithConnectionHandler"/>).
    /// </summary>
    private void RadioFellFromHome(FlexBase rig)
    {
        if (!_radioWasOnHome || ReferenceEquals(_fallenRig, rig)) return;
        _fallenRig = rig;
        // Off already: the line says why (a restart he confirmed), and that is truer.
        if (_radioPowerOn) StatusText.Text = Radios.Lexicon.Get("connect.home.status_ready_no_radio");
        RestoreNoRadioShell();
    }

    /// <summary>The same radio is connected again: Home is as it was before the fall, by the road a reconnect takes.</summary>
    private void FallenRadioBack(FlexBase rig)
    {
        if (!ReferenceEquals(_fallenRig, rig)) return;
        _fallenRig = null;
        HideDisconnectedRecorderStop();
        ExitRescueMode();
        ConfigureVariableControls();
        if (_radioPowerOn) StatusText.Text = Radios.Lexicon.Get("connect.home.status_power_on");
        if (ReferenceEquals(_connectOwedTo, rig)) RadioArrived(wasOff: true);
        else if (ReferenceEquals(_recoveryOfferOwedTo, rig))
        {
            _recoveryOfferOwedTo = null;
            OfferRecoverySoon(rig);
        }
    }

    /// <summary>True while the operator's own Disconnect is taking the radio down, and only then.</summary>
    private bool _operatorDisconnecting;

    /// <summary>The operator's own Disconnect has let go of the radio's events, so a teardown that fails owes them back.</summary>
    private bool _radioEventsLetGo;

    /// <summary>
    /// The operator's own Disconnect: close the radio, then offer a connection
    /// at once instead of after <see cref="RescueGracePeriod"/> (#1337, ruled
    /// by Noel 2026-12-07, J6). The wait is for a radio that may come back by
    /// itself; one he let go will not.
    /// </summary>
    /// <remarks>
    /// Only the Radio menu's Disconnect comes this way. Choosing another radio,
    /// a failed connect and closing the program close the radio without it, so
    /// none of them shows the page between two radios.
    /// </remarks>
    public void DisconnectForOperator()
    {
        // Read first: a field group with the focus is hidden on the way, and
        // WPF may have let the focus go by the time the page is up.
        bool homeHadFocus = IsKeyboardFocusWithin;
        bool pageWasUp = _rescueMode;
        bool wasPowered = _radioPowerOn;
        _radioEventsLetGo = false;
        _operatorDisconnecting = true;
        try
        {
            CloseRadioCallback?.Invoke();
            EnterRescueMode("");
        }
        finally
        {
            _operatorDisconnecting = false;
            // The teardown failed before the page was up. The countdown only
            // counts for a radio that has gone; its tick checks.
            if (!_rescueMode)
            {
                BeginRescueCountdown();
                if (RigControl?.IsConnected == true) RadioStayed(wasPowered);
            }
        }
        if (homeHadFocus && !pageWasUp && !IsKeyboardFocusWithin && !AnotherOwnWindowHasForeground())
            FocusRescuePage();
    }

    /// <summary>
    /// The teardown failed with the radio still connected (#1337): what keys it
    /// and what releases it come back together, by the rules a connect uses.
    /// Nothing is said, and the rest of Home stays as the teardown left it.
    /// </summary>
    private void RadioStayed(bool wasPowered)
    {
        Tracing.TraceLine("Disconnect: the teardown failed and the radio is still connected; its buttons and events are back",
            TraceLevel.Error);
        if (_radioEventsLetGo)
        {
            SubscribeToRadio();
            if (wasPowered) SubscribeToPoweredRadio();
        }
        _radioPowerOn = wasPowered;
        ConfigureVariableControls();
    }

    private void CancelRescueCountdown()
    {
        if (_rescueGraceTimer == null || !_rescueGraceTimer.IsEnabled) return;
        _rescueGraceTimer.Stop();
        Tracing.TraceLine("Rescue Home: radio arrived inside the grace period — countdown cancelled",
            TraceLevel.Info);
    }

    private void RescueGraceTimer_Tick(object? sender, EventArgs e)
    {
        _rescueGraceTimer?.Stop();
        // Re-check rather than trust the timer: a radio may have arrived
        // between the last tick scheduling and now.
        if (RigControl != null && !HomeRadioFell) return;
        EnterRescueMode("The radio has been gone for three minutes.");
    }

    /// <summary>
    /// Become the rescue page mid-session, carrying <paramref name="lead"/> to
    /// whoever arrives on the page.
    ///
    /// <para>THE CONSTRAINT, and why this does not simply speak: everything the
    /// operator must hear is carried BY the arriving surface, never spoken
    /// ahead of it. For a window that means the title. This is a panel inside a
    /// window that never changes, so the equivalent carrier is the panel's own
    /// accessible name — which a screen reader reads when focus enters the
    /// group, as part of the same announcement that names the button focus
    /// landed on. Nothing is queued, so nothing can be flushed.</para>
    ///
    /// <para>The lead is consumed once, on first focus into the page, exactly
    /// like globals.PendingDisconnectLead. That gives the behaviour that makes
    /// this correct rather than merely tidy: if the page arrives while a dialog
    /// is up, the lead is not lost and not spoken into a surface that cannot
    /// hold it — it WAITS for the operator to arrive, however long that
    /// takes.</para>
    /// </summary>
    public void EnterRescueMode(string lead)
    {
        if (_rescueMode || (RigControl != null && !HomeRadioFell)) return;
        _rescueMode = true;
        _rescueGraceTimer?.Stop();   // the page is here; nothing is left to wait for
        _rescueReason = "mid-session: " + (lead.Length == 0 ? "the operator disconnected" : lead);
        Tracing.TraceLine("Rescue Home: entering " + _rescueReason, TraceLevel.Info);

        RescuePanel.SetValue(System.Windows.Automation.AutomationProperties.NameProperty,
            lead.Length == 0 ? RescuePanelBaseName : lead + " " + RescuePanelBaseName);
        RescuePanel.GotKeyboardFocus -= RescuePanel_GotKeyboardFocus;
        RescuePanel.GotKeyboardFocus += RescuePanel_GotKeyboardFocus;

        // The durable carrier, and the same line globals.vb writes when startup
        // finishes with no radio — so both routes into this page describe it
        // identically, which is the defect this task set out to close. A
        // successful connect replaces the whole title through UpdateTitleBar,
        // so it cannot go stale.
        ShowNoRadioTitle();

        ApplyRescueVisibility();

        // Only take focus if Home already had it. A dialog, the radio picker or
        // the Audio Workshop may be in front, and yanking focus out of what the
        // operator is doing to announce that a radio is still missing would be
        // a worse offence than the silence it replaces. The lead keeps until
        // they come back.
        if (IsKeyboardFocusWithin) FocusRescuePage();
    }

    /// <summary>
    /// Consume the arrival lead. Read once, then the page goes back to its
    /// resting name so the operator does not hear the story of how they got
    /// here every time focus re-enters the page.
    /// </summary>
    private void RescuePanel_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        RescuePanel.GotKeyboardFocus -= RescuePanel_GotKeyboardFocus;
        RescuePanel.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, RescuePanelBaseName);
    }

    #endregion

    /// <summary>
    /// Put keyboard focus on the rescue page. Returns false when the page is
    /// not up or refused focus, so callers can fall through to their normal
    /// landing spot rather than leaving focus nowhere.
    /// </summary>
    public bool FocusRescuePage()
    {
        if (!_rescueMode || RescuePanel.Visibility != Visibility.Visible) return false;
        return RescueConnectButton.Focus();
    }

    /// <summary>
    /// True when a window of THIS process other than our own shell currently
    /// holds the foreground — a chained dialog, or the Connecting window on
    /// its own thread. Used by the focus-return callback (#348): a dialog
    /// closing back into a flow that still owns the operator is not a return
    /// to Home, and treating it as one dragged focus (and an interrupting
    /// landing announcement) into the middle of every connect.
    /// </summary>
    internal bool AnotherOwnWindowHasForeground()
    {
        var fg = ForegroundProbe.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;

        ForegroundProbe.GetWindowThreadProcessId(fg, out uint pid);
        if (pid != (uint)Environment.ProcessId) return false;

        var shell = ShellHandle();
        if (shell == IntPtr.Zero) return true;
        return fg != shell;
    }

    /// <summary>
    /// The shell's window handle: the root window above the HwndSource
    /// hosting this control. Zero before this control has a presentation
    /// source.
    /// </summary>
    /// <remarks>
    /// Not <c>Process.MainWindowHandle</c>. That property guesses from
    /// z-order - "the first visible, unowned top-level window of the
    /// process" - and can return whichever of our windows happens to be on
    /// top, including a dialog, the Connecting window, or the very window
    /// being tested. Sprint 45 Track A removed the guess from JJFlexDialog
    /// (see <see cref="JJFlexDialog.OwnerHandleProvider"/>); this is the same
    /// answer for callers inside the shell's own content, where the handle
    /// can be read off the visual tree instead of asked of the host.
    /// </remarks>
    private IntPtr ShellHandle()
    {
        if (PresentationSource.FromVisual(this)
            is not System.Windows.Interop.HwndSource source) return IntPtr.Zero;
        return ForegroundProbe.GetAncestor(source.Handle, ForegroundProbe.GA_ROOT);
    }

    private static class ForegroundProbe
    {
        internal const uint GA_ROOT = 2;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        internal static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    }

    #region Connect-flow quiet scope — Sprint 42 Track D (#395)

    // The connect path tears down and rebuilds the Home surface, swaps a
    // 228-item menu bar, and closes two windows over the shell, all in the one
    // second the operator is listening hardest — right after we asked them to
    // pay attention with "Connecting to K5NER". Each activation change and
    // focus restore made the reader announce the window and the landing spot:
    // five window announcements wedged between our own two sentences, measured
    // from the operator's own capture on 2026-08-29.
    //
    // Nothing in that churn is a wrong line — the menus must change, the
    // fields must rebuild. The defect is WHEN the byproducts are allowed to
    // speak. This scope marks "a connect flow owns the operator's ears" so the
    // byproducts stay quiet, and exactly one deliberate landing happens at the
    // end:
    //
    //  - the frequency display's focus-landing prefix stays silent (the
    //    operator did not move; being re-told "JJ Flexible Home, slice" twice
    //    mid-connect is noise, not orientation);
    //  - the dialog-close focus-return landing stands down (the #348
    //    foreground guard already catches most of this, but it races the
    //    Connecting window's arrival — the picker can close BEFORE that window
    //    takes the foreground, and the guard then read "nothing else is up"
    //    and dragged focus, foreground and an announcement into mid-connect);
    //  - when the flow finishes, ONE normalization runs: on success, focus is
    //    quietly ensured to be somewhere real and the connect narration is the
    //    announcement; on cancel or failure, the standard return-to-app
    //    landing runs exactly as it always did, prefix included.
    //
    // The scope is entered by whichever door opens first (the menu command,
    // the rescue button, or WireRadioEvents for auto-connect and retry legs)
    // and finished from a Background-priority dispatcher post, so every
    // pending focus event and queued rebuild drains inside the scope. A
    // generation counter keeps a finish posted by an abandoned leg (the retry
    // ladder unwires and rewires mid-flow) from ending the scope of the leg
    // that superseded it.

    // THE STATE MACHINE LIVES IN Radios.ConnectQuietScope, NOT HERE. Track
    // D's original implementation kept it as loose fields in this file with
    // zero assertions over it, and the first stuck scope reached the
    // operator as a two-minute total lockout (2026-08-30, three times in one
    // day: keyboard dead, screen reader silent, the failsafe's landing the
    // only thing that ever brought either back). Every decision is now in
    // the pure class where Radios.Tests pins every exit; this file keeps
    // only the dispatcher, the timers, and the landing. The doors' pump
    // hazard — a finish posted from INSIDE the flow running while the
    // Connecting window is still up — is documented on the class.

    /// <summary>All quiet-scope decisions. See <see cref="Radios.ConnectQuietScope"/>.</summary>
    private readonly Radios.ConnectQuietScope _connectQuiet = new();

    /// <summary>
    /// Last line of defence, and a short one: a stuck scope silences the
    /// focus-landing prefix and every dialog-close landing, and the
    /// 2026-08-30 lockouts proved a stuck scope can also be what keeps a
    /// stranded keyboard stranded. The interval and its reasoning live at
    /// <see cref="Radios.ConnectQuietScope.FailsafeMs"/> — ten seconds, not
    /// the original 120, because two minutes of silence reads as a crash to
    /// a blind operator and twice he killed the process rather than wait.
    /// Firing is routine (the doors bracket the whole modal picker, so any
    /// unhurried browse outlives the deadline); the finish's landing stands
    /// down when a window of ours holds the foreground, so a healthy expiry
    /// only lifts the suppressions, silently.
    /// </summary>
    private DispatcherTimer? _connectQuietFailsafe;

    /// <summary>
    /// Enter the quiet scope. Idempotent — the first entry wins, and a
    /// re-entry from a retry leg just extends the same scope. Pass
    /// <paramref name="door"/> true from the call sites that BRACKET the
    /// whole flow (menu command, rescue button); their matching end request
    /// is the only one honored while they are open.
    /// </summary>
    internal void BeginConnectFlowQuiet(string reason, bool door = false)
    {
        // #511 — the briefing's flight opens with the scope's: from here
        // until the connect settles (or ends with no radio) Home is not the
        // settled place the operator is, and neither of its
        // self-announcements may speak.
        Radios.ConnectBriefing.Current.FlowBegan();
        // #1453: at a door the operator has asked to connect again, so an
        // earlier cancel's sentence is history, said or not, and its attempt is
        // retired so a late one is refused. At EVERY door, not only a fresh
        // scope (repair 3): see Radios.CarriedLanding.BeginConnectFlow.
        var kind = Radios.CarriedLanding.BeginConnectFlow(_connectQuiet, Radios.ConnectBriefing.Current, door);
        if (kind == Radios.ConnectQuietScope.BeginKind.Fresh)
        {
            Tracing.TraceLine($"ConnectQuiet: begin ({reason})", TraceLevel.Info);
        }
        else
        {
            Tracing.TraceLine($"ConnectQuiet: extended ({reason})", TraceLevel.Verbose);
        }

        if (_connectQuietFailsafe == null)
        {
            _connectQuietFailsafe = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(Radios.ConnectQuietScope.FailsafeMs)
            };
            _connectQuietFailsafe.Tick += (s, e) =>
            {
                _connectQuietFailsafe!.Stop();
                if (!_connectQuiet.IsQuiet) return;
                Tracing.TraceLine(
                    "ConnectQuiet: failsafe expired after "
                    + $"{Radios.ConnectQuietScope.FailsafeMs / 1000}s - the flow is still "
                    + "open, closing the scope so announcements come back",
                    TraceLevel.Warning);
                FinishConnectFlowQuiet(fromFailsafe: true);
            };
        }
        _connectQuietFailsafe.Stop();
        _connectQuietFailsafe.Start();
    }

    /// <summary>
    /// Request the end of the quiet scope. The actual finish is posted at
    /// Background priority so the activation changes, focus restores and
    /// queued rebuilds still in flight land INSIDE the scope, not after it.
    /// Safe to call from every exit of every door — a finish from a
    /// superseded leg no-ops via the generation counter, and a finish with no
    /// scope open no-ops entirely.
    /// </summary>
    internal void EndConnectFlowQuiet(string reason, bool door = false)
    {
        switch (_connectQuiet.RequestEnd(door))
        {
            case Radios.ConnectQuietScope.EndDecision.NotOpen:
                return;

            case Radios.ConnectQuietScope.EndDecision.DeferredToDoor:
                // A door still holds the flow open — its finally will end the
                // scope after the flow truly returns. Honoring an inner end
                // here would let a message pump run the finish while the
                // Connecting window is still up.
                Tracing.TraceLine($"ConnectQuiet: end deferred to open door ({reason})",
                    TraceLevel.Verbose);
                return;
        }

        Tracing.TraceLine($"ConnectQuiet: end requested ({reason})", TraceLevel.Verbose);
        int gen = _connectQuiet.Generation;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (!_connectQuiet.ShouldRunPostedFinish(gen)) return; // a newer leg owns the scope
            FinishConnectFlowQuiet();
        }));
    }

    /// <summary>
    /// The one deliberate landing at the end of a connect flow.
    /// <paramref name="fromFailsafe"/> marks a finish the failsafe forced: if
    /// the landing actually has to intervene then, it announces that
    /// announcements are back — a rescued scope is a real event the operator
    /// must hear about, not a silent recovery leaving minutes unexplained.
    /// </summary>
    private void FinishConnectFlowQuiet(bool fromFailsafe = false)
    {
        var kind = _connectQuiet.DecideFinish();
        if (kind == Radios.ConnectQuietScope.FinishKind.NotOpen) return;
        _connectQuietFailsafe?.Stop();

        if (kind == Radios.ConnectQuietScope.FinishKind.PowerOnQuietNormalize)
        {
            // Success. The connect narration ("PC audio on…", "Connected to
            // FLEX-8600…") is the announcement; this landing only makes sure
            // focus is somewhere real. Done while the scope is still marked
            // quiet so the landing itself is silent — the hybrid shell can
            // strand focus on the unnamed host pane across window churn, and
            // a silent FocusHome here is the repair with none of the noise.
            try
            {
                if (!AnotherOwnWindowHasForeground() && !IsKeyboardFocusWithin)
                    FocusHome();
            }
            catch (System.Exception ex)
            {
                Tracing.TraceLine(
                    $"ConnectQuiet: silent focus normalization failed: {ex.Message}",
                    TraceLevel.Warning);
            }
            _connectQuiet.Close();
            Tracing.TraceLine("ConnectQuiet: finish - radio powered on, narration owns the announcement",
                TraceLevel.Info);
            return;
        }

        // Cancel or failure. Nothing powered on, so nothing else will tell
        // the operator where they are — run the standard return-to-app
        // landing exactly as a dialog close outside a connect would have,
        // prefix announcement included (the scope is cleared first so the
        // landing speaks).
        _connectQuiet.Close();
        Tracing.TraceLine("ConnectQuiet: finish - no power-on, running the return-to-app landing",
            TraceLevel.Info);
        // The welcome may already be waiting for this flow to finish. While
        // away, give it to the cancellation before either landing can speak.
        if (AwayWithACancelledConnect())
            Radios.ConnectBriefing.Current.HoldPendingArrivalForReturn(NoteInstrumentationOnReturn);
        // #1453: a cancelled connect's sentence, through the guarded landing
        // and ahead of the held arrival it releases.
        SayCarriedAtConfirmedLanding("by the flow's landing");
        // #511 — a flow that ends with no radio settles Home here: the held
        // arrival, if any, is released. The briefing ignores this when a
        // chosen radio is still starting (the menu door closes as soon as
        // the Connecting window does, seconds before power-on), so the
        // arrival cannot be released mid-connect by an early door.
        Radios.ConnectBriefing.Current.FlowEndedWithoutRadio();
        RunReturnToAppLanding(fromFailsafe ? QuietScopeRescueLead : null);
    }

    /// <summary>
    /// True once <see cref="SpeakWelcome"/> has run: before that Home has not
    /// landed, and a cancelled connect's sentence waits for the welcome to say
    /// it (#1453).
    /// </summary>
    private bool _homeWelcomed;

    /// <summary>
    /// A landing wanted to say a cancelled connect's sentence and could not
    /// yet. Focus coming back to Home, Home's window being activated
    /// (<see cref="ShellCameToTheFront"/>), or its window really getting the
    /// foreground back (<see cref="_foregroundReturn"/>) tries again (#1453).
    /// </summary>
    /// <remarks>
    /// Repair 6: this IS the watch being armed, not a copy of it, so the watch
    /// stopping when the sentence ends by another route
    /// (<see cref="Radios.ForegroundReturnWatch.Follow"/>) also ends the owing.
    /// </remarks>
    private bool CarriedLandingOwed => _foregroundReturn?.Armed == true;

    /// <summary>
    /// Runs <paramref name="action"/> on this window's thread: now when already
    /// on it, otherwise posted (#1453, repair 6).
    /// </summary>
    private void RunOnThisThread(Action action)
    {
        if (Dispatcher.CheckAccess()) action();
        else Dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
    }

    /// <summary>
    /// The application is closing (#1453, repair 6): the foreground watch is
    /// stopped for good, and every later attempt to say the carried sentence,
    /// including a retry already posted to this thread, is refused. Called
    /// from an accepted <see cref="RequestShutdown"/> and from the shell's
    /// accepted close; the second call does nothing.
    /// </summary>
    public void CloseCarriedLanding(string why)
    {
        if (_carriedLandingClosed) return;
        _carriedLandingClosed = true;
        Tracing.TraceLine($"CarriedLanding: closed - {why}; nothing more is said or watched for", TraceLevel.Info);
        _foregroundReturn?.Close();
    }

    private bool _carriedLandingClosed;

    /// <summary>
    /// The shell's window has been activated (called by the WinForms shell
    /// from its WM_ACTIVATE). If a cancelled connect's sentence is owed, the
    /// guarded landing is tried again (#1453, repair 3). Nothing happens when
    /// nothing is owed.
    /// </summary>
    /// <remarks>
    /// <b>Not enough for an operator coming back from another program</b>
    /// (repair 4): the bench at 6d284b3e4 measured this message arriving while
    /// the other program was still in front, an activation inside our own
    /// thread, and not again when the foreground really returned. That return
    /// is caught by <see cref="Radios.ForegroundReturnWatch"/>. This stays for
    /// a return from another window of ours, where WM_ACTIVATE is the real
    /// activation. Keyboard focus coming back into Home is not enough either:
    /// focus can stay within Home while the operator is in another program,
    /// and then no focus change is raised on their return.
    /// </remarks>
    public void ShellCameToTheFront()
    {
        if (!CarriedLandingOwed) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background,
            new Action(() => SayCarriedAtConfirmedLanding("once Home's window came back to the front")));
    }

    /// <summary>
    /// Which window holds the foreground, POSITIVELY (#1453, repair 3): the
    /// shell, another window of ours, or anything else. The carried sentence
    /// is said only in the first; see <see cref="Radios.CarriedLanding"/>.
    /// </summary>
    private Radios.CarriedLanding.Front ForegroundForTheCarriedSentence()
    {
        var fg = ForegroundProbe.GetForegroundWindow();
        var shell = ShellHandle();
        if (fg == IntPtr.Zero || shell == IntPtr.Zero) return Radios.CarriedLanding.Front.Elsewhere;
        if (fg == shell) return Radios.CarriedLanding.Front.Shell;
        ForegroundProbe.GetWindowThreadProcessId(fg, out uint pid);
        return pid == (uint)Environment.ProcessId
            ? Radios.CarriedLanding.Front.AnotherOwnWindow
            : Radios.CarriedLanding.Front.Elsewhere;
    }

    /// <summary>
    /// Say a cancelled connect's carried sentence (#1453) if Home has really
    /// landed, through <see cref="Radios.CarriedLanding.TrySay"/>, which holds
    /// the checks and their order: the Connecting window that carried it is
    /// gone, Home has been welcomed, no connect flow or startup notice has the
    /// floor, the shell itself holds the foreground (repair 3: positively, so
    /// an operator who went to another program is left there), and keyboard
    /// focus is in Home (moved there inside our own foreground window if it
    /// escaped). Otherwise it waits, and is tried again when the window is
    /// reported gone, focus comes back to Home, or Home's window comes back to
    /// the front. True only when this call said it.
    /// </summary>
    /// <remarks>
    /// <para><b>The focus announcement (the 2026-12-20 bench at
    /// 136035d11).</b> Said only once keyboard focus is really in Home, so
    /// the landing's own focus move has been made and the screen reader's
    /// announcement of it is on its way; when focus has not arrived, the
    /// sentence waits for our own focus event rather than a delay. That
    /// bench's trace shows the reader did not discard a sentence handed just
    /// before its focus announcement at once: it reported the sentence's first
    /// word (a real speech mark) about five seconds later, after its own
    /// window and focus speech. The trace does not show the sentence finished
    /// or heard; only the ear or a loopback capture can. What this cannot do
    /// is see inside the screen reader: a window change it has not yet
    /// processed still flushes, which is why the window must be gone
    /// first.</para>
    /// </remarks>
    private bool SayCarriedAtConfirmedLanding(string by)
    {
        if (_carriedLandingClosed) return false;   // repair 6: closing; a posted retry says nothing and arms nothing
        var result = Radios.CarriedLanding.TrySay(
            Radios.ConnectBriefing.Current,
            () => new Radios.CarriedLanding.Floor(_homeWelcomed, _connectQuiet.IsQuiet,
                _advisorySequenceActive, ForegroundForTheCarriedSentence()),
            LandFocusInHomeForTheCarriedSentence,
            by);
        if (result == Radios.CarriedLanding.Result.Waiting) _foregroundReturn?.Arm();
        else _foregroundReturn?.Disarm();
        return result == Radios.CarriedLanding.Result.Said;
    }

    /// <summary>
    /// Listens for Home's window getting the foreground back while a cancelled
    /// connect's sentence is owed (#1453, repair 4). Null only on a MainWindow
    /// a test built without its constructor.
    /// </summary>
    private Radios.ForegroundReturnWatch? _foregroundReturn;

    /// <summary>
    /// Calls <paramref name="sample"/> every <see cref="Radios.ForegroundReturnWatch.PollMs"/>
    /// on this thread until the returned stopper is disposed (#1453, repair 5).
    /// </summary>
    private IDisposable StartForegroundSampling(Action sample)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(Radios.ForegroundReturnWatch.PollMs)
        };
        timer.Tick += (s, e) => sample();
        timer.Start();
        return Radios.ForegroundReturnWatch.OnDispose(timer.Stop);
    }

    /// <summary>True when <paramref name="window"/> is the shell's own top-level window.</summary>
    private bool IsShellWindow(IntPtr window)
    {
        var shell = ShellHandle();
        return shell != IntPtr.Zero && ForegroundProbe.GetAncestor(window, ForegroundProbe.GA_ROOT) == shell;
    }

    /// <summary>
    /// Focus into Home for the carried sentence: true when focus is in Home.
    /// Runs only once the shell already holds the foreground, so it moves
    /// focus inside our own window and never asks for the foreground (repair
    /// 3: the window-gone retry used to, and could take it from another
    /// program the operator had chosen).
    /// </summary>
    private bool LandFocusInHomeForTheCarriedSentence()
    {
        try
        {
            if (!IsKeyboardFocusWithin)
            {
                Radios.Speech.SpeechCancelWitness.Shared.Note(
                    Radios.Speech.SpeechCancelWitness.EventKind.OwnFocusReturn, "Home, for a cancelled connect's sentence");
                FocusHome();
            }
        }
        catch (System.Exception ex)
        {
            Tracing.TraceLine($"CarriedLanding: focus repair failed: {ex.Message}", TraceLevel.Warning);
        }
        return IsKeyboardFocusWithin;
    }

    /// <summary>
    /// Spoken ahead of the landing when the FAILSAFE closed the scope and the
    /// landing actually intervened — the operator has just lived through a
    /// stretch where announcements (and possibly the keyboard) were dead, and
    /// this is the one sentence that says the outage is over. A healthy
    /// failsafe expiry (the picker browsed at leisure, foreground still ours)
    /// stands down at the landing's guard and stays silent, so this never
    /// fires as a false alarm. A literal, not a Lexicon key, only because the
    /// connect partition is owned by parallel work right now; it belongs in
    /// connect.json when that file is free.
    /// </summary>
    private const string QuietScopeRescueLead = "Announcements are back on.";

    /// <summary>One-shot timer behind <see cref="ScheduleQuietScopeFocusRescue"/>.</summary>
    private DispatcherTimer? _quietFocusRescue;

    /// <summary>
    /// The quiet scope's replacement for the focus half of the dialog-close
    /// landing it stands down. Waits long enough for the flow's next window
    /// to arrive (see <see cref="Radios.ConnectQuietScope.StrandedFocusRescueDelayMs"/>),
    /// then repairs keyboard focus SILENTLY if nothing else did.
    ///
    /// This is the fix for the 2026-08-30 lockouts. The traces from all
    /// three agree: the discovering window closed into the opening picker,
    /// the foreground escaped, the stand-down skipped the one repair that
    /// ever ran on that edge, and the operator sat with a dead keyboard and
    /// a silent reader — over a pumping, healthy UI thread the whole time —
    /// until the failsafe's landing did at 120 seconds exactly what this
    /// does at three quarters of one.
    /// </summary>
    private void ScheduleQuietScopeFocusRescue()
    {
        if (_quietFocusRescue == null)
        {
            _quietFocusRescue = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(
                    Radios.ConnectQuietScope.StrandedFocusRescueDelayMs)
            };
            _quietFocusRescue.Tick += (s, e) =>
            {
                _quietFocusRescue!.Stop();
                RescueStrandedFocusQuietly();
            };
        }
        _quietFocusRescue.Stop();
        _quietFocusRescue.Start();
    }

    /// <summary>
    /// The deferred check itself: same guards as the landing, none of the
    /// speech. Every early return is a healthy outcome; only a genuinely
    /// stranded keyboard is repaired, and silently — the scope is still
    /// open, so the flow's own narration keeps the microphone.
    /// </summary>
    private void RescueStrandedFocusQuietly()
    {
        try
        {
            // The scope closed in the meantime — its finish ran the full
            // landing, repair included.
            if (!_connectQuiet.IsQuiet) return;

            // A window of the flow (the picker, the Connecting window) holds
            // the foreground: the operator is where the flow put them.
            if (AnotherOwnWindowHasForeground()) return;

            // Focus is alive inside the shell.
            if (IsKeyboardFocusWithin) return;

            Tracing.TraceLine(
                "ConnectQuiet: focus was stranded with no window of ours in the "
                + "foreground - repairing silently (lockout guard)",
                TraceLevel.Info);
            Radios.WindowActivation.EnsureForeground(ShellHandle());
            FocusHome();
        }
        catch (System.Exception ex)
        {
            Tracing.TraceLine(
                $"ConnectQuiet: silent focus rescue failed: {ex.Message}",
                TraceLevel.Warning);
        }
    }

    /// <summary>
    /// Focus repair after a native menu command — replaces the unconditional
    /// <c>_window.Focus()</c> the WM_COMMAND epilogue used to run, which
    /// yanked keyboard focus off whatever field the operator was on and
    /// parked it on this UserControl's ROOT. A screen reader read the root's
    /// automation name — "JJ Flexible Radio Access Main Window" — after every
    /// menu action, and the operator was left somewhere arrow keys mean
    /// nothing. Now: if focus survived inside the content, leave it alone; if
    /// another of our windows owns the operator (a workshop the command
    /// opened, the Connecting window), stand down; only when focus genuinely
    /// escaped, land it on Home through the one funnel that knows where Home
    /// keeps it.
    /// </summary>
    internal void ReclaimFocusAfterMenuCommand()
    {
        try
        {
            if (IsKeyboardFocusWithin) return;
            if (AnotherOwnWindowHasForeground()) return;
            FocusHome();
        }
        catch (System.Exception ex)
        {
            Tracing.TraceLine(
                $"ReclaimFocusAfterMenuCommand failed: {ex.Message}", TraceLevel.Warning);
        }
    }

    /// <summary>
    /// What a memory recall from the Memories window asked the radio for
    /// (#1131), bound to the operator's action that made it (Sprint 49 Track N2
    /// repair 2, Codex's R1): the frequency and mode, what the radio reported
    /// at that action, when, and the marks right after its own request. The
    /// landing after the window closes speaks the asked values rather than the
    /// radio's pre-answer state, but only while the recall still owns the radio.
    /// </summary>
    private Radios.PendingRecall? _pendingRecall;

    /// <summary>
    /// The marks a pending recall is compared against (<see cref="Radios.RecallMarks"/>):
    /// this radio, its receive slice (the slice itself, not its position), the
    /// mode choices, the frequency requests and the slice changes so far. A tune, a mode choice, a slice change (even
    /// one that comes back) or a disconnect since the recall moves one of them
    /// and retires it.
    /// </summary>
    private Radios.RecallMarks RecallMarksNow()
    {
        var rig = RigControl;
        return new Radios.RecallMarks(rig, rig?.RXSliceIdentity, ModeChoices, rig?.RXFrequencyRequests ?? -1, rig?.RXSliceChoices ?? -1);
    }

    /// <summary>
    /// The recall's ask, once, and only while that recall still owns the radio
    /// (inside its lifetime, no choice made since its action); otherwise null.
    /// Its pending answer asks the same question again before any replay.
    /// </summary>
    private Radios.StatusAsk? TakeRecallAskedFor()
    {
        var recall = _pendingRecall;
        _pendingRecall = null;
        return recall?.AskIfStillOwned(RecallMarksNow, () => Environment.TickCount64);
    }

    /// <summary>
    /// The standard "a dialog closed back into the app" landing — focus
    /// repair plus compact orientation speech. Extracted verbatim from the
    /// <see cref="JJFlexDialog.FocusReturnCallback"/> lambda (Sprint 42
    /// Track D) so the connect flow's finish can run the identical landing
    /// when a flow ends without a radio: same guards, same speech, same #348
    /// and #349 reasoning.
    /// </summary>
    private void RunReturnToAppLanding(string? rescueLead = null)
    {
        // Taken first, before any guard below can return, so a recall's values
        // are used by the landing it belongs to or by none (#1131).
        var asked = TakeRecallAskedFor();
        try
        {
            // A dialog can close in the MIDDLE of a flow that still owns
            // the operator: the rig selector closes while the Connecting
            // window — its own thread, its own narration — is still up, or
            // a nested dialog closes back into its parent. Grabbing focus
            // at those moments dragged the operator to Home between every
            // window of a connect; each landing announced "JJ Flexible
            // Home…" with an interrupt, and every interrupt re-queued
            // whatever the speech arbiter still held unspoken (#348: three
            // such landings in one connect, two of them 129 ms apart).
            // When any other window of ours holds the foreground, the
            // return is not ours to handle yet — and the status narration
            // below would talk over that window too, so leave entirely.
            if (AnotherOwnWindowHasForeground())
            {
                Tracing.TraceLine(
                    "FocusReturnCallback: another window of ours holds the foreground - standing down",
                    System.Diagnostics.TraceLevel.Info);
                TakeArrivalJustReplayed();   // spent by this landing, though it says nothing
                return;
            }

            // A connect cancelled with another program now in front (#1550):
            // the operator stays there. No focus, no foreground and no words;
            // the welcome's own arrival, so the return says the same whichever
            // way the connect was started, waits for them to come back.
            if (RigControl == null && AwayWithACancelledConnect()
                && (TakeArrivalJustReplayed()
                    || ArrivalWaitsForReturn(Radios.Lexicon.Get("connect.home.arrival_no_radio"))))
                return;

            // The failsafe's rescue announcement, spoken only once the guard
            // above has passed: a landing that proceeds after a forced scope
            // close means announcements really were stuck, and this one
            // sentence is what tells the operator the outage is over before
            // the landing describes where they are. Queued, so it lands in
            // order ahead of the status below; Critical, because "speech is
            // working again" must be heard at any verbosity.
            if (rescueLead != null)
            {
                Radios.ScreenReaderOutput.Speak(rescueLead,
                    Radios.Speech.SpeechIntent.Queue,
                    Radios.VerbosityLevel.Critical);
            }

            // Only intervene when focus actually escaped. A dialog opened
            // from a field should return to that field, and WPF manages
            // that correctly whenever it can - overriding it every time
            // would move the operator somewhere they did not ask to be.
            if (!IsKeyboardFocusWithin)
            {
                // The shell, read off our own visual tree - the last caller of
                // Process.MainWindowHandle outside JJFlexDialog's harness
                // fallback went here (Sprint 45 Track A2).
                // #709 item 3: our own focus hand-back, named in the speech
                // trace when a delivery is cancelled near it.
                Radios.Speech.SpeechCancelWitness.Shared.Note(
                    Radios.Speech.SpeechCancelWitness.EventKind.OwnFocusReturn, "Home, after a dialog closed");
                Radios.WindowActivation.EnsureForeground(ShellHandle());
                FocusHome();
            }
        }
        catch (System.Exception ex)
        {
            Tracing.TraceLine(
                $"FocusReturnCallback: restore failed: {ex.Message}",
                System.Diagnostics.TraceLevel.Warning);
        }

        // Taken on every landing that gets this far, whichever branch speaks:
        // the mark belongs to the one landing behind a replayed arrival
        // (MainWindow.CallsignReminder.cs, _arrivalJustReplayed).
        bool arrivalJustReplayed = TakeArrivalJustReplayed();
        var rig = RigControl;
        if (rig != null && KeyCommands.AValueLayerIsLive) return; // a layer's key list closed: "layer active" is the last word (#1544)
        if (rig != null && rig.MyNumSlices > 0)
        {
            // Compact status on return — but only once the radio's slice
            // census has arrived. This is the same MyNumSlices test
            // SpeakConnectStatus applies, and it was missing here: the
            // connecting flow's dialogs close before slices populate, so
            // this path spoke "Connected to FLEX-8600, no active slice" —
            // false within two seconds — 77 ms after the Connecting window
            // had already said "Connected… waiting for slice" (#348).
            // While slices are absent the connect flow owns the narration;
            // once they exist, this is real information about where the
            // operator returned to.
            // Held while a send's transmit notice is due (rulings round three):
            // it was said ahead of the notice on the second bench. And while a
            // send's own sentence is being said: it cut "Sending cq, 15
            // minutes." on the fourth.
            if (Radios.TransmitSliceNotice.HomeArrivalHeld)
            {
                JJTrace.Tracing.TraceLine("Return status held; a send's transmit notice is due or its sentence is being said",
                    System.Diagnostics.TraceLevel.Info);
                return;
            }
            // Bound BEFORE it is built (round four, Codex's re-check B3): the
            // sentence carries the condition that makes it true, its slice, that
            // slice's frequency, mode and letter, the connection and listening,
            // and the arbiter asks it before any replay. Its own subject still
            // lets the rig retire it outright (rulings round three).
            Func<bool?> stillTrue = rig.BindReturnStatus();
            // The text and Sprint 49's own answer come from one reading of the
            // radio (Track N2 repair 1). A memory recall's landing names what the
            // recall asked for before the radio has answered (#1131), so main's
            // binding, which would call the radio's answer a change, is not used
            // for it and it is not marked live for retiring on a frequency
            // change; its own answer allows the radio's way there. (Trial merge
            // of Sprint 49 into main, 2026-12-12.)
            var status = Radios.RadioStatusBuilder.CaptureSpokenStatus(rig, asked);
            Func<bool?> holds = asked == null
                ? () => status.StillValid() ? stillTrue() : false
                : () => status.StillValid();
            Radios.ScreenReaderOutput.Speak(status.Text, Radios.VerbosityLevel.Chatty, subject: Radios.Speech.SpeechSubject.ReturnStatus,
                stillValid: holds);
            if (asked == null) rig.NoteReturnStatusSpoken();
        }
        else if (rig == null)
        {
            // #349: with no radio, nothing announces the return. The Home
            // display carries no populated fields on a cold start, so the
            // landing announcement that rides GotKeyboardFocus can stay
            // silent, and the interop layer may restore focus without
            // raising anything a screen reader voices — the only thing
            // Noel heard was the unnamed host pane, as "Pane". Say where
            // they came back to. Queued, not interrupting, so it lands
            // behind whatever the close itself announced; Critical, since
            // connection state is the always-spoken class.
            // Not when the startup reminder's close has just replayed Home's
            // arrival, which said where the operator is a moment ago.
            if (arrivalJustReplayed)
            {
                Tracing.TraceLine(
                    "FocusReturnCallback: no radio - where-you-are sentence left out; Home's replayed arrival just said it",
                    System.Diagnostics.TraceLevel.Info);
                return;
            }
            Tracing.TraceLine(
                "FocusReturnCallback: no radio - saying where the operator came back to (connect.no_radio.plain)",
                System.Diagnostics.TraceLevel.Info);
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("connect.no_radio.plain",
                    Radios.ScreenReaderOutput.CurrentVerbosity),
                Radios.Speech.SpeechIntent.Queue,
                Radios.VerbosityLevel.Critical);
        }
    }

    #endregion

    /// <summary>
    /// Land keyboard focus wherever Home currently keeps it: the rescue page's
    /// first button when the page is up, the frequency display otherwise.
    ///
    /// <para>Every "put the user back on Home" path goes through here. With no
    /// radio the frequency display is COLLAPSED, and WPF's Focus() on a
    /// collapsed element simply fails — focus then stays on a dismissed dialog
    /// or falls to the ElementHost pane, which a screen reader reads as "pane"
    /// and an operator experiences as the keyboard having stopped working.
    /// That failure is invisible in a diff, which is exactly why it gets one
    /// funnel instead of a check at each call site.</para>
    /// </summary>
    public void FocusHome()
    {
        if (FocusRescuePage()) return;
        FreqOut.FocusDisplay();
    }

    private void RescueConnectButton_Click(object sender, RoutedEventArgs e)
    {
        // No pre-announcement here, on purpose. The connect flow opens its own
        // windows, and a screen reader flushes its queue at every window
        // change — anything said now is destroyed before it is heard. The
        // arriving window carries its own state (globals.PendingDisconnectLead
        // is the same pattern from the other direction).
        if (SelectRadioCallback == null)
        {
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("connect.home.not_ready_to_connect"),
                VerbosityLevel.Critical, true);
            return;
        }

        // Sprint 42 Track D (#395): the whole flow — picker, Connecting
        // window, Start — runs inside this call, and its window churn must
        // not narrate itself over the connect narration. The end request is
        // in a finally so a cancelled picker or a thrown connect can never
        // leave the scope stuck; the finish decides between "narration owns
        // the announcement" and "run the return-to-app landing".
        BeginConnectFlowQuiet("rescue connect button", door: true);
        try
        {
            SelectRadioCallback.Invoke();
        }
        finally
        {
            EndConnectFlowQuiet("rescue connect flow returned", door: true);
        }
    }

    /// <summary>
    /// Sprint 31 Track R — the one addition Noel asked for on this page, in his
    /// own words: "if you can't connect, perhaps one needs to setup a radio /
    /// enroll it."
    ///
    /// <para>A deep link rather than a plain Settings open, and the distinction
    /// is the whole point: a page that exists because the operator is stuck
    /// must not answer a stuck operator with directions. The tab name is the
    /// SAME string the firmware advisory has used since Sprint 29
    /// (MainWindow.FirmwareAdvisory.cs), so this reuses a route already proven
    /// to land, rather than inventing a second one.</para>
    ///
    /// <para>Kept as its own button rather than repointing the Settings button:
    /// Settings is the general door, and an operator with no radio may equally
    /// want Audio, Updates or Diagnostics. Repointing it would buy back one tab
    /// stop by removing the only general route off the page.</para>
    /// </summary>
    private void RescueRadioSetupButton_Click(object sender, RoutedEventArgs e)
    {
        OpenSettingsCallback?.Invoke("Radio Setup");
    }

    private void RescueSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        // Empty string, not a tab name: Settings opens on its default tab.
        // SelectTabByHeader simply reports false for an unmatched header.
        OpenSettingsCallback?.Invoke(string.Empty);
    }

    private void RescueWorkshopButton_Click(object sender, RoutedEventArgs e)
    {
        // Deliberately on this page. The Workshop's "This Computer" section and
        // its microphone check exist precisely so an operator can prove their
        // input works with no radio in the picture; its radio-side sections
        // disable themselves — see AudioWorkshopDialog.UpdateRadioControlAvailability.
        Dialogs.AudioWorkshopDialog.ShowOrFocus(RigControl, 0);
    }

    private void RescueHelpButton_Click(object sender, RoutedEventArgs e)
    {
        // Open at the page that describes THIS page, not the help file's
        // front door — the operator pressing Help here is asking about the
        // room they are standing in.
        HelpLauncher.ShowHelp("RescueHome");
    }

    private void RescueExitButton_Click(object sender, RoutedEventArgs e)
    {
        CloseShellCallback?.Invoke();
    }

    #endregion

    #region UI Mode Management — Phase 8.5

    /// <summary>
    /// The window's mode: the radio keys, or Logging.
    /// </summary>
    /// <remarks>
    /// Classic and Modern tuning went with #1430 (ruled by Noel 2026-12-16:
    /// one tuning model, no setting, no way back). Logging keeps the number 2
    /// that <see cref="KeyCommandContext.GetActiveUIMode"/>, the registry's
    /// scope test and the tests rely on; 1, which was Modern, is not reused.
    /// </remarks>
    public enum UIMode
    {
        Radio = 0,
        Logging = 2
    }

    /// <summary>
    /// Current active UI mode.
    /// </summary>
    public UIMode ActiveUIMode { get; private set; } = UIMode.Radio;

    /// <summary>
    /// The operator's field-panel preference, remembered across mode switches
    /// so that going Classic → Modern → Classic does not silently re-show a
    /// panel they hid. Sprint 15 Track D.
    /// </summary>
    /// <remarks>
    /// <para><b>SESSION-SCOPED. It is not persisted, and this doc comment said
    /// it was until 2026-09-02</b> — "Persisted to operator profile via
    /// SaveFieldsPanelVisibleCallback". That callback and its Load counterpart
    /// were declared here in Sprint 15, invoked from three places, and
    /// <b>never assigned anywhere in the solution</b>, so both were permanently
    /// null and the load branch that read the profile never once executed.
    /// They are deleted rather than wired; see the Track E report and the
    /// register note on #500 for why. In short: nothing has depended on them
    /// for eighteen sprints, and persisting this particular preference would
    /// make the Alt+N trap permanent instead of survivable.</para>
    /// <para>The practical consequence, and it is the one the #500 entry got
    /// backwards: a restart brings the panel back because this defaults to
    /// true, NOT because a saved value was reloaded.</para>
    /// </remarks>
    public bool FieldsPanelUserVisible { get; set; } = true;

    /// <summary>
    /// Apply the specified UI mode — show/hide menus and panels.
    /// Central dispatcher matching Form1.ApplyUIMode().
    /// </summary>
    public void ApplyUIMode(UIMode mode)
    {
        ActiveUIMode = mode;
        Tracing.TraceLine($"ApplyUIMode: {mode}", TraceLevel.Info);

        // Route menu mode change to WinForms MenuStripBuilder
        MenuModeCallback?.Invoke(mode);

        switch (mode)
        {
            case UIMode.Radio:
                ShowRadioUI();
                break;
            case UIMode.Logging:
                ShowLoggingUI();
                break;
        }

        // #788: only a connected layout consumes the saved meters choice.
        // A tuning-mode change during the grace period or rescue must not
        // reopen what the no-radio shell hid. Set Visibility directly: ShowPanel
        // would announce "opened" and queue a focus move without an operator action.
        if (!_disconnectShellUp && !_rescueMode && _metersVisibilityBeforeDisconnect.HasValue)
        {
            MetersPanel.Visibility = _metersVisibilityBeforeDisconnect.Value;
            _metersVisibilityBeforeDisconnect = null;
        }

        // Rescue Home outranks the mode builders while it is up: every builder
        // above un-collapses radio controls unconditionally, so without this a
        // tuning-mode switch made with no radio would put the frequency display
        // and the CW text boxes back into the tab order behind the page.
        ApplyRescueVisibility();
    }

    /// <summary>
    /// Show the radio keys: radio controls visible, logging hidden.
    /// Rebuilds FreqOut if a radio is connected.
    /// </summary>
    private void ShowRadioUI()
    {
        RadioControlsPanel.Visibility = Visibility.Visible;

        // Restore user's field panel preference (Sprint 15 Track D). The
        // LoadFieldsPanelVisibleCallback branch that used to stand here was
        // dead — the callback was never assigned — so this line is what has
        // always decided the panel's visibility.
        // Not while Home has no radio: its fields would be the radio's that went.
        FieldsPanel.Visibility = FieldsPanelUserVisible && !NoRadioHomeHeld ? Visibility.Visible : Visibility.Collapsed;

        SetTextAreasVisible(true);
        LoggingPanel.Visibility = Visibility.Collapsed;

        if (RigControl != null && RadioIsOnHome)
            SetupFreqout();
    }

    /// <summary>
    /// Show Logging mode: radio controls hidden, log panel visible.
    /// </summary>
    private void ShowLoggingUI()
    {
        RadioControlsPanel.Visibility = Visibility.Collapsed;
        FieldsPanel.Visibility = Visibility.Collapsed;
        SetTextAreasVisible(false);
        LoggingPanel.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Toggle Logging Mode on/off.
    /// Matches Form1.ToggleLoggingMode().
    /// </summary>
    public void ToggleLoggingMode()
    {
        if (ActiveUIMode == UIMode.Logging)
            ExitLoggingMode();
        else
            EnterLoggingMode();
    }

    /// <summary>
    /// Enter Logging Mode from the radio keys.
    /// Matches Form1.EnterLoggingMode().
    ///
    /// In pure WPF, this is simple:
    /// - Set Visibility on the Grid rows (no ElementHost container issues)
    /// - Focus goes to LogEntryControl.CallSignBox, which lays the panel out
    ///   first: see <see cref="LogEntryControl.FocusCallSign"/>
    /// - No "unknown" announcement (no intermediate containers)
    /// - No focus trapping (Visibility.Collapsed removes from tab order)
    /// </summary>
    public void EnterLoggingMode()
    {
        if (ActiveUIMode == UIMode.Logging)
            return;

        _focusBeforeLogging = Keyboard.FocusedElement;
        ApplyUIMode(UIMode.Logging);

        // Update RadioPane with current radio state
        LoggingRadioPane.UpdateFromRadio();

        // Focus the CallSign field in LogEntryControl.
        LoggingLogEntry.FocusCallSign();

        Radios.ScreenReaderOutput.Speak(
            Radios.ScreenReaderOutput.CurrentVerbosity == VerbosityLevel.Chatty
                ? Radios.Lexicon.Get("connect.home.entering_logging") : "Logging mode",
            VerbosityLevel.Terse);
    }

    private IInputElement? _focusBeforeLogging;
    private bool _suppressLoggingHomePrefix;

    /// <summary>
    /// Exit Logging Mode, returning to the radio keys.
    /// Matches Form1.ExitLoggingMode().
    ///
    /// The ElementHost bugs that Sprint 7 fought are GONE:
    /// - No Keyboard.ClearFocus() needed (no WPF focus retained in hidden host)
    /// - No two-step focus dance (move WinForms first, then hide)
    /// - Just Visibility.Collapsed → focus moves naturally to visible content
    /// </summary>
    public void ExitLoggingMode()
    {
        if (ActiveUIMode != UIMode.Logging)
            return;

        // Phase 8.8+: Check for unsaved QSO, save LogPanel state

        // Speak before Home becomes visible and focus moves: NVDA then reads
        // its own Home/field announcement after our mode transition sentence.
        _suppressLoggingHomePrefix = true;
        // The sentence named a tuning mode until #1430 (2026-12-16); there is
        // one radio state now. DRAFT wording, awaiting Codex.
        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.home.leaving_logging"),
            Radios.Speech.SpeechIntent.Interrupt, VerbosityLevel.Terse,
            subject: Radios.Speech.SpeechSubject.OperatingModeChange);
        ApplyUIMode(UIMode.Radio);

        // The mode switch hides Home temporarily. Restore the actual field or
        // expander control the operator was using when it becomes visible again.
        var priorFocus = _focusBeforeLogging;
        _focusBeforeLogging = null;
        if (priorFocus is UIElement element && element.IsVisible && element.IsEnabled)
            Keyboard.Focus(priorFocus);
        else
            FocusHome();

        // The focus prefix is posted at Normal priority. Clear the one-shot
        // after that post, including when focus landed on an expander instead.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,
            new Action(() => _suppressLoggingHomePrefix = false));

    }

    #endregion

    #region Keyboard Routing — Phase 8.6

    /// <summary>
    /// Delegate for routing keyboard commands to the VB.NET KeyCommands system.
    /// Set by ApplicationEvents.vb after creating the KeyCommands instance.
    /// Takes a WinForms Keys value, returns true if the key was consumed.
    /// </summary>
    public Func<System.Windows.Forms.Keys, bool>? DoCommandHandler { get; set; }

    /// <summary>
    /// The live KeyCommands registry instance. Set by ApplicationEvents.vb
    /// right after the DoCommandHandler wiring. The Keys dialog (Tools →
    /// Hotkey Editor / Help → Key Assignments) edits bindings through this.
    /// </summary>
    public KeyCommands? KeyCommandsRef { get; set; }

    /// <summary>
    /// Registry handler target for CommandValues.ToggleFreqReadout — toggles
    /// the frequency speech readout. Radio scope guards the no-radio case in
    /// dispatch, but keep a spoken fallback for safety.
    /// </summary>
    public void ToggleFreqReadoutCommand()
    {
        if (_freqOutHandlers != null)
            _freqOutHandlers.ToggleFreqReadout();
        else
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.home.no_radio"),
                VerbosityLevel.Critical, true);
    }

    /// <summary>
    /// Window-level PreviewKeyDown — intercepts ALL keys before child controls.
    /// Replaces Form1.ProcessCmdKey override.
    ///
    /// Priority order:
    /// 1. Hard-wired meta-commands (Ctrl+Shift+M/L for mode switching)
    /// 2. Scope-aware KeyCommands.DoCommand() via DoCommandHandler delegate
    /// 3. Pass through to focused control (WPF default behavior)
    ///
    /// This is THE fix for the ElementHost keyboard forwarding hack.
    /// In pure WPF, PreviewKeyDown on the Window sees every key, period.
    /// No more PreviewKeyDown→BeginInvoke→Form1 chain.
    ///
    /// Alt and F10 are NOT handled here — they activate the native Win32 HMENU
    /// menu bar automatically via DefWindowProc in the WinForms message loop.
    /// </summary>
    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Sprint 28 Phase 3.5 (2026-04-21) — the Ctrl+Tab short-circuit that
        // opened the action toolbar has been removed. Ctrl+Tab / Ctrl+Shift+Tab
        // now flow through to ScreenFieldsPanel.FocusNextExpander, restoring
        // the industry-standard pane-navigation pattern. The action toolbar's
        // popup-menu form is disabled pending redesign (see memory
        // project_action_toolbar_redesign.md). ShowActionToolbar /
        // ExecuteActionToolbarItem code retained in this file for the future
        // redesign to build on.
        var rawKey = e.Key == Key.System ? e.SystemKey : e.Key;
        // Any key outlives a pending late reply (#1117, repair round 3).
        NoteOperatorKey();
        // Before any key the window takes itself, a number half typed in a
        // value field goes (#1574). An Escape taken here drops it too, in the
        // field, after the unkeying or stopping it came for.
        Controls.ValueFieldControl.BeforeAWindowActsOn(e);
        if (KeyCommands.AValueLayerIsLive && KeyCommandsRef?.StopLayerTune(WpfKeyConverter.ToWinFormsKeys(e)) == true)
        {
            e.Handled = true;
            return;
        }
        if (rawKey == Key.Tab && (Keyboard.Modifiers == ModifierKeys.Control ||
            Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) &&
            (FreqOut.IsKeyboardFocusWithin || FieldsPanel.IsKeyboardFocusWithin))
        {
            if (FieldsPanel.Visibility == Visibility.Visible)
                FieldsPanel.FocusNextHomePane((Keyboard.Modifiers & ModifierKeys.Shift) == 0);
            else FocusHome();
            e.Handled = true;
            return;
        }
        // #583 evidence, diagnostic only. Same KEYROUTE tag as the shell's
        // ProcessCmdKey, so a capture shows which of the two saw the key first.
        // Key.System is reported separately because it is how WPF marks a key
        // pressed while Alt owns the keyboard.
        Tracing.TraceLine($"KEYROUTE wpf.MainWindow_PreviewKeyDown key={rawKey} viaSystem={e.Key == Key.System} mods={Keyboard.Modifiers} handled={e.Handled} focus={Keyboard.FocusedElement?.GetType().Name}", TraceLevel.Info);
        // #778c round three: the measurement the dialog lock waits on. One
        // line per Space key event under a detailed capture, ahead of every
        // branch that can return; it changes nothing about what the key does.
        if (rawKey == Key.Space)
            SpaceKeyTimingTrace.Note(down: true, WpfKeyConverter.ToWinFormsKeys(e), e.IsRepeat, SpaceKeyTimingTrace.HomeDoor);
        // A Space held back while a layer window was coming, in case the hook
        // that eats its repeats has gone (#749): never a press here, or it
        // would key the radio.
        if (rawKey == Key.Space && SystemWideKeys.RetainedSpaceAfterHookLoss(down: true))
        {
            e.Handled = true;
            return;
        }
        // Let regular Tab (and Ctrl+Tab / Ctrl+Shift+Tab) pass through to
        // WPF default handling / child-panel PreviewKeyDown handlers —
        // UNLESS a value layer is live (#778c; Noel, 2026-10-21 06:32: "Once
        // in a layer, tab gets refused"). Then Tab falls on to step 4 like
        // any other key and the layer refuses it with its ordinary answer,
        // as a layer in a dialog already did; Home's focus does not move
        // behind an open layer. Ctrl+Tab and Ctrl+Shift+Tab (pane
        // navigation) take the same route (ruled by Noel 2026-10-21 07:41:
        // "yep that's right"). With no layer live nothing here changed.
        if (rawKey == Key.Tab && !KeyCommands.AValueLayerIsLive)
            return;

        // 1. Former hard-wired meta-commands (Ctrl+Shift+M tuning mode,
        // Ctrl+Shift+L logging mode, Ctrl+Shift+F frequency readout, and
        // Ctrl+Alt+F read filter values) now live in the KeyCommands registry
        // as ToggleTuningMode / ToggleLoggingMode / ToggleFreqReadout /
        // SpeakRXFilter — dispatched at step 4 below. QB Track H (2026-08-07):
        // the hard-wired versions silently shadowed registry bindings on the
        // same chords (MemoryScan, SpeakFrequency, SearchLog-in-Logging) and
        // were invisible to the Keys surface and Command Finder.

        // 1c. Universal Home keys (M/V/R/X/Q/=) with no radio: one answer for
        //     the whole no-radio surface (#372, #356, #338).
        //
        // These six are the universal Home keys, handled ahead of the field
        // handlers. With no radio there are two surfaces a Home key can land
        // on, and this guard answers both, in the field handlers' own words:
        //
        //  * Home's fields AFTER a disconnect. The fields survive it
        //    (FrequencyDisplay.Clear blanks their text and keeps them), so
        //    every other Home key reaches its field handler, which says
        //    connect.command_needs_radio. These six used to be claimed here
        //    first and answered "JJ Flexible Home, no radio connected", a
        //    second sentence for one state. (This comment used to say the
        //    fields do not exist with no radio, which is true only before the
        //    first connect.)
        //  * The rescue page, which is what holds focus BEFORE the first
        //    connect (and after a disconnect that raised it): the frequency
        //    display is collapsed, no field exists, and nothing else would
        //    answer these keys at all.
        //
        // Gated on focus being in one of those two places, so outside Home
        // (menu bar, dialogs, the Command Finder) the letters are typed as
        // usual, and on bare presses only: Shift+M and Shift+, are registry
        // chords, which the DoCommand guard answers with their own action
        // label. Keys that do nothing anywhere are not claimed.
        if (ClaimsNoRadioHomeKey(rawKey, Keyboard.Modifiers, haveRig: RigControl != null,
                focusOnHomeOrRescue: FreqOut.IsKeyboardFocusWithin
                    || (_rescueMode && RescuePanel.IsKeyboardFocusWithin)))
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.command_needs_radio"),
                VerbosityLevel.Critical, true);
            e.Handled = true;
            return;
        }

        // 1b. A voice message going out stops on Escape from anywhere in the
        //     main window (Sprint 48 Track A, #151). The message key keyed the
        //     radio itself, so the PTT controller is Idle and its own Escape
        //     rule below never fires for this carrier; this is the same
        //     convention — Escape stops a transmission you are not holding a
        //     key for — stated for the one transmitter the controller does not
        //     own. Ahead of the mode cancels on purpose: RF first.
        if (rawKey == Key.Escape && VoiceMessageSender.InFlight)
        {
            VoiceMessageSender.Stop();
            e.Handled = true;
            return;
        }

        // 1c. Play from computer on the speakers: Play pauses it and carries it
        //     on, so Escape is what stops it, paused or not (#835 fix round;
        //     Noel, 2026-10-28 21:20). Only while one is playing or paused, so
        //     Escape's other meanings below are untouched the rest of the time.
        if (rawKey == Key.Escape && RecorderControls.StopSpeakersOnEscape())
        {
            e.Handled = true;
            return;
        }

        // 2. Filter hotkeys (bracket keys) — Modern and Classic modes (not Logging)
        if (ActiveUIMode != UIMode.Logging && _freqOutHandlers != null && _radioPowerOn)
        {
            // Escape cancels filter edge selection mode
            if (rawKey == Key.Escape && _freqOutHandlers.InFilterEdgeMode)
            {
                _freqOutHandlers.CancelFilterEdgeMode();
                e.Handled = true;
                return;
            }
            // Escape also cancels RIT/XIT scale-adjust mode. The field handler
            // catches Escape when focus is still on RIT/XIT, but if focus has
            // drifted (or the user simply hits Escape from elsewhere) we want
            // the mode-bail to work from anywhere.
            if (rawKey == Key.Escape && _freqOutHandlers.InRitXitScaleAdjustMode)
            {
                _freqOutHandlers.CancelRitXitScaleAdjust();
                e.Handled = true;
                return;
            }
            if (rawKey == Key.OemOpenBrackets || rawKey == Key.OemCloseBrackets)
            {
                // With a layer open every bracket is the layer's, to use or
                // to refuse (#778; Noel, 2026-10-21 06:37). With none live
                // nothing is asked, and the filter keys work as ever.
                if (KeyCommands.AValueLayerIsLive &&
                    WithKeyRepeat(e.IsRepeat, () => KeyCommands.LiveLayerTakesKeyFirst(WpfKeyConverter.ToWinFormsKeys(e))))
                {
                    e.Handled = true;
                    return;
                }
                // After a drop there is no filter to change (the radio is still
                // assigned): on Home the key says so, elsewhere it is not ours.
                if (HomeRadioFell && FreqOut.IsKeyboardFocusWithin)
                {
                    if (!e.IsRepeat) SayNoRadioForKey();
                    e.Handled = true;
                }
                else if (!HomeRadioFell) _freqOutHandlers.HandleFilterHotkey(e);
                if (e.Handled) return;
            }
        }

        // 2z. A push-to-talk key held through a dropped connection (#596) is
        //     not a press, with or without a radio: swallowed BEFORE step 3's
        //     gate, so the stream it keeps sending is seen whole and cannot
        //     key the radio the moment it comes back.
        if (rawKey == Key.Space
            && (Keyboard.Modifiers == ModifierKeys.Control || Keyboard.Modifiers == ModifierKeys.Shift)
            && PttHeldThroughDrop(down: true))
        {
            // Shift+Space too (Codex's check, B3): the lock key's stream must be
            // seen whole while the radio is gone, or a held lock key's next pair
            // after the reconnect would read as a fresh press and key.
            e.Handled = true;
            return;
        }

        // 3. PTT keys — Ctrl+Space (hold), Shift+Space (lock toggle), Escape (unlock)
        //    Active when focus is in the Home fields OR the Home field groups
        //    (ScreenFields expanders), radio powered on. Requires modifier
        //    keys to prevent accidental transmit.
        //
        //    Audio Arc Keys Track (2026-08-11): the gate was FreqOut-only,
        //    which made Ctrl+Space silently dead while riding a value in the
        //    expanders — precisely where an operator adjusting Mic Level
        //    wants to key up (research-queue field report). The expander
        //    panel uses no Space chords, so nothing is shadowed. Escape
        //    keeps its layering: while transmitting it unkeys FIRST (Track
        //    A's PTT-safety rule); when not transmitting it falls through
        //    to the expander's collapse-group behavior as before. Logging
        //    text fields remain outside the gate on purpose.
        if (_pttController != null && _radioPowerOn &&
            (FreqOut.IsKeyboardFocusWithin || FieldsPanel.IsKeyboardFocusWithin))
        {
            if (rawKey == Key.Space && Keyboard.Modifiers is ModifierKeys.Shift or ModifierKeys.Control
                && NothingToKeyAfterDrop)
            {
                if (!e.IsRepeat) SayNoRadioForKey();
                e.Handled = true;
                return;
            }

            if (rawKey == Key.Space && Keyboard.Modifiers == ModifierKeys.Shift)
            {
                LockKeyDown(e.IsRepeat);
                e.Handled = true;
                return;
            }

            if (rawKey == Key.Space && Keyboard.Modifiers == ModifierKeys.Control)
            {
                if (!e.IsRepeat) PttKeyDownEdge(PttDoor.Home);
                e.Handled = true;
                return;
            }

            if (rawKey == Key.Escape && _pttController.IsTransmitting)
            {
                // #778c repair round two, Codex B1 (PRE-EXISTING here): the
                // controller's transition is not the whole of it. Ending a
                // LOCK, the input state the edges keep (a deferred release,
                // the repeat guard) goes too. A HOLD the operator may still
                // be pressing is latched instead, not forgotten (#1089), so
                // a reader's next synthetic down keys nothing until a real
                // release; that reverses B1's forgetting on purpose.
                EndTransmitOutsideTheEdges("Escape on Home", () => _pttController.EscapeUnlock());
                e.Handled = true;
                return;
            }
        }

        // 4. Route through scope-aware KeyCommands registry
        if (DoCommandHandler != null)
        {
            var winFormsKey = WpfKeyConverter.ToWinFormsKeys(e);
            // The registry takes the chord only, so the key event's repeat flag
            // is held here for the tune key's press gate while the command runs
            // (batch 14 repair 12): a genuine key repeat then does nothing.
            bool handled = winFormsKey != System.Windows.Forms.Keys.None
                && WithKeyRepeat(e.IsRepeat, () => DoCommandHandler(winFormsKey));
            if (handled)
            {
                e.Handled = true;
                return;
            }
        }

        // #1288 repair 1 (N5): Escape on the Offset field with a size typed
        // and not set drops that size first; it reaches the field instead of
        // closing an open field group, or the typed digits would stay pending
        // and a later plus would set them. One question since #1429, not a
        // second special case: is a number pending on the focused slice-row
        // field, the Offset field's size or a Frequency field entry (#1414's
        // second blocker was this same gate missed for the Frequency field).
        // And a number waiting in a value field (#1574): it reaches that field.
        if (rawKey == Key.Escape && Keyboard.Modifiers == ModifierKeys.None &&
            (FreqOut.IsKeyboardFocusWithin || FieldsPanel.IsKeyboardFocusWithin) &&
            !(FreqOut.IsKeyboardFocusWithin && _freqOutHandlers?.SliceRowEntryPending == true) &&
            !Controls.ValueFieldControl.ANumberIsWaiting &&
            FieldsPanel.TryCloseExpandedGroups())
        {
            e.Handled = true;
            return;
        }

        // 5. Fall through to focused control (default WPF behavior)
    }

    private static bool IsUniversalHomeKey(Key key) =>
        key == Key.M || key == Key.V || key == Key.R || key == Key.X
        || key == Key.Q || key == Key.OemPlus;

    /// <summary>
    /// Does step 1c answer this key with "No radio connected"? Pure, so the
    /// whole no-radio surface is tested without a window (#372): a bare
    /// universal Home key, no radio, focus on Home's fields or the rescue page.
    /// </summary>
    internal static bool ClaimsNoRadioHomeKey(Key key, ModifierKeys mods, bool haveRig, bool focusOnHomeOrRescue) =>
        !haveRig && mods == ModifierKeys.None && focusOnHomeOrRescue && IsUniversalHomeKey(key);

    /// <summary>
    /// PreviewKeyUp — handles Ctrl+Space release for PTT hold mode.
    /// Catches Space release regardless of Ctrl state (user may release Ctrl first).
    /// </summary>
    private void MainWindow_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        var rawKey = e.Key == Key.System ? e.SystemKey : e.Key;

        if (rawKey == Key.Space)
        {
            // #778c round three: the measurement trace, see the key-down.
            SpaceKeyTimingTrace.Note(down: false, WpfKeyConverter.ToWinFormsKeys(e), e.IsRepeat, SpaceKeyTimingTrace.HomeDoor);
            // A real hold's release goes first; any other may be the up of a
            // Space held back for a layer window (#749), which Home never saw
            // go down.
            if (_pttController?.State != PttSafetyController.PttState.PttHold
                && SystemWideKeys.RetainedSpaceAfterHookLoss(down: false))
            {
                e.Handled = true;
                return;
            }
            // #596: a key held through a dropped connection has its up seen
            // whole, before anything else reads it.
            PttHeldThroughDrop(down: false);
            NoteLockSpaceUp(Environment.TickCount64);
            // Detection only (#800): a lock release too fast to be human is
            // counted and traced, and changes nothing.
            _lockPairDetector.NoteUp(Environment.TickCount64);
            // Read the state BEFORE the edge runs: a consumed release takes the
            // controller out of PttHold, and asking afterwards would let the
            // very key-up that unkeyed fall through to the focused control.
            bool wasHold = _pttController != null
                           && _pttController.State == PttSafetyController.PttState.PttHold;
            PttKeyUpEdge();
            if (wasHold) e.Handled = true;
        }
    }

    // ── One push-to-talk edge pipeline, two doors (#307, Sprint 48 Track B) ──
    //
    // Ctrl+Space inside the window and the system-wide chord from another
    // program both arrive HERE, so the repeat guard, the JAWS absorber (#216)
    // and the safety controller are one path with two entrances rather than
    // two paths that drift. SystemWideKeys posts its edges to this dispatcher
    // and never touches the controller itself.

    /// <summary>Which door keyed the hold in flight (#778c repair round two, Codex F2).</summary>
    internal enum PttDoor
    {
        /// <summary>No hold keyed through the edges since the last reset.</summary>
        None,
        /// <summary>Home's step 3: Ctrl+Space with focus in the Home fields.</summary>
        Home,
        /// <summary>The dialog door, <see cref="DialogTransmitKeys"/>.</summary>
        Dialog,
        /// <summary>The system-wide chord, <see cref="SystemWideKeys"/>.</summary>
        SystemWide,
    }

    /// <summary>
    /// The door that keyed the hold the controller is in. Read with the
    /// controller's state, never alone: a stale value with the controller
    /// Idle means nothing. The dialog door's window-loss release asks this
    /// before unkeying, so a hold another door keyed later is not its to end.
    /// </summary>
    private PttDoor _pttHoldDoor;

    /// <summary>
    /// A push-to-talk DOWN edge, repeats already removed by the caller:
    /// key the transmitter unless a hold is already in flight.
    /// </summary>
    private void PttKeyDownEdge(PttDoor door)
    {
        if (_pttController == null || _pttKeyDown) return; // redundant down events
        _pttKeyDown = true;
        if (_pttHoldFilter.NoteDown(Environment.TickCount64) ==
            Radios.PttHoldFilter.DownAction.ContinueHold)
        {
            // The synthetic re-down of a hold being absorbed
            // (#216): the transmitter never dropped, so there is
            // nothing to key — just stand down the pending
            // deferred release. After the app ended the hold itself
            // (round five, 7a) this is the same down, and it keys nothing
            // for the same reason: the operator never let go.
            _pttDeferTimer?.Stop();
        }
        else
        {
            // A fresh press by the filter's reading: whatever the app ended
            // before it is behind us, and this one keys as normal.
            EndAppEndedHold("a new press");
            _pttHoldDoor = door;
            _pttController.PttDown();
        }
    }

    /// <summary>
    /// The app is ending a push-to-talk hold the operator may still be
    /// pressing (round five, 7a): leave the hold filter reading the key as
    /// held, so the next synthetic down of a screen reader that sends pairs
    /// does not key the radio again. See <see cref="_pttHoldEndedByApp"/>.
    /// Only for a hold; a lock or any other state has no key held down, and
    /// its input state goes exactly as it always has.
    /// </summary>
    private void LatchAppEndedHold(string why)
    {
        _pttHoldEndedByApp = true;
        _pttLatchDoor = _pttHoldDoor;
        _pttHoldDoor = PttDoor.None;
        // Only the repeat guard goes, as at a dialog's window loss (#900), and
        // here, at the latch itself, so every route that latches gets it once
        // (#1089): Escape, the radio's own off, a reference's end, the hard
        // kill, the fifteen-minute limit and the reflected-power cut. The up
        // the guard waits for may never reach us (focus can leave before the
        // key comes up), and a guard left set silently swallowed the next
        // press. Every door drops a held key's repeats before the edge, and
        // every up that does arrive clears the guard anyway, so the guard is
        // not what stops a held key keying again; the latch and the hold
        // filter are (the second check of #1089, N1).
        _pttKeyDown = false;
        Tracing.TraceLine("PTT: the app ended a held push to talk (" + why + "); until the key is"
            + " really let go, a down the hold filter reads as the hold continuing keys nothing", TraceLevel.Info);
    }

    /// <summary>The operator really let go, or pressed afresh: the latch ends, silently.</summary>
    private void EndAppEndedHold(string why)
    {
        if (!_pttHoldEndedByApp) return;
        _pttHoldEndedByApp = false;
        _pttLatchDoor = PttDoor.None;
        Tracing.TraceLine("PTT: the hold the app ended is over (" + why + ")", TraceLevel.Info);
    }

    /// <summary>
    /// A reference recording reached its end under the app's own key, and
    /// its tail has run (Unified takes, round three 5b; round five 7a): let go
    /// of the key through the controller. A HOLD the operator may still be
    /// pressing is latched rather than forgotten, so a screen reader's
    /// synthetic re-down cannot key the radio again; anything else (the lock,
    /// the transmit toggle) forgets its input state as Escape does. True when
    /// it unkeyed.
    /// </summary>
    internal bool HandleReferenceEndUnkey()
    {
        if (_pttController == null || !_pttController.IsTransmitting) return false;
        bool held = _pttController.State == PttSafetyController.PttState.PttHold;
        // No "Receiving" (round five, 7c; Noel 2026-11-06 03:13): the
        // reference's finished sentence is the only thing said.
        _pttController.EndAfterReference();
        if (held) LatchAppEndedHold("a reference recording finished");
        else ResetPttInput();
        return true;
    }

    /// <summary>
    /// End a transmission from outside the key edges (#1089): Escape on Home,
    /// Escape in a dialog, and the radio stopping on its own (which is also
    /// where a hard kill can arrive first). A HOLD the operator may still be
    /// pressing is latched as an app-ended hold rather than forgotten, the same
    /// test <see cref="HandleReferenceEndUnkey"/> makes, so under a screen
    /// reader that delivers a held key as down/up pairs the next synthetic down
    /// keys nothing until the hold filter confirms a real release; under one
    /// that delivers a real hold, the operator's real up ends the latch at
    /// once. Anything else (the lock, the transmit toggle) has no key held, and
    /// its input state goes exactly as before.
    /// </summary>
    private void EndTransmitOutsideTheEdges(string why, Action end)
    {
        bool held = _pttController != null && _pttController.State == PttSafetyController.PttState.PttHold;
        end();
        // A hold is latched, which also clears the repeat guard (see
        // LatchAppEndedHold, #1089).
        if (held) LatchAppEndedHold(why);
        else ResetPttInput();
    }

    /// <summary>
    /// Forget everything the edges know about a hold, without touching the
    /// controller: the deferred release, the repeat guard, the hold filter's
    /// press in flight (what it has learned about the reader stays), and the
    /// door. Called by every path that ends a transmission OUTSIDE the key
    /// edges (#778c repair round two, Codex B1) when no key is held: Escape on
    /// Home and in a dialog, the radio turning transmit off on its own, and a
    /// reference recording's end, each through
    /// <see cref="EndTransmitOutsideTheEdges"/> or its own test, which LATCH a
    /// hold instead (#1089, #900); and the radio closing or dropping, which
    /// forget everything. Without it a deferred release left pending swallows
    /// the next Ctrl+Space as a continuation of a transmission Escape ended.
    /// </summary>
    private void ResetPttInput()
    {
        _pttDeferTimer?.Stop();
        _pttHoldFilter.Reset();
        _pttKeyDown = false;
        _pttHoldDoor = PttDoor.None;
        // A hold the app ended goes with the rest (round five, 7a). Since
        // #1089 Escape and the radio's own off LATCH a hold and never reach
        // here for one; this runs for a lock, a teardown or the radio closing.
        _pttHoldEndedByApp = false;
        _pttLatchDoor = PttDoor.None;
    }

    /// <summary>
    /// A push-to-talk UP edge, whatever the modifiers are doing by now (the
    /// operator may release Ctrl first). Unkeys through the absorber when a
    /// hold is in flight; otherwise only clears the repeat guard, so a lock
    /// the operator latched mid-hold is left alone.
    /// </summary>
    private void PttKeyUpEdge()
    {
        if (_pttController != null && _pttController.State == PttSafetyController.PttState.PttHold)
        {
            _pttKeyDown = false;
            if (_pttHoldFilter.NoteUp(Environment.TickCount64) ==
                Radios.PttHoldFilter.UpAction.DeferRelease)
            {
                // #216: this release may be a screen reader's synthetic pair
                // rather than the operator letting go. Keep transmitting; if
                // no re-down claims it within the learned window, the timer
                // performs the real release. Costs a fraction of a second of
                // carrier tail on a synthesising reader; costs nothing under
                // one that delivers real holds, because the filter never
                // arms there.
                if (!_pttFilterArmTraced && _pttHoldFilter.SynthesisDetected)
                {
                    _pttFilterArmTraced = true;
                    Tracing.TraceLine("PTT: screen reader is synthesising key-release pairs for a"
                        + " held Ctrl+Space (release " + _pttHoldFilter.SyntheticReleaseCount
                        + " arrived too fast to be human). Absorbing releases so transmit stays"
                        + " keyed. Windows repeat delay on this machine is "
                        + _pttHoldFilter.KeyRepeatDelayMs + " ms, so the first gap of a press is"
                        + " bridged with " + _pttHoldFilter.FirstGapDeferMs + " ms and gaps inside"
                        + " the repeat stream with " + _pttHoldFilter.RepeatGapDeferMs + " ms."
                        + " Two windows, because they measure two different things: sharing one"
                        + " is what chopped the start of every press before 2026-08-26.",
                        TraceLevel.Error);
                }
                StartPttDeferTimer(_pttHoldFilter.DeferMs);
            }
            else
            {
                _pttController.PttUp();
            }
        }
        else if (_pttHoldEndedByApp)
        {
            // The app ended this hold (round five, 7a), and the filter still
            // reads the key as held: this up is judged exactly as it would be
            // in the hold. Passed straight through, it is the operator letting
            // go; deferred, only the timer running out with no re-down says so.
            _pttKeyDown = false;
            if (_pttHoldFilter.NoteUp(Environment.TickCount64) ==
                Radios.PttHoldFilter.UpAction.DeferRelease)
                StartPttDeferTimer(_pttHoldFilter.DeferMs);
            else
                EndAppEndedHold("the key was let go");
        }
        else
        {
            _pttKeyDown = false; // Clear flag even if PTT state changed (e.g., locked)
        }
    }

    /// <summary>
    /// The system-wide push to talk's door into the pipeline above, on the
    /// dispatcher. With no powered radio the DOWN says so — a key pressed
    /// from another program into a radio that is not there must not fail
    /// silently (#307) — and the UP is simply nothing to release.
    /// </summary>
    internal void HandleSystemWidePttEdge(bool down) => PttEdgeFromOutsideHome(down, PttDoor.SystemWide);

    /// <summary>
    /// Detection only (#800): counts a lock-key release that arrives too soon
    /// after its press to be human, the pattern the controller uses for push
    /// to talk. No measurement has shown such a pair on Shift+Space under
    /// either reader, so nothing is built on it; the trace would say so.
    /// </summary>
    private readonly Radios.LockKeyPairDetector _lockPairDetector = new Radios.LockKeyPairDetector();

    /// <summary>
    /// Home's transmit lock key, Shift+Space, decided at key-DOWN with no
    /// pending state (#800). A held key is ONE press: it toggles the lock
    /// once, however long it is held and whatever repeats the screen reader
    /// sends (Noel, 2026-10-21 20:46: "holding it should just lock and unlock
    /// it for sure"). Until this, every auto-repeat toggled it — on 2026-10-21
    /// a Shift+Space held about 0.8 s keyed and unkeyed the radio sixteen
    /// times in under a second into a high-reflection load, and on 2026-10-22
    /// JAWS was measured delivering a hold the same way: repeat key-downs
    /// every ~31 ms from 500 ms in. Same rule as the Ctrl+Space branch beside
    /// it and as the system-wide chord, which latches on its first down.
    /// Nothing is decided at key-up (#778c, Codex B5): a press decided there
    /// survived Escape and a window change and keyed on a later unrelated
    /// Space release.
    /// </summary>
    internal void LockKeyDown(bool isRepeat)
    {
        // #596, Codex's check B3: a key held through a dropped connection is
        // not a press, repeats included, so its stream is seen whole.
        if (PttHeldThroughDrop(down: true)) return;
        if (isRepeat) return;   // a held key is one press
        _lockKeyDown = true;
        _lockStreamUpMs = long.MinValue;
        _lockPairDetector.NoteDown(Environment.TickCount64);
        _pttController?.ToggleLock();
    }

    /// <summary>
    /// Home's lock key is physically down (its first down seen, its Space up
    /// not yet): read by the drop and the teardown, which remember a key held
    /// through them (#596, Codex's check, B3).
    /// </summary>
    private bool _lockKeyDown;

    /// <summary>
    /// When the lock key's last up arrived, while its stream may still be
    /// going (a synthesising reader's next pair), or MinValue (#596 N2).
    /// </summary>
    private long _lockStreamUpMs = long.MinValue;

    /// <summary>
    /// A Space up on Home: a lock key in flight is now "up", but under a
    /// synthesising reader the same hold's next pair may follow, so the time
    /// is kept for the drop to read (#596 N2).
    /// </summary>
    internal void NoteLockSpaceUp(long nowMs)
    {
        if (_lockKeyDown) _lockStreamUpMs = nowMs;
        _lockKeyDown = false;
    }

    /// <summary>
    /// The lock key's stream may still be going: its last up is no older than
    /// the first gap of a hold on this machine (one and a half repeat delays,
    /// which covers the gap before a synthesising reader's first pair and
    /// every gap after it). This only decides whether a drop REMEMBERS the
    /// key; it never lets a remembered key go (Noel, 2026-11-04 06:56: a hold
    /// remembered through a drop is not forgotten after silence).
    /// </summary>
    private bool LockStreamMayContinue(long nowMs) =>
        _lockStreamUpMs != long.MinValue && nowMs - _lockStreamUpMs <= _pttHoldFilter.FirstGapDeferMs;

    /// <summary>
    /// A door that sees one toggle per press and no separate up (the
    /// system-wide lock's chord, the Transmit button's Space, which clicks on
    /// release) asks the held-through-drop guard as a press and its release
    /// together. True when it belongs to a key held through a dropped
    /// connection and must toggle nothing (#596, Codex's check, B3).
    /// </summary>
    private bool ToggleHeldThroughDrop()
    {
        var guard = _pttHeldThroughDrop;
        if (guard == null || !guard.Armed) return false;
        long now = Environment.TickCount64;
        bool swallow = guard.SwallowDown(now);
        if (swallow) guard.NoteUp(now);
        else Tracing.TraceLine("PTT: the key held through the dropped connection was let go; this toggle acts as usual",
            TraceLevel.Info);
        return swallow;
    }

    /// <summary>A key asked for a radio whose connection has fallen: the sentence the Home keys have for no radio.</summary>
    private static void SayNoRadioForKey() =>
        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.command_needs_radio"), VerbosityLevel.Critical, true);

    /// <summary>The system-wide transmit lock: what Shift+Space does inside the window.</summary>
    internal void HandleSystemWideLockToggle()
    {
        if (ToggleHeldThroughDrop()) return;
        if (_pttController == null || !_radioPowerOn || NothingToKeyAfterDrop)
        {
            Radios.ScreenReaderOutput.SpeakNoRadioConnected();
            return;
        }
        _pttController.ToggleLock();
        // A toggle is a press and its release at once: its stream may go on
        // (#596 N2), so a drop in the gap after it remembers the key.
        _lockStreamUpMs = Environment.TickCount64;
    }

    /// <summary>
    /// The dialog door (#778c): Ctrl+Space pressed in any WPF window that is
    /// not Home, from <see cref="DialogTransmitKeys"/>. Same gate and same
    /// edges as the system-wide door; Home's own step 3 gate (focus in the
    /// Home fields) does not apply, because the dialog IS the focus.
    /// </summary>
    internal void HandleDialogPttEdge(bool down) => PttEdgeFromOutsideHome(down, PttDoor.Dialog);

    /// <summary>
    /// The dialog door's Escape (#778c repair round one, B1): while the
    /// controller is transmitting, locked or held, unkey as Home's step 3
    /// does and report true so the door consumes the key and the dialog stays
    /// open. False when nothing was transmitting, so Escape closes the dialog
    /// as usual. The edges' input state goes with the transmission (round
    /// two, Codex B1), exactly as on Home.
    /// </summary>
    internal bool HandleDialogEscapeUnkey()
    {
        if (_pttController == null || !_pttController.IsTransmitting) return false;
        EndTransmitOutsideTheEdges("Escape in a dialog", () => _pttController.EscapeUnlock());
        return true;
    }

    /// <summary>
    /// The dialog door's wiring into the edges (#778c), and the reference's
    /// end into the same edges (Unified takes, round five, 7a). One method so
    /// the windowless tests wire exactly what the constructor wires (round five
    /// repair, 7h-3), rather than a copy that can drift from it.
    /// </summary>
    internal void WireDialogTransmitKeys()
    {
        DialogTransmitKeys.PttEdge = HandleDialogPttEdge;
        DialogTransmitKeys.HoldInFlight =
            () => _pttController != null && _pttController.State == PttSafetyController.PttState.PttHold;
        // Round five repair (7h-3): a hold the app ended is still input the
        // door must see through to a real release, or to its window going.
        DialogTransmitKeys.AppEndedHoldPending = () => _pttHoldEndedByApp;
        DialogTransmitKeys.EscapeUnkey = HandleDialogEscapeUnkey;
        DialogTransmitKeys.ReleaseNow = HandleDialogHoldLost;
        DialogTransmitKeys.SessionOwnsTransmitter = () => Dialogs.AudioWorkshopDialog.AnAudioCheckIsActive;
        // #835, fix round 2: only Check your audio handles the check's own
        // Escape; anywhere else, Escape while it transmits stops it.
        DialogTransmitKeys.WindowHandlesCheckEscape = w => w is Dialogs.CheckYourAudioDialog;
        DialogTransmitKeys.CheckEscapeElsewhere = Dialogs.CheckYourAudioDialog.StopTransmittingCheckFromElsewhere;
        // Unified takes, round five (7a): a reference recording's end lets go
        // of the app's key through the edges, which latch a hold the operator
        // may still be pressing instead of forgetting it.
        Dialogs.CheckYourAudioDialog.EndAppKeyForReference = HandleReferenceEndUnkey;
    }

    /// <summary>
    /// The dialog that keyed a hold lost focus or closed (#778c repair round
    /// one, F2). Window loss is not a key-up: the operator cannot release a
    /// key into a window that is gone, and a screen reader's synthetic pair
    /// is not what happened, so the absorber's deferral does not apply. Acts
    /// only when the hold in flight is the dialog door's (round two, Codex
    /// F2): a hold Home or the system-wide chord keyed after the dialog's
    /// ended is not the dialog's to release, however late its window event
    /// arrives. Then unkeys at once and latches the hold as one the app ended
    /// (#900), keeping what the hold filter knows about the key, so a screen
    /// reader's next synthetic down in the next window keys nothing until the
    /// filter confirms a real release. A hold the app already ended under the
    /// dialog's key (round five, 7a) keeps its latch the same way; until #900
    /// its window going cleared it (round five repair, 7h-3).
    /// </summary>
    internal void HandleDialogHoldLost()
    {
        if (_pttController == null) { ResetPttInput(); return; }
        bool holding = _pttController.State == PttSafetyController.PttState.PttHold;
        if (holding && _pttHoldDoor != PttDoor.Dialog)
        {
            Tracing.TraceLine("PTT: a dialog's window-loss release was declined; the hold in flight was keyed by "
                + _pttHoldDoor + ", not the dialog (#778c F2)", TraceLevel.Info);
            return;
        }
        // Round five repair (7h-3): after the app ended a hold (a reference's
        // end, Escape, a kill), the controller is idle and the latch waits for
        // a real release. A latch another door left is not this window's to
        // touch. One this dialog's key left now STAYS when the window goes
        // (#900, below), rather than going with it as 7h-3 had it.
        if (!holding && _pttHoldEndedByApp && _pttLatchDoor != PttDoor.Dialog)
        {
            Tracing.TraceLine("PTT: a dialog's window loss left the app-ended hold alone; it was keyed by "
                + _pttLatchDoor + ", not the dialog (7h-3)", TraceLevel.Info);
            return;
        }
        // #900: the window going is not the key coming up. Under JAWS a held
        // key is a stream of down/up pairs, and the next down lands in the
        // next window, where it used to key the radio again as a fresh press.
        // So the hold the window loss ended is latched as an app-ended hold
        // (round five, 7a), and everything the hold filter knows about the key
        // stays: a deferred release goes on running, a pending one still
        // claims the next down as the hold continuing. The latch ends at the
        // release the filter confirms, or at a press it reads as fresh, so a
        // real new press after a real release keys as normal; under NVDA the
        // operator's real up ends it at once. Only the repeat guard goes, since
        // the up it waits for may never reach us. A latch a reference's end
        // left under this dialog's key stays the same way, rather than going
        // with the window as it did after 7h-3.
        if (holding)
        {
            _pttController.PttUp();
            LatchAppEndedHold("the dialog that keyed it lost the keyboard before the key came up");
        }
        _pttKeyDown = false;
    }

    /// <summary>
    /// The gate the two doors outside Home share. Home's step 3 is silent
    /// with the radio off because the key falls through to the focused Home
    /// field; a door that CONSUMES the key instead (so no button is pressed)
    /// owes the operator a word, and this is the #307 word.
    /// </summary>
    private void PttEdgeFromOutsideHome(bool down, PttDoor door)
    {
        // #596, before the gate: a key held through a dropped connection says
        // nothing and keys nothing, radio or no radio.
        if (PttHeldThroughDrop(down)) return;
        if (_pttController == null || !_radioPowerOn || (down && NothingToKeyAfterDrop))
        {
            if (down) Radios.ScreenReaderOutput.SpeakNoRadioConnected();
            return;
        }
        bool wasIdle = _pttController.State == PttSafetyController.PttState.Idle;
        // Push to talk in a dialog, the first time on a new split: only the
        // longer notice is said, "Transmitting on slice B, 14.100" (ruled by
        // Noel 2026-11-06, J12), so the key-down line is dropped at this door
        // for this one key. Decided before the key, by the notice's own rule;
        // the key itself is not touched.
        bool noticeTakesTheLine = down && door == PttDoor.Dialog && wasIdle
            && RigControl != null && Radios.TransmitSliceNotice.WouldSpeak(RigControl);
        _pttController.QuietNextKeyingLine = noticeTakesTheLine;
        if (down) PttKeyDownEdge(door); else PttKeyUpEdge();
        _pttController.QuietNextKeyingLine = false;   // a down that keyed nothing does not carry it to the next

        // Push to talk inside a dialog keys the transmit slice while the
        // dialog shows something else (#863). A held key is not delayed for a
        // sentence: under a reader that synthesises the hold as down/up pairs
        // (JAWS), a key that waits for speech would be released and pressed
        // again before the sentence ends and would never key. So the slice and
        // frequency follow the key-down line instead, queued behind it.
        if (down && door == PttDoor.Dialog && wasIdle
            && _pttController.State == PttSafetyController.PttState.PttHold)
        {
            // Ruled 2026-11-03 17:55: go, then say. Once per split, by the
            // operator's setting, queued behind the key-down line, or in its
            // place when the line was dropped for it. A notice that could not
            // be said after all gets the key-down line back, so this key is
            // never silent.
            // And "Transmitting on slice B" is a claim (#1419, repair round 3):
            // it waits with the keying line for the radio's own report of THIS
            // key, and a key the radio refuses or never answers says neither.
            // Only with no radio to ask is it said now, as before.
            FlexBase? keyed = RigControl;
            if (keyed != null && _pttController.SayWhenTheRadioConfirms(() =>
                    ReferenceEquals(RigControl, keyed)
                    && Radios.TransmitSliceNotice.SayAfterKey(keyed, "push to talk in a dialog")))
                return;
            bool said = RigControl != null
                && Radios.TransmitSliceNotice.SayAfterKey(RigControl, "push to talk in a dialog");
            if (noticeTakesTheLine && !said) _pttController.SpeakKeyingLineLate();
        }
    }

    /// <summary>
    /// One push-to-talk edge, asked first of <see cref="_pttHeldThroughDrop"/>
    /// (#596). True when it belongs to a key held through a dropped connection
    /// and the door must do nothing more with it.
    /// </summary>
    private bool PttHeldThroughDrop(bool down)
    {
        var guard = _pttHeldThroughDrop;
        if (guard == null || !guard.Armed) return false;
        long now = Environment.TickCount64;
        if (down)
        {
            bool swallow = guard.SwallowDown(now);
            if (!swallow)
                Tracing.TraceLine("PTT: the key held through the dropped connection was let go; this press keys as usual",
                    TraceLevel.Info);
            return swallow;
        }
        guard.NoteUp(now);
        return true;
    }

    /// <summary>
    /// The radio's connection fell (#596): raised by the rig on FlexLib's
    /// thread BEFORE its TransmitChange(false), so this is queued ahead of
    /// <see cref="TransmitChangeHandler"/> and reads the key input before the
    /// ordinary unkey path forgets it.
    /// </summary>
    private void TransmitDroppedWithConnectionHandler(FlexBase origin, bool radioWasKeyed, bool deliberate)
    {
        if (!Dispatcher.CheckAccess())
        {
            // BeginInvoke, never Invoke: FlexLib's transport thread, mid-teardown.
            Dispatcher.BeginInvoke(() => TransmitDroppedWithConnectionHandler(origin, radioWasKeyed, deliberate));
            return;
        }
        // The fall carries the rig it came from (#596, Codex's follow-up F2):
        // a late fall from a radio already replaced must not release the new
        // radio's controller or speak about the new session.
        if (!ReferenceEquals(origin, RigControl))
        {
            Tracing.TraceLine("PTT: a connection fall from a radio that is no longer this window's arrived late; ignored",
                TraceLevel.Info);
            return;
        }
        ReleaseKeyForDroppedConnection(radioWasKeyed, deliberate);
    }

    /// <summary>The fall's subscription, kept so it is removed from the rig it was added to.</summary>
    private Action<bool, bool>? _dropHandler;
    private FlexBase? _dropHandlerRig;

    private void WireDropHandler(FlexBase rig)
    {
        UnwireDropHandler();
        _dropHandlerRig = rig;
        _dropHandler = (keyed, deliberate) => TransmitDroppedWithConnectionHandler(rig, keyed, deliberate);
        rig.TransmitDroppedWithConnection += _dropHandler;
    }

    private void UnwireDropHandler()
    {
        if (_dropHandlerRig != null && _dropHandler != null)
            _dropHandlerRig.TransmitDroppedWithConnection -= _dropHandler;
        _dropHandlerRig = null;
        _dropHandler = null;
    }

    /// <summary>
    /// Every teardown route unkeys first (#596, #861; Codex's checks of the
    /// 2026-11-02 batch). Menu disconnect, a radio switch, exit and connecting
    /// to another radio all reach <see cref="UnwireRadioEvents"/> through
    /// <c>globals.CloseTheRadio</c>; the power-off notification reaches
    /// <see cref="PowerNowOffInternal"/>. Both call this FIRST, before the
    /// radio's events are unwired and before anything is put back: this
    /// controller to Idle (held, locked or warning, which also drops its
    /// command to transmit and stops its timers), the key edges in flight
    /// forgotten, a key still held remembered so it cannot key the next radio,
    /// and every source this computer feeds the transmitter stopped. The rig's
    /// own disconnect then confirms receive before it puts the microphone
    /// input back (<c>FlexBase.UnkeyBeforePuttingBack</c>).
    /// </summary>
    internal void ReleaseKeyForTeardown(string why)
    {
        Tracing.TraceLine("PTT: teardown (" + why + "): releasing the key before anything else", TraceLevel.Info);
        ReleaseKeyForDroppedConnection(radioWasKeyed: false, deliberate: true);
        try { Radios.TransmitKillSwitch.DisarmSources(RigControl); }
        catch (Exception ex)
        {
            Tracing.TraceLine("PTT: teardown (" + why + "): stopping the local transmit sources threw: " + ex.Message,
                TraceLevel.Error);
        }
    }

    /// <summary>
    /// Our side of the transmission falls with the connection (#596; Noel,
    /// 2026-10-18: "if the radio drops, so should the key" and "You need to
    /// know if you're talking into dead air"). Releases the push-to-talk
    /// controller DIRECTLY, held or locked, rather than through
    /// <see cref="TransmitChangeHandler"/>: the application's teardown
    /// unsubscribes that handler, and nothing may depend on it still being
    /// subscribed when a connection dies. Then remembers a key still held, so
    /// it cannot key the radio when it comes back, forgets the edges in
    /// flight, and says why with the warning tone first.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The SystemWideKeyDecider's held-chord memory is deliberately left
    /// alone: while it holds, the chord's repeats are eaten in the hook and
    /// never reach a door, and its one up clears it. Forcing it released would
    /// turn the next repeat into a fresh down at the door.
    /// </para>
    /// <para>
    /// A deliberate disconnect is not a drop: the controller is released the
    /// ordinary way and nothing extra is said.
    /// </para>
    /// </remarks>
    private void ReleaseKeyForDroppedConnection(bool radioWasKeyed, bool deliberate)
    {
        // A lock key held is a key in flight too (#596, Codex's check, B3): a
        // held Shift+Space whose down/up pairs reach the lock door after a
        // reconnect would otherwise toggle the lock and key the radio. And so
        // is a space bar Windows still reports down, whichever door it was
        // pressed into (the Transmit button's Space, the system-wide lock).
        bool spaceDown = false;
        try { spaceDown = _pttHoldFilter.PhysicalKeyDown?.Invoke() == true; } catch { }
        // The lock key's stream counts as in flight inside the gap after its
        // last up as well (#596 N2, Codex's re-check): a synthesising reader's
        // pairs leave the key "up" between pairs, the first gap as long as the
        // repeat delay, and a drop landing there must still be remembered.
        bool lockStream = _lockKeyDown || LockStreamMayContinue(Environment.TickCount64);
        bool keyInFlight = _pttKeyDown || _pttHoldFilter.ReleasePending || lockStream || spaceDown
            || (_pttController != null && _pttController.State == PttSafetyController.PttState.PttHold);
        if (keyInFlight)
        {
            _pttHeldThroughDrop.Arm(_pttHoldFilter.FirstGapDeferMs);
            Tracing.TraceLine("PTT: a transmit key was held as the connection " + (deliberate ? "closed" : "fell")
                + "; it keys nothing until it is let go", TraceLevel.Info);
        }
        _lockKeyDown = false;
        _lockStreamUpMs = long.MinValue;

        // Every send in hand ends with the connection (repair round 4, Codex's
        // #596 B5), drop or teardown, before anything else: its next tick
        // could otherwise read a carrier on a returned connection as its own
        // and unkey it.
        VoiceMessageSender.EndForConnection(deliberate ? "teardown" : "the connection fell");

        // An unexpected drop ends a check that is counting down or waiting to
        // key (#596, Codex's check, B2): its start would otherwise key the
        // radio again when the link came back, with no new press. A
        // deliberate teardown ends checks its own way (EndCheckBeforeTeardown).
        if (!deliberate) Dialogs.CheckYourAudioDialog.EndCheckForDroppedConnection(RigControl);

        // DRAFT PROSE (#596), awaiting Noel. Says only what is known: the
        // connection dropped while transmitting and JJ Flexible released its
        // own keying. A lost connection cannot show that RF stopped, so the
        // sentence never claims it (Codex's check, B4).
        string sentence = Lexicon.Get("connect.drop.transmit_released");
        bool said = false;
        // Every falling tone still owed ends with the connection, transmitting
        // or not (repair round 4): a VOX send's or a hand-mic takeover's debt
        // leaves the controller idle, and must not outlive its connection.
        _pttController?.EndEdgeTonesWithConnection();
        if (_pttController != null && _pttController.IsTransmitting)
        {
            // Both unkey this client's own carrier only (#596 N1, #861 B2):
            // a teardown's release must not send xmit 0 under a carrier that
            // has passed to another client.
            if (deliberate) _pttController.ReleaseForTeardown();
            else said = _pttController.DropWithConnection(sentence);
        }
        ResetPttInput();

        if (!deliberate && radioWasKeyed && !said)
        {
            // Keyed by something other than our push to talk (a foot switch,
            // VOX, CW, a send): the operator is still talking into dead air.
            EarconPlayer.WarningAlarmTone();
            Radios.ScreenReaderOutput.Speak(sentence, Radios.Speech.SpeechIntent.Urgent, VerbosityLevel.Critical,
                subject: Radios.Speech.SpeechSubject.TransmitDroppedWithConnection);
        }
    }

    /// <summary>
    /// Arm (or re-arm) the deferred-release timer for the PTT hold filter.
    /// When it fires and the filter still has a release pending — no synthetic
    /// re-down arrived — the release really happens.
    /// </summary>
    private void StartPttDeferTimer(int ms)
    {
        if (_pttDeferTimer == null)
        {
            _pttDeferTimer = new DispatcherTimer();
            _pttDeferTimer.Tick += (s, args) =>
            {
                _pttDeferTimer!.Stop();
                if (_pttHoldFilter.DeferralElapsed(Environment.TickCount64))
                {
                    _pttController?.PttUp();
                    // The hold is over, so the dialog that keyed it (if one
                    // did) has nothing left to release: drop its
                    // subscriptions now, or its next window event would
                    // release whatever hold came after (#778c round two,
                    // Codex F2). Nothing to do when no dialog holds.
                    DialogTransmitKeys.HoldReleased();
                    EndAppEndedHold("the key was let go");   // a hold the app ended (7a): the release is real
                    // One line per deferred release, its extensions and what
                    // it cost (#704), after PttUp so nothing delays it. It
                    // records the filter's decision only: PttUp unkeys only a
                    // hold, and the app may already have ended this one (a
                    // reference recording's end) or it may have become a lock.
                    if (_pttHoldFilter.LastDeferredRelease is { } released)
                        Tracing.TraceLine(Radios.PttHoldFilter.DescribeRelease(released), TraceLevel.Info);
                    return;
                }

                // Still pending means Windows says the key is physically down
                // even though the reader sent a release. Keep transmitting and
                // ask again shortly — the corroboration is bounded inside the
                // filter, so a probe that is wrong cannot hold the transmitter
                // open (#216).
                if (_pttHoldFilter.ReleasePending)
                {
                    if (!_pttProbeExtensionTraced)
                    {
                        _pttProbeExtensionTraced = true;
                        Tracing.TraceLine("PTT: a deferred release ran out while Windows still"
                            + " reported the space bar physically down, so the hold was extended"
                            + " rather than unkeyed. This is the operating system's key state"
                            + " disagreeing with the screen reader's event stream, which is"
                            + " exactly what was predicted — and it is the first evidence that"
                            + " the physical key state survives a synthesising reader. Each"
                            + " deferred release's extensions are traced when it unkeys.",
                            TraceLevel.Error);
                    }
                    StartPttDeferTimer(_pttHoldFilter.NextRecheckMs);
                }
            };
        }
        _pttDeferTimer.Stop();
        _pttDeferTimer.Interval = TimeSpan.FromMilliseconds(ms);
        _pttDeferTimer.Start();
    }

    #endregion

    #region Radio Wiring — Phase 11.6

    /// <summary>
    /// The active radio control instance. Set by VB-side openTheRadio().
    /// </summary>
    public FlexBase? RigControl { get; set; }

    /// <summary>
    /// Current radio's open parameters. Set by VB-side, used for SWR text and frequency formatting.
    /// </summary>
    public FlexBase.OpenParms? OpenParms { get; set; }

    /// <summary>
    /// Callback to close the radio from VB-side (CloseTheRadio).
    /// Set by globals module since it involves VB module state.
    /// </summary>
    public Action? CloseRadioCallback { get; set; }

    /// <summary>
    /// Save a SmartLink account email as the default for Remote connections.
    /// Wired by globals.vb since it needs BaseConfigDir + operator name.
    /// </summary>
    public Action<string>? SaveDefaultSmartLinkAccount { get; set; }

    /// <summary>
    /// Get the current default SmartLink account email.
    /// Wired by globals.vb since it needs BaseConfigDir + operator name.
    /// </summary>
    public Func<string>? GetDefaultSmartLinkEmail { get; set; }

    /// <summary>
    /// Use a SmartLink account for THIS CONNECTION without changing the saved
    /// default (the "Use Now" button). Wired by globals.vb, which keeps the
    /// override and honors it in ShowAccountSelector and
    /// ResolveSmartLinkAccount ahead of the saved default.
    ///
    /// <para>Cleared by globals.CloseTheRadio, so disconnecting returns the
    /// borrowed account (#342). This line used to say the override "clears
    /// itself by existing only in memory — an app restart is back to the
    /// default", which was true and was the whole bug: nothing shorter than an
    /// app restart ended it, so an account borrowed for one radio judged every
    /// radio that followed.</para>
    /// </summary>
    public Action<string>? SetSessionSmartLinkAccount { get; set; }

    /// <summary>
    /// Update the shell form title bar with radio status.
    /// Wired by globals.vb to AppShellForm.Text.
    /// </summary>
    public Action<string>? UpdateTitleBar { get; set; }

    /// <summary>
    /// The no-radio title, from the source a fresh launch uses. Null from it
    /// means leave the title alone: the application is exiting. Wired by
    /// globals.vb, which holds the station name.
    /// </summary>
    public Func<string?>? NoRadioTitleSource { get; set; }

    /// <summary>
    /// Put the no-radio title up (#848), so a screen reader reading the window
    /// on Alt+Tab or on focus does not name a slice and a frequency for a radio
    /// that has gone.
    /// </summary>
    public void ShowNoRadioTitle()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(ShowNoRadioTitle);
            return;
        }
        string? title = NoRadioTitleSource?.Invoke();
        if (title == null) return;
        UpdateTitleBar?.Invoke(title);
        _sessionTitle.NoRadioTitleShown();
    }

    /// <summary>The serial of the radio last connected in this run, for #895. Empty before the first connect.</summary>
    private string _lastConnectedSerial = "";

    /// <summary>
    /// Whether a connect closes Home's field groups (#895): only when there
    /// WAS an earlier radio this run and this one is a different radio. The
    /// first connect after launch has nothing to close against; a reconnect
    /// to the same radio, after a drop or a deliberate disconnect, keeps the
    /// groups; and a connect whose serial is not known yet changes nothing,
    /// because it cannot be called different.
    /// </summary>
    internal static bool ClosesFieldGroupsOnConnect(string? lastSerial, string? newSerial)
        => !string.IsNullOrWhiteSpace(lastSerial)
           && !string.IsNullOrWhiteSpace(newSerial)
           && !string.Equals(lastSerial, newSerial, StringComparison.OrdinalIgnoreCase);

    private readonly Radios.SessionTitle _sessionTitle = new();
    private Action<bool>? _connectionWatch;
    private FlexBase? _connectionWatched;

    /// <summary>
    /// Watch the one notification that means the connection really changed
    /// (#848). PowerStatus does not: a profile import raises it false on a live
    /// connection. The legacy ConnectedEvent never fires: its raise is compiled
    /// out at its source.
    /// </summary>
    private void WatchConnection(FlexBase rig)
    {
        StopWatchingConnection();
        _connectionWatched = rig;
        _connectionWatch = _ => Dispatcher.BeginInvoke(() => ConnectionChanged(rig));
        rig.ConnectionStateChanged += _connectionWatch;
    }

    private void StopWatchingConnection()
    {
        if (_connectionWatched != null && _connectionWatch != null)
            _connectionWatched.ConnectionStateChanged -= _connectionWatch;
        _connectionWatched = null;
        _connectionWatch = null;
    }

    /// <summary>
    /// Read the state again here rather than trust the event, which may have
    /// waited behind other work: a radio back already owes nothing, and a rig
    /// that has since been replaced is not the session on the title.
    /// </summary>
    private void ConnectionChanged(FlexBase rig)
    {
        if (!ReferenceEquals(rig, RigControl)) return;
        if (!rig.IsConnected) TuneAnswers.Ended("the connection fell");   // #1127, repair round 2
        if (!rig.IsConnected) EndTuneAnswer("the connection fell");
        if (!rig.IsConnected) StopStrandedTuneNotice("the connection fell");   // #1452 repair round 3: teardown, not the answer
        if (!rig.IsConnected) ConnectionFell();
        if (rig.IsConnected) FallenRadioBack(rig); else RadioFellFromHome(rig);   // #1596
        if (_sessionTitle.OwesNoRadioTitle(rig.IsConnected)) ShowNoRadioTitle();
    }

    /// <summary>
    /// Set by the VB side: the live radio's connection fell, deliberately or
    /// not (#1364, repair round 2). A scan, running or paused, ends here.
    /// </summary>
    public Action? ConnectionFellCallback { get; set; }

    private void ConnectionFell()
    {
        try { ConnectionFellCallback?.Invoke(); }
        catch (Exception ex)
        {
            Tracing.TraceLine("ConnectionChanged: the connection-fell callback failed: " + ex.Message, TraceLevel.Error);
        }
    }

    /// <summary>
    /// Callback for VB-side exit sequence. Returns true to proceed, false to cancel.
    /// Set by ApplicationEvents.vb, called from MainWindow_Closing.
    /// </summary>
    public Func<bool>? AppExitCallback { get; set; }

    /// <summary>
    /// Callback to select/connect to a radio. Used by menu "Connect to Radio" item.
    /// Set by ApplicationEvents.vb, routes to globals.SelectRadio().
    /// </summary>
    public Action? SelectRadioCallback { get; set; }

    /// <summary>
    /// Callback for VB-side power-on tasks (knob setup, tracing).
    /// </summary>
    public Action? PowerOnCallback { get; set; }

    /// <summary>
    /// Callback to show past Connection Test results.
    /// </summary>
    public Action? ShowTestResultsCallback { get; set; }

    /// <summary>
    /// Callback to open the CW message manager (#329).
    /// </summary>
    /// <remarks>
    /// A callout rather than a direct call because the messages belong to the
    /// operator record, which lives on the VB side; JJFlexWpf cannot reference
    /// back. The dialogs it opens are ours and take delegates, which is what
    /// keeps them free of any radio or operator type.
    /// </remarks>
    public Action? ManageCWMessagesCallback { get; set; }

    /// <summary>
    /// Callback to show a WinForms error dialog parented to ShellForm.
    /// Parameters: message, title. Falls back to unparented WPF MessageBox if not set.
    /// </summary>
    public Action<string, string>? ShowErrorCallback { get; set; }

    // QB Track H (2026-08-07): GetKeyActionsCallback / GetAvailableActionsCallback /
    // SaveKeyActionsCallback are gone with the legacy ShowKeysDialog/SetupKeysDialog
    // pair. SaveKeyActionsCallback was never wired — the legacy Update button
    // saved into a null callback, which is why Noel's live test couldn't
    // change a key. The Keys surface talks to KeyCommandsRef directly.

    /// <summary>
    /// Callback to build the list of command finder items for CommandFinderDialog.
    /// Set by ApplicationEvents.vb.
    /// </summary>
    public Func<List<Dialogs.CommandFinderItem>>? GetCommandFinderItemsCallback { get; set; }

    /// <summary>
    /// Callback to execute a command by its tag (CommandValues enum value).
    /// Set by ApplicationEvents.vb.
    /// </summary>
    public Action<object>? ExecuteCommandCallback { get; set; }

    /// <summary>Callback to speak the current radio status summary. Set by ApplicationEvents.vb.</summary>
    public Action? SpeakStatusCallback { get; set; }

    /// <summary>Callback to show the status dialog. Set by ApplicationEvents.vb.</summary>
    public Action? ShowStatusDialogCallback { get; set; }

    /// <summary>Callback to open the PortAudio device picker. Set by globals.vb.</summary>
    public Action? AudioSetupCallback { get; set; }

    /// <summary>
    /// Full path to audioDevices.xml. Set by ApplicationEvents.vb at startup,
    /// so Settings' Audio tab can open the device picker whether or not a radio
    /// is connected. globals owns the path; this is a handoff, not a second
    /// place that knows how to build it.
    /// </summary>
    public string? AudioDevicesFilePath { get; set; }

    /// <summary>
    /// Callback to open the operator management dialog (the VB Lister form over
    /// the PersonalData operators list — the same surface the app shows at
    /// first run when no operator exists). Set by ApplicationEvents.vb.
    /// QB Track A stub audit, 2026-08-07.
    /// </summary>
    public Action? ShowOperatorsCallback { get; set; }

    /// <summary>
    /// Antenna tune button base text, matching Form1 pattern.
    /// </summary>
    private const string AntennaTuneButtonBaseText = "Ant Tune";

    private string AntennaTuneButtonText
    {
        get
        {
            var text = AntennaTuneButtonBaseText;
            if (RigControl != null && RigControl.FlexTunerUsingMemoryNow)
                text += " mem";
            return text;
        }
    }

    /// <summary>
    /// Wire MainWindow event handlers to RigControl.
    /// Called by VB-side openTheRadio() BEFORE RigControl.Start().
    /// </summary>
    public void WireRadioEvents()
    {
        HideDisconnectedRecorderStop();
        _radioWasOnHome = false;
        _fallenRig = null;
        if (RigControl == null) return;

        // Sprint 42 Track D (#395): a connect is genuinely starting — this is
        // the one call every path makes before Start(), including auto-connect
        // and the retry ladder's fresh legs, which never pass through the menu
        // or the rescue button. Idempotent when a door already opened it.
        BeginConnectFlowQuiet("radio events wired");
        // #510 — a radio is chosen and starting: the briefing starts
        // collecting this radio's facts for the composed statement.
        Radios.ConnectBriefing.Current.RadioChosen();

        SubscribeToRadio();
    }

    /// <summary>
    /// What the window listens to from the moment a radio is chosen.
    /// <see cref="UnwireRadioEvents"/> lets it go again.
    /// </summary>
    private void SubscribeToRadio()
    {
        if (RigControl == null) return;
        WatchConnection(RigControl);
        RigControl.PowerStatus += PowerStatusHandler;
        RigControl.NoSliceError += NoSliceErrorHandler;
        RigControl.FeatureLicenseChanged += FeatureLicenseChangedHandler;
    }

    /// <summary>
    /// What the window listens to while the radio is on, the reports that end
    /// a transmission among them.
    /// </summary>
    private void SubscribeToPoweredRadio()
    {
        if (RigControl == null) return;
        WireDropHandler(RigControl);
        RigControl.TransmitChange += TransmitChangeHandler;
        RigControl.TransmitChange += TuneReminderTransmitEdge;
        // The radio's own refusal warning, when spoken, gets the tune
        // refusal's error tone (#1419). A property, so no unwiring is owed.
        RigControl.RadioRefusalSaid = _ => EarconPlayer.ATUFailTone();
        RigControl.TuneCarrierFell += TuneCarrierFellHandler;
        RigControl.TuneKeyStrandedBegan += TuneKeyStrandedHandler;   // #1452
        RigControl.TuneKeyStrandedEnded += TuneKeyStrandedEndedHandler;   // #1452 repair round 2
        RigControl.TuneKeyStrandedUnkeying += TuneKeyStrandedUnkeyingHandler;   // #1452 J1, repair round 6
        RigControl.TuneKeyStrandedUnkeyed += TuneKeyStrandedUnkeyedHandler;   // #1452 J1, repair round 6
        RigControl.FlexAntTunerStartStop += FlexAntTuneStartStopHandler;
        RigControl.ConnectedEvent += ConnectedEventHandler;
    }

    /// <summary>
    /// Post-Start radio setup. Called by VB-side after RigControl.Start() succeeds.
    /// Replaces Form1's post-start wiring (setupBoxes, menus, poll timer).
    /// </summary>
    public void OnRadioStarted()
    {
        Tracing.TraceLine("MainWindow.OnRadioStarted", TraceLevel.Info);

        // A radio is genuinely here now, which retires the rescue page. Done at
        // Started rather than at power-on because everything below assumes the
        // full Home layout exists, and the two are only milliseconds apart.
        //
        // Unless it has gone again since: the start's answer is from before the
        // Connecting window closed, and the radio may have powered on and
        // dropped in between (#1596). Then Home has no radio, and the wait that
        // drop started goes on, or starts here if its notice is still queued.
        if (RigControl is { IsConnected: false } gone)
        {
            Tracing.TraceLine("MainWindow.OnRadioStarted: the radio has gone since it started; Home stays without one", TraceLevel.Warning);
            _radioWasOnHome = true;
            RadioFellFromHome(gone);
        }
        else ExitRescueMode();

        SetupBoxes();
        if (RigControl != null) Dialogs.AudioWorkshopDialog.NotifyRigReady(RigControl);
        if (RigControl != null) Dialogs.CheckYourAudioDialog.NotifyRigReady(RigControl);

        // Wire memory dialog delegate
        if (RigControl != null)
        {
            RigControl.ShowMemoriesDialog = ShowMemoriesDialog;
            // QB Track L: RadioInfoDialog (General + Feature Availability tabs)
            // — never assigned since Sprint 11, leaving the menu door dead.
            RigControl.ShowRadioInfoDialog = ShowRadioInfoDialog;
            // Sprint 33 Track J (#109): TXControlsDialog — same bug again,
            // declared and invoked since Sprint 11, never assigned.
            RigControl.ShowTXControlsDialog = ShowTXControlsDialog;
            // Sprint 48 Track D (#700's neighbour, #110): ATUMemoriesDialog —
            // the fourth of the same shape, declared in Sprint 10.
            RigControl.ShowATUMemoriesDialog = ShowATUMemoriesDialog;
        }

        // Sprint 48 Track D (#483, #591): the logging layout's radio pane had
        // ten hooks and nothing ever assigned one.
        WireLoggingRadioPane();

        // Start polling
        PollTimerEnabled = true;

        HomeWaitsForPowerOn();

        RunStartupAdvisories();
    }

    /// <summary>
    /// Disable the controls and say what is waited for: PowerNowOn enables them.
    /// A radio that has gone is not waited for, and one back by itself powers
    /// nothing on again, so its controls are left as they are (#1596).
    /// </summary>
    private void HomeWaitsForPowerOn()
    {
        if (HomeRadioFell) return;
        EnableDisableWindowControls(false);
        StatusText.Text = Radios.Lexicon.Get("connect.home.status_waiting_power_on");
    }

    /// <summary>
    /// The connect-time advisories, in virgin-radio order: SmartLink first
    /// (set it up / register), then firmware. Run one after the other so a
    /// brand-new radio never stacks two message boxes on top of each other.
    /// Each advisory swallows its own failures; none may disturb the connection.
    /// </summary>
    private async void RunStartupAdvisories()
    {
        // #1306: never stacked over the no-callsign reminder's own turn.
        await WaitForCallsignReminderTurnAsync();
        _advisorySequenceActive = true;
        try
        {
            await SuggestRegistrationIfUnregisteredAsync();
            await SuggestFirmwareUpdateIfAvailableAsync();
            // Last, so the connect statement stays parked behind it too.
            await ShowCallsignReminderInChainAsync();
        }
        finally
        {
            _advisorySequenceActive = false;

            // Bring-up that arrived while the chain was active gets its turn
            // now that the user is done reading. One policy for every
            // bring-up path, not per-path patches: ReplayParkedBringUp, shared
            // with the no-callsign reminder (MainWindow.CallsignReminder.cs).
            ReplayParkedBringUp();
        }
    }

    /// <summary>
    /// True while the startup-advisory chain is running. Every main-window
    /// bring-up speech path checks it — the welcome focus grab and the
    /// connect settle both wait instead of talking over an open advisory
    /// (ordering policy, 2026-08-07; the connect rundown got this treatment
    /// first and the welcome line was a separate un-parked path). All on the
    /// dispatcher thread, no locking.
    /// </summary>
    private bool _advisorySequenceActive;

    /// <summary>
    /// A connect settle that arrived while an advisory was up (#510). The
    /// composed statement, the Home arrival and every collected fact ride
    /// behind it, so parking this one call parks the whole bring-up.
    /// </summary>
    private (string lead, string? censusFull)? _pendingSettle;

    /// <summary>
    /// SpeakWelcome's FreqOut focus grab was deferred because an advisory was
    /// open — replay it when the chain ends, BEFORE the parked speech, so the
    /// caret lands where a cold start would put it.
    /// </summary>
    private bool _welcomeFocusPending;

    /// <summary>
    /// Serials already offered the registration suggestion this app run, so a
    /// user who declines is not re-asked on every reconnect.
    /// </summary>
    private static readonly HashSet<string> _registrationSuggestedSerials = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// SmartLink-setup suggestion already made this app run. Not per-serial:
    /// having no SmartLink account is a property of this computer, not of
    /// whichever radio happens to be connected.
    /// </summary>
    private static bool _smartLinkSetupSuggested;

    /// <summary>
    /// After a local connect, quietly find out where this radio stands with
    /// SmartLink and speak up only when the user has something to gain:
    /// NoAccount means SmartLink has never been set up on this computer (the
    /// virgin-radio case — suggest starting it), NotInAccountList means a
    /// server answered and this radio was not among the ones it will route to.
    /// Unknown means stay silent — an unreachable server is not evidence the
    /// radio needs anything. The answer comes from the SmartLink server and
    /// can take seconds; a connect never waits on it.
    ///
    /// <para><b>NotInAccountList is not "not registered", and nothing on this
    /// path may say it is</b> (#352). A radio leaves an account's list when it
    /// is powered off, when its own path to the internet is down, when
    /// SmartLink is switched off at the radio, and when it was never
    /// registered. On 2026-09-23 this advisory read one empty list as the
    /// fourth of those, 660 ms after the Remote path had read the same push as
    /// the first — and the radio it accused had been listed as Available two
    /// days before.</para>
    /// </summary>
    private async Task SuggestRegistrationIfUnregisteredAsync()
    {
        var rig = RigControl;
        if (rig == null) return;

        // Sprint 30 Track A — an operator who has already said "I only use
        // this radio here" is asked nothing further about SmartLink for it,
        // on any connect, on any run. Not registering is a real answer, and
        // an app that keeps raising it is treating a decision as an
        // unfinished task. Checked before the server query so a local-only
        // radio does not even generate the round trip.
        if (SmartLinkIntentFor(rig) == Radios.SmartLinkIntents.LocalOnly)
        {
            Tracing.TraceLine(
                "SuggestRegistration: radio is marked local-only — nothing to suggest",
                TraceLevel.Info);
            return;
        }

        try
        {
            var finding = await rig.QuerySmartLinkRegistrationAsync();
            var result = finding.Verdict;

            if (result == FlexBase.SmartLinkRegistrationQuery.NoAccount)
            {
                if (_smartLinkSetupSuggested) return;
                _smartLinkSetupSuggested = true;
                if (!rig.IsConnected) return;

                Tracing.TraceLine("SuggestRegistration: no SmartLink account on this computer", TraceLevel.Info);

                await Dispatcher.BeginInvoke(() =>
                {
                    string msg = Radios.Lexicon.Get("connect.smartlink.setup_body");
                    Dialogs.AdvisoryDialog.Show(
                        Radios.Lexicon.Get("connect.smartlink.setup_title"), msg,
                        suppressKey: Radios.AdvisoryKeys.SmartLinkSetup,
                        new Dialogs.AdvisoryDialog.AdvisoryAction(
                            Radios.Lexicon.Get("connect.smartlink.action_open_radio_setup"), () => OpenSettingsCallback?.Invoke("Radio Setup")));
                });
                return;
            }

            if (result != FlexBase.SmartLinkRegistrationQuery.NotInAccountList) return;

            string serial = rig.SelectedRadioSerial ?? string.Empty;
            if (serial.Length == 0) return;

            string account = rig.CurrentSmartLinkAccountEmail;

            // Sprint 38 Track D (#342) — DO NOT ANSWER A QUESTION NOBODY ASKED.
            //
            // The server was asked about whichever account happened to be in
            // play. On a LOCAL connect that account can be one the operator
            // borrowed for a DIFFERENT radio: connect to Don's 6300 over
            // SmartLink, disconnect, connect to your own 8600 across the room,
            // and the honest answer "the 8600 is not registered to Don" comes
            // back and gets rendered as advice about your own radio.
            //
            // globals.CloseTheRadio now returns the borrowed account at
            // disconnect, which fixes the reported sequence at its source. This
            // is the second guard and it is the cheap one: whatever route left
            // a non-default account in play — a "Use Now" that is still
            // standing, a picker switch, a future writer nobody has thought of
            // yet — a local connect judged against an account the operator did
            // not choose as theirs is not evidence about this radio, so it says
            // nothing at all.
            //
            // Deliberately narrow. It only fires when a default account exists
            // AND the account asked is a different one; a single-account
            // install, or one that has never nominated a default, resolves
            // exactly as before. And it runs BEFORE the once-per-run serial
            // guard below, so a suppressed question does not spend the one
            // chance the real question gets later.
            //
            // Remote connects are exempt by construction: over SmartLink the
            // query returns Registered, because arriving that way IS proof.
            bool localConnect = !rig.RemoteRig;
            string defaultAccount = GetDefaultSmartLinkEmail?.Invoke() ?? string.Empty;
            if (localConnect
                && account.Length > 0
                && defaultAccount.Length > 0
                && !account.Equals(defaultAccount, StringComparison.OrdinalIgnoreCase))
            {
                Tracing.TraceLine(
                    $"SuggestRegistration: local connect to {serial} was judged against '{account}', "
                    + $"which is not this operator's account '{defaultAccount}' — saying nothing, "
                    + "the answer is about the wrong account",
                    TraceLevel.Info);
                return;
            }

            if (!_registrationSuggestedSerials.Add(serial)) return;
            if (!rig.IsConnected) return;

            Tracing.TraceLine(
                $"SuggestRegistration: {serial} is not in {account}'s SmartLink list"
                + $" (live={finding.FromALiveServerAnswer}, account lists examined={finding.AccountsConsulted})",
                TraceLevel.Info);

            // Registered-elsewhere awareness (live incident 2026-08-05: Noel was
            // signed in as Don, and the advisory insisted a radio he KNEW was
            // registered wasn't — true for that account, misleading as stated).
            //
            // The query now consults every account whose session this process is
            // holding, so when it examined more than one list the old note —
            // "only the signed-in account was asked" — is itself false and must
            // not be printed. The note survives for the case it was written for:
            // a saved account that has no live session to consult.
            int otherAccounts = 0;
            try
            {
                otherAccounts = Radios.FlexBase.SharedAccountManager.Accounts
                    .Count(a => !a.Email.Equals(account, StringComparison.OrdinalIgnoreCase));
            }
            catch { /* count stays 0; the simple advisory is still correct */ }

            bool otherAccountsUnasked = otherAccounts > 0 && finding.AccountsConsulted <= 1;

            // Sprint 30 Track A — a LOCAL connect with no answer on record gets
            // an OFFER, not a complaint. The old wording opened by telling an
            // operator sitting three feet from their radio that it was "not
            // registered", which frames a valid arrangement as a fault.
            //
            // Sprint 45 Track L (#352) — the offer stays, and its PREMISE is
            // what changed. It used to state a conclusion we cannot reach ("it
            // is not registered") and then collect a permanent answer on it. It
            // now states only what was observed — this account is not being
            // offered this radio right now — and the durable thing it collects
            // is the operator's answer about their OWN use, which they are the
            // authority on and we are not.
            //
            // The gate below is the rule in one line. An absence has to have
            // come from a server during this call before anything durable may
            // be built on it; a cached absence is not an observation at all.
            // Judge already refuses to return NotInAccountList without that.
            // This gate decides whether the offer is SHOWN; the write itself
            // checks again, in RecordSmartLinkIntent, against the same finding
            // — so the lock stands where the disk write happens, and a caller
            // added later cannot skip it (#619).
            //
            // A REMOTE connect keeps the plain advisory: the operator is
            // already using SmartLink, so "I only use this radio here" is not
            // on the table. (localConnect is resolved above, where the
            // borrowed-account guard needs it.)
            bool undecided = SmartLinkIntentFor(rig) == Radios.SmartLinkIntents.Undecided;
            bool mayCollect = Radios.SmartLinkRegistrationEvidence.CanCarryADurableAnswer(finding);

            await Dispatcher.BeginInvoke(() =>
            {
                if (localConnect && undecided && mayCollect)
                {
                    ShowLocalOnlyOffer(serial, account, otherAccounts, otherAccountsUnasked, finding);
                    return;
                }

                string msg = Radios.Lexicon.Get("connect.smartlink.not_in_list_body",
                    ("account", account),
                    ("otherAccountsNote", otherAccountsUnasked
                        ? Radios.Lexicon.Get("connect.smartlink.other_accounts_note")
                        : ""));

                var actions = new List<Dialogs.AdvisoryDialog.AdvisoryAction>
                {
                    new(Radios.Lexicon.Get("connect.smartlink.action_open_radio_setup"), () => OpenSettingsCallback?.Invoke("Radio Setup")),
                };
                if (otherAccounts > 0)
                    actions.Add(new(Radios.Lexicon.Get("connect.smartlink.action_manage_accounts"), ShowSmartLinkAccountManager));

                // The title names the kind of problem, not the claim the
                // body then qualifies (#691 item 1, Noel 2026-10-02), after his
                // example of the shape; Codex's words round of 2026-11-11 kept it.
                Dialogs.AdvisoryDialog.Show(
                    Radios.Lexicon.Get("connect.smartlink.not_in_list_title"), msg,
                    suppressKey: Radios.AdvisoryKeys.RegisterRadio(serial),
                    actions.ToArray());
            });
        }
        catch (Exception ex)
        {
            // A failed suggestion must never disturb a working connection.
            Tracing.TraceLine($"SuggestRegistration: {ex.Message}", TraceLevel.Error);
        }
    }

    /// <summary>
    /// This radio's recorded SmartLink intent, or Undecided when there is no
    /// serial to key it by. Reads the per-radio config each time rather than
    /// caching: the operator can change it in Settings while connected, and a
    /// cached copy would keep asking about a radio they just settled.
    /// </summary>
    private static Radios.SmartLinkIntents SmartLinkIntentFor(FlexBase rig)
    {
        try
        {
            string serial = rig.SelectedRadioSerial ?? string.Empty;
            if (serial.Length == 0) return Radios.SmartLinkIntents.Undecided;
            return Radios.RadioConfig.LoadForRadio(serial).SmartLinkIntent;
        }
        catch (Exception ex)
        {
            // An unreadable config must not silence an advisory that might
            // genuinely help; Undecided is the state that still offers.
            Tracing.TraceLine(
                $"SmartLinkIntentFor: {ex.Message} — treating as undecided",
                TraceLevel.Warning);
            return Radios.SmartLinkIntents.Undecided;
        }
    }

    /// <summary>
    /// The local-only offer: this account is not being offered this radio over
    /// SmartLink right now, here is what SmartLink would buy, and here is the
    /// button that says you do not want it — once, permanently, per radio.
    /// </summary>
    /// <remarks>
    /// <para><b>Two constraints on the words here, and both are the kind that
    /// get lost.</b></para>
    ///
    /// <para>First: nothing may imply that registration says whose radio this
    /// is. Track B established the counter-example on 2026-08-18 — an operator
    /// connected to somebody else's radio using that person's account, and a
    /// registration test would have called him the owner. Registration answers
    /// who has ACCESS. So this asks about the operator's USE ("do you operate
    /// it from away") and never about the radio's ownership, and what it stores
    /// is a local prompt preference on this machine, not a claim about the
    /// radio.</para>
    ///
    /// <para>Second, added 2026-09-23: <b>nothing may state that the radio is
    /// not registered</b>, because we cannot know that. Only the observation
    /// belongs in the body — this account was not offered this radio — and the
    /// body must name the other things that cause it, so an operator who knows
    /// better can see immediately that we are describing a symptom and not
    /// passing a verdict. The premise has to be true before the button beside
    /// it may write to disk; that is the whole of #352.</para>
    /// </remarks>
    private void ShowLocalOnlyOffer(string serial, string account, int otherAccounts, bool otherAccountsUnasked,
        Radios.SmartLinkRegistrationEvidence.Finding premise)
    {
        string msg = Radios.Lexicon.Get("connect.smartlink.reach_from_away_body",
            ("account", account),
            ("otherAccountsNote", otherAccountsUnasked
                ? Radios.Lexicon.Get("connect.smartlink.other_accounts_note_switch")
                : ""));

        var actions = new List<Dialogs.AdvisoryDialog.AdvisoryAction>
        {
            new(Radios.Lexicon.Get("connect.smartlink.action_local_only"), () => RecordSmartLinkIntent(
                serial, Radios.SmartLinkIntents.LocalOnly, premise)),
            new(Radios.Lexicon.Get("connect.smartlink.action_open_radio_setup"), () =>
            {
                // Opening setup IS the answer to the question, so record it.
                // Without this the offer would return on the next run for an
                // operator who has plainly said they want SmartLink — and the
                // registration reminder, which is help once the intent is
                // known, would never take over from the offer.
                RecordSmartLinkIntent(serial, Radios.SmartLinkIntents.WantsSmartLink, premise, quiet: true);
                OpenSettingsCallback?.Invoke("Radio Setup");
            }),
        };
        if (otherAccounts > 0)
            actions.Add(new(Radios.Lexicon.Get("connect.smartlink.action_manage_accounts"), ShowSmartLinkAccountManager));

        // No suppressKey: the "don't show this again" checkbox would be a
        // third, vaguer way to answer the same question the buttons answer
        // precisely, and its answer would be stored somewhere else entirely.
        // Close is the "not now" path and costs one more sighting.
        Dialogs.AdvisoryDialog.Show(Radios.Lexicon.Get("connect.smartlink.reach_from_away_title"), msg, null, actions.ToArray());
    }

    /// <summary>
    /// Write the operator's SmartLink intent for one radio and, unless quiet,
    /// hand them a receipt.
    ///
    /// <para>The receipt is its own window on purpose. The choice is made
    /// inside a dialog that is closing, and a screen reader flushes its queue
    /// as that window goes away — so an utterance spoken here would be
    /// destroyed before it was heard. A window that ARRIVES carries its own
    /// title, which is why the outcome is IN the title.</para>
    ///
    /// <para>It also has to be able to say the write failed. RadioConfig's own
    /// contract is that a false return means the value did not reach disk but
    /// the operator's choice still stands for the session — telling them
    /// otherwise, or telling them nothing, is how a setting silently
    /// evaporates overnight.</para>
    ///
    /// <para><b>It checks the premise itself</b> (#619). A durable answer
    /// is only as good as the observation the prompt stated when it asked
    /// for it, so <paramref name="premise"/> — the finding the prompt was
    /// built on — is required, and the write is refused unless
    /// <see cref="Radios.SmartLinkRegistrationEvidence.CanCarryADurableAnswer"/>
    /// allows it. The offer is also gated before it is shown; this is the
    /// same rule enforced where the disk write happens, so that any future
    /// caller meets it too.</para>
    /// </summary>
    private void RecordSmartLinkIntent(string serial, Radios.SmartLinkIntents intent,
        Radios.SmartLinkRegistrationEvidence.Finding premise, bool quiet = false)
    {
        if (!Radios.SmartLinkRegistrationEvidence.CanCarryADurableAnswer(premise))
        {
            // Unreachable while the only callers are the gated offer's
            // buttons. If it is ever reached, a prompt was shown on a premise
            // that could not carry an answer, and recording one would be
            // worse than recording nothing: the trace is the evidence, and
            // the operator is asked again on a later run.
            Tracing.TraceLine(
                $"RecordSmartLinkIntent({serial}): REFUSED {intent} — the prompt's premise "
                + $"({premise.Verdict}, live={premise.FromALiveServerAnswer}) cannot carry a durable answer",
                TraceLevel.Error);
            return;
        }

        bool saved = false;
        try
        {
            saved = Radios.RadioConfig.Update(serial, cfg => { cfg.SmartLinkIntent = intent; });
        }
        catch (Exception ex)
        {
            Tracing.TraceLine($"RecordSmartLinkIntent({serial}): {ex.Message}", TraceLevel.Error);
        }

        Tracing.TraceLine(
            $"RecordSmartLinkIntent: {serial} -> {intent}, saved={saved}", TraceLevel.Info);

        if (quiet) return;

        string where = Radios.Lexicon.Get("connect.smartlink.where_to_change");
        if (intent == Radios.SmartLinkIntents.LocalOnly)
        {
            Dialogs.AdvisoryDialog.Show(
                saved ? Radios.Lexicon.Get("connect.smartlink.local_only_saved_title") : Radios.Lexicon.Get("connect.smartlink.local_only_unsaved_title"),
                Radios.Lexicon.Get(saved
                    ? "connect.smartlink.local_only_saved_body"
                    : "connect.smartlink.local_only_unsaved_body", ("where", where)));
        }
    }

    /// <summary>
    /// Unwire event handlers when closing the radio.
    /// Called by VB-side CloseTheRadio().
    /// </summary>
    public void UnwireRadioEvents()
    {
        // FIRST, while the rig and its transport are still up (#571, Astra B3):
        // CloseTheRadio calls this and THEN disposes the rig, and nothing on
        // that path disposed the PTT controller, so a hold after a cut could
        // outlive the radio with VOX still off. The hold ends here and the VOX
        // restore is written immediately, not queued.
        ReleaseKeyForTeardown("radio events unwired");
        _pttController?.ReleaseRigForTeardown("radio events unwired");
        EndAtuForTeardown();   // #1183

        // Then any check in Check your audio (#835), for the same reason: its
        // restoration (power, dummy load, monitor, the Loopback arrangement)
        // has to reach the radio before CloseTheRadio disposes it.
        Dialogs.CheckYourAudioDialog.EndCheckBeforeTeardown(RigControl);

        // Then the radio's speech processor, if our compressor turned it off
        // (#1278, Track CL repair 1, B2): put back now, written at once, for
        // the same reason. This is the road Disconnect and Exit both take;
        // the transmit chain's own Detach is never reached while the link is up.
        TxAudioConditioning.LeaveRadioBeforeTeardown(RigControl);

        PollTimerEnabled = false;
        _radioPowerOn = false;
        TuneAnswers.Ended("the radio's events were unwired");   // #1127, repair round 2
        EndTuneAnswer("the radio's events were unwired");
        StopStrandedTuneNotice("the radio's events were unwired");   // #1452 repair round 3
        StopWatchingConnection();

        // Sprint 42 Track D (#395): a teardown ends any quiet scope a failed
        // connect left open. On an ordinary disconnect there is no scope and
        // this no-ops; on the retry ladder's mid-flow unwire, the very next
        // WireRadioEvents re-raises the scope and its generation counter
        // makes this end request a no-op too.
        EndConnectFlowQuiet("radio events unwired");
        // #510 — facts collected for a radio that is gone describe nothing;
        // the flight stays open for a retry leg to choose again.
        Radios.ConnectBriefing.Current.RadioGone();

        if (RigControl != null)
        {
            RigControl.PowerStatus -= PowerStatusHandler;
            RigControl.NoSliceError -= NoSliceErrorHandler;
            RigControl.FeatureLicenseChanged -= FeatureLicenseChangedHandler;
            RigControl.TransmitChange -= TransmitChangeHandler;
            RigControl.TransmitChange -= TuneReminderTransmitEdge;
            RigControl.TuneCarrierFell -= TuneCarrierFellHandler;
            RigControl.TuneKeyStrandedBegan -= TuneKeyStrandedHandler;   // #1452
            RigControl.TuneKeyStrandedEnded -= TuneKeyStrandedEndedHandler;   // #1452 repair round 2
            RigControl.TuneKeyStrandedUnkeying -= TuneKeyStrandedUnkeyingHandler;   // #1452 J1, repair round 6
            RigControl.TuneKeyStrandedUnkeyed -= TuneKeyStrandedUnkeyedHandler;   // #1452 J1, repair round 6
            RigControl.FlexAntTunerStartStop -= FlexAntTuneStartStopHandler;
            RigControl.ConnectedEvent -= ConnectedEventHandler;
        }
        UnwireDropHandler();
        _radioEventsLetGo = true;
        _powerOffCauses.Boundary();   // #564: this connection's teardown is complete

        FreqOut.Clear();
        _comboControls.Clear();
        _enableDisableControls.Clear();

        // Forget the licence-gating verdict with the radio it described. The
        // next radio may be a different model on a different subscription, and
        // a stale signature would suppress the rebuild that tells the menus so.
        _featureGateSignature = null;

        StatusText.Text = Radios.Lexicon.Get("connect.home.status_ready_no_radio");

        // Restore the cold-start no-radio visual shell. Without this the
        // connect-time ShowClassicUI / ShowModernUI calls leave
        // FieldsPanel / MetersPanel / PanadapterPanel sitting Visible after
        // disconnect, so users see (and tab through, and focus into) Home
        // controls that have no underlying radio data. Cold-start XAML
        // defaults are all Collapsed; we mirror that here.
        RestoreNoRadioShell();
    }

    /// <summary>
    /// Reset MainWindow's visual state to match cold-start (no radio yet).
    /// Mirrors the XAML default Visibility for each panel:
    /// RadioControlsPanel Visible (so FreqOut remains the focus anchor),
    /// FieldsPanel / MetersPanel / PanadapterPanel Collapsed (so they
    /// drop out of layout AND tab order), focus returned to FreqOut so
    /// the next Tab press lands somewhere meaningful.
    /// Called from UnwireRadioEvents on disconnect, and from
    /// <see cref="RadioFellFromHome"/> when the connection falls on its own.
    /// </summary>
    private void RestoreNoRadioShell()
    {
        ShowDisconnectedRecorderStop();
        // Nobody asked for a drop, so it may come under a dialog or another
        // program: Home takes the focus only if it had it. Read before
        // anything is hidden.
        bool mayTakeFocus = !HomeRadioFell || IsKeyboardFocusWithin;
        try
        {
            // #500, and this is the SECOND collapse route — the one the
            // register did not name. ApplyRescueVisibility collapses six panels
            // and only runs in rescue mode; this collapses three of the same
            // six on every disconnect, rescue mode or not, and is therefore the
            // route that most often takes the fields panel away. It traced
            // nothing at all until 2026-09-02.
            Tracing.TraceLine(
                "RestoreNoRadioShell: collapsing Fields, Meters and Panadapter on disconnect"
                + " | before: " + DescribeHomePanelVisibility(),
                TraceLevel.Info);

            // In Logging mode the log is what the operator is using, so the
            // radio controls stay away and the focus stays where it is (#1337).
            bool logging = ActiveUIMode == UIMode.Logging;
            RadioControlsPanel.Visibility = logging ? Visibility.Collapsed : Visibility.Visible;
            // Nothing to tune or key with until a radio is back (#1337, J6).
            // Each one by itself, not their panel: the frequency display is in
            // it, and leaving Logging mode shows the panel again.
            // ConfigureVariableControls brings them back.
            AntennaTuneButton.Visibility = Visibility.Collapsed;
            TuneToggleButton.Visibility = Visibility.Collapsed;
            TransmitButton.Visibility = Visibility.Collapsed;
            FieldsPanel.Visibility = Visibility.Collapsed;
            // Capture once, before the shell hides it. A failed reconnect or
            // repeated disconnect must not overwrite this with the shell's collapse.
            if (!_disconnectShellUp)
                _metersVisibilityBeforeDisconnect = MetersPanel.Visibility;
            MetersPanel.Visibility = Visibility.Collapsed;
            PanadapterPanel.Visibility = Visibility.Collapsed;
            // #410: the next radio to arrive owes a restore, whether the
            // rescue page has engaged by then or not.
            _disconnectShellUp = true;
            // A connect started from the no-radio page that failed leaves the
            // page up: it is still what Home is, so nothing shows behind it.
            ApplyRescueVisibility();
            // His own Disconnect opens the page as soon as the radio is gone
            // (DisconnectForOperator): no landing on the way, and no wait.
            if (_operatorDisconnecting) return;
            // FreqOut is the cold-start focus anchor (SpeakWelcome focuses it
            // after MainWindow loads). Returning focus here means the user
            // doesn't lose a meaningful focus location during the visibility
            // changes — without this, focus that was inside FieldsPanel when
            // it Collapses gets routed by WPF to whatever the next visible
            // focusable element happens to be, which is screen-reader hostile.
            //
            // Through FocusHome, which lands on the no-radio page when that is
            // what is up.
            if (!logging && mayTakeFocus) FocusHome();

            // Sprint 31 Track R — it adopted it. This shell is the interim
            // state now, not the destination: three minutes from here, with no
            // radio back, Home becomes the rescue page and the two routes to
            // "no radio" stop describing it differently. A reconnect inside the
            // grace period cancels the countdown through ExitRescueMode, so a
            // momentary drop never costs the operator their context.
            BeginRescueCountdown();
        }
        catch (System.Exception ex)
        {
            Tracing.TraceLine($"RestoreNoRadioShell: exception {ex.Message}", TraceLevel.Error);
        }
    }

    /// <summary>
    /// Set up combo controls and enable/disable lists after radio Start().
    /// Replaces Form1.setupBoxes().
    /// </summary>
    private void SetupBoxes()
    {
        Tracing.TraceLine("SetupBoxes", TraceLevel.Info);
        if (RigControl == null)
        {
            Tracing.TraceLine("SetupBoxes: no rig", TraceLevel.Error);
            return;
        }

        FreqOut.Clear();

        _comboControls.Clear();
        _enableDisableControls.Clear();

        // Mode control
        ModeControl.IsEnabled = true;
        ModeControl.ClearCache();
        ModeControl.TheList = null;
        // The radio's own modes (#1017), as every other mode surface reads
        // them, re-read on each poll and when the list opens (see
        // RefreshModeComboList). Filled once here it may catch the fallback list.
        ModeControl.TheList = ModeComboItems(RigControl.RadioModeList);
        ModeControl.UpdateDisplayFunction = () =>
        {
            RefreshModeComboList();
            return RigControl.ReceiveSliceMode;   // the slice a choice here changes (#1568)
        };
        ModeControl.UpdateRigFunction = (v) =>
        {
            if (!RadioIsOnHome)
            {
                Tracing.TraceLine("mode: no power", TraceLevel.Error);
                return;
            }
            AskRadioForMode(() => RigControl.Mode = v?.ToString());
        };
        _comboControls.Add(ModeControl);
        _enableDisableControls.Add(ModeControl);
        GuardModeComboWrites();

        // SentTextBox in enable/disable collection
        _enableDisableControls.Add(SentTextBox);
    }

    /// <summary>
    /// The classic Mode combo's items: the radio's own mode list through
    /// <see cref="Radios.ModeCycle.KnownModes"/>, the one definition the Mode
    /// menu, the cycle and <see cref="SetMode"/> use (#1017). Until then it
    /// offered our fixed <c>RigCaps.ModeTable</c>, which names modes a radio may
    /// not have (the 8600 lists no DSB). FlexLib's documented set stands in
    /// until the radio reports a list. Pure, so a test reaches it windowless.
    /// </summary>
    internal static ArrayList ModeComboItems(IReadOnlyList<string> radioModes) =>
        new ArrayList(Radios.ModeCycle.KnownModes(radioModes).ToArray());

    /// <summary>
    /// The items the combo should now show, or null when what it shows is
    /// already the radio's list, item for item. The order is the radio's: the
    /// order the list arrives in is not established, so it is never assumed.
    /// </summary>
    internal static ArrayList? ModeComboRefresh(IList? shown, IReadOnlyList<string> radioModes)
    {
        var wanted = ModeComboItems(radioModes);
        if (shown != null && shown.Count == wanted.Count)
        {
            bool same = true;
            for (int i = 0; i < wanted.Count && same; i++)
                same = string.Equals(shown[i] as string, (string?)wanted[i], StringComparison.Ordinal);
            if (same) return null;
        }
        return wanted;
    }

    /// <summary>
    /// Whether the combo may write <paramref name="choice"/>: only a mode the
    /// radio lists, the test <see cref="SetMode"/> makes. Pure.
    /// </summary>
    internal static bool ModeComboWriteAllowed(object? choice, IReadOnlyList<string> radioModes) =>
        Radios.ModeCycle.Contains(Radios.ModeCycle.KnownModes(radioModes), choice?.ToString());

    /// <summary>
    /// Re-read the radio's mode list into the combo when it changed: on every
    /// poll (the radio's list can arrive after connect) and when the list is
    /// opened. A changed list drops the combo's selection, so the display is
    /// forced to put the current mode back.
    /// </summary>
    private void RefreshModeComboList()
    {
        if (RigControl == null) return;
        var fresh = ModeComboRefresh(ModeControl.TheList, RigControl.RadioModeList);
        if (fresh == null) return;
        ModeControl.TheList = fresh;
        ModeControl.ClearCache();
        Tracing.TraceLine("ModeControl: the radio's mode list changed; now " + fresh.Count + " modes", TraceLevel.Info);
    }

    private void ModeControl_DropDownOpened(object? sender, EventArgs e)
    {
        RefreshModeComboList();
        ModeControl.UpdateDisplay(forceUpdate: true);
    }

    /// <summary>
    /// The combo refuses a mode the radio has not listed, out loud and in
    /// SetMode's words, and writes nothing (#1017). Wraps the write SetupBoxes
    /// just set rather than editing it, so the write itself stays exactly where
    /// it is. Also listens for the list opening, once.
    /// </summary>
    private void GuardModeComboWrites()
    {
        ModeControl.DropDownOpened -= ModeControl_DropDownOpened;
        ModeControl.DropDownOpened += ModeControl_DropDownOpened;
        var write = ModeControl.UpdateRigFunction;
        if (write == null) return;
        ModeControl.UpdateRigFunction = v =>
        {
            if (RigControl != null && !ModeComboWriteAllowed(v, RigControl.RadioModeList))
            {
                string mode = v?.ToString() ?? "";
                Tracing.TraceLine("ModeControl: refused " + mode + ", which this radio does not list", TraceLevel.Info);
                // DRAFT PROSE, SetMode's sentence.
                Radios.ScreenReaderOutput.Speak(
                    Radios.Lexicon.Get("settings.mode.not_on_radio", ("mode", Radios.ModeWords.Spoken(mode))),
                    Radios.Speech.SpeechIntent.Latest, VerbosityLevel.Terse,
                    subject: Radios.Speech.SpeechSubject.ValueField("Mode"));
                // The combo shows the refused choice; the next poll puts the
                // radio's mode back.
                ModeControl.ClearCache();
                return;
            }
            write(v);
        };
    }

    /// <summary>
    /// FreqOut field handler instance — manages all interactive tuning.
    /// </summary>
    private FreqOutHandlers? _freqOutHandlers;

    /// <summary>Braille display status line engine.</summary>
    private readonly BrailleStatusEngine _brailleEngine = new();

    /// <summary>
    /// Sprint 28 Phase 3.10 — diagnostic toggle (Ctrl+Shift+B) for the braille
    /// status line. When off, BrailleStatusEngine stops pushing status to the
    /// braille display, letting the screen reader's default (show focused
    /// control content = FreqOut) take over. Used to test whether cursor routing
    /// on the braille display reaches our FreqOut TextBox's SelectionChanged
    /// event. Pending verification that routing works, this may evolve into the
    /// permanent three-mode braille display model (idle/navigating/tuning).
    /// </summary>
    public void ToggleBrailleStatus()
    {
        _brailleEngine.Enabled = !_brailleEngine.Enabled;
        _brailleEngine.UpdateTimerState();
        // Sprint 32 Track E, #128.
        EarconPlayer.ToggleTone(_brailleEngine.Enabled);
        Radios.ScreenReaderOutput.Speak(
            _brailleEngine.Enabled ? Radios.Lexicon.Get("connect.home.braille_on") : Radios.Lexicon.Get("connect.home.braille_off"),
            Radios.VerbosityLevel.Terse,
            interrupt: true);
    }

    /// <summary>CW Morse code notification engine for connection/status events.</summary>
    // Static so the field initializer below can reference it: C# forbids an
    // instance field initializer touching another instance field.
    private static readonly EarconCwOutput _cwOutput = new();
    private readonly MorseNotifier _morseNotifier = new(_cwOutput);

    /// <summary>
    /// Let any in-flight CW finish before teardown, up to a bounded wait.
    /// Called from the VB exit sequence, which owns the shutdown order.
    /// </summary>
    public bool WaitForCwIdle(int maxWaitMs) => _cwOutput.WaitForIdle(maxWaitMs);

    /// <summary>
    /// The last CW sidetone pitch a radio reported, or null when none has.
    /// Static so the Settings preview can be honest about the disconnected
    /// case without needing a MainWindow instance: previewing "follow the
    /// radio" with no radio has to sound exactly like the real thing does,
    /// which is the configured tone and no complaint about it.
    /// </summary>
    private static int? _lastRadioCwPitchHz;

    /// <summary>
    /// Play a short CW sample with the settings currently showing in the
    /// Settings dialog, without disturbing the live notifier (#145, #146).
    ///
    /// A throwaway notifier over the SHARED output, so the sample queues behind
    /// anything real that is already keying rather than cutting it off. An
    /// operator auditioning tone shapes mid-connect should not be able to
    /// silence the connect prosigns by doing so.
    ///
    /// "V" is the sample because it is the character every CW operator has
    /// heard ten thousand times as a test — di-di-di-dah — so nothing about the
    /// pattern distracts from the timbre, which is the thing being judged.
    /// </summary>
    public static void PreviewCwTone(string? waveformId, bool followRadioPitch,
        int configuredHz, int speedWpm)
    {
        try
        {
            var preview = new MorseNotifier(_cwOutput)
            {
                SidetoneHz = Math.Clamp(configuredHz, 400, 1200),
                SpeedWpm = Math.Clamp(speedWpm, 10, 60),
                FollowRadioSidetone = followRadioPitch,
                RadioSidetoneHz = _lastRadioCwPitchHz,
                MarkVoice = EarconVoices.ResolveCwWaveform(waveformId).Voice,
            };
            _ = preview.PlayString("V");
        }
        catch (Exception ex)
        {
            Tracing.TraceLine($"PreviewCwTone failed: {ex.Message}", TraceLevel.Warning);
        }
    }

    /// <summary>
    /// Expose FreqOutHandlers for Settings dialog tuning step access.
    /// </summary>
    public FreqOutHandlers? FreqHandlers => _freqOutHandlers;

    /// <summary>
    /// Set up the frequency display fields with interactive handlers: Home's
    /// slice row, one field set for everyone.
    /// </summary>
    /// <remarks>
    /// <para>There were two setups, Classic and Modern, until the tuning modes
    /// went (#1430, ruled 2026-12-16). They had the same seventeen fields in
    /// the same order; they differed only in the Frequency field's handler,
    /// the S Meter field's left delimiter (Modern's space is kept, Modern
    /// having been every new operator's default), and Modern's spoken step
    /// override, which went with the mode.</para>
    /// <para>Field order: Slice → SliceOps → Freq → SMeter → Mode → Squelch →
    /// SquelchLevel → Split → VOX → TXSlice → Record → Recorded → Offset → RIT
    /// → XIT → Mute → Volume. Mute and Volume sit at the end so they don't
    /// interrupt the high-traffic Freq → SMeter path (#753; Noel's bench
    /// ruling of 2026-10-25 19:35 for Volume). HelpItems come from the
    /// KeyInventory table — the single source that also drives the '?'
    /// handler, the Keys surface, and the key manifest (QB Track H).</para>
    /// </remarks>
    private void SetupFreqout()
    {
        if (RigControl == null) return;
        Tracing.TraceLine("SetupFreqout", TraceLevel.Info);

        EnsureFreqOutHandlers();

        var fields = new List<FrequencyDisplay.DisplayField>();
        fields.Add(new FrequencyDisplay.DisplayField("Slice", 1, "", "") { Label = "Slice",
            HelpItems = KeyInventory.HelpItemsFor("Slice") });
        fields.Add(new FrequencyDisplay.DisplayField("SliceOps", 3, "", "") { Label = "Slice operations",
            HelpItems = KeyInventory.HelpItemsFor("SliceOps") });
        // No DefaultCursorOffset: the Frequency field lands on the place last
        // worked on (#1429; FrequencyDisplay.RememberedFrequencyPlace). It was
        // 8, the separator between kilohertz and hertz.
        fields.Add(new FrequencyDisplay.DisplayField("Freq", 12, "", "") { Label = "Frequency",
            MarkWidth = 1,   // #1288: "+" or "-" while a repeater offset is in force
            HelpItems = KeyInventory.HelpItemsFor("Freq") });
        fields.Add(new FrequencyDisplay.DisplayField("SMeter", 4, " ", "") { Label = "S Meter",
            HelpItems = KeyInventory.HelpItemsFor("SMeter") });
        // #753 — Mode, readable by arrowing and changeable in place; after
        // S Meter so the Freq → SMeter path stays uninterrupted.
        fields.Add(new FrequencyDisplay.DisplayField("Mode", 4, " ", "") { Label = "Mode",
            HelpItems = KeyInventory.HelpItemsFor("Mode") });
        // Sprint 28 Phase 3.9 — Squelch + Squelch Level fields. Squelch state
        // always visible (toggle with Space or Q); level field always present
        // and adjustable (pre-loads threshold when squelch is off, takes effect
        // when squelch is on).
        fields.Add(new FrequencyDisplay.DisplayField("Squelch", 1, "", "") { Label = "Squelch",
            HelpItems = KeyInventory.HelpItemsFor("Squelch") });
        fields.Add(new FrequencyDisplay.DisplayField("SquelchLevel", 3, "", "") { Label = "Squelch Level",
            HelpItems = KeyInventory.HelpItemsFor("SquelchLevel") });
        fields.Add(new FrequencyDisplay.DisplayField("Split", 1, "", "") { Label = "Split",
            HelpItems = KeyInventory.HelpItemsFor("Split") });
        fields.Add(new FrequencyDisplay.DisplayField("VOX", 1, "", "") { Label = "VOX",
            HelpItems = KeyInventory.HelpItemsFor("VOX") });
        // QB Track I — Transmit slice field: shows which slice keys the radio
        // ("-" when none does). Sits by VOX/RIT/XIT where an operator looks
        // for transmit state.
        fields.Add(new FrequencyDisplay.DisplayField("TXSlice", 1, "", "") { Label = "Transmit slice",
            HelpItems = KeyInventory.HelpItemsFor("TXSlice") });
        fields.Add(new FrequencyDisplay.DisplayField("Record", 1, "", "") { Label = "Record",
            HelpItems = KeyInventory.HelpItemsFor("Record") });
        fields.Add(new FrequencyDisplay.DisplayField("Recorded", 52, "", "") { Label = "Play recording",
            HelpItems = KeyInventory.HelpItemsFor("Recorded") });
        fields.Add(new FrequencyDisplay.DisplayField("Offset", 1, "", "") { Label = "Offset",
            HelpItems = KeyInventory.HelpItemsFor("Offset") });
        fields.Add(new FrequencyDisplay.DisplayField("RIT", 5, "", "") { Label = "RIT", DefaultCursorOffset = 2,
            HelpItems = KeyInventory.HelpItemsFor("RIT") });
        fields.Add(new FrequencyDisplay.DisplayField("XIT", 5, " ", "") { Label = "XIT", DefaultCursorOffset = 2,
            HelpItems = KeyInventory.HelpItemsFor("XIT") });
        fields.Add(new FrequencyDisplay.DisplayField("Mute", 1, "", "") { Label = "Mute",
            HelpItems = KeyInventory.HelpItemsFor("Mute") });
        fields.Add(new FrequencyDisplay.DisplayField("Volume", 3, "", "") { Label = "Volume",
            HelpItems = KeyInventory.HelpItemsFor("Volume") });

        FreqOut.Populate(fields.ToArray());
        _firstFreqDisplay = true;
    }

    /// <summary>
    /// Create FreqOutHandlers if not already initialized.
    /// </summary>
    private void EnsureFreqOutHandlers()
    {
        if (_freqOutHandlers == null)
        {
            _freqOutHandlers = new FreqOutHandlers(this);
            // Wire VB.NET globals delegates
            FreqOutHandlersWireCallback?.Invoke(_freqOutHandlers);
            // Wire FieldKeyDown event to route keys to the handler for the field under cursor
            FreqOut.FieldKeyDown += FreqOut_FieldKeyDown;
            // Leaving the Frequency field ends a number nobody finished
            // typing (Noel, 2026-10-25 20:49).
            FreqOut.FieldLeft += (from, to) => _freqOutHandlers?.FieldLeft(from.Key, to?.Key);
            // Two Deletes with any key between them are not a double press,
            // whoever took that key (#1429, repair round 1).
            FreqOut.KeyReachedRow += key => _freqOutHandlers?.KeyReachedRow(key);
            // A typed change follows the caret on the Frequency field (#1429).
            FreqOut.FrequencyPlaceRested += place => _freqOutHandlers?.FrequencyPlaceRested(place);
            // A cleared Frequency field's caret follows its typed text; it is
            // not snapped to a digit place (#1429, repair round 1).
            FreqOut.FrequencyTextIsFree = () => _freqOutHandlers?.FrequencyFieldCleared == true;
            // Typing sound and keyboard sounds applied later in PowerOn
            // after CurrentAudioConfig is loaded from disk.
        }
    }

    /// <summary>
    /// Route FieldKeyDown events to the appropriate FreqOutHandler method
    /// based on the field key under the cursor.
    /// </summary>
    private void FreqOut_FieldKeyDown(FrequencyDisplay.DisplayField field, System.Windows.Input.KeyEventArgs e)
    {
        if (_freqOutHandlers == null) return;

        // #583 evidence, diagnostic only: which Home field was handed the key.
        Tracing.TraceLine($"KEYROUTE wpf.FreqOut_FieldKeyDown field={field?.Key} key={(e.Key == Key.System ? e.SystemKey : e.Key)} viaSystem={e.Key == Key.System} mods={Keyboard.Modifiers}", TraceLevel.Info);

        // '?' on any Home field speaks the keys that work right here —
        // field-specific keys first, then the universal Home keys. Generated
        // from the same KeyInventory table as the help dialog, the Keys
        // surface, and the manifest, so speech and docs can't drift.
        // QB Track H (2026-08-07). Accepts the /? key with or without Shift.
        var qKey = e.Key == Key.System ? e.SystemKey : e.Key;
        if (qKey == Key.OemQuestion &&
            (Keyboard.Modifiers == ModifierKeys.None || Keyboard.Modifiers == ModifierKeys.Shift))
        {
            Radios.ScreenReaderOutput.Speak(
                KeyInventory.SpeakTextFor(field.Key, field.Label ?? field.Key),
                VerbosityLevel.Terse, true);
            e.Handled = true;
            return;
        }

        // Focus-bound exit for RIT/XIT scale-adjust mode: any keypress on a
        // non-RIT/XIT field counts as leaving, so we cancel before routing.
        // The mode's own handler treats RIT↔XIT navigation as a leave too,
        // so this catches everything else.
        if (_freqOutHandlers.InRitXitScaleAdjustMode
            && field.Key != "RIT" && field.Key != "XIT")
        {
            _freqOutHandlers.CancelRitXitScaleAdjust();
        }

        // One routing for everyone since the tuning modes went (#1430).
        switch (field.Key)
        {
            case "Freq":
                _freqOutHandlers.AdjustFreq(field, e);
                break;
            case "Split":
                _freqOutHandlers.AdjustSplit(field, e);
                break;
            case "RIT":
                _freqOutHandlers.AdjustRit(field, e);
                break;
            case "XIT":
                _freqOutHandlers.AdjustXit(field, e);
                break;
            case "VOX":
                _freqOutHandlers.AdjustVox(field, e);
                break;
            case "TXSlice":
                _freqOutHandlers.AdjustTxSlice(field, e);
                break;
            case "Record":
                _freqOutHandlers.AdjustRecord(field, e);
                break;
            case "Recorded":
                _freqOutHandlers.AdjustRecorded(field, e);
                break;
            case "SMeter":
                _freqOutHandlers.AdjustSMeter(field, e);
                break;
            case "Offset":
                _freqOutHandlers.AdjustOffset(field, e);
                break;
            case "Slice":
                _freqOutHandlers.AdjustSlice(field, e);
                break;
            case "SliceOps":
                _freqOutHandlers.AdjustSliceOps(field, e);
                break;
            case "Mode":
                _freqOutHandlers.AdjustMode(field, e);
                break;
            case "Mute":
                _freqOutHandlers.AdjustMute(field, e);
                break;
            case "Volume":
                _freqOutHandlers.AdjustVolume(field, e);
                break;
            case "Squelch":
                _freqOutHandlers.AdjustSquelch(field, e);
                break;
            case "SquelchLevel":
                _freqOutHandlers.AdjustSquelchLevel(field, e);
                break;
        }
    }

    private bool _firstFreqDisplay = true;

    /// <summary>
    /// Update the frequency display from current rig state.
    /// Simplified version of Form1.showFrequency() that reads directly from the rig.
    /// </summary>
    private void ShowFrequency()
    {
        if (RigControl == null || OpenParms?.FormatFreq == null) return;

        try
        {
            // Frequency — skip writing during tuning speech suppression window to avoid
            // double-speaking (ShowFrequency and SpeakTuningDebounced both announce freq)
            ulong freq = RigControl.Transmit
                ? RigControl.TXFrequency
                : RigControl.VirtualRXFrequency;
            // A typed change still waiting owns the field's text (#1429, design
            // 4.3): the radio's frequency is not written over the working copy.
            // The entry first checks the slice has not moved out from under it.
            _freqOutHandlers?.WatchFrequencyEntry();
            bool suppressFreqWrite = _freqOutHandlers != null &&
                (DateTime.UtcNow < _freqOutHandlers.TuningSpeechUntil || _freqOutHandlers.FrequencyEntryPending);
            if (freq > 0 && !suppressFreqWrite)
            {
                FreqOut.Write("Freq", OpenParms.FormatFreq(freq));
            }
            // #1288 (decision 7): the frequency stays the slice's, the
            // repeater's; a plain "+" or "-" after it says an offset is in
            // force. Never spoken by us: the reader's punctuation decides.
            FreqOut.WriteMark("Freq", RigControl.ShownFrequencyOffsetMark);

            // S-meter (raw value)
            int smeter = (int)RigControl.SMeter;
            if (RigControl.Transmit)
            {
                // Forward power, NOT SMeter's integer watts: that truncates,
                // so 174 mW of real RF displayed as "0" — identical to not
                // transmitting (measured on an 8600, 2026-08-16).
                FreqOut.Write("SMeter",
                    FlexBase.FormatForwardPowerCompact(RigControl.ForwardPowerWatts));
            }
            else
            {
                // S-units
                if (RigControl.SmeterInDBM)
                {
                    FreqOut.Write("SMeter", smeter.ToString());
                }
                else if (SMeterReading.IsOverS9(smeter))
                {
                    // A third rendering — this one goes to an external display
                    // that wants a bare signed number — built from the same
                    // arithmetic as speech and braille.
                    FreqOut.Write("SMeter",
                        "+" + SMeterReading.ExcessOverS9(smeter).ToString());
                }
                else
                {
                    FreqOut.Write("SMeter", smeter.ToString());
                }
            }

            // Slice indicator — shows current active slice number
            FreqOut.Write("Slice", RigControl.ActiveSliceLetter);

            // Dynamic label for SliceOps — purpose-named per Sprint 28 bug bundle
            // (2026-04-28). Carries the active slice letter; the volume value is
            // announced when arrow up/down adjusts it, not on focus landing.
            FreqOut.SetFieldLabel("SliceOps", $"Slice operations: slice {RigControl.ActiveSliceLetter} controls");

            // Mode — the active slice's mode (#753), on split while
            // transmitting too (#1568). This is the field an operator arrows to.
            FreqOut.Write("Mode", RigControl.ReceiveSliceMode ?? "");

            // Mute — current active slice mute state (GetVFOAudio true = audio on = not muted)
            FreqOut.Write("Mute", RigControl.GetVFOAudio(RigControl.RXVFO) ? " " : "M");

            // Volume — current active slice gain (0-100)
            int vol = RigControl.GetVFOGain(RigControl.RXVFO);
            FreqOut.Write("Volume", vol.ToString());

            // SliceOps — shows volume level for the slice audio field
            FreqOut.Write("SliceOps", vol.ToString());

            // Split
            bool isSplit = _freqOutHandlers?.GetSplitVFOs?.Invoke() == true;
            FreqOut.Write("Split", isSplit ? "S" : " ");

            // VOX
            FreqOut.Write("VOX", RigControl.Vox == FlexBase.OffOnValues.on ? "V" : " ");
            FreqOut.Write("Record", RigControl.IsSliceRecording(SliceRecorderTarget.ActiveSlice) ? "R" : " ");
            FreqOut.Write("Recorded", RecorderControls.SliceStripPlayLabel(RigControl, SliceRecorderTarget.ActiveSlice));

            // QB Track I — Transmit slice letter; "-" when no slice keys the
            // radio (speech maps it to "none" in FrequencyDisplay).
            string txSliceLetter = RigControl.TXSliceLetter;
            FreqOut.Write("TXSlice", string.IsNullOrEmpty(txSliceLetter) ? "-" : txSliceLetter);

            // Sprint 28 Phase 3.9 — Squelch state + level.
            // Squelch field: "Q" when on, " " (space) when off — the active-state signal.
            // SquelchLevel field: always shows the stored numeric level. When squelch
            // is off the level is inactive but remembered, and showing the number
            // keeps the adjustment-announcement and the screen-reader re-read
            // consistent ("Squelch level 45" stays "45" whether squelch is on or off).
            // The adjacent Squelch field carries the active/inactive signal on its
            // own. Earlier design used "---" placeholder when off; dropped 2026-04-24
            // because it caused announce-vs-display mismatch for screen-reader users.
            bool squelchOn = RigControl.Squelch == FlexBase.OffOnValues.on;
            FreqOut.Write("Squelch", squelchOn ? "Q" : " ");
            FreqOut.Write("SquelchLevel", RigControl.SquelchLevel.ToString());

            // Offset
            FreqOut.Write("Offset", RigControl.OffsetDirection switch
            {
                FlexBase.OffsetDirections.plus => "+",
                FlexBase.OffsetDirections.minus => "-",
                _ => " "
            });

            // RIT
            var rit = RigControl.RIT;
            if (rit.Active)
            {
                string ritText = (rit.Value < 0 ? "-" : "+") + Math.Abs(rit.Value).ToString("d4");
                FreqOut.Write("RIT", ritText);
            }
            else
            {
                FreqOut.Write("RIT", " rrrr");
            }

            // XIT
            var xit = RigControl.XIT;
            if (xit.Active)
            {
                string xitText = (xit.Value < 0 ? "-" : "+") + Math.Abs(xit.Value).ToString("d4");
                FreqOut.Write("XIT", xitText);
            }
            else
            {
                FreqOut.Write("XIT", " xxxx");
            }

            if (FreqOut.Changed)
            {
                FreqOut.Display();
            }

            // Update title bar with compact status for Insert+T (screen reader reads window title)
            if (UpdateTitleBar != null)
            {
                // The title names the slice its frequency comes from (#642).
                // While transmitting, or showing the transmit frequency, the
                // number is the transmit slice's (as in the Frequency field),
                // so the letter is too; it used to be the selected slice's
                // letter over the transmit slice's frequency.
                // One reading of Transmit and one snapshot of the slices, so
                // the letter and the number cannot come from two different
                // moments (a key or an unkey between two reads paired one
                // slice's letter with the other's frequency for a poll).
                bool showsTransmit = RigControl.Transmit || RigControl.ShowingXmitFrequency;
                Radios.SliceRoles titleRoles = Radios.SliceRoles.Of(RigControl);
                bool titleOnTransmit = showsTransmit && titleRoles.HasTransmit;
                string sliceLetter = titleOnTransmit ? titleRoles.TransmitLetter
                    : (titleRoles.HasSelected ? titleRoles.SelectedLetter : RigControl.ActiveSliceLetter);
                string mode = RigControl.Mode ?? "";
                double freqMhz = (titleOnTransmit ? titleRoles.TransmitHz
                    : (titleRoles.HasSelected ? titleRoles.SelectedHz : RigControl.VirtualRXFrequency)) / 1_000_000.0;
                UpdateTitleBar($"JJ Flexible Radio Access — Slice {sliceLetter}, {freqMhz:F3}, {mode}");
                _sessionTitle.SliceTitleShown();
            }
        }
        catch (Exception ex)
        {
            Tracing.TraceLine($"ShowFrequency error: {ex.Message}", TraceLevel.Error);
        }
    }

    /// <summary>
    /// Configure variable controls based on rig capabilities.
    /// Replaces Form1.configVariableControls().
    /// </summary>
    private void ConfigureVariableControls()
    {
        if (RigControl == null) return;

        _enableDisableControls.Remove(TransmitButton);
        _enableDisableControls.Remove(TuneToggleButton);
        _enableDisableControls.Remove(AntennaTuneButton);
        if (RigControl.MyCaps.HasCap(RigCaps.Caps.ManualTransmit))
        {
            _enableDisableControls.Add(TransmitButton);
            _enableDisableControls.Add(TuneToggleButton);
            _enableDisableControls.Add(AntennaTuneButton);
        }
        // A power-on notice can come after the drop: the no-radio Home keeps
        // them away until the radio is back (#1596).
        if (HomeRadioFell) return;
        if (RigControl.MyCaps.HasCap(RigCaps.Caps.ManualTransmit))
        {
            TransmitButton.Visibility = Visibility.Visible;
            TuneToggleButton.Visibility = Visibility.Visible;
        }
        else
        {
            TransmitButton.Visibility = Visibility.Collapsed;
            TuneToggleButton.Visibility = Visibility.Collapsed;
        }
        // Offered on every radio; only the no-radio shell hides it (#1337).
        AntennaTuneButton.Visibility = Visibility.Visible;
    }

    // ── Event Handlers ──────────────────────────────────────

    private void PowerStatusHandler(object sender, bool powerOn)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => PowerStatusHandler(sender, powerOn));
            return;
        }

        if (powerOn) PowerNowOn();
        else PowerNowOffInternal();
    }

    private void NoSliceErrorHandler(object sender, string msg)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => NoSliceErrorHandler(sender, msg));
            return;
        }

        // No dialog here, on purpose (2026-08-06). This fires from inside
        // Start() while the TopMost Connecting window is still up, so a modal
        // parked behind it is a question nobody can perceive — with all of
        // Don's slices in use, the app sat at "Connecting" until Escape
        // finally unwound the hidden dialog chain. There is also no actual
        // question to ask: the only move is to back out and let the user
        // coordinate with whoever has the slices. Speak the reason and step
        // aside; Start() returns false and the normal failure path
        // (OpenTheRadio → Abort → CloseTheRadio) tears everything down
        // promptly. Same reasoning as the round-27 save-prompt removal.
        //
        // The speak must OUTLIVE the teardown (2026-08-06, traces 202128 and
        // 202229): fired inline it dies in the focus churn — the Connecting
        // window closes and the shell reactivates within milliseconds, and
        // the screen reader's own focus announcements cut off anything in
        // flight. Noel heard the earlier phase "connected" and then nothing,
        // twice. Same swallow documented at the "Default account set" speak;
        // longer delay here because this churn includes a cross-thread form
        // close plus shell activation. Past tense — by the time this speaks,
        // the teardown is done.
        string speech = Radios.Lexicon.Get("connect.home.disconnected_after", ("msg", msg));
        System.Threading.Tasks.Task.Delay(750).ContinueWith(_ =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                Radios.ScreenReaderOutput.Speak(speech, VerbosityLevel.Critical, true);
            });
        });
    }

    /// <summary>
    /// The last licence-gating verdict this window acted on, so an event that
    /// changes nothing an operator can perceive costs nothing.
    ///
    /// <para>FlexLib raises FeatureLicenseChanged for EVERY property change on
    /// the licence object, and the whole object is re-hooked on each radio
    /// connect — so the event is far chattier than the handful of verdicts it
    /// can actually move. Rebuilding the native menu bar on each one would
    /// churn a Win32 HMENU that a screen reader may be reading at the time.
    /// Null means no verdict has been recorded yet.</para>
    /// </summary>
    private string? _featureGateSignature;

    /// <summary>
    /// Which capabilities were closed at the last gating change, so an OPENING
    /// can be told from a closing. Null until the first verdict for a radio,
    /// which is how the first verdict stays silent.
    /// </summary>
    private HashSet<Radios.RadioCapability>? _closedCapabilities;

    /// <summary>
    /// The licence-gated features changed their minds, so the surfaces that
    /// gate on them get rebuilt.
    ///
    /// <para>This was a stub that only traced, with a comment promising a
    /// "full implementation when WPF menus support advanced feature gating".
    /// The menus have gated on licence state for a long time; what was missing
    /// was anything to tell them the state had MOVED. So a subscription that
    /// arrived seconds after connect — the ordinary case, since the radio
    /// sends its feature list asynchronously — left the menu frozen at
    /// whatever it decided during connect, and the operator's diversity or
    /// advanced-NR entry stayed "unavailable" for a feature they had paid
    /// for until the next reconnect.</para>
    ///
    /// <para>Deliberately silent. A licence verdict moving is a change to what
    /// the menus offer, not an event the operator asked about, and it lands
    /// during the connect storm where announcements are most damaging. The
    /// Feature Availability tab is where the reasons are read on demand.</para>
    /// </summary>
    private void FeatureLicenseChangedHandler(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            // BeginInvoke, NEVER Invoke (#402). This event is raised from
            // FlexLib's TCP read loop (status parse → FeatureLicense
            // PropertyChanged), and that loop is strictly sequential: it does
            // not read the next line until this handler returns. A synchronous
            // Invoke therefore parks the radio's ENTIRE receive channel on the
            // UI thread's message pump. On 2026-08-30 the pump was blocked in
            // the station-name wait, this Invoke wedged the read loop about
            // 1.2 s into the connect, and every reply and status after it —
            // including the station-name echo the wait was polling for — sat
            // unread for 45 seconds, three attempts in a row, on a healthy
            // radio a few feet away. Queued execution is all this handler
            // needs: it is signature-gated and last-writer-wins.
            Dispatcher.BeginInvoke(() => FeatureLicenseChangedHandler(sender, e));
            return;
        }

        var rig = RigControl;
        if (rig == null)
        {
            _featureGateSignature = null;
            // Cleared together, or the next radio's first verdict would be
            // diffed against the last radio's and announce an "opening" that
            // is really just a different radio.
            _closedCapabilities = null;
            return;
        }

        string signature;
        try
        {
            // Every input a licence-gated menu decision reads. Hardware facts
            // are in it too: they cannot change under a live radio, but they
            // CAN differ from the last radio this window was connected to, and
            // the menus must not inherit the previous rig's verdict.
            signature = string.Join("|",
                rig.DiversityHardwareSupported,
                rig.DiversityReady,
                rig.DiversityGateMessage,
                rig.NeuralNRHardwareSupported,
                rig.NoiseReductionLicenseReported,
                rig.NoiseReductionLicensed);
        }
        catch (Exception ex)
        {
            // Reading gate state must never break the connection. Treat an
            // unreadable verdict as "unchanged" — the menus keep what they
            // have, which is the last state we could actually vouch for.
            Tracing.TraceLine(
                $"FeatureLicenseChanged: could not read gate state: {ex.Message}",
                TraceLevel.Warning);
            return;
        }

        if (signature == _featureGateSignature)
        {
            Tracing.TraceLine("FeatureLicenseChanged: no gating change", TraceLevel.Verbose);
            return;
        }

        if (_featureGateSignature == null)
        {
            // First verdict for this radio. Traced in full and named as the
            // open question it answers: does FeatureLicense populate at all on
            // a purely LOCAL connect with no SmartLink account? Nothing in the
            // code can settle that — the radio decides — so the trace from one
            // local session does. Read it as: reported=False through an entire
            // local session means it never populated, and every "unsubscribed"
            // verdict in this app must therefore stay a "we were not told".
            Tracing.TraceLine(
                "FeatureLicenseChanged: first licence verdict for this radio — "
                + $"connection={(RigControl?.RemoteRig == true ? "SmartLink" : "local")}, "
                + $"nrLicenceReported={rig.NoiseReductionLicenseReported}, "
                + $"nrLicenceEnabled={rig.NoiseReductionLicensed}, "
                + $"diversityGate='{rig.DiversityGateMessage}', "
                + $"features: {rig.BuildLicenseFeatureInventoryTrace()}",
                TraceLevel.Info);
        }

        Tracing.TraceLine(
            $"FeatureLicenseChanged: gating moved to {signature} — rebuilding menus",
            TraceLevel.Info);

        // WHICH CAPABILITIES OPENED, AND WHICH CLOSED (#726 item 7).
        //
        // Diffed from the signature-moved branch rather than per event on
        // purpose: FlexLib raises FeatureLicenseChanged for every property
        // change on the licence object, so a per-event announcement would fire
        // a burst of them for one real transition.
        //
        // NOTHING IS SPOKEN HERE YET, AND THAT IS A DELIBERATE STOP RATHER
        // THAN AN OMISSION. A sentence the application says on its own
        // account, unprompted, is a Message with a shelf life and a validity
        // contract naming the condition that makes it true — not a label. The
        // five strings this work added are all TextOnly because each is spoken
        // only in ANSWER to a press; this one would be the first that is not,
        // and classifying it by convenience is exactly the mistake #617 named.
        // Its wording is Noel's (#720) and its shelf life is a #617 speech
        // decision nobody has made. So: detect, trace, and fix the labels.
        var closedNow = new HashSet<Radios.RadioCapability>();
        foreach (var capability in FlexBase.GatedCapabilities)
        {
            if (rig.CapabilityIsClosedOnThisRadio(capability)) closedNow.Add(capability);
        }

        if (_closedCapabilities != null)
        {
            var opened = _closedCapabilities.Where(c => !closedNow.Contains(c)).ToList();
            var closed = closedNow.Where(c => !_closedCapabilities.Contains(c)).ToList();

            if (opened.Count > 0)
            {
                Tracing.TraceLine(
                    "FeatureLicenseChanged: capabilities now AVAILABLE: "
                    + string.Join(", ", opened), TraceLevel.Info);
            }

            if (closed.Count > 0)
            {
                // A gate closing is traced and never announced. The brief is
                // explicit: tell somebody a feature just left and the next
                // question is "what did I do?", when the answer is that a
                // subscription lapsed in the background.
                Tracing.TraceLine(
                    "FeatureLicenseChanged: capabilities now CLOSED: "
                    + string.Join(", ", closed), TraceLevel.Info);
            }
        }

        _closedCapabilities = closedNow;
        _featureGateSignature = signature;
        SetupOperationsMenu();

        // The menus are rebuilt above, so their markers are recomputed by
        // construction. The Home panel's checkboxes are long-lived and are
        // NOT, so their labels have to be told. Without this a subscription
        // arriving mid-session leaves three controls reading ", needs
        // subscription" for the rest of the session while working perfectly.
        try
        {
            FieldsPanel?.RefreshCapabilityMarkers();
        }
        catch (Exception ex)
        {
            Tracing.TraceLine(
                $"FeatureLicenseChanged: could not refresh capability markers: {ex.Message}",
                TraceLevel.Warning);
        }
    }

    private void TransmitChangeHandler(object sender, bool transmit)
    {
        // A rise is judged HERE, on the thread that raised it, before the
        // hand-off below (#1392): by the time the UI thread runs, the radio's
        // interlock may already have left the UnkeyRequested that marks the
        // momentary Mox inside an unkey (#957), and that blip must not beep.
        var rise = transmit && sender is FlexBase risen
            ? risen.JudgeCarrierRise()
            : FlexBase.CarrierRise.NotJudged;
        OnTransmitChange(transmit, rise);
    }

    private void OnTransmitChange(bool transmit, FlexBase.CarrierRise rise)
    {
        if (!Dispatcher.CheckAccess())
        {
            // BeginInvoke, NEVER Invoke — raised from FlexLib's sequential
            // TCP read loop (interlock status parse); a synchronous marshal
            // here stalls every subsequent reply and status whenever the UI
            // thread is busy. Same wedge class as FeatureLicenseChanged
            // (#402). Queued is safe: button text is last-writer-wins and
            // EscapeUnlock is idempotent.
            Dispatcher.BeginInvoke(() => OnTransmitChange(transmit, rise));
            return;
        }

        Tracing.TraceLine($"TransmitChange: {transmit}", TraceLevel.Info);

        // The radio's own word on RF, to the transmit episode (#571, Astra
        // B6): a transmission VOX or a hand mic keyed is a transmission, and an
        // unheard "you are no longer on the air" must not be replayed into it.
        // A rise the radio keyed itself also gets the transmit beep (#1392).
        _pttController?.NoteRadioTransmit(transmit, rise);

        // Update Transmit button visual
        TransmitButton.Content = transmit ? "TX On" : "Transmit";

        // If TX turned off externally (CAT, SmartSDR), sync PTT controller to Idle
        if (!transmit) RadioStoppedTransmitting();
    }

    /// <summary>
    /// The radio reports transmit off while the controller still believes it
    /// is transmitting (CAT, SmartSDR, or a hard kill whose carrier report
    /// arrives before its own bookkeeping runs): bring the controller to idle.
    /// The transmission ended outside the key edges, so what they remember of
    /// it goes too (#778c round two, Codex B1 by class), except a hold the
    /// operator may still be pressing, which is latched (#1089).
    /// </summary>
    internal void RadioStoppedTransmitting()
    {
        if (_pttController == null || !_pttController.IsTransmitting) return;
        // Says that the radio ended it, when our key still asked for it (#1419,
        // repair round 1); our own ending already on its way stays the unlock.
        EndTransmitOutsideTheEdges("the radio stopped transmitting on its own", () => _pttController.RadioEndedTransmission());
    }

    /// <summary>
    /// What the Ant Tune button shows for one antenna-tuner event, or null to
    /// leave it as it is (batch 14 repair round 3, the 8600 bench at
    /// <c>5f7fc030</c>, steps 2c and 2d). Pure, so it is tested without a
    /// window. Its text and its accessible name are always written together
    /// (<see cref="SetButtonText"/>).
    /// </summary>
    /// <remarks>
    /// <para><b>"InProgress" only while an ATU cycle is really running.</b>
    /// FlexBase also raises InProgress when ANY tune carrier rises, so in
    /// automatic type a plain carrier (Ctrl+Shift+T) put "InProgress" on the
    /// button while the radio's ATU sat in TUNE_MANUAL_BYPASS. A start is
    /// therefore shown only when the radio's own ATU status reads in progress
    /// (<paramref name="atuCycleRunning"/>); a plain carrier writes nothing
    /// here, in either type, and its own start and stop put the neutral label
    /// up (<see cref="ShowTuneButtonNeutral"/>).</para>
    /// <para><b>Every other status ends a tune, and writes.</b> The type is the
    /// EVENT's, taken when the radio reported the status. The handler used to
    /// read the live type: an automatic cycle that ended "Bypass" switches the
    /// type to manual straight after raising the event, so by the time the
    /// window ran the handler it took the manual branch, which writes only on
    /// "OK", and "InProgress" stood for good. Now automatic shows the result
    /// itself (Successful, Bypass, Fail, FailBypass, Aborted, OK and the
    /// rest); manual shows the SWR on its own "OK" (Jim's manual tune) and
    /// otherwise the neutral label.</para>
    /// </remarks>
    internal static bool IsInProgressStatus(string? status) =>
        status == nameof(Flex.Smoothlake.FlexLib.ATUTuneStatus.InProgress)
        || status == nameof(Flex.Smoothlake.FlexLib.ATUTuneStatus.TGXL_InProgress);

    /// <summary>
    /// Whether an antenna-tuner event is an ATU cycle's start: an in-progress
    /// status while the radio's own ATU status really reads in progress. The
    /// one rule for the Ant Tune button's "InProgress", the transmit episode's
    /// ATU note, the progress earcon and the 15 s timeout (batch 14 repair
    /// rounds 3 and 4). A plain tune carrier's rise, which FlexBase also
    /// reports as InProgress, is none of them.
    /// </summary>
    internal static bool IsAtuCycleStart(string? status, bool atuCycleRunning) =>
        IsInProgressStatus(status) && atuCycleRunning;

    internal static string? AntTuneButtonTextFor(string? eventType, string? status, string? swr,
                                                 bool atuCycleRunning, string neutral)
    {
        if (string.IsNullOrEmpty(status)) return null;
        if (IsInProgressStatus(status))
            return IsAtuCycleStart(status, atuCycleRunning) ? status : null;
        if (status == nameof(Flex.Smoothlake.FlexLib.ATUTuneStatus.None)) return neutral;
        if (eventType == nameof(FlexBase.FlexTunerTypes.manual))
            return status == nameof(Flex.Smoothlake.FlexLib.ATUTuneStatus.OK) && !string.IsNullOrEmpty(swr) ? swr : neutral;
        return status;
    }

    private void FlexAntTuneStartStopHandler(FlexBase.FlexAntTunerArg e)
    {
        if (!Dispatcher.CheckAccess())
        {
            // BeginInvoke, NEVER Invoke — raised from FlexLib's sequential
            // TCP read loop (ATU status parse); a synchronous marshal here
            // stalls the radio's whole receive channel whenever the UI
            // thread is busy. Same wedge class as FeatureLicenseChanged
            // (#402). Queued is safe: tune progress display is
            // last-writer-wins.
            // #1183: a status queued before the radio's events were unwired
            // belongs to that connection. On the auto-connect retry path the
            // next rig is already in RigControl when it runs, so without this
            // an old cycle's InProgress could re-arm the ATU timer and note.
            long wiring = System.Threading.Interlocked.Read(ref _atuEventWiring);
            Dispatcher.BeginInvoke(() =>
            {
                if (System.Threading.Interlocked.Read(ref _atuEventWiring) != wiring)
                {
                    Tracing.TraceLine("FlexAntTuneStartStop: a " + e.Status
                        + " queued before the radio's events were unwired; dropped", TraceLevel.Info);
                    return;
                }
                FlexAntTuneStartStopHandler(e);
            });
            return;
        }

        if (RigControl == null) return;

        // The Ant Tune button's text and name (batch 14 repair round 3): one
        // rule, from the event itself and whether the radio's ATU is really
        // tuning, never from the tuner type read later.
        // Read ONCE, for the label and every side effect below (batch 14
        // repair round 4): whether the radio's own ATU is really tuning.
        bool atuRunning = RigControl.ATUTuneInProgress;
        string? buttonText = AntTuneButtonTextFor(e.Type, e.Status, e.SWR,
            atuRunning, AntennaTuneButtonText);
        if (buttonText != null && AntennaTuneButton != null) SetButtonText(AntennaTuneButton, buttonText);

        // Audio narrative for ATU tune cycle.
        // Progress earcons only for automatic ATU operations (the radio is doing its
        // own thing and the operator needs to know when it finishes).
        // Manual tune (Ctrl+Shift+T) never gets progress beeps — the operator controls
        // the carrier and uses meter tones/speech to monitor SWR, power, etc.
        bool isAutoATU = e.Type == "auto" && RigControl.HasATU;

        // Batch 14 repair round 4 (Codex's B1 on 5f93fd12): FlexBase raises
        // InProgress whenever ANY tune carrier rises, so a plain Ctrl+Shift+T
        // carrier in automatic type told the transmit episode the ATU was
        // tuning, started the ATU progress earcon, and armed the 15 s timeout
        // that says "ATU tune timed out" with the fail tone. An ATU cycle's
        // start is now the same thing the button's label calls one: the
        // radio's own ATU status in progress (IsAtuCycleStart).
        bool atuStart = IsAtuCycleStart(e.Status, atuRunning);

        // A tune carrier of ours rose (#1452 repair round 6): FlexBase raises
        // InProgress for every rise it takes as ours, an adopted late one
        // included, so the Tune carrier button follows it up. It reads the
        // live state, so a stale InProgress changes nothing.
        if (e.Status == "InProgress") TuneToggleFollowsTheFlag();

        // The ATU's own status, to the transmit episode (#571, Astra B6):
        // a real ATU cycle in progress is RF on, every other status is its end.
        _pttController?.NoteAtuTuning(atuStart);

        switch (e.Status)
        {
            case "InProgress":
                if (isAutoATU && atuStart)
                {
                    EarconPlayer.StartATUProgressEarcon();
                    StartATUTimeout();
                }
                break;
            case "OK":
            case "Successful":
                EndAtuCycle(AtuCycleEnd.Result);
                if (isAutoATU)
                    EarconPlayer.ATUSuccessTone();
                AnnounceSettledSwrAfterTune(isFailure: false);
                break;
            case "Fail":
            case "FailBypass":
                EndAtuCycle(AtuCycleEnd.Result);
                if (isAutoATU)
                {
                    EarconPlayer.ATUFailTone();
                    AnnounceSettledSwrAfterTune(isFailure: true);
                }
                break;
            case "Bypass":
            case "ManualBypass":
            {
                // #1221: said only as the result of a tune press's ATU cycle;
                // the radio's own bypass on a frequency change (a memory miss,
                // or a memory hit whose solution is bypass) says nothing.
                // Read before EndAtuCycle, which stops the cycle's timer.
                bool ourCycleRunning = _atuTuneTimer != null;
                EndAtuCycle(AtuCycleEnd.Result);
                string? bypassed = FlexBase.AtuBypassStatusSentence(e.Status, isAutoATU, ourCycleRunning);
                if (bypassed != null)
                    Radios.ScreenReaderOutput.Speak(bypassed, VerbosityLevel.Terse);
                else if (isAutoATU)
                    Tracing.TraceLine("FlexAntTuneStartStop: " + e.Status
                        + " with no tune cycle of ours running; not said", TraceLevel.Info);
                break;
            }
            case "NotStarted":
            case "Aborted":
                EndAtuCycle(AtuCycleEnd.Result);
                break;
        }
    }

    /// <summary>How an ATU cycle, or a tune carrier, ended (#1193).</summary>
    internal enum AtuCycleEnd
    {
        /// <summary>The radio reported a terminal status: the Ant Tune button
        /// already shows what <see cref="AntTuneButtonTextFor"/> chose for it.</summary>
        Result,
        /// <summary>The 15 s timer fired with no end status from the radio.</summary>
        TimedOut,
        /// <summary>The radio's events were unwired (a disconnect, a retry, the exit).</summary>
        Teardown,
        /// <summary>Our own stop: a tune carrier turned off, or the tune key's stop of the tuner latch.</summary>
        CarrierStopped,
    }

    /// <summary>
    /// Whether the Ant Tune button goes back to its own label at this end of a
    /// cycle: at every end but a result the radio reported, which the button
    /// shows (#1193). Pure.
    /// </summary>
    internal static bool AtuEndShowsNeutral(AtuCycleEnd end) => end != AtuCycleEnd.Result;

    /// <summary>
    /// The one end of an ATU cycle (#1193): stops the 15 s timer and the
    /// progress tone, and puts the Ant Tune button back to its own label
    /// wherever the end is not a result the button should show. Before this,
    /// about seven places each reset a different subset, and a disconnect or
    /// the timeout left the button reading "InProgress".
    /// </summary>
    /// <remarks>
    /// It never touches the transmit episode's ATU note: each caller that ends
    /// the note does so itself, and the timeout deliberately does not (#1183:
    /// the radio may still be tuning when a UI timer fires). It sends nothing
    /// to the radio and makes no sound of its own.
    /// </remarks>
    private void EndAtuCycle(AtuCycleEnd end)
    {
        StopATUTimeout();
        EarconPlayer.StopATUProgressEarcon();
        if (AtuEndShowsNeutral(end)) ShowTuneButtonNeutral();
    }

    /// <summary>
    /// Speak the settled SWR after an auto-ATU tune cycle. 200 ms delay
    /// lets mid-sweep transients drop off before the value is read. This
    /// overload is for the auto-ATU path where TX is still active briefly
    /// after the OK/Fail status hits. For manual carrier (Ctrl+Shift+T),
    /// TX stops the instant the operator releases — use the float overload
    /// with the pre-captured value, because reading SWR post-TX gives the
    /// meter's idle rest value (~1.0), not the final match.
    /// Gated by <see cref="AudioOutputConfig.AnnounceSwrAfterTune"/>.
    /// </summary>
    private async void AnnounceSettledSwrAfterTune(bool isFailure)
    {
        // Both early exits trace. A tune that announces nothing and records
        // nothing is indistinguishable from a tune whose announcement was lost
        // downstream, and that is the #409 inference all over again.
        if (CurrentAudioConfig?.AnnounceSwrAfterTune == false)
        {
            Tracing.TraceLine("tuneSpoken: suppressed, AnnounceSwrAfterTune is off",
                TraceLevel.Info);
            return;
        }
        if (RigControl == null)
        {
            Tracing.TraceLine("tuneSpoken: suppressed, no rig", TraceLevel.Info);
            return;
        }

        try
        {
            await Task.Delay(200).ConfigureAwait(true);
            if (RigControl == null) return;
            SpeakSwrAfterTune(isFailure, RigControl.TuneCycleSettledComputedSwr);
        }
        catch (Exception ex)
        {
            Tracing.TraceLine($"AnnounceSettledSwrAfterTune: {ex.Message}", TraceLevel.Warning);
        }
    }

    /// <summary>
    /// Manual-carrier variant: caller has already captured the SWR while
    /// TX was active (before setting TxTune = false). No delay, no re-read —
    /// reading post-TX would give ~1.0 because the meter snaps to its idle
    /// rest value when forward power drops to zero.
    /// Gated by <see cref="AudioOutputConfig.AnnounceSwrAfterTune"/>.
    /// </summary>
    private void AnnounceCapturedSwrAfterTune(bool isFailure, float capturedSwr)
    {
        if (CurrentAudioConfig?.AnnounceSwrAfterTune == false)
        {
            Tracing.TraceLine(
                $"tuneSpoken: suppressed, AnnounceSwrAfterTune is off (captured {capturedSwr:F2})",
                TraceLevel.Info);
            return;
        }
        SpeakSwrAfterTune(isFailure, capturedSwr);
    }

    private static void SpeakSwrAfterTune(bool isFailure, float swr)
    {
        // "SWR is X to 1" is technically accurate but verbose for a status
        // readout. Hams say the leading number and the ratio is implicit.
        // #570. This was RigControl.SWRValue — the radio's own meter, which on
        // 2026-08-22 read 1.008 while 76 percent of the power came back off an
        // empty port. An after-tune announcement is exactly when an operator
        // asks whether their antenna is all right, so it is the worst surface in
        // the app to be reassuring on.
        //
        // It is now the coherent COMPUTED value latched during the carrier
        // (#453 gates coherence; FlexBase latches it because by the time this
        // speaks, forward power has collapsed and a live read would be NaN).
        //
        // NaN is a real answer. Noel, 2026-09-07: "we may need to report no swr
        // if the tune is not too much." A tune too short or too quiet to
        // measure says so rather than borrowing a number from a meter we have
        // measured lying.
        string text = float.IsNaN(swr)
            ? Radios.Lexicon.Get(isFailure
                ? "audio.tune.swr_failed_no_reading"
                : "audio.tune.swr_no_reading")
            : Radios.Lexicon.Get(
                isFailure ? "audio.tune.swr_failed" : "audio.tune.swr",
                ("swr", $"{swr:F1}"));
        VerbosityLevel level = isFailure ? VerbosityLevel.Critical : VerbosityLevel.Terse;

        // Sprint 44 Track E — WRITE DOWN THE NUMBER WE SAY OUT LOUD.
        //
        // This method is the single funnel for the settled SWR: the auto-ATU
        // path arrives through AnnounceSettledSwrAfterTune and the manual
        // carrier through AnnounceCapturedSwrAfterTune, and both end here. Until
        // 2026-09-02 the value was spoken and never recorded, so a tester's "my
        // tuner said 1.7" could not be corroborated from a diagnostic bundle —
        // which was the entirety of Don's report, and a day went into a number
        // the application had already computed and discarded.
        //
        // Deliberately separate from FlexBase's tuneResult line rather than
        // folded into it. That one records what the RADIO settled at; this one
        // records what the OPERATOR was told. They are supposed to agree, and
        // the day they do not, having both is the whole diagnosis.
        Tracing.TraceLine(
            $"tuneSpoken: swr={swr:F2} spokenAs={swr:F1} failure={isFailure} level={level}",
            TraceLevel.Info);

        // Keyed as the answer to the tune that just ended (#503). On
        // 2026-09-01 this reading was queued behind "Tune off", flushed by
        // an unrelated interrupt, and then discarded as "stale" at 3.9 s —
        // by the operator pressing Tune again because they had heard
        // nothing. Only the next tune's reading covers this one; a retry
        // must deliver it, not destroy it.
        //
        // The trace above and this line are the pair: what we recorded and
        // what we actually delivered. Before Sprint 44 neither existed.
        Radios.ScreenReaderOutput.Speak(text, Radios.Speech.SpeechIntent.Queue, level,
            subject: Radios.Speech.SpeechSubject.SwrAfterTune);
    }

    private void ConnectedEventHandler(object sender, FlexBase.ConnectedArg e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => ConnectedEventHandler(sender, e));
            return;
        }

        Tracing.TraceLine($"ConnectedEvent: Power={_radioPowerOn} Connected={e.Connected}", TraceLevel.Info);
        if (_radioPowerOn && !e.Connected)
        {
            PowerNowOffInternal();
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.home.radio_disconnected"), VerbosityLevel.Critical, true);

            if (ShowErrorCallback != null)
                ShowErrorCallback(Radios.Lexicon.Get("connect.home.radio_disconnected"), "Error");
            else
                Dialogs.AdvisoryDialog.Show(Radios.Lexicon.Get("connect.home.radio_disconnected_title"), Radios.Lexicon.Get("connect.home.radio_disconnected_sentence"));
        }
    }

    // ── Power On/Off ──────────────────────────────────────

    /// <summary>Why a <see cref="PowerNowOffInternal"/> runs, set by the caller
    /// that knows (#564) and taken there. A confirmed restart is held for its
    /// own connection's teardown notices (a local restart raises two), until
    /// that teardown completes (UnwireRadioEvents) or the radio comes back on
    /// (PowerNowOn); a notice with no cause is the command loop ending.</summary>
    private readonly Radios.PowerOffStatus.CauseLatch _powerOffCauses = new();

    /// <summary>The rig the live push-to-talk controller was built for (#901).</summary>
    private FlexBase? _pttControllerRig;

    /// <summary>What a power-on does with a push-to-talk controller already live (#901).</summary>
    internal enum PowerOnPttStep
    {
        /// <summary>No live controller: build one.</summary>
        Build,
        /// <summary>A live, idle controller: dispose it, then build one, so two never run.</summary>
        DisposeThenBuild,
        /// <summary>A live controller with the key in use, on the same rig: keep it; build none.
        /// Disposing it would unkey, and a second would run beside it.</summary>
        KeepLive,
        /// <summary>A live controller with the key in use, and the rig has changed (#915's
        /// reconnect path): change nothing here, build as before, and say so in the trace.
        /// Its fix point, UnwireRadioEvents, is #915's.</summary>
        LeaveForReconnectPath,
    }

    /// <summary>
    /// Whether a push-to-talk controller can be disposed without changing
    /// anything on the air or dropping a safety hold (#901): no key held or
    /// locked (Idle), no release still waiting for the radio's receive, no
    /// reflected-power cut hold, and no external transmit being watched. Pure,
    /// over the controller's public state.
    /// </summary>
    internal static bool PttControllerIsIdle(PttSafetyController c) =>
        c.State == PttSafetyController.PttState.Idle
        && !c.AwaitingRadioReceive
        && !c.CutHold.Holding
        && !c.ExternalTransmitWatch;

    /// <summary>Why <see cref="PttControllerIsIdle"/> said no, for the trace:
    /// the key's state alone reads "Idle" when a release watch, a cut hold or
    /// an external watch is what keeps it (#901 repair 1).</summary>
    private static string PttNotIdleDetail(PttSafetyController c) =>
        "state " + c.State
        + ", awaiting the radio's receive " + c.AwaitingRadioReceive
        + ", reflected-power cut hold " + c.CutHold.Holding
        + ", external transmit watch " + c.ExternalTransmitWatch;

    /// <summary>The rule for <see cref="PowerOnPttStep"/>. Pure.</summary>
    internal static PowerOnPttStep DecidePowerOnPtt(bool haveLive, bool liveIdle, bool sameRig) =>
        !haveLive ? PowerOnPttStep.Build
        : liveIdle ? PowerOnPttStep.DisposeThenBuild
        : sameRig ? PowerOnPttStep.KeepLive
        : PowerOnPttStep.LeaveForReconnectPath;

    /// <summary>
    /// The push-to-talk controller after a power-on (#901): a power-on raised
    /// while the radio is already on used to build a second controller and
    /// leave the first running, with its timers acting through
    /// <c>() =&gt; RigControl</c>. Never unkeys, and never carries a held key
    /// onto a different rig.
    /// </summary>
    internal PttSafetyController PttControllerAtPowerOn(Func<PttSafetyController> build)
    {
        var live = _pttController;
        var rig = RigControl;
        var step = DecidePowerOnPtt(live != null, live != null && PttControllerIsIdle(live),
            ReferenceEquals(_pttControllerRig, rig));
        switch (step)
        {
            case PowerOnPttStep.KeepLive:
                Tracing.TraceLine("MainWindow PowerNowOn: a power-on arrived with the push-to-talk controller not idle ("
                    + PttNotIdleDetail(live!) + "); it was kept and no second one built", TraceLevel.Info);
                return live;
            case PowerOnPttStep.LeaveForReconnectPath:
                Tracing.TraceLine("MainWindow PowerNowOn: a power-on arrived with the push-to-talk controller not idle ("
                    + PttNotIdleDetail(live!) + ") on a different rig; a new controller is built and the old one left as before", TraceLevel.Warning);
                break;
            case PowerOnPttStep.DisposeThenBuild:
                Tracing.TraceLine("MainWindow PowerNowOn: an idle push-to-talk controller was already live; disposed before building its replacement", TraceLevel.Info);
                live!.Dispose();
                break;
        }
        var built = build();
        _pttControllerRig = rig;
        return built;
    }

    private void PowerNowOn()
    {
        // Capture the off→on transition FIRST, before anything in this body
        // can touch the flag, and raise the flag here so everything the body
        // calls sees a powered radio (#369, 2026-08-28). The transition used
        // to be tested 36 lines further down, after EnableDisableWindowControls
        // had already — as a side effect it no longer has — set the flag true,
        // which made the test constant-false and silently skipped the connect
        // earcon, the PC-audio policy and the REM ON queued intent on EVERY
        // connect since each was added. wasOff is the one honest reading of
        // the transition; the trace records it so a re-raised power event
        // (wasOff=False) is visible in a capture instead of indistinguishable
        // from a first connect.
        bool wasOff = !_radioPowerOn;
        _radioPowerOn = true;
        _powerOffCauses.Boundary();   // #564: the radio is back on; no earlier cause applies
        _radioWasOnHome = true;
        Tracing.TraceLine($"MainWindow PowerNowOn wasOff={wasOff}", TraceLevel.Info);

        // Sprint 42 Track D (#395): tell the quiet scope a radio really
        // arrived, so its finish knows the connect narration owns the
        // announcement and the return-to-app landing must NOT run. If no
        // scope is open (a re-raised power event mid-session) this records
        // nothing.
        _connectQuiet.NotePowerOn();

        // A radio arrived: the Frequency field's place last worked on goes
        // back to the 1 kHz place (#1429, design 4.1). Not on a re-raised
        // power event, which is not a connect.
        if (wasOff) FreqOut.ResetFrequencyPlace();
        // And a connect turns amounts off (#1429, Q6).
        if (wasOff) _freqOutHandlers?.FrequencyEntryConnected();

        // Setup frequency display
        SetupFreqout();

        // Setup operations menu
        SetupOperationsMenu();

        // Configure controls based on rig caps
        ConfigureVariableControls();

        // Enable all controls
        EnableDisableWindowControls(true);

        // Wire additional event handlers
        SubscribeToPoweredRadio();

        // Status updates
        WriteStatus("Power", "On");
        if (RigControl != null)
            WriteStatus("Memories", RigControl.NumberOfMemories.ToString());

        // Wire panadapter braille display
        WirePanDisplay();

        // Initialize screen fields panel (Sprint 14)
        if (RigControl != null)
        {
            // #895, ruled by Noel 2026-11-08 ~16:23: connecting to a DIFFERENT
            // radio closes every Home field group, so nothing from the last
            // radio is on screen; reconnecting to the SAME radio after a drop
            // keeps them as they were. Before Initialize, so the groups are
            // closed before the new radio's values fill them.
            string connectedSerial = RigControl.ConnectedSerial ?? "";
            if (ClosesFieldGroupsOnConnect(_lastConnectedSerial, connectedSerial))
                FieldsPanel.CloseAllGroupsForNewRadio();
            if (connectedSerial.Length > 0) _lastConnectedSerial = connectedSerial;
            FieldsPanel.Initialize(RigControl);
            _brailleEngine.SetRig(RigControl);

            // Sprint 28 Phase 3.6 — subscribe to mode changes so CW-only text
            // areas hide/show appropriately. Initial evaluation below covers the
            // case where the radio comes up in a non-CW mode.
            RigControl.ModeChanged += OnRadioModeChanged;
            UpdateTextAreasVisibility();
        }

        // The signature connect double-beep and the per-radio connect
        // policies used to fire HERE, before the audio config below was
        // loaded and applied. Sprint 42 Track D (#395) moved both after that
        // block — see the comments at their new site for why the tone could
        // never reliably survive from this position.

        // A power-on notice can come after the drop (#1596). What it sets up is
        // for the radio when it is back; until then Home has no radio.
        if (RigControl is { IsConnected: false } gone) RadioFellFromHome(gone);
        else StatusText.Text = Radios.Lexicon.Get("connect.home.status_power_on");

        // Initialize PTT safety controller (Sprint 15)
        if (RigControl != null && OpenParms != null)
        {
            CurrentPttConfig = PttConfig.Load(
                OpenParms.ConfigDirectory,
                OpenParms.GetOperatorName());
            // #901: never two controllers; a live one with the key in use is kept.
            _pttController = PttControllerAtPowerOn(() => new PttSafetyController(
                () => RigControl,
                () => RadioIsOnHome,
                CurrentPttConfig,
                text => StatusTx.Text = text));

            // A held key the controller ends at its fifteen-minute limit may
            // still be down (#1020): latched as an app-ended hold, so it keys
            // nothing again until the hold filter confirms a real release.
            _pttController.HoldEndedByApp = LatchAppEndedHold;

            // Every transmit limit is checked the moment Windows wakes from
            // sleep (#1271, repair round 1): on .NET 11 the limits' timers do
            // not count time asleep. Idempotent, so a controller kept live
            // across a power-on is not subscribed twice.
            _pttController.WatchSystemResume();

            // Wire license-aware TX lockout (Sprint 17 Track C)
            _pttController.CanTransmitHereCheck = () =>
                _freqOutHandlers?.CanTransmitHere() ?? true;
            FlexBase recorderRig = RigControl;
            recorderRig.SlicePlaybackTransmitAllowed = () =>
                _pttController?.AllowsRecorderPlayback(recorderRig) == true;

            // Give the Audio Workshop's Audio Check session a live path to
            // the controller (QB Track G). Resolved per call — the controller
            // is recreated on operator switch and nulled on power-off, so the
            // workshop must never cache it.
            Dialogs.AudioWorkshopDialog.PttControllerSource = () => _pttController;

            // Apply band memory and frequency units settings from config
            if (_freqOutHandlers != null)
            {
                _freqOutHandlers.BandMemoryEnabled = CurrentPttConfig.BandMemoryEnabled;
                _freqOutHandlers.FrequencyUnits = CurrentPttConfig.FrequencyDisplayUnits;
            }
        }

        // Load audio config and initialize meter tones
        if (OpenParms != null)
        {
            CurrentAudioConfig = AudioOutputConfig.Load(OpenParms.ConfigDirectory);
            // The operator's own choices are decided in root (#642, #863): a
            // radio's older copy must not undo one made with no radio.
            try
            {
                if (System.IO.Directory.Exists(Radios.RadioConfig.AppDataRoot))
                    CurrentAudioConfig.TakeOperatorChoicesFrom(
                        AudioOutputConfig.Load(Radios.RadioConfig.AppDataRoot));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"PowerOn: operator choices from root failed: {ex.Message}");
            }
            MeterToneEngine.Initialize();
            CurrentAudioConfig.Apply();
            // A verbosity chosen before this first load outranks the saved
            // level Apply just set (#1014, repair round 1).
            // And into the config object held here (repair round 2), so the
            // Meters Panel's whole-object save cannot write the saved level back.
            if (KeyCommands.KeepVerbosityChosenBeforeLoad() is { } keptVerbosity)
                CurrentAudioConfig.SpeechVerbosity = (int)keptVerbosity;
            if (RigControl != null)
            {
                MeterToneEngine.AttachToRadio(RigControl);
                // Sprint 45 Track I (#566): the operator-alarm subsystem lives
                // beside the tone engine, on the same rig, for the life of it.
                OperatorAlarmHost.AttachToRadio(RigControl);
            }

            // Give the Audio Workshop the per-operator app settings store
            // (Audio Track C: test-tone frequency/level/monitor live here, NOT
            // in the serial-keyed per-radio config — hearing doesn't change
            // when you switch rigs). Save is immediate on change so a crash
            // doesn't lose the operator's dialed-in tone.
            Dialogs.AudioWorkshopDialog.AudioConfigSource = () => CurrentAudioConfig;
            Dialogs.AudioWorkshopDialog.AudioConfigSave = SaveAudioChoices;

            // The meters panel saves a meter the moment the operator changes it
            // (#945): that change into the saved file, and into this live config
            // while a radio is powered on, so a later save of it agrees.
            Controls.MetersPanel.AudioConfigSource = () =>
                _radioPowerOn && OpenParms != null ? CurrentAudioConfig : null;

            // DSP controls track (2026-08-11): the noise-capture narrator
            // remembers each completed capture in the config (same store,
            // same immediate-save discipline as the workshop hooks above)...
            NoiseCaptureNarrator.AudioConfigSource = () => CurrentAudioConfig;
            NoiseCaptureNarrator.AudioConfigSave = SaveAudioChoices;
            // ...and the pipeline (created in FieldsPanel.Initialize, before
            // this config existed) now gets its persisted PC NR settings and
            // the last noise profile back. This is what makes "PC Spectral
            // NR on, no noise profile loaded" stop greeting every session.
            FieldsPanel.ApplyDspConfig(CurrentAudioConfig);
            // The noise controller enters the current mode's group (a starting
            // point the first time, per-mode memory after) and writes the held
            // level the radio never reports back, NR Filter's (Sprint 49 Track E;
            // the other three follow the radio since the Track E follow-up, #1012).
            Noise.Attach(RigControl?.Mode ?? "");

            // Apply braille config
            _brailleEngine.Enabled = CurrentAudioConfig.BrailleEnabled;
            _brailleEngine.CellCount = CurrentAudioConfig.BrailleCellCount;
            _brailleEngine.EnabledFields = (BrailleFields)CurrentAudioConfig.BrailleFields;
            _brailleEngine.UpdateTimerState();

            // Apply panadapter visibility — Collapsed removes the control from layout
            // AND the tab order, so users who don't use the waterfall aren't forced to
            // Tab through it. Pan callback suppresses the braille push when hidden too.
            ApplyPanadapterVisibility();

            // Apply CW notification config
            ApplyCwNotifierSettings(CurrentAudioConfig);

            // Migrate CW settings to root on every connect. CW is user-scope (not per-radio)
            // but historically lived only in per-radio config. The MainWindow constructor
            // loads root at app startup to set CwNotificationsEnabled BEFORE any connect
            // fires AS. Without this migration, users with CW enabled in per-radio config
            // would still have false in root after app restart and AS would silently skip.
            // Defense-in-depth vs the NativeMenuBar save-to-root which only fires if the
            // user explicitly opens Settings → OK.
            try
            {
                string baseConfigDir = System.IO.Path.Combine(
                    Radios.RadioConfig.AppDataRoot);
                // Not from settings that stand in for a file that could not be read (#1445).
                if (System.IO.Directory.Exists(baseConfigDir) && !CurrentAudioConfig.StandsInForSavedFile)
                {
                    var rootConfig = AudioOutputConfig.Load(baseConfigDir);
                    rootConfig.CwNotificationsEnabled = CurrentAudioConfig.CwNotificationsEnabled;
                    rootConfig.CwModeAnnounce = CurrentAudioConfig.CwModeAnnounce;
                    rootConfig.CwSidetoneHz = CurrentAudioConfig.CwSidetoneHz;
                    rootConfig.CwSpeedWpm = CurrentAudioConfig.CwSpeedWpm;
                    // Sprint 33 Track F: the pitch source, the keying
                    // waveform and the alert voice set are user-scope for
                    // the same reason the four above are — they describe
                    // this operator's ears, not this radio. Left out of
                    // this list they would apply until the next restart
                    // and then quietly revert, which is worse than not
                    // offering them.
                    rootConfig.CwPitchFollowsRadio = CurrentAudioConfig.CwPitchFollowsRadio;
                    rootConfig.CwWaveform = CurrentAudioConfig.CwWaveform;
                    rootConfig.EarconVoiceSet = CurrentAudioConfig.EarconVoiceSet;
                    rootConfig.Save(baseConfigDir);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"PowerOn: CW migrate-to-root failed: {ex.Message}");
            }

            // The CW prosign delegates (PlayCwAS/BT/SK/Mode) are wired ONCE in
            // the constructor and deliberately NOT re-wired here. A PowerOn
            // duplicate used to live at this spot; its PlayCwSK copy was the
            // pre-BUG-061 multi-call version (separate PlayString + PlaySK
            // queue entries), so every connect silently swapped the clean
            // single-utterance "73 <SK> ee" waveform for the gappy one.
            // Removed 2026-08-07 (QB Track A).

            // Fire BT (connected) prosign now that delegates are wired and CwNotificationsEnabled
            // is loaded. This used to fire in FlexBase at connect success, but that location
            // raced with MainWindow init -- PlayCwBT was null on first connect. PowerOn is the
            // semantically correct moment: radio is up, delegates are live, CW config is applied.
            //
            // 2026-04-24: 1-second delay added before the BT plays. Without
            // the delay, the prosign fires while the radio audio pipeline is
            // still initialising, and a brief device-contention stall can
            // split BT (dah-di-di-di-dah) at a mid-character boundary so it
            // perceptually parses as "N U" (dah-dit then dit-dit-dah —
            // identical elements, audible gap). Letting the audio pipeline
            // settle first eliminates the split. Fire-and-forget — no need
            // to block PowerOn waiting for the prosign to finish.
            // Not for a radio that has gone meanwhile: it says "connected".
            if (Radios.ScreenReaderOutput.CwNotificationsEnabled && RigControl is { IsConnected: true } arriving)
                _ = PlayConnectedSignSoon(arriving);

            // MultiFlex client connect/disconnect earcons. These bypass the
            // EarconCategory gates (direct chirps), so the #171 transcript
            // record happens here, where the earcon's identity is known.
            Radios.ScreenReaderOutput.PlayClientConnectedEarcon = () =>
            {
                if (Radios.OutputChannelRecorder.RecordEnabled)
                    Radios.OutputChannelRecorder.RecordEarcon(
                        "ClientConnectedEarcon", "ungated", true,
                        EarconPlayer.EarconsEnabled && EarconPlayer.AlertChannelLive
                            && Radios.OutputChannelRecorder.RenderEnabled,
                        600, 120, detail: "chirp to 900Hz");
                EarconPlayer.PlayChirp(600, 900, 120, 0.2f);
            };
            Radios.ScreenReaderOutput.PlayClientDisconnectedEarcon = () =>
            {
                if (Radios.OutputChannelRecorder.RecordEnabled)
                    Radios.OutputChannelRecorder.RecordEarcon(
                        "ClientDisconnectedEarcon", "ungated", true,
                        EarconPlayer.EarconsEnabled && EarconPlayer.AlertChannelLive
                            && Radios.OutputChannelRecorder.RenderEnabled,
                        900, 120, detail: "chirp to 600Hz");
                EarconPlayer.PlayChirp(900, 600, 120, 0.2f);
            };

            // Warning alarm, for the radio layer's unprompted warnings (#111)
            Radios.ScreenReaderOutput.PlayWarningAlarmEarcon = () => EarconPlayer.WarningAlarmTone();

            // Apply typing sound to FreqOutHandlers
            if (_freqOutHandlers != null)
            {
                _freqOutHandlers.TypingSound = CurrentAudioConfig.TypingSound;
                // Pre-load keyboard sounds if mechanical mode is unlocked
                if (!EarconPlayer.HasKeyboardSounds &&
                    FreqOutHandlers.IsCalibrationUnlocked(CalibrationEngine.Ref2, CurrentAudioConfig.TuningHash))
                {
                    CalibrationEngine.LoadKeyboardSounds();
                }
            }
        }

        // The connect tone and the per-radio connect settings: below the config
        // block, where the alert device and the verbosity they use are set.
        RadioArrived(wasOff);

        // Initialize band tracking from current frequency so first tune doesn't
        // trigger a false "Entering extra phone" boundary notification
        if (_freqOutHandlers != null && RigControl != null)
        {
            ulong freq = RigControl.VirtualRXFrequency;
            if (freq > 0) _freqOutHandlers.InitializeBandTracking(freq);
        }

        // VB-side tasks (knob setup, tracing)
        PowerOnCallback?.Invoke();

        // Sprint 22 Phase 8: Announce radio status after connect.
        //
        // #359 — the sentence this schedules and the slice census were saying
        // one thing twice, 60 to 94 ms apart, in two vocabularies. The full
        // sentence is the one the operator should hear, so the census's
        // spoken half defers to it: armed here, immediately before the
        // sentence is scheduled, consumed by the first slice-settle. If the
        // sentence falls back to connection-only (slices not yet populated at
        // its 1.5 s mark), SpeakConnectStatus releases the census — it is
        // then the only slice announcement there will be.
        if (RigControl is { IsConnected: false }) BriefingEndsWithoutRadio();
        else
        {
            RigControl?.SuppressFirstSpokenCensusForConnect();
            SpeakConnectStatus();
        }

        // Sprint 42 Track D (#395): the connect churn is done being ISSUED —
        // request the quiet scope's end. The finish is posted at Background
        // priority, so the coalesced menu rebuild, the activation restores
        // and every focus event this method caused all land inside the scope,
        // and only then does the one deliberate landing run. If the flow came
        // through a door (menu, rescue button), that door's own end request
        // simply no-ops after this one wins — or vice versa; the finish runs
        // once either way.
        EndConnectFlowQuiet("power-on complete");
    }

    /// <summary>The connected sign, a second from now; asked again then whether that radio is still the one here and connected (#1619).</summary>
    private System.Threading.Tasks.Task PlayConnectedSignSoon(FlexBase rig) => System.Threading.Tasks.Task.Run(async () =>
    {
        await System.Threading.Tasks.Task.Delay(1000);
        if (!ReferenceEquals(RigControl, rig) || !rig.IsConnected) return;
        var bt = Radios.ScreenReaderOutput.PlayCwBT;
        if (bt != null) await bt.Invoke();
    });

    /// <summary>The radio that fell between its arrival and the offer to put back what a listen-back left: offered when it is back.</summary>
    private FlexBase? _recoveryOfferOwedTo;

    /// <summary>For tests: in place of the offer, which opens a window.</summary>
    private Func<FlexBase, System.Threading.Tasks.Task>? _offerRecovery = null;

    /// <summary>Offer it once the window is free, if that radio is still the one here and connected then (#1619).</summary>
    private void OfferRecoverySoon(FlexBase rig) => Dispatcher.BeginInvoke(new Action(async () =>
    {
        if (!ReferenceEquals(RigControl, rig)) return;
        if (!rig.IsConnected)
        {
            RadioFellFromHome(rig);
            _recoveryOfferOwedTo = rig;
            return;
        }
        await (_offerRecovery ?? Dialogs.ListenbackRecoveryPrompt.OfferOnConnectAsync)(rig);
    }));

    /// <summary>The radio whose first power-on came after its connection had fallen, and which has had none of <see cref="RadioArrived"/> yet.</summary>
    private FlexBase? _connectOwedTo;

    /// <summary>
    /// What a radio's arrival does beyond setting Home up: the offer to put back
    /// what a listen-back left, the connect tone, and the settings this radio
    /// has for a connect. On a session's first power-on only. A radio whose
    /// connection has already fallen, whether Home has heard of it yet or not,
    /// has not arrived: all of it waits for <see cref="FallenRadioBack"/>.
    /// </summary>
    /// <param name="wasOff">The power was off until now: a repeated power-on notice arrives nothing.</param>
    private void RadioArrived(bool wasOff)
    {
        if (wasOff) _connectOwedTo = _recoveryOfferOwedTo = null;
        if (wasOff && RigControl is { IsConnected: false } fallen)
        {
            // Its own notice of the fall may still be on its way here, and the
            // radio be back before it comes: Home marks the fall now.
            RadioFellFromHome(fallen);
            _connectOwedTo = fallen;
            Tracing.TraceLine("MainWindow PowerNowOn: the connection had already fallen; the connect tone and the radio's connect settings wait for it to come back", TraceLevel.Info);
            return;
        }

        if (wasOff && RigControl is { } arrived) OfferRecoverySoon(arrived);

        // Signature connect double-beep — every successful connect path
        // (picker local, picker remote, auto-connect, reconnect) converges on
        // this power transition, so this is the one hook that covers them all
        // (QB Track A stretch, 2026-08-07). Guarded on the off→on transition
        // so a re-raised power event can't double-fire it: PowerNowOn's wasOff,
        // captured there before anything could disturb the flag.
        //
        // MOVED below the audio-config block on purpose (Sprint 42 Track D,
        // #395). It used to fire ~65 lines EARLIER, and a few milliseconds
        // after it started, CurrentAudioConfig.Apply() above called
        // EarconPlayer.SetAlertDevice — which stops, disposes and recreates
        // the alert channel's output device even when the device number is
        // unchanged. The 200 ms tone was being torn down mid-play by our own
        // connect path, and how much of it survived depended on how much the
        // doomed device had prefetched — which is exactly why Noel heard a
        // different fragment every connect (#395: "a double beep, then one
        // high beep"). From here the tone starts on a device nothing later in
        // this method touches, and with the operator's per-radio earcon
        // config already applied instead of the previous session's.
        //
        // The tone gets its OWN transition test, deliberately separate from
        // the policy block below (#369, Noel's question at the bench: the tone
        // is feedback about a CONNECTION EVENT and plays through the earcon
        // device; the policies are per-radio state application). The condition
        // is the same today, and that is fine — what must never happen again
        // is the cheap, audible, harmless sound being hostage to the guard of
        // the expensive silent ones, so that when a guard goes wrong the only
        // audible symptom disappears with it.
        if (wasOff)
        {
            try { EarconPlayer.ConnectSuccessTone(); }
            catch (Exception ex)
            {
                Tracing.TraceLine($"PowerNowOn: connect earcon failed: {ex.Message}", TraceLevel.Warning);
            }
        }

        // Per-radio connect POLICIES, on the same off→on transition but under
        // their own test: double-applying these on a re-raised power event
        // would be a real fault, where a doubled tone is an annoyance.
        // Moved with the tone (#395) so the heard order is unchanged: tone
        // first, then "PC audio on, as you left it" — and the announcement now
        // speaks at the verbosity the config block above just loaded.
        if (wasOff)
        {
            // Per-radio PC audio on connect (Threads Track, 2026-08-12).
            // Runs AFTER FlexBase's open sequence has done its historical
            // remote auto-on, so this is policy on top, never a race.
            try { ApplyPcAudioOnConnect(); }
            catch (Exception ex)
            {
                Tracing.TraceLine($"PowerNowOn: PC audio on-connect policy failed: {ex.Message}", TraceLevel.Error);
            }

            // Per-radio REM ON queued intent (Track C, settings that stick).
            // A setting made while disconnected survives and applies here.
            try { ApplyRemOnOnConnect(); }
            catch (Exception ex)
            {
                Tracing.TraceLine($"PowerNowOn: REM ON on-connect policy failed: {ex.Message}", TraceLevel.Error);
            }
        }
    }

    /// <summary>
    /// Per-radio PC audio on connect (Threads Track, 2026-08-12). Reads the
    /// serial-keyed RadioConfig and applies its PcAudioOnConnect policy:
    /// always on, always off, or the operator's remembered last choice —
    /// remember-last being the default, with the explicit modes there
    /// because remember-last faithfully carries an accident forward (a
    /// hiccup-off would otherwise poison every later session, which for a
    /// remote-only operator means a silent radio every night).
    ///
    /// Runs AFTER FlexBase's open sequence, which already turns PC audio on
    /// for remote (WAN) connects; with no recorded choice this method
    /// changes nothing, so pre-existing configs behave exactly as before.
    /// Whatever happens is announced — a switch is never flipped silently.
    /// </summary>
    private void ApplyPcAudioOnConnect()
    {
        var rig = RigControl;
        if (rig == null) return;
        string serial = rig.SelectedRadioSerial;
        if (string.IsNullOrEmpty(serial)) return;

        var cfg = RadioConfig.LoadForRadio(serial);
        bool before = rig.PCAudio;
        bool? desired = cfg.DesiredPcAudioOnConnect;
        Tracing.TraceLine(
            $"ApplyPcAudioOnConnect: mode={cfg.PcAudioOnConnect} lastKnown={cfg.PcAudioLastStateKnown} lastOn={cfg.PcAudioLastOn} before={before}",
            TraceLevel.Info);

        if (desired == null)
        {
            // No opinion recorded: historical behaviour stands (remote
            // connects arrive here already on). Still say so when it's on —
            // audio should now be flowing, and hearing nothing after this
            // announcement is itself a useful signal.
            // Every PC-audio announcement below carries the pc-audio subject
            // (#503): "PC audio on." stays worth hearing until "off" or
            // "could not start" replaces it, whatever else interrupts. It was
            // dropped five times on 2026-09-01 against a 1.9 s word-count
            // bound, never re-spoken, on a remote connection where it is the
            // only reason the operator can hear the radio at all.
            if (before)
                NotePcAudio(Radios.Lexicon.Get("audio.pc_audio.on_home"),
                    Radios.Lexicon.Get("audio.pc_audio.on_home"), VerbosityLevel.Terse);
            return;
        }

        if (desired.Value != before) rig.PCAudio = desired.Value;
        bool actual = rig.PCAudio;

        string reason = Radios.Lexicon.Get(cfg.PcAudioOnConnect switch
        {
            PcAudioOnConnectModes.AlwaysOn => "audio.pc_audio.reason_always_on",
            PcAudioOnConnectModes.AlwaysOff => "audio.pc_audio.reason_always_off",
            _ => "audio.pc_audio.reason_as_you_left_it",
        });

        if (desired.Value && !actual)
        {
            // Wanted on, could not start (no usable sound device is the
            // usual cause). The audio path speaks its own failure detail;
            // this names the consequence.
            NotePcAudio(Radios.Lexicon.Get("audio.pc_audio.could_not_start_home"),
                Radios.Lexicon.Get("audio.pc_audio.could_not_start_home"), VerbosityLevel.Critical);
        }
        else if (actual)
        {
            NotePcAudio(
                Radios.Lexicon.Get("audio.pc_audio.on_because", ("reason", reason)),
                Radios.Lexicon.Get("audio.pc_audio.on_home"), VerbosityLevel.Terse);
        }
        else if (before)
        {
            // The policy just turned it off. Over remote that costs
            // everything, and that must never be a silent surprise.
            NotePcAudio(
                Radios.Lexicon.Get(rig.RemoteRig
                    ? "audio.pc_audio.off_because_remote"
                    : "audio.pc_audio.off_because",
                    ("reason", reason)),
                Radios.Lexicon.Get("audio.pc_audio.off_home"), VerbosityLevel.Terse);
        }
        // Off and already off: nothing flipped, nothing to hear — stay quiet.
    }

    /// <summary>
    /// Hand a PC-audio outcome to the connect briefing (#510): at connect it
    /// is one clause of the composed statement — the state without its
    /// reason, which stays in the reference — and off a connect the full
    /// sentence is spoken at once, as before. Every one keeps the pc-audio
    /// subject (#503) so "PC audio on." stays worth hearing until "off" or
    /// "could not start" replaces it, whatever else interrupts.
    /// </summary>
    private static void NotePcAudio(string full, string brief, VerbosityLevel level,
        [System.Runtime.CompilerServices.CallerFilePath] string file = "",
        [System.Runtime.CompilerServices.CallerLineNumber] int line = 0,
        [System.Runtime.CompilerServices.CallerMemberName] string member = "")
        => Radios.ConnectBriefing.Current.Note(new Radios.ConnectFact(
            Radios.ConnectFactKind.PcAudio, full, brief, level,
            Radios.Speech.SpeechSubject.PcAudio, alarm: false, file, line, member));

    /// <summary>
    /// Per-radio REM ON queued intent (Track C, settings that stick). REM ON
    /// is radio-persistent state that can only be written with the radio
    /// connected — which is exactly when a remote-base owner is NOT thinking
    /// about it. The Radios tab stores the intent with no radio present;
    /// this applies it on the same off→on transition as the PC audio policy.
    /// Idempotent: re-asserting the persisted value on every connect is
    /// harmless and self-healing. Announces only when it actually changed
    /// something — a no-op every session would be noise.
    /// </summary>
    private void ApplyRemOnOnConnect()
    {
        var rig = RigControl;
        if (rig == null) return;
        string serial = rig.SelectedRadioSerial;
        if (string.IsNullOrEmpty(serial)) return;

        var cfg = RadioConfig.LoadForRadio(serial);
        if (cfg.RemOnOnConnect == RemOnOnConnectModes.LeaveAlone) return;

        // The change-nothing hold outranks the queued intent (#403): both are
        // the operator's own per-radio answers, and the hold is the later,
        // sharper one. Checked here so the automatic path skips quietly — the
        // connect announcement has already said the radio is being left alone
        // — instead of reaching the rig's setter and hearing a refusal shaped
        // for a person who just pressed something.
        if (cfg.ChangeNothingOnThisRadio)
        {
            Tracing.TraceLine(
                "ApplyRemOnOnConnect: skipped — change nothing is on for this radio",
                TraceLevel.Info);
            return;
        }

        bool desired = cfg.RemOnOnConnect == RemOnOnConnectModes.TurnOn;
        bool before = rig.RemoteOnEnabled;
        Tracing.TraceLine(
            $"ApplyRemOnOnConnect: mode={cfg.RemOnOnConnect} before={before}",
            TraceLevel.Info);
        if (before == desired) return;

        rig.RemoteOnEnabled = desired;
        ScreenReaderOutput.Speak(
            Radios.Lexicon.Get(desired
                ? "connect.home.rem_on_enabled"
                : "connect.home.rem_on_disabled"),
            VerbosityLevel.Terse);
    }

    /// <summary>
    /// Internal power-off handler. Implements the full power-off sequence.
    /// </summary>
    private void PowerNowOffInternal()
    {
        Tracing.TraceLine("MainWindow PowerNowOff", TraceLevel.Info);
        // A profile import raises this on a live connection (integration fix,
        // 2026-11-06): it is not a teardown, so the connection's drop handling
        // stays wired and the teardown's key release does not run for it.
        bool importing = RigControl?.TakeImportPowerOff() == true;
        if (importing)
        {
            Tracing.TraceLine("MainWindow PowerNowOff: a profile import, not a teardown; the drop handler stays wired",
                TraceLevel.Info);
        }
        else
        {
            // Every teardown unkeys first (#596): before the handlers that would
            // have released it are gone.
            ReleaseKeyForTeardown("the radio powered off");
            Radios.ConnectBriefing.Current.RadioGone();
            UnwireDropHandler();
        }

        if (RigControl != null)
        {
            RigControl.TransmitChange -= TransmitChangeHandler;
            RigControl.TransmitChange -= TuneReminderTransmitEdge;
            RigControl.TuneCarrierFell -= TuneCarrierFellHandler;
            RigControl.TuneKeyStrandedBegan -= TuneKeyStrandedHandler;   // #1452
            RigControl.TuneKeyStrandedEnded -= TuneKeyStrandedEndedHandler;   // #1452 repair round 2
            RigControl.TuneKeyStrandedUnkeying -= TuneKeyStrandedUnkeyingHandler;   // #1452 J1, repair round 6
            RigControl.TuneKeyStrandedUnkeyed -= TuneKeyStrandedUnkeyedHandler;   // #1452 J1, repair round 6
            RigControl.FlexAntTunerStartStop -= FlexAntTuneStartStopHandler;
            RigControl.ConnectedEvent -= ConnectedEventHandler;
        }

        TuneAnswers.Ended("the radio powered off");   // #1127, repair round 2
        EndTuneAnswer("the radio powered off");
        StopStrandedTuneNotice("the radio powered off");   // #1452 repair round 3

        _radioPowerOn = false;

        // Dispose PTT safety controller (Sprint 15) — stops TX if active
        _pttController?.Dispose();
        _pttController = null;
        _pttControllerRig = null;   // #901 repair 1: no strong reference to a rig torn down

        // A deferred PTT release (#216) has nothing left to release; the hold
        // filter keeps its learned state — that describes the screen reader,
        // which survives the radio. The helper Escape uses when no key is held
        // (#778c round two), so the repeat guard and the door go with it.
        ResetPttInput();

        // Stop the Audio Workshop's poll timer (and any Audio Check session) —
        // the workshop singleton outlives the radio, and its 2 Hz tick raced
        // this teardown nulling theRadio (2026-08-07 app-close crash).
        Dialogs.AudioWorkshopDialog.NotifyRigGone();
        // And Check your audio (#835), which outlives the radio the same way
        // and runs its own poll.
        Dialogs.CheckYourAudioDialog.NotifyRigGone();

        // Detach screen fields panel (Sprint 14)
        FieldsPanel.Detach();
        _noise?.Detach();

        // Sprint 28 Phase 3.6 — unsubscribe from mode changes to avoid leaking
        // handler references across radio reconnects.
        if (RigControl != null)
        {
            RigControl.ModeChanged -= OnRadioModeChanged;
        }

        // #564: say what is known about why, not "power off" for every cause.
        var powerOffCause = _powerOffCauses.Take(RigControl, importing);
        Tracing.TraceLine("MainWindow PowerNowOff: cause " + powerOffCause, TraceLevel.Info);
        if (!_isClosing)
        {
            FreqOut.Clear();
            WriteStatus("Power", Radios.PowerOffStatus.PowerField(powerOffCause));
            EnableDisableWindowControls(false);
            StatusText.Text = Radios.PowerOffStatus.StatusText(powerOffCause);
        }
    }

    // ── Panadapter Braille Display — Sprint 12 Phase 12.10 ──────

    /// <summary>
    /// Wire the panadapter braille display callback from WpfFilterAdapter.
    /// Called during PowerNowOn after the radio and filter adapter are set up.
    /// </summary>
    private void WirePanDisplay()
    {
        if (RigControl?.FilterControl is not WpfFilterAdapter adapter) return;

        // Wire pan display callback — updates PanDisplayBox with braille text
        adapter.PanDisplayCallback = (line, pos) =>
        {
            if (_isClosing) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (_isClosing) return;
                PanDisplayBox.Text = line;
                // Only snap the caret to current-freq position when the user
                // is NOT focused here — while focused, the user owns the caret
                // and pan refreshes must not move it out from under them.
                // Combined with the focus-transition guard in PanNavTimer_Tick,
                // this keeps the radio from drifting on passive pan updates.
                if (!PanDisplayBox.IsKeyboardFocused && pos >= 0 && pos < line.Length)
                    PanDisplayBox.SelectionStart = pos;

                // Respect user's Show-panadapter preference. When hidden, the callback
                // still refreshes the backing Text (harmless on a Collapsed control) so
                // re-enabling is instant — but we skip auto-showing the panel and
                // suppress the braille push so we don't spam a braille display the user
                // isn't looking at.
                bool showPan = PanadapterShown(RadioIsOnHome, CurrentAudioConfig?.ShowPanadapter);
                if (showPan && PanadapterPanel.Visibility != Visibility.Visible)
                    PanadapterPanel.Visibility = Visibility.Visible;

                // Send to braille display if available and panadapter is shown
                if (showPan && Radios.ScreenReaderOutput.HasBraille)
                    Radios.ScreenReaderOutput.Braille(line);
            });
        };

        // Wire segment display callback for low/high frequency labels
        if (adapter.PanManager != null)
        {
            adapter.PanManager.SegmentDisplayCallback = (lowText, highText) =>
            {
                if (_isClosing) return;
                Dispatcher.BeginInvoke(() =>
                {
                    PanLowFreq.Text = lowText;
                    PanHighFreq.Text = highText;
                });
            };
        }

        Tracing.TraceLine("WirePanDisplay: callbacks connected", TraceLevel.Info);
    }

    /// <summary>
    /// Timer for pan navigation — tunes the radio to the frequency under the
    /// cursor when the user moves the caret with Left/Right. Only fires a
    /// tune when the cursor has actually moved since focus entered — prevents
    /// Tab/Shift+Tab focus transitions from mutating radio state (the caret
    /// is sticky across focus changes and without this guard a focus event
    /// alone would make the radio jump to wherever the caret happened to be).
    /// </summary>
    private System.Windows.Threading.DispatcherTimer? _panNavTimer;
    private int _panNavLastCursorPos = -1;

    private void PanDisplayBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (RigControl?.FilterControl is not WpfFilterAdapter adapter) return;
        if (adapter.PanManager == null) return;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        switch (key)
        {
            case Key.PageUp:
            case Key.PageDown:
                adapter.PanManager.checkForRangeJump(
                    key == Key.PageUp ? (int)System.Windows.Forms.Keys.PageUp
                                      : (int)System.Windows.Forms.Keys.PageDown);
                e.Handled = true;
                break;
            case Key.Left:
            case Key.Right:
                // Allow normal cursor movement, then tune after a brief pause
                // The pan nav timer handles tuning to frequency under cursor
                break;
        }
    }

    private void PanDisplayBox_GotFocus(object sender, RoutedEventArgs e)
    {
        // Seed the move-detection baseline with the current caret position so
        // the first timer tick doesn't interpret "focus entered" as "user
        // moved cursor" — without this, Tab-in would fire gotoFreq on the
        // stale SelectionStart and jerk the radio to wherever the caret was
        // last left (sometimes hundreds of kHz from the actual slice freq).
        _panNavLastCursorPos = PanDisplayBox.SelectionStart;

        if (_panNavTimer == null)
        {
            _panNavTimer = new System.Windows.Threading.DispatcherTimer();
            _panNavTimer.Interval = TimeSpan.FromMilliseconds(200);
            _panNavTimer.Tick += PanNavTimer_Tick;
        }
        _panNavTimer.Start();
    }

    private void PanDisplayBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _panNavTimer?.Stop();
        _panNavLastCursorPos = -1;
    }

    private void PanNavTimer_Tick(object? sender, EventArgs e)
    {
        if (RigControl?.FilterControl is not WpfFilterAdapter adapter) return;
        if (adapter.PanManager?.CurrentPanData == null) return;

        int cursorPos = PanDisplayBox.SelectionStart;
        // Only tune when the cursor has actually moved. Focus alone should
        // never cause a frequency change — see field doc comment above.
        if (cursorPos == _panNavLastCursorPos) return;
        _panNavLastCursorPos = cursorPos;

        var panData = adapter.PanManager.CurrentPanData;
        if (cursorPos >= 0 && cursorPos < panData.frequencies.Length)
        {
            double freq = panData.frequencies[cursorPos];
            if (freq > 0)
                adapter.PanManager.gotoFreq(freq);
        }
    }

    // ── Helpers ──────────────────────────────────────

    /// <summary>
    /// Thread-safe button text update. Replaces Form1.setButtonText().
    /// </summary>
    private void SetButtonText(Button button, string text)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => SetButtonText(button, text));
            return;
        }

        button.Content = text;
        System.Windows.Automation.AutomationProperties.SetName(button, text);
    }

    /// <summary>
    /// Toggle transmit state. Routes through PTT safety controller when available.
    /// Replaces Form1.toggleTransmit().
    /// </summary>
    private void ToggleTransmit()
    {
        // The Transmit button's Space clicks on release, so a held Space under
        // a reader that sends pairs clicks once a pair: a key held through a
        // dropped connection toggles nothing (#596, Codex's check, B3).
        if (ToggleHeldThroughDrop()) return;
        if (!_radioPowerOn || RigControl == null || NothingToKeyAfterDrop)
        {
            Tracing.TraceLine("toggleTransmit: no power", TraceLevel.Error);
            return;
        }

        if (_pttController != null)
        {
            // Route through PTT safety controller for timeout/warning tracking
            _pttController.ToggleLock();
            // A click is a press and its release: its stream may go on (#596 N2).
            _lockStreamUpMs = Environment.TickCount64;
        }
        else
        {
            // Fallback — direct TX toggle (no safety controller)
            Tracing.TraceLine($"toggling transmit: {RigControl.Transmit}", TraceLevel.Info);
            if (!RigControl.Transmit && ZeroPowerDoors.RefuseTransmitPress(RigControl, "the transmit toggle")) return;
            RigControl.Transmit = !RigControl.Transmit;
        }
    }

    /// <summary>
    /// Show the WPF MemoriesDialog with delegates wired to the current radio.
    /// Sprint 11 Phase 11.7: Replaces FlexMemories.ShowDialog() call in KeyCommands.
    /// </summary>
    private void ShowMemoriesDialog()
    {
        if (RigControl?.RigFields?.Memories == null) return;

        var memories = RigControl.RigFields.Memories;
        var dialog = new Dialogs.MemoriesDialog();

        // Wire sorted memory list
        dialog.GetSortedMemories = () =>
        {
            // Re-sort first: a rename or a group change moves a memory, and
            // the manager's list is a snapshot (Sprint 48 Track D, #700).
            memories.Refresh();
            var items = new List<Dialogs.MemoriesDialog.MemoryDisplayItem>();
            foreach (var mem in memories.SortedMemories)
            {
                var m = mem.Value;
                string name = string.IsNullOrEmpty(m.Name) ? m.Freq.ToString("F6") : m.Name;
                string group = string.IsNullOrEmpty(m.Group) ? "" : m.Group + '.';
                items.Add(new Dialogs.MemoriesDialog.MemoryDisplayItem
                {
                    FullName = group + name,
                    MemoryRef = m
                });
            }
            return items;
        };

        // Wire select memory (tune to it)
        dialog.SelectMemory = (memRef) =>
        {
            if (memRef is Flex.Smoothlake.FlexLib.Memory mem)
            {
                // A recall can move the transmit slice to another band, so it is
                // refused while an Audio Check holds the transmitter (#1444,
                // repair round nine), before any landing is promised.
                if (ZeroPowerDoors.RefuseBandChangeWhileCheckHolds(RigControl, "memory recall")) return;
                // The landing after this window closes says what was asked for,
                // not what the radio reports before it has answered (#1131).
                // The recall is bound to THIS action (Sprint 49 Track N2 repair
                // 2, Codex's R1): its "before" is the radio's reading now, ahead
                // of the request, never whatever the radio reports when the
                // deferred landing runs.
                _pendingRecall = null;
                var rig = RigControl;
                var before = rig == null ? null : Radios.RadioStatusBuilder.BuildDetailedStatus(rig);
                long at = Environment.TickCount64;
                // A memory carries its mode: a mode request like any other (#1117).
                // The radio write stays here, at the operator's action.
                // #1288 (decision 5): recall, then the memory's own transmit offset.
                // Only a recall really handed to the radio is promised a landing
                // (#1444, repair round fourteen): one refused at its bytes never
                // went, and nothing may be said of where it would have landed.
                bool sent = true;
                AskRadioForMode(() =>
                {
                    if (RigControl != null) sent = RigControl.RecallMemory(mem);
                    else mem.Select();
                });
                // Its marks are taken after its own request, so the mode choice
                // that request counted is the recall's own, and anything later
                // is somebody else's.
                if (before != null && sent)
                    _pendingRecall = new Radios.PendingRecall((ulong)Math.Round(mem.Freq * 1e6), mem.Mode ?? "", before, at, RecallMarksNow());
            }
        };

        // Wire per-memory property getters
        dialog.FormatFrequency = (memRef) =>
        {
            if (memRef is Flex.Smoothlake.FlexLib.Memory mem && OpenParms?.FormatFreq != null)
                return OpenParms.FormatFreq((ulong)(mem.Freq * 1e6));
            return "";
        };

        dialog.GetMode = (memRef) =>
            memRef is Flex.Smoothlake.FlexLib.Memory mem ? mem.Mode ?? "" : "";

        dialog.GetName = (memRef) =>
            memRef is Flex.Smoothlake.FlexLib.Memory mem ? mem.Name ?? "" : "";

        dialog.GetOwner = (memRef) =>
            memRef is Flex.Smoothlake.FlexLib.Memory mem ? mem.Owner ?? "" : "";

        dialog.GetGroup = (memRef) =>
            memRef is Flex.Smoothlake.FlexLib.Memory mem ? mem.Group ?? "" : "";

        dialog.GetFilterLow = (memRef) =>
            memRef is Flex.Smoothlake.FlexLib.Memory mem ? mem.RXFilterLow : 0;

        dialog.GetFilterHigh = (memRef) =>
            memRef is Flex.Smoothlake.FlexLib.Memory mem ? mem.RXFilterHigh : 0;

        // Mode list from rig caps
        dialog.ModeList = new List<string>(RigCaps.ModeTable);

        // Everything from here to ShowDialog was missing until Sprint 48 Track D
        // (#700). This construction site wired ten getters and not one mutator,
        // so the dialog listed memories correctly and every Add, Delete, rename
        // and edit silently did nothing - the null-conditional invoke swallowed
        // the call, exactly #109's shape. The FM getters were missing too, so
        // tone, squelch and offset read as zero and blank, and the three FM
        // combo lists were never filled.
        string toneOff = Lexicon.Get("settings.memory.tone_mode_off");
        string toneCtcss = Lexicon.Get("settings.memory.tone_mode_ctcss");
        string offsetMinus = Lexicon.Get("settings.memory.offset_minus");
        string offsetSimplex = Lexicon.Get("settings.memory.offset_simplex");
        string offsetPlus = Lexicon.Get("settings.memory.offset_plus");
        var invariant = System.Globalization.CultureInfo.InvariantCulture;

        dialog.ToneModeList = new List<string> { toneOff, toneCtcss };
        dialog.ToneFrequencyList = (RigControl.ToneFrequencyTable ?? Array.Empty<float>())
            .Select(f => f.ToString("0.0", invariant)).ToList();
        dialog.OffsetDirectionList = new List<string> { offsetMinus, offsetSimplex, offsetPlus };

        dialog.GetToneMode = memRef =>
            memRef is Flex.Smoothlake.FlexLib.Memory mem && mem.ToneMode == Flex.Smoothlake.FlexLib.FMToneMode.CTCSS_TX
                ? toneCtcss : toneOff;
        dialog.GetToneFrequency = memRef =>
        {
            // The radio reports the tone as text; normalise it to the list's
            // "88.5" form so the combo can select it.
            if (memRef is not Flex.Smoothlake.FlexLib.Memory mem || string.IsNullOrEmpty(mem.ToneValue)) return "";
            return float.TryParse(mem.ToneValue, System.Globalization.NumberStyles.Float, invariant, out float tone)
                ? tone.ToString("0.0", invariant) : mem.ToneValue;
        };
        dialog.GetSquelchOn = memRef => memRef is Flex.Smoothlake.FlexLib.Memory mem && mem.SquelchOn;
        dialog.GetSquelchLevel = memRef => memRef is Flex.Smoothlake.FlexLib.Memory mem ? mem.SquelchLevel : 0;
        dialog.GetOffsetDirection = memRef =>
            memRef is Flex.Smoothlake.FlexLib.Memory mem
                ? mem.OffsetDirection switch
                {
                    Flex.Smoothlake.FlexLib.FMTXOffsetDirection.Down => offsetMinus,
                    Flex.Smoothlake.FlexLib.FMTXOffsetDirection.Up => offsetPlus,
                    _ => offsetSimplex,
                }
                : offsetSimplex;
        // FlexLib keeps the repeater offset in megahertz; the dialog edits kilohertz.
        dialog.GetOffsetKHz = memRef =>
            memRef is Flex.Smoothlake.FlexLib.Memory mem ? (int)Math.Round(mem.RepeaterOffset * 1000.0) : 0;

        dialog.SetFrequencyFromText = (memRef, text) =>
        {
            if (memRef is not Flex.Smoothlake.FlexLib.Memory mem) return;
            if (Radios.ChainChecks.StationConditions.TryParse(text, out ulong hz) && hz > 0)
            {
                mem.Freq = hz / 1_000_000.0;
                return;
            }
            // The dialog has no error surface of its own, and a rejected edit
            // that leaves the old value standing is silent to a blind operator.
            ScreenReaderOutput.Speak(Lexicon.Get("settings.memory.frequency_rejected"),
                Radios.Speech.SpeechIntent.Queue, VerbosityLevel.Critical, subject: Radios.Speech.SpeechSubject.MemoryEdit);
        };
        dialog.SetMode = (memRef, mode) => { if (memRef is Flex.Smoothlake.FlexLib.Memory mem) mem.Mode = mode; };
        dialog.SetFilterLow = (memRef, v) => { if (memRef is Flex.Smoothlake.FlexLib.Memory mem) mem.RXFilterLow = v; };
        dialog.SetFilterHigh = (memRef, v) => { if (memRef is Flex.Smoothlake.FlexLib.Memory mem) mem.RXFilterHigh = v; };
        dialog.SetToneMode = (memRef, v) =>
        {
            if (memRef is Flex.Smoothlake.FlexLib.Memory mem)
                mem.ToneMode = v == toneCtcss ? Flex.Smoothlake.FlexLib.FMToneMode.CTCSS_TX : Flex.Smoothlake.FlexLib.FMToneMode.Off;
        };
        dialog.SetToneFrequency = (memRef, v) => { if (memRef is Flex.Smoothlake.FlexLib.Memory mem) mem.ToneValue = v; };
        dialog.SetSquelchOn = (memRef, v) => { if (memRef is Flex.Smoothlake.FlexLib.Memory mem) mem.SquelchOn = v; };
        dialog.SetSquelchLevel = (memRef, v) => { if (memRef is Flex.Smoothlake.FlexLib.Memory mem) mem.SquelchLevel = v; };
        dialog.SetOffsetDirection = (memRef, v) =>
        {
            if (memRef is not Flex.Smoothlake.FlexLib.Memory mem) return;
            mem.OffsetDirection = v == offsetMinus ? Flex.Smoothlake.FlexLib.FMTXOffsetDirection.Down
                                : v == offsetPlus ? Flex.Smoothlake.FlexLib.FMTXOffsetDirection.Up
                                : Flex.Smoothlake.FlexLib.FMTXOffsetDirection.Simplex;
        };
        dialog.SetOffsetKHz = (memRef, khz) => { if (memRef is Flex.Smoothlake.FlexLib.Memory mem) mem.RepeaterOffset = khz / 1000.0; };
        dialog.SetName = (memRef, v) => { if (memRef is Flex.Smoothlake.FlexLib.Memory mem) mem.Name = v; };
        dialog.SetOwner = (memRef, v) => { if (memRef is Flex.Smoothlake.FlexLib.Memory mem) mem.Owner = v; };
        dialog.SetGroup = (memRef, v) => { if (memRef is Flex.Smoothlake.FlexLib.Memory mem) mem.Group = v; };
        dialog.IsDuplicateName = (memRef, name) =>
        {
            if (memRef is not Flex.Smoothlake.FlexLib.Memory mem) return false;
            foreach (var el in memories.SortedMemories)
            {
                var other = el.Value;
                if (ReferenceEquals(other, mem)) continue;
                if (string.Equals(other.Name, name, StringComparison.Ordinal)
                    && string.Equals(other.Group ?? "", mem.Group ?? "", StringComparison.Ordinal))
                    return true;
            }
            return false;
        };
        dialog.AddMemory = () =>
        {
            var rig = RigControl;
            if (rig == null) return null;
            // Seeded with where the operator is, which is what a new memory is for.
            var added = memories.AddMemory(rig.RXFrequency / 1_000_000.0, rig.Mode ?? "", 2000);
            if (added == null)
            {
                ScreenReaderOutput.Speak(Lexicon.Get("settings.memory.add_failed"),
                    Radios.Speech.SpeechIntent.Queue, VerbosityLevel.Critical, subject: Radios.Speech.SpeechSubject.MemoryEdit);
                return null;
            }
            string addedName = string.IsNullOrEmpty(added.Name) ? added.Freq.ToString("F6") : added.Name;
            string addedGroup = string.IsNullOrEmpty(added.Group) ? "" : added.Group + '.';
            return new Dialogs.MemoriesDialog.MemoryDisplayItem { FullName = addedGroup + addedName, MemoryRef = added };
        };
        dialog.RemoveMemory = memRef =>
        {
            if (memRef is Flex.Smoothlake.FlexLib.Memory mem) memories.RemoveMemory(mem, 2000);
        };

        // Show the dialog (owner set by JJFlexDialog base class)
        dialog.ShowDialog();

        // If user selected a memory via Enter key, go home
        if (dialog.ShowFreq)
        {
            gotoHome();
        }
    }

    /// <summary>
    /// Show the WPF TXControlsDialog with delegates wired to the current radio.
    /// Sprint 33 Track J (#109): the Sprint 9 Track B dialog was complete, and
    /// FlexBase.ShowTXControlsDialog was declared and invoked from globals.vb,
    /// but nothing ever assigned it. The null-conditional call meant the TX
    /// Controls door did nothing at all — no window, no speech, nothing for a
    /// screen reader to report. Exactly the ShowRadioInfoDialog bug below.
    /// The WinForms original (Radios\TXControls.cs) was deleted when this
    /// replaced it, so this was the only remaining route to these settings.
    /// Wired in OnRadioStarted alongside the other two.
    /// </summary>
    private void ShowTXControlsDialog()
    {
        var rig = RigControl;
        if (rig == null)
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.home.no_radio_sentence"),
                Radios.VerbosityLevel.Critical, true);
            return;
        }

        var dialog = new Dialogs.TXControlsDialog();

        // Each setter answers whether the radio took the write: false when
        // the change-nothing hold refused it (already spoken), so the dialog
        // puts the control back and plays no success tone (#477).
        // TX request inputs
        dialog.GetTXReqRCAEnabled = () => rig.TXReqRCAEnabled;
        dialog.SetTXReqRCAEnabled = v => rig.SetTXReqRCAEnabled(v);
        dialog.GetTXReqRCAPolarity = () => rig.TXReqRCAPolarity;
        dialog.SetTXReqRCAPolarity = v => rig.SetTXReqRCAPolarity(v);
        dialog.GetTXReqACCEnabled = () => rig.TXReqACCEnabled;
        dialog.SetTXReqACCEnabled = v => rig.SetTXReqACCEnabled(v);
        dialog.GetTXReqACCPolarity = () => rig.TXReqACCPolarity;
        dialog.SetTXReqACCPolarity = v => rig.SetTXReqACCPolarity(v);

        // TX outputs, enable plus delay
        dialog.GetTX1Enabled = () => rig.TX1Enabled;
        dialog.SetTX1Enabled = v => rig.SetTX1Enabled(v);
        dialog.GetTX1Delay = () => rig.TX1Delay;
        dialog.SetTX1Delay = v => rig.SetTX1Delay(v);

        dialog.GetTX2Enabled = () => rig.TX2Enabled;
        dialog.SetTX2Enabled = v => rig.SetTX2Enabled(v);
        dialog.GetTX2Delay = () => rig.TX2Delay;
        dialog.SetTX2Delay = v => rig.SetTX2Delay(v);

        dialog.GetTX3Enabled = () => rig.TX3Enabled;
        dialog.SetTX3Enabled = v => rig.SetTX3Enabled(v);
        dialog.GetTX3Delay = () => rig.TX3Delay;
        dialog.SetTX3Delay = v => rig.SetTX3Delay(v);

        dialog.GetTXACCEnabled = () => rig.TXACCEnabled;
        dialog.SetTXACCEnabled = v => rig.SetTXACCEnabled(v);
        dialog.GetTXACCDelay = () => rig.TXACCDelay;
        dialog.SetTXACCDelay = v => rig.SetTXACCDelay(v);

        // Hardware ALC and remote-on
        dialog.GetHWAlcEnabled = () => rig.HWAlcEnabled;
        dialog.SetHWAlcEnabled = v => rig.SetHWAlcEnabled(v);
        dialog.GetRemoteOnEnabled = () => rig.RemoteOnEnabled;
        dialog.SetRemoteOnEnabled = v => rig.SetRemoteOnEnabled(v);

        dialog.ShowDialog();
    }

    /// <summary>
    /// Show the ATU Memories dialog wired to the current radio.
    /// Sprint 48 Track D (#700's neighbour, #110): FlexBase.ShowATUMemoriesDialog
    /// was declared in Sprint 10, invoked by AntennaTunerMemories from both the
    /// ATU Memories command and (now) the menu item, and assigned by nothing -
    /// so on a radio WITH tuner memories the command did nothing at all, while
    /// a radio without them said "not supported". The fourth door of the
    /// ShowMemoriesDialog / ShowRadioInfoDialog / ShowTXControlsDialog shape.
    /// Wired in OnRadioStarted alongside the other three.
    /// </summary>
    private void ShowATUMemoriesDialog()
    {
        var rig = RigControl;
        if (rig == null)
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.home.no_radio_sentence"),
                Radios.VerbosityLevel.Critical, true);
            return;
        }

        var dialog = new Dialogs.ATUMemoriesDialog
        {
            GetEnabled = () => rig.ATUMemoriesEnabled,
            SetEnabled = v => rig.ATUMemoriesEnabled = v,
            ClearMemories = () =>
            {
                rig.ClearATUMemories();
                // The Clear button changes nothing visible, so without this a
                // blind operator cannot tell a press that worked from one that
                // did not - which is the whole class this track is about.
                Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.atu.memories_cleared"),
                    Radios.Speech.SpeechIntent.Queue, Radios.VerbosityLevel.Terse,
                    subject: Radios.Speech.SpeechSubject.AtuMemories);
            },
        };
        dialog.ShowDialog();
    }

    /// <summary>
    /// Give the logging layout's radio pane its rig.
    /// Sprint 48 Track D (#483 "also found, not fixed", #591): RadioPaneControl
    /// declared ten hooks and nothing ever assigned one, so the pane said
    /// "No radio" and "Connect a radio first" whatever the radio was doing, and
    /// Up, Down, Left, Right and Ctrl+F in it did nothing. The scan could not
    /// see it because the control's own Cleanup() sets every hook to null and
    /// `= null` read as an assignment. The lambdas read RigControl at call time
    /// rather than capturing a rig, so they stay right across a reconnect and
    /// the pane's own no-radio branch covers the gaps; nothing needs to clear
    /// them on disconnect.
    /// </summary>
    private void WireLoggingRadioPane() => WireLoggingRadioPane(LoggingRadioPane);

    /// <summary>
    /// The Logging pane, read again from the radio and the tuning steps, in
    /// Logging mode only: called by the poll (#1429, the steps 6 to 8 repair
    /// round, repair 2).
    /// </summary>
    /// <remarks>
    /// Until this round the pane read the steps only on entering Logging mode
    /// and after its own key, so a step changed in the tuning layer, or by a
    /// key in another window, went on showing the old one while the pane's
    /// chords already tuned by the new. The pane writes a box only when its
    /// text or name changed, so an unchanged tick raises nothing.
    /// </remarks>
    internal void RefreshLoggingPane()
    {
        if (ActiveUIMode != UIMode.Logging) return;
        LoggingRadioPane?.UpdateFromRadio();
    }

    /// <summary>
    /// The Band field's two doors (#1429 step 7, design 10): Up and Down step a
    /// band, Home and End go to the ends, through the band keys' own code.
    /// </summary>
    /// <remarks>
    /// The field shows the RECEIVE slice's band, so its keys move the receive
    /// slice (#1429 repair round, the entry check's blocker 2): through the
    /// shown frequency they moved the transmit slice while T showed it, and
    /// the field went on reading the receive slice's band.
    /// </remarks>
    internal static (Action<int> Step, Action<bool> ToEnd) BandFieldDoors(Func<FreqOutHandlers?> handlers) =>
        (direction => handlers()?.BandNavigate(direction, FlexBase.TuneTarget.Receive),
         highest => handlers()?.BandToEnd(highest, FlexBase.TuneTarget.Receive));

    /// <summary>The wiring of <see cref="WireLoggingRadioPane()"/>, on a pane the caller names.</summary>
    internal void WireLoggingRadioPane(RadioPaneControl pane)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;

        pane.IsRadioPowered = () => RigControl is { IsConnected: true } rig && rig.Power;
        pane.GetRXFrequency = () => RigControl?.RXFrequency ?? 0UL;
        pane.GetTXFrequency = () => RigControl?.TXFrequency ?? 0UL;
        pane.GetMode = () => RigControl?.ReceiveSliceMode;
        pane.GetBandName = hz => HamBands.Bands.Query(hz)?.Name;
        pane.FormatFrequency = hz =>
            OpenParms?.FormatFreq?.Invoke(hz) ?? (hz / 1_000_000.0).ToString("F6", invariant);
        // One tuning model (#1429 step 6, design 11): the pane tunes with the
        // two chords through the one Home tuning path, and Ctrl+F opens the
        // Ctrl+F box itself, which reads through the one reader and waits for
        // the radio's answer. Until step 6 the pane wrote the radio's
        // frequency directly, from a private step list and its own box, and
        // said "Frequency set" before the radio had answered.
        // The pane shows the RECEIVE frequency, and its tuning chords move it
        // (#1429 repair round, the entry check's blocker 1): through the shown
        // frequency they moved the transmit slice while T showed it, as the
        // pane's own setters, which wrote the receive slice, never did.
        pane.TuneByStep = (coarse, direction) => FreqHandlers?.TuneByStep(coarse, direction, FlexBase.TuneTarget.Receive);
        pane.EnterFrequency = () => KeyCommandsRef?.Context.WriteFreq();
        pane.DescribeTuningSteps = () => FreqHandlers?.DescribeTuningSteps();
    }

    /// <summary>
    /// Show the WPF RadioInfoDialog with callbacks wired to the current radio.
    /// QB Track L (2026-08-07): the Sprint 11 dialog existed but
    /// FlexBase.ShowRadioInfoDialog was never assigned app-side, so the
    /// Operations menu's Feature Availability door silently did nothing.
    /// Wired in OnRadioStarted alongside ShowMemoriesDialog.
    /// </summary>
    private void ShowRadioInfoDialog(int tabIndex)
    {
        var rig = RigControl;
        if (rig == null)
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.home.no_radio_sentence"),
                Radios.VerbosityLevel.Critical, true);
            return;
        }

        var callbacks = new Dialogs.RadioInfoCallbacks
        {
            GetModel = () => rig.RadioModel,
            GetVersion = () => rig.RadioFirmwareVersion,
            GetSerial = () => rig.ConnectedSerial ?? "",
            GetCallsign = () => rig.RadioCallsign,
            SetCallsign = call => rig.RadioCallsign = call,
            GetNickname = () => rig.RadioNickname,
            // RenameRadio is the full rename path — persists radio-side and
            // refreshes the roster/auto-connect display names.
            SetNickname = name => rig.RenameRadio(name),
            GetIPAddress = () => rig.CurrentRadioIP?.ToString() ?? "",
            GetDisplayModes = () =>
            {
                var items = new List<Dialogs.DisplayModeItem>();
                foreach (var name in rig.FrontPanelDisplayModes)
                    items.Add(new Dialogs.DisplayModeItem { DisplayText = name, Value = name });
                return items;
            },
            GetCurrentDisplayMode = () => rig.FrontPanelDisplayMode,
            SetDisplayMode = mode => rig.FrontPanelDisplayMode = mode?.ToString() ?? "",
            // The computer's engines follow the radio's rows (Sprint 49 Track E,
            // E12): Radios cannot see the catalog, so the app appends them.
            GetFeatureAvailabilityText = () => rig.BuildFeatureAvailabilityText() + Environment.NewLine
                + string.Join(Environment.NewLine, Noise.ComputerAvailabilityLines()),
            RefreshLicense = () => rig.RefreshLicenseState(),
        };

        var tab = tabIndex == (int)Dialogs.RadioInfoTab.FeatureAvailability
            ? Dialogs.RadioInfoTab.FeatureAvailability
            : Dialogs.RadioInfoTab.General;
        var dialog = new Dialogs.RadioInfoDialog(callbacks, tab);
        dialog.ShowDialog();
    }

    /// <summary>
    /// The coarse-and-fine step picker (#302), opened with S from the
    /// Frequency field in Modern tuning.
    /// </summary>
    /// <remarks>
    /// Applies through <c>FreqOutHandlers.ApplyStepSizes</c>, the one place
    /// the two step sizes change, and speaks both on the way out so the
    /// operator hears the result without pressing Shift+S to check.
    /// </remarks>
    public void ShowTuningStepsDialog()
    {
        if (_freqOutHandlers == null) return;

        var dialog = new Dialogs.TuningStepsDialog(
            _freqOutHandlers.CoarseTuneStep, _freqOutHandlers.FineTuneStep);

        if (dialog.ShowDialog() != true) return;

        // The lists first (#346 part two): they become the operator's, which
        // Radios.TuningSteps reads at once, so the ladder keys and Settings
        // follow before the steps are applied. Kept with the steps' own
        // debounce; said if there is no operator to keep them on.
        if (dialog.StepListsChanged
            && StepMemory?.NoteLists(dialog.CoarseStepListHz, dialog.FineStepListHz) != true)
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("settings.tuning.steps_list_not_kept"),
                Radios.Speech.SpeechIntent.Queue, VerbosityLevel.Terse,
                subject: Radios.Speech.SpeechSubject.TuningStepListEdit);
        }
        _freqOutHandlers.ApplyStepSizes(dialog.CoarseStepHz, dialog.FineStepHz, speak: true);
    }

    #endregion

    #region Radio Control Button Handlers — Phase 8.2

    /// <summary>
    /// Antenna Tune button: the tune doors' one rule (<see cref="TuneDoorPress"/>).
    /// </summary>
    private void AntennaTuneButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_radioPowerOn || RigControl == null)
        {
            Tracing.TraceLine("antennaTune: no power", TraceLevel.Error);
            return;
        }
        TuneDoorPress();
    }

    /// <summary>
    /// The Tune button and the action toolbar's ATU Tune (#1144): the tune
    /// key's own press, <see cref="TunePressFor"/>, in every tuner type, so the
    /// button and Ctrl+T always do and say the same thing.
    /// </summary>
    /// <remarks>
    /// <para>Batch 14 repair round 5, from the integration pass: the doors kept
    /// a second rule for automatic type (the tuner latch toggled directly).
    /// On the 8600 its stop never ran, because the radio raises its own tune
    /// flag during an ATU cycle and every press took the tune key's path; it
    /// started a tune without the key's "ATU tuning" sentence; and with the
    /// latch set and no carrier up it stopped where Ctrl+T said no request was
    /// sent. One rule now: the press gate, a stop that is never refused and
    /// clears the latch as well as the carrier, and the key's own starts.</para>
    /// <para>The action toolbar has no caller since Sprint 28, so its half of
    /// this lives in code only.</para>
    /// </remarks>
    private void TuneDoorPress() => TunePressFor(RigControl.TuneAskedOrUp);

    /// <summary>
    /// A press that would start the tuner: an Audio Check teardown, no callsign,
    /// tune power at 0 watts (#859), or the TX band lockout (#1307; the 60 m rule
    /// is not asked for the tuner). Asked here because the tuner's setter returns
    /// nothing, so a refusal there was followed by "ATU tuning" (repair round 1 of
    /// junk box batch 31). Turning the tuner off is never refused.
    /// </summary>
    private bool TunerStartRefused() =>
        !RigControl.FlexTunerOn && ZeroPowerDoors.RefuseTunerStart(RigControl, "the antenna tuner");

    /// <summary>
    /// Show SWR/tuner status on hover.
    /// </summary>
    private void AntennaTuneButton_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_radioPowerOn)
        {
            Tracing.TraceLine("antennaTune: no power", TraceLevel.Error);
            return;
        }
        SetButtonText(AntennaTuneButton, AntennaTuneButtonText);
    }

    private void AntennaTuneButton_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_radioPowerOn) return;
        SetButtonText(AntennaTuneButton, AntennaTuneButtonText);
    }

    /// <summary>
    /// Tune toggle button — toggles TX tune carrier (Ctrl+Shift+T).
    /// </summary>
    private void TuneToggleButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_radioPowerOn || RigControl == null) return;
        ToggleTuneCarrier();
    }

    /// <summary>
    /// Toggle the tune carrier on/off with audio feedback.
    /// Called from both the UI button and the Ctrl+Shift+T hotkey.
    /// Guards against key auto-repeat producing rapid on/off/on/off chirps.
    /// </summary>
    private long _lastTuneToggleTicks;

    /// <summary>
    /// Set only while a caller that has ALREADY decided this press through the
    /// tune key's press gate (the tune key's carrier start) runs the toggle,
    /// so the one press is not gated twice.
    /// </summary>
    private bool _tunePressDecided;

    public void ToggleTuneCarrier()
    {
        if (RigControl == null) return;

        // Batch 14 repair 10 (the 8600 bench of 2026-11-19): a held
        // Ctrl+Shift+T toggled the carrier off on its first repeat, 0.52 s in,
        // and a longer hold would go on keying and unkeying the radio, because
        // this had only a 500 ms debounce. Every route in from a key or a
        // button (Ctrl+Shift+T, the Tune carrier button, the menu item) now
        // goes through the tune key's own press gate, the same one as Ctrl+T:
        // one action per press, and a held key's repeats or a reader's pairs do
        // nothing. A stop is immediate and never refused. The carrier flag is
        // read once and the decision made from it alone.
        if (!_tunePressDecided)
        {
            bool ours = RigControl.TuneAskedOrUp;
            switch ((_tuneKeyPress ??= new Radios.FreshPressGate()).Decide(TuneKeyClock(), isRepeat: _registryKeyIsRepeat, ours, () => true))
            {
                case Radios.PressAct.Stop:
                    Tracing.TraceLine("TuneToggle: our tune carrier is up or asked; the press turns it off", TraceLevel.Info);
                    TurnTuneCarrierOff();
                    return;
                case Radios.PressAct.Nothing:
                    Tracing.TraceLine("TuneToggle: more of a press already answered; nothing sent", TraceLevel.Info);
                    // The carrier button has flipped itself; it shows what is true.
                    if (TuneToggleButton != null) TuneToggleButton.IsChecked = ours;
                    return;
            }
        }

        // An Audio Check holding the transmitter is said FIRST of every
        // refusal (#1444, repair round seven), so it comes before another
        // station's tune below: the Tune press order is the check's door,
        // then J4, then zero tune power and 60 m (the merge of #1452 into
        // Sprint 49). The button goes back.
        if (ZeroPowerDoors.RefuseCheckHoldsTransmitter(RigControl, "the tune carrier"))
        {
            if (TuneToggleButton != null) TuneToggleButton.IsChecked = false;
            return;
        }

        // A press that would start a tune while another station's tune holds
        // the radio (#1455 repair round 2): refused, sending nothing, until
        // Noel rules on J4 (ZeroPowerDoors.RefuseTuneOverAnotherStationsTune
        // is the one place that decision lives). The button goes back.
        if (ZeroPowerDoors.RefuseTuneOverAnotherStationsTune(RigControl, "the tune carrier"))
        {
            if (TuneToggleButton != null) TuneToggleButton.IsChecked = false;
            return;
        }

        // A press that would START a tune on a rig whose tune power reads 0
        // watts (#859). Ahead of the debounce, which would leave a click's
        // button checked, and of everything below, so a refused press tells
        // nothing it keyed. The button has flipped itself by now, so it goes
        // back. This is not the hold: tune is not held, by ruling of 2026-10-22.
        if (!RigControl.TxTune && ZeroPowerDoors.RefuseTuneCarrierPress(RigControl, "the tune carrier"))
        {
            if (TuneToggleButton != null) TuneToggleButton.IsChecked = false;
            return;
        }

        // Debounce: ignore calls within 500ms (key auto-repeat protection)
        long now = Environment.TickCount64;
        if (now - _lastTuneToggleTicks < 500) return;
        _lastTuneToggleTicks = now;

        bool newState = !RigControl.TxTune;
        // This used to read RigControl.SWRValue right here, and the timing was
        // load-bearing: the raw meter snaps to ~1.0 the instant forward power
        // drops to zero, so a read one line later gave the idle rest value
        // rather than the tune's (Don's "SWR 1.0 to 1 every time" bug).
        //
        // #570: the latch removes the race entirely. FlexBase keeps the last
        // COHERENT COMPUTED value seen during the cycle, so there is no instant
        // to hit and nothing to snap — an idle rest reading is not coherent and
        // never entered the latch. NaN when the tune never gave us one, which
        // is spoken as "SWR not measured" rather than borrowed from a meter we
        // have measured lying (1.008 off an open port, 2026-08-22).
        float capturedSwr = newState ? float.NaN : RigControl.TuneCycleSettledComputedSwr;
        // The radio's refusal warning arrives milliseconds after this write, so
        // the notice its answer watch closes is opened before it (#1419, repair
        // round 1); the watch below only extends it.
        if (newState) RigControl.RefusalNotice.WatchOpened(Environment.TickCount64);
        // A newer Tune, counted before it is asked (#1452 repair round 9): a Stop's feedback posted before it is not its.
        if (newState) System.Threading.Interlocked.Increment(ref _tuneStartsAsked);
        RigControl.TxTune = newState;
        // A new owner for what is said about this carrier (#1127, repair round 2).
        if (newState) TuneAnswers.Started("a new tune carrier was asked for");
        // Nor is a Stop on an older stranded key still owed its feedback (#1452 repair round 8).
        System.Threading.Interlocked.Exchange(ref _stopOnAStrand, null);
        // Plumbing only (#571, Astra B6): the carrier is RF, so the transmit
        // episode hears about it and an unheard off-air sentence is withdrawn
        // rather than replayed under it. The carrier is NOT held and keys
        // exactly as before (Noel, 2026-10-22 05:42).
        _pttController?.NoteTuneCarrier(newState);
        // A carrier's stop ends any ATU episode with it (batch 14 repair round 4).
        if (!newState) _pttController?.NoteAtuTuning(false);
        TuneToggleButton.IsChecked = newState;
        if (newState)
        {
            // A plain carrier is no ATU result (batch 14 repair 2, #1144). Its
            // stop gets the same through TuneOffFeedback's end of cycle (#1193).
            ShowTuneButtonNeutral();
            EarconPlayer.TuneOnTone();
            MeterToneEngine.OnTuneStarted();
            AnnounceTuneWhenTheRadioAnswers();
        }
        else
        {
            TuneOffFeedback(capturedSwr);
        }
    }

    /// <summary>What a tune carrier going off says and sounds, from the toggle or from <see cref="TurnTuneCarrierOff"/>.</summary>
    private void TuneOffFeedback(float capturedSwr)
    {
        // Ends any ATU cycle the carrier was part of (#1193): the timer, the
        // progress earcon, and the Ant Tune button back to its own label,
        // first, where the button's label was put back before (#1144).
        EndAtuCycle(AtuCycleEnd.CarrierStopped);
        // Whatever still says this carrier is up goes before "Tune off" (#1127, repair round 2).
        TuneAnswers.Ended("tune off");
        EndTuneAnswer("tune off");
        EarconPlayer.TuneOffTone();
        MeterToneEngine.OnTuneStopped();
        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("audio.tune.tune_off"), VerbosityLevel.Terse, true);
        // TXTune falling edge raises no FlexAntTuneStartStop event, so the
        // ATU-status-driven announce path never fires for manual carrier.
        // Call directly here with the captured SWR so external/manual tuners
        // (Don's rooftop unit) get the real final match, not the idle 1.0.
        AnnounceCapturedSwrAfterTune(isFailure: false, capturedSwr);
    }

    /// <summary>
    /// Turn our tune carrier off if it is up or on its way; true when it was
    /// (2026-11-02). Escape and the tune key in Check your audio come here.
    /// </summary>
    /// <remarks>
    /// <b>An explicit off, never a toggle.</b> The first version read the flag,
    /// then called the toggle, which read it again to choose its new state; a
    /// flag falling on FlexLib's reader thread between the two reads turned an
    /// unkey into a new carrier (Codex, 2026-11-02). This writes false and
    /// nothing else, so no interleaving can issue a key. It also counts a tune
    /// asked for and still in the command queue (<see cref="FlexBase.TuneAskedOrUp"/>);
    /// the off queues behind it, so the radio ends off. No debounce applies: a
    /// stop is never swallowed. The feedback is the toggle's own.
    /// </remarks>
    public bool TurnTuneCarrierOff()
    {
        FlexBase? rig = RigControl;
        if (rig == null || !rig.TuneAskedOrUp) return false;
        float capturedSwr = rig.TuneCycleSettledComputedSwr;
        // A Stop on a still-stranded key of ours (#1452 repair round 8,
        // Codex's unasked recheck 7, B2): its forced off is asked at once, but
        // only the radio reporting our key down ends the strand, so the button,
        // the off tone and "Tune off" wait for that, and the stranded warning
        // and the reminder stand. Read before the off is asked and recorded
        // first, so the strand's end can never come between the ask and the
        // record; a newer Stop replaces it, and an ordinary one clears it.
        long strandEpisode = rig.TuneKeyStrandedEpisode;
        var waiting = rig.TuneKeyStranded
            ? new StopOnAStrand(rig, strandEpisode, capturedSwr, System.Threading.Interlocked.Read(ref _tuneStartsAsked)) : null;
        System.Threading.Interlocked.Exchange(ref _stopOnAStrand, waiting);
        rig.TxTune = false;
        _pttController?.NoteTuneCarrier(false);
        _pttController?.NoteAtuTuning(false);   // the stop ends any ATU episode with it (batch 14 repair round 4)
        // A toggle press right behind this one is more of it: a start inside
        // the toggle's window is swallowed, which is the safe direction.
        _lastTuneToggleTicks = Environment.TickCount64;
        if (waiting != null)
        {
            // The press has flipped the button; our transmitter is still keyed.
            if (TuneToggleButton != null) TuneToggleButton.IsChecked = true;
            Tracing.TraceLine("TuneToggle: Stop on stranded key " + strandEpisode
                + "; the tune off is asked, and its feedback waits for the radio to report our key down", TraceLevel.Info);
            // Ended between the read and the record: its fall found nothing waiting.
            if (!rig.TuneKeyStranded || rig.TuneKeyStrandedEpisode != strandEpisode)
            {
                TuneToggleFollowsTheFlag();
                StopOnAStrandEnded(waiting, "its strand ended as the Stop was asked");
            }
            return true;
        }
        if (TuneToggleButton != null) TuneToggleButton.IsChecked = false;
        // The Ant Tune button's own label (batch 14 repair 2, #1144) comes
        // with TuneOffFeedback's end of cycle (#1193).
        TuneOffFeedback(capturedSwr);
        return true;
    }

    /// <summary>
    /// A plain tune carrier is no ATU result, so its start and its stop put the
    /// Ant Tune button back to its own label and name (batch 14 repair 2,
    /// #1144, Codex's B1). The button carries an automatic tune's last status
    /// ("Successful") in its text and its accessible name; once the tuner is
    /// bypassed nothing else replaced it, so a manual carrier started from the
    /// Tune button or the action list, or by any other road, read the old
    /// result through its start and its stop.
    /// </summary>
    private void ShowTuneButtonNeutral()
    {
        Button? button = AntennaTuneButton;
        if (button == null) return;
        if (!button.Dispatcher.CheckAccess())
        {
            button.Dispatcher.BeginInvoke(new Action(ShowTuneButtonNeutral));
            return;
        }
        _oldSwr = "";
        string label = AntennaTuneButtonText;
        button.Content = label;
        System.Windows.Automation.AutomationProperties.SetName(button, label);
    }

    /// <summary>
    /// Say what the radio did with the tune carrier, not what we asked for
    /// (#447). The carrier has already been asked for and keeps being asked
    /// for exactly as before: this only decides the sentence, and it speaks
    /// the moment the radio reports the key.
    /// </summary>
    private void AnnounceTuneWhenTheRadioAnswers()
    {
        EndTuneAnswer("a new tune was pressed");
        FlexBase? rig = RigControl;
        if (rig == null) return;

        // As near the press as this can read. What is on the air now is taken
        // as not this tune; a radio fast enough to have keyed already lands on
        // the sentence that says it is transmitting, which is still true.
        Radios.TuneReading atPress = rig.ReadTuneStanding();

        Tracing.TraceLine("TuneAnswer: asked, the radio reads " + atPress, TraceLevel.Info);
        // The tune ON this answer is for, numbered when it was asked just now
        // (#1442): a NotKeyed answer revokes it, so a queued ON cannot go out
        // after the operator has been told it did not.
        long thisTuneOn = rig.TuneOnsAsked;

        // The tune key's carrier says its own sentence first (#1127), so its
        // "Tune on" waits behind it; from the toggle, "Tune on" is the lead.
        bool tuneOnInterrupts = !_tuneAnswerFollowsLead;
        // The carrier this answer belongs to (repair round 2): its "Tune on" is
        // never delivered once that carrier has ended or a later one started.
        long carrier = TuneAnswers.Current;
        var waited = Stopwatch.StartNew();
        var answer = new Radios.TuneAnswerWatch(rig.ReadTuneStanding,
            () => ReferenceEquals(RigControl, rig) && _radioPowerOn && rig.IsConnected,
            () => waited.ElapsedMilliseconds);
        // This watch answers the tune, so the radio's own refusal warning is
        // not said beside it (#1419).
        rig.RefusalNotice.WatchOpened(Environment.TickCount64);
        var watch = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(25),
        };
        watch.Tick += (_, _) =>
        {
            Radios.TuneWatchStep step = answer.Step();
            if (step == Radios.TuneWatchStep.Wait) return;

            Tracing.TraceLine($"TuneAnswer: {step} after {waited.ElapsedMilliseconds} ms, the radio reads {answer.Last}", TraceLevel.Info);
            StopTuneAnswerWatch();
            rig.RefusalNotice.WatchClosed(saidRefusal: step == Radios.TuneWatchStep.NotKeyed && answer.Last.RadioRefuses);
            if (step == Radios.TuneWatchStep.Keyed)
            {
                EndTuneAnswer("the tune keyed");
                TuneAnswers.Keyed(carrier);
                Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("audio.tune.tune_on"), VerbosityLevel.Terse, tuneOnInterrupts,
                    subject: Radios.Speech.SpeechSubject.TuneKeyed, stillValid: TuneAnswers.KeyedAnswerStillTrue(carrier));
            }
            else if (step == Radios.TuneWatchStep.NotKeyed)
            {
                // Before it is said (#1442): an ON for this tune still on its
                // way is dropped, at the latest at its bytes, and never keys
                // the radio after this sentence.
                rig.RevokeTuneOnsThrough(thisTuneOn, "the tune's answer was NotKeyed");
                // The Tune carrier button follows the revocation (#1442, repair
                // round 7): a queued ON dropped here never raises the flag, so
                // no falling edge would ever come to uncheck it.
                TuneToggleFollowsTheFlag();
                // The on tone stays at the press; a refusal answers it with an
                // error tone (Noel, 2026-10-31). Only a refusal: "no report
                // yet" and "transmitting, not provably this tune" are not one.
                if (answer.Last.RadioRefuses) EarconPlayer.ATUFailTone();
                Radios.ScreenReaderOutput.Speak(Radios.TuneAnswer.NotKeyedSentence(answer.Last, tune: true), Radios.TuneAnswer.NotKeyedIntent,
                    VerbosityLevel.Critical, subject: Radios.Speech.SpeechSubject.TuneNotKeyed);
            }
        };
        _tuneAnswerWatch = watch;
        watch.Start();
    }

    private DispatcherTimer? _tuneAnswerWatch;

    private void StopTuneAnswerWatch()
    {
        _tuneAnswerWatch?.Stop();
        _tuneAnswerWatch = null;
    }

    private Radios.TuneCarrierAnswers? _tuneAnswers;

    /// <summary>The owner of what is said about each tune carrier (#1127, repair round 2).</summary>
    private Radios.TuneCarrierAnswers TuneAnswers =>
        System.Threading.LazyInitializer.EnsureInitialized(ref _tuneAnswers, () => new Radios.TuneCarrierAnswers());

    /// <summary>
    /// This tune's question is over: stop waiting, and retire a not-keyed
    /// sentence that has not been heard yet. It is queued so that a cut one
    /// comes back, which is exactly why it has to be withdrawn when it stops
    /// being true.
    /// </summary>
    private void EndTuneAnswer(string why)
    {
        StopTuneAnswerWatch();
        Radios.ScreenReaderOutput.Supersede(Radios.Speech.SpeechSubject.TuneNotKeyed, why);
        Radios.ScreenReaderOutput.Supersede(Radios.Speech.SpeechSubject.TuneRefused, why);
        _tuneReminder.End(why);
        // NOT a stranded key's sentence (#1452 repair round 3, Codex's
        // stranded recheck): this answer ends when the tune keys, when a new
        // tune is pressed and at our own tune off, and a strand recognised
        // before the answer's first tick was settled here unsaid, while the
        // answer could still say "Tune on" with the tone gone. A strand's
        // sentence ends with the strand itself (TuneKeyStrandedEnded, the
        // tone rising, the fall) or at teardown, where StopStrandedTuneNotice
        // is called beside this.
    }

    private DispatcherTimer? _tuneReminderTimer;
    private TuneReminder _tuneReminder = new();

    /// <summary>
    /// The tune reminder's clock (#1271, repair round 2). The reminder is how
    /// the operator learns a tune carrier is still up, so the time it counts
    /// is time on the air, asleep included, as on .NET 10: a carrier the
    /// computer slept through is reminded of at the first one-second tick
    /// after the wake. Every stamp the reminder is given comes from here.
    /// Replaced by tests.
    /// </summary>
    internal static Func<long> TuneReminderClock { get; set; } = Radios.SleepInclusiveClock.NowMs;

    /// <summary>
    /// Tell the operator a tune carrier is still up (#860). Its own timer, not
    /// the status poll: that one stops with the connection, which is one of the
    /// moments this has to notice. Speech and a tone only; nothing here touches
    /// the carrier, which stays unheld by Noel's ruling of 2026-10-22.
    /// </summary>
    private void StartTuneReminder()
    {
        _tuneReminderTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _tuneReminderTimer.Tick += (_, _) => TuneReminderTick();
        // While a stranded key holds, the reminder says so instead of "a carrier" (#1452).
        _tuneReminder.Stranded = () => RigControl?.TuneKeyStranded == true;
        // Its first sentence is the notice's; a reminder due then says nothing (#1452 repair round 2).
        _tuneReminder.FirstStrandedSentencePending = () =>
            RigControl is FlexBase rig && _strandedTuneNotice.OwnsTheFirstSentence(rig.TuneKeyStrandedEpisode);
        _tuneReminderTimer.Start();
    }

    /// <summary>
    /// The tune flag fell, whoever dropped it (#860). On FlexLib's read loop, and
    /// it stays there: a post to this window can lose to the speech arbiter's
    /// own timer, which would say the cut reminder again after the carrier has
    /// gone. <see cref="TuneReminder.End"/> touches no UI.
    /// </summary>
    /// <param name="episode">The stranded key whose deferred fall this is, or 0 for a fall that ends none (#1452 repair round 5).</param>
    private void TuneCarrierFellHandler(long episode)
    {
        // Only its own (#1452 repair round 5, Codex's stranded recheck 4), as
        // the named end does since round 4: a fall raised for a stranded key
        // that has ended, delivered after a newer strand began, settled the
        // newer key's warning unsaid and ended its reminder and "Tune on".
        if (TuneFallIsStillCurrent(episode))
        {
            // Its "Tune on" too, by whatever road the carrier went (#1127, repair round 2).
            TuneAnswers.RadioDropped("the radio dropping tune");
            _tuneReminder.End("the radio dropping tune");
        }
        // The Tune carrier button follows the flag down (#1442, repair round 6):
        // a tune off written behind a refused tune clears the flag with no
        // press, and the button the press checked showed a carrier that was gone.
        // It reads the live state, so it runs for an old fall too.
        TuneToggleFollowsTheFlag();
        // A Stop pressed on this stranded key gets its feedback now (#1452 repair round 8).
        var stop = System.Threading.Volatile.Read(ref _stopOnAStrand);
        if (stop != null && episode != 0 && stop.Episode == episode) StopOnAStrandEnded(stop, "its strand's fall");
    }

    /// <summary>A Stop pressed on a still-stranded key of ours (#1452 repair round 8): what its feedback waits for, the SWR latched at the press, and the Tunes asked by then (repair round 9).</summary>
    private sealed record StopOnAStrand(FlexBase Rig, long Episode, float CapturedSwr, long StartsAtPress);

    /// <summary>The Stop on a stranded key still waiting for the radio to report the key down (#1452 repair round 8); null when none.</summary>
    private StopOnAStrand? _stopOnAStrand;

    /// <summary>Tunes asked from this window, a carrier or an ATU cycle, counted before each is asked (#1452 repair round 9).</summary>
    private long _tuneStartsAsked;

    /// <summary>
    /// Why a stranded key's Stop may not have its feedback now; null when it
    /// may (#1452 repair round 9, Codex's unasked recheck 8, new blocker 2): no
    /// newer Tune asked since that Stop, the same rig, and that episode let go
    /// by the radio. Asked where the feedback is given, so one posted before a
    /// newer Tune and run after it ends nothing of the newer Tune's.
    /// </summary>
    private string? StopOnAStrandFeedbackRefused(StopOnAStrand stop)
    {
        if (System.Threading.Interlocked.Read(ref _tuneStartsAsked) != stop.StartsAtPress) return "a newer Tune was asked since that Stop";
        if (!ReferenceEquals(RigControl, stop.Rig)) return "the rig has changed";
        if (!stop.Rig.TuneKeyStrandedLetGo(stop.Episode)) return "the radio did not report that key down";
        return null;
    }

    /// <summary>
    /// The stranded key a Stop was pressed on has ended (#1452 repair round 8,
    /// Codex's unasked recheck 7, B2): taken once. When the radio reported our
    /// key down, the Stop's ordinary feedback (the off tone, "Tune off", the
    /// SWR) is given now, on the button's thread. Any other end (the
    /// connection went, the tone came back, its source was not a tune) is
    /// not the Stop taking: nothing is said for it, and the button follows
    /// the flag.
    /// </summary>
    private void StopOnAStrandEnded(StopOnAStrand stop, string why)
    {
        if (System.Threading.Interlocked.CompareExchange(ref _stopOnAStrand, null, stop) != stop) return;
        string? refused = StopOnAStrandFeedbackRefused(stop);
        Tracing.TraceLine("TuneToggle: the Stop on stranded key " + stop.Episode + " - " + why + "; "
            + (refused == null ? "the radio reported our key down, so its feedback is given now" : "nothing said for it - " + refused),
            TraceLevel.Info);
        if (refused != null) return;
        Action give = () =>
        {
            // Asked again where it is given (repair round 9): a newer Tune
            // asked while it was posted owns the answer, the reminder and the
            // tone now, and an old "Tune off" would end them.
            string? late = StopOnAStrandFeedbackRefused(stop);
            if (late != null)
            {
                Tracing.TraceLine("TuneToggle: the Stop on stranded key " + stop.Episode + ": its feedback is not given - " + late, TraceLevel.Info);
                return;
            }
            try { TuneOffFeedback(stop.CapturedSwr); }
            catch (Exception ex) { Tracing.TraceLine("TuneToggle: the stranded Stop's feedback threw: " + ex.Message, TraceLevel.Error); }
        };
        Dispatcher? dispatcher = TuneToggleButton?.Dispatcher ?? Dispatcher;   // null only in a test's uninitialized window
        if (dispatcher == null || dispatcher.CheckAccess()) give();
        else dispatcher.BeginInvoke(give);
    }

    /// <summary>
    /// A tune fall still belongs to what the operator is being told now
    /// (#1452 repair round 5): no stranded key it did not end is up on the
    /// rig, and a stranded key's own fall settles that key's sentence, and
    /// no newer one's. A fall that ends no stranded key leaves the notice
    /// alone: every strand's end raises its own named end.
    /// </summary>
    private bool TuneFallIsStillCurrent(long episode)
    {
        if (RigControl is FlexBase rig && rig.TuneKeyStranded && rig.TuneKeyStrandedEpisode != episode)
        {
            Tracing.TraceLine("TuneToggle: a tune fall (episode " + episode + ") arrived while stranded key " + rig.TuneKeyStrandedEpisode
                + " is up; it retires nothing of that key", TraceLevel.Info);
            return false;
        }
        // null only in a test's uninitialized window
        if (episode != 0 && _strandedTuneNotice != null && !_strandedTuneNotice.End(episode, "the radio dropping tune")) return false;
        return true;
    }

    private readonly StrandedTuneNotice _strandedTuneNotice = new();
    private DispatcherTimer? _strandedTuneSay;

    /// <summary>
    /// The radio dropped its tune tone and kept our transmitter keyed (#1452),
    /// raised on FlexLib's read loop. Nothing here waits there: the sentence is
    /// said from this window's thread <see cref="StrandedTuneNotice.SayAfterMs"/>
    /// later, if that same stranded key still holds. The Tune carrier button is
    /// checked (the key is ours and up; repair round 5 checks it again for a late
    /// strand an ordinary fall had unchecked), and the next Tune press is a Stop,
    /// which sends the tune off that ends it (measured on the 8600, M1).
    /// </summary>
    private void TuneKeyStrandedHandler(long episode)
    {
        // Only the rig this window holds now (#1452 repair round 3): a begin
        // from a rig since replaced, or posted before a reconnect and run
        // after it, would stop the new rig's pending notice.
        if (!StrandedTuneNotice.FromTheRigNow(RigControl, episode))
        {
            Tracing.TraceLine("StrandedTune: episode " + episode + " is not the current rig's newest; nothing said or withdrawn for it", TraceLevel.Info);
            return;
        }
        if (!Dispatcher.CheckAccess())
        {
            // On the thread that recognised it, before anything is posted
            // (#1452 repair round 2): its first sentence is the notice's from
            // this moment, and a reminder queued or held now says "a carrier,
            // not audio" with the microphone path live, so it goes now.
            _strandedTuneNotice.Began(episode);
            _tuneReminder.Withdraw("the tune tone stopped with our key still up");
            Dispatcher.BeginInvoke(new Action(() => TuneKeyStrandedHandler(episode)));
            return;
        }
        _strandedTuneNotice.Began(episode);
        // The Tune carrier button shows it (#1452 repair round 5): a late
        // strand comes after an ordinary fall has unchecked it.
        TuneToggleFollowsTheFlag();
        FlexBase? rig = RigControl;
        if (rig == null) return;
        _strandedTuneSay?.Stop();
        var timer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(StrandedTuneNotice.SayAfterMs),
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (ReferenceEquals(_strandedTuneSay, timer)) _strandedTuneSay = null;
            bool same = ReferenceEquals(RigControl, rig);
            // Said: the reminder's next one is a whole length from now (#1452 repair round 2).
            if (_strandedTuneNotice.SayIfStillStranded(same && rig.TuneKeyStranded, rig.TuneKeyStrandedEpisode, episode))
                _tuneReminder.Restart(TuneReminderClock());
        };
        _strandedTuneSay = timer;
        timer.Start();
    }

    /// <summary>
    /// A stranded key is over (#1452 repair round 2). Raised where it ended,
    /// FlexLib's read loop included, and handled there: the tone coming back
    /// raises no fall, so without this its sentence and a stranded-key
    /// reminder still waiting would say the tone had stopped while it plays.
    /// Touches no UI.
    /// </summary>
    private void TuneKeyStrandedEndedHandler(long episode)
    {
        // Only the episode it names (repair round 4, Codex's stranded recheck
        // 3): an end delivered after a newer strand began, from a replaced rig
        // or behind a newer key on this one, leaves that one's warning and the
        // reminder alone.
        if (!_strandedTuneNotice.End(episode, "the stranded tune key ended")) return;
        _tuneReminder.Withdraw("the stranded tune key ended");
    }

    /// <summary>
    /// The rig is unkeying stranded key <paramref name="episode"/> by itself
    /// (#1452 J1, repair round 6), raised where its source was confirmed,
    /// FlexLib's read loop included: the warning waiting on its moment is not
    /// said, because the unkey's outcome is the key's first sentence. Touches no UI.
    /// </summary>
    private void TuneKeyStrandedUnkeyingHandler(long episode)
    {
        if (!StrandedTuneNotice.FromTheRigNow(RigControl, episode)) return;
        _strandedTuneNotice?.UnkeyStarted(episode);   // null only in a test's uninitialized window
    }

    /// <summary>
    /// The outcome of the rig's own unkey of stranded key
    /// <paramref name="episode"/> (#1452 J1, repair round 6): said once, from
    /// this window's thread. Not taken: the key is still up, so the tune
    /// reminder's next one is a whole length from now.
    /// </summary>
    private void TuneKeyStrandedUnkeyedHandler(long episode, bool took)
    {
        if (!StrandedTuneNotice.FromTheRigNow(RigControl, episode)) return;
        _strandedTuneNotice?.Unkeyed(episode, took, said => Dispatcher.BeginInvoke(new Action(() => SayStrandedUnkeyOutcome(episode, said))));
    }

    /// <summary>
    /// The automatic unkey's outcome, on this window's thread, at the moment
    /// it is submitted for speech (#1452 repair round 8, Codex's stranded
    /// recheck 7). A failure says our transmitter is still keyed, so it is
    /// said only while that same key is still stranded on the rig this window
    /// holds: one posted before the radio let go and run after it said "still
    /// transmitting" for a key that was down. A success is said even after
    /// the key's end, which is when it is true.
    /// </summary>
    private void SayStrandedUnkeyOutcome(long episode, bool took)
    {
        if (!took && !(RigControl is FlexBase rig && rig.TuneKeyStranded && rig.TuneKeyStrandedEpisode == episode))
        {
            Tracing.TraceLine("StrandedTune: episode " + episode + ": the automatic unkey's failure is not said - that key is no longer stranded",
                TraceLevel.Info);
            // Not said is not told (#1452 repair round 9): the outcome is open
            // again, so the radio's late let-go after the deadline can still
            // be said as the unkey taking. A failure that was said stays the
            // only outcome.
            _strandedTuneNotice?.OutcomeNotSaid(episode);   // null only in a test's uninitialized window
            if (RigControl is FlexBase rigNow) rigNow.TuneKeyStrandedUnkeyFailureNotSaid(episode);
            return;
        }
        StrandedTuneNotice.SayUnkeyOutcome(took);
        if (!took) _tuneReminder.Restart(TuneReminderClock());
    }

    /// <summary>A teardown or our own stop: the stranded key's sentence waiting on its timer is not said, and one unheard is withdrawn (repair round 2).</summary>
    private void StopStrandedTuneNotice(string why)
    {
        if (_strandedTuneSay != null && Dispatcher.CheckAccess())
        {
            _strandedTuneSay.Stop();
            _strandedTuneSay = null;
        }
        _strandedTuneNotice?.End(why);   // null only in a test's uninitialized window
        // A teardown is not the radio letting go: a Stop waiting on a stranded key says nothing for it (#1452 repair round 8).
        System.Threading.Interlocked.Exchange(ref _stopOnAStrand, null);
    }

    /// <summary>
    /// The tune flag fell, or a tune's NotKeyed answer revoked its ON: the Tune
    /// carrier button is unchecked unless a tune of ours is still asked, queued
    /// or up (#1442, repair rounds 6 and 7). Posted to the button's own thread,
    /// never waited for, and it never waits for a tune write in progress.
    /// </summary>
    /// <remarks>
    /// <b>Unknown is not false</b> (repair round 7, Codex's re-check of round
    /// 6): while a tune write holds its lock the answer cannot be read, and a
    /// fresh tune of ours being written then read as stopped, so the button
    /// unchecked under a carrier that was going up. The button is left as it
    /// is, and asked again on a short timer until the write lets go: then a
    /// real fall that came while the lock was held unchecks it, and a fresh
    /// tune keeps it checked.
    /// </remarks>
    internal void TuneToggleFollowsTheFlag()
    {
        var button = TuneToggleButton;
        if (button == null) return;
        if (!button.Dispatcher.CheckAccess())
        {
            button.Dispatcher.BeginInvoke(new Action(TuneToggleFollowsTheFlag));
            return;
        }
        FlexBase? rig = RigControl;
        bool? up = rig == null ? false : rig.TuneAskedOrUpWithoutWaiting;
        if (up == null)
        {
            SettleTuneToggleLater(button, rig);
            return;
        }
        StopTuneToggleSettle();
        ForgetTuneToggleSettleLimit();
        if (up == false && button.IsChecked == true)
        {
            button.IsChecked = false;
            Tracing.TraceLine("TuneToggle: no tune of ours is asked or up; the Tune carrier button is unchecked", TraceLevel.Info);
        }
        // And back up for a stranded key of ours (#1452 repair round 5,
        // Codex's stranded recheck 4): a late strand is recognised after the
        // early zero's bound already unchecked the button with its ordinary
        // fall, and a refresh that only ever unchecks left it showing no tune
        // while our transmitter was still keyed. Checking it starts nothing:
        // only a press runs TuneToggleButton_Click.
        // And for our own tone up with the button unchecked (repair round 6,
        // Codex's stranded recheck 5): a late rise adopted as ours, or a late
        // strand's tone back before this refresh ran, after a fall unchecked it.
        else if (up == true && button.IsChecked != true && rig != null && (rig.TuneKeyStranded || rig.OurTuneToneUp))
        {
            button.IsChecked = true;
            // Says which it was (#1452 repair round 7, Codex's stranded
            // recheck 6): this line read "without its tone" on both branches,
            // which was false whenever our own tone was up.
            Tracing.TraceLine(rig.TuneKeyStranded
                ? "TuneToggle: our transmitter is still keyed by our tune without its tone (a stranded key); the Tune carrier button is checked"
                : "TuneToggle: our own tune's tone is up; the Tune carrier button is checked",
                TraceLevel.Info);
        }
    }

    /// <summary>The timer that asks the Tune carrier button's question again once a tune write lets go; null when none is pending.</summary>
    private DispatcherTimer? _tuneToggleSettle;

    /// <summary>A refresh of the Tune carrier button is waiting for a tune write to let go (#1442, repair round 7).</summary>
    internal bool TuneToggleSettlePending => _tuneToggleSettle != null;

    /// <summary>
    /// The most times the Tune carrier button's question is asked again while
    /// a tune write holds its lock: 100 at 50 ms, about five seconds (repair
    /// round 8, Codex's re-check of round 7). A write that holds it longer is
    /// stalled, not finishing; the button is left as it is, and the next fall
    /// of the flag asks afresh.
    /// </summary>
    internal const int TuneToggleSettleLimit = 100;

    /// <summary>Times asked again for the current unknown answer, and the rig it was asked of; reset once an answer comes, and dropped when the rig changes or disconnects.</summary>
    private int _tuneToggleSettleAsks;
    private FlexBase? _tuneToggleSettleRig;

    /// <summary>For tests: the settle was given up, at its limit or because the rig went.</summary>
    internal int TuneToggleSettlesGivenUp { get; private set; }

    private void ForgetTuneToggleSettleLimit()
    {
        _tuneToggleSettleAsks = 0;
        _tuneToggleSettleRig = null;
    }

    private void SettleTuneToggleLater(System.Windows.Controls.Primitives.ToggleButton button, FlexBase? rig)
    {
        if (_tuneToggleSettle != null) return;
        if (!ReferenceEquals(_tuneToggleSettleRig, rig)) { _tuneToggleSettleRig = rig; _tuneToggleSettleAsks = 0; }
        if (++_tuneToggleSettleAsks > TuneToggleSettleLimit)
        {
            ForgetTuneToggleSettleLimit();
            TuneToggleSettlesGivenUp++;
            Tracing.TraceLine("TuneToggle: a tune write has held its lock through " + TuneToggleSettleLimit
                + " asks; the Tune carrier button is left as it is until the tune flag next changes", TraceLevel.Warning);
            return;
        }
        var timer = new DispatcherTimer(DispatcherPriority.Background, button.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(50),
        };
        timer.Tick += (_, _) => TuneToggleSettleTick();
        _tuneToggleSettle = timer;
        timer.Start();
        Tracing.TraceLine("TuneToggle: a tune write is in progress; the Tune carrier button is left as it is and asked again when it finishes",
            TraceLevel.Info);
    }

    /// <summary>The settle timer's tick: ask again, unless the rig it was asked of is gone.</summary>
    internal void TuneToggleSettleTick()
    {
        StopTuneToggleSettle();
        // The rig it was asked of is gone (a disconnect, another radio): the
        // question is no longer this button's to ask.
        if (!ReferenceEquals(RigControl, _tuneToggleSettleRig))
        {
            ForgetTuneToggleSettleLimit();
            TuneToggleSettlesGivenUp++;
            Tracing.TraceLine("TuneToggle: the rig changed while the Tune carrier button waited on a tune write; it is not asked again",
                TraceLevel.Info);
            return;
        }
        TuneToggleFollowsTheFlag();
    }

    private void StopTuneToggleSettle()
    {
        _tuneToggleSettle?.Stop();
        _tuneToggleSettle = null;
    }

    /// <summary>At receive no carrier of ours is up, whoever ended it. As above, on the event's own thread.</summary>
    private void TuneReminderTransmitEdge(object sender, bool transmit)
    {
        if (!transmit) TuneAnswers.RadioDropped("the radio going to receive");   // #1127, repair round 2
        if (!transmit) _tuneReminder.End("the radio going to receive");
    }

    private void TuneReminderTick()
    {
        FlexBase? rig = RigControl;
        bool up = false;
        // Asked of the radio every tick: however tune goes off, this sees it.
        // Unreadable reads as down, because this only ever adds a sentence.
        try { up = !_isClosing && rig != null && rig.IsConnected && rig.TuneCarrierUp; }
        catch (Exception ex) { Tracing.TraceLine("TuneReminder: " + ex.Message, TraceLevel.Warning); }

        int seconds = CurrentPttConfig?.TuneReminderSeconds ?? new PttConfig().TuneReminderSeconds;
        _tuneReminder.Tick(up, Radios.TransmitKillSwitch.HoldsTuneCarrier(rig!), TuneReminderClock(), seconds);
    }

    /// <summary>
    /// Show or hide the meters panel. Called from Ctrl+M.
    /// </summary>
    /// <remarks>
    /// This used to show the panel AND switch meter tones on or off in one
    /// action (#126), which meant an operator who wanted to look at the
    /// settings started a noise, and an operator who wanted the noise off had
    /// to open a panel. They are separate now: this key is the panel, and the
    /// tone switch is Ctrl+J then Ctrl+T. Nothing in here changes audio state.
    /// </remarks>
    public void ToggleMetersPanel()
    {
        if (_disconnectShellUp || _rescueMode || RigControl == null)
        {
            Radios.ScreenReaderOutput.Speak("Meters aren't available when you aren't connected to a radio.",
                VerbosityLevel.Terse, true);
            return;
        }
        MetersPanel.TogglePanelVisibility();
    }

    /// <summary>
    /// Toggle a ScreenFields expander category by index.
    /// Called from KeyCommands.vb after Sprint 23 hotkey unification.
    /// 0=DSP, 1=Audio, 2=Receiver, 3=Transmission, 4=Antenna
    /// </summary>
    public void ToggleScreenFieldsCategory(int categoryIndex)
    {
        FieldsPanel.ToggleCategory(categoryIndex);
    }

    /// <summary>
    /// The tune key (Ctrl+T, and the menu's Start tune): request a tune cycle
    /// from the ATU in automatic type, or a tune carrier otherwise, which the
    /// same key turns off again (#1127).
    /// </summary>
    public void StartATUTuneCycle()
    {
        if (RigControl == null) return;
        TunePressFor(RigControl.TuneAskedOrUp);
    }

    /// <summary>
    /// One press of the tune key, or of a tune door routed to it, with
    /// <paramref name="ours"/> (our tune carrier asked for or up) read ONCE by
    /// the caller.
    /// </summary>
    /// <remarks>
    /// <para><b>#1141.</b> A press with our carrier asked for or up stops it,
    /// whatever the tuner type, ahead of every refusal: the radio's ATUEnabled
    /// report can flip the type to automatic under a carrier keyed in manual
    /// type, and the next press started an ATU cycle on top of it.</para>
    /// <para><b>Repair round 1, B1.</b> The stop is decided from the one read
    /// passed in. A second read could find the flag fallen (the radio's
    /// <c>transmit tune=0</c> lands on its own thread) and turn the stop into
    /// a start. <see cref="TurnTuneCarrierOff"/> at worst finds nothing to
    /// stop; it never starts anything.</para>
    /// <para><b>Repair round 1, B2.</b> Every press goes through the one
    /// press gate before the tuner type is read, so a held key's repeats after
    /// a stop start nothing in ANY type. Until then the gate sat only on the
    /// carrier's route, and a held Ctrl+T that stopped our carrier in
    /// automatic type started an ATU cycle on its next repeat. NVDA's held
    /// key (repeat key-downs) and JAWS's down/up pairs about 250 ms apart both
    /// land inside <see cref="Radios.FreshPressGate.SameChordWindowMs"/>, and
    /// every key-down renews it, so nothing starts until the key has rested.
    /// The cost: a deliberate second press inside that window starts nothing,
    /// without a word.</para>
    /// </remarks>
    private void TunePressFor(bool ours)
    {
        // Batch 14 repair round 5: something of ours is live when our carrier
        // is asked for or up (the radio raises its tune flag during its own
        // ATU cycle too, so that covers a running cycle on the 8600) OR the
        // tuner latch is set. Read once, with the carrier flag the caller
        // passed in; the stop is decided from these alone.
        bool latched = RigControl.FlexTunerOn;
        switch ((_tuneKeyPress ??= new Radios.FreshPressGate()).Decide(TuneKeyClock(), isRepeat: _registryKeyIsRepeat, ours || latched, () => true))
        {
            case Radios.PressAct.Stop:
                Tracing.TraceLine("TuneKey: our tune carrier or ATU tune is up or asked; the tune key turns it off"
                    + (latched ? " and clears the tuner latch" : ""), TraceLevel.Info);
                // The stop clears the latch as well as dropping the carrier, so
                // no stopped ATU tune leaves a latch waiting for an end status
                // that may never come. Neither half can start anything.
                if (latched)
                {
                    _oldSwr = "";
                    RigControl.FlexTunerOn = false;
                    _pttController?.NoteAtuTuning(false);
                    // #1193: the cycle ends here even when no carrier of ours
                    // is up for TurnTuneCarrierOff to find.
                    EndAtuCycle(AtuCycleEnd.CarrierStopped);
                }
                TurnTuneCarrierOff();
                return;
            case Radios.PressAct.Nothing:
                Tracing.TraceLine("TuneKey: more of a press already answered; nothing sent", TraceLevel.Info);
                return;
        }
        // #1127 (J4): what this press does, by tuner state (Radios.TunePress).
        // Out of automatic type, with or without an ATU, it is the tune
        // carrier's own key; automatic type is the ATU's tune, as before.
        // #1164: "has an ATU" is the radio's own ATUEnabled (HasATU), the
        // source the tune key's handler reads, never the ATGet capability,
        // which lags it until the ATUEnabled handler has run.
        var outcome = Radios.TunePress.For(RigControl.HasATU, RigControl.FlexTunerType);
        if (outcome == Radios.TunePressOutcome.NoTuner)
        {
            EarconPlayer.LeaderInvalidTone();
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("audio.tune.no_tuner"), VerbosityLevel.Terse);
            return;
        }
        if (outcome == Radios.TunePressOutcome.TuneCarrier)
        {
            // Ahead of the tuner's door and its latch: the carrier's own doors
            // are the toggle's.
            TuneKeyCarrierPress();
            return;
        }
        if (TunerStartRefused()) return;
        if (RigControl.FlexTunerOn)
        {
            // The latch is already set, which keeps another tune request from
            // being sent (FlexTunerOn = true would send nothing). It need not mean
            // the tuner is tuning, so say only that no request was sent.
            // Since repair round 5 a latch set at the press is a stop, above;
            // this stays only for a latch set in the instant since that read.
            Tracing.TraceLine("StartATUTuneCycle: the tuner latch is already set; nothing sent", TraceLevel.Info);
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("audio.tune.atu_already_tuning"),
                VerbosityLevel.Terse, true, subject: Radios.Speech.SpeechSubject.TuneAlreadyTuning);
            return;
        }
        // ATU tune uses FlexTunerOn which handles auto/manual tuner logic
        _oldSwr = "";
        // The radio's refusal warning comes milliseconds after the write, so the
        // notice the watch below closes is opened before it (#1419, repair round
        // 1); the watch only extends it.
        RigControl.RefusalNotice.WatchOpened(Environment.TickCount64);
        System.Threading.Interlocked.Increment(ref _tuneStartsAsked);   // a newer Tune (#1452 repair round 9)
        RigControl.FlexTunerOn = true;
        TuneAnswers.Started("an ATU tune was asked for");   // a carrier too (#1127, repair round 2)
        _pttController?.NoteAtuTuning(true);   // #571, Astra B6: an ATU cycle is RF; see ToggleTuneCarrier
        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("audio.tune.atu_tuning"), VerbosityLevel.Terse, true,
            subject: Radios.Speech.SpeechSubject.TunePressSent);
        WatchAtuStartForRefusal();
    }

    private DispatcherTimer? _atuRefusalWatch;

    /// <summary>
    /// An automatic tuner start whose latch cleared before its answer (#1419,
    /// repair round 1, the second check's N4): the refusal to say, or null.
    /// The radio's reading when it still refuses and is not transmitting;
    /// otherwise its warning held back for this watch, unless the interlock
    /// has since stopped refusing. Closes the notice's watch either way.
    /// </summary>
    internal static Radios.TuneReading? AtuRefusalAfterTheLatch(FlexBase rig)
    {
        Radios.TuneReading now = rig.ReadTuneStanding();
        if (now.RadioRefuses && !now.Transmitting)
        {
            rig.RefusalNotice.WatchClosed(saidRefusal: true);
            return now;
        }
        return rig.RefusalNotice.WatchClosedUnanswered();
    }

    private void StopAtuRefusalWatch()
    {
        _atuRefusalWatch?.Stop();
        _atuRefusalWatch = null;
    }

    /// <summary>
    /// The automatic tuner's start may be refused by the radio (#1419): its
    /// 15 s timeout starts only when the tuner reports InProgress, so a start
    /// the radio's interlock refuses said "ATU tuning" and then nothing. This
    /// watches the interlock as the tune carrier's answer does, and on a
    /// refusal says why (<see cref="Radios.TuneAnswer.NotKeyedSentence"/>)
    /// with the error tone, and clears the tuner latch the way the tune key's
    /// own stop does: the start keyed our transmitter for the tuner, and that
    /// key must not stay asked for while the radio refuses it, or it would go
    /// on the air the moment the refusal cleared. Silent when the radio keys,
    /// when the tuner's cycle ends first, or when nothing refused.
    /// </summary>
    private void WatchAtuStartForRefusal()
    {
        StopAtuRefusalWatch();
        FlexBase? rig = RigControl;
        if (rig == null) return;
        var waited = Stopwatch.StartNew();
        rig.RefusalNotice.WatchOpened(Environment.TickCount64);
        var answer = new Radios.TransmitRefusalWatch(rig.ReadTuneStanding,
            () => ReferenceEquals(RigControl, rig) && _radioPowerOn && rig.IsConnected && rig.FlexTunerOn,
            () => waited.ElapsedMilliseconds);
        var watch = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(25),
        };
        watch.Tick += (_, _) =>
        {
            Radios.RefusalWatchStep step = answer.Step();
            if (step == Radios.RefusalWatchStep.Wait) return;
            StopAtuRefusalWatch();
            bool refused = step == Radios.RefusalWatchStep.Refused;
            // The latch cleared before the window ended (an ATU status came
            // first, or a stop) on a radio still here (#1419, repair round 1,
            // N4): a refusal the radio still reads, or its warning held back
            // for this watch, is still said. A different radio, or a session
            // gone, says nothing.
            Radios.TuneReading? lateRefusal = null;
            if (refused) rig.RefusalNotice.WatchClosed(saidRefusal: true);
            else if (step == Radios.RefusalWatchStep.Abandon && ReferenceEquals(RigControl, rig) && _radioPowerOn && rig.IsConnected)
                lateRefusal = AtuRefusalAfterTheLatch(rig);
            else rig.RefusalNotice.WatchClosed(saidRefusal: false);
            Tracing.TraceLine($"ATU start: the radio's answer: {step} after {waited.ElapsedMilliseconds} ms, it reads {answer.Last}"
                + (lateRefusal != null ? "; the latch cleared first and the refusal is said" : ""), TraceLevel.Info);
            if (lateRefusal is { } late)
            {
                EarconPlayer.ATUFailTone();
                Radios.ScreenReaderOutput.Speak(Radios.TuneAnswer.NotKeyedSentence(late, tune: true), Radios.TuneAnswer.NotKeyedIntent,
                    VerbosityLevel.Critical, subject: Radios.Speech.SpeechSubject.TuneNotKeyed);
                return;
            }
            if (!refused) return;
            _oldSwr = "";
            rig.FlexTunerOn = false;
            _pttController?.NoteAtuTuning(false);
            EndAtuCycle(AtuCycleEnd.CarrierStopped);
            EarconPlayer.ATUFailTone();
            Radios.ScreenReaderOutput.Speak(Radios.TuneAnswer.NotKeyedSentence(answer.Last, tune: true), Radios.TuneAnswer.NotKeyedIntent,
                VerbosityLevel.Critical, subject: Radios.Speech.SpeechSubject.TuneNotKeyed);
        };
        _atuRefusalWatch = watch;
        watch.Start();
    }

    /// <summary>The tune key's press gate, for every type; see <see cref="TunePressFor"/>.</summary>
    private Radios.FreshPressGate? _tuneKeyPress;

    /// <summary>
    /// The repeat flag of the key event the command registry is running a
    /// command for, false otherwise (batch 14 repair 12, Codex's F1 on
    /// 961e5a9c). The registry route passes the chord alone, so the tune key's
    /// gate saw every key-down as a fresh press: a held Ctrl+Shift+T stopped
    /// its own carrier at the first repeat (the bench measured 519 ms). A
    /// genuine repeat (NVDA's held key) now does nothing, so the carrier stays
    /// up while the key is held. JAWS's down/up pairs carry no repeat flag and
    /// cannot be told from a deliberate quick second press, and a stop is never
    /// refused, so a pair still stops it.
    /// </summary>
    private bool _registryKeyIsRepeat;
    internal bool RegistryKeyIsRepeat => _registryKeyIsRepeat;

    /// <summary>A modal command can dispatch another press before returning. Restore the outer event's flag.</summary>
    public bool WithKeyRepeat(bool isRepeat, Func<bool> dispatch)
    {
        bool outer = _registryKeyIsRepeat;
        _registryKeyIsRepeat = isRepeat;
        try { return dispatch(); }
        finally { _registryKeyIsRepeat = outer; }
    }

    /// <summary>The clock the tune key's press gate reads; a test stands in for it.</summary>
    internal static Func<long> TuneKeyClock = () => Environment.TickCount64;

    /// <summary>
    /// Set only while the tune key starts the carrier: the radio's "Tune on"
    /// then queues behind the press's own sentence instead of cutting it.
    /// </summary>
    private bool _tuneAnswerFollowsLead;

    /// <summary>
    /// The tune key out of automatic type is the tune carrier's own key (#1127,
    /// repair round 1): a new press starts one, through the toggle Ctrl+Shift+T
    /// uses, so the radio's answer, the tune tone, the meter tones and the Tune
    /// button are the toggle's. Its stop, and the held-key gate, are
    /// <see cref="TunePressFor"/>'s, which decides before this is reached.
    /// </summary>
    /// <remarks>
    /// The modifier's release is not fed to the gate, on purpose: nobody has
    /// measured whether a reader's pairs carry Control too, and if they did, a
    /// release between pairs would let a pair start a carrier.
    /// </remarks>
    private void TuneKeyCarrierPress()
    {
        FlexBase rig = RigControl;
        Tracing.TraceLine("TuneKey: a tune carrier, through the tune carrier toggle", TraceLevel.Info);
        _tuneAnswerFollowsLead = true;
        _tunePressDecided = true;   // TunePressFor's gate has decided this press
        try { ToggleTuneCarrier(); }
        finally { _tuneAnswerFollowsLead = false; _tunePressDecided = false; }
        // Only when the toggle asked: a refusal (tune power at zero, no
        // callsign, the toggle's own debounce) has said its own piece.
        if (rig.TuneAskedOrUp)
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("audio.tune.tune_carrier_sent"), VerbosityLevel.Terse, true,
                subject: Radios.Speech.SpeechSubject.TunePressSent);
    }

    private void StartATUTimeout()
    {
        StopATUTimeout();
        _atuTuneTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(15)
        };
        _atuTuneTimer.Tick += (s, e) => AtuTimedOut();
        _atuTuneTimer.Start();
    }

    /// <summary>The 15 s ATU timer's tick: the cycle ends as timed out (#1193).</summary>
    private void AtuTimedOut()
    {
        EndAtuCycle(AtuCycleEnd.TimedOut);
        EarconPlayer.ATUFailTone();
        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("audio.tune.atu_timed_out"), VerbosityLevel.Critical, true);
        // #1183, deliberately: the ATU note (_pttController.NoteAtuTuning)
        // is NOT cleared here. This is a UI timer, and the radio may still
        // be tuning when it fires; the note follows the radio's own ATU
        // status (batch 14 repair round 4), so the radio's end status or
        // its transmit-off clears it, and a disconnect does
        // (EndAtuForTeardown).
    }

    private void StopATUTimeout()
    {
        _atuTuneTimer?.Stop();
        _atuTuneTimer = null;
    }

    /// <summary>
    /// #1183: when the radio's events are unwired, an ATU cycle's 15 s
    /// timer and its progress tone stop, and the transmit episode's ATU note
    /// is reset, so nothing says "ATU tune timed out" about a radio that is
    /// gone and no note outlives its connection. Also retires any ATU status
    /// still queued from that connection (see
    /// <see cref="FlexAntTuneStartStopHandler"/>).
    /// </summary>
    /// <remarks>
    /// Called from <see cref="UnwireRadioEvents"/> right after the push-to-talk
    /// controller lets go of the rig, and nowhere else; it makes no sound and
    /// sends nothing to the radio.
    /// </remarks>
    private void EndAtuForTeardown()
    {
        System.Threading.Interlocked.Increment(ref _atuEventWiring);
        // #1193: also puts the Ant Tune button back to its own label, which
        // a disconnect mid-cycle used to leave reading "InProgress".
        EndAtuCycle(AtuCycleEnd.Teardown);
        _pttController?.NoteAtuTuning(false);
    }

    /// <summary>Bumped each time the radio's events are unwired (#1183), so an ATU
    /// status queued under an earlier wiring is dropped when it runs.</summary>
    private long _atuEventWiring;

    /// <summary>
    /// Transmit button — toggles PTT.
    /// </summary>
    private void TransmitButton_Click(object sender, RoutedEventArgs e)
    {
        ToggleTransmit();
    }

    /// <summary>
    /// Show the action toolbar popup (Ctrl+Tab). Lightweight ListBox with common TX actions.
    /// Arrow keys navigate, Enter activates, Escape closes.
    /// </summary>
    private void ShowActionToolbar()
    {
        if (RigControl == null || !RadioIsOnHome)
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.home.no_radio"),
                VerbosityLevel.Critical, true);
            return;
        }

        var dlg = new JJFlexDialog
        {
            Title = Radios.Lexicon.Get("connect.home.actions_title"),
            Width = 250,
            Height = 200,
            ShowInTaskbar = false,
            ResizeMode = System.Windows.ResizeMode.NoResize
        };

        var list = new System.Windows.Controls.ListBox
        {
            Margin = new System.Windows.Thickness(8),
        };
        System.Windows.Automation.AutomationProperties.SetName(
            list, Radios.Lexicon.Get("connect.home.actions_list_name"));

        // The action ITEMS below stay literal on purpose. ExecuteActionToolbarItem
        // switches on the very same strings, so extracting them would let an
        // operator's overlay silently disconnect every entry from its action.
        // Build action items based on radio state
        bool hasATU = RigControl.HasATU;
        bool canTx = RigControl.CanTransmit;
        bool isTx = RigControl.Transmit;

        if (hasATU)
            list.Items.Add("ATU Tune");
        if (canTx)
        {
            // Ours asked or up, a stranded key included (#1452): the item is a Stop.
            bool tuning = RigControl.TuneAskedOrUp;
            list.Items.Add(tuning ? "Stop Tune Carrier" : "Start Tune Carrier");
            list.Items.Add(isTx ? "Stop Transmit" : "Start Transmit");
        }
        list.Items.Add("Speak Status");
        list.Items.Add("Cancel");

        list.SelectedIndex = 0;
        dlg.Content = list;

        list.PreviewKeyDown += (s, e) =>
        {
            if (e.Key == Key.Enter && list.SelectedItem is string item)
            {
                dlg.Close();
                ExecuteActionToolbarItem(item);
                e.Handled = true;
            }
        };

        dlg.Loaded += (s, e) => list.Focus();
        dlg.ShowDialog();
    }

    private void ExecuteActionToolbarItem(string item)
    {
        if (RigControl == null) return;

        switch (item)
        {
            case "ATU Tune":
                TuneDoorPress();   // #1144
                break;
            case "Start Tune Carrier":
            case "Stop Tune Carrier":
                ToggleTuneCarrier();
                break;
            case "Start Transmit":
            case "Stop Transmit":
                ToggleTransmit();
                break;
            case "Speak Status":
                SpeakStatusCallback?.Invoke();
                break;
        }
    }

    #endregion

    #region Text Area Support — Phase 8.3

    /// <summary>
    /// Window IDs matching Form1.WindowIDs enum for text routing.
    /// </summary>
    public enum WindowIDs
    {
        ReceiveDataOut,
        SendDataOut
    }

    /// <summary>
    /// Map a WindowID to its TextBox control.
    /// Matches Form1.TBIDToTB().
    /// </summary>
    private TextBox WindowIdToTextBox(WindowIDs id)
    {
        return id switch
        {
            WindowIDs.ReceiveDataOut => ReceivedTextBox,
            WindowIDs.SendDataOut => SentTextBox,
            _ => ReceivedTextBox
        };
    }

    /// <summary>
    /// Write text to a text area. Thread-safe via Dispatcher.
    /// Matches Form1.WriteText/WriteTextX pattern.
    /// </summary>
    /// <param name="id">Which text area to write to</param>
    /// <param name="text">Text to write or append</param>
    /// <param name="cursor">Cursor position:
    ///   -1 = preserve current position,
    ///    0 = move to end,
    ///   &gt;0 = set to specific position,
    ///   &lt;-1 = buffer limit (negative of max length, trims from start)</param>
    /// <param name="clearFirst">True to replace all text, false to append</param>
    public void WriteText(WindowIDs id, string text, int cursor = 0, bool clearFirst = false)
    {
        if (_isClosing)
            return;

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => WriteText(id, text, cursor, clearFirst));
            return;
        }

        try
        {
            var tb = WindowIdToTextBox(id);
            WriteToTextBox(tb, text, cursor, clearFirst);
        }
        catch (Exception ex)
        {
            Tracing.TraceLine($"WriteText error: {ex.Message}", System.Diagnostics.TraceLevel.Error);
        }
    }

    /// <summary>
    /// Core text writing logic — matches Form1.toTextbox().
    /// Handles append, replace, cursor positioning, and buffer limiting.
    /// </summary>
    private static void WriteToTextBox(TextBox tb, string text, int cursor, bool clearFirst)
    {
        string finalText;
        if (clearFirst)
        {
            finalText = text;
        }
        else
        {
            finalText = tb.Text + text; // Append
        }

        // Handle cursor positioning
        if (cursor == -1)
        {
            // Preserve current position
            cursor = tb.SelectionStart;
        }
        else if (cursor < -1)
        {
            // Buffer limit: negative value = max length
            int maxLen = -cursor;
            if (finalText.Length > maxLen)
            {
                finalText = finalText.Substring(finalText.Length - maxLen);
            }
            cursor = finalText.Length;
        }
        else if (cursor == 0)
        {
            // Move to end
            cursor = finalText.Length;
        }

        tb.Text = finalText;

        // Set cursor and scroll into view
        if (cursor <= tb.Text.Length)
        {
            tb.SelectionStart = cursor;
            tb.SelectionLength = 0;
        }

        // Scroll to cursor (WPF equivalent of ScrollToCaret)
        tb.ScrollToLine(tb.GetLineIndexFromCharacterIndex(
            Math.Min(tb.SelectionStart, Math.Max(0, tb.Text.Length - 1))));
    }

    // Sprint 28 Phase 3.6 (2026-04-21) — text-area visibility combines two
    // independent constraints: (1) the UI mode (hidden in Logging mode, visible
    // in Classic/Modern), and (2) the radio mode (only useful in CW). The CW
    // boxes aren't used for anything else currently — no CAT commands, no
    // digital-mode text, just CW send/receive. Showing them outside CW adds
    // tab-order clutter without user benefit. Sprint 27 intended this fix but
    // the implementation was missed; Sprint 28 adds it.
    private bool _uiModeWantsTextAreas = true;

    /// <summary>
    /// Set the UI-mode intent for text-area visibility. Classic/Modern set true,
    /// Logging sets false. Actual visibility is the AND of this intent AND the
    /// current radio mode being CW.
    /// </summary>
    public void SetTextAreasVisible(bool visible)
    {
        _uiModeWantsTextAreas = visible;
        UpdateTextAreasVisibility();
    }

    /// <summary>
    /// Sprint 28 Phase 3.6 — apply combined visibility: UI-mode intent AND
    /// radio-mode-is-CW. Called on SetTextAreasVisible (UI mode change) and on
    /// the rig's ModeChanged event (radio mode change).
    /// </summary>
    private void UpdateTextAreasVisibility()
    {
        bool isCwMode = IsCurrentModeCw();
        bool actuallyVisible = _uiModeWantsTextAreas && isCwMode;

        var vis = actuallyVisible ? Visibility.Visible : Visibility.Collapsed;
        ReceiveLabel.Visibility = vis;
        ReceivedTextBox.Visibility = vis;
        SendLabel.Visibility = vis;
        SentTextBox.Visibility = vis;
        // Tab stop matches visibility so hidden boxes are excluded from tab order.
        ReceivedTextBox.IsTabStop = actuallyVisible;
        SentTextBox.IsTabStop = actuallyVisible;
    }

    /// <summary>Sprint 28 Phase 3.6 — true if the current radio mode is any CW
    /// variant. Matches ScreenFieldsPanel's existing isCW check for APF
    /// visibility (line 809) for consistency.</summary>
    private bool IsCurrentModeCw()
    {
        var mode = RigControl?.Mode?.ToUpperInvariant() ?? "";
        return mode == "CW" || mode == "CWL" || mode == "CWU";
    }

    /// <summary>Sprint 28 Phase 3.6 — handler for rig mode changes. Re-evaluates
    /// text-area visibility so the CW boxes show only when the radio is actually
    /// in CW. Marshals to the UI thread since ModeChanged may fire from any
    /// thread.</summary>
    private void OnRadioModeChanged(string newMode)
    {
        Dispatcher.BeginInvoke(new Action(UpdateTextAreasVisibility));
    }

    #endregion

    #region Text Area Event Handlers — Phase 8.3

    /// <summary>
    /// ReceivedTextBox keyboard handler — forwards function keys and modified keys.
    /// Clipboard operations (Ctrl+C, Ctrl+X) handled naturally by WPF TextBox.
    /// </summary>
    private void ReceivedTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Forward function keys to keyboard routing (Phase 8.6)
        if (e.Key >= Key.F1 && e.Key <= Key.F24)
        {
            // Phase 8.6: Commands.DoCommand(e)
            e.Handled = true;
        }
    }

    /// <summary>
    /// SentTextBox keyboard handler — handles CW shortcuts and function keys.
    /// Matches Form1.SentTextBox_KeyDown.
    /// </summary>
    private void SentTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Forward function keys to keyboard routing (Phase 8.6)
        if (e.Key >= Key.F1 && e.Key <= Key.F24)
        {
            // Phase 8.6: Commands.DoCommand(e)
            e.Handled = true;
        }

        // Phase 8.4+: Ctrl+Enter sends CW, other shortcuts
    }

    /// <summary>
    /// SentTextBox text input handler — for CW character transmission.
    /// Matches Form1.SentTextBox_KeyPress for direct CW send.
    /// </summary>
    private void SentTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        // Phase 8.4+: Route typed characters to CW transmit
    }

    #endregion

    #region Frequency Readback — Ctrl+Shift+F

    /// <summary>
    /// Speak the current frequency and active slice.
    /// Global hotkey — works in Classic, Modern, and Logging modes.
    /// </summary>
    public void SpeakFrequency()
    {
        if (RigControl == null || !RadioIsOnHome || OpenParms?.FormatFreq == null)
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.home.no_radio"),
                VerbosityLevel.Critical, true);
            return;
        }

        try
        {
            // #642: which slice, by the operator's setting, read off the
            // transmit and selected slices deliberately. Until then this
            // spoke the transmit frequency while keyed and the radio's active
            // slice otherwise, under the active slice's letter either way.
            var formatFreq = OpenParms.FormatFreq;
            string speech = Radios.FrequencyKeyReadout.Sentence(
                Radios.FrequencyKeyReadout.Setting, Radios.SliceRoles.Of(RigControl),
                hz => formatFreq(hz));

            // Modern tuning appended both step sizes here; Classic did not.
            // With one model (#1430) F speaks the frequency (design 4.2), and
            // Shift+S speaks the steps from any Home field.

            Radios.ScreenReaderOutput.Speak(speech, VerbosityLevel.Terse, true);
        }
        catch
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.home.frequency_unavailable"), VerbosityLevel.Critical, true);
        }
    }

    /// <summary>
    /// Jump to a specific band. Delegates to FreqOutHandlers.BandJump().
    /// Called from KeyCommands band F-key handlers.
    /// </summary>
    public void BandJump(HamBands.Bands.BandNames band)
    {
        _freqOutHandlers?.BandJump(band);
    }

    /// <summary>
    /// Navigate to next (+1) or previous (-1) band.
    /// Called from KeyCommands BandUp/BandDown handlers.
    /// </summary>
    public void BandNavigate(int direction)
    {
        _freqOutHandlers?.BandNavigate(direction);
    }

    #region 60m Channel Navigation — Sprint 22 Phase 10

    private int _sixtyMeterChannelIndex;

    /// <summary>
    /// Navigate 60m channels: cycles through Channel 1-5 + Digi Segment.
    /// Alt+Shift+Up/Down parallels Alt+Up/Down for band navigation.
    /// </summary>
    public void SixtyMeterChannelNavigate(int direction)
    {
        if (RigControl == null || !_radioPowerOn) return;
        if (HomeRadioFell) { SayNoRadioForKey(); return; }

        string country = _freqOutHandlers?.License?.Country ?? "US";
        var alloc = SixtyMeterChannels.GetAllocation(country);
        if (alloc == null)
        {
            ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.home.no_60m_channels"), VerbosityLevel.Terse);
            return;
        }

        // #312: the stop, the mode and the sentence are decided in one pure
        // place. A channel sets its own mode, as it always has; the digital
        // segment now asks for CW when the current mode is not permitted there
        // — before #312 it tuned and spoke and left the operator on USB inside
        // a digital-only segment, with transmit plausibly the next thing they
        // did.
        var stop = SixtyMeterChannels.Rotate(country, _sixtyMeterChannelIndex, direction, RigControl.Mode);
        if (stop == null) return;

        // Frequency first, then mode, the order this method and the band jump
        // have always used.
        RigControl.Frequency = stop.FrequencyHz;
        // Only an admitted stop moves the rotation, names the channel or asks
        // for its mode (#790, #1023): a stop refused on a locked slice still
        // changed the mode (LSB to USB on 40 m) and announced the channel.
        // Every refusal, transmitting included, now leaves the admission
        // false. Refused, it says "Unable to tune this frequency" and nothing
        // else, and the next press offers the same stop again.
        if (RigControl.TuneAdmittedHere == false)
        {
            _freqOutHandlers?.SayTuneRefused("60 meter channel stop");
            return;
        }
        _sixtyMeterChannelIndex = stop.Index;
        // The window's own tune, so a band layer's Escape knows the slice is
        // still where the layer put it (#1429, the steps 6 to 8 repair round,
        // repair 4).
        _freqOutHandlers?.NoteOwnTune(stop.FrequencyHz);
        // The band notices' memory follows the stop, so a typed frequency
        // afterwards is not judged against the band this came from. Only a
        // stop the slice actually took (repair one): the receive frequency is
        // read back after the write, a second check behind the admission
        // above (a tune admitted but answered with a different frequency).
        _freqOutHandlers?.FollowChannelStop(stop.FrequencyHz, RigControl.RXFrequency);

        if (stop.Correction == null)
        {
            // A channel stop, or the segment on a mode already permitted
            // there. Unchanged from before #312.
            if (stop.ChannelMode != null) AskRadioForMode(() => RigControl.Mode = stop.ChannelMode);
            // Interrupt, as the band step does (#1546): queued, the sentence
            // was withdrawn with the one the key press had just cut short, and
            // about every other channel was never said. Keyed so a newer stop
            // retires an unheard older one. A transmit warning or refusal is
            // not cut. A blocked stop is skipped because it can go stale.
            ScreenReaderOutput.SpeakYieldingToSafety(stop.Arrival, VerbosityLevel.Terse,
                subject: Radios.Speech.SpeechSubject.SixtyMeterStop);
            return;
        }

        // Repair round two: says only what is known. A request that went out
        // is "switching"; a refusal (transmitting, no slice of ours) says the
        // mode was not changed. "Mode set" is never claimed, because nothing
        // here hears the radio agree.
        AskRadioForMode(() => Radios.SixtyMeterModeDelivery.Deliver(RigControl, stop.Arrival, stop.Correction,
            Radios.Speech.SpeechIntent.Interrupt));
    }

    #endregion

    /// <summary>
    /// Step the active slice to the next (+1) or previous (-1) mode in the
    /// operator's mode cycle. Alt+M and Alt+Shift+M, the Home Mode field and
    /// the Mode menu's Next and Previous Mode all come here.
    /// </summary>
    /// <remarks>
    /// The cycle is a setting (Settings, Notifications, Mode Cycle), read from
    /// <see cref="Radios.AccessibilityConfig"/>; which mode comes next is
    /// <see cref="Radios.ModeCycle.Next"/>. A filter on the cycle only: it never
    /// changes what the radio can do. From a mode the cycle leaves out (a slice in SAM, say), a press moves to the nearest
    /// mode that is in it; this used to jump to an end of a fixed seven-mode
    /// list.
    /// </remarks>
    public void CycleMode(int direction)
    {
        if (CycleModeQuietly(direction) is not { } newMode) return;
        Radios.ScreenReaderOutput.Speak(Radios.ModeWords.Spoken(newMode), VerbosityLevel.Terse, true);
    }

    /// <summary>
    /// <see cref="CycleMode"/>'s write without its word: the next mode is asked
    /// for now, and returned so the caller can say it when it should. The Slice
    /// menu's Next and Previous Mode rows say it once the menu has closed, so
    /// the menu's own close announcements do not cut it (#1117, repair round 1).
    /// Null when there is no radio to ask, or when the cycle has nowhere to
    /// go, or when the radio is not asked. That refusal is said here, unless
    /// <paramref name="sayRefusal"/> takes it: the menu's rows say it once the
    /// menu has closed, as they do the mode.
    /// </summary>
    public string? CycleModeQuietly(int direction, Action<string>? sayRefusal = null)
    {
        if (RigControl == null || !_radioPowerOn) return null;
        if (HomeRadioFell) { Refuse(Radios.Lexicon.Get("connect.command_needs_radio")); return null; }
        if (NoModeToSay(RigControl) is { } noMode) { Refuse(noMode); return null; }

        var saved = Radios.ModeCycle.FromSaved(Radios.AccessibilityConfig.Current.ModeCycleModes);
        var radioModes = RigControl.RadioModeList;
        // Only the modes this radio lists, named as it names them, so the
        // mode written and the mode spoken are one the radio has. The saved
        // cycle itself is untouched (see ModeCycle.OnRadio).
        var cycle = Radios.ModeCycle.OnRadio(saved, radioModes);
        var allModes = Radios.ModeCycle.KnownModes(radioModes);
        // The receive slice's own mode, the one a request changes: on split, Mode
        // is the transmit slice's while transmitting (#1568).
        string currentMode = RigControl.ReceiveSliceMode ?? "";
        string? newMode = Radios.ModeCycle.Next(cycle, allModes, currentMode, direction);

        if (newMode == null)
        {
            // DRAFT PROSE: an emptied cycle has nowhere to go; a cycle whose
            // modes this radio does not have says so instead.
            Refuse(Radios.Lexicon.Get(saved.Count > 0
                    ? "settings.mode_cycle.none_on_radio_press"
                    : "settings.mode_cycle.empty_press"));
            return null;
        }
        if (string.Equals(newMode, currentMode, StringComparison.OrdinalIgnoreCase))
        {
            // DRAFT PROSE: one mode in the cycle, and the slice is already in it.
            Refuse(Radios.Lexicon.Get(Radios.ModeCycle.OnlyOneSentenceKey(saved, cycle), ("mode", Radios.ModeWords.Spoken(newMode))));
            return null;
        }

        return TryChooseMode(newMode, sayRefusal) ? newMode : null;

        void Refuse(string sentence)
        {
            if (sayRefusal != null) sayRefusal(sentence);
            else Radios.ScreenReaderOutput.Speak(sentence, Radios.Speech.SpeechIntent.Latest, VerbosityLevel.Terse,
                subject: Radios.Speech.SpeechSubject.ValueField("Mode"));
        }
    }

    /// <summary>
    /// What to say when you have no slice, so there is no mode to say or to step
    /// from; null when you have one.
    /// </summary>
    internal static string? NoModeToSay(FlexBase rig) =>
        rig.ReceiveSliceMode == null ? Radios.Lexicon.Get("settings.mode_layer.no_slice") : null;

    private bool TryChooseMode(string mode, Action<string>? sayRefusal = null)
    {
        string? refusal = AskRadioForMode(RigControl!, mode);
        if (refusal == null) return true;
        if (sayRefusal != null) sayRefusal(refusal);
        else Radios.ScreenReaderOutput.Speak(refusal, VerbosityLevel.Terse, true);
        return false;
    }

    /// <summary>
    /// A mode request with an outcome. Count only a queued choice. Return the
    /// refusal so Escape can include it in the layer's one closing sentence.
    /// </summary>
    internal string? AskRadioForMode(FlexBase rig, string mode)
    {
        var result = rig.RequestMode(mode);
        if (result == ModeRequestOutcome.Sent)
        {
            NoteModeChoice();
            return null;
        }
        return Radios.Lexicon.Get(result switch
        {
            ModeRequestOutcome.RefusedTransmitting => "settings.mode_layer.transmitting",
            ModeRequestOutcome.RefusedNoSlice => "settings.mode_layer.no_slice",
            _ => "settings.mode_layer.stopped",
        });
    }

    // Created on first use, so a window built without its constructor (the
    // windowless tests, SetModeRefusalTests among them) has one too.
    private ModeChoiceLedger _modeChoices => _modeChoiceLedger ??= new();
    private ModeChoiceLedger? _modeChoiceLedger;

    /// <summary>
    /// How many times the operator has chosen a mode this session, by any road
    /// that asks the radio for one: the mode keys, Next and Previous Mode,
    /// Home's Mode field and combo, the Slice menu, a 60 m stop, the typed and
    /// band-jump 60 m corrections, a memory recalled or scanned. A sentence a
    /// surface says late about one choice (the Slice menu's, after the menu has
    /// closed) is dropped if this has moved on, and retired if it was already
    /// said (<see cref="ModeChoiceLedger"/>), so it never names a mode a newer
    /// choice replaced (#1117, repair rounds 1 and 2).
    /// </summary>
    public int ModeChoices => _modeChoices.Count;

    /// <summary>
    /// Count a mode choice (<see cref="ModeChoices"/>) with no request of its
    /// own: a band jump, whose band memory on the radio may answer with another
    /// mode (repair round 3). Every request goes through
    /// <see cref="AskRadioForMode"/>, which counts it. Returns the new count.
    /// </summary>
    public int NoteModeChoice()
    {
        // The noise layer holds a report that contradicts the radio's answer to
        // this request for a moment, so a stale status repeated when another
        // client connects does not bounce its mode group (#1124).
        _noise?.NoteModeRequested();
        return _modeChoices.Note();
    }

    /// <summary>
    /// For an action that cannot say whether it was queued: count the choice,
    /// then ask. A plain mode request uses the overload above, which counts it
    /// only once it is queued.
    /// </summary>
    /// <remarks>
    /// Counting at each road separately let one road forget
    /// (Codex, round 2: the band jump's 60 m correction), and a text search for
    /// roads could be evaded. A structural test (Radios.Tests'
    /// ModeRequestFunnelTests) finds every mode write, 60 m correction and
    /// memory recall in the WPF project and the app's VB files and fails on one
    /// made outside these calls.
    /// </remarks>
    /// <param name="ask">The request itself, run at once, on the operator's action: a write of the mode, a 60 m correction, a memory recalled.</param>
    public void AskRadioForMode(Action ask)
    {
        NoteModeChoice();
        ask();
    }

    /// <summary>
    /// Every key the operator presses, from the shell or from WPF: a late reply
    /// still pending from an older action (the Slice menu's mode sentence) is
    /// outlived and will not interrupt this newer one's answer (#1117, repair
    /// round 3).
    /// </summary>
    public void NoteOperatorKey() => _noise?.NoteOperatorAction("a key was pressed");

    /// <summary>
    /// Jump directly to a specific mode.
    /// Called from KeyCommands direct mode handlers (Alt+U, Alt+L, Alt+C).
    /// </summary>
    /// <remarks>
    /// The mode is checked against the radio's own list
    /// (<see cref="Radios.ModeCycle.KnownModes"/>, the one definition the
    /// cycle and the Mode menu use). A mode the radio has not listed is
    /// refused and said so, never written:
    /// the 8600 lists no DSB, and a DSB written anyway was answered with
    /// another mode while the app named the one it asked for.
    /// </remarks>
    public void SetMode(string mode)
    {
        if (RigControl == null || !_radioPowerOn) return;
        if (HomeRadioFell) { SayNoRadioForKey(); return; }

        if (!Radios.ModeCycle.Contains(Radios.ModeCycle.KnownModes(RigControl.RadioModeList), mode))
        {
            // DRAFT PROSE.
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("settings.mode.not_on_radio", ("mode", Radios.ModeWords.Spoken(mode))),
                Radios.Speech.SpeechIntent.Latest, VerbosityLevel.Terse,
                subject: Radios.Speech.SpeechSubject.ValueField("Mode"));
            return;
        }

        if (!RigControl.Transmit && string.Equals(RigControl.ReceiveSliceMode, mode, StringComparison.OrdinalIgnoreCase))
        {
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("connect.home.already_in_mode", ("mode", Radios.ModeWords.Spoken(mode))),
                VerbosityLevel.Terse, true);
            return;
        }
        if (TryChooseMode(mode))
            Radios.ScreenReaderOutput.Speak(Radios.ModeWords.Spoken(mode), VerbosityLevel.Terse, true);
    }

    #endregion

    #region SmartLink & Auto-Connect Management

    /// <summary>
    /// Show the SmartLink Account Manager dialog.
    /// Works without a radio connection — manages saved accounts (view, rename, delete).
    /// </summary>
    public void ShowSmartLinkAccountManager() => ShowSmartLinkAccountManager(owner: null);

    /// <summary>
    /// Show the SmartLink Account Manager dialog as a modal window owned by
    /// <paramref name="owner"/> (#1233). Connect to Radio's Switch Account
    /// passes itself, so the accounts sit in their own window OVER the picker,
    /// and Cancel names the way back to it. Null keeps the shell as the owner,
    /// as from the Radio menu.
    /// </summary>
    public void ShowSmartLinkAccountManager(Window? owner)
    {
        // The SHARED manager, never a fresh instance: a private copy here is
        // how Reset Sign-In got silently undone on 2026-08-06 — the rig's
        // in-memory tokens survived the on-disk clear and re-saved themselves.
        var mgr = Radios.FlexBase.SharedAccountManager;

        while (true)
        {
            var defaultEmail = GetDefaultSmartLinkEmail?.Invoke() ?? "";
            var callbacks = new Dialogs.SmartLinkAccountCallbacks
            {
                // Default first, then friendly name — an order the operator
                // chose. Ordering by LastUsed put another operator's account
                // on top of the very screen showing Noel's as default
                // (2026-08-10): two answers, inches apart. LastUsed is still
                // displayed per account; it just no longer drives position.
                GetAccounts = () => mgr.Accounts
                    .OrderByDescending(a => a.Email.Equals(defaultEmail, StringComparison.OrdinalIgnoreCase))
                    .ThenBy(a => a.FriendlyName, StringComparer.CurrentCultureIgnoreCase)
                    .Select(a => new Dialogs.SmartLinkAccountInfo
                    {
                        FriendlyName = a.FriendlyName,
                        Email = a.Email,
                        LastUsed = a.LastUsed,
                        AccountData = a,
                        IsDefault = a.Email.Equals(defaultEmail, StringComparison.OrdinalIgnoreCase),
                        AutoStartRemote = a.AutoStartRemote,
                        ConnectionTier = a.ConnectionMode,
                        TierChosen = a.TierChosen
                    }).ToList(),
                RenameAccount = (oldName, newName) => mgr.RenameAccount(oldName, newName),
                DeleteAccount = (name) => { mgr.DeleteAccount(name); },
                ResetAccountSignIn = (name) => mgr.ResetAccountSignIn(name),
                // Start Fresh goes through the SAME shared manager as Reset
                // Sign-In — a private manager instance is how Reset Sign-In
                // got silently undone on 2026-08-06 (the rig's in-memory
                // tokens re-saved themselves over the on-disk clear).
                StartFreshAllAccounts = () => mgr.ResetAllSignIns(),
                SetAutoStartRemote = (name, enabled) =>
                {
                    var acct = mgr.Accounts.FirstOrDefault(a =>
                        a.FriendlyName.Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (acct == null) return;
                    acct.AutoStartRemote = enabled;
                    mgr.SaveAccounts();
                },
                ScreenReaderSpeak = (msg, interrupt) => Radios.ScreenReaderOutput.Speak(msg, interrupt),
                // Each account's tier is edited here, offline (the tiers work,
                // decision 8), through the shared manager, as the operator's choice.
                SetConnectionTier = (email, tier) => mgr.ChooseConnectionMode(email, tier)
            };

            var dialog = new Dialogs.SmartLinkAccountDialog(callbacks);
            if (owner != null)
            {
                // Each pass of this loop (after a sign-in, the window opens
                // again) is owned by the same window (#1233).
                dialog.Owner = owner;
                dialog.ReturnsToConnect = owner is Dialogs.RigSelectorDialog;
            }
            var result = dialog.ShowDialog();

            if (result != true)
                break;

            if (dialog.NewLoginRequested)
            {
                var signedIn = RunNativeSignInFlow(mgr, prefillEmail: "");
                if (signedIn != null)
                    PropagateMidSessionSignIn(signedIn);
                continue;
            }

            if (dialog.CreateAccountRequested)
            {
                // Native signup — the hosted page's signup link half-works
                // (creates the account, then fails its redirect and reports
                // failure), so JJ Flex owns the whole journey: create, then
                // flow straight into sign-in with the new email prefilled.
                var signup = new Dialogs.SmartLinkSignUpDialog(mgr);
                if (signup.ShowDialog() == true && !string.IsNullOrEmpty(signup.SignedUpEmail))
                {
                    var signedIn = RunNativeSignInFlow(mgr, signup.SignedUpEmail);
                    if (signedIn != null)
                        PropagateMidSessionSignIn(signedIn);
                }
                continue;
            }

            // Use Now: session-only override, saved default untouched.
            if (dialog.UseOnceRequested && dialog.SelectedAccountData is Radios.SmartLinkAccount useAcct)
            {
                Tracing.TraceLine($"ShowSmartLinkAccountManager: use-now for {useAcct.Email} (default unchanged)", TraceLevel.Info);
                SetSessionSmartLinkAccount?.Invoke(useAcct.Email);
                System.Threading.Tasks.Task.Delay(200).ContinueWith(_ =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        Radios.ScreenReaderOutput.Speak(
                            Radios.Lexicon.Get("connect.smartlink.using_for_session",
                                ("account", useAcct.FriendlyName)),
                            VerbosityLevel.Critical, true);
                    });
                });
                break;
            }

            // User selected an existing account — save as default
            Tracing.TraceLine($"ShowSmartLinkAccountManager: result={result}, SelectedAccountData={dialog.SelectedAccountData?.GetType()?.Name ?? "null"}, NewLogin={dialog.NewLoginRequested}", TraceLevel.Info);
            if (dialog.SelectedAccountData is Radios.SmartLinkAccount selectedAcct)
            {
                SaveDefaultSmartLinkAccount?.Invoke(selectedAcct.Email);
                // Speech gets swallowed by the focus changes that follow the
                // dialog closing, so this is deliberately delayed rather than
                // spoken inline. (It never "used Tolk directly" as the previous
                // comment claimed — it has always gone through
                // ScreenReaderOutput; the delay is the whole mechanism.)
                System.Threading.Tasks.Task.Delay(200).ContinueWith(_ =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        Radios.ScreenReaderOutput.Speak(
                            Radios.Lexicon.Get("connect.smartlink.default_account_set",
                                ("account", selectedAcct.FriendlyName)),
                            VerbosityLevel.Critical, true);
                    });
                });
            }
            break;
        }
    }

    /// <summary>
    /// The native-first sign-in flow shared by New Login and Create Account
    /// (2026-08-06): the native password form leads; the WebView2 browser page
    /// survives only as the MFA / Use-Browser-Instead fallback. Returns the
    /// signed-in account (saved when Remember was checked, unsaved otherwise),
    /// or null when the user backed out.
    /// </summary>
    private Radios.SmartLinkAccount? RunNativeSignInFlow(Radios.SmartLinkAccountManager mgr, string prefillEmail)
    {
        using (var native = new Radios.SmartLinkLoginForm(mgr, prefillEmail))
        {
            var nativeResult = native.ShowDialog();
            if (nativeResult == System.Windows.Forms.DialogResult.OK
                && !string.IsNullOrEmpty(native.IdToken))
            {
                var nativeFriendly =
                    !string.IsNullOrEmpty(native.FriendlyName) ? native.FriendlyName :
                    !string.IsNullOrEmpty(native.Email) ? native.Email :
                    "SmartLink Account";
                var account = new Radios.SmartLinkAccount
                {
                    FriendlyName = nativeFriendly,
                    Email = native.Email,
                    IdToken = native.IdToken,
                    RefreshToken = native.RefreshToken,
                    ExpiresAt = DateTime.UtcNow.AddSeconds(native.ExpiresIn),
                    LastUsed = DateTime.UtcNow
                };

                if (!native.RememberSignIn)
                {
                    // Adding an account to the SAVED list while asking not to
                    // remember it is a contradiction — honor the checkbox and
                    // explain. The sign-in itself still counts for this session.
                    Radios.ScreenReaderOutput.Speak(
                        Radios.Lexicon.Get("connect.smartlink.signed_in_not_remembered"),
                        VerbosityLevel.Terse, true);
                    return account;
                }

                mgr.SaveAccount(account);
                Radios.ScreenReaderOutput.Speak(
                    Radios.Lexicon.Get("connect.smartlink.account_saved", ("account", nativeFriendly)),
                    VerbosityLevel.Terse, true);
                return account;
            }
            if (nativeResult != System.Windows.Forms.DialogResult.Retry)
            {
                Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.smartlink.sign_in_cancelled"), VerbosityLevel.Terse, true);
                return null;
            }
        }

        // Fallback: Auth0 PKCE flow via WPF AuthDialog (browser)
        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.smartlink.opening_login"), VerbosityLevel.Terse, true);
        var authDialog = new Dialogs.AuthDialog(
            trace: (msg, level) => JJTrace.Tracing.TraceLine(msg, (System.Diagnostics.TraceLevel)level),
            screenReaderSpeak: (msg, interrupt) => Radios.ScreenReaderOutput.Speak(msg, interrupt));
        authDialog.ForceNewLogin = true;

        if (authDialog.ShowDialog() == true && !string.IsNullOrEmpty(authDialog.IdToken))
        {
            var friendlyName = !string.IsNullOrEmpty(authDialog.Email)
                ? authDialog.Email
                : Radios.Lexicon.Get("connect.smartlink.default_friendly_name");

            var newAccount = new Radios.SmartLinkAccount
            {
                FriendlyName = friendlyName,
                Email = authDialog.Email,
                IdToken = authDialog.IdToken,
                RefreshToken = authDialog.RefreshToken,
                ExpiresAt = DateTime.UtcNow.AddSeconds(authDialog.ExpiresIn),
                LastUsed = DateTime.UtcNow
            };

            mgr.SaveAccount(newAccount);
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("connect.smartlink.account_saved", ("account", friendlyName)),
                VerbosityLevel.Terse, true);
            return newAccount;
        }

        Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.smartlink.login_cancelled"), VerbosityLevel.Terse, true);
        return null;
    }

    /// <summary>
    /// Mid-session sign-in propagation (found live 2026-08-04): a New Login
    /// while a radio is connected used to change nothing — FlexBase only loads
    /// its account during connect, so the Register button stayed grayed with
    /// "no account signed in" and the only recourse was restarting the app.
    /// Load the fresh account into the live rig, clear the per-run
    /// already-suggested guard for this radio, and re-run the registration
    /// suggestion so the advisory chain reflects the new reality.
    /// </summary>
    private void PropagateMidSessionSignIn(Radios.SmartLinkAccount account)
    {
        var rig = RigControl;
        if (rig == null || !rig.IsConnected) return;

        if (!rig.AdoptSignedInAccount(account))
        {
            Tracing.TraceLine($"PropagateMidSessionSignIn: adopt failed for {account.Email}", TraceLevel.Warning);
            return;
        }
        Tracing.TraceLine($"PropagateMidSessionSignIn: live rig now using {account.Email}", TraceLevel.Info);

        // Signing in changes the answer to "is this radio registered to the
        // signed-in account" — let both advisory guards re-ask.
        string serial = rig.SelectedRadioSerial ?? string.Empty;
        if (serial.Length > 0) _registrationSuggestedSerials.Remove(serial);
        _smartLinkSetupSuggested = false;

        _ = SuggestRegistrationIfUnregisteredAsync();
    }

    /// <summary>Show the MultiFlex client management dialog.</summary>
    public void ShowMultiFlexDialog()
    {
        if (RigControl == null || !RadioIsOnHome)
        {
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.home.multiflex_needs_radio"), VerbosityLevel.Critical, true);
            return;
        }

        var rig = RigControl;

        var callbacks = new Dialogs.MultiFlexCallbacks
        {
            GetClients = () =>
            {
                return rig.GetGuiClients().Select(row => new Dialogs.MultiFlexClientInfo(row)).ToList();
            },
            ClientInformationUnavailable = () => rig.ClientInformationUnavailable,
            DisconnectClient = (handle) => rig.DisconnectGuiClient(handle),
            SubscribeClientListChanged = h => rig.GuiClientChanged += h,
            UnsubscribeClientListChanged = h => rig.GuiClientChanged -= h
        };

        var dialog = new Dialogs.MultiFlexDialog(callbacks);
        dialog.ShowDialog();
    }

    // --- Auto-Connect callbacks (wired from ApplicationEvents.vb) ---

    /// <summary>Returns whether auto-connect is globally enabled.</summary>
    public Func<bool>? IsAutoConnectEnabled { get; set; }

    /// <summary>Returns the configured auto-connect radio name, or null if none.</summary>
    public Func<string?>? GetAutoConnectRadioName { get; set; }

    /// <summary>Sets the global auto-connect enabled flag and saves.</summary>
    public Action<bool>? SetAutoConnectEnabled { get; set; }

    /// <summary>Clears the auto-connect radio config and saves.</summary>
    public Action? ClearAutoConnectRadio { get; set; }

    /// <summary>
    /// Toggle the global auto-connect enabled flag.
    /// Returns speech message for caller to announce after menu closes.
    /// </summary>
    public string? ToggleAutoConnect()
    {
        if (IsAutoConnectEnabled == null || SetAutoConnectEnabled == null) return null;

        bool newState = !IsAutoConnectEnabled();
        SetAutoConnectEnabled(newState);
        // Sprint 32 Track E, #128. Both roads (menu item and the Radio menu
        // entry) return through here, so the tone lands whichever was used.
        EarconPlayer.ToggleTone(newState);
        return newState ? "Auto-connect enabled" : "Auto-connect disabled";
    }

    /// <summary>
    /// Clear the auto-connect radio configuration.
    /// Returns speech message for caller to announce after menu closes.
    /// </summary>
    public string? ClearAutoConnect()
    {
        if (ClearAutoConnectRadio == null) return null;

        string? radioName = GetAutoConnectRadioName?.Invoke();
        if (string.IsNullOrEmpty(radioName))
        {
            return "No auto-connect radio configured";
        }

        ClearAutoConnectRadio();
        return $"Auto-connect to {radioName} cleared";
    }

    #endregion

    #region Form1 Compatibility — Phase 9.1

    /// <summary>
    /// Display the key commands help dialog.
    /// Matches Form1.DisplayHelp().
    /// </summary>
    public void DisplayHelp()
    {
        // Context-sensitive help: check what has focus and show help dialog
        if (FreqOut.IsKeyboardFocusWithin)
        {
            var field = FreqOut.GetFocusedField();
            if (field?.HelpItems != null && field.HelpItems.Count > 0)
            {
                var dialog = new Dialogs.ShowHelpDialog
                {
                    Title = Radios.Lexicon.Get("help.field.window_title",
                        ("label", field.Label ?? field.Key)),
                    HelpTitle = Radios.Lexicon.Get("help.field.heading",
                        ("label", field.Label ?? field.Key)),
                    HelpItems = field.HelpItems
                };
                dialog.ShowDialog();
                return;
            }
        }

        if (FieldsPanel.IsKeyboardFocusWithin)
        {
            var dialog = new Dialogs.ShowHelpDialog
            {
                Title = Radios.Lexicon.Get("help.value_field.window_title"),
                HelpText = Radios.Lexicon.Get("help.value_field.body")
            };
            dialog.ShowDialog();
            return;
        }

        // Fall back to Command Finder
        ShowCommandFinder();
    }

    public void ShowCommandFinder()
    {
        var items = GetCommandFinderItemsCallback?.Invoke() ?? new List<Dialogs.CommandFinderItem>();
        var dialog = new Dialogs.CommandFinderDialog
        {
            GetCommands = () => items,
            ExecuteCommand = (tag) => ExecuteCommandCallback?.Invoke(tag),
            SpeakText = (msg) => Radios.ScreenReaderOutput.Speak(msg),
            CurrentMode = ActiveUIMode.ToString()
        };
        dialog.ShowDialog();
    }

    /// <summary>
    /// Handle calibration reference entered via JJ Ctrl+F frequency input.
    /// Delegates to FreqOutHandlers if available, otherwise handles directly.
    /// </summary>
    public void HandleCalibrationFromFreqInput(string calibRef)
    {
        if (_freqOutHandlers != null)
        {
            // Use the existing handler which manages config, sounds, and speech
            _freqOutHandlers.HandleCalibrationPublic(calibRef);
        }
        else
        {
            // No handler — just play confirmation and speak
            CalibrationEngine.PlayVerificationTone(calibRef);
            Radios.ScreenReaderOutput.Speak(Radios.Lexicon.Get("connect.home.calibration_accepted"), Radios.VerbosityLevel.Critical, true);
        }
    }

    /// <summary>
    /// Show the Earcon Scratchpad — the audio bench. Also reachable from the
    /// Audio menu, and by typing "cqtest" into Ctrl+F.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>This deliberately does NOT mute the radio (#138).</b> It used to,
    /// muting the slice on the way in and restoring on the way out, on the
    /// reasoning that you cannot hear a quiet earcon over band noise. That was
    /// right when the scratchpad only played a sound so you could confirm it
    /// existed. It stopped being right when the scratchpad became the bench for
    /// deciding whether an earcon is AUDIBLE ENOUGH — because the thing it has
    /// to be audible over is exactly the receive audio the mute was removing.
    /// Judging an alert against silence and then shipping it into a pileup is
    /// how an alert that tests fine turns out to be inaudible in use.
    /// </para>
    /// <para>
    /// The operator's own mute is theirs either way: the universal <c>M</c>
    /// toggles the active slice and <c>Shift+M</c> every slice, and unlike this
    /// method they leave the radio in the state the operator chose rather than
    /// in the state a dialog chose for them.
    /// The Audio menu route never muted, so the two ways in now behave the
    /// same, which they did not before.
    /// </para>
    /// </remarks>
    public void ShowEarconScratchpad()
    {
        var dialog = new Dialogs.EarconScratchpadDialog();
        dialog.ShowDialog();
    }

    /// <summary>
    /// Bring the main window to front and focus the frequency display.
    /// Matches Form1.gotoHome().
    /// </summary>
    public void gotoHome()
    {
        FocusHome();
    }

    /// <summary>
    /// Callback to rebuild the native menu bar after radio connects.
    /// Set by ShellForm after creating NativeMenuBar.
    /// </summary>
    public Action? RebuildMenuCallback { get; set; }

    /// <summary>
    /// Open the Settings dialog on a named tab ("Radio Setup", ...).
    /// Set by BridgeForm; advisory dialogs use it for their action buttons.
    /// </summary>
    public Action<string>? OpenSettingsCallback { get; set; }

    /// <summary>
    /// Rebuild the ScreenFields/Operations menus with live DSP controls.
    /// Called from PowerNowOn after the radio is ready.
    /// </summary>
    public void SetupOperationsMenu()
    {
        // Wording matters: since Sprint 42 Track D the callback QUEUES a
        // coalesced rebuild rather than running one inline, so this line must
        // not claim the rebuild happened here — NativeMenuBar.ApplyUIMode's
        // own trace marks the actual rebuild.
        Tracing.TraceLine("MainWindow.SetupOperationsMenu: requesting menu rebuild", TraceLevel.Info);
        RebuildMenuCallback?.Invoke();
    }

    #region StatusBar + ScanTimer — Sprint 10 Phase 10.1

    /// <summary>
    /// Write a named field to the WPF StatusBar.
    /// Replaces Form1.StatusBox.Write(key, value) — the RadioBoxes.MainBox API.
    /// Supported keys: "Power", "Memory", "Scan", "LogFile" (matching StatusBar TextBlocks).
    /// </summary>
    public void WriteStatus(string key, string value)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => WriteStatus(key, value));
            return;
        }

        switch (key)
        {
            case "Power":
                StatusPower.Text = value;
                break;
            case "Memories":
                StatusMemory.Text = value;
                break;
            case "Scan":
                StatusScan.Text = value;
                break;
            case "LogFile":
                StatusLogFile.Text = value;
                break;
            case "Knob":
                // Knob status not in current StatusBar layout — ignore for now
                break;
            default:
                Tracing.TraceLine($"MainWindow.WriteStatus: unknown key '{key}'", TraceLevel.Warning);
                break;
        }
    }

    /// <summary>
    /// Scan timer — DispatcherTimer replacing Form1.ScanTmr (WinForms Timer).
    /// Used by scan.vb and MemoryScan.vb via globals.scanTimer property.
    /// </summary>
    private DispatcherTimer? _scanTimer;

    /// <summary>
    /// Gets the scan timer, creating it on first access.
    /// Tick event fires ScanTimerTick which the main app wires to
    /// scan.ScanTimer_Tick / MemoryScan.ScanTimer_Tick (replaces Form1 Handles clause).
    /// </summary>
    public DispatcherTimer ScanTimer
    {
        get
        {
            if (_scanTimer == null)
            {
                _scanTimer = new DispatcherTimer();
                _scanTimer.Interval = TimeSpan.FromMilliseconds(500); // default, overridden by scan code
                _scanTimer.Tick += (s, e) => ScanTimerTick?.Invoke(s, e);
            }
            return _scanTimer;
        }
    }

    /// <summary>
    /// Event raised on each scan timer tick. Wire this in ApplicationEvents.vb to dispatch
    /// to scan.ScanTimer_Tick or MemoryScan.ScanTimer_Tick based on scanstate.
    /// </summary>
    public event EventHandler? ScanTimerTick;

    /// <summary>
    /// Whether the scan timer is currently running.
    /// Replaces Form1.ScanTmr.Enabled check in globals.ScanInProcess.
    /// </summary>
    public bool ScanTimerEnabled
    {
        get => _scanTimer?.IsEnabled ?? false;
        set
        {
            if (value)
                ScanTimer.Start();
            else
                _scanTimer?.Stop();
        }
    }

    #endregion

    /// <summary>
    /// Enter Logging Mode with the log entry pre-filled from a station lookup.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>#310.</b> This replaces <c>HandleLogContactResult</c>, whose whole
    /// body was a trace line saying "wiring in Phase 9.5". The Log Contact
    /// button in Station Lookup works and always did — it sets
    /// <c>WantsLogContact</c> and fills <c>LookupData</c> — and nothing read
    /// either, so pressing it did nothing at all.
    /// </para>
    /// <para>
    /// It takes the values rather than reaching for the lookup window because
    /// that window is owned by the VB side, which is also where the old call
    /// site lived. Form1's version went through
    /// <c>LoggingLogPanel.PreFillFromLookup</c>; that interface has no
    /// implementation any more, so this uses <c>SetFieldText</c> on the live
    /// control, whose field names are the same set.
    /// </para>
    /// <para>
    /// Deliberately silent about the values. Focus lands on the Call Sign box
    /// and the screen reader reads it with the callsign already in it —
    /// speaking them as well would say everything twice, and Form1 carried the
    /// same note.
    /// </para>
    /// </remarks>
    public void PreFillLogEntryFromLookup(string callSign, string name, string qth,
                                          string state, string grid)
    {
        if (ActiveUIMode != UIMode.Logging) EnterLoggingMode();

        LoggingLogEntry.SetFieldText("CALL", callSign ?? "");
        LoggingLogEntry.SetFieldText("NAME", name ?? "");
        LoggingLogEntry.SetFieldText("QTH", qth ?? "");
        LoggingLogEntry.SetFieldText("STATE", state ?? "");
        LoggingLogEntry.SetFieldText("GRID", grid ?? "");

        LoggingLogEntry.FocusCallSign();
        Tracing.TraceLine("MainWindow.PreFillLogEntryFromLookup: filled from station lookup",
            TraceLevel.Info);
    }

    /// <summary>
    /// Public power-off entry point — callable from VB side.
    /// Matches Form1.powerNowOff().
    /// </summary>
    public void powerNowOff()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(powerNowOff);
            return;
        }
        // #564: its callers are the confirmed restart routes. The restart is
        // held for this connection: a local restart's disconnect ends the
        // command loop, whose own power-off notice follows this one.
        _powerOffCauses.RestartConfirmed(RigControl);
        PowerNowOffInternal();
    }

    /// <summary>
    /// Toggle focus between the log pane and the radio pane in Logging Mode.
    /// F6, the primary navigation key of the mode.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>#310.</b> This was a stub whose whole body traced "wiring in Phase
    /// 9.5" — a phase the sprint numbering walked past long ago — so F6
    /// dispatched correctly, reached the handler, and did nothing. That is the
    /// no-silent-keystrokes rule in its worst form: an unbound key tells you
    /// so, while a key bound to a stub is indistinguishable from a key that
    /// worked and had no effect, which is indistinguishable from a radio that
    /// ignored you. The keyboard reference has documented F6 the whole time.
    /// </para>
    /// <para>
    /// Both targets exist and always did. <c>Form1</c> and <c>RadioPane.vb</c>
    /// were deleted in Sprint 11 but they were REPLACED, not dropped —
    /// <c>LoggingRadioPane</c> and <c>LoggingLogEntry</c> are named controls in
    /// MainWindow.xaml with accessible names, and both expose a public focus
    /// entry point. <c>RadioPaneControl.FocusFirst</c>'s own doc comment says
    /// "Called by F6 pane-switching logic", which nothing had ever done.
    /// </para>
    /// <para>
    /// Only the destination is announced, not both panes: the arrival is what
    /// the operator does not otherwise know. FreqBox announces itself on
    /// focus, so the radio side would be said twice — Form1 carried the same
    /// note.
    /// </para>
    /// </remarks>
    public void ToggleLoggingPaneFocusForHotkey()
    {
        if (ActiveUIMode != UIMode.Logging)
        {
            // Reachable: the command is also in the Command Finder and the
            // Hotkey Editor, both of which will happily run it from anywhere.
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("logging.pane.only_in_logging_mode"),
                VerbosityLevel.Critical, true);
            return;
        }

        if (LoggingRadioPane.IsKeyboardFocusWithin)
        {
            LoggingLogEntry.FocusCallSign();
            Radios.ScreenReaderOutput.Speak(
                Radios.Lexicon.Get("logging.pane.log_entry"), VerbosityLevel.Terse, true);
        }
        else
        {
            LoggingRadioPane.FocusFirst();
        }
    }

    // LogCharacteristicsForHotkey and OpenFullLogEntryForHotkey WERE HERE AND
    // ARE DELETED (#310). Both were bodies of one trace line reading "stub —
    // wiring in Phase 9.5", and both had a working implementation on the VB
    // side the entire time: ShowLogCharacteristicsDialog and
    // OpenFullLogEntryForm in globals.vb, which the two callouts now call
    // directly. Nothing here to hold an implementation, so nothing here.
    //
    // They were left pointing at a "Phase 9.5" the sprint numbering walked
    // past long ago, and NativeMenuBar had already worked around them: the
    // Logging menu's Log Characteristics item is deliberately routed to
    // CommandValues.LogFileName with a comment saying the other command
    // "dead-ends in the same kind of MainWindow stub — don't wire it". The
    // workaround can go now; the comment is corrected with it.

    /// <summary>
    /// LogPanel bridge for KeyCommands access.
    /// Set by the main app when the logging panel is created.
    /// Phase 9.5: Move LogPanel creation to MainWindow.
    /// </summary>
    public ILogPanelCommands? LoggingLogPanel { get; set; }

    /// <summary>
    /// WinForms-compatible Visible property.
    /// Maps to WPF Visibility for KeyCommands.vb compatibility.
    /// </summary>
    public bool Visible
    {
        get => Visibility == Visibility.Visible;
        set => Visibility = value ? Visibility.Visible : Visibility.Hidden;
    }

    /// <summary>
    /// WinForms-compatible BringToFront.
    /// Focuses this control; the parent ShellForm handles window activation.
    /// </summary>
    public new void BringToFront()
    {
        Focus();
    }

    #endregion
}
