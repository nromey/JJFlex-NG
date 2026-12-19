using System;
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
    /// called wherever the current operator or its callsign changes (the
    /// operator list), and <see cref="CallsignCheckOn"/>'s setter. Between
    /// notices each frame reads one integer and one flag.
    /// </para>
    /// <para>
    /// <b>The callsign is never read on the audio thread</b> (#1407). The
    /// operator list is a plain list the window's thread changes, so a read
    /// from the audio thread could meet a removal half done. Instead the
    /// notice itself reads the callsign, on the thread that raised it (the
    /// thread that has just changed the list), through
    /// <see cref="MicHoldCallsignSource"/>, and leaves one flag, "missing or
    /// not", for the audio thread to read. Every way that read can fail reads
    /// as missing, so the hold fails toward holding the microphone, never
    /// toward sending it: no source handed in, a source that throws, and no
    /// notice yet.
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
        /// current operator changed, or the current operator's callsign was
        /// edited. Reads the callsign HERE, on the caller's thread, for the
        /// audio thread to use (#1407), and then every rig works out its
        /// microphone hold again before its next frame is sent.
        /// </summary>
        /// <remarks>Call it from the thread that changed the operator list, as
        /// the operator list does, so the read never meets a change half done.
        /// The callsign check's own switch does not call this: turning the
        /// check on or off cannot change the callsign, and its setter is written
        /// from more than one place, so it only asks the hold to work itself out
        /// again (<see cref="NoteCallsignCheckChanged"/>).</remarks>
        public static void NoteTransmitRefusalMayHaveChanged()
        {
            // The reading first, the counter after: a frame that sees the new
            // count must find the new reading already in place.
            TakeCallsignReading();
            Interlocked.Increment(ref _transmitRefusalNotices);
        }

        /// <summary>The check's switch moved: work the hold out again, with the
        /// callsign reading the last notice left.</summary>
        private static void NoteCallsignCheckChanged() =>
            Interlocked.Increment(ref _transmitRefusalNotices);

        private static Func<string>? _micHoldCallsignSource;

        /// <summary>
        /// Where the microphone hold reads the current operator's callsign
        /// (#1407): the application's same reading as
        /// <see cref="OpenParms.GetOperatorCallsign"/>, handed in once, at
        /// start, after the operator list exists. Read only by
        /// <see cref="NoteTransmitRefusalMayHaveChanged"/>, never on the audio
        /// thread. Handing it in counts as a notice, so the hold has a reading
        /// at once.
        /// </summary>
        /// <remarks>Process-wide, like the notices: one operator list serves
        /// every rig. A rig with no <see cref="OpenParms.GetOperatorCallsign"/>
        /// of its own still holds nothing (the gate is not installed), exactly
        /// as before; this source only decides what an installed gate reads.
        /// </remarks>
        public static Func<string>? MicHoldCallsignSource
        {
            get => Volatile.Read(ref _micHoldCallsignSource);
            set
            {
                Volatile.Write(ref _micHoldCallsignSource, value);
                NoteTransmitRefusalMayHaveChanged();
            }
        }

        // What the last reading found. Starts missing: before any reading the
        // hold holds, the safe side.
        private static volatile bool _operatorCallsignMissingAtLastNotice = true;

        // Readings are numbered as they start, and only a reading newer than the
        // one in place is kept, so a slow reading that finishes after a later
        // one can never put back the older answer.
        private static readonly object _callsignReadingGate = new object();
        private static long _callsignReadingsStarted;
        private static long _callsignReadingKept;

        private static void TakeCallsignReading()
        {
            long reading = Interlocked.Increment(ref _callsignReadingsStarted);
            Func<string>? source = MicHoldCallsignSource;
            // No source reads as missing (the hold's safe side), unlike the
            // doors' CallsignMissing(null), which means "not installed"; a
            // source that throws reads as missing there too.
            bool missing = source == null || CallsignMissing(source);
            lock (_callsignReadingGate)
            {
                if (reading <= _callsignReadingKept) return;
                _callsignReadingKept = reading;
                _operatorCallsignMissingAtLastNotice = missing;
            }
        }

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
            // The same question as OperatorCallsignMissing, answered from the
            // last notice's reading instead of the operator list (#1407): the
            // switch, then whether this rig's gate is installed at all (a
            // delegate field read, never invoked here), then the reading.
            if (CallsignCheckOn && Callouts?.GetOperatorCallsign != null && _operatorCallsignMissingAtLastNotice)
                return "no operator callsign is entered and the callsign check is on";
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
                    // Deferred (#1438): this is the audio callback, and a direct
                    // trace waits on the listener's lock and the disk.
                    Tracing.TraceLineDeferred(held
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
