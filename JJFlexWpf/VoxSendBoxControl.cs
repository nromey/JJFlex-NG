using Radios;
using Radios.Speech;

namespace JJFlexWpf;

/// <summary>
/// The one way every door changes the VOX send box (#835): Home's Transmission group,
/// Settings, and the command the Command Finder runs. Sets the preference,
/// saves it with the operator's audio settings at once, and says what it is now.
/// </summary>
/// <remarks>
/// The saved copy is the operator's audio settings (<see cref="AudioOutputConfig"/>),
/// not the per-radio config: the box is how this operator likes to send, and
/// the brief rules it app-wide rather than per radio. Saved on change, the way
/// the Audio Workshop's tone settings are, so a crash does not lose it.
/// </remarks>
internal static class VoxSendBoxControl
{
    /// <summary>Tick or untick the box. Announces only when <paramref name="announce"/>.</summary>
    internal static void Set(bool on, bool announce)
    {
        bool changed = VoxSendBox.Ticked != on;
        VoxSendBox.Ticked = on;
        // Before the operator's settings have loaded, the choice is kept in the
        // root file, which the first connect loads. After that it is saved at
        // once, with a radio or without (#1380).
        bool keptBeforeLoad = AudioOutputConfig.KeepChoiceBeforeLoad(c => c.VoxSendKeysRadio = on);
        bool saved = Controls.MetersPanel.PersistChoice(c => c.VoxSendKeysRadio = on);
        JJTrace.Tracing.TraceLine("VoxSendBox: " + (on ? "ticked" : "unticked")
            + (changed ? "" : " (unchanged)")
            + (keptBeforeLoad ? ", kept for the first connect" : saved ? "" : ", not saved"),
            System.Diagnostics.TraceLevel.Info);
        if (!announce) return;
        // DRAFT PROSE (#835): awaiting Noel
        ToggleFeedback.Announce(Lexicon.Get("audio.send.box_label"), on,
            sentence: Lexicon.Get(on ? "audio.send.box_on" : "audio.send.box_off"),
            speak: said => ScreenReaderOutput.Speak(said, SpeechIntent.Interrupt, VerbosityLevel.Terse,
                subject: SpeechSubject.VoxSendBox));
    }

    /// <summary>Flip the box, for the command.</summary>
    internal static void Toggle() => Set(!VoxSendBox.Ticked, announce: true);
}
