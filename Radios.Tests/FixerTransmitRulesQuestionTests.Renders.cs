#nullable enable
using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Radios.ChainChecks;
using Radios.Fixer;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// #1376, junk box batch 32: a Run or Run this test again request posted from a
/// page render that has since been replaced, or a second one from a render whose
/// run already started, never runs; and the Yes audit line's power setting is the
/// one read where the line says it was.
/// </summary>
public sealed partial class FixerTransmitRulesQuestionTests
{
    // ------------------------------------------------ the host, for a replay

    /// <summary>
    /// The Fix tool's host, as far as a run request goes, in
    /// <c>FixerDialog</c>'s own order: the render's admission
    /// (<see cref="FixerPageRenders.TakeRun"/>, which clears the gate's charge for
    /// an admitted Run this test again), the transmit rules question when the
    /// boundary offers one, the stage through the real run engine, the withdrawal of
    /// an answer the stage never took, then a fresh render with the result. That
    /// order is pinned in the dialog's source by <c>FixerRunRequestRenderTests</c>
    /// (JJFlexWpf.Tests); the dialog itself is a window, and is never built here.
    /// </summary>
    private sealed class PageHost
    {
        private readonly FixerPageRenders _renders = new();
        private readonly FixerRun _run;
        private readonly FixerTransmitGate _gate;
        private readonly FixerTransmitAudioBoundary _audio;
        private readonly string _stage;
        private readonly Func<bool> _answerYes;

        internal int Runs;
        internal int Questions;
        internal string Page = "";

        internal PageHost(FixerRun run, FixerTransmitGate gate, FixerTransmitAudioBoundary audio, string stage,
                          Func<bool> answerYes)
        {
            _run = run;
            _gate = gate;
            _audio = audio;
            _stage = stage;
            _answerYes = answerYes;
            Render();
        }

        internal void Render()
        {
            long stamp = _renders.Upcoming;
            Page = FixerPage.Render(_run, new FixerPageState
            {
                SelectedStageId = _stage,
                ChargedStages = _gate.ChargedStages,
                RenderStamp = stamp,
            });
            _renders.Showing(stamp);
        }

        internal void Deliver(string raw)
        {
            FixerPageMessage m = FixerPageMessage.Parse(raw);
            Assert.True(m.Usable, raw);
            if (_renders.TakeRun(m, _gate.AllowReRun) != FixerPageRenders.Admission.Admitted) return;

            bool answered = false;
            FixerTransmitAudioBoundary.RulesQuestion q = _audio.PreflightRulesQuestion(m.StageId);
            if (q.Offer)
            {
                Questions++;
                answered = true;
                if (_answerYes()) _audio.AdmitNextRunPastRules(q);
                else _audio.DeclineNextRunPastRules(q);
            }

            Runs++;
            try { _run.RunStage(m.StageId); }
            finally
            {
                if (answered) _audio.AdmitNextRunPastRules(null);
                Render();
            }
        }
    }

    /// <summary>
    /// What the page's script posts for one activation of the stage's run control
    /// in <paramref name="page"/>: the control's own action (Run or Run this test
    /// again), and the body's run and render stamps, as the click handler and
    /// <c>post</c> build it.
    /// </summary>
    private static string PressRunControl(string page, string stage)
    {
        Match button = Regex.Match(page, "<button[^>]*id=\"" + Regex.Escape(FixerPage.RunControlId(stage)) + "\"[^>]*>");
        Assert.True(button.Success, "the page offers no run control for " + stage);
        string action = Regex.Match(button.Value, "data-action=\"([^\"]+)\"").Groups[1].Value;
        Assert.True(action == "run" || action == "rerun", action);
        Assert.Contains("data-arg=\"" + stage + "\"", button.Value, StringComparison.Ordinal);

        Match body = Regex.Match(page, "<body[^>]*>");
        string runId = Regex.Match(body.Value, "data-run=\"([^\"]*)\"").Groups[1].Value;
        Match render = Regex.Match(body.Value, FixerPageRenders.BodyAttribute + "=\"([^\"]*)\"");

        return "{\"kind\":\"run-stage\",\"run\":\"" + runId + "\",\"stage\":\"" + stage + "\""
             + (action == "rerun" ? ",\"again\":true" : "")
             + ",\"" + FixerPageRenders.WireField + "\":\"" + (render.Success ? render.Groups[1].Value : "") + "\"}";
    }

    private FixerRun RunFor(FixerTransmitAudioBoundary b, FixerTransmitGate gate)
    {
        var run = new FixerRun(TransmitStageSet.Build(new TransmitStageSet.Hosts
        {
            RunSpokenTransmit = () => RunSpokenPumping(b),
            RunInjectedTransmit = () => RunInjectedPumping(b),
        }));
        gate.BeginRun(run.RunId);
        gate.DeclareLoad(Load, FixerLoadKind.DummyLoad, declaredRemotely: false);
        return run;
    }

    private string[] RenderRefusals() => Lines("FixerPageRenders: refused");

    // -------------------------------------- Codex's reproduction, and after

    [Theory]
    [InlineData(false, false)]   // the spoken check, Run pressed twice
    [InlineData(false, true)]    // the spoken check, Run this test again pressed twice
    [InlineData(true, false)]    // the injected check, Run
    [InlineData(true, true)]     // the injected check, Run this test again
    public void Two_presses_already_posted_from_one_render_give_one_run_and_no_key_after_a_No(bool injected,
                                                                                              bool again)
    {
        if (injected) OpenInjectionPath();
        string stage = injected ? TransmitStageSet.InjectedTransmit : TransmitStageSet.SpokenTransmit;
        FixerTransmitGate gate = Gate();
        FixerTransmitAudioBoundary b = Audio(gate);
        FixerRun run = RunFor(b, gate);

        // The question is answered No; once `retune` is set, the radio moves inside
        // the rules while it is open (a front-panel or second-client retune).
        bool retune = false;
        var host = new PageHost(run, gate, b, stage, answerYes: () =>
        {
            if (retune) _verdict = TransmitVerdict.Allowed;
            return false;
        });

        if (again)
        {
            // Run this test again is offered on a stage with a result that the gate
            // holds as having keyed: a first run, declined, then the gate's record
            // of a key earlier in the run (one the radio never confirmed, say).
            host.Deliver(PressRunControl(host.Page, stage));
            gate.NoteKeyed(stage);
            gate.NoteUnkeyed();
            host.Render();
        }
        int runs = host.Runs, questions = host.Questions, asked = _asked;
        retune = true;

        // Two activations of the same control on the same render, both posted
        // before the first one's work began: two identical messages.
        string press = PressRunControl(host.Page, stage);
        Assert.Equal(again, press.Contains("\"again\":true", StringComparison.Ordinal));
        string stamp = Regex.Match(press, "\"render\":\"(\\d+)\"").Groups[1].Value;
        host.Deliver(press);
        host.Deliver(press);

        Assert.Equal(runs + 1, host.Runs);
        Assert.Equal(questions + 1, host.Questions);
        Assert.Equal(0, Sent("xmit 1"));
        Assert.False(_counted, "a press reached a countdown after the No");
        Assert.Equal(asked + 1, _asked);   // the first press's preflight; the second was never judged
        Assert.Equal(FixerStageStatus.CouldNotRun, run.ResultFor(stage)!.Status);
        string refused = Assert.Single(RenderRefusals());
        Assert.Contains("for " + stage + " from render " + stamp + " (render " + (long.Parse(stamp) + 1)
                        + " is on screen), because that render has since been replaced; nothing was run",
                        refused, StringComparison.Ordinal);

        // The operator's own press on the page rendered with the result still runs:
        // no question now the rules admit it, and the one key.
        string fresh = PressRunControl(host.Page, stage);
        Assert.Contains("\"render\":\"" + (long.Parse(stamp) + 1) + "\"", fresh, StringComparison.Ordinal);
        host.Deliver(fresh);

        Assert.Equal(runs + 2, host.Runs);
        Assert.Equal(questions + 1, host.Questions);
        Assert.True(_counted);
        Assert.Equal(1, Sent("xmit 1"));
        Assert.Single(RenderRefusals());
    }

    [Fact]
    public void A_press_with_no_render_stamp_runs_nothing_and_is_traced()
    {
        _verdict = TransmitVerdict.Allowed;   // nothing but the stamp stands in its way
        FixerTransmitGate gate = Gate();
        FixerTransmitAudioBoundary b = Audio(gate);
        FixerRun run = RunFor(b, gate);
        var host = new PageHost(run, gate, b, TransmitStageSet.SpokenTransmit, answerYes: () => true);
        string press = PressRunControl(host.Page, TransmitStageSet.SpokenTransmit);

        host.Deliver(press.Replace("\"render\":\"1\"", "\"render\":\"\"", StringComparison.Ordinal));
        host.Deliver(press.Replace(",\"render\":\"1\"", "", StringComparison.Ordinal));

        Assert.Equal(0, host.Runs);
        Assert.Equal(0, _asked);
        Assert.Equal(0, Sent("xmit"));
        Assert.Equal(2, RenderRefusals().Count(l => l.Contains("it carried no render stamp", StringComparison.Ordinal)));

        // Positive control: the same press with its stamp runs and keys.
        host.Deliver(press);
        Assert.Equal(1, host.Runs);
        Assert.Equal(1, Sent("xmit 1"));
    }

    // ------------------------------------- the audit line's power (#1376 notes)

    [Fact]
    public void The_Yes_audit_names_the_power_setting_read_at_the_key_not_one_changed_while_the_radio_confirms()
    {
        // Codex's probe: the setting held at 37 W until the key was written, then
        // changed to 61 W while the stage waited for the radio to confirm. The key
        // was made at 37 W; the line read the setting after that wait.
        FixerTransmitAudioBoundary b = Audio(Gate());
        b.AdmitNextRunPastRules(b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit));
        SetPower(37);

        Task<SpokenTransmitFacts> worker = Task.Run(b.SpokenTransmit(TransmitStageSet.SpokenTransmit)!);
        Assert.True(SpinWait.SpinUntil(() => { RunQueue(); return Sent("xmit 1") == 1 || worker.IsCompleted; }, 10000),
                    "the key was never written");
        Assert.False(worker.IsCompleted, "the stage ended before its wait for the radio to confirm");
        SetPower(61);
        Assert.True(worker.Wait(20000), "the stage did not end");
        RunQueue();

        string audit = Assert.Single(AuditLines());
        Assert.Contains("transmit power setting 5 W at the question and 37 W at the key;", audit, StringComparison.Ordinal);
        Assert.DoesNotContain("61 W", audit, StringComparison.Ordinal);
        Assert.Contains("the radio never reported transmitting", audit, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_raise_refused_before_it_asked_the_rules_claims_no_power_at_the_key(bool injected)
    {
        // Codex's other probe: the callsign check turned on during the countdown, so
        // the raise refused before it asked the rules, and the setting was 37 W by
        // then. Nothing was read at a key or a raise, so the line names neither.
        if (injected) OpenInjectionPath();
        string stage = injected ? TransmitStageSet.InjectedTransmit : TransmitStageSet.SpokenTransmit;
        bool checkWas = FlexBase.CallsignCheckOn;
        try
        {
            FixerTransmitAudioBoundary b = FixerTransmitAudioBoundary.Create(Gate(), () => _rig,
                stopRequested: () => false,
                countdown: () => { FlexBase.CallsignCheckOn = true; SetPower(37); },
                countdownKeyUpAtMs: 20, countdownDurationMs: 30, countdownOn: () => true)!;
            Assert.NotNull(injected ? (object?)b.InjectedTransmit(stage) : b.SpokenTransmit(stage));
            FixerTransmitAudioBoundary.RulesQuestion q = b.PreflightRulesQuestion(stage);
            Assert.True(q.Offer);
            b.AdmitNextRunPastRules(q);

            string detail = injected ? RunInjectedPumping(b).Detail : RunSpokenPumping(b).Detail;

            Assert.Equal(FlexBase.NoCallsignRefusal, detail);
        }
        finally { FlexBase.CallsignCheckOn = checkWas; }

        string audit = Assert.Single(AuditLines());
        Assert.Contains("the raise refused it, so nothing was transmitted", audit, StringComparison.Ordinal);
        Assert.Contains("transmit power setting 5 W at the question; at the stage the rules", audit, StringComparison.Ordinal);
        Assert.DoesNotContain("at the key", audit, StringComparison.Ordinal);
        Assert.DoesNotContain("37 W", audit, StringComparison.Ordinal);
        Assert.Equal(0, Sent("xmit 1"));
    }

    [Fact]
    public void A_raise_refused_after_it_asked_the_rules_names_the_power_read_at_the_raise()
    {
        // The raise asks the rules and reads the setting, then finds no kill route
        // armed (here: the switch cleared during the countdown), and refuses. The
        // line says what the raise read, and says it was read at the raise.
        FixerTransmitAudioBoundary b = FixerTransmitAudioBoundary.Create(Gate(), () => _rig,
            stopRequested: () => false,
            countdown: () => { SetPower(37); TransmitKillSwitch.ResetForTests(); },
            countdownKeyUpAtMs: 20, countdownDurationMs: 30, countdownOn: () => true)!;
        Assert.NotNull(b.SpokenTransmit(TransmitStageSet.SpokenTransmit));
        b.AdmitNextRunPastRules(b.PreflightRulesQuestion(TransmitStageSet.SpokenTransmit));

        RunSpokenPumping(b);

        string audit = Assert.Single(AuditLines());
        Assert.Contains("transmit power setting 5 W at the question and 37 W at the raise; at the raise the rules",
                        audit, StringComparison.Ordinal);
        Assert.Contains("the raise refused it, so nothing was transmitted", audit, StringComparison.Ordinal);
        Assert.DoesNotContain("at the key", audit, StringComparison.Ordinal);
        Assert.Equal(0, Sent("xmit 1"));
    }

    [Fact]
    public void The_admission_keeps_the_setting_read_with_each_verdict()
    {
        var yes = new TransmitRulesAdmission("a test key");
        SetPower(42);
        using (TransmitKillSwitch.Arm(_rig, "the spoken transmit check"))
        {
            Assert.True(TransmitKillSwitch.RaiseCarrier(_rig, TransmitKillSwitch.Carrier.Mox, null, yes));
            SetPower(43);   // after the key was asked, before it was written
            RunQueue();
            TransmitKillSwitch.DropCarrier(_rig, TransmitKillSwitch.Carrier.Mox);
            RunQueue();
        }
        Assert.Equal(1, Sent("xmit 1"));
        Assert.Equal(42, yes.PowerAtTheRaise);
        Assert.Equal(42, yes.PowerAtTheKey);
    }
}
