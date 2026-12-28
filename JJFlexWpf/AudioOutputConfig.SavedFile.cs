using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Serialization;

namespace JJFlexWpf
{
    // What the settings file on disk is, and what settings loaded while it could not
    // be read may do (#1445).
    //
    // A file that opened and could not be understood is damaged: it is kept under
    // another name, and the settings in use are then saved in its place. A file that
    // could not be opened is only locked (another copy of the program, a backup, a
    // scanner): nothing is wrong with it, so nothing loaded in its place may ever be
    // written over it.
    public partial class AudioOutputConfig
    {
        /// <summary>What reading the settings file found.</summary>
        private enum SavedFile
        {
            Missing,
            Readable,
            /// <summary>It opened, and what it holds is not a settings file.</summary>
            Damaged,
            /// <summary>It is there and would not open, access denied included.</summary>
            Locked,
        }

        /// <summary>The file these settings stand in for, because it could not be read.</summary>
        /// <param name="Path">The file that could not be read.</param>
        /// <param name="Locked">It would not open, rather than being damaged.</param>
        /// <param name="OlderCopy">An older copy of the settings stands in, not the defaults.</param>
        private sealed record StandIn(string Path, bool Locked, bool OlderCopy);

        /// <summary>Set when these settings are not the saved ones; null when they are, or when there were none.</summary>
        private StandIn? _standIn;

        /// <summary>The settings folder these settings were loaded for; null for settings nobody loaded.</summary>
        private string? _loadedFor;

        /// <summary>
        /// True when these settings were loaded while the settings file could not be
        /// read: they are the defaults, or an older copy, and not the operator's saved
        /// ones. Anything that copies single settings out of a loaded config into
        /// another one that it then saves asks this first.
        /// </summary>
        public bool StandsInForSavedFile => _standIn != null;

        /// <summary>
        /// The settings folders whose damaged file this run has kept and replaced. The
        /// file there now came from settings like these, so they save as usual.
        /// </summary>
        private static readonly ConcurrentDictionary<string, bool> DamagedFileReplacedHere = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>A damaged file was replaced and the operator has not been told; the value says an older copy stands in.</summary>
        private static bool? _damagedFileToTell;

        /// <summary>The settings folder whose locked file the live values were set without; see <see cref="PutBackLiveValuesOnceReadable"/>.</summary>
        private static volatile string? _liveValuesWithoutFileOf;

        /// <summary>
        /// Read the settings file at <paramref name="path"/> and say what it is. The
        /// config is null unless the file is <see cref="SavedFile.Readable"/>.
        /// </summary>
        private static SavedFile LookAt(string path, out AudioOutputConfig? config)
        {
            config = null;
            byte[] bytes;
            try { bytes = File.ReadAllBytes(path); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return SavedFile.Missing; }
            catch (Exception ex)
            {
                Trace.WriteLine($"AudioOutputConfig: the settings file would not open: {path}: {ex.Message}");
                return SavedFile.Locked;
            }
            try
            {
                using var stream = new MemoryStream(bytes);
                var loaded = (AudioOutputConfig?)new XmlSerializer(typeof(AudioOutputConfig)).Deserialize(stream)
                             ?? throw new InvalidDataException("it holds no settings");
                // Meter migration happens HERE rather than at the end of Load, so that
                // the heal-forward path, which copies a legacy file to the canonical
                // location, writes the migrated shape rather than immortalising the
                // old one. Sprint 49 Track I: the live transmit choices' version 1
                // upgrade (S7, N1).
                loaded.TransmitNoise?.AfterLoad();
                MeterConfigMigration.Migrate(loaded);
                loaded.UpgradeCountdownDefaults();
                config = loaded;
                return SavedFile.Readable;
            }
            catch (Exception ex)
            {
                // Never handed back as defaults that look like real settings: the
                // caller decides what stands in, and remembers that it does.
                Trace.WriteLine($"AudioOutputConfig: the settings file is damaged: {path}: {ex.Message}");
                return SavedFile.Damaged;
            }
        }

        /// <summary>
        /// <see cref="LookAt"/> for a save. Reading a config puts one of its settings in
        /// force (<see cref="RadioProcessorOffWithCompressorInForce"/>); a save only looks,
        /// so what is in force stays, or the operator's new choice would be undone by the
        /// save that keeps it.
        /// </summary>
        private static SavedFile LookAtBeforeSaving(string path, out AudioOutputConfig? config)
        {
            bool inForce = RadioProcessorOffWithCompressorInForce;
            try { return LookAt(path, out config); }
            finally { RadioProcessorOffWithCompressorInForce = inForce; }
        }

        /// <summary>
        /// The settings in <paramref name="path"/>, or what stands in for them: the older
        /// copy at <paramref name="older"/> when there is one that reads, else the defaults.
        /// </summary>
        private static AudioOutputConfig ReadOrStandIn(string path, string canonicalDir, string? older, out StandIn? standsIn)
        {
            standsIn = null;
            var found = LookAt(path, out var config);
            if (found == SavedFile.Readable) return config!;
            if (found == SavedFile.Missing) return new AudioOutputConfig();   // gone since it was looked for: a first run
            AudioOutputConfig? olderCopy = null;
            if (older != null) LookAt(older, out olderCopy);
            standsIn = new StandIn(path, found == SavedFile.Locked, olderCopy != null);
            Trace.WriteLine("AudioOutputConfig: " + (standsIn.Locked ? "a locked" : "a damaged") + " settings file in " + canonicalDir
                + "; " + (standsIn.OlderCopy ? "an older copy" : "the defaults") + " in use instead");
            return olderCopy ?? new AudioOutputConfig();
        }

        /// <summary>
        /// Whether these settings may be saved. Always, unless they stand in for a file
        /// that could not be read. Then the file is looked at again: one that reads now is
        /// the operator's, so these settings become its settings and nothing is written;
        /// one that is still locked is left alone. One that is damaged, or gone, may be
        /// replaced (<see cref="WriteTo"/> keeps the damaged one).
        /// </summary>
        /// <remarks>
        /// <para>Settings that took the file's values this way still may not be saved for
        /// the rest of their life. The window that holds them, the audio engine and the
        /// noise chain were all set from the stand-in, and each writes its own values back
        /// into them before a save. The next ordinary load (Settings opening, a connect,
        /// any single choice saved on its own) reads the file and saves normally.</para>
        /// <para>The favourites are left alone: they have their own writer, which merges an
        /// edit onto the list on disk (<see cref="WriteNoiseFavourites"/>).</para>
        /// </remarks>
        private bool MaySave()
        {
            if (_standIn is not { } standIn) return true;
            lock (SavedFileGate)
            {
                if (!standIn.Locked && _loadedFor != null && DamagedFileReplacedHere.ContainsKey(_loadedFor)) return true;
                switch (LookAtBeforeSaving(standIn.Path, out var saved))
                {
                    case SavedFile.Readable:
                        TakeAllFrom(saved!);
                        Trace.WriteLine("AudioOutputConfig: not saved; the settings file can be read again, and its settings were taken instead: " + standIn.Path);
                        return false;
                    case SavedFile.Locked:
                        Trace.WriteLine("AudioOutputConfig: not saved; the settings file still cannot be opened: " + standIn.Path);
                        return false;
                    default:
                        return true;
                }
            }
        }

        /// <summary>
        /// Whether the operator's choices in <paramref name="root"/> may be copied over
        /// these. Not from settings that stand in for an unreadable file. And when only
        /// these stand in, and <paramref name="root"/> was read from the same file, these
        /// become the file's settings whole, as if they had been loaded now.
        /// </summary>
        private bool MayTakeChoicesFrom(AudioOutputConfig root)
        {
            if (root._standIn != null)
            {
                Trace.WriteLine("AudioOutputConfig: no choices taken from settings loaded while the settings file could not be read");
                return false;
            }
            if (_standIn == null || root._loadedFor == null
                || !string.Equals(_loadedFor, root._loadedFor, StringComparison.OrdinalIgnoreCase)) return true;
            TakeAllFrom(root);
            TakeNoiseFavourites(this, root);
            _standIn = null;
            Trace.WriteLine("AudioOutputConfig: the settings file can be read again, and its settings were taken");
            return false;
        }

        /// <summary>Every saved setting of <paramref name="saved"/>, except the shared favourites.</summary>
        private void TakeAllFrom(AudioOutputConfig saved)
        {
            foreach (var setting in typeof(AudioOutputConfig).GetProperties(BindingFlags.Instance | BindingFlags.Public)
                         .Where(p => p.GetMethod?.IsPublic == true && p.SetMethod?.IsPublic == true && p.Name != nameof(NoiseFavourites)))
                setting.SetValue(this, setting.GetValue(saved));
        }

        /// <summary>
        /// Copy the damaged file at <paramref name="path"/> to a name of its own beside it,
        /// and return that name. Throws when it cannot, and the save then does not happen.
        /// </summary>
        private static string KeepDamagedFile(string path)
        {
            string folder = Path.GetDirectoryName(path)!, name = Path.GetFileNameWithoutExtension(path), extension = Path.GetExtension(path);
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            for (int copy = 1; ; copy++)
            {
                string kept = Path.Combine(folder, name + ".damaged-" + stamp + (copy == 1 ? "" : "-" + copy.ToString(CultureInfo.InvariantCulture)) + extension);
                if (File.Exists(kept)) continue;
                File.Copy(path, kept, overwrite: false);
                Trace.WriteLine("AudioOutputConfig: the damaged settings file was kept as " + kept);
                return kept;
            }
        }

        /// <summary>
        /// These settings are the file now. When they stood in for a damaged one, the
        /// operator is owed one word of it, however many saves follow.
        /// </summary>
        private void NoteSaved(string canonicalDir, bool keptDamagedFile)
        {
            if (_standIn is not { } standIn) return;
            _standIn = null;
            if ((keptDamagedFile || !standIn.Locked) && DamagedFileReplacedHere.TryAdd(canonicalDir, true))
                _damagedFileToTell = standIn.OlderCopy;
        }

        /// <summary>
        /// Whether to tell the operator, at start, that the settings file was damaged and
        /// kept: false when the defaults are in use, true when an older copy is, null when
        /// there is nothing to tell. A damaged file still in its place is kept and replaced
        /// first, so the next start finds a good one and says nothing. A file that was only
        /// locked is never told of.
        /// </summary>
        internal static bool? TakeDamagedFileToTell(string? rootDir)
        {
            if (string.IsNullOrWhiteSpace(rootDir)) return null;
            lock (SavedFileGate)
            {
                var config = Load(rootDir!, out _);
                bool? found = config._standIn is { Locked: false } damaged ? damaged.OlderCopy : null;
                if (found != null) config.WriteTo(CanonicalDir(rootDir!));
                bool? tell = _damagedFileToTell ?? found;
                _damagedFileToTell = null;
                return tell;
            }
        }

        /// <summary>
        /// The engines were just set from these settings (<see cref="Apply"/>). Settings
        /// standing in for a file that was only locked are not the saved ones, so nothing
        /// may take the engines' values for the operator's
        /// (<see cref="EngineHoldsSavedConfig"/>).
        /// </summary>
        internal void NoteEngineApplied() => EngineHoldsSavedConfig = _standIn is not { Locked: true };

        /// <summary>The live values were just set from these settings (<see cref="ApplyValuesEditedLive"/>).</summary>
        private void NoteLiveValuesApplied() => _liveValuesWithoutFileOf = _standIn is { Locked: true } ? _loadedFor : null;

        /// <summary>
        /// Settings shows a few values from the live ones and saves them back
        /// (<see cref="CaptureValuesEditedLive"/>). When those were set while the file was
        /// locked they are defaults, so the first load that reads the file sets them again;
        /// otherwise Settings' OK would save the defaults over the operator's.
        /// </summary>
        private void PutBackLiveValuesOnceReadable()
        {
            if (_standIn == null && _loadedFor != null
                && string.Equals(_liveValuesWithoutFileOf, _loadedFor, StringComparison.OrdinalIgnoreCase)) ApplyValuesEditedLive();
        }
    }
}
