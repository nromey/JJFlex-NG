using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;
using JJTrace;
using Radios.Fixer;

namespace Radios.ChainChecks
{
    /// <summary>
    /// The transmit-audio boundary: supplies the Fixer Tool's last two host
    /// measurements — <c>TransmitStageSet.Hosts.RunInjectedTransmit</c>
    /// (stage 3: tones and a reference voice with the microphone bypassed) and
    /// <c>RunSpokenTransmit</c> (stage 4: the operator's own voice) — behind
    /// <see cref="FixerTransmitGate"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Shaped on <see cref="FixerTransmitBoundary"/>, and in the same
    /// namespace for the same reason: it must name <c>FlexBase</c> to do its
    /// job, and Radios.Fixer is structurally forbidden from that by a
    /// reflection test. <b>The host measures, the engine interprets</b> —
    /// every word the operator reads about these results belongs to
    /// <c>TransmitStages.Injected</c> and <c>TransmitStages.Spoken</c>; this
    /// file owns only whether the measurement may be taken and what the meters
    /// actually did.
    /// </para>
    /// <para>
    /// <b>An instance, where the transmitter boundary is static, because the
    /// two stages share evidence.</b> Stage 4's whole reason to exist is the
    /// comparison against stage 3 — the two runs differ in exactly one thing —
    /// so the injected run's meter capture is held here and read into the
    /// spoken run's detail through <see cref="TxDifferential"/>. One instance
    /// per dialog, exactly as the gate is.
    /// </para>
    /// <para>
    /// <b>Each stage keys the radio exactly once, and only through a granted
    /// <see cref="FixerTransmitGate.Decision"/>.</b> <c>radioReachable</c> and
    /// <c>rigIsKeyed</c> are read from the radio here, never taken from a
    /// caller. Key-down time is charged when the RADIO confirms transmitting,
    /// and the unkey runs in a finally, unconditionally, and is confirmed —
    /// with the injection sources disarmed in the same finally so nothing
    /// armed here can ride the operator's own next key-down.
    /// </para>
    /// <para>
    /// <b>The microphone is never on the air during stage 3.</b> The tone is
    /// armed BEFORE the key goes down, so the self-clocked injection source
    /// owns the transmit stream from the first frame; the voice recording is
    /// engaged before the tone is released, so the slot passes source to
    /// source with the microphone never taking it back mid-stage.
    /// </para>
    /// <para>
    /// <b>Never throws.</b> This runs when something is already broken. A
    /// refusal or a failure comes back as facts whose fields honestly say what
    /// was not measured — never as an exception, and never as a plausible
    /// number.
    /// </para>
    /// </remarks>
    public sealed class FixerTransmitAudioBoundary
    {
        /// <summary>
        /// Make the reference voice ready to transmit on this rig — typically
        /// by loading the shipped reference recording into
        /// <c>FlexBase.TxFilePlayer</c>. Returns empty when a recording is
        /// loaded and ready, otherwise why not, written to be read as it
        /// stands. Loading is the host's job because decoding audio files
        /// lives in the UI assembly, not here.
        /// </summary>
        public delegate string VoicePreparer(FlexBase rig);

        /// <summary>
        /// The PC-side microphone the transmit stream captures from, for the
        /// spoken stage's evidence — the same resolver stage 1 used, so the
        /// two stages name the same device the same way. Empty strings when
        /// nothing resolves.
        /// </summary>
        public delegate (string device, string hostApi) MicPathInfo();

        /// <summary>
        /// This computer's half of the transmit chain facts — the microphone
        /// Windows offers, its mute, its level, the open stream. Supplied by the
        /// host because the radio layer cannot see any of it, and because
        /// inventing a value for it would be worse than reporting it unchecked.
        /// Null leaves the walk's computer-side stages honestly unmeasured.
        /// </summary>
        public delegate IReadOnlyList<DiagnosticFact> PcChainFacts();

        /// <summary>
        /// The fallback key-up moment, in milliseconds from the start of the
        /// countdown, for a host that publishes no pacing of its own.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>The count runs UNKEYED, and those milliseconds are the operator's
        /// abort window (#236, #261).</b> A countdown after MOX would burn keyed
        /// dead air against the gate's budget, and one that promised a transmit
        /// before the radio confirmed would have the operator talking into a
        /// transmitter that may never key. So: count unkeyed, issue the key-up
        /// near the end of the count, and speak "go" only on MOX confirmation.
        /// The gap between the two is honest MOX latency.
        /// </para>
        /// <para>
        /// <b>THIS WAS A HAND-COPIED CONSTANT AND IT DRIFTED.</b> It read 300,
        /// with a remark saying "150 ms count steps, so the third tone starts at
        /// 300 ms" — and <c>EarconPlayer.CountdownStepMs</c> had been 300 ms for
        /// months, putting the third tone at 600 ms. So every keying stage
        /// raised RF during the SECOND dit and then played the rest of the
        /// warning at an operator who was already transmitting. A field trace of
        /// 2026-08-29 caught it: countdown at 152330 ms, carrier at 152645, with
        /// "Transmitting a tune carrier" spoken at 152671 on top of the count.
        /// Nothing failed, nothing conflicted, and no test could see it, because
        /// the two numbers live in assemblies that cannot see each other.
        /// </para>
        /// <para>
        /// <b>So the number is no longer stated here.</b> The host passes it in
        /// beside the countdown action, derived from the sound it is actually
        /// going to play — see <see cref="Create"/>. This constant is only what
        /// a host that supplies nothing gets, and it is deliberately LATE rather
        /// than early: waiting too long costs a moment of silence, and keying
        /// too early costs the operator the window in which they could have
        /// stopped it. Never shorten it without treating that as a safety
        /// change.
        /// </para>
        /// <para>
        /// <b>Raised from 2000 to 3000 with the countdown setting (#835, fix
        /// round 2026-10-28).</b> The countdown's length is now the operator's,
        /// 2 to 10 seconds with 5 the default, and the Fix tool follows it. At
        /// the default the rule keys 3000 ms in, so 2000 had become EARLY, the
        /// one direction this must not be. It matches the default now; a host
        /// always passes the derived value, so this is reached only by a host
        /// that reports nothing.
        /// </para>
        /// <para>
        /// <b>Kept at 3000 when the default length moved to 4 (2026-10-29).</b>
        /// At four beats the rule keys 2000 ms in, so this is now one beat LATE
        /// at the default, which is the permitted direction; shortening it is a
        /// safety change, and nothing asked for one.
        /// </para>
        /// </remarks>
        public const int DefaultCountdownKeyUpMs = 3000;

        /// <summary>
        /// The beat of silence between the countdown's last sound and the
        /// moment the operator is asked to speak. Noel, 2026-08-30: <i>"if
        /// there's 300 ms of silence to give it time, that's ok too."</i>
        /// </summary>
        public const int DefaultCountdownSettleMs = 300;

        /// <summary>
        /// How long the countdown SOUND lasts, when the host does not say.
        /// Deliberately the full transmit figure at the shipping timings, so a
        /// host that reports nothing still waits the sound out rather than
        /// talking over it. The figure at a countdown length of five seconds
        /// (#835): four counting beats and the 600 ms long tone, kept when the
        /// default moved to four seconds (3600 ms) on 2026-10-29, because too
        /// long is the safe side. It was 3700, the four-second figure, until
        /// the length became a setting.
        /// </summary>
        public const int DefaultCountdownDurationMs = 4600;

        private readonly FixerTransmitGate _gate;
        private readonly FixerTransmitBoundary.RadioSource _radio;
        private readonly VoicePreparer _prepareVoice;
        private readonly MicPathInfo _pcMicrophone;
        private readonly PcChainFacts _pcChainFacts;
        private readonly Func<bool> _stopRequested;
        private readonly Action _speakNow;
        private readonly Action _speakDone;
        private readonly Action _countdown;

        /// <summary>
        /// Whether the operator's countdown is on, read at the moment a stage
        /// is about to key (#835, fix round 1030 P2). Null reads as on.
        /// </summary>
        private readonly Func<bool> _countdownOn;

        /// <summary>
        /// Told when the radio has confirmed keying for the injected stage,
        /// only when that stage keyed without a count (#835, fix round 1030 P2).
        /// </summary>
        private readonly Action _injectedKeyedWithoutCount;

        /// <summary>Whether the last <see cref="CountdownThenReadyToKey"/> counted.</summary>
        private bool _lastCountedDown = true;

        /// <summary>
        /// When to issue the key-up, in milliseconds from the start of the
        /// countdown. Published by the host beside the sound it plays, never
        /// copied from it — see <see cref="DefaultCountdownKeyUpMs"/>.
        /// </summary>
        private readonly int _countdownKeyUpAtMs;

        /// <summary>
        /// How long the countdown SOUND lasts, in milliseconds from its start.
        /// Published by the host beside the sound it plays, never copied.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>The key-up is not the end of the countdown, and conflating them
        /// is what this exists to stop.</b> The count starts, the key-up goes
        /// out on the last dit so the radio is transmitting by the landing —
        /// and the LANDING IS STILL PLAYING for another second and a half. A
        /// stage that cues the operator the moment MOX confirms therefore says
        /// "speak now" over its own countdown, and then measures the landing as
        /// if it were the operator's voice.
        /// </para>
        /// <para>
        /// Found by the Sprint 42 integration pass. The record stage already
        /// waits the sound out — <c>MicCountdownSoundMs</c>, fixed when it was
        /// discovered to be 600 ms short and leaving the landing ringing inside
        /// the capture, which makes a quiet shack read as noisy. The transmit
        /// stages never had the equivalent wait at all.
        /// </para>
        /// </remarks>
        private readonly int _countdownDurationMs;

        /// <summary>
        /// Running since the countdown began, so the wait above is measured
        /// from the sound's own start rather than from whenever MOX happened to
        /// confirm. Null until a countdown has actually been started.
        /// </summary>
        private Stopwatch _sinceCountdown;

        /// <summary>
        /// Stage 3's meter capture, kept for stage 4's comparison. Replaced on
        /// an injected re-run; null until the injected stage has really keyed.
        /// </summary>
        private TxDifferential.TxRunSample _injectedSample;

        /// <summary>
        /// The stage ids the two stages were built for, so the question knows
        /// which stage's path check to walk. Empty until the host builds them.
        /// </summary>
        private string _injectedStageId = "";
        private string _spokenStageId = "";

        /// <summary>
        /// The operator's answer to the transmit rules question (#1307, J3), Yes or
        /// No, held for the ONE run it was given for and taken, read and cleared, as
        /// that stage's very first statement; nothing else reads it. See
        /// <see cref="AdmitNextRunPastRules"/> and <see cref="DeclineNextRunPastRules"/>.
        /// </summary>
        private HeldAnswer _rulesAnswer;

        private FixerTransmitAudioBoundary(FixerTransmitGate gate,
                                           FixerTransmitBoundary.RadioSource radio,
                                           VoicePreparer prepareVoice,
                                           MicPathInfo pcMicrophone,
                                           PcChainFacts pcChainFacts,
                                           Func<bool> stopRequested,
                                           Action speakNow,
                                           Action speakDone,
                                           Action countdown,
                                           int countdownKeyUpAtMs,
                                           int countdownDurationMs,
                                           Func<bool> countdownOn,
                                           Action injectedKeyedWithoutCount)
        {
            _countdownOn = countdownOn;
            _injectedKeyedWithoutCount = injectedKeyedWithoutCount;
            _gate = gate;
            _radio = radio;
            _prepareVoice = prepareVoice;
            _pcMicrophone = pcMicrophone;
            _pcChainFacts = pcChainFacts;
            _stopRequested = stopRequested;
            _speakNow = speakNow;
            _speakDone = speakDone;
            _countdown = countdown;
            // Never earlier than the fallback would have been on its own: a
            // host that reports nonsense must not be able to bring RF forward.
            _countdownKeyUpAtMs = countdownKeyUpAtMs > 0
                ? countdownKeyUpAtMs : DefaultCountdownKeyUpMs;

            // Same shape, same reason: a host that reports nothing or nonsense
            // waits the full figure out rather than cutting it short. Erring
            // long costs a moment of silence on a keyed but silent SSB
            // transmitter, which radiates nothing; erring short puts our own
            // sound inside the operator's measurement.
            _countdownDurationMs = countdownDurationMs > 0
                ? countdownDurationMs : DefaultCountdownDurationMs;
        }

        /// <summary>
        /// Build the boundary. Null when the gate or the radio source is
        /// missing — null is the engine's "the host wired nothing" signal, and
        /// for transmitting stages it is what stands between a half-wired host
        /// and a keyed radio. The other hooks are conveniences and may be
        /// null: a missing voice preparer leaves the voice probe honestly
        /// unavailable, missing announcements announce nothing, and a missing
        /// stop hook means the stages simply run to their own bounded ends.
        /// </summary>
        /// <param name="gate">Holds every fact that decides whether RF may go out.</param>
        /// <param name="radio">Where the live radio comes from.</param>
        /// <param name="prepareVoice">Makes the reference recording ready, or says why not.</param>
        /// <param name="pcMicrophone">Names the PC microphone for the spoken evidence.</param>
        /// <param name="stopRequested">
        /// Polled between measurements. True ends the stage early — the
        /// dialog's stage timeout reaches the boundary through this, since the
        /// host delegate signatures carry no cancellation token.
        /// </param>
        /// <param name="speakNow">
        /// Told when the radio has confirmed keying for the spoken stage and
        /// listening has begun. The host owns the words; a blind operator has
        /// no other way to know the moment to speak has arrived.
        /// </param>
        /// <param name="speakDone">
        /// Told after the spoken stage's carrier is confirmed down — only if
        /// <paramref name="speakNow"/> was told, so nobody is told to stop
        /// speaking who was never asked to start.
        /// </param>
        /// <param name="countdown">
        /// Starts the transmit countdown tones (#261) — fire-and-forget, and
        /// the count runs UNKEYED with the key-up issued at
        /// the host's published key-up moment. Both keying stages use it: on
        /// the spoken stage it counts the operator in, and on the injected
        /// stage — where the operator does nothing — it is the warning that
        /// RF is imminent, which this tool otherwise does not give (Noel,
        /// 2026-08-26).
        /// </param>
        /// <param name="countdownOn">
        /// Whether the operator's countdown is on, asked each time a stage is
        /// about to key (#835, fix round 1030 P2). Off, no countdown plays and
        /// the stage keys without a count, the way Check your audio does with
        /// the countdown off. Null, or a hook that throws, reads as on: counting
        /// is the safe side.
        /// </param>
        /// <param name="injectedKeyedWithoutCount">
        /// Told when the radio has confirmed keying for the injected stage, and
        /// only when that stage keyed without a count. The host owns the words:
        /// that it is transmitting and nothing is wanted of the operator. With
        /// the count on, the count's landing marks the key (Noel, 2026-08-26),
        /// so this is not told.
        /// </param>
        /// <param name="pcChainFacts">
        /// This computer's half of the transmit chain facts, for the walk taken
        /// while keyed (#400). Null leaves the walk's computer-side stages
        /// honestly unmeasured rather than healthy — the walk still runs, and
        /// its census says how much of the chain was actually seen.
        /// </param>
        public static FixerTransmitAudioBoundary Create(FixerTransmitGate gate,
                                                        FixerTransmitBoundary.RadioSource radio,
                                                        VoicePreparer prepareVoice = null,
                                                        MicPathInfo pcMicrophone = null,
                                                        PcChainFacts pcChainFacts = null,
                                                        Func<bool> stopRequested = null,
                                                        Action speakNow = null,
                                                        Action speakDone = null,
                                                        Action countdown = null,
                                                        int countdownKeyUpAtMs =
                                                            DefaultCountdownKeyUpMs,
                                                        int countdownDurationMs =
                                                            DefaultCountdownDurationMs,
                                                        Func<bool> countdownOn = null,
                                                        Action injectedKeyedWithoutCount = null)
        {
            if (gate == null || radio == null) return null;
            return new FixerTransmitAudioBoundary(gate, radio, prepareVoice, pcMicrophone,
                                                  pcChainFacts, stopRequested, speakNow,
                                                  speakDone, countdown, countdownKeyUpAtMs,
                                                  countdownDurationMs, countdownOn,
                                                  injectedKeyedWithoutCount);
        }

        // ================================================================
        // The transmit chain walk, taken WHILE KEYED
        // ================================================================

        /// <summary>
        /// Walk the thirteen-stage transmit chain right now, at this instant,
        /// with the radio keyed and audio in the path (#400).
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>The moment is the whole point.</b> Three stages of the walk can
        /// only be measured during a transmission — stage 2, the microphone
        /// actually capturing; stage 11, what the radio says it hears; stage 12,
        /// radio frequency out of the radio — and the Audio Workshop, which was
        /// for a long time the only place that ever ran the walk, does not key
        /// as part of running it. This is the transmit. (Its Audio Check does
        /// key, so those three stages are reachable from there too if the walk
        /// is run while it transmits; the line that used to stand here said flatly
        /// that the room could not key a radio, and that was false — #440.)
        /// </para>
        /// <para>
        /// <b>It is called from inside the keyed block on purpose, and it must
        /// stay there.</b> Moved a few lines later, past the unkey, every one of
        /// those three stages would come back "nothing to check" and the walk
        /// would be worth precisely what the Workshop's already is. It reads
        /// properties and meters and sleeps for nothing, so it costs the
        /// transmission no measurable time.
        /// </para>
        /// <para>
        /// Never throws, and never returns a walk it did not take: a failure
        /// leaves the stage reporting what its own probes found and inventing no
        /// chain answer, which is the same honesty every unwired delegate gets.
        /// </para>
        /// </remarks>
        private TransmitCheckResult WalkWhileKeyed(FlexBase rig)
        {
            try
            {
                IReadOnlyList<DiagnosticFact> pc = null;
                try { pc = _pcChainFacts?.Invoke(); }
                catch (Exception ex)
                {
                    // The computer's half failing must not cost the radio's
                    // half. The walk's census then says how much was seen.
                    Tracing.TraceLine("FixerTransmitAudioBoundary: the computer's chain facts "
                                      + "failed — " + ex.Message, TraceLevel.Warning);
                }

                TransmitCheckResult walk = TransmitChainCheck.Run(rig, pc);
                Tracing.TraceLine("FixerTransmitAudioBoundary: transmit chain walked while keyed — "
                                  + walk.Verdict, TraceLevel.Info);
                return walk;
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("FixerTransmitAudioBoundary: the transmit chain walk failed — "
                                  + ex.Message, TraceLevel.Error);
                return null;
            }
        }

        // ================================================================
        // Stage 3: injected transmit
        // ================================================================

        /// <summary>
        /// Build the host's injected-transmit measurement. Null when the stage
        /// id is missing, so the gate's once-per-stage rule always has
        /// something real to charge.
        /// </summary>
        public Func<InjectedTransmitFacts> InjectedTransmit(string stageId)
        {
            if (string.IsNullOrWhiteSpace(stageId)) return null;
            _injectedStageId = stageId;

            return () =>
            {
                // THE FIRST STATEMENT, before any early return (#1307, J3;
                // amendment A1 of repair round 5): the operator's answer, if one
                // was given for this run, is taken and cleared here and nowhere
                // else. A Yes counts only for this run, this stage and this load;
                // a No refuses this run before anything else is asked (repair
                // round 6). So a stage that ends early (stopped in its countdown,
                // refused by the gate, the path) can never leave an answer behind
                // for a later run, and every run, Run this test again included,
                // is asked afresh.
                RulesAnswer answer = TakeRulesAnswer(stageId, InjectedWhat);

                // Out here so the catch keeps what the run established: above
                // all that it keyed, which a fresh object would forget.
                var facts = new InjectedTransmitFacts();
                try
                {
                    return RunInjected(stageId, facts, answer);
                }
                catch (Exception ex)
                {
                    // The finally inside RunInjected has already unkeyed on any
                    // path that keyed. This catch only keeps a fault in the
                    // reporting from replacing the diagnosis with a crash.
                    Tracing.TraceLine("FixerTransmitAudioBoundary: injected stage failed — "
                                      + ex.Message, TraceLevel.Error);
                    facts.Detail = "The injected check failed unexpectedly: " + ex.Message;
                    return facts;
                }
                finally { AuditUnusedRulesYes(answer); }
            };
        }

        private const string InjectedWhat = "the injected transmit check";
        private const string SpokenWhat = "the spoken transmit check";

        private InjectedTransmitFacts RunInjected(string stageId, InjectedTransmitFacts facts, RulesAnswer answer)
        {
            FlexBase rig = FixerTransmitBoundary.Safely(_radio);

            // Conditioning is a fact about the software chain, not the radio's
            // transmitter — readable, and worth reading, whether or not
            // anything transmits. The explanation must not name a setting
            // without consulting it.
            facts.ConditioningActive = TxDifferentialCapture.ConditioningActive(rig);

            // Everything that may stop this stage before its countdown, in the
            // one order the transmit rules question shares (see Walk): the
            // reference, the callsign, the hold, the teardown, the gate, the
            // injection path, then the transmit rules. The operator's No to the
            // transmit rules question stops it first (repair round 6).
            Walked w = Walk(rig, stageId, spoken: false, InjectedWhat, speak: true, answer);
            if (w.StoppedAt != PreflightStep.Clear)
            {
                facts.Detail = w.Detail;
                return facts;
            }

            var results = new List<TxProbeSet.ProbeResult>(3);
            var detail = new StringBuilder();
            detail.Append("Probes injected at ")
                  .Append(TxAudioProbe.InjectLevelDb.ToString("0.#", CultureInfo.InvariantCulture))
                  .AppendLine(" dBFS, with the microphone replaced at the injection point "
                              + "for the whole transmission.");

            bool everKeyed = false;
            bool stopped = false;

            // The scope decides what to do about the mode, switches if needed,
            // and reads the transmit filter AFTER any switch — the order that
            // keeps the ladder honest. Its Dispose puts the mode back, and
            // runs after the finally below has unkeyed.
            using (TxToneLadderScope scope = TxToneLadderScope.Enter(rig))
            // Armed BEFORE the countdown, not at key-down and certainly not at
            // the gate's NoteKeyed — which fires only once the RADIO confirms,
            // up to a second and a half later, and may never fire at all. A
            // radio transmitting while reporting that it is not is exactly the
            // transmit that most needs a way out. Arming here also means Escape
            // during the count stops the check before any RF (#236).
            using (TransmitKillSwitch.Arm(rig, "the injected transmit check"))
            {
                try
                {
                    // Arm the tone BEFORE keying, so the injection source owns
                    // the transmit stream from the first frame and the
                    // operator's microphone is never on the air in this stage.
                    rig.TxToneLevelDb = TxAudioProbe.InjectLevelDb;
                    rig.TxToneFrequency = TxAudioProbe.SingleToneHz;
                    if (!rig.TxToneStart())
                    {
                        // DRAFT PROSE: the diagnostic must explain its safe refusal.
                        facts.Detail = "The test tone could not be armed with VOX active. No transmission was made.";
                        return facts;
                    }

                    // The countdown, UNKEYED (#261). The operator does nothing
                    // in this stage — the count is the warning that RF is
                    // imminent, ruled in by Noel 2026-08-26, and currently the
                    // only cue standing between an idle stage and a live
                    // transmitter. Key-up is issued on the third tone.
                    if (!CountdownThenReadyToKey())
                    {
                        facts.Detail = StoppedDuringCountdownText;
                        return facts;
                    }

                    Tracing.TraceLine("FixerTransmitAudioBoundary: keying for the injected "
                                      + "probes", TraceLevel.Info);
                    // The operator's Yes, if any, travels into the raise by hand
                    // (J3), never as the send's connection pin.
                    if (!TransmitKillSwitch.RaiseCarrier(rig, TransmitKillSwitch.Carrier.Mox,
                                                         null, answer?.Admission))
                    {
                        facts.Detail = TransmitKillSwitch.LastRaiseRefusal   // held after a reflected-power cut (#571)
                                     ?? "Nothing was transmitted, because no way to stop the "
                                      + "transmission was in place.";
                        AuditRulesYesAtTheKey(answer, "the raise refused it, so nothing was transmitted: "
                                                           + facts.Detail);
                        return facts;
                    }
                    everKeyed = WaitForMox(rig, wantKeyed: true);
                    AuditRulesYesAtTheKey(answer, everKeyed
                        ? "the key was made and the radio confirmed transmitting"
                        : "the key was asked for and the radio never reported transmitting");

                    if (!everKeyed)
                    {
                        Tracing.TraceLine("FixerTransmitAudioBoundary: the radio never "
                                          + "reported transmitting", TraceLevel.Warning);
                        facts.Detail = "The radio was asked to transmit and never reported "
                                     + "doing so, so nothing was measured.";
                        return facts;
                    }

                    // Charged when the RADIO confirms, not when the setter
                    // returned — the same rule the transmitter probe follows.
                    _gate.NoteKeyed(stageId);
                    facts.Keyed = true;
                    // PA temperature at key-down (#236): read, reported and
                    // traced, judged by nothing. Its key-up reading is taken
                    // in the finally below, before the carrier drops.
                    facts.PaTemperature = PaTemperatureSpan.Begin("the injected transmit check",
                        () => PaTemperatureSpan.ReadFrom(rig));

                    // With the countdown off, this stage would otherwise key in
                    // total silence: the count was its only cue (#835, fix round
                    // 1030 P2). So it says it is transmitting, on the radio's
                    // confirmation, the way Check your audio says "Transmitting"
                    // and the other two keying stages say their cue. With the
                    // count on, the landing already marks the key, as ruled.
                    if (!_lastCountedDown) Witness(_injectedKeyedWithoutCount, "injectedKeyedWithoutCount");

                    // ---- probe: the single tone ----
                    (double refDb, bool refRead) = MeasureScMic(
                        rig, TxAudioProbe.RungSettleMs, TxAudioProbe.RungWindowMs);
                    results.Add(TxAudioProbe.Judge(TxProbeSet.Probe.SingleTone, refRead, refDb,
                        "a steady " + TxAudioProbe.SingleToneHz + " hertz tone"));

                    // ---- probe: the ladder ----
                    if (!scope.CanRun)
                    {
                        results.Add(new TxProbeSet.ProbeResult(TxProbeSet.Probe.ToneLadder,
                            TxProbeSet.Outcome.Unavailable, scope.BlockedReason));
                    }
                    else
                    {
                        var readings = new List<TxToneLadder.RungReading>(scope.Rungs.Length);
                        foreach (TxToneLadder.Rung rung in scope.Rungs)
                        {
                            if (StopRequested()) { stopped = true; break; }
                            SafeDo(() => rig.TxToneFrequency = rung.Hz, "rung frequency");
                            (double db, bool read) = MeasureScMic(
                                rig, TxAudioProbe.RungSettleMs, TxAudioProbe.RungWindowMs);
                            readings.Add(new TxToneLadder.RungReading(rung, db, read));
                        }
                        results.Add(TxAudioProbe.LadderProbe(refRead, refDb, readings,
                                                             scope.Passband));

                        // Back to the reference so the capture below reads a
                        // known tone, not whichever rung happened to be last.
                        SafeDo(() => rig.TxToneFrequency = TxAudioProbe.SingleToneHz,
                               "reference frequency");
                    }

                    // A capture under the tone — replaced by a voice-time one
                    // below when the voice runs, because a capture taken while
                    // a voice-shaped signal travels the conditioning chain is
                    // the fairest partner for the spoken run.
                    if (!StopRequested())
                    {
                        SleepUnlessStopped(TxAudioProbe.RungSettleMs);
                        _injectedSample = TxDifferentialCapture.Capture(
                            rig, TxDifferential.RunKind.Injected);
                    }

                    // ---- probe: the reference voice ----
                    if (StopRequested())
                    {
                        stopped = true;
                        results.Add(new TxProbeSet.ProbeResult(TxProbeSet.Probe.Voice,
                            TxProbeSet.Outcome.NotAttempted,
                            "the test was stopped before the voice played"));
                    }
                    else
                    {
                        string voiceTrouble = PrepareVoice(rig);
                        if (voiceTrouble.Length > 0)
                        {
                            results.Add(new TxProbeSet.ProbeResult(TxProbeSet.Probe.Voice,
                                TxProbeSet.Outcome.Unavailable, voiceTrouble));
                        }
                        else
                        {
                            // Engage the voice BEFORE releasing the tone: the
                            // injection mux hands the slot source to source,
                            // and the microphone never takes it back
                            // mid-stage.
                            string voiceName = SafeContentName(rig);
                            SafeDo(() => rig.TxFileStart(), "start voice");
                            SafeDo(() => rig.TxToneStop(), "release tone");

                            (double vDb, bool vRead) = MeasureVoice(rig);

                            // The voice-time capture supersedes the tone-time
                            // one for the stage 4 comparison — see above.
                            _injectedSample = TxDifferentialCapture.Capture(
                                rig, TxDifferential.RunKind.Injected);

                            results.Add(TxAudioProbe.Judge(TxProbeSet.Probe.Voice, vRead, vDb,
                                voiceName.Length > 0
                                    ? "the reference recording \"" + voiceName + "\""
                                    : "the reference recording"));
                        }
                    }

                    // THE WALK, WHILE STILL KEYED (#400). Last inside the try,
                    // so every probe above has already exercised the path and
                    // the meters it reads are the meters of a transmission in
                    // progress. This is the moment Noel described: keyed, a
                    // known tone at a known level, the microphone replaced at
                    // the injection point, and nothing depending on anyone
                    // speaking.
                    facts.ChainWalk = WalkWhileKeyed(rig);

                    // And where it happened (#399) — read here rather than
                    // afterwards, because the operator may retune between
                    // stages and a run measured at two frequencies has to say
                    // which stage ran where.
                    facts.Conditions = StationConditions.Line(rig);
                }
                finally
                {
                    // READ THE STOP HERE, while the kill is still armed. The
                    // kill flag is cleared on disarm — which is correct, the
                    // next stage must not start pre-stopped — so asking after
                    // the using block would always answer no, and a run cut
                    // short during its FIRST measurement would set none of the
                    // flags below and read as a complete one. Nothing could end
                    // this stage early before the operator had a real abort
                    // (#236); now something can.
                    if (StopRequested()) stopped = true;

                    // Every path out lands here. Unkey FIRST and confirm it
                    // took; then disarm both sources, unconditionally, so
                    // nothing armed by this stage rides the operator's own
                    // next key-down; then tell the gate. The scope's mode
                    // restore runs after this block, on a radio that is no
                    // longer transmitting. The PA temperature's key-up reading
                    // goes just before the unkey, while still keyed (#236); it
                    // never throws.
                    facts.PaTemperature?.End(() => PaTemperatureSpan.ReadFrom(rig));
                    UnkeyMox(rig);
                    SafeDo(() => rig.TxToneStop(), "disarm tone");
                    SafeDo(() => rig.TxFileStop(), "disarm voice");
                    _gate.NoteUnkeyed();
                }

                // Conditions travel with the measurement.
                if (scope.Plan.Action == TxToneLadder.ModeAction.SwitchAndRestore)
                    detail.AppendLine("The radio was in " + scope.Plan.CurrentMode
                        + " and was switched to " + scope.Plan.SwitchTo
                        + " for the test, then put back.");
                if (scope.Passband.Known)
                    detail.AppendLine("Transmit filter during the test: " + scope.Passband + ".");
            }

            if (stopped)
                detail.AppendLine("The test was stopped before every probe had run; the "
                                + "results above are the ones that finished.");
            detail.Append(TxAudioProbe.DescribeSample(_injectedSample));

            facts.Probes = results;
            facts.Detail = detail.ToString().TrimEnd();
            return facts;
        }

        // ================================================================
        // Stage 4: spoken transmit
        // ================================================================

        /// <summary>
        /// Build the host's spoken-transmit measurement. Null when the stage
        /// id is missing.
        /// </summary>
        public Func<SpokenTransmitFacts> SpokenTransmit(string stageId)
        {
            if (string.IsNullOrWhiteSpace(stageId)) return null;
            _spokenStageId = stageId;

            return () =>
            {
                // THE FIRST STATEMENT, as in the injected stage (J3, A1): the
                // operator's answer is taken and cleared before anything can return.
                RulesAnswer answer = TakeRulesAnswer(stageId, SpokenWhat);

                // As the injected stage: the catch keeps that it keyed.
                var facts = new SpokenTransmitFacts();
                try
                {
                    return RunSpoken(stageId, facts, answer);
                }
                catch (Exception ex)
                {
                    Tracing.TraceLine("FixerTransmitAudioBoundary: spoken stage failed — "
                                      + ex.Message, TraceLevel.Error);
                    facts.Detail = "The spoken check failed unexpectedly: " + ex.Message;
                    return facts;
                }
                finally { AuditUnusedRulesYes(answer); }
            };
        }

        private SpokenTransmitFacts RunSpoken(string stageId, SpokenTransmitFacts facts, RulesAnswer answer)
        {
            FlexBase rig = FixerTransmitBoundary.Safely(_radio);

            // Everything that may stop this stage before its count-in, in the one
            // order the transmit rules question shares (see Walk): the reference,
            // the callsign, the hold, the teardown, the gate, the spoken path,
            // then the transmit rules. The operator's No to the transmit rules
            // question stops it first (repair round 6).
            Walked w = Walk(rig, stageId, spoken: true, SpokenWhat, speak: true, answer);
            if (w.StoppedAt != PreflightStep.Clear)
            {
                facts.Detail = w.Detail;
                return facts;
            }
            string micSource = w.MicSource;

            // Which microphone is in the path — the whole difference between
            // this stage and the injected one, so the evidence must name it.
            if (string.Equals(micSource, "PC", StringComparison.OrdinalIgnoreCase))
            {
                (string device, string hostApi) = DescribePcMicrophone();
                facts.Device = device;
                facts.HostApi = hostApi;
            }
            else if (micSource.Length > 0)
            {
                // Not a computer path at all: the operator speaks into the
                // radio's own jack, and no host API is involved.
                facts.Device = "the radio's " + micSource + " input";
            }

            bool everKeyed = false;
            bool cuedToSpeak = false;
            double peakDb = double.NaN;
            bool meterRead = false;
            bool stoppedShort = false;
            TxDifferential.TxRunSample spokenSample = null;

            // Armed before the count-in, for the same reasons as the injected
            // stage: the operator's Escape has to reach the transmitter while
            // this stage blocks the UI thread for its whole eight-second listen.
            using (TransmitKillSwitch.Arm(rig, "the spoken transmit check"))
            try
            {
                // Count the operator in, UNKEYED (#261): three tones, key-up
                // issued on the third, and the spoken "go" (speakNow, below)
                // only on MOX confirmation — so a radio that never keys never
                // gets a "go", no keyed dead air is burned against the gate's
                // budget, and the gap between the third tone and "go" is
                // honest MOX latency.
                if (!CountdownThenReadyToKey())
                {
                    facts.Detail = StoppedDuringCountdownText;
                    return facts;
                }

                Tracing.TraceLine("FixerTransmitAudioBoundary: keying for the spoken check",
                                  TraceLevel.Info);
                // The operator's Yes, if any, travels into the raise by hand (J3).
                if (!TransmitKillSwitch.RaiseCarrier(rig, TransmitKillSwitch.Carrier.Mox,
                                                     null, answer?.Admission))
                {
                    facts.Detail = TransmitKillSwitch.LastRaiseRefusal   // held after a reflected-power cut (#571)
                                 ?? "Nothing was transmitted, because no way to stop the "
                                  + "transmission was in place.";
                    AuditRulesYesAtTheKey(answer, "the raise refused it, so nothing was transmitted: "
                                                       + facts.Detail);
                    return facts;
                }
                everKeyed = WaitForMox(rig, wantKeyed: true);
                AuditRulesYesAtTheKey(answer, everKeyed
                    ? "the key was made and the radio confirmed transmitting"
                    : "the key was asked for and the radio never reported transmitting");

                if (!everKeyed)
                {
                    Tracing.TraceLine("FixerTransmitAudioBoundary: the radio never reported "
                                      + "transmitting", TraceLevel.Warning);
                    facts.Detail = "The radio was asked to transmit and never reported "
                                 + "doing so, so nothing was measured.";
                    return facts;
                }

                _gate.NoteKeyed(stageId);
                facts.Keyed = true;
                // PA temperature at key-down (#236), as in the injected stage.
                facts.PaTemperature = PaTemperatureSpan.Begin("the spoken transmit check",
                    () => PaTemperatureSpan.ReadFrom(rig));

                // AND ONLY NOW IS THE COUNTDOWN ACTUALLY OVER. The key-up goes
                // out on the last dit so the radio is up by the landing; the
                // landing itself is still sounding for another second and a
                // half after that. Cueing at MOX confirmation said "speak now"
                // over our own counting and then measured the landing as if it
                // were the operator's voice, through a live microphone in the
                // same room as the speaker playing it.
                if (!WaitOutTheCountdown())
                {
                    Tracing.TraceLine("FixerTransmitAudioBoundary: stopped while the countdown "
                                      + "finished sounding; nothing was asked of the operator",
                                      TraceLevel.Info);
                    facts.Detail = "The check was stopped before you were asked to speak.";
                    return facts;
                }

                // Only now — after the radio has confirmed AND the countdown
                // has finished — is the operator told to speak. A cue before
                // confirmation would have them talking into a transmitter that
                // may never key.
                cuedToSpeak = true;
                Witness(_speakNow, "speakNow");

                (peakDb, meterRead) = MeasureScMic(rig, settleMs: 0,
                                                   windowMs: TxAudioProbe.SpokenListenMs);

                // Captured at the end of the listen, while still keyed — the
                // meters read the transmission, not the moment after it.
                spokenSample = TxDifferentialCapture.Capture(
                    rig, TxDifferential.RunKind.Spoken);

                // THE WALK, WHILE STILL KEYED (#400), with the operator's own
                // microphone in the path. Stage 3's walk and this one differ in
                // exactly the one thing the two stages differ in, so a chain
                // stage that dies here and lives there names the microphone.
                facts.ChainWalk = WalkWhileKeyed(rig);

                // And where it happened (#399), read while keyed.
                facts.Conditions = StationConditions.Line(rig);
            }
            finally
            {
                // Read while the kill is still armed — see the injected stage.
                stoppedShort = StopRequested();

                // The PA temperature's key-up reading, while still keyed. Never throws.
                facts.PaTemperature?.End(() => PaTemperatureSpan.ReadFrom(rig));
                UnkeyMox(rig);
                _gate.NoteUnkeyed();

                // Told after the carrier is confirmed down, and only if the
                // start cue went out — its whole purpose is "you can stop
                // talking, and you are no longer on the air".
                if (cuedToSpeak) Witness(_speakDone, "speakDone");
            }

            facts.Attempted = meterRead;
            facts.ReachedRadio = meterRead && TxAudioProbe.Reached(peakDb);

            var detail = new StringBuilder();

            // The listen is a CEILING, not a duration — the sampling loop
            // breaks the moment a stop arrives, so a stopped run measured for
            // less than this and must not report the full window. It could not
            // happen before the operator had a real abort (#236); now it can,
            // and a peak read over two seconds described as an eight-second
            // listen is a measurement of the wrong thing wearing the right
            // number.
            if (stoppedShort)
                detail.AppendLine("The check was stopped before the listen finished, so "
                                + "anything below was measured over less than the full "
                                + "window.");
            else
                detail.Append("Listened for ")
                      .Append((TxAudioProbe.SpokenListenMs / 1000.0)
                              .ToString("0.#", CultureInfo.InvariantCulture))
                      .AppendLine(" seconds while keyed.");
            detail.AppendLine(meterRead
                ? "SC_MIC peaked at " + peakDb.ToString("0.#", CultureInfo.InvariantCulture)
                  + " dBFS over the listen."
                : "The radio's transmit audio meter (SC_MIC) never updated during the "
                  + "listen, so nothing was measured.");
            detail.AppendLine(TxAudioProbe.DescribeSample(spokenSample));
            detail.Append(TxAudioProbe.SpokenComparison(_injectedSample, spokenSample));

            facts.Detail = detail.ToString().TrimEnd();
            return facts;
        }

        // ================================================================
        // The transmit rules question (#1307, ruled by Noel 2026-12-11, J3)
        // ================================================================

        /// <summary>
        /// The steps a transmit-audio stage passes before its countdown, in the
        /// ONE order the stage and its transmit rules question share, so the
        /// question can never be offered for a stage something else would stop.
        /// </summary>
        internal enum PreflightStep
        {
            /// <summary>Nothing stops the stage.</summary>
            Clear = 0,
            /// <summary>The reference in Check your audio is armed or holding its silence.</summary>
            Reference,
            /// <summary>No callsign, no transmit (#335).</summary>
            Callsign,
            /// <summary>Keying is held after a reflected-power cut (#571).</summary>
            Hold,
            /// <summary>An Audio Check teardown holds admission (#835).</summary>
            Teardown,
            /// <summary>The Fix tool's own transmit gate refuses.</summary>
            Gate,
            /// <summary>The stage's audio path is shut.</summary>
            Path,
            /// <summary>The transmit rules (the TX band lockout, the 60 m rule) refuse.</summary>
            Rules,
        }

        /// <summary>
        /// Whether to ask the operator a yes-or-no before running one of the two
        /// audio stages, and what to put in it. Built only by
        /// <see cref="PreflightRulesQuestion"/>; the host shows it and hands the
        /// answer back: a Yes to <see cref="AdmitNextRunPastRules"/>, anything
        /// else to <see cref="DeclineNextRunPastRules"/>.
        /// </summary>
        /// <remarks>
        /// <para><b>Offered ONLY when every other check would let the stage key,
        /// the transmit rules alone would refuse it, and the Fix tool's load is a
        /// dummy load declared at the station</b> (ruled by Noel 2026-12-11, J3:
        /// "I agree to your recommendations on j3"). Into a declared antenna or
        /// amplifier it is never offered, and the stage refuses as before.</para>
        /// <para><b>A dummy load declared over a remote session is NOT offered the
        /// question, the orchestrator's decision</b> (repair round 5, after the
        /// cold reading's finding 4): the gate caps a remote declaration exactly as
        /// it caps an antenna because it rests on someone else's word (#247), so it
        /// is the case where "nothing radiates" is least reliable, and J3 did not
        /// put it to Noel. It goes back to him as a question.</para>
        /// <para>The question carries the real reason, the verdict's own sentence
        /// (never a fixed "not licensed", because a 60 m refusal is usually a dial
        /// or a width), the declared load in the operator's own words, and the
        /// transmit POWER SETTING, named as the setting, or that it could not be
        /// read.</para>
        /// </remarks>
        public sealed class RulesQuestion
        {
            internal RulesQuestion(bool offer, string runId, string stageId, PreflightStep stoppedAt,
                                   TransmitVerdict verdict, FixerLoadKind loadKind,
                                   bool loadDeclaredRemotely, string loadDeclaration,
                                   int powerSettingWatts, PowerWordsScale? powerWords = null)
            {
                Offer = offer;
                RunId = runId ?? "";
                StageId = stageId ?? "";
                StoppedAt = stoppedAt;
                Verdict = verdict;
                LoadKind = loadKind;
                LoadDeclaredRemotely = loadDeclaredRemotely;
                LoadDeclaration = loadDeclaration ?? "";
                PowerSettingWatts = powerSettingWatts;
                PowerWords = powerWords ?? PowerWordsScale.Standard;
            }

            /// <summary>True when the operator is to be asked.</summary>
            public bool Offer { get; }

            /// <summary>The run the question was asked in.</summary>
            public string RunId { get; }

            /// <summary>The stage the question was asked for.</summary>
            public string StageId { get; }

            /// <summary>The first step that would stop the stage, or Clear.</summary>
            internal PreflightStep StoppedAt { get; }

            /// <summary>The transmit rules' silent verdict (Allowed when the walk
            /// stopped before the rules).</summary>
            public TransmitVerdict Verdict { get; }

            /// <summary>The declared load's kind, as the gate holds it.</summary>
            public FixerLoadKind LoadKind { get; }

            /// <summary>Whether the load was declared over a remote session.</summary>
            public bool LoadDeclaredRemotely { get; }

            /// <summary>The declared load, in the operator's own words.</summary>
            public string LoadDeclaration { get; }

            /// <summary>The transmit power SETTING (<c>XmitPower</c>), 0 to 100; -1
            /// when it could not be read. A setting, never a measurement, and watts
            /// only on a radio where a setting of 100 is 100 W: on an Aurora it is a
            /// percentage of the band's maximum, so it is said through <see cref="PowerWords"/>
            /// (repair round 8), never as this number of watts.</summary>
            public int PowerSettingWatts { get; }

            /// <summary>What the setting is in watts on the band our transmit slice is on,
            /// read with the setting, for the words only
            /// (<see cref="FixerTransmitBoundary.ReadPowerScale"/>; repair round 9).</summary>
            public PowerWordsScale PowerWords { get; }

            /// <summary>Every reason the stage would be refused for: the verdict's own
            /// sentence, then a power reason it outranked, with its watts (ruled by Noel
            /// 2026-12-17, night question J4). Until repair round 10 the question named only
            /// the reason that outranked the rest, so with the filter too wide and the power
            /// above the 60 m limit it never said the power was over.</summary>
            public string Reason => Verdict.EveryReasonSentence() ?? "";

            /// <summary>The power setting as the question says it: the watts it gives
            /// on this radio (#1307's J3, "the question must state the real watts").</summary>
            public string PowerPhrase => PowerSettingWatts >= 0
                ? Lexicon.Get("audio.fixer.rules_question_power", ("setting", TxPowerPhrasing.Setting(PowerSettingWatts, PowerWords)))
                : Lexicon.Get("audio.fixer.rules_question_power_unread");

            /// <summary>The question's window title.</summary>
            public string Title => Lexicon.Get("audio.fixer.rules_question_title");

            /// <summary>The whole question, as the operator reads it.</summary>
            public string Text => Lexicon.Get("audio.fixer.rules_question",
                ("reason", Reason), ("load", LoadDeclaration), ("power", PowerPhrase));
        }

        /// <summary>
        /// Whether to ask the operator before running <paramref name="stageId"/>,
        /// and what to ask (#1307, J3; amendment A6 of repair round 5). Silent and
        /// free of side effects: it speaks nothing, traces nothing but a fault,
        /// charges nothing and keys nothing.
        /// </summary>
        /// <remarks>
        /// It walks the stage's own steps in the stage's own order, through the
        /// same method the stage uses (<see cref="Walk"/>), with every step asked
        /// its silent way: the reference, the callsign, the hold after a
        /// reflected-power cut, the Audio Check teardown, the gate's
        /// <c>Request</c> (which decides and charges nothing; <c>NoteKeyed</c>
        /// charges), the stage's audio path, then the transmit rules' silent
        /// verdict. "No kill route armed" and "a stop already asked" are met
        /// inside the stage after the question and are never overridden by it.
        /// A fault answers "do not ask", so the stage then refuses as it always
        /// has.
        /// </remarks>
        public RulesQuestion PreflightRulesQuestion(string stageId)
        {
            try
            {
                bool spoken;
                if (!string.IsNullOrEmpty(_spokenStageId)
                    && string.Equals(stageId, _spokenStageId, StringComparison.OrdinalIgnoreCase))
                    spoken = true;
                else if (!string.IsNullOrEmpty(_injectedStageId)
                         && string.Equals(stageId, _injectedStageId, StringComparison.OrdinalIgnoreCase))
                    spoken = false;
                else
                    return NotAsked(stageId);

                FlexBase rig = FixerTransmitBoundary.Safely(_radio);
                Walked w = Walk(rig, stageId, spoken, spoken ? SpokenWhat : InjectedWhat,
                                speak: false, answer: null);
                bool dummyLoadHere = _gate.LoadKind == FixerLoadKind.DummyLoad
                                     && !_gate.LoadDeclaredRemotely;
                return new RulesQuestion(
                    offer: w.StoppedAt == PreflightStep.Rules && dummyLoadHere,
                    _gate.RunId, stageId, w.StoppedAt, w.Verdict, _gate.LoadKind,
                    _gate.LoadDeclaredRemotely, _gate.LoadDeclaration, w.PowerSettingWatts, w.PowerWords);
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("FixerTransmitAudioBoundary: the transmit rules question could not be "
                                  + "prepared, so it is not asked — " + ex.Message, TraceLevel.Warning);
                return NotAsked(stageId);
            }
        }

        private RulesQuestion NotAsked(string stageId) =>
            new RulesQuestion(false, _gate.RunId, stageId, PreflightStep.Clear, TransmitVerdict.Allowed,
                              _gate.LoadKind, _gate.LoadDeclaredRemotely, _gate.LoadDeclaration, -1, PowerWordsScale.Standard);

        /// <summary>
        /// The operator answered Yes to <paramref name="answeredYes"/>: the NEXT
        /// run of that stage may key once past the transmit rules (#1307, J3;
        /// amendment A1 of repair round 5). A one-shot value: the stage takes it,
        /// reading and clearing it, as its very first statement, and it is void
        /// there unless the run, the stage, the load's kind and its remoteness are
        /// all still what they were at the question. Null, or a question that was
        /// not offered, withdraws anything still held, Yes or No.
        /// </summary>
        public void AdmitNextRunPastRules(RulesQuestion answeredYes)
        {
            if (answeredYes == null || !answeredYes.Offer)
            {
                HeldAnswer withdrawn = Interlocked.Exchange(ref _rulesAnswer, null);
                if (withdrawn != null)
                    Tracing.TraceLine("FixerTransmitAudioBoundary: an untaken " + (withdrawn.Yes ? "Yes" : "No")
                                      + " for " + withdrawn.Question.StageId + " was withdrawn", TraceLevel.Info);
                return;
            }
            Interlocked.Exchange(ref _rulesAnswer, new HeldAnswer(answeredYes, yes: true));
        }

        /// <summary>
        /// The operator declined <paramref name="answeredNo"/> (No, Escape, the close
        /// button, anything but an explicit Yes): the NEXT run of that stage is refused
        /// by the transmit rules, with the reason the question showed, before anything
        /// else is asked (#1307; repair round 6 of junk box batch 31, the
        /// orchestrator's decision). Nothing is judged again, charged, armed, counted
        /// down or keyed, so a verdict that changed while the question was open (the
        /// dial moved, another client retuned) can never turn a No into a key. The
        /// refusal is said once and traced once in the stage's own words
        /// (<c>FlexBase.TransmitRulesRefusalFor</c>), and the stage's detail records
        /// that the operator answered No.
        /// </summary>
        /// <remarks>
        /// The same one-shot as a Yes: taken, read and cleared, as the stage's very
        /// first statement, so it reaches that run only. Unlike a Yes it is never
        /// void: a No refuses whichever audio stage takes it, which can only fail
        /// closed. Null, or a question that was not offered, withdraws anything still
        /// held.
        /// </remarks>
        public void DeclineNextRunPastRules(RulesQuestion answeredNo)
        {
            if (answeredNo == null || !answeredNo.Offer)
            {
                AdmitNextRunPastRules(null);
                return;
            }
            Interlocked.Exchange(ref _rulesAnswer, new HeldAnswer(answeredNo, yes: false));
        }

        /// <summary>The operator's answer as the boundary holds it until the stage takes it.</summary>
        private sealed class HeldAnswer
        {
            internal HeldAnswer(RulesQuestion question, bool yes)
            {
                Question = question;
                Yes = yes;
            }

            internal RulesQuestion Question { get; }
            internal bool Yes { get; }
        }

        /// <summary>
        /// The operator's answer as the stage carries it: a Yes with its admission
        /// to the one key, or a No (<see cref="Declined"/>, no admission).
        /// </summary>
        private sealed class RulesAnswer
        {
            internal RulesAnswer(RulesQuestion question, TransmitRulesAdmission admission)
            {
                Question = question;
                Admission = admission;
            }

            internal RulesQuestion Question { get; }

            /// <summary>The Yes's admission to the one key; null for a No.</summary>
            internal TransmitRulesAdmission Admission { get; }

            /// <summary>The operator answered No: the run is refused before anything else.</summary>
            internal bool Declined => Admission == null;

            internal bool Audited { get; set; }
        }

        /// <summary>
        /// Take the operator's answer for this run of <paramref name="stageId"/>:
        /// read it and clear it in one step. A No is always kept: it refuses this run.
        /// A Yes is kept only if the run, the stage, the load's kind and its
        /// remoteness are what they were at the question, and the load is a dummy
        /// load declared at the station; a Yes that does not match is void, traced,
        /// and the stage is asked the rules as usual.
        /// </summary>
        private RulesAnswer TakeRulesAnswer(string stageId, string what)
        {
            HeldAnswer held = Interlocked.Exchange(ref _rulesAnswer, null);
            if (held == null) return null;
            RulesQuestion q = held.Question;

            if (!held.Yes)
            {
                if (!string.Equals(q.StageId, stageId, StringComparison.OrdinalIgnoreCase))
                    Tracing.TraceLine("FixerTransmitAudioBoundary: the operator's No was given for " + q.StageId
                                      + " and is honoured by " + what + " all the same", TraceLevel.Warning);
                return new RulesAnswer(q, admission: null);
            }

            string voidBecause = null;
            if (!string.Equals(q.RunId, _gate.RunId, StringComparison.Ordinal))
                voidBecause = "it was given in another run";
            else if (!string.Equals(q.StageId, stageId, StringComparison.OrdinalIgnoreCase))
                voidBecause = "it was given for another check (" + q.StageId + ")";
            else if (q.LoadKind != _gate.LoadKind || q.LoadDeclaredRemotely != _gate.LoadDeclaredRemotely)
                voidBecause = "the load was declared again as " + _gate.LoadKind
                            + (_gate.LoadDeclaredRemotely ? ", remotely" : "");
            else if (q.LoadKind != FixerLoadKind.DummyLoad || q.LoadDeclaredRemotely)
                voidBecause = "only a dummy load declared at the station may be admitted";

            if (voidBecause != null)
            {
                Tracing.TraceLine("FixerTransmitAudioBoundary: the operator's Yes is void for " + what
                                  + ", because " + voidBecause + "; the transmit rules are asked as usual",
                                  TraceLevel.Warning);
                return null;
            }
            return new RulesAnswer(q, new TransmitRulesAdmission(what));
        }

        /// <summary>
        /// The stage's refusal for the operator's No (repair round 6): the reason the
        /// question showed, said once and traced once in the words every transmit
        /// rules refusal uses, and never judged again; then that the operator
        /// answered No. Fails closed: with no radio, or a verdict that somehow
        /// admits, it is still a refusal.
        /// </summary>
        private static string RefuseDeclined(FlexBase rig, string what, RulesQuestion q)
        {
            string said = null;
            try { said = rig?.TransmitRulesRefusalFor(q.Verdict, what); }
            catch (Exception ex)
            {
                Tracing.TraceLine("FixerTransmitAudioBoundary: the declined refusal could not be said — "
                                  + ex.Message, TraceLevel.Warning);
            }
            if (said == null)
                Tracing.TraceLine("Refused by the transmit rules: " + what + " (the operator answered No)",
                                  TraceLevel.Warning);
            string reason = said ?? q.Reason;
            string declined = Lexicon.Get("audio.fixer.rules_question_declined");
            return reason.Length > 0 ? reason + " " + declined : declined;
        }

        /// <summary>
        /// THE AUDIT LINE (finding 17; amendment A3), written at the key, by this
        /// boundary, once per Yes: that the operator answered Yes, what the rules
        /// said at the last place they were asked, NAMED (the key, the raise, or the
        /// stage; repair round 6, never "at the key" for a verdict read anywhere
        /// else), the question's verdict beside it when they differ, the declared
        /// load, the power setting read at the question and the one read with the
        /// last verdict, at the key or the raise (repair round 6; #1376, captured
        /// there rather than read here), how many times the judge was asked under the
        /// Yes, and whether the key happened. Nothing for a No.
        /// </summary>
        private static void AuditRulesYesAtTheKey(RulesAnswer answer, string outcome)
        {
            if (answer == null || answer.Declined || answer.Audited) return;
            answer.Audited = true;

            RulesQuestion q = answer.Question;
            TransmitRulesAdmission a = answer.Admission;
            string where;
            TransmitVerdict? last;
            // The power setting beside the verdict is the one read WITH it (#1376): at
            // the key, before the wait for the radio to confirm; at the raise, when the
            // raise refused after asking; and none for a verdict read only at the stage,
            // where no key or raise read a setting. Read here, at the end, it reported a
            // setting changed during the wait as the key's, and called a refused raise's
            // reading "at the key".
            int? power;
            PowerWordsScale scale = q.PowerWords;
            if (a.AtTheKey.HasValue) { where = "at the key"; last = a.AtTheKey; power = a.PowerAtTheKey; scale = a.ScaleAtTheKey; }
            else if (a.AtTheRaise.HasValue) { where = "at the raise"; last = a.AtTheRaise; power = a.PowerAtTheRaise; scale = a.ScaleAtTheRaise; }
            else if (a.AtTheCheck.HasValue) { where = "at the stage"; last = a.AtTheCheck; power = null; }
            else { where = null; last = null; power = null; }

            var line = new StringBuilder("FixerTransmitAudioBoundary: TRANSMIT RULES, THE OPERATOR'S YES: ");
            line.Append(a.What).Append(" into ").Append(DescribeLoad(q))
                .Append(", transmit power setting ").Append(DescribePower(q.PowerSettingWatts, q.PowerWords))
                .Append(" at the question");
            if (power.HasValue)
                line.Append(" and ").Append(DescribePower(power.Value, scale)).Append(' ').Append(where);
            line.Append(where != null
                ? "; " + where + " the rules " + DescribeVerdict(last.Value)
                : "; the rules were never asked under the Yes");
            if (!last.HasValue || last.Value != q.Verdict)
                line.Append("; at the question they ").Append(DescribeVerdict(q.Verdict));
            line.Append("; asked ").Append(a.Asks.ToString(CultureInfo.InvariantCulture))
                .Append(" times under the Yes, silently, refused at none; ").Append(outcome);
            Tracing.TraceLine(line.ToString(), TraceLevel.Warning);
        }

        /// <summary>
        /// The same line for a Yes whose stage ended before its key: one line per
        /// Yes either way, so a Yes is never read later as a transmission. No power
        /// is read here: there was no key.
        /// </summary>
        private static void AuditUnusedRulesYes(RulesAnswer answer) =>
            AuditRulesYesAtTheKey(answer, "the check ended before its key, so the Yes was not used and nothing "
                                                + "was transmitted under it");

        private static string DescribeLoad(RulesQuestion q) =>
            "\"" + q.LoadDeclaration + "\" (" + q.LoadKind
            + (q.LoadDeclaredRemotely ? ", declared remotely" : ", declared at the station") + ")";

        // The setting in the watts it gives on the radio's scale, with the setting
        // itself beside it where the two differ (an Aurora): repair round 8.
        private static string DescribePower(int setting, PowerWordsScale scale) =>
            setting >= 0 ? TxPowerPhrasing.ForTheRecord(setting, scale) : "unreadable";

        // A power reason the verdict's own reason outranked is named too (repair round
        // 10, J4), so a power that rose after the Yes shows in the line.
        private static string DescribeVerdict(TransmitVerdict v) =>
            v.IsAllowed ? "admitted it"
                        : "would have refused it (lockout " + v.Lockout + ", 60 m " + v.SixtyMeter
                          + (v.OutrankedPowerLockout != LockoutReason.None || v.OutrankedPowerSixtyMeter != SixtyMeterReason.None
                              ? "; power above its limit too: lockout " + v.OutrankedPowerLockout + ", 60 m " + v.OutrankedPowerSixtyMeter
                              : "")
                          + ")";

        /// <summary>Where <see cref="Walk"/> stopped, and what it read on the way.</summary>
        private sealed class Walked
        {
            internal PreflightStep StoppedAt = PreflightStep.Clear;
            internal string Detail = "";
            internal TransmitVerdict Verdict = TransmitVerdict.Allowed;
            internal int PowerSettingWatts = -1;
            internal PowerWordsScale PowerWords = PowerWordsScale.Standard;
            internal string MicSource = "";

            internal Walked Stop(PreflightStep step, string detail)
            {
                StoppedAt = step;
                Detail = detail ?? "";
                return this;
            }
        }

        /// <summary>
        /// Everything that may stop an audio stage before its countdown, in ONE
        /// order, shared by the stage (<paramref name="speak"/> true: each step
        /// asked its speaking way, as the stage always has) and by the transmit
        /// rules question (false: each asked silently). One method, so the
        /// question and the stage cannot drift (amendment A6, finding 13): the
        /// operator hears the first thing that would stop them.
        /// </summary>
        /// <remarks>
        /// <para>The order: the reference in Check your audio; the callsign
        /// (#335); the hold after a reflected-power cut (#571); an Audio Check
        /// teardown (#835); the gate; the stage's audio path; the transmit rules
        /// (#1307). Until repair round 5 the rules were asked second, before the
        /// gate, and the hold and the teardown were met only at the key, after the
        /// countdown. All of them are asked before the gate is charged, the tone
        /// armed or the countdown started, so nothing is charged, armed or keyed
        /// and the stage reads as not run.</para>
        /// <para>With the operator's Yes (<paramref name="answer"/>), the rules step
        /// consults the judge silently, records the verdict and stops nothing.
        /// The steps before it are never covered by a Yes.</para>
        /// <para>With the operator's No, the walk stops before its first step, at
        /// the rules, with the reason the question showed (repair round 6): a
        /// declined question is its own outcome, so nothing is asked, judged,
        /// charged or counted down, and a verdict that changed while the question
        /// was open cannot turn the No into a key.</para>
        /// </remarks>
        private Walked Walk(FlexBase rig, string stageId, bool spoken, string what, bool speak, RulesAnswer answer)
        {
            var w = new Walked();
            string stage = spoken ? "spoken" : "injected";

            // The operator answered No to the transmit rules question: refused,
            // first, in the stage's own words, with the verdict the question showed.
            if (answer != null && answer.Declined)
            {
                w.Verdict = answer.Question.Verdict;
                return w.Stop(PreflightStep.Rules, RefuseDeclined(rig, what, answer.Question));
            }

            // The reference in Check your audio shares the transmit player
            // (Unified takes, round five, 7e and 7h-5; Noel 2026-11-06 03:14).
            // Armed, the injected stage's voice would take it over and its stop
            // would disarm it, and at the spoken stage's key it would take the
            // microphone's place; in the silence after its end the stage would
            // replace that silence, or carry zeros, and a hand mic may still key
            // the radio. Its own words, traced or not, are already silent.
            string inTheWay = ReferenceInTheWay(rig);
            if (inTheWay.Length > 0)
            {
                if (speak)
                    Tracing.TraceLine("FixerTransmitAudioBoundary: " + stage + " transmit not run — "
                                      + inTheWay, TraceLevel.Warning);
                return w.Stop(PreflightStep.Reference, inTheWay);
            }

            // No callsign, no transmit (#335), before the gate and the countdown,
            // so the stage is not counted down and then refused at its key, and its
            // page says what the operator heard rather than that the radio never
            // reported transmitting.
            if (speak)
            {
                string noCallsign = TransmitKillSwitch.RefusedForNoCallsign(rig, what);
                if (noCallsign != null) return w.Stop(PreflightStep.Callsign, noCallsign);
            }
            else if (CallsignMissingSilently(rig))
                return w.Stop(PreflightStep.Callsign, FlexBase.NoCallsignRefusal);

            // The hold after a reflected-power cut (#571): the raise would refuse
            // it at the key, after the countdown; asked here so it is said first.
            if (speak)
            {
                string held = TransmitKillSwitch.HeldAfterCut();
                if (held != null)
                {
                    Tracing.TraceLine("FixerTransmitAudioBoundary: " + stage + " transmit not run — "
                                      + "keying is held after a reflected-power cut", TraceLevel.Warning);
                    return w.Stop(PreflightStep.Hold, held);
                }
            }
            else if (HeldSilently())
                return w.Stop(PreflightStep.Hold, "");

            // An Audio Check teardown (#835): EnqueueKeyOn would refuse the key,
            // behind a raise that returned true; asked here for the same reason.
            if (rig != null && (speak ? rig.RefusedForCheckTeardown(what) : TeardownSilently(rig)))
                return w.Stop(PreflightStep.Teardown, Lexicon.Get("audio.check.teardown_refuses"));

            // Facts the gate is not allowed to take on trust, read from the radio
            // itself. These stages key MOX, so the transmit power setting, not tune
            // power, is what the low-power ceiling judges (#180).
            w.PowerSettingWatts = FixerTransmitBoundary.ReadTransmitPowerWatts(rig, tuneCarrier: false);
            // For the words only (the question, the audit, the gate's sentence):
            // what the setting is in watts on this radio.
            w.PowerWords = FixerTransmitBoundary.ReadPowerScale(rig);
            FixerTransmitGate.Decision d = _gate.Request(
                _gate.RunId, stageId, stageTransmits: true,
                radioReachable: rig != null,
                rigIsKeyed: FixerTransmitBoundary.ReadKeyed(rig),
                transmitPowerWatts: w.PowerSettingWatts,
                powerScaleForWords: w.PowerWords,
                // The 10 watt limit judges the watts the setting gives on this
                // radio's band, an Aurora's published figures (J7).
                wattsForTheLimit: FixerTransmitBoundary.ReadWattsForTheLimit(rig, w.PowerSettingWatts));
            if (!d.Allowed)
            {
                if (speak)
                    Tracing.TraceLine("FixerTransmitAudioBoundary: " + stage + " transmit refused ("
                                      + d.Why + ") — " + d.Explanation, TraceLevel.Warning);
                // The gate's own words, verbatim — every refusal it writes
                // already says that nothing was transmitted, and wrapping it
                // would say it twice.
                return w.Stop(PreflightStep.Gate, d.Explanation);
            }

            // The stage's audio path. The injected probes ride the PC-audio
            // transmit path; the rig already knows, in reviewed words, every way
            // that path can be shut. Keying with the path shut would put dead air
            // on the air and then truthfully report that nothing arrived — a
            // measurement of the wrong thing.
            if (spoken)
            {
                w.MicSource = SafeMicSource(rig);
                string spokenTrouble = TxAudioProbe.SpokenPathTrouble(SafeMode(rig), w.MicSource, SafePcAudio(rig));
                if (spokenTrouble.Length > 0)
                {
                    if (speak)
                        Tracing.TraceLine("FixerTransmitAudioBoundary: spoken transmit not run — "
                                          + spokenTrouble, TraceLevel.Warning);
                    return w.Stop(PreflightStep.Path, "Nothing was transmitted. " + spokenTrouble);
                }
            }
            else
            {
                string toneTrouble = SafeTonePathTrouble(rig);
                if (toneTrouble.Length > 0)
                {
                    if (speak)
                        Tracing.TraceLine("FixerTransmitAudioBoundary: injected transmit not run — "
                                          + toneTrouble, TraceLevel.Warning);
                    return w.Stop(PreflightStep.Path, "Nothing was transmitted — the injection path is not "
                                                      + "available. " + toneTrouble);
                }
            }

            // The transmit rules (#1307), last: the question is offered only where
            // nothing else would stop the stage. Silently for the question; with the
            // operator's Yes, silently and refusing nothing; otherwise asked the
            // speaking way, which says and traces the refusal, as it always has.
            if (!speak)
            {
                w.Verdict = SilentRulesVerdict(rig);
                return w.Verdict.IsAllowed ? w : w.Stop(PreflightStep.Rules, w.Verdict.RefusalSentence());
            }
            if (answer?.Admission != null)
            {
                w.Verdict = SilentRulesVerdict(rig);
                answer.Admission.NoteAtTheCheck(w.Verdict);
                return w;
            }
            string rules = TransmitKillSwitch.RefusedByTransmitRules(rig, what);
            if (rules != null) return w.Stop(PreflightStep.Rules, rules);
            return w;
        }

        private static bool CallsignMissingSilently(FlexBase rig)
        {
            if (rig == null) return false;
            // A question that cannot be answered refuses (#1407): this stops
            // a keying stage, so the safe failure is "missing", as the
            // doors' own catch (ZeroPowerDoors) and CallsignMissing's do. The
            // property CAN throw: CallsignMissing's catch writes its warning
            // directly on this route, and a trace listener that throws carries
            // that out of the property to here (MicFrameHoldTests reaches it).
            try { return rig.OperatorCallsignMissing; } catch { return true; }
        }

        private static bool HeldSilently()
        {
            try { return FlexBase.IsTransmitHeld?.Invoke() == true; } catch { return false; }
        }

        private static bool TeardownSilently(FlexBase rig)
        {
            try { return rig.TeardownInProgress; } catch { return false; }
        }

        private static TransmitVerdict SilentRulesVerdict(FlexBase rig)
        {
            if (rig == null) return TransmitVerdict.Allowed;
            try { return rig.TransmitRulesVerdict(sixtyMeterRule: true); }
            catch { return TransmitVerdict.Allowed; }
        }

        // ================================================================
        // Keying plumbing
        // ================================================================

        /// <summary>
        /// Start the countdown tones and wait, unkeyed, until the moment the
        /// key-up should be issued. False
        /// when a stop arrived during the count — the caller must then not
        /// key. A missing hook counts silently and still paces the key-up,
        /// so the timing an operator learns does not change with the sound.
        /// </summary>
        private bool CountdownThenReadyToKey()
        {
            // Read once, so the sound, the key-up wait and the wait-out below
            // all agree about whether there is a count (#835, fix round 1030 P2).
            bool countsDown = CountdownIsOn(_countdownOn);
            _lastCountedDown = countsDown;
            // Started here rather than inside the helper, because the helper is
            // also called directly by tests and by the tune probe. A stopwatch
            // from the sound's own start is what lets a later stage know how
            // much of the countdown is still playing. With the countdown off
            // there is no sound to wait out, so it stays null.
            _sinceCountdown = countsDown ? Stopwatch.StartNew() : null;
            return CountUnkeyedThenReadyToKey(_countdown, _stopRequested, _countdownKeyUpAtMs, countsDown);
        }

        /// <summary>
        /// Wait, keyed, until the countdown has finished sounding and a beat of
        /// silence has passed. Returns false if a stop arrived while waiting.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Called only by the spoken stage, deliberately.</b> The injected
        /// stage replaces the microphone at the injection point, so nothing of
        /// ours can reach its measurement acoustically and the wait would buy
        /// it only a longer carrier. The spoken stage has the operator's real
        /// microphone live in the room, which is exactly where the landing can
        /// be heard.
        /// </para>
        /// <para>
        /// <b>It costs a keyed but silent transmitter, and that is cheap.</b>
        /// Noel, 2026-08-30: <i>"if the mic isn't actually activated, if the
        /// radio's transmitting, we're not producing RF until the exciter
        /// receives audio."</i> On SSB the silence radiates nothing, so erring
        /// long here is close to free — which is why the fallbacks err long.
        /// </para>
        /// </remarks>
        private bool WaitOutTheCountdown()
        {
            if (_sinceCountdown == null) return !StopAsked(_stopRequested);

            int until = _countdownDurationMs + DefaultCountdownSettleMs;
            while (_sinceCountdown.ElapsedMilliseconds < until)
            {
                if (StopAsked(_stopRequested)) return false;
                Thread.Sleep(25);
            }
            return !StopAsked(_stopRequested);
        }

        /// <summary>
        /// Wait for the radio to confirm the transmit state. Mox is queued
        /// like every other write — the setter enqueues a command — so "I set
        /// it" is not "it happened", the same trap the transmitter probe
        /// documents.
        /// </summary>
        /// <remarks>
        /// A key is confirmed by the RADIO's interlock
        /// (<see cref="FlexBase.RadioConfirmsOurKey"/>), never by our Mox alone:
        /// FlexLib sets that on our own write, and on 2026-12-15 at 5.340 the
        /// 8600 refused with its interlock NotReady throughout while this said
        /// "the radio confirmed transmitting" (#1419). The unkey still waits on
        /// our Mox, unchanged.
        /// </remarks>
        private bool WaitForMox(FlexBase rig, bool wantKeyed)
        {
            var w = Stopwatch.StartNew();
            while (w.ElapsedMilliseconds < TxTuneProbeRunner.KeyUpTimeoutMs)
            {
                try
                {
                    if (wantKeyed ? rig.RadioConfirmsOurKey : !rig.Transmit) return true;
                }
                catch { return false; }
                if (wantKeyed && StopRequested()) return false;
                Thread.Sleep(25);
            }
            if (wantKeyed)
            {
                try
                {
                    Tracing.TraceLine("FixerTransmitAudioBoundary: the radio did not confirm the key; it reads "
                                      + rig.ReadTuneStanding(), TraceLevel.Warning);
                }
                catch { }
            }
            return false;
        }

        /// <summary>
        /// Drop the carrier and confirm. Never throws — this runs in a
        /// finally, and an exception escaping here would replace whatever
        /// actually went wrong with a failure to tidy up.
        /// </summary>
        private void UnkeyMox(FlexBase rig)
        {
            if (rig == null) return;

            // Through the switch, which never throws: our own release, which
            // never goes out over another station's carrier (#1442, repair
            // round 8). The kill's unconditional drop is for safety stops.
            TransmitKillSwitch.ReleaseCarrier(rig, TransmitKillSwitch.Carrier.Mox);

            if (!WaitForMox(rig, wantKeyed: false))
            {
                Tracing.TraceLine("FixerTransmitAudioBoundary: RADIO STILL REPORTS "
                                  + "TRANSMITTING after " + TxTuneProbeRunner.KeyUpTimeoutMs
                                  + " ms — unkey may not have taken", TraceLevel.Error);
            }
        }

        // ================================================================
        // Measuring plumbing
        // ================================================================

        /// <summary>
        /// Peak SC_MIC over a bounded window, and whether the meter actually
        /// updated during it.
        /// </summary>
        /// <remarks>
        /// Read through the meter inventory rather than the rig's cached
        /// convenience fields, because the inventory records HOW MANY readings
        /// a meter has produced — and the update count across this window is
        /// the only honest answer to "did the meter measure THIS signal, or is
        /// that number left over from an earlier one". The meter itself may
        /// register mid-window (the transmit meters appear with the transmit
        /// chain), so the lookup is retried while sampling.
        /// </remarks>
        private (double db, bool updated) MeasureScMic(FlexBase rig, int settleMs, int windowMs)
        {
            MeterReading sc = SafeScMic(rig);
            long before = SafeUpdateCount(sc);

            SleepUnlessStopped(settleMs);

            double max = double.NaN;
            var w = Stopwatch.StartNew();
            while (w.ElapsedMilliseconds < windowMs)
            {
                if (StopRequested()) break;
                sc ??= SafeScMic(rig);
                if (sc != null && SafeHasReading(sc))
                {
                    double v = SafeValue(sc);
                    if (double.IsNaN(max) || v > max) max = v;
                }
                Thread.Sleep(50);
            }

            long after = SafeUpdateCount(sc);
            bool updated = sc != null && after > before && !double.IsNaN(max);
            return (max, updated);
        }

        /// <summary>
        /// Peak SC_MIC while the reference voice plays: to the end of the
        /// recording or to <see cref="TxAudioProbe.VoiceCapMs"/>, whichever
        /// comes first.
        /// </summary>
        private (double db, bool updated) MeasureVoice(FlexBase rig)
        {
            int capMs = TxAudioProbe.VoiceCapMs;
            double contentSeconds = SafeContentSeconds(rig);
            if (contentSeconds > 0 && contentSeconds * 1000 < capMs)
                capMs = (int)(contentSeconds * 1000);

            MeterReading sc = SafeScMic(rig);
            long before = SafeUpdateCount(sc);

            double max = double.NaN;
            var w = Stopwatch.StartNew();
            while (w.ElapsedMilliseconds < capMs)
            {
                if (StopRequested()) break;
                if (SafeReachedEnd(rig)) break;
                sc ??= SafeScMic(rig);
                if (sc != null && SafeHasReading(sc))
                {
                    double v = SafeValue(sc);
                    if (double.IsNaN(max) || v > max) max = v;
                }
                Thread.Sleep(50);
            }

            long after = SafeUpdateCount(sc);
            bool updated = sc != null && after > before && !double.IsNaN(max);
            return (max, updated);
        }

        private void SleepUnlessStopped(int ms)
        {
            var w = Stopwatch.StartNew();
            while (w.ElapsedMilliseconds < ms)
            {
                if (StopRequested()) return;
                Thread.Sleep(25);
            }
        }

        /// <summary>Should this stage stop now?</summary>
        /// <remarks>
        /// The kill-switch half of this question lives in <see cref="StopAsked"/>
        /// so that EVERY stop check gets it, not just this one — see the note
        /// there.
        /// </remarks>
        private bool StopRequested() => StopAsked(_stopRequested);

        /// <summary>
        /// Tell a witness something happened, and never let it break the run —
        /// one of these fires next to the unkey path, where an escaping
        /// exception would replace what actually went wrong with a failure to
        /// keep a note.
        /// </summary>
        /// <remarks>
        /// Internal since Sprint 37: the tune-probe boundary
        /// (<see cref="FixerTransmitBoundary"/>) carries the same cues for
        /// stage 2 (#255), and two implementations of "a cue must never take
        /// the run down" is one more than is safe — the same reasoning that
        /// made <c>Safely</c> and <c>ReadKeyed</c> internal.
        /// </remarks>
        internal static void Witness(Action a, string which)
        {
            if (a == null) return;
            try { a(); }
            catch (Exception ex)
            {
                Tracing.TraceLine("FixerTransmitBoundaries: " + which
                                  + " threw and was ignored — " + ex.Message,
                                  TraceLevel.Warning);
            }
        }

        /// <summary>
        /// The one sentence for a stage stopped during its countdown, before
        /// anything keyed. One home: it is said by both audio stages and by
        /// the tune probe, and a reader comparing reports must be able to see
        /// they describe the same event.
        /// </summary>
        internal const string StoppedDuringCountdownText =
            "The check was stopped during the countdown, before the radio was "
            + "keyed. Nothing was transmitted.";

        /// <summary>
        /// The countdown-then-key pacing, shared by every keying stage: start
        /// the tones, wait unkeyed for <paramref name="keyUpAtMs"/>, and
        /// answer whether the caller may key. False means a stop arrived —
        /// the caller must then not key. A missing hook counts silently and
        /// still paces the key-up, so the timing an operator learns does not
        /// change with the sound.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>With the operator's countdown off (<paramref name="countsDown"/>
        /// false), nothing plays and nothing waits: the caller may key at
        /// once</b> (#835, ruled by Noel 2026-10-29 23:59: "Each check counts
        /// down unless that function is turned off, then no countdown would
        /// count."). That is Check your audio's rule with the countdown off,
        /// which keys as soon as its setup is confirmed: the operator's own
        /// press of Run is the warning, as Start is there, and the stage's
        /// spoken cue follows the radio's confirmation of transmit, as
        /// "Transmitting" does there. A stop already asked still refuses.
        /// </para>
        /// </remarks>
        internal static bool CountUnkeyedThenReadyToKey(Action countdown,
                                                        Func<bool> stopRequested,
                                                        int keyUpAtMs = DefaultCountdownKeyUpMs,
                                                        bool countsDown = true)
        {
            if (!countsDown)
            {
                Tracing.TraceLine("FixerTransmit: the countdown is off, so the stage keys without a count",
                                  TraceLevel.Info);
                return !StopAsked(stopRequested);
            }

            // A caller that names nothing, or names nonsense, waits the
            // fallback. Never zero: the one direction this must not fail in is
            // early.
            if (keyUpAtMs <= 0) keyUpAtMs = DefaultCountdownKeyUpMs;

            Witness(countdown, "countdown");
            var w = Stopwatch.StartNew();
            while (w.ElapsedMilliseconds < keyUpAtMs)
            {
                if (StopAsked(stopRequested)) return false;
                Thread.Sleep(25);
            }
            return !StopAsked(stopRequested);
        }

        /// <summary>
        /// Whether the operator's countdown is on, read defensively: no hook,
        /// or a hook that throws, reads as ON, because counting is the side
        /// that can only make keying later, never earlier (#835, fix round
        /// 1030 P2).
        /// </summary>
        internal static bool CountdownIsOn(Func<bool> countdownOn)
        {
            if (countdownOn == null) return true;
            try { return countdownOn(); }
            catch (Exception ex)
            {
                Tracing.TraceLine("FixerTransmit: the countdown switch could not be read, so the stage counts down: "
                                  + ex.Message, TraceLevel.Warning);
                return true;
            }
        }

        /// <summary>A stop hook read defensively: a hook that throws reads as
        /// "stop", because carrying on past a broken stop path is the one
        /// direction this must not fail in.</summary>
        /// <remarks>
        /// TWO SOURCES, and only one of them is an operator. The hook is the
        /// dialog's stage TIMEOUT — a token cancelled by a timer, which is why
        /// it can fire at all while these stages block the UI thread. The kill
        /// switch is the operator's own stop, raised on a thread that does not
        /// need the dispatcher (#236). Before that existed, every sampling loop
        /// in this file could only be ended by a clock.
        /// <para><b>The kill check is HERE rather than at one caller, and that
        /// placement is the whole point.</b> Sprint 37 merged the kill switch
        /// (Track Q) with the extraction of this helper (Track N); Track Q had
        /// guarded only <c>StopRequested</c>, while this helper is also what
        /// <see cref="CountUnkeyedThenReadyToKey"/> asks, twice, during the
        /// count-in. Leaving it at the one site would have meant the countdown
        /// listened ONLY to the dialog's hook — the dispatcher-queued path that
        /// cannot run while a stage holds the UI thread — so Escape during the
        /// count-in would have done nothing, silently, which is the exact defect
        /// #236 was raised about. One question, one place to ask it.</para>
        /// </remarks>
        internal static bool StopAsked(Func<bool> stopRequested)
        {
            if (TransmitKillSwitch.KillRequested) return true;
            try { return stopRequested != null && stopRequested(); }
            catch { return true; }
        }

        // ================================================================
        // Defensive accessors — a fact that cannot be read says so and never
        // takes the run down with it.
        // ================================================================

        /// <summary>
        /// Why the reference in Check your audio stands in the way of this
        /// stage, in the shape of the arm's own refusals, or empty. The silence
        /// after a reference's end is asked first: its lease is still held, so
        /// it reads as armed as well, and "turn the reference off" would be false.
        /// </summary>
        // DRAFT PROSE (#864, round five): awaiting Noel.
        private static string ReferenceInTheWay(FlexBase rig)
        {
            if (rig == null) return "";
            try
            {
                if (rig.TxReferenceEndSilenceHeld)
                    return Lexicon.Get("audio.check.fixer_reference_in_the_way",
                        ("reason", Lexicon.Get("audio.check.reference_end_silence_busy")));
                if (rig.TxReferenceArmed)
                    return Lexicon.Get("audio.check.fixer_reference_in_the_way",
                        ("reason", Lexicon.Get("audio.check.reference_already_armed")));
                return "";
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("FixerTransmitAudioBoundary: the reference's state could not be read — "
                                  + ex.Message, TraceLevel.Warning);
                return "";
            }
        }

        private string PrepareVoice(FlexBase rig)
        {
            if (_prepareVoice == null)
                return "no reference recording is available to this host";
            try
            {
                string trouble = _prepareVoice(rig);
                return string.IsNullOrWhiteSpace(trouble) ? "" : trouble.Trim();
            }
            catch (Exception ex)
            {
                return "the reference recording could not be prepared: " + ex.Message;
            }
        }

        private (string device, string hostApi) DescribePcMicrophone()
        {
            if (_pcMicrophone == null) return ("", "");
            try
            {
                (string device, string hostApi) = _pcMicrophone();
                return (device ?? "", hostApi ?? "");
            }
            catch { return ("", ""); }
        }

        private static void SafeDo(Action a, string what)
        {
            try { a(); }
            catch (Exception ex)
            {
                Tracing.TraceLine("FixerTransmitAudioBoundary: " + what + " failed — "
                                  + ex.Message, TraceLevel.Warning);
            }
        }

        private static string SafeTonePathTrouble(FlexBase rig)
        {
            try { return rig?.TxTonePathTrouble ?? ""; }
            catch { return "the radio could not be asked whether the injection path is open"; }
        }

        private static MeterReading SafeScMic(FlexBase rig)
        {
            try { return rig?.MeterInventory?.Find("SC_MIC"); } catch { return null; }
        }

        private static long SafeUpdateCount(MeterReading r)
        {
            try { return r?.UpdateCount ?? 0L; } catch { return 0L; }
        }

        private static bool SafeHasReading(MeterReading r)
        {
            try { return r != null && r.HasReading; } catch { return false; }
        }

        private static double SafeValue(MeterReading r)
        {
            try { return r == null ? double.NaN : (double)r.Value; }
            catch { return double.NaN; }
        }

        private static string SafeMode(FlexBase rig)
        {
            try { return rig?.Mode ?? ""; } catch { return ""; }
        }

        private static string SafeMicSource(FlexBase rig)
        {
            try { return rig?.MicSource ?? ""; } catch { return ""; }
        }

        private static bool SafePcAudio(FlexBase rig)
        {
            try { return rig?.PCAudio ?? false; } catch { return false; }
        }

        private static string SafeContentName(FlexBase rig)
        {
            try { return rig?.TxFilePlayer?.ContentName ?? ""; } catch { return ""; }
        }

        private static double SafeContentSeconds(FlexBase rig)
        {
            try { return rig?.TxFilePlayer?.ContentSeconds ?? 0; } catch { return 0; }
        }

        private static bool SafeReachedEnd(FlexBase rig)
        {
            try { return rig?.TxFilePlayer?.ReachedEnd ?? true; } catch { return true; }
        }
    }
}
