using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JJPortaudio;
using JJTrace;
using Radios;

namespace JJFlexWpf
{
    public sealed record DenoiseSelectionResult(DenoiseDirection Direction, DenoiseFamily Family,
        string EngineId, bool Processing, string? Failure = null)
    {
        public bool SlotStopped { get; init; }
        /// <summary>The engine that processes in place of <see cref="EngineId"/>, whose hardware is gone (#768); null when that one runs itself.</summary>
        public string? StandIn { get; init; }
        /// <summary>The selection this is the result of, for <see cref="PcDenoiseSlot.IsForChoiceNow"/>; null for one made by hand.</summary>
        internal object? Choice { get; init; }
    }

    /// <summary>
    /// Control intent is published by reference; build/failure markers use
    /// atomic operations. Only audio owns running/warming banks. Builders transfer ownership through
    /// an interlocked mailbox; retirement transfers it out to a worker.
    /// The pipeline's process mark also protects this slot at disconnect.
    /// </summary>
    public sealed class PcDenoiseSlot : IDenoiseHardwareListener
    {
        /// <summary>
        /// An engine's stored Strength and values. <paramref name="Live"/> is the
        /// values a RUNNING instance takes (every value but a rebuild setting's),
        /// worked out once on the control side when the record is made (repair
        /// round 2), so <see cref="ApplyParameters"/> walks an array on the audio
        /// thread with no enumerator, no LINQ and no allocation. Make one with
        /// <see cref="MakeParameters"/> whenever <paramref name="Values"/> changes;
        /// a <c>with</c> that changes only the Strength keeps the same Live.
        /// </summary>
        private sealed record Parameters(float Strength, IReadOnlyDictionary<string, EngineSettingValue> Values,
            KeyValuePair<string, EngineSettingValue>[] Live);

        /// <summary>A record for these values, with its live settings worked out here, off the audio thread.</summary>
        private Parameters MakeParameters(string id, float strength, IReadOnlyDictionary<string, EngineSettingValue> values)
        {
            var settings = SettingsFor(id);
            var live = new List<KeyValuePair<string, EngineSettingValue>>(values.Count);
            foreach (var pair in values)
                if (!settings.Any(s => s.Name == pair.Key && s.NeedsRebuild)) live.Add(pair);
            AddOmittedLiveDefaults(settings, values, live);
            return new Parameters(strength, values, live.ToArray());
        }

        /// <summary>
        /// Both directions (Sprint 49 Track H, repair round 2, R2, for transmit;
        /// Track N, #1147, for receive): the live array also carries every live
        /// setting the stored values OMIT, at its descriptor default. The store
        /// stays sparse (an untouched value is still not stored, #1019), but a
        /// running engine is told the default for a value a new record does not
        /// name, instead of keeping whatever was set before while the getter
        /// reads the default. On receive the record is a preset's engine entry,
        /// or Escape's: <see cref="RestoreSettings"/> already REPLACES that
        /// engine's stored values with the record's (an omitted value reads its
        /// default), so a receive preset replaces the live values of each engine
        /// it names, the store and the running engine alike; an engine it does
        /// not name keeps its own (part five: a preset slot holds its engine's
        /// whole settings).
        /// </summary>
        private void AddOmittedLiveDefaults(IReadOnlyList<EngineSettingDescriptor> settings,
            IReadOnlyDictionary<string, EngineSettingValue> values, List<KeyValuePair<string, EngineSettingValue>> live)
        {
            foreach (var d in settings)
                if (!d.NeedsRebuild && !values.ContainsKey(d.Name)) live.Add(new(d.Name, d.Default));
        }
        private sealed record Choice(long Generation, string Id, DenoiseDirection Direction = DenoiseDirection.Receive)
        {
            internal int BuildClaim;
            internal DenoiseEngineEntry? Entry;
            internal bool Force;
            internal string? Failure;
            internal int FailureReported;
            // ── An engine with stand-ins (#768) ──
            /// <summary>The bank that stopped, or whose hardware is gone, and for which what can run now was asked.</summary>
            internal PerChannelDenoiserBank? StandInFor;
            /// <summary>What came of asking: 0 nothing yet, 1 that nothing can run.</summary>
            internal int NoStandIn;
            /// <summary>Under the slot's lock: the engine could not be built. From then on another is being built, waits, warms up or runs in its place, or none can.</summary>
            internal bool Replaced;
            /// <summary>Under the slot's lock: the engine is being tried; and whether its hardware came back during that.</summary>
            internal bool Trying, CameBack;
            /// <summary>Under the slot's lock: the engine itself, built for this choice and handed over; on its way until it is the one that runs.</summary>
            internal PerChannelDenoiserBank? Brought;
            /// <summary>Nobody pressed anything: its hardware is back. A start that fails is not told again, and leaves a stand-in where it is.</summary>
            internal bool Quiet;
        }
        private sealed record Built(Choice Choice, PerChannelDenoiserBank Bank)
        {
            internal Parameters? Applied;
            /// <summary>Made on the build worker, so the swap on the audio thread only publishes a reference.</summary>
            internal RunningBuild? Running;
        }
        /// <summary>
        /// The running bank, its id and the starting values it was built from,
        /// as ONE reference (repair round 5). Select reads it to tell whether
        /// arrowing back would keep an instance built with an out-of-date
        /// latency setting; the delay readout reads it to measure only the bank
        /// it names. Until round 5 the bank, the build and the id were three
        /// fields published one after another, so a readout taken during a swap
        /// to another engine could qualify the outgoing id and build and then
        /// read the incoming bank's delay. Made on the build worker (or in the
        /// constructor), never on the audio thread, which only swaps the
        /// reference. <paramref name="Bank"/> is null only after
        /// <see cref="DisposeOwned"/>, which keeps the id as it always did.
        /// <paramref name="For"/> is the engine that was chosen: another one than
        /// <paramref name="Id"/> only when this is a stand-in (#768).
        /// </summary>
        private sealed record RunningBuild(string Id, IReadOnlyDictionary<string, EngineSettingValue> Initial,
            PerChannelDenoiserBank? Bank, string For);
        private RunningBuild? _runningBuild;
        private readonly object _control = new();
        private readonly DenoiseEngineCatalog _catalog;
        private readonly int _channels;
        private readonly int _sampleRate;
        private readonly ConcurrentDictionary<string, Parameters> _settings = new();
        private Choice _choice;
        private Built? _ready;
        private Built? _warming;
        private Parameters? _runningApplied;
        private int _warmSamples;
        private int _closed;
        private long _announced = -1;
        private int _enabled;
        private bool _wasActive;
        private float[] _nextAudio = Array.Empty<float>();
        // Codex's check of 2567a596 (B4): the scratch is never allocated on the audio
        // thread in the ordinary case. It is made in the constructor at one 10 ms
        // buffer; a buffer of any other length asks a pool thread for one the first
        // time it is seen (ScratchMaker), long before a switch or a turn-off needs
        // it; the audio thread only adopts it.
        private float[]? _preparedScratch;
        private readonly ScratchMaker _scratchMaker;
        public DenoiseFamily Family { get; }

        private readonly DenoiseDirection _direction;
        /// <summary>
        /// Which audio this slot cleans, fixed at construction (Sprint 49 Track
        /// H, item A): receive, or the microphone on transmit. One class serves
        /// both, so there is one chooser vocabulary, not two (ruled 2026-10-20).
        /// The catalog's factory is handed this direction, so a helper engine
        /// opens a channel of the matching kind. A transmit slot never warms up
        /// or cross-fades between engines: every change it would make waits for
        /// <see cref="SwapPermitted"/> (the unkey, item B), and is then a cut.
        /// </summary>
        public DenoiseDirection Direction => _direction;

        /// <summary>
        /// Transmit only (item B): asked once per buffer on the audio thread;
        /// while it answers false (the radio is keyed), the slot changes nothing
        /// anyone could hear. A delivered build waits in its mailbox, a failed
        /// choice leaves the running engine alone, and the swap happens on the
        /// first buffer it answers true. Null means always permitted. Ignored
        /// by a receive slot, whose changes go through the warm-up instead.
        /// </summary>
        internal Func<bool>? SwapPermitted { get; set; }

        /// <summary>
        /// Transmit only: the delay, in samples per channel, the last buffer
        /// this slot was given went out with; 0 when the slot passed it
        /// through untouched (off, nothing built). The transmit chain adds the
        /// two slots' figures for the conditioner's aligned residual monitor.
        /// </summary>
        internal int LastAppliedLatencySamples { get; private set; }

        /// <summary>Transmit only: whether the running engine's bank took the last buffer (on, permitted, built). False means it passed through untouched.</summary>
        internal bool LastBufferProcessed { get; private set; }

        /// <summary>Transmit only: the last buffer was processed and the engine itself produced every frame of it (none late, failed or latched). The chain's "it has recovered".</summary>
        internal bool LastBufferClean { get; private set; }
        public string ChosenEngineId => Volatile.Read(ref _choice).Id;
        public string RunningEngineId => Volatile.Read(ref _runningBuild)?.Id ?? "";

        /// <summary>
        /// The engine running in place of the chosen one, whose hardware is gone
        /// (#768); "" when there is none. The choice is not changed by it: every
        /// surface, setting, preset and mode reads and saves <see cref="ChosenEngineId"/>.
        /// </summary>
        public string StandInEngineId => StandInOf(Volatile.Read(ref _runningBuild), Volatile.Read(ref _choice)) ?? "";

        /// <summary>What runs is what was chosen, or stands in for it.</summary>
        internal bool RunsChosenEngine => Serves(Volatile.Read(ref _runningBuild), Volatile.Read(ref _choice));

        /// <summary>
        /// What was chosen has taken effect: it runs, with the settings it has now,
        /// or its stand-in does, which is all there is to wait for while the
        /// hardware is away.
        /// </summary>
        internal bool ChoiceTookEffect => StandInEngineId.Length > 0 || RunningIsCurrent(ChosenEngineId);

        private static bool Serves(RunningBuild? run, Choice choice) => run != null && (run.Id == choice.Id || run.For == choice.Id);
        private static string? StandInOf(RunningBuild? run, Choice choice) => run != null && run.Id != choice.Id && run.For == choice.Id ? run.Id : null;

        private string _processingId = "";
        /// <summary>
        /// The engine that processed the last receive buffer this slot was given,
        /// or "" when that buffer went through unprocessed: the slot off, nothing
        /// built yet, a failed start, Captured noise with no profile, the spectral
        /// slot paused while a noise profile is being captured, or the engine
        /// passing audio through because it became unavailable (a helper that
        /// died). Written by the audio thread on every buffer, so it is what the
        /// operator actually hears processed. Not <see cref="RunningEngineId"/>,
        /// which is the bank the slot holds and survives every one of those gates
        /// (#1103 repair round 1, Codex: Captured noise kept its id with no
        /// profile and was read as working). Says nothing about buffers that never
        /// arrived: with no audio flowing it keeps the last buffer's answer, and
        /// a buffer too short to complete an engine frame keeps it too (it proves
        /// nothing). The most recent buffer's result, not a liveness guarantee.
        /// </summary>
        public string ProcessingEngineId => Volatile.Read(ref _processingId);
        /// <summary>
        /// What the running bank delays the audio by, in samples (engine plus any
        /// frame carry); 0 with nothing running. Says nothing about WHICH engine
        /// it is: a readout uses <see cref="CurrentLatencySamples"/>, which reads
        /// the engine and its delay from one snapshot.
        /// </summary>
        public int RunningLatencySamples => Volatile.Read(ref _runningBuild)?.Bank?.LatencySamples ?? 0;

        /// <summary>
        /// The running bank's delay in samples when it is engine <paramref name="id"/>
        /// built from the settings chosen now (#1019); 0 otherwise. One reference
        /// read, so the id, the build and the delay all belong to the same bank,
        /// and the delay is read once (repair round 5).
        /// </summary>
        public int CurrentLatencySamples(string id)
        {
            var run = Volatile.Read(ref _runningBuild);
            return run?.Bank != null && BuiltFromChoiceNow(run, id) ? run.Bank.LatencySamples : 0;
        }

        /// <summary>Tests only: the published snapshot's id, starting values and bank, read as one reference.</summary>
        internal (string Id, IReadOnlyDictionary<string, EngineSettingValue> Initial, PerChannelDenoiserBank? Bank)? RunningSnapshotForTest =>
            Volatile.Read(ref _runningBuild) is { } run ? (run.Id, run.Initial, run.Bank) : null;
        private int _hasBeenEnabled;
        /// <summary>True once the slot has been turned on, or restored with a remembered choice. Read by the audio thread (E5's hold), so volatile.</summary>
        public bool HasBeenEnabled { get => Volatile.Read(ref _hasBeenEnabled) != 0; private set => Volatile.Write(ref _hasBeenEnabled, value ? 1 : 0); }
        internal void RememberUse() => HasBeenEnabled = true;
        public bool Enabled
        {
            get => Volatile.Read(ref _enabled) != 0;
            set { if (value) HasBeenEnabled = true; Volatile.Write(ref _enabled, value ? 1 : 0); }
        }
        public event EventHandler<DenoiseSelectionResult>? SelectionResult;

        /// <summary>
        /// Whether a result is of the selection this slot holds now. It was when it
        /// was raised, and it may have waited for the UI thread since, while the slot
        /// was asked for something else or another pipeline took this one's place.
        /// </summary>
        internal bool IsForChoiceNow(DenoiseSelectionResult result) =>
            result.Choice == null || ReferenceEquals(result.Choice, Volatile.Read(ref _choice));

        private int _keepsRunningWhenAStartFails;
        /// <summary>
        /// Receive only. While true, an engine that cannot be started leaves the one
        /// that is heard where it is, and the failure is only told of: whoever set
        /// this chooses another engine at once (#1604). Back to false, the slot stops
        /// at its next buffer, as after any failed start.
        /// </summary>
        internal bool KeepsRunningWhenAStartFails
        {
            get => Volatile.Read(ref _keepsRunningWhenAStartFails) != 0;
            set => Volatile.Write(ref _keepsRunningWhenAStartFails, value ? 1 : 0);
        }

        private static int _crossFadeOff;
        /// <summary>
        /// Whether an engine swap cross-fades from the old engine to the new
        /// (#873; Settings, Advanced, default on). Off is the switch for a
        /// slower machine: the swap is then a straight cut on a buffer
        /// boundary. App-wide, read by the audio thread once per swap.
        /// </summary>
        public static bool CrossFadeEnabled
        {
            get => Volatile.Read(ref _crossFadeOff) == 0;
            set => Volatile.Write(ref _crossFadeOff, value ? 0 : 1);
        }


        /// <summary>Tests only: this slot's cross-fade switch, instead of the app-wide one, so a test never changes what another test's slots do.</summary>
        internal bool? CrossFadeOverrideForTest { get; set; }

        /// <summary>The cross-fade switch as this slot reads it, once per use on the audio thread.</summary>
        private bool CrossFadeOn => CrossFadeOverrideForTest ?? CrossFadeEnabled;

        private int _listenRemoved;
        /// <summary>
        /// Listen to what was removed (Sprint 49 Track E, E13; ruled 2026-11-07,
        /// question 13): while true the slot's output is what its engine took
        /// out — the aligned input minus the processed output — instead of the
        /// cleaned audio. Never saved; the controller clears it when the layer
        /// or the expander is left and on every connect. Read by the audio
        /// thread once per buffer.
        /// </summary>
        public bool ListenToRemoved
        {
            get => Volatile.Read(ref _listenRemoved) != 0;
            set => Volatile.Write(ref _listenRemoved, value ? 1 : 0);
        }
        internal Action<string>? InstallHook { get; set; }
        /// <summary>Tests only: the bank the audio thread is running now.</summary>
        internal PerChannelDenoiserBank? RunningBankForTest => Volatile.Read(ref _runningBuild)?.Bank;
        internal bool BuildDelivered(string id)
        {
            var choice = Volatile.Read(ref _choice);
            return choice.Id == id && (ReferenceEquals(Volatile.Read(ref _ready)?.Choice, choice) ||
                ReferenceEquals(Volatile.Read(ref _warming)?.Choice, choice));
        }

        /// <param name="scheduler">
        /// Where this slot's off-audio work is drained (Track RT, #1232): its
        /// trace lines, its results, its retired banks, its scratch and the
        /// builds it asks for. The shared off-audio writer when null; a test
        /// passes its own.
        /// </param>
        internal PcDenoiseSlot(DenoiseFamily family, string initialId, int sampleRate, int channels,
            DenoiseEngineCatalog catalog, DenoiseDirection direction = DenoiseDirection.Receive, RxLagBudget? budget = null,
            IOffAudioScheduler? scheduler = null)
        {
            // The direction first: the default parameters below read it.
            _direction = direction;
            Family = family; _catalog = catalog; _channels = channels; _sampleRate = sampleRate;
            _nextAudio = new float[Math.Max(1, sampleRate / 100) * Math.Max(1, channels)];
            _retimeAudio = new float[_nextAudio.Length];
            // One scheduler for everything when a test gives one; otherwise the lines
            // go to the diagnostics writer and the events (results, retirements,
            // builds, scratch) to the normal-priority events writer (repair 3).
            _scheduler = scheduler ?? OffAudioDrainer.Shared;
            _eventScheduler = scheduler ?? OffAudioDrainer.Events;
            _scratchMaker = new ScratchMaker(this);
            _traceWork = new SlotTraces(this);
            _events = new SlotEvents(this);
            if (direction == DenoiseDirection.Receive) _seamTrail = new SeamTrail(sampleRate);
            if (direction == DenoiseDirection.Receive)
            {
                // The shared delay's lines, allocated here and never on the audio thread (#873).
                // Phase 2 (Track P2): each is a client of the lag shifter's core, all three
                // spending from one engine-switch budget (the pipeline's, shared by both
                // slots, or this slot's own when it stands alone in a test).
                _budget = budget;
                _runPad = new PadLine(MaxPadSamples, channels, sampleRate, budget);
                _warmPad = new PadLine(MaxPadSamples, channels, sampleRate, budget);
                // The dry line holds the delay in force at a turn-off: an engine's own delay plus its pad.
                _dryPad = new PadLine(2 * MaxPadSamples, channels, sampleRate, budget);
                _corr = new float[channels];
                _retimeCorr = new float[channels];
            }
            // Every engine's default parameters, made here rather than on the audio thread (repair round 1).
            foreach (var row in catalog.Entries) DefaultParameters(row.Id);
            _choice = new Choice(0, initialId, direction);
            var entry = catalog.Find(initialId);
            _choice.Entry = entry;
            if (entry?.Factory != null && entry.Family == family && entry.Serves(Direction))
            {
                // Only today's two engines are initialised synchronously.
                // Subsequent choices (including model hashing) build on workers.
                _choice.BuildClaim = 1;
                PerChannelDenoiserBank? initial = null;
                try
                {
                    initial = BuildBank(entry, out var builtFrom);
                    if (!initial.IsAvailable)
                        throw new InvalidOperationException(initial.EngineFor(0).UnavailabilityDetail);
                    _runningBuild = new RunningBuild(initialId, builtFrom, initial, initialId);
                    initial = null;
                }
                catch (Exception ex)
                {
                    // This bank has never been published to the audio thread.
                    initial?.Dispose();
                    Volatile.Write(ref _choice.Failure, ex.Message);
                }
            }
            // Last, once everything the writer could read is in place (Track RT).
            _scheduler.Register(_traceWork);
            _eventScheduler.Register(_events);
            foreach (var row in catalog.Entries)
                if (row.TellHardware is { } tell && row.Family == family && row.Serves(direction)) tell(this);
        }

        /// <summary>
        /// An engine's stored parameters, or its defaults read live when nobody
        /// has touched it (#1019). Reading stores NOTHING: until Sprint 49 Track S
        /// this was a GetOrAdd, so the first read wrote the default into the
        /// store, every setup saved it, and a new default could never reach an
        /// engine the operator had never touched.
        /// </summary>
        private Parameters ParametersFor(string id) =>
            _settings.TryGetValue(id, out var p) ? p : DefaultParameters(id);

        /// <summary>The one empty, read-only value set every untouched engine shares.</summary>
        private static readonly IReadOnlyDictionary<string, EngineSettingValue> NoValues =
            new System.Collections.ObjectModel.ReadOnlyDictionary<string, EngineSettingValue>(new Dictionary<string, EngineSettingValue>());

        /// <summary>
        /// One immutable default <see cref="Parameters"/> per engine, kept APART from
        /// the store so reading still stores nothing (#1019). Built for every catalog
        /// engine in the constructor, off the audio thread (repair round 1): the
        /// audio thread reads an untouched engine's Strength every buffer, and
        /// <see cref="ApplyParameters"/> compares by reference, so this must hand
        /// back the same instance every time and allocate nothing.
        /// </summary>
        private readonly ConcurrentDictionary<string, Parameters> _defaults = new();

        /// <summary>An untouched engine's parameters: its default Strength from the one source, no values. The same instance on every call.</summary>
        private Parameters DefaultParameters(string id)
        {
            // TryGetValue first: GetOrAdd with a lambda that captures this slot
            // would allocate a delegate on every call, on the audio thread too.
            if (_defaults.TryGetValue(id, out var cached)) return cached;
            var defaultsLive = new List<KeyValuePair<string, EngineSettingValue>>();
            AddOmittedLiveDefaults(SettingsFor(id), NoValues, defaultsLive);
            var made = new Parameters(NoiseFloor.DefaultStrength(id, Direction), NoValues, defaultsLive.ToArray());
            return _defaults.GetOrAdd(id, made);
        }

        // ── What the TRANSMIT audio thread reads (Sprint 49 Track H, repair round 3) ──
        //
        // A whole setup must not reach the air partway through an over. Its
        // engine and on-or-off already wait for an unkeyed buffer; its LIVE
        // values (each engine's strength and settings) did not: the control side
        // wrote them into the store, and a keyed buffer read them from there.
        // So on transmit the audio thread reads a published view instead: the
        // values in force now, plus a whole replacement waiting to be adopted.
        // The control side is the only writer of both and never blocks the audio
        // thread (a compare-and-swap, no lock); the audio thread adopts the
        // waiting replacement only on an unkeyed buffer, by swapping in a view
        // the control side already built. A lone strength or live-setting
        // request still reaches the view in force at once (strength is ruled
        // live; the other levers follow TxNoiseChain.ContinuousLeversLiveWhileKeyed),
        // and is applied to the waiting replacement too, so the later request
        // still wins once it is adopted. Receive reads the store, as before.

        private sealed class TxView
        {
            public static readonly TxView Empty = new(new Dictionary<string, Parameters>(), null);
            public readonly Dictionary<string, Parameters> Current;
            public readonly Dictionary<string, Parameters>? Pending;
            /// <summary>The waiting replacement as the view in force, built here so adopting it allocates nothing on the audio thread.</summary>
            public readonly TxView? Adopted;
            public TxView(Dictionary<string, Parameters> current, Dictionary<string, Parameters>? pending)
            {
                Current = current; Pending = pending;
                Adopted = pending == null ? null : new TxView(pending, null);
            }
        }
        private TxView _txView = TxView.Empty;

        /// <summary>Transmit: what the audio thread uses for an engine now. Never allocates, never blocks.</summary>
        private Parameters ParametersForAudio(string id)
        {
            if (_direction != DenoiseDirection.Transmit) return ParametersFor(id);
            return Volatile.Read(ref _txView).Current.TryGetValue(id, out var p) ? p : DefaultParameters(id);
        }

        /// <summary>A lone live request: applied to the view in force and to any waiting replacement.</summary>
        private void PublishLive(string id, Func<Parameters, Parameters> change)
        {
            if (_direction != DenoiseDirection.Transmit) return;
            while (true)
            {
                var was = Volatile.Read(ref _txView);
                var current = new Dictionary<string, Parameters>(was.Current);
                current[id] = change(was.Current.TryGetValue(id, out var c) ? c : DefaultParameters(id));
                Dictionary<string, Parameters>? pending = null;
                if (was.Pending != null)
                {
                    pending = new Dictionary<string, Parameters>(was.Pending);
                    pending[id] = change(was.Pending.TryGetValue(id, out var q) ? q : DefaultParameters(id));
                }
                if (ReferenceEquals(Interlocked.CompareExchange(ref _txView, new TxView(current, pending), was), was)) return;
            }
        }

        /// <summary>A whole replacement: the store as it now stands, waiting for an unkeyed buffer.</summary>
        private void PublishWhole()
        {
            if (_direction != DenoiseDirection.Transmit) return;
            var snapshot = new Dictionary<string, Parameters>(_settings);
            while (true)
            {
                var was = Volatile.Read(ref _txView);
                if (ReferenceEquals(Interlocked.CompareExchange(ref _txView, new TxView(was.Current, snapshot), was), was)) return;
            }
        }

        /// <summary>On the audio thread, unkeyed: adopt a waiting replacement, if any. No allocation, no lock.</summary>
        private void AdoptPendingView()
        {
            var was = Volatile.Read(ref _txView);
            if (was.Adopted != null) Interlocked.CompareExchange(ref _txView, was.Adopted, was);
        }

        /// <summary>Tests only: whether a whole replacement is waiting for an unkeyed buffer.</summary>
        internal bool HasPendingView => Volatile.Read(ref _txView).Pending != null;

        /// <summary>Tests only: the parameters an engine reads now, to prove an untouched engine's are one instance.</summary>
        internal object ParametersForTest(string id) => ParametersFor(id);

        /// <summary>The stored wet fraction, 0 to 1. Surfaces show it as a noise floor through <see cref="NoiseController"/>'s lever, never by their own arithmetic.</summary>
        public float GetStrength(string id) => ParametersFor(id).Strength;
        public void SetStrength(string id, float value)
        {
            if (!float.IsFinite(value)) return;
            _settings.AddOrUpdate(id, key => DefaultParameters(key) with { Strength = Math.Clamp(value, 0, 1) },
                (_, p) => p with { Strength = Math.Clamp(value, 0, 1) });
            PublishLive(id, p => p with { Strength = Math.Clamp(value, 0, 1) });
        }
        public IReadOnlyList<EngineSettingDescriptor> SettingsFor(string id)
        {
            var row = _catalog.Find(id);
            return row?.Side == DenoiseSide.Pc && row.Family == Family && row.Serves(Direction)
                ? row.Settings : Array.Empty<EngineSettingDescriptor>();
        }
        public EngineSettingValue GetSetting(string id, string name)
        {
            var descriptor = SettingsFor(id).FirstOrDefault(s => s.Name == name);
            if (descriptor == null) throw new ArgumentException("Unknown setting", nameof(name));
            return _settings.TryGetValue(id, out var p) && p.Values.TryGetValue(name, out var value) && descriptor.Accepts(value)
                ? value : descriptor.Default;
        }
        public bool TrySetSetting(string id, string name, EngineSettingValue value)
        {
            var descriptor = SettingsFor(id).FirstOrDefault(s => s.Name == name);
            if (descriptor == null || !descriptor.Accepts(value)) return false;
            // A first setting on an untouched engine keeps its default Strength
            // (#1019): this used to create the entry at Strength 1 whatever the
            // engine, so choosing RNNoise's model on a fresh setup would have
            // silently set its floor to 0.
            _settings.AddOrUpdate(id, key => MakeParameters(key, DefaultParameters(key).Strength, new Dictionary<string, EngineSettingValue> { [name] = value }),
                (key, p) => MakeParameters(key, p.Strength, new Dictionary<string, EngineSettingValue>(p.Values) { [name] = value }));
            PublishLive(id, p => MakeParameters(id, p.Strength, new Dictionary<string, EngineSettingValue>(p.Values) { [name] = value }));
            // A rebuild setting (a new delay, or NR4's estimator) only takes
            // effect in a new instance, built under the warm-up cross-fade.
            if (descriptor.NeedsRebuild && ChosenEngineId == id) Select(id, out _, force: true);
            return true;
        }

        internal bool Select(string id, out string? refusal, bool force = false)
        {
            var entry = _catalog.Find(id);
            refusal = entry == null ? "unknown-engine" : entry.Side != DenoiseSide.Pc ? "radio-engine"
                : !entry.Serves(Direction) ? "wrong-direction" : entry.Family != Family ? "wrong-family"
                : entry.Factory == null ? "not-in-build" : null;
            if (refusal != null) return false;
            // Built from other settings than those chosen now, the running bank is not
            // this selection: what it processes is no answer to it (#1604).
            force |= !RunningIsCurrent(id);
            Choice choice;
            lock (_control)
            {
                if (_closed != 0) { refusal = "disposed"; return false; }
                choice = new Choice(_choice.Generation + 1, id, _direction) { Entry = entry, Force = force };
                Volatile.Write(ref _choice, choice);
                var abandoned = Interlocked.Exchange(ref _ready, null);
                abandoned?.Bank.Dispose(); // mailbox ownership is now ours, never the audio thread's
            }
            // Arrowing away and back keeps the existing native state. Audio
            // cancels its warming bank and acknowledges on its next buffer.
            // Not when a latency setting changed since that bank was built: it
            // can change only through a new build, and the change was stored
            // while another engine was chosen, so nothing has rebuilt it yet.
            // Nor when that bank has given up (#768): choosing it again is how
            // the operator asks for another try.
            if (!force && !RunningGaveUp) return true;
            RequestBuild(choice);
            return true;
        }

        /// <summary>
        /// Whether the running bank is this engine, built from the settings chosen now.
        /// False after a model change until audio has carried the new build in, so a
        /// delay readout does not report the old build's figure as measured (#1019).
        /// </summary>
        public bool RunningIsCurrent(string id) => BuiltFromChoiceNow(Volatile.Read(ref _runningBuild), id);

        /// <summary>The running bank has stopped for good; until the engine is chosen again its audio passes through at the delay it had.</summary>
        internal bool RunningGaveUp => Volatile.Read(ref _runningBuild)?.Bank?.GaveUp == true;

        /// <summary>Whether this one snapshot is engine <paramref name="id"/>, built from the rebuild settings chosen now.</summary>
        private bool BuiltFromChoiceNow(RunningBuild? built, string id)
        {
            if (built == null || built.Id != id) return false;
            foreach (var descriptor in SettingsFor(id))
            {
                if (!descriptor.NeedsRebuild) continue;
                var wanted = GetSetting(id, descriptor.Name);
                var had = built.Initial.TryGetValue(descriptor.Name, out var v) ? v : descriptor.Default;
                if (!string.Equals(wanted.Choice, had.Choice, StringComparison.Ordinal) ||
                    BitConverter.DoubleToInt64Bits(wanted.Number) != BitConverter.DoubleToInt64Bits(had.Number)) return false;
            }
            return true;
        }

        private void RequestBuild(Choice choice)
        {
            var entry = choice.Entry;
            if (entry?.Factory == null || entry.Side != DenoiseSide.Pc || entry.Family != Family ||
                !entry.Serves(Direction) || Volatile.Read(ref _closed) != 0 ||
                Interlocked.CompareExchange(ref choice.BuildClaim, 1, 0) != 0) return;
            QueueBuild(choice, entry);
        }

        private void QueueBuild(Choice choice, DenoiseEngineEntry entry) =>
            _ = Task.Run(() => BuildChoice(choice, entry));

        /// <summary>
        /// <see cref="RequestBuild"/> from the audio thread (Track RT, #1232):
        /// the same checks and the same claim, but the build is started by the
        /// off-audio writer, because starting a task allocates and queues work.
        /// A newer request replaces one not yet started: that choice is no
        /// longer the current one, so nothing is lost by not building it.
        /// </summary>
        private void RequestBuildFromAudio(Choice choice)
        {
            var entry = choice.Entry;
            if (entry?.Factory == null || entry.Side != DenoiseSide.Pc || entry.Family != Family ||
                !entry.Serves(Direction) || Volatile.Read(ref _closed) != 0 ||
                Interlocked.CompareExchange(ref choice.BuildClaim, 1, 0) != 0) return;
            Volatile.Write(ref _buildFromAudio, choice);
            _events.Signal();
        }

        private Choice? _buildFromAudio;

        private void BuildChoice(Choice choice, DenoiseEngineEntry entry)
        {
            PerChannelDenoiserBank? bank = null;
            try
            {
                lock (_control) choice.Trying = true;
                bank = BuildBank(entry!, out var builtFrom);
                string id = choice.Id;
                while (!bank.IsAvailable && CameBackMeanwhile(choice))
                {
                    bank.Dispose();
                    bank = null;
                    entry.LookAgain?.Invoke(null); // what that try remembered as its reason is out of date
                    bank = BuildBank(entry, out builtFrom);
                }
                if (!bank.IsAvailable)
                {
                    var (reason, detail) = WhyNot(bank);
                    bank.Dispose();
                    bank = null;
                    // Tried again unasked, and what stands in still runs: it stays, and
                    // nothing is said. Its hardware changing again, or the operator, asks next.
                    if (choice.Quiet && StandInOf(Volatile.Read(ref _runningBuild), choice) != null) return;
                    bank = BuildStandIn(entry, reason, ref id, ref builtFrom) ?? throw new InvalidOperationException(detail);
                }
                lock (_control)
                {
                    choice.Trying = false;
                    if (_closed != 0 || !ReferenceEquals(choice, _choice)) { bank.Dispose(); return; }
                    choice.Brought = id == choice.Id ? bank : null;
                    var previous = Interlocked.Exchange(ref _ready, new Built(choice, bank) { Running = new RunningBuild(id, builtFrom, bank, choice.Id) });
                    bank = null;
                    previous?.Bank.Dispose();
                }
            }
            catch (Exception ex)
            {
                bank?.Dispose();
                lock (_control) { choice.Trying = false; choice.Replaced = true; }
                if (choice.Quiet) Interlocked.Exchange(ref choice.FailureReported, 1);
                // The bank that stopped is still heard, passing the audio through at its
                // delay, and stays: its own end is reported, with nothing to follow it.
                if (RunsChosenEngine && (choice.Quiet || Volatile.Read(ref choice.StandInFor) != null)) Volatile.Write(ref choice.NoStandIn, 1);
                else Volatile.Write(ref choice.Failure, ex.Message);
            }
        }

        /// <summary>
        /// The engine could not be built. True when its hardware came back while it
        /// was being tried, which that try may have missed: try once more. From
        /// false on another is built in its place, and a return starts a new choice.
        /// </summary>
        private bool CameBackMeanwhile(Choice choice)
        {
            lock (_control)
            {
                if (choice.CameBack && ReferenceEquals(choice, _choice) && _closed == 0) { choice.CameBack = false; return true; }
                choice.Trying = false;
                choice.Replaced = true;
                return false;
            }
        }

        private static (Unavailability Reason, string Detail) WhyNot(PerChannelDenoiserBank bank)
        {
            for (int ch = 0; ch < bank.Channels; ch++)
                if (!bank.EngineFor(ch).IsAvailable) return (bank.EngineFor(ch).Unavailability, bank.EngineFor(ch).UnavailabilityDetail);
            return (Unavailability.InitFailed, "");
        }

        /// <summary>The first engine that can run in place of one whose hardware is gone (#768), with its own settings; null when the reason is another, or none can.</summary>
        private PerChannelDenoiserBank? BuildStandIn(DenoiseEngineEntry entry, Unavailability reason, ref string id, ref IReadOnlyDictionary<string, EngineSettingValue> builtFrom)
        {
            if (entry.StandInsWhen?.Invoke(reason) is not { } others) return null;
            foreach (string other in others)
            {
                if (_catalog.Find(other) is not { Factory: not null } row || row.Family != Family || !row.Serves(Direction)) continue;
                PerChannelDenoiserBank? bank = null;
                try
                {
                    bank = BuildBank(row, out var from);
                    if (!bank.IsAvailable) throw new InvalidOperationException(WhyNot(bank).Detail);
                    id = other;
                    builtFrom = from;
                    return bank;
                }
                catch (Exception ex)
                {
                    bank?.Dispose();
                    Trace.WriteLine($"PcDenoiseSlot: {Family}: {other} could not stand in for {entry.Id}: {ex.Message}");
                }
            }
            return null;
        }

        // ── An engine whose hardware comes and goes (#768) ──

        /// <summary>
        /// Audio side: the chosen engine stopped by itself. For one with stand-ins,
        /// ask once for whatever can run now, and wait: true until that has shown
        /// that nothing can. False for every other engine.
        /// </summary>
        private bool WaitsForStandIn(Choice choice, PerChannelDenoiserBank stopped)
        {
            if (choice.Entry?.StandInsWhen == null || Volatile.Read(ref choice.NoStandIn) != 0) return false;
            if (ReferenceEquals(Volatile.Read(ref choice.StandInFor), stopped)) return true;
            Volatile.Write(ref choice.StandInFor, stopped);
            Volatile.Write(ref _standInFromAudio, choice);
            _events.Signal();
            return true;
        }

        private Choice? _standInFromAudio;

        /// <summary>
        /// Off the audio thread: the hardware of <paramref name="engineId"/> came,
        /// went or changed, and this is what keeps the engine from running now.
        /// With its hardware gone it is left at once, before it has noticed itself, and
        /// one that is still on its way is thrown away; a stand-in that runs stays.
        /// With nothing in its way it is tried again, unless it runs and nothing is
        /// on its way to replace it: an engine built in its place counts from the
        /// moment it is begun, through waiting and warming up, until it is heard.
        /// </summary>
        public void HardwareChanged(string engineId, Unavailability reason)
        {
            Choice again;
            lock (_control)
            {
                var was = _choice;
                if (_closed != 0 || was.Id != engineId || was.Entry is not { Factory: not null } entry) return;
                var run = Volatile.Read(ref _runningBuild);
                bool runs = run != null && run.Id == engineId && run.Bank is { GaveUp: false };
                if (reason != Unavailability.None)
                {
                    // On its way: being tried, or handed over and not running yet. Trying
                    // again finds no hardware: with a stand-in running nothing comes of
                    // that when nobody asked for the engine, else one is built.
                    bool coming = was.Trying || (was.Brought is { } brought && !ReferenceEquals(brought, run?.Bank));
                    if (!(runs || coming) || entry.StandInsWhen?.Invoke(reason) == null) return;
                    bool told = !runs && (was.Quiet || Volatile.Read(ref was.FailureReported) != 0);
                    again = new Choice(was.Generation + 1, was.Id, _direction)
                    {
                        Entry = entry, Quiet = told, StandInFor = !told && run?.Id == engineId ? run.Bank : null,
                    };
                }
                else
                {
                    bool held = run != null && run.Id == engineId;
                    bool stopped = held ? !runs : StandInOf(run, was) != null || Volatile.Read(ref was.Failure) != null;
                    if (!stopped && !was.Replaced)
                    {
                        // It runs, or it is still being tried: if that fails, it is tried once more.
                        was.CameBack = was.Trying;
                        return;
                    }
                    // Tried unasked, so a failure is not told; but a loss nobody has been told of yet still is.
                    bool told = !runs && (was.Quiet || Volatile.Read(ref was.FailureReported) != 0 || (stopped && !held));
                    again = new Choice(was.Generation + 1, was.Id, _direction)
                    {
                        Entry = entry, Quiet = told, StandInFor = !told && held ? run!.Bank : null,
                        Force = runs, // the one that is heard is not the one this brings
                    };
                }
                Volatile.Write(ref _choice, again);
                Interlocked.Exchange(ref _ready, null)?.Bank.Dispose();
            }
            RequestBuild(again);
        }

        private PerChannelDenoiserBank BuildBank(DenoiseEngineEntry entry, out IReadOnlyDictionary<string, EngineSettingValue> builtFrom)
        {
            var parameters = ParametersFor(entry.Id);
            var values = entry.Settings.ToDictionary(s => s.Name, s => s.Default);
            foreach (var setting in parameters.Values)
            {
                var descriptor = entry.Settings.FirstOrDefault(s => s.Name == setting.Key);
                if (descriptor != null && descriptor.Accepts(setting.Value)) values[setting.Key] = setting.Value;
            }
            var initial = new System.Collections.ObjectModel.ReadOnlyDictionary<string, EngineSettingValue>(values);
            builtFrom = initial;
            var direction = _direction;
            var bank = new PerChannelDenoiserBank(() => entry.Factory!(initial, direction), _channels, _scheduler);
            try
            {
                Parameters? applied = null;
                ApplyParameters(bank, entry.Id, ref applied);
                return bank;
            }
            catch { bank.Dispose(); throw; }
        }
        private void ApplyParameters(PerChannelDenoiserBank bank, string id, ref Parameters? applied) =>
            ApplyParameters(bank, ParametersFor(id), ref applied);

        private static void ApplyParameters(PerChannelDenoiserBank bank, Parameters p, ref Parameters? applied)
        {
            if (ReferenceEquals(p, applied)) return;
            // On the audio thread: an array and two for loops, nothing else (repair round 2).
            var live = p.Live;
            for (int ch = 0; ch < bank.Channels; ch++)
                for (int i = 0; i < live.Length; i++)
                    bank.EngineFor(ch).TrySetSetting(live[i].Key, live[i].Value);
            applied = p;
        }

        internal void Process(float[] audio, bool permitted, bool profilePresent, bool capturing,
            Action<PerChannelDenoiserBank>? prepareSpectral, RxContentClass cls = RxContentClass.Unclassified, bool gap = false)
        {
            if (_direction == DenoiseDirection.Transmit) { ProcessTransmit(audio, permitted); return; }
            // Track RT (#1232): no drain is asked for here any more. Lines this
            // buffer records are written by the off-audio writer on its period,
            // including the ones the very last buffer records.
            BeginSeams(audio.Length / Math.Max(1, _channels));
            try { ProcessReceive(audio, permitted, profilePresent, capturing, prepareSpectral, cls, gap); }
            finally { EndSeams(); }
        }

        // -- Seams through the slot (Codex's check of 2567a596, B1) --
        //
        // A seam enters at a frame of this buffer's input (NoteInputSeam, from the
        // pipeline) and comes out wherever the audio after it is HEARD: through the
        // running engine's pad line, the dry line while turning on or off, the bank
        // alone at its own delay, or the input itself while off. Each line is marked
        // when it is written (SeamTrail), and carries the mark through its own
        // drains and growths (RxLagShifter.CarrySeams); the branch that ran says
        // which of them was heard.

        private enum SeamSource : byte { Passthrough, Bank, Line }

        private readonly SeamTrail? _seamTrail;
        private readonly int[] _seamIn = new int[4], _seamOut = new int[4];
        private int _seamInCount, _seamOutCount, _seamLatency;
        private SeamSource _seamSource;
        private PadLine? _seamLine;

        /// <summary>Receive: a seam sits <paramref name="frameOffset"/> frames into the next buffer given to <see cref="Process"/>.</summary>
        internal void NoteInputSeam(int frameOffset)
        {
            if (_seamInCount < _seamIn.Length) _seamIn[_seamInCount++] = frameOffset;
        }

        /// <summary>Receive: seams that came out of the buffer <see cref="Process"/> just returned.</summary>
        internal int SeamsOut => _seamOutCount;

        /// <summary>Where the <paramref name="index"/>-th came out, in frames into that buffer.</summary>
        internal int SeamOut(int index) => _seamOut[index];

        private void BeginSeams(int frames)
        {
            _seamOutCount = 0;
            _seamSource = SeamSource.Passthrough;
            _seamLine = null;
            _seamLatency = 0;
            if (_seamTrail == null) { _seamInCount = 0; return; }
            _seamTrail.Begin(frames);
            for (int i = 0; i < _seamInCount; i++) _seamTrail.Add(_seamIn[i]);
            _seamInCount = 0;
        }

        private void EndSeams()
        {
            if (_seamTrail == null) return;
            switch (_seamSource)
            {
                case SeamSource.Passthrough: _seamOutCount = _seamTrail.Direct(0, _seamOut, 0); break;
                case SeamSource.Bank: _seamOutCount = _seamTrail.Direct(_seamLatency, _seamOut, 0); break;
                default:
                    var line = _seamLine!;
                    for (int i = 0; i < line.SeamCount && _seamOutCount < _seamOut.Length; i++)
                    {
                        int off = line.SeamOffset(i);
                        if (off >= 0 && off < _seamTrail.Frames) _seamOut[_seamOutCount++] = off;
                    }
                    break;
            }
        }

        /// <summary>What this buffer played: the input, the bank alone at <paramref name="latency"/>, or <paramref name="line"/>.</summary>
        private void Heard(SeamSource source, PadLine? line = null, int latency = 0)
        {
            _seamSource = source;
            _seamLine = line;
            _seamLatency = latency;
        }

        /// <summary>Mark <paramref name="line"/>'s seams just before it is written, for audio <paramref name="latency"/> frames behind the input.</summary>
        private void MarkSeams(PadLine? line, int latency)
        {
            if (line != null && _seamTrail != null) line.MarkSeams(_seamTrail, latency);
        }

        private void ProcessReceive(float[] audio, bool permitted, bool profilePresent, bool capturing,
            Action<PerChannelDenoiserBank>? prepareSpectral, RxContentClass cls, bool gap)
        {
            if (audio.Length != _nextAudio.Length) _scratchMaker.Request(audio.Length);
            var choice = Volatile.Read(ref _choice);
            if (Volatile.Read(ref choice.Failure) != null && !KeepsRunningAfter(choice))
            {
                StopFailedChoice(choice);
                return;
            }
            // Every buffer rechecks: Select may have observed A immediately
            // before this thread installed B. The shared claim prevents two starters.
            if (!Serves(Volatile.Read(ref _runningBuild), choice)) RequestBuildFromAudio(choice);
            if (_warming != null && !ReferenceEquals(_warming.Choice, choice))
            { Retire(_warming.Bank); _warming = null; _warmSamples = 0; }
            InstallHook?.Invoke("before-ready-take");
            var ready = Interlocked.Exchange(ref _ready, null);
            if (ready != null)
            {
                // A newer choice may have delivered since this buffer's first
                // snapshot. Never discard its one claimed build using that snapshot.
                choice = Volatile.Read(ref _choice);
                if (!ReferenceEquals(ready.Choice, choice)) Retire(ready.Bank);
                else { if (_warming != null) Retire(_warming.Bank); _warming = ready; _warmSamples = 0; }
                // The reread may be newer than the snapshot the stale-warming check used above.
                if (_warming != null && !ReferenceEquals(_warming.Choice, choice))
                { Retire(_warming.Bank); _warming = null; _warmSamples = 0; }
            }
            // The running bank and its id, from one snapshot. Only this thread
            // swaps it, and not before the warm handover below.
            var run = Volatile.Read(ref _runningBuild);
            var running = run?.Bank;
            WatchDelays();
            // The engine being heard has stopped for good (#768). Said once for the
            // choice it was built for, never for a newer one still being built; the
            // bank stays, passing the audio through at the delay in force, so
            // nothing jumps in time. With another engine to stand in for it, that one
            // takes over by the usual change instead, and is what is said.
            if (Enabled && permitted && running != null && choice.Id == run!.Id && running.GaveUp
                && (_announced == choice.Generation || Volatile.Read(ref choice.BuildClaim) == 0 || Volatile.Read(ref choice.StandInFor) != null)
                && !WaitsForStandIn(choice, running) && Interlocked.Exchange(ref choice.FailureReported, 1) == 0)
                Publish(choice, false, "gave-up", slotStopped: true);
            if (running != null) prepareSpectral?.Invoke(running);
            if (_warming != null) prepareSpectral?.Invoke(_warming.Bank);
            bool active = Enabled && permitted;
            if (Family == DenoiseFamily.Spectral && capturing) active = false;
            if (choice.Id == "spectral_capture" && !profilePresent) active = false;
            // Phase 2 (#873, Sprint 49 Track P2): the lag shifter's paths run only
            // with the cross-fade switch on (ruled 2026-11-20, S11: engine changes
            // keep their switch). Off, every path below is phase 1's: a cut.
            bool shifting = Shifting && _runPad != null;
            _lagThisBuffer = shifting;
            if (gap) ForgetDryFlow();
            if (!active)
            {
                if (_onPhase)
                {
                    // Turned off while turning on: the dry signal was what was heard all
                    // along, so it carries on and drains from where its growth had got to.
                    _onPhase = false;
                    running?.ClearCarry();
                    _offPhase = shifting;
                    if (shifting) DrainDry(audio, cls); else _dryPad?.Clear();
                }
                else if (shifting && _wasActive && running != null && !gap) TurnOff(audio, run!, running, cls);
                else
                {
                    if (_wasActive) { running?.ClearCarry(); _warming?.Bank.ClearCarry(); }
                    if (_offPhase) { if (shifting) DrainDry(audio, cls); else ForgetDryFlow(); }
                }
                _wasActive = false;
                _dryFlowing = true;
                Volatile.Write(ref _processingId, "");
                // Keep the built choice, but do not warm or announce it with no audio.
                return;
            }
            if (!_wasActive)
            {
                BeginActive(run, running);
                // A smooth turn-on only when dry audio was flowing a buffer ago: at a
                // stream's start, or after a gap, there is nothing to be continuous with.
                if (shifting && _dryFlowing && running != null && _warming == null) BeginTurnOn(running);
                else { _dryPad?.Clear(); _offPhase = false; }
            }
            _wasActive = true;
            _dryFlowing = false;
            if (_onPhase)
            {
                if (_warming == null && running != null && shifting) { TurnOnStep(audio, run!, running, cls); return; }
                EndTurnOn(fellBack: true);
            }
            // The dry signal's history, kept current while processing, so a turn-off
            // can fade to it at the delay in force (phase 2).
            if (shifting) { MarkSeams(_dryPad, 0); _dryPad!.Feed(audio, cls); }
            bool listen = ListenToRemoved;
            if (running != null) { running.ListenToRemoved = listen; ApplyParameters(running, run!.Id, ref _runningApplied); }
            if (_warming != null) _warming.Bank.ListenToRemoved = listen;
            if (_warming != null)
            {
                if (!ReferenceEquals(_warmDecidedFor, _warming))
                {
                    // Decided once per warm-up: the lag shifter's switch, or phase 1's
                    // (the cross-fade switch off, the Mute switch on, nothing running).
                    bool mute = (MuteOverrideForTest ?? SwitchMuteEnabled) && running != null;
                    _warmLag = shifting && !mute && running != null && !ReferenceEquals(_warming, _warmFellBack);
                    // A switch inside the shared set is already content-aligned and moves no
                    // time: it stays phase 1's, sample for sample (the brief, item 3).
                    if (_warmLag)
                    {
                        DecideWarm(_warming, run, running, SharedPlan);
                        if (_warmAligned) _warmLag = false; else _warmDecidedFor = null;
                    }
                }
                else if (_warmLag && (!shifting || running == null)) { _warmLag = false; _warmDecidedFor = null; _preGrowTo = -1; }
                if (_warmLag) { WarmStepLag(audio, choice, run!, running!, cls); return; }
                string warmId = _warming.Running!.Id;
                ApplyParameters(_warming.Bank, warmId, ref _warming.Applied);
                // Decided when the warm-up starts, again if a new plan arrives while it warms (repair 1, B2),
                // and again after the running engine retimed under it (repair 2, R1-B1).
                var warmPlan = SharedPlan;
                if (!ReferenceEquals(_warmDecidedFor, _warming) || !ReferenceEquals(_warmPlan, warmPlan) || _warmStale)
                {
                    DecideWarm(_warming, run, running, warmPlan);
                    // Shifting, and phase 1 would now move time (the plan changed under
                    // an in-set switch): the lag shifter takes it over.
                    if (shifting && !_warmAligned && running != null && !((MuteOverrideForTest ?? SwitchMuteEnabled))
                        && !ReferenceEquals(_warming, _warmFellBack))
                    { _warmLag = true; _warmDecidedFor = null; WarmStepLag(audio, choice, run!, running, cls); return; }
                }
                EnsureScratch(audio.Length);
                audio.CopyTo(_nextAudio, 0);
                long late = _warming.Bank.LateFrames, failed = _warming.Bank.FallbackFrames;
                _warming.Bank.Process(_nextAudio, GetStrength(warmId));
                if (_warmTarget >= 0)
                {
                    MarkSeams(_warmPad, _warming.Bank.LatencySamples);
                    _warmPad!.Process(_nextAudio.AsSpan(0, audio.Length), _warmTarget - _warming.Bank.LatencySamples);
                }
                bool produced = late == _warming.Bank.LateFrames && failed == _warming.Bank.FallbackFrames;
                if (failed != _warming.Bank.FallbackFrames)
                {
                    // Lateness is expected during helper start-up. A throw or
                    // lost availability is a failed start, not endless warming.
                    var failedBuild = _warming;
                    _warming = null;
                    Retire(failedBuild.Bank);
                    if (StoppedWarming(failedBuild)) { RunAlone(audio, choice, run, cls); return; }
                    Volatile.Write(ref failedBuild.Choice.Failure, "processing-failed");
                    if (KeepsRunningAfter(failedBuild.Choice)) { RunAlone(audio, choice, run, cls); return; }
                    StopFailedChoice(failedBuild.Choice);
                    return;
                }
                string? processedBy = running == null ? "" : null;
                bool retimed = false;
                if (running != null)
                {
                    long runningTook = running.EngineFrames, runningFailed = running.FallbackFrames;
                    running.Process(audio, GetStrength(run!.Id));
                    // The audible engine follows a new plan while another warms, exactly
                    // as when nothing warms (repair 2, R1-B1). A warm-up can last as long
                    // as the incoming engine stays late, which has no bound, so a plan
                    // waiting for the switch could wait forever.
                    int heldWas = _held, basisWas = _heldBasis;
                    CheckPlan(run!, running);
                    PadRunning(audio, running, cls);
                    retimed = _held != heldWas || _heldBasis != basisWas;
                    processedBy = ProcessedBy(running, run.Id, runningTook, runningFailed);
                }
                // The hold the warm-up was decided against has moved: decide it again
                // on the next buffer, with a fresh correlation, and do not switch on
                // this one (its running output is the retime's fade).
                if (retimed) { _warmStale = true; _haveCorrelation = false; }
                CountWarm(_warming, audio.Length / _channels, produced);
                // Long enough that the incoming bank's padded output is real audio
                // for the measured window and the fade (#873: at least the delay
                // plus the window, never under today's 100 ms).
                int need = _sampleRate / 10;
                if (_warmTarget >= 0) need = Math.Max(need, _warmTarget + 2 * (audio.Length / _channels));
                if (!retimed && _warmSamples >= need && (!_warmAligned || _haveCorrelation) && ReferenceEquals(choice, Volatile.Read(ref _choice)))
                {
                    InstallHook?.Invoke("before-running-id");
                    bool mute = (MuteOverrideForTest ?? SwitchMuteEnabled) && running != null;
                    bool aligned = _warmAligned && !mute && CrossFadeOn;
                    if (mute) FadeOutForMute(audio);
                    else if (!CrossFadeOn) _nextAudio.AsSpan(0, audio.Length).CopyTo(audio);
                    else if (aligned) AlignedSwitch.Fade(audio, _nextAudio.AsSpan(0, audio.Length), _channels, _corr);
                    else CrossFade(audio, _nextAudio, _channels);
                    // The seams follow what this buffer ends on (Codex's re-check of 5a0a8c93,
                    // B1): with the cross-fade off it IS the incoming engine, and a fade ends on
                    // it; only the Mute switch's buffer is the outgoing one, fading out.
                    if (!mute)
                    {
                        if (_warmTarget >= 0) Heard(SeamSource.Line, _warmPad);
                        else Heard(SeamSource.Bank, latency: _warming.Bank.LatencySamples);
                    }
                    var note = new SwitchNote(aligned, _channels > 0 ? _corr[0] : 0, _channels > 1 ? _corr[1] : 0, _warmTarget, mute, WithheldNow());
                    LastSwitch = note;
                    // The incoming bank's pad line becomes the running one, so the
                    // padded timeline carries straight on (#873).
                    (_runPad, _warmPad) = (_warmPad, _runPad);
                    _runLineActive = _warmTarget >= 0;
                    Volatile.Write(ref _held, _warmTarget);
                    // The hold now rests on the plan the warm-up was decided on, which is the one in force (repair 1, B2).
                    _heldBasis = _warmBasis;
                    _planSeen = _warmPlan;
                    // The switch lands the plan it was decided on, so a retime still waiting is dropped.
                    _retimePending = false;
                    _transitional = false;
                    if (mute) { _muteLeft = MuteSamples; _rampLeft = MuteRampSamples; }
                    // One reference: the bank, its id and its build, made on the
                    // worker, so nothing is allocated here and no reader can see
                    // the incoming bank under the outgoing id (repair round 5).
                    Volatile.Write(ref _runningBuild, _warming.Running);
                    var old = running;
                    InstallHook?.Invoke("after-running-id");
                    _runningApplied = _warming.Applied;
                    _warming = null;
                    if (old != null) Retire(old);
                    _announced = choice.Generation;
                    processedBy = warmId;
                    Publish(choice, true, note: note);
                    if (processedBy != null) Volatile.Write(ref _processingId, processedBy);
                    return;
                }
                if (_warmAligned && !retimed) { AlignedSwitch.Correlation(audio, _nextAudio.AsSpan(0, audio.Length), _channels, _corr); _haveCorrelation = true; }
                ApplyMute(audio);
                if (processedBy != null) Volatile.Write(ref _processingId, processedBy);
                return;
            }
            RunAlone(audio, choice, run, cls);
        }

        /// <summary>The running engine with none warming beside it; with none running the audio is left as it is.</summary>
        private void RunAlone(float[] audio, Choice choice, RunningBuild? run, RxContentClass cls)
        {
            if (run?.Bank is not { } running) { Volatile.Write(ref _processingId, ""); return; }
            long late = running.LateFrames, failed = running.FallbackFrames, took = running.EngineFrames;
            running.Process(audio, GetStrength(run.Id));
            CheckPlan(run, running);
            PadRunning(audio, running, cls);
            ApplyMute(audio);
            if (ProcessedBy(running, run.Id, took, failed) is { } processedBy) Volatile.Write(ref _processingId, processedBy);
            if (choice.Id == run.Id && !choice.Force && _announced != choice.Generation &&
                late == running.LateFrames && failed == running.FallbackFrames)
            { _announced = choice.Generation; Publish(choice, true); }
        }

        /// <summary>
        /// An engine stopped while it was warming up. True when another may stand in
        /// for it, which has been asked for: until that is here, what ran before
        /// carries on. False when it is only a start that failed.
        /// </summary>
        private bool StoppedWarming(Built warming) =>
            warming.Running!.Id == warming.Choice.Id && warming.Bank.GaveUp && WaitsForStandIn(warming.Choice, warming.Bank);

        /// <summary>
        /// The transmit path (Sprint 49 Track H, items A and B). No warm-up and
        /// no engine-to-engine cross-fade, both deliberately: a transmit change
        /// is applied only while unkeyed (<see cref="SwapPermitted"/>), so there
        /// is nobody on the air to smooth it for, and a warm-up would only delay
        /// the change into the next over. A delivered build is installed with a
        /// cut on the first permitted buffer. While keyed, nothing that changes
        /// what goes out happens here: not a swap, not a failed choice stopping
        /// the running engine. The bank's own fallback (a late or failed frame
        /// goes out as the dry signal at the same delay) still protects the
        /// over, and the transmit chain latches it (item C).
        /// </summary>
        private void ProcessTransmit(float[] audio, bool permitted)
        {
            LastAppliedLatencySamples = 0;
            LastBufferProcessed = false;
            LastBufferClean = false;
            bool swap = SwapPermitted?.Invoke() ?? true;
            var choice = Volatile.Read(ref _choice);
            if (Volatile.Read(ref choice.Failure) != null)
            {
                // Keyed: the failure waits for the unkey, and the engine that
                // was running keeps running.
                if (swap) { StopFailedChoice(choice); CostCounts(null); return; }
            }
            else if (!Serves(Volatile.Read(ref _runningBuild), choice)) RequestBuildFromAudio(choice);
            // Repair round 3: a whole setup's live values are adopted here, on
            // an unkeyed buffer, with its engine swap, and never mid-over.
            if (swap) AdoptPendingView();
            if (swap)
            {
                InstallHook?.Invoke("before-ready-take");
                var ready = Interlocked.Exchange(ref _ready, null);
                if (ready != null)
                {
                    choice = Volatile.Read(ref _choice);
                    if (!ReferenceEquals(ready.Choice, choice)) Retire(ready.Bank);
                    else
                    {
                        var outgoing = Volatile.Read(ref _runningBuild)?.Bank;
                        // One reference, made on the worker (repair round 5's rule).
                        Volatile.Write(ref _runningBuild, ready.Running);
                        _runningApplied = ready.Applied;
                        if (outgoing != null) Retire(outgoing);
                        // One that can lose its hardware may have lost it while it waited:
                        // it is told of below, once sound has come out of it (#768).
                        if (ToldOnceHeard(choice, ready.Running!)) _toldOnceHeard = choice;
                        else { _announced = choice.Generation; Publish(choice, true); }
                    }
                }
            }
            var run = Volatile.Read(ref _runningBuild);
            var running = run?.Bank;
            bool active = Enabled && permitted;
            CostCounts(active && running is { GaveUp: false } ? run : null);
            if (!active || running == null)
            {
                if (_wasActive) running?.ClearCarry();
                _wasActive = false;
                Volatile.Write(ref _processingId, "");
                return;
            }
            _wasActive = true;
            running.ListenToRemoved = false;
            // Keyed (no swap permitted): a late or failed frame latches the
            // bank dry for the rest of the over, never frame by frame (item C).
            running.LatchFallback = !swap;
            var inForce = ParametersForAudio(run!.Id);
            ApplyParameters(running, inForce, ref _runningApplied);
            long late = running.LateFrames, failed = running.FallbackFrames, took = running.EngineFrames, latched = running.LatchedFrames;
            running.Process(audio, inForce.Strength);
            LastBufferProcessed = true;
            LastBufferClean = running.EngineFrames != took && late == running.LateFrames
                && failed == running.FallbackFrames && latched == running.LatchedFrames && !running.Latched;
            LastAppliedLatencySamples = running.LatencySamples;
            if (ProcessedBy(running, run.Id, took, failed) is { } processedBy) Volatile.Write(ref _processingId, processedBy);
            if (choice.Id == run.Id && (!choice.Force || ReferenceEquals(_toldOnceHeard, choice)) && _announced != choice.Generation &&
                late == running.LateFrames && failed == running.FallbackFrames && (!ToldOnceHeard(choice, run) || (swap && SoundCameOut(running))))
            { _announced = choice.Generation; Publish(choice, true); }
        }

        private Choice? _toldOnceHeard;          // the audio thread's

        private static bool ToldOnceHeard(Choice choice, RunningBuild run) => run.Id == choice.Id && choice.Entry?.StandInsWhen != null;

        /// <summary>More answers than its delay is long: what came first is the silence it was built with, which a dead engine has too.</summary>
        private static bool SoundCameOut(PerChannelDenoiserBank bank) =>
            (bank.EngineFrames - bank.LateFrames) / bank.Channels * bank.FrameLength > bank.LatencySamples;

        // ── What a frame costs, for the microphone's callback rate (#768) ──
        //
        // The bank that is installed and on, and nobody else, says what a frame
        // costs: a build that is waiting or was overtaken says nothing and takes
        // nothing back. The audio thread only says whose cost counts; the writer
        // off it tells the rate (DenoiseEngineEntry.TellFrameCost).

        private RunningBuild? _costCounts;       // the audio thread's
        private RunningBuild? _costToldFor;      // the writer's, under _costGate
        private Action<long?>? _costTakeBack;    // the same
        private readonly object _costGate = new();

        /// <summary>On the audio thread, once for each transmit buffer: the build whose cost counts now; null for none.</summary>
        private void CostCounts(RunningBuild? run)
        {
            if (ReferenceEquals(_costCounts, run)) return;
            Volatile.Write(ref _costCounts, run);
            _events.Signal();
        }

        /// <summary>Off the audio thread: say what a frame of the engine costs that counts now, or take back what was said. Nothing counts in a slot that is closed.</summary>
        private void TellCost()
        {
            lock (_costGate)
            {
                var run = Volatile.Read(ref _closed) != 0 ? null : Volatile.Read(ref _costCounts);
                if (ReferenceEquals(run, _costToldFor)) return;
                _costToldFor = run;
                long? cost = null;
                var tell = run == null ? null : _catalog.Find(run.Id)?.TellFrameCost;
                if (tell != null && run!.Bank is { } bank)
                    for (int ch = 0; ch < bank.Channels; ch++)
                        if (bank.EngineFor(ch).UnsharedFrameCostNanos is long one && !(cost >= one)) cost = one;
                if (cost != null) { _costTakeBack = tell; tell!(cost); }
                else if (_costTakeBack is { } takeBack) { _costTakeBack = null; takeBack(null); }
            }
        }

        /// <summary>Transmit only (item C): the bank the audio thread runs now, for the chain's latch and counts. Read on the audio thread.</summary>
        internal PerChannelDenoiserBank? RunningBank => Volatile.Read(ref _runningBuild)?.Bank;

        /// <summary>
        /// The failure the current choice's build left, or null while it is
        /// building, built or never failed. Read only, any thread (Sprint 49 Track
        /// Q phase B: the audition's twin reports a failed build at once rather
        /// than at its time limit).
        /// </summary>
        internal string? ChoiceFailure => Volatile.Read(ref Volatile.Read(ref _choice).Failure);

        /// <summary>
        /// What one buffer through <paramref name="bank"/> proves: "" when any frame
        /// passed through because the engine was unavailable (the id stays, the
        /// processing does not); <paramref name="id"/> when the engine itself took
        /// a frame; null when the buffer completed no frame at all, which proves
        /// nothing, so the last answer stands (repair round 2, Codex: a partial
        /// buffer made a dead engine's id reappear). Late frames count as taken,
        /// so a helper's start-up lateness does not flicker.
        /// </summary>
        private static string? ProcessedBy(PerChannelDenoiserBank bank, string id, long tookBefore, long failedBefore) =>
            bank.FallbackFrames != failedBefore ? "" : bank.EngineFrames != tookBefore ? id : null;

        /// <summary>The start failed and is told of, and what is heard carries on (<see cref="KeepsRunningWhenAStartFails"/>). False when nothing runs, or it is not to.</summary>
        private bool KeepsRunningAfter(Choice failed)
        {
            if (!KeepsRunningWhenAStartFails || Volatile.Read(ref _runningBuild)?.Bank == null) return false;
            if (Interlocked.Exchange(ref failed.FailureReported, 1) == 0)
                Publish(failed, false, Volatile.Read(ref failed.Failure), slotStopped: true);
            return true;
        }

        private void StopFailedChoice(Choice choice)
        {
            // Only this audio thread releases the audible bank. A builder
            // leaves a failure on its choice; the next buffer applies it,
            // including while disabled, before reporting that the slot stopped.
            var old = Interlocked.Exchange(ref _runningBuild, null)?.Bank;
            Volatile.Write(ref _processingId, "");
            if (old != null) Retire(old);
            _runningApplied = null;
            if (_warming != null) { Retire(_warming.Bank); _warming = null; }
            _warmSamples = 0; _wasActive = false;
            // Never speak a result for a slot nobody used (Sprint 49 Track E,
            // E5). The constructor's default engine (generation 0) can fail to
            // build on a machine that cannot run it (every 32-bit launch until
            // #739, an install missing rnnoise.dll), and this runs on the first
            // receive buffer whether or not the slot was ever enabled. Held at
            // the source: the failure is NOT marked reported, so if the
            // operator later turns this slot on with that choice still in
            // place, the next buffer reports it then, once.
            if (choice.Generation == 0 && !HasBeenEnabled) return;
            if (Interlocked.Exchange(ref choice.FailureReported, 1) == 0)
                Publish(choice, false, Volatile.Read(ref choice.Failure), slotStopped: true);
        }

        // ── The shared delay, the aligned switch and the mute (#873, Sprint 49 Track P) ──
        //
        // Receive only. A transmit slot never warms, never pads and never mutes:
        // ProcessTransmit touches none of this, and its lines are not allocated.

        /// <summary>The longest pad a receive slot holds: 250 ms. A plan that would need more is treated as outside the set.</summary>
        public const int MaxPadSamples = 12000;

        /// <summary>The Mute switch's planned gap: about 100 ms (#873, Noel 2026-11-08 12:48).</summary>
        public const int MuteSamples = 4800;

        /// <summary>How the new engine comes back after the Mute gap: 5 ms on the shared ramp.</summary>
        public const int MuteRampSamples = 240;

        private SharedDelayPlan _plan = SharedDelayPlan.None;

        /// <summary>
        /// This family's shared delay and the engines that share it, published by
        /// the noise controller off the audio thread; read by the audio thread when
        /// the slot turns on and when a switch begins warming.
        /// </summary>
        public SharedDelayPlan SharedPlan
        {
            get => Volatile.Read(ref _plan);
            set => Volatile.Write(ref _plan, value ?? SharedDelayPlan.None);
        }

        /// <summary>
        /// Whether a line recorded during this buffer could give a delay that may
        /// not be shared (<see cref="EngineTimings"/>): NVIDIA's own, or a shared
        /// one it set. The audio thread's; <see cref="WatchDelays"/> decides it at
        /// the start of each buffer, and each record carries it (<see cref="WithheldNow"/>).
        /// </summary>
        private bool _delaysWithheld;

        /// <summary>
        /// True while NVIDIA's engine runs or warms here, while an engine here is
        /// held to a delay NVIDIA's set, and from then until what is heard has
        /// finished moving away from that delay, because those lines give it as
        /// where they started. Otherwise false: every other line keeps its figures.
        /// </summary>
        private void WatchDelays()
        {
            if (!_wasActive && !_offPhase)
            {
                // Off, and nothing of the old sound is left: turning on starts from the plan in force.
                _planSeen = null;
                _warmPlan = null;
                _delaysWithheld = false;
                WithheldNow();
                return;
            }
            if (!WithheldNow() || Moving) return;
            _delaysWithheld = false;
            WithheldNow();
        }

        /// <summary>For a record about to be made: a plan can arrive in the middle of a buffer, after <see cref="WatchDelays"/> has asked.</summary>
        private bool WithheldNow()
        {
            var warming = _warming?.Running;
            bool Kept(RunningBuild? build) => build != null && (!EngineTimings.MayBeShared(build.Id)
                || HeldTo(_plan, build) || HeldTo(_planSeen, build) || (warming != null && HeldTo(_warmPlan, build)));
            static bool HeldTo(SharedDelayPlan? plan, RunningBuild build) => plan is { Withheld: true } && plan.Contains(build.Id, ModelOf(build.Initial));
            return _delaysWithheld |= Kept(_runningBuild) || Kept(warming);
        }

        /// <summary>What is heard is on its way from one delay to another.</summary>
        private bool Moving => Volatile.Read(ref _draining) != 0 || _transitional || _retimePending || _preGrowTo >= 0 || _onPhase || _offPhase;

        private static int _switchMute;

        /// <summary>
        /// The Mute switch (ruled 2026-11-08 12:57; default off): a receive engine
        /// change fades the old engine out across the switch buffer, holds
        /// <see cref="MuteSamples"/> of silence, then fades the new engine in.
        /// App-wide, read by the audio thread once per switch.
        /// </summary>
        public static bool SwitchMuteEnabled
        {
            get => Volatile.Read(ref _switchMute) != 0;
            set => Volatile.Write(ref _switchMute, value ? 1 : 0);
        }

        /// <summary>Tests only: this slot's Mute switch, instead of the app-wide one, so a test never changes what another test's slots do.</summary>
        internal bool? MuteOverrideForTest { get; set; }

        /// <summary>What one switch did, for the trace and for tests: aligned or not, the measured correlation per channel (first two), the delay then held, and whether it was a muted switch.</summary>
        internal readonly record struct SwitchNote(bool Aligned, float R0, float R1, int Held, bool Mute, bool Withheld = false);

        /// <summary>Tests only: the last switch this slot made.</summary>
        internal SwitchNote? LastSwitch { get; private set; }

        /// <summary>
        /// The delay the slot's output is held at now, in samples; -1 when it
        /// holds none (the running engine is outside the set). What is IN FORCE,
        /// not what the latest plan asks for: a new plan reaches the running
        /// engine at its next safe point (repair 1, B2), and until then this still
        /// says the old figure. Read by the Advanced tab's readout off the audio thread.
        /// </summary>
        internal int HeldSamples => Volatile.Read(ref _draining) != 0 ? Volatile.Read(ref _actualReport) : Volatile.Read(ref _held);

        /// <summary>What one retime did (repair 1, B2): the delay it moved from and to (the engine's own delay when unpadded), the correlation of the two taps across the fade, and whether it was faded or cut (the cross-fade switch off).</summary>
        internal readonly record struct RetimeNote(int From, int To, float R0, float R1, bool Faded, bool Drained = false);

        /// <summary>Tests only: the last retime this slot made.</summary>
        internal RetimeNote? LastRetime { get; private set; }

        private PadLine? _runPad, _warmPad;
        private int _held = -1, _warmTarget = -1;
        private Built? _warmDecidedFor;
        private bool _warmAligned, _haveCorrelation, _warmStale;
        private float[] _corr = Array.Empty<float>();
        // The retime's own scratch (repair 2): a retime can now run while a switch
        // warms, and must not overwrite the incoming engine's output or its correlation.
        private float[] _retimeAudio = Array.Empty<float>();
        private float[] _retimeCorr = Array.Empty<float>();
        private int _muteLeft, _rampLeft;

        // Which plan the hold was decided on (repair 1, B2). The BASIS is what a
        // plan said about the running engine: its shared figure when the engine
        // is a member, -1 when it is not. A newly published plan that says the
        // same thing changes nothing (the controller republishes often); one that
        // says something else makes the hold stale, and the running engine moves
        // to the new target at its next safe point. A stale hold is never
        // inherited by the next switch.
        private int _heldBasis = -1, _warmBasis = -1;
        private SharedDelayPlan? _planSeen, _warmPlan;
        private bool _retimePending;
        private int _retimeTarget = -1, _retimeBasis = -1;

        private static string? ModelOf(IReadOnlyDictionary<string, EngineSettingValue>? values) =>
            values != null && values.TryGetValue("model", out var v) ? v.Choice : null;

        /// <summary>What a plan says about an engine: its shared figure when the engine is a member, -1 when it is not.</summary>
        private static int Basis(SharedDelayPlan plan, string id, string? model) => plan.Contains(id, model) ? plan.Samples : -1;

        /// <summary>The delay an engine's output actually comes out at: the hold, or its own delay when it holds none.</summary>
        private static int Effective(int held, int own) => held >= 0 ? Math.Max(held, own) : own;

        /// <summary>The slot turns on: forget the old timeline and decide what the running engine is held at, from the plan in force now.</summary>
        private void BeginActive(RunningBuild? run, PerChannelDenoiserBank? running)
        {
            var plan = SharedPlan;
            _planSeen = plan;
            _runPad?.Clear();
            if (run != null && running != null)
            {
                string? model = ModelOf(run.Initial);
                _held = HoldFor(plan, run.Id, model, running.LatencySamples);
                _heldBasis = Basis(plan, run.Id, model);
            }
            else { _held = -1; _heldBasis = -1; }
            _retimePending = false;
            _warmDecidedFor = null;
            _warmStale = false;
            _muteLeft = 0; _rampLeft = 0;
            _runLineActive = false;
            _transitional = false;
            _preGrowTo = -1;
            _startFixed = true;
            Volatile.Write(ref _draining, 0);
        }

        /// <summary>The delay to hold an engine at when it is the one running: the plan's shared figure (or its own, if larger) when it is in the plan; -1 otherwise.</summary>
        private int HoldFor(SharedDelayPlan plan, string id, string? model, int own)
        {
            if (_runPad == null || !plan.Contains(id, model)) return -1;
            int held = Math.Max(plan.Samples, own);
            return held - own <= MaxPadSamples ? held : -1;
        }

        /// <summary>
        /// A switch begins warming, or the plan changed while it warms: decide
        /// what the incoming bank is padded to, and whether the switch is aligned.
        /// Aligned when both engines are in the plan and the delay held now is the
        /// one this plan asks for: the incoming one is padded to exactly that
        /// delay, so the two outputs carry the same content and no time moves. A
        /// helper figure read before its first open can be half a millisecond out
        /// (<see cref="ReceiveSharedDelay.RoundingSamples"/>), so an incoming
        /// engine up to that much slower is still aligned and moves time by that
        /// much; anything more is today's switch.
        /// <para>
        /// A hold from an EARLIER plan is never inherited (repair 1, B2): the
        /// incoming engine takes the current plan's figure, and the switch is
        /// aligned only if that happens to be the delay held now. Otherwise the
        /// switch itself moves time, once, as today's switch does.
        /// </para>
        /// <para>
        /// A pending retime is NOT dropped here (repair 2, R1-B1): the running
        /// engine keeps following the plan while this engine warms, because a
        /// late incoming engine can keep the warm-up going indefinitely. When that
        /// retime lands, the decision is made again against the hold it left, so
        /// the incoming target and the aligned decision agree with what is heard.
        /// The switch itself drops a retime still waiting when it completes.
        /// </para>
        /// </summary>
        private void DecideWarm(Built warming, RunningBuild? run, PerChannelDenoiserBank? running, SharedDelayPlan plan)
        {
            bool first = !ReferenceEquals(_warmDecidedFor, warming);
            _warmDecidedFor = warming;
            _warmPlan = plan;
            _warmStale = false;
            int own = warming.Bank.LatencySamples;
            string? model = ModelOf(warming.Running?.Initial);
            string id = warming.Running!.Id;
            bool incomingIn = _warmPad != null && plan.Contains(id, model);
            bool holdCurrent = run != null && Basis(plan, run.Id, ModelOf(run.Initial)) == _heldBasis;
            int target;
            bool aligned = false;
            if (running != null && _held >= 0 && holdCurrent && incomingIn && own <= _held + ReceiveSharedDelay.RoundingSamples)
            {
                target = Math.Max(_held, own);
                aligned = true;
            }
            else
            {
                target = incomingIn ? HoldFor(plan, id, model, own) : -1;
                if (running != null && _held >= 0 && target >= _held && target <= _held + ReceiveSharedDelay.RoundingSamples) aligned = true;
            }
            int basis = Basis(plan, id, model);
            if (!first && target == _warmTarget && aligned == _warmAligned) { _warmBasis = basis; return; }
            _warmTarget = target;
            _warmAligned = aligned;
            _warmBasis = basis;
            _haveCorrelation = false;
            if (_warmTarget >= 0) { _warmPad!.Clear(); _warmSamples = 0; }
        }

        /// <summary>
        /// The running engine alone, after its bank: notice a new plan (repair 1,
        /// B2). If it says the same about this engine as the plan the hold was
        /// decided on, nothing changes. If not, the new target is pending, and
        /// <see cref="PadRunning"/> moves to it at the next safe point. An empty
        /// plan, or one this engine has left, means no padding.
        /// <para>
        /// A pending retime keeps what its line has gathered when another plan
        /// arrives (repair 3, R2-B1). The line holds this engine's own output,
        /// whatever delay it is being gathered for, so a plan asking for the same
        /// target again, or for a different one, carries on from it. The line is
        /// cleared only when it STARTS being fed (no hold and nothing pending
        /// before), so its history is this engine's alone. Clearing it on every
        /// new plan object, as repairs 1 and 2 did while the engine held nothing,
        /// let a controller that republishes on every favourite change, engine
        /// choice and selection result restart the retime indefinitely.
        /// </para>
        /// </summary>
        private void CheckPlan(RunningBuild run, PerChannelDenoiserBank running)
        {
            var plan = SharedPlan;
            if (ReferenceEquals(plan, _planSeen)) return;
            _planSeen = plan;
            string? model = ModelOf(run.Initial);
            int basis = Basis(plan, run.Id, model);
            if (basis == _heldBasis) { _retimePending = false; return; }
            int own = running.LatencySamples;
            int target = HoldFor(plan, run.Id, model, own);
            // Whether PadRunning has been feeding the line: it does while a hold
            // is in force or a retime is pending, and only then.
            bool fed = _held >= 0 || _retimePending;
            if (Effective(target, own) == Effective(_held, own))
            {
                // Nothing moves in time: adopt it. A pad line that starts being
                // fed starts empty, so its history is this engine's alone.
                if (!fed && target >= 0 && !_lagThisBuffer) _runPad!.Clear();
                Volatile.Write(ref _held, target);
                _heldBasis = basis;
                _retimePending = false;
                _transitional = false;
                return;
            }
            // Phase 2's lines clear themselves when they start being fed (PadRunningLag).
            if (!fed && !_lagThisBuffer) _runPad!.Clear();
            _retimeTarget = target;
            _retimeBasis = basis;
            _retimePending = true;
        }

        /// <summary>
        /// Pad the running engine's output to the delay held. With a retime
        /// pending, the line is fed (at no pad, if none is held) until it holds
        /// enough of this engine's own output for the new delay; that buffer is
        /// the safe point: both delays are read from the one line, and the old is
        /// faded into the new across the buffer on the shared correlation-matched
        /// ramp (a cut when the cross-fade switch is off). Time moves once, by
        /// the difference, and is faded, never jumped. On the audio thread: no
        /// allocation beyond the existing switch buffer, no wait.
        /// </summary>
        /// <summary>
        /// The scratch at <paramref name="n"/> floats: as it is, or the one the build
        /// worker prepared. Allocates on this thread only when the buffer length
        /// changed with no build since, which the receive stream never does.
        /// </summary>
        private void EnsureScratch(int n)
        {
            if (_nextAudio.Length == n) return;
            var prepared = Interlocked.Exchange(ref _preparedScratch, null);
            _nextAudio = prepared != null && prepared.Length == n ? prepared : new float[n];
        }

        /// <summary>
        /// Tests only: while set and not signalled, the scratch maker waits before it
        /// makes anything, as it would behind a busy pool. Opens, deterministically,
        /// the window the constructor's scratch exists to cover.
        /// </summary>
        internal ManualResetEventSlim? ScratchMakerGateForTest { get; set; }

        /// <summary>Tests only: a scratch of <paramref name="n"/> floats is ready for the audio thread.</summary>
        internal bool ScratchReadyForTest(int n) => _nextAudio.Length == n || Volatile.Read(ref _preparedScratch)?.Length == n;

        /// <summary>
        /// Makes the scratch for a new buffer length off the audio thread, so the
        /// audio thread allocates nothing for it (B4). Since Track RT (#1232) the
        /// request only sets a latch and the slot's pending flag; the off-audio
        /// writer makes the array (it used to be queued to the thread pool from
        /// the audio thread).
        /// </summary>
        private sealed class ScratchMaker
        {
            private readonly PcDenoiseSlot _slot;
            private int _busy, _length;
            public ScratchMaker(PcDenoiseSlot slot) => _slot = slot;

            /// <summary>Audio side: a scratch of this length is wanted. No allocation, nothing queued.</summary>
            public void Request(int length)
            {
                if (Volatile.Read(ref _slot._preparedScratch)?.Length == length) return;
                if (Interlocked.Exchange(ref _busy, 1) != 0) return;
                Volatile.Write(ref _length, length);
                _slot._events.Signal();
            }

            public bool Requested => Volatile.Read(ref _busy) != 0;

            /// <summary>Off the audio thread: make what was asked for, if anything was.</summary>
            public void MakeIfRequested()
            {
                if (Volatile.Read(ref _busy) == 0) return;
                // Tests only: hold the maker, as a busy writer would (Codex's re-check, R4a).
                _slot.ScratchMakerGateForTest?.Wait(TimeSpan.FromSeconds(10));
                int length = Volatile.Read(ref _length);
                Volatile.Write(ref _slot._preparedScratch, new float[length]);
                Volatile.Write(ref _busy, 0);
            }
        }

        private void PadRunning(float[] audio, PerChannelDenoiserBank running, RxContentClass cls)
        {
            if (_lagThisBuffer) PadRunningLag(audio, running, cls);
            else PadRunningPhaseOne(audio, running);
        }

        // ── Phase 2: the lag shifter in the slot (#873, Sprint 49 Track P2) ──
        //
        // Receive only, and only while the cross-fade switch is on. Every delay
        // change is a drain or a growth of a line by whole splices
        // (RxLagShifter), so time never jumps: a retime, the hold left over by a
        // switch, the pre-growth before a slower engine, and turning computer
        // noise reduction on or off.

        /// <summary>The hold a switch leaves behind until the plan is read again: no plan says this, so the next look at the plan always moves it.</summary>
        private const int TransitionalBasis = -2;

        /// <summary>
        /// The longest a pre-growth may run before the switch falls back to
        /// today's: the ease-in plus twice the time the growth
        /// takes at the engine-switch policy's period rate (its slowest path, voice
        /// with no pauses, or a carrier spliced one period at a time), between 1 and
        /// 8 seconds. My judgement: on noise the
        /// gap path does it in a fraction of that; a bound shorter than the
        /// period path's own time would fall back on every voiced switch.
        /// </summary>
        internal static int PreGrowBoundFrames(int frames, int sampleRate)
        {
            double seconds = RxLagBudget.EaseInMilliseconds / 1000.0 + 2.0 * frames / (double)sampleRate / LagPolicy.EngineSwitch.PeriodRate;
            return (int)(Math.Clamp(seconds, PreGrowMinSeconds, PreGrowMaxSeconds) * sampleRate);
        }
        internal const double PreGrowMinSeconds = 1.0, PreGrowMaxSeconds = 8.0;

        private readonly RxLagBudget? _budget;
        private PadLine? _dryPad;
        private bool _lagThisBuffer, _runLineActive, _transitional, _warmLag, _startFixed;
        private Built? _warmFellBack;
        private int _preGrowTo = -1, _preGrowFrames, _preGrowBound;
        private bool _onPhase, _offPhase, _dryFlowing;
        private int _onFrames, _onTarget, _onBound;
        private int _draining, _actualReport = -1;

        /// <summary>Tests only: false runs phase 1's paths with the cross-fade switch on (today's code, the positive control).</summary>
        internal bool? ShifterOverrideForTest { get; set; }

        /// <summary>Whether this buffer's delay changes go through the lag shifter: the cross-fade switch on, and no test override.</summary>
        private bool Shifting => CrossFadeOn && (ShifterOverrideForTest ?? true);

        /// <summary>What one turn on or off did, for the trace and tests: on or off, the delay it grew to or drained from, the fade's correlation, and whether it fell back.</summary>
        internal readonly record struct TurnNote(bool On, int Delay, float R0, bool FellBack);

        /// <summary>Tests only: the last turn on or off made through the lag shifter.</summary>
        internal TurnNote? LastTurn { get; private set; }

        /// <summary>Tests only: a turn-on or turn-off is still in progress (the dry line is being grown or drained).</summary>
        internal bool TurningForTest => _onPhase || _offPhase;

        /// <summary>Tests only: the running line is draining, growing or pre-growing.</summary>
        internal bool DrainingForTest => Moving;

        /// <summary>Tests only: the lines' cores, for their counters.</summary>
        internal (RxLagShifter Run, RxLagShifter Warm, RxLagShifter Dry)? LinesForTest =>
            _runPad == null ? null : (_runPad.Shifter, _warmPad!.Shifter, _dryPad!.Shifter);

        /// <summary>
        /// Receive, on the audio thread: how far behind its input this slot's
        /// output is heard now, in samples: the dry line's delay while turning on
        /// or off, the running engine's delay and pad while processing, nothing
        /// while off. The pipeline reads it to give the playback queue the class
        /// of the audio coming out (#873 phase 2).
        /// </summary>
        internal int HeardDelaySamples
        {
            get
            {
                if (_runPad == null) return 0;
                if (_onPhase || _offPhase) return _dryPad!.Delay;
                if (!_wasActive) return 0;
                var bank = Volatile.Read(ref _runningBuild)?.Bank;
                return bank == null ? 0 : RunningActual(bank);
            }
        }

        /// <summary>The delay the running engine's output is heard at now: its own, plus its line when the line is in use.</summary>
        private int RunningActual(PerChannelDenoiserBank running) => running.LatencySamples + (_runLineActive ? _runPad!.Delay : 0);

        private static long Splices(PadLine line) => line.Shifter.TotalPeriodSplices + line.Shifter.TotalGapSplices + line.Shifter.TotalSeamJoins;

        /// <summary>
        /// The running engine's line, steered toward what it should hold: the
        /// pre-growth target while a slower engine warms; else a pending retime's
        /// target; else the hold. A line that starts being fed starts empty, so its
        /// history is this engine's alone (repair 3's rule); a line drained to no
        /// pad stops being used, and the output is then the bank's, exactly.
        /// </summary>
        private void PadRunningLag(float[] audio, PerChannelDenoiserBank running, RxContentClass cls)
        {
            if (_runPad == null) { Heard(SeamSource.Bank, latency: running.LatencySamples); return; }
            int own = running.LatencySamples;
            int target = _preGrowTo >= 0 ? _preGrowTo : _retimePending ? Effective(_retimeTarget, own) : Effective(_held, own);
            int targetPad = Math.Max(0, target - own);
            if (!_runLineActive && targetPad == 0) { Volatile.Write(ref _draining, 0); _startFixed = false; Heard(SeamSource.Bank, latency: own); return; }
            if (!_runLineActive)
            {
                _runPad.Clear();
                _runLineActive = true;
                // At the start of processing nothing has been heard from this engine, so
                // its pad starts as phase 1's did: silence for the pad's length. Only a
                // line that joins a plan while its engine is heard grows by splices.
                if (_startFixed) _runPad.SetDelay(targetPad);
            }
            _startFixed = false;
            _runPad.ClassLag = own;
            int from = RunningActual(running);
            var cause = _preGrowTo >= 0 || _transitional ? LagCause.EngineSwitch : LagCause.Retime;
            MarkSeams(_runPad, own);
            _runPad.Steer(audio, targetPad, LagPolicy.EngineSwitch, cause, cls);
            Heard(SeamSource.Line, _runPad);
            TraceEvents(_runPad, cause);
            if (_retimePending && _preGrowTo < 0 && _runPad.SettledAt(targetPad))
            {
                // Landed: the retime is a drain or a growth, never a jump, and never a fade between two taps.
                var e = _runPad.Shifter.TryPeekActive(out var active) ? active : default;
                var note = new RetimeNote(Effective(_held, own), Effective(_retimeTarget, own),
                    e.WorstCorrelation == 0 ? 1f : e.WorstCorrelation, e.WorstCorrelation == 0 ? 1f : e.WorstCorrelation, true, Drained: true);
                LastRetime = note;
                Volatile.Write(ref _held, _retimeTarget);
                _heldBasis = _retimeBasis;
                _retimePending = false;
                _transitional = false;
                if (!_transitional && cause == LagCause.Retime) TraceRetime(note);
            }
            if (targetPad == 0 && _runPad.Delay == 0 && !_runPad.Shifter.Fading && !_retimePending && _preGrowTo < 0) _runLineActive = false;
            int heldPad = Math.Max(0, Effective(_held, own) - own);
            bool moving = _retimePending || _preGrowTo >= 0 || (_runLineActive && _runPad.Delay != heldPad);
            Volatile.Write(ref _actualReport, RunningActual(running));
            Volatile.Write(ref _draining, moving ? 1 : 0);
        }

        /// <summary>
        /// A warm-up through the lag shifter. The incoming engine is padded to the
        /// delay the running engine is heard at NOW when it is faster, and the
        /// running engine's line is pre-grown to the incoming delay when it is
        /// slower; either way the switch is the matched fade between two outputs
        /// of the same content, and time does not move. The switch waits for a
        /// buffer on which the running line made no splice (phase 1's
        /// <c>!retimed</c> guard, generalised), and afterwards the hold is
        /// transitional, so the plan is read again and the new engine's line is
        /// drained or grown to its own figure.
        /// </summary>
        private void WarmStepLag(float[] audio, Choice choice, RunningBuild run, PerChannelDenoiserBank running, RxContentClass cls)
        {
            var warming = _warming!;
            string id = warming.Running!.Id;
            ApplyParameters(warming.Bank, id, ref warming.Applied);
            var plan = SharedPlan;
            bool first = !ReferenceEquals(_warmDecidedFor, warming);
            if (first || !ReferenceEquals(_warmPlan, plan)) DecideWarmLag(warming, running, plan, first);
            int n = audio.Length, frames = n / _channels;
            EnsureScratch(n);
            audio.CopyTo(_nextAudio, 0);
            int runBefore = RunningActual(running);
            long late = warming.Bank.LateFrames, failed = warming.Bank.FallbackFrames;
            warming.Bank.Process(_nextAudio, GetStrength(id));
            int ownIn = warming.Bank.LatencySamples;
            // The running engine may be draining under a new plan while this warms
            // (R1-B1), so faster or slower is asked again on every buffer.
            if (_preGrowTo < 0 && ownIn > runBefore + _runPad!.Shifter.MinLagFrames - 1)
            { _preGrowTo = ownIn; _preGrowFrames = 0; _preGrowBound = PreGrowBoundFrames(ownIn - runBefore, _sampleRate); }
            else if (_preGrowTo >= 0) _preGrowTo = ownIn;
            bool slower = _preGrowTo >= 0;
            int pad = slower ? 0 : Math.Max(0, runBefore - ownIn);
            _warmPad!.ClassLag = ownIn;
            MarkSeams(_warmPad, ownIn);
            _warmPad.Process(_nextAudio.AsSpan(0, n), pad, cls);
            bool produced = late == warming.Bank.LateFrames && failed == warming.Bank.FallbackFrames;
            if (failed != warming.Bank.FallbackFrames)
            {
                // A throw or lost availability is a failed start, not endless warming (as phase 1).
                _warming = null;
                _preGrowTo = -1;
                Retire(warming.Bank);
                if (StoppedWarming(warming)) { RunAlone(audio, choice, run, cls); return; }
                Volatile.Write(ref warming.Choice.Failure, "processing-failed");
                if (KeepsRunningAfter(warming.Choice)) { RunAlone(audio, choice, run, cls); return; }
                StopFailedChoice(warming.Choice);
                return;
            }
            long runningTook = running.EngineFrames, runningFailed = running.FallbackFrames;
            running.Process(audio, GetStrength(run.Id));
            long splicesBefore = Splices(_runPad!);
            // The running engine follows a new plan while another warms (repair 2, R1-B1);
            // a pre-growth takes precedence until it ends (PadRunningLag).
            CheckPlan(run, running);
            PadRunningLag(audio, running, cls);
            string? processedBy = ProcessedBy(running, run.Id, runningTook, runningFailed);
            int runNow = RunningActual(running);
            bool moved = Splices(_runPad!) != splicesBefore || _runPad!.Shifter.Fading || runNow != runBefore;
            CountWarm(warming, frames, produced);
            if (slower) _preGrowFrames += frames;
            int heard = slower ? ownIn : runBefore;
            int need = Math.Max(_sampleRate / 10, heard + 2 * frames);
            // Exact: a switch within a splice of the target would replay (or skip) the
            // difference, and a region the growth just repeated could be heard a third time.
            bool lined = !slower || runNow == ownIn;
            if (!moved && lined && _warmSamples >= need && _warmPad.Filled >= pad && ReferenceEquals(choice, Volatile.Read(ref _choice)))
            {
                InstallHook?.Invoke("before-running-id");
                var next = _nextAudio.AsSpan(0, n);
                AlignedSwitch.Correlation(audio, next, _channels, _corr);
                AlignedSwitch.Fade(audio, next, _channels, _corr);
                var note = new SwitchNote(true, _channels > 0 ? _corr[0] : 0, _channels > 1 ? _corr[1] : 0, heard, false, WithheldNow());
                LastSwitch = note;
                (_runPad, _warmPad) = (_warmPad, _runPad);
                _runLineActive = true;
                // Transitional: no plan says this hold, so the plan is read again on the
                // next buffer and the new engine is drained or grown to its own figure.
                Volatile.Write(ref _held, heard);
                _heldBasis = TransitionalBasis;
                _planSeen = null;
                _retimePending = false;
                _transitional = true;
                _preGrowTo = -1;
                Volatile.Write(ref _runningBuild, warming.Running);
                InstallHook?.Invoke("after-running-id");
                _runningApplied = warming.Applied;
                _warming = null;
                Retire(running);
                _announced = choice.Generation;
                Publish(choice, true, note: note);
                Volatile.Write(ref _processingId, id);
                return;
            }
            if (slower && _preGrowFrames > _preGrowBound)
            {
                // The pre-growth did not land in time: this switch falls back to
                // today's (phase 1's decision and fade), and the trace says so.
                _runPad.Shifter.MarkFallback();
                TraceDrain(LagCause.EngineSwitch, default, fellBack: true, onOff: 0, delay: ownIn);
                _preGrowTo = -1;
                _warmLag = false;
                _warmFellBack = warming;
                _warmDecidedFor = null;
            }
            ApplyMute(audio);
            if (processedBy != null) Volatile.Write(ref _processingId, processedBy);
        }

        /// <summary>
        /// The longest warm-up of an engine whose answers can be late in this
        /// process (NVIDIA noise reduction, #768): three seconds, as
        /// <see cref="EngineKeepUpRule.DefaultStuckWarmup"/>. After that it takes
        /// over late or not. A late frame is the plain audio at the engine's own
        /// delay, and the keep-up rule, which judges only an engine that is running,
        /// then says that it cannot keep up.
        /// </summary>
        internal int WarmLimitSamples => 3 * _sampleRate;

        private Built? _warmTimed;
        private int _warmTotal;

        /// <summary>One warm-up buffer: only an unbroken run of answers counts toward taking over, until the limit. A helper engine has no limit here: its own warm-up rule warns.</summary>
        private void CountWarm(Built warming, int frames, bool produced)
        {
            if (!ReferenceEquals(_warmTimed, warming)) { _warmTimed = warming; _warmTotal = 0; }
            if (_warmTotal < WarmLimitSamples) _warmTotal += frames;
            if (produced || (_warmTotal >= WarmLimitSamples && warming.Bank.EngineFor(0) is not WdspHelperEngine)) _warmSamples += frames;
            else _warmSamples = 0;
        }

        /// <summary>A lag-shifter warm-up begins, or the plan changed under it: is the incoming engine faster or slower than what is heard now?</summary>
        private void DecideWarmLag(Built warming, PerChannelDenoiserBank running, SharedDelayPlan plan, bool first)
        {
            _warmDecidedFor = warming;
            _warmPlan = plan;
            _warmStale = false;
            _warmAligned = true;
            _warmBasis = Basis(plan, warming.Running!.Id, ModelOf(warming.Running.Initial));
            if (first) { _warmPad!.Clear(); _warmSamples = 0; }
            int ownIn = warming.Bank.LatencySamples, heard = RunningActual(running);
            if (ownIn > heard + _runPad!.Shifter.MinLagFrames - 1)
            {
                if (_preGrowTo != ownIn) { _preGrowTo = ownIn; _preGrowFrames = 0; _preGrowBound = PreGrowBoundFrames(ownIn - heard, _sampleRate); }
            }
            else _preGrowTo = -1;
        }

        /// <summary>
        /// Computer noise reduction turned off with the lag shifter: the dry
        /// signal, from its line, at the delay in force, faded in against the
        /// processed output by the matched fade (the follow-up measured their
        /// correlation at 0.09 to 0.15, which is what the matched fade is for);
        /// then the dry line drains to no delay at all, and the slot keeps running
        /// until it has. #1169: the bank is cleared as before, after its last buffer.
        /// </summary>
        private void TurnOff(float[] audio, RunningBuild run, PerChannelDenoiserBank running, RxContentClass cls)
        {
            int n = audio.Length;
            EnsureScratch(n);
            audio.CopyTo(_nextAudio, 0);
            var processed = _nextAudio.AsSpan(0, n);
            ApplyParameters(running, run.Id, ref _runningApplied);
            running.Process(_nextAudio, GetStrength(run.Id));
            int own = running.LatencySamples;
            if (_runLineActive) { MarkSeams(_runPad, own); _runPad!.Process(processed, _runPad.Delay, cls); }
            int delay = own + (_runLineActive ? _runPad!.Delay : 0);
            _dryPad!.ClassLag = 0;
            MarkSeams(_dryPad, 0);
            _dryPad.Process(audio, delay, cls);
            // The fade ends on the dry signal, at the same delay: its seams are the ones heard.
            Heard(SeamSource.Line, _dryPad);
            AlignedSwitch.Correlation(processed, audio, _channels, _corr);
            AlignedSwitch.Fade(processed, audio, _channels, _corr);
            processed.CopyTo(audio);
            running.ClearCarry();
            _warming?.Bank.ClearCarry();
            _runLineActive = false;
            Volatile.Write(ref _draining, 0);
            _offPhase = true;
            var note = new TurnNote(false, delay, _channels > 0 ? _corr[0] : 0, false);
            LastTurn = note;
            TraceDrain(LagCause.TurnOff, default, fellBack: false, onOff: -1, delay: delay);
        }

        /// <summary>After a turn-off: the dry line drains to no delay on the engine-switch policy, and the slot keeps running until it has.</summary>
        private void DrainDry(float[] audio, RxContentClass cls)
        {
            _dryPad!.ClassLag = 0;
            MarkSeams(_dryPad, 0);
            _dryPad.Steer(audio, 0, LagPolicy.EngineSwitch, LagCause.TurnOff, cls);
            Heard(SeamSource.Line, _dryPad);
            TraceEvents(_dryPad, LagCause.TurnOff);
            if (_dryPad.Delay == 0 && !_dryPad.Shifter.Fading) _offPhase = false;
        }

        /// <summary>
        /// Computer noise reduction turned on with the lag shifter: the dry signal
        /// keeps playing, its line grows to the engine's delay while the engine
        /// warms, and then the matched fade from dry to processed. Today's
        /// start-up silence for the pad's length goes away.
        /// </summary>
        private void BeginTurnOn(PerChannelDenoiserBank running)
        {
            _onPhase = true;
            _onFrames = 0;
            // A dry line not being fed has a gap in its history: start it afresh, so a
            // growth repeats only audio that was just played. One still draining
            // from a turn-off carries on from where it is.
            if (!_offPhase) _dryPad!.Clear();
            _offPhase = false;
            int own = running.LatencySamples;
            _onTarget = Effective(_held, own);
            _onBound = PreGrowBoundFrames(Math.Max(0, _onTarget - _dryPad!.Delay), _sampleRate);
        }

        private void TurnOnStep(float[] audio, RunningBuild run, PerChannelDenoiserBank running, RxContentClass cls)
        {
            int n = audio.Length, frames = n / _channels;
            EnsureScratch(n);
            audio.CopyTo(_nextAudio, 0);
            var processed = _nextAudio.AsSpan(0, n);
            running.ListenToRemoved = ListenToRemoved;
            ApplyParameters(running, run.Id, ref _runningApplied);
            running.Process(_nextAudio, GetStrength(run.Id));
            int own = running.LatencySamples;
            _onTarget = Effective(_held, own);
            int pad = _onTarget - own;
            if (pad > 0) { _runPad!.ClassLag = own; MarkSeams(_runPad, own); _runPad.Process(processed, pad, cls); _runLineActive = true; }
            else _runLineActive = false;
            long splicesBefore = Splices(_dryPad!);
            _dryPad!.ClassLag = 0;
            MarkSeams(_dryPad, 0);
            _dryPad.Steer(audio, _onTarget, LagPolicy.EngineSwitch, LagCause.TurnOn, cls);
            // The dry signal is what is heard while it grows, and the fade into the
            // processed audio lines the two up first, so its seams are the heard ones.
            Heard(SeamSource.Line, _dryPad);
            TraceEvents(_dryPad, LagCause.TurnOn);
            bool moved = Splices(_dryPad) != splicesBefore || _dryPad.Shifter.Fading;
            _onFrames += frames;
            int need = Math.Max(_sampleRate / 10, _onTarget + 2 * frames);
            bool lined = _dryPad.Delay == _onTarget;
            if (!moved && lined && _onFrames >= need)
            {
                AlignedSwitch.Correlation(audio, processed, _channels, _corr);
                AlignedSwitch.Fade(audio, processed, _channels, _corr);
                LastTurn = new TurnNote(true, _onTarget, _channels > 0 ? _corr[0] : 0, false);
                TraceDrain(LagCause.TurnOn, default, fellBack: false, onOff: 1, delay: _onTarget);
                EndTurnOn(fellBack: false);
                Volatile.Write(ref _processingId, run.Id);
                return;
            }
            if (_onFrames >= _onBound)
            {
                // The dry line did not reach the engine's delay in time: today's turn-on, a cut.
                processed.CopyTo(audio);
                if (_runLineActive) Heard(SeamSource.Line, _runPad); else Heard(SeamSource.Bank, latency: own);
                _dryPad.Shifter.MarkFallback();
                LastTurn = new TurnNote(true, _onTarget, 0, true);
                TraceDrain(LagCause.TurnOn, default, fellBack: true, onOff: 1, delay: _onTarget);
                EndTurnOn(fellBack: true);
                Volatile.Write(ref _processingId, run.Id);
                return;
            }
            Volatile.Write(ref _processingId, "");
        }

        private void EndTurnOn(bool fellBack)
        {
            _onPhase = false;
            _dryPad?.Clear();
        }

        /// <summary>A gap in the audio (or a stream's start): nothing to be continuous with, so no dry line is grown or drained.</summary>
        private void ForgetDryFlow()
        {
            _dryPad?.Clear();
            _offPhase = false;
            _dryFlowing = false;
            if (_onPhase) _onPhase = false;
        }

        // -- Trace lines: record and drain (Codex's re-check of 5a0a8c93; Track RT, #1232) --
        //
        // The audio path only copies a fixed record into a preallocated ring
        // (the shared helper's, JJTrace.RecordRing). The off-audio writer formats
        // and writes the lines, in order, on its period: nothing is asked for or
        // queued from inside a buffer's processing, nothing is formatted there,
        // and a line the last buffer records is written with no further buffer.

        private enum TraceKind : byte { Drain, Retime }

        private struct TraceRecord
        {
            public TraceKind Kind;
            public LagCause Cause;
            public RxLagEvent Event;
            public bool FellBack, Withheld;
            public int OnOff, Delay;
            public RetimeNote Note;
        }

        internal const int TraceCapacity = 64;
        private readonly RecordRing<TraceRecord> _traceRing = new(TraceCapacity);
        private readonly IOffAudioScheduler _scheduler, _eventScheduler;
        // One drain at a time, looking again before it stands down (Codex's re-check 2
        // of 0d8ecb3c): OffAudioWork.Drain's own discipline now, shared by the writer's
        // period and DisposeOwned's flush.
        private readonly SlotTraces _traceWork;
        private readonly SlotEvents _events;

        /// <summary>Tests only: each trace line, as it is written.</summary>
        internal Action<string>? TraceObserverForTest { get; set; }

        /// <summary>Tests only: lines recorded and not yet written.</summary>
        internal bool TracePendingForTest => _traceRing.Pending;

        /// <summary>Tests only: the slot's trace work and its event work (results, retirements, scratch, builds).</summary>
        internal OffAudioWork TraceWorkForTest => _traceWork;
        internal OffAudioWork EventWorkForTest => _events;

        /// <summary>Tests only: the record rings' own arrays, to prove neither is a large object.</summary>
        internal object TraceStorageForTest => _traceRing.Storage;
        internal object PublishStorageForTest => _publishes.Storage;

        /// <summary>Tests only: record a turn-off line carrying <paramref name="delay"/>, as the audio path does.</summary>
        internal void TraceForTest(int delay) => TraceDrain(LagCause.TurnOff, default, fellBack: false, onOff: -1, delay: delay);

        private void TraceDrain(LagCause cause, in RxLagEvent e, bool fellBack, int onOff, int delay)
        {
            var r = new TraceRecord { Kind = TraceKind.Drain, Cause = cause, Event = e, FellBack = fellBack, OnOff = onOff, Delay = delay };
            RecordTrace(ref r);
        }

        private void TraceRetime(in RetimeNote note)
        {
            var r = new TraceRecord { Kind = TraceKind.Retime, Note = note };
            RecordTrace(ref r);
        }

        /// <summary>The audio path's side: copy one record into the ring. No allocation, no lock, no wait.</summary>
        private void RecordTrace(ref TraceRecord r)
        {
            r.Withheld = WithheldNow();
            _traceRing.TryRecord(in r);
        }

        /// <summary>Format and write every recorded line, in order, on this thread (the slot's disposal; tests). Never the audio thread.</summary>
        internal void DrainTraces() => _traceWork.Drain();

        private void WriteRecordedTraces()
        {
            _traceRing.TakePending();
            long dropped = _traceRing.TakeLost();
            if (dropped > 0) WriteTrace($"PcDenoiseSlot: {Family} lag shifter: {dropped} trace line(s) lost: the ring filled before they were written");
            // What was recorded when this pass began, in order; anything later is the
            // next pass's, after its own loss line (OffAudioWork looks again).
            for (int n = _traceRing.Count; n > 0 && _traceRing.TryTake(out var r); n--) WriteTrace(FormatTrace(in r));
        }

        private sealed class SlotTraces : OffAudioWork
        {
            private readonly PcDenoiseSlot _slot;
            public SlotTraces(PcDenoiseSlot slot) => _slot = slot;
            public override bool Pending => base.Pending || _slot._traceRing.Pending;
            protected override void DrainCore() => _slot.WriteRecordedTraces();
        }

        private string FormatTrace(in TraceRecord r)
        {
            if (r.Kind == TraceKind.Retime)
            {
                var n = r.Note;
                return $"PcDenoiseSlot: {Family} retimed to a new shared delay: " +
                    (r.Withheld ? $"({EngineTimings.Note})" : $"from {n.From} to {n.To} samples, " +
                    (n.Faded ? "faded" : "cut") + $", correlation {n.R0:0.000} and {n.R1:0.000}");
            }
            var e = r.Event;
            string head = $"PcDenoiseSlot: {Family} lag shifter: ";
            // Not that it fell back to a cut either: that says a delay was not reached in time.
            if (r.Withheld)
                return head + (r.OnOff > 0 ? "turned on" : r.OnOff < 0 ? "turned off" : r.Cause.ToString()) + $" ({EngineTimings.Note})";
            string body = r.OnOff > 0
                ? (r.FellBack ? $"turned on by a cut: the dry signal did not reach {r.Delay} samples in time (fell back)" : $"turned on, the dry signal grown to {r.Delay} samples, matched fade")
                : r.OnOff < 0 ? $"turned off: the dry signal at {r.Delay} samples, matched fade, draining to none"
                : r.FellBack && e.Requested == 0 ? $"switch fell back to today's: the pre-growth to {r.Delay} samples did not land in time"
                : $"{r.Cause} {e.Describe(48000)}";
            return head + body;
        }

        private void WriteTrace(string line)
        {
            Trace.WriteLine(line);
            TraceObserverForTest?.Invoke(line);
        }

        private void TraceEvents(PadLine line, LagCause cause)
        {
            if (line.Shifter.TryTakeCompleted(out var e)) TraceDrain(cause, e, fellBack: e.FellBack, onOff: 0, delay: line.Delay);
        }

        private void PadRunningPhaseOne(float[] audio, PerChannelDenoiserBank running)
        {
            Volatile.Write(ref _draining, 0);
            int own = running.LatencySamples;
            Heard(SeamSource.Bank, latency: own);
            if (_runPad == null) return;
            if (_retimePending)
            {
                int oldPad = Effective(_held, own) - own, newPad = Effective(_retimeTarget, own) - own;
                if (_runPad.Filled >= newPad)
                {
                    if (_retimeAudio.Length != audio.Length) _retimeAudio = new float[audio.Length];  // phase 1's, sized once like the scratch above
                    var next = _retimeAudio.AsSpan(0, audio.Length);
                    MarkSeams(_runPad, own);
                    _runPad.ProcessTwo(audio, oldPad, next, newPad);
                    Heard(SeamSource.Line, _runPad);
                    AlignedSwitch.Correlation(audio, next, _channels, _retimeCorr);
                    bool faded = CrossFadeOn;
                    if (faded) AlignedSwitch.Fade(audio, next, _channels, _retimeCorr);
                    else next.CopyTo(audio);
                    var note = new RetimeNote(Effective(_held, own), Effective(_retimeTarget, own),
                        _channels > 0 ? _retimeCorr[0] : 0, _channels > 1 ? _retimeCorr[1] : 0, faded);
                    LastRetime = note;
                    Volatile.Write(ref _held, _retimeTarget);
                    _heldBasis = _retimeBasis;
                    _retimePending = false;
                    TraceRetime(note);
                    _runLineActive = _held >= 0;
                    return;
                }
                MarkSeams(_runPad, own);
                _runPad.Process(audio, oldPad);
                Heard(SeamSource.Line, _runPad);
                _runLineActive = true;
                return;
            }
            if (_held >= 0) { MarkSeams(_runPad, own); _runPad.Process(audio, _held - own); Heard(SeamSource.Line, _runPad); }
            _runLineActive = _held >= 0;
        }


        /// <summary>The Mute switch's first part: the outgoing engine fades out across the switch buffer.</summary>
        private void FadeOutForMute(Span<float> audio)
        {
            int frames = audio.Length / _channels;
            for (int f = 0; f < frames; f++)
            {
                float g = CrossFadeCurve.Out((f + 1f) / frames);
                for (int c = 0; c < _channels; c++) audio[f * _channels + c] *= g;
            }
        }

        /// <summary>The Mute switch's gap, then the new engine fading in. Nothing at all when no mute is running.</summary>
        private void ApplyMute(Span<float> audio)
        {
            if (_muteLeft <= 0 && _rampLeft <= 0) return;
            int frames = audio.Length / _channels;
            for (int f = 0; f < frames; f++)
            {
                float g;
                if (_muteLeft > 0) { g = 0f; _muteLeft--; }
                else if (_rampLeft > 0) { g = CrossFadeCurve.In((MuteRampSamples - _rampLeft + 1f) / MuteRampSamples); _rampLeft--; }
                else break;
                for (int c = 0; c < _channels; c++) audio[f * _channels + c] *= g;
            }
        }

        internal static void CrossFade(Span<float> oldAudio, ReadOnlySpan<float> newAudio, int channels)
        {
            int frames = oldAudio.Length / channels;
            for (int f = 0; f < frames; f++)
            {
                float gain = (f + 1f) / frames;
                for (int ch = 0; ch < channels; ch++)
                { int i = f * channels + ch; oldAudio[i] = oldAudio[i] * (1 - gain) + newAudio[i] * gain; }
            }
        }
        // -- Results and retirements, off the audio thread (Track RT, #1232) --
        //
        // Both used to be a ThreadPool.QueueUserWorkItem with a capturing lambda,
        // from inside a buffer's processing on either direction's audio thread:
        // a closure and a delegate allocated, and pool work queued, at every
        // engine switch, warm-up and retirement. Now a result is a record copied
        // into a ring and a retired bank is pushed on an intrusive stack; the
        // off-audio writer disposes the banks and then raises the results, in
        // the order they were published (the pool could reorder them).

        private struct PublishRecord
        {
            public Choice Choice;
            public bool Processing, SlotStopped, HasNote;
            public string? Failure, StandIn;
            public SwitchNote Note;
        }

        /// <summary>Results not yet raised. One per switch, start or failure; 64 is far beyond what can happen between two writer periods.</summary>
        internal const int PublishCapacity = 64;
        private readonly RecordRing<PublishRecord> _publishes = new(PublishCapacity);
        private PerChannelDenoiserBank? _retired;

        /// <summary>Audio side: a result to raise. A copy into a ring: no allocation, no lock, nothing queued.</summary>
        private void Publish(Choice choice, bool processing, string? failure = null, bool slotStopped = false, SwitchNote? note = null)
        {
            var r = new PublishRecord
            {
                Choice = choice, Processing = processing, Failure = failure, SlotStopped = slotStopped,
                HasNote = note.HasValue, Note = note.GetValueOrDefault(),
                StandIn = processing ? StandInOf(Volatile.Read(ref _runningBuild), choice) : null,
            };
            _publishes.TryRecord(in r);
        }

        /// <summary>
        /// Audio side: a bank this slot no longer runs, for the off-audio writer
        /// to dispose. Pushed on an intrusive stack (no allocation, never full,
        /// never lost); a bank retired twice is pushed once.
        /// </summary>
        private void Retire(PerChannelDenoiserBank bank)
        {
            if (!bank.ClaimRetirement()) return;
            var head = Volatile.Read(ref _retired);
            while (true)
            {
                bank.RetiredNext = head;
                var was = Interlocked.CompareExchange(ref _retired, bank, head);
                if (ReferenceEquals(was, head)) break;
                head = was;
            }
        }

        /// <summary>Off the audio thread: dispose every bank retired so far, oldest first.</summary>
        private void DisposeRetired()
        {
            var list = Interlocked.Exchange(ref _retired, null);
            PerChannelDenoiserBank? oldestFirst = null;
            while (list != null) { var next = list.RetiredNext; list.RetiredNext = oldestFirst; oldestFirst = list; list = next; }
            while (oldestFirst != null)
            {
                var next = oldestFirst.RetiredNext;
                oldestFirst.RetiredNext = null;
                oldestFirst.Dispose();
                oldestFirst = next;
            }
        }

        /// <summary>Off the audio thread: raise every recorded result, in order, with the checks the pool's lambda made.</summary>
        private void RaisePublished()
        {
            _publishes.TakePending();
            long lost = _publishes.TakeLost();
            if (lost > 0) Trace.WriteLine($"PcDenoiseSlot: {Family}: {lost} engine result(s) lost: the ring filled before they were raised");
            for (int left = _publishes.Count; left > 0 && _publishes.TryTake(out var r); left--)
            {
                var choice = r.Choice;
                // The switch's record, written here off the audio thread (#873).
                if (r.HasNote)
                {
                    var n = r.Note;
                    Trace.WriteLine($"PcDenoiseSlot: {Family} switched to {(r.StandIn == null ? choice.Id : r.StandIn + ", standing in for " + choice.Id)}: " +
                        (n.Withheld ? $"({EngineTimings.Note})" // whether two delays could be lined up follows from them
                            : (n.Mute ? "muted switch" : n.Aligned ? "aligned fade" : "unaligned switch") +
                              $", correlation {n.R0:0.000} and {n.R1:0.000}, held at {n.Held} samples"));
                }
                EventHandler<DenoiseSelectionResult>? handler;
                lock (_control)
                {
                    if (_closed != 0 || !ReferenceEquals(choice, _choice)) continue;
                    handler = SelectionResult;
                }
                // A listener may marshal to the UI, which may be disconnecting.
                // Never hold the admission lock while invoking external code.
                handler?.Invoke(this, new(choice.Direction, Family, choice.Id, r.Processing, r.Failure) { SlotStopped = r.SlotStopped, StandIn = r.StandIn, Choice = choice });
            }
        }

        /// <summary>
        /// The slot's event work: the scratch it asked for, the build it asked
        /// for, its retired banks (disposed first), then its results.
        /// </summary>
        private sealed class SlotEvents : OffAudioWork
        {
            private readonly PcDenoiseSlot _slot;
            public SlotEvents(PcDenoiseSlot slot) => _slot = slot;
            public override bool Pending => base.Pending || _slot._publishes.Pending
                || Volatile.Read(ref _slot._retired) != null || _slot._scratchMaker.Requested
                || Volatile.Read(ref _slot._buildFromAudio) != null || Volatile.Read(ref _slot._standInFromAudio) != null;
            protected override void DrainCore()
            {
                _slot._scratchMaker.MakeIfRequested();
                var build = Interlocked.Exchange(ref _slot._buildFromAudio, null);
                if (build?.Entry != null && Volatile.Read(ref _slot._closed) == 0) _slot.QueueBuild(build, build.Entry);
                var standIn = Interlocked.Exchange(ref _slot._standInFromAudio, null);
                if (standIn?.Entry != null && Volatile.Read(ref _slot._closed) == 0) _slot.QueueBuild(standIn, standIn.Entry);
                _slot.TellCost();
                _slot.DisposeRetired();
                _slot.RaisePublished();
            }
        }

        // Admission closes before the pipeline waits for its process mark.
        // The interlocked mailbox gives its taker exclusive ownership. Only
        // DisposeOwned requires the mark; a timeout deliberately keeps the
        // running/warming banks alive instead of freeing them inside a frame.
        internal void CloseAdmission()
        {
            lock (_control)
            {
                _closed = 1;
                Interlocked.Exchange(ref _ready, null)?.Bank.Dispose();
            }
            TellCost();
        }
        internal void DisposeOwned()
        {
            DrainTraces();
            // Banks already retired are disposed here, and the slot's work is no
            // longer drained (Track RT). A result still waiting is not raised: the
            // slot is closed, which the raise checks.
            DisposeRetired();
            _scheduler.Unregister(_traceWork);
            _eventScheduler.Unregister(_events);
            // The id stays, as it always did; only the bank goes, so the delay reads 0.
            var run = Volatile.Read(ref _runningBuild);
            if (run?.Bank != null) { run.Bank.Dispose(); Volatile.Write(ref _runningBuild, run with { Bank = null }); }
            _warming?.Bank.Dispose(); _warming = null;
        }

        internal DenoiseEngineSettings[] ExportSettings() => _settings.Select(pair => new DenoiseEngineSettings {
            EngineId = pair.Key, Direction = Direction, Strength = pair.Value.Strength,
            Values = pair.Value.Values.Select(v => new DenoiseNamedValue { Name = v.Key, Number = v.Value.Number, Choice = v.Value.Choice }).ToList()
        }).ToArray();
        /// <summary>
        /// Put back stored settings (a preset, Escape) and choose
        /// <paramref name="id"/>, building at most once (Sprint 49 Track E
        /// repair round 1, B3). Another engine builds from the restored values,
        /// as any choice does. The engine already chosen rebuilds, under the
        /// warm-up cross-fade, when a setting only a new instance can take
        /// (<see cref="EngineSettingDescriptor.NeedsRebuild"/>: NNR's model,
        /// NR4's estimator, a new delay) now differs from what was stored
        /// before, as <see cref="TrySetSetting"/> does for one setting; without
        /// that, the stored value and the engine you hear disagree, because
        /// <see cref="ApplyParameters"/> deliberately never pushes a rebuild
        /// setting into a running instance. Returns true when the chosen engine
        /// changed.
        /// </summary>
        internal bool RestoreAndSelect(IEnumerable<DenoiseEngineSettings> records, string id)
        {
            string chosen = ChosenEngineId;
            var before = RebuildValues(chosen);
            RestoreSettings(records);
            if (id.Length > 0 && id != chosen)
            {
                Select(id, out _);
                return true;
            }
            if (chosen.Length == 0 || before.SequenceEqual(RebuildValues(chosen))) return false;
            // A rebuild unless the running instance was built with exactly
            // these values already (Escape put back what is playing): then the
            // new choice only retires a warming build of the value undone.
            Select(chosen, out _, force: !RunningIsCurrent(chosen));
            return false;
        }

        /// <summary>
        /// Replace EVERY stored engine setting with exactly <paramref name="records"/>
        /// (an engine or a value not in them goes back to its default) and choose
        /// <paramref name="id"/>; returns false, choosing nothing, when the slot
        /// refuses it. For a whole transmit setup (Sprint 49 Track H, repair round
        /// 1, R2): a setup stores only what was touched, so overlaying it on the
        /// slot, as <see cref="RestoreAndSelect"/> does for a receive preset, let
        /// the previous setup's engine and values leak into the new one (Codex's
        /// check, 2026-11-18). The chosen engine rebuilds when a rebuild setting
        /// now differs from what it was built with, as there.
        /// </summary>
        internal bool ReplaceSettingsAndSelect(IEnumerable<DenoiseEngineSettings> records, string id)
        {
            string chosen = ChosenEngineId;
            var before = RebuildValues(chosen);
            _settings.Clear();
            RestoreSettings(records);
            // Transmit: the whole replacement waits for an unkeyed buffer (repair round 3).
            PublishWhole();
            if (id != chosen) return Select(id, out _);
            if (!before.SequenceEqual(RebuildValues(chosen))) Select(chosen, out _, force: !RunningIsCurrent(chosen));
            return true;
        }

        private List<string> RebuildValues(string id) => SettingsFor(id).Where(d => d.NeedsRebuild)
            .Select(d => { var v = GetSetting(id, d.Name); return d.Name + "=" + (v.Choice ?? v.Number.ToString("R", System.Globalization.CultureInfo.InvariantCulture)); })
            .ToList();

        internal void RestoreSettings(IEnumerable<DenoiseEngineSettings> records)
        {
            foreach (var record in records)
            {
                var row = _catalog.Find(record.EngineId);
                if (record.Direction != Direction || row?.Family != Family || !row.Serves(Direction)) continue;
                // A stored value this build's descriptor does not accept as it
                // stands snaps to the nearest one it does (DeepFilterNet3's old
                // step-1 limits land on the nearest stop), so nothing an operator
                // stored is silently reset to a default. A name this build does
                // not know is kept as it was, for a newer build to read back.
                var descriptors = row.Settings;
                _settings[record.EngineId] = MakeParameters(record.EngineId,
                    float.IsFinite(record.Strength) ? Math.Clamp(record.Strength, 0, 1) : ParametersFor(record.EngineId).Strength,
                    record.Values.GroupBy(v => v.Name).ToDictionary(v => v.Key, v =>
                    {
                        var stored = new EngineSettingValue(v.Last().Number, v.Last().Choice);
                        var d = descriptors.FirstOrDefault(x => x.Name == v.Key);
                        return d == null ? stored : d.Snap(stored);
                    }));
            }
        }
    }
}
