using Radios;

namespace JJFlexWpf;

/// <summary>
/// Creating a slice and releasing all the extra ones, for every door that does
/// it: Home's buttons, the Slice and Operations menus, the period and comma
/// keys. What happened is said when it has happened, and so is what did not
/// (#1617): at the press the radio has only been asked. Of a release,
/// "happened" is that the slice has left our list. Releasing the one slice
/// you are on is <see cref="FlexBase.ReleaseActiveSlice"/>'s.
/// </summary>
internal static class SliceDoors
{
    /// <summary>A sentence for the door to say in its own way.</summary>
    /// <param name="Later">
    /// Null for what is said at the press. What is told afterwards comes from the
    /// command queue's thread; this asks whether the connection it is about is
    /// still up.
    /// </param>
    internal readonly record struct Answer(string Text, VerbosityLevel Level, Func<bool>? Later)
    {
        /// <summary>The refusal in an over, which says so itself (<see cref="FlexBase.SayReleaseRefusedWhileTransmitting"/>).</summary>
        internal bool InAnOver { get; init; }

        /// <summary>
        /// Whether it may cut in: an answer to the press may. One told afterwards
        /// waits, for something newer may be being said; so does the refusal in
        /// an over, for a warning about the transmission may be.
        /// </summary>
        internal bool CutsIn => Later == null && !InAnOver;

        internal string? Subject => InAnOver ? Radios.Speech.SpeechSubject.Split : null;
    }

    /// <param name="created">The door's own sentence, given our count of slices once it is there.</param>
    /// <param name="full">The door's own sentence for a radio with no slice left.</param>
    internal static void Create(FlexBase rig, Action<Answer> say, Func<int, string> created, string full, VerbosityLevel fullLevel)
    {
        var stillUp = rig.ConnectionStillUp();
        var answer = rig.CreateSlice(came => Tell(came, stillUp));
        if (answer != SliceCreateAnswer.Asked) Tell(answer, null);

        void Tell(SliceCreateAnswer came, Func<bool>? later)
        {
            if (came == SliceCreateAnswer.Created) say(new(created(rig.MyNumSlices), VerbosityLevel.Terse, later));
            else if (came == SliceCreateAnswer.Full) say(new(full, fullLevel, later));
            else say(new(Lexicon.Get("settings.slice.could_not_create"), VerbosityLevel.Critical, later));
        }
    }

    internal static void ReleaseExtras(FlexBase rig, Action<Answer> say)
    {
        if (rig.MyNumSlices <= 1)
        {
            say(new(Lexicon.Get("settings.slice.only_one_active"), VerbosityLevel.Terse, null));
            return;
        }
        bool wasSplit = rig.IsSplit;
        var stillUp = rig.ConnectionStillUp();
        // Asked again inside; here for the reason why.
        if (rig.ReleasingExtrasWouldHitTransmit) Tell(0, SliceReleaseAnswer.WhileTransmitting, null);
        else if (!rig.ReleaseAllExtraSlices((gone, rest) => Tell(gone, rest, stillUp))) Tell(0, SliceReleaseAnswer.Refused, null);

        void Tell(int gone, SliceReleaseAnswer rest, Func<bool>? later)
        {
            bool inAnOver = rest == SliceReleaseAnswer.WhileTransmitting;
            string stayed = rest switch
            {
                SliceReleaseAnswer.Released => "",
                SliceReleaseAnswer.WhileTransmitting => FlexBase.ReleaseWhileTransmittingRefusal,
                _ => Lexicon.Get("audio.fields.could_not_release_slice"),
            };
            if (gone == 0)
            {
                // They all went by themselves: the slice count says that.
                if (stayed.Length > 0) say(new(stayed, VerbosityLevel.Critical, later) { InAnOver = inAnOver });
                return;
            }
            EarconPlayer.MuteAllOnTone();
            string released = SliceSentence.Released(rig, Lexicon.Get(
                gone == 1 ? "settings.slice.released_extras_one" : "settings.slice.released_extras_many",
                ("removed", gone), ("keptLetter", rig.VFOToLetter(rig.RXVFO))), wasSplit);
            say(stayed.Length > 0
                ? new(released.TrimEnd('.') + ". " + stayed, VerbosityLevel.Critical, later) { InAnOver = inAnOver }
                : new(released, VerbosityLevel.Terse, later));
        }
    }
}
