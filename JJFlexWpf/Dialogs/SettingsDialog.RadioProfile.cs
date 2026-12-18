using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using JJTrace;
using Radios;

namespace JJFlexWpf.Dialogs
{
    /// <summary>
    /// The Radios tab (barefoot-punch-pathfinder Phase 1b): everything about a
    /// particular radio, keyed by serial. Reachability belongs to the radio's
    /// site, not the operator's account, so this tab deliberately works with
    /// NO radio connected — its whole reason to exist is configuring how to
    /// reach a radio you cannot currently reach. The nickname is the one
    /// radio-side item here: applying it while connected to that radio renames
    /// the radio for real; offline it only updates the local label.
    ///
    /// Track C (settings that stick): the per-feature "Save profile" button is
    /// gone. Edits here are committed by the dialog's OK and Apply like every
    /// other setting — that is the fix for the radio name that did not save.
    /// Because the picker can move between radios mid-dialog, edits to a radio
    /// you navigated away from are stashed and committed together on OK/Apply;
    /// nothing typed on this tab is ever silently discarded except by Cancel.
    /// </summary>
    public partial class SettingsDialog
    {
        private sealed class RadioProfileItem
        {
            public string Id = "";
            public string Display = "";
            public override string ToString() => Display;
        }

        /// <summary>
        /// UI snapshot of one radio's edits, captured when the picker moves off
        /// the radio (and folded in again at commit time). Holding these in
        /// memory until OK/Apply is what makes Cancel actually discard and OK
        /// actually keep — the two halves of the convention.
        /// </summary>
        private sealed class RadioProfileEdit
        {
            public RadioConnectionPreference Preference;
            public string PunchPortText = "";
            public bool AllowRemotePort;
            public bool AllowRemoteFirmware;
            public bool NoPhysicalAccess;
            public bool NoPhysicalAccessTouched;
            public RemOnOnConnectModes RemOn;
            public SmartLinkIntents SmartLinkIntent;
            /// <summary>Whose radio this is (Sprint 31 Track S, #94).</summary>
            public RadioOwnership Ownership;
            /// <summary>"Change nothing on this radio" — the per-radio hold on
            /// every write to state the radio keeps (#403).</summary>
            public bool ChangeNothing;
            /// <summary>Read this radio's S-meter in dBm rather than S-units
            /// (Sprint 38 Track C, #337).</summary>
            public bool SmeterInDbm;
            public string NicknameText = "";
            /// <summary>The two 60 m power figures as typed, empty for no cap
            /// (#1161; see SettingsDialog.PowerCaps.cs).</summary>
            public string SixtyChannelText = "";
            public string SixtySegmentText = "";
            /// <summary>What PC audio does when this radio next connects (#694; see
            /// SettingsDialog.PcAudio.cs). Compared at commit with what the radio was
            /// loaded as in this dialog, not with the file.</summary>
            public PcAudioConnectOutcome PcAudio;
            /// <summary>What the nickname box was loaded with, so "dirty" means
            /// "the user changed it", not "the stored mirror disagrees with the
            /// radio's live name".</summary>
            public string LoadedNickname = "";

            public RadioProfileEdit Copy() => (RadioProfileEdit)MemberwiseClone();
        }

        /// <summary>The loaded radio's edits as they stood when a serial was first typed
        /// into the picker: the baseline that says which controls the operator changed
        /// for the typed radio (#1161 repair round 4, item 10). Null while no serial is typed.</summary>
        private RadioProfileEdit? _profileEditAtTyping;

        /// <summary>
        /// What a typed radio's stash gets (#1161 repair round 4, item 10). While a serial
        /// is typed, only the 60 m boxes are retargeted to it; every other control still
        /// shows the radio loaded before. So a control is taken from the screen only when
        /// the operator changed it since the typing began (it is then their choice for
        /// the typed radio), and is otherwise the typed radio's own; the same rule as the
        /// figures, box by box. Until round 4 every control was copied, so switching rows
        /// gave the typed radio the loaded radio's connection preference and fixed port.
        /// The figures are settled afterwards by <see cref="TypedRadioKeepsItsOwnFigures"/>,
        /// and the loaded nickname is always the typed radio's own. With no baseline
        /// (no typing seen) the typed radio keeps all its own.
        /// </summary>
        private static RadioProfileEdit MergeTypedRadioEdit(RadioProfileEdit screen, RadioProfileEdit? atTyping, RadioProfileEdit own)
        {
            var merged = own.Copy();
            if (atTyping == null) return merged;
            static T Pick<T>(T now, T then, T theirs) => EqualityComparer<T>.Default.Equals(now, then) ? theirs : now;
            merged.Preference = Pick(screen.Preference, atTyping.Preference, own.Preference);
            merged.PunchPortText = Pick(screen.PunchPortText, atTyping.PunchPortText, own.PunchPortText);
            merged.AllowRemotePort = Pick(screen.AllowRemotePort, atTyping.AllowRemotePort, own.AllowRemotePort);
            merged.AllowRemoteFirmware = Pick(screen.AllowRemoteFirmware, atTyping.AllowRemoteFirmware, own.AllowRemoteFirmware);
            if (screen.NoPhysicalAccess != atTyping.NoPhysicalAccess || screen.NoPhysicalAccessTouched != atTyping.NoPhysicalAccessTouched)
            {
                merged.NoPhysicalAccess = screen.NoPhysicalAccess;
                merged.NoPhysicalAccessTouched = screen.NoPhysicalAccessTouched;
            }
            merged.RemOn = Pick(screen.RemOn, atTyping.RemOn, own.RemOn);
            merged.SmartLinkIntent = Pick(screen.SmartLinkIntent, atTyping.SmartLinkIntent, own.SmartLinkIntent);
            merged.Ownership = Pick(screen.Ownership, atTyping.Ownership, own.Ownership);
            merged.ChangeNothing = Pick(screen.ChangeNothing, atTyping.ChangeNothing, own.ChangeNothing);
            merged.SmeterInDbm = Pick(screen.SmeterInDbm, atTyping.SmeterInDbm, own.SmeterInDbm);
            merged.NicknameText = Pick(screen.NicknameText, atTyping.NicknameText, own.NicknameText);
            // PC audio rides the same rule (#694): the typed radio's own unless the
            // operator changed it since the typing began, so a choice made for the
            // radio loaded before is never moved onto a typed serial.
            merged.PcAudio = Pick(screen.PcAudio, atTyping.PcAudio, own.PcAudio);
            return merged;
        }

        /// <summary>
        /// One radio's settings as the tab shows them with no edit pending: as saved,
        /// the no-physical-access box as decided or else guessed from the path, and the
        /// name the operator chose, else the live name of the radio in front of you,
        /// else the one last seen. The one reading of a radio's own for the load and
        /// for a typed radio's stash (#1161 repair round 4, item 10).
        /// </summary>
        private RadioProfileEdit ProfileEditFromConfig(string radioId, RadioConfig cfg)
        {
            bool guess = cfg.LastSeenRemote || cfg.ConnectionPreference == RadioConnectionPreference.HolePunch;
            // The operator's chosen name wins when one exists — this box
            // edits the CHOICE (task #75: choices must not lose to
            // observations). With no choice made, prefer the live value
            // over the stored observation when this radio is connected.
            string nickname = !string.IsNullOrEmpty(cfg.UserNickname)
                ? cfg.UserNickname
                : IsConnectedTo(radioId) && !string.IsNullOrEmpty(_rig!.RadioNickname)
                    ? _rig.RadioNickname
                    : cfg.Nickname ?? string.Empty;
            return new RadioProfileEdit
            {
                Preference = cfg.ConnectionPreference,
                PunchPortText = cfg.FixedHolePunchPort > 0 ? cfg.FixedHolePunchPort.ToString() : string.Empty,
                AllowRemotePort = cfg.AllowRemotePortChanges,
                AllowRemoteFirmware = cfg.AllowRemoteFirmwareUpdates,
                NoPhysicalAccess = cfg.NoPhysicalAccessDecided ? cfg.NoPhysicalAccess : guess,
                NoPhysicalAccessTouched = false,
                RemOn = cfg.RemOnOnConnect,
                SmartLinkIntent = cfg.SmartLinkIntent,
                Ownership = cfg.Ownership,
                ChangeNothing = cfg.ChangeNothingOnThisRadio,
                SmeterInDbm = cfg.SmeterInDbm,
                NicknameText = nickname,
                LoadedNickname = nickname,
                SixtyChannelText = PowerCeilingFigures.FigureText(cfg.SixtyMeterChannelCapWatts),
                SixtySegmentText = PowerCeilingFigures.FigureText(cfg.SixtyMeterSegmentCapWatts),
                // As loaded, and from now on what a choice is compared with (#694);
                // a choice whose save failed is still shown.
                PcAudio = _pcAudioEdits.Read(radioId, cfg),
            };
        }

        /// <summary>
        /// True while this code is changing picker/mode controls itself, so the
        /// Checked/SelectionChanged handlers stay quiet — announcements are for
        /// the user's own actions, never for programmatic loads.
        /// </summary>
        private bool _suppressRadioProfileEvents;

        /// <summary>Radio id currently shown by the picker's detail controls.</summary>
        private string? _currentProfileRadioId;

        /// <summary>Nickname the current radio's box was loaded with.</summary>
        private string _currentProfileLoadedNickname = "";

        /// <summary>Whether the user toggled the no-physical-access box for the
        /// current radio this session (as opposed to the pre-populated guess).</summary>
        private bool _currentProfileNoPhysTouched;

        /// <summary>Edits for radios the picker has moved away from, keyed by
        /// radio id. Committed together on OK/Apply; discarded on Cancel.</summary>
        private readonly Dictionary<string, RadioProfileEdit> _pendingProfileEdits
            = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Suppression key for the no-physical-access cascade's teaching prompt.
        /// The v1 bundle: REM ON turn-on-at-connect, allow remote port changes,
        /// allow remote firmware updates. BUMP THE VERSION whenever the bundle's
        /// contents change — otherwise "don't show again" quietly becomes "never
        /// tell me about new things you do to my radio." The receipt dialog is
        /// never suppressed; only this explanation is.
        ///
        /// <para>Declared in <see cref="Radios.AdvisoryKeys"/> since Sprint 36
        /// (#267), where the key and the words that name it in Settings are
        /// written in one expression. A bare const here could be silenced and
        /// never described again.</para>
        /// </summary>
        private static Radios.AdvisoryKey NoPhysicalAccessCascadeKey
            => Radios.AdvisoryKeys.NoPhysicalAccessCascade;

        private void RadioProfileSection_Loaded(object sender, RoutedEventArgs e)
        {
            // Loaded fires again on every return to this tab, and the reload
            // below rewrites the controls. Stash first, or edits made before a
            // tab switch would be clobbered on the way back — the silent-discard
            // defect this track exists to end. (The pre-Track-C tab actually
            // had that bug: switching tabs re-ran the load and lost edits.)
            // Under the radio being edited, a typed serial's own while it is the
            // target, and that radio shown again after the reload (#1161 repair
            // round 4, item 9): stashed under the loaded radio, a typed serial's
            // edits moved to it on the way back.
            string? editing = TypedSerialFigures.StashOwner(_currentProfileRadioId, _typedProfileRadioId);
            StashProfileEditFor(editing);

            _suppressRadioProfileEvents = true;
            try
            {
                PopulateRadioProfilePicker();
            }
            finally
            {
                _suppressRadioProfileEvents = false;
            }

            ShowProfileRadio(editing ?? (RadioProfilePicker.SelectedItem as RadioProfileItem)?.Id);
        }

        private void PopulateRadioProfilePicker()
        {
            // Entries, labels and order all come from the one non-UI model
            // (task #391's Settings half): every row leads with a name or a
            // model, never a bare serial when anything better is known, and
            // the order is the one a person looks in — connected, favorites,
            // most recently seen, never-seen last. Radios.Tests pins all of
            // it; this method only paints.
            var connected = _rig?.ConnectedSerial;
            var items = RadioProfilePickerModel.Build(
                    RadioConfig.BaseDirectory,
                    connected,
                    _rig?.RadioNickname ?? "",
                    _rig?.RadioModel ?? "")
                .Select(e => new RadioProfileItem { Id = e.Id, Display = e.Label })
                .ToList();

            RadioProfilePicker.ItemsSource = items;
            if (items.Count > 0)
            {
                RadioProfilePicker.SelectedItem =
                    items.FirstOrDefault(i => i.Id == connected) ?? items[0];
            }
            else
            {
                // An empty list must explain itself — a blank combo box reads
                // as broken, especially through a screen reader.
                RadioProfileStatusText.Text = Lexicon.Get("settings.profile.none_known");
            }
        }

        /// <summary>
        /// Show <paramref name="radioId"/> in the picker and its controls, as the radio
        /// being edited (#1161 repair round 4, items 8, 9 and 11): a listed radio is
        /// selected, a serial not in the list is put in the picker's text. Either way
        /// the typed edit is over, so the picker, the radio the controls were loaded
        /// for, the edit target and the stash all name the same radio. Not announced.
        /// </summary>
        private void ShowProfileRadio(string? radioId)
        {
            if (string.IsNullOrEmpty(radioId)) return;
            EndTypedSerial();
            var item = (RadioProfilePicker.ItemsSource as IEnumerable<RadioProfileItem>)
                ?.FirstOrDefault(i => string.Equals(i.Id, radioId, StringComparison.OrdinalIgnoreCase));
            bool was = _suppressRadioProfileEvents;
            _suppressRadioProfileEvents = true;
            try
            {
                if (item != null) RadioProfilePicker.SelectedItem = item;
                else
                {
                    RadioProfilePicker.SelectedItem = null;
                    RadioProfilePicker.Text = radioId;
                }
            }
            finally { _suppressRadioProfileEvents = was; }
            LoadRadioProfileIntoUi(item?.Id ?? radioId!, announce: false);
        }

        private void RadioProfilePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressRadioProfileEvents) return;

            // Moving between radios must not cost the edits made so far —
            // stash them; OK/Apply commits the lot, Cancel discards the lot.
            // Under the radio being edited: a typed serial's own while it is the
            // target (#1161 repair round 3, item 9).
            StashProfileEditFor(TypedSerialFigures.StashOwner(_currentProfileRadioId, _typedProfileRadioId));

            if (RadioProfilePicker.SelectedItem is RadioProfileItem item)
            {
                EndTypedSerial();   // #1161 repair round 3, item 8
                LoadRadioProfileIntoUi(item.Id, announce: true);
            }
        }

        /// <summary>
        /// Snapshot the on-screen controls into the pending-edit stash for the
        /// radio currently shown. Cheap and unconditional; commit skips radios
        /// whose snapshot matches what is already saved.
        /// </summary>
        private void StashCurrentProfileEdit()
        {
            if (string.IsNullOrEmpty(_currentProfileRadioId)) return;
            _pendingProfileEdits[_currentProfileRadioId] = ProfileEditFromScreen();
        }

        /// <summary>The on-screen controls as one edit record, whichever radio they
        /// belong to, or none (the one reading of the screen; #1161 repair round 5,
        /// item 9, where it became the typed radio's baseline with no radio loaded).</summary>
        private RadioProfileEdit ProfileEditFromScreen()
        {
            return new RadioProfileEdit
            {
                Preference =
                    RadioProfilePunchRadio.IsChecked == true ? RadioConnectionPreference.HolePunch :
                    RadioProfileForwardRadio.IsChecked == true ? RadioConnectionPreference.ForwardOnly :
                    RadioConnectionPreference.Auto,
                PunchPortText = RadioProfilePunchPortBox.Text?.Trim() ?? "",
                AllowRemotePort = RadioProfileAllowRemotePortCheck.IsChecked == true,
                AllowRemoteFirmware = RadioProfileAllowRemoteFirmwareCheck.IsChecked == true,
                NoPhysicalAccess = RadioProfileNoPhysicalAccessCheck.IsChecked == true,
                NoPhysicalAccessTouched = _currentProfileNoPhysTouched,
                RemOn = (RemOnOnConnectModes)Math.Max(0, RadioProfileRemOnCombo.SelectedIndex),
                SmartLinkIntent =
                    (SmartLinkIntents)Math.Max(0, RadioProfileSmartLinkIntentCombo.SelectedIndex),
                Ownership =
                    (RadioOwnership)Math.Max(0, RadioProfileOwnershipCombo.SelectedIndex),
                ChangeNothing = RadioProfileChangeNothingCheck.IsChecked == true,
                SmeterInDbm = RadioProfileSmeterUnitsCombo.SelectedIndex == 1,
                NicknameText = RadioProfileNicknameBox.Text?.Trim() ?? "",
                LoadedNickname = _currentProfileLoadedNickname,
                SixtyChannelText = SixtyMeterChannelCapBox.Text?.Trim() ?? "",
                SixtySegmentText = SixtyMeterSegmentCapBox.Text?.Trim() ?? "",
                PcAudio = PcAudioOnScreen(),   // #694
            };
        }

        /// <summary>
        /// Stash the on-screen controls under <paramref name="radioId"/>. For a
        /// serial typed into the picker (not the radio the controls were loaded for)
        /// the 60 m figures are then settled box by box (#1161 repair round 2; round 3,
        /// items 8 and 9): see SettingsDialog.PowerCaps.cs.
        /// </summary>
        private void StashProfileEditFor(string? radioId)
        {
            if (string.IsNullOrEmpty(radioId)) return;
            if (string.Equals(radioId, _currentProfileRadioId, StringComparison.OrdinalIgnoreCase))
            {
                StashCurrentProfileEdit();
                return;
            }
            _pendingProfileEdits.TryGetValue(radioId!, out var earlier);
            var hold = _currentProfileRadioId;
            _currentProfileRadioId = radioId;
            StashCurrentProfileEdit();
            _currentProfileRadioId = hold;
            // Only what the operator changed for the typed radio; the rest is its own
            // (repair round 4, item 10).
            _pendingProfileEdits[radioId!] = MergeTypedRadioEdit(_pendingProfileEdits[radioId!], _profileEditAtTyping,
                earlier ?? ProfileEditFromConfig(radioId!, RadioConfig.LoadForRadio(radioId!)));
            TypedRadioKeepsItsOwnFigures(radioId!);
        }

        private void LoadRadioProfileIntoUi(string radioId, bool announce)
        {
            var cfg = RadioConfig.LoadForRadio(radioId);
            _pendingProfileEdits.TryGetValue(radioId, out var stashed);
            // A stashed PC audio choice that is not a change is the file as it is
            // now: an untouched radio re-reads its file (#694).
            if (stashed != null)
                stashed.PcAudio = _pcAudioEdits.Shown(radioId, PcAudioConnectChoice.From(cfg), cfg.ReadFailure != null, stashed.PcAudio);
            // What the controls show: the stash, else the radio's own (one reading,
            // ProfileEditFromConfig, shared with a typed radio's stash).
            var shown = stashed ?? ProfileEditFromConfig(radioId, cfg);
            ShowProfileEditOnScreen(shown, cfg);

            bool wasSuppressed = _suppressRadioProfileEvents;
            _suppressRadioProfileEvents = true;
            try
            {
                // The 60 m power figures (#1161), as saved or as stashed.
                LoadSixtyMeterFigures(cfg, stashed);
            }
            finally
            {
                _suppressRadioProfileEvents = wasSuppressed;
            }

            _currentProfileRadioId = radioId;

            if (announce)
            {
                // The PC audio clause is from the choice on screen, not the file (#694).
                ScreenReaderOutput.Speak(DescribeRadioProfile(cfg) + PcAudioSummaryClause(radioId),
                    VerbosityLevel.Terse, interrupt: true);
            }
        }

        /// <summary>
        /// Every control of the tab but the 60 m boxes set from one edit record, not
        /// announced (the one writer of the screen: a radio's load, and the screen put
        /// back when a typed serial is left, #1161 repair round 5, item 10).
        /// <paramref name="cfg"/> is the radio the controls belong to, for the
        /// no-physical-access hint; null when none is loaded.
        /// </summary>
        private void ShowProfileEditOnScreen(RadioProfileEdit shown, RadioConfig? cfg)
        {
            bool wasSuppressed = _suppressRadioProfileEvents;
            _suppressRadioProfileEvents = true;
            try
            {
                var pref = shown.Preference;
                RadioProfileAutoRadio.IsChecked = pref == RadioConnectionPreference.Auto;
                RadioProfileForwardRadio.IsChecked = pref == RadioConnectionPreference.ForwardOnly;
                RadioProfilePunchRadio.IsChecked = pref == RadioConnectionPreference.HolePunch;

                RadioProfilePunchPortBox.Text = shown.PunchPortText;
                RadioProfileAllowRemotePortCheck.IsChecked = shown.AllowRemotePort;
                RadioProfileAllowRemoteFirmwareCheck.IsChecked = shown.AllowRemoteFirmware;
                RadioProfileRemOnCombo.SelectedIndex = (int)shown.RemOn;
                RadioProfileSmartLinkIntentCombo.SelectedIndex = (int)shown.SmartLinkIntent;

                // Ownership loads as SAVED, never as a guess (#94). The
                // no-physical-access box below pre-populates from a guess and
                // says so, and that is right for it — wrongly guessing
                // "reachable" only costs a suppressed warning. Guessing wrong
                // here would pre-arm writes to a radio that is not the
                // operator's, so this control shows exactly what was declared
                // and nothing else. The suggestion has a home: the ask dialog,
                // where it appears as a sentence saying it is a guess.
                RadioProfileOwnershipCombo.SelectedIndex = (int)shown.Ownership;

                // The change-nothing hold (#403). Loads as saved, never as a
                // guess — pre-arming a hold the operator did not set would be
                // as wrong here as pre-arming writes would be above.
                RadioProfileChangeNothingCheck.IsChecked = shown.ChangeNothing;

                // S-meter unit (#337). Index 1 is dBm; the stored default,
                // false, is S-units and index 0. Loaded from the SAME per-radio
                // field the leader chord (Ctrl+J, Ctrl+S) writes, so this
                // control can never show a unit the meter is not reading in.
                RadioProfileSmeterUnitsCombo.SelectedIndex = shown.SmeterInDbm ? 1 : 0;

                // No-physical-access: an explicit choice loads as saved (or as
                // stashed). Before any explicit choice, pre-populate from the
                // path chain — the guess only SHOWS; nothing treats it as a
                // decision until the operator touches it or applies. The
                // asymmetry that justifies pre-checking: wrongly guessing
                // "reachable" suppresses a warning that would have saved you;
                // wrongly guessing "remote" merely shows a prompt you did not
                // need.
                bool decided = cfg?.NoPhysicalAccessDecided == true;
                bool guess = cfg != null && (cfg.LastSeenRemote
                             || cfg.ConnectionPreference == RadioConnectionPreference.HolePunch);
                RadioProfileNoPhysicalAccessCheck.IsChecked = shown.NoPhysicalAccess;
                _currentProfileNoPhysTouched = shown.NoPhysicalAccessTouched;
                if (decided || _currentProfileNoPhysTouched)
                {
                    RadioProfileNoPhysicalAccessHint.Text =
                        Lexicon.Get("settings.profile.no_physical_access_hint_saved");
                }
                else if (guess)
                {
                    RadioProfileNoPhysicalAccessHint.Text =
                        Lexicon.Get("settings.profile.no_physical_access_hint_guess_remote");
                }
                else
                {
                    RadioProfileNoPhysicalAccessHint.Text =
                        Lexicon.Get("settings.profile.no_physical_access_hint_guess_local");
                }

                // The name (ProfileEditFromConfig says which one wins), and an
                // in-flight edit outranks all of it: a stash held across a tab
                // switch is the operator mid-sentence, which no stored or
                // observed value may interrupt.
                _currentProfileLoadedNickname = shown.LoadedNickname;
                RadioProfileNicknameBox.Text = shown.NicknameText;

                // PC audio (#694): built and named for the radio these controls
                // belong to, or for none.
                ShowPcAudioOnScreen(cfg, shown.PcAudio);
            }
            finally
            {
                _suppressRadioProfileEvents = wasSuppressed;
            }
        }

        /// <summary>
        /// The typed serial is left, for another typed serial or a cleared picker
        /// (#1161 repair round 5, item 10). Its edits are stashed under it first, but
        /// only if something of it changed or it had a stash already (round 4: stash
        /// only what was the typed radio's), and the screen goes back to what it showed
        /// when the typing began, the new baseline. Until round 5, replacing B with C
        /// in one edit gave C what was entered for B, and clearing the picker left B's
        /// port on screen for the loaded radio's next stash.
        /// </summary>
        private void LeaveTypedTarget()
        {
            if (_typedProfileRadioId is not string outgoing || _profileScreenAtTyping is not RadioProfileEdit atTyping) return;
            bool hadStash = _pendingProfileEdits.TryGetValue(outgoing, out var earlier);
            var own = earlier ?? ProfileEditFromConfig(outgoing, RadioConfig.LoadForRadio(outgoing));
            StashProfileEditFor(outgoing);
            var (stash, screen) = LeaveTypedEdit(_pendingProfileEdits[outgoing], own, hadStash, atTyping);
            if (stash == null) _pendingProfileEdits.Remove(outgoing);
            ShowProfileEditOnScreen(screen,
                string.IsNullOrEmpty(_currentProfileRadioId) ? null : RadioConfig.LoadForRadio(_currentProfileRadioId!));
            SetSixtyBoxes((screen.SixtyChannelText, screen.SixtySegmentText));
            _sixtyTextAtTyping = null;
            _profileEditAtTyping = screen.Copy();
        }

        /// <summary>What leaving a typed serial keeps (#1161 repair round 5, item 10):
        /// the outgoing radio's stash, null when nothing of it changed and it had none,
        /// and the edit the screen goes back to, the controls as typing began.</summary>
        private static (RadioProfileEdit? Stash, RadioProfileEdit Screen) LeaveTypedEdit(RadioProfileEdit merged,
            RadioProfileEdit outgoingOwn, bool hadStash, RadioProfileEdit screenAtTyping) =>
            (hadStash || !SameProfileEdit(merged, outgoingOwn) ? merged : null, screenAtTyping.Copy());

        /// <summary>Every field of two edit records alike.</summary>
        private static bool SameProfileEdit(RadioProfileEdit a, RadioProfileEdit b) =>
            typeof(RadioProfileEdit).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                .All(f => Equals(f.GetValue(a), f.GetValue(b)));

        /// <summary>
        /// The sentence spoken as the picker moves between radios. It LEADS
        /// with the radio's identity, and that lead is load-bearing: this is
        /// spoken with interrupt on every selection change, which flushes the
        /// screen reader's own announcement of the item that was just
        /// selected. Until 2026-08-30 it led with "Profile:", so arrowing
        /// through four radios was heard as "profile: automatic" three times —
        /// the operator reported a radio MISSING from the list because no
        /// utterance anywhere named it. Whatever the race between this speech
        /// and the reader's own, the first words must say which radio.
        /// </summary>
        private static string DescribeRadioProfile(RadioConfig cfg)
        {
            string mode = cfg.ConnectionPreference switch
            {
                RadioConnectionPreference.ForwardOnly =>
                    Lexicon.Get("settings.profile.describe_mode_forward_only"),
                RadioConnectionPreference.HolePunch =>
                    Lexicon.Get("settings.profile.describe_mode_hole_punch"),
                _ => Lexicon.Get("settings.profile.describe_mode_automatic"),
            };
            string port = cfg.FixedHolePunchPort > 0
                ? Lexicon.Get("settings.profile.describe_fixed_punch_port",
                    ("port", cfg.FixedHolePunchPort))
                : "";
            // The waivers only speak when set — silence means the safe default,
            // and reciting two "not allowed" clauses on every radio would bury
            // the interesting part.
            string waivers =
                cfg.AllowRemotePortChanges && cfg.AllowRemoteFirmwareUpdates
                    ? Lexicon.Get("settings.profile.describe_waivers_both")
                : cfg.AllowRemotePortChanges
                    ? Lexicon.Get("settings.profile.describe_waivers_port")
                : cfg.AllowRemoteFirmwareUpdates
                    ? Lexicon.Get("settings.profile.describe_waivers_firmware")
                : "";
            string reach = cfg.NoPhysicalAccessDecided && cfg.NoPhysicalAccess
                ? Lexicon.Get("settings.profile.describe_no_physical_access")
                : "";
            string remOn = cfg.RemOnOnConnect switch
            {
                RemOnOnConnectModes.TurnOn =>
                    Lexicon.Get("settings.profile.describe_rem_on_turn_on"),
                RemOnOnConnectModes.TurnOff =>
                    Lexicon.Get("settings.profile.describe_rem_on_turn_off"),
                _ => "",
            };
            // Only the decided states speak. Undecided is the default on every
            // radio nobody has answered for, and reciting "not answered yet"
            // on each one would bury the radios that HAVE an answer.
            string smartLink = cfg.SmartLinkIntent switch
            {
                SmartLinkIntents.LocalOnly =>
                    Lexicon.Get("settings.profile.describe_smartlink_local_only"),
                SmartLinkIntents.WantsSmartLink =>
                    Lexicon.Get("settings.profile.describe_smartlink_wants"),
                _ => "",
            };
            // Same rule as the two above: only the answered states speak.
            // "Nobody has said whose this is" on every radio would bury the
            // ones that have an answer.
            string owned = cfg.Ownership switch
            {
                RadioOwnership.Mine => Lexicon.Get("settings.profile.describe_owned_mine"),
                RadioOwnership.SomeoneElses =>
                    Lexicon.Get("settings.profile.describe_owned_someone_elses"),
                _ => "",
            };
            // Same rule again: only the non-default speaks. S-units is what
            // every radio reads in until somebody says otherwise, and saying
            // so on each one would bury the radio that is set to dBm.
            string smeterUnits = cfg.SmeterInDbm
                ? Lexicon.Get("settings.profile.describe_smeter_dbm")
                : "";
            // Same rule as everything above: only the armed state speaks.
            string changeNothing = cfg.ChangeNothingOnThisRadio
                ? Lexicon.Get("settings.profile.describe_change_nothing")
                : "";
            return Lexicon.Get("settings.profile.describe",
                ("who", RadioProfilePickerModel.SpokenNameFor(cfg)),
                ("mode", mode), ("port", port), ("waivers", waivers), ("reach", reach),
                ("remOn", remOn), ("smartLink", smartLink), ("owned", owned),
                ("smeterUnits", smeterUnits), ("changeNothing", changeNothing));
        }

        private void RadioProfileMode_Checked(object sender, RoutedEventArgs e)
        {
            if (_suppressRadioProfileEvents) return;
            // "Press Apply or OK to keep it" matches the other controls here: a
            // change that SOUNDS applied but quietly needs a commit is the
            // dishonest-speech pattern this dialog exists to avoid.
            string announcement =
                RadioProfilePunchRadio?.IsChecked == true
                    ? Lexicon.Get("settings.profile.mode_hole_punch") :
                RadioProfileForwardRadio?.IsChecked == true
                    ? Lexicon.Get("settings.profile.mode_forward_only") :
                Lexicon.Get("settings.profile.mode_automatic");
            ScreenReaderOutput.Speak(
                announcement + " " + Lexicon.Get("settings.profile.press_apply_or_ok"),
                VerbosityLevel.Terse, interrupt: true);
        }

        private void RadioProfileRemoteAdmin_Toggled(object sender, RoutedEventArgs e)
        {
            if (_suppressRadioProfileEvents) return;
            if (sender is not CheckBox box) return;

            bool on = box.IsChecked == true;
            bool isPort = ReferenceEquals(box, RadioProfileAllowRemotePortCheck);

            if (!on)
            {
                ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.profile.remote_admin_not_allowed",
                        ("what", isPort
                            ? Lexicon.Get("settings.profile.remote_port_changes_label")
                            : Lexicon.Get("settings.profile.remote_firmware_updates_label"))) +
                    Lexicon.Get("settings.profile.press_apply_or_ok"),
                    VerbosityLevel.Terse, interrupt: true);
                return;
            }

            // Enabling gets the full consequences up front (Noel, 2026-08-06):
            // the person flipping this may be granting it months before the day
            // it matters, and no warning repeats at use time. The text also
            // lands in the status line so it can be re-read, not just heard.
            string warning = isPort
                ? Lexicon.Get("settings.profile.remote_port_allowed_warning")
                : Lexicon.Get("settings.profile.remote_firmware_allowed_warning");
            RadioProfileStatusText.Text = warning;
            ScreenReaderOutput.Speak(warning, VerbosityLevel.Terse, interrupt: true);
        }

        /// <summary>
        /// The change-nothing hold (#403). Arming gets the full consequences
        /// up front, in the status line as well as speech, following the
        /// remote-administration checkboxes above — the person arming it may
        /// be doing so minutes before the connect where it matters, and no
        /// warning repeats at use time (the connect announcement does).
        /// </summary>
        private void RadioProfileChangeNothing_Toggled(object sender, RoutedEventArgs e)
        {
            if (_suppressRadioProfileEvents) return;

            bool on = RadioProfileChangeNothingCheck.IsChecked == true;
            string text = Lexicon.Get(on
                ? "settings.profile.change_nothing_on_warning"
                : "settings.profile.change_nothing_off");
            RadioProfileStatusText.Text = text;
            ScreenReaderOutput.Speak(text, VerbosityLevel.Terse, interrupt: true);
        }

        private void RadioProfileRemOnCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressRadioProfileEvents) return;
            string what = RadioProfileRemOnCombo.SelectedIndex switch
            {
                (int)RemOnOnConnectModes.TurnOn =>
                    Lexicon.Get("settings.profile.rem_on_turn_on"),
                (int)RemOnOnConnectModes.TurnOff =>
                    Lexicon.Get("settings.profile.rem_on_turn_off"),
                _ => Lexicon.Get("settings.profile.rem_on_leave_alone"),
            };
            ScreenReaderOutput.Speak(
                what + " " + Lexicon.Get("settings.profile.press_apply_or_ok"),
                VerbosityLevel.Terse, interrupt: true);
        }

        /// <summary>
        /// The S-meter's unit for this radio (#337). Says which unit was
        /// chosen, in the same words the leader chord (Ctrl+J, Ctrl+S) uses, so
        /// the two surfaces cannot teach two vocabularies for one switch. (A
        /// third, the Operations menu, is retired.)
        /// </summary>
        private void RadioProfileSmeterUnitsCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_suppressRadioProfileEvents) return;
            string what = RadioProfileSmeterUnitsCombo.SelectedIndex == 1
                ? Lexicon.Get("audio.smeter.in_dbm")
                : Lexicon.Get("audio.smeter.in_s_units");
            ScreenReaderOutput.Speak(
                what + ". " + Lexicon.Get("settings.profile.press_apply_or_ok"),
                VerbosityLevel.Terse, interrupt: true);
        }

        /// <summary>
        /// The local-only answer, edited after the fact (Sprint 30 Track A).
        /// A connect offers this question once; this is where the answer lives
        /// afterwards, and where it can be taken back.
        /// </summary>
        private void RadioProfileSmartLinkIntentCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_suppressRadioProfileEvents) return;
            string what = RadioProfileSmartLinkIntentCombo.SelectedIndex switch
            {
                (int)SmartLinkIntents.LocalOnly =>
                    Lexicon.Get("settings.profile.smartlink_local_only"),
                (int)SmartLinkIntents.WantsSmartLink =>
                    Lexicon.Get("settings.profile.smartlink_wants"),
                _ => Lexicon.Get("settings.profile.smartlink_unanswered"),
            };
            ScreenReaderOutput.Speak(
                what + " " + Lexicon.Get("settings.profile.press_apply_or_ok"),
                VerbosityLevel.Terse, interrupt: true);
        }

        /// <summary>
        /// Whose radio this is (Sprint 31 Track S, #94). The standing surface
        /// for an answer that is otherwise only asked at the moment an action
        /// needs it — and, just as importantly, the place to take it back.
        ///
        /// <para>No cascade, no confirmation, no warning about marking a radio
        /// that is not yours. Ownership is a declaration of intent rather than
        /// a security control; challenging the operator here would be the app
        /// pretending to verify something it cannot see, and would tax the
        /// honest answer to inconvenience a dishonest one for about two
        /// seconds.</para>
        /// </summary>
        private void RadioProfileOwnershipCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_suppressRadioProfileEvents) return;
            string what = RadioProfileOwnershipCombo.SelectedIndex switch
            {
                (int)RadioOwnership.Mine =>
                    Lexicon.Get("settings.profile.ownership_mine"),
                (int)RadioOwnership.SomeoneElses =>
                    Lexicon.Get("settings.profile.ownership_someone_elses"),
                _ =>
                    Lexicon.Get("settings.profile.ownership_unanswered"),
            };
            ScreenReaderOutput.Speak(
                what + " " + Lexicon.Get("settings.profile.press_apply_or_ok"),
                VerbosityLevel.Terse, interrupt: true);
        }

        /// <summary>
        /// The no-physical-access cascade (Track C, 2026-08-16). Checking the
        /// box offers the consequential settings a truly unreachable radio
        /// needs — enumerated by name and value, never a bare yes/no, because
        /// "yes" to an unnamed set is not informed consent and teaches nothing.
        /// Unchecking asks again and reverses only the settings still in their
        /// bundle state, so a hand-tuned value is never silently clobbered.
        /// The teaching prompt is globally suppressible (versioned key); the
        /// receipt afterwards is an OK-only dialog and always fires — a spoken
        /// message is ephemeral, never reaches braille, and can be cut off,
        /// and suppressing a receipt would be a silent change.
        /// </summary>
        private void RadioProfileNoPhysicalAccess_Click(object sender, RoutedEventArgs e)
        {
            if (_suppressRadioProfileEvents) return;
            // The cascade judges the radio being edited (#1161 repair round 5, item 11).
            ShowTypedTargetsCascadeSettings();
            _currentProfileNoPhysTouched = true;
            RadioProfileNoPhysicalAccessHint.Text =
                Lexicon.Get("settings.profile.no_physical_access_hint_pending");

            bool nowChecked = RadioProfileNoPhysicalAccessCheck.IsChecked == true;
            if (nowChecked)
                RunNoPhysicalAccessCascadeOn();
            else
                RunNoPhysicalAccessCascadeOff();
        }

        /// <summary>
        /// While a serial is typed, the three settings the no-physical-access cascade
        /// reads and sets (REM ON at connect and the two remote-admin waivers) are shown
        /// as the TYPED radio's, unless the operator changed one since the typing began
        /// (#1161 repair round 5, item 11). Until then the cascade read the loaded
        /// radio's controls, so with A set up for remote operation and B typed it said
        /// the safeguards were already in place and offered B nothing. Each one shown
        /// becomes its baseline too, so a value the cascade then sets reads as the
        /// operator's choice for B.
        /// </summary>
        private void ShowTypedTargetsCascadeSettings()
        {
            if (_typedProfileRadioId is not string typed || _profileEditAtTyping is not RadioProfileEdit atTyping) return;
            var own = _pendingProfileEdits.TryGetValue(typed, out var stashed)
                ? stashed : ProfileEditFromConfig(typed, RadioConfig.LoadForRadio(typed));
            var screen = ProfileEditFromScreen();
            AlignCascadeSettingsWithTarget(screen, atTyping, own);
            bool was = _suppressRadioProfileEvents;
            _suppressRadioProfileEvents = true;
            try
            {
                RadioProfileRemOnCombo.SelectedIndex = (int)screen.RemOn;
                RadioProfileAllowRemotePortCheck.IsChecked = screen.AllowRemotePort;
                RadioProfileAllowRemoteFirmwareCheck.IsChecked = screen.AllowRemoteFirmware;
            }
            finally { _suppressRadioProfileEvents = was; }
        }

        /// <summary>The cascade's three settings on <paramref name="screen"/>, each not
        /// changed since the typing began, set to the typed radio's own, and the
        /// baseline with them (#1161 repair round 5, item 11).</summary>
        private static void AlignCascadeSettingsWithTarget(RadioProfileEdit screen, RadioProfileEdit atTyping, RadioProfileEdit own)
        {
            if (screen.RemOn == atTyping.RemOn) screen.RemOn = atTyping.RemOn = own.RemOn;
            if (screen.AllowRemotePort == atTyping.AllowRemotePort) screen.AllowRemotePort = atTyping.AllowRemotePort = own.AllowRemotePort;
            if (screen.AllowRemoteFirmware == atTyping.AllowRemoteFirmware)
                screen.AllowRemoteFirmware = atTyping.AllowRemoteFirmware = own.AllowRemoteFirmware;
        }

        private void RunNoPhysicalAccessCascadeOn()
        {
            bool needRemOn = RadioProfileRemOnCombo.SelectedIndex != (int)RemOnOnConnectModes.TurnOn;
            bool needPort = RadioProfileAllowRemotePortCheck.IsChecked != true;
            bool needFw = RadioProfileAllowRemoteFirmwareCheck.IsChecked != true;

            if (!needRemOn && !needPort && !needFw)
            {
                string done = Lexicon.Get("settings.profile.cascade_on_already_set");
                RadioProfileStatusText.Text = done;
                ScreenReaderOutput.Speak(done, VerbosityLevel.Terse, interrupt: true);
                return;
            }

            var warnings = new List<string>();
            if (needRemOn)
                warnings.Add(Lexicon.Get("settings.profile.cascade_on_warning_rem_on"));
            if (needPort)
                warnings.Add(Lexicon.Get("settings.profile.cascade_on_warning_port"));
            if (needFw)
                warnings.Add(Lexicon.Get("settings.profile.cascade_on_warning_firmware"));

            bool proceed;
            if (AdvisorySuppression.IsSuppressed(NoPhysicalAccessCascadeKey))
            {
                proceed = true;
            }
            else
            {
                var confirm = new ConfirmActionDialog(
                    Lexicon.Get("settings.profile.cascade_on_confirm_title"),
                    Lexicon.Get("settings.profile.cascade_on_confirm_body"),
                    warnings,
                    question: Lexicon.Get("settings.profile.cascade_on_confirm_question"),
                    yesLabel: Lexicon.Get("settings.profile.cascade_on_confirm_yes"),
                    noLabel: Lexicon.Get("settings.profile.cascade_on_confirm_no"),
                    suppressKey: NoPhysicalAccessCascadeKey)
                {
                    Owner = this,
                };
                proceed = confirm.ShowDialog() == true;
            }

            if (!proceed)
            {
                string kept = Lexicon.Get("settings.profile.cascade_on_declined");
                RadioProfileStatusText.Text = kept;
                ScreenReaderOutput.Speak(kept, VerbosityLevel.Terse, interrupt: true);
                return;
            }

            var changed = new List<string>();
            _suppressRadioProfileEvents = true;
            try
            {
                if (needRemOn)
                {
                    RadioProfileRemOnCombo.SelectedIndex = (int)RemOnOnConnectModes.TurnOn;
                    changed.Add(Lexicon.Get("settings.profile.cascade_on_changed_rem_on"));
                }
                if (needPort)
                {
                    RadioProfileAllowRemotePortCheck.IsChecked = true;
                    changed.Add(Lexicon.Get("settings.profile.cascade_on_changed_port"));
                }
                if (needFw)
                {
                    RadioProfileAllowRemoteFirmwareCheck.IsChecked = true;
                    changed.Add(Lexicon.Get("settings.profile.cascade_on_changed_firmware"));
                }
            }
            finally
            {
                _suppressRadioProfileEvents = false;
            }

            // The receipt: a real dialog object in the tree — re-readable,
            // braille-reachable, acknowledged. Fires per radio, every time,
            // even when the teaching above was suppressed.
            AdvisoryDialog.Show(
                Lexicon.Get("settings.profile.cascade_on_receipt_title"),
                Lexicon.Get("settings.profile.cascade_on_receipt_lead")
                + string.Join("\n", changed)
                + Lexicon.Get("settings.profile.cascade_on_receipt_tail"));

            RadioProfileStatusText.Text =
                Lexicon.Get("settings.profile.cascade_on_status_lead")
                + string.Join(" ", changed)
                + Lexicon.Get("settings.profile.cascade_status_tail");
        }

        private void RunNoPhysicalAccessCascadeOff()
        {
            bool revRemOn = RadioProfileRemOnCombo.SelectedIndex == (int)RemOnOnConnectModes.TurnOn;
            bool revPort = RadioProfileAllowRemotePortCheck.IsChecked == true;
            bool revFw = RadioProfileAllowRemoteFirmwareCheck.IsChecked == true;

            if (!revRemOn && !revPort && !revFw)
            {
                string done = Lexicon.Get("settings.profile.cascade_off_nothing_to_undo");
                RadioProfileStatusText.Text = done;
                ScreenReaderOutput.Speak(done, VerbosityLevel.Terse, interrupt: true);
                return;
            }

            var warnings = new List<string>();
            if (revRemOn)
                warnings.Add(Lexicon.Get("settings.profile.cascade_off_warning_rem_on"));
            if (revPort)
                warnings.Add(Lexicon.Get("settings.profile.cascade_off_warning_port"));
            if (revFw)
                warnings.Add(Lexicon.Get("settings.profile.cascade_off_warning_firmware"));

            bool proceed;
            if (AdvisorySuppression.IsSuppressed(NoPhysicalAccessCascadeKey))
            {
                proceed = true;
            }
            else
            {
                var confirm = new ConfirmActionDialog(
                    Lexicon.Get("settings.profile.cascade_off_confirm_title"),
                    Lexicon.Get("settings.profile.cascade_off_confirm_body"),
                    warnings,
                    question: Lexicon.Get("settings.profile.cascade_off_confirm_question"),
                    yesLabel: Lexicon.Get("settings.profile.cascade_off_confirm_yes"),
                    noLabel: Lexicon.Get("settings.profile.cascade_off_confirm_no"),
                    suppressKey: NoPhysicalAccessCascadeKey)
                {
                    Owner = this,
                };
                proceed = confirm.ShowDialog() == true;
            }

            if (!proceed)
            {
                string kept = Lexicon.Get("settings.profile.cascade_off_declined");
                RadioProfileStatusText.Text = kept;
                ScreenReaderOutput.Speak(kept, VerbosityLevel.Terse, interrupt: true);
                return;
            }

            var changed = new List<string>();
            _suppressRadioProfileEvents = true;
            try
            {
                if (revRemOn)
                {
                    RadioProfileRemOnCombo.SelectedIndex = (int)RemOnOnConnectModes.LeaveAlone;
                    changed.Add(Lexicon.Get("settings.profile.cascade_off_changed_rem_on"));
                }
                if (revPort)
                {
                    RadioProfileAllowRemotePortCheck.IsChecked = false;
                    changed.Add(Lexicon.Get("settings.profile.cascade_off_warning_port"));
                }
                if (revFw)
                {
                    RadioProfileAllowRemoteFirmwareCheck.IsChecked = false;
                    changed.Add(Lexicon.Get("settings.profile.cascade_off_warning_firmware"));
                }
            }
            finally
            {
                _suppressRadioProfileEvents = false;
            }

            AdvisoryDialog.Show(
                Lexicon.Get("settings.profile.cascade_off_receipt_title"),
                Lexicon.Get("settings.profile.cascade_off_receipt_lead")
                + string.Join("\n", changed)
                + Lexicon.Get("settings.profile.cascade_off_receipt_tail"));

            RadioProfileStatusText.Text =
                Lexicon.Get("settings.profile.cascade_off_status_lead")
                + string.Join(" ", changed)
                + Lexicon.Get("settings.profile.cascade_status_tail");
        }

        /// <summary>
        /// True when the live connection is to the radio the picker is showing —
        /// the condition under which radio-side items (the nickname) can be
        /// pushed to the radio itself rather than just stored locally.
        /// </summary>
        private bool IsConnectedTo(string radioId) =>
            _rig != null && _rig.IsConnected && _rig.SelectedRadioSerial == radioId;

        /// <summary>
        /// The radio id currently named by the picker: the selected known item,
        /// or whatever the user typed (an editable combo lets a serial be
        /// entered for a radio that has never connected from this machine).
        /// </summary>
        private string? CurrentPickerRadioId()
        {
            if (RadioProfilePicker.SelectedItem is RadioProfileItem item) return item.Id;

            var text = RadioProfilePicker.Text?.Trim();
            if (string.IsNullOrEmpty(text)) return null;

            var match = (RadioProfilePicker.ItemsSource as IEnumerable<RadioProfileItem>)
                ?.FirstOrDefault(i => i.Display == text || i.Id == text);
            return match?.Id ?? text;
        }

        /// <summary>
        /// Commit every pending radio-profile edit (Track C: the save half of
        /// the radio-name bug — Track A owns the display half in PaintRoster).
        /// Called from the dialog's OK and Apply paths. Returns false on a
        /// validation error, after navigating focus to the offending field.
        /// Change notes land in <paramref name="queued"/> for things that wait
        /// for a connection and <paramref name="applied"/> for things done now.
        /// </summary>
        /// <summary>
        /// The tab's edits stashed (the typed radio's included) and every stashed
        /// radio's port and 60 m figures checked, focusing and saying the first bad
        /// one. Nothing is saved. Run before anything in the dialog is saved or made
        /// live (#1161 repair round 2), and again by the commit.
        /// </summary>
        private bool ValidateRadioProfileEdits()
        {
            // The editable picker lets a serial be typed for a radio that has
            // never connected from this machine. When the typed id differs
            // from the radio the controls were loaded for, the on-screen
            // values describe the TYPED radio — the same reading the
            // pre-Track-C Save button gave that flow.
            var typedId = CurrentPickerRadioId();
            if (!string.IsNullOrEmpty(typedId)
                && !string.Equals(typedId, _currentProfileRadioId, StringComparison.OrdinalIgnoreCase))
            {
                StashProfileEditFor(typedId);
            }
            else
            {
                StashCurrentProfileEdit();
            }

            // Validation pass first, so nothing is half-committed when one
            // radio's port is bad.
            foreach (var (radioId, edit) in _pendingProfileEdits)
            {
                if (!string.IsNullOrEmpty(edit.PunchPortText)
                    && (!int.TryParse(edit.PunchPortText, out int p) || p < 1024 || p > 65535))
                {
                    SelectTabByHeader("Per-radio settings");
                    // The refused radio in the picker and its boxes, listed or not,
                    // before the focus goes (#1161 repair round 4, item 11).
                    if (!string.Equals(_currentProfileRadioId, radioId, StringComparison.OrdinalIgnoreCase) || _typedProfileRadioId != null)
                        ShowProfileRadio(radioId);
                    RadioProfileStatusText.Text =
                        Lexicon.Get("settings.profile.punch_port_invalid",
                            ("disp", RadioProfilePickerModel.LabelFor(RadioConfig.LoadForRadio(radioId))));
                    ScreenReaderOutput.Speak(Lexicon.Get("settings.profile.punch_port_invalid_spoken"),
                        VerbosityLevel.Terse, interrupt: true);
                    RadioProfilePunchPortBox.Focus();
                    return false;
                }
                if (!SixtyMeterFiguresValid(radioId, edit)) return false;   // #1161
            }
            return true;
        }

        private bool CommitRadioProfiles(List<string> queued, List<string> applied, List<string> failed)
        {
            if (!ValidateRadioProfileEdits()) return false;
            if (_pendingProfileEdits.Count == 0) return true;

            bool anySaved = false;
            bool anyPcAudioSaved = false;   // #694
            var tabNotes = new List<string>();
            foreach (var (radioId, edit) in _pendingProfileEdits.ToList())
            {
                var cfg = RadioConfig.LoadForRadio(radioId);
                var before = (
                    cfg.ConnectionPreference, cfg.FixedHolePunchPort,
                    cfg.AllowRemotePortChanges, cfg.AllowRemoteFirmwareUpdates,
                    cfg.NoPhysicalAccess, cfg.NoPhysicalAccessDecided,
                    cfg.SmartLinkIntent, cfg.Ownership, cfg.ChangeNothingOnThisRadio,
                    cfg.SmeterInDbm, cfg.RemOnOnConnect, cfg.UserNickname, cfg.Nickname,
                    cfg.SixtyMeterChannelCapWatts, cfg.SixtyMeterSegmentCapWatts);
                bool connected = IsConnectedTo(radioId);
                string disp = RadioProfilePickerModel.LabelFor(cfg);
                var notesQueued = new List<string>();
                var notesApplied = new List<string>();
                bool changed = false;

                // The validation pass above already rejected anything that is
                // not blank or a number in 1024-65535, so this parse cannot
                // fail in practice. That guarantee lives in another method
                // though, and 0 here would silently mean "no fixed port" — so
                // if it ever DOES fail, say so rather than quietly writing a
                // port the operator never chose.
                int punchPort = 0;
                if (!string.IsNullOrEmpty(edit.PunchPortText)
                    && !int.TryParse(edit.PunchPortText, out punchPort))
                {
                    Tracing.TraceLine(
                        $"RadioProfile: hole-punch port '{edit.PunchPortText}' reached the "
                        + "commit step unparseable — the validation pass should have caught "
                        + "this. Writing 0 (no fixed port).",
                        System.Diagnostics.TraceLevel.Error);
                }

                if (cfg.ConnectionPreference != edit.Preference || cfg.FixedHolePunchPort != punchPort)
                {
                    cfg.ConnectionPreference = edit.Preference;
                    cfg.FixedHolePunchPort = punchPort;
                    changed = true;
                    notesQueued.Add(Lexicon.Get("settings.profile.saved_connection_settings",
                        ("disp", disp)));
                    // The tiers work (the plan's section 2): a choice the radio's
                    // known owning SmartLink account would refuse is said now,
                    // not first at the next connect. Only when the owner is known.
                    string? refusal = FlexBase.TierRefusalWarningFor(radioId, edit.Preference, disp);
                    if (refusal != null) notesQueued.Add(refusal);
                }

                if (cfg.AllowRemotePortChanges != edit.AllowRemotePort)
                {
                    cfg.AllowRemotePortChanges = edit.AllowRemotePort;
                    changed = true;
                    notesApplied.Add(Lexicon.Get("settings.profile.saved_remote_port",
                        ("disp", disp),
                        ("state", edit.AllowRemotePort
                            ? Lexicon.Get("settings.profile.word_allowed")
                            : Lexicon.Get("settings.profile.word_not_allowed"))));
                }
                if (cfg.AllowRemoteFirmwareUpdates != edit.AllowRemoteFirmware)
                {
                    cfg.AllowRemoteFirmwareUpdates = edit.AllowRemoteFirmware;
                    changed = true;
                    notesApplied.Add(Lexicon.Get("settings.profile.saved_remote_firmware",
                        ("disp", disp),
                        ("state", edit.AllowRemoteFirmware
                            ? Lexicon.Get("settings.profile.word_allowed")
                            : Lexicon.Get("settings.profile.word_not_allowed"))));
                }

                // The no-physical-access flag becomes a decision only when the
                // operator touched it (or had decided before) — a pre-populated
                // guess that was never confirmed stays a guess.
                if ((edit.NoPhysicalAccessTouched || cfg.NoPhysicalAccessDecided)
                    && (cfg.NoPhysicalAccess != edit.NoPhysicalAccess || !cfg.NoPhysicalAccessDecided))
                {
                    cfg.NoPhysicalAccess = edit.NoPhysicalAccess;
                    cfg.NoPhysicalAccessDecided = true;
                    changed = true;
                    notesApplied.Add(edit.NoPhysicalAccess
                        ? Lexicon.Get("settings.profile.saved_no_physical_access", ("disp", disp))
                        : Lexicon.Get("settings.profile.saved_reachable_in_person", ("disp", disp)));
                }

                if (cfg.SmartLinkIntent != edit.SmartLinkIntent)
                {
                    cfg.SmartLinkIntent = edit.SmartLinkIntent;
                    changed = true;
                    notesApplied.Add(edit.SmartLinkIntent switch
                    {
                        SmartLinkIntents.LocalOnly =>
                            Lexicon.Get("settings.profile.saved_smartlink_local_only", ("disp", disp)),
                        SmartLinkIntents.WantsSmartLink =>
                            Lexicon.Get("settings.profile.saved_smartlink_wants", ("disp", disp)),
                        _ => Lexicon.Get("settings.profile.saved_smartlink_unanswered", ("disp", disp)),
                    });
                }

                if (cfg.Ownership != edit.Ownership)
                {
                    cfg.Ownership = edit.Ownership;
                    changed = true;
                    notesApplied.Add(edit.Ownership switch
                    {
                        RadioOwnership.Mine =>
                            Lexicon.Get("settings.profile.saved_owned_mine", ("disp", disp)),
                        RadioOwnership.SomeoneElses =>
                            Lexicon.Get("settings.profile.saved_owned_someone_elses", ("disp", disp)),
                        _ =>
                            Lexicon.Get("settings.profile.saved_owned_unanswered", ("disp", disp)),
                    });
                }

                // The change-nothing hold (#403). Applies NOW when this is the
                // radio in front of you — the rig caches the flag for its
                // writers, and a hold that waited for the next connect would
                // miss the session it was armed for.
                if (cfg.ChangeNothingOnThisRadio != edit.ChangeNothing)
                {
                    cfg.ChangeNothingOnThisRadio = edit.ChangeNothing;
                    changed = true;
                    if (connected) _rig!.SetChangeNothingActive(edit.ChangeNothing);
                    notesApplied.Add(Lexicon.Get(edit.ChangeNothing
                        ? "settings.profile.saved_change_nothing_on"
                        : "settings.profile.saved_change_nothing_off",
                        ("disp", disp)));
                }

                // S-meter unit (#337). Applies NOW when this is the radio in
                // front of you — assigning the rig's property is what writes
                // the same per-radio field, so the two cannot disagree — and
                // is simply stored for a radio you are not on. Either way the
                // next connect to that radio reads it back.
                if (cfg.SmeterInDbm != edit.SmeterInDbm)
                {
                    cfg.SmeterInDbm = edit.SmeterInDbm;
                    changed = true;
                    if (connected) _rig!.SmeterInDBM = edit.SmeterInDbm;
                    notesApplied.Add(Lexicon.Get("settings.profile.saved_smeter_units",
                        ("disp", disp),
                        ("units", edit.SmeterInDbm
                            ? Lexicon.Get("settings.profile.smeter_unit_dbm")
                            : Lexicon.Get("settings.profile.smeter_unit_s_units"))));
                }

                // The 60 m power figures (#1161; see SettingsDialog.PowerCaps.cs).
                bool figuresChanged = CommitSixtyMeterFigures(cfg, edit, connected, disp, notesQueued, notesApplied);
                if (figuresChanged) changed = true;

                // PC audio at the next connect (#694; see SettingsDialog.PcAudio.cs):
                // always waiting, for the connected radio too, and applied below to
                // the fresh copy inside the lock, never copied from this read.
                bool pcAudioChanged = PcAudioCommitPending(radioId, edit, disp, notesQueued);
                if (pcAudioChanged) changed = true;

                if (cfg.RemOnOnConnect != edit.RemOn)
                {
                    cfg.RemOnOnConnect = edit.RemOn;
                    changed = true;
                    if (edit.RemOn == RemOnOnConnectModes.LeaveAlone)
                    {
                        notesApplied.Add(Lexicon.Get("settings.profile.saved_rem_on_leave_alone",
                            ("disp", disp)));
                    }
                    else
                    {
                        bool wantOn = edit.RemOn == RemOnOnConnectModes.TurnOn;
                        if (connected && _rig!.ChangeNothingActive)
                        {
                            // The hold refuses the write (and the rig says so
                            // by name). The intent is still SAVED — it applies
                            // once the hold is lifted — and the note must say
                            // that, not claim a change that did not happen.
                            notesQueued.Add(Lexicon.Get("settings.profile.saved_rem_on_held",
                                ("disp", disp),
                                ("state", wantOn
                                    ? Lexicon.Get("settings.profile.word_on")
                                    : Lexicon.Get("settings.profile.word_off"))));
                        }
                        else if (connected)
                        {
                            // The radio is right here — a queued intent that can
                            // apply now, applies now, and keeps applying at each
                            // future connect.
                            _rig!.RemoteOnEnabled = wantOn;
                            notesApplied.Add(Lexicon.Get("settings.profile.saved_rem_on_applied_now",
                                ("disp", disp),
                                ("state", wantOn
                                    ? Lexicon.Get("settings.profile.word_on")
                                    : Lexicon.Get("settings.profile.word_off"))));
                        }
                        else
                        {
                            notesQueued.Add(Lexicon.Get("settings.profile.saved_rem_on_queued",
                                ("disp", disp),
                                ("state", wantOn
                                    ? Lexicon.Get("settings.profile.word_on")
                                    : Lexicon.Get("settings.profile.word_off")))
                                + (wantOn
                                    ? Lexicon.Get("settings.profile.saved_rem_on_queued_relay_note")
                                    : ""));
                        }
                    }
                }

                // Nickname: dirty means the USER changed the box, not that the
                // stored mirror disagrees with the radio's live name. An emptied
                // box deliberately does NOT blank the name — a radio with no
                // name shows as "Unknown" everywhere, and an accidental clear is
                // far more likely than a wish for that.
                bool nicknameDirty = edit.NicknameText != edit.LoadedNickname;
                if (nicknameDirty && edit.NicknameText.Length == 0 && !string.IsNullOrEmpty(cfg.DisplayName))
                {
                    notesApplied.Add(Lexicon.Get("settings.profile.name_box_empty_kept",
                        ("disp", disp), ("displayName", cfg.DisplayName)));
                    if (string.Equals(_currentProfileRadioId, radioId, StringComparison.OrdinalIgnoreCase))
                        RadioProfileNicknameBox.Text = cfg.DisplayName;
                }
                else if (nicknameDirty && edit.NicknameText.Length > 0)
                {
                    if (connected && _rig!.ChangeNothingActive)
                    {
                        // Don't even ask the rig — its refusal would speak over
                        // the commit receipt for a question this note answers
                        // better: the LIST name (app-side) still changes, the
                        // radio's own name stands, and the reason has a name.
                        notesApplied.Add(Lexicon.Get("settings.profile.rename_held",
                            ("disp", disp), ("newName", edit.NicknameText)));
                    }
                    else if (connected)
                    {
                        if (_rig!.RenameRadio(edit.NicknameText))
                            notesApplied.Add(Lexicon.Get("settings.radio.name.renamed",
                                ("newName", edit.NicknameText)));
                        else
                            notesApplied.Add(
                                Lexicon.Get("settings.profile.rename_failed_locally_updated",
                                    ("disp", disp)));
                    }
                    else
                    {
                        notesQueued.Add(Lexicon.Get("settings.profile.rename_queued",
                            ("disp", disp), ("newName", edit.NicknameText)));
                    }
                    // The typed name is a CHOICE. It survives sightings — the
                    // observation field (Nickname) keeps tracking what the
                    // radio broadcasts, and display prefers the choice.
                    cfg.UserNickname = edit.NicknameText;
                    changed = true;
                }
                else if (connected && !string.IsNullOrEmpty(_rig!.RadioNickname)
                         && cfg.Nickname != _rig.RadioNickname)
                {
                    // Silent mirror refresh: the radio's live name is the truth
                    // about what it BROADCASTS; keeping the stored observation
                    // current is bookkeeping, not a user action, so it gets no
                    // note. Safe to do silently only because UserNickname holds
                    // the operator's choice separately — under a single-field
                    // model this line would quietly destroy a chosen name.
                    cfg.Nickname = _rig.RadioNickname;
                    changed = true;
                }

                if (!changed) continue;

                // All radio/UI actions above have completed. The locked
                // callback below only copies fields this commit changed.
                if (RadioConfig.Update(radioId, fresh => {
                    if (before.ConnectionPreference != cfg.ConnectionPreference) fresh.ConnectionPreference = cfg.ConnectionPreference;
                    if (before.FixedHolePunchPort != cfg.FixedHolePunchPort) fresh.FixedHolePunchPort = cfg.FixedHolePunchPort;
                    if (before.AllowRemotePortChanges != cfg.AllowRemotePortChanges) fresh.AllowRemotePortChanges = cfg.AllowRemotePortChanges;
                    if (before.AllowRemoteFirmwareUpdates != cfg.AllowRemoteFirmwareUpdates) fresh.AllowRemoteFirmwareUpdates = cfg.AllowRemoteFirmwareUpdates;
                    if (before.NoPhysicalAccess != cfg.NoPhysicalAccess) fresh.NoPhysicalAccess = cfg.NoPhysicalAccess;
                    if (before.NoPhysicalAccessDecided != cfg.NoPhysicalAccessDecided) fresh.NoPhysicalAccessDecided = cfg.NoPhysicalAccessDecided;
                    if (before.SmartLinkIntent != cfg.SmartLinkIntent) fresh.SmartLinkIntent = cfg.SmartLinkIntent;
                    if (before.Ownership != cfg.Ownership) fresh.Ownership = cfg.Ownership;
                    if (before.ChangeNothingOnThisRadio != cfg.ChangeNothingOnThisRadio) fresh.ChangeNothingOnThisRadio = cfg.ChangeNothingOnThisRadio;
                    if (before.SmeterInDbm != cfg.SmeterInDbm) fresh.SmeterInDbm = cfg.SmeterInDbm;
                    if (before.RemOnOnConnect != cfg.RemOnOnConnect) fresh.RemOnOnConnect = cfg.RemOnOnConnect;
                    if (before.UserNickname != cfg.UserNickname) fresh.UserNickname = cfg.UserNickname;
                    if (before.Nickname != cfg.Nickname) fresh.Nickname = cfg.Nickname;
                    if (before.SixtyMeterChannelCapWatts != cfg.SixtyMeterChannelCapWatts) fresh.SixtyMeterChannelCapWatts = cfg.SixtyMeterChannelCapWatts;
                    if (before.SixtyMeterSegmentCapWatts != cfg.SixtyMeterSegmentCapWatts) fresh.SixtyMeterSegmentCapWatts = cfg.SixtyMeterSegmentCapWatts;
                    if (pcAudioChanged) PcAudioConnectChoice.ApplyTo(fresh, edit.PcAudio);
                }))
                {
                    anySaved = true;
                    if (pcAudioChanged)
                    {
                        _pcAudioEdits.Saved(radioId, edit.PcAudio);
                        anyPcAudioSaved = true;
                    }
                    // The connected radio's holds look again for a figure only once
                    // it is on disk (#1161 repair round 3, item 9).
                    if (figuresChanged && connected) _holdsLedger?.FiguresSavedForConnected();
                    queued.AddRange(notesQueued);
                    applied.AddRange(notesApplied);
                    tabNotes.AddRange(notesApplied);
                    tabNotes.AddRange(notesQueued);
                }
                else
                {
                    string failNote = Lexicon.Get("settings.profile.save_failed", ("disp", disp));
                    failed.Add(failNote);   // #1088: not done
                    tabNotes.Add(failNote);
                    if (pcAudioChanged) _pcAudioEdits.SaveFailed(radioId, edit.PcAudio);   // #694: stays pending
                }
            }

            // The radio being edited stays the one shown, and the typed edit ends
            // (#1161 repair round 4, item 8): the picker was repopulated and the
            // loaded radio reloaded while a typed serial stayed the edit target, so
            // the next stash put the loaded radio's controls under the typed one.
            string? keep = TypedSerialFigures.StashOwner(_currentProfileRadioId, _typedProfileRadioId);
            _pendingProfileEdits.Clear();
            KeepUnsavedPcAudioPending();   // #694: a PC audio choice that did not save stays pending

            if (anySaved)
            {
                // Refresh the picker (a typed-in radio just became a known one,
                // nicknames may have changed) without losing the radio being
                // edited or re-announcing it.
                _suppressRadioProfileEvents = true;
                try
                {
                    PopulateRadioProfilePicker();
                }
                finally
                {
                    _suppressRadioProfileEvents = false;
                }
                ShowProfileRadio(keep ?? (RadioProfilePicker.SelectedItem as RadioProfileItem)?.Id);
            }
            else if (_typedProfileRadioId != null)
            {
                ShowProfileRadio(keep);
            }

            // The Audio tab may be the one showing, since Apply keeps the dialog open
            // (#694 repair round 1, repair 1): its PC audio combo and status line are
            // repainted now, from the file once PC audio was saved, so the next choice
            // made there is saved too and nothing pending is still said.
            RefreshPcAudioOnAudioTab(reload: anyPcAudioSaved);

            // The tab's own status line carries the re-readable record while
            // the dialog stays open (Apply-and-stay); the OK path additionally
            // gets the receipt dialog for anything still waiting.
            if (tabNotes.Count > 0)
                RadioProfileStatusText.Text = string.Join(" ", tabNotes);

            return true;
        }
    }
}
