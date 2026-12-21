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
            // #1453: a connect's window hands the sentence to the landing rather
            // than saying it; an account pass's still says it. Both only once won.
            int carry = cancel.IndexOf("Radios.ConnectBriefing.Current.CarryToLanding(_landingAttempt, announcement", StringComparison.Ordinal);
            int status = cancel.IndexOf("connect.connecting.cancel_status", StringComparison.Ordinal);
            Assert.True(decide > 0 && lost > decide && speak > lost && carry > lost && status > lost,
                "the Connecting window says or carries cancelled before its cancel is decided");
            // And a cancel that lost says nothing at all: not the sentence, not the status line.
            int won = cancel.IndexOf("StopTimers()", lost, StringComparison.Ordinal);
            Assert.True(won > lost, "the winning branch no longer stops the timers");
            string lostBranch = cancel.Substring(lost, won - lost);
            Assert.DoesNotContain("Speak(", lostBranch, StringComparison.Ordinal);
            Assert.DoesNotContain("CarryToLanding(", lostBranch, StringComparison.Ordinal);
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
            // Read as CODE (#1453 repair 2, Codex's recheck): comments are
            // dropped first and each assignment must be a statement of its own,
            // in its own branch, so a commented-out retirement is no retirement.
            string[] startup = CodeLines(Member(globals, "Private Function TryAutoConnectOnStartup() As AutoConnectStartupResult", "End Function"));

            // The exception handler's plain close retires its attempt before it
            // leaves or installs another rig.
            int[] plainCloses = Enumerable.Range(0, startup.Length).Where(i => startup[i] == "_connectingForm?.CloseForm()").ToArray();
            Assert.Single(plainCloses);
            Assert.True(RetiredBefore(startup, plainCloses[0] + 1, "Return ", "NewRigControl("),
                "the exception handler's close does not retire its attempt before it leaves");

            // The two walk-end closes go through CloseStartupConnectingWindow
            // (onto the shell for a cancel), and no new rig follows one without
            // leaving the route first.
            int[] routeCloses = Enumerable.Range(0, startup.Length).Where(i => startup[i].StartsWith("CloseStartupConnectingWindow(", StringComparison.Ordinal)).ToArray();
            Assert.Equal(2, routeCloses.Length);
            foreach (int at in routeCloses)
            {
                int next = Array.FindIndex(startup, at + 1, l => l.StartsWith("NewRigControl(", StringComparison.Ordinal));
                int leaves = Array.FindIndex(startup, at + 1, l => l.StartsWith("Return AutoConnectStartupResult.", StringComparison.Ordinal));
                Assert.True(next < 0 || (leaves >= 0 && leaves < next), "a new rig is installed after the window's close without leaving the route");
            }

            // The helper retires the attempt on EVERY branch before it leaves it:
            // onto the shell (CloseConnectingWindowOntoTheShell's first
            // statement), that branch's fallback, and the plain close.
            string[] helper = CodeLines(Member(globals, "Private Sub CloseStartupConnectingWindow(endedByOperator As Boolean, why As String)", "End Sub"));
            int shellBranch = Array.FindIndex(helper, l => l == "If Radios.ConnectingCancelClose.StartupSuccessor(endedByOperator) = Radios.StartupCloseSuccessor.TheShell Then");
            Assert.True(shellBranch > 0, "positive control: the successor branch was found");
            int onto = Array.FindIndex(helper, shellBranch, l => l.StartsWith("CloseConnectingWindowOntoTheShell(", StringComparison.Ordinal));
            int fallback = Array.FindIndex(helper, shellBranch, l => l == "Catch ex As Exception");
            int fallbackEnds = Array.FindIndex(helper, Math.Max(fallback, 0), l => l == "End Try");
            int leave = Array.FindIndex(helper, Math.Max(fallbackEnds, 0), l => l == "Return");
            int branchEnds = Array.FindIndex(helper, Math.Max(leave, 0), l => l == "End If");
            Assert.True(onto > shellBranch && fallback > onto && fallbackEnds > fallback && leave > fallbackEnds && branchEnds > leave,
                "the shell branch: onto the shell, a fallback, then it leaves");
            Assert.True(helper.Skip(fallback + 1).Take(fallbackEnds - fallback - 1).Contains("_connectAttempt = Nothing"),
                "the shell branch's fallback does not retire the attempt");
            Assert.True(helper.Skip(branchEnds + 1).Contains("_connectAttempt = Nothing"),
                "the plain close does not retire the attempt");
            string[] ontoShell = CodeLines(Member(globals, "Private Sub CloseConnectingWindowOntoTheShell(why As String)", "End Sub"));
            Assert.Equal("_connectAttempt = Nothing", ontoShell[1]);
        }

        /// <summary>True when a statement retiring the attempt comes, from
        /// <paramref name="from"/>, before any line starting with one of
        /// <paramref name="stops"/>.</summary>
        private static bool RetiredBefore(string[] code, int from, params string[] stops)
        {
            for (int i = from; i < code.Length; i++)
            {
                if (code[i] == "_connectAttempt = Nothing") return true;
                if (stops.Any(s => code[i].StartsWith(s, StringComparison.Ordinal))) return false;
            }
            return false;
        }

        /// <summary>VB as its statements, trimmed: comment lines and blank
        /// lines dropped, and a trailing comment cut, outside string literals.</summary>
        private static string[] CodeLines(string vb)
        {
            var lines = new System.Collections.Generic.List<string>();
            foreach (string raw in vb.Replace("\r\n", "\n").Split('\n'))
            {
                bool inString = false;
                int cut = raw.Length;
                for (int c = 0; c < raw.Length; c++)
                {
                    if (raw[c] == '"') inString = !inString;
                    else if (raw[c] == '\'' && !inString) { cut = c; break; }
                }
                string line = raw.Substring(0, cut).Trim();
                if (line.Length > 0) lines.Add(line);
            }
            return lines.ToArray();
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
