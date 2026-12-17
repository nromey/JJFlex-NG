#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios;

public partial class FlexBase
{
    // ── Every release of our own carrier meets in one place (#1442, #1419, repair round 7) ──
    //
    // Codex's re-check of round 6 found the question "is that another
    // station's carrier?" asked at the bytes only for the two tune refusal
    // OFFs that round repaired. The send release, the owned MOX release at
    // a teardown or a controller's close, the teardown's own tune OFF and
    // the clear of our own CW queue asked it at the transport's admission
    // only, so a report naming another station that landed between the
    // admission and the bytes let our xmit 0, tune 0 or CW clear onto the
    // wire over that station's carrier. Fixing each route in turn found the
    // fault one route further out every round, so the question is now asked
    // where every one of them already goes:
    //
    // - StepOnPinnedTarget with unkeyOfOurs (the only way to make a pinned
    //   write that contention never refuses) asks AnotherStationsCarrier
    //   itself, before the step, at the transport's admission under its
    //   dispatch gate and under its write gate just before the bytes,
    //   whatever its caller passes. A caller cannot leave it out.
    // - ReleaseOwnCarrier is the one helper every own-carrier release and
    //   clear uses. A release refused because another station is
    //   transmitting is OWED, not forgotten: it is queued again when the
    //   radio next reports, on that connection, that no other station's
    //   carrier is up, unless a newer key or tune of ours has been asked
    //   since (which it would otherwise cut).
    // - The question needs more than a leftover handle (Codex's note): a
    //   radio that names another client but reports receive (READY,
    //   RECEIVE or NOT_READY) has no carrier of anyone's up, so our release
    //   goes. A handle the radio has not replaced since another station's
    //   transmission ended can therefore hold our release only while the
    //   radio still reports a key, and the owed retry sends it at the next
    //   report that does not.

    /// <summary>
    /// Why an unkey of our own must leave the carrier alone, or null: the
    /// radio names another client as its transmitter AND does not report
    /// receive. A foreign handle with the interlock at READY, RECEIVE or
    /// NOT_READY is a leftover from a transmission that has ended, so no one
    /// else's carrier is up and our release may go. Reads two cached values;
    /// no I/O, no locks, so it may be asked under the transport's gates.
    /// </summary>
    internal string? AnotherStationsCarrier(Radio radio)
    {
        uint txClient = radio.TXClientHandle;
        if (txClient == 0 || txClient == clientHandle) return null;
        var state = radio.InterlockState;
        if (state is InterlockState.Receive or InterlockState.Ready or InterlockState.NotReady) return null;
        return "another client (0x" + txClient.ToString("X8") + ") is the one transmitting now (interlock "
            + state + "), and its carrier is not ours to unkey";
    }

    /// <summary>
    /// A release of our own carrier, or the clear of our own CW queue: pinned
    /// to <paramref name="radio"/> and <paramref name="connection"/>, an
    /// unkey of ours (never refused by contention), and refused by a positive
    /// "another station is transmitting", asked before
    /// <paramref name="before"/>, at the transport's admission and at the
    /// bytes (<see cref="StepOnPinnedTarget"/>). Null when the step ran and
    /// the transport refused none of its writes; otherwise why not. When the
    /// refusal was another station's carrier and <paramref name="again"/> is
    /// given, the release is owed (<see cref="OweOwnRelease"/>).
    /// </summary>
    /// <param name="before">The caller's own question before the write (an identity trace); null for none.</param>
    /// <param name="write">The write itself, run inside the pinned step.</param>
    /// <param name="stillOwed">Asked when the retry would be queued AND again when it runs on the command queue: false once a newer key or tune of ours, or an OFF by another route, has made this release unnecessary or harmful. A newer key asked after the run's question is queued behind this release, so its ON follows our OFF. Reads only.</param>
    /// <param name="again">Runs this same release again, from the top, on the command queue's thread.</param>
    private string? ReleaseOwnCarrier(Radio? radio, object? connection, string what, Func<string?>? before, Action write,
        Func<bool>? stillOwed = null, Action? again = null)
    {
        string? refused = StepOnPinnedTargetCore(radio, connection, () =>
            {
                string? why = before?.Invoke();
                if (why != null) return why;
                write();
                return null;
            }, null, null, unkeyOfOurs: true, null, out bool anotherStation);
        if (refused != null && anotherStation)
        {
            Interlocked.Increment(ref OwnReleasesRefusedForAnotherStation);
            if (again != null && stillOwed != null && radio != null && connection is CommandConnection c)
                OweOwnRelease(radio, c, what, stillOwed, again);
            else
                Tracing.TraceLine("OwnRelease: " + what + " not sent - " + refused, TraceLevel.Warning);
        }
        return refused;
    }

    /// <summary>For tests and traces: own releases refused because another station was transmitting.</summary>
    internal int OwnReleasesRefusedForAnotherStation;

    /// <summary>For tests and traces: owed own releases queued again once no other station's carrier was reported.</summary>
    internal int OwedOwnReleasesQueuedAgain;

    private sealed class OwedRelease
    {
        public OwedRelease(Radio radio, CommandConnection connection, string what, Func<bool> stillOwed, Action again)
        { Radio = radio; Connection = connection; What = what; StillOwed = stillOwed; Again = again; }
        public Radio Radio { get; }
        public CommandConnection Connection { get; }
        public string What { get; }
        public Func<bool> StillOwed { get; }
        public Action Again { get; }
    }

    private readonly object _owedReleaseGate = new();
    private readonly List<OwedRelease> _owedReleases = new();
    private Action<CommandConnection>? _owedReleaseWatch;

    /// <summary>Own releases owed now, waiting for the radio to report no other station's carrier. For tests and traces.</summary>
    internal int OwedOwnReleases { get { lock (_owedReleaseGate) return _owedReleases.Count; } }

    /// <summary>
    /// A release of ours that another station's carrier refused is owed: it is
    /// queued again (<paramref name="again"/>) the first time the radio
    /// reports, on <paramref name="connection"/>, an interlock state with no
    /// other station's carrier up, if <paramref name="stillOwed"/> still holds
    /// then. The retry asks every question again at its own write, so it can
    /// be owed again. Dropped when the connection ends or changes.
    /// </summary>
    private void OweOwnRelease(Radio radio, CommandConnection connection, string what, Func<bool> stillOwed, Action again)
    {
        lock (_owedReleaseGate)
        {
            _owedReleases.Add(new OwedRelease(radio, connection, what, stillOwed, again));
            if (_owedReleaseWatch == null)
            {
                Action<CommandConnection> watch = OwedReleasesHear;
                _owedReleaseWatch = watch;
                InterlockReports.Reported += watch;
            }
        }
        Tracing.TraceLine("OwnRelease: " + what + " was refused because another station is transmitting; it is owed, and goes"
            + " when the radio next reports that no other station's carrier is up, unless a newer key of ours comes first",
            TraceLevel.Warning);
    }

    /// <summary>
    /// The radio reported its interlock on <paramref name="reported"/>
    /// (raised on the transport's reader, after the line was parsed and
    /// recorded): every release owed on that connection whose other station
    /// is no longer reported is queued again, and asks whether it is still
    /// owed once more when it runs. Only reads and queues.
    /// </summary>
    private void OwedReleasesHear(CommandConnection reported)
    {
        List<OwedRelease>? due = null;
        lock (_owedReleaseGate)
        {
            for (int i = _owedReleases.Count - 1; i >= 0; i--)
            {
                var owed = _owedReleases[i];
                bool dead = !ReferenceEquals(theRadio, owed.Radio)
                    || !ReferenceEquals(owed.Radio.CurrentCommandConnection, owed.Connection)
                    || owed.Connection.State != CommandConnectionState.Connected;
                if (dead) { _owedReleases.RemoveAt(i); continue; }
                if (!ReferenceEquals(owed.Connection, reported) || AnotherStationsCarrier(owed.Radio) != null) continue;
                _owedReleases.RemoveAt(i);
                bool still;
                try { still = owed.StillOwed(); }
                catch { still = false; }
                if (still) (due ??= new List<OwedRelease>()).Add(owed);
            }
            if (_owedReleases.Count == 0) StopOwedReleaseWatchLocked();
        }
        if (due == null) return;
        // Oldest first, as they were owed.
        for (int i = due.Count - 1; i >= 0; i--)
        {
            var owed = due[i];
            Interlocked.Increment(ref OwedOwnReleasesQueuedAgain);
            Tracing.TraceLine("OwnRelease: no other station's carrier is reported now; " + owed.What + " is queued again",
                TraceLevel.Info);
            bool queued = q != null && q.Enqueue((FunctionDel)(() =>
            {
                // Asked again at its run: a newer key queued before this retry
                // was queued is never cut by it, and one asked after this
                // question is queued behind it, so its ON follows our OFF.
                bool still;
                try { still = owed.StillOwed(); }
                catch { still = false; }
                if (!still)
                {
                    Tracing.TraceLine("OwnRelease: " + owed.What + " is no longer owed at its run (a newer key of ours, or our own off"
                        + " by another route, came first); not sent", TraceLevel.Info);
                    return;
                }
                owed.Again();
            }), "owed own release (" + owed.What + ")");
            if (!queued)
                Tracing.TraceLine("OwnRelease: " + owed.What + " could not be queued again; the command queue is closed",
                    TraceLevel.Warning);
        }
    }

    private void StopOwedReleaseWatchLocked()
    {
        var watch = _owedReleaseWatch;
        _owedReleaseWatch = null;
        if (watch != null) InterlockReports.Reported -= watch;
    }

    /// <summary>Every owed release is forgotten (the rig is going away).</summary>
    private void ForgetOwedOwnReleases()
    {
        lock (_owedReleaseGate)
        {
            _owedReleases.Clear();
            StopOwedReleaseWatchLocked();
        }
    }
}
