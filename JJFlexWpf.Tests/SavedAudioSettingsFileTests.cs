using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// A settings file that could not be read is never lost to the defaults (#1445).
/// </summary>
/// <remarks>
/// Three states. Damaged (it opened and is no settings file): kept under another
/// name, then replaced, and told once at start. Locked (it would not open): never
/// written over by settings loaded while it was locked, by any road. Missing: a
/// first run. Real files in a temporary folder and real locks; no window, no sound.
/// </remarks>
public sealed class SavedAudioSettingsFileTests : IDisposable
{
    private const string Name = "audioConfig.xml";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "jjflex-savedfile-" + Guid.NewGuid().ToString("N"));
    private readonly bool _engineHeld = AudioOutputConfig.EngineHoldsSavedConfig;
    private readonly bool _processorOff = AudioOutputConfig.RadioProcessorOffWithCompressorInForce;

    public SavedAudioSettingsFileTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        AudioOutputConfig.BetweenReadAndWriteForTests = null;
        AudioOutputConfig.EngineHoldsSavedConfig = _engineHeld;
        AudioOutputConfig.RadioProcessorOffWithCompressorInForce = _processorOff;
        try { Directory.Delete(_dir, true); } catch { }
    }

    private string Canonical => Path.Combine(_dir, Name);
    private string Older => Path.Combine(_dir, "Radios", Name);
    private string[] Kept => Directory.GetFiles(_dir, "audioConfig.damaged-*.xml");

    /// <summary>The operator's own file: values no default has.</summary>
    private AudioOutputConfig SeedOperatorsFile()
    {
        var mine = new AudioOutputConfig { PcOutputVolumeDb = 6, CwSpeedWpm = 23, SpeechVerbosity = (int)VerbosityLevel.Terse };
        mine.Save(_dir);
        var there = AudioOutputConfig.Load(_dir);   // and any one-time move of a first load is behind us
        Assert.Equal(6, there.PcOutputVolumeDb);
        Assert.False(there.StandsInForSavedFile);
        return there;
    }

    /// <summary>Half of the operator's file, as a save cut short leaves it.</summary>
    private byte[] CutShort()
    {
        SeedOperatorsFile();
        byte[] half = File.ReadAllBytes(Canonical)[..400];
        File.WriteAllBytes(Canonical, half);
        return half;
    }

    private static T WhileLocked<T>(string path, Func<T> act)
    {
        using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        return act();
    }

    private AudioOutputConfig LoadedWhileLocked()
    {
        var config = WhileLocked(Canonical, () => AudioOutputConfig.Load(_dir));
        Assert.True(config.StandsInForSavedFile);
        Assert.NotEqual(6, config.PcOutputVolumeDb);   // positive control: it holds the defaults
        return config;
    }

    // ---- damaged ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_damaged_file_is_kept_and_the_save_goes_on(bool throughSettings)
    {
        byte[] damaged = CutShort();
        var config = AudioOutputConfig.Load(_dir);
        Assert.True(config.StandsInForSavedFile);
        config.CwSpeedWpm = 31;

        if (throughSettings) AudioOutputConfig.PersistUserScope(config, _dir);
        else config.Save(_dir);

        Assert.Equal(damaged, File.ReadAllBytes(Assert.Single(Kept)));
        Assert.Equal(31, AudioOutputConfig.Load(_dir).CwSpeedWpm);

        // And the same settings go on saving: the file there now is theirs.
        config.CwSpeedWpm = 32;
        if (throughSettings) AudioOutputConfig.PersistUserScope(config, _dir);
        else config.Save(_dir);
        Assert.Equal(32, AudioOutputConfig.Load(_dir).CwSpeedWpm);
        Assert.Single(Kept);
    }

    [Fact]
    public void A_file_with_one_value_that_makes_no_sense_is_damaged_too()
    {
        SeedOperatorsFile();
        string text = File.ReadAllText(Canonical).Replace("<CwSpeedWpm>23<", "<CwSpeedWpm>fast<");
        File.WriteAllText(Canonical, text);
        var config = AudioOutputConfig.Load(_dir);
        Assert.True(config.StandsInForSavedFile);
        config.Save(_dir);
        Assert.Equal(text, File.ReadAllText(Assert.Single(Kept)));
    }

    [Fact]
    public void Control_a_first_run_saves_and_keeps_nothing()
    {
        var config = AudioOutputConfig.Load(_dir);
        Assert.False(config.StandsInForSavedFile);
        config.CwSpeedWpm = 31;
        config.Save(_dir);
        Assert.Equal(31, AudioOutputConfig.Load(_dir).CwSpeedWpm);
        Assert.Empty(Kept);
        Assert.Null(AudioOutputConfig.TakeDamagedFileToTell(_dir));
    }

    // ---- the older copy ----

    [Fact]
    public void An_older_copy_stands_in_for_a_newer_damaged_file_and_the_damaged_one_is_kept()
    {
        byte[] damaged = CutShort();
        WriteOlderCopy(new AudioOutputConfig { CwSpeedWpm = 17 });
        string older = File.ReadAllText(Older);

        var config = AudioOutputConfig.Load(_dir);
        Assert.Equal(17, config.CwSpeedWpm);
        Assert.True(config.StandsInForSavedFile);
        Assert.Equal(damaged, File.ReadAllBytes(Canonical));   // loading replaced nothing

        config.Save(_dir);
        Assert.Equal(damaged, File.ReadAllBytes(Assert.Single(Kept)));
        Assert.Equal(17, AudioOutputConfig.Load(_dir).CwSpeedWpm);
        Assert.Equal(older, File.ReadAllText(Older));          // an older version of the program still finds its own
    }

    [Fact]
    public void The_one_time_noise_floor_move_neither_saves_nor_is_marked_done_while_the_file_is_unreadable()
    {
        byte[] damaged = CutShort();
        string marker = Path.Combine(_dir, ReceiveNoiseFloorMove.MarkerFileName);
        File.Delete(marker);
        WriteOlderCopy(new AudioOutputConfig { RNNoiseStrength = 0.8f });   // the value the move moves, and would save

        AudioOutputConfig.Load(_dir);

        Assert.Equal(damaged, File.ReadAllBytes(Canonical));
        Assert.Empty(Kept);
        Assert.False(File.Exists(marker));

        // The same with the operator's file only locked: moved once it can be read.
        File.Delete(Older);
        new AudioOutputConfig { RNNoiseStrength = 0.8f }.Save(_dir);
        WhileLocked(Canonical, () => AudioOutputConfig.Load(_dir));
        Assert.False(File.Exists(marker));
        Assert.Equal(0.9f, AudioOutputConfig.Load(_dir).RNNoiseStrength);
        Assert.True(File.Exists(marker));
    }

    private void WriteOlderCopy(AudioOutputConfig config)
    {
        string elsewhere = Path.Combine(_dir, "elsewhere");
        config.Save(elsewhere);
        Directory.CreateDirectory(Path.GetDirectoryName(Older)!);
        File.Copy(Path.Combine(elsewhere, Name), Older, overwrite: true);
        File.SetLastWriteTimeUtc(Older, File.GetLastWriteTimeUtc(Canonical).AddHours(-1));
    }

    // ---- locked ----

    [Fact]
    public void Settings_loaded_while_the_file_was_locked_are_never_written_over_it()
    {
        SeedOperatorsFile();
        byte[] mine = File.ReadAllBytes(Canonical);
        var config = LoadedWhileLocked();

        config.CwSpeedWpm = 31;
        config.Save(_dir);

        Assert.Equal(mine, File.ReadAllBytes(Canonical));
        Assert.Equal(6, config.PcOutputVolumeDb);   // the file's settings were taken instead
        Assert.Equal(23, config.CwSpeedWpm);

        // Nor later: the window and the engine were set from the defaults and write
        // them back into these settings before a save.
        config.PcOutputVolumeDb = 12;
        config.Save(_dir);
        Assert.Equal(mine, File.ReadAllBytes(Canonical));
        Assert.Empty(Kept);

        // The next ordinary load saves as usual.
        var fresh = AudioOutputConfig.Load(_dir);
        fresh.CwSpeedWpm = 31;
        fresh.Save(_dir);
        Assert.Equal((6, 31), (AudioOutputConfig.Load(_dir).PcOutputVolumeDb, AudioOutputConfig.Load(_dir).CwSpeedWpm));
    }

    [Theory]
    [InlineData(true)]    // settings loaded during the lock
    [InlineData(false)]   // the operator's own, loaded before it
    public void Nothing_is_written_while_the_file_is_still_locked(bool standsIn)
    {
        var config = SeedOperatorsFile();
        byte[] mine = File.ReadAllBytes(Canonical);
        // Held for writing, with leave to read and delete: opening it to read still fails.
        using (var held = new FileStream(Canonical, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete | FileShare.Read))
        {
            if (standsIn) config = AudioOutputConfig.Load(_dir);
            Assert.Equal(standsIn, config.StandsInForSavedFile);
            config.CwSpeedWpm = 31;
            config.Save(_dir);
        }
        Assert.Equal(mine, File.ReadAllBytes(Canonical));
        Assert.Empty(Kept);
    }

    /// <summary>
    /// Reading is refused and replacing is not, so nothing but the check before the
    /// save stands between the file and the defaults.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_file_that_may_not_be_read_is_left_alone_even_though_it_could_be_replaced(bool standsIn)
    {
        var config = SeedOperatorsFile();
        byte[] mine = File.ReadAllBytes(Canonical);
        var file = new FileInfo(Canonical);
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData, AccessControlType.Deny);
        var access = file.GetAccessControl();
        access.AddAccessRule(rule);
        file.SetAccessControl(access);
        try
        {
            Assert.Throws<UnauthorizedAccessException>(() => File.ReadAllBytes(Canonical));   // positive control
            if (standsIn) config = AudioOutputConfig.Load(_dir);
            Assert.Equal(standsIn, config.StandsInForSavedFile);
            config.CwSpeedWpm = 31;
            config.Save(_dir);
        }
        finally
        {
            access = file.GetAccessControl();
            access.RemoveAccessRule(rule);
            file.SetAccessControl(access);
        }
        Assert.Equal(mine, File.ReadAllBytes(Canonical));
        Assert.Empty(Kept);
    }

    [Fact]
    public void Settings_OK_with_choices_loaded_during_a_lock_writes_none_of_them()
    {
        SeedOperatorsFile();
        byte[] mine = File.ReadAllBytes(Canonical);
        var chosen = LoadedWhileLocked();
        chosen.CwSpeedWpm = 31;

        AudioOutputConfig.PersistUserScope(chosen, _dir);   // the root it reads is readable now

        Assert.Equal(mine, File.ReadAllBytes(Canonical));
    }

    [Fact]
    public void Settings_OK_whose_own_read_met_a_lock_writes_nothing()
    {
        var chosen = SeedOperatorsFile();
        byte[] mine = File.ReadAllBytes(Canonical);
        chosen.CwSpeedWpm = 31;

        var held = new FileStream(Canonical, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        bool released = false;
        AudioOutputConfig.BetweenReadAndWriteForTests = () => { held.Dispose(); released = true; };
        try { AudioOutputConfig.PersistUserScope(chosen, _dir); }
        finally { held.Dispose(); }

        Assert.True(released);   // the lock ended between the read and the save
        Assert.Equal(mine, File.ReadAllBytes(Canonical));
    }

    [Fact]
    public void A_connect_whose_second_read_met_a_lock_keeps_what_the_first_one_read()
    {
        var current = SeedOperatorsFile();
        var root = LoadedWhileLocked();

        current.TakeOperatorChoicesFrom(root);

        Assert.Equal(6, current.PcOutputVolumeDb);
        Assert.False(current.StandsInForSavedFile);
        current.CwSpeedWpm = 31;
        current.Save(_dir);
        Assert.Equal((6, 31), (AudioOutputConfig.Load(_dir).PcOutputVolumeDb, AudioOutputConfig.Load(_dir).CwSpeedWpm));
    }

    [Fact]
    public void A_connect_whose_first_read_met_a_lock_takes_the_second_one_whole()
    {
        SeedOperatorsFile();
        AudioOutputConfig.WriteNoiseFavourites(_dir, Array.Empty<NoiseFavourite>(), new[] { new NoiseFavourite { EngineId = "nr2" } });
        var current = LoadedWhileLocked();

        current.TakeOperatorChoicesFrom(AudioOutputConfig.Load(_dir));

        Assert.False(current.StandsInForSavedFile);
        Assert.Equal((6, 23), (current.PcOutputVolumeDb, current.CwSpeedWpm));   // the Morse speed is not one of the copied choices
        Assert.Equal("nr2", Assert.Single(current.NoiseFavourites).EngineId);
        current.CwSpeedWpm = 31;
        current.Save(_dir);
        Assert.Equal(31, AudioOutputConfig.Load(_dir).CwSpeedWpm);
    }

    [Fact]
    public void Live_values_set_while_the_file_was_locked_are_set_again_by_the_first_load_that_reads_it()
    {
        SeedOperatorsFile();
        int before = FlexBase.PcOutputVolumeDbSetting;
        try
        {
            LoadedWhileLocked().ApplyValuesEditedLive();       // a start during the lock
            Assert.NotEqual(6, FlexBase.PcOutputVolumeDbSetting);

            var settings = AudioOutputConfig.Load(_dir);       // Settings opens
            settings.CaptureValuesEditedLive();                // and its OK saves the live values back
            settings.Save(_dir);

            Assert.Equal(6, AudioOutputConfig.Load(_dir).PcOutputVolumeDb);

            // Only once: a volume changed live afterwards is left alone.
            FlexBase.PcOutputVolumeDbSetting = 3;
            AudioOutputConfig.Load(_dir);
            Assert.Equal(3, FlexBase.PcOutputVolumeDbSetting);
        }
        finally { FlexBase.PcOutputVolumeDbSetting = before; }
    }

    [Fact]
    public void The_engine_does_not_count_as_holding_the_saved_settings_after_a_locked_load()
    {
        SeedOperatorsFile();
        LoadedWhileLocked().NoteEngineApplied();
        Assert.False(AudioOutputConfig.EngineHoldsSavedConfig);
        AudioOutputConfig.Load(_dir).NoteEngineApplied();
        Assert.True(AudioOutputConfig.EngineHoldsSavedConfig);
    }

    // ---- every save ----

    [Fact]
    public void A_save_that_fails_part_way_leaves_the_old_file_whole()
    {
        var config = SeedOperatorsFile();
        byte[] mine = File.ReadAllBytes(Canonical);
        var hook = typeof(AtomicFile).GetField("BeforeReplaceForTests", BindingFlags.Static | BindingFlags.NonPublic)!;
        bool reached = false;
        hook.SetValue(null, (Action<string>)(_ => { reached = true; throw new IOException("cut short (test)"); }));
        try
        {
            config.CwSpeedWpm = 31;
            config.Save(_dir);
            Assert.True(reached);
            Assert.Equal(mine, File.ReadAllBytes(Canonical));

            // And a damaged file whose replacement failed is still in its place, once.
            byte[] damaged = CutShortNow(mine);
            AudioOutputConfig.Load(_dir).Save(_dir);
            Assert.Equal(damaged, File.ReadAllBytes(Canonical));
            Assert.Empty(Kept);
        }
        finally { hook.SetValue(null, null); }
        Assert.Empty(AtomicFile.TempFilesFor(Canonical));
    }

    private byte[] CutShortNow(byte[] whole)
    {
        File.WriteAllBytes(Canonical, whole[..400]);
        return whole[..400];
    }

    [Fact]
    public void Looking_at_the_file_before_a_save_leaves_a_choice_in_force()
    {
        var config = SeedOperatorsFile();
        config.RadioProcessorOffWithCompressor = false;   // the operator's switch; the file still says true
        Assert.False(AudioOutputConfig.RadioProcessorOffWithCompressorInForce);
        config.Save(_dir);
        Assert.False(AudioOutputConfig.RadioProcessorOffWithCompressorInForce);
    }

    // ---- telling the operator ----

    [Theory]
    [InlineData(false, "connect.startup.audio_settings_damaged_defaults")]
    [InlineData(true, "connect.startup.audio_settings_damaged_older_copy")]
    public void A_damaged_file_is_told_of_once_and_the_next_start_is_quiet(bool olderCopy, string key)
    {
        byte[] damaged = CutShort();
        if (olderCopy) WriteOlderCopy(new AudioOutputConfig { CwSpeedWpm = 17 });

        Assert.Equal(new[] { Lexicon.Get(key) }, SaidBy(() => DamagedAudioSettingsNotice.SayIfDue(_dir)));

        Assert.Equal(damaged, File.ReadAllBytes(Assert.Single(Kept)));   // it was kept, as the sentence says
        Assert.Equal(olderCopy ? 17 : new AudioOutputConfig().CwSpeedWpm, AudioOutputConfig.Load(_dir).CwSpeedWpm);
        Assert.Empty(SaidBy(() => DamagedAudioSettingsNotice.SayIfDue(_dir)));
    }

    [Fact]
    public void It_is_still_told_when_a_save_replaced_the_file_before_home_arrived()
    {
        CutShort();
        var config = AudioOutputConfig.Load(_dir);
        config.Save(_dir);
        Assert.Single(SaidBy(() => DamagedAudioSettingsNotice.SayIfDue(_dir)));
        config.Save(_dir);
        Assert.Empty(SaidBy(() => DamagedAudioSettingsNotice.SayIfDue(_dir)));
    }

    [Fact]
    public void A_locked_file_is_not_told_of_and_is_left_alone()
    {
        SeedOperatorsFile();
        byte[] mine = File.ReadAllBytes(Canonical);
        Assert.Empty(WhileLocked(Canonical, () => SaidBy(() => DamagedAudioSettingsNotice.SayIfDue(_dir))));
        Assert.Empty(SaidBy(() => DamagedAudioSettingsNotice.SayIfDue(_dir)));
        Assert.Equal(mine, File.ReadAllBytes(Canonical));
    }

    /// <summary>What was handed to speech by <paramref name="act"/>, oldest first (nothing is rendered).</summary>
    private static string[] SaidBy(Action act)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        act();
        return ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToArray();
    }
}
