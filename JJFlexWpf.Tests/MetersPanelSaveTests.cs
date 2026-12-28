using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using JJFlexWpf.Controls;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// The meters panel saves a meter the moment the operator changes it. Until
/// this was wired, <c>MetersPanel.SaveToConfig</c> had no caller, so a meter
/// added, deleted or edited in the panel reached disk only if a Settings OK or
/// a verbosity change happened to follow.
/// </summary>
/// <remarks>
/// <b>Windowless and silent.</b> MTA thread throughout; the save is run through
/// its static core with config objects and a temporary folder, and the wiring
/// is read from source. No panel is constructed.
/// </remarks>
public sealed class MetersPanelSaveTests : IDisposable
{
    // These run the save as it is after a connect has applied the saved
    // config. Before that, the save refuses (AudioConfigBeforeLoadTests).
    private readonly bool _wasLoaded = AudioOutputConfig.EngineHoldsSavedConfig;

    public MetersPanelSaveTests() => AudioOutputConfig.EngineHoldsSavedConfig = true;

    public void Dispose() => AudioOutputConfig.EngineHoldsSavedConfig = _wasLoaded;

    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jjflex-meterssave-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void With_a_radio_open_the_change_goes_into_the_live_config_and_the_file()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string dir = TempDir();
        try
        {
            new AudioOutputConfig { CwSpeedWpm = 31 }.Save(dir);
            var live = new AudioOutputConfig();

            bool saved = MetersPanel.PersistMeterChoices(() => live, dir, c => c.MeterSpeechIntervalSeconds = 7);

            Assert.True(saved);
            Assert.Equal(7, live.MeterSpeechIntervalSeconds);
            var reopened = AudioOutputConfig.Load(dir);
            Assert.Equal(7, reopened.MeterSpeechIntervalSeconds);
            Assert.Equal(31, reopened.CwSpeedWpm);   // the change alone, not the live config whole
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void With_no_radio_open_the_change_is_saved_into_the_root_file_and_the_rest_is_kept()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "audioConfig.xml"),
                "<?xml version=\"1.0\" encoding=\"utf-8\"?><AudioOutputConfig><CwSpeedWpm>31</CwSpeedWpm></AudioOutputConfig>");

            // The live source answers null with no radio powered on.
            bool saved = MetersPanel.PersistMeterChoices(() => null, dir, c => c.MeterSpeechIntervalSeconds = 9);

            Assert.True(saved);
            var reopened = AudioOutputConfig.Load(dir);
            Assert.Equal(9, reopened.MeterSpeechIntervalSeconds);
            Assert.Equal(31, reopened.CwSpeedWpm); // the rest of the root file as it was
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void Before_any_connect_has_set_the_hooks_the_change_still_reaches_the_root_file()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string dir = TempDir();
        try
        {
            bool saved = MetersPanel.PersistMeterChoices(null, dir, c => c.MeterSpeechIntervalSeconds = 4);

            Assert.True(saved);
            Assert.Equal(4, AudioOutputConfig.Load(dir).MeterSpeechIntervalSeconds);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    /// <summary>
    /// Two saves of one choice each, overlapping: the first is held after it has read
    /// the file and before it writes, and the second is made meanwhile. Each writes the
    /// whole file, so with nothing keeping them apart the first put the second one's old
    /// value back. "whole" is a save of every setting in use, as the volume keys make.
    /// </summary>
    [Theory]
    [InlineData("verbosity", "meter tones")]
    [InlineData("verbosity", "Peak Watcher")]
    [InlineData("meter tones", "verbosity")]
    [InlineData("Peak Watcher", "verbosity")]
    [InlineData("verbosity", "whole")]
    [InlineData("Peak Watcher", "whole")]
    public void Two_saves_that_overlap_both_reach_the_file(string first, string second)
        => WithDoors("radio open", startOn: false, (dir, live) =>
        {
            var wasLevel = Radios.ScreenReaderOutput.CurrentVerbosity;
            bool wasPeak = MeterToneEngine.PeakWatcherEnabled;
            using var read = new System.Threading.ManualResetEventSlim();
            using var write = new System.Threading.ManualResetEventSlim();
            using var asked = new System.Threading.ManualResetEventSlim();
            try
            {
                Radios.ScreenReaderOutput.CurrentVerbosity = Radios.VerbosityLevel.Terse;
                MeterToneEngine.PeakWatcherEnabled = true;
                live.PeakWatcherEnabled = true;
                live.SpeechVerbosity = (int)Radios.VerbosityLevel.Chatty;
                live.Save(dir);

                void Make(string save)
                {
                    if (save == "meter tones") MeterToneEngine.ToggleEnabled();
                    else if (save == "Peak Watcher") PressPeakWatcherItem();
                    else if (save == "whole") { live.CwSpeedWpm = 33; live.Save(dir); }
                    else typeof(KeyCommands).GetMethod("FlushVerbositySave",
                        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
                        .Invoke(null, new object[] { dir });
                }

                AudioOutputConfig.BetweenReadAndWriteForTests = () =>
                {
                    AudioOutputConfig.BetweenReadAndWriteForTests = null;   // the first save alone
                    read.Set();
                    Assert.True(write.Wait(TimeSpan.FromSeconds(20)));
                };
                var one = System.Threading.Tasks.Task.Run(() => OnItsOwnThread(() => Make(first)));
                Assert.True(read.Wait(TimeSpan.FromSeconds(20)), "the first save never read the file");
                var two = System.Threading.Tasks.Task.Run(() => OnItsOwnThread(() => { asked.Set(); Make(second); }));
                Assert.True(asked.Wait(TimeSpan.FromSeconds(20)), "the second save never started");
                two.Wait(TimeSpan.FromSeconds(1));   // finished, or waiting its turn
                write.Set();
                Assert.True(System.Threading.Tasks.Task.WaitAll(new[] { one, two }, TimeSpan.FromSeconds(30)), "a save never finished");

                var after = AudioOutputConfig.Load(dir);
                foreach (string save in new[] { first, second })
                {
                    if (save == "meter tones") Assert.True(after.MeterTonesEnabled, "the meter tones choice was undone");
                    else if (save == "Peak Watcher") Assert.False(after.PeakWatcherEnabled, "the Peak Watcher choice was undone");
                    else if (save == "whole") Assert.Equal(33, after.CwSpeedWpm);
                    else Assert.Equal((int)Radios.VerbosityLevel.Terse, after.SpeechVerbosity);
                }
            }
            finally
            {
                AudioOutputConfig.BetweenReadAndWriteForTests = null;
                write.Set();
                Radios.ScreenReaderOutput.CurrentVerbosity = wasLevel;
                MeterToneEngine.PeakWatcherEnabled = wasPeak;
            }
        });

    /// <summary>
    /// A door reads the meters before it waits its turn at the file, never while it has
    /// the file: the choice saved is the one made at the press.
    /// </summary>
    [Theory]
    [InlineData("Peak Watcher")]
    [InlineData("preset")]
    [InlineData("panel")]
    public void A_door_takes_its_choice_before_it_waits_for_the_file(string door)
        => WithDoors("radio open", startOn: false, (dir, live) =>
        {
            bool wasPeak = MeterToneEngine.PeakWatcherEnabled;
            using var asked = new System.Threading.ManualResetEventSlim();
            try
            {
                MeterToneEngine.PeakWatcherEnabled = false;
                MeterToneEngine.ApplyPreset("RX Monitor");
                object gate = typeof(AudioOutputConfig).GetField("SavedFileGate",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetValue(null)!;
                System.Threading.Tasks.Task save;
                lock (gate)
                {
                    save = System.Threading.Tasks.Task.Run(() => OnItsOwnThread(() =>
                    {
                        // The live settings are written just before the wait.
                        MetersPanel.AudioConfigSource = () => { asked.Set(); return live; };
                        if (door == "Peak Watcher") MetersPanel.PersistPeakWatcher();
                        else if (door == "preset") MetersPanel.PersistPreset();
                        else MetersPanel.PersistMeterChoices(MetersPanel.AudioConfigSource, dir, MetersPanel.PanelChoicesNow());
                    }));
                    Assert.True(asked.Wait(TimeSpan.FromSeconds(20)), "the save never started");
                    Assert.False(save.Wait(TimeSpan.FromMilliseconds(300)), "the save did not wait for the file");
                    MeterToneEngine.PeakWatcherEnabled = true;
                    MeterToneEngine.ApplyPreset("Full Monitor");
                }
                Assert.True(save.Wait(TimeSpan.FromSeconds(20)), "the save never finished");

                var after = AudioOutputConfig.Load(dir);
                if (door == "preset") Assert.Equal("RX Monitor", after.MeterPreset);
                else Assert.False(after.PeakWatcherEnabled, "the save read the meters while it had the file");
            }
            finally { MeterToneEngine.PeakWatcherEnabled = wasPeak; }
        });

    /// <summary>
    /// Every control in the panel that changes a meter, or one of the panel's
    /// own settings, saves. A handler added without the call is the defect
    /// this entry was filed for, one control at a time.
    /// </summary>
    [Theory]
    [InlineData("private void SourceCombo_SelectionChanged(")]
    [InlineData("private void VoiceCombo_SelectionChanged(")]
    [InlineData("private void ActivationCombo_SelectionChanged(")]
    [InlineData("private void PanSlider_ValueChanged(")]
    [InlineData("private void VolumeSlider_ValueChanged(")]
    [InlineData("private void PitchLowBox_LostFocus(")]
    [InlineData("private void PitchHighBox_LostFocus(")]
    [InlineData("private void SlotEnabledCheck_Changed(")]
    [InlineData("private void AddSlotButton_Click(")]
    [InlineData("private void DeleteSelectedSlot(")]
    [InlineData("private void SpeechIntervalBox_LostFocus(")]
    public void Each_change_handler_saves(string signature)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string body = MethodBody(PanelSource(), signature);
        Assert.Contains("PersistMeterChoices();", body);
    }

    // ── Peak Watcher's other two roads (#1534) ──────────────────────────

    private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance
        | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;

    /// <summary>
    /// The Audio menu's item and Home's box set Peak Watcher and saved
    /// nothing, so the next connect undid it. The real item and the real box,
    /// built with no window, against the hooks MainWindow sets: with a radio
    /// open into the live config, without one into the root file.
    /// </summary>
    [Theory]
    [InlineData("menu", true)]
    [InlineData("menu", false)]
    [InlineData("Home", true)]
    [InlineData("Home", false)]
    public void Peak_Watcher_set_from_the_menu_or_Home_is_there_after_a_reload(string road, bool radioOpen)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(Infrastructure.QuietRun.Silenced, Infrastructure.QuietRun.Describe());
        Assert.True(Infrastructure.TestSettingsRoot.Isolated, Infrastructure.TestSettingsRoot.Failure);
        string root = Radios.RadioConfig.AppDataRoot;
        bool was = MeterToneEngine.PeakWatcherEnabled;
        var source = MetersPanel.AudioConfigSource;
        try
        {
            var live = new AudioOutputConfig { PeakWatcherEnabled = true };
            live.Save(root);
            MeterToneEngine.PeakWatcherEnabled = true;
            MetersPanel.AudioConfigSource = () => radioOpen ? live : null;

            OnItsOwnThread(road == "menu" ? PressPeakWatcherItem : () => PressHomesBox("_peakWatcherCheck", false));

            Assert.False(MeterToneEngine.PeakWatcherEnabled);   // the press did reach the engine
            Assert.False(AudioOutputConfig.Load(root).PeakWatcherEnabled);
        }
        finally
        {
            MetersPanel.AudioConfigSource = source;
            MeterToneEngine.PeakWatcherEnabled = was;
            try { File.Delete(Path.Combine(root, "audioConfig.xml")); } catch (IOException) { }
        }
    }

    // ── The meter tones, the preset and the VOX send box (#1380) ────────

    /// <summary>
    /// Each door the operator has, in the three states it can be used in: before the
    /// saved settings have loaded, loaded with no radio (Settings' OK, or after a
    /// disconnect), and loaded with a radio open. The choice is in the file each time,
    /// and the operator's other settings are as they were. Before #1380 the last two
    /// states saved nothing for the tones and the preset, and the middle one nothing
    /// for the box.
    /// </summary>
    [Theory]
    [InlineData("tones key", "before load")]
    [InlineData("tones key", "no radio")]
    [InlineData("tones key", "radio open")]
    [InlineData("Home on", "before load")]
    [InlineData("Home on", "no radio")]
    [InlineData("Home on", "radio open")]
    [InlineData("Home off", "before load")]
    [InlineData("Home off", "no radio")]
    [InlineData("Home off", "radio open")]
    [InlineData("VOX send", "before load")]
    [InlineData("VOX send", "no radio")]
    [InlineData("VOX send", "radio open")]
    public void A_choice_made_at_each_door_is_in_the_file(string door, string state)
        => WithDoors(state, startOn: door == "Home off", (root, live) =>
        {
            switch (door)
            {
                case "tones key": MeterToneEngine.ToggleEnabled(); break;
                case "Home on": OnItsOwnThread(() => PressHomesBox("_meterToneCheck", true)); break;
                case "Home off": OnItsOwnThread(() => PressHomesBox("_meterToneCheck", false)); break;
                case "VOX send": VoxSendBoxControl.Set(true, announce: false); break;
            }
            var after = AudioOutputConfig.Load(root);
            if (door == "VOX send") Assert.True(after.VoxSendKeysRadio);
            else
            {
                Assert.Equal(door != "Home off", MeterToneEngine.Enabled);   // the press did reach the engine
                Assert.Equal(door != "Home off", after.MeterTonesEnabled);
            }
            Assert.Equal(27, after.CwSpeedWpm);
            Assert.Equal("Operator's SWR", Assert.Single(after.Meters).Name);
        });

    /// <summary>
    /// The preset key. Once the settings have loaded, the preset's name and its meters
    /// are saved together, because a connect uses the name only when no meters are
    /// saved. Before they have loaded the engine holds no meters, so the name alone is
    /// kept and the operator's meters stay.
    /// </summary>
    [Theory]
    [InlineData("before load")]
    [InlineData("no radio")]
    [InlineData("radio open")]
    public void A_preset_chosen_by_key_is_saved_with_the_meters_it_set(string state)
        => WithDoors(state, startOn: false, (root, live) =>
        {
            if (state != "before load")
                for (int i = 0; i < 4; i++) MeterToneEngine.Slots.Add(new MeterSlot());

            MeterToneEngine.CyclePreset();

            var after = AudioOutputConfig.Load(root);
            Assert.Equal(MeterToneEngine.CurrentPreset, after.MeterPreset);
            Assert.False(after.MeterTonesEnabled);
            Assert.Equal(27, after.CwSpeedWpm);
            if (state == "before load") Assert.Equal("Operator's SWR", Assert.Single(after.Meters).Name);
            else
            {
                var set = MeterToneEngine.ExportDefinitions();
                Assert.Equal(set.ConvertAll(d => (d.Name, d.Enabled, d.VoiceName)),
                    after.Meters.ConvertAll(d => (d.Name, d.Enabled, d.VoiceName)));
            }
        });

    /// <summary>
    /// The settings file could not be read as the radio connected, so the settings in
    /// use are the defaults, and it can be read again now. One choice is written into the
    /// file as that one choice: everything else in it is still the operator's, not the
    /// defaults.
    /// </summary>
    [Theory]
    [InlineData("tones key")]
    [InlineData("VOX send")]
    [InlineData("preset key")]
    public void A_choice_never_brings_the_defaults_of_an_unreadable_file_into_the_recovered_one(string door)
        => WithDoors("radio open", startOn: false, (root, live) =>
        {
            string path = Path.Combine(root, "audioConfig.xml");
            AudioOutputConfig inUse;
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                inUse = AudioOutputConfig.Load(root);
            Assert.NotEqual(27, inUse.CwSpeedWpm);   // the defaults
            Dialogs.AudioWorkshopDialog.AudioConfigSource = () => inUse;
            MetersPanel.AudioConfigSource = () => inUse;

            if (door == "tones key") MeterToneEngine.ToggleEnabled();
            else if (door == "VOX send") VoxSendBoxControl.Set(true, announce: false);
            else MeterToneEngine.CyclePreset();

            var after = AudioOutputConfig.Load(root);
            Assert.Equal(27, after.CwSpeedWpm);
            foreach (var config in new[] { after, inUse })   // in the file, and in use
            {
                if (door == "tones key") Assert.True(config.MeterTonesEnabled);
                else if (door == "VOX send") Assert.True(config.VoxSendKeysRadio);
                else Assert.Equal(MeterToneEngine.CurrentPreset, config.MeterPreset);
            }
            if (door != "preset key") Assert.Equal("Operator's SWR", Assert.Single(after.Meters).Name);
        });

    /// <summary>
    /// The Check Your Audio tool saves the settings object in use, whole, with a radio
    /// open or after a disconnect. A choice made in between is in that object too, so
    /// that save does not undo it.
    /// </summary>
    [Theory]
    [InlineData("no radio")]
    [InlineData("radio open")]
    public void A_later_save_of_the_held_settings_does_not_undo_the_choice(string state)
        => WithDoors(state, startOn: false, (root, live) =>
        {
            Dialogs.AudioWorkshopDialog.AudioConfigSource = () => live;   // the first connect set it
            MeterToneEngine.ToggleEnabled();
            VoxSendBoxControl.Set(true, announce: false);
            Assert.True(AudioOutputConfig.Load(root).MeterTonesEnabled);

            live.Save(root);
            var after = AudioOutputConfig.Load(root);
            Assert.True(after.MeterTonesEnabled);
            Assert.True(after.VoxSendKeysRadio);
        });

    /// <summary>
    /// A settings file that cannot be read, or cannot be written, is left exactly as it
    /// is: the choice stays in use, and the operator is told once, after the door's own
    /// words, that it was not saved. With no file, or a healthy one, it is saved and
    /// nothing is said. Before this a damaged file was replaced by the defaults with the
    /// one choice changed, and nobody was told anything.
    /// </summary>
    [Theory]
    [MemberData(nameof(DoorsStatesAndFiles))]
    public void A_choice_never_replaces_a_file_that_cannot_be_read(string door, string state, string file)
        => WithDoors(state, startOn: false, (root, live) =>
        {
            string path = Path.Combine(root, "audioConfig.xml");
            if (file == "damaged") File.WriteAllText(path, "not a settings file");
            if (file == "none") File.Delete(path);
            if (file == "read-only") File.SetAttributes(path, FileAttributes.ReadOnly);
            byte[]? before = file == "none" ? null : File.ReadAllBytes(path);
            bool refused = file is "damaged" or "held" or "read-only";
            var said = new System.Collections.Generic.List<string>();
            try
            {
                using (file == "held" ? new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null)
                    OnItsOwnThread(() => said = SaidWithAPump(() =>
                    {
                        if (door == "VOX send") VoxSendBoxControl.Set(true, announce: true);
                        else MeterToneEngine.ToggleEnabled();
                    }));
            }
            finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); }

            Assert.True(door == "VOX send" ? Radios.VoxSendBox.Ticked : MeterToneEngine.Enabled);   // in use either way
            if (state == "radio open") Assert.True(door == "VOX send" ? live.VoxSendKeysRadio : live.MeterTonesEnabled);
            string notSaved = Radios.Lexicon.Get("settings.audio.choice_not_saved");
            Assert.Equal(refused ? 1 : 0, said.Count(s => s == notSaved));
            if (refused)
            {
                Assert.Equal(before!, File.ReadAllBytes(path));
                Assert.Equal(notSaved, said[^1]);
                Assert.True(said.Count > 1, "the door's own words were not said first");
                return;
            }
            var after = AudioOutputConfig.Load(root);
            Assert.True(door == "VOX send" ? after.VoxSendKeysRadio : after.MeterTonesEnabled);
            if (file == "healthy") Assert.Equal(27, after.CwSpeedWpm);
        });

    public static System.Collections.Generic.IEnumerable<object[]> DoorsStatesAndFiles() =>
        from door in new[] { "tones key", "VOX send" }
        from state in new[] { "before load", "no radio", "radio open" }
        from file in new[] { "damaged", "held", "read-only", "none", "healthy" }
        select new object[] { door, state, file };

    /// <summary>
    /// The look comes before anything that writes. Loading can move a newer copy left by
    /// an old version over the file, and that is a replacement too.
    /// </summary>
    [Theory]
    [InlineData("before load")]
    [InlineData("no radio")]
    public void A_damaged_file_is_not_replaced_by_the_older_versions_copy_either(string state)
        => WithDoors(state, startOn: false, (root, live) =>
        {
            string path = Path.Combine(root, "audioConfig.xml");
            string older = Path.Combine(root, "Radios");
            bool made = !Directory.Exists(older);
            Directory.CreateDirectory(older);
            string copy = Path.Combine(older, "audioConfig.xml");
            Assert.False(File.Exists(copy));
            try
            {
                File.Copy(path, copy);
                File.WriteAllText(path, "not a settings file");
                File.SetLastWriteTimeUtc(copy, DateTime.UtcNow.AddMinutes(1));   // newer, so a load moves it forward

                MeterToneEngine.ToggleEnabled();

                Assert.Equal("not a settings file", File.ReadAllText(path));
            }
            finally
            {
                File.Delete(copy);
                if (made) Directory.Delete(older);
            }
        });

    /// <summary>What <paramref name="act"/> said, oldest first, with this thread's
    /// dispatcher pumped afterwards, as the program's is.</summary>
    private static System.Collections.Generic.List<string> SaidWithAPump(Action act)
    {
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        string marker = "marker " + Guid.NewGuid().ToString("N");
        Radios.ScreenReaderOutput.Speak(marker, Radios.VerbosityLevel.Critical, true);
        act();
        dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        return Radios.ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToList();
    }

    private void WithDoors(string state, bool startOn, Action<string, AudioOutputConfig> body)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(Infrastructure.QuietRun.Silenced, Infrastructure.QuietRun.Describe());
        Assert.True(Infrastructure.TestSettingsRoot.Isolated, Infrastructure.TestSettingsRoot.Failure);
        string root = Radios.RadioConfig.AppDataRoot;
        var source = MetersPanel.AudioConfigSource;
        var held = Dialogs.AudioWorkshopDialog.AudioConfigSource;
        bool wasOn = MeterToneEngine.Enabled, wasTicked = Radios.VoxSendBox.Ticked;
        string wasPreset = MeterToneEngine.CurrentPreset;
        var slots = MeterToneEngine.Slots.ToArray();
        try
        {
            var live = new AudioOutputConfig { MeterTonesEnabled = startOn, CwSpeedWpm = 27, MeterPreset = "Not a preset" };
            live.Meters.Add(new MeterDefinition { Name = "Operator's SWR", Enabled = true });
            live.Save(root);
            MeterToneEngine.Slots.Clear();
            MeterToneEngine.Enabled = startOn;
            Radios.VoxSendBox.Ticked = false;
            AudioOutputConfig.EngineHoldsSavedConfig = state != "before load";
            Dialogs.AudioWorkshopDialog.AudioConfigSource = state == "radio open" ? () => live : null;
            MetersPanel.AudioConfigSource = () => state == "radio open" ? live : null;

            body(root, live);
        }
        finally
        {
            MetersPanel.AudioConfigSource = source;
            Dialogs.AudioWorkshopDialog.AudioConfigSource = held;
            MeterToneEngine.Slots.Clear();
            MeterToneEngine.ApplyPreset(wasPreset);   // no slots: the name only
            MeterToneEngine.Slots.AddRange(slots);
            MeterToneEngine.Enabled = wasOn;
            Radios.VoxSendBox.Ticked = wasTicked;
            try { File.Delete(Path.Combine(root, "audioConfig.xml")); } catch (IOException) { }
        }
    }

    /// <summary>Fill in the collections a type's field initializers would have made.</summary>
    private static void MakeCollections(Type type, object target)
    {
        foreach (var f in type.GetFields(Any))
            if (f.FieldType.IsGenericType && f.FieldType.Namespace == "System.Collections.Generic"
                && !f.FieldType.IsInterface && f.GetValue(target) == null)
                f.SetValue(target, Activator.CreateInstance(f.FieldType));
    }

    private static void PressPeakWatcherItem()
    {
        var menu = (NativeMenuBar)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(NativeMenuBar));
        MakeCollections(typeof(NativeMenuBar), menu);
        // The menu speaks through its window's dispatcher, which nothing pumps here.
        object window = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        Set(typeof(System.Windows.Threading.DispatcherObject), window, "_dispatcher",
            System.Windows.Threading.Dispatcher.CurrentDispatcher);
        Set(typeof(NativeMenuBar), menu, "_window", window);
        typeof(NativeMenuBar).GetMethod("BuildMeterToneItems", Any)!.Invoke(menu, new object[] { IntPtr.Zero });
        var names = (System.Collections.Generic.Dictionary<int, string>)typeof(NativeMenuBar).GetField("_itemNames", Any)!.GetValue(menu)!;
        var handlers = (System.Collections.Generic.Dictionary<int, Action>)typeof(NativeMenuBar).GetField("_handlers", Any)!.GetValue(menu)!;
        handlers[System.Linq.Enumerable.Single(names, n => n.Value == "Peak Watcher").Key]();
    }

    private static void PressHomesBox(string field, bool to)
    {
        var panel = (ScreenFieldsPanel)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ScreenFieldsPanel));
        Set(typeof(System.Windows.Threading.DispatcherObject), panel, "_dispatcher",
            System.Windows.Threading.Dispatcher.CurrentDispatcher);
        MakeCollections(typeof(ScreenFieldsPanel), panel);
        Set(typeof(ScreenFieldsPanel), panel, "DspContent", new System.Windows.Controls.StackPanel());
        Set(typeof(ScreenFieldsPanel), panel, "DspExpander", new System.Windows.Controls.Expander());
        typeof(ScreenFieldsPanel).GetMethod("BuildDSPControls", Any)!.Invoke(panel, null);
        var box = (System.Windows.Controls.CheckBox)typeof(ScreenFieldsPanel).GetField(field, Any)!.GetValue(panel)!;
        Set(typeof(ScreenFieldsPanel), panel, "_polling", true);
        box.IsChecked = !to;                             // as the poll shows the engine's state
        Set(typeof(ScreenFieldsPanel), panel, "_polling", false);
        box.IsChecked = to;                              // the operator's press
    }

    private static void OnItsOwnThread(Action body)
    {
        Exception? failure = null;
        var thread = new System.Threading.Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The STA thread did not finish.");
        if (failure != null) throw new InvalidOperationException(failure.ToString(), failure);
    }

    private static void Set(Type type, object target, string name, object value)
    {
        var f = type.GetField(name, Any);
        Assert.True(f != null, type.Name + "." + name + " is missing");
        f!.SetValue(target, value);
    }

    [Fact]
    public void The_panels_own_three_switches_save_both_ways()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string body = MethodBody(PanelSource(), "private void WireGlobals(");
        Assert.Equal(6, Regex.Matches(body, @"PersistMeterChoices\(\);").Count);
    }

    [Fact]
    public void The_panel_save_leaves_the_meter_tones_switch_to_its_owners()
    {
        // Ctrl+M switches the tones on to open the panel; if the panel saved
        // that, every later launch would start with meter tones sounding.
        NoiseReductionPerChannelTests.AssertWindowless();
        string body = MethodBody(PanelSource(), "Action<AudioOutputConfig> PanelChoicesNow(");
        Assert.Contains("MeterToneEngine.ExportDefinitions();", body); // positive control
        Assert.DoesNotContain("MeterTonesEnabled", body);
    }

    [Fact]
    public void The_live_route_is_offered_only_while_a_radio_is_powered_on()
    {
        // CurrentAudioConfig outlives a disconnect; it is the live one only
        // while a radio is powered on.
        NoiseReductionPerChannelTests.AssertWindowless();
        string main = File.ReadAllText(Path.Combine(Repo(), "JJFlexWpf", "MainWindow.xaml.cs"));
        int at = main.IndexOf("Controls.MetersPanel.AudioConfigSource =", StringComparison.Ordinal);
        Assert.True(at >= 0, "MainWindow sets the meters panel's live source");
        int end = main.IndexOf(';', at);
        Assert.Contains("_radioPowerOn", main.Substring(at, end - at));
    }

    private static string PanelSource() =>
        File.ReadAllText(Path.Combine(Repo(), "JJFlexWpf", "Controls", "MetersPanel.xaml.cs"));

    private static string MethodBody(string source, string signature)
    {
        int at = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at >= 0, signature + " was not found");
        int open = source.IndexOf('{', at);
        int depth = 0;
        for (int i = open; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}' && --depth == 0) return source.Substring(open, i - open + 1);
        }
        throw new InvalidOperationException("unbalanced braces after " + signature);
    }

    private static string Repo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "JJFlexRadio.sln"))) d = d.Parent;
        Assert.NotNull(d);
        return d!.FullName;
    }
}
