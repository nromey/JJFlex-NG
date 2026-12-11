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
        var missing = MissingFromSave(fields, AudioOutputConfig.PersistUserScope);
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
        var fields = FieldsSettingsWrites();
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

    // ---- #1369 and speak connection progress (source pins) ---------------

    [Fact]
    public void Settings_captures_the_live_PC_output_volume_before_Apply_puts_the_old_one_back()
    {
        // #1369. The slider applies only live (FlexBase.PcOutputVolumeDbSetting),
        // and Apply() sets that static from the config, so the commit must
        // copy the live value into the config first. A source pin: the commit
        // needs a built dialog, which a windowless test cannot have.
        NoiseReductionPerChannelTests.AssertWindowless();
        string settings = StripLineComments(File.ReadAllText(Path.Combine(Repo(), "JJFlexWpf", "Dialogs", "SettingsDialog.xaml.cs")));
        int capture = settings.IndexOf("_audioConfig.PcOutputVolumeDb = FlexBase.PcOutputVolumeDbSetting;", StringComparison.Ordinal);
        int apply = settings.IndexOf("_audioConfig.Apply();", StringComparison.Ordinal);
        Assert.True(capture > 0, "the commit does not capture the live PC output volume");
        Assert.True(apply > capture, "the capture must come before Apply(), or Apply() undoes the slider first");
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
