using System.Windows;
using System.Windows.Controls;
using JJFlexWpf.Dialogs;
using Radios;

namespace JJFlexWpf.Controls
{
    /// <summary>
    /// Radio network addressing: DHCP versus a fixed (static) address, with the
    /// gateway and subnet mask that go with it.
    ///
    /// Hosted in two places on purpose — Settings → Network, where someone who
    /// already knows what they want goes looking for it, and Settings → Radio
    /// Setup, where it appears as a numbered step for someone bringing a radio
    /// up for the first time. Both hosts get the same control, so the two
    /// screens cannot drift apart.
    ///
    /// This is the most dangerous setting JJ Flex exposes. Every other setting
    /// that goes wrong produces an error message; this one produces a radio that
    /// does not answer, and the only fix is someone standing in front of it. For
    /// a radio at a remote site that means a drive. So the flow is deliberately
    /// three-stage: validate arithmetic (<see cref="FlexBase.PreflightStaticIp"/>),
    /// surface warnings in a confirmation the user must actively accept, and only
    /// then send the command.
    /// </summary>
    public partial class StaticIpControl : UserControl
    {
        private FlexBase? _rig;

        /// <summary>
        /// The connected radio. Setting this refreshes the displayed state.
        /// Null or disconnected is a normal state, not an error — the control
        /// explains why it cannot act rather than disappearing.
        /// </summary>
        public FlexBase? Rig
        {
            get => _rig;
            set { _rig = value; Refresh(); }
        }

        /// <summary>
        /// Raised after the radio accepts a change, so a host can prompt for the
        /// restart that actually puts the new address into effect. Radio Setup
        /// uses this to point at its own restart step.
        /// </summary>
        public event EventHandler? AddressChanged;

        /// <summary>
        /// Suppresses the spoken announcement while <see cref="Refresh"/> sets
        /// the radio buttons programmatically. Without this, opening Settings
        /// speaks an address-mode announcement the user did not ask for.
        /// </summary>
        private bool _suppressAnnouncements;

        /// <summary>
        /// The radio an unapplied address edit was made for (its serial; empty
        /// when no radio was known), or null when the fields are not the
        /// operator's draft. While it is set, <see cref="Refresh"/> keeps the
        /// mode, address, gateway and mask as the operator left them and
        /// updates only the live status and what can be pressed, so a drop and
        /// a reconnect of the same radio no longer throw the draft away (#1355
        /// repair 2, Codex's B1). A different radio does not get it: the
        /// fields are refilled from that radio, silently. Cleared when the
        /// radio accepts a change from this control.
        /// </summary>
        private string? _draftFor;

        public StaticIpControl()
        {
            InitializeComponent();
            IpBox.TextChanged += (_, _) => NoteOperatorEdit();
            GatewayBox.TextChanged += (_, _) => NoteOperatorEdit();
            NetmaskBox.TextChanged += (_, _) => NoteOperatorEdit();
            Refresh();
        }

        /// <summary>True while the fields hold an address edit not yet applied.</summary>
        internal bool HasDraft => _draftFor != null;

        /// <summary>
        /// An edit that did not come from <see cref="Refresh"/> (typing, the
        /// mode buttons, Use current address) makes the fields a draft for the
        /// radio now held.
        /// </summary>
        private void NoteOperatorEdit()
        {
            if (_suppressAnnouncements || _draftFor != null) return;
            _draftFor = SettingsDialog.RadioIdentity(_rig);
        }

        /// <summary>
        /// Re-read the radio's current addressing and update the display. Safe to
        /// call with no radio connected.
        /// </summary>
        public void Refresh()
        {
            if (CurrentStateText == null) return; // called before InitializeComponent completes

            _suppressAnnouncements = true;
            try
            {
                // A draft made for another radio is not offered to this one:
                // its values go too, so choosing Fixed cannot bring them back.
                if (_draftFor != null && !SettingsDialog.DraftBelongsTo(_draftFor, SettingsDialog.RadioIdentity(_rig)))
                {
                    _draftFor = null;
                    IpBox.Text = GatewayBox.Text = NetmaskBox.Text = string.Empty;
                }
                bool keepDraft = _draftFor != null;

                if (_rig == null || !_rig.IsConnected)
                {
                    CurrentStateText.Text = Lexicon.Get("connect.network.no_radio_explain");
                    SetFieldsEnabled(false);
                    if (!keepDraft) DhcpRadio.IsChecked = true;
                    return;
                }

                var staticIp = _rig.CurrentStaticIP;
                bool isStatic = staticIp != null;

                var reachableAt = _rig.CurrentRadioIP?.ToString() ?? Lexicon.Get("connect.network.unknown_address");
                CurrentStateText.Text = isStatic
                    ? Lexicon.Get("connect.network.state_fixed", ("staticIp", staticIp), ("reachableAt", reachableAt))
                    : Lexicon.Get("connect.network.state_automatic", ("reachableAt", reachableAt));

                if (keepDraft)
                {
                    // The operator's mode and values stay; only the line above,
                    // and what can be pressed, follow the radio.
                }
                else if (isStatic)
                {
                    IpBox.Text = staticIp!.ToString();
                    GatewayBox.Text = _rig.CurrentStaticGateway?.ToString() ?? string.Empty;
                    NetmaskBox.Text = _rig.CurrentStaticNetmask?.ToString() ?? string.Empty;
                    StaticRadio.IsChecked = true;
                }
                else
                {
                    DhcpRadio.IsChecked = true;
                }

                SetFieldsEnabled(true);
            }
            finally
            {
                _suppressAnnouncements = false;
                UpdateFieldEnablement();
            }
        }

        private void SetFieldsEnabled(bool connected)
        {
            UseCurrentButton.IsEnabled = connected;
            ApplyAddressButton.IsEnabled = connected;
            UpdateFieldEnablement();
        }

        /// <summary>
        /// The address fields only mean something in fixed-address mode. Rather
        /// than disable them — which would leave them in the tab order announcing
        /// "unavailable" — they stay reachable but are cleared of the pretense of
        /// being editable when DHCP is selected.
        /// </summary>
        private void UpdateFieldEnablement()
        {
            bool useStatic = StaticRadio?.IsChecked == true;
            bool haveRadio = _rig != null && _rig.IsConnected;
            bool editable = useStatic && haveRadio;

            if (IpBox != null) IpBox.IsEnabled = editable;
            if (GatewayBox != null) GatewayBox.IsEnabled = editable;
            if (NetmaskBox != null) NetmaskBox.IsEnabled = editable;
            if (UseCurrentButton != null)
            {
                UseCurrentButton.IsEnabled = editable;

                // Over SmartLink this button can never work — JJ Flex sees the
                // address it reaches the radio THROUGH, not the radio's address
                // on its own network. Say so in the accessible name, so tabbing
                // onto the button announces the unavailability up front instead
                // of the press failing and then explaining (Noel, 2026-08-05;
                // Don's radio lives at Tony's, so this state is routine).
                bool remote = haveRadio && _rig!.IsWanConnection;
                System.Windows.Automation.AutomationProperties.SetName(UseCurrentButton, remote
                    ? Lexicon.Get("connect.network.use_current_name_remote")
                    : Lexicon.Get("connect.network.use_current_name"));
            }
        }

        private void AddressModeRadio_Checked(object sender, RoutedEventArgs e)
        {
            UpdateFieldEnablement();
            if (_suppressAnnouncements) return;
            NoteOperatorEdit();

            ScreenReaderOutput.Speak(
                StaticRadio.IsChecked == true
                    ? Lexicon.Get("connect.network.mode_fixed_announce")
                    : Lexicon.Get("connect.network.mode_automatic_announce"),
                VerbosityLevel.Terse, interrupt: true);
        }

        /// <summary>
        /// Fill the fields from the address the radio is using right now. This is
        /// the safest route to a fixed address: you are pinning a value that
        /// demonstrably works on that network at this moment.
        /// </summary>
        private void UseCurrentButton_Click(object sender, RoutedEventArgs e)
        {
            if (_rig == null || !_rig.IsConnected)
            {
                Report(Lexicon.Get("connect.network.no_radio_report"),
                       speak: Lexicon.Get("connect.network.no_radio_speak"));
                return;
            }

            var suggestion = _rig.SuggestStaticFromCurrent();

            // Even when the suggestion is incomplete it usually knows the IP, so
            // hand back whatever it found rather than making the user retype it.
            if (!string.IsNullOrEmpty(suggestion.Ip)) IpBox.Text = suggestion.Ip;
            if (!string.IsNullOrEmpty(suggestion.Gateway)) GatewayBox.Text = suggestion.Gateway;
            if (!string.IsNullOrEmpty(suggestion.Netmask)) NetmaskBox.Text = suggestion.Netmask;

            if (!suggestion.Available)
            {
                // Speak the reason ITSELF. "See the message" is a dead end for a
                // screen reader user — the information exists, so it goes to the
                // ear, not to a text box the user must go find (Noel, 2026-08-05).
                Report(suggestion.Reason, speak: suggestion.Reason);
                if (string.IsNullOrEmpty(GatewayBox.Text)) GatewayBox.Focus();
                else if (string.IsNullOrEmpty(NetmaskBox.Text)) NetmaskBox.Focus();
                return;
            }

            StaticRadio.IsChecked = true;

            string note = suggestion.Warnings.Count > 0
                ? " " + string.Join(" ", suggestion.Warnings)
                : string.Empty;
            Report(Lexicon.Get("connect.network.filled_in_report",
                       ("ip", suggestion.Ip), ("gateway", suggestion.Gateway), ("netmask", suggestion.Netmask)) + note,
                   speak: Lexicon.Get("connect.network.filled_in_speak", ("ip", suggestion.Ip)));
        }

        private void ApplyAddressButton_Click(object sender, RoutedEventArgs e)
        {
            if (_rig == null || !_rig.IsConnected)
            {
                Report(Lexicon.Get("connect.network.no_radio_report"),
                       speak: Lexicon.Get("connect.network.no_radio_speak"));
                return;
            }

            if (DhcpRadio.IsChecked == true)
            {
                ApplyDhcp();
                return;
            }

            var check = _rig.PreflightStaticIp(IpBox.Text.Trim(), GatewayBox.Text.Trim(), NetmaskBox.Text.Trim());
            if (!check.CanProceed)
            {
                Report(check.BlockReason, speak: check.BlockReason);
                FocusFieldForBlockReason(check.BlockReason);
                return;
            }

            var confirm = new ConfirmActionDialog(
                Lexicon.Get("connect.network.confirm_fixed_title"),
                Lexicon.Get("connect.network.confirm_fixed_body",
                    ("ip", IpBox.Text.Trim()), ("gateway", GatewayBox.Text.Trim()), ("netmask", NetmaskBox.Text.Trim())),
                check.Warnings,
                question: Lexicon.Get("connect.network.confirm_fixed_question"),
                yesLabel: Lexicon.Get("connect.network.confirm_apply_label"));

            if (confirm.ShowDialog() != true)
            {
                Report(Lexicon.Get("connect.network.cancelled_report"),
                       speak: Lexicon.Get("connect.network.cancelled_speak"));
                return;
            }

            string ip = IpBox.Text.Trim();
            var sent = _rig.ApplyStaticIp(
                ip, GatewayBox.Text.Trim(), NetmaskBox.Text.Trim(),
                onSuccess: () => Dispatcher.Invoke(() =>
                {
                    Report(Lexicon.Get("connect.network.fixed_accepted_report", ("ip", ip)),
                           speak: Lexicon.Get("connect.network.fixed_accepted_speak"));
                    _draftFor = null;   // the radio holds what was drafted
                    AddressChanged?.Invoke(this, EventArgs.Empty);
                    Refresh();
                }),
                onFailure: () => Dispatcher.Invoke(() =>
                    Report(Lexicon.Get("connect.network.fixed_rejected_report"),
                           speak: Lexicon.Get("connect.network.fixed_rejected_speak"))));

            if (sent == Radios.GuardedOutcome.Refused)
                ShowHoldRefusal();
            else if (sent != Radios.GuardedOutcome.Done)
                Report(Lexicon.Get("connect.network.fixed_send_failed_report"),
                       speak: Lexicon.Get("connect.network.fixed_send_failed_speak"));
            else
                Report(Lexicon.Get("connect.network.sent_waiting_report"),
                       speak: Lexicon.Get("connect.network.sent_waiting_speak"));
        }

        /// <summary>
        /// The change-nothing hold refused the write and has already said so,
        /// naming the setting. The result line carries the same sentence so it
        /// can be re-read, and nothing more is spoken: a "could not send"
        /// after it was untrue (#486).
        /// </summary>
        private void ShowHoldRefusal()
            => ResultText.Text = FlexBase.HoldRefusalSentence("settings.guard.action.network");

        private void ApplyDhcp()
        {
            if (_rig == null) return;

            // Nothing to do if the radio is already on DHCP — say so rather than
            // sending a command and reporting a success the user cannot tell from
            // a no-op.
            if (_rig.CurrentStaticIP == null)
            {
                Report(Lexicon.Get("connect.network.already_automatic_report"),
                       speak: Lexicon.Get("connect.network.already_automatic_speak"));
                return;
            }

            var confirm = new ConfirmActionDialog(
                Lexicon.Get("connect.network.confirm_dhcp_title"),
                Lexicon.Get("connect.network.confirm_dhcp_body"),
                new[]
                {
                    Lexicon.Get("connect.network.confirm_dhcp_warning_forwarding"),
                },
                question: Lexicon.Get("connect.network.confirm_dhcp_question"),
                yesLabel: Lexicon.Get("connect.network.confirm_apply_label"));

            if (confirm.ShowDialog() != true)
            {
                Report(Lexicon.Get("connect.network.cancelled_report"),
                       speak: Lexicon.Get("connect.network.cancelled_speak"));
                return;
            }

            var sent = _rig.RevertToDhcp(
                onSuccess: () => Dispatcher.Invoke(() =>
                {
                    Report(Lexicon.Get("connect.network.dhcp_accepted_report"),
                           speak: Lexicon.Get("connect.network.dhcp_accepted_speak"));
                    _draftFor = null;   // the radio holds what was drafted
                    AddressChanged?.Invoke(this, EventArgs.Empty);
                    Refresh();
                }),
                onFailure: () => Dispatcher.Invoke(() =>
                    Report(Lexicon.Get("connect.network.dhcp_rejected_report"),
                           speak: Lexicon.Get("connect.network.dhcp_rejected_speak"))));

            if (sent == Radios.GuardedOutcome.Refused)
                ShowHoldRefusal();
            else if (sent != Radios.GuardedOutcome.Done)
                Report(Lexicon.Get("connect.network.dhcp_send_failed_report"),
                       speak: Lexicon.Get("connect.network.dhcp_send_failed_speak"));
            else
                Report(Lexicon.Get("connect.network.sent_waiting_report"),
                       speak: Lexicon.Get("connect.network.sent_waiting_speak"));
        }

        /// <summary>
        /// Put keyboard focus on whichever field the preflight complained about,
        /// so a screen reader user lands on the thing they need to fix rather than
        /// hunting for it after hearing the message.
        /// </summary>
        private void FocusFieldForBlockReason(string reason)
        {
            if (reason.Contains("gateway", StringComparison.OrdinalIgnoreCase)) GatewayBox.Focus();
            else if (reason.Contains("subnet mask", StringComparison.OrdinalIgnoreCase)) NetmaskBox.Focus();
            else if (reason.Contains("IP address", StringComparison.OrdinalIgnoreCase)) IpBox.Focus();
        }

        private void Report(string text, string speak)
        {
            ResultText.Text = text;
            ScreenReaderOutput.Speak(speak, VerbosityLevel.Terse, interrupt: true);
        }
    }
}
