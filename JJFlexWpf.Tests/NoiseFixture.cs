using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using JJTrace;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// A noise controller over fakes, for Track E's windowless test classes: a
/// fake radio, a speaker that records every sentence, a hand-cranked
/// scheduler, an in-memory intent store, and a receive pipeline whose
/// computer engines are fake engines carrying the REAL descriptors.
/// </summary>
internal sealed class NoiseFixture : IDisposable
{
    internal sealed class FakeRadio : INoiseRadio
    {
        public string Serial { get; set; } = "1234-5678";
        public string Mode { get; set; } = "USB";
        /// <summary>The transmit slice's mode when it differs from the active slice's (slice-mode round); null reads <see cref="Mode"/>.</summary>
        public string? TransmitModeOverride { get; set; }
        string INoiseRadio.TransmitMode => TransmitModeOverride ?? Mode;
        /// <summary>The slice the fake reads; a test switches it, with the values, to model the radio activating another slice.</summary>
        public object? SliceIdentity { get; set; } = "slice A";
        public bool PcAudioOn { get; set; } = true;
        public bool Transmitting { get; set; }
        public Dictionary<string, bool> Switches { get; } = new();
        public Dictionary<string, int> Levels { get; } = new();
        public List<string> Writes { get; } = new();
        public Dictionary<RadioCapability, string> Refused { get; } = new();
        public bool ReadSwitch(DenoiseEngineEntry e) => Switches.TryGetValue(e.Id, out var on) && on;
        public void WriteSwitch(DenoiseEngineEntry e, bool on) { Writes.Add(e.Id + "=" + (on ? "on" : "off")); Switches[e.Id] = on; }
        public int ReadLevel(DenoiseEngineEntry e) => Levels.TryGetValue(e.Id, out var l) ? l : 0;
        public void WriteLevel(DenoiseEngineEntry e, int level)
        {
            Writes.Add(e.Id + ".level=" + level);
            if (RefusesLevel?.Invoke(level) != true) Levels[e.Id] = level;
        }
        /// <summary>#1553: a level this radio refuses reads back as the old one.</summary>
        public Func<int, bool>? RefusesLevel { get; set; }
        /// <summary>#1553: above 0, the controller waits this long before it says a level was set; 0 for every older test.</summary>
        public int LevelAnswerMs { get; set; }
        public bool LevelWriteSent { get; set; } = true;
        public System.Threading.Tasks.Task<bool> LevelWriteDrain => System.Threading.Tasks.Task.FromResult(LevelWriteSent);
        public string? CapabilityRefusal(RadioCapability c) => Refused.TryGetValue(c, out var why) ? why : null;
        public bool CapabilityClosed(RadioCapability c) => Refused.ContainsKey(c);
        public bool ClosedByHardware(RadioCapability c) => Refused.TryGetValue(c, out var why) && why.Contains("model");

        // Sprint 49 noise keys: the radio's own graphic equaliser. A side with
        // no entry has not been reported. With LagEqWrites a write is queued,
        // as the rig's command queue queues it, and lands only at FlushEq.
        public Dictionary<DenoiseDirection, FlexBase.EqSettings> RadioEq { get; } = new();
        public List<string> EqWrites { get; } = new();
        public List<DenoiseDirection> EqRequests { get; } = new();
        public bool LagEqWrites { get; set; }
        private readonly List<(DenoiseDirection Side, FlexBase.EqSettings Eq)> _queuedEq = new();
        public FlexBase.EqSettings? ReadRadioEqualizer(DenoiseDirection side) => RadioEq.TryGetValue(side, out var eq) ? Copy(eq) : null;
        public bool WriteRadioEqualizer(DenoiseDirection side, FlexBase.EqSettings eq)
        {
            if (!RadioEq.ContainsKey(side)) return false;
            EqWrites.Add(side + ":" + (eq.Enabled ? "on" : "off") + ":" + string.Join(",", Enumerable.Range(0, 9).Select(i => FlexBase.GetEqBand(eq, i))));
            if (LagEqWrites) _queuedEq.Add((side, Copy(eq))); else RadioEq[side] = Copy(eq);
            return true;
        }
        public void RequestRadioEqualizer(DenoiseDirection side) => EqRequests.Add(side);
        public void FlushEq() { foreach (var (side, eq) in _queuedEq) RadioEq[side] = eq; _queuedEq.Clear(); }
        /// <summary>Only the oldest queued write lands (noise keys repair 1): the radio has echoed one apply of several.</summary>
        public void FlushOneEq() { if (_queuedEq.Count == 0) return; var (side, eq) = _queuedEq[0]; RadioEq[side] = eq; _queuedEq.RemoveAt(0); }
        public static FlexBase.EqSettings Copy(FlexBase.EqSettings from)
        {
            var to = new FlexBase.TxEqSettings { Enabled = from.Enabled };
            for (int i = 0; i < 9; i++) FlexBase.SetEqBand(to, i, FlexBase.GetEqBand(from, i));
            return to;
        }
    }

    internal sealed class Speaker : INoiseSpeaker
    {
        public VerbosityLevel Verbosity { get; set; } = VerbosityLevel.Chatty;
        public List<(string Text, string Subject, VerbosityLevel Level)> Said { get; } = new();
        public void Say(string text, string subject, VerbosityLevel level) => Said.Add((text, subject, level));
        /// <summary>The sentences said after what was being said rather than over it (<see cref="INoiseSpeaker.SayAfter"/>), by their index in <see cref="Said"/>.</summary>
        public HashSet<int> SaidAfter { get; } = new();
        public void SayAfter(string text, string subject, VerbosityLevel level) { SaidAfter.Add(Said.Count); Said.Add((text, subject, level)); }
        /// <summary>Every subject the controller declared obsolete (<see cref="INoiseSpeaker.Retire"/>), with its reason.</summary>
        public List<(string Subject, string Why)> Retired { get; } = new();
        /// <summary>How many sentences had been said when each <see cref="Retired"/> entry was made, so a test can show a retirement came before a sentence.</summary>
        public List<int> RetiredAt { get; } = new();
        public void Retire(string subject, string why) { Retired.Add((subject, why)); RetiredAt.Add(Said.Count); }
        public string Last => Said.Count == 0 ? "" : Said[^1].Text;
        public void Clear() { Said.Clear(); SaidAfter.Clear(); }
    }

    /// <summary>Its own lock: the first look at the computer's cards asks from a thread of its own, as the shipped timers may be asked.</summary>
    internal sealed class Scheduler : INoiseScheduler
    {
        private readonly List<(Action Action, Handle Handle)> _queue = new();
        private sealed class Handle : IDisposable { public bool Cancelled; public void Dispose() => Cancelled = true; }
        public IDisposable After(TimeSpan delay, Action action) { var h = new Handle(); lock (_queue) { _queue.Add((action, h)); Delays.Add(delay); } return h; }
        /// <summary>Every delay asked for, in order: the hand-cranked queue runs at <see cref="RunAll"/> whatever the delay, so a test that cares about one reads it here.</summary>
        public List<TimeSpan> Delays { get; } = new();
        public int Pending { get { lock (_queue) return _queue.Count(q => !q.Handle.Cancelled); } }
        public void RunAll()
        {
            (Action Action, Handle Handle)[] now;
            lock (_queue) { now = _queue.ToArray(); _queue.Clear(); }
            foreach (var (action, handle) in now) if (!handle.Cancelled) action();
        }
    }

    internal sealed class Intents : INoiseIntentStore
    {
        public Dictionary<(string, string), int> Held { get; } = new();
        public int? Get(string serial, string id) => Held.TryGetValue((serial, id), out var l) ? l : null;
        public void Set(string serial, string id, int level) => Held[(serial, id)] = level;
    }

    internal sealed class CwCost : INnrCwCostSource
    {
        public double? PremiumCw99thPercentileMs { get; set; }
        /// <summary>How many measurements the figure is the median of (Sprint 49 Track K2); 1 by default, and 0 whenever there is no figure.</summary>
        public int Measurements { get; set; } = 1;
        /// <summary>How many times the controller read the source.</summary>
        public int Reads { get; private set; }
        public NnrCwCost ReadPremiumCw()
        {
            Reads++;
            return new NnrCwCost(PremiumCw99thPercentileMs, PremiumCw99thPercentileMs is null ? 0 : Measurements);
        }
    }

    internal sealed class Engine : IDenoiseEngine
    {
        private readonly Dictionary<string, EngineSettingValue> _values = new();
        private readonly Func<bool> _available;
        public Engine(string id, IReadOnlyList<EngineSettingDescriptor> settings, IReadOnlyDictionary<string, EngineSettingValue> initial, int latency,
            Func<bool>? available = null)
        {
            Id = id; Settings = settings; LatencySamples = latency; _available = available ?? (() => true);
            foreach (var d in settings) _values[d.Name] = initial.TryGetValue(d.Name, out var v) ? v : d.Default;
        }
        public string Id { get; }
        public int SampleRate => 48000;
        public int FrameLength => 480;
        public bool IsAvailable => _available();
        public int LatencySamples { get; }
        public IReadOnlyList<EngineSettingDescriptor> Settings { get; }
        public EngineSettingValue GetSetting(string name) => _values[name];
        public bool TrySetSetting(string name, EngineSettingValue value)
        {
            var d = Settings.FirstOrDefault(x => x.Name == name);
            if (d == null || !d.Accepts(value)) return false;
            _values[name] = value; return true;
        }
        public bool ProcessFrame(ReadOnlySpan<float> input, Span<float> output)
        {
            for (int i = 0; i < input.Length; i++) output[i] = input[i] * 0.5f;
            return true;
        }
        public void Reset() { }
        public void Dispose() { }
    }

    public FakeRadio Radio { get; } = new();
    public Speaker Spoken { get; } = new();
    public Scheduler Clock { get; } = new();
    public Intents Held { get; } = new();
    public CwCost Cost { get; } = new();
    public AudioOutputConfig Config { get; } = new();
    public RxAudioPipeline Pipeline { get; }
    public NoiseController Noise { get; }
    public DenoiseEngineCatalog Catalog { get; }
    public int Persisted;
    public bool RadioPresent = true;
    /// <summary>False makes the controller's receive pipeline provider answer null, as it does before a radio's audio starts (Track H2 repair round 1).</summary>
    public bool PipelinePresent = true;
    public Dictionary<string, Unavailability> Unavailable { get; } = new();
    /// <summary>What the look at the computer does when an engine that has one is turned on; null comes back at once, having found nothing new.</summary>
    public Action<Action?>? LookAgain { get; set; }
    /// <summary>Whether the computer is still being looked at when such an engine has stopped; null is no.</summary>
    public Func<Action, bool>? AfterLook { get; set; }
    public ConcurrentBag<string> Built { get; } = new();
    /// <summary>Called on the build worker before a fake engine is made, with its id: a test holds the build here.</summary>
    public Action<string>? BeforeBuild { get; set; }
    /// <summary>Engines whose built instances stop being available mid-run (a helper that died): the bank passes their audio through unprocessed.</summary>
    public ConcurrentDictionary<string, bool> Dead { get; } = new();

    /// <param name="rnnoiseLatency">The fake RNNoise's delay in samples; 0 (the default) makes every delay readout fall back to the expected figure.</param>
    /// <param name="nvidiaNotBuilt">Lists NVIDIA noise reduction as every build before #768 did: a row in both directions with no factory. It stands for any engine a build lists and cannot make.</param>
    /// <param name="nvidiaLatency">The delay a running NVIDIA noise reduction reports; 0 (the default) is one nobody has measured.</param>
    /// <param name="clock">The controller's clock in milliseconds; null is the real one (Track N: #1124's window is timed by it).</param>
    /// <param name="nvidia">NVIDIA noise reduction's row as a test makes it, in place of the fake engine's.</param>
    /// <param name="writer">The off-audio work of the receive pipeline and of the transmit chain, drained when a test says; null is the app's own.</param>
    public NoiseFixture(int rnnoiseLatency = 0, Func<long>? clock = null, bool nvidiaNotBuilt = false, int nvidiaLatency = 0,
        DenoiseEngineEntry? nvidia = null, IOffAudioScheduler? writer = null)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var real = new DenoiseEngineCatalog();
        DenoiseEngineEntry Pc(string id, int latency = 0)
        {
            var row = real.Find(id)!;
            return row with
            {
                Factory = row.Factory == null ? null : (initial, _) => { BeforeBuild?.Invoke(id); Built.Add(id); return new Engine(id, row.Settings, initial, latency, () => !Dead.ContainsKey(id)); },
                OfflineFactory = null,
                Probe = _ => Unavailable.TryGetValue(id, out var why) ? why : Unavailability.None,
                // Never the real one, which looks at this computer: a test says what a look does.
                LookAgain = row.LookAgain == null ? null : then => { if (LookAgain is { } look) look(then); else then?.Invoke(); },
                AfterLook = row.AfterLook == null ? null : then => AfterLook?.Invoke(then) == true,
                AfterFirstLook = null,
                TellHardware = null,
            };
        }
        var rows = real.Entries.Where(e => e.Side == DenoiseSide.Radio).ToList();
        rows.AddRange(new[] { Pc("nr2"), Pc("nr4"), Pc("spectral_capture"), Pc("rnnoise", rnnoiseLatency), Pc("deepfilternet3"), Pc("nnr"),
            nvidia ?? (nvidiaNotBuilt ? Pc("nvidia_afx") with { Factory = null, LookAgain = null, Directions = new[] { DenoiseDirection.Receive, DenoiseDirection.Transmit } }
                : Pc("nvidia_afx", nvidiaLatency)) });
        Catalog = new DenoiseEngineCatalog(rows);
        Pipeline = writer == null ? new RxAudioPipeline(catalog: Catalog) : new RxAudioPipeline(48000, 2, Catalog, 0, writer);
        Noise = new NoiseController(Catalog, () => RadioPresent ? Radio : null, () => PipelinePresent ? Pipeline : null, () => Config,
            () => Persisted++, Spoken, Held, Clock, Cost, clock: clock, transmitChain: () => Transmit);
        // A gate in memory, never the app's static one (words round: Escape's
        // picture now holds the transmit gate, and another test class changing
        // TxAudioConditioning's statics must not make a receive Escape see a change).
        Noise.TransmitGate = new TransmitNoiseSurfaceTests.FakeGate();
        // The operator's own defaults stay in this fixture's settings, never the file.
        Noise.KeepOwnDefault = change => { change(Config); return true; };
    }

    /// <summary>
    /// Feed audio until a slot runs the engine it has chosen. Always feeds at
    /// least one buffer, so an engine that was already built (RNNoise is built
    /// with the slot) has processed one by the time this returns: the summary
    /// reads what a slot processed, not the bank it holds (#1103 repair round 1).
    /// </summary>
    public void Settle(int buffers = 200)
    {
        var audio = new float[960];
        var time = Stopwatch.StartNew();
        while (time.ElapsedMilliseconds < 5000)
        {
            Array.Fill(audio, 0.1f);
            Pipeline.Process(audio);
            bool done = (!Pipeline.NeuralSlot.Enabled || Pipeline.NeuralSlot.RunningEngineId == Pipeline.NeuralSlot.ChosenEngineId)
                && (!Pipeline.SpectralSlot.Enabled || Pipeline.SpectralSlot.RunningEngineId == Pipeline.SpectralSlot.ChosenEngineId);
            if (done) return;
            Thread.Sleep(1);
        }
    }

    private TxNoiseChain? _transmit;

    /// <summary>
    /// The transmit chain over the same fake engines (Sprint 49 Track H2),
    /// made only when a transmit road asks for it, so a receive test builds
    /// none it does not use.
    /// </summary>
    public TxNoiseChain Transmit => _transmit ??= new TxNoiseChain(Catalog);

    public void Dispose() => Pipeline.Dispose();
}
