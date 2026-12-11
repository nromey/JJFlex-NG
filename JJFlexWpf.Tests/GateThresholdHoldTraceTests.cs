using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using JJPortaudio;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Sprint 49 Track L2: S15 made observable (the 2026-11-19 integration-day
/// bench's finding 4, "no trace or readout of the derived gate threshold while
/// automatic"). While the automatic gate threshold is held during an over, one
/// trace line when the hold starts and one when it lets go, each with the
/// threshold in force. Windowless: MTA asserted; the owner's rig is
/// <see cref="TxGateOwnerTests.Context"/>'s uninitialised FlexBase, never
/// attached or connected.
/// </summary>
[Collection("Transmit conditioning statics")]
public sealed class GateThresholdHoldTraceTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private const string Prefix = "TxAudioConditioning: automatic gate threshold";
    private static readonly FieldInfo Held = typeof(TxAudioConditioning).GetField("_thresholdHeld", Any)!;

    public GateThresholdHoldTraceTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Held.SetValue(null, 0);
    }

    public void Dispose() => Held.SetValue(null, 0);

    private static void SetKeyed(TxGateOwnerTests.Context x, bool on)
    {
        var rig = (FlexBase)typeof(TxAudioConditioning).GetField("_rig", Any)!.GetValue(null)!;
        typeof(FlexBase).GetField("_Transmit", Any)!.SetValue(rig, on);   // the tick's key state (our Mox)
        x.Keyed = on;                                                    // the conditioner's
    }

    private static TxNoiseSetup Gate(bool auto, float margin) => new()
    {
        Gate = new() { Enabled = true, AutoThreshold = auto, ThresholdMarginDb = margin, ThresholdDb = -40,
            AttackMs = 5, HoldMs = 500, ReleaseMs = 300, RangeDb = 30 },
    };

    private static string Db(float v) => v.ToString("F1", CultureInfo.InvariantCulture);

    private static string[] Mine(HelperTestRig.TraceCapture capture) =>
        capture.Lines.Where(l => l.StartsWith(Prefix, StringComparison.Ordinal)).ToArray();

    [Fact]
    public void An_over_with_the_automatic_gate_writes_one_line_when_the_hold_starts_and_one_when_it_lets_go_each_with_the_threshold()
    {
        using var x = new TxGateOwnerTests.Context();
        using var capture = new HelperTestRig.TraceCapture();
        x.FillMeter();
        TxAudioConditioning.ApplySetup(Gate(auto: true, margin: 8));
        x.Buffer(); x.Tick();                               // adopted unkeyed; the threshold derived
        float floor = x.Cond.RoomFloor.FloorDb; // Sprint 49 Track I (#1252): the rule reads the room meter at the expander's input
        Assert.True(x.Cond.Gate.Enabled && x.Cond.AutoThresholdInForce);
        Assert.Equal(floor + 8, x.Cond.Gate.ThresholdDb, 4);
        Assert.Empty(Mine(capture));                        // nothing held yet, nothing written

        SetKeyed(x, true); x.Buffer();
        x.Tick();
        TxAudioConditioning.ThresholdMarginDb = 13;         // a lone margin change mid-over: the threshold still holds
        x.Buffer(); x.Tick(); x.Tick();
        Assert.Equal(floor + 8, x.Cond.Gate.ThresholdDb, 4);
        var during = Mine(capture);
        Assert.Single(during);
        Assert.Contains("held for the over at " + Db(floor + 8) + " dB", during[0]);

        SetKeyed(x, false); x.Buffer(); x.Tick(); x.Tick();
        var all = Mine(capture);
        Assert.Equal(2, all.Length);
        Assert.Contains("released", all[1]);
        Assert.Contains("held at " + Db(floor + 8) + " dB, now " + Db(floor + 13) + " dB", all[1]);
    }

    /// <summary>
    /// #1349 repair 2 (Codex's recheck of repair 1): the hold and release lines
    /// name the threshold in force for the expander's mode, the figure Home says
    /// (<see cref="TxAudioConditioning.GateThresholdDb"/>). In WDSP's mode with
    /// the automatic threshold that is the margin over the room's AVERAGE; at
    /// <c>c68f5bc4</c> both lines named our own expander's unused figure, the
    /// margin over its detector's higher reading. The room is learned unkeyed
    /// through the real policy tick on generated pink noise, where the two
    /// floors differ by several decibels. WDSP's mode is the intent and the gate
    /// record only: nothing here syncs WDSP's expander, so no helper starts.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_hold_and_release_lines_name_the_threshold_Home_says_in_either_expander_mode(bool wdsp)
    {
        using var x = new TxGateOwnerTests.Context();
        using var capture = new HelperTestRig.TraceCapture();
        var g = new TxNoiseGateSetup { Enabled = true, AutoThreshold = true, ThresholdMarginDb = 8f, SideChainFilter = true,
            ExpanderMode = wdsp ? ExpanderModes.Wdsp : ExpanderModes.Jj };
        typeof(TxAudioConditioning).GetField("_gateIntent", Any)!.SetValue(null, g);
        typeof(TxAudioConditioning).GetField("_autoThreshold", Any)!.SetValue(null, true);
        typeof(TxAudioConditioning).GetField("_thresholdMarginDb", Any)!.SetValue(null, 8f);
        x.Cond.SetGateInForce(TxAudioConditioning.ToConditioner(g, true, 8f));

        // The room, learned unkeyed: pink at -50 dBFS, the real policy tick twice a second.
        const int rate = 48000;
        double scale = Math.Pow(10, -50 / 20.0);
        var room = ExpanderStrengthMonotoneTests.Room("pink", 8 * rate, rate, 1349);
        var stereo = new float[960];
        for (int at = 0, b = 0; at + 480 <= room.Length; at += 480, b++)
        {
            for (int i = 0; i < 480; i++) stereo[2 * i] = stereo[2 * i + 1] = (float)(room[at + i] * scale);
            x.Cond.Process(stereo, stereo.Length, rate);
            if (b % 50 == 49) x.Tick();
        }
        x.Tick();
        Assert.True(x.Cond.RoomFloor.HasFloor);
        Assert.True(x.Cond.AutoThresholdInForce);
        float home = TxAudioConditioning.GateThresholdDb;
        float ours = x.Cond.Gate.ThresholdDb;
        Assert.Empty(Mine(capture));                         // nothing held yet, nothing written
        if (wdsp)
        {
            // Positive control: our own expander's unused figure is well away from
            // WDSP's, so the test can tell which one a line names.
            Assert.Equal(x.Cond.RoomFloor.MeanFloorDb + 8f, home, 3);
            Assert.True(ours > home + 3, $"ours {ours:F1} against WDSP's {home:F1}");
        }
        else Assert.Equal(ours, home, 3);

        SetKeyed(x, true); x.Buffer(); x.Tick(); x.Tick();
        var held = Assert.Single(Mine(capture));
        Assert.True(held.Contains("held for the over at " + Db(home) + " dB", StringComparison.Ordinal),
            $"Home says {Db(home)} dB, our own expander holds {Db(ours)} dB; the line: {held}");
        Assert.Equal(home, TxAudioConditioning.GateThresholdDb, 3);   // held: Home says the same mid-over

        SetKeyed(x, false); x.Buffer(); x.Tick();
        var lines = Mine(capture);
        Assert.Equal(2, lines.Length);
        float after = TxAudioConditioning.GateThresholdDb;
        Assert.Contains("released", lines[1]);
        Assert.True(lines[1].Contains("held at " + Db(home) + " dB, now " + Db(after) + " dB", StringComparison.Ordinal),
            $"Home says {Db(home)} dB, then {Db(after)} dB; the line: {lines[1]}");
        if (wdsp) Assert.DoesNotContain(Db(ours) + " dB", string.Join("\n", lines));
    }

    [Fact]
    public void An_over_with_a_threshold_by_hand_or_the_gate_off_holds_nothing_and_writes_nothing()
    {
        using var x = new TxGateOwnerTests.Context();
        using var capture = new HelperTestRig.TraceCapture();
        x.FillMeter();

        TxAudioConditioning.ApplySetup(Gate(auto: false, margin: 8));   // a threshold by hand
        x.Buffer(); x.Tick();
        SetKeyed(x, true); x.Buffer(); x.Tick(); x.Tick();
        SetKeyed(x, false); x.Buffer(); x.Tick();
        Assert.Empty(Mine(capture));

        var off = Gate(auto: true, margin: 8);                          // automatic, but the gate off
        off.Gate.Enabled = false;
        TxAudioConditioning.ApplySetup(off);
        x.Buffer(); x.Tick();
        Assert.False(x.Cond.Gate.Enabled);
        SetKeyed(x, true); x.Buffer(); x.Tick();
        SetKeyed(x, false); x.Buffer(); x.Tick();
        Assert.Empty(Mine(capture));

        // Positive control, same rig and capture: the automatic gate on writes both lines.
        TxAudioConditioning.ApplySetup(Gate(auto: true, margin: 8));
        x.Buffer(); x.Tick();
        SetKeyed(x, true); x.Buffer(); x.Tick();
        SetKeyed(x, false); x.Buffer(); x.Tick();
        Assert.Equal(2, Mine(capture).Length);
    }
}
