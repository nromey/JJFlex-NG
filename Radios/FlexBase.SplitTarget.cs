namespace Radios
{
    public partial class FlexBase
    {
        /// <summary>
        /// Where the transmit designation goes when split is turned on or off:
        /// the VFO position to set <see cref="TXVFO"/> to, or null to leave it
        /// where it is. The app's split setting (<c>SplitVFOs</c> in
        /// globals.vb) asks this and writes nothing else.
        /// </summary>
        /// <remarks>
        /// <para><b>On:</b> nothing when split is already on. Otherwise
        /// transmit goes to position 1, or to 0 when receive is on 1, as it
        /// always has, but only when that position names a slice of ours.
        /// Until 2026-12-18 it was set regardless, so split on with one slice
        /// left the transmit VFO at a position naming no slice: no slice
        /// transmitted, and the remote audio loop looked for that slice on
        /// every pass. With one slice, split is refused.</para>
        /// <para><b>Off:</b> transmit goes back to the receive position
        /// whenever the two differ, including when transmit names no slice.
        /// Before, split off saw "not split" in that state and did nothing, so
        /// the bad position stayed until the app closed.</para>
        /// </remarks>
        public int? SplitTransmitVFO(bool on)
        {
            int rx, tx, slices;
            lock (mySlices)
            {
                rx = _RXVFO;
                tx = _TXVFO;
                slices = mySlices.Count;
            }
            return SplitTransmitVFO(on, rx, tx, slices);
        }

        /// <summary>The decision of <see cref="SplitTransmitVFO(bool)"/>, on values.</summary>
        internal static int? SplitTransmitVFO(bool on, int rx, int tx, int slices)
        {
            bool Names(int vfo) => vfo >= 0 && vfo < slices;
            if (on)
            {
                if (Names(tx) && tx != rx) return null;          // already split
                int target = (rx == 1) ? 0 : 1;
                return Names(target) ? target : (int?)null;      // one slice: nothing to split onto
            }
            if (tx == rx) return null;                           // not split
            return (Names(tx) || Names(rx)) ? rx : (int?)null;
        }
    }
}
