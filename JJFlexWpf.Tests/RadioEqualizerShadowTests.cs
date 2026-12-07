using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Sprint 49 noise keys repair 1, B1 of Codex's check (2026-11-27): the radio
/// equaliser's write shadow. The controller believed its own whole curve over
/// the radio's reports for two seconds, so a newer report that arrived inside
/// that window was hidden: Escape sent the layer's entry curve over it, and an
/// arrow on one band sent a whole curve that put every other band back. The
/// rows are Codex's, with the 500 ms pause on a hand-driven clock, beside the
/// 2,500 ms controls and the repeated-press cases the repair must keep.
/// </summary>
/// <remarks>
/// Windowless: MTA asserted in the constructor. The fake radio's queue
/// (<see cref="NoiseFixture.FakeRadio.LagEqWrites"/>) stands for the rig's
/// command queue: a write lands only when the test flushes it, and the fake's
/// stored curve is what the radio last reported. The last two rows run the same
/// cases through a real <see cref="FlexBase"/>, <see cref="FlexNoiseRadio"/>,
/// the real command queue drained by hand and the vendor
/// <see cref="Equalizer.StatusUpdate"/>, over a command channel that records and
/// refuses to connect (<see cref="NoiseSliceJumpSeamTests"/>' bench). In the
/// transmit conditioning statics collection because the layer's picture reads
/// <see cref="TxAudioConditioning"/>'s statics.
/// </remarks>
[Collection("Transmit conditioning statics")]
public sealed class RadioEqualizerShadowTests
{
    private const string Layer = NoiseController.LayerSource;
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    public RadioEqualizerShadowTests() => NoiseReductionPerChannelTests.AssertWindowless();

    // ── helpers ──

    private static FlexBase.EqSettings Flat() => new FlexBase.TxEqSettings();

    private static DenoiseDirection Side(bool transmit) => transmit ? DenoiseDirection.Transmit : DenoiseDirection.Receive;

    private static int Band(NoiseFixture f, DenoiseDirection side, int band) => FlexBase.GetEqBand(f.Radio.RadioEq[side], band);

    /// <summary>The radio has reported both equalisers, flat and off; its writes queue as the rig's do; the clock is the test's.</summary>
    private static NoiseFixture Lagged(Func<long> clock)
    {
        var f = new NoiseFixture(clock: clock);
        f.Radio.RadioEq[DenoiseDirection.Receive] = Flat();
        f.Radio.RadioEq[DenoiseDirection.Transmit] = Flat();
        f.Radio.LagEqWrites = true;
        return f;
    }

    /// <summary>Another client, Home's dialog or the radio: a newer report of one band.</summary>
    private static void ElsewhereSets(NoiseFixture f, DenoiseDirection side, int band, int level) =>
        FlexBase.SetEqBand(f.Radio.RadioEq[side], band, level);

    private const int Hz32 = 0, Hz8k = 8;

    // ── Escape after a newer report (Codex's first row) ──

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Escape_keeps_a_newer_report_that_arrived_inside_the_window(bool transmit)
    {
        long now = 0;
        using var f = Lagged(() => now);
        var side = Side(transmit);
        var snap = f.Noise.TakeSnapshot();
        f.Noise.ToggleRadioEqualizer(side, Layer);              // Ctrl+E: on
        f.Radio.FlushEq();                                      // the queued apply has run
        now += 500;                                             // well inside the two seconds
        ElsewhereSets(f, side, Hz8k, 7);
        int writes = f.Radio.EqWrites.Count;

        f.Noise.RestoreSnapshot(snap, Layer);
        f.Radio.FlushEq();
        Assert.Equal(7, Band(f, side, Hz8k));                   // the newer +7 stands
        Assert.Equal(writes, f.Radio.EqWrites.Count);           // the side no longer reads as the layer left it
        Assert.True(f.Radio.RadioEq[side].Enabled);
        Assert.True(f.Noise.LastRestoreLeftRadioDifferences);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Control_Escape_keeps_the_same_newer_report_after_the_window(bool transmit)
    {
        long now = 0;
        using var f = Lagged(() => now);
        var side = Side(transmit);
        var snap = f.Noise.TakeSnapshot();
        f.Noise.ToggleRadioEqualizer(side, Layer);
        f.Radio.FlushEq();
        now += 2500;
        ElsewhereSets(f, side, Hz8k, 7);
        int writes = f.Radio.EqWrites.Count;

        f.Noise.RestoreSnapshot(snap, Layer);
        f.Radio.FlushEq();
        Assert.Equal(7, Band(f, side, Hz8k));
        Assert.Equal(writes, f.Radio.EqWrites.Count);
    }

    // ── An arrow after a newer report (Codex's second row) ──

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Up_on_32_Hz_after_a_newer_8_kHz_report_inside_the_window_leaves_8_kHz_alone(bool transmit)
    {
        long now = 0;
        using var f = Lagged(() => now);
        var side = Side(transmit);
        var snap = f.Noise.TakeSnapshot();
        f.Noise.ToggleRadioEqualizer(side, Layer);
        f.Radio.FlushEq();
        now += 500;
        ElsewhereSets(f, side, Hz8k, 7);

        f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer);
        Assert.EndsWith(":on:1,0,0,0,0,0,0,0,7", f.Radio.EqWrites[^1]);
        f.Radio.FlushEq();
        Assert.Equal(1, Band(f, side, Hz32));
        Assert.Equal(7, Band(f, side, Hz8k));

        // And Escape after it: the newer +7 came before the layer's next edit,
        // so it is what Escape goes back to; only the layer's 32 Hz step goes.
        f.Noise.RestoreSnapshot(snap, Layer);
        f.Radio.FlushEq();
        Assert.Equal(0, Band(f, side, Hz32));
        Assert.Equal(7, Band(f, side, Hz8k));
    }

    [Fact]
    public void Control_Up_on_32_Hz_after_the_same_report_after_the_window_leaves_8_kHz_alone()
    {
        long now = 0;
        using var f = Lagged(() => now);
        var side = DenoiseDirection.Transmit;
        f.Noise.TakeSnapshot();
        f.Noise.ToggleRadioEqualizer(side, Layer);
        f.Radio.FlushEq();
        now += 2500;
        ElsewhereSets(f, side, Hz8k, 7);
        f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer);
        f.Radio.FlushEq();
        Assert.Equal(1, Band(f, side, Hz32));
        Assert.Equal(7, Band(f, side, Hz8k));
    }

    // ── Repeated presses across a queued apply the radio has not echoed ──

    [Fact]
    public void Three_quick_presses_step_from_what_the_layer_asked_while_none_is_echoed_and_Escape_still_owns_the_side()
    {
        long now = 0;
        using var f = Lagged(() => now);
        var side = DenoiseDirection.Receive;
        var snap = f.Noise.TakeSnapshot();
        f.Noise.ToggleRadioEqualizer(side, Layer);
        now += 100; f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer);
        now += 100; f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer);
        now += 100; f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer);
        Assert.EndsWith(":on:3,0,0,0,0,0,0,0,0", f.Radio.EqWrites[^1]);
        Assert.Equal(3, f.Noise.RadioEqualizerLevel(side, Hz32));
        Assert.True(f.Noise.RadioEqualizerOn(side));
        Assert.Equal(0, Band(f, side, Hz32));                   // the radio itself has echoed none of them

        // Escape with all of it still queued: the side reads as the layer left it.
        int writes = f.Radio.EqWrites.Count;
        Assert.True(f.Noise.RestoreSnapshot(snap, Layer));
        Assert.Equal(writes + 1, f.Radio.EqWrites.Count);
        f.Radio.FlushEq();
        Assert.False(f.Radio.RadioEq[side].Enabled);
        Assert.Equal(0, Band(f, side, Hz32));
    }

    [Fact]
    public void An_echo_of_an_earlier_press_does_not_end_the_wait_for_a_later_one()
    {
        long now = 0;
        using var f = Lagged(() => now);
        var side = DenoiseDirection.Transmit;
        f.Noise.TakeSnapshot();
        f.Noise.ToggleRadioEqualizer(side, Layer);
        f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer);
        f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer);
        f.Radio.FlushOneEq();                                   // the switch lands
        f.Radio.FlushOneEq();                                   // the first step lands: 32 Hz reads 1
        Assert.Equal(1, Band(f, side, Hz32));
        now += 300;

        Assert.Equal(2, f.Noise.RadioEqualizerLevel(side, Hz32)); // still waiting for the second
        f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer);
        Assert.EndsWith(":on:3,0,0,0,0,0,0,0,0", f.Radio.EqWrites[^1]);
        f.Radio.FlushEq();
        Assert.Equal(3, Band(f, side, Hz32));
    }

    // ── A newer report arriving between two presses, inside the window ──

    [Fact]
    public void A_newer_report_on_another_band_between_two_echoed_presses_is_kept_by_the_next()
    {
        long now = 0;
        using var f = Lagged(() => now);
        var side = DenoiseDirection.Receive;
        f.Noise.TakeSnapshot();
        f.Noise.ToggleRadioEqualizer(side, Layer);
        f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer);
        f.Radio.FlushEq();
        now += 500;
        ElsewhereSets(f, side, Hz8k, 7);

        f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer);
        Assert.EndsWith(":on:2,0,0,0,0,0,0,0,7", f.Radio.EqWrites[^1]);
        f.Radio.FlushEq();
        Assert.Equal(2, Band(f, side, Hz32));
        Assert.Equal(7, Band(f, side, Hz8k));
    }

    [Fact]
    public void A_newer_report_on_another_band_while_the_layers_press_is_still_queued_is_carried_by_the_next_press()
    {
        long now = 0;
        using var f = Lagged(() => now);
        var side = DenoiseDirection.Transmit;
        f.Noise.TakeSnapshot();
        f.Noise.ToggleRadioEqualizer(side, Layer);
        f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer); // queued, not echoed
        now += 500;
        ElsewhereSets(f, side, Hz8k, 7);                         // the radio reports 8 kHz: the switch and 32 Hz still read as before

        Assert.True(f.Noise.RadioEqualizerOn(side));             // the layer's own waiting writes still stand
        Assert.Equal(1, f.Noise.RadioEqualizerLevel(side, Hz32));
        Assert.Equal(7, f.Noise.RadioEqualizerLevel(side, Hz8k)); // and the newer report is seen
        f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer);
        Assert.EndsWith(":on:2,0,0,0,0,0,0,0,7", f.Radio.EqWrites[^1]);
    }

    [Fact]
    public void A_value_the_layer_did_not_send_on_a_band_it_is_waiting_on_is_taken_as_newer()
    {
        long now = 0;
        using var f = Lagged(() => now);
        var side = DenoiseDirection.Receive;
        f.Noise.TakeSnapshot();
        f.Noise.ToggleRadioEqualizer(side, Layer);
        f.Radio.FlushEq();
        f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer); // asks for 1, queued
        now += 500;
        ElsewhereSets(f, side, Hz32, 5);                         // the radio reports 5: neither the old 0 nor the asked 1

        Assert.Equal(5, f.Noise.RadioEqualizerLevel(side, Hz32));
        f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer);
        Assert.EndsWith(":on:6,0,0,0,0,0,0,0,0", f.Radio.EqWrites[^1]);
    }

    [Fact]
    public void A_write_the_radio_never_echoes_is_believed_no_longer_than_the_window()
    {
        long now = 0;
        using var f = Lagged(() => now);
        var side = DenoiseDirection.Transmit;
        f.Noise.TakeSnapshot();
        f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer);
        now += 1900;
        Assert.Equal(1, f.Noise.RadioEqualizerLevel(side, Hz32));
        now += 200;
        Assert.Equal(0, f.Noise.RadioEqualizerLevel(side, Hz32)); // the radio's own report again
    }

    [Fact]
    public void A_put_back_still_queued_reads_as_put_back_so_reopening_the_layer_at_once_starts_from_it()
    {
        long now = 0;
        using var f = Lagged(() => now);
        var side = DenoiseDirection.Receive;
        var snap = f.Noise.TakeSnapshot();
        f.Noise.ToggleRadioEqualizer(side, Layer);
        f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer);
        f.Radio.FlushEq();
        now += 3000;                                            // the layer's writes long echoed
        Assert.True(f.Noise.RestoreSnapshot(snap, Layer));      // the put-back is queued, not echoed
        now += 200;

        Assert.False(f.Noise.RadioEqualizerOn(side));
        Assert.Equal(0, f.Noise.RadioEqualizerLevel(side, Hz32));
        var again = f.Noise.TakeSnapshot();                     // JJ key N straight away
        f.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer);
        Assert.EndsWith(":off:1,0,0,0,0,0,0,0,0", f.Radio.EqWrites[^1]);
        f.Radio.FlushEq();
        f.Noise.RestoreSnapshot(again, Layer);
        f.Radio.FlushEq();
        Assert.False(f.Radio.RadioEq[side].Enabled);
        Assert.Equal(0, Band(f, side, Hz32));
    }

    // ── The same rows through the real seam ──

    /// <summary>
    /// A real FlexBase over a vendor <see cref="Radio"/> holding vendor receive
    /// and transmit <see cref="Equalizer"/> objects, flat and off, with the
    /// noise controller over <see cref="FlexNoiseRadio"/> and a clock the test
    /// moves. No socket: the command channel records and refuses to connect.
    /// </summary>
    private sealed class Seam : IDisposable
    {
        private sealed class WireCapture : CommandCommunicationBase
        {
            public List<string> Commands { get; } = new();
            public WireCapture() => PublishConnected(BeginConnection());
            public override System.Net.IPAddress? LocalIp { get; set; }
            public override bool Connect(System.Net.IPAddress ip, int port, int source, out CommandConnection? connection) =>
                throw new InvalidOperationException("No connection is made in this test.");
            public override void Disconnect() { }
            public override void Write(string value) => Commands.Add(value[(value.IndexOf('|') + 1)..].Trim());
        }

        private static void Set(object o, string field, object? value) => o.GetType().GetField(field, Hidden)!.SetValue(o, value);
        private static object Get(object o, string field) => o.GetType().GetField(field, Hidden)!.GetValue(o)!;

        private readonly FlexBaseGlobals _globals;
        private readonly object _queue;
        private readonly WireCapture _wire = new();
        public readonly NoiseFixture F;
        public readonly FlexBase Rig;
        public readonly Radio Radio;
        public readonly Equalizer Rx, Tx;
        public readonly NoiseController Noise;
        public long Now = 1_000_000;

        public Seam()
        {
            _globals = FlexBaseGlobals.Capture();
            try
            {
                F = new NoiseFixture();
                Rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
                Radio = (Radio)Activator.CreateInstance(typeof(Radio), Hidden, null, new object[] { false }, null)!;
                Set(Radio, "_commandCommunication", _wire);
                Equalizer NewEq(EqualizerSelect which)
                {
                    var eq = (Equalizer)Activator.CreateInstance(typeof(Equalizer), Hidden, null, new object[] { Radio, which }, null)!;
                    typeof(Radio).GetMethod("AddEqualizer", Hidden)!.Invoke(Radio, new object[] { eq });
                    return eq;
                }
                Rx = NewEq(EqualizerSelect.RX);
                Tx = NewEq(EqualizerSelect.TX);
                Set(Rig, "theRadio", Radio);
                _queue = Get(Rig, "q");
                _queue.GetType().GetProperty("MainLoop")!.SetValue(_queue, true);
                var adapter = new FlexNoiseRadio(Rig);
                Noise = new NoiseController(F.Catalog, () => adapter, () => F.Pipeline, () => F.Config, () => { },
                    F.Spoken, F.Held, F.Clock, F.Cost, clock: () => Now);
                Noise.TransmitGate = new TransmitNoiseSurfaceTests.FakeGate();
            }
            catch
            {
                try
                {
                    if (Rig != null) { try { Set(Rig, "theRadio", null); Rig.Dispose(); } catch { } }
                    F?.Dispose();
                }
                finally { _globals.Dispose(); }
                throw;
            }
        }

        public Equalizer Eq(DenoiseDirection side) => side == DenoiseDirection.Transmit ? Tx : Rx;

        /// <summary>Everything the wire carried from here on.</summary>
        public int Mark => _wire.Commands.Count;
        public IEnumerable<string> SentSince(int mark) => _wire.Commands.Skip(mark);

        /// <summary>Run the queued commands as the main loop would.</summary>
        public void Drain()
        {
            while ((int)_queue.GetType().GetProperty("Count")!.GetValue(_queue)! > 0)
            {
                var item = _queue.GetType().GetMethod("Dequeue")!.Invoke(_queue, null)!;
                ((Delegate)item.GetType().GetField("Item")!.GetValue(item)!).DynamicInvoke();
            }
        }

        public void Dispose()
        {
            try
            {
                Set(Rig, "theRadio", null);
                Rig.Dispose();
                F.Dispose();
            }
            finally { _globals.Dispose(); }
        }
    }

    private static void AssertTheSeamIsSafe()
    {
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Through_the_real_seam_Escape_keeps_a_newer_status_that_arrived_inside_the_window(bool transmit)
    {
        AssertTheSeamIsSafe();
        using var s = new Seam();
        var side = Side(transmit);
        var snap = s.Noise.TakeSnapshot();
        s.Noise.ToggleRadioEqualizer(side, Layer);
        s.Drain();
        Assert.True(s.Eq(side).EQ_enabled);
        s.Now += 500;
        s.Eq(side).StatusUpdate("8000Hz=7");                     // the radio's status, through the vendor parser

        int mark = s.Mark;
        s.Noise.RestoreSnapshot(snap, Layer);
        s.Drain();
        Assert.Equal(7, s.Eq(side).level_8000Hz);
        Assert.DoesNotContain(s.SentSince(mark), c => c.Contains("8000Hz", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Through_the_real_seam_Up_on_32_Hz_after_a_newer_8_kHz_status_sends_32_Hz_only(bool transmit)
    {
        AssertTheSeamIsSafe();
        using var s = new Seam();
        var side = Side(transmit);
        s.Noise.TakeSnapshot();
        s.Noise.ToggleRadioEqualizer(side, Layer);
        s.Drain();
        s.Now += 500;
        s.Eq(side).StatusUpdate("8000Hz=7");

        int mark = s.Mark;
        s.Noise.AdjustRadioEqualizerBand(side, Hz32, +1, Layer);
        s.Drain();
        Assert.Equal(1, s.Eq(side).level_32Hz);
        Assert.Equal(7, s.Eq(side).level_8000Hz);
        var sent = s.SentSince(mark).ToList();
        Assert.Contains(sent, c => c.EndsWith("32Hz=1", StringComparison.Ordinal));
        Assert.DoesNotContain(sent, c => c.Contains("8000Hz", StringComparison.Ordinal));
    }
}
