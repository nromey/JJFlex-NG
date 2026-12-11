#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Flex.Smoothlake.FlexLib;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// #1288 step 4 (decision 5): after every memory recall the client sets the
/// transmit offset from the memory's own direction and size, and clears it for
/// a simplex memory.
/// </summary>
/// <remarks>
/// On the 8600 (2026-11-24, readings 2 and 3) "memory apply" sets the slice's
/// direction and size and leaves tx_offset_freq alone, so a repeater memory
/// recalled simplex on the air and a simplex memory after a repeater one kept
/// the old offset. The tests drive the vendored Radio and Slice over the fake
/// transport and read the commands it was sent, in order.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class RepeaterOffsetRecallTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(RepeaterOffsetRecallTests));
    public void Dispose() => _scope.Dispose();

    private static Memory MemoryOf(RadioCase c, int index, FMTXOffsetDirection direction, double sizeMhz)
    {
        var m = new Memory(c.F.Vendor.Radio, index);
        Field(m, "_offsetDirection", direction);
        Field(m, "_repeaterOffset", sizeMhz);
        return m;
    }

    /// <summary>Recall through the memory keys' own route: the manager, the radio queue.</summary>
    private static List<string> RecallByKeys(RadioCase c, Memory memory)
    {
        var manager = new WpfMemoryManager(c.F.Rig);
        manager.SortedMemories.Add(new WpfMemoryManager.MemoryElement(memory));
        manager.CurrentMemoryChannel = 0;
        c.F.Vendor.Transport.Written.Clear();
        int before = c.F.Vendor.Transport.Commands.Count;
        Assert.True(manager.SelectMemory());
        while (c.F.Rig.q.Count > 0) c.F.Rig.RunQueuedItem(c.F.Rig.q.Dequeue());
        return c.F.Vendor.Transport.Commands.Skip(before).ToList();
    }

    private static RadioCase OnRepeaterBand(string status = "")
    {
        var c = new RadioCase();
        VendorRadioFixture.SetFrequencyCache(c.Tx, 146.94);
        c.F.Vendor.Status(("slice 1 mode=FM " + status).Trim());
        return c;
    }

    [Theory]
    [InlineData(FMTXOffsetDirection.Up, 0.6, 0.6)]
    [InlineData(FMTXOffsetDirection.Down, 0.6, -0.6)]
    [InlineData(FMTXOffsetDirection.Down, 5.0, -5.0)]
    [InlineData(FMTXOffsetDirection.Up, -0.1, 0.1)]       // a size is a size: its own sign is not a direction
    [InlineData(FMTXOffsetDirection.Simplex, 0.6, 0.0)]
    [InlineData(FMTXOffsetDirection.Up, double.NaN, 0.0)]
    public void The_memory_means_its_direction_times_its_size(FMTXOffsetDirection direction, double size, double expected)
    {
        Assert.Equal(expected, FlexBase.MemoryTxOffsetMhz(direction, size), 9);
    }

    [Fact]
    public void A_repeater_memory_recalled_sets_the_transmit_offset_after_the_apply()
    {
        using var c = OnRepeaterBand();
        var sent = RecallByKeys(c, MemoryOf(c, 3, FMTXOffsetDirection.Up, 0.6));
        int apply = sent.FindIndex(x => x.EndsWith("memory apply 3"));
        int offset = sent.FindIndex(x => x.Contains("slice set 1 tx_offset_freq=0.600000"));
        Assert.True(apply >= 0, "the memory was applied: " + string.Join(" | ", sent));
        Assert.True(offset > apply, "the offset follows the apply: " + string.Join(" | ", sent));
    }

    [Fact]
    public void A_minus_memory_sets_a_negative_offset()
    {
        using var c = OnRepeaterBand();
        var sent = RecallByKeys(c, MemoryOf(c, 4, FMTXOffsetDirection.Down, 5.0));
        Assert.Contains(sent, x => x.Contains("slice set 1 tx_offset_freq=-5.000000"));
    }

    [Fact]
    public void A_simplex_memory_after_a_repeater_clears_the_stale_offset()
    {
        // Reading 3: the old offset survived a simplex recall, and the radio
        // transmitted 600 kHz away from the memory's frequency.
        using var c = OnRepeaterBand("tx_offset_freq=0.600000 repeater_offset_dir=UP");
        var sent = RecallByKeys(c, MemoryOf(c, 5, FMTXOffsetDirection.Simplex, 0.6));
        Assert.Contains(sent, x => x.EndsWith("memory apply 5"));
        Assert.Contains(sent, x => x.Contains("slice set 1 tx_offset_freq=0.000000"));
    }

    [Fact]
    public void The_offset_goes_to_the_slice_the_memory_landed_on()
    {
        // Reading 5: "memory apply" lands on the radio's active slice.
        using var c = OnRepeaterBand();
        var other = c.Add(0, 446.0);
        Field(c.Tx, "_active", false); Field(other, "_active", true);
        var sent = RecallByKeys(c, MemoryOf(c, 6, FMTXOffsetDirection.Down, 5.0));
        Assert.Contains(sent, x => x.Contains("slice set 0 tx_offset_freq=-5.000000"));
        Assert.DoesNotContain(sent, x => x.Contains("slice set 1 tx_offset_freq"));
    }

    [Fact]
    public void Recall_from_the_Memories_dialog_takes_the_same_route()
    {
        string main = File.ReadAllText(Path.Combine(IntegrationPassTree.Root, "JJFlexWpf", "MainWindow.xaml.cs"));
        string wiring = main[main.IndexOf("dialog.SelectMemory = (memRef) =>", StringComparison.Ordinal)..];
        wiring = wiring[..wiring.IndexOf("};", StringComparison.Ordinal)];
        // Any receiver: the merge with Sprint 49 puts this inside AskRadioForMode with a local rig.
        Assert.Contains(".RecallMemory(mem)", wiring);
    }
}
