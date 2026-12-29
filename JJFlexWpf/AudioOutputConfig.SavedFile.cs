using System;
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
        /// <param name="Damaged">It opened and is no settings file, rather than being locked.</param>
        /// <param name="OlderCopy">An older copy of the settings stands in, not the defaults.</param>
        private sealed record StandIn(string Path, bool Damaged, bool OlderCopy);

        /// <summary>Set when these settings are not the saved ones; null when they are, or when there were none.</summary>
        private StandIn? _standIn;

        /// <summary>The settings folder these settings were loaded for; null for settings nobody loaded.</summary>
        private string? _loadedFor;

        /// <summary>
        /// True when these settings were loaded while the settings file could not be
        /// opened, or was damaged and could not be replaced: they are the defaults, or
        /// an older copy, and not the operator's saved ones. Anything that copies single
        /// settings out of a loaded config into another one that it then saves asks this
        /// first. A damaged file that WAS kept and replaced at the load leaves ordinary
        /// settings (<see cref="TakePlaceOfDamagedFile"/>).
        /// </summary>
        public bool StandsInForSavedFile => _standIn != null;

        /// <summary>These settings came out of a file, so they are ones the operator saved.</summary>
        private bool _readFromFile;

        /// <summary>A save of these settings did not reach the file since this was last asked; see <see cref="TakeSaveRefused"/>.</summary>
        private bool _saveRefused;

        /// <summary>A damaged file was kept and replaced, and the operator has not been told; the value says an older copy stands in.</summary>
        private static bool? _damagedFileToTell;

        /// <summary>The settings folder whose locked file the live values were set without; see <see cref="PutBackLiveValuesOnceReadable"/>.</summary>
        private static volatile string? _liveValuesWithoutFileOf;

        /// <summary>
        /// Read the settings file at <paramref name="path"/> and say what it is. The
        /// config is null unless the file is <see cref="SavedFile.Readable"/>. It only
        /// looks: nothing that is in force changes, whoever asks.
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
                loaded._readFromFile = true;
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
            standsIn = new StandIn(path, found == SavedFile.Damaged, olderCopy != null);
            Trace.WriteLine("AudioOutputConfig: " + (standsIn.Damaged ? "a damaged" : "a locked") + " settings file in " + canonicalDir
                + "; " + (standsIn.OlderCopy ? "an older copy" : "the defaults") + " in use instead");
            return olderCopy ?? new AudioOutputConfig();
        }

        /// <summary>
        /// Put these settings, the defaults or an older copy, in the place of the damaged
        /// file they were loaded instead of, which is kept beside the new one. From here
        /// they are ordinary settings and every later load reads a good file. False when
        /// the damaged file could not be kept or replaced: it is then still there, and
        /// they stand in for it as for a locked one.
        /// </summary>
        /// <remarks>
        /// When only the legacy copy existed and is damaged, that file stays where it is,
        /// which is what keeps it, and the new file goes to the settings folder.
        /// </remarks>
        private bool TakePlaceOfDamagedFile(string canonicalDir, StandIn damaged)
        {
            string path = Path.Combine(canonicalDir, FileName);
            bool there = string.Equals(damaged.Path, path, StringComparison.OrdinalIgnoreCase);
            if (!WriteTo(canonicalDir, onlyOver: there ? SavedFile.Damaged : SavedFile.Missing)) return false;
            // One bad value damages a file whose favourites still read; the save kept them.
            if (NoiseFavouritesOnDisk(path) is var (favourites, _)) NoiseFavourites = favourites;
            _damagedFileToTell = damaged.OlderCopy;
            return true;
        }

        /// <summary>
        /// Whether these settings may be saved. Always, unless they stand in for a file
        /// that could not be read. Then the file is looked at again: one that reads now is
        /// the operator's, so these settings become its settings and nothing is written;
        /// one that is still locked, or still damaged, is left alone. Only when it is gone
        /// may they be saved.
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
                switch (LookAt(standIn.Path, out var saved))
                {
                    case SavedFile.Readable:
                        TakeAllFrom(saved!);
                        Trace.WriteLine("AudioOutputConfig: not saved; the settings file can be read again, and its settings were taken instead: " + standIn.Path);
                        return false;
                    case SavedFile.Missing:
                        return true;
                    default:
                        Trace.WriteLine("AudioOutputConfig: not saved; the settings file still cannot be read: " + standIn.Path);
                        return false;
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
            NoteAsSaved(root._loadedFor);
            Trace.WriteLine("AudioOutputConfig: the settings file can be read again, and its settings were taken");
            return false;
        }

        /// <summary>Every saved setting of <paramref name="saved"/>, except the shared favourites.</summary>
        private void TakeAllFrom(AudioOutputConfig saved)
        {
            foreach (var setting in SavedSettings) setting.SetValue(this, setting.GetValue(saved));
        }

        /// <summary>
        /// Copy the damaged file at <paramref name="path"/> to a name of its own beside it,
        /// and return that name. Throws when it cannot, and nothing is written over it then.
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
        /// Whether to tell the operator, at start, that the settings file was damaged and
        /// kept: false when the defaults took its place, true when an older copy did, null
        /// when there is nothing to tell. Told once, and set only where the damaged file
        /// was both kept and replaced; this reads no file. A file that was only locked, or
        /// could not be replaced, is never told of.
        /// </summary>
        internal static bool? TakeDamagedFileToTell()
        {
            lock (SavedFileGate)
            {
                bool? tell = _damagedFileToTell;
                _damagedFileToTell = null;
                return tell;
            }
        }

        /// <summary>
        /// Whether a save of these settings, by <see cref="Save"/> or
        /// <see cref="PersistUserScope"/>, did not reach the file since this was last
        /// asked. For Settings, whose saves happen behind <c>SettingsApplied</c>.
        /// </summary>
        internal bool TakeSaveRefused()
        {
            bool refused = _saveRefused;
            _saveRefused = false;
            return refused;
        }

        /// <summary>
        /// The tuning hash and the typing sound of the operator's root file, copied onto a
        /// radio's settings when Settings opens with one connected. Nothing is copied from
        /// settings that stand in for a file that could not be read.
        /// </summary>
        internal void TakeTypingChoicesFrom(AudioOutputConfig root)
        {
            if (root._standIn != null) return;
            if (!string.IsNullOrEmpty(root.TuningHash)) TuningHash = root.TuningHash;
            if (root.TypingSound != TypingSoundMode.Beep) TypingSound = root.TypingSound;
            NoteHeldBy(root);
        }

        /// <summary>
        /// The engines were just set from these settings (<see cref="Apply"/>). Settings
        /// standing in for a file that could not be read are not the saved ones, so nothing
        /// may take the engines' values for the operator's
        /// (<see cref="EngineHoldsSavedConfig"/>).
        /// </summary>
        internal void NoteEngineApplied()
        {
            EngineHoldsSavedConfig = _standIn == null;
            NoteLiveAsSaved(MetersPanelSettings, Controls.MetersPanel.PanelChoicesNow());
        }

        /// <summary>The live values were just set from these settings (<see cref="ApplyValuesEditedLive"/>).</summary>
        private void NoteLiveValuesApplied()
        {
            _liveValuesWithoutFileOf = _standIn != null ? _loadedFor : null;
            NoteLiveAsSaved(EditedLive, live => live.CaptureValuesEditedLive());
        }

        /// <summary>
        /// Settings shows a few values from the live ones and saves them back
        /// (<see cref="CaptureValuesEditedLive"/>). When those were set while the file
        /// could not be read they are defaults, so the first load that reads the file sets them again;
        /// otherwise Settings' OK would save the defaults over the operator's.
        /// </summary>
        private void PutBackLiveValuesOnceReadable()
        {
            if (_standIn == null && _loadedFor != null
                && string.Equals(_liveValuesWithoutFileOf, _loadedFor, StringComparison.OrdinalIgnoreCase)) ApplyValuesEditedLive();
        }
    }
}
