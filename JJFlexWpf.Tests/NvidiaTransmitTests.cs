using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Radios.Speech;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #768, step 6: NVIDIA noise reduction on transmit, through the transmit
/// chain, keyed, with the microphone's frames in bursts as its callbacks hand
/// them over. The card answers nothing while a burst is being taken and
/// everything before the next one comes: the least it must manage, and no luck.
/// </summary>
[Collection(NvidiaTransmitTests.CostCollection)]
public sealed class NvidiaTransmitTests : IDisposable
{
    internal const string CostCollection = "the microphone's rate is one for the whole program";
    [CollectionDefinition(CostCollection, DisableParallelization = true)]
    public sealed class Alone { }

    private const string Id = NvidiaRuntime.EngineId, First = "deepfilternet3";
    private readonly long? _costWas = TxCallbackRate.HelperFrameCostP99Nanos;
    public NvidiaTransmitTests() { NoiseReductionPerChannelTests.AssertWindowless(); TxCallbackRate.HelperFrameCostP99Nanos = null; }
    public void Dispose() => TxCallbackRate.HelperFrameCostP99Nanos = _costWas;

    private sealed class Rig : IDisposable
    {
        public readonly PretendNvidiaRuntime Card = new() { Delay = 100 };
        public readonly PretendNvidiaEnvironment Computer;
        public readonly NvidiaRuntime Runtime;
        public readonly NoiseFixture F;
        public readonly ConcurrentQueue<string> FellBack = new();
        public readonly ConcurrentQueue<string> Overs = new();
        public readonly ConcurrentQueue<DenoiseSelectionResult> Results = new();
        private readonly ConcurrentQueue<DenoiseSelectionResult> _toSay = new();
        private readonly ManualResetEventSlim _answering = new(true);
        private readonly List<DisplayAdapter> _fitted;
        private readonly float[] _audio = new float[960];
        private volatile int _fault;
        private int _at;
        public bool Keyed;

        public Rig(int? framesBehind = null, NvidiaLimits? limits = null)
        {
            Card.Computer(out Computer);
            _fitted = Computer.Adapters!;
            Card.OnRun = _ => { _answering.Wait(); return _fault; };
            Card.OnCreate = () => _fault;
            Runtime = new NvidiaRuntime(Computer) { AdapterSettle = TimeSpan.FromMilliseconds(20) };
            var row = new DenoiseEngineCatalog().Find(Id)! with
            {
                Factory = (initial, direction) => new NvidiaNoiseEngine(Runtime, initial, new NvidiaNoiseEngine.Options
                { FramesBehind = framesBehind ?? NvidiaNoiseEngine.FramesBehindIn(direction), Limits = limits ?? NvidiaLimits.Default }),
                Probe = _ => Runtime.Probe(),
                LookAgain = then => Runtime.LookBecauseChosen(then),
                AfterLook = then => Runtime.AfterLook(then),
                AfterFirstLook = then => Runtime.AfterFirstLook(then),
                TellHardware = slot => Runtime.Tell(slot),
                StandInsWhen = reason => Runtime.StandInsWhen(reason),
                NotOnThisComputer = reason => Runtime.NotOnThisComputer(reason),
            };
            F = new NoiseFixture(nvidia: row);
            Chain.KeySource = () => Keyed;
            Chain.FellBackTogether += engines => { foreach (var (_, id) in engines) FellBack.Enqueue(id); };
            Chain.OverReport += Overs.Enqueue;
            Chain.SelectionResult += r => { Results.Enqueue(r); _toSay.Enqueue(r); };
        }

        public TxNoiseChain Chain => F.Transmit;
        public PcDenoiseSlot Slot => Chain.NeuralSlot;
        public PerChannelDenoiserBank Bank => Slot.RunningBank!;
        public string[] Said => F.Spoken.Said.Select(s => s.Text).ToArray();

        /// <summary>One callback of the microphone: so many frames back to back, and then the time until the next.</summary>
        public void Burst(int frames)
        {
            var engine = Slot.RunningBank?.EngineFor(0) as NvidiaNoiseEngine;
            if (engine != null) _answering.Reset();
            for (int b = 0; b < frames; b++)
            {
                for (int i = 0; i < 480; i++) _audio[2 * i] = _audio[2 * i + 1] = MathF.Sin(_at++ * 0.05f) * 0.5f;
                Chain.Process(_audio, 960, 48000, Keyed);
            }
            _answering.Set();
            if (engine != null) PretendNvidiaRuntime.Until(() => engine.CaughtUpForTest || engine.GaveUp, "the card to answer");
            else Thread.Sleep(1);
            while (_toSay.TryDequeue(out var r)) F.Noise.OnSelectionResult(r);
            F.Clock.RunAll();
        }

        public void Over(int bursts, int frames) { Keyed = true; for (int i = 0; i < bursts; i++) Burst(frames); }
        public void Receive(int bursts = 1) { Keyed = false; for (int i = 0; i < bursts; i++) Burst(2); }
        public void ReceiveUntil(Func<bool> done, string what) => PretendNvidiaRuntime.Until(() => { Receive(); return done(); }, what);

        /// <summary>What a slot has to say comes by the writer every sound shares, a little later: wait for it, and then for anything more there may be.</summary>
        public void ReceiveUntilSaid(string what)
        {
            ReceiveUntil(() => Said.Length > 0, what);
            for (int i = 0; i < 10; i++) { Receive(2); Thread.Sleep(10); }
        }

        public void Start()
        {
            F.Noise.TransmitToggle(Id, "test");
            ReceiveUntil(() => Slot.ProcessingEngineId == Id && !Chain.ChangesWaiting, "the engine to run");
            Receive(10);
        }

        public void TakeTheCardOut() { Computer.Adapters = _fitted.Where(a => !a.IsNvidia).ToList(); _fault = NvidiaAfxApi.GraphicsFault; }
        public void Break() => _fault = 1;
        public void PutItBack()
        {
            Computer.Adapters = _fitted;
            _fault = 0;
            Computer.AdaptersChanged!();
        }

        /// <summary>A little longer than a notice waits for another engine's.</summary>
        public static void WaitForNotices() => Thread.Sleep(TxNoiseChain.NoticeGatherMs * 3);
        public void Dispose() { _answering.Set(); Chain.SpectralSlot.CloseAdmission(); Slot.CloseAdmission(); F.Dispose(); }
    }

    private static string Name(string id) => Lexicon.Get(new DenoiseEngineCatalog().Find(id)!.LabelKey);
    private static string TxName => Lexicon.Get("audio.noise_surface.tx.engine", ("engine", Name(Id)));
    private static string Started(string other) => Lexicon.Get("audio.noise_surface.stand_in_started", ("engine", TxName), ("other", Name(other)));
    private static string Ended(string other) => Lexicon.Get("audio.noise_surface.stand_in_ended", ("engine", TxName), ("other", Name(other)));

    [Fact]
    public void In_bursts_of_two_a_healthy_over_is_cleaned_from_end_to_end_and_one_frame_behind_it_is_not()
    {
        using (var r = new Rig())
        {
            r.Start();
            Assert.Equal(2 * 480 + 100, r.Slot.RunningLatencySamples);
            for (int over = 0; over < 3; over++)
            {
                long latched = r.Bank.LatchedFrames, late = r.Bank.LateFrames;
                r.Over(50, 2);
                Assert.False(r.Bank.Latched);
                Assert.Equal((latched, late), (r.Bank.LatchedFrames, r.Bank.LateFrames));
                r.Receive(3);
            }
            Rig.WaitForNotices();
            Assert.Empty(r.FellBack);
        }
        using (var r = new Rig(framesBehind: 1))
        {
            r.Start();
            r.Over(3, 2);
            Assert.True(r.Bank.Latched);
            Rig.WaitForNotices();
            Assert.Equal(Id, Assert.Single(r.FellBack));
        }
    }

    [Fact]
    public void In_bursts_of_ten_an_over_goes_to_the_plain_microphone_once_and_is_told_once()
    {
        using var r = new Rig();
        r.Start();
        long latches = r.Bank.Latches;
        using var trace = new HelperTestRig.TraceCapture();
        r.Over(6, 10);
        Assert.True(r.Bank.Latched);
        Assert.Equal(latches + 1, r.Bank.Latches);
        Rig.WaitForNotices();
        Assert.Equal(Id, Assert.Single(r.FellBack));
        r.Receive(3);
        // What the over's line in the log says of it is not how many frames were late.
        PretendNvidiaRuntime.Until(() => !r.Overs.IsEmpty, "the over's line");
        Assert.Contains($"{DenoiseFamily.Neural} {Id}: ({EngineTimings.Note})", r.Overs.ToArray()[0], StringComparison.Ordinal);
        string line = Assert.Single(trace.Lines, l => l.Contains("latched to the unprocessed microphone", StringComparison.Ordinal));
        Assert.Contains("(" + EngineTimings.Note + ")", line, StringComparison.Ordinal);
        Assert.DoesNotContain("missed", line, StringComparison.Ordinal);
    }

    [Fact]
    public void A_card_lost_mid_over_is_told_once_and_the_stand_in_is_there_from_the_next_over_until_the_card_is_back()
    {
        using var r = new Rig();
        r.Start();
        r.F.Spoken.Clear();
        var bank = r.Bank;
        r.Over(5, 2);
        r.TakeTheCardOut();
        r.Over(40, 2);
        Rig.WaitForNotices();
        r.Over(5, 2);
        Assert.Equal(Id, Assert.Single(r.FellBack));
        Assert.Same(bank, r.Bank);                       // nothing is changed while keyed
        Assert.True(bank.Latched);
        Assert.Empty(r.Said);

        r.ReceiveUntil(() => r.Slot.ProcessingEngineId == First, "the stand-in");
        r.ReceiveUntilSaid("it to be said");
        Assert.Equal(Started(First), Assert.Single(r.Said));
        Assert.Equal((Id, First), (r.Chain.ChosenEngineId(DenoiseFamily.Neural), r.Slot.StandInEngineId));
        Assert.True(r.F.Noise.TransmitIsOn(Id));
        Assert.False(r.Chain.ChangesWaiting);
        string stands = Lexicon.Get("audio.noise_surface.active.stand_in", ("engine", Name(Id)), ("other", Name(First)));
        Assert.Contains(stands, r.F.Noise.TransmitActiveSummary(), StringComparison.Ordinal);
        Assert.Equal(stands.TrimEnd('.'), r.F.Noise.EngineRowText(Id, DenoiseDirection.Transmit));
        Assert.Equal(Id, r.Chain.CaptureSlots().Neural.EngineId);
        long took = r.Bank.EngineFrames;
        r.Over(20, 2);
        Assert.False(r.Bank.Latched);
        Assert.Equal(took + 40, r.Bank.EngineFrames);
        Assert.Contains(stands, r.F.Noise.TransmitActiveSummary(), StringComparison.Ordinal);

        // It comes back during an over, and waits for the unkey like every change.
        r.F.Spoken.Clear();
        int looks = r.Computer.Looks;
        r.PutItBack();
        PretendNvidiaRuntime.Until(() => { r.Over(1, 2); return r.Computer.Looks > looks && r.Slot.BuildDelivered(Id); }, "the engine to be ready");
        Assert.Equal(First, r.Slot.RunningEngineId);
        Assert.Empty(r.Said);
        r.ReceiveUntil(() => r.Slot.ProcessingEngineId == Id, "the engine again");
        r.ReceiveUntilSaid("it to be said");
        Assert.Equal(Ended(First), Assert.Single(r.Said));
        Rig.WaitForNotices();
        Assert.Single(r.FellBack);
    }

    /// <summary>
    /// The card comes back during an over, and is gone again before the unkey: the
    /// engine that was waiting for it is thrown away. The stand-in stays, nothing is
    /// said, and the card's next return is taken as the first was.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_card_that_goes_again_before_the_unkey_leaves_the_stand_in_where_it_is(bool stillBeingBuilt)
    {
        using var r = new Rig();
        using var loading = new ManualResetEventSlim();
        using var let = new ManualResetEventSlim();
        r.Start();
        r.TakeTheCardOut();
        r.ReceiveUntil(() => r.Slot.ProcessingEngineId == First, "the stand-in");
        r.ReceiveUntilSaid("it to be said");
        r.F.Spoken.Clear();
        var bank = r.Bank;
        if (stillBeingBuilt) r.Card.OnLoad = () => { loading.Set(); let.Wait(); return 0; };
        try
        {
            r.PutItBack();
            PretendNvidiaRuntime.Until(() => { r.Over(1, 2); return stillBeingBuilt ? loading.IsSet : r.Slot.BuildDelivered(Id); }, "the engine to be on its way");
            Assert.Same(bank, r.Bank);
            int looks = r.Computer.Looks;
            r.Computer.Adapters = new();                                 // Windows only: nothing the engine asks fails
            r.Computer.AdaptersChanged!();
            PretendNvidiaRuntime.Until(() => { r.Over(1, 2); return r.Computer.Looks > looks; }, "the adapters to be looked at");
        }
        finally { let.Set(); }
        for (int i = 0; i < 20; i++) { r.Over(1, 2); Thread.Sleep(5); }
        for (int i = 0; i < 20; i++)
        {
            r.Receive();
            Assert.Same(bank, r.Bank);
            Assert.Equal(First, r.Slot.ProcessingEngineId);
            Thread.Sleep(5);
        }
        Assert.Empty(r.Said);
        Assert.Equal(First, r.Slot.StandInEngineId);
        PretendNvidiaRuntime.Until(() => r.Card.Alive == 0, "the thrown away engine to end");

        r.Card.OnLoad = () => 0;
        r.PutItBack();
        r.ReceiveUntil(() => r.Slot.ProcessingEngineId == Id, "the engine again");
        r.ReceiveUntilSaid("it to be said");
        Assert.Equal(Ended(First), Assert.Single(r.Said));
    }

    /// <summary>
    /// The engine fails while it waits for the unkey, which nothing says: it takes over,
    /// no sound comes out of it, and so nobody is told that it is back. Not after its
    /// first answers either: those are the silence it was built with.
    /// </summary>
    [Fact]
    public void An_engine_is_said_to_be_back_only_once_a_frame_of_it_has_gone_out()
    {
        using var r = new Rig();
        r.Start();
        r.TakeTheCardOut();
        r.ReceiveUntil(() => r.Slot.ProcessingEngineId == First, "the stand-in");
        r.ReceiveUntilSaid("it to be said");
        r.F.Spoken.Clear();
        r.Results.Clear();
        r.PutItBack();
        PretendNvidiaRuntime.Until(() => { r.Over(1, 2); return r.Slot.BuildDelivered(Id); }, "the engine to be ready");
        var answers = r.Card.OnRun;
        using (var held = new ManualResetEventSlim())
        {
            r.Card.OnRun = _ => { held.Wait(); return 1; };
            r.Receive();
            Assert.Equal((Id, 2L, 0L), (r.Slot.RunningEngineId, r.Bank.EngineFrames, r.Bank.LateFrames)); // positive control: two answers
            Thread.Sleep(200);                                           // the writer has raised whatever there is
            Assert.Empty(r.Results);
            held.Set();
            r.ReceiveUntil(() => r.Slot.RunningGaveUp, "it to fail");
        }
        for (int i = 0; i < 20; i++) { r.Receive(); Thread.Sleep(5); }
        Assert.DoesNotContain(r.Results, x => x.Processing && x.StandIn == null);
        Assert.DoesNotContain(Ended(First), r.Said);

        r.Card.OnRun = answers;
        r.PutItBack();
        r.ReceiveUntil(() => r.Slot.ProcessingEngineId == Id, "the engine again");
        r.ReceiveUntil(() => r.Said.Contains(Ended(First)), "it to be said");
        Assert.True((r.Bank.EngineFrames - r.Bank.LateFrames) * 480 > r.Bank.LatencySamples);
    }

    /// <summary>
    /// Turned off and on again, and the key pressed at once: the model still
    /// remembers a trace of what was said before, and none of it goes on the air.
    /// </summary>
    [Fact]
    public void Nothing_from_before_it_was_turned_off_goes_out_after_it_is_turned_on()
    {
        using var r = new Rig();
        r.Card.Memory = 960;
        r.Start();
        var audio = new float[960];
        float Loudest(int buffers, float level, bool keyed)
        {
            float most = 0;
            r.Keyed = keyed;
            for (int b = 0; b < buffers; b++)
            {
                var engine = (NvidiaNoiseEngine)r.Bank.EngineFor(0);
                Array.Fill(audio, level);
                r.Chain.Process(audio, 960, 48000, keyed);
                foreach (float x in audio) most = Math.Max(most, Math.Abs(x));
                PretendNvidiaRuntime.Until(() => engine.CaughtUpForTest, "the card to answer");
            }
            return most;
        }
        var bank = r.Bank;
        Assert.True(Loudest(20, 0.5f, keyed: true) > 0.2f);
        Loudest(20, 0.5f, keyed: false);
        r.F.Noise.TransmitToggle(Id, "test");
        Loudest(3, 0, keyed: false);
        Assert.False(r.Slot.LastBufferProcessed);                        // positive control: it was off
        r.F.Noise.TransmitToggle(Id, "test");
        Loudest(1, 0, keyed: false);
        Assert.True(r.Slot.LastBufferProcessed);
        Assert.Equal(0, Loudest(12, 0, keyed: true));
        Assert.Same(bank, r.Bank);
        Assert.Equal((2 * 480 + 100, false, 0L), (r.Bank.LatencySamples, r.Bank.Latched, r.Bank.LatchedFrames));
    }

    [Fact]
    public void A_card_lost_while_receiving_is_put_right_before_the_next_over()
    {
        using var r = new Rig();
        r.Start();
        r.F.Spoken.Clear();
        using var trace = new HelperTestRig.TraceCapture();
        r.TakeTheCardOut();
        r.ReceiveUntil(() => r.Slot.ProcessingEngineId == First, "the stand-in");
        r.ReceiveUntilSaid("it to be said");
        Assert.Equal(Started(First), Assert.Single(r.Said));
        // Asked for once, however many buffers come before it is there, or not at
        // all when the look that the failure started was quicker.
        Assert.InRange(trace.Lines.Count(l => l.Contains("an engine stopped while receiving", StringComparison.Ordinal)), 0, 1);
        r.Over(10, 2);
        Assert.False(r.Bank.Latched);
        Rig.WaitForNotices();
        Assert.Empty(r.FellBack);
    }

    /// <summary>With nothing able to stand in, the reason is said, and said again when it happens again after the engine has run.</summary>
    [Fact]
    public void A_card_lost_twice_with_nothing_to_stand_in_is_explained_twice()
    {
        using var r = new Rig();
        r.F.Dead[First] = r.F.Dead["rnnoise"] = true;
        r.Start();
        for (int time = 0; time < 2; time++)
        {
            r.F.Spoken.Clear();
            r.TakeTheCardOut();
            r.ReceiveUntilSaid("the reason");
            Assert.Single(r.Said);
            Assert.Null(r.Slot.RunningBank);
            r.PutItBack();
            r.ReceiveUntil(() => r.Slot.ProcessingEngineId == Id, "the engine again");
            for (int i = 0; i < 10; i++) { r.Receive(2); Thread.Sleep(10); }
        }
    }

    /// <summary>For what only the operator can put right nothing stands in: the plain microphone, and why.</summary>
    [Fact]
    public void An_engine_that_breaks_says_why_once_and_is_tried_again_when_it_is_turned_on_again()
    {
        using var r = new Rig();
        r.Start();
        r.F.Spoken.Clear();
        r.Computer.Files.Clear();
        r.Break();
        r.ReceiveUntilSaid("the reason");
        Assert.StartsWith(Lexicon.Get("audio.noise_surface.unavailable.runtimemissing", ("engine", TxName)), Assert.Single(r.Said));
        Assert.Equal("", r.Slot.StandInEngineId);
        Assert.Null(r.Slot.RunningBank);
        r.Over(5, 2);
        r.Receive(5);
        Assert.Single(r.Said);

        r.F.Noise.TransmitToggle(Id, "test");
        r.Receive(2);
        r.F.Spoken.Clear();
        foreach (var (file, version) in PretendNvidiaEnvironment.Ready().Files) r.Computer.Files[file] = version;
        r.PutItBack();
        r.F.Noise.TransmitToggle(Id, "test");            // the answer waits for the look, which finds the runtime
        r.ReceiveUntil(() => r.Slot.ProcessingEngineId == Id, "the engine again");
        r.ReceiveUntilSaid("the answer");
        Assert.Equal(Lexicon.Get("audio.noise_surface.on", ("engine", TxName)), r.Said[0]);
        Assert.DoesNotContain(r.Said, s => s.Contains(Lexicon.Get("audio.noise_surface.unavailable.runtimemissing", ("engine", TxName)), StringComparison.Ordinal));
    }

    [Fact]
    public void A_press_on_transmit_offers_the_page_for_a_runtime_that_is_missing_and_never_while_transmitting()
    {
        using var r = new Rig();
        r.Computer.Files.Clear();
        r.Runtime.Look("the test");
        int asked = 0;
        r.F.Noise.PageOffer = (reason, _) => { asked++; Assert.StartsWith(Lexicon.Get("audio.noise_surface.unavailable.runtimemissing", ("engine", TxName)), reason); return NvidiaPageAnswer.Declined; };
        void Press()
        {
            r.F.Spoken.Clear();
            r.F.Noise.TransmitToggle(Id, "test");
            PretendNvidiaRuntime.Until(() => { r.F.Clock.RunAll(); return r.Said.Length > 0; }, "an answer");
        }
        Press();
        Assert.Equal(1, asked);
        Press();                                         // off
        r.F.Radio.Transmitting = true;
        Press();
        Assert.Equal(1, asked);
        Assert.Contains(r.Said, s => s.StartsWith(Lexicon.Get("audio.noise_surface.unavailable.runtimemissing", ("engine", TxName)), StringComparison.Ordinal));
    }

    [Fact]
    public void Its_delay_on_transmit_is_said_once_it_runs_and_kept_out_of_the_log()
    {
        using var r = new Rig();
        r.F.Spoken.Verbosity = VerbosityLevel.Chatty;
        r.Start();
        string clause = Lexicon.Get("audio.noise_surface.tx.delay_clause", ("ms", (int)Math.Round((2 * 480 + 100) / 48.0)));
        void SaidOnce()
        {
            var said = Assert.Single(r.Said, s => s.Contains(clause, StringComparison.Ordinal));
            Assert.NotEqual(said, r.Said[0]);            // not in the press's answer
            Assert.DoesNotContain(clause, JJTrace.WithheldText.Shared(said), StringComparison.Ordinal);
        }
        SaidOnce();
        // And when it is turned on again, with its delay known from before.
        r.F.Noise.TransmitToggle(Id, "test");
        r.Receive(2);
        r.F.Spoken.Clear();
        r.F.Noise.TransmitToggle(Id, "test");
        r.ReceiveUntil(() => r.Said.Any(s => s.Contains(clause, StringComparison.Ordinal)), "the delay");
        r.Receive(5);
        SaidOnce();
    }

    /// <summary>The 0 key, and a whole setup, are not a press on this engine: its page is not opened for them.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_press_overtaken_by_the_zero_key_or_a_setup_offers_nothing(bool setup)
    {
        using var r = new Rig();
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "jjflex-nvtx-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new TxNoiseSetupStore(root);
            r.F.Noise.TransmitSetupStore = () => store;
            r.F.Radio.Serial = "1234-5678-9012-3456";
            r.F.Noise.PageOffer = (_, _) => NvidiaPageAnswer.Declined;
            r.Computer.Files.Clear();
            r.Runtime.Look("the test");
            r.F.Noise.TransmitToggle(Id, "test");
            Assert.True(r.F.Noise.SaveTransmitSetup("Desk", replace: false, "test").Succeeded);
            r.F.Noise.TransmitToggle(Id, "test");
            r.ReceiveUntil(() => !r.Chain.ChangesWaiting, "it to be off");
            r.Receive(20);
            r.F.Spoken.Clear();
            int asked = 0;
            r.F.Noise.PageOffer = (_, _) => { asked++; return NvidiaPageAnswer.Declined; };
            r.F.Noise.TransmitToggle(Id, "test");
            if (setup)
            {
                r.F.Noise.TransmitSetSlotOn(DenoiseFamily.Spectral, true, "test");
                r.F.Noise.ApplyTransmitSetup("Desk", "test");
            }
            else { r.F.Noise.TransmitComputerOffAndBack("test"); r.F.Noise.TransmitComputerOffAndBack("test"); }
            Assert.True(r.F.Noise.TransmitIsOn(Id));
            string reason = Lexicon.Get("audio.noise_surface.unavailable.runtimemissing", ("engine", TxName));
            r.ReceiveUntil(() => r.Said.Any(s => s.StartsWith(reason, StringComparison.Ordinal)), "the reason");
            r.Receive(10);
            Assert.Equal(0, asked);
        }
        finally { try { System.IO.Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void Nothing_is_allocated_where_the_microphone_is_taken()
    {
        using var r = new Rig();
        r.Start();
        r.Over(20, 2);
        r.Receive(5);
        var audio = new float[960];
        long bytes = 0;
        r.Keyed = true;
        for (int i = 0; i < 100; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            r.Chain.Process(audio, 960, 48000, true);
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            var engine = (NvidiaNoiseEngine)r.Bank.EngineFor(0);
            PretendNvidiaRuntime.Until(() => engine.CaughtUpForTest, "the card to answer");
        }
        Assert.Equal(0, bytes);
    }

    /// <summary>Listening to what a send will be: this engine is waited for, so every frame is its own; and with the card away it is the stand-in's.</summary>
    [Fact]
    public void An_audition_hears_what_will_go_on_the_air()
    {
        string Audition(bool cardAway, out bool heard)
        {
            var card = new PretendNvidiaRuntime { Delay = 100 };
            var runtime = card.Computer(out var computer);
            if (cardAway) { runtime.Look("the test"); computer.Adapters = computer.Adapters!.Where(a => !a.IsNvidia).ToList(); runtime.Look("the test"); }
            var catalog = new DenoiseEngineCatalog(new[]
            {
                new DenoiseEngineCatalog().Find(Id)! with
                {
                    Factory = (initial, direction) => new NvidiaNoiseEngine(runtime, initial, new NvidiaNoiseEngine.Options
                    { WaitForAnswers = true, FramesBehind = NvidiaNoiseEngine.FramesBehindIn(direction) }),
                    Probe = _ => runtime.Probe(), LookAgain = null, AfterLook = null, TellHardware = null,
                    StandInsWhen = reason => runtime.StandInsWhen(reason),
                },
                new DenoiseEngineEntry(First, DenoiseSide.Pc, DenoiseFamily.Neural, "audio.denoise." + First, new[] { DenoiseDirection.Transmit },
                    (_, _) => new ChainAuditionTwinTests.Fake(), _ => Unavailability.None),
            });
            using var trace = new HelperTestRig.TraceCapture();
            var result = new ChainAuditionTwin(() => ChainAuditionTwinTests.Setup(neural: Id), () => null, () => catalog, TimeSpan.FromSeconds(20))
                .Process(new float[48000], 48000, CancellationToken.None, null);
            heard = result.Available;
            return string.Join("\n", trace.Lines.Where(l => l.Contains("ChainAuditionTwin", StringComparison.Ordinal)));
        }
        string own = Audition(cardAway: false, out bool ownHeard);
        Assert.True(ownHeard, own);
        Assert.Contains($"Neural {Id}: ({EngineTimings.Note})", own, StringComparison.Ordinal);
        Assert.DoesNotContain("complete", own, StringComparison.Ordinal);           // this one was
        string other = Audition(cardAway: true, out bool otherHeard);
        Assert.True(otherHeard, other);
        Assert.Contains($"Neural {First}: engine frames ", other, StringComparison.Ordinal);
    }

    /// <summary>
    /// The line at the end of an over gives the delay of everything on transmit
    /// together, so while this engine is, or was a moment ago, a part of it there is
    /// no figure in it. The line is the app's own, read off the app's own conditioner.
    /// </summary>
    [Theory]
    [InlineData(Id, 0)]
    [InlineData(Id, 1)]
    [InlineData(Id, 5)]
    [InlineData("nnr", 0)]
    public void The_line_at_the_end_of_an_over_gives_no_delay_this_engine_is_part_of(string engine, int buffersAfterItWasTurnedOff)
    {
        using var r = new Rig();
        var conditioner = Conditioner(r);
        r.F.Noise.TransmitToggle(engine, "test");
        r.ReceiveUntil(() => r.Slot.ProcessingEngineId == engine, "the engine to run");
        var audio = new float[960];
        void Play(int buffers) { for (int i = 0; i < buffers; i++) { Array.Fill(audio, 0.1f); conditioner.Process(audio, 960, 48000); } }
        string Line()
        {
            using var trace = new HelperTestRig.TraceCapture();
            TxAudioConditioning.TraceOverStats(conditioner);
            return Assert.Single(trace.Lines, l => l.Contains("over ended: equaliser", StringComparison.Ordinal));
        }
        TxAudioConditioning.UseChainForTest(r.Chain);
        try
        {
            r.Keyed = true;
            Play(20);
            int delay = conditioner.AppliedDelayFrames;
            if (engine == Id) Assert.Equal(2 * 480 + 100, delay);       // positive control: it is in what the line reads
            r.F.Noise.TransmitToggle(engine, "test");                   // off, in force at the unkey
            r.Keyed = false;
            Play(buffersAfterItWasTurnedOff);
            string line = Line();
            if (engine != Id) { Assert.Contains($"chain delay {delay} frames;", line, StringComparison.Ordinal); return; }
            Assert.Contains($"chain delay ({EngineTimings.Note});", line, StringComparison.Ordinal);
            Assert.DoesNotContain(delay.ToString(System.Globalization.CultureInfo.InvariantCulture), line, StringComparison.Ordinal);
            // The next over is without it, and has its figure again.
            r.Receive(2);
            Assert.Null(r.Slot.LastBufferProcessed ? "it still runs" : null);
            r.Keyed = true;
            Play(5);
            r.Keyed = false;
            Assert.Contains("chain delay 0 frames;", Line(), StringComparison.Ordinal);
        }
        finally { TxAudioConditioning.UseChainForTest(null!); }
    }

    /// <summary>
    /// The delay and whether it may be said are read as one: a delay from an over this
    /// engine was in does not become one that may be said because the chain has since
    /// begun an over without it.
    /// </summary>
    [Fact]
    public void A_delay_is_never_given_by_what_the_chain_says_of_a_later_one()
    {
        using var r = new Rig();
        var conditioner = Conditioner(r);
        r.Start();
        r.Keyed = true;
        var audio = new float[960];
        for (int i = 0; i < 5; i++) { Array.Fill(audio, 0.1f); conditioner.Process(audio, 960, 48000); }
        string Line()
        {
            using var trace = new HelperTestRig.TraceCapture();
            TxAudioConditioning.TraceOverStats(conditioner);
            return Assert.Single(trace.Lines, l => l.Contains("over ended: equaliser", StringComparison.Ordinal));
        }
        TxAudioConditioning.UseChainForTest(r.Chain);
        try
        {
            // The chain goes on; what the conditioner gives is still from before.
            r.F.Noise.TransmitToggle(Id, "test");
            r.Receive(2);
            r.Over(3, 2);
            Assert.False(r.Slot.LastBufferProcessed);
            Assert.Equal(2 * 480 + 100, conditioner.AppliedDelayFrames);  // positive control: the private one
            Assert.Contains($"chain delay ({EngineTimings.Note});", Line(), StringComparison.Ordinal);
            conditioner.Process(audio, 960, 48000);
            Assert.Contains("chain delay 0 frames;", Line(), StringComparison.Ordinal);
        }
        finally { TxAudioConditioning.UseChainForTest(null!); }
    }

    /// <summary>A conditioner with the chain as its noise stage, as the app plugs it in.</summary>
    private static JJPortaudio.TxAudioConditioner Conditioner(Rig r) => new()
    {
        NoiseReducer = (audio, count, rate) => r.Chain.Process(audio, count, rate, r.Keyed),
        NoiseReducerAppliedLatencySamples = () => r.Chain.AppliedLatencySamples,
        NoiseReducerDelayIsPrivate = () => r.Chain.DelayWithheld,
    };

    // ── The microphone's rate ──

    /// <summary>What it costs asks for the faster microphone from when it is on and runs until it really stops, which is the unkey.</summary>
    [Fact]
    public void What_a_frame_costs_counts_from_when_the_engine_is_transmits_until_it_stops_being()
    {
        using var r = new Rig();
        Assert.Null(TxCallbackRate.FrameCost);
        r.Start();
        r.ReceiveUntil(() => TxCallbackRate.FrameCost != null, "the cost");
        Assert.Contains(EngineTimings.Note, TxCallbackRate.FrameCost!.InItsPlace!, StringComparison.Ordinal);
        Assert.Equal(TxCallbackRate.FrameCost.InItsPlace, TxCallbackRate.FrameCost.ToString());
        Assert.Null(TxCallbackRate.HelperFrameCostP99Nanos);             // it is not the helper's

        // Turned off during an over it still runs, and still needs the microphone it has.
        r.Over(3, 2);
        r.F.Noise.TransmitToggle(Id, "test");
        r.Over(20, 2);
        Thread.Sleep(100);
        Assert.NotNull(TxCallbackRate.FrameCost);
        r.ReceiveUntil(() => TxCallbackRate.FrameCost == null, "the cost to be taken back at the unkey");

        r.F.Noise.TransmitToggle(Id, "test");
        r.ReceiveUntil(() => TxCallbackRate.FrameCost != null, "the cost again");
        r.F.Noise.TransmitToggle(First, "test");                         // another engine in its place
        r.ReceiveUntil(() => TxCallbackRate.FrameCost == null, "the cost to be taken back for another engine");
    }

    /// <summary>
    /// A build that was overtaken comes last, when the newer one has long said what
    /// it costs: it was never transmit's, so it says nothing and takes nothing back.
    /// </summary>
    [Fact]
    public void A_build_that_was_overtaken_neither_says_a_cost_nor_takes_one_back()
    {
        using var r = new Rig();
        using var loading = new ManualResetEventSlim();
        using var let = new ManualResetEventSlim();
        int loads = 0;
        r.Card.OnLoad = () => { if (Interlocked.Increment(ref loads) == 1) { loading.Set(); let.Wait(); } return 0; };
        try
        {
            r.F.Noise.TransmitToggle(Id, "test");
            r.ReceiveUntil(() => loading.IsSet, "the first build, which waits for the first look at the computer");
            r.Slot.Select(Id, out _, force: true);
            r.ReceiveUntil(() => TxCallbackRate.FrameCost != null, "the newer one's cost");
            var cost = TxCallbackRate.FrameCost;
            int alive = r.Card.Alive;
            Assert.Equal(2, alive);                                      // positive control: the first is still loading
            let.Set();
            r.ReceiveUntil(() => r.Card.Alive == 1, "the first to end");
            r.Receive(20);
            Thread.Sleep(100);
            Assert.Equal(cost, TxCallbackRate.FrameCost);
        }
        finally { let.Set(); }
    }

    /// <summary>A build waiting for the unkey has not said what it costs: what runs still counts.</summary>
    [Fact]
    public void A_build_that_waits_for_the_unkey_says_nothing_yet()
    {
        using var r = new Rig();
        r.F.Noise.TransmitToggle("nnr", "test");
        r.ReceiveUntil(() => r.Slot.ProcessingEngineId == "nnr", "the other engine");
        r.Over(3, 2);
        r.F.Noise.TransmitToggle(Id, "test");
        PretendNvidiaRuntime.Until(() => { r.Over(1, 2); return r.Chain.ChangesWaiting; }, "the change to wait");
        r.Slot.Select(Id, out _);
        PretendNvidiaRuntime.Until(() => { r.Over(1, 2); return r.Slot.BuildDelivered(Id); }, "the build");
        r.Over(5, 2);
        Thread.Sleep(100);
        Assert.Null(TxCallbackRate.FrameCost);
        r.ReceiveUntil(() => TxCallbackRate.FrameCost != null, "the cost");
    }

    /// <summary>One that gave up, its worker in a call that never returns, needs no microphone; nor does a slot that is closed.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_engine_that_stopped_or_a_slot_that_closed_does_not_hold_the_microphone_to_a_cost(bool closed)
    {
        using var stuck = new ManualResetEventSlim();
        using var r = new Rig(limits: new NvidiaLimits(TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(300)));
        r.F.Dead[First] = r.F.Dead["rnnoise"] = true;
        r.Start();
        r.ReceiveUntil(() => TxCallbackRate.FrameCost != null, "the cost");
        try
        {
            if (closed) r.Slot.CloseAdmission();
            else
            {
                r.Card.OnRun = _ => { stuck.Wait(); return 0; };
                r.Receive(); // returns once it has given up
            }
            r.ReceiveUntil(() => TxCallbackRate.FrameCost == null, "the cost to be taken back");
        }
        finally { stuck.Set(); }
    }

    [Fact]
    public void Only_the_live_catalogs_row_tells_and_only_the_transmit_slot_asks_it()
    {
        Assert.NotNull(new DenoiseEngineCatalog().Find(Id)!.TellFrameCost);
        using (var rig = new HelperTestRig()) Assert.Null(DenoiseEngineCatalog.ForOfflineRender(rig.Host).Find(Id)!.TellFrameCost);
        Assert.Equal((1, 2), (NvidiaNoiseEngine.FramesBehindIn(DenoiseDirection.Receive), NvidiaNoiseEngine.FramesBehindIn(DenoiseDirection.Transmit)));
        // The same row, running on receive.
        var told = new ConcurrentQueue<long?>();
        var card = new PretendNvidiaRuntime();
        var runtime = card.Computer(out _);
        using var f = new NoiseFixture(nvidia: new DenoiseEngineCatalog().Find(Id)! with
        {
            Factory = (initial, _) => new NvidiaNoiseEngine(runtime, initial), Probe = _ => runtime.Probe(),
            LookAgain = null, AfterLook = null, TellHardware = null, TellFrameCost = told.Enqueue,
        });
        f.Pipeline.NeuralSlot.Select(Id, out _);
        f.Pipeline.NeuralSlot.Enabled = true;
        PretendNvidiaRuntime.Until(() => { f.Settle(1); return f.Pipeline.NeuralSlot.RunningEngineId == Id; }, "it to run");
        for (int i = 0; i < 20; i++) { f.Settle(1); Thread.Sleep(5); }
        Assert.Empty(told);
    }
}
