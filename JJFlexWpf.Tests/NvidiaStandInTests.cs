using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Radios.Speech;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #768, step 5: the graphics card goes and comes back. While it is away
/// DeepFilterNet3, or RNNoise, runs in place of NVIDIA noise reduction; the
/// operator is told once each way, and nothing he chose or saved changes.
/// </summary>
public sealed class NvidiaStandInTests
{
    private const string Id = NvidiaRuntime.EngineId, First = "deepfilternet3", Second = "rnnoise";
    public NvidiaStandInTests() => NoiseReductionPerChannelTests.AssertWindowless();

    /// <summary>The app's controller and receive pipeline over the real engine and a pretend card. The test's thread is both the audio's and the UI's.</summary>
    private sealed class Rig : IDisposable
    {
        public readonly PretendNvidiaRuntime Card = new();
        public readonly PretendNvidiaEnvironment Computer;
        public readonly NvidiaRuntime Runtime;
        public readonly NoiseFixture F;
        private readonly SettledOffAudioWriter _writer = new();
        private readonly List<DenoiseSelectionResult> _results = new();
        private readonly List<DisplayAdapter> _fitted;
        public readonly List<DenoiseSelectionResult> Results = new();

        /// <summary>A press's look, in place of the runtime's own.</summary>
        public bool HoldResults { get; set; }
        public Action<Action?>? Look { get; set; }

        public Rig()
        {
            Card.Computer(out Computer);
            _fitted = Computer.Adapters!;
            Runtime = new NvidiaRuntime(Computer) { AdapterSettle = TimeSpan.FromMilliseconds(20) };
            var row = new DenoiseEngineCatalog().Find(Id)! with
            {
                Factory = (initial, _) => new NvidiaNoiseEngine(Runtime, initial, new NvidiaNoiseEngine.Options { WaitForAnswers = true }),
                Probe = _ => Runtime.Probe(),
                LookAgain = then => (Look ?? (t => Runtime.LookBecauseChosen(t)))(then),
                AfterLook = then => Runtime.AfterLook(then),
                AfterFirstLook = then => Runtime.AfterFirstLook(then),
                TellHardware = slot => Runtime.Tell(slot),
                StandInsWhen = reason => Runtime.StandInsWhen(reason),
                NotOnThisComputer = reason => Runtime.NotOnThisComputer(reason),
            };
            F = new NoiseFixture(nvidia: row, writer: _writer);
            F.Noise.PresetStore = new NoiseControllerTests.RoundTwoPresetStore();
            F.Pipeline.SelectionResult += (_, r) => { lock (_results) _results.Add(r); };
            F.Noise.Attach("USB");
            Runtime.Look("the app started");    // the card was there in this run: these tests are about one that went
        }

        public PcDenoiseSlot Slot => F.Pipeline.NeuralSlot;
        public string[] Said => F.Spoken.Said.Select(s => s.Text).ToArray();
        private readonly float[] _audio = new float[960];
        private int _at;

        /// <summary>Buffers of a tone, then what they raised, on the UI's thread.</summary>
        public void Play(int buffers = 1)
        {
            for (int b = 0; b < buffers; b++)
            {
                for (int i = 0; i < 480; i++) _audio[2 * i] = _audio[2 * i + 1] = MathF.Sin(_at++ * 0.05f) * 0.5f;
                F.Pipeline.Process(_audio);
                _writer.Settle();
                List<DenoiseSelectionResult> now;
                lock (_results) { now = _results.ToList(); _results.Clear(); }
                foreach (var r in now) { Results.Add(r); if (!HoldResults) F.Noise.OnSelectionResult(r); }
                F.Clock.RunAll();
            }
        }

        public void PlayUntil(Func<bool> done, string what, int step = 10) => PretendNvidiaRuntime.Until(() => { Play(step); return done(); }, what);
        public void PlayUntilHeard(string id) => PlayUntil(() => Slot.ProcessingEngineId == id, id + " to be heard");
        /// <summary>Long enough for anything still to come.</summary>
        public void PlayOn() { for (int i = 0; i < 30; i++) { Play(5); Thread.Sleep(5); } }

        /// <summary>Windows no longer lists the card, and every call into the runtime fails.</summary>
        public void TakeTheCardOut(bool windowsStillListsIt = false)
        {
            if (!windowsStillListsIt) Computer.Adapters = _fitted.Where(a => !a.IsNvidia).ToList();
            Card.OnRun = _ => NvidiaAfxApi.GraphicsFault;
            Card.OnLoad = () => NvidiaAfxApi.GraphicsFault;
        }

        public void PutItBack(bool itWorks = true)
        {
            Computer.Adapters = _fitted;
            if (!itWorks) return;
            Card.OnRun = _ => 0;
            Card.OnLoad = () => 0;
        }

        /// <summary>Windows says the adapters changed, and the look that follows has ended.</summary>
        public void Changed(int events = 1)
        {
            int looks = Computer.Looks;
            for (int i = 0; i < events; i++) Computer.AdaptersChanged!();
            PlayUntil(() => Computer.Looks > looks, "the adapters to be looked at");
        }

        /// <summary>Everything that is saved, as it would be saved now.</summary>
        public string Saved()
        {
            var config = new AudioOutputConfig { NoiseFavourites = F.Config.NoiseFavourites, NoiseModeMemory = F.Config.NoiseModeMemory };
            ReceiveDenoiseConfig.Map(config, F.Pipeline, save: true);
            F.Noise.SavePreset("now", true, false, PresetCollision.Replace, "test");
            var preset = F.Noise.PresetStore!.Load();
            static string Xml(object o)
            {
                using var text = new System.IO.StringWriter();
                new System.Xml.Serialization.XmlSerializer(o.GetType()).Serialize(text, o);
                return text.ToString();
            }
            F.Spoken.Clear();
            return Xml(config.ReceiveNeural!) + Xml(config.NoiseFavourites) + Xml(config.NoiseModeMemory) + Xml(preset);
        }

        public void Dispose() { F.Dispose(); _writer.Dispose(); }
    }

    /// <summary>The card reports its return, and still does not work, before the stand-in could be told of (found by Codex, #1604).</summary>
    [Fact]
    public void A_stand_in_still_heard_is_said_though_its_engine_was_tried_again_meanwhile()
    {
        using var r = new Rig();
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntilHeard(Id);
        r.PlayOn();
        r.F.Spoken.Clear();
        r.Results.Clear();
        r.HoldResults = true;
        r.TakeTheCardOut();
        r.PlayUntilHeard(First);
        r.PlayOn();
        var old = Assert.Single(r.Results);
        Assert.True(old.Processing);
        Assert.Equal(First, old.StandIn);
        Assert.Empty(r.Said);
        // A report of return starts a new choice, but the card still will not work.
        r.Slot.HardwareChanged(Id, Unavailability.None);
        Assert.False(r.Slot.IsForChoiceNow(old));
        r.F.Noise.OnSelectionResult(old);
        r.HoldResults = false;
        r.PlayOn();
        Assert.Equal(First, r.Slot.ProcessingEngineId);
        Assert.Contains(Started(First), r.Said);
    }
    private static string Name(string id) => Lexicon.Get(new DenoiseEngineCatalog().Find(id)!.LabelKey);
    private static string Started(string other) => Lexicon.Get("audio.noise_surface.stand_in_started", ("engine", Name(Id)), ("other", Name(other)));
    private static string Ended(string other) => Lexicon.Get("audio.noise_surface.stand_in_ended", ("engine", Name(Id)), ("other", Name(other)));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_card_goes_and_comes_back_and_each_is_said_once_and_nothing_saved_changes(bool windowsStillListsIt)
    {
        using var r = new Rig();
        r.F.Noise.ToggleFavourite(Id, "test");
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntilHeard(Id);
        r.PlayOn();
        string before = r.Saved();
        Assert.Contains(Id, before, StringComparison.Ordinal);
        r.Results.Clear();

        r.TakeTheCardOut(windowsStillListsIt);
        r.PlayUntilHeard(First);
        r.PlayOn();
        Assert.Equal(Started(First), Assert.Single(r.Said));
        Assert.Equal(SpeechSubject.NoiseHelperState, r.F.Spoken.Said[0].Subject);
        Assert.Equal(VerbosityLevel.Critical, r.F.Spoken.Said[0].Level);
        Assert.Contains(0, r.F.Spoken.SaidAfter);
        var result = Assert.Single(r.Results);
        Assert.True(result.Processing);
        Assert.Equal((Id, First), (result.EngineId, result.StandIn));
        Assert.Equal((Id, First, First), (r.Slot.ChosenEngineId, r.Slot.RunningEngineId, r.Slot.StandInEngineId));
        Assert.True(r.F.Noise.IsOn(Id));
        Assert.False(r.F.Noise.IsOn(First));
        Assert.Equal(0, r.Card.Alive);
        // What is judged for keeping up is what runs, by its own name.
        Assert.Equal(First, r.F.Pipeline.KeepUpRuleFor(DenoiseFamily.Neural).EngineId);
        Assert.Equal(before, r.Saved());

        r.PutItBack();
        r.Results.Clear();
        r.Changed();
        r.PlayUntilHeard(Id);
        r.PlayOn();
        Assert.Equal(Ended(First), Assert.Single(r.Said));
        Assert.Null(Assert.Single(r.Results).StandIn);
        Assert.Equal("", r.Slot.StandInEngineId);
        Assert.Equal(2, r.Card.Alive);
        Assert.Equal(before, r.Saved());
    }

    [Fact]
    public void The_change_over_is_the_slots_usual_one_and_nothing_jumps_while_it_is_got_ready()
    {
        using var r = new Rig();
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntilHeard(Id);
        r.PlayOn();
        int delay = r.Slot.RunningLatencySamples;
        Assert.NotNull(r.Slot.LastSwitch);
        var last = r.Slot.LastSwitch;
        r.TakeTheCardOut();
        r.PlayUntil(() => r.Slot.RunningGaveUp || r.Slot.StandInEngineId.Length > 0, "the engine to stop", step: 1);
        while (r.Slot.StandInEngineId.Length == 0)
        {
            Assert.Equal((Id, delay), (r.Slot.RunningEngineId, r.Slot.RunningLatencySamples));   // the plain audio, at the delay it had
            r.Play();
            Thread.Sleep(1);
        }
        Assert.NotEqual(last, r.Slot.LastSwitch);
    }

    [Fact]
    public void RNNoise_stands_in_when_DeepFilterNet3_cannot_and_with_neither_the_reason_is_said()
    {
        using (var r = new Rig())
        {
            r.F.Dead[First] = true;
            r.F.Noise.Toggle(Id, "test");
            r.PlayUntilHeard(Id);
            r.F.Spoken.Clear();
            r.TakeTheCardOut();
            r.PlayUntilHeard(Second);
            r.PlayOn();
            Assert.Equal(Started(Second), Assert.Single(r.Said));
        }
        using (var r = new Rig())
        {
            r.F.Dead[First] = r.F.Dead[Second] = true;
            r.F.Noise.Toggle(Id, "test");
            r.PlayUntilHeard(Id);
            int delay = r.Slot.RunningLatencySamples;
            r.F.Spoken.Clear();
            r.TakeTheCardOut();
            r.PlayUntil(() => r.Said.Length > 0, "the reason to be said");
            r.PlayOn();
            Assert.StartsWith(Lexicon.Get("audio.noise_surface.unavailable.nosupportedgpu", ("engine", Name(Id))), Assert.Single(r.Said));
            Assert.Equal((Id, delay), (r.Slot.RunningEngineId, r.Slot.RunningLatencySamples));
            // A try on a card that fails again is not told as a second loss.
            r.F.Spoken.Clear();
            r.PutItBack(itWorks: false);
            r.Changed();
            r.PlayOn();
            Assert.Empty(r.Said);
            // And the card's return still brings it back.
            r.PutItBack();
            r.Changed();
            r.PlayUntilHeard(Id);
        }
    }

    /// <summary>The card had gone when JJ Flexible put the saved choice back: nobody pressed anything.</summary>
    [Fact]
    public void A_saved_choice_whose_card_is_away_when_it_is_put_back_gets_its_stand_in_once_however_often_the_mode_changes()
    {
        using var r = new Rig();
        r.TakeTheCardOut();
        r.Slot.Select(Id, out _);
        r.Slot.Enabled = true;
        r.PlayUntilHeard(First);
        r.PlayOn();
        Assert.Equal(Started(First), Assert.Single(r.Said));
        r.F.Spoken.Clear();
        for (int i = 0; i < 2; i++)
        {
            r.Slot.Select(Second, out _);            // what a mode, a preset or the 0 key does
            r.PlayUntilHeard(Second);
            r.Slot.Select(Id, out _);
            r.PlayUntilHeard(First);
        }
        Assert.Empty(r.Said);
    }

    /// <summary>Nothing could run at the start, so the slot stands empty: a card that comes and fails is not reported as another start that failed.</summary>
    [Fact]
    public void A_try_nobody_asked_for_that_fails_in_an_empty_slot_is_not_reported()
    {
        using var r = new Rig();
        r.F.Dead[First] = r.F.Dead[Second] = true;
        r.TakeTheCardOut();
        r.Slot.Select(Id, out _);
        r.Slot.Enabled = true;
        r.PlayUntil(() => r.Results.Count > 0, "the start to fail");
        r.PlayOn();
        Assert.True(Assert.Single(r.Results).SlotStopped);
        r.Results.Clear();
        int tries = 0;
        r.PutItBack(itWorks: false);
        r.Card.OnCreate = () => { Interlocked.Increment(ref tries); return NvidiaAfxApi.GraphicsFault; };
        r.Changed();
        r.PlayUntil(() => Volatile.Read(ref tries) > 0, "the engine to be tried");
        r.PlayOn();
        Assert.Empty(r.Results);
    }

    [Fact]
    public void A_press_is_answered_first_and_then_the_stand_in_is_named_each_time_it_is_chosen()
    {
        using var r = new Rig();
        r.TakeTheCardOut();
        r.Runtime.Look("the test");                  // known before the press, as after a start
        for (int press = 0; press < 2; press++)
        {
            r.F.Spoken.Clear();
            r.F.Noise.Toggle(Id, "test");
            r.PlayUntil(() => r.Said.Contains(Started(First)), "the stand-in to be named");
            r.PlayOn();
            Assert.Equal(2, r.Said.Length);
            Assert.StartsWith(Lexicon.Get("audio.noise_surface.unavailable.nosupportedgpu", ("engine", Name(Id))), r.Said[0]);
            r.F.Noise.Toggle(Id, "test");
            r.Play(5);
        }
    }

    /// <summary>The look a press waits for takes longer than the stand-in does to start: what was pressed is still answered first.</summary>
    [Fact]
    public void A_stand_in_that_is_there_before_the_answer_waits_for_it()
    {
        using var r = new Rig();
        r.TakeTheCardOut();
        r.Runtime.Look("the test");
        Action? ended = null;
        r.Look = then => ended = then;
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntilHeard(First);
        r.PlayOn();
        Assert.Empty(r.Said);
        ended!();
        r.PlayOn();
        Assert.Equal(2, r.Said.Length);
        Assert.StartsWith(Lexicon.Get("audio.noise_surface.unavailable.nosupportedgpu", ("engine", Name(Id))), r.Said[0]);
        Assert.Equal(Started(First), r.Said[1]);
    }

    /// <summary>Another engine that could not start is not tried again because a card came.</summary>
    [Fact]
    public void A_change_of_the_card_is_nothing_to_another_engine()
    {
        using var r = new Rig();
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntilHeard(Id);
        r.F.Dead[Second] = true;
        r.Results.Clear();
        r.F.Noise.Toggle(Second, "test");
        r.PlayUntil(() => r.Results.Count > 0, "the other engine to fail");
        r.PlayOn();
        int built = r.F.Built.Count(id => id == Second);
        r.Changed();
        r.PlayOn();
        Assert.Equal(built, r.F.Built.Count(id => id == Second));
    }

    [Fact]
    public void Choosing_another_engine_ends_it_and_the_cards_return_changes_nothing_then()
    {
        using var r = new Rig();
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntilHeard(Id);
        r.TakeTheCardOut();
        r.PlayUntilHeard(First);
        r.F.Noise.Toggle(First, "test");             // the one that was standing in, now chosen
        r.PlayOn();
        Assert.Equal((First, First, ""), (r.Slot.ChosenEngineId, r.Slot.ProcessingEngineId, r.Slot.StandInEngineId));
        Assert.True(r.F.Noise.IsOn(First));
        r.F.Spoken.Clear();
        int built = r.Card.Created;
        r.PutItBack();
        r.Changed();
        r.PlayOn();
        Assert.Empty(r.Said);
        Assert.Equal((First, First, built), (r.Slot.ChosenEngineId, r.Slot.ProcessingEngineId, r.Card.Created));
    }

    /// <param name="again">What the runtime answers when the engine is tried on the card that is back: an error of its own, or that it finds no card.</param>
    [Theory]
    [InlineData(NvidiaAfxApi.GraphicsFault)]
    [InlineData(NvidiaAfxApi.NoSupportedCard)]
    public void A_card_that_fails_again_is_left_until_the_next_change_and_nothing_is_said_or_heard_of_the_try(int again)
    {
        using var r = new Rig();
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntilHeard(Id);
        r.TakeTheCardOut();
        r.PlayUntilHeard(First);
        r.PlayOn();
        r.F.Spoken.Clear();
        r.Results.Clear();
        var bank = r.Slot.RunningBankForTest;
        int tries = 0;
        r.PutItBack(itWorks: false);
        r.Card.OnCreate = () => { Interlocked.Increment(ref tries); return again; };
        r.Changed();
        r.PlayUntil(() => Volatile.Read(ref tries) > 0, "the engine to be tried");
        r.PlayOn();
        Assert.InRange(tries, 1, 2);                        // one try, of two channels
        int tried = tries;
        r.PlayOn();
        Assert.Equal(tried, tries);
        Assert.Empty(r.Said);
        Assert.Empty(r.Results);
        Assert.Same(bank, r.Slot.RunningBankForTest);

        r.Card.OnCreate = () => 0;
        r.PutItBack();
        r.Changed();
        r.PlayUntilHeard(Id);
        Assert.Equal(Ended(First), r.Said.Last());
    }

    [Theory]
    [InlineData(Unavailability.DriverTooOld)]
    [InlineData(Unavailability.RuntimeMissing)]
    [InlineData(Unavailability.InitFailed)]
    public void Nothing_stands_in_for_what_the_operator_puts_right(Unavailability reason)
    {
        using var r = new Rig();
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntilHeard(Id);
        r.PlayOn();
        r.F.Spoken.Clear();
        if (reason == Unavailability.DriverTooOld) r.Computer.Adapters = new() { new(PretendNvidiaEnvironment.Card, "31.0.15.0001") };
        if (reason == Unavailability.RuntimeMissing) r.Computer.Files.Clear();
        r.Card.OnRun = _ => 1;
        r.PlayUntil(() => r.Said.Length > 0, "the reason to be said");
        r.PlayOn();
        Assert.Equal(reason, r.Runtime.Probe());
        Assert.Single(r.Said);
        Assert.Equal("", r.Slot.StandInEngineId);
        Assert.False(Assert.Single(r.Results, x => x.SlotStopped).Processing);
        foreach (var other in Enum.GetValues<Unavailability>())
            Assert.Equal(other is Unavailability.CardLost or Unavailability.NoSupportedGpu or Unavailability.GpuTooOld, r.Runtime.StandInsWhen(other) != null);
    }

    /// <summary>The card is taken out and its engine has noticed nothing: Windows' word is enough.</summary>
    [Fact]
    public void A_card_Windows_no_longer_lists_is_left_before_the_engine_notices()
    {
        using var r = new Rig();
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntilHeard(Id);
        r.F.Spoken.Clear();
        r.Computer.Adapters = new();
        r.Changed();
        r.PlayUntilHeard(First);
        r.PlayOn();
        Assert.Equal(Started(First), Assert.Single(r.Said));

        // Another adapter comes or goes while it runs: nothing is built and nothing said.
        r.PutItBack();
        r.Changed();
        r.PlayUntilHeard(Id);
        r.PlayOn();
        r.F.Spoken.Clear();
        int built = r.Card.Created;
        r.Changed();
        r.PlayOn();
        Assert.Equal(built, r.Card.Created);
        Assert.Empty(r.Said);
    }

    public enum Stage { Building, Waiting, WarmingUp }

    /// <summary>
    /// The card is back before the stand-in has taken over. Nothing else would ask
    /// for the engine again: it has to be tried now, or the stand-in stays with the
    /// card in place.
    /// </summary>
    [Theory]
    [InlineData(Stage.Building, true)]
    [InlineData(Stage.Waiting, true)]
    [InlineData(Stage.WarmingUp, true)]
    [InlineData(Stage.Building, false)]
    [InlineData(Stage.Waiting, false)]
    [InlineData(Stage.WarmingUp, false)]
    public void A_card_that_is_back_before_its_stand_in_is_heard_brings_the_engine_and_not_the_stand_in(Stage stage, bool itRan)
    {
        using var r = new Rig();
        using var building = new ManualResetEventSlim();
        using var let = new ManualResetEventSlim();
        if (itRan)
        {
            r.F.Noise.Toggle(Id, "test");
            r.PlayUntilHeard(Id);
        }
        else
        {
            r.F.Noise.Toggle("nnr", "test");
            r.PlayUntilHeard("nnr");
        }
        r.PlayOn();
        r.F.Spoken.Clear();
        if (stage == Stage.Building) r.F.BeforeBuild = id => { if (id == First) { building.Set(); let.Wait(); } };
        // Windows no longer lists the card; the engine that runs has noticed nothing.
        r.Computer.Adapters = new();
        Assert.Equal(Unavailability.NoSupportedGpu, r.Runtime.Look("the test").Reason);
        if (itRan) r.Slot.HardwareChanged(Id, Unavailability.NoSupportedGpu);
        else r.Slot.Select(Id, out _);
        if (stage == Stage.Building) Assert.True(building.Wait(20_000));
        else PretendNvidiaRuntime.Until(() => r.Slot.BuildDelivered(Id), "the stand-in to be ready");
        if (stage == Stage.WarmingUp) r.Play(2);
        Assert.Equal(itRan ? Id : "nnr", r.Slot.RunningEngineId);       // positive control: it is not heard yet
        Assert.Contains(First, stage == Stage.Building ? new[] { First } : r.F.Built.ToArray());

        r.PutItBack();
        Assert.Equal(Unavailability.None, r.Runtime.Look("the test").Reason);
        r.Slot.HardwareChanged(Id, Unavailability.None);
        r.Slot.HardwareChanged(Id, Unavailability.None);                // Windows may say it twice
        let.Set();
        r.PlayOn();
        r.PlayUntil(() => r.Slot.ProcessingEngineId == Id && r.Slot.StandInEngineId == "", "the engine itself");
        r.PlayOn();
        Assert.Equal((Id, Id, ""), (r.Slot.ChosenEngineId, r.Slot.ProcessingEngineId, r.Slot.StandInEngineId));
        Assert.DoesNotContain(Started(First), r.Said);
        Assert.False(r.Slot.RunningGaveUp);
    }

    /// <summary>
    /// The card is back, and gone again before the engine is heard: what was on its
    /// way is thrown away, the stand-in is not touched, and nothing is said until the
    /// card is back for good.
    /// </summary>
    [Theory]
    [InlineData(Stage.Building)]
    [InlineData(Stage.Waiting)]
    [InlineData(Stage.WarmingUp)]
    public void A_card_that_goes_again_before_the_engine_is_heard_leaves_the_stand_in_where_it_is(Stage stage)
    {
        using var r = new Rig();
        using var loading = new ManualResetEventSlim();
        using var let = new ManualResetEventSlim();
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntilHeard(Id);
        r.TakeTheCardOut();
        r.PlayUntilHeard(First);
        r.PlayOn();
        PretendNvidiaRuntime.Until(() => r.Card.Alive == 0, "the first engine to end");
        r.F.Spoken.Clear();
        r.Results.Clear();
        var bank = r.Slot.RunningBankForTest;
        r.PutItBack();
        if (stage == Stage.Building) r.Card.OnLoad = () => { loading.Set(); let.Wait(); return 0; };
        Assert.Equal(Unavailability.None, r.Runtime.Look("the test").Reason);
        r.Slot.HardwareChanged(Id, Unavailability.None);
        if (stage == Stage.Building) Assert.True(loading.Wait(20_000));
        else PretendNvidiaRuntime.Until(() => r.Slot.BuildDelivered(Id), "the engine to be ready");
        if (stage == Stage.WarmingUp) { r.Play(2); Assert.True(r.Slot.BuildDelivered(Id)); }
        Assert.Same(bank, r.Slot.RunningBankForTest);                    // positive control: it is not heard yet

        // Windows no longer lists the card. The runtime itself has noticed nothing.
        r.Computer.Adapters = new();
        Assert.Equal(Unavailability.NoSupportedGpu, r.Runtime.Look("the test").Reason);
        r.Slot.HardwareChanged(Id, Unavailability.NoSupportedGpu);
        let.Set();
        r.PlayOn();
        Assert.Same(bank, r.Slot.RunningBankForTest);
        Assert.Equal((Id, First, First), (r.Slot.ChosenEngineId, r.Slot.ProcessingEngineId, r.Slot.StandInEngineId));
        Assert.Empty(r.Said);
        Assert.Empty(r.Results);
        PretendNvidiaRuntime.Until(() => r.Card.Alive == 0, "the thrown away engine to end");

        r.PutItBack();
        r.Changed();
        r.PlayUntilHeard(Id);
        r.PlayOn();
        Assert.Equal(Ended(First), Assert.Single(r.Said));
    }

    /// <summary>The same with nothing standing in yet: what ran before carries on, and the stand-in is brought and told, once.</summary>
    [Fact]
    public void A_card_that_goes_while_the_engine_waits_to_be_heard_for_the_first_time_brings_the_stand_in()
    {
        using var r = new Rig();
        r.F.Noise.Toggle("nnr", "test");
        r.PlayUntilHeard("nnr");
        r.Slot.Select(Id, out _);
        PretendNvidiaRuntime.Until(() => r.Slot.BuildDelivered(Id), "the engine to be ready");
        r.F.Spoken.Clear();
        r.Computer.Adapters = new();
        r.Runtime.Look("the test");
        r.Slot.HardwareChanged(Id, Unavailability.NoSupportedGpu);
        r.PlayUntil(() => r.Slot.RunningEngineId != "nnr", "another engine", step: 1);
        Assert.Equal(First, r.Slot.RunningEngineId);
        r.PlayOn();
        Assert.Equal(Started(First), Assert.Single(r.Said));
    }

    /// <summary>
    /// Turned off and on again on receive: the model still remembers a trace of what
    /// was heard before it went off, and none of it is heard after it is on again.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nothing_from_before_it_was_turned_off_is_heard_after_it_is_turned_on(bool shifter)
    {
        using var r = new Rig();
        r.Card.Memory = 960;
        r.Slot.ShifterOverrideForTest = shifter;
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntilHeard(Id);
        r.Play(20);
        var audio = new float[960];
        float Loudest(int buffers)
        {
            float most = 0;
            for (int b = 0; b < buffers; b++)
            {
                Array.Clear(audio);
                r.F.Pipeline.Process(audio);
                foreach (float x in audio) most = Math.Max(most, Math.Abs(x));
            }
            return most;
        }
        r.Slot.Enabled = false;
        Loudest(30);
        Assert.Equal("", r.Slot.ProcessingEngineId);                     // positive control: it was off
        r.Slot.Enabled = true;
        Assert.Equal(0, Loudest(60));
        Assert.Equal(Id, r.Slot.ProcessingEngineId);
    }

    /// <summary>The card is back while the engine is being tried without it: that try fails, and another is made.</summary>
    [Fact]
    public void A_card_that_is_back_while_the_engine_is_being_tried_without_it_is_not_missed()
    {
        using var r = new Rig();
        using var trying = new ManualResetEventSlim();
        using var let = new ManualResetEventSlim();
        r.F.Noise.Toggle("nnr", "test");
        r.PlayUntilHeard("nnr");
        r.Card.OnLoad = () => { trying.Set(); let.Wait(); return NvidiaAfxApi.NoSupportedCard; };
        r.Slot.Select(Id, out _);
        Assert.True(trying.Wait(20_000));
        r.Card.OnLoad = () => 0;
        r.Slot.HardwareChanged(Id, Unavailability.None);
        let.Set();
        r.PlayUntil(() => r.Slot.RunningEngineId is Id or First, "an engine");
        r.PlayOn();
        Assert.Equal((Id, ""), (r.Slot.ProcessingEngineId, r.Slot.StandInEngineId));
    }

    /// <summary>The card came back and is gone again before the engine that was tried for it could run, and nothing can stand in: the loss, of which nobody was told, is told.</summary>
    [Fact]
    public void A_loss_nobody_was_told_of_is_told_when_the_try_that_followed_it_fails_too()
    {
        using var r = new Rig();
        r.F.Dead[Second] = true;
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntilHeard(Id);
        r.PlayOn();
        r.F.Spoken.Clear();
        r.Computer.Adapters = new();
        r.Runtime.Look("the test");
        r.Slot.HardwareChanged(Id, Unavailability.NoSupportedGpu);
        PretendNvidiaRuntime.Until(() => r.Slot.BuildDelivered(Id), "the stand-in to be ready");
        r.F.Dead[First] = true;
        r.PutItBack();
        r.TakeTheCardOut();                                             // back for a moment only
        r.Slot.HardwareChanged(Id, Unavailability.None);
        r.PlayUntil(() => r.Said.Length > 0, "the reason to be said");
        r.PlayOn();
        Assert.StartsWith(Lexicon.Get("audio.noise_surface.unavailable.nosupportedgpu", ("engine", Name(Id))), Assert.Single(r.Said));
    }

    /// <summary>The card goes while the engine is still warming up over another: that one carries on until the stand-in is ready.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_card_that_goes_during_the_warm_up_leaves_what_ran_before_until_the_stand_in_is_ready(bool shifter)
    {
        using var r = new Rig();
        r.Slot.ShifterOverrideForTest = shifter;
        r.F.Noise.Toggle("nnr", "test");
        r.PlayUntilHeard("nnr");
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntil(() => r.Slot.BuildDelivered(Id), "the engine to be warming", step: 1);
        Assert.Equal("nnr", r.Slot.RunningEngineId);
        r.F.Spoken.Clear();
        r.TakeTheCardOut();
        while (r.Slot.StandInEngineId.Length == 0)
        {
            Assert.Equal("nnr", r.Slot.ProcessingEngineId);
            r.Play();
            Thread.Sleep(1);
        }
        r.PlayOn();
        Assert.Equal(Started(First), Assert.Single(r.Said));
    }

    [Fact]
    public void What_is_active_and_the_engines_row_name_the_stand_in()
    {
        using var r = new Rig();
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntilHeard(Id);
        string stands = Lexicon.Get("audio.noise_surface.active.stand_in", ("engine", Name(Id)), ("other", Name(First)));
        Assert.DoesNotContain(stands, r.F.Noise.ActiveSummary(), StringComparison.Ordinal);
        r.TakeTheCardOut();
        r.PlayUntilHeard(First);
        Assert.Contains(stands, r.F.Noise.ActiveSummary(), StringComparison.Ordinal);
        Assert.Equal(stands.TrimEnd('.'), r.F.Noise.EngineRowText(Id, DenoiseDirection.Receive));
    }

    // ── The watch ──

    private sealed class Listener : IDenoiseHardwareListener
    {
        public readonly List<Unavailability> Told = new();
        public void HardwareChanged(string engineId, Unavailability reason) { Assert.Equal(Id, engineId); lock (Told) Told.Add(reason); }
        public int Count { get { lock (Told) return Told.Count; } }
    }

    [Fact]
    public void Several_changes_together_are_one_look_and_a_failure_is_forgotten_with_them()
    {
        var card = new PretendNvidiaRuntime();
        card.Computer(out var computer);
        var runtime = new NvidiaRuntime(computer) { AdapterSettle = TimeSpan.FromMilliseconds(200) };
        Assert.Null(computer.AdaptersChanged);
        runtime.Look("the test");
        Assert.NotNull(computer.AdaptersChanged);
        var listener = new Listener();
        runtime.Tell(listener);
        runtime.NoteFailure(Unavailability.CardLost, "the test's");
        Assert.Equal(Unavailability.CardLost, runtime.Look("the test").Reason);
        int looks = computer.Looks;
        for (int i = 0; i < 5; i++) computer.AdaptersChanged!();
        PretendNvidiaRuntime.Until(() => listener.Count > 0, "the listener to be told");
        Thread.Sleep(300);
        Assert.Equal(Unavailability.None, Assert.Single(listener.Told));
        Assert.Equal(looks + 1, computer.Looks);

        // A card that is too old does not get younger.
        runtime.NoteFailure(Unavailability.GpuTooOld, "the test's");
        runtime.Look("the test");
        computer.AdaptersChanged!();
        PretendNvidiaRuntime.Until(() => listener.Count > 1, "the listener to be told again");
        Assert.Equal(Unavailability.GpuTooOld, listener.Told[1]);
        GC.KeepAlive(listener);
    }

    /// <summary>
    /// The real watch, against Windows alone: it takes the registration, and the
    /// interface it names is one the adapters of this computer have. That Windows
    /// then calls when a card goes needs a card to go, and is not tested here.
    /// </summary>
    [Fact]
    public void Windows_takes_the_watch_and_the_adapters_here_have_what_it_watches()
    {
        new WindowsNvidiaEnvironment().WatchAdapters(() => { });
        if (new WindowsNvidiaEnvironment().DisplayAdapters() is { Count: > 0 }) Assert.True(WindowsNvidiaEnvironment.HasWatchedAdapters());
    }
}
