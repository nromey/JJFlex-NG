using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using JJTrace;
using Radios;

namespace JJFlexWpf.Dialogs
{
    /// <summary>
    /// Radio Setup tab — the ordered path for bringing a radio up, written for
    /// the case that actually hurts: a radio that will live somewhere nobody can
    /// walk to. Every step here is something that is painful or impossible to fix
    /// remotely once it is wrong.
    ///
    /// A numbered checklist rather than a modal wizard, deliberately. A wizard
    /// forces one order and forgets everything on cancel; a checklist lets a
    /// screen-reader user move by heading straight to the one step they came
    /// back for, re-run it alone, and read the current state of the other six
    /// without touching them. It doubles as a status board, which is what you
    /// want when the question is "did I actually set that before I shipped the
    /// radio?"
    ///
    /// Also holds the Network tab's live-status pieces (hole-punch port,
    /// reachability readout, private-IP enforcement), since they share the same
    /// refresh path.
    /// </summary>
    public partial class SettingsDialog
    {
        /// <summary>
        /// Invoked on the UI thread once a reboot has been confirmed and is about
        /// to be sent. MainWindow supplies powerNowOff() here so the display stops
        /// showing radio state that is about to go away. Optional — the reboot
        /// still works without it.
        /// </summary>
        public Action? OnRebootInitiated { get; set; }

        private bool _radioSetupSubscribed;

        /// <summary>
        /// Set when this window closes. A registration still running on the
        /// radio keeps reporting after that; its progress then writes no
        /// control and runs no refresh, and is still spoken (the radio's prompt
        /// to key the microphone must not be lost because Settings closed).
        /// </summary>
        private bool _radioSetupClosed;
        private bool _suppressPrivateIpAnnouncement;

        /// <summary>
        /// Push the current radio into both hosted copies of the addressing
        /// control and recompute every step's status line. Called from the Rig
        /// setter and from the tab's Refresh button.
        /// </summary>
        private void RefreshRadioSetupTab()
        {
            // The Rig setter can fire before InitializeComponent has built these.
            if (SetupConnectStatus == null) return;

            // Either copy of the addressing control can change the radio, and both
            // then hold a stale view — the Network copy would still be showing DHCP
            // after Radio Setup pinned an address. Re-reading both on any change is
            // what keeps the two hosts from disagreeing.
            if (!_radioSetupSubscribed)
            {
                _radioSetupSubscribed = true;
                Closed += (_, _) => _radioSetupClosed = true;
                if (SetupStaticIpControl != null) SetupStaticIpControl.AddressChanged += StaticIpControl_AddressChanged;
                if (NetworkStaticIpControl != null) NetworkStaticIpControl.AddressChanged += StaticIpControl_AddressChanged;
            }

            if (SetupStaticIpControl != null) SetupStaticIpControl.Rig = _rig;
            if (NetworkStaticIpControl != null) NetworkStaticIpControl.Rig = _rig;

            LoadEnforcePrivateIpIntoUi();
            RefreshSetupStatuses();
            RefreshFirmwareStatus();
            RefreshReachabilityStatus();
        }

        /// <summary>
        /// One control changed the radio's addressing; refresh the other and the
        /// step statuses. Deliberately does not re-enter <see cref="RefreshRadioSetupTab"/>,
        /// which would re-assign Rig on the control that raised this and make it
        /// refresh mid-callback.
        /// </summary>
        private void StaticIpControl_AddressChanged(object? sender, EventArgs e)
        {
            if (!ReferenceEquals(sender, SetupStaticIpControl)) SetupStaticIpControl?.Refresh();
            if (!ReferenceEquals(sender, NetworkStaticIpControl)) NetworkStaticIpControl?.Refresh();
            RefreshSetupStatuses();
        }

        // The SmartLink server's answer for a radio, held by the serial it was
        // asked about, and the one check that may be in flight. Refreshed at
        // most once per radio per dialog instance because the answer only
        // changes when registration itself runs (and RegistrationSucceeded
        // covers that case before this text is used).
        //
        // The whole finding is kept, not just its verdict (Sol's review of
        // Track L, 2026-09-23). A Registered verdict can come from ANOTHER of
        // the operator's accounts, and the account that listed the radio is
        // part of the answer; caching the verdict alone threw it away, and
        // every refresh then attributed the radio to whichever account was
        // signed in.
        //
        // And the answer is read back ONLY for the serial it was asked about
        // (Sol's review of Track L3, 2026-09-24; #352). The dialog used to hold
        // the serial beside the answer and never compare it with the radio on
        // screen, so a radio switched to during another radio's check showed
        // that radio's account, or sat on "Checking" with nothing running.
        // The ledger owns whose answer is whose; the suite drives the switch.
        //
        // The step starts its check BEFORE choosing the line (the batch 6
        // bench run, 2026-11-11): a radio already in a held list is answered
        // at once, and drawing first left "Checking" on screen over an answer
        // that had already landed. RadioSetupRegistrationStep owns that
        // order, and the suite drives it.
        private readonly RadioSetupRegistrationStep _registrationStep = new();

        /// <summary>
        /// A registration check finished after step 2 had drawn its line.
        /// Refreshes the step ONCE, answer or not. The refresh starts a check
        /// only when one is OWED to the radio on screen, which is never the
        /// radio whose check just finished, so an unanswered check cannot
        /// re-ask itself in a loop; and it is radio B when the operator
        /// switched from A during A's check, which is the only way B ever gets
        /// asked (Track L3 forbade this refresh from starting any check, and
        /// that stranded B). A new check otherwise starts only on the events
        /// that started one before: the tab opening, Refresh all steps, an
        /// address change, a registration or firmware result.
        /// </summary>
        private void RegistrationCheckFinishedLater()
        {
            if (IsLoaded)
                RefreshSetupStatuses(
                    startARegistrationCheck: _registrationStep.Ledger.ACheckIsOwedTo(_rig?.SelectedRadioSerial));
        }

        /// <param name="startARegistrationCheck">False from a finished
        /// registration check whose refresh must not start another one; true
        /// from every other caller, and from a completion that found a check
        /// owed to the radio now on screen.</param>
        private void RefreshSetupStatuses(bool startARegistrationCheck = true)
        {
            bool connected = _rig != null && _rig.IsConnected;

            // Step 1 — connection.
            if (!connected)
            {
                SetupConnectStatus.Text =
                    Lexicon.Get("settings.radio.connect.not_done");
                SetupRegisterStatus.Text = Lexicon.Get("settings.radio.waiting_on_step_1");
                SetupAddressStatus.Text = Lexicon.Get("settings.radio.waiting_on_step_1");
                SetupWayInStatus.Text = Lexicon.Get("settings.radio.waiting_on_step_1");
                RefreshSetupCheckLine();
                SetupRestartStatus.Text = Lexicon.Get("settings.radio.waiting_on_step_1");
                SetupRegisterButton.IsEnabled = false;
                SetupUnregisterButton.IsEnabled = false;
                SetupTestNetworkButton.IsEnabled = false;
                SetupRebootButton.IsEnabled = false;
                RefreshRadioNameField(connected: false);
                return;
            }

            SetupTestNetworkButton.IsEnabled = true;
            SetupRebootButton.IsEnabled = true;
            RefreshRadioNameField(connected: true);

            bool overSmartLink = _rig!.IsWanConnection;
            string where = _rig.CurrentRadioIP?.ToString()
                ?? Lexicon.Get("settings.radio.address_unknown");
            SetupConnectStatus.Text = overSmartLink
                ? Lexicon.Get("settings.radio.connect.done_over_smartlink")
                : Lexicon.Get("settings.radio.connect.done_local", ("where", where));

            // Step 2 — registration. Both buttons are off over SmartLink: getting
            // here that way proves the radio is already registered, and unregister
            // over SmartLink would cut the branch you are sitting on.
            var regCheck = _rig.PreflightSmartLinkRegistration();
            SetupRegisterButton.IsEnabled = regCheck.CanProceed;
            SetupUnregisterButton.IsEnabled = regCheck.CanProceed;

            if (overSmartLink)
            {
                SetupRegisterStatus.Text =
                    Lexicon.Get("settings.radio.register.done_over_smartlink");
            }
            else if (!regCheck.CanProceed)
            {
                SetupRegisterStatus.Text = Lexicon.Get("settings.radio.register.blocked",
                    ("reason", regCheck.BlockReason));
            }
            else if (_rig.RegistrationSucceeded)
            {
                SetupRegisterStatus.Text = _rig.RegistrationStateText;
            }
            else
            {
                // Ask the SmartLink server whether this radio is in the account's
                // list, the only place the answer exists. The check starts
                // first and the line is read after it: a radio in a list a
                // session already holds is answered at once, and that answer
                // is the line. A check that takes seconds reads as checking
                // and upgrades in place when it lands. The answer read here
                // is THIS radio's or nothing: the ledger returns null for any
                // other serial, so a radio switched to during another radio's
                // check never wears that radio's line.
                var rig = _rig!;
                SetupRegisterStatus.Text = _registrationStep.Refresh(
                    rig.SelectedRadioSerial,
                    regCheck.AccountEmail,
                    rig.RegistrationStateText,
                    startARegistrationCheck,
                    rig.QuerySmartLinkRegistrationAsync,
                    RegistrationCheckFinishedLater);
            }

            // Step 4 — addressing.
            var staticIp = _rig.CurrentStaticIP;
            SetupAddressStatus.Text = staticIp != null
                ? Lexicon.Get("settings.radio.address.done", ("staticIp", staticIp))
                : Lexicon.Get("settings.radio.address.not_done");

            // Step 5 — the way in from outside.
            bool forwarding = _rig.PortForwardingEnabled;
            int tcp = _rig.PortForwardingTcpPort;
            int udp = _rig.PortForwardingUdpPort;
            var mode = _rig.CurrentAccountConnectionMode ?? SmartLinkConnectionMode.ManualPortForwardOnly;
            string modeText = mode switch
            {
                SmartLinkConnectionMode.AutomaticHolePunch =>
                    Lexicon.Get("settings.radio.mode.hole_punch_allowed"),
                SmartLinkConnectionMode.ManualPlusUpnp =>
                    Lexicon.Get("settings.radio.mode.upnp_allowed"),
                _ => Lexicon.Get("settings.radio.mode.forward_only"),
            };

            SetupWayInStatus.Text = WayInLine(forwarding, tcp, udp, modeText);

            // Step 6 — whether any of it works from outside. Reports the last probe
            // if one has run rather than pretending nothing is known; a stale answer
            // with a caveat beats no answer. THIS radio's last probe, through its
            // own brokering account (the tiers work, Track C): until then this
            // read the newest probe of any radio. The three parts below it come
            // from the Network tab's own code.
            RefreshNetworkDiagnosticSections();
            RefreshSetupCheckLine();

            // Step 7 — restart.
            SetupRestartStatus.Text = staticIp != null
                ? Lexicon.Get("settings.radio.restart.pending")
                : Lexicon.Get("settings.radio.restart.nothing_waiting");
        }

        /// <summary>
        /// Step 6's line as <see cref="RefreshSetupStatuses"/> writes it, in
        /// both its branches, through the line's owner (#1355 repair 7): a
        /// check still running whose result Settings would show, as on a
        /// reconnect of the same radio, keeps its running words, as the
        /// Network tab's line does; otherwise <see cref="SetupCheckLine"/>.
        /// </summary>
        private void RefreshSetupCheckLine() => SetupTestLine.Refresh(_rig);

        /// <summary>
        /// Step 6's line for the radio now shown, with no check running: the
        /// step waits on step 1 with no connected radio; otherwise it reports
        /// THIS radio's last check, or that none has run. What
        /// <see cref="RefreshSetupCheckLine"/> writes, and what a check's
        /// running words go back to when its result is withheld (#1355
        /// repair 6).
        /// </summary>
        private string SetupCheckLine()
        {
            if (_rig == null || !_rig.IsConnected)
                return Lexicon.Get("settings.radio.waiting_on_step_1");
            var report = _rig.NetworkReportFor(_rig.DiagnosticRadioSerial);
            if (report == null)
                return Lexicon.Get("settings.radio.check.not_run");
            if (!report.ProbeCompleted)
                return Lexicon.Get("settings.radio.check.last_did_not_finish", ("detail", report.ErrorDetail));
            return Lexicon.Get("settings.radio.check.last", ("summary", BuildNetworkDiagnosticSummary(report)));
        }

        /// <summary>
        /// Step 5's line: the external ports the radio advertises for manual
        /// forwarding and the router rules they need. Pure, so a test reaches
        /// it without a window.
        /// </summary>
        /// <remarks>
        /// A UDP port that is not known (-1, or 0 from a radio rebuilt from the
        /// connection cache) is said to be not known (#1065). Until then the
        /// line put the TCP number in the UDP rule ("udpShown") and called the
        /// one port "TCP and UDP", which is a guess about the operator's router
        /// presented as what the radio advertises.
        /// </remarks>
        internal static string WayInLine(bool forwarding, int tcp, int udp, string modeText)
        {
            if (!forwarding)
                return Lexicon.Get("settings.radio.way_in.not_set", ("modeText", modeText));
            // Forwarding on, the external TCP port not known: until repair
            // round 1 this shared the branch above and said forwarding was
            // disabled. No external number is named.
            if (tcp <= 0)
                return Lexicon.Get("settings.radio.way_in.set_ports_unknown",
                    ("modeText", modeText),
                    ("tlsPort", FlexBase.SmartLinkRadioTlsPort),
                    ("udpPort", FlexBase.SmartLinkRadioUdpPort));
            // Track C wording fix: the radio advertises these external
            // ports; it listens on its LAN address at TCP 4994 / UDP 4993,
            // and the router rules must say so.
            if (udp <= 0)
                return Lexicon.Get("settings.radio.way_in.set_udp_unknown",
                    ("ports", Lexicon.Get("settings.radio.way_in.ports_udp_unknown", ("tcp", tcp))),
                    ("modeText", modeText),
                    ("tcp", tcp),
                    ("tlsPort", FlexBase.SmartLinkRadioTlsPort),
                    ("udpPort", FlexBase.SmartLinkRadioUdpPort));
            string ports = udp != tcp
                ? Lexicon.Get("settings.radio.way_in.ports_separate", ("tcp", tcp), ("udp", udp))
                : Lexicon.Get("settings.radio.way_in.ports_same", ("tcp", tcp));
            return Lexicon.Get("settings.radio.way_in.set",
                ("ports", ports),
                ("modeText", modeText),
                ("tcp", tcp),
                ("tlsPort", FlexBase.SmartLinkRadioTlsPort),
                ("udpShown", udp),
                ("udpPort", FlexBase.SmartLinkRadioUdpPort));
        }

        private void RadioSetupRefreshButton_Click(object sender, RoutedEventArgs e)
        {
            RefreshRadioSetupTab();
            ScreenReaderOutput.Speak(Lexicon.Get("settings.radio.steps_refreshed"),
                VerbosityLevel.Terse, interrupt: true);
        }

        #region Step 2 — radio name

        /// <summary>
        /// True once the user has typed in the setup-tab name box this session.
        /// Set from a TextChanged hook (wired in the constructor) that only
        /// fires while keyboard focus is inside the box, so programmatic
        /// refreshes never count. Track C: this is what lets OK/Apply commit a
        /// typed-but-never-applied name instead of discarding it — while a box
        /// that merely holds a stale copy of the radio's name stays inert.
        /// </summary>
        private bool _setupNameEdited;

        /// <summary>
        /// The radio a typed name was typed for (#1355 repair 2): a reconnect
        /// of that radio keeps the name, a different radio is never offered
        /// it. Empty when no radio was known, and then claimed by the first
        /// known radio it is shown against (repair 4).
        /// </summary>
        private string _setupNameFor = "";

        /// <summary>
        /// The radio whose own name the box was last filled with, when the box
        /// holds no typed name: a refill for a different radio replaces it
        /// even with focus in the box (repair 4, Codex's recheck), where a
        /// refill for the same radio leaves a focused box alone.
        /// </summary>
        private string? _setupNameShownFor;

        /// <summary>True while the box is filled from the radio, so the fill is never taken for typing.</summary>
        private bool _fillingSetupName;

        /// <summary>The operator typed in the name box (focus inside it): the name is theirs until committed.</summary>
        private void NoteSetupNameTyped()
        {
            if (_fillingSetupName) return;
            if (!_setupNameEdited || _setupNameFor.Length == 0) _setupNameFor = RadioIdentity(_rig);
            _setupNameEdited = true;
        }

        /// <summary>
        /// Whether the typed name belongs to a different radio from the one now
        /// held: never offered to it, by OK, Apply or the Apply name button
        /// alike. A name typed with no radio known is claimed here by the
        /// first known radio, so it can never travel on to a second (repair 4).
        /// </summary>
        private bool SetupNameTypedForAnotherRadio()
        {
            if (!_setupNameEdited) return false;
            string now = RadioIdentity(_rig);
            if (!DraftBelongsTo(_setupNameFor, now)) return true;
            if (_setupNameFor.Length == 0) _setupNameFor = now;
            return false;
        }

        private void ForgetSetupNameEdit()
        {
            _setupNameEdited = false;
            _setupNameFor = "";
        }

        /// <summary>
        /// Fold a typed-but-not-yet-applied setup-tab name into the dialog's
        /// OK/Apply commit. The "Apply name" button remains for the checklist's
        /// do-it-now flow; this is the safety net under it. Runs AFTER the
        /// Radios-tab profile commit, so if both name boxes were edited for the
        /// same radio, the one typed here wins (deterministic, and this box is
        /// only editable while connected — the more deliberate act).
        /// </summary>
        private void CommitSetupRadioNameIfDirty(System.Collections.Generic.List<string> applied,
            System.Collections.Generic.List<string> failed)
        {
            if (!_setupNameEdited || SetupRadioNameBox == null) return;
            bool connected = _rig != null && _rig.IsConnected;
            // Typed for another radio: not offered to this one. The receipt
            // says so when a name was typed (batch 36 words, J5), as the Set
            // name now button does: the guard is the same one, reached the
            // same way, when the held radio's identity moved since the last
            // refresh of the box. An emptied box was never a name to send, as
            // for the radio it was typed for.
            if (SetupNameTypedForAnotherRadio())
            {
                bool typed = (SetupRadioNameBox.Text?.Trim() ?? string.Empty).Length > 0;
                ForgetSetupNameEdit();
                RefreshRadioNameField(connected);
                if (typed) failed.Add(Lexicon.Get("settings.radio.name.not_sent_other_radio"));
                return;
            }

            string newName = SetupRadioNameBox.Text?.Trim() ?? string.Empty;

            // The radio dropped after the name was typed (repair 4, Codex's
            // recheck). The name lives in the radio, and nothing in the app
            // keeps a radio-side change for the radio's return once this
            // window closes, so it is filed as not done: the receipt says so
            // instead of "Settings saved.", and Apply leaves it in the box,
            // still the operator's, to send when that radio is back.
            if (!connected)
            {
                if (newName.Length > 0)
                    failed.Add(Lexicon.Get("settings.radio.name.not_sent_no_radio"));
                return;
            }
            if (newName.Length == 0 || newName == _rig!.RadioNickname)
            {
                ForgetSetupNameEdit();
                if (newName.Length == 0) RefreshRadioNameField(connected: true);
                return;
            }

            if (_rig!.RenameRadio(newName))
            {
                applied.Add(Lexicon.Get("settings.radio.name.renamed", ("newName", newName)));
                ForgetSetupNameEdit();
                RefreshRadioNameField(connected: true);
            }
            else
            {
                failed.Add(Lexicon.Get("settings.radio.name.rename_failed_note"));   // #1088: not done
            }
            ForgetSetupNameEdit();
        }

        /// <summary>
        /// Keep the name box tracking the radio's actual name. Skipped while the
        /// user is typing in it — the status refresh runs on several triggers
        /// (address changes, registration completing) and clobbering a
        /// half-typed name would be rude — and while a typed name waits for OK
        /// or Apply, focus elsewhere or not: Tab away, a drop and a reconnect
        /// of the same radio keep it (#1355 repair 2, Codex's B2). A name typed
        /// for a different radio is put back to this radio's name, silently;
        /// and a box holding a different radio's name is refilled even with
        /// focus inside it, so a clean box never shows the old radio's name
        /// (repair 4).
        /// </summary>
        private void RefreshRadioNameField(bool connected)
        {
            if (SetupRadioNameBox == null) return;

            SetupRadioNameBox.IsEnabled = connected;
            SetupApplyNameButton.IsEnabled = connected;

            if (SetupNameTypedForAnotherRadio())
                ForgetSetupNameEdit();
            if (_setupNameEdited) return;

            string shownFor = RadioIdentity(_rig);
            bool anotherRadiosName = !string.Equals(_setupNameShownFor, shownFor, StringComparison.OrdinalIgnoreCase);
            if (SetupRadioNameBox.IsKeyboardFocusWithin && !anotherRadiosName) return;

            _fillingSetupName = true;
            try { SetupRadioNameBox.Text = connected ? _rig!.RadioNickname : string.Empty; }
            finally { _fillingSetupName = false; }
            _setupNameShownFor = shownFor;
        }

        /// <summary>
        /// Push the typed name to the radio. The name is stored in the radio
        /// itself and flows back through discovery, so it is what the radio
        /// list and SmartLink show from now on. Works over any connection type
        /// — renaming is a plain command, unlike registration.
        /// </summary>
        private void SetupApplyNameButton_Click(object sender, RoutedEventArgs e)
        {
            if (_rig == null || !_rig.IsConnected)
            {
                ScreenReaderOutput.Speak(Lexicon.Get("settings.no_radio_connected"),
                    VerbosityLevel.Terse, interrupt: true);
                return;
            }
            // The commit's own guard (repair 4): a name typed for another
            // radio is never sent to this one; the box shows this radio's name.
            // The press is answered, once, so the name's disappearance is
            // explained (batch 36 words, J5).
            if (SetupNameTypedForAnotherRadio())
            {
                ForgetSetupNameEdit();
                RefreshRadioNameField(connected: true);
                ScreenReaderOutput.Speak(Lexicon.Get("settings.radio.name.not_sent_other_radio"),
                    VerbosityLevel.Terse, interrupt: true,
                    subject: Radios.Speech.SpeechSubject.RadioSetupNameNotSent);
                return;
            }

            string newName = SetupRadioNameBox.Text?.Trim() ?? string.Empty;
            if (newName.Length == 0)
            {
                // An empty name would show as Unknown everywhere — refuse and
                // put the current name back so the box matches reality.
                SetupRadioNameBox.Text = _rig.RadioNickname;
                ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.radio.name.type_one_first"),
                    VerbosityLevel.Terse, interrupt: true);
                SetupRadioNameBox.Focus();
                return;
            }

            if (_rig.RenameRadio(newName))
            {
                // Critical: this is a confirmation of a radio-side change the
                // user cannot see any other way from here.
                ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.radio.name.renamed_spoken", ("newName", newName)),
                    VerbosityLevel.Critical, interrupt: true);
                ForgetSetupNameEdit();
                RefreshRadioNameField(connected: true);
            }
            else
            {
                ScreenReaderOutput.Speak(Lexicon.Get("settings.radio.name.rename_failed_spoken"),
                    VerbosityLevel.Terse, interrupt: true);
            }
        }

        #endregion

        #region Step 2 — SmartLink registration

        /// <summary>
        /// Register the radio to the signed-in SmartLink account.
        ///
        /// The interesting part for a blind operator is the middle of the
        /// handshake: the radio asks for a physical keypress and gives no
        /// indication of its own that a screen reader can see. So every state
        /// change is spoken, and the "key the mic now" state is spoken at Critical
        /// verbosity — if that one is missed, the attempt times out and has to be
        /// started again.
        /// </summary>
        private void SetupRegisterButton_Click(object sender, RoutedEventArgs e)
        {
            if (_rig == null) return;

            var check = _rig.PreflightSmartLinkRegistration();
            if (!check.CanProceed)
            {
                SetupRegisterStatus.Text = check.BlockReason;
                ScreenReaderOutput.Speak(check.BlockReason, VerbosityLevel.Terse, interrupt: true);
                return;
            }

            var confirm = new ConfirmActionDialog(
                Lexicon.Get("settings.radio.register.confirm_title"),
                Lexicon.Get("settings.radio.register.confirm_body",
                    ("accountEmail", check.AccountEmail)),
                check.Warnings,
                question: Lexicon.Get("settings.radio.register.confirm_question"),
                yesLabel: Lexicon.Get("settings.radio.register.confirm_yes"),
                radioModel: _rig.RadioModel);

            if (confirm.ShowDialog() != true)
            {
                SetupRegisterStatus.Text = Lexicon.Get("settings.radio.cancelled_nothing_sent");
                ScreenReaderOutput.Speak(Lexicon.Get("settings.cancelled"), VerbosityLevel.Terse, interrupt: true);
                return;
            }

            // The check the confirmation named is the one sent (#713): a
            // status refresh's preflight meanwhile cannot change its account.
            StartRegistration(register: true, check);
        }

        /// <summary>
        /// Unregister — kept because testing registration end to end needs it, and
        /// hiding a destructive action does not make it less destructive. Guarded
        /// with the plainest warning available: re-registering needs a person at
        /// the radio, so doing this to a radio you cannot reach strands it for good.
        /// </summary>
        private void SetupUnregisterButton_Click(object sender, RoutedEventArgs e)
        {
            if (_rig == null) return;

            var check = _rig.PreflightSmartLinkRegistration();
            if (!check.CanProceed)
            {
                SetupRegisterStatus.Text = check.BlockReason;
                ScreenReaderOutput.Speak(check.BlockReason, VerbosityLevel.Terse, interrupt: true);
                return;
            }

            var confirm = new ConfirmActionDialog(
                Lexicon.Get("settings.radio.unregister.confirm_title"),
                Lexicon.Get("settings.radio.unregister.confirm_body",
                    ("accountEmail", check.AccountEmail)),
                new[]
                {
                    Lexicon.Get("settings.radio.unregister.warning_needs_someone_there"),
                    Lexicon.Get("settings.radio.unregister.warning_strands_the_radio"),
                },
                question: Lexicon.Get("settings.radio.unregister.confirm_question"),
                yesLabel: Lexicon.Get("settings.radio.unregister.confirm_yes"),
                radioModel: _rig.RadioModel);

            if (confirm.ShowDialog() != true)
            {
                SetupRegisterStatus.Text = Lexicon.Get("settings.radio.unregister.cancelled");
                ScreenReaderOutput.Speak(Lexicon.Get("settings.cancelled"), VerbosityLevel.Terse, interrupt: true);
                return;
            }

            StartRegistration(register: false, check);
        }

        private void StartRegistration(bool register, FlexBase.RegistrationCheck confirmed)
        {
            if (_rig == null) return;

            SetupRegisterButton.IsEnabled = false;
            SetupUnregisterButton.IsEnabled = false;

            // The hold is asked FIRST (repair two): "Registering. Watch for
            // the prompt to key the microphone." was said and then refused, so
            // a refused press said two sentences and the first was untrue. Held,
            // the send below refuses and says the one sentence.
            if (!_rig.ChangeNothingActive)
            {
                string opening = register
                    ? Lexicon.Get("settings.radio.register.starting")
                    : Lexicon.Get("settings.radio.unregister.starting");
                SetupRegisterStatus.Text = opening;
                ScreenReaderOutput.Speak(opening, VerbosityLevel.Terse, interrupt: true);
            }

            void OnState(string text, bool terminal) => Dispatcher.Invoke(() =>
            {
                // After the window closes (#975 item 4): no control is written
                // and nothing is refreshed, but the prompt and the verdict are
                // still spoken, as the firmware watcher speaks after a close.
                // Nothing here may throw: a throwing callback would stop a
                // server retry from being scheduled.
                bool closed = _radioSetupClosed;
                if (!closed) SetupRegisterStatus.Text = text;

                // The key-the-mic prompt must not be missed (ignore it and the
                // attempt times out) — and neither may a terminal verdict. Live
                // lesson 2026-08-04: the radio went WaitingForPTT -> FailedPTT in
                // the same millisecond (PTT line read as already active), and the
                // Terse failure speech got lost — the operator heard nothing at
                // all after "Registering".
                bool keyNow = text.Contains("key the microphone", StringComparison.OrdinalIgnoreCase);
                ScreenReaderOutput.Speak(
                    text,
                    keyNow || terminal ? VerbosityLevel.Critical : VerbosityLevel.Terse,
                    interrupt: true);

                if (terminal && !closed)
                {
                    RefreshSetupStatuses();
                    RefreshReachabilityStatus();
                }
            });

            var sent = register ? _rig.BeginSmartLinkRegistration(confirmed, OnState) : _rig.BeginSmartLinkUnregistration(confirmed, OnState);
            if (sent == GuardedOutcome.Refused)
            {
                // The change-nothing hold refused it and has said so, naming
                // the setting. The status line carries the same sentence, and
                // nothing more is spoken (#486). The other steps and the
                // buttons are refreshed FIRST, without starting a new check,
                // and the reason written after: the refresh rewrites this line,
                // so in the old order the re-readable copy was gone at once
                // (repair one).
                RefreshSetupStatuses(startARegistrationCheck: false);
                SetupRegisterStatus.Text = FlexBase.HoldRefusalSentence("settings.guard.action.registration");
            }
            else if (sent == GuardedOutcome.Skipped)
            {
                // The operator closed the SmartLink sign-in the command needed
                // (#1244). "Login cancelled" has been said; nothing broke, so
                // no "could not send" and no trace-file advice. The steps are
                // refreshed so the status line shows where things stand.
                RefreshSetupStatuses();
            }
            else if (sent != GuardedOutcome.Done)
            {
                SetupRegisterStatus.Text =
                    Lexicon.Get("settings.radio.register.command_not_sent");
                ScreenReaderOutput.Speak(Lexicon.Get("settings.radio.register.command_not_sent_spoken"),
                    VerbosityLevel.Terse, interrupt: true);
                RefreshSetupStatuses();
            }
        }

        #endregion

        #region Step 3 — firmware

        private string _chosenFirmwarePath = string.Empty;
        /// <summary>The serial of the radio the image was chosen for (repair 5).</summary>
        private string _chosenFirmwareFor = string.Empty;

        /// <summary>The firmware attempt this dialog last started and shows; its callbacks alone write the line.</summary>
        private FlexBase.FirmwareAttempt? _firmwareAttempt;

        /// <summary>
        /// True while <paramref name="attempt"/>'s lines belong here: it is the one
        /// this dialog last started, and Settings has not followed the connection
        /// to another radio since (4.3 step 2 repair 4). No radio at all, as while
        /// this one restarts, is not another radio.
        /// </summary>
        private bool ShowsFirmwareAttempt(FlexBase.FirmwareAttempt? attempt)
        {
            if (attempt == null || !ReferenceEquals(_firmwareAttempt, attempt)) return false;
            string shown = RadioIdentity(_rig);
            return shown.Length == 0 || string.Equals(shown, attempt.RadioSerial, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Send is offered for a chosen image on a connected LAN radio that no
        /// firmware attempt holds. The one place that decides it; also asked every
        /// second by the connection follow, so Send comes back whenever an attempt
        /// really ends, even one whose watch had already timed out or that an
        /// earlier Settings window started (repair 4). An image chosen for one
        /// radio is dropped, and its line with it, once another is shown (repair
        /// 5); no radio at all, as during a restart, is not another.
        /// </summary>
        private void UpdateSendFirmwareButton()
        {
            if (SetupSendFirmwareButton == null) return;
            string shown = RadioIdentity(_rig);
            if (_chosenFirmwarePath.Length > 0 && shown.Length > 0
                && !string.Equals(shown, _chosenFirmwareFor, StringComparison.OrdinalIgnoreCase))
            {
                _chosenFirmwarePath = string.Empty;
                SetupFirmwareFileText.Text = string.Empty;
            }
            SetupSendFirmwareButton.IsEnabled = _rig != null && _rig.IsConnected && !_rig.IsWanConnection
                && !string.IsNullOrEmpty(_chosenFirmwarePath) && !_rig.FirmwareUpdateInProgress;
        }

        /// <summary>
        /// Report where the radio's firmware stands relative to what this build of
        /// FlexLib expects.
        ///
        /// Worth being careful with the wording here. FlexLib demands an exact
        /// version match and labels anything else as needing an update — but it
        /// never refuses to connect over it, and JJ Flex does not either. So a
        /// mismatch is reported as information, not as a failure, and the option to
        /// silence it is offered rather than a demand to fix it.
        /// </summary>
        private void RefreshFirmwareStatus()
        {
            if (SetupFirmwareStatus == null) return;

            UpdateSendFirmwareButton();

            if (_rig == null || !_rig.IsConnected)
            {
                SetupFirmwareStatus.Text = Lexicon.Get("settings.radio.waiting_on_step_1");
                SetupGetFirmwareButton.IsEnabled = false;
                SetupChooseFirmwareButton.IsEnabled = false;
                SetupSuppressVersionWarningButton.Visibility = Visibility.Collapsed;
                return;
            }

            bool local = !_rig.IsWanConnection;
            SetupGetFirmwareButton.IsEnabled = local;
            SetupChooseFirmwareButton.IsEnabled = local;

            var (parts, showSuppress) = FirmwareStatusSentences(_rig.RadioFirmwareVersion, _rig.IsInRecoveryState,
                FlexBase.FirmwareVersionCheckBypassed, _rig.FirmwareDiffersFromLibraryExpectation, local);
            SetupSuppressVersionWarningButton.Visibility = showSuppress ? Visibility.Visible : Visibility.Collapsed;
            SetupFirmwareStatus.Text = string.Join(" ", parts);
        }

        /// <summary>
        /// The connected radio's firmware sentences, in order, and whether the
        /// button that silences the version warning is shown. Pure, so every
        /// branch is testable without a window.
        /// </summary>
        /// <remarks>
        /// An UNREPORTED version (<paramref name="running"/> empty, the radio's
        /// version 0) is neither a match nor a difference: only the unreported
        /// sentence is said (#1071 rider, from Codex's check). Until then the
        /// difference test read false for an unknown version and the line went
        /// on to say the firmware matched what the library expects, a match
        /// nobody had established.
        /// </remarks>
        internal static (List<string> Parts, bool ShowSuppress) FirmwareStatusSentences(
            string running, bool inRecovery, bool bypassed, bool differs, bool local)
        {
            bool unreported = string.IsNullOrEmpty(running);
            var parts = new List<string>
            {
                unreported
                    ? Lexicon.Get("settings.radio.firmware.version_unreported")
                    : Lexicon.Get("settings.radio.firmware.running", ("running", running))
            };

            if (inRecovery)
                parts.Add(Lexicon.Get("settings.radio.firmware.in_recovery"));

            bool showSuppress = false;
            if (bypassed)
                parts.Add(Lexicon.Get("settings.radio.firmware.check_switched_off"));
            else if (unreported)
            {
                // Nothing to compare: no match and no difference is claimed.
            }
            else if (differs)
            {
                parts.Add(Lexicon.Get("settings.radio.firmware.differs_from_library",
                    ("expected", FlexBase.LibraryExpectedFirmwareVersion)));
                showSuppress = true;
            }
            else
                parts.Add(Lexicon.Get("settings.radio.firmware.matches"));

            if (!local)
                parts.Add(Lexicon.Get("settings.radio.firmware.smartlink_cannot_carry"));

            return (parts, showSuppress);
        }

        /// <summary>
        /// Look the radio up in the JJ Flexible firmware catalogue and download
        /// the right image for it.
        ///
        /// "The catalogue isn't published yet" is a normal answer, not a fault —
        /// it is the expected answer on day one — so it reports plainly and points
        /// at the choose-a-file route rather than presenting as an error.
        /// </summary>
        private async void SetupGetFirmwareButton_Click(object sender, RoutedEventArgs e)
        {
            if (_rig == null || !_rig.IsConnected)
            {
                SetupFirmwareFileText.Text = Lexicon.Get("settings.radio.firmware.no_radio");
                ScreenReaderOutput.Speak(Lexicon.Get("settings.no_radio_connected"),
                    VerbosityLevel.Terse, interrupt: true);
                return;
            }

            string model = _rig.RadioModel;
            string chosenFor = RadioIdentity(_rig);
            SetupGetFirmwareButton.IsEnabled = false;
            SetupFirmwareFileText.Text = Lexicon.Get("settings.radio.firmware.looking");
            ScreenReaderOutput.Speak(Lexicon.Get("settings.radio.firmware.looking_spoken"),
                VerbosityLevel.Terse, interrupt: true);

            try
            {
                var catalog = new JJFlexUpdater.Firmware.FirmwareCatalog();
                var manifest = await catalog.FetchAsync();
                var image = JJFlexUpdater.Firmware.FirmwareCatalog.BestImageFor(manifest, model, _rig.RadioIsBigBend);

                if (image == null)
                {
                    SetupFirmwareFileText.Text =
                        Lexicon.Get("settings.radio.firmware.none_for_model", ("model", model));
                    ScreenReaderOutput.Speak(Lexicon.Get("settings.radio.firmware.none_for_model_spoken"),
                        VerbosityLevel.Terse, interrupt: true);
                    return;
                }

                string running = _rig.RadioFirmwareVersion;
                if (!string.IsNullOrEmpty(running)
                    && JJFlexUpdater.Firmware.FirmwareCatalog.CompareVersions(image.Version, running) <= 0)
                {
                    SetupFirmwareFileText.Text =
                        Lexicon.Get("settings.radio.firmware.up_to_date",
                            ("running", running), ("version", image.Version));
                    ScreenReaderOutput.Speak(Lexicon.Get("settings.radio.firmware.up_to_date_spoken"),
                        VerbosityLevel.Terse, interrupt: true);
                    return;
                }

                // Advisory only. Getting a stepping-stone requirement wrong in
                // either direction is worse than telling the user what we know.
                if (!string.IsNullOrWhiteSpace(image.MinVersionForDirectUpdate)
                    && !string.IsNullOrEmpty(running)
                    && JJFlexUpdater.Firmware.FirmwareCatalog.CompareVersions(running, image.MinVersionForDirectUpdate) < 0)
                {
                    SetupFirmwareFileText.Text =
                        Lexicon.Get("settings.radio.firmware.stepping_stone",
                            ("version", image.Version),
                            ("minVersion", image.MinVersionForDirectUpdate),
                            ("running", running));
                    // Speak the reason itself, not "see the message" — the
                    // information reaching the ear is the whole point.
                    ScreenReaderOutput.Speak(
                        Lexicon.Get("settings.radio.firmware.stepping_stone_spoken",
                            ("version", image.Version),
                            ("minVersion", image.MinVersionForDirectUpdate),
                            ("running", running)),
                        VerbosityLevel.Terse, interrupt: true);
                }

                string dir = System.IO.Path.Combine(
                    Radios.RadioConfig.AppDataRoot, "firmware");

                // Drive a real ProgressBar and let the screen reader report it the
                // way the user configured. No spoken percentages: NVDA already
                // has a progress-bar setting (beep / speak / both / off), and the
                // app announcing its own percentages both overrides that choice
                // and interrupts other speech to do it.
                SetupFirmwareProgress.Visibility = Visibility.Visible;
                SetupFirmwareProgressText.Visibility = Visibility.Visible;
                SetupFirmwareProgress.IsIndeterminate = false;
                SetupFirmwareProgress.Value = 0;
                SetupFirmwareProgressText.Text = Lexicon.Get("settings.radio.firmware.download_starting");

                string path;
                try
                {
                    path = await catalog.DownloadAsync(image, dir, onProgress: (read, total) =>
                        Dispatcher.BeginInvoke(() =>
                        {
                            if (total.HasValue && total.Value > 0)
                            {
                                SetupFirmwareProgress.IsIndeterminate = false;
                                SetupFirmwareProgress.Value = (double)read / total.Value * 100.0;
                                SetupFirmwareProgressText.Text =
                                    Lexicon.Get("settings.radio.firmware.download_progress",
                                        ("read", (read / 1024.0 / 1024.0).ToString("F1")),
                                        ("total", (total.Value / 1024.0 / 1024.0).ToString("F1")));
                            }
                            else
                            {
                                // No Content-Length: an indeterminate bar is honest,
                                // a fake percentage is not.
                                SetupFirmwareProgress.IsIndeterminate = true;
                                SetupFirmwareProgressText.Text =
                                    Lexicon.Get("settings.radio.firmware.download_progress_no_total",
                                        ("read", (read / 1024.0 / 1024.0).ToString("F1")));
                            }
                        }));
                }
                finally
                {
                    SetupFirmwareProgress.Visibility = Visibility.Collapsed;
                    SetupFirmwareProgressText.Visibility = Visibility.Collapsed;
                }

                _chosenFirmwarePath = path;
                _chosenFirmwareFor = chosenFor;
                var check = _rig.PreflightFirmwareUpdate(path, image.Sha256);
                if (!check.CanProceed)
                {
                    _chosenFirmwarePath = string.Empty;
                    UpdateSendFirmwareButton();
                    SetupFirmwareFileText.Text = check.BlockReason;
                    ScreenReaderOutput.Speak(check.BlockReason, VerbosityLevel.Terse, interrupt: true);
                    return;
                }

                UpdateSendFirmwareButton();
                SetupFirmwareFileText.Text =
                    Lexicon.Get("settings.radio.firmware.downloaded",
                        ("version", image.Version),
                        ("megabytes", (check.SizeBytes / 1024.0 / 1024.0).ToString("F1")));
                ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.radio.firmware.downloaded_spoken", ("version", image.Version)),
                    VerbosityLevel.Terse, interrupt: true);
            }
            catch (JJFlexUpdater.Net.UpdaterFetchException ex)
            {
                JJTrace.Tracing.TraceLine($"SetupGetFirmware: {ex.Message}", System.Diagnostics.TraceLevel.Warning);
                SetupFirmwareFileText.Text =
                    Lexicon.Get("settings.radio.firmware.list_unreachable");
                ScreenReaderOutput.Speak(Lexicon.Get("settings.radio.firmware.list_unreachable_spoken"),
                    VerbosityLevel.Terse, interrupt: true);
            }
            catch (Exception ex)
            {
                JJTrace.Tracing.TraceLine($"SetupGetFirmware: {ex.Message}", System.Diagnostics.TraceLevel.Error);
                SetupFirmwareFileText.Text = Lexicon.Get("settings.radio.firmware.download_failed");
                ScreenReaderOutput.Speak(Lexicon.Get("settings.radio.firmware.download_failed_spoken"),
                    VerbosityLevel.Terse, interrupt: true);
            }
            finally
            {
                SetupGetFirmwareButton.IsEnabled = _rig != null && _rig.IsConnected && !_rig.IsWanConnection;
            }
        }

        private void SetupChooseFirmwareButton_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = Lexicon.Get("settings.radio.firmware.choose_file_title"),
                Filter = Lexicon.Get("settings.radio.firmware.choose_file_filter"),
                CheckFileExists = true,
            };

            if (dlg.ShowDialog() != true)
            {
                ScreenReaderOutput.Speak(Lexicon.Get("settings.cancelled"), VerbosityLevel.Terse, interrupt: true);
                return;
            }

            _chosenFirmwarePath = dlg.FileName;
            _chosenFirmwareFor = RadioIdentity(_rig);

            // Run the preflight straight away rather than at send time. Hashing a
            // 60 MB image takes a moment, and finding out it is the wrong file is
            // much better here than after committing to an update.
            var check = _rig?.PreflightFirmwareUpdate(_chosenFirmwarePath);
            if (check == null)
            {
                SetupFirmwareFileText.Text = Lexicon.Get("settings.radio.firmware.no_radio");
                ScreenReaderOutput.Speak(Lexicon.Get("settings.no_radio_connected"),
                    VerbosityLevel.Terse, interrupt: true);
                return;
            }

            if (!check.CanProceed)
            {
                _chosenFirmwarePath = string.Empty;
                UpdateSendFirmwareButton();
                SetupFirmwareFileText.Text = check.BlockReason;
                ScreenReaderOutput.Speak(check.BlockReason, VerbosityLevel.Terse, interrupt: true);
                return;
            }

            UpdateSendFirmwareButton();
            string mb = (check.SizeBytes / 1024.0 / 1024.0).ToString("F1");
            SetupFirmwareFileText.Text =
                Lexicon.Get("settings.radio.firmware.chosen",
                    ("fileName", check.FileName),
                    ("megabytes", mb),
                    ("checksum", check.ActualSha256));
            ScreenReaderOutput.Speak(
                Lexicon.Get("settings.radio.firmware.chosen_spoken", ("fileName", check.FileName)),
                VerbosityLevel.Terse, interrupt: true);
        }

        private void SetupSendFirmwareButton_Click(object sender, RoutedEventArgs e)
        {
            if (_rig == null || string.IsNullOrEmpty(_chosenFirmwarePath)) return;

            // Re-run the preflight. The radio may have started transmitting or
            // picked up another client since the file was chosen, and both matter.
            var check = _rig.PreflightFirmwareUpdate(_chosenFirmwarePath);
            if (!check.CanProceed)
            {
                SetupFirmwareFileText.Text = check.BlockReason;
                ScreenReaderOutput.Speak(check.BlockReason, VerbosityLevel.Terse, interrupt: true);
                return;
            }

            var warnings = new List<string>(check.Warnings)
            {
                Lexicon.Get("settings.radio.firmware.warning_do_not_interrupt"),
                Lexicon.Get("settings.radio.firmware.warning_unreachable_while_updating"),
            };

            var confirm = new ConfirmActionDialog(
                Lexicon.Get("settings.radio.firmware.send_confirm_title"),
                Lexicon.Get("settings.radio.firmware.send_confirm_body",
                    ("fileName", check.FileName),
                    ("megabytes", (check.SizeBytes / 1024.0 / 1024.0).ToString("F1"))),
                warnings,
                question: Lexicon.Get("settings.radio.firmware.send_confirm_question"),
                yesLabel: Lexicon.Get("settings.radio.firmware.send_confirm_yes"),
                radioModel: _rig.RadioModel);

            if (confirm.ShowDialog() != true)
            {
                SetupFirmwareFileText.Text = Lexicon.Get("settings.radio.cancelled_nothing_sent");
                ScreenReaderOutput.Speak(Lexicon.Get("settings.cancelled"), VerbosityLevel.Terse, interrupt: true);
                return;
            }

            // Captured before the send: once the radio drops off the network the
            // connection is gone and this cannot be read again.
            string previousVersion = _rig.RadioFirmwareVersion;

            // Every callback below acts only for the attempt this press started,
            // and only while its radio is the one shown (repairs 3 and 4). They
            // run on this thread, so never before this handler has returned.
            FlexBase.FirmwareAttempt? mine = null;
            var started = _rig.BeginFirmwareUpdate(_chosenFirmwarePath, out mine,
                onTransferFault: detail => Dispatcher.BeginInvoke(() =>
                {
                    if (!ShowsFirmwareAttempt(mine)) return;
                    // A fault once the image may have started to move. Spoken
                    // announcement comes from FlexBase; this is the text for
                    // whoever still has the dialog open. The watcher keeps
                    // running and will report what version the radio returns on.
                    // A send refused before anything moved never comes here: the
                    // watcher ends with its sentence instead (repair 2).
                    if (SetupFirmwareFileText == null) return;
                    SetupFirmwareFileText.Text =
                        Lexicon.Get("settings.radio.firmware.transfer_fault", ("detail", detail));
                }));
            // Refused on the spot (a missing image, a command this machine would
            // not send): FlexBase has already said so, and "sending" must not be
            // said over it, nor a watch started on a radio sent nothing.
            if (mine != null) _firmwareAttempt = mine;
            string? refusedAtOnce = FlexBase.NotSentSentence(mine?.Outcome);
            if (refusedAtOnce != null)
            {
                // Over already, so Send stays as it was and a retry is possible.
                SetupFirmwareFileText.Text = refusedAtOnce;
            }
            else if (mine != null)
            {
                SetupFirmwareFileText.Text =
                    Lexicon.Get("settings.radio.firmware.sending");
                ScreenReaderOutput.Speak(
                    Lexicon.Get("settings.radio.firmware.sending_spoken"),
                    VerbosityLevel.Critical, interrupt: true);

                // FlexLib cannot say whether the radio installed anything, so
                // watch the radio instead of waiting to be told. The watcher
                // outlives this dialog on purpose: the answer arrives minutes
                // later and the user should not have to sit on this tab to hear
                // it. A send refused later, before anything moved, ends the watch
                // with its own sentence as the last line (repair 2).
                _ = _rig.WatchFirmwareUpdateAsync(
                    mine,
                    previousVersion,
                    onProgress: p => Dispatcher.BeginInvoke(() =>
                    {
                        // The dialog may be gone by now; the spoken announcement
                        // from the watcher is the part that always lands. A line
                        // from an attempt or a radio this dialog no longer shows is
                        // dropped.
                        if (SetupFirmwareFileText == null) return;
                        if (!ShowsFirmwareAttempt(mine)) return;
                        SetupFirmwareFileText.Text = p.Message;
                        if (p.IsTerminal)
                        {
                            RefreshFirmwareStatus();
                            RefreshSetupStatuses();
                        }
                    }),
                    speakResult: true);
                // Off while the attempt holds the radio.
                UpdateSendFirmwareButton();
            }
            else if (started == GuardedOutcome.Refused)
            {
                // The change-nothing hold refused it and has said so; the line
                // carries the same sentence, and nothing more is spoken (#486).
                SetupFirmwareFileText.Text = FlexBase.HoldRefusalSentence("settings.guard.action.firmware");
            }
            else if (_rig.LastFirmwareStartRefusal != null)
            {
                // An attempt still holds this radio, or the image is for another
                // family of radio: Begin has said so, and the line carries the
                // same sentence (repairs 3 and 5).
                SetupFirmwareFileText.Text = _rig.LastFirmwareStartRefusal;
            }
            else
            {
                var (line, spoken) = FirmwareSendNotStarted(_rig.IsWanConnection);
                SetupFirmwareFileText.Text = line;
                if (spoken != null)
                    ScreenReaderOutput.Speak(spoken, VerbosityLevel.Terse, interrupt: true);
            }
        }

        /// <summary>
        /// What the line says, and what is spoken, when a firmware send the
        /// operator confirmed did not start for a reason other than the hold.
        /// </summary>
        /// <remarks>
        /// Over SmartLink the send was refused at the write
        /// (<c>FlexBase.BeginFirmwareUpdate</c>, reached only when the
        /// connection became SmartLink while the confirmation was open: the
        /// preflight refuses it before). That refusal has already spoken its
        /// reason, so the line carries the same reason and nothing more is
        /// spoken. "Could not send the firmware", spoken with an interrupt,
        /// used to follow it and cut the reason off (#486, #1022).
        /// </remarks>
        internal static (string Line, string? Spoken) FirmwareSendNotStarted(bool overSmartLink)
            => overSmartLink
                ? (Lexicon.Get("settings.radio.firmware.smartlink_cannot_carry"), null)
                : (Lexicon.Get("settings.radio.firmware.send_failed"),
                   Lexicon.Get("settings.radio.firmware.send_failed_spoken"));

        private void SetupSuppressVersionWarningButton_Click(object sender, RoutedEventArgs e)
        {
            string path = FlexBase.CreateFirmwareVersionCheckBypass();
            if (string.IsNullOrEmpty(path))
            {
                SetupFirmwareFileText.Text = Lexicon.Get("settings.radio.firmware.bypass_write_failed");
                ScreenReaderOutput.Speak(Lexicon.Get("settings.radio.firmware.bypass_write_failed_spoken"),
                    VerbosityLevel.Terse, interrupt: true);
                return;
            }

            SetupFirmwareFileText.Text =
                Lexicon.Get("settings.radio.firmware.bypass_done");
            ScreenReaderOutput.Speak(Lexicon.Get("settings.radio.firmware.bypass_done_spoken"),
                VerbosityLevel.Terse, interrupt: true);
            RefreshFirmwareStatus();
        }

        #endregion

        #region Steps 5 to 7

        /// <summary>
        /// Step 5 hands off to the Network category rather than duplicating the
        /// port and connection-mode controls. Moving focus (not just selecting)
        /// is what makes this work with a screen reader — otherwise the
        /// category changes silently and the user is left reading the old one.
        /// </summary>
        /// <remarks>
        /// The focus TARGET moved with the category list (Sprint 32 Track G,
        /// task #134). It was <c>tab.Focus()</c>, which worked because the tab
        /// strip was a real focusable visual; the strip is templated away now,
        /// so that call would silently do nothing and this button would look
        /// broken to precisely the operator it exists for. FocusCategory lands
        /// on the list row instead and announces the same way.
        /// </remarks>
        private void SetupGoToNetworkButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in SettingsTabs.Items)
            {
                if (item is TabItem tab && (tab.Header as string) == "Network")
                {
                    SettingsTabs.SelectedItem = tab;
                    FocusCategory();
                    // DELETED: the focus change raises a UIA event and the
                    // screen reader announces the category name and its
                    // position itself. Speaking "Network settings." raced that
                    // announcement for the same instant and won, replacing a
                    // fuller message with a shorter one.
                    return;
                }
            }
        }

        /// <summary>
        /// Step 6 runs the same SmartLink probe as the Network tab's Test network
        /// button, then folds the result into this step's status line so the
        /// checklist stays the single place to read.
        /// </summary>
        private async void SetupTestNetworkButton_Click(object sender, RoutedEventArgs e)
        {
            if (_rig == null)
            {
                SetupTestLine.Show(Lexicon.Get("settings.radio.check.no_radio_selected"));
                ScreenReaderOutput.Speak(Lexicon.Get("settings.radio.check.no_radio_selected_spoken"),
                    VerbosityLevel.Terse, interrupt: true);
                return;
            }

            // The Network tab's flow, with this step's words (the tiers work,
            // Track C): the gate, then the punched-session warning (QB Track D
            // item 7: on a hole-punched session this probe can drop the live
            // connection, so warn and confirm, never a silent gate), then the
            // test through this radio's own brokering account or not at all.
            // NARROWED by Track C: this step used to probe the SELECTED radio
            // through the active session with no radio connected. With no
            // radio of ours connected nothing warns before a radio-wide probe
            // of a radio someone else may be on, so it now waits on the same
            // switched-off gate as the Network tab.
            var report = await RunNetworkTestFlow(SetupTestLine, SetupTestWords);
            if (report != null) RefreshReachabilityStatus();
        }

        private static readonly NetworkTestWords SetupTestWords = new(
            "settings.radio.check.running", "settings.radio.check.running_spoken", "settings.radio.check.punched_declined",
            "settings.radio.check.failed", "settings.radio.check.failed_spoken",
            "settings.radio.check.did_not_finish", "settings.radio.check.did_not_finish_spoken");

        /// <summary>
        /// Step 7 shares the reboot flow with the hotkey binding in globals.vb via
        /// <see cref="RadioMaintenance"/> — same confirmation, same naming of the
        /// other stations about to be dropped, same absence of a presence gate.
        /// </summary>
        private void SetupRebootButton_Click(object sender, RoutedEventArgs e)
        {
            if (RadioMaintenance.RebootWithConfirmation(_rig, OnRebootInitiated))
            {
                SetupRestartStatus.Text =
                    Lexicon.Get("settings.radio.restart.started");
            }
        }

        #endregion

        #region Network tab — reachability, private-IP enforcement

        // QB Track C: the account-level hole-punch port editor that lived here
        // (HolePunchPortBox + random/clear/save) is gone. It wrote the CLIENT
        // punch port into SmartLinkAccount.ConfiguredListenPort — the same slot
        // the port-forward Apply writes the RADIO-side forwarded port into. One
        // field, two meanings. The punch port now lives in the per-radio
        // profile (Radios tab, RadioConfig.FixedHolePunchPort); the account
        // field keeps only the forwarded-port meaning. Legacy values written by
        // the old editor are still honored by sendRemoteConnect's fallback.

        private void LoadEnforcePrivateIpIntoUi()
        {
            if (EnforcePrivateIpCheck != null && _rig != null && _rig.IsConnected)
            {
                _suppressPrivateIpAnnouncement = true;
                try { EnforcePrivateIpCheck.IsChecked = _rig.EnforcePrivateIPConnections; }
                finally { _suppressPrivateIpAnnouncement = false; }
            }
        }

        private void RefreshReachabilityButton_Click(object sender, RoutedEventArgs e)
        {
            RefreshReachabilityStatus();
            ScreenReaderOutput.Speak(ReachabilityStatusText.Text, VerbosityLevel.Terse, interrupt: true);
        }

        /// <summary>
        /// Build the "what the radio reports" readout. Written as sentences rather
        /// than a field list because it is read aloud — "hole-punch: true" tells a
        /// listener much less than a sentence saying what that means for them.
        /// </summary>
        private void RefreshReachabilityStatus()
        {
            if (ReachabilityStatusText == null) return;

            if (_rig == null || !_rig.IsConnected)
            {
                ReachabilityStatusText.Text = Lexicon.Get("settings.network.reachability.no_radio");
                if (EnforcePrivateIpCheck != null) EnforcePrivateIpCheck.IsEnabled = false;
                return;
            }

            if (EnforcePrivateIpCheck != null) EnforcePrivateIpCheck.IsEnabled = true;

            var parts = new List<string>
            {
                _rig.IsWanConnection
                    ? Lexicon.Get("settings.network.reachability.via_smartlink")
                    : Lexicon.Get("settings.network.reachability.direct")
            };

            // The forwarding and port sentences read ONE decision (#1065,
            // repairs 2 and 3): the flag and both ports from one immutable
            // record of a SmartLink list (never the connected radio object's
            // fields), and what state that evidence is in. Only a current list
            // is said as what SmartLink sees now. A current list that left the
            // radio out, and no current list at all, are told apart and say
            // only that; a radio no list ever described gets no SmartLink
            // sentence at all.
            var reachable = _rig.RadioReachablePorts;
            switch (reachable.Evidence)
            {
                case ReachabilityEvidence.CurrentList:
                    parts.Add(reachable.ForwardingOn
                        ? Lexicon.Get("settings.network.reachability.forward_seen")
                        : Lexicon.Get("settings.network.reachability.forward_not_seen"));
                    int tls = reachable.TlsPort;
                    int udp = reachable.UdpPort;
                    if (tls > 0 || udp > 0)
                    {
                        parts.Add(Lexicon.Get("settings.network.reachability.public_ports",
                            ("tls", tls > 0 ? tls.ToString()
                                : Lexicon.Get("settings.network.reachability.port_none")),
                            ("udp", udp > 0 ? udp.ToString()
                                : Lexicon.Get("settings.network.reachability.port_none"))));
                    }
                    break;
                case ReachabilityEvidence.OmittedFromCurrentList:
                    parts.Add(Lexicon.Get("settings.network.reachability.not_listed_now"));
                    break;
                case ReachabilityEvidence.NoCurrentList:
                    parts.Add(Lexicon.Get("settings.network.reachability.no_current_list"));
                    break;
                default:
                    break;
            }

            if (_rig.ConnectedByHolePunch) // the method used, not the radio's flag (the tiers work)
            {
                parts.Add(Lexicon.Get("settings.network.reachability.needs_hole_punch"));
            }
            else
            {
                parts.Add(Lexicon.Get("settings.network.reachability.no_hole_punch_needed"));
            }

            int last = _rig.LastHolePunchPort;
            parts.Add(last > 0
                ? Lexicon.Get("settings.network.reachability.last_hole_punch_port", ("last", last))
                : Lexicon.Get("settings.network.reachability.no_last_hole_punch"));

            ReachabilityStatusText.Text = string.Join(" ", parts);
        }

        private void EnforcePrivateIpCheck_Click(object sender, RoutedEventArgs e)
        {
            if (_suppressPrivateIpAnnouncement) return;

            if (_rig == null || !_rig.IsConnected)
            {
                ScreenReaderOutput.Speak(Lexicon.Get("settings.no_radio_connected"),
                    VerbosityLevel.Terse, interrupt: true);
                return;
            }

            bool wanted = EnforcePrivateIpCheck.IsChecked == true;
            _rig.EnforcePrivateIPConnections = wanted;

            // Read the value back rather than trusting the click. The radio is the
            // authority here, and a toggle that reports the state the user asked
            // for instead of the state that exists is the exact bug class the
            // DSP-toggle work already fixed once.
            bool actual = _rig.EnforcePrivateIPConnections;
            _suppressPrivateIpAnnouncement = true;
            try { EnforcePrivateIpCheck.IsChecked = actual; }
            finally { _suppressPrivateIpAnnouncement = false; }

            // Under the change-nothing hold the setter has just refused and
            // said so, naming the setting. The read-back above has already
            // snapped the checkbox to the truth; announcing the unchanged
            // state on top would interrupt the one sentence that explains
            // what happened (#403).
            if (_rig.ChangeNothingActive && actual != wanted)
            {
                RefreshReachabilityStatus();
                return;
            }

            ScreenReaderOutput.Speak(
                actual
                    ? Lexicon.Get("settings.network.private_ip.local_only")
                    : Lexicon.Get("settings.network.private_ip.any_address"),
                VerbosityLevel.Terse, interrupt: true);
            RefreshReachabilityStatus();
        }

        #endregion
    }
}
