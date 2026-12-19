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
    /// has edited and not committed stay as typed, with the snapshot they are
    /// compared against (<see cref="RecordPortForwardShown"/>,
    /// <see cref="PortForwardChanged"/>); and nothing refreshes while the
    /// port-forward commit or any window this one owns (its confirmation, the
    /// device picker) is open. A deferred change is picked up by the next
    /// look. The Audio tab and the keyer speed are not refreshed here: the
    /// keyer refresh rewrites the box and its own snapshot, and the Audio tab's
    /// PC audio section is being rebuilt elsewhere.</para>
    /// </remarks>
    public partial class SettingsDialog
    {
        /// <summary>The radio whose ConnectionStateChanged this window listens to.</summary>
        private FlexBase? _followedRig;

        /// <summary>Whether that radio was connected when the tabs were last filled.</summary>
        private bool _followedConnected;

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
        internal static bool PortFieldsEdited(PortForwardShown? shown, bool enabled, string? tcpText, string? udpText)
        {
            if (shown is not PortForwardShown s) return false;
            int tcp = int.TryParse(tcpText, out int t) ? t : -1;
            int udp = int.TryParse(udpText, out int u) ? u : -1;
            return enabled != s.Enabled || tcp != s.Tcp || udp != s.Udp;
        }

        private void InitializeConnectionFollow()
        {
            Loaded += (_, _) => StartFollowingTheConnection();
            Closed += (_, _) => StopFollowingTheConnection();
        }

        private void StartFollowingTheConnection()
        {
            if (_connectionWatch != null) return;
            Follow(_rig);
            _followedConnected = _rig?.IsConnected == true;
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
            var source = CheckYourAudioDialog.RigSource;
            FlexBase? current = source != null ? source() : _rig;
            bool connected = current?.IsConnected == true;
            var step = NextConnectionStep(_followedRig, _followedConnected, current, connected,
                busy: _portForwardCommitting || OwnedWindows.Count > 0);
            if (step != ConnectionFollowStep.Refresh) return;

            _rig = current;
            Follow(current);
            _followedConnected = connected;
            RefreshForConnectionChange(connected);
        }

        /// <summary>
        /// The Network tab and Radio Setup, refilled for the radio now current,
        /// keeping port fields the operator has edited.
        /// </summary>
        private void RefreshForConnectionChange(bool connected)
        {
            bool keepPorts = PortForwardEnabledCheck != null && PortFieldsEdited(_portForwardShown,
                PortForwardEnabledCheck.IsChecked == true, PortForwardTcpBox.Text, PortForwardUdpBox.Text);
            Tracing.TraceLine("Settings: the radio " + (connected ? "connected" : "is not connected")
                + " while open; Network tab and Radio Setup refreshed"
                + (keepPorts ? ", the edited port fields kept" : ""), TraceLevel.Info);

            if (keepPorts) RefreshNetworkTabKeepingPortEdits(connected);
            else RefreshNetworkTabFromRig();
            RefreshRadioSetupTab();
        }

        /// <summary>
        /// <see cref="RefreshNetworkTabFromRig"/> without the port fields, their
        /// words or their snapshot: the state line, the diagnostic and the tier
        /// follow the connection, in the words that method uses.
        /// </summary>
        private void RefreshNetworkTabKeepingPortEdits(bool connected)
        {
            RefreshNetworkDiagnosticSections();
            NetworkCurrentStateText.Text = connected && _rig != null
                ? ForwardingStateLine(_rig.PortForwardingEnabled, _rig.PortForwardingTcpPort,
                    _rig.PortForwardingUdpPort, RadioLanIpText())
                : Lexicon.Get("settings.network.no_radio_configure_forwarding");
            ShowTierInUse();
        }
    }
}
