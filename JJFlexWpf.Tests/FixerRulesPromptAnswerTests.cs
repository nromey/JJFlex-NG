using System;
using System.IO;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Xunit;

namespace JJFlexWpf.Tests;

// LEXICON_SCANNER_EXEMPT: the pins below quote source lines.

/// <summary>
/// The Fix tool's transmit rules question (#1307, ruled by Noel 2026-12-11,
/// question J3; repair round 5 of junk box batch 31): only a press of its Yes
/// button answers Yes, and the dialog asks it in the one place that keeps a
/// second run out and starts the stage's time limit only after the answer.
/// </summary>
/// <remarks>
/// Windowless: every test runs on an MTA thread (asserted), where WPF refuses to
/// construct any element, and only pure functions and source text are read. The
/// prompt's own layout is for the dialog harness, run through deskrun.
/// </remarks>
public sealed class FixerRulesPromptAnswerTests
{
    public FixerRulesPromptAnswerTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
    }

    [Fact]
    public void No_is_the_zero_value_and_the_default()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.Equal(0, (int)FixerRulesPrompt.Answer.No);
        Assert.Equal(FixerRulesPrompt.Answer.No, default(FixerRulesPrompt.Answer));
    }

    [Theory]
    [InlineData(true, FixerRulesPrompt.Answer.Yes, FixerRulesPrompt.Answer.Yes)]
    [InlineData(true, FixerRulesPrompt.Answer.No, FixerRulesPrompt.Answer.No)]
    [InlineData(false, FixerRulesPrompt.Answer.Yes, FixerRulesPrompt.Answer.No)]
    [InlineData(false, FixerRulesPrompt.Answer.No, FixerRulesPrompt.Answer.No)]
    [InlineData(null, FixerRulesPrompt.Answer.Yes, FixerRulesPrompt.Answer.No)]
    [InlineData(null, FixerRulesPrompt.Answer.No, FixerRulesPrompt.Answer.No)]
    public void Only_an_explicit_Yes_answers_Yes(bool? closedWith, FixerRulesPrompt.Answer pressed,
                                                 FixerRulesPrompt.Answer expected)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.Equal(expected, FixerRulesPrompt.Decide(closedWith, pressed));
    }

    [Fact]
    public void An_answer_outside_the_two_is_No()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.Equal(FixerRulesPrompt.Answer.No, FixerRulesPrompt.Decide(true, (FixerRulesPrompt.Answer)7));
    }

    [Fact]
    public void No_is_the_default_and_the_cancel_button_and_nothing_is_remembered()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string prompt = Src("JJFlexWpf/Dialogs/FixerRulesPrompt.cs");
        Assert.Contains("no.IsDefault = true;", prompt, StringComparison.Ordinal);
        Assert.Contains("no.IsCancel = true;", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("yes.IsDefault", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("CheckBox", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("ConfirmActionDialog", prompt, StringComparison.Ordinal);
        Assert.Contains("private Answer _pressed = Answer.No;", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_question_is_asked_after_the_running_check_and_before_the_stage_time_limit_starts()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string dialog = Src("JJFlexWpf/Dialogs/FixerDialog.cs");
        int start = dialog.IndexOf("private void RunStage(string stageId, bool again)", StringComparison.Ordinal);
        Assert.True(start > 0);
        int running = dialog.IndexOf("if (RunInProgress || _askingRules)", start, StringComparison.Ordinal);
        int ask = dialog.IndexOf("bool admitted = AskTransmitRulesQuestion(stageId);", start, StringComparison.Ordinal);
        int closing = dialog.IndexOf("if (_closing)", start, StringComparison.Ordinal);
        int limit = dialog.IndexOf("_stageCancel = new CancellationTokenSource(StageTimeoutMs);", start, StringComparison.Ordinal);
        Assert.True(running > start && ask > running && closing > ask && limit > closing,
            "RunStage checks for a run in progress, then asks, then checks for closing, then starts the time limit");

        int helper = dialog.IndexOf("private bool AskTransmitRulesQuestion(string stageId)", StringComparison.Ordinal);
        Assert.True(helper > 0);
        string body = dialog.Substring(helper, dialog.IndexOf("\n    }\n", helper, StringComparison.Ordinal) - helper);
        Assert.Contains("if (!question.Offer) return false;", body, StringComparison.Ordinal);
        Assert.Contains("_askingRules = true;", body, StringComparison.Ordinal);
        Assert.Contains("finally\n        {\n            _askingRules = false;", body, StringComparison.Ordinal);
        Assert.Contains("if (answer != FixerRulesPrompt.Answer.Yes) return false;", body, StringComparison.Ordinal);
        int no = body.IndexOf("if (answer != FixerRulesPrompt.Answer.Yes) return false;", StringComparison.Ordinal);
        int admit = body.IndexOf("_audio.AdmitNextRunPastRules(question);", StringComparison.Ordinal);
        Assert.True(admit > no, "the Yes is handed back only after anything but Yes has returned");
    }

    private static string Src(string path)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, path.Replace('/', Path.DirectorySeparatorChar)))
                   .Replace("\r\n", "\n");
    }
}
