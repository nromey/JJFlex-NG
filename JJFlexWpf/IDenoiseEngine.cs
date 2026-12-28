using System;
using System.Collections.Generic;

namespace JJFlexWpf
{
    /// <summary>
    /// Whose timings may be written where they can leave this computer: the
    /// diagnostic log, the output transcript, and everything that carries them.
    /// NVIDIA's licence does not let anybody pass on how fast its runtime is or
    /// how much it delays the audio (#768), so such a figure, a speed test's
    /// verdict, or how many frames were late or failed is never written there: the line stands without it, with <see cref="Note"/> where it would
    /// have been. That also covers a pair or a total NVIDIA's engine is part of.
    /// What the operator is shown and told on this computer is not touched.
    /// </summary>
    public static class EngineTimings
    {
        /// <summary>Stands in a log where a figure would be.</summary>
        public const string Note = "WORDING PLACEHOLDER: (in a log, in place of a figure) NVIDIA's timings are left out because its licence does not allow sharing them";

        /// <summary>False for an engine whose timings stay on this computer.</summary>
        public static bool MayBeShared(string? engineId) => !string.Equals(engineId, "nvidia_afx", System.StringComparison.Ordinal);
    }

    /// <summary>
    /// A mono, fixed-frame noise reducer: one channel in, one channel
    /// out, exactly <see cref="FrameLength"/> samples at a time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Mono on purpose (#732).</b> Every engine behind this interface sees
    /// ONE channel. Stereo is the job of <see cref="PerChannelDenoiserBank"/>,
    /// which holds one engine per channel, so a slice panned right is cleaned
    /// as itself and never replaced by the left channel. The providers used to
    /// fold to channel 0 and copy the result everywhere; making the engine
    /// mono-only is what keeps that from coming back through a new engine.
    /// </para>
    /// <para>
    /// <b>Samples are floats in [-1, 1].</b> An engine that wants another
    /// range (RNNoise works in the 16-bit range) does its own scaling inside
    /// <see cref="ProcessFrame"/>; callers never scale for an engine.
    /// </para>
    /// <para>
    /// <b>Engines hold state between frames</b> (that is how they learn the
    /// noise), so one instance must only ever be fed one continuous channel.
    /// Never alternate two sources through one instance.
    /// </para>
    /// </remarks>
    public interface IDenoiseEngine : IDisposable
    {
        /// <summary>Short stable identifier, for traces and the offline bench ("rnnoise", "deepfilternet3").</summary>
        string Id { get; }

        /// <summary>The only sample rate the engine works at, in Hz.</summary>
        int SampleRate { get; }

        /// <summary>Samples per frame. <see cref="ProcessFrame"/> takes exactly this many.</summary>
        int FrameLength { get; }

        /// <summary>
        /// False when the engine cannot process right now: its native library
        /// is missing or failed to load, its model would not initialise, or
        /// (for an engine that lives outside this process) the thing doing the
        /// work has gone away. <b>It may change at any time, in either
        /// direction</b>, so callers read it per frame rather than once at
        /// construction; <see cref="PerChannelDenoiserBank"/> does.
        /// </summary>
        bool IsAvailable { get; }
        Unavailability Unavailability => IsAvailable ? Unavailability.None : Unavailability.InitFailed;
        string UnavailabilityDetail => "";
        /// <summary>
        /// True once this instance has stopped for good, so only a new one can run
        /// (#768). Any thread, no wait: the slot reads it for every buffer, says
        /// so once, and builds a new instance when the engine is chosen again.
        /// </summary>
        bool GaveUp => false;

        /// <summary>
        /// What one frame costs, in nanoseconds, for an engine that measures it itself
        /// and whose figure may not leave this computer (<see cref="EngineTimings"/>).
        /// The transmit slot tells the microphone's callback rate for as long as the
        /// engine runs there. Null for every other engine, and until it can run.
        /// </summary>
        long? UnsharedFrameCostNanos => null;
        IReadOnlyList<EngineSettingDescriptor> Settings => Array.Empty<EngineSettingDescriptor>();
        EngineSettingValue GetSetting(string name) => throw new ArgumentException("Unknown setting", nameof(name));
        bool TrySetSetting(string name, EngineSettingValue value) => false;

        /// <summary>
        /// How far the engine's output lags its input, in samples at
        /// <see cref="SampleRate"/>, not counting any frame carry the caller
        /// adds. A property of the engine's algorithm (its analysis window and
        /// look-ahead), so it is a fact to report, never a setting.
        /// </summary>
        int LatencySamples { get; }

        /// <summary>
        /// How much further back than <see cref="LatencySamples"/> a sound it was given
        /// may still be in what it gives, in samples. After a stop the bank gives the
        /// unprocessed signal for that much longer (<see cref="PerChannelDenoiserBank.ClearCarry"/>).
        /// Any thread, no wait. 0 for an engine whose delay is all it holds.
        /// </summary>
        int RememberedSamples => 0;

        /// <summary>
        /// Denoise one frame. Both spans are exactly <see cref="FrameLength"/>
        /// long, samples in [-1, 1]. Input and output may not overlap.
        /// </summary>
        /// <remarks>
        /// False is an expected late frame, not a failure. May throw. <see cref="PerChannelDenoiserBank"/> treats a throw, like
        /// an unavailable engine, as "pass this frame through unprocessed": the
        /// audio thread is never stalled, never silenced and never handed the
        /// exception.
        /// </remarks>
        bool ProcessFrame(ReadOnlySpan<float> input, Span<float> output);

        /// <summary>
        /// Start again: no sound given before this is heard after it. Engines also forget
        /// what they learned, as if newly created, except NVIDIA's, which cannot
        /// (<see cref="NvidiaNoiseEngine.Reset"/>).
        /// </summary>
        void Reset();
    }
}
