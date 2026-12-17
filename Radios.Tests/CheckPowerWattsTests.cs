using Radios;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// A check's promise is in watts, and it reaches the radio as a 0 to 100
/// setting through one conversion, lane B's <see cref="PowerScale"/> (#1444,
/// repair round four). An Aurora's setting is a percentage of 500 W, so a
/// 10 W cap is setting 2, never 10.
/// </summary>
public class CheckPowerWattsTests
{
    [Theory]
    // 100 W radios: a setting of N is N watts, as before.
    [InlineData("FLEX-8600", 0, 10, 0, 10)]
    [InlineData("FLEX-6300", 1, 10, 1, 10)]
    [InlineData("FLEX-8600", 0, 0, 0, 0)]
    // An Aurora: 10 W is setting 2 (10 W), 9 W is setting 1 (5 W), rounded down.
    [InlineData("AU-510", 0, 10, 0, 2)]
    [InlineData("AU-520M", 0, 9, 0, 1)]
    [InlineData("AU-510", 0, 100, 0, 20)]
    // Under the Aurora's 5 W step: setting 0, no RF.
    [InlineData("AU-510", 0, 4, 0, 0)]
    // A bottom above zero is the first setting that reaches it.
    [InlineData("AU-510", 1, 10, 1, 2)]
    public void A_promise_in_watts_becomes_the_settings_that_keep_it(string model, int minWatts, int maxWatts, int min, int max)
    {
        var settings = AudioCheckPowerRule.Settings(new AudioCheckPowerPromise(minWatts, maxWatts), PowerScale.For(model, null));
        Assert.Equal(new AudioCheckPowerSettings(min, max), settings);
    }

    [Fact]
    public void A_reported_maximum_may_only_raise_the_models()
    {
        var promise = new AudioCheckPowerPromise(0, 10);
        Assert.Equal(10, AudioCheckPowerRule.Settings(promise, PowerScale.For("FLEX-8600", 100)).Max);
        Assert.Equal(10, AudioCheckPowerRule.Settings(promise, PowerScale.For("FLEX-8600", 50)).Max);
        Assert.Equal(2, AudioCheckPowerRule.Settings(promise, PowerScale.For("AU-510", 100)).Max);
    }

    [Theory]
    // The Aurora, Low power at 10 W from setting 50 (250 W): lowered to setting 2.
    [InlineData("AU-510", AudioCheckPowerModes.LowPower, 10, 50, false, AudioCheckPowerAct.SetPower, 2)]
    // Already at setting 2 (10 W): nothing to write.
    [InlineData("AU-510", AudioCheckPowerModes.LowPower, 10, 2, false, AudioCheckPowerAct.None, 0)]
    // At setting 3 (15 W), above a 10 W cap: lowered.
    [InlineData("AU-510", AudioCheckPowerModes.LowPower, 10, 3, false, AudioCheckPowerAct.SetPower, 2)]
    // Control: the 8600 as before.
    [InlineData("FLEX-8600", AudioCheckPowerModes.LowPower, 10, 50, false, AudioCheckPowerAct.SetPower, 10)]
    [InlineData("FLEX-8600", AudioCheckPowerModes.LowPower, 10, 5, false, AudioCheckPowerAct.None, 0)]
    public void The_plan_writes_settings_on_the_radios_scale(string model, AudioCheckPowerModes mode, int cap,
        int current, bool dummyLoad, AudioCheckPowerAct act, int setting)
    {
        var step = AudioCheckPowerRule.Plan(model, AudioCheckListenMethods.Monitor, mode, cap, current, dummyLoad);
        Assert.Equal(act, step.Act);
        if (act == AudioCheckPowerAct.SetPower) Assert.Equal(setting, step.Watts);
    }

    [Theory]
    // A Low power level under the Aurora's 5 W step, with power on: refused, never keyed at zero.
    [InlineData("AU-510", 4, 50, false, true)]
    [InlineData("AU-510", 4, 1, false, true)]
    // The radio already at zero, or under the operator's own Dummy Load: nothing lowered, keyed at the zero they chose.
    [InlineData("AU-510", 4, 0, false, false)]
    [InlineData("AU-510", 4, 50, true, false)]
    // At 5 W the step keeps it.
    [InlineData("AU-510", 5, 50, false, false)]
    // Control: a 100 W radio keeps any level from 1 W.
    [InlineData("FLEX-8600", 1, 50, false, false)]
    public void A_cap_under_the_lowest_step_is_refused_before_anything_is_written(string model, int cap, int current,
        bool dummyLoad, bool refused)
    {
        string? why = AudioCheckPowerRule.Unkeepable(model, AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower,
            cap, current, dummyLoad, PowerScale.For(model, null));
        Assert.Equal(refused, why != null);
    }

    [Theory]
    // Setting 10 on an Aurora is 50 W: a 10 W cap is not left unchanged by it.
    [InlineData("AU-510", 10, 10, false)]
    // Setting 1 is 5 W: a 10 W cap above it changes nothing.
    [InlineData("AU-510", 10, 1, true)]
    [InlineData("FLEX-8600", 10, 5, true)]
    [InlineData("FLEX-8600", 10, 10, false)]
    public void A_cap_above_the_radios_power_is_compared_in_watts(string model, int cap, int current, bool unchanged)
    {
        Assert.Equal(unchanged, AudioCheckPowerRule.CapLeavesPowerUnchanged(model, AudioCheckListenMethods.Monitor,
            AudioCheckPowerModes.LowPower, cap, current, false));
    }

    [Theory]
    [InlineData(0, 2, 50, false, 2)]
    [InlineData(0, 2, 1, false, 1)]
    [InlineData(0, 2, 50, true, 0)]
    [InlineData(1, 1, 50, false, 1)]
    public void The_setting_asked_for_again_is_inside_the_settings(int min, int max, int current, bool dummyLoad, int asked)
    {
        Assert.Equal(asked, AudioCheckPowerRule.ReassertSetting(new AudioCheckPowerSettings(min, max), current, dummyLoad));
    }

    [Fact]
    public void Loopback_and_the_off_air_take_promise_the_lowest_step()
    {
        Assert.True(AudioCheckPowerSettings.LowestStep.Keeps(1));
        Assert.False(AudioCheckPowerSettings.LowestStep.Keeps(0));
        Assert.False(AudioCheckPowerSettings.LowestStep.Keeps(2));
    }
}
