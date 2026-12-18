using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Radios.Fixer.Evidence
{
    /// <summary>One setting the fingerprint can read: a stable key, the name
    /// an operator knows it by, and a guarded read of its current value as
    /// display text. Empty means "cannot be read right now" — an honest state
    /// the staleness check names rather than treating as a change.</summary>
    public sealed class FixerSettingProbe
    {
        public string Key { get; }
        public string Name { get; }
        private readonly Func<string> _read;
        private readonly Func<string, Func<string, string>, string> _say;

        /// <param name="key">The stable key.</param>
        /// <param name="name">The name an operator knows the setting by.</param>
        /// <param name="read">The guarded read of the value that is stored and COMPARED.</param>
        /// <param name="say">Optional (junk box batch 34 lane B, repair round 9): the
        /// words for a value where they differ from it, given the value and a lookup
        /// of the other settings read beside it by key. An Aurora's power is stored
        /// as its setting, so records compare as they always did, and said as the
        /// watts it gives on the band of the frequency beside it. Absent: the value
        /// is its own words.</param>
        public FixerSettingProbe(string key, string name, Func<string> read,
                                 Func<string, Func<string, string>, string> say = null)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("a probe needs a key", nameof(key));
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("a probe needs the operator's name for the setting", nameof(name));
            Key = key;
            Name = name;
            _read = read ?? throw new ArgumentNullException(nameof(read));
            _say = say;
        }

        /// <summary>The words for <paramref name="value"/>, with <paramref name="sibling"/>
        /// giving the value of another setting by key (empty when it has none). The value
        /// itself when this probe has no words of its own, when the value is empty, or
        /// when the words cannot be worked out. Never throws.</summary>
        public string Say(string value, Func<string, string> sibling)
        {
            if (_say == null || string.IsNullOrEmpty(value)) return value ?? "";
            try
            {
                string said = _say(value, sibling ?? (_ => ""));
                return string.IsNullOrEmpty(said) ? value : said;
            }
            catch { return value; }
        }

        /// <summary>The current value, or empty when it cannot be read. Never
        /// throws — an unreadable setting is a fact to record, not a failure
        /// to propagate into a diagnostic.</summary>
        public string Read()
        {
            try { return (_read() ?? "").Trim(); }
            catch { return ""; }
        }
    }

    /// <summary>
    /// The declared settings dependencies of one stage set: which settings
    /// each stage depends on, and how to read them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A declared list per stage, deliberately NOT snapshot-everything</b>
    /// (#252's design note). Snapshotting everything makes every stage stale
    /// on every unrelated change and trains the operator to ignore the
    /// warning — which costs more than the warning is worth. When membership
    /// is in doubt, leave the setting out: a missed dependency understates
    /// staleness once; a spurious one cries wolf forever.
    /// </para>
    /// <para>
    /// The natural long-term home for the declarations is on
    /// <c>FixerStage</c> itself, beside the stage's other data. That file is
    /// being restructured by another track this sprint, so the declarations
    /// live here, keyed by stage id, and the move is reported rather than
    /// made.
    /// </para>
    /// </remarks>
    public sealed class FixerSettingProbeSet
    {
        private readonly Dictionary<string, FixerSettingProbe> _probes;
        private readonly Dictionary<string, IReadOnlyList<string>> _declaredByStage;

        public FixerSettingProbeSet(IEnumerable<FixerSettingProbe> probes,
                                    IReadOnlyDictionary<string, IReadOnlyList<string>> declaredByStage)
        {
            if (probes == null) throw new ArgumentNullException(nameof(probes));
            if (declaredByStage == null) throw new ArgumentNullException(nameof(declaredByStage));

            _probes = new Dictionary<string, FixerSettingProbe>(StringComparer.OrdinalIgnoreCase);
            foreach (FixerSettingProbe p in probes)
            {
                if (_probes.ContainsKey(p.Key))
                    throw new ArgumentException("duplicate probe key: " + p.Key, nameof(probes));
                _probes[p.Key] = p;
            }

            _declaredByStage = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, IReadOnlyList<string>> kv in declaredByStage)
            {
                // A declared dependency nobody can read is a wiring bug, and it
                // must fail at construction — in the host's hands — rather than
                // silently producing fingerprints with holes in them.
                foreach (string key in kv.Value)
                    if (!_probes.ContainsKey(key))
                        throw new ArgumentException("stage '" + kv.Key + "' declares '" + key
                            + "' but no probe reads it", nameof(declaredByStage));
                _declaredByStage[kv.Key] = kv.Value;
            }
        }

        /// <summary>The keys a stage declared, or empty for a stage that
        /// declared nothing (which is a valid declaration: it means no setting
        /// change can stale it).</summary>
        public IReadOnlyList<string> DeclaredFor(string stageId)
            => _declaredByStage.TryGetValue(stageId ?? "", out IReadOnlyList<string> keys)
               ? keys : Array.Empty<string>();

        /// <summary>Read the declared settings for a stage, now. Called the
        /// moment a stage result is recorded, so the values are the ones the
        /// stage actually ran under.</summary>
        public IReadOnlyList<RecordedSetting> CaptureFor(string stageId)
        {
            var captured = new List<RecordedSetting>();
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in DeclaredFor(stageId))
            {
                FixerSettingProbe probe = _probes[key];
                string value = probe.Read();
                values[probe.Key] = value;
                captured.Add(new RecordedSetting
                {
                    Key = probe.Key,
                    Name = probe.Name,
                    Value = value,
                });
            }
            // The words beside a value that is not its own words (an Aurora's power),
            // said on the other settings captured WITH it, so a record's words agree
            // with its own frequency (repair round 9).
            foreach (RecordedSetting r in captured)
                r.Said = WordsBeside(_probes[r.Key], r.Value, values);
            return captured;
        }

        /// <summary>The words for a value <paramref name="key"/> stored, worked out the way
        /// a fresh capture would, from the other values stored beside it
        /// (<paramref name="storedSibling"/>): how a record written before the words were
        /// stored is said (repair round 9). The value itself for a key no probe reads.</summary>
        public string SayStored(string key, string value, Func<string, string> storedSibling)
        {
            if (!_probes.TryGetValue(key ?? "", out FixerSettingProbe probe)) return value ?? "";
            return probe.Say(value, storedSibling);
        }

        /// <summary>The words for <paramref name="value"/> where they differ from it, else
        /// empty; a sibling not in <paramref name="values"/> is read now.</summary>
        private string WordsBeside(FixerSettingProbe probe, string value, IDictionary<string, string> values)
        {
            string said = probe.Say(value, k =>
            {
                if (values.TryGetValue(k ?? "", out string v)) return v;
                if (!_probes.TryGetValue(k ?? "", out FixerSettingProbe other)) return "";
                string read = other.Read();
                values[other.Key] = read;
                return read;
            });
            return string.Equals(said, value, StringComparison.Ordinal) ? "" : said;
        }

        /// <summary>The current value of one setting, by key, or null for a
        /// key no probe reads.</summary>
        public RecordedSetting ReadCurrent(string key)
        {
            if (!_probes.TryGetValue(key ?? "", out FixerSettingProbe probe)) return null;
            string value = probe.Read();
            return new RecordedSetting
            {
                Key = probe.Key, Name = probe.Name, Value = value,
                Said = WordsBeside(probe, value, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)),
            };
        }
    }

    /// <summary>
    /// What the host supplies for the transmit fingerprint: one guarded read
    /// per radio-side value, plus the same audio reader the audio-setup stage
    /// uses. Null (the delegate or its answer) means "cannot be read", which
    /// the staleness check names honestly.
    /// </summary>
    /// <remarks>
    /// A delegate bag, exactly like <c>TransmitStageSet.Hosts</c>, and for the
    /// same structural reason: nothing in Radios.Fixer may mention the radio
    /// type in any signature — the transmit boundary is enforced by
    /// reflection over this namespace (<c>FixerFrameworkTests</c>), not by
    /// discipline. The host holds the radio; this side holds the keys, the
    /// names and the formatting, so two surfaces can never phrase one setting
    /// two ways.
    /// </remarks>
    public sealed class TransmitSettingReaders
    {
        public Func<AudioSetupFacts> AudioSetup;
        public Func<bool?> PcAudioOn;
        public Func<bool?> MicProfileEmpty;
        /// <summary>The tune power SETTING, 0 to 100 (watts only on a 100 W radio).</summary>
        public Func<int?> TunePowerWatts;
        /// <summary>The RF power SETTING, 0 to 100 (watts only on a 100 W radio).</summary>
        public Func<int?> RfPowerWatts;
        /// <summary>What a power setting is in watts at a frequency, in a mode, on this
        /// radio, so the two settings above are said as the watts they give on the band
        /// and in the mode they are used in (repair rounds 8 to 10; the radio's
        /// <c>PowerWordsScaleAt</c>: an Aurora in AM is said as a percent). Absent is the
        /// 100 W scale, as before round 8; a read that fails or answers null (no radio)
        /// means not known, and the setting is then said as a percent, never guessed.</summary>
        public Func<ulong?, string, PowerWordsScale?> PowerWordsAt;
        public Func<string> TxAntennaName;
        public Func<ulong?> TxFrequencyHz;
        /// <summary>The TRANSMIT slice's mode (repair round 11, repair 1: never the rig's
        /// <c>Mode</c>, which unkeyed is the receive mode).</summary>
        public Func<string> ModeName;
        /// <summary>Where the transmit slice transmits, for the power words only: the
        /// placement the live words are said at (the radio's <c>TransmitPlaceForWords</c>,
        /// XIT and an FM offset applied), or null when its band is not known. Never
        /// stored or compared; the stored frequency stays the dial (repair round 11,
        /// repair 1). Absent: the words take the stored frequency's band, as before.</summary>
        public Func<ulong?> TxPlacementHzForWords;
        public Func<int?> MicGain;
    }

    /// <summary>
    /// The transmit stage set's declared dependencies and the probes that read
    /// them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Membership rationale, stage by stage (under-declared on purpose — see
    /// <see cref="FixerSettingProbeSet"/>):
    /// </para>
    /// <para>
    /// Stage 0 (audio-setup) largely IS the settings: the input device and
    /// host API it read, plus the PC-audio switch and the microphone profile
    /// state its findings turn on. Stage 1 (microphone-check) measures
    /// through the configured input device on its host API and nothing else.
    /// Stage 2 (transmitter-check) keys a tune carrier: tune power, the
    /// transmit antenna, frequency and mode are what the reading was taken
    /// under. Stages 3 and 4 transmit audio: antenna, frequency, mode, RF
    /// power and microphone gain shape what the SC_MIC meter and the power
    /// readings mean; stage 4 adds the input device and host API because the
    /// microphone is back in the path — that one difference is the point of
    /// the pair.
    /// </para>
    /// </remarks>
    public static class TransmitSettingProbes
    {
        public const string InputDevice = "input-device";
        public const string HostApi = "host-api";
        public const string PcAudio = "pc-audio";
        public const string MicProfile = "mic-profile";
        public const string TunePower = "tune-power";
        public const string RfPower = "rf-power";
        public const string TxAntenna = "tx-antenna";
        public const string Frequency = "frequency";
        public const string Mode = "mode";
        public const string MicGain = "mic-gain";
        /// <summary>Repair round 11, repair 1: where the transmit slice transmits, read
        /// beside the power settings so their words are said at the live words'
        /// placement. Declared by NO stage, so it is never stored, compared or shown; a
        /// record (which never holds it) is said from its own stored frequency.</summary>
        public const string PlacementForWords = "transmit-placement-for-words";

        /// <summary>What <see cref="PlacementForWords"/> reads when the host can say
        /// there is no band to say the power on: any text that is not a frequency, so
        /// the words fall to a percent on an Aurora, as the live words do.</summary>
        private const string PlacementNotKnown = "not known";

        /// <summary>
        /// Build the transmit set's probe set around the host's readers.
        /// <paramref name="readers"/> may be null or sparse — every missing or
        /// failing read is an unreadable value, never a throw. The AudioSetup
        /// reader should be the same one the audio-setup stage uses, so the
        /// fingerprint and the stage cannot disagree about what the
        /// configuration says.
        /// </summary>
        public static FixerSettingProbeSet Build(TransmitSettingReaders readers)
        {
            readers = readers ?? new TransmitSettingReaders();

            // The unit word is TxPowerPhrasing's, not this file's (#444). What is
            // STORED, and compared, is the setting as every record has stored it
            // ("20 watts"), so a record from before the words learned the radio's
            // scale compares equal to a fresh one (repair round 9: round 8 stored the
            // converted watts, and an Aurora's older runs all read as stale).
            string Watts(Func<int?> read)
            {
                int? v = SafeRead(read);
                return v == null ? "" : ChainChecks.TxPowerPhrasing.Setting(v.Value);
            }

            // What is SAID for that value: the setting as the watts it gives on the band
            // of the frequency recorded beside it (rounds 8 and 9), or as a percent on
            // an Aurora where that band is not known. The setting is read back from the
            // stored text, so a record written before round 9 is said the same way.
            // Repair round 11, repair 1: a fresh read says the words at the transmit
            // slice's own placement (read now, beside the setting); a stored record
            // holds no placement, so it is said at its own stored frequency.
            string SayWatts(string value, Func<string, string> sibling)
            {
                if (!TryReadSetting(value, out int setting)) return value;
                string placed = sibling(PlacementForWords) ?? "";
                ulong? hz = placed.Length > 0 ? ParseMHz(placed) : ParseMHz(sibling(Frequency));
                return ChainChecks.TxPowerPhrasing.Setting(setting, WordsAt(hz, sibling(Mode)));
            }

            PowerWordsScale WordsAt(ulong? hz, string mode)
            {
                if (readers.PowerWordsAt == null) return PowerWordsScale.Standard;
                try { return readers.PowerWordsAt(hz, mode) ?? PowerWordsScale.Unknown("no radio to read the power scale from"); }
                catch { return PowerWordsScale.NotReadable; }
            }

            string OnOff(Func<bool?> read)
            {
                bool? v = SafeRead(read);
                return v == null ? "" : v.Value ? "on" : "off";
            }

            AudioSetupFacts Audio()
            {
                try { return readers.AudioSetup?.Invoke(); } catch { return null; }
            }

            var probes = new[]
            {
                new FixerSettingProbe(InputDevice, "Input device", () =>
                {
                    AudioSetupFacts a = Audio();
                    if (a == null) return "";
                    return a.ConfiguredInputDevice.Length > 0
                        ? a.ConfiguredInputDevice : a.OpenInputDevice;
                }),
                new FixerSettingProbe(HostApi, "Audio host API", () =>
                {
                    AudioSetupFacts a = Audio();
                    if (a == null) return "";
                    return a.ConfiguredHostApi.Length > 0
                        ? a.ConfiguredHostApi : a.OpenHostApi;
                }),
                new FixerSettingProbe(PcAudio, "PC audio", () => OnOff(readers.PcAudioOn)),
                // NAMES WHOSE PROFILE (#446). This probe reads the RADIO's mic
                // profile selection and used to be labelled "Microphone
                // profile" — our own words for a microphone on this computer.
                // In one report an operator therefore read "Microphone profile:
                // empty" a few lines from "Mic profiles this radio offers: 27".
                new FixerSettingProbe(MicProfile, "Mic profile on the radio", () =>
                {
                    bool? empty = SafeRead(readers.MicProfileEmpty);
                    return empty == null ? "" : empty.Value ? "empty" : "has settings";
                }),
                new FixerSettingProbe(TunePower, "Tune power", () => Watts(readers.TunePowerWatts), SayWatts),
                new FixerSettingProbe(RfPower, "RF power", () => Watts(readers.RfPowerWatts), SayWatts),
                new FixerSettingProbe(TxAntenna, "Transmit antenna", () =>
                {
                    try { return readers.TxAntennaName?.Invoke() ?? ""; } catch { return ""; }
                }),
                new FixerSettingProbe(Frequency, "Frequency", () =>
                {
                    ulong? hz = SafeRead(readers.TxFrequencyHz);
                    return hz == null ? "" : FormatMHz(hz.Value);
                }),
                new FixerSettingProbe(Mode, "Mode", () =>
                {
                    try { return readers.ModeName?.Invoke() ?? ""; } catch { return ""; }
                }),
                new FixerSettingProbe(PlacementForWords, "Transmit placement, for the power words", () =>
                {
                    if (readers.TxPlacementHzForWords == null) return "";
                    ulong? hz = SafeRead(readers.TxPlacementHzForWords);
                    return hz is ulong h && h > 0 ? FormatMHz(h) : PlacementNotKnown;
                }),
                new FixerSettingProbe(MicGain, "Microphone gain", () =>
                {
                    int? v = SafeRead(readers.MicGain);
                    return v == null ? "" : v.Value.ToString(CultureInfo.InvariantCulture);
                }),
            };

            var declared = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [TransmitStageSet.AudioSetup] =
                    new[] { InputDevice, HostApi, PcAudio, MicProfile },
                [TransmitStageSet.MicrophoneCheck] =
                    new[] { InputDevice, HostApi },
                [TransmitStageSet.TransmitterCheck] =
                    new[] { TunePower, TxAntenna, Frequency, Mode },
                [TransmitStageSet.InjectedTransmit] =
                    new[] { TxAntenna, Frequency, Mode, RfPower, MicGain },
                [TransmitStageSet.SpokenTransmit] =
                    new[] { InputDevice, HostApi, TxAntenna, Frequency, Mode, RfPower, MicGain },
            };

            return new FixerSettingProbeSet(probes, declared);
        }

        private static T? SafeRead<T>(Func<T?> read) where T : struct
        {
            try { return read?.Invoke(); } catch { return null; }
        }

        /// <summary>The setting in a stored power value ("20 watts", "1 watt"): the
        /// whole number that leads it. False for anything else, which is then said as
        /// it was stored.</summary>
        internal static bool TryReadSetting(string value, out int setting)
        {
            setting = 0;
            if (string.IsNullOrEmpty(value)) return false;
            int space = value.IndexOf(' ');
            if (space <= 0
                || !int.TryParse(value.Substring(0, space), NumberStyles.Integer, CultureInfo.InvariantCulture, out setting))
                return false;
            // Only what Watts() above writes: the setting in TxPowerPhrasing's own words.
            return string.Equals(ChainChecks.TxPowerPhrasing.Setting(setting), value, StringComparison.Ordinal);
        }

        /// <summary>"14.203 MHz" (<see cref="FormatMHz"/>) back to Hz; null for empty
        /// or anything else.</summary>
        internal static ulong? ParseMHz(string text)
        {
            if (string.IsNullOrEmpty(text) || !text.EndsWith(" MHz", StringComparison.Ordinal)) return null;
            if (!double.TryParse(text.Substring(0, text.Length - 4), NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz)
                || mhz <= 0 || double.IsNaN(mhz) || double.IsInfinity(mhz))
                return null;
            return (ulong)Math.Round(mhz * 1_000_000.0);
        }

        /// <summary>Hz to "14.203 MHz". Zero — a frequency nothing has set —
        /// reads as unreadable rather than as "0 MHz".</summary>
        internal static string FormatMHz(ulong hz)
        {
            if (hz == 0) return "";
            return (hz / 1_000_000.0).ToString("0.000###", CultureInfo.InvariantCulture) + " MHz";
        }
    }
}
