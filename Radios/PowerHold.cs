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

        /// <summary>The radio allows power changes (FlexLib's <c>TXRFPowerChangesAllowed</c>, when reported).</summary>
        public bool ChangesAllowed { get; init; }

        /// <summary>The time, milliseconds on any steady clock.</summary>
        public long NowMs { get; init; }

        /// <summary>The unmarked report that caused this evaluation, if one did.</summary>
        public HeldPower? Raised { get; init; }
    }

    /// <summary>What the caller writes, says and traces after one evaluation.</summary>
    internal sealed record PowerHoldDecision
    {
        public int? WriteRf { get; init; }
        public int? WriteTune { get; init; }
        public PowerHoldSay Say { get; init; }

        /// <summary>The ceiling the sentence names.</summary>
        public PowerCeiling Ceiling { get; init; }

        /// <summary>For <see cref="PowerHoldSay.DummyLoadAt"/>: the transmit power the radio reports, units.</summary>
        public int? ActualRf { get; init; }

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
    /// write-war guard trips) it says once what power the radio is actually at and
    /// keeps going, writing at most once per guard window while the war lasts
    /// (ruled by Noel 2026-12-15 19:36).</para>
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
        private bool _dlWar;
        private bool _dlAtSaid;
        private long? _dlLastWriteRfMs, _dlLastWriteTuneMs;

        /// <summary>A stay is in progress for either power.</summary>
        public bool Holding => _rf.Holding || _tune.Holding;

        /// <summary>The slot for <paramref name="which"/>, for tests and the trace.</summary>
        internal HoldSlot<int> Slot(HeldPower which) => which == HeldPower.Transmit ? _rf : _tune;

        /// <summary>The connection ended: everything is the session's only.</summary>
        public void Drop()
        {
            _rf.Drop(); _tune.Drop();
            ResetDummyLoad();
        }

        public PowerHoldDecision Evaluate(PowerHoldReading r)
        {
            if (r.Ceiling.Reason == PowerCeilingReason.DummyLoad) return DummyLoad(r);
            ResetDummyLoad();
            if (!r.PlaceKnown)
                return new PowerHoldDecision { Trace = new[] { "PowerHold: the transmit slice's place is not known; nothing lowered, nothing put back" } };

            Func<int, int>? fit = r.Ceiling.Applies ? (u => Math.Min(u, r.Ceiling.Units)) : null;
            var rf = _rf.Evaluate(r.Rf, fit, r.ChangesAllowed, r.Raised == HeldPower.Transmit, r.NowMs);
            var tune = _tune.Evaluate(r.Tune, fit, r.ChangesAllowed, r.Raised == HeldPower.Tune, r.NowMs);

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
                Say = say,
                Ceiling = r.Ceiling,
                EvaluateAgainAtMs = again,
                Trace = new[]
                {
                    "PowerHold: ceiling " + Describe(r.Ceiling) + ", transmit " + Units(r.Rf) + ", tune " + Units(r.Tune)
                        + (r.ChangesAllowed ? "" : ", power changes not allowed") + (r.Raised is HeldPower h ? ", unmarked " + h + " report" : ""),
                    "PowerHold: " + rf.Trace,
                    "PowerHold: " + tune.Trace,
                },
            };
        }

        private PowerHoldDecision DummyLoad(PowerHoldReading r)
        {
            int ceiling = r.Ceiling.Units;
            var trace = new List<string> { "PowerHold: Dummy Load mode, ceiling " + ceiling + " units, transmit " + Units(r.Rf) + ", tune " + Units(r.Tune)
                + (r.ChangesAllowed ? "" : ", power changes not allowed") };
            int? writeRf = null, writeTune = null;
            bool above = (r.Rf is int rf0 && rf0 > ceiling) || (r.Tune is int t0 && t0 > ceiling);
            if (above && r.Raised.HasValue)
            {
                _dlRaises.Enqueue(r.NowMs);
                while (_dlRaises.Count > 0 && r.NowMs - _dlRaises.Peek() > HoldSlot<int>.WarWindowMs) _dlRaises.Dequeue();
                if (!_dlWar && _dlRaises.Count >= HoldSlot<int>.WarRaises)
                {
                    _dlWar = true;
                    trace.Add("PowerHold: Dummy Load mode: something keeps raising the power; writing at most once per "
                        + HoldSlot<int>.WarWindowMs + " ms");
                }
            }
            if (r.ChangesAllowed)
            {
                if (r.Rf is int rf && rf > ceiling && (!_dlWar || _dlLastWriteRfMs is not long lr || r.NowMs - lr >= HoldSlot<int>.WarWindowMs))
                {
                    writeRf = ceiling; _dlLastWriteRfMs = r.NowMs;
                }
                if (r.Tune is int tu && tu > ceiling && (!_dlWar || _dlLastWriteTuneMs is not long lt || r.NowMs - lt >= HoldSlot<int>.WarWindowMs))
                {
                    writeTune = ceiling; _dlLastWriteTuneMs = r.NowMs;
                }
            }
            if (writeRf.HasValue || writeTune.HasValue)
                trace.Add("PowerHold: Dummy Load mode lowers" + (writeRf.HasValue ? " transmit " + r.Rf + " to " + writeRf : "")
                    + (writeTune.HasValue ? " tune " + r.Tune + " to " + writeTune : ""));

            var say = PowerHoldSay.None;
            if (above && (_dlWar || !r.ChangesAllowed) && !_dlAtSaid)
            {
                _dlAtSaid = true;
                say = PowerHoldSay.DummyLoadAt;
                trace.Add("PowerHold: Dummy Load mode cannot keep the power at its ceiling; said once");
            }
            return new PowerHoldDecision
            {
                WriteRf = writeRf, WriteTune = writeTune, Say = say, Ceiling = r.Ceiling, ActualRf = r.Rf, Trace = trace,
            };
        }

        private void ResetDummyLoad()
        {
            _dlRaises.Clear(); _dlWar = false; _dlAtSaid = false;
            _dlLastWriteRfMs = null; _dlLastWriteTuneMs = null;
        }

        private static long? Earliest(long? a, long? b) => a is long x && b is long y ? Math.Min(x, y) : a ?? b;

        private static string Units(int? u) => u is int v ? v + " units" : "not reported";

        internal static string Describe(PowerCeiling c) => c.Applies
            ? c.Reason + " " + c.Watts + " W = " + c.Units + " units" + (c.AtFloor ? " (the floor)" : "")
            : "none";
    }
}
