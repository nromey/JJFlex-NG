#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Radios.ChainChecks;
using Radios.Fixer;
using Radios.Fixer.Evidence;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// Repair round 10 of junk box batch 34 lane B, repair 2: AM on an Aurora. Ruled by
/// Noel 2026-12-17 21:18, "Check the edge case for AM".
/// </summary>
/// <remarks>
/// <para>The published figures (500 W on HF, 200 W on 6 meters) are the band's
/// maximum output, which in AM is the peak; the guide gives an Aurora's AM output as
/// 125 W on HF and 50 W on 6 meters. How a setting maps onto AM is not established on
/// an Aurora, and on the bench 8600 the setting is rescaled to the AM carrier (100
/// gives about 21 W; register #608). So an Aurora's setting in AM, SAM, AME or DSB is
/// said as a percent, which claims no watts; beside it USB on the same band is said in
/// watts, and a 100 W radio in AM is said as its own watts, as before.</para>
/// </remarks>
public sealed class AuroraAmPowerWordsTests
{
    private const ulong Hf = 14_200_000UL;
    private const ulong Six = 50_125_000UL;

    [Theory]
    [InlineData("AM")]
    [InlineData("SAM")]
    [InlineData("AME")]
    [InlineData("DSB")]
    [InlineData(" am ")]
    public void An_Aurora_setting_in_the_AM_family_is_said_as_a_percent_on_HF_and_on_6_meters(string mode)
    {
        foreach (ulong hz in new[] { Hf, Six })
        {
            PowerWordsScale s = PowerWordsScale.For("AU-510", hz, mode);
            Assert.False(s.Known);
            Assert.Null(s.WattsAt(20));
            Assert.Equal("20 percent", TxPowerPhrasing.Setting(20, s));
            Assert.Contains("AM output scale not established", s.Source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Control_beside_it_USB_on_the_same_bands_is_said_in_the_published_watts()
    {
        Assert.Equal("100 watts", TxPowerPhrasing.Setting(20, PowerWordsScale.For("AU-510", Hf, "USB")));
        Assert.Equal("40 watts", TxPowerPhrasing.Setting(20, PowerWordsScale.For("AU-510", Six, "USB")));
        Assert.Equal("100 watts", TxPowerPhrasing.Setting(20, PowerWordsScale.For("AU-520M", Hf, "CW")));
        Assert.Equal("40 watts", TxPowerPhrasing.Setting(20, PowerWordsScale.For("AU-510", Six, "FM")));
    }

    [Fact]
    public void Control_a_100_watt_radio_in_AM_says_the_setting_as_its_own_watts_as_before()
    {
        foreach (ulong hz in new[] { Hf, Six })
            Assert.Equal("20 watts", TxPowerPhrasing.Setting(20, PowerWordsScale.For("FLEX-8600", hz, "AM")));
        Assert.Equal("20 watts", TxPowerPhrasing.Setting(20, PowerWordsScale.For("FLEX-8600", Hf, null)));
    }

    [Fact]
    public void An_Aurora_whose_transmit_mode_is_not_known_is_said_as_a_percent_since_it_could_be_AM()
    {
        foreach (string? mode in new[] { null, "", "  " })
            Assert.Equal("20 percent", TxPowerPhrasing.Setting(20, PowerWordsScale.For("AU-510", Hf, mode)));
    }

    /// <summary>The fingerprint says a recorded setting in the mode recorded beside it.</summary>
    [Fact]
    public void The_fingerprint_says_an_Aurora_setting_in_AM_as_a_percent_and_stores_the_setting_as_always()
    {
        RecordedSetting Rf(ulong hz, string mode, string model) =>
            TransmitSettingProbes.Build(new TransmitSettingReaders
            {
                RfPowerWatts = () => 20,
                TxFrequencyHz = () => hz,
                ModeName = () => mode,
                PowerWordsAt = (at, m) => PowerWordsScale.For(model, at, m),
            }).CaptureFor(TransmitStageSet.SpokenTransmit).Single(p => p.Key == TransmitSettingProbes.RfPower);

        Assert.Equal("20 percent", Rf(Hf, "AM", "AU-510").Said);
        Assert.Equal("20 percent", Rf(Six, "AM", "AU-510").Said);
        Assert.Equal("100 watts", Rf(Hf, "USB", "AU-510").Said);
        Assert.Equal("40 watts", Rf(Six, "USB", "AU-510").Said);
        Assert.All(new[] { Rf(Hf, "AM", "AU-510"), Rf(Six, "USB", "AU-510") }, r => Assert.Equal("20 watts", r.Value));
        Assert.Equal("", Rf(Hf, "AM", "FLEX-8600").Said);   // the words are the value
    }

    /// <summary>A stored memory is said in its own mode, on its own band.</summary>
    [Fact]
    public void A_memory_in_AM_on_an_Aurora_is_said_as_the_setting_alone()
    {
        var vendor = new Radios.Tests.StationConnect.VendorRadioFixture("1111-2222-6300-4503");
        const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        string Line(double mhz, string mode, string model)
        {
            var memory = new Flex.Smoothlake.FlexLib.Memory(vendor.Radio, 0);
            typeof(Flex.Smoothlake.FlexLib.Memory).GetField("_rfPower", Private)!.SetValue(memory, 20);
            typeof(Flex.Smoothlake.FlexLib.Memory).GetField("_freq", Private)!.SetValue(memory, mhz);
            typeof(Flex.Smoothlake.FlexLib.Memory).GetField("_mode", Private)!.SetValue(memory, mode);
            var lines = new List<ProfileReporter.SettingLine>();
            ProfileReporter.AddMemoryLines(lines, 1, memory, (hz, m) => PowerWordsScale.For(model, hz, m));
            return lines.Single(l => l.Key == "memory 1 rf power").Value;
        }

        Assert.Equal("setting 20 of 100", Line(14.2, "AM", "AU-510"));
        Assert.Equal("setting 20 of 100", Line(50.125, "AM", "AU-510"));
        Assert.Equal("setting 20 of 100, 100 watts", Line(14.2, "USB", "AU-510"));
        Assert.Equal("setting 20 of 100, 40 watts", Line(50.125, "USB", "AU-510"));
        Assert.Equal("20 watts", Line(14.2, "AM", "FLEX-8600"));
    }
}
