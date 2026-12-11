#nullable enable

using System;
using System.IO;
using System.Linq;
using Flex.Smoothlake.FlexLib;
using Radios.Tests.StationConnect;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// #1288 repair 2: the transmit offset of a slice restored on a connect, and
/// the guards around our own repeater writes, judged against the command
/// queue as production runs it: CLOSED through the station phase, opened by
/// the main thread afterwards.
/// </summary>
/// <remarks>
/// <para><b>R1.</b> A returning connect restores our slices during the
/// station phase, before <c>q.MainLoop = true</c>, and the queue refuses
/// work offered then. Repair 1 queued the arrival reconcile from
/// <c>sliceAdded</c>, so on a real connect it was refused and nothing re-ran
/// it: the field read plus while the radio transmitted simplex. Its tests
/// could not see that, because their fixture opens the loop first. These
/// drive the slice through FlexLib's own status parsing and readiness chain
/// into the wired <c>sliceAdded</c> (<c>WireStationHandlers</c>), with the
/// loop closed, then open it the way the main thread does.</para>
/// <para><b>N-a, M5, M7.</b> A refused write is not spoken as set; the
/// pending record is cleared only by the write that made it; a reconcile
/// queued before our write leaves the slice to that write.</para>
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class RepeaterOffsetLoopTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(RepeaterOffsetLoopTests));
    public void Dispose() => _scope.Dispose();

    private static string H => "0x" + RigOnVendorRadio.OurHandle.ToString("X");

    /// <summary>A slice of ours restored on 10 m FM as reading 1 saw it, through
    /// the radio's own status lines: the slice, then its panadapter (which
    /// makes it ready and raises FlexLib's SliceAdded).</summary>
    private static (RigOnVendorRadio Rig, Slice Slice) Restore(bool loopOpen, string repeater)
    {
        var rig = new RigOnVendorRadio("b32d-r2-" + Guid.NewGuid().ToString("N"));
        rig.Rig.WireStationHandlers(rig.Vendor.Radio);
        rig.Rig.q.MainLoop = loopOpen;
        // The radio answers every command (repair 3: our tx_offset_freq is
        // taken into FlexLib's cache when it is acknowledged).
        rig.Vendor.Transport.CommandWritten = c => rig.Vendor.ReplyOk(rig.Vendor.LastSequence);
        rig.Vendor.Status("slice 0 in_use=1 client_handle=" + H + " pan=0x40000001 RF_frequency=29.640000 mode=FM index_letter=A "
            + repeater);
        rig.Vendor.Status("display pan 0x40000001 client_handle=" + H + " waterfall=0x0 center=29.640000 bandwidth=0.200000");
        Slice slice = rig.Vendor.Radio.SliceList.Single(x => x.Index == 0);
        Assert.Equal(1, rig.Station.Snapshot().OwnSliceCount);                 // the wired sliceAdded ran
        return (rig, slice);
    }

    private const string Up100Dropped = "fm_repeater_offset_freq=0.100000 repeater_offset_dir=UP tx_offset_freq=0.000000";
    private const string Up100Kept = "fm_repeater_offset_freq=0.100000 repeater_offset_dir=UP tx_offset_freq=0.100000";

    /// <summary>What the main thread does when the loop opens, as far as the offset goes.</summary>
    private static void OpenTheLoop(RigOnVendorRadio rig)
    {
        rig.Rig.q.MainLoop = true;
        rig.Rig.ReconcileTxOffsetsAtLoopOpen();
    }

    private static void Drain(RigOnVendorRadio rig)
    {
        while (rig.Rig.q.Count > 0) rig.Rig.RunQueuedItem(rig.Rig.q.Dequeue());
    }

    private static string[] Offsets(RigOnVendorRadio rig) =>
        rig.Vendor.Transport.Commands.Where(x => x.StartsWith("slice set 0 tx_offset_freq=", StringComparison.Ordinal)).ToArray();

    // ---- R1: a slice restored during the station phase ----

    [Fact]
    public void A_slice_restored_before_the_loop_opens_is_sent_its_offset_when_the_loop_opens()
    {
        var (rig, slice) = Restore(loopOpen: false, Up100Dropped);
        using (rig)
        {
            Assert.Equal(0, rig.Rig.q.Count);                                   // nothing could be queued yet
            Assert.Empty(Offsets(rig));
            Assert.Equal("", FlexBase.RepeaterOffsetMark(slice.DemodMode, slice.TXOffsetFreq));   // control: the radio is simplex

            OpenTheLoop(rig);
            Drain(rig);
            Assert.Equal(new[] { "slice set 0 tx_offset_freq=0.100000" }, Offsets(rig));
            Assert.Equal("+", FlexBase.RepeaterOffsetMark(slice.DemodMode, slice.TXOffsetFreq));
        }
    }

    /// <summary>Control: with the loop already open, the arrival itself is reconciled.</summary>
    [Fact]
    public void A_slice_restored_after_the_loop_opens_is_sent_its_offset_on_arrival()
    {
        var (rig, _) = Restore(loopOpen: true, Up100Dropped);
        using (rig)
        {
            Drain(rig);
            Assert.Equal(new[] { "slice set 0 tx_offset_freq=0.100000" }, Offsets(rig));
        }
    }

    [Fact]
    public void A_direction_reported_during_the_station_phase_is_reconciled_when_the_loop_opens()
    {
        // The station's profile load reports a change before the loop exists.
        var (rig, _) = Restore(loopOpen: false, Up100Kept);
        using (rig)
        {
            rig.Vendor.Status("slice 0 repeater_offset_dir=DOWN");
            Assert.Equal(0, rig.Rig.q.Count);
            OpenTheLoop(rig);
            Drain(rig);
            Assert.Equal(new[] { "slice set 0 tx_offset_freq=-0.100000" }, Offsets(rig));
        }
    }

    /// <summary>Control: the loop opening sends nothing to a slice that agrees.</summary>
    [Fact]
    public void A_slice_that_agrees_is_sent_nothing_when_the_loop_opens()
    {
        var (rig, _) = Restore(loopOpen: false, Up100Kept);
        using (rig)
        {
            OpenTheLoop(rig);
            Assert.Equal(1, rig.Rig.q.Count);                                   // one reconcile, per slice of ours
            Drain(rig);
            Assert.Empty(Offsets(rig));
        }
    }

    [Fact]
    public void The_main_thread_reconciles_every_slice_right_after_the_loop_opens()
    {
        string main = File.ReadAllText(Path.Combine(IntegrationPassTree.Root, "Radios", "FlexBase.MainThread.cs"));
        int station = main.IndexOf("EstablishStationOnConnect(", StringComparison.Ordinal);
        int loop = main.IndexOf("q.MainLoop = true;", StringComparison.Ordinal);
        int putBack = main.IndexOf("ApplyPendingMonitorPutBack();", StringComparison.Ordinal);
        int offsets = main.IndexOf("ReconcileTxOffsetsAtLoopOpen();", StringComparison.Ordinal);
        Assert.True(station >= 0 && loop > station && putBack > loop && offsets > loop,
            "the offset reconcile must follow the station's establishment and the command loop's start");

        // A report or arrival before the loop offers nothing to the queue
        // (which would refuse it and trace an error); the loop opening covers it.
        string repeater = File.ReadAllText(Path.Combine(IntegrationPassTree.Root, "Radios", "FlexBase.RepeaterOffset.cs"));
        string queue = SourceMember.CSharp(repeater, "private void QueueReconcileTxOffset(");
        Assert.Contains("if (!q.MainLoop) return;", queue);
    }

    // ---- N-a: a write the queue refuses ----

    [Fact]
    public void A_direction_the_queue_refuses_is_not_reported_as_set_and_the_field_keeps_the_radios_state()
    {
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        rig.q.MainLoop = false;
        try
        {
            Assert.Null(rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus));
            Assert.Null(rig.SetRepeaterOffset(FlexBase.OffsetDirections.minus, 600));
            Assert.Null(rig.SetRepeaterOffsetSize(600));
            Assert.Equal(0, rig.q.Count);
            Assert.Equal(FlexBase.OffsetDirections.off, rig.OffsetDirection);
            Assert.Equal(0, rig.OffsetFrequency);
        }
        finally { rig.q.MainLoop = true; }

        // Control: with the loop running, the same key is set and said.
        var outcome = rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus);
        Assert.NotNull(outcome);
        Assert.Equal(FlexBase.OffsetDirections.plus, rig.OffsetDirection);
        k.Drain();
        Assert.Equal(new[] { "slice set 1 tx_offset_freq=0.600000" }, k.OffsetsSent());
    }

    [Fact]
    public void A_write_dropped_unrun_as_the_loop_closes_leaves_the_field_on_the_radios_state()
    {
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus));
        Assert.Equal(FlexBase.OffsetDirections.plus, rig.OffsetDirection);   // control: on its way, it reads as set
        rig.CloseCommandQueue();
        try
        {
            Assert.Equal(FlexBase.OffsetDirections.off, rig.OffsetDirection);
            Assert.Empty(k.OffsetsSent());
        }
        finally { rig.q.MainLoop = true; }
    }

    // ---- M5: the pending record belongs to the write that made it ----

    [Fact]
    public void A_write_that_runs_leaves_a_later_writes_pending_record_in_place()
    {
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus, 600));
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.minus));
        Assert.Equal(2, rig.q.Count);

        rig.RunQueuedItem(rig.q.Dequeue());                                     // the first write only
        Assert.Equal(FMTXOffsetDirection.Up, k.C.Tx.RepeaterOffsetDirection);    // control: the cache now says plus
        Assert.Equal(FlexBase.OffsetDirections.minus, rig.OffsetDirection);     // the second is still on its way

        k.Drain();
        Assert.Equal(FlexBase.OffsetDirections.minus, rig.OffsetDirection);
        Assert.Equal(new[] { "slice set 1 tx_offset_freq=0.600000", "slice set 1 tx_offset_freq=-0.600000" }, k.OffsetsSent());
    }

    // ---- M7: a reconcile queued before our write leaves the slice to it ----

    [Fact]
    public void A_report_queued_before_a_key_press_sends_nothing_while_the_press_is_on_its_way()
    {
        // The slice is up 600 and agrees; the radio reports down (another
        // client), and before the queue drains the operator sets simplex.
        using var k = new RepeaterOffsetRadio(status: RepeaterOffsetRadio.Up600 + " tx_offset_freq=0.600000");
        var rig = k.C.F.Rig;
        k.C.F.Vendor.Status("slice 1 repeater_offset_dir=DOWN");
        Assert.Equal(1, rig.q.Count);                                           // the report's reconcile, queued first
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.off));
        Assert.Equal(2, rig.q.Count);

        k.Drain();
        Assert.Equal(new[] { "slice set 1 tx_offset_freq=0.000000" }, k.OffsetsSent());
    }

    /// <summary>Control for M7: the same report with no key press is corrected.</summary>
    [Fact]
    public void The_same_report_with_no_key_press_is_corrected()
    {
        using var k = new RepeaterOffsetRadio(status: RepeaterOffsetRadio.Up600 + " tx_offset_freq=0.600000");
        k.C.F.Vendor.Status("slice 1 repeater_offset_dir=DOWN");
        k.Drain();
        Assert.Equal(new[] { "slice set 1 tx_offset_freq=-0.600000" }, k.OffsetsSent());
    }
}
