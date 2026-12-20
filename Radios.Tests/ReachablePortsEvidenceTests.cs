#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using Flex.Smoothlake.FlexLib;
using Radios;
using Radios.SmartLink;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1065, repairs 2 and 3: the Settings Network tab's forwarding and port
    /// sentences read ONE decision, <see cref="FlexBase.RadioReachablePorts"/>,
    /// whose flag and ports come from ONE immutable record of a SmartLink list
    /// (the WAN bank sighting's snapshot) and whose evidence state says whether
    /// a current list backs them, a current list left the radio out, or no
    /// list is current. Codex's LAN states from recheck 1, walked through the
    /// real coordinator, dispatcher and intake:
    /// <list type="bullet">
    /// <item>(A) a local radio no list has described, with a current bank
    /// entry holding a forwarded pair. The tab used to take the flag from the
    /// local object (off) and UDP from the bank, and said "does not see a
    /// forwarded port ... TCP none and UDP 25680".</item>
    /// <item>(B) a local radio a list described, then a fresh list that omits
    /// it. The local object keeps the list's ports and flag, so the tab used to
    /// say "SmartLink sees a forwarded port" while the current list said the
    /// radio was gone.</item>
    /// </list>
    /// And Codex's two SmartLink replays from recheck 2: the connected
    /// SmartLink object and the bank's newest object are different objects
    /// describing different lists once a later list arrives (a dual-homed radio
    /// with SmartLink chosen; a SmartLink-only radio with two lists before the
    /// connect), so repair 2's readout, which took the flag and ports from the
    /// connected object, vouched for an old list as current.
    /// </summary>
    /// <remarks>
    /// Nothing here reaches a network, a radio, a window or a settings tree: a
    /// mock WAN server behind a real session owner and a real coordinator, as
    /// <see cref="SmartLinkListProvenanceTests"/> and
    /// <see cref="PickerAdvertisedPortsIntakeTests"/> do. The ports are distinct
    /// (25678, 25680) so a swap or a default cannot pass.
    /// </remarks>
    [Collection(SmartLinkSingletonCollection.Name)]
    public sealed class ReachablePortsEvidenceTests : IDisposable
    {
        private const string Account = "default-account";
        private const string Listed = "1065-5678-8600-0219";
        private const int Tls = 25678;
        private const int Udp = 25680;
        private const int UpnpTls = 27001;
        private const int UpnpUdp = 27002;

        private readonly SmartLinkSessionCoordinator _original;
        private readonly Func<IReadOnlyList<SmartLinkAccount>>? _originalAccountsHook;
        private readonly Func<SmartLinkAccount, bool, string?>? _originalJwtHook;
        private readonly List<FlexBase> _rigs = new();
        private readonly List<SmartLinkSessionCoordinator> _coordinators = new();

        private static readonly FieldInfo? MyRadioListField =
            typeof(FlexBase).GetField("myRadioList", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly MethodInfo? FindRadioForConnect =
            typeof(FlexBase).GetMethod("findRadioForConnect", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly MethodInfo? FindWanEntry =
            typeof(FlexBase).GetMethod("findWanEntry", BindingFlags.NonPublic | BindingFlags.Static);
        private static readonly MethodInfo? ForgetWanRadiosForAccount =
            typeof(FlexBase).GetMethod("ForgetWanRadiosForAccount", BindingFlags.NonPublic | BindingFlags.Static);

        public ReachablePortsEvidenceTests()
        {
            _original = SmartLinkServices.Coordinator;
            _originalAccountsHook = SmartLinkPresenceService.AccountsHook;
            _originalJwtHook = SmartLinkPresenceService.SilentJwtHook;
            SmartLinkPresenceService.AccountsHook = () => Array.Empty<SmartLinkAccount>();
            SmartLinkPresenceService.SilentJwtHook = (_, __) => null;
        }

        public void Dispose()
        {
            foreach (var rig in _rigs)
            {
                try { rig.theRadio = null; } catch { /* nothing under test depends on it */ }
                try { rig.Dispose(); } catch { /* a test may have disposed it already */ }
            }
            SmartLinkServices.Override(_original);
            SmartLinkPresenceService.AccountsHook = _originalAccountsHook;
            SmartLinkPresenceService.SilentJwtHook = _originalJwtHook;
            foreach (var c in _coordinators)
            {
                try { c.Dispose(); } catch { /* nothing under test depends on the teardown */ }
            }
            ForgetWanRadiosForAccount?.Invoke(null, new object[] { Account, "test teardown" });
        }

        // ------------------------------------------------------------------
        // (A) a local radio no list described, a current bank entry
        // ------------------------------------------------------------------

        /// <summary>
        /// The push arrives while no rig is the intake, so only the WAN bank
        /// hears it; the next rig's connected radio is a local object no list
        /// has described. The positive control comes first: while the bank's
        /// list is current, the radio reads its listed pair with the listed
        /// flag, all from the bank's record. After the session drops, and
        /// again after it reconnects before its new list, the same bank record
        /// reads "no current list", never current and never "left out".
        /// </summary>
        /// <remarks>
        /// The trap is stated: the local object's own flag is off, so a readout
        /// that takes the flag from the connected object and the ports from the
        /// bank reads "forwarding off" beside the bank's forwarded pair, and
        /// the flag assertion goes red.
        /// </remarks>
        [Fact]
        public void A_local_radio_no_list_described_reads_the_banks_flag_and_pair_together_and_no_current_list_after_a_drop()
        {
            var (owner, wan) = NewSession();
            try
            {
                LeaveNoIntake();
                ConnectAndList(owner, wan, ListedWithPorts());
                WaitUntil(() => FlexBase.findCurrentWanRadio(Listed) != null,
                    "Control: the bank never took the push, so this test is not walking state (A).");

                var rig = NewRig();
                var local = Radio.CreateFromIp("FLEX-8600", Listed, "Bench", IPAddress.Parse("192.0.2.65"), "4.2.20.0");
                rig.theRadio = local;
                Assert.Null(local.AdvertisedPorts);
                Assert.False(local.IsPortForwardOn, "the trap is not set: the local object's own flag is on");

                var now = rig.RadioReachablePorts;
                Assert.Equal(ReachabilityEvidence.CurrentList, now.Evidence);
                Assert.True(now.ForwardingOn,
                    "The forwarding flag was not read from the object the ports came from (#1065, Codex's state A).");
                Assert.Equal(Tls, now.TlsPort);
                Assert.Equal(Udp, now.UdpPort);

                owner.Disconnect();
                WaitUntil(() => FlexBase.findCurrentWanRadio(Listed) == null,
                    "the bank's list still read current after the session dropped");

                var after = rig.RadioReachablePorts;
                Assert.Equal(ReachabilityEvidence.NoCurrentList, after.Evidence);
                Assert.True(after.ForwardingOn);
                Assert.Equal(Tls, after.TlsPort);
                Assert.Equal(Udp, after.UdpPort);

                // Reconnected, before its new list: still no current list,
                // and no list has answered without the radio either.
                Reconnect(owner, wan);
                Assert.False(owner.RadioListSnapshot.ArrivedOnTheLiveConnection,
                    "Control: a list already arrived on the new connection, so this is not the reconnected-before-a-list state.");
                Assert.Equal(ReachabilityEvidence.NoCurrentList, rig.RadioReachablePorts.Evidence);
            }
            finally
            {
                owner.Dispose();
            }
        }

        // ------------------------------------------------------------------
        // (B) a local radio a list described, then a fresh list omits it
        // ------------------------------------------------------------------

        /// <summary>
        /// The rig is the intake and holds the radio as a local object; a list
        /// describing it is folded into that object. The positive control: the
        /// same radio on the current list reads its pair, current. Then a fresh
        /// full list leaves it out. The local object keeps the old list's ports
        /// and flag (stated below), and the readout must say a current list
        /// left the radio out, never current, and name no port.
        /// </summary>
        [Fact]
        public void A_local_radio_a_fresh_list_left_out_reads_omitted_not_current()
        {
            var (owner, wan) = NewSession();
            try
            {
                var rig = NewRig();
                rig.EngageSmartLinkPresence();
                var local = SmartLinkRegistrationReplayTests.WanRadio(Listed);
                SetIsWan(local, false);
                RadioListOf(rig).Add(local);
                rig.theRadio = local;

                ConnectAndList(owner, wan, ListedWithPorts());
                WaitUntil(() => local.AdvertisedPorts != null && FlexBase.findCurrentWanRadio(Listed) != null,
                    "Control: the list was never folded into the local object and banked, so this is not state (B).");
                Assert.False(local.IsWan);

                var listed = rig.RadioReachablePorts;
                Assert.Equal(ReachabilityEvidence.CurrentList, listed.Evidence);
                Assert.True(listed.ForwardingOn);
                Assert.Equal(Tls, listed.TlsPort);
                Assert.Equal(Udp, listed.UdpPort);

                wan.RaiseWanRadioRadioListReceived(Array.Empty<Radio>());
                WaitUntil(() => !rig.RadioAvailability(Listed).wan,
                    "the fresh list never took the radio's SmartLink half away");
                Assert.True(owner.IsConnected, "the session dropped, so this is not the fresh-list path");

                // The trap, stated: the local object still carries the old
                // list's fields, which is all the old readout looked at.
                Assert.NotNull(local.AdvertisedPorts);
                Assert.True(local.IsPortForwardOn);
                Assert.Equal(Tls, local.PublicTlsPort);

                var gone = rig.RadioReachablePorts;
                Assert.True(gone.Evidence == ReachabilityEvidence.OmittedFromCurrentList,
                    $"A fresh list left the radio out and the Network tab's evidence read {gone.Evidence}: it would say SmartLink sees a forwarded port the current list does not describe (#1065, Codex's state B), or that no list is current when one has answered.");
                Assert.Equal(0, gone.TlsPort);
                Assert.Equal(0, gone.UdpPort);
            }
            finally
            {
                owner.Dispose();
            }
        }

        // ------------------------------------------------------------------
        // Repair 3: a SmartLink connection, two objects of one serial
        // ------------------------------------------------------------------

        /// <summary>
        /// Codex's first replay (recheck 2): local discovery found the radio
        /// first, a SmartLink list also describes it, and the operator chooses
        /// SmartLink. The connect takes the bank's object, which is not the
        /// picker's row. A later list banks a NEW object and folds its fields
        /// into the row (the local object), so the connected object keeps the
        /// old list's flag and pair. The tab must follow the current list.
        /// </summary>
        [Fact]
        public void A_dual_homed_radio_connected_by_smartlink_follows_the_current_list_after_a_later_list()
        {
            var (owner, wan) = NewSession();
            try
            {
                var rig = NewRig();
                rig.EngageSmartLinkPresence();
                var lanRow = SmartLinkRegistrationReplayTests.WanRadio(Listed);
                SetIsWan(lanRow, false);
                RadioListOf(rig).Add(lanRow);

                var first = ListedWithPorts();
                ConnectAndList(owner, wan, first);
                WaitUntil(() => ReferenceEquals(FlexBase.findCurrentWanRadio(Listed), first) && lanRow.AdvertisedPorts != null,
                    "Control: the first list was never banked and folded into the local row.");

                var selected = SelectForSmartLink(rig);
                Assert.Same(first, selected);
                Assert.NotSame(lanRow, selected);
                rig.theRadio = selected;

                // Positive control: one list, everything agrees.
                Assert.Equal(new ReachablePorts(ReachabilityEvidence.CurrentList, true, Tls, Udp), rig.RadioReachablePorts);

                var later = ListedWithUpnpOnly();
                wan.RaiseWanRadioRadioListReceived(new[] { later });
                WaitUntil(() => ReferenceEquals(FlexBase.findCurrentWanRadio(Listed), later)
                        && ReferenceEquals(lanRow.AdvertisedPorts, later.AdvertisedPorts),
                    "Control: the later list was never banked and folded into the local row.");

                // The trap, stated: the connected object still holds the old list.
                Assert.True(selected.IsPortForwardOn);
                Assert.Equal(Tls, selected.PublicTlsPort);
                Assert.Equal(Udp, selected.PublicUdpPort);

                var now = rig.RadioReachablePorts;
                Assert.True(now == new ReachablePorts(ReachabilityEvidence.CurrentList, false, UpnpTls, UpnpUdp),
                    $"The Network tab's decision read {now} while the current list says forwarding off with UPnP {UpnpTls}/{UpnpUdp}: it vouched for the connected object's old list as current (#1065, Codex's dual-homed replay).");
            }
            finally
            {
                owner.Dispose();
            }
        }

        /// <summary>
        /// Codex's second replay (recheck 2): a SmartLink-only radio, two lists
        /// before the connect. The first list's object becomes the picker's row;
        /// the second is banked and its fields folded into the row; the connect
        /// takes the bank's (second) object. A third list then banks a third
        /// object and folds into the row, leaving the connected object on the
        /// second list's fields.
        /// </summary>
        [Fact]
        public void A_smartlink_only_radio_with_two_lists_before_connecting_follows_the_current_list_after_a_third()
        {
            var (owner, wan) = NewSession();
            try
            {
                var rig = NewRig();
                rig.EngageSmartLinkPresence();

                var first = ListedWithPorts();
                ConnectAndList(owner, wan, first);
                WaitUntil(() => RadioListOf(rig).Contains(first), "Control: the first list's object never became the row.");

                var second = ListedWithPorts();
                wan.RaiseWanRadioRadioListReceived(new[] { second });
                WaitUntil(() => ReferenceEquals(FlexBase.findCurrentWanRadio(Listed), second)
                        && ReferenceEquals(first.AdvertisedPorts, second.AdvertisedPorts),
                    "Control: the second list was never banked and folded into the row.");

                var selected = SelectForSmartLink(rig);
                Assert.Same(second, selected);
                Assert.NotSame(first, selected);
                rig.theRadio = selected;
                Assert.Equal(new ReachablePorts(ReachabilityEvidence.CurrentList, true, Tls, Udp), rig.RadioReachablePorts);

                var third = ListedWithUpnpOnly();
                wan.RaiseWanRadioRadioListReceived(new[] { third });
                WaitUntil(() => ReferenceEquals(FlexBase.findCurrentWanRadio(Listed), third)
                        && ReferenceEquals(first.AdvertisedPorts, third.AdvertisedPorts),
                    "Control: the third list was never banked and folded into the row.");

                Assert.True(selected.IsPortForwardOn);
                Assert.Equal(Tls, selected.PublicTlsPort);

                var now = rig.RadioReachablePorts;
                Assert.True(now == new ReachablePorts(ReachabilityEvidence.CurrentList, false, UpnpTls, UpnpUdp),
                    $"The Network tab's decision read {now} while the current list says forwarding off with UPnP {UpnpTls}/{UpnpUdp}: it vouched for the connected object's old list as current (#1065, Codex's SmartLink-only replay).");
            }
            finally
            {
                owner.Dispose();
            }
        }

        /// <summary>
        /// The SmartLink attempt's <c>Prepare</c> dials a UPnP pair beside a
        /// listed manual pair by rewriting the radio object's kept ports in
        /// place, leaving its forwarding flag as listed. With one list the
        /// connected object IS the bank's object. Neither the rewrite nor a
        /// re-bank of that same rewritten object (as a held list's replay
        /// passes the session's own cached objects) may change what the tab
        /// says the list claims: forwarding on, the manual pair.
        /// </summary>
        [Fact]
        public void A_prepare_style_rewrite_of_the_kept_ports_does_not_change_the_list_claim()
        {
            var (owner, wan) = NewSession();
            try
            {
                var rig = NewRig();
                rig.EngageSmartLinkPresence();
                var listed = ListedWithPorts();
                listed.AdvertisedPorts = new AdvertisedPorts(Tls, Udp, true, UpnpTls, UpnpUdp, false);
                ConnectAndList(owner, wan, listed);
                WaitUntil(() => ReferenceEquals(FlexBase.findCurrentWanRadio(Listed), listed),
                    "Control: the list was never banked.");
                var selected = SelectForSmartLink(rig);
                Assert.Same(listed, selected);
                rig.theRadio = selected;
                var claim = new ReachablePorts(ReachabilityEvidence.CurrentList, true, Tls, Udp);
                Assert.Equal(claim, rig.RadioReachablePorts);

                // As Prepare does for the UPnP method: the pair it dials, in place.
                selected.PublicTlsPort = UpnpTls;
                selected.PublicUdpPort = UpnpUdp;
                Assert.Equal(claim, rig.RadioReachablePorts);

                // The same rewritten object banked again, as a replay of the
                // session's held list does. Control: the bank's snapshot of
                // the KEPT fields really did take the rewrite.
                wan.RaiseWanRadioRadioListReceived(new[] { selected });
                WaitUntil(() => BankRecord(Listed)?.TlsPort == UpnpTls,
                    "Control: the rewritten object was never banked again, so this does not test a re-bank.");
                var after = rig.RadioReachablePorts;
                Assert.True(after == claim,
                    $"After a Prepare-style rewrite and a re-bank the decision read {after}; the list still says forwarding on with the manual pair {Tls}/{Udp} (#1065).");
            }
            finally
            {
                owner.Dispose();
            }
        }

        /// <summary>
        /// On a SmartLink connection the two not-current states are told apart:
        /// the broker session dropping, and reconnecting before its new list,
        /// are NO current list (nothing has answered); a fresh list on the live
        /// connection that leaves the radio out is a current list that OMITS
        /// it. Positive control first: the current list.
        /// </summary>
        [Fact]
        public void A_smartlink_connection_tells_no_current_list_from_a_current_list_that_left_it_out()
        {
            var (owner, wan) = NewSession();
            try
            {
                var rig = NewRig();
                rig.EngageSmartLinkPresence();
                var listed = ListedWithPorts();
                ConnectAndList(owner, wan, listed);
                WaitUntil(() => ReferenceEquals(FlexBase.findCurrentWanRadio(Listed), listed), "Control: the list was never banked.");
                rig.theRadio = SelectForSmartLink(rig);
                Assert.Equal(new ReachablePorts(ReachabilityEvidence.CurrentList, true, Tls, Udp), rig.RadioReachablePorts);

                owner.Disconnect();
                WaitUntil(() => FlexBase.findCurrentWanRadio(Listed) == null, "the bank's list still read current after the session dropped");
                Assert.Equal(ReachabilityEvidence.NoCurrentList, rig.RadioReachablePorts.Evidence);

                Reconnect(owner, wan);
                var snapshot = owner.RadioListSnapshot;
                Assert.True(snapshot.SessionConnected && !snapshot.ArrivedOnTheLiveConnection,
                    "Control: this is not the reconnected-before-its-list state.");
                Assert.Equal(ReachabilityEvidence.NoCurrentList, rig.RadioReachablePorts.Evidence);

                wan.RaiseWanRadioRadioListReceived(Array.Empty<Radio>());
                WaitUntil(() => BankRecord(Listed) == null && owner.RadioListSnapshot.ArrivedOnTheLiveConnection,
                    "the fresh list never took the radio's bank entry away");
                var gone = rig.RadioReachablePorts;
                Assert.True(gone == new ReachablePorts(ReachabilityEvidence.OmittedFromCurrentList, false, 0, 0),
                    $"A fresh list on the live connection left the radio out and the decision read {gone} (#1065: a list that omits the radio is not the same as no list).");
            }
            finally
            {
                owner.Dispose();
            }
        }

        /// <summary>
        /// With the bank emptied under a SmartLink connection (an account
        /// cycle or a forced restart of the radio list does this), the split
        /// is decided by the sessions' own lists, read by the getter: a live
        /// list that still names the radio is not an answer without it (no
        /// current record to read, so no current list is claimed); a dropped
        /// and reconnected session has not answered; a fresh list on the live
        /// connection that leaves the radio out has.
        /// </summary>
        [Fact]
        public void With_the_bank_emptied_the_split_follows_what_the_sessions_have_answered()
        {
            var (owner, wan) = NewSession();
            try
            {
                var rig = NewRig();
                rig.EngageSmartLinkPresence();
                var listed = ListedWithPorts();
                ConnectAndList(owner, wan, listed);
                WaitUntil(() => ReferenceEquals(FlexBase.findCurrentWanRadio(Listed), listed), "Control: the list was never banked.");
                rig.theRadio = SelectForSmartLink(rig);
                Assert.Equal(ReachabilityEvidence.CurrentList, rig.RadioReachablePorts.Evidence);

                Assert.True(ForgetWanRadiosForAccount != null, "FlexBase.ForgetWanRadiosForAccount is not where this test looks for it.");
                ForgetWanRadiosForAccount!.Invoke(null, new object[] { Account, "test: the bank emptied" });
                Assert.Null(BankRecord(Listed));
                Assert.True(owner.RadioListSnapshot.ArrivedOnTheLiveConnection,
                    "Control: the session's list is not live, so this is not the list-still-names-it state.");
                Assert.Equal(new ReachablePorts(ReachabilityEvidence.NoCurrentList, false, 0, 0), rig.RadioReachablePorts);

                owner.Disconnect();
                Reconnect(owner, wan);
                Assert.Equal(ReachabilityEvidence.NoCurrentList, rig.RadioReachablePorts.Evidence);

                wan.RaiseWanRadioRadioListReceived(Array.Empty<Radio>());
                WaitUntil(() => owner.RadioListSnapshot.ArrivedOnTheLiveConnection, "the fresh list never arrived");
                Assert.Equal(ReachabilityEvidence.OmittedFromCurrentList, rig.RadioReachablePorts.Evidence);
            }
            finally
            {
                owner.Dispose();
            }
        }

        // ------------------------------------------------------------------
        // The pure rule
        // ------------------------------------------------------------------

        [Fact]
        public void No_radio_and_a_local_radio_nothing_described_are_unknown()
        {
            Assert.Equal(ReachablePorts.None, FlexBase.ReachablePortsFor(null, null, true, true));
            var bare = Radio.CreateFromIp("FLEX-8600", Listed, "Bench", IPAddress.Parse("192.0.2.66"), "4.2.20.0");
            Assert.Equal(4991, bare.PublicUdpPort);   // the constant that must never be read
            Assert.Equal(ReachablePorts.None, FlexBase.ReachablePortsFor(bare, null, false, false));
            // A list that answered without a radio nothing ever described has
            // nothing "last reported" to withdraw: still unknown.
            Assert.Equal(ReachablePorts.None, FlexBase.ReachablePortsFor(bare, null, false, true));
        }

        [Fact]
        public void A_bank_pair_the_radio_does_not_offer_whole_is_never_named_but_its_flag_still_is()
        {
            var bare = Radio.CreateFromIp("FLEX-8600", Listed, "Bench", IPAddress.Parse("192.0.2.67"), "4.2.20.0");
            var record = new SmartLinkAdvertised(Tls, 70000, true, false,
                new AdvertisedPorts(Tls, 70000, false, -1, -1, false));
            var r = FlexBase.ReachablePortsFor(bare, record, bankedCurrent: true, smartLinkAnsweredWithoutIt: false);
            Assert.Equal(ReachabilityEvidence.CurrentList, r.Evidence);
            Assert.True(r.ForwardingOn);
            Assert.Equal(0, r.TlsPort);
            Assert.Equal(0, r.UdpPort);
        }

        /// <summary>
        /// On a SmartLink connection the decision reads the bank's record, not
        /// the connected object: the connected object says forwarding on with
        /// the manual pair, the record says forwarding off with an offered UPnP
        /// pair, and the record wins. Positive control first: a record that
        /// agrees with the object reads the object's values, so the record is
        /// not simply ignored.
        /// </summary>
        [Fact]
        public void A_smartlink_connection_reads_the_bank_record_never_the_connected_objects_fields()
        {
            var connected = ListedWithPorts();
            var agrees = new SmartLinkAdvertised(Tls, Udp, true, false, connected.AdvertisedPorts);
            Assert.Equal(new ReachablePorts(ReachabilityEvidence.CurrentList, true, Tls, Udp),
                FlexBase.ReachablePortsFor(connected, agrees, true, false));

            var newer = new SmartLinkAdvertised(UpnpTls, UpnpUdp, false, false,
                new AdvertisedPorts(-1, -1, true, UpnpTls, UpnpUdp, false));
            Assert.Equal(new ReachablePorts(ReachabilityEvidence.CurrentList, false, UpnpTls, UpnpUdp),
                FlexBase.ReachablePortsFor(connected, newer, true, false));
            Assert.Equal(new ReachablePorts(ReachabilityEvidence.NoCurrentList, false, UpnpTls, UpnpUdp),
                FlexBase.ReachablePortsFor(connected, newer, false, false));
        }

        /// <summary>
        /// With no bank record the two not-current states are told apart by
        /// whether SmartLink has answered without the radio, and neither names
        /// a flag or a port: the only thing left to read them from is the
        /// connected object's own mutable fields.
        /// </summary>
        [Fact]
        public void With_no_bank_record_an_answer_without_the_radio_is_omitted_and_no_answer_is_no_current_list()
        {
            var connected = ListedWithPorts();
            Assert.Equal(new ReachablePorts(ReachabilityEvidence.NoCurrentList, false, 0, 0),
                FlexBase.ReachablePortsFor(connected, null, bankedCurrent: true, smartLinkAnsweredWithoutIt: false));
            Assert.Equal(new ReachablePorts(ReachabilityEvidence.OmittedFromCurrentList, false, 0, 0),
                FlexBase.ReachablePortsFor(connected, null, bankedCurrent: true, smartLinkAnsweredWithoutIt: true));
        }

        /// <summary>
        /// A record that carries no parsed pairs (a radio object built without
        /// a list's record) falls back to its kept pair, attributed by its own
        /// flag and punch through the one kept-pair rule
        /// (<see cref="RadioPortReport.FromKeptPair"/>).
        /// </summary>
        [Fact]
        public void A_record_without_parsed_pairs_attributes_its_kept_pair_by_its_own_flag()
        {
            var bare = Radio.CreateFromIp("FLEX-8600", Listed, "Bench", IPAddress.Parse("192.0.2.68"), "4.2.20.0");
            Assert.Equal(new ReachablePorts(ReachabilityEvidence.CurrentList, true, Tls, Udp),
                FlexBase.ReachablePortsFor(bare, new SmartLinkAdvertised(Tls, Udp, true, false), true, false));
            Assert.Equal(new ReachablePorts(ReachabilityEvidence.CurrentList, false, UpnpTls, UpnpUdp),
                FlexBase.ReachablePortsFor(bare, new SmartLinkAdvertised(UpnpTls, UpnpUdp, false, false), true, false));
            // Forwarding off and a punch: the parse kept no UPnP pair.
            Assert.Equal(new ReachablePorts(ReachabilityEvidence.CurrentList, false, 0, 0),
                FlexBase.ReachablePortsFor(bare, new SmartLinkAdvertised(UpnpTls, UpnpUdp, false, true), true, false));
        }

        /// <summary>
        /// The tab reads only the decision: none of the three getters whose
        /// mixture produced Codex's states, and the "SmartLink sees" pair of
        /// sentences only on a current list.
        /// </summary>
        [Fact]
        public void The_Network_tab_reads_only_the_one_decision()
        {
            string source = File.ReadAllText(Path.Combine(CaptureMeterSetTests.RepoRoot(),
                "JJFlexWpf", "Dialogs", "SettingsDialog.RadioSetup.cs")).Replace("\r\n", "\n");
            string body = SourceMember.CSharp(source, "private void RefreshReachabilityStatus()");
            Assert.Contains("_rig.RadioReachablePorts", body, StringComparison.Ordinal);
            foreach (string mixed in new[] { "RadioPortForwardActive", "RadioPublicTlsPort", "RadioPublicUdpPort" })
                Assert.DoesNotContain(mixed, body, StringComparison.Ordinal);

            int current = body.IndexOf("case ReachabilityEvidence.CurrentList:", StringComparison.Ordinal);
            int omitted = body.IndexOf("case ReachabilityEvidence.OmittedFromCurrentList:", StringComparison.Ordinal);
            int noList = body.IndexOf("case ReachabilityEvidence.NoCurrentList:", StringComparison.Ordinal);
            Assert.True(current >= 0 && omitted > current && noList > omitted,
                "the tab no longer branches on the evidence's three stated states in order");
            string currentArm = body.Substring(current, omitted - current);
            foreach (string key in new[] { "forward_seen", "forward_not_seen", "reachability.public_ports" })
            {
                Assert.Contains(key, currentArm, StringComparison.Ordinal);
                Assert.Equal(1, Count(body, "\"settings.network." + (key.StartsWith("reachability.") ? key : "reachability." + key) + "\""));
            }
            string omittedArm = body.Substring(omitted, noList - omitted);
            Assert.Contains("settings.network.reachability.not_listed_now", omittedArm, StringComparison.Ordinal);
            Assert.DoesNotContain("no_current_list", omittedArm, StringComparison.Ordinal);
            string noListArm = body.Substring(noList);
            Assert.Contains("settings.network.reachability.no_current_list", noListArm, StringComparison.Ordinal);
            Assert.DoesNotContain("not_listed_now", noListArm, StringComparison.Ordinal);

            static int Count(string text, string what)
            {
                int n = 0, at = 0;
                while ((at = text.IndexOf(what, at, StringComparison.Ordinal)) >= 0) { n++; at += what.Length; }
                return n;
            }
        }

        // ------------------------------------------------------------------
        // Harness
        // ------------------------------------------------------------------

        /// <summary>A SmartLink list's radio with a forwarded manual pair, as
        /// the parser builds one: the kept fields and both advertised pairs.</summary>
        private static Radio ListedWithPorts()
        {
            var r = SmartLinkRegistrationReplayTests.WanRadio(Listed);
            r.PublicTlsPort = Tls;
            r.PublicUdpPort = Udp;
            r.IsPortForwardOn = true;
            r.RequiresHolePunch = false;
            r.AdvertisedPorts = new AdvertisedPorts(Tls, Udp, false, -1, -1, false);
            return r;
        }

        /// <summary>A SmartLink list's radio with forwarding off and an
        /// offered UPnP pair only, as the parser builds one.</summary>
        private static Radio ListedWithUpnpOnly()
        {
            var r = SmartLinkRegistrationReplayTests.WanRadio(Listed);
            r.PublicTlsPort = UpnpTls;
            r.PublicUdpPort = UpnpUdp;
            r.IsPortForwardOn = false;
            r.RequiresHolePunch = false;
            r.AdvertisedPorts = new AdvertisedPorts(-1, -1, true, UpnpTls, UpnpUdp, false);
            return r;
        }

        /// <summary>The object an explicit SmartLink connect would use, from
        /// the real resolver (<c>findRadioForConnect(serial, preferWan: true)</c>).</summary>
        private static Radio SelectForSmartLink(FlexBase rig)
        {
            Assert.True(FindRadioForConnect != null, "FlexBase.findRadioForConnect is not where this test looks for it.");
            var r = (Radio?)FindRadioForConnect!.Invoke(rig, new object[] { Listed, true });
            Assert.True(r != null && r.IsWan, "the SmartLink resolver returned no SmartLink object");
            return r!;
        }

        /// <summary>The bank sighting's record for a serial, or null.</summary>
        private static SmartLinkAdvertised? BankRecord(string serial)
        {
            Assert.True(FindWanEntry != null, "FlexBase.findWanEntry is not where this test looks for it.");
            var args = new object?[] { serial, null };
            FindWanEntry!.Invoke(null, args);
            return (args[1] as FlexBase.RigData)?.Advertised;
        }

        /// <summary>The session dialed again after a drop: waits for the
        /// drop to be complete first, so the new connection is a new
        /// generation and not the old one kept up by an intent that came back
        /// inside the monitor's wake latency.</summary>
        private static void Reconnect(WanSessionOwner owner, MockWanServer wan)
        {
            WaitUntil(() => !owner.IsConnected, "the mock session never finished dropping");
            long before = wan.ConnectionGeneration;
            owner.Connect();
            WaitUntil(() => owner.IsConnected && wan.ConnectionGeneration > before, "the mock session never reconnected on a new connection");
        }

        private static void ConnectAndList(WanSessionOwner owner, MockWanServer wan, Radio listed)
        {
            owner.Connect();
            WaitUntil(() => owner.IsConnected, "the mock session never reported connected");
            wan.RaiseWanRadioRadioListReceived(new[] { listed });
        }

        /// <summary>A rig engages presence and is torn down, so the
        /// coordinator's list event is wired and no rig consumes: a push only
        /// refreshes the static WAN bank (as SmartLinkListProvenanceTests).</summary>
        private void LeaveNoIntake()
        {
            var earlier = NewRig();
            earlier.EngageSmartLinkPresence();
            earlier.Dispose();
            Assert.True(FlexBase.PresenceIntake == null,
                "A rig is still the presence intake, so a push would be folded into its list and this would not be state (A).");
        }

        private static void WaitUntil(Func<bool> condition, string because, int timeoutMs = 5000)
            => Assert.True(SpinWait.SpinUntil(condition, timeoutMs), because);

        private static void SetIsWan(Radio r, bool value)
            => typeof(Radio).GetProperty(nameof(Radio.IsWan))!.GetSetMethod(nonPublic: true)!
                .Invoke(r, new object[] { value });

        private static List<Radio> RadioListOf(FlexBase rig)
        {
            Assert.True(MyRadioListField != null, "FlexBase.myRadioList is not where this test reads it.");
            return (List<Radio>)MyRadioListField!.GetValue(rig)!;
        }

        private (WanSessionOwner owner, MockWanServer wan) NewSession()
        {
            MockWanServer? wan = null;
            var coordinator = new SmartLinkSessionCoordinator(accountId =>
            {
                wan = new MockWanServer();
                return new WanSessionOwner(
                    sessionId: Guid.NewGuid().ToString("N").Substring(0, 12),
                    accountId: accountId,
                    wanServer: wan,
                    audioSink: new DirectPassthroughSink(),
                    backoffScheduleMs: new[] { 50, 50, 50 });
            });
            _coordinators.Add(coordinator);
            SmartLinkServices.Override(coordinator);
            var owner = (WanSessionOwner)coordinator.GetOrCreateSession(Account);
            Assert.NotNull(wan);
            return (owner, wan!);
        }

        private FlexBase NewRig()
        {
            var rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
            _rigs.Add(rig);
            return rig;
        }
    }
}
