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

    /// <summary>The newest stranded key this notice heard begin.</summary>
    private long _began;

    /// <summary>
    /// The newest stranded key whose first sentence is settled: said, or
    /// given up because the key ended first (repair round 2). Until a key is
    /// settled, its first sentence is this notice's, and the tune reminder
    /// leaves it alone: one owner, one sentence.
    /// </summary>
    private long _settled;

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
        // Already said, or its key ended (or the radio went) before this
        // moment came (repair round 2): nothing to say.
        if (!Settle(episode))
        {
            Tracing.TraceLine("StrandedTune: episode " + episode + " was already settled; nothing said", TraceLevel.Info);
            return false;
        }
        if (!strandedNow || episodeNow != episode)
        {
            Tracing.TraceLine("StrandedTune: episode " + episode + " is over before it was said; nothing said", TraceLevel.Info);
            return false;
        }
        Tracing.TraceLine("StrandedTune: episode " + episode + " still holds after " + SayAfterMs + " ms; said", TraceLevel.Info);
        _say();
        return true;
    }

    /// <summary>
    /// Whether stranded key <paramref name="episode"/> belongs to the rig the
    /// window holds now, as its newest (repair round 3, Codex's stranded
    /// recheck B2): a begin raised by a rig that has since been replaced, or
    /// posted and run after the replacement, is not this window's to say or
    /// to act on. Episode numbers are unique across rigs, so a replaced
    /// rig's number never matches the new rig's.
    /// </summary>
    internal static bool FromTheRigNow(FlexBase? rigNow, long episode) =>
        rigNow != null && episode > 0 && rigNow.TuneKeyStrandedEpisode == episode;

    /// <summary>Stranded key <paramref name="episode"/> began (repair round 2). On the thread that recognised it, before anything is posted: from here its first sentence is this notice's. Any thread.</summary>
    internal void Began(long episode)
    {
        long seen;
        do
        {
            seen = System.Threading.Interlocked.Read(ref _began);
            if (seen >= episode) return;
        }
        while (System.Threading.Interlocked.CompareExchange(ref _began, episode, seen) != seen);
    }

    /// <summary>
    /// Whether the first sentence of stranded key <paramref name="episodeNow"/>
    /// (the rig's current episode) is still this notice's to say: the tune
    /// reminder, due at the same moment, says nothing about a stranded key
    /// until it is settled (repair round 2). 0, no stranded key yet, is never
    /// this notice's.
    /// </summary>
    internal bool OwnsTheFirstSentence(long episodeNow) =>
        episodeNow > 0 && episodeNow > System.Threading.Interlocked.Read(ref _settled);

    /// <summary>Settle <paramref name="episode"/>; true when this call settled it.</summary>
    private bool Settle(long episode)
    {
        long seen;
        do
        {
            seen = System.Threading.Interlocked.Read(ref _settled);
            if (seen >= episode) return false;
        }
        while (System.Threading.Interlocked.CompareExchange(ref _settled, episode, seen) != seen);
        return true;
    }

    /// <summary>
    /// The key let go, the tone came back, or the radio went: an unheard
    /// sentence is no longer true, and a first sentence still waiting will not
    /// be said (repair round 2). Any thread.
    /// </summary>
    internal void End(string why)
    {
        Settle(System.Threading.Interlocked.Read(ref _began));
        _retire(SpeechSubject.TuneKeyStranded, why);
    }

    /// <summary>
    /// Stranded key <paramref name="episode"/> is over (repair round 4, Codex's
    /// stranded recheck 3): it is settled and its sentence retired, unless a
    /// newer stranded key has begun since, which an old end must not touch.
    /// An end delivered late, from a replaced rig or behind a newer strand,
    /// once settled the newest key and retired its warning unsaid. False when
    /// it was such an old end. Any thread.
    /// </summary>
    internal bool End(long episode, string why)
    {
        long began = System.Threading.Interlocked.Read(ref _began);
        if (episode < began)
        {
            Tracing.TraceLine("StrandedTune: the end of episode " + episode + " arrived after episode " + began
                + " began; it ends nothing of the newer one", TraceLevel.Info);
            return false;
        }
        // Its own end, or one that beat its own begin here: settled either way, so a begin after it says nothing.
        Settle(episode);
        _retire(SpeechSubject.TuneKeyStranded, why);
        return true;
    }
}
