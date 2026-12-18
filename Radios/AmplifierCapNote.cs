#nullable enable

namespace Radios
{
    /// <summary>
    /// The once-per-connection note that a power limit holds the radio's own
    /// output, which drives an external amplifier, and never the amplifier's
    /// output (#1161 lane B, B2 piece 7). Pure: whether a ceiling calls for it,
    /// and its words. <see cref="FlexBase"/> decides when, once per connection,
    /// from the radio's amplifier list.
    /// </summary>
    /// <remarks>
    /// Drive curves for an amplifier (#195) are a separate, undesigned piece of
    /// work: this note says what the limit does not cover, and changes nothing.
    /// </remarks>
    public static class AmplifierCapNote
    {
        /// <summary>A place's limit applies now. Never Dummy Load mode, which holds
        /// the radio at zero, so the amplifier has nothing to drive it.</summary>
        public static bool Applies(PowerCeiling ceiling) =>
            ceiling.Applies && ceiling.Reason != PowerCeilingReason.DummyLoad;

        /// <summary>The note, naming the place whose limit applies. DRAFT words.</summary>
        public static string Sentence(PowerCeiling ceiling) =>
            Lexicon.Get("audio.transmit_hold.amplifier_note", ("place", TransmitHoldSentences.PlaceWords(ceiling)));
    }
}
