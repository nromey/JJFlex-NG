using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using System.Xml.Serialization;

namespace JJFlexWpf
{
    // What changed in these settings since the file last held them (#1583).
    //
    // Every save used to write everything the settings object held, so a save of one
    // choice also put back whatever another copy of the program, or another road in
    // this one, had written into the file since the object was loaded. A save now
    // writes only what differs from what the object was loaded with, into the file as
    // it stands at that moment. One setting is one element of the file: two copies that
    // each change a different meter still write the whole meter list.
    public partial class AudioOutputConfig
    {
        /// <summary>What a settings folder's file held, setting by setting, as written there.</summary>
        private sealed record AsSaved(string Folder, Dictionary<string, string> Settings)
        {
            public bool IsFor(string? folder) => string.Equals(Folder, folder, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// These settings as the file held them when they were loaded or last saved; null for
        /// settings nobody loaded or saved, which are then saved whole.
        /// </summary>
        private AsSaved? _asSaved;

        /// <summary>
        /// The settings that are changed live and read back into a config at a save, as the file held
        /// them when they were last put in use or saved. Only those of the three lists below. A live value
        /// that still reads the same is not a choice anybody made since. Under <see cref="SavedFileGate"/>.
        /// </summary>
        private static AsSaved? _liveAsSaved;

        /// <summary>What <see cref="CaptureValuesEditedLive"/> reads back.</summary>
        private static readonly string[] EditedLive =
            { nameof(RxDuckEnabled), nameof(RxDuckDepthDb), nameof(RxDuckTiming), nameof(EarconLevelTrims), nameof(PcOutputVolumeDb) };

        /// <summary>
        /// What Settings shows and, where the operator did not touch it, keeps as it is live: another road
        /// of this program can have changed it while Settings was open.
        /// </summary>
        private static readonly string[] ShownLive =
            { nameof(SpeechVerbosity), nameof(RequireCallsignToTransmit), nameof(OfferStationSaveOnDisconnect) };

        /// <summary>What the meters panel saves together (<see cref="Controls.MetersPanel.PanelChoicesNow"/>).</summary>
        private static readonly string[] MetersPanelSettings =
            { nameof(AutoEnableOnTune), nameof(MeterSpeechTimerActive), nameof(MeterSpeechIntervalSeconds), nameof(PeakWatcherEnabled),
              nameof(Meters), nameof(MeterConfigVersion) };

        private static XDocument Written(AudioOutputConfig config)
        {
            var doc = new XDocument();
            using (var writer = doc.CreateWriter()) new XmlSerializer(typeof(AudioOutputConfig)).Serialize(writer, config);
            return doc;
        }

        private static Dictionary<string, string> SettingsIn(XDocument doc) =>
            doc.Root!.Elements().ToDictionary(e => e.Name.LocalName, e => e.ToString(SaveOptions.DisableFormatting));

        private static string? In(Dictionary<string, string> settings, string name) => settings.GetValueOrDefault(name);

        /// <summary>These settings are what <paramref name="folder"/>'s file holds now.</summary>
        private void NoteAsSaved(string folder) => _asSaved = new AsSaved(folder, SettingsIn(Written(this)));

        /// <summary>
        /// The settings that were changed here since <paramref name="folder"/>'s file held them, or null
        /// when that is not known and all of them count.
        /// </summary>
        private HashSet<string>? ChangesSince(string folder)
        {
            if (_asSaved is not { } was || !was.IsFor(folder)) return null;
            var now = SettingsIn(Written(this));
            return now.Keys.Union(was.Settings.Keys).Where(name => In(now, name) != In(was.Settings, name)).ToHashSet();
        }

        /// <summary>
        /// A save of these settings writes only <paramref name="asked"/>: anything else that differs from the
        /// file here is an older value nobody asked to have back. Null asks for all of them.
        /// </summary>
        private void SaveOnly(HashSet<string>? asked)
        {
            if (asked == null || _asSaved is not { } was) return;
            var now = SettingsIn(Written(this));
            foreach (string name in now.Keys.Union(was.Settings.Keys).Where(name => !asked.Contains(name)).ToList())
                Set(was.Settings, name, In(now, name));
        }

        private static void Set(Dictionary<string, string> settings, string name, string? value)
        {
            if (value == null) settings.Remove(name);
            else settings[name] = value;
        }

        /// <summary><paramref name="onDisk"/> with <paramref name="changed"/> as <paramref name="mine"/> has them.</summary>
        private static XDocument WithChanges(XDocument onDisk, XDocument mine, IEnumerable<string> changed)
        {
            foreach (string name in changed)
            {
                var from = mine.Root!.Element(name);
                var to = onDisk.Root!.Element(name);
                if (from == null) to?.Remove();
                else if (to == null) onDisk.Root!.Add(new XElement(from));
                else to.ReplaceWith(new XElement(from));
            }
            return onDisk;
        }

        /// <summary>
        /// Where these settings hold what <paramref name="other"/> knows to be in the same file, that is no
        /// change to save: it was just copied from there, or just written there.
        /// </summary>
        /// <param name="only">The settings to look at; null for all.</param>
        private void NoteHeldBy(AudioOutputConfig other, HashSet<string>? only = null)
        {
            if (_asSaved is not { } mine || other._asSaved is not { } theirs || !mine.IsFor(theirs.Folder)) return;
            var now = SettingsIn(Written(this));
            foreach (string name in now.Keys.Union(mine.Settings.Keys).Where(n => only?.Contains(n) != false).ToList())
                if (In(now, name) == In(theirs.Settings, name)) Set(mine.Settings, name, In(now, name));
        }

        /// <summary>
        /// Take what was changed in <paramref name="committed"/> since the file held it, and nothing else. For
        /// Settings' OK when a power-on replaced the settings in use while the window was open: the window still
        /// has the older ones.
        /// </summary>
        internal void TakeChangesOf(AudioOutputConfig committed)
        {
            committed._handedTo = this;
            var changed = committed._asSaved is { } was ? committed.ChangesSince(was.Folder) : null;
            foreach (var setting in SavedSettings.Where(p => changed == null || changed.Contains(p.Name)))
                setting.SetValue(this, setting.GetValue(committed));
        }

        /// <summary>The settings in use that took this window's changes (<see cref="TakeChangesOf"/>). They stay
        /// unsaved there until this window's own save has landed.</summary>
        private AudioOutputConfig? _handedTo;

        /// <summary>Every saved setting, except the shared favourites, which have their own writer.</summary>
        private static IEnumerable<PropertyInfo> SavedSettings =>
            typeof(AudioOutputConfig).GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(p => p.GetMethod?.IsPublic == true && p.SetMethod?.IsPublic == true && p.Name != nameof(NoiseFavourites));

        /// <summary>
        /// The live values of <paramref name="names"/> were just set from these settings: read back by
        /// <paramref name="read"/>, they are what the file holds. Not the ones changed here and still to be
        /// saved: Settings applies before it saves, and that save can be refused.
        /// </summary>
        private void NoteLiveAsSaved(string[] names, Action<AudioOutputConfig> read)
        {
            var live = new AudioOutputConfig();
            read(live);
            var values = SettingsIn(Written(live));
            lock (SavedFileGate)
            {
                if (_asSaved is not { } was) { _liveAsSaved = null; return; }
                var changed = ChangesSince(was.Folder)!;
                if (_liveAsSaved?.IsFor(was.Folder) != true) _liveAsSaved = new AsSaved(was.Folder, new());
                foreach (string name in names) Set(_liveAsSaved!.Settings, name, changed.Contains(name) ? null : In(values, name));
            }
        }

        /// <summary>
        /// A live value just read into these settings that nobody has changed since it was put in use is no
        /// change to save, whatever the file holds by now: another copy of the program may have written it.
        /// </summary>
        private void LeaveUnchangedLiveValues(params string[] names)
        {
            lock (SavedFileGate)
            {
                if (_asSaved is not { } was || _liveAsSaved is not { } live || !live.IsFor(was.Folder)) return;
                var now = SettingsIn(Written(this));
                foreach (string name in names)
                    if (In(live.Settings, name) is { } value && In(now, name) == value) was.Settings[name] = value;
            }
        }

        /// <summary>The live values of <see cref="ShownLive"/> are the ones of these settings: at the start of the
        /// program and at each <see cref="Apply"/>.</summary>
        internal void NoteShownValuesApplied() => NoteLiveAsSaved(ShownLive, live =>
        {
            live.SpeechVerbosity = (int)Radios.ScreenReaderOutput.CurrentVerbosity;
            live.RequireCallsignToTransmit = Radios.FlexBase.CallsignCheckOn;
            live.OfferStationSaveOnDisconnect = Radios.StationSaveOffer.AccountValue;
        });

        /// <summary>
        /// Settings' commit has set <paramref name="name"/> here, one of <see cref="ShownLive"/>. Chosen there, it
        /// is saved, also when this program already used that value: the file can hold another. Not touched there,
        /// it is the live value, and a change only if it was changed since it was put in use or saved.
        /// </summary>
        internal void NoteCommitted(string name, bool chosen)
        {
            if (chosen) _asSaved?.Settings.Remove(name);
            else LeaveUnchangedLiveValues(name);
        }

        /// <summary>
        /// Which of the meters panel's settings, as <paramref name="choose"/> sets them, were changed since they
        /// were put in use or last saved; null when that is not known.
        /// </summary>
        private static HashSet<string>? MetersPanelChanges(string folder, Action<AudioOutputConfig> choose)
        {
            if (_liveAsSaved is not { } live || !live.IsFor(folder)) return null;
            var panel = new AudioOutputConfig();
            choose(panel);
            var now = SettingsIn(Written(panel));
            return MetersPanelSettings.Where(name => In(live.Settings, name) != In(now, name)).ToHashSet();
        }

        /// <summary>
        /// With settings in use that stand in for a file that could not be read: a meter was changed since the
        /// last time this was asked. The panel cannot save it then.
        /// </summary>
        internal static bool MetersChangedWithoutTheFile(AudioOutputConfig? live, Action<AudioOutputConfig> choose)
        {
            if (live is not { StandsInForSavedFile: true, _loadedFor: { } folder }) return false;
            lock (SavedFileGate)
            {
                if (MetersPanelChanges(folder, choose)?.Contains(nameof(Meters)) != true) return false;
                var panel = new AudioOutputConfig();
                choose(panel);
                Set(_liveAsSaved!.Settings, nameof(Meters), In(SettingsIn(Written(panel)), nameof(Meters)));
                return true;
            }
        }

        /// <summary>The file now holds these settings, and <paramref name="written"/> (null: all) were written into it.</summary>
        private void NoteWritten(string folder, XDocument mine, IEnumerable<string>? written)
        {
            var now = SettingsIn(mine);
            _asSaved = new AsSaved(folder, now);
            if (_liveAsSaved is not { } live || !live.IsFor(folder)) return;
            foreach (string name in (written ?? now.Keys).Where(n => EditedLive.Contains(n) || MetersPanelSettings.Contains(n) || ShownLive.Contains(n)))
                Set(live.Settings, name, In(now, name));
        }
    }
}
