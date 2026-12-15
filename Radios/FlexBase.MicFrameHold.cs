using System.Diagnostics;
using System.Threading;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// While a transmit refusal applies, this computer's microphone is not
    /// sent to the radio (#1385).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Ruled by Noel 2026-12-11 14:55</b> ("I like your recommendation",
    /// option 1): JJ Flexible holds its own PC microphone stream, the transmit
    /// audio it sends to the radio, while a refusal applies. Not receive audio,
    /// and not the radio's VOX setting. The exposure it closes: since #565 the
    /// chosen PC microphone streams whenever PC audio is on, so a radio whose
    /// VOX is armed (kept from the profile at connect, #1375) can key itself on
    /// that audio, and that feed never asks the callsign check (#335). The
    /// radio's own microphone and its own VOX stay the front-panel exception,
    /// and the radio's global transmit inhibit is not used.
    /// </para>
    /// <para>
    /// <b>Where it holds: at the send, and only there.</b> One line at the top
    /// of <c>sendOpusInput</c> asks <see cref="MicFrameHeld"/>. Everything
    /// before the send keeps running: the capture, the conditioning, the
    /// loudness meter and the sent-audio tap
    /// (<see cref="JJPortaudio.TxFramePipeline"/> runs them all before its
    /// handler). That is the #565 ruling, 2026-10-01: "we probably need to
    /// stream continuously regardless of vox status if we're going to record /
    /// keep a 30 second pre-record buffer". So the capture is never stopped
    /// here, and the hold lifts the moment the refusal ends, with no reconnect,
    /// because nothing was torn down.
    /// </para>
    /// <para>
    /// <b>Only the microphone's frames</b> (the orchestrator's decision, not
    /// ruled, matching the ruling's words). A frame made while an injected
    /// source (the test tone, a recording, a voice message) is engaged carries
    /// that source and not the microphone, and those sources are key requests
    /// that already pass the callsign check at their own doors, so they pass.
    /// A source's release ramp, where the microphone is coming back in, is
    /// held.
    /// </para>
    /// <para>
    /// <b>No polling.</b> The refusal is worked out again only when something
    /// says it may have changed: <see cref="NoteTransmitRefusalMayHaveChanged"/>,
    /// called from <see cref="CallsignCheckOn"/>'s setter and wherever the
    /// current operator or its callsign changes (the operator list). Between
    /// notices each frame reads one integer and one flag. The callsign is not
    /// read on the audio thread except once after a notice.
    /// </para>
    /// </remarks>
    public partial class FlexBase
    {
        // Bumped by every notice. A static counter rather than an event a rig
        // subscribes to, so a rig that is let go is never held alive by the
        // subscription and needs no unsubscribing in its close path.
        private static int _transmitRefusalNotices;

        /// <summary>
        /// Something that decides a transmit refusal may have changed: the
        /// callsign check turned on or off, the current operator changed, or the
        /// current operator's callsign was edited. Every rig works out its
        /// microphone hold again before its next frame is sent.
        /// </summary>
        public static void NoteTransmitRefusalMayHaveChanged() =>
            Interlocked.Increment(ref _transmitRefusalNotices);

        // The notice this rig last worked the hold out for. Starts at a value
        // the counter cannot hold at first use, so the first frame works it out.
        private int _micHoldWorkedOutAt = int.MinValue;
        private volatile bool _micHeld;

        /// <summary>
        /// Why this computer's microphone must not reach the radio right now,
        /// or null when it may. THE one place a refusal joins the hold: a
        /// listen-only connect, when one exists, is a second line here (there
        /// is none in the code today).
        /// </summary>
        /// <remarks>Not the transmit rules (#1307): they judge the app's own
        /// key requests, and whether they should hold the microphone too is a
        /// question for Noel, not this hold.</remarks>
        internal string MicHoldReason()
        {
            if (OperatorCallsignMissing) return "no operator callsign is entered and the callsign check is on";
            return null;
        }

        /// <summary>
        /// True when this frame must not be sent to the radio: a refusal applies
        /// and the frame carries the microphone. Called from the audio callback
        /// through the one line in <c>sendOpusInput</c>.
        /// </summary>
        internal bool MicFrameHeld()
        {
            // Read the notice BEFORE working anything out: a notice that lands
            // while this runs leaves the counter ahead of what is stored, so the
            // next frame works it out again rather than keeping a stale answer.
            int notice = Volatile.Read(ref _transmitRefusalNotices);
            if (notice != _micHoldWorkedOutAt)
            {
                string reason = MicHoldReason();
                bool held = reason != null;
                if (held != _micHeld)
                {
                    Tracing.TraceLine(held
                        ? "MicFrameHold: this computer's microphone is held from the radio, because "
                          + reason + "; capture and receive audio carry on"
                        : "MicFrameHold: the microphone hold is lifted; this computer's microphone reaches the radio again",
                        held ? TraceLevel.Warning : TraceLevel.Info);
                }
                _micHeld = held;
                _micHoldWorkedOutAt = notice;
            }
            return _micHeld && !TxInputSources.Engaged;
        }
    }
}
