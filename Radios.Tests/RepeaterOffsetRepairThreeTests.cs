#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using Radios.Tests.StationConnect;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// #1288 repair 3: Codex's provisional checkpoint on <c>4f0b4a40</c> (C1 to C3
/// and two lower notes) and Opus's N2, each first shown by a witness that was
/// red on that commit.
/// </summary>
/// <remarks>
/// <para><b>C1.</b> The transmit rules judge a key when it is ADMITTED, on the
/// caller's thread, and the key is then queued. An offset write of ours queued
/// ahead of it runs first, so the radio keys on the new offset while the rules
/// judged the old one. The judge now reads the offset a key queued now would
/// key on: our write still waiting, or our command sent and not yet answered,
/// or a queued correction's value; FlexLib's cache only when none is in
/// flight, as the frequency is judged with a tune still on its way.</para>
/// <para><b>C2.</b> FlexLib's <c>TXOffsetFreq</c> setter writes its cache
/// before the radio answers and ignores the answer, so a refused write left
/// the cache, the mark and the judge on a value the radio never took. The
/// offset now goes out as our own command, and the cache takes it only when
/// the radio acknowledges it.</para>
/// <para><b>C3.</b> A queued write or correction held the Slice but sent by its
/// index, so a slice removed before it ran had its index written, and a
/// replacement on that index could take it. Each send now asks first whether
/// the slice is still ours, as a tune's send does.</para>
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class RepeaterOffsetRepairThreeTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(RepeaterOffsetRepairThreeTests));
    public void Dispose() => _scope.Dispose();

    private const string Up600 = RepeaterOffsetRadio.Up600;
    private const string Simplex = RepeaterOffsetRadio.Simplex;

    private static TransmitVerdict Judged(FlexBase rig)
    {
        var license = new LicenseConfig { LicenseClass = HamBands.Bands.Licenses.technition, Country = "US", TxLockout = true };
        return TransmitRules.Judge(license, rig.TransmitSliceSignal(), 0, 0, 0, sixtyMeterRule: true, out _, out _, out _);
    }

    private static ulong JudgedHz(FlexBase rig) => rig.TransmitSliceSignal()!.Value.Hz;

    // ---- C1: a key admitted while our offset is on its way ----

    [Fact]
    public void C1_a_key_admitted_behind_a_queued_Home_offset_is_judged_on_that_offset()
    {
        // 147.9 is inside 2 m; plus 600 transmits on 148.5, outside it.
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        Assert.True(Judged(rig).IsAllowed);                                       // control: simplex, allowed
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus));
        Assert.Equal(1, rig.q.Count);                                             // not yet run
        Assert.Equal(148_500_000UL, JudgedHz(rig));
        Assert.False(Judged(rig).IsAllowed);
        k.Drain();
        Assert.Equal(148_500_000UL, JudgedHz(rig));                               // and once it has run
    }

    [Fact]
    public void C1_a_queued_Home_clear_is_judged_on_the_clear()
    {
        using var k = new RepeaterOffsetRadio(status: Up600 + " tx_offset_freq=0.600000");
        var rig = k.C.F.Rig;
        Assert.False(Judged(rig).IsAllowed);                                      // control: 148.5 now
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.off));
        Assert.Equal(147_900_000UL, JudgedHz(rig));
    }

    [Fact]
    public void C1_a_key_admitted_behind_a_queued_correction_is_judged_on_the_correction()
    {
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        k.C.F.Vendor.Status("slice 1 " + Up600);                                 // reported from elsewhere, tx 0 kept
        Assert.True(rig.q.Count > 0);                                             // its correction, queued
        Assert.Equal(148_500_000UL, JudgedHz(rig));
        k.Drain();
        Assert.Equal(new[] { "slice set 1 tx_offset_freq=0.600000" }, k.OffsetsSent());
        Assert.Equal(148_500_000UL, JudgedHz(rig));
    }

    [Fact]
    public void C1_a_key_admitted_after_a_recall_is_answered_is_judged_on_the_memorys_offset()
    {
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        rig.RecallMemory(k.Memory(3, Up600));                                     // the radio answers at once here
        Assert.True(rig.q.Count > 0);                                             // the recall's correction, queued
        Assert.Equal(0d, k.C.Tx.TXOffsetFreq);                                    // control: the radio's report kept 0
        Assert.Equal(148_500_000UL, JudgedHz(rig));
    }

    /// <summary>Control: a correction the loop guard has given up on is not
    /// judged as if it would be sent.</summary>
    [Fact]
    public void C1_a_slice_the_guard_has_left_alone_is_judged_on_its_report()
    {
        using var k = new RepeaterOffsetRadio(status: Up600 + " tx_offset_freq=0.600000");
        var rig = k.C.F.Rig;
        for (int i = 0; i < FlexBase.TxOffsetCorrectionLimit + 1; i++)
        {
            k.C.F.Vendor.Status("slice 1 tx_offset_freq=0.100000");
            k.Drain();
        }
        k.C.F.Vendor.Status("slice 1 tx_offset_freq=0.200000");                  // one more, while the guard holds
        Assert.True(rig.QueuedOffsetCorrectionsFor(k.C.Tx) > 0);                  // control: a correction is queued
        Assert.Equal(147_900_000UL + 200_000UL, JudgedHz(rig));                   // but it will send nothing
    }

    // ---- C2: a refused offset write ----

    [Fact]
    public void C2_a_refused_clear_leaves_the_cache_the_mark_and_the_judge_on_the_radios_offset()
    {
        using var k = new RepeaterOffsetRadio(status: Up600 + " tx_offset_freq=0.600000");
        var rig = k.C.F.Rig;
        k.Refuse = c => c == "slice set 1 tx_offset_freq=0.000000";
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.off));
        k.Drain();
        Assert.Equal(new[] { "slice set 1 tx_offset_freq=0.000000" }, k.OffsetsSent());   // it went out
        Assert.Equal(0.6, k.C.Tx.TXOffsetFreq);
        Assert.Equal("+", rig.ShownFrequencyOffsetMark);
        Assert.Equal(148_500_000UL, JudgedHz(rig));
    }

    /// <summary>Control: the same clear, acknowledged, is taken.</summary>
    [Fact]
    public void C2_an_acknowledged_clear_is_taken()
    {
        using var k = new RepeaterOffsetRadio(status: Up600 + " tx_offset_freq=0.600000");
        var rig = k.C.F.Rig;
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.off));
        k.Drain();
        Assert.Equal(0d, k.C.Tx.TXOffsetFreq);
        Assert.Equal("", rig.ShownFrequencyOffsetMark);
        Assert.Equal(147_900_000UL, JudgedHz(rig));
    }

    [Fact]
    public void C2_until_the_radio_answers_the_judge_reads_what_was_sent()
    {
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        int? held = null;
        k.C.F.Vendor.Transport.CommandWritten = c => { if (c.Contains("tx_offset_freq=")) held = k.C.F.Vendor.LastSequence; else k.C.F.Vendor.ReplyOk(k.C.F.Vendor.LastSequence); };
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus));
        k.Drain();
        Assert.NotNull(held);
        Assert.Equal(0d, k.C.Tx.TXOffsetFreq);                                    // not answered yet
        Assert.Equal(148_500_000UL, JudgedHz(rig));
        // The direction and size reports our write raised were reconciled while
        // it was unanswered, and sent nothing more: the answer decides.
        Assert.Single(k.OffsetsSent());
        k.C.F.Vendor.Reply(held!.Value, 0x50000016, "refused");
        Assert.Equal(147_900_000UL, JudgedHz(rig));                               // refused: the radio's own
    }

    [Fact]
    public void C2_an_answer_that_never_comes_stops_counting_after_the_wait()
    {
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        k.C.F.Vendor.Transport.CommandWritten = c => { if (!c.Contains("tx_offset_freq=")) k.C.F.Vendor.ReplyOk(k.C.F.Vendor.LastSequence); };
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus));
        k.Drain();
        Assert.Equal(148_500_000UL, JudgedHz(rig));                               // control: in flight
        rig.AgeTxOffsetInFlightForTests(k.C.Tx, FlexBase.TxOffsetAnswerWaitMs + 1);
        Assert.Equal(147_900_000UL, JudgedHz(rig));                               // the radio's own again
        k.C.F.Vendor.Status("slice 1 tx_offset_freq=0.100000");          // another client's value
        k.Drain();
        Assert.Equal(2, k.OffsetsSent().Count);                                   // and corrections resume
    }

    [Fact]
    public void C1_a_dropped_correction_no_longer_counts_and_a_run_one_is_released()
    {
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        k.C.F.Vendor.Status("slice 1 " + Up600);
        Assert.True(rig.QueuedOffsetCorrectionsFor(k.C.Tx) > 0);
        Assert.Equal(148_500_000UL, JudgedHz(rig));
        rig.CloseCommandQueue();
        try
        {
            Assert.Equal(0, rig.QueuedOffsetCorrectionsFor(k.C.Tx));
            Assert.Equal(147_900_000UL, JudgedHz(rig));                           // nothing will send it
        }
        finally { rig.q.MainLoop = true; }

        k.C.F.Vendor.Status("slice 1 repeater_offset_dir=DOWN");
        Assert.True(rig.QueuedOffsetCorrectionsFor(k.C.Tx) > 0);
        k.Drain();
        Assert.Equal(0, rig.QueuedOffsetCorrectionsFor(k.C.Tx));
    }

    // ---- C3: a slice removed before our write runs ----

    private static string H(uint h) => "0x" + h.ToString("X");
    private const uint Foreign = 0x5A5A5A5A;

    private static List<Slice> Mine(FlexBase rig) =>
        (List<Slice>)typeof(FlexBase).GetField("mySlices", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(rig)!;

    private static RigOnVendorRadio Wired()
    {
        var rig = new RigOnVendorRadio("b32d-r3-" + Guid.NewGuid().ToString("N"));
        rig.Rig.WireStationHandlers(rig.Vendor.Radio);
        rig.Rig.q.MainLoop = true;
        rig.Vendor.Transport.CommandWritten = c => rig.Vendor.ReplyOk(rig.Vendor.LastSequence);
        return rig;
    }

    private static void Arrives(RigOnVendorRadio rig, int index, uint handle, string fields, bool ready = true)
    {
        string pan = "0x4000000" + (index + 1);
        rig.Vendor.Status("slice " + index + " in_use=1 client_handle=" + H(handle) + " pan=" + pan
            + " RF_frequency=146.940000 mode=FM index_letter=" + (char)('A' + index) + " " + fields);
        if (ready)
            rig.Vendor.Status("display pan " + pan + " client_handle=" + H(handle) + " waterfall=0x0 center=146.940000 bandwidth=0.200000");
    }

    private static void Drain(RigOnVendorRadio rig)
    {
        int n = 0;
        while (rig.Rig.q.Count > 0) { rig.Rig.RunQueuedItem(rig.Rig.q.Dequeue()); if (++n > 100) throw new Exception("the queue does not settle"); }
    }

    private static string[] SliceSets(RigOnVendorRadio rig, int index) =>
        rig.Vendor.Transport.Commands.Where(c => c.StartsWith("slice set " + index + " ", StringComparison.Ordinal)).ToArray();

    [Fact]
    public void C3_a_Home_write_for_a_slice_removed_before_it_runs_reaches_no_slice()
    {
        using var rig = Wired();
        Arrives(rig, 0, RigOnVendorRadio.OurHandle, Simplex + " tx_offset_freq=0.000000 active=1");
        Drain(rig);
        Assert.Single(Mine(rig.Rig));
        Assert.NotNull(rig.Rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus));
        rig.Vendor.Status("slice 0 in_use=0");
        Arrives(rig, 0, Foreign, Simplex + " tx_offset_freq=0.000000");           // another client reuses the index
        Assert.Empty(Mine(rig.Rig));
        int before = rig.Vendor.Transport.Commands.Count;
        Drain(rig);
        Assert.Empty(rig.Vendor.Transport.Commands.Skip(before).Where(c => c.StartsWith("slice set 0 ", StringComparison.Ordinal)));
    }

    /// <summary>Control for C3: the same write with the slice still ours goes out.</summary>
    [Fact]
    public void C3_the_same_write_to_a_slice_still_ours_goes_out()
    {
        using var rig = Wired();
        Arrives(rig, 0, RigOnVendorRadio.OurHandle, Simplex + " tx_offset_freq=0.000000 active=1");
        Drain(rig);
        Assert.NotNull(rig.Rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus));
        Drain(rig);
        Assert.Contains("slice set 0 tx_offset_freq=0.600000", SliceSets(rig, 0));
    }

    [Fact]
    public void C3_a_correction_for_a_slice_removed_before_it_runs_reaches_no_slice()
    {
        // Opus's probe 6: the loop-open sweep queues it, then the slice goes.
        using var rig = Wired();
        rig.Rig.q.MainLoop = false;
        Arrives(rig, 0, RigOnVendorRadio.OurHandle, Up600 + " tx_offset_freq=0.000000");
        rig.Rig.q.MainLoop = true;
        rig.Rig.ReconcileTxOffsetsAtLoopOpen();
        Assert.Equal(1, rig.Rig.q.Count);
        rig.Vendor.Status("slice 0 in_use=0");
        Assert.Empty(Mine(rig.Rig));
        Drain(rig);
        Assert.DoesNotContain(rig.Vendor.Transport.Commands, c => c.Contains("tx_offset_freq="));
    }

    [Fact]
    public void C3_a_slice_we_are_removing_is_sent_no_offset()
    {
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        rig.NoteRemovingSlice(k.C.Tx);
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus));
        k.Drain();
        Assert.Empty(k.OffsetsSent());
    }

    /// <summary>Outside a recall, a slice of ours on the radio but not in our
    /// list (not yet ready) is not written: our list is the roster, as for a
    /// tune.</summary>
    [Fact]
    public void C3_outside_a_recall_a_slice_not_in_our_list_is_not_written()
    {
        using var rig = Wired();
        Arrives(rig, 0, RigOnVendorRadio.OurHandle, Up600 + " tx_offset_freq=0.000000 active=1", ready: false);
        Assert.Empty(Mine(rig.Rig));
        Slice slice = rig.Vendor.Radio.SliceList.Single(s => s.Index == 0);
        rig.Rig.ReconcileTxOffset(slice, false, "test");
        Assert.Empty(SliceSets(rig, 0));
        rig.Rig.ReconcileTxOffset(slice, false, "test", allowUnlisted: true);     // control: the recall's reach
        Assert.Equal(new[] { "slice set 0 tx_offset_freq=0.600000" }, SliceSets(rig, 0));
    }

    /// <summary>The recall's deliberate reach: the memory lands on our active
    /// slice, which is ours on the radio but not yet in our list (not ready).
    /// It is still sent its offset.</summary>
    [Fact]
    public void C3_a_recall_still_reaches_our_active_slice_not_yet_in_our_list()
    {
        using var rig = Wired();
        Arrives(rig, 0, RigOnVendorRadio.OurHandle, Simplex + " tx_offset_freq=0.000000 active=1", ready: false);
        Assert.Empty(Mine(rig.Rig));                                              // control: not ready, not listed
        Assert.Same(rig.Vendor.Radio.SliceList.Single(s => s.Index == 0), rig.Vendor.Radio.ActiveSlice);
        rig.Vendor.Transport.CommandWritten = c =>
        {
            if (c == "memory apply 3") rig.Vendor.Status("slice 0 " + Up600 + " tx_offset_freq=0.000000");
            rig.Vendor.ReplyOk(rig.Vendor.LastSequence);
        };
        rig.Rig.RecallMemory(new Memory(rig.Vendor.Radio, 3));
        Drain(rig);
        Assert.Contains("slice set 0 tx_offset_freq=0.600000", SliceSets(rig, 0));
        // Repair 4, F2: acknowledged, but not written into the cache of a slice
        // not yet ours; when it becomes ready it arrives disagreeing and is
        // corrected like any arrival, and then the cache takes the value.
        Slice slice = rig.Vendor.Radio.SliceList.Single(s => s.Index == 0);
        Assert.Equal(0d, slice.TXOffsetFreq);
        Assert.Empty(Mine(rig.Rig));
        rig.Vendor.Status("display pan 0x40000001 client_handle=" + H(RigOnVendorRadio.OurHandle) + " waterfall=0x0 center=146.940000 bandwidth=0.200000");
        Assert.Single(Mine(rig.Rig));
        Drain(rig);
        Assert.Equal(0.6, slice.TXOffsetFreq, 6);
    }

    /// <summary>A foreign slice active on the radio is never reached by a recall.</summary>
    [Fact]
    public void C3_a_recall_never_reaches_another_clients_slice()
    {
        using var rig = Wired();
        Arrives(rig, 0, Foreign, Up600 + " tx_offset_freq=0.000000 active=1");
        Assert.Empty(Mine(rig.Rig));
        rig.Rig.RecallMemory(new Memory(rig.Vendor.Radio, 3));
        Drain(rig);
        Assert.Empty(SliceSets(rig, 0));
    }

    // ---- Repair 4 ----

    /// <summary>F2 (Opus's Q4b): our acknowledgement must not raise, as newly
    /// added, a slice the radio has already removed. The recall reached our
    /// active slice before it was ready; it was removed; its pan status came;
    /// then our answer.</summary>
    [Fact]
    public void F2_an_answer_for_a_removed_unready_slice_does_not_put_it_in_our_list()
    {
        using var rig = Wired();
        int? held = null;
        rig.Vendor.Transport.CommandWritten = c =>
        {
            if (c == "memory apply 3") rig.Vendor.Status("slice 0 " + Up600 + " tx_offset_freq=0.000000");
            if (c.Contains("tx_offset_freq=")) held = rig.Vendor.LastSequence; else rig.Vendor.ReplyOk(rig.Vendor.LastSequence);
        };
        Arrives(rig, 0, RigOnVendorRadio.OurHandle, Simplex + " tx_offset_freq=0.000000 active=1", ready: false);
        Assert.Empty(Mine(rig.Rig));
        rig.Rig.RecallMemory(new Memory(rig.Vendor.Radio, 3));
        Drain(rig);
        Assert.NotNull(held);                                                     // control: the reach sent it
        rig.Vendor.Status("slice 0 in_use=0");
        rig.Vendor.Status("display pan 0x40000001 client_handle=" + H(RigOnVendorRadio.OurHandle) + " waterfall=0x0 center=146.940000 bandwidth=0.200000");
        Assert.Empty(rig.Vendor.Radio.SliceList);
        Drain(rig);
        Assert.Empty(Mine(rig.Rig));                                              // control: nothing else adds it
        rig.Vendor.ReplyOk(held!.Value);
        Drain(rig);
        Assert.Empty(Mine(rig.Rig));
    }

    /// <summary>F1 (Opus's Q1, now an assertion): our minus is in flight; another
    /// client reports up, queueing a correction that will send plus 0.6 if our
    /// answer arrives first. A key admitted now is judged on both, and 148.5 is
    /// outside 2 m for a Technician, so it is refused.</summary>
    [Fact]
    public void F1_in_flight_and_a_disagreeing_queued_correction_are_both_judged()
    {
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        int? held = null;
        k.C.F.Vendor.Transport.CommandWritten = c => { if (c.Contains("tx_offset_freq=")) held = k.C.F.Vendor.LastSequence; else k.C.F.Vendor.ReplyOk(k.C.F.Vendor.LastSequence); };
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.minus));
        k.Drain();
        Assert.NotNull(held);
        Assert.True(Judged(rig).IsAllowed);                                       // control: 147.3 in flight, alone
        k.C.F.Vendor.Status("slice 1 fm_repeater_offset_freq=0.600000 repeater_offset_dir=UP");   // another client
        Assert.True(rig.QueuedOffsetCorrectionsFor(k.C.Tx) > 0);
        var reading = rig.TransmitSliceSignal()!.Value;
        Assert.Equal(147_300_000UL, reading.Hz);
        Assert.Equal(148_500_000UL, reading.AlsoJudgeHz);
        Assert.False(Judged(rig).IsAllowed);
        // What the key would have met: the answer first, then the correction.
        k.C.F.Vendor.Transport.CommandWritten = c => k.C.F.Vendor.ReplyOk(k.C.F.Vendor.LastSequence);
        k.C.F.Vendor.ReplyOk(held!.Value);
        k.Drain();
        Assert.Equal("slice set 1 tx_offset_freq=0.600000", k.OffsetsSent().Last());
    }

    /// <summary>F1's unmeasured corner (repair 5, R4-2): in an FM-like mode
    /// nobody has read, two disagreeing planned offsets and the dial are all
    /// judged, in three slots; never a sentinel frequency.</summary>
    [Fact]
    public void F1_in_an_unmeasured_mode_two_planned_offsets_and_the_dial_are_all_judged()
    {
        Assert.Equal((147_300_000UL, (ulong?)null, (ulong?)null), FlexBase.JudgedWithPlanned(147_900_000UL, 0, -600_000, null, "FM"));
        Assert.Equal((147_300_000UL, (ulong?)148_500_000UL, (ulong?)null), FlexBase.JudgedWithPlanned(147_900_000UL, 0, -600_000, 600_000, "FM"));
        Assert.Equal((147_300_000UL, (ulong?)147_900_000UL, (ulong?)null), FlexBase.JudgedWithPlanned(147_900_000UL, 0, -600_000, null, "NFM"));
        Assert.Equal((147_300_000UL, (ulong?)147_900_000UL, (ulong?)148_500_000UL), FlexBase.JudgedWithPlanned(147_900_000UL, 0, -600_000, 600_000, "NFM"));
        Assert.Equal((147_300_000UL, (ulong?)147_900_000UL, (ulong?)148_500_000UL), FlexBase.JudgedWithPlanned(147_900_000UL, 0, -600_000, 600_000, ""));
        Assert.Equal((147_900_000UL, (ulong?)null, (ulong?)null), FlexBase.JudgedWithPlanned(147_900_000UL, 0, -600_000, 600_000, "USB"));
        Assert.Equal((147_300_000UL, (ulong?)null, (ulong?)null), FlexBase.JudgedWithPlanned(147_900_000UL, 0, -600_000, -600_000, "FM"));
    }

    /// <summary>Opus's Q7: a newer Home write queued while an older one is in
    /// flight is the one judged.</summary>
    [Fact]
    public void A_queued_Home_write_outranks_one_in_flight()
    {
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        k.C.F.Vendor.Transport.CommandWritten = c => { if (!c.Contains("tx_offset_freq=")) k.C.F.Vendor.ReplyOk(k.C.F.Vendor.LastSequence); };
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus));
        k.Drain();
        Assert.Equal(148_500_000UL, JudgedHz(rig));                               // control: +0.6 in flight
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.off));
        Assert.Equal(147_900_000UL, JudgedHz(rig));
    }

    /// <summary>Opus's Q8, the send-counting version: an older answer does not
    /// end a newer value's flight.</summary>
    [Fact]
    public void An_older_answer_leaves_a_newer_send_in_flight()
    {
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        var held = new List<int>();
        k.C.F.Vendor.Transport.CommandWritten = c => { if (c.Contains("tx_offset_freq=")) held.Add(k.C.F.Vendor.LastSequence); else k.C.F.Vendor.ReplyOk(k.C.F.Vendor.LastSequence); };
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.minus));
        k.Drain();
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus));
        k.Drain();
        Assert.Equal(2, held.Count);
        Assert.Equal(148_500_000UL, JudgedHz(rig));                               // control
        k.C.F.Vendor.ReplyOk(held[0]);                                            // the minus's answer
        Assert.Equal(148_500_000UL, JudgedHz(rig));                               // still the plus
        k.Drain();
        Assert.Equal(2, k.OffsetsSent().Count);                                   // nothing re-sent while the plus flies
    }

    /// <summary>Opus's Q9: a correction the queue refuses is never counted.</summary>
    [Fact]
    public void A_correction_the_queue_refuses_is_not_counted()
    {
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        rig.q.MainLoop = false;
        try
        {
            rig.RecallMemory(k.Memory(3, Up600));                                 // its answer queues while the loop is closed
            Assert.Equal(0, rig.QueuedOffsetCorrectionsFor(k.C.Tx));
            Assert.Equal(147_900_000UL, JudgedHz(rig));
        }
        finally { rig.q.MainLoop = true; }
    }

    // ---- Repair 5 ----

    private static TransmitVerdict JudgedLockoutOff(TransmitSliceReading reading, HamBands.Bands.Licenses cls) =>
        TransmitRules.Judge(new LicenseConfig { LicenseClass = cls, Country = "US", TxLockout = false },
            reading, 0, 0, 0, sixtyMeterRule: true, out _, out _, out _);

    private static void AssertDerivedAlone(TransmitSliceReading r, string mode)
    {
        Assert.Equal(147_299_500UL, r.Hz);                                        // -0.6005
        Assert.Null(r.ThirdJudgeHz);
        Assert.Equal(mode == "NFM" ? 147_900_000UL : null, r.AlsoJudgeHz);        // NFM also judges the dial
    }

    private static TransmitSliceReading ReadingOf((ulong Hz, ulong? AlsoHz, ulong? ThirdHz) j, string mode) =>
        new(j.Hz, mode, -5000, 5000) { AlsoJudgeHz = j.AlsoHz, ThirdJudgeHz = j.ThirdHz };

    /// <summary>R4-1 (Opus's P2, now an assertion): our minus is in flight;
    /// another client reports up; the correction runs BEFORE our answer and
    /// returns. The answer's own cache write would then queue a correction
    /// behind any key admitted now, so a key admitted now is judged on the
    /// derived plus as well, and refused.</summary>
    [Fact]
    public void R4_1_after_the_correction_ran_ahead_of_our_answer_the_derived_value_is_still_judged()
    {
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        int? held = null;
        k.C.F.Vendor.Transport.CommandWritten = c => { if (c.Contains("tx_offset_freq=")) held = k.C.F.Vendor.LastSequence; else k.C.F.Vendor.ReplyOk(k.C.F.Vendor.LastSequence); };
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.minus));
        k.Drain();
        Assert.NotNull(held);
        Assert.True(Judged(rig).IsAllowed);                                       // control: 147.3 in flight, alone
        k.C.F.Vendor.Status("slice 1 fm_repeater_offset_freq=0.600000 repeater_offset_dir=UP");   // another client
        Assert.False(Judged(rig).IsAllowed);                                      // control: repair 4's case
        k.Drain();                                                                // the correction runs first, and returns
        Assert.Equal(0, rig.QueuedOffsetCorrectionsFor(k.C.Tx));
        var reading = rig.TransmitSliceSignal()!.Value;
        Assert.Equal(147_300_000UL, reading.Hz);
        Assert.Equal(148_500_000UL, reading.AlsoJudgeHz);
        Assert.False(Judged(rig).IsAllowed);
        // What the key would have met: the answer, then the follow-up correction.
        k.C.F.Vendor.Transport.CommandWritten = c => k.C.F.Vendor.ReplyOk(k.C.F.Vendor.LastSequence);
        k.C.F.Vendor.ReplyOk(held!.Value);
        k.Drain();
        Assert.Equal("slice set 1 tx_offset_freq=0.600000", k.OffsetsSent().Last());
        Assert.Null(rig.TransmitSliceSignal()!.Value.AlsoJudgeHz);                // settled: one value again
    }

    /// <summary>R4-1's ordinary-use check, from Opus's P1: one client, a stored
    /// size with sub-kilohertz precision (another program's; ours are whole
    /// kilohertz). Home minus sends the rounded -0.601 while the slice derives
    /// -0.6005, so the 500 Hz pair is judged from our send until OUR answer
    /// (one round trip; repair 6 corrects repair 5's "until the follow-up is
    /// answered"), then the derived value alone, as Opus's P1w steps it.
    /// Neither refuses a key on 2 m, in FM or in NFM.</summary>
    [Theory]
    [InlineData("FM")]
    [InlineData("NFM")]
    public void R4_1_a_sub_kilohertz_stored_size_refuses_no_ordinary_key(string mode)
    {
        using var k = new RepeaterOffsetRadio(status: "mode=" + mode + " fm_repeater_offset_freq=0.600500 repeater_offset_dir=SIMPLEX tx_offset_freq=0.000000");
        var rig = k.C.F.Rig;
        int? held = null;
        k.C.F.Vendor.Transport.CommandWritten = c => { if (c.Contains("tx_offset_freq=")) held = k.C.F.Vendor.LastSequence; else k.C.F.Vendor.ReplyOk(k.C.F.Vendor.LastSequence); };
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.minus));
        rig.RunQueuedItem(rig.q.Dequeue());                                       // only the Home write runs
        Assert.True(Judged(rig).IsAllowed);
        k.Drain();                                                                // the echo correction ran and returned
        var midway = rig.TransmitSliceSignal()!.Value;
        Assert.Equal(147_299_000UL, midway.Hz);                                   // -0.601 in flight
        Assert.Contains(147_299_500UL, new[] { midway.AlsoJudgeHz, midway.ThirdJudgeHz });   // control: the pair is judged
        Assert.True(Judged(rig).IsAllowed);
        int first = held!.Value;
        k.C.F.Vendor.ReplyOk(first);                                              // the answer to -0.601
        Assert.True(rig.QueuedOffsetCorrectionsFor(k.C.Tx) > 0);                  // its cache write queued the follow-up
        AssertDerivedAlone(rig.TransmitSliceSignal()!.Value, mode);               // the pair ended with OUR answer
        Assert.True(Judged(rig).IsAllowed);
        k.Drain();                                                                // the follow-up is sent, in flight
        Assert.NotEqual(first, held);
        AssertDerivedAlone(rig.TransmitSliceSignal()!.Value, mode);
        Assert.Equal("slice set 1 tx_offset_freq=-0.600500", k.OffsetsSent().Last());
        Assert.True(Judged(rig).IsAllowed);
        k.C.F.Vendor.Transport.CommandWritten = c => k.C.F.Vendor.ReplyOk(k.C.F.Vendor.LastSequence);
        k.C.F.Vendor.ReplyOk(held!.Value);
        k.Drain();
        var settled = rig.TransmitSliceSignal()!.Value;                           // one value again
        Assert.Equal(147_299_500UL, settled.Hz);
        Assert.Null(settled.ThirdJudgeHz);
        Assert.Equal(mode == "NFM" ? 147_900_000UL : null, settled.AlsoJudgeHz);
        Assert.True(Judged(rig).IsAllowed);
        Assert.Equal(2, k.OffsetsSent().Count);
    }

    /// <summary>R4-1's guard: a derived value the loop guard will not send
    /// again (the radio refused it) is not judged beside ours in flight; the
    /// control, the same derived value acknowledged, is. Ours differs from
    /// the derived one only when we send something else (CopyVFO sends the
    /// other slice's offset), so the send is driven directly.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void R4_1_a_derived_value_the_guard_holds_is_not_judged_beside_ours_in_flight(bool refused)
    {
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        if (refused) k.Refuse = c => c == "slice set 1 tx_offset_freq=0.600000";
        k.C.F.Vendor.Status("slice 1 fm_repeater_offset_freq=0.600000 repeater_offset_dir=UP");   // another client
        k.Drain();
        Assert.Equal(new[] { "slice set 1 tx_offset_freq=0.600000" }, k.OffsetsSent());
        Assert.Equal(refused ? 0d : 0.6, k.C.Tx.TXOffsetFreq, 6);
        k.C.F.Vendor.Transport.CommandWritten = c => { if (!c.Contains("tx_offset_freq=")) k.C.F.Vendor.ReplyOk(k.C.F.Vendor.LastSequence); };
        var send = typeof(FlexBase).GetMethod("SendTxOffset", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Assert.True((bool)send.Invoke(rig, new object[] { k.C.Tx, 0.0, "test", false })!);
        var r = rig.TransmitSliceSignal()!.Value;
        Assert.Equal(147_900_000UL, r.Hz);
        Assert.Equal(refused ? null : 148_500_000UL, r.AlsoJudgeHz);
        Assert.Equal(refused, Judged(rig).IsAllowed);
    }

    /// <summary>R4-2 (Opus's P6, now an assertion): with the lockout off, the
    /// default, the 60 m rule judges all three frequencies. A slice with no
    /// mode (judged on frequency alone, and with and without its offset) on
    /// the 5330.5 kHz channel, with planned offsets of +16 kHz (the 5346.5
    /// channel) and -5 kHz: only the THIRD frequency is off-channel, so the
    /// refusal is the third's (repair 6, from Opus's N2). Then Opus's NFM
    /// case: collapsing three to 1 Hz had let that key through.</summary>
    [Fact]
    public void R4_2_three_frequencies_on_60_metres_are_each_judged_by_the_60_metre_rule()
    {
        Assert.True(new LicenseConfig().EnforceTxRules);
        Assert.False(new LicenseConfig().TxLockout);
        var general = HamBands.Bands.Licenses.general;
        var onlyThirdOff = FlexBase.JudgedWithPlanned(5_330_500UL, 0, 16_000, -5_000, "");
        Assert.Equal((5_346_500UL, (ulong?)5_330_500UL, (ulong?)5_325_500UL), onlyThirdOff);
        var firstTwo = ReadingOf(onlyThirdOff, "") with { ThirdJudgeHz = null };
        Assert.True(JudgedLockoutOff(firstTwo, general).IsAllowed);                                  // control: the first two are channels
        var allChannels = FlexBase.JudgedWithPlanned(5_330_500UL, 0, 16_000, 41_000, "");
        Assert.Equal((5_346_500UL, (ulong?)5_330_500UL, (ulong?)5_371_500UL), allChannels);
        Assert.True(JudgedLockoutOff(ReadingOf(allChannels, ""), general).IsAllowed);                // control: a third on a channel
        Assert.False(JudgedLockoutOff(ReadingOf(onlyThirdOff, ""), general).IsAllowed);

        var single = FlexBase.JudgedWithPlanned(5_340_000UL, 0, 1_000, null, "NFM");
        Assert.False(JudgedLockoutOff(ReadingOf(single, "NFM"), general).IsAllowed);                 // control
        var three = FlexBase.JudgedWithPlanned(5_340_000UL, 0, 1_000, -1_000, "NFM");
        Assert.Equal((5_341_000UL, (ulong?)5_340_000UL, (ulong?)5_339_000UL), three);
        Assert.False(JudgedLockoutOff(ReadingOf(three, "NFM"), general).IsAllowed);
    }

    /// <summary>R4-2's readers: the third frequency is judged by the lockout
    /// (both of its judges) and by the 60 m rule, each with its own reason.</summary>
    [Fact]
    public void R4_2_every_rule_judges_the_third_frequency()
    {
        var techLockout = new LicenseConfig { LicenseClass = HamBands.Bands.Licenses.technition, Country = "US", TxLockout = true };
        var inside = new TransmitSliceReading(147_300_000UL, "NFM", -5000, 5000) { AlsoJudgeHz = 147_900_000UL, ThirdJudgeHz = 147_400_000UL };
        var outside = inside with { ThirdJudgeHz = 148_500_000UL };
        Assert.True(TransmitRules.Judge(techLockout, inside, 0, 0, 0, true, out _, out _, out _).IsAllowed);     // control
        Assert.False(TransmitRules.Judge(techLockout, outside, 0, 0, 0, true, out _, out _, out _).IsAllowed);
        Assert.Equal(LockoutReason.None,
            TransmitBandLockout.JudgeReason(inside, 0, 0, 0, HamBands.Bands.Licenses.technition, out _, out _));
        Assert.Equal(LockoutReason.Frequency,
            TransmitBandLockout.JudgeReason(outside, 0, 0, 0, HamBands.Bands.Licenses.technition, out _, out _));
        var sixtyOk = new TransmitSliceReading(5_330_500UL, "USB", 0, 0) { TxFilterLow = 100, TxFilterHigh = 2_900, AlsoJudgeHz = 5_330_500UL, ThirdJudgeHz = 5_330_500UL };
        var sixtyOff = sixtyOk with { ThirdJudgeHz = 5_340_000UL };
        Assert.True(JudgedLockoutOff(sixtyOk, HamBands.Bands.Licenses.general).IsAllowed);                       // control
        Assert.False(JudgedLockoutOff(sixtyOff, HamBands.Bands.Licenses.general).IsAllowed);
    }

    /// <summary>R4-2 in the reading itself: an NFM slice with our minus in
    /// flight and another client's plus queued carries all three.</summary>
    [Fact]
    public void R4_2_the_transmit_reading_carries_the_third_frequency()
    {
        using var k = new RepeaterOffsetRadio(status: "mode=NFM");
        var rig = k.C.F.Rig;
        k.C.F.Vendor.Transport.CommandWritten = c => { if (!c.Contains("tx_offset_freq=")) k.C.F.Vendor.ReplyOk(k.C.F.Vendor.LastSequence); };
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.minus));
        k.Drain();
        k.C.F.Vendor.Status("slice 1 fm_repeater_offset_freq=0.600000 repeater_offset_dir=UP");
        var r = rig.TransmitSliceSignal()!.Value;
        Assert.Equal((147_300_000UL, (ulong?)147_900_000UL, (ulong?)148_500_000UL), (r.Hz, r.AlsoJudgeHz, r.ThirdJudgeHz));
        Assert.False(Judged(rig).IsAllowed);
    }

    // ---- Lower notes ----

    [Fact]
    public void A_sixth_digit_of_an_offset_size_is_refused()
    {
        Assert.Equal("6", FlexBase.AppendOffsetSizeDigit("", '6'));
        Assert.Equal("99999", FlexBase.AppendOffsetSizeDigit("9999", '9'));
        Assert.Null(FlexBase.AppendOffsetSizeDigit("99999", '9'));
        Assert.Null(FlexBase.AppendOffsetSizeDigit("1", 'x'));
    }

    [Fact]
    public void The_Offset_field_types_through_the_digit_rule_and_says_the_digit_limit()
    {
        // Repair 7: the field's keys moved to OffsetEntryKey, and a sixth digit
        // says the digit limit, not the size refusal (JJFlexWpf.Tests,
        // OffsetFieldAnswerTests, hears it).
        string handlers = System.IO.File.ReadAllText(System.IO.Path.Combine(IntegrationPassTree.Root, "JJFlexWpf", "FreqOutHandlers.cs"));
        string entry = SourceMember.CSharp(handlers, "internal bool OffsetEntryKey(");
        Assert.Contains("FlexBase.AppendOffsetSizeDigit(_offsetSizeBuffer, ch)", entry);
        Assert.Contains("\"settings.offset.size_digit_limit\"", entry);
        Assert.DoesNotContain("_offsetSizeBuffer.Length < 5", entry);
        Assert.Contains("OffsetEntryKey(rig, RawKey(e), KeyToChar(e), Keyboard.Modifiers, e.IsRepeat, () => IsRegistryBound(e), e)",
            SourceMember.CSharp(handlers, "public void AdjustOffset("));
    }

    [Fact]
    public void A_slice_copy_sends_the_transmit_offset_through_the_guarded_send()
    {
        string flexBase = System.IO.File.ReadAllText(System.IO.Path.Combine(IntegrationPassTree.Root, "Radios", "FlexBase.cs"));
        Assert.Contains("SendTxOffset(outSlice, inSlice.TXOffsetFreq, \"CopyVFO\")", flexBase);
        Assert.DoesNotContain("outSlice.TXOffsetFreq = ", flexBase);
    }

    // ---- N2: Opus's probes 2 and 7, adopted ----

    [Fact]
    public void The_loop_open_sweep_reaches_our_slices_and_never_another_clients()
    {
        using var rig = Wired();
        rig.Rig.q.MainLoop = false;
        Arrives(rig, 0, RigOnVendorRadio.OurHandle, Up600 + " tx_offset_freq=0.000000");
        Arrives(rig, 1, RigOnVendorRadio.OurHandle, "fm_repeater_offset_freq=0.100000 repeater_offset_dir=DOWN tx_offset_freq=0.000000");
        Arrives(rig, 2, Foreign, Up600 + " tx_offset_freq=0.000000");
        Assert.Equal(3, rig.Vendor.Radio.SliceList.Count);
        Assert.Equal(2, Mine(rig.Rig).Count);
        Assert.Equal(0, rig.Rig.q.Count);

        rig.Rig.q.MainLoop = true;
        rig.Rig.ReconcileTxOffsetsAtLoopOpen();
        Assert.Equal(2, rig.Rig.q.Count);
        Drain(rig);
        Assert.Equal(new[] { "slice set 0 tx_offset_freq=0.600000", "slice set 1 tx_offset_freq=-0.100000" },
            rig.Vendor.Transport.Commands.Where(c => c.Contains("tx_offset_freq=")).ToArray());
    }

    [Fact]
    public void An_earlier_writes_drop_leaves_a_later_writes_record()
    {
        using var k = new RepeaterOffsetRadio();
        var rig = k.C.F.Rig;
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.plus, 600));
        Assert.NotNull(rig.SetRepeaterOffset(FlexBase.OffsetDirections.minus));
        Assert.Equal(FlexBase.OffsetDirections.minus, rig.OffsetDirection);      // control
        var rest = rig.q.CloseAndTakeRest();
        try
        {
            Assert.Equal(2, rest.Count);
            rest[0].OnDropped!();                                                 // the first write's drop only
            Assert.Equal(FlexBase.OffsetDirections.minus, rig.OffsetDirection);
            rest[1].OnDropped!();
            Assert.Equal(FlexBase.OffsetDirections.off, rig.OffsetDirection);
            Assert.Empty(k.OffsetsSent());
        }
        finally { rig.q.MainLoop = true; }
    }
}
