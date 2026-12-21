using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1429 step 7, the tuning layer (JJ key T; design 9.3, ruled by Noel
/// 2026-12-16 17:32, Q5, and Q16 for Escape): Ctrl and Shift with the arrows
/// tune by the coarse and fine step through the window's own path, C and F
/// pick a step for the plain arrows, S speaks, K rounds to the kilohertz,
/// Ctrl+D switches tuning speech debounce (moved off the top-level D), and
/// Escape puts back the frequency, both steps and the switch. Driven through
/// the real <see cref="KeyCommands.DoCommand(Keys, bool)"/>, the real layer
/// and the real <see cref="FreqOutHandlers"/>.
/// </summary>
/// <remarks>
/// <b>Windowless, proved:</b> an MTA thread
/// (<see cref="NoiseReductionPerChannelTests.AssertWindowless"/>), a
/// <see cref="MainWindow"/> built as an uninitialized object holding only the
/// rig, the audio configuration and the tuning handlers, and an unconnected
/// <see cref="FlexBase"/>. The radio's frequency is a field behind the
/// handlers' read and write hooks. H, the slash key and the Shift+letter
/// slice jumps are never pressed: they open a surface or reach for slices.
/// <see cref="QuietRun"/> diverts every earcon and utterance.
/// <b>What this cannot see:</b> what the screen reader says, the tones, and a
/// real radio's answer; those are the bench's.
/// </remarks>
public sealed class TuningLayerTests : IDisposable
{
    private readonly FlexBase _rig;
    private readonly MainWindow _main;
    private readonly FreqOutHandlers _tuning;
    private readonly AudioOutputConfig _config = new() { TuneDebounceEnabled = false };
    private readonly VerbosityLevel _verbosityBefore;
    private readonly IReadOnlyList<int> _coarseList = Radios.TuningSteps.HzOf(Radios.TuningSteps.Coarse);
    private ulong _hz = 14_225_000;
    private int _boxOpened;
    private bool _boxOpenedOverALayer;
    private KeyCommands? _commands;

    public TuningLayerTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityBefore = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;

        _rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
        _main = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        _main.RigControl = _rig;
        _main.CurrentAudioConfig = _config;
        _tuning = new FreqOutHandlers(_main)
        {
            GetRXFrequency = () => _hz,
            SetRXFrequency = hz => _hz = hz,
        };
        _tuning.ApplyStepSizes(1000, 10, speak: false);
        typeof(MainWindow).GetField("_freqOutHandlers", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(_main, _tuning);
    }

    public void Dispose()
    {
        ScreenReaderOutput.CurrentVerbosity = _verbosityBefore;
        try { _rig.Dispose(); } catch { }
    }

    private KeyCommands Open()
    {
        var context = new KeyCommandContext
        {
            GetRigControl = () => _rig,
            GetPower = () => true,
            GetMainWindow = () => _main,
            // The frequency box (Ctrl+F's registry row, SetFreq). A count and
            // whether a layer was still live when it opened; no box is shown.
            WriteFreq = () =>
            {
                _boxOpened++;
                if (_commands?.LiveValueLayer != null) _boxOpenedOverALayer = true;
            },
        };
        var commands = new KeyCommands(context, setDefault: true);
        _commands = commands;
        commands.LayerWindowProbe = () => null;
        Assert.True(commands.DoCommand(Keys.J | Keys.Control, fromDialog: false));
        Assert.True(commands.DoCommand(Keys.T, fromDialog: false));
        Assert.NotNull(commands.LiveValueLayer);
        Assert.Equal(new[] { "coarse-step", "fine-step", "debounce" },
            commands.LiveValueLayer!.Targets.Select(t => t.Id).ToArray());
        return commands;
    }

    private static string? SpokenAfter(Action press)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        Assert.Equal(marker, ScreenReaderOutput.RecentMessages.FirstOrDefault());
        press();
        string? first = ScreenReaderOutput.RecentMessages.FirstOrDefault();
        return first == marker ? null : first;
    }

    private static void Press(KeyCommands commands, Keys k) => Assert.True(commands.DoCommand(k, fromDialog: false));

    [Fact]
    public void The_jj_key_t_opens_the_tuning_layer_and_d_no_longer_switches_debounce_at_the_top()
    {
        Open();
        var commands = new KeyCommands(new KeyCommandContext { GetMainWindow = () => _main }, setDefault: true);
        Press(commands, Keys.J | Keys.Control);
        Press(commands, Keys.D);
        Assert.False(_config.TuneDebounceEnabled);
        Assert.Null(commands.LiveValueLayer);
    }

    [Fact]
    public void Ctrl_and_shift_with_the_arrows_tune_by_the_coarse_and_the_fine_step()
    {
        var commands = Open();
        Press(commands, Keys.Up | Keys.Control);
        Assert.Equal(14_226_000UL, _hz);
        Press(commands, Keys.Down | Keys.Shift);
        Assert.Equal(14_225_990UL, _hz);
        Press(commands, Keys.Down | Keys.Control);
        Press(commands, Keys.Up | Keys.Shift);
        Assert.Equal(14_225_000UL, _hz);
        Assert.True(commands.LiveValueLayer!.IsLive);
    }

    [Fact]
    public void With_nothing_picked_the_plain_arrows_change_nothing()
    {
        var commands = Open();
        Press(commands, Keys.Up);
        Press(commands, Keys.Home);
        Assert.Equal(14_225_000UL, _hz);
        Assert.Equal(1000, _tuning.CoarseTuneStep);
        Assert.Equal(10, _tuning.FineTuneStep);
    }

    [Fact]
    public void C_picks_the_coarse_step_and_the_plain_arrows_walk_it_along_the_list()
    {
        var commands = Open();
        Press(commands, Keys.C);
        Press(commands, Keys.Up);
        int next = _coarseList.Where(h => h > 1000).Min();
        Assert.Equal(next, _tuning.CoarseTuneStep);
        Assert.Equal(10, _tuning.FineTuneStep);
        Press(commands, Keys.End);
        Assert.Equal(_coarseList.Max(), _tuning.CoarseTuneStep);
        Press(commands, Keys.Home);
        Assert.Equal(_coarseList.Min(), _tuning.CoarseTuneStep);
        Assert.Equal(14_225_000UL, _hz);   // a step size is not a tune
    }

    [Fact]
    public void F_picks_the_fine_step()
    {
        var commands = Open();
        Press(commands, Keys.F);
        Press(commands, Keys.Down);
        Assert.True(_tuning.FineTuneStep < 10);
        Assert.Equal(1000, _tuning.CoarseTuneStep);
    }

    [Fact]
    public void S_speaks_the_frequency_and_both_steps_and_changes_nothing()
    {
        var commands = Open();
        string? said = SpokenAfter(() => Press(commands, Keys.S));
        Assert.NotNull(said);
        Assert.Contains(_tuning.DescribeTuningSteps(), said!);
        Assert.Equal(14_225_000UL, _hz);
    }

    [Fact]
    public void K_rounds_to_the_nearest_kilohertz()
    {
        _hz = 14_225_620;
        var commands = Open();
        Press(commands, Keys.K);
        Assert.Equal(14_226_000UL, _hz);
    }

    [Fact]
    public void Ctrl_d_switches_tuning_speech_debounce_inside_the_layer()
    {
        var commands = Open();
        Press(commands, Keys.D | Keys.Control);
        Assert.True(_config.TuneDebounceEnabled);
        Press(commands, Keys.Return);
        Assert.True(_config.TuneDebounceEnabled);   // Enter keeps it
    }

    /// <remarks>
    /// The frequency's own restore waits for a radio's answer since the steps
    /// 6 to 8 repair round, so it is driven on a vendored radio in
    /// <see cref="LayerEscapeTests"/>; here, with the frequency untouched,
    /// both steps and the switch are put back and that is everything.
    /// </remarks>
    [Fact]
    public void Escape_puts_back_both_steps_and_the_switch_and_says_so()
    {
        var commands = Open();
        Press(commands, Keys.C);
        Press(commands, Keys.Up);
        Press(commands, Keys.F);
        Press(commands, Keys.Down);
        Press(commands, Keys.D | Keys.Control);
        Assert.NotEqual(1000, _tuning.CoarseTuneStep);
        Assert.NotEqual(10, _tuning.FineTuneStep);

        string? said = SpokenAfter(() => Press(commands, Keys.Escape));
        Assert.Null(commands.LiveValueLayer);
        Assert.Equal(14_225_000UL, _hz);
        Assert.Equal(1000, _tuning.CoarseTuneStep);
        Assert.Equal(10, _tuning.FineTuneStep);
        Assert.False(_config.TuneDebounceEnabled);
        Assert.Equal(Lexicon.Get("settings.tuning_layer.restored"), said);
    }

    [Fact]
    public void Escape_with_nothing_changed_says_nothing_changed()
    {
        var commands = Open();
        string? said = SpokenAfter(() => Press(commands, Keys.Escape));
        Assert.Equal(Lexicon.Get("settings.tuning_layer.restored_nothing"), said);
    }

    [Fact]
    public void Enter_keeps_the_tune()
    {
        var commands = Open();
        Press(commands, Keys.Up | Keys.Control);
        Press(commands, Keys.Return);
        Assert.Null(commands.LiveValueLayer);
        Assert.Equal(14_226_000UL, _hz);
    }

    /// <summary>
    /// Noel, 2026-12-20 21:53: "if you hit ctrl+f and you're not in the right
    /// layer ... ctrl+f can go into tuning for sure ... ctrl+f doesn't work the
    /// same way in any other layer", and "it should not complain about step if
    /// we're just asking for a frequency with ctrl+f though". Ctrl+F inside
    /// the tuning layer closes it exactly as Enter does (the tuning kept, no
    /// put-back, Enter's sentence) and then opens the frequency box, never
    /// over a live layer; picked step or not.
    /// </summary>
    [Theory]
    [InlineData(Keys.None)]   // nothing picked: the bench's FAIL 4
    [InlineData(Keys.C)]
    [InlineData(Keys.F)]
    public void Ctrl_f_closes_the_layer_as_enter_does_and_opens_the_frequency_box(Keys pick)
    {
        var commands = Open();
        if (pick != Keys.None) Press(commands, pick);
        Press(commands, Keys.Up | Keys.Control);
        Assert.Equal(14_226_000UL, _hz);

        string? said = SpokenAfter(() => Press(commands, Keys.F | Keys.Control));

        Assert.Null(commands.LiveValueLayer);
        Assert.Equal(1, _boxOpened);
        Assert.False(_boxOpenedOverALayer, "the frequency box opened over a live layer");
        Assert.Equal(14_226_000UL, _hz);   // kept, as Enter keeps it: no put-back
        Assert.Equal(Lexicon.Get("settings.tuning_layer.closed"), said);
        Assert.DoesNotContain(Lexicon.Get("settings.tuning_layer.pick_step"), ScreenReaderOutput.RecentMessages.Take(3));
    }

    [Fact]
    public void Enter_says_what_ctrl_f_says_on_the_way_out()
    {
        // Positive control for the sentence above: Enter's own words.
        var commands = Open();
        Press(commands, Keys.Up | Keys.Control);
        string? said = SpokenAfter(() => Press(commands, Keys.Return));
        Assert.Equal(Lexicon.Get("settings.tuning_layer.closed"), said);
        Assert.Equal(0, _boxOpened);
    }

    /// <summary>
    /// Every other command from outside the layer is still refused, and with
    /// nothing picked it gets the layer's own line, not the step reminder
    /// (Noel, 2026-12-20 21:53). F2 is "Go to Home" and Ctrl+/ the Command
    /// Finder, both registry rows.
    /// </summary>
    [Theory]
    [InlineData(Keys.F2)]
    [InlineData(Keys.Oem2 | Keys.Control)]
    public void Another_command_from_outside_is_refused_with_the_layer_s_line_not_the_step_reminder(Keys k)
    {
        var commands = Open();
        Assert.NotNull(commands.Lookup(k));   // it is a command out there
        string? said = SpokenAfter(() => Press(commands, k));
        Assert.NotNull(commands.LiveValueLayer);
        Assert.True(commands.LiveValueLayer!.IsLive);
        Assert.Equal(0, _boxOpened);
        Assert.Equal(Lexicon.Get("audio.value_layer.unknown_key", ("layer", "Tuning layer")), said);
    }

    [Fact]
    public void A_key_that_means_nothing_outside_still_gets_the_step_reminder()
    {
        // The pick-a-target list stays for a plain unknown key (Z is nothing
        // here and nothing out there).
        var commands = Open();
        Assert.Null(commands.Lookup(Keys.Z));
        string? said = SpokenAfter(() => Press(commands, Keys.Z));
        Assert.True(commands.LiveValueLayer!.IsLive);
        Assert.Equal(Lexicon.Get("settings.tuning_layer.pick_step"), said);
    }

    [Fact]
    public void With_no_radio_the_layer_does_not_open()
    {
        var commands = new KeyCommands(new KeyCommandContext { GetMainWindow = () => _main }, setDefault: true);
        Press(commands, Keys.J | Keys.Control);
        Press(commands, Keys.T);
        Assert.Null(commands.LiveValueLayer);
    }
}
