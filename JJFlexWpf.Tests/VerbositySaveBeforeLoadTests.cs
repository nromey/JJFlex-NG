using System;
using System.IO;
using System.Reflection;
using System.Threading;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1014: the verbosity key's save and the meter tones checkbox on Home both
/// work with no radio, before the saved audio config reaches the engine. The
/// verbosity save loaded, changed and saved the root file outside the lock
/// every other choice made then takes (AudioOutputConfig's
/// ChoiceBeforeLoadGate), so the two could interleave and one could write its
/// older copy over the other's choice. The Home checkbox kept nothing at all
/// before load. Both now go through <see cref="AudioOutputConfig.KeepChoiceBeforeLoad(Action{AudioOutputConfig}, string?)"/>.
/// </summary>
/// <remarks>
/// <b>Windowless and silent.</b> MTA thread throughout
/// (<see cref="NoiseReductionPerChannelTests.AssertWindowless"/>); only config
/// objects, files in a temporary folder and the source text. Nothing calls
/// <see cref="AudioOutputConfig.Apply"/>, which opens sound devices. The two
/// statics touched (the engine-loaded flag and the verbosity) are put back.
/// </remarks>
public sealed class VerbositySaveBeforeLoadTests
{
    private static void Flush(string dir) =>
        typeof(KeyCommands).GetMethod("FlushVerbositySave", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new object[] { dir });

    private static object Gate() =>
        typeof(AudioOutputConfig).GetField("ChoiceBeforeLoadGate", BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null)!;

    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jjflex-verbositysave-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Run <paramref name="body"/> with the flag and the verbosity as given, then put both back.</summary>
    private static void With(bool loaded, VerbosityLevel level, Action<string> body)
    {
        bool heldLoaded = AudioOutputConfig.EngineHoldsSavedConfig;
        var heldLevel = ScreenReaderOutput.CurrentVerbosity;
        string dir = TempDir();
        try
        {
            AudioOutputConfig.EngineHoldsSavedConfig = loaded;
            ScreenReaderOutput.CurrentVerbosity = level;
            body(dir);
        }
        finally
        {
            AudioOutputConfig.EngineHoldsSavedConfig = heldLoaded;
            ScreenReaderOutput.CurrentVerbosity = heldLevel;
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void Before_load_the_verbosity_save_waits_for_the_lock_other_early_choices_take()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        With(loaded: false, VerbosityLevel.Terse, dir =>
        {
            new AudioOutputConfig { MeterTonesEnabled = false }.Save(dir);
            var done = new ManualResetEventSlim();
            var gate = Gate();
            Thread saver;
            lock (gate)
            {
                saver = new Thread(() => { Flush(dir); done.Set(); }) { IsBackground = true };
                saver.Start();
                Assert.False(done.Wait(300), "the verbosity save ran while another early choice held the lock");
            }
            Assert.True(done.Wait(5000), "the verbosity save never finished after the lock was let go");

            var kept = AudioOutputConfig.Load(dir);
            Assert.Equal((int)VerbosityLevel.Terse, kept.SpeechVerbosity);
            Assert.False(kept.MeterTonesEnabled);                 // the other choice on disk is untouched
        });
    }

    [Fact]
    public void After_load_the_verbosity_save_does_not_wait_for_that_lock()
    {
        // Control for the test above: once the config is loaded the ordinary
        // capture carries the verbosity, as before, without the early lock.
        NoiseReductionPerChannelTests.AssertWindowless();
        With(loaded: true, VerbosityLevel.Terse, dir =>
        {
            new AudioOutputConfig().Save(dir);
            var done = new ManualResetEventSlim();
            lock (Gate())
            {
                var saver = new Thread(() => { Flush(dir); done.Set(); }) { IsBackground = true };
                saver.Start();
                Assert.True(done.Wait(5000), "after load the save should not need the early lock");
            }
            Assert.Equal((int)VerbosityLevel.Terse, AudioOutputConfig.Load(dir).SpeechVerbosity);
        });
    }

    [Fact]
    public void Homes_meter_tones_checkbox_keeps_a_choice_made_before_load_both_ways()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "Controls", "ScreenFieldsPanel.xaml.cs"));
        int on = src.IndexOf("_meterToneCheck.Checked +=", StringComparison.Ordinal);
        int off = src.IndexOf("_meterToneCheck.Unchecked +=", StringComparison.Ordinal);
        Assert.True(on > 0 && off > on, "the checkbox's handlers are not where this test reads them");
        string onLine = src.Substring(on, src.IndexOf('\n', on) - on);
        string offLine = src.Substring(off, src.IndexOf('\n', off) - off);
        Assert.Contains("AudioOutputConfig.KeepChoiceBeforeLoad(c => c.MeterTonesEnabled = true)", onLine);
        Assert.Contains("AudioOutputConfig.KeepChoiceBeforeLoad(c => c.MeterTonesEnabled = false)", offLine);
        // Positive control: the menu and hotkey road makes the same call.
        Assert.Contains("AudioOutputConfig.KeepChoiceBeforeLoad(c => c.MeterTonesEnabled = on)",
            File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "MeterToneEngine.cs")));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        Assert.True(dir != null, "repository root not found above " + AppContext.BaseDirectory);
        return dir!.FullName;
    }
}
