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
        var keys = new KeyCommands(new KeyCommandContext { GetRigControl = () => s.Rig, GetPower = () => true, GetMainWindow = () => s.Main }, setDefault: true);
        s.Tuning.FilterPresets = new FilterPresets();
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

    // ── and everything the layer does from there is for the new slice (repair 1) ──

    /// <summary>The write commands, once the queue has run. Slice A reports itself active throughout.</summary>
    private static string[] Run(TuningDoorTargetTests.Station s)
    {
        Assert.True(s.Slices[0].Active, "slice A still says it is active, as it does until the radio answers");
        lock (s.R.Transport.Written) s.R.Transport.Written.Clear();
        s.RunQueue();
        Assert.True(s.Slices[0].Active);
        lock (s.R.Transport.Written) return s.R.Transport.Written.ToArray();
    }

    [Fact]
    public void The_volume_arrow_after_a_jump_moves_the_new_slices_volume() => On(tx: 1, (s, keys) =>
    {
        keys.EnterAudioLayer(onPan: false);
        Press(keys, Keys.V);
        Press(keys, Keys.B | Keys.Shift);
        Press(keys, Keys.Up);
        Run(s);
        Assert.Equal((20, 40), (s.Slices[0].AudioGain, s.Slices[1].AudioGain));
        Press(keys, Keys.Escape);
        Run(s);
        Assert.Equal((20, 35), (s.Slices[0].AudioGain, s.Slices[1].AudioGain));
    });

    [Fact]
    public void The_mute_key_after_a_jump_mutes_the_new_slice() => On(tx: 1, (s, keys) =>
    {
        keys.EnterAudioLayer(onPan: false);
        Press(keys, Keys.B | Keys.Shift);
        Press(keys, Keys.M | Keys.Control);
        Run(s);
        Assert.Equal((false, true), (s.Slices[0].Mute, s.Slices[1].Mute));
    });

    /// <summary>The keys, then the edges B ends with. The bracket goes to a preset, the arrows move the filter.</summary>
    [Theory]
    [InlineData(Keys.Right)]
    [InlineData(Keys.Up | Keys.Control)]
    [InlineData(Keys.OemCloseBrackets | Keys.Alt)]
    public void A_filter_key_after_a_jump_moves_the_new_slices_filter_and_Escape_puts_that_back(Keys key) => On(tx: 1, (s, keys) =>
    {
        keys.EnterFilterLayer();
        Press(keys, Keys.B | Keys.Shift);
        Press(keys, key);
        FrequencyRowRig.Said(() => Run(s));
        Assert.Equal((100, 2800), (s.Slices[0].FilterLow, s.Slices[0].FilterHigh));
        Assert.NotEqual((300, 2400), (s.Slices[1].FilterLow, s.Slices[1].FilterHigh));
        Press(keys, Keys.Escape);
        Run(s);
        Assert.Equal((100, 2800), (s.Slices[0].FilterLow, s.Slices[0].FilterHigh));
        Assert.Equal((300, 2400), (s.Slices[1].FilterLow, s.Slices[1].FilterHigh));
    });

    /// <summary>B is on lower sideband, where the filter lies below zero: A's limits would push it to the other side.</summary>
    [Fact]
    public void The_limits_after_a_jump_are_the_new_slices_modes() => On(tx: 1, (s, keys) =>
    {
        Set(s.Slices[1], "_demodMode", "LSB");
        Set(s.Slices[1], "_filterLow", -2400);
        Set(s.Slices[1], "_filterHigh", -300);
        keys.EnterFilterLayer();
        Press(keys, Keys.B | Keys.Shift);
        Press(keys, Keys.Left);
        FrequencyRowRig.Said(() => Run(s));
        Assert.True(s.Slices[1].FilterLow < -2400, "the low edge is " + s.Slices[1].FilterLow);
        Assert.True(s.Slices[1].FilterHigh < -300, "the high edge is " + s.Slices[1].FilterHigh);
    });

    /// <summary>Pressed on B, and by the time the queue runs B stands at another position: still B's.</summary>
    [Fact]
    public void The_slice_is_the_one_you_were_on_when_you_pressed() => On(tx: 1, (s, keys) =>
    {
        keys.EnterAudioLayer(onPan: false);
        Press(keys, Keys.V);
        Press(keys, Keys.B | Keys.Shift);
        Press(keys, Keys.Up);
        Press(keys, Keys.P);
        Press(keys, Keys.Up);
        var ours = (List<Slice>)typeof(FlexBase).GetField("mySlices", Any)!.GetValue(s.Rig)!;
        lock (ours) ours.Reverse();
        Run(s);
        Assert.Equal((20, 40), (s.Slices[0].AudioGain, s.Slices[1].AudioGain));
        Assert.Equal((50, 85), (s.Slices[0].AudioPan, s.Slices[1].AudioPan));
    });

    /// <summary>B ends after the key and before our own list knows: its number may be another slice's, so nothing is written.</summary>
    [Fact]
    public void Nothing_is_written_to_a_slice_whose_life_has_ended() => On(tx: 1, (s, keys) =>
    {
        keys.EnterAudioLayer(onPan: false);
        Press(keys, Keys.V);
        Press(keys, Keys.B | Keys.Shift);
        Press(keys, Keys.Up);
        Press(keys, Keys.P);
        Press(keys, Keys.Up);
        s.Rig.SetVFOFilter(1, 400, 2200);
        Set(s.Slices[1], "_lifeEnded", true);
        Assert.Empty(Run(s));
        Assert.Equal((35, 80, 300, 2400), (s.Slices[1].AudioGain, s.Slices[1].AudioPan, s.Slices[1].FilterLow, s.Slices[1].FilterHigh));
    });

    /// <summary>Both slices on Wide, and the bracket pressed on each before the radio has either: one step each. Twice on B is two.</summary>
    [Theory]
    [InlineData(1, 3100)]
    [InlineData(2, 4100)]
    public void Each_slice_steps_its_own_presets(int pressesOnB, int expected) => On(tx: 1, (s, keys) =>
    {
        Set(s.Slices[1], "_filterLow", 100);
        Set(s.Slices[1], "_filterHigh", 2800);
        keys.EnterFilterLayer();
        Press(keys, Keys.OemCloseBrackets | Keys.Alt);
        Press(keys, Keys.B | Keys.Shift);
        for (int i = 0; i < pressesOnB; i++) Press(keys, Keys.OemCloseBrackets | Keys.Alt);
        FrequencyRowRig.Said(() => Run(s));
        Assert.Equal((100, 3100), (s.Slices[0].FilterLow, s.Slices[0].FilterHigh));
        Assert.Equal((100, expected), (s.Slices[1].FilterLow, s.Slices[1].FilterHigh));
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
