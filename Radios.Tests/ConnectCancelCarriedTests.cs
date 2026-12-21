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
    /// main window's title was announced as a window at 58.667; Home's arrival
    /// at 58.838. The operator heard Home and nothing about the cancel: the
    /// window change flushed a sentence the closing window had said into it.</para>
    ///
    /// <para><b>The repair, and repair 2.</b> The Connecting window hands the
    /// sentence to the connect briefing under its own attempt instead of saying
    /// it. It becomes sayable only when that window's thread reports the window
    /// gone, and only the shell's guarded landing
    /// (<see cref="CarriedLanding.TrySay"/>) says it, after its foreground check
    /// and focus repair. Codex's check of 136035d11 found the earlier version
    /// could take it before the window had closed, from a backstop that skipped
    /// the foreground check, and from an attempt that was no longer current, and
    /// that an ending already said could be salvaged into a newer attempt. The
    /// decisions are tested here as behaviour; the wiring is pinned in source
    /// below.</para>
    /// </summary>
    public sealed class ConnectCancelCarriedTests
    {
        private const string Cancelled = "Connection attempt cancelled";
        private const string Arrival = "JJ Flexible Home, no radio connected, Classic tuning mode";

        private readonly List<BriefingUtterance> _spoken = new();
        private readonly List<string> _retired = new();
        private ConnectBriefing New() => new ConnectBriefing(u => _spoken.Add(u), () => { }, (subject, by) => _retired.Add(subject));
        private string[] Texts => _spoken.Select(u => u.Text).ToArray();

        private static bool Carry(ConnectBriefing b, object attempt, string text = Cancelled) =>
            b.CarryToLanding(attempt, text, VerbosityLevel.Critical, SpeechSubject.ConnectCancelled);

        /// <summary>An attempt begun, cancelled and its window gone: the ordinary state at a landing.</summary>
        private static object CancelledAndGone(ConnectBriefing b)
        {
            var attempt = new object();
            b.BeginAttempt(attempt);
            Assert.True(Carry(b, attempt));
            b.ConnectingWindowGone(attempt);
            return attempt;
        }

        private static readonly CarriedLanding.Floor HomesFloor = new(HomeWelcomed: true, FlowOpen: false, NoticeUp: false, AnotherOwnWindowForeground: false);

        // ------------------------------------------------------------------
        // The briefing: identity, the window's close, retirement
        // ------------------------------------------------------------------

        [Fact]
        public void Carrying_says_nothing_and_is_not_sayable_while_its_window_is_up()
        {
            var b = New();
            var attempt = new object();
            b.BeginAttempt(attempt);
            Assert.True(Carry(b, attempt));

            Assert.Empty(_spoken);
            Assert.Equal(ConnectBriefing.CarriedEndingState.WindowStillUp, b.CarriedState);
            Assert.False(b.SayCarriedAtLanding("a landing before the window has gone"));
            Assert.Empty(_spoken);
            Assert.True(b.IsCarrying);
        }

        [Fact]
        public void Its_own_windows_going_makes_it_sayable_once_and_raises_the_event_once()
        {
            var b = New();
            int raised = 0;
            b.CarriedLandable += () => raised++;
            var attempt = new object();
            b.BeginAttempt(attempt);
            Carry(b, attempt);

            b.ConnectingWindowGone(attempt);
            b.ConnectingWindowGone(attempt);
            Assert.Equal(1, raised);
            Assert.Equal(ConnectBriefing.CarriedEndingState.Sayable, b.CarriedState);

            Assert.True(b.SayCarriedAtLanding("the landing"));
            Assert.Equal(new[] { Cancelled }, Texts);
            Assert.Equal(SpeechSubject.ConnectCancelled, _spoken[0].Subject);
            Assert.Equal(VerbosityLevel.Critical, _spoken[0].Level);   // heard at every verbosity, as it was
            Assert.False(b.SayCarriedAtLanding("a second landing"));
            Assert.Equal(ConnectBriefing.CarriedEndingState.None, b.CarriedState);
        }

        [Fact]
        public void Another_attempts_window_going_does_not_release_it()
        {
            var b = New();
            int raised = 0;
            b.CarriedLandable += () => raised++;
            var attempt = new object();
            b.BeginAttempt(attempt);
            Carry(b, attempt);

            b.ConnectingWindowGone(new object());
            Assert.Equal(0, raised);
            Assert.Equal(ConnectBriefing.CarriedEndingState.WindowStillUp, b.CarriedState);
        }

        /// <summary>The briefing never says it on its own initiative: not with
        /// Home's arrival, not when a held arrival is released.</summary>
        [Fact]
        public void Homes_arrival_and_a_released_hold_never_say_it_by_themselves()
        {
            var b = New();
            CancelledAndGone(b);
            Assert.True(b.RequestHomeArrival(Arrival, VerbosityLevel.Terse));
            Assert.Equal(new[] { Arrival }, Texts);

            b.FlowBegan();
            b.FlowEndedWithoutRadio();
            Assert.Equal(new[] { Arrival }, Texts);
            Assert.True(b.IsCarrying, "it waits for the guarded landing");
        }

        /// <summary>Codex, 136035d11: the Connecting window's thread can publish
        /// late, after a newer attempt has begun; that ending describes nothing
        /// the operator is in now.</summary>
        [Fact]
        public void A_late_publication_after_its_attempt_is_retired_is_refused()
        {
            var b = New();
            int raised = 0;
            b.CarriedLandable += () => raised++;
            var old = new object();
            b.BeginAttempt(old);
            b.BeginAttempt(new object());

            Assert.False(Carry(b, old));
            b.ConnectingWindowGone(old);

            Assert.Equal(ConnectBriefing.CarriedEndingState.None, b.CarriedState);
            Assert.Equal(0, raised);
            Assert.Equal(CarriedLanding.Result.Nothing, CarriedLanding.TrySay(b, () => HomesFloor, () => true, "test"));
            Assert.Empty(_spoken);
        }

        [Fact]
        public void A_new_attempt_drops_one_never_said_and_retires_its_subject()
        {
            var b = New();
            CancelledAndGone(b);
            b.BeginAttempt(new object());

            Assert.Equal(ConnectBriefing.CarriedEndingState.None, b.CarriedState);
            Assert.Contains(SpeechSubject.ConnectCancelled, _retired);
            Assert.Empty(_spoken);
        }

        /// <summary>Codex, 136035d11: an ending already handed to speech and cut
        /// stays eligible for the arbiter's salvage unless its subject is retired;
        /// a newer attempt must never hear it.</summary>
        [Fact]
        public void A_new_attempt_retires_one_already_said()
        {
            var b = New();
            CancelledAndGone(b);
            Assert.True(b.SayCarriedAtLanding("the landing"));
            Assert.Contains(SpeechSubject.ConnectCancelled, b.Asserted);
            Assert.Empty(_retired);

            b.BeginAttempt(new object());
            Assert.Equal(new[] { SpeechSubject.ConnectCancelled }, _retired);
            Assert.DoesNotContain(SpeechSubject.ConnectCancelled, b.Asserted);

            b.BeginAttempt(new object());
            Assert.Single(_retired);   // retired once, not on every later attempt
        }

        [Fact]
        public void Control_an_attempt_with_nothing_ended_retires_nothing()
        {
            var b = New();
            b.BeginAttempt(new object());
            b.BeginAttempt(new object());
            b.DropCarried("a door");
            Assert.Empty(_retired);
            Assert.Empty(_spoken);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_door_drops_it_said_or_not(bool saidFirst)
        {
            var b = New();
            CancelledAndGone(b);
            if (saidFirst) b.SayCarriedAtLanding("the landing");
            b.DropCarried("a new connect flow began at its door");
            Assert.Equal(ConnectBriefing.CarriedEndingState.None, b.CarriedState);
            Assert.Contains(SpeechSubject.ConnectCancelled, _retired);
        }

        /// <summary>A radio that connects makes "cancelled" untrue.</summary>
        [Fact]
        public void A_connect_that_settles_drops_and_retires_it()
        {
            var b = New();
            CancelledAndGone(b);
            b.FlowBegan();
            b.RadioChosen();
            b.Settle("Connected to FLEX-8600, local network.", null);
            Assert.DoesNotContain(Cancelled, Texts);
            Assert.Equal(ConnectBriefing.CarriedEndingState.None, b.CarriedState);
            Assert.Contains(SpeechSubject.ConnectCancelled, _retired);
        }

        [Fact]
        public void The_newest_ending_of_the_attempt_replaces_one_still_waiting()
        {
            var b = New();
            var attempt = new object();
            b.BeginAttempt(attempt);
            Carry(b, attempt, "Connection attempt cancelled");
            Carry(b, attempt, "Connection attempt timed out");
            b.ConnectingWindowGone(attempt);
            b.SayCarriedAtLanding("the landing");
            Assert.Equal(new[] { "Connection attempt timed out" }, Texts);
        }

        // ------------------------------------------------------------------
        // The guarded landing
        // ------------------------------------------------------------------

        /// <summary>Codex, 136035d11: a finish posted to the shell while the
        /// Connecting window still holds the foreground must stand down, and
        /// must not move focus; the window's going says it, once.</summary>
        [Fact]
        public void The_finish_stands_down_while_the_Connecting_window_still_holds_the_foreground()
        {
            var b = New();
            var attempt = new object();
            b.BeginAttempt(attempt);
            Carry(b, attempt);
            int focusMoves = 0;
            bool LandFocus() { focusMoves++; return true; }
            var foreground = HomesFloor with { AnotherOwnWindowForeground = true };

            // The window is still up and holds the foreground.
            Assert.Equal(CarriedLanding.Result.Waiting, CarriedLanding.TrySay(b, () => foreground, LandFocus, "by the flow's landing"));
            // Reported gone, but its foreground has not passed to the shell yet.
            b.ConnectingWindowGone(attempt);
            Assert.Equal(CarriedLanding.Result.Waiting, CarriedLanding.TrySay(b, () => foreground, LandFocus, "once its window was gone"));
            Assert.Empty(_spoken);
            Assert.Equal(0, focusMoves);

            Assert.Equal(CarriedLanding.Result.Said, CarriedLanding.TrySay(b, () => HomesFloor, LandFocus, "once focus came back to Home"));
            Assert.Equal(new[] { Cancelled }, Texts);
            Assert.Equal(1, focusMoves);
            Assert.Equal(CarriedLanding.Result.Nothing, CarriedLanding.TrySay(b, () => HomesFloor, LandFocus, "a later landing"));
            Assert.Single(_spoken);
        }

        public static IEnumerable<object[]> NotHomesFloor() => new[]
        {
            new object[] { HomesFloor with { HomeWelcomed = false } },
            new object[] { HomesFloor with { FlowOpen = true } },
            new object[] { HomesFloor with { NoticeUp = true } },
            new object[] { HomesFloor with { AnotherOwnWindowForeground = true } },
        };

        [Theory]
        [MemberData(nameof(NotHomesFloor))]
        public void It_waits_while_anything_else_has_the_floor_and_moves_no_focus(CarriedLanding.Floor floor)
        {
            var b = New();
            CancelledAndGone(b);
            bool moved = false;
            Assert.Equal(CarriedLanding.Result.Waiting, CarriedLanding.TrySay(b, () => floor, () => moved = true, "test"));
            Assert.False(moved);
            Assert.Empty(_spoken);
            Assert.NotNull(CarriedLanding.WhyNotYet(ConnectBriefing.CarriedEndingState.Sayable, floor));
        }

        /// <summary>Said only once keyboard focus is in Home; until then it waits
        /// for focus to arrive (our own focus event), not for a delay.</summary>
        [Fact]
        public void It_waits_for_keyboard_focus_to_reach_Home()
        {
            var b = New();
            CancelledAndGone(b);
            Assert.Equal(CarriedLanding.Result.Waiting, CarriedLanding.TrySay(b, () => HomesFloor, () => false, "test"));
            Assert.Empty(_spoken);
            Assert.Equal(CarriedLanding.Result.Said, CarriedLanding.TrySay(b, () => HomesFloor, () => true, "test"));
            Assert.Equal(new[] { Cancelled }, Texts);
        }

        [Fact]
        public void Control_nothing_carried_reads_nothing_and_says_nothing()
        {
            var b = New();
            Assert.Equal(CarriedLanding.Result.Nothing, CarriedLanding.TrySay(b,
                () => throw new InvalidOperationException("the floor must not be read"),
                () => throw new InvalidOperationException("focus must not be moved"), "test"));
            Assert.Empty(_spoken);
        }

        /// <summary>The late-startup route: Home's arrival is held while the
        /// connect is in flight. The flow's finish says the sentence through the
        /// guarded landing and then releases the held arrival, so the sentence
        /// comes first; when the window's going is reported only after the
        /// finish, the arrival goes and the sentence follows it, said once, by
        /// the shell's handler for the window's going (as MainWindow wires it).</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_late_startup_cancel_with_a_held_arrival(bool windowGoneBeforeTheFinish)
        {
            var b = New();
            var floorNow = HomesFloor with { FlowOpen = true };   // the late-startup connect's flow is open
            b.CarriedLandable += () => CarriedLanding.TrySay(b, () => floorNow, () => true, "once its Connecting window was gone");
            var attempt = new object();
            b.BeginAttempt(attempt);
            b.FlowBegan();
            b.RadioChosen();
            Assert.False(b.RequestHomeArrival(Arrival, VerbosityLevel.Terse));   // held: the connect is in flight
            Carry(b, attempt);
            b.RadioGone();
            if (windowGoneBeforeTheFinish) b.ConnectingWindowGone(attempt);   // the flow is still open: it waits
            Assert.Empty(_spoken);

            // FinishConnectFlowQuiet's order: scope closed, the guarded landing, then the hold released.
            floorNow = HomesFloor;
            CarriedLanding.TrySay(b, () => floorNow, () => true, "by the flow's landing");
            b.FlowEndedWithoutRadio();

            if (windowGoneBeforeTheFinish)
            {
                Assert.Equal(new[] { Cancelled, Arrival }, Texts);
            }
            else
            {
                Assert.Equal(new[] { Arrival }, Texts);
                b.ConnectingWindowGone(attempt);
                Assert.Equal(new[] { Arrival, Cancelled }, Texts);
            }
            b.ConnectingWindowGone(attempt);
            Assert.Equal(1, Texts.Count(t => t == Cancelled));
        }

        // ------------------------------------------------------------------
        // The wiring, pinned in source
        // ------------------------------------------------------------------

        /// <summary>A connect's Connecting window hands the sentence on under its
        /// own attempt, after its cancel is decided, and does not say it; only a
        /// SmartLink account pass's window (no cancel callback) still says it.</summary>
        [Fact]
        public void The_connecting_window_carries_under_its_attempt_rather_than_says()
        {
            string cancel = Member(VbCode(Read("ConnectingForm.vb")), "Private Sub RequestCancel(announcement As String)", "\n    End Sub");
            int lost = cancel.IndexOf("If Not won Then", StringComparison.Ordinal);
            int branch = cancel.IndexOf("If _cancelCallback IsNot Nothing AndAlso _landingAttempt IsNot Nothing Then", lost, StringComparison.Ordinal);
            int carry = cancel.IndexOf("Radios.ConnectBriefing.Current.CarryToLanding(_landingAttempt, announcement, VerbosityLevel.Critical,", branch, StringComparison.Ordinal);
            int subject = cancel.IndexOf("Radios.Speech.SpeechSubject.ConnectCancelled)", carry, StringComparison.Ordinal);
            int otherwise = cancel.IndexOf("Else", carry, StringComparison.Ordinal);
            int speak = cancel.IndexOf("Radios.ScreenReaderOutput.Speak(announcement", StringComparison.Ordinal);
            int endIf = cancel.IndexOf("End If", otherwise, StringComparison.Ordinal);
            Assert.True(lost > 0 && branch > lost && carry > branch && subject > carry && otherwise > subject && speak > otherwise && endIf > speak,
                "a connect's window must carry the sentence under its attempt after its cancel is decided, and say it only when it is an account pass's");
            Assert.Single(cancel.Split("ScreenReaderOutput.Speak(announcement").Skip(1));
            Assert.Single(cancel.Split("CarryToLanding(").Skip(1));
        }

        /// <summary>The attempt begins before its window exists; the window is
        /// given its attempt before it can be shown; and its thread reports it
        /// gone only once its message loop has ended with the window destroyed.</summary>
        [Fact]
        public void A_connecting_window_belongs_to_its_attempt_and_its_thread_reports_it_gone()
        {
            string show = Member(VbCode(Read("globals.vb")), "Private Sub ShowConnectingFormOnOwnThread(", "\n    End Sub");
            int attempt = show.IndexOf("_connectAttempt = attempt", StringComparison.Ordinal);
            int begin = show.IndexOf("Radios.ConnectBriefing.Current.BeginAttempt(attempt)", StringComparison.Ordinal);
            int thread = show.IndexOf("_connectingFormThread = New Threading.Thread(", StringComparison.Ordinal);
            Assert.True(attempt > 0 && begin > attempt && thread > begin, "the attempt begins with the new window, before its thread");

            int made = show.IndexOf("form = New ConnectingForm(radioName, cancelCallback,", thread, StringComparison.Ordinal);
            int given = show.IndexOf("form.SetLandingAttempt(attempt)", made, StringComparison.Ordinal);
            int run = show.IndexOf("Application.Run(form)", made, StringComparison.Ordinal);
            Assert.True(made > 0 && given > made && run > given, "the window is given its attempt before its loop shows it");

            int fin = show.IndexOf("Finally", run, StringComparison.Ordinal);
            int destroyed = show.IndexOf("If form Is Nothing OrElse form.IsDisposed OrElse Not form.IsHandleCreated Then", fin, StringComparison.Ordinal);
            int gone = show.IndexOf("Radios.ConnectBriefing.Current.ConnectingWindowGone(attempt)", destroyed, StringComparison.Ordinal);
            int end = show.IndexOf("End Sub)", fin, StringComparison.Ordinal);
            Assert.True(fin > run && destroyed > fin && gone > destroyed && end > gone,
                "the window's own thread reports it gone after its loop ends, only when the window was destroyed");
            Assert.Single(show.Split("ConnectingWindowGone(").Skip(1));
            Assert.DoesNotContain("DropCarried(", show, StringComparison.Ordinal);
        }

        /// <summary>Every place the shell says it goes through the guarded landing;
        /// the shell never takes it from the briefing directly, and the backstop
        /// that skipped the foreground check is gone.</summary>
        [Fact]
        public void The_shell_says_it_only_through_the_guarded_landing()
        {
            string main = CsCode(Read(Path.Combine("JJFlexWpf", "MainWindow.xaml.cs")));
            string reminder = CsCode(Read(Path.Combine("JJFlexWpf", "MainWindow.CallsignReminder.cs")));
            foreach (string src in new[] { main, reminder })
            {
                Assert.DoesNotContain("SayCarriedAtLanding(", src, StringComparison.Ordinal);
                Assert.DoesNotContain("SayCarriedOnceTheFlowHasEnded", src, StringComparison.Ordinal);
            }

            string guarded = Member(main, "private bool SayCarriedAtConfirmedLanding(string by)", "\n    }");
            int trySay = guarded.IndexOf("Radios.CarriedLanding.TrySay(", StringComparison.Ordinal);
            int current = guarded.IndexOf("Radios.ConnectBriefing.Current,", trySay, StringComparison.Ordinal);
            int floor = guarded.IndexOf("new Radios.CarriedLanding.Floor(_homeWelcomed, _connectQuiet.IsQuiet,", current, StringComparison.Ordinal);
            int fg = guarded.IndexOf("_advisorySequenceActive, AnotherOwnWindowHasForeground())", floor, StringComparison.Ordinal);
            int focus = guarded.IndexOf("LandFocusInHomeForTheCarriedSentence,", fg, StringComparison.Ordinal);
            Assert.True(trySay > 0 && current > trySay && floor > current && fg > floor && focus > fg);

            string land = Member(main, "private bool LandFocusInHomeForTheCarriedSentence()", "\n    }");
            int escaped = land.IndexOf("if (!IsKeyboardFocusWithin)", StringComparison.Ordinal);
            int home = land.IndexOf("FocusHome();", escaped, StringComparison.Ordinal);
            int answer = land.IndexOf("return IsKeyboardFocusWithin;", home, StringComparison.Ordinal);
            Assert.True(escaped > 0 && home > escaped && answer > home, "focus is repaired as the return-to-app landing does, then checked");

            string end = Member(main, "internal void EndConnectFlowQuiet(string reason, bool door = false)", "\n    }");
            Assert.DoesNotContain("SayCarried", end, StringComparison.Ordinal);
        }

        /// <summary>The flow's finish says it after the scope closes and before
        /// the held arrival is released and the landing runs; the welcome says it
        /// after its focus grab and before the arrival; a notice's replay the same.</summary>
        [Fact]
        public void The_landings_say_it_after_their_focus_and_before_where_you_are()
        {
            string main = CsCode(Read(Path.Combine("JJFlexWpf", "MainWindow.xaml.cs")));

            string finish = Member(main, "private void FinishConnectFlowQuiet(", "\n    }");
            int close = finish.LastIndexOf("_connectQuiet.Close();", StringComparison.Ordinal);
            int say = finish.IndexOf("SayCarriedAtConfirmedLanding(\"by the flow's landing\");", StringComparison.Ordinal);
            int release = finish.IndexOf("Radios.ConnectBriefing.Current.FlowEndedWithoutRadio();", StringComparison.Ordinal);
            int run = finish.IndexOf("RunReturnToAppLanding(fromFailsafe ? QuietScopeRescueLead : null);", StringComparison.Ordinal);
            Assert.True(close > 0 && say > close && release > say && run > release,
                "the finish: scope closed, the guarded landing, the hold released, then the landing");

            string welcome = Member(main, "public void SpeakWelcome()", "\n    }");
            int welcomed = welcome.IndexOf("_homeWelcomed = true;", StringComparison.Ordinal);
            int grab = welcome.IndexOf("FocusHome();", StringComparison.Ordinal);
            int parked = welcome.IndexOf("if (reminderFirst) _pendingArrival = Arrive;", StringComparison.Ordinal);
            int sayW = welcome.IndexOf("SayCarriedAtConfirmedLanding(\"ahead of Home's arrival\");", parked, StringComparison.Ordinal);
            int arrive = welcome.IndexOf("Arrive();", sayW, StringComparison.Ordinal);
            Assert.True(welcomed >= 0 && grab > welcomed && parked > grab && sayW > parked && arrive > sayW,
                "the welcome: Home welcomed, focus, then the sentence, then the arrival (unless the reminder has the turn)");

            string replay = Member(CsCode(Read(Path.Combine("JJFlexWpf", "MainWindow.CallsignReminder.cs"))),
                "private void ReplayParkedBringUp()", "\n    }");
            int replayGrab = replay.IndexOf("FocusHome();", StringComparison.Ordinal);
            int replaySay = replay.IndexOf("SayCarriedAtConfirmedLanding(", StringComparison.Ordinal);
            int replayArrive = replay.IndexOf("if (_pendingArrival is { } arrive)", StringComparison.Ordinal);
            Assert.True(replayGrab > 0 && replaySay > replayGrab && replayArrive > replaySay);
        }

        /// <summary>The two events the shell waits on, and the door that makes an
        /// old ending history.</summary>
        [Fact]
        public void The_shell_waits_on_the_windows_going_and_on_focus_and_a_door_drops_it()
        {
            string main = CsCode(Read(Path.Combine("JJFlexWpf", "MainWindow.xaml.cs")));
            string ctor = Member(main, "public MainWindow()", "\n    }");
            int landable = ctor.IndexOf("Radios.ConnectBriefing.Current.CarriedLandable += () =>", StringComparison.Ordinal);
            int post = ctor.IndexOf("Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>", landable, StringComparison.Ordinal);
            int say = ctor.IndexOf("SayCarriedAtConfirmedLanding(", post, StringComparison.Ordinal);
            Assert.True(landable > 0 && post > landable && say > post, "the window's going is handed to the shell's thread, to the guarded landing");

            int focus = ctor.IndexOf("IsKeyboardFocusWithinChanged += (s, e) =>", StringComparison.Ordinal);
            int owed = ctor.IndexOf("if (e.NewValue is true && _carriedLandingOwed)", focus, StringComparison.Ordinal);
            int sayF = ctor.IndexOf("SayCarriedAtConfirmedLanding(", owed, StringComparison.Ordinal);
            Assert.True(focus > 0 && owed > focus && sayF > owed);

            string begin = Member(main, "internal void BeginConnectFlowQuiet(string reason, bool door = false)", "\n    }");
            int fresh = begin.IndexOf("if (kind == Radios.ConnectQuietScope.BeginKind.Fresh)", StringComparison.Ordinal);
            int drop = begin.IndexOf("if (door) Radios.ConnectBriefing.Current.DropCarried(", fresh, StringComparison.Ordinal);
            int otherwise = begin.IndexOf("else", fresh, StringComparison.Ordinal);
            Assert.True(fresh > 0 && drop > fresh && otherwise > drop, "only a fresh door drops it");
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
