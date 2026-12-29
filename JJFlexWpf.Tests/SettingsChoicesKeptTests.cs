using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Serialization;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1339, batch 32: with no radio connected, Settings' OK saves only through
/// <see cref="AudioOutputConfig.PersistUserScope"/>, and 31 of the fields
/// Settings and its Audio Devices picker write reached neither that save nor
/// <see cref="AudioOutputConfig.TakeOperatorChoicesFrom"/>. Each was applied
/// live, put back by the first connect's reload, and gone at the next start,
/// though Settings said it saved. J7 sorted them all as the operator's or this
/// computer's; J1 and J2 ruled the two doubtful ones (the transmit sample rate
/// and the PC output volume) one setting for this computer.
/// </summary>
/// <remarks>
/// <para><b>The class, not the list.</b> The guard reads every field Settings'
/// partials assign on the audio config, and every field any dialog Settings
/// hands that config to assigns on it (the picker today), then runs each one
/// through the real save and reload with a value that differs from the file's.
/// A field that does not come back is named. A new Settings control that
/// forgets the save fails here, not in an operator's next start.</para>
/// <para><b>Windowless and silent.</b> MTA thread throughout; only config
/// objects, files in a temporary folder and the source text. Nothing here
/// calls <see cref="AudioOutputConfig.Apply"/>, which opens sound devices.</para>
/// </remarks>
public sealed class SettingsChoicesKeptTests
{
    // ---- The guard -----------------------------------------------------

    [Fact]
    public void Every_field_Settings_writes_is_kept_by_the_save_Settings_makes_with_no_radio()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var fields = FieldsSettingsWrites();
        var missing = MissingFromSave(fields, SettingsSave);
        Assert.True(missing.Count == 0,
            "Settings writes these into the audio config, and with no radio connected the save Settings' OK makes "
            + "(AudioOutputConfig.PersistUserScope) does not keep them, so each is lost at the first connect and the "
            + "next start: " + string.Join(", ", missing));
    }

    [Fact]
    public void The_guard_sees_the_picker_the_tuple_and_the_whole_commit()
    {
        // Positive controls for the scan, so it cannot go quietly blind: a
        // plain assignment, the alert buffer's tuple, the picker's sample
        // rate (a child dialog, how #1339's 31st field escaped the first
        // check) and the PC output volume captured back for #1369.
        NoiseReductionPerChannelTests.AssertWindowless();
        var fields = FieldsSettingsWrites();
        foreach (string anchor in new[]
                 {
                     "SpeechVerbosity", "BrailleCellCount", "AlertBufferMs", "AlertBufferCount",
                     "OpusTxSampleRate", "EarconDeviceNumber", "PcOutputVolumeDb", "Countdown",
                     "EarconLevelTrims", "RequireCallsignToTransmit",
                 })
            Assert.Contains(anchor, fields);
        // 51 in Settings' own partials at 4a4e10b2 (Codex's count), plus the
        // picker's sample rate and the PC output volume.
        Assert.True(fields.Count >= 53, "the scan found only " + fields.Count + " fields: " + string.Join(", ", fields));
    }

    [Fact]
    public void The_guard_names_a_field_a_save_drops()
    {
        // The guard's own detector, on saves this test owns so the verdict
        // does not depend on the production list (the guard above owns that):
        // a whole-object save keeps every field, and the same save with one
        // field put back must be named, alone.
        NoiseReductionPerChannelTests.AssertWindowless();
        var all = FieldsSettingsWrites();
        // The shared noise favourites have one writer (the words repair): a whole-object save never writes them,
        // and the guard names them when only a whole save is made. Every other field a whole save keeps.
        const string favourites = nameof(AudioOutputConfig.NoiseFavourites);
        Assert.Contains(favourites, all);
        Assert.Equal(new[] { favourites }, MissingFromSave(new[] { favourites }, (chosen, dir) => chosen.Save(dir)));
        var fields = all.Where(f => f != favourites).ToList();
        Assert.Empty(MissingFromSave(fields, (chosen, dir) => chosen.Save(dir)));
        var missing = MissingFromSave(fields, (chosen, dir) =>
        {
            int keep = chosen.BrailleCellCount;
            chosen.BrailleCellCount = new AudioOutputConfig().BrailleCellCount;
            chosen.Save(dir);
            chosen.BrailleCellCount = keep;
        });
        Assert.Equal(new[] { "BrailleCellCount" }, missing);
    }

    // ---- The first connect in the same session ----------------------------

    [Fact]
    public void At_connect_an_older_copy_does_not_undo_a_choice_Settings_made_with_no_radio()
    {
        // MainWindow.PowerNowOn loads the file and takes the root's choices
        // over it before Apply. The file is the root (CanonicalDir), so in
        // normal use the take is a no-op; this pins that an older copy, the
        // legacy case LoadCore allows, cannot win for any of them either.
        NoiseReductionPerChannelTests.AssertWindowless();
        var chosen = new AudioOutputConfig();
        var names = TheOperatorChoicesAddedForThe31();
        foreach (string name in names) SetSentinel(chosen, name);

        var older = new AudioOutputConfig { CwSpeedWpm = 31 };
        older.TakeOperatorChoicesFrom(chosen);

        var undone = names.Where(n => !SameValue(Prop(n).GetValue(chosen), Prop(n).GetValue(older))).ToList();
        Assert.True(undone.Count == 0, "the connect's take leaves these at the older copy: " + string.Join(", ", undone));
        Assert.Equal(31, older.CwSpeedWpm);   // control: a field outside the take is not taken
    }

    [Fact]
    public void Chosen_with_no_radio_then_a_restart_then_a_connect_comes_back_as_chosen()
    {
        // The whole journey on disk: Settings opened with no radio loads the
        // root, its OK saves through PersistUserScope, the next start and the
        // first connect both load the root again (the connect through the
        // Radios folder, which CanonicalDir folds onto the root).
        NoiseReductionPerChannelTests.AssertWindowless();
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "audioConfig.xml"),
                "<?xml version=\"1.0\" encoding=\"utf-8\"?><AudioOutputConfig><CwSpeedWpm>25</CwSpeedWpm></AudioOutputConfig>");
            var chosen = AudioOutputConfig.Load(dir);
            chosen.EarconsEnabled = false;
            chosen.BrailleEnabled = true;
            chosen.BrailleCellCount = 80;
            chosen.SpeakConnectionProgress = false;
            chosen.OpusTxSampleRate = 24000;
            chosen.PcOutputVolumeDb = 6;
            chosen.TuneDebounceMs = 450;
            chosen.RecordingPlaybackRadioLevel = "Lowered24";
            AudioOutputConfig.PersistUserScope(chosen, dir);

            var atConnect = AudioOutputConfig.Load(Path.Combine(dir, "Radios"));
            atConnect.TakeOperatorChoicesFrom(AudioOutputConfig.Load(dir));
            Assert.False(atConnect.EarconsEnabled);
            Assert.True(atConnect.BrailleEnabled);
            Assert.Equal(80, atConnect.BrailleCellCount);
            Assert.False(atConnect.SpeakConnectionProgress);
            Assert.Equal(24000, atConnect.OpusTxSampleRate);
            Assert.Equal(6, atConnect.PcOutputVolumeDb);
            Assert.Equal(450, atConnect.TuneDebounceMs);
            Assert.Equal("Lowered24", atConnect.RecordingPlaybackRadioLevel);
            Assert.Equal(25, atConnect.CwSpeedWpm);   // control: the rest of the file as it was
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    // ---- Repair 1: a setting shown from a static opens at the saved value ----

    [Fact]
    public void An_untouched_volume_rate_duck_and_trim_survive_a_no_radio_OK_after_launch()
    {
        // Codex's two blockers, and the duck and trims with them: Settings and
        // its picker show these from live statics, which held their start-up
        // defaults until the first connect, so an OK that touched nothing saved
        // 12 dB and 48 kHz (and no duck, no trims) over the operator's values.
        NoiseReductionPerChannelTests.AssertWindowless();
        var held = LiveStatics.Take();
        string dir = TempDir();
        try
        {
            SaveRoot(dir, c =>
            {
                c.PcOutputVolumeDb = 6;
                c.OpusTxSampleRate = 24000;
                c.RxDuckEnabled = true;
                c.RxDuckDepthDb = 9f;
                c.RxDuckTiming = "Lingering";
                c.EarconLevelTrims = new() { new() { Id = "TrimKept", Db = -4f } };
            });
            LiveStatics.FreshProcess();
            Launch(dir);

            NoRadioSettingsOk(dir, picker: true);

            var kept = AudioOutputConfig.Load(dir);
            Assert.Equal(6, kept.PcOutputVolumeDb);
            Assert.Equal(24000, kept.OpusTxSampleRate);
            Assert.True(kept.RxDuckEnabled);
            Assert.Equal(9f, kept.RxDuckDepthDb);
            Assert.Equal("Lingering", kept.RxDuckTiming);
            Assert.Equal("TrimKept", Assert.Single(kept.EarconLevelTrims).Id);
        }
        finally
        {
            LiveStatics.Restore(held);
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void A_deliberate_change_and_an_explicit_return_to_the_default_are_both_kept()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var held = LiveStatics.Take();
        string dir = TempDir();
        try
        {
            SaveRoot(dir, c => { c.PcOutputVolumeDb = 6; c.OpusTxSampleRate = 24000; c.RxDuckEnabled = true; });
            LiveStatics.FreshProcess();
            Launch(dir);

            // The slider moved to 9 (it sets the static live), the picker chose 16 kHz.
            Radios.FlexBase.PcOutputVolumeDbSetting = 9;
            NoRadioSettingsOk(dir, picker: true, pickerRate: 16000);
            var changed = AudioOutputConfig.Load(dir);
            Assert.Equal(9, changed.PcOutputVolumeDb);
            Assert.Equal(16000, changed.OpusTxSampleRate);

            // Back to the defaults on purpose: 12 dB, 48 kHz, the duck off.
            Radios.FlexBase.PcOutputVolumeDbSetting = Radios.FlexBase.PcOutputVolumeDbDefault;
            RxDuck.Enabled = false;
            NoRadioSettingsOk(dir, picker: true, pickerRate: (int)Radios.FlexBase.OpusTxSampleRateDefault);
            var defaults = AudioOutputConfig.Load(dir);
            Assert.Equal(Radios.FlexBase.PcOutputVolumeDbDefault, defaults.PcOutputVolumeDb);
            Assert.Equal((int)Radios.FlexBase.OpusTxSampleRateDefault, defaults.OpusTxSampleRate);
            Assert.False(defaults.RxDuckEnabled);
        }
        finally
        {
            LiveStatics.Restore(held);
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void A_saved_volume_survives_repeated_OKs_unchanged()
    {
        // Settings shows a saved 0-to-1 volume as a percentage and commits the
        // percentage over 100. A truncating cast read 0.53 as 52, so each OK,
        // now written to disk with no radio, walked the volume down a point.
        NoiseReductionPerChannelTests.AssertWindowless();
        string dir = TempDir();
        try
        {
            for (int pct = 0; pct <= 100; pct++)
            {
                SaveRoot(dir, c => { c.MasterVolume = pct / 100f; c.AlertVolume = pct / 100f; c.MeterMasterVolume = pct / 100f; });
                for (int ok = 0; ok < 3; ok++)
                {
                    var chosen = AudioOutputConfig.Load(dir);
                    // What the form shows, then what its commit writes back.
                    int master = AudioOutputConfig.PercentOf(chosen.MasterVolume);
                    int alert = AudioOutputConfig.PercentOf(chosen.AlertVolume);
                    int meter = AudioOutputConfig.PercentOf(chosen.MeterMasterVolume);
                    Assert.Equal(pct, master);
                    Assert.Equal(pct, alert);
                    Assert.Equal(pct, meter);
                    chosen.MasterVolume = master / 100f;
                    chosen.AlertVolume = alert / 100f;
                    chosen.MasterEarconVolume = alert;
                    chosen.MeterMasterVolume = meter / 100f;
                    AudioOutputConfig.PersistUserScope(chosen, dir);
                }
                var after = AudioOutputConfig.Load(dir);
                Assert.Equal(pct, AudioOutputConfig.PercentOf(after.MasterVolume));
                Assert.Equal(pct, AudioOutputConfig.PercentOf(after.AlertVolume));
                Assert.Equal(pct, after.MasterEarconVolume);
                Assert.Equal(pct, AudioOutputConfig.PercentOf(after.MeterMasterVolume));
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void Launch_applies_the_saved_live_values_and_Settings_captures_them_before_Apply()
    {
        // Wiring pins for the three callers the behavioural tests above stand
        // in for: MainWindow's constructor (a window), Settings' commit (a
        // window) and Apply() (opens sound devices). Comments stripped, so a
        // commented-out call does not read as present.
        NoiseReductionPerChannelTests.AssertWindowless();
        string repo = Repo();
        string main = StripLineComments(File.ReadAllText(Path.Combine(repo, "JJFlexWpf", "MainWindow.xaml.cs")));
        int load = main.IndexOf("var userConfig = AudioOutputConfig.Load(baseConfigDir);", StringComparison.Ordinal);
        int launch = main.IndexOf("userConfig.ApplyValuesEditedLive();", StringComparison.Ordinal);
        int catchAt = main.IndexOf("user-scope CW config load failed", StringComparison.Ordinal);
        Assert.True(load > 0 && launch > load && catchAt > launch,
            "MainWindow's constructor does not apply the saved live values from the root file at launch");
        int checkLive = main.IndexOf("Radios.FlexBase.CallsignCheckOn = userConfig.RequireCallsignToTransmit;", StringComparison.Ordinal);
        int noted = main.IndexOf("userConfig.NoteShownValuesApplied();", StringComparison.Ordinal);
        Assert.True(checkLive > load && noted > checkLive && catchAt > noted, "what Settings shows from the live values is not noted at launch, once they are set");

        string settings = StripLineComments(File.ReadAllText(Path.Combine(repo, "JJFlexWpf", "Dialogs", "SettingsDialog.xaml.cs")));
        int capture = settings.IndexOf("_audioConfig.CaptureValuesEditedLive();", StringComparison.Ordinal);
        int apply = settings.IndexOf("_audioConfig.Apply();", StringComparison.Ordinal);
        Assert.True(capture > 0, "the commit does not capture the live values back");
        Assert.True(apply > capture, "the capture must come before Apply(), or Apply() undoes the slider first");
        Assert.DoesNotContain("(int)(_audioConfig.", settings);

        string config = StripLineComments(File.ReadAllText(Path.Combine(repo, "JJFlexWpf", "AudioOutputConfig.cs")));
        int applyAt = config.IndexOf("public void Apply()", StringComparison.Ordinal);
        int next = config.IndexOf("internal void ApplyValuesEditedLive()", StringComparison.Ordinal);
        int call = config.IndexOf("ApplyValuesEditedLive();", applyAt, StringComparison.Ordinal);
        int checkSet = config.IndexOf("Radios.FlexBase.CallsignCheckOn = RequireCallsignToTransmit;", applyAt, StringComparison.Ordinal);
        int shown = config.IndexOf("NoteShownValuesApplied();", applyAt, StringComparison.Ordinal);
        Assert.True(checkSet > applyAt && shown > checkSet && shown < next, "Apply does not note what Settings shows from the live values, once they are set");
        Assert.True(applyAt > 0 && call > applyAt && call < next, "Apply() no longer applies the live values");
    }

    [Fact]
    public void Speak_connection_progress_is_made_live_by_Apply_so_Settings_OK_with_no_radio_governs_the_next_connect()
    {
        // The connect's progress speech runs before power-on, and before this
        // only MainWindow set the switch, from the live config that does not
        // exist before the first connect. Apply() runs at Settings' OK with a
        // radio or without, and at every power-on. A source pin, as for the
        // other Apply-made-live switches (FilterUnitsWithNoRadioTests,
        // CallsignCheckSettingTests): Apply() opens sound devices.
        NoiseReductionPerChannelTests.AssertWindowless();
        string config = StripLineComments(File.ReadAllText(Path.Combine(Repo(), "JJFlexWpf", "AudioOutputConfig.cs")));
        int apply = config.IndexOf("public void Apply()", StringComparison.Ordinal);
        int next = config.IndexOf("public static bool EngineHoldsSavedConfig", StringComparison.Ordinal);
        int live = config.IndexOf("Radios.ScreenReaderOutput.SpeakConnectionProgressEnabled = SpeakConnectionProgress;", StringComparison.Ordinal);
        Assert.True(apply > 0 && next > apply, "Apply() or the member after it moved; repoint this pin");
        Assert.True(live > apply && live < next, "Apply() does not make speak connection progress live");
    }

    // ---- Helpers --------------------------------------------------------

    private static void SaveRoot(string dir, Action<AudioOutputConfig> choose)
    {
        var c = new AudioOutputConfig();
        choose(c);
        c.Save(dir);
    }

    /// <summary>What MainWindow's constructor does with the root file (pinned above).</summary>
    private static void Launch(string dir) => AudioOutputConfig.Load(dir).ApplyValuesEditedLive();

    /// <summary>
    /// Settings with no radio: it opens on the root file; the Audio Devices
    /// picker, accepted, writes the rate it shows (selected from the static,
    /// <c>LoadTxRates</c>) or the one chosen; the commit captures the live
    /// values back and OK saves through PersistUserScope. Apply() is left out:
    /// it opens sound devices, and the statics it would set are the ones just
    /// captured.
    /// </summary>
    private static void NoRadioSettingsOk(string dir, bool picker, int? pickerRate = null)
    {
        var chosen = AudioOutputConfig.Load(dir);
        if (picker)
        {
            int shown = pickerRate ?? (int)Radios.FlexBase.OpusTxSampleRateSetting;
            if (chosen.OpusTxSampleRate != shown) chosen.OpusTxSampleRate = shown;
            Radios.FlexBase.OpusTxSampleRateSetting = (uint)shown;
        }
        chosen.CaptureValuesEditedLive();
        AudioOutputConfig.PersistUserScope(chosen, dir);
    }

    /// <summary>The statics these tests move, held and put back.</summary>
    private sealed record LiveStatics(int PcDb, uint Rate, bool Duck, float Depth, RxDuckTimingPreset Timing,
        List<KeyValuePair<string, float>> Trims)
    {
        public static LiveStatics Take() => new(Radios.FlexBase.PcOutputVolumeDbSetting,
            Radios.FlexBase.OpusTxSampleRateSetting, RxDuck.Enabled, RxDuck.DepthDb, RxDuck.Timing,
            EarconPlayer.GetAllLevelTrimsDb().ToList());

        /// <summary>The start-up defaults a fresh process holds before anything is applied.</summary>
        public static void FreshProcess()
        {
            Radios.FlexBase.PcOutputVolumeDbSetting = Radios.FlexBase.PcOutputVolumeDbDefault;
            Radios.FlexBase.OpusTxSampleRateSetting = Radios.FlexBase.OpusTxSampleRateDefault;
            RxDuck.Enabled = false;
            RxDuck.DepthDb = RxDuck.DefaultDepthDb;
            RxDuck.Timing = RxDuck.DefaultTiming;
            EarconPlayer.SetAllLevelTrimsDb(null);
        }

        public static void Restore(LiveStatics s)
        {
            Radios.FlexBase.PcOutputVolumeDbSetting = s.PcDb;
            Radios.FlexBase.OpusTxSampleRateSetting = s.Rate;
            RxDuck.Enabled = s.Duck;
            RxDuck.DepthDb = s.Depth;
            RxDuck.Timing = s.Timing;
            EarconPlayer.SetAllLevelTrimsDb(s.Trims);
        }
    }

    /// <summary>
    /// The fields batch 32 put on both roads: J7's 31 plus the PC output
    /// volume (#1369, J2).
    /// </summary>
    private static List<string> TheOperatorChoicesAddedForThe31() => new()
    {
        "AlertVolume", "MasterEarconVolume", "MasterVolume", "EarconDeviceNumber", "MeterDeviceNumber",
        "MeterMasterVolume", "MeterPreset", "MeterTonesEnabled", "MeterSpeechEnabled", "PeakWatcherEnabled",
        "MicVerdictOutput", "EarconsEnabled", "EarconConnectionEnabled", "EarconTransmitEnabled",
        "EarconDialogsEnabled", "EarconDialogTonesEnabled", "EarconTuningEnabled", "EarconCommandsEnabled",
        "EarconWarningsEnabled", "RecorderBeepsEnabled", "RecorderSpeechEnabled", "RecordingPlaybackRadioLevel",
        "BrailleEnabled", "BrailleCellCount", "ShowPanadapter", "AnnounceSwrAfterTune", "SpeakConnectionProgress",
        "TuneDebounceEnabled", "TuneDebounceMs", "VoxSendKeysRadio", "OpusTxSampleRate", "PcOutputVolumeDb",
    };

    /// <summary>
    /// What Settings' OK or Apply persists with no radio connected, as NativeMenuBar's SettingsApplied runs it:
    /// <see cref="AudioOutputConfig.PersistUserScope"/>, then the shared noise favourites through their one writer,
    /// only when Settings changed them since it opened (<see cref="AudioOutputConfig.CommitSettingsFavourites"/>;
    /// the words repair). Settings opened on the file as it stands, so that is the list it opened with.
    /// </summary>
    private static void SettingsSave(AudioOutputConfig chosen, string dir)
    {
        var atOpen = AudioOutputConfig.Load(dir).NoiseFavourites;
        AudioOutputConfig.PersistUserScope(chosen, dir);
        AudioOutputConfig.CommitSettingsFavourites(chosen, atOpen, dir);
    }

    /// <summary>
    /// Runs every named field through <paramref name="save"/> and a reload,
    /// one at a time, each with a value that differs from the file's, and
    /// returns the ones that do not come back.
    /// </summary>
    private static List<string> MissingFromSave(IEnumerable<string> fields, Action<AudioOutputConfig, string> save)
    {
        var missing = new List<string>();
        foreach (string name in fields)
        {
            string dir = TempDir();
            try
            {
                // Settings with no radio opens on the root file and commits
                // into that object; the save then reads the root again.
                new AudioOutputConfig().Save(dir);
                var chosen = AudioOutputConfig.Load(dir);
                object? before = Prop(name).GetValue(chosen);
                SetSentinel(chosen, name);
                Assert.False(SameValue(before, Prop(name).GetValue(chosen)), "no distinguishable value was set for " + name);
                save(chosen, dir);
                var reloaded = AudioOutputConfig.Load(dir);
                if (!SameValue(Prop(name).GetValue(chosen), Prop(name).GetValue(reloaded)))
                    missing.Add(name);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }
        return missing;
    }

    private static PropertyInfo Prop(string name)
    {
        var p = typeof(AudioOutputConfig).GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        Assert.True(p != null && p.CanRead && p.CanWrite,
            "the scan found Settings writing '" + name + "', which is not a read-write property of AudioOutputConfig");
        return p!;
    }

    /// <summary>A value for the field that differs from a fresh config's.</summary>
    private static void SetSentinel(AudioOutputConfig config, string name)
    {
        var p = Prop(name);
        object? fresh = p.GetValue(new AudioOutputConfig());
        object value = p.PropertyType switch
        {
            Type t when t == typeof(bool) => !(bool)fresh!,
            Type t when t == typeof(int) => (int)fresh! + 7,
            Type t when t == typeof(float) => (float)fresh! + 0.25f,
            Type t when t == typeof(double) => (double)fresh! + 0.25,
            Type t when t == typeof(string) => "kept-" + name,
            Type t when t.IsEnum => NextEnumValue(t, fresh!),
            Type t when t == typeof(Radios.CountdownSettings) =>
                new Radios.CountdownSettings { Seconds = Radios.CountdownSettings.DefaultSeconds + 3, PipHz = 800 },
            Type t when t == typeof(List<AudioOutputConfig.EarconLevelTrim>) =>
                new List<AudioOutputConfig.EarconLevelTrim> { new() { Id = "kept-" + name, Db = -3f } },
            // Sprint 49's noise favourites (Track E), met at the trial merge, 2026-12-12.
            Type t when t == typeof(List<JJFlexWpf.NoiseFavourite>) =>
                new List<JJFlexWpf.NoiseFavourite> { new() { EngineId = "kept-" + name, Name = "kept-" + name } },
            _ => throw new Xunit.Sdk.XunitException(
                "Settings writes '" + name + "' of type " + p.PropertyType.Name
                + ", and this guard has no test value for that type: add one to SetSentinel"),
        };
        p.SetValue(config, value);
    }

    private static object NextEnumValue(Type t, object current)
    {
        var values = Enum.GetValues(t).Cast<object>().ToList();
        return values[(values.IndexOf(current) + 1) % values.Count];
    }

    private static bool SameValue(object? a, object? b)
    {
        if (a is float fa && b is float fb) return Math.Abs(fa - fb) < 1e-4f;
        if (a is double da && b is double db) return Math.Abs(da - db) < 1e-9;
        if (a == null || b == null) return a == b;
        if (a.GetType().IsPrimitive || a is string || a.GetType().IsEnum) return a.Equals(b);
        return Xml(a) == Xml(b);
    }

    private static string Xml(object o)
    {
        var s = new XmlSerializer(o.GetType());
        using var w = new StringWriter();
        s.Serialize(w, o);
        return w.ToString();
    }

    /// <summary>
    /// Every field Settings' commit and the dialogs it hands its audio config to
    /// assign on that config, read from the source. A dialog is followed when a
    /// Settings file constructs it with the config among its arguments; inside
    /// it, whatever field or parameter is declared AudioOutputConfig is followed.
    /// </summary>
    private static SortedSet<string> FieldsSettingsWrites()
    {
        string repo = Repo();
        string wpf = Path.Combine(repo, "JJFlexWpf");
        var allSources = Directory.GetFiles(wpf, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                     && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .ToList();

        var settingsFiles = Directory.GetFiles(Path.Combine(wpf, "Dialogs"), "SettingsDialog*.cs").ToList();
        Assert.True(settingsFiles.Count >= 10, "Settings' partials were not found under JJFlexWpf\\Dialogs");

        var fields = new SortedSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<List<string>>();
        queue.Enqueue(settingsFiles);
        while (queue.Count > 0)
        {
            var group = queue.Dequeue();
            if (!group.Any(f => visited.Add(f))) continue;
            string text = string.Join("\n", group.Select(f => StripLineComments(File.ReadAllText(f))));

            var names = Regex.Matches(text, @"\bAudioOutputConfig\??\s+(\w+)\s*[;=,)]")
                .Select(m => m.Groups[1].Value).Distinct().ToList();
            foreach (string v in names)
            {
                string me = Regex.Escape(v);
                foreach (Match m in Regex.Matches(text, @"\b" + me + @"\??\.(\w+)(?:\??\.\w+)*\s*=(?![=>])"))
                    fields.Add(m.Groups[1].Value);
                foreach (Match t in Regex.Matches(text, @"\(([^()]*)\)\s*=(?![=>])"))
                    foreach (Match m in Regex.Matches(t.Groups[1].Value, @"\b" + me + @"\??\.(\w+)"))
                        fields.Add(m.Groups[1].Value);
                foreach (Match m in Regex.Matches(text, @"\b" + me + @"\??\.(\w+)\??\.(?:Add|AddRange|Clear|Insert|Remove\w*)\("))
                    fields.Add(m.Groups[1].Value);
                // A method of the config the commit calls on it (the live-value
                // capture today): its own assignments count as Settings' writes.
                foreach (Match m in Regex.Matches(text, @"\b" + me + @"\??\.(\w+)\s*\("))
                    foreach (string f in ConfigMethodWrites(m.Groups[1].Value))
                        fields.Add(f);

                foreach (Match c in Regex.Matches(text, @"\bnew\s+(\w+)\s*\(([^;{}]*?)\b" + me + @"\b"))
                {
                    string type = c.Groups[1].Value;
                    var defining = allSources.Where(f =>
                        Regex.IsMatch(File.ReadAllText(f), @"\bclass\s+" + Regex.Escape(type) + @"\b")).ToList();
                    if (defining.Count > 0) queue.Enqueue(defining);
                }
            }
        }
        return fields;
    }

    /// <summary>
    /// The public read-write properties an AudioOutputConfig instance method
    /// assigns on its own object, read from its body; none for anything else.
    /// </summary>
    private static IEnumerable<string> ConfigMethodWrites(string method)
    {
        string src = StripLineComments(File.ReadAllText(Path.Combine(Repo(), "JJFlexWpf", "AudioOutputConfig.cs")));
        var sig = Regex.Match(src, @"\b(?:public|internal|private)\s+void\s+" + Regex.Escape(method) + @"\s*\(");
        if (!sig.Success) yield break;
        int open = src.IndexOf('{', sig.Index);
        int depth = 0, end = open;
        for (; end < src.Length; end++)
        {
            if (src[end] == '{') depth++;
            else if (src[end] == '}' && --depth == 0) break;
        }
        string body = src.Substring(open, end - open);
        var props = typeof(AudioOutputConfig).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite).Select(p => p.Name).ToHashSet();
        foreach (Match m in Regex.Matches(body, @"(?m)^\s*(?:this\.)?(\w+)\s*=(?![=>])"))
            if (props.Contains(m.Groups[1].Value)) yield return m.Groups[1].Value;
        foreach (Match t in Regex.Matches(body, @"\(([^()]*)\)\s*=(?![=>])"))
            foreach (Match m in Regex.Matches(t.Groups[1].Value, @"(?:^|[\s,(])(?:this\.)?(\w+)\s*(?=,|$)"))
                if (props.Contains(m.Groups[1].Value)) yield return m.Groups[1].Value;
    }

    private static string StripLineComments(string source) =>
        Regex.Replace(source, @"(?m)^\s*//.*$|(?<=;)\s*//.*$", "");

    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jjflex-settingskept-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string Repo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "JJFlexRadio.sln"))) d = d.Parent;
        Assert.NotNull(d);
        return d!.FullName;
    }
}
