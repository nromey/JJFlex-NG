using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using JJTrace;
using Radios;

namespace JJFlexWpf
{
    /// <summary>How long NVIDIA's runtime may take before the engine gives up on it. The app always uses <see cref="Default"/>; tests shorten them.</summary>
    /// <param name="Building">Loading the runtime and its model onto the card, and everything done before the first live frame.</param>
    /// <param name="OneCall">One frame or one change of strength; also how long an offline caller waits for one answer.</param>
    internal sealed record NvidiaLimits(TimeSpan Building, TimeSpan OneCall)
    {
        public static readonly NvidiaLimits Default = new(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(2));
    }

    /// <summary>
    /// NVIDIA noise reduction (#768): the denoiser of NVIDIA's free Audio Effects
    /// runtime, which the operator installs, on an NVIDIA RTX graphics card. One
    /// instance is one mono channel; the bank makes two for stereo.
    /// </summary>
    /// <remarks>
    /// <para><b>The audio thread never calls the runtime, waits, allocates, traces
    /// or takes a lock.</b> Every call into the runtime, from loading to
    /// destroying, is made by this instance's one worker thread.
    /// <see cref="ProcessFrame"/> leaves frame n for the worker, wakes it, and
    /// takes the answer to frame n minus k if it is there. If it is not, the
    /// frame is late, and the bank plays that frame unprocessed at the same
    /// delay. An answer is only ever taken for the frame it belongs to, so one
    /// that comes too late is thrown away.</para>
    /// <para><b>One set of buffers, one writer at a time.</b> Frame n lives in place
    /// n modulo <see cref="Places"/>. The audio thread writes a place only when
    /// the worker has finished with the frame that was there before, and says so
    /// by publishing n; the worker says so by publishing the answer. k is far
    /// below the number of places, so the answer being read is never the one
    /// being written.</para>
    /// <para><b>A hole in the frames</b> (one that found no place, or one lost to a
    /// graphics fault): what the model gives next still holds sound from before it.
    /// Until frames from after the hole have pushed that out its answers are not
    /// used: those frames are late, so the bank plays them unprocessed at the same
    /// delay.</para>
    /// <para><b>What the model has heard decides what it does next.</b> After clean
    /// speech, and after digital silence, it takes what a radio or a microphone gives
    /// for noise, and cuts the voice too. So the effect that goes live
    /// is never the one the delay was measured on, and what is run through it at first,
    /// and to push old sound out of it, is noise (<see cref="Prime"/>). None of that noise is
    /// heard: while a trace of it could be left, the answers are the signal itself, at the
    /// same delay, and over the frame after that the one fades into the other. The noise does
    /// not undo what the model learned from a long stretch of speech. The runtime's own reset is never called (<see cref="NvidiaAfxApi"/> says why).</para>
    /// <para><b>The delay</b> is k frames plus the model's own, which NVIDIA does
    /// not give and which this computer measures while the engine is built
    /// (<see cref="EngineDelayFinder"/>). It is fixed for the instance's life.</para>
    /// <para><b>A failure is final for the instance</b> (<see cref="GaveUp"/>): the
    /// reason goes to <see cref="NvidiaRuntime.NoteFailure"/>, where every surface
    /// reads it, and only a new instance can run again. The one exception is a
    /// graphics fault, after which the effect is built once more.</para>
    /// </remarks>
    internal sealed class NvidiaNoiseEngine : IDenoiseEngine
    {
        public const string StrengthSetting = "strength";

        /// <summary>k on receive: one 10 ms frame. The live audio arrives one frame at a time, so this gives the card a whole frame's time to answer.</summary>
        public const int ReceiveFramesBehind = 1;

        /// <summary>
        /// k on transmit: two 10 ms frames. At 50 callbacks a second the microphone
        /// arrives two frames at a time, so with one the second of each two would
        /// ask for an answer to a frame left a moment before. Not enough for ten at a
        /// time, which would need a tenth of a second of delay (ruled out 2026-11-18):
        /// there the engine asks for the faster microphone instead (<see cref="UnsharedFrameCostNanos"/>).
        /// </summary>
        public const int TransmitFramesBehind = 2;

        /// <summary>k in a direction.</summary>
        public static int FramesBehindIn(DenoiseDirection direction) => direction == DenoiseDirection.Transmit ? TransmitFramesBehind : ReceiveFramesBehind;

        private const int Rate = 48000, Frame = 480;

        /// <summary>Frames that can be waiting for the worker, 640 ms of them. With all of them waiting a new frame is dropped, and is late.</summary>
        internal const int Places = 64;

        /// <summary>After a graphics fault the effect is built once more; a second fault within this many frames (10 seconds) is a failure.</summary>
        internal const int FramesBetweenFaults = 1000;

        /// <summary>
        /// How much further back than its own delay the model still holds a sound that
        /// matters, in frames: what it gives this long after a hole is free of it.
        /// </summary>
        internal const int FramesRemembered = 2;

        /// <summary>
        /// Frames of noise a new effect is woken with, and one that must lose its old
        /// sound is given: 0.3 seconds. They are also the first after a load, which take longer than any later one, and
        /// which no live frame should have to wait for.
        /// </summary>
        internal const int FramesOfNoise = 30;

        /// <summary>
        /// How loud that noise is: this much either side of nothing, about 30 dB under full
        /// scale. Found on the card (2026-12-28): 30 dB quieter, the start of some recordings
        /// was still cut.
        /// </summary>
        internal const float NoiseLevel = 0.0548f;

        /// <summary>
        /// The one setting: how much of the noise is taken out. 0 leaves the audio
        /// as it is, 1 takes out the most.
        /// </summary>
        public static readonly IReadOnlyList<EngineSettingDescriptor> SettingDescriptors = new[]
        {
            new EngineSettingDescriptor(StrengthSetting, "audio.denoise.nvidia_afx.strength", EngineSettingKind.Number,
                new EngineSettingValue(0.8), 0, 1, 0.05),
        };

        /// <summary>What an instance is built with beyond its starting strength.</summary>
        internal sealed record Options
        {
            /// <summary>k: how many frames behind its input an answer is expected.</summary>
            public int FramesBehind { get; init; } = ReceiveFramesBehind;

            /// <summary>
            /// Offline callers only (a render, the speed test), which run faster
            /// than real time: a frame waits, no longer than
            /// <see cref="NvidiaLimits.OneCall"/>, for its answer, so none is late
            /// and the delay is exactly the live one.
            /// </summary>
            public bool WaitForAnswers { get; init; }

            public NvidiaLimits Limits { get; init; } = NvidiaLimits.Default;

            /// <summary>Speech to measure the delay with: at least <see cref="EngineDelayFinder.SamplesNeeded"/> samples, or null when there is none.</summary>
            public Func<float[]?> Speech { get; init; } = ReferenceSpeech;

            /// <summary>Where a call that never returns is noticed from.</summary>
            public IOffAudioScheduler? Events { get; init; }
        }

        private readonly NvidiaRuntime _runtime;
        private readonly Options _options;
        private readonly int _behind;

        // ── The frames ──
        private readonly float[][] _in = new float[Places][], _out = new float[Places][];
        private readonly long[] _inSeq = new long[Places], _outSeq = new long[Places];
        private long _next;              // the audio thread's: the next frame's number
        private long _discardBelow;      // the audio thread's: answers below this belong to before a Reset
        private long _published = -1;    // audio to worker: the newest frame left
        private long _finished = -1;     // worker to audio: the newest frame it is done with
        private long _resetFrom;         // audio to worker: forget before the first frame at or above this
        private readonly AutoResetEvent _wake = new(false);
        private readonly AutoResetEvent? _answered;

        // ── The state ──
        private const int Building = 0, Ready = 1, TooLate = 2;
        private int _state;
        private int _available, _disposed;
        private Ending? _ending;         // null until it has given up; the first one stays
        private int _latency;
        private long _strengthBits = BitConverter.DoubleToInt64Bits(SettingDescriptors[0].Default.Number);
        private readonly ManualResetEventSlim _built = new(false);

        /// <summary>Why an instance will never run again: that and the reason are published in one step, so nobody sees one without the other.</summary>
        private sealed record Ending(Unavailability Reason, string Detail);

        // ── The worker's own ──
        private NvidiaAfxApi? _api;
        private IntPtr _effect;
        private string _model = "";
        private long _appliedStrengthBits;
        private long _resetDone;
        private bool _hole;              // a frame before the next one never reached the model
        private long _dryUntil;          // answers below this may hold sound from before a hole, and are not given
        private long _cost;              // read once it is ready: one frame, 99th percentile, in nanoseconds, as measured while it was built
        private int _refill;             // frames the model takes to be filled again: its own delay, rounded up
        private long _plainUntil;        // answers below this could hold a trace of the noise it was woken with: the signal itself is given
        private float[] _plain = Array.Empty<float>(); // the signal of the model's own delay ago, a ring
        private int _plainAt;
        private readonly float[] _plainOut = new float[Frame];
        private uint _noise = 768;       // the state of the noise: the same every time
        private int _framesSinceFault = FramesBetweenFaults;
        // Pinned: the runtime is given their addresses. The worker's own thread keeps
        // this instance, and so them, alive for as long as a call is inside it.
        private readonly float[] _runIn = GC.AllocateArray<float>(Frame, pinned: true);
        private readonly float[] _runOut = GC.AllocateArray<float>(Frame, pinned: true);
        private readonly IntPtr[] _runInList = GC.AllocateArray<IntPtr>(1, pinned: true);
        private readonly IntPtr[] _runOutList = GC.AllocateArray<IntPtr>(1, pinned: true);

        // ── The watch on a call that never returns ──
        private long _callDue;           // when the call the worker is in should have returned; 0 when in none
        private readonly CallWatch? _watch;
        private readonly IOffAudioScheduler _events;

        /// <summary>
        /// Build one, on the calling thread, which is a slot's build worker and
        /// never the UI's or an audio one. It returns once the engine can take
        /// live frames, or with <see cref="IsAvailable"/> false and the reason, and
        /// always within <see cref="NvidiaLimits.Building"/>, whatever the runtime does.
        /// </summary>
        public NvidiaNoiseEngine(NvidiaRuntime runtime, IReadOnlyDictionary<string, EngineSettingValue>? starting = null, Options? options = null)
        {
            _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            _options = options ?? new Options();
            _behind = Math.Clamp(_options.FramesBehind, 1, Places / 2);
            _events = _options.Events ?? OffAudioDrainer.Events;
            for (int i = 0; i < Places; i++) { _in[i] = new float[Frame]; _out[i] = new float[Frame]; _inSeq[i] = _outSeq[i] = -1; }
            _runInList[0] = Marshal.UnsafeAddrOfPinnedArrayElement(_runIn, 0);
            _runOutList[0] = Marshal.UnsafeAddrOfPinnedArrayElement(_runOut, 0);
            if (_options.WaitForAnswers) _answered = new AutoResetEvent(false);
            if (starting != null && starting.TryGetValue(StrengthSetting, out var strength)) TrySetSetting(StrengthSetting, strength);

            // Looked at now, not remembered: the operator may have installed the
            // runtime a moment ago. What an engine that tried has found stays the
            // answer until the operator asks again (NvidiaRuntime.LookBecauseChosen).
            var began = Stopwatch.StartNew();
            var found = _runtime.Look("the engine is being built", _options.Limits.Building);
            if (found.Reason != Unavailability.None) { Refuse(found.Reason, found.Detail); return; }
            if (found.LibraryPath is not { } library || found.ModelPath is not { } model)
            {
                Refuse(Unavailability.InitFailed, found.Detail);
                return;
            }
            _model = model;
            _watch = new CallWatch(this);
            _events.Register(_watch);
            var worker = new Thread(() => Work(library))
            {
                IsBackground = true,
                Name = "NVIDIA noise reduction",
                Priority = _options.WaitForAnswers ? ThreadPriority.Normal : ThreadPriority.AboveNormal,
            };
            worker.Start();
            var left = _options.Limits.Building - began.Elapsed;
            if (_built.Wait(left > TimeSpan.Zero ? left : TimeSpan.Zero)) return;
            if (Interlocked.CompareExchange(ref _state, TooLate, Building) == Building)
            {
                // The worker may have been first, with a truer reason; that one stays.
                GiveUp(Unavailability.InitFailed, "it was not ready within " + Seconds(_options.Limits.Building));
            }
            // Else the worker decided it in the same moment, and everything read from here is in place.
        }

        // ------------------------------------------------------------------
        // IDenoiseEngine
        // ------------------------------------------------------------------

        public string Id => NvidiaRuntime.EngineId;
        public int SampleRate => Rate;
        public int FrameLength => Frame;
        public bool IsAvailable => Volatile.Read(ref _available) != 0 && Volatile.Read(ref _state) == Ready && !GaveUp;
        public Unavailability Unavailability => IsAvailable ? Unavailability.None : Volatile.Read(ref _ending)?.Reason ?? Unavailability.InitFailed;
        public string UnavailabilityDetail => IsAvailable ? "" : Volatile.Read(ref _ending)?.Detail ?? "";
        public bool GaveUp => Volatile.Read(ref _ending) != null;
        public IReadOnlyList<EngineSettingDescriptor> Settings => SettingDescriptors;

        /// <summary>k frames, plus the model's own delay as this computer measured it; 0 for an instance that never ran.</summary>
        public int LatencySamples => Volatile.Read(ref _latency);

        /// <summary>The frames that hold sound from before a hole (<see cref="_dryUntil"/>), so far as they reach beyond the delay itself.</summary>
        public int RememberedSamples => Volatile.Read(ref _latency) is int latency and > 0
            ? (_behind + _refill + FramesRemembered) * Frame - latency : 0;

        /// <summary>What one frame costs on this computer, 99th percentile, as measured while it was built. Shown to nobody and written nowhere: see <see cref="EngineTimings"/>.</summary>
        public long? UnsharedFrameCostNanos => Volatile.Read(ref _state) == Ready ? _cost : null;

        /// <summary>Tests only: the worker is done with every frame left for it.</summary>
        internal bool CaughtUpForTest => Volatile.Read(ref _finished) >= Volatile.Read(ref _published);

        public EngineSettingValue GetSetting(string name) => name == StrengthSetting
            ? new EngineSettingValue(BitConverter.Int64BitsToDouble(Volatile.Read(ref _strengthBits)))
            : throw new ArgumentException("Unknown setting", nameof(name));

        /// <summary>On the audio thread: remembers the strength, which the worker gives the runtime before its next frame.</summary>
        public bool TrySetSetting(string name, EngineSettingValue value)
        {
            if (!string.Equals(name, StrengthSetting, StringComparison.Ordinal) || !SettingDescriptors[0].Accepts(value)) return false;
            Volatile.Write(ref _strengthBits, BitConverter.DoubleToInt64Bits(value.Number));
            return true;
        }

        public bool ProcessFrame(ReadOnlySpan<float> input, Span<float> output)
        {
            if (!IsAvailable) return false;
            long n = _next++;
            int place = (int)(n % Places);
            // The frame last left there, which is not always n - Places: one that
            // found its place taken was never left at all.
            long before = _inSeq[place];
            if (Volatile.Read(ref _finished) >= before || (_answered != null && WaitUntil(before, finished: true)))
            {
                input.CopyTo(_in[place]);
                _inSeq[place] = n;
                Volatile.Write(ref _published, n);
                _wake.Set();
            }
            long want = n - _behind;
            if (want < _discardBelow)
            {
                // Just reset: as with a new engine, what comes first is the silence before the audio.
                output.Clear();
                return true;
            }
            int from = (int)(want % Places);
            if (Volatile.Read(ref _outSeq[from]) != want && !(_answered != null && WaitUntil(want, finished: false))) return false;
            _out[from].CopyTo(output);
            return true;
        }

        /// <summary>Offline only: wait, bounded, for the worker to finish with a frame, or to answer it.</summary>
        private bool WaitUntil(long seq, bool finished)
        {
            long due = Stopwatch.GetTimestamp() + Ticks(_options.Limits.OneCall);
            while (true)
            {
                if (Volatile.Read(ref _finished) >= seq) return finished || Volatile.Read(ref _outSeq[(int)(seq % Places)]) == seq;
                long left = due - Stopwatch.GetTimestamp();
                if (left <= 0 || Volatile.Read(ref _available) == 0) return false;
                _answered!.WaitOne((int)Math.Max(1, left * 1000 / Stopwatch.Frequency));
            }
        }

        /// <summary>
        /// No sound given before this is heard after it. That is all it promises: what the
        /// model learned from a long stretch of speech can stay, so it is not as if newly
        /// built. The worker runs noise through the effect before the next frame, which may
        /// make a frame or more late; answers to frames before it are thrown away, and the
        /// delay stays what it was. Called by whoever owns the frames, never beside
        /// <see cref="ProcessFrame"/>.
        /// </summary>
        public void Reset()
        {
            _discardBelow = _next;
            Volatile.Write(ref _resetFrom, _next);
        }

        /// <summary>
        /// Ask the worker to end; it destroys the effect, once, as its last act,
        /// also when it is still loading. Never waits. If the worker is inside a
        /// call that never returns, it and its effect are left alone.
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            Volatile.Write(ref _available, 0);
            _wake.Set();
        }

        // ------------------------------------------------------------------
        // Failure
        // ------------------------------------------------------------------

        /// <summary>Not on this computer, or not now: nothing was tried, so there is nothing to remember.</summary>
        private bool Refuse(Unavailability reason, string detail) =>
            Interlocked.CompareExchange(ref _ending, new Ending(reason, detail), null) == null;

        /// <summary>
        /// It tried and failed. Never the audio thread, but also the off-audio
        /// writer's, which every sound in the app shares: nothing here waits or
        /// looks at the computer. That it has given up, and why, is said first, in
        /// one step: whoever is handed the instance finds that it runs or that it has
        /// given up, whatever the rest takes. Then <see cref="NvidiaRuntime.NoteFailure"/>
        /// puts the reason where every surface reads it, and the look that may find a
        /// truer one is made elsewhere.
        /// </summary>
        private void GiveUp(Unavailability reason, string detail)
        {
            if (!Refuse(reason, detail)) return;
            Volatile.Write(ref _available, 0);
            _answered?.Set();
            if (Volatile.Read(ref _disposed) != 0) return; // nobody is listening to it any more
            _runtime.NoteFailure(reason, detail);
            Trace.WriteLine("NvidiaNoiseEngine: gave up: " + reason + " (" + detail + ")");
        }

        /// <summary>
        /// The bounded time on a call into the runtime. The off-audio writer asks,
        /// on its own period, whether the worker is overdue; nothing is asked of
        /// the audio thread, and a call that hangs with no audio arriving is
        /// noticed all the same.
        /// </summary>
        private sealed class CallWatch : OffAudioWork
        {
            private readonly NvidiaNoiseEngine _engine;
            public CallWatch(NvidiaNoiseEngine engine) => _engine = engine;
            public override bool Pending => base.Pending || _engine.Overdue;
            protected override void DrainCore() => _engine.NoticeOverdue();
        }

        private bool Overdue => Volatile.Read(ref _callDue) is long due && due != 0 && Stopwatch.GetTimestamp() > due;

        private void NoticeOverdue()
        {
            if (!Overdue) return;
            // While it is being built the constructor's own wait is the bound; it says why.
            if (Volatile.Read(ref _disposed) == 0 && Volatile.Read(ref _state) == Building) return;
            GiveUp(Unavailability.InitFailed, "a call into the runtime did not return in time");
            Trace.WriteLine("NvidiaNoiseEngine: a call into the runtime has not returned; its worker and its effect are left alone");
            _events.Unregister(_watch!);
        }

        // ------------------------------------------------------------------
        // The worker: the only thread that calls the runtime
        // ------------------------------------------------------------------

        private void Work(string library)
        {
            try
            {
                if (Build(library, out var reason, out string detail))
                {
                    Volatile.Write(ref _available, Volatile.Read(ref _disposed) == 0 ? 1 : 0);
                    if (Interlocked.CompareExchange(ref _state, Ready, Building) != Building) return; // the constructor stopped waiting
                    _built.Set();
                    _runtime.NoteRunning();
                    Serve();
                }
                else if (Volatile.Read(ref _state) == Building) GiveUp(reason, detail);
            }
            catch (Exception ex)
            {
                GiveUp(Unavailability.InitFailed, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                // Said first: destroying the effect is a call into the runtime, and
                // may never return. Only this thread waits for it.
                Interlocked.CompareExchange(ref _state, TooLate, Building);
                _built.Set();
                try { Destroy(); }
                catch (Exception ex) { Trace.WriteLine("NvidiaNoiseEngine: the effect could not be destroyed: " + ex.Message); }
                Volatile.Write(ref _callDue, 0);
                _events.Unregister(_watch!);
                _answered?.Set();
            }
        }

        private bool Stopping => Volatile.Read(ref _disposed) != 0 || GaveUp || Volatile.Read(ref _state) == TooLate;

        /// <summary>A call into the runtime begins: it is overdue after this long.</summary>
        private void Begin(TimeSpan limit) => Volatile.Write(ref _callDue, Stopwatch.GetTimestamp() + Ticks(limit));
        private void End() => Volatile.Write(ref _callDue, 0);

        /// <summary>
        /// Everything before the first live frame: load, measure the delay, and load again,
        /// because the effect that heard the speech it was measured with must not go live.
        /// The first k answers are there when live audio starts, and are the silence before it.
        /// </summary>
        private bool Build(string library, out Unavailability reason, out string detail)
        {
            reason = Unavailability.InitFailed;
            Begin(_options.Limits.Building);
            _api = _runtime.Environment.LoadRuntime(library);
            End();
            if (!CreateLoaded(1, out int status, out detail)) { reason = Why(status); return false; }
            if (!MeasureDelay(out int own, out detail)) return false;
            _refill = (own + Frame - 1) / Frame;
            _plain = new float[own];
            // No second effect beside one that may still be there. What became of that one
            // nobody knows, so it is not destroyed again either.
            if (Destroy() is int left and not NvidiaAfxApi.Success) { detail = "destroying the effect its delay was measured on returned status " + left; return false; }
            if (!CreateLoaded(BitConverter.Int64BitsToDouble(Volatile.Read(ref _strengthBits)), out status, out detail)) { reason = Why(status); return false; }
            if (!Prime(_behind, out detail)) return false;
            for (int i = 0; i < _behind; i++) _outSeq[i] = i; // the buffers are new, so silent
            _next = _behind;
            _published = _finished = _behind - 1;
            Volatile.Write(ref _latency, _behind * Frame + own);
            return true;
        }

        private static Unavailability Why(int status) => status switch
        {
            NvidiaAfxApi.CardNotSupported => Unavailability.GpuTooOld,
            NvidiaAfxApi.NoSupportedCard => Unavailability.NoSupportedGpu,
            _ => Unavailability.InitFailed,
        };

        /// <summary>The effect, made and loaded with the model, checked to be the one this engine is written for: one channel, 10 ms frames, 48 kHz.</summary>
        private bool CreateLoaded(double strength, out int status, out string detail)
        {
            var api = _api!;
            detail = "";
            if (Stopping) { status = -1; detail = "it was stopped while it was being built"; return false; }
            Begin(_options.Limits.Building);
            try
            {
                status = api.Create(NvidiaAfxApi.Denoiser, out var effect);
                if (status != NvidiaAfxApi.Success || effect == IntPtr.Zero) { detail = "creating the effect returned status " + status; return false; }
                _effect = effect;
                if (Bad(api.SetString(effect, NvidiaAfxApi.ModelPath, _model), "setting the model", ref status, ref detail)) return false;
                if (Bad(api.SetU32(effect, NvidiaAfxApi.UseDefaultGpu, 1), "letting it choose the card", ref status, ref detail)) return false;
                if (Bad(api.SetFloat(effect, NvidiaAfxApi.Intensity, (float)strength), "setting the strength", ref status, ref detail)) return false;
                if (Bad(api.Load(effect), "loading the model", ref status, ref detail)) return false;
                uint channels = 0, samples = 0, rate = 0;
                if (Bad(api.GetU32(effect, NvidiaAfxApi.Channels, out channels), "reading its channels", ref status, ref detail)
                    || Bad(api.GetU32(effect, NvidiaAfxApi.FrameLength, out samples), "reading its frame length", ref status, ref detail)
                    || Bad(api.GetU32(effect, NvidiaAfxApi.SampleRate, out rate), "reading its sample rate", ref status, ref detail)) return false;
                if (channels != 1 || samples != Frame || rate != Rate)
                {
                    detail = $"the model wants {channels} channel(s) of {samples} samples at {rate} Hz, not 1 of {Frame} at {Rate}";
                    return false;
                }
                _appliedStrengthBits = BitConverter.DoubleToInt64Bits(strength);
                return true;
            }
            finally { End(); }
        }

        private static bool Bad(int answer, string doing, ref int status, ref string detail)
        {
            status = answer;
            if (answer == NvidiaAfxApi.Success) return false;
            detail = doing + " returned status " + answer;
            return true;
        }

        /// <summary>Destroys the effect, if there is one, and gives the status. It is asked once for each effect, whatever the answer.</summary>
        private int Destroy()
        {
            if (_effect == IntPtr.Zero) return NvidiaAfxApi.Success;
            var effect = _effect;
            _effect = IntPtr.Zero;
            Begin(_options.Limits.OneCall);
            int status = _api!.Destroy(effect);
            End();
            if (status != NvidiaAfxApi.Success) Trace.WriteLine("NvidiaNoiseEngine: destroying the effect returned status " + status);
            return status;
        }

        /// <summary>One frame, from <see cref="_runIn"/> to <see cref="_runOut"/>.</summary>
        private int Run()
        {
            Begin(_options.Limits.OneCall);
            int status = _api!.Run(_effect, Marshal.UnsafeAddrOfPinnedArrayElement(_runInList, 0), Marshal.UnsafeAddrOfPinnedArrayElement(_runOutList, 0), Frame, 1);
            End();
            return status;
        }

        /// <summary>
        /// Noise through the effect: a new one is awake after it, and one that has run
        /// holds no sound it was given before. Never silence, and never speech.
        /// From frame <paramref name="next"/> on, for as long as a trace of the noise could
        /// be in what the model gives, the answers are the signal itself at the model's own delay.
        /// </summary>
        private bool Prime(long next, out string detail)
        {
            detail = "";
            int frames = Math.Max(FramesOfNoise, _refill + FramesRemembered);
            for (int f = 0; f < frames; f++)
            {
                if (Stopping) { detail = "it was stopped while noise was run through it"; return false; }
                for (int i = 0; i < Frame; i++)
                {
                    _noise = _noise * 1664525 + 1013904223;
                    _runIn[i] = ((int)_noise / 2147483648f) * NoiseLevel;
                }
                if (Run() is int bad and not NvidiaAfxApi.Success) { detail = "running noise returned status " + bad; return false; }
            }
            Array.Clear(_plain);
            _plainAt = 0;
            _plainUntil = next + _refill + FramesRemembered;
            return true;
        }

        /// <summary>The live frame in <see cref="_runIn"/>, kept for the model's own delay; <see cref="_plainOut"/> gets the signal of that long ago.</summary>
        private void Plain()
        {
            if (_plain.Length == 0) { _runIn.CopyTo(_plainOut, 0); return; }
            for (int i = 0; i < Frame; i++)
            {
                _plainOut[i] = _plain[_plainAt];
                _plain[_plainAt] = _runIn[i];
                if (++_plainAt == _plain.Length) _plainAt = 0;
            }
        }

        private bool ApplyStrength(out string detail)
        {
            detail = "";
            long wanted = Volatile.Read(ref _strengthBits);
            if (wanted == _appliedStrengthBits) return true;
            Begin(_options.Limits.OneCall);
            int status = _api!.SetFloat(_effect, NvidiaAfxApi.Intensity, (float)BitConverter.Int64BitsToDouble(wanted));
            End();
            if (status != NvidiaAfxApi.Success) { detail = "setting the strength returned status " + status; return false; }
            _appliedStrengthBits = wanted;
            return true;
        }

        /// <summary>
        /// The model's own delay: speech through the effect at full strength,
        /// lined up with what came out. No figure for it is written anywhere,
        /// here or in the trace: NVIDIA's licence keeps its timings off anything
        /// that is shared.
        /// </summary>
        private bool MeasureDelay(out int own, out string detail)
        {
            own = 0;
            detail = "";
            var speech = _options.Speech();
            if (speech == null || speech.Length < EngineDelayFinder.SamplesNeeded) { detail = "there is no speech to measure its delay with"; return false; }
            var cleaned = new float[speech.Length / Frame * Frame];
            var took = new long[cleaned.Length / Frame];
            for (int at = 0; at < cleaned.Length; at += Frame)
            {
                if (Stopping) { detail = "it was stopped while it was being built"; return false; }
                Array.Copy(speech, at, _runIn, 0, Frame);
                long from = Stopwatch.GetTimestamp();
                if (Run() is int bad and not NvidiaAfxApi.Success) { detail = "running speech to measure its delay returned status " + bad; return false; }
                took[at / Frame] = Stopwatch.GetTimestamp() - from;
                Array.Copy(_runOut, 0, cleaned, at, Frame);
            }
            if (EngineDelayFinder.Find(speech, cleaned) is not int found) { detail = "its delay could not be measured"; return false; }
            own = found;
            _cost = Cost99(took);
            return true;
        }

        /// <summary>The first frames after a load are not what a frame costs from then on.</summary>
        private const int FramesBeforeCosting = 10;

        /// <summary>The 99th percentile of what each frame took, in nanoseconds: the rule the noise helper's own benchmark goes by.</summary>
        private static long Cost99(long[] took)
        {
            var settled = took.Skip(FramesBeforeCosting).OrderBy(t => t).ToArray();
            if (settled.Length == 0) settled = took;
            return (long)(settled[(int)Math.Ceiling(settled.Length * 0.99) - 1] * (1e9 / Stopwatch.Frequency));
        }

        /// <summary>Live: every frame left, in order, until this instance is disposed or gives up.</summary>
        private void Serve()
        {
            long at = _finished + 1;
            while (!Stopping)
            {
                long published = Volatile.Read(ref _published);
                if (at > published) { _wake.WaitOne(); continue; }
                for (; at <= published && !Stopping; at++)
                {
                    int place = (int)(at % Places);
                    if (_inSeq[place] != at) _hole = true; // it was dropped: every place was waiting
                    else if (!Answer(at, place)) return;
                    Volatile.Write(ref _finished, at);
                    _answered?.Set();
                }
            }
        }

        /// <summary>One frame's answer. False: the engine has given up.</summary>
        private bool Answer(long seq, int place)
        {
            string detail;
            long reset = Volatile.Read(ref _resetFrom);
            if (reset != _resetDone && seq >= reset)
            {
                if (!Prime(seq, out detail)) { GiveUp(Unavailability.InitFailed, detail); return false; }
                _resetDone = reset;
            }
            if (_hole)
            {
                _dryUntil = seq + _refill + FramesRemembered;
                _hole = false;
            }
            if (!ApplyStrength(out detail)) { GiveUp(Unavailability.InitFailed, detail); return false; }
            _in[place].CopyTo(_runIn, 0);
            int status = Run();
            if (status == NvidiaAfxApi.GraphicsFault && _framesSinceFault >= FramesBetweenFaults)
            {
                if (!BuildAgain(seq + 1, out detail))
                {
                    // The fault came back at once. The card is lost if Windows still
                    // lists it; if Windows does not, the look that notes this says
                    // there is no card.
                    GiveUp(Unavailability.CardLost, "a frame returned status " + status + ", and building the effect again failed: " + detail);
                    return false;
                }
                Trace.WriteLine("NvidiaNoiseEngine: a frame returned status " + status + "; the effect was built again and runs");
                _framesSinceFault = 0;
                // This frame has no answer: it is late, and a hole. The answers after it
                // come when nothing of the noise is left either.
                _dryUntil = _plainUntil;
                return true;
            }
            if (status != NvidiaAfxApi.Success) { GiveUp(Unavailability.InitFailed, "a frame returned status " + status); return false; }
            if (_framesSinceFault < FramesBetweenFaults) _framesSinceFault++;
            if (seq <= _plainUntil)
            {
                // The plain signal, and in the frame after the last of those one fades into the other.
                Plain();
                if (seq < _plainUntil) _plainOut.CopyTo(_runOut, 0);
                else for (int i = 0; i < Frame; i++) _runOut[i] = _plainOut[i] + (_runOut[i] - _plainOut[i]) * ((i + 1) / (float)Frame);
            }
            if (seq < _dryUntil) return true;
            _runOut.CopyTo(_out[place], 0);
            Volatile.Write(ref _outSeq[place], seq);
            return true;
        }

        /// <summary>After a graphics fault: a new effect, the strength in force, and noise, which also shows that it runs.</summary>
        private bool BuildAgain(long next, out string detail)
        {
            Destroy();
            if (!CreateLoaded(BitConverter.Int64BitsToDouble(_appliedStrengthBits), out _, out detail)) return false;
            return Prime(next, out detail);
        }

        private static long Ticks(TimeSpan time) => (long)(time.TotalSeconds * Stopwatch.Frequency);
        private static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " seconds";

        // ------------------------------------------------------------------
        // The speech the delay is measured with
        // ------------------------------------------------------------------

        private static float[]? s_speech;

        /// <summary>
        /// A little over a second of the reference voice JJ Flexible ships, from
        /// where it speaks most in its first ten seconds, read once.
        /// </summary>
        internal static float[]? ReferenceSpeech()
        {
            if (Volatile.Read(ref s_speech) is { } known) return known;
            try
            {
                using var file = new NAudio.Wave.AudioFileReader(ReferenceVoice.FilePath);
                if (file.WaveFormat.SampleRate != Rate) { Trace.WriteLine("NvidiaNoiseEngine: the reference voice is not at 48 kHz"); return null; }
                int channels = file.WaveFormat.Channels;
                var read = new float[10 * Rate * channels];
                int got = 0, now;
                while (got < read.Length && (now = file.Read(read.AsSpan(got))) > 0) got += now;
                int frames = got / channels, need = EngineDelayFinder.SamplesNeeded, step = Rate / 10;
                if (frames < need) return null;
                double most = -1;
                int from = 0;
                for (int at = 0; at + need <= frames; at += step)
                {
                    double energy = 0;
                    for (int i = 0; i < need; i++) { float v = read[(at + i) * channels]; energy += v * v; }
                    if (energy > most) { most = energy; from = at; }
                }
                var speech = new float[need];
                for (int i = 0; i < need; i++) speech[i] = read[(from + i) * channels];
                Volatile.Write(ref s_speech, speech);
                return speech;
            }
            catch (Exception ex)
            {
                Trace.WriteLine("NvidiaNoiseEngine: the reference voice could not be read: " + ex.Message);
                return null;
            }
        }
    }
}
