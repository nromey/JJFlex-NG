#nullable enable

namespace Radios
{
    /// <summary>
    /// The two limits an operator meets in a power field (the transmit power caps
    /// design, section 4.2): the radio's floor (<see cref="RadioPowerFloor"/>) and the
    /// power ceiling that applies now (<see cref="PowerCeiling"/>). One place for
    /// both, because a field has ONE typed-value refusal: a second assigner would
    /// silently replace the first, and the floor's refusal must survive the
    /// ceiling's. Pure, so it is tested without a window.
    /// </summary>
    /// <remarks>
    /// <para>Everything here is in the field's own units, the 0 to 100 setting
    /// (<see cref="PowerScale"/>): on an Aurora that is a percentage of 500 W, and
    /// the ceiling's <see cref="PowerCeiling.Units"/> are already in it.</para>
    /// <para>The floor wins where the two cross (a cap under what the radio can run
    /// at): the field stops at the floor, as the hold does.</para>
    /// </remarks>
    public static class PowerFieldLimits
    {
        /// <summary>The highest setting an operator can reach: the ceiling's units, or
        /// no limit (<see cref="int.MaxValue"/>) when none applies.</summary>
        public static int Highest(PowerCeiling? ceiling) =>
            ceiling is { Applies: true } c ? c.Units : int.MaxValue;

        /// <summary>
        /// A typed value: the floor's refusal first, then the ceiling's; null takes it.
        /// </summary>
        public static string? TypedRefusal(string? model, PowerCeiling? ceiling, PowerScale scale, int typed) =>
            RadioPowerFloor.TypedPowerRefusal(model, typed) ?? CeilingRefusal(ceiling, scale, typed);

        /// <summary>The ceiling's refusal of a typed value above it, naming the figure
        /// and where it is set; null when the value is not above it.</summary>
        public static string? CeilingRefusal(PowerCeiling? ceiling, PowerScale scale, int typed)
        {
            if (ceiling is not { Applies: true } c || !c.IsExceededBy(typed)) return null;
            string watts = TransmitHoldSentences.Watts(c.Units, scale);
            string place = TransmitHoldSentences.PlaceWords(c);
            if (c.Reason == PowerCeilingReason.DummyLoad)
                return Lexicon.Get("audio.transmit_hold.field_refused_dummy_load", ("watts", watts));
            if (c.AtFloor)
                return Lexicon.Get("audio.transmit_hold.field_refused_floor", ("watts", watts), ("place", place));
            return Lexicon.Get(c.IsSixtyMeter ? "audio.transmit_hold.field_refused" : "audio.transmit_hold.field_refused_rule",
                ("watts", watts), ("place", place));
        }

        /// <summary>Why a field stops at its ceiling, as a clause for the field's own
        /// sentence ("the limit for the 60 meter segment"); null with no ceiling.</summary>
        public static string? CeilingReason(PowerCeiling? ceiling)
        {
            if (ceiling is not { Applies: true } c) return null;
            if (c.Reason == PowerCeilingReason.DummyLoad) return Lexicon.Get("audio.transmit_hold.field_reason_dummy_load");
            return Lexicon.Get("audio.transmit_hold.field_reason_place", ("place", TransmitHoldSentences.PlaceWords(c)));
        }
    }
}
