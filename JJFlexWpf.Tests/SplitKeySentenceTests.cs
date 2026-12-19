using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// The split keys say what is true (#1468 repair 1). The Split field's S key
/// said "Split on" whatever happened, so with one slice it announced a split
/// the rig had just refused; and P on a transmit position that named no slice
/// asked for ON, which was refused, so the broken position could not be
/// repaired from the key that was meant to repair it.
/// </summary>
/// <remarks>
/// Windowless, proved: an MTA thread (<see cref="NoiseReductionPerChannelTests.AssertWindowless"/>),
/// earcons silenced (<see cref="QuietRun"/>), a <see cref="MainWindow"/> built
/// as an uninitialized object with only <c>RigControl</c> set, and an
/// unconnected <see cref="FlexBase"/> whose positions and slice roster are set
/// by reflection. The split setting's two delegates stand in for globals.vb's
/// SplitVFOs, which is <see cref="FlexBase.IsSplit"/> and
/// <see cref="FlexBase.ApplySplit"/> and nothing else (pinned in Radios.Tests'
/// SplitWithOneSliceTests; driven on the wire in its SplitDesignationTests).
/// </remarks>
public sealed class SplitKeySentenceTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private readonly FlexBase _rig = new(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
    private readonly FreqOutHandlers _handlers;
    private readonly VerbosityLevel _verbosityWas;
    private readonly List<bool> _asked = new();

    public SplitKeySentenceTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityWas = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
        var main = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        main.RigControl = _rig;
        _handlers = new FreqOutHandlers(main)
        {
            GetSplitVFOs = () => _rig.IsSplit,
            SetSplitVFOs = on => { _asked.Add(on); _rig.ApplySplit(on); },
        };
    }

    public void Dispose()
    {
        ScreenReaderOutput.CurrentVerbosity = _verbosityWas;
        try { _rig.Dispose(); } catch { }
    }

    private void Slices(int count, int rx, int tx, bool canTransmit = true)
    {
        var roster = (List<Slice>)typeof(FlexBase).GetField("mySlices", Any)!.GetValue(_rig)!;
        lock (roster)
        {
            roster.Clear();
            for (int i = 0; i < count; i++) roster.Add((Slice)RuntimeHelpers.GetUninitializedObject(typeof(Slice)));
        }
        typeof(FlexBase).GetField("_RXVFO", Any)!.SetValue(_rig, rx);
        typeof(FlexBase).GetField("_TXVFO", Any)!.SetValue(_rig, tx);
        typeof(FlexBase).GetProperty(nameof(FlexBase.CanTransmit))!.GetSetMethod(true)!.Invoke(_rig, new object[] { canTransmit });
    }

    private static List<string> Said(Action press)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        press();
        return ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToList();
    }

    [Fact]
    public void With_one_slice_the_S_key_says_only_one_slice_is_active_not_split_on()
    {
        Slices(1, rx: 0, tx: 0);
        var said = Said(() => _handlers.SetSplitAndAnnounce(true));
        Assert.Equal(new[] { Lexicon.Get("settings.slice.only_one_active") }, said);
        Assert.False(_rig.IsSplit);
        Assert.Equal(0, _rig.TXVFO);
    }

    [Fact]
    public void With_no_transmit_on_this_connection_the_S_key_says_so()
    {
        Slices(2, rx: 0, tx: 0, canTransmit: false);
        Assert.Equal(new[] { Lexicon.Get("settings.txslice.transmit_unavailable") }, Said(() => _handlers.SetSplitAndAnnounce(true)));
    }

    [Fact]
    public void With_no_transmit_slice_chosen_the_S_key_says_so_and_leaves_it()
    {
        Slices(2, rx: 0, tx: -1);
        Assert.Equal(new[] { Lexicon.Get("settings.slice.no_transmit_slice") }, Said(() => _handlers.SetSplitAndAnnounce(true)));
        Assert.Equal(-1, _rig.TXVFO);
    }

    /// <summary>
    /// The bench's stuck state: transmit at 1, one slice. P asks for split OFF
    /// there, which brings transmit back to slice A, and says "Split off".
    /// Unconnected, the designation is queued nowhere; the position is what is
    /// asserted (the bytes are SplitDesignationTests').
    /// </summary>
    [Fact]
    public void P_on_a_transmit_position_that_names_no_slice_asks_for_off_and_repairs_it()
    {
        Slices(1, rx: 0, tx: 1);
        Assert.True(_rig.TransmitPositionNamesNoSlice);
        var said = Said(_handlers.ToggleSplitAndAnnounce);
        Assert.Equal(new[] { false }, _asked);
        Assert.Equal(0, _rig.TXVFO);
        Assert.Equal(new[] { Lexicon.Get("settings.split.off") }, said);
    }

    /// <summary>Positive control: an ordinary P still toggles, and the sentence is the state read back.</summary>
    [Fact]
    public void Control_with_two_slices_P_toggles_and_says_the_state_read_back()
    {
        Slices(2, rx: 0, tx: 0);
        Assert.Equal(new[] { Lexicon.Get("settings.split.on") }, Said(_handlers.ToggleSplitAndAnnounce));
        Assert.True(_rig.IsSplit);
        Assert.Equal(new[] { Lexicon.Get("settings.split.off") }, Said(_handlers.ToggleSplitAndAnnounce));
        Assert.Equal(new[] { true, false }, _asked);
    }

    /// <summary>The S key and every toggle reach the one road that reads back; none speaks a requested state.</summary>
    [Fact]
    public void Every_split_key_goes_through_the_road_that_reads_back()
    {
        string root = Directory.GetCurrentDirectory();
        while (root != null && !File.Exists(Path.Combine(root, "JJFlexRadio.sln"))) root = Path.GetDirectoryName(root)!;
        Assert.NotNull(root);
        string source = File.ReadAllText(Path.Combine(root!, "JJFlexWpf", "FreqOutHandlers.cs"));
        int start = source.IndexOf("public void AdjustSplit(", StringComparison.Ordinal);
        int end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
        string adjust = source.Substring(start, end - start);
        Assert.Contains("SetSplitAndAnnounce(true)", adjust, StringComparison.Ordinal);
        Assert.DoesNotContain("settings.split.on", adjust, StringComparison.Ordinal);
        Assert.DoesNotContain("SetSplitVFOs", adjust, StringComparison.Ordinal);
    }
}
