using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using CheckBox = System.Windows.Controls.CheckBox;
using System.Windows.Forms;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;
using Verdict = JJFlexWpf.HotkeyOwnershipProbe.Verdict;

namespace JJFlexWpf.Tests;

/// <summary>
/// At start a system-wide key still at its default, that another program has
/// already reserved with Windows, is left to that program for this run, and
/// the operator is told once (#1578).
/// </summary>
/// <remarks>
/// Windowless. Windows' answers are the test's own: no key is ever reserved or
/// asked about on the computer the tests run on, and no hook is installed.
/// </remarks>
public sealed class SystemWideKeysAtStartTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private const int AlreadyRegistered = 1409;
    private static readonly Keys Jj = SystemWideKeySet.DefaultLeader, Ptt = SystemWideKeySet.DefaultPushToTalk, Lock = SystemWideKeySet.DefaultTransmitLock;

    private readonly SystemWideKeySet _keysWere = SystemWideKeys.Current;
    private readonly VerbosityLevel _verbosityWas = ScreenReaderOutput.CurrentVerbosity;
    private readonly HashSet<Keys> _taken = new();
    private readonly List<Keys> _asked = new();

    public SystemWideKeysAtStartTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Assert.False(SystemWideKeys.Installed, "precondition: no hook is installed in the test process");
        Assert.False(ConnectBriefing.Current.InFlight, "Refusing: a connect flight is open on the process briefing");
        Lexicon.Load(Lexicon.Partitions);
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Critical;   // the notice must pass at every setting
        SpeechStateReset.Now();
    }

    public void Dispose()
    {
        SystemWideKeys.LeaveTakenKeys(SystemWideKeySet.Off, Windows);   // nothing left, nothing to say
        SystemWideKeys.Apply(_keysWere);
        ScreenReaderOutput.CurrentVerbosity = _verbosityWas;
        SpeechStateReset.Now();
    }

    /// <summary>Windows' answer: 1409 for a key another program reserved, and success for every other.</summary>
    private Verdict Windows(Keys chord, out int error)
    {
        _asked.Add(chord);
        error = _taken.Contains(chord) ? AlreadyRegistered : 0;
        return _taken.Contains(chord) ? Verdict.OwnedByAnotherProgram : Verdict.NoRegisterHotKeyOwner;
    }

    private void Start(SystemWideKeySet set) => SystemWideKeys.Apply(SystemWideKeys.LeaveTakenKeys(set, Windows));

    /// <summary>What Home's arrival at the welcome says, the notice behind it included.</summary>
    private static List<string> Welcome()
    {
        var main = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        return FrequencyRowRig.Said(() => typeof(MainWindow).GetMethod("RequestWelcomeArrival", Any)!
            .Invoke(main, new object?[] { Lexicon.Get("connect.home.arrival"), null }));
    }

    private static string Left(Keys chord, SystemWideRole role) => Lexicon.Get("settings.systemwide_keys.left_at_start",
        ("chord", KeyManifest.FormatKey(chord)), ("role", SystemWideKeys.RoleName(role)));

    private static string Where => Lexicon.Get("settings.systemwide_keys.left_at_start_where");

    [Fact]
    public void A_default_key_another_program_has_is_left_to_it_and_said_once()
    {
        _taken.Add(Jj);
        Start(SystemWideKeySet.Defaults);

        Assert.Equal(Keys.None, SystemWideKeys.Current.Leader);
        Assert.Equal(Ptt, SystemWideKeys.Current.PushToTalk);
        Assert.Equal(Lock, SystemWideKeys.Current.TransmitLock);
        Assert.Null(KeyInventory.SystemWideReservation!(Jj));      // and it is not kept from our own commands either
        Assert.NotNull(KeyInventory.SystemWideReservation!(Ptt));
        Assert.Equal(new[] { Jj, Ptt, Lock }, _asked);             // one ask a key

        string sentence = Left(Jj, SystemWideRole.Leader) + " " + Where;
        Assert.Contains("Ctrl+Shift+J", sentence, StringComparison.Ordinal);
        Assert.Equal(sentence, Welcome()[^1]);                     // behind the arrival
        Assert.DoesNotContain(sentence, Welcome());                // and once
    }

    [Fact]
    public void Two_keys_left_are_one_sentence_each_and_the_way_to_change_them_once()
    {
        _taken.UnionWith(new[] { Ptt, Lock });
        Start(SystemWideKeySet.Defaults);
        Assert.Equal((Jj, Keys.None, Keys.None),
            (SystemWideKeys.Current.Leader, SystemWideKeys.Current.PushToTalk, SystemWideKeys.Current.TransmitLock));
        Assert.Equal(Left(Ptt, SystemWideRole.PushToTalk) + " " + Left(Lock, SystemWideRole.TransmitLock) + " " + Where, Welcome()[^1]);
    }

    /// <summary>The check at choosing told them, and it stays theirs, another role's default included.</summary>
    [Fact]
    public void A_key_the_operator_chose_stays_his_though_another_program_has_it()
    {
        const Keys chosen = Keys.K | Keys.Control | Keys.Alt;
        _taken.UnionWith(new[] { chosen, Ptt });
        var set = SystemWideKeySet.Defaults with { Leader = chosen, PushToTalk = Keys.None, TransmitLock = Ptt };
        Start(set);
        Assert.Equal(set, SystemWideKeys.Current);
        Assert.Empty(_asked);
        Assert.Null(SystemWideKeys.TakeLeftNotice());
    }

    /// <summary>
    /// A second copy of this program takes its keys with a keyboard hook, which
    /// Windows does not report, so its answer is the one for an unreserved key.
    /// </summary>
    [Fact]
    public void A_key_no_program_has_reserved_is_ours_and_nothing_is_said()
    {
        Start(SystemWideKeySet.Defaults);
        Assert.Equal(SystemWideKeySet.Defaults, SystemWideKeys.Current);
        Assert.Equal(3, _asked.Count);
        Assert.Null(SystemWideKeys.TakeLeftNotice());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void When_Windows_cannot_say_nothing_changes(bool throws)
    {
        SystemWideKeys.Apply(SystemWideKeys.LeaveTakenKeys(SystemWideKeySet.Defaults, (Keys _, out int error) =>
        {
            error = 5;
            return throws ? throw new InvalidOperationException("test") : Verdict.CouldNotCheck;
        }));
        Assert.Equal(SystemWideKeySet.Defaults, SystemWideKeys.Current);
        Assert.Null(SystemWideKeys.TakeLeftNotice());
    }

    [Fact]
    public void A_key_switched_off_is_not_asked_about()
    {
        _taken.UnionWith(new[] { Jj, Ptt, Lock });
        var set = SystemWideKeySet.Defaults with { LeaderEnabled = false };
        Start(set);
        Assert.Equal(new[] { Ptt, Lock }, _asked);
        Assert.Equal(Jj, SystemWideKeys.Current.Leader);   // kept for the day it is switched on
        Assert.DoesNotContain(Left(Jj, SystemWideRole.Leader), SystemWideKeys.TakeLeftNotice()!, StringComparison.Ordinal);
    }

    /// <summary>
    /// Settings, another key's switch turned off, OK: the file keeps the
    /// default, and the other program keeps its key.
    /// </summary>
    [Fact]
    public void Changing_something_else_in_Settings_does_not_take_the_key_back() => FrequencyRowRig.OnSta(() =>
    {
        _taken.Add(Jj);
        Start(SystemWideKeySet.Defaults);
        string folder = Path.Combine(Path.GetTempPath(), "jjflex-left-key-" + Guid.NewGuid().ToString("N"));
        try
        {
            var panel = new SystemWideKeysPanel(new SystemWideKeysConfig(), folder);
            ((CheckBox)typeof(SystemWideKeysPanel).GetField("_transmitEnabled", Any)!.GetValue(panel)!).IsChecked = false;
            Assert.True(panel.CommitOutcome()!.Value.Saved);
            Assert.False(SystemWideKeys.Current.TransmitKeysEnabled);
            Assert.Equal(Keys.None, SystemWideKeys.Current.Leader);
            Assert.Equal(Jj, SystemWideKeysConfig.Load(folder).ToKeySet().Leader);

            // A key he chooses now is his at once.
            const Keys chosen = Keys.K | Keys.Control | Keys.Alt;
            Assert.Equal(chosen, SystemWideKeys.WithoutKeysLeftAtStart(SystemWideKeySet.Defaults with { Leader = chosen }).Leader);
        }
        finally { try { Directory.Delete(folder, true); } catch { } }
    });

    /// <summary>The window asks Windows before the hook takes a key, with the probe that asks and gives back at once.</summary>
    [Fact]
    public void The_window_installs_the_checked_keys()
    {
        string main = File.ReadAllText(Path.Combine(RepoPaths.RequireRoot(), "JJFlexWpf", "MainWindow.xaml.cs"));
        Assert.Contains("SystemWideKeys.Install(SystemWideKeys.LeaveTakenKeys(systemWide.ToKeySet(), HotkeyOwnershipProbe.Probe), Dispatcher);",
            main, StringComparison.Ordinal);
        Assert.Equal(2, main.Split("SystemWideKeys.Install(").Length);
    }
}
