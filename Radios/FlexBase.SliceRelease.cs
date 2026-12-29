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
    /// <summary>Refused for another reason. Nothing was sent, and the slice is still there.</summary>
    Refused,
    /// <summary>The removal was sent, and three seconds later the slice was still there. You are on the one you moved to. Told afterwards only.</summary>
    StillThere,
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

/// <summary>What came of asking for a new slice (#1617).</summary>
public enum SliceCreateAnswer
{
    /// <summary>The radio is being asked. Nothing is there yet.</summary>
    Asked,
    /// <summary>The radio has all the slices it can have. Only ever at the press.</summary>
    Full,
    /// <summary>It could not be asked, or three seconds after it was asked no slice had come.</summary>
    Failed,
    /// <summary>The slice is there. Only ever told afterwards, never at the press.</summary>
    Created,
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
        /// <summary>The choice of transmit slice this move is: once there is a newer one, the move is not undone (#1617).</summary>
        public SliceChoice? Choice;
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
    /// that; otherwise it was refused as the queue ran it, and you are back on
    /// it unless transmit had moved already (#1617), or it was still there three
    /// seconds later. It runs on the command queue's thread, so nothing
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
            // Not one that is itself on its way out: quick releases one after another (#1617).
            to = mySlices.FirstOrDefault(s => !ReferenceEquals(s, leaving) && !_slicesGoing.Contains(s));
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
        SliceChoice landed = _rxChosen;
        string asked = letter;
        Func<bool> stillUp = ConnectionStillUp();
        if (RemoveSlice(leaving, move, Tell)) return SliceReleaseAnswer.Asked;

        // Refused after all: you are back where you were, and so is transmit.
        if (!StillOurs(leaving)) return SliceReleaseAnswer.Refused;   // nothing to go back to
        RXVFO = SliceToVFO(leaving);
        if (move != null) TXVFO = SliceToVFO(leaving);
        return SliceReleaseAnswer.Refused;

        void Tell(SliceReleaseAnswer came)
        {
            if (!stillUp()) return;
            // Refused as it ran, so nothing was sent: back to the slice you were
            // on, unless you have chosen since (that same slice too), or
            // transmit had moved to the new one, where you stay with it.
            if (came is SliceReleaseAnswer.Refused or SliceReleaseAnswer.WhileTransmitting
                && move is null or { Refused: true }
                && StillOurs(leaving) && ReferenceEquals(VFOToSlice(RXVFO), to))
                SetReceiveVFO(SliceToVFO(leaving), landed);
            ended?.Invoke(came, asked);
        }
    }

    /// <summary>
    /// Ask for a new slice, for the doors an operator uses (#1617). After
    /// <see cref="SliceCreateAnswer.Asked"/>, <paramref name="ended"/> is told
    /// once whether it came, on the command queue's thread, so nothing waits for
    /// it; never once the connection it was asked on has ended.
    /// </summary>
    public SliceCreateAnswer CreateSlice(Action<SliceCreateAnswer> ended)
    {
        if (theRadio != null && SlicesAreFull) return SliceCreateAnswer.Full;
        Func<bool> stillUp = ConnectionStillUp();
        return NewSlice(null, DiagnosticSlicePurpose.None, came =>
        {
            if (stillUp()) ended(came ? SliceCreateAnswer.Created : SliceCreateAnswer.Failed);
        }) ? SliceCreateAnswer.Asked : SliceCreateAnswer.Failed;
    }

    /// <summary>
    /// Release every slice of ours but the one you are on, which you stay on.
    /// If another one transmits, transmit moves to yours first. Refused, with
    /// nothing changed, when that would take the transmit slice away in or just
    /// before an over (<see cref="ReleasingExtrasWouldHitTransmit"/>).
    /// </summary>
    /// <param name="ended">
    /// Only if true was returned: told once, when every one of them has been
    /// answered for (#1617), how many left our list once their removal was sent
    /// (the radio's own answer is not heard), and what came of the rest:
    /// <see cref="SliceReleaseAnswer.Released"/> when there is no rest to
    /// speak of. On the command queue's thread, so nothing waits for it; never
    /// once the connection it was asked on has ended.
    /// </param>
    /// <returns>Whether any is being released, by this or by a release before it.</returns>
    public bool ReleaseAllExtraSlices(Action<int, SliceReleaseAnswer>? ended = null)
    {
        if (theRadio == null) return false;
        if (MyNumSlices <= 1) return false;

        // Identity, not position (QB Track J): positions shift as removals
        // land, so every step below works on Slice objects.
        Slice? keep = VFOToSlice(RXVFO);
        if (keep == null) return false;

        // Never in, or just before, an over (#1431): nothing is changed then.
        if (ReleasingExtrasWouldHitTransmit) return false;
        Slice? transmits = CanTransmit ? VFOToSlice(TXVFO) : null;
        TransmitMoveForRelease? move = null;
        if (CanTransmit && transmits != keep)
        {
            if (transmits == null) TXVFO = SliceToVFO(keep);
            else move = MoveTransmitForRelease(transmits, keep);
        }

        // One that is going already is answered for by the release that asked.
        Slice[] extras;
        lock (mySlices) extras = mySlices.Where(s => s != keep && !_slicesGoing.Contains(s)).ToArray();

        Func<bool> stillUp = ConnectionStillUp();
        var count = new object();
        int waiting = extras.Length, gone = 0;
        var rest = SliceReleaseAnswer.Released;
        bool asked = false;
        foreach (Slice s in extras)
        {
            if (RemoveSlice(s, s == transmits ? move : null, Count)) asked = true;
            else Count(SliceReleaseAnswer.Refused);
        }
        return asked || extras.Length == 0;

        void Count(SliceReleaseAnswer came)
        {
            lock (count)
            {
                if (came == SliceReleaseAnswer.Released) gone++;
                // Of several reasons the transmission is the one said.
                else if (came != SliceReleaseAnswer.GoneBefore && rest != SliceReleaseAnswer.WhileTransmitting) rest = came;
                if (--waiting > 0) return;
            }
            if (stillUp()) ended?.Invoke(gone, rest);
        }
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
    /// transmit. When another choice of transmit slice was made since, that one
    /// is sent here in its place, once (#1617).
    /// </summary>
    private bool TransmitMoveRefusedAtItsRun(TransmitMoveForRelease move, Slice to)
    {
        bool keyed = TransmittingOrAboutTo;
        SliceChoice latest = _txChosen;
        if (!keyed && !ReferenceEquals(latest, move.Choice))
        {
            // Not onto one that is itself about to be released, nor back onto this one.
            bool usable;
            lock (mySlices) usable = latest.Slice != null && !ReferenceEquals(latest.Slice, move.Leaving) && !_slicesGoing.Contains(latest.Slice);
            if (usable && StillOurs(latest.Slice))
            {
                DesignateTransmitSlice(latest.Slice!, true, "the transmit slice designation");
                return true;
            }
            if (latest.Cleared && StillOurs(move.Leaving))
            {
                DesignateTransmitSlice(move.Leaving, false, "clearing the transmit slice");
                return true;
            }
        }
        if (!keyed && StillOurs(to)) return false;
        move.Refused = true;
        move.Keyed = keyed;
        // Unless transmit has been put somewhere else since.
        lock (mySlices)
            if (ReferenceEquals(_txChosen, move.Choice) && PendingTransmitDesignation is { Transmit: true } last && ReferenceEquals(last.Target, to) && StillOurs(move.Leaving))
                _TXVFO = SliceToVFO(move.Leaving);
        Tracing.TraceLine("ReleaseSlice: transmit was not moved off slice " + move.Leaving.Letter
            + (keyed ? ", the radio is transmitting or about to" : ", the slice it was to move to has gone"), System.Diagnostics.TraceLevel.Info);
        return true;
    }

    /// <summary>
    /// The queued removal: the same question once more, and why not, or null
    /// when it may go. The door that asked is told, and says it (#1597). A slice
    /// that has gone already is not one we released.
    /// </summary>
    private SliceReleaseAnswer? RemovalRefusedAtItsRun(Slice slice, TransmitMoveForRelease? move)
    {
        if (!StillOurs(slice))
        {
            Tracing.TraceLine("ReleaseSlice: slice " + slice.Letter + " has gone already, nothing sent", System.Diagnostics.TraceLevel.Info);
            return SliceReleaseAnswer.GoneBefore;
        }
        if (move is { Refused: true, Keyed: false })
        {
            Tracing.TraceLine("ReleaseSlice: slice " + slice.Letter + " was not removed, transmit could not be moved off it", System.Diagnostics.TraceLevel.Info);
            return SliceReleaseAnswer.Refused;
        }
        if (move?.Refused != true && !(move != null && TransmittingOrAboutTo) && !ReleaseWouldHitTransmit(slice)) return null;
        Tracing.TraceLine("ReleaseSlice: slice " + slice.Letter + " was not removed, the radio is transmitting or about to", System.Diagnostics.TraceLevel.Info);
        return SliceReleaseAnswer.WhileTransmitting;
    }

    /// <summary>WORDING PLACEHOLDER: why a slice was not released (#1431).</summary>
    public static string ReleaseWhileTransmittingRefusal => Lexicon.Get("settings.slice.release_while_transmitting");

    /// <summary>Say it. Never an interrupt: the radio is transmitting, and a warning about that may be what is being said.</summary>
    public static void SayReleaseRefusedWhileTransmitting() =>
        ScreenReaderOutput.Speak(ReleaseWhileTransmittingRefusal, VerbosityLevel.Critical, subject: Speech.SpeechSubject.Split);
}
