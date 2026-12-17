#nullable enable
using System;
using System.Diagnostics;
using System.Threading;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios
{
    public partial class FlexBase
    {
        // ---- The operator's transmit filter across a disconnect (ruled by Noel 2026-12-16) ----
        //
        // The radio keeps whatever transmit filter is current when a connection ends in
        // its global profile, and gives it back at the next connect (the bench of
        // 2026-12-16: exit while narrowed to 250 to 1,400 at 5.332, and the next connect
        // read 250 to 1,400 on 15 m; the hold, whose record is per connection, put
        // nothing back). So:
        //  (a) before a normal disconnect, the filter hold puts the operator's filter
        //      back and waits, bounded, for the radio's report of it; and
        //  (b) the operator's own filter is remembered per radio on disk while the
        //      hold has it narrowed, and at a later connect, once the transmit slice is
        //      off 60 m, it is put back, only while the radio still reports the pair
        //      the hold wrote; then the record goes. That covers a crash or a dropped
        //      link, which never reach (a).

        /// <summary>How long a disconnect waits for the radio's report of the put-back filter.</summary>
        internal const int FilterPutBackAtDisconnectWaitMs = 1500;

        /// <summary>Where the owed filter is kept. Tests point it at a folder of their own.</summary>
        internal TransmitFilterPutBackStore FilterPutBackStore =>
            FilterPutBackStoreOverride ?? new TransmitFilterPutBackStore(RadioConfig.RadioDirectory);

        /// <summary>For tests: a store in a folder of their own.</summary>
        internal TransmitFilterPutBackStore? FilterPutBackStoreOverride { get; set; }

        // Under _transmitHoldLock. Reset at each connection by ForgetFilterPutBack.
        private bool _owedFilterLoaded;
        private OwedTransmitFilter? _owedFilter;          // from an earlier connection, not yet resolved
        private OwedTransmitFilter? _filterRecordOnDisk;  // what this connection last saw or left on disk
        private OwedTransmitFilter? _ownNarrowingRecord;  // this connection's own narrowing, until the radio has the operator's pair
        private bool _owedFilterSending;
        /// <summary>The radio refused or never answered the owed put-back on this
        /// connection: asked again when filter changes become allowed (repair round 3,
        /// item 7), not on every evaluation.</summary>
        private bool _owedFilterRefused;
        private string? _owedFilterSerial;

        // The radio's own word on the transmit filter (repair round 5, item 6): the
        // pair of its last WHOLE report, both edges reported since the one before, or
        // the pair it last accepted from us. FlexLib applies a status line's two edges
        // one at a time, so between them the cache reads a pair nobody chose; a whole
        // report is a choice even when its value happens to be halfway between the
        // narrowed pair and the operator's own. Under _transmitHoldLock.
        private (int Low, int High)? _txFilterWord;
        private bool _txLowReported, _txHighReported;

        /// <summary>The evaluation running on this thread was caused by the edge that
        /// completed a whole report of the transmit filter (repair round 5, item 6).</summary>
        [ThreadStatic] private static bool t_txWholeFilterReport;

        /// <summary>One edge of a transmit filter report is in, the other not yet.</summary>
        private bool TxFilterEdgeInFlightLocked => _txLowReported != _txHighReported;

        /// <summary>The disconnect has put the filter back (or found nothing to put back):
        /// the filter hold writes nothing more on this connection.</summary>
        private volatile bool _filterHoldStoodDown;

        // The disconnect's wait for the radio's own report of the put-back pair.
        private sealed class FilterReportWait
        {
            public (int Low, int High) Pair;
            public readonly ManualResetEventSlim Seen = new();
            public volatile bool Reported;
            /// <summary>Each edge reported by the radio itself at the put-back value
            /// (repair round 3, item 7): one genuine edge beside a cached one is not
            /// the radio's report of the pair.</summary>
            public volatile bool LowSeen, HighSeen;
        }
        private FilterReportWait? _filterReportWait;

        /// <summary>A new connection, or the end of one: what is owed is read again from disk.</summary>
        private void ForgetFilterPutBack()
        {
            _owedFilterLoaded = false;
            _owedFilter = null;
            _filterRecordOnDisk = null;
            _ownNarrowingRecord = null;
            _owedFilterSending = false;
            _owedFilterRefused = false;
            _owedFilterSerial = null;
            _filterHoldStoodDown = false;
            _filterReportWait = null;
            _txFilterWord = null;
            _txLowReported = false;
            _txHighReported = false;
        }

        /// <summary>
        /// One edge of the radio's own transmit filter report (repair round 5, item 6).
        /// True when it completes a whole report: both edges reported since the last
        /// whole one. The pair is then the radio's word, and an earlier connection's
        /// debt is judged against it at once. Codex's re-check of round 4: owed 50 to
        /// 3,300 from 100 to 2,900, the operator set 50 and the radio reported 50 to
        /// 2,900 whole; that was read as halfway and kept, and a later return to 100
        /// brought an unasked 50 to 3,300 back off 60 m.
        /// </summary>
        private bool NoteTxFilterEdgeReported(Radio r, string name)
        {
            lock (_transmitHoldLock)
            {
                if (name == "TXFilterLow") _txLowReported = true; else _txHighReported = true;
                if (!_txLowReported || !_txHighReported) return false;
                _txLowReported = _txHighReported = false;
                var pair = (r.TXFilterLow, r.TXFilterHigh);
                _txFilterWord = pair;
                JudgeOwedFilterOnWholeReportLocked(r, pair);
                return true;
            }
        }

        /// <summary>The radio accepted a transmit filter of ours: that pair is its word.</summary>
        private void NoteTxFilterAccepted((int Low, int High) pair)
        {
            lock (_transmitHoldLock) _txFilterWord = pair;
        }

        /// <summary>
        /// A choice since the narrowing (repair round 5, item 6): the radio's word is a
        /// whole report, or an acceptance, of a pair that is neither the narrowed one
        /// nor the operator's own. Never on one edge in flight, and never on FlexLib's
        /// cache alone. Under the lock.
        /// </summary>
        private bool ChoiceSinceNarrowingLocked(OwedTransmitFilter d, out (int Low, int High) chosen)
        {
            chosen = default;
            if (TxFilterEdgeInFlightLocked || _txFilterWord is not (int, int) word) return false;
            chosen = word;
            return word != d.Narrowed && word != d.Own;
        }

        /// <summary>
        /// The record this connection wants on disk (under the lock): the hold's own
        /// narrowing once the radio has it, carrying an older debt's own filter when the
        /// hold narrowed the pair that debt left; otherwise the older debt; otherwise none.
        /// While a hold write is between decided and landed, what is there stays.
        /// </summary>
        /// <remarks>And once the hold's stay is over (its put-back decided, or not
        /// written because the radio allowed no filter changes), this connection's
        /// record stays until the radio has the operator's own pair, by its acceptance
        /// of the put-back or its own report (repair round 3, item 6): a drop, or a
        /// clean disconnect, in that window still finds it owed.</remarks>
        private OwedTransmitFilter? FilterRecordWantedLocked(Radio r)
        {
            var slot = _filterHold.Slot(HeldFilter.Transmit);
            var now = (r.TXFilterLow, r.TXFilterHigh);
            if (slot.Displaced is (int, int) own && slot.LastWritten is (int, int) narrowed)
            {
                if (now != narrowed) return _filterRecordOnDisk ?? _owedFilter;
                // The stay carries an older debt's own filter (CarryOwedOriginalLocked),
                // so the debt is this record now: one obligation, not two copies, and no
                // second put-back judges it against a pair the radio has left (repair
                // round 4, item 4).
                if (_owedFilter is OwedTransmitFilter older && older.Own == own) _owedFilter = null;
                return _ownNarrowingRecord = new OwedTransmitFilter(own, narrowed);
            }
            if (_ownNarrowingRecord is OwedTransmitFilter ours)
            {
                if (now == ours.Own) _ownNarrowingRecord = null;   // the radio has the operator's pair
                else if (ChoiceSinceNarrowingLocked(ours, out var chosen))
                {
                    // A later genuine choice (repair round 4, item 5): the stay is over
                    // and the radio's whole report is a pair that is neither the one the
                    // hold left nor the operator's own, so someone chose it, and the
                    // put-back is retired rather than sent over a later return to the
                    // narrowed pair. A whole report, never one edge in flight (repair
                    // round 5, item 6), so a halfway value counts when it is complete.
                    _ownNarrowingRecord = null;
                    Tracing.TraceLine("FilterPutBack: the radio reports " + chosen.Low + " to " + chosen.High
                        + ", a choice made since the narrowing; the put-back of " + ours.Own.Low + " to " + ours.Own.High
                        + " is retired", TraceLevel.Info);
                }
                else return ours;
            }
            return _owedFilter;
        }

        /// <summary>
        /// Filter changes became allowed again (repair round 4, item 6): a put-back
        /// this connection's stay could not write (the radio allowed no filter changes
        /// through the whole settle after leaving) is owed again now, in this session,
        /// rather than left for the next connect. It becomes the debt the owed put-back
        /// sends once off 60 m, with the same checks (the radio still at the narrowed
        /// pair, the place read again at the run), and stays one record. Under the lock.
        /// </summary>
        private void OweOwnPutBackAgainLocked()
        {
            if (_owedFilter != null || _filterHold.Slot(HeldFilter.Transmit).Holding) return;
            if (_ownNarrowingRecord is not OwedTransmitFilter ours) return;
            _owedFilter = ours;
            _ownNarrowingRecord = null;
            Tracing.TraceLine("FilterPutBack: filter changes allowed again; the put-back of " + ours.Own.Low + " to " + ours.Own.High
                + " that could not be written is owed again on this connection", TraceLevel.Info);
        }

        /// <summary>
        /// A debt an earlier connection left, judged against the radio's whole report
        /// (repair round 4, item 5; round 5, item 6): a pair that is not the narrowed
        /// one is a choice made since (or the operator's own, which settles it), and
        /// the put-back is retired, so a later return to the narrowed pair is not
        /// overwritten. A whole report counts even at a value halfway between the two
        /// pairs; one edge in flight never reaches here. Not while the hold holds (its
        /// stay carries the debt) or the put-back is on its way. Under the lock; the
        /// evaluation that follows the report brings the record on disk in line.
        /// </summary>
        private void JudgeOwedFilterOnWholeReportLocked(Radio r, (int Low, int High) whole)
        {
            if (!ReferenceEquals(theRadio, r) || _owedFilter is not OwedTransmitFilter owed || _owedFilterSending
                || _filterHoldStoodDown || _filterHold.Slot(HeldFilter.Transmit).Holding) return;
            if (whole == owed.Narrowed) return;
            _owedFilter = null;
            Tracing.TraceLine("FilterPutBack: the radio reports " + whole.Low + " to " + whole.High + " whole, not the narrowed "
                + owed.Narrowed.Low + " to " + owed.Narrowed.High + "; a choice made since, so the earlier connection's put-back of "
                + owed.Own.Low + " to " + owed.Own.High + " is retired", TraceLevel.Info);
        }

        /// <summary>
        /// One continuous original across consecutive stays (repair round 4, item 4):
        /// when the hold's stay began on the pair a debt left narrowed (an earlier
        /// connection's, or this one's own after a leave whose put-back did not go),
        /// what it displaced is that debt's own filter, so leaving gives that back.
        /// Codex's sequence: owed 100 to 3,300 from 100 to 2,900; reconnect on channel 1
        /// at 2,900; 5.365 narrows to 1,500; on 20 m the stay gave back 2,900 and the
        /// queued debt, finding 1,500, was dropped, so 3,300 was lost. Under the lock.
        /// </summary>
        private void CarryOwedOriginalLocked()
        {
            var slot = _filterHold.Slot(HeldFilter.Transmit);
            if (slot.Displaced is not (int, int) displaced) return;
            OwedTransmitFilter? debt = _owedFilter is OwedTransmitFilter o && o.Narrowed == displaced ? o
                : _ownNarrowingRecord is OwedTransmitFilter k && k.Narrowed == displaced ? k
                : null;
            if (debt is OwedTransmitFilter d && slot.CarryOriginal(displaced, d.Own))
                Tracing.TraceLine("FilterPutBack: the stay narrowed " + displaced.Low + " to " + displaced.High
                    + ", itself owed back to the operator's " + d.Own.Low + " to " + d.Own.High
                    + "; the stay gives back " + d.Own.Low + " to " + d.Own.High, TraceLevel.Info);
        }

        /// <summary>Bring the record on disk in line with <see cref="FilterRecordWantedLocked"/>;
        /// written only when it changes.</summary>
        private void SyncFilterPutBackRecord()
        {
            Radio? r = theRadio;
            if (r == null || _filterHoldStoodDown) return;
            OwedTransmitFilter? want;
            string? serial;
            lock (_transmitHoldLock)
            {
                if (!_owedFilterLoaded || _owedFilterSerial == null) return;
                want = FilterRecordWantedLocked(r);
                if (Equals(want, _filterRecordOnDisk)) return;
                _filterRecordOnDisk = want;
                serial = _owedFilterSerial;
            }
            FilterPutBackStore.Write(serial, want);
            Tracing.TraceLine("FilterPutBack: record " + (want is OwedTransmitFilter w
                ? "kept: own " + w.Own.Low + " to " + w.Own.High + ", narrowed " + w.Narrowed.Low + " to " + w.Narrowed.High
                : "cleared"), TraceLevel.Info);
        }

        /// <summary>
        /// Half (b), on every evaluation: read what an earlier connection left owed (once
        /// per connection), and when the transmit slice is off 60 m, the command loop is
        /// running and this connection's hold holds nothing, put the operator's filter
        /// back if the radio still reports the narrowed pair, or drop the record if it
        /// reports something else. Under the lock; any write goes on the command queue.
        /// </summary>
        private void ConsiderOwedFilterPutBackLocked(Radio r, LicenseConfig? license, TransmitSliceReading? transmit)
        {
            if (!_owedFilterLoaded)
            {
                string? serial = r.Serial;
                if (string.IsNullOrWhiteSpace(serial)) return;
                _owedFilterSerial = serial;
                _owedFilter = FilterPutBackStore.Read(serial);
                _filterRecordOnDisk = _owedFilter;
                _owedFilterLoaded = true;
                if (_owedFilter is OwedTransmitFilter found)
                    Tracing.TraceLine("FilterPutBack: an earlier connection left the transmit filter narrowed to "
                        + found.Narrowed.Low + " to " + found.Narrowed.High + "; the operator's own is "
                        + found.Own.Low + " to " + found.Own.High + ", put back once off 60 m", TraceLevel.Info);
            }
            if (_owedFilter is not OwedTransmitFilter owed || _owedFilterSending || _owedFilterRefused || _filterHoldStoodDown) return;
            if (!_txFilterHeard || q == null || !q.MainLoop) return;
            if (_filterHold.Slot(HeldFilter.Transmit).Holding) return;
            if (license == null || transmit is not TransmitSliceReading t || t.Hz == 0UL) return;
            if (SixtyMeterChannels.PlaceOf(license.Country ?? "", t.Hz, t.Mode, t.TxFilterLow, t.TxFilterHigh) != SixtyMeterPlace.OffBand)
                return;
            // The pair is judged when the queue runs it: FlexLib applies a status line's
            // two edges one at a time, so here it may be half a report.
            if (!TxFilterChangesAllowedNow()) return;
            _owedFilterSending = true;
            object connection = r.CurrentCommandConnection;
            bool queued = q.Enqueue((FunctionDel)(() => PutOwedFilterBack(r, connection, owed)), "FilterPutBack");
            if (!queued) _owedFilterSending = false;
        }

        /// <summary>The owed put-back, when the queue reaches it: asked again, sent, and the
        /// record cleared only when the radio accepts it.</summary>
        private void PutOwedFilterBack(Radio r, object connection, OwedTransmitFilter owed)
        {
            // The connection and the place first (repair round 5, item 6): a read on
            // another connection, or off the place the put-back was decided for, judges
            // nothing about this debt.
            string? why = !ReferenceEquals(theRadio, r) || !ReferenceEquals(r.CurrentCommandConnection, connection) ? "the connection changed"
                : _filterHoldStoodDown ? "the disconnect has begun"
                : !TxFilterChangesAllowedNow() ? TxFilterChangesNotAllowedTrace
                : OwedPutBackPlaceNow();
            // Not sent, or the place moved: the next evaluation decides again (the
            // record stays on disk until the radio takes the put-back).
            if (why != null)
            {
                lock (_transmitHoldLock) _owedFilterSending = false;
                Tracing.TraceLine("FilterPutBack: the owed put-back was not sent, " + why, TraceLevel.Info);
                return;
            }
            // Then the pair: retired only on the radio's whole word of another pair; one
            // edge in flight, or a cache the radio has not reported, waits for the next
            // evaluation.
            var now = (r.TXFilterLow, r.TXFilterHigh);
            if (now != owed.Narrowed)
            {
                bool whole;
                lock (_transmitHoldLock)
                {
                    whole = !TxFilterEdgeInFlightLocked && _txFilterWord == now;
                    if (whole && Equals(_owedFilter, owed)) _owedFilter = null;
                    _owedFilterSending = false;
                }
                Tracing.TraceLine("FilterPutBack: the radio reads " + now.Item1 + " to " + now.Item2 + ", not the narrowed "
                    + owed.Narrowed.Low + " to " + owed.Narrowed.High + (whole
                        ? "; the radio reported it whole, so something else set it and the record goes"
                        : "; not yet the radio's whole report, so nothing is sent and the next evaluation decides"), TraceLevel.Info);
                if (whole) SyncFilterPutBackRecord();
                return;
            }
            var before = (r.TXFilterLow, r.TXFilterHigh);
            var (low, high) = owed.Own;
            SendFilterWrite(r, "transmit set filter_low=" + low + " filter_high=" + high,
                accepted: () =>
                {
                    NoteTxFilterAccepted((low, high));
                    Tracing.TraceLine("FilterPutBack: the radio accepted the operator's transmit filter " + low + " to " + high
                        + ", owed from an earlier connection; FlexLib cache " + AcceptTransmitFilter(r, before, low, high), TraceLevel.Info);
                    // Finished: a later debt on this connection may go too (repair round
                    // 5, item 7; every other ending already clears it).
                    lock (_transmitHoldLock) { if (Equals(_owedFilter, owed)) _owedFilter = null; _owedFilterSending = false; }
                    SyncFilterPutBackRecord();
                },
                failed: (f, _) =>
                {
                    lock (_transmitHoldLock) { _owedFilterSending = false; _owedFilterRefused = true; }
                    Tracing.TraceLine("FilterPutBack: the owed put-back to " + low + " to " + high + " was NOT taken: " + f
                        + "; asked again when the radio allows filter changes again, and kept for the next connect", TraceLevel.Info);
                },
                done: () => { },
                confirmedBy: new FilterWriteConfirmation { Pair = (low, high) });
        }

        /// <summary>
        /// Where the transmit slice is when the queue reaches the owed put-back (repair
        /// round 3, item 5): decided off 60 m, it may have moved onto a channel before
        /// the queue drained, and then the operator's wide filter must not go out there.
        /// Null when it is still off 60 m and the hold holds nothing; else why not.
        /// </summary>
        private string? OwedPutBackPlaceNow()
        {
            lock (_transmitHoldLock)
            {
                if (_filterHold.Slot(HeldFilter.Transmit).Holding) return "the filter hold holds the transmit filter now";
                var license = OperatorLicenseNow();
                TransmitSliceReading? transmit = null;
                try { transmit = TransmitSliceSignalOf(DesignatedTransmitSlice()); }
                catch (Exception ex) { return "the transmit slice is unreadable: " + ex.Message; }
                if (license == null || transmit is not TransmitSliceReading t || t.Hz == 0UL) return "the transmit slice's place is not known";
                var place = SixtyMeterChannels.PlaceOf(license.Country ?? "", t.Hz, t.Mode, t.TxFilterLow, t.TxFilterHigh);
                return place == SixtyMeterPlace.OffBand ? null : "the transmit slice is on 60 meters now (" + place + ")";
            }
        }

        /// <summary>
        /// Half (a), called from <see cref="Disconnect"/> while the link is still up and
        /// before the profiles are put back: the filter hold stands down, and if the
        /// radio's transmit filter is the pair the hold (or an earlier connection's)
        /// narrowed it to, the operator's own goes back, and the disconnect waits up to
        /// <see cref="FilterPutBackAtDisconnectWaitMs"/> for the radio's report of it. The
        /// record on disk is cleared only on that report; otherwise it stays for the next
        /// connect, which puts it back once off 60 m.
        /// </summary>
        internal void PutTransmitFilterBackBeforeDisconnect(string why)
        {
            Radio? r = theRadio;
            if (r == null) return;
            OwedTransmitFilter? rec;
            string? serial;
            lock (_transmitHoldLock)
            {
                rec = _owedFilterLoaded ? FilterRecordWantedLocked(r) : null;
                serial = _owedFilterSerial;
                _filterHoldStoodDown = true;
            }
            if (rec is not OwedTransmitFilter owed)
            {
                Tracing.TraceLine("FilterPutBack (" + why + "): nothing narrowed to put back", TraceLevel.Info);
                return;
            }
            var now = (r.TXFilterLow, r.TXFilterHigh);
            if (now != owed.Narrowed)
            {
                Tracing.TraceLine("FilterPutBack (" + why + "): the radio reports " + now.Item1 + " to " + now.Item2
                    + ", not the narrowed pair; left alone", TraceLevel.Info);
                return;
            }
            // On disk before anything is sent, so an exit that does not finish still
            // leaves the next connect able to put it back.
            bool write;
            lock (_transmitHoldLock) { write = serial != null && !Equals(_filterRecordOnDisk, owed); if (write) _filterRecordOnDisk = owed; }
            if (write) FilterPutBackStore.Write(serial!, owed);
            if (!TxFilterChangesAllowedNow())
            {
                Tracing.TraceLine("FilterPutBack (" + why + "): " + TxFilterChangesNotAllowedTrace + "; kept for the next connect",
                    TraceLevel.Info);
                return;
            }
            var wait = new FilterReportWait { Pair = owed.Own };
            _filterReportWait = wait;
            var (low, high) = owed.Own;
            bool refused = false;
            SendFilterWrite(r, "transmit set filter_low=" + low + " filter_high=" + high,
                accepted: () =>
                {
                    NoteTxFilterAccepted((low, high));
                    Tracing.TraceLine("FilterPutBack (" + why + "): the radio accepted " + low + " to " + high
                        + "; FlexLib cache " + AcceptTransmitFilter(r, now, low, high), TraceLevel.Info);
                },
                failed: (f, _) => { refused = true; Tracing.TraceLine("FilterPutBack (" + why + "): " + low + " to " + high + " NOT taken: " + f, TraceLevel.Info); wait.Seen.Set(); },
                done: () => { });
            bool reported = wait.Seen.Wait(FilterPutBackAtDisconnectWaitMs) && wait.Reported;
            _filterReportWait = null;
            if (reported)
            {
                if (serial != null) FilterPutBackStore.Write(serial, null);
                lock (_transmitHoldLock) { _owedFilter = null; _filterRecordOnDisk = null; _ownNarrowingRecord = null; }
                Tracing.TraceLine("FilterPutBack (" + why + "): the radio reports " + low + " to " + high + "; record cleared", TraceLevel.Info);
            }
            else
                Tracing.TraceLine("FilterPutBack (" + why + "): " + (refused ? "refused" : "no report of " + low + " to " + high
                    + " within " + FilterPutBackAtDisconnectWaitMs + " ms") + "; the record stays for the next connect", TraceLevel.Info);
        }

        /// <summary>An unmarked transmit filter report of one edge (<paramref name="name"/>):
        /// the disconnect's wait ends when the radio has reported BOTH edges at the
        /// put-back pair since the wait began (repair round 3, item 7).</summary>
        private void NoteFilterReportForDisconnect(Radio r, string name)
        {
            if (_filterReportWait is not FilterReportWait w) return;
            if (name == "TXFilterLow") w.LowSeen = r.TXFilterLow == w.Pair.Low;
            else if (name == "TXFilterHigh") w.HighSeen = r.TXFilterHigh == w.Pair.High;
            if (w.LowSeen && w.HighSeen && (r.TXFilterLow, r.TXFilterHigh) == w.Pair)
            {
                w.Reported = true;
                w.Seen.Set();
            }
        }
    }
}
