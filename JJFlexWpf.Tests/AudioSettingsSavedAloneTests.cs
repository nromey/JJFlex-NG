using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using JJFlexWpf.Controls;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// A save of the audio settings writes what was changed and nothing else (#1583), and a
/// change that could not be saved is said (#1599).
/// </summary>
/// <remarks>
/// "Another copy" is another copy of the program with the same settings folder: here, another
/// load of the file. Real files in a temporary folder; no window, no sound.
/// </remarks>
[Collection("Transmit conditioning statics")]
public sealed class AudioSettingsSavedAloneTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "jjflex-savedalone-" + Guid.NewGuid().ToString("N"));
    private readonly bool _engineHeld = AudioOutputConfig.EngineHoldsSavedConfig;
    private readonly int _volume = FlexBase.PcOutputVolumeDbSetting;
    private readonly MeterSlot[] _slots = MeterToneEngine.Slots.ToArray();
    private readonly TxNoiseSetup _transmit = TransmitNoiseConfig.CaptureLive();

    public AudioSettingsSavedAloneTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Directory.CreateDirectory(_dir);
        new AudioOutputConfig { PcOutputVolumeDb = 6, CwSpeedWpm = 23, CwSidetoneHz = 610 }.Save(_dir);
        AudioOutputConfig.Load(_dir);   // any one-time move of a first load is behind us
    }

    public void Dispose()
    {
        FlexBase.PcOutputVolumeDbSetting = _volume;
        MeterToneEngine.Slots.Clear();
        MeterToneEngine.Slots.AddRange(_slots);
        TxAudioConditioning.ApplySetup(_transmit);
        TransmitNoiseConfig.Restore(new AudioOutputConfig());
        new AudioOutputConfig().NoteEngineApplied();   // forgets the live values noted for this folder
        AudioOutputConfig.EngineHoldsSavedConfig = _engineHeld;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string Canonical => Path.Combine(_dir, "audioConfig.xml");
    private AudioOutputConfig OnDisk() => AudioOutputConfig.Load(_dir);

    /// <summary>Another copy saves a choice. What this program notes of its own live values is put aside
    /// meanwhile: another program's save does not reach it.</summary>
    private void AnotherCopy(Action<AudioOutputConfig> choose)
    {
        var field = typeof(AudioOutputConfig).GetField("_liveAsSaved", BindingFlags.Static | BindingFlags.NonPublic)!;
        object? ours = field.GetValue(null);
        field.SetValue(null, null);
        try
        {
            var other = OnDisk();
            choose(other);
            Assert.True(other.Save(_dir));
        }
        finally { field.SetValue(null, ours); }
    }

    private T WhileLocked<T>(Func<T> act)
    {
        using var held = new FileStream(Canonical, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        return act();
    }

    // ---- two copies of the program ----

    [Fact]
    public void A_save_of_one_choice_keeps_what_another_copy_saved_since()
    {
        var mine = OnDisk();
        AnotherCopy(c => c.CwSidetoneHz = 720);

        mine.CwSpeedWpm = 31;
        Assert.True(mine.Save(_dir));
        Assert.Equal((31, 720), (OnDisk().CwSpeedWpm, OnDisk().CwSidetoneHz));

        // And again: what this copy saved before is not saved again over a newer choice.
        AnotherCopy(c => c.CwSpeedWpm = 18);
        mine.BrailleEnabled = !mine.BrailleEnabled;
        Assert.True(mine.Save(_dir));
        Assert.Equal((18, 720, mine.BrailleEnabled), (OnDisk().CwSpeedWpm, OnDisk().CwSidetoneHz, OnDisk().BrailleEnabled));

        // The same choice made in both: the later one holds.
        mine.CwSidetoneHz = 500;
        Assert.True(mine.Save(_dir));
        Assert.Equal(500, OnDisk().CwSidetoneHz);
    }

    [Fact]
    public void Settings_OK_with_no_radio_writes_only_what_was_changed_there()
    {
        var settings = OnDisk();
        AnotherCopy(c => c.CwSidetoneHz = 720);

        settings.CwSpeedWpm = 31;
        Assert.True(AudioOutputConfig.PersistUserScope(settings, _dir));
        Assert.Equal((31, 720), (OnDisk().CwSpeedWpm, OnDisk().CwSidetoneHz));

        // Apply, then OK, with the other copy in between.
        AnotherCopy(c => c.CwSpeedWpm = 18);
        Assert.True(AudioOutputConfig.PersistUserScope(settings, _dir));
        Assert.Equal(18, OnDisk().CwSpeedWpm);
    }

    [Fact]
    public void A_live_volume_nobody_changed_here_does_not_go_back_over_another_copys()
    {
        var held = OnDisk();
        held.ApplyValuesEditedLive();
        AnotherCopy(c => c.PcOutputVolumeDb = 9);

        held.CwSpeedWpm = 31;
        held.CaptureValuesEditedLive();
        Assert.True(held.Save(_dir));
        Assert.Equal((31, 9), (OnDisk().CwSpeedWpm, OnDisk().PcOutputVolumeDb));

        FlexBase.PcOutputVolumeDbSetting = 3;   // changed here
        held.CaptureValuesEditedLive();
        Assert.True(held.Save(_dir));
        Assert.Equal(3, OnDisk().PcOutputVolumeDb);
    }

    /// <summary>Settings opens after the other copy's save, so it loads the newer volume, and then reads the
    /// live one back into it at OK.</summary>
    [Fact]
    public void Settings_opened_after_another_copys_save_does_not_put_the_live_volume_over_it()
    {
        OnDisk().ApplyValuesEditedLive();
        AnotherCopy(c => c.PcOutputVolumeDb = 9);

        var settings = OnDisk();
        settings.CwSpeedWpm = 31;
        settings.CaptureValuesEditedLive();
        Assert.Equal(6, settings.PcOutputVolumeDb);   // positive control: the live value is in use here
        Assert.True(AudioOutputConfig.PersistUserScope(settings, _dir));
        Assert.Equal((31, 9), (OnDisk().CwSpeedWpm, OnDisk().PcOutputVolumeDb));
    }

    [Fact]
    public void A_choice_saved_by_its_own_key_is_in_the_settings_in_use_and_is_not_written_again()
    {
        var held = OnDisk();
        Assert.True(AudioOutputConfig.UpdateSaved(_dir, c => c.CwSpeedWpm = 31, held));
        Assert.Equal((31, 31), (held.CwSpeedWpm, OnDisk().CwSpeedWpm));

        AnotherCopy(c => c.CwSpeedWpm = 18);
        held.CwSidetoneHz = 720;
        Assert.True(held.Save(_dir));
        Assert.Equal((18, 720), (OnDisk().CwSpeedWpm, OnDisk().CwSidetoneHz));

        // Refused, it stays in use, and the next save that lands carries it.
        Assert.False(WhileLocked(() => AudioOutputConfig.UpdateSaved(_dir, c => c.CwSpeedWpm = 27, held)));
        Assert.Equal(27, held.CwSpeedWpm);
        Assert.True(held.Save(_dir));
        Assert.Equal(27, OnDisk().CwSpeedWpm);
    }

    [Fact]
    public void The_meters_panel_writes_the_meter_that_was_changed_and_not_its_other_settings()
    {
        AnotherCopy(c => c.Meters = new() { new MeterDefinition { Name = "Mine", Enabled = true, Volume = 0.5f } });
        var held = OnDisk();
        MeterToneEngine.LoadDefinitions(held.Meters);
        held.NoteEngineApplied();
        Assert.True(AudioOutputConfig.EngineHoldsSavedConfig);
        int others = MeterToneEngine.SpeechIntervalSeconds == 9 ? 8 : 9;
        AnotherCopy(c => c.MeterSpeechIntervalSeconds = others);

        MeterToneEngine.Slots[0].Definition.Name = "Mine, renamed";
        Assert.True(MetersPanel.PersistMeterChoices(() => held, _dir, MetersPanel.PanelChoicesNow(), panel: true));
        Assert.Equal("Mine, renamed", Assert.Single(OnDisk().Meters).Name);
        Assert.Equal(others, OnDisk().MeterSpeechIntervalSeconds);

        // A second change, after the first was saved: still only what changed.
        AnotherCopy(c => c.Meters.Single().Name = "Theirs");
        Assert.True(MetersPanel.PersistMeterChoices(() => held, _dir, MetersPanel.PanelChoicesNow(), panel: true));
        Assert.Equal("Theirs", Assert.Single(OnDisk().Meters).Name);
    }

    // ---- the settings in use replaced, or set without the file ----

    [Fact]
    public void Settings_open_across_a_power_on_hands_over_only_what_was_changed_in_it()
    {
        var settings = OnDisk();                       // the window opens
        AnotherCopy(c => c.CwSidetoneHz = 720);
        var inUse = OnDisk();                          // the power-on loads newer ones
        settings.CwSpeedWpm = 31;

        inUse.TakeChangesOf(settings);
        Assert.Equal((31, 720), (inUse.CwSpeedWpm, inUse.CwSidetoneHz));
        Assert.True(AudioOutputConfig.PersistUserScope(settings, _dir));
        Assert.Equal((31, 720), (OnDisk().CwSpeedWpm, OnDisk().CwSidetoneHz));
    }

    /// <summary>Settings puts its choices in use and then saves them; the save can be refused.</summary>
    [Fact]
    public void A_choice_whose_save_was_refused_is_saved_by_the_next_one_that_lands()
    {
        var settings = OnDisk();
        settings.ApplyValuesEditedLive();
        FlexBase.PcOutputVolumeDbSetting = 12;
        settings.CaptureValuesEditedLive();
        settings.ApplyValuesEditedLive();
        Assert.False(WhileLocked(() => settings.Save(_dir)));

        settings.CaptureValuesEditedLive();
        Assert.True(settings.Save(_dir));
        Assert.Equal(12, OnDisk().PcOutputVolumeDb);
    }

    [Fact]
    public void A_receive_chain_set_without_the_file_is_never_saved_over_the_operators_own()
    {
        using (var theirs = new RxAudioPipeline { RnnEnabled = true })
            AnotherCopy(c => Assert.True(ReceiveDenoiseConfig.Map(c, theirs, save: true)));
        Assert.True(OnDisk().ReceiveNeural.Enabled);

        var standIn = WhileLocked(OnDisk);
        Assert.True(standIn.StandsInForSavedFile);
        using var chain = new RxAudioPipeline();
        ReceiveDenoiseConfig.Map(standIn, chain, save: false);     // the connect during the lock
        Assert.False(chain.RnnEnabled);

        var later = OnDisk();                                       // settings loaded once it reads again
        Assert.False(ReceiveDenoiseConfig.Map(later, chain, save: true));
        later.Save(_dir);
        Assert.True(OnDisk().ReceiveNeural.Enabled);

        ReceiveDenoiseConfig.Map(later, chain, save: false);        // set from the file: ordinary again
        chain.RnnEnabled = false;
        Assert.True(ReceiveDenoiseConfig.Map(later, chain, save: true));
        later.Save(_dir);
        Assert.False(OnDisk().ReceiveNeural.Enabled);
    }

    [Fact]
    public void A_transmit_chain_set_without_the_file_is_never_saved_over_the_operators_own()
    {
        var gate = TransmitNoiseConfig.CaptureLive();
        gate.Gate.RangeDb = gate.Gate.RangeDb == 17 ? 18 : 17;
        AnotherCopy(c => c.TransmitNoise = gate);

        TransmitNoiseConfig.Restore(WhileLocked(OnDisk));           // the start during the lock
        Assert.False(gate.SameContentAs(TransmitNoiseConfig.CaptureLive()));   // positive control
        Assert.False(TransmitNoiseConfig.Persist(OnDisk(), _dir));
        Assert.True(gate.SameContentAs(OnDisk().TransmitNoise));

        // Set from the file, a change is saved as usual.
        TransmitNoiseConfig.Restore(OnDisk());
        var changed = TransmitNoiseConfig.CaptureLive();
        changed.Gate.RangeDb = 21;
        TxAudioConditioning.ApplySetup(changed);
        Assert.True(TransmitNoiseConfig.Persist(OnDisk(), _dir));
        Assert.Equal(21, OnDisk().TransmitNoise!.Gate.RangeDb);
    }

    /// <summary>The move to a newer version's defaults is written with the first change, or it would run
    /// again at the next start, over that change.</summary>
    [Fact]
    public void A_choice_saved_into_an_older_versions_file_is_not_upgraded_away()
    {
        File.WriteAllText(Canonical, "<?xml version=\"1.0\" encoding=\"utf-8\"?><AudioOutputConfig><Countdown><Seconds>5</Seconds></Countdown></AudioOutputConfig>");
        var mine = OnDisk();
        Assert.Equal(CountdownSettings.DefaultSeconds, mine.Countdown.Seconds);

        mine.Countdown.Seconds = CountdownSettings.FormerDefaultSeconds;
        Assert.True(mine.Save(_dir));
        Assert.Equal(CountdownSettings.FormerDefaultSeconds, OnDisk().Countdown.Seconds);
    }

    // ---- a change that could not be saved is said (#1599) ----

    private static readonly string NotSaved = Lexicon.Get("settings.audio.choice_not_saved");

    /// <summary>How often the sentence was said by <paramref name="act"/>, run on a thread with a
    /// dispatcher, as the program's is, and pumped until well after the notice was due.</summary>
    private static int TimesSaid(Action act)
    {
        int said = 0;
        Exception? failure = null;
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                string marker = "marker " + Guid.NewGuid().ToString("N");
                ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
                act();
                var frame = new System.Windows.Threading.DispatcherFrame();
                var stop = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.ApplicationIdle, dispatcher)
                    { Interval = ChoiceNotSavedNotice.Settled + TimeSpan.FromMilliseconds(300) };
                stop.Tick += (_, _) => frame.Continue = false;
                stop.Start();
                System.Windows.Threading.Dispatcher.PushFrame(frame);
                stop.Stop();
                said = ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Count(m => m == NotSaved);
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The STA thread did not finish.");
        if (failure != null) throw new InvalidOperationException(failure.ToString(), failure);
        return said;
    }

    [Theory]
    [InlineData("refused at every step", 1)]
    [InlineData("the last step landed", 0)]
    [InlineData("all landed", 0)]
    public void A_held_key_says_once_that_its_last_value_was_not_saved(string steps, int times)
    {
        var notice = new ChoiceNotSavedNotice(TimeSpan.FromMilliseconds(100));
        Assert.Equal(times, TimesSaid(() =>
        {
            for (int step = 1; step <= 8; step++) notice.Note(saved: steps == "all landed" || steps == "the last step landed" && step == 8);
        }));
    }

    [Fact]
    public void A_meter_changed_while_the_settings_stand_in_is_said_once_and_an_unchanged_one_is_not()
    {
        AnotherCopy(c => c.Meters = new() { new MeterDefinition { Name = "Mine", Enabled = true } });
        var held = WhileLocked(OnDisk);
        MeterToneEngine.LoadDefinitions(new[] { new MeterDefinition { Name = "Default", Enabled = true } });
        held.NoteEngineApplied();
        void PanelSaves() => Assert.False(MetersPanel.PersistMeterChoices(() => held, _dir, MetersPanel.PanelChoicesNow(), panel: true));

        Assert.Equal(0, TimesSaid(PanelSaves));   // one of the panel's own switches, which saves alone
        Assert.Equal(1, TimesSaid(() =>
        {
            foreach (string name in new[] { "One", "Two", "Three" }) { MeterToneEngine.Slots[0].Definition.Name = name; PanelSaves(); }
        }));
        Assert.Equal(0, TimesSaid(PanelSaves));
        Assert.Equal("Mine", Assert.Single(OnDisk().Meters).Name);
    }

    /// <summary>
    /// No save of the audio settings drops its answer. Read from the built program: a call to one of the
    /// three saves whose result is thrown away on the spot.
    /// </summary>
    [Fact]
    public void Every_caller_of_a_save_looks_at_whether_it_landed()
    {
        // Each with its reason.
        var known = new Dictionary<string, string>
        {
            ["MainWindow.ApplySettingsChanges"] = "Settings' own save: what was refused is noted in the settings, and Settings' receipt says it",
            ["NativeMenuBar.ShowSettingsDialog"] = "Settings' own save, as above",
            ["MainWindow.PowerNowOn"] = "a Morse switch from an older version's file, copied at a connect; the operator changed nothing",
            ["AudioOutputConfig.SetNetworkIdentityExpanded"] = "whether a section of a tab was left open, which is not a setting anybody made",
            ["NoiseController.WriteProcessorHandoffSetting"] = "with no radio only; to be given the sentence once the noise work in flight has landed",
        };
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var saves = typeof(AudioOutputConfig).GetMethods(all)
            .Where(m => m.Name is "Save" or "UpdateSaved" or "PersistUserScope").Select(m => m.MetadataToken).ToHashSet();
        Assert.Equal(3, saves.Count);

        int kept = 0;
        var dropped = new List<string>();
        foreach (var type in typeof(AudioOutputConfig).Assembly.GetTypes())
            foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                byte[]? il = method.GetMethodBody()?.GetILAsByteArray();
                if (il == null) continue;
                for (int i = 0; i + 5 < il.Length; i++)
                {
                    if (il[i] is not (0x28 or 0x6F) || !saves.Contains(BitConverter.ToInt32(il, i + 1))) continue;   // call, callvirt
                    if (il[i + 5] != 0x26) { kept++; continue; }                                                     // pop
                    var outer = type;
                    while (outer.DeclaringType != null) outer = outer.DeclaringType;
                    dropped.Add(outer.Name + "." + System.Text.RegularExpressions.Regex.Replace(method.Name, "^<(.*?)>.*", "$1"));
                }
            }
        Assert.True(kept > 8, "Only " + kept + " calls were found, so this looked in the wrong place.");
        Assert.Equal(known.Keys.OrderBy(n => n), dropped.Distinct().OrderBy(n => n));
    }
}
