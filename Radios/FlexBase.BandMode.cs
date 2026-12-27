#nullable enable
using System.Diagnostics;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// The mode a band change remembers and puts back (#1543, ruled by Noel
    /// 2026-12-27): on the slice the band change tuned, not on whichever slice
    /// the mode keys mean.
    /// </summary>
    public partial class FlexBase
    {
        /// <summary>The slice a tune to <paramref name="target"/> moves: the transmit slice only while it is the one shown.</summary>
        private Slice? SliceTunedBy(TuneTarget target) =>
            target == TuneTarget.Shown && ShowingXmitFrequency ? VFOToSlice(TXVFO) : RXModeTarget();

        /// <summary>The mode of the slice a tune to <paramref name="target"/> moves, or null with no such slice.</summary>
        public string? ModeTunedBy(TuneTarget target) => SliceTunedBy(target)?.DemodMode;

        /// <summary>
        /// Ask for the mode remembered with a band's frequency, right after the
        /// tune that went there. Queued behind that tune, so the radio takes it
        /// after any mode it chose for the band itself.
        /// </summary>
        /// <remarks>
        /// FlexLib's setter sends nothing when its cached mode already matches,
        /// and right after a band change the cache is still the band just left:
        /// coming from USB to a band remembered in USB, the radio answers LSB
        /// and nothing would ask for USB. So the command always goes. Like
        /// <see cref="RequestMode"/>, sent is not applied.
        /// </remarks>
        public ModeRequestOutcome RequestModeForTune(string mode, TuneTarget target)
        {
            if (Transmit) return ModeRequestOutcome.RefusedTransmitting;
            Slice? s = SliceTunedBy(target);
            if (s == null) return ModeRequestOutcome.RefusedNoSlice;
            string wanted = mode.ToUpperInvariant();
            bool queued = q != null && q.Enqueue((FunctionDel)(() =>
            {
                if (s.DemodMode != wanted) { s.DemodMode = wanted; return; }
                SendRadioCommandWithReply(s.Radio, "slice set " + s.Index + " mode=" + wanted, _ => { });
            }), "RXDemodMode", () => { });
            Tracing.TraceLine("RequestModeForTune: slice " + s.Index + " " + wanted + (queued ? "" : " was NOT requested"),
                queued ? TraceLevel.Info : TraceLevel.Warning);
            return queued ? ModeRequestOutcome.Sent : ModeRequestOutcome.RefusedNotRunning;
        }
    }
}
