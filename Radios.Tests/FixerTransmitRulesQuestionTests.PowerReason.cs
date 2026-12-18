#nullable enable
using System;
using Radios.ChainChecks;
using Radios.Fixer;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// Repair round 7 of junk box batch 34 lane B, item 5 (a check, no behaviour
/// change): the Fix tool's transmit rules question when the refusal is one of the
/// power caps' reasons. Ruled by Noel 2026-12-11 10:02 (#1307's J3): the question
/// names the watts, the load and the real reason from the refusal, and a Yes into
/// a dummy load declared at the station runs the check once. These pin the words
/// the question is built from and what the audit records; they do not pin the
/// admission itself, which is J3's ruling.
/// </summary>
public sealed partial class FixerTransmitRulesQuestionTests
{
    // The one judge's merge (TransmitPowerBackstopTests holds it to one product caller,
    // FreqOutHandlers, by searching for its call; a method group keeps this file out).
    private static readonly Func<TransmitVerdict, TransmitVerdict, TransmitVerdict> MergedVerdict = TransmitPowerBackstop.Merge;

    private static TransmitVerdict SegmentPowerVerdict() =>
        new TransmitVerdict(LockoutReason.None, SixtyMeterReason.PowerAboveCap)
        {
            PowerCap = new PowerCeiling(PowerCeilingReason.SixtyMeterSegment, 9, 9),
            PowerScale = PowerScale.Standard,
        };

    [Fact]
    public void The_question_for_the_60_meter_power_reason_names_the_limit_the_place_and_the_power_setting()
    {
        _verdict = SegmentPowerVerdict();
        SetPower(80);
        FixerTransmitAudioBoundary.RulesQuestion q =
            Audio(Gate()).PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);

        Assert.True(q.Offer);
        Assert.Equal(_verdict.RefusalSentence(), q.Reason);
        Assert.Equal(
            "Transmit power is above 9 watts, the limit for the 60 meter segment. Lower your power. "
            + "To turn off this check, clear Enforce 60 and 30 meter transmit rules on the License tab in Settings. "
            + "This check would transmit into the dummy load you declared at the station (" + Load + "). "
            + "Transmit power is set to 80 watts. Run this check once?",
            q.Text);
    }

    [Fact]
    public void The_question_for_the_30_meter_and_class_power_reasons_names_each_limit_and_the_power_setting()
    {
        SetPower(250);
        _verdict = new TransmitVerdict(LockoutReason.None, SixtyMeterReason.PowerAboveThirtyMeterLimit)
        {
            PowerCap = new PowerCeiling(PowerCeilingReason.ThirtyMeter, 200, 100),
            PowerScale = PowerScale.Standard,
        };
        FixerTransmitAudioBoundary.RulesQuestion thirty =
            Audio(Gate()).PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);
        Assert.True(thirty.Offer);
        Assert.StartsWith("Transmit power is above ", thirty.Text, StringComparison.Ordinal);
        Assert.Contains("the limit on 30 meters", thirty.Text, StringComparison.Ordinal);
        Assert.Contains("Transmit power is set to 250 watts.", thirty.Text, StringComparison.Ordinal);

        _verdict = new TransmitVerdict(LockoutReason.PowerAboveClassLimit)
        {
            PowerCap = new PowerCeiling(PowerCeilingReason.ClassSegment, 200, 100),
            PowerScale = PowerScale.Standard,
        };
        FixerTransmitAudioBoundary.RulesQuestion klass =
            Audio(Gate()).PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);
        Assert.True(klass.Offer);
        Assert.Contains("the limit for your license class here", klass.Text, StringComparison.Ordinal);
        Assert.Contains("Transmit power is set to 250 watts.", klass.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A power reason that first appears after the Yes: the question named the dial,
    /// the check keys once (J3's admission, unchanged), and the one audit line names
    /// the power reason at the key, the dial reason at the question, and the power
    /// setting read at each.
    /// </summary>
    [Fact]
    public void A_power_reason_first_seen_after_the_Yes_is_recorded_in_the_audit_line_beside_the_questions_reason()
    {
        _verdict = new TransmitVerdict(LockoutReason.None, SixtyMeterReason.Dial);
        SetPower(5);
        FixerTransmitAudioBoundary b = Audio(Gate());
        FixerTransmitAudioBoundary.RulesQuestion q = b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);
        Assert.True(q.Offer);
        Assert.DoesNotContain("Transmit power is above", q.Text, StringComparison.Ordinal);
        b.AdmitNextRunPastRules(q);
        _verdict = SegmentPowerVerdict();                       // band memory raised the power, say
        SetPower(80);

        RunSpokenPumping(b);

        string audit = Assert.Single(AuditLines());
        Assert.Contains("transmit power setting 5 W at the question and 80 W at the key", audit, StringComparison.Ordinal);
        Assert.Contains("at the key the rules would have refused it (lockout None, 60 m PowerAboveCap)", audit, StringComparison.Ordinal);
        Assert.Contains("at the question they would have refused it (lockout None, 60 m Dial)", audit, StringComparison.Ordinal);
        Assert.Equal(1, Sent("xmit 1"));
    }

    /// <summary>
    /// Repair round 10 (ruled by Noel 2026-12-17, night question J4, "agreed"): with the
    /// filter too wide in the segment AND the power above the 60 meter limit, the question
    /// names both reasons, the power one with its watts, so the Yes covers only what was
    /// heard. Until this round the judge's merge dropped the power reason the filter
    /// reason outranked, and the question said only the filter. What the Yes admits, and
    /// what the stage says for a No, are unchanged.
    /// </summary>
    [Fact]
    public void With_the_filter_too_wide_and_the_power_over_the_limit_the_question_names_both_and_the_power_in_watts()
    {
        _verdict = MergedVerdict(new TransmitVerdict(LockoutReason.None, SixtyMeterReason.TooWideMode),
            SegmentPowerVerdict());
        SetPower(80);
        FixerTransmitAudioBoundary b = Audio(Gate());
        FixerTransmitAudioBoundary.RulesQuestion q = b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);

        Assert.True(q.Offer);
        Assert.Equal(SixtyMeterReason.TooWideMode, q.Verdict.SixtyMeter);   // what refuses, unchanged
        Assert.Equal(
            new TransmitVerdict(LockoutReason.None, SixtyMeterReason.TooWideMode).RefusalSentence() + " "
            + "Transmit power is above 9 watts, the limit for the 60 meter segment. Lower your power. "
            + "To turn off this check, clear Enforce 60 and 30 meter transmit rules on the License tab in Settings. "
            + "This check would transmit into the dummy load you declared at the station (" + Load + "). "
            + "Transmit power is set to 80 watts. Run this check once?",
            q.Text);

        b.AdmitNextRunPastRules(q);
        RunSpokenPumping(b);
        Assert.Equal(1, Sent("xmit 1"));   // the Yes admits as before
        string audit = Assert.Single(AuditLines());
        Assert.Contains("60 m TooWideMode; power above its limit too: lockout None, 60 m PowerAboveCap", audit, StringComparison.Ordinal);
    }

    /// <summary>Control: the lockout's frequency reason outranks the class power limit the
    /// same way, and the question names both.</summary>
    [Fact]
    public void With_the_lockout_frequency_reason_and_the_class_power_limit_the_question_names_both()
    {
        _verdict = MergedVerdict(TransmitVerdict.LockoutFrequency,
            new TransmitVerdict(LockoutReason.PowerAboveClassLimit)
            {
                PowerCap = new PowerCeiling(PowerCeilingReason.ClassSegment, 200, 100),
                PowerScale = PowerScale.Standard,
            });
        SetPower(250);
        FixerTransmitAudioBoundary.RulesQuestion q =
            Audio(Gate()).PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);
        Assert.True(q.Offer);
        Assert.StartsWith(TransmitVerdict.LockoutFrequency.RefusalSentence() + " ", q.Text, StringComparison.Ordinal);
        Assert.Contains("the limit for your license class here", q.Text, StringComparison.Ordinal);
        Assert.Contains("Transmit power is set to 250 watts.", q.Text, StringComparison.Ordinal);
    }
}
