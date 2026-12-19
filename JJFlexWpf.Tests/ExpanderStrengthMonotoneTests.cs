using System;
using System.Linq;
using System.Threading.Tasks;
using JJPortaudio;
using Xunit;
using Xunit.Abstractions;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1349 repair 1, B1: a stronger strength must never turn the room down
/// less. The floor-referenced ratio law matched its formula exactly on a
/// steady level, and reversed on noise that rises and falls: the detector
/// rides the room's peaks, the gain follows them up fast, and at (ratio - 1)
/// dB per dB above the room a strong ratio gave most of its depth back on
/// every peak (10:1 turned pink noise down less than 6:1). So these tests
/// drive the real <see cref="TxAudioConditioner"/> with generated rooms that
/// fluctuate (pink, a hiss, a low rumble) at the five transmit rates and four
/// depths, through EVERY stop the strength lever offers
/// (<see cref="NoiseController.StrengthStops"/>, read here so a stop added
/// later is covered), and require the measured attenuation to rise with the
/// stop. A constant-power fixture cannot see this, which is why none is used.
/// Windowless: MTA asserted, numerical only.
/// </summary>
public sealed class ExpanderStrengthMonotoneTests
{
    private readonly ITestOutputHelper _out;

    public ExpanderStrengthMonotoneTests(ITestOutputHelper output)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        _out = output;
    }

    private static readonly float[] Depths = { 6f, 12f, 18f, 25f };

    /// <summary>Unit-RMS noise at a rate: "pink", "hiss" (over about 3 kHz) or "rumble" (under about 120 Hz).</summary>
    internal static double[] Room(string kind, int n, int rate, int seed)
    {
        var r = new Random(seed);
        var x = new double[n];
        double p0 = 0, p1 = 0, p2 = 0;
        var l1 = Biquad(false, 120, 0.5412, rate); var l2 = Biquad(false, 120, 1.3066, rate);
        var h1 = Biquad(true, Math.Min(3000, rate * 0.375), 0.7071, rate);
        double[] z1 = new double[2], z2 = new double[2], zh = new double[2];
        for (int i = 0; i < n; i++)
        {
            double u1 = 1 - r.NextDouble(), u2 = r.NextDouble();
            double w = Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
            switch (kind)
            {
                case "pink": p0 = 0.99765 * p0 + w * 0.0990460; p1 = 0.96300 * p1 + w * 0.2965164; p2 = 0.57000 * p2 + w * 1.0526913; w = p0 + p1 + p2 + w * 0.1848; break;
                case "rumble": w = Step(l2, Step(l1, w, z1), z2); break;
                case "hiss": w = Step(h1, w, zh); break;
            }
            x[i] = w;
        }
        double rms = Math.Sqrt(x.Sum(v => v * v) / n);
        for (int i = 0; i < n; i++) x[i] /= rms;
        return x;
    }

    private static double[] Biquad(bool high, double f, double q, int rate)
    {
        double w = 2 * Math.PI * f / rate, c = Math.Cos(w), s = Math.Sin(w), al = s / (2 * q), a0 = 1 + al;
        return high
            ? new[] { (1 + c) / 2 / a0, -(1 + c) / a0, (1 + c) / 2 / a0, -2 * c / a0, (1 - al) / a0 }
            : new[] { (1 - c) / 2 / a0, (1 - c) / a0, (1 - c) / 2 / a0, -2 * c / a0, (1 - al) / a0 };
    }

    private static double Step(double[] k, double x, double[] z)
    {
        double y = k[0] * x + z[0];
        z[0] = k[1] * x - k[3] * y + z[1];
        z[1] = k[2] * x - k[4] * y;
        return y;
    }

    /// <summary>
    /// The conditioner as the app drives it: a new setup's expander at a stop
    /// and depth, automatic at margin 8; 12 s of room unkeyed with the rule
    /// applied twice a second, then 6 s keyed. How far the room came down over
    /// the last 3 keyed seconds, dB, the input aligned to the output's delay.
    /// </summary>
    internal static double RoomDown(double[] room, int rate, float ratio, bool gate, float depth, float margin = 8f)
    {
        int buf = rate / 100;
        var c = new TxAudioConditioner();
        bool keyed = false;
        c.KeySource = () => keyed;
        c.SetGateInForce(new TxAudioConditioner.StagedGate
        {
            Enabled = true, GateSetting = gate, RatioToOne = ratio, RangeDb = depth, SideChainEnabled = true, LookAheadMs = 3f,
            AutoThreshold = true, ThresholdMarginDb = margin, AttackMs = 3f, HoldMs = 150f, ReleaseMs = 200f,
        });
        double a = Math.Pow(10, -50 / 20.0);
        int unkeyed = 1200, total = 1800;
        var y = new double[total * buf];
        var b = new float[buf * 2];
        for (int k = 0; k < total; k++)
        {
            keyed = k >= unkeyed;
            if (k % 50 == 0) c.RefreshDerivedThreshold(keyed);
            int at = k * buf;
            for (int i = 0; i < buf; i++) { float v = (float)(a * room[at + i]); b[2 * i] = v; b[2 * i + 1] = v; }
            c.Process(b, b.Length, (uint)rate);
            for (int i = 0; i < buf; i++) y[at + i] = b[2 * i];
        }
        int d = c.AppliedDelayFrames;
        double ex = 0, ey = 0;
        for (int i = (unkeyed + 300) * buf; i < total * buf - d; i++) { double xv = a * room[i]; ex += xv * xv; ey += y[i + d] * y[i + d]; }
        return 10 * Math.Log10(ex / Math.Max(1e-30, ey));
    }

    [Theory]
    [InlineData("pink", 8000)]
    [InlineData("pink", 12000)]
    [InlineData("pink", 16000)]
    [InlineData("pink", 24000)]
    [InlineData("pink", 48000)]
    [InlineData("hiss", 8000)]
    [InlineData("hiss", 12000)]
    [InlineData("hiss", 16000)]
    [InlineData("hiss", 24000)]
    [InlineData("hiss", 48000)]
    [InlineData("rumble", 8000)]
    [InlineData("rumble", 12000)]
    [InlineData("rumble", 16000)]
    [InlineData("rumble", 24000)]
    [InlineData("rumble", 48000)]
    public void Every_stronger_stop_turns_a_fluctuating_room_down_at_least_as_much(string kind, int rate)
    {
        var room = Room(kind, 18 * rate, rate, 4242);
        var stops = NoiseController.StrengthStops;
        Assert.True(stops.Length >= 3 && stops[^1].Gate, "the lever's stops, gentlest first, ending at the gate");
        var down = new double[Depths.Length, stops.Length];
        Parallel.For(0, Depths.Length * stops.Length, k =>
        {
            int di = k / stops.Length, si = k % stops.Length;
            down[di, si] = RoomDown(room, rate, stops[si].Gate ? 2f : stops[si].Ratio, stops[si].Gate, Depths[di]);
        });

        for (int di = 0; di < Depths.Length; di++)
        {
            float depth = Depths[di];
            _out.WriteLine($"{kind} at {rate} Hz, depth {depth}: " + string.Join(", ", stops.Select((s, si) =>
                $"{(s.Gate ? "gate" : s.Ratio + ":1")} {down[di, si]:F2} (says {(s.Gate ? depth : depth * (1 - 1 / s.Ratio)):F1})")));
            for (int si = 1; si < stops.Length; si++)
                Assert.True(down[di, si] >= down[di, si - 1] - 0.001,
                    $"{kind} at {rate} Hz, depth {depth}: {(stops[si].Gate ? "the gate" : stops[si].Ratio + ":1")} turned the room down {down[di, si]:F2} dB, "
                    + $"less than {stops[si - 1].Ratio}:1's {down[di, si - 1]:F2} dB");

            // Pink and hiss: each ratio delivers what it says on the room, within
            // a decibel and a half (the stage follows the room's peaks, so it
            // lands a little short), and the gate its whole depth. A low rumble
            // can hold the decision open (a separate matter, reported); there
            // the order above is what is held.
            if (kind != "rumble")
            {
                for (int si = 0; si < stops.Length; si++)
                {
                    double says = stops[si].Gate ? depth : depth * (1 - 1 / stops[si].Ratio);
                    Assert.InRange(down[di, si], says - (stops[si].Gate ? 0.5 : 1.5), says + 0.5);
                }
            }
        }

        // Positive control: the lever spans something, so an idle stage
        // (nothing turned down at any stop) could not pass the order above.
        int d25 = Array.IndexOf(Depths, 25f);
        Assert.True(down[d25, stops.Length - 2] - down[d25, 0] >= 5.0,
            $"{kind} at {rate} Hz: the strongest ratio {down[d25, stops.Length - 2]:F2} dB against the gentlest {down[d25, 0]:F2} dB");
    }
}
