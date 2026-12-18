#nullable enable
using System.Diagnostics;
using System.Threading;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios;

// #1455, the mirror of #1452: a tune flag rise we did not ask for is not ours
// until the interlock names our handle.
//
// FlexLib's tune and Mox gate, ShouldUpdateMoxOrTuneState, is always open for
// this app (it never sets BoundClientID), and the radio broadcasts every
// client's `transmit tune=1` to every client. So another client's Tune sets
// our Radio.TXTune. Until this file, that rise started OUR tune bookkeeping
// (tuneStart, FlexAntTunerStartStop InProgress, a tuneResult at its end), and
// because the open tune cycle counts as "a carrier of ours", the Mox rise that
// followed was once judged OurOwn: their `tune=1` line reaches us about 30 ms
// before the interlock line naming them. VERIFIED twice on the 8600,
// 2026-12-17 22:24 (for-claude/2026-12-17-1452-measurements-bench.md, M3).
//
// The rule. A tune flag rise while no tune of ours is on the air (no ON of
// ours at its bytes, no antenna tuner start of ours; an ask still on its way
// is intent, not provenance, repair round 3) is HELD, and none of our tune
// bookkeeping starts:
//
// - The interlock already names our handle in a keyed state at the rise (the
//   radio keyed the tune on our account): ours, and the bookkeeping starts at
//   once, as before.
// - The interlock names another client: theirs. Nothing of ours starts, and
//   the Mox rise that follows is judged AnotherStation.
// - The interlock has not said yet (the race above): held until it does. The
//   interlock naming our handle in a keyed state, while the flag is still up,
//   starts the bookkeeping then; it is raised on the InterlockState change,
//   which FlexLib raises BEFORE Mox, so the Mox rise is judged with our tune
//   cycle open.
//
// A held rise ends with the flag's fall or the connection going. Its fall is
// not ours (repair round 2, Codex's unasked check N1): no tuneResult, no
// TuneCarrierFell, and an ask of ours that overlapped it is left standing.
// An asked rise (our own Tune, including the instant FlexLib's cache rises at
// our own write) is untouched.
public partial class FlexBase
{
    /// <summary>1 while a tune flag rise we did not ask for is held, waiting for the interlock to name its client.</summary>
    private int _unaskedTuneRise;

    /// <summary>Whether a tune flag rise is held as not (yet) ours (#1455).</summary>
    internal bool TuneRiseHeldAsNotOurs => Volatile.Read(ref _unaskedTuneRise) != 0;

    /// <summary>A tune of ours is on the air by its own bytes, or our own antenna tuner started: a rise now is ours.</summary>
    /// <remarks>
    /// <para><b>Provenance, not release debt</b> (#1452 repair round 2, Codex's
    /// unasked check B2). This read <c>_ownTuneRequested</c> until then, which
    /// is the debt of an off still owed: it outlives our tune when the radio
    /// ends it with no off of ours (its timeout, a fold, a tuner end), so the
    /// next station's Tune opened our cycle and was judged our own key. The
    /// debt stays for #1442 and #596; what counts here is our ON reaching the
    /// bytes with no end of that tune seen since (<see cref="OurTuneOnWritten"/>).</para>
    /// <para><b>Provenance, not intent either</b> (#1455 repair round 3,
    /// Codex's unasked recheck). Round 2 still counted a standing request and
    /// a queued ON. A request revoked by its NotKeyed answer before its bytes
    /// was never ended (no flag of ours rose, so none fell), and a queued ON
    /// that had not gone out yet claimed a rise the radio could only have
    /// keyed for someone else: the next station's Tune opened our cycle and
    /// was judged our own key. A rise the radio reports cannot be our tune
    /// before our ON's bytes, so an ask counts here only on the thread inside
    /// our own ON's setter, which raises its own cache's rise
    /// (<see cref="t_ownTuneOnWrite"/>).</para>
    /// </remarks>
    private bool TuneOfOursAsked()
    {
        if (OurTuneOnTheAir()) return true;
        // Our own antenna tuner start: the radio reports a tune carrier for
        // the cycle we asked for (the 8600 bench at b4016bba).
        return _FlexTunerOn;
    }

    /// <summary>
    /// Set on the thread inside our own tune ON's setter (#1455 repair round
    /// 3): FlexLib raises the flag's rise there, after its send, from its own
    /// cache, so that rise is ours whether or not its bytes were refused.
    /// FlexLib's read thread never carries it.
    /// </summary>
    [System.ThreadStatic] private static int t_ownTuneOnWrite;

    /// <summary>Our plain tune carrier is on the air by its own ON's bytes, with no end of it seen since (#1452 repair round 2), or this is our own ON's setter raising its rise (#1455 repair round 3).</summary>
    private bool OurTuneOnTheAir() => OurTuneOnWritten || t_ownTuneOnWrite > 0;

    /// <summary>The interlock names our handle in a keyed state.</summary>
    private bool InterlockNamesUsKeyed(Radio r)
    {
        uint ours = clientHandle;
        if (ours == 0 || ours == noClient) return false;
        return r.TXClientHandle == ours && r.InterlockState is InterlockState.PTTRequested
            or InterlockState.Transmitting or InterlockState.UnkeyRequested;
    }

    /// <summary>
    /// At a tune flag rise: true when it is held as not ours (#1455), so none
    /// of our tune bookkeeping starts. Called from the TXTune case.
    /// </summary>
    private bool HoldUnaskedTuneRise(Radio r)
    {
        if (TuneOfOursAsked()) return false;
        uint tx = r.TXClientHandle;
        string interlock = "interlock " + r.InterlockState + " tx_client_handle=0x" + tx.ToString("X8")
            + " (ours 0x" + clientHandle.ToString("X8") + ")";
        if (InterlockNamesUsKeyed(r))
        {
            Tracing.TraceLine("UnaskedTune: a tune flag rise we did not ask for, with the " + interlock
                + "; the radio keyed it for us, so it is ours", TraceLevel.Info);
            return false;
        }
        Volatile.Write(ref _unaskedTuneRise, 1);
        bool theirs = tx != 0 && tx != noClient && tx != clientHandle;
        Tracing.TraceLine("UnaskedTune: a tune flag rise we did not ask for, with the " + interlock + "; "
            + (theirs ? "another client's tune, not ours" : "not ours until the interlock names our handle")
            + "; no tune bookkeeping of ours starts", TraceLevel.Info);
        return true;
    }

    /// <summary>
    /// The interlock changed (its state or its client): a held tune rise
    /// becomes ours when it names our handle in a keyed state while the flag
    /// is still up. Called from the InterlockState and TXClientHandle cases.
    /// </summary>
    private void NoteInterlockForUnaskedTuneRise(Radio r)
    {
        if (Volatile.Read(ref _unaskedTuneRise) == 0) return;
        if (!r.TXTune || !InterlockNamesUsKeyed(r)) return;
        if (Interlocked.Exchange(ref _unaskedTuneRise, 0) == 0) return;
        Tracing.TraceLine("UnaskedTune: the interlock names our handle (" + r.InterlockState
            + ") with the tune flag up; the tune is ours, and its bookkeeping starts now", TraceLevel.Info);
        BeginOurTuneOnRise();
    }

    /// <summary>The held rise is over: the flag fell, or the connection went. True when one was held: its fall was never ours (repair round 2, N1).</summary>
    private bool EndUnaskedTuneRise(string why)
    {
        if (Interlocked.Exchange(ref _unaskedTuneRise, 0) == 0) return false;
        Tracing.TraceLine("UnaskedTune: the held tune rise ended (" + why + "); it was never ours, so nothing of ours falls with it", TraceLevel.Info);
        return true;
    }

    /// <summary>Our tune's rise: the tune cycle opens and the tuner status reports it starting. The rising edge's work, as the TXTune case always did it.</summary>
    private void BeginOurTuneOnRise()
    {
        noteTuneCarrier(true);
        // Report status if starting up.
        RaiseFlexAntTuneStartStop(new FlexAntTunerArg(FlexTunerType, ATUTuneStatus.InProgress, _SWR));
    }
}
