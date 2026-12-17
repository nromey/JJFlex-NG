#nullable enable
using System;
using Radios.ChainChecks;
using Radios.Fixer;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// Repair round 8 of junk box batch 34 lane B, repair 1 (Codex's power re-check of
/// round 7, the blocker): on an Aurora the Fix tool's question and its audit line say
/// the transmit power SETTING as the watts it gives, not as the setting's number.
/// #1307's J3 (ruled by Noel 2026-12-11 10:02): "the question must state the real
/// watts". On an Aurora the 0 to 100 setting is a percentage of 500 W on HF (ruled
/// 2026-12-12, question 8), so a setting of 20 is about 100 W. The 100 W radio in the
/// rest of this class is each test's control. What the Fix tool admits is unchanged.
/// Repair round 9: on 6 meters an Aurora's maximum is 200 W, so the question says the
/// setting on the transmit slice's band (20 is about 40 W there).
/// </summary>
public sealed partial class FixerTransmitRulesQuestionTests
{
    private void MakeAurora() => Property(_case.F.Vendor.Radio, "Model", "AU-510");

    private static TransmitVerdict AuroraSegmentPowerVerdict() =>
        new TransmitVerdict(LockoutReason.None, SixtyMeterReason.PowerAboveCap)
        {
            PowerCap = new PowerCeiling(PowerCeilingReason.SixtyMeterSegment, 9, 1),
            PowerScale = PowerScale.For("AU-510", null),
        };

    [Fact]
    public void On_an_Aurora_the_question_says_the_power_setting_as_the_watts_it_gives()
    {
        MakeAurora();
        Assert.Equal(500, _rig.CurrentPowerScale().MaxWatts);
        _verdict = AuroraSegmentPowerVerdict();
        SetPower(20);
        FixerTransmitAudioBoundary.RulesQuestion q =
            Audio(Gate()).PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);

        Assert.True(q.Offer);
        Assert.Equal(20, q.PowerSettingWatts);
        Assert.Contains("Transmit power is set to 100 watts. Run this check once?", q.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("set to 20 watts", q.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Control_on_a_100_watt_radio_the_question_says_the_setting_as_its_own_watts()
    {
        Assert.Equal(100, _rig.CurrentPowerScale().MaxWatts);
        _verdict = SegmentPowerVerdict();
        SetPower(20);
        FixerTransmitAudioBoundary.RulesQuestion q =
            Audio(Gate()).PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);
        Assert.Contains("Transmit power is set to 20 watts. Run this check once?", q.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void On_an_Aurora_on_6_meters_the_question_says_the_setting_as_the_watts_it_gives_there()
    {
        MakeAurora();
        Radios.Tests.StationConnect.VendorRadioFixture.SetFrequencyCache(_case.Tx, 50.125);
        _verdict = new TransmitVerdict(LockoutReason.None, SixtyMeterReason.Dial);
        SetPower(20);
        FixerTransmitAudioBoundary.RulesQuestion q =
            Audio(Gate()).PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);

        Assert.True(q.Offer);
        Assert.Equal(20, q.PowerSettingWatts);
        Assert.Contains("Transmit power is set to 40 watts. Run this check once?", q.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("100 watts", q.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The audit line on an Aurora: each setting with the watts it gave, the setting
    /// beside it, at the question and at the key (the class's 100 W test,
    /// <c>A_power_reason_first_seen_after_the_Yes_is_recorded_in_the_audit_line_beside_the_questions_reason</c>,
    /// is its control: "5 W at the question and 80 W at the key").
    /// </summary>
    [Fact]
    public void On_an_Aurora_the_audit_line_says_each_power_setting_as_its_watts_with_the_setting_beside_it()
    {
        MakeAurora();
        _verdict = new TransmitVerdict(LockoutReason.None, SixtyMeterReason.Dial);
        SetPower(5);
        FixerTransmitAudioBoundary b = Audio(Gate());
        FixerTransmitAudioBoundary.RulesQuestion q = b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);
        Assert.True(q.Offer);
        Assert.Contains("Transmit power is set to 25 watts.", q.Text, StringComparison.Ordinal);
        b.AdmitNextRunPastRules(q);
        _verdict = AuroraSegmentPowerVerdict();
        SetPower(16);

        RunSpokenPumping(b);

        string audit = Assert.Single(AuditLines());
        Assert.Contains("transmit power setting 25 W (setting 5) at the question and 80 W (setting 16) at the key",
                        audit, StringComparison.Ordinal);
        Assert.Equal(1, Sent("xmit 1"));
    }
}
