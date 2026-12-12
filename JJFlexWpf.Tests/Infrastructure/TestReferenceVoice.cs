using System.IO;
namespace JJFlexWpf.Tests.Infrastructure;

/// <summary>
/// The reference voice the audio tests measure: the first 32 seconds of the
/// shipped voice as it stood until main re-rendered it a little faster
/// (08e9b375, 113.0 s instead of 127.7 s), kept here so the tests own their
/// input. Their digests and thresholds were recorded from this recording, and a
/// change to the voice the app ships must not move them (found at the trial
/// merge of Sprint 49 into main, 2026-12-12). Every reader takes 12 to 32 s.
/// </summary>
public static class TestReferenceVoice
{
    public static string Path =>
        System.IO.Path.Combine(RepoPaths.RequireRoot(), "JJFlexWpf.Tests", "Fixtures", "reference-voice-first-32s.wav");
}
