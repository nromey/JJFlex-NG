using System;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// While an Audio Check holds the transmitter, no app path moves the transmit
/// slice to another band (#1444, repair round nine, Codex's twelfth recheck,
/// blocking 4): a memory recall is refused by any route, and a tune of the
/// transmit slice that leaves its band is refused at its ask and as it is sent.
/// Tuning within the band, and tuning any other slice, still goes.
/// </summary>
/// <remarks>
/// On the in-memory 8600 (<see cref="RadioCase"/>): slice 1, the transmit
/// slice, on 14.200 MHz; slice 2, a receive slice, on 7.100 MHz. A real check
/// power claim holds the transmitter; the queue is drained by hand. Nothing
/// keys a radio.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class CheckHoldBandTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private readonly RadioConfigStaticsScope _scope = new(nameof(CheckHoldBandTests));
    public void Dispose() => _scope.Dispose();

    private static void Drain(RadioCase c)
    {
        while (c.F.Rig.q.Count > 0) c.F.Rig.RunQueuedItem(c.F.Rig.q.Dequeue());
    }

    private static int Sent(RadioCase c, string command) => c.F.Vendor.Transport.Commands.Count(x => x == command);

    private static int SentStarting(RadioCase c, string prefix) =>
        c.F.Vendor.Transport.Commands.Count(x => x.StartsWith(prefix, StringComparison.Ordinal));

    private sealed class Held : IDisposable
    {
        internal readonly CheckPowerClaim Claim;
        internal Held(RadioCase c)
        {
            Claim = new CheckPowerClaim(c.F.Rig, c.F.Vendor.Radio, c.F.Vendor.Radio.CurrentCommandConnection, "band test");
            Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());           // positive control: the hold stands
        }
        public void Dispose() => Claim.Close();
    }

    private static RadioCase NewCase(out Slice receive)
    {
        var c = new RadioCase();
        receive = c.Add(2, 7.1);
        Field(receive, "_lock", false);
        Field(c.Tx, "_lock", false);
        Assert.True(c.Tx.IsTransmitSlice);
        Assert.False(receive.IsTransmitSlice);
        return c;
    }

    private static void Field(object o, string name, object value)
    {
        for (var t = o.GetType(); t != null; t = t.BaseType)
            if (t.GetField(name, Any) is { } f) { f.SetValue(o, value); return; }
        throw new MissingFieldException(o.GetType().Name, name);
    }

    // ── Memory recall ───────────────────────────────────────────────────────

    [Fact]
    public void Codexs_memory_recall_is_refused_while_the_check_holds_the_transmitter()
    {
        using var c = NewCase(out _);
        using (new Held(c))
        {
            c.F.Rig.RecallMemory(new Memory(c.F.Vendor.Radio, 3));
            Drain(c);
            Assert.Equal(0, SentStarting(c, "memory apply"));
        }
        c.F.Rig.RecallMemory(new Memory(c.F.Vendor.Radio, 3));             // control: after the hold it goes
        Drain(c);
        Assert.Equal(1, Sent(c, "memory apply 3"));
    }

    [Fact]
    public void A_raw_memory_apply_through_the_noticed_send_is_not_sent_while_the_check_holds()
    {
        using var c = NewCase(out _);
        using (new Held(c))
        {
            Assert.Equal(0, FlexBase.SendReplyCommandNoticed(c.F.Vendor.Radio, (_, _, _) => { }, "memory apply 4", "a band test"));
            Assert.NotNull(CheckPowerClaim.CommandGoingOut(c.F.Vendor.Radio, "memory apply 4", "a band test"));
        }
        Assert.Equal(0, SentStarting(c, "memory apply"));
        Assert.Equal(CheckPowerClaim.PowerRoute.MemoryRecall, CheckPowerClaim.PowerRoute.Classify("memory apply 4"));
    }

    // ── The transmit slice's tune ───────────────────────────────────────────

    [Fact]
    public void A_tune_of_the_transmit_slice_out_of_its_band_is_refused_at_its_ask_while_the_check_holds()
    {
        using var c = NewCase(out _);
        using (new Held(c))
        {
            c.F.Rig.RXFrequency = 7_100_000;                                // 20 m to 40 m
            Assert.Equal(false, c.F.Rig.TuneAdmittedHere);
            Assert.Equal(FlexBase.TuneRefusal.CheckHoldsTransmitter, c.F.Rig.TuneRefusedBecause);
            Drain(c);
            Assert.Equal(0, SentStarting(c, "slice tune 1 "));
        }
    }

    [Fact]
    public void A_tune_of_the_transmit_slice_asked_before_the_hold_is_not_sent_out_of_its_band_once_it_holds()
    {
        using var c = NewCase(out _);
        c.F.Rig.RXFrequency = 21_200_000;                                   // asked with no hold: admitted
        Assert.Equal(true, c.F.Rig.TuneAdmittedHere);
        using (new Held(c))
        {
            Drain(c);                                                       // sent as the hold stands
            Assert.Equal(0, SentStarting(c, "slice tune 1 "));
        }
    }

    [Fact]
    public void A_tune_of_the_transmit_slice_within_its_band_goes_while_the_check_holds()
    {
        using var c = NewCase(out _);
        using (new Held(c))
        {
            c.F.Rig.RXFrequency = 14_250_000;
            Assert.Equal(true, c.F.Rig.TuneAdmittedHere);
            Drain(c);
            Assert.Equal(1, SentStarting(c, "slice tune 1 14.250000"));
        }
    }

    [Fact]
    public void A_receive_slice_tuned_to_another_band_goes_while_the_check_holds()
    {
        using var c = NewCase(out var receive);
        Field(c.F.Rig, "_RXVFO", 1);                                        // the receive slice is the one tuned
        using (new Held(c))
        {
            c.F.Rig.RXFrequency = 3_700_000;                                // 40 m to 80 m, not the transmit slice
            Assert.Equal(true, c.F.Rig.TuneAdmittedHere);
            Drain(c);
            Assert.Equal(1, SentStarting(c, "slice tune 2 3.700000"));
            Assert.Null(CheckPowerClaim.CommandGoingOut(c.F.Vendor.Radio, "slice tune 2 28.400000", "a band test"));
        }
        Field(c.F.Rig, "_RXVFO", 0);
    }

    [Fact]
    public void Control_with_no_check_the_transmit_slice_tunes_to_another_band()
    {
        using var c = NewCase(out _);
        c.F.Rig.RXFrequency = 7_100_000;
        Assert.Equal(true, c.F.Rig.TuneAdmittedHere);
        Drain(c);
        Assert.Equal(1, SentStarting(c, "slice tune 1 7.100000"));
    }

    // ── Repair round ten, Step 3: a tune of ours still unanswered counts ──

    /// <summary>The transmit slice tuned to <paramref name="hz"/> with no hold, written, its reply withheld.</summary>
    private static void TunedAndUnanswered(RadioCase c, ulong hz)
    {
        string mhz = (hz / 1_000_000.0).ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith("slice tune 1 " + mhz, StringComparison.Ordinal)) return;   // no reply, no status
            answer?.Invoke(command);
        };
        c.F.Rig.RXFrequency = hz;
        Assert.Equal(true, c.F.Rig.TuneAdmittedHere);
        Drain(c);
        Assert.Equal(1, SentStarting(c, "slice tune 1 " + mhz));            // positive control: written
        Assert.Equal(14.2, c.Tx.Freq);                                      // and FlexLib's cache has not moved
    }

    [Fact]
    public void Codexs_cross_band_tune_still_unanswered_when_the_hold_opens_makes_a_later_tune_back_a_crossing()
    {
        // Codex's thirteenth recheck, blocking 3: 14.200 to 7.100 written, no
        // reply yet; the radio may already be on 40 m, so 14.250 may cross back.
        using var c = NewCase(out _);
        TunedAndUnanswered(c, 7_100_000);
        using (new Held(c))
        {
            c.F.Rig.RXFrequency = 14_250_000;
            Assert.Equal(false, c.F.Rig.TuneAdmittedHere);
            Assert.Equal(FlexBase.TuneRefusal.CheckHoldsTransmitter, c.F.Rig.TuneRefusedBecause);
            Drain(c);
            Assert.Equal(0, SentStarting(c, "slice tune 1 14.250000"));
            // And at the send, by the same decision.
            Assert.NotNull(CheckPowerClaim.CommandGoingOut(c.F.Vendor.Radio, "slice tune 1 14.250000", "a band test"));
        }
    }

    [Fact]
    public void Control_a_tune_still_unanswered_within_the_band_leaves_a_later_tune_in_that_band_free()
    {
        using var c = NewCase(out _);
        TunedAndUnanswered(c, 14_300_000);
        using (new Held(c))
        {
            c.F.Rig.RXFrequency = 14_250_000;
            Assert.Equal(true, c.F.Rig.TuneAdmittedHere);
            Drain(c);
            Assert.Equal(1, SentStarting(c, "slice tune 1 14.250000"));
        }
    }

    [Fact]
    public void Control_a_receive_slice_with_a_cross_band_tune_unanswered_is_still_never_refused()
    {
        using var c = NewCase(out var receive);
        Field(c.F.Rig, "_RXVFO", 1);
        c.F.Rig.RXFrequency = 3_700_000;                                    // 40 m to 80 m, written, unanswered
        Drain(c);
        Assert.Equal(1, SentStarting(c, "slice tune 2 3.700000"));
        using (new Held(c))
        {
            c.F.Rig.RXFrequency = 7_150_000;                                // and back again
            Assert.Equal(true, c.F.Rig.TuneAdmittedHere);
            Drain(c);
            Assert.Equal(1, SentStarting(c, "slice tune 2 7.150000"));
        }
        Field(c.F.Rig, "_RXVFO", 0);
    }

    // ── Repair round eleven, Step 2: the tune evidence lives until the radio resolves it ──

    /// <summary>The radio takes every <c>slice tune 1</c> and answers none (no reply, no status).</summary>
    private static void TransmitSliceTunesUnanswered(RadioCase c)
    {
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith("slice tune 1 ", StringComparison.Ordinal)) return;
            answer?.Invoke(command);
        };
    }

    /// <summary>Under a check's hold: a tune of the transmit slice back to 14.250 is refused at its ask and at its send.</summary>
    private static void AssertTheTuneBackIsRefused(RadioCase c)
    {
        using (new Held(c))
        {
            c.F.Rig.RXFrequency = 14_250_000;
            Assert.Equal(false, c.F.Rig.TuneAdmittedHere);
            Drain(c);
            Assert.Equal(0, SentStarting(c, "slice tune 1 14.250000"));
            Assert.NotNull(CheckPowerClaim.CommandGoingOut(c.F.Vendor.Radio, "slice tune 1 14.250000", "a band test"));
        }
    }

    [Fact]
    public void Codexs_cross_band_tune_unanswered_past_the_readers_window_still_counts()
    {
        // Codex's fourteenth recheck, blocking 2, probe one: round ten forgot a
        // written, unanswered tune once the echo guard's clock passed its bound,
        // though nothing said the radio was not on 40 m.
        using var c = NewCase(out _);
        long now = 1_000_000;
        var guards = (System.Runtime.CompilerServices.ConditionalWeakTable<Slice, FrequencyEchoGuard>)
            typeof(FlexBase).GetField("_freqEcho", Any)!.GetValue(c.F.Rig)!;
        guards.AddOrUpdate(c.Tx, new FrequencyEchoGuard("slice A", () => now));
        TunedAndUnanswered(c, 7_100_000);
        now += 60_000;                                                      // a minute: past every window the guard keeps
        Assert.Equal(FrequencyEchoGuard.State.Idle, guards.TryGetValue(c.Tx, out var g) ? g.Now : default);   // the reader gave up
        AssertTheTuneBackIsRefused(c);
    }

    [Fact]
    public void Codexs_cross_band_tune_queued_behind_64_more_still_counts_once_written()
    {
        // Probe two: round ten kept only the newest 64 asked-but-unwritten
        // requests, so the first of 65, written later, was never counted.
        using var c = NewCase(out _);
        TransmitSliceTunesUnanswered(c);
        c.F.Rig.RXFrequency = 7_100_000;
        Assert.Equal(true, c.F.Rig.TuneAdmittedHere);
        for (int i = 1; i <= 64; i++) c.F.Rig.RXFrequency = 14_200_000 + (ulong)i * 100;   // back to 20 m, 64 times
        Drain(c);
        Assert.Equal(1, SentStarting(c, "slice tune 1 7.100000"));          // positive control: written
        Assert.Equal(64, SentStarting(c, "slice tune 1 14.2"));
        Assert.Equal(14.2, c.Tx.Freq);
        // None answered: the radio may have run only the first, and be on 40 m.
        AssertTheTuneBackIsRefusedOnlyBy(c, 7_100_000);
    }

    /// <summary>
    /// 14.200 MHz is in FlexLib's cache; the evidence of another band is
    /// <paramref name="hz"/>, unresolved. A tune to 14.250 must still be
    /// refused under the hold.
    /// </summary>
    private static void AssertTheTuneBackIsRefusedOnlyBy(RadioCase c, ulong hz)
    {
        var tunes = SliceTuneEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).Of(c.Tx.Index);
        Assert.Contains(tunes.Unresolved, w => (ulong)Math.Round(w.Mhz * 1_000_000) == hz);
        AssertTheTuneBackIsRefused(c);
    }

    [Fact]
    public void Codexs_raw_slice_tune_past_the_guard_still_counts()
    {
        // Probe three: a raw "slice tune" through the noticed send never reached
        // round ten's echo guard, so it was never a band the slice may be on.
        using var c = NewCase(out _);
        TransmitSliceTunesUnanswered(c);
        Assert.NotEqual(0, FlexBase.SendReplyCommandNoticed(c.F.Vendor.Radio, (_, _, _) => { }, "slice tune 1 7.100000", "a raw test road"));
        Assert.Equal(14.2, c.Tx.Freq);                                      // FlexLib's cache never moved
        AssertTheTuneBackIsRefused(c);
    }

    [Fact]
    public void Control_a_reply_resolves_the_tune_and_a_later_tune_within_its_new_band_goes()
    {
        using var c = NewCase(out _);
        c.F.Rig.RXFrequency = 7_100_000;                                    // answered by the radio
        Drain(c);
        Assert.Equal(7.1, c.Tx.Freq);                                       // positive control: the reply put it in the cache
        Assert.Empty(SliceTuneEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).Of(c.Tx.Index).Unresolved);
        using (new Held(c))
        {
            c.F.Rig.RXFrequency = 7_150_000;
            Assert.Equal(true, c.F.Rig.TuneAdmittedHere);
            Drain(c);
            Assert.Equal(1, SentStarting(c, "slice tune 1 7.150000"));
            c.F.Rig.RXFrequency = 14_250_000;                               // and back to 20 m is a crossing
            Assert.Equal(false, c.F.Rig.TuneAdmittedHere);
        }
    }

    [Fact]
    public void Control_a_receive_slice_with_a_raw_cross_band_tune_unanswered_is_still_never_refused()
    {
        using var c = NewCase(out _);
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith("slice tune 2 ", StringComparison.Ordinal)) return;
            answer?.Invoke(command);
        };
        Assert.NotEqual(0, FlexBase.SendReplyCommandNoticed(c.F.Vendor.Radio, (_, _, _) => { }, "slice tune 2 3.700000", "a raw test road"));
        using (new Held(c))
            Assert.Null(CheckPowerClaim.CommandGoingOut(c.F.Vendor.Radio, "slice tune 2 7.150000", "a band test"));
    }

    [Fact]
    public void A_tune_is_resolved_with_the_frequency_that_resolved_it_in_one_snapshot()
    {
        using var c = NewCase(out _);
        var connection = c.F.Vendor.Radio.CurrentCommandConnection;
        long t = SliceTuneEvidence.Writing(connection, 5, 7.1, "a test road");
        SliceTuneEvidence.WriteReturned(connection, 5, t);
        var before = SliceTuneEvidence.On(connection);
        SliceTuneEvidence.Answered(connection, 5, t, accepted: true, "");
        var after = SliceTuneEvidence.On(connection);
        Assert.Single(before.Of(5).Unresolved);                             // the snapshot taken before is unchanged
        Assert.Null(before.Of(5).LastWord);
        Assert.Empty(after.Of(5).Unresolved);                               // and the one after has both, never neither
        Assert.Equal(7.1, after.Of(5).LastWord);
    }

    [Fact]
    public void A_settled_reply_resolves_the_tunes_written_before_it_and_never_one_written_beside_it()
    {
        using var c = NewCase(out _);
        var connection = c.F.Vendor.Radio.CurrentCommandConnection;
        SliceTuneEvidence.TypedWritten(connection, 5, 3.7, "a typed test road");     // on the wire first
        long beside = SliceTuneEvidence.Writing(connection, 5, 21.2, "a concurrent test road");   // its write not yet returned
        long later = SliceTuneEvidence.Writing(connection, 5, 7.1, "a test road");
        SliceTuneEvidence.WriteReturned(connection, 5, later);
        SliceTuneEvidence.Answered(connection, 5, later, accepted: true, "");
        var tunes = SliceTuneEvidence.On(connection).Of(5);
        Assert.Equal(7.1, tunes.LastWord);
        Assert.Equal(new[] { beside }, tunes.Unresolved.Select(w => w.Token).ToArray());
        // A refusal naming the frequency kept settles too; one with no number drops only itself.
        SliceTuneEvidence.WriteReturned(connection, 5, beside);
        long refused = SliceTuneEvidence.Writing(connection, 5, 28.4, "a test road");
        SliceTuneEvidence.Answered(connection, 5, refused, accepted: false, "");
        Assert.Equal(new[] { beside }, SliceTuneEvidence.On(connection).Of(5).Unresolved.Select(w => w.Token).ToArray());
        long kept = SliceTuneEvidence.Writing(connection, 5, 28.4, "a test road");
        SliceTuneEvidence.Answered(connection, 5, kept, accepted: false, "7.100000");
        Assert.Empty(SliceTuneEvidence.On(connection).Of(5).Unresolved);
        Assert.Equal(7.1, SliceTuneEvidence.On(connection).Of(5).LastWord);
    }

    [Fact]
    public void A_status_resolves_only_a_tune_at_its_frequency_and_a_removal_or_new_connection_drops_it()
    {
        using var c = NewCase(out _);
        var connection = c.F.Vendor.Radio.CurrentCommandConnection;
        TransmitSliceTunesUnanswered(c);
        Assert.NotEqual(0, FlexBase.SendReplyCommandNoticed(c.F.Vendor.Radio, (_, _, _) => { }, "slice tune 1 7.100000", "a raw test road"));
        Assert.NotEqual(0, FlexBase.SendReplyCommandNoticed(c.F.Vendor.Radio, (_, _, _) => { }, "slice tune 1 21.200000", "a raw test road"));
        c.F.Vendor.Status("slice 1 RF_frequency=21.200000");               // the radio on our second tune
        var tunes = SliceTuneEvidence.On(connection).Of(1);
        Assert.Equal(21.2, tunes.LastWord);
        Assert.Equal(new[] { 7.1 }, tunes.Unresolved.Select(w => w.Mhz).ToArray());   // the other may predate it
        Assert.Empty(SliceTuneEvidence.On(new object()).Of(1).Unresolved);  // another connection has none
        c.F.Vendor.Status("slice 1 in_use=0");
        Assert.Empty(SliceTuneEvidence.On(connection).Of(1).Unresolved);
        Assert.Null(SliceTuneEvidence.On(connection).Of(1).LastWord);
    }

    [Theory]
    [InlineData("slice tune 1 7.100000", true)]
    [InlineData("slice tune 1 14.350000", false)]
    [InlineData("slice tune 1 14.350001 autopan=0", true)]      // past 20 m's top edge
    [InlineData("slice tune 2 28.400000", false)]               // not the transmit slice
    public void The_noticed_send_reads_a_slice_tune_against_the_transmit_slices_band(string command, bool another)
    {
        using var c = NewCase(out _);
        var change = CheckPowerClaim.PowerRoute.TransmitSliceTuneOn(c.F.Vendor.Radio, command);
        Assert.Equal(another, change == CheckPowerClaim.PowerRoute.TransmitSliceToAnotherBand);
        if (!another) Assert.Null(change);
        using (new Held(c))
            Assert.Equal(another, CheckPowerClaim.CommandGoingOut(c.F.Vendor.Radio, command, "a band test") != null);
    }
}
