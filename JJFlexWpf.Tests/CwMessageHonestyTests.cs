using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// A CW message key says "Sending" and shows the text only when the message
/// will really go to the radio's keyer (#1364, steps 1 and 2 of its design
/// note). The rig's answer is no longer thrown away; a tune carrier, another
/// station's carrier and break-in being off are asked before anything is
/// shown or said; and a key handler's exception reaches the trace with its
/// message instead of "no rig setup".
/// </summary>
/// <remarks>
/// Windowless: a bare FlexBase and a PttSafetyController, no window (asserted
/// in the constructor). What it cannot see: the radio's keyer itself, and the
/// break-in drop on the radio's thread (its trace line is read in the source
/// here and in the trace at the bench).
/// </remarks>
public sealed class CwMessageHonestyTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

    private readonly FlexBase _rig;
    private readonly PttSafetyController _controller;
    private readonly VerbosityLevel _verbosityWas;
    private readonly bool _callsignCheckWas = FlexBase.CallsignCheckOn;
    private readonly Func<PttSafetyController?>? _pttSourceWas = Dialogs.AudioWorkshopDialog.PttControllerSource;
    private readonly List<string> _sent = new();
    private readonly List<string> _shown = new();
    private readonly List<string> _traced = new();
    private bool _rigAccepts = true;

    public CwMessageHonestyTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        FlexBase.CallsignCheckOn = false;
        _verbosityWas = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
        ZeroPowerDoors.Forget();
        ZeroPowerDoors.AtZeroOverride = (rig, tune) => false;
        ZeroPowerDoors.TransmitRulesOverride = (_, _) => TransmitVerdict.Allowed;
        _rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
        typeof(FlexBase).GetField("_RXMode", Any)!.SetValue(_rig, "CW");
        _controller = new PttSafetyController(() => _rig, () => true,
            new PttConfig { ChirpEnabled = false, SpeechEnabled = false });
        _controller.AnotherStationTransmitting = _ => false;
        Dialogs.AudioWorkshopDialog.PttControllerSource = () => _controller;
        KeyCommands.CwBreakInDropOverride = _ => false;   // break-in on, unless a test says otherwise
        KeyCommands.CwTransmitSliceIsCwOverride = _ => true;   // the transmit slice is CW, unless a test says otherwise
        TuneDoors.UpOverride = _ => false;
    }

    public void Dispose()
    {
        KeyCommands.CwBreakInDropOverride = null;
        KeyCommands.CwTransmitSliceIsCwOverride = null;
        TuneDoors.UpOverride = null;
        FlexBase.CallsignCheckOn = _callsignCheckWas;
        ZeroPowerDoors.AtZeroOverride = null;
        ZeroPowerDoors.TransmitRulesOverride = null;
        Dialogs.AudioWorkshopDialog.PttControllerSource = _pttSourceWas;
        ZeroPowerDoors.Forget();
        _controller.Dispose();
        ScreenReaderOutput.CurrentVerbosity = _verbosityWas;
        typeof(FlexBase).GetField("theRadio", Any)!.SetValue(_rig, null);
        try { _rig.Dispose(); } catch { }
    }

    private KeyCommands Keys(Func<CWMessageItem[]>? cwText = null) => new(new KeyCommandContext
    {
        GetRigControl = () => _rig,
        GetPower = () => false,   // never asked by the message key or the catch any more
        GetCWText = cwText ?? (() => new[] { new CWMessageItem(System.Windows.Forms.Keys.F1, "CQ TEST", "CQ") }),
        SendCW = m => { _sent.Add(m); return _rigAccepts; },
        WriteTextX = (_, text, _, _) => _shown.Add(text),
        Trace = s => _traced.Add(s),
    }, false) { CommandId = (CommandValues)KeyCommandConstants.FirstMessageCommandValue };

    private static List<string> Said(Action press)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        press();
        return ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToList();
    }

    private static void Press(KeyCommands keys) => typeof(KeyCommands).GetMethod("SendCWMessage", Any)!.Invoke(keys, null);

    private static string Sending => Lexicon.Get("settings.cw.sending", ("label", "CQ"));

    [Fact]
    public void A_message_the_rig_does_not_queue_is_neither_shown_nor_said_as_sending()
    {
        var keys = Keys();
        _rigAccepts = false;
        var said = Said(() => Press(keys));
        Assert.Single(_sent);                      // asked once
        Assert.Empty(_shown);
        Assert.DoesNotContain(Sending, said);
        Assert.Contains(_traced, t => t.Contains("was not queued by the radio", StringComparison.Ordinal));

        _rigAccepts = true;                        // control: the same key, queued
        said = Said(() => Press(keys));
        Assert.Equal(2, _sent.Count);
        Assert.Single(_shown);
        Assert.Contains(Sending, said);
    }

    /// <summary>#942: the last sentence that said the radio's code for a mode.</summary>
    [Fact]
    public void In_a_voice_mode_the_key_names_the_mode_in_words()
    {
        var keys = Keys();
        typeof(FlexBase).GetField("_RXMode", Any)!.SetValue(_rig, "SAM");
        var said = Said(() => Press(keys));
        Assert.Empty(_sent);
        Assert.Equal(new[] { Lexicon.Get("settings.cw.no_recording_for_voice", ("label", "CQ"), ("mode", "Synchronous AM")) }, said);
    }

    [Fact]
    public void With_break_in_off_and_the_radio_not_transmitting_nothing_is_sent_and_it_says_so()
    {
        var keys = Keys();
        KeyCommands.CwBreakInDropOverride = _ => true;
        var said = Said(() => Press(keys));
        Assert.Empty(_sent);
        Assert.Empty(_shown);
        Assert.Equal(new[] { Lexicon.Get("settings.cw.not_sent_break_in_off") }, said);

        KeyCommands.CwBreakInDropOverride = _ => false;   // control
        said = Said(() => Press(keys));
        Assert.Single(_sent);
        Assert.Contains(Sending, said);
    }

    [Fact]
    public void A_drop_whose_cause_is_the_transmit_slice_names_the_transmit_slice_not_break_in()
    {
        // Repair round 1: the break-in the keyer reads is the TRANSMIT slice's.
        // With a CW receive slice and a transmit slice in another mode, or no
        // transmit slice of ours, "break-in is off" named the wrong cause.
        var keys = Keys();
        KeyCommands.CwBreakInDropOverride = _ => true;

        KeyCommands.CwTransmitSliceIsCwOverride = _ => false;
        var said = Said(() => Press(keys));
        Assert.Equal(new[] { Lexicon.Get("settings.cw.not_sent_transmit_slice_not_cw") }, said);

        KeyCommands.CwTransmitSliceIsCwOverride = _ => null;
        said = Said(() => Press(keys));
        Assert.Equal(new[] { Lexicon.Get("settings.cw.not_sent_no_transmit_slice") }, said);

        KeyCommands.CwTransmitSliceIsCwOverride = _ => true;   // control: a CW transmit slice is break-in
        said = Said(() => Press(keys));
        Assert.Equal(new[] { Lexicon.Get("settings.cw.not_sent_break_in_off") }, said);
        Assert.Empty(_sent);
        Assert.Empty(_shown);
    }

    [Fact]
    public void Under_tune_nothing_is_sent_and_the_sentence_is_about_a_message_not_a_recording()
    {
        var keys = Keys();
        TuneDoors.UpOverride = _ => true;
        var said = Said(() => Press(keys));
        Assert.Empty(_sent);
        Assert.Empty(_shown);
        Assert.Equal(new[] { Lexicon.Get("audio.tune.cw_message_wont_go_out") }, said);

        TuneDoors.UpOverride = _ => false;                // control
        Said(() => Press(keys));
        Assert.Single(_sent);
    }

    [Fact]
    public void While_another_station_transmits_on_this_radio_nothing_is_sent()
    {
        var keys = Keys();
        _controller.AnotherStationTransmitting = _ => true;
        var said = Said(() => Press(keys));
        Assert.Empty(_sent);
        Assert.Empty(_shown);
        Assert.Equal(new[] { Lexicon.Get("audio.ptt.another_station_transmitting") }, said);

        _controller.AnotherStationTransmitting = _ => false;   // control
        Said(() => Press(keys));
        Assert.Single(_sent);
    }

    [Fact]
    public void A_key_handler_that_throws_is_traced_with_its_message_whatever_the_power_flag_reads()
    {
        bool armed = false;
        var key = System.Windows.Forms.Keys.F1;
        var items = new[] { new CWMessageItem(key, "CQ TEST", "CQ") };
        var keys = Keys(() => armed ? throw new InvalidOperationException("the CW list was unreadable") : items);
        keys.UpdateCWText();
        armed = true;
        Assert.True(keys.DoCommand(key));
        Assert.Contains(_traced, t => t.Contains("threw InvalidOperationException: the CW list was unreadable", StringComparison.Ordinal));
        Assert.DoesNotContain(_traced, t => t.Contains("no rig setup", StringComparison.Ordinal));
    }

    [Fact]
    public void The_keyer_traces_a_message_it_drops_for_break_in()
    {
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "Radios", "FlexBase.MainThread.cs"));
        int at = src.IndexOf("private void sendCWString(string str)", StringComparison.Ordinal);
        Assert.True(at >= 0);
        string body = src.Substring(at, src.IndexOf("_cwSentThisConnection = true;", at, StringComparison.Ordinal) - at);
        int drop = body.IndexOf("if (CwSendWouldBeDropped)", StringComparison.Ordinal);
        int trace = body.IndexOf("sendCWString: not sent, CW break-in is off", StringComparison.Ordinal);
        Assert.True(drop >= 0 && trace > drop, "the keyer drops a message for break-in without a trace line");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln")))
            dir = dir.Parent;
        Assert.True(dir != null, "JJFlexRadio.sln was not found above " + AppContext.BaseDirectory);
        return dir!.FullName;
    }
}
