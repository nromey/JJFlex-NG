using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Radios;

namespace JJFlexWpf.Dialogs
{
    /// <summary>
    /// PC audio set for a radio with or without a radio connected (#694, ruled J40
    /// by Noel 2026-11-07: per-radio settings changed with no radio connected are
    /// edited through Per-radio settings' radio picker and kept for the radio the
    /// operator chooses; the app never guesses the radio). Design:
    /// planning/design/pc-audio-while-disconnected-694.md, approved by Noel
    /// 2026-11-19. Every word is a DRAFT Lexicon key.
    /// </summary>
    /// <remarks>
    /// <para><b>Per-radio settings.</b> One combo, "PC audio when (radio) connects",
    /// whose items each set the whole stored state (<see cref="PcAudioConnectChoice"/>).
    /// Its pending choice is a field of the tab's edit record,
    /// <see cref="RadioProfileEdit.PcAudio"/>, so it follows a typed serial through
    /// the tab's existing stash, merge and settle like every other per-radio control
    /// (junk box batch 34 lane B); there is no second typed-serial route. The combo
    /// is built and named for the radio the controls show, in
    /// <see cref="ShowProfileEditOnScreen"/>: the loaded radio, then a typed serial
    /// once it settles, then the loaded radio again when the typed serial is left.
    /// What a choice is compared with is <see cref="_pcAudioEdits"/>'s, not the file,
    /// because the Audio tab saves the same fields at once.</para>
    /// <para>Saved on OK or Apply, always as a change that waits for the next connect,
    /// for the connected radio too: OK does not touch the live stream.</para>
    /// </remarks>
    public partial class SettingsDialog
    {
        /// <summary>What each radio's PC audio was loaded as, and the Audio tab's later edits.</summary>
        private readonly PcAudioChoiceEdits _pcAudioEdits = new();

        /// <summary>The radio the PC audio combo is built and named for; null for none.</summary>
        private string? _pcAudioComboRadioId;

        /// <summary>The section's static words, from the Lexicon.</summary>
        private void InitializePcAudioSettings()
        {
            string group = Lexicon.Get("settings.profile.pc_audio_group");
            RadioProfilePcAudioGroup.Header = group;
            AutomationProperties.SetName(RadioProfilePcAudioGroup, group);
            RadioProfilePcAudioLabel.Text = Lexicon.Get("settings.profile.pc_audio_label");
            JJFlexHelp.SetText(RadioProfilePcAudioCombo, Lexicon.Get("settings.profile.pc_audio_combo_help"));
            RadioProfilePcAudioNote.Text = Lexicon.Get("settings.profile.pc_audio_unreadable_note");
            // The unreadable line explains the combo, so it is read with the combo's
            // Ctrl+F1 rather than standing in the tab order (#211).
            JJFlexHelp.SetNoteFor(RadioProfilePcAudioNote, RadioProfilePcAudioCombo);
            ShowPcAudioOnScreen(null, PcAudioConnectOutcome.NotChosenYet);
            InitializeAudioTabPcAudioButton();
        }

        /// <summary>
        /// Build the PC audio combo for <paramref name="cfg"/>'s radio, or for none,
        /// with <paramref name="shown"/> selected, and name it for that radio. Not
        /// announced. The one writer of the combo.
        /// </summary>
        private void ShowPcAudioOnScreen(RadioConfig? cfg, PcAudioConnectOutcome shown)
        {
            if (RadioProfilePcAudioCombo == null) return;
            string? id = string.IsNullOrEmpty(cfg?.RadioId) ? null : cfg!.RadioId;
            // Every radio the combo is bound to has a baseline, or nothing chosen
            // for it could ever be saved.
            if (id != null && _pcAudioEdits.Loaded(id) == null) _pcAudioEdits.Read(id, cfg!);

            bool was = _suppressRadioProfileEvents;
            _suppressRadioProfileEvents = true;
            try
            {
                _pcAudioComboRadioId = id;
                var items = id == null
                    ? new System.Collections.Generic.List<ComboBoxItem>()
                    : _pcAudioEdits.Offered(id)
                        .Select(o => new ComboBoxItem { Content = PcAudioChoiceEdits.ItemLabel(o), Tag = o })
                        .ToList();
                RadioProfilePcAudioCombo.ItemsSource = items;
                if (id != null)
                {
                    var select = _pcAudioEdits.Displayed(id, shown);
                    RadioProfilePcAudioCombo.SelectedItem = items.FirstOrDefault(i => (PcAudioConnectOutcome)i.Tag == select);
                }
                AutomationProperties.SetName(RadioProfilePcAudioCombo,
                    PcAudioChoiceEdits.ComboName(id == null ? null : RadioProfilePickerModel.SpokenNameFor(cfg!)));
                RadioProfilePcAudioNote.Visibility = id != null && _pcAudioEdits.Unreadable(id)
                    ? Visibility.Visible : Visibility.Collapsed;
            }
            finally { _suppressRadioProfileEvents = was; }
        }

        /// <summary>The PC audio choice on screen; Not chosen yet when the combo is for no radio.</summary>
        private PcAudioConnectOutcome PcAudioOnScreen() =>
            (RadioProfilePcAudioCombo?.SelectedItem as ComboBoxItem)?.Tag is PcAudioConnectOutcome o
                ? o : PcAudioConnectOutcome.NotChosenYet;

        /// <summary>
        /// The radio summary's PC audio clause for <paramref name="radioId"/>, from the
        /// choice on screen, so a choice not saved yet is said as one; the frozen
        /// summary key itself is unchanged.
        /// </summary>
        private string PcAudioSummaryClause(string radioId) =>
            _pcAudioEdits.SummaryClause(radioId, PcAudioOnScreen());

        /// <summary>
        /// The commit's PC audio part for one radio, before its locked update: true
        /// when the stashed choice is a change to save, with its waiting note queued.
        /// A choice kept from an earlier failed save is spent here and decided afresh.
        /// </summary>
        private bool PcAudioCommitPending(string radioId, RadioProfileEdit edit, string disp,
            System.Collections.Generic.List<string> notesQueued)
        {
            _pcAudioEdits.Committing(radioId);
            if (!_pcAudioEdits.IsChange(radioId, edit.PcAudio)) return false;
            notesQueued.Add(PcAudioChoiceEdits.WaitingNote(disp, edit.PcAudio));
            return true;
        }

        // ---- the Audio tab (design section 6) ----

        /// <summary>The Audio tab's own words for the no-radio button.</summary>
        private void InitializeAudioTabPcAudioButton()
        {
            string words = Lexicon.Get("settings.audio.pc_audio_choose_radio_button");
            PcAudioForARadioButton.Content = words;
            AutomationProperties.SetName(PcAudioForARadioButton, words);
            JJFlexHelp.SetText(PcAudioForARadioButton, Lexicon.Get("settings.audio.pc_audio_choose_radio_help"));
        }

        /// <summary>
        /// "Choose a radio for PC audio", shown on the Audio tab only while no radio
        /// is connected: Per-radio settings, with the focus on its radio picker.
        /// </summary>
        private void PcAudioForARadioButton_Click(object sender, RoutedEventArgs e)
        {
            SelectTabByHeader("Per-radio settings");
            // After the tab's content has loaded, so the focus lands (a field on a
            // tab not yet shown fails silently, as the PTT route found).
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,
                new System.Action(() => RadioProfilePicker.Focus()));
        }

        /// <summary>
        /// The PC audio choice Per-radio settings has pending for
        /// <paramref name="serial"/>, not saved yet; null when there is none. Read
        /// from the combo while it is bound to that radio (the tab stashes only when
        /// its radio changes, when it is shown again and at the commit), else from
        /// the stash.
        /// </summary>
        private PcAudioConnectOutcome? PendingPcAudioFor(string? serial)
        {
            if (string.IsNullOrEmpty(serial)) return null;
            PcAudioConnectOutcome chosen;
            if (string.Equals(_pcAudioComboRadioId, serial, System.StringComparison.OrdinalIgnoreCase))
                chosen = PcAudioOnScreen();
            else if (_pendingProfileEdits.TryGetValue(serial!, out var stashed))
                chosen = stashed.PcAudio;
            else
                return null;
            return _pcAudioEdits.IsChange(serial!, chosen) ? chosen : null;
        }

        /// <summary>
        /// The Audio tab has just saved <paramref name="serial"/>'s PC audio (its mode
        /// or its remembered on or off). The later of the two deliberate edits wins
        /// (<see cref="PcAudioChoiceEdits.AudioTabSaved"/>), and Per-radio settings is
        /// brought to it: the stash, the combo when it is for that radio, and the
        /// typing baselines that belong to that radio, so a later typed serial never
        /// carries this radio's choice and leaving one never brings the old one back.
        /// </summary>
        private void PcAudioSavedOnAudioTab(string? serial, PcAudioAudioTabSave what, PcAudioConnectOutcome? pending)
        {
            if (string.IsNullOrEmpty(serial)) return;
            var cfg = RadioConfig.LoadForRadio(serial!);
            var now = _pcAudioEdits.AudioTabSaved(serial!, PcAudioConnectChoice.From(cfg), what, pending);

            _pendingProfileEdits.TryGetValue(serial!, out var stashed);
            BringPcAudioAlong(serial!, now, _pcAudioComboRadioId, _currentProfileRadioId, _typedProfileRadioId,
                _profileEditAtTyping, _profileScreenAtTyping, stashed);
            if (string.Equals(_pcAudioComboRadioId, serial, System.StringComparison.OrdinalIgnoreCase))
                ShowPcAudioOnScreen(cfg, now);

            // And the Audio tab itself, from the file as it now reads (#694 repair round
            // 1, repair 2): a checkbox save that dropped a pending "then as I leave it"
            // choice left the Audio combo showing that discarded choice. The combo is
            // repainted with its selection events held; a pending Always choice that
            // survived is still what it shows.
            if (string.Equals(_pcAudioRadioSerial, serial, System.StringComparison.OrdinalIgnoreCase))
                _pcAudioRadioCfg = cfg;
            RefreshPcAudioOnAudioTab(reload: false);
        }

        /// <summary>
        /// The records Per-radio settings keeps that belong to <paramref name="serial"/>,
        /// brought to <paramref name="now"/> after the Audio tab saved it: its stash; the
        /// screen as the typing began, when that was this radio's; and the typing
        /// baseline while a typed serial has not settled and the combo is still this
        /// radio's, or the change would read as an edit made for the typed radio and be
        /// moved onto it. After the settle the baseline is the typed radio's own and is
        /// left alone, so the screen's value, changed or not, stays the operator's.
        /// </summary>
        private static void BringPcAudioAlong(string serial, PcAudioConnectOutcome now,
            string? comboRadioId, string? currentRadioId, string? typedRadioId,
            RadioProfileEdit? editAtTyping, RadioProfileEdit? screenAtTyping, RadioProfileEdit? stashed)
        {
            static bool Same(string? a, string? b) => string.Equals(a, b, System.StringComparison.OrdinalIgnoreCase);
            if (stashed != null) stashed.PcAudio = now;
            if (editAtTyping != null && typedRadioId != null && Same(comboRadioId, serial) && !Same(serial, typedRadioId))
                editAtTyping.PcAudio = now;
            if (screenAtTyping != null && Same(serial, currentRadioId))
                screenAtTyping.PcAudio = now;
        }

        /// <summary>
        /// After the commit cleared the stash: a radio whose PC audio save failed is
        /// stashed again as its own settings with that choice, so it stays pending
        /// and the next Apply or OK tries it again (#1088's "not saved" note says it
        /// was not saved). Its other settings are the radio's own, as the commit
        /// leaves every other control of a failed radio.
        /// </summary>
        private void KeepUnsavedPcAudioPending()
        {
            foreach (string id in _pcAudioEdits.Unsaved.ToList())
                _pendingProfileEdits[id] = ProfileEditFromConfig(id, RadioConfig.LoadForRadio(id));
        }
    }
}
