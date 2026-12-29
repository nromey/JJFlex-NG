using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Radios.Speech;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #768, ruled 2026-12-28: on a computer that cannot run NVIDIA noise reduction
/// (no NVIDIA graphics card, or one that is too old) it is unavailable, and a
/// key that is pressed says why and changes nothing. A card that was there and
/// went is another thing: <see cref="NvidiaStandInTests"/>.
/// </summary>
[Collection(NvidiaTransmitTests.CostCollection)]
public sealed class NvidiaNotHereTests : IDisposable
{
    private const string Id = NvidiaRuntime.EngineId, Before = "rnnoise", StandIn = "deepfilternet3";
    private const string OldCard = @"PCI\VEN_10DE&DEV_1C03&SUBSYS_00000000&REV_A1\4&0&0&0008";
    private readonly long? _costWas = TxCallbackRate.HelperFrameCostP99Nanos;
    public NvidiaNotHereTests() => NoiseReductionPerChannelTests.AssertWindowless();
    public void Dispose() => TxCallbackRate.HelperFrameCostP99Nanos = _costWas;

    public enum Card { None, TooOld, TooOldAndNothingInstalled, NoneAndNothingInstalled, Fits, FitsAndNothingInstalled, SwitchedOff }

    /// <summary>The app's controller, receive pipeline and transmit chain, over the real engine and a computer the test describes.</summary>
    private sealed class Rig : IDisposable
    {
        public readonly PretendNvidiaRuntime Runs = new() { Delay = 100 };
        public readonly PretendNvidiaEnvironment Computer;
        public readonly NvidiaRuntime Runtime;
        public readonly NoiseFixture F;
        public readonly List<string> Asked = new();
        public readonly List<NoiseJournalEntry> Journal = new();
        private readonly System.Collections.Concurrent.ConcurrentQueue<DenoiseSelectionResult> _results = new();
        private readonly float[] _audio = new float[960], _spoken = new float[960];
        private readonly int _thread = Environment.CurrentManagedThreadId;

        /// <param name="looked">The first look at the computer has ended; otherwise nothing is known of it yet.</param>
        public Rig(Card card, string? on = Before, bool looked = true)
        {
            Runs.Computer(out Computer);
            Put(card);
            Runtime = new NvidiaRuntime(Computer) { AdapterSettle = TimeSpan.FromMilliseconds(20), LookWait = looked ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(2) };
            if (looked) Runtime.Look("the test");
            var row = new DenoiseEngineCatalog().Find(Id)! with
            {
                Factory = (initial, direction) => new NvidiaNoiseEngine(Runtime, initial, new NvidiaNoiseEngine.Options { WaitForAnswers = true }),
                Probe = _ => Runtime.Probe(),
                LookAgain = then => Runtime.LookBecauseChosen(then),
                AfterLook = then => Runtime.AfterLook(then),
                TellHardware = slot => Runtime.Tell(slot),
                StandInsWhen = reason => Runtime.StandInsWhen(reason),
                NotOnThisComputer = reason => Runtime.NotOnThisComputer(reason),
                AfterFirstLook = then => Runtime.AfterFirstLook(then),
            };
            F = new NoiseFixture(nvidia: row);
            F.Noise.PresetStore = new NoiseControllerTests.RoundTwoPresetStore();
            F.Noise.PageOffer = (why, _) => { Asked.Add(why); return NvidiaPageAnswer.Declined; };
            F.Pipeline.SelectionResult += (_, r) => _results.Enqueue(r);
            F.Transmit.SelectionResult += _results.Enqueue;
            F.Noise.Attach("USB");
            if (on != null)
            {
                F.Noise.Toggle(on, "before");
                F.Noise.TransmitToggle(on, "before");
                PlayUntil(() => Rx.ProcessingEngineId == on && Tx.ProcessingEngineId == on, on + " to run");
            }
            F.Spoken.Clear();
            NoiseSettingsJournal.Recorded += Note;
        }

        private void Note(NoiseJournalEntry e) { if (Environment.CurrentManagedThreadId == _thread) Journal.Add(e); }

        public void Put(Card card)
        {
            const string other = PretendNvidiaEnvironment.OtherAdapter;
            Computer.Adapters = new() { new(other, "31.0.101.5590") };
            if (card is Card.TooOld or Card.TooOldAndNothingInstalled) Computer.Adapters.Add(new(OldCard, "31.0.15.0001")); // and its driver too, which mends nothing
            if (card is Card.Fits or Card.FitsAndNothingInstalled) Computer.Adapters.Add(new(PretendNvidiaEnvironment.Card, PretendNvidiaEnvironment.GoodDriver));
            if (card is Card.TooOldAndNothingInstalled or Card.NoneAndNothingInstalled or Card.FitsAndNothingInstalled) Computer.Files.Clear();
        }

        public PcDenoiseSlot Rx => F.Pipeline.NeuralSlot;
        public PcDenoiseSlot Tx => F.Transmit.NeuralSlot;
        public PcDenoiseSlot Slot(bool transmit) => transmit ? Tx : Rx;
        public bool On(bool transmit) => transmit ? F.Transmit.WantsEnabled(DenoiseFamily.Neural) : Rx.Enabled;
        public string Chosen(bool transmit) => transmit ? F.Transmit.ChosenEngineId(DenoiseFamily.Neural) : Rx.ChosenEngineId;
        public string[] Said => F.Spoken.Said.Select(s => s.Text).ToArray();

        public void Play(int buffers = 1)
        {
            for (int b = 0; b < buffers; b++)
            {
                Array.Fill(_audio, 0.1f);
                Array.Fill(_spoken, 0.1f);
                F.Pipeline.Process(_audio);
                F.Transmit.Process(_spoken, 960, 48000, false);
                while (_results.TryDequeue(out var r)) F.Noise.OnSelectionResult(r);
                F.Clock.RunAll();
            }
        }
        public void PlayUntil(Func<bool> done, string what) => PretendNvidiaRuntime.Until(() => { Play(); return done(); }, what);
        public void PlayOn() { for (int i = 0; i < 25; i++) { Play(4); Thread.Sleep(5); } }

        /// <summary>Windows says the adapters changed, and the look that follows has ended.</summary>
        public void Changed()
        {
            int looks = Computer.Looks;
            Computer.AdaptersChanged!();
            PlayUntil(() => Computer.Looks > looks, "the adapters to be looked at");
        }

        public void Dispose()
        {
            NoiseSettingsJournal.Recorded -= Note;
            F.Transmit.SpectralSlot.CloseAdmission();
            Tx.CloseAdmission();
            F.Dispose();
        }
    }

    private static string Name(bool transmit = false)
    {
        string name = Lexicon.Get("audio.denoise.nvidia_afx");
        return transmit ? Lexicon.Get("audio.noise_surface.tx.engine", ("engine", name)) : name;
    }
    private static bool Old(Card card) => card is Card.TooOld or Card.TooOldAndNothingInstalled;
    private static string Marker(Card card) => Lexicon.Get(Old(card) ? "audio.denoise.unavailable.gputooold" : "audio.denoise.unavailable.nosupportedgpu");
    private static string Why(Card card, bool transmit) =>
        Lexicon.Get(Old(card) ? "audio.noise_surface.unavailable.gputooold" : "audio.noise_surface.unavailable.nosupportedgpu", ("engine", Name(transmit)));

    // ── A press says why, and changes nothing ──

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_refused_key_leaves_the_arrows_with_the_equaliser(bool transmit)
    {
        string[] Press(params Keys[] pressed)
        {
            using var rig = new Rig(Card.None);
            var keys = new NoiseLayerKeys(rig.F.Noise);
            if (transmit) Assert.True(keys.Handle(NoiseLayerKeys.DirectionKey));
            foreach (var k in pressed) { rig.F.Spoken.Clear(); Assert.True(keys.Handle(k)); }
            return rig.Said;
        }
        var alone = Press(NoiseLayerKeys.EqualizerKey, Keys.Up);
        Assert.NotEmpty(alone);
        Assert.Equal(alone, Press(NoiseLayerKeys.EqualizerKey, Keys.Control | Keys.G, Keys.Up));
        // An engine that can run does take them.
        Assert.NotEqual(alone, Press(NoiseLayerKeys.EqualizerKey, Keys.Control | Keys.R, Keys.Up));
    }

    public static IEnumerable<object[]> Presses()
    {
        foreach (var card in new[] { Card.None, Card.TooOld, Card.TooOldAndNothingInstalled, Card.NoneAndNothingInstalled })
            foreach (string road in new[] { "the layer's key", "the menu", "a switch set to on", "Home's list" })
                foreach (bool transmit in new[] { false, true })
                    yield return new object[] { card, road, transmit, true };
        foreach (string road in new[] { "the layer's key", "Home's list", "the slot's own switch", "Home's On box" })
            foreach (bool transmit in new[] { false, true })
                yield return new object[] { Card.None, road, transmit, false };
        yield return new object[] { Card.None, "the Noise Profiles window's switch", false, false };   // receive alone
        foreach (bool transmit in new[] { false, true }) yield return new object[] { Card.TooOld, "the favourites", transmit, true };
    }

    /// <param name="card">What is wrong with this computer.</param>
    /// <param name="road">How the engine is asked for.</param>
    /// <param name="transmit">On transmit, or on receive.</param>
    /// <param name="otherRuns">Another engine runs in the slot; otherwise the slot is off.</param>
    [Theory]
    [MemberData(nameof(Presses))]
    public void It_says_why_and_changes_nothing(Card card, string road, bool transmit, bool otherRuns)
    {
        using var r = new Rig(card, otherRuns ? Before : null);
        var noise = r.F.Noise;
        bool saved = road is "the slot's own switch" or "Home's On box" or "the Noise Profiles window's switch";
        if (saved)
        {
            // Used before here (else a first switch-on takes the mode's starting point);
            // then chosen on another computer, and off.
            noise.Toggle(Before, "test");
            r.PlayUntil(() => r.Rx.ProcessingEngineId == Before, "the engine used before");
            noise.Toggle(Before, "test");
            r.Rx.Select(Id, out _);
            r.F.Transmit.ChooseEngine(DenoiseFamily.Neural, Id);
            // A receive slot tries its engine while it is off, and says why it cannot run, as for any engine.
            r.PlayUntil(() => r.Said.Any(s => s.StartsWith(Why(card, false), StringComparison.Ordinal)), "the choice to be tried");
            r.PlayOn();
        }
        if (road == "the favourites") foreach (string id in new[] { Before, Id, "nnr" }) r.F.Config.NoiseFavourites.Add(new NoiseFavourite { EngineId = id });
        var keys = new NoiseLayerKeys(noise);
        if (transmit && road == "the layer's key") keys.Handle(NoiseLayerKeys.DirectionKey);
        if (transmit && road == "the favourites") noise.TransmitStep(+1, "layer");  // onto the one that runs
        r.F.Spoken.Clear();
        r.Journal.Clear();
        string? current = noise.Current;
        string chosen = r.Chosen(transmit);
        int persisted = r.F.Persisted, built = r.F.Built.Count;
        bool on = r.On(transmit);
        Assert.Equal(otherRuns, on);
        if (saved) Assert.Equal(Id, chosen);

        switch (road)
        {
            case "the layer's key": Assert.True(keys.Handle(Keys.G | Keys.Control)); break;
            case "the menu": if (transmit) noise.TransmitToggle(Id, "menu"); else noise.Toggle(Id, "menu"); break;
            case "a switch set to on": if (transmit) noise.TransmitSetOn(Id, true, "home"); else noise.SetOn(Id, true, "home"); break;
            case "the slot's own switch":
                if (transmit) noise.TransmitSetSlotOn(DenoiseFamily.Neural, true, "home"); else noise.SetSlotOn(DenoiseFamily.Neural, true, "home");
                break;
            case "Home's On box":
                if (transmit) noise.TransmitSetShownOn(DenoiseFamily.Neural, Id, true, "home"); else noise.SetSlotOn(DenoiseFamily.Neural, true, "home");
                break;
            case "the Noise Profiles window's switch":                      // which answers with a tone when all is well
                noise.Quietly(() => noise.SetSlotOn(DenoiseFamily.Neural, true, "noise profiles"));
                break;
            case "Home's list":
                if (transmit) { noise.TransmitNoteSlotChoicePending(DenoiseFamily.Neural, Id); noise.TransmitChooseSlotEngine(DenoiseFamily.Neural, Id, "home"); }
                else { noise.NoteSlotChoicePending(DenoiseFamily.Neural, Id); noise.ChooseSlotEngine(DenoiseFamily.Neural, Id, "home"); }
                r.F.Clock.RunAll();
                break;
            case "the favourites": if (transmit) noise.TransmitStep(+1, "layer"); else noise.Step(+1, "layer"); break;
        }

        Assert.Equal(Why(card, transmit), Assert.Single(r.Said));       // and not that the choice is kept: it was not taken
        r.PlayOn();
        Assert.Single(r.Said);
        Assert.Empty(r.Asked);
        Assert.Empty(r.Journal);
        Assert.Equal((on, chosen, current, persisted), (r.On(transmit), r.Chosen(transmit), noise.Current, r.F.Persisted));
        Assert.True(built == r.F.Built.Count, "built: " + string.Join(", ", r.F.Built.Skip(built)));
        Assert.Equal("", r.Slot(transmit).StandInEngineId);
        if (otherRuns) Assert.Equal(Before, r.Slot(transmit).ProcessingEngineId);
        // What Home shows is what the slot holds.
        Assert.Equal(chosen, transmit ? noise.TransmitSlotEngine(DenoiseFamily.Neural) : noise.SlotEngine(DenoiseFamily.Neural));

        if (road != "the favourites") return;
        r.F.Spoken.Clear();
        if (transmit) noise.TransmitStep(+1, "layer"); else noise.Step(+1, "layer");
        Assert.Equal("nnr", r.Chosen(transmit));                        // the next press goes on past it
    }

    /// <summary>Home's list was still settling when its On box was pressed: refused once, not again when the list settles.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_press_on_what_the_list_still_shows_is_answered_once(bool transmit)
    {
        using var r = new Rig(Card.None);
        var noise = r.F.Noise;
        if (transmit)
        {
            noise.TransmitNoteSlotChoicePending(DenoiseFamily.Neural, Id);
            noise.TransmitChooseSlotEngine(DenoiseFamily.Neural, Id, "home");
            noise.TransmitSetShownOn(DenoiseFamily.Neural, Id, true, "home");
        }
        else
        {
            noise.NoteSlotChoicePending(DenoiseFamily.Neural, Id);
            noise.ChooseSlotEngine(DenoiseFamily.Neural, Id, "home");
            noise.SetOn(Id, true, "home");
        }
        r.PlayOn();
        Assert.Equal(Why(Card.None, transmit), Assert.Single(r.Said));
        Assert.Equal(Before, transmit ? noise.TransmitSlotEngine(DenoiseFamily.Neural) : noise.SlotEngine(DenoiseFamily.Neural));
    }

    /// <summary>Its own controls say the same: the menu's rows for its strength, Home's fields, and Return to defaults.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Its_controls_say_why_and_change_nothing(bool transmit)
    {
        using var r = new Rig(Card.TooOld);
        var noise = r.F.Noise;
        var lever = noise.Levers(Id, includeAdvanced: false, transmit ? DenoiseDirection.Transmit : DenoiseDirection.Receive)[0];
        var slot = r.Slot(transmit);
        slot.TrySetSetting(Id, NvidiaNoiseEngine.StrengthSetting, new EngineSettingValue(0.5));
        var was = slot.GetSetting(Id, NvidiaNoiseEngine.StrengthSetting);
        string? current = noise.Current;
        r.Journal.Clear();
        noise.Adjust(lever, -1, "menu");
        noise.Set(lever, 10, null, "home");
        if (transmit) noise.TransmitReturnToDefaults(Id, "menu"); else noise.ReturnToDefaults(Id, "menu");
        Assert.Equal(Enumerable.Repeat(Why(Card.TooOld, transmit), 3), r.Said);
        Assert.Equal(was, slot.GetSetting(Id, NvidiaNoiseEngine.StrengthSetting));
        Assert.Equal(current, noise.Current);
        Assert.Empty(r.Journal);
    }

    // ── In a list it is there, and says that it is unavailable and why ──

    [Theory]
    [InlineData(Card.None)]
    [InlineData(Card.TooOldAndNothingInstalled)]
    public void Every_list_has_it_and_says_that_it_is_unavailable_and_why(Card card)
    {
        using var r = new Rig(card);
        var noise = r.F.Noise;
        string marker = Marker(card);
        Assert.Contains(noise.Engines(DenoiseGroup.NoiseReduction), e => e.Id == Id);
        Assert.Contains(noise.TransmitEngines(DenoiseFamily.Neural), e => e.Id == Id);
        foreach (string row in new[] { noise.MarkedName(Id), noise.TransmitMarkedName(Id) })
        {
            Assert.StartsWith(Name() + ", ", row);
            Assert.EndsWith(marker, row, StringComparison.OrdinalIgnoreCase);
        }
        // The layer's own list, which says a state where the others give a name.
        foreach (var direction in new[] { DenoiseDirection.Receive, DenoiseDirection.Transmit })
        {
            string row = noise.EngineRowText(Id, direction)!;
            Assert.StartsWith(Name(), row);
            Assert.Contains(Lexicon.Get("audio.noise_availability.unavailable"), row, StringComparison.Ordinal);
            Assert.EndsWith(marker, row, StringComparison.OrdinalIgnoreCase);
            // The control: an engine that can run says whether it is selected.
            Assert.DoesNotContain(Lexicon.Get("audio.noise_availability.unavailable"), noise.EngineRowText("nnr", direction)!, StringComparison.Ordinal);
        }
        Assert.Contains(noise.ComputerAvailabilityLines(), l => l.Contains(Lexicon.Get(Old(card) ? "audio.noise_availability.reason.gputooold" : "audio.noise_availability.reason.nosupportedgpu"), StringComparison.Ordinal));
    }

    // ── A choice that is already saved ──

    /// <summary>As for any other engine that cannot run: it stays chosen, it is said why nothing runs, and nothing takes its place.</summary>
    [Theory]
    [InlineData(Card.None, false)]
    [InlineData(Card.TooOldAndNothingInstalled, false)]
    [InlineData(Card.None, true)]
    public void A_saved_choice_stays_and_says_why_and_nothing_takes_its_place(Card card, bool transmit)
    {
        using var r = new Rig(card);
        var noise = r.F.Noise;
        var preset = new AudioChainPreset("from another computer");
        if (transmit) preset.TransmitNoise = new TxNoiseSetup { Neural = new TxNoiseSlotSetup { EngineId = Id, Enabled = true } };
        else preset.ReceiveNoise = new ReceiveNoisePresetSection { Neural = new NoisePresetSlot { EngineId = Id, On = true } };
        var store = noise.PresetStore!.Load();
        store.NoisePresets.Add(preset);
        if (transmit) noise.TransmitToggle(Id, "test"); else noise.Toggle(Id, "test");  // refused, which is not an answer to what comes later
        for (int time = 0; time < 2; time++)
        {
            if (time > 0) { r.F.Noise.Toggle(Before, "test"); r.F.Noise.TransmitToggle(Before, "test"); r.PlayUntil(() => r.Slot(transmit).ProcessingEngineId == Before, "the other engine"); }
            r.F.Spoken.Clear();
            noise.ApplyPreset(preset.Name, "test", transmit ? DenoiseDirection.Transmit : DenoiseDirection.Receive);
            string reason = Why(card, transmit);
            r.PlayUntil(() => r.Said.Any(s => s.StartsWith(reason, StringComparison.Ordinal)), "the reason to be said");
            r.PlayOn();
            Assert.Single(r.Said, s => s.StartsWith(reason, StringComparison.Ordinal));
            Assert.Equal((true, Id), (r.On(transmit), r.Chosen(transmit)));
            Assert.Equal("", r.Slot(transmit).StandInEngineId);
            Assert.DoesNotContain(StandIn, r.F.Built);
            Assert.Empty(r.Asked);
        }
        // Its key turns it off, and then it is refused as any press is.
        r.F.Spoken.Clear();
        if (transmit) noise.TransmitToggle(Id, "test"); else noise.Toggle(Id, "test");
        Assert.False(r.On(transmit));
        Assert.Equal(Lexicon.Get("audio.noise_surface.off", ("engine", Name(transmit))), Assert.Single(r.Said));
        if (transmit) noise.TransmitToggle(Id, "test"); else noise.Toggle(Id, "test");
        Assert.False(r.On(transmit));
        Assert.Equal(Why(card, transmit), r.Said[1]);
    }

    // ── Pressed before the computer has been looked at ──

    /// <summary>A computer whose first look does not end until the test lets it.</summary>
    private sealed class Held : IDisposable
    {
        public readonly Rig R;
        public readonly ManualResetEventSlim Go = new();
        public readonly NoiseLayerKeys Keys;
        private readonly bool _transmit;

        public Held(Card card, bool transmit, string? on = Before)
        {
            _transmit = transmit;
            R = new Rig(card, on, looked: false);
            R.Computer.OnLook = () => Go.Wait(20_000);
            Assert.Null(R.Runtime.Last);
            Keys = new NoiseLayerKeys(R.F.Noise);
            if (transmit) Keys.Handle(NoiseLayerKeys.DirectionKey);
            R.F.Spoken.Clear();
        }

        public (bool, string, int, int) Now => (R.On(_transmit), R.Chosen(_transmit), R.F.Persisted, R.Journal.Count);

        /// <summary>The look ends, and what waited for it is done.</summary>
        public void LookEnds()
        {
            Go.Set();
            R.Runtime.LookAtStartUp();
            R.PlayUntil(() => R.Runtime.Last != null, "the first look to end");
            R.PlayOn();
        }

        public void Dispose() { Go.Set(); R.Dispose(); }
    }

    private static void Ask(Held h, string road, bool transmit)
    {
        var noise = h.R.F.Noise;
        switch (road)
        {
            case "the key": Assert.True(h.Keys.Handle(Keys.G | Keys.Control)); break;
            case "the slot's own switch":
                if (transmit) noise.TransmitSetSlotOn(DenoiseFamily.Neural, true, "home"); else noise.SetSlotOn(DenoiseFamily.Neural, true, "home");
                break;
            case "Home's list":
                if (transmit) { noise.TransmitNoteSlotChoicePending(DenoiseFamily.Neural, Id); noise.TransmitChooseSlotEngine(DenoiseFamily.Neural, Id, "home"); }
                else { noise.NoteSlotChoicePending(DenoiseFamily.Neural, Id); noise.ChooseSlotEngine(DenoiseFamily.Neural, Id, "home"); }
                h.R.F.Clock.RunAll();
                break;
            case "the favourites": if (transmit) noise.TransmitStep(+1, "home"); else noise.Step(+1, "home"); break;
        }
    }

    public static IEnumerable<object[]> EarlyPresses()
    {
        foreach (bool transmit in new[] { false, true })
            foreach (string road in new[] { "the key", "Home's list", "the favourites" })
                foreach (var card in new[] { Card.None, Card.TooOld, Card.Fits })
                    yield return new object[] { road, transmit, card, true };
        foreach (bool transmit in new[] { false, true })
            foreach (string road in new[] { "the key", "Home's list", "the slot's own switch" })
                foreach (var card in new[] { Card.None, Card.Fits })
                    yield return new object[] { road, transmit, card, false };
    }

    /// <summary>Nothing is changed and nothing is said until it is known; then it is done, or refused as any press is.</summary>
    [Theory]
    [MemberData(nameof(EarlyPresses))]
    public void A_press_before_the_first_look_has_ended_waits_for_it(string road, bool transmit, Card card, bool otherRuns)
    {
        using var h = new Held(card, transmit, otherRuns ? Before : null);
        var r = h.R;
        if (road == "the favourites")
        {
            foreach (string id in new[] { Before, Id, "nnr" }) r.F.Config.NoiseFavourites.Add(new NoiseFavourite { EngineId = id });
            r.F.Noise.BeginSession();
            if (transmit) r.F.Noise.TransmitStep(+1, "home"); else r.F.Noise.Step(+1, "home");      // onto the one that runs
        }
        if (road == "the slot's own switch")
        {
            r.F.Noise.Toggle(Before, "test");       // used before here, else a first switch-on takes the mode's starting point
            r.PlayUntil(() => r.Rx.ProcessingEngineId == Before, "the engine used before");
            r.F.Noise.Toggle(Before, "test");
            if (transmit) r.F.Transmit.ChooseEngine(DenoiseFamily.Neural, Id); else r.Rx.Select(Id, out _);
            Thread.Sleep(50);
        }
        r.F.Spoken.Clear();
        r.Journal.Clear();
        var was = h.Now;
        string? current = r.F.Noise.Current;
        Ask(h, road, transmit);
        for (int i = 0; i < 20; i++) { r.Play(2); Thread.Sleep(5); }
        Assert.Equal(was, h.Now);
        Assert.Equal(current, r.F.Noise.Current);
        Assert.Empty(r.Said);
        Assert.Null(r.Runtime.Last);
        if (otherRuns) Assert.Equal(Before, r.Slot(transmit).ProcessingEngineId);

        h.LookEnds();
        if (card == Card.Fits)
        {
            Assert.Equal((road != "Home's list" || otherRuns, Id), (r.On(transmit), r.Chosen(transmit)));
            if (r.On(transmit)) r.PlayUntil(() => r.Slot(transmit).ProcessingEngineId == Id, "the engine");
            return;
        }
        Assert.Equal((was.Item1, was.Item2), (r.On(transmit), r.Chosen(transmit)));
        Assert.Empty(r.Journal);
        Assert.Contains(Why(card, transmit), r.Said);
        if (road != "the slot's own switch") Assert.Single(r.Said);         // there a receive slot had tried its engine by itself
        Assert.Empty(r.Asked);
        if (otherRuns) Assert.Equal(Before, r.Slot(transmit).ProcessingEngineId);
    }

    /// <summary>What the operator does next in that slot is what stands, whatever the look finds.</summary>
    [Theory]
    [InlineData("another engine", false)]
    [InlineData("another engine", true)]
    [InlineData("the one that runs, off", false)]
    [InlineData("the one that runs, off", true)]
    [InlineData("the list, back to the one that runs", false)]
    [InlineData("the list, back to the one that runs", true)]
    [InlineData("a preset", false)]
    [InlineData("a preset", true)]
    [InlineData("0", false)]
    [InlineData("0", true)]
    [InlineData("a step to another slot", false)]
    [InlineData("a step to another slot", true)]
    [InlineData("Escape", false)]
    [InlineData("Escape", true)]
    [InlineData("itself, off", false)]
    [InlineData("itself, off", true)]
    [InlineData("the one that runs, on", false)]
    [InlineData("the one that runs, on", true)]
    [InlineData("the slot, off", false)]
    [InlineData("the slot, off", true)]
    public void A_newer_choice_wins_over_the_press_that_waits(string newer, bool transmit)
    {
        using var h = new Held(Card.Fits, transmit);
        var r = h.R;
        var noise = r.F.Noise;
        NoiseSnapshot? picture = null;
        if (newer == "Escape") picture = noise.TakeSnapshot();
        if (newer == "a step to another slot")
        {
            foreach (string id in new[] { Before, Id, "nr4" }) r.F.Config.NoiseFavourites.Add(new NoiseFavourite { EngineId = id });
            noise.BeginSession();
            for (int i = 0; i < 2; i++) if (transmit) noise.TransmitStep(+1, "home"); else noise.Step(+1, "home");
        }
        else if (newer == "Escape") { if (transmit) noise.TransmitToggle(Id, NoiseController.LayerSource); else noise.Toggle(Id, NoiseController.LayerSource); }
        else Ask(h, "the key", transmit);
        var preset = new AudioChainPreset("another");
        switch (newer)
        {
            case "another engine": if (transmit) noise.TransmitToggle("nnr", "test"); else noise.Toggle("nnr", "test"); break;
            case "the one that runs, off": if (transmit) noise.TransmitToggle(Before, "test"); else noise.Toggle(Before, "test"); break;
            case "the list, back to the one that runs":
                if (transmit) noise.TransmitChooseSlotEngine(DenoiseFamily.Neural, Before, "home"); else noise.ChooseSlotEngine(DenoiseFamily.Neural, Before, "home");
                break;
            case "a preset":        // it asks for what is there already
                if (transmit) { var (spectral, neural) = r.F.Transmit.CaptureSlots(); preset.TransmitNoise = new TxNoiseSetup { Spectral = spectral, Neural = neural }; } else preset.ReceiveNoise = new ReceiveNoisePresetSection { Neural = new NoisePresetSlot { EngineId = Before, On = true } };
                noise.PresetStore!.Load().NoisePresets.Add(preset);
                noise.ApplyPreset(preset.Name, "test", transmit ? DenoiseDirection.Transmit : DenoiseDirection.Receive);
                break;
            case "0": if (transmit) noise.TransmitComputerOffAndBack("test"); else noise.ComputerOffAndBack("test"); break;
            case "a step to another slot": if (transmit) noise.TransmitStep(+1, "home"); else noise.Step(+1, "home"); break;
            case "Escape": noise.RestoreSnapshot(picture!, NoiseController.LayerSource); break;
            case "the one that runs, on": if (transmit) noise.TransmitSetOn(Before, true, "home"); else noise.SetOn(Before, true, "home"); break;
            case "the slot, off": if (transmit) noise.TransmitSetSlotOn(DenoiseFamily.Neural, false, "home"); else noise.SetSlotOn(DenoiseFamily.Neural, false, "home"); break;
            case "itself, off": if (transmit) noise.TransmitSetOn(Id, false, "home"); else noise.SetOn(Id, false, "home"); break;
        }
        if (newer == "a step to another slot") Assert.True(transmit ? noise.TransmitIsOn("nr4") : noise.IsOn("nr4"));
        var stands = (r.On(transmit), r.Chosen(transmit));
        Assert.NotEqual(Id, stands.Item2);
        h.LookEnds();
        Assert.Equal(Unavailability.None, r.Runtime.Probe());
        Assert.Equal(stands, (r.On(transmit), r.Chosen(transmit)));
        Assert.DoesNotContain(r.Said, s => s.StartsWith(Name(transmit), StringComparison.Ordinal) && s != Lexicon.Get("audio.noise_surface.off", ("engine", Name(transmit))));
    }

    /// <summary>The look asks the pretend clock from its own thread while the test runs it: nothing asked for may be lost or half there.</summary>
    [Fact]
    public void The_pretend_clock_loses_nothing_asked_for_from_another_thread()
    {
        const int asked = 200_000;
        var clock = new NoiseFixture.Scheduler();
        int ran = 0;
        var other = new Thread(() => { for (int i = 0; i < asked; i++) clock.After(TimeSpan.Zero, () => ran++); });
        other.Start();
        while (!other.Join(0)) clock.RunAll();
        clock.RunAll();
        Assert.Equal(asked, ran);
    }

    /// <summary>A press in the other direction is another matter, and so is one that points the arrows somewhere else.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_choice_in_the_other_direction_leaves_it_waiting_and_the_arrows_stay_where_they_were_put(bool transmit)
    {
        using var h = new Held(Card.Fits, transmit);
        var noise = h.R.F.Noise;
        Ask(h, "the key", transmit);
        if (transmit) noise.Toggle("nnr", "test"); else noise.TransmitToggle("nnr", "test");
        h.LookEnds();
        h.R.PlayUntil(() => h.R.Slot(transmit).ProcessingEngineId == Id, "the press that waited");
        Assert.Equal("nnr", h.R.Chosen(!transmit));
        Assert.Equal("nnr", noise.Current);
    }

    /// <summary>Windows never answers: that refuses nothing. The press is done, and the card is tried.</summary>
    [Theory]
    [InlineData("the key", false)]
    [InlineData("the key", true)]
    [InlineData("the favourites", false)]
    [InlineData("the favourites", true)]
    public void With_no_answer_at_all_the_press_is_done(string road, bool transmit)
    {
        using var h = new Held(Card.Fits, transmit);
        if (road == "the favourites") Favourites(h, transmit, Before, Id, "nnr");
        Ask(h, road, transmit);
        h.R.PlayUntil(() => h.R.Runtime.Last != null, "the wait to end");
        Assert.Equal(Unavailability.InitFailed, h.R.Runtime.Probe());    // positive control: nobody answered
        h.R.PlayUntil(() => h.R.On(transmit) && h.R.Chosen(transmit) == Id, "the press to be done");
        Assert.DoesNotContain(Why(Card.None, transmit), h.R.Said);
        h.Go.Set();
        h.R.PlayUntil(() => h.R.Slot(transmit).ProcessingEngineId == Id, "the engine to run");
    }

    /// <summary>These favourites, and the brackets standing on none of them, or on the first after one press when it is the engine that runs.</summary>
    private static void Favourites(Held h, bool transmit, params string[] ids)
    {
        var noise = h.R.F.Noise;
        foreach (string id in ids) h.R.F.Config.NoiseFavourites.Add(new NoiseFavourite { EngineId = id });
        noise.BeginSession();
        if (transmit) noise.SwitchLayerDirection();
        if (ids[0] == Before) StepOn(h, transmit);
        h.R.F.Spoken.Clear();
    }

    private static void StepOn(Held h, bool transmit) { if (transmit) h.R.F.Noise.TransmitStep(+1, "home"); else h.R.F.Noise.Step(+1, "home"); }

    /// <summary>The press was for the favourite stepped to. What becomes of the list, or of the arrows, while it waits does not make it another.</summary>
    [Theory]
    [InlineData("the list is put in another order", false)]
    [InlineData("the list is put in another order", true)]
    [InlineData("the arrows are put on an engine in the other direction", false)]
    [InlineData("the arrows are put on an engine in the other direction", true)]
    public void A_waiting_step_lands_on_the_favourite_it_was_for(string meanwhile, bool transmit)
    {
        using var h = new Held(Card.Fits, transmit);
        var noise = h.R.F.Noise;
        bool order = meanwhile == "the list is put in another order";
        if (order) Favourites(h, transmit, Before, Id, "nnr"); else Favourites(h, transmit, Id, Before, "nnr");
        StepOn(h, transmit);
        if (order) noise.MoveFavourite(2, 2);
        else if (transmit) noise.SetOn(Before, true, "home");
        else noise.TransmitSetOn(Before, true, "home");
        h.LookEnds();
        Assert.Equal((true, Id), (h.R.On(transmit), h.R.Chosen(transmit)));
        Assert.DoesNotContain("nnr", h.R.F.Built);
        // And the brackets stand on it: one more goes to what follows it now.
        StepOn(h, transmit);
        Assert.Equal(Before, h.R.Chosen(transmit));   // in the one list it is the last, and the first follows it
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_waiting_step_to_a_favourite_that_is_taken_out_is_dropped_and_the_next_goes_on_from_the_engine_in_use(bool transmit)
    {
        using var h = new Held(Card.Fits, transmit);
        Favourites(h, transmit, Before, Id, "nnr");
        StepOn(h, transmit);
        h.R.F.Config.NoiseFavourites.RemoveAt(1);
        h.R.Journal.Clear();
        h.LookEnds();
        Assert.Equal((true, Before), (h.R.On(transmit), h.R.Chosen(transmit)));
        Assert.Empty(h.R.Journal);
        Assert.Empty(h.R.Said);
        StepOn(h, transmit);
        Assert.Equal((true, "nnr"), (h.R.On(transmit), h.R.Chosen(transmit)));
    }

    /// <summary>Two favourites of one engine: the press after a dropped one goes on from the one in use, not from that engine's first.</summary>
    [Theory]
    [InlineData(false, +1)]
    [InlineData(true, +1)]
    [InlineData(false, -1)]
    [InlineData(true, -1)]
    public void After_a_dropped_step_the_next_goes_on_from_the_model_in_use(bool transmit, int way)
    {
        using var h = new Held(Card.Fits, transmit);
        var noise = h.R.F.Noise;
        var direction = transmit ? DenoiseDirection.Transmit : DenoiseDirection.Receive;
        void Go() { if (transmit) noise.TransmitStep(way, "home"); else noise.Step(way, "home"); }
        var ids = way > 0 ? new[] { ("nnr", "standard"), ("nnr", "premium"), (Id, null), (Before, null) }
            : new (string, string?)[] { (Before, null), ("nnr", "standard"), (Id, null), ("nnr", "premium") };
        foreach (var (id, model) in ids) h.R.F.Config.NoiseFavourites.Add(new NoiseFavourite { EngineId = id, Model = model });
        noise.BeginSession();
        if (transmit) noise.SwitchLayerDirection();
        if (way > 0) Go();
        Go();
        Assert.Equal("premium", noise.CurrentModel("nnr", direction));
        Go();
        h.R.F.Config.NoiseFavourites.RemoveAt(2);
        h.LookEnds();
        Assert.Equal(("nnr", "premium"), (h.R.Chosen(transmit), noise.CurrentModel("nnr", direction)));
        Go();
        if (way > 0) Assert.Equal(Before, h.R.Chosen(transmit));
        else Assert.Equal(("nnr", "standard"), (h.R.Chosen(transmit), noise.CurrentModel("nnr", direction)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_key_that_waits_leaves_the_arrows_with_the_equaliser(bool transmit)
    {
        string[] Up(bool press)
        {
            using var h = new Held(Card.None, transmit);
            Assert.True(h.Keys.Handle(NoiseLayerKeys.EqualizerKey));
            if (press) Ask(h, "the key", transmit);
            h.LookEnds();
            h.R.F.Spoken.Clear();
            Assert.True(h.Keys.Handle(Keys.Up));
            return h.R.Said;
        }
        Assert.Equal(Up(press: false), Up(press: true));
    }

    // ── What the operator can put right is not this ──

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void With_a_card_that_fits_it_is_chosen_and_explained_and_the_page_is_offered(bool transmit, bool oldDriver)
    {
        using var r = new Rig(Card.FitsAndNothingInstalled);
        if (oldDriver) { r.Computer.Adapters = new() { new(PretendNvidiaEnvironment.Card, "31.0.15.0001") }; r.Runtime.Look("the test"); }
        if (transmit) r.F.Noise.TransmitToggle(Id, "test"); else r.F.Noise.Toggle(Id, "test");
        r.PlayUntil(() => r.Asked.Count > 0, "the page to be offered");
        r.PlayOn();
        Assert.StartsWith(Lexicon.Get(oldDriver ? "audio.noise_surface.unavailable.drivertooold" : "audio.noise_surface.unavailable.runtimemissing", ("engine", Name(transmit))), Assert.Single(r.Asked));
        Assert.Equal((true, Id), (r.On(transmit), r.Chosen(transmit)));
        Assert.Equal("", r.Slot(transmit).StandInEngineId);
    }

    // ── A card that went, and one that arrives ──

    /// <summary>It was seen in this run and never used: once it is gone a press is taken, and the stand-in runs.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_card_that_was_seen_and_went_gives_the_stand_in_and_is_not_refused(bool transmit)
    {
        using var r = new Rig(Card.Fits);
        r.Put(Card.None);
        r.Changed();
        r.PlayUntil(() => r.Runtime.Probe() == Unavailability.NoSupportedGpu, "the card to be gone");
        if (transmit) r.F.Noise.TransmitToggle(Id, "test"); else r.F.Noise.Toggle(Id, "test");
        r.PlayUntil(() => r.Slot(transmit).StandInEngineId == StandIn, "the stand-in");
        Assert.Equal((true, Id), (r.On(transmit), r.Chosen(transmit)));
        r.Put(Card.Fits);
        r.Changed();
        r.PlayUntil(() => r.Slot(transmit).ProcessingEngineId == Id, "the engine itself");
    }

    /// <summary>The same with an old card left in the computer: what is found is another reason, and it is still the card that went.</summary>
    [Fact]
    public void A_card_that_went_and_left_an_old_one_gives_the_stand_in()
    {
        using var r = new Rig(Card.Fits);
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntil(() => r.Rx.ProcessingEngineId == Id, "the engine");
        r.Put(Card.TooOld);
        r.Changed();
        r.PlayUntil(() => r.Rx.StandInEngineId == StandIn, "the stand-in");
        Assert.Equal(Unavailability.GpuTooOld, r.Runtime.Probe());
        r.F.Noise.Toggle(Id, "test");
        r.F.Spoken.Clear();
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntil(() => r.Rx.StandInEngineId == StandIn, "the stand-in again");
        Assert.Equal((true, Id), (r.On(false), r.Chosen(false)));
    }

    /// <summary>No card at the start, and one arrives: the rows are available without a restart, and a choice that was saved runs.</summary>
    [Theory]
    [InlineData(Card.None, false)]
    [InlineData(Card.None, true)]
    [InlineData(Card.TooOld, false)]
    public void A_card_that_arrives_makes_it_available_and_a_saved_choice_runs(Card card, bool transmit)
    {
        using var r = new Rig(card);
        if (transmit) { r.F.Transmit.ChooseEngine(DenoiseFamily.Neural, Id); r.F.Transmit.SetEnabled(DenoiseFamily.Neural, true); }
        else { r.Rx.Select(Id, out _); r.Rx.Enabled = true; }
        r.PlayOn();
        Assert.NotEqual(Id, r.Slot(transmit).ProcessingEngineId);
        r.F.Spoken.Clear();
        r.Put(Card.Fits);
        r.Changed();
        r.PlayUntil(() => r.Slot(transmit).ProcessingEngineId == Id, "the saved choice to run");
        Assert.Equal(Name(), transmit ? r.F.Noise.TransmitMarkedName(Id) : r.F.Noise.MarkedName(Id));
        // And in the other direction, where nothing was saved, its key is an ordinary one now.
        if (transmit) r.F.Noise.Toggle(Id, "test"); else r.F.Noise.TransmitToggle(Id, "test");
        r.PlayUntil(() => r.Slot(!transmit).ProcessingEngineId == Id, "the key to turn it on");
    }

    /// <summary>The same, and a choice that was saved in the other direction runs with it, as when Windows says so.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_look_after_a_refused_press_wakes_a_saved_choice_in_the_other_direction(bool saved)
    {
        using var r = new Rig(Card.None);
        if (saved) { r.F.Transmit.ChooseEngine(DenoiseFamily.Neural, Id); r.F.Transmit.SetEnabled(DenoiseFamily.Neural, true); }
        else { r.Rx.Select(Id, out _); r.Rx.Enabled = true; }
        r.PlayOn();
        Assert.NotEqual(Id, r.Slot(saved).ProcessingEngineId);
        r.Put(Card.Fits);
        if (saved) r.F.Noise.Toggle(Id, "test"); else r.F.Noise.TransmitToggle(Id, "test");
        r.PlayUntil(() => r.Slot(saved).ProcessingEngineId == Id, "the saved choice to run");
        Assert.Equal(Before, r.Chosen(!saved));                          // the press itself was refused, and stays so
    }

    /// <summary>Windows never says that the adapters changed: a press that is refused still makes the computer be looked at, so the next one finds the card.</summary>
    [Fact]
    public void A_refused_press_looks_again_so_an_arrival_nobody_reported_is_found()
    {
        using var r = new Rig(Card.None);
        r.Put(Card.Fits);
        r.F.Noise.Toggle(Id, "test");
        Assert.Equal(Why(Card.None, false), Assert.Single(r.Said));
        PretendNvidiaRuntime.Until(() => r.Runtime.Probe() == Unavailability.None, "the look");
        Assert.Equal(Before, r.Chosen(false));
        r.F.Noise.Toggle(Id, "test");
        r.PlayUntil(() => r.Rx.ProcessingEngineId == Id, "the engine");
    }
}
