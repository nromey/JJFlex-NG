#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios
{
    public partial class FlexBase
    {
        // ---- The 60 m filter hold (#1418 F1 to F3) ----
        //
        // The judge is SixtyMeterChannels.TransmitFilterWindowFor (pure); the state
        // machine is FilterHold (pure). This is the radio's wiring. It runs under the
        // 60 m box ("Enforce 60 meter transmit rules"), and when the box is turned off
        // the window disappears and the hold puts back what it narrowed.

        private readonly FilterHold _filterHold = new();

        /// <summary>The radio reported <c>tx_filter_changes_allowed</c> on this connection.</summary>
        private volatile bool _txFilterChangesAllowedReported;

        /// <summary>The value of that last report: a refused filter write is asked
        /// again only when permission CHANGES to allowed, as power's is (repair
        /// round 3, item 4).</summary>
        private volatile bool _txFilterChangesAllowedLastWord;

        /// <summary>The radio reported its transmit filter on this connection (an unmarked change).</summary>
        private volatile bool _txFilterHeard;

        [ThreadStatic] private static int _ourFilterWrites;

        private sealed class FilterWriteMark : IDisposable
        {
            public FilterWriteMark() => _ourFilterWrites++;
            public void Dispose() => _ourFilterWrites--;
        }

        /// <summary>Around the filter hold's own writes, whose change events are ours, not the radio's.</summary>
        private static IDisposable OurFilterWrite() => new FilterWriteMark();

        [ThreadStatic] private static int _localFilterSets;

        private sealed class LocalFilterSetMark : IDisposable
        {
            public LocalFilterSetMark() => _localFilterSets++;
            public void Dispose() => _localFilterSets--;
        }

        /// <summary>
        /// Around the app's own calls of FlexLib's filter setters (the transmit filter's
        /// edges, a slice's edges and <c>Slice.UpdateFilter</c>), repair round 5, item 8.
        /// FlexLib caches the value and raises the same change as for the radio's status
        /// before the radio has said anything, so such a change is never the radio's
        /// confirmation of a write, nor its report of a pair. Codex's re-check of round
        /// 4: the operator choosing the target pair while the hold's receive filter write
        /// was unanswered was said as "Receive filter narrowed" with nothing from the
        /// radio. The hold still looks at the change, as before.
        /// </summary>
        internal static IDisposable OurLocalFilterSet() => new LocalFilterSetMark();

        /// <summary>The trace's words when a filter write is withheld because the radio
        /// does not allow transmit filter changes; one home for the hold and the put-back.</summary>
        private const string TxFilterChangesNotAllowedTrace = "the radio does not allow transmit filter changes now";

        private bool TxFilterChangesAllowedNow()
        {
            if (!_txFilterChangesAllowedReported) return true;
            try { return theRadio?.TXFilterChangesAllowed ?? true; }
            catch { return true; }
        }

        private static bool IsLowerSideband(string? mode) =>
            string.Equals(mode, "LSB", StringComparison.OrdinalIgnoreCase) || string.Equals(mode, "DIGL", StringComparison.OrdinalIgnoreCase);

        /// <summary>Whose receive filter the hold's receive record is: one slice on one
        /// connection (repair round 1, item 9). Compared by value, the slice and the
        /// connection each by reference.</summary>
        private sealed record ReceiveFilterOwner(Slice Slice, object? Connection);

        /// <summary>A slice's receive filter on the transmit filter's footing: unsigned
        /// distances on the mode's side.</summary>
        private static (int Low, int High) ReceiveFooting(string? mode, int low, int high) =>
            IsLowerSideband(mode) ? (-high, -low) : (low, high);

        private bool IsOurSlice(Slice s)
        {
            lock (mySlices) return mySlices.Contains(s);
        }

        /// <summary>The reading for the filter hold, with the receive filter turned to the
        /// transmit filter's footing (unsigned distances on the mode's side).</summary>
        private FilterHoldReading FilterHoldReadingNow(LicenseConfig? license, TransmitSliceReading? transmit, Slice? s, HeldFilter? raised)
        {
            var (window, noRoom) = FilterWindowAt(license, transmit);
            (int, int)? tx = null, rx = null;
            ReceiveFilterOwner? owner = null;
            if (transmit is TransmitSliceReading r)
            {
                if (_txFilterHeard && r.TxFilterHigh - r.TxFilterLow >= SixtyMeterChannels.MinimumFilterGapHz)
                    tx = (r.TxFilterLow, r.TxFilterHigh);
                // Whose receive filter this is (repair round 1, item 9): the slice the
                // reading itself is of (one lookup, repair round 2, item 9), and only
                // when it still carries the reading's own edges.
                // A filter narrower than the radio's 50 Hz minimum is not a report (a
                // slice not yet filled in reads 0 to 0), and narrowing it would widen it.
                if (s != null && s.FilterLow == r.FilterLow && s.FilterHigh == r.FilterHigh
                    && r.FilterHigh - r.FilterLow >= SixtyMeterChannels.MinimumFilterGapHz)
                {
                    rx = ReceiveFooting(r.Mode, r.FilterLow, r.FilterHigh);
                    owner = new ReceiveFilterOwner(s, theRadio?.CurrentCommandConnection);
                }
            }
            return new FilterHoldReading
            {
                Window = window,
                NoRoom = noRoom,
                PlaceKnown = license != null && transmit is TransmitSliceReading k && k.Hz > 0UL,
                Tx = tx,
                Rx = rx,
                RxOwner = owner,
                TxChangesAllowed = TxFilterChangesAllowedNow(),
                NowMs = TransmitHoldClock(),
                Raised = raised,
                TxWholeReport = raised == HeldFilter.Transmit && t_txWholeFilterReport,
            };
        }

        /// <summary>The filter window where <paramref name="transmit"/> is, and whether it is on
        /// 60 m with no window the filter can fit: the one place both the evaluation and a
        /// queued write's run read it.</summary>
        private static (TransmitFilterWindow? Window, bool NoRoom) FilterWindowAt(LicenseConfig? license, TransmitSliceReading? transmit)
        {
            if (license is not { EnforceTxRules: true } || transmit is not TransmitSliceReading t || t.Hz == 0UL) return (null, false);
            var window = SixtyMeterChannels.TransmitFilterWindowFor(license.Country ?? "", t.Hz, t.Mode);
            bool noRoom = window == null && SixtyMeterChannels.TransmitFilterHasNoRoom(license.Country ?? "", t.Hz, t.Mode,
                t.TxFilterLow, t.TxFilterHigh);
            return (window, noRoom);
        }

        /// <summary>
        /// Why a queued filter write no longer fits where the transmit slice is when the
        /// queue reaches it (repair round 2, item 9): the window there is not the one it
        /// was decided for (a put-back queued off 60 m that would run after a return to
        /// a channel, or a narrowing queued for a place since left), or the place is not
        /// known now. Null when it still fits.
        /// </summary>
        private string? FilterPlaceMovedSince(FilterHoldDecision d)
        {
            TransmitSliceReading? now = null;
            try { now = TransmitSliceSignal(); }
            catch (Exception ex) { return "the transmit slice could not be read: " + ex.Message; }
            var license = OperatorLicenseNow();
            if (license == null || now is not TransmitSliceReading t || t.Hz == 0UL) return "the transmit slice's place is not known now";
            var (window, noRoom) = FilterWindowAt(license, now);
            if (noRoom) return "the transmit slice is now where no filter fits";
            return Equals(window, d.Window) ? null : "the transmit slice's place changed since the decision";
        }

        /// <summary>What became of one pass's queued filter writes, set as each settles:
        /// a write that did not land is not said as done (repair round 1, item 10;
        /// repair round 2, item 8).</summary>
        private sealed class FilterWriteOutcome
        {
            private readonly object _gate = new();
            private int _pending;
            private Action? _settled;
            /// <summary>The write did not land: withheld at its run, refused, or not answered.</summary>
            public volatile bool TxWithheld, RxWithheld;
            /// <summary>The radio refused it or never answered (as against withheld before it was sent).</summary>
            public volatile bool TxRefused, RxRefused;
            /// <summary>Of those, the radio never answered: not said as refused (repair round 3, item 7).</summary>
            public volatile bool TxUnanswered, RxUnanswered;
            public bool Queued;

            public void Expect() { lock (_gate) _pending++; }

            /// <summary><paramref name="then"/> once every write has settled (at once if none is out).</summary>
            public void WhenSettled(Action then)
            {
                bool now;
                lock (_gate)
                {
                    now = _pending == 0;
                    if (!now) _settled = then;
                }
                if (now) then();
            }

            public void Settle()
            {
                Action? then = null;
                lock (_gate)
                {
                    if (_pending == 0) return;
                    if (--_pending == 0) { then = _settled; _settled = null; }
                }
                then?.Invoke();
            }
        }

        /// <summary>
        /// A filter write the radio did not take as decided: the hold gets its record
        /// back (repair round 2, item 8). A write withheld at its run is decided again
        /// at once; one the radio refused or never answered is not asked again from the
        /// same reading, and is said (<see cref="FilterWriteOutcome"/>).
        /// </summary>
        private void FilterWriteNotLanded(HeldFilter which, long ticket, string why, bool refused, bool decideAgain)
        {
            string t;
            lock (_transmitHoldLock) t = _filterHold.WriteNotLanded(which, ticket, refused);
            Tracing.TraceLine("FilterHold: " + t + " (" + why + ")", TraceLevel.Info);
            if (which == HeldFilter.Transmit) SyncFilterPutBackRecord();
            if (decideAgain && !refused)
                q.Enqueue((FunctionDel)(() => EvaluateTransmitHolds("a filter write withheld at its run", null)), "TransmitHold again");
        }

        /// <summary>
        /// Send one filter write through the reply-bearing path and wait for the radio's
        /// answer (repair round 2, item 8): FlexLib's setters cache the value and raise
        /// the change before the command goes out and discard the reply, so a write the
        /// radio refuses still read as made. Exactly one of <paramref name="accepted"/>
        /// and <paramref name="failed"/> is called, then <paramref name="done"/>; no
        /// answer within <see cref="RestoreWriteWait"/> is a failure, told with
        /// <c>unanswered</c> true so a caller does not say the radio refused it
        /// (repair round 3, item 7).
        /// </summary>
        /// <remarks><paramref name="confirmedBy"/>, when given, is the radio's own whole
        /// report of the written pair, which answers the write as surely as its reply
        /// (repair round 4, item 7): a write whose pair the radio reports, edge by edge,
        /// before any reply is accepted, and never said as unanswered.</remarks>
        private void SendFilterWrite(Radio radio, string command, Action accepted, Action<string, bool> failed, Action done,
            FilterWriteConfirmation? confirmedBy = null)
        {
            // The connection the write goes out on: only a report on it confirms it
            // (repair round 5, item 8).
            if (confirmedBy != null) confirmedBy.Connection = radio.CurrentCommandConnection;
            int once = 0;
            System.Threading.Timer? timer = null;
            void Finish(Action outcome)
            {
                if (System.Threading.Interlocked.Exchange(ref once, 1) != 0) return;
                if (confirmedBy != null) lock (_filterConfirmGate) _filterConfirmations.Remove(confirmedBy);
                timer?.Dispose();
                try { outcome(); }
                catch (Exception ex) { Tracing.TraceLine("FilterHold: write outcome failed: " + ex.Message, TraceLevel.Error); }
                done();
            }
            if (confirmedBy != null)
            {
                confirmedBy.Confirmed = () => Finish(() =>
                {
                    Tracing.TraceLine("FilterHold: the radio reported " + confirmedBy.Pair.Low + " to " + confirmedBy.Pair.High
                        + " itself, its answer to '" + command + "' before any reply", TraceLevel.Info);
                    accepted();
                });
                lock (_filterConfirmGate) _filterConfirmations.Add(confirmedBy);
            }
            Tracing.TraceLine("FilterHold: sent '" + command + "'", TraceLevel.Info);
            string? notSent = SendRadioCommandWithReply(radio, command, r =>
                Finish(r.Acknowledged ? accepted : () => failed(WriteRejected(command, r), false)));
            if (notSent != null) { Finish(() => failed("not sent: " + notSent, false)); return; }
            if (System.Threading.Volatile.Read(ref once) != 0) return;
            timer = new System.Threading.Timer(_ => Finish(() => failed("no answer from the radio within "
                + (int)RestoreWriteWait.TotalMilliseconds + " ms", true)), null, RestoreWriteWait, System.Threading.Timeout.InfiniteTimeSpan);
            if (System.Threading.Volatile.Read(ref once) != 0) timer.Dispose();
        }

        /// <summary>A filter write waiting for the radio's own report of its pair
        /// (repair round 4, item 7). <see cref="Slice"/> null is the transmit filter,
        /// whose two edges FlexLib reports on every status line; a slice reports only
        /// an edge that moved, so an edge the write did not move is not waited for.</summary>
        private sealed class FilterWriteConfirmation
        {
            public Slice? Slice;
            public (int Low, int High) Pair;
            public bool NeedLow = true, NeedHigh = true;
            public bool LowSeen, HighSeen;
            /// <summary>The command connection the write went out on (repair round 5, item 8).</summary>
            public object? Connection;
            public Action Confirmed = () => { };
        }

        private readonly object _filterConfirmGate = new();
        private readonly List<FilterWriteConfirmation> _filterConfirmations = new();

        /// <summary>An unmarked filter edge reported by the radio (<paramref name="slice"/>
        /// null for the transmit filter) on <paramref name="connection"/>: a write whose
        /// pair is now reported, each edge it waits for by the radio itself, on the
        /// connection it went out on, is confirmed.</summary>
        private void NoteFilterWriteConfirmations(Slice? slice, string name, int low, int high, object? connection)
        {
            List<FilterWriteConfirmation>? confirmed = null;
            lock (_filterConfirmGate)
                foreach (var w in _filterConfirmations)
                {
                    if (!ReferenceEquals(w.Slice, slice) || !ReferenceEquals(w.Connection, connection)) continue;
                    if (name is "TXFilterLow" or "FilterLow") w.LowSeen = low == w.Pair.Low;
                    else w.HighSeen = high == w.Pair.High;
                    if ((w.LowSeen || !w.NeedLow) && (w.HighSeen || !w.NeedHigh) && (low, high) == w.Pair)
                        (confirmed ??= new()).Add(w);
                }
            if (confirmed != null) foreach (var w in confirmed) w.Confirmed();
        }

        /// <summary>The radio accepted our transmit filter: into FlexLib's cache through its own
        /// status parser, marked as ours, unless the radio's own report got there first.</summary>
        private static string AcceptTransmitFilter(Radio radio, (int Low, int High) cachedBefore, int low, int high)
        {
            var now = (radio.TXFilterLow, radio.TXFilterHigh);
            if (now == (low, high)) return "the radio's report is already in";
            if (now != cachedBefore) return "the filter moved meanwhile; left alone";
            using (OurFilterWrite()) return Listenback.FlexLibRestoreCache.AcceptTransmitStatus(radio, "lo=" + low + " hi=" + high);
        }

        /// <summary>The radio accepted our receive filter for <paramref name="s"/>: into FlexLib's
        /// cache through the slice's own status parser, marked as ours.</summary>
        private static string AcceptReceiveFilter(Slice s, (int Low, int High) cachedBefore, int low, int high)
        {
            var now = (s.FilterLow, s.FilterHigh);
            if (now == (low, high)) return "the radio's report is already in";
            if (now != cachedBefore) return "the filter moved meanwhile; left alone";
            try
            {
                using (OurFilterWrite()) s.StatusUpdate("filter_lo=" + low + " filter_hi=" + high);
                return "cache-updated";
            }
            catch (Exception ex) { return "cache-update-failed: " + ex.Message; }
        }

        /// <summary>Write what the filter hold decided, on the command queue as every filter
        /// write is; the receive filter to the slice the decision read, and only while it
        /// is still our transmit slice.</summary>
        /// <remarks>
        /// <para>Each write asks again when the queue reaches it (repair round 1, item 10):
        /// the same connection, transmit filter changes still allowed, and the pair
        /// still the one the decision read. FlexLib applies a status line's two edges
        /// one at a time, so an evaluation can see half a report (the new low with the
        /// old high) and decide on it; by the write's run the other half has arrived,
        /// and writing then could widen a lawful filter. A stale write does nothing.</para>
        /// <para>A write is claimed only once the radio accepts it (repair round 2,
        /// item 8): the trace says "sent" when the command goes and "the radio
        /// accepted" on its reply, and the value goes into FlexLib's cache only then.
        /// The radio's own <c>lo</c>/<c>hi</c> report follows on the real radio and is
        /// traced unmarked. A write that does not land gives the hold its record back.</para>
        /// </remarks>
        private FilterWriteOutcome PerformFilterWrites(FilterHoldDecision d, string? mode)
        {
            var outcome = new FilterWriteOutcome();
            var requestRadio = theRadio;
            if (d.WriteTx is (int low, int high) && requestRadio != null)
            {
                object requestConnection = requestRadio.CurrentCommandConnection;
                var from = d.FromTx;
                outcome.Queued = true;
                outcome.Expect();
                q.Enqueue((FunctionDel)(() =>
                {
                    var r = theRadio;
                    bool gone = r == null || !ReferenceEquals(r, requestRadio) || !ReferenceEquals(r.CurrentCommandConnection, requestConnection);
                    string? why = gone ? "the connection changed"
                        : _filterHoldStoodDown ? "the disconnect has put the operator's filter back"
                        : !TxFilterChangesAllowedNow() ? TxFilterChangesNotAllowedTrace
                        : !Equals((r!.TXFilterLow, r.TXFilterHigh), from) ? "the transmit filter moved since the decision"
                        : FilterPlaceMovedSince(d);
                    if (why != null)
                    {
                        outcome.TxWithheld = true;
                        Tracing.TraceLine("FilterHold: transmit filter write dropped, " + why, TraceLevel.Info);
                        if (!gone) FilterWriteNotLanded(HeldFilter.Transmit, d.TxTicket, why, refused: false, decideAgain: true);
                        outcome.Settle();
                        return;
                    }
                    var before = (r!.TXFilterLow, r.TXFilterHigh);
                    lock (_transmitHoldLock) _filterHold.WriteSent(HeldFilter.Transmit, (low, high));
                    SendFilterWrite(r, "transmit set filter_low=" + low + " filter_high=" + high,
                        accepted: () =>
                        {
                            NoteTxFilterAccepted((low, high));
                            Tracing.TraceLine("FilterHold: the radio accepted transmit filter " + low + " to " + high
                                + "; FlexLib cache " + AcceptTransmitFilter(r, before, low, high), TraceLevel.Info);
                            // The operator's own filter, kept on disk while narrowed (ruled 2026-12-16).
                            SyncFilterPutBackRecord();
                        },
                        failed: (f, unanswered) =>
                        {
                            outcome.TxWithheld = true; outcome.TxRefused = true; outcome.TxUnanswered = unanswered;
                            Tracing.TraceLine("FilterHold: transmit filter " + low + " to " + high + " NOT taken: " + f, TraceLevel.Info);
                            if (ReferenceEquals(theRadio, r)) FilterWriteNotLanded(HeldFilter.Transmit, d.TxTicket, f, refused: true, decideAgain: false);
                        },
                        done: outcome.Settle,
                        confirmedBy: new FilterWriteConfirmation { Pair = (low, high) });
                }), "TXFilter");
            }
            if (d.WriteRx is (int rl, int rh) && d.RxOwner is ReceiveFilterOwner owner)
            {
                // The slice the decision read, never the one designated by the time
                // this runs (repair round 1, item 9).
                Slice s = owner.Slice;
                var from = d.FromRx;
                outcome.Queued = true;
                outcome.Expect();
                q.Enqueue((FunctionDel)(() =>
                {
                    bool gone = !ReferenceEquals(theRadio?.CurrentCommandConnection, owner.Connection);
                    string? why = !s.IsTransmitSlice || !myClient(s.ClientHandle) ? "the slice is no longer our transmit slice"
                        : gone ? "the connection changed"
                        : !IsOurSlice(s) ? "the slice is no longer ours"
                        : !Equals(ReceiveFooting(s.DemodMode, s.FilterLow, s.FilterHigh), from) ? "the receive filter moved since the decision"
                        : FilterPlaceMovedSince(d);
                    if (why != null)
                    {
                        outcome.RxWithheld = true;
                        Tracing.TraceLine("FilterHold: receive filter write dropped, " + why, TraceLevel.Info);
                        if (!gone) FilterWriteNotLanded(HeldFilter.Receive, d.RxTicket, why, refused: false, decideAgain: true);
                        outcome.Settle();
                        return;
                    }
                    bool lower = IsLowerSideband(s.DemodMode);
                    int low = lower ? -rh : rl, high = lower ? -rl : rh;
                    var before = (s.FilterLow, s.FilterHigh);
                    var r = theRadio!;
                    lock (_transmitHoldLock) _filterHold.WriteSent(HeldFilter.Receive, (rl, rh));
                    SendFilterWrite(r, "filt " + s.Index + " " + low + " " + high,
                        accepted: () => Tracing.TraceLine("FilterHold: the radio accepted receive filter " + low + " to " + high
                            + " on slice " + s.Index + "; FlexLib cache " + AcceptReceiveFilter(s, before, low, high), TraceLevel.Info),
                        failed: (f, unanswered) =>
                        {
                            outcome.RxWithheld = true; outcome.RxRefused = true; outcome.RxUnanswered = unanswered;
                            Tracing.TraceLine("FilterHold: receive filter " + low + " to " + high + " NOT taken: " + f, TraceLevel.Info);
                            if (ReferenceEquals(theRadio, r)) FilterWriteNotLanded(HeldFilter.Receive, d.RxTicket, f, refused: true, decideAgain: false);
                        },
                        done: outcome.Settle,
                        confirmedBy: new FilterWriteConfirmation
                        {
                            Slice = s, Pair = (low, high), NeedLow = before.Item1 != low, NeedHigh = before.Item2 != high,
                        });
                }), "FilterHold receive filter");
            }
            return outcome;
        }
        /// <summary>The filter hold's own radio property cases (traced values, #1418).</summary>
        private void NoteFilterHoldRadioProperty(Radio r, string name)
        {
            switch (name)
            {
                case "TXFilterLow":
                case "TXFilterHigh":
                    Tracing.TraceLine(name + ":" + (name == "TXFilterLow" ? r.TXFilterLow : r.TXFilterHigh)
                        + (_ourFilterWrites > 0 ? " (ours, after the radio accepted it)"
                            : _localFilterSets > 0 ? " (set here, not yet the radio's report)" : " (the radio reported)"), TraceLevel.Info);
                    if (_ourFilterWrites > 0) return;
                    if (_localFilterSets > 0)
                    {
                        // Our own set: the hold looks at it as before, but it confirms no
                        // write and is no report of the radio's (repair round 5, item 8).
                        EvaluateTransmitHolds("our own " + name + " set", null, HeldFilter.Transmit);
                        break;
                    }
                    _txFilterHeard = true;
                    // A whole report is the radio's word, and judges an earlier
                    // connection's debt at once (repair round 5, item 6).
                    bool whole = NoteTxFilterEdgeReported(r, name);
                    NoteFilterWriteConfirmations(null, name, r.TXFilterLow, r.TXFilterHigh, r.CurrentCommandConnection);
                    NoteFilterReportForDisconnect(r, name);
                    t_txWholeFilterReport = whole;
                    try { EvaluateTransmitHolds("unmarked " + name + " report" + (whole ? " (the whole pair)" : ""), null, HeldFilter.Transmit); }
                    finally { t_txWholeFilterReport = false; }
                    break;
                case "TXFilterChangesAllowed":
                {
                    bool allowed = r.TXFilterChangesAllowed;
                    bool becameAllowed = allowed && !(_txFilterChangesAllowedReported && _txFilterChangesAllowedLastWord);
                    _txFilterChangesAllowedReported = true;
                    _txFilterChangesAllowedLastWord = allowed;
                    // A write the radio refused may be asked again once permission
                    // changes to allowed (repair round 2, item 8; round 3, item 4).
                    if (becameAllowed) lock (_transmitHoldLock) { _filterHold.AskRefusedAgain(); _owedFilterRefused = false; OweOwnPutBackAgainLocked(); }
                    Tracing.TraceLine("TXFilterChangesAllowed:" + allowed + (becameAllowed ? " (changed)" : ""), TraceLevel.Info);
                    EvaluateTransmitHolds("transmit filter changes allowed " + allowed, null);
                    break;
                }
                case "InterlockReason":
                    // The radio sends an empty reason on the 8600 (the 2026-12-15 reading);
                    // traced so a refusal by the radio itself is visible beside ours.
                    Tracing.TraceLine("InterlockReason:" + r.InterlockReason, TraceLevel.Info);
                    break;
            }
        }
    }
}
