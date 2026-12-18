#nullable enable

namespace Radios
{
    /// <summary>
    /// The 60 m figures a radio typed into Settings' per-radio picker gets (#1161,
    /// repair round 2, item 12; round 3, item 8). From the moment a typed serial
    /// becomes the edit target, the boxes show its own figures (as saved, as stashed
    /// by an earlier Apply, or the defaults for a radio never seen), and each box is
    /// judged on its own: a box edited since then is the operator's, an untouched
    /// box is the typed radio's own. Until round 3 the two boxes were judged
    /// together, so editing one carried the other over from the radio selected
    /// before the serial was typed.
    /// </summary>
    public static class TypedSerialFigures
    {
        /// <param name="boxesNow">What the two boxes read at the commit.</param>
        /// <param name="shown">What they were set to when the typed serial became the
        /// target (the baseline <see cref="Retarget"/> keeps); null when no typing was seen.</param>
        /// <param name="typedRadioOwn">The typed radio's own figures as text.</param>
        public static (string Channel, string Segment) For((string Channel, string Segment) boxesNow,
            (string Channel, string Segment)? shown, (string Channel, string Segment) typedRadioOwn) =>
            shown is { } s
                ? (boxesNow.Channel != s.Channel ? boxesNow.Channel : typedRadioOwn.Channel,
                   boxesNow.Segment != s.Segment ? boxesNow.Segment : typedRadioOwn.Segment)
                : typedRadioOwn;

        /// <summary>
        /// The typed serial became the edit target, or changed by a keystroke: what
        /// the boxes show now, and the baseline to judge later edits against. A box
        /// the operator edited since the last retarget keeps the edit and its old
        /// baseline (so it still reads as edited); an untouched box shows the typed
        /// radio's own figure, which becomes its baseline.
        /// </summary>
        /// <param name="baseline">The current baseline; null when typing has just begun
        /// (the boxes then show the radio that was selected, none of it the typed one's).</param>
        public static ((string Channel, string Segment) Show, (string Channel, string Segment) Baseline) Retarget(
            (string Channel, string Segment) boxesNow, (string Channel, string Segment)? baseline,
            (string Channel, string Segment) typedRadioOwn)
        {
            if (baseline is not { } b) return (typedRadioOwn, typedRadioOwn);
            bool channelEdited = boxesNow.Channel != b.Channel, segmentEdited = boxesNow.Segment != b.Segment;
            return ((channelEdited ? boxesNow.Channel : typedRadioOwn.Channel, segmentEdited ? boxesNow.Segment : typedRadioOwn.Segment),
                    (channelEdited ? b.Channel : typedRadioOwn.Channel, segmentEdited ? b.Segment : typedRadioOwn.Segment));
        }

        /// <summary>
        /// Whose stash the on-screen controls go into when the picker moves (repair
        /// round 3, item 9): the radio being edited, which is the typed serial while
        /// one is the target, else the radio loaded. Until round 3 it was always the
        /// radio loaded, so load A, type B, edit a figure for B and choose C stashed
        /// B's figures under A.
        /// </summary>
        public static string? StashOwner(string? loadedRadioId, string? typedRadioId) =>
            !string.IsNullOrEmpty(typedRadioId) ? typedRadioId : loadedRadioId;
    }
}
