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
    /// <para><b>The figures</b> are the maker's published ones, by band, from
    /// <see cref="PublishedPowerFigures"/>: on a FLEX-6000 or FLEX-8000 a setting of N
    /// is N watts anywhere; on an Aurora it is a percentage of 500 W from 160 to
    /// 10 meters and of 200 W on 6 meters. The radio's own <c>max_internal_pa_power</c>
    /// report does not feed the words at all (repair round 10, ruled by Noel 2026-12-17):
    /// round 9 filed reports under the band the transmit slice was on as they arrived,
    /// and FlexLib does not promise the slice's frequency is parsed first, so a report
    /// could raise the words on the band just left.</para>
    /// <para><b>When the band is not known, say less rather than guess.</b> On an Aurora
    /// with no transmit slice of ours, a frequency of 0, or one outside both bands, the
    /// setting is said as a percent (it IS a percentage of the band's maximum) and never
    /// as watts. On a 100 W radio the band does not matter, so the setting is still said
    /// as its own watts.</para>
    /// </remarks>
    public readonly record struct PowerWordsScale(int? MaxWatts, string Source)
    {
        /// <summary>An Aurora's maximum on 6 meters, in watts (<see cref="PublishedPowerFigures"/>).</summary>
        public const int AuroraSixMeterPaCeilingWatts = PublishedPowerFigures.AuroraSixMeterPaCeilingWatts;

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

        /// <summary>The band of <paramref name="hz"/>, as far as the watts depend on it
        /// (<see cref="PublishedPowerFigures.BandOf"/>).</summary>
        public static PowerWordsBand BandOf(ulong? hz) => PublishedPowerFigures.BandOf(hz);

        /// <summary>
        /// The words scale for <paramref name="model"/> at <paramref name="hz"/> in
        /// <paramref name="mode"/>: the published figure for that band
        /// (<see cref="PublishedPowerFigures.MaxWattsAt"/>), or not known on an Aurora
        /// whose band is not known, whose mode is in the AM family, or whose mode is not
        /// known. Pure.
        /// </summary>
        /// <remarks>
        /// <b>AM on an Aurora (repair round 10, repair 2).</b> The published figures are
        /// the band's maximum output, which in AM is the peak: the guide gives an Aurora's
        /// AM output as 125 W on HF and 50 W on 6 meters. How a setting maps onto that is
        /// not established on an Aurora; on the bench 8600 the setting is rescaled to the
        /// AM carrier (100 gives about 21 W, register #608). A watts figure from 500 W would
        /// claim four times the carrier, and one from 125 W would be a guess at a scale
        /// nobody has measured, so in AM, SAM, AME and DSB an Aurora's setting is said as a
        /// percent, which claims no watts. The same where the mode is not known, since it
        /// could be AM. A 100 W radio is unchanged: there a setting is still said as its own
        /// watts, as every round has said it.
        /// </remarks>
        public static PowerWordsScale For(string? model, ulong? hz, string? mode)
        {
            PowerWordsBand band = BandOf(hz);
            if (PublishedPowerFigures.MaxWattsAt(model, hz) is not int figure)
                return Unknown("Aurora, transmit band not known");
            if (PowerScale.IsAurora(model) && string.IsNullOrWhiteSpace(mode))
                return Unknown("Aurora, transmit mode not known");
            if (PowerScale.IsAurora(model) && IsAmFamily(mode))
                return Unknown("Aurora in " + mode!.Trim().ToUpperInvariant() + ", AM output scale not established");
            string where = band switch
            {
                PowerWordsBand.Hf => " on HF",
                PowerWordsBand.SixMeters => " on 6 m",
                _ => "",
            };
            return new PowerWordsScale(figure, (PowerScale.IsAurora(model) ? "Aurora " : "model ") + W(figure) + where);
        }

        /// <summary>The modes whose carrier makes their output scale differ from the
        /// band's peak, as FlexLib names them: AM, SAM (transmits AM), AME and DSB, the
        /// AM family the transmit rules already judge together.</summary>
        public static bool IsAmFamily(string? mode) =>
            (mode ?? "").Trim().ToUpperInvariant() is "AM" or "SAM" or "AME" or "DSB";

        private static string W(int watts) => watts.ToString(CultureInfo.InvariantCulture) + " W";
    }
}
