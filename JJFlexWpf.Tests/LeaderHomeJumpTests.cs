using System.Windows.Forms;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1429 step 7 (design 6; Q5, ruled by Noel 2026-12-16 17:32): the JJ key,
/// then the Home key, goes Home, as F2 does, and refuses out loud where F2
/// does not reach: from another program, from another of our windows, and in
/// Logging mode. Driven through the real <see cref="KeyCommands.DoCommand(Keys, bool)"/>
/// and the real leader switch.
/// </summary>
/// <remarks>
/// <b>Windowless, proved:</b> an MTA thread
/// (<see cref="NoiseReductionPerChannelTests.AssertWindowless"/>), a
/// <see cref="KeyCommands"/> built with the default table and no main window,
/// and "Go to Home" stood in for by a counter on the context. "Another of our
/// windows" is a plain object named by <see cref="KeyCommands.LayerWindowProbe"/>,
/// the same seam the layer tests use. <see cref="QuietRun"/> diverts every
/// earcon and utterance. <b>What this cannot see:</b> where focus lands, and
/// what the screen reader says when it gets there; that is a press at the bench.
/// </remarks>
public sealed class LeaderHomeJumpTests : IDisposable
{
    private readonly VerbosityLevel _verbosityBefore;
    private int _wentHome;
    private int _uiMode;

    public LeaderHomeJumpTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityBefore = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
    }

    public void Dispose() => ScreenReaderOutput.CurrentVerbosity = _verbosityBefore;

    private KeyCommands NewCommands(object? window = null)
    {
        var context = new KeyCommandContext
        {
            DisplayFreq = () => _wentHome++,
            GetActiveUIMode = () => _uiMode,
        };
        var commands = new KeyCommands(context, setDefault: true);
        commands.LayerWindowProbe = () => window;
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

    private static void PressJjHome(KeyCommands commands)
    {
        Assert.True(commands.DoCommand(Keys.J | Keys.Control, fromDialog: false));
        Assert.True(commands.DoCommand(Keys.Home, fromDialog: false));
    }

    [Fact]
    public void The_jj_key_then_home_goes_home()
    {
        var commands = NewCommands();
        PressJjHome(commands);
        Assert.Equal(1, _wentHome);
        Assert.Null(commands.LiveValueLayer);
    }

    [Fact]
    public void From_the_system_wide_key_with_our_window_focused_it_goes_home()
    {
        var commands = NewCommands();
        commands.RunSystemWideLeaderKey(Keys.Home, fromOutside: false);
        Assert.Equal(1, _wentHome);
    }

    [Fact]
    public void From_another_program_it_refuses_and_says_it_needs_the_window()
    {
        var commands = NewCommands();
        string? said = SpokenAfter(() => commands.RunSystemWideLeaderKey(Keys.Home, fromOutside: true));
        Assert.Equal(0, _wentHome);
        Assert.Equal(Lexicon.Get("leader.home.needs_window"), said);

        // The refusal is the press's alone: the next press from our window goes.
        commands.RunSystemWideLeaderKey(Keys.Home, fromOutside: false);
        Assert.Equal(1, _wentHome);
    }

    [Fact]
    public void From_another_of_our_windows_it_refuses_because_home_is_behind_it()
    {
        var commands = NewCommands(window: new object());
        string? said = SpokenAfter(() => PressJjHome(commands));
        Assert.Equal(0, _wentHome);
        Assert.Equal(Lexicon.Get("leader.home.close_window_first"), said);
    }

    [Fact]
    public void In_logging_mode_it_refuses_because_home_is_hidden()
    {
        _uiMode = 2;
        var commands = NewCommands();
        string? said = SpokenAfter(() => PressJjHome(commands));
        Assert.Equal(0, _wentHome);
        Assert.Equal(Lexicon.Get("leader.home.not_in_logging"), said);
    }
}
