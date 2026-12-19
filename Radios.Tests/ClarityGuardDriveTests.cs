#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using JJPortaudio;
using Radios.Listenback;
using Xunit;
using Xunit.Abstractions;

namespace Radios.Tests;

/// <summary>
/// JJ Clarity's peak guard and a raised drive (#736, repair 1 of the
/// brightness solve, 2026-12-07; Codex's B1). The solve raises drive when mix
/// cannot reach its target, so an offer can be an increase made of drive with
/// no mix increase at all. The guard must be able to turn such an offer DOWN,
/// within both stored lever floors, instead of withdrawing it whole; a
/// proposal that changes only mix is reduced exactly as before. Driven through
/// the guard's render seam with a controlled renderer: no audio device, no
/// radio, no window.
/// </summary>
public sealed class ClarityGuardDriveTests
{
    private readonly ITestOutputHelper _out;
    public ClarityGuardDriveTests(ITestOutputHelper output) { _out = output; }

    private static readonly ClarityBand LowOff = new(false, ClaritySettings.LowTuneDefaultHz, ClaritySettings.LowDriveDefaultDb, ClaritySettings.MixDefaultPercent, ClarityHarmonics.Both);

    private static ClaritySettings High(bool on, float drive, float mix) => new(new ClarityBand(on, 1600, drive, mix, ClarityHarmonics.Even), LowOff);

    private static ClarityProposal Brightness(ClaritySettings current, ClaritySettings proposed) =>
        new(current, proposed, ClarityJudgement.Proposed, ClarityJudgement.AlreadyEnough, 6, 0, 0, Array.Empty<BandDeviation>());

    /// <summary>
    /// A controlled renderer: a high band whose weight is above
    /// <paramref name="mostWeight"/> puts five samples over full scale. It keeps
    /// every high band it was asked to render.
    /// </summary>
    private sealed class Renderer
    {
        private readonly double _mostWeight;
        public readonly List<ClarityBand> Rendered = new();
        public Renderer(double mostWeight) { _mostWeight = mostWeight; }
        public float[] Render(ClaritySettings s)
        {
            Rendered.Add(s.High);
            var x = new float[1000];
            if (ClarityLiftModel.Weight(s.High) > _mostWeight + 1e-9) for (int i = 0; i < 5; i++) x[i] = 1.5f;
            return x;
        }
    }

    private static ClarityGuardResult Guard(ClarityProposal p, Renderer r) =>
        ClarityPeakGuard.Apply(p, new float[1000], 48000, 100, 2900, render: r.Render);

    [Theory]
    [InlineData(100f, 22f)]
    [InlineData(100f, 21f)]
    [InlineData(97f, 22f)]
    [InlineData(97f, 21f)]
    public void A_drive_only_increase_is_turned_down_to_a_smaller_safe_drive_not_withdrawn(float mix, float safeDrive)
    {
        // The band in force at drive 20 and a mix at or near the top; the solve raised drive to 24 (and the mix to 100).
        var current = High(true, 20, mix);
        var r = new Renderer(ClarityLiftModel.Weight(High(true, safeDrive, mix).High));
        var g = Guard(Brightness(current, High(true, 24, 100)), r);
        var kept = g.Proposal.Proposed.High;
        _out.WriteLine($"mix {mix}, safe at drive {safeDrive}: {g.Steps} steps, withdrawn {g.Withdrawn}; offer {kept}; tried {string.Join(", ", r.Rendered.Skip(1).Select(b => $"{b.DriveDb:0.#}/{b.MixPercent:0.#}"))}");
        Assert.True(g.Reduced);
        Assert.False(g.Withdrawn);
        Assert.Equal(ClarityJudgement.Proposed, g.Proposal.Brightness);
        Assert.Equal(0, g.OverFullScaleAfter);
        // A smaller drive than proposed, a real increase over what is in force, and never below either stored floor.
        Assert.InRange(kept.DriveDb, 21f, 23f);
        Assert.True(ClarityLiftModel.Weight(kept) > ClarityLiftModel.Weight(current.High));
        Assert.True(ClarityLiftModel.Weight(kept) <= ClarityLiftModel.Weight(High(true, safeDrive, mix).High) + 1e-9);
        Assert.All(r.Rendered.Skip(1), b => Assert.True(b.DriveDb >= 20f && b.MixPercent >= mix, $"below a floor: {b}"));
        // Whole decibels of drive, the lever's own step.
        Assert.All(r.Rendered, b => Assert.Equal(Math.Round(b.DriveDb), b.DriveDb));
        // The guard keeps the most it can within its steps: one decibel more drive at the kept mix would have failed.
        Assert.True(ClarityLiftModel.Weight(kept.WithDrive(kept.DriveDb + 1)) > ClarityLiftModel.Weight(High(true, safeDrive, mix).High) + 1e-9
            || kept.MixPercent < 100f);
    }

    [Fact]
    public void A_drive_increase_only_the_stored_drive_can_pass_is_withdrawn_and_the_band_in_force_restored_exactly()
    {
        var current = High(true, 20, 100);
        var r = new Renderer(ClarityLiftModel.Weight(current.High));   // anything added goes over
        var g = Guard(Brightness(current, High(true, 24, 100)), r);
        Assert.True(g.Withdrawn);
        Assert.Equal(current, g.Proposal.Proposed);
        Assert.Equal(ClarityJudgement.WithdrawnByPeakGuard, g.Proposal.Brightness);
        // It tried every whole decibel down to one over the stored drive before giving up, and never went below it.
        var tried = r.Rendered.Skip(1).Select(b => b.DriveDb).ToList();
        Assert.Contains(21f, tried);
        Assert.True(tried.Min() >= 20f);
    }

    [Fact]
    public void A_proposal_that_changes_only_mix_is_reduced_exactly_as_before()
    {
        // The rule's proposals and the solve's mix-first offers leave the stored drive alone: the guard
        // multiplies the mix increase by 0.7 a step, from the current mix (zero when the band is off).
        var off = High(false, 20, 25);
        var r = new Renderer(ClarityLiftModel.Weight(High(true, 20, 20).High));   // mix 20 passes, more does not
        var g = Guard(Brightness(off, High(true, 20, 40)), r);
        Assert.Equal(new[] { 40f, 28f, 19.6f }, r.Rendered.Skip(1).Select(b => (float)Math.Round(b.MixPercent, 3)));
        Assert.Equal(2, g.Steps);
        Assert.Equal(20f, g.Proposal.Proposed.High.DriveDb);
        Assert.Equal(19.6f, g.Proposal.Proposed.High.MixPercent, 3);
        // And from a band in force: 50 to 80 offered, 50 + 30 x 0.7 = 71, then 50 + 21 x 0.7 = 64.7.
        var on = High(true, 20, 50);
        var r2 = new Renderer(ClarityLiftModel.Weight(High(true, 20, 65).High));
        var g2 = Guard(Brightness(on, High(true, 20, 80)), r2);
        Assert.Equal(new[] { 80f, 71f, 64.7f }, r2.Rendered.Skip(1).Select(b => (float)Math.Round(b.MixPercent, 3)));
        Assert.Equal(64.7f, g2.Proposal.Proposed.High.MixPercent, 3);
        // An increase under five percent of mix is withdrawn, as it always was.
        var r3 = new Renderer(ClarityLiftModel.Weight(on.High));
        var g3 = Guard(Brightness(on, High(true, 20, 56)), r3);
        Assert.True(g3.Withdrawn);
        Assert.Equal(1, g3.Steps);
    }

    [Fact]
    public void A_candidate_still_failing_after_the_most_steps_is_withdrawn_never_offered()
    {
        // A stored drive of 0 at mix 100 and an offer at drive 24: the longest road down there is, longer than
        // the guard's sixteen steps. A renderer that refuses everything but the band in force must end in a withdrawal.
        var current = High(true, 0, 100);
        var r = new Renderer(ClarityLiftModel.Weight(current.High));
        var g = Guard(Brightness(current, High(true, 24, 100)), r);
        _out.WriteLine($"{g.Steps} steps; withdrawn {g.Withdrawn}; offer {g.Proposal.Proposed.High}");
        Assert.True(g.Withdrawn);
        Assert.Equal(current, g.Proposal.Proposed);
        Assert.Equal(0, g.OverFullScaleAfter);
        Assert.True(g.Steps <= ClarityPeakGuard.MostSteps);
    }
}
