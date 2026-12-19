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
    /// #1065, repair 2: the Settings Network tab's forwarding and port
    /// sentences read ONE decision, <see cref="FlexBase.RadioReachablePorts"/>,
    /// whose flag and ports come from the same object and whose freshness says
    /// whether a current SmartLink list still backs them. Codex's two states,
    /// walked through the real coordinator, dispatcher and intake:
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

        private readonly SmartLinkSessionCoordinator _original;
        private readonly Func<IReadOnlyList<SmartLinkAccount>>? _originalAccountsHook;
        private readonly Func<SmartLinkAccount, bool, string?>? _originalJwtHook;
        private readonly List<FlexBase> _rigs = new();
        private readonly List<SmartLinkSessionCoordinator> _coordinators = new();

        private static readonly FieldInfo? MyRadioListField =
            typeof(FlexBase).GetField("myRadioList", BindingFlags.NonPublic | BindingFlags.Instance);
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
        /// flag, all from the bank's object. After the session drops, the same
        /// bank entry is last reported, never current.
        /// </summary>
        /// <remarks>
        /// The trap is stated: the local object's own flag is off, so a readout
        /// that takes the flag from the connected object and the ports from the
        /// bank reads "forwarding off" beside the bank's forwarded pair, and
        /// the flag assertion goes red.
        /// </remarks>
        [Fact]
        public void A_local_radio_no_list_described_reads_the_banks_flag_and_pair_together_and_last_reported_after_a_drop()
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
                Assert.Equal(ReachabilityEvidence.LastReported, after.Evidence);
                Assert.True(after.ForwardingOn);
                Assert.Equal(Tls, after.TlsPort);
                Assert.Equal(Udp, after.UdpPort);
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
        /// and flag (stated below), and the readout must call them last
        /// reported, never current.
        /// </summary>
        [Fact]
        public void A_local_radio_a_fresh_list_left_out_reads_last_reported_not_current()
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
                Assert.True(gone.Evidence == ReachabilityEvidence.LastReported,
                    $"A fresh list left the radio out and the Network tab's evidence read {gone.Evidence}: it would say SmartLink sees a forwarded port the current list does not describe (#1065, Codex's state B).");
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
            Assert.Equal(ReachablePorts.None, FlexBase.ReachablePortsFor(null, null, true));
            var bare = Radio.CreateFromIp("FLEX-8600", Listed, "Bench", IPAddress.Parse("192.0.2.66"), "4.2.20.0");
            Assert.Equal(4991, bare.PublicUdpPort);   // the constant that must never be read
            Assert.Equal(ReachablePorts.None, FlexBase.ReachablePortsFor(bare, null, false));
        }

        [Fact]
        public void A_bank_pair_the_radio_does_not_offer_whole_is_never_named_but_its_flag_still_is()
        {
            var bare = Radio.CreateFromIp("FLEX-8600", Listed, "Bench", IPAddress.Parse("192.0.2.67"), "4.2.20.0");
            var banked = ListedWithPorts();
            banked.AdvertisedPorts = new AdvertisedPorts(Tls, 70000, false, -1, -1, false);
            var r = FlexBase.ReachablePortsFor(bare, banked, bankedCurrent: true);
            Assert.Equal(ReachabilityEvidence.CurrentList, r.Evidence);
            Assert.True(r.ForwardingOn);
            Assert.Equal(0, r.TlsPort);
            Assert.Equal(0, r.UdpPort);
        }

        [Fact]
        public void A_smartlink_connection_keeps_FlexLibs_own_pair_and_reads_last_reported_without_a_current_list()
        {
            var connected = Radio.CreateFromIpWan("FLEX-8600", Listed, "Bench", IPAddress.Parse("198.51.100.65"), "4.2.20.0",
                publicTlsPort: Tls, requiresHolePunch: true, isPortForwardOn: false);
            connected.PublicUdpPort = Udp;
            var current = FlexBase.ReachablePortsFor(connected, connected, bankedCurrent: true);
            Assert.Equal(new ReachablePorts(ReachabilityEvidence.CurrentList, false, Tls, Udp), current);
            Assert.Equal(ReachabilityEvidence.LastReported, FlexBase.ReachablePortsFor(connected, connected, false).Evidence);
            Assert.Equal(ReachabilityEvidence.LastReported, FlexBase.ReachablePortsFor(connected, null, true).Evidence);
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
            int last = body.IndexOf("case ReachabilityEvidence.LastReported:", StringComparison.Ordinal);
            Assert.True(current >= 0 && last > current, "the tab no longer branches on the evidence's freshness");
            string currentArm = body.Substring(current, last - current);
            foreach (string key in new[] { "forward_seen", "forward_not_seen", "reachability.public_ports" })
            {
                Assert.Contains(key, currentArm, StringComparison.Ordinal);
                Assert.Equal(1, Count(body, "\"settings.network." + (key.StartsWith("reachability.") ? key : "reachability." + key) + "\""));
            }
            Assert.Contains("settings.network.reachability.not_listed_now", body.Substring(last), StringComparison.Ordinal);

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
