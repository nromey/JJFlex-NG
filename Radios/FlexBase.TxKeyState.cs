using System;

namespace Radios
{
    public partial class FlexBase
    {
        private Func<bool>? _transmitKeySource;

        /// <summary>
        /// Whether the radio is keyed, for the transmit audio chain (Sprint 49
        /// Track H, items B and E): our Mox OR the radio's own interlock saying
        /// it is transmitting. Not <see cref="Transmit"/> alone, because VOX
        /// (and a hardware key) keys only the interlock, so a key state built
        /// on our Mox would miss every VOX over: changes would land mid-over
        /// and the gate would never reset at a VOX key-down. FlexLib's own
        /// <c>IsInterlockMox</c> counts the same three interlock states as
        /// <see cref="RadioInterlockReportsTransmit"/> (PTTRequested,
        /// Transmitting, UnkeyRequested; verified read-only in
        /// <c>FlexLib_API/FlexLib/Radio.cs</c>, 2026-11-18). Anything that
        /// throws reads as keyed, which only ever defers a change.
        /// </summary>
        public bool TransmitKeyedOrInterlock
        {
            get
            {
                try { return Transmit || RadioInterlockReportsTransmit; }
                catch { return true; }
            }
        }

        /// <summary>
        /// The radio transmits, or something of ours is about to make it or is
        /// not over yet: a key of ours from the moment it is admitted until its
        /// release is answered, a tune asked for or up (a stranded tune key
        /// counts), an antenna tuner cycle, and a Morse send waiting or being
        /// sent. <see cref="TransmitKeyedOrInterlock"/> is only what has been
        /// reported, which comes later than the key and can fall in the middle
        /// of a message. For what must not be done in or just before an over
        /// (#1049, #1431). Anything that throws reads as transmitting.
        /// </summary>
        public bool TransmittingOrAboutTo
        {
            get
            {
                try
                {
                    return TransmitKeyedOrInterlock || TxCaptureKeyPending || CwSendPendingOrUp
                        || TuneAskedOrUp || TuningNow;
                }
                catch { return true; }
            }
        }

        // Morse text of ours accepted and not yet through the command queue.
        private int _cwSendsWaiting;
        // When we last handed the radio Morse text, or a report last kept it
        // going (NoteCwCharacterReported); 0 for neither.
        private long _cwSendingTick;
        // Characters of the text we handed it that no report has been taken for.
        private int _cwCharsUnreported;

        /// <summary>
        /// A Morse send of ours is waiting in the command queue, or was given
        /// to the radio (or had a character reported sent) in the last
        /// <see cref="TxKeyAdmissionFreshMs"/>. The radio does not say that a
        /// message is over, so between characters this is what is known.
        /// </summary>
        private bool CwSendPendingOrUp
        {
            get
            {
                return System.Threading.Volatile.Read(ref _cwSendsWaiting) > 0 || CwSendingLately;
            }
        }

        private void NoteCwSending() =>
            System.Threading.Volatile.Write(ref _cwSendingTick, Math.Max(1, Environment.TickCount64));

        private bool CwSendingLately
        {
            get
            {
                long at = System.Threading.Volatile.Read(ref _cwSendingTick);
                return at != 0 && Environment.TickCount64 - at < TxKeyAdmissionFreshMs;
            }
        }

        /// <summary>Morse text of ours handed to the radio, behind what is still going out.</summary>
        private void NoteCwGiven(int characters)
        {
            if (!CwSendingLately) System.Threading.Volatile.Write(ref _cwCharsUnreported, 0);
            System.Threading.Interlocked.Add(ref _cwCharsUnreported, characters);
            NoteCwSending();
        }

        /// <summary>
        /// The radio reports a character sent, by any station: it does not say
        /// which. So a report can keep a send of ours going, but not bring back
        /// one that is over, and not more often than ours had characters. The
        /// radio's own transmit state covers the rest.
        /// </summary>
        private void NoteCwCharacterReported()
        {
            if (!CwSendingLately || System.Threading.Volatile.Read(ref _cwCharsUnreported) <= 0) return;
            System.Threading.Interlocked.Decrement(ref _cwCharsUnreported);
            NoteCwSending();
        }

        private void CwSendLeftTheQueue() => System.Threading.Interlocked.Decrement(ref _cwSendsWaiting);

        /// <summary>Queue Morse text, counted until it has run or been dropped. The queue's own answer is returned.</summary>
        private bool EnqueueCw(cwText cw, string name)
        {
            System.Threading.Interlocked.Increment(ref _cwSendsWaiting);
            if (q.Enqueue(AdmittedCw(cw), name, CwSendLeftTheQueue)) return true;
            CwSendLeftTheQueue();
            return false;
        }

        /// <summary>The capture device the transmit microphone stream uses, by name, or "" before one is resolved (Sprint 49 Track H, repair round 1, R1).</summary>
        public string TransmitCaptureDeviceName => remoteInputDevice?.Name ?? "";

        /// <summary>One delegate for <see cref="TransmitKeyedOrInterlock"/>, made once, for the audio thread to ask every buffer.</summary>
        public Func<bool> TransmitKeySource => _transmitKeySource ??= () => TransmitKeyedOrInterlock;
    }
}
