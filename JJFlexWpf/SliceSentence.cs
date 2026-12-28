using Radios;

namespace JJFlexWpf;

/// <summary>
/// What is said when the slice you are on, or the slice that transmits,
/// changes (#1547, the shapes ruled 2026-12-27). Split is a state, said the
/// same way however it was reached: whenever the slice you are on is not the
/// one that transmits. No transmit slice at all is not split
/// (<see cref="FlexBase.IsSplit"/>).
/// </summary>
/// <remarks>
/// Every door asks here once its change is made, so letters and frequencies
/// are read back and never assumed. Nothing here speaks: a door keeps its own
/// tone and its own way of cutting in or waiting.
/// </remarks>
internal static class SliceSentence
{
    /// <summary>The door moved you to another slice.</summary>
    internal static string Active(FlexBase rig) =>
        WithSplit(rig, Lexicon.Get("settings.slice.active_at",
            ("letter", rig.VFOToLetter(rig.RXVFO)), ("where", Where(rig, rig.RXVFO))));

    /// <summary>
    /// <paramref name="sentence"/>, a finished sentence about the slice you
    /// are on, followed by the split one when another slice transmits.
    /// </summary>
    internal static string WithSplit(FlexBase rig, string sentence) => rig.IsSplit
        ? sentence + " " + Lexicon.Get("settings.slice.split_transmit_on",
            ("letter", rig.VFOToLetter(rig.TXVFO)), ("where", Where(rig, rig.TXVFO)))
        : sentence;

    /// <summary>
    /// The door set the transmit slice: both sides when that leaves split on,
    /// otherwise the slice that transmits, and that split went off when it did.
    /// </summary>
    /// <param name="wasSplit"><see cref="FlexBase.IsSplit"/> before the change.</param>
    /// <param name="transceive">The door is the transceive key.</param>
    internal static string Transmit(FlexBase rig, bool wasSplit, bool transceive = false)
    {
        if (rig.IsSplit) return SplitOn(rig);
        string said = TransmitOn(rig, transceive);
        return wasSplit ? said + " " + Lexicon.Get("settings.split.off") : said;
    }

    /// <summary>The split key: both sides when split is on, otherwise off and where transmit now is.</summary>
    internal static string SplitKey(FlexBase rig) => rig.IsSplit
        ? SplitOn(rig)
        : rig.HasTransmitSlice
            ? Lexicon.Get("settings.split.off") + ". " + TransmitOn(rig, transceive: false)
            : Lexicon.Get("settings.split.off");

    /// <summary>
    /// <paramref name="sentence"/>, a release's own without its full stop,
    /// followed by both sides when split is on now, or that split went off:
    /// releasing a slice can move where you listen and where you transmit.
    /// </summary>
    /// <param name="wasSplit"><see cref="FlexBase.IsSplit"/> before the release moved anything.</param>
    internal static string Released(FlexBase rig, string sentence, bool wasSplit) => rig.IsSplit
        ? sentence + ". " + SplitOn(rig)
        : wasSplit ? sentence + ". " + Lexicon.Get("settings.split.off") : sentence;

    private static string SplitOn(FlexBase rig) => Lexicon.Get("settings.split.on_both_sides",
        ("letter", rig.VFOToLetter(rig.RXVFO)), ("where", Where(rig, rig.RXVFO)),
        ("txLetter", rig.VFOToLetter(rig.TXVFO)), ("txWhere", Where(rig, rig.TXVFO)));

    // The transceive key leaves both on the slice you are on; it is also
    // answered on a connection that cannot transmit, where nothing is set.
    private static string TransmitOn(FlexBase rig, bool transceive) => transceive
        ? Lexicon.Get("settings.slice.transceive_at",
            ("letter", rig.VFOToLetter(rig.RXVFO)), ("where", Where(rig, rig.RXVFO)))
        : Lexicon.Get("settings.slice.transmit_at",
            ("letter", rig.VFOToLetter(rig.TXVFO)), ("where", Where(rig, rig.TXVFO)));

    /// <summary>The slice's frequency as the slice keys have always said it, or nothing when it has none.</summary>
    private static string Where(FlexBase rig, int vfo)
    {
        double mhz = rig.GetVFOFrequency(vfo);
        return mhz > 0 ? Lexicon.Get("settings.slice.at_frequency", ("freq", mhz.ToString("F3"))) : "";
    }
}
