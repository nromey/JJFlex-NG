#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using JJTrace;
using Radios.ChainChecks;
using Radios.Fixer;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// #1307, ruled by Noel 2026-12-11 (question J3: "yep so I agree to your
/// recommendations on j3"), repair round 5 of junk box batch 31: the Fix tool's
/// injected and spoken checks offer a yes-or-no when the transmit rules alone
/// would refuse them and the declared load is a dummy load declared at the
/// station; the question names the reason, the load and the power setting; into
/// an antenna or an amplifier they refuse as before; and a Yes reaches exactly
/// one key.
/// </summary>
/// <remarks>
/// Walked on the vendor fake radio, as <see cref="TransmitRulesChokepointTests"/>
/// walks the chokepoints, with the application's judge stood in for by
/// <see cref="FlexBase.OpenParms.JudgeTransmitHere"/>, counting its asks. The
/// callsign check is off unless a test turns it on. The fake radio never reports
/// transmitting, so a stage that keys waits out its confirmation and says so;
/// the key itself is read from the commands the radio was sent.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed partial class FixerTransmitRulesQuestionTests : IDisposable
{
    private const string Run = "TX-RULES-QUESTION";
    private const string Load = "50 ohm dummy load on ANT1";

    private readonly RadioConfigStaticsScope _scope = new(nameof(FixerTransmitRulesQuestionTests));
    private readonly CallsignCheckScope _checkOff = new(on: false);
    private readonly RadioCase _case;
    private readonly FlexBase _rig;
    private readonly List<string> _trace = new();
    private readonly CaptureMeterSetTests.CapturingListener _listener;
    private readonly bool _tracingWas;
    private readonly TraceSwitch _switchWas;

    private TransmitVerdict _verdict = TransmitVerdict.LockoutFrequency;
    private int _asked;
    private bool _stop;
    private bool _counted;

    public FixerTransmitRulesQuestionTests()
    {
        Lexicon.Load(Lexicon.Partitions);
        _case = new RadioCase();
        _rig = _case.F.Rig;
        _rig.Callouts.JudgeTransmitHere = sixty => { Interlocked.Increment(ref _asked); return _verdict; };
        _rig.Callouts.GetOperatorCallsign = () => "";
        SetPower(5);

        _listener = new CaptureMeterSetTests.CapturingListener(_trace);
        _tracingWas = Tracing.On;
        _switchWas = Tracing.TheSwitch;
        Tracing.TheSwitch = new TraceSwitch("rulesQuestion", "rulesQuestion") { Level = TraceLevel.Info };
        Tracing.On = true;
        Trace.Listeners.Add(_listener);
    }

    public void Dispose()
    {
        Trace.Listeners.Remove(_listener);
        Tracing.On = _tracingWas;
        Tracing.TheSwitch = _switchWas;
        _case.Dispose();
        _checkOff.Dispose();
        _scope.Dispose();
    }

    // ---------------------------------------------------------------- helpers

    private void SetPower(int watts) =>
        typeof(FlexBase).GetField("_XmitPower", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_rig, watts);

    private static FixerTransmitGate Gate(FixerLoadKind kind = FixerLoadKind.DummyLoad, bool remote = false,
                                          string what = Load)
    {
        var g = new FixerTransmitGate();
        g.BeginRun(Run);
        g.DeclareLoad(what, kind, remote);
        return g;
    }

    /// <summary>No countdown sound; a stop asked once the countdown ran ends the stage there when wanted.</summary>
    private FixerTransmitAudioBoundary Audio(FixerTransmitGate gate)
    {
        FixerTransmitAudioBoundary b = FixerTransmitAudioBoundary.Create(gate, () => _rig,
            stopRequested: () => _stop, countdown: () => _counted = true,
            countdownKeyUpAtMs: 20, countdownDurationMs: 30, countdownOn: () => true)!;
        Assert.NotNull(b.InjectedTransmit(TransmitStageSet.InjectedTransmit));
        Assert.NotNull(b.SpokenTransmit(TransmitStageSet.SpokenTransmit));
        return b;
    }

    private int Sent(string fragment) =>
        _case.F.Vendor.Transport.Commands.Count(x => x.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    private void RunQueue()
    {
        while (_rig.q.Count > 0)
        {
            var item = _rig.q.Dequeue().Item;
            if (item is FlexBase.FunctionDel a) a();
        }
    }

    private string[] Lines(string fragment)
    {
        lock (_trace) return _trace.Where(l => l.Contains(fragment, StringComparison.Ordinal)).ToArray();
    }

    /// <summary>The spoken-check refusals the rules wrote (each one is also spoken, throttled).</summary>
    private int RulesRefusals(string what) => Lines("Refused by the transmit rules: " + what).Length;

    private string[] AuditLines() => Lines("TRANSMIT RULES, THE OPERATOR'S YES");

    /// <summary>Run the spoken stage on another thread while this one pumps the radio's queue,
    /// as the radio's own loop would, so a key the stage makes is really written.</summary>
    private SpokenTransmitFacts RunSpokenPumping(FixerTransmitAudioBoundary b)
    {
        Func<SpokenTransmitFacts> stage = b.SpokenTransmit(TransmitStageSet.SpokenTransmit)!;
        Task<SpokenTransmitFacts> t = Task.Run(stage);
        var w = Stopwatch.StartNew();
        while (!t.IsCompleted && w.ElapsedMilliseconds < 20000)
        {
            RunQueue();
            Thread.Sleep(5);
        }
        Assert.True(t.IsCompleted, "the spoken stage did not finish");
        RunQueue();
        return t.Result;
    }

    /// <summary>Open the fake radio's PC-audio transmit path, the injected check's path:
    /// PC audio on (the field, so no audio thread is started), the radio's transmit audio
    /// from PC, and the radio connected, so the test tone can be armed (a sample
    /// generator in the transmit stream; it opens no device).</summary>
    private void OpenInjectionPath()
    {
        Field(_rig, "_PCAudio", true);
        _case.F.Vendor.Status("transmit mic_selection=PC");
        Field(_rig, "_IsConnected", true);
    }

    /// <summary>As <see cref="RunSpokenPumping"/>, for the injected check.</summary>
    private InjectedTransmitFacts RunInjectedPumping(FixerTransmitAudioBoundary b)
    {
        Func<InjectedTransmitFacts> stage = b.InjectedTransmit(TransmitStageSet.InjectedTransmit)!;
        Task<InjectedTransmitFacts> t = Task.Run(stage);
        var w = Stopwatch.StartNew();
        while (!t.IsCompleted && w.ElapsedMilliseconds < 20000)
        {
            RunQueue();
            Thread.Sleep(5);
        }
        Assert.True(t.IsCompleted, "the injected stage did not finish");
        RunQueue();
        return t.Result;
    }

    // ------------------------------------------------------- when it is asked

    [Fact]
    public void A_local_dummy_load_with_only_the_rules_refusing_is_offered_the_question()
    {
        string stageId = TransmitStageSet.SpokenTransmit;
        FixerTransmitGate gate = Gate();
        FixerTransmitAudioBoundary b = Audio(gate);

        FixerTransmitAudioBoundary.RulesQuestion q = b.PreflightRulesQuestion(stageId);

        Assert.True(q.Offer);
        Assert.Equal(FixerTransmitAudioBoundary.PreflightStep.Rules, q.StoppedAt);
        Assert.Equal(TransmitVerdict.LockoutFrequency, q.Verdict);
        Assert.Equal(Run, q.RunId);
        Assert.Equal(stageId, q.StageId);
        Assert.Equal(FixerLoadKind.DummyLoad, q.LoadKind);
        Assert.False(q.LoadDeclaredRemotely);
        Assert.Equal(1, _asked);
        // Silent and free of side effects: nothing traced as a refusal, spoken,
        // charged, armed, counted down or sent.
        Assert.Equal(0, RulesRefusals("the spoken transmit check"));
        Assert.Equal(0, gate.TransmitCount);
        Assert.False(_counted);
        Assert.Equal(0, Sent("xmit"));
        Assert.Equal(0, _rig.q.Count);
    }

    [Fact]
    public void The_question_carries_the_real_reason_the_load_and_the_power_setting()
    {
        SetPower(37);
        FixerTransmitAudioBoundary.RulesQuestion q =
            Audio(Gate()).PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);

        Assert.True(q.Offer);
        Assert.Equal(37, q.PowerSettingWatts);
        Assert.Equal(Load, q.LoadDeclaration);
        Assert.Equal(TransmitVerdict.LockoutFrequency.RefusalSentence(), q.Reason);
        Assert.Contains(q.Reason, q.Text, StringComparison.Ordinal);
        Assert.Contains(Load, q.Text, StringComparison.Ordinal);
        Assert.Contains(Lexicon.Get("audio.fixer.rules_question_power", ("setting", "37 watts")), q.Text, StringComparison.Ordinal);
        Assert.Contains("37", q.Text, StringComparison.Ordinal);
        Assert.Equal(Lexicon.Get("audio.fixer.rules_question_title"), q.Title);
        Assert.DoesNotContain("{", q.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_sixty_meter_refusal_puts_its_own_reason_in_the_question()
    {
        _verdict = new TransmitVerdict(LockoutReason.None, SixtyMeterReason.Dial);
        FixerTransmitAudioBoundary.RulesQuestion q =
            Audio(Gate()).PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);

        Assert.True(q.Offer);
        string sixty = Lexicon.Get("audio.ptt.blocked_sixty_meter_dial");
        Assert.Equal(sixty, q.Reason);
        Assert.Contains(sixty, q.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(Lexicon.Get("audio.ptt.blocked_by_license"), q.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Both_rules_refusing_puts_both_reasons_in_the_question()
    {
        _verdict = new TransmitVerdict(LockoutReason.Frequency, SixtyMeterReason.Outside);
        FixerTransmitAudioBoundary.RulesQuestion q =
            Audio(Gate()).PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);

        Assert.True(q.Offer);
        Assert.Contains(Lexicon.Get("audio.ptt.blocked_by_license"), q.Text, StringComparison.Ordinal);
        Assert.Contains(Lexicon.Get("audio.ptt.blocked_sixty_meter_outside"), q.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_local_dummy_load_with_an_unreadable_power_setting_is_asked_and_told_so()
    {
        SetPower(-1);
        FixerTransmitAudioBoundary.RulesQuestion q =
            Audio(Gate()).PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);

        Assert.True(q.Offer);
        Assert.Equal(-1, q.PowerSettingWatts);
        Assert.Contains(Lexicon.Get("audio.fixer.rules_question_power_unread"), q.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("-1", q.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(FixerLoadKind.Antenna)]
    [InlineData(FixerLoadKind.Amplifier)]
    public void An_antenna_or_an_amplifier_is_never_offered_the_question(FixerLoadKind kind)
    {
        // Five watts, so the gate admits the load and the rules are what stop it:
        // the load alone is why there is no question.
        FixerTransmitAudioBoundary.RulesQuestion q =
            Audio(Gate(kind, what: "my antenna")).PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);

        Assert.Equal(FixerTransmitAudioBoundary.PreflightStep.Rules, q.StoppedAt);
        Assert.False(q.Offer);
    }

    [Fact]
    public void A_remotely_declared_dummy_load_at_low_power_is_not_offered_and_is_refused_as_today()
    {
        // The orchestrator's decision (A4): a dummy load declared over a remote
        // session gets no question, at or below the gate's ten-watt ceiling.
        FixerTransmitGate gate = Gate(FixerLoadKind.DummyLoad, remote: true);
        FixerTransmitAudioBoundary b = Audio(gate);

        FixerTransmitAudioBoundary.RulesQuestion q = b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);
        Assert.Equal(FixerTransmitAudioBoundary.PreflightStep.Rules, q.StoppedAt);
        Assert.False(q.Offer);

        b.AdmitNextRunPastRules(q);   // a question not offered admits nothing
        SpokenTransmitFacts f = b.SpokenTransmit(TransmitStageSet.SpokenTransmit)!();
        Assert.Equal(TransmitVerdict.LockoutFrequency.RefusalSentence(), f.Detail);
        Assert.Equal(1, RulesRefusals("the spoken transmit check"));
        Assert.Equal(0, Sent("xmit 1"));
        Assert.Empty(AuditLines());
    }

    [Fact]
    public void With_the_rules_off_there_is_no_question()
    {
        _verdict = TransmitVerdict.Allowed;
        FixerTransmitAudioBoundary.RulesQuestion q =
            Audio(Gate()).PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);

        Assert.Equal(FixerTransmitAudioBoundary.PreflightStep.Clear, q.StoppedAt);
        Assert.False(q.Offer);
    }

    [Fact]
    public void A_missing_callsign_is_met_first_and_the_rules_are_not_asked()
    {
        using var on = new CallsignCheckScope(on: true);
        FixerTransmitAudioBoundary.RulesQuestion q =
            Audio(Gate()).PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);

        Assert.Equal(FixerTransmitAudioBoundary.PreflightStep.Callsign, q.StoppedAt);
        Assert.False(q.Offer);
        Assert.Equal(0, _asked);
    }

    [Fact]
    public void A_gate_refusal_is_met_before_the_rules_and_offers_nothing()
    {
        var gate = new FixerTransmitGate();
        gate.BeginRun(Run);   // no load declared: the gate refuses
        FixerTransmitAudioBoundary.RulesQuestion q =
            Audio(gate).PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);

        Assert.Equal(FixerTransmitAudioBoundary.PreflightStep.Gate, q.StoppedAt);
        Assert.False(q.Offer);
        Assert.Equal(0, _asked);
    }

    [Fact]
    public void A_stage_the_boundary_does_not_run_is_never_asked_about()
    {
        FixerTransmitAudioBoundary.RulesQuestion q = Audio(Gate()).PreflightRulesQuestion(TransmitStageSet.TransmitterCheck);
        Assert.False(q.Offer);
        Assert.Equal(0, _asked);
    }

    // ------------------------------------------------------------- the answers

    private string Declined(FixerTransmitAudioBoundary.RulesQuestion q) =>
        q.Reason + " " + Lexicon.Get("audio.fixer.rules_question_declined");

    [Fact]
    public void On_No_the_check_is_refused_with_the_questions_reason_and_says_so_once()
    {
        FixerTransmitGate gate = Gate();
        FixerTransmitAudioBoundary b = Audio(gate);
        FixerTransmitAudioBoundary.RulesQuestion q = b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);
        Assert.True(q.Offer);
        Assert.Equal(1, _asked);

        b.DeclineNextRunPastRules(q);
        SpokenTransmitFacts f = b.SpokenTransmit(TransmitStageSet.SpokenTransmit)!();

        // Refused, with the question's reason and that the operator answered No.
        Assert.Equal(Declined(q), f.Detail);
        Assert.False(f.Keyed);
        // Said once and traced once, in the stage's own refusal words.
        Assert.Equal(1, RulesRefusals("the spoken transmit check"));
        Assert.Single(Lines("Refused by the transmit rules: the spoken transmit check (lockout Frequency, 60 m None)"));
        // Never judged again, nothing charged, armed, counted down or sent.
        Assert.Equal(1, _asked);
        Assert.Equal(0, gate.TransmitCount);
        Assert.False(_counted);
        Assert.Equal(0, Sent("xmit"));
        Assert.Empty(AuditLines());
    }

    [Fact]
    public void A_declined_question_refuses_the_check_even_when_the_verdict_changed_while_it_was_open()
    {
        // Codex's sequence (repair 5's blocker): the question offered on a refusal,
        // then the radio moved inside the rules while it was open (a front-panel or
        // second-client retune), then No. Repair 5 ran the stage, whose fresh ask
        // found the radio allowed, and it keyed once.
        FixerTransmitGate gate = Gate();
        FixerTransmitAudioBoundary b = Audio(gate);
        FixerTransmitAudioBoundary.RulesQuestion q = b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);
        Assert.True(q.Offer);

        _verdict = TransmitVerdict.Allowed;
        b.DeclineNextRunPastRules(q);
        SpokenTransmitFacts f = RunSpokenPumping(b);

        Assert.Equal(0, Sent("xmit 1"));
        Assert.False(_counted, "a declined question reached the countdown: " + f.Detail);
        Assert.Equal(0, gate.TransmitCount);
        Assert.Equal(1, _asked);   // the preflight's ask only
        Assert.Equal(Declined(q), f.Detail);
        Assert.Equal(1, RulesRefusals("the spoken transmit check"));
        Assert.Empty(AuditLines());
    }

    [Fact]
    public void A_declined_question_refuses_the_injected_check_too_when_the_verdict_changed()
    {
        OpenInjectionPath();
        FixerTransmitAudioBoundary b = Audio(Gate());
        FixerTransmitAudioBoundary.RulesQuestion q = b.PreflightRulesQuestion(TransmitStageSet.InjectedTransmit);
        Assert.True(q.Offer, "positive control: the injection path is open on the fake radio");

        _verdict = TransmitVerdict.Allowed;
        b.DeclineNextRunPastRules(q);
        InjectedTransmitFacts f = RunInjectedPumping(b);

        Assert.Equal(0, Sent("xmit 1"));
        Assert.False(_counted);
        Assert.Equal(1, _asked);
        Assert.Equal(Declined(q), f.Detail);
        Assert.Equal(1, RulesRefusals("the injected transmit check"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_stage_never_offered_the_question_keeps_its_normal_path(bool rulesRefuse)
    {
        if (!rulesRefuse) _verdict = TransmitVerdict.Allowed;
        // Into an antenna (five watts, so the gate admits it) when the rules refuse;
        // into the dummy load when they do not. Either way nothing is offered and
        // nothing is handed back, as the dialog does then.
        FixerTransmitAudioBoundary b = Audio(rulesRefuse
            ? Gate(FixerLoadKind.Antenna, what: "my antenna")
            : Gate());
        Assert.False(b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit).Offer);

        SpokenTransmitFacts f = RunSpokenPumping(b);

        Assert.DoesNotContain(Lexicon.Get("audio.fixer.rules_question_declined"), f.Detail, StringComparison.Ordinal);
        Assert.Empty(AuditLines());
        if (rulesRefuse)
        {
            Assert.Equal(2, _asked);   // the preflight, and the stage's own ask, which refuses
            Assert.Equal(TransmitVerdict.LockoutFrequency.RefusalSentence(), f.Detail);
            Assert.Equal(1, RulesRefusals("the spoken transmit check"));
            Assert.Equal(0, Sent("xmit 1"));
        }
        else
        {
            Assert.Equal(4, _asked);   // the preflight, then the stage, the raise and the key, as always
            Assert.Equal(0, RulesRefusals("the spoken transmit check"));
            Assert.True(_counted);
            Assert.Equal(1, Sent("xmit 1"));
        }
    }

    [Fact]
    public void Run_this_test_again_after_a_No_asks_again_and_nothing_is_remembered()
    {
        FixerTransmitGate gate = Gate();
        FixerTransmitAudioBoundary b = Audio(gate);
        FixerTransmitAudioBoundary.RulesQuestion first = b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);
        b.DeclineNextRunPastRules(first);
        Assert.Equal(Declined(first), b.SpokenTransmit(TransmitStageSet.SpokenTransmit)!().Detail);

        // Run this test again: the dialog clears the gate's once-per-stage flag and
        // goes back through RunStage, which asks afresh.
        gate.AllowReRun(TransmitStageSet.SpokenTransmit);
        FixerTransmitAudioBoundary.RulesQuestion again = b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);
        Assert.True(again.Offer);
        Assert.Equal(2, _asked);   // judged afresh, not carried from the first

        b.AdmitNextRunPastRules(again);
        RunSpokenPumping(b);
        Assert.Equal(1, Sent("xmit 1"));
        Assert.Single(AuditLines());
    }

    [Fact]
    public void An_untaken_No_is_withdrawn_and_the_next_run_is_asked_as_usual()
    {
        FixerTransmitAudioBoundary b = Audio(Gate());
        b.DeclineNextRunPastRules(b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit));
        b.AdmitNextRunPastRules(null);   // the dialog's withdrawal after every run

        SpokenTransmitFacts f = b.SpokenTransmit(TransmitStageSet.SpokenTransmit)!();
        Assert.Equal(TransmitVerdict.LockoutFrequency.RefusalSentence(), f.Detail);
        Assert.Single(Lines("an untaken No for " + TransmitStageSet.SpokenTransmit + " was withdrawn"));
        Assert.Equal(2, _asked);
    }

    [Fact]
    public void A_No_is_never_void_and_refuses_whichever_audio_check_takes_it()
    {
        var injectedNo = new FixerTransmitAudioBoundary.RulesQuestion(
            offer: true, Run, TransmitStageSet.InjectedTransmit, FixerTransmitAudioBoundary.PreflightStep.Rules,
            TransmitVerdict.LockoutFrequency, FixerLoadKind.DummyLoad, loadDeclaredRemotely: false, Load, 5);
        FixerTransmitAudioBoundary b = Audio(Gate());
        b.DeclineNextRunPastRules(injectedNo);
        _verdict = TransmitVerdict.Allowed;

        SpokenTransmitFacts f = b.SpokenTransmit(TransmitStageSet.SpokenTransmit)!();

        Assert.Equal(Declined(injectedNo), f.Detail);
        Assert.Single(Lines("the operator's No was given for " + TransmitStageSet.InjectedTransmit));
        Assert.Equal(0, _asked);
        Assert.False(_counted);
        Assert.Equal(0, Sent("xmit 1"));
    }

    [Fact]
    public void On_Yes_the_one_key_is_made_the_rules_are_asked_three_times_silently_and_one_audit_line_says_so()
    {
        FixerTransmitGate gate = Gate();
        FixerTransmitAudioBoundary b = Audio(gate);
        FixerTransmitAudioBoundary.RulesQuestion q = b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);
        Assert.True(q.Offer);
        int preflightAsks = _asked;
        Assert.Equal(1, preflightAsks);

        b.AdmitNextRunPastRules(q);
        SpokenTransmitFacts f = RunSpokenPumping(b);

        // A9: from the stage onward the judge is consulted three times, at the
        // check, at the raise and at EnqueueKeyOn, and refuses at none.
        Assert.Equal(3, _asked - preflightAsks);
        Assert.Equal(0, RulesRefusals("the spoken transmit check"));
        Assert.Equal(0, RulesRefusals("transmit"));
        Assert.Equal(0, Lines("Refused by the transmit rules").Length);
        Assert.True(_counted, "the stage never reached its countdown: " + f.Detail);
        Assert.Equal(1, Sent("xmit 1"));
        Assert.Null(FlexBase.KeyAdmittedPastTransmitRules);

        string[] audit = AuditLines();
        Assert.Single(audit);
        Assert.Contains("the spoken transmit check", audit[0], StringComparison.Ordinal);
        Assert.Contains(Load, audit[0], StringComparison.Ordinal);
        Assert.Contains("transmit power setting 5 W", audit[0], StringComparison.Ordinal);
        Assert.Contains("at the key the rules would have refused it", audit[0], StringComparison.Ordinal);
        Assert.Contains("asked 3 times", audit[0], StringComparison.Ordinal);
        Assert.Contains("the key was", audit[0], StringComparison.Ordinal);
        // The verdict at the key matches the question's, so it is not repeated.
        Assert.DoesNotContain("at the question they", audit[0], StringComparison.Ordinal);
    }

    [Fact]
    public void The_audit_line_carries_the_questions_verdict_beside_the_keys_when_they_differ()
    {
        FixerTransmitAudioBoundary b = Audio(Gate());
        FixerTransmitAudioBoundary.RulesQuestion q = b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);
        b.AdmitNextRunPastRules(q);
        _verdict = new TransmitVerdict(LockoutReason.None, SixtyMeterReason.ChannelMode);   // the dial moved, say

        RunSpokenPumping(b);

        string[] audit = AuditLines();
        Assert.Single(audit);
        Assert.Contains("60 m ChannelMode", audit[0], StringComparison.Ordinal);
        Assert.Contains("at the question they would have refused it (lockout Frequency", audit[0], StringComparison.Ordinal);
        Assert.Equal(1, Sent("xmit 1"));
    }

    [Fact]
    public void The_audit_line_names_the_power_setting_read_at_the_question_and_the_one_read_at_the_key()
    {
        // Codex's note 1: the setting changed between the question and the key.
        SetPower(5);
        FixerTransmitAudioBoundary b = Audio(Gate());
        FixerTransmitAudioBoundary.RulesQuestion q = b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit);
        Assert.Equal(5, q.PowerSettingWatts);
        b.AdmitNextRunPastRules(q);
        SetPower(37);

        RunSpokenPumping(b);

        string[] audit = AuditLines();
        Assert.Single(audit);
        Assert.Contains("transmit power setting 5 W at the question and 37 W at the key", audit[0], StringComparison.Ordinal);
        Assert.Equal(1, Sent("xmit 1"));
    }

    [Fact]
    public void On_Yes_the_injected_check_keys_once_through_its_own_raise()
    {
        // Opus's note 1: the injected check's own Yes leg, driven to its key on the
        // fake radio with the PC-audio path open.
        OpenInjectionPath();
        FixerTransmitAudioBoundary b = Audio(Gate());
        FixerTransmitAudioBoundary.RulesQuestion q = b.PreflightRulesQuestion(TransmitStageSet.InjectedTransmit);
        Assert.True(q.Offer, "positive control: the injection path is open on the fake radio");
        int preflightAsks = _asked;

        b.AdmitNextRunPastRules(q);
        InjectedTransmitFacts f = RunInjectedPumping(b);

        Assert.Equal(3, _asked - preflightAsks);
        Assert.Equal(0, Lines("Refused by the transmit rules").Length);
        Assert.True(_counted, "the injected stage never reached its countdown: " + f.Detail);
        Assert.Equal(1, Sent("xmit 1"));
        string[] audit = AuditLines();
        Assert.Single(audit);
        Assert.Contains("the injected transmit check", audit[0], StringComparison.Ordinal);
        Assert.Contains("at the key the rules would have refused it", audit[0], StringComparison.Ordinal);
        Assert.Contains("asked 3 times", audit[0], StringComparison.Ordinal);
    }

    // ----------------------------------------------------- the one-shot (A1)

    [Fact]
    public void A_Yes_stopped_in_the_countdown_is_spent_and_the_next_run_is_refused()
    {
        FixerTransmitGate gate = Gate();
        FixerTransmitAudioBoundary b = Audio(gate);
        b.AdmitNextRunPastRules(b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit));

        _stop = true;   // a stop asked during the countdown
        SpokenTransmitFacts first = b.SpokenTransmit(TransmitStageSet.SpokenTransmit)!();
        Assert.Equal(FixerTransmitAudioBoundary.StoppedDuringCountdownText, first.Detail);
        Assert.True(_counted);
        string[] audit = AuditLines();
        Assert.Single(audit);
        Assert.Contains("ended before its key", audit[0], StringComparison.Ordinal);
        // Codex's note 3: the only verdict read under this Yes was the stage's, so
        // the line says so, and never calls it the verdict at the key; nor does it
        // claim a power setting read at a key that never happened.
        Assert.Contains("; at the stage the rules would have refused it (lockout Frequency, 60 m None)",
                        audit[0], StringComparison.Ordinal);
        Assert.DoesNotContain("at the key", audit[0], StringComparison.Ordinal);
        Assert.Contains("transmit power setting 5 W at the question;", audit[0], StringComparison.Ordinal);

        _stop = false;
        _counted = false;
        SpokenTransmitFacts second = b.SpokenTransmit(TransmitStageSet.SpokenTransmit)!();
        Assert.Equal(TransmitVerdict.LockoutFrequency.RefusalSentence(), second.Detail);
        Assert.Equal(1, RulesRefusals("the spoken transmit check"));
        Assert.False(_counted);
        Assert.Equal(0, Sent("xmit 1"));
        Assert.Single(AuditLines());
    }

    [Fact]
    public void A_Yes_spent_on_a_run_refused_before_its_key_is_not_carried_to_the_next()
    {
        FixerTransmitAudioBoundary b = Audio(Gate());
        b.AdmitNextRunPastRules(b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit));

        using (new CallsignCheckScope(on: true))   // the run is refused first, for the callsign
        {
            SpokenTransmitFacts first = b.SpokenTransmit(TransmitStageSet.SpokenTransmit)!();
            Assert.Equal(FlexBase.NoCallsignRefusal, first.Detail);
        }
        string[] audit = AuditLines();
        Assert.Single(audit);
        Assert.Contains("ended before its key", audit[0], StringComparison.Ordinal);

        SpokenTransmitFacts second = b.SpokenTransmit(TransmitStageSet.SpokenTransmit)!();
        Assert.Equal(TransmitVerdict.LockoutFrequency.RefusalSentence(), second.Detail);
        Assert.Equal(1, RulesRefusals("the spoken transmit check"));
        Assert.Equal(0, Sent("xmit 1"));
    }

    [Fact]
    public void A_Yes_given_for_the_injected_check_does_not_admit_the_spoken_one()
    {
        // The injected check's path is shut on the fake radio, so its question is
        // built here as the preflight would build it for that stage.
        FixerTransmitGate gate = Gate();
        FixerTransmitAudioBoundary b = Audio(gate);
        var injectedYes = new FixerTransmitAudioBoundary.RulesQuestion(
            offer: true, Run, TransmitStageSet.InjectedTransmit, FixerTransmitAudioBoundary.PreflightStep.Rules,
            TransmitVerdict.LockoutFrequency, FixerLoadKind.DummyLoad, loadDeclaredRemotely: false, Load, 5);
        b.AdmitNextRunPastRules(injectedYes);

        SpokenTransmitFacts f = b.SpokenTransmit(TransmitStageSet.SpokenTransmit)!();

        Assert.Equal(TransmitVerdict.LockoutFrequency.RefusalSentence(), f.Detail);
        Assert.Equal(1, RulesRefusals("the spoken transmit check"));
        Assert.Single(Lines("the operator's Yes is void for the spoken transmit check, because it was given for another check"));
        Assert.Equal(0, Sent("xmit 1"));
        Assert.Empty(AuditLines());
    }

    [Fact]
    public void A_Yes_then_the_load_declared_again_as_an_antenna_is_void_and_no_question_is_offered()
    {
        FixerTransmitGate gate = Gate();
        FixerTransmitAudioBoundary b = Audio(gate);
        b.AdmitNextRunPastRules(b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit));

        gate.DeclareLoad("my antenna", FixerLoadKind.Antenna);   // five watts: the gate admits it
        Assert.False(b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit).Offer);
        SpokenTransmitFacts f = b.SpokenTransmit(TransmitStageSet.SpokenTransmit)!();

        Assert.Equal(TransmitVerdict.LockoutFrequency.RefusalSentence(), f.Detail);
        Assert.Equal(1, RulesRefusals("the spoken transmit check"));
        Assert.Single(Lines("the operator's Yes is void for the spoken transmit check, because the load was declared again"));
        Assert.Equal(0, Sent("xmit 1"));
        Assert.Empty(AuditLines());
    }

    [Fact]
    public void A_Yes_from_another_run_is_void()
    {
        FixerTransmitGate gate = Gate();
        FixerTransmitAudioBoundary b = Audio(gate);
        b.AdmitNextRunPastRules(b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit));
        gate.BeginRun("TX-ANOTHER-RUN");
        gate.DeclareLoad(Load, FixerLoadKind.DummyLoad);

        SpokenTransmitFacts f = b.SpokenTransmit(TransmitStageSet.SpokenTransmit)!();

        Assert.Equal(TransmitVerdict.LockoutFrequency.RefusalSentence(), f.Detail);
        Assert.Single(Lines("because it was given in another run"));
        Assert.Equal(0, Sent("xmit 1"));
    }

    [Fact]
    public void Withdrawing_a_Yes_leaves_the_next_run_asked_as_usual()
    {
        FixerTransmitAudioBoundary b = Audio(Gate());
        b.AdmitNextRunPastRules(b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit));
        b.AdmitNextRunPastRules(null);

        SpokenTransmitFacts f = b.SpokenTransmit(TransmitStageSet.SpokenTransmit)!();
        Assert.Equal(TransmitVerdict.LockoutFrequency.RefusalSentence(), f.Detail);
        Assert.Equal(0, Sent("xmit 1"));
    }

    // ------------------------------------------- the raise and the key (A2)

    [Fact]
    public void The_raise_carries_the_Yes_to_its_one_key_and_asks_silently_twice()
    {
        var yes = new TransmitRulesAdmission("a test key");
        using (TransmitKillSwitch.Arm(_rig, "the spoken transmit check"))
        {
            Assert.True(TransmitKillSwitch.RaiseCarrier(_rig, TransmitKillSwitch.Carrier.Mox, null, yes));
            Assert.Null(TransmitKillSwitch.LastRaiseRefusal);
            Assert.Null(FlexBase.KeyAdmittedPastTransmitRules);
            RunQueue();
            Assert.Equal(1, Sent("xmit 1"));
            TransmitKillSwitch.DropCarrier(_rig, TransmitKillSwitch.Carrier.Mox);
            RunQueue();
        }
        Assert.Equal(2, yes.Asks);
        Assert.Equal(TransmitVerdict.LockoutFrequency, yes.AtTheRaise);
        Assert.Equal(TransmitVerdict.LockoutFrequency, yes.AtTheKey);
        Assert.Equal(0, Lines("Refused by the transmit rules").Length);
    }

    [Fact]
    public void A_key_on_the_same_thread_right_after_the_admitted_one_is_still_asked_and_refused()
    {
        var yes = new TransmitRulesAdmission("a test key");
        using (TransmitKillSwitch.Arm(_rig, "the spoken transmit check"))
        {
            Assert.True(TransmitKillSwitch.RaiseCarrier(_rig, TransmitKillSwitch.Carrier.Mox, null, yes));
            RunQueue();
            TransmitKillSwitch.DropCarrier(_rig, TransmitKillSwitch.Carrier.Mox);
            RunQueue();
        }
        Assert.Equal(1, Sent("xmit 1"));
        int before = _asked;

        _rig.Transmit = true;   // the same thread, right after
        RunQueue();

        Assert.Equal(before + 1, _asked);
        Assert.Equal(1, RulesRefusals("transmit"));
        Assert.Equal(1, Sent("xmit 1"));
        Assert.Equal(2, yes.Asks);
    }

    [Fact]
    public void A_key_on_another_thread_during_the_admitted_one_is_still_asked_and_refused()
    {
        var yes = new TransmitRulesAdmission("a test key");
        bool otherRan = false;
        bool otherSawTheMarker = true;
        _rig.Callouts.JudgeTransmitHere = sixty =>
        {
            Interlocked.Increment(ref _asked);
            // The admitted key's own ask at EnqueueKeyOn: while the marker is set on
            // THIS thread, a key on another thread asks the rules for itself.
            if (FlexBase.KeyAdmittedPastTransmitRules != null && !otherRan)
            {
                otherRan = true;
                var other = new Thread(() =>
                {
                    otherSawTheMarker = FlexBase.KeyAdmittedPastTransmitRules != null;
                    _rig.Transmit = true;
                });
                other.Start();
                Assert.True(other.Join(5000), "the other thread's key did not finish");
            }
            return _verdict;
        };

        using (TransmitKillSwitch.Arm(_rig, "the spoken transmit check"))
        {
            Assert.True(TransmitKillSwitch.RaiseCarrier(_rig, TransmitKillSwitch.Carrier.Mox, null, yes));
            RunQueue();
            TransmitKillSwitch.DropCarrier(_rig, TransmitKillSwitch.Carrier.Mox);
            RunQueue();
        }

        Assert.True(otherRan, "the admitted key never reached EnqueueKeyOn with its marker set");
        Assert.False(otherSawTheMarker);
        Assert.Equal(1, RulesRefusals("transmit"));   // the other thread's key, refused
        Assert.Equal(1, Sent("xmit 1"));               // only the admitted one went out
        Assert.Equal(2, yes.Asks);
    }

    [Fact]
    public void Without_a_Yes_the_raise_refuses_as_before()
    {
        using (TransmitKillSwitch.Arm(_rig, "the spoken transmit check"))
        {
            Assert.False(TransmitKillSwitch.RaiseCarrier(_rig, TransmitKillSwitch.Carrier.Mox, null, null!));
            Assert.Equal(TransmitVerdict.LockoutFrequency.RefusalSentence(), TransmitKillSwitch.LastRaiseRefusal);
        }
        RunQueue();
        Assert.Equal(0, Sent("xmit 1"));
    }
}
