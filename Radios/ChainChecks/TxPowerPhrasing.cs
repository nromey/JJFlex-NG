using System;
using System.Globalization;

namespace Radios.ChainChecks
{
    /// <summary>
    /// The one place JJ Flexible puts a unit on the radio's transmit power
    /// SETTING.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>#444.</b> One number — FlexLib's <c>Radio.RFPower</c>, read through
    /// <c>FlexBase.XmitPower</c> — was rendered three ways in one Fixer report:
    /// <i>"at 10 watts into ANT1"</i> in the stage sentence, <i>"RF power: 10
    /// watts"</i> in the settings fingerprint, and <i>"Transmit power setting:
    /// 10 percent"</i> in the readings block. On a hundred-watt radio all three
    /// are the same digits, so nothing looked wrong and nothing ever would —
    /// until somebody ran an amplifier, a transverter, or a radio whose maximum
    /// is not a hundred.
    /// </para>
    /// <para>
    /// <b>This class does not settle watts against percent, and must not be read
    /// as having settled it.</b> FlexLib documents <c>RFPower</c>,
    /// <c>TunePower</c> AND <c>AMCarrierLevel</c> as watts on a nought-to-a-
    /// hundred scale, which is exactly what a percentage would look like, and
    /// #426 is the same ambiguity in the AM carrier. That question is answered
    /// on the bench with a wattmeter, for all three together — not from a vendor
    /// comment, and not here. What this class fixes is the contradiction: one
    /// value, one unit word, one home to change when the bench answers.
    /// </para>
    /// <para>
    /// <b>Why watts and not percent.</b> Not because watts was proved right —
    /// it was not. Because every other surface in the app already says watts
    /// (the Power dialog, the profile report, the settings fingerprint, the
    /// stage sentences) and exactly one said percent. Changing the outlier
    /// leaves the app with one vocabulary and one open question; changing the
    /// majority would have invented a second vocabulary while leaving the same
    /// question open.
    /// </para>
    /// <para>
    /// <b>It lives in <c>Radios.ChainChecks</c> because everything that needs it
    /// can already reach here.</b> <c>TxChainFacts</c> is in this namespace,
    /// <c>Radios.Fixer.TransmitStageSet</c> already calls
    /// <c>ChainChecks.StationConditions</c>, and <c>Radios.FixerEvidence</c> has
    /// no boundary against it. A fourth consumer should call this rather than
    /// grow a fourth literal — <c>TransmitPowerUnitAgreementTests</c> is what
    /// notices when one does.
    /// </para>
    /// </remarks>
    public static class TxPowerPhrasing
    {
        /// <summary>
        /// The unit word for the transmit power setting, for a caller that
        /// supplies its own number formatting — above all
        /// <see cref="DiagnosticFact.Measure"/>, which takes units separately so
        /// that a rule writing <c>{rf-power-setting}</c> gets them too.
        /// </summary>
        public const string SettingUnits = "watts";

        /// <summary>
        /// The transmit power setting as an operator reads it: the number and
        /// its unit, singular at one.
        /// </summary>
        /// <remarks>
        /// The singular matters more than it looks. These sentences are read
        /// aloud, and "at 1 watts into ANT1" is the kind of stumble that makes a
        /// listener stop trusting the rest of the sentence.
        /// </remarks>
        public static string Setting(int value)
            => value.ToString(CultureInfo.InvariantCulture) + (value == 1 ? " watt" : " " + SettingUnits);

        // ---- The setting in the watts it gives where it is used (junk box batch 34 lane B, rounds 8 and 9) ----
        //
        // The 0 to 100 setting is watts only where a setting of 100 is 100 W. On
        // an Aurora it is a percentage of the BAND's maximum: 500 W on HF (ruled by
        // Noel 2026-12-12, question 8, and the research since), so a setting of 20
        // there is about 100 W, and 200 W on 6 meters, so the same 20 is about 40 W
        // (repair round 9: round 8 said the HF figure on 6 meters too). Every
        // sentence and record that says a power SETTING says it through these, with
        // a PowerWordsScale for the band it is used on: the transmit slice's for a
        // live sentence, a memory's own frequency for a memory. Where the band is not
        // known on an Aurora, the setting is said as a percent and never as watts.
        // Setting(int) above is for a figure that is ALREADY watts. No gate, cap or
        // hold reads anything here: these are words only.

        /// <summary>The unit word for a power setting whose watts are not known: it is a
        /// percentage of the band's maximum on every radio this app drives.</summary>
        public const string PercentUnits = "percent";

        /// <summary>
        /// The nominal watts a power <paramref name="setting"/> (0 to 100) gives on
        /// <paramref name="scale"/>, or null when they are not known.
        /// </summary>
        public static double? NominalWatts(int setting, PowerWordsScale scale) => scale.WattsAt(setting);

        /// <summary>
        /// A power SETTING as an operator hears it: the watts it nominally gives where
        /// it is used, singular at one. "20 watts" on a 100 W radio, "100 watts" for the
        /// same setting on an Aurora on HF, "40 watts" on an Aurora on 6 meters, and
        /// "20 percent" on an Aurora whose band is not known.
        /// </summary>
        public static string Setting(int setting, PowerWordsScale scale) =>
            scale.WattsAt(setting) is double w ? Watts(w) : Percent(setting);

        /// <summary>Watts in words, singular at one: "100 watts", "1 watt", "5.5 watts".</summary>
        public static string Watts(double watts)
        {
            string n = Number(watts);
            return n + (n == "1" ? " watt" : " " + SettingUnits);
        }

        /// <summary>A setting as the percentage it is: "20 percent".</summary>
        public static string Percent(int setting) =>
            setting.ToString(CultureInfo.InvariantCulture) + " " + PercentUnits;

        /// <summary>
        /// A power SETTING for a trace or an audit line: "20 W" where the setting is
        /// watts, "100 W (setting 20)" where it is not, and "setting 20 of 100 (watts
        /// not known: ...)" where the band is not known, so the record keeps both the
        /// watts and the number the radio holds, and never guesses the watts.
        /// </summary>
        public static string ForTheRecord(int setting, PowerWordsScale scale)
        {
            string s = setting.ToString(CultureInfo.InvariantCulture);
            if (scale.WattsAt(setting) is not double w)
                return "setting " + s + " of 100 (watts not known: " + scale.Source + ")";
            string watts = Number(w) + " W";
            return SettingIsWatts(setting, scale) ? watts : watts + " (setting " + s + ")";
        }

        /// <summary>
        /// A power SETTING for a file a person, or a parser, may set a radio from
        /// again (the settings exports): "20 watts" where the setting is watts,
        /// "setting 20 of 100, 100 watts" where it is not, and "setting 20 of 100"
        /// where the band is not known. The SETTING comes first there on purpose: the
        /// radio's own control takes the setting, and a reader that took the first
        /// number as the value to put back must get 20, not 100, which on an Aurora
        /// would ask for five times the power.
        /// </summary>
        public static string ForTheExport(int setting, PowerWordsScale scale)
        {
            string ofHundred = "setting " + setting.ToString(CultureInfo.InvariantCulture) + " of 100";
            if (scale.WattsAt(setting) is not double w) return ofHundred;
            return SettingIsWatts(setting, scale) ? Watts(w) : ofHundred + ", " + Watts(w);
        }

        /// <summary>The number a diagnostic fact carries for a power setting: the watts
        /// it gives, or the setting itself where they are not known (with
        /// <see cref="FactUnits"/>). Zero is zero on either, so a rule's "above 0" guard
        /// reads the same.</summary>
        public static double FactValue(int setting, PowerWordsScale scale) =>
            scale.WattsAt(setting) ?? setting;

        /// <summary>The unit word beside <see cref="FactValue"/>: watts, or percent where the
        /// watts are not known.</summary>
        public static string FactUnits(PowerWordsScale scale) => scale.Known ? SettingUnits : PercentUnits;

        /// <summary>Whether <paramref name="setting"/> reads as the same number of watts on
        /// <paramref name="scale"/> (every setting on a 100 W radio; only 0 on an Aurora;
        /// never where the watts are not known).</summary>
        public static bool SettingIsWatts(int setting, PowerWordsScale scale) =>
            scale.WattsAt(setting) is double w && Math.Abs(w - setting) < 0.0005;

        /// <summary>Whole watts as a whole number, anything else to a tenth.</summary>
        private static string Number(double watts) =>
            Math.Abs(watts - Math.Round(watts)) < 0.0005
                ? ((long)Math.Round(watts)).ToString(CultureInfo.InvariantCulture)
                : watts.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
