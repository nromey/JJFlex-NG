#nullable enable
using System;
using System.Linq;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// Junk box batch 34 lane B, repair round 10, repair 4 (#1418; ruled by Noel
/// 2026-12-17, night question J1, "agreed"): Tune on 60 m is refused only when its
/// carrier would fall outside every channel and the segment; otherwise Tune stays
/// exempt from the transmit rules, as ruled 2026-11-18.
/// </summary>
/// <remarks>
/// <para>Where the radio puts the Tune carrier in each mode is not established, so
/// the carrier is taken to be anywhere it could be: at the dial, or anywhere in the
/// transmitted signal (<see cref="SixtyMeterChannels.TuneCarrierOutside"/>). Refused
/// only when all of that is outside.</para>
/// <para>The channel windows are each centre plus and minus 1.4 kHz: channel 1 is
/// 5330.6 to 5333.4 kHz, channel 2 5346.6 to 5349.4. The segment is 5351.5 to
/// 5366.5.</para>
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class TuneSixtyMeterRuleTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(TuneSixtyMeterRuleTests));
    private readonly CallsignCheckScope _checkOff = new(on: false);
    private readonly LicenseConfig _license = new() { Country = "US", EnforceTxRules = true, TxLockout = false };

    public void Dispose()
    {
        _checkOff.Dispose();
        _scope.Dispose();
    }

    private static bool Outside(double mhz, string mode, int low = 0, int high = 0) =>
        SixtyMeterChannels.TuneCarrierOutside("US", (ulong)Math.Round(mhz * 1_000_000d), mode, low, high);

    // ------------------------------------------------------------ the pure rule

    [Fact]
    public void Tune_at_channel_1s_centre_with_a_narrow_filter_is_inside_channel_1_and_admitted()
    {
        Assert.False(Outside(5.3320, "USB", 250, 1400));   // J1's case: 5.3320 is channel 1's centre
        Assert.False(Outside(5.3305, "USB", 100, 2900));   // the lawful USB dial
        Assert.False(Outside(5.3320, "CW"));
        Assert.False(Outside(5.3570, "USB", 100, 2900));   // the segment
        Assert.False(Outside(5.3515, "LSB", 100, 2900));   // reaches into nothing, but its dial is on the segment's edge
    }

    [Fact]
    public void Tune_whose_carrier_would_fall_outside_every_channel_and_the_segment_is_refused()
    {
        Assert.True(Outside(5.3100, "USB", 100, 2900));    // below channel 1
        Assert.True(Outside(5.3420, "USB", 100, 2900));    // between channel 1 and channel 2: 5342.0 to 5344.9
        Assert.True(Outside(5.3400, "CW"));
        Assert.True(Outside(5.4200, "LSB", 100, 2900));    // above channel 4
        Assert.True(Outside(5.3420, "USB"));               // the default filter when none is reported
    }

    [Fact]
    public void A_carrier_that_could_reach_a_channel_or_the_segment_is_let_through()
    {
        // USB at 5.3440 kHz with a 2,900 Hz filter: 5344.0 to 5346.9 reaches channel 2's
        // window at 5346.6, so the carrier could be on channel 2.
        Assert.False(Outside(5.3440, "USB", 100, 2900));
        Assert.True(Outside(5.3440, "USB", 100, 1500));    // control: narrower, it reaches nothing
        // LSB just above channel 2: 5347.1 to 5350.0 is on channel 2's window.
        Assert.False(Outside(5.3500, "LSB", 100, 2900));
    }

    [Fact]
    public void Tune_on_another_band_or_in_a_country_with_no_60_meter_table_is_untouched()
    {
        Assert.False(Outside(14.200, "USB", 100, 2900));
        Assert.False(Outside(7.100, "CW"));
        Assert.False(SixtyMeterChannels.TuneCarrierOutside("XX", 5_310_000, "USB", 100, 2900));
        Assert.False(SixtyMeterChannels.TuneCarrierOutside("US", 0, "USB", 100, 2900));
    }

    [Fact]
    public void The_judge_asks_only_with_the_60_meter_box_on_and_lets_through_a_carrier_any_judged_frequency_puts_inside()
    {
        var outside = new TransmitSliceReading(5_310_000, "USB", 100, 2800) { TxFilterLow = 100, TxFilterHigh = 2900 };
        Assert.Equal(SixtyMeterReason.TuneCarrierOutside, TransmitRules.JudgeTune(_license, outside).SixtyMeter);
        Assert.Equal(LockoutReason.None, TransmitRules.JudgeTune(_license, outside).Lockout);
        Assert.True(TransmitRules.JudgeTune(new LicenseConfig { Country = "US", EnforceTxRules = false }, outside).IsAllowed);
        Assert.True(TransmitRules.JudgeTune(null, outside).IsAllowed);
        Assert.True(TransmitRules.JudgeTune(_license, null).IsAllowed);
        Assert.True(TransmitRules.JudgeTune(_license, outside with { AlsoJudgeHz = 5_357_000 }).IsAllowed);
        // The lockout never refuses Tune: a Technician on 20 m phone is admitted.
        var tech = new LicenseConfig { LicenseClass = HamBands.Bands.Licenses.technition, Country = "US", TxLockout = true };
        Assert.True(TransmitRules.JudgeTune(tech, new TransmitSliceReading(14_200_000, "USB", 100, 2800)).IsAllowed);
        // Positive control: the same Technician's key is refused by the lockout there.
        Assert.False(TransmitRules.Judge(tech, new TransmitSliceReading(14_200_000, "USB", 100, 2800) { TxFilterLow = 100, TxFilterHigh = 2900 },
            0, 0, 0, true, out _, out _, out _).IsAllowed);
    }

    [Fact]
    public void The_refusal_says_what_refused_it_and_how_to_turn_it_off()
    {
        string sentence = new TransmitVerdict(LockoutReason.None, SixtyMeterReason.TuneCarrierOutside).RefusalSentence()!;
        Assert.Equal(Lexicon.Get("audio.ptt.blocked_sixty_meter_tune_outside"), sentence);
        Assert.StartsWith("The Tune carrier would fall outside the channels and segment", sentence, StringComparison.Ordinal);
        Assert.EndsWith("clear Enforce 60 and 30 meter transmit rules on the License tab in Settings.", sentence, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------ the radio's own routes

    private RadioCase TunedTo(double mhz, string mode)
    {
        var c = new RadioCase();
        c.F.Rig.Callouts.OperatorLicense = () => _license;
        StationConnect.VendorRadioFixture.SetFrequencyCache(c.Tx, mhz);
        Field(c.Tx, "_demodMode", mode);
        return c;
    }

    private static void RunQueue(RadioCase c)
    {
        while (c.F.Rig.q.Count > 0)
            if (c.F.Rig.q.Dequeue().Item is FlexBase.FunctionDel a) a();
    }

    private static int Sent(RadioCase c, string fragment) =>
        c.F.Vendor.Transport.Commands.Count(x => x.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    [Theory]
    [InlineData(5.3100, "USB", false)]
    [InlineData(5.3420, "CW", false)]
    [InlineData(5.3320, "USB", true)]
    [InlineData(5.3570, "USB", true)]
    [InlineData(14.2, "USB", true)]
    public void The_tune_setter_refuses_only_a_carrier_outside_every_channel_and_the_segment(double mhz, string mode, bool sent)
    {
        using var c = TunedTo(mhz, mode);
        int before = Sent(c, "tune");
        c.F.Rig.TxTune = true;
        RunQueue(c);
        Assert.Equal(sent, Sent(c, "tune") > before);
        // Tune off is never refused.
        c.F.Rig.TxTune = false;
        RunQueue(c);
    }

    [Fact]
    public void A_tune_carrier_raise_is_refused_before_it_is_recorded_and_says_why()
    {
        using var c = TunedTo(5.3100, "USB");
        var raised = typeof(TransmitKillSwitch).GetField("_carrierRaised",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        using (TransmitKillSwitch.Arm(c.F.Rig, "the transmitter check"))
        {
            Assert.False(TransmitKillSwitch.RaiseCarrier(c.F.Rig, TransmitKillSwitch.Carrier.Tune));
            Assert.Equal(Lexicon.Get("audio.ptt.blocked_sixty_meter_tune_outside"), TransmitKillSwitch.LastRaiseRefusal);
            Assert.False((bool)raised.GetValue(null)!);
            Assert.False(TransmitKillSwitch.HoldsTuneCarrier(c.F.Rig));
        }
        Assert.Equal(0, Sent(c, "tune"));
    }

    [Fact]
    public void Control_a_tune_carrier_raise_on_a_channel_goes_out()
    {
        using var c = TunedTo(5.3320, "USB");
        using (TransmitKillSwitch.Arm(c.F.Rig, "the transmitter check"))
        {
            Assert.True(TransmitKillSwitch.RaiseCarrier(c.F.Rig, TransmitKillSwitch.Carrier.Tune));
            Assert.Null(TransmitKillSwitch.LastRaiseRefusal);
            TransmitKillSwitch.DropCarrier(c.F.Rig, TransmitKillSwitch.Carrier.Tune);
        }
    }

    // ------------------------------------------------------------ the Fix tool's tune check

    /// <summary>The tune check as the Fix tool runs it: the real boundary over the real
    /// gate, with a locally declared dummy load, the countdown on and paced short, and a
    /// record of every cue.</summary>
    private sealed class TuneCheck
    {
        public readonly Radios.Fixer.FixerTransmitGate Gate = new();
        public bool Counted, SpokeNow, SpokeDone;
        public Action? DuringCount;

        public TuneCheck()
        {
            Gate.BeginRun("TX-R11");
            Gate.DeclareLoad("50 ohm dummy load on ANT1", Radios.Fixer.FixerLoadKind.DummyLoad);
        }

        public ChainChecks.TxTuneProbe.Result Run(RadioCase c) =>
            ChainChecks.FixerTransmitBoundary.ProbeTransmitter(
                Gate, () => c.F.Rig, Radios.Fixer.TransmitStageSet.TransmitterCheck,
                speakNow: () => SpokeNow = true,
                speakDone: () => SpokeDone = true,
                countdown: () => { Counted = true; DuringCount?.Invoke(); },
                stopRequested: () => false,
                countdownKeyUpAtMs: 25,
                countdownOn: () => true)!();
    }

    private static int TuneOnSent(RadioCase c) =>
        c.F.Vendor.Transport.Commands.Count(x => x.Contains("transmit tune 1", StringComparison.Ordinal));

    /// <summary>
    /// Repair round 11, repair 2 (Codex's rules re-check of round 10): with the transmit
    /// slice already settled between channels, the tune check refused only at its key,
    /// after its countdown (a promise of RF) had sounded, and its result dropped the
    /// reason, so it said only that the step was not run. Now it refuses before the
    /// count, with no cue, and its result is the rule's own sentence.
    /// </summary>
    [Fact]
    public void The_tune_check_refuses_a_60_meter_carrier_it_already_knows_is_outside_before_its_countdown_and_says_why()
    {
        using var c = TunedTo(5.3100, "USB");
        var check = new TuneCheck();
        ChainChecks.TxTuneProbe.Result r = check.Run(c);
        RunQueue(c);

        string sentence = Lexicon.Get("audio.ptt.blocked_sixty_meter_tune_outside");
        Assert.Equal(ChainChecks.TxTuneProbe.Verdict.NotRun, r.Verdict);
        Assert.Equal(ChainChecks.TxTuneProbe.SkipReason.RefusedByHost, r.Skipped);
        Assert.False(check.Counted, "the countdown sounded for a Tune the check already knew was refused");
        Assert.False(check.SpokeNow);
        Assert.False(check.SpokeDone);
        Assert.Equal(sentence, r.SkipDetail);
        Assert.Equal(sentence, ChainChecks.TxTuneProbe.Explain(r));
        Assert.Equal(0, check.Gate.TransmitCount);
        Assert.Equal(0, TuneOnSent(c));
    }

    /// <summary>
    /// The key's own check stays (a frequency can move during the count): admitted before
    /// the count at a channel, moved between channels during it, the raise refuses, and
    /// the stage's result now carries the sentence the raise refused with.
    /// </summary>
    [Fact]
    public void A_60_meter_refusal_that_appears_only_at_the_key_is_said_in_the_tune_checks_result()
    {
        using var c = TunedTo(5.3320, "USB");
        var check = new TuneCheck { DuringCount = () => StationConnect.VendorRadioFixture.SetFrequencyCache(c.Tx, 5.3100) };
        ChainChecks.TxTuneProbe.Result r = check.Run(c);
        RunQueue(c);

        string sentence = Lexicon.Get("audio.ptt.blocked_sixty_meter_tune_outside");
        Assert.True(check.Counted, "the check refused before the count at a channel, where Tune is admitted");
        Assert.Equal(ChainChecks.TxTuneProbe.Verdict.NotRun, r.Verdict);
        Assert.Equal(ChainChecks.TxTuneProbe.SkipReason.RefusedByHost, r.Skipped);
        Assert.Equal(sentence, r.SkipDetail);
        Assert.Equal(sentence, ChainChecks.TxTuneProbe.Explain(r));
        Assert.False(check.SpokeNow);
        Assert.False(check.SpokeDone);
        Assert.Equal(0, check.Gate.TransmitCount);
        Assert.Equal(0, TuneOnSent(c));
    }

    [Fact]
    public void With_the_60_meter_box_off_tune_outside_the_channels_goes_out_as_before()
    {
        _license.EnforceTxRules = false;
        using var c = TunedTo(5.3100, "USB");
        int before = Sent(c, "tune");
        c.F.Rig.TxTune = true;
        RunQueue(c);
        Assert.True(Sent(c, "tune") > before);
    }
}
