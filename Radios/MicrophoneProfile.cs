using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;

namespace Radios;

// ── Microphone profiles (Track F, 2026-08-16) ──
//
// MICROPHONE-FIRST, on purpose. Flex's own profile model is per-radio state —
// "what settings do I use on this radio" — but the operator's actual question
// is "what does this microphone need", and that answer travels: one headset
// used across a Flex, a Kenwood and a borrowed rig is a case a per-radio model
// cannot express at all. So the profile is named for the microphone, carries
// the capture (PC-side) half once, and holds a per-radio binding for the
// radio-side half.
//
// The split follows capture-then-sculpt:
//
//   Stage one, PC capture — which device, the Windows input level, boost, the
//   gate. The radio cannot store any of this (a USB device identifier means
//   nothing to it), so it is OURS, in MicCaptureSettings.
//
//   Stage two, the radio's TX chain — mic gain, EQ, compander, processor,
//   bias. On a Flex the radio ALREADY stores these in its own mic profiles,
//   shared with every other client, so our half is a REFERENCE to one by name
//   (RadioProfileReference) — never a copy that would drift and fight other
//   clients over the same state. A Kenwood or Icom has no named-profile
//   concept, so for those the binding carries the actual values
//   (RadioTxValues). That discrimination is the shape of RadioTxSetup.
//
// The foreign-radio rule falls out for free: a radio with no binding gets
// NOTHING applied to it — the capture half is still yours, their TX chain is
// still theirs. And a referenced profile that does not exist on this radio is
// reported plainly, never guessed at and never created behind the operator's
// back (creation is offered in UI, explicitly, only).

/// <summary>
/// One microphone the operator uses: its name, its PC-capture settings, and
/// what each known radio should do about its TX chain.
/// </summary>
public class MicrophoneProfile
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";

    /// <summary>Stage one — the PC capture half. Always ours.</summary>
    public MicCaptureSettings Capture { get; set; } = new();

    /// <summary>
    /// Stage two — one entry per radio this microphone has been set up on.
    /// Distinct element names per shape so the XML reads as what it is.
    /// </summary>
    [XmlArray("RadioSetups")]
    [XmlArrayItem("ProfileReference", typeof(RadioProfileReference))]
    [XmlArrayItem("StoredValues", typeof(RadioTxValues))]
    public List<RadioTxSetup> RadioSetups { get; set; } = new();

    /// <summary>The transmit noise setup this microphone names on a radio, or "" when it names none there.</summary>
    public string NoiseSetupNameFor(string radioId) => FindSetupFor(radioId)?.NoiseSetupName?.Trim() ?? "";

    /// <summary>The stage-two entry for a radio, or null when this microphone
    /// has never been set up on it.</summary>
    public RadioTxSetup? FindSetupFor(string radioId)
    {
        if (string.IsNullOrEmpty(radioId)) return null;
        return RadioSetups.FirstOrDefault(s =>
            string.Equals(s.RadioId, radioId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Replace or add the stage-two entry for one radio, leaving every other
    /// radio's binding alone — saving this microphone's setup on the 6300
    /// must not clobber what it means on the 8600. That per-radio surgery is
    /// the microphone-first model doing its job.
    /// </summary>
    public void SetSetupFor(RadioTxSetup setup)
    {
        if (setup == null || string.IsNullOrEmpty(setup.RadioId)) return;
        // The transmit noise setup this microphone names here (Sprint 49
        // Track H) is not part of the radio-side choice being replaced, so a
        // new binding that names none keeps the one the old binding named.
        if (string.IsNullOrWhiteSpace(setup.NoiseSetupName))
            setup.NoiseSetupName = FindSetupFor(setup.RadioId)?.NoiseSetupName ?? "";
        RadioSetups.RemoveAll(s =>
            string.Equals(s.RadioId, setup.RadioId, StringComparison.OrdinalIgnoreCase));
        RadioSetups.Add(setup);
    }

    /// <summary>
    /// Apply the radio half of this profile to a connected rig. The capture
    /// half is the caller's job (it owns the Windows endpoints); this method
    /// touches only the radio, and only when a binding for THIS radio exists.
    /// The result's message is spoken-ready and always names what happened —
    /// including, plainly, what did not.
    /// </summary>
    /// <remarks>
    /// <b>Deliberately NOT gated on <see cref="RadioOwnership"/>, ratified
    /// 2026-08-19 (#94).</b> This is the one place the ownership flag looks
    /// like it belongs and does not. A binding exists here only because the
    /// operator made one, for THIS radio, earlier — the binding IS the consent,
    /// and re-asking for it would break working setups on the day the flag
    /// shipped, on every radio nobody has answered the question about. What
    /// ownership gates is CREATING radio-side state that does not exist yet:
    /// the Workshop's save dialog and the silent-transmit repair, not here. A
    /// radio with no binding already gets nothing applied to it, which is the
    /// guest rule doing its own job one layer up. Do not "fix" this by adding
    /// a check.
    /// </remarks>
    public MicProfileApplyResult ApplyRadioHalf(FlexBase? rig, string radioId)
    {
        // Applying a profile re-points the transmit chain, so an earlier proof
        // that transmit audio was arriving no longer describes it (#459).
        // Dropped up front rather than per branch: every path out of here has
        // already changed the computer half, including the ones that decline to
        // touch the radio.
        MicPathVerification.Invalidate("a microphone profile was applied");

        if (rig == null)
        {
            return new MicProfileApplyResult
            {
                RadioHalfApplied = false,
                Message = "No radio is connected, so only the computer settings were applied.",
            };
        }

        var setup = FindSetupFor(radioId);
        if (setup == null)
        {
            // No binding: not our radio to touch. This is the guest-operator
            // rule working — a profile carried to somebody else's rig applies
            // your capture settings and leaves their TX chain alone.
            return new MicProfileApplyResult
            {
                RadioHalfApplied = false,
                Message = "This profile has no radio settings for this radio, so the radio was left alone.",
            };
        }

        switch (setup)
        {
            case RadioProfileReference reference:
                if (string.IsNullOrWhiteSpace(reference.ProfileName)
                    && !string.IsNullOrWhiteSpace(reference.NoiseSetupName))
                {
                    // Made by the transmit noise setup migration (Sprint 49
                    // Track H) only to hold the setup's name for a microphone
                    // that never had a radio mic profile here: it binds no
                    // radio settings, so this is the no-binding case, said the
                    // same way, and not a warning.
                    return new MicProfileApplyResult
                    {
                        RadioHalfApplied = false,
                        Message = "This profile has no radio settings for this radio, so the radio was left alone.",
                    };
                }
                if (string.IsNullOrWhiteSpace(reference.ProfileName))
                {
                    return new MicProfileApplyResult
                    {
                        RadioHalfApplied = false,
                        Warning = true,
                        Message = "The stored radio reference is empty, so the radio was left alone.",
                    };
                }
                var selected = rig.SelectMicProfileIfPresent(reference.ProfileName);
                if (selected == GuardedOutcome.Done)
                {
                    return new MicProfileApplyResult
                    {
                        RadioHalfApplied = true,
                        Message = $"Radio mic profile {reference.ProfileName} loaded.",
                    };
                }
                if (selected == GuardedOutcome.Refused)
                {
                    // The change-nothing hold refused the radio half and has
                    // said so, naming the setting. Nothing more about the
                    // radio: "this radio has no mic profile named ..." would
                    // be untrue (#486). The caller says only that the computer
                    // half was applied, which it was (repair one).
                    return new MicProfileApplyResult { RadioHalfApplied = false, HoldRefused = true };
                }
                // Absent on this radio: say so plainly, no substitute, no
                // silent creation on someone's equipment.
                return new MicProfileApplyResult
                {
                    RadioHalfApplied = false,
                    Warning = true,
                    Message = $"This radio has no mic profile named {reference.ProfileName}, "
                        + "so the radio was left alone. The computer settings were still applied.",
                };

            case RadioTxValues stored:
                {
                    string notes = stored.Values.ApplyTo(rig);
                    return new MicProfileApplyResult
                    {
                        RadioHalfApplied = true,
                        Message = "Stored radio settings applied."
                            + (string.IsNullOrEmpty(notes) ? "" : " " + notes),
                    };
                }

            default:
                return new MicProfileApplyResult
                {
                    RadioHalfApplied = false,
                    Warning = true,
                    Message = "The stored radio settings are in a shape this version does not understand, "
                        + "so the radio was left alone.",
                };
        }
    }
}

/// <summary>
/// Stage one: what this microphone needs from the computer that captures it.
/// A radio cannot hold any of this.
/// </summary>
public class MicCaptureSettings
{
    /// <summary>The Windows capture device this profile was made with.
    /// Identity, not command — applying a profile never switches devices, it
    /// says when the current device is a different one.</summary>
    public string DeviceName { get; set; } = "";

    /// <summary>Windows input level 0–100 for that device. -1 = not recorded;
    /// nothing is touched on apply.</summary>
    public int InputLevelPercent { get; set; } = -1;

    /// <summary>True when <see cref="BoostDb"/> holds a real reading — some
    /// devices expose no boost control at all, and "no boost control" must
    /// not deserialize the same as "boost recorded at zero".</summary>
    public bool BoostRecorded { get; set; }

    /// <summary>Windows microphone boost in dB, valid when
    /// <see cref="BoostRecorded"/>.</summary>
    public float BoostDb { get; set; }

    /// <summary>
    /// The transmit cleanup chain tuned for this microphone — PC noise
    /// reduction and the noise gate. Null until a save has captured it from
    /// a live chain (record-missing-as-missing, like the level and boost
    /// above). It lives HERE and not in app-wide config on purpose: a gate
    /// tuned for a headset in a quiet room is wrong for a desk mic in a
    /// noisy one, and actively wrong when operating someone else's radio.
    /// Track B 2026-08-18 (#44): this replaced a placeholder
    /// NoiseGateSettings stub that nothing ever read or wrote, adopting the
    /// full TxConditioningSettings payload Track I defined for exactly this
    /// home — until now those knobs were session-only and every restart
    /// lost them.
    /// </summary>
    public TxConditioningSettings? Conditioning { get; set; }
}

/// <summary>
/// The serializable shape of the TX conditioning knobs: PC noise reduction
/// plus the noise gate. Carried per microphone in
/// <see cref="MicCaptureSettings.Conditioning"/> — see the reasoning there.
/// Defined in Radios so the profile model can hold it (Track I originally
/// authored it in JJFlexWpf\TxAudioConditioning.cs with a note that it
/// belongs in the microphone profile; moved here 2026-08-18, Track B, #44 —
/// same name, same fields, new namespace). Defaults are the recommended
/// settings; the gate's own timing defaults follow the ratified shape —
/// fast attack so word starts are not clipped, a hold that bridges gaps
/// within a phrase, a bounded range rather than an infinite cut.
/// </summary>
public class TxConditioningSettings
{
    /// <summary>Schema version for forward migration.</summary>
    public int Version { get; set; } = 1;
    public bool NrEnabled { get; set; }
    /// <summary>The stored wet fraction, 0 to 1; shown as a noise floor (#1019). Default from the one source (<see cref="NoiseFloor.DefaultStrength"/>, transmit RNNoise, floor 20).</summary>
    public float NrStrength { get; set; } = NoiseFloor.DefaultStrength("rnnoise", DenoiseDirection.Transmit);
    public bool GateEnabled { get; set; }
    public bool AutoThreshold { get; set; } = true;
    public float ThresholdMarginDb { get; set; } = 8f;
    /// <summary>Only meaningful when AutoThreshold is false.</summary>
    public float GateThresholdDb { get; set; } = JJPortaudio.TxNoiseGate.DefaultThresholdDb;
    public float GateAttackMs { get; set; } = 3f;
    public float GateHoldMs { get; set; } = 150f;
    public float GateReleaseMs { get; set; } = 200f;
    public float GateRangeDb { get; set; } = 25f;
}

/// <summary>
/// Stage two, discriminated: what one radio should do about this microphone.
/// A REFERENCE on a Flex (the radio already stores its TX chain in its own
/// mic profiles — not ours to duplicate), ACTUAL VALUES everywhere else (a
/// TS-590 or IC-7300 has no named-profile concept and nothing else will hold
/// them).
/// </summary>
public abstract class RadioTxSetup
{
    /// <summary>Stable radio identifier — Flex serial today, whatever a
    /// future backend provides tomorrow (see RadioConfig's id rules).</summary>
    public string RadioId { get; set; } = "";

    /// <summary>Last known model string, informational, so speech can say
    /// "your 6600" instead of a serial.</summary>
    public string RadioModel { get; set; } = "";

    /// <summary>
    /// The transmit noise setup this microphone uses on this radio, by name
    /// (Sprint 49 Track H, item F; design part seven, "Storage, the ruled
    /// shape"). The setup itself lives per radio in
    /// <see cref="TxNoiseSetupStore"/>; several microphones may name one.
    /// Empty: this microphone names none here. A name the radio's store does
    /// not hold applies nothing, keeps the chain as it was, and is said once
    /// (ruled 2026-11-07 07:52).
    /// </summary>
    public string NoiseSetupName { get; set; } = "";
}

/// <summary>The Flex shape: the NAME of a mic profile the radio itself owns.
/// Loading it is one command; the contents never live here, so there is
/// nothing to drift and nothing to fight other clients over.</summary>
public sealed class RadioProfileReference : RadioTxSetup
{
    public string ProfileName { get; set; } = "";
}

/// <summary>The everything-else shape: actual TX chain values, reusing the
/// preset model — the one vocabulary this codebase already has for a captured
/// TX chain.</summary>
public sealed class RadioTxValues : RadioTxSetup
{
    public AudioChainPreset Values { get; set; } = new();
}

/// <summary>What applying the radio half did, in a form the caller can speak.</summary>
public sealed class MicProfileApplyResult
{
    public bool RadioHalfApplied { get; set; }

    /// <summary>True when the outcome deserves the operator's attention even
    /// mid-flow — a referenced profile absent on this radio, a stored shape
    /// this version cannot read. "No radio connected" and "no binding for
    /// this radio" are expected states, not warnings.</summary>
    public bool Warning { get; set; }

    public string Message { get; set; } = "";

    /// <summary>True when the change-nothing hold refused the radio half and
    /// has already said so: the caller says nothing that claims the radio
    /// half, and never interrupts the hold's sentence (#486, repair one).</summary>
    public bool HoldRefused { get; set; }
}

/// <summary>
/// The operator's microphone profiles, one file per operator — microphones
/// travel with the person, not the radio. Per-radio state lives INSIDE each
/// profile as its RadioSetups bindings.
/// File: {operatorName}_micProfiles.xml.
/// </summary>
[XmlRoot("MicrophoneProfiles")]
public class MicrophoneProfileStore
{
    public const int CurrentSchemaVersion = 1;

    /// <summary>Written-by schema version; 0 would mean a pre-versioning
    /// file, which for this store cannot exist — it was born versioned.</summary>
    [XmlAttribute("schemaVersion")]
    public int SchemaVersion { get; set; }

    public List<MicrophoneProfile> Profiles { get; set; } = new();

    public MicrophoneProfile? FindByName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return Profiles.FirstOrDefault(p =>
            string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// After a transmit noise setup is renamed on a radio
    /// (<see cref="TxNoiseSetupStore.Rename"/>), point every microphone that
    /// named it on that radio at the new name. Returns how many changed; the
    /// caller saves this store when it is more than none. Microphones on other
    /// radios are untouched: setups are per radio.
    /// </summary>
    public int RepointNoiseSetup(string radioId, string from, string to)
    {
        int changed = 0;
        foreach (var profile in Profiles)
        {
            var binding = profile.FindSetupFor(radioId);
            if (binding == null || !TxNoiseSetupStore.NameEquals(binding.NoiseSetupName, from)) continue;
            binding.NoiseSetupName = (to ?? "").Trim();
            changed++;
        }
        return changed;
    }

    public static MicrophoneProfileStore Load(string configDirectory, string operatorName)
        => Load(configDirectory, operatorName, out _);

    /// <summary>
    /// Load the operator's microphone profiles. Same honesty contract the
    /// preset store adopted (#49), from birth here: a missing file is a
    /// fresh start and an empty store is the honest answer (there are no
    /// built-in microphones to invent); a file that exists but cannot be
    /// read is the operator's setup, so it is moved aside — never left where
    /// the next save would overwrite it — and reported through
    /// <paramref name="corruptSidelinedPath"/> for the caller to speak.
    /// </summary>
    public static MicrophoneProfileStore Load(string configDirectory, string operatorName,
        out string? corruptSidelinedPath)
    {
        corruptSidelinedPath = null;
        var filePath = GetFilePath(configDirectory, operatorName);

        if (!File.Exists(filePath))
            return new MicrophoneProfileStore();

        try
        {
            using (var fs = File.OpenRead(filePath))
            {
                var serializer = new XmlSerializer(typeof(MicrophoneProfileStore));
                var store = (MicrophoneProfileStore?)serializer.Deserialize(fs);
                if (store != null)
                    return store;
            }
            corruptSidelinedPath = SidelineCorruptFile(filePath);
            return new MicrophoneProfileStore();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"MicrophoneProfileStore.Load failed: {ex.Message}");
            corruptSidelinedPath = SidelineCorruptFile(filePath);
            return new MicrophoneProfileStore();
        }
    }

    private static string SidelineCorruptFile(string filePath)
    {
        string sidelined = filePath + $".unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
        try
        {
            File.Move(filePath, sidelined);
            return sidelined;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine(
                $"MicrophoneProfileStore: could not sideline corrupt file: {ex.Message}");
            return filePath;
        }
    }

    /// <summary>Save the store. Returns whether the file actually landed —
    /// callers announce saves, and a save that did not happen must never be
    /// announced as one.</summary>
    public bool Save(string configDirectory, string operatorName)
    {
        var filePath = GetFilePath(configDirectory, operatorName);
        try
        {
            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            SchemaVersion = CurrentSchemaVersion;
            using var fs = File.Create(filePath);
            var serializer = new XmlSerializer(typeof(MicrophoneProfileStore));
            serializer.Serialize(fs, this);
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"MicrophoneProfileStore.Save failed: {ex.Message}");
            return false;
        }
    }

    private static string GetFilePath(string configDirectory, string operatorName)
    {
        return Path.Combine(configDirectory, $"{operatorName}_micProfiles.xml");
    }
}
