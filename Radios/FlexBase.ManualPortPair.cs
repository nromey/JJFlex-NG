#nullable enable

using Flex.Smoothlake.FlexLib;
using Radios.SmartLink;

namespace Radios
{
    /// <summary>
    /// FlexBase, the manually forwarded port pair the radio advertises, as
    /// Radio Setup's step 5 and the Settings Network tab read it.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this is not FlexLib's <c>PublicUdpPort</c> any more.</b>
    /// FlexLib's getter answers 4991 on any radio object that is not
    /// <c>IsWan</c>, whatever was stored in it. A radio found on the local
    /// network first and then described by a SmartLink list is exactly such an
    /// object: the list merge stores the listed UDP port in it (25678, say) and
    /// the getter still answers 4991, while the TCP getter answers the stored
    /// port. So the way-in line paired the real listed TCP port with a constant
    /// that no list ever said.</para>
    /// <para>The pair is read through <see cref="RadioPortReport.FromRadio"/>,
    /// the one reader of the advertised ports the connect policy already uses,
    /// so this is not a third reader of <c>Radio.AdvertisedPorts</c>.</para>
    /// </remarks>
    public partial class FlexBase
    {
        /// <summary>
        /// The manual port pair for the connected radio: the list's manual
        /// pair when a list described it; the radio's own fields when it is a
        /// SmartLink radio object (there the fields ARE the listed ports);
        /// otherwise the bank's SmartLink handle for the same serial, when one
        /// is held; otherwise -1 for both. Never FlexLib's local 4991.
        /// </summary>
        private AdvertisedPortPair ManualPortPair()
        {
            var radio = theRadio;
            if (radio == null) return NoManualPair;
            Radio? banked = null;
            if (radio.AdvertisedPorts == null && !radio.IsWan)
                banked = findWanEntry(radio.Serial, out _);
            return ManualPortPairFor(radio, banked);
        }

        private static readonly AdvertisedPortPair NoManualPair =
            new AdvertisedPortPair(PortPairSource.Manual, -1, -1, Offered: false);

        /// <summary>
        /// The decision behind <see cref="PortForwardingTcpPort"/> and
        /// <see cref="PortForwardingUdpPort"/>, pure so a test can reach it.
        /// <paramref name="bankedWan"/> is the bank's SmartLink radio object
        /// for the same serial, or null.
        /// </summary>
        /// <remarks>
        /// The bank's radio object is used rather than its sighting's
        /// <c>Advertised</c> record because that record holds the ONE pair
        /// FlexLib kept, without saying whether it was the manual or the UPnP
        /// pair; <see cref="RadioPortReport.FromRadio"/> attributes it by the
        /// forwarding flag, as the connect policy does. Both come from the same
        /// bank entry.
        /// </remarks>
        internal static AdvertisedPortPair ManualPortPairFor(Radio? radio, Radio? bankedWan)
        {
            Radio? source = PortReportSourceFor(radio, bankedWan);
            return source == null ? NoManualPair : RadioPortReport.FromRadio(source).Manual;
        }

        /// <summary>
        /// THE guard (#1065): the radio object whose ports
        /// <see cref="RadioPortReport.FromRadio"/> reads truthfully, or null when
        /// none is known. Shared by the manual pair and the reachability readout
        /// (<see cref="ReachableUdpPortFor"/>), so there is one way to attribute
        /// a port, not two.
        /// </summary>
        private static Radio? PortReportSourceFor(Radio? radio, Radio? bankedWan)
        {
            if (radio == null) return null;
            // A list described this object, or it is a SmartLink object whose
            // fields are the listed ports: either way FromRadio reads the truth.
            if (radio.AdvertisedPorts != null || radio.IsWan) return radio;
            // A local radio no list has described: its UDP field answers 4991
            // whatever it holds, so it is never read. The bank's SmartLink
            // object for the same radio, when one is held, is.
            if (bankedWan != null && (bankedWan.AdvertisedPorts != null || bankedWan.IsWan)) return bankedWan;
            return null;
        }

        /// <summary>
        /// The UDP port the reachability readout names (<see cref="RadioPublicUdpPort"/>),
        /// or 0 when it is not known (#1065). On a SmartLink connection it is
        /// FlexLib's own value, which is real there, unchanged. Otherwise it is
        /// read through the guard above, never from a local radio's UDP field
        /// (FlexLib answers 4991 on any radio that is not <c>IsWan</c>): the UDP
        /// half of the pair <see cref="RadioPortReport.FromRadio"/> attributes,
        /// by the source object's forwarding flag, as the kept pair, the manual
        /// pair when forwarding is on and the UPnP pair when it is not. A radio
        /// nobody has described reads 0, which the readout already handles as
        /// "no port known".
        /// <para><b>Only a pair the radio offers, whole</b> (repair 1): the
        /// chosen pair is named only when the connect policy itself would use
        /// it, <see cref="AdvertisedPortPair.IsUsable"/>: offered, and both its
        /// TCP and UDP ports from 1 to 65535. A list keeps the radio's UPnP
        /// numbers even when it says <c>upnp_supported=0</c>, so a number alone
        /// is not a way in. A partial pair (a UDP port with no valid TCP port)
        /// reads 0 too, because that is what the policy decides for it; this
        /// readout invents no rule of its own. A genuine advertised 4991 is a
        /// port like any other and is named.</para>
        /// </summary>
        internal static int ReachableUdpPortFor(Radio? radio, Radio? bankedWan)
        {
            if (radio == null) return 0;
            if (radio.IsWan) return radio.PublicUdpPort;
            Radio? source = PortReportSourceFor(radio, bankedWan);
            if (source == null) return 0;
            AdvertisedPortPair pair = ReachablePairOf(source);
            return pair.IsUsable ? pair.UdpPort : 0;
        }

        /// <summary>
        /// The pair a source object says the radio is reachable on: the
        /// manual pair when that SAME object's forwarding flag is on, the UPnP
        /// pair when it is not, read through <see cref="RadioPortReport.FromRadio"/>.
        /// The one pair rule behind both <see cref="ReachableUdpPortFor"/> and
        /// <see cref="ReachablePortsFor"/>.
        /// </summary>
        private static AdvertisedPortPair ReachablePairOf(Radio source)
        {
            RadioPortReport report = RadioPortReport.FromRadio(source);
            return source.IsPortForwardOn ? report.Manual : report.Upnp;
        }

        /// <summary>
        /// What the Settings Network tab may say about a way in from the
        /// internet for the connected radio (#1065, repair 2): ONE decision.
        /// The forwarding flag, the TCP port and the UDP port all come from
        /// the SAME source object and the same usable pair, and the answer
        /// says how fresh that evidence is. The tab reads only this.
        /// </summary>
        /// <param name="radio">The connected radio object.</param>
        /// <param name="bankedWan">The WAN bank's SmartLink object for the
        /// same serial (<see cref="findWanEntry"/>), or null when the bank
        /// holds none.</param>
        /// <param name="bankedCurrent">Whether the list that wrote that bank
        /// entry is still the session's current knowledge
        /// (<see cref="RigData.StillCurrent"/>), as
        /// <see cref="findCurrentWanRadio"/> asks it.</param>
        /// <remarks>
        /// <para><b>Why the round 1 readout was not enough.</b> The tab took
        /// the forwarding flag and TCP from the connected object and UDP from
        /// <see cref="ReachableUdpPortFor"/>, which may read the bank instead.
        /// A local radio no list had yet described, with a current bank entry
        /// holding a forwarded pair, therefore read "SmartLink does not see a
        /// forwarded port" beside the bank's UDP port. And a local radio a
        /// list HAD described keeps that list's <c>AdvertisedPorts</c> and
        /// flag after a fresh list omits it (the ghost sweep removes only
        /// SmartLink objects), so the tab still said "SmartLink sees a
        /// forwarded port" while the current list said the radio was gone.
        /// A local object's <c>AdvertisedPorts</c> is therefore never a
        /// freshness check; only the bank's sighting is.</para>
        /// <para><b>The rules.</b></para>
        /// <list type="bullet">
        /// <item>No radio: <see cref="ReachabilityEvidence.Unknown"/>.</item>
        /// <item>A SmartLink connection: the connected object, with FlexLib's
        /// own kept pair exactly as before (the connection diagnostic reads
        /// the same fields; its range is not checked here, as before).
        /// Current when the bank's entry for the radio is current, otherwise
        /// last reported.</item>
        /// <item>A local connection, when the bank holds a SmartLink object
        /// for the radio: that object, current or last reported by its
        /// sighting. The bank's object is preferred over the local object's
        /// copied fields because only the bank knows whether its list is
        /// still current.</item>
        /// <item>A local connection a list once described, with nothing in
        /// the bank: the local object's copied fields, last reported, never
        /// current.</item>
        /// <item>A local connection nothing ever described: unknown. Its UDP
        /// field answers 4991 whatever it holds and is never read.</item>
        /// </list>
        /// <para>Outside the SmartLink connection, a pair is named only when
        /// <see cref="AdvertisedPortPair.IsUsable"/> says the connect policy
        /// would use it; otherwise both ports read 0, never one without the
        /// other.</para>
        /// </remarks>
        internal static ReachablePorts ReachablePortsFor(Radio? radio, Radio? bankedWan, bool bankedCurrent)
        {
            if (radio == null) return ReachablePorts.None;
            var freshness = bankedWan != null && bankedCurrent
                ? ReachabilityEvidence.CurrentList
                : ReachabilityEvidence.LastReported;

            if (radio.IsWan)
                return new ReachablePorts(freshness, radio.IsPortForwardOn, radio.PublicTlsPort, radio.PublicUdpPort);

            Radio? source = bankedWan != null && (bankedWan.AdvertisedPorts != null || bankedWan.IsWan)
                ? bankedWan
                : radio.AdvertisedPorts != null ? radio : null;
            if (source == null) return ReachablePorts.None;
            if (!ReferenceEquals(source, bankedWan)) freshness = ReachabilityEvidence.LastReported;

            AdvertisedPortPair pair = ReachablePairOf(source);
            return pair.IsUsable
                ? new ReachablePorts(freshness, source.IsPortForwardOn, pair.TlsPort, pair.UdpPort)
                : new ReachablePorts(freshness, source.IsPortForwardOn, 0, 0);
        }

        /// <summary>
        /// <see cref="ReachablePortsFor"/> for the connected radio, with the
        /// bank's entry for its serial and whether that entry's list is still
        /// current, read together. What the Settings Network tab reads, and
        /// the only thing it reads for its forwarding and port sentences.
        /// </summary>
        public ReachablePorts RadioReachablePorts
        {
            get
            {
                var radio = theRadio;
                if (radio == null) return ReachablePorts.None;
                Radio? banked = findWanEntry(radio.Serial, out var sighting);
                bool current = banked != null && sighting != null && sighting.StillCurrent();
                return ReachablePortsFor(radio, banked, current);
            }
        }

        /// <summary><see cref="ReachableUdpPortFor"/> for the connected radio,
        /// with the bank's SmartLink object when no list described it, as
        /// <see cref="ManualPortPair"/> finds it.</summary>
        private int ReachableUdpPort()
        {
            var radio = theRadio;
            if (radio == null) return 0;
            Radio? banked = null;
            if (radio.AdvertisedPorts == null && !radio.IsWan)
                banked = findWanEntry(radio.Serial, out _);
            return ReachableUdpPortFor(radio, banked);
        }
    }

    /// <summary>How fresh the evidence behind <see cref="ReachablePorts"/> is.</summary>
    public enum ReachabilityEvidence
    {
        /// <summary>Nothing describes the radio's way in: no SmartLink list
        /// has ever been seen for it. The Network tab says nothing about
        /// forwarding or ports.</summary>
        Unknown = 0,
        /// <summary>The account's current SmartLink list describes the radio.</summary>
        CurrentList = 1,
        /// <summary>A list described the radio once, but no current list
        /// does: the session dropped, or a fresh list omitted it. The ports
        /// are what was last reported, not what is true now.</summary>
        LastReported = 2,
    }

    /// <summary>
    /// The Network tab's one piece of evidence about a way in from the
    /// internet (#1065, repair 2): the forwarding flag and the port pair, all
    /// from one source object, and how fresh that object's list is. A port
    /// that is not known reads 0. Built only by
    /// <see cref="FlexBase.ReachablePortsFor"/>.
    /// </summary>
    public readonly record struct ReachablePorts(
        ReachabilityEvidence Evidence, bool ForwardingOn, int TlsPort, int UdpPort)
    {
        /// <summary>No evidence: nothing known, nothing to say.</summary>
        public static ReachablePorts None => new(ReachabilityEvidence.Unknown, false, 0, 0);
    }
}
