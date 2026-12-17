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
    internal readonly record struct HoldOutcome<T>(HoldStep Step, T? Write, T? Displaced, string Trace) where T : struct
    {
        /// <summary>The write's ticket, for <see cref="HoldSlot{T}.WriteNotLanded"/>; 0 with no write.</summary>
        public long Ticket { get; init; }
    }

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
    /// stay's first record: the radio's band memory owned the setting by then.
    /// That override is kept even when it arrives inside <see cref="WarCoalesceMs"/>
    /// of the hold's write, where it is not said again: coalescing the speech must
    /// not erase the evidence (repair round 1, item 3).</para>
    /// <para><b>Band memory arriving after the frequency.</b> A report after leaving
    /// is the next place's own, even when it equals what the hold wrote; the put-back
    /// is then dropped. Only the radio's echo of the hold's own write (the same value
    /// inside <see cref="WarCoalesceMs"/> of it) is not such a report. Both rules
    /// apply to an atomic setting only (a power); a filter's edges arrive one at a
    /// time and a half-echoed pair proves nothing.</para>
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
        private readonly bool _atomicReports;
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
        private bool _foreignSinceLeft;

        // The stay as it stood before and after the last write decision (repair
        // round 2, items 1 and 3): a write that never lands (withheld at its run,
        // refused, unanswered) gives its record back, so a put-back queued and then
        // withheld does not lose what the hold took, and a lowering withheld leaves
        // no "already on its way" marker standing.
        private long _tickets;
        private Stay? _beforeWrite, _afterWrite;

        // A write the radio REFUSED or never answered, and the reading it was made
        // from: not asked again from that same reading, so a radio that keeps
        // refusing is not sent the same write on every evaluation. Anything new
        // (a report of this setting, a different limit, changes allowed again)
        // asks afresh.
        private T? _refusedWrite, _refusedFrom;

        // The last write decision's value and the reading it was made from.
        private T? _ticketWrite, _ticketFrom;

        // Whether the caller reports each write as it is sent (a filter, repair round
        // 2, item 9), and the last value that went out this stay: a report of the value
        // the hold decided, before any write of that value went out, is not the hold's
        // own write landing, it is someone else's choice, and the record goes with it.
        private readonly bool _tracksSends;
        private T? _sent;

        private bool RefusedBefore(T write, T from, bool raised) =>
            !raised && _refusedWrite is T w && _refusedFrom is T f && w.Equals(write) && f.Equals(from);

        /// <summary>The radio allows changes again, or something else changed what it
        /// may accept: a write it refused may be asked again.</summary>
        public void AskRefusedAgain() { _refusedWrite = null; _refusedFrom = null; }

        private readonly record struct Stay(T? Displaced, T? LastWritten, T? RecentOverride, T? PendingFrom,
            long RecentOverrideMs, long? LeftAtMs, long? LastWriteMs, bool ForeignSinceLeft);

        private Stay Now() => new(_displaced, _lastWritten, _recentOverride, _pendingFrom, _recentOverrideMs, _leftAtMs, _lastWriteMs, _foreignSinceLeft);

        private void Restore(Stay s)
        {
            _displaced = s.Displaced; _lastWritten = s.LastWritten; _recentOverride = s.RecentOverride; _pendingFrom = s.PendingFrom;
            _recentOverrideMs = s.RecentOverrideMs; _leftAtMs = s.LeftAtMs; _lastWriteMs = s.LastWriteMs; _foreignSinceLeft = s.ForeignSinceLeft;
        }

        /// <param name="name">The setting, for the trace.</param>
        /// <param name="atomicReports">Each report is a whole value, as a power is. A
        /// filter is not: its two edges arrive as two reports, so a pair inside
        /// <see cref="WarCoalesceMs"/> of a write may be half the radio's echo of that
        /// write, and is no evidence of anything else. Only an atomic slot reads such
        /// a report as provenance (repair round 1, item 3).</param>
        /// <param name="tracksSends">The caller calls <see cref="WriteSent"/> as each write
        /// goes out (repair round 2, item 9).</param>
        public HoldSlot(string name, bool atomicReports = true, bool tracksSends = false)
        {
            _name = name;
            _atomicReports = atomicReports;
            _tracksSends = tracksSends;
        }

        /// <summary>A write of <paramref name="value"/> went out to the radio (only for a
        /// slot made with tracksSends). A report of the value before this is not the
        /// hold's own write.</summary>
        public void WriteSent(T value) => _sent = value;

        /// <summary>Whether a displaced value is recorded (a stay is in progress).</summary>
        public bool Holding => _displaced.HasValue;

        /// <summary>The value the hold displaced in this stay, if any.</summary>
        public T? Displaced => _displaced;

        /// <summary>The value the hold last wrote in this stay, if any.</summary>
        public T? LastWritten => _lastWritten;

        /// <summary>
        /// The pair this stay displaced, <paramref name="recorded"/>, is itself what an
        /// earlier stay narrowed the operator's <paramref name="original"/> to, and that
        /// is still owed (repair round 4, item 4): the stay displaced the original,
        /// one continuous obligation, so leaving gives back the original and not the
        /// earlier narrowing. Only while the stay's record still reads
        /// <paramref name="recorded"/>; a write decision just made keeps its record for
        /// <see cref="WriteNotLanded"/>. True when it changed the record.
        /// </summary>
        public bool CarryOriginal(T recorded, T original)
        {
            if (_displaced is not T d || !d.Equals(recorded) || d.Equals(original)) return false;
            bool tracked = _afterWrite is Stay a && a.Equals(Now());
            _displaced = original;
            if (tracked) _afterWrite = Now();
            return true;
        }

        /// <summary>The guard ended the hold for this stay.</summary>
        public bool GaveUp => _gaveUp;

        /// <summary>
        /// One evaluation. <paramref name="reported"/> is the radio's value, or
        /// null when it has not really reported one; <paramref name="fit"/> the
        /// limit here, or null for none (the place positively known to be
        /// uncapped); <paramref name="raised"/> true when this evaluation was
        /// caused by an unmarked report of this setting.
        /// </summary>
        /// <remarks><paramref name="fit"/> returning null means nothing lawful fits the
        /// value here (a filter with no part inside the window): nothing is written,
        /// the stay is kept, and the place is not counted as left.
        /// <para><paramref name="moved"/> false says the limit changed where the setting
        /// already is (the operator saved a new figure while staying in the segment):
        /// that is not a move, so a higher limit gives nothing back. With the segment
        /// hold at 80 to 9, saving 15 while in the segment writes nothing; a lower
        /// figure is still held. Only a move into another capped place relaxes
        /// (B2 piece 8c).</para></remarks>
        /// <para><paramref name="judged"/>, when given, is what a capped place judges in
        /// place of <paramref name="reported"/> (the highest the setting may be at), and
        /// <paramref name="givesBack"/> what a lowering records to give back (the value
        /// the radio was confirmed at): repair round 5, item 3. A departure always reads
        /// <paramref name="reported"/>.</para>
        /// <para><paramref name="wholeReport"/>: the evaluation comes from a whole report of
        /// a setting whose parts arrive as separate reports (a filter's two edges), so its
        /// value is a choice. After leaving, a whole report of anything but what the hold
        /// wrote ends the stay at once with nothing to put back, even if the setting later
        /// returns to what the hold wrote inside the settle (repair round 5, item 6).</para>
        public HoldOutcome<T> Evaluate(T? reported, Func<T, T?>? fit, bool changesAllowed, bool raised, long nowMs,
            bool moved = true, T? judged = null, T? givesBack = null, bool wholeReport = false)
        {
            if (reported is not T v) return Out(HoldStep.None, null, "not reported yet; nothing done");
            return fit == null ? Uncapped(v, changesAllowed, raised, nowMs, wholeReport)
                : Capped(judged ?? v, givesBack ?? v, fit, changesAllowed, raised, nowMs, moved);
        }

        /// <summary>The connection ended: the record is the session's only.</summary>
        public void Drop()
        {
            _displaced = null; _lastWritten = null; _recentOverride = null; _leftAtMs = null; _pendingFrom = null; _lastWriteMs = null;
            _raises.Clear(); _gaveUp = false; _cannotHoldSaid = false; _foreignSinceLeft = false;
            _beforeWrite = null; _afterWrite = null; _sent = null;
            AskRefusedAgain();
        }

        /// <summary>
        /// The write of <paramref name="ticket"/> never reached the radio as decided:
        /// withheld at its run, refused, or not answered (repair round 2, items 1
        /// and 3). When nothing has touched the stay since that decision, the stay
        /// goes back to how it stood before it, so the next evaluation decides
        /// afresh: a lowering is written again rather than read as on its way, and
        /// a put-back's record is kept rather than forgotten. Anything newer owns
        /// the record otherwise, and it is left alone. Returns the trace.
        /// </summary>
        /// <param name="refused">The radio refused the write or never answered it (as
        /// against a write withheld before it was sent): the same write is not asked
        /// again from the same reading until something changes.</param>
        public string WriteNotLanded(long ticket, bool refused = false)
        {
            if (ticket == 0 || ticket != _tickets || _beforeWrite is not Stay before)
                return _name + ": a write that did not land was not the last one; the record is left alone";
            if (_afterWrite is not Stay after || !after.Equals(Now()))
            {
                _beforeWrite = null; _afterWrite = null;
                return _name + ": a write that did not land, but the record has moved on since; left alone";
            }
            T? wrote = _ticketWrite, from = _ticketFrom;
            Restore(before);
            _beforeWrite = null; _afterWrite = null;
            if (refused && wrote is T w && from is T f) { _refusedWrite = w; _refusedFrom = f; }
            return _name + ": a write that did not land; the record is back as it stood before it"
                + (refused ? " (not asked again from the same reading)" : "");
        }

        private HoldOutcome<T> Capped(T v, T confirmed, Func<T, T?> fit, bool changesAllowed, bool raised, long nowMs, bool moved)
        {
            var before = Now();
            _leftAtMs = null;
            if (fit(v) is not T fitted)
                return Out(HoldStep.None, null, "nothing lawful fits " + v + " here; nothing written, the stay kept");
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
                    // Not said again, but still evidence: a whole value that arrives
                    // here is something else's choice (the next band's memory, as a
                    // rule), and it is what a put-back soon after must give back,
                    // not the stay's first record (Codex, repair round 1, item 3:
                    // a destination report 200 ms after the write was forgotten,
                    // and 80 was later written into the next band over its 20).
                    if (_atomicReports) { _recentOverride = confirmed; _recentOverrideMs = nowMs; }
                    _pendingFrom = v;
                    return Wrote(before, Out(HoldStep.Rewritten, fitted, "rewrote " + fitted + " over " + v + ", the rest of the same change"), v);
                }
                if (RefusedBefore(fitted, v, raised))
                    return Out(HoldStep.None, null, "lowering " + v + " to " + fitted + " was refused by the radio; not asked again until something changes");
                // What is given back is what the radio was confirmed at, never a
                // possibility (repair round 5, item 3).
                if (!_displaced.HasValue) _displaced = confirmed;
                if (raised && _lastWritten.HasValue) { _recentOverride = confirmed; _recentOverrideMs = nowMs; }
                _lastWritten = fitted;
                _lastWriteMs = nowMs;
                _pendingFrom = v;
                return Wrote(before, Out(HoldStep.Lowered, fitted, "lowered " + v + " to " + fitted + (raised ? " (an unmarked report)" : "")), v);
            }

            // Inside the limit.
            if (!_displaced.HasValue) return Out(HoldStep.None, null, "inside the limit");
            if (!_lastWritten.HasValue || !v.Equals(_lastWritten.Value))
            {
                var was = _displaced;
                ForgetStay();
                return Out(HoldStep.None, null, "reported " + v + ", not what the hold wrote; record of " + was + " dropped");
            }
            if (raised && _tracksSends && !(_sent is T sent && sent.Equals(v)))
            {
                // The radio reports the value the hold has decided but not yet sent:
                // someone else chose it, and the write not yet sent owns nothing.
                var was = _displaced;
                ForgetStay();
                return Out(HoldStep.None, null, "reported " + v + " before the hold's own write of it went out; someone else chose it; record of " + was + " dropped");
            }
            if (fit(_displaced.Value) is not T relaxed || relaxed.Equals(v)) return Out(HoldStep.None, null, "held at " + v);
            if (!moved) return Out(HoldStep.None, null, "the limit rose without a move; held at " + v + ", nothing given back");
            if (!changesAllowed) return Out(HoldStep.None, null, "the limit rose; the radio allows no changes, so nothing is written");
            if (RefusedBefore(relaxed, v, raised))
                return Out(HoldStep.None, null, "giving back " + relaxed + " was refused by the radio; not asked again until something changes");
            _lastWritten = relaxed;
            _lastWriteMs = nowMs;
            var outcome = Out(HoldStep.Relaxed, relaxed, "the limit rose; " + v + " back to " + relaxed + " of the " + _displaced + " displaced");
            if (relaxed.Equals(_displaced.Value)) ForgetStay();
            return Wrote(before, outcome, v);
        }

        private HoldOutcome<T> Uncapped(T v, bool changesAllowed, bool raised, long nowMs, bool wholeReport = false)
        {
            // The stay is over: the guard and the said-once flags go with it.
            _raises.Clear(); _gaveUp = false; _cannotHoldSaid = false;
            if (!_displaced.HasValue) return Out(HoldStep.None, null, "no limit, nothing taken");
            if (wholeReport && raised && !(_lastWritten is T lw && lw.Equals(v)))
            {
                var was = _displaced;
                ForgetStay();
                return Out(HoldStep.None, null, "the radio reports " + v + " whole since leaving, a choice; record of " + was + " dropped, nothing put back");
            }
            if (_leftAtMs == null) { _leftAtMs = nowMs; _foreignSinceLeft = false; }
            // A whole value reported after leaving is the next place's own (its band
            // memory), even when it equals what the hold wrote: equal value is not
            // provenance (Codex, repair round 1, item 3). Only the radio's echo of
            // the hold's own write, the same value inside WarCoalesceMs of it, is not.
            if (_atomicReports && raised)
            {
                bool echo = _lastWritten.HasValue && v.Equals(_lastWritten.Value)
                    && _lastWriteMs.HasValue && nowMs - _lastWriteMs.Value < WarCoalesceMs;
                if (!echo) _foreignSinceLeft = true;
            }
            if (nowMs - _leftAtMs.Value < SettleMs)
                return Out(HoldStep.Settling, null, "left the limit; waiting " + SettleMs + " ms for band memory"
                    + (_foreignSinceLeft ? " (a report has arrived since leaving)" : ""));

            var before = Now();
            T back = _displaced.Value;
            if (_recentOverride.HasValue && _leftAtMs.Value - _recentOverrideMs <= SettleMs)
                back = _recentOverride.Value;   // band memory arrived before the frequency did
            bool ours = _lastWritten.HasValue && v.Equals(_lastWritten.Value);
            bool foreign = _foreignSinceLeft;
            ForgetStay();
            if (foreign) return Out(HoldStep.None, null, "reported " + v + " by the radio since leaving, so something else owns it; nothing put back");
            if (!ours) return Out(HoldStep.None, null, "reported " + v + ", not what the hold wrote; nothing put back");
            if (back.Equals(v)) return Out(HoldStep.None, null, "already at " + v);
            if (!changesAllowed) return Out(HoldStep.None, null, "the radio allows no changes; " + back + " not put back");
            if (RefusedBefore(back, v, raised))
            {
                Restore(before);
                return Out(HoldStep.None, null, "putting back " + back + " was refused by the radio; not asked again until something changes");
            }
            return Wrote(before, Out(HoldStep.PutBack, back, "put back " + back), v);
        }

        /// <summary>
        /// Still in the capped place, where nothing is written (a filter with no window
        /// it can fit on 60 m): any departure begun earlier is over, so a later departure
        /// waits its own settle (repair round 2, item 9).
        /// </summary>
        public void StillInPlace() { _leftAtMs = null; _foreignSinceLeft = false; }

        /// <summary>The settle ends at this time, for the caller's timer; null when not settling.</summary>
        public long? SettlesAtMs => _leftAtMs.HasValue && _displaced.HasValue ? _leftAtMs.Value + SettleMs : null;

        private void ForgetStay()
        {
            _sent = null;
            _displaced = null; _lastWritten = null; _recentOverride = null; _leftAtMs = null; _pendingFrom = null; _lastWriteMs = null;
            _foreignSinceLeft = false;
        }

        /// <summary>A write decision: its ticket, and the stay before and after it, for <see cref="WriteNotLanded"/>.</summary>
        private HoldOutcome<T> Wrote(Stay before, HoldOutcome<T> outcome, T from)
        {
            _tickets++;
            _beforeWrite = before;
            _afterWrite = Now();
            _ticketWrite = outcome.Write;
            _ticketFrom = from;
            return outcome with { Ticket = _tickets };
        }

        private HoldOutcome<T> Out(HoldStep step, T? write, string trace) =>
            new(step, write, _displaced, _name + ": " + trace);
    }
}
