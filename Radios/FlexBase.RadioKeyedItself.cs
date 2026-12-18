#nullable enable
using System;
using System.Diagnostics;
using System.Threading;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// What a carrier rise the radio reported was (#1392): a transmission this
    /// station's radio started on its own (VOX, a foot switch, a hand
    /// microphone), which gets the same transmit beep as one we key, or one of
    /// the rises that must not beep: the momentary Mox inside an unkey (#957),
    /// our own key's echo, another station's carrier.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Judged in two halves, at two moments, on purpose.</b> FlexLib raises
    /// Mox inside its interlock parser's <c>state</c> case, and TransmitChange
    /// follows it synchronously on the same reader thread. The app's handler
    /// then defers its work to the UI thread, by which time the interlock may
    /// already read Ready again. So the question "is this the blip inside an
    /// unkey, or our own key, or another station?" is answered at the rise, on
    /// the thread that raised it (<see cref="JudgeCarrierRise"/>), while the
    /// radio's reports stand as they did then.
    /// </para>
    /// <para>
    /// The other half, "what keyed it", is answered LATER
    /// (<see cref="WhatKeyedThisStation"/>): the interlock line names its
    /// <c>source=</c> after its <c>state=</c>, so at the rise FlexLib's PTT
    /// source still holds the previous line's value. Read on the UI thread, the
    /// line has been parsed whole.
    /// </para>
    /// </remarks>
    public partial class FlexBase
    {
        /// <summary>What a reported carrier rise was, as judged at the rise.</summary>
        public enum CarrierRiseKind
        {
            /// <summary>Not judged (a fall, no radio, or a caller that did not judge): no beep.</summary>
            NotJudged,
            /// <summary>The momentary Mox inside an unkey's status batch (#957): not a transmission.</summary>
            InsideAnUnkey,
            /// <summary>Our own key, tune or tuner cycle: its own door already played its tone.</summary>
            OurOwn,
            /// <summary>Another client's carrier: it has its own notice and no transmit beep.</summary>
            AnotherStation,
            /// <summary>A carrier on this station that no key of ours asked for.</summary>
            NotAsked,
        }

        /// <summary>A reported carrier rise, judged at the rise, with the origin its falling tone is owed from.</summary>
        public readonly struct CarrierRise
        {
            public CarrierRise(CarrierRiseKind kind, long origin)
            {
                Kind = kind;
                Origin = origin;
            }

            public CarrierRiseKind Kind { get; }

            /// <summary><see cref="LastCarrierOrigin"/> as it stood at the rise: what a falling tone for it is anchored to.</summary>
            public long Origin { get; }

            public static CarrierRise NotJudged => new(CarrierRiseKind.NotJudged, 0);
        }

        /// <summary>
        /// The rule, pure. In this order: an unkey in progress wins over
        /// everything (the blip of #957, whoever's unkey it is); then a key,
        /// tune or tuner cycle of ours; then another client holding the
        /// transmitter; anything left is this station's radio keying itself.
        /// </summary>
        internal static CarrierRiseKind ClassifyCarrierRise(bool radioReportsUnkeying, bool ourOwnCarrier, bool anotherClientTransmits)
        {
            if (radioReportsUnkeying) return CarrierRiseKind.InsideAnUnkey;
            if (ourOwnCarrier) return CarrierRiseKind.OurOwn;
            if (anotherClientTransmits) return CarrierRiseKind.AnotherStation;
            return CarrierRiseKind.NotAsked;
        }

        /// <summary>
        /// Judge a carrier rise the radio has just reported. Call it on the
        /// thread that raised <see cref="TransmitChange"/> with true, before
        /// handing the change to another thread: that is when the radio's
        /// reports stand as they did at the rise. Never throws.
        /// </summary>
        public CarrierRise JudgeCarrierRise()
        {
            try
            {
                var radio = theRadio;
                if (radio == null) return CarrierRise.NotJudged;
                bool unkeying = RadioReportsUnkeying();
                // Our tune by provenance, not by its release debt (#1452 repair
                // round 2, Codex's unasked check B2): OwnKey.Live stays true
                // until an off of ours is written, so after the radio ended our
                // tune by itself the next station's key read as our own.
                bool foreign = ForeignCarrier(radio) != null;
                // An ask of ours not yet at its bytes is intent, and the
                // interlock naming another client outranks it (#1455 repair
                // round 3, Codex's unasked recheck): a queued ON had claimed
                // their key as ours.
                bool ours = LatestOwnKey?.Live == true
                    || OurTuneOnTheAir()
                    || _tuneCycleActive
                    || (!foreign && OurTuneAskStanding());
                var kind = ClassifyCarrierRise(unkeying, ours, foreign);
                Tracing.TraceLine("Mox rise judged: " + kind, TraceLevel.Info);
                return new CarrierRise(kind, LastCarrierOrigin);
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("Mox rise: could not be judged (" + ex.GetType().Name + "); no transmit beep", TraceLevel.Warning);
                return CarrierRise.NotJudged;
            }
        }

        /// <summary>
        /// What keyed this station's radio, when it was not us: "a hand
        /// microphone, foot switch or accessory line" when the radio names a
        /// hardware source (MIC, ACC, RCA), "VOX" when simple VOX is on and the
        /// transmit slice is not CW (in CW the same switch is break-in, keyed by
        /// the keyer), or null when neither explains it. Read after the
        /// interlock line has been parsed whole. Never throws.
        /// </summary>
        public string? WhatKeyedThisStation()
        {
            try
            {
                var radio = theRadio;
                if (radio == null) return null;
                if (PttSourceIsHardware) return "a hand microphone, foot switch or accessory line";
                if (radio.SimpleVOXEnable && !TransmitSliceIsCw()) return "VOX";
                return null;
            }
            catch { return null; }
        }

        /// <summary>
        /// Whether this station's TRANSMIT slice is in CW: null when there is
        /// no valid transmit slice of ours. The CW message key reads it to say
        /// why the keyer would drop a message (#1364, repair round 1): the
        /// break-in <see cref="Vox"/> reads is the transmit slice's, so with a
        /// CW receive slice and a transmit slice in another mode, "break-in is
        /// off" would name the wrong cause. Never throws.
        /// </summary>
        public bool? TransmitSliceIsInCw
        {
            get
            {
                try
                {
                    int tx = TXVFO;
                    if (!ValidVFO(tx) || VFOToSlice(tx) == null) return null;
                    return TransmitSliceIsCw();
                }
                catch { return null; }
            }
        }

        private bool TransmitSliceIsCw()
        {
            try
            {
                int tx = TXVFO;
                return ValidVFO(tx) && VFOToSlice(tx)?.DemodMode == "CW";
            }
            catch { return false; }
        }
    }
}
