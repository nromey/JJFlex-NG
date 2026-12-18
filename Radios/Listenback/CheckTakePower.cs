using System.Collections.Generic;
using System.Globalization;

namespace Radios.Listenback;

/// <summary>
/// The power a check COMMANDED for its take, just before keying (Unified takes,
/// round five, 7f). Not a power the radio acknowledged (round five repair,
/// 7h-4): see the last paragraph of the remarks.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why the admission's power facts were wrong.</b> A playback take's header
/// is captured at recording admission, which comes BEFORE the check sets its
/// power (<c>AudioCheckSession.StartAsync</c>: the recorder arms, the take is
/// admitted, and only then does the power rule run). So a check run under
/// "Dummy load, no RF" wrote <c>dummy-load=False</c> and the operator's
/// ordinary <c>rf-power</c>, which is what the bench of 2026-11-04 found.
/// </para>
/// <para>
/// <b><c>dummy-load</c> keeps its meaning</b>: the app's own dummy load mode,
/// <c>FlexBase.DummyLoadMode</c>. It is the check's dummy load choice that
/// turns that mode on, everywhere a radio can run at zero, so read at the
/// right moment it says True. What it cannot say is the CHOICE: on a radio
/// that cannot run at zero the same choice writes the radio's floor instead
/// and leaves the mode off. So the choice is its own key, <c>check-power</c>,
/// and <c>rf-power</c> is the power the check commanded.
/// </para>
/// <para>
/// <b>Commanded, not acknowledged (Codex, round five F4).</b> This is the
/// check's plan, not a read-back: the dummy load's and the power's writes are
/// queued to the radio, and FlexLib's cache can still hold the old value at
/// the moment the check keys. Reading that cache later would not help either:
/// FlexLib's power setter writes the cache itself and sends the command
/// without asking for a reply, so the cache reads back what was asked for. If
/// the radio refused the write, or another client changed the power before
/// the key, <c>rf-power</c> and <c>dummy-load</c> still say what was commanded.
/// The header keys keep their names and values; this says what they mean.
/// </para>
/// </remarks>
/// <param name="Choice">The check's power choice, as a schema token: <see cref="DummyLoadChoice"/> or <see cref="LowPowerChoice"/>.</param>
/// <param name="CommandedRfPowerWatts">The transmit power the check commanded for the take, in WATTS: the
/// setting it commanded, converted on the radio's model scale (#1444, repair round five). On an
/// Aurora a setting of 2 is 10 W, so the header says 10, never 2. On an Aurora on 6 m, whose band
/// maximum is 200 W, the figure is the 500 W scale's, so it is a ceiling about two and a half times
/// the power (<see cref="PowerScale"/> keeps no 6 m branch, on purpose).</param>
/// <param name="CommandedDummyLoad">Whether the check left the app's dummy load mode on, by its plan, as it keyed.</param>
public sealed record CheckTakePower(string Choice, int CommandedRfPowerWatts, bool CommandedDummyLoad)
{
    /// <summary>
    /// The radio's 0 to 100 setting the check commanded (#1444, repair round
    /// six), or null where only watts were known. Kept so a take on a
    /// transverter port records the setting, never amplifier watts, and so
    /// every take keeps the setting for restore.
    /// </summary>
    public int? CommandedSetting { get; init; }

    /// <summary>The header key for the check's power choice.</summary>
    public const string Key = "check-power";
    public const string DummyLoadChoice = "dummy-load";
    public const string LowPowerChoice = "low-power";

    /// <summary>What the check's power rule commanded, as the take's header says it.</summary>
    /// <param name="mode">The power choice the rule was given.</param>
    /// <param name="step">What the rule decided (<see cref="AudioCheckPowerRule.Plan"/>).</param>
    /// <param name="currentPower">Transmit power before the rule acted.</param>
    /// <param name="dummyLoadActive">Dummy load mode was already on before the rule acted.</param>
    public static CheckTakePower From(AudioCheckPowerModes mode, AudioCheckPowerStep step, int currentPower, bool dummyLoadActive) =>
        From(mode, step, currentPower, dummyLoadActive, PowerScale.Standard);

    /// <summary>
    /// What the check's power rule commanded, in watts on <paramref name="scale"/>
    /// (#1444, repair round five): <paramref name="step"/>'s
    /// <see cref="AudioCheckPowerStep.Watts"/> and <paramref name="currentPower"/>
    /// are the radio's 0 to 100 SETTINGS since repair round four, so each is
    /// converted with <see cref="PowerScale.WattsAt"/>, rounded to whole watts.
    /// </summary>
    public static CheckTakePower From(AudioCheckPowerModes mode, AudioCheckPowerStep step, int currentPower, bool dummyLoadActive,
        PowerScale scale)
    {
        string choice = mode == AudioCheckPowerModes.DummyLoad ? DummyLoadChoice : LowPowerChoice;
        int Watts(int setting) => (int)System.Math.Round(scale.WattsAt(setting));
        return step.Act switch
        {
            AudioCheckPowerAct.EngageDummyLoad => new CheckTakePower(choice, 0, true) { CommandedSetting = 0 },
            AudioCheckPowerAct.SetPower => new CheckTakePower(choice, Watts(step.Watts), dummyLoadActive) { CommandedSetting = step.Watts },
            _ => new CheckTakePower(choice, dummyLoadActive ? 0 : Watts(currentPower), dummyLoadActive)
                { CommandedSetting = dummyLoadActive ? 0 : currentPower },
        };
    }

    /// <summary>
    /// Put these facts into a header: <c>rf-power</c> and <c>dummy-load</c>
    /// replaced where the admission wrote them, with the commanded values, and
    /// <c>check-power</c> added.
    /// </summary>
    /// <remarks>
    /// On the route the admission recorded (#1444, repair round six,
    /// <see cref="TakePowerFacts"/>): on a transverter port the commanded
    /// SETTING, never amplifier watts; on the amplifier the watts, as before,
    /// with the setting beside them. A transverter take whose setting is not
    /// known says its unit is unknown, so no reader compares it.
    /// </remarks>
    public void WriteInto(List<KeyValuePair<string, string>> facts)
    {
        bool transverter = facts.Find(f => f.Key == TakePowerFacts.RouteKey).Value == TakePowerFacts.Transverter;
        if (transverter && CommandedSetting is int setting)
        {
            Replace(facts, "rf-power", setting.ToString(CultureInfo.InvariantCulture));
            Replace(facts, TakePowerFacts.UnitKey, TakePowerFacts.Setting);
        }
        else if (transverter)
        {
            Replace(facts, "rf-power", CommandedRfPowerWatts.ToString(CultureInfo.InvariantCulture));
            Replace(facts, TakePowerFacts.UnitKey, "unknown");
        }
        else
            Replace(facts, "rf-power", CommandedRfPowerWatts.ToString(CultureInfo.InvariantCulture));
        if (CommandedSetting is int commanded)
            Replace(facts, TakePowerFacts.SettingKey, commanded.ToString(CultureInfo.InvariantCulture));
        Replace(facts, "dummy-load", CommandedDummyLoad.ToString());
        facts.Add(new(Key, Choice));
    }

    private static void Replace(List<KeyValuePair<string, string>> facts, string key, string value)
    {
        int at = facts.FindIndex(f => f.Key == key);
        if (at >= 0) facts[at] = new(key, value);
        else facts.Add(new(key, value));
    }
}
