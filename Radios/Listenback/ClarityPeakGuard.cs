using System;
using JJPortaudio;

namespace Radios.Listenback;

/// <summary>
/// What the peak guard did (Sprint 49 Track J, J3). <see cref="Proposal"/> is
/// the proposal as it may be offered: reduced, withdrawn, or unchanged. The
/// before and after figures are of the guard's last render.
/// </summary>
public sealed record ClarityGuardResult(
    ClarityProposal Proposal,
    bool Reduced,
    bool Withdrawn,
    int Steps,
    long OverFullScaleBefore,
    long OverFullScaleAfter,
    double PeakBeforeDbfs,
    double PeakAfterDbfs,
    double? CeilingDbfs);

/// <summary>
/// The suggest pass's peak guard (Sprint 49 Track J, J3; parity research idea
/// 7, "no suggestion raises peaks past the ceiling"). It renders the
/// operator's own audio twice, with Clarity as it is now ("before") and with
/// the proposal ("after"), and reduces the proposal until the after has no
/// more samples over full scale than the before and, where a limiter's
/// ceiling is given, does not raise the peak past it.
/// </summary>
/// <remarks>
/// <para><b>How it reduces, one step at a time, and only the increase</b>
/// (repair 1, the orchestrator's ruling: the loop adds, never takes away,
/// #152): every band the proposal changes has its INCREASE over the
/// operator's current setting multiplied by <see cref="MixFactor"/> at each
/// step. Since the 2026-12-07 repair (Codex's B1 on the brightness solve) the
/// increase is measured in the band's WEIGHT, what is actually heard
/// (<see cref="ClarityLiftModel.Weight"/>: mix times the harmonic ratio of
/// drive), not in mix alone, because the solve raises drive when mix cannot
/// reach its target, and an increase made of drive has no mix increase to
/// shrink. Each smaller weight is turned back into levers by taking back
/// drive first, the lever the solve raised last: the drive comes down to the
/// least whole decibel at which the candidate's mix still holds the reduced
/// weight (at least one decibel when nothing else can move), never below the
/// band's STORED drive, even when the band is off or at zero mix (repair 2;
/// the floor is checked before the first render too); then the mix makes up
/// the exact weight, never below the operator's current mix and never above
/// the candidate's. A proposal that changes only mix at the stored drive is
/// reduced exactly as before: its mix's increase times
/// <see cref="MixFactor"/>.</para>
/// <para><b>What survives</b>: a band whose weight increase is less than
/// <see cref="MixLeastPercent"/> of mix at its stored drive would add
/// (the old "five percent more mix", now counted in what is heard, so a
/// drive increase counts too) goes back to the current setting; when no band
/// is left changed the proposal is WITHDRAWN (it is then "nothing", which the
/// reader says, with the reason), and the current settings stand. A
/// candidate that still fails after <see cref="MostSteps"/> is withdrawn as
/// well: the guard never offers a setting it saw fail.</para>
/// <para><b>The ceiling</b> (Track CL's limiter, when it is on; this track
/// knows only a number): the after may not peak above it unless the before
/// already did, and then not above the before.</para>
/// <para><b>The render</b> is a seam: by default Clarity alone
/// (<see cref="RenderClarityOnly"/>); phase 2 passes the audition twin's
/// whole-chain render, so the guard sees what the chain will send.</para>
/// </remarks>
public static class ClarityPeakGuard
{
    public const int MostSteps = 16;
    public const double MixFactor = 0.7;
    /// <summary>The old fixed drive step, every second reduction. Unused since 2026-12-07: drive now comes down by whole decibels to the reduced weight. Kept (a public symbol); its removal is the merge's call.</summary>
    public const float DriveStepDb = 3f;
    public const float MixLeastPercent = 5f;

    /// <summary>
    /// Guard a proposal against the operator's own audio <paramref name="before"/>
    /// (mono, at <paramref name="rate"/>). <paramref name="render"/>, when given,
    /// renders that audio with a Clarity setting; null renders Clarity alone with
    /// the given passband edges.
    /// </summary>
    public static ClarityGuardResult Apply(ClarityProposal proposal, float[] before, int rate,
        float passbandLowHz, float passbandHighHz, double? limiterCeilingDbfs = null,
        Func<ClaritySettings, float[]> render = null)
    {
        if (proposal == null) throw new ArgumentNullException(nameof(proposal));
        if (before == null || before.Length == 0) throw new ArgumentException("no audio to guard against", nameof(before));
        render ??= s => RenderClarityOnly(before, rate, s, passbandLowHz, passbandHighHz);

        var current = proposal.Current;
        var baseline = render(current);
        long overBefore = CountOver(baseline);
        double peakBefore = PeakDbfs(baseline);
        if (proposal.IsNothing)
            return new ClarityGuardResult(proposal, false, false, 0, overBefore, overBefore, peakBefore, peakBefore, limiterCeilingDbfs);

        // The drive floor is checked at step zero too (repair 2): a proposal
        // that would lower a band's stored drive is lifted back to it before
        // anything is rendered, so no candidate ever goes below the floor.
        var candidate = RespectCurrentLevels(proposal);
        int steps = 0;
        bool withdrawn = false;
        while (true)
        {
            var after = render(candidate.Proposed);
            long overAfter = CountOver(after);
            double peakAfter = PeakDbfs(after);
            bool overs = overAfter > overBefore;
            bool ceiling = limiterCeilingDbfs is double c && peakAfter > c && peakAfter > peakBefore;
            if ((!overs && !ceiling) || withdrawn)
                return new ClarityGuardResult(candidate, steps > 0, withdrawn, steps, overBefore, overAfter, peakBefore, peakAfter, limiterCeilingDbfs);
            if (steps >= MostSteps)
            {
                // Still failing after the most steps: withdraw rather than offer
                // a setting seen to fail (2026-12-07). The current settings are
                // rendered once more, so the after figures are theirs.
                candidate = WithdrawAll(candidate);
                withdrawn = true;
                continue;
            }
            steps++;
            candidate = Reduce(candidate, out withdrawn);
        }
    }

    private static ClarityProposal Reduce(ClarityProposal p, out bool withdrawn)
    {
        var settings = p.Proposed;
        var brightness = p.Brightness;
        var fullness = p.Fullness;
        if (p.ProposesBrightness)
        {
            if (!TrySmaller(settings.High, p.Current.High, out var b)) { settings = settings.WithHigh(p.LeftAs.High); brightness = ClarityJudgement.WithdrawnByPeakGuard; }
            else settings = settings.WithHigh(b);
        }
        if (p.ProposesFullness)
        {
            if (!TrySmaller(settings.Low, p.Current.Low, out var b)) { settings = settings.WithLow(p.LeftAs.Low); fullness = ClarityJudgement.WithdrawnByPeakGuard; }
            else settings = settings.WithLow(b);
        }
        var next = p with { Proposed = settings, Brightness = brightness, Fullness = fullness };
        withdrawn = next.IsNothing;
        return next;
    }

    /// <summary>
    /// Shrink only the INCREASE a proposed band makes over the operator's
    /// current band (repair 1; the orchestrator's ruling, #152: the loop adds,
    /// never takes away), measured in the band's weight, what is heard
    /// (2026-12-07): the weight's increase is multiplied by
    /// <see cref="MixFactor"/>. The levers for that weight: the drive comes
    /// down first, to the least whole decibel at which the candidate's mix
    /// still holds it (one decibel when the mix cannot move at all), never
    /// below the current band's STORED drive, on, off or at zero mix
    /// (repair 2); the mix then makes up the weight, between the current mix
    /// (zero when the band adds nothing) and the candidate's. False when the
    /// weight left over the current setting is under what
    /// <see cref="MixLeastPercent"/> of mix adds at the stored drive: the band
    /// is then withdrawn and the current setting stands.
    /// </summary>
    private static bool TrySmaller(ClarityBand proposed, ClarityBand current, out ClarityBand smaller)
    {
        bool currentOn = !current.AddsNothing;
        float baseMix = currentOn ? current.MixPercent : 0f;
        float driveFloor = current.DriveDb;   // the stored drive, whether the band is on or off (repair 2)
        double floorRatio = ClarityExciter.HarmonicRatio(driveFloor);
        double baseWeight = baseMix / 100.0 * floorRatio;
        double target = baseWeight + (ClarityLiftModel.Weight(proposed) - baseWeight) * MixFactor;

        float mix = proposed.MixPercent;
        float drive = Math.Max(driveFloor, proposed.DriveDb);
        if (drive > driveFloor)
        {
            // Take back drive first: the least whole decibel down from the candidate's at which its mix still holds the target.
            float lower = Math.Max(driveFloor, drive - 1f);
            while (drive > driveFloor && mix / 100.0 * ClarityExciter.HarmonicRatio(lower) >= target)
            {
                drive = lower;
                lower = Math.Max(driveFloor, drive - 1f);
            }
        }
        // The mix makes up the target at that drive, within the current mix and the candidate's.
        float fitted = MixFor(target, drive, baseMix, proposed.MixPercent);
        if (drive == Math.Max(driveFloor, proposed.DriveDb) && !(fitted < proposed.MixPercent) && drive > driveFloor)
        {
            // Nothing moved (the mix is pinned at the current one): one decibel of drive comes off.
            drive = Math.Max(driveFloor, drive - 1f);
            fitted = MixFor(target, drive, baseMix, proposed.MixPercent);
        }
        smaller = proposed.WithMix(fitted).WithDrive(drive);
        double increase = ClarityLiftModel.Weight(smaller) - baseWeight;
        return increase >= MixLeastPercent / 100.0 * floorRatio;
    }

    /// <summary>The mix that gives <paramref name="weight"/> at <paramref name="drive"/>, held between <paramref name="least"/> and <paramref name="most"/>. At the stored drive this is the current mix plus the reduced mix increase, exactly as the guard has always reduced a mix.</summary>
    private static float MixFor(double weight, float drive, float least, float most)
    {
        double mix = 100.0 * weight / ClarityExciter.HarmonicRatio(drive);
        return (float)Math.Clamp(mix, least, Math.Max(least, most));
    }

    /// <summary>The proposal with every changed band put back to the operator's own setting, each said as withdrawn by the guard.</summary>
    private static ClarityProposal WithdrawAll(ClarityProposal p)
    {
        var settings = p.Proposed;
        if (p.ProposesBrightness) settings = settings.WithHigh(p.LeftAs.High);
        if (p.ProposesFullness) settings = settings.WithLow(p.LeftAs.Low);
        return p with
        {
            Proposed = settings,
            Brightness = p.ProposesBrightness ? ClarityJudgement.WithdrawnByPeakGuard : p.Brightness,
            Fullness = p.ProposesFullness ? ClarityJudgement.WithdrawnByPeakGuard : p.Fullness,
        };
    }

    /// <summary>Keep the stored drive and the mix in force as floors, including at step zero.</summary>
    private static ClarityProposal RespectCurrentLevels(ClarityProposal p)
    {
        var s = p.Proposed;
        static ClarityBand Floor(ClarityBand offer, ClarityBand live) =>
            offer.WithDrive(Math.Max(offer.DriveDb, live.DriveDb))
                .WithMix(live.Enabled ? Math.Max(offer.MixPercent, live.MixPercent) : offer.MixPercent);
        if (p.ProposesBrightness) s = s.WithHigh(Floor(s.High, p.Current.High));
        if (p.ProposesFullness) s = s.WithLow(Floor(s.Low, p.Current.Low));
        return s.Equals(p.Proposed) ? p : p with { Proposed = s };
    }

    /// <summary>
    /// Render mono audio through JJ Clarity alone, at its own rate, in the
    /// transmit chain's 10 ms buffers. Offline; allocates freely.
    /// </summary>
    public static float[] RenderClarityOnly(float[] mono, int rate, ClaritySettings settings, float passbandLowHz, float passbandHighHz)
    {
        if (rate <= 0) throw new ArgumentOutOfRangeException(nameof(rate));
        var exciter = new ClarityExciter { Enabled = settings != null && !settings.AddsNothing };
        exciter.Use(ClarityDesign.Create(settings ?? ClaritySettings.Default, passbandLowHz, passbandHighHz, (uint)rate));
        int block = Math.Max(1, rate / 100);
        var stereo = new float[block * 2];
        var result = new float[mono.Length];
        for (int start = 0; start < mono.Length; start += block)
        {
            int n = Math.Min(block, mono.Length - start);
            for (int i = 0; i < n; i++) stereo[2 * i] = stereo[2 * i + 1] = mono[start + i];
            exciter.Process(stereo, n * 2, (uint)rate, countStats: false);
            for (int i = 0; i < n; i++) result[start + i] = stereo[2 * i];
        }
        return result;
    }

    /// <summary>Samples past full scale.</summary>
    public static long CountOver(float[] audio)
    {
        long n = 0;
        foreach (float v in audio) if (v > 1f || v < -1f) n++;
        return n;
    }

    /// <summary>The largest sample, dBFS.</summary>
    public static double PeakDbfs(float[] audio)
    {
        double peak = 0;
        foreach (float v in audio) peak = Math.Max(peak, Math.Abs(v));
        return 20.0 * Math.Log10(Math.Max(1e-10, peak));
    }
}
