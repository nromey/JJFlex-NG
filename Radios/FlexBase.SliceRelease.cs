#nullable enable
using System;
using System.Linq;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios;

/// <summary>What came of asking to release a slice.</summary>
public enum SliceReleaseAnswer
{
    /// <summary>The radio has been asked. It has not answered yet.</summary>
    Asked,
    /// <summary>Refused: it would take the transmit slice away in, or just before, an over. Nothing was changed.</summary>
    WhileTransmitting,
    /// <summary>Refused for another reason. At the press, you are where you were, and so is transmit. Told afterwards, the slice is still there and you are on the one you moved to.</summary>
    Refused,
    /// <summary>
    /// The slice has gone, by our removal: it was sent, and the slice left our
    /// list. The radio's own answer to it is not heard, so this is not that.
    /// Only ever told afterwards, never at the press (#1597).
    /// </summary>
    Released,
    /// <summary>
    /// The slice went before our removal was sent: another station or the radio
    /// took it, and nothing was sent. Not ours to claim, and the slice count is
    /// said whenever a slice goes, so a door says nothing. Told afterwards only.
    /// </summary>
    GoneBefore,
}

/// <summary>
/// Releasing slices without ever taking the transmit slice from under a
/// transmission (#1431). The one question is <see cref="ReleaseWouldHitTransmit"/>;
/// it is asked before anything changes, and again as the queued commands run.
/// </summary>
public partial class FlexBase
{
    /// <summary>
    /// Whether releasing <paramref name="leaving"/> would take away the slice
    /// that transmits while the radio does, or is about to. The slice counts
    /// by our own designation, which moves at once, and by the radio's, which
    /// follows later.
    /// </summary>
    private bool ReleaseWouldHitTransmit(Slice leaving) =>
        (leaving.IsTransmitSlice || ReferenceEquals(leaving, VFOToSlice(TXVFO))) && TransmittingOrAboutTo;

    /// <summary>
    /// Whether this very slice is still one of ours: in our list, and not ended
    /// by FlexLib, which marks a slice before our list hears of it. Asked as a
    /// queued command runs. The radio is told a number, and a slice that has
    /// gone may have left its number to another.
    /// </summary>
    private bool StillOurs(Slice? slice)
    {
        lock (mySlices) return slice != null && !slice.LifeEnded && mySlices.Contains(slice);
    }

    /// <summary>
    /// Asked once more on the command queue by the designation and the removal
    /// of one release. Once it has said no it stays no, so the slice is never
    /// removed when transmit was not moved off it.
    /// </summary>
    private sealed class TransmitMoveForRelease
    {
        public readonly Slice Leaving;
        public bool Refused;
        /// <summary>Refused because of a transmission; otherwise because there was nowhere to move to.</summary>
        public bool Keyed;
        public TransmitMoveForRelease(Slice leaving) => Leaving = leaving;
    }

    /// <summary>
    /// Release the slice you are on. Receive, and transmit if it was there,
    /// move to the first of our other slices first, because the radio lets go
    /// neither the active nor the transmit slice. The slices are held as
    /// themselves throughout: their positions can change at any moment.
    /// </summary>
    /// <param name="letter">The letter of the slice it was about.</param>
    /// <param name="ended">
    /// Only after <see cref="SliceReleaseAnswer.Asked"/>: told once what came of
    /// it, with the slice's letter (#1597). <see cref="SliceReleaseAnswer.Released"/>
    /// when our removal was sent and the slice has left our list,
    /// <see cref="SliceReleaseAnswer.GoneBefore"/> when it went by itself before
    /// that; otherwise it was refused as the queue ran it, or was still there
    /// three seconds later. It runs on the command queue's thread, so nothing
    /// waits for it. Never told once the connection it was asked on has ended,
    /// even when the same radio is connected again by then.
    /// </param>
    public SliceReleaseAnswer ReleaseActiveSlice(out string letter, Action<SliceReleaseAnswer, string>? ended = null)
    {
        letter = "";
        Slice? leaving, to;
        lock (mySlices)
        {
            leaving = VFOToSlice(RXVFO);
            to = mySlices.FirstOrDefault(s => !ReferenceEquals(s, leaving));
        }
        if (leaving == null) return SliceReleaseAnswer.Refused;
        letter = leaving.Letter;
        if (to == null) return SliceReleaseAnswer.Refused;
        if (ReleaseWouldHitTransmit(leaving))
        {
            Tracing.TraceLine("ReleaseSlice: refused, slice " + letter + " transmits and the radio is transmitting or about to", System.Diagnostics.TraceLevel.Info);
            return SliceReleaseAnswer.WhileTransmitting;
        }

        TransmitMoveForRelease? move = null;
        if (CanTransmit && ReferenceEquals(leaving, VFOToSlice(TXVFO)))
        {
            move = MoveTransmitForRelease(leaving, to);
            if (move == null) return SliceReleaseAnswer.Refused;   // an Audio Check holds the transmitter, and has said so
        }
        RXVFO = SliceToVFO(to);
        string asked = letter;
        Func<bool> stillUp = ConnectionStillUp();
        Action<SliceReleaseAnswer>? tell = ended == null ? null : came =>
        {
            if (stillUp()) ended(came, asked);
        };
        if (RemoveSlice(leaving, move, tell)) return SliceReleaseAnswer.Asked;

        // Refused after all: you are back where you were, and so is transmit.
        if (!StillOurs(leaving)) return SliceReleaseAnswer.Refused;   // nothing to go back to
        RXVFO = SliceToVFO(leaving);
        if (move != null) TXVFO = SliceToVFO(leaving);
        return SliceReleaseAnswer.Refused;
    }

    /// <summary>
    /// The connection of this moment, to ask later whether it is still up: the
    /// same radio on the same command connection, and nobody closing it. A
    /// radio that dropped and came back is not the connection it was (#1597),
    /// and the connection's own word that it ended comes before the rig's.
    /// </summary>
    public Func<bool> ConnectionStillUp()
    {
        Radio radio = theRadio;
        CommandConnection? connection = radio?.CurrentCommandConnection;
        return () => radio != null && connection?.State == CommandConnectionState.Connected && _IsConnected && !Disconnecting && ReferenceEquals(radio, theRadio)
            && ReferenceEquals(radio.CurrentCommandConnection, connection);
    }

    /// <summary>
    /// Whether <see cref="ReleaseAllExtraSlices"/> would take the transmit
    /// slice away in, or just before, an over. It refuses then, and changes
    /// nothing.
    /// </summary>
    public bool ReleasingExtrasWouldHitTransmit
    {
        get
        {
            Slice keep = VFOToSlice(RXVFO);
            Slice[] ours;
            lock (mySlices) ours = mySlices.ToArray();
            return ours.Any(s => !ReferenceEquals(s, keep) && ReleaseWouldHitTransmit(s));
        }
    }

    /// <summary>Move transmit off a slice about to be released. Null when an Audio Check refused it.</summary>
    private TransmitMoveForRelease? MoveTransmitForRelease(Slice leaving, Slice to)
    {
        var move = new TransmitMoveForRelease(leaving);
        SetTransmitVFO(SliceToVFO(to), move);
        return ReferenceEquals(VFOToSlice(TXVFO), to) ? move : null;
    }

    /// <summary>
    /// The queued designation of a release: whether the transmitter came into
    /// use since it was asked, or the slice it was to move to has gone. If so
    /// nothing is sent, and our own record goes back to the slice that does
    /// transmit.
    /// </summary>
    private bool TransmitMoveRefusedAtItsRun(TransmitMoveForRelease move, Slice to)
    {
        bool keyed = TransmittingOrAboutTo;
        if (!keyed && StillOurs(to)) return false;
        move.Refused = true;
        move.Keyed = keyed;
        // Unless transmit has been put somewhere else since.
        if (PendingTransmitDesignation is { Transmit: true } last && ReferenceEquals(last.Target, to) && StillOurs(move.Leaving))
            _TXVFO = SliceToVFO(move.Leaving);
        Tracing.TraceLine("ReleaseSlice: transmit was not moved off slice " + move.Leaving.Letter
            + (keyed ? ", the radio is transmitting or about to" : ", the slice it was to move to has gone"), System.Diagnostics.TraceLevel.Info);
        return true;
    }

    /// <summary>
    /// The queued removal: the same question once more. The door that asked is
    /// told why, and says it (#1597). Releasing the extras has no such door, and
    /// has said "released" by now, so there it is said here. A slice that has
    /// gone already is not one we released.
    /// </summary>
    private bool RemovalRefusedAtItsRun(Slice slice, TransmitMoveForRelease? move, Action<SliceReleaseAnswer>? ended)
    {
        if (!StillOurs(slice))
        {
            Tracing.TraceLine("ReleaseSlice: slice " + slice.Letter + " has gone already, nothing sent", System.Diagnostics.TraceLevel.Info);
            ended?.Invoke(SliceReleaseAnswer.GoneBefore);
            return true;
        }
        if (move is { Refused: true, Keyed: false })
        {
            Tracing.TraceLine("ReleaseSlice: slice " + slice.Letter + " was not removed, transmit could not be moved off it", System.Diagnostics.TraceLevel.Info);
            if (ended != null) ended(SliceReleaseAnswer.Refused);
            else ScreenReaderOutput.Speak(Lexicon.Get("settings.slice.cannot_release"), VerbosityLevel.Critical, subject: Speech.SpeechSubject.Split);
            return true;
        }
        if (move?.Refused != true && !(move != null && TransmittingOrAboutTo) && !ReleaseWouldHitTransmit(slice)) return false;
        Tracing.TraceLine("ReleaseSlice: slice " + slice.Letter + " was not removed, the radio is transmitting or about to", System.Diagnostics.TraceLevel.Info);
        if (ended != null) ended(SliceReleaseAnswer.WhileTransmitting);
        else SayReleaseRefusedWhileTransmitting();
        return true;
    }

    /// <summary>WORDING PLACEHOLDER: why a slice was not released (#1431).</summary>
    public static string ReleaseWhileTransmittingRefusal => Lexicon.Get("settings.slice.release_while_transmitting");

    /// <summary>Say it. Never an interrupt: the radio is transmitting, and a warning about that may be what is being said.</summary>
    public static void SayReleaseRefusedWhileTransmitting() =>
        ScreenReaderOutput.Speak(ReleaseWhileTransmittingRefusal, VerbosityLevel.Critical, subject: Speech.SpeechSubject.Split);
}
