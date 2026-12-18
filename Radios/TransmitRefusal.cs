using System;
using Flex.Smoothlake.FlexLib;

namespace Radios
{
    /// <summary>What a <see cref="TransmitRefusalWatch"/> found this time round.</summary>
    public enum RefusalWatchStep
    {
        /// <summary>Nothing to say yet.</summary>
        Wait,

        /// <summary>The key it was asked for is over (released, replaced, or
        /// the radio or session gone): say nothing, ever.</summary>
        Abandon,

        /// <summary>The radio is transmitting, on no other client's account.</summary>
        Keyed,

        /// <summary>The window has passed and the radio has positively said
        /// it will not transmit (<see cref="TuneReading.RadioRefuses"/>).</summary>
        Refused,

        /// <summary>The window has passed with no refusal and no key of ours
        /// reported: another station's carrier, or a radio that has said
        /// nothing. Not a refusal, so nothing is said.</summary>
        Unanswered,
    }

    /// <summary>
    /// One key's wait for the radio to transmit, after our own key-down for
    /// push to talk, the lock or the automatic tuner's start (#1419). Modelled
    /// on <see cref="TuneAnswerWatch"/>, with no timer of its own: the host's
    /// tick steps it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// VERIFIED in the 8600's trace at 29.740 MHz, past the top of 10 metres:
    /// the interlock read NotReady when the offset was set; then our
    /// "Transmitting on slice A, locked" and the transmit tone; then the
    /// radio's own "Interlock is preventing transmission". Nothing of ours
    /// read the interlock after the key, so the claim stood.
    /// </para>
    /// <para>
    /// <b>Only a refusal is spoken.</b> A key the radio takes is silent here
    /// (the key-down already said it), and so is the window running out with
    /// no refusal: another station's carrier is not a refusal of ours, and an
    /// unread <c>TXAllowed</c> is not one either. <b>A refusal waits the whole
    /// window</b>, as the tune's answer does: the interlock may already read
    /// not ready at the press, before the radio has answered it.
    /// </para>
    /// </remarks>
    public sealed class TransmitRefusalWatch
    {
        private readonly Func<TuneReading> _read;
        private readonly Func<bool> _stillOwed;
        private readonly Func<long> _elapsedMs;
        private readonly Func<bool> _transmittingIsOurs;

        /// <param name="read">The radio now.</param>
        /// <param name="stillOwed">False once the key this watch belongs to is
        /// over, however it ended.</param>
        /// <param name="elapsedMs">Time since the key was asked for.</param>
        /// <param name="transmittingIsOurs">True when the radio's Transmitting
        /// answers THIS key's own write (#1419, repair round 3): its ON was
        /// written and a Transmitting report came after it. Null for a host
        /// with no key of its own to tie it to.</param>
        public TransmitRefusalWatch(Func<TuneReading> read, Func<bool> stillOwed, Func<long> elapsedMs,
            Func<bool> transmittingIsOurs = null)
        {
            _read = read;
            _stillOwed = stillOwed;
            _elapsedMs = elapsedMs;
            _transmittingIsOurs = transmittingIsOurs;
        }

        /// <summary>The reading the last step decided on.</summary>
        public TuneReading Last { get; private set; }

        /// <summary>One look at the radio.</summary>
        public RefusalWatchStep Step()
        {
            if (!_stillOwed()) return RefusalWatchStep.Abandon;
            Last = _read();
            // Keyed only on evidence tied to this key's own write (repair round
            // 3): a carrier still reported from before it is not its answer.
            if (Last.Transmitting && !Last.AnotherClient && (_transmittingIsOurs?.Invoke() ?? true)) return RefusalWatchStep.Keyed;
            if (_elapsedMs() < TuneAnswer.WaitMs) return RefusalWatchStep.Wait;
            return Last.RadioRefuses && !Last.AnotherStationTransmitting
                ? RefusalWatchStep.Refused
                : RefusalWatchStep.Unanswered;
        }

        /// <summary>
        /// The radio has already said, before any key of ours, that it will not
        /// transmit: refuse the press and send no key (#1419, ruled by Noel
        /// 2026-12-16 13:59, "agreed": refuse at the press from the radio's own
        /// reading). Pure, for the push to talk and lock doors.
        /// </summary>
        /// <remarks>
        /// <para>Read from the 8600's trace of 2026-12-16 (08:03 bench): out of
        /// band the radio reported <c>NotReady</c>, reason OUT_OF_BAND or
        /// PA_RANGE, and <c>TXAllowed</c> false long before any press, and held
        /// them; with no transmit slice it reported <c>Receive</c>, reason
        /// NO_TX_ASSIGNED, <c>TXAllowed</c> false. In the band it reported
        /// <c>Ready</c> with <c>TXAllowed</c> true; a key went PTTRequested,
        /// then Transmitting, and the unkey UnkeyRequested, then Ready.</para>
        /// <para><b>NotReady refuses. <c>TXAllowed</c> false refuses only outside
        /// Ready, PTTRequested, UnkeyRequested and Transmitting</b>: the same
        /// trace shows the radio's status line reaching Ready while FlexLib still
        /// held the old <c>TXAllowed</c> false, for the millisecond until the
        /// next line, and a reading that is merely on its way up or down is not a
        /// refusal. An unread <c>TXAllowed</c> never refuses, and neither does a
        /// radio that is transmitting, ours or another station's (another
        /// station has its own door, <c>AnotherStationTransmitting</c>).</para>
        /// </remarks>
        public static bool RefusesBeforeTheKey(InterlockState state, TuneReading now)
        {
            if (now.Transmitting || now.AnotherStationTransmitting) return false;
            if (state == InterlockState.NotReady) return true;
            if (now.TxAllowed != false) return false;
            return state is not (InterlockState.Ready or InterlockState.PTTRequested
                                 or InterlockState.UnkeyRequested or InterlockState.Transmitting);
        }
    }

    /// <summary>
    /// The one place that decides whether the radio's own refusal warning is
    /// spoken, so a refusal is said once and not twice (#1419). One per rig.
    /// </summary>
    /// <remarks>
    /// <para>The rule:</para>
    /// <list type="bullet">
    /// <item>A key of ours is answered by its own watch (push to talk, the
    /// lock, the automatic tuner's start, the tune carrier). While that watch
    /// is open, the radio's warning ("Interlock is preventing transmission",
    /// which the 8600 sends a few milliseconds after the key) is traced and
    /// not spoken: the watch says the refusal when its window ends.</item>
    /// <item>With no watch open (a foot switch, a hand microphone, VOX,
    /// another program's key), the radio's warning is spoken, when the
    /// radio's interlock reads a refusal.</item>
    /// <item>Either way a refusal is said once while it stands: the radio
    /// sends its warning in answer to each key command AND each unkey command
    /// while its interlock refuses (the 8600's trace of 2026-12-15: about 4 ms
    /// after the key, and in the same millisecond as our unkey; nothing in
    /// between), and a refusal a watch has already said is not said again by
    /// the unkey's copy. It may be said again once the interlock has stopped
    /// refusing, or when we key again (every key of ours gets its own
    /// answer).</item>
    /// <item>A warning held back for a watch is kept, so it is not lost when
    /// that watch ends without a verdict of its own (repair round 1): the host
    /// takes it with <see cref="WatchClosedUnanswered"/>. A report that the
    /// interlock no longer refuses drops it, so it is never said after the
    /// refusal ended.</item>
    /// </list>
    /// <para>Thread-safe: the warning arrives on FlexLib's reader thread and
    /// the watches run on the UI thread.</para>
    /// </remarks>
    public sealed class TransmitRefusalNotice
    {
        /// <summary>How long past its window a watch counts as open, for a
        /// host whose tick is late (the transmit health tick is one second).</summary>
        public const int WatchGraceMs = 1000;

        private readonly object _gate = new();
        private long _watchOpenUntil = long.MinValue;
        private bool _said;
        private TuneReading? _heldBack;

        /// <summary>
        /// A watch of ours opened for a new key: a new answer is owed. Opened
        /// again while one is still open (a host that opens the notice before
        /// its keying write and its watch after it, repair round 1), it only
        /// extends the window and keeps a warning already held back.
        /// </summary>
        public void WatchOpened(long nowMs)
        {
            lock (_gate)
            {
                bool open = nowMs < _watchOpenUntil;
                _watchOpenUntil = nowMs + TuneAnswer.WaitMs + WatchGraceMs;
                _said = false;
                if (!open) _heldBack = null;
            }
        }

        /// <summary>The watch is done; <paramref name="saidRefusal"/> when it said a refusal. A warning held back for it is dropped.</summary>
        public void WatchClosed(bool saidRefusal)
        {
            lock (_gate)
            {
                _watchOpenUntil = long.MinValue;
                _heldBack = null;
                if (saidRefusal) _said = true;
            }
        }

        /// <summary>
        /// The watch is done with no verdict of its own (a short press released
        /// before its answer, the tuner's latch cleared first): the reading the
        /// radio's warning was held back with, when one was and the refusal has
        /// not been said, which then counts as said; otherwise null (repair
        /// round 1).
        /// </summary>
        public TuneReading? WatchClosedUnanswered()
        {
            lock (_gate)
            {
                _watchOpenUntil = long.MinValue;
                TuneReading? held = _heldBack;
                _heldBack = null;
                if (held == null || _said) return null;
                _said = true;
                return held;
            }
        }

        /// <summary>The radio's interlock reported: a reading that no longer
        /// refuses ends the refusal, so the next one is said. A warning held
        /// back for a watch still open is kept: it belongs to the request that
        /// provoked it, and a short press whose radio has since recovered is
        /// still told why it did not transmit (#1419, repair round 2). With no
        /// watch open, it is dropped.</summary>
        public void InterlockReported(TuneReading now)
        {
            if (now.RadioRefuses) return;
            lock (_gate)
            {
                _said = false;
                if (_watchOpenUntil == long.MinValue) _heldBack = null;
            }
        }

        /// <summary>
        /// The radio sent its refusal warning: true when it is to be spoken,
        /// and then it counts as said. <paramref name="why"/> says why not.
        /// </summary>
        public bool RadioWarningShouldSpeak(TuneReading now, long nowMs, out string why)
        {
            lock (_gate)
            {
                if (nowMs < _watchOpenUntil)
                {
                    if (now.RadioRefuses) _heldBack = now;
                    why = "a watch of ours answers this key";
                    return false;
                }
                if (!now.RadioRefuses) { why = "the radio's interlock does not read as refusing"; return false; }
                if (_said) { why = "this refusal has already been said"; return false; }
                _said = true;
                why = "";
                return true;
            }
        }
    }
}
