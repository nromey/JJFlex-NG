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
        foreach (string hosts in new[] { "_ask", "_wanted" })   // as if no host had ever had keys
            typeof(SystemWideKeys).GetField(hosts, Any)!.SetValue(null, null);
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

    // ── our default, chosen on purpose, is a choice (#1598) ──

    /// <summary>A panel on its own folder, and what an operator does in it. The conflict report, which asks Windows for real, is never run.</summary>
    private static void InSettings(SystemWideKeysConfig config, Action<SystemWideKeysPanel, string> body) => FrequencyRowRig.OnSta(() =>
    {
        string folder = Path.Combine(Path.GetTempPath(), "jjflex-chosen-key-" + Guid.NewGuid().ToString("N"));
        try { body(new SystemWideKeysPanel(config, folder), folder); }
        finally { try { Directory.Delete(folder, true); } catch { } }
    });

    /// <summary>What a key capture does with the chord he pressed, without the conflict report.</summary>
    private static void Pick(SystemWideKeysPanel panel, SystemWideRole role, Keys chord)
    {
        var draft = typeof(SystemWideKeysPanel).GetField("_draft", Any)!;
        draft.SetValue(panel, ((SystemWideKeySet)draft.GetValue(panel)!).Choose(role, chord));
        typeof(SystemWideKeysPanel).GetMethod("RefreshRoleLabel", Any)!.Invoke(panel, new object[] { role });
    }

    private static void Reset(SystemWideKeysPanel panel) =>
        FrequencyRowRig.Said(() => typeof(SystemWideKeysPanel).GetMethod("ResetToDefaults", Any)!.Invoke(panel, null));

    private static string Row(SystemWideKeysPanel panel, SystemWideRole role) =>
        System.Windows.Automation.AutomationProperties.GetName(
            ((Dictionary<SystemWideRole, System.Windows.Controls.Button>)typeof(SystemWideKeysPanel).GetField("_changeButtons", Any)!.GetValue(panel)!)[role]);

    private static string Label(string key, SystemWideRole role, Keys chord) =>
        Lexicon.Get(key, ("role", SystemWideKeys.RoleName(role)), ("chord", KeyManifest.FormatKey(chord)));

    [Theory]
    [InlineData(SystemWideRole.Leader)]
    [InlineData(SystemWideRole.PushToTalk)]
    [InlineData(SystemWideRole.TransmitLock)]
    public void Our_default_chosen_on_purpose_is_his_at_once_and_at_the_next_start(SystemWideRole role)
    {
        Keys usual = SystemWideKeySet.Defaults.For(role);
        _taken.Add(usual);
        Start(SystemWideKeySet.Defaults);
        Assert.Equal(Keys.None, SystemWideKeys.Current.For(role));        // positive control: it was left
        InSettings(new SystemWideKeysConfig(), (panel, folder) =>
        {
            Assert.Equal(Label("settings.systemwide_keys.role_label_left", role, usual), Row(panel, role));
            Pick(panel, role, usual);
            Assert.Equal(Label("settings.systemwide_keys.role_label", role, usual), Row(panel, role));
            Assert.Equal(Lexicon.Get("settings.systemwide_keys.saved"), panel.CommitOutcome()!.Value.Sentence);
            Assert.Equal(usual, SystemWideKeys.Current.For(role));
            Assert.Null(SystemWideKeys.TakeLeftNotice());

            _asked.Clear();
            Start(SystemWideKeysConfig.Load(folder).ToKeySet());
            Assert.Equal(usual, SystemWideKeys.Current.For(role));
            Assert.DoesNotContain(usual, _asked);
            Assert.Null(SystemWideKeys.TakeLeftNotice());
        });
    }

    /// <summary>Away and Apply, then back to the default he chose, then away and back by Reset to defaults, which is no choice.</summary>
    [Fact]
    public void Away_and_back_within_a_run_is_kept_and_a_reset_is_not_a_choice()
    {
        _taken.Add(Jj);
        Start(SystemWideKeySet.Defaults);
        InSettings(new SystemWideKeysConfig(), (panel, folder) =>
        {
            const Keys away = Keys.K | Keys.Control | Keys.Alt;
            Pick(panel, SystemWideRole.Leader, away);
            panel.CommitOutcome();
            Assert.Equal(away, SystemWideKeys.Current.Leader);
            Pick(panel, SystemWideRole.Leader, Jj);
            panel.CommitOutcome();
            Assert.Equal(Jj, SystemWideKeys.Current.Leader);

            Pick(panel, SystemWideRole.Leader, away);
            panel.CommitOutcome();
            Reset(panel);
            Assert.NotNull(panel.CommitOutcome());                        // a change, though it is what Settings opened with
            Assert.Equal(Keys.None, SystemWideKeys.Current.Leader);
            var saved = SystemWideKeysConfig.Load(folder);
            Assert.Equal((Jj, false), ((Keys)saved.Leader, saved.LeaderChosen));
        });
    }

    /// <summary>
    /// He chose our default, which another program has, and it was his. Reset
    /// is no choice, so the key goes back to that program at once, not at the
    /// next start (#1618). So does one that was switched off at start and is
    /// switched on: nobody had asked about it either.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_default_nobody_asked_about_at_start_is_given_back_at_once(bool byReset)
    {
        _taken.Add(Jj);
        var config = new SystemWideKeysConfig();
        config.FromKeySet(byReset ? SystemWideKeySet.Defaults.Choose(SystemWideRole.Leader, Jj) : SystemWideKeySet.Defaults with { LeaderEnabled = false });
        Start(config.ToKeySet());
        Assert.Equal(Jj, SystemWideKeys.Current.Leader);
        Assert.DoesNotContain(Jj, _asked);
        InSettings(config, (panel, folder) =>
        {
            if (byReset) Reset(panel);
            else ((CheckBox)typeof(SystemWideKeysPanel).GetField("_leaderEnabled", Any)!.GetValue(panel)!).IsChecked = true;
            _asked.Clear();
            Assert.Equal(Lexicon.Get("settings.systemwide_keys.saved_some_left", ("roles", SystemWideKeys.RoleName(SystemWideRole.Leader))),
                panel.CommitOutcome()!.Value.Sentence);
            Assert.Equal(new[] { Jj }, _asked);                            // the other two have been in use since the start
            Assert.Equal((Keys.None, Ptt, Lock), (SystemWideKeys.Current.Leader, SystemWideKeys.Current.PushToTalk, SystemWideKeys.Current.TransmitLock));
            Assert.Equal(Label("settings.systemwide_keys.role_label_left", SystemWideRole.Leader, Jj), Row(panel, SystemWideRole.Leader));
            Assert.Equal((Jj, false), ((Keys)SystemWideKeysConfig.Load(folder).Leader, SystemWideKeysConfig.Load(folder).LeaderChosen));

            // And choosing it again takes it again, unasked.
            _asked.Clear();
            Pick(panel, SystemWideRole.Leader, Jj);
            panel.CommitOutcome();
            Assert.Equal(Jj, SystemWideKeys.Current.Leader);
            Assert.Empty(_asked);
        });
    }

    /// <summary>One no other program has comes back into use, as it always did.</summary>
    [Fact]
    public void A_reset_to_a_default_nobody_has_puts_it_in_use()
    {
        var config = new SystemWideKeysConfig();
        config.FromKeySet(SystemWideKeySet.Defaults.Choose(SystemWideRole.PushToTalk, Keys.K | Keys.Control | Keys.Alt));
        Start(config.ToKeySet());
        InSettings(config, (panel, _) =>
        {
            Reset(panel);
            Assert.Equal(Lexicon.Get("settings.systemwide_keys.saved"), panel.CommitOutcome()!.Value.Sentence);
            Assert.Equal(SystemWideKeySet.Defaults, SystemWideKeys.Current);
        });
    }

    /// <summary>The new key is in use though it could not be saved. Put back to the key Settings opened with, that one is in use again (#1618).</summary>
    [Fact]
    public void A_change_that_could_not_be_saved_can_be_put_back()
    {
        Start(SystemWideKeySet.Defaults);
        InSettings(new SystemWideKeysConfig(), (panel, folder) =>
        {
            const Keys away = Keys.K | Keys.Control | Keys.Alt;
            Assert.False(panel.IsDirty);
            File.WriteAllText(folder, "a file where the folder should be");
            try
            {
                Pick(panel, SystemWideRole.Leader, away);
                Assert.False(panel.CommitOutcome()!.Value.Saved);
                Assert.Equal(away, SystemWideKeys.Current.Leader);
            }
            finally { File.Delete(folder); }
            Reset(panel);
            Assert.True(panel.IsDirty);
            Assert.Equal(Lexicon.Get("settings.systemwide_keys.saved"), panel.CommitOutcome()!.Value.Sentence);
            Assert.Equal(Jj, SystemWideKeys.Current.Leader);
            Assert.False(panel.IsDirty);
            Assert.Null(panel.CommitOutcome());                            // and only once
        });
    }

    // ── the lists of keys say what the keys are (#1618) ──

    private static (string Key, string Default, string Does) Listed(SystemWideRole role)
    {
        var row = KeyInventory.All().Where(e => e.Context == "SystemWide").ToList()[Array.IndexOf(SystemWideKeySet.AllRoles, role)];
        var found = KeyInventory.CommandFinderItems().Where(i => i.Scope == "System-wide").ToList()[Array.IndexOf(SystemWideKeySet.AllRoles, role)];
        Assert.Equal((row.KeyDisplay, $"{row.Description} (on {row.ContextLabel})"), (found.KeyDisplay, found.Description));
        return (row.KeyDisplay, row.DefaultKeyDisplay, row.Description);
    }

    [Theory]
    [InlineData(SystemWideRole.Leader, "The JJ key from any program: ")]
    [InlineData(SystemWideRole.PushToTalk, "Push to talk from any program: ")]
    [InlineData(SystemWideRole.TransmitLock, "Transmit lock from any program: ")]
    public void The_lists_name_the_key_that_works_and_why_none_does(SystemWideRole role, string name)
    {
        const string where = " Change it under Tools, System-wide keys";
        const Keys chosen = Keys.K | Keys.Control | Keys.Alt;
        Keys usual = SystemWideKeySet.Defaults.For(role);
        string shipped = KeyManifest.FormatKey(usual), none = KeyManifest.FormatKey(Keys.None);
        void Is(string key, string ends, string because)
        {
            var (listed, byDefault, does) = Listed(role);
            Assert.True(listed == key, because + ": listed as " + listed);
            Assert.Equal(shipped, byDefault);
            Assert.StartsWith(name, does, StringComparison.Ordinal);
            Assert.EndsWith(ends, does, StringComparison.Ordinal);
            Assert.Equal(key == shipped, does.Contains("This is the default", StringComparison.Ordinal));
        }

        typeof(SystemWideKeys).GetField("_wanted", Any)!.SetValue(null, null);
        Is(shipped, "This is the default; change it under Tools, System-wide keys", "a tool that only reads the lists");
        Start(SystemWideKeySet.Defaults);
        Is(shipped, "This is the default; change it under Tools, System-wide keys", "as shipped");
        SystemWideKeys.ApplyChosen(SystemWideKeySet.Defaults.Choose(role, chosen));
        Is(KeyManifest.FormatKey(chosen), where, "chosen");
        SystemWideKeys.ApplyChosen(SystemWideKeySet.Defaults.Choose(role, Keys.None));
        Is(none, "." + where, "cleared");

        var off = role == SystemWideRole.Leader ? SystemWideKeySet.Defaults with { LeaderEnabled = false } : SystemWideKeySet.Defaults with { TransmitKeysEnabled = false };
        SystemWideKeys.ApplyChosen(off);
        Is(none, Lexicon.Get("settings.systemwide_keys.row_switched_off", ("chord", shipped)) + where, "switched off");

        _taken.Add(usual);
        Start(SystemWideKeySet.Defaults);
        Is(none, Left(usual, role) + " " + Where, "left to another program");
        SystemWideKeys.ApplyChosen(off);
        Is(none, Lexicon.Get("settings.systemwide_keys.row_switched_off", ("chord", shipped)) + where, "left at start, and switched off since");
        SystemWideKeys.ApplyChosen(SystemWideKeySet.Defaults.Choose(role, Keys.None));
        Is(none, "." + where, "left at start, and cleared since");
    }

    /// <summary>The key is left, and something else is saved: neither the sentence nor the row says that it works.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_saved_sentence_names_a_key_that_is_still_left(bool canBeSaved)
    {
        _taken.UnionWith(new[] { Jj, Ptt });
        Start(SystemWideKeySet.Defaults);
        InSettings(new SystemWideKeysConfig(), (panel, folder) =>
        {
            if (!canBeSaved) File.WriteAllText(folder, "a file where the folder should be");
            try
            {
                Pick(panel, SystemWideRole.TransmitLock, Keys.K | Keys.Control | Keys.Alt);
                var outcome = panel.CommitOutcome()!.Value;
                Assert.Equal(canBeSaved, outcome.Saved);
                Assert.Equal(Lexicon.Get(canBeSaved ? "settings.systemwide_keys.saved_some_left" : "settings.systemwide_keys.save_failed_some_left",
                    ("roles", SystemWideKeys.RoleName(SystemWideRole.Leader) + ", " + SystemWideKeys.RoleName(SystemWideRole.PushToTalk))), outcome.Sentence);
                Assert.Equal(Label("settings.systemwide_keys.role_label_left", SystemWideRole.Leader, Jj), Row(panel, SystemWideRole.Leader));

                // One that is switched off is not told of as if it were wanted.
                ((CheckBox)typeof(SystemWideKeysPanel).GetField("_leaderEnabled", Any)!.GetValue(panel)!).IsChecked = false;
                Assert.DoesNotContain(SystemWideKeys.RoleName(SystemWideRole.Leader), panel.CommitOutcome()!.Value.Sentence, StringComparison.Ordinal);
            }
            finally { if (File.Exists(folder)) File.Delete(folder); }
        });
    }

    /// <summary>A file from before this was kept says nothing of a choice, and reads as "never chose".</summary>
    [Fact]
    public void A_settings_file_without_the_mark_reads_as_never_chose() => InSettings(new SystemWideKeysConfig(), (_, folder) =>
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(SystemWideKeysConfig.GetFilePath(folder), $"""
            <?xml version="1.0"?>
            <SystemWideKeysConfig><LeaderEnabled>true</LeaderEnabled><TransmitKeysEnabled>true</TransmitKeysEnabled>
            <Leader>{(int)Jj}</Leader><PushToTalk>{(int)Ptt}</PushToTalk><TransmitLock>{(int)Lock}</TransmitLock></SystemWideKeysConfig>
            """);
        _taken.UnionWith(new[] { Jj, Ptt, Lock });
        Start(SystemWideKeysConfig.Load(folder).ToKeySet());
        Assert.Equal((Keys.None, Keys.None, Keys.None),
            (SystemWideKeys.Current.Leader, SystemWideKeys.Current.PushToTalk, SystemWideKeys.Current.TransmitLock));
    });

    /// <summary>A stored chord that had to be put back to our default was not chosen, whatever the file says.</summary>
    [Fact]
    public void A_repaired_chord_is_nobodys_choice()
    {
        var config = new SystemWideKeysConfig { Leader = (int)Keys.J, LeaderChosen = true, PushToTalk = 0, PushToTalkChosen = true, TransmitLockChosen = true };
        config.Sanitize();
        Assert.Equal((Jj, false, false, true), ((Keys)config.Leader, config.LeaderChosen, config.PushToTalkChosen, config.TransmitLockChosen));
    }

    /// <summary>The capture itself is a key event, which needs a window: held from source to be the choice the tests above make.</summary>
    [Fact]
    public void The_key_he_presses_is_marked_as_chosen()
    {
        string panel = File.ReadAllText(Path.Combine(RepoPaths.RequireRoot(), "JJFlexWpf", "Dialogs", "SystemWideKeysPanel.cs"));
        Assert.Contains("_draft = _draft.Choose(role, chord);", panel, StringComparison.Ordinal);
        Assert.DoesNotContain("_draft.With(", panel, StringComparison.Ordinal);
    }

    // ── the notice outlives the radio (repair 1) ──

    private static readonly ConnectBriefing Briefing = ConnectBriefing.Current;
    private static string JjLeft => Left(Jj, SystemWideRole.Leader) + " " + Where;

    /// <summary>
    /// A radio is chosen at start and Home is ready before it has connected, so
    /// the notice waits for the settle. The radio goes away instead.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_connect_that_fails_before_it_was_said_does_not_lose_it(bool anotherRadioInBetween)
    {
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;   // so that Home's arrival is heard ahead of it
        _taken.Add(Jj);
        Start(SystemWideKeySet.Defaults);
        try
        {
            Briefing.RadioChosen();
            Assert.DoesNotContain(JjLeft, Welcome());
            if (anotherRadioInBetween) Briefing.RadioChosen();
            Briefing.RadioGone();
            Assert.Equal(new[] { Lexicon.Get("connect.home.arrival"), JjLeft }, FrequencyRowRig.Said(Briefing.FlowEndedWithoutRadio));
            // Once: the next connect does not say it again.
            Briefing.RadioChosen();
            Assert.Equal(new[] { "Connected." }, FrequencyRowRig.Said(() => Briefing.Settle("Connected.", null)));
        }
        finally { Quiet(); }
    }

    [Fact]
    public void Another_radio_chosen_first_says_it_when_that_one_connects()
    {
        _taken.Add(Jj);
        Start(SystemWideKeySet.Defaults);
        try
        {
            Briefing.RadioChosen();
            Welcome();
            Briefing.RadioGone();
            Briefing.RadioChosen();
            Assert.Contains(JjLeft, FrequencyRowRig.Said(() => Briefing.Settle("Connected.", null)));
        }
        finally { Quiet(); }
    }

    /// <summary>Two keys left, and the operator changes one, switches it off, or clears it before the sentence comes.</summary>
    [Theory]
    [InlineData("changed")]
    [InlineData("switched off")]
    [InlineData("cleared")]
    public void A_key_changed_meanwhile_is_not_told_of(string how)
    {
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
        _taken.UnionWith(new[] { Jj, Ptt });
        Start(SystemWideKeySet.Defaults);
        var mine = how switch
        {
            "changed" => SystemWideKeySet.Defaults with { Leader = Keys.K | Keys.Control | Keys.Alt },
            "cleared" => SystemWideKeySet.Defaults with { Leader = Keys.None },
            _ => SystemWideKeySet.Defaults with { LeaderEnabled = false },
        };
        try
        {
            Briefing.RadioChosen();
            Welcome();
            SystemWideKeys.ApplyChosen(mine);
            Briefing.RadioGone();
            string pttLeft = Left(Ptt, SystemWideRole.PushToTalk) + " " + Where;
            Assert.Equal(pttLeft, FrequencyRowRig.Said(Briefing.FlowEndedWithoutRadio)[^1]);
            Assert.Equal(new[] { pttLeft }, Briefing.Reference);   // what "At connect" shows

            Start(SystemWideKeySet.Defaults);
            Briefing.RadioChosen();
            Welcome();
            SystemWideKeys.ApplyChosen(SystemWideKeySet.Off);
            Briefing.RadioGone();
            Assert.Equal(new[] { Lexicon.Get("connect.home.arrival") }, FrequencyRowRig.Said(Briefing.FlowEndedWithoutRadio));
        }
        finally { Quiet(); }
    }

    /// <summary>
    /// A cancelled connect's sentence waits for the operator to come back from
    /// another program, and the notice waits behind it. A new connect drops
    /// that sentence, and not the notice.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void It_waits_with_a_cancelled_connects_sentence_and_outlives_it(bool aNewConnect)
    {
        _taken.Add(Jj);
        Start(SystemWideKeySet.Defaults);
        object attempt = new();
        try
        {
            Briefing.BeginAttempt(attempt);
            Briefing.CarryToLanding(attempt, "Cancelled", VerbosityLevel.Critical, Radios.Speech.SpeechSubject.ConnectCancelled);
            Assert.Empty(FrequencyRowRig.Said(() => typeof(MainWindow).GetMethod("NoteSystemWideKeysLeft", Any)!.Invoke(null, null)));
            if (!aNewConnect)
            {
                Briefing.ConnectingWindowGone(attempt);
                Assert.Equal(new[] { "Cancelled", JjLeft }, FrequencyRowRig.Said(() => Briefing.SayCarriedAtLanding("test")));
                return;
            }
            Briefing.DropCarried("test");
            Briefing.RadioChosen();
            Assert.Contains(JjLeft, FrequencyRowRig.Said(() => Briefing.Settle("Connected.", null)));
        }
        finally { Quiet(); }
    }

    /// <summary>Leave the process's briefing as it was found: no flight, nothing waiting.</summary>
    private static void Quiet()
    {
        Briefing.DropCarried("test over");
        Briefing.RadioGone();
        Briefing.FlowEndedWithoutRadio();
        Briefing.RadioGone();
    }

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
