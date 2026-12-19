using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// After Escape cancels a connect, the foreground goes to JJ Flexible's own
    /// window and not to the window behind it. On the bench (2026-12-17 21:57:40)
    /// the Escape came 3 ms after the Connecting window appeared, on the route
    /// where the shell is shown mid-connect. The window's own 250 ms close ran
    /// before the shell adopted it (the adoption comes about 750 ms in), so it
    /// closed with no owner, handed the foreground to nobody, and the trace held
    /// none of the hand-over lines every successful connect that evening wrote.
    /// </summary>
    public class ConnectingCancelCloseTests
    {
        [Fact]
        public void A_cancelled_window_whose_owner_is_still_coming_waits_for_it()
        {
            Assert.False(ConnectingCancelClose.CloseNow(ownerExpected: true, owned: false, msSinceCancel: ConnectingCancelClose.FirstLookMs));
            Assert.False(ConnectingCancelClose.CloseNow(ownerExpected: true, owned: false, msSinceCancel: 760));
            Assert.True(ConnectingCancelClose.CloseNow(ownerExpected: true, owned: true, msSinceCancel: 760));
        }

        [Fact]
        public void Control_a_window_with_an_owner_or_none_coming_closes_at_the_first_look()
        {
            Assert.True(ConnectingCancelClose.CloseNow(ownerExpected: false, owned: true, msSinceCancel: ConnectingCancelClose.FirstLookMs));
            // The SmartLink pass window: no connect behind it, and maybe no picker to own it.
            Assert.True(ConnectingCancelClose.CloseNow(ownerExpected: false, owned: false, msSinceCancel: ConnectingCancelClose.FirstLookMs));
        }

        [Fact]
        public void A_window_nobody_adopts_still_closes_at_the_ceiling()
        {
            Assert.False(ConnectingCancelClose.CloseNow(true, false, ConnectingCancelClose.OwnerWaitCeilingMs - 1));
            Assert.True(ConnectingCancelClose.CloseNow(true, false, ConnectingCancelClose.OwnerWaitCeilingMs));
            // The ceiling has to sit past the adoption: shell shown about 250 ms
            // after the window, then a 500 ms settle before the adoption.
            Assert.True(ConnectingCancelClose.OwnerWaitCeilingMs >= 1500);
            Assert.True(ConnectingCancelClose.RecheckMs < ConnectingCancelClose.FirstLookMs);
        }

        [Fact]
        public void The_window_asks_the_rule_before_it_closes_and_says_when_it_has_no_owner()
        {
            string form = File.ReadAllText(Path.Combine(CaptureMeterSetTests.RepoRoot(), "ConnectingForm.vb")).Replace("\r\n", "\n");

            string cancel = Member(form, "Private Sub RequestCancel(announcement As String)");
            int ask = cancel.IndexOf("Radios.ConnectingCancelClose.CloseNow(_ownerExpected, owned, waited, _routeClosesIt)", StringComparison.Ordinal);
            int close = cancel.IndexOf("Try : Close() : Catch : End Try", StringComparison.Ordinal);
            Assert.True(ask > 0 && close > ask, "the cancel's close no longer asks whether the window's owner has arrived");
            Assert.Contains("owned = _ownerHandle <> IntPtr.Zero AndAlso IsWindowVisible(_ownerHandle)", cancel, StringComparison.Ordinal);

            // Expected only for a connect's window created with no owner, worked
            // out by the rule's own OwnerExpected (repair 2), so the tests below
            // feed CloseNow exactly what the constructor does.
            Assert.Contains("_ownerExpected = Radios.ConnectingCancelClose.OwnerExpected(ownerHandle <> IntPtr.Zero, cancelCallback IsNot Nothing)",
                            Code(form), StringComparison.Ordinal);
            Assert.Equal(1, Regex.Matches(Code(form), @"_ownerExpected\s*=").Count);

            // An unowned close is said, not silent: its silence is what hid this on the bench.
            string hand = Member(form, "Private Sub HandForegroundToOwner()");
            Assert.Contains("closing with no owner", hand, StringComparison.Ordinal);
            Assert.DoesNotContain("If _ownerHandle = IntPtr.Zero OrElse Not IsHandleCreated Then Return", hand, StringComparison.Ordinal);
        }

        // ── Repair 1: startup auto-connect and its Try Again ────────────────
        //
        // These routes raise the Connecting window before the shell is shown
        // and used to close it plainly when the walk ended, so an operator's
        // cancel destroyed a window with no owner. Which successor each route
        // closes onto is decided by the rule below and wired in globals.vb; the
        // rule is tested here, the wiring is pinned in source. Whether Windows
        // then puts the foreground on the shell needs the harness (a probe on a
        // private desktop); nothing here can see focus.

        [Theory]
        [InlineData(true, false, false, false)]   // Escape on the Connecting window
        [InlineData(false, true, false, false)]   // a SmartLink sign-in they cancelled
        [InlineData(false, false, true, false)]   // the rig heard the cancel
        [InlineData(false, false, false, true)]   // the SmartLink leg heard it
        public void A_startup_connect_the_operator_cancelled_closes_onto_the_shell(
            bool attempt, bool signIn, bool rig, bool leg)
        {
            bool ended = ConnectingCancelClose.StartupConnectEndedByOperator(attempt, signIn, rig, leg);
            Assert.True(ended);
            Assert.Equal(StartupCloseSuccessor.TheShell, ConnectingCancelClose.StartupSuccessor(ended));
        }

        [Fact]
        public void A_genuine_startup_failure_closes_plainly_for_the_dialog_that_follows()
        {
            bool ended = ConnectingCancelClose.StartupConnectEndedByOperator(false, false, false, false);
            Assert.False(ended);
            Assert.Equal(StartupCloseSuccessor.TheFailureDialog, ConnectingCancelClose.StartupSuccessor(ended));
        }

        [Fact]
        public void A_window_its_route_closes_waits_for_its_owner_past_the_ceiling()
        {
            Assert.False(ConnectingCancelClose.CloseNow(true, false, ConnectingCancelClose.OwnerWaitCeilingMs, routeClosesIt: true));
            Assert.False(ConnectingCancelClose.CloseNow(true, false, 60_000, routeClosesIt: true));
            Assert.True(ConnectingCancelClose.CloseNow(true, true, 60_000, routeClosesIt: true));      // owned: closes onto it
            Assert.True(ConnectingCancelClose.CloseNow(true, false, ConnectingCancelClose.OwnerWaitCeilingMs)); // control: others keep the ceiling
        }

        // ── Repair 2: a shell with a handle that is still hidden ────────────
        //
        // The SmartLink tier offer is a message box owned by the hidden shell,
        // which creates the shell's handle without showing it. Its Yes is a Try
        // Again whose Connecting window is then made WITH that nonzero handle, so
        // the window does not expect an owner, and repair 1's rule let it close
        // on its first 250 ms look, onto nobody, while the shell was hidden.

        [Fact]
        public void A_route_closed_window_made_with_a_hidden_existing_shell_handle_waits_for_the_shell_to_be_visible()
        {
            // What the constructor feeds the rule for that window: a handle, a cancel.
            bool expected = ConnectingCancelClose.OwnerExpected(createdWithOwnerHandle: true, cancellable: true);
            Assert.False(expected);   // positive control: the window does not expect an adoption
            // The timer's owned is "has a handle AND it is visible": hidden, so false.
            Assert.False(ConnectingCancelClose.CloseNow(expected, owned: false, ConnectingCancelClose.FirstLookMs, routeClosesIt: true));
            Assert.False(ConnectingCancelClose.CloseNow(expected, owned: false, 60_000, routeClosesIt: true));
            Assert.True(ConnectingCancelClose.CloseNow(expected, owned: true, ConnectingCancelClose.FirstLookMs, routeClosesIt: true));
        }

        [Fact]
        public void Control_the_ordinary_and_bounded_closes_are_unchanged()
        {
            // The SmartLink pass window: no cancel, no owner coming, closes at the first look.
            bool pass = ConnectingCancelClose.OwnerExpected(createdWithOwnerHandle: false, cancellable: false);
            Assert.False(pass);
            Assert.True(ConnectingCancelClose.CloseNow(pass, owned: false, ConnectingCancelClose.FirstLookMs));
            // The picker route's window, made owned by a visible shell: the first look.
            bool picker = ConnectingCancelClose.OwnerExpected(createdWithOwnerHandle: true, cancellable: true);
            Assert.True(ConnectingCancelClose.CloseNow(picker, owned: true, ConnectingCancelClose.FirstLookMs));
            // A route that does not close it itself, made with a hidden handle: unchanged, closes at once.
            Assert.True(ConnectingCancelClose.CloseNow(picker, owned: false, ConnectingCancelClose.FirstLookMs));
            // A connect's window made before the shell had a handle: waits, bounded by the ceiling.
            bool launch = ConnectingCancelClose.OwnerExpected(createdWithOwnerHandle: false, cancellable: true);
            Assert.True(launch);
            Assert.False(ConnectingCancelClose.CloseNow(launch, owned: false, ConnectingCancelClose.FirstLookMs));
            Assert.True(ConnectingCancelClose.CloseNow(launch, owned: false, ConnectingCancelClose.OwnerWaitCeilingMs));
        }

        [Fact]
        public void The_window_is_made_with_the_shells_handle_whether_or_not_the_shell_is_visible()
        {
            // The production input the hidden-handle test models: the handle is
            // read with no visibility check, so a hidden shell with a handle
            // reaches the constructor as "made with an owner".
            string show = Member(Code(Read("globals.vb")), "Private Sub ShowConnectingFormOnOwnThread(", "\n    End Sub");
            Assert.Contains("Dim ownerHandle = If(AppShellForm Is Nothing, IntPtr.Zero, AppShellForm.NativeHandle)", show, StringComparison.Ordinal);
            Assert.DoesNotContain("Visible", show, StringComparison.Ordinal);
        }

        [Fact]
        public void A_windows_thread_retires_only_its_own_window_and_a_failed_open_closes_one_still_up()
        {
            string globals = Code(Read("globals.vb"));
            string show = Member(globals, "Private Sub ShowConnectingFormOnOwnThread(", "\n    End Sub");
            int fin = show.IndexOf("Finally", StringComparison.Ordinal);
            Assert.True(fin > 0, "positive control: the window thread's Finally was found");
            string tail = show.Substring(fin, show.IndexOf("End Try", fin, StringComparison.Ordinal) - fin);
            Assert.Contains("Threading.Interlocked.CompareExchange(Of ConnectingForm)(_connectingForm, Nothing, form)", tail, StringComparison.Ordinal);
            Assert.DoesNotContain("_connectingForm = Nothing", show, StringComparison.Ordinal);

            string open = Member(globals, "Private Function openTheRadioCore(initialCall As Boolean) As Boolean", "\n    End Function");
            int handler = open.LastIndexOf("Catch ex As Exception", StringComparison.Ordinal);
            Assert.True(handler > 0, "positive control: the open's exception handler was found");
            string onThrow = open.Substring(handler);
            int close = onThrow.IndexOf("CloseConnectingWindowOntoTheShell(\"open threw\")", StringComparison.Ordinal);
            int plain = onThrow.IndexOf("stranded?.CloseForm()", StringComparison.Ordinal);
            int leave = onThrow.IndexOf("Return False", StringComparison.Ordinal);
            Assert.True(close > 0 && plain > close && leave > plain, "the open's exception handler closes a Connecting window still up, plainly if the shell close throws, before it returns");
        }

        [Fact]
        public void Both_startup_routes_decide_the_cancel_first_and_close_through_the_successor_rule()
        {
            string globals = Code(Read("globals.vb"));
            string route = Member(globals, "Private Function TryAutoConnectOnStartup() As AutoConnectStartupResult", "\n    End Function");
            int catchAt = route.IndexOf("Catch ex As Exception", StringComparison.Ordinal);
            Assert.True(catchAt > 0, "positive control: the route's exception handler was found");
            string body = route.Substring(0, catchAt);

            // No plain close left on either route; the exception handler keeps
            // its own (its successor is the radio picker).
            Assert.DoesNotContain("_connectingForm?.CloseForm()", body, StringComparison.Ordinal);
            Assert.Contains("_connectingForm?.CloseForm()", route.Substring(catchAt), StringComparison.Ordinal);

            // Both windows are made for the route to close.
            Assert.Equal(2, Regex.Matches(body, @"ShowConnectingFormOnOwnThread\([^)]*routeClosesIt:=True\)", RegexOptions.Singleline).Count);
            Assert.Equal(0, Regex.Matches(body, @"ShowConnectingFormOnOwnThread\((?![^)]*routeClosesIt:=True)[^)]*\)", RegexOptions.Singleline).Count);

            // Each route: one decision, the close it chooses, then the cancel's return.
            foreach (var (decided, flags) in new[] { ("endedByOperator", "startup"), ("tryAgainEndedByOperator", "tryAgain") })
            {
                string decision = $"Dim {decided} = Radios.ConnectingCancelClose.StartupConnectEndedByOperator(";
                int d = body.IndexOf(decision, StringComparison.Ordinal);
                Assert.True(d > 0, "not found: " + decision);
                string args = body.Substring(d + decision.Length, body.IndexOf(')', d) - d - decision.Length);
                foreach (string flag in new[] { "Attempt.Cancelled", "Rig.SignInCancelledByOperator", "Rig.CancelRequested", "Rig.SmartLinkLegCancelled" })
                    Assert.Contains(flags + flag, args, StringComparison.Ordinal);
                int close = body.IndexOf($"CloseStartupConnectingWindow({decided}, ", d, StringComparison.Ordinal);
                int test = body.IndexOf($"If {decided} Then", d, StringComparison.Ordinal);
                int back = body.IndexOf("Return AutoConnectStartupResult.UserCancelled", test, StringComparison.Ordinal);
                Assert.True(close > d && test > close && back > test, decided + ": decide, close, then return as cancelled");
                Assert.Equal(1, Regex.Matches(body, Regex.Escape($"CloseStartupConnectingWindow({decided}, ")).Count);
            }

            // A genuine failure keeps its order: the plain close, then the dialog, before any shell.
            int firstClose = body.IndexOf("CloseStartupConnectingWindow(endedByOperator, ", StringComparison.Ordinal);
            int dialog = body.IndexOf("Radios.AutoConnectFailedDialog.ShowDialog(", StringComparison.Ordinal);
            Assert.True(dialog > firstClose, "the Auto-Connect Failed dialog must follow the window's close");
            Assert.DoesNotContain("ShowWithoutActivating", body, StringComparison.Ordinal);
        }

        [Fact]
        public void The_startup_close_goes_onto_the_shell_only_for_a_cancel_and_always_closes_the_window()
        {
            string globals = Code(Read("globals.vb"));
            string helper = Member(globals, "Private Sub CloseStartupConnectingWindow(endedByOperator As Boolean, why As String)", "\n    End Sub");
            int rule = helper.IndexOf("If Radios.ConnectingCancelClose.StartupSuccessor(endedByOperator) = Radios.StartupCloseSuccessor.TheShell Then", StringComparison.Ordinal);
            int shell = helper.IndexOf("CloseConnectingWindowOntoTheShell(", StringComparison.Ordinal);
            int fallback = helper.IndexOf("form?.CloseForm()", StringComparison.Ordinal);
            int leave = helper.IndexOf("Return", shell, StringComparison.Ordinal);
            int plain = helper.IndexOf("_connectingForm?.CloseForm()", leave, StringComparison.Ordinal);
            Assert.True(rule > 0 && shell > rule && fallback > shell && leave > fallback && plain > leave,
                "a cancel closes onto the shell (closing plainly if that throws); anything else closes plainly");
            Assert.DoesNotContain("ShowWithoutActivating", helper.Substring(leave), StringComparison.Ordinal);

            // The shell close itself shows the shell and makes it the owner before closing.
            string onto = Member(globals, "Private Sub CloseConnectingWindowOntoTheShell(why As String)", "\n    End Sub");
            int show = onto.IndexOf("shell.ShowWithoutActivating()", StringComparison.Ordinal);
            int adopt = onto.IndexOf("form.AdoptOwner(shell.NativeHandle)", StringComparison.Ordinal);
            int closeIt = onto.IndexOf("form.CloseForm()", StringComparison.Ordinal);
            Assert.True(show > 0 && adopt > show && closeIt > adopt);
        }

        [Fact]
        public void A_second_close_after_a_won_cancel_waits_for_the_cancels_own_close()
        {
            string form = Code(Read("ConnectingForm.vb"));
            Assert.Contains("_routeClosesIt = routeClosesIt", form, StringComparison.Ordinal);
            Assert.Contains("form = New ConnectingForm(radioName, cancelCallback, profiler, lead, ownerHandle, routeClosesIt)",
                            Code(Read("globals.vb")), StringComparison.Ordinal);

            string closing = Member(form, "Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)", "\n    End Sub");
            int second = closing.IndexOf("If _cancelHandled AndAlso Not _programmaticClose AndAlso Not _cancelCloseDue", StringComparison.Ordinal);
            int hold = closing.IndexOf("e.Cancel = True", second, StringComparison.Ordinal);
            int handOn = closing.IndexOf("HandForegroundToOwner()", StringComparison.Ordinal);
            Assert.True(second > 0 && hold > second && handOn > hold, "a second gesture is held before anything closes");

            string cancel = Member(form, "Private Sub RequestCancel(announcement As String)", "\n    End Sub");
            int due = cancel.IndexOf("_cancelCloseDue = True", StringComparison.Ordinal);
            int close = cancel.IndexOf("Try : Close() : Catch : End Try", StringComparison.Ordinal);
            Assert.True(due > 0 && close > due, "the cancel's own close must mark itself before it closes");
        }

        [Fact]
        public void The_no_owner_line_is_written_only_while_the_window_holds_the_foreground()
        {
            string hand = Member(Code(Read("ConnectingForm.vb")), "Private Sub HandForegroundToOwner()", "\n    End Sub");
            int foreground = hand.IndexOf("If foreground <> Handle Then", StringComparison.Ordinal);
            int noOwner = hand.IndexOf("If _ownerHandle = IntPtr.Zero Then", StringComparison.Ordinal);
            Assert.True(foreground > 0 && noOwner > foreground, "ask whether this window holds the foreground before saying where it will fall");
        }

        private static string Read(string file) =>
            File.ReadAllText(Path.Combine(CaptureMeterSetTests.RepoRoot(), file)).Replace("\r\n", "\n");

        /// <summary>VB with its comments dropped: a whole-line comment, or a
        /// trailing one outside a string.</summary>
        private static string Code(string vb)
        {
            var lines = vb.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string raw = lines[i];
                bool inString = false;
                for (int c = 0; c < raw.Length; c++)
                {
                    if (raw[c] == '"') inString = !inString;
                    else if (raw[c] == '\'' && !inString) { lines[i] = raw.Substring(0, c); break; }
                }
            }
            return string.Join("\n", lines);
        }

        private static string Member(string source, string header, string end)
        {
            int at = source.IndexOf(header, StringComparison.Ordinal);
            Assert.True(at >= 0, "not found: " + header);
            int stop = source.IndexOf(end, at, StringComparison.Ordinal);
            Assert.True(stop > at, "no end: " + header);
            return source.Substring(at, stop - at);
        }

        private static string Member(string source, string header)
        {
            int at = source.IndexOf(header, StringComparison.Ordinal);
            Assert.True(at >= 0, "not found: " + header);
            int stop = source.IndexOf("\n    End Sub", at, StringComparison.Ordinal);
            Assert.True(stop > at, "no end: " + header);
            return source.Substring(at, stop - at);
        }
    }
}
