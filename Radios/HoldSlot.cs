#nullable enable
using System;
using System.Collections.Generic;

namespace Radios
{
    /// <summary>
    /// What one held setting does on one evaluation (<see cref="HoldSlot{T}.Evaluate"/>).
    /// </summary>
    internal enum HoldStep
    {
        /// <summary>Nothing to do.</summary>
        None,
        /// <summary>The setting was above its limit and the hold writes the limit.</summary>
        Lowered,
        /// <summary>The same limit written again a moment after the hold wrote it (the
        /// rest of one change arriving, such as a filter's second edge): written, not said again.</summary>
        Rewritten,
        /// <summary>Inside the capped place the limit rose and the hold writes back part or all of what it took.</summary>
        Relaxed,
        /// <summary>The capped place was left and the hold writes back what it took.</summary>
        PutBack,
        /// <summary>The place was left, and the hold waits for the radio's own band memory to settle first.</summary>
        Settling,
        /// <summary>The setting is above its limit and the radio does not allow changes to it: not written.</summary>
        CannotHold,
        /// <summary>Something keeps raising the setting: the hold stopped writing for the rest of the stay.</summary>
        GaveUp,
    }

    /// <summary>One setting's step, with the value to write when there is one.</summary>
    internal readonly record struct HoldOutcome<T>(HoldStep Step, T? Write, T? Displaced, string Trace) where T : struct;

    /// <summary>
    /// The state machine behind every hold of a transmit setting (the transmit
    /// power caps design, section 4.3, and the 60 m filter hold): one setting the
    /// app keeps inside a limit while the transmit slice is somewhere capped, and
    /// gives back on leaving. Pure: no radio, no clock, no speech; the caller
    /// passes each reading in and performs what comes out.
    /// </summary>
    /// <typeparam name="T">The setting's value: power units, or a filter's two edges.</typeparam>
    /// <remarks>
    /// <para><b>The limit is a fitting function</b>, given at each evaluation:
    /// the nearest lawful value to the one reported (power: the lower of the value
    /// and the cap; a filter: the window's narrowing). Null means no limit here.</para>
    /// <para><b>The rules, each a requirement of the brief and the design:</b></para>
    /// <list type="bullet">
    /// <item>A reported value outside the limit is written to the limit, and the value
    /// it displaced is recorded ONCE per stay: a second lowering never overwrites the
    /// first record.</item>
    /// <item>A stay is the whole visit to the capped place (all of 60 m): moving
    /// from the segment to a channel keeps the record, and the hold writes back the
    /// displaced value fitted to the new limit, only if the radio still reports
    /// what the hold last wrote.</item>
    /// <item>On leaving (no limit, place positively known), the displaced value is
    /// put back only after <see cref="SettleMs"/>, and only if the radio still
    /// reports what the hold last wrote; otherwise the record is dropped silently,
    /// because something newer, usually the radio's band memory, owns the setting.</item>
    /// <item>When the place is not known (no transmit slice of ours, or it reads 0),
    /// nothing happens at all: the state is left alone, neither lowered nor put
    /// back. The caller decides that and does not call.</item>
    /// <item>A report the radio has not really made yet (a placeholder) is never
    /// acted on: the caller passes null.</item>
    /// <item>While the radio does not allow changes to the setting, nothing is
    /// written, and the hold says once that it cannot hold the limit: a write the
    /// radio refuses still changes FlexLib's cache, which would then read as held.</item>
    /// <item>The write-war guard: <see cref="WarRaises"/> unmarked raises past the
    /// limit inside <see cref="WarWindowMs"/>, each after the hold had written it
    /// (raises within <see cref="WarCoalesceMs"/> of each other count once),
    /// and the hold stops writing for the rest of the stay and says so once.</item>
    /// </list>
    /// <para><b>Band memory arriving before the frequency.</b> On a typed move off
    /// 60 m the new band's stored value may arrive while the transmit slice still
    /// reads 60 m, and the hold lowers it, correctly for what it knows. When the
    /// place is then left within <see cref="SettleMs"/> of that override, the value
    /// put back is the one the hold just overrode (the new band's own), not the
    /// stay's first record: the radio's band memory owned the setting by then.</para>
    /// </remarks>
    internal sealed class HoldSlot<T> where T : struct, IEquatable<T>
    {
        /// <summary>How long a put-back after leaving waits for band memory.</summary>
        public const long SettleMs = 2_000;

        /// <summary>How many raises past the limit, inside <see cref="WarWindowMs"/>, end the hold for the stay.</summary>
        public const int WarRaises = 3;

        /// <summary>The write-war guard's window.</summary>
        public const long WarWindowMs = 10_000;

        /// <summary>Raises this close together count as one: a filter arrives as two
        /// edges in one status line, each its own report, and both are one change.</summary>
        public const long WarCoalesceMs = 500;

        private readonly string _name;
        private T? _displaced;
        private T? _lastWritten;
        private T? _recentOverride;
        private T? _pendingFrom;
        private long _recentOverrideMs;
        private long? _leftAtMs;
        private readonly Queue<long> _raises = new();
        private long? _lastWriteMs;
        private long _lastRaiseMs;   // the last raise the guard counted
        private bool _gaveUp;
        private bool _cannotHoldSaid;

        public HoldSlot(string name) => _name = name;

        /// <summary>Whether a displaced value is recorded (a stay is in progress).</summary>
        public bool Holding => _displaced.HasValue;

        /// <summary>The value the hold displaced in this stay, if any.</summary>
        public T? Displaced => _displaced;

        /// <summary>The value the hold last wrote in this stay, if any.</summary>
        public T? LastWritten => _lastWritten;

        /// <summary>The guard ended the hold for this stay.</summary>
        public bool GaveUp => _gaveUp;

        /// <summary>
        /// One evaluation. <paramref name="reported"/> is the radio's value, or
        /// null when it has not really reported one; <paramref name="fit"/> the
        /// limit here, or null for none (the place positively known to be
        /// uncapped); <paramref name="raised"/> true when this evaluation was
        /// caused by an unmarked report of this setting.
        /// </summary>
        public HoldOutcome<T> Evaluate(T? reported, Func<T, T>? fit, bool changesAllowed, bool raised, long nowMs)
        {
            if (reported is not T v) return Out(HoldStep.None, null, "not reported yet; nothing done");
            return fit == null ? Uncapped(v, changesAllowed, nowMs) : Capped(v, fit, changesAllowed, raised, nowMs);
        }

        /// <summary>The connection ended: the record is the session's only.</summary>
        public void Drop()
        {
            _displaced = null; _lastWritten = null; _recentOverride = null; _leftAtMs = null; _pendingFrom = null; _lastWriteMs = null;
            _raises.Clear(); _gaveUp = false; _cannotHoldSaid = false;
        }

        private HoldOutcome<T> Capped(T v, Func<T, T> fit, bool changesAllowed, bool raised, long nowMs)
        {
            _leftAtMs = null;
            T fitted = fit(v);
            if (!fitted.Equals(v))
            {
                // Above the limit.
                if (raised && _lastWritten.HasValue)
                {
                    if (_raises.Count == 0 || nowMs - _lastRaiseMs >= WarCoalesceMs)
                    {
                        _raises.Enqueue(nowMs);
                        _lastRaiseMs = nowMs;
                    }
                    while (_raises.Count > 0 && nowMs - _raises.Peek() > WarWindowMs) _raises.Dequeue();
                    if (!_gaveUp && _raises.Count >= WarRaises)
                    {
                        _gaveUp = true;
                        return Out(HoldStep.GaveUp, null, _raises.Count + " raises past the limit inside "
                            + WarWindowMs + " ms; the hold stops writing for the rest of this stay");
                    }
                }
                if (_gaveUp) return Out(HoldStep.None, null, "above the limit, the hold gave up for this stay");
                if (!changesAllowed)
                {
                    if (_cannotHoldSaid) return Out(HoldStep.None, null, "above the limit; the radio allows no changes (said already)");
                    _cannotHoldSaid = true;
                    return Out(HoldStep.CannotHold, null, "above the limit; the radio allows no changes, so nothing is written");
                }
                // Our write is still on its way: the radio reports what it reported
                // when the hold wrote, and nothing new has been said. Not lowered
                // again, and not said again.
                if (!raised && _lastWritten.HasValue && fitted.Equals(_lastWritten.Value)
                    && _pendingFrom.HasValue && v.Equals(_pendingFrom.Value))
                    return Out(HoldStep.None, null, "lowering " + v + " to " + fitted + " already on its way");
                if (raised && _lastWritten.HasValue && fitted.Equals(_lastWritten.Value)
                    && _lastWriteMs.HasValue && nowMs - _lastWriteMs.Value < WarCoalesceMs)
                {
                    _pendingFrom = v;
                    return Out(HoldStep.Rewritten, fitted, "rewrote " + fitted + " over " + v + ", the rest of the same change");
                }
                if (!_displaced.HasValue) _displaced = v;
                if (raised && _lastWritten.HasValue) { _recentOverride = v; _recentOverrideMs = nowMs; }
                _lastWritten = fitted;
                _lastWriteMs = nowMs;
                _pendingFrom = v;
                return Out(HoldStep.Lowered, fitted, "lowered " + v + " to " + fitted + (raised ? " (an unmarked report)" : ""));
            }

            // Inside the limit.
            if (!_displaced.HasValue) return Out(HoldStep.None, null, "inside the limit");
            if (!_lastWritten.HasValue || !v.Equals(_lastWritten.Value))
            {
                var was = _displaced;
                ForgetStay();
                return Out(HoldStep.None, null, "reported " + v + ", not what the hold wrote; record of " + was + " dropped");
            }
            T relaxed = fit(_displaced.Value);
            if (relaxed.Equals(v)) return Out(HoldStep.None, null, "held at " + v);
            if (!changesAllowed) return Out(HoldStep.None, null, "the limit rose; the radio allows no changes, so nothing is written");
            _lastWritten = relaxed;
            _lastWriteMs = nowMs;
            var outcome = Out(HoldStep.Relaxed, relaxed, "the limit rose; " + v + " back to " + relaxed + " of the " + _displaced + " displaced");
            if (relaxed.Equals(_displaced.Value)) ForgetStay();
            return outcome;
        }

        private HoldOutcome<T> Uncapped(T v, bool changesAllowed, long nowMs)
        {
            // The stay is over: the guard and the said-once flags go with it.
            _raises.Clear(); _gaveUp = false; _cannotHoldSaid = false;
            if (!_displaced.HasValue) return Out(HoldStep.None, null, "no limit, nothing taken");
            if (_leftAtMs == null) _leftAtMs = nowMs;
            if (nowMs - _leftAtMs.Value < SettleMs)
                return Out(HoldStep.Settling, null, "left the limit; waiting " + SettleMs + " ms for band memory");

            T back = _displaced.Value;
            if (_recentOverride.HasValue && _leftAtMs.Value - _recentOverrideMs <= SettleMs)
                back = _recentOverride.Value;   // band memory arrived before the frequency did
            bool ours = _lastWritten.HasValue && v.Equals(_lastWritten.Value);
            ForgetStay();
            if (!ours) return Out(HoldStep.None, null, "reported " + v + ", not what the hold wrote; nothing put back");
            if (back.Equals(v)) return Out(HoldStep.None, null, "already at " + v);
            if (!changesAllowed) return Out(HoldStep.None, null, "the radio allows no changes; " + back + " not put back");
            return Out(HoldStep.PutBack, back, "put back " + back);
        }

        /// <summary>The settle ends at this time, for the caller's timer; null when not settling.</summary>
        public long? SettlesAtMs => _leftAtMs.HasValue && _displaced.HasValue ? _leftAtMs.Value + SettleMs : null;

        private void ForgetStay()
        {
            _displaced = null; _lastWritten = null; _recentOverride = null; _leftAtMs = null; _pendingFrom = null; _lastWriteMs = null;
        }

        private HoldOutcome<T> Out(HoldStep step, T? write, string trace) =>
            new(step, write, _displaced, _name + ": " + trace);
    }
}
