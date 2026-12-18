using Radios;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// #1392: the rule that decides whether a carrier rise the radio reported is
/// this station's radio keying itself (and so gets the transmit beep), in its
/// order. The controller's half, the beep itself, is covered on a real
/// controller by JJFlexWpf.Tests' RadioKeyedItselfToneTests.
/// </summary>
public class CarrierRiseRuleTests
{
    [Theory]
    // An unkey in progress wins over everything: the momentary Mox inside an
    // unkey (#957) is never a transmission, whoever's unkey it is.
    [InlineData(true, false, false, FlexBase.CarrierRiseKind.InsideAnUnkey)]
    [InlineData(true, true, false, FlexBase.CarrierRiseKind.InsideAnUnkey)]
    [InlineData(true, false, true, FlexBase.CarrierRiseKind.InsideAnUnkey)]
    // Then our own key, tune or tuner cycle.
    [InlineData(false, true, false, FlexBase.CarrierRiseKind.OurOwn)]
    [InlineData(false, true, true, FlexBase.CarrierRiseKind.OurOwn)]
    // Then another client's carrier.
    [InlineData(false, false, true, FlexBase.CarrierRiseKind.AnotherStation)]
    // Only what is left is this station's radio keying itself.
    [InlineData(false, false, false, FlexBase.CarrierRiseKind.NotAsked)]
    public void A_rise_is_classified_in_order(bool unkeying, bool ours, bool foreign, FlexBase.CarrierRiseKind expected)
    {
        Assert.Equal(expected, FlexBase.ClassifyCarrierRise(unkeying, ours, foreign));
    }

    [Fact]
    public void A_rise_not_judged_is_not_a_station_keying_itself()
    {
        Assert.Equal(FlexBase.CarrierRiseKind.NotJudged, FlexBase.CarrierRise.NotJudged.Kind);
        Assert.Equal(FlexBase.CarrierRiseKind.NotJudged, default(FlexBase.CarrierRise).Kind);
    }
}
