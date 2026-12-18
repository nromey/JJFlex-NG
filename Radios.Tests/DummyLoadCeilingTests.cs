#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// Dummy Load mode as a power ceiling (ruled by Noel 2026-12-15 19:36 and
/// 19:38; the transmit power caps design, section 11): the lowest power the
/// radio allows, zero or its floor, held through band changes and never
/// released by a rules box. On a radio that cannot run at zero it no longer
/// refuses: it engages at the floor and says so. Test your microphone keeps
/// zero. What reaches the wire is read from the fake transport.
/// </summary>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class DummyLoadCeilingTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(DummyLoadCeilingTests));
    private readonly List<RadioCase> _cases = new();
    private readonly List<string> _said = new();

    public void Dispose()
    {
        foreach (var c in _cases) c.Dispose();
        _scope.Dispose();
    }

    private RadioCase Rig(string model, string firstStatus = "transmit rfpower=100 tunepower=10")
    {
        var c = new RadioCase("dummy-load-" + Guid.NewGuid().ToString("N"));
        _cases.Add(c);
        Property(c.F.Vendor.Radio, "Model", model);
        var radio = c.F.Vendor.Radio;
        var binding = new ObservationBindingFor(radio).Binding;
        var handler = typeof(FlexBase).GetMethod("radioPropertyChangedHandler", BindingFlags.Instance | BindingFlags.NonPublic)!;
        radio.PropertyChanged += (s, e) => handler.Invoke(c.F.Rig, new object[] { s!, e, binding });
        c.F.Rig.Callouts.OperatorLicense = () => new LicenseConfig();
        c.F.Rig.TransmitHoldScheduleForTests = _ => { };
        c.F.Rig.TransmitHoldSaid += s => _said.Add(s);
        c.F.Vendor.Status(firstStatus);
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();
        return c;
    }

    private static void Drain(RadioCase c)
    {
        while (c.F.Rig.q.Count > 0) if (c.F.Rig.q.Dequeue().Item is FlexBase.FunctionDel action) action();
    }

    private static List<string> PowerCommands(RadioCase c) => c.F.Vendor.Transport.Commands
        .Where(x => x.StartsWith("transmit set rfpower=", StringComparison.Ordinal)
                 || x.StartsWith("transmit set tunepower=", StringComparison.Ordinal)).ToList();

    [Fact]
    public void On_a_6300_it_engages_at_one_watt_and_says_so_once()
    {
        var c = Rig("FLEX-6300");
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        Assert.True(c.F.Rig.DummyLoadMode);
        Assert.Equal(new[] { "transmit set rfpower=1", "transmit set tunepower=1" }, PowerCommands(c));
        string said = Assert.Single(_said);
        Assert.Contains("1 watt", said, StringComparison.Ordinal);
        Assert.DoesNotContain("6300", said, StringComparison.Ordinal);   // never names the model
    }

    [Fact]
    public void On_a_radio_with_no_floor_it_engages_at_zero_and_says_nothing_of_its_own()
    {
        var c = Rig("FLEX-8600");
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        Assert.Equal(new[] { "transmit set rfpower=0", "transmit set tunepower=0" }, PowerCommands(c));
        Assert.Empty(_said);
    }

    [Fact]
    public void Test_your_microphone_still_runs_at_zero_on_a_6300()
    {
        var c = Rig("FLEX-6300");
        using (c.F.Rig.ZeroWattException(AudioCheckListenMethods.MicTest))
            c.F.Rig.DummyLoadMode = true;
        Drain(c);
        Assert.Equal(new[] { "transmit set rfpower=0", "transmit set tunepower=0" }, PowerCommands(c));
        Assert.Empty(_said);
        // A report of the zero it set is under the floor ceiling: never raised.
        c.F.Vendor.Status("transmit rfpower=0 tunepower=0");
        Drain(c);
        Assert.Equal(2, PowerCommands(c).Count);
    }

    /// <summary>
    /// The way to zero closes behind Test your microphone (repair round 1, item
    /// 6: the mutation leaving it open survived before this test): engaged
    /// through it, Dummy Load mode is at zero; released and engaged again
    /// outside it, it is at the 6300's floor of one watt.
    /// </summary>
    [Fact]
    public void The_way_to_zero_closes_behind_Test_your_microphone()
    {
        var c = Rig("FLEX-6300");
        using (c.F.Rig.ZeroWattException(AudioCheckListenMethods.MicTest))
            c.F.Rig.DummyLoadMode = true;
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=0 tunepower=0");
        c.F.Rig.DummyLoadMode = false;
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=100 tunepower=10");
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        Assert.Equal(new[] { "transmit set rfpower=1", "transmit set tunepower=1" }, PowerCommands(c));
    }

    /// <summary>
    /// The operator's own Dummy Load mode at one watt on a 6300, then Test your
    /// microphone: the rule's zero reaches the wire through the ceiling, the
    /// hold does not raise it back to the floor, and the check's put-back
    /// returns the one watt (the dialog's SetPower path, driven here as it runs).
    /// </summary>
    [Fact]
    public void Test_your_microphone_runs_at_zero_under_the_operators_dummy_load_and_puts_the_floor_back()
    {
        var c = Rig("FLEX-6300");
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=1 tunepower=1");
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();
        var step = AudioCheckPowerRule.Plan(c.F.Rig.RadioModel, AudioCheckListenMethods.MicTest,
            AudioCheckPowerModes.DummyLoad, 10, c.F.Rig.XmitPower, c.F.Rig.DummyLoadMode);
        Assert.Equal(new AudioCheckPowerStep(AudioCheckPowerAct.SetPower, 0), step);
        using (c.F.Rig.AppInitiatedSettingChanges()) c.F.Rig.XmitPower = step.Watts;
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=0");
        Drain(c);
        Assert.Equal(new[] { "transmit set rfpower=0" }, PowerCommands(c));
        using (c.F.Rig.AppInitiatedSettingChanges()) c.F.Rig.XmitPower = 1;
        Drain(c);
        Assert.Equal(new[] { "transmit set rfpower=0", "transmit set rfpower=1" }, PowerCommands(c));
        Assert.True(c.F.Rig.DummyLoadMode);
    }

    [Fact]
    public void Every_other_check_method_gets_the_floor_on_a_6300()
    {
        foreach (var method in Enum.GetValues<AudioCheckListenMethods>().Where(m => m != AudioCheckListenMethods.MicTest))
        {
            var c = Rig("FLEX-6300");
            using (c.F.Rig.ZeroWattException(method))
                c.F.Rig.DummyLoadMode = true;
            Drain(c);
            Assert.Equal(new[] { "transmit set rfpower=1", "transmit set tunepower=1" }, PowerCommands(c));
        }
    }

    [Fact]
    public void On_a_6300_band_memory_is_held_at_the_floor()
    {
        var c = Rig("FLEX-6300");
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=1 tunepower=1");
        c.F.Vendor.Transport.Written.Clear();
        c.F.Vendor.Status("transmit rfpower=100 tunepower=10");
        Drain(c);
        Assert.Equal(new[] { "transmit set rfpower=1", "transmit set tunepower=1" }, PowerCommands(c));
    }

    /// <summary>
    /// Codex's check (repair round 2, item 5): the zero lasted only while the
    /// engagement ran, so a band change during Test your microphone, with band
    /// memory above one watt, had the hold write the 6300's floor of one watt.
    /// The zero holds until the release; after it, Dummy Load mode is at the floor again.
    /// </summary>
    [Fact]
    public void Test_your_microphones_zero_holds_through_a_band_change_until_the_release()
    {
        var c = Rig("FLEX-6300");
        using (c.F.Rig.ZeroWattException(AudioCheckListenMethods.MicTest))
            c.F.Rig.DummyLoadMode = true;
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=0 tunepower=0");
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();
        c.F.Vendor.Status("transmit rfpower=50 tunepower=10");   // band memory, during the test
        Drain(c);
        Assert.Equal(new[] { "transmit set rfpower=0", "transmit set tunepower=0" }, PowerCommands(c));
        // The check's put-back releases it; engaged again outside the test, the floor holds.
        c.F.Vendor.Status("transmit rfpower=0 tunepower=0");
        c.F.Rig.DummyLoadMode = false;
        Drain(c);
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=1 tunepower=1");
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();
        c.F.Vendor.Status("transmit rfpower=50 tunepower=10");
        Drain(c);
        Assert.Equal(new[] { "transmit set rfpower=1", "transmit set tunepower=1" }, PowerCommands(c));
    }

    /// <summary>
    /// The operator's own Dummy Load mode at one watt on a 6300, then Test your
    /// microphone, driven as the dialog's SetPower branch runs it: the zero is
    /// written, and the check's change registered and held (repair round 3, item
    /// 2; Codex's re-check saw the hold write one watt on a band change here).
    /// </summary>
    private static CheckRestorations.Entry MicTestZeroUnderTheOperatorsDummyLoad(RadioCase c)
    {
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=1 tunepower=1");
        Drain(c);
        var step = AudioCheckPowerRule.Plan(c.F.Rig.RadioModel, AudioCheckListenMethods.MicTest,
            AudioCheckPowerModes.DummyLoad, 10, c.F.Rig.XmitPower, c.F.Rig.DummyLoadMode);
        Assert.Equal(new AudioCheckPowerStep(AudioCheckPowerAct.SetPower, 0), step);
        using (c.F.Rig.AppInitiatedSettingChanges()) c.F.Rig.XmitPower = step.Watts;
        var entry = c.F.Rig.CheckRestorations.Register("audio check: power", () => { }, held: true);
        c.F.Rig.DescribeCheckPutBack(entry, CheckPutBack.Power(1, 0));
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=0");
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();
        return entry;
    }

    [Fact]
    public void Test_your_microphones_zero_holds_through_a_band_change_under_the_operators_dummy_load()
    {
        var c = Rig("FLEX-6300");
        MicTestZeroUnderTheOperatorsDummyLoad(c);
        c.F.Vendor.Status("transmit rfpower=80 tunepower=10");   // band memory, while the test owns the key
        Drain(c);
        Assert.DoesNotContain("transmit set rfpower=1", PowerCommands(c));
        Assert.Equal(new[] { "transmit set rfpower=0", "transmit set tunepower=1" }, PowerCommands(c));
    }

    /// <summary>
    /// Codex's round 3 re-check (repair round 4, item 3): the same, but the display
    /// already reads zero when the test starts. The plan used to change nothing, so
    /// nothing was registered, and band memory during the test brought the 1 W back.
    /// </summary>
    [Fact]
    public void Test_your_microphones_zero_holds_when_the_display_already_read_zero()
    {
        var c = Rig("FLEX-6300");
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=0 tunepower=1");    // the display already at zero
        Drain(c);
        var step = AudioCheckPowerRule.Plan(c.F.Rig.RadioModel, AudioCheckListenMethods.MicTest,
            AudioCheckPowerModes.DummyLoad, 10, c.F.Rig.XmitPower, c.F.Rig.DummyLoadMode);
        Assert.Equal(new AudioCheckPowerStep(AudioCheckPowerAct.SetPower, 0), step);
        // As the dialog's SetPower branch runs it.
        using (c.F.Rig.AppInitiatedSettingChanges()) c.F.Rig.XmitPower = step.Watts;
        var entry = c.F.Rig.CheckRestorations.Register("audio check: power", () => { }, held: true);
        c.F.Rig.DescribeCheckPutBack(entry, CheckPutBack.Power(0, step.Watts));
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();
        c.F.Vendor.Status("transmit rfpower=80 tunepower=10");   // band memory, while the test owns the key
        Drain(c);
        Assert.DoesNotContain("transmit set rfpower=1", PowerCommands(c));
        Assert.Equal(new[] { "transmit set rfpower=0", "transmit set tunepower=1" }, PowerCommands(c));
        // Control: once the test releases, the floor is the limit again.
        c.F.Rig.CheckRestorations.Release(entry);
        c.F.Vendor.Status("transmit rfpower=0 tunepower=1");
        c.F.Vendor.Transport.Written.Clear();
        c.F.Vendor.Status("transmit rfpower=80 tunepower=10");
        Drain(c);
        Assert.Equal(new[] { "transmit set rfpower=1", "transmit set tunepower=1" }, PowerCommands(c));
    }

    // ---- repair round 5, item 5: Test your microphone from a displayed zero ----

    private static async Task Pump(RadioCase c, Func<bool> until)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!until() && DateTime.UtcNow < deadline) { Drain(c); await Task.Delay(20); }
        Drain(c);
    }

    /// <summary>
    /// Codex's re-check of round 4: on a FLEX-6300 under the operator's own Dummy
    /// Load mode, transmit power displaying zero, Test your microphone saved that
    /// zero and its restore put the zero back, so the test's end left zero rather
    /// than the floor Dummy Load mode holds. Released the way the dialog releases
    /// it (Stop, Escape, teardown and exit all release the same entry), with no
    /// band report after it.
    /// </summary>
    [Fact]
    public async Task Test_your_microphone_released_from_a_displayed_zero_gives_Dummy_Load_mode_its_floor_back()
    {
        var c = Rig("FLEX-6300");
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=0 tunepower=1");    // the display reads zero
        Drain(c);
        var rig = c.F.Rig;
        var step = AudioCheckPowerRule.Plan(rig.RadioModel, AudioCheckListenMethods.MicTest,
            AudioCheckPowerModes.DummyLoad, 10, rig.XmitPower, rig.DummyLoadMode);
        Assert.Equal(new AudioCheckPowerStep(AudioCheckPowerAct.SetPower, 0), step);
        // As the dialog's SetPower branch runs it: the saved power, the write, then
        // the change remembered with its restore and its put-back record.
        int saved = rig.XmitPower;
        using (rig.AppInitiatedSettingChanges()) rig.XmitPower = step.Watts;
        var entry = rig.CheckRestorations.Register("audio check: power",
            () => rig.RestoreWritesAtReceiveAsync("audio check: power", () =>
            {
                if (!rig.DummyLoadMode) return;   // the operator's Dummy Load mode, still on
                rig.XmitPower = saved;
            }), held: true);
        rig.DescribeCheckPutBack(entry, CheckPutBack.Power(saved, step.Watts));
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();
        rig.CheckRestorations.Release(entry);
        await Pump(c, () => entry.Finished);
        Assert.True(entry.Finished);
        Assert.Contains("transmit set rfpower=1", PowerCommands(c));
        Assert.DoesNotContain("transmit set rfpower=0", PowerCommands(c));
    }

    [Fact]
    public async Task Control_a_check_put_back_with_Dummy_Load_mode_off_is_written_as_saved()
    {
        // Without the operator's Dummy Load mode there is no floor to keep: a check's
        // put-back of a low power goes out as it was saved.
        var c = Rig("FLEX-6300");
        c.F.Vendor.Status("transmit rfpower=0 tunepower=1");
        Drain(c);
        var rig = c.F.Rig;
        using (rig.AppInitiatedSettingChanges()) rig.XmitPower = 20;
        Drain(c);
        var entry = rig.CheckRestorations.Register("audio check: power",
            () => rig.RestoreWritesAtReceiveAsync("audio check: power", () => rig.XmitPower = 0), held: true);
        c.F.Vendor.Transport.Written.Clear();
        rig.CheckRestorations.Release(entry);
        await Pump(c, () => entry.Finished);
        Assert.Equal(new[] { "transmit set rfpower=0" }, PowerCommands(c));
    }

    /// <summary>
    /// And the check's zero reaches the radio (Codex, the same re-check): the
    /// ordinary write skipped a value equal to FlexLib's cache, which here reads an
    /// operator's zero the radio has not answered, so the radio never got the
    /// check's zero. A value is skipped only when the radio's own word is it.
    /// </summary>
    [Fact]
    public void Test_your_microphones_zero_is_sent_when_only_the_cache_reads_zero()
    {
        var c = Rig("FLEX-6300");
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=1 tunepower=1");
        Drain(c);
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (!command.StartsWith("transmit set rfpower=0", StringComparison.Ordinal)) answer!(command);
        };
        c.F.Rig.XmitPower = 0;                                    // the display reads zero; the radio has not answered
        Drain(c);
        Assert.Equal(0, c.F.Rig.XmitPower);
        c.F.Vendor.Transport.Written.Clear();
        using (c.F.Rig.AppInitiatedSettingChanges()) c.F.Rig.XmitPower = 0;   // the check's zero
        Drain(c);
        Assert.Equal(new[] { "transmit set rfpower=0" }, PowerCommands(c));
    }

    [Fact]
    public void Control_a_zero_the_radio_reported_is_not_sent_again()
    {
        var c = Rig("FLEX-6300");
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=0 tunepower=1");
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();
        using (c.F.Rig.AppInitiatedSettingChanges()) c.F.Rig.XmitPower = 0;
        Drain(c);
        Assert.Empty(PowerCommands(c));
    }

    [Fact]
    public void A_transmit_power_write_while_Test_your_microphone_owns_the_key_goes_out_at_zero()
    {
        var c = Rig("FLEX-6300");
        MicTestZeroUnderTheOperatorsDummyLoad(c);
        c.F.Rig.XmitPower = 5;
        c.F.Rig.TunePower = 5;
        Drain(c);
        // Transmit power is already at its zero ceiling and tune at the floor: nothing to write.
        Assert.Empty(PowerCommands(c));
        Assert.Equal(0, c.F.Rig.XmitPower);
        Assert.Equal(1, c.F.Rig.TunePower);
    }

    [Fact]
    public void After_Test_your_microphone_releases_the_operators_floor_comes_back_and_is_held()
    {
        var c = Rig("FLEX-6300");
        var entry = MicTestZeroUnderTheOperatorsDummyLoad(c);
        c.F.Vendor.Status("transmit rfpower=80 tunepower=10");
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=0 tunepower=1");
        // The test unkeys: its change is released, then its put-back writes the floor.
        c.F.Rig.CheckRestorations.Release(entry);
        c.F.Vendor.Transport.Written.Clear();
        using (c.F.Rig.AppInitiatedSettingChanges()) c.F.Rig.XmitPower = 1;
        Drain(c);
        Assert.Equal(new[] { "transmit set rfpower=1" }, PowerCommands(c));
        // And the floor holds against band memory again, as before the test.
        c.F.Vendor.Status("transmit rfpower=1");
        c.F.Vendor.Transport.Written.Clear();
        c.F.Vendor.Status("transmit rfpower=80 tunepower=10");
        Drain(c);
        Assert.Equal(new[] { "transmit set rfpower=1", "transmit set tunepower=1" }, PowerCommands(c));
    }

    /// <summary>
    /// Codex's round 3 re-check (repair round 4, item 2): on a 6300, after Test your
    /// microphone releases, the radio's last word is the test's zero and the floor's
    /// put-back of 1 W is not answered yet. A typed refusal must not say "held at 1 watt".
    /// </summary>
    [Fact]
    public void After_the_test_releases_the_floor_is_not_said_as_held_before_the_radio_takes_it()
    {
        var c = Rig("FLEX-6300");
        var entry = MicTestZeroUnderTheOperatorsDummyLoad(c);
        c.F.Vendor.Status("transmit rfpower=0 tunepower=1");
        Drain(c);
        c.F.Rig.CheckRestorations.Release(entry);
        var held = new List<int>();
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith("transmit set rfpower", StringComparison.Ordinal)) held.Add(c.F.Vendor.LastSequence);
            else answer!(command);
        };
        using (c.F.Rig.AppInitiatedSettingChanges()) c.F.Rig.XmitPower = 1;   // the put-back of the floor
        Drain(c);
        Assert.Contains("transmit set rfpower=1", PowerCommands(c));
        string? Refusal() => PowerFieldLimits.TypedRefusal(c.F.Rig.RadioModel, c.F.Rig.CurrentPowerCeiling(), c.F.Rig.CurrentPowerScale(), 5,
            c.F.Rig.PowerTheRadioConfirmed(tune: false), c.F.Rig.PowerTheRadioMayBeAt(tune: false));
        Assert.Equal("Dummy Load mode is on. Its limit is 1 watt.", Refusal());
        // Control: once the radio accepts the watt, it is held.
        c.F.Vendor.ReplyOk(held.Last());
        Drain(c);
        Assert.Equal("Dummy Load mode is on. Power is held at 1 watt.", Refusal());
    }

    /// <summary>
    /// Codex's sequence (repair round 3, item 3): Dummy Load mode on and the radio
    /// not answering its writes, the field asks for the limit, and the ordinary
    /// write moves the display to it before any reply. A typed value above the
    /// limit must not say the power is held: the radio still says 100.
    /// </summary>
    [Fact]
    public void A_typed_refusal_after_an_unanswered_write_does_not_say_held()
    {
        var c = Rig("FLEX-8600");
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (!command.StartsWith("transmit set", StringComparison.Ordinal)) c.Respond(command);
        };
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        c.F.Rig.XmitPower = 0;              // the field asks for the limit
        Drain(c);
        Assert.Equal(0, c.F.Rig.XmitPower); // the display moved; the radio has not answered
        var scale = c.F.Rig.CurrentPowerScale();
        string? said = PowerFieldLimits.TypedRefusal(c.F.Rig.RadioModel, c.F.Rig.CurrentPowerCeiling(), scale, 50,
            c.F.Rig.PowerTheRadioConfirmed(tune: false), c.F.Rig.PowerTheRadioMayBeAt(tune: false));
        Assert.Equal("Dummy Load mode is on. Its limit is zero, but the radio is at 100 watts.", said);
        // Control: the display, which the field read until this repair, says held.
        Assert.Contains("held", PowerFieldLimits.TypedRefusal(c.F.Rig.RadioModel, c.F.Rig.CurrentPowerCeiling(), scale, 50,
            c.F.Rig.XmitPower), StringComparison.Ordinal);
    }

    [Fact]
    public void Release_puts_back_the_value_at_engagement()
    {
        var c = Rig("FLEX-6300");
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();
        c.F.Rig.DummyLoadMode = false;
        Drain(c);
        Assert.False(c.F.Rig.DummyLoadMode);
        Assert.Equal(new[] { "transmit set rfpower=100", "transmit set tunepower=10" }, PowerCommands(c));
    }

    // ---- repair round 6, item 2: the floor owed after Test your microphone survives a dropped link ----

    /// <summary>
    /// Test your microphone started from a displayed zero under the operator's own
    /// Dummy Load mode on a FLEX-6300, run the way the dialog runs it, and still
    /// holding the key. Returns the entry, its put-back not yet run.
    /// </summary>
    private static CheckRestorations.Entry MicTestFromADisplayedZero(RadioCase c, bool dummyLoad = true)
    {
        if (dummyLoad) { c.F.Rig.DummyLoadMode = true; Drain(c); }
        c.F.Vendor.Status("transmit rfpower=0 tunepower=1");    // the display reads zero
        Drain(c);
        var rig = c.F.Rig;
        int saved = rig.XmitPower;
        Assert.Equal(0, saved);
        using (rig.AppInitiatedSettingChanges()) rig.XmitPower = 0;
        var entry = rig.CheckRestorations.Register("audio check: power",
            () => rig.RestoreWritesAtReceiveAsync("audio check: power", () => rig.XmitPower = saved), held: true);
        rig.DescribeCheckPutBack(entry, CheckPutBack.Power(saved, 0));
        Drain(c);
        c.F.Vendor.Transport.Written.Clear();
        return entry;
    }

    /// <summary>
    /// Codex's re-check of round 5: the release would write the 1 watt floor, but
    /// the record said <c>Power(0, 0)</c>, a change of nothing, so a link dropped
    /// before the receive-gated put-back left no debt and the reconnect owed nothing,
    /// leaving the radio at the test's zero. The debt now names the floor.
    /// </summary>
    [Fact]
    public async Task A_link_dropped_before_the_put_back_leaves_the_floor_owed_and_the_next_connect_writes_it()
    {
        var c = Rig("FLEX-6300");
        string serial = c.F.Vendor.Radio.Serial;
        MicTestFromADisplayedZero(c);
        Assert.Contains(CheckPutBack.Power(1, 0), c.F.Rig.CheckPutBacksOwed());
        // The link drops while the test holds the key: the teardown keeps the reminder.
        var store = new CheckRestoreReminderStore(System.IO.Path.Combine(RadioConfig.AppDataRoot, "dl-drop-" + Guid.NewGuid().ToString("N")));
        c.F.Rig.CheckRestoreRemindersOverride = store;
        c.F.Rig.NoteCheckRestoreReminder(FlexBase.CheckRestoreUnconfirmed);
        Assert.Equal(new[] { CheckPutBack.Power(1, 0) }, store.PutBacksFor(serial));

        // The next connect finds the radio still at the test's zero and puts the floor back.
        using var next = new RadioCase(serial);
        next.F.Rig.CheckRestoreRemindersOverride = store;
        next.F.Rig.CheckRestoreBriefingOverride = new ConnectBriefing(_ => { }, () => { });
        next.F.Rig.RestoreWriteWait = TimeSpan.FromSeconds(2);
        Field(next.F.Vendor.Radio, "_rfPower", 0);
        next.F.Vendor.Transport.Written.Clear();
        typeof(FlexBase).GetMethod("AnnounceCheckRestoreReminder", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(next.F.Rig, null);
        Task task = next.F.Rig.CheckPutBackTask;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!task.IsCompleted && DateTime.UtcNow < deadline) { Drain(next); await Task.Delay(5); }
        await task.WaitAsync(TimeSpan.FromSeconds(1));
        Drain(next);
        Assert.Contains("transmit set rfpower=1", next.F.Vendor.Transport.Commands);
    }

    [Fact]
    public async Task Control_a_put_back_that_ran_while_connected_leaves_nothing_owed()
    {
        var c = Rig("FLEX-6300");
        var entry = MicTestFromADisplayedZero(c);
        c.F.Rig.CheckRestorations.Release(entry);
        await Pump(c, () => entry.Finished);
        Assert.Contains("transmit set rfpower=1", PowerCommands(c));
        Assert.Empty(c.F.Rig.CheckPutBacksOwed());
    }

    [Fact]
    public void Control_with_Dummy_Load_mode_off_a_zero_put_back_owes_nothing()
    {
        // Nothing raises a put-back off Dummy Load mode, so zero to zero is no change.
        var c = Rig("FLEX-6300");
        MicTestFromADisplayedZero(c, dummyLoad: false);
        Assert.Empty(c.F.Rig.CheckPutBacksOwed());
    }

    // ---- repair round 6, item 3: no power claim from a stale or placeholder reading ----

    /// <summary>
    /// Codex's re-check of round 5: Dummy Load mode engages on a FLEX-6300, and the
    /// radio reports transmit power at 80 after the floor's write went out and
    /// before it answered. Both writes are then accepted, but the transmit one is
    /// unsettled and the radio's last word is 80: "power is held at 1 watt" is not
    /// the radio's word, so the limit is said instead.
    /// </summary>
    [Fact]
    public void On_a_6300_the_floor_is_not_said_as_held_when_the_radio_last_said_80()
    {
        var c = Rig("FLEX-6300");
        var held = new List<int>();
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith("transmit set", StringComparison.Ordinal)) held.Add(c.F.Vendor.LastSequence);
            else answer!(command);
        };
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        Assert.Equal(new[] { "transmit set rfpower=1", "transmit set tunepower=1" }, PowerCommands(c));
        c.F.Vendor.Status("transmit rfpower=80");                 // before the answers
        foreach (int seq in held.ToList()) c.F.Vendor.ReplyOk(seq);
        Drain(c);
        Assert.Equal(80, c.F.Rig.RfPowerRadioWord);
        Assert.Contains(Lexicon.Get("audio.transmit_hold.dummy_load_floor_limit", ("watts", "1 watt")), _said);
        Assert.DoesNotContain(_said, s => s.Contains("held at", StringComparison.Ordinal));
    }

    [Fact]
    public void Control_on_a_6300_the_floor_the_radio_took_with_nothing_between_is_said_as_held()
    {
        var c = Rig("FLEX-6300");
        var held = new List<int>();
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith("transmit set", StringComparison.Ordinal)) held.Add(c.F.Vendor.LastSequence);
            else answer!(command);
        };
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        foreach (int seq in held.ToList()) c.F.Vendor.ReplyOk(seq);
        Drain(c);
        Assert.Equal(new[] { Lexicon.Get("audio.transmit_hold.dummy_load_floor", ("watts", "1 watt")) }, _said);
    }

    // ---- repair round 7, item 2: no floor sentence for a mode already off ----

    /// <summary>Holds the radio's answer to every power write while <paramref name="holding"/>
    /// says so, keeping their sequence numbers; other commands are answered as usual.</summary>
    private static List<int> HoldPowerAnswersWhile(RadioCase c, Func<bool> holding)
    {
        var held = new List<int>();
        var answer = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (holding() && command.StartsWith("transmit set", StringComparison.Ordinal)) held.Add(c.F.Vendor.LastSequence);
            else answer!(command);
        };
        return held;
    }

    /// <summary>
    /// Codex's re-check of round 6: Dummy Load mode on a FLEX-6300, both floor writes
    /// out, then the mode turned off and its put-back to 100 accepted, and only then
    /// the old floor answers. "Dummy Load mode on. This rig cannot run at zero, ..."
    /// was said with the mode off and the power confirmed at 100.
    /// </summary>
    [Fact]
    public void On_a_6300_the_floors_late_answer_says_nothing_once_Dummy_Load_mode_is_off()
    {
        var c = Rig("FLEX-6300");
        bool holding = true;
        var held = HoldPowerAnswersWhile(c, () => holding);
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        Assert.Equal(new[] { "transmit set rfpower=1", "transmit set tunepower=1" }, PowerCommands(c));
        holding = false;
        c.F.Rig.DummyLoadMode = false;                            // the put-back is answered at once
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=100 tunepower=10");
        Drain(c);
        Assert.False(c.F.Rig.DummyLoadMode);
        foreach (int seq in held.ToList()) c.F.Vendor.ReplyOk(seq);   // the floor's late answers
        Drain(c);
        Assert.DoesNotContain(_said, s => s.StartsWith("Dummy Load mode", StringComparison.Ordinal));
    }

    /// <summary>
    /// Control, and the episode half: off and on again before the first episode's
    /// answers come. Dummy Load mode is on when they arrive, but they answer the
    /// earlier episode, so only the new episode's own answers say the floor, once.
    /// </summary>
    [Fact]
    public void Control_on_a_6300_only_the_current_episodes_answers_say_the_floor()
    {
        var c = Rig("FLEX-6300");
        bool holding = true;
        var held = HoldPowerAnswersWhile(c, () => holding);
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        var first = held.ToList();
        held.Clear();
        holding = false;
        c.F.Rig.DummyLoadMode = false;
        Drain(c);
        c.F.Vendor.Status("transmit rfpower=100 tunepower=10");
        Drain(c);
        holding = true;
        c.F.Rig.DummyLoadMode = true;                             // a second episode, its writes held too
        Drain(c);
        var second = held.ToList();
        Assert.Equal(2, second.Count);
        foreach (int seq in first) c.F.Vendor.ReplyOk(seq);       // the first episode's late answers
        Drain(c);
        Assert.DoesNotContain(_said, s => s.StartsWith("Dummy Load mode", StringComparison.Ordinal));
        foreach (int seq in second) c.F.Vendor.ReplyOk(seq);
        Drain(c);
        Assert.Single(_said, s => s.StartsWith("Dummy Load mode on", StringComparison.Ordinal));
    }

    /// <summary>A radio that has reported transmit power at 80 and tune power only as zero, with no transmit profile yet.</summary>
    private RadioCase RigWithAPlaceholderTuneZero(bool profileHeard)
    {
        var c = Rig("FLEX-8600", "transmit rfpower=80 tunepower=0");
        long now = 1_000_000;
        c.F.Rig.PowerReportClock = () => now;
        Field(c.F.Rig, "_firstPowerReportMs", now);
        now += FlexBase.PlaceholderWindowMs;                      // the window has closed: a reading, not evidence
        if (profileHeard) Field(c.F.Rig, "_transmitProfileHeard", true);
        Assert.True(c.F.Rig.TunePowerReported);
        return c;
    }

    /// <summary>
    /// Codex's re-check of round 5: a provisional startup tune zero, taken as a
    /// reading once the window closed, became the radio's word, and Dummy Load
    /// mode's warning said "Tune power is at zero, so nothing goes out" from it.
    /// </summary>
    [Fact]
    public void The_dummy_load_warning_never_says_zero_from_a_startup_placeholder()
    {
        var c = RigWithAPlaceholderTuneZero(profileHeard: false);
        c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=0");
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        string said = Assert.Single(_said);
        Assert.Contains("Transmit power is at 80 watts", said, StringComparison.Ordinal);
        Assert.Contains("Tune power is not known yet", said, StringComparison.Ordinal);
        Assert.DoesNotContain(Lexicon.Get("audio.transmit_hold.no_rf"), said, StringComparison.Ordinal);
    }

    [Fact]
    public void Control_an_established_tune_zero_is_said_as_zero()
    {
        var c = RigWithAPlaceholderTuneZero(profileHeard: true);
        c.F.Vendor.Status("transmit tx_rf_power_changes_allowed=0");
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        string said = Assert.Single(_said);
        Assert.Contains("Tune power is at " + Lexicon.Get("audio.transmit_hold.no_rf"), said, StringComparison.Ordinal);
    }

    /// <summary>
    /// And the equal-value write check never takes a placeholder zero as settled:
    /// a write of zero is sent, because the radio may not be at zero at all.
    /// </summary>
    [Fact]
    public void A_write_of_zero_over_a_placeholder_zero_is_sent()
    {
        var c = RigWithAPlaceholderTuneZero(profileHeard: false);
        // Nor does a field's refusal claim the power is held at it.
        Assert.Null(c.F.Rig.PowerTheRadioConfirmed(tune: true));
        using (c.F.Rig.AppInitiatedSettingChanges()) c.F.Rig.TunePower = 0;
        Drain(c);
        Assert.Equal(new[] { "transmit set tunepower=0" }, PowerCommands(c));
        // The radio accepted it: now zero is its word.
        Assert.Equal(0, c.F.Rig.PowerTheRadioConfirmed(tune: true));
    }

    /// <summary>
    /// Repair round 7, item 3 (Codex's power re-check of round 6): after the radio
    /// accepts the zero, a status report of the same zero confirms it. The field
    /// still knows the zero, and the same zero is not sent again.
    /// </summary>
    [Fact]
    public void An_accepted_zero_stays_known_after_a_matching_report()
    {
        var c = RigWithAPlaceholderTuneZero(profileHeard: false);
        using (c.F.Rig.AppInitiatedSettingChanges()) c.F.Rig.TunePower = 0;
        Drain(c);
        Assert.Equal(0, c.F.Rig.PowerTheRadioConfirmed(tune: true));
        c.F.Vendor.Status("transmit tunepower=0");                // the radio's report, matching
        Drain(c);
        Assert.Equal(0, c.F.Rig.PowerTheRadioConfirmed(tune: true));
        c.F.Vendor.Transport.Written.Clear();
        using (c.F.Rig.AppInitiatedSettingChanges()) c.F.Rig.TunePower = 0;
        Drain(c);
        Assert.Empty(PowerCommands(c));
    }

    /// <summary>Control: a matching report confirms an ACCEPTANCE only. A placeholder
    /// zero reported again is still not the radio's word, and a zero is still sent.</summary>
    [Fact]
    public void Control_a_placeholder_zero_reported_again_is_still_not_known()
    {
        var c = RigWithAPlaceholderTuneZero(profileHeard: false);
        c.F.Vendor.Status("transmit tunepower=0");
        Drain(c);
        Assert.Null(c.F.Rig.PowerTheRadioConfirmed(tune: true));
        using (c.F.Rig.AppInitiatedSettingChanges()) c.F.Rig.TunePower = 0;
        Drain(c);
        Assert.Equal(new[] { "transmit set tunepower=0" }, PowerCommands(c));
    }

    [Fact]
    public void Control_a_write_of_zero_over_an_established_zero_is_not_sent()
    {
        var c = RigWithAPlaceholderTuneZero(profileHeard: true);
        using (c.F.Rig.AppInitiatedSettingChanges()) c.F.Rig.TunePower = 0;
        Drain(c);
        Assert.Empty(PowerCommands(c));
        Assert.Equal(0, c.F.Rig.PowerTheRadioConfirmed(tune: true));
    }
}
