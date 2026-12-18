#nullable enable
using System;

namespace Radios
{
    /// <summary>
    /// The power a radio's maker publishes for it, by band: the one home for the
    /// figures a power SETTING is turned into watts with, for the words
    /// (<see cref="PowerWordsScale"/>) and for the Fix tool's 10 watt antenna limit
    /// (junk box batch 34 lane B, repair round 10). Pure; nothing the radio reports
    /// changes them.
    /// </summary>
    /// <remarks>
    /// <para><b>The figures.</b> On a FLEX-6000 or FLEX-8000, 100 W on every band, so a
    /// setting of N is N watts wherever the radio is. On an Aurora (an <c>AU-</c>
    /// model) the setting is a percentage of the BAND's maximum: 500 W from 160 to
    /// 10 meters and 200 W on 6 meters (FlexRadio's Aurora User Guide, sections 14.9,
    /// 15.5 and 7.2). Ruled by Noel 2026-12-17: the published figures only.</para>
    /// <para><b>Why the radio's own report is not used.</b> The radio reports a maximum
    /// as <c>max_internal_pa_power</c>, but which band a report belongs to can only be
    /// read from a slice's frequency as the report is parsed, and FlexLib does not
    /// promise the frequency is parsed first; round 9 filed reports by band and a report
    /// could land on the band just left. The caps' own scale (<see cref="PowerScale"/>)
    /// still takes a report, which only ever gives a cap fewer units.</para>
    /// <para><b>AM.</b> These are the maximum OUTPUT on the band, which in AM is the
    /// peak, four times the carrier: the guide gives an Aurora's AM output as 125 W on
    /// HF and 50 W on 6 meters, a quarter of these. What a setting gives in AM is not
    /// established on an Aurora (on the bench 8600 the setting is rescaled to the AM
    /// carrier, register #608), so the words say a setting in AM as a percent
    /// (<see cref="PowerWordsScale.For"/>), and a limit compares with these figures,
    /// the larger, which refuses more.</para>
    /// </remarks>
    public static class PublishedPowerFigures
    {
        /// <summary>An Aurora's maximum on 6 meters, in watts (the guide; #1161).</summary>
        public const int AuroraSixMeterPaCeilingWatts = 200;

        /// <summary>The lowest frequency of 160 meters, in Hz.</summary>
        public const ulong HfLowHz = 1_800_000UL;

        /// <summary>The highest frequency of 10 meters, in Hz.</summary>
        public const ulong HfHighHz = 29_700_000UL;

        /// <summary>The lowest frequency of 6 meters, in Hz.</summary>
        public const ulong SixMeterLowHz = 50_000_000UL;

        /// <summary>The highest frequency of 6 meters, in Hz.</summary>
        public const ulong SixMeterHighHz = 54_000_000UL;

        /// <summary>The band of <paramref name="hz"/>, as far as the watts depend on it.</summary>
        public static PowerWordsBand BandOf(ulong? hz)
        {
            if (hz is not ulong f || f == 0UL) return PowerWordsBand.Unknown;
            if (f >= HfLowHz && f <= HfHighHz) return PowerWordsBand.Hf;
            if (f >= SixMeterLowHz && f <= SixMeterHighHz) return PowerWordsBand.SixMeters;
            return PowerWordsBand.Unknown;
        }

        /// <summary>
        /// What a power <paramref name="setting"/> (0 to 100) is in watts at
        /// <paramref name="hz"/>, FOR THE FIX TOOL'S 10 WATT LIMIT (ruled by Noel
        /// 2026-12-17, night question J7, "yes": the limit means 10 W on every radio).
        /// On a 100 W radio the setting itself, as before. On an Aurora the setting's
        /// share of the published figure for the band, rounded up: 500 W on HF, 200 W
        /// on 6 meters, and where the band is not known the larger, 500 W. In AM it
        /// is the same figure, never the smaller published AM output (125 W on HF,
        /// 50 W on 6 meters), whose scale is not established: either way the limit
        /// refuses more, never less. Never below the setting itself; a setting that
        /// could not be read (below 0) is returned as it is.
        /// </summary>
        public static int WattsForTheLowPowerLimit(string? model, ulong? hz, int setting)
        {
            if (setting < 0 || !PowerScale.IsAurora(model)) return setting;
            int most = MaxWattsAt(model, hz) ?? PowerScale.AuroraPaCeilingWatts;
            long watts = ((long)setting * most + 99) / 100;
            return (int)Math.Max(setting, Math.Min(watts, int.MaxValue));
        }

        /// <summary>
        /// The published maximum output of <paramref name="model"/> at
        /// <paramref name="hz"/>, in watts: 100 on a 100 W radio (or no model known),
        /// anywhere; on an Aurora 500 on HF and 200 on 6 meters, and null where the band
        /// is not known.
        /// </summary>
        public static int? MaxWattsAt(string? model, ulong? hz)
        {
            if (!PowerScale.IsAurora(model)) return PowerScale.StandardPaCeilingWatts;
            return BandOf(hz) switch
            {
                PowerWordsBand.Hf => PowerScale.AuroraPaCeilingWatts,
                PowerWordsBand.SixMeters => AuroraSixMeterPaCeilingWatts,
                _ => null,
            };
        }
    }
}
