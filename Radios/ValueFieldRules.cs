#nullable enable
using System;

namespace Radios
{
    /// <summary>
    /// What an operator's press does to a value field, and what the field
    /// calls its unit. Pure, because the control itself cannot be built on a
    /// live desk.
    /// </summary>
    /// <summary>What became of a number typed into a value field.</summary>
    public enum TypedEntry
    {
        /// <summary>The value set is the value typed.</summary>
        Taken,

        /// <summary>A value was set, but not the one typed: it was past an end of the range.</summary>
        Clamped,

        /// <summary>The field's owner refused it; the field keeps the value it had.</summary>
        Refused,

        /// <summary>It was not a number.</summary>
        NotANumber,
    }

    public static class ValueFieldRules
    {
        /// <summary>
        /// Judge a typed number. Every field goes on clamping as it always has;
        /// the answer exists for a press that would act on the value at once,
        /// which must not go on with a number the operator did not type.
        /// </summary>
        /// <param name="parsed">The text read as a number.</param>
        /// <param name="typed">The number, signed.</param>
        /// <param name="min">The field's minimum.</param>
        /// <param name="max">The field's maximum.</param>
        /// <param name="refusal">The owner's refusal, asked before any clamp; null when it has none.</param>
        /// <param name="value">The value to set, for Taken and Clamped.</param>
        /// <param name="refused">The sentence, for Refused.</param>
        /// <param name="ceiling">The highest an OPERATOR can reach (the transmit power
        /// caps, #1161); null is the field's maximum. The owner's refusal is asked
        /// first and normally names it; with no refusal a value above it clamps to it,
        /// so a field with a ceiling never takes a number past it.</param>
        public static TypedEntry Judge(bool parsed, int typed, int min, int max, Func<int, string?>? refusal,
            out int value, out string? refused, int? ceiling = null)
        {
            value = typed;
            refused = null;
            if (!parsed) return TypedEntry.NotANumber;
            refused = refusal?.Invoke(typed);
            if (refused != null) return TypedEntry.Refused;
            int highest = ceiling is int c ? Math.Max(min, Math.Min(max, c)) : max;
            value = Math.Clamp(typed, min, highest);
            return value == typed ? TypedEntry.Taken : TypedEntry.Clamped;
        }

        /// <summary>
        /// Where an arrow or Page key lands. <paramref name="floor"/> is the
        /// lowest an OPERATOR can reach, which can sit above the lowest the
        /// field can DISPLAY: a radio can report a value under the floor, and
        /// the field shows it. A press down from there stays put, so nothing is
        /// written to the radio because of what it reads.
        /// </summary>
        /// <remarks><paramref name="ceiling"/> is the same at the top (the transmit
        /// power caps, #1161): the highest an operator can reach, which can sit
        /// below the field's maximum. A radio can report more than the ceiling, and
        /// a press up from there stays put; a press down lands on the ceiling. The
        /// floor wins where the two cross.</remarks>
        public static int Adjusted(int value, int delta, int min, int max, int floor, int ceiling = int.MaxValue)
        {
            int lowest = Math.Max(min, floor);
            int highest = Math.Max(lowest, Math.Min(max, ceiling));
            if (delta < 0 && value <= lowest) return value;
            if (delta > 0 && value >= highest) return value;
            return Math.Clamp(value + delta, lowest, highest);
        }

        /// <summary>
        /// Whether a field at its operator ceiling says why (the transmit power caps):
        /// at or above a ceiling under the field's own maximum. A range collapsed to
        /// one value (Dummy Load mode at zero, or a 6300 held at its 1 watt floor) says
        /// it too, though that value is also the lowest (repair round 2, item 6).
        /// </summary>
        public static bool SaysCeilingReason(int value, int lowest, int highest, int max) =>
            value >= highest && highest < max && (value > lowest || lowest == highest);

        /// <summary>
        /// The unit as it reads after this value: "1 watt", "5 watts". A value
        /// that shows decimals keeps the plural ("1.00 watts"), and a unit that
        /// is not a plural word does not change: "dB", "dBm", "dBFS", "percent",
        /// "hertz". Lower case and more than two letters is what tells a word
        /// from a symbol, so "ms" stays "ms".
        /// </summary>
        public static string UnitFor(string formattedValue, string unit)
        {
            if (formattedValue is not ("1" or "-1")) return unit;
            if (unit.Length <= 2 || !unit.EndsWith('s')) return unit;
            foreach (char c in unit) if (!char.IsLower(c)) return unit;
            return unit.Substring(0, unit.Length - 1);
        }
    }
}
