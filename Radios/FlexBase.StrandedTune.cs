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
    // AN EARLY ZERO (repair round 3, Codex's stranded recheck B1): our ON at
    // its bytes, then `transmit tune=0` before any interlock report since
    // those bytes has named a handle, with the interlock still reading idle
    // (READY, RECEIVE, or nothing yet). That interlock reading is from
    // before our ON, so it decides nothing about it, and judging the fall
    // ordinary on it erased our provenance: when the interlock then named
    // our handle TRANSMITTING, there was no strand to recognise, and a tune
    // flag rising in between was held as another station's. So the fall is
    // held, our provenance kept, until a report made after the zero decides
    // it: TRANSMITTING naming our handle strands the key; PTT_REQUESTED or
    // TRANSMITTING naming us or no handle holds it as any undecided fall;
    // anything else completes it as ordinary. A rise in between is ours. Our
    // own off at its bytes, or the NotKeyed answer to that ON, completes it
    // as ordinary. If nothing decides it, it completes as ordinary after
    // EarlyZeroHoldMs (a builder's choice, below). Nothing here ever sends a
    // tune ON, and nothing here unkeys.
    //
    // A LATE REPORT OF OUR KEY (repair round 4, Codex's stranded recheck 3):
    // the bound and the NotKeyed answer end the QUESTION, what the app shows
    // and says while the fall is undecided, and complete the fall as
    // ordinary. They do not end what is needed to read a later report: the
    // early zero's ON is watched (LateOwnKeyWatch) until a genuine own off
    // or a newer ON of ours reaches the bytes, a report made after the zero
    // confirms our key has ended (the interlock idle, or naming another
    // client), a key ON of ours reaches its bytes (since repair round 5 a
    // WRITE, never an ask that wrote nothing), or the connection goes. If
    // the interlock then names our handle TRANSMITTING, source TUNE, with
    // the tune flag still down, that is our key stranded: the Stop is
    // offered and the warning said, exactly as for any stranded key. And a
    // held fall completes only ITS ON's provenance and request: a newer ON
    // of ours at its bytes in between is a tune of its own, not ended by it.
    //
    // A LATE KEY'S TONE CAN COME BACK (repair round 5, Codex's stranded
    // recheck 4): the radio raises `tune=1` again and the rise is adopted as
    // ours when the interlock names us. The bound already ended that ON's
    // provenance and request, so the watch is all that can read the tone's
    // next fall: a fall with the interlock still naming our handle
    // TRANSMITTING, source TUNE, is judged against the watched ON, and is our
    // key stranded. A late strand whose tone comes back is watched again.
    //
    // The Stop is our ordinary tune off: `transmit tune 0`, forced through
    // SendTuneOff whatever FlexLib's cache reads (it reads off here). M1
    // measured that this ends a stranded key (UNKEY_REQUESTED, READY, about
    // 80 ms, four times) and that `xmit 0` is accepted and leaves it keyed
    // (twice), so no `xmit 0` is added.
    //
    // A stranded key of ours is unkeyed by itself (repair round 6; J1, ruled
    // by Noel 2026-12-18: "yes"). Once its TUNE source is confirmed with the
    // interlock line whole, the same forced tune off the Stop sends goes out
    // once, from the command queue, never waited for by the reader. The key
    // stays stranded until the interlock lets go, so if the radio stays keyed
    // the warning, the reminder and the Stop remain, and the operator is told
    // the unkey did not take. Nothing else is sent: no `xmit 0`.

    /// <summary>One stranded key: what the radio read when it was recognised, and the tune write of ours whose ON it strands.</summary>
    private sealed class StrandedTuneKey
    {
        public StrandedTuneKey(long episode, TuneReading reading, Radio radio, long onGen, long onNumber, LateOwnKeyWatch? fromWatch = null,
            bool onCachedSource = false)
        {
            Episode = episode; Reading = reading; Radio = radio; OnGen = onGen; OnNumber = onNumber; FromWatch = fromWatch;
            OnCachedSource = onCachedSource;
            _sourceConfirmed = onCachedSource ? 0 : 1;
        }

        private int _sourceConfirmed;

        /// <summary>
        /// Its transmit source has been read as TUNE at a point where the
        /// radio's interlock line was whole (repair round 6, Codex's stranded
        /// recheck 5): the tone's fall, the source's own report, or the end of
        /// an interlock line. A key recognised at a state's change, part-way
        /// through its line, is unconfirmed until one of those.
        /// </summary>
        public bool SourceConfirmed => Volatile.Read(ref _sourceConfirmed) != 0;

        /// <summary>Confirm it; true only for the call that did.</summary>
        public bool ConfirmSource() => Interlocked.Exchange(ref _sourceConfirmed, 1) == 0;

        private int _unkeyTaken, _unkeyOutcomeTold, _unkeyWritten;
        private long _unkeyGen;

        /// <summary>Its automatic unkey is taken (J1, repair round 6); true only for the one call that took it. Once per stranded key.</summary>
        public bool TakeUnkey() => Interlocked.Exchange(ref _unkeyTaken, 1) == 0;

        /// <summary>Its automatic unkey was taken.</summary>
        public bool UnkeyTaken => Volatile.Read(ref _unkeyTaken) != 0;

        /// <summary>The tune write generation of its automatic unkey; 0 before it is asked. That write does not end this key at its bytes: the interlock letting go does.</summary>
        public long UnkeyGen => Interlocked.Read(ref _unkeyGen);

        public void NoteUnkeyGen(long gen) => Interlocked.CompareExchange(ref _unkeyGen, gen, 0);

        /// <summary>Its automatic unkey reached the bytes and was written.</summary>
        public bool UnkeyWritten => Volatile.Read(ref _unkeyWritten) != 0;

        public void NoteUnkeyWritten() => Interlocked.Exchange(ref _unkeyWritten, 1);

        private int _letGo;

        /// <summary>
        /// The radio let it go: its interlock left the keyed states for READY
        /// or RECEIVE (repair round 7). With <see cref="UnkeyWritten"/>, its
        /// automatic unkey took, in whichever order the two are seen: the
        /// radio's READY can be read before the unkey's writer returns.
        /// </summary>
        public bool LetGo => Volatile.Read(ref _letGo) != 0;

        public void NoteLetGo() => Interlocked.Exchange(ref _letGo, 1);

        /// <summary>Its unkey's outcome told; true only for the one call that tells it.</summary>
        public bool TakeUnkeyOutcome() => Interlocked.Exchange(ref _unkeyOutcomeTold, 1) == 0;

        /// <summary>Its unkey's outcome has been told.</summary>
        public bool UnkeyOutcomeTold => Volatile.Read(ref _unkeyOutcomeTold) != 0;

        private int _failurePosted;

        /// <summary>Its "did not take" was raised for the window to say (repair round 9): posted, not yet known to be said.</summary>
        public void NoteFailurePosted() => Interlocked.Exchange(ref _failurePosted, 1);

        /// <summary>
        /// Its posted "did not take" was not said (repair round 9): the outcome
        /// is open again, once, so a later "it took" can be told. True only for
        /// the call that reopened it; false when no failure was posted.
        /// </summary>
        public bool ReopenAfterAFailureNotSaid()
        {
            if (Interlocked.CompareExchange(ref _failurePosted, 0, 1) != 1) return false;
            Interlocked.Exchange(ref _unkeyOutcomeTold, 0);
            return true;
        }

        private long _unkeyTakenAt;

        /// <summary>When its automatic unkey was taken, for its retries' deadline (repair round 9).</summary>
        public void NoteUnkeyTakenNow() => Interlocked.Exchange(ref _unkeyTakenAt, System.Diagnostics.Stopwatch.GetTimestamp());

        /// <summary>How long since its automatic unkey was taken; the bound's own length when it never was.</summary>
        public TimeSpan SinceUnkeyTaken
        {
            get
            {
                long at = Interlocked.Read(ref _unkeyTakenAt);
                return at == 0 ? TimeSpan.FromMilliseconds(StrandedUnkeyBoundMs) : System.Diagnostics.Stopwatch.GetElapsedTime(at);
            }
        }

        private int _unkeyRetryQueued, _unkeyAttempts;

        /// <summary>Its automatic unkey's next attempt after contention is queued; true only for the call that queued it, so at most one is in flight (repair round 9).</summary>
        public bool TakeUnkeyRetry() => Interlocked.Exchange(ref _unkeyRetryQueued, 1) == 0;

        /// <summary>That attempt has run, or was dropped: another may be queued.</summary>
        public void UnkeyRetryRan() => Interlocked.Exchange(ref _unkeyRetryQueued, 0);

        private int _awaitingWholeLine;
        private long _awaitingGen, _awaitingAsked;
        private OwnKey? _awaitingTuneOffFor;

        /// <summary>Its automatic unkey refused only for a stale line, and waits for a new whole one (repair round 9): what its next attempt needs.</summary>
        public void AwaitWholeLine(long gen, OwnKey? tuneOffFor, long asked)
        {
            lock (this)
            {
                _awaitingGen = gen; _awaitingTuneOffFor = tuneOffFor; _awaitingAsked = asked;
                _awaitingWholeLine = 1;
            }
        }

        /// <summary>Take the wait for a whole line, once; false when none is waiting.</summary>
        public bool TakeAwaitingWholeLine(out long gen, out OwnKey? tuneOffFor, out long asked)
        {
            lock (this)
            {
                gen = _awaitingGen; tuneOffFor = _awaitingTuneOffFor; asked = _awaitingAsked;
                if (_awaitingWholeLine == 0) return false;
                _awaitingWholeLine = 0;
                return true;
            }
        }

        /// <summary>One more attempt of its automatic unkey's write; the attempt's number.</summary>
        public int NoteUnkeyAttempt() => Interlocked.Increment(ref _unkeyAttempts);

        /// <summary>The unkey's bound, while it runs.</summary>
        public IDisposable? UnkeyBound { get; set; }

        /// <summary>The newest tune write generation asked when its automatic unkey was taken: a tune write asked after it (an ON retried, the operator's Stop) is its own decision, and the unkey stands down for it.</summary>
        public long TuneWritesAskedAtUnkey { get; set; }

        /// <summary>
        /// Recognised late on a transmit source not freshly reported for this
        /// key (repair round 5, Codex's stranded recheck 4): FlexLib sets an
        /// interlock line's state before its source, so at the state's change
        /// the source read is the previous line's. A fresh source for the same
        /// key that is not a tune withdraws it.
        /// </summary>
        public bool OnCachedSource { get; }

        /// <summary>The command connection it was recognised on (repair round 6): a fall on another connection is not its repeat. Null in a hand-built record: unknown, so it matches.</summary>
        public object? Connection { get; init; }

        /// <summary>
        /// The late-key watch this key was recognised from, or null for a key
        /// recognised at its tone's own fall (repair round 5, Codex's stranded
        /// recheck 4). Such a key's ON has no provenance left but the watch:
        /// the bound ended the rest. So when its tone comes back, the watch is
        /// kept, and a later fall of that tone is judged against it again.
        /// </summary>
        public LateOwnKeyWatch? FromWatch { get; }
        public long Episode { get; }
        public TuneReading Reading { get; }
        public Radio Radio { get; }

        /// <summary>The generation of our tune ON this key belongs to: only a tune write of ours after it ends it at the bytes.</summary>
        public long OnGen { get; }

        /// <summary>That ON's own number (#1442's numbering): its end ends that ON's request and no other (repair round 4).</summary>
        public long OnNumber { get; }
    }

    /// <summary>
    /// The early zero's ON, still watched after its question ended (repair
    /// round 4, Codex's stranded recheck 3): the bound or the NotKeyed answer
    /// completed the fall as ordinary, and a later interlock report naming
    /// our handle TRANSMITTING, source TUNE, with the tone still down is that
    /// ON's key stranded. Nothing here is shown or said, and nothing is sent.
    /// </summary>
    private sealed class LateOwnKeyWatch
    {
        public LateOwnKeyWatch(Radio radio, long onGen, long onNumber, InterlockState stateAtHold, long keyOnsAt)
        {
            Radio = radio; OnGen = onGen; OnNumber = onNumber; StateAtHold = stateAtHold; KeyOnsAt = keyOnsAt;
        }

        /// <summary>The command connection its ON was held on (repair round 6): on any other, it is not watched. Null: unknown, so it matches.</summary>
        public object? Connection { get; init; }
        public Radio Radio { get; }
        public long OnGen { get; }
        public long OnNumber { get; }

        /// <summary>The interlock state the early zero was held on: a report decides only once the state has moved from it.</summary>
        public InterlockState StateAtHold { get; }

        /// <summary>
        /// <see cref="_keyOnsWritten"/> when the early zero was held: a key
        /// ON of ours that reached its bytes since ends the watch (repair round
        /// 5). This was <see cref="TransmissionsAsked"/> until then, which
        /// counts ASKS: a Tune refused at admission, dropped or revoked before
        /// its bytes wrote nothing, and ended the only written ON's watch.
        /// </summary>
        public long KeyOnsAt { get; }

        /// <summary>A report made after the zero has moved the interlock. Under the record's own lock.</summary>
        public bool Moved { get; set; }

        /// <summary>
        /// While a write that may replace the watched ON was in its writer,
        /// the radio reported our key keyed (repair round 8, Codex's unasked
        /// recheck 7, B1). Under the record's own lock.
        /// </summary>
        public bool OurKeySeenWhileAWriteWaited { get; set; }

        /// <summary>
        /// Why the key the radio reported while a write waited has ended: a
        /// report after <see cref="OurKeySeenWhileAWriteWaited"/> with our key
        /// no longer keyed, or another client's key (repair round 8). Set, the
        /// watch is over at its next decision, whatever the radio reads then.
        /// Under the record's own lock.
        /// </summary>
        public string? EndedWhileAWriteWaited { get; set; }
    }

    private LateOwnKeyWatch? _lateOwnKeyWatch;

    /// <summary>For tests and the trace: an early zero's ON is still watched for a late report of our key (repair round 4).</summary>
    internal bool LateOwnKeyWatched => Volatile.Read(ref _lateOwnKeyWatch) != null;

    private StrandedTuneKey? _strandedTune;

    /// <summary>
    /// Every stranded key's number, across every rig this process has made
    /// (repair round 3, Codex's stranded recheck B2). The main window keeps
    /// one notice for the life of the app while a reconnect makes a new
    /// FlexBase; numbered per rig, the new rig's first stranded key was
    /// number 1 again, which the notice had already settled, so its first
    /// warning was never said.
    /// </summary>
    private static long s_strandedTuneEpisodes;

    /// <summary>This rig's newest stranded key's number; 0 before its first.</summary>
    private long _strandedTuneEpisodes;

    /// <summary>A fall the interlock has not yet decided (repair round 2): held, with no fall raised, until an interlock report decides it.</summary>
    private sealed class UndecidedTuneFall
    {
        public UndecidedTuneFall(Radio radio, long onGen) { Radio = radio; OnGen = onGen; }
        public Radio Radio { get; }
        public long OnGen { get; }

        /// <summary>An early zero (repair round 3): held on an interlock reading from before our ON, so only a report made after the zero decides it.</summary>
        public bool EarlyZero { get; init; }

        /// <summary>The interlock state the early zero was held on.</summary>
        public InterlockState StateAtHold { get; init; }

        /// <summary>The number of the tune ON this fall belongs to (#1442's numbering): its NotKeyed answer decides an early zero, and its completion ends that ON's request and no other (repair round 4).</summary>
        public long OnNumber { get; init; }

        /// <summary><see cref="_keyOnsWritten"/> when it was held (repair round 5): carried to the late-key watch.</summary>
        public long KeyOnsAt { get; init; }

        /// <summary>A report made after the zero has moved the interlock: from here it is an ordinary undecided fall, and the bound no longer applies. Under the record's own lock.</summary>
        public bool Moved { get; set; }

        /// <summary>The bound's timer, kept so it is not collected before it fires.</summary>
        public IDisposable? Bound { get; set; }

        /// <summary>The command connection it was held on (repair round 6): a fall on another connection is not its repeat.</summary>
        public object? Connection { get; init; }
    }

    /// <summary>
    /// A fall of the tune flag is a repeat of the one a record already holds
    /// (repair round 6, Codex's stranded recheck 5): no newer tune ON of ours
    /// has reached its bytes since the record's ON (<paramref name="onGen"/>),
    /// and it is on the record's own connection. Otherwise the fall belongs
    /// to the newer tune, and is judged afresh.
    /// </summary>
    private bool IsTheSameTunesFall(Radio r, long onGen, object? connection) =>
        Interlocked.Read(ref _ourTuneOnGen) <= onGen
        && (connection == null || ReferenceEquals(connection, r.CurrentCommandConnection));

    /// <summary>
    /// How long an early zero is held when no report decides it (repair round
    /// 3, Codex's stranded recheck B1). <b>A builder's choice, for Noel:</b>
    /// the tune answer's own window (<see cref="global::Radios.TuneAnswer.WaitMs"/>, 1.5 s,
    /// the time the app already gives the radio to key a tune before saying
    /// it did not). The zero comes after our ON's bytes, which come after the
    /// press, so the answer's NotKeyed normally arrives first and decides it;
    /// this bound is for a tune with no answer watching it.
    /// </summary>
    internal const int EarlyZeroHoldMs = global::Radios.TuneAnswer.WaitMs;

    /// <summary>Starts the bound's timer: after the given milliseconds, run the action once. For tests, which run it themselves.</summary>
    internal Func<int, Action, IDisposable?> StartEarlyZeroBound { get; set; } =
        (ms, action) => new Timer(_ => action(), null, ms, Timeout.Infinite);

    /// <summary>The number of our tune ON at its bytes, beside <see cref="_ourTuneOnGen"/> (repair round 3).</summary>
    private long _ourTuneOnNumber;

    /// <summary>1 once an interlock report since our tune ON's bytes has named a handle (repair round 3).</summary>
    private int _interlockNamedSinceOurOn;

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

    /// <summary>Our tune ON of generation <paramref name="gen"/> is at the bytes: it is ours on the air from here (repair round 2). No interlock report has named a handle for it yet (repair round 3).</summary>
    private void NoteOurTuneOnAtTheBytes(long gen, long onNumber)
    {
        Interlocked.Exchange(ref _ourTuneOnNumber, onNumber);
        Volatile.Write(ref _interlockNamedSinceOurOn, 0);
        Interlocked.Exchange(ref _ourTuneOnGen, gen);
        // Admitted, not yet written (repair round 6): an older early zero's
        // watch ends when this ON's writer returns written (its finally,
        // through NoteTuneWriteAtTheBytes), and stands when it did not. Until
        // then the watch decides nothing (DecideLateOwnKey).
    }

    /// <summary>A tune ON of ours reached the bytes and no end of it has been seen (repair round 2).</summary>
    private bool OurTuneOnWritten => Interlocked.Read(ref _ourTuneOnGen) != 0;

    /// <summary>Our tune has ended (repair round 2): its ON no longer makes a tune flag ours.</summary>
    private void ForgetOurTuneOn(string why)
    {
        long was = Interlocked.Exchange(ref _ourTuneOnGen, 0);
        // Deferred (#1486): callers hold the tune's write lock, which a stop's tune off waits for.
        if (was != 0)
            Tracing.TraceLineDeferred("StrandedTune: our tune ON (write " + was + ") is no longer on the air - " + why, TraceLevel.Verbose);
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
    /// The radio names a transmit source, and it is not a tune (repair round
    /// 6, Codex's stranded recheck 5): a microphone, a footswitch, CW. Such a
    /// key is not our tune's, whatever its state and handle say, so it is
    /// never stranded, warned about or offered the Stop. None names nothing
    /// and is not this.
    /// </summary>
    internal static bool SourceIsNotATune(PTTSource source) => source != PTTSource.TUNE && source != PTTSource.None;

    /// <summary>
    /// Whether the radio said TUNE on THIS report (#1452, repair round 7,
    /// both of Codex's rechecks of round 6): true when the last interlock line
    /// read whole on the current connection is TRANSMITTING, naming our
    /// handle, carrying a single raw <c>TUNE</c> as its source, and FlexLib's
    /// cache still reads exactly that line (state, handle and source), so no
    /// later line has begun to change it. False for a line with no source, an
    /// empty one, a composite or an unknown token, all of which FlexLib's
    /// parser passes over, keeping the TUNE of an older line. Null when the
    /// radio's own lines cannot be read (its transport unreachable): then the
    /// caller's own reading is all there is, as before round 7.
    /// </summary>
    /// <remarks>
    /// Read from our own record, never carried: a decision deferred while a
    /// key writer of ours was in flight is judged again at that writer's
    /// outcome on this, so the report keeps its freshness through the wait
    /// only while it is still the connection's last, and a later line, or a
    /// later line's first field, takes it away.
    /// </remarks>
    private bool? TuneSourceFresh(Radio r)
    {
        if (!InterlockReports.Watch(r)) return null;
        uint ours = clientHandle;
        if (ours == 0 || ours == noClient) return false;
        return InterlockReports.LastLineNamesTransmittingTune(r.CurrentCommandConnection as CommandConnection, ours)
            && r.InterlockState == InterlockState.Transmitting && r.TXClientHandle == ours && r.PTTSource == PTTSource.TUNE;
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

    /// <summary>The number of this rig's current stranded key, or of its last one; 0 before the first. Numbers are unique across rigs (repair round 3), so a host that speaks later can ask whether it is still the same key on the same rig.</summary>
    public long TuneKeyStrandedEpisode => Interlocked.Read(ref _strandedTuneEpisodes);

    /// <summary>
    /// Stranded key <paramref name="episode"/> ended with the radio reporting
    /// our key down (#1452 repair round 8, Codex's unasked recheck 7, B2): its
    /// interlock left the keyed states, or named another client as the one
    /// transmitting. False for a strand that ended any other way (the
    /// connection went, the tone came back, its source was not a tune, a newer
    /// tune ON of ours), and while it is still up. A Stop pressed on a stranded
    /// key gives its feedback only on this.
    /// </summary>
    public bool TuneKeyStrandedLetGo(long episode) => episode != 0 && Interlocked.Read(ref _strandedKeyDownEpisode) == episode;

    /// <summary>The last stranded key whose end was the radio reporting our key down (repair round 8); 0 before the first.</summary>
    private long _strandedKeyDownEpisode;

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
        // flag (repair round 2, the ON writer race). It was judged once. But
        // only while it is the SAME tune's fall (repair round 6, Codex's
        // stranded recheck 5): a record for an older ON, or for another
        // connection, is not this fall. A Tune retried while an older key is
        // stranded writes a newer ON, and a zero that beats that ON's writer
        // is the newer ON's own fall; taken as the old one's repeat it was
        // lost, and the newer ON's bytes then ended the old record, so our
        // transmitter was keyed with no Stop and no warning.
        var already = Volatile.Read(ref _strandedTune);
        if (already != null && ReferenceEquals(already.Radio, r))
        {
            if (IsTheSameTunesFall(r, already.OnGen, already.Connection)) return true;
            if (Interlocked.CompareExchange(ref _strandedTune, null, already) == already)
                EndedStrandedTuneKey(already, "StrandedKeyNewerTuneOn", "a newer tune ON of ours (write "
                    + Interlocked.Read(ref _ourTuneOnGen) + ") or a new connection has taken its place, and this fall is that tune's");
        }
        var undecided = Volatile.Read(ref _undecidedTuneFall);
        if (undecided != null && ReferenceEquals(undecided.Radio, r))
        {
            if (IsTheSameTunesFall(r, undecided.OnGen, undecided.Connection)) return true;
            if (Interlocked.CompareExchange(ref _undecidedTuneFall, null, undecided) == undecided)
            {
                undecided.Bound?.Dispose();
                CompleteUndecidedTuneFall(undecided, "StrandedKeyNewerTuneOn", "a newer tune ON of ours (write "
                    + Interlocked.Read(ref _ourTuneOnGen) + ") or a new connection has taken its place, and this fall is that tune's");
            }
        }
        // A late key of ours whose tone came back and has fallen again
        // (repair round 5, Codex's stranded recheck 4): the bound ended its
        // ON's provenance and request, so only the watch can still read this
        // fall, against the written ON and the interlock naming our handle
        // TRANSMITTING, source TUNE.
        if (DecideLateOwnKey(r, sourceJustReported: false)) return true;
        if (!TuneFallMayBeOurs(out long onGen, out long onNumber)) return false;
        uint ours = clientHandle;
        TuneFallVerdict atTheFall = JudgeTuneFall(r.InterlockState, r.TXClientHandle, ours);
        // The source, at the fall (repair round 6, Codex's stranded recheck
        // 5): the tune flag is on the transmit line, read after the interlock
        // line it follows, so state, handle and source here are one report.
        // A key the radio names with a source that is not a tune is not our
        // tune's: the fall is ordinary. TUNE, or none named, as before.
        if (atTheFall != TuneFallVerdict.Ordinary && SourceIsNotATune(r.PTTSource))
        {
            Tracing.TraceLine("StrandedTune: the radio's tune flag fell with the interlock " + r.InterlockState + " tx_client_handle=0x"
                + r.TXClientHandle.ToString("X8") + " and source " + r.PTTSource + ", which is not a tune; an ordinary fall", TraceLevel.Info);
            return false;
        }
        switch (atTheFall)
        {
            case TuneFallVerdict.Stranded:
                // Confirmed at once only when the radio said TUNE on its last
                // interlock line (repair round 7, Codex's stranded recheck 6):
                // a missing, composite or unknown source on that line leaves
                // FlexLib's cache on an older TUNE, so the key is warned about
                // and offered the Stop, and waits for a line that says TUNE
                // before it is unkeyed by itself.
                StrandTuneKey(r, onGen, onNumber, "the radio's tune flag fell (a radio report)",
                    onCachedSource: TuneSourceFresh(r) == false);
                return true;
            case TuneFallVerdict.Undecided:
                Volatile.Write(ref _undecidedTuneFall, new UndecidedTuneFall(r, onGen) { OnNumber = onNumber, Connection = r.CurrentCommandConnection });
                WatchInterlockLineEnds(r);
                Tracing.TraceLine("StrandedTune: the radio's tune flag fell while our tune was asked, with the interlock "
                    + r.InterlockState + " tx_client_handle=0x" + r.TXClientHandle.ToString("X8")
                    + "; not yet decided, so the fall waits for the interlock's next report", TraceLevel.Info);
                return true;
            default:
                return HoldEarlyZero(r, onGen, onNumber);
        }
    }

    /// <summary>
    /// An early zero (repair round 3): our ON is at its bytes, no interlock
    /// report since has named a handle, and the interlock still reads idle
    /// from before it. Held, with our provenance kept, until a report made
    /// after it decides it, our own off, its NotKeyed answer, or the bound.
    /// False when the fall is not an early zero: ordinary, as before.
    /// </summary>
    private bool HoldEarlyZero(Radio r, long onGen, long onNumber)
    {
        if (Volatile.Read(ref _interlockNamedSinceOurOn) != 0) return false;
        InterlockState state = r.InterlockState;
        if (state is not (InterlockState.Ready or InterlockState.Receive or InterlockState.None)) return false;
        var hold = new UndecidedTuneFall(r, onGen)
        {
            EarlyZero = true,
            StateAtHold = state,
            OnNumber = onNumber,
            KeyOnsAt = Interlocked.Read(ref _keyOnsWritten),
            Connection = r.CurrentCommandConnection,
        };
        WatchInterlockLineEnds(r);
        lock (hold)
        {
            Volatile.Write(ref _undecidedTuneFall, hold);
            Tracing.TraceLine("StrandedTune: the radio's tune flag fell after our tune ON's bytes (write " + onGen
                + ") and before any interlock report since named a handle; the interlock still reads " + state
                + " from before it, which decides nothing, so the fall waits for a report made after it (at most "
                + EarlyZeroHoldMs + " ms)", TraceLevel.Info);
            try { hold.Bound = StartEarlyZeroBound(EarlyZeroHoldMs, () => EndEarlyZeroHoldAtItsBound(hold)); }
            catch (Exception ex) { Tracing.TraceLine("StrandedTune: the early zero's bound could not start - " + ex.Message, TraceLevel.Error); }
        }
        return true;
    }

    /// <summary>
    /// The bound (repair round 3): an early zero nothing decided completes as
    /// the ordinary fall it then was. Its ON is still watched for a late
    /// report of our key (repair round 4).
    /// </summary>
    private void EndEarlyZeroHoldAtItsBound(UndecidedTuneFall hold)
    {
        try
        {
            lock (hold)
            {
                if (hold.Moved) return;
                if (Interlocked.CompareExchange(ref _undecidedTuneFall, null, hold) != hold) return;
            }
            string why = "no interlock report decided the early zero within " + EarlyZeroHoldMs + " ms";
            if (CompleteUndecidedTuneFall(hold, "CarrierOff", why)) WatchForOurLateKey(hold, why);
        }
        catch (Exception ex) { Tracing.TraceLine("StrandedTune: the early zero's bound threw - " + ex.Message, TraceLevel.Error); }
    }

    /// <summary>
    /// The NotKeyed answer to tune ONs through <paramref name="through"/> was
    /// said (#1442): an early zero held for one of them is answered, and
    /// completes as the ordinary fall it then was (repair round 3). A fall the
    /// interlock has moved on from is the interlock's to decide.
    /// </summary>
    private void EndEarlyZeroHoldOnRevocation(long through)
    {
        var hold = Volatile.Read(ref _undecidedTuneFall);
        if (hold == null || !hold.EarlyZero || hold.OnNumber == 0 || hold.OnNumber > through) return;
        lock (hold)
        {
            if (hold.Moved) return;
            if (Interlocked.CompareExchange(ref _undecidedTuneFall, null, hold) != hold) return;
        }
        hold.Bound?.Dispose();
        string why = "the NotKeyed answer to its tune ON (number " + hold.OnNumber + ") was said";
        if (CompleteUndecidedTuneFall(hold, "CarrierOff", why)) WatchForOurLateKey(hold, why);
    }

    /// <summary>
    /// An early zero's question has ended, by its bound or its NotKeyed
    /// answer (repair round 4, Codex's stranded recheck 3): its fall is
    /// complete, but its ON is still watched, because a later interlock
    /// report can still show our key stranded. Then the radio's present
    /// reading is judged at once, so a report that landed while the question
    /// was ending is not missed.
    /// </summary>
    private void WatchForOurLateKey(UndecidedTuneFall hold, string why)
    {
        // Never after its own off (repair round 6, Codex's stranded recheck
        // 5): the bound took its record before an off of ours was written,
        // and publishes after it.
        string? obsolete = LateOwnKeyWatchObsolete(hold.Radio, hold.OnGen, hold.KeyOnsAt, hold.Connection);
        if (obsolete != null)
        {
            Tracing.TraceLine("StrandedTune: the early zero's question ended - " + why + "; its tune ON (write " + hold.OnGen
                + ") is not watched - " + obsolete, TraceLevel.Info);
            return;
        }
        WatchInterlockLineEnds(hold.Radio);
        var watch = new LateOwnKeyWatch(hold.Radio, hold.OnGen, hold.OnNumber, hold.StateAtHold, hold.KeyOnsAt) { Connection = hold.Connection };
        Volatile.Write(ref _lateOwnKeyWatch, watch);
        // An off written between the check and the publication: taken back.
        if (LateOwnKeyWatchObsolete(hold.Radio, hold.OnGen, hold.KeyOnsAt, hold.Connection) is string after
            && Interlocked.CompareExchange(ref _lateOwnKeyWatch, null, watch) == watch)
        {
            Tracing.TraceLine("StrandedTune: the early zero's tune ON (write " + hold.OnGen + ") is no longer watched - " + after, TraceLevel.Info);
            return;
        }
        Tracing.TraceLine("StrandedTune: the early zero's question ended - " + why + "; its tune ON (write " + hold.OnGen
            + ", number " + hold.OnNumber + ") is still watched, so a later report of our key TRANSMITTING without its tone is recognised",
            TraceLevel.Info);
        DecideLateOwnKey(hold.Radio, sourceJustReported: false);
    }

    /// <summary>
    /// An interlock report, or its transmit source, while an early zero's ON
    /// is watched (repair round 4). Only a report made after the zero
    /// decides: until the interlock's state moves from the one it was held
    /// on, its reading is the one from before our ON. Then TRANSMITTING
    /// naming our handle, source TUNE, with the tune flag still down, is our
    /// key stranded; PTT_REQUESTED or TRANSMITTING naming us or no handle is
    /// still on its way, and waits; anything else (idle, another client)
    /// confirms our key has ended, and the watch is over. A key ON of ours
    /// written since ends it too: a key of ours after it is that one's. An
    /// ask that never reached its bytes does not (repair round 5).
    /// </summary>
    /// <param name="sourceJustReported">Raised for the transmit source itself. FlexLib parses an interlock line's source AFTER its state, so at the state's change the source is the previous line's: only the source's own report may end the watch for naming a source that is not a tune.</param>
    /// <returns>True when it stranded our key (repair round 5: the tone's own fall asks it too).</returns>
    /// <param name="midLine">Raised at a state's or handle's change, part-way through an interlock line (repair round 6): while the line's end is watched, it decides there.</param>
    private bool DecideLateOwnKey(Radio r, bool sourceJustReported, bool midLine = false)
    {
        var watch = Volatile.Read(ref _lateOwnKeyWatch);
        if (watch == null || !ReferenceEquals(r, watch.Radio)) return false;
        if (midLine && LineEndsAreWatched) return false;
        // A write that may replace the watched ON is in its writer (repair
        // round 6, both of Codex's rechecks of round 5): a key ON of ours
        // admitted at its bytes and not yet settled, or a newer tune ON of
        // ours at its bytes. A report now may be that write's answer, so the
        // watch decides nothing: a written one ends it, and one that did not
        // write has the watch judged again.
        // But what the report says is kept (repair round 8, Codex's unasked
        // recheck 7, B1): our key reported keyed and then down while the
        // writer was in flight is a whole key that came and went, and the
        // settlement, reading only the radio's last state, saw the state the
        // zero was held on and kept the watch for a later key to be unkeyed on.
        if (Volatile.Read(ref _keyOnsUnsettled) > 0 || Interlocked.Read(ref _ourTuneOnGen) > watch.OnGen)
        {
            NoteReportWhileAWriteWaits(r, watch);
            return false;
        }
        bool strand = false, fresh = false;
        string why;
        lock (watch)
        {
            // Only a WRITE replaces the watched ON (repair round 5, Codex's
            // stranded recheck 4): a key ON of ours at its bytes since. An ask
            // that never reached its bytes (refused at admission, dropped,
            // revoked) wrote nothing, and the watched ON is still the only
            // explanation for a later report of our key.
            // And never on obsolete provenance (repair round 6, Codex's stranded
            // recheck 5): a tune write of ours written since, or another radio
            // or connection, as where the watch is published.
            // Nor once the key reported while a write waited has ended (repair round 8).
            string? obsolete = LateOwnKeyWatchObsolete(r, watch.OnGen, watch.KeyOnsAt, watch.Connection)
                ?? watch.EndedWhileAWriteWaited;
            if (obsolete != null) why = obsolete;
            else
            {
                InterlockState state = r.InterlockState;
                uint txClient = r.TXClientHandle;
                if (!watch.Moved)
                {
                    if (state == watch.StateAtHold) return false;
                    watch.Moved = true;
                }
                switch (JudgeTuneFall(state, txClient, clientHandle))
                {
                    case TuneFallVerdict.Undecided:
                        return false;
                    case TuneFallVerdict.Stranded:
                        // The tone back up is a tune the rise rules judge, not a key without its tone.
                        if (r.TXTune) return false;
                        PTTSource source = r.PTTSource;
                        if (source == PTTSource.TUNE)
                        {
                            strand = true;
                            why = "";
                            // Fresh only when the radio said TUNE on this
                            // report (repair round 7): read from our own
                            // record, so a whole report that arrived while a
                            // key writer of ours was in flight, and was
                            // deferred, is still fresh when that writer's
                            // failure has it judged again (Codex's unasked
                            // recheck 6, blocker 1), and a tone's fall after a
                            // whole TUNE line confirms on it (Codex's
                            // Review6_FailedTuneOnThenRealLateOwnKey). Before
                            // round 7 only the source's own report or the
                            // line's end counted, so both stranded on a cached
                            // source with no line still to come, and the
                            // automatic unkey never ran.
                            fresh = TuneSourceFresh(r) ?? sourceJustReported;
                        }
                        else if (sourceJustReported && source != PTTSource.None)
                            why = "the radio names our transmitter's source " + source + ", which is not a tune";
                        else return false;   // this key's source not yet reported
                        break;
                    default:
                        why = "the interlock reads " + state + " tx_client_handle=0x" + txClient.ToString("X8") + ", so our key has ended";
                        break;
                }
            }
            if (Interlocked.CompareExchange(ref _lateOwnKeyWatch, null, watch) != watch) return false;
        }
        if (strand)
            StrandTuneKey(r, watch.OnGen, watch.OnNumber,
                "the interlock names our handle TRANSMITTING, source TUNE"
                    + (fresh ? "" : " (a source not yet reported afresh for this key)")
                    + ", with the tune flag down, after the early zero's question ended",
                watch, onCachedSource: !fresh);
        else
            Tracing.TraceLine("StrandedTune: the early zero's tune ON (write " + watch.OnGen + ") is no longer watched - " + why, TraceLevel.Info);
        return strand;
    }

    /// <summary>
    /// A report while a write that may replace the watched ON is in its
    /// writer (repair round 8, Codex's unasked recheck 7, B1): the decision
    /// waits for the writer, but the report's place in the order is kept. Our
    /// key reported keyed is noted; a report after that with our key no
    /// longer keyed (receive, ready, a fault, a timeout, not ready), or with
    /// another client keyed, ends the key that came and went, and the watch is
    /// over at its next decision. A restatement of an idle state before any
    /// key decides nothing, nor does a keyed state naming no client.
    /// </summary>
    private void NoteReportWhileAWriteWaits(Radio r, LateOwnKeyWatch watch)
    {
        InterlockState state = r.InterlockState;
        uint txClient = r.TXClientHandle;
        bool keyed = state is InterlockState.PTTRequested or InterlockState.Transmitting or InterlockState.UnkeyRequested;
        string? ended = null;
        lock (watch)
        {
            if (watch.EndedWhileAWriteWaited != null || state == InterlockState.None) return;
            if (keyed && txClient == 0) return;
            if (keyed && txClient == clientHandle)
            {
                watch.OurKeySeenWhileAWriteWaited = true;
                return;
            }
            // Another client positively keyed ends the old ON's watch, as the
            // ordinary decision does, with or without a report of our key
            // first (repair round 9, Codex's unasked recheck 8, new blocker 1):
            // a foreign key and release while the writer waited collapsed to
            // READY, and the old watch stood for a later, unrelated key of ours.
            if (keyed)
                ended = watch.EndedWhileAWriteWaited = (watch.OurKeySeenWhileAWriteWaited
                        ? "our key, reported keyed while a write of ours waited in its writer, was then reported"
                        : "while a write of ours waited in its writer, the radio reported")
                    + " keyed by another client (0x" + txClient.ToString("X8") + ")";
            else if (!watch.OurKeySeenWhileAWriteWaited) return;
            else ended = watch.EndedWhileAWriteWaited = "our key, reported keyed while a write of ours waited in its writer, was then reported "
                + state;
        }
        Tracing.TraceLine("StrandedTune: the early zero's tune ON (write " + watch.OnGen + ") - " + ended
            + "; its watch ends at its next decision", TraceLevel.Info);
    }

    /// <summary>
    /// Key ONs of ours WRITTEN: their writer returned without failing (repair
    /// round 6, Codex's two rechecks of round 5). A watch ends when this moves
    /// past its own count. Counted at the admission question until then, and
    /// a write admitted whose writer then failed (TLS reports a failed write
    /// without closing the session) had already ended the watch: our key
    /// reported later had no Stop and no warning.
    /// </summary>
    private long _keyOnsWritten;

    /// <summary>
    /// Key ONs of ours admitted at their bytes whose writer has not yet said
    /// how it went (repair round 6). While one is unsettled a report of our
    /// key may be its answer or the watched ON's, so the watch decides
    /// nothing: it waits for the outcome, and is judged again after a failure.
    /// </summary>
    private int _keyOnsUnsettled;

    /// <summary>
    /// A key ON of ours (<paramref name="what"/>) is admitted at its bytes
    /// (repair round 6): its writer is next. Pending, not yet a replacement:
    /// the watch is kept until the writer's outcome. Called under the
    /// transport's write gate: it never waits.
    /// </summary>
    private void NoteOurKeyOnAdmitted(string what)
    {
        Interlocked.Increment(ref _keyOnsUnsettled);
        if (Volatile.Read(ref _lateOwnKeyWatch) != null)
            Tracing.TraceLine("StrandedTune: a key ON of ours (" + what + ") is admitted at its bytes; the early zero's watch waits for its writer's outcome",
                TraceLevel.Verbose);
    }

    /// <summary>
    /// The writer of a key ON of ours admitted at its bytes has returned
    /// (repair round 6). Written: a genuine replacement, so the watch is
    /// over. Not written (it failed, or threw, or was refused): the watch is
    /// kept and the radio's present reading judged against it. A writer that
    /// threw may have sent part of a line, so this does not take a failure as
    /// proof that nothing went out; it keeps only the watch, whose
    /// recognition still needs the radio's own report of our handle
    /// TRANSMITTING, source TUNE, with the tone down, which no `xmit 1` makes.
    /// Call it holding no lock when <paramref name="written"/> is false.
    /// </summary>
    private void SettleOurKeyOn(string what, bool written)
    {
        if (written) NoteOurKeyOnWritten(what);
        Interlocked.Decrement(ref _keyOnsUnsettled);
        if (!written && Volatile.Read(ref _lateOwnKeyWatch) != null)
        {
            Tracing.TraceLine("StrandedTune: a key ON of ours (" + what + ") was admitted and not written; the early zero's watch stands",
                TraceLevel.Info);
            JudgeLateOwnKeyNow();
        }
    }

    /// <summary>
    /// A key ON of ours (<paramref name="what"/>) was written (repair round 6:
    /// the writer returned without failing): a genuine replacement write, so
    /// an early zero's watch for an older tune ON is over. It never waits.
    /// </summary>
    private void NoteOurKeyOnWritten(string what)
    {
        Interlocked.Increment(ref _keyOnsWritten);
        var watch = Volatile.Read(ref _lateOwnKeyWatch);
        if (watch != null && Interlocked.CompareExchange(ref _lateOwnKeyWatch, null, watch) == watch)
            Tracing.TraceLine("StrandedTune: the early zero's tune ON (write " + watch.OnGen + ") is no longer watched - a key ON of ours ("
                + what + ") was written", TraceLevel.Info);
    }

    /// <summary>
    /// A key write of ours that is not an `xmit 1` (repair round 6, Codex's
    /// stranded recheck 5): a CW send's `cwx send`, the automatic tuner's
    /// `atu start`. Each keys our transmitter by its own road, so once
    /// written it replaces an early zero's watch as a key ON does; one that
    /// did not go out replaces nothing. The outcome is read from the pinned
    /// step this runs in, or from a pin of its own.
    /// </summary>
    /// <returns>Whether it was written.</returns>
    private bool WriteCountedAsOurKey(string what, Action write)
    {
        bool written;
        if (t_stepPin != null)
        {
            int before = PinnedWritesSoFar;
            write();
            written = PinnedWritesSoFar > before;
        }
        else if (theRadio?.CurrentCommandConnection is CommandConnection current)
        {
            using var pin = CommandWritePin.Pin(current);
            write();
            written = pin.Written > 0 && pin.Refusal == null;
        }
        else
        {
            write();
            written = false;
        }
        if (written) NoteOurKeyOnWritten(what);
        return written;
    }

    /// <summary>
    /// The radio's tune flag is up for a tune of ours, not one held as
    /// another station's (repair round 6): for the Tune carrier button's
    /// refresh, which checks the button for an adopted late rise and for a
    /// late strand's tone that came back before a posted refresh ran.
    /// Read-only; safe with no radio.
    /// </summary>
    public bool OurTuneToneUp
    {
        get
        {
            Radio radio = theRadio;
            return radio != null && TuneFlagNotAnotherStations(radio);
        }
    }

    /// <summary>
    /// Judge the watch on the radio's present reading (repair round 6), after
    /// a write that might have replaced it did not: a report that landed while
    /// it was unsettled is not missed.
    /// </summary>
    private void JudgeLateOwnKeyNow()
    {
        Radio r = theRadio;
        if (r != null) DecideLateOwnKey(r, sourceJustReported: false);
    }

    /// <summary>
    /// The radio reported its transmit source (repair round 5, Codex's
    /// stranded recheck 4): a late strand recognised on a source not freshly
    /// reported for its key is withdrawn when the source arrives and is not a
    /// tune. FlexLib parses the state before the source, so a TUNE left from
    /// the previous line (PTT_REQUESTED, source TUNE) was read for a key whose
    /// own source, a microphone or a footswitch, came a moment later. That
    /// key is not our tune's: its warning and its Stop were claims about the
    /// wrong key. Its end is told, and its fall completes, as any strand's.
    /// Nothing is sent.
    /// </summary>
    /// <param name="lineWhole">The source was read with its line whole: the source's own report or the line's end (repair round 6). A TUNE read then confirms the key.</param>
    private void RevalidateLateStrandOnItsSource(Radio r, bool lineWhole = true)
    {
        var stranded = Volatile.Read(ref _strandedTune);
        if (stranded == null || !ReferenceEquals(r, stranded.Radio)) return;
        PTTSource source = r.PTTSource;
        // Every stranded key, not only a late one (repair round 6, Codex's
        // stranded recheck 5): a key of ours whose source the radio now names
        // as not a tune is not our tune's key, however it was recognised.
        if (SourceIsNotATune(source))
        {
            if (Interlocked.CompareExchange(ref _strandedTune, null, stranded) != stranded) return;
            EndedStrandedTuneKey(stranded, "StrandedKeyNotATune", "the radio now names this key's source "
                + source + ", which is not a tune");
            return;
        }
        // Only a line that said TUNE itself confirms (repair round 7): a line
        // with no source, or a composite or unknown one, leaves FlexLib's
        // cache on an older TUNE, and confirms nothing. Nor does it withdraw
        // the key: the radio still names our handle transmitting, so its
        // warning and its Stop stand (a builder's choice, for Noel).
        if (lineWhole && source == PTTSource.TUNE && (TuneSourceFresh(r) ?? true) && stranded.ConfirmSource())
        {
            Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + ": its source reads TUNE with the interlock line whole; confirmed",
                TraceLevel.Info);
            OnStrandedSourceConfirmed(stranded);
        }
        // A new whole line saying TUNE on our handle, while the automatic
        // unkey waits for one after a stale line refused it (repair round 9).
        else if (lineWhole && source == PTTSource.TUNE && TuneSourceFresh(r) == true) ResumeStrandedUnkeyOnAWholeLine(stranded);
    }

    // ---- J1: a stranded key of ours is unkeyed by itself (repair round 6) ----

    /// <summary>How long the radio has, from the moment our automatic unkey is taken at the key's recognition (repair round 7; until then, from its write), to let go before the operator is told it did not take: the tune answer's own wait.</summary>
    internal const int StrandedUnkeyBoundMs = EarlyZeroHoldMs;

    /// <summary>Starts the unkey's bound's timer: after the given milliseconds, run the action once. For tests, which run it themselves.</summary>
    internal Func<int, Action, IDisposable?> StartStrandedUnkeyBound { get; set; } =
        (ms, action) => new Timer(_ => action(), null, ms, Timeout.Infinite);

    /// <summary>
    /// A stranded key of ours is about to be unkeyed by itself (J1, repair
    /// round 6), with its episode number: its first sentence is the unkey's
    /// outcome, not the stranded warning. Raised once per stranded key, on
    /// the thread that confirmed it, FlexLib's read loop included, so a
    /// subscriber must not wait.
    /// </summary>
    public event Action<long>? TuneKeyStrandedUnkeying;

    /// <summary>
    /// The outcome of a stranded key's automatic unkey (J1, repair round 6):
    /// its episode, and true when the interlock let go after our tune off
    /// was written, false when the key was still stranded at the bound (or
    /// the unkey could not be sent). Raised once per unkey, before the key's
    /// own end, on the thread that saw it; a subscriber must not wait.
    /// </summary>
    public event Action<long, bool>? TuneKeyStrandedUnkeyed;

    /// <summary>Set on the thread inside our automatic unkey's <see cref="TxTune"/> write, so its tune write generation is recorded on the key (J1).</summary>
    [ThreadStatic] private static StrandedTuneKey? t_strandedUnkeyFor;

    /// <summary>Why <paramref name="stranded"/> is not ours to unkey now; null when it is: still the stranded key, on the radio and connection it was recognised on, the tone down, and the interlock naming our handle TRANSMITTING, source TUNE, confirmed.</summary>
    private string? StrandedUnkeyRefused(StrandedTuneKey stranded)
    {
        Radio r = stranded.Radio;
        if (!ReferenceEquals(Volatile.Read(ref _strandedTune), stranded)) return "it is no longer the stranded key";
        if (!ReferenceEquals(r, theRadio)) return "the radio has changed";
        if (stranded.Connection != null && !ReferenceEquals(stranded.Connection, r.CurrentCommandConnection)) return "the connection has changed";
        if (r.TXTune) return "the tune tone is back";
        if (r.InterlockState != InterlockState.Transmitting) return "the interlock reads " + r.InterlockState;
        uint ours = clientHandle;
        if (ours == 0 || ours == noClient || r.TXClientHandle != ours)
            return "the radio names 0x" + r.TXClientHandle.ToString("X8") + " as the one transmitting";
        if (r.PTTSource != PTTSource.TUNE) return "the radio names source " + r.PTTSource;
        if (!stranded.SourceConfirmed) return "its source is not confirmed";
        // The radio's own last line, not FlexLib's cache (repair round 7): it
        // said TUNE, alone, on our handle TRANSMITTING, and nothing since.
        if (TuneSourceFresh(r) == false)
            return StaleLineRefusal + " (its last source named: "
                + (InterlockReports.LastNamedSource(r.CurrentCommandConnection as CommandConnection) ?? "none") + ")";
        return null;
    }

    /// <summary>The refusal of <see cref="StrandedUnkeyRefused"/>'s last question, freshness: every other part of the key's question passed.</summary>
    private const string StaleLineRefusal = "the radio's last interlock line did not say TUNE on our handle";

    /// <summary>Refused only because the radio's last line did not say TUNE whole (repair round 9): J1 waits for a new whole line, or its deadline.</summary>
    private static bool RefusedOnlyForAStaleLine(string? why) => why != null && why.StartsWith(StaleLineRefusal, StringComparison.Ordinal);

    /// <summary>
    /// J1 refused only because the radio's last line did not say TUNE whole
    /// (repair round 9, Codex's stranded recheck 8): a state-free source line
    /// cannot bring an old whole report back, so the unkey waits for a NEW
    /// whole line saying TUNE on our handle, inside its deadline, and then asks
    /// its whole question again. <paramref name="gen"/> 0: its first item
    /// refused, before any write was asked.
    /// </summary>
    private void StrandedUnkeyWaitsForAWholeLine(StrandedTuneKey stranded, long gen, OwnKey? tuneOffFor, long asked)
    {
        stranded.AwaitWholeLine(gen, tuneOffFor, asked);
        Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + ": the automatic unkey waits for a new whole interlock line saying TUNE"
            + " on our handle, or its deadline", TraceLevel.Info);
    }

    /// <summary>A new whole line said TUNE on our handle while J1 waited for one (repair round 9): its unkey is asked again, once, inside its deadline.</summary>
    private void ResumeStrandedUnkeyOnAWholeLine(StrandedTuneKey stranded)
    {
        if (!stranded.TakeAwaitingWholeLine(out long gen, out OwnKey? tuneOffFor, out long asked)) return;
        string? why = stranded.UnkeyOutcomeTold ? "its outcome is already told"
            : stranded.SinceUnkeyTaken.TotalMilliseconds >= StrandedUnkeyBoundMs ? "its " + StrandedUnkeyBoundMs + " ms deadline has passed"
            : !ReferenceEquals(Volatile.Read(ref _strandedTune), stranded) ? "it is no longer the stranded key"
            : gen != 0 && Interlocked.Read(ref _tuneWriteGen) != gen ? "a tune write of ours was asked since"
            : !stranded.TakeUnkeyRetry() ? "an attempt is already on its way"
            : null;
        if (why != null)
        {
            Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + ": a new whole line said TUNE; the automatic unkey is not asked again - "
                + why, TraceLevel.Info);
            return;
        }
        bool queued = false;
        try
        {
            Action again = gen == 0
                ? () => { stranded.UnkeyRetryRan(); UnkeyStrandedTuneKey(stranded); }
                : () => RunStrandedUnkeyRetry(stranded, gen, tuneOffFor, asked);
            queued = q != null && q.Enqueue((FunctionDel)(() => again()), "StrandedTuneUnkeyOnAWholeLine",
                () =>
                {
                    stranded.UnkeyRetryRan();
                    StrandedUnkeyDidNotTake(stranded, "the command queue dropped its retry when it closed");
                });
        }
        catch (Exception ex) { Tracing.TraceLine("StrandedTune: the unkey's retry could not be queued - " + ex.Message, TraceLevel.Error); }
        if (!queued) { stranded.UnkeyRetryRan(); return; }
        Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + ": a new whole line said TUNE on our handle; the automatic unkey is asked again",
            TraceLevel.Info);
    }

    /// <summary>
    /// A stranded key's TUNE source is confirmed (repair round 6): unkey it by
    /// itself (J1), once. The forced tune off is queued, never sent from here:
    /// this runs on FlexLib's read loop.
    /// </summary>
    private void OnStrandedSourceConfirmed(StrandedTuneKey stranded)
    {
        string? why = StrandedUnkeyRefused(stranded);
        if (why != null)
        {
            Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + " is not unkeyed by itself - " + why, TraceLevel.Info);
            return;
        }
        if (!stranded.TakeUnkey()) return;
        stranded.NoteUnkeyTakenNow();
        stranded.TuneWritesAskedAtUnkey = Interlocked.Read(ref _tuneWriteGen);
        Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + ": our own key is stranded, source TUNE confirmed;"
            + " JJ Flexible unkeys it by itself with the Stop's forced tune off (J1)", TraceLevel.Warning);
        try { TuneKeyStrandedUnkeying?.Invoke(stranded.Episode); }
        catch (Exception ex) { Tracing.TraceLine("StrandedTune: a listener threw - " + ex.Message, TraceLevel.Error); }
        // The deadline starts here, at recognition (repair round 7, Codex's
        // stranded recheck 6), not when the command queue reaches the unkey:
        // the listeners hold the warning back while it is on its way, so a
        // queue held up behind another item held the warning, the reminder
        // and the Stop's sentence back with it, for as long as it stalled.
        // Now, if the radio has not let go by the deadline (the off not yet
        // written, or written and not taken), the operator is told, and the
        // warning, the reminder and the Stop come back. The unkey's own write
        // still asks its own question whenever it runs.
        try { stranded.UnkeyBound = StartStrandedUnkeyBound(StrandedUnkeyBoundMs, () => StrandedUnkeyBoundReached(stranded)); }
        catch (Exception ex)
        {
            Tracing.TraceLine("StrandedTune: the unkey's bound could not start - " + ex.Message, TraceLevel.Error);
            StrandedUnkeyDidNotTake(stranded, "its bound could not start");
        }
        // Ended meanwhile (the radio let go, another client, a reconnect): its end disposed no bound yet started.
        if (!ReferenceEquals(Volatile.Read(ref _strandedTune), stranded)) stranded.UnkeyBound?.Dispose();
        bool queued = false;
        try
        {
            queued = q != null && q.Enqueue((FunctionDel)(() => UnkeyStrandedTuneKey(stranded)), "StrandedTuneUnkey",
                () => StrandedUnkeyDidNotTake(stranded, "the command queue dropped it when it closed"));
        }
        catch (Exception ex) { Tracing.TraceLine("StrandedTune: the unkey could not be queued - " + ex.Message, TraceLevel.Error); }
        if (!queued) StrandedUnkeyDidNotTake(stranded, "the command queue did not take it");
    }

    /// <summary>The automatic unkey, on the command queue (J1): asked again, then the Stop's own write. Its bound started at its recognition (repair round 7).</summary>
    private void UnkeyStrandedTuneKey(StrandedTuneKey stranded)
    {
        string? why = StrandedUnkeyRefused(stranded);
        // A tune write of ours asked since it was taken (the operator's Stop,
        // or an ON retried) is that write's own decision: the Stop is already
        // on its way, and a retried ON is not revoked by an unkey it did not
        // ask for. Its bound still runs, so a key left stranded is said.
        if (why == null && Interlocked.Read(ref _tuneWriteGen) != stranded.TuneWritesAskedAtUnkey)
            why = "a tune write of ours was asked since";
        if (why == null)
        {
            t_strandedUnkeyFor = stranded;
            try { TxTune = false; }
            finally { t_strandedUnkeyFor = null; }
            Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + ": the automatic unkey asked our forced tune off (write "
                + stranded.UnkeyGen + "); the key stays stranded until the interlock lets go", TraceLevel.Info);
        }
        else
        {
            Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + ": the automatic unkey sent nothing - " + why, TraceLevel.Info);
            if (RefusedOnlyForAStaleLine(why)) StrandedUnkeyWaitsForAWholeLine(stranded, 0, null, 0);
        }
        // Its bound has run since its recognition (repair round 7).
    }

    /// <summary>
    /// Why the automatic unkey's own write, tune write <paramref name="gen"/>,
    /// must not go now; null when it may (repair round 7, both of Codex's
    /// rechecks of round 6): the key's own question
    /// (<see cref="StrandedUnkeyRefused"/>: the same episode, radio and
    /// connection, the tone down, our handle TRANSMITTING on a fresh TUNE
    /// source) and no tune write of ours asked since this one. Reads memory
    /// only, so it may be asked under the transport's gates.
    /// </summary>
    private string? StrandedUnkeyWriteRefused(StrandedTuneKey stranded, long gen) =>
        StrandedUnkeyRefused(stranded)
        ?? (Interlocked.Read(ref _tuneWriteGen) != gen ? "a tune write of ours was asked since (write " + Interlocked.Read(ref _tuneWriteGen) + ")" : null);

    /// <summary>
    /// <see cref="StrandedUnkeyWriteRefused"/>, failing closed (repair round
    /// 8): a question that throws refuses the automatic unkey. The transport
    /// lets an unkey of ours go when its question throws, which is right for
    /// the operator's release and too permissive for an automatic decision
    /// about one episode.
    /// </summary>
    private string? StrandedUnkeyWriteRefusedOrUnknown(StrandedTuneKey stranded, long gen)
    {
        try { return StrandedUnkeyWriteRefused(stranded, gen); }
        catch (Exception ex) { return "its own question could not be answered (" + ex.Message + ")"; }
    }

    /// <summary>
    /// The automatic unkey's own write, on the command queue, holding the tune
    /// write lock (repair round 7, both of Codex's rechecks of round 6). The
    /// Stop's forced tune off and nothing else (<see cref="OwnTuneOff"/>, so
    /// another station's carrier refuses it at all three points as it refuses
    /// every release of ours). Until round 7 this was the ordinary off, a
    /// second queued item that asked only whose carrier it was: a key whose
    /// source turned to the microphone or a footswitch, an owner the radio no
    /// longer named, or a new connection, between the two items or at the
    /// bytes, was unkeyed anyway, and a refusal for another station's carrier
    /// became an owed release, sent once that carrier was gone. Now the key's
    /// own question is asked before the write, at the transport's admission
    /// and at the bytes, and a refusal is never owed: an automatic unkey for a
    /// key that is no longer the stranded one is not a debt. The operator's
    /// own Stop is the ordinary release, unchanged.
    /// </summary>
    private void StrandedUnkeyOff(StrandedTuneKey stranded, Radio radio, long gen, OwnKey? tuneOffFor, long asked)
    {
        string? why = StrandedUnkeyWriteRefusedOrUnknown(stranded, gen);
        if (why != null)
        {
            Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + ": the automatic unkey's tune off (write " + gen
                + ") sent nothing - " + why + "; nothing is owed", TraceLevel.Info);
            if (RefusedOnlyForAStaleLine(why) && Interlocked.Read(ref _tuneWriteGen) == gen)
                StrandedUnkeyWaitsForAWholeLine(stranded, gen, tuneOffFor, asked);
            return;
        }
        // The decision and the bytes are one moment for the radio's reports
        // (repair round 8, Codex's stranded recheck 7): FlexLib parses a line
        // before our own reader records it, both under the connection's
        // dispatch gate, so a line already parsed (FlexLib's cache still
        // reading TUNE for a source it cannot read) and not yet recorded passed
        // as the old TUNE, and the off went out over a key the radio no longer
        // named a tune. Round 8 took the dispatch gate here and held it while
        // the transport waited, unbounded, for an earlier writer, so the reader
        // was frozen and the question at the bytes read a stale record (repair
        // round 9, Codex's stranded recheck 8). Now the transport holds it, for
        // this write only (CommandWritePin.HoldReportsAtTheBytes, MIGRATION.md
        // item 25): taken at its admission question, bounded; kept to its bytes
        // when the write gate is free; let go BEFORE any wait for an earlier
        // writer and then only tried, never waited for, under the write gate;
        // held under both for the question at the bytes and the one forced line,
        // and let go with the write gate. So no report is dispatched between the
        // final question and the bytes, and none is held back while it waits. A
        // dispatch gate not had (a report part-way through its dispatch), or a
        // question that cannot be answered, fails it closed, sending nothing and
        // owing nothing; the strand, its warning, its Stop and its deadline
        // stand. Only this automatic off: the operator's ordinary release keeps
        // its own fail-open rule.
        bool written;
        string hold;
        string? contention;
        int attempt = stranded.NoteUnkeyAttempt();
        using (var reports = CommandWritePin.HoldReportsAtTheBytes())
        {
            written = OwnTuneOff(radio, stranded.Connection ?? radio.CurrentCommandConnection, "automatic unkey of stranded episode "
                + stranded.Episode, gen, tuneOffFor, asked, automatic: () => StrandedUnkeyWriteRefusedOrUnknown(stranded, gen));
            contention = reports.Contention;
            hold = (reports.WaitedForTheWriteGate
                    ? "it waited " + reports.WriteGateWait.TotalMilliseconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                        + " ms for the transport's write gate with the radio's reports NOT held, then tried the dispatch gate at its bytes: "
                    : "the radio's reports were held from its admission, with the write gate free: ")
                + (reports.HeldAtTheBytes ? "held at its bytes" : contention != null ? "a report was being dispatched" : "not reached");
        }
        Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + ": the automatic unkey's tune off (write " + gen + ", attempt "
            + attempt + ") was " + (written ? "written" : "NOT sent" + (contention != null ? " - " + contention : "") + "; nothing is owed")
            + " (" + hold + ")", TraceLevel.Info);
        if (!written)
        {
            // Refused for contention alone (a report being dispatched), it is
            // asked again within the episode's deadline (repair round 9).
            if (contention != null) RetryStrandedUnkeyAfterContention(stranded, gen, tuneOffFor, asked);
            return;
        }
        // Whether the radio's READY came first or comes later (repair round 7).
        stranded.NoteUnkeyWritten();
        TellStrandedUnkeyTookIfBoth(stranded);
    }

    /// <summary>
    /// The automatic unkey took (J1): its off was written AND the radio let
    /// the key go to READY or RECEIVE, told once whichever is seen second
    /// (repair round 7, Codex's stranded recheck 6). Each side records its own
    /// fact before asking for the other's, so one of them sees both.
    /// </summary>
    private void TellStrandedUnkeyTookIfBoth(StrandedTuneKey stranded)
    {
        if (!stranded.UnkeyWritten || !stranded.LetGo || !stranded.TakeUnkeyOutcome()) return;
        Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + ": the automatic unkey took", TraceLevel.Info);
        RaiseTuneKeyStrandedUnkeyed(stranded.Episode, took: true);
    }

    /// <summary>The automatic unkey's writes refused for contention alone (repair round 9). For tests.</summary>
    internal int StrandedUnkeyContentions => Volatile.Read(ref _strandedUnkeyContentions);
    private int _strandedUnkeyContentions;

    /// <summary>Why the automatic unkey is not asked again after contention; null when it may be: its outcome not yet told, inside its deadline, still the stranded key, and no tune write of ours asked since.</summary>
    private string? StrandedUnkeyRetryRefused(StrandedTuneKey stranded, long gen)
    {
        if (stranded.UnkeyOutcomeTold) return "its outcome is already told";
        if (stranded.SinceUnkeyTaken.TotalMilliseconds >= StrandedUnkeyBoundMs) return "its " + StrandedUnkeyBoundMs + " ms deadline has passed";
        if (!ReferenceEquals(Volatile.Read(ref _strandedTune), stranded)) return "it is no longer the stranded key";
        if (Interlocked.Read(ref _tuneWriteGen) != gen) return "a tune write of ours was asked since";
        return null;
    }

    /// <summary>
    /// The automatic unkey's write was refused for contention alone: a report
    /// was being dispatched when it was admitted, or at its bytes (repair
    /// round 9). That is not an answer about the key, so the same episode's
    /// off is queued again, the same write, asking the whole question again,
    /// until its deadline. At most one attempt is in flight, and an attempt
    /// runs only after the last one sent nothing, so the wire never carries
    /// two of its offs. Its deadline and its "did not take" are unchanged.
    /// </summary>
    private void RetryStrandedUnkeyAfterContention(StrandedTuneKey stranded, long gen, OwnKey? tuneOffFor, long asked)
    {
        Interlocked.Increment(ref _strandedUnkeyContentions);
        string? why = StrandedUnkeyRetryRefused(stranded, gen);
        if (why != null)
        {
            Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + ": the automatic unkey is not asked again - " + why, TraceLevel.Info);
            return;
        }
        if (!stranded.TakeUnkeyRetry()) return;
        bool queued = false;
        try
        {
            queued = q != null && q.Enqueue((FunctionDel)(() => RunStrandedUnkeyRetry(stranded, gen, tuneOffFor, asked)), "StrandedTuneUnkeyRetry",
                () =>
                {
                    stranded.UnkeyRetryRan();
                    StrandedUnkeyDidNotTake(stranded, "the command queue dropped its retry when it closed");
                });
        }
        catch (Exception ex) { Tracing.TraceLine("StrandedTune: the unkey's retry could not be queued - " + ex.Message, TraceLevel.Error); }
        if (!queued)
        {
            stranded.UnkeyRetryRan();
            Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + ": the automatic unkey's retry was not queued; its deadline still runs",
                TraceLevel.Info);
            return;
        }
        Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + ": the automatic unkey is asked again after contention ("
            + stranded.SinceUnkeyTaken.TotalMilliseconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
            + " ms since it was taken)", TraceLevel.Info);
    }

    /// <summary>The automatic unkey asked again after contention, on the command queue, holding the tune write lock as its first write did (repair round 9).</summary>
    private void RunStrandedUnkeyRetry(StrandedTuneKey stranded, long gen, OwnKey? tuneOffFor, long asked)
    {
        stranded.UnkeyRetryRan();
        lock (_tuneWriteGate)
        {
            string? why = StrandedUnkeyRetryRefused(stranded, gen);
            if (why != null)
            {
                Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + ": the automatic unkey's retry sent nothing - " + why, TraceLevel.Info);
                return;
            }
            StrandedUnkeyOff(stranded, stranded.Radio, gen, tuneOffFor, asked);
        }
    }

    private void StrandedUnkeyBoundReached(StrandedTuneKey stranded)
    {
        if (!ReferenceEquals(Volatile.Read(ref _strandedTune), stranded)) return;
        StrandedUnkeyDidNotTake(stranded, "the radio still reads our key stranded " + StrandedUnkeyBoundMs + " ms after its automatic unkey was taken");
    }

    /// <summary>The unkey did not take: the key stays stranded with its warning, reminder and Stop, and the operator is told (J1).</summary>
    private void StrandedUnkeyDidNotTake(StrandedTuneKey stranded, string why)
    {
        // Only while that strand is still up (repair round 8, Codex's
        // stranded recheck 7), as at its deadline: a queue that dropped the
        // unkey on closing, a queue that refused it, or a deadline that could
        // not start, after the radio let the key go, told the operator the
        // key was still transmitting. Its outcome is left untaken.
        if (!ReferenceEquals(Volatile.Read(ref _strandedTune), stranded))
        {
            Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + ": the automatic unkey did not run - " + why
                + "; the strand has already ended, so nothing is told", TraceLevel.Info);
            return;
        }
        if (!stranded.TakeUnkeyOutcome()) return;
        Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + ": the automatic unkey did not take - " + why
            + "; the warning, the reminder and the Stop remain", TraceLevel.Warning);
        // Posted, not yet said (repair round 9): the window says it only while
        // the key is still stranded, and tells this rig when it did not.
        stranded.NoteFailurePosted();
        RaiseTuneKeyStrandedUnkeyed(stranded.Episode, took: false);
    }

    /// <summary>The newest stranded key that has ended (repair round 9), for an outcome reopened after its end.</summary>
    private StrandedTuneKey? _lastEndedStrand;

    /// <summary>
    /// The window did not say stranded key <paramref name="episode"/>'s posted
    /// "did not take", because the key had already ended when it came to say
    /// it (#1452 repair round 9, Codex's stranded recheck 8). "Failure told"
    /// is not "failure posted": the rule of no second outcome holds only for a
    /// failure actually said. So the outcome is opened again, once, and when
    /// the off was written and the radio let that key go, "it took" is told
    /// now. A failure that was said keeps the rule: nothing more is told.
    /// </summary>
    public void TuneKeyStrandedUnkeyFailureNotSaid(long episode)
    {
        var stranded = Volatile.Read(ref _strandedTune);
        if (stranded?.Episode != episode) stranded = Volatile.Read(ref _lastEndedStrand);
        if (stranded == null || stranded.Episode != episode || !stranded.ReopenAfterAFailureNotSaid()) return;
        Tracing.TraceLine("StrandedTune: episode " + episode + ": the automatic unkey's failure was not said; its outcome is open again"
            + (stranded.UnkeyWritten && stranded.LetGo ? ", and it took" : ""), TraceLevel.Info);
        TellStrandedUnkeyTookIfBoth(stranded);
    }

    private void RaiseTuneKeyStrandedUnkeyed(long episode, bool took)
    {
        try { TuneKeyStrandedUnkeyed?.Invoke(episode, took); }
        catch (Exception ex) { Tracing.TraceLine("StrandedTune: a listener threw - " + ex.Message, TraceLevel.Error); }
    }

    // ---- the end of an interlock line (repair round 6, Codex's stranded recheck 5) ----
    //
    // FlexLib raises an interlock line's fields one at a time, in the line's
    // order (tx_client_handle, state, reason, source), so a decision at the
    // state's change reads the previous line's source. InterlockReports
    // raises Reported after the whole line is parsed: a point where state,
    // handle and source are one report. Watched only while a fall is held, a
    // key is stranded, or a late key is watched.

    private Action<CommandConnection>? _lineEndWatch;

    /// <summary>True while the end of each interlock line is watched for this rig.</summary>
    private bool LineEndsAreWatched => Volatile.Read(ref _lineEndWatch) != null;

    private bool LineEndDecisionPending =>
        Volatile.Read(ref _undecidedTuneFall) != null || Volatile.Read(ref _strandedTune) != null || Volatile.Read(ref _lateOwnKeyWatch) != null;

    /// <summary>Watch the end of each interlock line, when the radio's interlock reports can be read. Idempotent.</summary>
    private void WatchInterlockLineEnds(Radio r)
    {
        if (LineEndsAreWatched || !InterlockReports.Watch(r)) return;
        Action<CommandConnection> handler = InterlockLineEnded;
        if (Interlocked.CompareExchange(ref _lineEndWatch, handler, null) == null) InterlockReports.Reported += handler;
    }

    private void StopWatchingInterlockLineEnds()
    {
        var handler = Interlocked.Exchange(ref _lineEndWatch, null);
        if (handler != null) InterlockReports.Reported -= handler;
    }

    private void InterlockLineEnded(CommandConnection connection)
    {
        Radio r = theRadio;
        if (r == null) { StopWatchingInterlockLineEnds(); return; }
        if (!ReferenceEquals(connection, r.CurrentCommandConnection)) return;
        DecideUndecidedTuneFall(r, lineWhole: true);
        DecideLateOwnKey(r, sourceJustReported: true);
        RevalidateLateStrandOnItsSource(r, lineWhole: true);
        if (LineEndDecisionPending) return;
        StopWatchingInterlockLineEnds();
        // A record made meanwhile watches again.
        if (LineEndDecisionPending) WatchInterlockLineEnds(r);
    }

    /// <summary>
    /// The newest tune write of ours WRITTEN, by generation (repair round 6,
    /// Codex's stranded recheck 5): an ON or an off whose writer returned
    /// with its bytes gone. Facts, not intent: an ask, a queued write or a
    /// refused one never moves it.
    /// </summary>
    private long _newestTuneWritten;

    private void NoteTuneWritten(long gen)
    {
        long seen;
        do
        {
            seen = Interlocked.Read(ref _newestTuneWritten);
            if (seen >= gen) return;
        }
        while (Interlocked.CompareExchange(ref _newestTuneWritten, gen, seen) != seen);
    }

    /// <summary>
    /// Why a watch for the tune ON written as <paramref name="onGen"/> on
    /// <paramref name="connection"/> is obsolete; null when it is not (repair
    /// round 6, Codex's stranded recheck 5). Asked where a watch is published
    /// AND where one is consumed: a newer tune write of ours written since (an
    /// off of ours, or a newer ON), a key ON of ours written since, or another
    /// radio or connection. A watch published after its own off, by a bound
    /// or a returning tone that took its record before the off and published
    /// after it, would read a later report of our key as that ended ON's.
    /// </summary>
    private string? LateOwnKeyWatchObsolete(Radio r, long onGen, long keyOnsAt, object? connection)
    {
        long written = Interlocked.Read(ref _newestTuneWritten);
        if (written > onGen) return "a tune write of ours (write " + written + ") was written after its ON";
        if (Interlocked.Read(ref _keyOnsWritten) != keyOnsAt) return "a key ON of ours was written since";
        if (!ReferenceEquals(r, theRadio)) return "the radio has changed";
        if (connection != null && !ReferenceEquals(connection, r.CurrentCommandConnection)) return "the connection has changed";
        return null;
    }

    /// <summary>A tune write of ours of generation <paramref name="gen"/> reached the bytes: an early zero's watch for an older ON is over (repair round 4).</summary>
    private void EndLateOwnKeyWatchAfterWrite(long gen, string why)
    {
        var watch = Volatile.Read(ref _lateOwnKeyWatch);
        if (watch == null || gen <= watch.OnGen) return;
        if (Interlocked.CompareExchange(ref _lateOwnKeyWatch, null, watch) == watch)
            Tracing.TraceLine("StrandedTune: the early zero's tune ON (write " + watch.OnGen + ") is no longer watched - " + why, TraceLevel.Info);
    }

    /// <summary>
    /// A fall of the tune flag may be our tune's: a tune of ours is asked with
    /// no off since (an off clears the request at its ask), its ON has reached
    /// the bytes (<see cref="_ourTuneOnGen"/>), and we have a client handle.
    /// </summary>
    private bool TuneFallMayBeOurs(out long onGen, out long onNumber)
    {
        onGen = Interlocked.Read(ref _ourTuneOnGen);
        onNumber = Interlocked.Read(ref _ourTuneOnNumber);
        bool asked;
        lock (_tuneFactGate) asked = _tuneRequested;
        uint ours = clientHandle;
        return asked && onGen != 0 && ours != 0 && ours != noClient;
    }

    /// <summary>Record a stranded key and tell the listeners. Once per key.</summary>
    /// <param name="fromWatch">The late-key watch it was recognised from (repair round 5); null otherwise.</param>
    /// <param name="onCachedSource">Recognised late on a source not freshly reported for this key (repair round 5): revalidated when the source arrives.</param>
    private void StrandTuneKey(Radio r, long onGen, long onNumber, string how, LateOwnKeyWatch? fromWatch = null, bool onCachedSource = false)
    {
        TuneReading now = ReadTuneStanding();
        long episode = Interlocked.Increment(ref s_strandedTuneEpisodes);
        Interlocked.Exchange(ref _strandedTuneEpisodes, episode);
        WatchInterlockLineEnds(r);
        var stranded = new StrandedTuneKey(episode, now, r, onGen, onNumber, fromWatch, onCachedSource)
        {
            Connection = r.CurrentCommandConnection,
        };
        Volatile.Write(ref _strandedTune, stranded);
        Tracing.TraceLine("StrandedTune: episode " + episode + ": " + how + " while our tune"
            + " was asked with no off since, and the interlock reads " + now
            + "; our transmitter is still keyed without the tune tone, so the fall waits for the interlock"
            + " (no tuneResult, no TuneCarrierFell)", TraceLevel.Warning);
        try { TuneKeyStrandedBegan?.Invoke(episode); }
        catch (Exception ex) { Tracing.TraceLine("StrandedTune: a listener threw - " + ex.Message, TraceLevel.Error); }
        // Its source read with the line whole (repair round 6): confirmed now.
        // Otherwise the source's own report or the line's end confirms it,
        // and with no line ends to watch, the reading it was recognised on is
        // all there will be.
        if (!onCachedSource || !LineEndsAreWatched)
        {
            stranded.ConfirmSource();
            OnStrandedSourceConfirmed(stranded);
        }
    }

    /// <summary>
    /// The radio reported its interlock (its state or its transmitting
    /// client): a stranded key ends when the interlock leaves the keyed
    /// states or names another client, and its deferred fall completes then.
    /// </summary>
    private void NoteInterlockForStrandedTune(Radio r)
    {
        // A report naming a handle since our ON's bytes (repair round 3): a
        // fall from here is judged on the interlock as it then reads.
        if (r.TXClientHandle != 0 && OurTuneOnWritten) Volatile.Write(ref _interlockNamedSinceOurOn, 1);
        DecideUndecidedTuneFall(r);
        // An early zero's ON still watched after its question ended (repair round 4).
        DecideLateOwnKey(r, sourceJustReported: false, midLine: true);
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
    /// <param name="lineWhole">The radio's interlock line has been read whole (repair round 6): the source's own report or the end of the line. At a state's or handle's change part-way through a line, the source read is the previous line's.</param>
    private void DecideUndecidedTuneFall(Radio r, bool lineWhole = false)
    {
        var undecided = Volatile.Read(ref _undecidedTuneFall);
        if (undecided == null || !ReferenceEquals(r, undecided.Radio)) return;
        bool asked;
        lock (_tuneFactGate) asked = _tuneRequested;
        // Part-way through an interlock line (repair round 6, Codex's stranded
        // recheck 5): FlexLib raises the line's fields one at a time, so the
        // state, handle and source read here may be from two lines. While the
        // line's end is watched, it decides there, on one report.
        if (asked && !lineWhole && LineEndsAreWatched) return;
        TuneFallVerdict verdict;
        lock (undecided)
        {
            // An early zero is decided only by a report made after it (repair
            // round 3): until the interlock's state moves, its reading is the
            // one from before our ON (a handle can change alone, one line
            // parsed as two changes, with the state still stale).
            if (asked && undecided.EarlyZero && !undecided.Moved)
            {
                if (r.InterlockState == undecided.StateAtHold) return;
                undecided.Moved = true;
                undecided.Bound?.Dispose();
            }
            verdict = asked ? JudgeTuneFall(r.InterlockState, r.TXClientHandle, clientHandle) : TuneFallVerdict.Ordinary;
            // The source (repair round 6, Codex's stranded recheck 5): a key
            // whose source is not a tune is not ours to strand. Part-way
            // through a line that reading may be the previous line's, so it
            // decides nothing until the source's own report or the line's end.
            if (verdict != TuneFallVerdict.Ordinary && SourceIsNotATune(r.PTTSource)) verdict = TuneFallVerdict.Ordinary;
            if (verdict == TuneFallVerdict.Undecided) return;
            if (Interlocked.CompareExchange(ref _undecidedTuneFall, null, undecided) != undecided) return;
        }
        undecided.Bound?.Dispose();
        if (verdict == TuneFallVerdict.Stranded)
        {
            // A whole line confirms only when it said TUNE itself (repair round 7).
            bool fresh = lineWhole && (TuneSourceFresh(r) ?? true);
            StrandTuneKey(r, undecided.OnGen, undecided.OnNumber, "the interlock now names our handle TRANSMITTING after the radio's tune flag fell"
                + (fresh ? "" : lineWhole ? " (its line did not say TUNE itself)" : " (its source read before its line was whole)"),
                onCachedSource: !fresh);
        }
        else CompleteUndecidedTuneFall(undecided, "CarrierOff", "the interlock reads " + r.InterlockState + " tx_client_handle=0x"
            + r.TXClientHandle.ToString("X8") + " source " + r.PTTSource + (asked ? "" : ", and an off of ours was asked"));
    }

    /// <summary>
    /// A held fall completes as the ordinary fall it was: the tune cycle ends
    /// and the fall is raised, for <paramref name="held"/>'s own ON only
    /// (repair round 4). False when a newer ON of ours has reached the bytes
    /// since: that is a tune of its own, and nothing of it is ended here.
    /// </summary>
    private bool CompleteUndecidedTuneFall(UndecidedTuneFall held, string outcome, string why)
    {
        Tracing.TraceLine("StrandedTune: the held fall of the tune flag was ordinary - " + why + "; it completes now", TraceLevel.Info);
        return CompleteFallOfOurTune(held.OnGen, held.OnNumber, outcome);
    }

    /// <summary>
    /// The fall of our tune ON numbered <paramref name="onNumber"/>, written
    /// as tune write <paramref name="onGen"/>, completes (repair round 4,
    /// Codex's stranded recheck 3): its tune cycle ends, ITS provenance and
    /// ITS request end, and the fall is raised. A completion runs after the
    /// record that called for it was taken, and a newer ON of ours can reach
    /// its bytes in between; ending "our tune ON" and "the request" by name,
    /// as an ordinary fall does, ended that newer tune. So the provenance is
    /// ended only while it is still this ON's, and when a newer ON's has
    /// taken its place nothing more is done: no cycle ended, no fall raised.
    /// The request ends only while it is still this ON's. False when superseded.
    /// </summary>
    /// <param name="episode">The stranded key whose deferred fall this is, carried on <see cref="TuneCarrierFell"/> (repair round 5); 0 for a held fall.</param>
    private bool CompleteFallOfOurTune(long onGen, long onNumber, string outcome, long episode = 0)
    {
        long was = Interlocked.CompareExchange(ref _ourTuneOnGen, 0, onGen);
        if (was != 0 && was != onGen)
        {
            Tracing.TraceLine("StrandedTune: the fall of our tune ON (write " + onGen + ") ends nothing - a newer tune ON of ours (write "
                + was + ") has reached the bytes since, and it is a tune of its own", TraceLevel.Info);
            return false;
        }
        if (was == onGen)
            Tracing.TraceLine("StrandedTune: our tune ON (write " + onGen + ") is no longer on the air - the tune flag fell", TraceLevel.Verbose);
        endTuneCycle(outcome);
        EndTuneRequestOfFall(onNumber);
        ReleaseTunerLatchOnCarrierFall();
        RaiseTuneCarrierFell(episode);
        return true;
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
        var held = Interlocked.Exchange(ref _undecidedTuneFall, null);
        if (held != null) { held.Bound?.Dispose(); CompleteUndecidedTuneFall(held, outcome, why); }
        var stranded = Interlocked.Exchange(ref _strandedTune, null);
        if (stranded == null) return;
        EndedStrandedTuneKey(stranded, outcome, why);
    }

    private void EndedStrandedTuneKey(StrandedTuneKey stranded, string outcome, string why)
    {
        Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + " ended - " + why + "; the deferred fall of the tune flag completes now",
            TraceLevel.Info);
        stranded.UnkeyBound?.Dispose();
        Volatile.Write(ref _lastEndedStrand, stranded);   // its outcome may be reopened after its end (repair round 9)
        // Its automatic unkey took (J1): written, and the interlock let go,
        // to READY or RECEIVE. Told before its end when the write was seen
        // first, so its sentence is the one the operator hears; when the
        // radio's READY is read before the unkey's writer returns (repair
        // round 7, Codex's stranded recheck 6), the writer tells it on its
        // return. A builder's choice, for Noel: TX_FAULT, TIMEOUT,
        // NOT_READY and STUCK_INPUT end the key too (it is down), but are not
        // told as our unkey taking: the radio stopped for its own reason, and
        // which did it cannot be told. Any other end (the tone back, another
        // client, a source that is not a tune, the connection) says nothing
        // of an unkey either.
        if (outcome == "StrandedKeyEnded" && stranded.Radio.InterlockState is InterlockState.Ready or InterlockState.Receive)
        {
            stranded.NoteLetGo();
            TellStrandedUnkeyTookIfBoth(stranded);
        }
        else if (outcome == "StrandedKeyEnded")
            Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + " ended with the interlock " + stranded.Radio.InterlockState
                + "; not told as the automatic unkey taking", TraceLevel.Info);
        // The radio reported our key down (repair round 8): recorded before
        // the end and the fall are raised, so a Stop waiting on this key reads
        // it there.
        if (outcome is "StrandedKeyEnded" or "StrandedKeyAnotherClient")
            Interlocked.Exchange(ref _strandedKeyDownEpisode, stranded.Episode);
        RaiseTuneKeyStrandedEnded(stranded.Episode);
        // Its own ON's provenance and request only (repair round 4), and its
        // own episode on the fall (repair round 5).
        CompleteFallOfOurTune(stranded.OnGen, stranded.OnNumber, outcome, stranded.Episode);
    }

    /// <summary>
    /// A tune write of ours of generation <paramref name="gen"/> reached the
    /// bytes: it ends a held fall only when it is LATER than the tune ON that
    /// fall belongs to (repair round 2). The ON's own writer notes its bytes
    /// after it returns, and a fall the radio reported in between is newer
    /// than that write, not ended by it. A stranded key it ends only when it is
    /// a newer tune ON of ours (repair round 7): an off of ours never ends one;
    /// the radio letting go does.
    /// </summary>
    /// <param name="wrote">False for a no-op ON credited as continuing a tune of ours (repair round 5): it wrote nothing, so it replaces no watched ON.</param>
    /// <param name="anOn">A tune ON of ours (repair round 7); false for an off, which never ends a stranded key: the radio letting go does.</param>
    private void EndStrandedTuneKeyAfterWrite(long gen, string why, bool wrote = true, bool anOn = false)
    {
        // A genuine own off, or a newer ON, at the bytes: an older early zero's watch is over (repair round 4).
        // Recorded first (repair round 6), so a watch published after this, from a record taken before it, is refused.
        if (wrote) { NoteTuneWritten(gen); EndLateOwnKeyWatchAfterWrite(gen, why); }
        var undecided = Volatile.Read(ref _undecidedTuneFall);
        if (undecided != null && gen > undecided.OnGen
            && Interlocked.CompareExchange(ref _undecidedTuneFall, null, undecided) == undecided)
        {
            undecided.Bound?.Dispose();
            CompleteUndecidedTuneFall(undecided, "StrandedKeyOurTuneWrite", why);
        }
        var stranded = Volatile.Read(ref _strandedTune);
        if (stranded == null) return;
        if (gen <= stranded.OnGen)
        {
            Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + " stands - the tune write that reached the bytes (" + gen
                + ") is not later than its own tune ON (" + stranded.OnGen + ")", TraceLevel.Verbose);
            return;
        }
        // An off of ours (repair round 7, both of Codex's rechecks of round 6):
        // its automatic unkey's, the operator's Stop, a safety stop, any. The
        // key ends when the radio lets go, not when an off is written: the
        // bytes going out say nothing of the radio, and until round 7 the
        // operator's Stop after an unkey that did not take ended the strand at
        // its writer's return with the radio still reporting our handle
        // TRANSMITTING, so the next press STARTED a tune and the warning and
        // the reminder were gone. So the strand, its Stop and its warning stay
        // until the interlock reports our key down; the next press is a Stop
        // again, and sends another forced off.
        if (!anOn)
        {
            Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + " stands - the tune off at the bytes (" + gen + ") is "
                + (gen == stranded.UnkeyGen ? "its own automatic unkey" : "an off of ours") + (wrote ? "" : ", not written")
                + "; it ends when the radio lets go", TraceLevel.Info);
            return;
        }
        // A newer tune ON of ours: a tune of its own (its rising flag has
        // already cleared the strand, or its fall is judged as its own).
        if (Interlocked.CompareExchange(ref _strandedTune, null, stranded) != stranded) return;
        EndedStrandedTuneKey(stranded, "StrandedKeyOurTuneWrite", why);
    }

    /// <summary>The tune flag rose again while stranded or held (our own tune 1): the tone is back, so the key is no longer stranded, and there is no fall to complete.</summary>
    private void ClearStrandedTuneKeyOnRise()
    {
        var held = Interlocked.Exchange(ref _undecidedTuneFall, null);
        if (held != null)
        {
            held.Bound?.Dispose();
            Tracing.TraceLine("StrandedTune: the held fall is over - the tune flag rose again; the tune carries on"
                + (held.EarlyZero ? " (an early zero: our provenance was kept, so the rise is ours)" : ""), TraceLevel.Info);
        }
        var stranded = Interlocked.Exchange(ref _strandedTune, null);
        if (stranded == null) return;
        Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + " ended - the tune flag rose again; the tune carries on",
            TraceLevel.Info);
        // Its unkey's deadline, as every other end disposes it (repair round 8, Codex's stranded recheck 7).
        stranded.UnkeyBound?.Dispose();
        // A late key's tone back (repair round 5, Codex's stranded recheck 4):
        // its watch is all that is left of its ON's provenance, so it is kept,
        // already moved, and a later fall of this tone is judged against it.
        // Not when this rise is our own newer ON's (its setter's own rise, or
        // its bytes already gone): that tune is its own.
        WatchAgainOnItsRise(stranded);
        // No fall comes, so this is the only word that what was said about the
        // stranded key is no longer true (repair round 2).
        RaiseTuneKeyStrandedEnded(stranded.Episode);
    }

    /// <summary>A late stranded key's tone rose again (repair round 5): its ON is watched again, unless a newer ON of ours is the one rising.</summary>
    private void WatchAgainOnItsRise(StrandedTuneKey stranded)
    {
        var from = stranded.FromWatch;
        if (from == null) return;
        if (t_ownTuneOnWrite > 0 || Interlocked.Read(ref _ourTuneOnGen) > stranded.OnGen) return;
        // Never after its own off, or on another connection (repair round 6,
        // Codex's stranded recheck 5): its record was taken before the off.
        string? obsolete = LateOwnKeyWatchObsolete(from.Radio, from.OnGen, from.KeyOnsAt, from.Connection);
        if (obsolete != null)
        {
            Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + "'s tune ON (write " + from.OnGen + ") is not watched again - " + obsolete,
                TraceLevel.Info);
            return;
        }
        var again = new LateOwnKeyWatch(from.Radio, from.OnGen, from.OnNumber, from.StateAtHold, from.KeyOnsAt) { Moved = true, Connection = from.Connection };
        if (Interlocked.CompareExchange(ref _lateOwnKeyWatch, again, null) != null) return;
        if (LateOwnKeyWatchObsolete(from.Radio, from.OnGen, from.KeyOnsAt, from.Connection) is string after
            && Interlocked.CompareExchange(ref _lateOwnKeyWatch, null, again) == again)
        {
            Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + "'s tune ON (write " + from.OnGen + ") is no longer watched - " + after,
                TraceLevel.Info);
            return;
        }
        Tracing.TraceLine("StrandedTune: episode " + stranded.Episode + "'s tune ON (write " + from.OnGen + ", number " + from.OnNumber
            + ") is watched again - its tone came back, and a later fall of it is judged against that ON", TraceLevel.Info);
    }
}
