using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using JJTrace;

namespace Radios
{
    // ────────────────────────────────────────────────────────────────
    //  VerbosityLevel — tags each Speak() call with its priority.
    //  Also used as the user's current setting (Critical = Off).
    //  Filtering: message spoken when (int)messageLevel <= (int)CurrentVerbosity.
    // ────────────────────────────────────────────────────────────────
    /// <summary>
    /// Speech verbosity level. Tags each Speak() call with its importance.
    /// Also used as the user's verbosity setting (Critical means "off — critical only").
    /// Sprint 24 Phase 6.
    /// </summary>
    public enum VerbosityLevel
    {
        /// <summary>Always spoken: errors, safety warnings, connection status.</summary>
        Critical = 0,
        /// <summary>Spoken at Terse+Chatty: toggle confirmations, value changes, band/mode.</summary>
        Terse = 1,
        /// <summary>Spoken only at Chatty (default): hints, supplementary context.</summary>
        Chatty = 2,
        /// <summary>
        /// Spoken only at Diagnostic: plumbing an operator does not normally
        /// want narrated - which account a session used, which discovery path
        /// answered, what a background task is doing.
        ///
        /// **Deliberately outside the Ctrl+Shift+V cycle.** That key rotates
        /// Chatty, Terse and Off, and nobody should land here by pressing it
        /// one time too many. It is opt-in from Settings, for a tester chasing
        /// something specific.
        ///
        /// Detail that belongs here is detail that would otherwise be deleted:
        /// the choice is not "say it or lose it" but "say it to whoever asked".
        /// </summary>
        Diagnostic = 3,
    }

    /// <summary>
    /// Helper class for screen reader output. The backend (Prism) is brought up
    /// by ScreenReaderFactory; policy above it - verbosity, suppression,
    /// last-message history - is backend-neutral.
    /// Provides a simple interface to speak messages through NVDA, JAWS, or SAPI.
    /// </summary>
    public static class ScreenReaderOutput
    {
        private static bool _initialized;
        private static bool _available;
        private static string _screenReaderName;
        private static string _lastMessage;

        /// <summary>
        /// The live speech backend, chosen by
        /// <see cref="Speech.ScreenReaderFactory"/>. Null until
        /// <see cref="Initialize"/> runs; every call below null-guards rather
        /// than assuming, because speech is attempted from radio events that
        /// can arrive before or after startup completes.
        /// </summary>
        private static Speech.IScreenReader _backend;

        /// <summary>
        /// Guards every hand-off to <see cref="_backend"/> and the swap in
        /// <see cref="RebindNow"/>.
        ///
        /// Before the reader watchdog (#283) the backend was created once and
        /// never replaced, so an unsynchronised field was safe. It can now be
        /// disposed and rebuilt on the watchdog's thread while a Speak from a
        /// radio event is in flight, and a call into a freed Prism backend is a
        /// native crash rather than an exception — nothing above would catch
        /// it. Held only across the P/Invoke itself; never across the arbiter,
        /// which would invert the lock order.
        /// </summary>
        private static readonly object _backendLock = new object();

        // ── Verbosity engine (Sprint 24 Phase 6) ──

        /// <summary>
        /// Current verbosity setting. Default Chatty = all messages spoken (zero regression).
        /// Critical = off (only safety/error messages). Terse = feature toggles and values.
        /// </summary>
        public static VerbosityLevel CurrentVerbosity { get; set; } = VerbosityLevel.Chatty;

        /// <summary>
        /// The verbosity gate: true when a message at <paramref name="level"/>
        /// is spoken at <see cref="CurrentVerbosity"/>, false when it would be
        /// held back and recorded as gated. Every Speak overload here asks this,
        /// so a caller that needs to know whether its sentence will be heard
        /// asks the same question rather than keeping a copy of the threshold.
        /// </summary>
        public static bool Admits(VerbosityLevel level) => (int)level <= (int)CurrentVerbosity;

        // Timing for speech delays - kept short so user isn't stuck waiting if they silence (Ctrl)
        // We only wait long enough for critical messages to be heard, not to complete fully
        // Average speaking rate ~150 words/min, but we use shorter delays for responsiveness
        private const int MsPerCharacter = 50;  // Shorter than actual speech - responsive over complete
        private const int MinDelayMs = 300;     // Brief pause to let speech start
        private const int MaxDelayMs = 2500;    // Cap so user isn't stuck waiting

        /// <summary>
        /// Initialize the screen reader connection. Call once at app startup.
        /// </summary>
        public static void Initialize()
        {
            if (_initialized) return;

            // #171 silent verification channel: with render off, Prism is never
            // loaded - no native DLL, no screen reader hookup, nothing that can
            // sound or steal the operator's reader. The DivertedScreenReader
            // reports HasSpeech=true so every policy layer above the backend
            // runs exactly as production; only the hand-off goes nowhere.
            if (!OutputChannelRecorder.RenderEnabled)
            {
                _backend = new Speech.DivertedScreenReader();
                _available = true;
                _screenReaderName = null;
                _initialized = true;
                Tracing.TraceLine(
                    "ScreenReaderOutput: render disabled - Prism not loaded, speech diverted to transcript",
                    TraceLevel.Info);
                if (OutputChannelRecorder.RecordEnabled)
                {
                    OutputChannelRecorder.RecordSpeechBackend(
                        _backend.BackendName, null, "diverted", true, false);
                }
                return;
            }

            try
            {
                // Backend selection lives in the factory. Everything above this
                // line - the verbosity gate, SuppressSpeech, the last-message
                // history - is backend-neutral policy and stays here.
                _backend = Speech.ScreenReaderFactory.Create();
                _available = _backend.HasSpeech;
                _screenReaderName = _backend.DetectedReader;

                // #167: the channel is no longer fixed at startup. A screen
                // reader that starts (or restarts) later displaces a lower
                // tier, and everything up here that cached backend state has
                // to hear about it - along with the transcript and the
                // operator themself.
                if (_backend is Speech.PrismScreenReader prism)
                    prism.ChannelChanged += OnChannelChanged;

                // The transcript gets the backend and TIER because they are
                // materially different outcomes to assert on: "spoke via NVDA"
                // and "spoke via the fallback synthesiser" sound similar right
                // up until two voices collide - and backend "none" with render
                // on is the app-cannot-talk deployment failure.
                if (OutputChannelRecorder.RecordEnabled)
                {
                    OutputChannelRecorder.RecordSpeechBackend(
                        _backend.BackendName, _screenReaderName, Tier.ToString(),
                        _available, _backend.HasBraille);
                }

                Tracing.TraceLine(
                    $"ScreenReaderOutput: {_backend.BackendName} backend, reader "
                    + $"{_screenReaderName ?? "none detected"}, tier={Tier}, "
                    + $"speech={_available}, braille={_backend.HasBraille}",
                    _available ? TraceLevel.Info : TraceLevel.Warning);

                // #283: from here on, keep asking. The binding made on this
                // line was treated as the answer for the life of the process.
                _watch.NoteBound(_screenReaderName, Tier == Speech.SpeechTier.ScreenReader);
                StartReaderWatch();
            }
            catch (Exception ex)
            {
                // The factory is written not to throw, so reaching here means
                // something unexpected. Stay silent rather than crash - the app
                // is still usable by a sighted helper, and a crash at startup is
                // not.
                _available = false;
                Tracing.TraceLine($"ScreenReaderOutput: Failed to initialize - {ex.Message}", TraceLevel.Error);
            }

            _initialized = true;
        }

        /// <summary>
        /// When true, Speak() calls are not sounded. Since the #171 recorded
        /// channel landed, "suppressed" means DIVERTED, not dropped: when a
        /// transcript is open the message is still recorded (with
        /// <c>suppressed: true</c>) so a test can see it fired. Used during
        /// menu transitions to prevent NVDA stutter from focus change events.
        /// Note this is distinct from FlexBase.SuppressSpeech, an instance
        /// flag that guards call sites BEFORE Speak() - those messages
        /// genuinely never fire (background connection tests) and never reach
        /// the transcript.
        /// </summary>
        public static bool SuppressSpeech { get; set; }

        // ── Intent-based speech ───────────────────────────────────────────
        //
        // The bool overloads below remain and now MAP onto these, so the whole
        // application keeps working while call sites migrate deliberately.
        // Mapping is deliberately asymmetric and documented at the overload.

        /// <summary>
        /// The timing-and-order brain: the Latest coalescer (lead-then-settle,
        /// with its three constants), the Urgent discard, and — since Sprint 35
        /// — the believed-pending ledger that stops an interrupt from silently
        /// destroying queued speech. Caught live on 2026-08-25: one keypress
        /// produced six utterances, three queued; an interrupt from a
        /// different thread three milliseconds later flushed the reader's
        /// queue, the operator heard none of the three, and the trace said
        /// "Spoke" for every one. The arbiter now re-queues what an interrupt
        /// would have destroyed: **Interrupt jumps the queue, it does not burn
        /// it.** Only Urgent (and the operator's own Silence) discards.
        ///
        /// An instance class with an injected clock so its timing is testable
        /// exactly, in Radios.Tests, with no sleeping and no wall clock. This
        /// static class remains the public surface and the backend plumbing;
        /// the arbiter makes the decisions.
        /// </summary>
        private static readonly Speech.SpeechArbiter _arbiter = new Speech.SpeechArbiter(
            new Speech.SystemSpeechClock(),
            () => CurrentVerbosity,
            EmitCore,
            SilenceBackendQuietly,
            RecordGated,
            CreateRateModel(),
            ProbeIsSpeaking,
            WithdrawUnsentFromPump);

        /// <summary>
        /// The speaking-rate model the estimate path uses (#557), persisted
        /// under the settings root so what one session learns from real
        /// deliveries reaches the next. Built in a static initializer, so it
        /// must not throw: a failure here would be a TypeInitializationException
        /// on the first Speak, which is the app vanishing on launch.
        /// </summary>
        private static Speech.SpeechRateModel CreateRateModel()
        {
            try { return Speech.SpeechRateModel.Persisted(RadioConfig.AppDataRoot); }
            catch (Exception ex)
            {
                Tracing.TraceLine($"ScreenReaderOutput: rate model could not be persisted ({ex.Message}); using the reference rate.",
                    TraceLevel.Warning);
                return new Speech.SpeechRateModel();
            }
        }

        /// <summary>
        /// The backend's is-speaking bit for the arbiter's estimate
        /// correction (#557). Null whenever the backend cannot say. Called
        /// inside the arbiter's lock and takes the backend lock in turn —
        /// the same order every ordinary utterance uses, so no inversion.
        /// </summary>
        private static bool? ProbeIsSpeaking()
        {
            if (!_available) return null;
            lock (_backendLock)
            {
                return (_backend as Speech.PrismScreenReader)?.IsSpeaking();
            }
        }

        /// <summary>
        /// The quiet cohort every safety episode is admitted under (#182,
        /// #611). Advanced by <see cref="Silence"/>; an episode admitted under
        /// an older number is owed, reachable, and not re-offered by automatic
        /// speech.
        ///
        /// <para><b>Exposed because the alarm cue stage arms a timer before
        /// the arbiter ever sees the warning.</b> The warning earcon runs for
        /// 750 ms and speech is handed over on a continuation after it, so a
        /// silence during the tone reaches nothing inside the arbiter — the
        /// sentence has not been submitted yet. The cue stage reads this
        /// number when it arms and compares it when it fires, which is the
        /// same barrier one stage earlier.</para>
        /// </summary>
        internal static long SafetyQuietGeneration => _arbiter.SafetyQuietGeneration;

        private static Speech.CountdownSpeech? _countdownSpeech;

        /// <summary>
        /// The spoken countdown before a check keys (#835): its words, whether
        /// any are still owed, and taking them back. See
        /// <see cref="Speech.CountdownSpeech"/>.
        /// </summary>
        public static Speech.CountdownSpeech CountdownSpeech =>
            _countdownSpeech ??= new Speech.CountdownSpeech(_arbiter, PumpReachedFirstWord, PumpNextProgress);

        /// <summary>
        /// A new series of lines on <paramref name="subject"/>, every one to be
        /// heard in the order added, and all of them withdrawable at once (Sprint
        /// 49 Track L2 repair 1, #866). See <see cref="Speech.SpokenSeries"/>.
        /// The verbosity gate is this class's own, and a line it keeps back is
        /// recorded as gated, as <see cref="Speak(string, Speech.SpeechIntent, VerbosityLevel, string?, Speech.SpeechCoalesceKind, string?, bool, Func{bool}?, string, int, string)"/> records one.
        /// </summary>
        public static Speech.SpokenSeries NewSpokenSeries(string subject,
            [CallerFilePath] string callerFile = "",
            [CallerLineNumber] int callerLine = 0,
            [CallerMemberName] string callerMember = "")
        {
            string origin = FormatOrigin(callerFile, callerLine, callerMember);
            return new Speech.SpokenSeries(_arbiter, subject, origin, () => CurrentVerbosity,
                (message, level) => RecordGated(message, level, Speech.SpeechIntent.Queue, origin));
        }

        /// <summary>The reader's next report of progress (#855); never, with no paced delivery.</summary>
        private static System.Threading.Tasks.Task PumpNextProgress()
        {
            Speech.PacedSpeechDelivery? pump;
            lock (_backendLock) { pump = _pump; }
            return pump?.NextProgress ?? CountdownWords.NoNews;
        }

        /// <summary>Whether the reader has reported the first word of a ticket (its first mark).</summary>
        private static bool PumpReachedFirstWord(long ticket)
        {
            Speech.PacedSpeechDelivery? pump;
            lock (_backendLock) { pump = _pump; }
            return pump?.HasReachedFirstWord(ticket) == true;
        }

        /// <summary>
        /// Test-only: drop the arbiter's transient state — pending coalesced
        /// values, the believed-pending ledger, per-key dedup — and anything
        /// the paced delivery still holds. The arbiter is process-global, so
        /// tests that drive this static surface would otherwise leak
        /// protection state into one another: the first observed failure was
        /// a prior test's queued utterance being salvaged into the next
        /// test's transcript. The arbiter's own behaviour is tested against
        /// private instances (SpeechArbiterTests) and never needs this.
        /// </summary>
        internal static void ResetTransientSpeechStateForTest()
        {
            _pump?.Discard("test reset");
            _arbiter.DiscardAll();
        }

        /// <summary>
        /// Withdraw the value still WAITING on a Latest key, unheard; anything
        /// already handed over is untouched. For a speaker whose context has
        /// ended (a surface closed, a rig replaced, a connection changed) while
        /// its last result was still waiting its turn (#747, round eleven of
        /// the 2026-11-06 junk box). Returns whether anything was waiting.
        /// </summary>
        public static bool RetireLatest(string key) => _arbiter.RetireLatest(key);

        /// <summary>
        /// A Latest sentence built when it is handed over, from
        /// <paramref name="compose"/> (null means nothing to say), with the
        /// reader's outcome reported to the composition's callback (#747,
        /// round twelve of the 2026-11-06 junk box). Gated by verbosity at
        /// hand-over, like any Latest value.
        /// </summary>
        public static void SpeakComposed(string coalesceKey, Func<Speech.SpeechComposition?> compose,
            VerbosityLevel level = VerbosityLevel.Terse,
            [CallerFilePath] string callerFile = "",
            [CallerLineNumber] int callerLine = 0,
            [CallerMemberName] string callerMember = "")
            => _arbiter.LatestComposed(coalesceKey,
                () => compose() is { } said ? said with { Text = Speech.PressedKeyName.Lead(said.Text) } : null,
                level, FormatOrigin(callerFile, callerLine, callerMember));

        // ── The paced delivery (#521) ─────────────────────────────────────
        //
        // Where the reader can say what became of an utterance, text no
        // longer goes to the backend from the caller's thread. It goes to a
        // dedicated delivery thread that hands the reader ONE utterance at a
        // time, waits for the answer, and reports it to the arbiter by
        // ticket. Everything else — the verbosity gate, suppression, the
        // history, the transcript, the arbiter's interrupt semantics — is
        // untouched; only the hand-off under EmitCore changed shape.
        //
        // The channel is a capability the backend exposes
        // (PrismScreenReader.CompletionChannel), consulted per utterance
        // under the backend lock. Where it is null, EmitCore does exactly
        // what it did before this landed.

        /// <summary>The delivery thread and its queue. Created on the first utterance a channel can carry; null until then.</summary>
        private static Speech.PacedSpeechDelivery? _pump;
        private sealed class CompletionRequest
        {
            public readonly TaskCompletionSource<bool> Result =
                new(TaskCreationOptions.RunContinuationsAsynchronously);
            public bool Registered;
        }
        private static readonly AsyncLocal<CompletionRequest?> _completionRequest = new();
        private static readonly object _completionGate = new();
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, TaskCompletionSource<bool>>
            _completionWaiters = new();

        /// <summary>True only when the reader reports that this exact sentence finished.
        /// A missing channel or a cancelled utterance is never treated as completion.</summary>
        public static async Task<bool> SpeakUntilCompletedAsync(string message, CancellationToken cancellationToken = default)
        {
            var request = new CompletionRequest();
            _completionRequest.Value = request;
            try { Speak(message, Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical); }
            finally { _completionRequest.Value = null; }
            if (!request.Registered) return false;
            return await request.Result.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Caller holds <see cref="_backendLock"/>.</summary>
        private static Speech.PacedSpeechDelivery PumpLocked()
        {
            return _pump ??= new Speech.PacedSpeechDelivery(SpeakThroughBackend, OnPacedOutcome);
        }

        /// <summary>
        /// The arbiter's reach into the pump: take a superseded utterance back
        /// before the reader sees it (#606). Returns false when there is no
        /// pump, or the reader already has it — in which case supersession
        /// does what it always did and stops it being rescued.
        /// </summary>
        private static bool WithdrawUnsentFromPump(long ticket, string reason)
        {
            Speech.PacedSpeechDelivery? pump;
            lock (_backendLock) { pump = _pump; }
            if (pump == null) return false;
            try { return pump.WithdrawIfQueued(ticket, reason); }
            catch (Exception ex)
            {
                Tracing.TraceLine(
                    $"ScreenReaderOutput: could not withdraw #{ticket} from the delivery queue: {ex.Message}",
                    TraceLevel.Warning);
                return false;
            }
        }

        /// <summary>
        /// The plain path, for the pump: the backend's own speak under the
        /// backend lock, with #277's delivery check run on the result. This
        /// is what every utterance took before #521 and what any utterance
        /// the channel cannot carry still takes. Runs on the delivery thread.
        /// </summary>
        private static Speech.SpeechDelivery SpeakThroughBackend(string message, bool interrupt)
        {
            Speech.SpeechDelivery delivery;
            try
            {
                lock (_backendLock)
                {
                    delivery = _backend?.Speak(message, interrupt) ?? Speech.SpeechDelivery.NotAttempted;
                }
            }
            catch (Exception ex)
            {
                delivery = Speech.SpeechDelivery.Failed($"backend speak threw on the delivery thread: {ex.Message}");
            }
            // The pump's re-sends through the plain path are counted here,
            // and SpeechTally.Classify leaves their outcome uncounted (#506).
            if (delivery.Delivered) Speech.SpeechTally.Shared.NoteSaid();
            NoteDelivery(delivery, message);
            return delivery;
        }

        /// <summary>
        /// The reader's answer for one ticket, from the delivery thread with
        /// no lock held. The arbiter does the accounting; the transcript gets
        /// the outcome so a capture reading can see delivery, not just
        /// emission. A refusal is also a #277 event: the backend said no to
        /// words we handed it.
        /// </summary>
        private static void OnPacedOutcome(long ticket, string message, Speech.SpeechOutcome outcome)
        {
            lock (_completionGate)
                if (_completionWaiters.TryRemove(ticket, out var waiter))
                    waiter.TrySetResult(outcome.WasHeard);
            try { _arbiter.OnOutcome(ticket, message, outcome); }
            catch (Exception ex)
            {
                Tracing.TraceLine($"ScreenReaderOutput: OnOutcome threw for #{ticket}: {ex.Message}", TraceLevel.Warning);
            }
            Speech.SpeechTally.Shared.NoteOutcome(outcome);

            if (outcome.Kind == Speech.SpeechOutcomeKind.Unknown
                && outcome.UnknownReason == Speech.SpeechUnknownReason.Refused)
            {
                NoteDelivery(Speech.SpeechDelivery.Failed(
                    $"the completion channel refused '{message}': {outcome.Detail}"), message);
            }

            if (OutputChannelRecorder.RecordEnabled)
            {
                OutputChannelRecorder.RecordSpeechOutcome(ticket, message, outcome.Kind.ToString(),
                    outcome.MarksReached, outcome.MarkCount, outcome.ElapsedMs,
                    outcome.Kind == Speech.SpeechOutcomeKind.Unknown ? outcome.UnknownReason.ToString() : null,
                    outcome.Detail);
            }
        }

        /// <summary>
        /// A safety consequence that waits behind the cut, retaining the same
        /// recovery guarantees without interrupting its explanation. The caller
        /// still chooses the verbosity and the condition for replay.
        /// </summary>
        public static void SpeakSafetyFollowup(string message, VerbosityLevel level, string subject,
            Func<bool>? stillValid = null,
            [CallerFilePath] string callerFile = "",
            [CallerLineNumber] int callerLine = 0,
            [CallerMemberName] string callerMember = "")
        {
            string origin = FormatOrigin(callerFile, callerLine, callerMember);
            if (!Admits(level))
            {
                RecordGated(message, level, Speech.SpeechIntent.Queue, origin);
                return;
            }
            _arbiter.SafetyFollowup(message, level, origin, subject, stillValid);
        }

        /// <summary>
        /// Speak with an explicit intent. This is the form new code should use.
        /// </summary>
        /// <param name="message">What to say.</param>
        /// <param name="intent">What KIND of utterance this is.</param>
        /// <param name="level">Verbosity gate; Critical is always spoken.</param>
        /// <param name="coalesceKey">
        /// Required for <see cref="Speech.SpeechIntent.Latest"/>: utterances
        /// sharing a key replace one another while pending. Ignored otherwise.
        /// A Latest call with no key cannot coalesce against anything, so it
        /// degrades to Interrupt rather than silently pretending to work.
        /// </param>
        /// <param name="kind">
        /// Latest only. Whether this key sweeps a VALUE or asks a QUESTION —
        /// see <see cref="Speech.SpeechCoalesceKind"/>. The two want opposite
        /// things from the coalescer and the call site is the only place that
        /// knows which this is. Defaults to Value, which is what almost every
        /// Latest key is.
        ///
        /// This replaced a <c>repeatWhileHeld</c> flag on 2026-08-27 (#264).
        /// The flag said "an identical repeat is information"; that is true of
        /// a query and of nothing else, and it had exactly one caller — the
        /// query key. Query does everything the flag did and also carries the
        /// part it could not express: that the press was never a sweep.
        /// </param>
        /// <param name="subject">
        /// What the utterance is ABOUT — a <see cref="Speech.SpeechSubject"/>.
        /// Utterances sharing a subject replace one another: a newer one
        /// makes an older, still-unheard one not worth rescuing after an
        /// interrupt. Declare it for a state fact ("PC audio on.", the SWR a
        /// tune measured) so it survives until something actually replaces
        /// it, instead of until a timer sized by its word count runs out —
        /// and for progress and typed-digit echoes so they do NOT survive the
        /// line that covers them (#503).
        ///
        /// Optional, and an unkeyed utterance keeps the old word-count bound
        /// rather than living longer: the arbiter cannot know what supersedes
        /// something whose emitter declared nothing, and guessing from the
        /// text or the call site is the description-drift trap.
        ///
        /// For <see cref="Speech.SpeechIntent.Latest"/> the coalesce key IS
        /// the subject unless one is given — same idea, one stage earlier.
        /// (Two parameter names for one identity is a known wrinkle; folding
        /// <paramref name="coalesceKey"/> into this one is a rename across
        /// the nine sites that pass it, queued for a quiet moment.)
        /// </param>
        /// <param name="additive">
        /// True when the utterance ADDS to its subject rather than restating
        /// it — a digit echoed while a value is typed. It can be retired by a
        /// later restating utterance or by <see cref="Supersede"/>, but it
        /// retires nothing itself, so an interrupt mid-entry re-speaks every
        /// digit typed so far, in order, rather than only the last one.
        /// </param>
        /// <param name="stillValid">
        /// Urgent and Queue. The producer's answer to whether the PRESENT state
        /// this sentence claims still holds, asked before every automatic
        /// replay of an unheard copy. A transmit-cut sentence says the operator
        /// is no longer on the air; keyed again, that is false, and the copy is
        /// withdrawn rather than rescued into the new transmission (Astra's
        /// Track IJK review, blocker 6). A queued status sentence ("Listening on
        /// ...") is dropped rather than salvaged once the radio has moved
        /// (Sprint 49 Track N2). Null where the sentence makes no such claim.
        /// Ignored for Latest and Interrupt, which retain nothing to replay.
        /// </param>
        public static void Speak(
            string message,
            Speech.SpeechIntent intent,
            VerbosityLevel level = VerbosityLevel.Terse,
            string? coalesceKey = null,
            Speech.SpeechCoalesceKind kind = Speech.SpeechCoalesceKind.Value,
            string? subject = null,
            bool additive = false,
            Func<bool>? stillValid = null,
            [CallerFilePath] string callerFile = "",
            [CallerLineNumber] int callerLine = 0,
            [CallerMemberName] string callerMember = "")
        {
            if (string.IsNullOrEmpty(message)) return;
            string origin = FormatOrigin(callerFile, callerLine, callerMember);
            if (!Admits(level))
            {
                // Recorded rather than vanishing: "fired but the verbosity
                // filter dropped it" and "never fired" sound identical (like
                // nothing) and need different fixes.
                RecordGated(message, level, intent, origin);
                return;
            }
            if (intent != Speech.SpeechIntent.Urgent) message = Speech.PressedKeyName.Lead(message);

            switch (intent)
            {
                case Speech.SpeechIntent.Urgent:
                    // Cut what is speaking AND drop what is queued, so nothing
                    // stale can play on top of a transmit warning.
                    //
                    // **The subject goes with it now (#606, #571).** This line
                    // dropped the caller's subject on the floor, and the
                    // arbiter supplied null in its place — so the one class of
                    // utterance that most needs an owner and a lifecycle was
                    // the one class that had neither, and a transmit-cut
                    // sentence cut off part-way was gone rather than delayed.
                    // Both safety callers have been passing ReflectedPowerCut
                    // all along. The validity answer travels too (blocker 6).
                    _arbiter.Urgent(message, level, origin, subject, stillValid);
                    return;

                case Speech.SpeechIntent.Latest:
                    if (string.IsNullOrEmpty(coalesceKey))
                    {
                        Tracing.TraceLine(
                            $"ScreenReaderOutput: Latest without a coalesce key - "
                            + $"treating as Interrupt: '{message}'",
                            TraceLevel.Warning);
                        _arbiter.Emit(message, interrupt: true, intent, level, origin, subject, additive);
                        return;
                    }
                    _arbiter.Latest(coalesceKey!, message, level, kind, origin, subject);
                    return;

                case Speech.SpeechIntent.Queue:
                    if (stillValid != null)
                        _arbiter.EmitQueuedWhileTrue(message, intent, level, origin, subject, additive, stillValid);
                    else
                        _arbiter.Emit(message, interrupt: false, intent, level, origin, subject, additive);
                    return;

                default:
                    _arbiter.Emit(message, interrupt: true, intent, level, origin, subject, additive);
                    return;
            }
        }

        /// <summary>
        /// An interrupting one-shot that WAITS for the safety speaking turn
        /// instead of cutting it (#778b round five), and for a transmit refusal
        /// being said (#1546). With no transmit-safety
        /// sentence or alarm holding the turn, and none waiting for it, this
        /// is <see cref="Speak(string, Speech.SpeechIntent, VerbosityLevel, string?, Speech.SpeechCoalesceKind, string?, bool, Func{bool}?, string, int, string)"/>
        /// with <see cref="Speech.SpeechIntent.Interrupt"/>, spoken at once.
        /// Otherwise a channel stop is skipped while other answers wait
        /// until after the last of them. See
        /// <see cref="Speech.SpeechArbiter.EmitYieldingToSafety"/>. The
        /// verbosity gate is the same one, applied now.
        /// </summary>
        /// <remarks>
        /// For speech that must be heard at Off and must never take the reader
        /// from a safety announcement: a value layer's refusal when its tone
        /// cannot sound, a 60 meter channel step. Opt-in; no other speech changes.
        /// </remarks>
        public static void SpeakYieldingToSafety(
            string message,
            VerbosityLevel level,
            string? subject = null,
            [CallerFilePath] string callerFile = "",
            [CallerLineNumber] int callerLine = 0,
            [CallerMemberName] string callerMember = "")
        {
            if (string.IsNullOrEmpty(message)) return;
            string origin = FormatOrigin(callerFile, callerLine, callerMember);
            if (!Admits(level))
            {
                RecordGated(message, level, Speech.SpeechIntent.Interrupt, origin);
                return;
            }
            _arbiter.EmitYieldingToSafety(Speech.PressedKeyName.Lead(message), level, origin, subject);
        }

        /// <summary>
        /// An operator alarm's warning (#566): Critical level, Urgent intent,
        /// under the arbiter's alarm-aware priority contract. Critical because
        /// the overload above checks level before intent and a Terse Urgent
        /// would still be dropped; Urgent because it must get past stale
        /// speech (#507, #554); tagged with the alarm's subject so an existing
        /// cut announcement always wins and two alarms cannot cancel each
        /// other. This is the ruled exception to the queued-never-interrupt
        /// earcon convention, and a verbosity preference cannot silence it
        /// (#322). <see cref="SuppressSpeech"/> still can, deliberately.
        /// </summary>
        /// <param name="refresh">
        /// Re-read the condition and return the sentence to say now, or null
        /// when it is no longer worth saying. Consulted when a deferred alarm's
        /// turn comes and before the one bounded retry.
        /// </param>
        /// <param name="notDelivered">
        /// Told, at most once, when the arbiter gives the warning up without
        /// the reader ever taking it, so the alarm can say it again on its own
        /// next fresh sample. Null when the caller does not care.
        /// </param>
        /// <param name="silenced">
        /// Told, at most once, when the operator silenced speech while this
        /// warning was sounding, waiting its turn or settling for its retry,
        /// so the alarm can withhold its interval reminder until the reading
        /// worsens (#617). Null when the caller does not care.
        /// </param>
        public static void SpeakAlarm(string message, string subject, Func<string?> refresh,
            Action? notDelivered = null, Action? silenced = null,
            [CallerFilePath] string callerFile = "",
            [CallerLineNumber] int callerLine = 0,
            [CallerMemberName] string callerMember = "")
        {
            if (string.IsNullOrEmpty(message)) return;
            _arbiter.UrgentAlarm(message, VerbosityLevel.Critical,
                FormatOrigin(callerFile, callerLine, callerMember), subject, refresh, notDelivered, silenced);
        }

        /// <summary>
        /// Declare that <paramref name="subject"/> is covered without saying
        /// anything: the operation it narrated ended, or the state it
        /// described was replaced by something announced elsewhere. Anything
        /// still believed unheard on that subject will not be rescued by the
        /// next interrupt, and the drop trace will carry <paramref name="by"/>
        /// as the reason.
        ///
        /// Supersession is not always an utterance. A progress voice's last
        /// "still looking" is made worthless by the dialog that answers it,
        /// and that dialog's title is not a progress line — so the voice says
        /// so here when it stops (#503).
        /// </summary>
        /// <param name="by">Plain prose, as it should read after "superseded … by" in the trace.</param>
        public static void Supersede(string subject, string by,
            [CallerFilePath] string callerFile = "",
            [CallerLineNumber] int callerLine = 0,
            [CallerMemberName] string callerMember = "")
        {
            if (string.IsNullOrEmpty(subject)) return;
            _arbiter.Supersede(subject, by, FormatOrigin(callerFile, callerLine, callerMember));
        }

        /// <summary>
        /// The single point where text actually reaches the backend — the
        /// arbiter's sink. Every intent funnels through the arbiter into here,
        /// so suppression, the last-message history and tracing cannot be
        /// bypassed by adding a new intent.
        ///
        /// Returns true when the text was actually handed to the backend. The
        /// arbiter's believed-pending ledger keys on that return: a suppressed
        /// or backend-less emission occupied the reader with nothing and
        /// flushed nothing, and accounting for it as if it had would make the
        /// protection policy lie in both directions.
        ///
        /// <paramref name="salvaged"/> marks a re-emission of a queued
        /// utterance an interrupt would otherwise have destroyed. It skips
        /// <see cref="Remember"/> — the text entered the history when it was
        /// first emitted, and a salvage is the same information at a new time,
        /// not new information — and it is tagged in the transcript so a
        /// reader can tell one utterance re-queued from a call site that fired
        /// twice.
        /// </summary>
        private static Speech.SpeechHandoff EmitCore(string message, bool interrupt,
            Speech.SpeechIntent? intent, VerbosityLevel? level, string? origin, bool salvaged)
        {
            bool suppressed = SuppressSpeech;
            bool rendered = false;
            bool reachedBackend = false;
            long ticket = 0;
            string? deliveryFailure = null;

            if (!suppressed)
            {
                try
                {
                    if (!_initialized) Initialize();
                    if (_available)
                    {
                        Speech.SpeechDelivery delivery;
                        lock (_backendLock)
                        {
                            // #521: where the reader can say what became of
                            // an utterance, it goes to the paced delivery,
                            // which hands the reader one at a time and
                            // reports back by ticket. The channel is a
                            // capability the backend exposes; where it is
                            // null this is the same synchronous hand-off it
                            // has always been.
                            var channel = (_backend as Speech.PrismScreenReader)?.CompletionChannel;
                            if (channel != null)
                            {
                                var pump = PumpLocked();
                                lock (_completionGate)
                                {
                                    ticket = interrupt
                                        ? pump.Interrupt(channel, message)
                                        : pump.Enqueue(channel, message);
                                    if (_completionRequest.Value is { } request)
                                    {
                                        _completionWaiters[ticket] = request.Result;
                                        request.Registered = true;
                                    }
                                }
                                delivery = Speech.SpeechDelivery.Accepted;
                            }
                            else
                            {
                                delivery = _backend?.Speak(message, interrupt)
                                           ?? Speech.SpeechDelivery.NotAttempted;
                            }
                        }

                        // #277: this used to be an unconditional
                        // reachedBackend = true, and that one assumption is
                        // what let every instrument we own claim the words
                        // went out when the backend had refused them.
                        reachedBackend = delivery.Delivered;
                        deliveryFailure = delivery.Failure;

                        if (reachedBackend)
                        {
                            if (!salvaged) Remember(message);
                            // rendered means "actually sounded": with render off the
                            // diverted backend accepted the text and discarded it,
                            // and the transcript must not claim otherwise.
                            rendered = OutputChannelRecorder.RenderEnabled;
                            // "Spoke" is kept as the word, because every capture
                            // reading since #503 greps for it; #521's own finding
                            // is that it has only ever meant "handed to the
                            // reader". The ticket says a real answer is coming.
                            //
                            // VERBOSE ON PURPOSE (#506): detailed capture records
                            // every sentence spoken; the ordinary log gets
                            // SpeechTally's counts instead, because a log that
                            // wrote every sentence all day grows fast (Noel,
                            // 2026-10-27). A paced ticket is counted at its
                            // outcome instead (OnPacedOutcome), because the
                            // pump can still withdraw it or the reader refuse it.
                            if (ticket == 0) Speech.SpeechTally.Shared.NoteSaid();
                            Tracing.TraceLine(
                                $"ScreenReaderOutput: Spoke '{message}' via "
                                + $"{_screenReaderName ?? "no named reader"} (interrupt={interrupt}"
                                + $"{(salvaged ? ", salvaged" : string.Empty)}"
                                + $"{(ticket != 0 ? $", paced #{ticket}" : string.Empty)})",
                                TraceLevel.Verbose);
                        }
                        NoteDelivery(delivery, message);
                    }
                }
                catch (Exception ex)
                {
                    Tracing.TraceLine($"ScreenReaderOutput: Error speaking - {ex.Message}", TraceLevel.Warning);
                }
            }

            // #171: every utterance is recorded AFTER the render attempt so
            // the rendered flag is truthful. A suppressed message is diverted,
            // not dropped - the transcript shows it fired.
            if (OutputChannelRecorder.RecordEnabled)
            {
                string? recordOrigin = salvaged
                    ? (string.IsNullOrEmpty(origin) ? "(salvaged)" : origin + " (salvaged)")
                    : origin;
                OutputChannelRecorder.RecordSpeech(message, level?.ToString(), intent?.ToString(),
                    interrupt, gated: false, suppressed, rendered, recordOrigin,
                    reader: _screenReaderName, deliveryFailure: deliveryFailure);
            }

            return new Speech.SpeechHandoff(reachedBackend, ticket);
        }

        /// <summary>
        /// Whether the speech backend is currently refusing what we hand it.
        /// 0 = healthy, 1 = failing. Only the TRANSITIONS are traced loudly.
        /// </summary>
        private static int _deliveryFailing;

        /// <summary>
        /// Say — once, loudly — when the speech layer starts refusing
        /// utterances, and say when it starts working again.
        ///
        /// <b>This is the whole point of #277.</b> A dead binding silently
        /// disabled every downstream announcement while every downstream trace
        /// claimed success, so the fault presented as an independent bug in
        /// whichever subsystem the operator happened to be using — a JAWS
        /// ancestor recital, a capture-stop that announced nothing, an
        /// every-other-press tuning stutter. Three findings in two days, all
        /// the same fault in a different disguise, each one costing a reader
        /// switch and a manual listen to eliminate. With the return code read,
        /// the class becomes self-reporting: one line saying the speech layer
        /// cannot deliver, instead of an unbounded family of mysteries.
        ///
        /// <b>Transitions, not every utterance, and that is deliberate.</b>
        /// A dead binding refuses everything, so per-utterance Error lines
        /// would produce thousands of them and bury the first — the same
        /// mechanism that made a real signal invisible in a haystack of benign
        /// build warnings. The first refusal is loud; the rest are Warnings
        /// carrying the same detail for anyone reading a capture; recovery is
        /// stated explicitly, because "the errors stopped" and "the last
        /// utterance happened to be one nobody sent" look identical otherwise.
        /// </summary>
        private static void NoteDelivery(in Speech.SpeechDelivery delivery, string message)
        {
            if (delivery.Refused)
            {
                Speech.SpeechTally.Shared.NoteRefused();
                bool first = System.Threading.Interlocked.Exchange(ref _deliveryFailing, 1) == 0;
                if (first)
                {
                    Tracing.TraceLine(
                        "ScreenReaderOutput: THE SPEECH LAYER CANNOT DELIVER. The backend "
                        + $"refused an utterance: {delivery.Failure}. Everything spoken from "
                        + "here on is going nowhere until this clears, so any missing "
                        + "announcement anywhere in the application is THIS, not a fault in "
                        + $"whatever was being used at the time. First refused: '{message}'",
                        TraceLevel.Error);
                }
                else
                {
                    Tracing.TraceLine(
                        $"ScreenReaderOutput: NOT spoken - {delivery.Failure}: '{message}'",
                        TraceLevel.Warning);
                }
                return;
            }

            if (delivery.Delivered
                && System.Threading.Interlocked.Exchange(ref _deliveryFailing, 0) == 1)
            {
                Tracing.TraceLine(
                    "ScreenReaderOutput: speech delivery recovered - the backend is accepting "
                    + $"utterances again (reader {_screenReaderName ?? "unnamed"}).",
                    TraceLevel.Info);
            }
        }

        /// <summary>
        /// Best-effort cut of current speech, for the arbiter's Urgent path.
        /// Deliberately does NOT record a silence event: Urgent's own speech
        /// event, with intent Urgent, already tells a transcript reader the
        /// queue was cut, and a paired silence line would double-count it.
        /// </summary>
        private static void SilenceBackendQuietly()
        {
            try
            {
                Speech.SpeechDelivery answer;
                lock (_backendLock) { answer = _backend?.Silence() ?? Speech.SpeechDelivery.NotAttempted; }
                NoteSilenceAnswer(answer, "the urgent path's cut");
            }
            catch { }
        }

        /// <summary>
        /// The reader's answer to the last stop request, and which call asked.
        /// Kept for the trace and for a reader of the code; nothing may act on
        /// it.
        /// </summary>
        /// <remarks>
        /// <b>An accepted answer means the reader took the REQUEST, never that
        /// speech has stopped.</b> No supported backend can say when speaking
        /// has ended (see <see cref="Speech.IScreenReader.Silence"/>), so
        /// nothing here may release a turn, retire a debt or start the next
        /// sentence on this value. That is the defect this answer could
        /// otherwise reintroduce.
        /// </remarks>
        internal static (Speech.SpeechDelivery Answer, string Caller) LastSilenceAnswer { get; private set; }

        /// <summary>
        /// Keep a stop request's answer and trace a refusal. An accepted or
        /// unattempted stop is not traced: the urgent path cuts on every
        /// urgent sentence, and a line each time would bury the one that
        /// matters, a reader refusing to stop.
        /// </summary>
        private static void NoteSilenceAnswer(Speech.SpeechDelivery answer, string caller)
        {
            LastSilenceAnswer = (answer, caller);
            if (answer.Refused)
            {
                Tracing.TraceLine(
                    $"ScreenReaderOutput: the reader refused a stop request ({caller}): {answer.Failure}",
                    TraceLevel.Warning);
            }
        }

        /// <summary>Record a verbosity-gated utterance - fired but filtered.</summary>
        private static void RecordGated(string message, VerbosityLevel level,
            Speech.SpeechIntent? intent, string? origin)
        {
            if (!OutputChannelRecorder.RecordEnabled) return;
            OutputChannelRecorder.RecordSpeech(message, level.ToString(), intent?.ToString(),
                interrupt: false, gated: true, suppressed: SuppressSpeech, rendered: false, origin);
        }

        // Compact call-site tag for transcript events, e.g. "FlexBase.cs:1878 Start".
        // Caller-info attributes make this free at runtime - no stack walk.
        private static string FormatOrigin(string callerFile, int callerLine, string callerMember)
        {
            string name;
            try { name = Path.GetFileName(callerFile); }
            catch { name = callerFile; }
            if (string.IsNullOrEmpty(name)) return callerMember;
            return $"{name}:{callerLine} {callerMember}";
        }

        /// <summary>
        /// Legacy bool form. Retained so 664 call sites keep working while they
        /// migrate to <see cref="Speech.SpeechIntent"/> deliberately, a cluster
        /// at a time, rather than in one unreviewable sweep.
        ///
        /// **Note the mapping is asymmetric on purpose.** true becomes
        /// Interrupt, which is what it always meant. false becomes Queue rather
        /// than "some third thing", because letting the screen reader queue is
        /// exactly what not-interrupting has always done. So this overload
        /// changes NO behaviour relative to the intent form; it only renames it.
        ///
        /// (Both forms now share the arbiter's protection policy: an
        /// interrupt=true call from here re-queues queued speech believed
        /// unheard, exactly as SpeechIntent.Interrupt does. That matters
        /// because the 429 legacy interrupt-true sites are precisely where the
        /// destroy-by-timing race lived.)
        /// </summary>
        public static void Speak(string message, bool interrupt = false,
            [CallerFilePath] string callerFile = "",
            [CallerLineNumber] int callerLine = 0,
            [CallerMemberName] string callerMember = "")
        {
            if (string.IsNullOrEmpty(message)) return;
            // Delegating keeps behaviour identical to the intent overloads and
            // gives the #171 transcript one funnel.
            _arbiter.Emit(Speech.PressedKeyName.Lead(message), interrupt, null, null,
                FormatOrigin(callerFile, callerLine, callerMember));
        }

        /// <summary>
        /// Speak a message through the active screen reader, filtered by verbosity level.
        /// Messages are only spoken if their level is at or below CurrentVerbosity.
        /// Critical messages are always spoken (even at "Off"/Critical setting).
        /// </summary>
        /// <param name="message">The message to speak</param>
        /// <param name="level">Verbosity level — Critical always spoken, Terse at Terse+, Chatty at Chatty only</param>
        /// <param name="interrupt">If true, interrupts any current speech</param>
        /// <param name="subject">What it is about, so it can be retired when that changes (optional).</param>
        /// <param name="stillValid">
        /// The producer's answer to "is what this says still so", asked before
        /// any replay of an unheard queued copy (round four, Codex's re-check
        /// B3). Never waits and never throws on purpose: it is asked inside the
        /// speech arbiter's lock, and a throw is taken as "no", so the copy is not
        /// replayed. Null means "cannot say yet" (round five, B3a): it is asked
        /// again at the arbiter's next window, within a bound.
        /// </param>
        public static void Speak(string message, VerbosityLevel level, bool interrupt = false, string? subject = null,
            Func<bool?>? stillValid = null,
            [CallerFilePath] string callerFile = "",
            [CallerLineNumber] int callerLine = 0,
            [CallerMemberName] string callerMember = "")
        {
            if (string.IsNullOrEmpty(message)) return;
            string origin = FormatOrigin(callerFile, callerLine, callerMember);
            if (!Admits(level))
            {
                RecordGated(message, level, null, origin);
                return;
            }
            message = Speech.PressedKeyName.Lead(message);
            _arbiter.Emit(message, interrupt, null, level, origin, subject, additive: false, stillValid: stillValid);
        }

        /// <summary>
        /// Cycle verbosity: Chatty → Terse → Off → Chatty.
        /// Returns a spoken announcement of the new level.
        /// </summary>
        public static VerbosityLevel CycleVerbosity()
        {
            // Three-way on purpose. Diagnostic is NOT in this rotation - see
            // the enum. A tester turns it on in Settings and means it; nobody
            // should arrive there by pressing a hotkey once too often and then
            // wonder why the application started narrating its plumbing.
            CurrentVerbosity = CurrentVerbosity switch
            {
                VerbosityLevel.Chatty => VerbosityLevel.Terse,
                VerbosityLevel.Terse => VerbosityLevel.Critical,
                _ => VerbosityLevel.Chatty,
            };

            // Always announce the new level (this is Critical-level — user needs to know)
            string label = Lexicon.Get("connect.session.verbosity_changed", CurrentVerbosity);
            Speak(label, true);
            return CurrentVerbosity;
        }

        /// <summary>
        /// The greeting, spoken once when the application starts.
        ///
        /// Distinct from the arrival announcement at Home, which says where you
        /// landed and in which tuning mode. This one only says the application
        /// is up - a greeting delivered AFTER you have chosen a radio and
        /// connected is describing a moment that passed thirty seconds ago.
        ///
        /// Queued, not interrupting: it is the first utterance of the startup
        /// series, and the connect dialog announcing itself is the second.
        /// Under the old bool this was an interrupt guarded by a 2-second
        /// sleep, which is what a queue looks like when you do not have one.
        /// </summary>
        public static void SpeakGreeting()
        {
            string msg;
            switch (CurrentVerbosity)
            {
                case VerbosityLevel.Chatty:
                    // Chatty is where the version belongs: discoverable without
                    // being recited to everyone at every launch, and the single
                    // most useful thing to have already heard when something
                    // later goes wrong and needs reporting.
                    var version = DiagnosticSnapshot.QuickFileVersion;
                    msg = string.IsNullOrEmpty(version)
                        ? Lexicon.Get("connect.session.greeting")
                        : Lexicon.Get("connect.session.greeting_with_version", ("version", version));
                    break;

                case VerbosityLevel.Terse:
                    // You just launched it. You know what it is.
                    msg = Lexicon.Get("connect.session.greeting_terse");
                    break;

                default:
                    // Critical means speech off for everything but the things
                    // that matter. A greeting is not one of them.
                    return;
            }

            // A greeting cut at launch is said again once the reader is free,
            // which could be seconds after a cancelled connect had sent the
            // operator to another program (#1550, 2026-12-27 10:25:51). Not
            // then, and not once Home's arrival has waited for the return.
            Speak(msg, Speech.SpeechIntent.Queue, VerbosityLevel.Critical,
                stillValid: () => ConnectBriefing.Current.GreetingStillWanted(WindowActivation.AlreadyOurs));
        }

        /// <summary>
        /// Verbosity-aware "no radio connected" announcement, used when a Radio-scope
        /// keystroke fires without a connected radio. Ensures every Radio-scope key
        /// produces audible feedback in the disconnected state instead of going silent.
        ///
        /// Spoken at Critical level — connection status is the enum's stated example
        /// of an always-spoken message, so even users at "Off" hear a brief form.
        /// Interrupts any current speech so the answer lands immediately.
        ///
        /// When <paramref name="actionLabel"/> is provided (a verb-led short phrase
        /// like "change band"), the announcement names what the user just tried to
        /// do — "Unable to change band, JJ Flexible Home no radio connected" — so
        /// the failure isn't ambiguous when the same key would normally do many
        /// different things depending on radio state.
        /// </summary>
        public static void SpeakNoRadioConnected(string? actionLabel = null)
        {
            string msg = string.IsNullOrWhiteSpace(actionLabel)
                ? Lexicon.Get("connect.no_radio.plain", CurrentVerbosity)
                : Lexicon.Get("connect.no_radio.action", CurrentVerbosity,
                    ("actionLabel", actionLabel));
            Speak(msg, VerbosityLevel.Critical, true);
        }

        /// <summary>
        /// Output a message through both speech and braille (if available).
        /// </summary>
        /// <param name="message">The message to output</param>
        /// <param name="interrupt">If true, interrupts any current speech</param>
        public static void Output(string message, bool interrupt = false,
            [CallerFilePath] string callerFile = "",
            [CallerLineNumber] int callerLine = 0,
            [CallerMemberName] string callerMember = "")
        {
            if (string.IsNullOrEmpty(message)) return;

            bool rendered = false;
            try
            {
                if (!_initialized)
                {
                    Initialize();
                }

                if (_available)
                {
                    Speech.SpeechDelivery delivery;
                    lock (_backendLock)
                    {
                        delivery = _backend?.Output(message, interrupt)
                                   ?? Speech.SpeechDelivery.NotAttempted;
                    }
                    if (delivery.Delivered)
                    {
                        rendered = OutputChannelRecorder.RenderEnabled;
                        // Verbose like "Spoke", and counted the same way (#506).
                        Speech.SpeechTally.Shared.NoteSaid();
                        Tracing.TraceLine(
                            $"ScreenReaderOutput: Output '{message}' via "
                            + $"{_screenReaderName ?? "no named reader"}",
                            TraceLevel.Verbose);
                    }
                    // #277: same instrument as the speech path. This one
                    // carries braille as well, so a refusal here is the only
                    // signal we have that a braille display stopped receiving.
                    NoteDelivery(delivery, message);
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLine($"ScreenReaderOutput: Error outputting - {ex.Message}", TraceLevel.Warning);
            }

            if (OutputChannelRecorder.RecordEnabled)
            {
                OutputChannelRecorder.RecordBrailleOutput(message, interrupt, rendered,
                    FormatOrigin(callerFile, callerLine, callerMember));
            }
        }

        /// <summary>
        /// Speak a message and wait approximately long enough for it to be spoken.
        /// Use this for important messages that shouldn't be cut off.
        /// </summary>
        /// <param name="message">The message to speak</param>
        public static void SpeakAndWait(string message,
            [CallerFilePath] string callerFile = "",
            [CallerLineNumber] int callerLine = 0,
            [CallerMemberName] string callerMember = "")
        {
            // Caller info passed through explicitly, or the transcript would
            // stamp every SpeakAndWait utterance as originating here.
            Speak(message, false, callerFile, callerLine, callerMember);

            // With render off there is nothing to wait for - the settle window
            // is exactly the per-press cost the silent channel exists to kill.
            if (!OutputChannelRecorder.RenderEnabled) return;

            // Estimate how long the message takes to speak
            int delayMs = Math.Max(MinDelayMs, Math.Min(MaxDelayMs, message.Length * MsPerCharacter));
            System.Threading.Thread.Sleep(delayMs);
        }

        /// <summary>
        /// Speak a message and wait asynchronously. Use in async methods.
        /// </summary>
        /// <param name="message">The message to speak</param>
        public static async Task SpeakAndWaitAsync(string message,
            [CallerFilePath] string callerFile = "",
            [CallerLineNumber] int callerLine = 0,
            [CallerMemberName] string callerMember = "")
        {
            Speak(message, false, callerFile, callerLine, callerMember);

            // Same rule as SpeakAndWait: no render, no settle window.
            if (!OutputChannelRecorder.RenderEnabled) return;

            // Estimate how long the message takes to speak
            int delayMs = Math.Max(MinDelayMs, Math.Min(MaxDelayMs, message.Length * MsPerCharacter));
            await Task.Delay(delayMs);
        }

        /// <summary>
        /// Stop any current speech.
        /// </summary>
        public static void Silence(
            [CallerFilePath] string callerFile = "",
            [CallerLineNumber] int callerLine = 0,
            [CallerMemberName] string callerMember = "")
        {
            try
            {
                if (_available)
                {
                    Speech.SpeechDelivery answer;
                    lock (_backendLock) { answer = _backend?.Silence() ?? Speech.SpeechDelivery.NotAttempted; }
                    NoteSilenceAnswer(answer, "a silence request");
                }
            }
            catch { /* ignore */ }

            // What waits in the paced delivery is the same backlog, one stage
            // closer to us; silencing must withdraw it too, or it would be
            // handed to the reader a moment after the operator asked for
            // quiet (#521).
            try { _pump?.Discard("the operator silenced speech"); } catch { /* best effort */ }

            // The operator (or a transition) asked for quiet: the arbiter must
            // forget its believed backlog, or the next interrupt would
            // "salvage" and re-speak the very utterances this call shut up.
            _arbiter.OnSilenced();

            // Recorded because an explicit silence is a cutoff: a transcript
            // reader chasing "it stopped mid-sentence" needs this line.
            if (OutputChannelRecorder.RecordEnabled)
            {
                OutputChannelRecorder.RecordSilence(FormatOrigin(callerFile, callerLine, callerMember));
            }
        }

        /// <summary>
        /// Clean up resources. Call at app shutdown.
        /// </summary>
        public static void Shutdown()
        {
            // The last speech counts first, while the trace is still open (#506).
            try { Speech.SpeechTally.Shared.Write("shutdown"); } catch { /* ignore */ }

            // The watchdog first: it is the one thing that can decide to build
            // a NEW backend, and it must not do that while we are tearing the
            // current one down.
            try { StopReaderWatch(); } catch { /* ignore */ }

            // Stop the arbiter's timers next, so a coalesced settle cannot
            // fire into a backend that is mid-disposal.
            try { _arbiter.DiscardAll(); } catch { /* ignore */ }

            // The delivery thread goes before the backend it speaks through.
            // Dispose does not join it — it may be inside a hung RPC — but it
            // retires the generation so nothing it returns is acted on.
            try { _pump?.Dispose(); _pump = null; } catch { /* ignore */ }

            try
            {
                if (_initialized)
                {
                    lock (_backendLock) { _backend?.Dispose(); }
                }
            }
            catch { /* ignore */ }

            _initialized = false;
            _available = false;
            _screenReaderName = null;
        }

        /// <summary>
        /// Gets whether screen reader output is available.
        /// </summary>
        public static bool IsAvailable
        {
            get
            {
                if (!_initialized) Initialize();
                return _available;
            }
        }

        /// <summary>
        /// Gets the name of the detected screen reader, or null if using SAPI fallback.
        /// </summary>
        public static string ScreenReaderName
        {
            get
            {
                if (!_initialized) Initialize();
                return _screenReaderName;
            }
        }

        /// <summary>
        /// Gets the last message that was spoken, for repeat-last-message functionality.
        /// </summary>
        public static string LastMessage => _lastMessage;

        // ══ Recent speech history (#70, Sprint 32 Track H) ══
        //
        // Repeat-last-message could only ever repeat ONE message, and by the
        // time an operator reaches for it the thing they wanted has usually
        // been overwritten: connect alone emits a short series, and any key
        // press between hearing something and asking for it again destroys it.
        // A single-slot memory is exactly one press too shallow to be useful.
        //
        // The arbiter's per-key last-spoken state looks like history and is
        // not: it is per-key dedup state, it holds only the newest value per
        // key, and an urgent flush clears the whole thing — which is to say it
        // is emptied precisely when something worth re-reading has just
        // happened.
        //
        // So this is a proper ring: the last ten distinct utterances, newest
        // first, recorded at the single point where text actually reaches the
        // backend so no new intent can bypass it.

        /// <summary>How many past utterances are kept.</summary>
        private const int HistoryDepth = 10;

        /// <summary>
        /// How long the operator has to press again before the walk restarts at
        /// the newest message. Long enough to hear a short utterance and decide
        /// to keep going, short enough that coming back later starts from the
        /// present rather than from wherever they stopped.
        /// </summary>
        private const int HistoryWalkResetMs = 6000;

        private static readonly List<string> _history = new List<string>(HistoryDepth);
        private static readonly object _historyLock = new object();
        private static int _historyCursor = -1;
        private static DateTime _lastWalkAt = DateTime.MinValue;

        /// <summary>
        /// True while a replay is being emitted, so the replay does not enter
        /// the history it is reading from. Without this, pressing repeat twice
        /// would fill the ring with copies of one message.
        /// </summary>
        [ThreadStatic] private static bool _replaying;

        private static void Remember(string message)
        {
            _lastMessage = message;
            if (_replaying) return;
            if (string.IsNullOrEmpty(message)) return;

            lock (_historyLock)
            {
                // A value spoken twice running tells the operator nothing the
                // second time and would push something useful off the end.
                if (_history.Count > 0 && string.Equals(_history[0], message, StringComparison.Ordinal))
                    return;

                _history.Insert(0, message);
                if (_history.Count > HistoryDepth) _history.RemoveAt(_history.Count - 1);

                // Anything newly spoken makes a walk in progress stale.
                _historyCursor = -1;
            }
        }

        /// <summary>
        /// The recent utterances, newest first. A snapshot — safe to enumerate.
        /// </summary>
        public static IReadOnlyList<string> RecentMessages
        {
            get { lock (_historyLock) { return _history.ToArray(); } }
        }

        /// <summary>
        /// Speak the next message back through the history.
        ///
        /// The first press after a pause says the most recent thing; pressing
        /// again promptly steps further back, and running off the oldest wraps
        /// to the newest. Wrapping rather than stopping is deliberate: a silent
        /// dead end is indistinguishable from a broken key, and announcing the
        /// end would need wording for a state the operator can already feel
        /// when the newest message comes round again.
        /// </summary>
        /// <returns>False when there is nothing recorded yet.</returns>
        public static bool RepeatRecent() => Walk(older: true);

        /// <summary>
        /// Step FORWARD through the walk — toward the most recent message.
        /// Same rules as <see cref="RepeatRecent"/> in every other respect:
        /// the first press after a pause says the newest thing, and running
        /// off the newest wraps round to the oldest.
        /// </summary>
        /// <remarks>
        /// Added 2026-08-31. The walk was backward-only, so overshooting the
        /// message you wanted cost up to nine more presses to come round
        /// again. Noel proposed the pairing and the reason it is on an
        /// ADJACENT key rather than a shifted one: F4 and F5 sit next to each
        /// other, so back-is-left and forward-is-right is carried by the keys
        /// themselves, which is a cue a shifted chord cannot give somebody
        /// finding the function row by feel.
        ///
        /// Ctrl+F4 keeps its existing meaning. Putting BACK on Ctrl+F3 and
        /// forward on Ctrl+F4 would have given the identical ergonomics while
        /// reversing a documented, shipped binding — the same spatial logic
        /// for the price of everybody's muscle memory.
        /// </remarks>
        /// <returns>False when there is nothing recorded yet.</returns>
        public static bool RepeatRecentNewer() => Walk(older: false);

        /// <summary>
        /// The message the walk is currently sitting on, WITHOUT speaking it
        /// and without moving the cursor. A stale walk reads as the newest
        /// message, which is exactly what the walk itself would say on its
        /// next press — one rule, not two.
        /// </summary>
        /// <remarks>
        /// For the clipboard copy (Ctrl+J, Ctrl+C). Reading this REFRESHES the
        /// walk's clock on purpose: copying is a thing you do part-way through
        /// deciding, and a six-second timeout that fires while you think would
        /// silently hand you a different message than the one you just heard.
        /// </remarks>
        public static string CurrentRecent()
        {
            lock (_historyLock)
            {
                if (_history.Count == 0) return null;
                bool stale = (DateTime.UtcNow - _lastWalkAt).TotalMilliseconds > HistoryWalkResetMs;
                int at = (stale || _historyCursor < 0) ? 0 : _historyCursor;
                _historyCursor = at;
                _lastWalkAt = DateTime.UtcNow;
                return _history[at];
            }
        }

        /// <summary>
        /// Where the walk lands next. Pure, so the wrap arithmetic can be
        /// pinned without a speech backend.
        /// </summary>
        /// <remarks>
        /// The hazard worth extracting for: stepping toward the NEWER end from
        /// cursor 0 is -1 before the modulus, and in C# <c>-1 % n</c> is -1,
        /// not n-1. Without adding <paramref name="count"/> first, the very
        /// first forward press on a fresh walk indexes the list at -1 and
        /// throws — on a background thread, where an unhandled exception is
        /// silent process death rather than a message.
        ///
        /// A stale walk lands on the newest whichever direction was asked for:
        /// the first press after a pause says the most recent thing, and that
        /// is one rule rather than two.
        /// </remarks>
        internal static int StepCursor(int cursor, int count, bool older, bool stale)
        {
            if (count <= 0) return 0;
            if (stale || cursor < 0) return 0;
            return older
                ? (cursor + 1) % count
                : (cursor - 1 + count) % count;
        }

        private static bool Walk(bool older)
        {
            string message;
            lock (_historyLock)
            {
                if (_history.Count == 0) return false;

                bool stale = (DateTime.UtcNow - _lastWalkAt).TotalMilliseconds > HistoryWalkResetMs;
                _historyCursor = StepCursor(_historyCursor, _history.Count, older, stale);

                _lastWalkAt = DateTime.UtcNow;
                message = _history[_historyCursor];
            }

            // Critical, and past the verbosity gate on purpose: the operator
            // asked for this one by pressing a key, so the setting that governs
            // how much the application volunteers has no bearing on it.
            //
            // Through the arbiter so the replay's interrupt salvages any queued
            // backlog instead of destroying it — asking to hear something again
            // must not silently cost the operator something they had not heard
            // the first time.
            _replaying = true;
            try { _arbiter.Emit(message, interrupt: true, null, null, null); }
            finally { _replaying = false; }
            return true;
        }

        /// <summary>
        /// Gets whether braille output is available.
        /// </summary>
        public static bool HasBraille
        {
            get
            {
                if (!_initialized) Initialize();
                return _available && _backend?.HasBraille == true;
            }
        }

        /// <summary>
        /// Which speech library is actually driving output — "Prism", or "none"
        /// when nothing came up. Reported on the About page and in every crash
        /// report and debug bundle, because on 2026-08-17 a completely
        /// non-functional Prism integration was indistinguishable from a working
        /// one: the fallback caught it, speech carried on, and nothing anywhere
        /// said which library was talking.
        /// </summary>
        public static string BackendName
        {
            get
            {
                if (!_initialized) Initialize();
                return _backend?.BackendName ?? "none";
            }
        }

        /// <summary>
        /// Why the application has no speech; None while it has. For the box that tells the operator
        /// so at start (<see cref="Speech.SpeechFailureAlert"/>) and for the trace.
        /// </summary>
        public static Speech.NoSpeechCause WhyNoSpeech =>
            IsAvailable ? Speech.NoSpeechCause.None : _backend switch
            {
                Speech.NullScreenReader nothing => nothing.Why,
                null => Speech.NoSpeechCause.LibraryFailed,        // Initialize threw
                _ => Speech.NoSpeechCause.NothingToSpeakWith,      // it is up, and lost what it spoke with
            };

        /// <summary>
        /// Re-state which speech backend is live, for the trace file.
        ///
        /// Initialize() runs from ApplicationEvents before GetConfigInfo turns
        /// boot tracing on, so its own trace line lands before there is a file
        /// to land in — which meant the single most load-bearing fact about
        /// accessibility (which library is driving the user's ears) appeared in
        /// no trace anyone could send us. Found 2026-08-17 while trying to
        /// confirm Prism had actually loaded and finding nothing at all.
        ///
        /// Called from GetConfigInfo immediately after Tracing.On. Safe to call
        /// more than once; it only reports.
        /// </summary>
        /// <summary>
        /// The kind of channel speech is running on. See
        /// <see cref="Speech.SpeechTier"/> - the tiers are not interchangeable.
        /// </summary>
        public static Speech.SpeechTier Tier =>
            (_backend as Speech.PrismScreenReader)?.Tier ?? Speech.SpeechTier.None;

        /// <summary>
        /// Ask the backend to re-evaluate now that the application owns a
        /// visible window.
        ///
        /// This exists because of an ordering constraint we cannot remove:
        /// speech comes up during startup, before anything is drawn, but the
        /// UI Automation channel REQUIRES a visible top-level window at the
        /// moment it initialises. So the only chance to reach a Narrator user
        /// arrives after the main window is shown.
        ///
        /// A no-op unless we settled for a raw synthesiser - a controller-based
        /// reader is already the better channel and is never displaced.
        /// Returns true when the channel actually changed.
        /// </summary>
        public static bool TryUpgradeChannel()
        {
            if (_backend is not Speech.PrismScreenReader prism) return false;
            // State refresh, transcript event and any announcement all happen
            // in OnChannelChanged, which the upgrade raises on success — one
            // path for every way the channel can move (#167).
            return prism.TryUpgradeToUia();
        }

        /// <summary>
        /// The backend moved to a different channel after startup — the UIA
        /// upgrade once the main window exists, or a controller reader (NVDA,
        /// JAWS) arriving late or coming back from a restart (#167). May be
        /// called from a worker thread.
        /// </summary>
        private static void OnChannelChanged(Speech.SpeechTier tier, string? reader)
        {
            // THE FLUSH BELONGS HERE, AND IT IS NOW OFF THIS THREAD.
            //
            // Prism changes the channel on its own initiative whenever the
            // operator starts a different reader, and that is the COMMON
            // route — the watchdog only fires when Prism did not get there
            // first. So this handler needs the same arbiter flush the
            // watchdog's re-bind does, and it had none: the salvage ledger,
            // the last-spoken map and the reader-busy lease all survived into
            // a reader they did not describe.
            //
            // A DiscardAll() call was added at this point on 2026-08-27 and
            // REVERTED THE SAME HOUR: it hung the application. This event is
            // hooked inside lock (_backendLock), and the arbiter's own sink
            // and silence paths take _backendLock in turn — so flushing
            // INLINE inverts the two locks against every ordinary utterance.
            // That is the hazard the re-bind path's own comment warns about;
            // it was read, applied to that path, and not checked against
            // this one.
            //
            // WHY A WORKER TASK IS THE ANSWER RATHER THAN CAREFUL PLACEMENT.
            // The inversion is a property of what the CALLER already holds,
            // and this handler cannot know that — it is raised by Prism, from
            // whichever thread noticed the change, through a subscription that
            // is itself established under the backend lock. No position within
            // this method is provably safe. A task takes no caller-held lock at
            // all: it acquires the arbiter's lock and then the backend lock, in
            // that order, exactly as every ordinary utterance does, so there is
            // no pair left to invert. The announcement moves into the same task
            // so it still lands AFTER the flush rather than racing it.
            //
            // #291 is why this could not wait. Fixing the re-acquire edge means
            // Prism now re-binds after losing a reader instead of standing on a
            // dead channel, so this handler fires in cases where it previously
            // never ran at all — and each of those is a reader swap carrying
            // another reader's backlog into the new one.

            _available = _backend?.HasSpeech == true;
            _screenReaderName = _backend?.DetectedReader;

            // The transcript gets a second speech-backend event: the tier
            // moving from Synthesiser to ScreenReader IS the assertion the
            // recovery test makes, and it needs no ears.
            if (OutputChannelRecorder.RecordEnabled)
            {
                OutputChannelRecorder.RecordSpeechBackend(
                    _backend?.BackendName ?? "none", _screenReaderName, tier.ToString(),
                    _available, _backend?.HasBraille == true);
            }

            Tracing.TraceLine(
                $"Speech channel changed: tier={tier}, reader={_screenReaderName ?? "none detected"}, "
                + $"speech={_available}, braille={_backend?.HasBraille == true}",
                TraceLevel.Info);

            // The backend moved without us asking, so the watchdog's belief
            // about what we are bound to is now stale. Telling it here is what
            // lets Prism's own recovery win a race with ours: the next
            // observation agrees and the watchdog stands down having done
            // nothing.
            _watch.NoteBound(_screenReaderName, tier == Speech.SpeechTier.ScreenReader);

            // The flush, and then the announcement, both off this thread — see
            // the lock-inversion note at the top of this method.
            System.Threading.Tasks.Task.Run(() =>
            {
                // Nothing queued may survive into the new reader. DiscardAll
                // clears the pending set, the believed-pending ledger and the
                // per-key dedup (so the next value speaks rather than being
                // suppressed as a duplicate of something spoken to a reader
                // that has gone). Same call the watchdog's re-bind makes, and
                // never given a second implementation. The paced delivery's
                // queue is the same backlog one stage nearer and goes too.
                try { _pump?.Discard("the speech channel changed"); } catch { /* best effort */ }
                try { _arbiter.DiscardAll(); } catch { /* best effort */ }

                // Announce ONLY the climb onto the operator's own reader, once
                // and quietly (queued, Terse). Until this moment they were
                // hearing a strange voice with no explanation; this line is
                // spoken by the reader they configured, in their own voice,
                // which is itself most of the message. The UIA upgrade stays
                // silent - it happens at startup before anything worth
                // interrupting, and "your reader now speaks our text" is not
                // something an operator needs narrated.
                if (tier != Speech.SpeechTier.ScreenReader) return;
                try
                {
                    string name = string.IsNullOrEmpty(_screenReaderName)
                        ? Lexicon.Get("connect.session.screen_reader_unnamed")
                        : _screenReaderName;
                    Speak(Lexicon.Get("connect.session.speech_channel_changed", ("name", name)),
                        Speech.SpeechIntent.Queue, VerbosityLevel.Terse);
                }
                catch (Exception ex)
                {
                    Tracing.TraceLine(
                        $"ScreenReaderOutput: channel-change announcement threw - {ex.Message}",
                        TraceLevel.Warning);
                }
            });
        }

        /// <summary>
        /// State the speech channel into the trace: backend, reader, TIER, and
        /// what the reader watchdog can see.
        ///
        /// <b>Call this at the start of every detailed capture, not only at
        /// startup.</b> On 2026-08-26 four captures were read closely while
        /// chasing an evening of screen-reader symptoms and not one of them
        /// could say what the application was talking to — the line existed,
        /// but only in the startup log, which no mid-session capture contains.
        /// The whole evening's confusion was one already-written sentence
        /// filed where nobody was reading. An instrument that records the truth
        /// where nobody looks is the same as one that does not record it.
        ///
        /// The TIER is here because backend and reader together still do not
        /// say HOW we are talking, and the tiers are not interchangeable: our
        /// own text reaching the operator's reader, a UI Automation
        /// notification, and a second independent voice talking over their
        /// screen reader all report the same backend.
        /// </summary>
        public static void TraceBackend()
        {
            try
            {
                if (!_initialized) Initialize();
                Tracing.TraceLine(
                    $"Speech: backend={_backend?.BackendName ?? "none"}, "
                    + $"reader={_screenReaderName ?? "none detected"}, "
                    + $"tier={Tier}, "
                    + $"speech={_available}, braille={_backend?.HasBraille == true}",
                    TraceLevel.Info);
                // The factory said why, before there was a file to say it in.
                if (WhyNoSpeech is not Speech.NoSpeechCause.None and var why)
                    Tracing.TraceLine(Speech.SpeechFailureAlert.CauseLine(why), TraceLevel.Error);

                bool healthy = ScreenReaderPresence.ProbeWorks();
                string seen = ScreenReaderPresence.Detect() ?? "none";
                Tracing.TraceLine(
                    $"Speech watchdog: running reader={seen}, probe={(healthy ? "healthy" : "UNUSABLE")}, "
                    + $"watching every {WatchIntervalMs} ms, can recognise [{ScreenReaderPresence.ObservableReaders}]",
                    healthy ? TraceLevel.Info : TraceLevel.Warning);
            }
            catch (Exception ex)
            {
                Tracing.TraceLine($"Speech: could not report backend - {ex.Message}", TraceLevel.Warning);
            }
        }

        // ══ Re-detecting the screen reader (#283) ═════════════════════════
        //
        // Established at the radio 2026-08-26: launch under NVDA, switch to
        // JAWS, and the application goes on speaking to NVDA for the rest of
        // the session. JAWS, getting nothing from us, falls back to reading the
        // UI tree itself and recites ancestors on every arrow press. Close the
        // application, start JAWS first, relaunch, and everything works.
        //
        // Prism handles the swap; we are the layer that never asks again.
        //
        // The machinery that SHOULD have covered it was already here and could
        // not fire. PrismScreenReader re-acquires on the RISING edge of a
        // reader becoming available, and discards that edge while a controller
        // reader is already held. Start JAWS while NVDA is still up and the
        // rise is thrown away; NVDA then exits, the binding is flagged dead,
        // and nothing is left to re-trigger — JAWS is already available and
        // will not rise a second time. So the fix is not a new event, it is not
        // waiting for one: a watchdog compares what is RUNNING against what we
        // are BOUND TO, which cannot miss an edge because it never looks at
        // one.
        //
        // Noel's design, ruled the same day, and the order matters:
        // "we'll need to do a check on screen reader during the poll, and if it
        // changes we flush speech and send it to the right screen reader."

        /// <summary>
        /// How often the watchdog looks. One FindWindow per known reader, so
        /// the tick itself is microseconds; the interval is set by how long an
        /// operator should have to wait after swapping readers, not by cost.
        /// With the settle counts in <see cref="ScreenReaderWatch"/> a swap is
        /// acted on about three seconds after it happens, and a reader that
        /// merely restarted is ridden out without a rebind.
        /// </summary>
        private const int WatchIntervalMs = 1000;

        private static readonly ScreenReaderWatch _watch = new ScreenReaderWatch();
        private static System.Threading.Timer? _watchTimer;
        private static readonly object _watchLock = new object();
        private static bool _probeUnusableTraced;
        private static int _rebinding;   // 0/1, Interlocked — one rebind at a time

        /// <summary>
        /// Begin watching for a screen reader change. Idempotent; called from
        /// <see cref="Initialize"/> once the first binding exists.
        ///
        /// Deliberately not started when speech was diverted for a recorded
        /// transcript (#171): that run has no Prism, no reader and no ears, and
        /// a watchdog there would rebuild a real backend under a test.
        /// </summary>
        public static void StartReaderWatch()
        {
            if (!OutputChannelRecorder.RenderEnabled) return;
            lock (_watchLock)
            {
                if (_watchTimer != null) return;
                _watchTimer = new System.Threading.Timer(
                    _ => WatchTick(), null, WatchIntervalMs, WatchIntervalMs);
            }
            Tracing.TraceLine(
                $"Speech watchdog: watching for a screen reader change every {WatchIntervalMs} ms "
                + $"(can recognise [{ScreenReaderPresence.ObservableReaders}]).",
                TraceLevel.Info);
        }

        /// <summary>Stop watching. Safe to call when not started.</summary>
        public static void StopReaderWatch()
        {
            System.Threading.Timer? t;
            lock (_watchLock) { t = _watchTimer; _watchTimer = null; }
            t?.Dispose();
        }

        private static void WatchTick()
        {
            try
            {
                bool healthy = ScreenReaderPresence.ProbeWorks();
                string? seen = healthy ? ScreenReaderPresence.Detect() : null;

                switch (_watch.Observe(seen, healthy))
                {
                    case ScreenReaderWatch.Decision.Rebind:
                        RebindNow(seen);
                        break;

                    case ScreenReaderWatch.Decision.StandDown:
                        // Once. This is a machine-shaped condition, not an
                        // event: it will be true on every tick from now on, and
                        // a line a second is the trace flood that has already
                        // cost this project debugging sessions.
                        if (!_probeUnusableTraced)
                        {
                            _probeUnusableTraced = true;
                            Tracing.TraceLine(
                                "Speech watchdog: the screen-reader probe cannot see the shell, so it "
                                + "cannot tell 'no reader is running' from 'I cannot look'. Standing "
                                + "down rather than guessing — speech stays bound to "
                                + $"{_screenReaderName ?? "whatever it started on"}. A reader swap will "
                                + "not be noticed until the application is restarted.",
                                TraceLevel.Warning);
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                // A watchdog that can crash the process it guards is worse than
                // no watchdog. This runs on a pool thread, forever.
                Tracing.TraceLine($"Speech watchdog: tick threw - {ex.Message}", TraceLevel.Warning);
            }
        }

        /// <summary>
        /// Rebuild the speech backend against whatever reader is running now,
        /// flushing everything in flight on the way.
        ///
        /// <b>The flush is the load-bearing half.</b> Stopping speech to the
        /// reader that left is not enough. The arbiter keeps a believed-pending
        /// ledger and SALVAGES from it on the next interrupt, so a backlog that
        /// survived the switch would be re-spoken INTO THE NEW READER — the
        /// operator swaps readers and immediately hears a re-run of
        /// announcements meant for the last one. <c>DiscardAll</c> already
        /// clears the pending set, the ledger, and the per-key dedup (so the
        /// next value speaks rather than being suppressed as a duplicate);
        /// it is called on both sides of the swap and is never given a second
        /// implementation.
        ///
        /// It is called OUTSIDE <see cref="_backendLock"/> deliberately. The
        /// arbiter takes its own lock and then calls back in to the backend, so
        /// taking ours first and the arbiter's second would invert the order
        /// against every ordinary utterance and deadlock the speech path — the
        /// one failure a blind operator cannot diagnose.
        /// </summary>
        /// <param name="observedReader">
        /// What the probe saw, for the trace. The new backend chooses for
        /// itself; this is not passed to it.
        /// </param>
        internal static void RebindNow(string? observedReader)
        {
            if (System.Threading.Interlocked.Exchange(ref _rebinding, 1) == 1) return;
            string previous = _screenReaderName ?? "none";
            try
            {
                Tracing.TraceLine(
                    $"Speech watchdog: bound to '{previous}' (tier={Tier}) but '{observedReader ?? "no reader"}' "
                    + "is what is running. Flushing pending speech and re-binding.",
                    TraceLevel.Warning);

                // 1. Nothing queued may survive into the new reader — in the
                //    arbiter or in the paced delivery in front of it.
                try { _pump?.Discard("re-binding to the running reader"); } catch { /* best effort */ }
                try { _arbiter.DiscardAll(); } catch { /* best effort */ }

                bool speaks;
                Speech.SpeechTier tier;
                lock (_backendLock)
                {
                    // 2. Best-effort quiet on the way out. Usually a no-op: the
                    // reader we are talking to has typically already gone,
                    // which is the whole reason we are here.
                    try
                    {
                        NoteSilenceAnswer(_backend?.Silence() ?? Speech.SpeechDelivery.NotAttempted,
                            "re-binding to the running reader");
                    }
                    catch { /* best effort */ }

                    var old = _backend;
                    if (old is Speech.PrismScreenReader oldPrism)
                        oldPrism.ChannelChanged -= OnChannelChanged;

                    // 3. Dispose BEFORE creating. The opposite order would be
                    // safer against ending up with nothing — and would mean two
                    // live Prism contexts, both holding a controller binding to
                    // the same reader, which is the one shape this integration
                    // has already been burned by. It is affordable here because
                    // the factory does not return silence: with no reader
                    // running Prism acquires a synthesiser, and the only way to
                    // get nothing is a missing prism.dll, in which case the
                    // backend we just released had nothing either.
                    try { old?.Dispose(); } catch { /* best effort */ }

                    _backend = Speech.ScreenReaderFactory.Create();
                    _available = _backend.HasSpeech;
                    _screenReaderName = _backend.DetectedReader;
                    if (_backend is Speech.PrismScreenReader prism)
                        prism.ChannelChanged += OnChannelChanged;

                    speaks = _available;
                    tier = Tier;
                }

                // 4. And again, so the announcement below is the first thing
                // the new reader is asked to say rather than the tail of
                // whatever the swap itself queued.
                try { _arbiter.DiscardAll(); } catch { /* best effort */ }

                _watch.NoteBound(_screenReaderName, tier == Speech.SpeechTier.ScreenReader);

                if (OutputChannelRecorder.RecordEnabled)
                {
                    OutputChannelRecorder.RecordSpeechBackend(
                        _backend?.BackendName ?? "none", _screenReaderName, tier.ToString(),
                        speaks, _backend?.HasBraille == true);
                }

                Tracing.TraceLine(
                    $"Speech watchdog: re-bound from '{previous}' to "
                    + $"'{_screenReaderName ?? "none detected"}', tier={tier}, speech={speaks}, "
                    + $"braille={_backend?.HasBraille == true}.",
                    speaks ? TraceLevel.Info : TraceLevel.Error);

                // 5. Say so. Spoken by the NEW reader, in the operator's own
                // voice, which is most of the message: until this instant they
                // were being answered by a reader that had gone, with nothing
                // anywhere saying why. It also makes the fault self-reporting —
                // next time, silence where this sentence belongs says the
                // rebind did not happen.
                if (speaks && tier == Speech.SpeechTier.ScreenReader)
                {
                    string name = string.IsNullOrEmpty(_screenReaderName)
                        ? Lexicon.Get("connect.session.screen_reader_unnamed")
                        : _screenReaderName!;
                    Speak(Lexicon.Get("connect.session.speech_channel_changed", ("name", name)),
                        Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical);
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLine(
                    $"Speech watchdog: re-bind from '{previous}' threw - {ex.Message}. "
                    + "Speech may be bound to a reader that has gone.",
                    TraceLevel.Error);
            }
            finally
            {
                System.Threading.Interlocked.Exchange(ref _rebinding, 0);
            }
        }

        /// <summary>
        /// Push a line to a connected braille display WITHOUT speaking it.
        ///
        /// Used by the radio status line and the panadapter readout, both of
        /// which update far too often to be spoken — braille is a surface that
        /// gets overwritten, so a display can carry a live value that speech
        /// never could.
        ///
        /// Two callers used to reach past this class and drive the backend
        /// directly, which would have left them on the old one after everything
        /// else moved. Deliberately NOT verbosity-gated:
        /// braille is a passive surface the operator reads when they choose,
        /// not an interruption, so the speech verbosity setting has no bearing.
        /// </summary>
        public static void Braille(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            try
            {
                if (!_initialized) Initialize();
                Speech.SpeechDelivery delivery;
                lock (_backendLock)
                {
                    delivery = _backend?.Braille(message) ?? Speech.SpeechDelivery.NotAttempted;
                }
                // #277 reaches braille too, and this is the only instrument
                // braille has: a display that stops receiving is invisible to
                // every other check we own, which is part of why the braille
                // half of #280 is hard to reason about. NotAttempted (no
                // display on this machine) stays silent - it is not a fault.
                if (delivery.Refused)
                {
                    Tracing.TraceLine(
                        $"ScreenReaderOutput: braille NOT written - {delivery.Failure}: '{message}'",
                        TraceLevel.Warning);
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLine($"ScreenReaderOutput: Error writing braille - {ex.Message}", TraceLevel.Warning);
            }
        }

        // ── CW Morse notifications (Sprint 25 Phase 15) ──
        // Delegates wired by MainWindow to MorseNotifier. FlexBase calls these
        // without taking a dependency on JJFlexWpf.

        /// <summary>Play the AS prosign (wait / connection in progress).</summary>
        public static Func<Task>? PlayCwAS { get; set; }

        /// <summary>Play the BT prosign (break / connected).</summary>
        public static Func<Task>? PlayCwBT { get; set; }

        /// <summary>Play the SK prosign (end of contact / app closing).</summary>
        public static Func<Task>? PlayCwSK { get; set; }

        /// <summary>
        /// How many milliseconds to allow <see cref="PlayCwSK"/> before giving
        /// up on it, for the current farewell at the current keying speed.
        /// Null until the CW side is wired, and then the waiters fall back to
        /// <see cref="FlexBase.SkFarewellFallbackMs"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// #143. Both waiters used a flat 5000 ms, and it cut the farewell at
        /// two speed bands. The farewell's length depends on the keying speed
        /// AND on a string that more than doubles at 25 WPM, so no single
        /// constant can be right across the 10-to-60 range the speed setting
        /// allows.
        /// </para>
        /// <para>
        /// <b>It is a delegate for the same reason <see cref="PlayCwSK"/> is:
        /// Radios sits below JJFlexWpf</b>, so this assembly cannot ask the
        /// Morse notifier anything directly. The value is computed on the
        /// other side, where the text, the speed and the audio device's
        /// latency are all visible at once, and comes back as one number.
        /// </para>
        /// <para>
        /// Callers must still bound it — see <see cref="FlexBase.SkFarewellWaitMs"/>.
        /// A farewell must never be able to hang a disconnect.
        /// </para>
        /// </remarks>
        public static Func<int>? CwFarewellBudgetMs { get; set; }

        /// <summary>Play a mode name in CW (e.g., "USB", "CW").</summary>
        /// <remarks>
        /// Sprint 32 Track H left this in place but stopped calling it. The
        /// slice vocabulary it served was replaced (see
        /// <see cref="PlayCwText"/>), and removing a delegate that a second
        /// track might be wiring is exactly the invisible cross-track
        /// dependency this sprint is trying not to repeat. It should be retired
        /// after the merge train, not during it.
        /// </remarks>
        public static Func<string, Task>? PlayCwMode { get; set; }

        /// <summary>
        /// Play arbitrary text in CW — letters, digits and the stroke.
        ///
        /// Added Sprint 32 Track H (#58) for the slice vocabulary Noel
        /// specified: a census of "&lt;used&gt;/&lt;total&gt;" when the slice set
        /// changes, and "SL &lt;letter&gt; &lt;mode&gt;" when the operator moves
        /// to another slice or changes a mode. Both are text, not modes, which
        /// is why <see cref="PlayCwMode"/> could not carry them honestly.
        /// </summary>
        public static Func<string, Task>? PlayCwText { get; set; }

        /// <summary>
        /// The connected radio's CW sidetone pitch in hertz, or null when there
        /// is no radio to have one (#146).
        ///
        /// Pushed from FlexBase on the radio's CWPitch property change and on
        /// every connect and disconnect, and consumed by MainWindow, which
        /// hands it to the notifier. Same inversion as the Play delegates: the
        /// radio layer sits below JJFlexWpf and announces the fact rather than
        /// knowing who wants it.
        ///
        /// Null is a NORMAL value, not an error. The notifier falls back to the
        /// operator's configured tone and says nothing about it.
        /// </summary>
        public static Action<int?>? RadioCwPitchChanged { get; set; }

        /// <summary>
        /// Drop whatever CW is currently keying and flush anything queued
        /// behind it. Wired to <c>MorseNotifier.Cancel</c> by MainWindow, for
        /// the same reason as the Play delegates: FlexBase and this class sit
        /// below JJFlexWpf and cannot see it.
        ///
        /// It reaches the CW output ONLY. A continuous earcon — ATU progress is
        /// the live example — is a separate input on the alert mixer and is not
        /// touched. That was worth checking rather than assuming, because the
        /// two share an audio channel and Noel confirmed on 2026-08-20 that
        /// CW-over-ATU-tone is a combination that really happens.
        /// </summary>
        public static Action? CancelCw { get; set; }

        /// <summary>
        /// #182, Noel's ruling: CW notifications CLOSE, they do not queue.
        /// Invoked by <see cref="SendCwText"/> immediately before each new
        /// message so the new one supersedes whatever is pending: unprotected
        /// queued sequences are dropped and the in-flight one yields at its
        /// next CHARACTER boundary — never mid-symbol, because a half-sent
        /// character is a different character (#88). The session prosigns and
        /// the SK farewell are exempt (a short, named list) and play out.
        ///
        /// Wired to <c>MorseNotifier.CloseForNewMessage</c> by MainWindow —
        /// the same inversion as every delegate here: this assembly sits
        /// below JJFlexWpf and announces intent rather than seeing the
        /// notifier. Distinct from <see cref="CancelCw"/> on purpose: that is
        /// the operator's own interrupt and cuts immediately, mid-character,
        /// farewell included.
        /// </summary>
        public static Action? SupersedePendingCw { get; set; }

        // ══ Recent CW history (#153, Sprint 33 Track F) ══
        //
        // The speech repeat above walks the last ten things SPOKEN. This walks
        // the last ten things SENT AS CW, and they are deliberately separate
        // rings rather than one: an operator running with speech off and CW
        // notifications on has a CW history and no speech history, and merging
        // them would mean pressing repeat to hear a message that was never
        // rendered in the mode they are listening in.
        //
        // WHAT GOES IN: text messages only — the slice census ("3/4") and the
        // slice vocabulary ("SL A USB"). Noel's ruling, 2026-08-20.
        //
        // WHAT STAYS OUT: the AS / BT / SK prosigns. They are punctuation —
        // wait, connected, closing — and re-sending "closing" out of context
        // tells an operator nothing they can act on, while filling the ring
        // with entries that push real information off the end.

        /// <summary>How many past CW messages are kept.</summary>
        private const int CwHistoryDepth = 10;

        /// <summary>
        /// How long after CW playback FINISHES a second press still means "step
        /// further back" rather than "start again at the newest".
        ///
        /// Note the word FINISHES, and note that this is the same 6000 ms the
        /// speech walk uses while meaning something quite different by it. The
        /// speech window is measured from the press, which is fine because
        /// speech is fast. Measured the same way, CW would be broken for
        /// exactly the operators most likely to want this: at 20 WPM "SL A USB"
        /// runs about 4.4 seconds, and at the 10 WPM floor the app allows it
        /// runs about 8.9 — past the window before the message has even
        /// finished playing. The operator would press twice and hear the newest
        /// message again, and the walk would look broken.
        ///
        /// Deriving the window from SpeedWpm would also have worked and was
        /// rejected: it computes an answer the audio path can simply be asked
        /// for. The Play delegate's Task already resolves when the sequence has
        /// drained through the device, so the end of playback is an OBSERVED
        /// instant, and observed beats computed every time — the same argument
        /// EarconCwOutput.WaitForDrain makes at length about why a computed
        /// duration cut the exit farewell short.
        /// </summary>
        private const int CwHistoryWalkResetMs = 6000;

        private static readonly List<string> _cwHistory = new List<string>(CwHistoryDepth);
        private static readonly object _cwHistoryLock = new object();
        private static int _cwHistoryCursor = -1;
        private static DateTime _cwWalkEndedAt = DateTime.MinValue;
        private static bool _cwWalkPlaying;

        /// <summary>
        /// Which replay is current. A press that interrupts an in-flight replay
        /// leaves the old one's continuation still to run, and without this it
        /// would land after the new replay started and clear the "still
        /// playing" flag underneath it — turning the very next press into a
        /// restart. Cheap to fix, invisible to test for.
        /// </summary>
        private static long _cwWalkGeneration;

        /// <summary>
        /// The last CW text actually transmitted, for the trigger rule below.
        /// Guarded by <see cref="_cwHistoryLock"/>. Distinct from the history
        /// ring: the ring answers "what did that say?" and survives dedup
        /// collapsing; this answers "is this send news?".
        /// </summary>
        private static string? _lastCwSent;

        /// <summary>
        /// Forget what was last sent, so the next message keys even when its
        /// text happens to match. Called on disconnect: a new session
        /// deserves its opening census even when the numbers match last
        /// session's.
        /// </summary>
        public static void ResetCwLastSent()
        {
            lock (_cwHistoryLock) { _lastCwSent = null; }
        }

        /// <summary>
        /// Send text as CW and remember it.
        ///
        /// This is the single point where CW text reaches the notifier, which is
        /// why the history is recorded here rather than at the callers: a future
        /// caller gets into the walk by using this method, and cannot forget to.
        /// Prosign playback deliberately does not come through here.
        ///
        /// Two rules from Noel, 2026-08-27, both enforced here so no caller
        /// can forget them:
        ///
        /// THE TRIGGER RULE (#161): CW is driven by message changes or slice
        /// changes, and the test is a comparison against WHAT WAS LAST SENT,
        /// not a list of events that fire — those look identical until
        /// something fires twice. A send whose text equals the last
        /// transmission is not news and is dropped, with a trace line. (The
        /// slice is embedded in the text — "SL A USB" — so text equality IS
        /// state equality.) This supersedes the older status-ping reading
        /// under which an identical census re-keyed.
        ///
        /// CLOSE, DO NOT QUEUE (#182): a message that does send supersedes
        /// whatever is pending, via <see cref="SupersedePendingCw"/>, so
        /// arrowing across four slices sends the fourth, not four.
        /// </summary>
        /// <returns>A Task that resolves when the CW has finished playing, or
        /// immediately when nothing was sent.</returns>
        public static Task SendCwText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return Task.CompletedTask;
            var play = PlayCwText;
            if (play == null) return Task.CompletedTask;

            lock (_cwHistoryLock)
            {
                if (string.Equals(_lastCwSent, text, StringComparison.Ordinal))
                {
                    Tracing.TraceLine(
                        $"ScreenReaderOutput.SendCwText: suppressed unchanged CW \"{text}\" (trigger rule: neither message nor slice changed)",
                        TraceLevel.Info);
                    return Task.CompletedTask;
                }
                _lastCwSent = text;
            }

            try { SupersedePendingCw?.Invoke(); }
            catch (Exception ex)
            {
                Tracing.TraceLine($"ScreenReaderOutput: CW supersede before send failed - {ex.Message}",
                    TraceLevel.Warning);
            }

            RememberCw(text);
            return play(text);
        }

        private static void RememberCw(string message)
        {
            lock (_cwHistoryLock)
            {
                // The census fires on every slice-set change and often repeats
                // the same fraction. Sending it again is right — it is a status
                // ping — but storing it again would push something useful off
                // the end of a ten-deep ring to say nothing new.
                if (_cwHistory.Count > 0 &&
                    string.Equals(_cwHistory[0], message, StringComparison.Ordinal))
                    return;

                _cwHistory.Insert(0, message);
                if (_cwHistory.Count > CwHistoryDepth) _cwHistory.RemoveAt(_cwHistory.Count - 1);

                // Anything newly sent makes a walk in progress stale.
                _cwHistoryCursor = -1;
            }
        }

        /// <summary>The recent CW messages, newest first. A snapshot.</summary>
        public static IReadOnlyList<string> RecentCwMessages
        {
            get { lock (_cwHistoryLock) { return _cwHistory.ToArray(); } }
        }

        /// <summary>
        /// Re-send the next message back through the CW history.
        ///
        /// First press after a pause sends the most recent; pressing again
        /// before the reset window expires steps further back; running off the
        /// oldest wraps to the newest — the same shape as the speech walk, so
        /// an operator who knows one knows the other.
        ///
        /// The in-flight sequence is cancelled first, exactly as the speech
        /// repeat emits with interrupt. Without it, walking back would queue
        /// rather than interrupt, and a second press would mean waiting out the
        /// first message before hearing the second — which at 10 WPM is most of
        /// ten seconds and reads as the key having done nothing.
        /// </summary>
        /// <returns>False when nothing has been sent as CW yet.</returns>
        public static bool RepeatRecentCw()
        {
            if (PlayCwText == null) return false;

            string message;
            lock (_cwHistoryLock)
            {
                if (_cwHistory.Count == 0) return false;

                // A replay that is still playing is not stale by definition —
                // no time has elapsed since it ended, because it has not.
                bool stale = !_cwWalkPlaying &&
                    (DateTime.UtcNow - _cwWalkEndedAt).TotalMilliseconds > CwHistoryWalkResetMs;

                if (stale || _cwHistoryCursor < 0) _cwHistoryCursor = 0;
                else _cwHistoryCursor = (_cwHistoryCursor + 1) % _cwHistory.Count;

                message = _cwHistory[_cwHistoryCursor];
                _cwWalkPlaying = true;
            }

            try { CancelCw?.Invoke(); }
            catch (Exception ex)
            {
                Tracing.TraceLine($"ScreenReaderOutput: CW cancel before repeat failed - {ex.Message}",
                    TraceLevel.Warning);
            }

            _ = ReplayCw(message);
            return true;
        }

        /// <summary>
        /// Play one history entry and stamp when it finished.
        ///
        /// It calls the delegate directly rather than <see cref="SendCwText"/>,
        /// which is what keeps a replay out of the history it is reading from —
        /// no re-entrancy flag needed, because the recording lives in the other
        /// method rather than in the play path.
        /// </summary>
        private static async Task ReplayCw(string message)
        {
            long gen = System.Threading.Interlocked.Increment(ref _cwWalkGeneration);
            try
            {
                var play = PlayCwText;
                if (play != null) await play(message).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { /* interrupted by the next press */ }
            catch (Exception ex)
            {
                Tracing.TraceLine($"ScreenReaderOutput: CW repeat playback failed - {ex.Message}",
                    TraceLevel.Warning);
            }
            finally
            {
                // Only the newest replay owns the clock. An older one finishing
                // late must not tell the walk that the current message ended.
                // Under the same lock the walk reads them, so a press landing
                // at this instant sees one consistent pair rather than a
                // half-updated one.
                lock (_cwHistoryLock)
                {
                    if (System.Threading.Interlocked.Read(ref _cwWalkGeneration) == gen)
                    {
                        _cwWalkEndedAt = DateTime.UtcNow;
                        _cwWalkPlaying = false;
                    }
                }
            }
        }

        /// <summary>Whether CW notifications are currently enabled.</summary>
        public static bool CwNotificationsEnabled { get; set; }

        /// <summary>Whether CW mode announcements are enabled (when speech is off).</summary>
        public static bool CwModeAnnounceEnabled { get; set; }

        /// <summary>
        /// Whether connection progress speech and counting earcons fire while
        /// the connecting modal is up. Default true. Critical-level events
        /// (errors, "cancelled", "timed out") always speak regardless.
        /// Mirrors CwNotificationsEnabled — loaded from AudioOutputConfig at
        /// MainWindow construction so the connecting modal sees the flag the
        /// first time it's shown (auto-connect on startup).
        /// </summary>
        public static bool SpeakConnectionProgressEnabled { get; set; } = true;

        /// <summary>
        /// Set true after PlayCwSK has been invoked once for the current session
        /// (typically by FlexBase.Disconnect on user disconnect). The shutdown
        /// handler in ApplicationEvents checks this and skips its own SK so the
        /// 73 prosign doesn't fire twice on app exit while connected.
        /// Cleared by app startup (default false).
        /// </summary>
        public static bool SkAlreadyPlayedThisSession { get; set; } = false;

        // ── MultiFlex client notifications (Sprint 25 Phase 19) ──

        /// <summary>Play ascending chirp for client connected.</summary>
        public static Action? PlayClientConnectedEarcon { get; set; }

        /// <summary>Play descending chirp for client disconnected.</summary>
        public static Action? PlayClientDisconnectedEarcon { get; set; }

        // ── Warning alarm (Sprint 31, #111) ──

        /// <summary>
        /// Play the warning alarm — the long harmonic 800 Hz tone that precedes
        /// a spoken warning the operator did not ask for.
        ///
        /// An Action rather than a direct call because Radios sits below
        /// JJFlexWpf in the project graph and cannot see EarconPlayer. Assigned
        /// once at startup in MainWindow, next to the MultiFlex client earcons
        /// that use the same inversion. Null-safe: unassigned means silence,
        /// never a crash, which matters because the caller is on a connect path.
        /// </summary>
        public static Action? PlayWarningAlarmEarcon { get; set; }
    }
}
