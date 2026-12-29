#nullable enable
using System.Linq;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios;

/// <summary>
/// Which slice was chosen to listen on and which to transmit on, each on its
/// own, so that whatever puts a slice back later can tell whether a newer
/// choice was made meanwhile (#1617). A newer choice stands.
/// </summary>
public partial class FlexBase
{
    /// <summary>One choice, told apart from every other by being this object, also from an equal one made later.</summary>
    private sealed class SliceChoice
    {
        /// <summary>The slice chosen; null for none.</summary>
        public readonly Slice? Slice;
        /// <summary>Chosen that no slice transmits (<see cref="ClearTransmitSlice()"/>).</summary>
        public readonly bool Cleared;
        public SliceChoice(Slice? slice, bool cleared = false) { Slice = slice; Cleared = cleared; }
    }

    /// <summary>
    /// The latest choices made through <see cref="RXVFO"/>, <see cref="TXVFO"/>
    /// and <see cref="ClearTransmitSlice()"/>, never the radio's own reports.
    /// Written under <see cref="mySlices"/>'s lock, with the position.
    /// </summary>
    private volatile SliceChoice _rxChosen = new(null), _txChosen = new(null);

    /// <summary>Our slices, the ones in use, and the choices, at one moment.</summary>
    private sealed record SlicesAtOneMoment(Slice[] Ours, Slice? Receive, Slice? Transmit, SliceChoice ReceiveChoice, SliceChoice TransmitChoice)
    {
        /// <summary>No slice transmits, because that was chosen; not because there was none.</summary>
        public bool TransmitCleared => Transmit == null && Ours.Length > 0 && TransmitChoice is { Cleared: true };
    }

    private SlicesAtOneMoment SlicesNow()
    {
        lock (mySlices)
            return new(mySlices.ToArray(), VFOToSlice(_RXVFO), VFOToSlice(_TXVFO), _rxChosen, _txChosen);
    }

    /// <summary>
    /// A new slice has come, and the radio may have made it the one you listen
    /// on or transmit on. Each is put back on the slice it was on, or on the one
    /// chosen since; what the new slice did not take is left alone, and so is a
    /// new slice chosen meanwhile. Nothing older than the latest choice is sent:
    /// that is asked again as the command runs.
    /// </summary>
    /// <param name="before">Taken as the slice was asked for, on the queue.</param>
    private void PutBackWhatTheNewSliceTook(SlicesAtOneMoment before)
    {
        var now = SlicesNow();
        if (Took(now.Receive) && Wanted(before.Receive, before.ReceiveChoice, now.ReceiveChoice) is { } receive)
            SetReceiveVFO(SliceToVFO(receive), now.ReceiveChoice);
        if (!CanTransmit || !Took(now.Transmit)) return;
        if (Wanted(before.Transmit, before.TransmitChoice, now.TransmitChoice) is { } transmit)
            SetTransmitVFO(SliceToVFO(transmit), null, now.TransmitChoice);
        else if (ReferenceEquals(before.TransmitChoice, now.TransmitChoice) ? before.TransmitCleared : now.TransmitChoice.Cleared)
            ClearTransmitSlice(now.TransmitChoice);

        bool Took(Slice? slice) => slice == null || !before.Ours.Contains(slice);
        Slice? Wanted(Slice? was, SliceChoice then, SliceChoice latest)
        {
            Slice? wanted = ReferenceEquals(then, latest) ? was : latest.Slice;
            return StillOurs(wanted) ? wanted : null;
        }
    }
}
