#nullable enable
using System;
using System.Globalization;

namespace Radios
{
    /// <summary>The band a power setting is said on, as far as its watts depend on it.</summary>
    public enum PowerWordsBand
    {
        /// <summary>No frequency, or one outside the bands below: on an Aurora the watts
        /// a setting gives are not known there.</summary>
        Unknown = 0,
        /// <summary>160 to 10 meters, 1.8 to 29.7 MHz.</summary>
        Hf,
        /// <summary>6 meters, 50 to 54 MHz.</summary>
        SixMeters,
    }

    /// <summary>
    /// What a 0 to 100 power setting is in watts, FOR WORDS: a sentence, an audit or
    /// trace line, an export, a record's display. Never read by a gate, a cap or the
    /// hold, which use <see cref="PowerScale"/> (junk box batch 34 lane B, repair
    /// round 9).
    /// </summary>
    /// <param name="MaxWatts">The watts a setting of 100 gives on the band said, or
    /// null when that is not known; then a setting is said as a percent and never as
    /// watts.</param>
    /// <param name="Source">Where the figure came from, for the trace and the record.</param>
    /// <remarks>
    /// <para><b>Why beside <see cref="PowerScale"/> and not inside it.</b>
    /// <see cref="PowerScale"/> is the caps' conversion, and for a cap it is right to
    /// assume an Aurora's HF maximum everywhere: a larger maximum gives fewer units, the
    /// safe direction for a limit. For a sentence that assumption is false on 6 meters,
    /// where an Aurora's maximum is 200 W, so a setting of 20 there is about 40 W, not
    /// 100 (both Codex re-checks of round 8). <see cref="PowerScale"/> is left untouched:
    /// Sprint 49 carries a word-for-word copy of it.</para>
    /// <para><b>The figures.</b> On a FLEX-6000 or FLEX-8000, 100 W on every band, so a
    /// setting of N is N watts wherever the radio is. On an Aurora (an <c>AU-</c>
    /// model) the setting is a percentage of the BAND's maximum: 500 W from 160 to
    /// 10 meters and 200 W on 6 meters (FlexRadio's Aurora User Guide, sections 14.9
    /// and 15.5; recorded on #1161 on 2026-12-12).</para>
    /// <para><b>When the radio's report and the recorded figure differ, the larger is
    /// said.</b> The radio reports its maximum as <c>max_internal_pa_power</c>, in
    /// transmit status on an AU-510 and in slice status on an 8600. A report counts only
    /// for the band it was taken on (<see cref="BandOf"/> of the transmit slice, or of
    /// the reporting slice, when it arrived), and like the caps' rule a report may only
    /// RAISE the recorded figure. Two reasons. Which band a report belongs to is read
    /// from the slice's frequency as the report is parsed, and FlexLib does not promise
    /// the frequency is parsed first, so a lower report can belong to the band just
    /// left. And of the two wrong figures, saying more watts than the radio gives is the
    /// safe one before the Fix tool's consent question; saying fewer is the one that
    /// lets an operator agree to more power than they think. The recorded figure is the
    /// manufacturer's own; a report above it is taken as the radio's word.</para>
    /// <para><b>When the band is not known, say less rather than guess.</b> On an Aurora
    /// with no transmit slice of ours, a frequency of 0, or one outside both bands, the
    /// setting is said as a percent (it IS a percentage of the band's maximum) and never
    /// as watts. On a 100 W radio the band does not matter, so the setting is still said
    /// as its own watts.</para>
    /// </remarks>
    public readonly record struct PowerWordsScale(int? MaxWatts, string Source)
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

        /// <summary>A 100 W radio, or no model known: a setting of N is N watts.</summary>
        public static PowerWordsScale Standard =>
            new(PowerScale.StandardPaCeilingWatts, "model 100 W");

        /// <summary>The watts are not known (<paramref name="why"/>): say the setting as a percent.</summary>
        public static PowerWordsScale Unknown(string why) => new(null, why ?? "not known");

        /// <summary>The scale could not be read (a read threw): the watts are not known.
        /// One home for the words, so every guard says the same thing.</summary>
        public static PowerWordsScale NotReadable => Unknown("the power scale could not be read");

        /// <summary>Whether the watts a setting gives are known.</summary>
        public bool Known => MaxWatts is int m && m > 0;

        /// <summary>The nominal watts a setting of <paramref name="setting"/> (0 to 100)
        /// gives, or null when they are not known.</summary>
        public double? WattsAt(int setting) =>
            MaxWatts is int m && m > 0 ? Math.Max(0, setting) * (double)m / 100.0 : null;

        /// <summary>The band of <paramref name="hz"/>, as far as the watts depend on it.</summary>
        public static PowerWordsBand BandOf(ulong? hz)
        {
            if (hz is not ulong f || f == 0UL) return PowerWordsBand.Unknown;
            if (f >= HfLowHz && f <= HfHighHz) return PowerWordsBand.Hf;
            if (f >= SixMeterLowHz && f <= SixMeterHighHz) return PowerWordsBand.SixMeters;
            return PowerWordsBand.Unknown;
        }

        /// <summary>
        /// The words scale for <paramref name="model"/> at <paramref name="hz"/>, with the
        /// radio's last report taken on that same band, if any (else null). Pure.
        /// </summary>
        public static PowerWordsScale For(string? model, ulong? hz, int? reportedForThatBand)
        {
            PowerWordsBand band = BandOf(hz);
            bool aurora = PowerScale.IsAurora(model);
            int? figure = !aurora
                ? PowerScale.StandardPaCeilingWatts
                : band switch
                {
                    PowerWordsBand.Hf => PowerScale.AuroraPaCeilingWatts,
                    PowerWordsBand.SixMeters => AuroraSixMeterPaCeilingWatts,
                    _ => null,
                };
            if (figure is not int recorded)
                return Unknown("Aurora, transmit band not known");

            string where = band switch
            {
                PowerWordsBand.Hf => " on HF",
                PowerWordsBand.SixMeters => " on 6 m",
                _ => "",
            };
            // A report taken on an unknown band belongs to no band, so it is not used.
            int? report = band == PowerWordsBand.Unknown ? null : reportedForThatBand;
            if (report is int r && r > recorded)
                return new PowerWordsScale(r, "reported " + W(r) + where);
            return new PowerWordsScale(recorded, (aurora ? "Aurora " : "model ") + W(recorded) + where
                + (report is int lower && lower > 0 ? ", report of " + W(lower) + " not higher" : ""));
        }

        private static string W(int watts) => watts.ToString(CultureInfo.InvariantCulture) + " W";
    }
}
