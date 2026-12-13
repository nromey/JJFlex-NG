#nullable enable
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1383 repair 1: the seal step's script (tools/changelog-pieces/rulings-after-pieces.py)
    /// reads a piece's header with the same grammar as <see cref="ChangelogPieces"/>,
    /// reports a header it cannot read instead of skipping it, and dates a piece by its
    /// last COMMITTED text, so neither a trailing space nor an uncommitted blank line
    /// hides a later ruling. Its self-test builds a throwaway git repository and register
    /// and checks what the survey lists; this runs it.
    /// </summary>
    /// <remarks>
    /// Needs Python 3 on PATH, as the seal itself does; says so if it is missing.
    /// #1383 repair 2: the run is bounded. Both pipes are read at once, a timeout kills
    /// the process tree, and the reads themselves are waited on with a bound, so neither
    /// a hung script nor a descendant still holding the output can hold the test host.
    /// The interpreter is resolved first (<c>sys.executable</c>) and started directly:
    /// "python" on PATH is often a launcher (the Windows py launcher, uv's trampoline)
    /// whose own job kills the real interpreter the moment the launcher is killed, before
    /// the tree kill can find the interpreter's children, which then survive.
    /// </remarks>
    public sealed class ChangelogSealScriptTests
    {
        private const int ReadGraceMs = 10_000;

        /// <summary>The real interpreter behind "python" on PATH.</summary>
        internal static string Interpreter()
        {
            var psi = Python("-I", "-c", "import sys; print(sys.executable)");
            var (exit, output, errors, timedOut) = RunBounded(psi, 30_000);
            Assert.False(timedOut, "asking Python where it lives did not finish in 30 seconds");
            string path = output.Trim();
            Assert.True(exit == 0 && File.Exists(path), "Python did not say where it lives: " + output + errors);
            return path;
        }

        private static ProcessStartInfo Python(params string[] args) => Start("python", args);

        private static ProcessStartInfo Start(string exe, params string[] args)
        {
            var psi = new ProcessStartInfo(exe)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (string a in args) psi.ArgumentList.Add(a);
            return psi;
        }

        [Fact]
        public void The_seal_scripts_self_test_passes_every_check()
        {
            string root = FlexBasePartials.RepoRoot();
            string test = Path.Combine(root, "tools", "changelog-pieces", "test_rulings_after_pieces.py");
            Assert.True(File.Exists(test), "the seal script's self-test is missing at " + test);

            var psi = Start(Interpreter(), "-I", test);
            psi.WorkingDirectory = root;

            var (exit, output, errors, timedOut) = RunBounded(psi, 120_000);
            Assert.False(timedOut, "the seal script's self-test did not finish in two minutes and was killed:\n" + output + "\n" + errors);

            Assert.True(exit == 0, "the seal script's self-test failed:\n" + output + "\n" + errors);
            var ok = Regex.Match(output, @"^OK (\d+) checks", RegexOptions.Multiline);
            Assert.True(ok.Success, "the self-test did not report its checks:\n" + output + "\n" + errors);
            // A floor on the number of checks, so a self-test that stops early cannot pass.
            Assert.True(int.Parse(ok.Groups[1].Value) >= 24, "the self-test ran only " + ok.Groups[1].Value + " checks:\n" + output);
        }

        /// <summary>
        /// Runs a child with both pipes read at once (so a full stderr cannot stall
        /// it) and a wait that bounds it: on timeout the whole process tree is killed,
        /// so a grandchild holding a pipe open cannot keep the reads waiting.
        /// </summary>
        internal static (int Exit, string Output, string Errors, bool TimedOut) RunBounded(ProcessStartInfo psi, int timeoutMs)
        {
            Process p;
            try { p = Process.Start(psi)!; }
            catch (Win32Exception ex)
            {
                Assert.Fail("Python 3 is not on PATH, and the seal step needs it: " + ex.Message);
                throw;
            }
            using (p)
            {
                var stdout = p.StandardOutput.ReadToEndAsync();
                var stderr = p.StandardError.ReadToEndAsync();
                bool timedOut = !p.WaitForExit(timeoutMs);
                if (timedOut)
                {
                    try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                    p.WaitForExit(ReadGraceMs);
                }
                else p.WaitForExit();   // lets the async reads reach the end of both streams
                // Bounded even here: a descendant the kill could not reach can hold a pipe open.
                bool drained = System.Threading.Tasks.Task.WaitAll(new System.Threading.Tasks.Task[] { stdout, stderr }, ReadGraceMs);
                string Text(System.Threading.Tasks.Task<string> t) => t.IsCompletedSuccessfully ? t.Result : "(output still held open by a descendant)";
                return (timedOut || !p.HasExited ? -1 : p.ExitCode, Text(stdout), Text(stderr), timedOut || !drained);
            }
        }

        [Fact]
        public void A_child_that_fills_stderr_before_writing_stdout_does_not_stall_the_runner()
        {
            // Far more than a pipe's buffer on stderr, then a line on stdout. Read one pipe
            // after the other and the child blocks on a full stderr while the runner waits on
            // stdout; read both at once and it finishes at once.
            var psi = Start(Interpreter(), "-I", "-c",
                "import sys; sys.stderr.write('x' * 1_000_000); sys.stderr.flush(); print('done', flush=True)");
            var (exit, output, errors, timedOut) = RunBounded(psi, 20_000);
            Assert.False(timedOut, "the runner stalled on a full stderr");
            Assert.Equal(0, exit);
            Assert.Equal("done", output.Trim());
            Assert.Equal(1_000_000, errors.Length);
        }

        [Fact]
        public void A_child_that_hangs_with_a_grandchild_holding_its_pipes_is_killed_at_the_timeout()
        {
            // The child starts a grandchild that inherits nothing explicitly and sleeps; the
            // child prints, then sleeps too. Both must be gone, and the runner back, long
            // before either would wake. The grandchild's id is printed so the test can
            // confirm the kill reached it.
            var psi = Start(Interpreter(), "-I", "-c",
                "import subprocess, sys, time; g = subprocess.Popen([sys.executable, '-c', 'import time; time.sleep(60)']); " +
                "print('started', g.pid, flush=True); time.sleep(60)");
            var clock = Stopwatch.StartNew();
            var (_, output, _, timedOut) = RunBounded(psi, 3_000);
            clock.Stop();
            Assert.True(timedOut);
            Assert.False(output.StartsWith("(output still held", StringComparison.Ordinal),
                "the timeout's kill did not reach every descendant: one still held the output " + clock.Elapsed.TotalSeconds.ToString("0") + " s in");
            var started = Regex.Match(output, @"started (\d+)");
            Assert.True(started.Success, "the child never ran: " + output);          // it really ran
            int grandchild = int.Parse(started.Groups[1].Value);
            bool alive;
            try { using var g = Process.GetProcessById(grandchild); alive = !g.WaitForExit(5_000); }
            catch (ArgumentException) { alive = false; }                              // already gone
            Assert.False(alive, "the grandchild " + grandchild + " outlived the timeout's kill");
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30),
                "a two-level child held the runner " + clock.Elapsed.TotalSeconds.ToString("0") + " s past a 3 s timeout");
        }
    }
}
