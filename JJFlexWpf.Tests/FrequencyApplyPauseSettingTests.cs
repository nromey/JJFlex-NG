using System.IO;
using System.Linq;
using System.Xml.Serialization;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1429 (design 7): the Frequency field's apply pause is an operator setting,
/// saved with the audio settings, two seconds unless changed (ruled by Noel
/// 2026-12-16), and an older settings file without it reads two seconds.
/// </summary>
/// <remarks>
/// <b>Windowless and silent.</b> MTA thread throughout; only the settings
/// object and its XML are read, never the Settings dialog.
/// </remarks>
public sealed class FrequencyApplyPauseSettingTests
{
    private static AudioOutputConfig RoundTrip(AudioOutputConfig c)
    {
        var ser = new XmlSerializer(typeof(AudioOutputConfig));
        var sw = new StringWriter();
        ser.Serialize(sw, c);
        return (AudioOutputConfig)ser.Deserialize(new StringReader(sw.ToString()))!;
    }

    [Fact]
    public void The_default_is_two_seconds_and_an_older_file_gets_it()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.Equal(2000, new AudioOutputConfig().FrequencyApplyPauseMs);
        var older = (AudioOutputConfig)new XmlSerializer(typeof(AudioOutputConfig))
            .Deserialize(new StringReader("<AudioOutputConfig />"))!;
        Assert.Equal(2000, older.FrequencyApplyPauseMs);
    }

    [Fact]
    public void The_pause_is_saved_loaded_and_copied_with_the_audio_settings()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.Equal(4000, RoundTrip(new AudioOutputConfig { FrequencyApplyPauseMs = 4000 }).FrequencyApplyPauseMs);
        // A choice made in Settings reaches the user-scope root file too
        // (the road SettingsChoicesKeptTests holds for every Settings field).
        var copy = new AudioOutputConfig();
        typeof(AudioOutputConfig).GetMethod("TakeSettingsChoicesFrom",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(copy, new object[] { new AudioOutputConfig { FrequencyApplyPauseMs = 500 } });
        Assert.Equal(500, copy.FrequencyApplyPauseMs);
    }

    [Fact]
    public void The_Settings_Tuning_page_offers_every_choice_and_saves_the_one_picked()
    {
        // Read in the source: the dialog is a real window and is swept only
        // through tools/deskrun.
        NoiseReductionPerChannelTests.AssertWindowless();
        var dir = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        string xaml = File.ReadAllText(Path.Combine(dir!.FullName, "JJFlexWpf", "Dialogs", "SettingsDialog.xaml"));
        string code = File.ReadAllText(Path.Combine(dir.FullName, "JJFlexWpf", "Dialogs", "SettingsDialog.xaml.cs"));
        Assert.Contains("x:Name=\"FrequencyApplyPauseCombo\"", xaml);
        Assert.Contains("FrequencyApplyPauseCombo.Items.Add(Radios.FrequencyApplyPause.Label(ms));", code);
        Assert.Contains("FrequencyApplyPauseCombo.SelectedIndex = IndexOfApplyPause(_audioConfig.FrequencyApplyPauseMs);", code);
        Assert.Contains("_audioConfig.FrequencyApplyPauseMs = Radios.FrequencyApplyPause.ChoicesMs[pauseIndex];", code);
    }
}
