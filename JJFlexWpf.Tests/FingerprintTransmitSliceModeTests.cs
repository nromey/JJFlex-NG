using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using Radios;
using Radios.Fixer;
using Radios.Fixer.Evidence;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Junk box batch 34 lane B, repair round 11, repair 1: a Fix tool record's power
/// words are said for the TRANSMIT slice's own mode and placement, the same reading
/// the live words use (<see cref="FlexBase.TransmitPowerWordsScale"/>). A stage has
/// always unkeyed by the time it is recorded, and unkeyed, <see cref="FlexBase.Mode"/>
/// is the RECEIVE mode: on a split, an Aurora transmitting AM beside a receive slice in
/// USB was recorded as USB and its power said as watts it may not give.
/// </summary>
/// <remarks>
/// Through the real host reader (<see cref="FixerEvidenceKit.Readers"/>) on a real,
/// unconnected <see cref="FlexBase"/> with two slices of ours, the receive slice and
/// the designated transmit slice in different modes. <b>Desk safety.</b> No window:
/// an MTA thread is asserted first; nothing is sent (the radio is never connected and
/// nothing here writes), and the vendored radio is unplanted before the rig is
/// disposed, so the rig never disconnects it.
/// </remarks>
public sealed class FingerprintTransmitSliceModeTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const uint OurHandle = 0x1A2B3C4D;

    private readonly FlexBase _rig = new(new FlexBase.OpenParms { ProgramName = "JJFlexTests" }) { SuppressSpeech = true };
    private readonly Radio _radio;
    private readonly Slice _receive;
    private readonly Slice _transmit;

    public FingerprintTransmitSliceModeTests()
    {
        _radio = (Radio)Activator.CreateInstance(typeof(Radio), Any, null, new object[] { false }, null)!;
        Set(_radio, "_model", "AU-510");
        Set(_rig, "theRadio", _radio);
        Set(_rig, "clientHandle", OurHandle);
        Set(_rig, "_XmitPower", 20);
        _receive = NewSlice(0, 14.2, "USB", transmit: false);
        _transmit = NewSlice(1, 14.2, "AM", transmit: true);
        var mine = (List<Slice>)typeof(FlexBase).GetField("mySlices", Any)!.GetValue(_rig)!;
        lock (mine) { mine.Add(_receive); mine.Add(_transmit); }
        Set(_rig, "_RXVFO", 0);
        Set(_rig, "_TXVFO", 1);
        // What the receive slice's mode report leaves behind (RXMode reads this cache).
        Set(_rig, "_RXMode", "USB");
    }

    public void Dispose()
    {
        Set(_rig, "theRadio", null);   // never the rig's to disconnect
        try { _rig.Dispose(); } catch { }
    }

    private static void Set(object target, string name, object? value)
    {
        Type? t = target.GetType();
        FieldInfo? f = null;
        while (t != null && (f = t.GetField(name, Any)) == null) t = t.BaseType;
        Assert.True(f != null, name + " is not where this test reaches it; every assertion below would be vacuous");
        f!.SetValue(target, value);
    }

    private Slice NewSlice(int index, double mhz, string mode, bool transmit)
    {
        var slice = (Slice)Activator.CreateInstance(typeof(Slice), Any, null, new object[] { _radio }, null)!;
        typeof(Slice).GetProperty(nameof(Slice.Index))!.GetSetMethod(true)!.Invoke(slice, new object[] { index });
        typeof(Slice).GetProperty(nameof(Slice.ClientHandle))!.GetSetMethod(true)!.Invoke(slice, new object[] { OurHandle });
        Set(slice, "_freq", mhz);
        Set(slice, "_demodMode", mode);
        Set(slice, "_active", !transmit);
        Set(slice, "_isTransmitSlice", transmit);
        return slice;
    }

    /// <summary>The settings an audio transmit stage records, read the moment it is
    /// recorded, through the host's own reader.</summary>
    private IReadOnlyList<RecordedSetting> Recorded() =>
        TransmitSettingProbes.Build(FixerEvidenceKit.Readers(() => _rig)).CaptureFor(TransmitStageSet.InjectedTransmit);

    private static RecordedSetting Of(IReadOnlyList<RecordedSetting> recorded, string key) =>
        recorded.Single(s => s.Key == key);

    private static string Words(RecordedSetting s) => string.IsNullOrEmpty(s.Said) ? s.Value : s.Said;

    private string LiveWords() => Radios.ChainChecks.TxPowerPhrasing.Setting(20, _rig.TransmitPowerWordsScale());

    [Fact]
    public void Transmitting_AM_beside_a_receive_slice_in_USB_records_AM_and_says_a_percent_as_the_live_words_do()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // The split is real: unkeyed, the rig's Mode is the receive slice's.
        Assert.False(_rig.Transmit);
        Assert.Equal("USB", _rig.Mode);
        Assert.Equal("20 percent", LiveWords());

        var recorded = Recorded();
        Assert.Equal("AM", Of(recorded, TransmitSettingProbes.Mode).Value);
        Assert.Equal("20 watts", Of(recorded, TransmitSettingProbes.RfPower).Value);   // stored as always
        Assert.Equal("20 percent", Words(Of(recorded, TransmitSettingProbes.RfPower)));
        Assert.Equal(LiveWords(), Words(Of(recorded, TransmitSettingProbes.RfPower)));
    }

    [Fact]
    public void Transmitting_USB_beside_a_receive_slice_in_AM_records_USB_and_says_the_watts()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Set(_transmit, "_demodMode", "USB");
        Set(_receive, "_demodMode", "AM");
        Set(_rig, "_RXMode", "AM");
        Assert.Equal("AM", _rig.Mode);
        Assert.Equal("100 watts", LiveWords());

        var recorded = Recorded();
        Assert.Equal("USB", Of(recorded, TransmitSettingProbes.Mode).Value);
        Assert.Equal("100 watts", Words(Of(recorded, TransmitSettingProbes.RfPower)));
        Assert.Equal(LiveWords(), Words(Of(recorded, TransmitSettingProbes.RfPower)));
    }

    [Fact]
    public void The_band_is_the_transmit_slices_on_6_meters_with_the_receive_slice_on_HF()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Set(_transmit, "_demodMode", "USB");
        Set(_transmit, "_freq", 50.125);
        Assert.Equal("40 watts", LiveWords());

        var recorded = Recorded();
        Assert.Equal("50.125 MHz", Of(recorded, TransmitSettingProbes.Frequency).Value);
        Assert.Equal("40 watts", Words(Of(recorded, TransmitSettingProbes.RfPower)));
    }

    /// <summary>XIT moves where the slice transmits (#1194). Past the top of 10 meters the
    /// band is not one the published figures name, so the live words say a percent; the
    /// record says the same, though the frequency it stores (and compares) is still the
    /// dial, as every record has stored it.</summary>
    [Fact]
    public void A_placement_moved_off_the_band_by_XIT_is_said_as_the_live_words_say_it_and_the_dial_is_still_stored()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Set(_transmit, "_demodMode", "USB");
        Set(_transmit, "_freq", 29.695);
        Set(_transmit, "_xitOn", true);
        Set(_transmit, "_xitFreq", 10_000);
        Assert.Equal("20 percent", LiveWords());

        var recorded = Recorded();
        Assert.Equal("29.695 MHz", Of(recorded, TransmitSettingProbes.Frequency).Value);
        Assert.Equal("20 percent", Words(Of(recorded, TransmitSettingProbes.RfPower)));

        // Control: XIT off, the same dial is on HF, and both say the watts.
        Set(_transmit, "_xitOn", false);
        Assert.Equal("100 watts", LiveWords());
        Assert.Equal("100 watts", Words(Of(Recorded(), TransmitSettingProbes.RfPower)));
    }
}
