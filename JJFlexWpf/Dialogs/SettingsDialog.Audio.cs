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

                PcAudioCheck.IsEnabled = connected;
                PcAudioCheck.IsChecked = connected && rig!.PCAudio;

                // Per-radio on-connect mode: keyed by serial, so only shown
                // when a radio is connected (collapsed keeps it out of the
                // tab order, house rule for controls that can't act).
                string serial = connected ? rig!.SelectedRadioSerial : "";
                if (string.IsNullOrEmpty(serial))
                {
                    _pcAudioRadioCfg = null;
                    _pcAudioRadioSerial = "";
                    PcAudioOnConnectPanel.Visibility = Visibility.Collapsed;
                }
                else
                {
                    if (_pcAudioRadioCfg == null || _pcAudioRadioSerial != serial)
                    {
                        _pcAudioRadioCfg = RadioConfig.LoadForRadio(serial);
                        _pcAudioRadioSerial = serial;
                    }
                    PcAudioOnConnectCombo.SelectedIndex = (int)_pcAudioRadioCfg.PcAudioOnConnect;
                    PcAudioOnConnectPanel.Visibility = Visibility.Visible;
                }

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
            RefreshPcAudioStatus();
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

        private void RefreshPcAudioStatus()
        {
            if (PcAudioStatusText == null) return;

            var rig = _rig;
            if (rig == null || !rig.IsConnected)
            {
                AudioDevicesDialog.SetStatusLine(PcAudioStatusText,
                    Lexicon.Get("settings.audio.pc_audio_needs_radio"));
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
            // choice, this line holds the consequence.
            string next = _pcAudioRadioCfg?.PcAudioOnConnect switch
            {
                PcAudioOnConnectModes.AlwaysOn =>
                    Lexicon.Get("settings.audio.pc_audio_next_always_on"),
                PcAudioOnConnectModes.AlwaysOff =>
                    Lexicon.Get("settings.audio.pc_audio_next_always_off"),
                _ => Lexicon.Get("settings.audio.pc_audio_next_remember"),
            };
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
            var cfg = _pcAudioRadioCfg;
            if (cfg == null || string.IsNullOrEmpty(_pcAudioRadioSerial)) return;
            int idx = PcAudioOnConnectCombo.SelectedIndex;
            if (idx < 0) return;

            var mode = (PcAudioOnConnectModes)idx;
            if (cfg.PcAudioOnConnect == mode) return;
            cfg.PcAudioOnConnect = mode;
            RadioConfig.RecordPcAudioOnConnect(_pcAudioRadioSerial, mode);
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

            RefreshPcAudioStatus();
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
            var rig = _rig;

            if (rig == null || !rig.IsConnected)
            {
                _suppressRadioOutputEvents = true;
                PcAudioCheck.IsChecked = !wanted;
                _suppressRadioOutputEvents = false;
                ScreenReaderOutput.SpeakNoRadioConnected(
                    Lexicon.Get("settings.audio.action_toggle_pc_audio"));
                return;
            }

            // Turning it on with nothing to play through is the fresh-install
            // failure this whole track exists to kill. Check before starting,
            // say what is wrong in words, and put the picker one keystroke away
            // instead of describing where to find it.
            if (wanted && !ConfirmDevicesBeforeStartingPcAudio())
            {
                _suppressRadioOutputEvents = true;
                PcAudioCheck.IsChecked = false;
                _suppressRadioOutputEvents = false;
                RefreshPcAudioStatus();
                return;
            }

            rig.PCAudio = wanted;

            // Threads Track (2026-08-12): remember the operator's choice per
            // radio for the remember-last on-connect mode. Intent, not
            // outcome — a toggle that failed tonight is still the wish worth
            // carrying forward. (The declined-picker path above returns
            // before this, so an abandoned attempt records nothing.)
            RadioConfig.RecordPcAudioUserChoice(rig.SelectedRadioSerial, wanted);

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

            RefreshPcAudioStatus();
            RefreshRadioAudioAdvisory();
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

                var picker = new AudioDevicesDialog(AudioDevicesFile, _audioConfig);
                picker.Owner = this;
                bool configured = picker.ShowDialog() == true && picker.RadioAudioConfigured;
                if (configured)
                {
                    SyncDeviceCombosFromConfig();
                    return true;
                }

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
            var dlg = new AudioDevicesDialog(AudioDevicesFile, _audioConfig);
            dlg.Owner = this;
            if (dlg.ShowDialog() == true)
            {
                // Keep the tab's own alert/meter combos honest — the picker may
                // have moved them out from under this dialog.
                SyncDeviceCombosFromConfig();
            }
        }

        /// <summary>
        /// Re-point the Audio tab's alert and meter combos at whatever the
        /// config now says, after the picker has changed it. Refilled from a
        /// fresh device list, so a device the picker could offer and the tab's
        /// older list did not is shown, and OK commits against the same list.
        /// </summary>
        private void SyncDeviceCombosFromConfig() => FillDeviceCombosFromConfig();

        /// <summary>The output devices the alert and meter combos were last filled from.</summary>
        private List<(int deviceNumber, string name)> _shownOutputDevices = new();

        /// <summary>
        /// Fill the alert and meter combos from the config. A saved device that
        /// is not connected (a USB headset unplugged) is its own last item,
        /// selected, instead of the first device: an untouched combo then
        /// commits nothing (<see cref="DeviceNumberToCommit"/>) and OK keeps
        /// the saved choice for when the device comes back.
        /// </summary>
        private void FillDeviceCombosFromConfig()
        {
            _shownOutputDevices = EarconPlayer.GetOutputDevices();
            string savedMissing = Lexicon.Get("settings.audio.saved_device_missing");
            FillDeviceCombo(EarconDeviceCombo,
                AlertDeviceItems(_shownOutputDevices, _audioConfig.EarconDeviceNumber, savedMissing));
            FillDeviceCombo(MeterDeviceCombo,
                MeterDeviceItems(_shownOutputDevices, _audioConfig.MeterDeviceNumber,
                    Lexicon.Get("settings.audio.meter_device_same_as_alerts"), savedMissing));
        }

        private static void FillDeviceCombo(ComboBox combo, (List<string> items, int selected) fill)
        {
            combo.Items.Clear();
            foreach (string item in fill.items) combo.Items.Add(item);
            combo.SelectedIndex = fill.selected;
        }

        /// <summary>
        /// The alert combo's items and selection: every output device, then,
        /// when the saved device is not among them, the missing-device item,
        /// selected.
        /// </summary>
        internal static (List<string> items, int selected) AlertDeviceItems(
            IReadOnlyList<(int deviceNumber, string name)> devices, int saved, string savedMissing)
        {
            var items = new List<string>();
            int selected = -1;
            foreach (var (number, name) in devices)
            {
                if (number == saved && selected < 0) selected = items.Count;
                items.Add(name);
            }
            if (selected < 0) { items.Add(savedMissing); selected = items.Count - 1; }
            return (items, selected);
        }

        /// <summary>
        /// The meter combo's items and selection: "Same as Alerts" first (the
        /// saved -1), then every output device, then the missing-device item
        /// when the saved device is not among them.
        /// </summary>
        internal static (List<string> items, int selected) MeterDeviceItems(
            IReadOnlyList<(int deviceNumber, string name)> devices, int saved, string sameAsAlerts, string savedMissing)
        {
            var items = new List<string> { sameAsAlerts };
            int selected = saved == -1 ? 0 : -1;
            foreach (var (number, name) in devices)
            {
                if (selected < 0 && number == saved) selected = items.Count;
                items.Add(name);
            }
            if (selected < 0) { items.Add(savedMissing); selected = items.Count - 1; }
            return (items, selected);
        }

        /// <summary>
        /// The device number an alert or meter combo commits, or null to keep
        /// the saved one: the missing-device item (past the last device) and
        /// no selection commit nothing. For the meter combo the first item is
        /// "Same as Alerts" (-1).
        /// </summary>
        internal static int? DeviceNumberToCommit(
            IReadOnlyList<(int deviceNumber, string name)> devices, int selectedIndex, bool firstIsSameAsAlerts)
        {
            if (selectedIndex < 0) return null;
            if (firstIsSameAsAlerts)
            {
                if (selectedIndex == 0) return -1;
                selectedIndex--;
            }
            return selectedIndex < devices.Count ? devices[selectedIndex].deviceNumber : null;
        }
    }
}
