#nullable enable
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// What the CW zero beat key did, from the frequency read back (#890, step
    /// one, ruled by Noel 2026-12-27).
    /// </summary>
    public enum ZeroBeatOutcome
    {
        /// <summary>Nothing to say: the radio went away, or the operator tuned meanwhile and that tune speaks for itself.</summary>
        Overtaken,
        /// <summary>Our own zero beat heard no signal in the filter. Nothing was asked of the radio.</summary>
        NothingFound,
        /// <summary>Asked, and the frequency did not change: already on the signal, nothing found, or refused. The radio does not say which.</summary>
        DidNotMove,
        Moved,
    }

    public partial class FlexBase
    {
        /// <summary>The longest wait for a zero beat to show in the frequency read back. A guess until the bench times it; a move ends the wait early.</summary>
        private const int ZeroBeatWaitMs = 3000;
        private const int ZeroBeatPollMs = 100;

        /// <summary>The wait between reads; a test hands in its own.</summary>
        internal Func<int, Task> ZeroBeatDelay = ms => Task.Delay(ms);

        /// <summary>
        /// Zero beat the CW signal in the filter: the radio's own auto tune
        /// where it is licensed, <see cref="CWZeroBeat"/> everywhere else,
        /// then the frequency read back to see whether it moved.
        /// </summary>
        /// <returns>What happened, and where the slice listens now, RIT included.</returns>
        public async Task<(ZeroBeatOutcome Outcome, ulong Hz)> ZeroBeat()
        {
            var radio = theRadio;
            bool licensed = EvaluateCapability(RadioCapability.CwAutotune).Allowed;
            Slice? slice = licensed ? radio?.ActiveSlice : ValidVFO(RXVFO) ? VFOToSlice(RXVFO) : null;
            if (slice == null) return (ZeroBeatOutcome.Overtaken, 0);

            ulong before = ListeningHz(slice);
            Tracing.TraceLine("ZeroBeat: " + (licensed ? "the radio's auto tune" : "our own zero beat") + " from " + before, TraceLevel.Info);
            if (licensed) CWAutotune();
            else if (!CWZeroBeat()) return (ZeroBeatOutcome.NothingFound, before);

            int requests = RXFrequencyRequests;
            ulong last = before;
            for (int waited = 0; waited < ZeroBeatWaitMs; waited += ZeroBeatPollMs)
            {
                await ZeroBeatDelay(ZeroBeatPollMs);
                if (!ReferenceEquals(theRadio, radio) || RXFrequencyRequests != requests) return (ZeroBeatOutcome.Overtaken, 0);
                ulong now = ListeningHz(slice);
                // Two reads alike, so a move in steps is reported where it ends.
                if (now != before && now == last) break;
                last = now;
            }
            var outcome = last == before ? ZeroBeatOutcome.DidNotMove : ZeroBeatOutcome.Moved;
            Tracing.TraceLine("ZeroBeat: " + outcome + " at " + last, TraceLevel.Info);
            return (outcome, last);
        }

        /// <summary>
        /// Where a slice listens as the radio last answered or reported it: a
        /// tune of ours reaches Slice.Freq only once the radio accepts it.
        /// </summary>
        private ulong ListeningHz(Slice slice) =>
            (ulong)((long)LibFreqtoLong(slice.Freq) + (slice.RITOn ? slice.RITFreq : 0));
    }
}
