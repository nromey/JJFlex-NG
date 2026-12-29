using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using JJFlexWpf.Tests.Infrastructure;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Radios;
using Xunit;
using Xunit.Abstractions;

namespace JJFlexWpf.Tests;

/// <summary>
/// #768, step 4: NVIDIA noise reduction on a real card, over the runtime the
/// operator installed. Offline: no radio, no window, no sound. Runs only when
/// <see cref="Switch"/> names a private folder outside this repository; every
/// other run, and every ordinary test run, loads nothing of NVIDIA's and says
/// NOT RUN. Set on a computer without the card or the runtime, each test fails
/// with the reason rather than passing for want of one.
/// </summary>
/// <remarks>
/// <b>No figure leaves that folder.</b> NVIDIA's licence keeps its timings off
/// anything shared, so what is measured is written to files there, and an
/// assertion here says what went wrong and never how much. Recordings to
/// process are the <c>.wav</c> files in the folder's <c>input</c> subfolder; the
/// reference voice JJ Flexible ships is always one.
/// </remarks>
public sealed class NvidiaRealRuntimeTests
{
    /// <summary>The environment variable. Only the person at the computer sets it.</summary>
    internal const string Switch = "JJFLEX_NVAFX_REAL";
    private const int Frame = 480, Rate = 48000;

    private readonly ITestOutputHelper _output;
    public NvidiaRealRuntimeTests(ITestOutputHelper output)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        _output = output;
    }

    // ── Whether to run ──

    /// <summary>
    /// The folder to write to, or null with why not. A folder that is not a full
    /// path, or is in this repository, is an error and not a reason to pass.
    /// </summary>
    internal static string? FolderFrom(string? named, string repository, out string notRun)
    {
        notRun = "";
        if (string.IsNullOrWhiteSpace(named)) { notRun = Switch + " does not name a private folder for what is measured"; return null; }
        if (!Path.IsPathFullyQualified(named)) throw new InvalidOperationException(Switch + " must be a full path");
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(named)) + Path.DirectorySeparatorChar;
        if (full.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(repository)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(Switch + " names a folder inside this repository, which is public");
        return full;
    }

    /// <summary>The computer's own answer, or a failure that says what keeps the engine from running.</summary>
    internal static NvidiaAnswer Need(NvidiaRuntime runtime)
    {
        var found = runtime.Look("the real-card tests");
        Assert.True(found.Reason == Unavailability.None, Switch + " is set, and this computer cannot run it: " + found.Reason + " (" + found.Detail + ")");
        return found;
    }

    /// <summary>One test's run on the real card: the runtime, watched, and a file of its own for what it finds.</summary>
    private sealed class Bench
    {
        public required string Folder { get; init; }
        public required string Name { get; init; }
        public required RealComputer Computer { get; init; }
        public required NvidiaRuntime Runtime { get; init; }
        public required string RuntimeFolder { get; init; }

        public void Note(string line) => File.AppendAllText(Path.Combine(Folder, Name + ".txt"), line + Environment.NewLine);

        public NvidiaNoiseEngine Engine(bool wait = false, int behind = NvidiaNoiseEngine.ReceiveFramesBehind, double strength = 1)
        {
            var engine = new NvidiaNoiseEngine(Runtime, new Dictionary<string, EngineSettingValue> { [NvidiaNoiseEngine.StrengthSetting] = new(strength) },
                new NvidiaNoiseEngine.Options { WaitForAnswers = wait, FramesBehind = behind });
            Assert.True(engine.IsAvailable, "the engine did not start: " + engine.Unavailability + " (" + engine.UnavailabilityDetail + ")");
            return engine;
        }
    }

    private Bench? Begin(string name)
    {
        if (FolderFrom(Environment.GetEnvironmentVariable(Switch), NvidiaLoaderTests.Root(), out string notRun) is not { } folder)
        {
            _output.WriteLine("NOT RUN: " + notRun);
            return null;
        }
        Directory.CreateDirectory(folder);
        var computer = new RealComputer();
        var runtime = new NvidiaRuntime(computer);
        var found = Need(runtime);
        var bench = new Bench { Folder = folder, Name = name, Computer = computer, Runtime = runtime, RuntimeFolder = found.Folder! };
        File.WriteAllText(Path.Combine(folder, name + ".txt"), "");
        bench.Note(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + name);
        bench.Note(found.Detail);
        foreach (var card in computer.DisplayAdapters() ?? Array.Empty<DisplayAdapter>()) bench.Note("adapter " + card.InstanceId + ", driver " + card.DriverVersion);
        return bench;
    }

    /// <summary>The real computer, with every call into the runtime counted, and the frames timed.</summary>
    private sealed class RealComputer : INvidiaEnvironment
    {
        private readonly WindowsNvidiaEnvironment _windows = new();
        public int Created, Destroyed, Bad;
        public string FirstBad = "";
        public readonly long[] RunTicks = new long[400_000];
        public int Runs;

        public IReadOnlyList<DisplayAdapter>? DisplayAdapters() => _windows.DisplayAdapters();
        public string? Variable(string name, EnvironmentVariableTarget where) => _windows.Variable(name, where);
        public string? ProgramFiles => _windows.ProgramFiles;
        public bool FileExists(string path) => _windows.FileExists(path);
        public Version? FileVersion(string path) => _windows.FileVersion(path);
        public void WatchAdapters(Action changed) => _windows.WatchAdapters(changed);

        private int Checked(string call, int status)
        {
            if (status != 0 && Interlocked.Increment(ref Bad) == 1) FirstBad = call + " returned status " + status;
            return status;
        }

        public NvidiaAfxApi LoadRuntime(string libraryPath)
        {
            var real = _windows.LoadRuntime(libraryPath);
            return new NvidiaAfxApi
            {
                Create = (string selector, out IntPtr effect) =>
                {
                    int status = Checked("creating the effect", real.Create(selector, out effect));
                    if (status == 0) Interlocked.Increment(ref Created);
                    return status;
                },
                Destroy = effect =>
                {
                    int status = Checked("destroying the effect", real.Destroy(effect));
                    if (status == 0) Interlocked.Increment(ref Destroyed);
                    return status;
                },
                Load = effect => Checked("loading the model", real.Load(effect)),
                SetString = (effect, name, value) => Checked("setting " + name, real.SetString(effect, name, value)),
                SetU32 = (effect, name, value) => Checked("setting " + name, real.SetU32(effect, name, value)),
                SetFloat = (effect, name, value) => Checked("setting " + name, real.SetFloat(effect, name, value)),
                GetU32 = (IntPtr effect, string name, out uint value) => Checked("reading " + name, real.GetU32(effect, name, out value)),
                Run = (effect, input, output, samples, channels) =>
                {
                    long began = Stopwatch.GetTimestamp();
                    int status = Checked("a frame", real.Run(effect, input, output, samples, channels));
                    long took = Stopwatch.GetTimestamp() - began;
                    int n = Interlocked.Increment(ref Runs) - 1;
                    if (n < RunTicks.Length) RunTicks[n] = took;
                    return status;
                },
            };
        }

        /// <summary>What one call into the runtime took, from the <paramref name="from"/>th on. For the private file only.</summary>
        public string Cost(int from = 0)
        {
            var sorted = RunTicks.Take(Math.Min(Volatile.Read(ref Runs), RunTicks.Length)).Skip(from).Order().ToArray();
            if (sorted.Length == 0) return "no frames";
            string Ms(double at) => (sorted[(int)((sorted.Length - 1) * at)] * 1000.0 / Stopwatch.Frequency).ToString("F3", CultureInfo.InvariantCulture);
            return $"{sorted.Length} frames; one took {Ms(0.5)} ms typically, {Ms(0.99)} ms at the 99th percentile, {Ms(0.999)} ms at the 99.9th, {Ms(1)} ms at worst";
        }
    }

    // ── Material ──

    private static float[] Mono48k(string path, double seconds)
    {
        using var file = new AudioFileReader(path);
        ISampleProvider mono = file.WaveFormat.Channels == 1 ? file : new StereoToMonoSampleProvider(file);
        if (mono.WaveFormat.SampleRate != Rate) mono = new WdlResamplingSampleProvider(mono, Rate);
        var audio = new float[(int)(seconds * Rate) / Frame * Frame];
        int got = 0, now;
        while (got < audio.Length && (now = mono.Read(audio.AsSpan(got))) > 0) got += now;
        return audio.AsSpan(0, got / Frame * Frame).ToArray();
    }

    private static List<(string Name, float[] Audio)> Material(Bench b, double seconds)
    {
        var all = new List<(string, float[])> { ("reference-voice", Mono48k(ReferenceVoice.FilePath, seconds)) };
        string input = Path.Combine(b.Folder, "input");
        if (Directory.Exists(input))
            foreach (string path in Directory.EnumerateFiles(input, "*.wav").Order(StringComparer.OrdinalIgnoreCase))
                all.Add((Path.GetFileNameWithoutExtension(path), Mono48k(path, seconds)));
        b.Note("material: " + string.Join(", ", all.Select(a => a.Item1)));
        Assert.All(all, a => Assert.True(a.Item2.Length >= Rate, a.Item1 + " is shorter than a second"));
        return all;
    }

    private static void Write(Bench b, string name, float[] audio)
    {
        using var file = new WaveFileWriter(Path.Combine(b.Folder, name + ".wav"), WaveFormat.CreateIeeeFloatWaveFormat(Rate, 1));
        file.WriteSamples(audio, 0, audio.Length);
    }

    /// <summary>All of <paramref name="audio"/> through one engine as fast as it goes; how many frames had no answer.</summary>
    private static int Offline(NvidiaNoiseEngine engine, float[] audio, float[] output)
    {
        int late = 0;
        for (int at = 0; at < audio.Length; at += Frame)
            if (!engine.ProcessFrame(audio.AsSpan(at, Frame), output.AsSpan(at, Frame))) late++;
        return late;
    }

    /// <summary>
    /// Buffers of <paramref name="frames"/> frames at the pace of a live stream,
    /// each buffer's frames back to back as a sound driver hands them over; how
    /// many frames had no answer after the first second.
    /// </summary>
    private static int Live(NvidiaNoiseEngine[] engines, float[] audio, int frames, float[][] outputs, CancellationToken stop = default)
    {
        int late = 0;
        long began = Stopwatch.GetTimestamp();
        for (int at = 0; at + frames * Frame <= audio.Length && !stop.IsCancellationRequested; at += frames * Frame)
        {
            long due = began + (long)((double)at / Rate * Stopwatch.Frequency);
            while (Stopwatch.GetTimestamp() < due)
                if (due - Stopwatch.GetTimestamp() > Stopwatch.Frequency / 500) Thread.Sleep(1); else Thread.SpinWait(50);
            for (int f = 0; f < frames; f++)
                for (int e = 0; e < engines.Length; e++)
                    if (!engines[e].ProcessFrame(audio.AsSpan(at + f * Frame, Frame), outputs[e].AsSpan(at + f * Frame, Frame)) && at >= Rate) late++;
        }
        return late;
    }

    // Windows wakes a sleeping thread only every 16 ms or so unless a program asks
    // for better, and a stream paced that badly is not one the app ever gives an engine.
    [DllImport("winmm.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint timeBeginPeriod(uint milliseconds);

    [DllImport("winmm.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint timeEndPeriod(uint milliseconds);

    private static T OnAudioThread<T>(Func<T> run)
    {
        Assert.Equal(0u, timeBeginPeriod(1));
        T result = default!;
        Exception? failed = null;
        var thread = new Thread(() => { try { result = run(); } catch (Exception ex) { failed = ex; } }) { IsBackground = true, Priority = ThreadPriority.Highest };
        thread.Start();
        thread.Join();
        timeEndPeriod(1);
        if (failed != null) throw new InvalidOperationException("the live run failed", failed);
        return result;
    }

    private static double Rms(ReadOnlySpan<float> a) { double s = 0; foreach (float v in a) s += (double)v * v; return Math.Sqrt(s / Math.Max(1, a.Length)); }

    /// <summary>How alike output and input are, from -1 to 1, with the output taken as late as the engine says it is.</summary>
    private static double Likeness(float[] input, float[] output, int delay, int from, int count)
    {
        double xy = 0, xx = 0, yy = 0;
        for (int i = from; i < from + count; i++) { double x = input[i], y = output[i + delay]; xy += x * y; xx += x * x; yy += y * y; }
        return xx <= 0 || yy <= 0 ? 0 : xy / Math.Sqrt(xx * yy);
    }

    /// <summary>Every sample a number, and from the second second on no quieter than <paramref name="least"/>.</summary>
    private static void Audible(string what, float[] output, double least)
    {
        Assert.True(output.All(float.IsFinite), what + ": something that is not a number came out");
        Assert.True(Rms(output.AsSpan(Rate)) > least, what + ": nothing that can be heard came out");
    }

    private static void Healthy(Bench b, params NvidiaNoiseEngine[] engines)
    {
        Assert.All(engines, e => Assert.True(e.IsAvailable && !e.GaveUp, "an engine gave up: " + e.UnavailabilityDetail));
        Assert.True(b.Computer.Bad == 0, "a call into the runtime failed: " + b.Computer.FirstBad);
    }

    // ── The tests on the card ──

    [Fact]
    public void It_loads_runs_and_is_destroyed_several_times_with_its_own_helper_libraries()
    {
        if (Begin("1-load-and-destroy") is not { } b) return;
        var audio = Mono48k(ReferenceVoice.FilePath, 1);
        for (int i = 1; i <= 5; i++)
        {
            long began = Stopwatch.GetTimestamp();
            using (var engine = b.Engine(wait: true))
            {
                b.Note(FormattableString.Invariant($"time {i}: ready after {Stopwatch.GetElapsedTime(began).TotalSeconds:F2} s"));
                Assert.True(Offline(engine, audio, new float[audio.Length]) == 0, "a frame had no answer");
                Healthy(b, engine);
            }
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref b.Computer.Destroyed) == 2 * i, 20_000), "an effect was not destroyed");
            Assert.Equal(2 * i, b.Computer.Created);        // one to measure its delay on, and the one that ran
        }
        using var process = Process.GetCurrentProcess();
        var modules = process.Modules.Cast<ProcessModule>().Select(m => m.FileName).ToArray();
        foreach (string module in modules.Order(StringComparer.OrdinalIgnoreCase)) b.Note("loaded: " + module);
        Assert.Contains(modules, m => string.Equals(m, Path.Combine(b.RuntimeFolder, NvidiaRuntime.LibraryFileName), StringComparison.OrdinalIgnoreCase));
        var helpers = modules.Where(m => NvidiaAfxApi.HelperNames.Contains(Path.GetFileName(m), StringComparer.OrdinalIgnoreCase)).ToArray();
        Assert.True(helpers.Length > 0, "none of its helper libraries was found in this process, so where they came from is not known");
        Assert.All(helpers, m => Assert.Equal(b.RuntimeFolder, Path.GetDirectoryName(m), ignoreCase: true));
    }

    [Fact]
    public void Recordings_come_out_whole_faster_than_real_time_and_at_the_pace_of_a_live_stream()
    {
        if (Begin("2-recordings") is not { } b) return;
        foreach (var (name, audio) in Material(b, 30))
        {
            var fast = new float[audio.Length];
            using (var engine = b.Engine(wait: true))
            {
                int from = b.Computer.Runs;
                long began = Stopwatch.GetTimestamp();
                Assert.True(Offline(engine, audio, fast) == 0, name + ": a frame had no answer, though it waited for it");
                bool faster = Stopwatch.GetElapsedTime(began).TotalSeconds < (double)audio.Length / Rate;
                Healthy(b, engine);
                Assert.True(faster, name + ": it was not faster than the recording is long");
                b.Note(name + ", fast: " + b.Computer.Cost(from));
            }
            // The voice is to be heard; of a recording of noise alone little may be left.
            Audible(name + ", fast", fast, name == "reference-voice" ? 0.05 * Rms(audio) : 0);
            Write(b, name + "-in", audio);
            Write(b, name + "-out", fast);

            var live = new float[audio.Length];
            using (var engine = b.Engine())
            {
                int from = b.Computer.Runs;
                int late = OnAudioThread(() => Live(new[] { engine }, audio, 1, new[] { live }));
                Healthy(b, engine);
                b.Note(name + ", live: " + late + " frames without an answer of " + audio.Length / Frame + "; " + b.Computer.Cost(from));
                Write(b, name + "-out-live", live);
                Assert.True(late * 100 <= audio.Length / Frame, name + ": it did not keep up with a live stream");
                Audible(name + ", live", live, 0.5 * Rms(fast.AsSpan(Rate)));       // the same sound at the same strength
            }
        }
    }

    /// <summary>Stereo receive, one frame at a time, beside transmit, whose microphone hands over two at a time.</summary>
    [Fact]
    public void Three_at_once_keep_up_with_receive_in_stereo_and_transmit()
    {
        if (Begin("3-three-at-once") is not { } b) return;
        var audio = Mono48k(ReferenceVoice.FilePath, 30);
        using var left = b.Engine();
        using var right = b.Engine();
        using var transmit = b.Engine(behind: 2);
        int from = b.Computer.Runs;
        var outputs = new[] { new float[audio.Length], new float[audio.Length], new float[audio.Length] };
        // Each half waits for the other before its first frame, so it is three at once from beginning to end.
        using var both = new Barrier(2);
        int Together(Func<int> live) => OnAudioThread(() => both.SignalAndWait(20_000) ? live() : throw new TimeoutException("the other half never started"));
        var receive = Task.Factory.StartNew(() => Together(() => Live(new[] { left, right }, audio, 1, new[] { outputs[0], outputs[1] })), TaskCreationOptions.LongRunning);
        var microphone = Task.Factory.StartNew(() => Together(() => Live(new[] { transmit }, audio, 2, new[] { outputs[2] })), TaskCreationOptions.LongRunning);
        Assert.True(Task.WaitAll(new Task[] { receive, microphone }, TimeSpan.FromMinutes(3)), "the live runs never ended");
        Healthy(b, left, right, transmit);
        b.Note($"receive: {receive.Result} frames without an answer; transmit: {microphone.Result}; of {audio.Length / Frame} each");
        b.Note(b.Computer.Cost(from));
        Assert.True(receive.Result * 100 <= 2 * audio.Length / Frame, "receive did not keep up");
        // One late frame sends the plain microphone for the rest of an over.
        Assert.True(microphone.Result == 0, "transmit had a frame without an answer");
        foreach (var (what, output) in new[] { ("left", outputs[0]), ("right", outputs[1]), ("transmit", outputs[2]) }) Audible(what, output, 0.05 * Rms(audio));
    }

    [Fact]
    public void The_strength_changes_while_it_runs()
    {
        if (Begin("4-strength") is not { } b) return;
        var audio = Mono48k(ReferenceVoice.FilePath, 12);
        // A steady noise under the voice: at full strength it is gone from what comes out.
        double hiss = 0.1 * Rms(audio);
        var random = new Random(768);
        for (int i = 0; i < audio.Length; i++) audio[i] += (float)(hiss * Math.Sqrt(12) * (random.NextDouble() - 0.5));
        var output = new float[audio.Length];
        using var engine = b.Engine(wait: true);
        int third = audio.Length / Frame / 3 * Frame, late = 0;
        for (int at = 0; at < audio.Length; at += Frame)
        {
            if (at == third) Assert.True(engine.TrySetSetting(NvidiaNoiseEngine.StrengthSetting, new(0)));
            if (at == 2 * third) Assert.True(engine.TrySetSetting(NvidiaNoiseEngine.StrengthSetting, new(1)));
            if (!engine.ProcessFrame(audio.AsSpan(at, Frame), output.AsSpan(at, Frame))) late++;
        }
        Assert.True(late == 0, "a frame had no answer");
        Healthy(b, engine);
        Write(b, "strength-1-0-1", output);
        double at0 = Likeness(audio, output, engine.LatencySamples, third + Rate, third - 2 * Rate);
        b.Note(FormattableString.Invariant($"at strength 0 the output is {at0:F5} like the input"));
        Assert.True(at0 > 0.99, "at strength 0 the audio did not come through as it was");
        // What it takes out, at full strength before and after, is at least a good part of that noise.
        double TakenOut(int part)
        {
            int from = part * third + Rate, count = third - 2 * Rate;
            var difference = new float[count];
            for (int i = 0; i < count; i++) difference[i] = audio[from + i] - output[from + i + engine.LatencySamples];
            return Rms(difference);
        }
        Assert.True(TakenOut(0) > hiss / 2, "at full strength nothing was taken out");
        Assert.True(TakenOut(2) > hiss / 2, "back at full strength nothing was taken out");
    }

    [Fact]
    public void After_a_reset_it_goes_on_and_nothing_from_before_it_is_heard()
    {
        if (Begin("5-reset") is not { } b) return;
        // The voice, stopped in the loudest tenth of a second of it after the first two seconds.
        var voice = Mono48k(ReferenceVoice.FilePath, 6);
        const int Tail = Rate / 10;
        int end = Enumerable.Range(1, (voice.Length - 2 * Rate) / Tail).Select(i => 2 * Rate + i * Tail).MaxBy(at => Rms(voice.AsSpan(at - Tail, Tail)));
        var audio = voice.AsSpan(0, end).ToArray();
        double loud = Rms(audio), tail = Rms(audio.AsSpan(end - Tail));
        using (var not = b.Engine(wait: true))
        {
            // Without a reset the end of the voice is still to come, so there is something to lose.
            Assert.True(Offline(not, audio, new float[audio.Length]) == 0, "a frame had no answer");
            var still = new float[Rate];
            Assert.True(Offline(not, new float[Rate], still) == 0, "a frame had no answer");
            Assert.True(Rms(still.AsSpan(0, Frame)) > 0.05 * tail, "without a reset nothing from before was left either, so this shows nothing");
        }
        using var engine = b.Engine(wait: true);
        Assert.True(Offline(engine, audio, new float[audio.Length]) == 0, "a frame had no answer");
        // Silence after a reset: whatever comes out was in the model before it.
        engine.Reset();
        var quiet = new float[Rate];
        Assert.True(Offline(engine, new float[Rate], quiet) == 0, "a frame had no answer after the reset");
        Healthy(b, engine);
        b.Note(FormattableString.Invariant($"after a reset, silence comes out at {20 * Math.Log10(Math.Max(1e-12, Rms(quiet) / loud)):F1} dB under the speech before it"));
        Write(b, "silence-after-a-reset", quiet);
        Assert.True(Rms(quiet) < loud * 0.001, "sound from before the reset came out after it");
        // However often it is done, the delay stays: what comes out is as late as the engine says.
        for (int i = 0; i < 20; i++)
        {
            engine.Reset();
            Assert.True(Offline(engine, voice.AsSpan(0, Rate / 2 / Frame * Frame).ToArray(), new float[Rate / 2 / Frame * Frame]) == 0, "a frame had no answer after a reset");
        }
        engine.Reset();
        var again = new float[voice.Length];
        Assert.True(Offline(engine, voice, again) == 0, "a frame had no answer after the last reset");
        Healthy(b, engine);
        Audible("after a reset", again, 0.05 * Rms(voice));
        // Asked all along the voice: in a soft passage the finder may not be able to
        // tell, which it says, and which is no sign of a wrong delay.
        int asked = 0, found = 0;
        for (int at = Rate / 2; at + EngineDelayFinder.SamplesNeeded <= voice.Length; at += Rate / 2)
        {
            asked++;
            if (EngineDelayFinder.Find(voice.AsSpan(at), again.AsSpan(at)) is not { } heard) continue;
            found++;
            Assert.True(Math.Abs(heard - engine.LatencySamples) <= 1, "after many resets what comes out is not as late as the engine says");
        }
        Assert.True(found * 2 > asked, "after many resets the delay could not be told in most of the voice");
    }

    /// <summary>
    /// What the model heard before the first live frame must not make it cut the voice:
    /// the first five seconds of a recording off the air have no more silent tenths of a
    /// second in them through a new engine than through an effect with nothing before it.
    /// Through one that heard speech and was reset they are counted and written down, and
    /// nothing is asked of them: a reset leaves no old sound, but noise cannot undo what the
    /// model learned from a long stretch of speech, and nothing in the app resets one.
    /// </summary>
    [Fact]
    public void The_first_seconds_are_not_cut_more_than_by_an_effect_with_nothing_before_it()
    {
        if (Begin("9-first-seconds") is not { } b) return;
        const int Tenth = Rate / 10, Tenths = 50, Clearly = 5;
        var recordings = Material(b, 6).Where(r => r.Name != "reference-voice").ToArray();
        Assert.True(recordings.Length > 0, "there is no recording in the input folder");
        Assert.All(recordings, r => Assert.True(r.Audio.Length >= 6 * Rate, r.Name + " is shorter than six seconds"));
        var voice = Mono48k(ReferenceVoice.FilePath, 3);
        var found = Need(b.Runtime);
        var api = b.Computer.LoadRuntime(found.LibraryPath!);
        var worse = new List<string>();
        foreach (var (name, audio) in recordings)
        {
            // How many tenths come out 40 dB or more under what went in, of those that had something in them.
            int Silent(float[] output, int delay)
            {
                int count = 0;
                for (int t = 0; t < Tenths; t++)
                {
                    double given = Rms(audio.AsSpan(t * Tenth, Tenth));
                    if (given > 1e-6 && Rms(output.AsSpan(t * Tenth + delay, Tenth)) < 0.01 * given) count++;
                }
                return count;
            }
            var ours = new float[audio.Length];
            var after = new float[audio.Length];
            int latency;
            using (var engine = b.Engine(wait: true))
            {
                latency = engine.LatencySamples;
                Assert.True(Offline(engine, audio, ours) == 0, name + ": a frame had no answer");
                Assert.True(Offline(engine, voice, new float[voice.Length]) == 0, "a frame had no answer");
                engine.Reset();
                Assert.True(Offline(engine, audio, after) == 0, name + ": a frame had no answer after a reset");
                Healthy(b, engine);
            }
            var fresh = Bare(api, found.ModelPath!, audio);
            int most = Silent(fresh, latency - Frame), now = Silent(ours, latency), reset = Silent(after, latency);
            b.Note($"{name}: of the first {Tenths} tenths of a second, silent: {now} through a new engine, {reset} after a reset, {most} through an effect with nothing before it");
            Write(b, name + "-first-new", ours);
            Write(b, name + "-first-reset", after);
            Write(b, name + "-first-bare", fresh);
            if (now > most + Clearly) worse.Add(name);
        }
        Assert.True(worse.Count == 0, "clearly more of it was cut than by an effect with nothing before it: " + string.Join(", ", worse));
    }

    /// <summary>
    /// The model is woken with noise, and none of it may come out: an engine given
    /// digital silence gives nothing, every sample from the first on, at no, the usual and
    /// full strength. What the model makes of silence with nothing before it is allowed for.
    /// </summary>
    [Fact]
    public void Of_the_noise_it_is_woken_with_nothing_comes_out()
    {
        if (Begin("10-silence") is not { } b) return;
        var silence = new float[3 * Rate];
        var found = Need(b.Runtime);
        var api = b.Computer.LoadRuntime(found.LibraryPath!);
        var heard = new List<string>();
        static (float Peak, int At) Loudest(float[] a) { int at = 0; for (int i = 1; i < a.Length; i++) if (Math.Abs(a[i]) > Math.Abs(a[at])) at = i; return (Math.Abs(a[at]), at); }
        foreach (double strength in new[] { 0, 0.8, 1 })
        {
            var bare = Loudest(Bare(api, found.ModelPath!, silence, strength));
            foreach (int behind in new[] { NvidiaNoiseEngine.ReceiveFramesBehind, NvidiaNoiseEngine.TransmitFramesBehind })
            {
                var output = new float[silence.Length];
                using var engine = b.Engine(wait: true, behind: behind, strength: strength);
                Assert.True(Offline(engine, silence, output) == 0, "a frame had no answer");
                Healthy(b, engine);
                string what = FormattableString.Invariant($"strength {strength}, {behind} behind");
                Assert.True(output.All(float.IsFinite), what + ": something that is not a number came out");
                var ours = Loudest(output);
                b.Note(FormattableString.Invariant($"{what}: the loudest sample is {ours.Peak:E2}, sample {ours.At}; of an effect with nothing before it {bare.Peak:E2}, sample {bare.At}"));
                // 100 dB under full scale, 70 under the noise.
                if (ours.Peak > bare.Peak + 1e-5f) heard.Add(what);
            }
        }
        Assert.True(heard.Count == 0, "something came out of silence: " + string.Join("; ", heard));
    }

    /// <summary>
    /// The delay is measured on one effect and another goes live: that one has the same,
    /// at the usual strength and at full, from the first cleaned speech on.
    /// </summary>
    [Fact]
    public void The_effect_that_runs_is_as_late_as_the_one_that_was_measured()
    {
        if (Begin("11-live-delay") is not { } b) return;
        var audio = Mono48k(ReferenceVoice.FilePath, 10);
        foreach (double strength in new[] { 0.8, 1 })
        {
            var output = new float[audio.Length];
            using var engine = b.Engine(wait: true, strength: strength);
            Assert.True(Offline(engine, audio, output) == 0, "a frame had no answer");
            Healthy(b, engine);
            // The first answers are the plain signal, at that delay by its making.
            int first = engine.LatencySamples + (NvidiaNoiseEngine.FramesRemembered + 2) * Frame, asked = 0, found = 0;
            var off = new List<string>();
            for (int at = first; at + EngineDelayFinder.SamplesNeeded <= audio.Length; at += Rate / 2)
            {
                asked++;
                int? heard = EngineDelayFinder.Find(audio.AsSpan(at), output.AsSpan(at));
                b.Note(FormattableString.Invariant($"strength {strength}, from sample {at}: {heard?.ToString(CultureInfo.InvariantCulture) ?? "not found"}, and the engine says {engine.LatencySamples}"));
                if (heard is not { } h) continue;           // it cannot tell in a soft passage, and says so
                found++;
                if (Math.Abs(h - engine.LatencySamples) > 1) off.Add(FormattableString.Invariant($"half second {asked}"));
            }
            Assert.True(found * 2 > asked, "the delay could not be told in most of the voice");
            Assert.True(off.Count == 0, FormattableString.Invariant($"at strength {strength} what came out was not as late as the engine says, in {string.Join(", ", off)}"));
        }
    }

    /// <summary>Audio through an effect made here and given nothing before it; what comes out is as late as the model makes it.</summary>
    private static float[] Bare(NvidiaAfxApi api, string model, float[] audio, double strength = 1)
    {
        static void Done(int status, string what) => Assert.True(status == NvidiaAfxApi.Success, what + " failed: status " + status);
        var output = new float[audio.Length];
        float[] from = GC.AllocateArray<float>(Frame, pinned: true), to = GC.AllocateArray<float>(Frame, pinned: true);
        IntPtr[] froms = GC.AllocateArray<IntPtr>(1, pinned: true), tos = GC.AllocateArray<IntPtr>(1, pinned: true);
        froms[0] = Marshal.UnsafeAddrOfPinnedArrayElement(from, 0);
        tos[0] = Marshal.UnsafeAddrOfPinnedArrayElement(to, 0);
        Done(api.Create(NvidiaAfxApi.Denoiser, out var effect), "creating the bare effect");
        try
        {
            Done(api.SetString(effect, NvidiaAfxApi.ModelPath, model), "setting its model");
            Done(api.SetU32(effect, NvidiaAfxApi.UseDefaultGpu, 1), "letting it choose the card");
            Done(api.SetFloat(effect, NvidiaAfxApi.Intensity, (float)strength), "setting its strength");
            Done(api.Load(effect), "loading it");
            for (int at = 0; at < audio.Length; at += Frame)
            {
                Array.Copy(audio, at, from, 0, Frame);
                Done(api.Run(effect, Marshal.UnsafeAddrOfPinnedArrayElement(froms, 0), Marshal.UnsafeAddrOfPinnedArrayElement(tos, 0), Frame, 1), "a frame of it");
                Array.Copy(to, 0, output, at, Frame);
            }
        }
        finally { api.Destroy(effect); }
        GC.KeepAlive(from); GC.KeepAlive(to); GC.KeepAlive(froms); GC.KeepAlive(tos);
        return output;
    }

    [Fact]
    public void The_audio_thread_allocates_nothing()
    {
        if (Begin("6-allocation") is not { } b) return;
        var audio = Mono48k(ReferenceVoice.FilePath, 5);
        var output = new float[audio.Length];
        using var engine = b.Engine();
        var engines = new[] { engine };
        var outputs = new[] { output };
        long bytes = OnAudioThread(() =>
        {
            Live(engines, audio, 1, outputs);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Live(engines, audio, 1, outputs);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        });
        Healthy(b, engine);
        Assert.True(bytes == 0, "the audio thread allocated memory");
    }

    [Fact]
    public void Its_delay_is_the_same_each_time_it_is_built_and_is_the_delay_of_what_comes_out()
    {
        if (Begin("7-delay") is not { } b) return;
        var audio = Mono48k(ReferenceVoice.FilePath, 8);
        var delays = new List<int>();
        for (int i = 0; i < 3; i++)
        {
            using var engine = b.Engine(wait: true, behind: i == 2 ? 2 : 1);
            var output = new float[audio.Length];
            Assert.True(Offline(engine, audio, output) == 0, "a frame had no answer");
            Healthy(b, engine);
            int own = engine.LatencySamples - (i == 2 ? 2 : 1) * Frame;
            delays.Add(own);
            // The second time round, on speech it was not measured with.
            int start = 4 * Rate;
            int? heard = EngineDelayFinder.Find(audio.AsSpan(start), output.AsSpan(start));
            b.Note($"build {i + 1}: {engine.LatencySamples} samples in all, {own} the model's own; found again in what came out: {heard?.ToString(CultureInfo.InvariantCulture) ?? "not found"}");
            Assert.True(heard is { } h && Math.Abs(h - engine.LatencySamples) <= 1, "what came out is not as late as the engine says");
        }
        Assert.True(delays.Max() - delays.Min() <= 1, "it gave a different delay for the same model");
    }

    /// <summary>
    /// Frames run for a minute while every connection of this process is written
    /// down, from before the runtime is loaded until after its effect has gone. The
    /// record is for the operator to judge: a connection is not a failure here.
    /// Its beginning is what it says only when this test runs alone, in a process
    /// of its own: beside the others the library is there already, loaded once and
    /// never let go of. The record then says so.
    /// </summary>
    [Fact]
    public void What_it_connects_to_is_written_down()
    {
        if (Begin("8-connections") is not { } b) return;
        b.Note("process " + Environment.ProcessId);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        using (var process = Process.GetCurrentProcess())
            if (process.Modules.Cast<ProcessModule>().Any(m => string.Equals(m.ModuleName, NvidiaRuntime.LibraryFileName, StringComparison.OrdinalIgnoreCase)))
                b.Note("NOT ALONE: another test in this process had already loaded the library, so nothing here is from before it");
        string stage = "before this test loaded anything of NVIDIA's";
        void Look()
        {
            foreach (string line in Connections(Environment.ProcessId))
                if (seen.Add(line)) b.Note(DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " " + line + "; first seen " + stage);
        }
        // Positive control: a connection of our own is seen.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            client.Connect((IPEndPoint)listener.LocalEndpoint);
            int port = ((IPEndPoint)client.Client.LocalEndPoint!).Port;
            Look();
            Assert.True(seen.Any(l => l.Contains(":" + port.ToString(CultureInfo.InvariantCulture) + " ", StringComparison.Ordinal)), "the watch does not see this process's own connection");
        }
        finally { listener.Stop(); }

        using var stop = new CancellationTokenSource();
        var watch = Task.Factory.StartNew(() => { while (!stop.IsCancellationRequested) { Look(); Thread.Sleep(100); } }, TaskCreationOptions.LongRunning);
        try
        {
            stage = "while it was loaded or ran";
            var audio = Mono48k(ReferenceVoice.FilePath, 20);
            using (var engine = b.Engine())
            {
                for (int i = 0; i < 3; i++) OnAudioThread(() => Live(new[] { engine }, audio, 1, new[] { new float[audio.Length] }));
                Healthy(b, engine);
            }
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref b.Computer.Destroyed) == 1, 20_000), "the effect was not destroyed");
            stage = "after it was destroyed";
            Thread.Sleep(5000);
        }
        finally { stop.Cancel(); }
        Assert.True(watch.Wait(20_000));
        b.Note("the watch ended; what is above is everything this process was connected to, and its open UDP ports");
    }

    // ── This process's connections, from Windows ──

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetExtendedTcpTable(byte[]? table, ref int size, bool sorted, int family, int kind, int reserved);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetExtendedUdpTable(byte[]? table, ref int size, bool sorted, int family, int kind, int reserved);

    private static byte[] Table(Func<byte[]?, int, (uint Answer, int Size)> ask)
    {
        int size = 0;
        byte[]? table = null;
        for (int attempt = 0; attempt < 10; attempt++)
        {
            (uint answer, size) = ask(table, size);
            if (answer == 0 && table != null) return table;
            Assert.True(answer is 0 or 122, "Windows did not give its list of connections: error " + answer);   // 122: a larger table is needed
            table = new byte[size + 1024];
            size = table.Length;
        }
        throw new InvalidOperationException("Windows' list of connections would not stand still");
    }

    internal static IEnumerable<string> Connections(int process)
    {
        const int V4 = 2, V6 = 23, AllWithProcess = 5, UdpWithProcess = 1;
        int Port(byte[] t, int at) => (t[at] << 8) | t[at + 1];
        IPAddress Four(byte[] t, int at) => new(t.AsSpan(at, 4));
        IPAddress Six(byte[] t, int at) => new(t.AsSpan(at, 16));
        byte[] Tcp(int family) => Table((t, s) => { uint a = GetExtendedTcpTable(t, ref s, false, family, AllWithProcess, 0); return (a, s); });
        byte[] Udp(int family) => Table((t, s) => { uint a = GetExtendedUdpTable(t, ref s, false, family, UdpWithProcess, 0); return (a, s); });
        IEnumerable<int> Rows(byte[] t, int width, int owner) => Enumerable.Range(0, BitConverter.ToInt32(t, 0)).Select(i => 4 + i * width).Where(at => BitConverter.ToInt32(t, at + owner) == process);

        var tcp4 = Tcp(V4);
        foreach (int at in Rows(tcp4, 24, 20)) yield return $"TCP {Four(tcp4, at + 4)}:{Port(tcp4, at + 8)} to {Four(tcp4, at + 12)}:{Port(tcp4, at + 16)}";
        var tcp6 = Tcp(V6);
        foreach (int at in Rows(tcp6, 56, 52)) yield return $"TCP [{Six(tcp6, at)}]:{Port(tcp6, at + 20)} to [{Six(tcp6, at + 24)}]:{Port(tcp6, at + 44)}";
        var udp4 = Udp(V4);
        foreach (int at in Rows(udp4, 12, 8)) yield return $"UDP {Four(udp4, at)}:{Port(udp4, at + 4)} open";
        var udp6 = Udp(V6);
        foreach (int at in Rows(udp6, 28, 24)) yield return $"UDP [{Six(udp6, at)}]:{Port(udp6, at + 20)} open";
    }

    // ── What every ordinary run tests: the switch, and the watch ──

    [Fact]
    public void Without_the_switch_nothing_runs_and_with_it_a_computer_that_cannot_is_a_failure()
    {
        string repository = NvidiaLoaderTests.Root();
        Assert.Null(FolderFrom(null, repository, out string why));
        Assert.Contains(Switch, why, StringComparison.Ordinal);
        Assert.Null(FolderFrom("  ", repository, out _));
        Assert.Throws<InvalidOperationException>(() => FolderFrom("somewhere", repository, out _));
        Assert.Throws<InvalidOperationException>(() => FolderFrom(repository, repository, out _));
        Assert.Throws<InvalidOperationException>(() => FolderFrom(Path.Combine(repository, "JJFlexWpf", "out"), repository, out _));
        Assert.NotNull(FolderFrom(repository + "-private", repository, out string none));   // beside it, not in it
        Assert.Equal("", none);

        var noCard = Assert.ThrowsAny<Exception>(() => Need(new NvidiaRuntime(new PretendNvidiaEnvironment())));
        Assert.Contains(nameof(Unavailability.NoSupportedGpu), noCard.Message, StringComparison.Ordinal);
        var noRuntime = Assert.ThrowsAny<Exception>(() => Need(new NvidiaRuntime(new PretendNvidiaEnvironment { Adapters = PretendNvidiaEnvironment.Ready().Adapters })));
        Assert.Contains(nameof(Unavailability.RuntimeMissing), noRuntime.Message, StringComparison.Ordinal);
        Assert.Equal(Unavailability.None, Need(new NvidiaRuntime(PretendNvidiaEnvironment.Ready())).Reason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_watch_sees_this_processs_connections_and_no_other_processs(bool six)
    {
        var listener = new TcpListener(six ? IPAddress.IPv6Loopback : IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient(six ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork);
            client.Connect((IPEndPoint)listener.LocalEndpoint);
            string pair = $"{client.Client.LocalEndPoint} to {client.Client.RemoteEndPoint}";
            Assert.Contains("TCP " + pair, Connections(Environment.ProcessId));
            Assert.DoesNotContain("TCP " + pair, Connections(4));
            using var udp = new UdpClient(new IPEndPoint(six ? IPAddress.IPv6Loopback : IPAddress.Loopback, 0));
            Assert.Contains("UDP " + udp.Client.LocalEndPoint + " open", Connections(Environment.ProcessId));
        }
        finally { listener.Stop(); }
    }
}
