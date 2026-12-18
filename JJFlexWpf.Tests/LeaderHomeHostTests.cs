using System.Runtime.CompilerServices;
using System.Windows.Forms;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1429, the steps 6 to 8 repair round, repair 5 (the layers check): the JJ
/// key's Home refuses in the WinForms log entry window. Its key table
/// (<c>LogEntry.vb</c>'s <c>myKeyCommands</c>) subclasses
/// <see cref="KeyCommands"/>, built with no defaults and filled with the main
/// table's Log rows, and <see cref="KeyCommands.LayerWindowProbe"/> sees only
/// WPF windows, so before this the form read as Home and the jump went to a
/// Home hidden behind it. The host now answers: a key table other than the
/// main window's own, or another window of ours holding the foreground.
/// </summary>
/// <remarks>
/// <b>Windowless, proved:</b> an MTA thread
/// (<see cref="NoiseReductionPerChannelTests.AssertWindowless"/>), an
/// uninitialized <see cref="MainWindow"/> holding only the main key table, and
/// a C# subclass that builds the log entry form's reduced table the way
/// <c>LogEntry.vb</c> does, without the form. <see cref="QuietRun"/> diverts
/// every earcon and utterance. <b>What this cannot see:</b> the real form's
/// key routing, and the real foreground window (the default probe asks
/// Windows; this test host owns no window, so it answers false here).
/// </remarks>
public sealed class LeaderHomeHostTests : IDisposable
{
    private readonly VerbosityLevel _verbosityBefore;
    private int _wentHome;

    public LeaderHomeHostTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityBefore = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
    }

    public void Dispose() => ScreenReaderOutput.CurrentVerbosity = _verbosityBefore;

    /// <summary>
    /// The log entry form's table, as <c>LogEntry.vb</c> builds it: no
    /// defaults, then a copy of every main-table row that is a Log key or is
    /// used when logging.
    /// </summary>
    private sealed class LogEntryTable : KeyCommands
    {
        public LogEntryTable(KeyCommandContext context, KeyCommands main) : base(context, false)
        {
            foreach (var rows in main.KeyDictionary.Values)
                foreach (var item in rows)
                    if (item.KeyType == KeyTypes.Log || item.UseWhenLogging)
                        AddToKeyDictionary(new KeyTableEntry(item));
        }
    }

    private (MainWindow Main, KeyCommandContext Context, KeyCommands Home) NewHome()
    {
        var main = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        var context = new KeyCommandContext
        {
            DisplayFreq = () => _wentHome++,
            GetMainWindow = () => main,
        };
        var home = new KeyCommands(context, setDefault: true);
        home.LayerWindowProbe = () => null;
        main.KeyCommandsRef = home;
        return (main, context, home);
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
    public void The_jj_key_then_home_refuses_in_the_log_entry_window()
    {
        var (_, context, home) = NewHome();
        var log = new LogEntryTable(context, home);
        log.LayerWindowProbe = () => null;                      // no WPF window holds the keyboard: the form is WinForms
        Assert.NotEmpty(log.KeyDictionary);                     // the reduced table really has rows

        string? said = SpokenAfter(() => PressJjHome(log));
        Assert.Equal(0, _wentHome);
        Assert.Equal(Lexicon.Get("leader.home.close_window_first"), said);
    }

    [Fact]
    public void From_home_s_own_table_it_still_goes_home()
    {
        var (_, _, home) = NewHome();
        PressJjHome(home);
        Assert.Equal(1, _wentHome);
    }

    [Fact]
    public void Another_window_of_ours_in_the_foreground_refuses_from_home_s_own_table_too()
    {
        // A form that forwards its keys to the main table, rather than
        // keeping its own: the host's foreground answer catches it.
        var (_, _, home) = NewHome();
        home.HostedAwayFromHome = () => true;
        string? said = SpokenAfter(() => PressJjHome(home));
        Assert.Equal(0, _wentHome);
        Assert.Equal(Lexicon.Get("leader.home.close_window_first"), said);
    }

    [Fact]
    public void The_log_entry_form_still_builds_its_own_table_from_the_main_one()
    {
        // What the host-context answer rests on: the form's table is a
        // separate instance, never the main window's own.
        string src = TuningDoorTargetTests.Source("LogEntry.vb");
        Assert.Contains("Inherits JJFlexWpf.KeyCommands", src, StringComparison.Ordinal);
        Assert.Contains("MyBase.New(Commands.Context, False)", src, StringComparison.Ordinal);
        string events = TuningDoorTargetTests.Source("ApplicationEvents.vb");
        Assert.Contains("WpfMainWindow.KeyCommandsRef = Commands", events, StringComparison.Ordinal);
    }
}
