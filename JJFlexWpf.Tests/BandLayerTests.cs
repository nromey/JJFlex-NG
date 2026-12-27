using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using HamBands;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1429 step 7, the band layer (JJ key B; design 9.4, ruled by Noel
/// 2026-12-16 17:32, Q5): it opens with the bands picked, plain Up and Down
/// step bands through the window's band navigation, Home and End go to 160
/// and 6 metres, F3 to F9 and Shift+F3 to Shift+F6 jump to a named band, C
/// picks the 60 metre channels and B the bands again, S speaks the band and
/// the frequency, and Escape goes back to the frequency the layer opened on (driven in <see cref="LayerEscapeTests"/>).
/// Driven through the real <see cref="KeyCommands.DoCommand(Keys, bool)"/>,
/// the real layer and the real <see cref="FreqOutHandlers"/>.
/// </summary>
/// <remarks>
/// <b>Windowless, proved:</b> an MTA thread
/// (<see cref="NoiseReductionPerChannelTests.AssertWindowless"/>), a
/// <see cref="MainWindow"/> built as an uninitialized object, and
/// <see cref="TuningDoorTargetTests.Station"/>'s vendored radio on a fake
/// transport that writes nowhere, with one slice on 14.100 MHz. Every key in
/// this layer moves the receive slice since the steps 6 to 8 repair round
/// (repair 4), so the frequency read here is the radio's receive frequency.
/// Band memory is off, so a jump lands on the band's centre. The 60 metre
/// channel steps are driven in <see cref="LayerEscapeTests"/>. H, the slash
/// key and the Shift+letter slice jumps are never pressed here.
/// <see cref="QuietRun"/> diverts every earcon and utterance. <b>What this
/// cannot see:</b> what the screen reader says, the tones, band memory and a
/// real radio's timing.
/// </remarks>
public sealed class BandLayerTests : IDisposable
{
    private readonly TuningDoorTargetTests.Station _station;
    private readonly VerbosityLevel _verbosityBefore;

    /// <summary>The receive slice's frequency, which every key here moves.</summary>
    private ulong _hz => _station.Rig.RXFrequency;
    private int _boxOpened;

    public BandLayerTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityBefore = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;

        _station = new TuningDoorTargetTests.Station(split: false);
        _station.Main.CurrentAudioConfig = new AudioOutputConfig { TuneDebounceEnabled = false };
        Assert.Equal(14_100_000UL, _hz);
    }

    public void Dispose()
    {
        ScreenReaderOutput.CurrentVerbosity = _verbosityBefore;
        try { _station.Dispose(); } catch { }
    }

    private static ulong Centre(Bands.BandNames band)
    {
        var info = Bands.Query(band)!;
        return (info.Low + info.High) / 2;
    }

    private Bands.BandNames? BandNow => Bands.Query(_hz)?.Band;

    private KeyCommands Open()
    {
        var context = new KeyCommandContext
        {
            GetRigControl = () => _station.Rig,
            GetPower = () => true,
            GetMainWindow = () => _station.Main,
            WriteFreq = () => _boxOpened++,   // the frequency box (Ctrl+F's row); none is shown
        };
        var commands = new KeyCommands(context, setDefault: true);
        commands.LayerWindowProbe = () => null;
        Press(commands, Keys.J | Keys.Control);
        Press(commands, Keys.B);
        Assert.NotNull(commands.LiveValueLayer);
        Assert.Equal(new[] { "bands", "channels" }, commands.LiveValueLayer!.Targets.Select(t => t.Id).ToArray());
        return commands;
    }

    private static void Press(KeyCommands commands, Keys k) => Assert.True(commands.DoCommand(k, fromDialog: false));

    private static string? SpokenAfter(Action press)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        Assert.Equal(marker, ScreenReaderOutput.RecentMessages.FirstOrDefault());
        press();
        string? first = ScreenReaderOutput.RecentMessages.FirstOrDefault();
        return first == marker ? null : first;
    }

    /// <summary>
    /// Noel, 2026-12-20 21:53: "ctrl+f doesn't work the same way in any other
    /// layer". Only the tuning layer lets Ctrl+F through to the frequency box;
    /// here it is refused with the layer's own line and the layer stays.
    /// </summary>
    [Fact]
    public void Ctrl_f_is_refused_here_and_the_layer_stays()
    {
        var commands = Open();
        Assert.NotNull(commands.Lookup(Keys.F | Keys.Control));   // it is the frequency box out there
        string? said = SpokenAfter(() => Press(commands, Keys.F | Keys.Control));
        Assert.NotNull(commands.LiveValueLayer);
        Assert.True(commands.LiveValueLayer!.IsLive);
        Assert.Equal(0, _boxOpened);
        Assert.Equal(Lexicon.Get("audio.value_layer.unknown_key", ("layer", "Band layer")), said);

        // Positive control: with the layer closed by Enter, the same chord
        // opens the box.
        Press(commands, Keys.Return);
        Assert.Null(commands.LiveValueLayer);
        Press(commands, Keys.F | Keys.Control);
        Assert.Equal(1, _boxOpened);
    }

    [Fact]
    public void It_opens_with_the_bands_picked_and_up_and_down_step_the_bands()
    {
        var commands = Open();
        Assert.Equal("bands", commands.LiveValueLayer!.CurrentTarget?.Id);
        Press(commands, Keys.Up);
        Assert.Equal(Bands.BandNames.m17, BandNow);
        Press(commands, Keys.Down);
        Press(commands, Keys.Down);
        Assert.Equal(Bands.BandNames.m30, BandNow);
        Assert.True(commands.LiveValueLayer!.IsLive);
    }

    /// <summary>#1542: one press moves one band; the key held down moves no more, and two real presses move two.</summary>
    [Fact]
    public void A_held_key_steps_one_band_and_a_second_press_steps_another()
    {
        var commands = Open();
        var repeat = typeof(MainWindow).GetField("_registryKeyIsRepeat", BindingFlags.Instance | BindingFlags.NonPublic)!;
        void Held(Keys k)
        {
            repeat.SetValue(_station.Main, true);   // as step 4 of the window's key handler sets it for a repeat
            try { Press(commands, k); } finally { repeat.SetValue(_station.Main, false); }
        }
        Press(commands, Keys.Down);
        Assert.Equal(Bands.BandNames.m30, BandNow);
        for (int i = 0; i < 5; i++) Held(Keys.Down);
        Assert.Equal(Bands.BandNames.m30, BandNow);
        Press(commands, Keys.Down);
        Assert.Equal(Bands.BandNames.m40, BandNow);
        Assert.Null(SpokenAfter(() => { Held(Keys.Home); Held(Keys.End); Held(Keys.Up); }));   // nothing said again either
        Assert.Equal(Bands.BandNames.m40, BandNow);
    }

    [Fact]
    public void Home_and_end_go_to_160_and_6_metres_and_say_the_end_when_already_there()
    {
        var commands = Open();
        Press(commands, Keys.Home);
        Assert.Equal(Centre(Bands.BandNames.m160), _hz);
        _station.AnswerLastTune(ok: true);   // the jump's echo is awaited until the radio answers
        _station.Reports(0, 1.850);
        Assert.Equal(1_850_000UL, _hz);
        string? said = SpokenAfter(() => Press(commands, Keys.Home));
        Assert.Equal(1_850_000UL, _hz);   // already there: no jump, no band memory recall
        Assert.Equal(Lexicon.Get("settings.band.list_edge", ("edge", Lexicon.Get("settings.band.list_bottom"))), said);
        Press(commands, Keys.End);
        Assert.Equal(Centre(Bands.BandNames.m6), _hz);
    }

    [Theory]
    [InlineData(Keys.F3, Bands.BandNames.m160)]
    [InlineData(Keys.F4, Bands.BandNames.m80)]
    [InlineData(Keys.F5, Bands.BandNames.m40)]
    [InlineData(Keys.F7, Bands.BandNames.m15)]
    [InlineData(Keys.F8, Bands.BandNames.m10)]
    [InlineData(Keys.F9, Bands.BandNames.m6)]
    [InlineData(Keys.F4 | Keys.Shift, Bands.BandNames.m30)]
    [InlineData(Keys.F5 | Keys.Shift, Bands.BandNames.m17)]
    [InlineData(Keys.F6 | Keys.Shift, Bands.BandNames.m12)]
    public void The_window_s_band_keys_jump_inside_the_layer(Keys key, Bands.BandNames band)
    {
        var commands = Open();
        Press(commands, key);
        Assert.Equal(band, BandNow);
        Assert.True(commands.LiveValueLayer!.IsLive);
    }

    [Fact]
    public void The_layer_s_band_keys_are_the_registry_s_default_band_keys()
    {
        // The two lists must not drift: every chord the layer names is the
        // window's own default for the same band.
        var commands = new KeyCommands(new KeyCommandContext(), setDefault: true);
        foreach (var (key, band) in new[]
        {
            (Keys.F3, Bands.BandNames.m160), (Keys.F4, Bands.BandNames.m80), (Keys.F5, Bands.BandNames.m40),
            (Keys.F6, Bands.BandNames.m20), (Keys.F7, Bands.BandNames.m15), (Keys.F8, Bands.BandNames.m10),
            (Keys.F9, Bands.BandNames.m6), (Keys.F3 | Keys.Shift, Bands.BandNames.m60),
            (Keys.F4 | Keys.Shift, Bands.BandNames.m30), (Keys.F5 | Keys.Shift, Bands.BandNames.m17),
            (Keys.F6 | Keys.Shift, Bands.BandNames.m12),
        })
        {
            Assert.Equal(band, KeyCommands.BandLayerFunctionKey(key));
            Assert.True(commands.KeyDictionary.TryGetValue(key, out var rows), key + " is not bound in the window");
            Assert.Contains(rows!, r => r.KeyDef.Id.ToString() == "BandJump" + band.ToString().Substring(1));
        }
        Assert.Null(KeyCommands.BandLayerFunctionKey(Keys.F2));
    }

    [Fact]
    public void C_picks_the_60_metre_channels_and_b_picks_the_bands_again()
    {
        var commands = Open();
        Press(commands, Keys.C);
        Assert.Equal("channels", commands.LiveValueLayer!.CurrentTarget?.Id);
        Press(commands, Keys.B);
        Assert.Equal("bands", commands.LiveValueLayer!.CurrentTarget?.Id);
    }

    /// <summary>
    /// Repair 6 (a builder's choice): with the 60 metre channels picked, Home
    /// and End still go to the band ends, and pick the bands again, so Up then
    /// steps a band from there rather than a channel back on 60 metres.
    /// </summary>
    [Theory]
    [InlineData(Keys.Home, Bands.BandNames.m160, Bands.BandNames.m80)]
    [InlineData(Keys.End, Bands.BandNames.m6, Bands.BandNames.m10)]
    public void After_c_home_and_end_pick_the_bands_and_jump(Keys key, Bands.BandNames end, Bands.BandNames next)
    {
        var commands = Open();
        Press(commands, Keys.C);
        Assert.Equal("channels", commands.LiveValueLayer!.CurrentTarget?.Id);
        Press(commands, key);
        Assert.Equal("bands", commands.LiveValueLayer!.CurrentTarget?.Id);
        Assert.Equal(end, BandNow);
        _station.AnswerLastTune(ok: true);
        Press(commands, key == Keys.Home ? Keys.Up : Keys.Down);
        Assert.Equal(next, BandNow);
        Assert.True(commands.LiveValueLayer!.IsLive);
    }

    [Fact]
    public void S_speaks_the_band_and_the_frequency_and_changes_nothing()
    {
        var commands = Open();
        string? said = SpokenAfter(() => Press(commands, Keys.S));
        Assert.NotNull(said);
        Assert.Contains(FreqOutHandlers.BandWords(Bands.BandNames.m20), said!);
        Assert.Equal(14_100_000UL, _hz);
        Assert.Empty(_station.Tunes());
    }

    /// <remarks>
    /// Escape's restore waits for a radio's answer since the steps 6 to 8
    /// repair round, so it is driven on a vendored radio in
    /// <see cref="LayerEscapeTests"/>.
    /// </remarks>
    [Fact]
    public void Enter_keeps_the_band()
    {
        var commands = Open();
        Press(commands, Keys.F9);
        Press(commands, Keys.Return);
        Assert.Null(commands.LiveValueLayer);
        Assert.Equal(Bands.BandNames.m6, BandNow);
    }

    [Fact]
    public void Escape_with_nothing_moved_says_nothing_changed()
    {
        var commands = Open();
        string? said = SpokenAfter(() => Press(commands, Keys.Escape));
        Assert.Equal(Lexicon.Get("settings.band_layer.restored_nothing"), said);
    }
}
