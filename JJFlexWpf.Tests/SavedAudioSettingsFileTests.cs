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
/// Three states. Damaged (it opened and is no settings file): the load that finds it
/// keeps it under another name and puts the settings in use in its place, and it is
/// told once at start; when that fails it is treated as a locked one. Locked (it would not open): never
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
        AudioOutputConfig.TakeDamagedFileToTell();   // nothing left over from another class
    }

    public void Dispose()
    {
        BeforeReplace(null);
        AudioOutputConfig.TakeDamagedFileToTell();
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

    /// <summary>Run just before a finished save is swapped into place; a throw there is a failed replacement.</summary>
    private static void BeforeReplace(Action<string>? hook) =>
        typeof(AtomicFile).GetField("BeforeReplaceForTests", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, hook);

    /// <summary>A load of the damaged file whose replacement failed.</summary>
    private AudioOutputConfig LoadedAndNotReplaced()
    {
        bool reached = false;
        BeforeReplace(_ => { reached = true; throw new IOException("cut short (test)"); });
        try { return AudioOutputConfig.Load(_dir); }
        finally { BeforeReplace(null); Assert.True(reached); }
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
    public void A_damaged_file_is_kept_and_replaced_by_the_load_that_finds_it(bool throughSettings)
    {
        byte[] damaged = CutShort();
        var config = AudioOutputConfig.Load(_dir);

        // Before anything saved: the bytes kept, a good file in place, ordinary settings.
        Assert.Equal(damaged, File.ReadAllBytes(Assert.Single(Kept)));
        Assert.False(config.StandsInForSavedFile);
        Assert.False(AudioOutputConfig.Load(_dir).StandsInForSavedFile);
        Assert.Single(Kept);

        config.CwSpeedWpm = 31;
        Assert.True(throughSettings ? AudioOutputConfig.PersistUserScope(config, _dir) : config.Save(_dir));
        Assert.Equal(31, AudioOutputConfig.Load(_dir).CwSpeedWpm);
        Assert.Single(Kept);
    }

    [Fact]
    public void A_file_with_one_value_that_makes_no_sense_is_damaged_too_and_its_favourites_are_kept()
    {
        SeedOperatorsFile();
        AudioOutputConfig.WriteNoiseFavourites(_dir, Array.Empty<NoiseFavourite>(), new[] { new NoiseFavourite { EngineId = "nr2" } });
        string text = File.ReadAllText(Canonical).Replace("<CwSpeedWpm>23<", "<CwSpeedWpm>fast<");
        File.WriteAllText(Canonical, text);

        var config = AudioOutputConfig.Load(_dir);

        Assert.Equal(text, File.ReadAllText(Assert.Single(Kept)));
        Assert.Equal("nr2", Assert.Single(config.NoiseFavourites).EngineId);
        Assert.Equal("nr2", Assert.Single(AudioOutputConfig.Load(_dir).NoiseFavourites).EngineId);
    }

    /// <summary>
    /// The settings of an earlier load that could not replace the file stand in for it
    /// for good: once a later load has replaced it and a choice was saved, they may not
    /// write over that choice.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_stale_copy_from_before_the_repair_never_overwrites_a_newer_choice(bool throughSettings)
    {
        CutShort();
        var stale = LoadedAndNotReplaced();
        Assert.True(stale.StandsInForSavedFile);

        var newer = AudioOutputConfig.Load(_dir);
        newer.PcOutputVolumeDb = 6;
        newer.CwSpeedWpm = 23;
        Assert.True(newer.Save(_dir));

        stale.CwSpeedWpm = 31;
        Assert.False(throughSettings ? AudioOutputConfig.PersistUserScope(stale, _dir) : stale.Save(_dir));

        var there = AudioOutputConfig.Load(_dir);
        Assert.Equal((6, 23), (there.PcOutputVolumeDb, there.CwSpeedWpm));
        Assert.Single(Kept);
    }

    /// <summary>Kept or replaced, but not both: as for a locked file, and nothing is said.</summary>
    [Fact]
    public void A_damaged_file_that_could_not_be_replaced_is_left_alone_and_nothing_is_said()
    {
        byte[] damaged = CutShort();
        var config = LoadedAndNotReplaced();

        Assert.True(config.StandsInForSavedFile);
        Assert.Equal(damaged, File.ReadAllBytes(Canonical));
        Assert.Empty(Kept);
        Assert.Empty(SaidBy(DamagedAudioSettingsNotice.SayIfDue));

        // And by their own save, now that writing works again, neither.
        config.CwSpeedWpm = 31;
        Assert.False(config.Save(_dir));
        Assert.False(AudioOutputConfig.PersistUserScope(config, _dir));
        Assert.Equal(damaged, File.ReadAllBytes(Canonical));
        Assert.Empty(Kept);
        Assert.Empty(SaidBy(DamagedAudioSettingsNotice.SayIfDue));

        // The next load does both, and that is told.
        Assert.False(AudioOutputConfig.Load(_dir).StandsInForSavedFile);
        Assert.Equal(damaged, File.ReadAllBytes(Assert.Single(Kept)));
        Assert.Single(SaidBy(DamagedAudioSettingsNotice.SayIfDue));
    }

    /// <summary>The older copy is damaged and the only one: it stays where it is, which is what keeps it.</summary>
    [Fact]
    public void A_damaged_older_copy_with_no_newer_file_stays_and_a_good_file_is_written()
    {
        byte[] damaged = CutShort();
        Directory.CreateDirectory(Path.GetDirectoryName(Older)!);
        File.Move(Canonical, Older);

        Assert.False(AudioOutputConfig.Load(_dir).StandsInForSavedFile);

        Assert.Equal(damaged, File.ReadAllBytes(Older));
        Assert.Empty(Kept);
        Assert.True(File.Exists(Canonical));
        Assert.Equal(new[] { Lexicon.Get("connect.startup.audio_settings_damaged_defaults") }, SaidBy(DamagedAudioSettingsNotice.SayIfDue));
        AudioOutputConfig.Load(_dir);
        Assert.Empty(SaidBy(DamagedAudioSettingsNotice.SayIfDue));
    }

    /// <summary>Another program put a good file there after it was read as damaged.</summary>
    [Fact]
    public void A_file_repaired_by_someone_else_in_the_meantime_is_not_written_over()
    {
        SeedOperatorsFile();
        byte[] mine = File.ReadAllBytes(Canonical);
        var saved = typeof(AudioOutputConfig).GetNestedType("SavedFile", BindingFlags.NonPublic)!;
        object damaged = Enum.Parse(saved, "Damaged");
        object? wrote = typeof(AudioOutputConfig).GetMethod("WriteTo", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(new AudioOutputConfig(), new object?[] { _dir, false, false, damaged });
        Assert.Equal(false, wrote);
        Assert.Equal(mine, File.ReadAllBytes(Canonical));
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
        Assert.Null(AudioOutputConfig.TakeDamagedFileToTell());
    }

    // ---- the older copy ----

    [Fact]
    public void An_older_copy_takes_the_place_of_a_newer_damaged_file_and_the_damaged_one_is_kept()
    {
        byte[] damaged = CutShort();
        WriteOlderCopy(new AudioOutputConfig { CwSpeedWpm = 17 });
        string older = File.ReadAllText(Older);

        var config = AudioOutputConfig.Load(_dir);
        Assert.Equal(17, config.CwSpeedWpm);
        Assert.False(config.StandsInForSavedFile);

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

        LoadedAndNotReplaced();

        Assert.Equal(damaged, File.ReadAllBytes(Canonical));
        Assert.Empty(Kept);
        Assert.False(File.Exists(marker));

        // Once it is replaced, the settings are ordinary and the move is made.
        Assert.Equal(0.9f, AudioOutputConfig.Load(_dir).RNNoiseStrength);
        Assert.True(File.Exists(marker));
        File.Delete(marker);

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
        bool reached = false;
        BeforeReplace(_ => { reached = true; throw new IOException("cut short (test)"); });
        config.CwSpeedWpm = 31;
        Assert.False(config.Save(_dir));
        Assert.True(reached);
        Assert.Equal(mine, File.ReadAllBytes(Canonical));

        // And a file damaged since it was loaded is still in its place, once.
        byte[] damaged = CutShortNow(mine);
        Assert.False(config.Save(_dir));
        Assert.Equal(damaged, File.ReadAllBytes(Canonical));
        Assert.Empty(Kept);
        BeforeReplace(null);

        // The operator's own settings, loaded before it: they save, and the bytes are kept.
        Assert.True(config.Save(_dir));
        Assert.Equal(damaged, File.ReadAllBytes(Assert.Single(Kept)));
        Assert.Equal((6, 31), (AudioOutputConfig.Load(_dir).PcOutputVolumeDb, AudioOutputConfig.Load(_dir).CwSpeedWpm));
        Assert.Empty(SaidBy(DamagedAudioSettingsNotice.SayIfDue));   // neither the defaults nor an older copy is in use
        Assert.Empty(AtomicFile.TempFilesFor(Canonical));
    }

    private byte[] CutShortNow(byte[] whole)
    {
        File.WriteAllBytes(Canonical, whole[..400]);
        return whole[..400];
    }

    /// <summary>
    /// A save reads the file first. What that read finds is never in force, not even for
    /// a moment: the handoff's tick reads the setting on its own thread.
    /// </summary>
    [Fact]
    public void A_saves_look_at_the_file_puts_nothing_in_force_even_for_a_moment()
    {
        var config = SeedOperatorsFile();   // the file says the processor goes off
        AudioOutputConfig.RadioProcessorOffWithCompressorInForce = false;   // the operator's switch, not yet saved

        // The look itself, which is all a save does to the file before writing it.
        object?[] args = { Canonical, null };
        typeof(AudioOutputConfig).GetMethod("LookAt", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, args);
        Assert.True(Assert.IsType<AudioOutputConfig>(args[1]).RadioProcessorOffWithCompressor);   // positive control: it read the file
        Assert.False(AudioOutputConfig.RadioProcessorOffWithCompressorInForce);

        // And the two saves that read the file whole first, seen from between their read and their write.
        bool? during = null;
        AudioOutputConfig.BetweenReadAndWriteForTests = () => during = AudioOutputConfig.RadioProcessorOffWithCompressorInForce;
        Assert.True(AudioOutputConfig.PersistUserScope(config, _dir));
        Assert.False(during);
        during = null;
        Assert.True(AudioOutputConfig.UpdateSaved(_dir, c => c.CwSpeedWpm = 31));
        Assert.False(during);
        AudioOutputConfig.BetweenReadAndWriteForTests = null;
        Assert.True(config.Save(_dir));
        Assert.False(AudioOutputConfig.RadioProcessorOffWithCompressorInForce);

        // Loading is what puts the file's setting in force.
        AudioOutputConfig.Load(_dir);
        Assert.True(AudioOutputConfig.RadioProcessorOffWithCompressorInForce);
    }

    // ---- what Settings says ----

    /// <summary>
    /// With a radio (the window's own save, then the root's) and with none. Settings'
    /// commit saves behind SettingsApplied, so the config remembers the refusal and the
    /// receipt carries it.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Settings_never_says_saved_when_the_save_was_refused(bool connected, bool closing)
    {
        var chosen = SeedOperatorsFile();
        chosen.CwSpeedWpm = 31;
        string notSaved = Lexicon.Get("settings.audio.settings_not_saved");

        var failed = new System.Collections.Generic.List<string>();
        bool saved = WhileLocked(Canonical, () =>
        {
            if (connected) Assert.False(chosen.Save(_dir));
            Assert.False(AudioOutputConfig.PersistUserScope(chosen, _dir));
            return Dialogs.SettingsDialog.NoteAudioSave(chosen, failed);
        });
        Assert.False(saved);
        Assert.Equal(notSaved, Assert.Single(failed));
        string said = Dialogs.SettingsDialog.CommitAnnouncement(closing, false, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), failed).Spoken!;
        Assert.StartsWith(notSaved, said);
        Assert.DoesNotContain(Lexicon.Get("settings.commit.saved_spoken"), said);
        Assert.DoesNotContain(Lexicon.Get("settings.commit.applied_spoken"), said);

        // With a radio, a lock that ended between the two saves: the second one carries
        // every setting Settings edits, so nothing was lost and nothing is said.
        failed.Clear();
        Assert.False(WhileLocked(Canonical, () => chosen.Save(_dir)));
        Assert.True(AudioOutputConfig.PersistUserScope(chosen, _dir));
        Assert.True(Dialogs.SettingsDialog.NoteAudioSave(chosen, failed));
        // But the window's own save alone, refused, is said.
        Assert.False(WhileLocked(Canonical, () => chosen.Save(_dir)));
        Assert.False(Dialogs.SettingsDialog.NoteAudioSave(chosen, failed));

        // The next commit's save lands, and nothing is left over from this one.
        failed.Clear();
        Assert.True(AudioOutputConfig.PersistUserScope(chosen, _dir));
        Assert.True(Dialogs.SettingsDialog.NoteAudioSave(chosen, failed));
        Assert.Empty(failed);
        Assert.Equal(31, AudioOutputConfig.Load(_dir).CwSpeedWpm);
    }

    /// <summary>
    /// What is said has to be true of the settings the window applies afterwards. Settings
    /// opened during a lock; when the file is free again at OK, the refused save takes the
    /// file's values, so the change is not in use; when it is still held, the change is.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void What_is_said_of_a_refused_save_is_true_of_the_settings_then_applied(bool freeAgain, bool closing)
    {
        SeedOperatorsFile();
        var chosen = LoadedWhileLocked();
        Assert.False(chosen.BrailleEnabled);
        chosen.BrailleEnabled = true;       // the operator's change, in the object the window applies
        chosen.CwNotificationsEnabled = !chosen.CwNotificationsEnabled;

        bool SaveAsTheWindowDoes()
        {
            Assert.False(chosen.Save(_dir));
            Assert.False(AudioOutputConfig.PersistUserScope(chosen, _dir));
            return true;
        }
        if (freeAgain) SaveAsTheWindowDoes(); else WhileLocked(Canonical, SaveAsTheWindowDoes);
        Assert.Equal(!freeAgain, chosen.BrailleEnabled);   // positive control: in use only while the file was held

        var failed = new System.Collections.Generic.List<string>();
        Assert.False(Dialogs.SettingsDialog.NoteAudioSave(chosen, failed));
        string said = Dialogs.SettingsDialog.CommitAnnouncement(closing, false, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), failed).Spoken!;

        Assert.DoesNotContain("in use", said);          // false when the file's values were taken
        Assert.DoesNotContain("That change", said);     // there were two
        // The whole of it, as it is heard.
        Assert.Equal(Lexicon.Get("settings.audio.settings_not_saved") + " "
            + Lexicon.Get(closing ? "settings.commit.saved_others_spoken" : "settings.commit.applied_others_spoken"), said);

        // And with another change waiting: a paragraph of its own on OK, first on Apply.
        var waiting = Dialogs.SettingsDialog.CommitAnnouncement(closing, false, Array.Empty<string>(), new[] { "A change waits." }, Array.Empty<string>(), failed);
        string nl = Environment.NewLine, sentence = Lexicon.Get("settings.audio.settings_not_saved");
        Assert.Equal(closing
            ? Lexicon.Get("settings.commit.some_items_wait_lead_refused") + nl + nl + "A change waits." + nl + nl + sentence
            : sentence + Lexicon.Get("settings.commit.waiting_lead") + "A change waits.", closing ? waiting.Advisory : waiting.Spoken);
    }

    /// <summary>The commit itself builds a window's worth of controls, so its order is read from the source.</summary>
    [Fact]
    public void Settings_commit_asks_after_the_save_and_before_it_speaks()
    {
        string main = File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "Dialogs", "SettingsDialog.xaml.cs")).Replace("\r\n", "\n");
        int cleared = main.IndexOf("_audioConfig.TakeSaveRefused();", StringComparison.Ordinal);
        int saved = main.IndexOf("SettingsApplied?.Invoke();\n", StringComparison.Ordinal);
        int asked = main.IndexOf("NoteAudioSave(_audioConfig, failed);", StringComparison.Ordinal);
        int said = main.IndexOf("var said = CommitAnnouncement(", StringComparison.Ordinal);
        Assert.True(cleared > 0 && saved > cleared && asked > saved && said > asked);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    // ---- the choices the menu bar copies when Settings opens ----

    [Fact]
    public void The_tuning_hash_and_typing_sound_are_not_taken_from_settings_that_stand_in()
    {
        SeedOperatorsFile();
        WriteOlderCopy(new AudioOutputConfig { TuningHash = "older", TypingSound = TypingSoundMode.Off });
        var mine = new AudioOutputConfig { TuningHash = "mine", TypingSound = TypingSoundMode.Beep };

        var root = LoadedWhileLocked();
        Assert.Equal("older", root.TuningHash);   // positive control: the older copy stands in
        mine.TakeTypingChoicesFrom(root);
        Assert.Equal(("mine", TypingSoundMode.Beep), (mine.TuningHash, mine.TypingSound));

        // From the operator's own file, both are taken.
        mine.TakeTypingChoicesFrom(new AudioOutputConfig { TuningHash = "root", TypingSound = TypingSoundMode.Off });
        Assert.Equal(("root", TypingSoundMode.Off), (mine.TuningHash, mine.TypingSound));
    }

    // ---- telling the operator ----

    [Theory]
    [InlineData(false, "connect.startup.audio_settings_damaged_defaults")]
    [InlineData(true, "connect.startup.audio_settings_damaged_older_copy")]
    public void A_damaged_file_is_told_of_once_and_the_next_start_is_quiet(bool olderCopy, string key)
    {
        byte[] damaged = CutShort();
        if (olderCopy) WriteOlderCopy(new AudioOutputConfig { CwSpeedWpm = 17 });
        Assert.Empty(SaidBy(DamagedAudioSettingsNotice.SayIfDue));   // it reads no file: nothing has been loaded yet

        for (int load = 0; load < 3; load++) AudioOutputConfig.Load(_dir);   // a start loads it more than once
        Assert.Equal(new[] { Lexicon.Get(key) }, SaidBy(DamagedAudioSettingsNotice.SayIfDue));

        Assert.Equal(damaged, File.ReadAllBytes(Assert.Single(Kept)));   // it was kept, as the sentence says
        Assert.Equal(olderCopy ? 17 : new AudioOutputConfig().CwSpeedWpm, AudioOutputConfig.Load(_dir).CwSpeedWpm);
        Assert.Empty(SaidBy(DamagedAudioSettingsNotice.SayIfDue));
    }

    [Fact]
    public void A_locked_file_is_not_told_of_and_is_left_alone()
    {
        SeedOperatorsFile();
        byte[] mine = File.ReadAllBytes(Canonical);
        LoadedWhileLocked();
        Assert.Empty(SaidBy(DamagedAudioSettingsNotice.SayIfDue));
        AudioOutputConfig.Load(_dir);
        Assert.Empty(SaidBy(DamagedAudioSettingsNotice.SayIfDue));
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
