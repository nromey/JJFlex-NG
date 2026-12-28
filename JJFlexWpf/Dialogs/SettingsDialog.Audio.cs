using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using JJTrace;
using Radios;

namespace JJFlexWpf.Dialogs
{
    /// <summary>
    /// Settings → Audio: the radio's own outputs, whether radio audio comes
    /// through this computer, and which sound devices carry it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// QB Track B, 2026-08-07. The driver was a real evening: Noel plugged
    /// headphones into a FLEX-8600, heard nothing, and had no way from the app
    /// to see or set the radio's output levels. On a non-M radio there is no
    /// front panel, so software is not one volume knob among several — it is
    /// the only one there is. Before this, JJ Flex could nudge those levels
    /// from a menu but could never show you where they stood.
    /// </para>
    /// <para>
    /// Two things on this surface apply live rather than on OK: the output
    /// levels and the mutes. That is deliberate and it is not the same choice
    /// the rest of the dialog makes. Audio feedback is instantaneous — you turn
    /// the level up to find out whether it is now right, and a value that only
    /// takes effect after an OK-and-reopen round trip cannot be found by ear.
    /// The rest of the tab (volumes, devices, CW parameters) still commits on
    /// OK, because those are preferences rather than a knob you are turning.
    /// </para>
    /// <para>
    /// <b>Binaural receive is deliberately NOT here (#537), and the reasoning
    /// is the boundary this tab is built on.</b> It was restored to two visual
    /// surfaces in Sprint 45 — a checkbox in Home's audio expander and a row on
    /// the Audio menu — and the obvious third home was this tab, beside the
    /// output levels. It was declined. The live exception above is earned by a
    /// LEVEL you can only find by ear, on a radio whose only volume knob is
    /// software; binaural is a switch you flip, hear, and flip back, and a
    /// modal dialog is the one place you cannot do that without closing it
    /// first. Nothing about it is stored, so there is no preference to keep
    /// here either. A third door would buy an operator nothing and give the
    /// wording a third place to drift — which is the failure the restoration
    /// was written to avoid, not one to add. If this is ever revisited, speak
    /// <c>audio.binaural.on</c> / <c>audio.binaural.off</c> like the three
    /// surfaces that do have it, and add this file to the Surfaces list in
    /// <c>BinauralOneVocabularyTests</c>, which holds that line.
    /// </para>
    /// </remarks>
    public partial class SettingsDialog
    {
        // Matches the keyboard command step (KeyCommands HeadphonesUp/Down and
        // LineoutUp/Down move by 5). The Audio MENU moves by 10, which is a
        // pre-existing inconsistency; matching the keys is the better anchor
        // because that is the surface an operator uses while listening.
        private const int RadioOutputStep = 5;

        private bool _suppressRadioOutputEvents;

        // Per-radio config backing the "PC audio when this radio connects"
        // combo (Threads Track, 2026-08-12). Serial-keyed, loaded when the
        // tab refreshes with a connected rig.
        private RadioConfig? _pcAudioRadioCfg;
        private string _pcAudioRadioSerial = "";

        /// <summary>
        /// Path to audioDevices.xml, handed down from globals via MainWindow.
        /// Null when it could not be resolved — the Audio Devices button says so
        /// rather than opening a picker that cannot save.
        /// </summary>
        public string? AudioDevicesFile { get; set; }

        private void InitializeAudioTab()
        {
            HeadphoneLevelControl.Setup(Lexicon.Get("settings.audio.headphone_level_label"),
                0, 100, RadioOutputStep);
            LineOutLevelControl.Setup(Lexicon.Get("settings.audio.line_out_level_label"),
                0, 100, RadioOutputStep);

            HeadphoneLevelControl.ValueChanged += HeadphoneLevel_ValueChanged;
            LineOutLevelControl.ValueChanged += LineOutLevel_ValueChanged;

            // PC output volume (Audio Arc Track A) — app-level, works with or
            // without a radio, applies live; the commit captures the live value
            // back into the audio config before Apply() (#1369), and it is kept
            // by the connected save or, with no radio, PersistUserScope.
            PcOutputVolumeControl.Setup(Lexicon.Get("settings.audio.pc_output_volume_label"),
                FlexBase.PcOutputVolumeDbMin, FlexBase.PcOutputVolumeDbMax, 1,
                FlexBase.PcOutputVolumeDbSetting, unit: Lexicon.Get("settings.audio.decibel_unit"));
            PcOutputVolumeControl.ValueChanged += PcOutputVolume_ValueChanged;
        }

        private void PcOutputVolume_ValueChanged(object? sender, int value)
        {
            if (_suppressRadioOutputEvents) return;
            var rig = _rig;
            if (rig != null)
                rig.PcOutputVolumeDb = value; // applies live to the running stream
            else
                FlexBase.PcOutputVolumeDbSetting = value; // takes effect at next connect
            Tracing.TraceLine("Settings: PcOutputVolumeDb set to " + value, TraceLevel.Info);
        }

        /// <summary>
        /// Pull the radio's current output state into the tab. Called from the
        /// Rig setter and after anything on this surface changes it.
        /// </summary>
        private void RefreshAudioTabFromRig()
        {
            // The Rig setter can fire before InitializeComponent has built these.
            if (RadioOutputsPanel == null) return;

            var rig = _rig;
            bool connected = rig != null && rig.IsConnected;

            RadioOutputsPanel.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;

            var pcAudioRig = ConnectedPcAudioRig();
            _suppressRadioOutputEvents = true;
            try
            {
                if (connected)
                {
                    HeadphoneLevelControl.SuppressEvents = true;
                    LineOutLevelControl.SuppressEvents = true;
                    HeadphoneLevelControl.Value = rig!.HeadphoneGain;
                    LineOutLevelControl.Value = rig.LineoutGain;
                    HeadphoneLevelControl.SuppressEvents = false;
                    LineOutLevelControl.SuppressEvents = false;

                    HeadphoneMuteCheck.IsChecked = rig.HeadphoneMute;
                    LineOutMuteCheck.IsChecked = rig.LineoutMute;
                    FrontSpeakerMuteCheck.IsChecked = rig.FrontSpeakerMute;
                }

                ShowPcAudioCheckOrButton(pcAudioRig);
                RefreshPcAudioOnConnectCombo(pcAudioRig);

                // App-level, so refreshed regardless of connection — another
                // surface (menu, leader volume mode, Home expander) may have
                // moved it while this dialog was open.
                PcOutputVolumeControl.SuppressEvents = true;
                PcOutputVolumeControl.Value = FlexBase.PcOutputVolumeDbSetting;
                PcOutputVolumeControl.SuppressEvents = false;
            }
            finally
            {
                _suppressRadioOutputEvents = false;
            }

            RefreshRadioAudioAdvisory();
            RefreshPcAudioStatus(pcAudioRig);
            RefreshSliceOverwriteSetting();
        }

        /// <summary>
        /// State what the radio's own outputs are set to, right above the
        /// controls that set them.
        /// </summary>
        /// <remarks>
        /// This used to read out the silent-radio ladder. The ladder moved to
        /// the Audio Workshop's Diagnostics page in Sprint 32 Track C, beside
        /// the transmit chain check, so what is left here is what this line was
        /// always for: the current state of the four controls immediately below
        /// it. <see cref="FlexBase.SilentRadioAdvisory"/> is unchanged — the
        /// call site moved, the method did not.
        ///
        /// <para>The mutes are still named, because a muted output IS the state
        /// of a control on this panel and reading it back is not diagnosis. The
        /// ORDERED ladder — what to suspect first, and why a Flex is silent by
        /// design until a client connects — is the part that belongs in one
        /// place, and that place is now the Workshop.</para>
        /// </remarks>
        private void RefreshRadioAudioAdvisory()
        {
            if (RadioOutputsAdvisory == null) return;

            var rig = _rig;
            if (rig == null || !rig.IsConnected)
            {
                AudioDevicesDialog.SetStatusLine(RadioOutputsAdvisory,
                    Lexicon.Get("settings.audio.outputs_no_radio"));
                return;
            }

            var muted = new List<string>();
            if (rig.HeadphoneMute) muted.Add(Lexicon.Get("settings.audio.mute_headphones"));
            if (rig.LineoutMute) muted.Add(Lexicon.Get("settings.audio.mute_line_out"));
            if (rig.FrontSpeakerMute) muted.Add(Lexicon.Get("settings.audio.mute_front_speaker"));

            string mutes = muted.Count switch
            {
                0 => Lexicon.Get("settings.audio.mutes_none"),
                1 => Lexicon.Get("settings.audio.mutes_one", ("first", muted[0])),
                2 => Lexicon.Get("settings.audio.mutes_two",
                        ("first", muted[0]), ("second", muted[1])),
                _ => Lexicon.Get("settings.audio.mutes_many",
                        ("list", string.Join(", ", muted.GetRange(0, muted.Count - 1))),
                        ("last", muted[muted.Count - 1])),
            };

            AudioDevicesDialog.SetStatusLine(RadioOutputsAdvisory,
                Lexicon.Get("settings.audio.outputs_state",
                    ("headphone", rig.HeadphoneGain), ("lineout", rig.LineoutGain), ("mutes", mutes)));
        }

        /// <summary>
        /// The live checkbox while a radio is connected; with none there is no "this
        /// radio" (#694), so it collapses (out of the tab order, house rule) and the
        /// button to Per-radio settings stands in its place.
        /// </summary>
        /// <param name="rig">The connected radio, or null: one answer of
        /// <see cref="ConnectedPcAudioRig"/> for the whole repaint, here and in the two below.</param>
        private void ShowPcAudioCheckOrButton(FlexBase? rig)
        {
            bool connected = rig != null;
            _pcAudioShownSerial = connected ? rig!.SelectedRadioSerial ?? "" : null;
            bool leavesTheFocus = connected
                ? PcAudioForARadioButton.IsFocused
                : PcAudioCheck.IsFocused || PcAudioOnConnectCombo.IsFocused || PcAudioOnConnectCombo.IsKeyboardFocusWithin;
            PcAudioCheck.IsEnabled = connected;
            PcAudioCheck.IsChecked = connected && rig!.PCAudio;
            PcAudioCheck.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
            PcAudioForARadioButton.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
            // The control with the focus is going away: the one that stands in its
            // place takes it. Nothing else moves the focus.
            if (leavesTheFocus)
                (connected ? PcAudioCheck : (UIElement)PcAudioForARadioButton).Focus();
        }

        /// <summary>The radio this section was last shown for: its serial, or null for
        /// none connected. What its controls save to, checked before each save.</summary>
        private string? _pcAudioShownSerial;

        /// <summary>
        /// The radio connected now, as the program holds it. A reconnect builds a new
        /// one, and until this window's next look (a second at most, longer while a
        /// window it owns is open) <see cref="_rig"/> is still the last one.
        /// </summary>
        private FlexBase? PcAudioRig()
        {
            var source = CheckYourAudioDialog.RigSource;
            return source != null ? source() : _rig;
        }

        /// <summary><see cref="PcAudioRig"/> while it is connected, else null. Taken once
        /// for a repaint: asked for by each part of it, a radio that changed in between
        /// left the checkbox showing one radio beside another's choice.</summary>
        private FlexBase? ConnectedPcAudioRig() => PcAudioRig() is { IsConnected: true } rig ? rig : null;

        /// <summary>True while the radio this section shows is the one connected.</summary>
        private bool PcAudioShownIsConnected(FlexBase? rig) =>
            rig != null && rig.IsConnected && _pcAudioShownSerial != null
            && string.Equals(_pcAudioShownSerial, rig.SelectedRadioSerial ?? "", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The per-radio on-connect mode, for the connected radio only: keyed by
        /// serial, so shown only when a radio is connected. A Per-radio settings
        /// change pending for that radio is shown as its mode, and the status line
        /// says it is not saved yet (#694); changing this combo after that is the
        /// later deliberate edit, and wins.
        /// </summary>
        private void RefreshPcAudioOnConnectCombo(FlexBase? rig)
        {
            string serial = rig?.SelectedRadioSerial ?? "";
            bool was = _suppressRadioOutputEvents;
            _suppressRadioOutputEvents = true;
            try
            {
                if (string.IsNullOrEmpty(serial))
                {
                    _pcAudioRadioCfg = null;
                    _pcAudioRadioSerial = "";
                    PcAudioOnConnectPanel.Visibility = Visibility.Collapsed;
                    return;
                }
                if (_pcAudioRadioCfg == null || _pcAudioRadioSerial != serial)
                {
                    _pcAudioRadioCfg = RadioConfig.LoadForRadio(serial);
                    _pcAudioRadioSerial = serial;
                }
                var mode = PendingPcAudioFor(serial) is PcAudioConnectOutcome pending
                    ? PcAudioConnectChoice.ModeOf(pending)
                    : _pcAudioRadioCfg.PcAudioOnConnect;
                PcAudioOnConnectCombo.SelectedIndex = (int)mode;
                PcAudioOnConnectPanel.Visibility = Visibility.Visible;
            }
            finally { _suppressRadioOutputEvents = was; }
        }

        /// <summary>The Audio tab is shown again: a Per-radio settings change made
        /// since is shown here (#694), and so is a radio that connected or dropped
        /// since, checkbox and button included, so the status line never describes a
        /// connection the controls beside it do not. A change of connection while the
        /// tab is showing does the same (<see cref="RefreshForConnectionChange"/>).</summary>
        private void PcAudioGroup_Loaded(object sender, RoutedEventArgs e) =>
            RefreshPcAudioOnAudioTab(reload: false);

        /// <summary>
        /// Repaint the Audio tab's PC audio section for the radio connected now:
        /// checkbox or button, combo and status line together, with the selection
        /// events held (#694 repair round 1). With <paramref name="reload"/>
        /// the connected radio's settings are read from its file again first: the
        /// cached copy is what the combo's handler saves through, so it is replaced,
        /// never only dropped, or the next choice on this tab would return unsaved
        /// while the combo showed it chosen.
        /// </summary>
        private void RefreshPcAudioOnAudioTab(bool reload)
        {
            if (PcAudioOnConnectPanel == null) return;
            if (reload) _pcAudioRadioCfg = null;
            var rig = ConnectedPcAudioRig();
            bool was = _suppressRadioOutputEvents;
            _suppressRadioOutputEvents = true;
            try
            {
                ShowPcAudioCheckOrButton(rig);
                RefreshPcAudioOnConnectCombo(rig);
            }
            finally { _suppressRadioOutputEvents = was; }
            RefreshPcAudioStatus(rig);
        }

        private void RefreshPcAudioStatus(FlexBase? rig)
        {
            if (PcAudioStatusText == null) return;

            if (rig == null)
            {
                // #694: no longer "available once a radio is connected"; it is set
                // for each radio on Per-radio settings. (The frozen key
                // pc_audio_needs_radio is no longer read.)
                AudioDevicesDialog.SetStatusLine(PcAudioStatusText,
                    Lexicon.Get("settings.audio.pc_audio_no_radio"));
                return;
            }

            string now;
            if (rig.PCAudio)
            {
                now = rig.RemoteRig
                    ? Lexicon.Get("settings.audio.pc_audio_on_remote")
                    : Lexicon.Get("settings.audio.pc_audio_on");
            }
            else
            {
                now = rig.RemoteRig
                    ? Lexicon.Get("settings.audio.pc_audio_off_remote")
                    : Lexicon.Get("settings.audio.pc_audio_off");
            }

            // Say what the next connect will do — the combo below holds the
            // choice, this line holds the consequence. The choice is the one the
            // combo shows (#694 repair round 1, repair 3): a Per-radio settings
            // change pending for this radio, said with the note that it is not saved
            // yet, else the saved one. Until then this read the saved mode while the
            // combo showed the pending one, so the two contradicted each other.
            // The whole outcome, not only the combo's mode: "as I left it" is a
            // remembered on, a remembered off or nothing remembered, and the checkbox
            // above shows none of the three. A file that could not be read says
            // nothing about the next connection; the defaults it left are not a choice.
            var pending = PendingPcAudioFor(_pcAudioRadioSerial);
            PcAudioConnectOutcome? shown = pending
                ?? (_pcAudioRadioCfg is { ReadFailure: null } saved ? PcAudioConnectChoice.From(saved) : null);
            string next = Lexicon.Get(shown switch
            {
                PcAudioConnectOutcome.OnThenAsLeft => "settings.audio.pc_audio_next_remember_on",
                PcAudioConnectOutcome.OffThenAsLeft => "settings.audio.pc_audio_next_remember_off",
                PcAudioConnectOutcome.NotChosenYet => "settings.audio.pc_audio_next_automatic",
                PcAudioConnectOutcome.AlwaysOn => "settings.audio.pc_audio_next_every_connect_on",
                PcAudioConnectOutcome.AlwaysOff => "settings.audio.pc_audio_next_every_connect_off",
                _ => "settings.audio.pc_audio_next_unavailable",
            });
            if (pending != null)
                next += Lexicon.Get("settings.audio.pc_audio_next_pending");
            AudioDevicesDialog.SetStatusLine(PcAudioStatusText, now + next);
        }

        /// <summary>
        /// The per-radio on-connect mode changed. Saves immediately, like the
        /// live controls around it — this is a per-radio file, not part of the
        /// dialog's OK pipeline — and speaks the consequence in plain words.
        /// </summary>
        private void PcAudioOnConnectCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressRadioOutputEvents) return;
            // The choice was made for the radio shown, and is saved by the serial of the
            // settings held for this box. If either is no longer the one connected, it
            // belongs to neither: nothing is saved, the section shows the radio connected
            // now, and the refusal is said.
            var rig = ConnectedPcAudioRig();
            if (!PcAudioShownIsConnected(rig)
                || !string.Equals(_pcAudioRadioSerial, rig!.SelectedRadioSerial ?? "", StringComparison.OrdinalIgnoreCase))
            {
                Tracing.TraceLine(
                    $"Settings: PcAudioOnConnect was not saved; the radio shown ({_pcAudioShownSerial ?? "none"}) is no longer the one connected",
                    TraceLevel.Info);
                RefreshPcAudioOnAudioTab(reload: true);
                ScreenReaderOutput.Speak(Lexicon.Get("settings.audio.pc_audio_mode_not_saved"),
                    VerbosityLevel.Critical, interrupt: false,
                    subject: Radios.Speech.SpeechSubject.PcAudioChoiceNotSaved);
                return;
            }
            var cfg = _pcAudioRadioCfg;
            if (cfg == null || string.IsNullOrEmpty(_pcAudioRadioSerial)) return;
            int idx = PcAudioOnConnectCombo.SelectedIndex;
            if (idx < 0) return;

            var mode = (PcAudioOnConnectModes)idx;
            // A Per-radio settings change pending for this radio is shown here as
            // its mode, so choosing the saved mode again is still a deliberate
            // later edit, and it wins (#694).
            var pending = PendingPcAudioFor(_pcAudioRadioSerial);
            if (cfg.PcAudioOnConnect == mode && pending == null) return;
            // Only a save that landed spends anything (#694 repair round 1, repair
            // 4). Refused (the file held by another writer, or unreadable, which is
            // never overwritten), the pending Per-radio choice and what the radio was
            // loaded as stay as they were, the combo goes back to what it showed, and
            // the refusal is said. The cached copy is replaced from the file only
            // after a save, in PcAudioSavedOnAudioTab, never changed ahead of it.
            if (!RadioConfig.RecordPcAudioOnConnect(_pcAudioRadioSerial, mode))
            {
                Tracing.TraceLine(
                    $"Settings: PcAudioOnConnect for {_pcAudioRadioSerial} was not saved ({mode} refused)",
                    TraceLevel.Warning);
                RefreshPcAudioOnAudioTab(reload: false);
                ScreenReaderOutput.Speak(Lexicon.Get("settings.audio.pc_audio_mode_not_saved"),
                    VerbosityLevel.Critical, interrupt: false,
                    subject: Radios.Speech.SpeechSubject.PcAudioChoiceNotSaved);
                return;
            }
            PcAudioSavedOnAudioTab(_pcAudioRadioSerial, PcAudioAudioTabSave.Mode, pending);
            Tracing.TraceLine(
                $"Settings: PcAudioOnConnect for {_pcAudioRadioSerial} set to {mode}",
                TraceLevel.Info);

            // DELETED 2026-08-18: the ComboBox items already say this -
            // "Always on for this radio" / "Always off for this radio" / "As I
            // left it" - and the screen reader announces the newly selected
            // item on change. This restated the same meaning in longer words
            // and cut that announcement to do it. Exactly the pattern removed
            // from the radio-selection dialog on 2026-08-17.
            //
            // If a save RECEIPT is ever wanted here, that would be new text
            // ("saved for this radio"), not a restatement of the choice.

            RefreshPcAudioStatus(rig);
        }

        // -------------------------------------------------------- live handlers

        private void HeadphoneLevel_ValueChanged(object? sender, int value)
        {
            if (_suppressRadioOutputEvents) return;
            var rig = _rig;
            if (rig == null || !rig.IsConnected)
            {
                ScreenReaderOutput.SpeakNoRadioConnected(
                    Lexicon.Get("settings.audio.action_set_headphone_level"));
                return;
            }
            rig.HeadphoneGain = value;
            Tracing.TraceLine("Settings: HeadphoneGain set to " + value, TraceLevel.Info);
            RefreshRadioAudioAdvisory();
        }

        private void LineOutLevel_ValueChanged(object? sender, int value)
        {
            if (_suppressRadioOutputEvents) return;
            var rig = _rig;
            if (rig == null || !rig.IsConnected)
            {
                ScreenReaderOutput.SpeakNoRadioConnected(
                    Lexicon.Get("settings.audio.action_set_line_out_level"));
                return;
            }
            rig.LineoutGain = value;
            Tracing.TraceLine("Settings: LineoutGain set to " + value, TraceLevel.Info);
            RefreshRadioAudioAdvisory();
        }

        /// <summary>
        /// One handler for all three mute boxes. Each speaks its own new state —
        /// a checkbox that toggles without saying which output it just silenced
        /// is exactly the kind of change you cannot verify by ear, because the
        /// evidence is the absence of a sound.
        /// </summary>
        private void RadioOutputMute_Click(object sender, RoutedEventArgs e)
        {
            if (_suppressRadioOutputEvents) return;
            if (sender is not CheckBox box) return;

            bool wanted = box.IsChecked == true;
            var rig = _rig;

            if (rig == null || !rig.IsConnected)
            {
                // Put the box back where it was — the radio did not change, so
                // the control must not claim otherwise.
                _suppressRadioOutputEvents = true;
                box.IsChecked = !wanted;
                _suppressRadioOutputEvents = false;
                ScreenReaderOutput.SpeakNoRadioConnected(
                    Lexicon.Get("settings.audio.action_change_radio_outputs"));
                return;
            }

            string label;
            if (ReferenceEquals(box, HeadphoneMuteCheck))
            {
                rig.HeadphoneMute = wanted;
                label = "Headphones";
            }
            else if (ReferenceEquals(box, LineOutMuteCheck))
            {
                rig.LineoutMute = wanted;
                label = "Line out";
            }
            else
            {
                rig.FrontSpeakerMute = wanted;
                label = "Front speaker";
            }

            // Sprint 32 Track E, #128. The same three mutes tone from the Home
            // panel and from the On-Radio Levels dialog. A tone is not the
            // speech deleted below coming back: that was removed because it
            // repeated what the checkbox already announces, and a tone repeats
            // nothing — it is the confirmation that the RADIO moved, not that
            // the box did.
            EarconPlayer.ToggleTone(wanted);

            Tracing.TraceLine($"Settings: {label} mute set to {wanted}", TraceLevel.Info);
            // DELETED: "Mute the radio's headphone output, checked" and
            // "Headphones muted" are the same sentence twice. The handler
            // writes `wanted` with no read-back, so the speech confirmed
            // nothing the checkbox did not already show. The disconnected path
            // still speaks, through SpeakNoRadioConnected.
            RefreshRadioAudioAdvisory();
        }

        private void PcAudioCheck_Click(object sender, RoutedEventArgs e)
        {
            if (_suppressRadioOutputEvents) return;

            bool wanted = PcAudioCheck.IsChecked == true;
            var rig = PcAudioRig();

            if (rig == null || !rig.IsConnected)
            {
                RefreshPcAudioOnAudioTab(reload: false);
                ScreenReaderOutput.SpeakNoRadioConnected(
                    Lexicon.Get("settings.audio.action_toggle_pc_audio"));
                return;
            }
            if (PcAudioCheckWasForAnotherRadio(rig)) return;

            // Turning it on with nothing to play through is the fresh-install
            // failure this whole track exists to kill. Check before starting,
            // say what is wrong in words, and put the picker one keystroke away
            // instead of describing where to find it.
            if (wanted && !ConfirmDevicesBeforeStartingPcAudio())
            {
                RefreshPcAudioOnAudioTab(reload: false);
                return;
            }
            if (wanted)
            {
                // The device picker ran the message loop: the radio can have gone, or
                // been replaced, or come back as a new object, while it was open.
                rig = PcAudioRig()!;
                if (PcAudioCheckWasForAnotherRadio(rig)) return;
            }

            // What Per-radio settings has pending for this radio, before the save (#694).
            var pendingOnPerRadio = PendingPcAudioFor(rig.SelectedRadioSerial);

            rig.PCAudio = wanted;

            // Threads Track (2026-08-12): remember the operator's choice per
            // radio for the remember-last on-connect mode. Intent, not
            // outcome — a toggle that failed tonight is still the wish worth
            // carrying forward. (The declined-picker path above returns
            // before this, so an abandoned attempt records nothing.)
            //
            // Only a remembered choice that was saved replaces a Per-radio choice
            // pending for this radio (#694 repair round 1, repair 4); a refused save
            // leaves that choice and what the radio was loaded as alone, and is said
            // below, after the new state it qualifies.
            bool remembered = RadioConfig.TryRecordPcAudioUserChoice(rig.SelectedRadioSerial, wanted);
            if (remembered)
                PcAudioSavedOnAudioTab(rig.SelectedRadioSerial, PcAudioAudioTabSave.RememberedChoice, pendingOnPerRadio);
            else
                Tracing.TraceLine(
                    $"Settings: the remembered PC audio choice for {rig.SelectedRadioSerial} was not saved",
                    TraceLevel.Warning);

            // Read the radio back rather than trusting the request: turning PC
            // audio on can fail on a machine with no usable sound device, and
            // the box must not sit there checked while nothing is playing.
            bool actual = rig.PCAudio;
            // Sound the outcome, not the wish — same rule the read-back above
            // exists for. This was the third of PC audio's three operator
            // roads, and until Sprint 32 Track E every one of them was silent.
            EarconPlayer.ToggleTone(actual);
            _suppressRadioOutputEvents = true;
            PcAudioCheck.IsChecked = actual;
            _suppressRadioOutputEvents = false;

            if (actual != wanted)
            {
                // The failure itself was already announced by the audio path.
                ScreenReaderOutput.Speak(Lexicon.Get("settings.audio.pc_audio_still_off"),
                    VerbosityLevel.Critical, true);
            }
            else if (actual)
            {
                ScreenReaderOutput.Speak(Lexicon.Get("settings.audio.pc_audio_now_on"),
                    VerbosityLevel.Terse, true);
            }
            else
            {
                // Say what turning it off actually costs. On a remote connection
                // it costs everything, and that is not obvious from the words
                // "PC audio off".
                ScreenReaderOutput.Speak(
                    rig.RemoteRig
                        ? Lexicon.Get("settings.audio.pc_audio_now_off_remote")
                        : Lexicon.Get("settings.audio.pc_audio_now_off"),
                    VerbosityLevel.Critical, true);
            }

            if (!remembered)
                ScreenReaderOutput.Speak(Lexicon.Get("settings.audio.pc_audio_remembered_not_saved"),
                    VerbosityLevel.Critical, interrupt: false,
                    subject: Radios.Speech.SpeechSubject.PcAudioChoiceNotSaved);

            RefreshPcAudioStatus(rig.IsConnected ? rig : null);
            RefreshRadioAudioAdvisory();
        }

        /// <summary>
        /// The checkbox was pressed for a radio that is no longer the one connected:
        /// nothing is turned on, off or saved, the section shows the radio connected
        /// now, and its status line is said, since the press changed nothing.
        /// </summary>
        private bool PcAudioCheckWasForAnotherRadio(FlexBase? rig)
        {
            if (PcAudioShownIsConnected(rig)) return false;
            Tracing.TraceLine(
                $"Settings: the PC audio checkbox did nothing; the radio shown ({_pcAudioShownSerial ?? "none"}) is no longer the one connected",
                TraceLevel.Info);
            RefreshPcAudioOnAudioTab(reload: true);
            ScreenReaderOutput.Speak(PcAudioStatusText.Text, VerbosityLevel.Critical, true,
                subject: Radios.Speech.SpeechSubject.PcAudio);
            return true;
        }

        /// <summary>
        /// Make sure PC audio has devices to use before it starts, offering the
        /// picker in words when it does not.
        /// </summary>
        /// <returns>true when PC audio should go ahead.</returns>
        /// <remarks>
        /// Distinguishes three situations that need different words: no sound
        /// hardware at all (nothing to offer, say so and stop), a saved device
        /// that is no longer connected (name it — "your headset is unplugged" is
        /// a different problem from "you never chose one"), and never
        /// configured. Declining the picker leaves PC audio off and says so;
        /// silently proceeding into an audio path that cannot run is the
        /// behaviour being replaced.
        /// </remarks>
        private bool ConfirmDevicesBeforeStartingPcAudio()
        {
            if (string.IsNullOrEmpty(AudioDevicesFile)) return true;

            try
            {
                var devices = new JJPortaudio.Devices(AudioDevicesFile);
                if (!devices.Setup(out _, out string enumMessage))
                {
                    ScreenReaderOutput.Speak(
                        string.IsNullOrEmpty(enumMessage)
                            ? Lexicon.Get("settings.audio.devices_unreadable")
                            : Lexicon.Get("settings.audio.devices_unreadable_detail",
                                ("enumMessage", enumMessage)),
                        VerbosityLevel.Critical, true);
                    return false;
                }

                bool haveIn = devices.GetConfiguredDevice(JJPortaudio.Devices.DeviceTypes.input) != null;
                bool haveOut = devices.GetConfiguredDevice(JJPortaudio.Devices.DeviceTypes.output) != null;
                if (haveIn && haveOut) return true;

                devices.IsSavedDeviceMissing(JJPortaudio.Devices.DeviceTypes.input, out string? savedIn);
                devices.IsSavedDeviceMissing(JJPortaudio.Devices.DeviceTypes.output, out string? savedOut);
                string gone = savedOut ?? savedIn ?? "";

                ScreenReaderOutput.Speak(
                    gone.Length > 0
                        ? Lexicon.Get("settings.audio.device_missing", ("gone", gone))
                        : Lexicon.Get("settings.audio.device_none_chosen"),
                    VerbosityLevel.Critical, true);

                var picker = PickerFollowingSettings();
                bool ok = picker.ShowDialog() == true;
                // Keep the tab's own alert/meter combos honest whenever the
                // picker's OK ran, configured or not.
                if (ok) ShowPickerDeviceChoices(picker);
                if (ok && picker.RadioAudioConfigured) return true;

                ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.audio.pc_audio_still_off_choose_devices"),
                    VerbosityLevel.Critical, true);
                return false;
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("ConfirmDevicesBeforeStartingPcAudio failed: " + ex.Message, TraceLevel.Error);
                // Errors are never suppressed, but they are also not a reason to
                // refuse: the audio path has its own spoken fallback, so let it
                // try rather than blocking on a check that itself broke.
                ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.audio.devices_check_failed", ("message", ex.Message)),
                    VerbosityLevel.Critical, true);
                return true;
            }
        }

        // MOVED, Sprint 32 Track C: WhySilentButton_Click and its "Why is my
        // radio silent?" button now live on the Audio Workshop's Diagnostics
        // page as RunReceiveCheck, beside the transmit chain check — Noel's
        // ruling that the two are one tool pointed in opposite directions.
        //
        // The ladder itself, FlexBase.SilentRadioAdvisory, was NOT touched: same
        // method, same signature, same order of rungs. Only the call site moved.
        // A pointer stays in the XAML where the button was.

        private void AudioDevicesButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(AudioDevicesFile))
            {
                // Never a dead button: say why instead of doing nothing.
                ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.audio.devices_file_missing"),
                    VerbosityLevel.Critical, true);
                return;
            }

            // The picker's alert/meter selections write into the same config
            // this dialog is editing, so a change made in there is still live
            // when Settings' own OK runs. Persisting is Settings' job, so no
            // persist callback is passed.
            var dlg = PickerFollowingSettings();
            if (dlg.ShowDialog() == true)
            {
                // Keep the tab's own alert/meter combos honest: the picker may
                // have moved them out from under this dialog.
                ShowPickerDeviceChoices(dlg);
            }
        }

        /// <summary>
        /// Audio Devices for either of Settings' doors, started on the alert
        /// and meter devices this tab shows now (a choice made here and not
        /// yet saved included, #1487) and told what Settings last saved, so
        /// its receipt can say what still waits for Settings (#1382) and its
        /// missing-device row stands for the device Settings has saved (#1384).
        /// </summary>
        private AudioDevicesDialog PickerFollowingSettings()
        {
            var picker = new AudioDevicesDialog(AudioDevicesFile, _audioConfig);
            picker.Owner = this;
            var (alert, meter) = ShownDeviceChoices();
            picker.FollowSettings(alert, meter, _devicesSaved);
            return picker;
        }

        /// <summary>
        /// After the picker's OK: the combos show what the picker ended on,
        /// which is this tab's own choice when the operator left the picker's
        /// combos alone, and what was chosen there when not.
        /// </summary>
        private void ShowPickerDeviceChoices(AudioDevicesDialog picker)
        {
            var (alert, meter) = ShownDeviceChoices();
            FillDeviceCombos(picker.AlertChosen ?? alert, picker.MeterChosen ?? meter);
        }

        /// <summary>
        /// The alert and meter device numbers the combos hold now: the
        /// operator's choice, saved or not, or the config's when a combo has
        /// no selection.
        /// </summary>
        private (int alert, int meter) ShownDeviceChoices() => (
            DeviceNumberToCommit(_shownOutputDevices, EarconDeviceCombo.SelectedIndex,
                firstIsSameAsAlerts: false, _alertMissingStandsFor, _alertPendingStandsFor) ?? _audioConfig.EarconDeviceNumber,
            DeviceNumberToCommit(_shownOutputDevices, MeterDeviceCombo.SelectedIndex,
                firstIsSameAsAlerts: true, _meterMissingStandsFor, _meterPendingStandsFor) ?? _audioConfig.MeterDeviceNumber);

        /// <summary>
        /// The alert device, the meter device and the transmit rate as
        /// Settings last saved them: at opening, then at each successful
        /// OK or Apply. The missing-device row stands for these, and the
        /// picker's receipt compares with them.
        /// </summary>
        private (int alert, int meter, int rate) _devicesSaved;

        /// <summary>The output devices the alert and meter combos were last filled from.</summary>
        private List<(int deviceNumber, string name)> _shownOutputDevices = new();

        /// <summary>
        /// The device number each combo's missing-device row stands for (the
        /// saved device that is not connected), or null when the combo has no
        /// such row.
        /// </summary>
        private int? _alertMissingStandsFor;
        private int? _meterMissingStandsFor;

        /// <summary>
        /// The device number each combo's chosen-device row stands for (a
        /// choice made and not yet saved, whose device is not in the list it
        /// was filled from: chosen, then unplugged before Audio Devices
        /// opened), or null when the combo has no such row.
        /// </summary>
        private int? _alertPendingStandsFor;
        private int? _meterPendingStandsFor;

        /// <summary>Where the device list comes from; a test puts a fixed list here.</summary>
        private Func<List<(int deviceNumber, string name)>>? _outputDevicesSource;

        /// <summary>The first fill, at opening: what the config holds is what Settings has saved.</summary>
        private void FillDeviceCombosAtOpen()
        {
            _devicesSaved = (_audioConfig.EarconDeviceNumber, _audioConfig.MeterDeviceNumber, _audioConfig.OpusTxSampleRate);
            FillDeviceCombos(_audioConfig.EarconDeviceNumber, _audioConfig.MeterDeviceNumber);
        }

        /// <summary>
        /// Fill the alert and meter combos from a fresh device list, selecting
        /// the numbers given. A saved device that is not connected (a USB
        /// headset unplugged) is its own last item instead of the first
        /// device, and that item commits the saved number
        /// (<see cref="DeviceNumberToCommit"/>), so OK keeps the saved choice
        /// for when the device comes back.
        /// </summary>
        private void FillDeviceCombos(int selectAlert, int selectMeter)
        {
            _shownOutputDevices = (_outputDevicesSource ?? EarconPlayer.GetOutputDevices)();
            string savedMissing = Lexicon.Get("settings.audio.saved_device_missing");
            string chosenMissing = Lexicon.Get("settings.audio.chosen_device_missing");
            FillDeviceCombo(EarconDeviceCombo,
                AlertDeviceItems(_shownOutputDevices, _devicesSaved.alert, savedMissing, selectAlert, chosenMissing));
            FillDeviceCombo(MeterDeviceCombo,
                MeterDeviceItems(_shownOutputDevices, _devicesSaved.meter,
                    Lexicon.Get("settings.audio.meter_device_same_as_alerts"), savedMissing, selectMeter, chosenMissing));
            _alertMissingStandsFor = MissingRowFor(_shownOutputDevices, _devicesSaved.alert, meter: false);
            _meterMissingStandsFor = MissingRowFor(_shownOutputDevices, _devicesSaved.meter, meter: true);
            _alertPendingStandsFor = PendingRowFor(_shownOutputDevices, _devicesSaved.alert, selectAlert, meter: false);
            _meterPendingStandsFor = PendingRowFor(_shownOutputDevices, _devicesSaved.meter, selectMeter, meter: true);
        }

        /// <summary>
        /// SaveSettings' part for the two devices: each combo's number into
        /// the config, against the list the combos were filled from, not a
        /// fresh one (a device plugged in while Settings was open would shift
        /// a fresh list's positions under the operator's selection).
        /// </summary>
        private void CommitDeviceChoices()
        {
            if (DeviceNumberToCommit(_shownOutputDevices, EarconDeviceCombo.SelectedIndex,
                    firstIsSameAsAlerts: false, _alertMissingStandsFor, _alertPendingStandsFor) is int alertDev)
                _audioConfig.EarconDeviceNumber = alertDev;
            if (DeviceNumberToCommit(_shownOutputDevices, MeterDeviceCombo.SelectedIndex,
                    firstIsSameAsAlerts: true, _meterMissingStandsFor, _meterPendingStandsFor) is int meterDev)
                _audioConfig.MeterDeviceNumber = meterDev;
        }

        /// <summary>
        /// After a successful OK or Apply (never a refused one): what was
        /// committed is now what Settings has saved. On Apply, a combo that
        /// showed the missing-device row is rebuilt, so the row is gone when
        /// the saved choice is now a connected device and stays when the
        /// missing device is still the saved one. Left alone it would go on
        /// saying "saved" about a device that no longer is (Codex's check B1).
        /// </summary>
        private void DeviceChoicesCommitted(bool closing)
        {
            _devicesSaved = (_audioConfig.EarconDeviceNumber, _audioConfig.MeterDeviceNumber, _audioConfig.OpusTxSampleRate);
            if (closing) return;
            if (_alertMissingStandsFor == null && _meterMissingStandsFor == null
                && _alertPendingStandsFor == null && _meterPendingStandsFor == null) return;
            FillDeviceCombos(_audioConfig.EarconDeviceNumber, _audioConfig.MeterDeviceNumber);
        }

        private static void FillDeviceCombo(ComboBox combo, (List<string> items, int selected) fill)
        {
            combo.Items.Clear();
            foreach (string item in fill.items) combo.Items.Add(item);
            combo.SelectedIndex = fill.selected;
        }

        /// <summary>
        /// The number a combo's missing-device row stands for: the saved
        /// device when no listed device has its number, else null. For the
        /// meter combo -1 is "Same as Alerts", never missing.
        /// </summary>
        internal static int? MissingRowFor(
            IReadOnlyList<(int deviceNumber, string name)> devices, int saved, bool meter)
        {
            if (meter && saved == -1) return null;
            foreach (var (number, _) in devices)
                if (number == saved) return null;
            return saved;
        }

        /// <summary>
        /// The number a combo's chosen-device row stands for: a choice that
        /// is not the saved device (made in Settings or in Audio Devices and
        /// not yet saved) and that no listed device has, because the device
        /// was unplugged after it was chosen. Else null. Without this row the
        /// choice was listed nowhere, the combo selected nothing, and OK
        /// quietly kept the old saved device (Codex's recheck of repair 2).
        /// For the meter combo -1 is "Same as Alerts", never missing.
        /// </summary>
        internal static int? PendingRowFor(
            IReadOnlyList<(int deviceNumber, string name)> devices, int saved, int? chosen, bool meter)
        {
            if (chosen is not int want || want == saved) return null;
            return MissingRowFor(devices, want, meter);
        }

        /// <summary>
        /// The alert combo's items and selection: every output device, then,
        /// when the saved device is not among them, the missing-device item.
        /// Selected: <paramref name="select"/> (the saved device when not
        /// given); the missing item when that is the saved, missing device;
        /// nothing when the number is neither listed nor saved.
        /// </summary>
        internal static (List<string> items, int selected) AlertDeviceItems(
            IReadOnlyList<(int deviceNumber, string name)> devices, int saved, string savedMissing, int? select = null,
            string? chosenMissing = null)
        {
            int want = select ?? saved;
            var items = new List<string>();
            int selected = -1;
            foreach (var (number, name) in devices)
            {
                if (number == want && selected < 0) selected = items.Count;
                items.Add(name);
            }
            AddMissingRows(items, ref selected, devices, saved, want, savedMissing, chosenMissing, meter: false);
            return (items, selected);
        }

        /// <summary>
        /// After the listed devices: the saved-device row when the saved
        /// device is not listed, then, when <paramref name="chosenMissing"/>
        /// is given, the chosen-device row when the choice is neither the
        /// saved device nor listed (<see cref="PendingRowFor"/>). Selects the
        /// row standing for <paramref name="want"/> when nothing listed is it.
        /// </summary>
        private static void AddMissingRows(List<string> items, ref int selected,
            IReadOnlyList<(int deviceNumber, string name)> devices, int saved, int want,
            string savedMissing, string? chosenMissing, bool meter)
        {
            if (MissingRowFor(devices, saved, meter) != null)
            {
                items.Add(savedMissing);
                if (selected < 0 && want == saved) selected = items.Count - 1;
            }
            if (chosenMissing != null && PendingRowFor(devices, saved, want, meter) != null)
            {
                items.Add(chosenMissing);
                if (selected < 0) selected = items.Count - 1;
            }
        }

        /// <summary>
        /// The meter combo's items and selection: "Same as Alerts" first (-1),
        /// then every output device, then the missing-device item when the
        /// saved device is not among them. Selected as for
        /// <see cref="AlertDeviceItems"/>.
        /// </summary>
        internal static (List<string> items, int selected) MeterDeviceItems(
            IReadOnlyList<(int deviceNumber, string name)> devices, int saved, string sameAsAlerts, string savedMissing,
            int? select = null, string? chosenMissing = null)
        {
            int want = select ?? saved;
            var items = new List<string> { sameAsAlerts };
            int selected = want == -1 ? 0 : -1;
            foreach (var (number, name) in devices)
            {
                if (selected < 0 && number == want) selected = items.Count;
                items.Add(name);
            }
            AddMissingRows(items, ref selected, devices, saved, want, savedMissing, chosenMissing, meter: true);
            return (items, selected);
        }

        /// <summary>
        /// The device number an alert or meter combo commits, or null for no
        /// selection. The rows past the last device commit the numbers they
        /// stand for: first the saved-device row,
        /// <paramref name="missingStandsFor"/>, when there is one, then the
        /// chosen-device row, <paramref name="pendingStandsFor"/>. What a row
        /// says is what is saved, even after a later commit moved the config
        /// (an Apply refused after the devices were written). For the meter
        /// combo the first item is "Same as Alerts" (-1). Shared by Settings
        /// and Audio Devices (#1384).
        /// </summary>
        internal static int? DeviceNumberToCommit(
            IReadOnlyList<(int deviceNumber, string name)> devices, int selectedIndex, bool firstIsSameAsAlerts,
            int? missingStandsFor = null, int? pendingStandsFor = null)
        {
            if (selectedIndex < 0) return null;
            if (firstIsSameAsAlerts)
            {
                if (selectedIndex == 0) return -1;
                selectedIndex--;
            }
            if (selectedIndex < devices.Count) return devices[selectedIndex].deviceNumber;
            int past = selectedIndex - devices.Count;
            if (missingStandsFor is int savedRow)
            {
                if (past == 0) return savedRow;
                past--;
            }
            return past == 0 ? pendingStandsFor : null;
        }
    }
}
