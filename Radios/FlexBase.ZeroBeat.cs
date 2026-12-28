#nullable enable
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// What the CW zero beat key did, from the frequency read back and the
    /// radio's reply (#890, step one, ruled by Noel 2026-12-27).
    /// </summary>
    public enum ZeroBeatOutcome
    {
        /// <summary>
        /// Nothing to say: the radio or the slice went away, the operator chose
        /// another slice, tuned or pressed the key again. That action speaks for itself.
        /// </summary>
        Overtaken,
        /// <summary>Our own zero beat heard no signal in the filter. Nothing was asked of the radio.</summary>
        NothingFound,
        /// <summary>Our own zero beat's tune was not admitted; <see cref="FlexBase.TuneRefusedBecause"/> says why.</summary>
        NotAdmitted,
        /// <summary>The radio answered the request with an error.</summary>
        Refused,
        /// <summary>
        /// Asked, and no new frequency was reported. Already on the signal, none
        /// found, no answer, or an offset (RIT) the radio does not confirm: the
        /// radio does not say which.
        /// </summary>
        NoChangeReported,
        Moved,
    }

    public partial class FlexBase
    {
        /// <summary>The longest wait for a zero beat to show in the frequency read back. A guess until the bench times it; a move ends the wait early.</summary>
        private const int ZeroBeatWaitMs = 3000;
        private const int ZeroBeatPollMs = 100;

        /// <summary>The wait between reads; a test hands in its own.</summary>
        internal Func<int, Task> ZeroBeatDelay = ms => Task.Delay(ms);

        /// <summary>Presses of the zero beat key: a newer one retires the answer of the one before it.</summary>
        private int _zeroBeats;

        /// <summary>
        /// Zero beat the CW signal in the filter of the receive slice: the
        /// radio's own auto tune where it is licensed, our waterfall estimate
        /// everywhere else, then the frequency read back to see whether it moved.
        /// </summary>
        /// <remarks>
        /// The answer belongs to the slice the key was pressed on, and is given
        /// up when the operator changes or closes it, retunes it or moves its
        /// RIT, presses again, or the radio goes. A move made at another
        /// station's controls during the radio's own auto tune cannot be told
        /// from the auto tune's.
        /// </remarks>
        /// <returns>What happened, and where the slice listens now, RIT included.</returns>
        public async Task<(ZeroBeatOutcome Outcome, ulong Hz)> ZeroBeat()
        {
            int press = Interlocked.Increment(ref _zeroBeats);
            var radio = theRadio;
            Slice? slice = SelectedSliceNow();
            if (radio == null || slice == null) return (ZeroBeatOutcome.Overtaken, 0);

            bool licensed = EvaluateCapability(RadioCapability.CwAutotune).Allowed;
            int choices = RXSliceChoices;
            object mark = FrequencyProvenanceMark(TuneTarget.Receive);
            (bool On, int Hz) rit = (slice.RITOn, slice.RITFreq);
            bool StillSelected() => press == Volatile.Read(ref _zeroBeats) && SliceStillOurs(slice)
                && RXSliceChoices == choices && ReferenceEquals(SelectedSliceNow(), slice)
                && (slice.RITOn, slice.RITFreq) == rit;
            ulong before = ListeningHz(slice);
            TuneRequest? own = null;
            int refusedReply = 0;
            Tracing.TraceLine("ZeroBeat: " + (licensed ? "the radio's auto tune" : "our own zero beat") + ", slice "
                + slice.Index + ", from " + before, TraceLevel.Info);
            if (licensed)
            {
                string? unsent = SendRadioCommandWithReply(radio, "slice auto_tune " + slice.Index, reply =>
                {
                    Tracing.TraceLine("ZeroBeat: " + reply, TraceLevel.Info);
                    if (!reply.Acknowledged) Volatile.Write(ref refusedReply, 1);
                });
                if (unsent != null) Tracing.TraceLine("ZeroBeat: not sent, " + unsent, TraceLevel.Warning);
            }
            else
            {
                ulong found = FilterObj.ZeroBeatFreq();
                Tracing.TraceLine("CWZeroBeatFreq:" + found, TraceLevel.Info);
                if (!StillSelected()) return (ZeroBeatOutcome.Overtaken, 0);
                if (found == 0) return (ZeroBeatOutcome.NothingFound, before);
                if (rit.On)
                {
                    // RIT is already on. Only move this slice's offset, and only
                    // while the original choice and dial still own the measurement.
                    int offset = (int)((long)found - (long)ValueOf(slice));
                    q.Enqueue((FunctionDel)(() =>
                    {
                        if (StillSelected() && !ReportedFromElsewhereSince(mark)
                            && OtherRequestsSince(mark, Array.Empty<TuneRequest>()) == 0)
                            slice.RITFreq = offset;
                    }));
                    return (ZeroBeatOutcome.NoChangeReported, before);
                }
                RXFrequency = found;
                if (TuneAdmittedHere != true) return (ZeroBeatOutcome.NotAdmitted, before);
                own = LastTuneRequestHere;
            }
            TuneRequest[] ownRequests = own == null ? Array.Empty<TuneRequest>() : new[] { own };

            ulong last = before;
            for (int waited = 0; waited < ZeroBeatWaitMs; waited += ZeroBeatPollMs)
            {
                await ZeroBeatDelay(ZeroBeatPollMs);
                if (!StillSelected() || OtherRequestsSince(mark, ownRequests) != 0
                    || (own != null && ReportedFromElsewhereSince(mark)))
                {
                    Tracing.TraceLine("ZeroBeat: overtaken", TraceLevel.Info);
                    return (ZeroBeatOutcome.Overtaken, 0);
                }
                if (Volatile.Read(ref refusedReply) != 0) return (ZeroBeatOutcome.Refused, before);
                if (own?.Fate == RequestFate.Refused)
                {
                    // The refused tune's own correction, a bare number, is said by this answer instead.
                    RetireTuneCorrection("the refused zero beat");
                    return (ZeroBeatOutcome.Refused, before);
                }
                ulong now = ListeningHz(slice);
                // Two reads alike, so a move in steps is reported where it ends.
                if (now != before && now == last) break;
                last = now;
            }
            var outcome = last == before ? ZeroBeatOutcome.NoChangeReported : ZeroBeatOutcome.Moved;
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
