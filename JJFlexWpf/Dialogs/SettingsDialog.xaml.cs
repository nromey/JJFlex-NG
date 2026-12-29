using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Radios;

namespace JJFlexWpf.Dialogs
{
    public partial class SettingsDialog : JJFlexDialog
    {
        private readonly PttConfig _pttConfig;
        private readonly LicenseConfig _licenseConfig;
        private readonly AudioOutputConfig _audioConfig;
        private (string, string)[] _countryMap = Array.Empty<(string, string)>();

        /// <summary>Config directory for per-operator file storage (filter presets, etc.).</summary>
        public string? ConfigDirectory { get; set; }

        /// <summary>Current operator name for per-operator file naming.</summary>
        public string? OperatorName { get; set; }

        /// <summary>
        /// Connected radio, used by the Network tab to configure SmartLink port forwarding.
        /// Set by NativeMenuBar after construction. Setter refreshes the Network tab UI.
        /// </summary>
        private FlexBase? _rig;
        public FlexBase? Rig
        {
            get => _rig;
            set { _rig = value; NoteFilledFrom(value); RefreshNetworkTabFromRig(); RefreshRadioSetupTab(); RefreshAudioTabFromRig(); RefreshKeyerSpeedFromRig(); }
        }

        /// <summary>
        /// Category-list navigation (Sprint 32 Track G, task #134). Owns the
        /// list contents, the two-way sync with SettingsTabs, and the
        /// Ctrl+Tab / Ctrl+Shift+Tab pair. Held so deep links can ask it to put
        /// focus on the category they just selected.
        /// </summary>
        private CategoryNavigator? _categories;

        /// <summary>
        /// Put focus on the selected category in the list, announcing where the
        /// operator has landed.
        /// </summary>
        /// <remarks>
        /// Deep links used to call <c>TabItem.Focus()</c> for this, which
        /// worked while the tab strip was a real focusable visual. The strip is
        /// templated away now, so that call would silently do nothing and the
        /// operator would arrive with no evidence they were anywhere but plain
        /// Settings. Every deep link routes through here instead.
        /// </remarks>
        public bool FocusCategory() => _categories?.FocusSelectedCategory() ?? false;

        /// <summary>
        /// Settings opens on the category list.
        /// </summary>
        /// <remarks>
        /// Naming the target rather than letting the base walk tab order, for
        /// the reason RemoveRadioDialog names its own: the walk lands on
        /// whatever happens to be first today. Here it landed on the OK button,
        /// which is a strange first thing to hear from a dialog holding eleven
        /// categories of settings. Landing on the list answers "where am I and
        /// what else is there" in one announcement.
        /// </remarks>
        protected override void FocusFirstControl()
        {
            if (FocusCategory()) return;
            base.FocusFirstControl();
        }

        /// <summary>
        /// Select a tab by its XAML header text ("Radio Setup", "Network", ...)
        /// before the dialog is shown, so advisories and other deep links can
        /// open Settings already sitting on the relevant tab instead of handing
        /// the user directions to it.
        /// </summary>
        public bool SelectTabByHeader(string header)
        {
            foreach (var item in SettingsTabs.Items)
            {
                if (item is TabItem tab
                    && string.Equals(tab.Header as string, header, StringComparison.OrdinalIgnoreCase))
                {
                    SettingsTabs.SelectedItem = tab;
                    return true;
                }
            }
            return false;
        }

        // Tuning step results (read after DialogResult == true)
        public int CoarseTuneStep { get; private set; }
        public int FineTuneStep { get; private set; }
        public bool BandMemoryEnabled { get; private set; }

        // The step options this dialog shows.
        //
        // THEY ARE NO LONGER THIS DIALOG'S OWN LIST (#302, 2026-08-27). They
        // used to be two private static arrays holding 1/2/5 kHz and
        // 5/10/100 Hz. The moment a key could size the step from the Home
        // surface, that private list became a second vocabulary with a real
        // bite: an operator who set 10 kHz with the arrows, then opened
        // Settings, would have seen a combo with no matching item — which
        // falls back to index 0 — and pressing OK would have silently reset
        // their step to 1 kHz. Same table as the ladder keys and the picker,
        // widened to hold the current value even if it came from somewhere
        // else entirely.
        private readonly IReadOnlyList<TuningSteps.Choice> _coarseStepOptions;
        private readonly IReadOnlyList<TuningSteps.Choice> _fineStepOptions;

        /// <summary>
        /// The licence class list's position as last committed (#1309, folding
        /// in #1281): its position when the dialog opened, then wherever Apply
        /// or OK last wrote the class into the licence settings. A commit writes
        /// the class only when the list was moved off it, so an untouched License
        /// tab never rewrites a stored class, and a second commit after Apply is
        /// judged against what Apply wrote (repair round 1 of junk box batch 31:
        /// it was judged against the opening position, so Novice, Extra and
        /// Apply, then Novice and OK, kept Extra under a list showing Novice).
        /// -1 when nothing was selected.
        /// </summary>
        private int _licenseClassIndexCommitted = -1;

        /// <summary>The operator chose a verbosity in this dialog (#1014, repair round 3).</summary>
        private bool _verbosityChosenHere;
        private bool _showingVerbosity;

        private void SpeechVerbosityCombo_ChosenHere(object sender, SelectionChangedEventArgs e)
        {
            if (!_showingVerbosity) _verbosityChosenHere = true;
        }

        /// <summary>
        /// The verbosity a Settings commit writes (#1014, repair round 3): the
        /// combo's level when the operator chose one in this dialog, otherwise
        /// the live level, so an untouched combo showing the level Settings
        /// opened with never puts it back over a newer choice made with the
        /// verbosity key. Pure.
        /// </summary>
        internal static int VerbosityToCommit(bool chosenHere, int comboIndex, VerbosityLevel live) =>
            chosenHere ? comboIndex : (int)live;

        /// <summary>The verbosity a commit puts in <paramref name="config"/>. Untouched, it is no change to save (#1583).</summary>
        internal static void PutVerbosity(AudioOutputConfig config, bool chosenHere, int comboIndex, VerbosityLevel live)
        {
            config.SpeechVerbosity = VerbosityToCommit(chosenHere, comboIndex, live);
            config.NoteCommitted(nameof(config.SpeechVerbosity), chosenHere);
        }

        /// <summary>The offer to save the station on disconnect as this dialog showed it, or last committed it.</summary>
        private bool _stationSaveOfferShown;

        /// <summary>
        /// The offer a commit puts in <paramref name="config"/> (the Windows account's value) and in the operator's
        /// own file. Untouched, the operator's file is left alone, and the account's value is the live one and no
        /// change to save: either can hold another copy's newer choice (#1583).
        /// </summary>
        /// <returns>What the box showed at this commit, for the next one to compare with.</returns>
        internal static bool PutStationSaveOffer(AudioOutputConfig config, bool shown, bool ticked)
        {
            config.OfferStationSaveOnDisconnect = ticked != shown ? ticked : Radios.StationSaveOffer.AccountValue;
            config.NoteCommitted(nameof(config.OfferStationSaveOnDisconnect), chosen: ticked != shown);
            // #1113: the operator in use's own setting, written now (with no operator, the account value).
            if (ticked != shown) Radios.FlexBase.OfferStationSaveOnDisconnect = ticked;
            return ticked;
        }

        /// <summary>The level this commit writes, from this dialog's own record of a choice (#1014).</summary>
        internal int VerbosityForThisCommit(int comboIndex, VerbosityLevel live) =>
            VerbosityToCommit(_verbosityChosenHere, comboIndex, live);

        /// <summary>
        /// A commit has been applied and saved (#1014, repair round 4, Codex's
        /// blocker): the choice it carried is spent, so only a level chosen in
        /// this dialog since then counts at the next Apply or OK. Until this,
        /// Apply Terse, then the verbosity key to Off with Settings still open,
        /// then Apply or OK for another field wrote Terse back over Off.
        /// Called after <see cref="SettingsApplied"/>, the commit's application
        /// and save; a commit that stops before it leaves the choice standing.
        /// </summary>
        internal void VerbosityCommitted()
        {
            if (!_verbosityChosenHere) return;
            _verbosityChosenHere = false;
            JJTrace.Tracing.TraceLine("Settings: the verbosity chosen here was applied and saved; only a later choice here counts at the next commit",
                System.Diagnostics.TraceLevel.Info);
        }

        private static readonly string[] MeterPresetOptions =
        {
            "RX Monitor", "TX Monitor", "Full Monitor"
        };

        public SettingsDialog(
            PttConfig pttConfig,
            int currentCoarseStep,
            int currentFineStep,
            LicenseConfig? licenseConfig = null,
            AudioOutputConfig? audioConfig = null)
        {
            _pttConfig = pttConfig;
            _pttAtOpen = pttConfig?.Snapshot() ?? "";
            _licenseConfig = licenseConfig ?? new LicenseConfig();
            _audioConfig = audioConfig ?? new AudioOutputConfig();
            CoarseTuneStep = currentCoarseStep;
            FineTuneStep = currentFineStep;
            _coarseStepOptions = TuningSteps.ChoicesIncluding(TuningSteps.Coarse, currentCoarseStep);
            _fineStepOptions = TuningSteps.ChoicesIncluding(TuningSteps.Fine, currentFineStep);
            BandMemoryEnabled = pttConfig.BandMemoryEnabled;

            InitializeComponent();

            // The PC-audio status line explains the checkbox directly above it,
            // so it belongs to that checkbox rather than to the tab order
            // (#211). Ctrl+F1 on the checkbox now reads what it does AND what
            // it is doing right now, and the sentence no longer sits between
            // the operator and the next control.
            //
            // The two other read-only lines on this dialog — the Radio Outputs
            // advisory and the Radio Profile status — are deliberately still
            // tab stops. Both are SECTION signposts rather than notes about a
            // control: the Radio Outputs advisory exists to say why the panel
            // beneath it is empty, which is exactly when there is no control
            // to hang it on, and the profile status reports the outcome of the
            // whole tab. Text that is the only carrier of its information stays
            // reachable — the same rule DecorativeText states from the other
            // side.
            JJFlexHelp.SetNoteFor(PcAudioStatusText, PcAudioCheck);
            // With no radio the button stands where the checkbox was, and the same
            // status line explains it (#694).
            JJFlexHelp.SetNoteFor(PcAudioStatusText, PcAudioForARadioButton);

            // Category navigation (task #134). Attached before anything else
            // touches SettingsTabs, so a tab selected later in this
            // constructor — or by SelectTabByHeader before the dialog is
            // shown — arrives with the list already tracking it.
            _categories = CategoryNavigator.Attach(this, SettingsTabs, CategoryListBox);
            WatchDiagnosticCategories();   // the tiers work, Track C repair 1

            // Select all text when tabbing into any TextBox
            AddHandler(TextBox.GotKeyboardFocusEvent,
                new KeyboardFocusChangedEventHandler(TextBox_GotKeyboardFocus));

            // F1 opens help AT the page for where you are, per tab (Sprint 30
            // Track E). Tunnel phase, so this wins over the app-global F1
            // route, which can only open the help file's front door. Ctrl+F1
            // (explain the focused control) is untouched — modifier check.
            PreviewKeyDown += (s, e) =>
            {
                // F6 and Shift+F6: the next or previous section of this tab,
                // as in the Audio Workshop (#822, Noel 2026-10-25).
                if (SectionNavigator.TryHandle(e, SettingsTabs)) return;
                if (e.Key == System.Windows.Input.Key.F1 &&
                    System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.None)
                {
                    bool onDiagnostics =
                        SettingsTabs.SelectedItem is System.Windows.Controls.TabItem tab &&
                        (tab.Header as string) == "Diagnostics";
                    HelpLauncher.ShowHelp(onDiagnostics ? "DiagnosticLog" : "SettingsDialog");
                    e.Handled = true;
                }
            };

            // Track C: notice when the USER types in the Radio Setup name box
            // (programmatic refreshes never have keyboard focus inside it), so
            // OK/Apply can commit a typed-but-never-applied name instead of
            // discarding it.
            SetupRadioNameBox.TextChanged += (s, e) =>
            {
                if (SetupRadioNameBox.IsKeyboardFocusWithin) NoteSetupNameTyped();
            };

            // Configure volume controls
            MasterVolumeControl.Label = Lexicon.Get("settings.audio.master_volume_label");
            MasterVolumeControl.Min = 0;
            MasterVolumeControl.Max = 100;
            MasterVolumeControl.Step = 5;

            EarconVolumeControl.Label = Lexicon.Get("settings.audio.alert_volume_label");
            EarconVolumeControl.Min = 0;
            EarconVolumeControl.Max = 100;
            EarconVolumeControl.Step = 5;

            MeterVolumeControl.Label = Lexicon.Get("settings.audio.meter_volume_label");
            MeterVolumeControl.Min = 0;
            MeterVolumeControl.Max = 100;
            MeterVolumeControl.Step = 5;

            // Radio output levels — live-apply, see SettingsDialog.Audio.cs.
            InitializeAudioTab();
            InitializeNoiseSettings();
            InitializeAdvancedTab();

            // The warning duck and per-sound trims (#116, #384) — live-apply
            // for the same reason the radio output levels are.
            InitializeSoundAdjustments();

            // The one countdown (#835): Audio tab, Countdown. See SettingsDialog.Countdown.cs.
            InitializeCountdown();

            // #999: the overwrite warning's setting, per radio, under Recorder. See SettingsDialog.SliceOverwrite.cs.
            InitializeSliceOverwriteSetting();

            // The alert sound delay (#855): Audio tab, Alerts. See SettingsDialog.AlertBuffer.cs.
            InitializeAlertBuffer();

            // The mode cycle: Notifications tab, Mode Cycle. See SettingsDialog.ModeCycle.cs.
            InitializeModeCycle();

            // The keyer speed (#879): Tuning tab. See SettingsDialog.KeyerSpeed.cs.
            InitializeKeyerSpeed();

            // Following the radio connecting and disconnecting while open. See
            // SettingsDialog.ConnectionFollow.cs.
            InitializeConnectionFollow();

            // The reflected cut's full explanation is Ctrl+F1, on demand —
            // NOT AutomationProperties.HelpText, which NVDA recites as the
            // control's description on every focus (#91).
            JJFlexHelp.SetText(ReflectedCutCheckbox,
                Lexicon.Get("settings.ptt.reflected_cut_help"));

            // The tune reminder (#860). DRAFT PROSE: awaiting Noel
            JJFlexHelp.SetText(PttTuneReminderBox, Lexicon.Get("settings.ptt.tune_reminder_help"));

            // Name the slice in the transmit and receive announcements (#496).
            // DRAFT PROSE (#496): awaiting Noel
            PttAnnounceSliceCheckbox.Content = Lexicon.Get("settings.ptt.announce_slice_label");
            System.Windows.Automation.AutomationProperties.SetName(PttAnnounceSliceCheckbox,
                Lexicon.Get("settings.ptt.announce_slice_label"));
            JJFlexHelp.SetText(PttAnnounceSliceCheckbox, Lexicon.Get("settings.ptt.announce_slice_help"));

            // What a door does when it keys a slice other than the active one
            // (#863, ruled 2026-11-03), beside the switch above. DRAFT PROSE.
            TransmitElsewhereLabel.Text = Lexicon.Get("settings.ptt.transmit_elsewhere_label") + ":";
            System.Windows.Automation.AutomationProperties.SetName(TransmitElsewhereCombo,
                Lexicon.Get("settings.ptt.transmit_elsewhere_label"));
            JJFlexHelp.SetText(TransmitElsewhereCombo, Lexicon.Get("settings.ptt.transmit_elsewhere_help"));
            TransmitElsewhereCombo.Items.Clear();
            TransmitElsewhereCombo.Items.Add(Lexicon.Get("settings.ptt.transmit_elsewhere_speak_and_tone")); // 0
            TransmitElsewhereCombo.Items.Add(Lexicon.Get("settings.ptt.transmit_elsewhere_tone_only"));      // 1
            TransmitElsewhereCombo.Items.Add(Lexicon.Get("settings.ptt.transmit_elsewhere_off"));            // 2

            // The VOX send box (#835). DRAFT PROSE (#835): awaiting Noel
            VoxSendBoxCheckbox.Content = Lexicon.Get("audio.send.box_label");
            System.Windows.Automation.AutomationProperties.SetName(VoxSendBoxCheckbox,
                Lexicon.Get("audio.send.box_label"));
            JJFlexHelp.SetText(VoxSendBoxCheckbox, Lexicon.Get("audio.send.box_help"));

            LoadSettings();
        }

        private void TextBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (e.OriginalSource is TextBox tb)
                tb.SelectAll();
        }

        private void LoadSettings()
        {
            // PTT tab
            PttTimeoutBox.Text = _pttConfig.TimeoutSeconds.ToString();
            PttWarning1Box.Text = _pttConfig.Warning1SecondsBeforeTimeout.ToString();
            PttWarning2Box.Text = _pttConfig.Warning2SecondsBeforeTimeout.ToString();
            PttOhCrapBox.Text = _pttConfig.OhCrapSecondsBeforeTimeout.ToString();
            PttAlcBox.Text = _pttConfig.AlcAutoReleaseSeconds.ToString();
            PttTuneReminderBox.Text = _pttConfig.TuneReminderSeconds.ToString();
            PttSpeechCheckbox.IsChecked = _pttConfig.SpeechEnabled;
            PttAnnounceSliceCheckbox.IsChecked = _pttConfig.AnnounceTransmitSlice;
            TransmitElsewhereCombo.SelectedIndex = Math.Clamp(_audioConfig.TransmitElsewhereNotice, 0, 2);
            ChirpEnabledCheckbox.IsChecked = _pttConfig.ChirpEnabled;
            VoxSendBoxCheckbox.IsChecked = _audioConfig.VoxSendKeysRadio;

            // Suppressed like every other programmatic load in this dialog: an
            // operator who saved the cut OFF has already heard the warning and
            // made the choice — re-lecturing them on every open of Settings
            // would teach them to stop hearing it.
            _suppressReflectedCutWarning = true;
            try { ReflectedCutCheckbox.IsChecked = _pttConfig.CutTransmitOnReflectedAlarm; }
            finally { _suppressReflectedCutWarning = false; }

            // Tuning tab
            foreach (var choice in _coarseStepOptions)
            {
                CoarseStepCombo.Items.Add(TuningSteps.LabelFor(choice));
                if (choice.Hz == CoarseTuneStep)
                    CoarseStepCombo.SelectedIndex = CoarseStepCombo.Items.Count - 1;
            }
            if (CoarseStepCombo.SelectedIndex < 0) CoarseStepCombo.SelectedIndex = 0;

            foreach (var choice in _fineStepOptions)
            {
                FineStepCombo.Items.Add(TuningSteps.LabelFor(choice));
                if (choice.Hz == FineTuneStep)
                    FineStepCombo.SelectedIndex = FineStepCombo.Items.Count - 1;
            }
            if (FineStepCombo.SelectedIndex < 0) FineStepCombo.SelectedIndex = 0;

            BandMemoryCheckbox.IsChecked = BandMemoryEnabled;

            // Tuning debounce
            TuneDebounceCheckbox.IsChecked = _audioConfig.TuneDebounceEnabled;
            DebounceDelayBox.Text = _audioConfig.TuneDebounceMs.ToString();
            DebounceDelayPanel.IsEnabled = _audioConfig.TuneDebounceEnabled;

            // #1429: the Frequency field's apply pause, as named choices.
            FrequencyApplyPauseCombo.Items.Clear();
            foreach (int ms in Radios.FrequencyApplyPause.ChoicesMs)
                FrequencyApplyPauseCombo.Items.Add(Radios.FrequencyApplyPause.Label(ms));
            FrequencyApplyPauseCombo.SelectedIndex = IndexOfApplyPause(_audioConfig.FrequencyApplyPauseMs);

            // Frequency units combo
            FreqUnitsCombo.Items.Add(Lexicon.Get("settings.tuning.frequency_units_dotted"));
            FreqUnitsCombo.Items.Add(Lexicon.Get("settings.tuning.frequency_units_kilohertz"));
            FreqUnitsCombo.Items.Add(Lexicon.Get("settings.tuning.frequency_units_megahertz"));
            FreqUnitsCombo.SelectedIndex = (int)_pttConfig.FrequencyDisplayUnits;

            // One switch for "hertz" on spoken filter widths (#979), worded by Codex.
            FilterUnitsCheckbox.Content = Lexicon.Get("settings.filter.units_label");
            System.Windows.Automation.AutomationProperties.SetName(FilterUnitsCheckbox, Lexicon.Get("settings.filter.units_label"));
            JJFlexHelp.SetText(FilterUnitsCheckbox, Lexicon.Get("settings.filter.units_help"));
            FilterUnitsCheckbox.IsChecked = _audioConfig.FilterWidthUnits;

            // License tab — populate from LicenseConfig: the five classes and
            // their words are LicenseConfig's, the same list the operator form
            // shows (#1309; Settings used to keep a second copy of four). Each
            // stored class reads as itself; a stored "none" reads as Extra.
            foreach (var cls in LicenseConfig.OfferedClasses)
                LicenseClassCombo.Items.Add(LicenseConfig.ClassLabel(cls));
            int licIdx = 0;
            var shownClass = LicenseConfig.ShownClass(_licenseConfig.LicenseClass);
            for (int i = 0; i < LicenseConfig.OfferedClasses.Count; i++)
            {
                if (LicenseConfig.OfferedClasses[i] == shownClass) { licIdx = i; break; }
            }
            LicenseClassCombo.SelectedIndex = licIdx;
            _licenseClassIndexCommitted = licIdx;

            BandBoundaryCheckbox.IsChecked = _licenseConfig.BoundaryNotifications;
            TxLockoutCheckbox.IsChecked = _licenseConfig.TxLockout;
            // Its Ctrl+F1 text (item 22 of the words approved 2026-12-11; it had none).
            JJFlexHelp.SetText(TxLockoutCheckbox, Lexicon.Get("settings.license.tx_lockout_help"));
            // #1306: the callsign check sits with the licence choices but is
            // kept in the computer-wide audio settings, not the operator's file.
            // See SettingsDialog.CallsignCheck.cs.
            LoadCallsignCheck();

            // Country selector — display names, stored as country codes
            _countryMap = new[] { ("US", Lexicon.Get("settings.license.country_united_states")) };
            // Future: add ("UK", "United Kingdom"), etc.
            foreach (var (code, name) in _countryMap)
                CountryCombo.Items.Add(name);
            string currentCode = _licenseConfig.Country ?? "US";
            int countryIdx = Array.FindIndex(_countryMap, c => c.Item1 == currentCode);
            CountryCombo.SelectedIndex = countryIdx >= 0 ? countryIdx : 0;

            // #1161: the box governs the 60 m rules at transmit time now. Its
            // words (Lexicon, approved 2026-12-11), with Ctrl+F1 text, as the
            // callsign check's are.
            EnforceTxRulesCheckbox.Content = Lexicon.Get("settings.license.enforce_tx_rules_label");
            System.Windows.Automation.AutomationProperties.SetName(EnforceTxRulesCheckbox,
                Lexicon.Get("settings.license.enforce_tx_rules_label"));
            JJFlexHelp.SetText(EnforceTxRulesCheckbox, Lexicon.Get("settings.license.enforce_tx_rules_help"));
            EnforceTxRulesCheckbox.IsChecked = _licenseConfig.EnforceTxRules;
            LoadTransmitHoldSettings();   // #1161: see SettingsDialog.PowerCaps.cs
            InitializePcAudioSettings();   // #694: see SettingsDialog.PcAudio.cs

            // Audio tab — master volume
            MasterVolumeControl.Value = AudioOutputConfig.PercentOf(_audioConfig.MasterVolume);

            // Alert section
            EarconVolumeControl.Value = AudioOutputConfig.PercentOf(_audioConfig.AlertVolume);

            // A saved device that is not connected (a USB headset unplugged)
            // is shown as its own last item, selected, instead of falling back
            // to the first device: an untouched combo then commits the saved
            // number again and the choice survives OK (see DeviceNumberToCommit).
            FillDeviceCombosAtOpen();

            // Meter section
            MeterVolumeControl.Value = AudioOutputConfig.PercentOf(_audioConfig.MeterMasterVolume);

            foreach (var preset in MeterPresetOptions)
            {
                MeterPresetCombo.Items.Add(preset);
                if (preset == _audioConfig.MeterPreset)
                    MeterPresetCombo.SelectedIndex = MeterPresetCombo.Items.Count - 1;
            }
            if (MeterPresetCombo.SelectedIndex < 0) MeterPresetCombo.SelectedIndex = 0;

            PeakWatcherCheck.IsChecked = _audioConfig.PeakWatcherEnabled;
            MeterSpeechCheck.IsChecked = _audioConfig.MeterSpeechEnabled;

            // Typing sound mode
            PopulateTypingSoundCombo();

            // Radio audio during playback (#787): one choice, muted included.
            PlaybackRadioLevelCombo.Items.Clear();
            foreach (var level in RxPlaybackLevel.Choices)
                PlaybackRadioLevelCombo.Items.Add(RxPlaybackLevel.Label(level));
            PlaybackRadioLevelCombo.SelectedIndex = Math.Max(0, Array.IndexOf(RxPlaybackLevel.Choices,
                RxPlaybackLevel.ParseLevel(_audioConfig.RecordingPlaybackRadioLevel)));

            // Braille section
            BrailleEnabledCheck.IsChecked = _audioConfig.BrailleEnabled;
            int[] cellOptions = { 20, 32, 40, 80 };
            foreach (int cells in cellOptions)
                BrailleCellsCombo.Items.Add(cells.ToString());
            int cellIdx = Array.IndexOf(cellOptions, _audioConfig.BrailleCellCount);
            BrailleCellsCombo.SelectedIndex = cellIdx >= 0 ? cellIdx : 2; // default 40

            // Verbosity & Notifications tab
            SpeechVerbosityCombo.Items.Add(Lexicon.Get("settings.speech.verbosity_off"));     // 0
            SpeechVerbosityCombo.Items.Add(Lexicon.Get("settings.speech.verbosity_terse"));   // 1
            SpeechVerbosityCombo.Items.Add(Lexicon.Get("settings.speech.verbosity_chatty"));  // 2
            _showingVerbosity = true;
            SpeechVerbosityCombo.SelectedIndex = Math.Clamp(_audioConfig.SpeechVerbosity, 0, 2);
            _showingVerbosity = false;
            SpeechVerbosityCombo.SelectionChanged -= SpeechVerbosityCombo_ChosenHere;
            SpeechVerbosityCombo.SelectionChanged += SpeechVerbosityCombo_ChosenHere;

            // Mic-audio verdict output (Audio Arc Keys Track). Item order
            // matches MicVerdictOutputMode values.
            MicVerdictOutputCombo.Items.Add(Lexicon.Get("settings.speech.mic_verdict_both"));    // 0 Both
            MicVerdictOutputCombo.Items.Add(Lexicon.Get("settings.speech.mic_verdict_plain"));   // 1 Plain
            MicVerdictOutputCombo.Items.Add(Lexicon.Get("settings.speech.mic_verdict_numbers")); // 2 Numbers
            MicVerdictOutputCombo.SelectedIndex = Math.Clamp(_audioConfig.MicVerdictOutput, 0, 2);

            // Which slice F reads (#642). Items in FrequencyKeySlices order.
            // DRAFT PROSE (#642), awaiting Noel.
            FrequencyKeyLabel.Text = Lexicon.Get("settings.speech.frequency_key_label") + ":";
            System.Windows.Automation.AutomationProperties.SetName(FrequencyKeyCombo,
                Lexicon.Get("settings.speech.frequency_key_label"));
            JJFlexHelp.SetText(FrequencyKeyCombo, Lexicon.Get("settings.speech.frequency_key_help"));
            FrequencyKeyCombo.Items.Clear();
            FrequencyKeyCombo.Items.Add(Lexicon.Get("settings.speech.frequency_key_both"));      // 0 Both
            FrequencyKeyCombo.Items.Add(Lexicon.Get("settings.speech.frequency_key_transmit"));  // 1 Transmit
            FrequencyKeyCombo.Items.Add(Lexicon.Get("settings.speech.frequency_key_selected"));  // 2 Selected
            FrequencyKeyCombo.SelectedIndex = Math.Clamp(_audioConfig.FrequencyKeyReads, 0, 2);

            EarconsEnabledCheck.IsChecked = _audioConfig.EarconsEnabled;
            EarconConnectionCheck.IsChecked = _audioConfig.EarconConnectionEnabled;
            EarconTransmitCheck.IsChecked = _audioConfig.EarconTransmitEnabled;
            EarconDialogsCheck.IsChecked = _audioConfig.EarconDialogsEnabled;
            EarconDialogTonesCheck.IsChecked = _audioConfig.EarconDialogTonesEnabled;
            EarconTuningCheck.IsChecked = _audioConfig.EarconTuningEnabled;
            EarconCommandsCheck.IsChecked = _audioConfig.EarconCommandsEnabled;
            EarconWarningsCheck.IsChecked = _audioConfig.EarconWarningsEnabled;
            RecorderBeepsCheck.IsChecked = _audioConfig.RecorderBeepsEnabled;
            RecorderSpeechCheck.IsChecked = _audioConfig.RecorderSpeechEnabled;

            // Sprint 33 Track F — the three "how the app sounds" pickers. All
            // three preview on selection change, so an operator arrowing
            // through hears each option rather than reading its name. That is
            // also why the previews are suppressed while this method runs:
            // populating a combo raises SelectionChanged, and a Settings dialog
            // that plays three sounds on the way open would be a bug.
            _suppressSoundPreviews = true;
            try
            {
                // #147 — alert tone set. Item order matches EarconVoiceSet.
                foreach (string label in EarconVoices.SetLabels)
                    AlertToneSetCombo.Items.Add(label);
                AlertToneSetCombo.SelectedIndex =
                    Math.Clamp(_audioConfig.EarconVoiceSet, 0, EarconVoices.SetLabels.Count - 1);

                // #146 — pitch source. Index 0 is the configured tone, which is
                // both the default and the behaviour every existing config has.
                CwPitchSourceCombo.Items.Add(Lexicon.Get("settings.sound.cw_pitch_from_setting"));
                CwPitchSourceCombo.Items.Add(Lexicon.Get("settings.sound.cw_pitch_follows_radio"));
                CwPitchSourceCombo.SelectedIndex = _audioConfig.CwPitchFollowsRadio ? 1 : 0;

                // #145 — keying tone shape.
                foreach (var w in EarconVoices.CwWaveforms)
                    CwWaveformCombo.Items.Add(w.Label);
                int waveIdx = 0;
                for (int i = 0; i < EarconVoices.CwWaveforms.Count; i++)
                {
                    if (string.Equals(EarconVoices.CwWaveforms[i].Id, _audioConfig.CwWaveform,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        waveIdx = i;
                        break;
                    }
                }
                CwWaveformCombo.SelectedIndex = waveIdx;

                CwNotificationsCheck.IsChecked = _audioConfig.CwNotificationsEnabled;
                CwSidetoneBox.Text = _audioConfig.CwSidetoneHz.ToString();
                CwSpeedBox.Text = _audioConfig.CwSpeedWpm.ToString();
                CwModeAnnounceCheck.IsChecked = _audioConfig.CwModeAnnounce;
            }
            finally
            {
                _suppressSoundPreviews = false;
            }

            MeterTonesNotifCheck.IsChecked = _audioConfig.MeterTonesEnabled;
            ShowPanadapterCheck.IsChecked = _audioConfig.ShowPanadapter;
            AnnounceSwrAfterTuneCheck.IsChecked = _audioConfig.AnnounceSwrAfterTune;
            SpeakConnectionProgressCheck.IsChecked = _audioConfig.SpeakConnectionProgress;
            // The operator in use's own setting (#1113), not the account file's.
            OfferStationSaveOnDisconnectCheck.IsChecked = _stationSaveOfferShown = Radios.FlexBase.OfferStationSaveOnDisconnect;

            // Network tab — defaults shown until Rig property is set (see RefreshNetworkTabFromRig)
            PortForwardEnabledCheck.IsChecked = false;
            PortForwardTcpBox.Text = "4992";
            PortForwardUdpBox.Text = "4992";
            PortForwardSeparatePortsCheck.IsChecked = false;
            PortForwardUdpBox.IsEnabled = false;
            // No radio yet: the boxes keep today's plain labels and names
            // (repair round 3); the suggestion words are for a connected radio.
            ShowPortFieldWordsWithNoRadio();
            NetworkCurrentStateText.Text = Lexicon.Get("settings.no_radio_connected");

            // Task #102 — path learning (Network tab, bottom). Commits live
            // rather than on OK/Apply; see SettingsDialog.PathLearning.cs.
            LoadPathLearningSettings();

            // Sprint 29 Track D — Updates tab.
            LoadUpdaterSettingsIntoUi();

            // Sprint 28 Phase 1 — Accessibility tab: set the double-tap tolerance radio
            // from the active config. Announcements on Checked are suppressed during this
            // initial load; the flag clears after this method returns.
            _suppressDoubleTapToleranceAnnouncements = true;
            try
            {
                switch (AccessibilityConfig.Current.DoubleTapTolerance)
                {
                    case DoubleTapTolerance.Quick:
                        DoubleTapQuickRadio.IsChecked = true;
                        break;
                    case DoubleTapTolerance.Relaxed:
                        DoubleTapRelaxedRadio.IsChecked = true;
                        break;
                    case DoubleTapTolerance.Leisurely:
                        DoubleTapLeisurelyRadio.IsChecked = true;
                        break;
                    default:
                        DoubleTapNormalRadio.IsChecked = true;
                        break;
                }

                // Sprint 43 Track E (#318) — slice arrow direction, same tab,
                // same suppression window.
                if (AccessibilityConfig.Current.SliceArrowOrder == SliceArrowOrder.BottomToTop)
                    SliceOrderBottomToTopRadio.IsChecked = true;
                else
                    SliceOrderTopToBottomRadio.IsChecked = true;
                // #1288: the unit Home speaks a repeater offset in.
                LoadRepeaterOffsetUnit();

                // Sprint 45 Track D2 — the focus watchdog's off switch, same
                // tab, same config file, same suppression window.
                ReclaimForegroundCheckbox.IsChecked =
                    AccessibilityConfig.Current.ReclaimStolenForeground;
            }
            finally
            {
                _suppressDoubleTapToleranceAnnouncements = false;
            }

            // Audio tab — radio outputs and PC audio. The Rig setter refreshes
            // this again once it runs; calling it here means the advisory line
            // is never blank, even if Rig is never assigned.
            RefreshAudioTabFromRig();
        }

        private bool _suppressDoubleTapToleranceAnnouncements;

        /// <summary>
        /// Sprint 28 Phase 1 — shared handler for the four DoubleTapTolerance radio
        /// buttons' Checked events. Announces the selected tolerance via the screen
        /// reader for user-facing feedback; does not commit until the dialog's Save
        /// path runs (see SaveSettings).
        /// </summary>
        private void DoubleTapToleranceRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (_suppressDoubleTapToleranceAnnouncements) return;

            // DELETED 2026-08-18: each RadioButton's AutomationProperties.Name
            // already carries the name AND the milliseconds - "Quick (250
            // milliseconds)" (#1090) - and the screen reader announces
            // it on selection. This utterance was a strict SUBSET of that, and
            // because the handler fires on every arrow press through the group,
            // the interrupt cut the fuller announcement to deliver the shorter
            // one. Nothing is lost by standing down.
        }

        /// <summary>
        /// Sprint 28 Phase 1 — read the DoubleTapTolerance radio group's current
        /// selection. Falls through to Normal if no button is checked (defensive
        /// default; shouldn't happen in a properly-initialized group).
        /// </summary>
        private DoubleTapTolerance GetSelectedDoubleTapTolerance()
        {
            if (DoubleTapQuickRadio?.IsChecked == true) return DoubleTapTolerance.Quick;
            if (DoubleTapRelaxedRadio?.IsChecked == true) return DoubleTapTolerance.Relaxed;
            if (DoubleTapLeisurelyRadio?.IsChecked == true) return DoubleTapTolerance.Leisurely;
            return DoubleTapTolerance.Normal;
        }

        /// <summary>
        /// Sprint 43 Track E (#318) — shared handler for the slice arrow
        /// direction pair. Silent for the same reason
        /// <see cref="DoubleTapToleranceRadio_Checked"/> is: each button's
        /// AutomationProperties.Name already says what it does, the reader
        /// announces it on selection, and speaking here would interrupt that
        /// fuller sentence to deliver a shorter one on every arrow press
        /// through the group.
        /// </summary>
        private void SliceArrowOrderRadio_Checked(object sender, RoutedEventArgs e)
        {
        }

        /// <summary>
        /// The apply pause's position in the list (#1429): a stored value that
        /// is not a choice shows as the nearest one.
        /// </summary>
        private static int IndexOfApplyPause(int ms)
        {
            int index = 0;
            var choices = Radios.FrequencyApplyPause.ChoicesMs;
            int normal = Radios.FrequencyApplyPause.Normalize(ms);
            for (int i = 0; i < choices.Count; i++)
                if (choices[i] == normal) index = i;
            return index;
        }

        /// <summary>
        /// Read the slice arrow direction group. Falls through to the reading
        /// order default if neither button is checked.
        /// </summary>
        private SliceArrowOrder GetSelectedSliceArrowOrder()
            => SliceOrderBottomToTopRadio?.IsChecked == true
                ? SliceArrowOrder.BottomToTop
                : SliceArrowOrder.TopToBottom;

        /// <summary>
        /// Populate the Network tab from the connected radio's current state.
        /// Called whenever the Rig property is assigned.
        /// </summary>
        private void RefreshNetworkTabFromRig()
        {
            // These controls are only present after InitializeComponent. If the Rig setter
            // is called before the constructor finishes, skip.
            if (PortForwardEnabledCheck == null) return;

            // Sprint 27 Track D — reflect the global Verbose preference regardless
            // of rig state. It's a viewing pref, not a radio / account pref.
            if (VerboseDiagnosticsCheck != null)
            {
                VerboseDiagnosticsCheck.IsChecked = Radios.SmartLink.DiagnosticVerbosityPreference.Verbose;
            }

            // The tiers work, Track C: the diagnostic describes the radio
            // connected or selected, with or without a connection.
            RefreshNetworkDiagnosticSections();

            if (_rig == null || !_rig.IsConnected)
            {
                // QB Track C: the connect-first requirement is real for THIS tab —
                // port forwarding writes radio-persistent firmware state, so it
                // needs the radio. But it must not read as a dead end: per-radio
                // connection settings (including hole punch with no port-forward
                // config at all) live on the Radios tab and work offline.
                NetworkCurrentStateText.Text =
                    Lexicon.Get("settings.network.no_radio_configure_forwarding");
                PortForwardEnabledCheck.IsChecked = false;
                PortForwardTcpBox.Text = "4992";
                PortForwardUdpBox.Text = "4992";
                PortForwardSeparatePortsCheck.IsChecked = false;
                PortForwardUdpBox.IsEnabled = false;
                ShowPortFieldWordsWithNoRadio();
                RecordPortForwardShown();
                // The tier is no longer edited here, connected or not (the
                // tiers work, decision 8): this tab shows the in-use account's
                // tier, read-only, and each account's tier is edited offline in
                // Manage SmartLink Accounts.
                ShowTierInUse();
                return;
            }

            bool enabled = _rig.PortForwardingEnabled;
            int tcp = _rig.PortForwardingTcpPort;
            int udp = _rig.PortForwardingUdpPort;
            var fill = PortBoxFill(enabled, tcp, udp);
            bool portsDiffer = fill.Separate;

            PortForwardEnabledCheck.IsChecked = enabled;
            PortForwardTcpBox.Text = fill.TcpText;
            PortForwardUdpBox.Text = fill.UdpText;
            PortForwardSeparatePortsCheck.IsChecked = portsDiffer;
            PortForwardUdpBox.IsEnabled = portsDiffer;
            // A box holding a number the radio did not report (4992, or the
            // TCP number copied into the UDP box) is labelled and named as a
            // suggestion; a reported number keeps today's words (repair round 2).
            ShowPortFieldWords(tcp, udp);
            // Track C wording fix: the radio advertises these external ports;
            // it listens on its LAN address at 4994/4993. Saying "listens on
            // your port" sent a live debugging session down the wrong road.
            NetworkCurrentStateText.Text = ForwardingStateLine(enabled, tcp, udp, RadioLanIpText());
            RecordPortForwardShown();

            ShowTierInUse();
        }

        /// <summary>
        /// The in-use account's tier, shown read-only (the tiers work,
        /// decisions 8 and 9). The three choices are display only: none of
        /// them is enabled, so the tier cannot be changed here and no Apply
        /// or OK on this tab writes it. With no account in use they show
        /// Tier 1, the default, and the line says no account is in use.
        /// </summary>
        private void ShowTierInUse()
        {
            if (Tier1Radio == null || Tier2Radio == null || Tier3Radio == null) return;
            var mode = _rig?.CurrentAccountConnectionMode;
            SetCurrentConnectionMode(mode ?? SmartLinkConnectionMode.ManualPortForwardOnly);
            Tier1Radio.IsEnabled = false;
            Tier2Radio.IsEnabled = false;
            Tier3Radio.IsEnabled = false;
            if (TierInUseText != null)
            {
                TierInUseText.Text = mode is SmartLinkConnectionMode m
                    ? Lexicon.Get("settings.network.tier_in_use",
                        ("email", _rig!.CurrentSmartLinkAccountEmail),
                        ("tierName", Radios.SmartLink.SmartLinkTierOffers.TierName(m)))
                    : Lexicon.Get("settings.network.tier_no_account");
            }
        }

        private bool _suppressConnectionModeAnnouncements;

        /// <summary>
        /// Sprint 27 Track F — programmatic setter for the radio group that
        /// suppresses the ConnectionModeRadio_Checked announcement. Used by
        /// RefreshNetworkTabFromRig (load-from-account) and by the fallback
        /// read-only display in ShowTierInUse.
        /// </summary>
        private void SetCurrentConnectionMode(SmartLinkConnectionMode mode)
        {
            if (Tier1Radio == null) return;
            _suppressConnectionModeAnnouncements = true;
            try
            {
                switch (mode)
                {
                    case SmartLinkConnectionMode.AutomaticHolePunch:
                        Tier3Radio.IsChecked = true;
                        break;
                    case SmartLinkConnectionMode.ManualPlusUpnp:
                        Tier2Radio.IsChecked = true;
                        break;
                    default:
                        Tier1Radio.IsChecked = true;
                        break;
                }
            }
            finally
            {
                _suppressConnectionModeAnnouncements = false;
            }
        }

        /// <summary>
        /// Sprint 27 Track F — reads the radio group's current selection.
        /// Falls through to Tier 1 when no button is checked (which
        /// shouldn't happen in a properly-initialized group, but the
        /// dialog can be interrogated before RefreshNetworkTabFromRig runs).
        /// </summary>
        private SmartLinkConnectionMode GetCurrentConnectionMode()
        {
            if (Tier3Radio?.IsChecked == true) return SmartLinkConnectionMode.AutomaticHolePunch;
            if (Tier2Radio?.IsChecked == true) return SmartLinkConnectionMode.ManualPlusUpnp;
            return SmartLinkConnectionMode.ManualPortForwardOnly;
        }

        // RecomputeConnectionModeAvailability WAS HERE (the tiers work,
        // decision 8): it unlocked tiers 2 and 3 only with manual forwarding
        // on and a valid port, and forced the selection back to Tier 1
        // otherwise. Neither is true of the tiers now (Tier 2 uses the radio's
        // own UPnP ports, Tier 3 a per-connect punch port), and the tier is no
        // longer edited on this tab at all.
        private void PortForwardEnabledCheck_Click(object sender, RoutedEventArgs e)
        {
        }

        /// <summary>
        /// Sprint 27 Track F — shared handler for Tier1Radio / Tier2Radio /
        /// Tier3Radio Checked events. Announces the selected mode via the
        /// existing ScreenReaderOutput.Speak path. Suppressed during
        /// programmatic loads (see <see cref="_suppressConnectionModeAnnouncements"/>).
        /// </summary>
        private void ConnectionModeRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (_suppressConnectionModeAnnouncements) return;
            string announcement = GetCurrentConnectionMode() switch
            {
                SmartLinkConnectionMode.AutomaticHolePunch => "Tier 1 plus 2 plus 3, automatic hole-punch enabled.",
                SmartLinkConnectionMode.ManualPlusUpnp => "Tier 1 plus 2, UPnP enabled.",
                _ => "Tier 1, manual port forwarding only.",
            };
            // DELETED: `announcement` is a near-verbatim copy of the selected
            // RadioButton's own AutomationProperties.Name, which the screen
            // reader announces on selection. Because this fires on every arrow
            // press through the group, the interrupt cut that announcement
            // mid-word and then restated it. Surveyed 2026-08-18.
            _ = announcement;
        }

        /// <summary>
        /// Advanced checkbox: when checked, UDP field is editable. When unchecked,
        /// UDP automatically mirrors TCP.
        /// </summary>
        private void PortForwardSeparatePortsCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (PortForwardUdpBox == null || PortForwardTcpLabel == null) return;
            bool separate = PortForwardSeparatePortsCheck.IsChecked == true;
            PortForwardUdpBox.IsEnabled = separate;
            if (!separate)
                PortForwardUdpBox.Text = PortForwardTcpBox.Text;
            ApplyPortFieldWords();
        }

        /// <summary>
        /// When the user edits the TCP port, sync UDP to match unless the advanced
        /// "use different ports" checkbox is on.
        /// </summary>
        private void PortForwardTcpBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (PortForwardUdpBox == null || PortForwardSeparatePortsCheck == null) return;
            if (PortForwardSeparatePortsCheck.IsChecked != true)
                PortForwardUdpBox.Text = PortForwardTcpBox.Text;
        }

        /// <summary>
        /// The plain-language router recipe for the current forwarding config —
        /// the two rules a router actually needs. External ports come from what
        /// the user chose; the radio-side ports are the fixed SmartLink
        /// listeners (TCP 4994, UDP 4993 — see the constants on FlexBase).
        /// Shown wherever forwarding state is reported, because the old "the
        /// radio listens on your port" story misled a live debugging session.
        /// </summary>
        private string DescribeRouterMapping(int tcp, int udp) =>
            Lexicon.Get("settings.network.router_rules",
                ("tcp", tcp), ("udp", udp), ("lanIp", RadioLanIpText()),
                ("tlsPort", FlexBase.SmartLinkRadioTlsPort),
                ("udpPort", FlexBase.SmartLinkRadioUdpPort));

        private string RadioLanIpText() =>
            _rig?.CurrentRadioIP?.ToString()
                ?? Lexicon.Get("settings.network.radio_lan_ip_unknown");

        /// <summary>
        /// The Network tab's state line for the radio's manual forwarding: the
        /// advertised ports and the router rules, or the UPnP or hole-punch
        /// line when forwarding is off. A UDP port that is not known (-1, or 0
        /// from a radio rebuilt from the connection cache) is said to be not
        /// known, never shown as the TCP number or as -1 (#1065). Pure, so a
        /// test reaches it without a window.
        /// </summary>
        internal static string ForwardingStateLine(bool enabled, int tcp, int udp, string lanIp)
        {
            if (!enabled) return Lexicon.Get("settings.network.uses_upnp_or_hole_punch");
            // Forwarding on, the external TCP port not known (-1 when no list
            // and no SmartLink sighting describes this radio, 0 from the
            // connection cache): no external number is named, and the rules
            // keep only the radio's own LAN-side ports. Until repair round 1
            // this fell into the next branch and said "external TCP port -1".
            if (tcp <= 0)
                return Lexicon.Get("settings.network.forwarding_on_ports_unknown")
                    + Lexicon.Get("settings.network.router_rules_ports_unknown",
                        ("lanIp", lanIp),
                        ("tlsPort", FlexBase.SmartLinkRadioTlsPort),
                        ("udpPort", FlexBase.SmartLinkRadioUdpPort));
            if (udp <= 0)
                return Lexicon.Get("settings.network.advertises_tcp_udp_unknown", ("tcp", tcp))
                    + Lexicon.Get("settings.network.router_rules_udp_unknown",
                        ("tcp", tcp), ("lanIp", lanIp),
                        ("tlsPort", FlexBase.SmartLinkRadioTlsPort),
                        ("udpPort", FlexBase.SmartLinkRadioUdpPort));
            bool portsDiffer = tcp > 0 && tcp != udp;
            return (portsDiffer
                    ? Lexicon.Get("settings.network.advertises_separate_ports", ("tcp", tcp), ("udp", udp))
                    : Lexicon.Get("settings.network.advertises_one_port", ("tcp", tcp)))
                + Lexicon.Get("settings.network.router_rules",
                    ("tcp", tcp), ("udp", udp), ("lanIp", lanIp),
                    ("tlsPort", FlexBase.SmartLinkRadioTlsPort),
                    ("udpPort", FlexBase.SmartLinkRadioUdpPort));
        }

        /// <summary>
        /// What the Network tab's forwarding fields held when they were last
        /// filled, with a radio or without one: the checkbox, and each port box
        /// as a number (-1 when the box does not hold one).
        /// </summary>
        internal readonly record struct PortForwardShown(bool Enabled, int Tcp, int Udp);

        private PortForwardShown? _portForwardShown;

        /// <summary>
        /// Beside the snapshot, for the connection follow only (#1355 repair 2):
        /// the separate-ports tick as filled, and the radio the fields were
        /// filled for. Neither changes what OK or Apply sends.
        /// </summary>
        private bool _portSeparateShown;
        private string _portForwardShownFor = "";

        private void RecordPortForwardShown()
        {
            _portForwardShown = new PortForwardShown(
                PortForwardEnabledCheck.IsChecked == true,
                int.TryParse(PortForwardTcpBox.Text, out int t) ? t : -1,
                int.TryParse(PortForwardUdpBox.Text, out int u) ? u : -1);
            _portSeparateShown = PortForwardSeparatePortsCheck?.IsChecked == true;
            _portForwardShownFor = RadioIdentity(_rig);
            _portDraftFor = null;   // freshly filled: no draft, so no owner (repair 4)
        }

        /// <summary>
        /// Whether OK or Apply should offer to rewrite the radio's port
        /// forwarding: only when the operator changed the fields from what the
        /// tab showed (#1065). Comparing with a fresh read of the radio made an
        /// untouched tab read as changed whenever the read differs from what
        /// the boxes could show: a UDP port that is not known, or a value that
        /// changed while the window was open. Either then offered to write the
        /// boxes' numbers into the radio. With nothing recorded (the tab never
        /// filled), the radio's values are the comparison, as before.
        /// </summary>
        internal static bool PortForwardChanged(PortForwardShown? shown, bool wantEnabled, int tcp, int udp,
            bool curEnabled, int curTcp, int curUdp)
        {
            if (shown is PortForwardShown s)
                return wantEnabled != s.Enabled || (wantEnabled && (tcp != s.Tcp || udp != s.Udp));
            return wantEnabled != curEnabled || (wantEnabled && (tcp != curTcp || udp != curUdp));
        }

        /// <summary>
        /// Track C: port-forward edits are committed by the dialog's OK and
        /// Apply — the per-feature "Apply to connected radio" button is gone,
        /// so an edited port can no longer be silently discarded by OK.
        /// Only acts when the UI actually differs from what the radio reports.
        /// The authority gate and the confirmation dialog are unchanged from
        /// the button era: authority catches "not allowed to do this"; the
        /// dialog catches "accidental commit". Returns false only on a
        /// validation error (focus moved to the offending field); a declined
        /// confirmation or denied authority is reported in
        /// <paramref name="queued"/> and does not block the rest of OK.
        /// <paramref name="refused"/> receives the hold's sentence when the
        /// change-nothing hold refused the change, which was then neither sent
        /// nor saved: the hold has said so, and the commit's announcement must
        /// neither claim the change nor cut that sentence off, and its written
        /// advisory must carry it (#486, repairs one and two).
        /// </summary>
        /// <summary>
        /// The port-forward ports, read and checked: only when a radio is connected and
        /// forwarding is wanted, as the commit uses them. A bad one is focused and said.
        /// Called before anything is saved (#1161 repair round 2) and again by the commit.
        /// </summary>
        private bool PortForwardPortsValid(out int tcp, out int udp)
        {
            tcp = 0; udp = 0;
            if (PortForwardEnabledCheck == null || _rig == null || !_rig.IsConnected) return true;
            if (PortForwardEnabledCheck.IsChecked != true) return true;
            if (!int.TryParse(PortForwardTcpBox.Text, out tcp) || tcp < 1024 || tcp > 65535)
            {
                SelectTabByHeader("Network");
                NetworkCurrentStateText.Text = Lexicon.Get("settings.network.tcp_port_invalid");
                ScreenReaderOutput.Speak(Lexicon.Get("settings.network.tcp_port_invalid_spoken"),
                    VerbosityLevel.Terse, interrupt: true);
                PortForwardTcpBox.Focus();
                return false;
            }
            if (!int.TryParse(PortForwardUdpBox.Text, out udp) || udp < 1024 || udp > 65535)
            {
                SelectTabByHeader("Network");
                NetworkCurrentStateText.Text = Lexicon.Get("settings.network.udp_port_invalid");
                ScreenReaderOutput.Speak(Lexicon.Get("settings.network.udp_port_invalid_spoken"),
                    VerbosityLevel.Terse, interrupt: true);
                PortForwardUdpBox.Focus();
                return false;
            }
            return true;
        }

        private bool CommitPortForwardIfDirty(List<string> queued, List<string> applied, List<string> refused, List<string> failed)
        {
            // A connection change waits for the commit and its confirmation
            // (SettingsDialog.ConnectionFollow.cs).
            _portForwardCommitting = true;
            try { return CommitPortForwardIfDirtyNow(queued, applied, refused, failed); }
            finally { _portForwardCommitting = false; }
        }

        private bool CommitPortForwardIfDirtyNow(List<string> queued, List<string> applied, List<string> refused, List<string> failed)
        {
            if (PortForwardEnabledCheck == null) return true;
            bool wantEnabled = PortForwardEnabledCheck.IsChecked == true;

            if (_rig == null || !_rig.IsConnected)
            {
                // Disconnected, the fields hold placeholders, not radio state.
                // An enabled checkbox is the one signal of real intent — and it
                // must not evaporate silently.
                if (wantEnabled)
                    queued.Add(Lexicon.Get("settings.network.forwarding_needs_a_radio"));
                return true;
            }

            if (!PortForwardPortsValid(out int tcp, out int udp)) return false;

            bool curEnabled = _rig.PortForwardingEnabled;
            int curTcp = _rig.PortForwardingTcpPort;
            int curUdp = _rig.PortForwardingUdpPort;
            bool dirty = PortForwardChanged(_portForwardShown, wantEnabled, tcp, udp,
                curEnabled, curTcp, curUdp);

            if (dirty)
            {
                // Authorization gate. SmartLink port changes modify radio-persistent
                // state that affects future connections by any client. Passes on
                // presence (primary operator at the rig) OR the owner-declared
                // per-radio remote waiver (Settings > Radios) — a remote-base owner
                // is never at their radio and must not be locked out of it.
                string? declineNote = null;
                _rig.RequirePortSettingsAuthority(
                    reason: Lexicon.Get("settings.network.authority_reason"),
                    onConfirmed: () =>
                    {
                        // Confirmation dialog with default focus on No for conservative safety.
                        var confirm = new ConfirmPortForwardApplyDialog(wantEnabled, tcp, udp);
                        confirm.Owner = this;
                        if (confirm.ShowDialog() != true)
                        {
                            declineNote = Lexicon.Get("settings.network.forwarding_declined");
                            return;
                        }
                        var outcome = PerformPortForwardApply(wantEnabled, tcp, udp);
                        string? failNote = FilePortForwardOutcome(outcome, NetworkCurrentStateText.Text,
                            applied, refused, failed);
                        if (failNote != null) NetworkCurrentStateText.Text = failNote;
                    },
                    onDenied: () =>
                    {
                        declineNote = Lexicon.Get("settings.network.authority_denied");
                    });
                if (declineNote != null)
                {
                    NetworkCurrentStateText.Text = declineNote;
                    queued.Add(declineNote);
                }
            }

            // The connection tier is NOT saved here any more (the tiers work,
            // decisions 8 and 9): it is shown read-only on this tab and edited
            // per account in Manage SmartLink Accounts, where saving it also
            // records that the operator chose it.
            return true;
        }

        /// <summary>
        /// Where one port-forward command's outcome goes in the commit's lists.
        /// Done is applied. Refused: the hold has said so and the status line
        /// carries the same sentence; "The port forwarding command failed"
        /// after it was untrue (#486). Anything else did not land, so it is
        /// FAILED (#1088 repair, Codex's B3): until then it went into the
        /// waiting list beside a declined confirmation and denied authority,
        /// so OK said "Everything you set was saved" over it. A decline and a
        /// denial stay where they were. Returns the failure's sentence for the
        /// status line, or null.
        /// </summary>
        internal static string? FilePortForwardOutcome(GuardedOutcome outcome, string doneText,
            List<string> applied, List<string> refused, List<string> failed)
        {
            if (outcome == GuardedOutcome.Done)
            {
                applied.Add(doneText);
                return null;
            }
            if (outcome == GuardedOutcome.Refused)
            {
                refused.Add(FlexBase.HoldRefusalSentence("settings.guard.action.ports"));
                return null;
            }
            string note = Lexicon.Get("settings.network.forwarding_command_failed");
            failed.Add(note);
            return note;
        }

        /// <summary>
        /// Sprint 28 Phase 7 — extracted Apply body so both the guarded entrypoint
        /// and any future Apply callers reuse the same commit logic. Returns
        /// the rig's outcome: Done when the radio accepted the command,
        /// Refused when the change-nothing hold declined it (and has said so).
        /// </summary>
        private GuardedOutcome PerformPortForwardApply(bool enabled, int tcp, int udp)
        {
            var outcome = _rig.SetSmartLinkPortForwarding(enabled, tcp, udp);
            if (outcome == GuardedOutcome.Done)
            {
                // Sprint 27 Track A / Phase A.3 — also persist as account preference.
                // It is a record only: since 2026-08-29 nothing applies it to a
                // radio on connect, and the method that did was deleted on
                // 2026-11-06. This Apply is the only port writer. Only meaningful when a SmartLink
                // account is bound (gated by HasCurrentSmartLinkAccount). If the user
                // used advanced mode with separate TCP/UDP, we save the TCP value —
                // per-account model is single-port; advanced mode is per-session only.
                bool savedPreference = false;
                if (_rig.HasCurrentSmartLinkAccount)
                {
                    int? preference = enabled ? (int?)tcp : null;
                    savedPreference = _rig.SaveCurrentAccountListenPort(preference);

                    // The forced downgrade to Tier 1 whenever forwarding is off
                    // is gone (the tiers work, decision 8): an Apply writes the
                    // radio's port and nothing else; the tier is the account's.
                }

                // Track C wording fix: the radio does NOT listen on the applied
                // ports — they are the external ports it advertises. The router
                // recipe names the real radio-side ports (4994 TCP / 4993 UDP).
                string baseMessage = enabled
                    ? Lexicon.Get("settings.network.forwarding_applied", ("tcp", tcp), ("udp", udp))
                      + DescribeRouterMapping(tcp, udp)
                    : Lexicon.Get("settings.network.forwarding_disabled");
                string prefSuffix = savedPreference
                    ? (enabled
                        ? Lexicon.Get("settings.network.preference_saved",
                            ("email", _rig.CurrentSmartLinkAccountEmail))
                        : Lexicon.Get("settings.network.preference_cleared",
                            ("email", _rig.CurrentSmartLinkAccountEmail)))
                    : string.Empty;
                NetworkCurrentStateText.Text = baseMessage + prefSuffix;
                // What the radio now holds is what the fields show, so an
                // untouched second Apply offers nothing (#1065).
                RecordPortForwardShown();
                ScreenReaderOutput.Speak(enabled
                    ? Lexicon.Get("settings.network.forwarding_set_spoken", ("tcp", tcp))
                    : Lexicon.Get("settings.network.forwarding_disabled_spoken"),
                    VerbosityLevel.Terse, interrupt: true);
            }
            else if (outcome == GuardedOutcome.Refused)
            {
                // Not a failure — the operator's own hold refused it, and the
                // rig has already spoken the refusal by name. The status line
                // carries the same sentence so it can be re-read; the generic
                // "command failed" would be a lie with a worse diagnosis (#403).
                // Nothing is spoken here or by the caller (#486).
                NetworkCurrentStateText.Text = FlexBase.HoldRefusalSentence("settings.guard.action.ports");
            }
            else
            {
                // Nothing spoken here (#486, #1022): the one caller turns a
                // failure into the commit's own note ("The port forwarding
                // command failed"), which the Apply summary or the OK advisory
                // says. Speaking "Command failed." here as well said the
                // failure twice, the first cut by the close on OK.
                NetworkCurrentStateText.Text = Lexicon.Get("settings.network.command_failed");
            }
            return outcome;
        }

        /// <summary>
        /// Sprint 27 Track A / Phase A.3 — local validation of the TCP port
        /// field. Does NOT touch the radio, does NOT persist, does NOT test
        /// remote reachability. Verifies the value parses as an integer, is
        /// in the manual range (1024–65535), and warns on a small blocklist
        /// of ports likely to be in use by other common services. Announces
        /// the verdict to the Network tab's live region and speaks it.
        /// Actual reachability testing from the user's public IP to the
        /// radio is Track C's NetworkTest job, not this button's.
        /// </summary>
        private void TestPortButton_Click(object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(PortForwardTcpBox.Text, out int port))
            {
                NetworkCurrentStateText.Text = Lexicon.Get("settings.network.port_not_a_number");
                ScreenReaderOutput.Speak(Lexicon.Get("settings.network.port_not_a_number_spoken"),
                    VerbosityLevel.Terse, interrupt: true);
                PortForwardTcpBox.Focus();
                return;
            }
            if (!SmartLinkAccountManager.IsValidPort(port))
            {
                NetworkCurrentStateText.Text =
                    Lexicon.Get("settings.network.port_out_of_range", ("port", port));
                ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.network.port_out_of_range_spoken", ("port", port)),
                    VerbosityLevel.Terse, interrupt: true);
                PortForwardTcpBox.Focus();
                return;
            }
            // Common-conflict blocklist — ports above 1024 where users are likely
            // to already run unrelated services. Warn, don't block; the port is
            // still technically valid.
            string? conflictHint = port switch
            {
                3389 => Lexicon.Get("settings.network.port_conflict_remote_desktop"),
                5900 => Lexicon.Get("settings.network.port_conflict_vnc"),
                8080 => Lexicon.Get("settings.network.port_conflict_web"),
                _ => null,
            };
            if (conflictHint != null)
            {
                NetworkCurrentStateText.Text = Lexicon.Get("settings.network.port_valid_but_common",
                    ("port", port), ("conflictHint", conflictHint));
                ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.network.port_valid_but_common_spoken",
                        ("port", port), ("conflictHint", conflictHint)),
                    VerbosityLevel.Terse, interrupt: true);
                return;
            }
            NetworkCurrentStateText.Text = Lexicon.Get("settings.network.port_valid",
                ("port", port),
                ("tlsPort", FlexBase.SmartLinkRadioTlsPort),
                ("udpPort", FlexBase.SmartLinkRadioUdpPort));
            ScreenReaderOutput.Speak(Lexicon.Get("settings.network.port_valid_spoken", ("port", port)),
                VerbosityLevel.Terse, interrupt: true);
        }

        /// <summary>
        /// Sprint 27 Track C / Phase C.3 — run a SmartLink NetworkTest probe
        /// against the connected radio via the active session's runner. Full
        /// probe, not local validation (that's Te_st port above). Announces a
        /// one-line summary to the diagnostic live region and speaks it.
        /// Full report (with ToMarkdown + copy/save) lands in Track D.
        /// </summary>
        /// <summary>
        /// QB Track D (item 7) — the network test makes the radio probe its
        /// own ports from outside, and on a hole-punched session that probe
        /// is known to kill the live connection (Connected flipped false
        /// 5-60ms after TestConnectionResults in every 2026-08-05 field
        /// test; same reason the automatic post-connect probe is gated off
        /// on punched sessions). The user may still choose to run it — a
        /// silent gate would hide a working feature — but only after a
        /// confirmation that names the consequence. Returns true to proceed.
        /// Shared by the Network tab and Radio Setup step 6 buttons.
        /// </summary>
        private bool ConfirmNetworkTestOnPunchedSession()
        {
            // The method this connect used, not the radio's punch flag (the tiers work).
            if (_rig == null || !_rig.IsConnected || !_rig.IsWanConnection || !_rig.ConnectedByHolePunch)
                return true; // not a punched session — nothing to warn about

            var confirm = new ConfirmActionDialog(
                Lexicon.Get("settings.network.punched_test_title"),
                Lexicon.Get("settings.network.punched_test_body"),
                new[]
                {
                    Lexicon.Get("settings.network.punched_test_warning"),
                },
                question: Lexicon.Get("settings.network.punched_test_question"),
                yesLabel: Lexicon.Get("settings.network.punched_test_yes"),
                noLabel: Lexicon.Get("settings.network.punched_test_no"))
            {
                Owner = this,
            };
            if (confirm.ShowDialog() == true) return true;

            ScreenReaderOutput.Speak(Lexicon.Get("settings.network.punched_test_declined_spoken"),
                VerbosityLevel.Terse, interrupt: true);
            return false;
        }

        private async void TestNetworkButton_Click(object sender, RoutedEventArgs e)
        {
            await RunNetworkTestFlow(NetworkTabTestLine, NetworkTabTestWords);
        }

        /// <summary>
        /// One test running on one radio: the radio the test was started on and
        /// the serial it ran for. Its identity is what owns a line's running
        /// words (#1355 repair 6).
        /// </summary>
        private sealed class NetworkTestOperation
        {
            internal NetworkTestOperation(FlexBase rig, string serial)
            {
                Rig = rig;
                Serial = serial;
            }

            internal FlexBase Rig { get; }
            internal string Serial { get; }
        }

        /// <summary>
        /// The status line a network test writes to (the Network tab's result
        /// line, or Radio Setup step 6's), and which test, if any, its running
        /// words belong to.
        /// </summary>
        /// <remarks>
        /// #1355 repair 6, Codex's recheck of round 4: a test whose radio
        /// dropped, or that Settings no longer shows, has its result withheld,
        /// and its running words ("Probing SmartLink. Waiting for results")
        /// then stayed on the line for good, through the drop and a reconnect.
        /// Now the line goes back to its ordinary idle state when that test's
        /// result is withheld, or when Settings follows the connection away
        /// from it while it runs. Only the test that wrote the running words
        /// can retire them: a newer test's running words, or anything written
        /// since, are left alone.
        /// </remarks>
        private sealed class NetworkTestLine
        {
            private readonly Action<string> _write;
            private readonly Func<string> _idle;

            internal NetworkTestLine(Action<string> write, Func<string> idle)
            {
                _write = write;
                _idle = idle;
            }

            /// <summary>The test whose running words the line shows; null when it shows none.</summary>
            internal NetworkTestOperation? Running { get; private set; }

            /// <summary>A test's running words, which it then owns.</summary>
            internal void ShowRunning(NetworkTestOperation op, string text)
            {
                _write(text);
                Running = op;
            }

            /// <summary>Any other words: whatever running words the line showed are replaced.</summary>
            internal void Show(string text)
            {
                _write(text);
                Running = null;
            }

            /// <summary>
            /// The line back to its idle state, if it still shows
            /// <paramref name="op"/>'s running words; otherwise untouched.
            /// </summary>
            internal bool Retire(NetworkTestOperation op)
            {
                if (!ReferenceEquals(Running, op)) return false;
                Running = null;
                _write(_idle());
                return true;
            }

            /// <summary>
            /// Retire the running test's words if Settings, now showing
            /// <paramref name="now"/>, would no longer show its result.
            /// </summary>
            internal bool RetireUnlessShown(FlexBase? now) =>
                Running is { } op && !NetworkTestResultShown(op.Rig, op.Serial, now) && Retire(op);

            /// <summary>
            /// The line as its host's refresh writes it (#1355 repair 7): a
            /// test still running whose result Settings, now showing
            /// <paramref name="now"/>, would show keeps its running words, as
            /// on a reconnect of the same radio; otherwise the line shows its
            /// idle words for the radio now shown, and no test owns it.
            /// Returns whether the line was written.
            /// </summary>
            internal bool Refresh(FlexBase? now)
            {
                if (Running is { } op && NetworkTestResultShown(op.Rig, op.Serial, now)) return false;
                Show(_idle());
                return true;
            }
        }

        private NetworkTestLine? _networkTabTestLine;
        private NetworkTestLine? _setupTestLine;

        /// <summary>The Network tab's result line; idle, it is empty, as the tab opens with it.</summary>
        private NetworkTestLine NetworkTabTestLine => _networkTabTestLine ??= new NetworkTestLine(
            text => NetworkDiagnosticResultText.Text = text, () => "");

        /// <summary>Radio Setup step 6's line; idle, it says what the step says for the radio now shown.</summary>
        private NetworkTestLine SetupTestLine => _setupTestLine ??= new NetworkTestLine(
            text => SetupCheckStatus.Text = text, SetupCheckLine);

        /// <summary>
        /// Settings follows the connection (#1355): a test still running for a
        /// radio Settings no longer shows connected cannot show its result, so
        /// neither line goes on saying it runs. The idle words are read for
        /// the radio now shown.
        /// </summary>
        private void RetireNetworkTestsNoLongerShown()
        {
            bool network = _networkTabTestLine?.RetireUnlessShown(_rig) == true;
            bool setup = _setupTestLine?.RetireUnlessShown(_rig) == true;
            if (network || setup)
                JJTrace.Tracing.TraceLine("Settings: a running network test's status line was retired;"
                    + " Settings no longer shows its radio connected", System.Diagnostics.TraceLevel.Info);
        }

        /// <summary>
        /// Test seam: when set, the test flow awaits this in place of the
        /// radio's own <see cref="FlexBase.RunNetworkTestAsync"/>, so a test can
        /// hold the completion and deliver it later. Null in the app.
        /// </summary>
        internal Func<FlexBase, System.Threading.Tasks.Task<FlexBase.NetworkTestRun>>? NetworkTestForTests;

        /// <summary>
        /// What a test button says at each step. The Network tab and Radio
        /// Setup step 6 keep their own words; the flow is one.
        /// </summary>
        private sealed record NetworkTestWords(
            string Probing, string ProbingSpoken, string PunchDeclined,
            string FailedKey, string FailedSpoken, string IncompleteKey, string IncompleteSpoken);

        private static readonly NetworkTestWords NetworkTabTestWords = new(
            "settings.network.probing", "settings.network.probing_spoken", "settings.network.test_punched_declined",
            "settings.network.probe_failed", "settings.network.probe_failed_spoken",
            "settings.network.probe_incomplete", "settings.network.probe_incomplete_spoken");

        /// <summary>
        /// The tiers work, Track C: the one network test flow both buttons use.
        /// The gate first (testing with no radio of ours connected is built but
        /// switched off, <see cref="Radios.SmartLink.NetworkTestGate"/>), then
        /// the punched-session warning, unchanged, then the test through the
        /// radio's OWN brokering account's session or not at all
        /// (<see cref="FlexBase.RunNetworkTestAsync"/>): never the active
        /// session by fallback, never a sign-in. Returns the completed report,
        /// or null when none completed; the status line says why.
        /// </summary>
        private async System.Threading.Tasks.Task<Radios.SmartLink.NetworkDiagnosticReport?> RunNetworkTestFlow(
            NetworkTestLine line, NetworkTestWords words)
        {
            // The radio this test is for, held for the whole operation (#1355
            // repair 2): Settings now follows the connection, so _rig can be
            // replaced or cleared during the await below, and the report must
            // be read from the radio that ran it, under the serial it ran for.
            FlexBase? rig = _rig;
            string serial = rig?.DiagnosticRadioSerial ?? "";
            void show(string text) => line.Show(text);
            var gate = Radios.SmartLink.NetworkTestGate.Decide(rig != null && rig.IsConnected, serial);
            if (rig == null || gate == Radios.SmartLink.NetworkTestGateAnswer.NoRadio)
            {
                show(Lexicon.Get("settings.network.diag.test_no_radio"));
                ScreenReaderOutput.Speak(Lexicon.Get("settings.no_radio_connected"),
                    VerbosityLevel.Terse, interrupt: true);
                return null;
            }
            if (gate == Radios.SmartLink.NetworkTestGateAnswer.NeedsAConnectedRadio)
            {
                show(Lexicon.Get("settings.network.test_needs_a_radio"));
                ScreenReaderOutput.Speak(Lexicon.Get("settings.no_radio_connected"),
                    VerbosityLevel.Terse, interrupt: true);
                return null;
            }

            if (!ConfirmNetworkTestOnPunchedSession())
            {
                show(Lexicon.Get(words.PunchDeclined));
                return null;
            }

            // This test owns its running words until it shows a result, or its
            // result is withheld and the words are retired (repair 6).
            var op = new NetworkTestOperation(rig, serial);
            line.ShowRunning(op, Lexicon.Get(words.Probing));
            ScreenReaderOutput.Speak(Lexicon.Get(words.ProbingSpoken),
                VerbosityLevel.Terse, interrupt: true);

            FlexBase.NetworkTestRun run = null!;
            Exception? failure = null;
            try
            {
                var held = NetworkTestForTests?.Invoke(rig);
                run = held != null ? await held : await rig.RunNetworkTestAsync(forceRefresh: true);
            }
            catch (Exception ex)
            {
                failure = ex;
            }

            // Settings closed while the test ran (#1355, repair 1 of batch 36's
            // words, Codex's check): on either ending nothing more is done. A
            // closed window speaks no result, not even one for the radio it
            // still held, writes no line, refreshes no box and starts no new
            // diagnostic watcher that its own Closed could no longer stop.
            // Only the trace has it. Checked once, here, before anything below.
            if (_settingsWindowClosed)
            {
                JJTrace.Tracing.TraceLine("Settings: a network test ended after Settings closed; nothing was"
                    + (failure != null ? " shown for its failure" : " shown for its result"),
                    System.Diagnostics.TraceLevel.Info);
                return null;
            }

            RefreshNetworkDiagnosticSections();

            if (failure != null)
            {
                if (NetworkTestResultShown(rig, serial, _rig))
                {
                    show(Lexicon.Get(words.FailedKey, ("message", failure.Message)));
                    ScreenReaderOutput.Speak(Lexicon.Get(words.FailedSpoken),
                        VerbosityLevel.Terse, interrupt: true);
                }
                else
                {
                    line.Retire(op);
                    SayNetworkTestResultNotShown();
                }
                return null;
            }

            // The result is the tested radio's. Settings follows the connection,
            // so by now it may show that radio dropped, or another radio: then
            // the result is not put on its tab or spoken (repair 4, Codex's
            // recheck), and only the trace has it. Nothing below waits, so the
            // check holds to the last line.
            if (!NetworkTestResultShown(rig, serial, _rig))
            {
                JJTrace.Tracing.TraceLine("Settings: a network test finished for a radio Settings no longer shows"
                    + " connected; its result was not shown", System.Diagnostics.TraceLevel.Info);
                // Nor do its running words stay: the line goes back to what it
                // says with no test running, unless a newer test owns it.
                line.Retire(op);
                SayNetworkTestResultNotShown();
                return null;
            }

            var report = run.Report;
            if (report == null)
            {
                // Not sent: the radio's brokering account is unknown or not
                // signed in. Said as such; no other account is tried.
                string radioName = rig.NetworkDiagnosticInputsFor(run.Serial).RadioName;
                string why = run.Pairing.Kind == Radios.SmartLink.DiagnosticPairingKind.AccountNotSignedIn
                    ? Lexicon.Get("settings.network.diag.pairing_not_signed_in",
                        ("email", run.Pairing.Account), ("radioName", radioName))
                    : Lexicon.Get("settings.network.diag.pairing_no_account", ("radioName", radioName));
                show(why);
                ScreenReaderOutput.Speak(why, VerbosityLevel.Terse, interrupt: true);
                return null;
            }

            if (!report.ProbeCompleted)
            {
                show(Lexicon.Get(words.IncompleteKey, ("detail", report.ErrorDetail)));
                ScreenReaderOutput.Speak(Lexicon.Get(words.IncompleteSpoken),
                    VerbosityLevel.Terse, interrupt: true);
                return null;
            }

            // The summary by the one rule, then the five results, as before.
            var sections = rig.NetworkDiagnosticFor(run.Serial);
            string summary = string.IsNullOrEmpty(sections.SummaryLine)
                ? BuildNetworkDiagnosticSummary(report)
                : sections.SummaryLine + " " + BuildNetworkDiagnosticSummary(report);
            show(summary);
            ScreenReaderOutput.Speak(summary, VerbosityLevel.Terse, interrupt: true);
            return report;
        }

        /// <summary>
        /// Whether a network test's result may be shown: only while Settings
        /// still holds the radio the test ran on, connected (the same radio
        /// object, or a reconnect of it under the serial the test ran for).
        /// Pure but for reading the radios' connection bits.
        /// </summary>
        internal static bool NetworkTestResultShown(FlexBase tested, string testedSerial, FlexBase? now) =>
            now != null && now.IsConnected
            && (ReferenceEquals(now, tested)
                || (testedSerial.Length > 0
                    && string.Equals(RadioIdentity(now), testedSerial, StringComparison.OrdinalIgnoreCase)));

        /// <summary>Set when this window closes; see <see cref="SettingsWindowClosed"/>.</summary>
        private bool _settingsWindowClosed;

        private static int s_settingsWindowsMade;

        /// <summary>
        /// This window's own subject for <see cref="SayNetworkTestResultNotShown"/>;
        /// null until the window first says it, so a close with nothing said
        /// has nothing to take back. Made on first use, as tests build this
        /// window without its constructor.
        /// </summary>
        private string? _networkTestNoticeSubject;

        private string NetworkTestNoticeSubject => _networkTestNoticeSubject ??=
            Radios.Speech.SpeechSubject.NetworkTestResultNotShownIn(
                System.Threading.Interlocked.Increment(ref s_settingsWindowsMade)
                    .ToString(System.Globalization.CultureInfo.InvariantCulture));

        /// <summary>
        /// The window's Closed (#1355, repair 1 of batch 36's words, Codex's
        /// check). A network test that ends after this says nothing (see
        /// <see cref="RunNetworkTestFlow"/>). A withheld-result notice this
        /// window queued, still waiting for the reader behind other speech, is
        /// taken back from the delivery queue through its own subject: before
        /// this, the flag below only stopped a REPLAY, and the queued copy was
        /// still said after the window had gone. Only this window's notice:
        /// a newer test's result, being said or waiting, is not touched, and
        /// nothing is cut. A notice the reader had already been handed before
        /// the close is said to its end, because taking it back would mean
        /// cutting the reader, and with it whatever is queued behind; it is
        /// not said again if something then cuts it (the flag is its
        /// stillValid answer, and the subject is marked superseded).
        /// </summary>
        private void SettingsWindowClosed()
        {
            _settingsWindowClosed = true;
            if (_networkTestNoticeSubject != null)
                ScreenReaderOutput.Supersede(_networkTestNoticeSubject, "Settings closing before it was said");
        }

        /// <summary>
        /// A network test ended on the withheld-result path, finished or
        /// failed (#1355, batch 36 words, J5): said once, and only then, never
        /// at the connection change itself, because a reconnect of the same
        /// radio can still show the result. Spoken and never shown: the line
        /// stays its owner's (repairs 6 and 7), so a newer test's running
        /// words and a Copy or Save receipt are left alone. Queued, so it
        /// interrupts no newer test's own result; nothing once Settings has
        /// closed, a queued copy is taken back when it closes, and none is
        /// replayed after it closes (<see cref="SettingsWindowClosed"/>).
        /// </summary>
        private void SayNetworkTestResultNotShown()
        {
            if (_settingsWindowClosed) return;
            ScreenReaderOutput.Speak(Lexicon.Get("settings.network.test_result_not_shown"),
                VerbosityLevel.Terse, interrupt: false,
                subject: NetworkTestNoticeSubject,
                stillValid: () => !_settingsWindowClosed);
        }

        /// <summary>
        /// The tiers work, Track C: the diagnostic's three parts for the radio
        /// connected or selected, into BOTH the Network tab's box and Radio
        /// Setup step 6's, from this one method, so the two never disagree.
        /// </summary>
        private void RefreshNetworkDiagnosticSections()
        {
            if (NetworkDiagnosticSectionsText == null && SetupDiagnosticSectionsText == null) return;
            EnsureDiagnosticFollower();
            string text;
            try
            {
                string serial = _rig?.DiagnosticRadioSerial ?? "";
                text = _rig == null || string.IsNullOrWhiteSpace(serial)
                    ? Lexicon.Get("settings.network.diag.test_no_radio")
                    : _rig.NetworkDiagnosticFor(serial).ToText();
            }
            catch (Exception ex)
            {
                JJTrace.Tracing.TraceLine($"RefreshNetworkDiagnosticSections: {ex.Message}",
                    System.Diagnostics.TraceLevel.Warning);
                return;
            }
            if (NetworkDiagnosticSectionsText != null) NetworkDiagnosticSectionsText.Text = text;
            if (SetupDiagnosticSectionsText != null) SetupDiagnosticSectionsText.Text = text;
        }

        /// <summary>
        /// The tiers work, Track C repair 1 (Codex's check, B2): entering the
        /// Network or Radio Setup category recomputes both diagnostic boxes, so
        /// a choice or tier saved elsewhere since they were last drawn is shown
        /// as it stands now. Only the TabControl's own change counts; a combo
        /// box on a page raises the same routed event.
        /// </summary>
        private void WatchDiagnosticCategories()
        {
            SettingsTabs.SelectionChanged += (s, e) =>
            {
                if (!ReferenceEquals(e.OriginalSource, SettingsTabs)) return;
                if (SettingsTabs.SelectedItem is System.Windows.Controls.TabItem tab
                    && (tab.Header as string) is "Network" or "Radio Setup")
                    RefreshNetworkDiagnosticSections();
            };
        }

        private Radios.SmartLink.ConnectRecordFollower? _diagnosticFollower;

        /// <summary>
        /// Refresh the diagnostic when a connect to THIS radio files its
        /// record. The store's callbacks come on the connect's thread and can
        /// arrive out of order, so the follower only asks "is this my radio?",
        /// and the refresh, on this window's thread, re-reads the record.
        /// </summary>
        private void EnsureDiagnosticFollower()
        {
            if (_diagnosticFollower != null) return;
            _diagnosticFollower = new Radios.SmartLink.ConnectRecordFollower(
                () => _rig?.DiagnosticRadioSerial,
                run => Dispatcher.BeginInvoke(run),
                _ => RefreshNetworkDiagnosticSections());
            Closed += (_, _) => _diagnosticFollower?.Dispose();
        }

        /// <summary>
        /// The tiers work, Track C: Copy report and Save report export the
        /// diagnostic's three parts for the radio connected or selected, as
        /// prose and bullets. Null when no radio is known. Until this they
        /// exported the newest test of ANY radio, alone.
        /// </summary>
        private string? DiagnosticExport(out DateTime writtenUtc)
        {
            writtenUtc = DateTime.UtcNow;
            string serial = _rig?.DiagnosticRadioSerial ?? "";
            if (_rig == null || string.IsNullOrWhiteSpace(serial)) return null;
            return _rig.NetworkDiagnosticFor(serial).ToMarkdown(serial, writtenUtc);
        }

        private static string BuildNetworkDiagnosticSummary(Radios.SmartLink.NetworkDiagnosticReport r)
        {
            string Yn(bool? v) => v switch
            {
                true => Lexicon.Get("settings.network.diagnostic_yes"),
                false => Lexicon.Get("settings.network.diagnostic_no"),
                null => Lexicon.Get("settings.network.diagnostic_unknown"),
            };
            return Lexicon.Get("settings.network.diagnostic_summary",
                ("upnpTcp", Yn(r.UpnpTcpReachable)),
                ("upnpUdp", Yn(r.UpnpUdpReachable)),
                ("manualTcp", Yn(r.ManualForwardTcpReachable)),
                ("manualUdp", Yn(r.ManualForwardUdpReachable)),
                ("holePunch", Yn(r.NatSupportsHolePunch)));
        }

        /// <summary>
        /// Sprint 27 Track D / Phase D.3 — copy the last NetworkDiagnosticReport
        /// to the clipboard as markdown. Precondition: a probe has run at
        /// least once (Test network button or an auto-probe). Announces
        /// success / "no report available yet" via live region + speech.
        /// </summary>
        /// <remarks>
        /// Every receipt goes through <see cref="NetworkTabTestLine"/> (#1355
        /// repair 7): a receipt written past it left a running test owning the
        /// line, and that test's retirement then erased the receipt.
        /// </remarks>
        private void CopyNetworkReportButton_Click(object sender, RoutedEventArgs e)
        {
            string? markdown = DiagnosticExport(out _);
            if (markdown == null)
            {
                NetworkTabTestLine.Show(Lexicon.Get("settings.network.diag.test_no_radio"));
                ScreenReaderOutput.Speak(Lexicon.Get("settings.network.no_report_to_copy_spoken"),
                    VerbosityLevel.Terse, interrupt: true);
                return;
            }
            try
            {
                System.Windows.Clipboard.SetText(markdown);
                NetworkTabTestLine.Show(Lexicon.Get("settings.network.report_copied"));
                ScreenReaderOutput.Speak(Lexicon.Get("settings.network.report_copied_spoken"),
                    VerbosityLevel.Terse, interrupt: true);
            }
            catch (Exception ex)
            {
                NetworkTabTestLine.Show(
                    Lexicon.Get("settings.network.copy_failed", ("message", ex.Message)));
                ScreenReaderOutput.Speak(Lexicon.Get("settings.network.copy_failed_spoken"),
                    VerbosityLevel.Terse, interrupt: true);
            }
        }

        /// <summary>
        /// Sprint 27 Track D / Phase D.3 — save the last NetworkDiagnosticReport
        /// to a file via SaveFileDialog. Default filename encodes the
        /// timestamp so successive saves don't overwrite each other silently.
        /// </summary>
        /// <remarks>Every receipt through <see cref="NetworkTabTestLine"/>, as Copy's (#1355 repair 7).</remarks>
        private void SaveNetworkReportButton_Click(object sender, RoutedEventArgs e)
        {
            string? markdown = DiagnosticExport(out DateTime writtenUtc);
            if (markdown == null)
            {
                NetworkTabTestLine.Show(Lexicon.Get("settings.network.diag.test_no_radio"));
                ScreenReaderOutput.Speak(Lexicon.Get("settings.network.no_report_to_save_spoken"),
                    VerbosityLevel.Terse, interrupt: true);
                return;
            }

            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                FileName = $"JJFlex-NetworkDiagnostic-{writtenUtc:yyyy-MM-dd-HHmm}.md",
                DefaultExt = ".md",
                Filter = Lexicon.Get("settings.network.save_report_filter"),
                Title = Lexicon.Get("settings.network.save_report_title"),
            };
            bool? ok = dlg.ShowDialog(this);
            if (ok != true) return;

            try
            {
                System.IO.File.WriteAllText(dlg.FileName, markdown);
                NetworkTabTestLine.Show(
                    Lexicon.Get("settings.network.report_saved", ("fileName", dlg.FileName)));
                ScreenReaderOutput.Speak(Lexicon.Get("settings.network.report_saved_spoken"),
                    VerbosityLevel.Terse, interrupt: true);
            }
            catch (Exception ex)
            {
                NetworkTabTestLine.Show(
                    Lexicon.Get("settings.network.save_failed", ("message", ex.Message)));
                ScreenReaderOutput.Speak(Lexicon.Get("settings.network.save_failed_spoken"),
                    VerbosityLevel.Terse, interrupt: true);
            }
        }

        /// <summary>
        /// Sprint 27 Track D / Phase D.3 — open the help page that best
        /// matches the current (status, report, mode) state. Falls back to
        /// Network Diagnostics when the resolver returns null (e.g., session is
        /// Connected but the user wants to look things up anyway).
        ///
        /// Since the 2026-10-27 help rework (#826, ruled yes by Noel) the page
        /// opens in the help through <see cref="HelpLauncher"/>, like every F1
        /// page, instead of as a loose Markdown file in whatever program Windows
        /// associates with .md. A loose file would now open with the page's YAML
        /// keyword block read aloud first, and it was a second copy to ship.
        /// HelpLauncher speaks its own failures; on success the help window takes
        /// focus and is what the screen reader reads, as for F1.
        /// </summary>
        private void NetworkHelpButton_Click(object sender, RoutedEventArgs e)
        {
            string key = _rig?.CurrentHelpDocFileName
                ?? Radios.SmartLink.SessionStatusMessages.HelpKeyNetworkDiagnostics;
            HelpLauncher.ShowHelp(key);
        }

        /// <summary>
        /// Sprint 27 Track D / Phase D.3 — update the process-wide verbose
        /// flag immediately on checkbox toggle (no Apply click required;
        /// verbose is a viewing preference, not a radio / account preference).
        /// </summary>
        private void VerboseDiagnosticsCheck_Click(object sender, RoutedEventArgs e)
        {
            bool newState = VerboseDiagnosticsCheck?.IsChecked == true;
            Radios.SmartLink.DiagnosticVerbosityPreference.Verbose = newState;
            // DELETED: the CheckBox announces its own name and new state. The
            // setting takes effect exactly as the box shows - no read-back, no
            // divergence - so this restated it and cut the announcement to do
            // so.
        }

        // Typing sound combo order: always-available audio modes first, then any
        // unlocked easter-egg modes, then "Off" pinned at the end. "Off" lives at
        // the bottom of the list independent of how many easter eggs are unlocked
        // so the "disabled" choice is always where users expect it.
        //   0: Musical notes, 1: Single tone, 2: Random tones
        //   3+: Mechanical keyboard (if unlocked), Touch-tone (if unlocked)
        //   last: Off
        private void PopulateTypingSoundCombo()
        {
            TypingSoundCombo.Items.Clear();
            // 0 — was "Click beep", maps to Beep enum
            TypingSoundCombo.Items.Add(Lexicon.Get("settings.sound.typing_musical_notes"));
            TypingSoundCombo.Items.Add(Lexicon.Get("settings.sound.typing_single_tone"));
            TypingSoundCombo.Items.Add(Lexicon.Get("settings.sound.typing_random_tones"));

            // Unlockable modes slot in between the always-on audio modes and "Off".
            bool mechUnlocked = FreqOutHandlers.IsCalibrationUnlocked(CalibrationEngine.Ref2, _audioConfig.TuningHash);
            bool dtmfUnlocked = FreqOutHandlers.IsCalibrationUnlocked(CalibrationEngine.Ref1, _audioConfig.TuningHash);

            int mechIdx = -1, dtmfIdx = -1;
            if (mechUnlocked)
            {
                mechIdx = TypingSoundCombo.Items.Count;
                TypingSoundCombo.Items.Add(Lexicon.Get("settings.sound.typing_mechanical_keyboard"));
            }
            if (dtmfUnlocked)
            {
                dtmfIdx = TypingSoundCombo.Items.Count;
                TypingSoundCombo.Items.Add(Lexicon.Get("settings.sound.typing_touch_tone"));
            }

            // "Off" is always last.
            int offIdx = TypingSoundCombo.Items.Count;
            TypingSoundCombo.Items.Add(Lexicon.Get("settings.sound.typing_off"));

            // Select current mode
            int idx = _audioConfig.TypingSound switch
            {
                TypingSoundMode.Beep => 0,
                TypingSoundMode.SingleTone => 1,
                TypingSoundMode.RandomTones => 2,
                TypingSoundMode.Off => offIdx,
                TypingSoundMode.Mechanical when mechIdx >= 0 => mechIdx,
                TypingSoundMode.TouchTone when dtmfIdx >= 0 => dtmfIdx,
                _ => 0
            };
            TypingSoundCombo.SelectedIndex = idx;
        }

        private bool SaveSettings()
        {
            // PTT tab — parse and validate
            if (!int.TryParse(PttTimeoutBox.Text, out int timeout) || timeout < 10 || timeout > 900)
            {
                MessageBox.Show(Lexicon.Get("settings.ptt.timeout_out_of_range"),
                    Lexicon.Get("settings.dialog_title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                SelectTabByHeader("PTT");  // Track C papercut: focusing a field on an unselected tab fails silently
                PttTimeoutBox.Focus();
                return false;
            }

            if (!int.TryParse(PttWarning1Box.Text, out int w1))
            {
                MessageBox.Show(Lexicon.Get("settings.ptt.warning1_not_a_number"),
                    Lexicon.Get("settings.dialog_title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                SelectTabByHeader("PTT");  // Track C papercut: focusing a field on an unselected tab fails silently
                PttWarning1Box.Focus();
                return false;
            }

            if (!int.TryParse(PttWarning2Box.Text, out int w2))
            {
                MessageBox.Show(Lexicon.Get("settings.ptt.warning2_not_a_number"),
                    Lexicon.Get("settings.dialog_title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                SelectTabByHeader("PTT");  // Track C papercut: focusing a field on an unselected tab fails silently
                PttWarning2Box.Focus();
                return false;
            }

            if (!int.TryParse(PttOhCrapBox.Text, out int ohCrap))
            {
                MessageBox.Show(Lexicon.Get("settings.ptt.final_warning_not_a_number"),
                    Lexicon.Get("settings.dialog_title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                SelectTabByHeader("PTT");  // Track C papercut: focusing a field on an unselected tab fails silently
                PttOhCrapBox.Focus();
                return false;
            }

            if (!int.TryParse(PttAlcBox.Text, out int alc) || alc < 0 || (alc > 0 && alc < 10) || alc > 300)
            {
                MessageBox.Show(Lexicon.Get("settings.ptt.alc_out_of_range"),
                    Lexicon.Get("settings.dialog_title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                SelectTabByHeader("PTT");  // Track C papercut: focusing a field on an unselected tab fails silently
                PttAlcBox.Focus();
                return false;
            }

            if (!int.TryParse(PttTuneReminderBox.Text, out int tuneReminder)
                || tuneReminder < PttConfig.TuneReminderMinSeconds || tuneReminder > PttConfig.TuneReminderMaxSeconds)
            {
                MessageBox.Show(Lexicon.Get("settings.ptt.tune_reminder_out_of_range",
                        ("min", PttConfig.TuneReminderMinSeconds), ("max", PttConfig.TuneReminderMaxSeconds)),
                    Lexicon.Get("settings.dialog_title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                SelectTabByHeader("PTT");  // Track C papercut: focusing a field on an unselected tab fails silently
                PttTuneReminderBox.Focus();
                return false;
            }

            // The keyer speed (#879), validated with the rest before anything is written.
            if (!ValidateKeyerSpeed()) return false;

            // Write back to PttConfig (Validate() will clamp)
            _pttConfig.TimeoutSeconds = timeout;
            _pttConfig.TuneReminderSeconds = tuneReminder;
            _pttConfig.Warning1SecondsBeforeTimeout = w1;
            _pttConfig.Warning2SecondsBeforeTimeout = w2;
            _pttConfig.OhCrapSecondsBeforeTimeout = ohCrap;
            _pttConfig.AlcAutoReleaseSeconds = alc;
            _pttConfig.SpeechEnabled = PttSpeechCheckbox.IsChecked == true;
            _pttConfig.AnnounceTransmitSlice = PttAnnounceSliceCheckbox.IsChecked == true;
            // #863: with the audio settings, made live by _audioConfig.Apply().
            _audioConfig.TransmitElsewhereNotice = Math.Clamp(TransmitElsewhereCombo.SelectedIndex, 0, 2);
            _pttConfig.ChirpEnabled = ChirpEnabledCheckbox.IsChecked == true;
            // The VOX send box (#835): saved with the audio settings, made live by
            // _audioConfig.Apply() below.
            _audioConfig.VoxSendKeysRadio = VoxSendBoxCheckbox.IsChecked == true;
            _pttConfig.CutTransmitOnReflectedAlarm = ReflectedCutCheckbox.IsChecked == true;
            _pttConfig.Validate();

            // Tuning tab
            if (CoarseStepCombo.SelectedIndex >= 0 && CoarseStepCombo.SelectedIndex < _coarseStepOptions.Count)
                CoarseTuneStep = _coarseStepOptions[CoarseStepCombo.SelectedIndex].Hz;
            if (FineStepCombo.SelectedIndex >= 0 && FineStepCombo.SelectedIndex < _fineStepOptions.Count)
                FineTuneStep = _fineStepOptions[FineStepCombo.SelectedIndex].Hz;
            BandMemoryEnabled = BandMemoryCheckbox.IsChecked == true;
            _pttConfig.BandMemoryEnabled = BandMemoryEnabled;
            if (FreqUnitsCombo.SelectedIndex >= 0)
                _pttConfig.FrequencyDisplayUnits = (Radios.FrequencyUnits)FreqUnitsCombo.SelectedIndex;
            // #979: with the audio settings, so it is kept with no radio
            // connected; made live by _audioConfig.Apply() below.
            _audioConfig.FilterWidthUnits = FilterUnitsCheckbox.IsChecked != false;

            // Tuning debounce
            _audioConfig.TuneDebounceEnabled = TuneDebounceCheckbox.IsChecked == true;
            if (int.TryParse(DebounceDelayBox.Text, out int debounceMs))
                _audioConfig.TuneDebounceMs = Math.Clamp(debounceMs, 50, 1000);
            else
                _audioConfig.TuneDebounceMs = 300;
            // #1429: the apply pause, saved with the debounce it sits beside.
            int pauseIndex = FrequencyApplyPauseCombo.SelectedIndex;
            if (pauseIndex >= 0 && pauseIndex < Radios.FrequencyApplyPause.ChoicesMs.Count)
                _audioConfig.FrequencyApplyPauseMs = Radios.FrequencyApplyPause.ChoicesMs[pauseIndex];

            // License tab — write back to LicenseConfig. The class only when
            // the operator moved the list (#1309, #1281): an untouched tab
            // leaves the stored class exactly as it was, a held Novice or a
            // stored "none" included.
            // The baseline advances with each write (repair round 1), so a second
            // commit after Apply is judged against what Apply wrote.
            int selIdx = LicenseClassCombo.SelectedIndex;
            _licenseClassIndexCommitted = LicenseConfig.CommitClassFromList(_licenseConfig, selIdx, _licenseClassIndexCommitted);
            _licenseConfig.BoundaryNotifications = BandBoundaryCheckbox.IsChecked == true;
            _licenseConfig.TxLockout = TxLockoutCheckbox.IsChecked == true;
            // #1306: into the audio settings, made live by _audioConfig.Apply()
            // below and kept in the root file by PersistUserScope. The newer
            // choice wins: see SettingsDialog.CallsignCheck.cs.
            SaveCallsignCheck();
            int cIdx = CountryCombo.SelectedIndex;
            _licenseConfig.Country = cIdx >= 0 && cIdx < _countryMap.Length ? _countryMap[cIdx].Item1 : "US";
            _licenseConfig.EnforceTxRules = EnforceTxRulesCheckbox.IsChecked == true;
            SaveTransmitHoldSwitch();   // #1161: see SettingsDialog.PowerCaps.cs

            // Audio tab — master volume
            _audioConfig.MasterVolume = MasterVolumeControl.Value / 100f;

            // Alert section
            _audioConfig.AlertVolume = EarconVolumeControl.Value / 100f;
            _audioConfig.MasterEarconVolume = EarconVolumeControl.Value; // backward compat

            // Meter section
            _audioConfig.MeterMasterVolume = MeterVolumeControl.Value / 100f;
            // The alert and meter devices, against the list the combos were
            // filled from (see SettingsDialog.Audio.cs).
            CommitDeviceChoices();
            int presetIdx = MeterPresetCombo.SelectedIndex;
            if (presetIdx >= 0 && presetIdx < MeterPresetOptions.Length)
                _audioConfig.MeterPreset = MeterPresetOptions[presetIdx];
            _audioConfig.PeakWatcherEnabled = PeakWatcherCheck.IsChecked == true;
            _audioConfig.MeterSpeechEnabled = MeterSpeechCheck.IsChecked == true;

            // Typing sound mode — map combo index back to enum. Order mirrors
            // PopulateTypingSoundCombo exactly:
            //   0-2: Musical notes, Single tone, Random tones
            //   3+:  Mechanical (if unlocked), then DTMF (if unlocked)
            //   last: Off (always pinned to the end)
            bool mechUnlocked = FreqOutHandlers.IsCalibrationUnlocked(CalibrationEngine.Ref2, _audioConfig.TuningHash);
            bool dtmfUnlocked = FreqOutHandlers.IsCalibrationUnlocked(CalibrationEngine.Ref1, _audioConfig.TuningHash);
            int tsIdx = TypingSoundCombo.SelectedIndex;
            int mechIdx = mechUnlocked ? 3 : -1;
            int dtmfIdx = dtmfUnlocked ? (mechUnlocked ? 4 : 3) : -1;
            int offIdx = 3 + (mechUnlocked ? 1 : 0) + (dtmfUnlocked ? 1 : 0);
            _audioConfig.TypingSound = tsIdx switch
            {
                0 => TypingSoundMode.Beep,
                1 => TypingSoundMode.SingleTone,
                2 => TypingSoundMode.RandomTones,
                _ when tsIdx == offIdx => TypingSoundMode.Off,
                _ when tsIdx == mechIdx => TypingSoundMode.Mechanical,
                _ when tsIdx == dtmfIdx => TypingSoundMode.TouchTone,
                _ => TypingSoundMode.Beep
            };

            // Braille section
            _audioConfig.BrailleEnabled = BrailleEnabledCheck.IsChecked == true;
            int[] cellOpts = { 20, 32, 40, 80 };
            int bcIdx = BrailleCellsCombo.SelectedIndex;
            _audioConfig.BrailleCellCount = bcIdx >= 0 && bcIdx < cellOpts.Length ? cellOpts[bcIdx] : 40;

            // Verbosity & Notifications tab. Only a level chosen in this
            // dialog is a choice (#1014, repair round 3, Codex's blocker): an
            // untouched combo still shows the level Settings opened with, and
            // the verbosity key may have chosen another since, so the live
            // level is kept and the key's own save stands.
            PutVerbosity(_audioConfig, _verbosityChosenHere, SpeechVerbosityCombo.SelectedIndex, ScreenReaderOutput.CurrentVerbosity);
            // The latest choice wins (#1014, repair round 2): a level the
            // verbosity key held for the first power-on, or its save still
            // pending, yields to this one, which Apply below makes live and
            // the commit saves.
            if (_verbosityChosenHere) KeyCommands.VerbosityChosenElsewhere("Settings");
            _audioConfig.MicVerdictOutput = Math.Clamp(MicVerdictOutputCombo.SelectedIndex, 0, 2);
            _audioConfig.FrequencyKeyReads = Math.Clamp(FrequencyKeyCombo.SelectedIndex, 0, 2);
            _audioConfig.EarconsEnabled = EarconsEnabledCheck.IsChecked == true;
            _audioConfig.EarconConnectionEnabled = EarconConnectionCheck.IsChecked == true;
            _audioConfig.EarconTransmitEnabled = EarconTransmitCheck.IsChecked == true;
            _audioConfig.EarconDialogsEnabled = EarconDialogsCheck.IsChecked == true;
            _audioConfig.EarconDialogTonesEnabled = EarconDialogTonesCheck.IsChecked == true;
            _audioConfig.EarconTuningEnabled = EarconTuningCheck.IsChecked == true;
            _audioConfig.EarconCommandsEnabled = EarconCommandsCheck.IsChecked == true;
            _audioConfig.EarconWarningsEnabled = EarconWarningsCheck.IsChecked == true;
            _audioConfig.RecorderBeepsEnabled = RecorderBeepsCheck.IsChecked == true;
            _audioConfig.RecorderSpeechEnabled = RecorderSpeechCheck.IsChecked == true;
            if (PlaybackRadioLevelCombo.SelectedIndex >= 0 && PlaybackRadioLevelCombo.SelectedIndex < RxPlaybackLevel.Choices.Length)
            {
                RxPlaybackLevel.Level = RxPlaybackLevel.Choices[PlaybackRadioLevelCombo.SelectedIndex];
                _audioConfig.RecordingPlaybackRadioLevel = RxPlaybackLevel.LevelName(RxPlaybackLevel.Level);
            }
            _audioConfig.CwNotificationsEnabled = CwNotificationsCheck.IsChecked == true;
            // Sprint 33 Track F. Read back by index rather than by the label
            // text: the labels are user-facing prose and will be reworded, and
            // a setting that stops persisting the day someone improves a
            // sentence is the worst kind of coupling.
            _audioConfig.EarconVoiceSet = Math.Clamp(AlertToneSetCombo.SelectedIndex, 0,
                EarconVoices.SetLabels.Count - 1);
            _audioConfig.CwPitchFollowsRadio = CwPitchSourceCombo.SelectedIndex == 1;
            int wave = CwWaveformCombo.SelectedIndex;
            _audioConfig.CwWaveform = wave >= 0 && wave < EarconVoices.CwWaveforms.Count
                ? EarconVoices.CwWaveforms[wave].Id
                : EarconVoices.DefaultCwWaveformId;
            if (int.TryParse(CwSidetoneBox.Text, out int sidetone) && sidetone >= 400 && sidetone <= 1200)
                _audioConfig.CwSidetoneHz = sidetone;
            // Sprint 26 Phase 6: soft cap raised from 30 to 60 WPM for CW experts.
            if (int.TryParse(CwSpeedBox.Text, out int cwSpeed) && cwSpeed >= 10 && cwSpeed <= 60)
                _audioConfig.CwSpeedWpm = cwSpeed;
            _audioConfig.CwModeAnnounce = CwModeAnnounceCheck.IsChecked == true;

            // Sync the meter tones checkbox on Notifications tab with Audio tab
            _audioConfig.MeterTonesEnabled = MeterTonesNotifCheck.IsChecked == true;

            _audioConfig.ShowPanadapter = ShowPanadapterCheck.IsChecked == true;
            _audioConfig.AnnounceSwrAfterTune = AnnounceSwrAfterTuneCheck.IsChecked == true;
            _audioConfig.SpeakConnectionProgress = SpeakConnectionProgressCheck.IsChecked == true;
            _stationSaveOfferShown = PutStationSaveOffer(_audioConfig, _stationSaveOfferShown,
                OfferStationSaveOnDisconnectCheck.IsChecked == true);
            // The one countdown (#835), made live by Apply() below.
            CommitCountdown();
            // #999's overwrite warning is committed in ApplyAllSettings, so a
            // save that did not land reaches the commit's failed list (#1088).
            // The alert sound delay (#855), likewise: Apply() reopens the alert device with it.
            CommitAlertBuffer();

            // #116 / #384 — the duck and the per-sound trims apply LIVE (they
            // are found by ear; see InitializeSoundAdjustments), so by now the
            // statics are ahead of this config object. Capture them back
            // BEFORE Apply(), or Apply() would push the stale values loaded at
            // dialog-open straight over the ones the operator just set and
            // auditioned — and the commit's CaptureFromEngine would then
            // persist the wiped state as if it were chosen.
            // #1369: the PC output volume slider applies live too, and only
            // live, so it is captured back with them. Missed, Apply() put the
            // value Settings opened with back at every OK, with a radio or
            // without, and the save that follows kept the old one. Safe on an
            // untouched control only because launch applies the saved values
            // to these statics (AudioOutputConfig.ApplyValuesEditedLive).
            _audioConfig.CaptureValuesEditedLive();

            // Apply audio settings immediately
            _audioConfig.Apply();

            // The mode cycle, into the same operator file saved just below.
            // See SettingsDialog.ModeCycle.cs.
            CommitModeCycle();

            // Sprint 28 Phase 1 — Accessibility tab: commit DoubleTapTolerance selection.
            // Save updates AccessibilityConfig.Current as a side effect, so any consumer
            // reading the static Current accessor sees the new value after this returns.
            AccessibilityConfig.Current.DoubleTapTolerance = GetSelectedDoubleTapTolerance();
            // Sprint 43 Track E (#318). Committed alongside the tolerance so
            // the whole Accessibility tab saves or does not save together.
            AccessibilityConfig.Current.SliceArrowOrder = GetSelectedSliceArrowOrder();
            // #1288: same file, same commit.
            AccessibilityConfig.Current.RepeaterOffsetSpokenIn = SelectedRepeaterOffsetUnit();
            // Sprint 45 Track D2 — the focus watchdog's off switch. Committed
            // here rather than applied on the Checked event: JJFlexDialog reads
            // AccessibilityConfig.Current on every tick, so a live-applied
            // toggle would take effect on the Settings dialog's OWN watchdog
            // while the operator was still deciding. IsChecked is nullable and
            // this box is never three-state; the ?? keeps a null reading as ON,
            // which is the safe direction for a rescue.
            AccessibilityConfig.Current.ReclaimStolenForeground =
                ReclaimForegroundCheckbox.IsChecked ?? true;
            // #517 repair one: into the file the application LOADS (the
            // settings root), with or without a radio. This was
            // Current.Save(ConfigDirectory, OperatorName), and ConfigDirectory
            // is the per-radio Radios folder, which nothing reads: every box on
            // this tab came back at the next start.
            AccessibilityConfig.SaveChoices();

            // Sprint 29 Track D — Updates tab.
            SaveUpdaterSettingsFromUi();

            return true;
        }

        /// <summary>
        /// Wired by NativeMenuBar. Runs after every successful commit — OK and
        /// Apply alike — and owns the app-side application and persistence that
        /// used to happen only after ShowDialog returned true (tuning steps to
        /// the handler, configs to disk). Without this, Apply-and-stay would
        /// save nothing until the dialog closed, which is the exact
        /// silently-not-kept defect this convention exists to end.
        /// </summary>
        public Action? SettingsApplied { get; set; }

        /// <summary>
        /// The whole commit, shared by OK and Apply (Track C: OK applies and
        /// closes, Apply applies and stays, Cancel discards — the same pair on
        /// every settings screen). Validation-first: returns false with focus
        /// on the offending field and nothing half-committed.
        ///
        /// Queued intents get their own voice: anything that cannot take
        /// effect until a connection is reported plainly instead of implying
        /// it happened. On OK the report is an OK-only dialog — the window is
        /// about to close, and speech alone is ephemeral, never reaches
        /// braille, and can be cut off. On Apply the dialog stays open, so the
        /// tab status lines hold the re-readable detail and one summary is
        /// spoken.
        /// </summary>
        /// <summary>
        /// False when the PTT tab edits a throwaway because no radio is
        /// connected (set by NativeMenuBar): its changes are not kept, and the
        /// commit says so (the 8600 bench's Fail 3, #496).
        /// </summary>
        public bool PttSettingsHaveAHome { get; set; } = true;

        /// <summary>
        /// The operator's license when Home holds none because no radio has
        /// been connected (set by NativeMenuBar): saved by the commit when it
        /// changed, and named as not saved when there is no operator.
        /// </summary>
        public LicenseWithoutRadio? NoRadioLicense { get; set; }

        /// <summary>The PTT tab's settings as the dialog opened on them.</summary>
        private string _pttAtOpen;

        private bool ApplyAllSettings(bool closing)
        {
            // All or nothing (#1161 repair round 2): the per-radio edits and the
            // port-forward ports are validated before anything is saved or made
            // live, so a refusal leaves the licence, the figures and the holds'
            // baseline exactly as the last commit left them.
            if (!ValidateBeforeAnythingIsSaved()) return false;   // see SettingsDialog.PowerCaps.cs
            if (!SaveSettings()) return false;
            // DRAFT PROSE (#496, rulings round two): never "Settings saved." over
            // a PTT change that had nowhere to go.
            bool pttDropped = PttConfig.ChangesNotKept(_pttAtOpen, _pttConfig, PttSettingsHaveAHome);

            var queued = new List<string>();   // saved, but waits for a connection (or was declined)
            var applied = new List<string>();  // done now
            var failed = new List<string>();   // tried and did not land: never counted as done (#1088)

            // #999: saved for the radio it was shown for; a save that did not
            // land is failed (#1088 repair). Here, first, rather than in
            // SaveSettings, which runs before these lists exist: nothing after
            // the call's old place there returns false, so it runs exactly
            // whenever it did.
            CommitSliceOverwriteSetting(failed);

            if (!CommitRadioProfiles(queued, applied, failed)) return false;
            CommitSetupRadioNameIfDirty(applied, failed);
            var refused = new List<string>(); // refused by the change-nothing hold: neither sent nor saved
            if (!CommitPortForwardIfDirty(queued, applied, refused, failed)) return false;
            CommitSystemWideKeysIfDirty(applied, failed);   // Sprint 48 Track E (#307): see SettingsDialog.SystemWideKeys.cs
            CommitKeyerSpeedIfChanged(queued, failed);   // #879: see SettingsDialog.KeyerSpeed.cs
            string? licenseNote = NoRadioLicense == null ? null : LicenseWithoutRadio.CommitNote(NoRadioLicense.Commit());
            if (licenseNote != null) failed.Add(licenseNote);

            _audioConfig.TakeSaveRefused();   // only this commit's own save counts
            SettingsApplied?.Invoke();
            VerbosityCommitted();       // #1014 repair 4: the choice is spent; see VerbosityCommitted
            CallsignCheckCommitted();   // #1306 repair 2: Apply is a commit; see SettingsDialog.CallsignCheck.cs
            bool audioSaved = NoteAudioSave(_audioConfig, failed);
            if (audioSaved) DeviceChoicesCommitted(closing);   // the saved-device row follows what was saved; see SettingsDialog.Audio.cs
            ReevaluateTransmitHoldsIfChanged();   // #1161: after the licence is live

            // The tiers work, Track C repair 1 (Codex's check, B2): a saved
            // change to this radio's connection choice changes "Policy as it
            // stands now", and Apply keeps the dialog open, so both diagnostic
            // boxes are recomputed from the saved settings here, as Copy report
            // already does. The recorded policy is the last connect's record and
            // does not move.
            RefreshNetworkDiagnosticSections();

            var said = CommitAnnouncement(closing, pttDropped, refused, queued, applied, failed);
            if (said.Advisory != null)
                AdvisoryDialog.Show(Lexicon.Get("settings.commit.some_items_wait_title"), said.Advisory);
            else
                ScreenReaderOutput.Speak(said.Spoken!, VerbosityLevel.Terse, interrupt: said.Interrupt);
            return true;
        }

        /// <summary>
        /// The audio settings were just saved, or not: a refusal (the file is locked, or the
        /// write failed) joins what this commit could not save, so the receipt never says
        /// everything was saved. False when it was refused. The sentence says nothing about
        /// what is in use: a refused save whose file was free again took the file's values
        /// into this config, which the window then applies, and one still locked did not.
        /// </summary>
        internal static bool NoteAudioSave(AudioOutputConfig config, List<string> failed)
        {
            if (!config.TakeSaveRefused()) return true;
            failed.Add(Lexicon.Get("settings.audio.settings_not_saved"));
            return false;
        }

        /// <summary>
        /// The whole commit's final word, decided in one pure place so every
        /// branch can be tested without a window (#486, repair two): OK with
        /// something waiting writes an advisory; otherwise one sentence is
        /// spoken. A change the change-nothing hold refused is never counted
        /// as saved: the advisory then leads with the other settings only and
        /// carries the hold's sentence so it can be re-read, and the spoken
        /// sentence waits its turn behind the hold's.
        /// </summary>
        /// <remarks>
        /// <b>Four outcomes (#1088): refused, queued, applied, and failed.</b>
        /// A change that was tried and did not land (a keyer speed, a radio
        /// rename or a radio profile that could not be saved) is FAILED: it is
        /// always said, on OK and on Apply, whatever else is waiting, and it is
        /// never counted as done, so the summary then speaks for the other
        /// settings only. Until #1088 the failures went into the applied list,
        /// so OK with nothing waiting said only "Settings saved." and OK with
        /// something waiting listed the failure under "Done right away".
        /// <para><b>Push-to-talk changes with no radio to keep them are a
        /// failure like any other</b> (#1088, the words round): their sentence
        /// leads the failures in every combination. Until then it was the
        /// spoken summary's key only, so OK with anything waiting returned
        /// before reading it and the advisory never said it, and could even
        /// say everything was saved.</para>
        /// <para><b>On Apply with something waiting there is no aggregate
        /// summary</b> (#1088, the words round): a waiting note can be a
        /// declined or denied change that was not saved at all, so "Your other
        /// settings were applied" or "saved" ahead of it was untrue. The notes
        /// speak for themselves.</para>
        /// </remarks>
        internal static (string? Advisory, string? Spoken, bool Interrupt) CommitAnnouncement(bool closing, bool pttDropped,
            IReadOnlyList<string> refused, IReadOnlyList<string> queued, IReadOnlyList<string> applied,
            IReadOnlyList<string>? failed = null)
        {
            failed ??= Array.Empty<string>();
            if (pttDropped)
            {
                var withPtt = new List<string>(failed.Count + 1) { Lexicon.Get("settings.commit.ptt_not_saved") };
                withPtt.AddRange(failed);
                failed = withPtt;
            }
            bool holdRefused = refused.Count > 0;
            bool anyFailed = failed.Count > 0;
            if (closing && queued.Count > 0)
            {
                // The lead when a change was refused, or did not land (#1088):
                // the same words today, two keys so either can change alone.
                var body = new System.Text.StringBuilder(Lexicon.Get(holdRefused || anyFailed
                    ? "settings.commit.some_items_wait_lead_refused"
                    : "settings.commit.some_items_wait_lead"));
                foreach (var note in queued)
                {
                    body.AppendLine();
                    body.AppendLine();
                    body.Append(note);
                }
                // The hold's own sentence, so the refusal it said can be
                // re-read here, after the window change has cut it off.
                foreach (var note in refused)
                {
                    body.AppendLine();
                    body.AppendLine();
                    body.Append(note);
                }
                // What did not land, on its own: never under "Done right away".
                foreach (var note in failed)
                {
                    body.AppendLine();
                    body.AppendLine();
                    body.Append(note);
                }
                if (applied.Count > 0)
                {
                    body.AppendLine();
                    body.AppendLine();
                    body.Append(Lexicon.Get("settings.commit.done_right_away_lead")
                        + string.Join(" ", applied));
                }
                return (body.ToString(), null, false);
            }

            var said = CommitSummary(closing, pttDropped, holdRefused, anyFailed);
            // Apply with something waiting: no aggregate summary, the notes
            // speak (see the remarks).
            bool notesSpeak = !closing && queued.Count > 0;
            string summary = notesSpeak ? "" : Lexicon.Get(said.Key);
            // OK closes the dialog, and Home's return announcement interrupts
            // about 70 ms into the hold's sentence; the arbiter replays only
            // what is still owed, which was this summary alone (the 2026-11-09
            // harness). So on OK the hold's sentence is folded into the one
            // final sentence, which is what survives the close (repair two).
            if (closing && holdRefused)
                summary = string.Join(" ", refused) + " " + summary;
            // What did not land is said first, on OK and on Apply (#1088).
            if (anyFailed)
                summary = string.Join(" ", failed) + " " + summary;
            if (!closing)
            {
                if (queued.Count > 0)
                    summary = summary.TrimEnd() + Lexicon.Get("settings.commit.waiting_lead") + string.Join(" ", queued);
                else if (applied.Count > 0)
                    summary += " " + string.Join(" ", applied);
            }
            return (null, summary.Trim(), said.Interrupt);
        }

        /// <summary>
        /// The commit's spoken summary: which sentence, and whether it may cut
        /// off what is speaking. When the change-nothing hold refused a radio
        /// change in this commit, the hold has just said so: the summary then
        /// waits its turn, never interrupting, and speaks only for the other
        /// settings, which were saved (#486, repair one). Pure, so the
        /// windowless tests can hold it.
        /// </summary>
        internal static (string Key, bool Interrupt) CommitSummary(bool closing, bool pttDropped, bool holdRefused,
            bool anyFailed = false)
        {
            // A failure is not saved, so the summary speaks for the others,
            // as it does for a refusal (#1088). It does not wait its turn: the
            // failure's own sentence is in the same utterance. Push-to-talk
            // changes with nowhere to go are such a failure: their own
            // sentence is said by CommitAnnouncement, and the summary is the
            // ordinary one for the others (#1088, the words round).
            string key = pttDropped || holdRefused || anyFailed
                ? (closing ? "settings.commit.saved_others_spoken" : "settings.commit.applied_others_spoken")
                : closing ? "settings.commit.saved_spoken" : "settings.commit.applied_spoken";
            return (key, !holdRefused);
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            if (ApplyAllSettings(closing: true))
            {
                DialogResult = true;
                Close();
            }
        }

        private void ApplyButton_Click(object sender, RoutedEventArgs e)
        {
            ApplyAllSettings(closing: false);
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void TuneDebounceCheckbox_Changed(object sender, RoutedEventArgs e)
        {
            DebounceDelayPanel.IsEnabled = TuneDebounceCheckbox.IsChecked == true;
        }

        /// <summary>True while LoadSettings assigns the reflected-cut checkbox,
        /// so a saved OFF does not lecture the operator on every open.</summary>
        private bool _suppressReflectedCutWarning;

        /// <summary>
        /// Disarming the reflected-power cut is never a silent flip (#224).
        /// </summary>
        /// <remarks>
        /// The failure this guards: an operator unchecks it casually, forgets,
        /// and months later transmits into a genuinely failed antenna trusting
        /// a guard that is off — a defeatable safety that is off and still
        /// trusted is worse than no safety. So the uncheck itself says what is
        /// being given up, out loud, right now. Critical because it must
        /// outrank the verbosity filter the way the reflected warning itself
        /// does; no interrupt, so the screen reader's own "not checked" lands
        /// first and this follows. The flip still commits on OK like its
        /// neighbours — this is the receipt for the choice, not the apply.
        /// Re-checking is deliberately quiet: "checked" already says the
        /// protection is back, and speech that repeats the obvious trains the
        /// operator to stop listening (see the reflected warning's own
        /// once-per-transmission rule).
        /// </remarks>
        private void ReflectedCutCheckbox_Unchecked(object sender, RoutedEventArgs e)
        {
            if (_suppressReflectedCutWarning) return;
            ScreenReaderOutput.Speak(Lexicon.Get("settings.ptt.reflected_cut_off_spoken"),
                VerbosityLevel.Critical);
        }

        private void AudioWorkshopButton_Click(object sender, RoutedEventArgs e)
        {
            var workshop = new AudioWorkshopDialog();
            workshop.Owner = this;
            workshop.ShowDialog();
        }

        /// <summary>Optional reference to FreqOutHandlers for tuning step access.</summary>
        public FreqOutHandlers? FreqHandlers { get; set; }

        private void EditFilterPresetsButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(ConfigDirectory) || string.IsNullOrEmpty(OperatorName))
            {
                MessageBox.Show(Lexicon.Get("settings.filter_presets.needs_operator_profile"),
                    Lexicon.Get("settings.filter_presets.needs_operator_profile_title"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // #49 family: a corrupt preset file is sidelined and announced,
            // never silently replaced by defaults that then get edited and
            // saved over the operator's real tuning.
            var presets = Radios.FilterPresets.Load(ConfigDirectory, OperatorName,
                out string? corruptPath);
            if (corruptPath != null)
            {
                Radios.ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.filter_presets.unreadable",
                        ("fileName", System.IO.Path.GetFileName(corruptPath))),
                    Radios.VerbosityLevel.Critical);
            }
            var editor = new FilterPresetEditorDialog(presets);
            editor.Owner = this;
            if (editor.ShowDialog() == true && editor.Changed)
            {
                // Announce what actually happened — a failed write spoken as
                // "saved" is the lying receipt this arc keeps hunting down.
                if (presets.Save(ConfigDirectory, OperatorName))
                    Radios.ScreenReaderOutput.Speak(Lexicon.Get("settings.filter_presets.saved"), true);
                else
                    Radios.ScreenReaderOutput.Speak(
                        Lexicon.Get("settings.filter_presets.not_written"),
                        Radios.VerbosityLevel.Critical, true);
            }
        }

        #region #116 / #384 — the warning duck and per-sound loudness (Sprint 42 Track F)

        // Every sound the trim picker offers, in combo order: category groups
        // in catalog order, then anything uncategorised — the same walk of the
        // same registry the Earcon Explorer makes, so the two surfaces can
        // never disagree about what exists.
        private readonly List<EarconEntry> _trimEntries = new();

        // Populating the combo raises SelectionChanged, and a Settings dialog
        // that plays a sound on the way open would be a bug — the same
        // reasoning as _suppressSoundPreviews for the three sound pickers.
        private bool _suppressTrimPreview;

        /// <summary>
        /// Wire the duck (#116) and per-sound trim (#384) controls on the
        /// Notifications tab.
        /// </summary>
        /// <remarks>
        /// Both surfaces apply LIVE, which is the Audio tab's rule for values
        /// found by ear: a dip depth or a loudness trim that only lands after
        /// an OK-and-reopen round trip cannot be found by ear at all. They
        /// initialise from the live statics rather than from
        /// <see cref="_audioConfig"/> for the same reason — the statics ARE
        /// the audible truth — and <see cref="SaveSettings"/> captures them
        /// back into the config before Apply() so a commit persists exactly
        /// what the operator is hearing.
        /// </remarks>
        private void InitializeSoundAdjustments()
        {
            // #116 — the duck. The depth panel collapses rather than disables
            // when the duck is off (house rule: nothing that cannot act stays
            // in the tab order).
            RxDuckEnabledCheck.IsChecked = RxDuck.Enabled;
            RxDuckDepthPanel.Visibility =
                RxDuck.Enabled ? Visibility.Visible : Visibility.Collapsed;
            RxDuckDepthControl.Setup(Lexicon.Get("settings.sound.duck_depth_label"),
                0, (int)RxDuck.MaxDepthDb, 1, (int)Math.Round(RxDuck.DepthDb),
                unit: Lexicon.Get("settings.audio.decibel_unit"));
            RxDuckDepthControl.ValueChanged += RxDuckDepth_ValueChanged;

            // #535 — how the dip moves. Checking a radio here fires its Checked
            // handler, which writes the same preset straight back: idempotent,
            // so no suppression flag is needed.
            switch (RxDuck.Timing)
            {
                case RxDuckTimingPreset.Gentle: RxDuckTimingGentleRadio.IsChecked = true; break;
                case RxDuckTimingPreset.Lingering: RxDuckTimingLingeringRadio.IsChecked = true; break;
                default: RxDuckTimingQuickRadio.IsChecked = true; break;
            }

            // #384 — the trims. The value control is set up BEFORE the combo
            // is filled, because filling the combo selects an entry and the
            // selection handler writes this control — against the default
            // 0..100 range a -6 would clamp to zero.
            EarconTrimControl.Setup(Lexicon.Get("settings.sound.trim_label"),
                (int)EarconPlayer.MinLevelTrimDb, (int)EarconPlayer.MaxLevelTrimDb, 1,
                unit: Lexicon.Get("settings.audio.decibel_unit"));
            EarconTrimControl.ValueChanged += EarconTrim_ValueChanged;

            _suppressTrimPreview = true;
            try
            {
                foreach (var category in EarconCatalog.Categories)
                    foreach (var entry in EarconCatalog.InCategory(category))
                        AddTrimEntry(entry);
                foreach (var entry in EarconCatalog.Uncategorised)
                    AddTrimEntry(entry);
                if (EarconTrimSoundCombo.Items.Count > 0)
                    EarconTrimSoundCombo.SelectedIndex = 0;
            }
            finally
            {
                _suppressTrimPreview = false;
            }
        }

        private void AddTrimEntry(EarconEntry entry)
        {
            _trimEntries.Add(entry);
            EarconTrimSoundCombo.Items.Add(entry.Label + " — " + entry.CategoryLabel);
        }

        private EarconEntry? SelectedTrimEntry()
        {
            int idx = EarconTrimSoundCombo.SelectedIndex;
            return idx >= 0 && idx < _trimEntries.Count ? _trimEntries[idx] : null;
        }

        /// <summary>Whether this entry's family switch currently lets it play.</summary>
        private static bool TrimEntryCategoryLive(EarconEntry entry) =>
            entry.Category is not { } cat || EarconPlayer.GetCategoryEnabled(cat);

        private void EarconTrimSoundCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var entry = SelectedTrimEntry();
            if (entry == null) return;

            EarconTrimControl.SuppressEvents = true;
            EarconTrimControl.Value = (int)Math.Round(EarconPlayer.GetLevelTrimDb(entry.Id));
            EarconTrimControl.SuppressEvents = false;

            // The Stop button exists only while it could do something.
            EarconTrimStopButton.Visibility =
                entry.IsContinuous ? Visibility.Visible : Visibility.Collapsed;

            // Preview on selection, because finding a sound by ear beats
            // finding it by name — the same rule as the three sound pickers.
            // Continuous sounds are excluded (arrowing past one must not
            // start a loop), and a gated family previews as silence rather
            // than as a spoken refusal on every arrow press; the Play button
            // gives the refusal its words on demand.
            if (_suppressTrimPreview || entry.IsContinuous) return;
            // #810: the same master rule the sounds follow, so a warning
            // previews with alert sounds off.
            if (EarconPlayer.MasterHolds(entry.Category) || !TrimEntryCategoryLive(entry)) return;
            entry.Play();
        }

        private void EarconTrim_ValueChanged(object? sender, int value)
        {
            var entry = SelectedTrimEntry();
            if (entry == null) return;
            // Live, so the next preview or Play is already at the new trim.
            // The player clamps and treats zero as "no trim".
            EarconPlayer.SetLevelTrimDb(entry.Id, value);
        }

        private void EarconTrimPlayButton_Click(object sender, RoutedEventArgs e)
        {
            var entry = SelectedTrimEntry();
            if (entry == null) return;

            // Never a dead button: say why instead of playing silence. A
            // warning is not held by the master switch (#810), so it plays.
            if (EarconPlayer.MasterHolds(entry.Category))
            {
                ScreenReaderOutput.Speak(Lexicon.Get("settings.sound.trim_master_off"),
                    VerbosityLevel.Terse, true);
                return;
            }
            if (!TrimEntryCategoryLive(entry))
            {
                ScreenReaderOutput.Speak(Lexicon.Get("settings.sound.trim_family_off"),
                    VerbosityLevel.Terse, true);
                return;
            }

            entry.Play();
        }

        private void EarconTrimStopButton_Click(object sender, RoutedEventArgs e)
        {
            // Stopping an already-stopped sound is a harmless no-op, and the
            // silence that follows a real stop is its own confirmation.
            SelectedTrimEntry()?.Stop?.Invoke();
        }

        /// <summary>
        /// Checked AND Unchecked, not Click, so the handler hears every state
        /// change however it happens — a press, the Space bar, or code — and
        /// stays idempotent because of it (integration-pass rule).
        /// </summary>
        private void RxDuckEnabledCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (RxDuckDepthPanel == null) return; // fired mid-construction
            bool on = RxDuckEnabledCheck.IsChecked == true;
            // Live — the next warning obeys immediately, and unchecking
            // mid-audition is itself an audition ("play the alarm, now
            // without the dip").
            RxDuck.Enabled = on;
            RxDuckDepthPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RxDuckDepth_ValueChanged(object? sender, int value)
        {
            RxDuck.DepthDb = value; // live; the setter clamps 0..12
        }

        /// <summary>
        /// Checked only, not Unchecked: a radio group raises exactly one Checked
        /// per change, and the radio giving up the selection has nothing to say.
        /// Idempotent — it reads the group's state rather than trusting the
        /// sender — so firing it from InitializeSoundAdjustments is harmless.
        /// </summary>
        private void RxDuckTimingRadio_Checked(object sender, RoutedEventArgs e)
        {
            // Fired mid-construction, before the later radios exist.
            if (RxDuckTimingQuickRadio == null || RxDuckTimingGentleRadio == null
                || RxDuckTimingLingeringRadio == null) return;

            // Live, like the depth, and for the same reason: timing is found by
            // ear, and the audition path is the same one — pick a step, play
            // the alarm from Per-Sound Loudness, listen to how the band moves.
            // No speech of our own: the reader already announces which radio
            // is checked, and a second voice saying the same thing is noise.
            RxDuck.Timing = CheckedDuckTiming();
        }

        private RxDuckTimingPreset CheckedDuckTiming()
        {
            if (RxDuckTimingLingeringRadio.IsChecked == true) return RxDuckTimingPreset.Lingering;
            if (RxDuckTimingGentleRadio.IsChecked == true) return RxDuckTimingPreset.Gentle;
            return RxDuckTimingPreset.Quick;
        }

        #endregion
    }
}
