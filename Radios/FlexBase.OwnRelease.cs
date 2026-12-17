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
    /// refusal was another station's carrier, <paramref name="again"/> is
    /// given and <paramref name="stillOwed"/> holds now, the release is owed
    /// (<see cref="OweOwnRelease"/>).
    /// </summary>
    /// <param name="before">The caller's own question before the write (an identity trace); null for none.</param>
    /// <param name="write">The write itself, run inside the pinned step.</param>
    /// <param name="stillOwed">Asked when the release would be owed, when the retry would be queued AND again when it runs on the command queue: false once a newer key or tune of ours, or an OFF by another route, has made this release unnecessary or harmful. A newer key asked after the run's question is queued behind this release, so its ON follows our OFF. Reads only.</param>
    /// <param name="again">Runs this same release again, from the top, on the command queue's thread.</param>
    /// <param name="debtIdentity">What an owed release ends (repair round 8): a second debt with an equal identity on the same connection is not added. Null for none.</param>
    /// <param name="endsACarrier">True for an xmit 0 or a tune off, which an owed retry must not send over a transmission it did not ask for (repair round 8); false for the clear of our CW queue, which has its own rule.</param>
    /// <param name="transmissionsAtAsk">The rig's <see cref="TransmissionsAsked"/> when the release was asked; an owed carrier release is dropped once it moves. Negative: read it now.</param>
    private string? ReleaseOwnCarrier(Radio? radio, object? connection, string what, Func<string?>? before, Action write,
        Func<bool>? stillOwed = null, Action? again = null, object? debtIdentity = null, bool endsACarrier = true,
        long transmissionsAtAsk = -1)
    {
        // An owed retry's own question, asked at its admission and at its
        // bytes, and the moment its release was first asked (repair round 8):
        // taken once from this thread, so a release the retry's write itself
        // provokes does not inherit them.
        var retryQuestion = t_owedRetryQuestion;
        long? retryAskedAt = t_owedRetryAskedAt;
        t_owedRetryQuestion = null;
        t_owedRetryAskedAt = null;
        if (transmissionsAtAsk < 0) transmissionsAtAsk = retryAskedAt ?? TransmissionsAsked;
        bool foreignInStep = false;
        string? refused = StepOnPinnedTargetCore(radio, connection, () =>
            {
                string? why = before?.Invoke();
                if (why != null)
                {
                    // The caller's own question said no; when it said so for
                    // another station's carrier, that refusal is owed too
                    // (Codex's re-check of round 7: OurCarrierToUnkey's own
                    // "not ours" made no debt).
                    if (radio != null && AnotherStationsCarrier(radio) != null) foreignInStep = true;
                    return why;
                }
                write();
                return null;
            }, retryQuestion, null, unkeyOfOurs: true, retryQuestion, out bool anotherStation);
        anotherStation |= foreignInStep && refused != null;
        if (refused != null && anotherStation)
        {
            Interlocked.Increment(ref OwnReleasesRefusedForAnotherStation);
            bool owedNow = false;
            if (again != null && stillOwed != null && radio != null && connection is CommandConnection c)
            {
                try { owedNow = stillOwed(); }
                catch { owedNow = false; }
                if (owedNow) OweOwnRelease(radio, c, what, stillOwed, again, debtIdentity, endsACarrier, transmissionsAtAsk);
            }
            if (!owedNow)
                Tracing.TraceLine("OwnRelease: " + what + " not sent - " + refused + "; nothing of ours is left for it to end, so"
                    + " it is not owed", TraceLevel.Warning);
        }
        return refused;
    }

    /// <summary>
    /// The question an owed retry asks at its own admission and bytes (repair
    /// round 8), set by <see cref="OwedReleasesHear"/>'s queued retry around
    /// the release it runs, and read once by <see cref="ReleaseOwnCarrier"/>.
    /// </summary>
    [ThreadStatic] private static Func<string?>? t_owedRetryQuestion;

    /// <summary>The owed retry's <see cref="OwedRelease.TransmissionsAtAsk"/>, carried into the release it runs again; null for none.</summary>
    [ThreadStatic] private static long? t_owedRetryAskedAt;

    /// <summary>For tests and traces: own releases refused because another station was transmitting.</summary>
    internal int OwnReleasesRefusedForAnotherStation;

    /// <summary>For tests and traces: owed own releases queued again once no other station's carrier was reported.</summary>
    internal int OwedOwnReleasesQueuedAgain;

    private sealed class OwedRelease
    {
        public OwedRelease(Radio radio, CommandConnection connection, string what, Func<bool> stillOwed, Action again,
            object? identity, bool endsACarrier, long transmissionsAtAsk)
        {
            Radio = radio; Connection = connection; What = what; StillOwed = stillOwed; Again = again;
            Identity = identity; EndsACarrier = endsACarrier; TransmissionsAtAsk = transmissionsAtAsk;
        }
        public Radio Radio { get; }
        public CommandConnection Connection { get; }
        public string What { get; }
        public Func<bool> StillOwed { get; }
        public Action Again { get; }
        /// <summary>What it ends, for "one debt per thing" (repair round 8); null for none.</summary>
        public object? Identity { get; }
        /// <summary>An xmit 0 or a tune off, as opposed to the clear of our CW queue.</summary>
        public bool EndsACarrier { get; }
        /// <summary>The rig's transmissions asked when the release was asked.</summary>
        public long TransmissionsAtAsk { get; }
    }

    private readonly object _owedReleaseGate = new();
    private readonly List<OwedRelease> _owedReleases = new();
    private Action<CommandConnection>? _owedReleaseWatch;

    /// <summary>Own releases owed now, waiting for the radio to report no other station's carrier. For tests and traces.</summary>
    internal int OwedOwnReleases { get { lock (_owedReleaseGate) return _owedReleases.Count; } }

    /// <summary>For tests and traces: owed own releases dropped because the radio reported, or we asked for, a transmission the debt was not owed for.</summary>
    internal int OwedOwnReleasesDroppedForAnotherTransmission;

    /// <summary>The identity of the CW queue's clear: one owed per connection (repair round 8).</summary>
    private static readonly object CwClearDebt = new();

    /// <summary>
    /// Why an owed release of a carrier would now end a transmission it was
    /// not owed for, or null (repair round 8, Codex's re-check of round 7):
    /// a newer transmission of ours of any kind has been asked since the
    /// release was (a fresh tune while an xmit 0 is owed, a fresh key while
    /// a tune off is), or the radio reports a carrier keyed by one of its own
    /// hardware inputs (a foot switch, a hand microphone: MIC, ACC or RCA),
    /// which our software key never is. The owed release was for OUR key;
    /// those are someone's new transmission. Reads only, no locks of ours,
    /// so it may be asked at the transport's admission and at the bytes.
    /// </summary>
    /// <remarks>
    /// What this cannot tell apart, and so leaves to the owed release as
    /// before: a carrier the radio reports with its software source (or none
    /// the parser could read) and no other station named. That is either the
    /// key request this release was owed for, which the radio still held, or
    /// VOX. Telling them apart needs the radio's SW source (not reopened this
    /// round) or a ruling on whether an owed xmit 0 may end VOX.
    /// </remarks>
    private string? OwedReleaseWouldEndAnotherTransmission(OwedRelease owed)
    {
        if (!owed.EndsACarrier) return null;
        long now = TransmissionsAsked;
        if (now != owed.TransmissionsAtAsk)
            return "a newer transmission of ours has been asked since (" + owed.TransmissionsAtAsk + " then, " + now + " now)";
        return HardwarePttHolds(owed.Radio);
    }

    /// <summary>
    /// A release of ours that another station's carrier refused is owed: it is
    /// queued again (<paramref name="again"/>) the first time the radio
    /// reports, on <paramref name="connection"/>, an interlock state with no
    /// other station's carrier up, if <paramref name="stillOwed"/> still holds
    /// then and the release would end no transmission it was not owed for
    /// (<see cref="OwedReleaseWouldEndAnotherTransmission"/>). The retry asks
    /// every question again at its own write, so it can be owed again. Dropped
    /// when the connection ends or changes. One debt per
    /// <paramref name="identity"/> and connection. Once registered, the state
    /// is sampled at once (repair round 8, Codex's re-check of round 7): a
    /// Ready parsed between the refusal and this registration raised its
    /// report before anyone listened, and a quiet radio might never report
    /// again.
    /// </summary>
    private void OweOwnRelease(Radio radio, CommandConnection connection, string what, Func<bool> stillOwed, Action again,
        object? identity, bool endsACarrier, long transmissionsAtAsk)
    {
        lock (_owedReleaseGate)
        {
            if (identity != null)
            {
                foreach (var existing in _owedReleases)
                {
                    if (ReferenceEquals(existing.Connection, connection) && Equals(existing.Identity, identity))
                    {
                        Tracing.TraceLine("OwnRelease: " + what + " was refused because another station is transmitting; the"
                            + " same release is already owed on this connection, so no second one is added", TraceLevel.Info);
                        return;
                    }
                }
            }
            _owedReleases.Add(new OwedRelease(radio, connection, what, stillOwed, again, identity, endsACarrier, transmissionsAtAsk));
            if (_owedReleaseWatch == null)
            {
                Action<CommandConnection> watch = OwedReleasesHear;
                _owedReleaseWatch = watch;
                InterlockReports.Reported += watch;
            }
        }
        Tracing.TraceLine("OwnRelease: " + what + " was refused because another station is transmitting; it is owed, and goes"
            + " when the radio next reports that no other station's carrier is up, unless a newer transmission of ours, or one"
            + " keyed by the radio's own hardware input, comes first", TraceLevel.Warning);
        // Sampled once now: a report that already said the other carrier is
        // gone is not waited for again.
        OwedReleasesHear(connection);
    }

    /// <summary>
    /// The radio reported its interlock on <paramref name="reported"/>
    /// (raised on the transport's reader, after the line was parsed and
    /// recorded), or a release was just owed on it: every release owed on
    /// that connection whose other station is no longer reported is queued
    /// again, unless it would now end a transmission it was not owed for, and
    /// asks both questions once more when it runs and at its bytes. Only reads
    /// and queues.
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
                if (!still) continue;
                string? other = OwedReleaseWouldEndAnotherTransmission(owed);
                if (other != null)
                {
                    Interlocked.Increment(ref OwedOwnReleasesDroppedForAnotherTransmission);
                    Tracing.TraceLine("OwnRelease: " + owed.What + " is no longer owed: " + other
                        + ", and an owed release ends only the key it was owed for; not sent", TraceLevel.Info);
                    continue;
                }
                (due ??= new List<OwedRelease>()).Add(owed);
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
                string? other = still ? OwedReleaseWouldEndAnotherTransmission(owed) : null;
                if (!still || other != null)
                {
                    if (other != null) Interlocked.Increment(ref OwedOwnReleasesDroppedForAnotherTransmission);
                    Tracing.TraceLine("OwnRelease: " + owed.What + " is no longer owed at its run ("
                        + (other ?? "a newer key of ours, or our own off by another route, came first") + "); not sent", TraceLevel.Info);
                    return;
                }
                // And at its admission and its bytes: a carrier keyed by the
                // radio's own hardware input, or a newer transmission of ours,
                // reported or asked after this question, refuses it there.
                t_owedRetryQuestion = () => OwedReleaseWouldEndAnotherTransmission(owed);
                t_owedRetryAskedAt = owed.TransmissionsAtAsk;
                try { owed.Again(); }
                finally { t_owedRetryQuestion = null; t_owedRetryAskedAt = null; }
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

    // ── Round 8: from the commands, not the callers (#1442, #1419) ──────
    //
    // Codex's re-check of round 7 found the ORDINARY releases still going out
    // unguarded: push to talk's and the lock's SetTx(false) through the plain
    // Transmit setter, Home's Tune carrier button and hotkey through TxTune,
    // F12's cwx clear, the automatic tuner's latch stop and the manual
    // tuner's delayed finish. Rounds 6 and 7 had each guarded the routes they
    // were shown, so this round started from the commands instead. Every way
    // the app can end or clear a transmission of ours ends in one of these
    // primitives: xmit 0 (Radio.SendMoxOff, or FlexLib's Mox setter written
    // false), transmit tune 0 (Radio.SendTuneOff, or TXTune written false) and
    // cwx clear (CWX.ClearBuffer). Each is now written in exactly one of three
    // places, and Radios.Tests' OwnReleaseInventoryTests fails on any other:
    //
    // 1. Inside a ReleaseOwnCarrier write, so another station's carrier is
    //    asked about before, at the transport's admission and at the bytes,
    //    and a release it refuses is owed. The Transmit and TxTune setters'
    //    OFF, StopCW's clear and every route round 7 guarded come here.
    // 2. In the deliberately unconditional stops below
    //    (DropCarrierUnconditionally), reached only from
    //    TransmitKillSwitch.DropCarrier, whose callers are a short named list:
    //    the emergency kill, the hard kills and the power-protection cuts.
    //    They must work over anything, a radio report we cannot trust
    //    included.
    // 3. In LetTheCacheFallOnADeadLink, which writes FlexLib's cache only when
    //    the command connection is down, so nothing can reach the radio.

    /// <summary>
    /// The <see cref="Transmit"/> setter's OFF: the release of our key, queued.
    /// A key-on not yet at its bytes is void; one already there is written
    /// first (#1419, repair rounds 2 and 3). Forced whenever a carrier may be
    /// up, whatever FlexLib's cache reads (repair round 8 of #596, MIGRATION.md
    /// item 22), and refused, then owed, when another station's carrier is up
    /// (<see cref="ReleaseOwnCarrier"/>; #1442, repair round 8).
    /// </summary>
    private void EnqueueOwnKeyRelease()
    {
        CancelSlicePlayback();
        // Counted BEFORE this OFF is queued (round 3), so the receive the OFF
        // provokes is never read before the release is counted.
        NoteKeyOffAsked();
        // The key this OFF ends (round 12, Codex's #596 F5): the one current
        // when it was asked, not whichever is latest when it runs.
        var offFor = LatestOwnKey;
        long asked = TransmissionsAsked;
        void Release(Radio radio, object? connection)
        {
            bool off = false;
            long offMark = 0;
            string? why = ReleaseOwnCarrier(radio, connection, "the unkey", null,
                () => off = WriteOwnOff(radio, r => r.SendMoxOff(), out offMark),
                stillOwed: () => _ownKeyRequested && ReferenceEquals(LatestOwnKey, offFor),
                again: () => Release(radio, connection), debtIdentity: offFor, transmissionsAtAsk: asked);
            if (why == null && off) { _ownKeyRequested = false; NoteOwnOffWritten(offFor, offMark); return; }
            // A link that is down takes nothing: the cache falls as it always
            // did, so our side's transmit state ends with the connection.
            if (!LetTheCacheFallOnADeadLink(radio, tune: false) && why != null)
                Tracing.TraceLine("OwnRelease: the unkey NOT sent - " + why, TraceLevel.Info);
        }
        q.Enqueue((FunctionDel)(() =>
        {
            var radio = theRadio;
            if (radio == null) return;
            if (radio.Mox || _ownKeyRequested || RadioInterlockReportsTransmit)
                Release(radio, radio.CurrentCommandConnection);
        }), "Mox");
    }

    /// <summary>
    /// The ordinary tune off (the <see cref="TxTune"/> setter's, the manual
    /// tuner's delayed finish): forced, refused and owed as the key's is
    /// (#1442, repair round 8). Call it holding the tune write lock.
    /// </summary>
    private void OwnTuneOff(Radio radio, object? connection, string what, long gen, OwnKey? tuneOffFor, long asked)
    {
        bool off = false;
        long offMark = 0;
        string? refused = ReleaseOwnCarrier(radio, connection, "the " + what + " off", null,
            () => off = WriteOwnOff(radio, r => r.SendTuneOff(), out offMark),
            stillOwed: () => _ownTuneRequested && OwnTuneOffOwed(gen),
            again: () =>
            {
                lock (_tuneWriteGate)
                {
                    if (OwnTuneOffOwed(gen)) OwnTuneOff(radio, connection, what, gen, tuneOffFor, asked);
                }
            },
            debtIdentity: tuneOffFor, transmissionsAtAsk: asked);
        if (refused == null && off) { _ownTuneRequested = false; NoteOwnTuneOffWritten(tuneOffFor, offMark); return; }
        if (!LetTheCacheFallOnADeadLink(radio, tune: true) && refused != null)
            Tracing.TraceLine("TuneWrite: the " + what + " off NOT sent - " + refused, TraceLevel.Info);
    }

    /// <summary>
    /// <see cref="StopCW"/>'s clear of our CW queue (F12, and the hand key
    /// taking over), on the command queue's thread: asked and owed as every
    /// own release is (#1442, repair round 8). Owed at most once per
    /// connection, and dropped once new CW text is handed on after it: that
    /// text is what the operator wants sent now.
    /// </summary>
    private void ClearOwnCwQueue(string what)
    {
        var radio = theRadio;
        if (radio == null || cwx == null) return;
        object? connection = radio.CurrentCommandConnection;
        long sends = Interlocked.Read(ref _cwSends);
        void Clear()
        {
            string? refused = ReleaseOwnCarrier(radio, connection, "the clear of our CW queue (" + what + ")", null,
                () => cwx?.ClearBuffer(),
                stillOwed: () => _cwSentThisConnection && Interlocked.Read(ref _cwSends) == sends,
                again: Clear, debtIdentity: CwClearDebt, endsACarrier: false);
            if (refused != null)
                Tracing.TraceLine("OwnRelease: the clear of our CW queue (" + what + ") NOT sent - " + refused, TraceLevel.Info);
        }
        Clear();
    }

    /// <summary>CW text handed to the radio's CWX queue on this connection, counted (repair round 8): an owed clear from before a send is void.</summary>
    private long _cwSends;

    /// <summary>
    /// FlexLib's transmit or tune cache let fall when the command connection is
    /// down, as the ordinary releases always did, so our side's transmit state
    /// ends with the connection. Never on a connection that is up: there the
    /// setter would send its off unguarded, so it is left to the radio's next
    /// report. True when it fell.
    /// </summary>
    private static bool LetTheCacheFallOnADeadLink(Radio radio, bool tune)
    {
        var connection = radio.CurrentCommandConnection;
        if (connection != null && connection.State == CommandConnectionState.Connected) return false;
        // The link is down, so these setters reach no radio: cache only.
        if (tune) radio.TXTune = false;
        else radio.Mox = false;
        return true;
    }

    /// <summary>
    /// DELIBERATELY UNCONDITIONAL: both forms of our carrier off, queued with no
    /// question of whose carrier is up, exactly as every unkey was before
    /// repair round 8. Reached ONLY from <see cref="TransmitKillSwitch.DropCarrier"/>,
    /// whose callers are the named list in <c>OwnReleaseInventoryTests</c>: the
    /// emergency kill (<see cref="TransmitKillSwitch.Request"/>), the push to
    /// talk controller's hard kills and its reflected-power cut. A stop for
    /// safety must work over anything, a report from the radio we cannot
    /// trust included, so it never asks.
    /// </summary>
    internal void DropCarrierUnconditionally(bool tune)
    {
        if (tune)
        {
            EnqueueTuneWrite(false, "tune", null, ownCarrierOnly: false, unconditional: true);
            return;
        }
        CancelSlicePlayback();
        NoteKeyOffAsked();
        var offFor = LatestOwnKey;
        q.Enqueue((FunctionDel)(() =>
        {
            var radio = theRadio;
            if (radio == null) return;
            if (radio.Mox || _ownKeyRequested || RadioInterlockReportsTransmit)
            {
                // Unconditional: a safety stop never asks whose carrier it is.
                if (WriteOwnOff(radio, r => r.SendMoxOff(), out long offMark)) { _ownKeyRequested = false; NoteOwnOffWritten(offFor, offMark); }
                // A link that is down takes nothing; the cache falls.
                else radio.Mox = false;
            }
        }), "Mox (unconditional stop)");
    }
}
