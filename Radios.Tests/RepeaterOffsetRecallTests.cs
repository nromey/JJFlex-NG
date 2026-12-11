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
/// #1288 decisions 5 and 8 (repair 1): the transmit offset follows the repeater
/// direction and size the radio REPORTS, as SmartSDR's
/// <c>SliceViewModel.UpdateTXOffsetFreq</c> does: on a memory recall, once the
/// apply's status has arrived; when a slice of ours arrives (a reconnect); and
/// on any report of the direction, the size or a disagreeing transmit offset.
/// </summary>
/// <remarks>
/// <para><b>The fixture here does NOT echo.</b> The house fixture
/// (<c>RadioCase.Respond</c>) echoes every <c>slice set</c> back as status, and
/// the 8600 does not echo to the client that wrote it (2026-11-24 readings,
/// set-up). So these tests answer each command with a bare reply, and answer
/// "memory apply" as the 8600 did in reading 1: two slice status lines (the
/// first resetting, the second carrying the memory's direction and size and
/// the slice's OLD tx_offset_freq), then the reply.</para>
/// <para>Commands are counted off the fake transport, in order.</para>
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class RepeaterOffsetRecallTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(RepeaterOffsetRecallTests));
    public void Dispose() => _scope.Dispose();

    private const string Up600 = RepeaterOffsetRadio.Up600;
    private const string Simplex = RepeaterOffsetRadio.Simplex;

    [Theory]
    [InlineData(FMTXOffsetDirection.Up, 0.6, 0.6)]
    [InlineData(FMTXOffsetDirection.Down, 0.6, -0.6)]
    [InlineData(FMTXOffsetDirection.Down, 5.0, -5.0)]
    [InlineData(FMTXOffsetDirection.Up, -0.1, 0.1)]       // a size is a size: its own sign is not a direction
    [InlineData(FMTXOffsetDirection.Simplex, 0.6, 0.0)]
    [InlineData(FMTXOffsetDirection.Up, double.NaN, 0.0)]
    public void The_offset_is_the_direction_times_the_size(FMTXOffsetDirection direction, double size, double expected)
    {
        Assert.Equal(expected, FlexBase.DerivedTxOffsetMhz(direction, size), 9);
    }

    [Fact]
    public void A_repeater_memory_recalled_ends_with_its_offset_sent_after_the_apply()
    {
        using var k = new RepeaterOffsetRadio();
        var sent = k.RecallByKeys(k.Memory(3, Up600));
        int apply = sent.FindIndex(x => x == "memory apply 3");
        int last = sent.FindLastIndex(x => x.StartsWith("slice set 1 tx_offset_freq="));
        Assert.True(apply >= 0, string.Join(" | ", sent));
        Assert.True(last > apply, "the offset follows the apply: " + string.Join(" | ", sent));
        Assert.Equal("slice set 1 tx_offset_freq=0.600000", sent[last]);
        Assert.Equal(0.6, k.C.Tx.TXOffsetFreq, 9);   // the cache the lockout reads agrees with the radio
        Assert.Equal("+", k.C.F.Rig.ShownFrequencyOffsetMark);
    }

    [Fact]
    public void A_stale_status_after_the_recall_is_corrected()
    {
        // Opus's B2 probe: the apply's pre-apply transmit offset arriving AFTER
        // our write. The radio does not echo our write, so only a correction
        // puts the cache back.
        using var k = new RepeaterOffsetRadio();
        k.RecallByKeys(k.Memory(3, Up600));
        int before = k.OffsetsSent().Count;
        k.C.F.Vendor.Status("slice 1 " + Up600 + " tx_offset_freq=0.000000");
        Assert.Equal(0.0, k.C.Tx.TXOffsetFreq, 9);   // control: the stale line did overwrite the cache
        k.Drain();
        Assert.Equal(new[] { "slice set 1 tx_offset_freq=0.600000" }, k.OffsetsSent().Skip(before));
        Assert.Equal(0.6, k.C.Tx.TXOffsetFreq, 9);
    }

    [Fact]
    public void A_simplex_memory_after_a_repeater_clears_the_offset()
    {
        // Reading 1, the stale case: 0.1 survived a simplex apply on the 8600.
        using var k = new RepeaterOffsetRadio(status: Up600 + " tx_offset_freq=0.600000");
        var sent = k.RecallByKeys(k.Memory(5, Simplex));
        Assert.Equal("slice set 1 tx_offset_freq=0.000000", sent.Last(x => x.StartsWith("slice set 1 tx_offset_freq=")));
        Assert.Equal(0.0, k.C.Tx.TXOffsetFreq, 9);
        Assert.Equal("", k.C.F.Rig.ShownFrequencyOffsetMark);
    }

    [Fact]
    public void Home_plus_then_a_simplex_memory_then_a_repeater_memory_each_send_their_offset()
    {
        // Opus's sequence where the equality skip sent nothing.
        using var k = new RepeaterOffsetRadio();
        k.C.F.Rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus);
        k.Drain();
        Assert.Equal("slice set 1 tx_offset_freq=0.600000", k.OffsetsSent().Last());
        k.RecallByKeys(k.Memory(5, Simplex));
        Assert.Equal("slice set 1 tx_offset_freq=0.000000", k.OffsetsSent().Last());
        k.RecallByKeys(k.Memory(3, Up600));
        Assert.Equal("slice set 1 tx_offset_freq=0.600000", k.OffsetsSent().Last());
    }

    [Fact]
    public void The_offset_goes_out_even_when_the_cache_already_holds_it()
    {
        // The slice reports up 600 with 0.6 in force; recalling the same memory
        // changes nothing FlexLib would raise, and its setter would skip 0.6.
        using var k = new RepeaterOffsetRadio(status: Up600 + " tx_offset_freq=0.600000");
        var sent = k.RecallByKeys(k.Memory(3, Up600));
        Assert.Contains("slice set 1 tx_offset_freq=0.600000", sent);
    }

    [Fact]
    public void After_a_reconnect_the_offset_comes_back_and_the_field_and_the_mark_agree()
    {
        // Reading 1, also seen: a reconnect keeps the direction and size and
        // drops tx_offset_freq. The slice arrives reporting exactly that.
        using var k = new RepeaterOffsetRadio(status: Up600 + " tx_offset_freq=0.000000");
        k.C.F.Vendor.Transport.Written.Clear();
        Assert.Equal(FlexBase.OffsetDirections.plus, k.C.F.Rig.OffsetDirection);
        Assert.Equal("", k.C.F.Rig.ShownFrequencyOffsetMark);               // control: they disagree on arrival

        // What sliceAdded queues, or the loop's opening on a returning connect;
        // the closed-queue route itself is RepeaterOffsetLoopTests' (repair 2).
        k.C.F.Rig.ReconcileTxOffset(k.C.Tx, false, "slice arrived");
        Assert.Equal(new[] { "slice set 1 tx_offset_freq=0.600000" }, k.OffsetsSent());
        Assert.Equal(FlexBase.OffsetDirections.plus, k.C.F.Rig.OffsetDirection);
        Assert.Equal("+", k.C.F.Rig.ShownFrequencyOffsetMark);
    }

    [Fact]
    public void A_slice_that_arrives_in_agreement_is_sent_nothing()
    {
        using var k = new RepeaterOffsetRadio(status: Up600 + " tx_offset_freq=0.600000");
        k.C.F.Vendor.Transport.Written.Clear();
        k.C.F.Rig.ReconcileTxOffset(k.C.Tx, false, "slice arrived");
        Assert.Empty(k.OffsetsSent());
    }

    [Fact]
    public void A_direction_reported_from_elsewhere_brings_its_offset()
    {
        // Another client, or the radio, changes the direction: as SmartSDR
        // re-derives on that report, so do we.
        using var k = new RepeaterOffsetRadio(status: Up600 + " tx_offset_freq=0.600000");
        k.C.F.Vendor.Status("slice 1 repeater_offset_dir=DOWN");
        k.Drain();
        Assert.Equal(new[] { "slice set 1 tx_offset_freq=-0.600000" }, k.OffsetsSent());
    }

    [Fact]
    public void Leaving_FM_still_sends_nothing()
    {
        // Decision 4 stands: SmartSDR does not re-derive on a mode change either.
        using var k = new RepeaterOffsetRadio(status: Up600 + " tx_offset_freq=0.600000");
        k.C.F.Vendor.Status("slice 1 mode=USB");
        k.Drain();
        Assert.Empty(k.OffsetsSent());
    }

    [Fact]
    public void A_report_that_keeps_disagreeing_is_corrected_three_times_then_left_alone()
    {
        using var k = new RepeaterOffsetRadio(status: Up600 + " tx_offset_freq=0.600000");
        for (int i = 0; i < 6; i++)
        {
            k.C.F.Vendor.Status("slice 1 tx_offset_freq=0.000000");   // something keeps putting it back
            k.Drain();
        }
        Assert.Equal(FlexBase.TxOffsetCorrectionLimit, k.OffsetsSent().Count);
        // A change of direction lifts the guard.
        k.C.F.Vendor.Status("slice 1 repeater_offset_dir=DOWN");
        k.Drain();
        Assert.Equal("slice set 1 tx_offset_freq=-0.600000", k.OffsetsSent().Last());
    }

    [Fact]
    public void A_radio_that_echoes_our_write_makes_no_loop()
    {
        // Status, set, status: if the radio did echo, the echo agrees and nothing more goes out.
        using var c = new RadioCase();   // the house fixture echoes every slice set
        VendorRadioFixture.SetFrequencyCache(c.Tx, 147.9);
        c.F.Vendor.Status("slice 1 mode=FM " + Up600 + " tx_offset_freq=0.600000");
        c.Tx.PropertyChanged += c.F.Rig.OnRepeaterOffsetReported;
        c.F.Vendor.Transport.Written.Clear();
        c.F.Vendor.Status("slice 1 tx_offset_freq=0.000000");
        for (int i = 0; i < 5 && c.F.Rig.q.Count > 0; i++)
            while (c.F.Rig.q.Count > 0) c.F.Rig.RunQueuedItem(c.F.Rig.q.Dequeue());
        Assert.Single(c.F.Vendor.Transport.Commands, x => x.StartsWith("slice set 1 tx_offset_freq="));
        Assert.Equal(0, c.F.Rig.q.Count);
    }

    [Fact]
    public void The_offset_goes_to_the_slice_the_memory_landed_on()
    {
        using var k = new RepeaterOffsetRadio(status: Simplex + " tx_offset_freq=0.000000");
        var other = k.C.Add(0, 446.0);
        k.C.F.Vendor.Status("slice 0 mode=FM " + Simplex + " tx_offset_freq=0.000000");
        other.PropertyChanged += k.C.F.Rig.OnRepeaterOffsetReported;
        Field(k.C.Tx, "_active", false); Field(other, "_active", true);
        k.LandsOn = 0;
        k.Drain();
        k.C.F.Vendor.Transport.Written.Clear();
        k.RecallByKeys(k.Memory(6, "fm_repeater_offset_freq=5.000000 repeater_offset_dir=DOWN"));
        Assert.Equal("slice set 0 tx_offset_freq=-5.000000", k.OffsetsSent(0).Last());
        Assert.Empty(k.OffsetsSent(1));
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

    [Fact]
    public void A_slice_of_ours_is_watched_and_reconciled_from_the_moment_it_arrives()
    {
        string flexBase = File.ReadAllText(Path.Combine(IntegrationPassTree.Root, "Radios", "FlexBase.cs"));
        string added = SourceMember.CSharp(flexBase, "private void sliceAdded(");
        Assert.Contains("slc.PropertyChanged += new PropertyChangedEventHandler(OnRepeaterOffsetReported);", added);
        Assert.Contains("QueueReconcileTxOffset(slc, \"slice arrived\")", added);
        Assert.Contains("if (TxOffsetDisagrees(slc))", added);
        // After the insert into mySlices, which the loop-open reconcile reads
        // (repair 2, R1): an arrival racing the loop's opening is seen by one.
        Assert.True(added.IndexOf("mySlices.Insert(pos, slc);", StringComparison.Ordinal)
            < added.IndexOf("QueueReconcileTxOffset(slc", StringComparison.Ordinal));
    }

    [Fact]
    public void A_slice_arriving_after_a_reconnect_disagrees_and_one_in_agreement_does_not()
    {
        using var k = new RepeaterOffsetRadio(status: Up600 + " tx_offset_freq=0.000000");
        Assert.True(FlexBase.TxOffsetDisagrees(k.C.Tx));
        k.C.F.Vendor.Status("slice 1 tx_offset_freq=0.600000");
        Assert.False(FlexBase.TxOffsetDisagrees(k.C.Tx));
        k.C.F.Vendor.Status("slice 1 " + Simplex + " tx_offset_freq=0.000000");
        Assert.False(FlexBase.TxOffsetDisagrees(k.C.Tx));
    }
}
