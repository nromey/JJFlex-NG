using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

// LEXICON_SCANNER_EXEMPT: the pins below quote source lines, escaped quotes and
// all, so the scanner would read each as a call with a mangled key.

/// <summary>
/// #1455 repair round 2 (Codex's unasked check B1): another station's Tune on
/// this radio is not shown or stopped as ours. The radio's tune flag is
/// radio-wide, so their Tune raises it here too; the reads that say "our
/// tune" now leave it out, Check Your Audio's Escape never says "Tune off" for
/// it, and a Tune press over it is refused with the another-station sentence
/// until Noel rules on J4.
/// </summary>
/// <remarks>
/// Windowless, proved: an MTA thread, an unconnected <see cref="FlexBase"/>
/// whose writes go to a command queue that is not running, a vendor
/// <see cref="Radio"/> object with its tune flag and interlock set as another
/// station's Tune leaves them, and the main window and the Check Your Audio
/// window built as uninitialized objects. That the radio sends these reports
/// in this order was measured on the 8600 (M3); the press over a real one is a
/// bench step.
/// </remarks>
[Collection("TuneDoors")]
public sealed class AnotherStationsTuneDoorsTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
    private const uint Theirs = 0x7679C3EB;

    private readonly FlexBase _rig = new(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
    private readonly VerbosityLevel _verbosityWas;
    private readonly object _radio;
    private long _now = 1_000_000;

    public AnotherStationsTuneDoorsTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityWas = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
        ZeroPowerDoors.Forget();
        ZeroPowerDoors.AtZeroOverride = (_, _) => false;
        ZeroPowerDoors.NoCallsignOverride = _ => false;
        ZeroPowerDoors.Clock = () => _now;
        MainWindow.TuneKeyClock = () => _now;
        var field = typeof(FlexBase).GetField("theRadio", Any)!;
        _radio = Activator.CreateInstance(field.FieldType, Any, null, new object[] { false }, null)!;
        field.SetValue(_rig, _radio);
    }

    public void Dispose()
    {
        ZeroPowerDoors.AtZeroOverride = null;
        ZeroPowerDoors.NoCallsignOverride = null;
        ZeroPowerDoors.CheckHoldsTransmitterOverride = null;
        ZeroPowerDoors.Clock = () => Environment.TickCount64;
        ZeroPowerDoors.Forget();
        MainWindow.TuneKeyClock = () => Environment.TickCount64;
        CheckYourAudioDialog.TuneOffSource = null;
        CheckYourAudioDialog.ToggleTuneSource = null;
        ScreenReaderOutput.CurrentVerbosity = _verbosityWas;
        typeof(FlexBase).GetField("theRadio", Any)!.SetValue(_rig, null);
        try { _rig.Dispose(); } catch { }
    }

    private static string Refusal => Lexicon.Get("audio.ptt.another_station_transmitting");
    private static string TuneOff => Lexicon.Get("audio.tune.tune_off");

    /// <summary>Another station's Tune, as FlexLib leaves it: the tune flag up, the interlock TRANSMITTING naming them, and the rise held as not ours.</summary>
    private void TheirTuneUp()
    {
        _radio.GetType().GetField("_txTune", Any)!.SetValue(_radio, true);
        _radio.GetType().GetField("_txClientHandle", Any)!.SetValue(_radio, Theirs);
        _radio.GetType().GetField("_interlockState", Any)!.SetValue(_radio, InterlockState.Transmitting);
        typeof(FlexBase).GetField("_unaskedTuneRise", Any)!.SetValue(_rig, 1);
        Assert.True(_rig.TxTune, "control: the radio-wide tune flag is up");
        Assert.True(_rig.TuneUpIsAnotherStations, "control: held as another station's");
    }

    /// <summary>Our own tune flag up, with no held rise: the control.</summary>
    private void OurTuneUp()
    {
        _radio.GetType().GetField("_txTune", Any)!.SetValue(_radio, true);
        Assert.False(_rig.TuneUpIsAnotherStations);
    }

    private bool Asked() => (bool)typeof(FlexBase).GetField("_tuneRequested", Any)!.GetValue(_rig)!;
    private bool OnQueued() => (bool)typeof(FlexBase).GetField("_tuneOnQueued", Any)!.GetValue(_rig)!;

    private MainWindow Window()
    {
        var main = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        typeof(MainWindow).GetField("_radioPowerOn", Any)!.SetValue(main, true);
        typeof(MainWindow).GetProperty("RigControl", Any)!.SetValue(main, _rig);
        return main;
    }

    private CheckYourAudioDialog CheckWindow(MainWindow main)
    {
        var dialog = (CheckYourAudioDialog)RuntimeHelpers.GetUninitializedObject(typeof(CheckYourAudioDialog));
        typeof(CheckYourAudioDialog).GetField("_rig", Any)!.SetValue(dialog, _rig);
        CheckYourAudioDialog.TuneOffSource = () => main.TurnTuneCarrierOff();
        CheckYourAudioDialog.ToggleTuneSource = () => main.ToggleTuneCarrier();
        return dialog;
    }

    /// <summary>Everything spoken during the press, oldest first.</summary>
    private static List<string> Said(Action press)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        press();
        return ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToList();
    }

    // ---- the reads ----

    [Fact]
    public void Their_tune_is_not_our_tune_to_show()
    {
        TheirTuneUp();
        Assert.False(_rig.TuneAskedOrUp);                     // the menu's check, the press's Stop
        Assert.Equal(false, _rig.TuneAskedOrUpWithoutWaiting); // the Tune carrier button
    }

    [Fact]
    public void Our_own_tune_is_still_ours_to_show()
    {
        OurTuneUp();
        Assert.True(_rig.TuneAskedOrUp);
        Assert.Equal(true, _rig.TuneAskedOrUpWithoutWaiting);
    }

    // ---- the own-stop routes ----

    [Fact]
    public void Turning_our_tune_off_finds_nothing_of_ours_over_their_tune_and_says_nothing()
    {
        TheirTuneUp();
        var main = Window();
        bool off = true;
        var said = Said(() => off = main.TurnTuneCarrierOff());
        Assert.False(off);
        Assert.DoesNotContain(TuneOff, said);
        Assert.False(Asked());
        Assert.False(OnQueued());
    }

    [Fact]
    public void Check_your_audios_escape_never_says_tune_off_for_their_tune()
    {
        TheirTuneUp();
        var dialog = CheckWindow(Window());
        bool ours = true;
        var said = Said(() => ours = dialog.EscapeOurTune());
        Assert.False(ours);                                   // not our tune: the window's own transmit answer follows
        Assert.DoesNotContain(TuneOff, said);
        Assert.False(dialog.OurTuneHolds());
    }

    /// <summary>The control: Escape over our own tune still turns it off, through the same route.</summary>
    [Fact]
    public void Check_your_audios_escape_still_turns_our_own_tune_off()
    {
        OurTuneUp();
        typeof(FlexBase).GetField("_tuneRequested", Any)!.SetValue(_rig, true);   // as our own Tune leaves it
        var dialog = CheckWindow(Window());
        Assert.True(dialog.OurTuneHolds(), "control: our tune holds the radio");
        // The feedback reaches parts an uninitialized window lacks, after the write.
        Record.Exception(() => dialog.EscapeOurTune());
        Assert.False(Asked());                                // the OFF was asked: its setter clears the request
    }

    // ---- Escape and a stranded key of ours (the sound window's finding, 2026-12-17) ----

    /// <summary>Tune writes asked of the rig: its write generation, moved by every tune write (an unconnected rig's command queue drops the item itself).</summary>
    private long Queued() => (long)typeof(FlexBase).GetField("_tuneWriteGen", Any)!.GetValue(_rig)!;

    /// <summary>
    /// A stranded key of ours (#1452), as recognition leaves it: the tone
    /// down, our tune still asked, its ON written, and the key recorded. Built
    /// by reflection here; Radios.Tests.StrandedTuneKeyTests makes real ones
    /// from the radio's status lines and shows that the OFF this queues is
    /// written as exactly one forced `transmit tune 0` and no `xmit 0`.
    /// </summary>
    private void OurKeyStranded()
    {
        var keyType = typeof(FlexBase).GetNestedType("StrandedTuneKey", Any)!;
        object key = Activator.CreateInstance(keyType, Any, null, new object?[] { 1L, TuneReading.Unknown, _radio, 1L, 1L, null, false }, null)!;
        typeof(FlexBase).GetField("_strandedTune", Any)!.SetValue(_rig, key);
        typeof(FlexBase).GetField("_tuneRequested", Any)!.SetValue(_rig, true);
        typeof(FlexBase).GetField("_ownTuneRequested", Any)!.SetValue(_rig, true);
        Assert.True(_rig.TuneKeyStranded, "control: stranded");
        Assert.False(_rig.TxTune, "control: the tone is down");
    }

    /// <summary>The sound window found on main that Escape here did not end a stranded key: the read said no tune of ours. Escape now asks our tune off.</summary>
    [Fact]
    public void Check_your_audios_escape_ends_a_stranded_key_of_ours_with_our_tune_off()
    {
        OurKeyStranded();
        var dialog = CheckWindow(Window());
        Assert.True(dialog.OurTuneHolds());
        long before = Queued();
        // The feedback reaches parts an uninitialized window lacks, after the write is asked.
        Record.Exception(() => dialog.EscapeOurTune());
        Assert.Equal(before + 1, Queued());                   // one tune write asked
        Assert.False(Asked());                                // and it is the OFF: its setter clears the request
        Assert.False(OnQueued());
    }

    [Fact]
    public void Check_your_audios_escape_over_their_tune_queues_nothing()
    {
        TheirTuneUp();
        var dialog = CheckWindow(Window());
        long before = Queued();
        dialog.EscapeOurTune();
        Assert.Equal(before, Queued());
    }

    // ---- the press over their tune (J4, open: a refusal until Noel rules) ----

    [Fact]
    public void A_tune_press_over_their_tune_is_refused_with_the_another_station_sentence_and_sends_nothing()
    {
        TheirTuneUp();
        var main = Window();
        var said = Said(main.ToggleTuneCarrier);
        Assert.Equal(new[] { Refusal }, said);
        Assert.False(Asked());                                // no tune asked
        Assert.False(OnQueued());                             // nothing queued
        Assert.Equal(0L, (long)typeof(MainWindow).GetField("_lastTuneToggleTicks", Any)!.GetValue(main)!);
    }

    [Fact]
    public void A_held_press_over_their_tune_answers_once()
    {
        TheirTuneUp();
        var main = Window();
        var said = Said(() =>
        {
            main.ToggleTuneCarrier();
            _now += 40;
            main.ToggleTuneCarrier();
        });
        Assert.Equal(new[] { Refusal }, said);
    }

    [Fact]
    public void The_door_refuses_nothing_when_no_other_station_holds_the_tune()
    {
        OurTuneUp();
        Assert.False(ZeroPowerDoors.RefuseTuneOverAnotherStationsTune(_rig, "a test"));
        _radio.GetType().GetField("_txTune", Any)!.SetValue(_radio, false);
        Assert.False(ZeroPowerDoors.RefuseTuneOverAnotherStationsTune(_rig, "a test"));
    }

    /// <summary>Check Your Audio's tune key over their tune reaches the same refusal, through Home's toggle.</summary>
    [Fact]
    public void Check_your_audios_tune_key_over_their_tune_is_the_same_refusal()
    {
        TheirTuneUp();
        var main = Window();
        CheckWindow(main);
        var said = Said(() => CheckYourAudioDialog.ToggleTuneSource!());
        Assert.Equal(new[] { Refusal }, said);
        Assert.False(Asked());
    }

    /// <summary>The one place the J4 decision lives, asked by both doors: Home's toggle, which every key and button reaches, and the menu item.</summary>
    [Fact]
    public void Both_doors_ask_the_one_j4_method()
    {
        string main = Source("JJFlexWpf", "MainWindow.xaml.cs");
        string menu = System.Text.RegularExpressions.Regex.Replace(Source("JJFlexWpf", "NativeMenuBar.cs"), @"\s+", " ");
        Assert.Contains("if (ZeroPowerDoors.RefuseTuneOverAnotherStationsTune(RigControl, \"the tune carrier\"))", main);
        Assert.Contains("ZeroPowerDoors.RefuseTuneOverAnotherStationsTune(Rig, \"the tune menu\", afterMenu: true)", menu);
        int calls = 0;
        foreach (string file in Directory.GetFiles(Path.Combine(Root(), "JJFlexWpf"), "*.cs", SearchOption.AllDirectories))
        {
            string src = File.ReadAllText(file);
            for (int i = src.IndexOf("RefuseTuneOverAnotherStationsTune(", StringComparison.Ordinal); i >= 0;
                 i = src.IndexOf("RefuseTuneOverAnotherStationsTune(", i + 1, StringComparison.Ordinal)) calls++;
        }
        Assert.Equal(3, calls);                               // the definition and its two doors
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }

    /// <summary>
    /// #1452 repair round 3 (Codex's unasked recheck, noted): the J4 door
    /// keeps no static stand-in. One stood unused, static and never reset by
    /// <see cref="ZeroPowerDoors.Forget"/>, so the first test to set it would
    /// have leaked its answer into every later one. These tests build the
    /// held state itself instead.
    /// </summary>
    [Fact]
    public void The_another_station_door_keeps_no_static_stand_in()
    {
        Assert.Null(typeof(ZeroPowerDoors).GetProperty("AnotherStationsTuneOverride", Any));
        Assert.DoesNotContain("AnotherStationsTuneOverride", Source("JJFlexWpf", "ZeroPowerDoors.cs"));
    }

    // ---- the merge of #1452 into Sprint 49: the check's door before J4 ----

    private static string NotDuringCheck => Lexicon.Get("audio.tune.not_during_check");

    /// <summary>
    /// The merge of #1452 into Sprint 49 (the order ruled in the register's
    /// merge notes of 2026-12-18 01:36 and 03:00): an Audio Check holding the
    /// transmitter is said FIRST of every Tune refusal (#1444, repair round
    /// seven), ahead of another station's tune (J4). Both hold here, so the
    /// order decides the sentence; nothing is asked or queued.
    /// </summary>
    [Fact]
    public void A_tune_press_while_a_check_holds_the_transmitter_says_the_checks_refusal_even_over_their_tune()
    {
        TheirTuneUp();
        ZeroPowerDoors.CheckHoldsTransmitterOverride = rig => ReferenceEquals(rig, _rig);
        var main = Window();
        var said = Said(main.ToggleTuneCarrier);
        Assert.Equal(new[] { NotDuringCheck }, said);
        Assert.False(Asked());
        Assert.False(OnQueued());
        Assert.Equal(0L, (long)typeof(MainWindow).GetField("_lastTuneToggleTicks", Any)!.GetValue(main)!);
    }

    /// <summary>The control: with no check holding, the same press over their tune still says J4's refusal.</summary>
    [Fact]
    public void Control_with_no_check_holding_the_press_over_their_tune_says_the_another_station_refusal()
    {
        TheirTuneUp();
        ZeroPowerDoors.CheckHoldsTransmitterOverride = _ => false;
        var main = Window();
        Assert.Equal(new[] { Refusal }, Said(main.ToggleTuneCarrier));
    }

    /// <summary>The menu item asks in the same order: the check's door, then J4, then the power door.</summary>
    [Fact]
    public void The_menu_asks_the_checks_door_before_j4()
    {
        string menu = System.Text.RegularExpressions.Regex.Replace(Source("JJFlexWpf", "NativeMenuBar.cs"), @"\s+", " ");
        int check = menu.IndexOf("ZeroPowerDoors.RefuseCheckHoldsTransmitter(Rig, \"the tune menu\", afterMenu: true)", StringComparison.Ordinal);
        int j4 = menu.IndexOf("ZeroPowerDoors.RefuseTuneOverAnotherStationsTune(Rig, \"the tune menu\", afterMenu: true)", StringComparison.Ordinal);
        Assert.True(check > 0 && j4 > check);
        string main = Source("JJFlexWpf", "MainWindow.xaml.cs");
        int toggle = main.IndexOf("public void ToggleTuneCarrier()", StringComparison.Ordinal);
        int homeCheck = main.IndexOf("ZeroPowerDoors.RefuseCheckHoldsTransmitter(RigControl, \"the tune carrier\")", toggle, StringComparison.Ordinal);
        int homeJ4 = main.IndexOf("ZeroPowerDoors.RefuseTuneOverAnotherStationsTune(RigControl, \"the tune carrier\")", toggle, StringComparison.Ordinal);
        Assert.True(toggle > 0 && homeCheck > toggle && homeJ4 > homeCheck);
    }

    private static string Source(params string[] path) =>
        File.ReadAllText(Path.Combine(Root(), Path.Combine(path))).Replace("\r\n", "\n");
}
