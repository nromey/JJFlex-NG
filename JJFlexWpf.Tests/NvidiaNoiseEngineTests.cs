using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JJFlexWpf.Tests.Infrastructure;
using JJTrace;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #768, step 2: the engine itself, over a pretend runtime. What the audio
/// thread is promised (never waits, never allocates, an answer is always the
/// right frame's), the delay it reports, and every way it can fail.
/// </summary>
public sealed class NvidiaNoiseEngineTests
{
    private const int Frame = 480;
    private readonly PretendNvidiaRuntime _afx = new();
    private readonly NvidiaRuntime _runtime;
    private readonly PretendNvidiaEnvironment _computer;

    public NvidiaNoiseEngineTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        _runtime = _afx.Computer(out _computer);
    }

    private static readonly Dictionary<string, EngineSettingValue> Full = new() { [NvidiaNoiseEngine.StrengthSetting] = new(1) };
    private static readonly NvidiaLimits Short = new(TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(300));

    private NvidiaNoiseEngine Make(double? strength = null, bool wait = false, NvidiaLimits? limits = null, IOffAudioScheduler? events = null, int behind = 1) =>
        new(_runtime, strength is double s ? new Dictionary<string, EngineSettingValue> { [NvidiaNoiseEngine.StrengthSetting] = new(s) } : null,
            new NvidiaNoiseEngine.Options { WaitForAnswers = wait, Limits = limits ?? NvidiaLimits.Default, Events = events, FramesBehind = behind });

    /// <summary>Noise the same every time: no two stretches of it are alike, so an answer from the wrong frame cannot pass.</summary>
    private static float[] Noise(int samples, int seed = 768)
    {
        var random = new Random(seed);
        var a = new float[samples];
        for (int i = 0; i < samples; i++) a[i] = (float)(random.NextDouble() - 0.5);
        return a;
    }

    /// <summary>
    /// Frames of noise, no two alike, and every answer held to what was given, to
    /// the sample, at the delay the engine reports. Over a stand-in with a delay of
    /// its own this finds sound from before a hole played after it, which the frame
    /// numbers alone cannot.
    /// </summary>
    private sealed class Timeline
    {
        private readonly NvidiaNoiseEngine _engine;
        private readonly List<float> _given = new();
        private readonly float[] _out = new float[Frame];
        private readonly int _memory;
        private readonly int _plain;
        private int _from;
        public int Answers, Late;
        /// <param name="memory">How much further back the stand-in remembers faintly (<see cref="PretendNvidiaRuntime.Memory"/>).</param>
        public Timeline(NvidiaNoiseEngine engine, int memory = 0) =>
            (_engine, _memory, _plain) = (engine, memory, PlainAtFirst(engine.LatencySamples - Frame));
        /// <summary>From here on nothing given before may be heard.</summary>
        public void Reset() { _engine.Reset(); _from = _given.Count; }
        public bool Next()
        {
            var frame = Noise(Frame, 1000 + _given.Count / Frame);
            _given.AddRange(frame);
            if (!_engine.ProcessFrame(frame, _out)) { Late++; return false; }
            Answers++;
            int start = _given.Count - Frame - _engine.LatencySamples;
            float At(int i) => i < _from ? 0 : _given[i];
            for (int i = 0; i < Frame; i++)
            {
                // The first answers of a new or reset model are the plain signal: they have no trace of anything.
                float wet = Wet(_given.Count / Frame - 2 - _from / Frame - _plain, i);
                float expected = At(start + i) + (_memory == 0 ? 0 : wet * PretendNvidiaRuntime.Faintness * At(start + i - _memory));
                if (Math.Abs(expected - _out[i]) > 1e-6) Assert.Fail($"frame {_given.Count / Frame - 1}, sample {i}: {_out[i]}, not {expected}");
            }
            return true;
        }
        /// <summary>At about the pace of the radio's audio, until this many more were answered.</summary>
        public void On(int answers)
        {
            int until = Answers + answers;
            PretendNvidiaRuntime.Until(() => { Next(); return Answers >= until; }, answers + " answers");
        }
    }

    /// <summary>How many answers are the plain signal at the same delay after a start or a reset, so that nothing of the noise the model was woken with is heard.</summary>
    private static int PlainAtFirst(int own) => (own + Frame - 1) / Frame + NvidiaNoiseEngine.FramesRemembered;

    /// <summary>How much of an answer is the model's, sample by sample: none of the plain ones, all of the later ones, and in the frame between the two it grows from one to the other.</summary>
    /// <param name="afterPlain">Which frame, counted from the first after the plain ones.</param>
    private static float Wet(int afterPlain, int sample) => afterPlain < 0 ? 0 : afterPlain > 0 ? 1 : (sample + 1) / (float)Frame;

    /// <summary>Noise at 30 dB under full scale, within a decibel: neither silence nor speech. The level was found on the card; a much quieter one did not wake the model well.</summary>
    private static bool IsTheNoise(float[] frame) => frame.Distinct().Count() > Frame / 2 && frame.All(v => Math.Abs(v) < 0.06f)
        && 20 * Math.Log10(Math.Sqrt(frame.Average(v => (double)v * v))) is > -31 and < -29;

    /// <summary>As much of it as the model needs: 0.3 seconds.</summary>
    private const int NoiseFrames = 30;

    // ── What the live effect has heard ──

    /// <summary>
    /// A model that has heard clean speech, or digital silence, takes what the radio
    /// gives it afterwards for noise and cuts the voice. So the
    /// effect that goes live is not the one the delay was measured on, and has heard only
    /// quiet noise. None of that is heard, at any strength.
    /// </summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(700, 1)]
    [InlineData(960, 2)]
    public void The_effect_that_goes_live_has_heard_no_speech_and_no_silence(int own, int behind)
    {
        (_afx.Delay, _afx.Memory) = (own, 960);
        using var engine = Make(strength: 0, wait: true, behind: behind);
        Assert.True(engine.IsAvailable, engine.UnavailabilityDetail);
        var live = _afx.EffectsInOrder[^1];
        Assert.Equal(NoiseFrames, live.Fed.Count);
        Assert.All(live.Fed, f => Assert.True(IsTheNoise(f)));
        // Positive control: the one the delay was measured on did hear speech, and it is gone.
        var measured = _afx.EffectsInOrder[0];
        Assert.Contains(measured.Fed, f => f.Any(v => Math.Abs(v) > 0.1f));
        Assert.True(measured.Destroyed);
        Assert.Equal((1, 2, 0), (_afx.Alive, _afx.Created, _afx.Silences));
        Assert.Equal(behind * Frame + own, engine.LatencySamples);

        // And with silence given to it, nothing at all comes out, though the model has some of it to give.
        float most = 0;
        _afx.Rewrite = frame => most = Math.Max(most, frame.Max(Math.Abs));
        var output = new float[Frame];
        for (int i = 0; i < 40; i++)
        {
            Assert.True(engine.ProcessFrame(new float[Frame], output));
            Assert.All(output, v => Assert.Equal(0, v));
        }
        Assert.True(most > 0.0004f, "the model gave none of the noise, so there was nothing to keep back: " + most);
    }

    /// <summary>
    /// From the plain signal to the cleaned one there is no step: over one frame the one
    /// goes and the other comes, on receive and on transmit, at a start and after a reset,
    /// with nothing late.
    /// </summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(700, 1)]
    [InlineData(100, 2)]
    [InlineData(960, 2)]
    public void The_plain_signal_goes_over_into_the_cleaned_one_without_a_step(int own, int behind)
    {
        _afx.Delay = own;
        using var engine = Make(strength: 1, wait: true, behind: behind);
        var input = Enumerable.Repeat(0.5f, Frame).ToArray();
        var output = new float[Frame];
        var heard = new List<float>();
        for (int again = 0; again < 3; again++)
        {
            heard.Clear();
            for (int i = 0; i < 30; i++)
            {
                Assert.True(engine.ProcessFrame(input, output), "frame " + i + " was late");
                heard.AddRange(output);
            }
            int begins = heard.FindIndex(v => v != 0);
            Assert.Equal(behind * Frame + own, begins);     // the delay it reports
            var signal = heard.Skip(begins).ToArray();
            Assert.Equal(0.5f, signal[0], 6);               // plain at first, and half of it once the model has it
            Assert.Equal(0.25f, signal[^1], 6);
            for (int i = 1; i < signal.Length; i++)
                Assert.True(Math.Abs(signal[i] - signal[i - 1]) < 0.001f, $"a step from {signal[i - 1]} to {signal[i]}, {i} samples after the signal began");
            engine.Reset();
        }
    }

    /// <summary>The same after a reset, and after the effect was built again: quiet noise and never silence goes through the model, and none of it is heard.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nor_has_it_after_a_reset_or_a_graphics_fault(bool fault)
    {
        _afx.Memory = 960;
        using var engine = Make(strength: 0, wait: true);
        var output = new float[Frame];
        var loud = Enumerable.Repeat(0.5f, Frame).ToArray();
        // An answer is to a frame before, so the last one may still be with the worker.
        void Settle() => PretendNvidiaRuntime.Until(() => engine.CaughtUpForTest, "the last frame to be run");
        for (int i = 0; i < 20; i++) engine.ProcessFrame(loud, output);
        Settle();
        int delay = engine.LatencySamples, already = _afx.EffectsInOrder[^1].Fed.Count, created = _afx.Created;
        if (fault) { int at = _afx.Runs + 1; _afx.OnRun = n => n == at ? NvidiaAfxApi.GraphicsFault : 0; engine.ProcessFrame(loud, output); already = 0; }
        else engine.Reset();
        for (int i = 0; i < 10; i++) engine.ProcessFrame(loud, output);
        Settle();
        var live = _afx.EffectsInOrder[^1];
        var fed = live.Fed.Skip(already).ToArray();
        int noise = fed.TakeWhile(IsTheNoise).Count();
        Assert.Equal(NoiseFrames, noise);
        Assert.All(fed.Skip(noise), f => Assert.Equal(0.5f, f[0]));
        Assert.Equal(0, _afx.Silences);
        Assert.Equal(created + (fault ? 1 : 0), _afx.Created);
        Assert.Equal(delay, engine.LatencySamples);
        for (int i = 0; i < 20; i++) engine.ProcessFrame(loud, output);
        Assert.All(output, v => Assert.Equal(0.5f + 0.5f * PretendNvidiaRuntime.Faintness, v, 5));
    }

    /// <summary>Four fifths, on receive and on transmit, for an engine nobody has set. Its delay is measured at full strength all the same.</summary>
    [Fact]
    public void Nobody_having_set_it_the_strength_is_four_fifths()
    {
        Assert.Equal(0.8, Assert.Single(NvidiaNoiseEngine.SettingDescriptors).Default.Number);
        var given = new List<float>();
        using var engine = Make(wait: true);
        Assert.Equal(0.8, engine.GetSetting(NvidiaNoiseEngine.StrengthSetting).Number);
        Assert.Equal((1f, 0.8f), (_afx.EffectsInOrder[0].Strength, _afx.EffectsInOrder[^1].Strength));
        using var set = Make(strength: 1, wait: true);
        Assert.Equal(1f, _afx.EffectsInOrder[^1].Strength);
    }

    // ── Health ──

    [Theory]
    [InlineData(0, 1)]
    [InlineData(700, 1)]
    [InlineData(1234, 1)]
    [InlineData(700, 3)]
    [InlineData(700, 2, 960)]
    [InlineData(0, 1, 960)]
    public void An_answer_is_its_own_frame_processed_at_exactly_the_delay_it_reports(int own, int behind, int memory = 0)
    {
        (_afx.Delay, _afx.Memory) = (own, memory);
        using var engine = Make(strength: 1, wait: true, behind: behind);
        Assert.True(engine.IsAvailable, engine.UnavailabilityDetail);
        Assert.Equal(behind * Frame + own, engine.LatencySamples);
        var input = Noise(200 * Frame);
        var output = new float[input.Length];
        for (int at = 0; at < input.Length; at += Frame)
            Assert.True(engine.ProcessFrame(input.AsSpan(at, Frame), output.AsSpan(at, Frame)), "frame " + at / Frame + " was late");
        int late = engine.LatencySamples;
        for (int i = 0; i < output.Length; i++)
        {
            float remembered = memory == 0 || i < late + memory ? 0 : PretendNvidiaRuntime.Faintness * input[i - late - memory];
            // Of the speech its delay was measured with nothing is left, not even faintly.
            float wet = Wet(i / Frame - behind - PlainAtFirst(own), i % Frame);
            Assert.Equal(i < late ? 0 : (1 - wet) * input[i - late] + wet * (input[i - late] + remembered) * 0.5f, output[i], 1e-6f);
        }
    }

    [Fact]
    public void In_a_bank_the_unprocessed_signal_lines_up_with_the_processed_one_and_the_first_frame_is_not_late()
    {
        using var bank = new PerChannelDenoiserBank(() => Make(strength: 0, wait: true), 2);
        var audio = Noise(100 * Frame * 2);
        var removed = audio.ToArray();
        bank.ListenToRemoved = true; // unprocessed less processed: strength 0 takes nothing out, so lined up it is silence
        for (int at = 0; at < removed.Length; at += Frame * 2) bank.Process(removed.AsSpan(at, Frame * 2), 1);
        Assert.All(removed, v => Assert.Equal(0, v, 6));
        Assert.Equal(0, bank.LateFrames);
        Assert.Equal(0, bank.FallbackFrames);
        Assert.Equal(200, bank.EngineFrames);
        Assert.Equal(Frame + _afx.Delay, bank.EngineLatencySamples);
        Assert.Equal(2, _afx.Alive); // one effect per channel
    }

    [Fact]
    public void Everything_the_runtime_is_asked_comes_from_one_thread_that_is_not_the_callers()
    {
        using (var engine = Make(wait: true))
        {
            var a = new float[Frame];
            for (int i = 0; i < 20; i++) engine.ProcessFrame(a, a.ToArray());
            engine.Reset();
            engine.TrySetSetting(NvidiaNoiseEngine.StrengthSetting, new(0.5));
            for (int i = 0; i < 20; i++) engine.ProcessFrame(a, a.ToArray());
        }
        PretendNvidiaRuntime.Until(() => _afx.Alive == 0, "the effect to be destroyed");
        Assert.Single(_afx.Threads);
        Assert.DoesNotContain(Environment.CurrentManagedThreadId, _afx.Threads.Keys);
        Assert.Equal(0, _afx.UnknownEffect);
        Assert.Contains("create denoiser", _afx.Calls);
        Assert.Contains("model_path=" + NvidiaRuntime.ModelPathIn(PretendNvidiaEnvironment.Folder), _afx.Calls);
        Assert.Contains("use_default_gpu=1", _afx.Calls);
    }

    [Fact]
    public void The_strength_is_given_before_the_next_frame_and_only_when_it_changes()
    {
        using var engine = Make(strength: 0, wait: true);
        int Given() { lock (_afx.Calls) return _afx.Calls.Count(c => c.StartsWith("intensity_ratio", StringComparison.Ordinal)); }
        Assert.Equal(0, _afx.EffectsInOrder[^1].Strength);    // built at the strength it was given, though its delay is measured at full
        int given = Given();
        var ones = Enumerable.Repeat(0.5f, Frame).ToArray();
        var output = new float[Frame];
        for (int i = 0; i < 10; i++) engine.ProcessFrame(ones, output);
        Assert.Equal(given, Given());
        Assert.Equal(0.5f, output[^1], 6);                  // 0 leaves the audio alone
        Assert.True(engine.TrySetSetting(NvidiaNoiseEngine.StrengthSetting, new(1)));
        Assert.Equal(1, engine.GetSetting(NvidiaNoiseEngine.StrengthSetting).Number);
        for (int i = 0; i < 10; i++) engine.ProcessFrame(ones, output);
        Assert.Equal(given + 1, Given());
        Assert.Equal(0.25f, output[^1], 6);
        Assert.False(engine.TrySetSetting(NvidiaNoiseEngine.StrengthSetting, new(1.5)));
        Assert.False(engine.TrySetSetting("other", new(1)));
        Assert.Equal(1, engine.GetSetting(NvidiaNoiseEngine.StrengthSetting).Number);
    }

    /// <summary>
    /// The runtime's own reset is never used (it is faulty): quiet noise goes through the
    /// model instead. Nothing of the sound before is left, not even faintly, and
    /// the delay is the one there was, however often it is done.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(480)]
    [InlineData(700)]
    [InlineData(1234)]
    public void After_each_of_many_resets_it_starts_again_from_silence_at_the_same_delay(int own)
    {
        (_afx.Delay, _afx.Memory) = (own, 960);
        using var engine = Make(strength: 0, wait: true);
        var audio = new Timeline(engine, _afx.Memory);
        int delay = engine.LatencySamples;
        for (int i = 0; i < 10; i++)
        {
            audio.On(20);
            audio.Reset();
        }
        audio.On(20);
        Assert.Equal(0, audio.Late);
        Assert.Equal(delay, engine.LatencySamples);
    }

    [Fact]
    public void The_functions_it_may_call_do_not_include_the_runtimes_reset()
    {
        Assert.DoesNotContain(typeof(NvidiaAfxApi).GetProperties(), p => p.Name.Contains("Reset", StringComparison.OrdinalIgnoreCase));
        string source = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "JJFlexWpf", "NvidiaAfxApi.cs"));
        Assert.Contains("\"NvAFX_Run\"", source); // positive control: this is where the names are bound
        Assert.DoesNotContain("\"NvAFX_Reset\"", source);
    }

    [Fact]
    public void After_a_reset_nothing_from_before_it_comes_out_and_the_next_frame_has_silence_before_it()
    {
        _afx.Delay = 0;
        using var engine = Make(strength: 0, wait: true);
        var loud = Enumerable.Repeat(0.9f, Frame).ToArray();
        var quiet = Enumerable.Repeat(0.1f, Frame).ToArray();
        var output = new float[Frame];
        for (int i = 0; i < 10; i++) engine.ProcessFrame(loud, output);
        Assert.Equal(0.9f, output[0], 6);                   // positive control: the loud frames were coming out
        int runs = _afx.Runs;
        engine.Reset();
        Assert.True(engine.ProcessFrame(quiet, output));
        Assert.All(output, v => Assert.Equal(0, v));        // as a new engine: silence first, not the last loud frame
        Assert.True(engine.ProcessFrame(quiet, output));
        Assert.All(output, v => Assert.Equal(0.1f, v, 6));
        PretendNvidiaRuntime.Until(() => engine.CaughtUpForTest, "both frames to be run");
        int once = _afx.Runs - runs - 2;
        Assert.True(once > 0);
        for (int i = 0; i < 10; i++) engine.ProcessFrame(quiet, output);
        PretendNvidiaRuntime.Until(() => engine.CaughtUpForTest, "the frames to be run");
        Assert.Equal(once, _afx.Runs - runs - 12);          // once, not before every frame
    }

    // ── The audio thread ──

    [Fact]
    public void A_frame_costs_the_audio_thread_no_memory_in_health_or_late()
    {
        using var engine = Make();
        var input = Noise(Frame);
        var output = new float[Frame];
        for (int i = 0; i < 50; i++) { engine.ProcessFrame(input, output); Thread.Sleep(1); } // warm: every path compiled
        int answered = 0, late = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20_000; i++)
        {
            if (engine.ProcessFrame(input, output)) answered++; else late++;
            if (i % 100 == 0) engine.TrySetSetting(NvidiaNoiseEngine.StrengthSetting, new(i % 200 == 0 ? 0.5 : 1));
            if (i % 500 == 0) { engine.Reset(); Thread.Sleep(1); }
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(answered > 0 && late > 0, $"both cases have to be in it: {answered} answered, {late} late");
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void With_a_frame_that_never_returns_the_audio_thread_never_waits_and_the_engine_gives_up_once()
    {
        using var stuck = new ManualResetEventSlim();
        using var writer = new SettledOffAudioWriter();
        var engine = Make(limits: Short, events: writer);
        var input = Noise(Frame);
        var output = new float[Frame];
        int built = _afx.Runs;
        _afx.OnRun = _ => { stuck.Wait(); return 0; };
        try
        {
            Assert.True(engine.ProcessFrame(input, output)); // the silence put in while it was built
            PretendNvidiaRuntime.Until(() => _afx.Runs > built, "the worker to be inside the frame");
            // Two thousand frames against a worker that is stuck, in the time one call may take:
            // a caller that waited even a millisecond for each could not do it.
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < 2000; i++)
            {
                Assert.False(engine.ProcessFrame(input, output));
                if (clock.ElapsedMilliseconds > 1500) Assert.Fail("frame " + i + " came after " + clock.ElapsedMilliseconds + " ms");
            }
            Assert.True(engine.IsAvailable);
            PretendNvidiaRuntime.Until(() => { writer.Settle(); return !engine.IsAvailable; }, "the engine to give up");
            Assert.True(engine.GaveUp);
            Assert.Equal(Unavailability.InitFailed, engine.Unavailability);
            Assert.Equal(Unavailability.InitFailed, _runtime.Probe());
            Assert.False(engine.ProcessFrame(input, output));
            engine.Dispose();                                 // returns, and leaves the stuck effect alone
            Assert.Equal(1, _afx.Alive);
        }
        finally { stuck.Set(); }
        PretendNvidiaRuntime.Until(() => _afx.Alive == 0, "the effect to be destroyed once the call came back");
        Assert.Equal(2, _afx.Destroyed);                      // and the one its delay was measured on
        Assert.Equal(0, _afx.DestroyedTwice);
    }

    /// <summary>
    /// One frame is held up and the frames behind it come back in time to be used:
    /// some are late, none is missing, and the model is not made to forget.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(700)]
    public void A_short_hold_up_makes_some_frames_late_and_leaves_no_hole(int own)
    {
        _afx.Delay = own;
        using var stuck = new ManualResetEventSlim();
        using var engine = Make(strength: 0);
        var audio = new Timeline(engine);
        audio.On(10);
        int silences = _afx.Silences, hold = _afx.Runs + 1;
        _afx.OnRun = n => { if (n >= hold) stuck.Wait(); return 0; };
        int late = audio.Late;
        for (int i = 0; i < 30; i++) audio.Next();
        Assert.True(audio.Late > late + 20);
        stuck.Set();
        audio.On(50);
        Assert.Equal(silences, _afx.Silences);
    }

    /// <summary>
    /// Held up for longer than there are places: frames are lost, and the model still
    /// holds sound from before them, and a trace of what was two frames earlier. Nothing
    /// it says is used until all of that has been pushed out by frames from after the hole.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(480)]
    [InlineData(700)]
    [InlineData(1234)]
    public void After_a_hole_in_the_frames_no_answer_carries_sound_from_before_it(int own)
    {
        (_afx.Delay, _afx.Memory) = (own, 960);
        using var stuck = new ManualResetEventSlim();
        using var engine = Make(strength: 0);
        var audio = new Timeline(engine, _afx.Memory);
        int start = _afx.Runs;
        audio.On(10);
        PretendNvidiaRuntime.Until(() => _afx.Runs == start + audio.Answers + audio.Late, "every frame to be run");
        int built = _afx.Runs, silences = _afx.Silences;
        _afx.OnRun = n => { if (n > built) stuck.Wait(); return 0; };
        for (int i = 0; i < 100; i++) audio.Next();
        stuck.Set();
        PretendNvidiaRuntime.Until(() => _afx.Runs == built + NvidiaNoiseEngine.Places, "the frames that found a place to be run");
        int late = audio.Late;
        audio.On(50);
        Assert.True(audio.Late >= late + (own + Frame - 1) / Frame + 2, "it was used before it was filled");
        Assert.Equal(silences, _afx.Silences);                  // the frames after the hole do it, nothing else is run
    }

    /// <summary>
    /// Switched off and on again: the model still remembers a trace of what it was
    /// given before, for longer than its delay. None of it is heard; for as long as
    /// it may be there the unprocessed signal is, at the same delay, and no frame is late.
    /// </summary>
    [Theory]
    [InlineData(100, 1)]
    [InlineData(700, 1)]
    [InlineData(100, 2)]
    [InlineData(960, 2)]
    public void In_a_bank_nothing_from_before_a_stop_is_heard_after_it_however_long_the_model_remembers(int own, int behind)
    {
        var card = new PretendNvidiaRuntime { Delay = own, Memory = 2 * Frame };
        using var bank = new PerChannelDenoiserBank(() => new NvidiaNoiseEngine(card.Computer(out _), Full, new() { WaitForAnswers = true, FramesBehind = behind }), 1);
        int delay = behind * Frame + own;
        var buffer = new float[Frame];
        void Play(int frames, float level) { for (int b = 0; b < frames; b++) { Array.Fill(buffer, level); bank.Process(buffer, 1f); } }
        Play(20, 0.5f);
        Assert.Equal(0.25f + 0.25f * PretendNvidiaRuntime.Faintness, buffer[^1], 5);     // positive control: the model's trace is in what is heard
        for (int again = 0; again < 3; again++)
        {
            bank.ClearCarry();
            // Silence first: anything at all is from before the stop.
            for (int b = 0; b < 12; b++) { Play(1, 0); Assert.All(buffer, x => Assert.Equal(0, x)); }
            Play(20, 0.5f);
            bank.ClearCarry();
            // And with sound at once, as when the key is pressed at once: it starts at the same delay.
            var heard = new List<float>();
            for (int b = 0; b < 12; b++) { Play(1, 0.3f); heard.AddRange(buffer); }
            Assert.All(heard.Take(delay), x => Assert.Equal(0, x));
            Assert.All(heard.Skip(delay).Take(Frame), x => Assert.Equal(0.3f, x, 5));
            Assert.Equal(0.15f + 0.15f * PretendNvidiaRuntime.Faintness, heard[^1], 5);  // and is cleaned again
            Play(20, 0.5f);
        }
        Assert.Equal((delay, 0L, 0L), (bank.LatencySamples, bank.LateFrames, bank.FallbackFrames));
    }

    /// <summary>
    /// The same when the bank latches after the stop: while it is latched the engine is
    /// given nothing, so the old sound is still in it when it runs again, however long
    /// that was, and still none of it is heard.
    /// </summary>
    [Theory]
    [InlineData(100, 1, 2)]
    [InlineData(100, 2, 30)]
    [InlineData(960, 2, 2)]
    [InlineData(960, 2, 4)]
    [InlineData(700, 1, 30)]
    public void In_a_bank_nothing_from_before_a_stop_is_heard_after_a_latch_either(int own, int behind, int latched)
    {
        var card = new PretendNvidiaRuntime { Delay = own, Memory = 2 * Frame };
        using var stuck = new ManualResetEventSlim(true);
        card.OnRun = _ => { stuck.Wait(); return 0; };
        NvidiaNoiseEngine engine = null!;
        using var bank = new PerChannelDenoiserBank(() => engine = new NvidiaNoiseEngine(card.Computer(out _), Full, new() { FramesBehind = behind }), 1) { LatchFallback = true };
        var buffer = new float[Frame];
        void Play(float level)
        {
            Array.Fill(buffer, level);
            bank.Process(buffer, 1f);
            if (stuck.IsSet) PretendNvidiaRuntime.Until(() => engine.CaughtUpForTest, "the card to answer");
        }
        for (int b = 0; b < 20; b++) Play(0.5f);
        Assert.Equal(0.25f + 0.25f * PretendNvidiaRuntime.Faintness, buffer[^1], 5);     // positive control: it is full of the old sound
        Assert.False(bank.Latched);

        bank.ClearCarry();
        stuck.Reset();
        for (int b = 0; !bank.Latched; b++) { Assert.True(b < 10); Play(0); Assert.All(buffer, x => Assert.Equal(0, x)); }
        long before = bank.LatchedFrames;
        for (int b = 0; b < latched; b++) { Play(0); Assert.All(buffer, x => Assert.Equal(0, x)); }
        Assert.Equal(latched, bank.LatchedFrames - before);              // positive control: frames the engine never saw
        stuck.Set();
        PretendNvidiaRuntime.Until(() => engine.CaughtUpForTest, "the card to answer");
        bank.ReleaseLatch();
        for (int b = 0; b < 20; b++) { Play(0); Assert.All(buffer, x => Assert.Equal(0, x)); }

        for (int b = 0; b < 20; b++) Play(0.5f);
        Assert.Equal(0.25f + 0.25f * PretendNvidiaRuntime.Faintness, buffer[^1], 5);     // and it cleans again, at its delay
        Assert.Equal((behind * Frame + own, 0L, false), (bank.LatencySamples, bank.FallbackFrames, bank.Latched));
    }

    /// <summary>What is heard over a hole is the plain signal at the delay the engine had, so nothing moves in time and nothing is missing.</summary>
    [Fact]
    public void In_a_bank_a_hole_is_filled_with_the_unprocessed_signal_at_the_same_delay()
    {
        using var stuck = new ManualResetEventSlim();
        NvidiaNoiseEngine engine = null!;
        using var bank = new PerChannelDenoiserBank(() => engine = Make(strength: 0), 1);
        int delay = bank.LatencySamples;
        var given = new List<float>();
        void Play(int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                var audio = Noise(Frame, given.Count);
                given.AddRange(audio);
                bank.Process(audio, 1);
                Thread.Sleep(1);
                for (int i = 0; i < Frame; i++)
                {
                    int from = given.Count - Frame + i - delay;
                    if (from >= 0) Assert.Equal(given[from], audio[i], 5);
                }
            }
        }
        Play(20);
        int hold = _afx.Runs + 1;
        _afx.OnRun = n => { if (n >= hold) stuck.Wait(); return 0; };
        Play(100);
        long late = bank.LateFrames;
        Assert.True(late > 80, late + " late");
        stuck.Set();
        PretendNvidiaRuntime.Until(() => { Play(1); return bank.EngineFrames - bank.LateFrames > 60; }, "it to answer again");
        Assert.Equal(delay, bank.LatencySamples);
        Assert.Equal(0, bank.FallbackFrames);
    }

    /// <summary>A frame lost to a graphics fault is a hole too, and the new effect knows nothing of what came before it.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(480)]
    [InlineData(700)]
    [InlineData(1234)]
    public void After_the_effect_is_built_again_no_answer_is_given_before_it_has_been_filled(int own)
    {
        _afx.Delay = own;
        using var engine = Make(strength: 0, wait: true);
        var audio = new Timeline(engine);
        audio.On(10);
        int fault = _afx.Runs + 5;
        _afx.OnRun = n => n == fault ? NvidiaAfxApi.GraphicsFault : 0;
        audio.On(50);
        Assert.Equal((3, 1), (_afx.Created, _afx.Alive));
        Assert.Equal(1 + PlainAtFirst(own), audio.Late); // the lost frame, and as many as it takes until the noise it was woken with is gone
    }

    [Theory]
    [InlineData(0)]
    [InlineData(960)]
    public void An_answer_that_comes_too_late_is_thrown_away_and_the_next_ones_are_still_the_right_frames(int own)
    {
        _afx.Delay = own;
        int behind = 1 + own / Frame;
        using var stuck = new ManualResetEventSlim();
        using var engine = Make(strength: 0);
        int hold = _afx.Runs + 5;
        _afx.OnRun = n => { if (n == hold) stuck.Wait(); return 0; };
        var output = new float[Frame];
        var frame = new float[Frame];
        var answers = new List<(int Given, float Got)>();
        bool Next(int n)
        {
            Array.Fill(frame, (n + 1) / 4096f);
            bool there = engine.ProcessFrame(frame, output);
            if (there) answers.Add((n, output[0]));
            return there;
        }
        int next = 0;
        for (; next < 4; next++) { Next(next); Thread.Sleep(5); }
        // Far more than there are places for, while the fifth frame is held up.
        int late = 0;
        for (; next < 300; next++) if (!Next(next)) late++;
        Assert.True(late > 250, late + " late");
        stuck.Set();
        int before = answers.Count;
        long due = Environment.TickCount64 + 20_000;
        for (; answers.Count < before + 200 && Environment.TickCount64 < due; next++) { Next(next); Thread.Sleep(1); }
        Assert.True(answers.Count >= before + 200, "it did not come back");
        // Every answer ever given was of the frame its delay says.
        Assert.All(answers.Where(a => a.Given > 0), a => Assert.Equal(Math.Max(0, a.Given + 1 - behind) / 4096f, a.Got, 6));
    }

    // ── Building and ending ──

    /// <summary>
    /// The runtime refuses the model and then never comes back from destroying the
    /// effect. Whoever is waiting for the engine is told that it failed; only the
    /// engine's own thread waits.
    /// </summary>
    [Theory]
    [InlineData(300)]
    [InlineData(20_000)]
    public void A_start_that_failed_is_told_at_once_though_destroying_its_effect_never_returns(int limit)
    {
        using var destroying = new ManualResetEventSlim();
        using var let = new ManualResetEventSlim();
        _afx.OnLoad = () => 8;
        _afx.OnDestroy = () => { destroying.Set(); let.Wait(); return 0; };
        try
        {
            var made = Task.Factory.StartNew(() => Make(limits: new NvidiaLimits(TimeSpan.FromMilliseconds(limit), TimeSpan.FromMilliseconds(limit))), TaskCreationOptions.LongRunning);
            Assert.True(destroying.Wait(20_000));
            Assert.True(made.Wait(1500), "whoever built it is still waiting");
            using var engine = made.Result;
            Assert.False(engine.IsAvailable);
            Assert.True(engine.GaveUp);
            Assert.Equal(Unavailability.InitFailed, engine.Unavailability);
            Assert.Contains("status 8", engine.UnavailabilityDetail);
        }
        finally { let.Set(); }
        PretendNvidiaRuntime.Until(() => _afx.Alive == 0, "the effect to be destroyed");
    }

    /// <summary>
    /// The other channel's engine failed while this one was being built, so this
    /// one running makes the computer be looked at again; and the looking hangs.
    /// </summary>
    [Fact]
    public void An_engine_that_runs_is_ready_though_the_look_at_the_computer_never_ends()
    {
        using var looking = new ManualResetEventSlim();
        _afx.OnLoad = () =>
        {
            _computer.OnLook = () => looking.Wait();
            _runtime.NoteFailure(Unavailability.InitFailed, "the other channel's");
            return 0;
        };
        try
        {
            var made = Task.Factory.StartNew(() => Make(), TaskCreationOptions.LongRunning);
            Assert.True(made.Wait(3000), "whoever built it is still waiting");
            using var engine = made.Result;
            Assert.True(engine.IsAvailable, engine.UnavailabilityDetail);
            FeedUntil(engine, () => _runtime.Probe() == Unavailability.None, "the failure to be over");
            var a = new float[Frame];
            PretendNvidiaRuntime.Until(() => { Thread.Sleep(2); return engine.ProcessFrame(a, new float[Frame]); }, "an answer");
        }
        finally { looking.Set(); }
    }

    /// <summary>
    /// The thread that notices a call that never returned is shared by every sound
    /// in the app: it marks the engine and goes on, and somebody else looks at the
    /// computer.
    /// </summary>
    [Fact]
    public void The_off_audio_writer_marks_a_stuck_engine_and_never_looks_at_the_computer()
    {
        using var stuck = new ManualResetEventSlim();
        using var looking = new ManualResetEventSlim();
        using var writer = new SettledOffAudioWriter();
        var lookers = new System.Collections.Concurrent.ConcurrentQueue<int>();
        using var engine = Make(limits: Short, events: writer);
        _afx.OnRun = _ => { stuck.Wait(); return 0; };
        _computer.OnLook = () => { lookers.Enqueue(Environment.CurrentManagedThreadId); looking.Wait(); };
        try
        {
            var a = new float[Frame];
            int built = _afx.Runs;
            PretendNvidiaRuntime.Until(() => { engine.ProcessFrame(a, a.ToArray()); return _afx.Runs > built; }, "the worker to be inside the frame");
            Thread.Sleep(400);                                    // past the time one call may take
            var pass = Task.Factory.StartNew(writer.Settle, TaskCreationOptions.LongRunning);
            Assert.True(pass.Wait(5000), "the writer is waiting for the look");
            Assert.True(engine.GaveUp);
            Assert.False(engine.IsAvailable);
            Assert.Equal(Unavailability.InitFailed, _runtime.Probe());
            PretendNvidiaRuntime.Until(() => !lookers.IsEmpty, "the look to begin"); // positive control: there is one
            Assert.DoesNotContain(writer.ThreadId, lookers);
        }
        finally { looking.Set(); stuck.Set(); }
    }

    /// <summary>
    /// The engine fails, and writing down why for the whole app is held up for as long
    /// as the test likes, by whoever holds the runtime's lock. The engine handed over
    /// says itself that it has given up, and why; it is never one that neither runs
    /// nor has given up.
    /// </summary>
    [Fact]
    public void An_engine_says_that_it_gave_up_and_why_before_anything_that_can_be_held_up()
    {
        object gate = typeof(NvidiaRuntime).GetField("_state", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(_runtime)!;
        using var held = new ManualResetEventSlim();
        using var let = new ManualResetEventSlim();
        Task? holder = null;
        _afx.OnLoad = () =>
        {
            holder = Task.Factory.StartNew(() => { lock (gate) { held.Set(); let.Wait(); } }, TaskCreationOptions.LongRunning);
            held.Wait();
            return NvidiaAfxApi.CardNotSupported;
        };
        try
        {
            var made = Task.Factory.StartNew(() => Make(limits: new NvidiaLimits(TimeSpan.FromMilliseconds(400), TimeSpan.FromSeconds(1))), TaskCreationOptions.LongRunning);
            Assert.True(made.Wait(20_000), "whoever built it is still waiting");
            using var engine = made.Result;
            Assert.True(engine.GaveUp);
            Assert.False(engine.IsAvailable);
            Assert.Equal(Unavailability.GpuTooOld, engine.Unavailability);
            Assert.Contains("status 11", engine.UnavailabilityDetail);
        }
        finally { let.Set(); }
        holder!.Wait();
        PretendNvidiaRuntime.Until(() => _runtime.Probe() == Unavailability.GpuTooOld, "the reason to be written down");
    }

    private static string RepoRoot()
    {
        var folder = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !System.IO.File.Exists(System.IO.Path.Combine(folder.FullName, "JJFlexRadio.sln"))) folder = folder.Parent;
        return folder?.FullName ?? throw new System.IO.DirectoryNotFoundException("the repository");
    }

    [Fact]
    public void A_load_that_is_too_slow_is_given_up_and_its_effect_destroyed_once_when_it_returns()
    {
        using var slow = new ManualResetEventSlim();
        _afx.OnLoad = () => { slow.Wait(); return 0; };
        var clock = Stopwatch.StartNew();
        var engine = Make(limits: new NvidiaLimits(TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1)));
        Assert.False(engine.IsAvailable);
        Assert.True(engine.GaveUp);
        Assert.Equal(Unavailability.InitFailed, engine.Unavailability);
        Assert.Equal(0, engine.LatencySamples);
        Assert.True(clock.ElapsedMilliseconds < 15_000);
        engine.Dispose();
        Assert.Equal(0, _afx.Destroyed);
        slow.Set();
        PretendNvidiaRuntime.Until(() => _afx.Destroyed > 0, "the late effect to be destroyed");
        Thread.Sleep(50);
        Assert.Equal(1, _afx.Destroyed);
        Assert.Equal(0, _afx.Runs);                          // nothing more was asked of it
    }

    [Fact]
    public void Dispose_while_the_effect_is_being_loaded_again_returns_at_once_and_destroys_each_effect_once()
    {
        using var slow = new ManualResetEventSlim();
        using var loading = new ManualResetEventSlim();
        var engine = Make();
        _afx.OnLoad = () => { loading.Set(); slow.Wait(); return 0; };
        int fault = _afx.Runs + 1;
        _afx.OnRun = n => n == fault ? NvidiaAfxApi.GraphicsFault : 0;
        var a = new float[Frame];
        engine.ProcessFrame(a, a.ToArray());
        Assert.True(loading.Wait(20_000));
        var clock = Stopwatch.StartNew();
        engine.Dispose();
        engine.Dispose();
        Assert.True(clock.ElapsedMilliseconds < 1000);
        Assert.Equal(1, _afx.Alive);                         // the one being loaded
        slow.Set();
        PretendNvidiaRuntime.Until(() => _afx.Alive == 0, "the second effect to be destroyed");
        Assert.Equal(3, _afx.Created);                       // one for measuring, one that ran, one after the fault
        Assert.Equal(3, _afx.Destroyed);
        Assert.Equal(0, _afx.DestroyedTwice);
        Assert.Equal(Unavailability.None, _runtime.Probe()); // ending it is not a failure
    }

    [Theory]
    [InlineData(11, Unavailability.GpuTooOld)]
    [InlineData(12, Unavailability.NoSupportedGpu)]
    [InlineData(8, Unavailability.InitFailed)]
    [InlineData(10, Unavailability.InitFailed)]
    public void A_load_that_is_refused_gives_the_true_reason_and_leaves_nothing_behind(int status, Unavailability reason)
    {
        _afx.OnLoad = () => status;
        using var engine = Make();
        Assert.False(engine.IsAvailable);
        Assert.Equal(reason, engine.Unavailability);
        Assert.Equal(reason, _runtime.Probe());
        Assert.Contains("status " + status, engine.UnavailabilityDetail);
        PretendNvidiaRuntime.Until(() => _afx.Alive == 0, "the refused effect to be destroyed");
        Assert.Equal(1, _afx.Destroyed);
    }

    /// <summary>The same when it is the second load, of the effect that would go live, that is refused.</summary>
    [Theory]
    [InlineData(11, Unavailability.GpuTooOld)]
    [InlineData(12, Unavailability.NoSupportedGpu)]
    [InlineData(8, Unavailability.InitFailed)]
    public void A_refusal_of_the_effect_that_would_go_live_gives_the_true_reason_too(int status, Unavailability reason)
    {
        _afx.OnLoad = () => _afx.Loads == 2 ? status : 0;
        using var engine = Make();
        Assert.False(engine.IsAvailable);
        Assert.Equal(reason, engine.Unavailability);
        PretendNvidiaRuntime.Until(() => _afx.Alive == 0, "both effects to be destroyed");
        Assert.Equal((2, 0), (_afx.Destroyed, _afx.DestroyedTwice));
    }

    /// <summary>
    /// The effect the delay was measured on cannot be destroyed: no second one is made,
    /// the reason is given and logged, and the first is not destroyed again, because nobody
    /// knows what became of it.
    /// </summary>
    [Fact]
    public void When_the_measured_effect_cannot_be_destroyed_no_second_one_is_made()
    {
        int asked = 0;
        _afx.OnDestroy = () => { asked++; return 7; };
        using var trace = new HelperTestRig.TraceCapture();
        using (var engine = Make())
        {
            Assert.False(engine.IsAvailable);
            Assert.True(engine.GaveUp);
            Assert.Equal(Unavailability.InitFailed, engine.Unavailability);
            Assert.Contains("destroying", engine.UnavailabilityDetail, StringComparison.Ordinal);
            Assert.Contains("status 7", engine.UnavailabilityDetail, StringComparison.Ordinal);
            Assert.Equal(Unavailability.InitFailed, _runtime.Probe());
        }
        PretendNvidiaRuntime.Until(() => trace.Has(l => l.Contains("NvidiaNoiseEngine: gave up", StringComparison.Ordinal) && l.Contains("status 7", StringComparison.Ordinal)), "the log to say why");
        Thread.Sleep(50);
        Assert.Equal((1, 1, 1), (_afx.Created, _afx.Alive, asked));
    }

    [Theory]
    [InlineData(2u, 480u, 48000u)]
    [InlineData(1u, 160u, 48000u)]
    [InlineData(1u, 480u, 16000u)]
    public void Anything_but_one_channel_of_480_samples_at_48_kHz_is_refused(uint channels, uint samples, uint rate)
    {
        (_afx.Channels, _afx.FrameLength, _afx.SampleRate) = (channels, samples, rate);
        using var engine = Make();
        Assert.False(engine.IsAvailable);
        Assert.Equal(Unavailability.InitFailed, engine.Unavailability);
        Assert.Equal(0, _afx.Runs);
    }

    [Fact]
    public void When_its_delay_cannot_be_measured_it_does_not_run()
    {
        _afx.Rewrite = frame => { var other = Noise(frame.Length, 5); Array.Copy(other, frame, frame.Length); };
        using var engine = Make();
        Assert.False(engine.IsAvailable);
        Assert.Equal(Unavailability.InitFailed, engine.Unavailability);
        Assert.Contains("delay", engine.UnavailabilityDetail);
    }

    [Fact]
    public void With_no_runtime_on_the_computer_nothing_is_loaded_or_asked()
    {
        _computer.Files.Clear();
        using var engine = Make();
        Assert.Equal(Unavailability.RuntimeMissing, engine.Unavailability);
        Assert.True(engine.GaveUp);
        Assert.Empty(_afx.Calls);
        Assert.False(engine.ProcessFrame(new float[Frame], new float[Frame]));
    }

    [Fact]
    public void A_library_that_will_not_load_is_a_failed_start()
    {
        _computer.Runtime = null;
        using var engine = Make();
        Assert.Equal(Unavailability.InitFailed, engine.Unavailability);
        Assert.Contains("DllNotFoundException", engine.UnavailabilityDetail);
    }

    // ── Failing while it runs ──

    private static int FeedUntil(NvidiaNoiseEngine engine, Func<bool> done, string what)
    {
        var a = new float[Frame];
        var b = new float[Frame];
        int late = 0;
        PretendNvidiaRuntime.Until(() => { if (!engine.ProcessFrame(a, b)) late++; Thread.Sleep(2); return done(); }, what);
        return late;
    }

    [Fact]
    public void One_graphics_fault_builds_the_effect_again_at_the_strength_in_force_and_a_second_soon_after_is_the_end()
    {
        using var engine = Make(strength: 0.5);
        int fault = _afx.Runs + 5;
        _afx.OnRun = n => n == fault ? NvidiaAfxApi.GraphicsFault : 0;
        FeedUntil(engine, () => _afx.Created == 3 && _afx.Runs > fault + NvidiaNoiseEngine.FramesOfNoise + 20, "the effect to be built again and to run");
        Assert.True(engine.IsAvailable);
        Assert.False(engine.GaveUp);
        Assert.Equal(0.5f, _afx.Effects.Single(e => !e.Destroyed).Strength);
        int second = _afx.Runs + 3;
        _afx.OnRun = n => n == second ? NvidiaAfxApi.GraphicsFault : 0;
        FeedUntil(engine, () => engine.GaveUp, "the engine to give up");
        Assert.Equal(Unavailability.InitFailed, engine.Unavailability);
        Assert.Equal(3, _afx.Created);
    }

    [Fact]
    public void A_fault_that_building_again_does_not_mend_is_a_lost_card_while_Windows_still_lists_it()
    {
        using var engine = Make();
        _afx.OnRun = _ => NvidiaAfxApi.GraphicsFault;
        _afx.OnLoad = () => NvidiaAfxApi.GraphicsFault;
        FeedUntil(engine, () => engine.GaveUp, "the engine to give up");
        Assert.Equal(Unavailability.CardLost, engine.Unavailability);
        Assert.Equal(Unavailability.CardLost, _runtime.Probe());
    }

    [Fact]
    public void A_card_Windows_no_longer_lists_is_no_card()
    {
        using var engine = Make();
        _computer.Adapters = new() { new(PretendNvidiaEnvironment.OtherAdapter, "31.0.101.5590") };
        _afx.OnRun = _ => NvidiaAfxApi.GraphicsFault;
        _afx.OnLoad = () => NvidiaAfxApi.NoSupportedCard;
        FeedUntil(engine, () => engine.GaveUp, "the engine to give up");
        PretendNvidiaRuntime.Until(() => _runtime.Probe() == Unavailability.NoSupportedGpu, "the look to find that there is no card");
    }

    [Fact]
    public void Any_other_bad_status_is_a_failure_with_its_number()
    {
        using var engine = Make();
        _afx.OnRun = _ => 15;
        FeedUntil(engine, () => engine.GaveUp, "the engine to give up");
        Assert.Equal(Unavailability.InitFailed, engine.Unavailability);
        Assert.Contains("status 15", engine.UnavailabilityDetail);
        Assert.Equal(2, _afx.Created);                        // not a graphics fault: nothing is built again
        PretendNvidiaRuntime.Until(() => _afx.Alive == 0, "the effect to be destroyed");
    }

    // ── The delay finder ──

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(481)]
    [InlineData(9600)]
    public void The_delay_is_found_to_the_sample_in_quieter_duller_speech(int delay)
    {
        var speech = NvidiaNoiseEngine.ReferenceSpeech()!;
        Assert.Equal(EngineDelayFinder.SamplesNeeded, speech.Length);
        var output = new float[speech.Length];
        for (int i = delay; i < output.Length; i++) output[i] = speech[i - delay] * 0.3f;
        Assert.Equal(delay, EngineDelayFinder.Find(speech, output));
    }

    [Fact]
    public void The_delay_is_not_guessed_from_silence_another_signal_or_one_that_shifts()
    {
        var speech = NvidiaNoiseEngine.ReferenceSpeech()!;
        Assert.Null(EngineDelayFinder.Find(speech, new float[speech.Length]));
        Assert.Null(EngineDelayFinder.Find(new float[speech.Length], speech));
        Assert.Null(EngineDelayFinder.Find(speech, Noise(speech.Length)));
        Assert.Null(EngineDelayFinder.Find(speech.AsSpan(1), speech.AsSpan(1)));
        var shifts = new float[speech.Length];
        for (int i = 600; i < shifts.Length; i++) shifts[i] = speech[i - (i < EngineDelayFinder.HalfSamples ? 100 : 600)];
        Assert.Null(EngineDelayFinder.Find(speech, shifts));
    }

    // ── Nothing of NVIDIA's ──

    [Fact]
    public void Nothing_of_NVIDIAs_is_loaded_in_a_test_run_and_none_of_its_files_is_in_the_repository()
    {
        using (Make(wait: true)) { }
        using var process = Process.GetCurrentProcess();
        // The graphics driver is not the runtime: Windows loads parts of it, from
        // its own folder, into any program that draws, as other tests here do.
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        var modules = process.Modules.Cast<ProcessModule>()
            .Where(m => !m.FileName.StartsWith(windows, StringComparison.OrdinalIgnoreCase) || !m.ModuleName.StartsWith("nv", StringComparison.OrdinalIgnoreCase)
                || m.ModuleName.Contains("cuda", StringComparison.OrdinalIgnoreCase))
            .Select(m => m.ModuleName).ToList();
        Assert.Contains(modules, m => m.Equals("kernel32.dll", StringComparison.OrdinalIgnoreCase)); // positive control: the list is real
        Assert.DoesNotContain(modules, IsNvidias);
        Assert.DoesNotContain(NativeEngineLibrary.BoundNames, n => n.StartsWith("NvAFX", StringComparison.OrdinalIgnoreCase));

        var files = NvidiaLoaderTests.RepositoryFiles();
        Assert.True(files.Count > 300, files.Count + " files");
        Assert.Contains("JJFlexWpf/NvidiaRuntime.cs", files);
        Assert.DoesNotContain(files, f => IsNvidias(System.IO.Path.GetFileName(f)));
        Assert.True(IsNvidias("NVAudioEffects.dll") && IsNvidias("denoiser_48k.trtpkg") && IsNvidias("nvcuda64.dll"));
    }

    private static bool IsNvidias(string name) =>
        name.EndsWith(".trtpkg", StringComparison.OrdinalIgnoreCase)
        || (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            && (name.StartsWith("nv", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("nvda", StringComparison.OrdinalIgnoreCase) || name.Contains("cuda", StringComparison.OrdinalIgnoreCase)
                || name.Contains("tensorrt", StringComparison.OrdinalIgnoreCase));
}
