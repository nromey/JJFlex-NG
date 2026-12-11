using System;
using System.IO;
using System.Text.RegularExpressions;
using JJFlexWpf.Tests.Infrastructure;
using Xunit;

namespace JJFlexWpf.Tests;

// LEXICON_SCANNER_EXEMPT: the pins below quote source lines.

/// <summary>
/// #1376, junk box batch 32: the Fix tool's host runs a Run or Run this test again
/// request only from the page render now on screen, once per render, and stamps
/// every render it puts on screen. The rules themselves are
/// <c>Radios.Fixer.FixerPageRenders</c>'s, tested with the real transmit boundary in
/// Radios.Tests (<c>FixerPageRendersTests</c>, and the replay in
/// <c>FixerTransmitRulesQuestionTests.Renders.cs</c>); these pin that the dialog
/// uses them, in that order, on every route to a run and every render.
/// </summary>
/// <remarks>
/// Windowless: every test runs on an MTA thread (asserted), where WPF refuses to
/// construct any element, and only source text is read; the dialog is never built.
/// </remarks>
public sealed class FixerRunRequestRenderTests
{
    public FixerRunRequestRenderTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
    }

    [Fact]
    public void Both_run_kinds_are_admitted_by_the_render_before_the_gate_is_cleared_or_the_stage_runs()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string dialog = Src("JJFlexWpf/Dialogs/FixerDialog.cs");

        int arm = dialog.IndexOf("            case FixerPageMessage.Kind.RunStage:\n"
                                 + "            case FixerPageMessage.Kind.RunStageAgain:\n", StringComparison.Ordinal);
        Assert.True(arm > 0, "Run and Run this test again share one arm");
        int end = dialog.IndexOf("            case FixerPageMessage.Kind.SkipStage:", arm, StringComparison.Ordinal);
        Assert.True(end > arm);
        string body = dialog.Substring(arm, end - arm);

        int busy = body.IndexOf("if (RunInProgress || _askingRules)", StringComparison.Ordinal);
        int admit = body.IndexOf("if (_renders.TakeRun(m, _gate.AllowReRun) != FixerPageRenders.Admission.Admitted) return;",
                                 StringComparison.Ordinal);
        int run = body.IndexOf("RunStage(m.StageId, again: m.What == FixerPageMessage.Kind.RunStageAgain);",
                               StringComparison.Ordinal);
        Assert.True(busy > 0 && admit > busy && run > admit,
            "a busy dialog answers first and takes nothing from the render; then the render admits; then the stage runs");

        // The gate's once-per-stage charge is cleared by the admission alone, so a
        // refused request never clears it: nothing in the dialog clears it directly.
        Assert.DoesNotContain("_gate.AllowReRun(", dialog, StringComparison.Ordinal);
    }

    [Fact]
    public void The_one_arm_is_the_only_route_to_a_run()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string dialog = Src("JJFlexWpf/Dialogs/FixerDialog.cs");

        // Every call of the dialog's RunStage (not the engine's _run.RunStage) is the
        // admitted one; the other match is its definition.
        MatchCollection calls = Regex.Matches(dialog, @"(?<![\w.])RunStage\(");
        Assert.Equal(2, calls.Count);
        Assert.Contains("private void RunStage(string stageId, bool again)", dialog, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_render_carries_its_stamp_and_counts_as_on_screen_only_once_handed_to_the_browser()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string dialog = Src("JJFlexWpf/Dialogs/FixerDialog.cs");

        // One navigation in the whole dialog, so no render escapes the stamp.
        Assert.Single(Regex.Matches(dialog, @"NavigateToString\("));

        int render = dialog.IndexOf("    private void Render()\n", StringComparison.Ordinal);
        Assert.True(render > 0);
        int upcoming = dialog.IndexOf("long stamp = _renders.Upcoming;", render, StringComparison.Ordinal);
        int stamped = dialog.IndexOf("_state.RenderStamp = stamp;", render, StringComparison.Ordinal);
        int nav = dialog.IndexOf("_web.CoreWebView2.NavigateToString(FixerPage.Render(_run, _state));", render,
                                 StringComparison.Ordinal);
        int showing = dialog.IndexOf("_renders.Showing(stamp);", render, StringComparison.Ordinal);
        int failed = dialog.IndexOf("catch (Exception ex)", render, StringComparison.Ordinal);
        Assert.True(upcoming > render && stamped > upcoming && nav > stamped && showing > nav && failed > showing,
            "the stamp is written into the render, and counted as on screen after the navigation and inside its try");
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
