#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using JJTrace;
using Radios.Speech;

namespace Radios
{
    /// <summary>
    /// What kind of fact a connect produced. The numeric order is the order
    /// the composed statement speaks them in: hazards on the radio first
    /// (profiles, then the mic profile — both decide whether the operator
    /// can be heard on the air), then the audio path into this computer,
    /// then instrumentation. The order is fixed here so two facts arriving
    /// in a different order on a slow radio still read the same way.
    /// </summary>
    public enum ConnectFactKind
    {
        /// <summary>What was done about the profiles on the radio.</summary>
        ProfileStewardship = 0,
        /// <summary>The radio's mic-profile selection: repaired, or empty and warned about.</summary>
        MicProfileOnRadio = 1,
        /// <summary>A system-wide key was left to the program that already has it.</summary>
        SystemWideKeyLeft = 5,
        /// <summary>What the per-radio PC audio policy did.</summary>
        PcAudio = 2,
        /// <summary>Instrumentation running that the operator cannot see.</summary>
        RunningInstrumentation = 3,
        /// <summary>A saved settings file was damaged at start; what is in use instead.</summary>
        DamagedSettingsFile = 4,
    }

    /// <summary>
    /// One thing a connect emitter has to say. Carries BOTH forms: the
    /// sentence the emitter would have spoken on its own (which is what the
    /// reference shows, and what is spoken when no connect is in flight),
    /// and the clause it contributes to the composed connect statement —
    /// null when the fact is a courtesy the operator can look up rather
    /// than something that changes what they do next.
    /// </summary>
    public sealed class ConnectFact
    {
        public ConnectFactKind Kind { get; }

        /// <summary>The full sentence — the reference text, and the late form.</summary>
        public string Full { get; }

        /// <summary>
        /// The clause for the composed statement. Null means "not
        /// volunteered at connect": recorded in the reference, never spoken
        /// in the connect burst.
        /// </summary>
        public string? Brief { get; }

        /// <summary>Verbosity gate, exactly as the emitter declared it.</summary>
        public VerbosityLevel Level { get; }

        /// <summary>The <see cref="SpeechSubject"/> the emitter declared.</summary>
        public string Subject { get; }

        /// <summary>The warning alarm earcon precedes this fact when it is spoken.</summary>
        public bool Alarm { get; }

        /// <summary>
        /// Set for a fact that belongs to the program and not to the radio
        /// (#1578): a radio that goes away, or another one chosen, does not
        /// clear it, and it waits until it has been said once. Asked just
        /// before it is said for the sentence as it stands then; null when
        /// there is nothing to say any more. Never set for anything about a
        /// radio.
        /// </summary>
        public Func<string?>? OfTheProgram { get; init; }

        /// <summary>
        /// Where the fact came from, so the speech trace keeps naming the
        /// emitter rather than this file. A drop line reading
        /// "ConnectBriefing.cs" for every connect fact would throw away the
        /// one thing the trace is for.
        /// </summary>
        public string OriginFile { get; }
        public int OriginLine { get; }
        public string OriginMember { get; }

        public ConnectFact(
            ConnectFactKind kind,
            string full,
            string? brief,
            VerbosityLevel level,
            string subject,
            bool alarm = false,
            [CallerFilePath] string originFile = "",
            [CallerLineNumber] int originLine = 0,
            [CallerMemberName] string originMember = "")
        {
            if (string.IsNullOrEmpty(full)) throw new ArgumentException("A connect fact needs its full sentence.", nameof(full));
            if (string.IsNullOrEmpty(subject)) throw new ArgumentException("A connect fact needs a SpeechSubject.", nameof(subject));
            Kind = kind;
            Full = full;
            Brief = brief;
            Level = level;
            Subject = subject;
            Alarm = alarm;
            OriginFile = originFile;
            OriginLine = originLine;
            OriginMember = originMember;
        }
    }

    /// <summary>One thing the briefing hands to the speech channel.</summary>
    public readonly record struct BriefingUtterance(
        string Text,
        VerbosityLevel Level,
        string Subject,
        string OriginFile,
        int OriginLine,
        string OriginMember);

    /// <summary>
    /// The thing that composes the connect narration (#510, #511).
    ///
    /// <para><b>The measurement this exists to answer.</b> On 2026-09-02, at
    /// the radio, one connect emitted seven announcements — 711 characters —
    /// between ticks 135096 and 140099, five seconds. At the arbiter's own 80
    /// ms per character that is 56.9 seconds of speech handed to a channel
    /// that had five: an 11.4-to-1 overcommit. Seven emitters each behaved as
    /// though it was the only one talking; none knew the others existed, and
    /// nothing composed them. The queue could not drain, and every leader
    /// command afterwards salvaged and re-spoke the survivors — five of them
    /// on the first press, four again on the second.</para>
    ///
    /// <para><b>What composes.</b> During a connect the emitters hand their
    /// FACTS here instead of speaking. At the settle moment — the point the
    /// census already spoke from, 1.5 s after power-on, which is the last
    /// event of a connect — one composed statement goes out: a short lead
    /// naming the radio, then only the clauses that change what the operator
    /// does next, then (and only then) the Home arrival. Everything else
    /// stays reachable: every fact's full sentence is kept in
    /// <see cref="Reference"/>, which the Status dialog shows, and the slice
    /// census remains a keypress away. Nothing is dropped; the channel is
    /// simply not handed a minute of speech in five seconds.</para>
    ///
    /// <para><b>Why the clauses go out as separate utterances rather than one
    /// string.</b> The ledger keys supersession by subject (#503): "PC audio
    /// on" must be retired by "PC audio off", and a mic-profile verdict by the
    /// next one. Folding four subjects into one utterance would make the
    /// composed statement a lie the moment any one of its facts changed, and
    /// a salvage would re-speak the lie. So the composition is in the CONTENT
    /// and the TIMING — one moment, one order, one voice — while each clause
    /// keeps the subject its emitter declared. To the ear, queued back to
    /// back, it is one statement.</para>
    ///
    /// <para><b>Home arrives last, once it settles (#511, Noel's ruling).</b>
    /// The arrival used to speak when Home was REALISED — 250 ms after the
    /// shell was shown, which put it in the middle of the connect narration
    /// with profile talk on both sides of it, and the same reflex spoke the
    /// landing prefix at the instant a menu closed to start a discovery. A
    /// window announcing itself while the thing behind it is still assembling
    /// tells a blind operator that navigation is ready when it is not. So the
    /// arrival is HELD while a connect flow is in flight and released behind
    /// the composed statement; the landing prefix asks
    /// <see cref="InFlight"/> before speaking; and a flow that ends with no
    /// radio releases the arrival at that moment instead.</para>
    ///
    /// <para><b>No timers.</b> The flight begins at the connect door and ends
    /// at settle, at a flow that finishes without choosing a radio, or when
    /// the chosen radio goes away. Each of those is an event the application
    /// already raises; none is a delay of this class's own. A hold on the
    /// salvage train belongs to the arbiter's settle window, not here.</para>
    ///
    /// <para>An instance class with an injected sink so the composition is
    /// testable exactly, with no window and no voice.
    /// <see cref="Current"/> is the process-wide instance wired to the speech
    /// channel. Thread-safe: facts arrive from FlexBase's worker threads and
    /// the settle from the dispatcher.</para>
    /// </summary>
    public sealed class ConnectBriefing
    {
        /// <summary>The process-wide briefing, speaking through the arbiter.</summary>
        public static ConnectBriefing Current { get; } = new ConnectBriefing(
            u => ScreenReaderOutput.Speak(
                u.Text, SpeechIntent.Queue, u.Level, subject: u.Subject,
                callerFile: u.OriginFile, callerLine: u.OriginLine, callerMember: u.OriginMember),
            () => ScreenReaderOutput.PlayWarningAlarmEarcon?.Invoke(),
            (subject, by) => ScreenReaderOutput.Supersede(subject, by),
            ScreenReaderOutput.Admits);

        private readonly object _gate = new();
        private readonly Action<BriefingUtterance> _emit;
        private readonly Action _alarm;
        private readonly Action<string, string> _supersede;
        private readonly Func<VerbosityLevel, bool> _admits;

        private bool _inFlight;
        private bool _radioChosen;
        private BriefingUtterance? _heldArrival;

        /// <summary>
        /// The connect attempt whose Connecting window opened last (#1453,
        /// repair 2). See <see cref="BeginAttempt"/>. Compared by reference,
        /// never dereferenced.
        /// </summary>
        private object? _attempt;

        /// <summary>
        /// The sentence a cancelled connect hands on to the landing (#1453).
        /// See <see cref="CarryToLanding"/>.
        /// </summary>
        private CarriedEnding? _carried;

        /// <summary>A carried ending, the attempt it belongs to, and whether that attempt's window is gone.</summary>
        private sealed class CarriedEnding
        {
            public CarriedEnding(BriefingUtterance utterance, object attempt)
            {
                Utterance = utterance;
                Attempt = attempt;
            }

            public BriefingUtterance Utterance { get; }
            public object Attempt { get; }
            public bool WindowGone { get; set; }

            /// <summary>Run once the ending has been said; goes with it when it is dropped or replaced (#1550).</summary>
            public Action? Behind;

            /// <summary>Home's arrival, said in the same hearing (<see cref="HoldArrivalForReturn"/>). Null when none waits.</summary>
            public string? Arrival { get; set; }
        }

        /// <summary>Home's arrival has waited behind a cancelled connect's ending (#1550). The launch greeting is over then.</summary>
        private bool _arrivalWaited;
        private readonly List<ConnectFact> _facts = new();
        private readonly List<string> _reference = new();

        /// <summary>
        /// Every subject this briefing has ASSERTED — that is, handed to the
        /// sink — since the last invalidation. #559: a fact that has been
        /// spoken is not thereby finished with. It may be sitting unheard in
        /// the arbiter's ledger waiting for the salvage, and the salvage will
        /// re-speak it into a world where it has stopped being true.
        /// </summary>
        private readonly HashSet<string> _asserted = new(StringComparer.Ordinal);

        /// <param name="supersede">
        /// Retires a subject the briefing asserted once it stops being true.
        /// Optional so existing callers compile; a briefing without one simply
        /// cannot invalidate, which is the behaviour before #559.
        /// </param>
        /// <param name="admits">
        /// The speech channel's own verbosity gate, asked by
        /// <see cref="RequestHomeArrival"/> so it can report whether its
        /// sentence will be heard. Optional; without one every level is
        /// admitted, which is what a sink that records everything means.
        /// </param>
        public ConnectBriefing(Action<BriefingUtterance> emit, Action alarm,
            Action<string, string>? supersede = null,
            Func<VerbosityLevel, bool>? admits = null)
        {
            _emit = emit ?? throw new ArgumentNullException(nameof(emit));
            _alarm = alarm ?? throw new ArgumentNullException(nameof(alarm));
            _supersede = supersede ?? ((_, _) => { });
            _admits = admits ?? (_ => true);
        }

        /// <summary>Every subject asserted and not yet invalidated.</summary>
        internal IReadOnlyCollection<string> Asserted
        {
            get { lock (_gate) return _asserted.ToArray(); }
        }

        /// <summary>
        /// True while a connect flow owns the narration: from the door
        /// (menu command, rescue button, or the radio-events wire for
        /// auto-connect and retry legs) until the flow settles, finishes
        /// with no radio, or loses the radio it chose. Home's
        /// self-announcements consult this.
        /// </summary>
        public bool InFlight
        {
            get { lock (_gate) return _inFlight; }
        }

        /// <summary>
        /// The full sentence of every fact the last connect produced, in the
        /// order the composed statement uses, plus the full slice census when
        /// there was one. This is where a fact that stopped being spoken at
        /// connect can still be found.
        /// </summary>
        public IReadOnlyList<string> Reference
        {
            get { lock (_gate) return _reference.ToArray(); }
        }

        // ── The flow ────────────────────────────────────────────────────

        /// <summary>
        /// A connect flow has begun — the operator asked to connect, or a
        /// connect leg is starting. Idempotent; the first call wins.
        /// </summary>
        public void FlowBegan()
        {
            lock (_gate)
            {
                if (_inFlight) return;
                _inFlight = true;
                _radioChosen = false;
            }
            Tracing.TraceLine("ConnectBriefing: flow began — Home is not settled", System.Diagnostics.TraceLevel.Info);
        }

        /// <summary>
        /// A radio has been chosen and is starting (the radio-events wire).
        /// Opens the flight if no door did, and starts a fresh briefing for
        /// this radio: the previous connect's facts and reference are
        /// cleared here, not at the door, so a discovery that is cancelled
        /// leaves the last radio's reference readable.
        /// </summary>
        public void RadioChosen()
        {
            lock (_gate)
            {
                _inFlight = true;
                _radioChosen = true;
                ForgetTheRadiosFactsLocked();
                _reference.Clear();
                _reference.AddRange(_facts.Select(f => f.Full));
            }
            Tracing.TraceLine("ConnectBriefing: radio chosen — collecting facts until settle", System.Diagnostics.TraceLevel.Info);
        }

        /// <summary>
        /// The chosen radio went away before settle (teardown, a failed
        /// start, a retry leg unwiring). The flight stays open — a retry may
        /// choose again — but the facts describe a radio that is gone.
        /// </summary>
        public void RadioGone()
        {
            string[] stale;
            bool wasInFlight;
            lock (_gate)
            {
                stale = _asserted.ToArray();
                _asserted.Clear();
                wasInFlight = _inFlight;
                if (_inFlight)
                {
                    _radioChosen = false;
                    ForgetTheRadiosFactsLocked();
                }
            }

            // #559, measured at the radio 2026-09-06 on build 4.1.16.1948:
            // the connect lead was spoken TWO SECONDS AFTER the disconnect
            // announcement that made it false. (The lead's own wording lives
            // in SpeechSubject.ConnectLead and is deliberately not repeated
            // here — the dedup gate is right that a sentence wants one home,
            // and a comment quoting it is still a second place to correct.)
            //
            // Every step was individually correct. The utterance was cut by an
            // Alt+Tab; #521's completion channel correctly reported it unheard;
            // the salvage correctly decided to re-speak it. Nothing had told
            // the ledger it had stopped being TRUE — ConnectLead's contract
            // says only that "the next connect's lead replaces an unheard one",
            // and a disconnect is not a next connect.
            //
            // So the arbiter now knows what was heard AND what is still true.
            // Outside the lock: the sink speaks.
            foreach (string subject in stale)
                _supersede(subject, "the radio went away");

            Tracing.TraceLine(
                wasInFlight
                    ? "ConnectBriefing: radio gone before settle — facts discarded, "
                      + stale.Length + " asserted subject(s) retired"
                    : "ConnectBriefing: radio gone after settle — " + stale.Length
                      + " asserted subject(s) retired so the salvage cannot re-speak them",
                System.Diagnostics.TraceLevel.Info);
        }

        /// <summary>
        /// The flow finished without a radio powering on — the picker was
        /// cancelled, the connect failed, or the quiet scope's door closed.
        /// Ends the flight and releases the held Home arrival ONLY when no
        /// chosen radio is still starting: the menu door closes as soon as
        /// the Connecting window does, seconds before power-on, and that is
        /// not the end of the connect.
        /// </summary>
        public void FlowEndedWithoutRadio()
        {
            BriefingUtterance? arrival;
            lock (_gate)
            {
                if (!_inFlight) return;
                if (_radioChosen)
                {
                    Tracing.TraceLine(
                        "ConnectBriefing: flow ended without power-on but a chosen radio is still "
                        + "starting — staying in flight until settle", System.Diagnostics.TraceLevel.Info);
                    return;
                }
                _inFlight = false;
                arrival = _heldArrival;
                _heldArrival = null;
                ForgetTheRadiosFactsLocked();
            }
            Tracing.TraceLine("ConnectBriefing: flow ended with no radio — Home is settled", System.Diagnostics.TraceLevel.Info);
            if (arrival != null) EmitAsserting(arrival.Value);
            SayProgramFactsWaiting();
        }

        // ── The facts ───────────────────────────────────────────────────

        /// <summary>
        /// An emitter has something to say about this connect. In flight, it
        /// is collected and composed at settle; otherwise — no connect in
        /// flight, or the fact arrived after settle on a slow radio — it is
        /// spoken now, in full, exactly as the emitter would have spoken it,
        /// so nothing is ever lost to the composer's timing.
        /// </summary>
        public void Note(ConnectFact fact)
        {
            if (fact == null) throw new ArgumentNullException(nameof(fact));
            lock (_gate)
            {
                // A program fact also waits behind Home's arrival, held or waiting
                // for the operator to come back (#1578).
                if (_inFlight && _radioChosen || fact.OfTheProgram != null && (_inFlight || _carried != null))
                {
                    // One verdict per kind: a later verdict on the same
                    // subject replaces an earlier one, the way the ledger
                    // would have superseded it.
                    _facts.RemoveAll(f => f.Subject == fact.Subject);
                    _facts.Add(fact);
                    _reference.RemoveAll(r => r == fact.Full);
                    _reference.Add(fact.Full);
                    Tracing.TraceLine(
                        $"ConnectBriefing: collected {fact.Kind} for the composed statement"
                        + (fact.Brief == null ? " (reference only — not volunteered at connect)" : ""),
                        System.Diagnostics.TraceLevel.Info);
                    return;
                }
                _reference.RemoveAll(r => r == fact.Full);
                _reference.Add(fact.Full);
            }
            Tracing.TraceLine(
                $"ConnectBriefing: {fact.Kind} arrived with no connect in flight — spoken in full now",
                System.Diagnostics.TraceLevel.Info);
            if (fact.Alarm) _alarm();
            Say(fact, fact.Full);
        }

        /// <summary>What is known of a radio that is gone, or not yet chosen, goes. The program's own facts stay until said.</summary>
        private void ForgetTheRadiosFactsLocked() => _facts.RemoveAll(f => f.OfTheProgram == null);

        /// <summary>
        /// Home is settled: the program's facts still waiting are said, behind
        /// its arrival. Not while a cancelled connect's ending waits for the
        /// operator, who may be in another program: the landing that says it
        /// says these after it.
        /// </summary>
        private void SayProgramFactsWaiting()
        {
            ConnectFact[] waiting;
            lock (_gate)
            {
                if (_inFlight || _carried != null) return;
                waiting = _facts.Where(f => f.OfTheProgram != null).OrderBy(f => (int)f.Kind).ToArray();
                _facts.RemoveAll(f => f.OfTheProgram != null);
            }
            foreach (var fact in waiting) Say(fact, fact.Full);
        }

        private void Say(ConnectFact fact, string text)
        {
            if (SentenceNow(fact, text) is { } now) EmitAsserting(Utterance(now, fact), aboutTheRadio: fact.OfTheProgram == null);
        }

        /// <summary>
        /// The sentence as it stands now, null when there is nothing to say.
        /// The text kept for reference follows it, so it never says what is no
        /// longer so.
        /// </summary>
        private string? SentenceNow(ConnectFact fact, string text)
        {
            if (fact.OfTheProgram == null) return text;
            try
            {
                string? now = fact.OfTheProgram();
                lock (_gate)
                {
                    int kept = _reference.IndexOf(fact.Full);
                    if (kept >= 0 && now == null) _reference.RemoveAt(kept);
                    else if (kept >= 0) _reference[kept] = now!;
                }
                return now;
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("ConnectBriefing: asking for a program fact's sentence failed: " + ex.Message, System.Diagnostics.TraceLevel.Error);
                return text;
            }
        }

        // ── Home ────────────────────────────────────────────────────────

        /// <summary>
        /// Home wants to announce its arrival. Held while a flow is in
        /// flight and released last at settle (or when the flow ends with no
        /// radio); spoken at once when Home is already the settled place the
        /// operator is.
        /// </summary>
        /// <returns>
        /// True only when the sentence was handed to speech now AND its level
        /// passes the speech channel's verbosity gate, so the operator is being
        /// told where they are. False when it is held for a settle, empty, or
        /// kept back by the verbosity setting: a caller must not treat the call
        /// returning as the sentence having been said.
        /// </returns>
        public bool RequestHomeArrival(
            string text,
            VerbosityLevel level,
            [CallerFilePath] string originFile = "",
            [CallerLineNumber] int originLine = 0,
            [CallerMemberName] string originMember = "")
        {
            if (string.IsNullOrEmpty(text)) return false;
            var u = new BriefingUtterance(text, level, SpeechSubject.WhereYouAre, originFile, originLine, originMember);
            lock (_gate)
            {
                if (_inFlight)
                {
                    _heldArrival = u;
                    Tracing.TraceLine("ConnectBriefing: Home arrival held until the connect settles",
                        System.Diagnostics.TraceLevel.Info);
                    return false;
                }
            }
            bool admitted = _admits(level);
            EmitAsserting(u);
            return admitted;
        }

        // ── A sentence carried to the landing (#1453) ───────────────────

        /// <summary>
        /// A Connecting window is opening for a new connect attempt. From now
        /// on only that attempt may hand on an ending; an earlier attempt's
        /// ending that no landing said is dropped, and one already handed to
        /// speech is retired so no salvage can say it into this attempt.
        /// </summary>
        /// <remarks>
        /// <para>Codex's check of 136035d11: the slot had no attempt identity.
        /// The Connecting window runs on its own thread, so an old window's
        /// cancel could publish its ending AFTER a newer attempt had cleared
        /// the slot, and the newer attempt's landing would then say it. And an
        /// ending already said and cut was still eligible for the arbiter's
        /// salvage. Both are closed here: <see cref="CarryToLanding"/> refuses
        /// any attempt but this one, and the subject is superseded.</para>
        /// </remarks>
        public void BeginAttempt(object attempt)
        {
            if (attempt == null) throw new ArgumentNullException(nameof(attempt));
            CarriedEnding? unsaid;
            bool asserted;
            lock (_gate)
            {
                _attempt = attempt;
                unsaid = TakeCarriedLocked();
                asserted = _asserted.Remove(SpeechSubject.ConnectCancelled);
            }
            if (unsaid != null || asserted)
                RetireCarried(unsaid, "a new connect attempt began");
        }

        /// <summary>
        /// A cancelled connect's ending, handed on instead of said. The
        /// Connecting window calls this where it used to speak "Connection
        /// attempt cancelled", and nothing is said now.
        /// </summary>
        /// <returns>
        /// False, with nothing kept, when <paramref name="attempt"/> is not the
        /// current attempt (<see cref="BeginAttempt"/>), or when no attempt is
        /// current because a door or a settled connect retired it
        /// (<see cref="DropCarried"/>, <see cref="Settle"/>): its window's
        /// thread ran late, and the ending describes an attempt the operator
        /// has already left.
        /// </returns>
        /// <remarks>
        /// <para><b>Measured 2026-12-20 at 18:41, with NVDA at IO level.</b>
        /// Escape 53 ms after the startup auto-connect's Connecting window
        /// appeared: the sentence went to NVDA at 58.414; the main window's
        /// title was announced as a window at 58.667, which flushed it. Said
        /// by the closing window, the sentence is issued into the very window
        /// change that destroys it, queued or interrupting alike (see
        /// globals.PendingDisconnectLead for the same lesson the other way
        /// round).</para>
        /// <para><b>So it is said by a landing, and only by a confirmed one
        /// (repair 2).</b> It becomes sayable only when the window that
        /// carried it is gone (<see cref="ConnectingWindowGone"/>, reported
        /// from that window's own thread once its message loop has ended), and
        /// then only the shell's guarded landing takes it
        /// (<see cref="SayCarriedAtLanding"/>), after its own foreground check
        /// and focus repair. This class never says it on its own
        /// initiative.</para>
        /// <para>The newest ending of the current attempt replaces an older
        /// one still waiting.</para>
        /// </remarks>
        public bool CarryToLanding(
            object attempt,
            string text,
            VerbosityLevel level,
            string subject,
            [CallerFilePath] string originFile = "",
            [CallerLineNumber] int originLine = 0,
            [CallerMemberName] string originMember = "")
        {
            if (attempt == null) throw new ArgumentNullException(nameof(attempt));
            if (string.IsNullOrEmpty(text)) throw new ArgumentException("A carried sentence needs its text.", nameof(text));
            if (string.IsNullOrEmpty(subject)) throw new ArgumentException("A carried sentence needs a SpeechSubject.", nameof(subject));
            bool current, replaced = false;
            lock (_gate)
            {
                current = ReferenceEquals(attempt, _attempt);
                if (current)
                {
                    replaced = _carried != null;
                    _carried = new CarriedEnding(
                        new BriefingUtterance(text, level, subject, originFile, originLine, originMember), attempt);
                }
            }
            Tracing.TraceLine(
                current
                    ? $"ConnectBriefing: carrying '{text}' to the landing, said once its window is gone and Home has landed"
                      + (replaced ? " (replacing an earlier one never said)" : "")
                    : $"ConnectBriefing: not carrying '{text}' - its connect attempt is no longer the current one",
                current ? System.Diagnostics.TraceLevel.Info : System.Diagnostics.TraceLevel.Warning);
            return current;
        }

        /// <summary>
        /// The Connecting window of <paramref name="attempt"/> is gone: its
        /// thread's message loop has ended, which happens only after the
        /// window was destroyed and the foreground passed on. A carried ending
        /// of that attempt becomes sayable, and <see cref="CarriedLandable"/>
        /// is raised. Any thread; a call with nothing carried does nothing.
        /// </summary>
        public void ConnectingWindowGone(object attempt)
        {
            if (attempt == null) return;
            string? text = null;
            lock (_gate)
            {
                if (_carried != null && !_carried.WindowGone && ReferenceEquals(_carried.Attempt, attempt))
                {
                    _carried.WindowGone = true;
                    text = _carried.Utterance.Text;
                }
            }
            if (text == null) return;
            Tracing.TraceLine($"ConnectBriefing: the Connecting window that carried '{text}' is gone; Home's landing may say it now",
                System.Diagnostics.TraceLevel.Info);
            var landable = CarriedLandable;
            if (landable == null) return;
            foreach (Action listener in landable.GetInvocationList())
                try { listener(); }
                catch (Exception ex) { Tracing.TraceLine("ConnectBriefing: a CarriedLandable listener threw: " + ex.Message, System.Diagnostics.TraceLevel.Error); }
        }

        /// <summary>
        /// Raised, outside the lock and on the Connecting window's thread,
        /// when a carried ending becomes sayable. The shell posts its guarded
        /// landing from here; nothing is said by raising it.
        /// </summary>
        public event Action? CarriedLandable;

        /// <summary>Where a carried ending stands.</summary>
        public enum CarriedEndingState
        {
            /// <summary>Nothing is carried.</summary>
            None,
            /// <summary>Carried, and the Connecting window that carried it has not yet been reported gone.</summary>
            WindowStillUp,
            /// <summary>Carried, its window gone: the guarded landing may say it.</summary>
            Sayable,
        }

        /// <summary>Where a carried ending stands.</summary>
        public CarriedEndingState CarriedState
        {
            get
            {
                lock (_gate)
                    return _carried == null ? CarriedEndingState.None
                        : _carried.WindowGone ? CarriedEndingState.Sayable
                        : CarriedEndingState.WindowStillUp;
            }
        }

        /// <summary>
        /// Home's arrival joins the cancelled connect's ending still waiting
        /// for the operator to come back, so the return is one hearing: how
        /// the connect ended, then where they are (#1550). The caller has
        /// found another program in front. Asked twice, the newer arrival is
        /// kept. It is said at the ending's own level, speech set to Off
        /// included: on its own the cancelled connect would not say where they are.
        /// </summary>
        /// <param name="behind">Run when the two have been said, for what belongs
        /// behind Home's arrival; never, when this ending is dropped instead.</param>
        /// <returns>False, with nothing kept, when no ending is waiting: the
        /// caller then says the arrival itself.</returns>
        public bool HoldArrivalForReturn(string arrival, Action? behind = null)
        {
            lock (_gate)
            {
                if (_carried == null) return false;
                _carried.Arrival = arrival;
                _carried.Behind = behind ?? _carried.Behind;
                _arrivalWaited = true;
            }
            Tracing.TraceLine("ConnectBriefing: another program is in front - Home's arrival waits, joined to the cancelled connect's sentence",
                System.Diagnostics.TraceLevel.Info);
            return true;
        }

        /// <summary>
        /// The welcome can arrive before the cancellation. Move that hold to
        /// the same ending as a later welcome before the flow releases it.
        /// </summary>
        public void HoldPendingArrivalForReturn(Action behind)
        {
            lock (_gate)
            {
                if (_heldArrival is { } arrival && HoldArrivalForReturn(arrival.Text, behind))
                    _heldArrival = null;
            }
        }

        /// <summary>
        /// Whether a launch greeting that was cut may still be said again:
        /// not while a cancelled connect's ending waits with another program
        /// in front, and not once Home's arrival has waited with it (#1550).
        /// </summary>
        /// <param name="inFront">Whether a window of ours holds the foreground.</param>
        internal bool GreetingStillWanted(Func<bool> inFront)
        {
            bool carrying;
            lock (_gate)
            {
                if (_arrivalWaited) return false;
                carrying = _carried != null;
            }
            return !carrying || inFront();
        }

        /// <summary>
        /// The shell's landing says the carried ending now. Only when its
        /// window is gone; once: true only when this call said it. The caller
        /// is the guarded landing, which has already checked the foreground
        /// and repaired focus.
        /// </summary>
        /// <param name="by">Who said it, for the trace.</param>
        public bool SayCarriedAtLanding(string by)
        {
            CarriedEnding? carried = null;
            lock (_gate)
            {
                if (_carried != null && _carried.WindowGone) carried = TakeCarriedLocked();
            }
            if (carried == null) return false;
            var said = carried.Utterance;
            if (carried.Arrival != null) said = said with { Text = $"{said.Text}. {carried.Arrival}." };
            Tracing.TraceLine($"ConnectBriefing: saying the carried '{said.Text}' {by}",
                System.Diagnostics.TraceLevel.Info);
            EmitAsserting(said);
            SayProgramFactsWaiting();
            carried.Behind?.Invoke();
            return true;
        }

        /// <summary>
        /// A carried ending dropped, said or not: a new connect flow has begun
        /// at its door, so the ending it describes is history. One not yet
        /// said is dropped; one already said is retired from the arbiter. The
        /// current attempt is retired with it, so a late cancel published by an
        /// earlier attempt's window after this is refused.
        /// </summary>
        /// <remarks>
        /// <b>Repair 3 (Codex's recheck of 6b6098303).</b> This dropped the
        /// ending but kept the attempt, so the same attempt's window, publishing
        /// late, was accepted after the door. Retiring the attempt here closes
        /// that: nothing is current until the next window begins its own.
        /// </remarks>
        public void DropCarried(string why)
        {
            CarriedEnding? unsaid;
            bool asserted;
            lock (_gate)
            {
                _attempt = null;
                unsaid = TakeCarriedLocked();
                asserted = _asserted.Remove(SpeechSubject.ConnectCancelled);
            }
            if (unsaid != null || asserted) RetireCarried(unsaid, why);
        }

        /// <summary>For tests: a sentence is waiting for the landing.</summary>
        internal bool IsCarrying
        {
            get { lock (_gate) return _carried != null; }
        }

        /// <summary>
        /// The one place a carried ending stops existing, whoever ends it: said
        /// (<see cref="SayCarriedAtLanding"/>), dropped at a door
        /// (<see cref="DropCarried"/>), replaced by a new attempt
        /// (<see cref="BeginAttempt"/>) or outlived by a settled connect
        /// (<see cref="Settle"/>). <see cref="CarriedEnded"/> is raised from
        /// here, so a route added later cannot forget to (#1453, repair 6).
        /// </summary>
        private CarriedEnding? TakeCarriedLocked()
        {
            var carried = _carried;
            _carried = null;
            if (carried != null) RaiseCarriedEndedLocked();
            return carried;
        }

        /// <summary>
        /// Raised when a carried ending stops existing, by any route: said,
        /// dropped, replaced or outlived (#1453, repair 6). The shell's
        /// foreground watch stops here, with no foreground change needed.
        /// </summary>
        /// <remarks>
        /// <b>Raised on the ending thread while the briefing's lock is held</b>,
        /// so that no route can clear the ending without raising it. The lock is
        /// re-entrant, so a listener may read <see cref="CarriedState"/> on the
        /// same thread; a listener must not block on another thread, and one
        /// that needs its own thread posts there.
        /// </remarks>
        public event Action? CarriedEnded;

        private void RaiseCarriedEndedLocked()
        {
            var ended = CarriedEnded;
            if (ended == null) return;
            foreach (Action listener in ended.GetInvocationList())
                try { listener(); }
                catch (Exception ex) { Tracing.TraceLine("ConnectBriefing: a CarriedEnded listener threw: " + ex.Message, System.Diagnostics.TraceLevel.Error); }
        }

        /// <summary>
        /// Outside the lock. Traces an ending that was never said, and
        /// supersedes the cancel subject, so an ending already handed to speech
        /// and still owed is neither salvaged nor said later.
        /// </summary>
        private void RetireCarried(CarriedEnding? unsaid, string why)
        {
            if (unsaid != null)
                Tracing.TraceLine($"ConnectBriefing: dropped the carried '{unsaid.Utterance.Text}', never said - {why}",
                    System.Diagnostics.TraceLevel.Warning);
            _supersede(SpeechSubject.ConnectCancelled, why);
            if (unsaid != null && unsaid.Utterance.Subject != SpeechSubject.ConnectCancelled)
                _supersede(unsaid.Utterance.Subject, why);
        }

        // ── Settle ──────────────────────────────────────────────────────

        /// <summary>
        /// The connect has settled: speak the composed statement, then the
        /// held Home arrival, and end the flight.
        /// </summary>
        /// <param name="lead">
        /// The one sentence naming the radio — "Connected to FLEX-8600,
        /// SmartLink, 4 slices." Spoken first, Critical, subject
        /// <see cref="SpeechSubject.ConnectLead"/>.
        /// </param>
        /// <param name="censusFull">
        /// The full slice census the lead stands in for, kept in the
        /// reference so the capability moved rather than vanished. Null when
        /// no slice had arrived by the settle.
        /// </param>
        /// <returns>What was emitted, in order, for the trace and for tests.</returns>
        public IReadOnlyList<BriefingUtterance> Settle(
            string lead,
            string? censusFull,
            [CallerFilePath] string originFile = "",
            [CallerLineNumber] int originLine = 0,
            [CallerMemberName] string originMember = "")
        {
            if (string.IsNullOrEmpty(lead)) throw new ArgumentException("The settle needs its lead sentence.", nameof(lead));

            var emitted = new List<BriefingUtterance>();
            var ofTheProgram = new HashSet<BriefingUtterance>();
            bool alarm = false;
            BriefingUtterance? arrival;
            CarriedEnding? staleCarried;
            bool cancelledAsserted;
            lock (_gate)
            {
                emitted.Add(new BriefingUtterance(lead, VerbosityLevel.Critical, SpeechSubject.ConnectLead,
                    originFile, originLine, originMember));

                foreach (var fact in _facts.OrderBy(f => (int)f.Kind))
                {
                    if (fact.Brief == null) continue;
                    if (SentenceNow(fact, fact.Brief) is not { } sentence) continue;
                    if (fact.Alarm) alarm = true;
                    emitted.Add(Utterance(sentence, fact));
                    if (fact.OfTheProgram != null) ofTheProgram.Add(emitted[^1]);
                }

                if (censusFull != null)
                {
                    _reference.RemoveAll(r => r == censusFull);
                    _reference.Insert(0, censusFull);
                }

                arrival = _heldArrival;
                _heldArrival = null;
                _facts.Clear();
                _inFlight = false;
                _radioChosen = false;
                // A radio is connected: an earlier attempt's ending is no
                // longer true, said or not (#1453).
                staleCarried = TakeCarriedLocked();
                cancelledAsserted = _asserted.Remove(SpeechSubject.ConnectCancelled);
                _attempt = null;   // #1453 repair 3: a late cancel of any earlier attempt is refused from here
            }
            if (staleCarried != null || cancelledAsserted)
                RetireCarried(staleCarried, "a radio has connected since");

            int chars = emitted.Sum(u => u.Text.Length) + (arrival?.Text.Length ?? 0);
            Tracing.TraceLine(
                $"ConnectBriefing: settled — {emitted.Count} composed utterance(s)"
                + (arrival != null ? " then the Home arrival" : "")
                + $", {chars} characters, roughly {chars * SpeechArbiter.SalvageMsPerCharacter / 1000.0:F1} s "
                + "at 80 ms per character (a yardstick; the ledger's own estimate is the rate model). Home is settled.",
                System.Diagnostics.TraceLevel.Info);

            if (alarm) _alarm();
            foreach (var u in emitted) EmitAsserting(u, aboutTheRadio: !ofTheProgram.Contains(u));
            if (arrival != null)
            {
                EmitAsserting(arrival.Value);
                emitted.Add(arrival.Value);
            }
            return emitted;
        }

        /// <summary>
        /// Hand an utterance to the sink and remember the subject it asserted.
        /// #559: everything spoken about a connection has to be retirable when
        /// that connection ends, and the only list that cannot drift from what
        /// was actually said is one built at the moment of saying it.
        /// </summary>
        /// <param name="aboutTheRadio">False for a program fact: a radio going away does not make it untrue, so it is not retired then.</param>
        private void EmitAsserting(BriefingUtterance u, bool aboutTheRadio = true)
        {
            lock (_gate) { if (aboutTheRadio && !string.IsNullOrEmpty(u.Subject)) _asserted.Add(u.Subject); }
            _emit(u);
            var emitted = Emitted;
            if (emitted == null) return;
            foreach (Action<BriefingUtterance> listener in emitted.GetInvocationList())
                try { listener(u); }
                catch (Exception ex) { Tracing.TraceLine("ConnectBriefing: an Emitted listener threw: " + ex.Message, System.Diagnostics.TraceLevel.Error); }
        }

        /// <summary>
        /// Raised after an utterance has been handed to the speech channel,
        /// whether at the settle or at once with no connect in flight. A
        /// <see cref="Note"/> during a connect is only COLLECTED, and a radio
        /// that goes away before the settle discards it; an emitter whose fact
        /// must not be lost waits for this before it forgets the fact (#835,
        /// Codex round 1 on the 2026-10-29 round, F1). Raised outside the lock.
        /// </summary>
        public event Action<BriefingUtterance>? Emitted;

        private static BriefingUtterance Utterance(string text, ConnectFact fact)
            => new(text, fact.Level, fact.Subject, fact.OriginFile, fact.OriginLine, fact.OriginMember);
    }
}
