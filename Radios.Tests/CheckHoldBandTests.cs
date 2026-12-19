using System;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;
using Radios.Tests.StationConnect;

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
    public void A_status_resolves_no_tune_and_a_removal_ends_only_the_radios_word()
    {
        // Repair round twelve (Codex's fifteenth recheck, blocking 2): a status
        // is the radio's last word and nothing else. Round eleven let one at a
        // tune's exact frequency resolve it, though it may predate the tune.
        // Repair round sixteen: the slice's removal ends the radio's word on
        // it, never a tune of ours still in flight, which the radio may run on
        // a slice created at the index next. Until then the removal dropped both.
        using var c = NewCase(out _);
        var connection = c.F.Vendor.Radio.CurrentCommandConnection;
        TransmitSliceTunesUnanswered(c);
        Assert.NotEqual(0, FlexBase.SendReplyCommandNoticed(c.F.Vendor.Radio, (_, _, _) => { }, "slice tune 1 7.100000", "a raw test road"));
        Assert.NotEqual(0, FlexBase.SendReplyCommandNoticed(c.F.Vendor.Radio, (_, _, _) => { }, "slice tune 1 21.200000", "a raw test road"));
        c.F.Vendor.Status("slice 1 RF_frequency=21.200000");               // at our second tune
        var tunes = SliceTuneEvidence.On(connection).Of(1);
        Assert.Equal(21.2, tunes.LastWord);
        Assert.Equal(new[] { 7.1, 21.2 }, tunes.Unresolved.Select(w => w.Mhz).ToArray());   // both may still be in flight
        Assert.Empty(SliceTuneEvidence.On(new object()).Of(1).Unresolved);  // another connection has none
        c.F.Vendor.Status("slice 1 in_use=0");
        Assert.Equal(new[] { 7.1, 21.2 }, SliceTuneEvidence.On(connection).Of(1).Unresolved.Select(w => w.Mhz).ToArray());
        Assert.Null(SliceTuneEvidence.On(connection).Of(1).LastWord);
    }

    // ── Repair round twelve, Step 2: a tune is resolved only by its own outcome ──

    /// <summary>
    /// The raw 7.100 tune of the transmit slice, its reply withheld; an older
    /// 7.100 status, then an older 14.200 one; then the tune's own acceptance.
    /// </summary>
    private static void AnOlderMatchingFrequencyThenTheReply(RadioCase c)
    {
        TransmitSliceTunesUnanswered(c);
        int seq = FlexBase.SendReplyCommandNoticed(c.F.Vendor.Radio, (_, _, _) => { }, "slice tune 1 7.100000", "a raw test road");
        Assert.NotEqual(0, seq);
        Assert.Equal(1, Sent(c, "slice tune 1 7.100000"));                 // positive control: it went out once
        c.F.Vendor.Status("slice 1 RF_frequency=7.100000");                // older, matching
        c.F.Vendor.Status("slice 1 RF_frequency=14.200000");               // older still in flight
        c.F.Vendor.ReplyOk(seq);                                           // the tune's own acceptance
        Assert.Equal(14.2, c.Tx.Freq);                                     // FlexLib's cache: the last status
    }

    /// <summary>
    /// Codex's fifteenth recheck, blocking 2, probe
    /// <c>Round15_older_matching_frequency_does_not_discard_inflight_tune</c>:
    /// round eleven dropped the tune's token on the first status, kept 14.200
    /// from the second, and ignored the reply, so a held tune to 14.250 was
    /// admitted though the radio was on 40 m: a band crossing that recalls power.
    /// </summary>
    [Fact]
    public void Round15_older_matching_frequency_does_not_discard_inflight_tune()
    {
        using var c = NewCase(out _);
        AnOlderMatchingFrequencyThenTheReply(c);
        using (new Held(c))
        {
            c.F.Rig.RXFrequency = 14_250_000;
            Assert.Equal(false, c.F.Rig.TuneAdmittedHere);
            Drain(c);
            Assert.Equal(0, SentStarting(c, "slice tune 1 14.250000"));
        }
    }

    /// <summary>
    /// The same probe during an actual key hold
    /// (<c>Round15_lost_tune_evidence_can_cross_the_band_during_an_actual_key_hold</c>):
    /// the check's own key written once and reported, the hold standing.
    /// </summary>
    [Fact]
    public void Round15_lost_tune_evidence_can_cross_the_band_during_an_actual_key_hold()
    {
        using var c = NewCase(out _);
        AnOlderMatchingFrequencyThenTheReply(c);
        var held = new Held(c);
        try
        {
            using (c.F.Rig.KeyBoundToPowerClaim(held.Claim)) c.F.Rig.Transmit = true;
            Drain(c);
            Assert.Equal(1, Sent(c, "xmit 1"));                            // positive control: the check keyed
            c.F.Vendor.Status("interlock state=TRANSMITTING source=SW tx_client_handle=0x" + RigOnVendorRadio.OurHandle.ToString("X8"));
            Assert.True(c.F.Rig.CheckHoldsTransmitter);
            c.F.Rig.RXFrequency = 14_250_000;
            Drain(c);
            Assert.Equal(0, Sent(c, "slice tune 1 14.250000"));
        }
        finally
        {
            c.F.Rig.Transmit = false;
            Drain(c);
            held.Dispose();
        }
    }

    [Fact]
    public void Control_a_tunes_own_reply_resolves_it_after_an_older_status_and_a_later_tune_in_its_band_goes()
    {
        using var c = NewCase(out _);
        TransmitSliceTunesUnanswered(c);
        int seq = FlexBase.SendReplyCommandNoticed(c.F.Vendor.Radio, (_, _, _) => { }, "slice tune 1 7.100000", "a raw test road");
        c.F.Vendor.Status("slice 1 RF_frequency=14.200000");               // older
        c.F.Vendor.ReplyOk(seq);
        var tunes = SliceTuneEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).Of(1);
        Assert.Empty(tunes.Unresolved);                                    // resolved by its own reply
        Assert.Equal(7.1, tunes.LastWord);
        Field(c.Tx, "_freq", 7.1);                                         // where a real radio's later status puts the cache
        using (new Held(c))
        {
            Assert.Null(CheckPowerClaim.CommandGoingOut(c.F.Vendor.Radio, "slice tune 1 7.150000", "a band test"));
            Assert.NotNull(CheckPowerClaim.CommandGoingOut(c.F.Vendor.Radio, "slice tune 1 14.250000", "a band test"));
        }
    }

    /// <remarks>
    /// Repair round thirteen: the "failed" case used the fake's writer failure
    /// (<c>FailEveryWriteOf</c>), which is now uncertain and kept (see
    /// <see cref="A_tune_whose_writer_failed_is_kept_until_its_reply_or_a_new_connection"/>);
    /// it now refuses before the writer (<c>RefuseBeforeWriterOf</c>), the
    /// "never written" this control names.
    /// </remarks>
    [Theory]
    [InlineData("refused")]
    [InlineData("failed")]
    public void Control_a_tune_refused_by_the_radio_or_never_written_leaves_no_evidence(string how)
    {
        using var c = NewCase(out _);
        TransmitSliceTunesUnanswered(c);
        if (how == "failed") c.F.Vendor.Transport.RefuseBeforeWriterOf = "slice tune 1 7.1";
        int seq;
        try { seq = FlexBase.SendReplyCommandNoticed(c.F.Vendor.Radio, (_, _, _) => { }, "slice tune 1 7.100000", "a raw test road"); }
        finally { c.F.Vendor.Transport.RefuseBeforeWriterOf = null; }
        if (how == "refused") c.F.Vendor.Reply(seq, 0x50000015, "");
        else Assert.Equal(0, Sent(c, "slice tune 1 7.100000"));            // positive control: no byte of it went
        var tunes = SliceTuneEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).Of(1);
        Assert.Empty(tunes.Unresolved);
        Assert.Null(tunes.LastWord);
        using (new Held(c))
            Assert.Null(CheckPowerClaim.CommandGoingOut(c.F.Vendor.Radio, "slice tune 1 14.250000", "a band test"));
    }

    /// <summary>
    /// Repair round thirteen, Step 3: a tune whose writer was called and then
    /// failed may have reached the radio. Its evidence is kept: unresolved, so
    /// a held tune of the transmit slice to 14.250 is refused, until its own
    /// reply (here an acceptance, the radio at 7.1) or a new connection.
    /// Round twelve withdrew it, and 14.250 went.
    /// </summary>
    [Theory]
    [InlineData("bytes went", "reply")]
    [InlineData("nothing went", "new connection")]
    public void A_tune_whose_writer_failed_is_kept_until_its_reply_or_a_new_connection(string wire, string ends)
    {
        using var c = NewCase(out _);
        TransmitSliceTunesUnanswered(c);
        if (wire == "bytes went") c.F.Vendor.Transport.FailAfterBytesOf = "slice tune 1 7.1";
        else c.F.Vendor.Transport.FailEveryWriteOf = "slice tune 1 7.1";
        try { FlexBase.SendReplyCommandNoticed(c.F.Vendor.Radio, (_, _, _) => { }, "slice tune 1 7.100000", "a raw test road"); }
        finally { c.F.Vendor.Transport.FailAfterBytesOf = null; c.F.Vendor.Transport.FailEveryWriteOf = null; }
        Assert.Equal(wire == "bytes went" ? 1 : 0, Sent(c, "slice tune 1 7.100000"));   // positive control
        Assert.Single(SliceTuneEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).Of(1).Unresolved);
        using (new Held(c))
            Assert.NotNull(CheckPowerClaim.CommandGoingOut(c.F.Vendor.Radio, "slice tune 1 14.250000", "a band test"));
        if (ends == "reply") c.F.Vendor.ReplyOk(c.F.Vendor.LastSequence);
        else c.F.Vendor.Transport.Reconnect();
        var tunes = SliceTuneEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).Of(1);
        Assert.Empty(tunes.Unresolved);
        Assert.Equal(ends == "reply" ? 7.1 : (double?)null, tunes.LastWord);
    }

    /// <summary>
    /// A memory recall whose writer failed is uncertain too: the band stays
    /// unknown (it may have run), and its later acceptance and a report after
    /// it settle the slice as for any recall. Refused before its writer, it is
    /// dropped at once.
    /// </summary>
    [Theory]
    [InlineData("writer failed")]
    [InlineData("refused before its writer")]
    public void A_recall_whose_writer_failed_keeps_the_band_unknown_and_one_refused_before_it_is_dropped(string how)
    {
        using var c = NewCase(out _);
        if (how == "writer failed") c.F.Vendor.Transport.FailAfterBytesOf = "memory apply 3";
        else c.F.Vendor.Transport.RefuseBeforeWriterOf = "memory apply 3";
        try { FlexBase.SendReplyCommandRecorded(c.F.Vendor.Radio, (_, _, _) => { }, "memory apply 3", "a raw test road"); }
        finally { c.F.Vendor.Transport.FailAfterBytesOf = null; c.F.Vendor.Transport.RefuseBeforeWriterOf = null; }
        var connection = c.F.Vendor.Radio.CurrentCommandConnection;
        if (how != "writer failed")
        {
            Assert.Equal(0, Sent(c, "memory apply 3"));
            Assert.False(SliceTuneEvidence.On(connection).BandUnknown(1));
            return;
        }
        Assert.Equal(1, Sent(c, "memory apply 3"));
        Assert.True(SliceTuneEvidence.On(connection).BandUnknown(1));
        c.F.Vendor.ReplyOk(c.F.Vendor.LastSequence);
        c.F.Vendor.Status("slice 1 RF_frequency=14.300000");
        Assert.False(SliceTuneEvidence.On(connection).BandUnknown(1));
    }

    [Fact]
    public void The_band_gates_notice_reads_a_slice_tune_with_the_evidences_own_parser()
    {
        // Repair round twelve: one reading of "slice tune N F", so the evidence
        // records exactly the tunes the gate judges. A line either side refuses
        // the other is the drift this pins.
        using var c = NewCase(out _);
        foreach (string command in new[] { "slice tune 1 7.1", "SLICE TUNE 1 7.100000", "  slice  tune 1 7.100000 autopan=0", "slice tune 1 7,1", "slice tune x 7.1", "slice tune 1" })
        {
            bool parsed = SliceTuneEvidence.ParseTune(command, out _, out _);
            bool judged = CheckPowerClaim.PowerRoute.TransmitSliceTuneOn(c.F.Vendor.Radio, command) != null;
            Assert.Equal(parsed, judged);                                   // each 7.1 is off 20 m, so parsed means judged
        }
    }

    // ── Repair round twelve, Step 4: a memory recall's band is unknown until settled ──

    [Fact]
    public void A_memory_recall_before_a_claim_makes_a_held_tune_of_the_transmit_slice_refused()
    {
        // The recall names no slice and no frequency: it may have moved the
        // transmit slice to any band, and nothing has said where.
        using var c = NewCase(out _);
        c.F.Rig.RecallMemory(new Memory(c.F.Vendor.Radio, 3));              // no hold: it goes, and is accepted
        Drain(c);
        Assert.Equal(1, Sent(c, "memory apply 3"));                         // positive control
        Assert.True(SliceTuneEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).BandUnknown(1));
        using (new Held(c))
        {
            c.F.Rig.RXFrequency = 14_250_000;
            Assert.Equal(false, c.F.Rig.TuneAdmittedHere);
            Drain(c);
            Assert.Equal(0, SentStarting(c, "slice tune 1 14.250000"));
            Assert.NotNull(CheckPowerClaim.CommandGoingOut(c.F.Vendor.Radio, "slice tune 1 14.250000", "a band test"));
        }
    }

    // ── Repair round thirteen, Step 2: a recall is settled only by evidence after its reply ──

    /// <summary>
    /// The radio takes every <c>memory apply</c> and answers none; every other
    /// command is answered as before. Returns a reader of the last recall's
    /// sequence number.
    /// </summary>
    private static Func<int> RecallsWithheld(RadioCase c)
    {
        int seq = 0;
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (SliceTuneEvidence.ParseRecall(command, out _)) { seq = c.F.Vendor.LastSequence; return; }
            answer?.Invoke(command);
        };
        return () => seq;
    }

    /// <summary>
    /// Codex's sixteenth recheck, blocking 2, probe
    /// <c>Round16_an_unrelated_frequency_after_recall_write_is_not_its_answer</c>:
    /// <c>memory apply 3</c> written, its reply held; an earlier 14.200 report,
    /// sent by the radio before it ran the recall, is parsed after the write
    /// returned; then the recall's acceptance. Round twelve took that report as
    /// the recall's answer, so under a real check key a tune to 14.250 went out
    /// on a band the recall may have left.
    /// </summary>
    [Fact]
    public void Round16_an_unrelated_frequency_after_recall_write_is_not_its_answer()
    {
        using var c = NewCase(out _);
        var recall = RecallsWithheld(c);
        c.F.Rig.RecallMemory(new Memory(c.F.Vendor.Radio, 3));
        Drain(c);
        Assert.Equal(1, Sent(c, "memory apply 3"));                         // positive control: written once
        Assert.True(SliceTuneEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).BandUnknown(1));
        c.F.Vendor.Status("slice 1 RF_frequency=14.200000");               // earlier, parsed after the write returned
        c.F.Vendor.ReplyOk(recall());                                      // then the recall's acceptance
        var held = new Held(c);
        try
        {
            using (c.F.Rig.KeyBoundToPowerClaim(held.Claim)) c.F.Rig.Transmit = true;
            Drain(c);
            Assert.Equal(1, Sent(c, "xmit 1"));                            // positive control: the check keyed
            c.F.Vendor.Status("interlock state=TRANSMITTING source=SW tx_client_handle=0x" + RigOnVendorRadio.OurHandle.ToString("X8"));
            Assert.True(c.F.Rig.CheckHoldsTransmitter);
            c.F.Rig.RXFrequency = 14_250_000;
            Drain(c);
            Assert.Equal(0, Sent(c, "slice tune 1 14.250000"));
        }
        finally
        {
            c.F.Rig.Transmit = false;
            Drain(c);
            held.Dispose();
        }
    }

    /// <summary>
    /// Control: the recall's acceptance, THEN a frequency report for the slice:
    /// that report is newer than the recall (one ordered stream), so the slice's
    /// band is known and an in-band held tune goes. Slice 2, of which nothing
    /// was said, stays unknown.
    /// </summary>
    [Fact]
    public void Control_a_recall_accepted_and_then_reported_lets_an_in_band_tune_go()
    {
        using var c = NewCase(out _);
        var recall = RecallsWithheld(c);
        c.F.Rig.RecallMemory(new Memory(c.F.Vendor.Radio, 3));
        Drain(c);
        c.F.Vendor.ReplyOk(recall());
        Assert.True(SliceTuneEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).BandUnknown(1));   // the yes alone settles nothing
        c.F.Vendor.Status("slice 1 RF_frequency=14.300000");
        Assert.False(SliceTuneEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).BandUnknown(1));
        Assert.True(SliceTuneEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).BandUnknown(2));   // nothing said of slice 2
        using (new Held(c))
        {
            c.F.Rig.RXFrequency = 14_250_000;
            Assert.Equal(true, c.F.Rig.TuneAdmittedHere);
            Drain(c);
            Assert.Equal(1, SentStarting(c, "slice tune 1 14.250000"));
        }
    }

    /// <summary>
    /// A report before the recall's reply settles nothing, even in the order
    /// the 8600 capture of 2026-11-24 shows (the recall's own status inside its
    /// write, then its reply): nothing says the report is the recall's. Round
    /// twelve's <c>Control_a_recall_settled_by_its_status_and_its_reply_lets_an_in_band_tune_go</c>
    /// took this order as settled; it is rewritten here. The band stays
    /// unknown, so a held tune is refused, until the operator's next tune
    /// outside the check is settled by its reply; then an in-band held tune goes.
    /// </summary>
    [Fact]
    public void A_report_before_the_recalls_reply_leaves_the_band_unknown_until_a_settled_tune_of_ours()
    {
        using var c = NewCase(out _);
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (!command.StartsWith("memory apply ", StringComparison.Ordinal)) { answer?.Invoke(command); return; }
            int seq = c.F.Vendor.LastSequence;
            c.F.Vendor.Status("slice 1 RF_frequency=14.300000");           // the 8600's order: status, then reply
            c.F.Vendor.ReplyOk(seq);
        };
        c.F.Rig.RecallMemory(new Memory(c.F.Vendor.Radio, 3));
        Drain(c);
        Assert.Equal(1, Sent(c, "memory apply 3"));
        Assert.True(SliceTuneEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).BandUnknown(1));
        using (new Held(c))
        {
            c.F.Rig.RXFrequency = 14_250_000;
            Assert.Equal(false, c.F.Rig.TuneAdmittedHere);
            Drain(c);
            Assert.Equal(0, SentStarting(c, "slice tune 1 14.250000"));
        }
        c.F.Rig.RXFrequency = 14_310_000;                                  // outside a check: goes, and its reply settles it
        Assert.Equal(true, c.F.Rig.TuneAdmittedHere);
        Drain(c);
        Assert.Equal(1, SentStarting(c, "slice tune 1 14.310000"));
        Assert.False(SliceTuneEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).BandUnknown(1));
        using (new Held(c))
        {
            c.F.Rig.RXFrequency = 14_250_000;
            Assert.Equal(true, c.F.Rig.TuneAdmittedHere);
            Drain(c);
            Assert.Equal(1, SentStarting(c, "slice tune 1 14.250000"));
        }
    }

    /// <summary>
    /// The hold's classifier and the evidence read <c>memory apply</c> with one
    /// parser (repair round thirteen): a line one takes as a recall the other
    /// takes as one, a malformed one included. Round twelve's classifier wanted
    /// a single space and the evidence a number, so "memory  apply 3" was
    /// recorded but not classified and "memory apply x" classified but not recorded.
    /// </summary>
    [Fact]
    public void The_hold_and_the_evidence_read_a_memory_recall_with_one_parser()
    {
        foreach (string command in new[] { "memory apply 3", "MEMORY Apply 3", "  memory  apply 3", "memory apply 3 extra",
                     "memory apply x", "memory apply", "memory list", "memoryapply 3", "memory applied 3", "memory" })
        {
            bool recall = SliceTuneEvidence.ParseRecall(command, out _);
            bool classified = CheckPowerClaim.PowerRoute.Classify(command) == CheckPowerClaim.PowerRoute.MemoryRecall;
            Assert.True(recall == classified, command);
        }
        Assert.True(SliceTuneEvidence.ParseRecall("memory apply x", out int unreadable));
        Assert.Equal(-1, unreadable);                                       // a recall whose memory is not known
        Assert.True(SliceTuneEvidence.ParseRecall("memory  apply 7", out int seven));
        Assert.Equal(7, seven);
    }

    /// <summary>A malformed recall that is written still makes the band unknown, and its refusal drops it.</summary>
    [Fact]
    public void A_malformed_recall_written_makes_the_band_unknown_and_its_refusal_drops_it()
    {
        using var c = NewCase(out _);
        var recall = RecallsWithheld(c);
        Assert.NotEqual(0, FlexBase.SendReplyCommandRecorded(c.F.Vendor.Radio, (_, _, _) => { }, "memory  apply x", "a raw test road"));
        Assert.True(SliceTuneEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).BandUnknown(1));
        c.F.Vendor.Reply(recall(), 0x50000015, "");
        Assert.False(SliceTuneEvidence.On(c.F.Vendor.Radio.CurrentCommandConnection).BandUnknown(1));
    }

    [Fact]
    public void A_recall_is_settled_by_a_later_tune_of_ours_its_refusal_or_a_new_connection_and_never_by_an_older_status()
    {
        using var c = NewCase(out _);
        var radio = c.F.Vendor.Radio;
        var answer = c.F.Vendor.Transport.CommandWritten;
        int recallSeq = 0;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith("memory apply ", StringComparison.Ordinal)) { recallSeq = c.F.Vendor.LastSequence; return; }
            answer?.Invoke(command);
        };
        // An older status, arriving before the recall was written, settles nothing.
        c.F.Vendor.Status("slice 1 RF_frequency=14.200000");
        c.F.Rig.RecallMemory(new Memory(radio, 3));
        Drain(c);
        c.F.Vendor.ReplyOk(recallSeq);
        Assert.True(SliceTuneEvidence.On(radio.CurrentCommandConnection).BandUnknown(1));
        // A tune of ours recorded after the recall was written, accepted: the radio ran the recall first.
        Assert.NotEqual(0, FlexBase.SendReplyCommandNoticed(radio, (_, _, _) => { }, "slice tune 1 14.300000", "a raw test road"));
        Assert.False(SliceTuneEvidence.On(radio.CurrentCommandConnection).BandUnknown(1));
        // A refused recall moved nothing.
        c.F.Rig.RecallMemory(new Memory(radio, 4));
        Drain(c);
        c.F.Vendor.Reply(recallSeq, 0x50000015, "");
        Assert.False(SliceTuneEvidence.On(radio.CurrentCommandConnection).BandUnknown(1));
        // An accepted one never settled is left behind with its connection.
        c.F.Rig.RecallMemory(new Memory(radio, 5));
        Drain(c);
        c.F.Vendor.ReplyOk(recallSeq);
        Assert.True(SliceTuneEvidence.On(radio.CurrentCommandConnection).BandUnknown(1));
        c.F.Vendor.Transport.Reconnect();
        Assert.False(SliceTuneEvidence.On(radio.CurrentCommandConnection).BandUnknown(1));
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
