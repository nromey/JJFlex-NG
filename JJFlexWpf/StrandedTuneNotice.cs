using System;
using System.Diagnostics;
using JJTrace;
using Radios;
using Radios.Speech;

namespace JJFlexWpf;

/// <summary>
/// What the operator is told when the radio drops its tune tone but keeps our
/// transmitter keyed (#1452): one sentence, a moment after, and only while it
/// still holds. Speech only: nothing here touches the transmitter. Whether the
/// app should also unkey it by itself is night question J1, for Noel.
/// </summary>
/// <remarks>
/// <para><b>Why a moment after, not at once.</b> The order of the interlock
/// and the tune flag when the radio ends a tune itself (its tune timeout, an
/// SWR fold, an ATU end) was not measured (M6). If the flag comes first, the
/// key reads stranded for the instant until the interlock follows, and a
/// sentence said then would tell the operator the radio is still transmitting
/// as it stops. The bench's stranded keys lasted 4 to 56 seconds; our own
/// unkey moves the interlock within about 140 ms. So the sentence waits
/// <see cref="SayAfterMs"/> and is said only if the same stranded key is
/// still up.</para>
/// </remarks>
internal sealed class StrandedTuneNotice
{
    /// <summary>How long a stranded key must last before it is said.</summary>
    internal const int SayAfterMs = 500;

    private readonly Action<string, string> _retire;
    private readonly Action _say;

    /// <param name="retire">For tests: stands in for the arbiter's withdrawal.</param>
    /// <param name="say">For tests: stands in for the sentence.</param>
    internal StrandedTuneNotice(Action<string, string>? retire = null, Action? say = null)
    {
        _retire = retire ?? ((subject, why) => ScreenReaderOutput.Supersede(subject, why));
        _say = say ?? SayIt;
    }

    /// <summary>The sentence, queued and Critical: a cut one is said again, and it is retired the moment the key lets go.</summary>
    internal static void SayIt() => ScreenReaderOutput.Speak(Lexicon.Get("audio.tune.key_stranded"), SpeechIntent.Queue,
        VerbosityLevel.Critical, subject: SpeechSubject.TuneKeyStranded);

    /// <summary>
    /// <see cref="SayAfterMs"/> after stranded key <paramref name="episode"/>
    /// was recognised: say it if that same key is still stranded. True when
    /// said.
    /// </summary>
    /// <param name="strandedNow">The rig's <see cref="FlexBase.TuneKeyStranded"/> now.</param>
    /// <param name="episodeNow">The rig's <see cref="FlexBase.TuneKeyStrandedEpisode"/> now.</param>
    /// <param name="episode">The one recognised.</param>
    internal bool SayIfStillStranded(bool strandedNow, long episodeNow, long episode)
    {
        if (!strandedNow || episodeNow != episode)
        {
            Tracing.TraceLine("StrandedTune: episode " + episode + " is over before it was said; nothing said", TraceLevel.Info);
            return false;
        }
        Tracing.TraceLine("StrandedTune: episode " + episode + " still holds after " + SayAfterMs + " ms; said", TraceLevel.Info);
        _say();
        return true;
    }

    /// <summary>The key let go, or the radio went: an unheard sentence is no longer true. Any thread.</summary>
    internal void End(string why) => _retire(SpeechSubject.TuneKeyStranded, why);
}
