using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace JJFlexWpf.Tests.Infrastructure;

/// <summary>
/// The functions of NVIDIA's runtime as a test wants them to behave (#768).
/// Nothing of NVIDIA's is here or is loaded. A frame comes out as it went in,
/// later by <see cref="Delay"/> samples and quieter by half the strength, so a
/// test can say to the sample what an answer must be.
/// </summary>
internal sealed class PretendNvidiaRuntime
{
    public sealed class Effect
    {
        public float Strength = 1;
        public string Model = "";
        public bool Loaded, Destroyed;
        public readonly Queue<float> Line = new(), Faint = new();
        /// <summary>What it was given, frame by frame, as far as <see cref="Remembered"/> frames.</summary>
        public readonly List<float[]> Fed = new();
        internal const int Remembered = 2000;
    }

    private readonly ConcurrentDictionary<IntPtr, Effect> _effects = new();
    private int _next = 0x1000;

    /// <summary>The model's own delay, in samples.</summary>
    public int Delay = 700;
    /// <summary>
    /// How much further back the model still remembers, in samples: a hundredth of
    /// the sound from then is in what comes out (<see cref="Faintness"/>), as the
    /// real one gives a trace of the sound before. 0 is no memory at all.
    /// </summary>
    public int Memory;
    public const float Faintness = 0.01f;
    public uint Channels = 1, FrameLength = 480, SampleRate = 48000;
    /// <summary>A bad status from <see cref="OnDestroy"/> means it failed: the effect is still there.</summary>
    public Func<int> OnCreate = () => 0, OnLoad = () => 0, OnDestroy = () => 0;
    /// <summary>Called for each frame with its number among all of them; its answer is the status.</summary>
    public Func<int, int> OnRun = _ => 0;
    /// <summary>Called inside each frame once its answer is made, before it is given back.</summary>
    public Action<float[]>? Rewrite;
    public int Created, Destroyed, DestroyedTwice, Loads, Runs, Silences, UnknownEffect;
    public readonly List<string> Calls = new();
    public readonly ConcurrentDictionary<int, byte> Threads = new();
    public IEnumerable<Effect> Effects => _effects.Values;
    /// <summary>In the order they were made.</summary>
    public Effect[] EffectsInOrder => _effects.OrderBy(e => e.Key.ToInt64()).Select(e => e.Value).ToArray();
    public int Alive => _effects.Values.Count(e => !e.Destroyed);

    private Effect Note(string call, IntPtr handle)
    {
        Threads[Environment.CurrentManagedThreadId] = 0;
        lock (Calls) Calls.Add(call);
        if (_effects.TryGetValue(handle, out var e) && !e.Destroyed) return e;
        Interlocked.Increment(ref UnknownEffect);
        return new Effect();
    }

    public NvidiaAfxApi Api => new()
    {
        Create = (string selector, out IntPtr effect) =>
        {
            Threads[Environment.CurrentManagedThreadId] = 0;
            lock (Calls) Calls.Add("create " + selector);
            effect = IntPtr.Zero;
            if (OnCreate() is int bad and not 0) return bad;
            effect = new IntPtr(Interlocked.Increment(ref _next));
            _effects[effect] = new Effect();
            Interlocked.Increment(ref Created);
            return 0;
        },
        SetString = (effect, name, value) => { var e = Note(name + "=" + value, effect); if (name == NvidiaAfxApi.ModelPath) e.Model = value; return 0; },
        SetU32 = (effect, name, value) => { Note(name + "=" + value, effect); return 0; },
        SetFloat = (effect, name, value) =>
        {
            Note(name + "=" + value.ToString(System.Globalization.CultureInfo.InvariantCulture), effect).Strength = value;
            return 0;
        },
        GetU32 = (IntPtr effect, string name, out uint value) =>
        {
            Note("get " + name, effect);
            value = name switch { NvidiaAfxApi.Channels => Channels, NvidiaAfxApi.FrameLength => FrameLength, NvidiaAfxApi.SampleRate => SampleRate, _ => 0 };
            return 0;
        },
        Load = effect =>
        {
            var e = Note("load", effect);
            Interlocked.Increment(ref Loads);
            int status = OnLoad();
            e.Loaded = status == 0;
            for (int i = 0; i < Delay; i++) e.Line.Enqueue(0);
            for (int i = 0; i < Delay + Memory; i++) e.Faint.Enqueue(0);
            return status;
        },
        Run = (effect, input, output, samples, channels) =>
        {
            Effect e;
            Threads[Environment.CurrentManagedThreadId] = 0;
            if (!_effects.TryGetValue(effect, out e!) || e.Destroyed || !e.Loaded) { Interlocked.Increment(ref UnknownEffect); return 1; }
            int status = OnRun(Interlocked.Increment(ref Runs));
            if (status != 0) return status;
            if (samples != 480 || channels != 1) return 9;
            var frame = new float[samples];
            Marshal.Copy(Marshal.ReadIntPtr(input), frame, 0, frame.Length);
            if (Array.TrueForAll(frame, v => v == 0)) Interlocked.Increment(ref Silences);
            lock (e.Fed) if (e.Fed.Count < Effect.Remembered) e.Fed.Add((float[])frame.Clone());
            for (int i = 0; i < frame.Length; i++)
            {
                e.Line.Enqueue(frame[i]);
                e.Faint.Enqueue(frame[i]);
                float now = e.Line.Dequeue(), old = e.Faint.Dequeue();
                frame[i] = (Memory == 0 ? now : now + Faintness * old) * (1 - e.Strength / 2);
            }
            Rewrite?.Invoke(frame);
            Marshal.Copy(frame, 0, Marshal.ReadIntPtr(output), frame.Length);
            return 0;
        },
        Destroy = effect =>
        {
            if (!_effects.TryGetValue(effect, out var e)) { Interlocked.Increment(ref UnknownEffect); return 1; }
            Threads[Environment.CurrentManagedThreadId] = 0;
            lock (Calls) Calls.Add("destroy");
            if (e.Destroyed) Interlocked.Increment(ref DestroyedTwice);
            if (OnDestroy() is int bad and not 0) return bad;
            e.Destroyed = true;
            Interlocked.Increment(ref Destroyed);
            return 0;
        },
    };

    /// <summary>A computer with everything there, and this runtime on it.</summary>
    public NvidiaRuntime Computer(out PretendNvidiaEnvironment environment)
    {
        environment = PretendNvidiaEnvironment.Ready();
        environment.Runtime = Api;
        return new NvidiaRuntime(environment);
    }

    /// <summary>Wait, bounded, for something another thread does.</summary>
    public static void Until(Func<bool> done, string what)
    {
        long due = Environment.TickCount64 + 20_000;
        while (!done())
        {
            if (Environment.TickCount64 > due) throw new TimeoutException("waited 20 s for " + what);
            Thread.Sleep(1);
        }
    }
}
