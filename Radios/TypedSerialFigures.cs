#nullable enable

namespace Radios
{
    /// <summary>
    /// The 60 m figures a radio typed into Settings' per-radio picker gets (#1161,
    /// repair round 2, item 12). The boxes keep showing the radio that was selected
    /// while a new serial is typed, so they are that radio's figures, not the new
    /// one's: the new radio starts at its own (as saved, or the defaults for a radio
    /// never seen) unless the boxes were edited after the serial was typed.
    /// </summary>
    public static class TypedSerialFigures
    {
        /// <param name="boxesNow">What the two boxes read at the commit.</param>
        /// <param name="boxesAtTyping">What they read when the serial was first typed;
        /// null when no typing was seen.</param>
        /// <param name="typedRadioOwn">The typed radio's own figures as text.</param>
        public static (string Channel, string Segment) For((string Channel, string Segment) boxesNow,
            (string Channel, string Segment)? boxesAtTyping, (string Channel, string Segment) typedRadioOwn) =>
            boxesAtTyping is { } atTyping && !boxesNow.Equals(atTyping) ? boxesNow : typedRadioOwn;
    }
}
