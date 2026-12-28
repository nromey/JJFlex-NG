using System.Diagnostics;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// FlexBase, an automatic tune's start revoked by a stop (batch 14 repair 11).
    /// </summary>
    /// <remarks>
    /// <para><b>Why.</b> In automatic type a start queues two writes, our key
    /// (Transmit = true) and the radio's "atu start", and sets the latch. A stop
    /// accepted before the command worker had run them cleared the latch and
    /// queued our unkey, but the queued key and "atu start" still went out
    /// after it: FlexLib sends "atu start" unconditionally. Codex's B1 on
    /// db03106b, from the source; not seen on a radio.</para>
    /// <para><b>The rule.</b> Every change of the automatic latch takes a new
    /// generation, and a start's two writes go out only while their generation
    /// is still the current one, checked under the same lock a stop takes to
    /// move it. So a stop either comes first and the start is never written, or
    /// comes after the write and its own queued unkey follows. The same shape
    /// as the plain carrier's write generation (FlexBase.TuneAnswer.cs).</para>
    /// </remarks>
    public partial class FlexBase
    {
        private readonly object _atuStartGate = new object();
        private long _atuStartGen;
        /// <summary>The generation whose key-on our automatic start queued, or -1.</summary>
        private long _atuKeyQueuedFor = -1;

        /// <summary>
        /// A new automatic-latch generation: revokes every start not yet written.
        /// When the previous generation's key-on was already queued (the start's
        /// first write ran) and has not been written, the stop also revokes it,
        /// through the queue's own revocation of admitted transmit work, so no
        /// key goes out after the stop. Unkeys are never revoked.
        /// </summary>
        private long NextAtuStartGeneration()
        {
            bool revokeKey;
            long now;
            lock (_atuStartGate)
            {
                long prev = _atuStartGen;
                revokeKey = _atuKeyQueuedFor == prev && !_ownKeyRequested;
                now = ++_atuStartGen;
            }
            if (revokeKey) RevokeAdmittedTransmitWork("an automatic tune was stopped before its key went out");
            return now;
        }

        /// <summary>
        /// Run one of an automatic start's writes only if no later change of the
        /// latch has revoked it, holding the gate across the write.
        /// </summary>
        private void WriteAtuStartIfCurrent(long generation, string what, System.Action write)
        {
            lock (_atuStartGate)
            {
                if (generation != _atuStartGen)
                {
                    Tracing.TraceLine("FlexTunerOn: " + what + " not sent; a stop revoked this automatic start", TraceLevel.Info);
                    return;
                }
                // Nor when the operator now has no callsign (#1477): asked under
                // one operator, run under another. Settled as the hold below is.
                if (HeldForNoCallsignSilently("the automatic tuner's " + what))
                {
                    _FlexTunerOn = false;
                    System.Threading.Volatile.Read(ref _tunerKeyTicket)?.Revoke(
                        "the operator has no callsign, so the automatic tuner's start was held");
                    return;
                }
                // Neither the tuner's key nor its "atu start" goes out while an
                // Audio Check holds the transmitter (#1444, repair round seven).
                if (CheckHoldsTransmitterSilently("the automatic tuner's " + what))
                {
                    _FlexTunerOn = false;
                    // And the tuner's key already queued by this start's first
                    // write is revoked with it (repair round eight): it would
                    // otherwise run after this and key over the check.
                    System.Threading.Volatile.Read(ref _tunerKeyTicket)?.Revoke(
                        "an Audio Check holds the transmitter, so the automatic tuner's start was held");
                    return;
                }
                write();
            }
        }

        /// <summary>
        /// The automatic start's "atu start" was refused before any byte went
        /// (#1444, repair round fourteen): the hold at the bytes found an Audio
        /// Check holding the transmitter. Settled as the hold at the run settles
        /// it: the latch off, and this start's queued tuner key revoked.
        /// </summary>
        private void SettleAtuStartNotWritten(string why)
        {
            _FlexTunerOn = false;
            System.Threading.Volatile.Read(ref _tunerKeyTicket)?.Revoke(
                "the automatic tuner's start was not written, so its key may not go");
            Tracing.TraceLine("FlexTunerOn: atu start not written - " + why, TraceLevel.Warning);
        }

        /// <summary>
        /// Run <paramref name="write"/>, a FlexLib call that sends one line, and
        /// say why when that line was refused before any byte went (repair round
        /// fourteen, MIGRATION.md item 35); null when it was written, failed at
        /// its writer, or nothing reported.
        /// </summary>
        internal static string FirstLineNotWritten(System.Action write)
        {
            // Its own watch (repair round fifteen): one opened by a handler the
            // write raises cannot reset or take this one.
            using var watch = Flex.Smoothlake.FlexLib.CommandCommunicationBase.WatchFirstLine();
            write();
            return watch.Outcome(out string why)
                == Flex.Smoothlake.FlexLib.CommandLineOutcome.NotWritten ? why ?? "it was not written" : null;
        }

        // ── The automatic tuner's own queued key (#1444, repair round eight) ──

        /// <summary>
        /// The automatic tuner's latest queued key: revoked when its start is
        /// held, read at the key's write and at its bytes. Only that one key: a
        /// check's own key and every other key are never revoked by it, which
        /// <see cref="RevokeAdmittedTransmitWork"/> would do (it revokes all
        /// admitted transmit work, the check's key included).
        /// </summary>
        private TunerKeyTicket _tunerKeyTicket;

        private TunerKeyTicket IssueTunerKeyTicket()
        {
            var ticket = new TunerKeyTicket();
            System.Threading.Volatile.Write(ref _tunerKeyTicket, ticket);
            return ticket;
        }

        /// <summary>One tuner key's revocation, read with nothing but memory at its bytes.</summary>
        internal sealed class TunerKeyTicket
        {
            private string _revoked;
            /// <summary>Why this key may not be written, or null.</summary>
            internal string Revoked => System.Threading.Volatile.Read(ref _revoked);
            internal void Revoke(string why) => System.Threading.Interlocked.CompareExchange(ref _revoked, why, null);
        }
    }
}
