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
/// The suggest pass may start brightness LOWER (#736, S7, ruled by Noel
/// 2026-12-07): when the starting frequency first tried cannot close the
/// presence shortfall, the pass tries the presence region's lower stops, each
/// predicted the same way and passed through the peak guard, and names the
/// change in the offer. When the first can close it, the offer keeps it. The
/// model at another tune is checked against REAL renders measured by the
/// pass's own meter. Pure functions on synthetic audio: no radio, no device,
/// no window.
/// </summary>
public sealed class ClarityLowerTuneTests
{
    private readonly ITestOutputHelper _out;
    public ClarityLowerTuneTests(ITestOutputHelper output) { _out = output; }

    private const int Rate = 48000;
    private const float Lo = 100, Hi = 2900;
    private static readonly int[] Region = { 1600, 2000, 2500 };
    private static readonly int[] Middle = { 500, 630, 800, 1000, 1250 };
    private const double PredictionToleranceDb = 0.1;

    /// <summary>A voice-like signal: harmonics of a gliding fundamental, falling above 500 Hz, the region above 1.5 kHz a further <paramref name="presenceDb"/> down, under a syllable envelope. Generated here.</summary>
    internal static float[] Voice(double f0 = 140, double presenceDb = -8, double peak = 0.3, double seconds = 4, int seed = 5)
    {
        int n = (int)(Rate * seconds);
        var x = new float[n];
        var r = new Random(seed);
        int harmonics = (int)(3400 / f0);
        var phase = Enumerable.Range(0, harmonics + 1).Select(_ => r.NextDouble() * 2 * Math.PI).ToArray();
        double theta = 0;
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)Rate;
            double f = f0 * (1 + 0.06 * Math.Sin(2 * Math.PI * 0.7 * t));
            theta += 2 * Math.PI * f / Rate;
            double syllable = Math.Max(0, Math.Sin(Math.PI * ((t * 4) % 1)));
            syllable = (t * 4) % 1 > 0.85 ? 0 : Math.Pow(syllable, 0.5);
            double v = 0;
            for (int h = 1; h <= harmonics; h++)
            {
                double hz = h * f0;
                double a = hz <= 500 ? 1 : 500 / hz;
                if (hz >= 1500) a *= Math.Pow(10, presenceDb / 20);
                v += a * Math.Sin(h * theta + phase[h]);
            }
            x[i] = (float)(v * syllable);
        }
        double most = x.Max(v => Math.Abs(v));
        for (int i = 0; i < n; i++) x[i] = (float)(x[i] * peak / most);
        return x;
    }

    private static float[] Render(float[] x, ClaritySettings s) => ClarityPeakGuard.RenderClarityOnly(x, Rate, s, Lo, Hi);

    private static double MeterLift(float[] before, float[] after)
    {
        var a = LongTermSpectrumMeter.Measure(before, Rate, Lo, Hi);
        var b = LongTermSpectrumMeter.Measure(after, Rate, Lo, Hi);
        double R(LongTermSpectrum s, int[] set) => s.Bands.Where(x => set.Contains(x.NominalHz)).Sum(x => Math.Pow(10, x.PowerDbfs / 10));
        return 10 * Math.Log10(R(b, Region) / R(a, Region)) - 10 * Math.Log10(R(b, Middle) / R(a, Middle));
    }

    private static readonly ClarityBand LowOff = ClaritySettings.Default.Low;

    /// <summary>The default band in force: on from 2000 Hz at drive 20 and mix 50.</summary>
    private static readonly ClaritySettings InForce2000 = ClaritySettings.Default;

    /// <summary>A measured recording short of presence by about <paramref name="shortDb"/>: the reference-shaped tones, the presence region moved down.</summary>
    internal static float[] MeasuredShort(double shortDb)
    {
        var tones = new List<(double Hz, double Amp)>();
        foreach (int hz in ReferenceSpeechSpectrum.NominalCentresHz.Where(h => h <= 2500))
        {
            int idx = Array.IndexOf(LongTermSpectrumMeter.NominalCentresHz, hz);
            double power = Math.Pow(10, (ReferenceSpeechSpectrum.BandLevelDb(hz) - 90 + (hz >= 1600 ? -shortDb : 0)) / 10);
            tones.Add((LongTermSpectrumMeter.CentreHz(idx), Math.Sqrt(2 * power)));
        }
        var r = new Random(7);
        var phase = tones.Select(_ => r.NextDouble() * 2 * Math.PI).ToArray();
        var x = new float[Rate * 3];
        for (int i = 0; i < x.Length; i++)
        {
            double v = 0;
            for (int t = 0; t < tones.Count; t++) v += tones[t].Amp * Math.Sin(phase[t] + 2 * Math.PI * tones[t].Hz * i / Rate);
            x[i] = (float)v;
        }
        return x;
    }

    private static ClaritySuggestResult Pass(ClaritySettings current, float[] retained, double shortDb, double? ceiling = null, Func<ClaritySettings, float[]>? solveRender = null) =>
        ClaritySuggest.FromAudio(MeasuredShort(shortDb), null, Rate, Lo, Hi, ClaritySuggestSource.RadioRecorderStandIn, null,
            new ClaritySuggestInput(current, retained, Rate, LimiterCeilingDbfs: ceiling) { SolveRender = solveRender });

    // ── the model at another tune ──

    [Fact]
    public void The_model_at_a_lower_tune_predicts_a_real_render_from_the_band_in_force_at_its_own_tune()
    {
        var x = Voice();
        var inForce = Render(x, InForce2000);
        var dry = Render(x, InForce2000.WithHigh(InForce2000.High.WithEnabled(false)));
        var full = Render(x, InForce2000.WithHigh(new ClarityBand(true, 1600, 24, 100, ClarityHarmonics.Even)));
        double k0 = ClarityLiftModel.Weight(InForce2000.High);
        var model = ClarityLiftModel.BuildAtAnotherTune(inForce, dry, full, k0, Rate, Lo, Hi)!;
        Assert.NotNull(model);
        Assert.Equal(k0, model.BaselineWeight, 9);
        foreach (var (drive, mix) in new[] { (20f, 50f), (20f, 80f), (22f, 100f), (24f, 100f) })
        {
            var band = new ClarityBand(true, 1600, drive, mix, ClarityHarmonics.Even);
            double predicted = model.LiftDb(Region, Middle, ClarityLiftModel.Weight(band));
            double real = MeterLift(inForce, Render(x, InForce2000.WithHigh(band)));
            _out.WriteLine($"2000 in force to 1600 at drive {drive} mix {mix}: predicted {predicted:F3}, real render {real:F3}");
            Assert.InRange(real - predicted, -PredictionToleranceDb, PredictionToleranceDb);
        }
        // The same weight at the lower tune is not the same lift: the tune itself moves it, which the two-render model cannot see.
        Assert.True(Math.Abs(model.LiftDb(Region, Middle, k0)) > 0.05);
        // The positive control: the two-render model, built as if 2000 Hz in force were a point on the 1600 Hz curve, is exact
        // only at its two ends (the renders it was built from) and mispredicts a setting in between.
        var wrong = ClarityLiftModel.Build(inForce, full, k0, Rate, Lo, Hi)!;
        var between = new ClarityBand(true, 1600, 20, 80, ClarityHarmonics.Even);
        double real80 = MeterLift(inForce, Render(x, InForce2000.WithHigh(between)));
        double wrongError = real80 - wrong.LiftDb(Region, Middle, ClarityLiftModel.Weight(between));
        double rightError = real80 - model.LiftDb(Region, Middle, ClarityLiftModel.Weight(between));
        _out.WriteLine($"at drive 20 mix 80: the two-render model is off by {wrongError:F3} dB, this one by {rightError:F3}");
        Assert.True(Math.Abs(wrongError) > 0.3 && Math.Abs(wrongError) > 10 * Math.Abs(rightError));
        // With the band adding nothing in force, the dry render IS the in-force render and the two builders agree.
        var off = InForce2000.WithHigh(InForce2000.High.WithEnabled(false));
        var a = ClarityLiftModel.Build(Render(x, off), full, 0, Rate, Lo, Hi)!;
        var b = ClarityLiftModel.BuildAtAnotherTune(Render(x, off), Render(x, off), full, 0, Rate, Lo, Hi)!;
        foreach (double k in new[] { 0.1, 0.4, 1.0 }) Assert.Equal(a.LiftDb(Region, Middle, k), b.LiftDb(Region, Middle, k), 6);
    }

    // ── the pass ──

    /// <summary>A solve seam that counts its renders and keeps the high bands it rendered.</summary>
    private sealed class Counter
    {
        private readonly float[] _x;
        public readonly List<ClarityBand> Highs = new();
        public Counter(float[] x) { _x = x; }
        public float[] Render(ClaritySettings s) { Highs.Add(s.High); return ClarityLowerTuneTests.Render(_x, s); }
    }

    [Fact]
    public void When_the_tune_in_force_can_close_the_shortfall_the_offer_keeps_it_and_nothing_lower_is_tried()
    {
        var x = Voice();
        var seam = new Counter(x);
        var r = Pass(InForce2000, x, 3.5, solveRender: seam.Render);
        Assert.True(r.TryGetGuardedOffer(out var offer));
        var e = r.Prediction!;
        _out.WriteLine($"offer {offer!.Proposed.High}; predicted {e.PredictedLiftDb:F2} (most {e.MostLiftDb:F2}); solve renders {seam.Highs.Count}");
        Assert.Equal(2000f, offer.Proposed.High.TuneHz);
        Assert.True(e.ClosesTheShortfall);
        Assert.Null(e.LoweredFromTuneHz);
        Assert.Equal(new[] { 2000f }, e.TunesTried);
        Assert.Equal(2000f, e.TuneHz);
        Assert.Equal(2, seam.Highs.Count);   // the settings in force and the band at full weight: nothing lower rendered
        Assert.DoesNotContain(seam.Highs, b => b.TuneHz != 2000f);
    }

    [Theory]
    [InlineData(2000f, 5.0, 1600f, new[] { 2000f, 1600f }, 4)]
    [InlineData(2500f, 3.5, 2000f, new[] { 2500f, 2000f }, 4)]          // the highest lower stop that closes it, and no lower
    [InlineData(2500f, 5.0, 1600f, new[] { 2500f, 2000f, 1600f }, 5)]
    public void When_it_cannot_the_highest_lower_stop_that_can_is_offered_named_and_predicted_as_a_real_render_lifts(float tuneInForce, double shortDb,
        float offered, float[] tried, int solveRenders)
    {
        var x = Voice();
        var current = InForce2000.WithHigh(InForce2000.High.WithTune(tuneInForce));
        var seam = new Counter(x);
        var r = Pass(current, x, shortDb, solveRender: seam.Render);
        Assert.True(r.TryGetGuardedOffer(out var offer));
        var e = r.Prediction!;
        double real = MeterLift(Render(x, current), Render(x, offer!.Proposed));
        _out.WriteLine($"from {tuneInForce}, short {e.ShortfallDb:F2}: offer {offer.Proposed.High}; predicted {e.PredictedLiftDb:F3}, real render {real:F3}; most at {tuneInForce} {e.MostAtFirstTuneDb:F2}; tried {string.Join(", ", e.TunesTried)}");
        Assert.Equal(offered, offer.Proposed.High.TuneHz);
        Assert.Equal(offered, e.TuneHz);
        Assert.Equal(tuneInForce, e.LoweredFromTuneHz);
        Assert.Equal(tried, e.TunesTried);
        Assert.True(e.ClosesTheShortfall);
        Assert.True(e.MostAtFirstTuneDb < e.ShortfallDb, "the tune in force could have closed it");
        Assert.InRange(real - e.PredictedLiftDb, -PredictionToleranceDb, PredictionToleranceDb);
        // The stored drive, the mix in force and the stored harmonics are still the floors at the new tune.
        Assert.True(offer.Proposed.High.DriveDb >= current.High.DriveDb && offer.Proposed.High.MixPercent >= current.High.MixPercent);
        Assert.Equal(current.High.Harmonics, offer.Proposed.High.Harmonics);
        Assert.Equal(current.Low, offer.Proposed.Low);
        Assert.Same(r.Guard!.Proposal, offer);
        Assert.Equal(solveRenders, seam.Highs.Count);   // in force, full at the first tune, the band adding nothing, then one per lower stop tried
    }

    [Fact]
    public void When_nothing_closes_it_a_lower_stop_that_lifts_measurably_more_is_offered_as_the_most_it_can_do()
    {
        var x = Voice();
        var r = Pass(InForce2000, x, 8);
        Assert.True(r.TryGetGuardedOffer(out var offer));
        var e = r.Prediction!;
        Assert.Equal(1600f, offer!.Proposed.High.TuneHz);
        Assert.Equal((24f, 100f), (offer.Proposed.High.DriveDb, offer.Proposed.High.MixPercent));
        Assert.Equal(ClarityLiftLimit.Ranges, e.Limit);
        Assert.Equal(2000f, e.LoweredFromTuneHz);
        Assert.True(e.PredictedLiftDb >= e.MostAtFirstTuneDb + ClarityBrightnessSolve.LeastUsefulLiftDb);
    }

    [Theory]
    [InlineData(2.0, 1600f)]   // no guard at work: the lower stop lifts far more
    [InlineData(1.0, 2000f)]   // the lower stop's offer, guarded, lifts less than the tune in force can unguarded
    [InlineData(0.5, 2000f)]   // both guarded: the lower stop lifts more, but by less than half a decibel
    public void Each_lower_stop_is_judged_after_the_peak_guard_and_must_lift_measurably_more_to_be_offered(double ceilingOverPeak, float offered)
    {
        var x = Voice();
        double ceiling = ClarityPeakGuard.PeakDbfs(Render(x, InForce2000)) + ceilingOverPeak;
        var r = Pass(InForce2000, x, 6, ceiling: ceiling);
        Assert.True(r.TryGetGuardedOffer(out var offer));
        var e = r.Prediction!;
        _out.WriteLine($"ceiling {ceilingOverPeak} dB over the voice: offer {offer!.Proposed.High}; predicted {e.PredictedLiftDb:F2} ({e.Limit}); lowered from {e.LoweredFromTuneHz}; tried {string.Join(", ", e.TunesTried)}");
        Assert.Equal(new[] { 2000f, 1600f }, e.TunesTried);
        Assert.Equal(offered, offer.Proposed.High.TuneHz);
        Assert.Equal(offered == 2000f ? null : 2000f, e.LoweredFromTuneHz);
        // Whatever is offered passed the guard.
        Assert.True(ClarityPeakGuard.PeakDbfs(Render(x, offer.Proposed)) <= ceiling);
    }

    [Fact]
    public void A_band_at_the_top_of_both_ranges_can_still_start_lower()
    {
        var x = Voice();
        var top = InForce2000.WithHigh(new ClarityBand(true, 2000, 24, 100, ClarityHarmonics.Even));
        var r = Pass(top, x, 6);
        Assert.True(r.TryGetGuardedOffer(out var offer));
        var e = r.Prediction!;
        _out.WriteLine($"offer {offer!.Proposed.High}; predicted {e.PredictedLiftDb:F2}");
        Assert.Equal(new ClarityBand(true, 1600, 24, 100, ClarityHarmonics.Even), offer.Proposed.High);   // the floors are the top: only the tune moves
        Assert.Equal(2000f, e.LoweredFromTuneHz);
        Assert.Equal(0.0, e.MostAtFirstTuneDb);
        Assert.True(e.PredictedLiftDb >= ClarityBrightnessSolve.LeastUsefulLiftDb);
        Assert.InRange(MeterLift(Render(x, top), Render(x, offer.Proposed)) - e.PredictedLiftDb, -PredictionToleranceDb, PredictionToleranceDb);
    }

    [Fact]
    public void When_no_tune_tried_lifts_measurably_the_pass_says_it_cannot_help_and_offers_nothing()
    {
        // Only a 300 Hz tone: the high band's input is empty at every stop, so nothing it can do is heard (S6, half a decibel).
        var retained = Enumerable.Range(0, Rate * 3).Select(i => (float)(0.3 * Math.Sin(2 * Math.PI * 300 * i / (double)Rate))).ToArray();
        var r = Pass(InForce2000, retained, 6);
        Assert.Equal(ClarityJudgement.CannotLiftItMeasurably, r.Solved!.Brightness);
        Assert.False(r.CanKeep);
        Assert.Equal(InForce2000, r.Guard!.Proposal.Proposed);
        Assert.Equal(new[] { 2000f, 1600f }, r.Prediction!.TunesTried);
        Assert.True(r.Prediction.MostLiftDb < ClarityBrightnessSolve.LeastUsefulLiftDb);
        Assert.Null(r.Prediction.LoweredFromTuneHz);
        // The other "nothing offered" (Codex's B2): no lower stop was refused by the guard, so this is the voice, not the peaks.
        Assert.False(r.Prediction.LowerTuneRefusedByPeakGuard);
        Assert.Null(r.Prediction.RefusedLowerTuneHz);
        Assert.Equal(ClarityLiftLimit.Ranges, r.Prediction.Limit);
    }
}
