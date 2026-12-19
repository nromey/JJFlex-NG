namespace Radios
{
    public partial class FlexBase
    {
        /// <summary>
        /// Split is on: this connection may transmit, the transmit position
        /// names one of our slices, and it is not the receive position. The
        /// app's split setting (<c>SplitVFOs</c> in globals.vb) reads this.
        /// </summary>
        public bool IsSplit
        {
            get
            {
                int rx, tx;
                lock (mySlices)
                {
                    rx = _RXVFO;
                    tx = _TXVFO;
                }
                return CanTransmit && ValidVFO(tx) && rx != tx;
            }
        }

        /// <summary>
        /// The transmit position is a position that names no slice of ours:
        /// not the deliberate No Transmit Slice (<c>-1</c>, a soft transmit
        /// lockout chosen on the Transmit Slice field or the menu), but a
        /// number left pointing past the roster (#1468 repair 1). Split reads
        /// off in that state, so the split toggle asks for split OFF here,
        /// which brings transmit back to the receive slice; asking for ON
        /// would be refused and leave it where it is.
        /// </summary>
        public bool TransmitPositionNamesNoSlice
        {
            get
            {
                int tx;
                lock (mySlices) tx = _TXVFO;
                return tx != noVFO && tx >= 0 && !ValidVFO(tx);
            }
        }

        /// <summary>
        /// Turn split on or off (#1468 repair 1): the app's split setting
        /// (<c>SplitVFOs</c> in globals.vb) is this and nothing else, so a
        /// test can drive the same road the Split field's keys take. Nothing
        /// with no transmit on this connection; otherwise the transmit
        /// position <see cref="SplitTransmitVFO(bool)"/> answers, through
        /// <see cref="TXVFO"/>'s setter, which refuses a designation while an
        /// Audio Check holds the transmitter or while the radio is keyed
        /// (#1474). Says nothing itself except those refusals; the caller
        /// reads the state back.
        /// </summary>
        public void ApplySplit(bool on)
        {
            if (!CanTransmit) return;
            int? target = SplitTransmitVFO(on);
            if (target.HasValue) TXVFO = target.Value;
        }

        /// <summary>
        /// Where the transmit designation goes when split is turned on or off:
        /// the VFO position to set <see cref="TXVFO"/> to, or null to leave it
        /// where it is. <see cref="ApplySplit"/> asks this and writes nothing
        /// else.
        /// </summary>
        /// <remarks>
        /// <para><b>On:</b> nothing when split is already on. Otherwise
        /// transmit goes to position 1, or to 0 when receive is on 1, as it
        /// always has, but only when that position names a slice of ours.
        /// Until 2026-12-18 it was set regardless, so split on with one slice
        /// left the transmit VFO at a position naming no slice, and the remote
        /// audio loop looked for that slice on every pass. With one slice,
        /// split is refused.</para>
        /// <para><b>Off:</b> transmit goes back to the receive position
        /// whenever the two differ, including when transmit names no slice.
        /// Before, split off saw "not split" in that state and did nothing, so
        /// the bad position stayed until the app closed.</para>
        /// <para><b>Never from or to nowhere</b> (#1468 repair 1, from both
        /// Codex checks): the deliberate No Transmit Slice (<c>-1</c>) is left
        /// as it is both ways, since it is the operator's choice and not a
        /// broken position; and nothing is chosen while the receive position
        /// names no slice (a partial arrival or roster churn), so a split
        /// change can never set transmit to a position that names nothing.</para>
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
            if (tx == noVFO) return null;                        // No Transmit Slice: the operator's, left alone
            if (!Names(rx)) return null;                         // no receive slice to split from or return to
            if (on)
            {
                if (Names(tx) && tx != rx) return null;          // already split
                int target = (rx == 1) ? 0 : 1;
                return Names(target) ? target : (int?)null;      // one slice: nothing to split onto
            }
            if (tx == rx) return null;                           // not split
            return rx;
        }
    }
}
