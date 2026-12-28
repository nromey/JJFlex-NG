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
/// SavedFileGate), so the two could interleave and one could write its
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
        typeof(AudioOutputConfig).GetField("SavedFileGate", BindingFlags.Static | BindingFlags.NonPublic)!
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
    public void After_load_the_verbosity_save_waits_for_it_too()
    {
        // This said the opposite, and that was the fault: a verbosity save that did
        // not take its turn put back a meter choice saved while it was under way.
        NoiseReductionPerChannelTests.AssertWindowless();
        With(loaded: true, VerbosityLevel.Terse, dir =>
        {
            new AudioOutputConfig().Save(dir);
            var done = new ManualResetEventSlim();
            lock (Gate())
            {
                var saver = new Thread(() => { Flush(dir); done.Set(); }) { IsBackground = true };
                saver.Start();
                Assert.False(done.Wait(300), "the verbosity save ran while another save had the file");
            }
            Assert.True(done.Wait(5000), "the verbosity save never finished after the file was let go");
            Assert.Equal((int)VerbosityLevel.Terse, AudioOutputConfig.Load(dir).SpeechVerbosity);
        });
    }

    private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    /// <summary>The verbosity key's real save, armed as a press arms it: its choice held and its 1.5 s timer running.</summary>
    private static void Press(string dir) =>
        typeof(KeyCommands).GetMethod("SaveVerbositySetting", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(new KeyCommands(new KeyCommandContext { GetConfigDirectory = () => dir }, false), null);

    private static System.Threading.Timer? PendingTimer() =>
        (System.Threading.Timer?)typeof(KeyCommands).GetField("_verbositySaveTimer", AnyStatic)!.GetValue(null);

    private static void ForgetTheChoice()
    {
        PendingTimer()?.Dispose();
        typeof(KeyCommands).GetField("_verbositySaveTimer", AnyStatic)!.SetValue(null, null);
        typeof(KeyCommands).GetField("_verbosityChosenBeforeLoad", AnyStatic)!.SetValue(null, null);
    }

    /// <summary>What the first power-on's Apply does to these two: the saved level, and the loaded flag.</summary>
    private static void FirstApply(VerbosityLevel saved)
    {
        ScreenReaderOutput.CurrentVerbosity = saved;
        AudioOutputConfig.EngineHoldsSavedConfig = true;
    }

    [Fact]
    public void A_level_chosen_before_load_survives_the_first_power_on_and_is_the_level_saved()
    {
        // Repair round 1, Codex's blocker: Chatty saved, Terse pressed and
        // announced while the first connection is pending, and the power-on's
        // Apply sets Chatty back before the 1.5 s save reads the live level.
        NoiseReductionPerChannelTests.AssertWindowless();
        try
        {
            With(loaded: false, VerbosityLevel.Chatty, dir =>
            {
                new AudioOutputConfig { SpeechVerbosity = (int)VerbosityLevel.Chatty }.Save(dir);
                ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;   // the press, announced
                Press(dir);
                long armed = ChoiceGen();
                // The press's own 1.5 s timer is stopped and its save fired by
                // hand below, as the class's other tests do: waiting for the real
                // timer inside a time budget failed once under machine load.
                PendingTimer()?.Dispose();
                FirstApply(VerbosityLevel.Chatty);
                KeyCommands.KeepVerbosityChosenBeforeLoad();               // PowerNowOn, right after Apply
                Assert.Equal(VerbosityLevel.Terse, ScreenReaderOutput.CurrentVerbosity);

                // The save the press armed, as its timer fires 1.5 s after the press.
                ArmedSaveFires(dir, armed);
                Assert.Equal((int)VerbosityLevel.Terse, AudioOutputConfig.Load(dir).SpeechVerbosity);
            });
        }
        finally { ForgetTheChoice(); }
    }

    [Fact]
    public void A_save_that_runs_between_the_first_apply_and_the_put_back_still_writes_the_choice()
    {
        // The other order: the timer fires after Apply set the saved level and
        // before PowerNowOn puts the choice back.
        NoiseReductionPerChannelTests.AssertWindowless();
        try
        {
            With(loaded: false, VerbosityLevel.Chatty, dir =>
            {
                new AudioOutputConfig { SpeechVerbosity = (int)VerbosityLevel.Chatty }.Save(dir);
                ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
                Press(dir);
                PendingTimer()?.Dispose();                                  // fired by hand below instead
                FirstApply(VerbosityLevel.Chatty);
                Flush(dir);
                Assert.Equal((int)VerbosityLevel.Terse, AudioOutputConfig.Load(dir).SpeechVerbosity);
                KeyCommands.KeepVerbosityChosenBeforeLoad();
                Assert.Equal(VerbosityLevel.Terse, ScreenReaderOutput.CurrentVerbosity);
            });
        }
        finally { ForgetTheChoice(); }
    }

    [Fact]
    public void A_press_after_load_then_a_Settings_choice_holds_nothing_for_a_later_apply()
    {
        // Control. Repair round 3 changed this test: it said a press after
        // load holds nothing, with "a later change by another road" standing
        // in for that road. The only other road that sets the level is a
        // power-on's Apply of the saved config, which is exactly what must
        // not undo the press (Codex's re-check), and Settings, which ends the
        // hold. So the later change is now a Settings choice.
        NoiseReductionPerChannelTests.AssertWindowless();
        try
        {
            With(loaded: true, VerbosityLevel.Terse, dir =>
            {
                Press(dir);
                PendingTimer()?.Dispose();
                SettingsChooses(dir, VerbosityLevel.Critical);
                Assert.Null(KeyCommands.KeepVerbosityChosenBeforeLoad());
                Assert.Equal(VerbosityLevel.Critical, ScreenReaderOutput.CurrentVerbosity);
            });
        }
        finally { ForgetTheChoice(); }
    }

    [Fact]
    public void A_press_after_load_survives_a_power_on_that_applies_the_saved_level_before_its_save()
    {
        // Repair round 3, Codex's note: Settings' Apply with no radio set the
        // engine-loaded flag, so a later press held nothing, and a power-on
        // inside the 1.5 s applied the saved level and the save then wrote it.
        NoiseReductionPerChannelTests.AssertWindowless();
        try
        {
            With(loaded: true, VerbosityLevel.Terse, dir =>
            {
                new AudioOutputConfig { SpeechVerbosity = (int)VerbosityLevel.Terse }.Save(dir);
                ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Critical;   // the key
                Press(dir);
                long armed = ChoiceGen();
                PendingTimer()?.Dispose();
                FirstApply(VerbosityLevel.Terse);                                 // the power-on, the saved level
                Assert.Equal(VerbosityLevel.Critical, KeyCommands.KeepVerbosityChosenBeforeLoad());
                Assert.Equal(VerbosityLevel.Critical, ScreenReaderOutput.CurrentVerbosity);
                ArmedSaveFires(dir, armed);
                Assert.Equal((int)VerbosityLevel.Critical, AudioOutputConfig.Load(dir).SpeechVerbosity);
            });
        }
        finally { ForgetTheChoice(); }
    }

    [Fact]
    public void The_first_power_on_puts_the_choice_back_right_after_it_applies_the_saved_config()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "MainWindow.xaml.cs")).Replace("\r\n", "\n");
        int apply = src.IndexOf("CurrentAudioConfig.Apply();", StringComparison.Ordinal);
        Assert.True(apply > 0, "PowerNowOn's Apply moved");
        int keep = src.IndexOf("KeyCommands.KeepVerbosityChosenBeforeLoad()", apply, StringComparison.Ordinal);
        Assert.True(keep > apply, "the put-back no longer follows the first Apply");
        int keepLine = src.LastIndexOf('\n', keep);
        Assert.DoesNotContain("\n            if (", src.Substring(apply, keepLine - apply));   // nothing in between decides
        // Repair round 2: the level put back goes into the config object held
        // there too, so the Meters Panel's whole-object save carries it.
        string after = src.Substring(keep, src.IndexOf(';', keep) - keep);
        Assert.Contains("CurrentAudioConfig.SpeechVerbosity = (int)keptVerbosity", after);
    }

    // ── Repair round 2: the latest choice wins, whichever path made it ──

    private static long ChoiceGen() =>
        (long)typeof(KeyCommands).GetField("_verbosityChoiceGen", AnyStatic)!.GetValue(null)!;

    private static void ArmedSaveFires(string dir, long gen) =>
        typeof(KeyCommands).GetMethod("FlushVerbositySaveIfStillTheChoice", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new object[] { dir, gen });

    /// <summary>Every file under the folder with its write time and bytes, to tell "wrote nothing" from "wrote the same".</summary>
    private static string Snapshot(string dir)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            sb.Append(f).Append('|').Append(File.GetLastWriteTimeUtc(f).Ticks).Append('|')
              .Append(Convert.ToBase64String(File.ReadAllBytes(f))).Append('\n');
        return sb.ToString();
    }

    /// <summary>What a Settings OK or Apply does to the verbosity with no radio: the commit, Apply, and the root save.</summary>
    private static void SettingsChooses(string dir, VerbosityLevel level) =>
        SettingsCommits(dir, chosenHere: true, comboIndex: (int)level);

    /// <summary>
    /// What a Settings OK or Apply does to the verbosity with no radio: the
    /// commit's own choice of level (<see cref="Dialogs.SettingsDialog.VerbosityToCommit"/>),
    /// the key told only for a level chosen here, Apply (which also sets the
    /// engine-loaded flag, AudioOutputConfig.Apply's last line; repair round 3,
    /// Codex's note), and the root save.
    /// </summary>
    private static void SettingsCommits(string dir, bool chosenHere, int comboIndex)
    {
        int level = Dialogs.SettingsDialog.VerbosityToCommit(chosenHere, comboIndex, ScreenReaderOutput.CurrentVerbosity);
        if (chosenHere) KeyCommands.VerbosityChosenElsewhere("Settings");
        ScreenReaderOutput.CurrentVerbosity = (VerbosityLevel)level;                 // _audioConfig.Apply()
        AudioOutputConfig.EngineHoldsSavedConfig = true;                            // and so does its last line
        AudioOutputConfig.PersistUserScope(new AudioOutputConfig { SpeechVerbosity = level }, dir);
    }

    [Fact]
    public void An_untouched_Settings_commit_keeps_a_newer_choice_made_with_the_key()
    {
        // Repair round 3, Codex's blocker: Settings opened showing Chatty, the
        // key chose Off and its save ran, and OK without touching the combo
        // wrote Chatty back.
        NoiseReductionPerChannelTests.AssertWindowless();
        try
        {
            With(loaded: false, VerbosityLevel.Chatty, dir =>
            {
                new AudioOutputConfig { SpeechVerbosity = (int)VerbosityLevel.Chatty }.Save(dir);
                int shown = AudioOutputConfig.Load(dir).SpeechVerbosity;      // Settings opens: Chatty
                ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Critical; // then the key: Off
                Press(dir);
                ArmedSaveFires(dir, ChoiceGen());
                PendingTimer()?.Dispose();
                Assert.Equal((int)VerbosityLevel.Critical, AudioOutputConfig.Load(dir).SpeechVerbosity);   // control: saved

                SettingsCommits(dir, chosenHere: false, comboIndex: shown);    // OK, combo untouched
                Assert.Equal(VerbosityLevel.Critical, ScreenReaderOutput.CurrentVerbosity);
                Assert.Equal((int)VerbosityLevel.Critical, AudioOutputConfig.Load(dir).SpeechVerbosity);
            });
        }
        finally { ForgetTheChoice(); }
    }

    [Fact]
    public void Control_a_Settings_commit_that_chose_the_shown_level_again_writes_it()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        try
        {
            With(loaded: false, VerbosityLevel.Chatty, dir =>
            {
                new AudioOutputConfig { SpeechVerbosity = (int)VerbosityLevel.Chatty }.Save(dir);
                ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Critical;
                Press(dir);
                PendingTimer()?.Dispose();
                SettingsCommits(dir, chosenHere: true, comboIndex: (int)VerbosityLevel.Chatty);
                Assert.Equal(VerbosityLevel.Chatty, ScreenReaderOutput.CurrentVerbosity);
                Assert.Equal((int)VerbosityLevel.Chatty, AudioOutputConfig.Load(dir).SpeechVerbosity);
            });
        }
        finally { ForgetTheChoice(); }
    }

    [Fact]
    public void A_Settings_choice_made_after_the_keys_save_has_run_is_kept_at_the_first_power_on()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        try
        {
            With(loaded: false, VerbosityLevel.Chatty, dir =>
            {
                new AudioOutputConfig { SpeechVerbosity = (int)VerbosityLevel.Chatty }.Save(dir);
                ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;    // the key, before any radio
                Press(dir);
                ArmedSaveFires(dir, ChoiceGen());                             // its save, 1.5 s later
                PendingTimer()?.Dispose();
                Assert.Equal((int)VerbosityLevel.Terse, AudioOutputConfig.Load(dir).SpeechVerbosity);   // positive control

                SettingsChooses(dir, VerbosityLevel.Critical);
                FirstApply((VerbosityLevel)AudioOutputConfig.Load(dir).SpeechVerbosity);
                Assert.Null(KeyCommands.KeepVerbosityChosenBeforeLoad());
                Assert.Equal(VerbosityLevel.Critical, ScreenReaderOutput.CurrentVerbosity);
                Assert.Equal((int)VerbosityLevel.Critical, AudioOutputConfig.Load(dir).SpeechVerbosity);
            });
        }
        finally { ForgetTheChoice(); }
    }

    [Fact]
    public void A_keys_save_still_pending_when_Settings_chooses_writes_nothing_over_it()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        try
        {
            With(loaded: false, VerbosityLevel.Chatty, dir =>
            {
                new AudioOutputConfig { SpeechVerbosity = (int)VerbosityLevel.Chatty }.Save(dir);
                ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
                Press(dir);
                long armed = ChoiceGen();
                SettingsChooses(dir, VerbosityLevel.Critical);
                Assert.Null(PendingTimer());                                  // the armed timer is gone
                var before = Snapshot(dir);
                ArmedSaveFires(dir, armed);                                   // and a callback already on its way writes nothing
                Assert.Equal(before, Snapshot(dir));
                Assert.Equal((int)VerbosityLevel.Critical, AudioOutputConfig.Load(dir).SpeechVerbosity);
                FirstApply(VerbosityLevel.Critical);
                Assert.Null(KeyCommands.KeepVerbosityChosenBeforeLoad());
                Assert.Equal(VerbosityLevel.Critical, ScreenReaderOutput.CurrentVerbosity);
            });
        }
        finally { ForgetTheChoice(); }
    }

    [Fact]
    public void Control_a_key_pressed_after_the_Settings_choice_is_the_latest_and_is_kept()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        try
        {
            With(loaded: false, VerbosityLevel.Chatty, dir =>
            {
                new AudioOutputConfig { SpeechVerbosity = (int)VerbosityLevel.Chatty }.Save(dir);
                SettingsChooses(dir, VerbosityLevel.Critical);
                ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;    // the key, after Settings
                Press(dir);
                long armed = ChoiceGen();
                PendingTimer()?.Dispose();
                FirstApply(VerbosityLevel.Critical);
                Assert.Equal(VerbosityLevel.Terse, KeyCommands.KeepVerbosityChosenBeforeLoad());
                Assert.Equal(VerbosityLevel.Terse, ScreenReaderOutput.CurrentVerbosity);
                ArmedSaveFires(dir, armed);
                Assert.Equal((int)VerbosityLevel.Terse, AudioOutputConfig.Load(dir).SpeechVerbosity);
            });
        }
        finally { ForgetTheChoice(); }
    }

    // ── Repair round 4 (Codex's blocker): a choice is spent by its commit ──

    /// <summary>A Settings dialog's own state, with no window built.</summary>
    private static Dialogs.SettingsDialog OpenSettings() =>
        (Dialogs.SettingsDialog)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Dialogs.SettingsDialog));

    /// <summary>The operator moves the verbosity combo in the open dialog.</summary>
    private static void ChoosesInTheCombo(Dialogs.SettingsDialog d) =>
        typeof(Dialogs.SettingsDialog).GetMethod("SpeechVerbosityCombo_ChosenHere", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(d, new object?[] { null, null });

    /// <summary>One Apply or OK of the open dialog, as SaveSettings and ApplyAllSettings do it.</summary>
    private static void Commits(Dialogs.SettingsDialog d, string dir, int comboIndex, bool spendTheChoice = true)
    {
        int level = d.VerbosityForThisCommit(comboIndex, ScreenReaderOutput.CurrentVerbosity);
        if (d.VerbosityForThisCommit(-1, VerbosityLevel.Critical) == -1) KeyCommands.VerbosityChosenElsewhere("Settings");
        ScreenReaderOutput.CurrentVerbosity = (VerbosityLevel)level;
        AudioOutputConfig.EngineHoldsSavedConfig = true;
        AudioOutputConfig.PersistUserScope(new AudioOutputConfig { SpeechVerbosity = level }, dir);
        if (spendTheChoice) d.VerbosityCommitted();
    }

    [Fact]
    public void A_second_commit_with_Settings_still_open_keeps_a_level_the_key_chose_after_the_first()
    {
        // Codex: Apply Terse, then the verbosity key to Off with Settings still
        // open, then Apply or OK for another field wrote Terse back over Off.
        NoiseReductionPerChannelTests.AssertWindowless();
        try
        {
            With(loaded: true, VerbosityLevel.Chatty, dir =>
            {
                var d = OpenSettings();
                ChoosesInTheCombo(d);                                          // Terse, in the combo
                Commits(d, dir, (int)VerbosityLevel.Terse);                    // Apply
                Assert.Equal((int)VerbosityLevel.Terse, AudioOutputConfig.Load(dir).SpeechVerbosity);

                ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Critical; // the key: Off
                Press(dir);
                ArmedSaveFires(dir, ChoiceGen());
                PendingTimer()?.Dispose();
                Assert.Equal((int)VerbosityLevel.Critical, AudioOutputConfig.Load(dir).SpeechVerbosity);

                Commits(d, dir, (int)VerbosityLevel.Terse);                    // Apply or OK for another field; the combo still shows Terse
                Assert.Equal(VerbosityLevel.Critical, ScreenReaderOutput.CurrentVerbosity);
                Assert.Equal((int)VerbosityLevel.Critical, AudioOutputConfig.Load(dir).SpeechVerbosity);

                ChoosesInTheCombo(d);                                          // control: a choice after the Apply counts
                Commits(d, dir, (int)VerbosityLevel.Chatty);
                Assert.Equal((int)VerbosityLevel.Chatty, AudioOutputConfig.Load(dir).SpeechVerbosity);
            });
        }
        finally { ForgetTheChoice(); }
    }

    [Fact]
    public void Control_without_spending_the_choice_the_second_commit_writes_the_first_level_back()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        try
        {
            With(loaded: true, VerbosityLevel.Chatty, dir =>
            {
                var d = OpenSettings();
                ChoosesInTheCombo(d);
                Commits(d, dir, (int)VerbosityLevel.Terse, spendTheChoice: false);
                ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Critical;
                Press(dir);
                ArmedSaveFires(dir, ChoiceGen());
                PendingTimer()?.Dispose();
                Commits(d, dir, (int)VerbosityLevel.Terse, spendTheChoice: false);
                Assert.Equal((int)VerbosityLevel.Terse, AudioOutputConfig.Load(dir).SpeechVerbosity);   // Codex's defect, reproduced
            });
        }
        finally { ForgetTheChoice(); }
    }

    [Fact]
    public void The_Settings_commit_spends_the_verbosity_choice_once_it_is_applied_and_saved()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "Dialogs", "SettingsDialog.xaml.cs")).Replace("\r\n", "\n");
        int apply = src.IndexOf("private bool ApplyAllSettings(bool closing)", StringComparison.Ordinal);
        int saved = src.IndexOf("if (!SaveSettings()) return false;", apply, StringComparison.Ordinal);
        int profiles = src.IndexOf("if (!CommitRadioProfiles(queued, applied, failed)) return false;", apply, StringComparison.Ordinal);
        int port = src.IndexOf("if (!CommitPortForwardIfDirty(queued, applied, refused, failed)) return false;", apply, StringComparison.Ordinal);
        int applied = src.IndexOf("SettingsApplied?.Invoke();\n            VerbosityCommitted();", apply, StringComparison.Ordinal);
        Assert.True(saved > apply && profiles > saved && port > profiles && applied > port,
            "the choice is spent after the commit's application and save, and never by a commit that stopped short");
        Assert.Equal(2, src.Split("VerbosityCommitted()").Length - 1);         // its definition and the one commit
    }

    [Fact]
    public void The_Settings_commit_tells_the_verbosity_key_before_it_applies_and_saves()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "Dialogs", "SettingsDialog.xaml.cs")).Replace("\r\n", "\n");
        int set = src.IndexOf("_audioConfig.SpeechVerbosity = VerbosityToCommit(_verbosityChosenHere,", StringComparison.Ordinal);
        int told = src.IndexOf("if (_verbosityChosenHere) KeyCommands.VerbosityChosenElsewhere(\"Settings\");", StringComparison.Ordinal);
        int apply = src.IndexOf("_audioConfig.Apply();", set, StringComparison.Ordinal);
        Assert.True(set > 0 && told > set && apply > told, "the Settings commit no longer tells the key before Apply");
        // Repair round 3: "chosen here" is the operator's own change, never
        // the dialog showing the level it opened with.
        int shown = src.IndexOf("_showingVerbosity = true;\n            SpeechVerbosityCombo.SelectedIndex = Math.Clamp(_audioConfig.SpeechVerbosity, 0, 2);\n            _showingVerbosity = false;", StringComparison.Ordinal);
        int wired = src.IndexOf("SpeechVerbosityCombo.SelectionChanged += SpeechVerbosityCombo_ChosenHere;", StringComparison.Ordinal);
        Assert.True(shown > 0 && wired > shown, "the combo's own change is not what marks a choice made here");
        Assert.Contains("if (!_showingVerbosity) _verbosityChosenHere = true;", src);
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
