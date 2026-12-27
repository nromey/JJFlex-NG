using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Radios.Speech;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// A connect cancelled with another program now in front (#1550): nothing is
/// said over that program, and the return is one hearing, how the connect
/// ended and then where you are, with no welcome.
/// </summary>
/// <remarks>
/// Windowless: MainWindow is an uninitialized object, so its shell handle is
/// zero and, as when another program is in front, its own check of the
/// foreground answers "elsewhere". The sentences go through the production
/// arrival, landing, briefing and arbiter; they are read from
/// <see cref="OutputChannelRecorder"/>'s transcript with render off. Coming
/// back is the guarded landing's own last step,
/// <see cref="ConnectBriefing.SayCarriedAtLanding"/>; what calls it is held by
/// <c>Radios.Tests/ConnectCancelCarriedTests</c>.
/// </remarks>
public sealed class CancelledWhileAwayTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private const string Joined = "Connection attempt cancelled. JJ Flexible Home, no radio connected.";

    private readonly MainWindow _main;
    private readonly VerbosityLevel _verbosityWas = ScreenReaderOutput.CurrentVerbosity;
    private readonly string _transcript = Path.Combine(Path.GetTempPath(), "jjflex-cancelled-away-" + Guid.NewGuid().ToString("N") + ".jsonl");

    public CancelledWhileAwayTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
        _main = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        SpeechStateReset.Now();
        FreshBriefing();
        OutputChannelRecorder.Configure(render: false, record: true, explicitPath: _transcript);
        Assert.False(OutputChannelRecorder.RenderEnabled, "Refusing: render is on");
    }

    public void Dispose()
    {
        OutputChannelRecorder.Configure(render: false, record: false);
        try { File.Delete(_transcript); } catch { }
        SpeechStateReset.Now();
        FreshBriefing();
        ScreenReaderOutput.CurrentVerbosity = _verbosityWas;
    }

    /// <summary>The process's one briefing, as at launch: nothing carried, no arrival waited.</summary>
    private static void FreshBriefing()
    {
        Assert.False(ConnectBriefing.Current.InFlight, "Refusing: a connect flight is open on the process briefing");
        ConnectBriefing.Current.DropCarried("a test begins or ends");
        typeof(ConnectBriefing).GetField("_arrivalWaited", Any)?.SetValue(ConnectBriefing.Current, false);
    }

    private static void CancelAConnect()
    {
        var attempt = new object();
        ConnectBriefing.Current.BeginAttempt(attempt);
        Assert.True(ConnectBriefing.Current.CarryToLanding(attempt, Lexicon.Get("connect.connecting.cancelled"),
            VerbosityLevel.Critical, SpeechSubject.ConnectCancelled));
        ConnectBriefing.Current.ConnectingWindowGone(attempt);
    }

    private void Call(string method, params object?[] args) => typeof(MainWindow).GetMethod(method, Any)!.Invoke(_main, args);

    private void HomeArrives() => Call("RequestWelcomeArrival", Lexicon.Get("connect.home.arrival_no_radio"), null);

    /// <summary>Everything said so far, once the arbiter's 600 ms wait for replays has passed.</summary>
    private List<string> Said()
    {
        Thread.Sleep(900);
        using var stream = new FileStream(_transcript, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => JsonDocument.Parse(l).RootElement.Clone())
            .Where(e => e.GetProperty("event").GetString() == "speech" && !e.GetProperty("gated").GetBoolean())
            .Select(e => e.GetProperty("text").GetString()!)
            .ToList();
    }

    [Fact]
    public void At_startup_nothing_is_said_while_away_and_the_return_is_one_sentence()
    {
        CancelAConnect();
        HomeArrives();
        Assert.DoesNotContain(Said(), s => s.Contains("Home", StringComparison.Ordinal));

        Assert.True(ConnectBriefing.Current.SayCarriedAtLanding("the return"));
        Assert.Equal(new[] { Joined }, Said());
    }

    /// <summary>With speech set to Off the cancellation is still said, and so is where the operator came back to.</summary>
    [Fact]
    public void At_speech_off_the_return_still_says_both()
    {
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Critical;
        CancelAConnect();
        HomeArrives();
        Assert.True(ConnectBriefing.Current.SayCarriedAtLanding("the return"));
        Assert.Equal(new[] { Joined }, Said());
    }

    /// <summary>A connect started from the menu ends in the return-to-app landing, not the welcome.</summary>
    [Fact]
    public void After_a_menu_connect_the_landing_waits_the_same_way()
    {
        CancelAConnect();
        long start = SpeechCancelWitness.Now;
        Call("RunReturnToAppLanding", new object?[] { null });
        Assert.False(FocusTakenSince(start), "it pulled JJ Flexible to the front");
        Assert.DoesNotContain(Said(), s => s.Contains("no radio", StringComparison.Ordinal));

        Assert.True(ConnectBriefing.Current.SayCarriedAtLanding("the return"));
        Assert.Equal(new[] { Joined }, Said());
    }

    /// <summary>The control: with nothing cancelled, the same landing does take the focus back.</summary>
    [Fact]
    public void Control_an_ordinary_landing_takes_the_focus_back()
    {
        long start = SpeechCancelWitness.Now;
        Call("RunReturnToAppLanding", new object?[] { null });
        Assert.True(FocusTakenSince(start));
    }

    /// <summary>Whether a landing went for the focus and the foreground: it notes that just before it does.</summary>
    private static bool FocusTakenSince(long start)
    {
        var witness = SpeechCancelWitness.Shared;
        lock (typeof(SpeechCancelWitness).GetField("_gate", Any)!.GetValue(witness)!)
        {
            var seen = (Array)typeof(SpeechCancelWitness).GetField("_ring", Any)!.GetValue(witness)!;
            return seen.Cast<object>().Any(e =>
                e.GetType().GetProperty("Kind")!.GetValue(e)!.Equals(SpeechCancelWitness.EventKind.OwnFocusReturn)
                && (long)e.GetType().GetProperty("AtMs")!.GetValue(e)! >= start);
        }
    }

    /// <summary>
    /// The welcome of 2026-12-27 10:25:51: the launch greeting, cut by the
    /// connect's own narration, said again by the arbiter over the program the
    /// operator had gone to.
    /// </summary>
    [Fact]
    public void A_cut_launch_greeting_is_not_said_again_while_away_nor_after_the_return()
    {
        ScreenReaderOutput.SpeakGreeting();
        ScreenReaderOutput.Speak("the connect's narration", VerbosityLevel.Critical, true);
        CancelAConnect();
        HomeArrives();
        ConnectBriefing.Current.SayCarriedAtLanding("the return");
        Assert.Single(Said(), s => s.StartsWith("Welcome", StringComparison.Ordinal));
    }

    [Fact]
    public void Control_on_an_ordinary_start_a_cut_greeting_is_said_again_and_the_arrival_is_said()
    {
        ScreenReaderOutput.SpeakGreeting();
        ScreenReaderOutput.Speak("the connect's narration", VerbosityLevel.Critical, true);
        HomeArrives();
        var said = Said();
        Assert.Equal(2, said.Count(s => s.StartsWith("Welcome", StringComparison.Ordinal)));
        Assert.Contains(Lexicon.Get("connect.home.arrival_no_radio"), said);
    }

    private const string AtLaunch = "Recording is on, as it was at launch.";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_startup_arrival_already_held_when_cancelled_waits_with_the_recording_notice(bool recordingOnReturn)
        => Recording(() => recordingOnReturn, () =>
    {
        var quiet = new ConnectQuietScope();
        quiet.Begin();
        typeof(MainWindow).GetField("_connectQuiet", Any)!.SetValue(_main, quiet);
        typeof(MainWindow).GetField("_homeWelcomed", Any)!.SetValue(_main, true);
        var b = ConnectBriefing.Current;
        b.FlowBegan();
        b.RadioChosen();
        try
        {
            Call("RequestWelcomeArrival", Lexicon.Get("connect.home.arrival_no_radio"), AtLaunch);
            CancelAConnect();
            b.RadioGone();
            Call("FinishConnectFlowQuiet", false);
            Assert.False(b.InFlight);
            Assert.Empty(Said());
            Assert.True(b.SayCarriedAtLanding("the return"));
            Assert.False(b.SayCarriedAtLanding("a second landing"));
            var expected = new List<string> { Joined };
            if (recordingOnReturn) expected.Add(RunningCostRegister.DescribeNotableForSpeech()!);
            Assert.Equal(expected, Said());
        }
        finally
        {
            b.RadioGone();
            b.FlowEndedWithoutRadio();
        }
    });

    /// <summary>What is recording while <paramref name="body"/> runs, as the register answers it.</summary>
    private static void Recording(Func<bool> on, Action body)
    {
        using (RunningCostRegister.Register(new RunningCost("cancelled-away-test", "Test recording")
               { IsRunning = on, Weight = RunningCostWeight.Notable })) body();
    }

    [Fact]
    public void The_running_instrumentation_notice_waits_with_the_arrival_and_is_said_after_it() => Recording(() => true, () =>
    {
        CancelAConnect();
        Call("RequestWelcomeArrival", Lexicon.Get("connect.home.arrival_no_radio"), AtLaunch);
        Assert.Empty(Said());

        ConnectBriefing.Current.SayCarriedAtLanding("the return");
        Call("SayCarriedAtConfirmedLanding", "the landing's own last step");
        string now = RunningCostRegister.DescribeNotableForSpeech()!;
        Assert.Contains("Test recording", now, StringComparison.Ordinal);
        Assert.Equal(new[] { Joined, now }, Said());
    });

    /// <summary>The recording ended while the operator was away: the notice is read when it is said.</summary>
    [Fact]
    public void A_recording_that_ended_while_away_is_not_said_to_be_on() => Recording(() => false, () =>
    {
        CancelAConnect();
        Call("RequestWelcomeArrival", Lexicon.Get("connect.home.arrival_no_radio"), AtLaunch);
        ConnectBriefing.Current.SayCarriedAtLanding("the return");
        Call("SayCarriedAtConfirmedLanding", "the landing's own last step");
        Assert.Equal(new[] { Joined }, Said());
    });

    /// <summary>A new connect before the return drops the ending, and the notice waiting with it.</summary>
    [Fact]
    public void A_new_connect_takes_the_waiting_notice_with_the_sentence_it_waited_for() => Recording(() => true, () =>
    {
        CancelAConnect();
        Call("RequestWelcomeArrival", Lexicon.Get("connect.home.arrival_no_radio"), AtLaunch);
        ConnectBriefing.Current.DropCarried("a new connect door");
        Call("SayCarriedAtConfirmedLanding", "a later landing");
        Assert.Empty(Said());
    });
}
