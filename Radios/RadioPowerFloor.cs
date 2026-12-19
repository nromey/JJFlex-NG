#nullable enable
using System;
using System.Collections.Generic;

namespace Radios
{
    /// <summary>
    /// The radios that cannot be used at zero watts, and the one rule every door
    /// that writes power asks (#859). Pure, so a test can walk it with no radio.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Some radios record nothing at zero watts.</b> Measured 2026-11-01 on a
    /// FLEX-6300 over SmartLink: same session, same microphone, Record yourself
    /// at zero watts played back silence, and at 1 and 5 watts played back the
    /// voice, though the microphone and ALC meters stayed live at zero. The
    /// FLEX-8600 records at zero.
    /// </para>
    /// <para>
    /// <b>Measured: FLEX-6300 (has the floor) and FLEX-8600 (does not). Every
    /// other model is unmeasured</b>, so this names the model and not the number
    /// of SCUs: nobody knows whether one SCU is the cause. A model that turns
    /// out to need the floor is one line in <see cref="Floored"/>.
    /// </para>
    /// <para>
    /// <b>On such a radio, system wide</b> (ruled by Noel 2026-11-01 08:04 and
    /// 08:05): zero cannot be entered in any power field, and a check never keys
    /// at zero. Dummy Load mode was unavailable here until 2026-12-15, when Noel
    /// ruled (19:36) that it is a power ceiling, the lowest power the radio
    /// allows: on such a radio the setter engages and holds <see cref="FloorWatts"/>,
    /// and says so (<c>FlexBase.DummyLoadMode</c>). The Transmit menu still asks
    /// <see cref="Applies"/> itself and says <see cref="DummyLoadUnavailable"/>,
    /// and the feature report still lists it as unavailable: both change with the
    /// menu, which this lane could not edit. What the radio REPORTS stays reported: nothing writes
    /// to the radio because it reads zero, except a check, which puts the zero
    /// back when it ends.
    /// </para>
    /// <para>
    /// <b>The one deliberate exception is Test your microphone</b> (ruled by Noel
    /// 2026-11-01 08:08): it stays offered and stays at zero, because it records
    /// nothing and its name promises nothing goes on the air. See
    /// <see cref="IsZeroWattException"/>: through it Dummy Load mode engages at
    /// zero rather than at the floor.
    /// </para>
    /// <para>
    /// <b>A press that would key at a reported zero is refused out loud</b> (ruled
    /// by Noel 2026-11-01 13:04): the radio can arrive at zero from SmartSDR or
    /// another client, so refusing to ENTER zero does not cover it, and on such a
    /// radio nothing goes out at zero and nothing says so. See
    /// <see cref="RefusesPress"/>. It is told the usual way (13:06): each of the
    /// tone and the sentence answers to the operator's own setting.
    /// </para>
    /// <para>
    /// What the operator hears about this says "this rig" and never names the
    /// model (ruled 2026-11-01 07:55).
    /// </para>
    /// </remarks>
    public static class RadioPowerFloor
    {
        /// <summary>The lowest power on a floored radio: the lowest setting above zero, measured to record.</summary>
        public const int FloorWatts = 1;

        /// <summary>The models measured to record nothing at zero watts.</summary>
        private static readonly HashSet<string> Floored = new(StringComparer.OrdinalIgnoreCase)
        {
            "FLEX-6300",
        };

        /// <summary>True when this model cannot be used at zero watts.</summary>
        public static bool Applies(string? radioModel) =>
            !string.IsNullOrWhiteSpace(radioModel) && Floored.Contains(radioModel.Trim());

        /// <summary>The lowest power an operator can set on this model.</summary>
        public static int Watts(string? radioModel) => Applies(radioModel) ? FloorWatts : 0;

        /// <summary>
        /// The one route that stays at zero on a floored radio. Written as a
        /// rule so that removing it is a change somebody has to make on purpose:
        /// <c>RadioPowerFloorTests</c> fails if any other method is let through,
        /// or if this one stops being.
        /// </summary>
        public static bool IsZeroWattException(AudioCheckListenMethods method) =>
            method == AudioCheckListenMethods.MicTest;

        /// <summary>
        /// Whether a press that would key refuses. Only on a floored model, and
        /// only when the radio really reported the power and it is zero: the
        /// first report after every connect is a placeholder zero, so a power
        /// not yet reported keys as it always has, which at a genuine zero puts
        /// nothing on the air. Nothing writes to the radio because of this.
        /// </summary>
        /// <param name="radioModel">The radio's model, as <c>FlexBase.RadioModel</c> reads.</param>
        /// <param name="reported">
        /// The radio reported this power: <c>TransmitPowerReported</c> for a
        /// transmit door, <c>TunePowerReported</c> for a tune door.
        /// </param>
        /// <param name="watts">
        /// That power. The two are different fields, and a rig can have one at
        /// zero and not the other.
        /// </param>
        public static bool RefusesPress(string? radioModel, bool reported, int watts) =>
            Applies(radioModel) && reported && watts == 0;

        /// <summary>A press that would transmit, refused.</summary>
        // DRAFT PROSE (#859): awaiting Noel.
        public static string TransmitRefusal => Lexicon.Get("audio.power.transmit_at_zero");

        /// <summary>A press that would start a tune, refused.</summary>
        // DRAFT PROSE (#859): awaiting Noel.
        public static string TuneRefusal => Lexicon.Get("audio.power.tune_at_zero");

        /// <summary>The sentence refusing a typed power on this model, or null when the value is fine.</summary>
        // DRAFT PROSE (#859): awaiting Noel.
        public static string? TypedPowerRefusal(string? radioModel, int typed) =>
            typed < Watts(radioModel) ? Lexicon.Get("audio.power.refused_zero") : null;

        /// <summary>Why Dummy Load mode is not offered on a floored radio.</summary>
        // DRAFT PROSE (#859): awaiting Noel.
        public static string DummyLoadUnavailable => Lexicon.Get("settings.dummy_load.unavailable");
    }

    /// <summary>What a check does to transmit power before it keys.</summary>
    public enum AudioCheckPowerAct
    {
        /// <summary>Leave transmit power as it stands.</summary>
        None,

        /// <summary>Engage dummy load mode: both powers to zero, both back afterwards.</summary>
        EngageDummyLoad,

        /// <summary>Write <see cref="AudioCheckPowerStep.Watts"/> as transmit power, and put the old value back afterwards.</summary>
        SetPower,
    }

    /// <summary>One check's power decision.</summary>
    public readonly record struct AudioCheckPowerStep(AudioCheckPowerAct Act, int Watts = 0);

    /// <summary>What a check's power choice does on this radio (#859). Pure.</summary>
    public static class AudioCheckPowerRule
    {
        /// <summary>What a check does to power before it keys, on the scale of <paramref name="radioModel"/>.</summary>
        /// <param name="radioModel">The radio's model, as <c>FlexBase.RadioModel</c> reads.</param>
        /// <param name="method">The method running.</param>
        /// <param name="powerMode">The power the check runs at. Test your microphone is always given dummy load.</param>
        /// <param name="lowPowerWatts">The low power level, in watts.</param>
        /// <param name="currentPower">Transmit power now: the radio's 0 to 100 setting.</param>
        /// <param name="dummyLoadActive">Dummy load mode is already on.</param>
        /// <remarks>
        /// Everywhere but under a floor, and on a floored radio for any value
        /// above it, Low power is a CAP: it only ever lowers, and it never
        /// overrides an active dummy load. The scale is the model's
        /// (<see cref="PowerScale.For"/> with no reported maximum, #1444 repair
        /// round four): an Aurora's setting is a percentage of 500 W.
        /// </remarks>
        public static AudioCheckPowerStep Plan(string? radioModel, AudioCheckListenMethods method,
            AudioCheckPowerModes powerMode, int lowPowerWatts, int currentPower, bool dummyLoadActive) =>
            Plan(radioModel, method, powerMode, lowPowerWatts, currentPower, dummyLoadActive, PowerScale.For(radioModel, null));

        /// <summary>
        /// What a check does to power before it keys (#859), in the radio's own
        /// 0 to 100 SETTINGS on <paramref name="scale"/> (#1444, repair round
        /// four). The promise is in watts (<see cref="Promise"/>) and is turned
        /// into settings in one place, <see cref="Settings"/>: on an Aurora a
        /// 10 W cap is setting 2, never 10, which is about 50 W.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The returned <see cref="AudioCheckPowerStep.Watts"/> is a setting,
        /// the number the radio is sent; on a 100 W radio the two are the same.
        /// </para>
        /// <para>
        /// A promise no setting keeps (<see cref="Unkeepable"/>) is refused by
        /// the check before anything is written; this still answers, holding
        /// the floor, so no caller can be handed a setting above the floor's.
        /// </para>
        /// </remarks>
        public static AudioCheckPowerStep Plan(string? radioModel, AudioCheckListenMethods method,
            AudioCheckPowerModes powerMode, int lowPowerWatts, int currentPower, bool dummyLoadActive, PowerScale scale)
        {
            var settings = Settings(Promise(radioModel, method, powerMode, lowPowerWatts), scale);
            int floor = settings.Min;

            if (powerMode == AudioCheckPowerModes.DummyLoad)
            {
                // A floor replaces the zero outright: the check runs AT the
                // floor, so it lowers as well as raises. The dialog offers only
                // Low power on such a radio; a choice arriving here some other
                // way still never keys at zero.
                if (floor > 0)
                    return currentPower == floor ? default : new AudioCheckPowerStep(AudioCheckPowerAct.SetPower, floor);
                // The operator's own Dummy Load mode, held at a radio's floor
                // (one watt on a 6300): a method allowed zero lowers to zero for
                // the check, and the check's own put-back returns the floor
                // afterwards (Noel 2026-12-15 19:38: "Set it to 0 if it can be done.").
                // And on such a radio even a display already at zero (repair round 4,
                // item 3): the check's own zero must be written and registered, or the
                // hold knows of no zero to keep, and band memory during the test brings
                // the floor's watt back. A radio with no floor is held at zero by its
                // own Dummy Load mode, so there a zero needs nothing.
                //
                // Nor does one there whose reading is above zero (Sprint 49's
                // merge into main): under the operator's own Dummy Load that
                // reading is a zero the radio refused, or a power it reported
                // back, and the check's "nothing to change" path already asserts
                // its promised zero with its reply, asks once more after a
                // refusal and traces the radio's reported power as the reason
                // (#1444, repair rounds two and six), and puts nothing back.
                // Planned as SetPower, it was written once, never asked again,
                // and the reading was put back as the check's own restore.
                if (dummyLoadActive)
                    return RadioPowerFloor.Watts(radioModel) > 0
                        ? new AudioCheckPowerStep(AudioCheckPowerAct.SetPower, 0) : default;
                return new AudioCheckPowerStep(AudioCheckPowerAct.EngageDummyLoad);
            }

            // Below the floor comes first: a dummy load left on reads zero here.
            if (currentPower < floor) return new AudioCheckPowerStep(AudioCheckPowerAct.SetPower, floor);
            if (dummyLoadActive) return default;
            int cap = Math.Max(settings.Max, floor);
            return currentPower > cap ? new AudioCheckPowerStep(AudioCheckPowerAct.SetPower, cap) : default;
        }

        /// <summary>
        /// The radio's 0 to 100 settings that keep <paramref name="promise"/>,
        /// a promise in watts at the antenna connector, on
        /// <paramref name="scale"/> (#1444, repair round four). The one place a
        /// check's watts become settings, through <see cref="PowerScale"/>'s own
        /// conversion and nothing else: the highest setting is
        /// <see cref="PowerScale.UnitsFor"/> of the promise's top (rounded down,
        /// so never above it), and the lowest is the first setting whose
        /// <see cref="PowerScale.WattsAt"/> reaches the promise's bottom.
        /// Empty (<see cref="AudioCheckPowerSettings.IsEmpty"/>) when no setting
        /// lies between the two.
        /// </summary>
        public static AudioCheckPowerSettings Settings(AudioCheckPowerPromise promise, PowerScale scale)
        {
            int max = scale.UnitsFor(promise.MaxWatts);
            int min = promise.MinWatts <= 0 ? 0 : scale.UnitsFor(promise.MinWatts);
            if (promise.MinWatts > 0 && scale.WattsAt(min) < promise.MinWatts) min++;
            return new AudioCheckPowerSettings(min, max);
        }

        /// <summary>
        /// Why this check cannot keep its promise on this radio and must refuse
        /// before anything is written, or null when it can (#1444, repair round
        /// four). For the trace; the operator hears round one's refusal.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>No setting keeps the promise:</b> a floor whose lowest setting is
        /// already above the cap. No radio in the table has both today.
        /// </para>
        /// <para>
        /// <b>A Low power level under the radio's lowest step</b> (an Aurora's
        /// 5 W): the cap becomes setting 0, which is no RF at all. Keying there
        /// would quietly turn the operator's Low power into Dummy Load; so a
        /// check that would have to LOWER a nonzero power to zero refuses
        /// instead. Under the operator's own Dummy Load, or with the radio
        /// already at zero, nothing is lowered, and the check keys at the zero
        /// the operator chose, as it always has. WORDS ITEM for Codex: the
        /// refusal is round one's stopgap; the true sentence says the Low power
        /// level is under this radio's smallest step, so it would be no power.
        /// </para>
        /// </remarks>
        public static string? Unkeepable(string? radioModel, AudioCheckListenMethods method,
            AudioCheckPowerModes powerMode, int lowPowerWatts, int currentPower, bool dummyLoadActive, PowerScale scale)
        {
            var promise = Promise(radioModel, method, powerMode, lowPowerWatts);
            var settings = Settings(promise, scale);
            if (settings.IsEmpty)
                return "no setting of this radio keeps the check's promise of " + promise + " (" + scale.Source + ")";
            if (powerMode == AudioCheckPowerModes.LowPower && !dummyLoadActive && settings.Max == 0 && currentPower > 0)
                return "the Low power level of " + lowPowerWatts.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " W is under this radio's lowest step of "
                    + scale.WattsAt(1).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)
                    + " W (" + scale.Source + "), so keeping it would be no power at all";
            return null;
        }

        /// <summary>
        /// True when the check's low power level is above the radio's power, so
        /// the cap changes nothing and the check runs at the power the radio
        /// already has (#567). The one "nothing to do" that has to be said: the
        /// operator asked for a level and is not getting it.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Kept beside <see cref="Plan"/> rather than in its result, so the plan
        /// that recorded takes write into their headers keeps its three acts.
        /// It is true only where <see cref="Plan"/> leaves power alone, and never
        /// in the other two cases that do: a dummy load already on, which is the
        /// operator's own choice of no RF, and the Dummy load choice on a radio
        /// with a floor, where the floor decides.
        /// </para>
        /// <para>
        /// A power of zero is never this case either: it is the dummy load's own
        /// reading, or the placeholder zero a radio reports before its first real
        /// report, and neither is a level the operator meant to transmit at.
        /// </para>
        /// </remarks>
        public static bool CapLeavesPowerUnchanged(string? radioModel, AudioCheckListenMethods method,
            AudioCheckPowerModes powerMode, int lowPowerWatts, int currentPower, bool dummyLoadActive) =>
            CapLeavesPowerUnchanged(radioModel, method, powerMode, lowPowerWatts, currentPower, dummyLoadActive,
                PowerScale.For(radioModel, null));

        /// <summary>
        /// <see cref="CapLeavesPowerUnchanged(string?, AudioCheckListenMethods, AudioCheckPowerModes, int, int, bool)"/>
        /// on <paramref name="scale"/> (#1444, repair round four): the level, in
        /// watts, against the watts the radio's setting gives.
        /// </summary>
        public static bool CapLeavesPowerUnchanged(string? radioModel, AudioCheckListenMethods method,
            AudioCheckPowerModes powerMode, int lowPowerWatts, int currentPower, bool dummyLoadActive, PowerScale scale)
        {
            if (powerMode != AudioCheckPowerModes.LowPower || dummyLoadActive || currentPower <= 0) return false;
            if (Plan(radioModel, method, powerMode, lowPowerWatts, currentPower, dummyLoadActive, scale).Act != AudioCheckPowerAct.None)
                return false;
            return lowPowerWatts > scale.WattsAt(currentPower);
        }

        /// <summary>
        /// What the check says when its low power level is above the radio's power
        /// (#567): the level changed nothing, and the power the check runs at.
        /// </summary>
        // Noel's own words, a chatty and terse ladder (batch 13 words, 2026-11-19),
        // picked by the operator's verbosity unless a level is given.
        public static string CapAboveCurrentNotice(int lowPowerWatts, int currentPower, VerbosityLevel? level = null) =>
            Lexicon.Get("audio.check.power.cap_above_current", level ?? ScreenReaderOutput.CurrentVerbosity,
                ("cap", lowPowerWatts), ("watts", currentPower));

        /// <summary>The label of the field that sets the check's low power level, which is a ceiling.</summary>
        // Worded by Codex, approved by Noel 2026-11-19 (batch 13 words).
        public static string LowPowerLevelLabel => Lexicon.Get("audio.check.power.low_power_level");

        /// <summary>
        /// The power choice to show. A floored radio has only Low power; a saved
        /// dummy load keeps its meaning in the file and shows as Low power.
        /// </summary>
        public static AudioCheckPowerModes ShownPowerMode(string? radioModel, AudioCheckPowerModes saved) =>
            RadioPowerFloor.Applies(radioModel) ? AudioCheckPowerModes.LowPower : saved;

        /// <summary>
        /// The low power level to show. A saved dummy load on a floored radio
        /// shows the floor, so an operator who chose no RF is not moved to the
        /// saved level on the air.
        /// </summary>
        public static int ShownWatts(string? radioModel, AudioCheckPowerModes savedMode, int savedWatts) =>
            RadioPowerFloor.Applies(radioModel) && savedMode == AudioCheckPowerModes.DummyLoad
                ? RadioPowerFloor.FloorWatts
                : Math.Clamp(savedWatts, 1, 100);

        /// <summary>
        /// The sentence refusing a typed low power level on this model, or null
        /// when the value is fine. Arrows and Home cannot get below the field's
        /// minimum; only typing can.
        /// </summary>
        // DRAFT PROSE (#859): awaiting Noel.
        public static string? TypedWattsRefusal(string? radioModel, int typed) =>
            typed < RadioPowerFloor.Watts(radioModel) ? Lexicon.Get("audio.check.power.refused_zero") : null;

        /// <summary>
        /// The transmit power a check PROMISES to key at (#1444, repair round
        /// three): zero for Test your microphone and every Dummy Load mode, the
        /// floor on a floored radio, and at or under the cap for Low power (never
        /// below the floor). The accepted power must keep it before anything keys.
        /// </summary>
        /// <remarks>
        /// Separate from <see cref="Plan"/> on purpose: the plan says what to
        /// WRITE from a reading, and a reading is not the radio's word (the
        /// operator's own Dummy Load whose zero the radio refused reads 50 once
        /// the radio says so). The promise never depends on a reading.
        /// </remarks>
        public static AudioCheckPowerPromise Promise(string? radioModel, AudioCheckListenMethods method,
            AudioCheckPowerModes powerMode, int lowPowerWatts)
        {
            int floor = RadioPowerFloor.IsZeroWattException(method) ? 0 : RadioPowerFloor.Watts(radioModel);
            if (powerMode == AudioCheckPowerModes.DummyLoad) return new AudioCheckPowerPromise(floor, floor);
            return new AudioCheckPowerPromise(floor, Math.Max(lowPowerWatts, floor));
        }

        /// <summary>
        /// The power a check asks for again when <see cref="Plan"/> changes
        /// nothing (#1444, repair round three): the PROMISED power, never
        /// "whatever the app reads now". Under a Dummy Load (the operator's own)
        /// that is the promise's lowest, which is zero wherever zero is allowed;
        /// otherwise the reading, held inside the promise (where the plan changes
        /// nothing, the reading is already inside it).
        /// </summary>
        public static int ReassertWatts(AudioCheckPowerPromise promise, int currentPower, bool dummyLoadActive) =>
            dummyLoadActive ? promise.MinWatts : Math.Clamp(currentPower, promise.MinWatts, promise.MaxWatts);

        /// <summary>
        /// <see cref="ReassertWatts(AudioCheckPowerPromise, int, bool)"/> in the
        /// radio's settings (#1444, repair round four): the setting asked for
        /// again, from the settings that keep the promise
        /// (<see cref="Settings"/>) and the radio's setting now.
        /// </summary>
        public static int ReassertSetting(AudioCheckPowerSettings settings, int currentPower, bool dummyLoadActive) =>
            dummyLoadActive || settings.IsEmpty ? settings.Min : Math.Clamp(currentPower, settings.Min, settings.Max);
    }

    /// <summary>
    /// The transmit power a check promised to key at, inclusive at both ends
    /// (#1444, repair round three): <see cref="AudioCheckPowerRule.Promise"/>.
    /// </summary>
    /// <remarks>In watts at the antenna connector; <see cref="AudioCheckPowerRule.Settings"/>
    /// turns it into the radio's settings on its scale (#1444, repair round four).</remarks>
    public readonly record struct AudioCheckPowerPromise(int MinWatts, int MaxWatts)
    {
        /// <summary>True when <paramref name="watts"/> keeps the promise.</summary>
        public bool Keeps(int watts) => watts >= MinWatts && watts <= MaxWatts;

        /// <summary>The promise in words for the trace: "0 W", or "1 to 10 W".</summary>
        public override string ToString() =>
            MinWatts == MaxWatts
                ? MinWatts.ToString(System.Globalization.CultureInfo.InvariantCulture) + " W"
                : MinWatts.ToString(System.Globalization.CultureInfo.InvariantCulture) + " to "
                    + MaxWatts.ToString(System.Globalization.CultureInfo.InvariantCulture) + " W";
    }

    /// <summary>
    /// The radio's 0 to 100 settings, inclusive at both ends, that keep a
    /// check's promise on one radio's scale (#1444, repair round four):
    /// <see cref="AudioCheckPowerRule.Settings"/>. What the radio accepted for
    /// the check is held against these, never against the watts directly.
    /// </summary>
    public readonly record struct AudioCheckPowerSettings(int Min, int Max)
    {
        /// <summary>
        /// The lowest setting above zero, which is what Loopback and the
        /// off-air take promise (#1444, repair round four): their carrier goes
        /// to a transverter port, whose level is a fraction of that port's
        /// drive ceiling (FlexLib clamps it to at most +15 dBm, and the
        /// arrangements lower it to -10 dBm where a transverter is defined),
        /// not of the PA, so no PA scale applies there.
        /// </summary>
        public static AudioCheckPowerSettings LowestStep => new(1, 1);

        /// <summary>True when no setting keeps the promise.</summary>
        public bool IsEmpty => Max < Min;

        /// <summary>True when <paramref name="setting"/> keeps the promise.</summary>
        public bool Keeps(int setting) => setting >= Min && setting <= Max;

        /// <summary>For the trace: "setting 0", "settings 0 to 2", or "no setting".</summary>
        public override string ToString() =>
            IsEmpty ? "no setting"
            : Min == Max ? "setting " + Min.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : "settings " + Min.ToString(System.Globalization.CultureInfo.InvariantCulture) + " to "
                + Max.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
