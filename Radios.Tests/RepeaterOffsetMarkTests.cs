#nullable enable

using System;
using System.IO;
using System.Linq;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// #1288 step 3 (decision 7 and Noel's notes of 2026-11-24 06:00 and 06:01):
/// while a repeater offset is in force the shown frequency carries a plain "+"
/// or "-", on Home and on braille. The frequency stays the slice's; nothing is
/// forced into speech, so whether a reader speaks the sign is its punctuation
/// setting.
/// </summary>
/// <remarks>
/// "In force" is the radio's own rule (#1207): the transmit offset it acts on,
/// in FM or an FM-like mode nobody has read, never in a mode where the radio
/// keeps it idle. Read from tx_offset_freq, not the stored direction: after a
/// reconnect the radio keeps the direction and drops the offset (2026-11-24,
/// reading 1), and the mark must go away with it.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class RepeaterOffsetMarkTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(RepeaterOffsetMarkTests));
    public void Dispose() => _scope.Dispose();

    [Theory]
    [InlineData("FM", 0.6, "+")]
    [InlineData("FM", -0.6, "-")]
    [InlineData("FM", 0.0, "")]
    [InlineData("fm", 5.0, "+")]
    [InlineData("NFM", -0.1, "-")]   // FM-like, not read off a radio: shown, as the lockout judges it
    [InlineData("USB", 0.6, "")]     // the radio keeps it idle outside FM (reading a)
    [InlineData("AM", -0.6, "")]
    [InlineData("FM", 0.0000004, "")] // under a hertz is no offset
    public void The_mark_follows_the_offset_the_radio_acts_on(string mode, double txOffsetMhz, string mark)
    {
        Assert.Equal(mark, FlexBase.RepeaterOffsetMark(mode, txOffsetMhz));
    }

    [Fact]
    public void The_selected_slice_in_FM_with_an_offset_shows_its_sign()
    {
        using var c = new RadioCase();
        c.F.Vendor.Status("slice 1 mode=FM RF_frequency=146.940000 tx_offset_freq=-0.600000");
        Assert.Equal("-", c.F.Rig.ShownFrequencyOffsetMark);
        c.F.Vendor.Status("slice 1 tx_offset_freq=0.600000");
        Assert.Equal("+", c.F.Rig.ShownFrequencyOffsetMark);
    }

    [Fact]
    public void A_direction_without_an_offset_shows_nothing()
    {
        // After a reconnect the radio keeps the direction and size and drops
        // tx_offset_freq; the transmit frequency is then the slice's.
        using var c = new RadioCase();
        c.F.Vendor.Status("slice 1 mode=FM RF_frequency=146.940000 repeater_offset_dir=UP fm_repeater_offset_freq=0.600000 tx_offset_freq=0.000000");
        Assert.Equal("", c.F.Rig.ShownFrequencyOffsetMark);
    }

    [Fact]
    public void Setting_the_offset_on_Home_brings_the_mark()
    {
        using var c = new RadioCase();
        VendorRadioFixture.SetFrequencyCache(c.Tx, 146.94);
        c.F.Vendor.Status("slice 1 mode=FM");
        Assert.Equal("", c.F.Rig.ShownFrequencyOffsetMark);
        c.F.Rig.SetRepeaterOffset(FlexBase.OffsetDirections.minus);
        while (c.F.Rig.q.Count > 0) c.F.Rig.RunQueuedItem(c.F.Rig.q.Dequeue());
        Assert.Equal("-", c.F.Rig.ShownFrequencyOffsetMark);
        c.F.Rig.SetRepeaterOffset(FlexBase.OffsetDirections.off);
        while (c.F.Rig.q.Count > 0) c.F.Rig.RunQueuedItem(c.F.Rig.q.Dequeue());
        Assert.Equal("", c.F.Rig.ShownFrequencyOffsetMark);
    }

    [Fact]
    public void Showing_the_transmit_frequency_shows_the_transmit_slices_mark()
    {
        using var c = new RadioCase();
        var other = c.Add(0, 146.94);
        // Slice 0 (list place 0) transmits in FM with an offset; slice 1 (place 1) is selected in USB.
        Field(other, "_isTransmitSlice", true); Field(c.Tx, "_isTransmitSlice", false);
        Field(c.F.Rig, "_RXVFO", 1); Field(c.F.Rig, "_TXVFO", 0);
        c.F.Vendor.Status("slice 0 mode=FM tx_offset_freq=0.600000");
        c.F.Vendor.Status("slice 1 mode=USB");

        Assert.Equal("", c.F.Rig.ShownFrequencyOffsetMark);   // the selected slice's: none
        c.F.Rig.ShowingXmitFrequency = true;
        Assert.Equal("+", c.F.Rig.ShownFrequencyOffsetMark);  // the transmit slice's
    }

    [Fact]
    public void Home_and_braille_are_wired_to_the_mark()
    {
        string main = File.ReadAllText(Path.Combine(IntegrationPassTree.Root, "JJFlexWpf", "MainWindow.xaml.cs"));
        Assert.Contains("FreqOut.WriteMark(\"Freq\", RigControl.ShownFrequencyOffsetMark);", main);
        // The slice row gives the frequency field its mark's place (one
        // layout since #1430; Classic and Modern both did until then).
        int marked = main.Split("DisplayField(\"Freq\", 12, \"\", \"\")").Skip(1)
            .Count(after => after[..Math.Min(after.Length, 200)].Contains("MarkWidth = 1"));
        Assert.Equal(1, marked);

        string braille = File.ReadAllText(Path.Combine(IntegrationPassTree.Root, "JJFlexWpf", "BrailleStatusEngine.cs"));
        Assert.Contains("FrequencyCells(freq, wide, _rig.ShownFrequencyOffsetMark)", braille);
    }
}
