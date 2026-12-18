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
    // - and our tune ON went out with no off of ours written since
    //   (_ownTuneRequested), so a tune flag we never raised (the ATU's own
    //   cycle, another client's tune) never strands us;
    // - with the radio's interlock at TRANSMITTING naming OUR client handle.
    //   Only TRANSMITTING: a radio already unkeying (UNKEY_REQUESTED) is on
    //   its way down, and PTT_REQUESTED has not keyed.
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

    /// <summary>One stranded key: what the radio read when it was recognised.</summary>
    private sealed class StrandedTuneKey
    {
        public StrandedTuneKey(long episode, TuneReading reading, Radio radio)
        {
            Episode = episode; Reading = reading; Radio = radio;
        }
        public long Episode { get; }
        public TuneReading Reading { get; }
        public Radio Radio { get; }
    }

    private StrandedTuneKey? _strandedTune;
    private long _strandedTuneEpisodes;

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
        bool asked;
        lock (_tuneFactGate) asked = _tuneRequested;
        // An off has been asked (it clears the request at its ask), or no
        // tune of ours ever went out: an ordinary fall.
        if (!asked || !_ownTuneRequested) return false;
        uint ours = clientHandle;
        if (ours == 0 || ours == noClient) return false;
        if (r.InterlockState != InterlockState.Transmitting || r.TXClientHandle != ours) return false;

        TuneReading now = ReadTuneStanding();
        long episode = Interlocked.Increment(ref _strandedTuneEpisodes);
        Volatile.Write(ref _strandedTune, new StrandedTuneKey(episode, now, r));
        Tracing.TraceLine("StrandedTune: episode " + episode + ": the radio's tune flag fell (a radio report) while our tune"
            + " was asked with no off since, and the interlock still reads " + now
            + "; our transmitter is still keyed without the tune tone, so the fall waits for the interlock"
            + " (no tuneResult, no TuneCarrierFell)", TraceLevel.Warning);
        try { TuneKeyStrandedBegan?.Invoke(episode); }
        catch (Exception ex) { Tracing.TraceLine("StrandedTune: a listener threw - " + ex.Message, TraceLevel.Error); }
        // J1 (night question for Noel): an automatic unkey would be one call
        // here, `TxTune = false;`. Not built until he rules.
        return true;
    }

    /// <summary>
    /// The radio reported its interlock (its state or its transmitting
    /// client): a stranded key ends when the interlock leaves the keyed
    /// states or names another client, and its deferred fall completes then.
    /// </summary>
    private void NoteInterlockForStrandedTune(Radio r)
    {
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
    /// The stranded key is over: its deferred fall completes now, as an
    /// ordinary fall would have (the tune cycle's tuneResult line with
    /// <paramref name="outcome"/>, then <see cref="OnTuneFlagFell"/>). Once
    /// per stranded key, whichever ending comes first.
    /// </summary>
    private void EndStrandedTuneKey(string outcome, string why)
    {
        var stranded = Interlocked.Exchange(ref _strandedTune, null);
        if (stranded == null) return;
        Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + " ended - " + why + "; the deferred fall of the tune flag completes now",
            TraceLevel.Info);
        endTuneCycle(outcome);
        OnTuneFlagFell();
    }

    /// <summary>The tune flag rose again while stranded (our own tune 1): the tone is back, so the key is no longer stranded, and there is no fall to complete.</summary>
    private void ClearStrandedTuneKeyOnRise()
    {
        var stranded = Interlocked.Exchange(ref _strandedTune, null);
        if (stranded == null) return;
        Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + " ended - the tune flag rose again; the tune carries on",
            TraceLevel.Info);
    }
}
