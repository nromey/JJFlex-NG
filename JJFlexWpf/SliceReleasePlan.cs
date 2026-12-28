namespace JJFlexWpf;

/// <summary>
/// #1177 (Sprint 49 Track H2, rulings repair 1): where the active and the
/// transmit slice go before a slice is released. The radio refuses to release
/// the active slice or the transmit slice (<c>FlexBase.RemoveSlice</c>), so a
/// door that releases a slice which is either must move it first. The Slice
/// menu's Release Active Slice row and Home's Release Slice button both let go
/// the slice you are on (#1431) and both ask this one plan. (A second menu row
/// and the button used to let go the LAST slice instead; the row is gone.)
/// </summary>
internal static class SliceReleasePlan
{
    /// <summary>The slice the active (and if needed the transmit) slice moves to: the first of ours that is not the one released. Null when there is none.</summary>
    internal static int? MoveTo(int toRemove, int sliceCount)
    {
        for (int j = 0; j < sliceCount; j++)
            if (j != toRemove) return j;
        return null;
    }

    /// <summary>
    /// The active and transmit slices once the one being released is no longer
    /// either: each that is the released slice moves to <see cref="MoveTo"/>;
    /// the other stays. Null when there is nowhere to move.
    /// </summary>
    internal static (int Active, int Transmit)? Before(int toRemove, int sliceCount, int active, int transmit, bool canTransmit)
    {
        if (MoveTo(toRemove, sliceCount) is not int to) return null;
        return (active == toRemove ? to : active, canTransmit && transmit == toRemove ? to : transmit);
    }

    /// <summary>
    /// Before releasing <paramref name="toRemove"/>, move the transmit and then
    /// the active slice off it, the order Release Active Slice has always used.
    /// </summary>
    internal static void MoveOffBeforeRelease(Radios.FlexBase rig, int toRemove)
    {
        var plan = Before(toRemove, rig.MyNumSlices, rig.RXVFO, rig.TXVFO, rig.CanTransmit);
        if (plan is not var (active, transmit)) return;
        if (rig.CanTransmit && transmit != rig.TXVFO) rig.TXVFO = transmit;
        if (active != rig.RXVFO) rig.RXVFO = active;
    }
}
