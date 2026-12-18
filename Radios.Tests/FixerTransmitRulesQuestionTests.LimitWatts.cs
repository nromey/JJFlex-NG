#nullable enable
using System;
using System.IO;
using Radios.ChainChecks;
using Radios.Fixer;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// Junk box batch 34 lane B, repair round 10, repair 7 (ruled by Noel 2026-12-17, night
/// question J7, "yes"): the Fix tool's 10 watt limit, for a declared antenna or amplifier
/// and a dummy load declared over a remote session, judges the watts the power setting
/// gives on the band, so the limit means 10 W on every radio. On an Aurora a setting is a
/// share of 500 W on HF and 200 W on 6 meters (Flex's published figures): a setting of 5,
/// which the gate used to compare as 5 W, is 25 W on HF. On a 100 W radio nothing changes.
/// It refuses more on an Aurora, never less.
/// </summary>
public sealed partial class FixerTransmitRulesQuestionTests
{
    private FixerTransmitAudioBoundary.PreflightStep IntoAnAntennaAt(int setting, double? mhz = null)
    {
        if (mhz is double f) Radios.Tests.StationConnect.VendorRadioFixture.SetFrequencyCache(_case.Tx, f);
        _verdict = TransmitVerdict.Allowed;
        SetPower(setting);
        return Audio(Gate(FixerLoadKind.Antenna, what: "my antenna"))
            .PreflightRulesQuestion(TransmitStageSet.SpokenTransmit).StoppedAt;
    }

    [Theory]
    [InlineData(2, false)]   // 10 W on HF
    [InlineData(3, true)]    // 15 W
    [InlineData(10, true)]   // 50 W, which the gate used to admit as 10 W
    public void On_an_Aurora_on_HF_the_antenna_limit_judges_the_watts_the_setting_gives(int setting, bool refused)
    {
        MakeAurora();
        Assert.Equal(refused, IntoAnAntennaAt(setting, 14.2) == FixerTransmitAudioBoundary.PreflightStep.Gate);
    }

    [Theory]
    [InlineData(5, false)]   // 10 W on 6 meters
    [InlineData(6, true)]    // 12 W
    public void On_an_Aurora_on_6_meters_the_antenna_limit_judges_the_watts_the_setting_gives(int setting, bool refused)
    {
        MakeAurora();
        Assert.Equal(refused, IntoAnAntennaAt(setting, 50.125) == FixerTransmitAudioBoundary.PreflightStep.Gate);
    }

    [Theory]
    [InlineData(10, false)]
    [InlineData(11, true)]
    public void Control_on_a_100_watt_radio_the_antenna_limit_is_the_setting_as_before(int setting, bool refused)
    {
        Assert.Equal(refused, IntoAnAntennaAt(setting, 14.2) == FixerTransmitAudioBoundary.PreflightStep.Gate);
    }

    [Fact]
    public void On_an_Aurora_the_refusal_says_the_watts_the_setting_gives()
    {
        MakeAurora();
        Radios.Tests.StationConnect.VendorRadioFixture.SetFrequencyCache(_case.Tx, 14.2);
        _verdict = TransmitVerdict.Allowed;
        SetPower(10);
        var gate = Gate(FixerLoadKind.Antenna, what: "my antenna");
        var d = gate.Request(gate.RunId, "x", stageTransmits: true, radioReachable: true, rigIsKeyed: false,
            transmitPowerWatts: 10, powerScaleForWords: _rig.TransmitPowerWordsScale(),
            wattsForTheLimit: _rig.WattsForTheLowPowerLimit(10));
        Assert.Equal(FixerTransmitGate.Refusal.PowerTooHighForLoad, d.Why);
        Assert.Contains("this stage is 50 watts, and you declared a real antenna", d.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void The_tune_check_passes_the_watts_for_the_limit_too()
    {
        string src = File.ReadAllText(Path.Combine(IntegrationPassTree.Root, "Radios", "ChainChecks", "FixerTransmitBoundary.cs"));
        Assert.Contains("wattsForTheLimit: ReadWattsForTheLimit(rig, tunePower));", src, StringComparison.Ordinal);
        string audio = File.ReadAllText(Path.Combine(IntegrationPassTree.Root, "Radios", "ChainChecks", "FixerTransmitAudioBoundary.cs"));
        Assert.Contains("wattsForTheLimit: FixerTransmitBoundary.ReadWattsForTheLimit(rig, w.PowerSettingWatts));", audio, StringComparison.Ordinal);
    }
}

/// <summary>The pure half of repair 7: <see cref="PublishedPowerFigures.WattsForTheLowPowerLimit"/>
/// and the gate's comparison, with no radio.</summary>
public sealed class LowPowerLimitRealWattsTests
{
    [Theory]
    [InlineData("AU-510", 14_200_000UL, 2, 10)]
    [InlineData("AU-510", 14_200_000UL, 3, 15)]
    [InlineData("AU-520M", 28_400_000UL, 20, 100)]
    [InlineData("AU-510", 50_125_000UL, 5, 10)]
    [InlineData("AU-510", 50_125_000UL, 6, 12)]
    [InlineData("AU-510", 1UL, 3, 15)]                  // band not known: the larger, HF, figure
    [InlineData("AU-510", 14_200_000UL, 1, 5)]
    [InlineData("FLEX-8600", 14_200_000UL, 11, 11)]
    [InlineData("FLEX-8600", 50_125_000UL, 11, 11)]
    [InlineData(null, 14_200_000UL, 11, 11)]
    [InlineData("AU-510", 14_200_000UL, -1, -1)]
    public void The_watts_for_the_limit_are_the_published_share_on_an_Aurora_and_the_setting_elsewhere(
        string? model, ulong hz, int setting, int watts)
    {
        Assert.Equal(watts, PublishedPowerFigures.WattsForTheLowPowerLimit(model, hz == 1UL ? null : hz, setting));
    }

    [Fact]
    public void The_gate_judges_the_larger_of_the_setting_and_its_watts_so_it_can_only_refuse_more()
    {
        var g = new FixerTransmitGate();
        g.BeginRun("run");
        g.DeclareLoad("my antenna", FixerLoadKind.Antenna);
        Assert.Equal(FixerTransmitGate.Refusal.PowerTooHighForLoad,
            g.Request("run", "a", true, true, false, transmitPowerWatts: 5, wattsForTheLimit: 25).Why);
        // A figure below the setting never admits more: the setting itself still decides.
        Assert.Equal(FixerTransmitGate.Refusal.PowerTooHighForLoad,
            g.Request("run", "b", true, true, false, transmitPowerWatts: 20, wattsForTheLimit: 4).Why);
        Assert.True(g.Request("run", "c", true, true, false, transmitPowerWatts: 5).Allowed);   // no figure: the setting, as before
    }

    [Fact]
    public void A_remote_dummy_load_is_judged_the_same_way()
    {
        var g = new FixerTransmitGate();
        g.BeginRun("run");
        g.DeclareLoad("a dummy load", FixerLoadKind.DummyLoad, true);
        Assert.Equal(FixerTransmitGate.Refusal.PowerTooHighForLoad,
            g.Request("run", "a", true, true, false, transmitPowerWatts: 3, wattsForTheLimit: 15).Why);
        Assert.True(g.Request("run", "b", true, true, false, transmitPowerWatts: 2, wattsForTheLimit: 10).Allowed);
    }
}
