using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using JJFlexWpf.Dialogs;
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
/// <b>Windowless and silent.</b> MTA thread throughout; the helpers are pure,
/// the picker is an uninitialized object (no constructor, no window), and the
/// rest reads source text. Nothing opens a sound device.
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
    public void A_saved_alert_device_that_is_not_connected_is_shown_as_missing_and_commits_nothing()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var (items, selected) = SettingsDialog.AlertDeviceItems(Devices, saved: 4, Missing);
        Assert.Equal(new[] { "Windows Default", "Speakers", "Headset", Missing }, items);
        Assert.Equal(3, selected);
        Assert.Null(SettingsDialog.DeviceNumberToCommit(Devices, selected, firstIsSameAsAlerts: false));
    }

    [Fact]
    public void A_saved_meter_device_that_is_not_connected_is_shown_as_missing_and_commits_nothing()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var (items, selected) = SettingsDialog.MeterDeviceItems(Devices, saved: 4, Same, Missing);
        Assert.Equal(new[] { Same, "Windows Default", "Speakers", "Headset", Missing }, items);
        Assert.Equal(4, selected);
        Assert.Null(SettingsDialog.DeviceNumberToCommit(Devices, selected, firstIsSameAsAlerts: true));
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

        Assert.Contains("FillDeviceCombosFromConfig();", main);
        Assert.Contains("DeviceNumberToCommit(_shownOutputDevices, EarconDeviceCombo.SelectedIndex, firstIsSameAsAlerts: false)", main);
        Assert.Contains("DeviceNumberToCommit(_shownOutputDevices, MeterDeviceCombo.SelectedIndex, firstIsSameAsAlerts: true)", main);
        // Nothing else writes the two device numbers from the combos.
        Assert.Single(Occurrences(main, "_audioConfig.EarconDeviceNumber ="));
        Assert.Single(Occurrences(main, "_audioConfig.MeterDeviceNumber ="));
        Assert.DoesNotContain("EarconDeviceCombo.Items.Add", main);
        Assert.DoesNotContain("MeterDeviceCombo.Items.Add", main);

        Assert.Contains("private void SyncDeviceCombosFromConfig() => FillDeviceCombosFromConfig();", audio);
        Assert.Contains(GetCall + "\"settings.audio.saved_device_missing\")", audio);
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
    public void Opened_from_Settings_a_changed_device_or_rate_is_said_to_wait_for_Settings()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string saved = Lexicon.Get("audio.device.saved");
        string held = Lexicon.Get("audio.device.held_for_settings");
        Assert.NotEqual("audio.device.held_for_settings", held);

        string receipt = AudioDevicesDialog.OkReceipt(
            new[] { "Radio audio output: Speakers" }, heldChanged: true,
            new[] { "Transmit audio quality: High, from your next connection" });
        Assert.Equal(saved + " Radio audio output: Speakers. " + held
            + " Transmit audio quality: High, from your next connection.", receipt);

        Assert.Equal(saved + " " + held,
            AudioDevicesDialog.OkReceipt(Array.Empty<string>(), heldChanged: true, Array.Empty<string>()));
    }

    [Fact]
    public void Control_with_nothing_held_the_receipt_is_as_before()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string saved = Lexicon.Get("audio.device.saved");
        Assert.Equal(saved, AudioDevicesDialog.OkReceipt(Array.Empty<string>(), heldChanged: false, Array.Empty<string>()));
        Assert.Equal(saved + " A. B.", AudioDevicesDialog.OkReceipt(new[] { "A", "B" }, heldChanged: false, Array.Empty<string>()));
    }

    [Fact]
    public void The_picker_s_OK_holds_the_rate_for_Settings_and_speaks_the_receipt()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string src = Source("AudioDevicesDialog.xaml.cs");
        Assert.Contains("(HeldForSettings ? held : saved).Add($\"Transmit audio quality:", src);
        Assert.Contains("heldChanged = HeldForSettings", src);
        Assert.Contains("_audioConfig.EarconDeviceNumber != alertBefore", src);
        Assert.Contains("_audioConfig.MeterDeviceNumber != meterBefore", src);
        Assert.Contains("ScreenReaderOutput.Speak(OkReceipt(saved, heldChanged, held), VerbosityLevel.Terse, true);", src);
        // Only OkReceipt builds the receipt.
        int receiptAt = src.IndexOf("internal static string OkReceipt(", StringComparison.Ordinal);
        Assert.True(receiptAt > 0);
        Assert.All(Occurrences(src, GetCall + "\"audio.device.saved\")"), at => Assert.True(at > receiptAt));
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
