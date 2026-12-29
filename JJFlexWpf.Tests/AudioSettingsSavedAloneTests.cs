using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using JJFlexWpf.Controls;
using JJFlexWpf.Dialogs;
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
    private readonly bool _peakWatcher = MeterToneEngine.PeakWatcherEnabled;
    private readonly (VerbosityLevel Level, bool Callsign, bool Offer) _shown =
        (ScreenReaderOutput.CurrentVerbosity, FlexBase.CallsignCheckOn, StationSaveOffer.AccountValue);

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
        (ScreenReaderOutput.CurrentVerbosity, FlexBase.CallsignCheckOn, StationSaveOffer.AccountValue) = _shown;
        MeterToneEngine.PeakWatcherEnabled = _peakWatcher;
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

        // Saved, it is no change of the settings in use any more.
        AnotherCopy(c => c.CwSpeedWpm = 18);
        inUse.BrailleEnabled = !inUse.BrailleEnabled;
        Assert.True(inUse.Save(_dir));
        Assert.Equal((18, inUse.BrailleEnabled), (OnDisk().CwSpeedWpm, OnDisk().BrailleEnabled));
    }

    [Fact]
    public void A_choice_handed_over_whose_save_was_refused_is_saved_with_the_settings_in_use()
    {
        var settings = OnDisk();
        var inUse = OnDisk();
        settings.CwSpeedWpm = 31;
        inUse.TakeChangesOf(settings);
        Assert.False(WhileLocked(() => AudioOutputConfig.PersistUserScope(settings, _dir)));

        AnotherCopy(c => c.CwSidetoneHz = 720);
        Assert.True(inUse.Save(_dir));
        Assert.Equal((31, 720), (OnDisk().CwSpeedWpm, OnDisk().CwSidetoneHz));
    }

    /// <summary>What the settings in use changed for themselves is not settled by a window's save of something else.</summary>
    [Fact]
    public void A_windows_save_settles_only_what_it_wrote()
    {
        var settings = OnDisk();                             // still has the tone the other copy replaces
        AnotherCopy(c => c.CwSidetoneHz = 720);
        var inUse = OnDisk();
        inUse.CwSidetoneHz = settings.CwSidetoneHz;          // chosen in the settings in use, and not saved yet
        settings.CwSpeedWpm = 31;
        inUse.TakeChangesOf(settings);
        Assert.True(AudioOutputConfig.PersistUserScope(settings, _dir));

        Assert.True(inUse.Save(_dir));
        Assert.Equal((31, 610), (OnDisk().CwSpeedWpm, OnDisk().CwSidetoneHz));
    }

    // ---- what Settings shows, and keeps as it is live when nobody touched it ----

    private static (int, bool, bool) Shown(AudioOutputConfig c) => (c.SpeechVerbosity, c.RequireCallsignToTransmit, c.OfferStationSaveOnDisconnect);

    /// <summary>The file holds Terse, no check and no offer; this program has them in use; then the other copy
    /// saves the opposite of each.</summary>
    private void AnotherCopyChoosesTheOtherOfEach()
    {
        AnotherCopy(c => (c.SpeechVerbosity, c.RequireCallsignToTransmit, c.OfferStationSaveOnDisconnect) = (1, false, false));
        var start = OnDisk();
        (ScreenReaderOutput.CurrentVerbosity, FlexBase.CallsignCheckOn, StationSaveOffer.AccountValue) = (VerbosityLevel.Terse, false, false);
        start.NoteShownValuesApplied();
        AnotherCopy(c => (c.SpeechVerbosity, c.RequireCallsignToTransmit, c.OfferStationSaveOnDisconnect) = (2, true, true));
    }

    /// <summary>Settings' commit of the three: put in these settings, then in use, as its save does.</summary>
    private static void Commit(AudioOutputConfig settings, bool chosen, int level, bool check, bool offer)
    {
        SettingsDialog.PutVerbosity(settings, chosen, level, ScreenReaderOutput.CurrentVerbosity);
        SettingsDialog.PutCallsignCheck(settings, loaded: chosen != check, ticked: check, liveNow: FlexBase.CallsignCheckOn);
        SettingsDialog.PutStationSaveOffer(settings, shown: chosen != offer, ticked: offer);
        (ScreenReaderOutput.CurrentVerbosity, FlexBase.CallsignCheckOn, StationSaveOffer.AccountValue) =
            ((VerbosityLevel)settings.SpeechVerbosity, settings.RequireCallsignToTransmit, settings.OfferStationSaveOnDisconnect);
        settings.NoteShownValuesApplied();
    }

    private bool SaveIt(AudioOutputConfig settings, bool withARadio)
    {
        if (!withARadio) return AudioOutputConfig.PersistUserScope(settings, _dir);
        AudioOutputConfig.EngineHoldsSavedConfig = false;    // reads back the verbosity alone; the engine is not ours here
        settings.CaptureFromEngine();
        return settings.Save(_dir);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Settings_OK_leaves_the_verbosity_the_callsign_check_and_the_offer_nobody_touched(bool withARadio, bool openedBefore)
    {
        AudioOutputConfig? settings = null;
        if (openedBefore)
        {
            AnotherCopy(c => (c.SpeechVerbosity, c.RequireCallsignToTransmit, c.OfferStationSaveOnDisconnect) = (1, false, false));
            settings = OnDisk();
        }
        AnotherCopyChoosesTheOtherOfEach();
        settings ??= OnDisk();

        Commit(settings, chosen: false, level: 0, check: true, offer: true);
        Assert.Equal((1, false, false), Shown(settings));    // what is live stays live
        settings.CwSpeedWpm = 31;
        Assert.True(SaveIt(settings, withARadio));
        Assert.Equal((2, true, true), Shown(OnDisk()));
        Assert.Equal(31, OnDisk().CwSpeedWpm);
    }

    /// <summary>Also when the choice is what this program already used.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Settings_OK_writes_the_verbosity_the_callsign_check_and_the_offer_chosen_there(bool withARadio)
    {
        AnotherCopyChoosesTheOtherOfEach();
        var settings = OnDisk();
        Commit(settings, chosen: true, level: 1, check: false, offer: false);
        Assert.True(SaveIt(settings, withARadio));
        Assert.Equal((1, false, false), Shown(OnDisk()));

        // After an Apply that touched none of them, too.
        AnotherCopy(c => c.SpeechVerbosity = 2);
        Commit(settings, chosen: false, level: 0, check: true, offer: true);
        Assert.True(SaveIt(settings, withARadio));
        Assert.Equal(2, OnDisk().SpeechVerbosity);
        Commit(settings, chosen: true, level: 1, check: false, offer: false);
        Assert.True(SaveIt(settings, withARadio));
        Assert.Equal(1, OnDisk().SpeechVerbosity);
    }

    /// <summary>A level chosen with its key whose save was refused is live and not in the file. Settings' OK saves it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Settings_OK_saves_a_live_verbosity_whose_own_save_was_refused(bool withARadio)
    {
        AnotherCopyChoosesTheOtherOfEach();
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Critical;
        Assert.False(WhileLocked(() => AudioOutputConfig.UpdateSaved(_dir, c => c.SpeechVerbosity = 0)));

        var settings = OnDisk();
        Commit(settings, chosen: false, level: 2, check: true, offer: true);
        Assert.True(SaveIt(settings, withARadio));
        Assert.Equal((0, true, true), Shown(OnDisk()));
    }

    /// <summary>Settings has the meter peak watcher too, filled from the file: turned back to what is live, it is a choice.</summary>
    [Fact]
    public void Reading_back_the_live_volume_does_not_drop_a_meter_choice_made_in_Settings()
    {
        var start = OnDisk();
        MeterToneEngine.PeakWatcherEnabled = start.PeakWatcherEnabled;
        start.NoteEngineApplied();
        AnotherCopy(c => c.PeakWatcherEnabled = !start.PeakWatcherEnabled);

        var settings = OnDisk();
        settings.PeakWatcherEnabled = start.PeakWatcherEnabled;
        settings.CaptureValuesEditedLive();
        Assert.True(AudioOutputConfig.PersistUserScope(settings, _dir));
        Assert.Equal(start.PeakWatcherEnabled, OnDisk().PeakWatcherEnabled);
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
    /// The settings that stand in can be an older copy's, with other transmit choices than the operator's. A choice
    /// that makes the chain equal to those is still a change, and it is not saved.
    /// </summary>
    [Fact]
    public void A_transmit_choice_that_equals_the_stand_ins_is_refused_and_said()
    {
        TxNoiseSetup With(int range) { var s = TransmitNoiseConfig.CaptureLive(); s.Gate.RangeDb = range; return s; }
        TxNoiseSetup mine = With(17), older = With(18);
        AnotherCopy(c => c.TransmitNoise = mine);
        string olderFile = Path.Combine(_dir, "Radios", "audioConfig.xml");
        Directory.CreateDirectory(Path.GetDirectoryName(olderFile)!);
        File.WriteAllText(olderFile, File.ReadAllText(Canonical).Replace(">17<", ">18<"));
        File.SetLastWriteTimeUtc(olderFile, File.GetLastWriteTimeUtc(Canonical).AddDays(-1));

        TransmitNoiseConfig.Restore(OnDisk());                                    // an ordinary start
        var held = WhileLocked(OnDisk);
        Assert.True(held.StandsInForSavedFile && older.SameContentAs(held.TransmitNoise));   // positive control
        void PersistWhileLocked() => Assert.False(WhileLocked(() => TransmitNoiseConfig.Persist(null, _dir)));

        Assert.Equal(0, TimesSaid(PersistWhileLocked));                           // nothing was changed
        TxAudioConditioning.ApplySetup(older);
        Assert.Equal(1, TimesSaid(PersistWhileLocked));
        Assert.Equal(0, TimesSaid(() =>                                           // and changed back at once
        {
            PersistWhileLocked();
            TxAudioConditioning.ApplySetup(mine);
            PersistWhileLocked();
        }));
        Assert.True(mine.SameContentAs(OnDisk().TransmitNoise));
    }

    /// <summary>The save of the settings lands without the receive choice that may not go into them, and so does the
    /// next save of anything else. Neither is that choice's own.</summary>
    [Fact]
    public void A_refused_receive_choice_is_still_said_when_another_choice_is_saved_after_it()
    {
        using var chain = new RxAudioPipeline();
        ReceiveDenoiseConfig.Map(WhileLocked(OnDisk), chain, save: false);        // the connect during the lock
        var inUse = OnDisk();
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static object Bare(Type type) => System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);

        Assert.Equal(1, TimesSaid(() =>
        {
            var main = (MainWindow)Bare(typeof(MainWindow));
            var panel = Bare(typeof(ScreenFieldsPanel));
            typeof(ScreenFieldsPanel).GetField("_audioPipeline", any)!.SetValue(panel, chain);
            typeof(MainWindow).GetField("FieldsPanel", any)!.SetValue(main, panel);
            typeof(MainWindow).GetField("_audioChoiceNotSaved", any)!.SetValue(main, new ChoiceNotSavedNotice());
            main.OpenParms = new FlexBase.OpenParms { ConfigDirectory = _dir };
            main.CurrentAudioConfig = inUse;

            chain.RnnEnabled = true;
            main.PersistDspSettings();
            inUse.CwSpeedWpm = 31;
            typeof(MainWindow).GetMethod("SaveAudioChoices", any)!.Invoke(main, null);
        }));
        Assert.Equal((31, false), (OnDisk().CwSpeedWpm, OnDisk().ReceiveNeural.Enabled));
    }

    /// <summary>The processor choice of the Transmit menu, Home and the noise layer, made with no radio
    /// connected: it goes straight into the app-wide file.</summary>
    [Fact]
    public void A_processor_choice_made_with_no_radio_is_said_when_it_cannot_be_saved()
    {
        string root = RadioConfig.AppDataRoot, file = Path.Combine(root, "audioConfig.xml");
        bool inForce = AudioOutputConfig.RadioProcessorOffWithCompressorInForce;
        byte[]? before = File.Exists(file) ? File.ReadAllBytes(file) : null;
        try
        {
            Assert.True(new AudioOutputConfig { RadioProcessorOffWithCompressor = true, CwSpeedWpm = 23 }.Save(root));
            AudioOutputConfig.Load(root);
            var spoken = new NoiseFixture.Speaker();
            var noise = new NoiseController(new DenoiseEngineCatalog(), () => null, () => null, () => null, () => { },
                spoken, new NoiseFixture.Intents(), new NoiseFixture.Scheduler());

            Assert.Equal(1, TimesSaid(() =>
            {
                using var held = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                noise.SetProcessorHandoffSetting(false, "Transmit menu");
            }));
            Assert.Equal(Lexicon.Get("audio.processor_handoff.setting_off", VerbosityLevel.Chatty), spoken.Last);
            Assert.False(AudioOutputConfig.RadioProcessorOffWithCompressorInForce);   // still in use
            Assert.True(AudioOutputConfig.Load(root).RadioProcessorOffWithCompressor);

            Assert.Equal(0, TimesSaid(() => noise.SetProcessorHandoffSetting(false, "Transmit menu")));
            var saved = AudioOutputConfig.Load(root);
            Assert.Equal((false, 23), (saved.RadioProcessorOffWithCompressor, saved.CwSpeedWpm));
        }
        finally
        {
            if (before == null) File.Delete(file); else File.WriteAllBytes(file, before);
            AudioOutputConfig.RadioProcessorOffWithCompressorInForce = inForce;
        }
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
