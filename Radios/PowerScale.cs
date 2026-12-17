#nullable enable
using System;

namespace Radios
{
    /// <summary>
    /// What a 0 to 100 power setting means on this radio: units of the PA's
    /// maximum. One conversion, shared by the hold, the setter chokepoint, the
    /// key-down backstop and the power fields, so they all compare in units.
    /// </summary>
    /// <param name="MaxWatts">The PA's maximum, in watts: a setting of 100.</param>
    /// <param name="Source">Where the maximum came from, for the trace.</param>
    /// <remarks>
    /// <para><b>FLEX-6000 and FLEX-8000:</b> 100 W, so a setting of N is N watts
    /// (FlexLib's own documentation).</para>
    /// <para><b>Aurora (an <c>AU-</c> model):</b> the setting is a percentage of
    /// the band's maximum, 500 W on HF (ruled by Noel 2026-12-12, Q8, and the
    /// research since). No cap in this design lives on 6 m, so no 6 m branch
    /// exists: a stale 200 W maximum carried to HF would allow 2.5 times the
    /// power.</para>
    /// <para><b>A reported maximum may only RAISE the model's.</b> FlexLib's
    /// <c>Radio.MaxInternalPaPowerWatts</c> starts at 100 and changes only on a
    /// report, so reading it cannot tell a report from the default; the hold
    /// passes a value only once a change event was seen. A larger maximum gives
    /// fewer units for the same watts, which is the safe direction for a cap; a
    /// smaller one is ignored for the same reason.</para>
    /// <para><b>Units round DOWN.</b> On an Aurora a figure under 5 W is 0
    /// units, which is no RF at all; whoever says so must say that, not a
    /// lowering to that many watts.</para>
    /// </remarks>
    public readonly record struct PowerScale(int MaxWatts, string Source)
    {
        /// <summary>The FLEX-6000 and FLEX-8000 PA, and the scale with no model known.</summary>
        public const int StandardPaCeilingWatts = 100;

        /// <summary>An Aurora's HF maximum.</summary>
        public const int AuroraPaCeilingWatts = 500;

        /// <summary>Whether <paramref name="model"/> is an Aurora (AU-510, AU-520 and their M forms).</summary>
        public static bool IsAurora(string? model) =>
            model != null && model.Trim().StartsWith("AU-", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The scale for <paramref name="model"/>, with the radio's reported
        /// maximum when one was REPORTED (a change event seen), else null.
        /// </summary>
        public static PowerScale For(string? model, int? reportedMaxWatts)
        {
            bool aurora = IsAurora(model);
            int modelMax = aurora ? AuroraPaCeilingWatts : StandardPaCeilingWatts;
            if (reportedMaxWatts is int reported && reported > modelMax)
                return new PowerScale(reported, "reported " + reported.ToString(System.Globalization.CultureInfo.InvariantCulture) + " W");
            return new PowerScale(modelMax, (aurora ? "Aurora model " : "model ")
                + modelMax.ToString(System.Globalization.CultureInfo.InvariantCulture) + " W"
                + (reportedMaxWatts is int r ? ", report of " + r.ToString(System.Globalization.CultureInfo.InvariantCulture) + " W not lower" : ""));
        }

        /// <summary>The scale with no model known: 100 W, a setting of N is N watts.</summary>
        public static PowerScale Standard => new(StandardPaCeilingWatts, "model 100 W");

        /// <summary>The setting, 0 to 100, that holds at most <paramref name="watts"/>; rounded down.</summary>
        public int UnitsFor(int watts)
        {
            if (watts <= 0 || MaxWatts <= 0) return 0;
            long units = (long)watts * 100 / MaxWatts;
            return (int)Math.Min(100, units);
        }

        /// <summary>The nominal watts a setting of <paramref name="units"/> gives.</summary>
        public double WattsAt(int units) => Math.Max(0, units) * (double)MaxWatts / 100.0;
    }
}
