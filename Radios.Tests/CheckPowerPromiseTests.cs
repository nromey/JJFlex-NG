using Radios;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// What a check promises to key at, and what it asks for again when its plan
/// changes nothing (#1444, repair round three). Pure.
/// </summary>
public class CheckPowerPromiseTests
{
    [Theory]
    // Test your microphone promises zero, on every radio, floored or not.
    [InlineData("FLEX-8600", AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad, 10, 0, 0)]
    [InlineData("FLEX-6300", AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad, 10, 0, 0)]
    // Every other Dummy Load: zero, or the floor on a floored radio.
    [InlineData("FLEX-8600", AudioCheckListenMethods.Monitor, AudioCheckPowerModes.DummyLoad, 10, 0, 0)]
    [InlineData("FLEX-6300", AudioCheckListenMethods.Monitor, AudioCheckPowerModes.DummyLoad, 10, 1, 1)]
    // Low power: at or under the cap, never below the floor.
    [InlineData("FLEX-8600", AudioCheckListenMethods.RecordPlayback, AudioCheckPowerModes.LowPower, 10, 0, 10)]
    [InlineData("FLEX-6300", AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, 10, 1, 10)]
    [InlineData("FLEX-6300", AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, 0, 1, 1)]
    public void The_promise_never_depends_on_a_reading(string model, AudioCheckListenMethods method,
        AudioCheckPowerModes mode, int lowPower, int min, int max)
    {
        Assert.Equal(new AudioCheckPowerPromise(min, max), AudioCheckPowerRule.Promise(model, method, mode, lowPower));
    }

    [Theory]
    // Under the operator's Dummy Load: the promise's lowest, whatever the app reads.
    [InlineData(0, 0, 50, true, 0)]
    [InlineData(0, 10, 50, true, 0)]
    [InlineData(1, 10, 50, true, 1)]
    // Otherwise the reading, held inside the promise.
    [InlineData(0, 10, 5, false, 5)]
    [InlineData(0, 10, 50, false, 10)]
    [InlineData(1, 10, 0, false, 1)]
    public void The_power_asked_for_again_is_the_promised_one(int min, int max, int reading, bool dummyLoad, int asked)
    {
        Assert.Equal(asked, AudioCheckPowerRule.ReassertWatts(new AudioCheckPowerPromise(min, max), reading, dummyLoad));
    }

    [Fact]
    public void The_promise_includes_both_ends()
    {
        var promise = new AudioCheckPowerPromise(1, 10);
        Assert.True(promise.Keeps(1));
        Assert.True(promise.Keeps(10));
        Assert.False(promise.Keeps(0));
        Assert.False(promise.Keeps(11));
    }
}

/// <summary>Which commands are power routes (#1444, repair round three). Pure.</summary>
public class CheckPowerRouteTests
{
    [Theory]
    [InlineData("transmit set rfpower=50", 50, null, false)]
    [InlineData("transmit set tunepower=10", null, 10, false)]
    [InlineData("transmit set rfpower=0 tunepower=0", 0, 0, false)]
    [InlineData("transmit set max_power_level=100", null, null, true)]
    [InlineData("transmit set rfpower=abc", null, null, true)]
    [InlineData("transmit bandset 7 rfpower=40", null, null, true)]
    [InlineData("transmit bandset 7 tunepower=10", null, null, true)]
    [InlineData("xvtr set 0 max_power=-10.00", null, null, true)]
    [InlineData("profile global load \"Contest\"", null, null, true)]
    [InlineData("profile tx load \"Default\"", null, null, true)]
    [InlineData("profile transmit load \"Default\"", null, null, true)]
    [InlineData("profile mic load \"Default\"", null, null, true)]
    public void A_power_route_is_seen_with_what_it_writes(string command, int? rf, int? tune, bool whatever)
    {
        var change = CheckPowerClaim.PowerRoute.Classify(command);
        Assert.NotNull(change);
        Assert.Equal(rf, change!.Value.Rf);
        Assert.Equal(tune, change.Value.Tune);
        Assert.Equal(whatever, change.Value.Other != null);
    }

    [Theory]
    [InlineData("transmit set mon=1")]
    [InlineData("transmit set speech_processor_enable=0")]
    [InlineData("xmit 1")]
    [InlineData("profile display load \"Default\"")]
    [InlineData("profile global save \"Contest\"")]
    [InlineData("xvtr set 0 name=2m")]
    [InlineData("transmit bandset 7 inhibit=1")]
    public void Anything_else_is_not_a_power_route(string command)
    {
        Assert.Null(CheckPowerClaim.PowerRoute.Classify(command));
    }
}
