using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Input;
using JJFlexWpf.Controls;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Split is a state, said the same way by every door that changes the active
/// or the transmit slice (#1547, ruled 2026-12-27): whenever the slice you are
/// on is not the one that transmits, both slices and their frequencies are
/// said, read back.
/// </summary>
/// <remarks>
/// Windowless: the radio is <see cref="TuningDoorTargetTests.Station"/>, a real
/// <see cref="FlexBase"/> with two vendor slices over a fake transport, and
/// the keys go to the fields' real handlers on a private thread that hosts
/// nothing (<see cref="FrequencyRowRig.OnSta"/>).
/// </remarks>
public sealed class SplitStateSentenceTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    // Slice A, 14.100, active. Slice B, 21.200, transmits.
    private const string ActiveASplit = "Slice A active, 14.100. Split, transmitting on slice B, 21.200.";
    private const string CycledToASplit = "Slice A, 14.100 USB, yours. Split, transmitting on slice B, 21.200.";
    private const string OnBothSides = "Split on. Listening on slice A, 14.100. Transmitting on slice B, 21.200.";

    private readonly VerbosityLevel _verbosityWas = ScreenReaderOutput.CurrentVerbosity;

    public SplitStateSentenceTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
    }

    public void Dispose() => ScreenReaderOutput.CurrentVerbosity = _verbosityWas;

    private static void On(int rx, int tx, Action<TuningDoorTargetTests.Station> body) => FrequencyRowRig.OnSta(() =>
    {
        using var s = new TuningDoorTargetTests.Station(split: true);
        typeof(FlexBase).GetProperty(nameof(FlexBase.CanTransmit))!.GetSetMethod(true)!.Invoke(s.Rig, new object[] { true });
        s.Tuning.GetSplitVFOs = () => s.Rig.IsSplit;
        s.Tuning.SetSplitVFOs = s.Rig.ApplySplit;
        typeof(FlexBase).GetField("_RXVFO", Any)!.SetValue(s.Rig, rx);
        typeof(FlexBase).GetField("_TXVFO", Any)!.SetValue(s.Rig, tx);
        body(s);
    });

    private static List<string> Press(TuningDoorTargetTests.Station s, string field, Key key)
    {
        var f = new FrequencyDisplay.DisplayField(field, 3, "", "") { Label = field };
        var e = FrequencyRowRig.KeyDown(key);
        var said = FrequencyRowRig.Said(() =>
        {
            switch (field)
            {
                case "Slice": s.Tuning.AdjustSlice(f, e); break;
                case "SliceOps": s.Tuning.AdjustSliceOps(f, e); break;
                case "Split": s.Tuning.AdjustSplit(f, e); break;
                case "TxSlice": s.Tuning.AdjustTxSlice(f, e); break;
                default: throw new ArgumentException(field);
            }
        });
        Assert.True(e.Handled);
        return said;
    }

    private static string WithoutOwner(string said) => said.Replace(", yours", "", StringComparison.Ordinal);

    [Theory]
    [InlineData("Slice", Key.A, ActiveASplit)]
    [InlineData("Slice", Key.D0, ActiveASplit)]
    [InlineData("SliceOps", Key.A, ActiveASplit)]
    [InlineData("Slice", Key.Space, CycledToASplit)]
    [InlineData("Slice", Key.V, CycledToASplit)]
    [InlineData("SliceOps", Key.V, CycledToASplit)]
    [InlineData("Split", Key.V, CycledToASplit)]
    public void Going_to_a_slice_that_does_not_transmit_says_split_and_where_transmit_is(string field, Key key, string expected) =>
        On(rx: 1, tx: 1, s =>
        {
            var said = Press(s, field, key);
            Assert.Equal(0, s.Rig.RXVFO);
            Assert.Equal(WithoutOwner(expected), WithoutOwner(Assert.Single(said)));
        });

    [Fact]
    public void The_JJ_keys_slice_jump_says_split_and_where_transmit_is() => On(rx: 1, tx: 1, s =>
    {
        var keys = new KeyCommands(new KeyCommandContext { GetRigControl = () => s.Rig, GetPower = () => true }, setDefault: true);
        var said = FrequencyRowRig.Said(() => typeof(KeyCommands).GetMethod("JumpToSlice", Any)!.Invoke(keys, new object[] { 0 }));
        Assert.Equal(new[] { ActiveASplit }, said);
    });

    [Fact]
    public void Going_to_the_slice_that_transmits_does_not_mention_split() => On(rx: 0, tx: 1, s =>
    {
        Assert.True(s.Rig.IsSplit);
        Assert.Equal(new[] { "Slice B active, 21.200." }, Press(s, "Slice", Key.B));
    });

    [Fact]
    public void With_no_transmit_slice_going_to_a_slice_is_not_split() => On(rx: 1, tx: -1, s =>
        Assert.Equal(new[] { "Slice A active, 14.100." }, Press(s, "Slice", Key.A)));

    [Fact]
    public void The_split_key_says_both_sides_and_then_off_with_the_transmit_slice() => On(rx: 0, tx: 0, s =>
    {
        Assert.Equal(new[] { OnBothSides }, Press(s, "Split", Key.P));
        Assert.Equal(new[] { "Split off. Slice A transmit, 14.100." }, Press(s, "Split", Key.P));
    });

    /// <summary>The frequencies are what the slices are on after the change, not a number kept from before it.</summary>
    [Fact]
    public void The_split_key_reads_the_frequencies_back() => On(rx: 0, tx: 0, s =>
    {
        s.Reports(1, 21.305);
        Assert.Equal(new[] { "Split on. Listening on slice A, 14.100. Transmitting on slice B, 21.305." }, Press(s, "Split", Key.S));
    });

    [Theory]
    [InlineData("Slice", Key.T, "Slice A transmit, 14.100. Split off")]
    [InlineData("SliceOps", Key.T, "Slice A transmit, 14.100. Split off")]
    [InlineData("TxSlice", Key.Space, "Slice A transmit, 14.100. Split off")]
    [InlineData("TxSlice", Key.A, "Slice A transmit, 14.100. Split off")]
    [InlineData("TxSlice", Key.Up, "Slice A transmit, 14.100. Split off")]
    [InlineData("Slice", Key.OemPlus, "Slice A transceive, 14.100. Split off")]
    [InlineData("SliceOps", Key.OemPlus, "Slice A transceive, 14.100. Split off")]
    [InlineData("Split", Key.OemPlus, "Slice A transceive, 14.100. Split off")]
    public void Bringing_transmit_to_the_slice_you_are_on_says_that_split_went_off(string field, Key key, string expected) =>
        On(rx: 0, tx: 1, s =>
        {
            Assert.Equal(new[] { expected }, Press(s, field, key));
            Assert.Equal(0, s.Rig.TXVFO);
        });

    [Fact]
    public void Setting_the_transmit_slice_you_already_have_says_nothing_of_split() => On(rx: 0, tx: 0, s =>
        Assert.Equal(new[] { "Slice A transmit, 14.100." }, Press(s, "Slice", Key.T)));

    [Theory]
    [InlineData(Key.B)]
    [InlineData(Key.Up)]
    public void Sending_transmit_to_another_slice_says_split_on_with_both_sides(Key key) => On(rx: 0, tx: 0, s =>
        Assert.Equal(new[] { OnBothSides }, Press(s, "TxSlice", key)));

    /// <summary>The equals key's second press goes back to split, and says it the same way.</summary>
    [Fact]
    public void The_equals_key_going_back_to_split_says_both_sides() => On(rx: 0, tx: 1, s =>
    {
        Press(s, "Split", Key.OemPlus);
        Assert.Equal(new[] { OnBothSides }, Press(s, "Split", Key.OemPlus));
    });

    // ── releasing a slice (repair round 1) ──

    /// <summary>Press, and then the radio is told: the sentence comes when the slice has gone (#1597).</summary>
    private static List<string> Release(TuningDoorTargetTests.Station s, string method)
    {
        s.RemovalsLand();
        return FrequencyRowRig.Said(() =>
        {
            typeof(FreqOutHandlers).GetMethod(method, Any)!.Invoke(s.Tuning, null);
            s.RunQueue();
        });
    }

    /// <summary>You listen on A and transmit on B: letting A go moves you to B, and split is off.</summary>
    [Fact]
    public void Releasing_the_slice_you_are_on_says_that_split_went_off() => On(rx: 0, tx: 1, s =>
        Assert.Equal(new[] { "Slice A released, 1 active. Split off" }, Release(s, "ReleaseActiveSliceAndAnnounce")));

    /// <summary>Three slices, transmitting on B and listening on C: letting C go puts you on A, still in split.</summary>
    [Fact]
    public void Releasing_the_slice_you_are_on_and_landing_in_split_says_both_sides() => On(rx: 2, tx: 1, s =>
    {
        typeof(TuningDoorTargetTests.Station).GetMethod("Add", Any)!.Invoke(s, new object[] { 2, false, true, 7.150 });
        typeof(FlexBase).GetField("_RXVFO", Any)!.SetValue(s.Rig, 2);
        typeof(FlexBase).GetField("_TXVFO", Any)!.SetValue(s.Rig, 1);
        Assert.Equal(new[] { "Slice C released, 2 active. " + OnBothSides }, Release(s, "ReleaseActiveSliceAndAnnounce"));
    });

    [Fact]
    public void Releasing_the_extra_slices_says_that_split_went_off() => On(rx: 0, tx: 1, s =>
        Assert.Equal(new[] { "Released 1 extra slice, slice A active. Split off" }, Release(s, "ReleaseAllExtraSlicesAndAnnounce")));

    /// <summary>The control: with no split before or after, a release says what it always has.</summary>
    [Fact]
    public void Releasing_without_split_says_nothing_of_it() => On(rx: 0, tx: 0, s =>
    {
        Assert.Equal(new[] { "Slice A released, 1 active" }, Release(s, "ReleaseActiveSliceAndAnnounce"));
        Assert.False(s.Rig.IsSplit);
    });

    /// <summary>Every door that releases a slice says it through the one helper: the doors a test cannot press are held from source.</summary>
    [Theory]
    [InlineData("FreqOutHandlers.cs", 1)]
    [InlineData("SliceDoors.cs", 1)]   // the extras, for all four doors (#1617)
    [InlineData("NativeMenuBar.cs", 1)]
    [InlineData("Controls/ScreenFieldsPanel.xaml.cs", 1)]
    public void Every_release_door_says_the_split_state_through_the_one_helper(string file, int doors)
    {
        string source = File.ReadAllText(Path.Combine(Root(), "JJFlexWpf", file));
        int releases = Regex.Matches(source, @"ig\.(ReleaseActiveSlice|ReleaseAllExtraSlices)\(").Count;
        Assert.Equal(doors, releases);
        Assert.Equal(doors, Regex.Matches(source, @"SliceSentence\.Released\(").Count);
    }

    private static string Root()
    {
        string root = Directory.GetCurrentDirectory();
        while (!File.Exists(Path.Combine(root, "JJFlexRadio.sln"))) root = Path.GetDirectoryName(root)!;
        return root;
    }

    /// <summary>The menu's rows are built only for a window, so their one call each is held from source.</summary>
    [Fact]
    public void The_slice_menus_rows_ask_the_same_place()
    {
        string menu = File.ReadAllText(Path.Combine(Root(), "JJFlexWpf", "NativeMenuBar.cs"));
        Assert.Contains("rig.RXVFO = sliceNum;", menu, StringComparison.Ordinal);
        Assert.Contains("string sentence = SliceSentence.Active(rig);", menu, StringComparison.Ordinal);
        Assert.Contains("SpeakAfterMenuClose(SliceSentence.Transmit(Rig, wasSplit)", menu, StringComparison.Ordinal);
    }
}
