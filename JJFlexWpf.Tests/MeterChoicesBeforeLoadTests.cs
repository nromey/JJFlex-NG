using System;
using System.IO;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// The meters panel's saved choices made before the saved audio config
/// reaches the engine are kept even when they match the engine's start-up
/// value. Home's Peak Watcher checkbox, checked before the first power-on with
/// Peak Watcher saved off, said on and saved nothing, because the engine
/// starts with it on and its setter returned on equality before keeping the
/// choice; the first Apply then put it back off. Before load the engine's
/// value is a default, not the saved choice, so equality with it says nothing
/// about disk. Peak Watcher, the meter speech timer, its interval and the
/// tune auto-enable all shared the shape.
/// </summary>
/// <remarks>
/// <b>Windowless and silent.</b> MTA thread throughout; only the engine's
/// static settings and the audio config file in the test process's throwaway
/// settings root, whose previous contents are put back. Every choice here
/// equals the engine's value, so no setter tones, and the speech timer is only
/// ever set off, so no timer starts. Nothing calls
/// <see cref="AudioOutputConfig.Apply"/>, which opens sound devices.
/// </remarks>
public sealed class MeterChoicesBeforeLoadTests
{
    private static void AssertTheDeskIsSafe()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
    }

    /// <summary>One setting: what is saved, what the engine holds, and how an operator road sets it.</summary>
    private sealed record Setting(
        Action<AudioOutputConfig> SaveOther,          // the saved value, unlike the engine's
        Action EngineHoldsDefault,                    // the engine's start-up value, set quietly
        Action OperatorChoosesTheDefault,             // an operator road, choosing that same value
        Func<AudioOutputConfig, bool> KeptTheDefault,
        Func<object> EngineValue,
        Action<object> PutBack);

    private static Setting For(string name) => name switch
    {
        "PeakWatcher" => new Setting(
            c => c.PeakWatcherEnabled = false,
            () => MeterToneEngine.PeakWatcherEnabled = true,
            () => MeterToneEngine.PeakWatcherEnabled = true,
            c => c.PeakWatcherEnabled,
            () => MeterToneEngine.PeakWatcherEnabled,
            v => MeterToneEngine.PeakWatcherEnabled = (bool)v),
        "SpeechTimer" => new Setting(
            c => c.MeterSpeechTimerActive = true,
            () => MeterToneEngine.SpeechTimerActive = false,
            () => MeterToneEngine.SpeechTimerActive = false,
            c => !c.MeterSpeechTimerActive,
            () => MeterToneEngine.SpeechTimerActive,
            v => MeterToneEngine.SpeechTimerActive = (bool)v),
        "AutoEnableOnTune" => new Setting(
            c => c.AutoEnableOnTune = true,
            () => MeterToneEngine.AutoEnableOnTune = false,
            () => MeterToneEngine.AutoEnableOnTune = false,
            c => !c.AutoEnableOnTune,
            () => MeterToneEngine.AutoEnableOnTune,
            v => MeterToneEngine.AutoEnableOnTune = (bool)v),
        "SpeechInterval" => new Setting(
            c => c.MeterSpeechIntervalSeconds = 7,
            () => MeterToneEngine.SpeechIntervalSeconds = 3,
            () => MeterToneEngine.SpeechIntervalSeconds = 3,
            c => c.MeterSpeechIntervalSeconds == 3,
            () => MeterToneEngine.SpeechIntervalSeconds,
            v => MeterToneEngine.SpeechIntervalSeconds = (int)v),
        _ => throw new ArgumentException(name),
    };

    private static void Quietly(Action a)
    {
        bool was = MeterToneEngine.QuietStateRestore;
        MeterToneEngine.QuietStateRestore = true;
        try { a(); }
        finally { MeterToneEngine.QuietStateRestore = was; }
    }

    /// <summary>
    /// Run <paramref name="body"/> against the root file with the engine-loaded
    /// flag as given; put the flag, the engine's value and the file back.
    /// </summary>
    private static void With(Setting s, bool loaded, Action<string> body)
    {
        string root = RadioConfig.AppDataRoot;
        string file = Path.Combine(root, "audioConfig.xml");
        byte[]? fileWas = File.Exists(file) ? File.ReadAllBytes(file) : null;
        bool loadedWas = AudioOutputConfig.EngineHoldsSavedConfig;
        object engineWas = s.EngineValue();
        try
        {
            AudioOutputConfig.EngineHoldsSavedConfig = loaded;
            body(root);
        }
        finally
        {
            Quietly(() => s.PutBack(engineWas));
            AudioOutputConfig.EngineHoldsSavedConfig = loadedWas;
            if (fileWas != null) File.WriteAllBytes(file, fileWas);
            else if (File.Exists(file)) File.Delete(file);
        }
    }

    [Theory]
    [InlineData("PeakWatcher")]
    [InlineData("SpeechTimer")]
    [InlineData("AutoEnableOnTune")]
    [InlineData("SpeechInterval")]
    public void A_choice_before_load_that_matches_the_engines_start_up_value_is_still_kept(string name)
    {
        AssertTheDeskIsSafe();
        var s = For(name);
        With(s, loaded: false, root =>
        {
            var saved = new AudioOutputConfig();
            s.SaveOther(saved);
            saved.Save(root);
            Quietly(s.EngineHoldsDefault);
            Assert.False(s.KeptTheDefault(AudioOutputConfig.Load(root)), "control: disk holds the other value");

            s.OperatorChoosesTheDefault();

            Assert.True(s.KeptTheDefault(AudioOutputConfig.Load(root)),
                "the " + name + " choice made before load was not kept, so the first Apply would put the saved value back");
        });
    }

    [Theory]
    [InlineData("PeakWatcher")]
    [InlineData("SpeechInterval")]
    public void After_load_an_unchanged_choice_writes_nothing_to_the_root_file(string name)
    {
        // Control: once the config is in the engine, the ordinary saves carry
        // every choice and the early keep does nothing.
        AssertTheDeskIsSafe();
        var s = For(name);
        With(s, loaded: true, root =>
        {
            var saved = new AudioOutputConfig();
            s.SaveOther(saved);
            saved.Save(root);
            string file = Path.Combine(root, "audioConfig.xml");
            byte[] before = File.ReadAllBytes(file);
            Quietly(s.EngineHoldsDefault);

            s.OperatorChoosesTheDefault();

            Assert.Equal(before, File.ReadAllBytes(file));
        });
    }

    [Fact]
    public void A_restore_is_not_kept_as_a_choice()
    {
        // Control: AudioOutputConfig.Apply's quiet restore writes the engine;
        // it must not write the root file.
        AssertTheDeskIsSafe();
        var s = For("PeakWatcher");
        With(s, loaded: false, root =>
        {
            var saved = new AudioOutputConfig();
            s.SaveOther(saved);
            saved.Save(root);
            Quietly(s.EngineHoldsDefault);
            Assert.False(s.KeptTheDefault(AudioOutputConfig.Load(root)));
        });
    }
}
