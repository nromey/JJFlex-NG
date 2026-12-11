#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using JJTrace;
using Radios.Fixer;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// #1376: a Run or Run this test again request from the Fix tool's page runs only
/// from the render now on screen, and only once per render. The page stamps every
/// render, its script sends the stamp back, and <see cref="FixerPageRenders"/>
/// refuses (and traces) a request with no stamp, an unreadable one, one from a
/// render since replaced, or a second one from a render whose run already started.
/// </summary>
/// <remarks>
/// The end-to-end replay through the real transmit boundary, Codex's reproduction,
/// is <c>FixerTransmitRulesQuestionTests.Renders.cs</c>; these are the admission's
/// own rules and the page's half of the wire.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class FixerPageRendersTests : IDisposable
{
    private const string Stage = TransmitStageSet.SpokenTransmit;

    private readonly List<string> _trace = new();
    private readonly CaptureMeterSetTests.CapturingListener _listener;
    private readonly bool _tracingWas;
    private readonly TraceSwitch _switchWas;

    public FixerPageRendersTests()
    {
        _listener = new CaptureMeterSetTests.CapturingListener(_trace);
        _tracingWas = Tracing.On;
        _switchWas = Tracing.TheSwitch;
        Tracing.TheSwitch = new TraceSwitch("pageRenders", "pageRenders") { Level = TraceLevel.Info };
        Tracing.On = true;
        Trace.Listeners.Add(_listener);
    }

    public void Dispose()
    {
        Trace.Listeners.Remove(_listener);
        Tracing.On = _tracingWas;
        Tracing.TheSwitch = _switchWas;
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>A run request exactly as the page's script posts one.</summary>
    private static FixerPageMessage Press(string? render, bool again = false, string stage = Stage)
    {
        string json = "{\"kind\":\"run-stage\",\"run\":\"R\",\"stage\":\"" + stage + "\""
                    + (again ? ",\"again\":true" : "")
                    + (render == null ? "" : ",\"render\":\"" + render + "\"")
                    + "}";
        FixerPageMessage m = FixerPageMessage.Parse(json);
        Assert.True(m.Usable, json);
        return m;
    }

    private static FixerPageRenders Shown(long renders)
    {
        var r = new FixerPageRenders();
        for (long i = 1; i <= renders; i++) r.Showing(r.Upcoming);
        return r;
    }

    private string[] Refusals()
    {
        lock (_trace) return _trace.Where(l => l.Contains("FixerPageRenders: refused", StringComparison.Ordinal)).ToArray();
    }

    /// <summary>A gate that has charged <see cref="Stage"/>: it keyed earlier in the run.</summary>
    private static FixerTransmitGate ChargedGate()
    {
        var g = new FixerTransmitGate();
        g.BeginRun("R");
        g.NoteKeyed(Stage);
        g.NoteUnkeyed();
        Assert.Contains(Stage, g.ChargedStages);
        return g;
    }

    // ------------------------------------------------------- one run per render

    [Fact]
    public void The_render_on_screen_runs_once_and_its_second_request_is_refused_and_traced()
    {
        FixerPageRenders r = Shown(1);

        Assert.Equal(FixerPageRenders.Admission.Admitted, r.TakeRun(Press("1"), null));
        Assert.Equal(FixerPageRenders.Admission.AlreadyStarted, r.TakeRun(Press("1"), null));

        string refused = Assert.Single(Refusals());
        Assert.Contains("refused a Run request for " + Stage + " from render 1 (render 1 is on screen)", refused,
                        StringComparison.Ordinal);
        Assert.Contains("that render has already started a run; nothing was run", refused, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_and_Run_this_test_again_share_the_renders_one_run()
    {
        // A render whose Run started does not then admit its Run this test again,
        // nor the other way round: one press of either per render.
        FixerPageRenders r = Shown(1);
        Assert.Equal(FixerPageRenders.Admission.Admitted, r.TakeRun(Press("1"), null));
        Assert.Equal(FixerPageRenders.Admission.AlreadyStarted, r.TakeRun(Press("1", again: true), null));

        r.Showing(r.Upcoming);
        Assert.Equal(FixerPageRenders.Admission.Admitted, r.TakeRun(Press("2", again: true), null));
        Assert.Equal(FixerPageRenders.Admission.AlreadyStarted, r.TakeRun(Press("2"), null));
    }

    [Fact]
    public void A_press_on_the_fresh_render_runs_and_one_from_the_replaced_render_is_refused()
    {
        FixerPageRenders r = Shown(1);
        Assert.Equal(FixerPageRenders.Admission.Admitted, r.TakeRun(Press("1"), null));

        r.Showing(r.Upcoming);   // the result's render

        Assert.Equal(FixerPageRenders.Admission.Replaced, r.TakeRun(Press("1"), null));
        Assert.Contains("that render has since been replaced", Assert.Single(Refusals()), StringComparison.Ordinal);
        Assert.Equal(FixerPageRenders.Admission.Admitted, r.TakeRun(Press("2"), null));
    }

    [Fact]
    public void A_render_that_ran_nothing_is_replaced_all_the_same()
    {
        // A declaration's re-render, say: the page the press was made on is gone.
        FixerPageRenders r = Shown(2);
        Assert.Equal(FixerPageRenders.Admission.Replaced, r.TakeRun(Press("1"), null));
        Assert.Equal(FixerPageRenders.Admission.Admitted, r.TakeRun(Press("2"), null));
    }

    // -------------------------------------------------- no stamp, a bad stamp

    [Theory]
    [InlineData(null, FixerPageRenders.Admission.NoIdentity)]
    [InlineData("", FixerPageRenders.Admission.NoIdentity)]
    [InlineData("  ", FixerPageRenders.Admission.NoIdentity)]
    [InlineData("first", FixerPageRenders.Admission.Unreadable)]
    [InlineData("0", FixerPageRenders.Admission.Unreadable)]
    [InlineData("-1", FixerPageRenders.Admission.Unreadable)]
    [InlineData("1.0", FixerPageRenders.Admission.Unreadable)]
    [InlineData("+1", FixerPageRenders.Admission.Unreadable)]
    [InlineData("3", FixerPageRenders.Admission.Unreadable)]   // a render never made
    [InlineData("99999999999999999999999", FixerPageRenders.Admission.Unreadable)]
    public void A_request_with_no_stamp_or_one_this_host_never_gave_is_refused_and_traced(string? render,
        FixerPageRenders.Admission expected)
    {
        FixerPageRenders r = Shown(2);

        Assert.Equal(expected, r.TakeRun(Press(render), null));

        Assert.Single(Refusals());
        // Positive control: the render on screen is untouched by the refusal.
        Assert.Equal(FixerPageRenders.Admission.Admitted, r.TakeRun(Press("2"), null));
    }

    [Fact]
    public void Nothing_runs_before_the_first_render()
    {
        var r = new FixerPageRenders();
        Assert.Equal(FixerPageRenders.Admission.Unreadable, r.TakeRun(Press("1"), null));
        Assert.Equal(1L, r.Upcoming);
    }

    [Fact]
    public void Only_run_requests_are_judged()
    {
        FixerPageRenders r = Shown(1);
        FixerPageMessage skip = FixerPageMessage.Parse("{\"kind\":\"skip-stage\",\"stage\":\"" + Stage
                                                      + "\",\"choice\":\"x\",\"render\":\"1\"}");
        Assert.Equal(FixerPageRenders.Admission.NotARun, r.TakeRun(skip, null));
        Assert.Empty(Refusals());
        Assert.Equal(FixerPageRenders.Admission.Admitted, r.TakeRun(Press("1"), null));
    }

    [Fact]
    public void A_render_can_only_move_forward()
    {
        FixerPageRenders r = Shown(2);
        Assert.Throws<ArgumentOutOfRangeException>(() => r.Showing(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => r.Showing(1));
        Assert.Equal(2L, r.Shown);
    }

    // ------------------------------------- Run this test again and the gate

    [Fact]
    public void An_admitted_Run_this_test_again_clears_the_gates_charge_for_its_stage()
    {
        FixerTransmitGate g = ChargedGate();
        FixerPageRenders r = Shown(1);

        Assert.Equal(FixerPageRenders.Admission.Admitted, r.TakeRun(Press("1", again: true), g.AllowReRun));

        Assert.DoesNotContain(Stage, g.ChargedStages);
    }

    [Fact]
    public void A_plain_Run_never_clears_the_gates_charge()
    {
        FixerTransmitGate g = ChargedGate();
        FixerPageRenders r = Shown(1);

        Assert.Equal(FixerPageRenders.Admission.Admitted, r.TakeRun(Press("1"), g.AllowReRun));

        Assert.Contains(Stage, g.ChargedStages);
    }

    [Theory]
    [InlineData(null)]   // no stamp
    [InlineData("1")]    // replaced
    [InlineData("2")]    // its render already started a run
    public void A_refused_Run_this_test_again_leaves_the_gates_charge_in_place(string? render)
    {
        FixerTransmitGate g = ChargedGate();
        FixerPageRenders r = Shown(2);
        Assert.Equal(FixerPageRenders.Admission.Admitted, r.TakeRun(Press("2"), null));   // render 2's run
        Assert.Contains(Stage, g.ChargedStages);

        Assert.NotEqual(FixerPageRenders.Admission.Admitted, r.TakeRun(Press(render, again: true), g.AllowReRun));

        Assert.Contains(Stage, g.ChargedStages);
    }

    // ------------------------------------------------------ the page's half

    [Fact]
    public void The_page_writes_its_renders_stamp_on_the_body_and_none_when_given_none()
    {
        var run = new FixerRun(TransmitStageSet.Build(new TransmitStageSet.Hosts()));

        string stamped = FixerPage.Render(run, new FixerPageState { RenderStamp = 7 });
        Match body = Regex.Match(stamped, "<body[^>]*>");
        Assert.True(body.Success);
        Assert.Contains(" " + FixerPageRenders.BodyAttribute + "=\"7\"", body.Value, StringComparison.Ordinal);
        Assert.Contains("data-run=\"" + run.RunId + "\"", body.Value, StringComparison.Ordinal);

        string unstamped = FixerPage.Render(run, new FixerPageState());
        Assert.DoesNotContain(FixerPageRenders.BodyAttribute, Regex.Match(unstamped, "<body[^>]*>").Value,
                              StringComparison.Ordinal);
    }

    [Fact]
    public void The_page_script_sends_its_renders_stamp_on_every_message_it_posts()
    {
        string script = FixerPage.PageScript;

        // The stamp is read from this render's body...
        Assert.Contains("var renderId = (document.body && document.body.dataset && document.body.dataset.render) || '';",
                        script, StringComparison.Ordinal);
        Assert.Equal("render", FixerPageRenders.BodyAttribute.Substring("data-".Length));

        // ...and every message goes out through the one post function, which writes
        // it onto the message before posting. One postMessage in the whole script.
        Assert.Single(Regex.Matches(script, @"postMessage\("));
        int post = script.IndexOf("function post(msg) {", StringComparison.Ordinal);
        int stamp = script.IndexOf("msg." + FixerPageRenders.WireField + " = renderId;", StringComparison.Ordinal);
        int send = script.IndexOf("window.chrome.webview.postMessage(JSON.stringify(msg));", StringComparison.Ordinal);
        Assert.True(post > 0 && stamp > post && send > stamp,
                    "the post function stamps the message before it posts it");
        // No other route builds a message: every post( call is the function above.
        foreach (Match call in Regex.Matches(script, @"\bpost\("))
            Assert.True(call.Index == script.IndexOf("post(msg)", StringComparison.Ordinal)
                        || script.Substring(call.Index, 6) == "post({",
                        "a post call that is not post({...}) at " + call.Index);
    }

    [Theory]
    [InlineData("{\"kind\":\"run-stage\",\"stage\":\"s\",\"render\":\"4\"}", "4")]
    [InlineData("{\"kind\":\"run-stage\",\"stage\":\"s\",\"again\":true,\"render\":\" 4 \"}", "4")]
    [InlineData("{\"kind\":\"run-stage\",\"stage\":\"s\"}", "")]
    [InlineData("{\"kind\":\"run-stage\",\"stage\":\"s\",\"render\":4}", "")]       // the script sends text
    [InlineData("{\"kind\":\"stop\",\"render\":\"9\"}", "9")]
    [InlineData("{\"kind\":\"ready\",\"render\":\"1\"}", "1")]
    public void The_host_reads_the_stamp_off_any_message(string raw, string expected)
    {
        FixerPageMessage m = FixerPageMessage.Parse(raw);
        Assert.True(m.Usable);
        Assert.Equal(expected, m.Render);
    }
}
