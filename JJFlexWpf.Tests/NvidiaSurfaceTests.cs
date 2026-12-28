using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using JJFlexWpf.Tests.Infrastructure;
using JJTrace;
using Radios;
using Radios.Speech;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #768, step 2: the engine among the app's own surfaces. What a press says,
/// when NVIDIA's page is offered and when it never is, the level keys, the
/// slot when the engine stops, the "cannot keep up" warning and the speed test.
/// </summary>
public sealed class NvidiaSurfaceTests
{
    private const string Id = NvidiaRuntime.EngineId;
    public NvidiaSurfaceTests() => NoiseReductionPerChannelTests.AssertWindowless();

    // ── The offer ──

    /// <summary>A controller whose look at the computer finds what the test says, when the test says.</summary>
    private sealed class Rig : IDisposable
    {
        public readonly NoiseFixture F;
        public readonly List<string> Asked = new();
        public readonly List<Action?> Looks = new();
        public NvidiaPageAnswer Answer = NvidiaPageAnswer.Declined;

        public Rig(Unavailability reason, int latency = 0)
        {
            F = new NoiseFixture(nvidiaLatency: latency);
            F.Unavailable[Id] = reason;
            F.LookAgain = then => Looks.Add(then);
            F.Noise.PageOffer = (why, _) => { Asked.Add(why); return Answer; };
        }

        /// <summary>The look at the computer comes back, and the UI's thread gets to it.</summary>
        public void LookEnds() { foreach (var then in Looks) then?.Invoke(); Looks.Clear(); F.Clock.RunAll(); }
        public string[] Said => F.Spoken.Said.Select(s => s.Text).ToArray();
        public void Dispose() => F.Dispose();
    }

    private static string Reason(string key) => Lexicon.Get($"audio.noise_surface.unavailable.{key}", ("engine", Lexicon.Get("audio.denoise.nvidia_afx")));

    [Theory]
    [InlineData(Unavailability.RuntimeMissing, "runtimemissing")]
    [InlineData(Unavailability.RuntimeTooOld, "runtimetooold")]
    [InlineData(Unavailability.DriverTooOld, "drivertooold")]
    public void Turning_it_on_without_what_it_needs_says_why_in_the_question_and_offers_the_page_once(Unavailability reason, string key)
    {
        using var r = new Rig(reason);
        r.F.Noise.Toggle(Id, "test");
        Assert.Empty(r.Asked);
        Assert.Empty(r.Said);           // the operator may have installed it since: nothing is said until it has looked
        r.LookEnds();
        Assert.StartsWith(Reason(key), Assert.Single(r.Asked));
        Assert.Equal(Lexicon.Get("audio.noise_offer.nvidia.declined"), Assert.Single(r.Said));
        Assert.Equal(SpeechSubject.NoiseUnavailable, r.F.Spoken.Said[0].Subject);
        Assert.Equal(Id, r.F.Pipeline.NeuralSlot.ChosenEngineId); // still the operator's choice

        // The slot's own failure says nothing more about it, and pressing it off and on asks again.
        r.F.Clock.RunAll();
        r.F.Noise.Toggle(Id, "test");
        r.F.Spoken.Clear();
        r.Answer = NvidiaPageAnswer.Opened;
        r.F.Noise.Toggle(Id, "test");
        r.LookEnds();
        Assert.Equal(2, r.Asked.Count);
        Assert.Equal(Lexicon.Get("audio.noise_offer.nvidia.opened"), Assert.Single(r.Said));
    }

    [Fact]
    public void When_the_look_finds_it_has_been_installed_the_press_is_answered_as_any_other()
    {
        using var r = new Rig(Unavailability.RuntimeMissing);
        r.F.Noise.Toggle(Id, "test");
        r.F.Unavailable.Remove(Id);
        r.LookEnds();
        Assert.Empty(r.Asked);
        Assert.StartsWith("NVIDIA noise reduction on", Assert.Single(r.Said));
    }

    [Fact]
    public void Nothing_is_offered_while_transmitting_and_the_reason_is_still_said()
    {
        using var r = new Rig(Unavailability.RuntimeMissing);
        r.F.Radio.Transmitting = true;
        r.F.Noise.Toggle(Id, "test");
        r.LookEnds();
        Assert.Empty(r.Asked);
        Assert.StartsWith(Reason("runtimemissing"), Assert.Single(r.Said));
    }

    [Theory]
    [InlineData(Unavailability.NoSupportedGpu, "nosupportedgpu")]
    [InlineData(Unavailability.GpuTooOld, "gputooold")]
    [InlineData(Unavailability.CardLost, "cardlost")]
    [InlineData(Unavailability.ModelMissing, "modelmissing")]
    public void Nothing_is_offered_for_a_reason_the_page_cannot_mend(Unavailability reason, string key)
    {
        using var r = new Rig(reason);
        r.F.Noise.Toggle(Id, "test");
        r.LookEnds();
        Assert.Empty(r.Asked);
        Assert.StartsWith(Reason(key), Assert.Single(r.Said));
    }

    [Fact]
    public void Moving_through_a_list_onto_it_never_offers_and_leaving_before_the_look_ends_says_nothing()
    {
        using var r = new Rig(Unavailability.RuntimeMissing);
        r.F.Noise.Toggle("rnnoise", "test");
        r.F.Spoken.Clear();
        r.F.Noise.ChooseSlotEngine(DenoiseFamily.Neural, Id, "home");
        r.F.Clock.RunAll();             // the choice settles
        Assert.Single(r.Looks);         // positive control: it did look
        r.LookEnds();
        Assert.Empty(r.Asked);
        Assert.StartsWith(Reason("runtimemissing"), Assert.Single(r.Said));

        r.F.Noise.Toggle("rnnoise", "test");
        r.F.Spoken.Clear();
        r.F.Noise.Toggle(Id, "test");
        r.F.Noise.Toggle("rnnoise", "test");
        int said = r.Said.Length;
        r.LookEnds();
        Assert.Empty(r.Asked);
        Assert.DoesNotContain(r.Said.Skip(said), s => s.Contains("NVIDIA", StringComparison.Ordinal));
    }

    private static readonly DenoiseSelectionResult Runs = new(DenoiseDirection.Receive, DenoiseFamily.Neural, Id, true, null);
    private static readonly DenoiseSelectionResult Stopped = new(DenoiseDirection.Receive, DenoiseFamily.Neural, Id, false, "gave-up") { SlotStopped = true };

    /// <summary>The question belongs to the press. Once the engine has started, or was turned off, or another took its place, a reason found later is said and nothing is asked.</summary>
    [Theory]
    [InlineData("started")]
    [InlineData("off and on again by a mode or a preset")]
    [InlineData("replaced and put back by a mode or a preset")]
    [InlineData("the look found nothing wrong")]
    public void The_offer_goes_with_its_press_and_never_comes_up_later(string what)
    {
        using var r = new Rig(Unavailability.None);
        r.F.Noise.Toggle(Id, "test");
        var slot = r.F.Pipeline.NeuralSlot;
        switch (what)
        {
            case "started": r.F.Noise.OnSelectionResult(Runs); break;
            case "the look found nothing wrong": r.LookEnds(); break;
            // The slot is put back as those do it: without a press.
            case "off and on again by a mode or a preset": r.F.Noise.Toggle(Id, "test"); slot.Enabled = true; break;
            default: r.F.Noise.Toggle("rnnoise", "test"); slot.Select(Id, out _); break;
        }
        Assert.True(slot.Enabled && slot.ChosenEngineId == Id);
        r.F.Spoken.Clear();
        r.F.Unavailable[Id] = Unavailability.RuntimeMissing;      // hours later: uninstalled
        r.F.Noise.OnSelectionResult(Stopped);
        Assert.Empty(r.Asked);
        Assert.StartsWith(Reason("runtimemissing"), Assert.Single(r.Said));
    }

    /// <summary>The press's answer goes with it too: a look that ends after the radio, the mode or a preset has changed says nothing, though the same engine is chosen again.</summary>
    [Theory]
    [InlineData("a disconnect", false)]
    [InlineData("a mode", false)]
    [InlineData("a preset", false)]
    [InlineData("nothing", true)]
    [InlineData("an engine in the other slot", true)]
    public void A_look_that_ends_after_a_disconnect_a_mode_or_a_preset_answers_nobody(string what, bool answered)
    {
        using var r = new Rig(Unavailability.RuntimeMissing);
        r.F.Noise.PresetStore = new NoiseControllerTests.RoundTwoPresetStore();
        r.F.Noise.Attach("USB");
        r.F.Noise.Toggle("rnnoise", "test");
        r.F.Clock.RunAll();
        Assert.NotNull(r.F.Noise.SavePreset("quiet", true, false, PresetCollision.Ask, "test"));
        r.F.Noise.Toggle(Id, "test");
        Assert.Single(r.Looks);
        r.F.Spoken.Clear();
        switch (what)
        {
            case "a disconnect": r.F.Noise.Detach(); r.F.Noise.Attach("USB"); break;
            case "a mode": r.F.Radio.Mode = "CW"; r.F.Noise.OnModeChanged("CW"); break;
            case "a preset": r.F.Noise.ApplyPreset("quiet", "test"); break;
            case "an engine in the other slot": r.F.Noise.Toggle("nr4", "test"); break;
        }
        r.F.Clock.RunAll();
        var slot = r.F.Pipeline.NeuralSlot;                     // what remembered the choice puts it back, without a press
        slot.Select(Id, out _);
        slot.Enabled = true;
        r.F.Spoken.Clear();
        r.Asked.Clear();
        if (!answered)
        {
            // Nor does the answer still owed keep the engine's own failure from being said.
            r.F.Noise.OnSelectionResult(Stopped);
            Assert.StartsWith(Reason("runtimemissing"), Assert.Single(r.Said));
            r.F.Spoken.Clear();
        }
        r.LookEnds();
        Assert.Equal(answered, r.Asked.Count + r.Said.Count(s => s.Contains("NVIDIA", StringComparison.Ordinal)) > 0);
    }

    /// <summary>Positive control for the one above: nothing happened since the press, so the same failure does ask.</summary>
    [Fact]
    public void A_start_that_fails_for_want_of_the_runtime_asks_while_the_press_stands()
    {
        using var r = new Rig(Unavailability.None);
        r.F.Noise.Toggle(Id, "test");
        r.F.Unavailable[Id] = Unavailability.RuntimeMissing;
        r.F.Noise.OnSelectionResult(Stopped);
        Assert.Single(r.Asked);
    }

    /// <summary>With PC audio off no slot tries the engine, so the look's own answer is the one that is given, now and not when PC audio comes on.</summary>
    [Fact]
    public void With_PC_audio_off_a_reason_the_look_finds_is_dealt_with_at_once()
    {
        using var r = new Rig(Unavailability.None);
        r.F.Radio.PcAudioOn = false;
        r.F.Noise.Toggle(Id, "test");
        r.F.Unavailable[Id] = Unavailability.RuntimeMissing;
        r.LookEnds();
        Assert.Single(r.Asked);
        r.F.Spoken.Clear();
        r.F.Noise.OnSelectionResult(Stopped);
        Assert.Single(r.Asked);
        Assert.Empty(r.Said);
    }

    // ── Its delay, said once it runs ──

    private static string Delay(int ms) => "NVIDIA noise reduction. " + Lexicon.Get("audio.noise_surface.delay_clause", ("ms", ms));

    [Fact]
    public void Its_delay_is_said_once_when_it_runs_after_whatever_is_being_said_and_is_kept_out_of_the_log()
    {
        using var r = new Rig(Unavailability.None, latency: 1920);
        r.F.Noise.Toggle(Id, "test");
        r.LookEnds();
        Assert.StartsWith("NVIDIA noise reduction on", Assert.Single(r.Said)); // not known yet, and not guessed
        Assert.DoesNotContain("milliseconds", r.Said[0]);
        r.F.Settle();
        r.F.Spoken.Clear();
        r.F.Noise.OnSelectionResult(Runs);
        r.F.Noise.OnSelectionResult(Runs);
        Assert.Equal(Delay(40), Assert.Single(r.Said));
        Assert.Contains(0, r.F.Spoken.SaidAfter);
        string line = WithheldText.Shared("PacedDelivery: #1 heard '" + r.Said[0] + "'");
        Assert.Equal("PacedDelivery: #1 heard 'NVIDIA noise reduction. (" + EngineTimings.Note + ")'", line);
        // Turned off and on again: said again, as the other engines' is.
        r.F.Noise.Toggle(Id, "test");
        r.F.Noise.Toggle(Id, "test");
        r.F.Spoken.Clear();
        r.F.Noise.OnSelectionResult(Runs);
        Assert.Equal(Delay(40), Assert.Single(r.Said));
    }

    [Theory]
    [InlineData("the setting is off")]
    [InlineData("not chatty")]
    [InlineData("switches are not spoken")]
    [InlineData("turned off before it started")]
    [InlineData("PC audio was off at the press")]
    [InlineData("chosen by no press")]
    public void Its_delay_is_not_said_when(string what)
    {
        using var r = new Rig(Unavailability.None, latency: 1920);
        if (what == "the setting is off") r.F.Config.NoiseSayDelays = false;
        if (what == "not chatty") r.F.Spoken.Verbosity = VerbosityLevel.Terse;
        if (what == "PC audio was off at the press") r.F.Radio.PcAudioOn = false;
        if (what == "switches are not spoken") { r.F.Noise.Toggle("rnnoise", "test"); r.F.Config.NoiseSwitchSpeech = false; }
        if (what != "chosen by no press") r.F.Noise.Toggle(Id, "test");
        else { r.F.Pipeline.NeuralSlot.Select(Id, out _); r.F.Pipeline.NeuralSlot.Enabled = true; }
        r.LookEnds();
        if (what == "turned off before it started") { r.F.Noise.Toggle(Id, "test"); r.F.Pipeline.NeuralSlot.Enabled = true; }
        r.F.Settle();
        r.F.Spoken.Clear();
        r.F.Noise.OnSelectionResult(Runs);
        Assert.Empty(r.Said);
    }

    /// <summary>The press's own answer is still waiting for the look when the engine already runs: the answer first, then the delay.</summary>
    [Fact]
    public void When_the_engine_runs_before_the_press_is_answered_the_delay_comes_after_the_answer()
    {
        using var r = new Rig(Unavailability.RuntimeMissing, latency: 1920);
        r.F.Noise.Toggle(Id, "test");
        r.F.Unavailable.Remove(Id);
        r.F.Settle();
        r.F.Noise.OnSelectionResult(Runs);
        Assert.Empty(r.Said);
        r.LookEnds();
        Assert.Equal(2, r.Said.Length);
        Assert.StartsWith("NVIDIA noise reduction on", r.Said[0]);
        Assert.Equal(Delay(40), r.Said[1]);
    }

    [Fact]
    public void A_yes_opens_NVIDIAs_page_and_nothing_else_and_a_no_opens_nothing()
    {
        var opened = new List<string>();
        Assert.Equal(NvidiaPageAnswer.Declined, NvidiaPageOffer.After(false, () => false, opened.Add));
        Assert.Equal(NvidiaPageAnswer.NotWhileTransmitting, NvidiaPageOffer.After(true, () => true, opened.Add));
        Assert.Empty(opened);
        Assert.Equal(NvidiaPageAnswer.Opened, NvidiaPageOffer.After(true, () => false, opened.Add));
        Assert.Equal(new[] { "https://www.nvidia.com/en-us/geforce/broadcasting/broadcast-sdk/resources/" }, opened);
        Assert.Equal(NvidiaPageAnswer.CouldNotOpen, NvidiaPageOffer.After(true, () => false, _ => throw new System.ComponentModel.Win32Exception(2)));
    }

    // ── What it says of itself ──

    [Fact]
    public void Every_surface_reads_the_reason_the_last_look_found()
    {
        using var r = new Rig(Unavailability.RuntimeMissing);
        Assert.StartsWith("NVIDIA noise reduction, ", r.F.Noise.MarkedName(Id));
        Assert.EndsWith(Lexicon.Get("audio.denoise.unavailable.runtimemissing"), r.F.Noise.MarkedName(Id), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(r.F.Noise.ComputerAvailabilityLines(), l => l.Contains(Lexicon.Get("audio.noise_availability.reason.runtimemissing"), StringComparison.Ordinal));
        r.F.Unavailable.Remove(Id);
        Assert.Equal("NVIDIA noise reduction", r.F.Noise.MarkedName(Id)); // Settings, Noise lists engines by this name
    }

    [Fact]
    public void The_live_row_reaches_the_runtimes_answer_in_both_directions()
    {
        var row = new DenoiseEngineCatalog().Find(Id)!;
        Assert.NotNull(row.Factory);
        Assert.Equal(new[] { DenoiseDirection.Receive, DenoiseDirection.Transmit }, row.Directions);
        Assert.Equal(NvidiaNoiseEngine.StrengthSetting, row.ReductionSetting);
        Assert.Equal(NvidiaNoiseEngine.SettingDescriptors, row.Settings);
        NvidiaRuntime.Default.Look("a test");
        Assert.Equal(Unavailability.NoSupportedGpu, row.Availability(DenoiseDirection.Receive)); // the test run's computer has no card
        foreach (var direction in row.Directions)
        {
            using var engine = row.Factory!(new Dictionary<string, EngineSettingValue>(), direction);
            Assert.Equal(Unavailability.NoSupportedGpu, Assert.IsType<NvidiaNoiseEngine>(engine).Unavailability);
        }
        Assert.Null(DenoiseEngineCatalog.ExpectedEngineDelayMs(Id, null));
    }

    // ── The level ──

    [Fact]
    public void The_level_is_its_own_strength_in_percent_and_the_floor_waits_in_Advanced_at_nothing()
    {
        using var r = new Rig(Unavailability.None);
        var shown = r.F.Noise.Levers(Id, includeAdvanced: false);
        var strength = Assert.Single(shown);
        Assert.Equal(NvidiaNoiseEngine.StrengthSetting, strength.Key);
        Assert.Equal(80, r.F.Noise.NumberOf(strength));
        var floor = r.F.Noise.Levers(Id, includeAdvanced: true).Single(l => l.Kind == NoiseLeverKind.Floor);
        Assert.True(floor.Advanced);
        Assert.Equal(0, r.F.Noise.NumberOf(floor));

        r.F.Noise.Set(strength, 45, null, "test");
        Assert.Equal(0.45, r.F.Pipeline.NeuralSlot.GetSetting(Id, NvidiaNoiseEngine.StrengthSetting).Number, 6);
        Assert.Equal(45, r.F.Noise.NumberOf(strength));
        Assert.Equal(21, r.F.Noise.LeverSteps(strength).Count); // 0 to 100 by 5
    }

    /// <summary>Where it starts is for whoever never set it. What somebody chose stays, also where it used to start.</summary>
    [Theory]
    [InlineData(null, 80)]
    [InlineData(100, 100)]
    [InlineData(95, 95)]
    public void A_level_somebody_set_is_kept_and_one_nobody_set_starts_at_80(int? set, int then)
    {
        var config = new AudioOutputConfig();
        using (var r = new Rig(Unavailability.None))
        {
            r.F.Noise.Toggle(Id, "test");
            if (set is int percent) r.F.Noise.Set(r.F.Noise.Levers(Id, includeAdvanced: false).Single(), percent, null, "test");
            ReceiveDenoiseConfig.Map(config, r.F.Pipeline, save: true);
        }
        using var again = new Rig(Unavailability.None);
        ReceiveDenoiseConfig.Map(config, again.F.Pipeline, save: false);
        Assert.Equal(Id, again.F.Pipeline.NeuralSlot.ChosenEngineId);
        Assert.Equal(then, again.F.Noise.NumberOf(again.F.Noise.Levers(Id, includeAdvanced: false).Single()));
    }

    // ── A real engine, over the pretend runtime, in the receive pipeline ──

    private static DenoiseEngineEntry Live(NvidiaRuntime runtime, NvidiaLimits? limits = null, bool wait = false, IOffAudioScheduler? events = null)
    {
        IDenoiseEngine Make(IReadOnlyDictionary<string, EngineSettingValue> initial, bool waits) =>
            new NvidiaNoiseEngine(runtime, initial, new NvidiaNoiseEngine.Options { WaitForAnswers = waits, Limits = limits ?? NvidiaLimits.Default, Events = events });
        return new DenoiseEngineCatalog().Find(Id)! with
        {
            Factory = (initial, _) => Make(initial, wait),
            OfflineFactory = (initial, _) => Make(initial, true),
            Probe = _ => runtime.Probe(),
            LookAgain = then => runtime.LookBecauseChosen(then),
            TellHardware = slot => runtime.Tell(slot),
        };
    }

    [Fact]
    public void An_engine_that_stops_is_reported_once_and_its_audio_goes_on_at_the_same_delay_until_it_is_chosen_again()
    {
        var afx = new PretendNvidiaRuntime();
        var runtime = afx.Computer(out _);
        using var writer = new SettledOffAudioWriter();
        var rows = new DenoiseEngineCatalog().Entries.Where(e => e.Id == "spectral_capture").Append(Live(runtime, wait: true));
        using var pipeline = new RxAudioPipeline(48000, 2, new DenoiseEngineCatalog(rows), 0, writer);
        var results = new List<DenoiseSelectionResult>();
        pipeline.NeuralSlot.SelectionResult += (_, s) => { lock (results) results.Add(s); };
        Assert.True(pipeline.NeuralSlot.Select(Id, out _));
        pipeline.NeuralSlot.Enabled = true;

        int heard = 0;
        var line = new Queue<float>();
        void Play(int buffers, bool check)
        {
            var audio = new float[960];
            for (int b = 0; b < buffers; b++)
            {
                for (int i = 0; i < 480; i++) audio[2 * i] = audio[2 * i + 1] = MathF.Sin(heard++ * 0.05f) * 0.5f;
                var sent = audio.ToArray();
                pipeline.Process(audio);
                writer.Settle();
                for (int i = 0; i < 480; i++) line.Enqueue(sent[2 * i]);
                while (line.Count > pipeline.NeuralSlot.RunningLatencySamples + 480) line.Dequeue();
                if (!check) continue;
                var expected = line.Take(480).ToArray();
                for (int i = 0; i < 480; i++) Assert.Equal(expected[i], audio[2 * i], 4);
            }
        }
        PretendNvidiaRuntime.Until(() => { Play(1, false); return pipeline.NeuralSlot.RunningEngineId == Id && pipeline.NeuralSlot.RunningLatencySamples == 480 + afx.Delay; }, "the engine to be heard");
        Play(20, false);
        int before = pipeline.NeuralSlot.RunningLatencySamples;
        lock (results) results.Clear();

        afx.OnRun = _ => NvidiaAfxApi.GraphicsFault;
        afx.OnLoad = () => NvidiaAfxApi.GraphicsFault;
        PretendNvidiaRuntime.Until(() => { Play(1, false); return pipeline.NeuralSlot.RunningGaveUp; }, "the engine to give up");
        Play(20, false);
        // Nothing here can stand in for it, which the slot has to try first; then it says so.
        PretendNvidiaRuntime.Until(() => { Play(1, true); lock (results) return results.Count > 0; }, "the reason to be reported");
        Play(20, true);                                          // the plain audio, at the delay the engine had
        Assert.Equal(before, pipeline.NeuralSlot.RunningLatencySamples);
        DenoiseSelectionResult stopped;
        lock (results) stopped = Assert.Single(results);
        Assert.True(stopped.SlotStopped);
        Assert.False(stopped.Processing);
        Assert.Equal(Id, stopped.EngineId);
        Assert.Equal(Unavailability.CardLost, runtime.Probe());

        // Chosen again, with the card back: a new engine, and it is heard.
        afx.OnRun = _ => 0;
        afx.OnLoad = () => 0;
        runtime.LookBecauseChosen(null);
        Assert.True(pipeline.NeuralSlot.Select(Id, out _));
        PretendNvidiaRuntime.Until(() => { Play(1, false); return !pipeline.NeuralSlot.RunningGaveUp && pipeline.NeuralSlot.RunningEngineId == Id; }, "the new engine to be heard");
        Assert.Equal(Unavailability.None, runtime.Probe());
        Assert.True(pipeline.NeuralSlot.Select(Id, out _));      // choosing what already runs builds nothing
        int created = afx.Created;
        Play(20, false);
        Assert.Equal(created, afx.Created);
    }

    [Theory]
    [InlineData(Unavailability.CardLost, "cardlost")]
    [InlineData(Unavailability.NoSupportedGpu, "nosupportedgpu")]
    public void When_it_stops_the_true_reason_is_said_once(Unavailability reason, string key)
    {
        using var r = new Rig(Unavailability.None);
        r.F.Noise.Toggle(Id, "test");
        r.LookEnds();
        r.F.Settle();
        r.F.Spoken.Clear();
        r.F.Unavailable[Id] = reason;
        var stopped = new DenoiseSelectionResult(DenoiseDirection.Receive, DenoiseFamily.Neural, Id, false, "gave-up") { SlotStopped = true };
        r.F.Noise.OnSelectionResult(stopped);
        r.F.Noise.OnSelectionResult(stopped);
        Assert.StartsWith(Reason(key), Assert.Single(r.Said));
        Assert.Equal(SpeechSubject.NoiseHelperState, r.F.Spoken.Said[0].Subject);
        Assert.Contains(0, r.F.Spoken.SaidAfter);
    }

    [Fact]
    public void A_start_that_only_failed_says_the_sentence_every_engine_has_for_it()
    {
        using var r = new Rig(Unavailability.None);
        r.F.Noise.Toggle(Id, "test");
        r.LookEnds();
        r.F.Spoken.Clear();
        r.F.Unavailable[Id] = Unavailability.InitFailed;
        r.F.Noise.OnSelectionResult(new DenoiseSelectionResult(DenoiseDirection.Receive, DenoiseFamily.Neural, Id, false, "gave-up") { SlotStopped = true });
        Assert.Equal(Lexicon.Get("audio.noise_surface.start_failed"), Assert.Single(r.Said));
    }

    /// <summary>It stopped, and the computer is still being looked at for the reason: the true one is said when that has ended.</summary>
    [Theory]
    [InlineData(Unavailability.NoSupportedGpu)]
    [InlineData(Unavailability.InitFailed)]
    public void What_is_said_when_it_stops_waits_for_the_look(Unavailability found)
    {
        using var r = new Rig(Unavailability.None);
        Action? ends = null;
        r.F.AfterLook = then => { ends = then; return true; };
        r.F.Noise.Toggle(Id, "test");
        r.LookEnds();
        r.F.Spoken.Clear();
        r.F.Unavailable[Id] = Unavailability.CardLost;           // what the engine knew
        r.F.Noise.OnSelectionResult(Stopped);
        Assert.Empty(r.Said);
        r.F.Unavailable[Id] = found;
        ends!();
        r.F.Clock.RunAll();
        if (found == Unavailability.InitFailed) Assert.Equal(Lexicon.Get("audio.noise_surface.start_failed"), Assert.Single(r.Said));
        else Assert.StartsWith(Reason("nosupportedgpu"), Assert.Single(r.Said));
    }

    // ── The warning and the speed test ──

    /// <summary>
    /// Every answer comes one frame late, for ever. The warm-up ends after its limit,
    /// the engine is in use, and the warning every engine has is raised for it.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void An_engine_that_is_always_a_little_late_does_not_warm_up_for_ever_and_is_warned_about(bool shifter, bool replaces)
    {
        using var writer = new SettledOffAudioWriter();
        var afx = new PretendNvidiaRuntime();
        var runtime = afx.Computer(out _);
        int allowed = int.MaxValue;
        afx.OnRun = n =>
        {
            long until = Environment.TickCount64 + 1500;
            while (n > Volatile.Read(ref allowed) && Environment.TickCount64 < until) Thread.Sleep(1);
            return 0;
        };
        var live = Live(runtime);
        var ready = new ManualResetEventSlim();
        var row = live with { Factory = (initial, direction) => { var e = live.Factory!(initial, direction); if (afx.Created == 4) { Volatile.Write(ref allowed, afx.Runs); ready.Set(); } return e; } };
        var other = new DenoiseEngineEntry("a", DenoiseSide.Pc, DenoiseFamily.Neural, "label", new[] { DenoiseDirection.Receive },
            (_, _) => new AlignedSwitchTests.DelayGainEngine("a", 480, 1f), _ => Unavailability.None);
        using var pipeline = new RxAudioPipeline(48000, 2, new DenoiseEngineCatalog(new[] { row, other }), 0, writer);
        var warnings = new List<EngineKeepUpResult>();
        pipeline.KeepUpResult += (_, w) => { lock (warnings) warnings.Add(w); };
        var slot = pipeline.NeuralSlot;
        slot.ShifterOverrideForTest = shifter;
        slot.MuteOverrideForTest = false;
        var audio = new float[960];
        int at = 0, buffers = 0;
        void Buffer()
        {
            for (int i = 0; i < 480; i++, at++) audio[2 * i] = audio[2 * i + 1] = at % 48000 / 8388608f;
            pipeline.Process(audio);
            writer.Settle();
            buffers++;
        }
        slot.Enabled = true;
        if (replaces)
        {
            slot.Select("a", out _);
            PretendNvidiaRuntime.Until(() => { Buffer(); return slot.ProcessingEngineId == "a"; }, "the first engine to be heard");
        }
        slot.Select(Id, out _);
        PretendNvidiaRuntime.Until(() => { Buffer(); Thread.Sleep(1); return ready.IsSet; }, "the engine to be built");
        // From here the card gives each channel's answer only after the frame that wanted it.
        int from = buffers, tookOver = 0;
        while (buffers < from + 1500)
        {
            // Both channels are inside the frame before this one, which this one wants
            // and which they are let out of only when it has gone by.
            int inside = afx.Runs;
            Buffer();
            Volatile.Write(ref allowed, inside);
            SpinWait.SpinUntil(() => afx.Runs >= inside + 2, 20);
            if (tookOver == 0 && slot.RunningEngineId == Id) tookOver = buffers - from;
            lock (warnings) if (warnings.Any(w => w.Change == EngineKeepUpChange.FellBehind)) break;
        }
        Assert.InRange(tookOver, 300, 500);                      // three seconds, and what a change of delay takes
        lock (warnings) Assert.Equal(Id, warnings.Single(w => w.Change == EngineKeepUpChange.FellBehind).EngineId);
    }

    [Fact]
    public void Answers_that_come_too_late_raise_the_cannot_keep_up_warning_though_the_call_returns_at_once()
    {
        using var writer = new SettledOffAudioWriter();
        var afx = new PretendNvidiaRuntime();
        var runtime = afx.Computer(out _);
        var rows = new DenoiseEngineCatalog().Entries.Where(e => e.Id == "spectral_capture").Append(Live(runtime));
        using var pipeline = new RxAudioPipeline(48000, 2, new DenoiseEngineCatalog(rows), 0, writer);
        var warnings = new List<EngineKeepUpResult>();
        pipeline.KeepUpResult += (_, w) => { lock (warnings) warnings.Add(w); };
        pipeline.NeuralSlot.Select(Id, out _);
        pipeline.NeuralSlot.Enabled = true;
        var audio = new float[960];
        void Buffer() { Array.Fill(audio, 0.1f); pipeline.Process(audio); writer.Settle(); Thread.Sleep(2); }
        PretendNvidiaRuntime.Until(() => { Buffer(); return pipeline.NeuralSlot.RunningEngineId == Id; }, "the engine to be heard");
        for (int i = 0; i < 400; i++) Buffer();
        lock (warnings) Assert.DoesNotContain(warnings, w => w.Change == EngineKeepUpChange.FellBehind); // positive control: on time, no warning

        using var hold = new ManualResetEventSlim();
        afx.OnRun = _ => { hold.Wait(1500); return 0; };          // every answer late; within the time one call may take
        try { PretendNvidiaRuntime.Until(() => { Buffer(); lock (warnings) return warnings.Any(w => w.Change == EngineKeepUpChange.FellBehind); }, "the warning"); }
        finally { hold.Set(); }
        lock (warnings) Assert.Equal(Id, warnings.First(w => w.Change == EngineKeepUpChange.FellBehind).EngineId);
    }

    [Fact]
    public void The_speed_test_times_it_in_its_waiting_form()
    {
        var afx = new PretendNvidiaRuntime();
        var runtime = afx.Computer(out _);
        var noise = EngineSpeedCore.GeneratedNoise(1);
        double[][] NoProfile() => throw new InvalidOperationException();
        var result = EngineSpeedTest.Time(new[] { Live(runtime) }, noise, NoProfile);
        Assert.NotEqual(EngineSpeedVerdict.Failed, result.Verdict);
        Assert.Equal(100, result.Figures!.Frames);
        // Positive control: the live form, run faster than real time against a card that takes its time, has late frames, and that is a failure.
        afx.OnRun = _ => { Thread.Sleep(1); return 0; };
        var failed = EngineSpeedTest.Time(new[] { Live(runtime) with { OfflineFactory = null } }, noise, NoProfile);
        Assert.Equal(EngineSpeedVerdict.Failed, failed.Verdict);
        // It was timed, and that it failed says how fast it is: the log has the note and nothing else, for it and for a pair worked out from it.
        var pair = EngineSpeedTest.Compose(new DenoiseEngineCatalog().Find("nr2")!, Live(runtime),
            new Dictionary<string, EngineSpeedResult> { [Id] = failed }, new HelperSpeedFigures(new[] { new HelperEngineCost("nr2", null, 100, 0.1, 0.2, HelperCostSource.Handshake) }));
        Assert.Equal(EngineSpeedVerdict.Failed, pair.Verdict);
        foreach (var result2 in new[] { failed, pair })
            Assert.EndsWith("nvidia_afx: (" + EngineTimings.Note + ")", EngineSpeedSession.TraceLine(result2), StringComparison.Ordinal);
        Assert.NotEqual(EngineSpeedVerdict.Failed, EngineSpeedTest.Time(new[] { Live(runtime) }, noise, NoProfile).Verdict);
    }

    [Fact]
    public void The_offline_catalog_builds_it_waiting_and_the_live_one_does_not()
    {
        // Built through the real rows. The test run's computer has no card, so
        // what comes back is an engine that refused, in the form asked for.
        static bool Waits(IDenoiseEngine e)
        {
            var options = typeof(NvidiaNoiseEngine).GetField("_options", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(e);
            return ((NvidiaNoiseEngine.Options)options!).WaitForAnswers;
        }
        var none = new Dictionary<string, EngineSettingValue>();
        var row = new DenoiseEngineCatalog().Find(Id)!;
        using var live = row.Factory!(none, DenoiseDirection.Receive);
        using var timed = row.OfflineFactory!(none, DenoiseDirection.Receive);
        Assert.False(Waits(live));
        Assert.True(Waits(timed));
        using var host = new WdspHost(null);
        using var offline = DenoiseEngineCatalog.ForOfflineRender(host).Find(Id)!.Factory!(none, DenoiseDirection.Receive);
        Assert.True(Waits(offline));
    }
}
