#nullable enable
using System.Collections.Generic;
using System.Linq;
using Radios.Listenback;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// A take's power is compared only with a power of the same kind (#1444, repair
/// round six, blocking 3): the same route, the same unit, and a ceiling only
/// against a ceiling. Codex's ninth recheck found a Loopback take's setting 1
/// recorded as 5 W on the Aurora's amplifier scale, and the off-air take's bare
/// setting compared with a playback take's watts as if both were watts.
/// </summary>
public sealed class TakePowerFactsTests
{
    private static TakeInspection Take(params (string Key, string Value)[] facts) =>
        new("clean", "", facts.Select(f => new KeyValuePair<string, string>(f.Key, f.Value)).ToList());

    private static TakeInspection With(TakePowerFacts.Facts facts)
    {
        var list = new List<KeyValuePair<string, string>> { new("mode", "USB") };
        TakePowerFacts.WriteInto(list, facts);
        return new TakeInspection("clean", "", list);
    }

    private static readonly PowerScale Aurora = PowerScale.For("AU-520", null);

    private static TakePowerFacts.Facts Amp(int setting, PowerScale? scale = null, bool ceiling = false) =>
        TakePowerFacts.For(false, setting, scale ?? PowerScale.Standard, ceiling);

    private static TakePowerFacts.Facts Xvt(int setting) => TakePowerFacts.For(true, setting, Aurora, false);

    private static string Said(IReadOnlyList<SetupChange> changes) =>
        ListenbackResultText.SetupChanges(new AudioDifference(true, "test", SetupChanges: changes));

    [Fact]
    public void Two_amplifier_takes_in_watts_name_the_change_in_watts()
    {
        var changes = TakeSetup.Changes(With(Amp(10)), With(Amp(25)));
        Assert.Equal(new SetupChange("rf-power", "10", "25"), Assert.Single(changes));
        Assert.Contains("10 watts", Said(changes));
        Assert.Contains("25 watts", Said(changes));
    }

    [Fact]
    public void Two_transverter_takes_compare_their_settings_never_as_watts()
    {
        var changes = TakeSetup.Changes(With(Xvt(1)), With(Xvt(3)));
        Assert.Equal(new SetupChange(TakePowerFacts.SettingChangeKey, "1", "3"), Assert.Single(changes));
        Assert.Equal(TakeSetup.GroupPower, TakeSetup.GroupOf(changes[0].Key));
        string said = Said(changes);
        Assert.Contains("percent", said);
        Assert.DoesNotContain("watt", said);
    }

    [Fact]
    public void An_off_air_take_on_its_XVT_route_and_a_playback_take_on_the_amplifier_claim_no_power_change()
    {
        // Codex's case: the off-air take's setting 1 on XVT-A, the playback
        // take's 5 W on the amplifier. Neither number is the other's kind.
        var offAir = With(Xvt(1));
        var playback = With(Amp(1, Aurora));
        Assert.Equal("5", playback.Get("rf-power"));   // positive control: the amplifier figure is watts
        Assert.Empty(TakeSetup.Changes(offAir, playback));
        Assert.Empty(TakeSetup.Changes(playback, offAir));
    }

    [Fact]
    public void A_ceiling_is_never_compared_with_a_figure_that_is_not_one_and_two_ceilings_compare_as_settings()
    {
        Assert.Empty(TakeSetup.Changes(With(Amp(4, Aurora, ceiling: true)), With(Amp(2, Aurora))));
        var both = TakeSetup.Changes(With(Amp(4, Aurora, ceiling: true)), With(Amp(2, Aurora, ceiling: true)));
        Assert.Equal(new SetupChange(TakePowerFacts.SettingChangeKey, "4", "2"), Assert.Single(both));
    }

    [Fact]
    public void An_old_header_is_never_compared_for_power_with_a_new_one_or_with_another_old_one()
    {
        // Written before the route and unit existed: its "rf-power" may be an
        // off-air setting on XVT or a playback take's watts on the amplifier.
        var old = Take(("mode", "USB"), ("rf-power", "1"));
        var oldOther = Take(("mode", "USB"), ("rf-power", "5"));
        Assert.Empty(TakeSetup.Changes(old, With(Amp(5))));
        Assert.Empty(TakeSetup.Changes(With(Amp(5)), old));
        Assert.Empty(TakeSetup.Changes(old, oldOther));
    }

    [Fact]
    public void Facts_on_a_transverter_route_record_the_setting_and_on_the_amplifier_watts_with_the_setting_kept()
    {
        var xvt = With(Xvt(1));
        Assert.Equal("1", xvt.Get("rf-power"));
        Assert.Equal(TakePowerFacts.Transverter, xvt.Get(TakePowerFacts.RouteKey));
        Assert.Equal(TakePowerFacts.Setting, xvt.Get(TakePowerFacts.UnitKey));
        var amp = With(Amp(2, Aurora));
        Assert.Equal("10", amp.Get("rf-power"));
        Assert.Equal(TakePowerFacts.Watts, amp.Get(TakePowerFacts.UnitKey));
        Assert.Equal("2", amp.Get(TakePowerFacts.SettingKey));
    }

    [Theory]
    [InlineData("AU-520", 50.125, true)]
    [InlineData("AU-510M", 53.9, true)]
    [InlineData("AU-520", 28.4, false)]
    [InlineData("FLEX-8600", 50.125, false)]
    public void A_watts_figure_is_a_ceiling_only_on_an_Auroras_6_metres(string model, double mhz, bool ceiling) =>
        Assert.Equal(ceiling, TakePowerFacts.IsCeiling(model, mhz));

    [Fact]
    public void A_checks_commanded_power_on_a_transverter_route_is_written_as_the_setting()
    {
        var facts = new List<KeyValuePair<string, string>>();
        TakePowerFacts.WriteInto(facts, Xvt(20));
        var power = CheckTakePower.From(AudioCheckPowerModes.LowPower, new AudioCheckPowerStep(AudioCheckPowerAct.SetPower, 1),
            currentPower: 20, dummyLoadActive: false, Aurora);
        Assert.Equal(5, power.CommandedRfPowerWatts);   // positive control: amplifier watts would say 5
        power.WriteInto(facts);
        var take = new TakeInspection("clean", "", facts);
        Assert.Equal("1", take.Get("rf-power"));
        Assert.Equal(TakePowerFacts.Setting, take.Get(TakePowerFacts.UnitKey));
        Assert.Equal("1", take.Get(TakePowerFacts.SettingKey));
    }

    [Fact]
    public void Control_an_HF_amplifier_take_at_an_Auroras_10_W_cap_still_records_10_watts()
    {
        var facts = new List<KeyValuePair<string, string>>();
        TakePowerFacts.WriteInto(facts, Amp(40, Aurora));
        CheckTakePower.From(AudioCheckPowerModes.LowPower, new AudioCheckPowerStep(AudioCheckPowerAct.SetPower, 2),
            currentPower: 40, dummyLoadActive: false, Aurora).WriteInto(facts);
        var take = new TakeInspection("clean", "", facts);
        Assert.Equal("10", take.Get("rf-power"));
        Assert.Equal(TakePowerFacts.Amplifier, take.Get(TakePowerFacts.RouteKey));
        Assert.Equal(TakePowerFacts.Watts, take.Get(TakePowerFacts.UnitKey));
        Assert.Equal("2", take.Get(TakePowerFacts.SettingKey));
    }
}
