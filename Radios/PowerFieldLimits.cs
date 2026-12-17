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
        /// <paramref name="confirmed"/> is the power the radio itself last reported or
        /// accepted, and <paramref name="mayBeAt"/> the highest it may be at counting
        /// writes not yet answered (<c>FlexBase.PowerTheRadioConfirmed</c> and
        /// <c>PowerTheRadioMayBeAt</c>); never the field's own display.
        /// </summary>
        public static string? TypedRefusal(string? model, PowerCeiling? ceiling, PowerScale scale, int typed,
            int? confirmed = null, int? mayBeAt = null) =>
            RadioPowerFloor.TypedPowerRefusal(model, typed) ?? CeilingRefusal(ceiling, scale, typed, confirmed, mayBeAt);

        /// <summary>The ceiling's refusal of a typed value above it, naming the figure
        /// and where it is set; null when the value is not above it.</summary>
        /// <remarks>Says the power is HELD only on the radio's word (repair round 3,
        /// item 3): the radio reported or accepted a power at or under the limit, and
        /// no write of ours that may raise it is still out. Above the limit it says
        /// the limit and the power the radio is really at (repair round 2, item 6);
        /// with no word yet, or a raise still unanswered, it says the limit and
        /// claims nothing. Until this, the field's own display was read, which an
        /// ordinary write moves the moment it is sent, so an unanswered write said
        /// "held" while the radio still reported more.</remarks>
        public static string? CeilingRefusal(PowerCeiling? ceiling, PowerScale scale, int typed, int? confirmed = null,
            int? mayBeAt = null)
        {
            if (ceiling is not { Applies: true } c || !c.IsExceededBy(typed)) return null;
            // The limit in words never promises that nothing goes out (repair round
            // 4, item 2): only the held form, on the radio's own word of zero, says so.
            string limit = TransmitHoldSentences.LimitWatts(c.Units, scale);
            string place = TransmitHoldSentences.PlaceWords(c);
            bool holdForm = c.Reason == PowerCeilingReason.DummyLoad || c.AtFloor;
            if (holdForm && confirmed is int now && c.IsExceededBy(now))
                return c.Reason == PowerCeilingReason.DummyLoad
                    ? Lexicon.Get("audio.transmit_hold.field_refused_dummy_load_not_held",
                        ("watts", limit), ("actual", TransmitHoldSentences.Watts(now, scale)))
                    : Lexicon.Get("audio.transmit_hold.field_refused_floor_not_held",
                        ("watts", limit), ("place", place), ("actual", TransmitHoldSentences.Watts(now, scale)));
            // Held means the radio said it is AT the limit (repair round 4, item 2): a
            // last word under it (a 6300's test zero) with the floor's put-back not
            // yet answered is not "held at 1 watt".
            bool held = confirmed is int word && word == c.Units && !(mayBeAt is int may && c.IsExceededBy(may));
            if (holdForm && !held)
                return c.Reason == PowerCeilingReason.DummyLoad
                    ? Lexicon.Get("audio.transmit_hold.field_refused_dummy_load_unconfirmed", ("watts", limit))
                    : Lexicon.Get("audio.transmit_hold.field_refused_floor_unconfirmed", ("watts", limit), ("place", place));
            // Held: the radio's word is the limit, so zero may be said as zero.
            string heldAt = TransmitHoldSentences.Watts(c.Units, scale);
            if (c.Reason == PowerCeilingReason.DummyLoad)
                return Lexicon.Get("audio.transmit_hold.field_refused_dummy_load", ("watts", heldAt));
            if (c.AtFloor)
                return Lexicon.Get("audio.transmit_hold.field_refused_floor", ("watts", heldAt), ("place", place));
            return Lexicon.Get(c.IsSixtyMeter ? "audio.transmit_hold.field_refused" : "audio.transmit_hold.field_refused_rule",
                ("watts", limit), ("place", place));
        }

        /// <summary>A 60 m figure in words for Settings' receipt: "9 watts", "1 watt",
        /// or "no limit" when the box is empty.</summary>
        public static string FigureWords(int? watts) => watts is int w
            ? TransmitHoldSentences.LimitWatts(w, PowerScale.Standard)
            : Lexicon.Get("settings.profile.sixty_power_no_limit");

        /// <summary>
        /// The design's sentence for a figure saved under what the rig can run at
        /// (a FLEX-6300 cannot run below 1 W): the limit there becomes the floor, and
        /// the receipt says so when the figure is saved. Null when no figure is under
        /// the floor.
        /// </summary>
        /// <remarks>Said as a limit, never as a power the radio is held at (repair round
        /// 5, item 4): it is worked out from the model and the figures alone, and no
        /// radio has said anything when the figure is saved.</remarks>
        public static string? BelowFloorNote(string? model, PowerCeilingFigures figures)
        {
            int floor = RadioPowerFloor.Watts(model);
            if (floor <= 0) return null;
            bool under = figures.ChannelWatts < floor || figures.SegmentWatts < floor;
            return under
                ? Lexicon.Get("settings.profile.sixty_power_below_floor", ("floor", TransmitHoldSentences.LimitWatts(floor, PowerScale.Standard)))
                : null;
        }

        /// <summary>Why a field stops at its ceiling, as a clause for the field's own
        /// sentence ("the limit for the 60 meter segment"); null with no ceiling.</summary>
        /// <remarks>The clause names the ceiling, because the field says it after
        /// "above" too (repair round 3, item 3): "above held there by Dummy Load
        /// mode" named no limit at all.</remarks>
        public static string? CeilingReason(PowerCeiling? ceiling, PowerScale? scale = null)
        {
            if (ceiling is not { Applies: true } c) return null;
            if (c.Reason == PowerCeilingReason.DummyLoad)
                return Lexicon.Get("audio.transmit_hold.field_reason_dummy_load",
                    ("watts", TransmitHoldSentences.LimitWatts(c.Units, scale ?? PowerScale.Standard)));
            return Lexicon.Get("audio.transmit_hold.field_reason_place", ("place", TransmitHoldSentences.PlaceWords(c)));
        }
    }
}
