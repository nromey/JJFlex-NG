#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using Radios.Speech;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// The power caps on a real FlexBase over the vendored radio: the setter
/// chokepoint, the hold's wiring to the radio's own reports, and Dummy Load
/// mode as a ceiling. What reaches the wire is read from the fake transport.
/// </summary>
/// <remarks>
/// The radio property handler is subscribed the way the ATU tests do it, so a
/// status line takes the production path: FlexLib parses it, raises its change,
/// and <c>radioPropertyChangedHandler</c> runs. Queued writes are run by
/// <see cref="Drain"/>, as the command loop would.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class PowerHoldRigTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(PowerHoldRigTests));
    private readonly RadioCase _c;
    private readonly LicenseConfig _license = new() { Country = "US", EnforceTxRules = true, TxLockout = false };
    private readonly List<string> _said = new();
    private long _now = 100_000;
    private long? _scheduled;
    /// <summary>This rig's speech verbosity, through the hold's seam, so these tests
    /// never read or move the process-wide setting (repair round 7, item 1).</summary>
    private VerbosityLevel _verbosity = VerbosityLevel.Chatty;

    public PowerHoldRigTests()
    {
        // A well-formed serial, so this radio's 60 m figures can be saved (B2 piece 8c).
        var digits = new Random();
        _c = new RadioCase(string.Join("-", Enumerable.Range(0, 4).Select(_ => digits.Next(0, 10000).ToString("0000"))));
        var radio = _c.F.Vendor.Radio;
        var binding = new ObservationBindingFor(radio).Binding;
        var handler = typeof(FlexBase).GetMethod("radioPropertyChangedHandler", BindingFlags.Instance | BindingFlags.NonPublic)!;
        radio.PropertyChanged += (s, e) => handler.Invoke(_c.F.Rig, new object[] { s!, e, binding });
        _c.F.Rig.Callouts.OperatorLicense = () => _license;
        _c.F.Rig.TransmitHoldClock = () => _now;
        _c.F.Rig.TransmitHoldScheduleForTests = at => _scheduled = at;
        _c.F.Rig.TransmitHoldSaid += s => _said.Add(s);
        _c.F.Rig.TransmitHoldAdmitsForTests = level => (int)level <= (int)_verbosity;
        // The radio reports its powers: now they are readings, not placeholders.
        _c.F.Vendor.Status("transmit rfpower=100 tunepower=10");
        Drain();
        _c.F.Vendor.Transport.Written.Clear();
    }

    public void Dispose()
    {
        _c.Dispose();
        _scope.Dispose();
    }

    private void Drain()
    {
        while (_c.F.Rig.q.Count > 0) if (_c.F.Rig.q.Dequeue().Item is FlexBase.FunctionDel action) action();
    }

    private void TransmitSliceTo(double mhz, string mode = "USB")
    {
        VendorRadioFixture.SetFrequencyCache(_c.Tx, mhz);
        Field(_c.Tx, "_demodMode", mode);
    }

    private IEnumerable<string> PowerCommands => _c.F.Vendor.Transport.Commands
        .Where(c => c.StartsWith("transmit set rfpower=", StringComparison.Ordinal)
                 || c.StartsWith("transmit set tunepower=", StringComparison.Ordinal));

    private static int Value(string command) => int.Parse(command[(command.IndexOf('=') + 1)..]);

    // ---- the setter chokepoint ----

    [Fact]
    public void A_write_above_the_segment_cap_is_written_at_the_cap()
    {
        TransmitSliceTo(5.357);
        _c.F.Rig.XmitPower = 100;
        _c.F.Rig.TunePower = 10;
        Drain();
        Assert.Contains("transmit set rfpower=9", PowerCommands);
        Assert.Contains("transmit set tunepower=9", PowerCommands);
        Assert.DoesNotContain(PowerCommands, c => Value(c) > 9);
    }

    [Fact]
    public void Off_60_metres_the_chokepoint_writes_what_was_asked()
    {
        TransmitSliceTo(14.2);
        _c.F.Vendor.Status("transmit rfpower=50");
        Drain();
        _c.F.Rig.XmitPower = 100;
        Drain();
        Assert.Contains("transmit set rfpower=100", PowerCommands);
    }

    [Fact]
    public void Dummy_load_released_in_the_segment_never_writes_above_the_cap()
    {
        // Engaged on 20 m at 100 W, moved into the segment, released.
        TransmitSliceTo(14.2);
        _c.F.Rig.DummyLoadMode = true;
        Drain();
        Assert.Contains("transmit set rfpower=0", PowerCommands);
        TransmitSliceTo(5.357);
        _c.F.Vendor.Transport.Written.Clear();
        _c.F.Rig.DummyLoadMode = false;
        Drain();
        Assert.Contains("transmit set rfpower=9", PowerCommands);
        Assert.DoesNotContain(PowerCommands, c => Value(c) > 9);
    }

    [Fact]
    public void The_box_off_lets_the_chokepoint_write_what_was_asked()
    {
        TransmitSliceTo(5.357);
        _license.EnforceTxRules = false;
        _c.F.Vendor.Status("transmit rfpower=50");
        Drain();
        Assert.Empty(PowerCommands);   // the box off: 50 in the segment is not lowered
        _c.F.Rig.XmitPower = 100;
        Drain();
        Assert.Contains("transmit set rfpower=100", PowerCommands);
    }

    // ---- the hold on the radio's own reports ----

    [Fact]
    public void An_unmarked_report_above_the_cap_is_lowered_with_no_door_asked()
    {
        // The VOX positive control: power is a standing setting, so the hold limits
        // whatever keys the radio, VOX and break-in included. No key-down judge is
        // asked on the way.
        int asked = 0;
        _c.F.Rig.Callouts.JudgeTransmitHere = _ => { asked++; return TransmitVerdict.Allowed; };
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit rfpower=100");
        Drain();
        Assert.Contains("transmit set rfpower=9", PowerCommands);
        Assert.Equal(0, asked);
        Assert.Single(_said);
    }

    [Fact]
    public void A_report_inside_a_write_of_ours_does_not_reach_the_hold()
    {
        TransmitSliceTo(5.357);
        var mark = typeof(FlexBase).GetMethod("OurPowerWrite", BindingFlags.Static | BindingFlags.NonPublic)!;
        using (((IDisposable)mark.Invoke(null, null)!))
            _c.F.Vendor.Status("transmit rfpower=100");
        Drain();
        Assert.Empty(PowerCommands);
        // Positive control: the same report unmarked is lowered.
        _c.F.Vendor.Status("transmit rfpower=99");
        Drain();
        Assert.Contains("transmit set rfpower=9", PowerCommands);
    }

    [Fact]
    public void The_hold_writes_as_the_app_not_as_the_operator()
    {
        TransmitSliceTo(5.357);
        int operatorChanges = 0;
        _c.F.Rig.OperatorChangedRadioSetting += _ => operatorChanges++;
        _c.F.Vendor.Status("transmit rfpower=100");
        Drain();
        Assert.Contains("transmit set rfpower=9", PowerCommands);
        Assert.Equal(0, operatorChanges);
    }

    [Fact]
    public void Leaving_puts_back_after_the_settle()
    {
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit rfpower=50");
        Drain();
        _c.F.Vendor.Status("transmit rfpower=9");   // the radio's echo of our write
        _c.F.Vendor.Transport.Written.Clear();
        TransmitSliceTo(14.2);
        _c.F.Rig.EvaluateTransmitHolds("test: left 60 m", null);
        Assert.NotNull(_scheduled);
        Drain();
        Assert.Empty(PowerCommands);
        _now = _scheduled!.Value;
        _c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain();
        Assert.Contains("transmit set rfpower=50", PowerCommands);
    }

    // ---- a transmit slice that arrives (repair round 1, item 6) ----

    /// <summary>
    /// At connect the radio answers <c>sub tx all</c> before <c>sub slice all</c>:
    /// the power report finds no transmit slice of ours, and then our transmit
    /// slice ARRIVES already on 60 m with its status parsed, so no property change
    /// fires. The arrival itself evaluates the hold.
    /// </summary>
    [Theory]
    [InlineData(5.357, true)]    // arrives in the segment: lowered
    [InlineData(14.2, false)]    // control: arrives on 20 m, nothing written
    public void Our_transmit_slice_arriving_on_60_metres_after_the_power_report_is_held(double mhz, bool held)
    {
        Field(_c.Tx, "_isTransmitSlice", false);
        _c.F.Vendor.Status("transmit rfpower=100");
        Drain();
        Assert.Empty(PowerCommands);   // no transmit slice yet: nothing to hold
        Slice arriving = _c.F.Vendor.NewSlice(2, RigOnVendorRadio.OurHandle, mhz, "USB");
        Field(arriving, "_isTransmitSlice", true);
        typeof(FlexBase).GetMethod("sliceAdded", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(_c.F.Rig, new object[] { arriving, new ObservationBindingFor(_c.F.Vendor.Radio).Binding });
        Drain();
        if (held) Assert.Equal(new[] { "transmit set rfpower=9", "transmit set tunepower=9" }, PowerCommands);   // tune was 10
        else Assert.Empty(PowerCommands);
    }

    // ---- a queued hold write asks again when it runs (repair round 1, item 6) ----

    [Fact]
    public void Power_changes_refused_before_the_queue_reaches_the_hold_write_stop_it()
    {
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit rfpower=100");          // decided: lower to 9, queued
        _c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=0");
        Drain();
        Assert.Empty(PowerCommands);
        Assert.DoesNotContain(_said, s => s.Contains("lowered", StringComparison.Ordinal));
    }

    [Fact]
    public void A_power_changed_by_the_radio_before_the_queue_reaches_the_hold_write_stops_it_silently()
    {
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit rfpower=100");          // decided: lower to 9, queued
        _c.F.Vendor.Status("transmit rfpower=5");            // something else lowered it first
        Drain();
        Assert.DoesNotContain("transmit set rfpower=9", PowerCommands);
        Assert.DoesNotContain(_said, s => s.Contains("lowered", StringComparison.Ordinal)
                                       || s.Contains("not being held", StringComparison.Ordinal));
        Assert.Equal(5, _c.F.Rig.XmitPower);
    }

    [Fact]
    public void Control_a_queued_hold_write_with_nothing_changed_goes_out()
    {
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit rfpower=100");
        _c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=1");
        Drain();
        Assert.Contains("transmit set rfpower=9", PowerCommands);
    }

    // ---- only what the radio accepted is claimed (repair round 1, item 4) ----

    private void RadioRefuses(string prefix)
    {
        var answer = _c.F.Vendor.Transport.CommandWritten;
        _c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith(prefix, StringComparison.Ordinal))
                _c.F.Vendor.Reply(_c.F.Vendor.LastSequence, 0x50000016, "refused");
            else answer!(command);
        };
    }

    [Fact]
    public void A_lowering_the_radio_refuses_is_not_claimed_and_the_backstop_still_sees_the_real_power()
    {
        // Codex's blocker 3: FlexLib's setter moved the cache to 9 before the radio
        // answered, so the hold said "lowered" and the backstop admitted a key at
        // the apparent 9 while the radio could still be at 100.
        RadioRefuses("transmit set rfpower");
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit rfpower=100");
        Drain();
        Assert.Contains("transmit set rfpower=9", PowerCommands);   // the hold did write
        Assert.Equal(100, _c.F.Rig.XmitPower);                       // and nothing claims it took
        Assert.Equal(100, _c.F.Vendor.Radio.RFPower);
        Assert.False(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
        Assert.DoesNotContain(_said, s => s.Contains("lowered", StringComparison.Ordinal));
        Assert.Single(_said, s => s.Contains("not being held", StringComparison.Ordinal));
    }

    [Fact]
    public void Control_a_lowering_the_radio_accepts_is_claimed_and_the_backstop_admits()
    {
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit rfpower=100");
        Drain();
        Assert.Equal(9, _c.F.Rig.XmitPower);
        Assert.True(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
        Assert.Single(_said, s => s.Contains("lowered", StringComparison.Ordinal));
    }

    [Fact]
    public void A_lowering_the_radio_never_answers_is_not_claimed()
    {
        _c.F.Rig.RestoreWriteWait = TimeSpan.FromMilliseconds(100);
        var answer = _c.F.Vendor.Transport.CommandWritten;
        _c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (!command.StartsWith("transmit set rfpower", StringComparison.Ordinal)) answer!(command);
        };
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit rfpower=100");
        Drain();
        var until = DateTime.UtcNow.AddSeconds(5);
        while (_said.Count == 0 && DateTime.UtcNow < until) System.Threading.Thread.Sleep(10);
        Assert.Equal(100, _c.F.Rig.XmitPower);
        Assert.Single(_said, s => s.Contains("not being held", StringComparison.Ordinal));
    }

    [Fact]
    public void Dummy_load_engaged_against_a_refusing_radio_says_the_real_power_not_held()
    {
        RadioRefuses("transmit set");
        TransmitSliceTo(14.2);
        _c.F.Rig.DummyLoadMode = true;
        Drain();
        Assert.Equal(100, _c.F.Rig.XmitPower);
        Assert.Single(_said, s => s.Contains("could not keep the power down", StringComparison.Ordinal)
                               && s.Contains("Transmit power is at 100 watts", StringComparison.Ordinal)
                               && s.Contains("Tune power is at 10 watts", StringComparison.Ordinal));
    }

    [Fact]
    public void A_dropped_connection_forgets_what_the_hold_took()
    {
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit rfpower=50");
        Drain();
        Assert.Contains("transmit set rfpower=9", PowerCommands);
        // The connection drops (ForgetPowerReports runs at connect, retry and drop).
        typeof(FlexBase).GetMethod("ForgetPowerReports", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_c.F.Rig, null);
        _c.F.Vendor.Status("transmit rfpower=9");
        _c.F.Vendor.Transport.Written.Clear();
        TransmitSliceTo(14.2);
        _c.F.Rig.EvaluateTransmitHolds("test: left 60 m", null);
        _now += HoldSlot<int>.SettleMs;
        _c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain();
        Assert.Empty(PowerCommands);
    }

    [Fact]
    public void No_transmit_slice_of_ours_leaves_everything_alone()
    {
        Field(_c.Tx, "_isTransmitSlice", false);
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit rfpower=100");
        Drain();
        Assert.Empty(PowerCommands);
    }

    [Fact]
    public void Power_changes_not_allowed_writes_nothing_and_says_so_once()
    {
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=0");
        _c.F.Vendor.Status("transmit rfpower=100");
        _c.F.Vendor.Status("transmit rfpower=100");
        Drain();
        Assert.Empty(PowerCommands);
        Assert.Single(_said);
        // Allowed again: lowered at once.
        _c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=1");
        Drain();
        Assert.Contains("transmit set rfpower=9", PowerCommands);
    }

    [Fact]
    public void On_an_Aurora_the_segment_cap_is_written_in_its_own_units()
    {
        Property(_c.F.Vendor.Radio, "Model", "AU-520");
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit rfpower=40");
        Drain();
        // 9 W of 500 is 1.8 units, rounded down to 1 (5 W).
        Assert.Contains("transmit set rfpower=1", PowerCommands);
        Assert.Contains(_said, s => s.Contains("5 watts", StringComparison.Ordinal));
    }

    [Fact]
    public void A_reported_PA_maximum_above_the_model_raises_the_scale()
    {
        _c.F.Vendor.Status("transmit max_internal_pa_power=200");
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit rfpower=100");
        Drain();
        // 9 W of 200 is 4.5 units, rounded down to 4.
        Assert.Contains("transmit set rfpower=4", PowerCommands);
    }

    // ---- the words scale (repair round 9): what a setting is in watts on the transmit band ----

    [Fact]
    public void On_an_Aurora_the_words_take_the_transmit_bands_maximum_and_the_caps_scale_stays_HF()
    {
        Property(_c.F.Vendor.Radio, "Model", "AU-510");
        TransmitSliceTo(50.125);
        Assert.Equal(200, _c.F.Rig.TransmitPowerWordsScale().MaxWatts);
        Assert.Equal(500, _c.F.Rig.CurrentPowerScale().MaxWatts);   // the caps' scale, untouched
        TransmitSliceTo(14.2);
        Assert.Equal(500, _c.F.Rig.TransmitPowerWordsScale().MaxWatts);
    }

    /// <summary>
    /// Repair round 10, repair 1 (ruled by Noel 2026-12-17: the published figures only).
    /// Both Codex re-checks of round 9: a PA maximum report was filed under the band the
    /// transmit slice was on as it arrived, and FlexLib does not promise the slice's
    /// frequency is parsed first, so the HF report of a band change could be filed under
    /// 6 meters and raise the words there to 500 W. A report no longer feeds the words
    /// at all; the caps' own scale still takes it.
    /// </summary>
    [Fact]
    public void A_PA_maximum_report_on_6_meters_does_not_raise_the_words_above_the_published_200_watts()
    {
        Property(_c.F.Vendor.Radio, "Model", "AU-510");
        TransmitSliceTo(50.125);
        _c.F.Vendor.Status("transmit max_internal_pa_power=500");   // HF's report, filed as the slice reads 6 m
        PowerWordsScale six = _c.F.Rig.TransmitPowerWordsScale();
        Assert.Equal(200, six.MaxWatts);
        Assert.Equal("40 watts", Radios.ChainChecks.TxPowerPhrasing.Setting(20, six));
        Assert.Equal("Aurora 200 W on 6 m", six.Source);
        _c.F.Vendor.Status("transmit max_internal_pa_power=600");
        Assert.Equal(200, _c.F.Rig.TransmitPowerWordsScale().MaxWatts);
        Assert.Equal(600, _c.F.Rig.CurrentPowerScale().MaxWatts);   // the caps' scale takes the report, as before
    }

    [Fact]
    public void A_PA_maximum_report_on_HF_neither_raises_nor_lowers_the_published_500_watts()
    {
        Property(_c.F.Vendor.Radio, "Model", "AU-510");
        TransmitSliceTo(14.2);
        _c.F.Vendor.Status("transmit max_internal_pa_power=600");
        Assert.Equal(500, _c.F.Rig.TransmitPowerWordsScale().MaxWatts);
        _c.F.Vendor.Status("transmit max_internal_pa_power=200");   // 6 meters' report, filed as the slice reads HF
        Assert.Equal(500, _c.F.Rig.TransmitPowerWordsScale().MaxWatts);
        TransmitSliceTo(50.125);
        Assert.Equal(200, _c.F.Rig.TransmitPowerWordsScale().MaxWatts);
    }

    /// <summary>Repair round 10, repair 2: the words follow the transmit slice's mode,
    /// so an Aurora in AM is said as a percent on HF and on 6 meters, and USB beside it
    /// in the published watts (<see cref="AuroraAmPowerWordsTests"/>).</summary>
    [Fact]
    public void On_an_Aurora_in_AM_the_transmit_words_are_a_percent_on_HF_and_6_meters_and_USB_stays_in_watts()
    {
        Property(_c.F.Vendor.Radio, "Model", "AU-510");
        TransmitSliceTo(14.2, "AM");
        Assert.Equal("20 percent", Radios.ChainChecks.TxPowerPhrasing.Setting(20, _c.F.Rig.TransmitPowerWordsScale()));
        TransmitSliceTo(50.125, "AM");
        Assert.Equal("20 percent", Radios.ChainChecks.TxPowerPhrasing.Setting(20, _c.F.Rig.TransmitPowerWordsScale()));
        TransmitSliceTo(50.125, "USB");
        Assert.Equal("40 watts", Radios.ChainChecks.TxPowerPhrasing.Setting(20, _c.F.Rig.TransmitPowerWordsScale()));
        TransmitSliceTo(14.2, "USB");
        Assert.Equal("100 watts", Radios.ChainChecks.TxPowerPhrasing.Setting(20, _c.F.Rig.TransmitPowerWordsScale()));
    }

    /// <summary>
    /// Repair round 10, repair 2, the caps in AM on an Aurora: the class cap writes the
    /// same setting in AM as in USB (200 W of 500 is 40), because the caps' scale does
    /// not read the mode. Where the setting is rescaled to the AM output, as measured on
    /// the bench 8600 (register #608), 40 gives a peak of 200 W and a carrier of 50 W:
    /// at the limit, never above it. Whether an Aurora rescales is not measured; this
    /// pins what the code does so that question has one place to land.
    /// </summary>
    [Fact]
    public void On_an_Aurora_the_class_cap_writes_the_same_setting_in_AM_as_in_USB()
    {
        Property(_c.F.Vendor.Radio, "Model", "AU-510");
        _license.LicenseClass = HamBands.Bands.Licenses.technition;
        _license.TxLockout = true;
        TransmitSliceTo(28.4, "AM");
        _c.F.Vendor.Status("transmit rfpower=100");
        Drain();
        Assert.Contains("transmit set rfpower=40", PowerCommands);
        Assert.Equal(_c.F.Rig.CurrentPowerScale(), PowerScale.For("AU-510", null));
    }

    [Fact]
    public void On_an_Aurora_with_no_transmit_slice_of_ours_the_words_do_not_guess_the_watts()
    {
        Property(_c.F.Vendor.Radio, "Model", "AU-510");
        Field(_c.Tx, "_isTransmitSlice", false);
        PowerWordsScale none = _c.F.Rig.TransmitPowerWordsScale();
        Assert.False(none.Known);
        Assert.Equal("20 percent", Radios.ChainChecks.TxPowerPhrasing.Setting(20, none));
    }

    [Fact]
    public void Control_a_100_watt_radio_says_a_setting_as_its_own_watts_on_6_meters_and_with_no_transmit_slice()
    {
        TransmitSliceTo(50.125);
        Assert.Equal(100, _c.F.Rig.TransmitPowerWordsScale().MaxWatts);
        Field(_c.Tx, "_isTransmitSlice", false);
        Assert.Equal(100, _c.F.Rig.TransmitPowerWordsScale().MaxWatts);
    }

    [Fact]
    public void Dummy_load_mode_is_held_after_band_memory_brings_power_back()
    {
        TransmitSliceTo(14.2);
        _c.F.Rig.DummyLoadMode = true;
        Drain();
        _c.F.Vendor.Status("transmit rfpower=0 tunepower=0");
        _c.F.Vendor.Transport.Written.Clear();
        // A band change: the radio's band memory restores that band's stored power.
        TransmitSliceTo(7.2, "LSB");
        _c.F.Vendor.Status("transmit rfpower=100 tunepower=10");
        Drain();
        Assert.Contains("transmit set rfpower=0", PowerCommands);
        Assert.Contains("transmit set tunepower=0", PowerCommands);
    }

    [Fact]
    public void Turning_the_rules_box_off_never_releases_dummy_load_mode()
    {
        TransmitSliceTo(14.2);
        _c.F.Rig.DummyLoadMode = true;
        Drain();
        _license.EnforceTxRules = false;
        _license.TxLockout = false;
        _c.F.Rig.ReevaluateTransmitHolds("test: both boxes off");
        Assert.True(_c.F.Rig.DummyLoadMode);
        _c.F.Vendor.Transport.Written.Clear();
        _c.F.Vendor.Status("transmit rfpower=100");
        Drain();
        Assert.Contains("transmit set rfpower=0", PowerCommands);
    }

    // ---- Settings re-evaluating the holds (B2 piece 8c) ----

    private void SegmentHeldFrom80()
    {
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit rfpower=80 tunepower=5");
        Drain();
        Assert.Contains("transmit set rfpower=9", PowerCommands);
        _c.F.Vendor.Transport.Written.Clear();
        _said.Clear();
    }

    private void SaveSegmentFigure(int? watts)
    {
        Assert.True(RadioConfig.Update(_c.F.Vendor.Radio.Serial, cfg => cfg.SixtyMeterSegmentCapWatts = watts));
        _c.F.Rig.ReevaluateTransmitHolds("test: the segment figure saved");
        Drain();
    }

    [Fact]
    public void A_higher_segment_figure_saved_while_staying_in_the_segment_is_not_written()
    {
        SegmentHeldFrom80();
        SaveSegmentFigure(15);
        Assert.Empty(PowerCommands);
        Assert.Empty(_said);
    }

    [Fact]
    public void Control_a_lower_segment_figure_saved_while_staying_there_is_held_at_once()
    {
        SegmentHeldFrom80();
        SaveSegmentFigure(5);
        Assert.Contains("transmit set rfpower=5", PowerCommands);
        Assert.DoesNotContain(PowerCommands, c => c.StartsWith("transmit set tunepower=", StringComparison.Ordinal));   // 5 already
        Assert.Single(_said);
    }

    /// <summary>Repair round 2, item 16: Codex found that clearing the segment
    /// figure while staying there wrote 80 back at once, against the ruling that a
    /// figure raised in place gives nothing back. Clearing is raising: held until a move.</summary>
    [Fact]
    public void A_segment_figure_cleared_while_staying_in_the_segment_gives_nothing_back()
    {
        SegmentHeldFrom80();
        SaveSegmentFigure(null);
        // Not at once, and not after settles either (two, so a hold that lost the
        // place on the first and started waiting would put back on the second).
        for (int i = 0; i < 2; i++)
        {
            _now += HoldSlot<int>.SettleMs;
            _c.F.Rig.EvaluateTransmitHolds("test: a settle in place", null);
            Drain();
        }
        Assert.Empty(PowerCommands);
        Assert.Empty(_said);
        // Then a move off 60 meters gives back what the hold took.
        TransmitSliceTo(14.2);
        _c.F.Rig.EvaluateTransmitHolds("test: off 60 meters", null);
        _now += HoldSlot<int>.SettleMs;
        _c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain();
        Assert.Contains("transmit set rfpower=80", PowerCommands);
    }

    [Fact]
    public void Control_turning_the_rules_box_off_in_the_segment_still_gives_power_back()
    {
        SegmentHeldFrom80();
        _license.EnforceTxRules = false;
        _c.F.Rig.ReevaluateTransmitHolds("test: the 60 and 30 meter box off");
        _now += HoldSlot<int>.SettleMs;
        _c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain();
        Assert.Contains("transmit set rfpower=80", PowerCommands);
    }

    [Fact]
    public void Control_a_move_from_the_segment_onto_a_channel_gives_back_what_the_channel_allows()
    {
        SegmentHeldFrom80();
        TransmitSliceTo(5.3305);
        _c.F.Rig.ReevaluateTransmitHolds("test: onto channel 1");
        Drain();
        Assert.Contains("transmit set rfpower=80", PowerCommands);
    }

    // ---- the amplifier note (B2 piece 7) ----

    private int _amplifierAsked;

    private void AmplifierInOperate(bool on) =>
        _c.F.Rig.AmplifierInOperateForTests = () => { _amplifierAsked++; return on; };

    private void Evaluate(string why)
    {
        _c.F.Rig.EvaluateTransmitHolds(why, null);
        Drain();
    }

    private int AmplifierNotes => _said.Count(s => s.StartsWith("An amplifier is in operate.", StringComparison.Ordinal));

    [Fact]
    public void An_amplifier_in_operate_at_a_limit_is_noted_once_per_connection()
    {
        Lexicon.Load(Lexicon.Partitions);
        AmplifierInOperate(true);
        TransmitSliceTo(5.357);
        Evaluate("test: into the segment");
        Assert.Equal(1, AmplifierNotes);
        Assert.Contains(_said, s => s.Contains(Lexicon.Get("audio.transmit_hold.place_segment"), StringComparison.Ordinal)
                                    && s.StartsWith("An amplifier", StringComparison.Ordinal));
        TransmitSliceTo(5.3305);
        Evaluate("test: onto a channel");
        Evaluate("test: again");
        Assert.Equal(1, AmplifierNotes);
        // A new connection says it again.
        typeof(FlexBase).GetMethod("ForgetTransmitHolds", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_c.F.Rig, null);
        Evaluate("test: after a reconnect");
        Assert.Equal(2, AmplifierNotes);
    }

    /// <summary>Repair round 2, item 16 (Codex's race): the amplifier note's queued
    /// work carries the connection it was started for and does nothing on another.</summary>
    [Fact]
    public void An_amplifier_change_queued_in_one_connection_says_nothing_in_the_next()
    {
        Lexicon.Load(Lexicon.Partitions);
        AmplifierInOperate(true);
        TransmitSliceTo(5.357);
        var radio = _c.F.Rig.ConnectedRadio;
        int before = (int)typeof(FlexBase).GetField("_powerWriteGeneration", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_c.F.Rig)!;
        typeof(FlexBase).GetMethod("ForgetTransmitHolds", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_c.F.Rig, null);
        // The work queued before the disconnect runs now: nothing, and the new
        // connection's once is not spent.
        _c.F.Rig.AmplifierNoteFor(radio, before);
        Drain();
        Assert.Equal(0, AmplifierNotes);
        Evaluate("test: in the new connection");
        Assert.Equal(1, AmplifierNotes);
    }

    [Fact]
    public void Control_an_amplifier_change_in_the_same_connection_says_the_note()
    {
        Lexicon.Load(Lexicon.Partitions);
        AmplifierInOperate(true);
        TransmitSliceTo(5.357);
        int now = (int)typeof(FlexBase).GetField("_powerWriteGeneration", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_c.F.Rig)!;
        _c.F.Rig.AmplifierNoteFor(_c.F.Rig.ConnectedRadio, now);
        Drain();
        Assert.Equal(1, AmplifierNotes);
    }

    [Fact]
    public void The_amplifier_note_is_not_under_the_switch_for_the_holds_sentences()
    {
        _license.SayTransmitHoldChanges = false;
        AmplifierInOperate(true);
        TransmitSliceTo(5.357);
        Evaluate("test: into the segment");
        Assert.Equal(1, AmplifierNotes);
    }

    /// <summary>Repair round 7, item 1 (Codex's words re-check of round 6): the
    /// reminder is spent only when it is heard. A first visit at speech verbosity
    /// Off does not use it up; the next pass at the limit once speech is back says it,
    /// once.</summary>
    [Fact]
    public void The_amplifier_note_held_back_by_speech_verbosity_is_kept_and_said_when_speech_is_back()
    {
        Lexicon.Load(Lexicon.Partitions);
        var heard = new List<string>();
        _c.F.Rig.TransmitHoldSaid += s =>
        {
            if (s.StartsWith("An amplifier is in operate.", StringComparison.Ordinal)
                && (int)VerbosityLevel.Terse <= (int)_verbosity) heard.Add(s);
        };
        AmplifierInOperate(true);
        _verbosity = VerbosityLevel.Critical;   // Off
        TransmitSliceTo(5.357);
        Evaluate("test: into the segment at Off");
        Evaluate("test: again at Off");
        Assert.Empty(heard);

        _verbosity = VerbosityLevel.Terse;
        TransmitSliceTo(5.3305);
        Evaluate("test: onto a channel with speech back");
        Assert.Single(heard);
        Evaluate("test: again with speech back");
        Assert.Single(heard);
    }

    [Fact]
    public void Control_the_amplifier_note_heard_at_the_first_visit_is_spent_there()
    {
        Lexicon.Load(Lexicon.Partitions);
        AmplifierInOperate(true);
        _verbosity = VerbosityLevel.Terse;
        TransmitSliceTo(5.357);
        Evaluate("test: into the segment at Terse");
        Assert.Equal(1, AmplifierNotes);
        _verbosity = VerbosityLevel.Critical;
        Evaluate("test: at Off");
        _verbosity = VerbosityLevel.Chatty;
        Evaluate("test: at Chatty");
        Assert.Equal(1, AmplifierNotes);
    }

    [Fact]
    public void Control_no_amplifier_in_operate_no_limit_or_Dummy_Load_mode_says_no_note()
    {
        AmplifierInOperate(false);
        TransmitSliceTo(5.357);
        Evaluate("test: segment, amplifier in standby");
        Assert.Equal(0, AmplifierNotes);

        AmplifierInOperate(true);
        _amplifierAsked = 0;
        TransmitSliceTo(14.2);
        Evaluate("test: 20 meters, no limit");
        Assert.Equal(0, AmplifierNotes);
        Assert.Equal(0, _amplifierAsked);   // never even asked off a limit

        _c.F.Rig.DummyLoadMode = true;
        Drain();
        Evaluate("test: Dummy Load mode");
        Assert.Equal(0, AmplifierNotes);
    }

    // ---- the radio's reasonless refusal on 60 m (B2 piece 8a, #1418 F4) ----

    [Fact]
    public void A_refusal_on_60_meters_carries_our_judges_reason_and_is_said()
    {
        Lexicon.Load(Lexicon.Partitions);
        TransmitSliceTo(5.3320);   // on channel 1, but 1.5 kHz above the USB dial
        _c.F.Vendor.Status("interlock state=NOT_READY reason=");
        var reading = _c.F.Rig.ReadTuneStanding();
        Assert.True(reading.RadioRefuses);
        Assert.Equal(SixtyMeterReason.Dial, reading.SixtyMeter);
        Assert.Equal(Lexicon.Get("audio.tune.refused_sixty_dial"), TuneAnswer.NotKeyedSentence(reading, tune: true));
    }

    /// <summary>#1462: the radio's own refusal warning, for a key nothing of ours
    /// answers (VOX, a foot switch, a hand microphone), is a transmission and says
    /// the transmit form, through the rig's production handler: "Transmit refused on
    /// 60 meters", never "Tune refused".</summary>
    [Fact]
    public void The_radios_own_refusal_warning_on_60_meters_says_transmit_refused_on_60_meters()
    {
        Lexicon.Load(Lexicon.Partitions);
        var said = new List<string>();
        _c.F.Rig.SuppressSpeech = true;
        _c.F.Rig.RadioRefusalSaid = said.Add;
        TransmitSliceTo(5.3320);   // on channel 1, but 1.5 kHz above the USB dial
        _c.F.Vendor.Status("interlock state=NOT_READY reason=");
        Assert.Equal(SixtyMeterReason.Dial, _c.F.Rig.ReadTuneStanding().SixtyMeter);   // control: the 60 m branch is reached
        typeof(FlexBase).GetMethod("messageReceivedHandler", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(_c.F.Rig, new object[] { MessageSeverity.Warning, "Interlock is preventing transmission" });
        Assert.Equal(new[] { Lexicon.Get("audio.transmit_answer.refused_sixty_dial") }, said);
        Assert.StartsWith("Transmit refused on 60 meters", said[0], StringComparison.Ordinal);
    }

    /// <summary>Repair round 2, item 10: the bench counted the judge's trace line 63
    /// times in one 1.5 s press, then once a second while refused. Now the judge runs,
    /// and traces, once per change of what it reads, and once per refusal episode.</summary>
    [Fact]
    public void A_refusal_read_on_every_poll_is_judged_once_per_change_of_reading()
    {
        TransmitSliceTo(5.3320);
        // Counted before the refusal arrives: since junk box #1419 the radio's
        // interlock report itself reads the standing (NoteInterlockForRefusals),
        // so the first judgement can happen at the report, not at the first poll.
        int before = _c.F.Rig.SixtyMeterJudgeRuns;
        _c.F.Vendor.Status("interlock state=NOT_READY reason=");
        for (int i = 0; i < 50; i++) Assert.Equal(SixtyMeterReason.Dial, _c.F.Rig.ReadTuneStanding().SixtyMeter);
        Assert.Equal(before + 1, _c.F.Rig.SixtyMeterJudgeRuns);
        TransmitSliceTo(5.3325);                                   // a new reading
        for (int i = 0; i < 10; i++) _c.F.Rig.ReadTuneStanding();
        Assert.Equal(before + 2, _c.F.Rig.SixtyMeterJudgeRuns);
        _c.F.Vendor.Status("interlock state=READY");
        _c.F.Rig.ReadTuneStanding();
        _c.F.Vendor.Status("interlock state=NOT_READY reason=");   // a new refusal, same place
        for (int i = 0; i < 10; i++) Assert.Equal(SixtyMeterReason.Dial, _c.F.Rig.ReadTuneStanding().SixtyMeter);
        Assert.Equal(before + 3, _c.F.Rig.SixtyMeterJudgeRuns);
    }

    [Fact]
    public void Control_off_60_meters_or_not_refused_the_reading_carries_no_60_meter_reason()
    {
        TransmitSliceTo(14.2);
        _c.F.Vendor.Status("interlock state=NOT_READY reason=");
        Assert.Equal(SixtyMeterReason.None, _c.F.Rig.ReadTuneStanding().SixtyMeter);
        TransmitSliceTo(5.3320);
        _c.F.Vendor.Status("interlock state=READY");
        Assert.Equal(SixtyMeterReason.None, _c.F.Rig.ReadTuneStanding().SixtyMeter);
    }

    // ---- repair round 2, item 1: the ceiling where the command is sent ----

    [Fact]
    public void A_put_back_queued_on_a_channel_is_not_sent_after_a_return_to_the_segment()
    {
        // Codex's sequence: the segment holds 80 at 9; onto channel 1, where the
        // return to 80 is queued; back into the segment before the queue reaches it.
        SegmentHeldFrom80();
        TransmitSliceTo(5.3305);
        _c.F.Rig.EvaluateTransmitHolds("test: onto channel 1", null);
        TransmitSliceTo(5.357);
        _c.F.Rig.EvaluateTransmitHolds("test: back into the segment", null);
        Drain();
        Assert.DoesNotContain(PowerCommands, c => Value(c) > 9);
        Assert.Equal(9, _c.F.Vendor.Radio.RFPower);
        Assert.DoesNotContain(_said, s => s.Contains("back", StringComparison.OrdinalIgnoreCase));
        // The record of the 80 survived the withheld put-back: onto the channel again, it comes back.
        TransmitSliceTo(5.3305);
        _c.F.Rig.EvaluateTransmitHolds("test: onto channel 1 again", null);
        Drain();
        Assert.Contains("transmit set rfpower=80", PowerCommands);
    }

    [Fact]
    public void An_operators_write_queued_off_60_meters_goes_out_at_the_segment_cap_when_it_runs()
    {
        TransmitSliceTo(14.2);
        _c.F.Rig.XmitPower = 80;           // queued on 20 m
        TransmitSliceTo(5.357);            // into the segment before the queue reaches it
        Drain();
        Assert.Contains("transmit set rfpower=9", PowerCommands);
        Assert.DoesNotContain(PowerCommands, c => Value(c) > 9);
    }

    [Fact]
    public void Control_an_operators_write_queued_and_run_off_60_meters_goes_out_as_asked()
    {
        TransmitSliceTo(14.2);
        _c.F.Rig.XmitPower = 80;
        Drain();
        Assert.Contains("transmit set rfpower=80", PowerCommands);
    }

    [Fact]
    public void A_dummy_load_release_queued_before_a_move_into_the_segment_goes_out_at_the_cap()
    {
        TransmitSliceTo(14.2);
        _c.F.Rig.DummyLoadMode = true;
        Drain();
        _c.F.Vendor.Transport.Written.Clear();
        _c.F.Rig.DummyLoadMode = false;    // writes 100 and 10 back, queued on 20 m
        TransmitSliceTo(5.357);
        Drain();
        Assert.Contains("transmit set rfpower=9", PowerCommands);
        Assert.DoesNotContain(PowerCommands, c => Value(c) > 9);
    }

    // ---- repair round 2, item 2: the backstop reads the radio's word ----

    [Fact]
    public void A_refused_ordinary_write_does_not_give_the_backstop_a_safe_reading()
    {
        // Codex's sequence: the radio refuses the hold's 9, then an ordinary 5.
        RadioRefuses("transmit set rfpower");
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit rfpower=100");
        Drain();
        Assert.False(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
        _c.F.Rig.XmitPower = 5;
        Drain();
        Assert.Contains("transmit set rfpower=5", PowerCommands);          // the operator's write did go out
        Assert.False(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
        Assert.Equal(100, _c.F.Vendor.Radio.RFPower);                       // and the cache is the radio's again
        Assert.Equal(100, _c.F.Rig.XmitPower);
    }

    [Fact]
    public void Control_an_ordinary_write_the_radio_accepts_moves_the_backstops_reading()
    {
        TransmitSliceTo(14.2);
        _c.F.Vendor.Status("transmit rfpower=100");
        Drain();
        TransmitSliceTo(5.357);
        _c.F.Rig.XmitPower = 5;            // accepted: the default fixture replies OK
        Drain();
        Assert.Equal(5, _c.F.Rig.XmitPower);
        Assert.True(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
    }

    [Fact]
    public void An_ordinary_write_not_yet_answered_does_not_give_the_backstop_a_safe_reading()
    {
        // FlexLib's cache moves as the write goes out; the radio's word waits for the answer.
        TransmitSliceTo(5.357);
        _c.F.Rig.Callouts.OperatorLicense = () => new LicenseConfig { Country = "US", EnforceTxRules = false, TxLockout = false };
        _c.F.Vendor.Status("transmit rfpower=100");   // the box off while it arrives: not lowered
        Drain();
        _c.F.Rig.Callouts.OperatorLicense = () => _license;
        var answer = _c.F.Vendor.Transport.CommandWritten;
        _c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (!command.StartsWith("transmit set rfpower", StringComparison.Ordinal)) answer!(command);
        };
        _c.F.Rig.XmitPower = 5;
        Drain();
        Assert.Contains("transmit set rfpower=5", PowerCommands);
        Assert.Equal(5, _c.F.Rig.XmitPower);                  // the field reads what was asked
        Assert.False(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
    }

    // ---- repair round 3, item 1: the backstop never trusts an older word than the radio holds ----

    /// <summary>Power writes go out and are not answered until the test says so.</summary>
    private List<int> HoldPowerReplies()
    {
        var held = new List<int>();
        var answer = _c.F.Vendor.Transport.CommandWritten;
        _c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith("transmit set rfpower", StringComparison.Ordinal)) held.Add(_c.F.Vendor.LastSequence);
            else answer!(command);
        };
        return held;
    }

    [Fact]
    public void Two_writes_accepted_in_order_leave_the_backstop_at_the_newer_one()
    {
        // Codex's sequence: on an uncapped band, 5 and then 80 go out before either
        // reply; the radio accepts both, in order, with no power status between.
        TransmitSliceTo(14.2);
        var held = HoldPowerReplies();
        _c.F.Rig.XmitPower = 5;
        Drain();
        _c.F.Rig.XmitPower = 80;
        Drain();
        Assert.Equal(new[] { "transmit set rfpower=5", "transmit set rfpower=80" }, PowerCommands);
        foreach (int seq in held) _c.F.Vendor.ReplyOk(seq);
        // Into the segment: the radio refuses the hold's correction.
        RadioRefuses("transmit set rfpower");
        TransmitSliceTo(5.357);
        _c.F.Rig.EvaluateTransmitHolds("test: into the segment", null);
        Drain();
        Assert.Contains("transmit set rfpower=9", PowerCommands);
        Assert.Equal(80, _c.F.Rig.RfPowerRadioWord);
        Assert.False(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
    }

    [Fact]
    public void Control_two_writes_accepted_in_order_leave_the_backstop_free_when_the_newer_is_under_the_cap()
    {
        // The same order the other way round: 80, then 5. The newer, 5, is the radio's word.
        TransmitSliceTo(14.2);
        var held = HoldPowerReplies();
        _c.F.Rig.XmitPower = 80;
        Drain();
        _c.F.Rig.XmitPower = 5;
        Drain();
        foreach (int seq in held) _c.F.Vendor.ReplyOk(seq);
        TransmitSliceTo(5.357);
        Assert.Equal(5, _c.F.Rig.RfPowerRadioWord);
        Assert.True(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
    }

    [Fact]
    public void An_unanswered_raise_keeps_the_backstop_at_the_raise()
    {
        // The radio said 5; a raise to 80 goes out and is not answered. In the
        // segment the radio may be at 80, so a key is refused although the word says 5.
        TransmitSliceTo(14.2);
        _c.F.Vendor.Status("transmit rfpower=5");
        Drain();
        var held = HoldPowerReplies();
        _c.F.Rig.XmitPower = 80;
        Drain();
        Assert.Contains("transmit set rfpower=80", PowerCommands);
        TransmitSliceTo(5.357);
        Assert.Equal(5, _c.F.Rig.RfPowerRadioWord);
        Assert.False(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
        // Refused: it is not on the radio, and the word, 5, is all there is.
        _c.F.Vendor.Reply(held[0], 0x50000016, "refused");
        Assert.True(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
    }

    [Fact]
    public void A_long_unanswered_raise_still_counts_after_a_lower_report()
    {
        // Codex's round 3 re-check, second probe (repair round 4, item 1): 80 goes
        // out and is not answered; five seconds on, a genuine 5 arrives. That 5 may
        // describe the radio before the 80 took effect, so the raise still counts:
        // elapsed time orders nothing.
        long now = 1_000_000;
        _c.F.Rig.PowerReportClock = () => now;
        TransmitSliceTo(14.2);
        _c.F.Vendor.Status("transmit rfpower=5");
        Drain();
        var held = HoldPowerReplies();
        _c.F.Rig.XmitPower = 80;
        Drain();
        Assert.Equal(80, _c.F.Rig.RfPowerMayBeAt);
        now += 5_000;
        _c.F.Vendor.Status("transmit rfpower=5");
        Drain();
        Assert.Equal(80, _c.F.Rig.RfPowerMayBeAt);
        // Into the segment: refused at the key, and the hold lowers what may be there.
        TransmitSliceTo(5.357);
        _c.F.Rig.EvaluateTransmitHolds("test: into the segment", null);
        Drain();
        Assert.False(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
        Assert.Contains("transmit set rfpower=9", PowerCommands);
        // The radio accepts the hold's 9, a newer write: the 80 is behind it.
        _c.F.Vendor.ReplyOk(held.Last());
        Drain();
        Assert.Equal(9, _c.F.Rig.RfPowerMayBeAt);
        Assert.True(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
    }

    /// <summary>
    /// Codex's round 3 re-check, first blocker (repair round 4, item 1): 4 and 80
    /// go out on an uncapped band; 4 is accepted; a genuine 5 arrives; then 80 is
    /// accepted with no further status. The 5 may predate the 80, so the radio may
    /// be at 80: in the segment the key is refused, and the hold lowers it.
    /// </summary>
    [Fact]
    public void An_acceptance_after_an_intervening_report_still_counts_until_something_orders_them()
    {
        TransmitSliceTo(14.2);
        var held = HoldPowerReplies();
        _c.F.Rig.XmitPower = 4;
        Drain();
        _c.F.Rig.XmitPower = 80;
        Drain();
        Assert.Equal(new[] { "transmit set rfpower=4", "transmit set rfpower=80" }, PowerCommands);
        _c.F.Vendor.ReplyOk(held[0]);
        _c.F.Vendor.Status("transmit rfpower=5");      // may describe the radio before the 80
        Drain();
        _c.F.Vendor.ReplyOk(held[1]);                  // the 80 is accepted; no status after it
        Drain();
        Assert.Equal(5, _c.F.Rig.RfPowerRadioWord);
        Assert.Equal(80, _c.F.Rig.RfPowerMayBeAt);
        TransmitSliceTo(5.357);
        _c.F.Rig.EvaluateTransmitHolds("test: into the segment", null);
        Drain();
        Assert.False(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
        Assert.Contains("transmit set rfpower=9", PowerCommands);
        _c.F.Vendor.ReplyOk(held.Last());              // the hold's 9, newer than both
        Drain();
        Assert.Equal(9, _c.F.Rig.RfPowerRadioWord);
        Assert.True(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
    }

    [Fact]
    public void Control_a_report_after_the_acceptance_orders_them()
    {
        // The same writes, and then a genuine report AFTER the 80's acceptance: the
        // radio answers in order, so that report is newer than both, and it is the word.
        TransmitSliceTo(14.2);
        var held = HoldPowerReplies();
        _c.F.Rig.XmitPower = 4;
        Drain();
        _c.F.Rig.XmitPower = 80;
        Drain();
        _c.F.Vendor.ReplyOk(held[0]);
        _c.F.Vendor.Status("transmit rfpower=5");
        _c.F.Vendor.ReplyOk(held[1]);
        _c.F.Vendor.Status("transmit rfpower=5");      // after the acceptance
        Drain();
        Assert.Equal(5, _c.F.Rig.RfPowerMayBeAt);
        TransmitSliceTo(5.357);
        Assert.True(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
    }

    [Fact]
    public void Control_a_newer_accepted_write_orders_them()
    {
        // And a newer write of the operator's, accepted with no report between, settles it.
        TransmitSliceTo(14.2);
        var held = HoldPowerReplies();
        _c.F.Rig.XmitPower = 4;
        Drain();
        _c.F.Rig.XmitPower = 80;
        Drain();
        _c.F.Vendor.ReplyOk(held[0]);
        _c.F.Vendor.Status("transmit rfpower=5");
        _c.F.Vendor.ReplyOk(held[1]);
        Drain();
        Assert.Equal(80, _c.F.Rig.RfPowerMayBeAt);
        _c.F.Rig.XmitPower = 6;
        Drain();
        _c.F.Vendor.ReplyOk(held.Last());
        Drain();
        Assert.Equal(6, _c.F.Rig.RfPowerRadioWord);
        Assert.Equal(6, _c.F.Rig.RfPowerMayBeAt);
    }

    // ---- repair round 5, item 2: a matching report does not retire an unanswered raise ----

    /// <summary>
    /// Codex's re-check of round 4, second blocker: 80 goes out on 20 m and is not
    /// answered; five seconds on, a genuine 80 and then a 5 arrive, both before the
    /// answer. The 80 report retired the 80 because it matched, and the backstop
    /// then allowed at 5 in the segment with the 80 still unanswered.
    /// </summary>
    [Fact]
    public void A_matching_report_then_a_lower_one_does_not_retire_an_unanswered_raise()
    {
        long now = 1_000_000;
        _c.F.Rig.PowerReportClock = () => now;
        TransmitSliceTo(14.2);
        _c.F.Vendor.Status("transmit rfpower=5");
        Drain();
        var held = HoldPowerReplies();
        _c.F.Rig.XmitPower = 80;
        Drain();
        now += 5_000;
        _c.F.Vendor.Status("transmit rfpower=80");     // matches the write: proves nothing about it
        _c.F.Vendor.Status("transmit rfpower=5");
        Drain();
        Assert.Equal(5, _c.F.Rig.RfPowerRadioWord);
        Assert.Equal(80, _c.F.Rig.RfPowerMayBeAt);
        TransmitSliceTo(5.357);
        Assert.False(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
    }

    [Fact]
    public void Control_the_raises_own_refusal_ends_its_bound()
    {
        // The same, and then the 80's own answer: refused, so it is not on the radio,
        // and the radio's word, 5, is all there is.
        long now = 1_000_000;
        _c.F.Rig.PowerReportClock = () => now;
        TransmitSliceTo(14.2);
        _c.F.Vendor.Status("transmit rfpower=5");
        Drain();
        var held = HoldPowerReplies();
        _c.F.Rig.XmitPower = 80;
        Drain();
        now += 5_000;
        _c.F.Vendor.Status("transmit rfpower=80");
        _c.F.Vendor.Status("transmit rfpower=5");
        Drain();
        _c.F.Vendor.Reply(held[0], 0x50000016, "refused");
        Drain();
        Assert.Equal(5, _c.F.Rig.RfPowerMayBeAt);
        TransmitSliceTo(5.357);
        Assert.True(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
    }

    // ---- repair round 5, item 4: no zero claim without the radio's word ----

    /// <summary>
    /// Codex's re-check of round 4: Dummy Load mode's warning rendered "Transmit
    /// power is at zero, so nothing goes out" from FlexLib's cache while the radio
    /// had last said 80. A power is said only on the radio's word with nothing of
    /// ours higher possibly on it; otherwise it is not known.
    /// </summary>
    [Fact]
    public void The_dummy_load_warning_never_says_zero_while_a_higher_write_may_be_on_the_radio()
    {
        TransmitSliceTo(14.2);
        _c.F.Vendor.Status("transmit rfpower=80 tunepower=0");
        Drain();
        var held = HoldPowerReplies();
        _c.F.Rig.XmitPower = 0;                         // the cache reads zero; the answer is held
        Drain();
        Assert.Equal(0, _c.F.Rig.XmitPower);
        // The radio allows no power changes, so Dummy Load mode warns at once.
        _c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=0");
        _c.F.Rig.DummyLoadMode = true;
        Drain();
        Assert.Contains(_said, s => s.Contains("could not keep the power down", StringComparison.Ordinal));
        string said = Assert.Single(_said);
        // The radio's own word, 80, with our lower write still out: never the cache's zero.
        Assert.DoesNotContain("Transmit power is at " + Lexicon.Get("audio.transmit_hold.no_rf"), said, StringComparison.Ordinal);
        Assert.Contains("Transmit power is at 80 watts", said, StringComparison.Ordinal);
        // Control: tune power, which the radio reported at zero with nothing of ours
        // out, is still said on the radio's word.
        Assert.Contains("Tune power is at " + Lexicon.Get("audio.transmit_hold.no_rf"), said, StringComparison.Ordinal);
    }

    [Fact]
    public void The_dummy_load_warning_says_not_known_while_a_higher_write_of_ours_may_be_on_the_radio()
    {
        TransmitSliceTo(14.2);
        _c.F.Vendor.Status("transmit rfpower=0 tunepower=0");
        Drain();
        var held = HoldPowerReplies();
        _c.F.Rig.XmitPower = 80;                        // not answered
        Drain();
        _c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=0");
        _c.F.Rig.DummyLoadMode = true;
        Drain();
        string said = Assert.Single(_said);
        Assert.Contains("Transmit power is not known", said, StringComparison.Ordinal);
        Assert.DoesNotContain("Transmit power is at", said, StringComparison.Ordinal);
    }

    // ---- repair round 5, item 3: the hold gives back the confirmed power and judges the possible one ----

    /// <summary>
    /// Codex's re-check of round 4: 80 is sent and never answered while the radio
    /// reports 5; into the segment the hold sends 9, which the radio accepts.
    /// Leaving with no new status, the hold wrote the unconfirmed 80 on the band
    /// beyond, because it recorded the possibility as the power it took.
    /// </summary>
    [Fact]
    public void Leaving_the_segment_gives_back_the_confirmed_power_not_a_write_that_never_landed()
    {
        TransmitSliceTo(14.2);
        _c.F.Vendor.Status("transmit rfpower=5");
        Drain();
        var held = HoldPowerReplies();
        _c.F.Rig.XmitPower = 80;                       // never answered
        Drain();
        TransmitSliceTo(5.357);
        _c.F.Rig.EvaluateTransmitHolds("test: into the segment", null);
        Drain();
        Assert.Equal(new[] { "transmit set rfpower=80", "transmit set rfpower=9" }, PowerCommands.Where(c => c.Contains("rfpower")));
        _c.F.Vendor.ReplyOk(held[1]);                  // the hold's 9 is accepted; the 80 never answers
        Drain();
        _c.F.Vendor.Transport.Written.Clear();
        TransmitSliceTo(14.2);
        _c.F.Rig.EvaluateTransmitHolds("test: left 60 m", null);
        _now += HoldSlot<int>.SettleMs;
        _c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain();
        Assert.DoesNotContain("transmit set rfpower=80", PowerCommands);
        Assert.Equal(new[] { "transmit set rfpower=5" }, PowerCommands.Where(c => c.Contains("rfpower")));
    }

    [Fact]
    public void Control_a_confirmed_power_is_given_back_on_leaving()
    {
        // The same with the 80 confirmed before the move: 80 is what is given back.
        TransmitSliceTo(14.2);
        _c.F.Vendor.Status("transmit rfpower=80");
        Drain();
        TransmitSliceTo(5.357);
        _c.F.Rig.EvaluateTransmitHolds("test: into the segment", null);
        Drain();
        Assert.Contains("transmit set rfpower=9", PowerCommands);
        _c.F.Vendor.Transport.Written.Clear();
        TransmitSliceTo(14.2);
        _c.F.Rig.EvaluateTransmitHolds("test: left 60 m", null);
        _now += HoldSlot<int>.SettleMs;
        _c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain();
        Assert.Equal(new[] { "transmit set rfpower=80" }, PowerCommands.Where(c => c.Contains("rfpower")));
    }

    /// <summary>
    /// The reverse (Codex, same re-check): after a confirmed 80, an ordinary 5 is
    /// sent and its answer held while the slice moves into the 9 W segment. The
    /// hold read the cache's 5 and sent nothing, while the backstop still read 80.
    /// The hold now judges the place on the backstop's reading; and what it gives
    /// back on leaving is never above the operator's own lowering.
    /// </summary>
    [Fact]
    public void An_ordinary_lowering_in_flight_does_not_hide_a_confirmed_power_above_the_cap()
    {
        TransmitSliceTo(14.2);
        _c.F.Vendor.Status("transmit rfpower=80");
        Drain();
        var held = HoldPowerReplies();
        _c.F.Rig.XmitPower = 5;                        // answer held
        Drain();
        TransmitSliceTo(5.357);
        _c.F.Rig.EvaluateTransmitHolds("test: into the segment", null);
        Drain();
        Assert.Equal(new[] { "transmit set rfpower=5", "transmit set rfpower=9" }, PowerCommands.Where(c => c.Contains("rfpower")));
        // Both accepted, in order: the radio is at 9, and leaving gives back the
        // operator's 5, not the 80 the radio was at before it.
        _c.F.Vendor.ReplyOk(held[0]);
        _c.F.Vendor.ReplyOk(held[1]);
        Drain();
        Assert.Equal(9, _c.F.Rig.RfPowerRadioWord);
        _c.F.Vendor.Transport.Written.Clear();
        TransmitSliceTo(14.2);
        _c.F.Rig.EvaluateTransmitHolds("test: left 60 m", null);
        _now += HoldSlot<int>.SettleMs;
        _c.F.Rig.EvaluateTransmitHolds("test: settle", null);
        Drain();
        Assert.Equal(new[] { "transmit set rfpower=5" }, PowerCommands.Where(c => c.Contains("rfpower")));
    }

    [Fact]
    public void Control_a_confirmed_lowering_inside_the_cap_leaves_the_hold_with_nothing_to_do()
    {
        TransmitSliceTo(14.2);
        _c.F.Vendor.Status("transmit rfpower=80");
        Drain();
        _c.F.Rig.XmitPower = 5;                        // answered at once
        Drain();
        _c.F.Vendor.Transport.Written.Clear();
        TransmitSliceTo(5.357);
        _c.F.Rig.EvaluateTransmitHolds("test: into the segment", null);
        Drain();
        Assert.DoesNotContain(PowerCommands, c => c.Contains("rfpower"));   // tune's 10 is lowered, as ever
    }

    // ---- repair round 5, item 1: the app's own cache publication is never a radio report ----

    /// <summary>
    /// Codex's re-check of round 4, first blocker: 80 goes out on 20 m; in the
    /// segment the hold sends 9 while the cache still reads 80; the 80 is accepted,
    /// a genuine 80 arrives, and then the hold's 9 is accepted. That status came
    /// between the 9's send and its answer, so the radio may be at 80. The cache
    /// publication after the acceptance raised FlexLib's change unmarked, and the
    /// property handler counted the app's own 9 as the radio's report: the backstop
    /// admitted a key at what may be 80.
    /// </summary>
    [Fact]
    public void The_apps_own_cache_publication_is_never_a_radio_report()
    {
        TransmitSliceTo(14.2);
        var held = HoldPowerReplies();
        _c.F.Rig.XmitPower = 80;
        Drain();
        TransmitSliceTo(5.357);
        _c.F.Rig.EvaluateTransmitHolds("test: into the segment", null);
        Drain();
        Assert.Equal(new[] { "transmit set rfpower=80", "transmit set rfpower=9" }, PowerCommands.Where(c => c.Contains("rfpower")));
        int holdsNine = held[1];
        _c.F.Vendor.ReplyOk(held[0]);                  // the 80 is accepted
        _c.F.Vendor.Status("transmit rfpower=80");     // genuine, between the 9's send and its answer
        Drain();
        Assert.Equal(80, _c.F.Rig.RfPowerRadioWord);    // the radio's word immediately before the 9's answer
        _c.F.Vendor.ReplyOk(holdsNine);                // the hold's first 9 is accepted
        Drain();
        Assert.Equal(80, _c.F.Rig.RfPowerRadioWord);
        Assert.Equal(80, _c.F.Rig.RfPowerMayBeAt);
        Assert.False(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
    }

    [Fact]
    public void Control_the_same_acceptance_with_no_report_between_settles_at_the_holds_write()
    {
        // The positive control: with no genuine status between the 9's send and its
        // answer, the radio answers in order, so its acceptance of 9 is the word.
        TransmitSliceTo(14.2);
        var held = HoldPowerReplies();
        _c.F.Rig.XmitPower = 80;
        Drain();
        TransmitSliceTo(5.357);
        _c.F.Rig.EvaluateTransmitHolds("test: into the segment", null);
        Drain();
        _c.F.Vendor.ReplyOk(held[0]);
        _c.F.Vendor.ReplyOk(held[1]);
        Drain();
        Assert.Equal(9, _c.F.Rig.RfPowerRadioWord);
        Assert.Equal(9, _c.F.Vendor.Radio.RFPower);     // and the cache was published
        Assert.True(_c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal()).IsAllowed);
    }

    [Fact]
    public void The_app_writes_FlexLibs_cache_only_through_the_marked_publication()
    {
        // The class, not the instance: every write of ours into FlexLib's cache is
        // marked as ours, so no publication can reach the report ordering.
        var calls = Directory.GetFiles(Path.Combine(IntegrationPassTree.Root, "Radios"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                     && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .SelectMany(f => File.ReadAllLines(f).Select(l => (File: Path.GetFileName(f), Line: l)))
            .Where(x => x.Line.Contains("FlexLibRestoreCache.Accept(", StringComparison.Ordinal))
            .ToList();
        var only = Assert.Single(calls);
        Assert.Equal("FlexBase.PowerReports.cs", only.File);
        Assert.Contains("using (OurPowerWrite())", only.Line, StringComparison.Ordinal);
    }

    // ---- repair round 2, item 3: a withheld or refused hold write is asked again ----

    [Fact]
    public void A_lowering_withheld_while_changes_were_not_allowed_is_written_when_they_are_again()
    {
        // Codex's sequence, with NO new power report after permission returns.
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit rfpower=80");                    // the hold queues 9
        _c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=0");
        Drain();
        Assert.Empty(PowerCommands);                                   // withheld at its run
        _c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=1");
        Drain();
        Assert.Contains("transmit set rfpower=9", PowerCommands);
        Assert.Equal(9, _c.F.Rig.XmitPower);
    }

    [Fact]
    public void A_lowering_the_radio_refused_is_asked_again_when_changes_are_allowed_again()
    {
        RadioRefuses("transmit set rfpower");
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit rfpower=80");
        Drain();
        Assert.Single(PowerCommands, c => c == "transmit set rfpower=9");
        // Not asked again from the same reading on every evaluation.
        _c.F.Rig.EvaluateTransmitHolds("test: nothing new", null);
        Drain();
        Assert.Single(PowerCommands, c => c == "transmit set rfpower=9");
        // The radio's permission changes: asked again, and now it is taken.
        _c.F.Vendor.Transport.CommandWritten = _c.Respond;
        _c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=1");
        Drain();
        Assert.Equal(2, PowerCommands.Count(c => c == "transmit set rfpower=9"));
        Assert.Equal(9, _c.F.Rig.XmitPower);
    }

    /// <summary>
    /// Codex's round 2 re-check (repair round 3, item 4): the radio repeats
    /// <c>tx_rf_power_changes_allowed=1</c> in ordinary transmit status, and every
    /// repeat asked the refused lowering again. Asked again only when permission
    /// changes to allowed.
    /// </summary>
    [Fact]
    public void A_refused_lowering_is_not_asked_again_on_every_repeat_of_changes_allowed()
    {
        RadioRefuses("transmit set rfpower");
        TransmitSliceTo(5.357);
        _c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=1");   // the connection's first word
        _c.F.Vendor.Status("transmit rfpower=80");
        Drain();
        Assert.Single(PowerCommands, c => c == "transmit set rfpower=9");
        for (int i = 0; i < 3; i++) _c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=1");
        Drain();
        Assert.Single(PowerCommands, c => c == "transmit set rfpower=9");
        // Control: the permission really changing does ask again.
        _c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=0");
        _c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=1");
        Drain();
        Assert.Equal(2, PowerCommands.Count(c => c == "transmit set rfpower=9"));
    }

    /// <summary>
    /// Codex's late acknowledgement (repair round 3, item 4): the hold writes 9, the
    /// radio reports a newer 7 before it answers, then accepts the 9. Saying
    /// "lowered to 9 watts" then announces older news over the radio's own word.
    /// </summary>
    [Fact]
    public void A_late_acceptance_after_a_newer_report_is_not_announced()
    {
        TransmitSliceTo(5.357);
        var held = HoldPowerReplies();
        _c.F.Vendor.Status("transmit rfpower=80");
        Drain();
        Assert.Contains("transmit set rfpower=9", PowerCommands);
        _c.F.Vendor.Status("transmit rfpower=7");      // a newer word, before the answer
        Drain();
        foreach (int seq in held) _c.F.Vendor.ReplyOk(seq);
        Drain();
        Assert.DoesNotContain(_said, s => s.Contains("lowered", StringComparison.Ordinal));
        Assert.Equal(7, _c.F.Rig.RfPowerRadioWord);
    }

    [Fact]
    public void Control_an_acceptance_with_no_newer_report_is_announced()
    {
        TransmitSliceTo(5.357);
        var held = HoldPowerReplies();
        _c.F.Vendor.Status("transmit rfpower=80");
        Drain();
        foreach (int seq in held) _c.F.Vendor.ReplyOk(seq);
        Drain();
        Assert.Contains(_said, s => s.Contains("lowered", StringComparison.Ordinal));
    }

    // ---- repair round 2, item 4: Dummy Load mode's failures and warning ----

    private int DummyLoadWarnings => _said.Count(s => s.Contains("could not keep the power down", StringComparison.Ordinal));

    [Fact]
    public void Dummy_load_writes_the_radio_keeps_refusing_are_warned_once_per_episode()
    {
        TransmitSliceTo(14.2);
        _c.F.Rig.DummyLoadMode = true;
        Drain();
        _c.F.Vendor.Status("transmit rfpower=0 tunepower=0");
        RadioRefuses("transmit set");
        // Two band changes, each bringing a stored power the radio will not let go of.
        TransmitSliceTo(7.2, "LSB");
        _c.F.Vendor.Status("transmit rfpower=100 tunepower=10");
        Drain();
        _now += 3_000;
        TransmitSliceTo(3.8, "LSB");
        _c.F.Vendor.Status("transmit rfpower=90 tunepower=10");
        Drain();
        Assert.Equal(1, DummyLoadWarnings);
        Assert.NotNull(_scheduled);                                          // a recovery is asked for
    }

    [Fact]
    public void The_dummy_load_warning_says_the_power_as_it_is_after_its_own_write()
    {
        // The guard's warning decided together with a write that then lands: the
        // sentence names the power after the write, not the reading before it.
        TransmitSliceTo(14.2);
        _c.F.Rig.DummyLoadMode = true;
        Drain();
        var hold = typeof(FlexBase).GetField("_powerHold", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_c.F.Rig)!;
        hold.GetType().GetField("_dlWar", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(hold, true);
        hold.GetType().GetField("_dlLastWriteRfMs", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(hold, null);
        hold.GetType().GetField("_dlLastWriteTuneMs", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(hold, null);
        _c.F.Vendor.Status("transmit rfpower=100 tunepower=0");
        Drain();
        Assert.Contains("transmit set rfpower=0", PowerCommands);
        Assert.True(_said.Count(s => s.Contains("could not keep the power down", StringComparison.Ordinal)
                               && s.Contains("Transmit power is at zero", StringComparison.Ordinal)) == 1, string.Join(" || ", _said));
    }

    // ---- repair round 6, item 1: Dummy Load mode never hides an independent limit ----

    private TransmitVerdict KeyVerdict() => _c.F.Rig.TransmitPowerVerdict(_license, _c.F.Rig.TransmitSliceSignal());

    /// <summary>Dummy Load mode turned on at 80 W on 20 m while the radio allows no power changes.</summary>
    private void DummyLoadThatCannotLowerFrom80(string model)
    {
        Property(_c.F.Vendor.Radio, "Model", model);
        TransmitSliceTo(14.2);
        _c.F.Vendor.Status("transmit rfpower=80 tunepower=10");
        Drain();
        _c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=0");
        _c.F.Rig.DummyLoadMode = true;
        Drain();
        Assert.True(_c.F.Rig.DummyLoadMode);
        Assert.Equal(80, _c.F.Rig.RfPowerRadioWord);
    }

    /// <summary>
    /// Codex's re-check of round 5: a FLEX-8600 at a reported 80 W, Dummy Load mode
    /// on and power changes not allowed, moved to a valid USB position in the 60
    /// meter segment with its 9 W figure and the rules on. The key was admitted at
    /// 80, because the Dummy Load reason came first and the backstop admitted it;
    /// with Dummy Load mode off the same reading was refused. Dummy Load mode never
    /// refuses on its own account, and never sets the segment's figure aside.
    /// </summary>
    [Fact]
    public void Dummy_load_mode_that_cannot_lower_never_hides_the_segment_figure_from_the_key()
    {
        DummyLoadThatCannotLowerFrom80("FLEX-8600");
        TransmitSliceTo(5.357);
        _c.F.Rig.EvaluateTransmitHolds("test: into the segment", null);
        Drain();
        var v = KeyVerdict();
        Assert.False(v.IsAllowed);
        Assert.Equal(SixtyMeterReason.PowerAboveCap, v.SixtyMeter);
        Assert.Equal(PowerCeilingReason.SixtyMeterSegment, v.PowerCap.Reason);
        Assert.Equal(9, v.PowerCap.Units);
        Assert.Contains("9 watts", v.RefusalSentence()!, StringComparison.Ordinal);
    }

    [Fact]
    public void Control_dummy_load_mode_that_cannot_lower_with_no_band_limit_keys_through_and_says_so()
    {
        // No band or class limit on 20 m: Dummy Load mode's own floor not reached
        // is said, once, and the key goes through (ruled 2026-12-15 19:36).
        DummyLoadThatCannotLowerFrom80("FLEX-8600");
        _c.F.Rig.EvaluateTransmitHolds("test: still on 20 m", null);
        Drain();
        Assert.True(KeyVerdict().IsAllowed);
        Assert.Single(_said, s => s.Contains("could not keep the power down", StringComparison.Ordinal)
                               && s.Contains("Transmit power is at 80 watts", StringComparison.Ordinal));
    }

    [Fact]
    public void Dummy_load_mode_on_60_metres_is_held_to_the_stricter_ceiling_and_keys()
    {
        // Power changes allowed: band memory brings 80 into the segment, and the hold
        // writes Dummy Load mode's zero, the stricter of zero and the segment's 9.
        Property(_c.F.Vendor.Radio, "Model", "FLEX-8600");
        TransmitSliceTo(5.357);
        _c.F.Rig.DummyLoadMode = true;
        Drain();
        _c.F.Vendor.Status("transmit rfpower=0 tunepower=0");
        _c.F.Vendor.Transport.Written.Clear();
        _c.F.Vendor.Status("transmit rfpower=80 tunepower=10");
        Drain();
        Assert.Equal(new[] { "transmit set rfpower=0", "transmit set tunepower=0" }, PowerCommands);
        Assert.Equal(0, _c.F.Rig.RfPowerRadioWord);
        Assert.True(KeyVerdict().IsAllowed);
    }

    /// <summary>
    /// The 6300 floor case: Dummy Load mode holds the rig's 1 W floor, which is
    /// never refused on its own account, even with a segment figure of zero (the
    /// figure's limit is that floor too). When the radio stops allowing power
    /// changes and band memory brings 80, the segment's limit refuses the key.
    /// </summary>
    [Fact]
    public void On_a_6300_dummy_load_modes_floor_keys_and_80_it_cannot_lower_is_refused()
    {
        Property(_c.F.Vendor.Radio, "Model", "FLEX-6300");
        Assert.True(RadioConfig.Update(_c.F.Vendor.Radio.Serial, cfg => cfg.SixtyMeterSegmentCapWatts = 0));
        _c.F.Rig.ReevaluateTransmitHolds("test: a zero segment figure");
        TransmitSliceTo(5.357);
        _c.F.Rig.DummyLoadMode = true;
        Drain();
        Assert.Contains("transmit set rfpower=1", PowerCommands);
        Assert.Equal(1, _c.F.Rig.RfPowerRadioWord);
        Assert.True(KeyVerdict().IsAllowed);
        _c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=0");
        _c.F.Vendor.Status("transmit rfpower=80 tunepower=10");
        Drain();
        var v = KeyVerdict();
        Assert.False(v.IsAllowed);
        Assert.Equal(SixtyMeterReason.PowerAboveCap, v.SixtyMeter);
        Assert.Equal(1, v.PowerCap.Units);
        Assert.True(v.PowerCap.AtFloor);
    }

    // ---- the hold's sentences and the 60 m channel step (#1546, round 3) ----

    private readonly FakeSpeechClock _speech = new();
    private readonly List<(string Text, long Ticket)> _handed = new();
    private bool _reports;

    private SpeechArbiter Arbiter() => new(_speech, () => VerbosityLevel.Terse,
        (message, _, _, _, _, _) =>
        {
            _handed.Add((message, _handed.Count + 1));
            return _reports ? SpeechHandoff.TrackedAs(_handed.Count) : SpeechHandoff.Untracked;
        }, () => { }, (_, _, _, _) => { });

    /// <summary>The next stop: the slice goes there, then the hold says what it did, queued as in production.</summary>
    private string StepOnce(SpeechArbiter arbiter, ref int index, Action? afterStep = null)
    {
        var stop = SixtyMeterChannels.Rotate("US", index, +1, "USB")!;
        index = stop.Index;
        TransmitSliceTo(stop.FrequencyHz / 1e6);
        arbiter.EmitYieldingToSafety(stop.Arrival, VerbosityLevel.Terse, "step", SpeechSubject.SixtyMeterStop);
        afterStep?.Invoke();
        _said.Clear();
        _c.F.Rig.EvaluateTransmitHolds("step", null);
        Drain();
        foreach (string said in _said)
            arbiter.Emit(said, false, SpeechIntent.Queue, VerbosityLevel.Terse, "hold", SpeechSubject.TransmitHold);
        return stop.Arrival;
    }

    /// <summary>What the reader reports once a key has cut it: the sentence it was in, then the ones behind it.</summary>
    private static void CutAll(SpeechArbiter arbiter, List<(string Text, long Ticket)> open)
    {
        for (int i = 0; i < open.Count; i++)
        {
            int words = NvdaCompletionChannel.SplitWords(open[i].Text).Length;
            arbiter.OnOutcome(open[i].Ticket, open[i].Text, SpeechOutcome.Cancelled(i == 0 ? 1 : 0, words, byUs: false, elapsedMs: 100));
        }
    }

    [Theory]
    [InlineData(false, false, 1000)]
    [InlineData(false, false, 1500)]
    [InlineData(false, false, 2500)]
    [InlineData(false, false, 4000)]
    [InlineData(true, false, 1500)]   // our step runs before the reader reports what the key cut
    [InlineData(true, true, 1500)]    // and after
    public void Round_the_60_metre_rotation_at_100_watts_no_step_is_silent(bool reports, bool reportFirst, int everyMs)
    {
        _reports = reports;
        var arbiter = Arbiter();
        TransmitSliceTo(5.3305);
        _c.F.Rig.EvaluateTransmitHolds("start", null);
        Drain();
        int index = 0, answered = 0, holds = 0;
        for (int press = 1; press <= 10; press++)
        {
            var open = _handed.Skip(answered).ToList();
            answered = _handed.Count;
            if (reports && reportFirst) CutAll(arbiter, open);
            string arrival = StepOnce(arbiter, ref index, () =>
            {
                Assert.True(_handed.Count > answered, $"press {press} was silent after {everyMs} ms");
                if (reports && !reportFirst) CutAll(arbiter, open);
            });
            Assert.Equal(arrival, _handed[answered].Text);
            holds += _said.Count;
            _speech.Advance(everyMs);
        }
        Assert.True(holds >= 2, "control: the rotation did lower the power and put it back");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_power_sentence_cut_by_a_step_is_said_again_after_it(bool reports, bool putBack)
    {
        _reports = reports;
        var arbiter = Arbiter();
        TransmitSliceTo(5.3305);
        _c.F.Rig.EvaluateTransmitHolds("start", null);
        Drain();
        int index = 0;
        string hold = "";
        for (int press = 0; press < 10 && hold == ""; press++)
        {
            StepOnce(arbiter, ref index);
            hold = _said.FirstOrDefault(s => s.Contains(putBack ? "put back" : "lowered", StringComparison.Ordinal)) ?? "";
            if (hold == "") { FinishAll(); _speech.Advance(15000); }
        }
        Assert.NotEqual("", hold);   // control: the rig said it
        if (reports) arbiter.OnOutcome(_handed[^2].Ticket, _handed[^2].Text, Done(_handed[^2].Text));
        _speech.Advance(reports ? 500 : SpeechArbiter.EstimateSpokenMs(_handed[^2].Text) + 500);

        // The next step, inside the hold's sentence.
        var cut = _handed[^1];
        Assert.Equal(hold, cut.Text);
        const string step = "Channel 2";
        arbiter.EmitYieldingToSafety(step, VerbosityLevel.Terse, "step", SpeechSubject.SixtyMeterStop);
        Assert.Equal(step, _handed[^1].Text);
        if (reports)
            arbiter.OnOutcome(cut.Ticket, cut.Text, SpeechOutcome.Cancelled(3, NvdaCompletionChannel.SplitWords(cut.Text).Length, byUs: true, elapsedMs: 500));
        _speech.Advance(5000);
        Assert.Equal(new[] { hold, step, hold }, _handed.TakeLast(3).Select(h => h.Text));

        static SpeechOutcome Done(string text)
        {
            int words = NvdaCompletionChannel.SplitWords(text).Length;
            return SpeechOutcome.Completed(words, words, 1500);
        }
        void FinishAll()
        {
            if (reports) foreach (var h in _handed.ToList()) arbiter.OnOutcome(h.Ticket, h.Text, Done(h.Text));
        }
    }
}
