using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using Radios;

namespace JJFlexWpf.Dialogs
{
    /// <summary>
    /// The transmit power caps in Settings (#1161, lane B, piece 6): the
    /// per-operator switch for the hold's ordinary sentences on the License tab,
    /// and each radio's two 60 meter figures, with the Use the Part 97 figures
    /// button, on the Per-radio settings tab. Every word is a DRAFT Lexicon key.
    /// </summary>
    /// <remarks>
    /// <para><b>Settings are intents.</b> Both are shown and saved with no radio
    /// connected: the switch with the operator's licence settings, the figures in
    /// that radio's own settings file, through the tab's stash-and-commit like
    /// every other per-radio choice. They apply at the next connect, or at once
    /// when the radio in front of you is the one edited.</para>
    /// <para><b>An empty figure is no cap for that place</b> (design 4.6), so the
    /// boxes take empty as well as a whole number of watts; anything else is
    /// refused at commit with the punch port's pattern, before anything is saved.</para>
    /// </remarks>
    public partial class SettingsDialog
    {
        /// <summary>The License tab's switch and the Per-radio tab's static words, from the Lexicon.</summary>
        private void LoadTransmitHoldSettings()
        {
            // Label and spoken name from one key, in the form
            // SpokenNameContainsLabelTests holds a code-labelled checkbox to.
            SayTransmitHoldChangesCheckbox.Content = Lexicon.Get("settings.license.say_transmit_hold_label");
            AutomationProperties.SetName(SayTransmitHoldChangesCheckbox, Lexicon.Get("settings.license.say_transmit_hold_label"));
            JJFlexHelp.SetText(SayTransmitHoldChangesCheckbox, Lexicon.Get("settings.license.say_transmit_hold_help"));
            SayTransmitHoldChangesCheckbox.IsChecked = _licenseConfig.SayTransmitHoldChanges;
            RadioProfilePicker.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
                new System.Windows.Controls.TextChangedEventHandler(RadioProfilePickerText_Changed));
            // A typed serial settles when the typing pauses, the picker closes or the
            // focus leaves it (ruled by Noel 2026-12-17, night question J3).
            _typedSerialPause = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input, Dispatcher)
                { Interval = TypedSerialPause };
            _typedSerialPause.Tick += (_, _) => { _typedSerialPause.Stop(); ShowTypedTargetsOwnSettings(); };
            RadioProfilePicker.DropDownClosed += (_, _) => ShowTypedTargetsOwnSettings();
            RadioProfilePicker.IsKeyboardFocusWithinChanged += (_, e) =>
            {
                if (e.NewValue is false) ShowTypedTargetsOwnSettings();
            };
            Closed += (_, _) => _typedSerialPause?.Stop();
            _holdsLedger = new TransmitHoldSettingsLedger(TransmitHoldSettingsKey());

            string group = Lexicon.Get("settings.profile.sixty_power_group");
            SixtyMeterPowerGroup.Header = group;
            AutomationProperties.SetName(SixtyMeterPowerGroup, group);
            SixtyMeterPowerIntro.Text = Lexicon.Get("settings.profile.sixty_power_intro");
            SixtyMeterChannelCapLabel.Text = Lexicon.Get("settings.profile.sixty_power_channels_label");
            AutomationProperties.SetName(SixtyMeterChannelCapBox, Lexicon.Get("settings.profile.sixty_power_channels_name"));
            JJFlexHelp.SetText(SixtyMeterChannelCapBox, Lexicon.Get("settings.profile.sixty_power_channels_help"));
            SixtyMeterSegmentCapLabel.Text = Lexicon.Get("settings.profile.sixty_power_segment_label");
            AutomationProperties.SetName(SixtyMeterSegmentCapBox, Lexicon.Get("settings.profile.sixty_power_segment_name"));
            JJFlexHelp.SetText(SixtyMeterSegmentCapBox, Lexicon.Get("settings.profile.sixty_power_segment_help"));
            string part97 = Lexicon.Get("settings.profile.sixty_power_part97_button");
            SixtyMeterPart97Button.Content = part97;
            AutomationProperties.SetName(SixtyMeterPart97Button, part97);
            JJFlexHelp.SetText(SixtyMeterPart97Button, Lexicon.Get("settings.profile.sixty_power_part97_help"));
        }

        /// <summary>What the holds last saw committed, and a figure change for the radio
        /// in front of you not yet passed on (#1161 repair round 2): taken when the tab
        /// loads, advanced only by a commit that got past every validation.</summary>
        private TransmitHoldSettingsLedger? _holdsLedger;

        /// <summary>Everything a commit could refuse, checked before anything is saved or
        /// made live (#1161 repair round 2): the per-radio edits, then the port-forward
        /// ports. The rest of the dialog's checks are SaveSettings' own, which run before
        /// it writes.</summary>
        private bool ValidateBeforeAnythingIsSaved() =>
            ValidateRadioProfileEdits() && PortForwardPortsValid(out _, out _);

        /// <summary>The licence settings the transmit holds read, as one comparable
        /// string: the class, the country, the lockout, the rules box and the switch.</summary>
        private string TransmitHoldSettingsKey() => string.Join("|",
            _licenseConfig.LicenseClass, _licenseConfig.Country, _licenseConfig.TxLockout,
            _licenseConfig.EnforceTxRules, _licenseConfig.SayTransmitHoldChanges);

        /// <summary>
        /// Design B2 piece 8c: a licence box, the class, a figure or the switch
        /// changed, so the connected radio's holds are evaluated again now rather
        /// than at its next frequency or power report. With no radio there is
        /// nothing to do: the change is saved and applies at the next connect.
        /// The hold itself decides what a re-evaluation may do; a figure changed
        /// while you stay in one place lowers power if it must and never gives
        /// any back (see HoldSlot's moved).
        /// </summary>
        private void ReevaluateTransmitHoldsIfChanged()
        {
            if (_holdsLedger?.Committed(TransmitHoldSettingsKey(), _rig != null) is string why)
                _rig!.ReevaluateTransmitHolds(why);
        }

        /// <summary>The switch back onto the operator's licence settings, made live by the commit.</summary>
        private void SaveTransmitHoldSwitch() =>
            _licenseConfig.SayTransmitHoldChanges = SayTransmitHoldChangesCheckbox.IsChecked != false;

        /// <summary>Fill in Part 97's recommendation. Not saved until Apply or OK, as
        /// every edit on this tab, and it says so.</summary>
        private void SixtyMeterPart97Button_Click(object sender, RoutedEventArgs e)
        {
            SixtyMeterChannelCapBox.Text = PowerCeilingFigures.FigureText(PowerCeilingFigures.Part97ChannelCeilingWatts);
            SixtyMeterSegmentCapBox.Text = PowerCeilingFigures.FigureText(PowerCeilingFigures.Part97SegmentCeilingWatts);
            ScreenReaderOutput.Speak(Lexicon.Get("settings.profile.sixty_power_part97_done",
                    ("channels", PowerCeilingFigures.Part97ChannelCeilingWatts),
                    ("segment", PowerCeilingFigures.Part97SegmentCeilingWatts)),
                VerbosityLevel.Terse, interrupt: true);
        }

        /// <summary>The two boxes for one radio, as saved (or as stashed).</summary>
        private void LoadSixtyMeterFigures(RadioConfig cfg, RadioProfileEdit? stashed)
        {
            SixtyMeterChannelCapBox.Text = stashed?.SixtyChannelText ?? PowerCeilingFigures.FigureText(cfg.SixtyMeterChannelCapWatts);
            SixtyMeterSegmentCapBox.Text = stashed?.SixtySegmentText ?? PowerCeilingFigures.FigureText(cfg.SixtyMeterSegmentCapWatts);
        }

        /// <summary>The typed serial's own figures as the boxes were set to show them
        /// (each box's baseline, <see cref="TypedSerialFigures.Retarget"/>); null while
        /// the picker shows a listed radio.</summary>
        private (string Channel, string Segment)? _sixtyTextAtTyping;

        /// <summary>The serial typed into the picker that the boxes show now; null
        /// while the picker shows a listed radio (repair round 3, items 8 and 9).</summary>
        private string? _typedProfileRadioId;

        /// <summary>The controls as they stood when the typing began, loaded radio or
        /// not (#1161 repair round 5, item 9): the first baseline for a typed radio's
        /// edits. Null while no serial is typed.</summary>
        private RadioProfileEdit? _profileScreenAtTyping;

        private (string Channel, string Segment) SixtyBoxesNow() =>
            (SixtyMeterChannelCapBox.Text?.Trim() ?? "", SixtyMeterSegmentCapBox.Text?.Trim() ?? "");

        private void SetSixtyBoxes((string Channel, string Segment) figures)
        {
            bool was = _suppressRadioProfileEvents;
            _suppressRadioProfileEvents = true;
            try
            {
                SixtyMeterChannelCapBox.Text = figures.Channel;
                SixtyMeterSegmentCapBox.Text = figures.Segment;
            }
            finally { _suppressRadioProfileEvents = was; }
        }

        /// <summary>A radio's own 60 m figures as text: stashed by an earlier edit or
        /// Apply on this visit, else as saved, else the defaults for a radio never seen.</summary>
        private (string Channel, string Segment) OwnSixtyFiguresText(string radioId)
        {
            if (_pendingProfileEdits.TryGetValue(radioId, out var stashed))
                return (stashed.SixtyChannelText ?? "", stashed.SixtySegmentText ?? "");
            var cfg = RadioConfig.LoadForRadio(radioId);
            return (PowerCeilingFigures.FigureText(cfg.SixtyMeterChannelCapWatts), PowerCeilingFigures.FigureText(cfg.SixtyMeterSegmentCapWatts));
        }

        /// <summary>
        /// The picker's text changed (#1161 repair round 2; round 3, items 8 and 9).
        /// The moment a serial that is not the shown radio's is typed, the shown
        /// radio's edits are stashed under it, and the boxes show the typed serial's
        /// own figures; each further keystroke retargets them box by box, keeping a
        /// box the operator edited. A listed radio chosen is the selection handler's.
        /// </summary>
        private void RadioProfilePickerText_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (_suppressRadioProfileEvents) return;
            if (RadioProfilePicker.SelectedItem != null) return;
            string? id = CurrentPickerRadioId();
            bool typing = !string.IsNullOrEmpty(id)
                && !string.Equals(id, _currentProfileRadioId, System.StringComparison.OrdinalIgnoreCase);
            if (!typing)
            {
                // Typing undone: the typed radio's edits stay its own, and the screen,
                // the 60 m boxes included, is the shown radio's again (repair round 5,
                // item 10; until then only the boxes came back).
                if (_typedProfileRadioId != null) LeaveTypedTarget();
                EndTypedSerial();
                return;
            }
            if (string.Equals(id, _typedProfileRadioId, System.StringComparison.OrdinalIgnoreCase)) return;
            if (_typedProfileRadioId == null)
            {
                StashCurrentProfileEdit();   // the shown radio's edits stay its own
                // ...and what is on screen now is the baseline for what the operator
                // changes for the typed radio (repair round 4, item 10), whether or
                // not a radio is loaded (round 5, item 9): with an empty list there
                // was no baseline, and the first typed radio lost every choice made
                // for it outside the 60 m boxes, a bad port included.
                _profileScreenAtTyping = ProfileEditFromScreen();
                _profileEditAtTyping = _profileScreenAtTyping.Copy();
            }
            else
            {
                // Another serial replaces the typed one (repair round 5, item 10): the
                // outgoing radio's edits are stashed under it, and the new one starts
                // from the screen as the typing began, its boxes at its own figures.
                LeaveTypedTarget();
            }
            var (show, baseline) = TypedSerialFigures.Retarget(SixtyBoxesNow(), _sixtyTextAtTyping, OwnSixtyFiguresText(id!));
            _typedProfileRadioId = id;
            _sixtyTextAtTyping = baseline;
            SetSixtyBoxes(show);
            // Every other control follows once the typing settles, not on each keystroke,
            // which would redraw the whole tab (J3).
            _typedSerialPause?.Stop();
            _typedSerialPause?.Start();
        }

        /// <summary>How long the typing pauses before every control on the tab shows the
        /// typed radio's own settings (J3). A choice of this round, not measured.</summary>
        internal static readonly System.TimeSpan TypedSerialPause = System.TimeSpan.FromSeconds(1.5);

        /// <summary>Restarted by each keystroke that retargets a typed serial; when it
        /// fires the typing has settled (J3). Null until the tab's handlers are wired.</summary>
        private System.Windows.Threading.DispatcherTimer? _typedSerialPause;

        /// <summary>
        /// The typed serial has settled (ruled by Noel 2026-12-17, night question J3:
        /// "once you stop typing or close the picker, switch every control on the tab to
        /// the typed radio's own settings"). Until then only the 60 m boxes followed a
        /// typed serial and every other control still showed the radio loaded before, so
        /// a tab through them read another radio's settings beside this one's serial.
        /// Now every control shows the typed radio's own (its stash, else as saved),
        /// except one the operator changed since the typing began, which stays their
        /// choice for it. Not announced. Nothing is saved: the stash and the commit are
        /// unchanged, and the baseline becomes the typed radio's own, so what they keep
        /// for it is what they kept before and an edit made after the settle is the
        /// operator's (see <see cref="TypedTargetSettled"/>).
        /// </summary>
        private void ShowTypedTargetsOwnSettings()
        {
            _typedSerialPause?.Stop();
            if (_suppressRadioProfileEvents) return;
            if (_typedProfileRadioId is not string typed || _profileEditAtTyping is not RadioProfileEdit atTyping) return;
            if (!string.Equals(CurrentPickerRadioId(), typed, System.StringComparison.OrdinalIgnoreCase)) return;
            var cfg = RadioConfig.LoadForRadio(typed);
            var own = _pendingProfileEdits.TryGetValue(typed, out var stashed) ? stashed : ProfileEditFromConfig(typed, cfg);
            var (shown, baseline) = TypedTargetSettled(ProfileEditFromScreen(), atTyping, own);
            ShowProfileEditOnScreen(shown, cfg);
            _profileEditAtTyping = baseline;
        }

        /// <summary>
        /// What the screen shows when a typed serial settles, and the baseline after it
        /// (J3). Shown: each control the operator changed since the typing began keeps
        /// their value, every other one is the typed radio's own (the stash's rule,
        /// <see cref="MergeTypedRadioEdit"/>). Baseline: the typed radio's own, for every
        /// control. After the settle the screen IS the typed radio's, so "changed" means
        /// changed from its own: a control the operator changed keeps reading as changed
        /// (it differs from the typed radio's own, or equals it and is then the same
        /// value either way), and an untouched one reads as unchanged. A later stash
        /// therefore takes what it would have taken without the settle, except that an
        /// edit made after the settle is now always the operator's.
        /// </summary>
        /// <remarks>
        /// <b>Repair round 11, repair 3</b> (Codex's rules re-check of round 10, reproduced
        /// by reflection). Until then a control changed before the settle kept the LOADED
        /// radio's value as its baseline, so a later edit back to exactly that value read
        /// as "unchanged since typing" and the next stash gave the typed radio its own
        /// value instead: the operator's edit was lost. The baseline is now the record the
        /// screen was settled onto. The 60 m boxes are not part of either (they follow each
        /// keystroke on their own, against their own baseline).
        /// </remarks>
        private static (RadioProfileEdit Shown, RadioProfileEdit Baseline) TypedTargetSettled(RadioProfileEdit screen,
            RadioProfileEdit atTyping, RadioProfileEdit own) =>
            (MergeTypedRadioEdit(screen, atTyping, own), own.Copy());

        /// <summary>A listed radio was chosen: typing is over, and the boxes are that radio's.</summary>
        private void EndTypedSerial()
        {
            _typedProfileRadioId = null;
            _sixtyTextAtTyping = null;
            _profileEditAtTyping = null;
            _profileScreenAtTyping = null;
        }

        /// <summary>
        /// A serial typed into the picker gets its own 60 m figures box by box: a box
        /// edited since the boxes were set to the typed radio's is the operator's, an
        /// untouched box is the typed radio's own (#1161 repair round 2; round 3, item 8).
        /// </summary>
        private void TypedRadioKeepsItsOwnFigures(string typedId)
        {
            if (!_pendingProfileEdits.TryGetValue(typedId, out var edit)) return;
            var cfg = RadioConfig.LoadForRadio(typedId);
            var own = (PowerCeilingFigures.FigureText(cfg.SixtyMeterChannelCapWatts), PowerCeilingFigures.FigureText(cfg.SixtyMeterSegmentCapWatts));
            // The baseline IS the typed radio's own as shown (saved, stashed or defaults).
            var figures = TypedSerialFigures.For(SixtyBoxesNow(), _sixtyTextAtTyping, _sixtyTextAtTyping ?? own);
            edit.SixtyChannelText = figures.Channel;
            edit.SixtySegmentText = figures.Segment;
        }

        /// <summary>The radio the stash is for has a figure that is not one: focus it and say so.</summary>
        private bool SixtyMeterFiguresValid(string radioId, RadioProfileEdit edit)
        {
            bool channelOk = PowerCeilingFigures.TryParseFigure(edit.SixtyChannelText, out _);
            if (channelOk && PowerCeilingFigures.TryParseFigure(edit.SixtySegmentText, out _)) return true;
            SelectTabByHeader("Per-radio settings");
            // The refused radio in the picker and its boxes before the focus goes,
            // listed or not (#1161 repair round 4, item 11): a serial typed, then
            // left for another radio, was refused with the focus on the other
            // radio's box. Shown, it is the radio loaded rather than a typed target,
            // so a retry stashes exactly what is on screen and an edit to one box
            // never gives the other its saved figure back (round 3, item 8).
            if (!string.Equals(_currentProfileRadioId, radioId, System.StringComparison.OrdinalIgnoreCase) || _typedProfileRadioId != null)
                ShowProfileRadio(radioId);
            RadioProfileStatusText.Text = Lexicon.Get("settings.profile.sixty_power_invalid",
                ("disp", RadioProfilePickerModel.LabelFor(RadioConfig.LoadForRadio(radioId))),
                ("max", PowerCeilingFigures.FigureCeilingWatts));
            ScreenReaderOutput.Speak(Lexicon.Get("settings.profile.sixty_power_invalid_spoken",
                ("max", PowerCeilingFigures.FigureCeilingWatts)), VerbosityLevel.Terse, interrupt: true);
            (channelOk ? SixtyMeterSegmentCapBox : SixtyMeterChannelCapBox).Focus();
            return false;
        }

        /// <summary>
        /// Commit one radio's figures into <paramref name="cfg"/> when they changed,
        /// with the receipt: applied for the radio in front of you, waiting for the
        /// next connect otherwise, and the floor's sentence when a figure is under
        /// what the rig can run at.
        /// </summary>
        /// <returns>True when a figure changed.</returns>
        private bool CommitSixtyMeterFigures(RadioConfig cfg, RadioProfileEdit edit, bool connected, string disp,
            List<string> notesQueued, List<string> notesApplied)
        {
            PowerCeilingFigures.TryParseFigure(edit.SixtyChannelText, out int? channel);
            PowerCeilingFigures.TryParseFigure(edit.SixtySegmentText, out int? segment);
            if (cfg.SixtyMeterChannelCapWatts == channel && cfg.SixtyMeterSegmentCapWatts == segment) return false;
            cfg.SixtyMeterChannelCapWatts = channel;
            cfg.SixtyMeterSegmentCapWatts = segment;
            string note = Lexicon.Get(connected ? "settings.profile.sixty_power_saved" : "settings.profile.sixty_power_saved_queued",
                ("disp", disp), ("channels", PowerFieldLimits.FigureWords(channel)), ("segment", PowerFieldLimits.FigureWords(segment)));
            string model = connected ? _rig!.RadioModel : cfg.Model;
            if (PowerFieldLimits.BelowFloorNote(model, new PowerCeilingFigures(channel, segment)) is string floor)
                note += " " + floor;
            (connected ? notesApplied : notesQueued).Add(note);
            // The holds are asked to look again only once the profile write has
            // succeeded (repair round 3, item 9): see CommitRadioProfiles.
            return true;
        }
    }
}
