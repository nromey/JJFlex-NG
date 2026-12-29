using System;
using System.Collections.Generic;
using System.Linq;
using JJPortaudio;

namespace Radios.Listenback;

/// <summary>One band's place against the reference: the voice's share and the reference's share of the in-passband power, dB, and the difference.</summary>
public sealed record BandDeviation(int NominalHz, double MeasuredDb, double ReferenceDb)
{
    /// <summary>Positive: the voice has more of this band than the reference does.</summary>
    public double DeviationDb => MeasuredDb - ReferenceDb;
}

/// <summary>What the rule concluded about one band of Clarity. No words here: the reader chooses the sentence.</summary>
public enum ClarityJudgement
{
    /// <summary>The region is short of the reference by at least the threshold: a setting is proposed.</summary>
    Proposed = 0,
    /// <summary>The region is within the threshold of the reference, or above it: nothing is needed. Saying so is a result.</summary>
    AlreadyEnough,
    /// <summary>The take's transmit filter holds too little of the region (or of the middle it is judged against) to judge.</summary>
    RegionOutsidePassband,
    /// <summary>A setting would be proposed, but the band is already at or above the rule's most: it is left exactly as the operator set it. The region IS short: this is never "nothing needed" (repair 3, 2026-12-07). When the solve judged it, at the starting frequency first tried, a useful lower one the peak guard refused is on the prediction (<see cref="ClarityLiftPrediction.LowerTuneRefusedByPeakGuard"/>).</summary>
    AtTheRulesMost,
    /// <summary>A setting was proposed, and the peak guard took it back: even reduced, it put more samples over full scale (or past the limiter's ceiling) than the operator's audio has now.</summary>
    WithdrawnByPeakGuard,
    /// <summary>
    /// The region is short, but rendering the operator's own recording shows
    /// the high band cannot lift it measurably even at the most its ranges
    /// allow (under <see cref="ClarityBrightnessSolve.LeastUsefulLiftDb"/>):
    /// nothing is proposed (2026-11-26). Only the solve, which has a
    /// recording, can judge this; the rule alone never does. It is judged at
    /// the starting frequency first tried: whether any lower one could, and
    /// whether the peak guard refused it, is on the prediction
    /// (<see cref="ClarityLiftPrediction.LowerTuneRefusedByPeakGuard"/>).
    /// </summary>
    CannotLiftItMeasurably,
    /// <summary>
    /// The take is short, and the band as it is set NOW is already at least
    /// what would be offered: it was turned up since the take, by Keep or by
    /// hand (#1566). Nothing to keep, and only a new take can say whether it
    /// is enough.
    /// </summary>
    AlreadySetSinceTheTake,
}

/// <summary>
/// The suggest pass's proposal (Sprint 49 Track J, J3): the Clarity settings
/// it proposes, whether it proposes anything, and every fact it rests on. It
/// is a PROPOSAL: nothing here applies it (never auto-apply, #262).
/// </summary>
public sealed record ClarityProposal(
    ClaritySettings Current,
    ClaritySettings Proposed,
    ClarityJudgement Brightness,
    ClarityJudgement Fullness,
    double PresenceShortfallDb,
    double FullnessShortfallDb,
    double MiddleDeviationDb,
    IReadOnlyList<BandDeviation> Deviations)
{
    /// <summary>
    /// What a band this pass proposes nothing for is LEFT AS (#1539, #1566):
    /// as it acts now. With JJ Clarity on that is the operator's own setting,
    /// its switch included; with it off the band is off, its figures kept, so
    /// Keep, which switches JJ Clarity on, never starts a band that was not
    /// suggested (ruled by Noel, 2026-12-28). Apart from
    /// <see cref="Current"/>, which is what the measurement is counted up from
    /// and reads a band that was adding nothing as off. The same as
    /// <see cref="Current"/> until <see cref="LeavingTheRestAs"/> says otherwise.
    /// </summary>
    public ClaritySettings LeftAs { get => _leftAs ?? Current; private init => _leftAs = value; }
    private readonly ClaritySettings _leftAs;

    /// <summary>
    /// This proposal with every band it proposes nothing for left as it acts
    /// now: <paramref name="live"/>, every band off with the stage off
    /// (<see cref="ClaritySuggestInput.EffectiveCurrent"/>).
    /// <paramref name="now"/> is the same settings as they are stored.
    /// </summary>
    public ClarityProposal LeavingTheRestAs(ClaritySettings now, ClaritySettings live) => this with
    {
        LeftAs = live,
        Proposed = new ClaritySettings(
            ProposesBrightness ? Offer(Current.High, Proposed.High, now.High, live.High) : live.High,
            ProposesFullness ? Offer(Current.Low, Proposed.Low, now.Low, live.Low) : live.Low),
    };

    /// <summary>
    /// This proposal with every offer that <paramref name="live"/> already is
    /// said as that (<see cref="ClarityJudgement.AlreadySetSinceTheTake"/>)
    /// and left as it is. Under one percent more amount, the finest step the
    /// solve offers, is the same setting.
    /// </summary>
    public ClarityProposal WithoutWhatIsSetAlready(ClaritySettings live)
    {
        static bool Is(ClarityBand offer, ClarityBand live) =>
            !live.AddsNothing && offer.WithMix(live.MixPercent).Equals(live) && offer.MixPercent - live.MixPercent < 1f;
        var p = this;
        if (ProposesBrightness && Is(Proposed.High, live.High))
            p = p with { Brightness = ClarityJudgement.AlreadySetSinceTheTake, Proposed = p.Proposed.WithHigh(live.High) };
        if (ProposesFullness && Is(Proposed.Low, live.Low))
            p = p with { Fullness = ClarityJudgement.AlreadySetSinceTheTake, Proposed = p.Proposed.WithLow(live.Low) };
        return p;
    }

    // The take supplies the amount to aim for. The operator supplies the
    // sound. Keep the rule's initial tune only when the band added nothing in
    // the take and adds nothing today; a tune in use today is the operator's.
    private static ClarityBand Offer(ClarityBand measured, ClarityBand proposed, ClarityBand now, ClarityBand live) =>
        now.WithEnabled(true).WithTune(measured.AddsNothing && live.AddsNothing ? proposed.TuneHz : now.TuneHz)
            .WithMix(proposed.MixPercent);

    public bool ProposesBrightness => Brightness == ClarityJudgement.Proposed;
    public bool ProposesFullness => Fullness == ClarityJudgement.Proposed;

    /// <summary>
    /// True when the proposal changes nothing. NOT the same as "your voice
    /// needs no more Clarity": a band left at the rule's most, withdrawn by
    /// the peak guard or unable to lift measurably is short and changes
    /// nothing too (repair 3, 2026-12-07, Codex's B3). The report says
    /// "nothing needed" only from the final outcome's judgements, when no band
    /// was found short (<c>ClaritySuggestFlow.NoBandShort</c>).
    /// </summary>
    public bool IsNothing => !ProposesBrightness && !ProposesFullness;
}

/// <summary>
/// The proposal rule (Sprint 49 Track J, J3, #736): from where a voice's
/// long-term spectrum sits against <see cref="ReferenceSpeechSpectrum"/>
/// inside the transmit filter, propose JJ Clarity settings. Deterministic, a
/// pure function. It proposes ONLY Clarity settings (the default of question
/// 2; #152: "Leave TX EQ alone").
/// </summary>
/// <remarks>
/// <para><b>The comparison.</b> The bands both spectra cover inside the
/// passband are taken; each spectrum is normalised over exactly those bands;
/// the deviation of each band is the voice's level minus the reference's.
/// Three regions are read: the MIDDLE (500 Hz to 1.25 kHz), the PRESENCE
/// region (1.6 to 3.15 kHz, where #736's plan and the per-take analysis place
/// presence), and the FULLNESS region (160 to 315 Hz).</para>
/// <para><b>Brightness</b> (the high band): the presence shortfall is the
/// middle's deviation minus the presence region's, in dB, each region's
/// deviation taken in power (<see cref="RegionDeviationDb"/>). At or above
/// <see cref="PresenceThresholdDb"/> the high band is proposed on; its tune
/// is the centre of the lowest presence band that is short by the threshold;
/// its mix is the current mix (zero when the band is off) plus
/// <see cref="BrightnessMixPerDb"/> per dB of shortfall, between
/// <see cref="MixFloorPercent"/> and <see cref="BrightnessMixMostPercent"/>.
/// The drive and harmonic choice are ALWAYS the operator's stored ones,
/// whether the band is on, off or at zero mix (repair 2, the orchestrator's
/// ruling: an off band's drive and harmonics are still his choices); only
/// turning the band on, its tune and a mix rise from its effective mix (zero
/// when off) are proposed. Adding to the current mix is what makes the
/// rule a convergence step (#152): a take made WITH Clarity already measures
/// it, and a remaining shortfall asks for more, never less.</para>
/// <para><b>Fullness</b> (the low band), the same with
/// <see cref="FullnessThresholdDb"/> and <see cref="FullnessMixPerDb"/>,
/// capped at <see cref="FullnessMixMostPercent"/>; tune 150 Hz unless the
/// band is already on.</para>
/// <para><b>Since 2026-11-26 the brightness mix here is only the first word.</b>
/// When the operator's own recording is at hand (the only time anything can
/// be kept), <see cref="ClaritySuggest"/> replaces the high band's drive and
/// mix with ones SOLVED from renders of that recording
/// (<see cref="ClarityBrightnessSolve"/>), within the ranges rather than the
/// caps below, and says what it expects them to lift; a band at this rule's
/// most is then solved too, since the ranges may still hold more. Without a
/// recording this rule's proposal is shown for analysis and cannot be kept.
/// The fullness band is this rule's in both cases. Since 2026-12-07 (S7) the
/// tune chosen here is only the first tried: when it cannot close the
/// shortfall, the pass may offer a lower stop of the presence region, and
/// names it.</para>
/// <para>Every number here is Track J's judgement (in the report, for Noel),
/// meant to be settled by the harness walk and his ears; the rule's SHAPE (a
/// shortfall against a cited reference, proposing more only when short) is
/// what the tests pin.</para>
/// </remarks>
public static class ClarityProposalRule
{
    public const int MiddleLowHz = 500, MiddleHighHz = 1250;
    public const int PresenceLowHz = 1600, PresenceHighHz = 3150;
    public const int FullnessLowHz = 160, FullnessHighHz = 315;

    public const double PresenceThresholdDb = 3.0;
    public const double FullnessThresholdDb = 4.0;
    public const double BrightnessMixPerDb = 4.0, FullnessMixPerDb = 3.0;
    public const float MixFloorPercent = 10f, BrightnessMixMostPercent = 60f, FullnessMixMostPercent = 50f;

    /// <summary>Propose from a measured spectrum. The spectrum must be available.</summary>
    public static ClarityProposal Propose(LongTermSpectrum spectrum, ClaritySettings current)
    {
        if (spectrum == null || !spectrum.Available) throw new ArgumentException("the spectrum is not available", nameof(spectrum));
        current ??= ClaritySettings.Default;

        var inside = spectrum.InsideBands.Where(b => ReferenceSpeechSpectrum.TryBandLevelDb(b.NominalHz, out _)).ToList();
        var reference = ReferenceSpeechSpectrum.ShapeOver(inside.Select(b => b.NominalHz));
        double total = inside.Sum(b => Math.Pow(10.0, b.PowerDbfs / 10.0));
        var deviations = inside.Select(b => new BandDeviation(b.NominalHz,
            b.PowerDbfs - 10.0 * Math.Log10(Math.Max(1e-30, total)), reference[b.NominalHz])).ToList();
        return Propose(deviations, current);
    }

    /// <summary>Propose from deviations already computed (the rule itself; also how the tests drive it with synthetic spectra).</summary>
    public static ClarityProposal Propose(IReadOnlyList<BandDeviation> deviations, ClaritySettings current)
    {
        current ??= ClaritySettings.Default;
        deviations ??= Array.Empty<BandDeviation>();
        var middle = deviations.Where(d => d.NominalHz >= MiddleLowHz && d.NominalHz <= MiddleHighHz).ToList();
        var presence = deviations.Where(d => d.NominalHz >= PresenceLowHz && d.NominalHz <= PresenceHighHz).OrderBy(d => d.NominalHz).ToList();
        var fullnessBands = deviations.Where(d => d.NominalHz >= FullnessLowHz && d.NominalHz <= FullnessHighHz).ToList();

        double middleMean = middle.Count > 0 ? RegionDeviationDb(middle) : double.NaN;
        var proposed = current;

        // Brightness.
        ClarityJudgement brightness;
        double presenceShortfall = double.NaN;
        if (middle.Count < 2 || presence.Count < 1) brightness = ClarityJudgement.RegionOutsidePassband;
        else
        {
            presenceShortfall = middleMean - RegionDeviationDb(presence);
            if (presenceShortfall < PresenceThresholdDb) brightness = ClarityJudgement.AlreadyEnough;
            else
            {
                var high = current.High;
                bool wasOn = !high.AddsNothing;
                var firstShort = presence.FirstOrDefault(d => middleMean - d.DeviationDb >= PresenceThresholdDb) ?? presence[0];
                // The cap limits what the rule OFFERS; it never rewrites a stronger
                // choice the operator already made (repair 1, B1): the loop only adds.
                if (wasOn && high.MixPercent >= BrightnessMixMostPercent) brightness = ClarityJudgement.AtTheRulesMost;
                else
                {
                float mix = (float)Math.Clamp((wasOn ? high.MixPercent : 0f) + presenceShortfall * BrightnessMixPerDb,
                    MixFloorPercent, BrightnessMixMostPercent);
                var band = new ClarityBand(true,
                    wasOn ? high.TuneHz : firstShort.NominalHz,
                    high.DriveDb,      // the operator's stored drive, on or off (repair 2)
                    mix,
                    high.Harmonics);   // and stored harmonics: only on, tune and a mix rise are proposed
                band = ClaritySettings.Normalize(band, isHigh: true);
                if (wasOn && band.Equals(high)) brightness = ClarityJudgement.AtTheRulesMost;
                else { brightness = ClarityJudgement.Proposed; proposed = proposed.WithHigh(band); }
                }
            }
        }

        // Fullness.
        ClarityJudgement fullness;
        double fullnessShortfall = double.NaN;
        if (middle.Count < 2 || fullnessBands.Count < 1) fullness = ClarityJudgement.RegionOutsidePassband;
        else
        {
            fullnessShortfall = middleMean - RegionDeviationDb(fullnessBands);
            if (fullnessShortfall < FullnessThresholdDb) fullness = ClarityJudgement.AlreadyEnough;
            else
            {
                var low = current.Low;
                bool wasOn = !low.AddsNothing;
                if (wasOn && low.MixPercent >= FullnessMixMostPercent) fullness = ClarityJudgement.AtTheRulesMost;
                else
                {
                float mix = (float)Math.Clamp((wasOn ? low.MixPercent : 0f) + fullnessShortfall * FullnessMixPerDb,
                    MixFloorPercent, FullnessMixMostPercent);
                var band = new ClarityBand(true,
                    wasOn ? low.TuneHz : ClaritySettings.LowTuneDefaultHz,
                    low.DriveDb,       // the operator's stored drive, on or off (repair 2)
                    mix,
                    low.Harmonics);
                band = ClaritySettings.Normalize(band, isHigh: false);
                if (wasOn && band.Equals(low)) fullness = ClarityJudgement.AtTheRulesMost;
                else { fullness = ClarityJudgement.Proposed; proposed = proposed.WithLow(band); }
                }
            }
        }

        return new ClarityProposal(current, proposed, brightness, fullness, presenceShortfall, fullnessShortfall,
            middleMean, deviations);
    }

    /// <summary>
    /// A region's deviation from the reference, dB: the voice's power in the
    /// region over the reference's, summed in POWER, not averaged in dB, so
    /// one near-empty band cannot drag a region tens of dB (a voice has gaps
    /// between its harmonics that a narrow band can fall into).
    /// </summary>
    public static double RegionDeviationDb(IReadOnlyCollection<BandDeviation> region)
    {
        double measured = 0, reference = 0;
        foreach (var d in region) { measured += Math.Pow(10.0, d.MeasuredDb / 10.0); reference += Math.Pow(10.0, d.ReferenceDb / 10.0); }
        return 10.0 * Math.Log10(Math.Max(1e-30, measured) / Math.Max(1e-30, reference));
    }
}
