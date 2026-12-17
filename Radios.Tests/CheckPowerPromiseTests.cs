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
