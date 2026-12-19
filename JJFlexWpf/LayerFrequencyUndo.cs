using System;
using System.Collections.Generic;
using System.Diagnostics;
using JJTrace;
using Radios;

namespace JJFlexWpf;

/// <summary>
/// What a JJ key layer's Escape may put back of the frequency, and what
/// became of it (#1429, the steps 6 to 8 repair round, repair 3; the layers
/// check's blockers). The tuning layer (JJ key T) and the band layer (JJ key
/// B) each hold one.
/// </summary>
/// <remarks>
/// <para>Until this round both layers kept only the slice's position and a
/// number: Escape compared the number with the slice's frequency now and wrote
/// it back whenever they differed, and said "reverted" as soon as the write was
/// admitted. So Escape overwrote a move another client made while the layer
/// was open, could write the old number onto a slice that had replaced the
/// first at the same position, and claimed success for a write the radio then
/// refused or never answered.</para>
/// <para>Now: the target is the one <see cref="FlexBase.TuningTargetToken"/>
/// names at opening; only the layer's own admitted tunes count as something
/// to put back (<see cref="FreqOutHandlers.OwnTunes"/>, counted around each of
/// the layer's keys); a slice that has since moved to a frequency the layer
/// never asked for is left there; and the restore waits for the radio's answer
/// through <see cref="FlexBase.TuneAwaitingAnswer"/>, as a typed frequency
/// does, so "put back" is said only on the radio's acknowledgement.</para>
/// <para>Leaving another client's move alone, rather than putting the layer's
/// opening frequency back over it, is a builder's choice for Noel.</para>
/// <para><b>Repair round 2, repair 2 (the layers recheck's blocker 1).</b> The
/// numbers the layer asked for were not proof that it set the frequency now
/// on the slice: after two steps, another client stepping back to the first
/// step's number passed, and so did another client tuning to the number of a
/// step the radio had refused. So the layer now keeps its own REQUESTS, each
/// with its fate (<see cref="FlexBase.TuneRequest"/>), and a mark on the exact
/// slice it tunes (<see cref="FlexBase.FrequencyProvenanceMark"/>). No
/// clock is consulted.</para>
/// <para><b>Repair round 3, repair 1 (the layers recheck's blocker 1).</b> A
/// frequency status is never the answer to a request of ours: the radio sends
/// the tuning client only its sequence-bearing reply, and every other client
/// the status (MIGRATION.md item 26). So Escape leaves the slice alone when,
/// since the mark: any status moved it, whatever its number; a tune of ours
/// from another door (the typed box) was made on it; or it no longer stands
/// on the layer's latest request still pending or accepted. A refused request
/// never counts, and one whose fate is Unknown (dropped from the bounded
/// table, or outstanding at a connection fall) never qualifies.</para>
/// </remarks>
internal sealed class LayerFrequencyUndo
{
    /// <summary>What became of the frequency on Escape.</summary>
    internal enum Back
    {
        /// <summary>The layer moved nothing, or the slice is already where it opened: nothing written.</summary>
        Unchanged,
        /// <summary>The slice the layer opened on is no longer the one tuned: nothing written.</summary>
        TargetChanged,
        /// <summary>The slice has moved since, to a frequency the layer never asked for: nothing written.</summary>
        MovedElsewhere,
        /// <summary>The restore was sent; the radio's answer says the rest.</summary>
        Waiting,
        /// <summary>The radio acknowledged the restore.</summary>
        Accepted,
        /// <summary>The restore was refused, here (a locked slice, transmitting) or by the radio.</summary>
        Refused,
        /// <summary>No answer from the radio within the bound; a later answer is still said.</summary>
        NoAnswerYet,
        /// <summary>An answer that is no longer about the radio and slice the window holds: not said.</summary>
        Stale,
    }

    private readonly FlexBase _rig;
    private readonly FreqOutHandlers _tuning;
    private readonly FlexBase.TuneTarget _target;
    private object _token = null!;
    private object _mark = null!;
    private ulong? _openHz;
    private readonly List<FlexBase.TuneRequest> _own = new();
    /// <summary>An own tune whose request the rig did not name: nothing can vouch for it.</summary>
    private bool _ownUnvouched;

    /// <param name="rig">The rig the layer opened on.</param>
    /// <param name="tuning">The window's tuning handlers, whose own tunes are counted.</param>
    /// <param name="target">The slice the layer's keys tune: the shown frequency for the tuning layer, the receive slice for the band layer.</param>
    internal LayerFrequencyUndo(FlexBase rig, FreqOutHandlers tuning, FlexBase.TuneTarget target)
    {
        _rig = rig;
        _tuning = tuning;
        _target = target;
        Seed();
    }

    private void Seed()
    {
        _token = _rig.TuningTargetToken();
        _mark = _rig.FrequencyProvenanceMark(_target);
        _openHz = _tuning.FrequencyOf(_target);
        _own.Clear();
        _ownUnvouched = false;
    }

    /// <summary>The frequency Escape would put back, or null with nothing to compare.</summary>
    internal ulong? OpenHz => _openHz;

    /// <summary>
    /// Run one of the layer's keys, noting a tune it made as the layer's own.
    /// </summary>
    internal bool Key(Func<bool> run)
    {
        long before = _tuning.OwnTunes;
        bool handled = run();
        foreach (var request in _tuning.OwnTuneRequestsSince(before))
        {
            if (request == null) _ownUnvouched = true;
            else _own.Add(request);
        }
        return handled;
    }

    /// <summary>
    /// After a Shift+letter jump inside the layer: when it reached another
    /// slice, what was done on the old one stays and the new one starts here
    /// (the audio layer's rule).
    /// </summary>
    internal void AfterSliceJump()
    {
        if (!Equals(_rig.TuningTargetToken(), _token)) Seed();
    }

    /// <summary>
    /// Escape's frequency part. Writes only when the layer itself moved the
    /// slice, the slice is still the one it opened on, and it is still on a
    /// frequency of the layer's latest request the radio has not refused, with
    /// no status report moving it and no tune of ours from another door since
    /// the layer opened (repair round 3, repair 1).
    /// <paramref name="later"/> is called on the window's thread with the
    /// radio's answer when it is not known at once.
    /// </summary>
    internal Back PutBack(Action<Back> later)
    {
        if ((_own.Count == 0 && !_ownUnvouched) || _openHz is not ulong hz) return Back.Unchanged;
        if (!Equals(_rig.TuningTargetToken(), _token))
        {
            Tracing.TraceLine("LayerFrequencyUndo: the slice changed since the layer opened; nothing put back", TraceLevel.Info);
            return Back.TargetChanged;
        }
        if (_rig.ReportedFromElsewhereSince(_mark))
        {
            Tracing.TraceLine("LayerFrequencyUndo: the radio reported the slice moved since the layer opened"
                + " (a status is never our own receipt); left where it is", TraceLevel.Info);
            return Back.MovedElsewhere;
        }
        long others = _rig.OtherRequestsSince(_mark, _own);
        if (_ownUnvouched || others != 0)
        {
            Tracing.TraceLine("LayerFrequencyUndo: " + (_ownUnvouched ? "a tune of the layer's the rig did not name"
                : others + " tune(s) of ours from another door") + " since the layer opened; left where it is", TraceLevel.Info);
            return Back.MovedElsewhere;
        }
        ulong? now = _tuning.FrequencyOf(_target);
        if (now == hz) return Back.Unchanged;
        // The layer's most recent request the radio has not refused, and whose
        // fate is known, must be what stands (repair round 3, repair 1).
        var latest = _own.FindLast(r => r.Fate != FlexBase.RequestFate.Refused);
        if (now is not ulong n || latest == null || latest.Fate == FlexBase.RequestFate.Unknown || latest.Hz != n)
        {
            Tracing.TraceLine("LayerFrequencyUndo: the slice is on " + now + ", not the layer's latest request still"
                + " pending or accepted (" + (latest?.ToString() ?? "none") + "); left there", TraceLevel.Info);
            return Back.MovedElsewhere;
        }

        // An answer given inside the call (refused before sending) is said
        // with Escape; any other comes later, on the window's thread. One gate,
        // so an answer racing the call's return is neither lost nor said twice.
        var gate = new object();
        Back? atOnce = null;
        bool sending = true;
        lock (gate)
        {
            _rig.TuneAwaitingAnswer(hz, _target, (answer, tune) =>
            {
                Back back = answer switch
                {
                    FlexBase.TuneAnswer.Accepted => Back.Accepted,
                    FlexBase.TuneAnswer.NoAnswerYet => Back.NoAnswerYet,
                    _ => Back.Refused,
                };
                if (tune != null && tune.WhyNoLongerCurrent(answer) is string why)
                {
                    Tracing.TraceLine("LayerFrequencyUndo: the radio's " + answer + " is not said - " + why, TraceLevel.Info);
                    back = Back.Stale;
                }
                lock (gate)
                {
                    if (sending) { atOnce = back; return; }
                }
                _tuning.OnWindowThread(() =>
                {
                    // Checked again as the window delivers it (repair round 2,
                    // repair 3), as the typed entry does: the window's radio, the
                    // request, and for an acceptance the slice's frequency and
                    // the selection. The visit is the caller's to check.
                    Back delivered = back;
                    if (delivered != Back.Stale && tune != null && _tuning.TuneAnswerStaleNow(tune, answer) is string late)
                    {
                        Tracing.TraceLine("LayerFrequencyUndo: the radio's " + answer + " is not said - " + late
                            + " (at delivery)", TraceLevel.Info);
                        delivered = Back.Stale;
                    }
                    if (delivered == Back.Accepted) _tuning.InitializeBandTracking(hz);
                    later(delivered);
                });
            });
            sending = false;
        }
        if (atOnce is Back known)
        {
            if (known == Back.Accepted) _tuning.InitializeBandTracking(hz);
            return known;
        }
        return Back.Waiting;
    }
}
