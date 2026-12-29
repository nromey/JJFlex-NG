using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.PortableExecutable;
using Radios;
using OffOnValues = Radios.FlexBase.OffOnValues;

namespace JJFlexWpf
{
    public enum DenoiseSide { Radio, Pc }
    public enum DenoiseFamily { Spectral, Neural }

    /// <summary>
    /// Which of the two noise subjects an engine belongs to: the reducers, or
    /// the blankers and notches (ruled by Noel 2026-11-07, question 2: "I'd add
    /// a noise blankers and notches menu"). Every surface groups by this, so the
    /// menu, the layer's H list and favourites cannot disagree about where an
    /// engine lives.
    /// </summary>
    public enum DenoiseGroup { NoiseReduction, BlankersAndNotches }

    /// <summary>
    /// A radio engine's level: its range, how it steps, whether the radio
    /// reports it back, and the two doors to it. Every radio level a surface
    /// shows is read from here, so the menu, Home and the noise layer cannot
    /// give one level three ranges.
    /// </summary>
    /// <param name="ReportedBack">
    /// False only for a level the radio does not report: the value a surface
    /// shows for it is JJ Flexible's held intent, never a reading. NR Filter's
    /// was the one such level until FlexLib 4.3.19 removed it. Legacy NR, Spectral NR and Legacy Auto-Notch were held the
    /// same way until the Track E follow-up: the radio reports them as
    /// <c>nrl_level</c>, <c>nrs_level</c> and <c>anfl_level</c>, and the carried
    /// FlexLib patch (MIGRATION.md item 34, #1012, ruled S5) now parses them,
    /// so they follow the radio, connect included (ruled S12, 2026-11-11).
    /// </param>
    /// <param name="Held">
    /// For a held level, which one it is. Its write goes through
    /// <see cref="FlexBase.WriteHeldNoiseLevel"/>, never the ordinary setter,
    /// because FlexLib's setter drops a value equal to its own cached field,
    /// and for an unreported level that cache is not the radio's (repair
    /// round 1, B7). Null for every level the radio reports.
    /// </param>
    public sealed record RadioLevelSpec(int Min, int Max, bool ReportedBack,
        Func<FlexBase, int> Read, Action<FlexBase, int> Write, HeldNoiseLevel? Held = null)
    {
        /// <summary>A level the radio never reports back (NR Filter's was the last, until FlexLib 4.3.19): held as an intent, written through the held path.</summary>
        public static RadioLevelSpec HeldBy(HeldNoiseLevel held, int min, int max, Func<FlexBase, int> read) =>
            new(min, max, false, read, (r, v) => r.WriteHeldNoiseLevel(held, v), held);

        /// <summary>
        /// One step from <paramref name="value"/>: 1 at a time up to 15 and 5
        /// at a time above it (the design's choice, 2026-11-07, so the fine end
        /// where Legacy NR's old range lived keeps its fine steps). Clamped to
        /// the range; returns the value unchanged at an end.
        /// </summary>
        public int Step(int value, int direction)
        {
            value = Math.Clamp(value, Min, Max);
            int next;
            if (direction > 0) next = value < FineStepCeiling ? value + 1 : value + CoarseStep - ((value - FineStepCeiling) % CoarseStep);
            else next = value <= FineStepCeiling ? value - 1 : value - (((value - FineStepCeiling) % CoarseStep) == 0 ? CoarseStep : (value - FineStepCeiling) % CoarseStep);
            return Math.Clamp(next, Min, Max);
        }

        /// <summary>Levels at or below this step by one.</summary>
        public const int FineStepCeiling = 15;

        /// <summary>The step above <see cref="FineStepCeiling"/>.</summary>
        public const int CoarseStep = 5;
    }

    /// <summary>Told that an engine's hardware came, went or changed, and what keeps that engine from running now.</summary>
    internal interface IDenoiseHardwareListener
    {
        void HardwareChanged(string engineId, Unavailability reason);
    }

    public sealed record DenoiseEngineEntry(
        string Id, DenoiseSide Side, DenoiseFamily? Family, string LabelKey,
        IReadOnlyList<DenoiseDirection> Directions, Func<IReadOnlyDictionary<string, EngineSettingValue>, DenoiseDirection, IDenoiseEngine>? Factory = null,
        Func<DenoiseDirection, Unavailability>? Probe = null, RadioCapability? Capability = null,
        Func<FlexBase, OffOnValues>? ReadRadio = null, Action<FlexBase, OffOnValues>? WriteRadio = null,
        IReadOnlyList<EngineSettingDescriptor>? SettingDescriptors = null,
        DenoiseGroup Group = DenoiseGroup.NoiseReduction, RadioLevelSpec? Level = null, bool CwOnly = false,
        string? ReductionSetting = null, string? NoLevelKey = null)
    {
        // NoLevelKey (FlexLib 4.3.19): for a radio switch that HAD a level which
        // the radio library no longer offers (NR Filter's, Slice.NRFLevel removed),
        // the sentence a surface says where that level used to be reached, in
        // place of the general "a switch, nothing to adjust". Null for every
        // other engine.
        // ReductionSetting (#1019, S2 confirmed by Noel 2026-11-09 16:43): the
        // name of the computer engine's OWN reduction setting, when it has one
        // (DeepFilterNet3's limit, NR4's reduction, NNR's Depth, Captured noise's
        // amount). Such an engine shows that setting first and keeps the noise
        // floor in Advanced, default 0; an engine without one (RNNoise, NR2)
        // shows the floor first among its main controls.
        public IReadOnlyList<EngineSettingDescriptor> Settings => SettingDescriptors ?? Array.Empty<EngineSettingDescriptor>();
        // Factory (Sprint 49 Track H, item A): the starting values and the
        // DIRECTION the instance serves, so one catalog row builds a receive
        // channel or a transmit one. Only the helper engines (NR2, NNR) do
        // anything with it today: they open a channel of that direction on
        // the helper. The in-process engines run the same arithmetic either
        // way and ignore it.

        /// <summary>
        /// The factory for a caller that runs faster than real time and waits for
        /// each answer, for an engine whose work is done on a worker of its own
        /// in this process (NVIDIA noise reduction, #768); null when
        /// <see cref="Factory"/> already serves one.
        /// </summary>
        internal Func<IReadOnlyDictionary<string, EngineSettingValue>, DenoiseDirection, IDenoiseEngine>? OfflineFactory { get; init; }

        /// <summary>
        /// For an engine that needs something the operator can put right while JJ
        /// Flexible runs (#768): called when he turns it on, before it is built,
        /// it looks at the computer again on another thread and calls back there.
        /// Null for every other engine.
        /// </summary>
        internal Action<Action?>? LookAgain { get; init; }

        /// <summary>
        /// For the same engine, after it stopped: true when the computer is still
        /// being looked at for the reason, and then the action is called, on another
        /// thread, once it has been. Null for every other engine.
        /// </summary>
        internal Func<Action, bool>? AfterLook { get; init; }

        /// <summary>
        /// For the same engine, before anything is known of the computer: true when
        /// it has still to be looked at for the first time, and then the action is
        /// called, on another thread, once it has been, or once that has taken too
        /// long. Null for every other engine.
        /// </summary>
        internal Func<Action, bool>? AfterFirstLook { get; init; }

        /// <summary>
        /// For an engine whose hardware can go while the choice stays (#768): the
        /// engines that run in its place, best first, for this reason it cannot
        /// run, or null when the reason is not that its hardware is gone. The
        /// property is null for every other engine.
        /// </summary>
        internal Func<Unavailability, IReadOnlyList<string>?>? StandInsWhen { get; init; }

        /// <summary>
        /// For the same engine (ruled 2026-12-28): whether this reason means that
        /// this computer cannot run it at all and nothing the operator does with JJ
        /// Flexible open would change that. Its rows then say that it is unavailable,
        /// and asking for it says why and changes nothing. The property is null for
        /// every other engine, whose choice is kept until it can run.
        /// </summary>
        internal Func<Unavailability, bool>? NotOnThisComputer { get; init; }

        /// <summary>For the same engine: tell this listener, for as long as it lives, when the hardware comes, goes or changes.</summary>
        internal Action<IDenoiseHardwareListener>? TellHardware { get; init; }

        /// <summary>
        /// Told, off the audio thread, what a frame of this engine costs while it is
        /// what the transmit slot runs, and null when it no longer is. Only for an
        /// engine that measures it itself (<see cref="IDenoiseEngine.UnsharedFrameCostNanos"/>),
        /// and only in the live catalog.
        /// </summary>
        internal Action<long?>? TellFrameCost { get; init; }

        public bool Serves(DenoiseDirection direction) => Directions.Contains(direction);
        /// <summary>Whether it can run in the direction it is about to be used in (#1319: a helper offers its engines per direction; the in-process ones answer the same either way).</summary>
        public Unavailability Availability(DenoiseDirection direction) => Probe?.Invoke(direction) ?? Unavailability.LibraryMissing;

        /// <summary>A radio engine that is only a switch (Neural NR, FFT Auto-Notch): no level, so no default to return to.</summary>
        public bool IsSwitchOnly => Side == DenoiseSide.Radio && Level == null;
    }

    public sealed class DenoiseEngineCatalog
    {
        private static readonly DenoiseDirection[] Receive = { DenoiseDirection.Receive };
        private static readonly DenoiseDirection[] Both = { DenoiseDirection.Receive, DenoiseDirection.Transmit };
        public IReadOnlyList<DenoiseEngineEntry> Entries { get; }
        public DenoiseEngineCatalog(IEnumerable<DenoiseEngineEntry>? entries = null)
        {
            Entries = (entries ?? DefaultEntries(null, offlineWait: false)).ToArray();
            if (Entries.Select(e => e.Id).Distinct(StringComparer.Ordinal).Count() != Entries.Count)
                throw new ArgumentException("Duplicate engine id", nameof(entries));
        }
        /// <summary>
        /// The app's catalog for an OFFLINE render (Sprint 49 Track Q phase B,
        /// #262: the audition's twin of the transmit chain). The same rows as the
        /// app's own, except that NVIDIA noise reduction is built in its waiting
        /// form and both helper engines are built on
        /// <paramref name="host"/> with <c>offlineWait</c> on, so a caller faster
        /// than real time waits for each answer and gets exactly the live delay,
        /// instead of falling late and having the bank send those frames dry. A
        /// helper row added later gets the offline form for free, because every
        /// helper row is built through the one private factory below; and the
        /// live catalog cannot get it by accident, because only this method asks
        /// for it. Its probes ask <paramref name="host"/>, so a test's stub host is
        /// judged by itself and never by the app's default helper.
        /// </summary>
        internal static DenoiseEngineCatalog ForOfflineRender(WdspHost host) =>
            new(DefaultEntries(host ?? throw new ArgumentNullException(nameof(host)), offlineWait: true));

        public DenoiseEngineEntry? Find(string id) => Entries.FirstOrDefault(e => e.Id == id);
        public static string UnavailabilityKey(Unavailability reason) => "audio.denoise.unavailable." + reason.ToString().ToLowerInvariant();

        /// <summary>
        /// Every engine in the order every surface lists them: by subject
        /// (reducers first), then the radio's before the computer's, each in
        /// catalog order. One ordering, so the menu, Home, the layer's
        /// brackets and Settings' favourites list read the same sequence.
        /// </summary>
        public IEnumerable<DenoiseEngineEntry> InSurfaceOrder() =>
            Entries.OrderBy(e => e.Group).ThenBy(e => e.Side == DenoiseSide.Radio ? 0 : 1)
                   .ThenBy(e => e.Side == DenoiseSide.Pc ? (e.Family == DenoiseFamily.Spectral ? 0 : 1) : 0);

        /// <summary>
        /// Legacy NR's level range, held in ONE constant (ruled 2026-11-07,
        /// question 18: "lean toward using it", 1 to 100, test first). The
        /// two doors limited it to 1 to 15 until this build. If the 8600
        /// reading (open fact 3) shows the radio ignores the top of the range,
        /// narrowing it back is this line.
        /// </summary>
        public const int LegacyNrLevelMax = 100;

        /// <summary>Legacy NR's lowest level, as the doors always had it.</summary>
        public const int LegacyNrLevelMin = 1;

        /// <summary>
        /// The NNR descriptors the helper offers, mirrored here so the slot can
        /// hold every lever as an intent before the helper has ever started
        /// (Sprint 49 Track E, E1; Track A's report, the descriptor list). The
        /// live handshake stays the truth for a running session: a helper that
        /// offers something different is traced by <see cref="WdspHelperEngine"/>
        /// and its own descriptors govern that engine.
        /// </summary>
        public static readonly IReadOnlyList<EngineSettingDescriptor> NnrMirror = new[]
        {
            new EngineSettingDescriptor("model", "audio.denoise.nnr.model", EngineSettingKind.Choice,
                new EngineSettingValue(0, "standard"), ChangesLatency: true, Options: new[]
                {
                    new EngineSettingOption("standard", "audio.denoise.nnr.model.standard"),
                    new EngineSettingOption("premium", "audio.denoise.nnr.model.premium"),
                    new EngineSettingOption("standard_cw", "audio.denoise.nnr.model.standard_cw"),
                    new EngineSettingOption("premium_cw", "audio.denoise.nnr.model.premium_cw"),
                }),
            new EngineSettingDescriptor("mask_floor_db", "audio.denoise.nnr.mask_floor_db", EngineSettingKind.Number,
                new EngineSettingValue(-25), -50, -10, 1, "audio.unit.decibels"),
        };

        /// <summary>
        /// About how long a computer engine that runs in this process delays the
        /// audio, in milliseconds, before it runs and reports its own figure: RNNoise
        /// by its chosen model (#1019: v0.1.1 about 10 ms, the 0.2 models about 20),
        /// DeepFilterNet3 (30) and NR4 (11), each fixed by its build. Null for any
        /// other engine.
        /// </summary>
        public static int? ExpectedEngineDelayMs(string engineId, string? model) => engineId switch
        {
            "rnnoise" => (int)Math.Round(RnnoiseModels.LatencySamples(model ?? RnnoiseModels.Default) / 48.0),
            // Fixed by the model (Sprint 49 Track H2 bench round, item 4: it said no
            // delay on transmit, and the bench measured exactly this, 1,440 samples).
            "deepfilternet3" => (int)Math.Round(DeepFilterNet3Engine.LatencyAtFrame(480) / 48.0),
            // NR4's live shape is fixed, so its delay is known before it runs as
            // well (#1152: it said nothing until it had processed audio; the
            // bench of 2026-11-18 measured 512 samples).
            "nr4" => (int)Math.Round(SpecbleachEngine.LiveLatencySamples / 48.0),
            _ => null,
        };

        /// <summary>The NR2 descriptors the helper offers, mirrored for the same reason as <see cref="NnrMirror"/>. All five are Advanced (ruled, question 15); NR2's normal lever is Strength.</summary>
        public static readonly IReadOnlyList<EngineSettingDescriptor> Nr2Mirror = new[]
        {
            new EngineSettingDescriptor("gain_method", "audio.denoise.nr2.gain_method", EngineSettingKind.Choice,
                new EngineSettingValue(0, "gamma"), Advanced: true, Options: new[]
                {
                    new EngineSettingOption("linear", "audio.denoise.nr2.gain_method.linear"),
                    new EngineSettingOption("log", "audio.denoise.nr2.gain_method.log"),
                    new EngineSettingOption("gamma", "audio.denoise.nr2.gain_method.gamma"),
                    new EngineSettingOption("trained", "audio.denoise.nr2.gain_method.trained"),
                }),
            new EngineSettingDescriptor("noise_estimator", "audio.denoise.nr2.noise_estimator", EngineSettingKind.Choice,
                new EngineSettingValue(0, "osms"), Advanced: true, Options: new[]
                {
                    new EngineSettingOption("osms", "audio.denoise.nr2.noise_estimator.osms"),
                    new EngineSettingOption("mmse", "audio.denoise.nr2.noise_estimator.mmse"),
                    new EngineSettingOption("nstat", "audio.denoise.nr2.noise_estimator.nstat"),
                }),
            new EngineSettingDescriptor("artefact_elimination", "audio.denoise.nr2.artefact_elimination", EngineSettingKind.Choice,
                new EngineSettingValue(0, "on"), Advanced: true, Options: new[]
                {
                    new EngineSettingOption("off", "audio.denoise.nr2.artefact_elimination.off"),
                    new EngineSettingOption("on", "audio.denoise.nr2.artefact_elimination.on"),
                }),
            // -0.5 is what WDSP 2.2.0 creates it at, and what the helper built on
            // 2.2.0 offers (WDSP 2.11, and the helper built on it, had -2).
            new EngineSettingDescriptor("trained_t1", "audio.denoise.nr2.trained_t1", EngineSettingKind.Number,
                new EngineSettingValue(-0.5), -5, 5, 0.1, Advanced: true, ShownWhen: ("gain_method", "trained")),
            new EngineSettingDescriptor("trained_t2", "audio.denoise.nr2.trained_t2", EngineSettingKind.Number,
                new EngineSettingValue(0.2), 0.02, 0.3, 0.01, Advanced: true, ShownWhen: ("gain_method", "trained")),
        };

        /// <summary>
        /// About how long a helper engine delays the audio, in milliseconds, for
        /// the "Say delays" clause spoken when one is chosen, before its channel
        /// has opened and reported its own figure. From Track A's measured
        /// latencies (2026-11-05: NNR 2,454 samples, Premium CW 2,070, NR2
        /// 4,064, all at 48 kHz) plus the pipeline's frames in flight
        /// (<see cref="WdspPipelineDepth"/>), which the engine adds. Null for an
        /// engine that is not a helper engine.
        /// </summary>
        public static int? ExpectedHelperDelayMs(string engineId, string? model)
        {
            int samples = engineId switch
            {
                "nnr" => model == "premium_cw" ? 2070 : 2454,
                "nr2" => 4064,
                _ => -1,
            };
            if (samples < 0) return null;
            samples += WdspPipelineDepth.For(engineId, model) * 480;
            return (int)Math.Round(samples / 48.0);
        }

        /// <summary>The mirror for a helper engine id, or null.</summary>
        public static IReadOnlyList<EngineSettingDescriptor>? HelperMirror(string engineId) => engineId switch
        {
            "nnr" => NnrMirror,
            "nr2" => Nr2Mirror,
            _ => null,
        };

        /// <summary>
        /// Where a helper's live offer differs from <see cref="HelperMirror"/>:
        /// a short description for the trace, or null when they agree (or the
        /// engine has no mirror). Compares names, kinds, ranges, steps, defaults,
        /// options and whether each changes latency.
        /// </summary>
        public static string? MirrorDisagreement(string engineId, IReadOnlyList<EngineSettingDescriptor> offered)
        {
            var mirror = HelperMirror(engineId);
            if (mirror == null) return null;
            var problems = new List<string>();
            foreach (var m in mirror)
            {
                var o = offered.FirstOrDefault(x => x.Name == m.Name);
                if (o == null) { problems.Add(m.Name + " not offered"); continue; }
                if (o.Kind != m.Kind || o.Min != m.Min || o.Max != m.Max || o.Step != m.Step || o.ChangesLatency != m.ChangesLatency
                    || o.Default.Number != m.Default.Number || o.Default.Choice != m.Default.Choice
                    || !(o.Options ?? Array.Empty<EngineSettingOption>()).Select(x => x.Name)
                        .SequenceEqual((m.Options ?? Array.Empty<EngineSettingOption>()).Select(x => x.Name)))
                    problems.Add(m.Name + " differs");
            }
            foreach (var o in offered)
                if (mirror.All(m => m.Name != o.Name)) problems.Add(o.Name + " is new");
            return problems.Count == 0 ? null : string.Join(", ", problems);
        }

        /// <summary>
        /// The one way a helper row builds its engine (Track Q phase B). A null
        /// <paramref name="host"/> is the app's own, resolved when an engine is
        /// built, exactly as the public <see cref="WdspHelperEngine"/> constructor
        /// does, so the live catalog builds what it always built: the default
        /// host, the default pipeline depth, no offline wait.
        /// </summary>
        private static Func<IReadOnlyDictionary<string, EngineSettingValue>, DenoiseDirection, IDenoiseEngine> HelperFactory(
            string engineId, WdspHost? host, bool offlineWait) =>
            (initial, direction) => new WdspHelperEngine(host ?? WdspHost.Default, engineId, direction, initial,
                pipelineDepth: null, offlineWait: offlineWait);

        /// <summary>A helper row's probe: the app's (which never creates the default host) for the live catalog, the given host's otherwise. Neither starts anything.</summary>
        private static Func<DenoiseDirection, Unavailability> HelperProbe(string engineId, WdspHost? host) =>
            host == null ? d => WdspHelperEngine.Probe(engineId, d) : d => host.Probe(engineId, d);

        private static IDenoiseEngine NvidiaOffline(IReadOnlyDictionary<string, EngineSettingValue> initial, DenoiseDirection direction) =>
            new NvidiaNoiseEngine(NvidiaRuntime.Default, initial, new NvidiaNoiseEngine.Options
            { WaitForAnswers = true, FramesBehind = NvidiaNoiseEngine.FramesBehindIn(direction) });

        private static IDenoiseEngine NvidiaLive(IReadOnlyDictionary<string, EngineSettingValue> initial, DenoiseDirection direction) =>
            new NvidiaNoiseEngine(NvidiaRuntime.Default, initial, new NvidiaNoiseEngine.Options
            { FramesBehind = NvidiaNoiseEngine.FramesBehindIn(direction) });

        private static IEnumerable<DenoiseEngineEntry> DefaultEntries(WdspHost? host, bool offlineWait)
        {
            // ── Noise Reduction: the radio's reducers ──
            yield return new("radio_nr", DenoiseSide.Radio, null, "audio.denoise.radio_nr", Receive,
                ReadRadio: r => r.NoiseReduction, WriteRadio: (r, v) => r.NoiseReduction = v,
                Level: new RadioLevelSpec(FlexBase.NoiseReductionValueMin, FlexBase.NoiseReductionValueMax, true,
                    r => r.NoiseReductionLevel, (r, v) => r.NoiseReductionLevel = v));
            yield return new("radio_nrl", DenoiseSide.Radio, null, "audio.denoise.radio_nrl", Receive,
                ReadRadio: r => r.NoiseReductionLegacy, WriteRadio: (r, v) => r.NoiseReductionLegacy = v,
                Level: new RadioLevelSpec(LegacyNrLevelMin, LegacyNrLevelMax, true,
                    r => r.NoiseReductionLegacyLevel, (r, v) => r.NoiseReductionLegacyLevel = v));
            yield return new("radio_rnn", DenoiseSide.Radio, null, "audio.denoise.radio_rnn", Receive,
                Capability: RadioCapability.NoiseReductionNeural,
                ReadRadio: r => r.NeuralNoiseReduction, WriteRadio: (r, v) => r.NeuralNoiseReduction = v);
            yield return new("radio_nrs", DenoiseSide.Radio, null, "audio.denoise.radio_nrs", Receive,
                Capability: RadioCapability.NoiseReductionSpectral,
                ReadRadio: r => r.SpectralNoiseReduction, WriteRadio: (r, v) => r.SpectralNoiseReduction = v,
                Level: new RadioLevelSpec(FlexBase.SpectralNoiseReductionValueMin, FlexBase.SpectralNoiseReductionValueMax, true,
                    r => r.SpectralNoiseReductionLevel, (r, v) => r.SpectralNoiseReductionLevel = v));
            // FlexLib 4.3.19 removed NR Filter's level (Slice.NRFLevel): the
            // switch stays, and where the level was reached the row says it has
            // none (NoLevelKey). Whether nrf_wlen becomes a control is Noel's call.
            yield return new("radio_nrf", DenoiseSide.Radio, null, "audio.denoise.radio_nrf", Receive,
                Capability: RadioCapability.NoiseReductionFilter,
                ReadRadio: r => r.NoiseReductionFilter, WriteRadio: (r, v) => r.NoiseReductionFilter = v,
                NoLevelKey: "audio.noise_surface.no_level_in_library");

            // ── Noise Reduction: the computer's, spectral first, then neural ──
            yield return new("nr2", DenoiseSide.Pc, DenoiseFamily.Spectral, "audio.denoise.nr2", Both,
                HelperFactory("nr2", host, offlineWait), HelperProbe("nr2", host),
                SettingDescriptors: Nr2Mirror);
            yield return new("nr4", DenoiseSide.Pc, DenoiseFamily.Spectral, "audio.denoise.nr4", Both,
                (initial, direction) => new SpecbleachEngine(initial, estimator: SpecbleachEngine.EstimatorFrom(initial),
                    settleAtStart: direction == DenoiseDirection.Receive), // never on transmit: it dulls the first words (#1555)
                _ => SpecbleachEngine.Probe(), SettingDescriptors: SpecbleachEngine.SettingDescriptors, ReductionSetting: "reduction_db");
            yield return new("spectral_capture", DenoiseSide.Pc, DenoiseFamily.Spectral, "audio.denoise.spectral_capture", Receive,
                (_, _) => new SpectralCaptureEngine(), _ => Unavailability.None, SettingDescriptors: SpectralCaptureEngine.SettingDescriptors,
                ReductionSetting: "subtraction_amount");
            yield return new("rnnoise", DenoiseSide.Pc, DenoiseFamily.Neural, "audio.denoise.rnnoise", Both,
                (initial, _) => new RnnoiseEngine(model: initial.TryGetValue("model", out var model) && model.Choice is string m ? m : RnnoiseModels.Default),
                _ => RnnoiseEngine.Probe(RnnoiseModels.Default), SettingDescriptors: RnnoiseEngine.SettingDescriptors);
            yield return new("deepfilternet3", DenoiseSide.Pc, DenoiseFamily.Neural, "audio.denoise.deepfilternet3", Both,
                (initial, _) => new DeepFilterNet3Engine((float)initial["attenuation_limit_db"].Number), _ => ProbeDeepFilter(), SettingDescriptors: DeepFilterNet3Engine.SettingDescriptors,
                ReductionSetting: "attenuation_limit_db");
            yield return new("nnr", DenoiseSide.Pc, DenoiseFamily.Neural, "audio.denoise.nnr", Both,
                HelperFactory("nnr", host, offlineWait), HelperProbe("nnr", host),
                SettingDescriptors: NnrMirror, ReductionSetting: "mask_floor_db");
            // NVIDIA noise reduction (#768) runs on a runtime the operator installs,
            // so the row is always listed and its probe says what is missing.
            yield return new(NvidiaRuntime.EngineId, DenoiseSide.Pc, DenoiseFamily.Neural, "audio.denoise.nvidia_afx", Both,
                offlineWait ? NvidiaOffline : NvidiaLive,
                _ => NvidiaRuntime.Default.Probe(), SettingDescriptors: NvidiaNoiseEngine.SettingDescriptors,
                ReductionSetting: NvidiaNoiseEngine.StrengthSetting)
            { OfflineFactory = NvidiaOffline, LookAgain = then => NvidiaRuntime.Default.LookBecauseChosen(then),
                AfterLook = then => NvidiaRuntime.Default.AfterLook(then), AfterFirstLook = then => NvidiaRuntime.Default.AfterFirstLook(then),
                StandInsWhen = reason => NvidiaRuntime.Default.StandInsWhen(reason),
                NotOnThisComputer = reason => NvidiaRuntime.Default.NotOnThisComputer(reason), TellHardware = offlineWait ? null : slot => NvidiaRuntime.Default.Tell(slot),
                TellFrameCost = offlineWait ? null : nanos => TxCallbackRate.SetUnsharedFrameCost(nanos, EngineTimings.Note) };

            // ── Noise Blankers and Notches: the radio's ──
            yield return new("radio_nb", DenoiseSide.Radio, null, "audio.denoise.radio_nb", Receive,
                ReadRadio: r => r.NoiseBlanker, WriteRadio: (r, v) => r.NoiseBlanker = v, Group: DenoiseGroup.BlankersAndNotches,
                Level: new RadioLevelSpec(FlexBase.NoiseBlankerValueMin, FlexBase.NoiseBlankerValueMax, true,
                    r => r.NoiseBlankerLevel, (r, v) => r.NoiseBlankerLevel = v));
            yield return new("radio_wnb", DenoiseSide.Radio, null, "audio.denoise.radio_wnb", Receive,
                ReadRadio: r => r.WidebandNoiseBlanker, WriteRadio: (r, v) => r.WidebandNoiseBlanker = v, Group: DenoiseGroup.BlankersAndNotches,
                Level: new RadioLevelSpec(FlexBase.NoiseBlankerValueMin, FlexBase.NoiseBlankerValueMax, true,
                    r => r.WidebandNoiseBlankerLevel, (r, v) => r.WidebandNoiseBlankerLevel = v));
            yield return new("radio_anf", DenoiseSide.Radio, null, "audio.denoise.radio_anf", Receive,
                ReadRadio: r => r.ANF, WriteRadio: (r, v) => r.ANF = v, Group: DenoiseGroup.BlankersAndNotches,
                Level: new RadioLevelSpec(FlexBase.AutoNotchLevelMin, FlexBase.AutoNotchLevelMax, true,
                    r => r.AutoNotchLevel, (r, v) => r.AutoNotchLevel = v));
            yield return new("radio_anfl", DenoiseSide.Radio, null, "audio.denoise.radio_anfl", Receive,
                ReadRadio: r => r.AutoNotchLegacy, WriteRadio: (r, v) => r.AutoNotchLegacy = v, Group: DenoiseGroup.BlankersAndNotches,
                Level: new RadioLevelSpec(FlexBase.AutoNotchLegacyLevelMin, FlexBase.AutoNotchLegacyLevelMax, true,
                    r => r.AutoNotchLegacyLevel, (r, v) => r.AutoNotchLegacyLevel = v));
            yield return new("radio_anft", DenoiseSide.Radio, null, "audio.denoise.radio_anft", Receive,
                Capability: RadioCapability.AutoNotchFft,
                ReadRadio: r => r.AutoNotchFFT, WriteRadio: (r, v) => r.AutoNotchFFT = v, Group: DenoiseGroup.BlankersAndNotches);
            yield return new("radio_apf", DenoiseSide.Radio, null, "audio.denoise.radio_apf", Receive,
                ReadRadio: r => r.APF, WriteRadio: (r, v) => r.APF = v, Group: DenoiseGroup.BlankersAndNotches, CwOnly: true,
                Level: new RadioLevelSpec(FlexBase.AutoPeakLevelMin, FlexBase.AutoPeakLevelMax, true,
                    r => r.AutoPeakLevel, (r, v) => r.AutoPeakLevel = v));
        }

        private static Unavailability ProbeDeepFilter()
        {
            string? library;
            try { library = DeepFilterNet3Engine.LibraryLocator?.Invoke(); }
            catch { return Unavailability.LibraryMissing; }
            library ??= DeepFilterNet3Engine.DefaultLibraryPath();
            if (!File.Exists(library)) return Unavailability.LibraryMissing;
            return File.Exists(Path.Combine(Path.GetDirectoryName(library) ?? "", DeepFilterNet3Engine.ModelFileName))
                ? Unavailability.None : Unavailability.ModelMissing;
        }
    }
}
