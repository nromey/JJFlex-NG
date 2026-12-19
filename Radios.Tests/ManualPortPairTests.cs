#nullable enable
using System;
using System.Net;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using Radios;
using Radios.SmartLink;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// The manually forwarded port pair Radio Setup's step 5 and the Settings
    /// Network tab show (#1065). FlexLib's <c>PublicUdpPort</c> answers 4991 on
    /// any radio object that is not <c>IsWan</c>, so a radio found on the local
    /// network and then described by a SmartLink list read "UDP 4991" where the
    /// list said 25678. Windowless: no dialog, no radio, no network.
    /// </summary>
    public class ManualPortPairTests
    {
        private static string Serial() =>
            "1065-" + Random.Shared.Next(1000, 9999) + "-8600-" + Random.Shared.Next(1000, 9999);

        /// <summary>
        /// A radio local discovery found, then folded a SmartLink list into, as
        /// <c>FlexBase.Wan.cs</c>'s merge does: the listed ports are STORED in
        /// it, and the list's two pairs ride on <c>AdvertisedPorts</c>.
        /// </summary>
        private static Radio LocalRadioAListDescribed(string serial, AdvertisedPorts listed)
        {
            var r = Radio.CreateFromIp("FLEX-8600", serial, "Bench", IPAddress.Parse("192.0.2.10"), "4.1.5.0");
            r.PublicTlsPort = listed.ManualTlsPort;
            r.PublicUdpPort = listed.ManualUdpPort;
            r.IsPortForwardOn = true;
            r.AdvertisedPorts = listed;
            return r;
        }

        [Fact]
        public void A_local_radio_a_list_described_reads_the_listed_udp_port_not_4991()
        {
            var listed = new AdvertisedPorts(25678, 25678, false, -1, -1, false);
            var radio = LocalRadioAListDescribed(Serial(), listed);

            // Positive control: FlexLib's own getter still says 4991 on this
            // object, so the defect is reachable through it.
            Assert.False(radio.IsWan);
            Assert.Equal(4991, radio.PublicUdpPort);

            var pair = FlexBase.ManualPortPairFor(radio, bankedWan: null);
            Assert.Equal(25678, pair.TlsPort);
            Assert.Equal(25678, pair.UdpPort);
        }

        [Fact]
        public void Separate_listed_ports_stay_one_pair()
        {
            var listed = new AdvertisedPorts(25678, 25679, true, 30000, 30001, false);
            var pair = FlexBase.ManualPortPairFor(LocalRadioAListDescribed(Serial(), listed), null);
            Assert.Equal(25678, pair.TlsPort);
            Assert.Equal(25679, pair.UdpPort);
        }

        [Fact]
        public void A_local_radio_no_list_described_reads_not_known_never_4991()
        {
            var radio = Radio.CreateFromIp("FLEX-8600", Serial(), "Bench", IPAddress.Parse("192.0.2.11"), "4.1.5.0");
            Assert.Equal(4991, radio.PublicUdpPort);

            var pair = FlexBase.ManualPortPairFor(radio, null);
            Assert.Equal(-1, pair.TlsPort);
            Assert.Equal(-1, pair.UdpPort);
        }

        [Fact]
        public void A_local_radio_no_list_described_reads_the_banked_smartlink_object_when_one_is_held()
        {
            string serial = Serial();
            var radio = Radio.CreateFromIp("FLEX-8600", serial, "Bench", IPAddress.Parse("192.0.2.12"), "4.1.5.0");
            var banked = Radio.CreateFromIpWan("FLEX-8600", serial, "Bench", IPAddress.Parse("198.51.100.7"), "4.1.5.0",
                publicTlsPort: 25678, requiresHolePunch: false, isPortForwardOn: true);
            banked.PublicUdpPort = 25678;

            var pair = FlexBase.ManualPortPairFor(radio, banked);
            Assert.Equal(25678, pair.TlsPort);
            Assert.Equal(25678, pair.UdpPort);
        }

        [Fact]
        public void A_smartlink_object_with_no_list_reads_its_own_fields()
        {
            // Rebuilt from the connection cache: TCP and the forwarding flag are
            // kept, the UDP port is not, so it reads 0, which the readers treat
            // as not known.
            var wan = Radio.CreateFromIpWan("FLEX-8600", Serial(), "Bench", IPAddress.Parse("198.51.100.8"), "4.1.5.0",
                publicTlsPort: 25678, requiresHolePunch: false, isPortForwardOn: true);
            var pair = FlexBase.ManualPortPairFor(wan, null);
            Assert.Equal(25678, pair.TlsPort);
            Assert.True(pair.UdpPort <= 0);
        }

        // ── The reachability readout's UDP port (#1065, the remaining half) ──
        // Settings' Network tab, "What the Radio Reports": "From the internet
        // the radio is reachable on TCP {tls} and UDP {udp}". It read FlexLib's
        // PublicUdpPort, 4991 on any LAN connection. It now reads through the
        // same guard as the manual pair.

        [Fact]
        public void The_readout_on_a_local_radio_no_list_described_knows_no_udp_port_never_4991()
        {
            var radio = Radio.CreateFromIp("FLEX-8600", Serial(), "Bench", IPAddress.Parse("192.0.2.21"), "4.1.5.0");
            Assert.Equal(4991, radio.PublicUdpPort);   // positive control: the trap is reachable here
            Assert.Equal(0, FlexBase.ReachableUdpPortFor(radio, null));
        }

        [Fact]
        public void The_readout_on_a_local_radio_a_list_described_names_the_listed_udp_port()
        {
            var listed = new AdvertisedPorts(25678, 25679, false, -1, -1, false);
            var radio = LocalRadioAListDescribed(Serial(), listed);   // forwarding on: the manual pair
            Assert.Equal(4991, radio.PublicUdpPort);
            Assert.Equal(25679, FlexBase.ReachableUdpPortFor(radio, null));
        }

        [Fact]
        public void The_readout_follows_the_forwarding_flag_to_the_upnp_pair_when_forwarding_is_off()
        {
            var listed = new AdvertisedPorts(25678, 25679, true, 30000, 30001, false);
            var radio = LocalRadioAListDescribed(Serial(), listed);
            radio.IsPortForwardOn = false;
            Assert.Equal(30001, FlexBase.ReachableUdpPortFor(radio, null));
        }

        // Repair 1: only a pair the radio offers, whole, as the connect policy
        // reads it (AdvertisedPortPair.IsUsable).

        /// <summary>A local radio a list described, folded as
        /// <c>FlexBase.Wan.cs</c>'s merge folds it, from a list message parsed
        /// by the real <c>WanServer.ParseRadioListMessage</c>, offline.</summary>
        private static Radio LocalRadioFoldedFromAParsedList(string fields)
        {
            var server = new WanServer();
            System.Collections.Generic.List<Radio>? got = null;
            server.RadioListReceivedForThisConnection += list => got = list;
            typeof(WanServer).GetMethod("ParseRadioListMessage", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(server, new object[] { "radio list serial=1234-5678-9012-3456 public_ip=192.0.2.1 model=FLEX-8600 version=4.2.20.41343 radio_name=Bench callsign=N0CALL status=Available gui_client_ips= gui_client_hosts= gui_client_programs= gui_client_stations= gui_client_handles= " + fields });
            Assert.NotNull(got);
            Radio listed = Assert.Single(got!);

            var r = Radio.CreateFromIp("FLEX-8600", Serial(), "Bench", IPAddress.Parse("192.0.2.30"), "4.1.5.0");
            r.PublicTlsPort = listed.PublicTlsPort;
            r.PublicUdpPort = listed.PublicUdpPort;
            r.IsPortForwardOn = listed.IsPortForwardOn;
            r.RequiresHolePunch = listed.RequiresHolePunch;
            r.AdvertisedPorts = listed.AdvertisedPorts;
            return r;
        }

        [Fact]
        public void The_readout_never_names_a_upnp_port_the_list_says_is_not_offered()
        {
            var radio = LocalRadioFoldedFromAParsedList(
                "public_tls_port=-1 public_udp_port=-1 upnp_supported=0 public_upnp_tls_port=21000 public_upnp_udp_port=21001");
            // Positive controls: the parser kept the numbers, said they are not
            // offered, and the forwarding flag sends the readout to that pair.
            Assert.Equal(21001, radio.AdvertisedPorts!.UpnpUdpPort);
            Assert.False(RadioPortReport.FromRadio(radio).Upnp.Offered);
            Assert.False(radio.IsPortForwardOn);
            Assert.Equal(0, FlexBase.ReachableUdpPortFor(radio, null));
        }

        [Fact]
        public void Control_the_same_upnp_pair_offered_is_named()
        {
            var radio = LocalRadioFoldedFromAParsedList(
                "public_tls_port=-1 public_udp_port=-1 upnp_supported=1 public_upnp_tls_port=21000 public_upnp_udp_port=21001");
            Assert.Equal(21001, FlexBase.ReachableUdpPortFor(radio, null));
        }

        [Fact]
        public void The_readout_knows_no_udp_port_when_neither_pair_is_known()
        {
            var radio = LocalRadioFoldedFromAParsedList("public_tls_port=-1 public_udp_port=-1 upnp_supported=0");
            Assert.Equal(0, FlexBase.ReachableUdpPortFor(radio, null));
            radio.IsPortForwardOn = true;   // either pair: still nothing known
            Assert.Equal(0, FlexBase.ReachableUdpPortFor(radio, null));
        }

        [Fact]
        public void A_partial_pair_reads_as_the_connect_policy_reads_it_unknown()
        {
            // The builder's choice, named: a UDP port with no valid TCP port is
            // not a usable pair to the connect policy (IsUsable), so the readout
            // names no port either.
            var radio = LocalRadioAListDescribed(Serial(), new AdvertisedPorts(-1, 25679, false, -1, -1, false));
            Assert.False(RadioPortReport.FromRadio(radio).Manual.IsUsable);   // positive control
            Assert.Equal(0, FlexBase.ReachableUdpPortFor(radio, null));
        }

        [Fact]
        public void A_port_outside_1_to_65535_is_never_named()
        {
            var radio = LocalRadioAListDescribed(Serial(), new AdvertisedPorts(25678, 70000, false, -1, -1, false));
            Assert.Equal(0, FlexBase.ReachableUdpPortFor(radio, null));
        }

        [Fact]
        public void A_genuine_advertised_4991_is_still_named()
        {
            var radio = LocalRadioAListDescribed(Serial(), new AdvertisedPorts(4992, 4991, false, -1, -1, false));
            Assert.Equal(4991, FlexBase.ReachableUdpPortFor(radio, null));
        }

        [Fact]
        public void The_readout_on_a_local_radio_reads_the_banked_smartlink_object_when_one_is_held()
        {
            string serial = Serial();
            var radio = Radio.CreateFromIp("FLEX-8600", serial, "Bench", IPAddress.Parse("192.0.2.22"), "4.1.5.0");
            var banked = Radio.CreateFromIpWan("FLEX-8600", serial, "Bench", IPAddress.Parse("198.51.100.8"), "4.1.5.0",
                publicTlsPort: 25678, requiresHolePunch: false, isPortForwardOn: true);
            banked.PublicUdpPort = 25680;
            Assert.Equal(25680, FlexBase.ReachableUdpPortFor(radio, banked));
        }

        [Fact]
        public void The_readout_on_a_smartlink_connection_keeps_FlexLibs_own_value()
        {
            // Left alone on purpose: there FlexLib's value is real, and the
            // network diagnostic's path line reads it only on SmartLink.
            var wan = Radio.CreateFromIpWan("FLEX-8600", Serial(), "Bench", IPAddress.Parse("198.51.100.9"), "4.1.5.0",
                publicTlsPort: 25678, requiresHolePunch: true, isPortForwardOn: false);
            wan.PublicUdpPort = 25681;
            Assert.True(wan.IsWan);
            Assert.Equal(25681, FlexBase.ReachableUdpPortFor(wan, null));
        }

        [Fact]
        public void The_rigs_readout_getter_never_answers_4991_on_a_LAN_connection()
        {
            var rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" }) { SuppressSpeech = true };
            try
            {
                rig.theRadio = Radio.CreateFromIp("FLEX-8600", Serial(), "Bench", IPAddress.Parse("192.0.2.23"), "4.1.5.0");
                Assert.Equal(4991, rig.theRadio.PublicUdpPort);   // positive control
                Assert.Equal(0, rig.RadioPublicUdpPort);

                rig.theRadio = LocalRadioAListDescribed(Serial(), new AdvertisedPorts(25678, 25682, false, -1, -1, false));
                Assert.Equal(25682, rig.RadioPublicUdpPort);
            }
            finally
            {
                rig.theRadio = null;
                rig.Dispose();
            }
        }

        [Fact]
        public void No_radio_reads_not_known()
        {
            var pair = FlexBase.ManualPortPairFor(null, null);
            Assert.Equal(-1, pair.TlsPort);
            Assert.Equal(-1, pair.UdpPort);
        }

        [Fact]
        public void The_rigs_own_getters_answer_the_listed_pair()
        {
            var rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" }) { SuppressSpeech = true };
            try
            {
                rig.theRadio = LocalRadioAListDescribed(Serial(), new AdvertisedPorts(25678, 25678, false, -1, -1, false));
                Assert.Equal(25678, rig.PortForwardingTcpPort);
                Assert.Equal(25678, rig.PortForwardingUdpPort);

                rig.theRadio = Radio.CreateFromIp("FLEX-8600", Serial(), "Bench", IPAddress.Parse("192.0.2.13"), "4.1.5.0");
                Assert.Equal(-1, rig.PortForwardingUdpPort);
            }
            finally
            {
                rig.theRadio = null;
                rig.Dispose();
            }
        }
    }
}
