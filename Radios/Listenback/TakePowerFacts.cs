#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Radios.Listenback;

/// <summary>
/// What a take's <c>rf-power</c> is a power OF (#1444, repair round six): the
/// route the setting drove (the amplifier, or a transverter port), the unit
/// the figure is in (watts, or the radio's 0 to 100 setting), and whether a
/// watts figure is only a ceiling. Written by every take producer beside
/// <c>rf-power</c>, and read before any reader compares two takes' power.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> Codex's ninth recheck: the playback take converted Loopback's
/// setting 1 to watts on the Aurora's 500 W amplifier scale and recorded
/// 5 W, but Loopback transmits on an XVT port, where a setting is a share of
/// that port's drive, not of the amplifier. The off-air take wrote the bare
/// setting under the same key. So two takes could be compared as "5 watts"
/// against "1 watt" when neither number was the other's kind. A power is
/// compared only between takes whose route, unit and ceiling agree.
/// </para>
/// <para>
/// <b>The ceiling.</b> <see cref="PowerScale"/> has no 6 m branch, on purpose,
/// so on an Aurora on 6 m (band maximum 200 W) the 500 W scale's watts are a
/// ceiling about two and a half times the power. Such a figure is marked, and
/// is never compared with one that is not.
/// </para>
/// <para>
/// <b>Old headers</b>, written before these facts, are never compared for
/// power (no change, and no match): their number may be a setting or watts,
/// on a route nobody recorded, so comparing it with anything would be a guess.
/// </para>
/// </remarks>
public static class TakePowerFacts
{
    /// <summary>The header key for the route the power setting drove: <see cref="Amplifier"/> or <see cref="Transverter"/>.</summary>
    public const string RouteKey = "rf-power-route";
    /// <summary>The header key for the unit of <c>rf-power</c>: <see cref="Watts"/> or <see cref="Setting"/>.</summary>
    public const string UnitKey = "rf-power-unit";
    /// <summary>The header key for whether a watts <c>rf-power</c> is only a ceiling: True or False.</summary>
    public const string CeilingKey = "rf-power-ceiling";
    /// <summary>The header key for the radio's own 0 to 100 setting, kept on every route (and for restore).</summary>
    public const string SettingKey = "rf-power-setting";

    public const string Amplifier = "amplifier";
    public const string Transverter = "transverter";
    public const string Watts = "watts";
    public const string Setting = "setting";

    /// <summary>The setup change key for two settings compared as settings (spoken as a share, not as watts).</summary>
    public const string SettingChangeKey = "rf-power-setting";

    /// <summary>One take's power facts, as the header carries them.</summary>
    /// <param name="Transverter">The setting drove a transverter port, not the amplifier.</param>
    /// <param name="RadioSetting">The radio's 0 to 100 setting.</param>
    /// <param name="Power">The figure written under <c>rf-power</c>: whole watts on the amplifier, the setting on a transverter.</param>
    /// <param name="Ceiling">A watts figure that is only a ceiling (an Aurora on 6 m).</param>
    public readonly record struct Facts(bool Transverter, int RadioSetting, int Power, bool Ceiling)
    {
        public string Route => Transverter ? TakePowerFacts.Transverter : Amplifier;
        public string Unit => Transverter ? Setting : Watts;
    }

    /// <summary>Whether <paramref name="txAntenna"/> is a transverter port (<c>XVT-A</c>, <c>XVT-B</c>, and so on).</summary>
    public static bool IsTransverterPort(string? txAntenna) =>
        txAntenna != null && txAntenna.StartsWith("XVT", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a watts figure on <paramref name="model"/>'s amplifier at
    /// <paramref name="txMhz"/> is only a ceiling: an Aurora on 6 m, where the
    /// 500 W scale overstates a 200 W band.
    /// </summary>
    public static bool IsCeiling(string? model, double txMhz) =>
        PowerScale.IsAurora(model) && txMhz >= 50.0 && txMhz <= 54.0;

    /// <summary>The facts for <paramref name="setting"/> on the route a transmit antenna names.</summary>
    public static Facts For(bool transverter, int setting, PowerScale scale, bool ceiling)
    {
        setting = Math.Clamp(setting, 0, 100);
        return transverter
            ? new Facts(true, setting, setting, false)
            : new Facts(false, setting, (int)Math.Round(scale.WattsAt(setting)), ceiling);
    }

    /// <summary>Write <paramref name="facts"/> through <paramref name="set"/>: <c>rf-power</c> and the four keys beside it.</summary>
    public static void Write(Action<string, string> set, Facts facts)
    {
        set("rf-power", facts.Power.ToString(CultureInfo.InvariantCulture));
        set(RouteKey, facts.Route);
        set(UnitKey, facts.Unit);
        set(CeilingKey, facts.Ceiling.ToString());
        set(SettingKey, facts.RadioSetting.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Replace or add <paramref name="facts"/> in a header's list (the playback
    /// take's), keeping each key's position where it was already written.
    /// </summary>
    public static void WriteInto(List<KeyValuePair<string, string>> header, Facts facts) =>
        Write((key, value) =>
        {
            int at = header.FindIndex(f => f.Key == key);
            if (at >= 0) header[at] = new(key, value);
            else header.Add(new(key, value));
        }, facts);

    /// <summary>
    /// The power change between two takes, or null when there is none or when
    /// their powers cannot honestly be compared: a missing fact (an old
    /// header), a different route, a different unit, or a ceiling against a
    /// figure that is not one. Watts on the amplifier compare as
    /// <c>rf-power</c>; settings (a transverter's, or two ceilings') compare as
    /// <see cref="SettingChangeKey"/>.
    /// </summary>
    public static SetupChange? Change(TakeInspection previous, TakeInspection current)
    {
        if (Read(previous) is not { } a || Read(current) is not { } b) return null;
        if (a.Route != b.Route || a.Unit != b.Unit || a.Ceiling != b.Ceiling) return null;
        if (a.Unit == Watts && !a.Ceiling)
            return a.Power == b.Power ? null
                : new SetupChange("rf-power", a.Power.ToString(CultureInfo.InvariantCulture), b.Power.ToString(CultureInfo.InvariantCulture));
        // A setting against a setting: a transverter's drive share, or two
        // ceilings on the same scale, whose settings say truly what changed.
        if (a.RadioSetting is not int sa || b.RadioSetting is not int sb) return null;
        return sa == sb ? null
            : new SetupChange(SettingChangeKey, sa.ToString(CultureInfo.InvariantCulture), sb.ToString(CultureInfo.InvariantCulture));
    }

    private readonly record struct Read_(string Route, string Unit, bool Ceiling, int Power, int? RadioSetting);

    private static Read_? Read(TakeInspection take)
    {
        string? route = take.Get(RouteKey), unit = take.Get(UnitKey), ceiling = take.Get(CeilingKey), power = take.Get("rf-power");
        if (route is not (Amplifier or Transverter) || unit is not (Watts or Setting) || ceiling == null || power == null) return null;
        if (!bool.TryParse(ceiling, out bool isCeiling)) return null;
        if (!int.TryParse(power, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p)) return null;
        int? setting = int.TryParse(take.Get(SettingKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out int s) ? s : null;
        // A transverter's figure is always a setting; a header saying watts
        // there is not one this round wrote, so it compares with nothing.
        if (route == Transverter && unit != Setting) return null;
        return new Read_(route, unit, isCeiling, p, setting);
    }
}
