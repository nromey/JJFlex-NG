using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1405 and #1436, repair round 8: nothing is said about the connection
    /// until its decision has an answer. Codex's re-check of round 7 found the
    /// Connecting window saying "cancelled" before it knew whether Escape had
    /// won, a local auto-connect saying "Connected" when only its transport was
    /// up, and a cancel from a failed window able to reach a rig installed for
    /// the next try. The window's cancel and the open's commit are now one race
    /// with one winner, decided by the connect attempt under the rig's commit
    /// gate; the window speaks only when its cancel won; and a failed window's
    /// attempt is retired before another rig is installed.
    /// </summary>
    [Collection(BuiltAppAssemblyCollection.Name)]
    public class ConnectAttemptDecisionTests
    {
        [Fact]
        public void An_attempts_cancel_first_refuses_its_commit()
        {
            var (cancel, commit, cancelled) = Race(cancelFirst: true);
            Assert.True(cancel);
            Assert.False(commit);
            Assert.True(cancelled);
        }

        [Fact]
        public void Control_an_attempts_commit_first_refuses_its_cancel()
        {
            var (cancel, commit, cancelled) = Race(cancelFirst: false);
            Assert.True(commit);
            Assert.False(cancel);                                     // the window learns it lost, and says nothing
            Assert.False(cancelled);
        }

        [Fact]
        public void The_window_decides_before_it_says_cancelled()
        {
            string root = CaptureMeterSetTests.RepoRoot();
            string form = File.ReadAllText(Path.Combine(root, "ConnectingForm.vb"));
            string cancel = Member(form, "Private Sub RequestCancel(announcement As String)", "End Sub");
            int decide = cancel.IndexOf("won = _cancelCallback.Invoke()", StringComparison.Ordinal);
            int lost = cancel.IndexOf("If Not won Then", StringComparison.Ordinal);
            int speak = cancel.IndexOf("Radios.ScreenReaderOutput.Speak(announcement", StringComparison.Ordinal);
            int status = cancel.IndexOf("connect.connecting.cancel_status", StringComparison.Ordinal);
            Assert.True(decide > 0 && lost > decide && speak > lost && status > lost,
                "the Connecting window says cancelled before its cancel is decided");
            // And a cancel that lost says nothing at all: not the sentence, not the status line.
            int won = cancel.IndexOf("StopTimers()", lost, StringComparison.Ordinal);
            Assert.True(won > lost, "the winning branch no longer stops the timers");
            string lostBranch = cancel.Substring(lost, won - lost);
            Assert.DoesNotContain("Speak(", lostBranch, StringComparison.Ordinal);
            Assert.DoesNotContain("UpdateStatus(", lostBranch, StringComparison.Ordinal);
            Assert.Contains("Return", lostBranch, StringComparison.Ordinal);
            // Every route comes through it: Escape, the X and Alt+F4, the slow prompt's No, the ceiling.
            Assert.Equal(3, form.Split("RequestCancel(Radios.Lexicon" + ".Get(\"connect.connecting.cancelled\"))").Length - 1);
            Assert.Single(form.Split("RequestCancel(Radios.Lexicon" + ".Get(\"connect.connecting.timed_out\"))").Skip(1));

            string globals = File.ReadAllText(Path.Combine(root, "globals.vb"));
            string show = Member(globals, "Private Sub ShowConnectingFormOnOwnThread(", "End Sub");
            int attempt = show.IndexOf("If Not attempt.TryCancel() Then", StringComparison.Ordinal);
            int rig = show.IndexOf("If Not rc.TryCancelOpen() Then", StringComparison.Ordinal);
            Assert.True(attempt > 0 && rig > attempt, "the window's callback no longer decides the attempt, then the rig");
            string install = Member(globals, "Private Function NewRigControl(why As String) As FlexBase", "End Function");
            Assert.Contains("RigControl.AttemptCommitsOpen = AddressOf ConnectAttemptCommits", install, StringComparison.Ordinal);
        }

        [Fact]
        public void A_failed_windows_attempt_is_retired_before_the_next_rig_is_installed()
        {
            string root = CaptureMeterSetTests.RepoRoot();
            string globals = File.ReadAllText(Path.Combine(root, "globals.vb"));
            string startup = Member(globals, "Private Function TryAutoConnectOnStartup() As AutoConnectStartupResult", "End Function");
            // Each plain close of a failed window retires its attempt at once.
            // Since #1453's repair 1 the two walk-end closes go through
            // CloseStartupConnectingWindow (onto the shell for a cancel), which
            // retires the attempt on every branch before it returns; the
            // exception handler keeps the one plain close here.
            string[] closes = startup.Split("_connectingForm?.CloseForm()\n").Skip(1).ToArray();
            Assert.Equal(1, closes.Length);
            foreach (string after in closes)
            {
                int retired = after.IndexOf("_connectAttempt = Nothing", StringComparison.Ordinal);
                int next = after.IndexOf("NewRigControl(", StringComparison.Ordinal);
                Assert.True(retired >= 0 && retired < 400, "a failed window's close does not retire its attempt");
                Assert.True(next < 0 || next > retired);
            }
            string[] routeCloses = startup.Split("CloseStartupConnectingWindow(").Skip(1).ToArray();
            Assert.Equal(2, routeCloses.Length);
            foreach (string after in routeCloses)
            {
                int next = after.IndexOf("NewRigControl(", StringComparison.Ordinal);
                int leaves = after.IndexOf("Return AutoConnectStartupResult.", StringComparison.Ordinal);
                Assert.True(next < 0 || (leaves >= 0 && leaves < next), "a new rig is installed after the window's close without leaving the route");
            }

            // The helper retires the attempt on both branches: onto the shell
            // (CloseConnectingWindowOntoTheShell's first line), its fallback, and the plain close.
            string helper = Member(globals, "Private Sub CloseStartupConnectingWindow(endedByOperator As Boolean, why As String)", "End Sub");
            Assert.Equal(2, helper.Split("_connectAttempt = Nothing").Length - 1);
            string onto = Member(globals, "Private Sub CloseConnectingWindowOntoTheShell(why As String)", "End Sub");
            Assert.StartsWith("_connectAttempt = Nothing", onto.Split('\n')[1].Trim(), StringComparison.Ordinal);
        }

        private static string Member(string source, string header, string end)
        {
            string text = source.Replace("\r\n", "\n");
            int at = text.IndexOf(header, StringComparison.Ordinal);
            Assert.True(at >= 0, "not found: " + header);
            int stop = text.IndexOf("\n    " + end, at, StringComparison.Ordinal);
            Assert.True(stop > at, "no end: " + header);
            return text.Substring(at, stop - at);
        }

        private static (bool cancel, bool commit, bool cancelled) Race(bool cancelFirst)
        {
            string? app = BuiltAppAssembly();
            Assert.True(app != null, "Build JJFlexRadio.vbproj (Debug, x64) first: this test runs the connect attempt from the built app.");
            (bool, bool, bool) result = default;
            WeakReference unloaded = RaceInIsolatedContext(app!, cancelFirst, r => result = r);
            for (int i = 0; unloaded.IsAlive && i < 20; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            return result;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference RaceInIsolatedContext(string app, bool cancelFirst, Action<(bool, bool, bool)> report)
        {
            var context = new AssemblyLoadContext("connect-attempt", isCollectible: true);
            string folder = Path.GetDirectoryName(app)!;
            context.Resolving += (ctx, name) =>
            {
                string candidate = Path.Combine(folder, name.Name + ".dll");
                return File.Exists(candidate) ? ctx.LoadFromAssemblyPath(candidate) : null;
            };
            try
            {
                Assembly assembly = context.LoadFromAssemblyPath(app);
                Type type = assembly.GetTypes().Single(t => t.Name == "ConnectAttempt");
                object attempt = Activator.CreateInstance(type, nonPublic: true)!;
                bool Ask(string name) => (bool)type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(attempt, null)!;
                bool cancel, commit;
                if (cancelFirst) { cancel = Ask("TryCancel"); commit = Ask("TryCommit"); }
                else { commit = Ask("TryCommit"); cancel = Ask("TryCancel"); }
                bool cancelled = (bool)type.GetProperty("Cancelled")!.GetValue(attempt)!;
                report((cancel, commit, cancelled));
            }
            finally
            {
                context.Unload();
            }
            return new WeakReference(context);
        }

        private static string? BuiltAppAssembly()
        {
            string root = CaptureMeterSetTests.RepoRoot();
            foreach (string config in new[] { "Debug", "Release" })
            {
                string path = Path.Combine(root, "bin", "x64", config, "net10.0-windows", "win-x64", "jjflexible.dll");
                if (File.Exists(path)) return path;
            }
            return null;
        }
    }
}
