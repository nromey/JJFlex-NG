#nullable enable
using System;
using System.Diagnostics;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// The rules JJ Flexible adds on top of the radio's own, as the radio layer
    /// sees them: the TX band lockout (#1310) and the 60 m rules (#1161), judged
    /// by the application and asked for here.
    /// </summary>
    /// <remarks>
    /// <para><b>One judge.</b> The judgement lives in the application
    /// (<c>FreqOutHandlers.JudgeTransmitHere</c>, which holds the operator's
    /// licence), and this layer cannot see it, so the application hands the radio
    /// a way to ask (<see cref="OpenParms.JudgeTransmitHere"/>), exactly as it
    /// hands it the operator's callsign (#335). The doors (push to talk, the
    /// lock, the sends) and the radio's own chokepoints ask the same judge.</para>
    /// <para><b>Where it is asked</b> (#1307): the operator's doors (push to talk,
    /// the lock, the voice sends, recorder playback, the VOX doors) and, beside
    /// every <see cref="RefusedForNoCallsign"/> chokepoint except tune and the
    /// antenna tuner, the radio's admission boundary: transmit going on
    /// (<c>EnqueueKeyOn</c>), VOX or break-in going on, both forms of
    /// <c>SendCW</c>, the Fix tool's injected and spoken transmit checks, and
    /// <c>TransmitKillSwitch.RaiseCarrier</c> for MOX. So a route with no door of
    /// its own (the Fix tool) is refused too; SendCW(char) is guarded but has no
    /// caller today: there is no CW typing route in the app, and CW reaches the
    /// radio only through the message keys (KeyCommands.SendCWMessage). Tune, the
    /// antenna tuner (its door, its setter and its own queued key; ruled by Noel
    /// 2026-12-07, night question J9: "go back to tune's treatment"), the Fix
    /// tool's tune check and a tune carrier are never asked these (ruled 2026-11-18);
    /// Tune and a tune carrier are asked one 60 m rule of their own instead, the carrier
    /// outside every channel and the segment (J1, <see cref="TuneRulesVerdict"/>). An
    /// unkey, tune off, tuner off and VOX off are never refused. The Fix tool's
    /// injected and spoken checks, run into a locally declared dummy load, offer the
    /// operator a yes-or-no when the rules would refuse (ruled by Noel 2026-12-11,
    /// question J3); on Yes their one key is still asked at the check, the raise and
    /// <c>EnqueueKeyOn</c>, silently, and refused at none of them
    /// (<see cref="TransmitRulesAdmission"/>).</para>
    /// <para><b>A limit:</b> turning VOX or break-in on is judged at that moment
    /// only. Once either is on, the radio keys itself on voice or the key wherever
    /// it is tuned, and no chokepoint of ours sees that.</para>
    /// <para><b>When nothing was handed in</b> (a radio object built by a test,
    /// or by code that never sets the delegate), nothing is refused; and a judge
    /// that throws admits and is traced. That is how the lockout has always
    /// failed: open, never by refusing a key for a reason the operator cannot
    /// see.</para>
    /// </remarks>
    public partial class FlexBase
    {
        /// <summary>
        /// The verdict of the application's judge on transmitting now, with the
        /// 60 m rule asked or not (<paramref name="sixtyMeterRule"/>). No product
        /// caller passes false since repair round 4 of junk box batch 31 (the
        /// antenna tuner, which did, is no longer asked the rules at all); the
        /// flag is kept rather than changing the delegate's signature (the
        /// orchestrator's decision). Allowed when no judge was handed in, or it
        /// throws.
        /// </summary>
        public TransmitVerdict TransmitRulesVerdict(bool sixtyMeterRule)
        {
            var judge = Callouts?.JudgeTransmitHere;
            if (judge == null) return TransmitVerdict.Allowed;
            try { return judge(sixtyMeterRule); }
            catch (Exception ex)
            {
                Tracing.TraceLine("TransmitRules: the transmit rules could not be judged, so the key is admitted: "
                    + ex.Message, TraceLevel.Warning);
                return TransmitVerdict.Allowed;
            }
        }

        private long _lastRulesRefusalSpokenMs;

        /// <summary>
        /// The admission boundary's transmit-rules refusal (#1307, ruled by Noel
        /// 2026-11-26, question 7 of the 41-question sheet: the lockout asks on
        /// every route the callsign check asks on, except tune): null when
        /// <paramref name="what"/> may go ahead; otherwise its sentence,
        /// traced and spoken (throttled, so a held key or a burst of queued
        /// sends says it once). Asked only on the way ON, beside
        /// <see cref="RefusedForNoCallsign"/>, and never for tune.
        /// </summary>
        /// <param name="what">What would have keyed, for the trace.</param>
        /// <param name="sixtyMeterRule">Whether the 60 m rule is asked; no product caller passes false
        /// since repair round 4 (see <see cref="TransmitRulesVerdict"/>).</param>
        /// <param name="spokenPrefix">Said before the sentence where what is refused is not a
        /// transmission (turning VOX or break-in on).</param>
        internal string? TransmitRulesRefusal(string what, bool sixtyMeterRule = true, string? spokenPrefix = null)
            => TransmitRulesRefusalFor(TransmitRulesVerdict(sixtyMeterRule), what, spokenPrefix);

        /// <summary>
        /// <see cref="TransmitRulesRefusal"/>'s second half, for a verdict already in
        /// hand: null when <paramref name="verdict"/> admits; otherwise its sentence,
        /// traced and spoken (throttled) in exactly the words the chokepoints use. The
        /// Fix tool's declined transmit rules question says its refusal through this,
        /// with the verdict the question showed, so the operator's No is said in the
        /// stage's own words and never re-judged (repair round 6 of junk box batch 31).
        /// </summary>
        internal string? TransmitRulesRefusalFor(TransmitVerdict verdict, string what, string? spokenPrefix = null)
        {
            if (verdict.IsAllowed) return null;
            string sentence = verdict.RefusalSentence() ?? "";
            if (spokenPrefix != null) sentence = spokenPrefix + " " + sentence;
            Tracing.TraceLine("Refused by the transmit rules: " + what + " (lockout " + verdict.Lockout
                + ", 60 m " + verdict.SixtyMeter + ")", TraceLevel.Warning);
            long now = Environment.TickCount64;
            if (now - System.Threading.Interlocked.Read(ref _lastRulesRefusalSpokenMs) > 1500)
            {
                System.Threading.Interlocked.Exchange(ref _lastRulesRefusalSpokenMs, now);
                ScreenReaderOutput.Speak(sentence, Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical,
                    subject: Speech.SpeechSubject.TransmitKeyRefused);
            }
            return sentence;
        }

        /// <summary>
        /// Set only while the automatic tuner's own queued key runs
        /// (<see cref="KeyForTheTuner"/>), and read by <c>EnqueueKeyOn</c>, so that
        /// one key is not asked the transmit rules at all: the antenna tuner has
        /// tune's treatment (ruled by Noel 2026-12-07, night question J9; repair
        /// round 4 of junk box batch 31). Thread-static, like <c>t_keyAskedHere</c>,
        /// and set and cleared around the one synchronous assignment: the key is
        /// written on the queue's thread inside <c>WriteAtuStartIfCurrent</c>'s lock,
        /// so the marker cannot reach any other key. Never replace it with a field
        /// that outlives the assignment (<c>_atuKeyQueuedFor</c>,
        /// <c>FlexTunerOn</c>): both stay set for the whole ATU cycle, and a push to
        /// talk during the cycle would then skip the rules.
        /// </summary>
        [ThreadStatic] private static bool t_tunerKeySkipsTransmitRules;

        /// <summary>
        /// The automatic tuner's key: <c>Transmit = true</c>, the public setter,
        /// on purpose (so whatever that setter records for a key-down is recorded
        /// for the tuner's too), with the transmit rules left out of
        /// <c>EnqueueKeyOn</c>'s asks. The teardown and callsign asks stay. The
        /// marker is cleared even when the key throws.
        /// </summary>
        private void KeyForTheTuner()
        {
            t_tunerKeySkipsTransmitRules = true;
            try { Transmit = true; }
            finally { t_tunerKeySkipsTransmitRules = false; }
        }

        /// <summary>For tests: whether the tuner's marker is set on this thread.</summary>
        internal static bool TunerKeyMarkerSet => t_tunerKeySkipsTransmitRules;

        /// <summary>
        /// Set only while <c>TransmitKillSwitch.RaiseCarrier</c> writes the ONE key
        /// the operator said Yes to in the Fix tool (#1307, ruled by Noel
        /// 2026-12-11, question J3: a yes-or-no into a declared dummy load; repair
        /// round 5 of junk box batch 31), and read by <c>EnqueueKeyOn</c>, which then
        /// asks the transmit rules silently and does not refuse. Thread-static and
        /// set and cleared around that one synchronous assignment, as the tuner's
        /// marker is, so no other key, on this thread or another, can carry it.
        /// Unlike the tuner's marker it does not skip the ask: the judge is still
        /// consulted, and its verdict recorded for the check's audit line.
        /// </summary>
        [ThreadStatic] private static TransmitRulesAdmission? t_keyAdmittedPastTransmitRules;

        /// <summary>
        /// The raise's handle on that marker: set immediately before its one
        /// <c>Transmit = true</c> and cleared in a finally immediately after. Nothing
        /// else sets it.
        /// </summary>
        internal static TransmitRulesAdmission? KeyAdmittedPastTransmitRules
        {
            get => t_keyAdmittedPastTransmitRules;
            set => t_keyAdmittedPastTransmitRules = value;
        }

        /// <summary>
        /// <c>EnqueueKeyOn</c>'s question for the Fix tool's admitted key: false when
        /// this key carries no admission (it is then asked, and refused, as any key
        /// is); true after the judge has been consulted silently and its verdict
        /// recorded. Never speaks, never traces a refusal.
        /// </summary>
        private static bool AskedSilentlyForAdmittedKey(FlexBase rig)
        {
            TransmitRulesAdmission? yes = t_keyAdmittedPastTransmitRules;
            if (yes == null) return false;
            // The power setting is read here, with the verdict, because this is the
            // key (#1376): the audit line says "at the key", and the check's wait
            // for the radio to confirm comes after.
            yes.NoteAtTheKey(rig.TransmitRulesVerdict(sixtyMeterRule: true),
                             ChainChecks.FixerTransmitBoundary.ReadTransmitPowerWatts(rig, tuneCarrier: false),
                             ChainChecks.FixerTransmitBoundary.ReadPowerScale(rig));
            return true;
        }

        /// <summary><see cref="TransmitRulesRefusal"/> as yes or no, for a chokepoint.</summary>
        internal bool RefusedByTransmitRules(string what, bool sixtyMeterRule = true, string? spokenPrefix = null)
            => TransmitRulesRefusal(what, sixtyMeterRule, spokenPrefix) != null;
    }
}
