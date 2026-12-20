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
        /// The pair a source object says the radio is reachable on, by the
        /// one pair rule (<see cref="ReachablePairOf(RadioPortReport, bool)"/>)
        /// over <see cref="RadioPortReport.FromRadio"/>. Behind
        /// <see cref="ReachableUdpPortFor"/>, the connection's own readout.
        /// </summary>
        private static AdvertisedPortPair ReachablePairOf(Radio source) =>
            ReachablePairOf(RadioPortReport.FromRadio(source), source.IsPortForwardOn);

        /// <summary>
        /// THE pair rule, in one place: the manual pair when the forwarding
        /// flag that came with the report is on, the UPnP pair when it is off.
        /// Shared by <see cref="ReachableUdpPortFor"/> and
        /// <see cref="ReachablePortsFor"/>.
        /// </summary>
        private static AdvertisedPortPair ReachablePairOf(RadioPortReport report, bool forwardingOn) =>
            forwardingOn ? report.Manual : report.Upnp;

        /// <summary>
        /// The list's own report of a bank record: its parsed pairs when the
        /// record carries them (<see cref="SmartLinkAdvertised.Ports"/>),
        /// otherwise its kept pair attributed by the record's own flag and
        /// punch, as <see cref="RadioPortReport.FromRadio"/> attributes a
        /// kept pair.
        /// </summary>
        private static RadioPortReport ReportOf(SmartLinkAdvertised record) =>
            record.Ports != null
                ? RadioPortReport.FromAdvertised(record.Ports)
                : RadioPortReport.FromKeptPair(record.TlsPort, record.UdpPort, record.PortForwardOn, record.RequiresHolePunch);

        /// <summary>
        /// What the Settings Network tab may say about a way in from the
        /// internet for the connected radio (#1065): ONE decision, read from
        /// ONE immutable record of a SmartLink list. The forwarding flag, the
        /// TCP port and the UDP port all come from that record and the same
        /// usable pair, and the answer says what state the evidence is in.
        /// The tab reads only this.
        /// </summary>
        /// <param name="radio">The connected radio object. Consulted ONLY for
        /// whether a list ever described it (a SmartLink object, or a local
        /// object a list was folded into); never for a flag or a port.</param>
        /// <param name="banked">THE record: the WAN bank sighting's snapshot
        /// for the same serial (<see cref="RigData.Advertised"/> of the entry
        /// <see cref="findWanEntry"/> returns), or null when the bank holds
        /// none. Taken once, when the list that wrote the entry was banked:
        /// the flag, the kept pair and the parsed pairs, all from that list's
        /// radio object at that moment, and never written again.</param>
        /// <param name="bankedCurrent">Whether the list that wrote that bank
        /// entry is still the session's current knowledge
        /// (<see cref="RigData.StillCurrent"/>), as
        /// <see cref="findCurrentWanRadio"/> asks it.</param>
        /// <param name="smartLinkAnsweredWithoutIt">SmartLink's lists ANSWERED
        /// on their live connections and none names the radio
        /// (<see cref="NetworkIdentityInfo.SmartLinkAnsweredWithout"/>, the
        /// picker card's meaning). False when no list has answered: a dropped
        /// session, or a reconnected one whose list has not arrived.</param>
        /// <remarks>
        /// <para><b>Why the record and not a radio object (repair 3).</b>
        /// Repair 2 read the flag and ports from the CONNECTED SmartLink
        /// object while the bank said whether a list was current, and in
        /// ordinary use those are two objects describing two lists. When the
        /// operator chooses SmartLink, the connect takes the bank's object for
        /// the radio; every later list banks a NEW object and folds its fields
        /// into the picker's row (the local object on a dual-homed radio, the
        /// first list's object on a SmartLink-only one), so the connected
        /// object keeps the old list's flag and pair while the bank vouches
        /// that a list is current. A SmartLink attempt also rewrites the
        /// connected object's kept ports in place when it dials a UPnP pair
        /// beside a listed manual one. The bank's own record has neither
        /// problem: it is built once per banked list and nothing writes it.
        /// The connection's own method and ports stay with the SmartLink
        /// connection diagnostic and its getters, unchanged.</para>
        /// <para><b>The rules.</b></para>
        /// <list type="bullet">
        /// <item>No radio: <see cref="ReachabilityEvidence.Unknown"/>.</item>
        /// <item>A bank record for the radio, on either kind of connection:
        /// its flag and its usable pair; current when its list is current,
        /// otherwise <see cref="ReachabilityEvidence.NoCurrentList"/> (the
        /// picker's "last listed": a list carried it and is no longer the
        /// session's current knowledge).</item>
        /// <item>No bank record, and a list once described the connected
        /// object: <see cref="ReachabilityEvidence.OmittedFromCurrentList"/>
        /// when SmartLink has answered without it, otherwise
        /// <see cref="ReachabilityEvidence.NoCurrentList"/>. No flag and no
        /// port: the only thing left to read them from is a live object's
        /// mutable fields, and the tab states neither in these states.</item>
        /// <item>No bank record and nothing ever described the radio:
        /// unknown. Its UDP field answers 4991 whatever it holds and is never
        /// read.</item>
        /// </list>
        /// <para>A pair is named only when
        /// <see cref="AdvertisedPortPair.IsUsable"/> says the connect policy
        /// would use it (repair 1); otherwise both ports read 0, never one
        /// without the other. This now holds on a SmartLink connection too.</para>
        /// </remarks>
        internal static ReachablePorts ReachablePortsFor(Radio? radio, SmartLinkAdvertised? banked,
            bool bankedCurrent, bool smartLinkAnsweredWithoutIt)
        {
            if (radio == null) return ReachablePorts.None;

            if (banked != null)
            {
                var evidence = bankedCurrent ? ReachabilityEvidence.CurrentList : ReachabilityEvidence.NoCurrentList;
                AdvertisedPortPair pair = ReachablePairOf(ReportOf(banked), banked.PortForwardOn);
                return pair.IsUsable
                    ? new ReachablePorts(evidence, banked.PortForwardOn, pair.TlsPort, pair.UdpPort)
                    : new ReachablePorts(evidence, banked.PortForwardOn, 0, 0);
            }

            bool described = radio.IsWan || radio.AdvertisedPorts != null;
            if (!described) return ReachablePorts.None;
            return new ReachablePorts(
                smartLinkAnsweredWithoutIt ? ReachabilityEvidence.OmittedFromCurrentList : ReachabilityEvidence.NoCurrentList,
                false, 0, 0);
        }

        /// <summary>
        /// <see cref="ReachablePortsFor"/> for the connected radio: the bank's
        /// record for its serial and whether that record's list is still
        /// current, read together, then whether SmartLink has answered
        /// without the radio. What the Settings Network tab reads, and the
        /// only thing it reads for its forwarding and port sentences.
        /// </summary>
        /// <remarks>The bank is read before the session lists, so a list that
        /// lands between the two reads can only make the answer say less (no
        /// current list), never vouch for a record it did not write.</remarks>
        public ReachablePorts RadioReachablePorts
        {
            get
            {
                var radio = theRadio;
                if (radio == null) return ReachablePorts.None;
                findWanEntry(radio.Serial, out var sighting);
                SmartLinkAdvertised? record = sighting?.Advertised;
                bool current = record != null && sighting!.StillCurrent();
                return ReachablePortsFor(radio, record, current, SmartLinkAnsweredWithoutIt(radio.Serial));
            }
        }

        /// <summary>
        /// Whether SmartLink has answered without this radio, by the picker
        /// card's own predicate (<see cref="NetworkIdentityInfo.SmartLinkAnsweredWithout"/>)
        /// over every held session's list snapshot, read once. No account is
        /// bound: the connected radio's account may be the one whose entry
        /// just left the bank, so every live session must have answered and
        /// none may name the radio. A session table that cannot be read is
        /// not an answer.
        /// </summary>
        private static bool SmartLinkAnsweredWithoutIt(string serial)
        {
            try
            {
                var lists = new System.Collections.Generic.List<(string Account, SessionRadioListSnapshot List)>();
                foreach (var session in SmartLinkServices.Coordinator.AllSessions)
                {
                    if (session == null) continue;
                    lists.Add((session.AccountId ?? "", session.RadioListSnapshot));
                }
                return NetworkIdentityInfo.SmartLinkAnsweredWithout(serial, null, lists);
            }
            catch (System.Exception ex)
            {
                JJTrace.Tracing.TraceLine($"RadioReachablePorts: the session lists could not be read: {ex.Message}",
                    System.Diagnostics.TraceLevel.Warning);
                return false;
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

    /// <summary>What state the evidence behind <see cref="ReachablePorts"/> is in.</summary>
    public enum ReachabilityEvidence
    {
        /// <summary>Nothing describes the radio's way in: no SmartLink list
        /// has ever been seen for it. The Network tab says nothing about
        /// forwarding or ports.</summary>
        Unknown = 0,
        /// <summary>The account's current SmartLink list describes the radio.</summary>
        CurrentList = 1,
        /// <summary>A list described the radio, but no list is current to
        /// say whether that still holds: the session dropped, or reconnected
        /// and its new list has not arrived, or nothing has answered since
        /// the bank was cleared. The picker card's "last listed".</summary>
        NoCurrentList = 2,
        /// <summary>SmartLink's lists have answered on their live
        /// connections and none names the radio: a current list left it out.
        /// The picker card's "not listed".</summary>
        OmittedFromCurrentList = 3,
    }

    /// <summary>
    /// The Network tab's one piece of evidence about a way in from the
    /// internet (#1065): the forwarding flag and the port pair, all from one
    /// immutable record of a SmartLink list, and what state that evidence is
    /// in. A port that is not known reads 0. Built only by
    /// <see cref="FlexBase.ReachablePortsFor"/>.
    /// </summary>
    public readonly record struct ReachablePorts(
        ReachabilityEvidence Evidence, bool ForwardingOn, int TlsPort, int UdpPort)
    {
        /// <summary>No evidence: nothing known, nothing to say.</summary>
        public static ReachablePorts None => new(ReachabilityEvidence.Unknown, false, 0, 0);
    }
}
