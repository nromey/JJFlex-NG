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
/// The transmit rules at the operator's doors (#1310): push to talk and the
/// lock refuse exactly when the TX band lockout's check says no, as they always
/// have, and now speak the REASON's sentence: the approved
/// <c>audio.ptt.blocked_by_license</c> for a frequency, a sentence of its own
/// for a mode. An unkey is never refused.
/// </summary>
/// <remarks>
/// Windowless, proved: an MTA thread and an unconnected <see cref="FlexBase"/>
/// whose writes go nowhere, as <see cref="CallsignDoorsTests"/> does, in the
/// same collection because both set ZeroPowerDoors' process-wide overrides.
/// The reason is stood in for by the radio's own judge delegate
/// (<see cref="FlexBase.OpenParms.JudgeTransmitHere"/>), which is how the doors
/// ask it in the app.
/// </remarks>
[Collection("TuneDoors")]
public sealed class TransmitRulesDoorsTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

    private TransmitVerdict _verdict = TransmitVerdict.Allowed;
    private readonly FlexBase _rig;
    private readonly PttSafetyController _controller;
    private readonly VerbosityLevel _verbosityWas;
    private readonly bool _callsignCheckWas = FlexBase.CallsignCheckOn;
    private readonly Func<PttSafetyController?>? _pttSourceWas = Dialogs.AudioWorkshopDialog.PttControllerSource;

    public TransmitRulesDoorsTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        FlexBase.CallsignCheckOn = false;   // only the transmit rules decide here
        _verbosityWas = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
        ZeroPowerDoors.Forget();
        ZeroPowerDoors.AtZeroOverride = (rig, tune) => false;   // power is fine
        _rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests", JudgeTransmitHere = _ => _verdict });
        _controller = new PttSafetyController(() => _rig, () => true,
            new PttConfig { ChirpEnabled = false, SpeechEnabled = false });
        // The check as MainWindow wires it: the judge's yes or no.
        _controller.CanTransmitHereCheck = () => _verdict.IsAllowed;
    }

    public void Dispose()
    {
        FlexBase.CallsignCheckOn = _callsignCheckWas;
        ZeroPowerDoors.AtZeroOverride = null;
        ZeroPowerDoors.SimpleVoxOverride = null;
        ZeroPowerDoors.BreakInOverride = null;
        ZeroPowerDoors.TransmitRulesOverride = null;
        ZeroPowerDoors.TeardownOverride = null;
        ZeroPowerDoors.NoCallsignOverride = null;
        ZeroPowerDoors.TuneRuleOverride = null;
        Dialogs.AudioWorkshopDialog.PttControllerSource = _pttSourceWas;
        ZeroPowerDoors.Forget();
        if (_controller.IsTransmitting) _controller.EscapeUnlock();
        _controller.Dispose();
        ScreenReaderOutput.CurrentVerbosity = _verbosityWas;
        typeof(FlexBase).GetField("theRadio", Any)!.SetValue(_rig, null);
        try { _rig.Dispose(); } catch { }
    }

    private static List<string> Said(Action press)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        press();
        return ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToList();
    }

    private static string Frequency => Lexicon.Get("audio.ptt.blocked_by_license");
    private static string Mode => Lexicon.Get("audio.ptt.blocked_by_license_mode");

    [Fact]
    public void A_frequency_refusal_at_push_to_talk_keeps_the_approved_sentence_and_keys_nothing()
    {
        _verdict = TransmitVerdict.LockoutFrequency;
        Assert.Equal(new[] { Frequency }, Said(_controller.PttDown));
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
    }

    [Fact]
    public void A_mode_refusal_at_push_to_talk_says_the_mode_and_keys_nothing()
    {
        _verdict = new TransmitVerdict(LockoutReason.Mode);
        Assert.Equal(new[] { Mode }, Said(_controller.PttDown));
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
    }

    [Fact]
    public void The_lock_says_the_reason_too()
    {
        _verdict = new TransmitVerdict(LockoutReason.Mode);
        Assert.Equal(new[] { Mode }, Said(_controller.ToggleLock));
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
    }

    [Fact]
    public void A_no_from_a_check_whose_reason_cannot_be_read_is_the_frequency_refusal_as_before()
    {
        // A yes-or-no check with no radio judge behind it: what every door said until #1310.
        var bare = new PttSafetyController(() => null, () => true, new PttConfig { ChirpEnabled = false, SpeechEnabled = false });
        try
        {
            bare.CanTransmitHereCheck = () => false;
            Assert.Equal(TransmitVerdict.LockoutFrequency, bare.JudgeTransmitHere());
            Assert.Equal(Frequency, bare.TransmitRulesRefusal());
        }
        finally { bare.Dispose(); }
    }

    [Fact]
    public void Allowed_keys_and_no_check_wired_keys()
    {
        _controller.PttDown();
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);
        _controller.PttUp();
        _controller.CanTransmitHereCheck = null;
        _verdict = new TransmitVerdict(LockoutReason.Mode);   // the radio would say no, but nothing asks it
        Assert.Null(_controller.TransmitRulesRefusal());
    }

    [Fact]
    public void An_unkey_a_release_and_Escape_are_never_refused()
    {
        _controller.ToggleLock();
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);
        _verdict = TransmitVerdict.LockoutFrequency;   // the frequency moved out while keyed
        Assert.DoesNotContain(Frequency, Said(_controller.ToggleLock));
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);

        _verdict = TransmitVerdict.Allowed;
        _controller.PttDown();
        _verdict = TransmitVerdict.LockoutFrequency;
        _controller.PttUp();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);

        _verdict = TransmitVerdict.Allowed;
        _controller.ToggleLock();
        _verdict = new TransmitVerdict(LockoutReason.Mode);
        _controller.EscapeUnlock();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
    }

    /// <summary>
    /// #1307: every VOX door (the VOX field, the VOX box, the VOX menu) asks
    /// ZeroPowerDoors.RefuseVoxOn, which now asks the transmit rules after the
    /// callsign, so a door never announces "VOX on" for a setter that refuses.
    /// </summary>
    [Fact]
    public void Turning_VOX_or_break_in_on_is_refused_at_the_door_and_says_it_stays_off()
    {
        ZeroPowerDoors.SimpleVoxOverride = _ => true;
        ZeroPowerDoors.BreakInOverride = _ => false;
        ZeroPowerDoors.TransmitRulesOverride = (_, _) => _verdict;
        _verdict = new TransmitVerdict(LockoutReason.Mode);
        var said = Said(() => Assert.True(ZeroPowerDoors.RefuseVoxOn(_rig, "the VOX field")));
        Assert.Equal(new[] { Lexicon.Get("audio.ptt.vox_stays_off") + " " + Mode }, said);

        ZeroPowerDoors.Forget();
        ZeroPowerDoors.SimpleVoxOverride = _ => false;
        ZeroPowerDoors.BreakInOverride = _ => true;
        _verdict = TransmitVerdict.LockoutFrequency;
        said = Said(() => Assert.True(ZeroPowerDoors.RefuseVoxOn(_rig, "the VOX box")));
        Assert.Equal(new[] { Lexicon.Get("audio.ptt.break_in_stays_off") + " " + Frequency }, said);

        _verdict = TransmitVerdict.Allowed;   // positive control
        Assert.False(ZeroPowerDoors.RefuseVoxOn(_rig, "the VOX menu"));
        ZeroPowerDoors.BreakInOverride = _ => false;   // no transmit slice: the rules are not the reason (#1472)
        _verdict = TransmitVerdict.LockoutFrequency;
        Assert.False(_rig.HasTransmitSlice);
        said = Said(() => Assert.True(ZeroPowerDoors.RefuseVoxOn(_rig, "the VOX menu")));
        Assert.Equal(new[] { Lexicon.Get("settings.txslice.none_set") }, said);
    }

    // ---- repair round 1: a door says only the refusal, and never over a carrier ----

    [Fact]
    public void A_repeat_key_down_while_held_says_nothing_and_keeps_the_hold_when_the_rules_now_refuse()
    {
        _controller.PttDown();
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);
        _verdict = TransmitVerdict.LockoutFrequency;   // the slice moved out of privileges while held
        Assert.Empty(Said(_controller.PttDown));        // a repeat: nothing said over the carrier
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);
        _controller.PttUp();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
        Assert.Equal(new[] { Frequency }, Said(_controller.PttDown));   // positive control: from Idle it refuses
    }

    private static bool TunerStartRefused(MainWindow main) =>
        (bool)typeof(MainWindow).GetMethod("TunerStartRefused", Any)!.Invoke(main, null)!;

    private static MainWindow MainWith(FlexBase rig)
    {
        var main = (MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        main.RigControl = rig;
        return main;
    }

    /// <summary>
    /// Repair round 4 (ruled by Noel 2026-12-07, night question J9: "Have it go
    /// back to tunes treatment"): the antenna tuner's door is never asked the
    /// transmit rules, so with the rules refusing it is admitted and says nothing.
    /// Until then this pinned "asks the lockout alone and says only the refusal",
    /// and changes on purpose. Its own refusals still stop it and are said alone.
    /// </summary>
    [Fact]
    public void The_antenna_tuner_s_door_is_never_asked_the_transmit_rules()
    {
        int rulesAsked = 0;
        ZeroPowerDoors.TransmitRulesOverride = (_, _) => { rulesAsked++; return TransmitVerdict.LockoutFrequency; };
        var main = MainWith(_rig);
        bool refused = true;
        var said = Said(() => refused = TunerStartRefused(main));
        Assert.False(refused);                             // admitted: the press goes on to start the tuner
        Assert.Empty(said);
        Assert.Equal(0, rulesAsked);

        // Positive control: the door still refuses at zero tune power, and says only that.
        ZeroPowerDoors.Forget();
        ZeroPowerDoors.AtZeroOverride = (_, tune) => tune;
        refused = false;
        said = Said(() => refused = TunerStartRefused(main));
        Assert.True(refused);
        Assert.Equal(new[] { RadioPowerFloor.TuneRefusal }, said);
        Assert.DoesNotContain(Lexicon.Get("audio.tune.atu_tuning"), said);
        Assert.Equal(0, rulesAsked);
        Assert.False(_rig.FlexTunerOn);
    }

    // Repair round 2 (the #1307 re-checks' N2 and N5): ZeroPowerDoors.RulesVerdict
    // catches every exception and admits, so an override that throws as a "not
    // reached" sentinel passes whether or not the rules are asked. Every "never
    // asked" and "in this order" claim below counts the asks instead.

    [Fact]
    public void The_antenna_tuner_s_door_refuses_during_an_Audio_Check_teardown_before_anything_else()
    {
        int rulesAsked = 0;
        ZeroPowerDoors.TeardownOverride = _ => true;
        ZeroPowerDoors.TransmitRulesOverride = (_, _) => { rulesAsked++; return TransmitVerdict.LockoutFrequency; };
        var main = MainWith(_rig);
        bool refused = false;
        var said = Said(() => refused = TunerStartRefused(main));
        Assert.True(refused);
        Assert.Equal(new[] { Lexicon.Get("audio.check.teardown_refuses") }, said);
        Assert.Equal(0, rulesAsked);                       // the rules were not asked before the teardown answered
        ZeroPowerDoors.Forget();
        ZeroPowerDoors.TeardownOverride = _ => false;      // positive control: past the teardown it is admitted,
        Assert.False(TunerStartRefused(main));             // and still never asked the rules (repair 4, J9)
        Assert.Equal(0, rulesAsked);
    }

    [Fact]
    public void The_tune_carrier_s_doors_are_still_never_asked_the_rules()
    {
        int rulesAsked = 0;
        ZeroPowerDoors.TransmitRulesOverride = (_, _) => { rulesAsked++; return TransmitVerdict.LockoutFrequency; };
        Assert.False(ZeroPowerDoors.RefuseTunePress(_rig, "the tune carrier"));
        Assert.False(ZeroPowerDoors.RefuseTunePress(_rig, "the tune menu", afterMenu: true));
        Assert.False(ZeroPowerDoors.RefuseTunerStart(_rig, "the antenna tuner"));   // nor the tuner's, since repair 4 (J9)
        // The tune carrier's own door asks Tune's 60 m rule (J1), never the key's rules.
        Assert.False(ZeroPowerDoors.RefuseTuneCarrierPress(_rig, "the tune carrier"));
        Assert.Equal(0, rulesAsked);
        Assert.NotNull(ZeroPowerDoors.TransmitRulesRefusalAt(null, _rig));         // positive control: a door that asks is counted
        Assert.Equal(1, rulesAsked);
    }

    /// <summary>
    /// Junk box batch 34 lane B, repair round 10 (ruled by Noel 2026-12-17, night question
    /// J1): the tune carrier's door asks Tune's one 60 meter rule after the callsign and
    /// tune power, and says its sentence, so a refused press plays no tune tone and waits
    /// for no answer. The antenna tuner's door does not ask it.
    /// </summary>
    [Fact]
    public void The_tune_carrier_s_door_asks_Tune_s_60_meter_rule_last_and_says_it()
    {
        int tuneRuleAsked = 0;
        var outside = new TransmitVerdict(LockoutReason.None, SixtyMeterReason.TuneCarrierOutside);
        ZeroPowerDoors.TuneRuleOverride = _ => { tuneRuleAsked++; return outside; };
        var said = Said(() => Assert.True(ZeroPowerDoors.RefuseTuneCarrierPress(_rig, "the tune carrier")));
        Assert.Equal(new[] { Lexicon.Get("audio.ptt.blocked_sixty_meter_tune_outside") }, said);
        Assert.Equal(1, tuneRuleAsked);

        ZeroPowerDoors.Forget();
        Assert.False(ZeroPowerDoors.RefuseTunerStart(_rig, "the antenna tuner"));   // the tuner: not asked
        Assert.Equal(1, tuneRuleAsked);

        ZeroPowerDoors.Forget();
        ZeroPowerDoors.AtZeroOverride = (_, tune) => tune;                         // tune power at zero answers first
        Assert.True(ZeroPowerDoors.RefuseTuneCarrierPress(_rig, "the tune carrier"));
        Assert.Equal(1, tuneRuleAsked);

        ZeroPowerDoors.Forget();
        ZeroPowerDoors.AtZeroOverride = (_, _) => false;
        ZeroPowerDoors.TuneRuleOverride = _ => TransmitVerdict.Allowed;            // positive control: admitted
        Assert.False(ZeroPowerDoors.RefuseTuneCarrierPress(_rig, "the tune carrier"));
    }

    /// <summary>
    /// The tuner's door asks, in order: an Audio Check teardown, the callsign
    /// (with the callsign check ON), then zero tune power, and never the transmit
    /// rules (repair round 4, J9; until then the lockout came fourth, and this
    /// changes on purpose). Each question is recorded; a refusal at one stops
    /// every later one.
    /// </summary>
    [Fact]
    public void The_antenna_tuner_s_door_asks_teardown_then_callsign_then_tune_power_and_never_the_rules()
    {
        var asked = new List<string>();
        string refuseAt = "";
        FlexBase.CallsignCheckOn = true;   // restored by Dispose
        ZeroPowerDoors.TeardownOverride = _ => { asked.Add("teardown"); return refuseAt == "teardown"; };
        ZeroPowerDoors.NoCallsignOverride = _ => { asked.Add("callsign"); return refuseAt == "callsign"; };
        ZeroPowerDoors.AtZeroOverride = (_, tune) => { asked.Add(tune ? "tune power" : "transmit power"); return refuseAt == "tune power"; };
        ZeroPowerDoors.TransmitRulesOverride = (_, sixty) =>
        {
            asked.Add(sixty ? "lockout and 60 m" : "lockout");
            return TransmitVerdict.LockoutFrequency;   // the rules would refuse, if they were asked
        };
        var all = new[] { "teardown", "callsign", "tune power" };

        Assert.False(ZeroPowerDoors.RefuseTunerStart(_rig, "the antenna tuner"));
        Assert.Equal(all, asked);                          // nothing refuses: every question, in order

        for (int i = 0; i < all.Length; i++)
        {
            ZeroPowerDoors.Forget();
            asked.Clear();
            refuseAt = all[i];
            Assert.True(ZeroPowerDoors.RefuseTunerStart(_rig, "the antenna tuner"));
            Assert.Equal(all.Take(i + 1), asked);          // refused here, and nothing after it is asked
        }
    }

    /// <summary>
    /// Repair round 2 (the #1307 re-checks' blocker): Slice, Antenna, Start tune
    /// asked only RefuseTunePress after the menu, so the tuner door's lockout and
    /// teardown refusals were said at once, as the menu closed, and could be cut.
    /// The menu's handler cannot run windowless, so its statement is pinned by
    /// source and the door is driven with afterMenu: nothing said at once, the
    /// same refusal after the menu's wait. Since repair round 4 (J9) the door asks
    /// no transmit rules; the wait stays for its teardown, callsign and tune
    /// power refusals.
    /// </summary>
    [Fact]
    public void The_menu_s_Start_tune_asks_the_tuner_s_door_after_the_menu_closes()
    {
        string menu = System.Text.RegularExpressions.Regex.Replace(Source("NativeMenuBar.cs"), @"\s+", " ");
        Assert.Contains("if (Rig?.FlexTunerOn == false && Rig?.TuneAskedOrUp == false && "
            + "(Radios.TunePress.For(Rig.HasATU, Rig.FlexTunerType) == Radios.TunePressOutcome.AtuTune "
            + "? ZeroPowerDoors.RefuseTunerStart(Rig, \"the ATU menu\", afterMenu: true) "
            + ": ZeroPowerDoors.RefuseTunePress(Rig, \"the ATU menu\", afterMenu: true))) return; "
            + "_window.StartATUTuneCycle();", menu, StringComparison.Ordinal);

        // Repair round 4 (J9): the door no longer asks the rules; the menu's wait
        // stays for its own refusals (teardown, callsign, tune power), shown here
        // with zero tune power.
        int asked = 0;
        ZeroPowerDoors.TransmitRulesOverride = (_, _) => { asked++; return TransmitVerdict.LockoutFrequency; };
        ZeroPowerDoors.AtZeroOverride = (_, tune) => tune;
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        Assert.True(ZeroPowerDoors.RefuseTunerStart(_rig, "the ATU menu", afterMenu: true));
        Assert.Equal(0, asked);
        Assert.Empty(ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker));   // nothing while the menu closes
        var deadline = DateTime.UtcNow.AddSeconds(5);
        List<string> later;
        do
        {
            System.Threading.Thread.Sleep(50);
            later = ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).ToList();
        } while (later.Count == 0 && DateTime.UtcNow < deadline);
        Assert.Equal(new[] { RadioPowerFloor.TuneRefusal }, later);   // the refusal, after the menu's wait
        Assert.Equal(0, asked);
    }

    [Fact]
    public void A_door_with_no_PTT_controller_asks_the_radio_s_judge_itself()
    {
        var asked = new List<bool>();
        ZeroPowerDoors.TransmitRulesOverride = (_, sixty) => { asked.Add(sixty); return _verdict; };
        _verdict = new TransmitVerdict(LockoutReason.None, SixtyMeterReason.Outside);
        Assert.Equal(_verdict.RefusalSentence(), ZeroPowerDoors.TransmitRulesRefusalAt(null, _rig));
        Assert.Equal(new[] { true }, asked);
        _verdict = TransmitVerdict.Allowed;
        Assert.Null(ZeroPowerDoors.TransmitRulesRefusalAt(null, _rig));
        // With a controller, the controller's own answer.
        _verdict = TransmitVerdict.LockoutFrequency;
        Assert.Equal(Frequency, ZeroPowerDoors.TransmitRulesRefusalAt(_controller, _rig));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_CW_message_the_rules_refuse_says_only_the_refusal_and_nothing_is_sent_shown_or_said_as_sending(bool withController)
    {
        Dialogs.AudioWorkshopDialog.PttControllerSource = () => withController ? _controller : null;
        ZeroPowerDoors.TransmitRulesOverride = (_, _) => _verdict;
        typeof(FlexBase).GetField("_RXMode", Any)!.SetValue(_rig, "CW");
        int sent = 0, shown = 0;
        var context = new KeyCommandContext
        {
            GetRigControl = () => _rig,
            GetCWText = () => new[] { new CWMessageItem(System.Windows.Forms.Keys.F1, "CQ TEST", "CQ") },
            SendCW = _ => { sent++; return true; },
            WriteTextX = (_, _, _, _) => shown++,
        };
        var keys = new KeyCommands(context, false) { CommandId = (CommandValues)KeyCommandConstants.FirstMessageCommandValue };
        var send = typeof(KeyCommands).GetMethod("SendCWMessage", Any)!;

        _verdict = new TransmitVerdict(LockoutReason.None, SixtyMeterReason.Outside);
        var said = Said(() => send.Invoke(keys, null));
        Assert.Equal(new[] { _verdict.RefusalSentence()! }, said);
        Assert.Equal(0, sent);
        Assert.Equal(0, shown);

        ZeroPowerDoors.Forget();
        _verdict = TransmitVerdict.Allowed;                // positive control: the same key sends
        KeyCommands.CwBreakInDropOverride = _ => false;    // break-in on, which the bare rig cannot report (#1364)
        try { said = Said(() => send.Invoke(keys, null)); }
        finally { KeyCommands.CwBreakInDropOverride = null; }
        Assert.Equal(1, sent);
        Assert.Equal(1, shown);
        Assert.Contains(Lexicon.Get("settings.cw.sending", ("label", "CQ")), said);
    }

    [Fact]
    public void Every_voice_send_door_and_recorder_playback_ask_the_same_check()
    {
        string sender = Source("VoiceMessageSender.cs");
        // Repair round 1: through the helper that asks the radio's judge itself when the controller is null.
        Assert.Equal(3, Occurrences(sender, "ZeroPowerDoors.TransmitRulesRefusalAt(ptt, rig) is { } rulesRefusal"));
        Assert.DoesNotContain("ptt?.TransmitRulesRefusal()", sender, StringComparison.Ordinal);
        Assert.DoesNotContain("audio.ptt.blocked_by_license", sender, StringComparison.Ordinal);
        Assert.DoesNotContain("CanTransmitHereCheck", sender, StringComparison.Ordinal);

        string ptt = Source("PttSafetyController.cs");
        Assert.Contains("(CanTransmitHereCheck?.Invoke() ?? true);", ptt, StringComparison.Ordinal);   // recorder playback, unchanged
        Assert.Equal(1, Occurrences(ptt, "if (TransmitRulesRefusal() is { } rulesRefusal)"));   // the lock
        Assert.Equal(1, Occurrences(ptt, "if (State == PttState.Idle && TransmitRulesRefusal() is { } rulesRefusal)"));   // push to talk
        // No door names the frequency sentence's key itself any more (built, so
        // the lexicon's key scan does not read this line as a key).
        Assert.DoesNotContain("\"" + string.Join(".", "audio", "ptt", "blocked_by_license") + "\"", ptt, StringComparison.Ordinal);
    }

    private static string Source(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "JJFlexWpf", file)).Replace("\r\n", "\n");
    }

    private static int Occurrences(string text, string what)
    {
        int n = 0, at = 0;
        while ((at = text.IndexOf(what, at, StringComparison.Ordinal)) >= 0) { n++; at += what.Length; }
        return n;
    }
}
