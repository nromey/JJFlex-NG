#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// The 60 m filter hold (#1418 F1 to F3, ruled by Noel 2026-12-15 19:34): the
/// transmit filter and the transmit slice's own receive filter narrowed to the
/// window that fits where the transmit slice is, under the 60 m box, and given
/// back on leaving. The pure machine first, then on the vendored radio.
/// </summary>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class FilterHoldTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(FilterHoldTests));
    private readonly List<RadioCase> _cases = new();
    private readonly List<string> _said = new();
    private readonly List<string> _dirs = new();
    private readonly LicenseConfig _license = new() { Country = "US", EnforceTxRules = true };
    private long _now = 100_000;

    public void Dispose()
    {
        foreach (var c in _cases) c.Dispose();
        foreach (var d in _dirs) try { if (System.IO.Directory.Exists(d)) System.IO.Directory.Delete(d, true); } catch { }
        _scope.Dispose();
    }

    private static readonly TransmitFilterWindow Channel = new(100, 2900, 2800);

    private FilterHoldReading R(TransmitFilterWindow? w, (int, int)? tx, (int, int)? rx = null, bool known = true,
        bool allowed = true, HeldFilter? raised = null) =>
        new() { Window = w, PlaceKnown = known, Tx = tx, Rx = rx, TxChangesAllowed = allowed, NowMs = _now, Raised = raised };

    // ---- the machine ----

    [Fact]
    public void A_wide_transmit_filter_on_a_channel_is_narrowed_to_the_window()
    {
        var hold = new FilterHold();
        var d = hold.Evaluate(R(Channel, (100, 3300)));
        Assert.Equal((100, 2900), d.WriteTx);
        Assert.Equal(FilterHoldSay.Narrowed, d.Say);
        Assert.True(d.SaysTx);
    }

    [Fact]
    public void The_receive_filter_of_the_transmit_slice_is_narrowed_in_the_same_utterance()
    {
        var hold = new FilterHold();
        var d = hold.Evaluate(R(Channel, (100, 3300), (0, 3500)));
        Assert.Equal((100, 2900), d.WriteTx);
        Assert.Equal((100, 2900), d.WriteRx);
        Assert.Equal(FilterHoldSay.Narrowed, d.Say);
        Assert.True(d.SaysTx && d.SaysRx);
    }

    [Fact]
    public void A_filter_already_inside_is_left_alone()
    {
        var hold = new FilterHold();
        var d = hold.Evaluate(R(Channel, (200, 2700), (200, 2700)));
        Assert.Null(d.WriteTx);
        Assert.Null(d.WriteRx);
        Assert.Equal(FilterHoldSay.None, d.Say);
    }

    [Fact]
    public void Leaving_puts_back_after_the_settle()
    {
        var hold = new FilterHold();
        hold.Evaluate(R(Channel, (100, 3300)));
        hold.Evaluate(R(null, (100, 2900)));
        _now += HoldSlot<(int, int)>.SettleMs;
        var d = hold.Evaluate(R(null, (100, 2900)));
        Assert.Equal((100, 3300), d.WriteTx);
        Assert.Equal(FilterHoldSay.PutBack, d.Say);
    }

    [Fact]
    public void Transmit_filter_changes_not_allowed_writes_nothing_and_says_so_once()
    {
        var hold = new FilterHold();
        var d = hold.Evaluate(R(Channel, (100, 3300), allowed: false));
        Assert.Null(d.WriteTx);
        Assert.Equal(FilterHoldSay.CannotHold, d.Say);
        Assert.Equal(FilterHoldSay.None, hold.Evaluate(R(Channel, (100, 3300), allowed: false)).Say);
    }

    [Fact]
    public void With_the_place_unknown_nothing_happens()
    {
        var hold = new FilterHold();
        var d = hold.Evaluate(R(Channel, (100, 3300), known: false));
        Assert.Null(d.WriteTx);
        Assert.False(hold.Holding);
    }

    // ---- a relax inside 60 m is not a put-back (repair round 1, item 7) ----

    private static readonly TransmitFilterWindow ChannelOneDigu =
        SixtyMeterChannels.TransmitFilterWindowFor("US", 5_330_500, "DIGU")!.Value;
    private static readonly TransmitFilterWindow SegmentDigu =
        SixtyMeterChannels.TransmitFilterWindowFor("US", 5_357_000, "DIGU")!.Value;

    /// <summary>
    /// The second checker's sequence: Digital USB, transmit 50 to 3,300, receive
    /// 0 to 4,000, onto channel 1, then the segment stop. The segment brings both
    /// to its fit of what was displaced (50 to 2,850 and 0 to 2,800), which is not
    /// the displaced value, so never "put back". Repair round 1 said it as
    /// narrowed; it is the same 2,800 Hz width as the channel's 100 to 2,900, only
    /// shifted, so since repair round 2, item 7 it is said as nothing at all.
    /// </summary>
    [Fact]
    public void Channel_to_segment_with_a_low_edge_under_100_and_a_wide_filter_is_never_said_as_put_back()
    {
        var hold = new FilterHold();
        var onChannel = hold.Evaluate(R(ChannelOneDigu, (50, 3300), (0, 4000)));
        Assert.Equal((100, 2900), onChannel.WriteTx);
        Assert.Equal((100, 2900), onChannel.WriteRx);
        _now += 5_000;
        var inSegment = hold.Evaluate(R(SegmentDigu, (100, 2900), (100, 2900)));
        Assert.Equal((50, 2850), inSegment.WriteTx);
        Assert.Equal((0, 2800), inSegment.WriteRx);
        Assert.Equal(FilterHoldSay.None, inSegment.Say);   // the same width, shifted
        Assert.True(hold.Holding);   // the records of 50 to 3,300 and 0 to 4,000 are still kept
    }

    /// <summary>
    /// Codex's blocker (repair round 2, item 7): Digital USB, transmit 0 to 2,850,
    /// onto channel 1, the write completes at 100 to 2,850 (2,750 wide); then the
    /// segment writes 0 to 2,800, 2,800 wide. That is wider, never "narrowed".
    /// </summary>
    [Fact]
    public void A_give_back_that_widens_the_filter_is_never_said_as_narrowed()
    {
        var hold = new FilterHold();
        Assert.Equal((100, 2850), hold.Evaluate(R(ChannelOneDigu, (0, 2850))).WriteTx);
        _now += 5_000;
        var inSegment = hold.Evaluate(R(SegmentDigu, (100, 2850)));
        Assert.Equal((0, 2800), inSegment.WriteTx);
        Assert.Equal(FilterHoldSay.Widened, inSegment.Say);
        Assert.True(inSegment.SaysTx);
        string said = TransmitHoldSentences.ForFilter(inSegment, SixtyMeterPlace.Segment)!;
        Assert.Equal("Transmit filter widened as far as the 60 meter segment allows.", said);
        Assert.True(hold.Holding);   // 0 to 2,850 is still what is owed
    }

    [Fact]
    public void Control_a_relax_that_reaches_the_displaced_filter_is_a_put_back()
    {
        var hold = new FilterHold();
        Assert.Equal((100, 2850), hold.Evaluate(R(ChannelOneDigu, (50, 2850))).WriteTx);
        _now += 5_000;
        var inSegment = hold.Evaluate(R(SegmentDigu, (100, 2850)));
        Assert.Equal((50, 2850), inSegment.WriteTx);
        Assert.Equal(FilterHoldSay.PutBack, inSegment.Say);
        Assert.False(hold.Holding);
    }

    // ---- no room is not leaving 60 m (repair round 1, item 8) ----

    [Fact]
    public void A_filter_with_no_room_in_the_window_is_left_alone_and_the_stay_is_kept()
    {
        var hold = new FilterHold();
        var nearTheTop = new TransmitFilterWindow(0, 100, 2800);
        var d = hold.Evaluate(R(nearTheTop, (100, 3300)));
        Assert.Null(d.WriteTx);
        Assert.Equal(FilterHoldSay.None, d.Say);
        // A held filter: no room later in the visit is not leaving.
        hold.Evaluate(R(Channel, (100, 3300)));
        var noRoom = R(null, (100, 2900)) with { NoRoom = true };
        Assert.Null(hold.Evaluate(noRoom).WriteTx);
        _now += HoldSlot<(int, int)>.SettleMs * 2;
        Assert.Null(hold.Evaluate(noRoom with { NowMs = _now }).WriteTx);
        Assert.True(hold.Holding);
        // Control: really leaving puts it back after the settle.
        hold.Evaluate(R(null, (100, 2900)));
        _now += HoldSlot<(int, int)>.SettleMs;
        Assert.Equal((100, 3300), hold.Evaluate(R(null, (100, 2900))).WriteTx);
    }

    /// <summary>Codex's pure probe (repair round 2, item 9): narrow on a channel, off
    /// 60 m for 500 ms, then a no-room spot past the first departure's 2 s, then off
    /// again. The second departure wrote at once instead of waiting its own settle.</summary>
    [Fact]
    public void A_no_room_visit_ends_an_earlier_departure_so_the_next_one_waits_its_own_settle()
    {
        var hold = new FilterHold();
        Assert.Equal((100, 2900), hold.Evaluate(R(Channel, (100, 3300))).WriteTx);
        _now += 1_000;
        Assert.Null(hold.Evaluate(R(null, (100, 2900))).WriteTx);          // off 60 m: settling
        _now += 500;
        var noRoom = R(null, (100, 2900)) with { NoRoom = true, NowMs = _now };
        Assert.Null(hold.Evaluate(noRoom).WriteTx);                         // back on 60 m, no room
        _now += HoldSlot<(int, int)>.SettleMs;
        Assert.Null(hold.Evaluate(noRoom with { NowMs = _now }).WriteTx);
        _now += 100;
        Assert.Null(hold.Evaluate(R(null, (100, 2900))).WriteTx);           // off again: settles first
        _now += HoldSlot<(int, int)>.SettleMs;
        Assert.Equal((100, 3300), hold.Evaluate(R(null, (100, 2900))).WriteTx);   // then puts back
    }

    [Theory]
    [InlineData(5.366455, false)]   // the segment's top, 45 Hz left: still on 60 m, nothing put back
    [InlineData(14.2, true)]        // control: really off 60 m, put back after the settle
    public void Moving_the_dial_to_where_no_filter_fits_does_not_put_the_wide_filter_back(double mhz, bool putBack)
    {
        var c = Rig();
        To(c, 14.2);
        c.F.Vendor.Status("transmit lo=100 hi=3300");
        To(c, 5.357);
        c.F.Rig.EvaluateTransmitHolds("test: into the segment", null);
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        To(c, mhz);
        c.F.Rig.EvaluateTransmitHolds("test: moved", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal(putBack ? 3300 : 2900, c.F.Vendor.Radio.TXFilterHigh);
    }

    // ---- the receive record belongs to one slice (repair round 1, item 9) ----

    [Fact]
    public void A_receive_record_kept_for_one_slice_is_never_put_back_on_another()
    {
        var hold = new FilterHold();
        object a = "slice A", b = "slice B";
        Assert.Equal((100, 2900), hold.Evaluate(R(Channel, null, (0, 3500)) with { RxOwner = a }).WriteRx);
        // Designated B on 20 m, its receive filter by chance what the hold wrote to A.
        hold.Evaluate(R(null, null, (100, 2900)) with { RxOwner = b });
        _now += HoldSlot<(int, int)>.SettleMs;
        var d = hold.Evaluate(R(null, null, (100, 2900)) with { RxOwner = b, NowMs = _now });
        Assert.Null(d.WriteRx);
        Assert.Equal(FilterHoldSay.None, d.Say);
    }

    [Fact]
    public void Control_the_same_slice_gets_its_receive_filter_back()
    {
        var hold = new FilterHold();
        object a = "slice A";
        hold.Evaluate(R(Channel, null, (0, 3500)) with { RxOwner = a });
        hold.Evaluate(R(null, null, (100, 2900)) with { RxOwner = a });
        _now += HoldSlot<(int, int)>.SettleMs;
        var d = hold.Evaluate(R(null, null, (100, 2900)) with { RxOwner = a, NowMs = _now });
        Assert.Equal((0, 3500), d.WriteRx);
        Assert.Equal(a, d.RxOwner);
    }

    [Fact]
    public void On_the_radio_a_designation_change_never_puts_slice_As_receive_filter_on_slice_B()
    {
        var c = Rig();
        var a = c.Tx;
        To(c, 14.2);
        a.UpdateFilter(0, 3500);
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: A onto the channel", null);
        Drain(c);
        Assert.Equal((100, 2900), (a.FilterLow, a.FilterHigh));
        var b = c.Add(2, 14.2);
        b.UpdateFilter(100, 2900);
        Field(a, "_isTransmitSlice", false);
        Field(b, "_isTransmitSlice", true);
        c.F.Rig.EvaluateTransmitHolds("test: designated B", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal((100, 2900), (b.FilterLow, b.FilterHigh));
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.StartsWith("filt 2 0 3500", StringComparison.Ordinal));
    }

    [Fact]
    public void A_queued_receive_narrowing_is_not_written_over_a_filter_that_moved_before_it_ran()
    {
        var c = Rig();
        To(c, 14.2);
        c.Tx.UpdateFilter(0, 3500);
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);   // queued: 100 to 2,900
        c.Tx.UpdateFilter(200, 2700);                                     // moved first, lawful
        Drain(c);
        Assert.Equal((200, 2700), (c.Tx.FilterLow, c.Tx.FilterHigh));
    }

    // ---- a queued transmit write asks again when it runs (repair round 1, item 10) ----

    /// <summary>
    /// Codex's sequence: on channel 1 with 100 to 3,300 cached, the radio reports
    /// a lawful <c>lo=100 hi=2500</c>. FlexLib raises the low edge first, while
    /// the high edge still reads 3,300, so that half-report queues 2,900; the
    /// queued write must not then widen the lawful 2,500, and nothing is said.
    /// </summary>
    [Fact]
    public void A_half_applied_two_edge_report_never_widens_a_lawful_filter()
    {
        var c = Rig();
        To(c, 14.2);
        c.F.Vendor.Status("transmit lo=100 hi=3300");
        Drain(c);
        To(c, 5.3305);
        _said.Clear();
        c.F.Vendor.Transport.Written.Clear();
        c.F.Vendor.Status("transmit lo=100 hi=2500");
        Drain(c);
        Assert.Equal(2500, c.F.Vendor.Radio.TXFilterHigh);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.Contains("2900", StringComparison.Ordinal));
        Assert.Empty(_said);
    }

    [Fact]
    public void Transmit_filter_changes_refused_before_the_queue_reaches_the_write_stop_it()
    {
        var c = Rig();
        To(c, 14.2);
        c.F.Vendor.Status("transmit lo=100 hi=3300");
        Drain(c);
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);   // queued: 100 to 2,900
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=0");
        _said.RemoveAll(s => s.Contains("cannot", StringComparison.OrdinalIgnoreCase));
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.DoesNotContain(_said, s => s.Contains("narrowed", StringComparison.Ordinal));
    }

    [Fact]
    public void Control_a_queued_transmit_narrowing_with_nothing_changed_is_written_and_said_once()
    {
        var c = Rig();
        To(c, 14.2);
        c.F.Vendor.Status("transmit lo=100 hi=3300");
        Drain(c);
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        Assert.Empty(_said);   // said once the write has run, not before
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Single(_said, s => s.Contains("narrowed", StringComparison.Ordinal));
    }

    [Fact]
    public void The_rest_of_one_change_rewritten_after_the_narrowing_was_said_is_not_said_again()
    {
        var c = Rig();
        To(c, 5.3305);
        c.F.Vendor.Status("transmit lo=100 hi=3300");
        Drain(c);
        Assert.Single(_said);
        c.F.Vendor.Status("transmit hi=3300");   // inside the half second: the rest of the same change
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Single(_said);
    }

    // ---- the second checker's N2 (repair round 1, item 11) ----

    /// <summary>
    /// Transmit 50 to 3,300 on 20 m, onto channel 1, the queue drained 600 ms
    /// after the decision. The write passes through 50 to 2,900 (the high edge
    /// first); that report is the hold's own, marked, and never evaluated. Were
    /// it evaluated, 600 ms after the write it is no longer "the rest of the same
    /// change": it would count as another client's raise and be recorded as the
    /// band memory to give back. Leaving then puts back 50 to 3,300, once.
    /// </summary>
    [Fact]
    public void A_slow_queue_still_says_one_sentence_and_puts_back_the_operators_own_filter()
    {
        var c = Rig();
        To(c, 14.2);
        c.F.Vendor.Status("transmit lo=50 hi=3300");
        Drain(c);
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        _now += 600;
        Drain(c);
        Assert.Equal((100, 2900), (c.F.Vendor.Radio.TXFilterLow, c.F.Vendor.Radio.TXFilterHigh));
        Assert.Single(_said);
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal((50, 3300), (c.F.Vendor.Radio.TXFilterLow, c.F.Vendor.Radio.TXFilterHigh));
    }

    // ---- on the vendored radio ----

    private RadioCase Rig()
    {
        var c = new RadioCase("filter-hold-" + Guid.NewGuid().ToString("N"));
        _cases.Add(c);
        var radio = c.F.Vendor.Radio;
        var binding = new ObservationBindingFor(radio).Binding;
        var handler = typeof(FlexBase).GetMethod("radioPropertyChangedHandler", BindingFlags.Instance | BindingFlags.NonPublic)!;
        radio.PropertyChanged += (s, e) => handler.Invoke(c.F.Rig, new object[] { s!, e, binding });
        var sliceHandler = typeof(FlexBase).GetMethod("TransmitHoldSliceChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
        c.Tx.PropertyChanged += (s, e) => sliceHandler.Invoke(c.F.Rig, new object?[] { s, e });
        c.F.Rig.Callouts.OperatorLicense = () => _license;
        c.F.Rig.TransmitHoldClock = () => _now;
        c.F.Rig.TransmitHoldScheduleForTests = _ => { };
        c.F.Rig.TransmitHoldSaid += s => _said.Add(s);
        return c;
    }

    private static void Drain(RadioCase c)
    {
        while (c.F.Rig.q.Count > 0) if (c.F.Rig.q.Dequeue().Item is FlexBase.FunctionDel action) action();
    }

    private static void To(RadioCase c, double mhz, string mode = "USB")
    {
        VendorRadioFixture.SetFrequencyCache(c.Tx, mhz);
        Field(c.Tx, "_demodMode", mode);
    }

    // ---- the operator's transmit filter across a disconnect (ruled by Noel 2026-12-16) ----

    private string PutBackDir()
    {
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "jjf-filter-putback-" + Guid.NewGuid().ToString("N"));
        _dirs.Add(dir);
        return dir;
    }

    /// <summary>A rig whose radio confirms each transmit filter write with its own
    /// lo/hi report, as the 8600 does, and keeps its owed filter in <paramref name="dir"/>.</summary>
    private RadioCase EchoingRig(string dir)
    {
        var c = Rig();
        c.F.Rig.FilterPutBackStoreOverride = new TransmitFilterPutBackStore(_ => dir);
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            var m = System.Text.RegularExpressions.Regex.Match(command, @"^transmit set filter_low=(\d+) filter_high=(\d+)$");
            if (m.Success) c.F.Vendor.Status("transmit lo=" + m.Groups[1].Value + " hi=" + m.Groups[2].Value);
            c.Respond(command);
        };
        return c;
    }

    private static OwedTransmitFilter? OwedOnDisk(string dir, RadioCase c) =>
        new TransmitFilterPutBackStore(_ => dir).Read(c.F.Vendor.Radio.Serial);

    private void NarrowedOnChannelOneFrom3300(RadioCase c)
    {
        To(c, 14.2);
        c.F.Vendor.Status("transmit lo=100 hi=3300");
        Drain(c);
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto channel 1", null);
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
    }

    /// <summary>Half (a): the bench's exit while narrowed. Before the link goes the
    /// operator's 3,300 is written, the disconnect waits for the radio's report of
    /// it, the record goes, and the hold, stood down, narrows nothing after.</summary>
    [Fact]
    public void A_disconnect_puts_the_narrowed_transmit_filter_back_and_waits_for_the_radios_report()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        NarrowedOnChannelOneFrom3300(c);
        Assert.Equal(new OwedTransmitFilter((100, 3300), (100, 2900)), OwedOnDisk(dir, c));
        c.F.Vendor.Transport.Written.Clear();
        c.F.Rig.PutTransmitFilterBackBeforeDisconnect("test");
        Assert.Contains("transmit set filter_low=100 filter_high=3300", c.F.Vendor.Transport.Commands);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
        c.F.Rig.EvaluateTransmitHolds("test: a report during the teardown", null);
        Drain(c);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.Contains("filter_high=2900", StringComparison.Ordinal));
    }

    [Fact]
    public void A_disconnect_put_back_the_radio_never_reports_leaves_the_record_for_the_next_connect()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        NarrowedOnChannelOneFrom3300(c);
        c.F.Vendor.Transport.CommandWritten = c.Respond;     // accepted, but no lo/hi report
        var started = DateTime.UtcNow;
        c.F.Rig.PutTransmitFilterBackBeforeDisconnect("test");
        Assert.True(DateTime.UtcNow - started >= TimeSpan.FromMilliseconds(FlexBase.FilterPutBackAtDisconnectWaitMs - 100));
        Assert.Equal(new OwedTransmitFilter((100, 3300), (100, 2900)), OwedOnDisk(dir, c));
    }

    /// <summary>The record is kept as soon as the radio accepts the narrowing, even
    /// with no lo/hi report after it (the fixture's plain answer).</summary>
    [Fact]
    public void The_operators_filter_is_kept_on_disk_once_the_radio_accepts_a_narrowing()
    {
        string dir = PutBackDir();
        var c = Rig();
        c.F.Rig.FilterPutBackStoreOverride = new TransmitFilterPutBackStore(_ => dir);
        NarrowedOnChannelOneFrom3300(c);
        Assert.Equal(new OwedTransmitFilter((100, 3300), (100, 2900)), OwedOnDisk(dir, c));
        // And leaving 60 m puts it back and forgets it.
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
    }

    // ---- repair round 3, item 6: the record lives until the radio has taken the put-back ----

    /// <summary>Codex's window: narrowed on channel 1, move to 20 m, the settle ends
    /// and the put-back is queued, and the record was already deleted. A drop now
    /// left nothing to recover.</summary>
    [Fact]
    public void The_record_stays_until_the_radio_takes_the_put_back_and_survives_a_drop_in_that_window()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        NarrowedOnChannelOneFrom3300(c);
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);    // the put-back is queued, not yet run
        Assert.Equal(new OwedTransmitFilter((100, 3300), (100, 2900)), OwedOnDisk(dir, c));
        // The connection falls before the queue runs.
        typeof(FlexBase).GetMethod("ForgetTransmitHolds", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(c.F.Rig, null);
        Assert.Equal(new OwedTransmitFilter((100, 3300), (100, 2900)), OwedOnDisk(dir, c));
    }

    [Fact]
    public void Control_once_the_radio_takes_the_put_back_the_record_goes()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        NarrowedOnChannelOneFrom3300(c);
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
    }

    [Fact]
    public void A_clean_disconnect_in_that_window_still_puts_the_filter_back()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        NarrowedOnChannelOneFrom3300(c);
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        c.F.Vendor.Transport.Written.Clear();
        c.F.Rig.PutTransmitFilterBackBeforeDisconnect("test");
        Assert.Contains("transmit set filter_low=100 filter_high=3300", c.F.Vendor.Transport.Commands);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
    }

    [Fact]
    public void A_settle_that_ends_while_filter_changes_are_not_allowed_keeps_the_record()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        NarrowedOnChannelOneFrom3300(c);
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=0");
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Equal(new OwedTransmitFilter((100, 3300), (100, 2900)), OwedOnDisk(dir, c));
    }

    // ---- repair round 3, item 7: the disconnect's wait needs both edges from the radio ----

    /// <summary>Codex: one genuine edge beside a cached one ended the wait. Own
    /// 50 to 3,300 narrowed to 100 to 2,900 (both edges move); the radio's only
    /// report is the high edge, and the low in FlexLib's cache is the one our
    /// acceptance put there.</summary>
    [Fact]
    public void A_disconnect_wait_is_not_ended_by_one_reported_edge_beside_a_cached_one()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        To(c, 14.2);
        c.F.Vendor.Status("transmit lo=50 hi=3300");
        Drain(c);
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto channel 1", null);
        Drain(c);
        Assert.Equal((100, 2900), (c.F.Vendor.Radio.TXFilterLow, c.F.Vendor.Radio.TXFilterHigh));
        Assert.Equal(new OwedTransmitFilter((50, 3300), (100, 2900)), OwedOnDisk(dir, c));
        // The put-back is accepted first (our acceptance puts 50 to 3,300 in the
        // cache), then the radio reports only its high edge.
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            c.Respond(command);
            if (command.StartsWith("transmit set filter_", StringComparison.Ordinal)) c.F.Vendor.Status("transmit hi=3300");
        };
        c.F.Rig.PutTransmitFilterBackBeforeDisconnect("test");
        Assert.Equal(new OwedTransmitFilter((50, 3300), (100, 2900)), OwedOnDisk(dir, c));
    }

    /// <summary>Codex, noted: an owed put-back refused at a reconnect was never asked
    /// again on that connection. Asked again when filter changes become allowed.</summary>
    [Fact]
    public void An_owed_put_back_refused_at_a_reconnect_is_asked_again_when_filter_changes_are_allowed()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        new TransmitFilterPutBackStore(_ => dir).Write(c.F.Vendor.Radio.Serial, new OwedTransmitFilter((100, 3300), (100, 2900)));
        var echo = c.F.Vendor.Transport.CommandWritten;
        RadioRefuses(c, "transmit set filter_");
        To(c, 21.195);
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        int Sent() => c.F.Vendor.Transport.Commands.Count(x => x == "transmit set filter_low=100 filter_high=3300");
        Assert.Equal(1, Sent());
        c.F.Rig.EvaluateTransmitHolds("test: nothing new", null);
        Drain(c);
        Assert.Equal(1, Sent());                         // not asked on every evaluation
        c.F.Vendor.Transport.CommandWritten = echo;
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=0");
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=1");
        Drain(c);
        Assert.Equal(2, Sent());
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
    }

    [Fact]
    public void Disconnect_puts_the_transmit_filter_back_before_the_profiles()
    {
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(IntegrationPassTree.Root, "Radios", "FlexBase.cs"));
        int start = src.IndexOf("public void Disconnect()", StringComparison.Ordinal);
        int filter = src.IndexOf("PutTransmitFilterBackBeforeDisconnect(\"Disconnect\")", start, StringComparison.Ordinal);
        int profiles = src.IndexOf("PutProfilesBackOnDisconnect();", start, StringComparison.Ordinal);
        Assert.True(start > 0 && filter > start && profiles > filter);
    }

    /// <summary>Half (b): a crash or a dropped link while narrowed. The record outlives
    /// the connection; at the next one, off 60 m, with the radio still reporting the
    /// narrowed pair the hold wrote, the operator's filter goes back and the record goes.</summary>
    [Fact]
    public void A_filter_left_narrowed_by_a_connection_that_ended_is_put_back_once_off_60_meters()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        NarrowedOnChannelOneFrom3300(c);
        // The connection falls without a disconnect: the hold's record is the session's only.
        typeof(FlexBase).GetMethod("ForgetTransmitHolds", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(c.F.Rig, null);
        Assert.Equal(new OwedTransmitFilter((100, 3300), (100, 2900)), OwedOnDisk(dir, c));
        // The next connection: the profile gives back 2,900, on 60 m first.
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);         // on 60 m: nothing yet
        To(c, 21.195);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
    }

    /// <summary>
    /// Codex's round 2 re-check (repair round 3, item 5): a reconnect on 21.195 with
    /// an owed record queues the put-back; the slice moves onto channel 1 before the
    /// queue reaches it, and 3,300 Hz went out on the channel. The place is read
    /// again when the put-back runs.
    /// </summary>
    [Fact]
    public void An_owed_put_back_queued_off_60_meters_is_not_sent_after_a_move_onto_a_channel()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        new TransmitFilterPutBackStore(_ => dir).Write(c.F.Vendor.Radio.Serial, new OwedTransmitFilter((100, 3300), (100, 2900)));
        To(c, 21.195);
        c.F.Vendor.Status("transmit lo=100 hi=2900");      // the put-back is queued here
        Assert.True(c.F.Rig.q.Count > 0);
        To(c, 5.3305);                                     // onto channel 1 before the queue runs
        Drain(c);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.Contains("filter_high=3300", StringComparison.Ordinal));
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Equal(new OwedTransmitFilter((100, 3300), (100, 2900)), OwedOnDisk(dir, c));
        // Control: back off 60 m, it goes back.
        To(c, 21.195);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m again", null);
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
    }

    [Fact]
    public void An_owed_filter_is_not_put_back_over_a_filter_something_else_set()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        new TransmitFilterPutBackStore(_ => dir).Write(c.F.Vendor.Radio.Serial, new OwedTransmitFilter((250, 2900), (250, 1400)));
        To(c, 21.195);
        c.F.Vendor.Status("transmit lo=250 hi=2700");
        Drain(c);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.StartsWith("transmit set filter_", StringComparison.Ordinal));
        Assert.Equal(2700, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
    }

    [Fact]
    public void Control_the_benchs_case_an_owed_250_to_1400_at_15_meters_goes_back_to_250_to_2900()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        new TransmitFilterPutBackStore(_ => dir).Write(c.F.Vendor.Radio.Serial, new OwedTransmitFilter((250, 2900), (250, 1400)));
        To(c, 21.195);
        c.F.Vendor.Status("transmit lo=250 hi=1400");
        Drain(c);
        Assert.Equal((250, 2900), (c.F.Vendor.Radio.TXFilterLow, c.F.Vendor.Radio.TXFilterHigh));
        Assert.Null(OwedOnDisk(dir, c));
    }

    // ---- repair round 4, item 4: one continuous original across consecutive stays ----

    private void ReconnectOnChannelOneOwing3300(RadioCase c, string dir)
    {
        new TransmitFilterPutBackStore(_ => dir).Write(c.F.Vendor.Radio.Serial, new OwedTransmitFilter((100, 3300), (100, 2900)));
        To(c, 5.3305);
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.StartsWith("transmit set filter_", StringComparison.Ordinal));
        To(c, 5.365);                                      // the segment's top: 1,500 Hz of room
        c.F.Rig.EvaluateTransmitHolds("test: to 5.365", null);
        Drain(c);
        Assert.Equal((100, 1500), (c.F.Vendor.Radio.TXFilterLow, c.F.Vendor.Radio.TXFilterHigh));
    }

    /// <summary>Codex's blocker 1 (round 3 re-check): owed 100 to 3,300 from a previous
    /// stay's 100 to 2,900; reconnect on channel 1 at 2,900; 5.365 narrows to 1,500;
    /// on 20 m the stay gave back 2,900 and the old queued put-back, finding 1,500,
    /// dropped the older obligation, so 3,300 was lost.</summary>
    [Fact]
    public void Consecutive_narrowings_give_back_the_one_original_filter()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        ReconnectOnChannelOneOwing3300(c, dir);
        Assert.Equal(new OwedTransmitFilter((100, 3300), (100, 1500)), OwedOnDisk(dir, c));   // one record
        c.F.Vendor.Transport.Written.Clear();
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        Drain(c);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal((100, 3300), (c.F.Vendor.Radio.TXFilterLow, c.F.Vendor.Radio.TXFilterHigh));
        Assert.Equal(new[] { "transmit set filter_low=100 filter_high=3300" },
            c.F.Vendor.Transport.Commands.Where(x => x.StartsWith("transmit set filter_", StringComparison.Ordinal)).ToArray());
        Assert.Null(OwedOnDisk(dir, c));
    }

    /// <summary>The same, with the link dropping while narrowed to 1,500: the next
    /// connect finds the one record and gives back 3,300.</summary>
    [Fact]
    public void A_drop_after_consecutive_narrowings_still_owes_the_original()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        ReconnectOnChannelOneOwing3300(c, dir);
        typeof(FlexBase).GetMethod("ForgetTransmitHolds", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(c.F.Rig, null);
        Assert.Equal(new OwedTransmitFilter((100, 3300), (100, 1500)), OwedOnDisk(dir, c));
        To(c, 21.195);
        c.F.Vendor.Status("transmit lo=100 hi=1500");
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
    }

    /// <summary>The carry keeps the write's own record (HoldSlot.CarryOriginal): a
    /// narrowing over an owed pair that is withheld at its run gives the stay back,
    /// so it is written once filter changes are allowed again, not left "on its way".</summary>
    [Fact]
    public void A_carried_narrowing_withheld_at_its_run_is_written_when_allowed_again()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        new TransmitFilterPutBackStore(_ => dir).Write(c.F.Vendor.Radio.Serial, new OwedTransmitFilter((100, 3300), (100, 2900)));
        To(c, 5.3305);
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        To(c, 5.365);
        c.F.Rig.EvaluateTransmitHolds("test: to 5.365", null);           // the narrowing is queued
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=0");        // and withheld at its run
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=1");
        Drain(c);
        Assert.Equal(1500, c.F.Vendor.Radio.TXFilterHigh);
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
    }

    /// <summary>Control: within one stay (channel 1, then 5.365, never leaving 60 m)
    /// the slot's own record already carries 3,300.</summary>
    [Fact]
    public void Control_one_stay_across_two_places_gives_back_its_own_original()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        NarrowedOnChannelOneFrom3300(c);
        To(c, 5.365);
        c.F.Rig.EvaluateTransmitHolds("test: to 5.365", null);
        Drain(c);
        Assert.Equal(1500, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Equal(new OwedTransmitFilter((100, 3300), (100, 1500)), OwedOnDisk(dir, c));
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
    }

    // ---- repair round 4, item 5: a later genuine choice retires the put-back ----

    /// <summary>Codex: 3,300 narrowed to 2,900 on channel 1; off to 20 m; the operator
    /// chose 2,700 and the settle ended; then chose 2,900; at the disconnect 3,300 was
    /// sent over the operator's own 2,900. The choice of 2,700 retires the put-back.</summary>
    [Fact]
    public void A_choice_after_leaving_retires_the_put_back_at_a_disconnect()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        ChoseAfterLeaving(c);
        c.F.Vendor.Transport.Written.Clear();
        c.F.Rig.PutTransmitFilterBackBeforeDisconnect("test");
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.StartsWith("transmit set filter_", StringComparison.Ordinal));
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
    }

    /// <summary>The drop variant: the record on disk went with the choice, so the next
    /// connect, finding the radio at exactly 2,900, sends nothing.</summary>
    [Fact]
    public void A_choice_after_leaving_retires_the_record_a_drop_would_find()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        ChoseAfterLeaving(c);
        typeof(FlexBase).GetMethod("ForgetTransmitHolds", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(c.F.Rig, null);
        Assert.Null(OwedOnDisk(dir, c));
        c.F.Vendor.Transport.Written.Clear();
        To(c, 21.195);
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.StartsWith("transmit set filter_", StringComparison.Ordinal));
    }

    private void ChoseAfterLeaving(RadioCase c)
    {
        NarrowedOnChannelOneFrom3300(c);
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        c.F.Vendor.Status("transmit lo=100 hi=2700");      // the operator's choice
        Drain(c);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal(2700, c.F.Vendor.Radio.TXFilterHigh);
        c.F.Vendor.Status("transmit lo=100 hi=2900");      // and a later one
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
    }

    /// <summary>The same for a debt an earlier connection left: owed 3,300 from 2,900,
    /// reconnect on channel 1 at 2,900, the operator chooses 2,700 there, then 2,900,
    /// then leaves 60 m. Nothing is sent.</summary>
    [Fact]
    public void A_choice_retires_an_earlier_connections_debt_too()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        new TransmitFilterPutBackStore(_ => dir).Write(c.F.Vendor.Radio.Serial, new OwedTransmitFilter((100, 3300), (100, 2900)));
        To(c, 5.3305);
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        c.F.Vendor.Status("transmit lo=100 hi=2700");
        Drain(c);
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        Assert.Null(OwedOnDisk(dir, c));
        To(c, 21.195);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        Drain(c);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.StartsWith("transmit set filter_", StringComparison.Ordinal));
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
    }

    /// <summary>Control: a report of the narrowed pair itself is no choice, and an
    /// earlier connection's debt still goes back off 60 m.</summary>
    [Fact]
    public void Control_a_report_of_the_narrowed_pair_keeps_the_debt()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        new TransmitFilterPutBackStore(_ => dir).Write(c.F.Vendor.Radio.Serial, new OwedTransmitFilter((100, 3300), (100, 2900)));
        To(c, 5.3305);
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        Assert.Equal(new OwedTransmitFilter((100, 3300), (100, 2900)), OwedOnDisk(dir, c));
        To(c, 21.195);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
    }

    /// <summary>Control: one edge of a status line applied, halfway between the
    /// narrowed pair and the operator's own, is no choice either.</summary>
    [Fact]
    public void Control_a_report_halfway_between_the_narrowed_pair_and_the_own_is_no_choice()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        To(c, 14.2);
        c.F.Vendor.Status("transmit lo=50 hi=3300");
        Drain(c);
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto channel 1", null);
        Drain(c);
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=0");
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal(new OwedTransmitFilter((50, 3300), (100, 2900)), OwedOnDisk(dir, c));
        c.F.Vendor.Status("transmit lo=50");               // the first edge of the radio's own report
        Drain(c);
        Assert.Equal(new OwedTransmitFilter((50, 3300), (100, 2900)), OwedOnDisk(dir, c));
    }

    // ---- repair round 5, item 6: a whole report is a choice, even at the halfway pair ----

    private static bool FilterCommandSent(RadioCase c) =>
        c.F.Vendor.Transport.Commands.Any(x => x.StartsWith("transmit set filter_", StringComparison.Ordinal));

    /// <summary>
    /// Codex's re-check of round 4, first sequence: owed 50 to 3,300 from 100 to
    /// 2,900; reconnect on channel 1 with the 60 m rules off and the narrowed pair
    /// reported. The operator sets the low cut to 50 and the radio reports 50 to
    /// 2,900 whole; later sets it back to 100; then moves to 21.195. The whole 50 to
    /// 2,900 was read as halfway and kept, so 50 to 3,300 went out unasked.
    /// </summary>
    [Fact]
    public void A_whole_report_at_the_halfway_pair_retires_an_earlier_connections_debt()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        new TransmitFilterPutBackStore(_ => dir).Write(c.F.Vendor.Radio.Serial, new OwedTransmitFilter((50, 3300), (100, 2900)));
        _license.EnforceTxRules = false;
        To(c, 5.3305);
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        c.F.Rig.TXFilterLow = 50;                          // the Home field's low cut
        Drain(c);
        c.F.Vendor.Status("transmit lo=50 hi=2900");       // the radio's whole report of it
        Drain(c);
        _now += 30_000;
        c.F.Rig.TXFilterLow = 100;
        Drain(c);
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        _now += 30_000;
        c.F.Vendor.Transport.Written.Clear();
        To(c, 21.195);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        Drain(c);
        Assert.False(FilterCommandSent(c), string.Join(" | ", c.F.Vendor.Transport.Commands));
        Assert.Equal((100, 2900), (c.F.Vendor.Radio.TXFilterLow, c.F.Vendor.Radio.TXFilterHigh));
        Assert.Null(OwedOnDisk(dir, c));
    }

    /// <summary>
    /// Codex's second sequence, on this connection: narrowed from 50 to 3,300 on
    /// channel 1, then off 60 m; inside the 2 s settle the operator sets 50 and the
    /// radio reports 50 to 2,900 whole; the settle ends; the operator sets 100 again;
    /// a clean disconnect sent 50 to 3,300 over it. The whole report inside the
    /// settle ends the stay as a choice, so nothing is sent.
    /// </summary>
    [Fact]
    public void A_whole_report_at_the_halfway_pair_inside_the_settle_is_a_choice_at_the_disconnect()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        To(c, 14.2);
        c.F.Vendor.Status("transmit lo=50 hi=3300");
        Drain(c);
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto channel 1", null);
        Drain(c);
        Assert.Equal((100, 2900), (c.F.Vendor.Radio.TXFilterLow, c.F.Vendor.Radio.TXFilterHigh));
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        c.F.Rig.TXFilterLow = 50;
        Drain(c);
        c.F.Vendor.Status("transmit lo=50 hi=2900");       // whole, inside the settle
        Drain(c);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        c.F.Rig.TXFilterLow = 100;
        Drain(c);
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();
        c.F.Rig.PutTransmitFilterBackBeforeDisconnect("test");
        Assert.False(FilterCommandSent(c), string.Join(" | ", c.F.Vendor.Transport.Commands));
        Assert.Equal((100, 2900), (c.F.Vendor.Radio.TXFilterLow, c.F.Vendor.Radio.TXFilterHigh));
        Assert.Null(OwedOnDisk(dir, c));
    }

    /// <summary>
    /// The within-settle case (Codex, noted since round 3): after leaving, a whole
    /// report of another pair and then of the narrowed pair, both inside one 2 s
    /// settle. The slot used to own the narrowed pair again at the settle's end and
    /// gave back 50 to 3,300 over the operator's return. The first whole report ends
    /// the stay and retires the record: nothing at the settle, nothing at a disconnect.
    /// </summary>
    [Fact]
    public void A_choice_then_a_return_to_the_narrowed_pair_inside_one_settle_puts_nothing_back()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        To(c, 14.2);
        c.F.Vendor.Status("transmit lo=50 hi=3300");
        Drain(c);
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto channel 1", null);
        Drain(c);
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        c.F.Vendor.Status("transmit lo=100 hi=2700");      // a choice
        Drain(c);
        c.F.Vendor.Status("transmit lo=100 hi=2900");      // and back, inside the same settle
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.False(FilterCommandSent(c), string.Join(" | ", c.F.Vendor.Transport.Commands));
        c.F.Rig.PutTransmitFilterBackBeforeDisconnect("test");
        Assert.False(FilterCommandSent(c), string.Join(" | ", c.F.Vendor.Transport.Commands));
        Assert.Equal((100, 2900), (c.F.Vendor.Radio.TXFilterLow, c.F.Vendor.Radio.TXFilterHigh));
        Assert.Null(OwedOnDisk(dir, c));
    }

    /// <summary>Control: the radio's whole report of the pair the hold wrote, after
    /// leaving, is no choice; the settle still gives back 50 to 3,300.</summary>
    [Fact]
    public void Control_a_whole_report_of_the_narrowed_pair_after_leaving_still_gets_the_put_back()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        To(c, 14.2);
        c.F.Vendor.Status("transmit lo=50 hi=3300");
        Drain(c);
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto channel 1", null);
        Drain(c);
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal((50, 3300), (c.F.Vendor.Radio.TXFilterLow, c.F.Vendor.Radio.TXFilterHigh));
        Assert.Null(OwedOnDisk(dir, c));
    }

    // ---- repair round 5, item 7: a finished owed put-back does not block the next ----

    /// <summary>
    /// Codex's re-check of round 4: reconnect off 60 m owing 3,300 from 2,900; the
    /// radio takes it and the record goes. Then channel 1 narrows to 2,900 again, the
    /// leave's put-back is denied through the whole settle, and filter changes come
    /// back off 60 m: the newly owed 3,300 stayed on disk and nothing went out,
    /// because the first put-back left its in-flight flag set.
    /// </summary>
    [Fact]
    public void Two_owed_put_backs_on_one_connection_both_go()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        new TransmitFilterPutBackStore(_ => dir).Write(c.F.Vendor.Radio.Serial, new OwedTransmitFilter((100, 3300), (100, 2900)));
        To(c, 21.195);
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
        DeniedThroughTheSettle(c);                       // channel 1 narrows to 2,900; the leave is denied
        Assert.Equal(new OwedTransmitFilter((100, 3300), (100, 2900)), OwedOnDisk(dir, c));
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=1");
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
        Assert.Equal(2, c.F.Vendor.Transport.Commands.Count(x => x == "transmit set filter_low=100 filter_high=3300"));
    }

    // ---- repair round 4, item 6: the put-back recovered when filter changes are allowed again ----

    /// <summary>Codex: denied through the whole 2 s leave settle on 20 m, then allowed.
    /// The owed 3,300 waited for the next connect; now it goes back in this one.</summary>
    [Fact]
    public void A_put_back_denied_through_the_settle_goes_when_filter_changes_are_allowed_again()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        DeniedThroughTheSettle(c);
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=1");
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
    }

    /// <summary>Control: allowed again while back on a channel, nothing goes out
    /// there; leaving 60 m afterwards gives back 3,300.</summary>
    [Fact]
    public void Control_allowed_again_on_a_channel_waits_until_off_60_meters()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        DeniedThroughTheSettle(c);
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: back on channel 1", null);
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=1");
        Drain(c);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.StartsWith("transmit set filter_", StringComparison.Ordinal));
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        To(c, 21.195);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
    }

    private void DeniedThroughTheSettle(RadioCase c)
    {
        NarrowedOnChannelOneFrom3300(c);
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=0");
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
    }

    /// <summary>Both at once: consecutive narrowings over an earlier connection's debt
    /// (2,900 then 1,500), and the leave's put-back denied through the settle. When
    /// filter changes are allowed again the one original, 3,300, goes back.</summary>
    [Fact]
    public void After_consecutive_narrowings_a_denied_put_back_still_gives_back_the_original()
    {
        string dir = PutBackDir();
        var c = EchoingRig(dir);
        ReconnectOnChannelOneOwing3300(c, dir);
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=0");
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal(1500, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Equal(new OwedTransmitFilter((100, 3300), (100, 1500)), OwedOnDisk(dir, c));
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=1");
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Null(OwedOnDisk(dir, c));
    }

    // ---- repair round 4, item 7: the radio's own whole report is its answer ----

    /// <summary>Codex: the radio reported both edges of the written pair but its reply
    /// to the command never came, and "may not have changed" was said over a filter
    /// the radio had just reported.</summary>
    [Fact]
    public void The_radios_whole_report_of_the_written_pair_confirms_a_write_it_never_answered()
    {
        var c = OnTwentyAt3300();
        c.F.Rig.RestoreWriteWait = TimeSpan.FromMilliseconds(50);
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            var m = System.Text.RegularExpressions.Regex.Match(command, @"^transmit set filter_low=(\d+) filter_high=(\d+)$");
            if (m.Success) c.F.Vendor.Status("transmit lo=" + m.Groups[1].Value + " hi=" + m.Groups[2].Value);   // no reply
            else answer!(command);
        };
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        Drain(c);
        System.Threading.Thread.Sleep(300);
        Assert.Equal((100, 2900), (c.F.Vendor.Radio.TXFilterLow, c.F.Vendor.Radio.TXFilterHigh));
        Assert.Single(_said);
        Assert.Contains("narrowed", _said[0], StringComparison.Ordinal);
        Assert.DoesNotContain("did not answer", _said[0], StringComparison.Ordinal);
    }

    /// <summary>Control: one edge reported is not the radio's report of the pair.</summary>
    [Fact]
    public void Control_one_reported_edge_without_a_reply_is_still_unanswered()
    {
        var c = OnTwentyAt3300();
        c.F.Rig.RestoreWriteWait = TimeSpan.FromMilliseconds(50);
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith("transmit set filter_", StringComparison.Ordinal)) c.F.Vendor.Status("transmit hi=2900");
            else answer!(command);
        };
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        Drain(c);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (_said.Count == 0 && DateTime.UtcNow < deadline) System.Threading.Thread.Sleep(10);
        Assert.Single(_said);
        Assert.Equal("Transmit filter may not have changed. The radio did not answer.", _said[0]);
    }

    /// <summary>The same for the transmit slice's receive filter: the slice's own report
    /// of the written edges (FlexLib reports only an edge that moved) confirms it.</summary>
    [Fact]
    public void The_slices_own_report_of_the_written_receive_filter_confirms_a_write_it_never_answered()
    {
        var c = Rig();
        To(c, 14.2);
        c.Tx.UpdateFilter(0, 3500);
        Drain(c);
        c.F.Rig.RestoreWriteWait = TimeSpan.FromMilliseconds(50);
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            var m = System.Text.RegularExpressions.Regex.Match(command, @"^filt \d+ (-?\d+) (-?\d+)$");
            if (m.Success) c.Tx.StatusUpdate("filter_lo=" + m.Groups[1].Value + " filter_hi=" + m.Groups[2].Value);   // no reply
            else answer!(command);
        };
        _said.Clear();
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        Drain(c);
        System.Threading.Thread.Sleep(300);
        Assert.Equal((100, 2900), (c.Tx.FilterLow, c.Tx.FilterHigh));
        Assert.DoesNotContain(_said, s => s.Contains("did not answer", StringComparison.Ordinal));
        Assert.Contains(_said, s => s.Contains("eceive filter", StringComparison.Ordinal) && s.Contains("narrowed", StringComparison.Ordinal));
    }

    // ---- repair round 5, item 8: our own filter set is not the radio's confirmation ----

    private void WaitForSaid(Func<string, bool> what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!_said.Any(what) && DateTime.UtcNow < deadline) System.Threading.Thread.Sleep(10);
    }

    /// <summary>
    /// Codex's re-check of round 4: on channel 1 the hold sends a one-edge receive
    /// narrowing, 100 to 3,500 to 100 to 2,900, and the radio says nothing. The
    /// operator chooses that same pair through the app before the hold's deadline;
    /// FlexLib's setter raised the slice's change at once and it was taken for the
    /// radio's report, so "Receive filter narrowed" was said with nothing from the radio.
    /// </summary>
    [Fact]
    public void Our_own_receive_filter_set_is_never_the_radios_confirmation_of_the_holds_write()
    {
        var c = Rig();
        To(c, 14.2);
        c.Tx.UpdateFilter(100, 3500);
        Drain(c);
        c.F.Rig.RestoreWriteWait = TimeSpan.FromMilliseconds(200);
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (!command.StartsWith("filt ", StringComparison.Ordinal)) answer!(command);   // no reply, no status
        };
        _said.Clear();
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        Drain(c);
        Assert.Contains(c.F.Vendor.Transport.Commands, x => x.StartsWith("filt ", StringComparison.Ordinal) && x.EndsWith(" 100 2900", StringComparison.Ordinal));
        c.F.Rig.SetFilter(100, 2900);                      // the operator's own choice of the same pair
        Drain(c);
        Assert.Equal((100, 2900), (c.Tx.FilterLow, c.Tx.FilterHigh));
        WaitForSaid(s => s.Contains("did not answer", StringComparison.Ordinal));
        Assert.DoesNotContain(_said, s => s.Contains("narrowed", StringComparison.Ordinal));
        Assert.Contains(_said, s => s.Contains("did not answer", StringComparison.Ordinal));
    }

    /// <summary>The transmit filter's equivalent: the radio reports one edge of the
    /// written pair, and the app's own set supplies the other; that is no report of
    /// the pair by the radio.</summary>
    [Fact]
    public void Our_own_transmit_filter_set_is_never_the_radios_confirmation_of_the_holds_write()
    {
        var c = OnTwentyAt3300();
        c.F.Rig.RestoreWriteWait = TimeSpan.FromMilliseconds(200);
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (!command.StartsWith("transmit set filter_", StringComparison.Ordinal)) answer!(command);   // no reply
        };
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        Drain(c);
        Assert.Contains("transmit set filter_low=100 filter_high=2900", c.F.Vendor.Transport.Commands);
        c.F.Vendor.Status("transmit lo=100");              // one edge from the radio
        Drain(c);
        c.F.Rig.TXFilterHigh = 2900;                       // the other from the app's own set
        Drain(c);
        Assert.Equal((100, 2900), (c.F.Vendor.Radio.TXFilterLow, c.F.Vendor.Radio.TXFilterHigh));
        WaitForSaid(s => s.Contains("did not answer", StringComparison.Ordinal));
        Assert.DoesNotContain(_said, s => s.Contains("narrowed", StringComparison.Ordinal));
        Assert.Contains(_said, s => s.Contains("did not answer", StringComparison.Ordinal));
    }

    /// <summary>Control: the radio's own report of the same edge confirms it, as before.</summary>
    [Fact]
    public void Control_the_radios_own_report_of_the_other_edge_confirms_the_holds_write()
    {
        var c = OnTwentyAt3300();
        c.F.Rig.RestoreWriteWait = TimeSpan.FromMilliseconds(200);
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (!command.StartsWith("transmit set filter_", StringComparison.Ordinal)) answer!(command);
        };
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        Drain(c);
        c.F.Vendor.Status("transmit lo=100");
        c.F.Vendor.Status("transmit hi=2900");
        Drain(c);
        WaitForSaid(s => s.Contains("narrowed", StringComparison.Ordinal));
        Assert.Contains(_said, s => s.Contains("narrowed", StringComparison.Ordinal));
        Assert.DoesNotContain(_said, s => s.Contains("did not answer", StringComparison.Ordinal));
    }

    // ---- narrow only where the frequency is lawful (ruled by Noel 2026-12-16) ----

    /// <summary>The bench's sequence (2026-12-16, part 2): rules box checked, 5.3320
    /// USB, 1.5 kHz above channel 1's dial. The hold narrowed to 100 to 1,400, the
    /// radio accepted it and the Tune press keyed. Now nothing is narrowed, and when
    /// the radio refuses, the reason said is the dial.</summary>
    [Fact]
    public void Off_the_dial_on_a_channel_the_filter_is_left_alone_and_the_dial_sentence_stands()
    {
        Lexicon.Load(Lexicon.Partitions);
        var c = OnTwentyAt3300();
        To(c, 5.332);
        c.F.Rig.EvaluateTransmitHolds("test: 1.5 kHz above channel 1's dial", null);
        Drain(c);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.StartsWith("transmit set filter_", StringComparison.Ordinal));
        Assert.Equal((100, 3300), (c.F.Vendor.Radio.TXFilterLow, c.F.Vendor.Radio.TXFilterHigh));
        Assert.Empty(_said);
        c.F.Vendor.Status("interlock state=NOT_READY reason=OUT_OF_BAND");
        var reading = c.F.Rig.ReadTuneStanding();
        Assert.Equal(SixtyMeterReason.Dial, reading.SixtyMeter);
        Assert.Equal(Lexicon.Get("audio.tune.refused_sixty_dial"), TuneAnswer.NotKeyedSentence(reading, tune: true));
    }

    [Fact]
    public void Control_on_the_channels_dial_the_filter_is_narrowed()
    {
        var c = OnTwentyAt3300();
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: on channel 1's dial", null);
        Drain(c);
        Assert.Equal((100, 2900), (c.F.Vendor.Radio.TXFilterLow, c.F.Vendor.Radio.TXFilterHigh));
    }

    /// <summary>Narrowed at the dial, then tuned off it on the same channel: treated
    /// as leaving, so what the hold took is put back after the settle.</summary>
    [Fact]
    public void Tuning_off_the_dial_on_the_same_channel_puts_back_what_the_hold_took()
    {
        var c = OnTwentyAt3300();
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: on channel 1's dial", null);
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        To(c, 5.332);
        c.F.Rig.EvaluateTransmitHolds("test: off the dial", null);
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);   // settling
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
    }

    // ---- a queued write and the live place (repair round 2, item 9) ----

    /// <summary>Codex's sequence: narrowed on channel 1, off 60 m, the settle queues
    /// the put-back of 3,300, and the slice is back on channel 1 before the queue
    /// reaches it. The put-back no longer fits there and is not written.</summary>
    [Fact]
    public void A_put_back_queued_off_60_meters_is_not_written_after_a_return_to_the_channel()
    {
        var c = OnTwentyAt3300();
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);              // queues 3,300
        To(c, 5.3305);                                                     // back before it runs
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.Contains("filter_high=3300", StringComparison.Ordinal));
        Assert.DoesNotContain(_said, s => s.Contains("put back", StringComparison.Ordinal));
        // And the record is still owed: leaving for good puts 3,300 back.
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m again", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle again", null);
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
    }

    [Fact]
    public void Control_a_put_back_queued_and_run_off_60_meters_is_written()
    {
        var c = OnTwentyAt3300();
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        Drain(c);
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
    }

    /// <summary>Codex's first cancelled-write case: permission withdrawn between the
    /// decision and its run, then given back with no new filter report. The cancelled
    /// write no longer reads as on its way, so the narrowing is written.</summary>
    [Fact]
    public void A_narrowing_cancelled_at_its_run_is_written_when_filter_changes_are_allowed_again()
    {
        var c = OnTwentyAt3300();
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=0");
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=1");
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
    }

    /// <summary>Codex's second case: the radio reports a lawful 2,900 of its own after
    /// the decision and before its run. The cancelled write owns nothing, so leaving
    /// later does not write the old 3,300 over that choice.</summary>
    [Fact]
    public void A_cancelled_narrowing_owns_nothing_so_leaving_does_not_write_over_a_newer_choice()
    {
        var c = OnTwentyAt3300();
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, x => x.Contains("filter_high=3300", StringComparison.Ordinal));
    }

    /// <summary>The radio confirms the hold's write with its own lo/hi report, as the
    /// 8600 does (the bench's worker-thread pair). That report, after the write went
    /// out, is the hold's own write landing, and leaving still puts back 3,300.</summary>
    [Fact]
    public void The_radios_own_report_of_a_sent_write_keeps_the_record()
    {
        var c = OnTwentyAt3300();
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            var m = System.Text.RegularExpressions.Regex.Match(command, @"^transmit set filter_low=(\d+) filter_high=(\d+)$");
            if (m.Success) c.F.Vendor.Status("transmit lo=" + m.Groups[1].Value + " hi=" + m.Groups[2].Value);
            c.Respond(command);
        };
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        To(c, 14.2);
        c.F.Rig.EvaluateTransmitHolds("test: off 60 m", null);
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
    }

    [Fact]
    public void One_pass_reads_the_transmit_slice_once()
    {
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(IntegrationPassTree.Root, "Radios", "FlexBase.FilterHold.cs"));
        int start = src.IndexOf("private FilterHoldReading FilterHoldReadingNow(", StringComparison.Ordinal);
        int end = src.IndexOf("private static (TransmitFilterWindow? Window, bool NoRoom) FilterWindowAt(", StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        Assert.DoesNotContain("DesignatedTransmitSlice(", src[start..end], StringComparison.Ordinal);
        string hold = System.IO.File.ReadAllText(System.IO.Path.Combine(IntegrationPassTree.Root, "Radios", "FlexBase.PowerHold.cs"));
        Assert.Contains("txSlice = DesignatedTransmitSlice(); transmit = TransmitSliceSignalOf(txSlice);", hold, StringComparison.Ordinal);
        Assert.Contains("FilterHoldReadingNow(license, transmit, txSlice, filterRaised)", hold, StringComparison.Ordinal);
    }

    // ---- a filter change is claimed only when the radio takes it (repair round 2, item 8) ----

    private static void RadioRefuses(RadioCase c, string prefix)
    {
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith(prefix, StringComparison.Ordinal))
                c.F.Vendor.Reply(c.F.Vendor.LastSequence, 0x50000016, "refused");
            else answer!(command);
        };
    }

    private RadioCase OnTwentyAt3300()
    {
        var c = Rig();
        To(c, 14.2);
        c.F.Vendor.Status("transmit lo=100 hi=3300");
        Drain(c);
        _said.Clear();
        c.F.Vendor.Transport.Written.Clear();
        return c;
    }

    /// <summary>Codex's check: the transport refused the filter write on a channel
    /// arrival and the app still said "narrowed". Now nothing is claimed: the
    /// filter reads what the radio has, and the refusal is said.</summary>
    [Fact]
    public void A_transmit_filter_write_the_radio_refuses_is_never_said_as_narrowed()
    {
        var c = OnTwentyAt3300();
        RadioRefuses(c, "transmit set filter_");
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        Drain(c);
        Assert.Contains("transmit set filter_low=100 filter_high=2900", c.F.Vendor.Transport.Commands);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        Assert.DoesNotContain(_said, s => s.Contains("narrowed", StringComparison.Ordinal));
        Assert.Single(_said, s => s.Contains("Transmit filter not changed", StringComparison.Ordinal));
        // Not sent again from the same reading on a quiet evaluation...
        c.F.Rig.EvaluateTransmitHolds("test: nothing new", null);
        Drain(c);
        Assert.Single(c.F.Vendor.Transport.Commands, x => x.StartsWith("transmit set filter_", StringComparison.Ordinal));
        // ...and asked again when the radio's permission for filter changes moves.
        c.F.Vendor.Transport.CommandWritten = c.Respond;
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=1");
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Single(_said, s => s.Contains("narrowed", StringComparison.Ordinal));
    }

    /// <summary>Repair round 3, item 4, for the filter: a repeat of
    /// <c>tx_filter_changes_allowed=1</c> does not ask a refused write again; a
    /// change to allowed does.</summary>
    [Fact]
    public void A_refused_filter_write_is_not_asked_again_on_every_repeat_of_changes_allowed()
    {
        var c = OnTwentyAt3300();
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=1");   // the connection's first word
        Drain(c);
        RadioRefuses(c, "transmit set filter_");
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        Drain(c);
        int Sent() => c.F.Vendor.Transport.Commands.Count(x => x.StartsWith("transmit set filter_", StringComparison.Ordinal));
        Assert.Equal(1, Sent());
        for (int i = 0; i < 3; i++) c.F.Vendor.Status("transmit tx_filter_changes_allowed=1");
        Drain(c);
        Assert.Equal(1, Sent());
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=0");
        c.F.Vendor.Status("transmit tx_filter_changes_allowed=1");
        Drain(c);
        Assert.Equal(2, Sent());
    }

    [Fact]
    public void A_filter_write_the_radio_never_answers_is_never_said_as_narrowed()
    {
        var c = OnTwentyAt3300();
        c.F.Rig.RestoreWriteWait = TimeSpan.FromMilliseconds(50);
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (!command.StartsWith("transmit set filter_", StringComparison.Ordinal)) answer!(command);
        };
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        Drain(c);
        Assert.Empty(_said);                    // nothing claimed while the radio has not answered
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (_said.Count == 0 && DateTime.UtcNow < deadline) System.Threading.Thread.Sleep(10);
        Assert.Single(_said);
        // Only the reply is missing: never said as refused (repair round 3, item 7).
        Assert.Equal("Transmit filter may not have changed. The radio did not answer.", _said[0]);
        Assert.DoesNotContain("did not take", _said[0], StringComparison.Ordinal);
        Assert.DoesNotContain("narrowed", _said[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Control_a_filter_write_the_radio_accepts_is_one_reply_bearing_command_and_moves_the_filter()
    {
        var c = OnTwentyAt3300();
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        Drain(c);
        Assert.Equal(new[] { "transmit set filter_low=100 filter_high=2900" },
            c.F.Vendor.Transport.Commands.Where(x => x.StartsWith("transmit set filter_", StringComparison.Ordinal)));
        Assert.Equal((100, 2900), (c.F.Vendor.Radio.TXFilterLow, c.F.Vendor.Radio.TXFilterHigh));
        Assert.Single(_said, s => s.Contains("narrowed", StringComparison.Ordinal));
    }

    [Fact]
    public void A_receive_filter_write_the_radio_refuses_is_not_said_and_the_slice_keeps_its_filter()
    {
        var c = Rig();
        To(c, 14.2);
        c.Tx.UpdateFilter(0, 3500);
        Drain(c);
        _said.Clear();
        RadioRefuses(c, "filt ");
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: onto the channel", null);
        Drain(c);
        Assert.Equal((0, 3500), (c.Tx.FilterLow, c.Tx.FilterHigh));
        Assert.DoesNotContain(_said, s => s.Contains("eceive filter narrowed", StringComparison.Ordinal)
                                       || s.Contains("filters narrowed", StringComparison.Ordinal));
        Assert.Contains(_said, s => s.Contains("eceive filter not changed", StringComparison.Ordinal)
                                 || s.Contains("filters not changed", StringComparison.Ordinal));
    }

    [Fact]
    public void Noels_test_a_3200_hertz_filter_moved_onto_a_channel_is_narrowed_to_100_to_2900()
    {
        var c = Rig();
        To(c, 14.2);
        c.F.Vendor.Status("transmit lo=100 hi=3300");
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: tuned to the channel", null);
        Drain(c);
        Assert.Equal(100, c.F.Vendor.Radio.TXFilterLow);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Single(_said);
    }

    [Fact]
    public void A_write_of_ours_does_not_reach_the_hold_and_an_unmarked_one_does()
    {
        var c = Rig();
        To(c, 5.3305);
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();
        // Another client widens it: lowered again.
        c.F.Vendor.Status("transmit hi=3300");
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        Assert.Contains(c.F.Vendor.Transport.Commands, x => x.Contains("filter_high=2900", StringComparison.Ordinal)
                                                          || x.Contains("hi=2900", StringComparison.Ordinal));
    }

    [Fact]
    public void The_holds_own_writes_are_not_counted_as_another_client_widening_the_filter()
    {
        // Narrowing 50 to 3,300 moves the high edge first, so the radio passes
        // through 50 to 2,900, still outside: that report is the hold's own and
        // must not count toward the write-war guard. Two widenings by another
        // client inside the guard's window are not a war.
        var c = Rig();
        To(c, 5.3305);
        c.F.Vendor.Status("transmit lo=100 hi=2900");
        Drain(c);
        for (int i = 0; i < 2; i++)
        {
            _now += 500;
            int before = _said.Count;
            c.F.Vendor.Status("transmit lo=50 hi=3300");
            Drain(c);
            Assert.Equal(before + 1, _said.Count);   // two edges, one change, one sentence
            Assert.Equal(100, c.F.Vendor.Radio.TXFilterLow);
            Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        }
        Assert.DoesNotContain(_said, s => s.Contains("keeps widening", StringComparison.Ordinal));
    }

    [Fact]
    public void Turning_the_box_off_puts_the_filter_back()
    {
        var c = Rig();
        To(c, 14.2);
        c.F.Vendor.Status("transmit lo=100 hi=3300");
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: tuned to the channel", null);
        Drain(c);
        Assert.Equal(2900, c.F.Vendor.Radio.TXFilterHigh);
        _license.EnforceTxRules = false;
        c.F.Rig.ReevaluateTransmitHolds("test: box off");
        _now += HoldSlot<(int, int)>.SettleMs;
        c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain(c);
        Assert.Equal(3300, c.F.Vendor.Radio.TXFilterHigh);
    }

    [Fact]
    public void In_lower_sideband_in_the_segment_the_receive_filter_is_narrowed_on_its_own_side()
    {
        var c = Rig();
        To(c, 14.2, "LSB");
        c.Tx.UpdateFilter(-3500, -200);
        To(c, 5.360, "LSB");
        c.F.Rig.EvaluateTransmitHolds("test: tuned into the segment", null);
        Drain(c);
        // 200 to 3,500 Hz below the carrier is 3,300 wide; the segment allows
        // 2,800, so the far edge comes in and the near edge stays.
        Assert.Equal(-3000, c.Tx.FilterLow);
        Assert.Equal(-200, c.Tx.FilterHigh);
    }

    [Fact]
    public void The_transmit_slices_receive_filter_is_narrowed_too()
    {
        var c = Rig();
        To(c, 14.2);
        c.Tx.UpdateFilter(0, 3500);
        To(c, 5.3305);
        c.F.Rig.EvaluateTransmitHolds("test: tuned to the channel", null);
        Drain(c);
        Assert.Equal(100, c.Tx.FilterLow);
        Assert.Equal(2900, c.Tx.FilterHigh);
    }
}
