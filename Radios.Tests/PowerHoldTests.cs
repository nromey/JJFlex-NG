#nullable enable
using System.Linq;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// The power hold's state machine (the transmit power caps design, section 4.3,
/// and the brief's transmit-path requirements), driven with readings, no radio.
/// </summary>
public sealed class PowerHoldTests
{
    private static readonly PowerCeiling Segment = new(PowerCeilingReason.SixtyMeterSegment, 9, 9);
    private static readonly PowerCeiling Channel = new(PowerCeilingReason.SixtyMeterChannel, 100, 100);
    private static readonly PowerCeiling ChannelAt50 = new(PowerCeilingReason.SixtyMeterChannel, 50, 50);
    private static readonly PowerCeiling DummyLoad = new(PowerCeilingReason.DummyLoad, 0, 0);
    private static readonly PowerCeiling DummyLoadFloor = new(PowerCeilingReason.DummyLoad, 1, 1, AtFloor: true);

    private long _now = 1_000;

    private PowerHoldReading R(PowerCeiling ceiling, int? rf, int? tune = 5, bool known = true, bool allowed = true,
        HeldPower? raised = null) =>
        new() { Ceiling = ceiling, PlaceKnown = known, Rf = rf, Tune = tune, ChangesAllowed = allowed, NowMs = _now, Raised = raised };

    // ---- lowering ----

    [Fact]
    public void An_unmarked_report_above_the_cap_is_lowered_and_said()
    {
        var hold = new PowerHold();
        var d = hold.Evaluate(R(Segment, 100, raised: HeldPower.Transmit));
        Assert.Equal(9, d.WriteRf);
        Assert.Null(d.WriteTune);   // tune 5 is under the cap
        Assert.Equal(PowerHoldSay.Lowered, d.Say);
    }

    [Fact]
    public void Power_already_under_the_cap_is_left_alone_and_nothing_is_said()
    {
        var hold = new PowerHold();
        var d = hold.Evaluate(R(Segment, 9));
        Assert.Null(d.WriteRf);
        Assert.Equal(PowerHoldSay.None, d.Say);
        Assert.False(hold.Holding);
    }

    [Fact]
    public void Tune_power_is_held_at_the_cap_too_and_one_sentence_covers_both()
    {
        var hold = new PowerHold();
        var d = hold.Evaluate(R(Segment, 100, tune: 10));
        Assert.Equal(9, d.WriteRf);
        Assert.Equal(9, d.WriteTune);
        Assert.Equal(PowerHoldSay.Lowered, d.Say);
    }

    [Fact]
    public void The_displaced_value_is_recorded_once_per_stay()
    {
        var hold = new PowerHold();
        hold.Evaluate(R(Segment, 50));
        Assert.Equal(50, hold.Slot(HeldPower.Transmit).Displaced);
        _now += 30_000;   // long after: not band memory
        hold.Evaluate(R(Segment, 80, raised: HeldPower.Transmit));   // a raise from elsewhere
        Assert.Equal(50, hold.Slot(HeldPower.Transmit).Displaced);
    }

    [Fact]
    public void A_second_evaluation_before_the_write_lands_neither_writes_nor_says_it_again()
    {
        var hold = new PowerHold();
        Assert.Equal(PowerHoldSay.Lowered, hold.Evaluate(R(Segment, 100)).Say);
        // A slice change re-evaluates while the radio still reports 100.
        var again = hold.Evaluate(R(Segment, 100));
        Assert.Null(again.WriteRf);
        Assert.Equal(PowerHoldSay.None, again.Say);
        // The radio itself reporting 100 again is a raise: written again.
        Assert.Equal(9, hold.Evaluate(R(Segment, 100, raised: HeldPower.Transmit)).WriteRf);
    }

    [Fact]
    public void A_placeholder_power_is_never_acted_on()
    {
        var hold = new PowerHold();
        var d = hold.Evaluate(R(Segment, null, tune: null));
        Assert.Null(d.WriteRf);
        Assert.Null(d.WriteTune);
        Assert.False(hold.Holding);
    }

    // ---- the place not known ----

    [Fact]
    public void With_the_transmit_slice_unknown_nothing_is_lowered_and_nothing_put_back()
    {
        var hold = new PowerHold();
        // Not known: no lowering, though power is far above any cap.
        Assert.Null(hold.Evaluate(R(Segment, 100, known: false)).WriteRf);
        // Known: lowered, and a stay begins.
        Assert.Equal(9, hold.Evaluate(R(Segment, 100)).WriteRf);
        // The slice becomes unreadable (designation change, TXFrequency 0): the
        // stay is left alone, never put back.
        _now += 10_000;
        var d = hold.Evaluate(R(PowerCeiling.None, 9, known: false));
        Assert.Null(d.WriteRf);
        Assert.True(hold.Holding);
        _now += 10_000;
        d = hold.Evaluate(R(PowerCeiling.None, 9, known: false));
        Assert.Null(d.WriteRf);
        Assert.True(hold.Holding);
    }

    // ---- putting back ----

    [Fact]
    public void Leaving_puts_back_only_after_the_settle_and_only_what_is_still_ours()
    {
        var hold = new PowerHold();
        hold.Evaluate(R(Segment, 50));
        _now += 5_000;
        var leaving = hold.Evaluate(R(PowerCeiling.None, 9));
        Assert.Null(leaving.WriteRf);
        Assert.Equal(_now + HoldSlot<int>.SettleMs, leaving.EvaluateAgainAtMs);
        _now += HoldSlot<int>.SettleMs;
        var back = hold.Evaluate(R(PowerCeiling.None, 9));
        Assert.Equal(50, back.WriteRf);
        Assert.Equal(PowerHoldSay.PutBack, back.Say);
        Assert.False(hold.Holding);
    }

    [Fact]
    public void Band_memory_after_the_frequency_wins_and_nothing_is_put_back()
    {
        var hold = new PowerHold();
        hold.Evaluate(R(Segment, 50));
        _now += 5_000;
        hold.Evaluate(R(PowerCeiling.None, 9));              // the frequency event first
        _now += 400;
        hold.Evaluate(R(PowerCeiling.None, 100, raised: HeldPower.Transmit));   // then the new band's stored power
        _now += HoldSlot<int>.SettleMs;
        var after = hold.Evaluate(R(PowerCeiling.None, 100));
        Assert.Null(after.WriteRf);
        Assert.Equal(PowerHoldSay.None, after.Say);
        Assert.False(hold.Holding);
    }

    [Fact]
    public void Band_memory_before_the_frequency_is_what_is_put_back()
    {
        var hold = new PowerHold();
        hold.Evaluate(R(Segment, 50));
        _now += 5_000;
        // The new band's stored power arrives while the slice still reads 60 m:
        // lowered, correctly for what the hold knows.
        var lowered = hold.Evaluate(R(Segment, 100, raised: HeldPower.Transmit));
        Assert.Equal(9, lowered.WriteRf);
        _now += 50;
        hold.Evaluate(R(PowerCeiling.None, 9));              // then the frequency
        _now += HoldSlot<int>.SettleMs;
        var back = hold.Evaluate(R(PowerCeiling.None, 9));
        Assert.Equal(100, back.WriteRf);                     // the new band's own power, not 50
    }

    [Fact]
    public void Band_memory_200_ms_after_the_write_is_kept_and_put_back_not_the_old_power()
    {
        // Codex's probe (repair round 1, item 3): the hold lowers 80 to 9; the
        // next band's 20 arrives 200 ms later, while the slice still reads 60 m,
        // inside the window where it is not said again. It used to be forgotten,
        // and 80 was put back into the next band.
        var hold = new PowerHold();
        Assert.Equal(9, hold.Evaluate(R(Segment, 80)).WriteRf);
        _now += 200;
        var rewrite = hold.Evaluate(R(Segment, 20, raised: HeldPower.Transmit));
        Assert.Equal(9, rewrite.WriteRf);
        Assert.Equal(PowerHoldSay.None, rewrite.Say);
        _now += 100;
        hold.Evaluate(R(PowerCeiling.None, 9));              // then the frequency
        _now += HoldSlot<int>.SettleMs;
        Assert.Equal(20, hold.Evaluate(R(PowerCeiling.None, 9)).WriteRf);
    }

    [Fact]
    public void The_filter_holds_coalescing_never_erases_an_early_power_override()
    {
        // Codex's numbers (repair round 1, item 11): the segment hold writes 9 over
        // 50; 80 arrives 100 ms later and is rewritten to 9; leave at 200 ms with
        // 9 still reported at the settle. 80 is put back, the power the radio's
        // band memory chose, never 50.
        var hold = new PowerHold();
        Assert.Equal(9, hold.Evaluate(R(Segment, 50)).WriteRf);
        _now += 100;
        Assert.Equal(9, hold.Evaluate(R(Segment, 80, raised: HeldPower.Transmit)).WriteRf);
        _now += 100;
        hold.Evaluate(R(PowerCeiling.None, 9));
        _now += HoldSlot<int>.SettleMs;
        Assert.Equal(80, hold.Evaluate(R(PowerCeiling.None, 9)).WriteRf);
    }

    [Fact]
    public void Band_memory_after_the_frequency_equal_to_the_cap_is_not_overwritten()
    {
        // Codex's other order: leave first, and the next band's memory reports 9,
        // the same value the hold wrote. Equal value is not the hold's own.
        var hold = new PowerHold();
        hold.Evaluate(R(Segment, 80));
        _now += 5_000;
        hold.Evaluate(R(PowerCeiling.None, 9));              // the frequency
        _now += 300;
        hold.Evaluate(R(PowerCeiling.None, 9, raised: HeldPower.Transmit));   // the next band's 9
        _now += HoldSlot<int>.SettleMs;
        var after = hold.Evaluate(R(PowerCeiling.None, 9));
        Assert.Null(after.WriteRf);
        Assert.Equal(PowerHoldSay.None, after.Say);
        Assert.False(hold.Slot(HeldPower.Transmit).Holding);
    }

    [Fact]
    public void Control_the_radios_echo_of_the_holds_own_write_after_leaving_still_puts_back()
    {
        // The positive control for the rule above: the radio echoing the hold's
        // own write a moment after it is not another owner's report.
        var hold = new PowerHold();
        hold.Evaluate(R(Segment, 80));
        _now += 50;
        hold.Evaluate(R(PowerCeiling.None, 9));              // left at once
        _now += 50;
        hold.Evaluate(R(PowerCeiling.None, 9, raised: HeldPower.Transmit));   // our 9, echoed
        _now += HoldSlot<int>.SettleMs;
        Assert.Equal(80, hold.Evaluate(R(PowerCeiling.None, 9)).WriteRf);
    }

    [Fact]
    public void Segment_to_channel_keeps_the_stay_and_puts_back_capped_by_the_channel()
    {
        var hold = new PowerHold();
        hold.Evaluate(R(Segment, 80));
        var onChannel = hold.Evaluate(R(ChannelAt50, 9));
        Assert.Equal(50, onChannel.WriteRf);                 // 80 capped by the channel's 50
        Assert.Equal(PowerHoldSay.PutBack, onChannel.Say);
        Assert.True(hold.Holding);                           // the stay goes on: 30 W still owed
        Assert.Equal(80, hold.Slot(HeldPower.Transmit).Displaced);
        var backToSegment = hold.Evaluate(R(Segment, 50));
        Assert.Equal(9, backToSegment.WriteRf);
        Assert.Equal(80, hold.Slot(HeldPower.Transmit).Displaced);   // still the first record
        var onFullChannel = hold.Evaluate(R(Channel, 9));
        Assert.Equal(80, onFullChannel.WriteRf);
        Assert.False(hold.Holding);
    }

    [Fact]
    public void A_higher_figure_saved_while_staying_in_the_segment_gives_nothing_back()
    {
        // B2 piece 8c: the hold took 80 down to 9; the operator saves 15 for the
        // segment and stays there. That is not a move, so 15 is not written.
        var hold = new PowerHold();
        Assert.Equal(9, hold.Evaluate(R(Segment, 80)).WriteRf);
        var saved = hold.Evaluate(R(new PowerCeiling(PowerCeilingReason.SixtyMeterSegment, 15, 15), 9));
        Assert.Null(saved.WriteRf);
        Assert.Equal(PowerHoldSay.None, saved.Say);
        Assert.Equal(80, hold.Slot(HeldPower.Transmit).Displaced);   // the record is kept for leaving
    }

    [Fact]
    public void A_lower_figure_saved_while_staying_in_the_segment_is_still_held()
    {
        var hold = new PowerHold();
        hold.Evaluate(R(Segment, 80));
        var saved = hold.Evaluate(R(new PowerCeiling(PowerCeilingReason.SixtyMeterSegment, 5, 5), 9));
        Assert.Equal(5, saved.WriteRf);
        Assert.Equal(PowerHoldSay.Lowered, saved.Say);
        Assert.Equal(80, hold.Slot(HeldPower.Transmit).Displaced);
    }

    [Fact]
    public void A_value_that_is_no_longer_ours_drops_the_record_silently()
    {
        var hold = new PowerHold();
        hold.Evaluate(R(Segment, 50));
        var d = hold.Evaluate(R(Segment, 5));               // something lowered it further
        Assert.Null(d.WriteRf);
        Assert.Equal(PowerHoldSay.None, d.Say);
        Assert.False(hold.Holding);
    }

    [Fact]
    public void Turning_the_box_off_puts_back_and_stops_the_hold()
    {
        var hold = new PowerHold();
        hold.Evaluate(R(Segment, 50));
        // The box off: the judge returns no ceiling at the same place.
        hold.Evaluate(R(PowerCeiling.None, 9));
        _now += HoldSlot<int>.SettleMs;
        Assert.Equal(50, hold.Evaluate(R(PowerCeiling.None, 9)).WriteRf);
        Assert.Null(hold.Evaluate(R(PowerCeiling.None, 100, raised: HeldPower.Transmit)).WriteRf);   // nothing held now
    }

    // ---- the radio's own refusal and the write war ----

    [Fact]
    public void Power_changes_not_allowed_writes_nothing_and_says_once()
    {
        var hold = new PowerHold();
        var first = hold.Evaluate(R(Segment, 100, allowed: false));
        Assert.Null(first.WriteRf);
        Assert.Equal(PowerHoldSay.CannotHold, first.Say);
        var second = hold.Evaluate(R(Segment, 100, allowed: false, raised: HeldPower.Transmit));
        Assert.Null(second.WriteRf);
        Assert.Equal(PowerHoldSay.None, second.Say);
        // Allowed again: the hold lowers.
        Assert.Equal(9, hold.Evaluate(R(Segment, 100)).WriteRf);
    }

    [Fact]
    public void The_write_war_guard_gives_up_for_the_stay_and_says_so_once()
    {
        var hold = new PowerHold();
        Assert.Equal(9, hold.Evaluate(R(Segment, 100)).WriteRf);
        PowerHoldDecision d = PowerHoldDecision.Nothing;
        int writes = 1;
        for (int i = 0; i < HoldSlot<int>.WarRaises; i++)
        {
            _now += 500;
            d = hold.Evaluate(R(Segment, 100, raised: HeldPower.Transmit));
            if (d.WriteRf.HasValue) writes++;
        }
        Assert.Equal(PowerHoldSay.GaveUp, d.Say);
        Assert.Equal(HoldSlot<int>.WarRaises, writes);   // the raise that trips the guard is not answered
        _now += 500;
        var after = hold.Evaluate(R(Segment, 100, raised: HeldPower.Transmit));
        Assert.Null(after.WriteRf);
        Assert.Equal(PowerHoldSay.None, after.Say);
    }

    [Fact]
    public void Raises_spread_wider_than_the_window_are_not_a_war()
    {
        var hold = new PowerHold();
        hold.Evaluate(R(Segment, 100));
        for (int i = 0; i < HoldSlot<int>.WarRaises + 2; i++)
        {
            _now += HoldSlot<int>.WarWindowMs;
            Assert.Equal(9, hold.Evaluate(R(Segment, 100, raised: HeldPower.Transmit)).WriteRf);
        }
    }

    // ---- Dummy Load mode ----

    [Fact]
    public void Dummy_load_mode_lowers_with_no_transmit_slice_and_records_nothing()
    {
        var hold = new PowerHold();
        var d = hold.Evaluate(R(DummyLoad, 100, tune: 10, known: false, raised: HeldPower.Transmit));
        Assert.Equal(0, d.WriteRf);
        Assert.Equal(0, d.WriteTune);
        Assert.Equal(PowerHoldSay.None, d.Say);   // its own sentence is the setter's caller's
        Assert.False(hold.Holding);
    }

    [Fact]
    public void Dummy_load_mode_survives_a_band_change()
    {
        var hold = new PowerHold();
        hold.Evaluate(R(DummyLoad, 0, tune: 0));
        // Band memory brings 100 W and 10 W in on the new band.
        var d = hold.Evaluate(R(DummyLoad, 100, tune: 10, raised: HeldPower.Transmit));
        Assert.Equal(0, d.WriteRf);
        Assert.Equal(0, d.WriteTune);
    }

    [Fact]
    public void Dummy_load_mode_holds_the_floor_on_a_floored_radio()
    {
        var hold = new PowerHold();
        Assert.Equal(1, hold.Evaluate(R(DummyLoadFloor, 100)).WriteRf);
        Assert.Null(hold.Evaluate(R(DummyLoadFloor, 0)).WriteRf);   // Test your microphone's 0 is under it
    }

    [Fact]
    public void Dummy_load_mode_never_gives_up_silently_and_says_the_real_power_once()
    {
        // Changed in repair round 1, item 2: this fed raises 200 ms apart and
        // counted every one, which pinned the double count of one status line
        // (RF and tune are two events a moment apart). Raises now coalesce as
        // the ordinary hold's do, so these are distinct changes 600 ms apart.
        var hold = new PowerHold();
        hold.Evaluate(R(DummyLoad, 100));   // the hold's own first write
        PowerHoldDecision d = PowerHoldDecision.Nothing;
        int said = 0;
        for (int i = 0; i < HoldSlot<int>.WarRaises + 3; i++)
        {
            _now += 600;
            d = hold.Evaluate(R(DummyLoad, 100, raised: HeldPower.Transmit));
            if (d.Say == PowerHoldSay.DummyLoadAt)
            {
                said++;
                Assert.Equal(100, d.ActualRf);
                Assert.Equal(5, d.ActualTune);
            }
        }
        Assert.Equal(1, said);
        // It keeps going: a write once the guard window has passed.
        _now += HoldSlot<int>.WarWindowMs;
        Assert.Equal(0, hold.Evaluate(R(DummyLoad, 100, raised: HeldPower.Transmit)).WriteRf);
    }

    [Fact]
    public void Dummy_load_mode_counts_one_status_carrying_both_powers_once()
    {
        var hold = new PowerHold();
        hold.Evaluate(R(DummyLoad, 100, tune: 10));   // the hold's own first write
        // Two band changes inside the guard's window, each one status line that
        // raises transmit and then tune power at the same moment.
        for (int band = 0; band < 2; band++)
        {
            _now += 3_000;
            var rf = hold.Evaluate(R(DummyLoad, 100, tune: 10, raised: HeldPower.Transmit));
            var tune = hold.Evaluate(R(DummyLoad, 100, tune: 10, raised: HeldPower.Tune));
            Assert.Equal(0, rf.WriteRf);
            Assert.Equal(0, rf.WriteTune);
            Assert.NotEqual(PowerHoldSay.DummyLoadAt, rf.Say);
            Assert.NotEqual(PowerHoldSay.DummyLoadAt, tune.Say);
        }
    }

    [Fact]
    public void Dummy_load_mode_spaced_out_by_the_guard_asks_to_be_evaluated_again_and_then_writes()
    {
        // Codex's probe: once throttled, the last high report wrote nothing and
        // scheduled nothing, so the power could sit above the ceiling for good.
        var hold = new PowerHold();
        hold.Evaluate(R(DummyLoad, 100, tune: 0));
        long lastWrite = _now;
        PowerHoldDecision d = PowerHoldDecision.Nothing;
        for (int i = 0; i < HoldSlot<int>.WarRaises; i++)
        {
            _now += 600;
            d = hold.Evaluate(R(DummyLoad, 100, tune: 0, raised: HeldPower.Transmit));
            if (d.WriteRf.HasValue) lastWrite = _now;
        }
        Assert.Null(d.WriteRf);                                   // the guard spaces the writes out
        Assert.Equal(lastWrite + HoldSlot<int>.WarWindowMs, d.EvaluateAgainAtMs);
        // The evaluation it asked for, with no new report, writes.
        _now = d.EvaluateAgainAtMs!.Value;
        Assert.Equal(0, hold.Evaluate(R(DummyLoad, 100, tune: 0)).WriteRf);
    }

    [Fact]
    public void Dummy_load_mode_warning_names_each_power_and_leaves_an_unreported_one_unknown()
    {
        var hold = new PowerHold();
        var d = hold.Evaluate(R(DummyLoad, null, tune: 10, allowed: false));
        Assert.Equal(PowerHoldSay.DummyLoadAt, d.Say);
        string sentence = TransmitHoldSentences.ForPower(d, PowerScale.For("FLEX-8600", null))!;
        Assert.Contains("Transmit power is not known yet.", sentence, System.StringComparison.Ordinal);
        Assert.Contains("Tune power is at 10 watts.", sentence, System.StringComparison.Ordinal);
        Assert.DoesNotContain("zero", sentence, System.StringComparison.Ordinal);
    }

    [Fact]
    public void Dummy_load_mode_turned_on_again_starts_a_fresh_episode()
    {
        var hold = new PowerHold();
        Assert.Equal(PowerHoldSay.DummyLoadAt, hold.Evaluate(R(DummyLoad, 40, allowed: false)).Say);
        Assert.Equal(PowerHoldSay.None, hold.Evaluate(R(DummyLoad, 40, allowed: false)).Say);
        // Off and on again with no other evaluation between: the warning is owed again.
        hold.DummyLoadEngaged();
        Assert.Equal(PowerHoldSay.DummyLoadAt, hold.Evaluate(R(DummyLoad, 40, allowed: false)).Say);
    }

    [Fact]
    public void Dummy_load_mode_with_power_changes_not_allowed_says_the_real_power_once_and_writes_nothing()
    {
        var hold = new PowerHold();
        var d = hold.Evaluate(R(DummyLoad, 40, allowed: false));
        Assert.Null(d.WriteRf);
        Assert.Equal(PowerHoldSay.DummyLoadAt, d.Say);
        Assert.Equal(40, d.ActualRf);
        Assert.Equal(PowerHoldSay.None, hold.Evaluate(R(DummyLoad, 40, allowed: false)).Say);
    }

    [Fact]
    public void Dummy_load_mode_leaves_a_60_metre_stay_alone()
    {
        var hold = new PowerHold();
        hold.Evaluate(R(Segment, 50));
        hold.Evaluate(R(DummyLoad, 9));
        Assert.Equal(50, hold.Slot(HeldPower.Transmit).Displaced);
    }

    [Fact]
    public void A_disconnect_drops_every_record()
    {
        var hold = new PowerHold();
        hold.Evaluate(R(Segment, 50));
        hold.Drop();
        Assert.False(hold.Holding);
    }

    // ---- repair round 2, item 4: Dummy Load mode's retry and warning ----

    [Fact]
    public void Dummy_load_mode_keeps_its_wakeup_while_a_write_of_its_own_is_in_flight()
    {
        // Codex's pure probe: a retry due with a transmit write in flight returned
        // neither a write nor a new time, so a write that never landed left the
        // power high with nothing to evaluate again.
        var hold = new PowerHold();
        var d = hold.Evaluate(R(DummyLoad, 100, tune: 0) with { RfWriteInFlight = true });
        Assert.Null(d.WriteRf);
        Assert.Equal(_now + HoldSlot<int>.WarCoalesceMs, d.EvaluateAgainAtMs);
    }

    [Fact]
    public void Control_with_no_write_in_flight_dummy_load_mode_writes_at_once()
    {
        var hold = new PowerHold();
        Assert.Equal(0, hold.Evaluate(R(DummyLoad, 100, tune: 0)).WriteRf);
    }

    [Fact]
    public void A_failed_dummy_load_write_is_warned_once_and_retried_when_the_guard_allows()
    {
        var hold = new PowerHold();
        Assert.Equal(0, hold.Evaluate(R(DummyLoad, 100, tune: 0)).WriteRf);
        hold.DummyLoadWriteFailed(HeldPower.Transmit, _now);
        var d = hold.Evaluate(R(DummyLoad, 100, tune: 0));
        Assert.Equal(PowerHoldSay.DummyLoadAt, d.Say);                     // the warning, once
        Assert.Null(d.WriteRf);                                             // spaced out
        Assert.Equal(_now + HoldSlot<int>.WarWindowMs, d.EvaluateAgainAtMs); // and a recovery asked for
        hold.DummyLoadWriteFailed(HeldPower.Transmit, _now);                // a second failure
        Assert.Equal(PowerHoldSay.None, hold.Evaluate(R(DummyLoad, 100, tune: 0)).Say);
        _now += HoldSlot<int>.WarWindowMs;
        Assert.Equal(0, hold.Evaluate(R(DummyLoad, 100, tune: 0)).WriteRf);  // the retry
    }
}
