#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Radios;
using Radios.Speech;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1453: the operator who presses Escape on a Connecting window hears
    /// "Connection attempt cancelled", whole and once, after the window they
    /// land on.
    ///
    /// <para><b>The measurement.</b> 2026-12-20, 18:41, the LAN 8600, NVDA at IO
    /// level, the harness pressing Escape 53 ms after the startup auto-connect's
    /// Connecting window appeared. NVDA was handed the sentence at 58.414; the
    /// main window's title was announced as a window at 58.667; Home's arrival,
    /// "JJ Flexible Home, no radio connected, Classic tuning mode", at 58.838.
    /// The operator heard Home and nothing about the cancel: the window change
    /// flushed a sentence the closing window had said into it.</para>
    ///
    /// <para><b>The repair.</b> The Connecting window hands the sentence to the
    /// connect briefing instead of saying it, and the first where-you-are
    /// sentence after the landing says it first: Home's arrival (at once, or
    /// when its hold is released), or the landing that ends a connect flow on a
    /// shell already showing. The decision is here, testable without a window;
    /// the wiring is pinned in source below.</para>
    /// </summary>
    public sealed class ConnectCancelCarriedTests
    {
        private const string Cancelled = "Connection attempt cancelled";
        private const string Arrival = "JJ Flexible Home, no radio connected, Classic tuning mode";

        private readonly List<BriefingUtterance> _spoken = new();
        private ConnectBriefing New() => new ConnectBriefing(u => _spoken.Add(u), () => { });
        private string[] Texts => _spoken.Select(u => u.Text).ToArray();

        private static void Carry(ConnectBriefing b, string text = Cancelled) =>
            b.CarryToLanding(text, VerbosityLevel.Critical, SpeechSubject.ConnectCancelled);

        // ------------------------------------------------------------------
        // The briefing
        // ------------------------------------------------------------------

        [Fact]
        public void Carrying_says_nothing_into_the_closing_window()
        {
            var b = New();
            Carry(b);
            Assert.Empty(_spoken);
            Assert.True(b.IsCarrying);
        }

        /// <summary>The startup route, as measured: Home's arrival is the first
        /// thing said once the shell lands, and the sentence goes out ahead of it.</summary>
        [Fact]
        public void It_goes_out_immediately_ahead_of_Homes_arrival_and_only_once()
        {
            var b = New();
            Carry(b);

            Assert.True(b.RequestHomeArrival(Arrival, VerbosityLevel.Terse));
            Assert.Equal(new[] { Cancelled, Arrival }, Texts);

            var said = _spoken[0];
            Assert.Equal(SpeechSubject.ConnectCancelled, said.Subject);
            Assert.Equal(VerbosityLevel.Critical, said.Level);   // heard at every verbosity, as it was
            Assert.False(b.IsCarrying);

            b.RequestHomeArrival(Arrival, VerbosityLevel.Terse);
            Assert.Equal(new[] { Cancelled, Arrival, Arrival }, Texts);
            Assert.False(b.SayCarriedAtLanding("test"), "already said");
        }

        /// <summary>A cancel during the open, on the routes where Home's arrival
        /// is held while the connect is in flight: the sentence waits with it and
        /// is released with it, whichever came first.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_held_arrival_takes_it_out_when_its_hold_is_released(bool carriedFirst)
        {
            var b = New();
            b.FlowBegan();
            b.RadioChosen();
            if (carriedFirst) Carry(b);
            Assert.False(b.RequestHomeArrival(Arrival, VerbosityLevel.Terse));
            if (!carriedFirst) Carry(b);
            Assert.Empty(_spoken);

            b.RadioGone();
            b.FlowEndedWithoutRadio();
            Assert.Equal(new[] { Cancelled, Arrival }, Texts);
            Assert.False(b.IsCarrying);
        }

        /// <summary>The menu route: the shell is already showing, no arrival is
        /// held, and the flow's end says nothing itself. The landing that ends the
        /// flow says the sentence after its own focus repair, ahead of its
        /// where-you-are sentence, and a later arrival does not say it again.</summary>
        [Fact]
        public void A_flow_ending_with_no_held_arrival_leaves_it_for_the_landing()
        {
            var b = New();
            b.FlowBegan();
            Carry(b);
            b.FlowEndedWithoutRadio();
            Assert.Empty(_spoken);
            Assert.True(b.IsCarrying);

            Assert.True(b.SayCarriedAtLanding("the landing"));
            Assert.Equal(new[] { Cancelled }, Texts);
            Assert.False(b.SayCarriedAtLanding("the backstop"), "the backstop after the landing says nothing more");

            b.RequestHomeArrival(Arrival, VerbosityLevel.Terse);
            Assert.Equal(new[] { Cancelled, Arrival }, Texts);
        }

        [Fact]
        public void Control_a_landing_with_nothing_carried_says_nothing_extra()
        {
            var b = New();
            Assert.False(b.SayCarriedAtLanding("the landing"));
            b.RequestHomeArrival(Arrival, VerbosityLevel.Terse);
            Assert.Equal(new[] { Arrival }, Texts);
        }

        /// <summary>A new attempt's Connecting window drops an ending no landing
        /// said: it is history, and must not be said into the next connect.</summary>
        [Fact]
        public void A_new_attempt_drops_one_never_said()
        {
            var b = New();
            Carry(b);
            b.DropCarried("a new connect attempt");
            Assert.False(b.IsCarrying);
            b.RequestHomeArrival(Arrival, VerbosityLevel.Terse);
            Assert.Equal(new[] { Arrival }, Texts);
        }

        /// <summary>A radio that connects makes "cancelled" untrue.</summary>
        [Fact]
        public void A_connect_that_settles_drops_it()
        {
            var b = New();
            b.FlowBegan();
            b.RadioChosen();
            Carry(b);
            b.Settle("Connected to FLEX-8600, local network.", null);
            Assert.DoesNotContain(Cancelled, Texts);
            Assert.False(b.IsCarrying);
        }

        [Fact]
        public void The_newest_ending_replaces_one_still_waiting()
        {
            var b = New();
            Carry(b, "Connection attempt cancelled");
            Carry(b, "Connection attempt timed out");
            b.RequestHomeArrival(Arrival, VerbosityLevel.Terse);
            Assert.Equal(new[] { "Connection attempt timed out", Arrival }, Texts);
        }

        // ------------------------------------------------------------------
        // The wiring, pinned in source
        // ------------------------------------------------------------------

        /// <summary>A connect's Connecting window hands the sentence on, after its
        /// cancel is decided, and does not say it; only a SmartLink account pass's
        /// window (no cancel callback) still says it itself.</summary>
        [Fact]
        public void The_connecting_window_carries_rather_than_says()
        {
            string cancel = Member(VbCode(Read("ConnectingForm.vb")), "Private Sub RequestCancel(announcement As String)", "\n    End Sub");
            int lost = cancel.IndexOf("If Not won Then", StringComparison.Ordinal);
            int branch = cancel.IndexOf("If _cancelCallback IsNot Nothing Then", lost, StringComparison.Ordinal);
            int carry = cancel.IndexOf("Radios.ConnectBriefing.Current.CarryToLanding(announcement, VerbosityLevel.Critical,", branch, StringComparison.Ordinal);
            int subject = cancel.IndexOf("Radios.Speech.SpeechSubject.ConnectCancelled)", carry, StringComparison.Ordinal);
            int otherwise = cancel.IndexOf("Else", carry, StringComparison.Ordinal);
            int speak = cancel.IndexOf("Radios.ScreenReaderOutput.Speak(announcement", StringComparison.Ordinal);
            int endIf = cancel.IndexOf("End If", otherwise, StringComparison.Ordinal);
            Assert.True(lost > 0 && branch > lost && carry > branch && subject > carry && otherwise > subject && speak > otherwise && endIf > speak,
                "a connect's window must carry the sentence after its cancel is decided, and say it only when it is an account pass's");
            Assert.Single(cancel.Split("ScreenReaderOutput.Speak(announcement").Skip(1));
            Assert.Single(cancel.Split("CarryToLanding(").Skip(1));
        }

        /// <summary>A new attempt drops an unsaid ending before its window exists.</summary>
        [Fact]
        public void A_new_connecting_window_drops_an_unsaid_ending_first()
        {
            string show = Member(VbCode(Read("globals.vb")), "Private Sub ShowConnectingFormOnOwnThread(", "\n    End Sub");
            int attempt = show.IndexOf("_connectAttempt = attempt", StringComparison.Ordinal);
            int drop = show.IndexOf("Radios.ConnectBriefing.Current.DropCarried(", StringComparison.Ordinal);
            int thread = show.IndexOf("_connectingFormThread = New Threading.Thread(", StringComparison.Ordinal);
            Assert.True(attempt > 0 && drop > attempt && thread > drop, "the drop must come with the new attempt, before its window");
        }

        /// <summary>The landing that ends a connect flow says it after its focus
        /// repair and before every where-you-are branch; a dialog's close does not.</summary>
        [Fact]
        public void The_flows_landing_says_it_after_the_focus_repair_and_before_where_you_are()
        {
            string main = CsCode(Read(Path.Combine("JJFlexWpf", "MainWindow.xaml.cs")));

            string finish = Member(main, "private void FinishConnectFlowQuiet(", "\n    }");
            int mark = finish.IndexOf("_landingEndsConnectFlow = true;", StringComparison.Ordinal);
            int run = finish.IndexOf("RunReturnToAppLanding(fromFailsafe ? QuietScopeRescueLead : null);", StringComparison.Ordinal);
            Assert.True(mark > 0 && run > mark, "the flow's finish marks its landing just before running it");
            Assert.Single(main.Split("_landingEndsConnectFlow = true;").Skip(1));

            string landing = Member(main, "private void RunReturnToAppLanding(string? rescueLead = null)", "\n    }");
            int asked = landing.IndexOf("var asked = TakeRecallAskedFor();", StringComparison.Ordinal);
            int taken = landing.IndexOf("bool endsConnectFlow = _landingEndsConnectFlow;", StringComparison.Ordinal);
            int cleared = landing.IndexOf("_landingEndsConnectFlow = false;", taken, StringComparison.Ordinal);
            int firstReturn = landing.IndexOf("return;", StringComparison.Ordinal);
            Assert.True(asked > 0 && taken > asked && cleared > taken && cleared < firstReturn,
                "the mark is taken and cleared first, before any guard can return, so it never outlives its landing");
            int focus = landing.IndexOf("FocusHome();", StringComparison.Ordinal);
            int say = landing.IndexOf("if (endsConnectFlow)", StringComparison.Ordinal);
            int carried = landing.IndexOf("Radios.ConnectBriefing.Current.SayCarriedAtLanding(", say, StringComparison.Ordinal);
            int held = landing.IndexOf("Radios.TransmitSliceNotice.HomeArrivalHeld", StringComparison.Ordinal);
            int replayed = landing.IndexOf("bool arrivalJustReplayed = TakeArrivalJustReplayed();", StringComparison.Ordinal);
            int plain = landing.IndexOf("connect.no_radio.plain", StringComparison.Ordinal);
            Assert.True(focus > 0 && say > focus && carried > say && replayed > carried && held > carried && plain > carried,
                "the carried sentence comes after the focus repair and before every where-you-are branch");
            Assert.Single(landing.Split("SayCarriedAtLanding(").Skip(1));
        }

        /// <summary>The backstop: posted behind the flow's finish at the same
        /// priority, on every end that does not defer to a door, and never while
        /// a newer leg holds a scope open.</summary>
        [Fact]
        public void The_flows_end_says_it_when_no_landing_did()
        {
            string main = CsCode(Read(Path.Combine("JJFlexWpf", "MainWindow.xaml.cs")));
            string end = Member(main, "internal void EndConnectFlowQuiet(string reason, bool door = false)", "\n    }");
            int notOpen = end.IndexOf("case Radios.ConnectQuietScope.EndDecision.NotOpen:", StringComparison.Ordinal);
            int deferred = end.IndexOf("case Radios.ConnectQuietScope.EndDecision.DeferredToDoor:", StringComparison.Ordinal);
            int backstopNotOpen = end.IndexOf("SayCarriedOnceTheFlowHasEnded(reason);", notOpen, StringComparison.Ordinal);
            Assert.True(notOpen > 0 && backstopNotOpen > notOpen && deferred > backstopNotOpen, "a scope already closed must still say a carried sentence");
            int finish = end.IndexOf("FinishConnectFlowQuiet();", StringComparison.Ordinal);
            int backstopFinish = end.IndexOf("SayCarriedOnceTheFlowHasEnded(reason);", finish, StringComparison.Ordinal);
            Assert.True(finish > deferred && backstopFinish > finish, "the backstop is posted after the finish, so the landing goes first");
            Assert.Equal(2, end.Split("SayCarriedOnceTheFlowHasEnded(reason);").Length - 1);
            string deferredBranch = end.Substring(deferred, end.IndexOf("return;", deferred, StringComparison.Ordinal) - deferred);
            Assert.DoesNotContain("SayCarried", deferredBranch, StringComparison.Ordinal);

            string backstop = Member(main, "private void SayCarriedOnceTheFlowHasEnded(string reason)", "\n    }");
            int post = backstop.IndexOf("Dispatcher.BeginInvoke(DispatcherPriority.Background,", StringComparison.Ordinal);
            int open = backstop.IndexOf("if (_connectQuiet.IsQuiet) return;", post, StringComparison.Ordinal);
            int say = backstop.IndexOf("Radios.ConnectBriefing.Current.SayCarriedAtLanding(", open, StringComparison.Ordinal);
            Assert.True(post > 0 && open > post && say > open);
        }

        // ------------------------------------------------------------------

        private static string Read(string relative) =>
            File.ReadAllText(Path.Combine(CaptureMeterSetTests.RepoRoot(), relative)).Replace("\r\n", "\n");

        private static string Member(string source, string header, string end)
        {
            int at = source.IndexOf(header, StringComparison.Ordinal);
            Assert.True(at >= 0, "not found: " + header);
            int stop = source.IndexOf(end, at, StringComparison.Ordinal);
            Assert.True(stop > at, "no end: " + header);
            return source.Substring(at, stop - at);
        }

        /// <summary>VB with comments dropped, outside string literals, so a
        /// commented-out line pins nothing.</summary>
        private static string VbCode(string vb) => StripComments(vb, "'");

        /// <summary>C# with line comments dropped, outside string literals.</summary>
        private static string CsCode(string cs) => StripComments(cs, "//");

        private static string StripComments(string text, string marker)
        {
            var lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string raw = lines[i];
                bool inString = false;
                for (int c = 0; c < raw.Length; c++)
                {
                    if (raw[c] == '"' && (c == 0 || raw[c - 1] != '\\')) inString = !inString;
                    else if (!inString && string.CompareOrdinal(raw, c, marker, 0, marker.Length) == 0)
                    {
                        lines[i] = raw.Substring(0, c);
                        break;
                    }
                }
            }
            return string.Join("\n", lines);
        }
    }
}
