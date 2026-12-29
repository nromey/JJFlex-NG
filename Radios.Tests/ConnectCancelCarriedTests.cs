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
    ///
    /// <para><b>Repair 3.</b> Codex's recheck of 6b6098303: the landing's
    /// foreground check was negative, so a late cancel's window-gone retry
    /// could pull an operator back from another program they had switched to;
    /// and a quick second door, which only extends the quiet scope, skipped the
    /// drop, while neither a door nor a settled connect retired the attempt.
    /// Now only the shell in front lets it be said, the landing never asks for
    /// the foreground, and every door retires the ending and the attempt.</para>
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

        private static readonly CarriedLanding.Floor HomesFloor = new(HomeWelcomed: true, FlowOpen: false, NoticeUp: false, Foreground: CarriedLanding.Front.Shell);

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

        /// <summary>#1550: with another program in front, Home's arrival waits and
        /// the return is one utterance; nothing waits when nothing is carried.</summary>
        [Fact]
        public void An_arrival_held_for_the_return_is_said_in_the_cancels_own_utterance()
        {
            var b = New();
            Assert.False(b.HoldArrivalForReturn("Home"), "nothing carried: the caller says it");
            Assert.True(b.GreetingStillWanted(() => false), "an ordinary start keeps its greeting wherever the operator is");

            CancelledAndGone(b);
            Assert.True(b.GreetingStillWanted(() => true), "cancelled with a window of ours in front: as before");
            Assert.False(b.GreetingStillWanted(() => false));
            Assert.True(b.HoldArrivalForReturn("Home"));
            Assert.Empty(_spoken);

            Assert.True(b.SayCarriedAtLanding("the return"));
            Assert.Equal(new[] { Cancelled + ". Home." }, Texts);
            Assert.Equal(SpeechSubject.ConnectCancelled, _spoken[0].Subject);
            Assert.False(b.GreetingStillWanted(() => true), "the greeting is over once the arrival has waited");
        }

        /// <summary>#1550: a new connect ends the waiting arrival with its ending.</summary>
        [Fact]
        public void A_new_door_drops_a_held_arrival_with_the_ending()
        {
            var b = New();
            CancelledAndGone(b);
            Assert.True(b.HoldArrivalForReturn("Home"));
            b.DropCarried("a new door");
            Assert.False(b.SayCarriedAtLanding("a later landing"));
            Assert.Empty(_spoken);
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
            CarriedLanding.BeginConnectFlow(new ConnectQuietScope(), b, door: true);
            Assert.Equal(ConnectBriefing.CarriedEndingState.None, b.CarriedState);
            Assert.Contains(SpeechSubject.ConnectCancelled, _retired);
        }

        /// <summary>Codex's first probe: a door retires the attempt, so its
        /// window, publishing late, is refused; before repair 3 it was accepted.</summary>
        [Fact]
        public void A_late_publication_after_a_door_is_refused()
        {
            var b = New();
            int raised = 0;
            b.CarriedLandable += () => raised++;
            var old = new object();
            b.BeginAttempt(old);
            CarriedLanding.BeginConnectFlow(new ConnectQuietScope(), b, door: true);

            Assert.False(Carry(b, old));
            b.ConnectingWindowGone(old);
            Assert.Equal(ConnectBriefing.CarriedEndingState.None, b.CarriedState);
            Assert.Equal(0, raised);
            Assert.Empty(_spoken);
        }

        [Fact]
        public void A_late_publication_after_a_settled_connect_is_refused()
        {
            var b = New();
            var old = new object();
            b.BeginAttempt(old);
            b.FlowBegan();
            b.RadioChosen();
            b.Settle("Connected to FLEX-8600, local network.", null);
            _spoken.Clear();

            Assert.False(Carry(b, old));
            Assert.Equal(ConnectBriefing.CarriedEndingState.None, b.CarriedState);
        }

        /// <summary>Codex's second probe: a door's end only POSTS the scope's
        /// finish, so a second door arriving first finds the scope open and
        /// merely extends it, and the posted finish (the flow's landing) no
        /// longer runs. That door must still retire the first attempt's
        /// ending; before repair 3 only a fresh scope did, and the ending stayed
        /// live for whatever landed next.</summary>
        [Fact]
        public void A_quick_second_door_that_only_extends_the_scope_still_retires_the_first_ending()
        {
            var b = New();
            var scope = new ConnectQuietScope();
            Assert.Equal(ConnectQuietScope.BeginKind.Fresh, CarriedLanding.BeginConnectFlow(scope, b, door: true));
            var first = new object();
            b.BeginAttempt(first);
            Assert.True(Carry(b, first));
            b.ConnectingWindowGone(first);
            Assert.Equal(ConnectQuietScope.EndDecision.FinishDue, scope.RequestEnd(door: true));
            int postedAt = scope.Generation;
            Assert.Equal(0, scope.DoorDepth);
            Assert.True(scope.IsQuiet, "positive control: the finish is posted, not run");

            // The second door, before the posted finish runs.
            Assert.Equal(ConnectQuietScope.BeginKind.Extended, CarriedLanding.BeginConnectFlow(scope, b, door: true));
            Assert.False(scope.ShouldRunPostedFinish(postedAt), "the first flow's finish no longer runs");

            Assert.Equal(ConnectBriefing.CarriedEndingState.None, b.CarriedState);
            Assert.Contains(SpeechSubject.ConnectCancelled, _retired);
            Assert.False(Carry(b, first));
            // The second picker is cancelled without a radio: its own finish has nothing to say.
            scope.RequestEnd(door: true);
            scope.Close();
            Assert.Equal(CarriedLanding.Result.Nothing, CarriedLanding.TrySay(b, () => HomesFloor, () => true, "by the second flow's landing"));
            Assert.Empty(_spoken);
        }

        /// <summary>Control: a begin that is not a door (a connect leg wiring its
        /// radio) drops nothing and retires no attempt.</summary>
        [Fact]
        public void Control_a_begin_that_is_not_a_door_keeps_the_ending_and_the_attempt()
        {
            var b = New();
            var scope = new ConnectQuietScope();
            var attempt = new object();
            b.BeginAttempt(attempt);
            CarriedLanding.BeginConnectFlow(scope, b, door: false);
            Assert.True(Carry(b, attempt));
            CarriedLanding.BeginConnectFlow(scope, b, door: false);
            Assert.Equal(ConnectBriefing.CarriedEndingState.WindowStillUp, b.CarriedState);
            Assert.Empty(_retired);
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
            var foreground = HomesFloor with { Foreground = CarriedLanding.Front.AnotherOwnWindow };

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

        /// <summary>By name, so that every row is listed before a run: a floor cannot be.</summary>
        private static Dictionary<string, CarriedLanding.Floor> OtherFloors() => new()
        {
            { "Home not welcomed yet", HomesFloor with { HomeWelcomed = false } },
            { "the connect flow open", HomesFloor with { FlowOpen = true } },
            { "a notice up", HomesFloor with { NoticeUp = true } },
            { "another window of ours in front", HomesFloor with { Foreground = CarriedLanding.Front.AnotherOwnWindow } },
            { "another program in front", HomesFloor with { Foreground = CarriedLanding.Front.Elsewhere } },
        };

        public static IEnumerable<object[]> NotHomesFloor() => OtherFloors().Keys.Select(who => new object[] { who });

        /// <summary>Codex's recheck of 6b6098303: after a late Escape on a slow
        /// Start, the operator Alt+Tabs to another program while the attempt
        /// unwinds, and the Connecting window rightly leaves that program in
        /// front. The window's going must then neither speak nor move focus
        /// (whose repair asked for the foreground); the sentence waits for the
        /// operator's return to Home's window, and is said once then.</summary>
        [Fact]
        public void An_operator_who_went_to_another_program_is_left_there_and_hears_it_on_return()
        {
            var b = New();
            var front = CarriedLanding.Front.Elsewhere;
            int focusMoves = 0;
            bool LandFocus() { focusMoves++; return true; }
            var results = new List<CarriedLanding.Result>();
            b.CarriedLandable += () => results.Add(CarriedLanding.TrySay(b, () => HomesFloor with { Foreground = front }, LandFocus, "once its Connecting window was gone"));

            CancelledAndGone(b);   // the window's going retries the landing
            Assert.Equal(new[] { CarriedLanding.Result.Waiting }, results);
            Assert.Equal(0, focusMoves);
            Assert.Empty(_spoken);
            // Focus events while the operator is elsewhere change nothing.
            Assert.Equal(CarriedLanding.Result.Waiting, CarriedLanding.TrySay(b, () => HomesFloor with { Foreground = front }, LandFocus, "focus"));
            Assert.Equal(0, focusMoves);

            front = CarriedLanding.Front.Shell;   // the operator comes back to Home's window
            Assert.Equal(CarriedLanding.Result.Said, CarriedLanding.TrySay(b, () => HomesFloor with { Foreground = front }, LandFocus, "once Home's window came back to the front"));
            Assert.Equal(new[] { Cancelled }, Texts);
            Assert.Equal(1, focusMoves);
        }

        private sealed class Removal : IDisposable
        {
            private readonly Action _remove;
            public Removal(Action remove) => _remove = remove;
            public void Dispose() => _remove();
        }

        /// <summary>
        /// A foreground watch on fakes: the event listener, the sampling timer and
        /// the foreground itself are all in the test's hands, and the landing is
        /// the real guarded one, armed and disarmed as SayCarriedAtConfirmedLanding
        /// does.
        /// </summary>
        private sealed class WatchRig
        {
            public static readonly IntPtr Shell = new(0x1609C0), Notepad = new(0x2A0B1C), Explorer = new(0x3C0D2E);
            public IntPtr Foreground = Notepad;
            public Action<IntPtr>? Listener;
            public Action? Tick;
            public int Installs, Removals, PollStarts, PollStops;
            public readonly List<CarriedLanding.Result> Results = new();
            public readonly ForegroundReturnWatch Watch;
            /// <summary>Retries posted to the shell's thread and not yet run, when <see cref="Post"/> is set.</summary>
            public readonly Queue<Action> Posted = new();
            public bool Post;
            /// <summary>Runs between the landing's floor read and the watch's arming.</summary>
            public Action? BetweenReadAndArm;
            private readonly ConnectBriefing _b;

            public WatchRig(ConnectBriefing b)
            {
                _b = b;
                Watch = new ForegroundReturnWatch(
                    l => { Installs++; Listener = l; return new Removal(() => { Removals++; Listener = null; }); },
                    t => { PollStarts++; Tick = t; return new Removal(() => { PollStops++; Tick = null; }); },
                    () => Foreground,
                    w => w == Shell,
                    () =>
                    {
                        if (Post) Posted.Enqueue(() => Landing("once Home's window had the foreground back"));
                        else Landing("once Home's window had the foreground back");
                    });
                Watch.Follow(b, a => a());   // the owner thread is this one
            }

            /// <summary>As MainWindow.SayCarriedAtConfirmedLanding does, closing gate first.</summary>
            public CarriedLanding.Result Landing(string by)
            {
                if (Watch.Closed) { Results.Add(CarriedLanding.Result.Nothing); return CarriedLanding.Result.Nothing; }
                var r = CarriedLanding.TrySay(_b,
                    () => HomesFloor with { Foreground = Foreground == Shell ? CarriedLanding.Front.Shell : CarriedLanding.Front.Elsewhere },
                    () => true, by);
                Results.Add(r);
                BetweenReadAndArm?.Invoke();
                if (r == CarriedLanding.Result.Waiting) Watch.Arm(); else Watch.Disarm();
                return r;
            }

            public void RunPosted() { while (Posted.Count > 0) Posted.Dequeue()(); }

            public void AssertStopped()
            {
                Assert.False(Watch.Armed);
                Assert.Equal(PollStarts, PollStops);
                Assert.Equal(Installs, Removals);
                Assert.Null(Tick);
                Assert.Null(Listener);
            }
        }

        /// <summary>
        /// The harness bench at the repair 4 merge (6b26e2bab), as it happened:
        /// a startup cancel, the operator in Notepad; Home's welcome waits and the
        /// watch arms; the shell is then activated inside its own thread while
        /// Notepad is still in front, and its WM_ACTIVATE, its focus event AND the
        /// system's foreground event all fire then, so all three retries wait;
        /// when the foreground really comes back, NONE of them fires (NVDA, which
        /// follows the same foreground event, said nothing either). Only the
        /// sampling sees the return, and the sentence is said then, once.
        /// Repair 4 stopped at the third step and the sentence stayed owed.
        /// </summary>
        [Fact]
        public void Activated_in_the_background_then_the_foreground_arriving_with_no_event_is_seen_by_the_sampling()
        {
            var b = New();
            var rig = new WatchRig(b);
            CancelledAndGone(b);

            rig.Landing("ahead of Home's arrival");                 // the welcome, operator in Notepad
            Assert.True(rig.Watch.Armed);
            Assert.Equal(1, rig.PollStarts);
            Assert.Equal(1, rig.Installs);

            // The background activation: three retries, Notepad still in front.
            rig.Landing("once Home's window came back to the front");   // WM_ACTIVATE
            rig.Landing("once keyboard focus came back to Home");       // the focus event
            rig.Listener!(WatchRig.Shell);                               // the foreground event, misfiring
            Assert.Equal(4, rig.Results.Count);
            Assert.All(rig.Results, r => Assert.Equal(CarriedLanding.Result.Waiting, r));
            Assert.Equal(1, rig.PollStarts);                            // sampling once, not once per retry

            for (int i = 0; i < 30; i++) rig.Tick!();                    // eight seconds in Notepad
            rig.Foreground = WatchRig.Explorer; rig.Tick!();             // a program switch
            Assert.Equal(4, rig.Results.Count);
            Assert.Empty(_spoken);

            rig.Foreground = WatchRig.Shell;                             // the real return: no event at all
            rig.Tick!();
            Assert.Equal(CarriedLanding.Result.Said, rig.Results[^1]);
            Assert.Equal(new[] { Cancelled }, Texts);
            Assert.False(rig.Watch.Armed);
            Assert.Equal(1, rig.PollStops);
            Assert.Equal(1, rig.Removals);
            Assert.Null(rig.Tick);
        }

        /// <summary>The event, when it does come with the shell really in front,
        /// is still the fast path.</summary>
        [Fact]
        public void The_foreground_event_is_still_a_fast_path()
        {
            var b = New();
            var rig = new WatchRig(b);
            CancelledAndGone(b);
            rig.Landing("ahead of Home's arrival");
            rig.Listener!(WatchRig.Notepad);
            Assert.Single(rig.Results);
            rig.Foreground = WatchRig.Shell;
            rig.Listener!(WatchRig.Shell);
            Assert.Equal(new[] { Cancelled }, Texts);
            Assert.False(rig.Watch.Armed);
        }

        /// <summary>The sampling retries on the EDGE only: a shell that stays in
        /// front while the sentence waits for something else is not retried four
        /// times a second; leaving and coming back is one retry.</summary>
        [Fact]
        public void The_sampling_retries_only_when_Home_comes_to_the_front()
        {
            int retries = 0;
            IntPtr fg = WatchRig.Shell;
            Action? tick = null;
            var watch = new ForegroundReturnWatch(
                l => null,                                              // no event at all: the sampling alone
                t => { tick = t; return new Removal(() => tick = null); },
                () => fg, w => w == WatchRig.Shell, () => retries++);
            watch.Arm();                                                // armed with Home already in front
            for (int i = 0; i < 10; i++) tick!();
            Assert.Equal(1, retries);                                   // the first sample counts (repair 6), then quiet
            fg = WatchRig.Notepad; tick!(); tick!();
            Assert.Equal(1, retries);
            fg = WatchRig.Shell; tick!(); tick!(); tick!();
            Assert.Equal(2, retries);
            fg = IntPtr.Zero; tick!();                                  // a hand-over in progress
            fg = WatchRig.Shell; tick!();
            Assert.Equal(3, retries);
            watch.Disarm();
            Assert.Null(tick);
        }

        /// <summary>A sentence a door dropped while the watch listened: the watch
        /// stops at once (repair 6; it used to wait for the next return), and a
        /// return afterwards says nothing.</summary>
        [Fact]
        public void A_sentence_dropped_while_listening_stops_the_watch_at_once()
        {
            var b = New();
            var rig = new WatchRig(b);
            CancelledAndGone(b);
            rig.Landing("ahead of Home's arrival");
            Assert.True(rig.Watch.Armed);
            CarriedLanding.BeginConnectFlow(new ConnectQuietScope(), b, door: true);
            rig.AssertStopped();                                         // at once: no sample, no return needed (repair 6)
            rig.Foreground = WatchRig.Shell;
            Assert.Null(rig.Tick);
            Assert.Empty(_spoken);
        }

        /// <summary>
        /// Codex's recheck of 259907a88: the watch outlived its sentence. Every
        /// way the carried ending stops existing other than being said now stops
        /// the listener and the timer at once, with the operator still in
        /// Notepad and no foreground change at all: a door, a new attempt, a
        /// settled connect, and a successful next connect (a new attempt, then
        /// its settle).
        /// </summary>
        [Theory]
        [InlineData("door")]
        [InlineData("attempt")]
        [InlineData("settle")]
        [InlineData("next connect")]
        public void Every_way_the_sentence_ends_stops_the_watch_at_once_with_no_return(string route)
        {
            var b = New();
            var rig = new WatchRig(b);
            CancelledAndGone(b);
            rig.Landing("ahead of Home's arrival");                     // the operator is in Notepad
            Assert.True(rig.Watch.Armed);
            for (int i = 0; i < 5; i++) rig.Tick!();

            switch (route)
            {
                case "door": CarriedLanding.BeginConnectFlow(new ConnectQuietScope(), b, door: true); break;
                case "attempt": b.BeginAttempt(new object()); break;
                case "settle": b.RadioChosen(); b.Settle("Connected to FLEX-8600, local network.", null); break;
                case "next connect": b.BeginAttempt(new object()); b.RadioChosen(); b.Settle("Connected to FLEX-8600, local network.", null); break;
            }

            Assert.Equal(ConnectBriefing.CarriedEndingState.None, b.CarriedState);
            rig.AssertStopped();
            Assert.DoesNotContain(Cancelled, Texts);
            rig.Foreground = WatchRig.Shell;                            // and a later return finds nothing armed
            rig.Listener?.Invoke(WatchRig.Shell);
            Assert.DoesNotContain(Cancelled, Texts);
            Assert.Equal(1, rig.PollStarts);
        }

        /// <summary>A newer attempt's sentence carried before the stop runs on
        /// the shell's thread keeps the watch: it stops only when nothing is
        /// carried by then.</summary>
        [Fact]
        public void A_stop_that_runs_after_a_newer_sentence_was_carried_keeps_the_watch()
        {
            var b = New();
            var stops = new Queue<Action>();
            int retries = 0;
            Action? tick = null;
            var watch = new ForegroundReturnWatch(
                l => null,
                t => { tick = t; return new Removal(() => tick = null); },
                () => WatchRig.Notepad, w => w == WatchRig.Shell, () => retries++);
            watch.Follow(b, stops.Enqueue);                             // posted, as from another thread
            CancelledAndGone(b);
            watch.Arm();
            var newer = new object();
            b.BeginAttempt(newer);                                      // the old one ends; the stop is posted
            Assert.True(Carry(b, newer));                               // and a newer sentence is carried first
            while (stops.Count > 0) stops.Dequeue()();
            Assert.True(watch.Armed);
            Assert.NotNull(tick);
        }

        /// <summary>
        /// Codex's recheck of 259907a88, the narrow one: the landing reads the
        /// foreground (Notepad) and waits, and the operator is back in Home
        /// before the watch's first sample, with no event at all. The first
        /// sample counts, so the sentence is said, once.
        /// </summary>
        [Fact]
        public void A_return_between_the_landings_read_and_the_arming_is_not_lost()
        {
            var b = New();
            var rig = new WatchRig(b);
            CancelledAndGone(b);
            rig.BetweenReadAndArm = () => rig.Foreground = WatchRig.Shell;
            Assert.Equal(CarriedLanding.Result.Waiting, rig.Landing("ahead of Home's arrival"));
            rig.BetweenReadAndArm = null;
            Assert.True(rig.Watch.Armed);
            Assert.Empty(_spoken);

            rig.Tick!();
            Assert.Equal(new[] { Cancelled }, Texts);
            rig.AssertStopped();
        }

        /// <summary>
        /// Shutdown with a retry already posted: the watch is closed, the posted
        /// retry runs afterwards and neither says the sentence nor starts the
        /// watch again, and nothing later can arm it.
        /// </summary>
        [Fact]
        public void Shutdown_with_a_retry_already_posted_says_nothing_and_never_watches_again()
        {
            var b = New();
            var rig = new WatchRig(b) { Post = true };
            CancelledAndGone(b);
            rig.Landing("ahead of Home's arrival");
            Assert.True(rig.Watch.Armed);
            rig.Foreground = WatchRig.Shell;
            rig.Tick!();                                                 // the return is seen; the retry is posted
            Assert.Single(rig.Posted);

            rig.Watch.Close();                                           // the shutdown is accepted
            rig.AssertStopped();
            rig.RunPosted();                                             // the posted retry runs during teardown
            Assert.Empty(_spoken);
            Assert.False(rig.Watch.Armed);
            Assert.Equal(1, rig.PollStarts);

            rig.Watch.Arm();                                             // and nothing can start it again
            Assert.False(rig.Watch.Armed);
            Assert.Equal(1, rig.PollStarts);
            b.BeginAttempt(new object());                                // nor does it follow the briefing any more
            Assert.True(rig.Watch.Closed);
        }

        [Fact]
        public void Control_an_unarmed_watch_ignores_the_foreground_and_samples_nothing()
        {
            int retries = 0, reads = 0;
            Action<IntPtr>? listener = null;
            Action? tick = null;
            var watch = new ForegroundReturnWatch(
                l => { listener = l; return new Removal(() => { }); },
                t => { tick = t; return new Removal(() => { }); },
                () => { reads++; return WatchRig.Notepad; },
                w => w == WatchRig.Shell, () => retries++);
            watch.ForegroundChanged(WatchRig.Shell);
            watch.Poll();
            Assert.Equal(0, retries);
            Assert.Equal(0, reads);
            Assert.Null(tick);                                          // no timer before a sentence is owed
            watch.Arm();
            listener!(WatchRig.Shell);
            Assert.Equal(1, retries);
            watch.Disarm();
            listener(WatchRig.Shell);
            tick!();
            Assert.Equal(1, retries);
        }

        /// <summary>The real listener installs and removes: EVENT_SYSTEM_FOREGROUND,
        /// out of context. No window is made and the foreground is not touched;
        /// this thread pumps no messages, so no callback can arrive here.</summary>
        [Fact]
        public void The_system_foreground_listener_installs_and_removes()
        {
            Assert.Equal(System.Threading.ApartmentState.MTA, System.Threading.Thread.CurrentThread.GetApartmentState());
            var hook = ForegroundReturnWatch.InstallSystemForegroundHook(_ => { });
            Assert.NotNull(hook);
            hook!.Dispose();
            hook.Dispose();   // twice is harmless
        }

        /// <summary>Codex's recheck of 70de5510d: the floor was read once, before
        /// the focus repair. An operator who switches away in that sliver must
        /// not hear it in the other program: the floor is read again just
        /// before the take.</summary>
        [Fact]
        public void A_switch_away_between_the_focus_repair_and_the_take_is_caught()
        {
            var b = New();
            CancelledAndGone(b);
            var front = CarriedLanding.Front.Shell;
            int reads = 0;
            CarriedLanding.Floor Floor() { reads++; return HomesFloor with { Foreground = front }; }
            bool LandFocus() { front = CarriedLanding.Front.Elsewhere; return true; }   // the switch lands here

            Assert.Equal(CarriedLanding.Result.Waiting, CarriedLanding.TrySay(b, Floor, LandFocus, "test"));
            Assert.Equal(2, reads);
            Assert.Empty(_spoken);
            Assert.True(b.IsCarrying);
        }

        /// <summary>No window in front at all (a hand-over in progress) is not the
        /// shell's foreground either.</summary>
        [Fact]
        public void Only_the_shell_in_front_lets_it_be_said()
        {
            foreach (CarriedLanding.Front f in Enum.GetValues(typeof(CarriedLanding.Front)))
            {
                string? why = CarriedLanding.WhyNotYet(ConnectBriefing.CarriedEndingState.Sayable, HomesFloor with { Foreground = f });
                Assert.Equal(f == CarriedLanding.Front.Shell, why == null);
            }
        }

        [Theory]
        [MemberData(nameof(NotHomesFloor))]
        public void It_waits_while_anything_else_has_the_floor_and_moves_no_focus(string who)
        {
            CarriedLanding.Floor floor = OtherFloors()[who];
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
            int fg = guarded.IndexOf("_advisorySequenceActive, ForegroundForTheCarriedSentence())", floor, StringComparison.Ordinal);
            int focus = guarded.IndexOf("LandFocusInHomeForTheCarriedSentence,", fg, StringComparison.Ordinal);
            Assert.True(trySay > 0 && current > trySay && floor > current && fg > floor && focus > fg);

            string land = Member(main, "private bool LandFocusInHomeForTheCarriedSentence()", "\n    }");
            int escaped = land.IndexOf("if (!IsKeyboardFocusWithin)", StringComparison.Ordinal);
            int home = land.IndexOf("FocusHome();", escaped, StringComparison.Ordinal);
            int answer = land.IndexOf("return IsKeyboardFocusWithin;", home, StringComparison.Ordinal);
            Assert.True(escaped > 0 && home > escaped && answer > home, "focus is moved into Home, then checked");
            Assert.DoesNotContain("EnsureForeground", land, StringComparison.Ordinal);   // repair 3: never asks for the foreground

            // Positive: only the shell's own handle in front is Shell.
            string front = Member(main, "private Radios.CarriedLanding.Front ForegroundForTheCarriedSentence()", "\n    }");
            int zero = front.IndexOf("if (fg == IntPtr.Zero || shell == IntPtr.Zero) return Radios.CarriedLanding.Front.Elsewhere;", StringComparison.Ordinal);
            int shellIs = front.IndexOf("if (fg == shell) return Radios.CarriedLanding.Front.Shell;", zero, StringComparison.Ordinal);
            int own = front.IndexOf("? Radios.CarriedLanding.Front.AnotherOwnWindow", shellIs, StringComparison.Ordinal);
            int other = front.IndexOf(": Radios.CarriedLanding.Front.Elsewhere;", own, StringComparison.Ordinal);
            Assert.True(zero > 0 && shellIs > zero && own > shellIs && other > own);
            Assert.Single(front.Split("Front.Shell").Skip(1));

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

        /// <summary>The three events the shell waits on, and the door that makes
        /// an old ending history.</summary>
        [Fact]
        public void The_shell_waits_on_the_windows_going_focus_and_its_return_to_the_front_and_a_door_drops_it()
        {
            string main = CsCode(Read(Path.Combine("JJFlexWpf", "MainWindow.xaml.cs")));
            string ctor = Member(main, "public MainWindow()", "\n    }");
            int landable = ctor.IndexOf("Radios.ConnectBriefing.Current.CarriedLandable += () =>", StringComparison.Ordinal);
            int post = ctor.IndexOf("Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>", landable, StringComparison.Ordinal);
            int say = ctor.IndexOf("SayCarriedAtConfirmedLanding(", post, StringComparison.Ordinal);
            Assert.True(landable > 0 && post > landable && say > post, "the window's going is handed to the shell's thread, to the guarded landing");

            int focus = ctor.IndexOf("IsKeyboardFocusWithinChanged += (s, e) =>", StringComparison.Ordinal);
            int owed = ctor.IndexOf("if (e.NewValue is true && CarriedLandingOwed)", focus, StringComparison.Ordinal);
            int sayF = ctor.IndexOf("SayCarriedAtConfirmedLanding(", owed, StringComparison.Ordinal);
            Assert.True(focus > 0 && owed > focus && sayF > owed);

            string came = Member(main, "public void ShellCameToTheFront()", "\n    }");
            int owedFront = came.IndexOf("if (!CarriedLandingOwed) return;", StringComparison.Ordinal);
            int postFront = came.IndexOf("Dispatcher.BeginInvoke(DispatcherPriority.Background,", owedFront, StringComparison.Ordinal);
            int sayFront = came.IndexOf("SayCarriedAtConfirmedLanding(", postFront, StringComparison.Ordinal);
            Assert.True(owedFront > 0 && postFront > owedFront && sayFront > postFront);

            string bridge = VbCode(Read("BridgeForm.vb"));
            string wndProc = Member(bridge, "Protected Overrides Sub WndProc(ByRef m As Message)", "\n    End Sub");
            int activate = wndProc.IndexOf("If m.Msg = WM_ACTIVATE AndAlso (m.WParam.ToInt64() And &HFFFF) <> WA_INACTIVE Then", StringComparison.Ordinal);
            int route = wndProc.IndexOf("RouteFocusStraightToWpf()", activate, StringComparison.Ordinal);
            int hook = wndProc.IndexOf("Me.BeginInvoke(Sub() WpfContent.ShellCameToTheFront())", route, StringComparison.Ordinal);
            int appMsg = wndProc.IndexOf("WM_ACTIVATEAPP", activate, StringComparison.Ordinal);
            Assert.True(activate > 0 && route > activate && hook > route && appMsg > hook, "the shell's activation retries an owed sentence");

            // Repair 4: the foreground watch, built with the real listener, retrying the guarded landing.
            int watchAt = ctor.IndexOf("_foregroundReturn = new Radios.ForegroundReturnWatch(", StringComparison.Ordinal);
            int real = ctor.IndexOf("Radios.ForegroundReturnWatch.InstallSystemForegroundHook,", watchAt, StringComparison.Ordinal);
            int sampling = ctor.IndexOf("StartForegroundSampling,", real, StringComparison.Ordinal);
            int read = ctor.IndexOf("ForegroundProbe.GetForegroundWindow,", sampling, StringComparison.Ordinal);
            int isShell = ctor.IndexOf("IsShellWindow,", read, StringComparison.Ordinal);
            Assert.True(sampling > real && read > sampling, "the watch samples the real foreground");
            string startSampling = Member(main, "private IDisposable StartForegroundSampling(Action sample)", "\n    }");
            Assert.Contains("Interval = TimeSpan.FromMilliseconds(Radios.ForegroundReturnWatch.PollMs)", startSampling, StringComparison.Ordinal);
            Assert.Contains("timer.Tick += (s, e) => sample();", startSampling, StringComparison.Ordinal);
            Assert.Contains("return Radios.ForegroundReturnWatch.OnDispose(timer.Stop);", startSampling, StringComparison.Ordinal);
            int sayWatch = ctor.IndexOf("SayCarriedAtConfirmedLanding(\"once Home's window had the foreground back\")", isShell, StringComparison.Ordinal);
            Assert.True(watchAt > 0 && real > watchAt && isShell > real && sayWatch > isShell);
            string guardedLanding = Member(main, "private bool SayCarriedAtConfirmedLanding(string by)", "\n    }");
            int closedGate = guardedLanding.IndexOf("if (_carriedLandingClosed) return false;", StringComparison.Ordinal);
            int trySay = guardedLanding.IndexOf("Radios.CarriedLanding.TrySay(", StringComparison.Ordinal);
            int arm = guardedLanding.IndexOf("if (result == Radios.CarriedLanding.Result.Waiting) _foregroundReturn?.Arm();", trySay, StringComparison.Ordinal);
            int disarm = guardedLanding.IndexOf("else _foregroundReturn?.Disarm();", arm, StringComparison.Ordinal);
            Assert.True(closedGate >= 0 && trySay > closedGate, "a closing shell says and arms nothing, before any landing check (repair 6)");
            Assert.True(trySay > 0 && arm > trySay && disarm > arm, "listening exactly while a sentence is owed");
            Assert.Contains("private bool CarriedLandingOwed => _foregroundReturn?.Armed == true;", main, StringComparison.Ordinal);
            Assert.DoesNotContain("private bool _carriedLandingOwed", main, StringComparison.Ordinal);   // one truth, not a copy

            // Repair 6: the watch follows the briefing, on this thread, and closes with the application.
            int follow = ctor.IndexOf("_foregroundReturn.Follow(Radios.ConnectBriefing.Current, RunOnThisThread);", watchAt, StringComparison.Ordinal);
            Assert.True(follow > watchAt, "the watch stops when the sentence ends by any route");
            string onThread = Member(main, "private void RunOnThisThread(Action action)", "\n    }");
            Assert.Contains("if (Dispatcher.CheckAccess()) action();", onThread, StringComparison.Ordinal);
            Assert.Contains("else Dispatcher.BeginInvoke(DispatcherPriority.Normal, action);", onThread, StringComparison.Ordinal);
            string closeLanding = Member(main, "public void CloseCarriedLanding(string why)", "\n    }");
            int once = closeLanding.IndexOf("if (_carriedLandingClosed) return;", StringComparison.Ordinal);
            int mark = closeLanding.IndexOf("_carriedLandingClosed = true;", once, StringComparison.Ordinal);
            int closeWatch = closeLanding.IndexOf("_foregroundReturn?.Close();", mark, StringComparison.Ordinal);
            Assert.True(once >= 0 && mark > once && closeWatch > mark);
            string shutdown = Member(main, "public bool RequestShutdown()", "\n    }");
            int accepted = shutdown.IndexOf("_isClosing = true;", StringComparison.Ordinal);
            int closeAtShutdown = shutdown.IndexOf("CloseCarriedLanding(", accepted, StringComparison.Ordinal);
            Assert.True(accepted > 0 && closeAtShutdown > accepted, "closed once the shutdown is accepted, not before");
            string formClosing = Member(bridge, "Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)", "\n    End Sub");
            int refused = formClosing.IndexOf("e.Cancel = True", StringComparison.Ordinal);
            int closeAtForm = formClosing.IndexOf("WpfContent.CloseCarriedLanding(", StringComparison.Ordinal);
            Assert.True(refused > 0 && closeAtForm > refused, "the shell's accepted close also closes it");
            string shellWindow = Member(main, "private bool IsShellWindow(IntPtr window)", "\n    }");
            Assert.Contains("ForegroundProbe.GetAncestor(window, ForegroundProbe.GA_ROOT) == shell", shellWindow, StringComparison.Ordinal);
            string watchSrc = CsCode(Read(Path.Combine("Radios", "ForegroundReturnWatch.cs")));
            Assert.Contains("private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;", watchSrc, StringComparison.Ordinal);
            Assert.Contains("SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT)", watchSrc, StringComparison.Ordinal);
            Assert.DoesNotContain("SKIPOWNPROCESS", watchSrc, StringComparison.Ordinal);   // the return to OUR window is the event
            Assert.Contains("if (UnhookWinEvent(handle)) return;", watchSrc, StringComparison.Ordinal);   // a failed removal is traced, and its delegate kept alive
            Assert.Contains("lock (s_unremoved) s_unremoved.Add(this);", watchSrc, StringComparison.Ordinal);

            // The briefing raises the end of a carried ending from the one place it is cleared.
            string briefingSrc = CsCode(Read(Path.Combine("Radios", "ConnectBriefing.cs")));
            Assert.Equal(1, Count(briefingSrc, "_carried = null;"));
            Assert.Equal(1, Count(briefingSrc, "RaiseCarriedEndedLocked();"));
            string take = Member(briefingSrc, "private CarriedEnding? TakeCarriedLocked()", "\n        }");
            Assert.Contains("if (carried != null) RaiseCarriedEndedLocked();", take, StringComparison.Ordinal);

            // The door: every begin goes through the one helper the behaviour tests drive.
            string begin = Member(main, "internal void BeginConnectFlowQuiet(string reason, bool door = false)", "\n    }");
            Assert.Contains("var kind = Radios.CarriedLanding.BeginConnectFlow(_connectQuiet, Radios.ConnectBriefing.Current, door);", begin, StringComparison.Ordinal);
            Assert.DoesNotContain("DropCarried(", begin, StringComparison.Ordinal);
            Assert.DoesNotContain("_connectQuiet.Begin(", main, StringComparison.Ordinal);
        }

        // ------------------------------------------------------------------

        private static int Count(string text, string what)
        {
            int n = 0;
            for (int at = text.IndexOf(what, StringComparison.Ordinal); at >= 0; at = text.IndexOf(what, at + what.Length, StringComparison.Ordinal)) n++;
            return n;
        }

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
