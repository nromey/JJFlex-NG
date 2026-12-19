using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Threading;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Settings' Audio tab and the Audio Devices picker opened from it, with the
/// alert and meter sound devices.
/// <list type="bullet">
/// <item>A saved alert or meter device that is not connected (a USB headset
/// unplugged) showed the first device instead, and OK wrote that over the
/// saved one, so plugging the headset back in did not bring the choice back.
/// It is now its own last item, selected, and an untouched combo commits
/// nothing.</item>
/// <item>Opened from Settings, the picker wrote the alert and meter devices
/// and the transmit rate into Settings' copy of the config and announced them
/// as saved; Settings saves them only at its own OK or Apply. The picker now
/// says so.</item>
/// </list>
/// </summary>
/// <remarks>
/// <b>Windowless and silent.</b> The test thread is MTA throughout; the helpers
/// are pure, and the round trips (repair 2) build Settings and the picker as
/// uninitialized objects (no constructor, no window) holding bare combo boxes
/// on a private STA thread, with no presentation source, a fixed device list
/// and no live device switch. The rest reads source text. Nothing opens a
/// sound device.
/// </remarks>
public sealed class SettingsDeviceChoiceKeptTests
{
    private const string Missing = "MISSING";
    private const string Same = "SAME";

    private static readonly List<(int deviceNumber, string name)> Devices = new()
    {
        (-1, "Windows Default"), (0, "Speakers"), (1, "Headset"),
    };

    [Fact]
    public void A_saved_alert_device_that_is_not_connected_is_shown_as_missing_and_commits_itself()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var (items, selected) = SettingsDialog.AlertDeviceItems(Devices, saved: 4, Missing);
        Assert.Equal(new[] { "Windows Default", "Speakers", "Headset", Missing }, items);
        Assert.Equal(3, selected);
        // The missing row commits the number it stands for (repair 2), so what
        // it says is what OK saves; no selection still commits nothing.
        Assert.Equal(4, SettingsDialog.MissingRowFor(Devices, 4, meter: false));
        Assert.Equal(4, SettingsDialog.DeviceNumberToCommit(Devices, selected, firstIsSameAsAlerts: false, missingStandsFor: 4));
        Assert.Null(SettingsDialog.DeviceNumberToCommit(Devices, -1, firstIsSameAsAlerts: false, missingStandsFor: 4));
    }

    [Fact]
    public void A_saved_meter_device_that_is_not_connected_is_shown_as_missing_and_commits_itself()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var (items, selected) = SettingsDialog.MeterDeviceItems(Devices, saved: 4, Same, Missing);
        Assert.Equal(new[] { Same, "Windows Default", "Speakers", "Headset", Missing }, items);
        Assert.Equal(4, selected);
        Assert.Equal(4, SettingsDialog.MissingRowFor(Devices, 4, meter: true));
        Assert.Null(SettingsDialog.MissingRowFor(Devices, -1, meter: true));   // Same as Alerts is never missing
        Assert.Equal(4, SettingsDialog.DeviceNumberToCommit(Devices, selected, firstIsSameAsAlerts: true, missingStandsFor: 4));
    }

    [Fact]
    public void Control_a_connected_saved_device_is_selected_and_commits_itself()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var alert = SettingsDialog.AlertDeviceItems(Devices, saved: 1, Missing);
        Assert.DoesNotContain(Missing, alert.items);
        Assert.Equal(2, alert.selected);
        Assert.Equal(1, SettingsDialog.DeviceNumberToCommit(Devices, alert.selected, firstIsSameAsAlerts: false));

        var meter = SettingsDialog.MeterDeviceItems(Devices, saved: 1, Same, Missing);
        Assert.DoesNotContain(Missing, meter.items);
        Assert.Equal(3, meter.selected);
        Assert.Equal(1, SettingsDialog.DeviceNumberToCommit(Devices, meter.selected, firstIsSameAsAlerts: true));

        // The defaults: Windows Default for alerts, Same as Alerts for meters.
        Assert.Equal(0, SettingsDialog.AlertDeviceItems(Devices, saved: -1, Missing).selected);
        var sameAsAlerts = SettingsDialog.MeterDeviceItems(Devices, saved: -1, Same, Missing);
        Assert.Equal(0, sameAsAlerts.selected);
        Assert.DoesNotContain(Missing, sameAsAlerts.items);
        Assert.Equal(-1, SettingsDialog.DeviceNumberToCommit(Devices, 0, firstIsSameAsAlerts: true));
    }

    [Fact]
    public void Choosing_a_connected_device_over_the_missing_one_commits_the_choice()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.Equal(0, SettingsDialog.DeviceNumberToCommit(Devices, 1, firstIsSameAsAlerts: false));
        Assert.Equal(0, SettingsDialog.DeviceNumberToCommit(Devices, 2, firstIsSameAsAlerts: true));
        Assert.Null(SettingsDialog.DeviceNumberToCommit(Devices, -1, firstIsSameAsAlerts: false));
    }

    [Fact]
    public void Settings_fills_and_commits_both_combos_through_the_helpers_against_the_list_it_showed()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string main = Source("SettingsDialog.xaml.cs");
        string audio = Source("SettingsDialog.Audio.cs");

        Assert.Contains("FillDeviceCombosAtOpen();", main);
        Assert.Contains("CommitDeviceChoices();", main);
        // Nothing in the main file writes the two device numbers or fills the combos.
        Assert.Empty(Occurrences(main, "_audioConfig.EarconDeviceNumber ="));
        Assert.Empty(Occurrences(main, "_audioConfig.MeterDeviceNumber ="));
        Assert.DoesNotContain("EarconDeviceCombo.Items.Add", main);
        Assert.DoesNotContain("MeterDeviceCombo.Items.Add", main);

        // The commit, against the list the combos were filled from, with each
        // missing row's number; the only writers of the two numbers here.
        Assert.Contains("DeviceNumberToCommit(_shownOutputDevices, EarconDeviceCombo.SelectedIndex,\n                    firstIsSameAsAlerts: false, _alertMissingStandsFor, _alertPendingStandsFor) is int alertDev", audio);
        Assert.Contains("DeviceNumberToCommit(_shownOutputDevices, MeterDeviceCombo.SelectedIndex,\n                    firstIsSameAsAlerts: true, _meterMissingStandsFor, _meterPendingStandsFor) is int meterDev", audio);
        Assert.Single(Occurrences(audio, "_audioConfig.EarconDeviceNumber ="));
        Assert.Single(Occurrences(audio, "_audioConfig.MeterDeviceNumber ="));
        Assert.Contains(GetCall + "\"settings.audio.saved_device_missing\")", audio);

        // Both of Settings' doors open the picker through the one place that
        // starts it on this tab's choices and tells it what Settings saved.
        Assert.Single(Occurrences(audio, "new AudioDevicesDialog("));
        Assert.Equal(2, Occurrences(audio, "PickerFollowingSettings();").Count);
        Assert.Contains("picker.FollowSettings(alert, meter, _devicesSaved);", audio);
        Assert.Equal(2, Occurrences(audio, "ShowPickerDeviceChoices(").Count - 1);   // two calls and the declaration

        // A successful commit (after SettingsApplied, never on a refusal) moves the saved row.
        int applied = main.IndexOf("SettingsApplied?.Invoke();", StringComparison.Ordinal);
        int committed = main.IndexOf("DeviceChoicesCommitted(closing);", StringComparison.Ordinal);
        Assert.True(applied > 0 && committed > applied, "DeviceChoicesCommitted must follow SettingsApplied in ApplyAllSettings");
    }

    [Fact]
    public void The_missing_device_item_has_words()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string text = Lexicon.Get("settings.audio.saved_device_missing");
        Assert.False(string.IsNullOrWhiteSpace(text));
        Assert.NotEqual("settings.audio.saved_device_missing", text);
    }

    // ── The picker opened from Settings ──

    private static AudioDevicesDialog Picker(AudioOutputConfig? config, Action? persist)
    {
        var dlg = (AudioDevicesDialog)RuntimeHelpers.GetUninitializedObject(typeof(AudioDevicesDialog));
        typeof(AudioDevicesDialog).GetField("_audioConfig", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(dlg, config);
        typeof(AudioDevicesDialog).GetField("_persistAudioConfig", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(dlg, persist);
        return dlg;
    }

    [Fact]
    public void The_picker_knows_when_Settings_holds_its_alert_and_meter_choices()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(Picker(new AudioOutputConfig(), null).HeldForSettings);          // Settings' two doors
        Assert.False(Picker(new AudioOutputConfig(), () => { }).HeldForSettings);   // the Audio menu saves its own
        Assert.False(Picker(null, null).HeldForSettings);                           // the Fix tool writes no config
    }

    [Fact]
    public void Opened_from_Settings_the_receipt_says_saved_only_for_what_was_saved_here()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string saved = Lexicon.Get("audio.device.saved");
        string held = Lexicon.Get("audio.device.held_for_settings");
        Assert.NotEqual("audio.device.held_for_settings", held);
        string rate = "Transmit audio quality: High, from your next connection";

        // Codex's B3: only the alert device, meter device or rate changed, so
        // nothing was saved here. No "saved" opener; the radio devices' own
        // lines, then what waits for Settings.
        string onlyHeld = AudioDevicesDialog.OkReceipt(
            new[] { "Radio audio output: Speakers, unchanged" }, wroteHere: false, hosted: true,
            heldChanged: true, new[] { rate });
        Assert.DoesNotContain(saved, onlyHeld);
        Assert.Equal("Radio audio output: Speakers, unchanged. " + held + " " + rate + ".", onlyHeld);
        Assert.Equal(held, AudioDevicesDialog.OkReceipt(
            Array.Empty<string>(), wroteHere: false, hosted: true, heldChanged: true, Array.Empty<string>()));

        // Control: a radio device written here does open with "saved".
        Assert.Equal(saved + " Radio audio output: Headset. " + held + " " + rate + ".",
            AudioDevicesDialog.OkReceipt(new[] { "Radio audio output: Headset" }, wroteHere: true, hosted: true,
                heldChanged: true, new[] { rate }));

        // Nothing saved, nothing held: never "saved", never empty.
        string nothing = AudioDevicesDialog.OkReceipt(
            Array.Empty<string>(), wroteHere: false, hosted: true, heldChanged: false, Array.Empty<string>());
        Assert.Equal(Lexicon.Get("settings.audio.picker_nothing_changed"), nothing);
        Assert.NotEqual("settings.audio.picker_nothing_changed", nothing);
    }

    [Fact]
    public void Control_from_any_other_door_the_receipt_is_as_before()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string saved = Lexicon.Get("audio.device.saved");
        Assert.Equal(saved, AudioDevicesDialog.OkReceipt(
            Array.Empty<string>(), wroteHere: false, hosted: false, heldChanged: false, Array.Empty<string>()));
        Assert.Equal(saved + " A. B.", AudioDevicesDialog.OkReceipt(
            new[] { "A", "B" }, wroteHere: false, hosted: false, heldChanged: false, Array.Empty<string>()));
    }

    [Fact]
    public void The_picker_s_OK_commits_through_one_method_and_speaks_the_receipt()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string src = Source("AudioDevicesDialog.xaml.cs");
        Assert.Contains("heldChanged = CommitAlertMeterAndRate(saved, held);", src);
        Assert.Contains("if (!HeldForSettings) saved.Add(TxRateReceipt(TxRates[txIdx]));", src);
        Assert.Contains("ScreenReaderOutput.Speak(OkReceipt(saved, wroteHere: _radioDevicesWritten, HeldForSettings, heldChanged, held),", src);
        // Every write of a radio device or the audio system marks the OK as having saved something.
        Assert.Equal(Occurrences(src, "_devices!.SetConfiguredDevice(").Count
                + Occurrences(src, "_devices!.SetFollowWindowsDefault(").Count + 1,   // + the audio system
            Occurrences(src, "_radioDevicesWritten = true;").Count);
        // Only OkReceipt builds the receipt.
        int receiptAt = src.IndexOf("internal static string OkReceipt(", StringComparison.Ordinal);
        Assert.True(receiptAt > 0);
        Assert.All(Occurrences(src, GetCall + "\"audio.device.saved\")"), at => Assert.True(at > receiptAt));
        // The picker fills its two combos with Settings' helpers, not a fallback of its own.
        Assert.Contains("SettingsDialog.AlertDeviceItems(devices, savedAlert, savedMissing, selectAlert, chosenMissing)", src);
        Assert.Contains("SettingsDialog.MeterDeviceItems(devices, savedMeter, \"Same as alerts\", savedMissing, selectMeter, chosenMissing)", src);
        Assert.DoesNotContain("AlertDeviceCombo.SelectedIndex = 0;", src);
    }

    // ── Repair 2: the round trips, on bare combo boxes ──

    private static readonly BindingFlags Inst = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private static void Set(object target, string field, object? value) =>
        target.GetType().GetField(field, Inst)!.SetValue(target, value);

    private static object? Call(object target, string method, params object?[] args) =>
        target.GetType().GetMethod(method, Inst)!.Invoke(target, args);

    private static T Get<T>(object target, string field) => (T)target.GetType().GetField(field, Inst)!.GetValue(target)!;

    private static string MissingText => Lexicon.Get("settings.audio.saved_device_missing");

    /// <summary>Settings with only its Audio tab's two device combos, on a fixed device list.</summary>
    private static SettingsDialog Settings(AudioOutputConfig config)
    {
        var dlg = (SettingsDialog)RuntimeHelpers.GetUninitializedObject(typeof(SettingsDialog));
        Set(dlg, "_audioConfig", config);
        Set(dlg, "EarconDeviceCombo", new ComboBox());
        Set(dlg, "MeterDeviceCombo", new ComboBox());
        Set(dlg, "_shownOutputDevices", new List<(int deviceNumber, string name)>());
        Set(dlg, "_outputDevicesSource", (Func<List<(int deviceNumber, string name)>>)(() => new(Devices)));
        Call(dlg, "FillDeviceCombosAtOpen");
        return dlg;
    }

    /// <summary>
    /// Audio Devices opened from a door with a config: its two device combos
    /// and the rate combo (nothing selected, so the rate is not touched), the
    /// device fill its constructor runs, and no persist callback when hosted.
    /// </summary>
    private static AudioDevicesDialog OpenPicker(AudioOutputConfig config, bool hosted,
        List<(int deviceNumber, string name)>? devices = null)
    {
        var dlg = (AudioDevicesDialog)RuntimeHelpers.GetUninitializedObject(typeof(AudioDevicesDialog));
        Set(dlg, "_audioConfig", config);
        Set(dlg, "_persistAudioConfig", hosted ? null : (Action)(() => { }));
        Set(dlg, "AlertDeviceCombo", new ComboBox());
        Set(dlg, "MeterDeviceCombo", new ComboBox());
        Set(dlg, "TxRateCombo", new ComboBox());
        Set(dlg, "_heldBaseline", (config.EarconDeviceNumber, config.MeterDeviceNumber, config.OpusTxSampleRate));
        dlg.FillAlertAndMeterCombos(devices ?? new List<(int deviceNumber, string name)>(Devices),
            config.EarconDeviceNumber, config.MeterDeviceNumber, config.EarconDeviceNumber, config.MeterDeviceNumber);
        return dlg;
    }

    /// <summary>What Settings' doors do: start the picker on this tab's choices and what Settings saved.</summary>
    private static void FollowSettings(SettingsDialog settings, AudioDevicesDialog picker)
    {
        var (alert, meter) = ((int, int))Call(settings, "ShownDeviceChoices")!;
        picker.FollowSettings(alert, meter, Get<(int, int, int)>(settings, "_devicesSaved"));
    }

    private static ComboBox Combo(object dlg, string name) => Get<ComboBox>(dlg, name);

    private static List<string> Items(ComboBox combo)
    {
        var items = new List<string>();
        foreach (var item in combo.Items) items.Add((string)item);
        return items;
    }

    [Fact]
    public void After_a_successful_Apply_replaces_a_missing_device_the_saved_device_row_is_gone()
    {
        OnSta(() =>
        {
            var config = new AudioOutputConfig { EarconDeviceNumber = 4, MeterDeviceNumber = 4 };
            var settings = Settings(config);
            var alert = Combo(settings, "EarconDeviceCombo");
            var meter = Combo(settings, "MeterDeviceCombo");
            Assert.Equal(MissingText, alert.SelectedItem);
            Assert.Equal(MissingText, meter.SelectedItem);

            alert.SelectedIndex = 1;   // Speakers
            meter.SelectedIndex = 2;   // Speakers
            Call(settings, "CommitDeviceChoices");               // SaveSettings
            Call(settings, "DeviceChoicesCommitted", false);     // Apply succeeded
            Assert.Equal(0, config.EarconDeviceNumber);
            Assert.Equal(0, config.MeterDeviceNumber);

            // Look at the items: the "saved device" row no longer says anything true, so it is gone.
            Assert.DoesNotContain(MissingText, Items(alert));
            Assert.DoesNotContain(MissingText, Items(meter));
            Assert.Equal("Speakers", alert.SelectedItem);
            Assert.Equal("Speakers", meter.SelectedItem);

            // Every row left saves exactly what it says.
            for (int i = 0; i < alert.Items.Count; i++)
            {
                alert.SelectedIndex = i;
                Call(settings, "CommitDeviceChoices");
                Assert.Equal(Devices[i].deviceNumber, config.EarconDeviceNumber);
            }
        });
    }

    [Fact]
    public void Control_a_refused_Apply_keeps_the_saved_device_row_and_choosing_it_saves_that_device()
    {
        OnSta(() =>
        {
            var config = new AudioOutputConfig { EarconDeviceNumber = 4, MeterDeviceNumber = 4 };
            var settings = Settings(config);
            var alert = Combo(settings, "EarconDeviceCombo");
            var meter = Combo(settings, "MeterDeviceCombo");

            alert.SelectedIndex = 1;
            meter.SelectedIndex = 2;
            Call(settings, "CommitDeviceChoices");   // SaveSettings wrote the config, then a later check refused
            Assert.Contains(MissingText, Items(alert));
            Assert.Contains(MissingText, Items(meter));

            // The row still means the device Settings has saved; choosing it and OK saves that device.
            alert.SelectedItem = MissingText;
            meter.SelectedItem = MissingText;
            Call(settings, "CommitDeviceChoices");
            Call(settings, "DeviceChoicesCommitted", true);
            Assert.Equal(4, config.EarconDeviceNumber);
            Assert.Equal(4, config.MeterDeviceNumber);
        });
    }

    [Fact]
    public void Audio_Devices_from_Settings_keeps_an_untouched_missing_alert_and_meter_device()
    {
        OnSta(() =>
        {
            var config = new AudioOutputConfig { EarconDeviceNumber = 4, MeterDeviceNumber = 4 };
            var settings = Settings(config);
            var picker = OpenPicker(config, hosted: true);
            FollowSettings(settings, picker);

            // Opened, the picker shows the missing rows, not Windows Default and Same as Alerts.
            Assert.Equal(MissingText, Combo(picker, "AlertDeviceCombo").SelectedItem);
            Assert.Equal(MissingText, Combo(picker, "MeterDeviceCombo").SelectedItem);

            // OK there with both combos untouched (say only the rate or the microphone was the errand).
            var saved = new List<string>();
            var held = new List<string>();
            Assert.False(picker.CommitAlertMeterAndRate(saved, held));   // nothing differs from what Settings saved
            Assert.Equal(4, config.EarconDeviceNumber);
            Assert.Equal(4, config.MeterDeviceNumber);

            Call(settings, "ShowPickerDeviceChoices", picker);
            Call(settings, "CommitDeviceChoices");   // Settings' OK
            Assert.Equal(4, config.EarconDeviceNumber);
            Assert.Equal(4, config.MeterDeviceNumber);
            Assert.Equal(MissingText, Combo(settings, "EarconDeviceCombo").SelectedItem);
        });
    }

    [Fact]
    public void Control_the_Audio_menu_door_keeps_an_untouched_missing_device_and_writes_a_chosen_one()
    {
        OnSta(() =>
        {
            var config = new AudioOutputConfig { EarconDeviceNumber = 4, MeterDeviceNumber = -1 };
            var untouched = OpenPicker(config, hosted: false);
            Assert.False(untouched.CommitAlertMeterAndRate(new List<string>(), new List<string>()));
            Assert.Equal(4, config.EarconDeviceNumber);
            Assert.Equal(-1, config.MeterDeviceNumber);

            var chosen = OpenPicker(config, hosted: false);
            Combo(chosen, "AlertDeviceCombo").SelectedIndex = 2;   // Headset
            chosen.CommitAlertMeterAndRate(new List<string>(), new List<string>());
            Assert.Equal(1, config.EarconDeviceNumber);
        });
    }

    [Fact]
    public void A_device_chosen_in_Settings_and_not_saved_survives_a_visit_to_Audio_Devices()
    {
        OnSta(() =>
        {
            // #1487: saved alert Headset (1); Settings' combo changed to Speakers (0), unsaved.
            var config = new AudioOutputConfig { EarconDeviceNumber = 1, MeterDeviceNumber = -1 };
            var settings = Settings(config);
            Combo(settings, "EarconDeviceCombo").SelectedIndex = 1;   // Speakers

            var picker = OpenPicker(config, hosted: true);
            FollowSettings(settings, picker);
            Assert.Equal("Speakers", Combo(picker, "AlertDeviceCombo").SelectedItem);

            // Picker OK with its device combos left alone: nothing written, and Speakers waits for Settings.
            var held = new List<string>();
            Assert.True(picker.CommitAlertMeterAndRate(new List<string>(), held));
            Assert.Equal(1, config.EarconDeviceNumber);

            Call(settings, "ShowPickerDeviceChoices", picker);
            Assert.Equal("Speakers", Combo(settings, "EarconDeviceCombo").SelectedItem);
            Call(settings, "CommitDeviceChoices");
            Assert.Equal(0, config.EarconDeviceNumber);
        });
    }

    [Fact]
    public void Control_a_device_chosen_in_the_picker_wins_over_the_one_Settings_held()
    {
        OnSta(() =>
        {
            var config = new AudioOutputConfig { EarconDeviceNumber = 1, MeterDeviceNumber = -1 };
            var settings = Settings(config);
            Combo(settings, "EarconDeviceCombo").SelectedIndex = 1;   // Speakers, unsaved

            var picker = OpenPicker(config, hosted: true);
            FollowSettings(settings, picker);
            Combo(picker, "AlertDeviceCombo").SelectedIndex = 0;      // Windows Default, chosen there
            picker.CommitAlertMeterAndRate(new List<string>(), new List<string>());
            Assert.Equal(-1, config.EarconDeviceNumber);

            Call(settings, "ShowPickerDeviceChoices", picker);
            Assert.Equal("Windows Default", Combo(settings, "EarconDeviceCombo").SelectedItem);
        });
    }

    [Fact]
    public void A_second_visit_before_Settings_saves_still_says_the_held_choices_wait_for_Settings()
    {
        OnSta(() =>
        {
            int savedRate = new AudioOutputConfig().OpusTxSampleRate;
            var config = new AudioOutputConfig { EarconDeviceNumber = 1, MeterDeviceNumber = -1 };
            var settings = Settings(config);

            // First visit: alert to Speakers, and the rate changed (as the rate combo's OK writes it).
            var first = OpenPicker(config, hosted: true);
            FollowSettings(settings, first);
            Combo(first, "AlertDeviceCombo").SelectedIndex = 1;
            Assert.True(first.CommitAlertMeterAndRate(new List<string>(), new List<string>()));
            config.OpusTxSampleRate = savedRate == 24000 ? 16000 : 24000;
            Call(settings, "ShowPickerDeviceChoices", first);

            // Second visit, nothing touched: the config already holds both, Settings has saved neither.
            var second = OpenPicker(config, hosted: true);
            FollowSettings(settings, second);
            var saved = new List<string>();
            var held = new List<string>();
            Assert.True(second.CommitAlertMeterAndRate(saved, held));
            Assert.Single(held);                     // the rate, named
            Assert.Empty(saved);                     // and not said to be saved here
            Assert.Contains("Transmit audio quality", held[0]);
        });
    }

    [Fact]
    public void Control_after_Settings_saves_an_unchanged_visit_holds_nothing()
    {
        OnSta(() =>
        {
            var config = new AudioOutputConfig { EarconDeviceNumber = 1, MeterDeviceNumber = -1 };
            var settings = Settings(config);
            Combo(settings, "EarconDeviceCombo").SelectedIndex = 1;
            Call(settings, "CommitDeviceChoices");
            Call(settings, "DeviceChoicesCommitted", false);   // Apply succeeded: Speakers is saved

            var picker = OpenPicker(config, hosted: true);
            FollowSettings(settings, picker);
            Assert.False(picker.CommitAlertMeterAndRate(new List<string>(), new List<string>()));
        });
    }

    // ── Repair 4: a choice made in Settings whose device is unplugged before the list is filled again ──

    private static string ChosenText => Lexicon.Get("settings.audio.chosen_device_missing");

    private static readonly List<(int deviceNumber, string name)> WithoutHeadset = new()
    {
        (-1, "Windows Default"), (0, "Speakers"),
    };

    [Fact]
    public void A_chosen_device_that_is_not_listed_has_its_own_row_beside_the_saved_one_and_each_commits_itself()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        const string Chosen = "CHOSEN";

        // Saved 4 is missing and the unsaved choice 1 is missing too: both rows, the choice selected.
        var alert = SettingsDialog.AlertDeviceItems(WithoutHeadset, saved: 4, Missing, select: 1, Chosen);
        Assert.Equal(new[] { "Windows Default", "Speakers", Missing, Chosen }, alert.items);
        Assert.Equal(3, alert.selected);
        Assert.Equal(4, SettingsDialog.DeviceNumberToCommit(WithoutHeadset, 2, false, 4, 1));
        Assert.Equal(1, SettingsDialog.DeviceNumberToCommit(WithoutHeadset, 3, false, 4, 1));
        Assert.Null(SettingsDialog.DeviceNumberToCommit(WithoutHeadset, 4, false, 4, 1));

        // Saved Speakers is listed; only the choice's row, selected, after "Same as Alerts" and the devices.
        var meter = SettingsDialog.MeterDeviceItems(WithoutHeadset, saved: 0, Same, Missing, select: 1, Chosen);
        Assert.Equal(new[] { Same, "Windows Default", "Speakers", Chosen }, meter.items);
        Assert.Equal(3, meter.selected);
        Assert.Equal(1, SettingsDialog.DeviceNumberToCommit(WithoutHeadset, 3, true, null, 1));

        // Controls: the choice is the saved device, or it is listed, or "Same as Alerts": no choice row.
        Assert.Null(SettingsDialog.PendingRowFor(WithoutHeadset, 4, 4, meter: false));
        Assert.Null(SettingsDialog.PendingRowFor(Devices, 0, 1, meter: false));
        Assert.Null(SettingsDialog.PendingRowFor(WithoutHeadset, 0, -1, meter: true));
        Assert.Null(SettingsDialog.PendingRowFor(WithoutHeadset, 0, null, meter: false));
        Assert.DoesNotContain(Chosen, SettingsDialog.AlertDeviceItems(Devices, 0, Missing, 1, Chosen).items);
    }

    [Fact]
    public void The_chosen_device_item_has_words_of_its_own()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.False(string.IsNullOrWhiteSpace(ChosenText));
        Assert.NotEqual("settings.audio.chosen_device_missing", ChosenText);
        Assert.NotEqual(MissingText, ChosenText);
    }

    /// <summary>
    /// Codex's recheck of repair 2, as its probe ran it: saved Speakers (0)
    /// for alerts and meters; Headset (1) chosen in Settings for both, not
    /// saved; Audio Devices opened and OK'd untouched; Settings OK. With
    /// <paramref name="removed"/> false the list is the same throughout (the
    /// positive control); with it true the headset is unplugged after
    /// Settings' fill, so it is absent from the picker's fill and again from
    /// Settings' refill after it. Either way the headset is the choice the
    /// picker hands back, the picker says it waits for Settings, and
    /// Settings' OK saves it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_device_chosen_in_Settings_survives_being_unplugged_before_Audio_Devices_opens(bool removed)
    {
        OnSta(() =>
        {
            var config = new AudioOutputConfig { EarconDeviceNumber = 0, MeterDeviceNumber = 0 };
            var list = new List<(int deviceNumber, string name)>(Devices);
            var settings = Settings(config);
            Set(settings, "_outputDevicesSource", (Func<List<(int deviceNumber, string name)>>)(() => new(list)));
            Combo(settings, "EarconDeviceCombo").SelectedItem = "Headset";
            Combo(settings, "MeterDeviceCombo").SelectedItem = "Headset";

            if (removed) list = new List<(int deviceNumber, string name)>(WithoutHeadset);
            string shown = removed ? ChosenText : "Headset";

            var picker = OpenPicker(config, hosted: true, list);
            FollowSettings(settings, picker);
            Assert.Equal(shown, Combo(picker, "AlertDeviceCombo").SelectedItem);
            Assert.Equal(shown, Combo(picker, "MeterDeviceCombo").SelectedItem);

            var saved = new List<string>();
            var held = new List<string>();
            bool heldChanged = picker.CommitAlertMeterAndRate(saved, held);
            Assert.True(heldChanged, "the headset waits for Settings, so the receipt must say so");
            Assert.Equal(1, picker.AlertChosen);
            Assert.Equal(1, picker.MeterChosen);
            Assert.Equal(0, config.EarconDeviceNumber);   // the picker saves none of it
            Assert.Equal(0, config.MeterDeviceNumber);
            Assert.Contains(Lexicon.Get("audio.device.held_for_settings"),
                AudioDevicesDialog.OkReceipt(saved, wroteHere: false, hosted: true, heldChanged, held));

            Call(settings, "ShowPickerDeviceChoices", picker);   // Settings fills again; still no headset
            Assert.Equal(shown, Combo(settings, "EarconDeviceCombo").SelectedItem);
            Assert.Equal(shown, Combo(settings, "MeterDeviceCombo").SelectedItem);

            Call(settings, "CommitDeviceChoices");               // Settings' OK
            Assert.Equal(1, config.EarconDeviceNumber);
            Assert.Equal(1, config.MeterDeviceNumber);
        });
    }

    [Fact]
    public void After_Apply_saves_an_unplugged_choice_its_row_becomes_the_saved_device_row()
    {
        OnSta(() =>
        {
            var config = new AudioOutputConfig { EarconDeviceNumber = 0, MeterDeviceNumber = 0 };
            var list = new List<(int deviceNumber, string name)>(Devices);
            var settings = Settings(config);
            Set(settings, "_outputDevicesSource", (Func<List<(int deviceNumber, string name)>>)(() => new(list)));
            Combo(settings, "EarconDeviceCombo").SelectedItem = "Headset";
            list = new List<(int deviceNumber, string name)>(WithoutHeadset);

            var picker = OpenPicker(config, hosted: true, list);
            FollowSettings(settings, picker);
            picker.CommitAlertMeterAndRate(new List<string>(), new List<string>());
            Call(settings, "ShowPickerDeviceChoices", picker);
            Assert.Equal(ChosenText, Combo(settings, "EarconDeviceCombo").SelectedItem);

            Call(settings, "CommitDeviceChoices");
            Call(settings, "DeviceChoicesCommitted", false);   // Apply succeeded: the headset is saved now
            var alert = Combo(settings, "EarconDeviceCombo");
            Assert.DoesNotContain(ChosenText, Items(alert));
            Assert.Equal(MissingText, alert.SelectedItem);
            Call(settings, "CommitDeviceChoices");
            Assert.Equal(1, config.EarconDeviceNumber);
        });
    }

    private static void OnSta(Action body)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (TargetInvocationException ex) when (ex.InnerException != null) { failure = ex.InnerException; }
            catch (Exception ex) { failure = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The device round trip did not finish.");
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    // ── helpers ──

    /// <summary>Built in two pieces so the Lexicon key scanner does not read these needles as calls.</summary>
    private const string GetCall = "Lexicon" + ".Get(";

    private static string Source(string file) =>
        File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "Dialogs", file)).Replace("\r\n", "\n");

    private static List<int> Occurrences(string text, string needle)
    {
        var at = new List<int>();
        for (int i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + 1, StringComparison.Ordinal))
            at.Add(i);
        return at;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }
}
