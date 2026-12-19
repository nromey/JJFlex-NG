using System.Collections.Generic;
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
        /// radio accepts a change from this control. A draft begun with no
        /// radio known (empty) is claimed by the first known radio it is shown
        /// against, or edited for, so it can never travel on to a second radio
        /// (#1355 repair 4).
        /// </summary>
        private string? _draftFor;

        /// <summary>
        /// Counts the operator's edits. A command remembers the count it was
        /// sent with, and its acceptance ends the draft only when no edit has
        /// been made since (<see cref="ReplySpendsDraft"/>), so a newer edit
        /// made while the radio's answer was on its way is kept.
        /// </summary>
        private int _draftRevision;

        /// <summary>
        /// The confirmation before a fixed address or a return to automatic
        /// addressing is sent: true when the operator accepted. By default an
        /// owned <see cref="ConfirmActionDialog"/> (<see cref="ConfirmOwned"/>);
        /// a test puts its own answer here, so no real modal is ever made.
        /// </summary>
        internal Func<StaticIpConfirmation, bool> Confirm { get; set; }

        /// <summary>The command that sends a fixed address; a test records the call here instead.</summary>
        internal Func<FlexBase, string, string, string, Action, Action, Radios.GuardedOutcome> SendFixed { get; set; }
            = (rig, ip, gateway, netmask, ok, fail) => rig.ApplyStaticIp(ip, gateway, netmask, ok, fail);

        /// <summary>The command that returns the radio to automatic addressing; a test records the call here instead.</summary>
        internal Func<FlexBase, Action, Action, Radios.GuardedOutcome> SendDhcp { get; set; }
            = (rig, ok, fail) => rig.RevertToDhcp(ok, fail);

        /// <summary>What a confirmation asks, held so a test can answer it without a window.</summary>
        internal sealed record StaticIpConfirmation(string Title, string Body, IReadOnlyList<string>? Warnings,
            string Question, string YesLabel);

        public StaticIpControl()
        {
            Confirm = ConfirmOwned;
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
            if (_suppressAnnouncements) return;
            _draftRevision++;
            // A new draft, or one begun with no radio known, is the radio's now held.
            if (string.IsNullOrEmpty(_draftFor)) _draftFor = SettingsDialog.RadioIdentity(_rig);
        }

        /// <summary>
        /// Whether a radio's acceptance of a command spends the draft now in the
        /// fields: only the draft that command sent (the same radio, and no edit
        /// since, <paramref name="sentRevision"/>), never a newer one. Pure.
        /// </summary>
        internal static bool ReplySpendsDraft(string? draftForNow, int revisionNow, string? sentFor, int sentRevision) =>
            draftForNow != null && revisionNow == sentRevision
            && string.Equals(draftForNow, sentFor ?? "", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The radio's acceptance of a command this control sent: its result,
        /// then the draft it sent is spent (not a newer one), and the fields
        /// follow the radio.
        /// </summary>
        private void AddressAccepted(string? sentFor, int sentRevision, string report, string speak)
        {
            Report(report, speak);
            if (ReplySpendsDraft(_draftFor, _draftRevision, sentFor, sentRevision)) _draftFor = null;
            AddressChanged?.Invoke(this, EventArgs.Empty);
            Refresh();
        }

        /// <summary>
        /// Whether the radio a confirmation was asked for is still the one this
        /// control holds, connected: checked at the command, because the window
        /// can follow a drop or another radio while the question is open.
        /// </summary>
        private bool StillHolding(FlexBase target) => ReferenceEquals(_rig, target) && target.IsConnected;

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
                string shownFor = SettingsDialog.RadioIdentity(_rig);
                if (_draftFor != null && !SettingsDialog.DraftBelongsTo(_draftFor, shownFor))
                {
                    _draftFor = null;
                    IpBox.Text = GatewayBox.Text = NetmaskBox.Text = string.Empty;
                }
                // A draft begun with no radio known is the first known radio's
                // it is shown against, and so is never offered to a second.
                if (_draftFor != null && _draftFor.Length == 0) _draftFor = shownFor;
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

            // The radio and the values as the operator is asked about them,
            // held from here to the command (#1355 repair 4).
            FlexBase target = _rig;
            string ip = IpBox.Text.Trim();
            string gateway = GatewayBox.Text.Trim();
            string netmask = NetmaskBox.Text.Trim();
            var check = target.PreflightStaticIp(ip, gateway, netmask);
            if (!check.CanProceed)
            {
                Report(check.BlockReason, speak: check.BlockReason);
                FocusFieldForBlockReason(check.BlockReason);
                return;
            }
            ConfirmThenSendFixed(target, ip, gateway, netmask, check.Warnings);
        }

        /// <summary>
        /// Ask, then send the fixed address that was asked about to the radio
        /// it was asked for, and only if that radio is still the one held and
        /// connected when the answer comes: the question is owned by the
        /// Settings window, so the window's follow waits for it, and the check
        /// here covers whatever else changed while it was open (#1355 repair 4,
        /// Codex's recheck). A radio that changed gets nothing.
        /// </summary>
        private void ConfirmThenSendFixed(FlexBase target, string ip, string gateway, string netmask,
            IReadOnlyList<string>? warnings)
        {
            if (!Confirm(new StaticIpConfirmation(
                    Lexicon.Get("connect.network.confirm_fixed_title"),
                    Lexicon.Get("connect.network.confirm_fixed_body",
                        ("ip", ip), ("gateway", gateway), ("netmask", netmask)),
                    warnings,
                    Lexicon.Get("connect.network.confirm_fixed_question"),
                    Lexicon.Get("connect.network.confirm_apply_label"))))
            {
                Report(Lexicon.Get("connect.network.cancelled_report"),
                       speak: Lexicon.Get("connect.network.cancelled_speak"));
                return;
            }
            if (!StillHolding(target))
            {
                ReportRadioChangedWhileAsking();
                return;
            }

            // What this command sends is the draft as it stands now; a later
            // edit is a newer draft that its acceptance does not spend.
            if (_draftFor != null && _draftFor.Length == 0) _draftFor = SettingsDialog.RadioIdentity(target);
            string? sentFor = _draftFor;
            int sentRevision = _draftRevision;
            var sent = SendFixed(target,
                ip, gateway, netmask,
                () => Dispatcher.Invoke(() => AddressAccepted(sentFor, sentRevision,
                    Lexicon.Get("connect.network.fixed_accepted_report", ("ip", ip)),
                    Lexicon.Get("connect.network.fixed_accepted_speak"))),
                () => Dispatcher.Invoke(() =>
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
                // The answer to the draft that asked: the radio already holds
                // it, so it is spent (#1355 repair 4, Codex's recheck).
                _draftFor = null;
                return;
            }
            ConfirmThenSendDhcp(_rig);
        }

        /// <summary>
        /// Ask, then return the radio it was asked for to automatic addressing,
        /// only if it is still the one held and connected when the answer
        /// comes (as <see cref="ConfirmThenSendFixed"/>).
        /// </summary>
        private void ConfirmThenSendDhcp(FlexBase target)
        {
            if (!Confirm(new StaticIpConfirmation(
                    Lexicon.Get("connect.network.confirm_dhcp_title"),
                    Lexicon.Get("connect.network.confirm_dhcp_body"),
                    new[] { Lexicon.Get("connect.network.confirm_dhcp_warning_forwarding") },
                    Lexicon.Get("connect.network.confirm_dhcp_question"),
                    Lexicon.Get("connect.network.confirm_apply_label"))))
            {
                Report(Lexicon.Get("connect.network.cancelled_report"),
                       speak: Lexicon.Get("connect.network.cancelled_speak"));
                return;
            }
            if (!StillHolding(target))
            {
                ReportRadioChangedWhileAsking();
                return;
            }

            if (_draftFor != null && _draftFor.Length == 0) _draftFor = SettingsDialog.RadioIdentity(target);
            string? sentFor = _draftFor;
            int sentRevision = _draftRevision;
            var sent = SendDhcp(target,
                () => Dispatcher.Invoke(() => AddressAccepted(sentFor, sentRevision,
                    Lexicon.Get("connect.network.dhcp_accepted_report"),
                    Lexicon.Get("connect.network.dhcp_accepted_speak"))),
                () => Dispatcher.Invoke(() =>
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
        /// The confirmation as the app shows it: owned by the window hosting
        /// this control (Settings), so Settings' follow sees it open and waits
        /// for it, as it waits for its own (#1355 repair 4). The dialog base's
        /// owner is the main window, which Settings' busy check cannot see.
        /// </summary>
        private bool ConfirmOwned(StaticIpConfirmation ask)
        {
            var confirm = new ConfirmActionDialog(ask.Title, ask.Body, ask.Warnings,
                question: ask.Question, yesLabel: ask.YesLabel);
            var host = Window.GetWindow(this);
            if (host != null) confirm.Owner = host;
            return confirm.ShowDialog() == true;
        }

        /// <summary>
        /// The radio a confirmation was answered for is no longer the one held
        /// (dropped, or another radio while the question was open): nothing
        /// was sent, and the result line says so.
        /// </summary>
        private void ReportRadioChangedWhileAsking() =>
            Report(Lexicon.Get("connect.network.radio_changed_report"),
                   speak: Lexicon.Get("connect.network.radio_changed_speak"));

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
