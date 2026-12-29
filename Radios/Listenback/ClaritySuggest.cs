using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using JJPortaudio;

namespace Radios.Listenback;

/// <summary>Which kind of recording the suggest pass measured. Said to the operator in phase 2 (DRAFT PROSE).</summary>
public enum ClaritySuggestSource
{
    /// <summary>An off-air listen-back take: what another ham would hear (#456).</summary>
    OffAirTake = 0,
    /// <summary>The radio's own slice recorder, the labelled stand-in for a radio that cannot hear itself off the air (#456, 2026-10-21).</summary>
    RadioRecorderStandIn = 1,
}

/// <summary>Why the suggest pass could not measure. No words here: phase 2 says each with its reason.</summary>
public enum ClaritySuggestRefusal
{
    None = 0,
    /// <summary>No take: the operator has to make one first.</summary>
    NoTake,
    NotPlayable,
    /// <summary>The take's mode has no speech render (anything but USB and LSB), so it cannot be measured.</summary>
    NoSpeechRender,
    TooLittleSpeech,
    PassbandHoldsNoBand,
    NoTransmitFilter,
    NoClaritySettings,
}

/// <summary>
/// What the radio was doing to the audio when the take was made, read from
/// the take's header (null where a take did not record a fact). Clarity acts
/// BEFORE the radio's processing, so a measurement of the take characterises
/// the whole chain, not the voice alone (#262's honesty constraint); phase 2
/// says so in one plain sentence with these facts.
/// </summary>
public sealed record RadioProcessingFacts(string Processor, string ProcessorLevel, string Compander,
    string CompanderLevel, string MicGain)
{
    public static RadioProcessingFacts Unknown { get; } = new(null, null, null, null, null);

    public static RadioProcessingFacts FromTake(TakeInspection take) => take == null ? Unknown :
        new(take.Get("processor"), take.Get("processor-level"), take.Get("compander"), take.Get("compander-level"), take.Get("mic-gain"));
}

/// <summary>
/// The suggest step's inputs besides the recording: the Clarity settings in
/// force now, and the operator's own audio to guard the proposal against (the
/// retained Check your audio microphone take, in phase 2), at its rate, with
/// the limiter's ceiling where one is on and, optionally, the renderer the
/// guard should use (phase 2: the audition twin's chain up to the limiter's
/// input).
/// </summary>
/// <param name="StageEnabled">
/// Whether JJ Clarity as a whole is on now (phase 2, item 6). The whole
/// stage's switch is separate from <see cref="ClaritySettings"/>, which holds
/// only the bands. With the stage off nothing is being added whatever the
/// bands say, so the rule and the guard judge against
/// <see cref="EffectiveCurrent"/>.
/// </param>
public sealed record ClaritySuggestInput(
    ClaritySettings Current,
    float[] RetainedAudio = null,
    int RetainedRate = 0,
    double? LimiterCeilingDbfs = null,
    Func<ClaritySettings, float[]> Render = null,
    bool StageEnabled = true)
{
    /// <summary>
    /// The renderer the brightness solve builds its lift model from
    /// (2026-11-26): the operator's audio with a Clarity setting, at JJ
    /// Clarity's OUTPUT, so the added path is exactly proportional to the
    /// high band's weight (<see cref="ClarityLiftModel"/>). Phase 2 passes the
    /// audition twin's chain up to Clarity, the compressor and the limiter
    /// left out. Null: <see cref="Render"/> when given (the compressor then
    /// bends the prediction a little), else Clarity alone.
    /// </summary>
    public Func<ClaritySettings, float[]> SolveRender { get; init; }

    /// <summary>
    /// JJ Clarity as the take was made (#1539), where that is known:
    /// <see cref="ClaritySuggest.FromTake"/> reads it from the take's own
    /// header (<see cref="ClarityOfTake"/>). Only an in-memory measurement
    /// can use the current setting in the absence of a recorded one.
    /// </summary>
    public ClaritySettings MadeWith { get; init; }

    /// <summary>
    /// The settings a suggestion is counted up from: what the take was made
    /// with, because the shortfall it measured is what was left with THOSE in
    /// force. So measuring one take twice gives one answer, whatever was kept
    /// in between.
    /// </summary>
    public ClaritySettings Basis => MadeWith ?? EffectiveCurrent;

    /// <summary>
    /// The settings as they act now: <see cref="Current"/> while the stage is
    /// on; with the stage off, the same bands each read as off. An off band's
    /// mix counts as zero, and its stored tune, drive, mix and harmonics are
    /// kept exactly (phase 1's repair 2, the orchestrator's ruling, applied to
    /// the whole switch as it is to a band's own): so a proposal made with
    /// the stage off proposes each band on from zero, never below a stored
    /// drive. A band it does not propose is left as it reads here (#1566;
    /// <see cref="ClarityProposal.LeftAs"/>).
    /// </summary>
    public ClaritySettings EffectiveCurrent
    {
        get
        {
            var current = Current ?? ClaritySettings.Default;
            return StageEnabled ? current
                : new ClaritySettings(current.High.WithEnabled(false), current.Low.WithEnabled(false));
        }
    }
}

/// <summary>
/// The suggest step's result: the measurement, the proposal, the peak
/// guard's work and the facts it rests on.
/// </summary>
/// <remarks>
/// <para><b>Nothing is keepable until the guard has run</b> (repair 1, B2).
/// <see cref="Proposal"/> is the rule's raw proposal, for analysis and for
/// saying what was found; it is never the thing an operator keeps. The only
/// road to a keepable offer is <see cref="TryGetGuardedOffer"/>, which
/// answers false when no retained audio was given (<see cref="Guard"/> is
/// null: phase 2 says a recording of the operator's voice is needed) and when
/// the guarded proposal changes nothing (withdrawn, or nothing was
/// proposed).</para>
/// </remarks>
public sealed record ClaritySuggestResult(
    bool Available,
    ClaritySuggestRefusal Refusal,
    ClaritySuggestSource Source,
    RadioProcessingFacts Radio,
    LongTermSpectrum Spectrum,
    ClarityProposal Proposal,
    ClarityGuardResult Guard)
{
    /// <summary>
    /// The proposal the guard was given: the rule's, with its brightness
    /// SOLVED from the operator's own recording (2026-11-26): the high band's
    /// drive and mix that bring the measured region's predicted lift to the
    /// shortfall. Null when no recording was given; then it is the rule's
    /// <see cref="Proposal"/> unchanged.
    /// </summary>
    public ClarityProposal Solved { get; init; }

    /// <summary>What the brightness offer is predicted to lift, and why it may fall short (2026-11-26). Null when nothing was solved: no recording, no brightness shortfall, or the recording held no speech to build the model from; also null when the band was at the rule's most from the tune first tried and no useful lower stop was refused by the peak guard (with one refused, it carries that refusal: repair 3, 2026-12-07).</summary>
    public ClarityLiftPrediction Prediction { get; init; }

    /// <summary>
    /// The starting frequency first tried did not close the brightness
    /// shortfall, and no lower one was tried because the operator has changed
    /// theirs since the take (#1566). Said, so that "the most" is not heard as
    /// the most at any starting frequency.
    /// </summary>
    public bool LowerTunesNotTried { get; init; }

    public bool GuardRan => Guard != null;

    /// <summary>True only when the guard has run and its proposal changes something: the one state in which Keep may be offered.</summary>
    public bool CanKeep => Guard != null && Guard.Proposal != null && !Guard.Proposal.IsNothing;

    /// <summary>
    /// The guarded proposal, when there is one to keep. False, with
    /// <paramref name="offer"/> null, when the guard has not run or its
    /// proposal changes nothing. Never returns the raw <see cref="Proposal"/>.
    /// </summary>
    public bool TryGetGuardedOffer(out ClarityProposal offer)
    {
        offer = CanKeep ? Guard.Proposal : null;
        return offer != null;
    }
}

/// <summary>
/// The "listen to my voice and suggest" pass's analysis as ONE STEP (Sprint
/// 49 Track J, J3, #736): an input (a recording and the current settings), an
/// output (the measurement, the proposal, the facts it rests on). No UI, no
/// radio, no audio device; it never keys anything and changes nothing. Built
/// so #152's convergence loop can call it later; that loop is not built here.
/// </summary>
public static class ClaritySuggest
{
    /// <summary>Measure an off-air listen-back take and propose.</summary>
    public static ClaritySuggestResult FromTake(string directory, ClaritySuggestInput input, bool reuseRender = false)
    {
        input ??= new ClaritySuggestInput(ClaritySettings.Default);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            return Refused(ClaritySuggestRefusal.NoTake, ClaritySuggestSource.OffAirTake, RadioProcessingFacts.Unknown, null);
        var take = TakeReader.Inspect(directory);
        var radio = RadioProcessingFacts.FromTake(take);
        input = input with { MadeWith = ClarityOfTake.Read(take.Get("pc-chain"), input.Current) };
        var spectrum = LongTermSpectrumMeter.MeasureTake(directory, reuseRender);
        if (spectrum.Available && input.MadeWith == null)
            return Refused(ClaritySuggestRefusal.NoClaritySettings, ClaritySuggestSource.OffAirTake, radio, spectrum);
        return Finish(spectrum, ClaritySuggestSource.OffAirTake, radio, input);
    }

    /// <summary>
    /// Measure any recording already in memory (the radio's own recorder, in
    /// phase 2): its keyed spans, at its rate, inside the transmit filter it was
    /// made through.
    /// </summary>
    public static ClaritySuggestResult FromAudio(float[] samples, IReadOnlyList<TakeSpan> spans, int rate,
        double filterLow, double filterHigh, ClaritySuggestSource source, RadioProcessingFacts radio, ClaritySuggestInput input)
    {
        input ??= new ClaritySuggestInput(ClaritySettings.Default);
        radio ??= RadioProcessingFacts.Unknown;
        if (samples == null || samples.Length == 0) return Refused(ClaritySuggestRefusal.NoTake, source, radio, null);
        var spectrum = spans == null
            ? LongTermSpectrumMeter.Measure(samples, rate, filterLow, filterHigh)
            : LongTermSpectrumMeter.Measure(samples, spans, rate, filterLow, filterHigh);
        return Finish(spectrum, source, radio, input);
    }

    private static ClaritySuggestResult Finish(LongTermSpectrum spectrum, ClaritySuggestSource source,
        RadioProcessingFacts radio, ClaritySuggestInput input)
    {
        if (!spectrum.Available) return Refused(Map(spectrum.Refusal), source, radio, spectrum);
        var now = input.Current ?? ClaritySettings.Default;
        var proposal = ClarityProposalRule.Propose(spectrum, input.Basis).LeavingTheRestAs(now, input.EffectiveCurrent);
        ClarityGuardResult guard = null;
        ClarityProposal solved = null;
        ClarityLiftPrediction prediction = null;
        bool lowerNotTried = false;
        if (input.RetainedAudio != null && input.RetainedAudio.Length > 0 && (input.RetainedRate > 0 || input.Render != null))
        {
            int rate = input.RetainedRate > 0 ? input.RetainedRate : (int)ClarityDesign.DesignRate;
            float low = (float)spectrum.PassbandLowHz, high = (float)spectrum.PassbandHighHz;
            var audio = input.RetainedAudio;
            var solveRender = input.SolveRender ?? input.Render ?? (s => ClarityPeakGuard.RenderClarityOnly(audio, rate, s, low, high));
            var live = input.EffectiveCurrent;
            // The guard judges the very pair Keep writes: a fullness that is set
            // already is the operator's own before it is rendered. A brightness
            // that is set already is known only after its solve, and is put right below.
            ClarityGuardResult GuardOf(ClarityProposal p)
            {
                p = p with { Current = live };
                var kept = p.WithoutWhatIsSetAlready(live);
                return ClarityPeakGuard.Apply(kept.ProposesBrightness == p.ProposesBrightness ? kept : p,
                    audio, rate, low, high, input.LimiterCeilingDbfs, input.Render);
            }

            var (context, first) = SolveBrightness(proposal, live.High, solveRender, rate, low, high);
            solved = first.Proposal;
            guard = GuardOf(solved);
            prediction = first.Predict(guard);
            if (context != null && !(first.Offered && prediction is { ClosesTheShortfall: true }))
            {
                // A take records whole hertz, so half a hertz apart is the same starting frequency.
                if (proposal.Current.High.AddsNothing || Math.Abs(proposal.Current.High.TuneHz - now.High.TuneHz) <= 0.5f)
                    (solved, guard, prediction) = TryLowerTunes(context, first, solved, guard, prediction, GuardOf);
                else lowerNotTried = context.LowerStops().Any();
            }
            var offer = guard.Proposal.WithoutWhatIsSetAlready(live);
            // Judged again when the fullness stays, beside a brightness a little
            // under the one judged. Nothing was reduced then: a brightness once
            // reduced is never that near the one in use.
            guard = offer.IsNothing || offer.Proposed.Equals(guard.Proposal.Proposed) ? guard with { Proposal = offer } : GuardOf(offer);
        }
        return new ClaritySuggestResult(true, ClaritySuggestRefusal.None, source, radio, spectrum, proposal, guard)
        {
            Solved = solved,
            Prediction = prediction,
            LowerTunesNotTried = lowerNotTried,
        };
    }

    /// <summary>One brightness solve's outcome, at one starting frequency: the proposal to guard, and what is needed to predict the guarded offer's lift.</summary>
    private sealed class BrightnessSolve
    {
        public ClarityProposal Proposal;
        public ClarityLiftModel Model;
        public int[] Region, Middle;
        public ClarityBrightnessSolve.Solved Solution;
        public bool Offered;
        /// <summary>The starting frequency this solve is for, Hz.</summary>
        public float TuneHz;

        /// <summary>The most this tune could lift, dB: the solve's, or zero when the band was already at the top of both ranges here and nothing was solved.</summary>
        public double MostLiftDb => Model == null ? 0.0 : Solution.MostLiftDb;

        /// <summary>The prediction for the offer the guard left, or null when nothing was solved.</summary>
        public ClarityLiftPrediction Predict(ClarityGuardResult guard)
        {
            if (Model == null || Region.Length == 0) return null;
            double shortfall = Proposal.PresenceShortfallDb;
            int lowHz = Region.Min(), highHz = Region.Max();
            if (!Offered)
                return new ClarityLiftPrediction(shortfall, 0.0, 0.0, Solution.MostLiftDb, ClarityLiftLimit.Ranges, lowHz, highHz) { TuneHz = TuneHz, TunesTried = new[] { TuneHz } };
            var kept = guard?.Proposal ?? Proposal;
            // Withdrawn: nothing is added, so nothing is lifted (at another tune the band in force is not on this model's curve).
            double lift = kept.ProposesBrightness ? Model.LiftDb(Region, Middle, ClarityLiftModel.Weight(kept.Proposed.High)) : 0.0;
            bool reaches = lift >= shortfall - ClarityBrightnessSolve.ClosedWithinDb;
            var limit = reaches ? ClarityLiftLimit.None
                : kept.Brightness == ClarityJudgement.WithdrawnByPeakGuard || (guard != null && guard.Reduced) ? ClarityLiftLimit.PeakGuard
                : ClarityLiftLimit.Ranges;
            return new ClarityLiftPrediction(shortfall, lift, Solution.LiftDb, Solution.MostLiftDb, limit, lowHz, highHz) { TuneHz = TuneHz, TunesTried = new[] { TuneHz } };
        }
    }

    /// <summary>
    /// What every brightness solve of one pass shares: the rule's proposal,
    /// the band in force and the shape first offered, the region and middle
    /// measured, the weight in force, and the renders of the operator's own
    /// recording at the settings in force and with the high band adding
    /// nothing (each made once, when first needed).
    /// </summary>
    private sealed class BrightnessContext
    {
        public ClarityProposal Rule;
        public ClarityBand Current, Live, Shape;
        public int[] Region, Middle;
        public double WeightInForce;
        public Func<ClaritySettings, float[]> Render;
        public int Rate;
        public float Low, High;
        private float[] _inForce, _dry;

        public float[] InForce() => _inForce ??= Render(Rule.Current);

        /// <summary>The recording with the high band adding nothing and everything else as in force: the in-force render itself when the band adds nothing now.</summary>
        public float[] Dry() => _dry ??= WeightInForce > 0 ? Render(Rule.Current.WithHigh(Current.WithEnabled(false))) : InForce();

        /// <summary>
        /// The lower starting frequencies to try (S7): the presence region's
        /// own stops, the third-octave centres the rule already chooses a tune
        /// from, below the tune first tried as it is applied (a tune clamped to
        /// the transmit filter starts where it is applied), highest first.
        /// </summary>
        public IEnumerable<int> LowerStops()
        {
            float applied = ClarityDesign.ApplyHighTune(Shape.TuneHz, Shape.Harmonics, ClarityDesign.Ceiling(High, (uint)Rate));
            return Region.Where(hz => hz < applied - 0.5f && hz >= ClaritySettings.HighTuneMinHz).OrderByDescending(hz => hz);
        }
    }

    /// <summary>
    /// Solve the brightness proposal from the operator's own recording
    /// (2026-11-26) at the tune first tried: the band's own when it is on, the
    /// rule's when it is off. Two renders build a <see cref="ClarityLiftModel"/>,
    /// and <see cref="ClarityBrightnessSolve"/> finds the high band's drive and
    /// mix whose predicted lift closes the shortfall, or the most it can. The
    /// fullness band is the rule's, unchanged. When the brightness is not
    /// short, or the model cannot be built (no speech in the recording), the
    /// rule's proposal is returned as it is, with no context (nothing lower can
    /// be tried either). A band at the top of both ranges is left as set here,
    /// with a context, so a lower starting frequency can still be tried (S7).
    /// </summary>
    private static (BrightnessContext Context, BrightnessSolve First) SolveBrightness(ClarityProposal proposal, ClarityBand live, Func<ClaritySettings, float[]> render, int rate, float low, float high)
    {
        var result = new BrightnessSolve { Proposal = proposal };
        if (!(proposal.PresenceShortfallDb >= ClarityProposalRule.PresenceThresholdDb)) return (null, result);
        if (proposal.Brightness is not (ClarityJudgement.Proposed or ClarityJudgement.AtTheRulesMost)) return (null, result);

        var current = proposal.Current.High;
        // The shape offered: the rule's tune and the stored harmonics (a band in force keeps its own tune).
        var shape = proposal.Brightness == ClarityJudgement.Proposed ? proposal.Proposed.High : proposal.LeftAs.High;
        result.TuneHz = shape.TuneHz;
        double k0 = ClarityLiftModel.Weight(current);
        var region = proposal.Deviations.Where(d => d.NominalHz >= ClarityProposalRule.PresenceLowHz && d.NominalHz <= ClarityProposalRule.PresenceHighHz)
            .Select(d => d.NominalHz).ToArray();
        var middle = proposal.Deviations.Where(d => d.NominalHz >= ClarityProposalRule.MiddleLowHz && d.NominalHz <= ClarityProposalRule.MiddleHighHz)
            .Select(d => d.NominalHz).ToArray();
        bool atMost = !(k0 < 1.0 - 1e-9);
        if (atMost) result.Proposal = proposal with { Brightness = ClarityJudgement.AtTheRulesMost, Proposed = proposal.Proposed.WithHigh(proposal.LeftAs.High) };
        if (region.Length == 0 || middle.Length == 0) return (null, result);
        result.Region = region; result.Middle = middle;
        var context = new BrightnessContext
        {
            Rule = proposal, Current = current, Live = live, Shape = shape, Region = region, Middle = middle, WeightInForce = Math.Min(1.0, k0),
            Render = render, Rate = rate, Low = low, High = high,
        };
        if (atMost) return (context, result);

        var full = render(proposal.Current.WithHigh(new ClarityBand(true, shape.TuneHz, ClaritySettings.DriveMaxDb, ClaritySettings.MixMaxPercent, shape.Harmonics)));
        var model = k0 > 0 && (shape.TuneHz != current.TuneHz || shape.Harmonics != current.Harmonics)
            ? ClarityLiftModel.BuildAtAnotherTune(context.InForce(), context.Dry(), full, k0, rate, low, high)
            : ClarityLiftModel.Build(context.InForce(), full, k0, rate, low, high);
        if (model == null) return (null, result);
        Judge(result, context, model, shape);
        return (context, result);
    }

    /// <summary>Solve one tune's model and say what it offers: the solved band, the band as it is when that is all it can do, or that it cannot lift the region measurably.</summary>
    private static void Judge(BrightnessSolve result, BrightnessContext context, ClarityLiftModel model, ClarityBand shape)
    {
        var proposal = context.Rule;
        // The model measures from the take. The levers start at today's
        // drive and cannot go below today's mix in force.
        var solution = ClarityBrightnessSolve.Solve(model, context.Region, context.Middle,
            context.Live, shape, proposal.PresenceShortfallDb);
        result.Model = model; result.Solution = solution;
        if (solution.MostLiftDb < ClarityBrightnessSolve.LeastUsefulLiftDb)
            result.Proposal = proposal with { Brightness = ClarityJudgement.CannotLiftItMeasurably, Proposed = proposal.Proposed.WithHigh(proposal.LeftAs.High) };
        else if (solution.Band.Equals(context.Current))
            result.Proposal = proposal with { Brightness = ClarityJudgement.AtTheRulesMost, Proposed = proposal.Proposed.WithHigh(proposal.LeftAs.High) };
        else
        {
            result.Proposal = proposal with { Brightness = ClarityJudgement.Proposed, Proposed = proposal.Proposed.WithHigh(solution.Band) };
            result.Offered = true;
        }
    }

    /// <summary>
    /// The same solve at a lower starting frequency (S7): the model from the
    /// in-force render, the dry render and one render of the band at weight
    /// one at <paramref name="tuneHz"/>, the stored drive and harmonics kept,
    /// the drive and mix in force still the floors. Null when the recording
    /// holds no speech to build it from.
    /// </summary>
    private static BrightnessSolve SolveAtLowerTune(BrightnessContext context, float tuneHz)
    {
        var shape = new ClarityBand(true, tuneHz, context.Shape.DriveDb, context.Shape.MixPercent, context.Shape.Harmonics);
        var full = context.Render(context.Rule.Current.WithHigh(new ClarityBand(true, tuneHz, ClaritySettings.DriveMaxDb, ClaritySettings.MixMaxPercent, shape.Harmonics)));
        var model = ClarityLiftModel.BuildAtAnotherTune(context.InForce(), context.Dry(), full, context.WeightInForce, context.Rate, context.Low, context.High);
        if (model == null) return null;
        var result = new BrightnessSolve { Proposal = context.Rule, Region = context.Region, Middle = context.Middle, TuneHz = tuneHz };
        Judge(result, context, model, shape);
        return result;
    }

    /// <summary>
    /// When the tune first tried cannot close the shortfall (S7, Noel,
    /// 2026-12-07): try each lower stop, highest first, each predicted the
    /// same way and passed through the peak guard. The first that closes the
    /// shortfall is offered; when none does, the one whose guarded offer lifts
    /// most is offered if it lifts at least <see cref="ClarityBrightnessSolve.LeastUsefulLiftDb"/>
    /// more than the tune first tried can (a lower starting frequency for a
    /// change nobody could hear is not worth naming). Otherwise the first
    /// tune's outcome stands, and nothing it decided changes.
    /// </summary>
    /// <remarks>
    /// When the tune first tried cannot lift the region measurably and
    /// nothing lower is offered, there are two different reasons, and the
    /// prediction carries which (Codex's B2, repaired 2026-12-07):
    /// <list type="bullet">
    /// <item>No tune tried can lift it measurably (S6): the pass cannot help,
    /// and <see cref="ClarityLiftPrediction.MostLiftDb"/> is the most any tune
    /// tried could do, under half a decibel.</item>
    /// <item>A lower stop could, but the peak guard refused its offer
    /// (withdrew it, or turned it down below a measurable lift): the peaks,
    /// not the voice, stopped it. The prediction names that stop
    /// (<see cref="ClarityLiftPrediction.RefusedLowerTuneHz"/>), what its
    /// offer would have lifted, the most any tune could lift, and
    /// <see cref="ClarityLiftLimit.PeakGuard"/> as the limit.</item>
    /// </list>
    /// Either way the guard's refusal stands exactly as it was: the result
    /// keeps the first tune's proposal and guard, so nothing is offered and
    /// nothing changes. Only what is SAID differs.
    /// <para>The same refusal from a tune first tried at the rule's most
    /// (<see cref="ClarityJudgement.AtTheRulesMost"/>: the band already at the
    /// top of both ranges there) is carried the same way (repair 3,
    /// 2026-12-07): the prediction is made for it when the first tune made
    /// none, with <see cref="ClarityLiftPrediction.MostAtFirstTuneDb"/> zero,
    /// and the refused stop, its lift, the most and the peak guard as the
    /// limit. With no useful lower stop refused, nothing about it changes.</para>
    /// </remarks>
    private static (ClarityProposal Solved, ClarityGuardResult Guard, ClarityLiftPrediction Prediction) TryLowerTunes(BrightnessContext context,
        BrightnessSolve first, ClarityProposal solved, ClarityGuardResult guard, ClarityLiftPrediction prediction,
        Func<ClarityProposal, ClarityGuardResult> guardOf)
    {
        var tried = new List<float> { first.TuneHz };
        double mostAnywhere = first.MostLiftDb;
        (BrightnessSolve Solve, ClarityGuardResult Guard, ClarityLiftPrediction Prediction)? pick = null;
        // The lower stop whose offer the guard refused (withdrawn, or left under a measurable lift), the one that would have lifted most.
        (float TuneHz, double LiftDb)? refused = null;
        foreach (int stop in context.LowerStops())
        {
            var alt = SolveAtLowerTune(context, stop);
            tried.Add(stop);
            if (alt == null) continue;
            mostAnywhere = Math.Max(mostAnywhere, alt.MostLiftDb);
            if (!alt.Offered) continue;
            var g = guardOf(alt.Proposal);
            var p = g.Proposal.ProposesBrightness ? alt.Predict(g) : null;
            // An offer is made only from a measurable lift; the guard took it below one, or withdrew it.
            if ((p == null || p.PredictedLiftDb < ClarityBrightnessSolve.LeastUsefulLiftDb) && (refused == null || alt.Solution.LiftDb > refused.Value.LiftDb))
                refused = (stop, alt.Solution.LiftDb);
            if (p == null) continue;   // the guard withdrew it here too
            if (pick == null || p.PredictedLiftDb > pick.Value.Prediction.PredictedLiftDb) pick = (alt, g, p);
            if (p.ClosesTheShortfall) { pick = (alt, g, p); break; }   // the highest stop that closes it
        }

        bool firstKept = first.Offered && guard.Proposal.ProposesBrightness;
        double firstLift = firstKept ? prediction?.PredictedLiftDb ?? 0.0 : 0.0;
        if (pick is { } chosen && chosen.Prediction.PredictedLiftDb >= ClarityBrightnessSolve.LeastUsefulLiftDb
            && (chosen.Prediction.ClosesTheShortfall || chosen.Prediction.PredictedLiftDb >= firstLift + ClarityBrightnessSolve.LeastUsefulLiftDb))
        {
            return (chosen.Solve.Proposal, chosen.Guard, chosen.Prediction with
            {
                LoweredFromTuneHz = first.TuneHz, MostAtFirstTuneDb = first.MostLiftDb, TunesTried = tried,
            });
        }
        // At the rule's most from the tune first tried (the band already at the top of both ranges there, so no model was
        // built and no prediction made), a lower stop could lift measurably, and the peak guard refused it (Codex's note on
        // recheck 2, repaired 2026-12-07 as repair 3): the same two facts as B2, carried the same way, so the report can say
        // the peaks stopped it. Nothing offered, nothing changed: the first tune's proposal and guard stand.
        if (first.Proposal.Brightness == ClarityJudgement.AtTheRulesMost && refused is { } atMost && mostAnywhere >= ClarityBrightnessSolve.LeastUsefulLiftDb)
        {
            var basis = prediction ?? new ClarityLiftPrediction(context.Rule.PresenceShortfallDb, 0.0, 0.0, first.MostLiftDb, ClarityLiftLimit.Ranges,
                context.Region.Min(), context.Region.Max()) { TuneHz = first.TuneHz };
            return (solved, guard, basis with
            {
                TunesTried = tried, Limit = ClarityLiftLimit.PeakGuard, PredictedLiftDb = 0.0, MostLiftDb = mostAnywhere, MostAtFirstTuneDb = first.MostLiftDb,
                RefusedLowerTuneHz = atMost.TuneHz, RefusedLowerLiftDb = atMost.LiftDb,
            });
        }
        if (prediction != null)
        {
            prediction = prediction with { TunesTried = tried };
            if (first.Proposal.Brightness == ClarityJudgement.CannotLiftItMeasurably)
            {
                // No tune tried can lift it measurably: the most any could do is the figure the pass says (S6).
                if (mostAnywhere < ClarityBrightnessSolve.LeastUsefulLiftDb)
                    prediction = prediction with { MostLiftDb = mostAnywhere };
                // A lower stop could, and the peak guard refused it (Codex's B2): the peaks stopped it, not the voice. Said as such; nothing offered.
                else if (refused is { } r)
                    prediction = prediction with
                    {
                        Limit = ClarityLiftLimit.PeakGuard, MostLiftDb = mostAnywhere, MostAtFirstTuneDb = first.MostLiftDb,
                        RefusedLowerTuneHz = r.TuneHz, RefusedLowerLiftDb = r.LiftDb,
                    };
            }
        }
        return (solved, guard, prediction);
    }

    private static ClaritySuggestResult Refused(ClaritySuggestRefusal why, ClaritySuggestSource source,
        RadioProcessingFacts radio, LongTermSpectrum spectrum) =>
        new(false, why, source, radio, spectrum, null, null);

    private static ClaritySuggestRefusal Map(LongTermSpectrumRefusal r) => r switch
    {
        LongTermSpectrumRefusal.NotPlayable => ClaritySuggestRefusal.NotPlayable,
        LongTermSpectrumRefusal.NoSpeechRender => ClaritySuggestRefusal.NoSpeechRender,
        LongTermSpectrumRefusal.PassbandHoldsNoBand => ClaritySuggestRefusal.PassbandHoldsNoBand,
        LongTermSpectrumRefusal.NoTransmitFilter => ClaritySuggestRefusal.NoTransmitFilter,
        _ => ClaritySuggestRefusal.TooLittleSpeech,
    };
}
