using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// A slice jump inside a layer is one sentence, the slice first and then what
/// the layer has on the new slice (#1575). They were two, and the second cut
/// the first before a word of it was heard.
/// </summary>
/// <remarks>
/// Windowless, as <see cref="SplitStateSentenceTests"/> is. The radio command
/// that makes the new slice active is still in the queue when the sentence is
/// said, as it is in the running app, so anything read from "the active slice"
/// is still the old one's.
/// </remarks>
public sealed class LayerSliceJumpSentenceTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private const string B = "Slice B active, 21.200.";
    private const string BSplit = "Slice B active, 21.200. Split, transmitting on slice A, 14.100.";

    private readonly VerbosityLevel _verbosityWas = ScreenReaderOutput.CurrentVerbosity;

    public LayerSliceJumpSentenceTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
    }

    public void Dispose() => ScreenReaderOutput.CurrentVerbosity = _verbosityWas;

    private static void Set(object o, string field, object value) => o.GetType().GetField(field, Any)!.SetValue(o, value);

    /// <summary>On slice A with B beside it, each with its own filter, volume and pan; transmit on <paramref name="tx"/>.</summary>
    private static void On(int tx, Action<TuningDoorTargetTests.Station, KeyCommands> body) => FrequencyRowRig.OnSta(() =>
    {
        SpeechStateReset.Now();
        using var s = new TuningDoorTargetTests.Station(split: true);
        typeof(FlexBase).GetProperty(nameof(FlexBase.CanTransmit))!.GetSetMethod(true)!.Invoke(s.Rig, new object[] { true });
        typeof(FlexBase).GetField("_RXVFO", Any)!.SetValue(s.Rig, 0);
        typeof(FlexBase).GetField("_TXVFO", Any)!.SetValue(s.Rig, tx);
        foreach (var (slice, low, high, gain, pan) in new[] { (s.Slices[0], 100, 2800, 20, 50), (s.Slices[1], 300, 2400, 35, 80) })
        {
            Set(slice, "_filterLow", low);
            Set(slice, "_filterHigh", high);
            Set(slice, "_audioGain", gain);
            Set(slice, "_audioPan", pan);
        }
        // FlexLib finds the active slice in its own list, which the fixture leaves empty.
        ((List<Slice>)typeof(Radio).GetField("_slices", Any)!.GetValue(s.R.Radio)!).AddRange(s.Slices);
        Assert.Equal((100, 2800, 20), (s.Rig.FilterLow, s.Rig.FilterHigh, s.Rig.AudioGain));   // the fixture has an active slice
        var keys = new KeyCommands(new KeyCommandContext { GetRigControl = () => s.Rig, GetPower = () => true }, setDefault: true);
        body(s, keys);
        keys.LiveValueLayer?.Drop();
    });

    private static List<string> Press(KeyCommands keys, Keys k) => FrequencyRowRig.Said(() => Assert.True(keys.DoCommand(k)));

    [Theory]
    [InlineData(1, B)]
    [InlineData(0, BSplit)]
    public void In_the_filter_layer_the_slice_comes_first_then_its_own_filter(int tx, string slice) => On(tx, (s, keys) =>
    {
        keys.EnterFilterLayer();
        string said = Assert.Single(Press(keys, Keys.B | Keys.Shift));
        Assert.StartsWith(slice + " RX filter 300 to 2400", said);
        Assert.Equal(1, s.Rig.RXVFO);
        // And the layer goes on from there: S says the same filter.
        Assert.Equal(said.Substring(slice.Length + 1), Assert.Single(Press(keys, Keys.S)));
    });

    [Fact]
    public void In_the_filter_layers_transmit_group_only_the_slice_is_said() => On(tx: 1, (_, keys) =>
    {
        keys.EnterFilterLayer();
        Press(keys, Keys.T);
        Assert.Equal(new[] { B }, Press(keys, Keys.B | Keys.Shift));
        // Back on receive, the filter is the new slice's.
        Assert.Contains("300 to 2400", Assert.Single(Press(keys, Keys.R)));
    });

    [Theory]
    [InlineData(Keys.V, 1, B, "35")]
    [InlineData(Keys.V, 0, BSplit, "35")]
    [InlineData(Keys.P, 1, B, null)]
    public void In_the_audio_layer_the_slice_comes_first_then_the_value_picked(Keys pick, int tx, string slice, string? value) => On(tx, (_, keys) =>
    {
        keys.EnterAudioLayer(onPan: false);
        string onA = Assert.Single(Press(keys, pick));
        string said = Assert.Single(Press(keys, Keys.B | Keys.Shift));
        Assert.StartsWith(slice + " ", said);
        string tail = said.Substring(slice.Length + 1);
        Assert.NotEqual(onA, tail);
        if (value != null) Assert.Contains(value, tail);
        // The value said is the value the layer now holds.
        var layer = keys.LiveValueLayer!;
        Assert.Equal(tail, layer.DescribeTarget(layer.CurrentTarget!));
    });

    [Fact]
    public void In_the_audio_layer_with_nothing_picked_only_the_slice_is_said() => On(tx: 1, (_, keys) =>
    {
        keys.EnterAudioLayer(onPan: false);
        Assert.Equal(new[] { B }, Press(keys, Keys.B | Keys.Shift));
    });

    /// <summary>A jump that goes nowhere keeps its own sentence with nothing after it.</summary>
    [Theory]
    [InlineData(Keys.A, "Slice A active, 14.100.")]
    [InlineData(Keys.C, null)]
    public void A_jump_to_the_same_slice_or_to_none_has_no_tail(Keys letter, string? expected) => On(tx: 0, (s, keys) =>
    {
        keys.EnterFilterLayer();
        string said = Assert.Single(Press(keys, letter | Keys.Shift));
        Assert.DoesNotContain("filter", said, StringComparison.OrdinalIgnoreCase);
        if (expected != null) Assert.Equal(expected, said);
        Assert.Equal(0, s.Rig.RXVFO);
    });

    /// <summary>Outside a layer the jump says the slice and no more.</summary>
    [Fact]
    public void The_plain_jump_has_no_tail() => On(tx: 1, (_, keys) =>
        Assert.Equal(new[] { B }, FrequencyRowRig.Said(() => typeof(KeyCommands).GetMethod("JumpToSlice", Any)!.Invoke(keys, new object[] { 1 }))));
}
