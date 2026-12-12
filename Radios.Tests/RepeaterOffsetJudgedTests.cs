#nullable enable

using System;
using System.Linq;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// #1288 step 5 (#1207): the band lockout and the 60 m rule judge the frequency
/// the radio really transmits on, now that Home's Offset field and a memory
/// recall set the offset. The judge (<see cref="FlexBase.TransmitSliceSignal"/>)
/// already carried the slice's transmit offset and XIT from junk box batch 23;
/// these tests drive it through the offset this app now sets, end to end into
/// <see cref="TransmitRules.Judge"/>.
/// </summary>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class RepeaterOffsetJudgedTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(RepeaterOffsetJudgedTests));
    public void Dispose() => _scope.Dispose();

    /// <summary>The fixture's transmit slice (1, selected and transmitting) at
    /// <paramref name="mhz"/> in FM, with the offset set from Home.</summary>
    private static RadioCase TransmittingFm(double mhz, FlexBase.OffsetDirections direction, string status = "")
    {
        var c = new RadioCase();
        VendorRadioFixture.SetFrequencyCache(c.Tx, mhz);
        c.F.Vendor.Status(("slice 1 mode=FM " + status).Trim());
        c.F.Rig.SetRepeaterOffset(direction);
        while (c.F.Rig.q.Count > 0) c.F.Rig.RunQueuedItem(c.F.Rig.q.Dequeue());
        return c;
    }

    private static TransmitVerdict Judged(RadioCase c)
    {
        var license = new LicenseConfig { LicenseClass = HamBands.Bands.Licenses.technition, Country = "US", TxLockout = true };
        return TransmitRules.Judge(license, c.F.Rig.TransmitSliceSignal(), 0, 0, 0, sixtyMeterRule: true, out _, out _, out _);
    }

    [Fact]
    public void An_offset_set_on_Home_is_the_frequency_judged()
    {
        using var c = TransmittingFm(146.34, FlexBase.OffsetDirections.plus);    // 2 m, 600 kHz by default
        Assert.Equal(146_940_000UL, c.F.Rig.TransmitSliceSignal()!.Value.Hz);
        using var d = TransmittingFm(146.94, FlexBase.OffsetDirections.minus);
        Assert.Equal(146_340_000UL, d.F.Rig.TransmitSliceSignal()!.Value.Hz);
    }

    [Fact]
    public void An_offset_that_carries_the_signal_off_the_band_is_refused()
    {
        // 147.9 MHz is inside 2 m; plus 600 kHz transmits on 148.5, outside it.
        using var simplex = TransmittingFm(147.9, FlexBase.OffsetDirections.off);
        Assert.True(Judged(simplex).IsAllowed);                                   // control: the slice's own frequency is allowed
        using var plus = TransmittingFm(147.9, FlexBase.OffsetDirections.plus);
        Assert.False(Judged(plus).IsAllowed);
        using var minus = TransmittingFm(147.9, FlexBase.OffsetDirections.minus);
        Assert.True(Judged(minus).IsAllowed);                                     // 147.3, inside
    }

    [Fact]
    public void XIT_and_the_offset_add()
    {
        using var c = TransmittingFm(29.62, FlexBase.OffsetDirections.minus, "xit_on=1 xit_freq=1000");   // 10 m, 100 kHz
        Assert.Equal(29_521_000UL, c.F.Rig.TransmitSliceSignal()!.Value.Hz);
    }

    /// <summary>
    /// Repair 1, B2: at 147.900 with a +600 memory recalled, the radio
    /// transmits on 148.500, outside 2 m, and a Technician is refused. The
    /// radio here answers as the 8600 did (reading 1): it never echoes our
    /// write, the apply reports the memory's direction and size with the
    /// slice's OLD transmit offset, and a stale line can follow the recall.
    /// </summary>
    [Fact]
    public void A_recalled_repeater_memory_is_judged_where_the_radio_will_transmit()
    {
        using var k = new RepeaterOffsetRadio(147.9);
        Assert.True(Judged(k.C).IsAllowed);                                       // control: simplex, 147.9, allowed
        k.RecallByKeys(k.Memory(3, RepeaterOffsetRadio.Up600));
        Assert.Equal(148_500_000UL, k.C.F.Rig.TransmitSliceSignal()!.Value.Hz);
        Assert.False(Judged(k.C).IsAllowed);

        // The apply's pre-apply offset arriving late does not leave the judge on 147.9.
        k.C.F.Vendor.Status("slice 1 " + RepeaterOffsetRadio.Up600 + " tx_offset_freq=0.000000");
        k.Drain();
        Assert.Equal(148_500_000UL, k.C.F.Rig.TransmitSliceSignal()!.Value.Hz);
        Assert.False(Judged(k.C).IsAllowed);
    }
}
