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

        /// <summary>The figure boxes as they read when a serial not in the list was first
        /// typed into the picker; null while the picker shows a listed radio.</summary>
        private (string Channel, string Segment)? _sixtyTextAtTyping;

        private (string Channel, string Segment) SixtyBoxesNow() =>
            (SixtyMeterChannelCapBox.Text?.Trim() ?? "", SixtyMeterSegmentCapBox.Text?.Trim() ?? "");

        /// <summary>The picker's text changed: note the figure boxes the moment a serial
        /// that is not the shown radio's starts being typed (#1161 repair round 2).</summary>
        private void RadioProfilePickerText_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (_suppressRadioProfileEvents) return;
            string? id = CurrentPickerRadioId();
            bool typing = RadioProfilePicker.SelectedItem == null && !string.IsNullOrEmpty(id)
                && !string.Equals(id, _currentProfileRadioId, System.StringComparison.OrdinalIgnoreCase);
            if (!typing) _sixtyTextAtTyping = null;
            else _sixtyTextAtTyping ??= SixtyBoxesNow();
        }

        /// <summary>
        /// A serial typed into the picker gets its own 60 m figures, as saved or, for
        /// a radio never seen, the defaults, unless the boxes were edited after the
        /// serial was typed (#1161 repair round 2): the boxes until then show the
        /// radio that was selected, and its figures are not the new radio's.
        /// </summary>
        private void TypedRadioKeepsItsOwnFigures(string typedId)
        {
            if (!_pendingProfileEdits.TryGetValue(typedId, out var edit)) return;
            var cfg = RadioConfig.LoadForRadio(typedId);
            var own = (PowerCeilingFigures.FigureText(cfg.SixtyMeterChannelCapWatts), PowerCeilingFigures.FigureText(cfg.SixtyMeterSegmentCapWatts));
            var figures = TypedSerialFigures.For(SixtyBoxesNow(), _sixtyTextAtTyping, own);
            edit.SixtyChannelText = figures.Channel;
            edit.SixtySegmentText = figures.Segment;
        }

        /// <summary>The radio the stash is for has a figure that is not one: focus it and say so.</summary>
        private bool SixtyMeterFiguresValid(string radioId, RadioProfileEdit edit)
        {
            bool channelOk = PowerCeilingFigures.TryParseFigure(edit.SixtyChannelText, out _);
            if (channelOk && PowerCeilingFigures.TryParseFigure(edit.SixtySegmentText, out _)) return true;
            SelectTabByHeader("Per-radio settings");
            if (!string.Equals(_currentProfileRadioId, radioId, System.StringComparison.OrdinalIgnoreCase))
            {
                var item = (RadioProfilePicker.ItemsSource as IEnumerable<RadioProfileItem>)
                    ?.FirstOrDefault(i => i.Id == radioId);
                if (item != null) RadioProfilePicker.SelectedItem = item;
                else if (string.Equals(CurrentPickerRadioId(), radioId, System.StringComparison.OrdinalIgnoreCase))
                {
                    // A typed serial (#1161 repair round 2): the boxes show this radio's
                    // own figures, the ones refused, so the focus lands on its entry.
                    bool was = _suppressRadioProfileEvents;
                    _suppressRadioProfileEvents = true;
                    try
                    {
                        SixtyMeterChannelCapBox.Text = edit.SixtyChannelText;
                        SixtyMeterSegmentCapBox.Text = edit.SixtySegmentText;
                        _sixtyTextAtTyping = SixtyBoxesNow();
                    }
                    finally { _suppressRadioProfileEvents = was; }
                }
            }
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
            if (connected) _holdsLedger?.FiguresSavedForConnected();
            return true;
        }
    }
}
