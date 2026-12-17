#nullable enable
using System;
using System.Collections.Generic;

namespace Radios
{
    /// <summary>Which filter a report or a filter hold step is about.</summary>
    internal enum HeldFilter
    {
        /// <summary>The radio's transmit filter.</summary>
        Transmit,
        /// <summary>The transmit slice's own receive filter.</summary>
        Receive,
    }

    /// <summary>What the filter hold says after one evaluation: at most one thing.</summary>
    internal enum FilterHoldSay
    {
        None,
        /// <summary>A filter was narrowed to fit (under the sentence's off switch).</summary>
        Narrowed,
        /// <summary>A filter the hold narrowed was put back (under the off switch).</summary>
        PutBack,
        /// <summary>A filter the hold had narrowed was given back part of what it took
        /// and is wider than before this write, though not all the way back (repair
        /// round 2, item 7; under the off switch).</summary>
        Widened,
        /// <summary>The radio allows no transmit filter changes: not held (never silenced).</summary>
        CannotHold,
        /// <summary>The write-war guard ended the hold for this stay (never silenced).</summary>
        GaveUp,
    }

    /// <summary>One reading for <see cref="FilterHold.Evaluate"/>. Edges are unsigned
    /// distances from the carrier on the mode's side, as the transmit filter is
    /// reported (the receive filter is converted by the caller).</summary>
    internal readonly record struct FilterHoldReading
    {
        /// <summary>The window that fits where the transmit slice is, or null for none
        /// (off 60 m, a mode with no window, or the 60 m box off).</summary>
        public TransmitFilterWindow? Window { get; init; }

        /// <summary>A positive reading of where our transmit slice is (see the power hold's).</summary>
        public bool PlaceKnown { get; init; }

        /// <summary>On 60 m in a mode the hold keeps inside a window, with no window the
        /// filter can fit (<see cref="SixtyMeterChannels.TransmitFilterHasNoRoom"/>).</summary>
        public bool NoRoom { get; init; }

        /// <summary>The radio's transmit filter, or null while it is not reported.</summary>
        public (int Low, int High)? Tx { get; init; }

        /// <summary>The transmit slice's receive filter on the same footing, or null.</summary>
        public (int Low, int High)? Rx { get; init; }

        /// <summary>Whose receive filter <see cref="Rx"/> is: the slice and the
        /// connection, compared by <see cref="object.Equals(object)"/>. A record kept
        /// for one owner is never applied to another (repair round 1, item 9).</summary>
        public object? RxOwner { get; init; }

        /// <summary>The radio allows transmit filter changes (<c>TXFilterChangesAllowed</c>, when reported).</summary>
        public bool TxChangesAllowed { get; init; }

        public long NowMs { get; init; }

        /// <summary>The unmarked report that caused this evaluation, if one did.</summary>
        public HeldFilter? Raised { get; init; }

        /// <summary>That report completed a whole report of the transmit filter, both
        /// edges from the radio (repair round 5, item 6): its pair is a choice, never
        /// one edge of a line in flight.</summary>
        public bool TxWholeReport { get; init; }
    }

    /// <summary>What the caller writes and says after one evaluation.</summary>
    internal sealed record FilterHoldDecision
    {
        public (int Low, int High)? WriteTx { get; init; }
        public (int Low, int High)? WriteRx { get; init; }
        /// <summary>The pairs the decision read, which a queued write compares with the
        /// live pair when it runs: a pair that has moved since is not written over.</summary>
        public (int Low, int High)? FromTx { get; init; }
        public (int Low, int High)? FromRx { get; init; }
        /// <summary>The owner <see cref="WriteRx"/> is for (<see cref="FilterHoldReading.RxOwner"/>).</summary>
        public object? RxOwner { get; init; }
        /// <summary>The window the decision was made for (null: none), which a queued write
        /// compares with the live place when it runs (repair round 2, item 9).</summary>
        public TransmitFilterWindow? Window { get; init; }
        /// <summary>The writes' tickets, for <see cref="FilterHold.WriteNotLanded"/> (repair round 2, item 8).</summary>
        public long TxTicket { get; init; }
        public long RxTicket { get; init; }
        public FilterHoldSay Say { get; init; }
        /// <summary>Which filters the sentence names.</summary>
        public bool SaysTx { get; init; }
        public bool SaysRx { get; init; }
        /// <summary>The sentence repeats the last pass's (the rest of one change): said
        /// only if that pass said nothing.</summary>
        public bool Repeat { get; init; }
        public long? EvaluateAgainAtMs { get; init; }
        public IReadOnlyList<string> Trace { get; init; } = Array.Empty<string>();
        public static readonly FilterHoldDecision Nothing = new();
    }

    /// <summary>
    /// The 60 m filter hold (#1418 F1 and F2, ruled by Noel 2026-12-15 19:34): the
    /// radio's transmit filter, and the transmit slice's own receive filter, kept
    /// inside the window that fits where the transmit slice is on 60 m
    /// (<see cref="SixtyMeterChannels.TransmitFilterWindowFor"/>), and given back
    /// on leaving. The same <see cref="HoldSlot{T}"/> machinery as the power hold:
    /// a stay is the whole visit, the put-back waits for band memory and happens
    /// only if the filter is still what the hold wrote, and the write-war guard
    /// may give up, saying so. Pure; <c>FlexBase.FilterHold.cs</c> wires it.
    /// </summary>
    internal sealed class FilterHold
    {
        // A filter's two edges arrive as two reports, so neither slot reads a
        // report as provenance (HoldSlot's atomicReports).
        private readonly HoldSlot<(int Low, int High)> _tx = new("transmit filter", atomicReports: false, tracksSends: true);
        private readonly HoldSlot<(int Low, int High)> _rx = new("receive filter", atomicReports: false, tracksSends: true);

        // Whose receive filter _rx's record is (repair round 1, item 9): one slice on
        // one connection. A designation change to another slice drops the record, so
        // slice A's filter is never put back onto slice B.
        private object? _rxOwner;

        public bool Holding => _tx.Holding || _rx.Holding;

        internal HoldSlot<(int Low, int High)> Slot(HeldFilter which) => which == HeldFilter.Transmit ? _tx : _rx;

        public void Drop() { _tx.Drop(); _rx.Drop(); _rxOwner = null; }

        /// <summary>A filter write of <paramref name="ticket"/> did not land: withheld at
        /// its run, refused by the radio, or not answered (repair round 2, item 8). The
        /// slot gets its record back if nothing has touched it since, so the hold decides
        /// again instead of reading the write as made. Returns the trace.</summary>
        public string WriteNotLanded(HeldFilter which, long ticket, bool refused) =>
            Slot(which).WriteNotLanded(ticket, refused);

        /// <summary>A filter write of <paramref name="value"/> went out to the radio (repair round 2, item 9).</summary>
        public void WriteSent(HeldFilter which, (int Low, int High) value) => Slot(which).WriteSent(value);

        /// <summary>The radio's permission for filter changes moved: a write it refused may be asked again.</summary>
        public void AskRefusedAgain() { _tx.AskRefusedAgain(); _rx.AskRefusedAgain(); }

        public FilterHoldDecision Evaluate(FilterHoldReading r)
        {
            if (!r.PlaceKnown)
                return new FilterHoldDecision { Trace = new[] { "FilterHold: the transmit slice's place is not known; nothing narrowed, nothing put back" } };
            // On 60 m with no window that fits is not leaving 60 m (repair round 1,
            // item 8): nothing narrowed, nothing put back, and the key-down judge
            // refuses and explains.
            if (r.NoRoom)
            {
                // Still on 60 m: a departure begun before this visit is over (repair round 2, item 9).
                _tx.StillInPlace(); _rx.StillInPlace();
                return new FilterHoldDecision { Trace = new[] { "FilterHold: on 60 m with no window the filter can fit; nothing narrowed, nothing put back" } };
            }
            Func<(int Low, int High), (int Low, int High)?>? fit = r.Window is TransmitFilterWindow w ? (e => w.Narrow(e.Low, e.High)) : null;
            var tx = _tx.Evaluate(r.Tx, fit, r.TxChangesAllowed, r.Raised == HeldFilter.Transmit, r.NowMs,
                wholeReport: r.TxWholeReport);
            string ownerNote = "";
            if (r.Rx.HasValue && !Equals(r.RxOwner, _rxOwner))
            {
                if (_rx.Holding)
                    ownerNote = "; the receive record of " + _rx.Displaced + " belonged to another slice or connection, dropped (that slice keeps its narrowed filter)";
                _rx.Drop();
                _rxOwner = r.RxOwner;
            }
            // The receive filter has no "changes allowed" of its own.
            var rx = _rx.Evaluate(r.Rx, fit, true, r.Raised == HeldFilter.Receive, r.NowMs);

            FilterHoldSay say = FilterHoldSay.None;
            bool sTx = false, sRx = false, repeat = false;
            void Pick(FilterHoldSay s, bool txStep, bool rxStep) { say = s; sTx = txStep; sRx = rxStep; }
            if (tx.Step == HoldStep.GaveUp || rx.Step == HoldStep.GaveUp)
                Pick(FilterHoldSay.GaveUp, tx.Step == HoldStep.GaveUp, rx.Step == HoldStep.GaveUp);
            else if (tx.Step == HoldStep.CannotHold)
                Pick(FilterHoldSay.CannotHold, true, false);
            // The direction of the change just made, against the pair before this
            // write (repair round 2, item 7): "narrowed" only when the passband got
            // narrower, "put back" only for a write of the whole displaced value,
            // and a partial give-back that leaves it wider is "widened". A write
            // that only shifts the passband, the same width, is said as nothing.
            // (Repair round 1, item 7 called every partial relax a narrowing; a
            // channel's 100 to 2,850 relaxed to the segment's 0 to 2,800 is wider.)
            else if (Narrowed(tx, r.Tx) || Narrowed(rx, r.Rx))
                Pick(FilterHoldSay.Narrowed, Narrowed(tx, r.Tx), Narrowed(rx, r.Rx));
            else if (Back(tx) || Back(rx))
                Pick(FilterHoldSay.PutBack, Back(tx), Back(rx));
            else if (Widened(tx, r.Tx) || Widened(rx, r.Rx))
                Pick(FilterHoldSay.Widened, Widened(tx, r.Tx), Widened(rx, r.Rx));
            // The rest of one change (a status line's second edge): the narrowing is
            // said again only if the first pass's write was withheld at its run and
            // so said nothing (repair round 1, item 10); the caller decides that.
            else if (tx.Step == HoldStep.Rewritten || rx.Step == HoldStep.Rewritten)
            {
                Pick(FilterHoldSay.Narrowed, tx.Step == HoldStep.Rewritten, rx.Step == HoldStep.Rewritten);
                repeat = true;
            }

            return new FilterHoldDecision
            {
                WriteTx = tx.Write,
                WriteRx = rx.Write,
                FromTx = r.Tx,
                FromRx = r.Rx,
                RxOwner = _rxOwner,
                Window = r.Window,
                TxTicket = tx.Ticket,
                RxTicket = rx.Ticket,
                Say = say,
                SaysTx = sTx,
                SaysRx = sRx,
                Repeat = repeat,
                EvaluateAgainAtMs = Earliest(_tx.SettlesAtMs, _rx.SettlesAtMs),
                Trace = new[]
                {
                    "FilterHold: window " + (r.Window is TransmitFilterWindow win ? win.LowMin + " to " + win.HighMax + " Hz, at most " + win.MaxWidth : "none")
                        + ", transmit " + Edges(r.Tx) + ", receive " + Edges(r.Rx)
                        + (r.TxChangesAllowed ? "" : ", transmit filter changes not allowed")
                        + (r.Raised is HeldFilter h ? ", unmarked " + h + " filter report" : ""),
                    "FilterHold: " + tx.Trace,
                    "FilterHold: " + rx.Trace + ownerNote,
                },
            };
        }

        private static bool Back(HoldOutcome<(int Low, int High)> o) =>
            o.Step == HoldStep.PutBack || (o.Step == HoldStep.Relaxed && o.Write.Equals(o.Displaced));

        private static int Width((int Low, int High) e) => e.High - e.Low;

        /// <summary>A write that leaves the passband narrower than the pair it replaced.</summary>
        private static bool Narrowed(HoldOutcome<(int Low, int High)> o, (int Low, int High)? before) =>
            o.Step is HoldStep.Lowered or HoldStep.Relaxed && !Back(o)
            && o.Write is { } w && before is { } b && Width(w) < Width(b);

        /// <summary>A partial give-back that leaves the passband wider than the pair it replaced.</summary>
        private static bool Widened(HoldOutcome<(int Low, int High)> o, (int Low, int High)? before) =>
            o.Step == HoldStep.Relaxed && !Back(o)
            && o.Write is { } w && before is { } b && Width(w) > Width(b);

        private static long? Earliest(long? a, long? b) => a is long x && b is long y ? Math.Min(x, y) : a ?? b;

        private static string Edges((int Low, int High)? e) => e is (int l, int h) ? l + " to " + h : "not reported";
    }
}
