using System;
using Flex.Smoothlake.FlexLib;

namespace Radios
{
    /// <summary>FlexBase, what the radio says about transmitting (#447).</summary>
    public partial class FlexBase
    {
        // FlexLib has no "reported" flag for this. It holds false from
        // construction, so the notification is our only proof the value is the
        // radio's: the same reasoning as _radioReportedAutosave (#499), and like
        // that one it belongs to a connection. Cleared at Connect, at
        // RetryConnect and when the connection falls.
        private volatile bool _txAllowedReported;

        // What this client last asked of the tune carrier, for TuneFact. Noted
        // beside the request, which goes on exactly as before: nothing here
        // gates a carrier or changes when one is written.
        private readonly object _tuneFactGate = new();
        private bool _tuneRequested;
        private long _tuneRequestedAtMs;

        /// <summary>The number of the tune ON the standing request is for (#1442's numbering); 0 for an off, or none.</summary>
        private long _tuneRequestedOn;

        /// <summary>
        /// The number of the newest tune ON that reached its bytes question
        /// (#1455 repair round 3). Set BEFORE the ON asks whether it was
        /// revoked, and the revocation sets its own mark before it reads this,
        /// so of the two at least one sees the other: either the revocation
        /// leaves the request to the writer, which settles it, or the ON finds
        /// itself revoked and never goes.
        /// </summary>
        private long _latestTuneOnAtItsBytes;

        /// <summary>The clock a request is timed by. For tests.</summary>
        internal Func<long> TuneFactClock { get; set; } = () => Environment.TickCount64;

        /// <summary>A tune was asked for, or asked off. On the caller's thread, so a door on that thread sees it at once, ahead of the command queue.</summary>
        /// <param name="onNumber">The ON's own number when <paramref name="on"/>; its request ends when that ON is known never to reach the radio.</param>
        private void NoteTuneRequest(bool on, long onNumber = 0)
        {
            lock (_tuneFactGate)
            {
                _tuneRequested = on;
                _tuneRequestedOn = on ? onNumber : 0;
                if (on) _tuneRequestedAtMs = TuneFactClock();
            }
        }

        /// <summary>
        /// The tune ON numbered <paramref name="onNumber"/> will never reach the
        /// radio (#1455 repair round 3, Codex's unasked recheck): dropped,
        /// revoked, held by a teardown, or a no-op because FlexLib's cache
        /// already read on for a tune that was not ours. Its request ends
        /// here, so it cannot make a later tune of someone else's look like
        /// ours. A later request, for a later ON or an off, is untouched. The
        /// release debt (<c>_ownTuneRequested</c>, <c>OwnKey</c>) is not this.
        /// </summary>
        private void EndTuneRequestThatNeverWent(long onNumber, string why)
        {
            if (onNumber == 0) return;
            bool ended = false;
            lock (_tuneFactGate)
            {
                if (_tuneRequested && _tuneRequestedOn == onNumber)
                {
                    _tuneRequested = false;
                    _tuneRequestedOn = 0;
                    ended = true;
                }
            }
            if (ended)
                JJTrace.Tracing.TraceLine("TuneWrite: the request for tune ON number " + onNumber + " has ended - " + why
                    + "; it never reached the radio, so no tune flag is ours by it", System.Diagnostics.TraceLevel.Info);
        }

        /// <summary>A tune ON of ours is asked and has not yet reached its bytes: a request standing, or an ON queued. Intent, never provenance (#1455 repair round 3).</summary>
        private bool OurTuneAskStanding()
        {
            lock (_tuneFactGate)
            {
                if (_tuneRequested) return true;
            }
            return _tuneOnQueued;
        }

        // ── The tune write's own life in the command queue (2026-11-02) ──────
        //
        // A tune-ON sits in the command queue until the worker runs it, and until
        // then it can still key the radio. Codex showed two ways that went wrong
        // in Check your audio: the request's answer window expired at 1.5 s while
        // the ON was still queued, so Escape closed the window ahead of a carrier;
        // and an OFF cleared the request at once while the ON ahead of it still
        // ran, so a second Escape closed before it keyed. A timeout is not a
        // command's lifetime. So every tune write takes a generation, a later
        // write REVOKES an earlier ON that has not run, and a queued ON is
        // counted by TuneAskedOrUp until it has run or been revoked.

        private readonly object _tuneWriteGate = new();
        private long _tuneWriteGen;
        private bool _tuneOnQueued;

        // ── A tune ON whose NotKeyed answer was already said (#1442; #1419
        // repair round 4) ──
        //
        // Codex's re-check held the command queue across the tune's 1.5 s
        // answer: the radio read NotReady, the watch said the refusal, the
        // radio then read Ready, and the queue wrote "transmit tune 1" - a
        // carrier the operator had just been told did not happen. A later
        // write's generation cannot stand in for this: nothing later is
        // written. So each tune ON is numbered when asked, the answer revokes
        // every ON up to its own number, and the ON asks at its bytes, under
        // the transport's write gate, whether it was revoked: a revocation
        // either comes first and the ON never goes, or the ON has begun (the
        // writer is called straight after that question). Nothing here waits:
        // the revocation is a number, never the write lock, which a write holds
        // across its bytes.
        private long _tuneOnsAsked;
        private long _tuneOnsRevokedThrough;
        private long _latestQueuedTuneOn;

        /// <summary>
        /// The number of the latest tune ON asked for (#1442). A door that
        /// answers a tune reads it right after asking, and revokes through it
        /// (<see cref="RevokeTuneOnsThrough"/>) when the answer is that the
        /// tune did not key.
        /// </summary>
        public long TuneOnsAsked => System.Threading.Interlocked.Read(ref _tuneOnsAsked);

        /// <summary>For tests and the trace: tune ONs dropped because their NotKeyed answer came first.</summary>
        internal int TuneOnsDroppedAfterTheirAnswer { get; private set; }

        /// <summary>For tests and the trace: tune ONs whose writer finished after their NotKeyed answer, and whose OFF was written at once behind them (#1442, repair round 5).</summary>
        internal int TuneOnsTurnedOffAfterTheirAnswer { get; private set; }

        private bool TuneOnRevoked(long number) =>
            number != 0 && number <= System.Threading.Interlocked.Read(ref _tuneOnsRevokedThrough);

        /// <summary>
        /// The tune numbered <paramref name="through"/>, and every tune ON asked
        /// before it, has been answered NotKeyed and the operator told so
        /// (#1442): any of them still on its way to the radio is dropped, at
        /// the latest at its bytes; one whose writer was already running is
        /// followed, when that writer returns, by its OFF on the same
        /// connection (repair round 5). A tune ON asked after this is
        /// untouched, and an OFF is never revoked. Never waits.
        /// </summary>
        public void RevokeTuneOnsThrough(long through, string why)
        {
            if (through <= 0) return;
            long seen;
            do
            {
                seen = System.Threading.Interlocked.Read(ref _tuneOnsRevokedThrough);
                if (seen >= through) return;
            }
            while (System.Threading.Interlocked.CompareExchange(ref _tuneOnsRevokedThrough, through, seen) != seen);
            // The standing request ends with its ON's revocation when that ON
            // has not reached its bytes (#1455 repair round 3, Codex's unasked
            // recheck): nothing went out, and no flag fall will ever come to
            // end it. One already at its bytes is left to its writer.
            long requestedOn = 0;
            lock (_tuneFactGate)
            {
                if (_tuneRequested && _tuneRequestedOn != 0 && _tuneRequestedOn <= through) requestedOn = _tuneRequestedOn;
            }
            if (requestedOn != 0 && System.Threading.Interlocked.Read(ref _latestTuneOnAtItsBytes) < requestedOn)
                EndTuneRequestThatNeverWent(requestedOn, "revoked by its NotKeyed answer before its bytes");
            // A fall held only because it came before any interlock report
            // named a handle (#1452 repair round 3) is answered by this.
            EndEarlyZeroHoldOnRevocation(through);
            // The queued-ON flag, cleared now when the write lock is free and
            // the latest queued tune write is one of these ONs; otherwise the
            // revoked ON clears it when the queue reaches it.
            if (System.Threading.Monitor.TryEnter(_tuneWriteGate))
            {
                try
                {
                    if (_tuneOnQueued && _latestQueuedTuneOn != 0 && _latestQueuedTuneOn <= through) _tuneOnQueued = false;
                }
                finally { System.Threading.Monitor.Exit(_tuneWriteGate); }
            }
            JJTrace.Tracing.TraceLine("TuneWrite: tune ONs through number " + through + " revoked - " + why
                + "; one still queued is dropped, at the latest at its bytes, and one already in its writer is followed by its tune off", System.Diagnostics.TraceLevel.Info);
        }

        /// <summary>
        /// Queue one write of FlexLib's tune flag. A later write revokes an ON
        /// that has not yet run: it is dropped, never sent after a stop. An OFF
        /// always runs. The check and the write share a lock with the revoking
        /// setter, so an ON is either sent before the later write's generation
        /// is taken, and its flag is then up for every door to see, or never.
        /// </summary>
        /// <param name="held">Run instead of the write when an Audio Check teardown,
        /// or an operator with no callsign (#1477), holds an ON.</param>
        private void EnqueueTuneWrite(bool value, string what, Action held) =>
            EnqueueTuneWrite(value, what, held, ownCarrierOnly: false);

        /// <param name="ownCarrierOnly">An OFF that must not touch another
        /// client's carrier (a teardown's, #596 repair round 2): at the write it
        /// re-reads the radio's transmitting client and its connection, and
        /// sends nothing when either has changed to someone else's.</param>
        private void EnqueueTuneWrite(bool value, string what, Action held, bool ownCarrierOnly) =>
            EnqueueTuneWrite(value, what, held, ownCarrierOnly, unconditional: false);

        /// <param name="unconditional">DELIBERATELY UNCONDITIONAL (#1442, repair
        /// round 8): an OFF that asks nothing, for the safety stops only
        /// (<see cref="DropCarrierUnconditionally"/>). Every other OFF is our
        /// own release, refused and owed while another station's carrier is up.</param>
        private void EnqueueTuneWrite(bool value, string what, Action held, bool ownCarrierOnly, bool unconditional)
        {
            // The rig's transmissions asked as this write is: an owed tune off
            // ends only the tune it was asked for (repair round 8).
            long askedAtThisWrite = TransmissionsAsked;
            Radio owner = theRadio;
            object connection = owner?.CurrentCommandConnection;
            long gen;
            // Numbered when asked (#1442), so its answer can revoke it.
            long onNumber = value ? System.Threading.Interlocked.Increment(ref _tuneOnsAsked) : 0;
            // A stranded key's automatic unkey (#1452 J1): carried into the
            // queued write itself (repair round 7, both of Codex's rechecks of
            // round 6), so its own question is asked again at the write, at the
            // transport's admission and at the bytes. Read from the thread-static
            // only here, where it is set.
            StrandedTuneKey unkeyFor = value ? null : t_strandedUnkeyFor;
            // A Stop asked while a key of ours is stranded (#1452 repair round
            // 8, Codex's unasked recheck 7, B3) is the ordinary own release of
            // that key, whatever its automatic unkey's write receipt did to the
            // request: refused for another station's carrier, it is owed once,
            // under the newer-write and connection rules every own off keeps.
            // Never the automatic unkey's (which owes nothing) nor a safety stop's.
            bool stopOnAStrand = !value && unkeyFor == null && !unconditional && TuneKeyStranded;
            lock (_tuneWriteGate)
            {
                gen = ++_tuneWriteGen;
                _tuneOnQueued = value;
                _latestQueuedTuneOn = onNumber;
                // A stranded key's automatic unkey (#1452 J1, repair round 6): its write, by generation.
                unkeyFor?.NoteUnkeyGen(gen);
            }
            NoteTuneRequest(value, onNumber);
            // A tune carrier is a transmission too (#863 S1, repair round 6).
            OwnKey tuneKey = null;
            if (value)
            {
                long asked = NoteTransmissionAsked(carrier: false);
                // Our tune, recorded as asked BEFORE anything is written (round 11,
                // Codex's #596 B17): possibly keyed for every restore until it is
                // known never to have gone out, or has ended.
                tuneKey = new OwnKey(asked, System.Threading.Volatile.Read(ref _latestOwnTune),
                    connection as Flex.Smoothlake.FlexLib.CommandConnection) { What = "tune" };
                System.Threading.Volatile.Write(ref _latestOwnTune, tuneKey);
            }
            // The tune this OFF ends (round 12, Codex's #596 F5): the one current
            // when it was asked.
            var tuneOffFor = value ? null : System.Threading.Volatile.Read(ref _latestOwnTune);
            bool queued = q != null && q.Enqueue((FunctionDel)(() =>
            {
                bool tuneWritten = false;
                // This ON's own setter ran on a pinned connection and nothing
                // refused its bytes (round 10, Codex's re-check of round 9):
                // only then can an ON that wrote nothing be continuing a tune
                // of ours still up. One revoked, dropped or held before its
                // writer continues nothing.
                bool ownSetterTookIt = false;
                // FlexLib's tune flag already read on, at this ON's setter, for
                // a rise held as not ours (#1455 repair round 3).
                bool overATuneNotOurs = false;
                // Its OFF, written because its answer came while its writer ran
                // (#1442, repair round 5), dated for the tune's own record.
                bool offAfterItsAnswer = false;
                long offAfterItsAnswerMark = 0;
                try
                {
                lock (_tuneWriteGate)
                {
                    bool latest = gen == _tuneWriteGen;
                    if (value && !latest)
                    {
                        JJTrace.Tracing.TraceLine("TuneWrite: an ON for the " + what + " was revoked by a later write before it ran", System.Diagnostics.TraceLevel.Info);
                        return;
                    }
                    // Its answer already said it did not key (#1442).
                    if (value && TuneOnRevoked(onNumber))
                    {
                        TuneOnsDroppedAfterTheirAnswer++;
                        JJTrace.Tracing.TraceLine("TuneWrite: an ON for the " + what + " (number " + onNumber
                            + ") was dropped: the radio's NotKeyed answer to it was already said", System.Diagnostics.TraceLevel.Info);
                        if (latest) _tuneOnQueued = false;
                        return;
                    }
                    if (value && (TeardownHeldSilently(what) || HeldForNoCallsignSilently(what) || CheckHoldsTransmitterSilently(what)))
                    {
                        if (latest) _tuneOnQueued = false;
                        held?.Invoke();
                        return;
                    }
                    if (!value && ownCarrierOnly)
                    {
                        OwnTuneOffAtTeardown(owner, connection, what, gen, tuneOffFor, askedAtThisWrite);
                        if (latest) _tuneOnQueued = false;
                        return;
                    }
                    var radio = theRadio;
                    if (value)
                    {
                        // Our tune ON goes out when the cache read off; a report may
                        // clear the cache again at once, so the request is what counts.
                        bool wasOn = radio.TXTune;
                        // Or over a carrier the interlock positively names as
                        // another client's, with no new rise of the flag to
                        // hold (#1455 repair round 5, Codex's unasked recheck
                        // 4): a cache left high by our radio-ended tune is
                        // then their tune's, and a no-op over it continues
                        // nothing of ours and must not consume an owed off.
                        overATuneNotOurs = wasOn && (TuneRiseHeldAsNotOurs || AnotherStationsCarrier(radio) != null);
                        // Whether it really went out (repair round 10, B16), and
                        // at its bytes whether its NotKeyed answer came first
                        // (#1442): one decision with the revocation.
                        var tuneConnection = radio.CurrentCommandConnection;
                        bool revokedAtTheBytes = false;
                        // And whether it was refused before any byte went (repair
                        // round fourteen, MIGRATION.md item 35): the hold at the
                        // bytes, asked under the transport's write gate, may refuse
                        // an ON a check's claim opened behind.
                        using var tuneWatch = Flex.Smoothlake.FlexLib.CommandCommunicationBase.WatchFirstLine();   // its own (repair round fifteen)
                        // Our tune is ON THE AIR from its bytes, not from this
                        // setter's return (#1452 repair round 2): a radio report
                        // can land between the two, and must find it ours.
                        using (var pin = tuneConnection != null ? Flex.Smoothlake.FlexLib.CommandWritePin.Pin(tuneConnection,
                            atTheBytes: () =>
                            {
                                // Marked before the revocation question (#1455 repair round 3): see _latestTuneOnAtItsBytes.
                                System.Threading.Interlocked.Exchange(ref _latestTuneOnAtItsBytes, onNumber);
                                if (TuneOnRevoked(onNumber)) return "the radio's NotKeyed answer to this tune was already said";
                                // The operator may have changed to one with no callsign (#1477).
                                if (NoCallsignForQueuedKeyWhy() is { } noCallsign) return noCallsign;
                                NoteOurTuneOnAtTheBytes(gen, onNumber);
                                return null;
                            }) : null)
                        {
                            // FlexLib raises the flag's rise from inside this
                            // setter, on this thread: that rise is our own
                            // (#1455 repair round 3), even when its bytes were
                            // refused and a forced off follows.
                            t_ownTuneOnWrite++;
                            try { radio.TXTune = true; }
                            finally { t_ownTuneOnWrite--; }
                            tuneWritten = pin != null && pin.Written > 0;
                            revokedAtTheBytes = pin != null && !tuneWritten && TuneOnRevoked(onNumber) && pin.Refusal != null;
                            ownSetterTookIt = pin != null && pin.Refusal == null;
                        }
                        if (revokedAtTheBytes)
                        {
                            // FlexLib's setter caches before it sends, so its tune
                            // flag reads on for a line never written; a forced OFF
                            // puts the radio and the cache back to off. It is an
                            // unkey of ours like the one below, so it carries the
                            // same question of whose carrier is up, before, at
                            // the transport's admission and at the bytes (#1442,
                            // repair round 6): another station's carrier is never
                            // ours to unkey.
                            TuneOnsDroppedAfterTheirAnswer++;
                            JJTrace.Tracing.TraceLine("TuneWrite: an ON for the " + what + " (number " + onNumber
                                + ") was refused at its bytes: its NotKeyed answer was already said; a tune off follows",
                                System.Diagnostics.TraceLevel.Info);
                            string cleanupRefused = OwnTuneOffOnPinnedTarget(radio, tuneConnection, gen, null, out bool cleanupOff, out _);
                            // Withheld (another station's carrier, a dead link):
                            // FlexLib's tune flag still reads on for a line
                            // never written. The guard holding the wire must
                            // not make that cache count as a tune of ours
                            // (repair round 8, Codex's re-check of round 7):
                            // the display reads this write's request as
                            // revoked until a later tune write, or the flag
                            // falls.
                            if (cleanupRefused != null || !cleanupOff) _tuneCacheNotOursForGen = gen;
                            if (cleanupRefused != null || !cleanupOff)
                                JJTrace.Tracing.TraceLine("TuneWrite: the tune off behind the refused ON was NOT sent - "
                                    + (cleanupRefused ?? "the transport did not take it")
                                    + "; nothing of ours went out, and FlexLib's tune flag waits for the radio's next report"
                                    + " (an off refused for another station's carrier is owed, and traced so)",
                                    System.Diagnostics.TraceLevel.Warning);
                        }
                        else if (tuneWritten && TuneOnRevoked(onNumber))
                        {
                            // Its answer came while its writer was already running
                            // (#1442, repair round 5; Codex's re-check of round 4):
                            // admitted at its bytes, the writer stalled, the 1.5 s
                            // answer said NotKeyed and revoked it, then the writer
                            // finished. A line already handed to the writer cannot
                            // be recalled, so its OFF follows at once, here, before
                            // this item lets go of the tune's write lock: on the
                            // connection the ON went out on, as an unkey of ours
                            // (only a positive "another client's carrier" refuses
                            // it), and forced, so it puts FlexLib's cache back too.
                            // A revocation that lands after this question finds an
                            // ON that finished before its answer, which is the
                            // ordinary refused tune, unchanged.
                            // Whose carrier it is is asked at the bytes as well
                            // (repair round 6, Codex's re-check of round 5): a
                            // report naming another station that lands after the
                            // transport's admission and before the bytes refuses
                            // this OFF; asked only at admission, it went out.
                            TuneOnsTurnedOffAfterTheirAnswer++;
                            JJTrace.Tracing.TraceLine("TuneWrite: an ON for the " + what + " (number " + onNumber
                                + ") finished writing after its NotKeyed answer was said; its tune off follows at once on the same connection",
                                System.Diagnostics.TraceLevel.Info);
                            string offRefused = OwnTuneOffOnPinnedTarget(radio, tuneConnection, gen, tuneKey,
                                out offAfterItsAnswer, out offAfterItsAnswerMark);
                            if (offRefused == null && offAfterItsAnswer) { _ownTuneRequested = false; ForgetOurTuneOn("its tune off went out behind its NotKeyed answer"); }
                            else
                            {
                                offAfterItsAnswer = false;
                                if (!wasOn) _ownTuneRequested = true;   // a later OFF is still forced
                                JJTrace.Tracing.TraceLine("TuneWrite: the tune off after its NotKeyed answer was NOT sent - "
                                    + (offRefused ?? "the transport did not take it"), System.Diagnostics.TraceLevel.Warning);
                            }
                        }
                        else if (!tuneWritten && !wasOn
                            && tuneWatch.Outcome(out string notWritten)
                                == Flex.Smoothlake.FlexLib.CommandLineOutcome.NotWritten)
                        {
                            // Never written: nothing of ours is up, so nothing is
                            // requested, nothing waits for an answer, and the caller
                            // is told as for a hold at the run. FlexLib's setter put
                            // its own cache back. Silent, as the hold at the run is.
                            JJTrace.Tracing.TraceLine("TuneWrite: the " + what + " ON was not written - " + notWritten, System.Diagnostics.TraceLevel.Warning);
                            if (latest)
                            {
                                _tuneOnQueued = false;
                                NoteTuneRequest(false);
                            }
                            held?.Invoke();
                            return;
                        }
                        else if (!wasOn) _ownTuneRequested = true;
                    }
                    // The automatic unkey of a stranded key (#1452 J1, repair
                    // round 7): its own question all the way to the bytes, and
                    // never an ordinary release. One it refuses sends nothing
                    // and owes nothing.
                    else if (unkeyFor != null) StrandedUnkeyOff(unkeyFor, radio, gen, tuneOffFor, askedAtThisWrite);
                    // An ordinary OFF is forced whenever a tune may be up,
                    // whatever FlexLib's cache reads (round 8, B14). It is our
                    // own release (#1442, repair round 8): refused, then owed,
                    // while another station's carrier is up. Only the safety
                    // stops' OFF (TransmitKillSwitch.DropCarrier) asks nothing.
                    // And while a key of ours is stranded (#1452 J1, repair
                    // round 6): after an automatic unkey that did not take,
                    // the operator's Stop still sends one.
                    // And for a Stop asked on a strand another station's
                    // carrier ended before this ran (repair round 8): owed.
                    else if (radio.TXTune || _ownTuneRequested || TuneKeyStranded || stopOnAStrand)
                    {
                        if (unconditional)
                        {
                            // Unconditional: a safety stop never asks whose carrier it is.
                            if (WriteOwnOff(radio, r => r.SendTuneOff(), out long offMark)) { _ownTuneRequested = false; ForgetOurTuneOn("a safety stop's tune off was written"); NoteOwnTuneOffWritten(tuneOffFor, offMark); NoteTuneWriteAtTheBytes(gen); }
                            // Unconditional: a safety stop never asks. A link that is down takes nothing; the cache falls.
                            else radio.TXTune = false;
                        }
                        // A Stop on a strand keeps the connection it was asked
                        // on (#1452 repair round 9, Codex's unasked recheck 8):
                        // run after a reconnect, it went out on the new link
                        // over a key that was not its own. Every other own off
                        // is unchanged.
                        else OwnTuneOff(radio, stopOnAStrand ? connection : radio.CurrentCommandConnection, what, gen, tuneOffFor, askedAtThisWrite, stopOnAStrand: stopOnAStrand);
                    }
                    if (latest) _tuneOnQueued = false;
                }
                }
                finally
                {
                    // Settle the asked tune (round 11): written, or continuing a
                    // tune of ours still on (as a key continues one, round 10's
                    // S6), or never gone out. It continues one only when its
                    // own setter ran and its bytes were not refused (#1442,
                    // repair round 10, Codex's re-check of round 9): a Tune
                    // revoked before its writer returned above, and this block
                    // credited it with the earlier Tune's ON, moved the bytes
                    // mark past that Tune's owed off, and the off was lost.
                    // Nor over a tune held as not ours (#1452/#1455 repair round
                    // 4, both of Codex's round 3 rechecks): FlexLib's cache read
                    // on for ANOTHER station's Tune, so nothing of ours was
                    // continued, and crediting it moved the bytes mark past an
                    // earlier tune's owed off, which was then dropped unsent.
                    if (tuneKey != null)
                    {
                        var tc = connection as Flex.Smoothlake.FlexLib.CommandConnection;
                        bool continues = !tuneWritten && ownSetterTookIt && !overATuneNotOurs
                            && tuneKey.Previous?.OffUnwrittenOn(tc) == true;
                        if (tuneWritten || continues)
                        {
                            tuneKey.NoteOnWritten(tc);
                            // It took effect: an owed tune off asked before it is
                            // void (round 9). One asked and revoked is not. A
                            // continuation wrote nothing, so it ends no
                            // early zero's watch (#1452 repair round 5).
                            NoteTuneWriteAtTheBytes(gen, wrote: tuneWritten, anOn: true);
                        }
                        else tuneKey.NoteNeverWent();
                        // Its bytes did not go after all: not on the air (#1452 repair round 2).
                        // An early zero's watch it may have replaced stands, and
                        // is judged again on the radio's present reading
                        // (repair round 6): admission is not delivery.
                        if (!tuneWritten) { ForgetOurTuneOnThatNeverWent(gen); if (LateOwnKeyWatched) JudgeLateOwnKeyNow(); }
                        // Nor is it asked any more (#1455 repair round 3, Codex's
                        // unasked recheck): dropped, revoked, held, or a no-op
                        // because FlexLib's cache already read on. A no-op is
                        // not a successful ON: over a tune held as not ours it
                        // continues nothing of ours (and since repair round 4
                        // the release debt above agrees).
                        if (!tuneWritten && !continues)
                            EndTuneRequestThatNeverWent(onNumber, ownSetterTookIt
                                ? (overATuneNotOurs ? "a no-op: the radio-wide tune flag already read on for a tune that is not ours"
                                    : "a no-op: FlexLib's tune flag already read on")
                                : "dropped, revoked or held before its bytes");
                        // Its own OFF went out behind it (#1442, repair round 5).
                        if (offAfterItsAnswer) NoteOwnTuneOffWritten(tuneKey, offAfterItsAnswerMark);
                    }
                }
            }), "TXTune", () => NeverRan("accepted by the command queue and dropped when it closed"));
            // Never gone out only on the queue's own answer (round 12, B18).
            if (!queued) NeverRan("refused by the command queue");

            // The queue refused it, or accepted it and dropped it unrun when
            // it closed (#1455 repair round 4, Codex's unasked recheck 3):
            // neither runs the item's finally above, which ends a request
            // whose ON never reached the radio, so it is ended here, by the
            // ON's own number. The queued flag is cleared only while this ON
            // is still the latest queued write, so a newer ask stands.
            void NeverRan(string why)
            {
                tuneKey?.NoteNeverWent();
                if (!value) return;
                lock (_tuneWriteGate)
                {
                    if (_tuneOnQueued && _latestQueuedTuneOn == onNumber) _tuneOnQueued = false;
                }
                EndTuneRequestThatNeverWent(onNumber, why);
            }
        }

        /// <summary>
        /// Our own tune off behind a tune ON its NotKeyed answer revoked (#1442,
        /// repair round 6), on the connection the ON was meant for: forced, an
        /// unkey of ours (contention never refuses it), and refused by a
        /// positive "another station is transmitting" asked three times: before
        /// the write, at the transport's admission under its dispatch gate, and
        /// under its write gate immediately before the bytes. Codex's re-check
        /// of round 5 delivered the other station's report between the
        /// admission and the bytes, and an OFF asked only at the admission
        /// went out. Since repair round 7 the three questions are asked by
        /// <see cref="ReleaseOwnCarrier"/>, as for every own release, and an OFF
        /// they refuse is owed: queued again when the radio reports that
        /// carrier gone, unless a newer tune write of ours (generation
        /// <paramref name="gen"/> moved on) came first. Call it holding the
        /// tune write lock. Null when it went; otherwise why not.
        /// </summary>
        /// <param name="noteOffFor">The tune whose end a retried OFF records; null for none (the cache clean-up, whose ON never went).</param>
        private string OwnTuneOffOnPinnedTarget(Radio radio, object connection, long gen, OwnKey noteOffFor,
            out bool off, out long offMark)
        {
            bool written = false;
            long mark = 0;
            string refused = ReleaseOwnCarrier(radio, connection, "the tune off behind a refused tune", null,
                () => { written = WriteOwnOff(radio, r => r.SendTuneOff(), out mark); if (written) NoteTuneWriteAtTheBytes(gen); },
                stillOwed: () => OwnTuneOffOwed(gen),
                again: () =>
                {
                    lock (_tuneWriteGate)
                    {
                        if (!OwnTuneOffOwed(gen)) return;
                        if (OwnTuneOffOnPinnedTarget(radio, connection, gen, noteOffFor, out bool owedOff, out long owedMark) == null && owedOff)
                        {
                            _ownTuneRequested = false;
                            ForgetOurTuneOn("an owed tune off was written");
                            if (noteOffFor != null) NoteOwnTuneOffWritten(noteOffFor, owedMark);
                        }
                    }
                },
                debtIdentity: (object)noteOffFor ?? "the tune off behind tune write " + gen);
            off = written && refused == null;
            offMark = mark;
            return refused;
        }

        /// <summary>
        /// The teardown's own tune release (#596 repair round 2, B12, B14), through
        /// the one own-release helper (#1442, repair round 7): ownership asked
        /// before, at the transport's admission and at the bytes; forced, so a
        /// tune=0 report that landed while our tune ON was written cannot turn
        /// it into a no-op; and owed while another station's carrier refuses
        /// it, unless a newer tune write of ours comes first. Call it holding
        /// the tune write lock.
        /// </summary>
        private void OwnTuneOffAtTeardown(Radio owner, object connection, string what, long gen, OwnKey tuneOffFor, long asked)
        {
            bool off = false;
            long offMark = 0;
            string refused = ReleaseOwnCarrier(owner, connection, "the " + what + " off",
                () => OurCarrierToUnkey(owner, connection, "the " + what + " off") ? null : NotOurs,
                () => { off = WriteOwnOff(owner, r => r.SendTuneOff(), out offMark); if (off) NoteTuneWriteAtTheBytes(gen); },
                stillOwed: () => OwnTuneOffOwed(gen),
                again: () =>
                {
                    lock (_tuneWriteGate)
                    {
                        if (OwnTuneOffOwed(gen)) OwnTuneOffAtTeardown(owner, connection, what, gen, tuneOffFor, asked);
                    }
                },
                debtIdentity: tuneOffFor, transmissionsAtAsk: asked);
            if (refused == null && off) { _ownTuneRequested = false; ForgetOurTuneOn("the teardown's tune off was written"); NoteOwnTuneOffWritten(tuneOffFor, offMark); }
            else if (refused != NotOurs)
                JJTrace.Tracing.TraceLine("TuneWrite: the " + what + " off NOT sent at its write - "
                    + (refused ?? "the transport did not take it"), System.Diagnostics.TraceLevel.Info);
        }

        /// <summary>
        /// An owed tune off of ours still stands: no tune write of ours asked
        /// after generation <paramref name="gen"/> has reached the bytes (round
        /// 9, Codex's re-check of round 8). This asked "has any tune write been
        /// ASKED since" until then, and a second Tune stop, itself refused for
        /// the same other station's carrier, voided the first stop's debt while
        /// writing nothing; a Tune asked and dropped before its writer voided a
        /// queued clean-up the same way. Reads only.
        /// </summary>
        private bool OwnTuneOffOwed(long gen) => System.Threading.Interlocked.Read(ref _newestTuneWriteAtTheBytes) <= gen;

        /// <summary>
        /// The generation of the newest tune write of ours that reached the
        /// bytes (round 9): an ON written, or continuing a tune of ours still
        /// up, or an off written by any route, the safety stops' included.
        /// </summary>
        private long _newestTuneWriteAtTheBytes;

        /// <summary>The tune write of generation <paramref name="gen"/> reached the bytes (round 9). Never lowers the mark.</summary>
        /// <param name="wrote">False for a no-op ON credited as continuing a tune of ours (#1452 repair round 5): it ends no early zero's watch.</param>
        /// <param name="anOn">A tune ON of ours (#1452 repair round 7); false for every off.</param>
        private void NoteTuneWriteAtTheBytes(long gen, bool wrote = true, bool anOn = false)
        {
            // A stranded key of ours ends here (#1452) only for a later tune ON,
            // whose rising flag already cleared it. Our tune off going out (the
            // Stop, M1: it ends one on the radio) no longer ends it (repair
            // round 7): the radio letting go does. Only a write LATER than the
            // key's own ON (repair round 2): that ON's writer notes its bytes
            // after it returns, behind a fall that may have stranded it.
            EndStrandedTuneKeyAfterWrite(gen, "a tune write of ours reached the bytes", wrote, anOn);
            long seen;
            do
            {
                seen = System.Threading.Interlocked.Read(ref _newestTuneWriteAtTheBytes);
                if (seen >= gen) return;
            }
            while (System.Threading.Interlocked.CompareExchange(ref _newestTuneWriteAtTheBytes, gen, seen) != seen);
        }

        /// <summary>
        /// The tune write whose ON was revoked at its bytes and whose clean-up
        /// off was withheld, so FlexLib's tune flag reads on for a line never
        /// written (repair round 8); 0 for none. Until a tune write of ours at
        /// or after it reaches the bytes (round 9; "while it is still the
        /// latest write" until then), that flag is not a tune of ours: a Tune
        /// asked meanwhile that wrote nothing, because FlexLib's setter saw its
        /// own stale cache, does not make it one.
        /// </summary>
        private long _tuneCacheNotOursForGen;

        /// <summary>FlexLib's tune flag, unless it reads on only for a revoked ON never written (<see cref="_tuneCacheNotOursForGen"/>) and nothing of ours has reached the bytes since, or it is another station's tune held as not ours (#1455 repair round 2). Under the tune write lock.</summary>
        private bool TuneFlagIsOursLocked(Radio radio) =>
            TuneFlagNotAnotherStations(radio) && !(_tuneCacheNotOursForGen != 0
                && System.Threading.Interlocked.Read(ref _newestTuneWriteAtTheBytes) < _tuneCacheNotOursForGen);

        /// <summary>
        /// FlexLib's tune flag, unless the rise that raised it is held as not
        /// ours (#1455 repair round 2, Codex's unasked check B1): the flag is
        /// radio-wide, so another station's Tune raises it too, and the reads
        /// that say "our tune" (the Tune Carrier menu's check, the Tune button,
        /// the press's Stop, Check Your Audio's Escape) must not take theirs
        /// for ours. The raw flag itself (<see cref="TxTune"/>'s getter) is
        /// unchanged: the safety preflights need the radio-wide tone.
        /// </summary>
        private bool TuneFlagNotAnotherStations(Radio radio) => radio.TXTune && !TuneRiseHeldAsNotOurs;

        /// <summary>
        /// The radio's tune flag is up for a tune that is not ours: another
        /// station's Tune, held as not ours since its rise (#1455 repair round
        /// 2). For the doors that refuse a Tune press over it. Read-only; safe
        /// with no radio.
        /// </summary>
        public bool TuneUpIsAnotherStations
        {
            get
            {
                Radio radio = theRadio;
                return radio != null && radio.TXTune && TuneRiseHeldAsNotOurs;
            }
        }

        /// <summary>
        /// For a display only (#1442, repair round 6): whether a tune of ours is
        /// asked, queued or up, as <see cref="TuneAskedOrUp"/> reads it, but
        /// without waiting for a tune write in progress, which holds this lock
        /// across its bytes. Null while one does: unknown, which a display must
        /// not read as stopped (repair round 7); it asks again once the write
        /// lets go. A queued ON its NotKeyed answer has already revoked is not
        /// counted (repair round 7): it is dropped at the latest at its bytes,
        /// and its drop raises no flag to report. <see cref="TuneAskedOrUp"/>
        /// itself still counts it until the queue drops it, the safe direction
        /// for the doors that refuse on it. Nor is FlexLib's tune flag counted
        /// when it reads on only for such an ON refused at its bytes whose
        /// clean-up off was withheld (repair round 8): the guard holding the
        /// wire does not make that cache a tune of ours.
        /// </summary>
        public bool? TuneAskedOrUpWithoutWaiting
        {
            get
            {
                Radio radio = theRadio;
                if (radio == null) return false;
                // A stranded key of ours is up whatever a write holds (#1452),
                // and so may be one whose fall the interlock has not decided.
                if (TuneKeyStrandedOrUndecided) return true;
                if (!System.Threading.Monitor.TryEnter(_tuneWriteGate)) return null;
                try { return (_tuneOnQueued && !TuneOnRevoked(_latestQueuedTuneOn)) || TuneFlagIsOursLocked(radio); }
                finally { System.Threading.Monitor.Exit(_tuneWriteGate); }
            }
        }

        /// <summary>The connection is gone: nothing queued for it is ours to count.</summary>
        private void ForgetTuneWrites()
        {
            lock (_tuneWriteGate)
            {
                _tuneWriteGen++;
                _tuneOnQueued = false;
            }
            // Nothing of a gone connection's transmitter is ours to show (#1452).
            EndStrandedTuneKey("StrandedKeyConnectionGone", "the connection went"); EndUnaskedTuneRise("the connection went");
            ForgetOurTuneOn("the connection went");
            // Nor is an early zero's ON still watched (#1452 repair round 4).
            if (System.Threading.Interlocked.Exchange(ref _lateOwnKeyWatch, null) != null)
                JJTrace.Tracing.TraceLine("StrandedTune: the early zero's tune ON is no longer watched - the connection went", System.Diagnostics.TraceLevel.Info);
            // Nothing is left to decide at an interlock line's end (#1452 repair round 6).
            StopWatchingInterlockLineEnds();
        }

        /// <summary>
        /// The radio or FlexLib has dropped the tune flag, however that came
        /// about (#860). For whoever has something to retire the moment tune
        /// ends. Raised on FlexLib's read loop, so a subscriber must not wait.
        /// The argument is the stranded key whose deferred fall this is, or 0
        /// for a fall that ends none (#1452 repair round 5, Codex's stranded
        /// recheck 4): a subscriber retires only what belongs to it, as the
        /// named end <see cref="TuneKeyStrandedEnded"/> does.
        /// </summary>
        public event Action<long> TuneCarrierFell;

        private void OnTuneFlagFell()
        {
            // Our tune has ended, by whatever road (#1452 repair round 2): its
            // ON no longer makes a tune flag ours. The release debt stays.
            ForgetOurTuneOn("the tune flag fell");
            NoteTuneRequest(false);
            ReleaseTunerLatchOnCarrierFall();
            RaiseTuneCarrierFell(0);
        }

        /// <param name="episode">The stranded key whose deferred fall this is; 0 for none.</param>
        private void RaiseTuneCarrierFell(long episode) => TuneCarrierFell?.Invoke(episode);

        /// <summary>
        /// The fall of our tune ON numbered <paramref name="onNumber"/> ends
        /// its request, and only its (#1452 repair round 4): a later request,
        /// for a newer ON, is that tune's. 0, a fall with no number, ends
        /// whatever request stands, as an ordinary fall does.
        /// </summary>
        private void EndTuneRequestOfFall(long onNumber)
        {
            if (onNumber == 0) { NoteTuneRequest(false); return; }
            lock (_tuneFactGate)
            {
                if (_tuneRequested && _tuneRequestedOn != onNumber) return;
                _tuneRequested = false;
                _tuneRequestedOn = 0;
            }
        }

        /// <summary>
        /// This client's tune carrier is on the air, by the radio's own report
        /// (#860): <see cref="TuneFact.CarrierUp"/>. Read-only, and safe with no
        /// radio.
        /// </summary>
        public bool TuneCarrierUp
        {
            get
            {
                Radio radio = theRadio;
                // A stranded key (#1452) is our tune's key still up without its
                // tone: the reminder keeps reminding while it lasts.
                return radio != null && (TuneFact.CarrierUp(radio.TXTune, ReadTuneStanding()) || TuneKeyStrandedOrUndecided);
            }
        }

        /// <summary>
        /// A tune of ours is up or on its way, or an ATU cycle of ours is
        /// running: the air carries a plain carrier, so nothing can modulate
        /// it (#860). A tune the radio denied stops counting once it has had
        /// time to answer.
        /// </summary>
        public bool TuningNow
        {
            get
            {
                Radio radio = theRadio;
                if (radio == null) return false;
                TuneReading now = ReadTuneStanding();
                if (now.AnotherClient) return false;
                if (radio.ATUTuneStatus == ATUTuneStatus.InProgress) return true;
                bool requested;
                long at;
                lock (_tuneFactGate)
                {
                    requested = _tuneRequested;
                    at = _tuneRequestedAtMs;
                }
                return TuneFact.CarrierUp(radio.TXTune, now)
                    || TuneFact.Pending(requested, TuneFactClock() - at, now);
            }
        }

        /// <summary>
        /// A tune carrier of ours is up, or an ON for it is still in the command
        /// queue (2026-11-02): FlexLib's tune flag, or a queued ON that has
        /// neither run nor been revoked by a later write. The getter of
        /// <see cref="TxTune"/> alone misses the second, because the queued write
        /// changes it only when the command worker runs; and no timeout stands in
        /// for that, because a queued ON can key the radio for as long as it sits
        /// there. FlexLib sets its flag as the ON is sent, so there is no gap
        /// between the two. A denied tune leaves the flag true, so it counts until
        /// an off is written: the safe direction. An ATU cycle IS counted on a
        /// radio that raises its tune flag during its own cycle: measured on the
        /// 8600, 2026-11-19 (the batch 14 benches), FlexLib's TXTune rose 49 ms
        /// after our ATUTuneStart. This said "An ATU cycle is not counted" until
        /// then. The queued-ON half still counts only our plain carrier.
        /// Read-only; safe with no radio.
        /// </summary>
        public bool TuneAskedOrUp
        {
            get
            {
                Radio radio = theRadio;
                if (radio == null) return false;
                lock (_tuneWriteGate)
                {
                    // A stranded key (#1452) counts: the next press is a Stop.
                    // So does a fall the interlock has not yet decided. Another
                    // station's tune does not (#1455 repair round 2).
                    return _tuneOnQueued || TuneFlagNotAnotherStations(radio) || TuneKeyStrandedOrUndecided;
                }
            }
        }

        /// <summary>
        /// The radio's own word on transmitting right now. Read-only: nothing
        /// here is a command and nothing here gates one.
        /// </summary>
        public TuneReading ReadTuneStanding()
        {
            Radio radio = theRadio;
            if (radio == null) return TuneReading.Unknown;
            InterlockState state = radio.InterlockState;
            uint txClient = radio.TXClientHandle;
            var reading = new TuneReading(
                Transmitting: state == InterlockState.Transmitting,
                Busy: RadioInterlockReportsTransmit,
                TxAllowed: _txAllowedReported ? radio.TXAllowed : (bool?)null,
                NotReady: state == InterlockState.NotReady,
                Reason: radio.InterlockReason,
                Source: radio.PTTSource,
                AnotherClient: txClient != 0 && txClient != clientHandle,
                RawSource: RawPttSource,
                TxClient: txClient,
                OwnClient: clientHandle);
            // #1418 F4: only a refusal needs the reason, so the judge runs only then.
            if (reading.RadioRefuses) return reading with { SixtyMeter = SixtyMeterReasonForRefusal() };
            // Not refused: the next refusal is a new episode, judged and traced afresh.
            lock (_sixtyJudgeGate) _sixtyJudgeLast = null;
            return reading;
        }

        /// <summary>
        /// Whose transmission is on the air, for what may only join our own: a
        /// recorded message (#1590). Unlike
        /// <see cref="TuneReading.AnotherStationTransmitting"/>, which push to
        /// talk and the lock ask and which never refuses on doubt (#911), a
        /// carrier with no name is its own answer here, and so is a radio that
        /// cannot be read. Read-only. Never throws.
        /// </summary>
        /// <remarks>
        /// The radio names the transmitting client a moment after its interlock
        /// moves. In that moment a key or tune of ours, asked for on this
        /// connection and not yet reported over, makes the carrier ours; once
        /// the radio names a client, its word decides. A connected radio reports
        /// its interlock before it is powered on here, unasked and on every
        /// connection, so a state not reported on this one could not be read.
        /// </remarks>
        public TransmissionOwner WhoseTransmission()
        {
            try
            {
                Radio radio = theRadio;
                // FlexLib's state is Ready before any report, and a new
                // connection keeps the last one's: neither is this radio's word.
                if (radio == null || radio.InterlockState == InterlockState.None
                    || InterlockReports.RecordOn(radio.CurrentCommandConnection) == null) return TransmissionOwner.Unreadable;
                TuneReading now = ReadTuneStanding();
                if (!now.Transmitting && !now.Busy) return TransmissionOwner.Nobody;
                if (now.TxClient != 0) return now.AnotherClient ? TransmissionOwner.AnotherStation : TransmissionOwner.Ours;
                return OurCarrierMayBeOnTheAir(radio.CurrentCommandConnection) ? TransmissionOwner.Ours : TransmissionOwner.Unnamed;
            }
            catch (Exception ex)
            {
                JJTrace.Tracing.TraceLine("WhoseTransmission: " + ex.Message, System.Diagnostics.TraceLevel.Warning);
                return TransmissionOwner.Unreadable;
            }
        }

        private readonly object _sixtyJudgeGate = new();
        private ((string Country, TransmitSliceReading Reading) Key, SixtyMeterReason Reason)? _sixtyJudgeLast;
        private int _sixtyJudgeRuns;

        /// <summary>How many times the 60 m judge has run for a refusal. For tests.</summary>
        internal int SixtyMeterJudgeRuns => System.Threading.Volatile.Read(ref _sixtyJudgeRuns);

        /// <summary>
        /// Our 60 m judge on the transmit slice, as the rules judge it
        /// (<see cref="SixtyMeterChannels.JudgeTransmission"/>, with the transmit
        /// filter and XIT), whatever the rules box says: this explains the radio's
        /// own refusal, which carries no reason, and refuses nothing. None with no
        /// licence or transmit slice to read, off 60 m, or when it cannot be read.
        /// </summary>
        private SixtyMeterReason SixtyMeterReasonForRefusal()
        {
            try
            {
                if (OperatorLicenseNow() is not LicenseConfig license) return SixtyMeterReason.None;
                if (TransmitSliceSignal() is not TransmitSliceReading t) return SixtyMeterReason.None;
                // Judged and traced once per change of what it reads (repair round 2,
                // item 10): this is read on every poll while the radio refuses (the
                // bench counted 63 lines in one 1.5 s press, then one a second).
                var key = (license.Country ?? "", t);
                lock (_sixtyJudgeGate)
                {
                    if (_sixtyJudgeLast is { } last && last.Key.Equals(key)) return last.Reason;
                }
                var reason = SixtyMeterChannels.JudgeTransmission(license.Country ?? "", t.Hz, t.Mode, t.TxFilterLow, t.TxFilterHigh, out _);
                lock (_sixtyJudgeGate) _sixtyJudgeLast = (key, reason);
                System.Threading.Interlocked.Increment(ref _sixtyJudgeRuns);
                if (reason != SixtyMeterReason.None)
                    JJTrace.Tracing.TraceLine("TuneAnswer: the radio refused; our 60 m judge says " + reason + " at " + t.Hz + " Hz " + t.Mode
                        + ", transmit filter " + t.TxFilterLow + " to " + t.TxFilterHigh, System.Diagnostics.TraceLevel.Info);
                return reason;
            }
            catch (Exception ex)
            {
                JJTrace.Tracing.TraceLine("TuneAnswer: 60 m judge unreadable: " + ex.Message, System.Diagnostics.TraceLevel.Warning);
                return SixtyMeterReason.None;
            }
        }
    }
}
