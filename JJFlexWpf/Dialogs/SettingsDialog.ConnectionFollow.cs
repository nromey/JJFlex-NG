using System;
using System.Diagnostics;
using System.Windows.Threading;
using JJTrace;
using Radios;

namespace JJFlexWpf.Dialogs
{
    /// <summary>
    /// An open Settings window follows the radio connecting and disconnecting.
    /// </summary>
    /// <remarks>
    /// <para>The radio was handed in once, before the window opened, and only
    /// that assignment refreshed the Network tab and Radio Setup. A restart from
    /// Radio Setup, a network drop or a connect made while Settings was open
    /// left the port boxes, their words and the status lines describing the
    /// connection as it was at opening; closing and reopening Settings was the
    /// only refresh.</para>
    /// <para>Two signals, both handled on this window's thread: the held radio's
    /// own <see cref="FlexBase.ConnectionStateChanged"/>, for at once, and a
    /// one-second look at the application's current radio, because a reconnect
    /// builds a NEW radio object that this window was never handed and cannot
    /// subscribe to in advance. The current radio comes from
    /// <see cref="CheckYourAudioDialog.RigSource"/>, which the main window sets
    /// at startup; with none set, the held radio is the current one.</para>
    /// <para>What a connection change must not disturb: port fields the operator
    /// has edited and not committed stay as typed (the separate-ports tick
    /// included), with the snapshot they are compared against
    /// (<see cref="RecordPortForwardShown"/>, <see cref="PortForwardChanged"/>);
    /// a fixed-address draft in either addressing control (mode, address,
    /// gateway, mask); and a radio name typed and left by Tab. Each draft
    /// belongs to the radio it was made for (<see cref="DraftBelongsTo"/>): a
    /// reconnect of that radio keeps it, a different radio does not get it,
    /// and nothing is said either way; one begun with no radio known is
    /// claimed by the first known radio it meets (repair 4). Availability, the live status lines and
    /// the port words follow the connection now current, whatever is kept
    /// (repair 2, Codex's check B1 to B3). And nothing refreshes while the
    /// port-forward commit or any window this one owns (its confirmation, the
    /// device picker) is open. A deferred change is picked up by the next
    /// look. The keyer speed and the radio's own output levels on the Audio
    /// tab are not refreshed here: the keyer refresh rewrites the box and its
    /// own snapshot, and the levels would take the control in use out from
    /// under the operator. The Audio tab's PC audio section IS refreshed
    /// (#694): left on the last radio, its checkbox and combo saved the next
    /// choice to that radio.</para>
    /// </remarks>
    public partial class SettingsDialog
    {
        /// <summary>The radio whose ConnectionStateChanged this window listens to.</summary>
        private FlexBase? _followedRig;

        /// <summary>
        /// The radio the tabs were last filled from, and whether it was
        /// connected then: recorded by the fill itself (the Rig setter, then
        /// each follow), not sampled at Loaded, so a change between the two is
        /// still seen (repair 2).
        /// </summary>
        private FlexBase? _filledRig;
        private bool _filledConnected;

        private DispatcherTimer? _connectionWatch;

        /// <summary>True while OK or Apply commits the port forwarding, confirmation included.</summary>
        private bool _portForwardCommitting;

        internal enum ConnectionFollowStep { NoChange, Defer, Refresh }

        /// <summary>
        /// What a look at the current radio calls for: nothing when it is the
        /// radio the tabs were filled from and its connection is unchanged; a
        /// refresh when either moved; a deferral while a commit or an owned
        /// window is open.
        /// </summary>
        internal static ConnectionFollowStep NextConnectionStep(
            FlexBase? filledFrom, bool filledConnected, FlexBase? current, bool currentConnected, bool busy)
        {
            if (ReferenceEquals(filledFrom, current) && filledConnected == currentConnected)
                return ConnectionFollowStep.NoChange;
            return busy ? ConnectionFollowStep.Defer : ConnectionFollowStep.Refresh;
        }

        /// <summary>
        /// Whether the operator has changed the port-forward fields from what
        /// the tab last showed. Unlike <see cref="PortForwardChanged"/>, which
        /// decides what to SEND and ignores ports while forwarding is off, any
        /// difference counts here: a typed port is the operator's, sent or not.
        /// With nothing recorded there is nothing to keep.
        /// </summary>
        internal static bool PortFieldsEdited(PortForwardShown? shown, bool enabled, string? tcpText, string? udpText,
            bool separateShown = false, bool separate = false)
        {
            if (shown is not PortForwardShown s) return false;
            int tcp = int.TryParse(tcpText, out int t) ? t : -1;
            int udp = int.TryParse(udpText, out int u) ? u : -1;
            // The separate-ports tick is part of the draft (Codex's B3): ticked
            // before a different UDP port is typed, it changes no number yet.
            return enabled != s.Enabled || tcp != s.Tcp || udp != s.Udp || separate != separateShown;
        }

        /// <summary>
        /// Whether an unapplied edit made for one radio still belongs to the
        /// radio now current: yes for the same radio (a reconnect), and yes
        /// when either is not known (an edit made with no radio, or no radio
        /// now: nothing else can claim it); no for a different radio, whose
        /// operator never made it. Pure.
        /// </summary>
        internal static bool DraftBelongsTo(string? draftRadio, string? currentRadio) =>
            string.IsNullOrEmpty(draftRadio) || string.IsNullOrEmpty(currentRadio)
            || string.Equals(draftRadio, currentRadio, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The radio a kept port edit belongs to, its own owner apart from the
        /// fill's snapshot (repair 4): null while the ports are not a kept
        /// draft; empty for an edit begun with no radio known, until the first
        /// known radio it is shown against claims it.
        /// </summary>
        private string? _portDraftFor;

        /// <summary>
        /// Whether edited port fields are kept for the radio now current, and
        /// who then owns them. An edit is first owned by the radio the fields
        /// were filled for; one begun with no radio known is claimed by the
        /// first known radio it meets, so it can never travel on to a second
        /// (repair 4, Codex's recheck). A different radio's edit is not kept.
        /// Pure.
        /// </summary>
        internal static (bool keep, string? owner) KeepPortDraft(bool edited, string? draftFor, string filledFor,
            string current)
        {
            if (!edited) return (false, null);
            string owner = draftFor ?? filledFor;
            if (!DraftBelongsTo(owner, current)) return (false, null);
            return (true, owner.Length == 0 ? current : owner);
        }

        /// <summary>The radio a draft is made for: its serial, connected or last selected; empty when none is known.</summary>
        internal static string RadioIdentity(FlexBase? rig)
        {
            if (rig == null) return "";
            try { return rig.DiagnosticRadioSerial ?? ""; }
            catch (Exception) { return ""; }
        }

        /// <summary>The fill's own record of the radio and its connection, taken before the fill reads either.</summary>
        private void NoteFilledFrom(FlexBase? rig)
        {
            _filledRig = rig;
            _filledConnected = rig?.IsConnected == true;
        }

        private void InitializeConnectionFollow()
        {
            Loaded += (_, _) => StartFollowingTheConnection();
            Closed += (_, _) => StopFollowingTheConnection();
            // A network test ending after this says nothing (batch 36 words, J5),
            // and a notice of one still waiting for the reader is taken back.
            Closed += (_, _) => SettingsWindowClosed();
        }

        private void StartFollowingTheConnection()
        {
            if (_connectionWatch != null) return;
            Follow(_rig);
            _connectionWatch = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromSeconds(1),
            };
            _connectionWatch.Tick += (_, _) => FollowConnection();
            _connectionWatch.Start();
        }

        private void StopFollowingTheConnection()
        {
            _connectionWatch?.Stop();
            _connectionWatch = null;
            Follow(null);
        }

        private void Follow(FlexBase? rig)
        {
            if (ReferenceEquals(rig, _followedRig)) return;
            if (_followedRig != null) _followedRig.ConnectionStateChanged -= OnFollowedConnectionChanged;
            _followedRig = rig;
            if (rig != null) rig.ConnectionStateChanged += OnFollowedConnectionChanged;
        }

        /// <summary>Raised on the radio's thread; the look runs on this window's.</summary>
        private void OnFollowedConnectionChanged(bool connected) =>
            Dispatcher.BeginInvoke(new Action(FollowConnection));

        private void FollowConnection()
        {
            if (_connectionWatch == null) return;   // closed
            UpdateSendFirmwareButton();             // a firmware attempt ends on no connection change
            var source = CheckYourAudioDialog.RigSource;
            FlexBase? current = source != null ? source() : _rig;
            bool connected = current?.IsConnected == true;
            var step = NextConnectionStep(_filledRig, _filledConnected, current, connected,
                busy: _portForwardCommitting || OwnedWindows.Count > 0);
            if (step != ConnectionFollowStep.Refresh) return;

            _rig = current;
            Follow(current);
            _filledRig = current;
            _filledConnected = connected;
            RefreshForConnectionChange(connected);
        }

        /// <summary>
        /// The Network tab, Radio Setup and the Audio tab's PC audio section,
        /// refilled for the radio now current, keeping port fields the operator
        /// has edited.
        /// </summary>
        private void RefreshForConnectionChange(bool connected)
        {
            bool edited = PortForwardEnabledCheck != null && PortFieldsEdited(_portForwardShown,
                PortForwardEnabledCheck.IsChecked == true, PortForwardTcpBox.Text, PortForwardUdpBox.Text,
                _portSeparateShown, PortForwardSeparatePortsCheck.IsChecked == true);
            // A port edit made for another radio is not offered to this one;
            // one begun with no radio known now belongs to the first it meets.
            var (keepPorts, portOwner) = KeepPortDraft(edited, _portDraftFor, _portForwardShownFor, RadioIdentity(_rig));
            Tracing.TraceLine("Settings: the radio " + (connected ? "connected" : "is not connected")
                + " while open; Network tab and Radio Setup refreshed"
                + (keepPorts ? ", the edited port fields kept" : "")
                + (edited && !keepPorts ? ", an edit made for another radio dropped" : ""), TraceLevel.Info);

            if (keepPorts)
            {
                _portDraftFor = portOwner;
                RefreshNetworkTabKeepingPortEdits(connected);
            }
            else RefreshNetworkTabFromRig();
            RefreshRadioSetupTab();
            RefreshPcAudioOnAudioTab(reload: true);
            // A network test still running for the radio Settings has just
            // followed away from cannot show its result (repair 4), so its
            // running words do not stay on either line (repair 6).
            RetireNetworkTestsNoLongerShown();
        }

        /// <summary>
        /// <see cref="RefreshNetworkTabFromRig"/> without the port fields' values
        /// or their snapshot: the state line, the diagnostic and the tier follow
        /// the connection, in the words that method uses, and so do the port
        /// boxes' words, from this connection's evidence (#1065's rules: plain
        /// words with no radio, the radio's report when connected) against the
        /// numbers the operator typed (repair 2).
        /// </summary>
        private void RefreshNetworkTabKeepingPortEdits(bool connected)
        {
            RefreshNetworkDiagnosticSections();
            NetworkCurrentStateText.Text = connected && _rig != null
                ? ForwardingStateLine(_rig.PortForwardingEnabled, _rig.PortForwardingTcpPort,
                    _rig.PortForwardingUdpPort, RadioLanIpText())
                : Lexicon.Get("settings.network.no_radio_configure_forwarding");
            if (connected && _rig != null) ShowPortFieldWords(_rig.PortForwardingTcpPort, _rig.PortForwardingUdpPort);
            else ShowPortFieldWordsWithNoRadio();
            ShowTierInUse();
        }
    }
}
