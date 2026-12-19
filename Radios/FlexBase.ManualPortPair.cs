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
            RadioPortReport report = RadioPortReport.FromRadio(source);
            AdvertisedPortPair pair = source.IsPortForwardOn ? report.Manual : report.Upnp;
            return pair.IsUsable ? pair.UdpPort : 0;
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
}
