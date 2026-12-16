#nullable enable
using System;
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
        private FilterHoldReading FilterHoldReadingNow(LicenseConfig? license, TransmitSliceReading? transmit, HeldFilter? raised)
        {
            TransmitFilterWindow? window = null;
            bool noRoom = false;
            if (license is { EnforceTxRules: true } && transmit is TransmitSliceReading t && t.Hz > 0UL)
            {
                window = SixtyMeterChannels.TransmitFilterWindowFor(license.Country ?? "", t.Hz, t.Mode);
                noRoom = window == null && SixtyMeterChannels.TransmitFilterHasNoRoom(license.Country ?? "", t.Hz, t.Mode,
                    t.TxFilterLow, t.TxFilterHigh);
            }
            (int, int)? tx = null, rx = null;
            ReceiveFilterOwner? owner = null;
            if (transmit is TransmitSliceReading r)
            {
                if (_txFilterHeard && r.TxFilterHigh - r.TxFilterLow >= SixtyMeterChannels.MinimumFilterGapHz)
                    tx = (r.TxFilterLow, r.TxFilterHigh);
                // Whose receive filter this is (repair round 1, item 9): the designated
                // slice read again, and only when it still carries the reading's own
                // edges, so the record and the write are tied to that one slice.
                Slice? s = DesignatedTransmitSlice();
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
            };
        }

        /// <summary>What became of one pass's queued filter writes, set as each runs:
        /// a write withheld at its run is not said (repair round 1, item 10).</summary>
        private sealed class FilterWriteOutcome
        {
            public volatile bool TxWithheld, RxWithheld;
            public bool Queued;
        }

        /// <summary>Write what the filter hold decided, inside the app's own marks, on the
        /// command queue as every filter write is; the receive filter to the slice the
        /// decision read, and only while it is still our transmit slice.</summary>
        /// <remarks>
        /// Each write asks again when the queue reaches it (repair round 1, item 10):
        /// the same connection, transmit filter changes still allowed, and the pair
        /// still the one the decision read. FlexLib applies a status line's two edges
        /// one at a time, so an evaluation can see half a report (the new low with the
        /// old high) and decide on it; by the write's run the other half has arrived,
        /// and writing then could widen a lawful filter. A stale write does nothing.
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
                q.Enqueue((FunctionDel)(() =>
                {
                    var r = theRadio;
                    string? why = r == null || !ReferenceEquals(r, requestRadio) || !ReferenceEquals(r.CurrentCommandConnection, requestConnection)
                            ? "the connection changed"
                        : !TxFilterChangesAllowedNow() ? "the radio does not allow transmit filter changes now"
                        : !Equals((r.TXFilterLow, r.TXFilterHigh), from) ? "the transmit filter moved since the decision"
                        : null;
                    if (why != null)
                    {
                        outcome.TxWithheld = true;
                        Tracing.TraceLine("FilterHold: transmit filter write dropped, " + why, TraceLevel.Info);
                        return;
                    }
                    using (OurFilterWrite())
                    {
                        // As SetTXFilter: the edge that keeps them 50 Hz apart moves first.
                        if (low < r!.TXFilterLow) { r.TXFilterLow = low; r.TXFilterHigh = high; }
                        else { r.TXFilterHigh = high; r.TXFilterLow = low; }
                    }
                }), "TXFilter");
            }
            if (d.WriteRx is (int rl, int rh) && d.RxOwner is ReceiveFilterOwner owner)
            {
                // The slice the decision read, never the one designated by the time
                // this runs (repair round 1, item 9).
                Slice s = owner.Slice;
                var from = d.FromRx;
                outcome.Queued = true;
                q.Enqueue((FunctionDel)(() =>
                {
                    string? why = !s.IsTransmitSlice || !myClient(s.ClientHandle) ? "the slice is no longer our transmit slice"
                        : !ReferenceEquals(theRadio?.CurrentCommandConnection, owner.Connection) ? "the connection changed"
                        : !IsOurSlice(s) ? "the slice is no longer ours"
                        : !Equals(ReceiveFooting(s.DemodMode, s.FilterLow, s.FilterHigh), from) ? "the receive filter moved since the decision"
                        : null;
                    if (why != null)
                    {
                        outcome.RxWithheld = true;
                        Tracing.TraceLine("FilterHold: receive filter write dropped, " + why, TraceLevel.Info);
                        return;
                    }
                    bool lower = IsLowerSideband(s.DemodMode);
                    using (OurFilterWrite()) s.UpdateFilter(lower ? -rh : rl, lower ? -rl : rh);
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
                        + (_ourFilterWrites > 0 ? " (ours)" : ""), TraceLevel.Info);
                    if (_ourFilterWrites > 0) return;
                    _txFilterHeard = true;
                    EvaluateTransmitHolds("unmarked " + name + " report", null, HeldFilter.Transmit);
                    break;
                case "TXFilterChangesAllowed":
                    _txFilterChangesAllowedReported = true;
                    Tracing.TraceLine("TXFilterChangesAllowed:" + r.TXFilterChangesAllowed, TraceLevel.Info);
                    EvaluateTransmitHolds("transmit filter changes allowed " + r.TXFilterChangesAllowed, null);
                    break;
                case "InterlockReason":
                    // The radio sends an empty reason on the 8600 (the 2026-12-15 reading);
                    // traced so a refusal by the radio itself is visible beside ours.
                    Tracing.TraceLine("InterlockReason:" + r.InterlockReason, TraceLevel.Info);
                    break;
            }
        }
    }
}
