#nullable enable
using System;
using System.Collections.Generic;

namespace Radios
{
    /// <summary>Which power setting a report or a hold step is about.</summary>
    internal enum HeldPower
    {
        /// <summary>Transmit (RF) power.</summary>
        Transmit,
        /// <summary>Tune power.</summary>
        Tune,
    }

    /// <summary>What the power hold says after one evaluation: at most one thing.</summary>
    internal enum PowerHoldSay
    {
        /// <summary>Nothing.</summary>
        None,
        /// <summary>Power was lowered to the ceiling (under the sentence's off switch).</summary>
        Lowered,
        /// <summary>Power the hold took was put back (under the sentence's off switch).</summary>
        PutBack,
        /// <summary>The radio allows no power changes, so the cap cannot be held (never silenced).</summary>
        CannotHold,
        /// <summary>The write-war guard ended the hold for this stay (never silenced).</summary>
        GaveUp,
        /// <summary>Dummy Load mode could not keep the power at its ceiling: the power the radio is
        /// actually at (never silenced, said once).</summary>
        DummyLoadAt,
    }

    /// <summary>One reading for <see cref="PowerHold.Evaluate"/>.</summary>
    internal readonly record struct PowerHoldReading
    {
        /// <summary>The ceiling that applies now (<see cref="PowerCeiling.For"/>).</summary>
        public PowerCeiling Ceiling { get; init; }

        /// <summary>A POSITIVE reading of where our transmit slice is: one of ours is designated,
        /// its frequency reads above 0, and an operator's licence is known. When false nothing
        /// is lowered and nothing is put back (Dummy Load mode aside).</summary>
        public bool PlaceKnown { get; init; }

        /// <summary>Transmit power as the radio reports it, in units; null while it is only a placeholder.</summary>
        public int? Rf { get; init; }

        /// <summary>Tune power as the radio reports it, in units; null while it is only a placeholder.</summary>
        public int? Tune { get; init; }

        /// <summary>Transmit power as high as it may be, the backstop's reading, for
        /// judging a capped place (repair round 5, item 3); null means <see cref="Rf"/>.</summary>
        public int? RfJudged { get; init; }

        /// <summary>Tune power the same way; null means <see cref="Tune"/>.</summary>
        public int? TuneJudged { get; init; }

        /// <summary>Transmit power the radio was confirmed at, the value a lowering
        /// records to give back (repair round 5, item 3); null means <see cref="Rf"/>.</summary>
        public int? RfGivesBack { get; init; }

        /// <summary>Tune power the same way; null means <see cref="Tune"/>.</summary>
        public int? TuneGivesBack { get; init; }

        /// <summary>The radio allows power changes (FlexLib's <c>TXRFPowerChangesAllowed</c>, when reported).</summary>
        public bool ChangesAllowed { get; init; }

        /// <summary>The time, milliseconds on any steady clock.</summary>
        public long NowMs { get; init; }

        /// <summary>The unmarked report that caused this evaluation, if one did.</summary>
        public HeldPower? Raised { get; init; }

        /// <summary>The capped place the transmit slice is at whatever its 60 m figure
        /// (<see cref="PowerCeiling.PlaceOf"/>), so a figure cleared in place is told
        /// apart from a move. Null: not known, and a ceiling that stops applying is a move.</summary>
        public PowerCeilingReason? Place { get; init; }

        /// <summary>A write of transmit power by the app is out and not yet answered:
        /// the value reported is still the radio's, and the write is on its way.</summary>
        public bool RfWriteInFlight { get; init; }

        /// <summary>The same for tune power.</summary>
        public bool TuneWriteInFlight { get; init; }

        /// <summary>Dummy Load mode is on and Test your microphone owns the key with
        /// transmit power at zero (repair round 3, item 2): transmit power is held at
        /// zero, whoever started the episode; tune power keeps the ceiling.</summary>
        public bool DummyLoadRfZero { get; init; }
    }

    /// <summary>What the caller writes, says and traces after one evaluation.</summary>
    internal sealed record PowerHoldDecision
    {
        public int? WriteRf { get; init; }
        public int? WriteTune { get; init; }

        /// <summary>The slots' tickets for the two writes (<see cref="PowerHold.WriteNotLanded"/>);
        /// 0 for a write with no stay behind it (Dummy Load mode's).</summary>
        public long RfTicket { get; init; }
        public long TuneTicket { get; init; }
        public PowerHoldSay Say { get; init; }

        /// <summary>The ceiling the sentence names.</summary>
        public PowerCeiling Ceiling { get; init; }

        /// <summary>For <see cref="PowerHoldSay.DummyLoadAt"/>: the transmit power the radio reports,
        /// units; null when it has not reported one (said as not known, never as zero).</summary>
        public int? ActualRf { get; init; }

        /// <summary>For <see cref="PowerHoldSay.DummyLoadAt"/>: the tune power the radio reports,
        /// units; null when it has not reported one.</summary>
        public int? ActualTune { get; init; }

        /// <summary>Evaluate again at this time (the settle before a put-back), if set.</summary>
        public long? EvaluateAgainAtMs { get; init; }

        public IReadOnlyList<string> Trace { get; init; } = Array.Empty<string>();

        public static readonly PowerHoldDecision Nothing = new();
    }

    /// <summary>
    /// The power hold (the transmit power caps design, section 4.3, and Dummy Load
    /// mode as a ceiling, its section 11): transmit and tune power kept at or under
    /// the ceiling that applies now. Pure: the radio's wiring is
    /// <c>FlexBase.PowerHold.cs</c>, which builds the reading, performs the writes
    /// inside the app's own marks, speaks and traces.
    /// </summary>
    /// <remarks>
    /// <para>Both powers are held by the same <see cref="HoldSlot{T}"/> machinery as
    /// the 60 m transmit filter, so the stay, the put-back rule, the settle against
    /// band memory and the write-war guard are one implementation.</para>
    /// <para><b>Dummy Load mode is not a stay.</b> Its one record is the setter's own
    /// (the value at engagement, written back at release capped by the ceiling then),
    /// so the hold keeps no displaced value for it and puts nothing back: it only
    /// lowers. It needs no transmit slice and no licence, and a rules box turned off
    /// never releases it. It never gives up silently and never refuses: when it
    /// cannot keep the power at its ceiling (the radio allows no changes, or the
    /// write-war guard trips) it says once what transmit and tune power the radio
    /// is actually at, each on its own and an unreported one as not known, and
    /// keeps going, writing at most once per guard window while the war lasts and
    /// asking to be evaluated again when the window allows the next write, so a
    /// last high report is never left standing (ruled by Noel 2026-12-15 19:36;
    /// repair round 1, item 2). Its guard counts as the ordinary hold's does: one
    /// status carrying both powers is one raise, and only raises after a write of
    /// the hold's own count at all.</para>
    /// <para><b>One utterance per evaluation.</b> When transmit and tune power change
    /// together, one sentence names both; a give-up outranks a lowering, which
    /// outranks a put-back.</para>
    /// </remarks>
    internal sealed class PowerHold
    {
        private readonly HoldSlot<int> _rf = new("transmit power");
        private readonly HoldSlot<int> _tune = new("tune power");

        // Dummy Load mode's own small state.
        private readonly Queue<long> _dlRaises = new();
        private long? _dlLastRaiseMs;
        private bool _dlWar;
        private bool _dlAtSaid;
        // A Dummy Load write of the hold's was refused or never answered (repair
        // round 2, item 4): from then on writes are spaced out as in a war, and the
        // warning is owed, said once through the same latch.
        private bool _dlFailed;
        private long? _dlLastWriteRfMs, _dlLastWriteTuneMs;

        /// <summary>The capped place of the last evaluation, so a new figure there is
        /// told apart from a move (B2 piece 8c); null when uncapped.</summary>
        private PowerCeilingReason? _capPlace;

        /// <summary>A stay is in progress for either power.</summary>
        public bool Holding => _rf.Holding || _tune.Holding;

        /// <summary>The slot for <paramref name="which"/>, for tests and the trace.</summary>
        internal HoldSlot<int> Slot(HeldPower which) => which == HeldPower.Transmit ? _rf : _tune;

        /// <summary>The connection ended: everything is the session's only.</summary>
        public void Drop()
        {
            _rf.Drop(); _tune.Drop();
            _capPlace = null;
            ResetDummyLoad();
        }

        /// <summary>Dummy Load mode was turned on: a new episode, so the guard and the
        /// said-once warning start fresh rather than carrying over from an earlier one.</summary>
        public void DummyLoadEngaged() => ResetDummyLoad();

        /// <summary>
        /// A Dummy Load write of the hold's did not land (repair round 2, item 4):
        /// refused, or not answered. The next evaluation says the real power once,
        /// through the episode's latch, and writes again no sooner than the guard's
        /// window after this one, asking to be evaluated then.
        /// </summary>
        public void DummyLoadWriteFailed(HeldPower which, long nowMs)
        {
            _dlFailed = true;
            if (which == HeldPower.Transmit) _dlLastWriteRfMs = nowMs; else _dlLastWriteTuneMs = nowMs;
        }

        /// <summary>
        /// A write this hold decided never reached the radio as decided (repair
        /// round 2, items 1 and 3): the slot gives its record back when nothing has
        /// moved it since, so the next evaluation decides afresh. Returns the trace.
        /// </summary>
        /// <param name="refused">The radio refused it or never answered, as against a
        /// write withheld before it was sent.</param>
        public string WriteNotLanded(HeldPower which, long ticket, bool refused) => Slot(which).WriteNotLanded(ticket, refused);

        /// <summary>The radio's permission for power changes changed: a write it
        /// refused may be asked again.</summary>
        public void AskRefusedAgain() { _rf.AskRefusedAgain(); _tune.AskRefusedAgain(); }

        public PowerHoldDecision Evaluate(PowerHoldReading r)
        {
            if (r.Ceiling.Reason == PowerCeilingReason.DummyLoad) return DummyLoad(r);
            ResetDummyLoad();
            if (!r.PlaceKnown)
                return new PowerHoldDecision { Trace = new[] { "PowerHold: the transmit slice's place is not known; nothing lowered, nothing put back" } };

            // A figure cleared where the slice stays is treated as one raised there
            // (repair round 2, item 16): no limit now, but what the hold took is held
            // until a move, never given back in place.
            bool clearedInPlace = !r.Ceiling.Applies && _capPlace is PowerCeilingReason held && r.Place == held;
            Func<int, int?>? fit = r.Ceiling.Applies ? (u => Math.Min(u, r.Ceiling.Units))
                : clearedInPlace ? (u => u) : null;
            // A new figure for the same place is not a move (B2 piece 8c): only a
            // move into another capped place gives back what the hold took.
            bool moved = !clearedInPlace && _capPlace != r.Ceiling.Reason;
            _capPlace = r.Ceiling.Applies ? r.Ceiling.Reason : clearedInPlace ? _capPlace : null;
            // A capped place is judged on the backstop's reading and records the
            // confirmed power to give back (repair round 5, item 3).
            var rf = _rf.Evaluate(r.Rf, fit, r.ChangesAllowed, r.Raised == HeldPower.Transmit, r.NowMs, moved,
                r.RfJudged, r.RfGivesBack);
            var tune = _tune.Evaluate(r.Tune, fit, r.ChangesAllowed, r.Raised == HeldPower.Tune, r.NowMs, moved,
                r.TuneJudged, r.TuneGivesBack);

            PowerHoldSay say = PowerHoldSay.None;
            if (rf.Step == HoldStep.GaveUp || tune.Step == HoldStep.GaveUp) say = PowerHoldSay.GaveUp;
            else if (rf.Step == HoldStep.CannotHold || tune.Step == HoldStep.CannotHold) say = PowerHoldSay.CannotHold;
            else if (rf.Step == HoldStep.Lowered || tune.Step == HoldStep.Lowered) say = PowerHoldSay.Lowered;
            else if (rf.Step is HoldStep.PutBack or HoldStep.Relaxed || tune.Step is HoldStep.PutBack or HoldStep.Relaxed)
                say = PowerHoldSay.PutBack;

            long? again = Earliest(_rf.SettlesAtMs, _tune.SettlesAtMs);
            return new PowerHoldDecision
            {
                WriteRf = rf.Write,
                WriteTune = tune.Write,
                RfTicket = rf.Ticket,
                TuneTicket = tune.Ticket,
                Say = say,
                Ceiling = r.Ceiling,
                EvaluateAgainAtMs = again,
                Trace = new[]
                {
                    "PowerHold: ceiling " + Describe(r.Ceiling) + ", transmit " + Units(r.Rf) + JudgedNote(r.Rf, r.RfJudged)
                        + ", tune " + Units(r.Tune) + JudgedNote(r.Tune, r.TuneJudged)
                        + (r.ChangesAllowed ? "" : ", power changes not allowed") + (r.Raised is HeldPower h ? ", unmarked " + h + " report" : ""),
                    "PowerHold: " + rf.Trace,
                    "PowerHold: " + tune.Trace,
                },
            };
        }

        private PowerHoldDecision DummyLoad(PowerHoldReading r)
        {
            int ceiling = r.Ceiling.Units;
            int rfCeiling = r.DummyLoadRfZero ? 0 : ceiling;
            var trace = new List<string> { "PowerHold: Dummy Load mode, ceiling " + ceiling + " units"
                + (r.DummyLoadRfZero ? " (transmit at zero while Test your microphone owns the key)" : "")
                + ", transmit " + Units(r.Rf) + JudgedNote(r.Rf, r.RfJudged) + ", tune " + Units(r.Tune) + JudgedNote(r.Tune, r.TuneJudged)
                + (r.ChangesAllowed ? "" : ", power changes not allowed") };
            int? writeRf = null, writeTune = null;
            // Judged on the backstop's reading, as a capped place is (repair round 5, item 3).
            bool rfAbove = (r.RfJudged ?? r.Rf) is int rf0 && rf0 > rfCeiling;
            bool tuneAbove = (r.TuneJudged ?? r.Tune) is int t0 && t0 > ceiling;
            bool above = rfAbove || tuneAbove;
            // A raise counts toward the guard only after a write of the hold's own
            // in this episode, and one status line carrying both powers (two
            // property events a moment apart) counts once, as the ordinary hold
            // counts (HoldSlot.WarCoalesceMs).
            if (above && r.Raised.HasValue)
            {
                // The time of the change is noted whether or not it counts, so the
                // second power of the same status line is never a new change.
                bool newChange = _dlLastRaiseMs is not long seen || r.NowMs - seen >= HoldSlot<int>.WarCoalesceMs;
                bool afterOurWrite = _dlLastWriteRfMs.HasValue || _dlLastWriteTuneMs.HasValue;
                if (newChange)
                {
                    _dlLastRaiseMs = r.NowMs;
                    if (afterOurWrite) _dlRaises.Enqueue(r.NowMs);
                }
                while (_dlRaises.Count > 0 && r.NowMs - _dlRaises.Peek() > HoldSlot<int>.WarWindowMs) _dlRaises.Dequeue();
                if (!_dlWar && _dlRaises.Count >= HoldSlot<int>.WarRaises)
                {
                    _dlWar = true;
                    trace.Add("PowerHold: Dummy Load mode: something keeps raising the power; writing at most once per "
                        + HoldSlot<int>.WarWindowMs + " ms");
                }
            }
            long? again = null;
            bool spaced = _dlWar || _dlFailed;
            if (r.ChangesAllowed)
            {
                // A write of the app's still on its way is not repeated for a report
                // that is not this setting's own (the other half of one status line,
                // or the echo of the other setting's write). But the wakeup is kept
                // (repair round 2, item 4): if that write never lands, nothing else
                // may come to evaluate again, so one is asked for a moment later.
                if (rfAbove && r.RfWriteInFlight && r.Raised != HeldPower.Transmit)
                    again = Earliest(again, r.NowMs + HoldSlot<int>.WarCoalesceMs);
                else if (rfAbove)
                {
                    if (!spaced || _dlLastWriteRfMs is not long lr || r.NowMs - lr >= HoldSlot<int>.WarWindowMs)
                    {
                        writeRf = rfCeiling; _dlLastWriteRfMs = r.NowMs;
                    }
                    else again = Earliest(again, lr + HoldSlot<int>.WarWindowMs);
                }
                if (tuneAbove && r.TuneWriteInFlight && r.Raised != HeldPower.Tune)
                    again = Earliest(again, r.NowMs + HoldSlot<int>.WarCoalesceMs);
                else if (tuneAbove)
                {
                    if (!spaced || _dlLastWriteTuneMs is not long lt || r.NowMs - lt >= HoldSlot<int>.WarWindowMs)
                    {
                        writeTune = ceiling; _dlLastWriteTuneMs = r.NowMs;
                    }
                    else again = Earliest(again, lt + HoldSlot<int>.WarWindowMs);
                }
            }
            if (writeRf.HasValue || writeTune.HasValue)
                trace.Add("PowerHold: Dummy Load mode lowers" + (writeRf.HasValue ? " transmit " + r.Rf + " to " + writeRf : "")
                    + (writeTune.HasValue ? " tune " + r.Tune + " to " + writeTune : ""));
            if (again.HasValue)
                trace.Add("PowerHold: Dummy Load mode: still above its ceiling while writes are spaced out; evaluating again at " + again);

            var say = PowerHoldSay.None;
            if (above && (_dlWar || _dlFailed || !r.ChangesAllowed) && !_dlAtSaid)
            {
                _dlAtSaid = true;
                say = PowerHoldSay.DummyLoadAt;
                trace.Add("PowerHold: Dummy Load mode cannot keep the power at its ceiling; said once");
            }
            return new PowerHoldDecision
            {
                WriteRf = writeRf, WriteTune = writeTune, Say = say, Ceiling = r.Ceiling,
                ActualRf = r.Rf, ActualTune = r.Tune, EvaluateAgainAtMs = again, Trace = trace,
            };
        }

        private void ResetDummyLoad()
        {
            _dlRaises.Clear(); _dlWar = false; _dlFailed = false; _dlAtSaid = false; _dlLastRaiseMs = null;
            _dlLastWriteRfMs = null; _dlLastWriteTuneMs = null;
        }

        private static long? Earliest(long? a, long? b) => a is long x && b is long y ? Math.Min(x, y) : a ?? b;

        private static string Units(int? u) => u is int v ? v + " units" : "not reported";

        private static string JudgedNote(int? reads, int? judged) =>
            judged is int j && reads is int r && j != r ? " (may be at " + j + ")" : "";

        internal static string Describe(PowerCeiling c) => c.Applies
            ? c.Reason + " " + c.Watts + " W = " + c.Units + " units" + (c.AtFloor ? " (the floor)" : "")
            : "none";
    }
}
