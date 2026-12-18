#nullable enable
using System;
using System.Diagnostics;
using System.Threading;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios;

public partial class FlexBase
{
    // ── A stranded tune key (#1452) ──────────────────────────────────────
    //
    // The 8600 bench of 2026-12-17: our tune carrier up, another GUI client's
    // `xmit 0` or `transmit tune 0`, which the radio REFUSED, made the radio
    // broadcast `transmit tune=0`. The radio stopped the tune tone but kept OUR
    // transmitter keyed: interlock TRANSMITTING, source TUNE, tx_client_handle
    // ours, in the slice's mode with the microphone path live (SC_MIC about
    // -94 dBFS, 0.03 to 0.72 W). FlexLib applies every `transmit tune=` line
    // to our Radio (its gate is always open for us, BoundClientID being
    // unset), and the tune flag is radio-wide, so `TXTune:False` was true about
    // the tone. Our app read it as "our tune ended": it closed the tune cycle,
    // ended the #860 reminder, unchecked the Tune carrier button, and the next
    // Tune press STARTED a tune. Research and measurements:
    // for-claude/2026-12-17-research-1452-tune-status.md and
    // for-claude/2026-12-17-1452-measurements-bench.md.
    //
    // So a fall of the tune flag is asked one more question before it is
    // taken as the end of our tune: is our transmitter still keyed by our
    // tune? A STRANDED KEY is a fall that is
    //
    // - a radio report, not our own write's echo (our forced `transmit tune 0`
    //   drops the cache, and raises the fall, on the thread that wrote it,
    //   117 to 136 ms BEFORE the interlock leaves TRANSMITTING; measured, and
    //   never used as a timer);
    // - while a tune of ours is asked and no off has been asked since
    //   (_tuneRequested, which an off clears at its ask, before any bytes);
    // - and our tune ON has reached the bytes with no end of it since
    //   (_ourTuneOnGen, recorded AT the write boundary, repair round 2: a
    //   report can beat the return of the ON's writer, so a mark set after
    //   the setter returns read that fall as ordinary), so a tune flag we never
    //   raised (the ATU's own cycle, another client's tune) never strands us;
    // - with the radio's interlock at TRANSMITTING naming OUR client handle.
    //   A radio already unkeying (UNKEY_REQUESTED) is on its way down: an
    //   ordinary fall.
    //
    // UNDECIDED (repair round 2, Codex's replays): a fall that arrives while
    // the interlock reads PTT_REQUESTED naming us or no handle, or TRANSMITTING
    // naming no handle yet, cannot be judged: FlexLib raises the handle and the
    // state as separate changes. It is held, with no fall, until an interlock
    // report decides it: TRANSMITTING naming our handle strands the key; a
    // report that can still become that keeps it held; anything else completes
    // it as the ordinary fall it then was (#1419's NotKeyed case among them).
    //
    // A stranded key writes no tuneResult and raises no TuneCarrierFell. The
    // tune cycle stays open, and the fall is DEFERRED: it completes, exactly
    // as an ordinary fall would (tuneResult, OnTuneFlagFell, TuneCarrierFell),
    // the moment the interlock leaves the keyed states or names another
    // client, a tune off of ours reaches the bytes, or the connection goes.
    // A tune flag that rises again (our own tune 1) clears it without a fall:
    // the tone is back and the cycle carries on.
    //
    // The Stop is our ordinary tune off: `transmit tune 0`, forced through
    // SendTuneOff whatever FlexLib's cache reads (it reads off here). M1
    // measured that this ends a stranded key (UNKEY_REQUESTED, READY, about
    // 80 ms, four times) and that `xmit 0` is accepted and leaves it keyed
    // (twice), so no `xmit 0` is added.
    //
    // NOT BUILT: unkeying a stranded key by itself. Whether the app should is
    // night question J1, for Noel (the 2026-10-22 ruling keeps the tune
    // carrier unheld, but did not contemplate a live microphone path). If he
    // rules yes, it is ONE call at the point of recognition, at the end of
    // RecogniseStrandedTuneKey below: `TxTune = false;` (the same Stop).

    /// <summary>One stranded key: what the radio read when it was recognised, and the tune write of ours whose ON it strands.</summary>
    private sealed class StrandedTuneKey
    {
        public StrandedTuneKey(long episode, TuneReading reading, Radio radio, long onGen)
        {
            Episode = episode; Reading = reading; Radio = radio; OnGen = onGen;
        }
        public long Episode { get; }
        public TuneReading Reading { get; }
        public Radio Radio { get; }

        /// <summary>The generation of our tune ON this key belongs to: only a tune write of ours after it ends it at the bytes.</summary>
        public long OnGen { get; }
    }

    private StrandedTuneKey? _strandedTune;
    private long _strandedTuneEpisodes;

    /// <summary>A fall the interlock has not yet decided (repair round 2): held, with no fall raised, until an interlock report decides it.</summary>
    private sealed class UndecidedTuneFall
    {
        public UndecidedTuneFall(Radio radio, long onGen) { Radio = radio; OnGen = onGen; }
        public Radio Radio { get; }
        public long OnGen { get; }
    }

    private UndecidedTuneFall? _undecidedTuneFall;

    /// <summary>
    /// The generation of our tune ON that reached the bytes, while no end of
    /// that tune has been seen; 0 for none (#1452 repair round 2). Set AT the
    /// write boundary, under the transport's write gate immediately before the
    /// bytes, so a radio report that beats the ON writer's return still finds
    /// it. Cleared when our tune ends by any road: its fall (ours or the
    /// radio's), an off of ours written, the ON never going out, the
    /// connection going. This is PROVENANCE, a tune of ours is on the air;
    /// <c>_ownTuneRequested</c> and <c>OwnKey.Live</c> are RELEASE DEBT, an off
    /// still owed, and outlive a radio-side end on purpose (#1442, #596).
    /// </summary>
    private long _ourTuneOnGen;

    /// <summary>Our tune ON of generation <paramref name="gen"/> is at the bytes: it is ours on the air from here (repair round 2).</summary>
    private void NoteOurTuneOnAtTheBytes(long gen) => Interlocked.Exchange(ref _ourTuneOnGen, gen);

    /// <summary>A tune ON of ours reached the bytes and no end of it has been seen (repair round 2).</summary>
    private bool OurTuneOnWritten => Interlocked.Read(ref _ourTuneOnGen) != 0;

    /// <summary>Our tune has ended (repair round 2): its ON no longer makes a tune flag ours.</summary>
    private void ForgetOurTuneOn(string why)
    {
        long was = Interlocked.Exchange(ref _ourTuneOnGen, 0);
        if (was != 0)
            Tracing.TraceLine("StrandedTune: our tune ON (write " + was + ") is no longer on the air - " + why, TraceLevel.Verbose);
    }

    /// <summary>Our tune ON of generation <paramref name="gen"/> did not go out after all: forgotten, unless a later ON has taken its place.</summary>
    private void ForgetOurTuneOnThatNeverWent(long gen) => Interlocked.CompareExchange(ref _ourTuneOnGen, 0, gen);

    /// <summary>A stranded key, or a fall the interlock has not yet decided: either way our tune's key may be up, so the getters count it (repair round 2).</summary>
    private bool TuneKeyStrandedOrUndecided => TuneKeyStranded || Volatile.Read(ref _undecidedTuneFall) != null;

    /// <summary>What an interlock report makes of a fall of our tune's flag (repair round 2).</summary>
    internal enum TuneFallVerdict
    {
        /// <summary>The end of our tune, or not ours to judge.</summary>
        Ordinary,
        /// <summary>Our transmitter still keyed by our tune: stranded.</summary>
        Stranded,
        /// <summary>The interlock has not said yet: held until it does.</summary>
        Undecided,
    }

    /// <summary>
    /// The rule, pure (repair round 2): TRANSMITTING naming our handle is a
    /// stranded key; PTT_REQUESTED naming us or no handle, or TRANSMITTING
    /// naming no handle, has not decided; everything else (READY, RECEIVE,
    /// NOT_READY, UNKEY_REQUESTED, another client) is ordinary.
    /// </summary>
    internal static TuneFallVerdict JudgeTuneFall(InterlockState state, uint txClient, uint ours)
    {
        if (state == InterlockState.Transmitting && txClient == ours) return TuneFallVerdict.Stranded;
        if (state == InterlockState.Transmitting && txClient == 0) return TuneFallVerdict.Undecided;
        if (state == InterlockState.PTTRequested && (txClient == ours || txClient == 0)) return TuneFallVerdict.Undecided;
        return TuneFallVerdict.Ordinary;
    }

    /// <summary>
    /// The radio dropped its tune flag while our transmitter stayed keyed by
    /// our tune (#1452): the tune tone has stopped and the radio is still
    /// transmitting, under our client handle, in the slice's mode. Counted by
    /// <see cref="TuneAskedOrUp"/>, <see cref="TuneAskedOrUpWithoutWaiting"/>
    /// and <see cref="TuneCarrierUp"/>, so the Tune carrier button stays
    /// checked, the next Tune press is a Stop, and the tune reminder keeps
    /// reminding. Read-only; safe with no radio.
    /// </summary>
    public bool TuneKeyStranded => Volatile.Read(ref _strandedTune) != null;

    /// <summary>The number of the current stranded key, or of the last one; 0 before the first. A host that speaks later asks whether it is still the same one.</summary>
    public long TuneKeyStrandedEpisode => Interlocked.Read(ref _strandedTuneEpisodes);

    /// <summary>
    /// A stranded key was recognised (#1452), with its episode number. Raised
    /// once per stranded key, on FlexLib's read loop, so a subscriber must
    /// not wait.
    /// </summary>
    public event Action<long>? TuneKeyStrandedBegan;

    /// <summary>
    /// A stranded key is over (#1452 repair round 2), with its episode number,
    /// however it ended: the tone rising again (which raises no fall, so this
    /// is the only word of it), the interlock letting go, our tune off at the
    /// bytes, or the connection going. Raised on the thread that ended it,
    /// FlexLib's read loop included, so a subscriber must not wait.
    /// </summary>
    public event Action<long>? TuneKeyStrandedEnded;

    private void RaiseTuneKeyStrandedEnded(long episode)
    {
        try { TuneKeyStrandedEnded?.Invoke(episode); }
        catch (Exception ex) { Tracing.TraceLine("StrandedTune: a listener threw - " + ex.Message, TraceLevel.Error); }
    }

    /// <summary>
    /// Set on the thread that is inside one of OUR carrier off writes
    /// (<see cref="WriteOwnOff"/>), so the tune flag's fall that a forced
    /// <c>transmit tune 0</c> raises synchronously reads as our own, not as
    /// the radio's report. FlexLib's read thread never carries it.
    /// </summary>
    [ThreadStatic] private static int t_ownCarrierOffWrite;

    /// <summary>
    /// The radio's tune flag fell: a stranded key (#1452)? When it is, it is
    /// recorded, traced with the interlock fields and announced, and true is
    /// returned: the caller must not end the tune cycle or raise
    /// <see cref="TuneCarrierFell"/>. False for every ordinary fall.
    /// </summary>
    private bool RecogniseStrandedTuneKey(Radio r)
    {
        if (!ReferenceEquals(r, theRadio) || r.TXTune) return false;
        // Our own off's echo, raised on the thread that wrote it.
        if (t_ownCarrierOffWrite > 0) return false;
        // The same fall told again: FlexLib's setter raises its own change
        // after its send returns, when a report may already have dropped the
        // flag (repair round 2, the ON writer race). It was judged once.
        var already = Volatile.Read(ref _strandedTune);
        if (already != null && ReferenceEquals(already.Radio, r)) return true;
        var undecided = Volatile.Read(ref _undecidedTuneFall);
        if (undecided != null && ReferenceEquals(undecided.Radio, r)) return true;
        if (!TuneFallMayBeOurs(out long onGen)) return false;
        uint ours = clientHandle;
        switch (JudgeTuneFall(r.InterlockState, r.TXClientHandle, ours))
        {
            case TuneFallVerdict.Stranded:
                StrandTuneKey(r, onGen, "the radio's tune flag fell (a radio report)");
                return true;
            case TuneFallVerdict.Undecided:
                Volatile.Write(ref _undecidedTuneFall, new UndecidedTuneFall(r, onGen));
                Tracing.TraceLine("StrandedTune: the radio's tune flag fell while our tune was asked, with the interlock "
                    + r.InterlockState + " tx_client_handle=0x" + r.TXClientHandle.ToString("X8")
                    + "; not yet decided, so the fall waits for the interlock's next report", TraceLevel.Info);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// A fall of the tune flag may be our tune's: a tune of ours is asked with
    /// no off since (an off clears the request at its ask), its ON has reached
    /// the bytes (<see cref="_ourTuneOnGen"/>), and we have a client handle.
    /// </summary>
    private bool TuneFallMayBeOurs(out long onGen)
    {
        onGen = Interlocked.Read(ref _ourTuneOnGen);
        bool asked;
        lock (_tuneFactGate) asked = _tuneRequested;
        uint ours = clientHandle;
        return asked && onGen != 0 && ours != 0 && ours != noClient;
    }

    /// <summary>Record a stranded key and tell the listeners. Once per key.</summary>
    private void StrandTuneKey(Radio r, long onGen, string how)
    {
        TuneReading now = ReadTuneStanding();
        long episode = Interlocked.Increment(ref _strandedTuneEpisodes);
        Volatile.Write(ref _strandedTune, new StrandedTuneKey(episode, now, r, onGen));
        Tracing.TraceLine("StrandedTune: episode " + episode + ": " + how + " while our tune"
            + " was asked with no off since, and the interlock reads " + now
            + "; our transmitter is still keyed without the tune tone, so the fall waits for the interlock"
            + " (no tuneResult, no TuneCarrierFell)", TraceLevel.Warning);
        try { TuneKeyStrandedBegan?.Invoke(episode); }
        catch (Exception ex) { Tracing.TraceLine("StrandedTune: a listener threw - " + ex.Message, TraceLevel.Error); }
        // J1 (night question for Noel): an automatic unkey would be one call
        // here, `TxTune = false;`. Not built until he rules.
    }

    /// <summary>
    /// The radio reported its interlock (its state or its transmitting
    /// client): a stranded key ends when the interlock leaves the keyed
    /// states or names another client, and its deferred fall completes then.
    /// </summary>
    private void NoteInterlockForStrandedTune(Radio r)
    {
        DecideUndecidedTuneFall(r);
        var stranded = Volatile.Read(ref _strandedTune);
        if (stranded == null || !ReferenceEquals(r, stranded.Radio)) return;
        uint txClient = r.TXClientHandle;
        if (!RadioInterlockReportsTransmit)
            EndStrandedTuneKey("StrandedKeyEnded", "the radio's interlock went " + r.InterlockState);
        else if (txClient != 0 && txClient != clientHandle)
            EndStrandedTuneKey("StrandedKeyAnotherClient", "the radio names another client (0x" + txClient.ToString("X8")
                + ") as the one transmitting");
    }

    /// <summary>
    /// An interlock report decides a held fall (repair round 2): TRANSMITTING
    /// naming our handle strands the key; a report that can still become that
    /// keeps it held (FlexLib raises the handle and the state separately, so
    /// one line can arrive as two changes); anything else completes the
    /// ordinary fall it was. An off of ours asked meanwhile makes it ordinary.
    /// </summary>
    private void DecideUndecidedTuneFall(Radio r)
    {
        var undecided = Volatile.Read(ref _undecidedTuneFall);
        if (undecided == null || !ReferenceEquals(r, undecided.Radio)) return;
        bool asked;
        lock (_tuneFactGate) asked = _tuneRequested;
        var verdict = asked ? JudgeTuneFall(r.InterlockState, r.TXClientHandle, clientHandle) : TuneFallVerdict.Ordinary;
        if (verdict == TuneFallVerdict.Undecided) return;
        if (Interlocked.CompareExchange(ref _undecidedTuneFall, null, undecided) != undecided) return;
        if (verdict == TuneFallVerdict.Stranded)
            StrandTuneKey(r, undecided.OnGen, "the interlock now names our handle TRANSMITTING after the radio's tune flag fell");
        else CompleteUndecidedTuneFall("CarrierOff", "the interlock reads " + r.InterlockState + " tx_client_handle=0x"
            + r.TXClientHandle.ToString("X8") + (asked ? "" : ", and an off of ours was asked"));
    }

    /// <summary>A held fall completes as the ordinary fall it was: the tune cycle ends and the fall is raised.</summary>
    private void CompleteUndecidedTuneFall(string outcome, string why)
    {
        Tracing.TraceLine("StrandedTune: the held fall of the tune flag was ordinary - " + why + "; it completes now", TraceLevel.Info);
        endTuneCycle(outcome);
        OnTuneFlagFell();
    }

    /// <summary>
    /// The stranded key is over: its deferred fall completes now, as an
    /// ordinary fall would have (the tune cycle's tuneResult line with
    /// <paramref name="outcome"/>, then <see cref="OnTuneFlagFell"/>). Once
    /// per stranded key, whichever ending comes first. A held fall not yet
    /// decided completes the same way.
    /// </summary>
    private void EndStrandedTuneKey(string outcome, string why)
    {
        if (Interlocked.Exchange(ref _undecidedTuneFall, null) != null) CompleteUndecidedTuneFall(outcome, why);
        var stranded = Interlocked.Exchange(ref _strandedTune, null);
        if (stranded == null) return;
        EndedStrandedTuneKey(stranded, outcome, why);
    }

    private void EndedStrandedTuneKey(StrandedTuneKey stranded, string outcome, string why)
    {
        Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + " ended - " + why + "; the deferred fall of the tune flag completes now",
            TraceLevel.Info);
        RaiseTuneKeyStrandedEnded(stranded.Episode);
        endTuneCycle(outcome);
        OnTuneFlagFell();
    }

    /// <summary>
    /// A tune write of ours of generation <paramref name="gen"/> reached the
    /// bytes: it ends a stranded key, or a held fall, only when it is LATER
    /// than the tune ON that key belongs to (repair round 2). The ON's own
    /// writer notes its bytes after it returns, and a fall the radio reported
    /// in between is newer than that write, not ended by it.
    /// </summary>
    private void EndStrandedTuneKeyAfterWrite(long gen, string why)
    {
        var undecided = Volatile.Read(ref _undecidedTuneFall);
        if (undecided != null && gen > undecided.OnGen
            && Interlocked.CompareExchange(ref _undecidedTuneFall, null, undecided) == undecided)
            CompleteUndecidedTuneFall("StrandedKeyOurTuneWrite", why);
        var stranded = Volatile.Read(ref _strandedTune);
        if (stranded == null) return;
        if (gen <= stranded.OnGen)
        {
            Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + " stands - the tune write that reached the bytes (" + gen
                + ") is not later than its own tune ON (" + stranded.OnGen + ")", TraceLevel.Verbose);
            return;
        }
        if (Interlocked.CompareExchange(ref _strandedTune, null, stranded) != stranded) return;
        EndedStrandedTuneKey(stranded, "StrandedKeyOurTuneWrite", why);
    }

    /// <summary>The tune flag rose again while stranded or held (our own tune 1): the tone is back, so the key is no longer stranded, and there is no fall to complete.</summary>
    private void ClearStrandedTuneKeyOnRise()
    {
        if (Interlocked.Exchange(ref _undecidedTuneFall, null) != null)
            Tracing.TraceLine("StrandedTune: the held fall is over - the tune flag rose again; the tune carries on", TraceLevel.Info);
        var stranded = Interlocked.Exchange(ref _strandedTune, null);
        if (stranded == null) return;
        Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + " ended - the tune flag rose again; the tune carries on",
            TraceLevel.Info);
        // No fall comes, so this is the only word that what was said about the
        // stranded key is no longer true (repair round 2).
        RaiseTuneKeyStrandedEnded(stranded.Episode);
    }
}
