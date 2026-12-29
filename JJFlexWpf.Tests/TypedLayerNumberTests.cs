using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// A number typed in a layer (#778, ruled by Noel 2026-12-27 13:03): digits
/// build it, Enter sets it and Escape drops it with the layer still open. The
/// real audio and noise layers through the real key handler; the filter side
/// over the engine with plain numbers.
/// </summary>
/// <remarks>Windowless: every test asserts it. No radio: the rig has never connected.</remarks>
public sealed class TypedLayerNumberTests : IDisposable
{
    private readonly FlexBase _rig;
    private readonly NoiseFixture _noise;
    private readonly VerbosityLevel _before = ScreenReaderOutput.CurrentVerbosity;
    private KeyLayerHelp.HelpPresentation? _presented;

    public TypedLayerNumberTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        SpeechStateReset.Now();        // a refusal waits behind a safety sentence, so one left by the class before would hold it
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
        _rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
        _noise = new NoiseFixture();
        KeyCommands.NoiseLayerGateOverride = _ => CapabilityBlock.None;
        KeyLayerHelp.PresentationSink = model => _presented = model;
    }

    public void Dispose()
    {
        KeyLayerHelp.PresentationSink = null;
        KeyCommands.NoiseLayerGateOverride = null;
        ScreenReaderOutput.CurrentVerbosity = _before;
        SpeechStateReset.Now();        // a held answer is not said into the next class
        _noise.Dispose();
        _rig.Dispose();
    }

    private KeyCommands Commands() => new(new KeyCommandContext
    {
        GetRigControl = () => _rig,
        GetPower = () => true,
    }, setDefault: true);

    /// <summary>The audio layer with a setting picked; X is VOX gain, 0 to 100.</summary>
    private KeyCommands Audio(Keys pick)
    {
        var commands = Commands();
        commands.EnterAudioLayer(onPan: false);
        Assert.True(commands.DoCommand(pick));
        return commands;
    }

    private static void Type(KeyCommands commands, params Keys[] keys)
    {
        foreach (var k in keys) Assert.True(commands.DoCommand(k), k.ToString());
    }

    private static string Said => ScreenReaderOutput.RecentMessages.First();
    private static string NoNumber => Lexicon.Get("audio.value_layer.no_number_here");
    private static string Range(string low, string high) => Lexicon.Get("audio.value_layer.number_range", ("low", low), ("high", high));

    /// <summary>
    /// An answer waits out the answer before it on the same setting (the
    /// arbiter's anti-clip gap), which these keys, pressed at once, are inside.
    /// </summary>
    private static void AssertSays(string sentence) =>
        Assert.True(System.Threading.SpinWait.SpinUntil(() => ScreenReaderOutput.RecentMessages.Any(m => m.Contains(sentence)), 3000),
            sentence + " was not said; last: " + Said);

    [Fact]
    public void Six_five_Enter_sets_sixty_five_and_the_layer_stays_open()
    {
        var commands = Audio(Keys.X);
        var layer = commands.LiveValueLayer!;
        Type(commands, Keys.D6);
        Assert.Equal("6", Said);
        Type(commands, Keys.NumPad5, Keys.Return);

        Assert.Same(layer, commands.LiveValueLayer);
        Assert.Equal(65, layer.CurrentValue);
        AssertSays(Lexicon.Get("audio.audio_layer.vox_gain", ("value", 65)));

        Type(commands, Keys.Return);       // nothing typed now: Enter closes, as it always did
        Assert.Null(commands.LiveValueLayer);
    }

    [Fact]
    public void Escape_after_a_digit_changes_nothing_and_stays_and_the_next_Escape_closes()
    {
        var commands = Audio(Keys.X);
        int before = commands.LiveValueLayer!.CurrentValue;
        Type(commands, Keys.D6, Keys.Escape);
        Assert.Equal(before, commands.LiveValueLayer!.CurrentValue);
        Assert.Equal(Lexicon.Get("audio.field.cancelled"), Said);
        Type(commands, Keys.Escape);
        Assert.Null(commands.LiveValueLayer);
    }

    [Fact]
    public void A_nought_after_a_digit_is_a_digit_and_alone_it_still_jumps_to_the_centre()
    {
        var gain = Audio(Keys.X);
        Type(gain, Keys.D4, Keys.D0, Keys.Return);
        Assert.Equal(40, gain.LiveValueLayer!.CurrentValue);

        var pan = Audio(Keys.P);
        Type(pan, Keys.D2, Keys.D0, Keys.Return);
        Assert.Equal(20, pan.LiveValueLayer!.CurrentValue);
        Type(pan, Keys.D0);
        Assert.False(pan.LiveValueLayer!.IsTypingANumber);
        Assert.Equal(50, pan.LiveValueLayer!.CurrentValue);
    }

    [Fact]
    public void Out_of_range_is_refused_with_the_range_and_nothing_is_set()
    {
        var commands = Audio(Keys.X);
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;   // the range is an answer: said at every level
        int before = commands.LiveValueLayer!.CurrentValue;
        Type(commands, Keys.D1, Keys.D5, Keys.D0, Keys.Return);
        Assert.Equal(before, commands.LiveValueLayer!.CurrentValue);
        Assert.False(commands.LiveValueLayer!.IsTypingANumber);
        Assert.Equal(Range("0", "100"), Said);
    }

    [Fact]
    public void A_choice_takes_no_number_and_with_nothing_picked_the_layer_asks_for_a_setting()
    {
        var commands = Audio(Keys.S);      // the speech processor's level: a choice of three
        Type(commands, Keys.D4);
        Assert.False(commands.LiveValueLayer!.IsTypingANumber);
        Assert.StartsWith(NoNumber, Said);

        var fresh = Commands();
        fresh.EnterAudioLayer(onPan: false);
        Type(fresh, Keys.D4);
        Assert.False(fresh.LiveValueLayer!.IsTypingANumber);
        Assert.StartsWith("Pick a target first", Said);
    }

    [Fact]
    public void Backspace_takes_back_a_digit_and_any_other_key_drops_the_number_and_does_its_job()
    {
        var commands = Audio(Keys.X);
        Type(commands, Keys.D6, Keys.D5, Keys.Back, Keys.Return);
        Assert.Equal(6, commands.LiveValueLayer!.CurrentValue);

        Type(commands, Keys.D9, Keys.Back);
        Assert.False(commands.LiveValueLayer!.IsTypingANumber);

        Type(commands, Keys.D9, Keys.Up);
        Assert.False(commands.LiveValueLayer!.IsTypingANumber);
        Assert.Equal(11, commands.LiveValueLayer!.CurrentValue);
        Type(commands, Keys.D9, Keys.M);
        Assert.Equal("mic", commands.LiveValueLayer!.CurrentTarget!.Id);
    }

    [Fact]
    public void A_point_or_a_minus_the_value_does_not_have_is_refused_and_the_number_kept()
    {
        var commands = Audio(Keys.X);
        Type(commands, Keys.D6, Keys.OemPeriod, Keys.OemMinus, Keys.D5, Keys.Return);
        Assert.Equal(65, commands.LiveValueLayer!.CurrentValue);
    }

    [Fact]
    public void The_VOX_delay_is_set_to_a_value_the_radio_can_hold_and_that_is_what_is_said()
    {
        var commands = Audio(Keys.D);
        Type(commands, Keys.D4, Keys.D2, Keys.D5, Keys.Return);
        Assert.Equal(420, commands.LiveValueLayer!.CurrentValue);
        AssertSays(Lexicon.Get("audio.audio_layer.vox_delay", ("value", 420)));
    }

    // ── The filter layer: an edge is whichever was last moved ──

    [Fact]
    public void In_a_layer_picked_by_modifier_the_number_goes_to_the_edge_last_moved()
    {
        int low = 100, high = 2800;
        ValueTarget Edge(string id, ShiftSide side, Func<int> read, Action<int> apply, Func<int, int> hold, bool typed = true) => new()
        {
            Id = id, Group = "receive", Shift = side, Axes = ValueLayerAxes.Both, Min = -12000, Max = 12000, Step = 50, FineStep = 50,
            Linked = true, TakesTypedNumber = typed, Read = read, Apply = apply, Constrain = hold, Number = v => id + " " + v,
        };
        var layer = ValueSubLayer.Enter(new ValueSubLayerDefinition
        {
            Id = "filter",
            Selection = ValueLayerSelection.ByModifier,
            Targets = new List<ValueTarget>
            {
                Edge("low", ShiftSide.Left, () => low, v => low = v, v => Math.Clamp(v, -5000, high - 50)),
                Edge("high", ShiftSide.Right, () => high, v => high = v, v => Math.Clamp(v, low + 50, 5000)),
            },
            GroupKeys = new Dictionary<Keys, string> { [Keys.R] = "receive" },
            InitialGroup = "receive",
            Snapshot = () => () => { },
            ShiftSideNow = () => ShiftSide.Left,
            DescribeClosed = () => "closed",
            DescribeUnknownKey = (_, _) => "which edge",
        });
        void Press(params Keys[] keys) { foreach (var k in keys) Assert.Equal(ValueLayerKeyResult.Handled, layer.HandleKey(k)); }

        Press(Keys.D3);
        Assert.False(layer.IsTypingANumber);
        Assert.Equal("which edge", Said);

        Press(Keys.Up | Keys.Shift);
        int moved = low;
        Press(Keys.OemMinus, Keys.D2, Keys.D7, Keys.D3, Keys.Return);
        Assert.Equal(-273, low);                       // a number typed is a number set, not rounded to the arrows' step
        Assert.NotEqual(moved, low);
        Assert.Equal(2800, high);
        Press(Keys.D9, Keys.D0, Keys.D0, Keys.D0, Keys.Return);
        Assert.Equal(Range("-5000", "2750"), Said);    // the range is what the filter allows now
        Assert.Equal(-273, low);
        layer.Drop();
    }

    // ── The noise layer: whatever the arrows are on ──

    private KeyCommands Noise(params Keys[] keys)
    {
        var commands = Commands();
        commands.EnterNoiseLayer(_noise.Noise);
        Type(commands, keys);
        return commands;
    }

    [Fact]
    public void A_noise_level_is_typed_in_the_number_it_is_said_in_within_its_true_limits()
    {
        var commands = Noise(Keys.N);
        var level = _noise.Noise.CurrentLever!;
        Assert.Equal(NoiseLeverKind.RadioLevel, level.Kind);
        Type(commands, Keys.D6, Keys.D5, Keys.Return);
        Assert.Equal(65, _noise.Noise.NumberOf(level));
        Type(commands, Keys.D1, Keys.D0, Keys.D0, Keys.Return);
        Assert.Equal(Range("0", "99"), Said);          // Standard NR stops at 99 (#1553)
        Assert.Equal(65, _noise.Noise.NumberOf(level));

        Type(commands, Keys.D4 | Keys.Control);        // an engine's own key still wins
        var main = _noise.Noise.CurrentLever!;
        Assert.Equal("nr4", main.EngineId);
        Type(commands, Keys.D1, Keys.D5, Keys.Return);
        Assert.Equal(15, _noise.Noise.NumberOf(main));
        Assert.Contains(_noise.Noise.ValueText(main), _noise.Spoken.Last);
        Assert.NotNull(commands.LiveValueLayer);
    }

    [Fact]
    public void Every_setting_of_every_computer_engine_takes_both_its_ends_and_a_choice_takes_no_number()
    {
        var method = _noise.Noise.Levers("nr2", includeAdvanced: true).Single(l => l.Descriptor?.Name == "gain_method");
        _noise.Noise.Set(method, null, "trained", "test");    // its two thresholds have decimals
        int numbers = 0, choices = 0, decimals = 0;
        foreach (var engine in new[] { "nr2", "nr4", "rnnoise", "nnr" })
            foreach (var lever in _noise.Noise.Levers(engine, includeAdvanced: true))
            {
                var typed = _noise.Noise.TypedNumber(lever, "test");
                if (lever.Descriptor?.Kind == EngineSettingKind.Choice) { Assert.Null(typed); choices++; continue; }
                if (typed == null) continue;
                numbers++;
                if (typed.Decimals) decimals++;
                foreach (double end in new[] { typed.Max, typed.Min })
                {
                    typed.Set(end);
                    Assert.Equal(end, _noise.Noise.NumberOf(lever)!.Value, 2);
                }
            }
        Assert.True(numbers >= 4 && choices > 0 && decimals > 0, $"positive control: {numbers} numbers, {decimals} with decimals, {choices} choices");
    }

    [Fact]
    public void Our_equaliser_takes_a_decibel_with_a_point_and_the_kind_takes_no_number()
    {
        var commands = Noise(NoiseLayerKeys.AddBandKey);
        Type(commands, Keys.D3);                       // the cursor is on the band's kind
        Assert.False(commands.LiveValueLayer!.IsTypingANumber);
        Assert.StartsWith(NoNumber, Said);
        Type(commands, Keys.Tab, Keys.Tab);            // frequency, gain
        Type(commands, Keys.OemMinus, Keys.D2, Keys.OemPeriod, Keys.D5, Keys.Return);
        Assert.Contains(ParametricEqEditorModel.GainText(-2.5), _noise.Spoken.Last);
        Type(commands, Keys.D3, Keys.D0, Keys.Return);
        Assert.Equal(Range("-24", "24"), Said);

        // Q, from the keypad.
        Type(commands, Keys.Tab, Keys.NumPad0, Keys.Decimal, Keys.NumPad7, Keys.Return);
        Assert.Contains(ParametricEqEditorModel.QText(0.7), _noise.Spoken.Last);
    }

    /// <summary>
    /// #1605, ruled by Noel 2026-12-28 10:40: typing 0.7 for Q turned the computer's
    /// noise engines off at the 0. A leading 0 begins a number where the value has
    /// decimals, and does what it always did everywhere else.
    /// </summary>
    [Fact]
    public void A_leading_nought_begins_a_number_where_the_value_has_decimals_and_nowhere_else()
    {
        _noise.Noise.Toggle("rnnoise", "test");
        var commands = Noise(NoiseLayerKeys.AddBandKey);
        Type(commands, Keys.Tab, Keys.Tab, Keys.Tab);  // frequency, gain, Q
        Type(commands, Keys.D0);
        Assert.True(commands.LiveValueLayer!.IsTypingANumber);
        Assert.Equal("0", Said);
        Type(commands, Keys.OemPeriod, Keys.D7, Keys.Return);
        Assert.Contains(ParametricEqEditorModel.QText(0.7), _noise.Spoken.Last);
        Assert.True(_noise.Noise.IsOn("rnnoise"));

        // Nothing after the 0: Enter answers it as any number, and another key drops it. No engine is switched.
        Type(commands, Keys.D0, Keys.Return);
        Assert.Equal(Range(Text(JJPortaudio.BiquadCoefficients.MinQ), Text(JJPortaudio.BiquadCoefficients.MaxQ)), Said);
        Type(commands, Keys.D0, Keys.Escape);
        Assert.Equal(Lexicon.Get("audio.field.cancelled"), Said);
        Type(commands, Keys.D0, Keys.Up);
        Assert.False(commands.LiveValueLayer!.IsTypingANumber);
        Assert.True(_noise.Noise.IsOn("rnnoise"));

        // Frequency has no decimals: 0 is the layer's own key there, off and back.
        Type(commands, Keys.Tab | Keys.Shift, Keys.Tab | Keys.Shift, Keys.D0);
        Assert.False(commands.LiveValueLayer!.IsTypingANumber);
        Assert.False(_noise.Noise.IsOn("rnnoise"));
        Type(commands, Keys.D0);
        Assert.True(_noise.Noise.IsOn("rnnoise"));
    }

    [Fact]
    public void The_compressor_and_the_de_esser_take_their_own_numbers()
    {
        var commands = Noise(NoiseLayerKeys.DirectionKey, NoiseLayerKeys.DeEsserKey);
        var d = NoiseController.DeEsserLevers[0];
        foreach (char c in Text(d.Max)) Type(commands, KeyOf(c));
        Type(commands, Keys.Return);
        Assert.Contains(_noise.Noise.DeEsserLeverName(d), _noise.Spoken.Last);
        Assert.Contains(Text(d.Max).TrimStart('-'), _noise.Spoken.Last);

        Type(commands, NoiseLayerKeys.CompressorKey);
        var c0 = NoiseController.CompressorLevers.First(l => !l.SplitBandOnly);
        foreach (char c in Text(c0.Min)) Type(commands, KeyOf(c));
        Type(commands, Keys.Return);
        Assert.Contains(Text(c0.Min).TrimStart('-'), _noise.Spoken.Last);
    }

    private static string Text(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    private static Keys KeyOf(char c) => c switch { '-' => Keys.OemMinus, '.' => Keys.OemPeriod, _ => Keys.D0 + (c - '0') };

    // ── From the key list ──

    [Fact]
    public void In_the_key_list_a_number_and_its_Enter_and_Escape_go_to_the_layer_and_moving_on_drops_it()
    {
        var commands = Audio(Keys.X);
        Type(commands, Keys.H);
        var list = _presented!.List!;
        void Press(params Keys[] keys) { foreach (var k in keys) Assert.NotEqual(LayerKeyList.Answer.LeaveAlone, list.Press(k)); }

        Press(Keys.D6, Keys.D5, Keys.Return);
        Assert.Equal(65, commands.LiveValueLayer!.CurrentValue);
        Press(Keys.D4, Keys.Escape);
        Assert.Equal(65, commands.LiveValueLayer!.CurrentValue);
        Press(Keys.D4, Keys.Down);
        Assert.False(commands.LiveValueLayer!.IsTypingANumber);
        Assert.Equal(65, commands.LiveValueLayer!.CurrentValue);
    }

    [Fact]
    public void A_zero_after_a_refused_digit_never_switches_engines()
    {
        var commands = Noise(Keys.D2 | Keys.Control, NoiseLayerKeys.AddBandKey);
        Assert.True(_noise.Noise.IsOn("nr2"));
        Type(commands, Keys.D7);
        Assert.StartsWith(NoNumber, Said);
        Type(commands, Keys.D0, Keys.D0);
        Assert.True(_noise.Noise.IsOn("nr2"));
        Type(commands, Keys.Space, Keys.D0);
        Assert.False(_noise.Noise.IsOn("nr2"));
    }
}
