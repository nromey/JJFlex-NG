using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using JJFlexWpf.Tests.Infrastructure;
using JJTrace;
using Radios;
using Radios.Speech;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #768, step 3: NVIDIA's timings never reach anything that leaves this
/// computer. Each place that would write one is given a pretend figure nothing
/// else can be equal to, and what it wrote is searched for it. The same is done
/// for another engine every time, and there the figure has to be found, so a
/// search that finds nothing means something.
/// </summary>
public sealed class NvidiaFiguresTests
{
    private const string Id = NvidiaRuntime.EngineId, Other = "rnnoise";
    public NvidiaFiguresTests() => NoiseReductionPerChannelTests.AssertWindowless();

    /// <summary>Everything written to the diagnostic log while it lives, as the log's own file would hold it.</summary>
    private sealed class Log : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), "jjnvlog-" + Guid.NewGuid().ToString("N") + ".txt");
        private readonly bool _was = Tracing.On;
        private readonly TraceLevel _level = Tracing.TheSwitch.Level;
        public Log()
        {
            Assert.Null(TraceCoordinator.CurrentSession);
            Tracing.TraceFile = _path;
            Tracing.TheSwitch.Level = TraceLevel.Verbose;
            Tracing.On = true;
        }
        public string Close()
        {
            Tracing.On = _was;
            Tracing.TheSwitch.Level = _level;
            Tracing.TraceFile = null;
            return File.Exists(_path) ? File.ReadAllText(_path) : "";
        }
        public void Dispose() { Close(); try { File.Delete(_path); } catch (IOException) { } }
    }

    private static string Written(Action write)
    {
        using var log = new Log();
        write();
        return log.Close();
    }

    /// <summary>The same thing written for NVIDIA's engine and for another: the figures are in the other's and in nothing of NVIDIA's.</summary>
    private static void OnlyTheOthersFigures(Func<string, string> written, params string[] figures)
    {
        string other = written(Other), nvidias = written(Id);
        Assert.All(figures, f => Assert.Contains(f, other, StringComparison.Ordinal));   // positive control: the search finds it
        Assert.DoesNotContain(EngineTimings.Note, other, StringComparison.Ordinal);
        Assert.All(figures, f => Assert.DoesNotContain(f, nvidias, StringComparison.Ordinal));
        Assert.Contains(EngineTimings.Note, nvidias, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_NVIDIAs_timings_are_kept_back()
    {
        Assert.False(EngineTimings.MayBeShared(NvidiaRuntime.EngineId));
        Assert.All(new DenoiseEngineCatalog().Entries.Where(e => e.Id != Id), e => Assert.True(EngineTimings.MayBeShared(e.Id), e.Id));
        Assert.True(EngineTimings.MayBeShared(null));
    }

    // ── The log's own lines ──

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_keep_up_line(bool helper, bool delivery) =>
        OnlyTheOthersFigures(id => Written(() => Trace.WriteLine("RxAudioPipeline: keep-up " +
            new EngineKeepUpResult(DenoiseFamily.Neural, id, EngineKeepUpChange.FellBehind, helper, 91, 500, 71.93, 10, 3, delivery).Describe())), "71.93");

    /// <summary>How many came too late is how fast it is as well (ruled 2026-12-28): the line says what happened, and no count.</summary>
    [Fact]
    public void A_keep_up_line_says_what_happened_and_not_how_many()
    {
        string Line(string id) => new EngineKeepUpResult(DenoiseFamily.Neural, id, EngineKeepUpChange.FellBehind, false, 91, 500, 71.93, 10).Describe();
        OnlyTheOthersFigures(Line, "91 late of 500");
        Assert.Contains("nvidia_afx: FellBehind (", Line(Id), StringComparison.Ordinal);
    }

    /// <summary>What an over and an audition write: the counts of NVIDIA's engine are left out.</summary>
    [Fact]
    public void The_lines_of_an_over_and_of_an_audition()
    {
        DenoiseEngineCatalog One(string id) => new(new[]
        {
            new DenoiseEngineEntry("nr4", DenoiseSide.Pc, DenoiseFamily.Spectral, "audio.denoise.nr4", new[] { DenoiseDirection.Transmit }, (_, _) => new ChainAuditionTwinTests.Fake(), () => Unavailability.None),
            new DenoiseEngineEntry(id, DenoiseSide.Pc, DenoiseFamily.Neural, "audio.denoise." + id, new[] { DenoiseDirection.Transmit }, (_, _) => new ChainAuditionTwinTests.Fake { LateAt = 50 }, () => Unavailability.None),
        });
        string Audition(string id)
        {
            using var trace = new HelperTestRig.TraceCapture();
            new ChainAuditionTwin(() => ChainAuditionTwinTests.Setup(neural: id), () => null, () => One(id), TimeSpan.FromSeconds(20))
                .Process(new float[48000], 48000, CancellationToken.None, null);
            return Assert.Single(trace.Lines, l => l.Contains("ChainAuditionTwin", StringComparison.Ordinal) && l.Contains("Neural " + id, StringComparison.Ordinal));
        }
        string[] counts = { "engine frames ", "late ", "latched " };
        Assert.All(counts, c => Assert.Contains(c, Audition(Other), StringComparison.Ordinal));
        string auditioned = Audition(Id);
        Assert.All(counts, c => Assert.DoesNotContain(c, auditioned, StringComparison.Ordinal));
        Assert.Contains("nvidia_afx: (" + EngineTimings.Note + ")", auditioned, StringComparison.Ordinal);
        Assert.DoesNotContain("complete", auditioned, StringComparison.Ordinal);    // this one was not

        // The delay moved while the take went through: said where the delay is said, and
        // the operator's answer is the same for both. Nor does the line about the whole
        // audition say that the render was not complete, which is whether it kept up.
        (string Pass, string Whole, string Verdict) Moved(string id, int lateAt)
        {
            DenoiseEngineCatalog Moving() => new(new[]
            {
                new DenoiseEngineEntry(id, DenoiseSide.Pc, DenoiseFamily.Neural, "audio.denoise." + id, new[] { DenoiseDirection.Transmit },
                    (_, _) => new ChainAuditionTwinTests.Fake { MovesAt = lateAt < 0 ? 50 : -1, LateAt = lateAt }, () => Unavailability.None),
            });
            using var trace = new HelperTestRig.TraceCapture();
            var r = ChainAudition.Analyse(new float[96000], 48000, new ChainAuditionTwin(() => ChainAuditionTwinTests.Setup(neural: id), () => null, Moving, TimeSpan.FromSeconds(20)));
            return (Assert.Single(trace.Lines, l => l.Contains("ChainAuditionTwin: noise pass", StringComparison.Ordinal)), ChainAudition.TraceLine(r), r.ChainUnavailableKey);
        }
        Assert.Contains("(MOVED)", Moved(Other, -1).Pass, StringComparison.Ordinal);
        Assert.DoesNotContain("MOVED", Moved(Id, -1).Pass, StringComparison.Ordinal);
        foreach (int lateAt in new[] { -1, 50 })
        {
            var (others, nvidias) = (Moved(Other, lateAt), Moved(Id, lateAt));
            Assert.Equal((ChainAuditionTwin.IncompleteKey, ChainAuditionTwin.IncompleteKey), (others.Verdict, nvidias.Verdict));
            Assert.Contains("(" + ChainAuditionTwin.IncompleteKey + ")", others.Whole, StringComparison.Ordinal);
            Assert.DoesNotContain("incomplete", nvidias.Whole, StringComparison.Ordinal);
            Assert.Contains(EngineTimings.Note, nvidias.Whole, StringComparison.Ordinal);
        }

        string Over(string id)
        {
            var chain = new TxNoiseChain(One(id));
            bool keyed = false;
            chain.KeySource = () => Volatile.Read(ref keyed);
            string? line = null;
            chain.OverReport += l => Volatile.Write(ref line, l);
            chain.ChooseEngine(DenoiseFamily.Neural, id);
            chain.SetEnabled(DenoiseFamily.Neural, true);
            void Buffers(int n) { for (int i = 0; i < n; i++) chain.Process(new float[960], 960, 48000, Volatile.Read(ref keyed)); }
            PretendNvidiaRuntime.Until(() => { Buffers(1); return chain.NeuralSlot.RunningEngineId == id; }, "the engine to be there");
            Volatile.Write(ref keyed, true);
            Buffers(30);
            Volatile.Write(ref keyed, false);
            Buffers(1);
            PretendNvidiaRuntime.Until(() => Volatile.Read(ref line) != null, "the over's line");
            return line!;
        }
        Assert.Contains("engine frames ", Over(Other), StringComparison.Ordinal);
        Assert.Contains("Neural nvidia_afx: (" + EngineTimings.Note + ")", Over(Id), StringComparison.Ordinal);
        Assert.DoesNotContain("engine frames ", Over(Id), StringComparison.Ordinal);
    }

    /// <summary>The slot's minute, its stop, and the session's total: a session in which NVIDIA's engine ran at all gives no timing, whatever ran last.</summary>
    [Fact]
    public void The_running_tally_and_its_session_total()
    {
        const long Second = 1_000_000;
        string Run(params string[] ids)
        {
            var tally = new SlotTally(DenoiseFamily.Neural, Second);
            long now = 1;
            foreach (var id in ids)
                for (int i = 0; i < 250; i++) tally.Buffer(id, false, now += Second / 100, 1, i == 7 ? 1 : 0, false, 7193, Second / 100);
            tally.FeedEnded(now);
            var lines = new List<string>();
            while (tally.TryTake(out var r)) lines.Add(r.Describe());
            Assert.Equal(ids.Length + 1, lines.Count);
            return string.Join("\n", lines);
        }
        OnlyTheOthersFigures(id => Run(id), "7.19", "1 late of ");

        var mixed = Run(Id, Other).Split('\n');
        Assert.DoesNotContain("7.19", mixed[0], StringComparison.Ordinal);
        Assert.Contains("7.19", mixed[1], StringComparison.Ordinal);          // the other engine's own period keeps its own
        Assert.DoesNotContain("7.19", mixed[2], StringComparison.Ordinal);    // the total holds both
        Assert.Contains(EngineTimings.Note, mixed[2], StringComparison.Ordinal);
        Assert.DoesNotContain(" late of ", mixed[0], StringComparison.Ordinal);
        Assert.Contains("1 late of ", mixed[1], StringComparison.Ordinal);
        Assert.DoesNotContain(" late of ", mixed[2], StringComparison.Ordinal);
        Assert.All(mixed, l => Assert.Contains(" buffers processed", l, StringComparison.Ordinal));
        // A new session forgets it.
        Assert.Contains("7.19", Run(Other), StringComparison.Ordinal);
    }

    /// <summary>An engine whose reported delay moves while it runs.</summary>
    private sealed class MovingEngine : IDenoiseEngine
    {
        private readonly float[] _held = new float[480];
        public MovingEngine(string id) => Id = id;
        public string Id { get; }
        public int SampleRate => 48000;
        public int FrameLength => 480;
        public int LatencySamples { get; set; } = 480;
        public bool IsAvailable => true;
        public Unavailability Unavailability => Unavailability.None;
        public string UnavailabilityDetail => "";
        public IReadOnlyList<EngineSettingDescriptor> Settings => Array.Empty<EngineSettingDescriptor>();
        public EngineSettingValue GetSetting(string name) => throw new ArgumentException(name);
        public bool TrySetSetting(string name, EngineSettingValue value) => false;
        public bool ProcessFrame(ReadOnlySpan<float> input, Span<float> output) { _held.CopyTo(output); input.CopyTo(_held); return true; }
        public void Reset() { }
        public void Dispose() { }
    }

    [Fact]
    public void A_changed_delay() => OnlyTheOthersFigures(id => Written(() =>
    {
        using var writer = new SettledOffAudioWriter();
        MovingEngine engine = null!;
        using var bank = new PerChannelDenoiserBank(() => engine = new MovingEngine(id), 1, writer);
        bank.Process(new float[480], 1);
        engine.LatencySamples = 7193;
        bank.Process(new float[480], 1);
        writer.Settle();
    }), " to 7193 samples");

    /// <summary>
    /// The receive slot's own lines: a switch, a change of the shared delay, and
    /// turning off and on. NVIDIA's engine is in it either as one that runs or
    /// only as one whose delay the others are held to.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void The_receive_slots_switches_and_changes_of_delay(bool shifter, bool runs)
    {
        string Run(string id)
        {
            DenoiseEngineEntry Row(string engine, int delay) =>
                new(engine, DenoiseSide.Pc, DenoiseFamily.Neural, "label", new[] { DenoiseDirection.Receive },
                    (_, _) => new AlignedSwitchTests.DelayGainEngine(engine, delay, 1f), () => Unavailability.None);
            // The shared delay is this engine's own, as the noise controller works it out.
            SharedDelayPlan Plan(int samples) => ReceiveSharedDelay.PlanFor(new[] { "a", "b", id }.Select(m => new ReceiveSharedDelay.Member(m, null)),
                m => m.EngineId == id ? samples : 480, out _);
            return Written(() =>
            {
                using var writer = new SettledOffAudioWriter();
                string second = runs ? id : "b";
                using var pipeline = new RxAudioPipeline(48000, 2, new DenoiseEngineCatalog(new[] { Row("a", 480), Row(second, 960) }), 0, writer);
                var slot = pipeline.NeuralSlot;
                slot.ShifterOverrideForTest = shifter;
                slot.MuteOverrideForTest = false;
                int at = 0;
                void Feed(Func<bool> until, int least = 0)
                {
                    var audio = new float[960];
                    long due = Environment.TickCount64 + 20_000;
                    for (int n = 0; n < least || !until(); n++)
                    {
                        Assert.True(Environment.TickCount64 < due, "the slot never got there");
                        for (int i = 0; i < 480; i++, at++) audio[2 * i] = audio[2 * i + 1] = at / 8388608f; // quiet, so a shorter delay is reached at once
                        pipeline.Process(audio);
                        writer.Settle();
                        if (n % 20 == 0) Thread.Sleep(1);
                    }
                }
                if (!runs) slot.SharedPlan = Plan(3917);
                Assert.True(slot.Select("a", out _));
                slot.Enabled = true;
                Feed(() => slot.ProcessingEngineId == "a", 60);
                if (runs) slot.SharedPlan = Plan(3917);
                Feed(() => slot.HeldSamples == 3917 && !slot.DrainingForTest, 60);
                Assert.True(slot.Select(second, out _));
                Feed(() => slot.RunningEngineId == second && slot.ProcessingEngineId == second, 60);
                slot.SharedPlan = Plan(1463);
                Feed(() => slot.HeldSamples == 1463 && !slot.DrainingForTest, 60);
                slot.Enabled = false;
                Feed(() => true, 200);
                slot.Enabled = true;
                Feed(() => slot.ProcessingEngineId == second, 60);
                slot.Enabled = false;
                Feed(() => true, 5);
            });
        }
        // As a line gives them: bare digits can stand in a session's id too.
        OnlyTheOthersFigures(Run, " 3917", " 1463");
        string nvidias = Run(Id);
        Assert.Contains("PcDenoiseSlot: Neural switched to ", nvidias, StringComparison.Ordinal);
        Assert.Contains("PcDenoiseSlot: Neural retimed to a new shared delay", nvidias, StringComparison.Ordinal);
        // Nor how the change was made: whether two delays could be lined up, and how well, follows from them.
        Assert.Contains(", correlation ", Run(Other), StringComparison.Ordinal);
        foreach (string line in nvidias.Split('\n').Where(l => l.Contains("PcDenoiseSlot: Neural", StringComparison.Ordinal) && l.Contains(EngineTimings.Note, StringComparison.Ordinal)))
            foreach (string giveaway in new[] { "aligned", "correlation", "fell back", "faded", " cut" })
                Assert.DoesNotContain(giveaway, line, StringComparison.Ordinal);
    }

    /// <summary>What a slot writes to the log while engines "a" and "b" take turns, held to a shared delay and then to another, and are turned off and on.</summary>
    /// <param name="nvidia">NVIDIA noise reduction is among the favourites too; with a delay when it has run, null when it never has.</param>
    /// <param name="runs">It runs first, and the others take over from it.</param>
    private static string[] SlotLines(bool nvidia, int? delay = null, bool runs = false, bool chosenWithoutACard = false)
    {
        DenoiseEngineEntry Row(string engine, int own, Unavailability reason = Unavailability.None) =>
            new(engine, DenoiseSide.Pc, DenoiseFamily.Neural, "label", new[] { DenoiseDirection.Receive },
                (_, _) => reason == Unavailability.None ? new AlignedSwitchTests.DelayGainEngine(engine, own, 1f) : new NvidiaNoiseEngine(NvidiaRuntime.Default), () => reason);
        SharedDelayPlan Plan(int samples, int? nvidias) => ReceiveSharedDelay.PlanFor((nvidia ? new[] { "a", "b", Id } : new[] { "a", "b" }).Select(m => new ReceiveSharedDelay.Member(m, null)),
            m => m.EngineId == Id ? nvidias : samples, out _);
        var lines = new List<string>();
        string log = Written(() =>
        {
            using var writer = new SettledOffAudioWriter();
            using var pipeline = new RxAudioPipeline(48000, 2, new DenoiseEngineCatalog(new[] { Row("a", 480), Row("b", 960),
                Row(Id, 1463, chosenWithoutACard ? Unavailability.NoSupportedGpu : Unavailability.None) }), 0, writer);
            var slot = pipeline.NeuralSlot;
            slot.ShifterOverrideForTest = true;
            slot.MuteOverrideForTest = false;
            int at = 0;
            void Feed(Func<bool> until, int least)
            {
                var audio = new float[960];
                long due = Environment.TickCount64 + 20_000;
                for (int n = 0; n < least || !until(); n++)
                {
                    Assert.True(Environment.TickCount64 < due, "the slot never got there");
                    for (int i = 0; i < 480; i++, at++) audio[2 * i] = audio[2 * i + 1] = at / 8388608f;
                    pipeline.Process(audio);
                    writer.Settle();
                    if (n % 20 == 0) Thread.Sleep(1);
                }
            }
            void Choose(string engine)
            {
                Assert.True(slot.Select(engine, out _));
                Feed(() => slot.RunningEngineId == engine && slot.ProcessingEngineId == engine && !slot.DrainingForTest, 200);
            }
            slot.Enabled = true;
            if (runs)
            {
                slot.SharedPlan = Plan(3917, delay);
                Choose(Id);
                Choose("a");                                    // held to NVIDIA's delay, or on its way from it
                slot.SharedPlan = Plan(3917, null);             // NVIDIA's is taken out of the favourites
                Feed(() => slot.HeldSamples == 3917 && !slot.DrainingForTest, 200);
                Trace.WriteLine("PcDenoiseSlot: AFTER");
            }
            else if (chosenWithoutACard)
            {
                Choose("a");
                Assert.True(slot.Select(Id, out _));
                Feed(() => true, 200);
                Trace.WriteLine("PcDenoiseSlot: AFTER");
            }
            slot.SharedPlan = Plan(3917, runs ? null : delay);
            Choose("a");
            Choose("b");
            slot.SharedPlan = Plan(2741, runs ? null : delay);
            Feed(() => slot.HeldSamples == Math.Max(2741, runs ? 0 : delay ?? 0) && !slot.DrainingForTest, 200);
            slot.Enabled = false;
            Feed(() => !slot.DrainingForTest, 200);
            slot.Enabled = true;
            Feed(() => slot.ProcessingEngineId == "b" && !slot.DrainingForTest, 200);
            slot.Enabled = false;
            Feed(() => !slot.DrainingForTest, 200);
        });
        foreach (string line in log.Split('\n'))
            if (line.IndexOf("PcDenoiseSlot:", StringComparison.Ordinal) is int i and >= 0) lines.Add(line[i..].Trim());
        return lines.ToArray();
    }

    /// <summary>
    /// On a computer with no NVIDIA card a favourite saved from another one that names
    /// NVIDIA noise reduction changes nothing: the slot writes, line for line, what it
    /// writes without it, which is what it wrote before this engine could be built.
    /// </summary>
    [Fact]
    public void With_no_card_the_slots_lines_are_the_same_whether_or_not_a_favourite_names_NVIDIA()
    {
        var without = SlotLines(nvidia: false);
        var with = SlotLines(nvidia: true);
        Assert.Contains(without, l => l.Contains("3917 samples", StringComparison.Ordinal));
        Assert.Contains(without, l => l.Contains("2741 samples", StringComparison.Ordinal));
        Assert.Contains(without, l => l.Contains("retimed", StringComparison.Ordinal) || l.Contains("lag shifter: Retime", StringComparison.Ordinal));
        Assert.Contains(without, l => l.Contains("switched to b", StringComparison.Ordinal));
        Assert.Equal(without, with);
        Assert.DoesNotContain(with, l => l.Contains(EngineTimings.Note, StringComparison.Ordinal));
    }

    /// <summary>Nor does choosing it there, which fails, take a figure from the engines chosen after it.</summary>
    [Fact]
    public void Choosing_it_with_no_card_takes_no_figure_from_the_engines_chosen_after_it()
    {
        var lines = SlotLines(nvidia: true, chosenWithoutACard: true);
        Assert.DoesNotContain(lines, l => l.Contains(EngineTimings.Note, StringComparison.Ordinal));
        Assert.Contains(lines.SkipWhile(l => !l.EndsWith("AFTER", StringComparison.Ordinal)), l => l.Contains("3917 samples", StringComparison.Ordinal));
    }

    /// <summary>Once it has run, the others' lines leave out only what is its own delay: with a longer one shared they keep every figure, and after it has gone they have them again.</summary>
    [Fact]
    public void After_it_has_run_the_other_engines_lines_have_their_figures_again_once_nothing_is_held_to_its_delay()
    {
        // Its delay is shared by the others, then it is taken out of the favourites.
        var lines = SlotLines(nvidia: true, delay: 4701, runs: true);
        var before = lines.TakeWhile(l => !l.EndsWith("AFTER", StringComparison.Ordinal)).ToArray();
        var after = lines.Skip(before.Length).ToArray();
        Assert.NotEmpty(before);
        Assert.Contains(before, l => l.Contains(EngineTimings.Note, StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains(" 4701", StringComparison.Ordinal) || l.Contains(" 1463", StringComparison.Ordinal));
        Assert.DoesNotContain(after, l => l.Contains(EngineTimings.Note, StringComparison.Ordinal));
        Assert.Contains(after, l => l.Contains("3917 samples", StringComparison.Ordinal));
        Assert.Contains(after, l => l.Contains("2741 samples", StringComparison.Ordinal));

        // Among the favourites with a delay shorter than the one they share: none of the figures is its own.
        Assert.Equal(SlotLines(nvidia: false), SlotLines(nvidia: true, delay: 1463));
        // And with the longest: every one is.
        var longest = SlotLines(nvidia: true, delay: 4701);
        Assert.Contains(longest, l => l.Contains(EngineTimings.Note, StringComparison.Ordinal));
        Assert.DoesNotContain(longest, l => l.Contains(" 4701", StringComparison.Ordinal));
    }

    /// <summary>A running engine's delay can change while the plan is made: whatever it says next, the plan holds one reading of it, and knows whose it is.</summary>
    [Theory]
    [InlineData(3917, 1733)]
    [InlineData(1733, 3917)]
    public void The_shared_delay_and_whose_it_is_come_from_one_reading(int first, int later)
    {
        for (int changesAt = 1; changesAt <= 4; changesAt++)
        {
            int asked = 0;
            var plan = ReceiveSharedDelay.PlanFor(new[] { new ReceiveSharedDelay.Member("a", null), new ReceiveSharedDelay.Member(Id, null) },
                m => m.EngineId != Id ? 480 : ++asked <= changesAt ? first : later, out _);
            Assert.Equal(first, plan.Samples);
            Assert.True(plan.Withheld);
            Assert.Equal(1, asked);
        }
    }

    /// <summary>
    /// An engine held to NVIDIA's delay is turned off, and NVIDIA's is taken out of
    /// the favourites. Turned on again once nothing of the old sound is left, its
    /// lines have their figures; turned on while the old sound still runs out, not
    /// yet, because they say where that sound was.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_engine_turned_on_after_the_old_sound_has_gone_has_its_figures(bool drained)
    {
        var rows = new[] { "a", Id }.Select(e => new DenoiseEngineEntry(e, DenoiseSide.Pc, DenoiseFamily.Neural, "label", new[] { DenoiseDirection.Receive },
            (_, _) => new AlignedSwitchTests.DelayGainEngine(e, 480, 1f), () => Unavailability.None));
        string log = Written(() =>
        {
            using var writer = new SettledOffAudioWriter();
            using var pipeline = new RxAudioPipeline(48000, 2, new DenoiseEngineCatalog(rows), 0, writer);
            var slot = pipeline.NeuralSlot;
            slot.ShifterOverrideForTest = true;
            slot.MuteOverrideForTest = false;
            int at = 0;
            void Feed(Func<bool> until, int least)
            {
                var audio = new float[960];
                long due = Environment.TickCount64 + 20_000;
                for (int n = 0; n < least || !until(); n++)
                {
                    Assert.True(Environment.TickCount64 < due, "the slot never got there");
                    for (int i = 0; i < 480; i++, at++) audio[2 * i] = audio[2 * i + 1] = at / 8388608f;
                    pipeline.Process(audio);
                    writer.Settle();
                    if (n % 20 == 0) Thread.Sleep(1);
                }
            }
            slot.SharedPlan = ReceiveSharedDelay.PlanFor(new[] { "a", Id }.Select(m => new ReceiveSharedDelay.Member(m, null)), m => m.EngineId == Id ? 4701 : 480, out _);
            Assert.True(slot.Select("a", out _));
            slot.Enabled = true;
            Feed(() => slot.HeldSamples == 4701 && !slot.TurningForTest && !slot.DrainingForTest, 200);
            slot.Enabled = false;
            if (drained) Feed(() => !slot.TurningForTest && !slot.DrainingForTest, 5); else Feed(() => true, 2);
            Assert.Equal(!drained, slot.TurningForTest);
            slot.SharedPlan = ReceiveSharedDelay.PlanFor(new[] { "a", "b" }.Select(m => new ReceiveSharedDelay.Member(m, null)), m => m.EngineId == "a" ? 480 : 2777, out _);
            Trace.WriteLine("PcDenoiseSlot: AFTER");
            slot.Enabled = true;
            Feed(() => slot.HeldSamples == 2777 && !slot.TurningForTest && !slot.DrainingForTest, 200);
        });
        string after = log[log.IndexOf("PcDenoiseSlot: AFTER", StringComparison.Ordinal)..];
        Assert.DoesNotContain(" 4701", log, StringComparison.Ordinal);
        if (drained)
        {
            Assert.Contains(" 2777", after, StringComparison.Ordinal);
            Assert.DoesNotContain(EngineTimings.Note, after, StringComparison.Ordinal);
        }
        else Assert.Contains(EngineTimings.Note, after, StringComparison.Ordinal);
    }

    /// <summary>
    /// The app's own order, as its log had it on the bench: connected with the slot off
    /// and the engine every slot starts with in it, NVIDIA's chosen only at the first press
    /// or saved from the last time, and the first plan made of what the others are
    /// expected to have. At the press that other engine still runs, so the turning on may
    /// give the delay that one is held to. NVIDIA's own is in no line, its samples or its
    /// milliseconds.
    /// </summary>
    [Theory]
    [InlineData(Other, false, false)]
    [InlineData(Other, true, false)]
    [InlineData(Other, true, true)]
    [InlineData(Id, false, false)]
    [InlineData(Id, true, false)]
    [InlineData(Id, true, true)]
    public void The_first_press_after_a_connect_gives_no_delay_of_NVIDIAs(string saved, bool favourite, bool known)
    {
        const int Own = 4511;       // 94.0 ms, and below what is left out of a shared delay
        // Chosen at the press, it loads for longer than the turning on takes.
        using var loaded = new ManualResetEventSlim(saved == Id);
        DenoiseEngineEntry Row(string id, int own) => new(id, DenoiseSide.Pc, DenoiseFamily.Neural, "label", new[] { DenoiseDirection.Receive },
            (_, _) => { if (id == Id) loaded.Wait(20_000); return new AlignedSwitchTests.DelayGainEngine(id, own, 1f); }, () => Unavailability.None);
        SharedDelayPlan Plan(int? nvidias) => ReceiveSharedDelay.PlanFor((favourite ? new[] { Other, "b", Id } : new[] { Other, "b" }).Select(m => new ReceiveSharedDelay.Member(m, null)),
            m => m.EngineId switch { Other => 960, "b" => 3408, _ => nvidias }, out _);
        string log = Written(() =>
        {
            using var writer = new SettledOffAudioWriter();
            using var pipeline = new RxAudioPipeline(48000, 2, new DenoiseEngineCatalog(new[] { Row(Other, 960), Row("b", 3408), Row(Id, Own) }), 0, writer);
            var slot = pipeline.NeuralSlot;
            slot.ShifterOverrideForTest = true;
            slot.MuteOverrideForTest = false;
            slot.SharedPlan = Plan(known ? Own : null);
            int at = 0;
            void Feed(Func<bool> until, int least)
            {
                var audio = new float[960];
                long due = Environment.TickCount64 + 20_000;
                for (int n = 0; n < least || !until(); n++)
                {
                    Assert.True(Environment.TickCount64 < due, "the slot never got there");
                    for (int i = 0; i < 480; i++, at++) audio[2 * i] = audio[2 * i + 1] = at / 8388608f;
                    pipeline.Process(audio);
                    writer.Settle();
                    if (n % 20 == 0) Thread.Sleep(1);
                }
            }
            if (saved == Id) Assert.True(slot.Select(Id, out _));
            Feed(() => true, 200);                              // connected, and off
            Assert.Equal((Other, ""), (slot.RunningEngineId, slot.ProcessingEngineId));
            Trace.WriteLine("PcDenoiseSlot: PRESS");
            if (saved != Id) Assert.True(slot.Select(Id, out _));
            slot.Enabled = true;
            if (saved != Id) Feed(() => slot.ProcessingEngineId == Other && !slot.TurningForTest, 200);
            loaded.Set();
            Feed(() => slot.RunningEngineId == Id && slot.ProcessingEngineId == Id && !slot.DrainingForTest && !slot.TurningForTest, 200);
            slot.SharedPlan = Plan(Own);                        // it has run, so its delay is known
            Feed(() => !slot.DrainingForTest, 200);
            slot.Enabled = false;
            Feed(() => !slot.DrainingForTest && !slot.TurningForTest, 200);
        });
        string[] lines = log[log.IndexOf("PcDenoiseSlot: PRESS", StringComparison.Ordinal)..].Split('\n').Where(l => l.Contains("PcDenoiseSlot: Neural", StringComparison.Ordinal)).ToArray();
        Assert.Contains(lines, l => l.Contains(EngineTimings.Note, StringComparison.Ordinal));
        Assert.All(new[] { Own.ToString(System.Globalization.CultureInfo.InvariantCulture), "94.0" }, f => Assert.DoesNotContain(f, log, StringComparison.Ordinal));
        // A turning on with a figure is the other engine's, held to a delay that is nobody's but the others'.
        if (saved == Other) Assert.Equal(!known, lines.Any(l => l.Contains("turned on, the dry signal grown to 3408 samples", StringComparison.Ordinal)));
    }

    /// <summary>With no shared delay at all: the slot is held to nothing, and the engine's own delay is what its lines give.</summary>
    [Fact]
    public void The_receive_slot_turning_on_and_off_with_only_the_engines_own_delay() => OnlyTheOthersFigures(id => Written(() =>
    {
        using var writer = new SettledOffAudioWriter();
        var row = new DenoiseEngineEntry(id, DenoiseSide.Pc, DenoiseFamily.Neural, "label", new[] { DenoiseDirection.Receive },
            (_, _) => new AlignedSwitchTests.DelayGainEngine(id, 3917, 1f), () => Unavailability.None);
        using var pipeline = new RxAudioPipeline(48000, 2, new DenoiseEngineCatalog(new[] { row }), 0, writer);
        var slot = pipeline.NeuralSlot;
        slot.ShifterOverrideForTest = true;
        slot.MuteOverrideForTest = false;
        Assert.True(slot.Select(id, out _));
        int at = 0;
        foreach (bool on in new[] { true, false, true, false })
        {
            slot.Enabled = on;
            for (int n = 0; n < 400; n++)
            {
                var audio = new float[960];
                for (int i = 0; i < 480; i++, at++) audio[2 * i] = audio[2 * i + 1] = at / 8388608f;
                pipeline.Process(audio);
                writer.Settle();
                if (n % 20 == 0) Thread.Sleep(1);
            }
        }
    }), "3917 samples");

    // ── The speed test: the line in the log, and the words said ──

    private static readonly EngineSpeedFigures Figures = new(1000, 7.193, 8.264, 9.377, 0, 0, 1, 1, 1, 1);

    private static EngineSpeedResult Timed(params string[] ids) =>
        new(ids, null, EngineSpeedVerdict.KeepsUp, Figures, 7.193, 8.264);

    private static string Name(string id) => id switch { Id => "NVIDIA noise reduction", _ => "Pretend engine " + id };

    [Fact]
    public void The_speed_tests_line_for_one_engine_for_a_pair_and_for_a_pairing_worked_out_from_two()
    {
        string[] figures = { "7.193", "8.264", "9.377" };
        OnlyTheOthersFigures(id => EngineSpeedSession.TraceLine(Timed(id)), figures);
        OnlyTheOthersFigures(id => EngineSpeedSession.TraceLine(Timed("nr4", id)), figures);
        OnlyTheOthersFigures(id => EngineSpeedSession.TraceLine(new EngineSpeedResult(new[] { "nr2", id }, null, EngineSpeedVerdict.Tight, null, 7.193, 8.264,
            Detail: id + " timed here: mean 7.193 ms, 99th percentile 8.264 ms per stereo packet; the margin is the local half's", Source: EngineSpeedSource.Composed)), "7.193", "8.264");
        // Whether it keeps up is how fast it is: that is left out as well.
        foreach (var verdict in new[] { EngineSpeedVerdict.KeepsUp, EngineSpeedVerdict.Tight, EngineSpeedVerdict.FallsBehind })
            OnlyTheOthersFigures(id => EngineSpeedSession.TraceLine(Timed(id) with { Verdict = verdict }), verdict.ToString());
        Assert.Contains("nvidia_afx: (", EngineSpeedSession.TraceLine(Timed(Id)), StringComparison.Ordinal);
        // Timed, and failed for it: that is a verdict too. The other engine's line keeps it.
        OnlyTheOthersFigures(id => EngineSpeedSession.TraceLine(Timed(id) with { Verdict = EngineSpeedVerdict.Failed, Detail = id + ": 3 frames failed, 91 late" }), "Failed", "3 frames failed, 91 late");
        // A failure before anything was timed is not a timing, and stays.
        Assert.EndsWith("Failed, it would not load", EngineSpeedSession.TraceLine(new EngineSpeedResult(new[] { Id }, null, EngineSpeedVerdict.Failed, null, 0, 0, Detail: "it would not load")), StringComparison.Ordinal);
    }

    /// <summary>
    /// A whole speed test, said through the real speech channel. The operator
    /// hears and sees the figures; the log, which quotes what was said in
    /// several places, and the transcript do not have them.
    /// </summary>
    [Theory]
    [InlineData(EngineSpeedVerdict.KeepsUp)]
    [InlineData(EngineSpeedVerdict.Tight)]
    [InlineData(EngineSpeedVerdict.FallsBehind)]
    [InlineData(EngineSpeedVerdict.Failed)]
    public void The_operator_is_told_and_neither_the_log_nor_the_transcript_is(EngineSpeedVerdict verdict)
    {
        string box = "";
        string[] said = Array.Empty<string>();
        string transcript = Path.Combine(Path.GetTempPath(), "jjnvsaid-" + Guid.NewGuid().ToString("N") + ".jsonl");
        string Run(string id)
        {
            var results = new[] { Timed(id) with { Verdict = verdict }, Timed("nr4", id) with { Verdict = verdict } };
            return Written(() =>
            {
                Dispatcher dispatcher = null!;
                using var ready = new ManualResetEventSlim();
                var thread = new Thread(() => { dispatcher = Dispatcher.CurrentDispatcher; ready.Set(); Dispatcher.Run(); }) { IsBackground = true };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                ready.Wait();
                using var speech = new EngineSpeedDeliveryTests.ArbiterRig();
                try
                {
                    var session = new EngineSpeedSession(dispatcher, t => box = t, () => false,
                        (onResult, _) => { foreach (var r in results) onResult(r); return results; },
                        r => EngineSpeedTest.Words(r, Name), speech.Voice, speech.NewSeries);
                    dispatcher.Invoke(() => { _ = session.Start(); });
                    long due = Environment.TickCount64 + 20_000;
                    while (speech.SayOne() || dispatcher.Invoke(() => session.Running || session.Speaking) || speech.Queued().Length > 0)
                    {
                        Assert.True(Environment.TickCount64 < due, "the speed test was never all said");
                        Thread.Sleep(2);
                    }
                }
                finally { dispatcher.InvokeShutdown(); thread.Join(5000); }
                said = speech.Delivered();
                // What the pacing thread and the reader's side write of each, whole and by its start.
                foreach (var text in said)
                {
                    Tracing.TraceLine($"PacedDelivery: #1 heard '{text}'", TraceLevel.Info);
                    Trace.WriteLine("a line quoting '" + text.Substring(0, Math.Min(text.Length, text.Length * 3 / 4)) + "…'");
                    OutputChannelRecorder.RecordSpeech(text, null, null, false, false, false, true, null);
                    OutputChannelRecorder.RecordSpeechOutcome(1, text, "Completed", 1, 1, 5, null, null);
                    OutputChannelRecorder.RecordBrailleOutput(text, false, true, null);
                }
            });
        }
        string WithTranscript(string id)
        {
            OutputChannelRecorder.Configure(render: false, record: true, transcript);
            try
            {
                string log = Run(id);
                string written = OutputChannelRecorder.TranscriptPath;
                OutputChannelRecorder.Close();
                string all = log + File.ReadAllText(written);
                File.Delete(written);
                return all;
            }
            finally { OutputChannelRecorder.Configure(render: false, record: false); }
        }

        bool failed = verdict == EngineSpeedVerdict.Failed;     // its sentence has no figure: that it failed is the verdict
        string percent = failed ? "could not measure" : "72 percent";
        OnlyTheOthersFigures(WithTranscript, percent);
        if (verdict is EngineSpeedVerdict.KeepsUp or EngineSpeedVerdict.Tight) OnlyTheOthersFigures(WithTranscript, percent, " 8.3 "); // with its spaces: a clock can read 58.348
        // Nor whether it keeps up, in the words of any verdict.
        string[] verdicts = { "keeps up", "with little time to spare", "falls behind" };
        if (!failed) OnlyTheOthersFigures(WithTranscript, verdicts[verdict switch { EngineSpeedVerdict.KeepsUp => 0, EngineSpeedVerdict.Tight => 1, _ => 2 }]);
        string written = WithTranscript(Id);
        Assert.All(verdicts, v => Assert.DoesNotContain(v, written, StringComparison.Ordinal));
        Assert.Contains("NVIDIA noise reduction (" + EngineTimings.Note + ")", written, StringComparison.Ordinal);
        // The last run was NVIDIA's: it was said and shown, figures and all, with nothing about them being left out.
        Assert.Equal(2, said.Count(s => s.Contains(percent, StringComparison.Ordinal)));
        Assert.Contains(percent, box, StringComparison.Ordinal);
        Assert.DoesNotContain(EngineTimings.Note, box + string.Join(" ", said), StringComparison.Ordinal);
    }

    /// <summary>
    /// Nobody added a new line with a delay or a cost in it without asking: every
    /// file of the app that writes to the log and knows an engine's delay or cost
    /// is one of those dealt with here.
    /// </summary>
    [Fact]
    public void Every_file_that_writes_to_the_log_and_reads_a_delay_or_a_cost_is_known()
    {
        var known = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["JJFlexWpf/ChainAuditionTwin.cs"] = "its delays go through DelayWords, and The_lines_of_an_over_and_of_an_audition, above",
            ["JJFlexWpf/ClaritySuggestFlow.cs"] = "reads a delay to line two renders up; writes none",
            ["JJFlexWpf/Controls/ScreenFieldsPanel.Noise.cs"] = "shows the delay on Home; writes none",
            ["JJFlexWpf/Controls/ScreenFieldsPanel.TransmitNoise.cs"] = "shows the delay on Home; writes none",
            ["JJFlexWpf/DeepFilterNet3Engine.cs"] = "its own delay only",
            ["JJFlexWpf/EngineSpeedSession.cs"] = "The_speed_tests_line and The_operator_is_told, above",
            ["JJFlexWpf/EngineSpeedTest.cs"] = "writes only that a run threw, and why",
            ["JJFlexWpf/NoiseController.Levers.cs"] = "shows delays; writes none",
            ["JJFlexWpf/NoiseReductionProvider.cs"] = "the audition's; its own engines only, and no figure written",
            ["JJFlexWpf/NvidiaNoiseEngine.cs"] = "says what it did and why it gave up, never how long anything took",
            ["JJFlexWpf/PcDenoiseSlot.cs"] = "The_receive_slots_switches, above",
            ["JJFlexWpf/PerChannelDenoiserBank.cs"] = "A_changed_delay, above",
            ["JJFlexWpf/RnnoiseEngine.cs"] = "its own delay only",
            ["JJFlexWpf/SpecbleachEngine.cs"] = "its own delay only",
            ["JJFlexWpf/TxAudioConditioning.cs"] = "WDSP's expander only",
            ["JJFlexWpf/TxNoiseChain.cs"] = "The_lines_of_an_over_and_of_an_audition, above",
            ["JJFlexWpf/WdspHelperEngine.cs"] = "the WDSP helper's engines only",
            ["JJFlexWpf/WdspHost.cs"] = "the WDSP helper's engines only",
        };
        string root = NvidiaLoaderTests.Root();
        var found = NvidiaLoaderTests.RepositoryFiles().Where(f => f.StartsWith("JJFlexWpf/", StringComparison.Ordinal) && f.EndsWith(".cs", StringComparison.Ordinal))
            .Where(f =>
            {
                string text = File.ReadAllText(Path.Combine(root, f));
                return System.Text.RegularExpressions.Regex.IsMatch(text, @"\bTrace\.WriteLine\(|\bTraceLine\(|\bWriteTrace\(")
                    && System.Text.RegularExpressions.Regex.IsMatch(text, @"LatencySamples|HeldSamples|AverageMs|MeanMs|MedianMs|P99Ms|MsPer10|DelayFigure|DelayText");
            }).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(known.Keys.Order(StringComparer.Ordinal), found);
    }
}
