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
    /// <remarks>Needs Python 3 on PATH, as the seal itself does; says so if it is missing.</remarks>
    public sealed class ChangelogSealScriptTests
    {
        [Fact]
        public void The_seal_scripts_self_test_passes_every_check()
        {
            string root = FlexBasePartials.RepoRoot();
            string test = Path.Combine(root, "tools", "changelog-pieces", "test_rulings_after_pieces.py");
            Assert.True(File.Exists(test), "the seal script's self-test is missing at " + test);

            var psi = new ProcessStartInfo("python")
            {
                WorkingDirectory = root,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add(test);

            string output, errors;
            int exit;
            try
            {
                using var p = Process.Start(psi)!;
                output = p.StandardOutput.ReadToEnd();
                errors = p.StandardError.ReadToEnd();
                Assert.True(p.WaitForExit(120_000), "the seal script's self-test did not finish in two minutes");
                exit = p.ExitCode;
            }
            catch (Win32Exception ex)
            {
                Assert.Fail("Python 3 is not on PATH, and the seal step needs it: " + ex.Message);
                return;
            }

            Assert.True(exit == 0, "the seal script's self-test failed:\n" + output + "\n" + errors);
            var ok = Regex.Match(output, @"^OK (\d+) checks", RegexOptions.Multiline);
            Assert.True(ok.Success, "the self-test did not report its checks:\n" + output + "\n" + errors);
            // A floor on the number of checks, so a self-test that stops early cannot pass.
            Assert.True(int.Parse(ok.Groups[1].Value) >= 14, "the self-test ran only " + ok.Groups[1].Value + " checks:\n" + output);
        }
    }
}
