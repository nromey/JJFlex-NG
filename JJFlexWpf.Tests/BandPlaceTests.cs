using System.Globalization;
using System.IO;
using System.Reflection;
using HamBands;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1543, ruled by Noel 2026-12-27: a band change goes back to the last place
/// on that band, in the mode used there. Until then it looked for the new band
/// under the mode being left, missed, went to mid-band, and the next change
/// saved mid-band over the real place.
/// </summary>
/// <remarks>
/// Windowless: <see cref="TuningDoorTargetTests.Station"/>'s uninitialized
/// window and vendored radio on a transport that writes nowhere. The radio's
/// own choice of mode for a band is played by hand, as the 8600 sends it: a
/// slice status that arrives after the tune.
/// </remarks>
public sealed class BandPlaceTests : IDisposable
{
    private readonly TuningDoorTargetTests.Station _s;

    public BandPlaceTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _s = new TuningDoorTargetTests.Station(split: false);
        _s.Tuning.BandMemoryEnabled = true;
        _s.Tuning.BandMem = new BandMemory();
        On(21_195_000, "USB");
    }

    public void Dispose() => _s.Dispose();

    private BandMemory Memory => _s.Tuning.BandMem!;

    /// <summary>The operator tunes to a place of his own.</summary>
    private void On(ulong hz, string mode)
    {
        _s.Rig.RXFrequency = hz;
        _s.RunQueue();
        RadioReportsMode(mode);
    }

    private void RadioReportsMode(string mode)
    {
        try { _s.Slices[0].StatusUpdate("mode=" + mode); }
        catch (Exception) { /* the fixture has no filter adapter; the caches are written first */ }
    }

    private (Bands.BandNames Band, string Mode, ulong Hz)[] Remembered(Bands.BandNames band) =>
        Memory.Entries.Where(e => e.Band == band).Select(e => (e.Band, e.Mode, e.Frequency)).ToArray();

    /// <summary>The last frequency asked of the radio, and the mode asked after it, if one was.</summary>
    private (ulong Hz, string? Mode) LastAsked()
    {
        _s.RunQueue();
        string[] lines;
        lock (_s.R.Transport.Written) lines = _s.R.Transport.Written.ToArray();
        ulong hz = 0;
        string? mode = null;
        foreach (string wire in lines)
        {
            string line = wire.Substring(wire.IndexOf('|') + 1).Trim();
            if (line.StartsWith("slice tune 0 ", StringComparison.Ordinal))
            {
                hz = (ulong)Math.Round(double.Parse(line.Split(' ')[3], CultureInfo.InvariantCulture) * 1_000_000d);
                mode = null;
            }
            else if (line.StartsWith("slice set 0 mode=", StringComparison.Ordinal)) mode = line.Substring(17);
        }
        return (hz, mode);
    }

    [Fact]
    public void From_USB_on_15_to_80_left_in_LSB_goes_back_to_that_place_in_LSB()
    {
        Memory.SetFrequency(Bands.BandNames.m80, "LSB", 3_828_000);
        _s.Tuning.BandJump(Bands.BandNames.m80);
        Assert.Equal((3_828_000UL, "LSB"), LastAsked());
    }

    [Fact]
    public void From_LSB_on_40_to_80_left_in_LSB_goes_back_to_that_place()
    {
        On(7_150_000, "LSB");
        Memory.SetFrequency(Bands.BandNames.m80, "LSB", 3_828_000);
        _s.Tuning.BandJump(Bands.BandNames.m80);
        Assert.Equal(3_828_000UL, LastAsked().Hz);
    }

    /// <summary>
    /// The radio's own choice for 80 is LSB. FlexLib's cache still says USB when
    /// the remembered USB is asked for, and its setter would send nothing.
    /// </summary>
    [Fact]
    public void A_remembered_mode_the_radio_would_not_choose_is_still_asked_for()
    {
        Memory.SetFrequency(Bands.BandNames.m80, "USB", 3_828_000);
        _s.Tuning.BandJump(Bands.BandNames.m80);
        Assert.Equal((3_828_000UL, "USB"), LastAsked());
    }

    [Fact]
    public void The_place_left_replaces_the_one_remembered_in_another_mode()
    {
        Memory.SetFrequency(Bands.BandNames.m15, "CW", 21_050_000);
        _s.Tuning.BandJump(Bands.BandNames.m20);
        Assert.Equal(new[] { (Bands.BandNames.m15, "USB", 21_195_000UL) }, Remembered(Bands.BandNames.m15));
    }

    [Fact]
    public void A_default_arrival_passed_through_is_not_saved_as_a_place()
    {
        _s.Tuning.BandJump(Bands.BandNames.m80);    // nothing remembered: mid-band
        RadioReportsMode("LSB");
        _s.Tuning.BandJump(Bands.BandNames.m20);
        Assert.Empty(Remembered(Bands.BandNames.m80));
    }

    /// <summary>
    /// The held pass of 2026-12-27 08:53: 80 is left before the radio's LSB
    /// arrives, so the only mode to read is the one from 15 metres.
    /// </summary>
    [Fact]
    public void A_fast_pass_keeps_every_place_though_the_radio_s_mode_is_late()
    {
        Memory.SetFrequency(Bands.BandNames.m80, "LSB", 3_828_000);
        Memory.SetFrequency(Bands.BandNames.m160, "LSB", 1_900_000);
        Memory.SetFrequency(Bands.BandNames.m40, "LSB", 7_150_000);
        foreach (var band in new[] { Bands.BandNames.m40, Bands.BandNames.m80, Bands.BandNames.m160 })
            _s.Tuning.BandJump(band);
        RadioReportsMode("LSB");
        _s.Tuning.BandJump(Bands.BandNames.m80);

        Assert.Equal((3_828_000UL, "LSB"), LastAsked());
        Assert.Equal(new[] { (Bands.BandNames.m80, "LSB", 3_828_000UL) }, Remembered(Bands.BandNames.m80));
        Assert.Equal(new[] { (Bands.BandNames.m40, "LSB", 7_150_000UL) }, Remembered(Bands.BandNames.m40));
    }

    [Fact]
    public void A_mode_chosen_after_the_arrival_is_the_place_left()
    {
        Memory.SetFrequency(Bands.BandNames.m80, "LSB", 3_828_000);
        _s.Tuning.BandJump(Bands.BandNames.m80);
        _s.RunQueue();
        _s.Main.AskRadioForMode(() => _s.Rig.Mode = "CW");
        _s.RunQueue();
        _s.Tuning.BandJump(Bands.BandNames.m20);
        Assert.Equal(new[] { (Bands.BandNames.m80, "CW", 3_828_000UL) }, Remembered(Bands.BandNames.m80));
    }

    [Fact]
    public void Sixty_meters_goes_back_to_its_channel_in_the_mode_left_there()
    {
        On(7_030_000, "CW");
        Memory.SetFrequency(Bands.BandNames.m60, "USB", 5_346_500);
        _s.Tuning.BandJump(Bands.BandNames.m60);
        Assert.Equal((5_346_500UL, "USB"), LastAsked());
    }

    /// <summary>
    /// In split with the transmit frequency shown, the jump tunes the transmit
    /// slice, so 60 metres corrects that slice's mode and leaves the receive
    /// slice's alone.
    /// </summary>
    [Fact]
    public void Sixty_meters_corrects_the_mode_of_the_slice_it_tuned()
    {
        using var split = new TuningDoorTargetTests.Station(split: true);
        SetMode(split, 0, "CW");
        SetMode(split, 1, "LSB");
        split.Tuning.BandJump(Bands.BandNames.m60);
        split.RunQueue();
        string[] asked = Asked(split);
        Assert.Contains(asked, l => l.StartsWith("slice tune 1 ", StringComparison.Ordinal));
        Assert.Contains("slice set 1 mode=USB", asked);
        Assert.DoesNotContain(asked, l => l.StartsWith("slice set 0 mode=", StringComparison.Ordinal));
        Assert.Equal("CW", split.Slices[0].DemodMode);
    }

    /// <summary>The slice is locked between the press and the send: the tune is refused, and the mode does not follow it.</summary>
    [Fact]
    public void A_refused_tune_takes_its_mode_with_it()
    {
        Memory.SetFrequency(Bands.BandNames.m80, "LSB", 3_828_000);
        _s.Tuning.BandJump(Bands.BandNames.m80);
        _s.Lock(0);
        _s.RunQueue();
        Assert.DoesNotContain(Asked(_s), l => l.Contains("mode=LSB", StringComparison.Ordinal));
    }

    /// <summary>The slice is replaced between the press and the send: the mode reaches neither it nor the one in its place.</summary>
    [Fact]
    public void A_mode_does_not_reach_a_slice_that_has_gone()
    {
        Memory.SetFrequency(Bands.BandNames.m80, "LSB", 3_828_000);
        _s.Tuning.BandJump(Bands.BandNames.m80);
        _s.Replace(0, 21.195);
        _s.RunQueue();
        Assert.DoesNotContain(Asked(_s), l => l.Contains("mode=LSB", StringComparison.Ordinal));
    }

    private static void SetMode(TuningDoorTargetTests.Station station, int slice, string mode) =>
        typeof(Flex.Smoothlake.FlexLib.Slice).GetField("_demodMode", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(station.Slices[slice], mode);

    private static string[] Asked(TuningDoorTargetTests.Station station)
    {
        lock (station.R.Transport.Written)
            return station.R.Transport.Written.Select(w => w.Substring(w.IndexOf('|') + 1).Trim()).ToArray();
    }

    /// <summary>Two modes for one band, as the shipped file could hold: the operator's own, from 2026-12-27.</summary>
    [Theory]
    [InlineData("LSB\" Frequency=\"3828000", "USB\" Frequency=\"3750000")]
    [InlineData("USB\" Frequency=\"3750000", "LSB\" Frequency=\"3828000")]
    public void An_old_file_with_two_modes_on_one_band_loads_and_finds_the_real_place(string first, string second)
    {
        string dir = Path.Combine(Path.GetTempPath(), "jjflex-bandplace-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "Test_Op_bandMemory.xml"),
                "<?xml version=\"1.0\"?>\r\n<BandMemory><Entries>"
                + "<BandModeEntry Band=\"m80\" Mode=\"" + first + "\" />"
                + "<BandModeEntry Band=\"m80\" Mode=\"" + second + "\" />"
                + "</Entries></BandMemory>\r\n");
            _s.Tuning.BandMem = BandMemory.Load(dir, "Test_Op");
            _s.Tuning.BandJump(Bands.BandNames.m80);
            Assert.Equal((3_828_000UL, "LSB"), LastAsked());
        }
        finally { Directory.Delete(dir, true); }
    }
}
