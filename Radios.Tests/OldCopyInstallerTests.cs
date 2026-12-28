using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// What the installer does about a copy that is already there (#1506), and
    /// where it refuses to install. Reads the template and runs the delete-list
    /// generator on a throwaway folder; no installer is built or run. The
    /// behaviour itself is for Windows Sandbox (tools/install-sandbox).
    /// </summary>
    public class OldCopyInstallerTests
    {
        private static string Read(string name) => File.ReadAllText(Path.Combine(CaptureMeterSetTests.RepoRoot(), name)).Replace("\r\n", "\n");
        /// <summary>The template without its comments.</summary>
        private static string Template => string.Join("\n", Read("install template.nsi").Split('\n').Where(l => !l.TrimStart().StartsWith(';')));

        private static string Between(string text, string from, string to)
        {
            int start = text.IndexOf(from, StringComparison.Ordinal);
            Assert.True(start >= 0, "not found: " + from);
            int end = text.IndexOf(to, start, StringComparison.Ordinal);
            Assert.True(end > start, "not found after it: " + to);
            return text[start..end];
        }

        [Fact]
        public void The_folder_is_read_from_the_key_the_installer_writes_and_only_a_64_bit_copy_decides_it()
        {
            Assert.Contains("WriteRegStr HKLM \"SOFTWARE\\MYPGM\" \"Install_Dir\"", Template);
            Assert.DoesNotContain("NSIS_MYPGM", Template);
            Assert.DoesNotContain("InstallDirRegKey", Template);
            string init = Between(Template, "Function .onInit", "FunctionEnd");
            // The whole block, condition included: a folder given with /D= is kept
            // because this looks only while the folder is still the default.
            Assert.Contains(string.Join("\n",
                "${If} $INSTDIR == \"$PROGRAMFILES64\\MYPGM\"",
                "  ReadRegStr $R9 HKLM \"SOFTWARE\\MYPGM\" \"Install_Dir\"",
                "  ${If} $R9 != \"\"",
                "    Push $R9",
                "    Call CleanFolder",
                "    Pop $R9",
                "    Push $R9",
                "    Call CopyKind",
                "    Pop $R8",
                "    ${If} $R9 != \"\"",
                "    ${AndIf} $R8 == \"64\"",
                "      StrCpy $INSTDIR $R9"), init);
        }

        [Fact]
        public void An_old_32_bit_copy_is_removed_before_the_section_writes_anything()
        {
            string section = Between(Template, "Section \"MYPGM (required)\"", "SectionEnd");
            int remove = section.IndexOf("!insertmacro EachOldFolder RemoveOldCopy", StringComparison.Ordinal);
            Assert.True(remove > 0);
            foreach (string writes in new[] { "SetOutPath", "File /r", "WriteRegStr", "WriteUninstaller" })
                Assert.True(section.IndexOf(writes, StringComparison.Ordinal) > remove, writes + " comes before the old copy is removed");
        }

        [Fact]
        public void Nothing_is_removed_unless_the_folder_is_ours_by_name_and_the_copy_is_surely_32_bit_and_closed()
        {
            string removal = Between(Template, "Function RemoveOldCopy", "FunctionEnd");
            int name = removal.IndexOf("Call IsOurFolder\n  Pop $R1\n  StrCmp $R1 \"1\" 0 done", StringComparison.Ordinal);
            int kind = removal.IndexOf("Call CopyKind\n  Pop $R1\n  StrCmp $R1 \"32\" 0 done", StringComparison.Ordinal);
            int open = removal.IndexOf("Call StillOpen", StringComparison.Ordinal);
            int run = removal.IndexOf("ExecWait '\"$R0\\uninstall.exe\" /S _?=$R0' $R1", StringComparison.Ordinal);
            int files = removal.IndexOf("!include \"old-32bit-files.nsh\"", StringComparison.Ordinal);
            Assert.True(name > 0 && name < kind && kind < open && open < run && run < files,
                $"name {name}, kind {kind}, open {open}, uninstaller {run}, files {files}");
        }

        [Fact]
        public void The_program_being_replaced_must_be_closed_first_and_a_locked_file_is_never_skipped()
        {
            Assert.Matches(@"(?m)^AllowSkipFiles off$", Template);
            Assert.DoesNotContain("AllowSkipFiles on", Template);
            string section = Between(Template, "Section \"MYPGM (required)\"", "SectionEnd");
            int ask = section.IndexOf("Push $INSTDIR\n  Call StillOpen", StringComparison.Ordinal);
            Assert.True(ask > 0 && ask < section.IndexOf("RemoveOldCopy", StringComparison.Ordinal));
        }

        [Fact]
        public void The_old_folder_is_never_removed_by_force_and_only_our_own_files_are_named()
        {
            Assert.DoesNotContain("RMDir /r", Template);
            var lines = Read("old-32bit-files.nsh").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != ';').ToList();
            Assert.All(lines, l => Assert.Matches("^(Delete|RMDir) \"\\$R0\\\\[^\"*?]+\"$", l));
            Assert.DoesNotContain(lines, l => l.Contains(".."));
            Assert.Contains("Delete \"$R0\\JJFlexRadio.exe\"", lines);
            // The list was read out of installers that are finished history, so it
            // has no reason to change. A name added here is a file deleted on
            // somebody's computer: prove an old installer shipped it, then put the
            // new digest here.
            Assert.Equal("bf62b7449b6a70b22425170e677d126befcb9a5580dd07da19ef8f8f5afa74d1",
                Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(string.Join("\n", lines)))).ToLowerInvariant());
        }

        [Fact]
        public void The_uninstaller_names_what_the_build_put_there_and_never_takes_a_folder_with_its_contents()
        {
            string scratch = Path.Combine(Path.GetTempPath(), "jjflex-deletelist-" + Guid.NewGuid().ToString("N"));
            try
            {
                foreach (string f in new[] { "a.dll", "a.pdb", "a.xml", "runPgm.bat", @"runtimes\win-x64\native\n.dll", @"help\h.txt" })
                {
                    string full = Path.Combine(scratch, "out", f);
                    Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                    File.WriteAllText(full, "x");
                }
                string list = Path.Combine(scratch, "list.txt");
                var psi = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"))
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (string a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
                    Path.Combine(CaptureMeterSetTests.RepoRoot(), "generate-deletelist.ps1"), "-OutputDir", Path.Combine(scratch, "out"), "-OutFile", list }) psi.ArgumentList.Add(a);
                using (var p = Process.Start(psi)!)
                {
                    var error = p.StandardError.ReadToEndAsync();
                    string output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit();
                    Assert.True(p.ExitCode == 0, output + error.Result);
                }
                var lines = File.ReadAllLines(list).Where(l => l.Length > 0 && l[0] != ';').ToList();
                // Every line, the sweep of older releases' files included: one named
                // file or one named folder inside ours. No /r, no wildcard, not the root.
                Assert.All(lines, l => Assert.Matches(@"^(Delete|RMDir) ""\$INSTDIR\\[^""*?]+""$", l));
                Assert.DoesNotContain(lines, l => l.Contains(".."));
                Assert.Equal(new[] { @"$INSTDIR\runtimes\win-x64\native", @"$INSTDIR\runtimes\win-x64", @"$INSTDIR\runtimes", @"$INSTDIR\help" },
                    lines.Where(l => l.StartsWith("RMDir")).Select(l => l.Split('"')[1]));
                Assert.Equal(new[] { @"$INSTDIR\a.dll", @"$INSTDIR\help\h.txt", @"$INSTDIR\runtimes\win-x64\native\n.dll" },
                    lines.TakeWhile(l => l.StartsWith("Delete")).Select(l => l.Split('"')[1]).OrderBy(x => x, StringComparer.Ordinal));
            }
            finally { if (Directory.Exists(scratch)) Directory.Delete(scratch, recursive: true); }
        }

        /// <summary>
        /// The sandbox's list of expected files, made outside the installation, and
        /// the comparison with it: two functions that only read, lifted out of their
        /// scripts. Neither script is run.
        /// </summary>
        [Fact]
        public void The_sandbox_compares_an_installation_with_a_list_from_outside_it()
        {
            string scratch = Path.Combine(Path.GetTempPath(), "jjflex-expected-" + Guid.NewGuid().ToString("N"));
            try
            {
                string built = Path.Combine(scratch, "built"), sub = Path.Combine(built, "runtimes");
                Directory.CreateDirectory(sub);
                for (int i = 0; i < 300; i++) File.WriteAllText(Path.Combine(i % 2 == 0 ? built : sub, "f" + i + ".dll"), "file " + i);
                foreach (string f in new[] { "changelog.md", "left-out.pdb", "left-out.xml", "runPgm.bat" }) File.WriteAllText(Path.Combine(built, f), f);
                string list = Path.Combine(scratch, "list.txt"), root = CaptureMeterSetTests.RepoRoot();
                string answers = Lifted(
                    new[] { ("make-sandbox.ps1", "Get-Sha"), ("make-sandbox.ps1", "Get-ExpectedFiles"), ("run-inside.ps1", "Get-WrongFiles") },
                    $"$b = '{built}'; $l = '{list}'; "
                    + $"Get-ExpectedFiles $b '{Path.Combine(root, "install template.nsi")}' | Set-Content -LiteralPath $l -Encoding UTF8; "
                    + "'count: ' + (Get-Content $l)[0]; 'whole: ' + (@(Get-WrongFiles $b $l) -join ','); "
                    + "Set-Content (Join-Path $b 'changelog.md') 'other'; Remove-Item (Join-Path $b 'f0.dll'); 'two wrong: ' + ((@(Get-WrongFiles $b $l) | Sort-Object) -join ','); "
                    + "(Get-Content $l | Select-Object -First 301) | Set-Content $l; 'cut: ' + (@(Get-WrongFiles $b $l) -join ','); "
                    + "Set-Content $l ''; 'empty: ' + (@(Get-WrongFiles $b $l) -join ','); Remove-Item $l; 'none: ' + (@(Get-WrongFiles $b $l) -join ',')");
                Assert.Equal(new[]
                {
                    "count: count 301", "whole: ", "two wrong: changelog.md differs,f0.dll is missing",
                    "cut: the list of expected files is short: 301 lines", "empty: the list of expected files is short: 0 lines",
                    "none: there is no list of expected files",
                }, answers.Replace("\r\n", "\n").Trim('\n').Split('\n'));
            }
            finally { if (Directory.Exists(scratch)) Directory.Delete(scratch, recursive: true); }
        }

        /// <summary>Runs a command with the named functions, and nothing else, of the sandbox scripts defined.</summary>
        private static string Lifted((string Script, string Function)[] functions, string command)
        {
            string define = string.Concat(functions.Select(f =>
                "$ast = [System.Management.Automation.Language.Parser]::ParseFile('"
                + Path.Combine(CaptureMeterSetTests.RepoRoot(), "tools", "install-sandbox", f.Script).Replace("'", "''") + "', [ref]$null, [ref]$null); "
                + "$f = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq '" + f.Function + "' }, $true); "
                + ". ([scriptblock]::Create($f.Extent.Text)); "));
            var psi = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"))
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            foreach (string a in new[] { "-NoProfile", "-NonInteractive", "-Command", define + command }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            return p.StandardOutput.ReadToEnd();
        }

        /// <summary>
        /// The sandbox script deletes program folders and settings, so its guard is
        /// called here with values: the one function, lifted out of the script by
        /// PowerShell's own parser. The script itself is never run on a real computer.
        /// </summary>
        [Theory]
        [InlineData("S-1-5-21-1111-2222-3333-504", "Microsoft Corporation", "Virtual Machine", "True")]
        [InlineData("S-1-5-21-1111-2222-3333-1001", "Microsoft Corporation", "Virtual Machine", "False")]
        [InlineData("S-1-5-21-1111-2222-3333-504", "Dell Inc.", "XPS", "False")]
        [InlineData("S-1-5-21-1111-2222-3333-1504", "Microsoft Corporation", "Virtual Machine", "False")]
        [InlineData("", "", "", "False")]
        public void The_sandbox_script_knows_the_sandbox_by_its_account_and_its_machine(string sid, string maker, string model, string expected)
        {
            Assert.Equal(expected, Lifted(new[] { ("run-inside.ps1", "Test-IsSandbox") }, $"Test-IsSandbox '{sid}' '{maker}' '{model}'").Trim());
        }

        [Fact]
        public void The_sandbox_script_asks_before_it_does_anything()
        {
            string script = Read("tools/install-sandbox/run-inside.ps1");
            int guard = script.IndexOf("if (-not (Test-IsSandbox $sid $machine.Manufacturer $machine.Model)) {", StringComparison.Ordinal);
            Assert.True(guard > 0);
            foreach (string acts in new[] { "Add-Content", "Set-Content", "Remove-Item", "Start-Process", "Stop-Service", "Stop-Process", "shutdown.exe", "New-Item" })
                Assert.True(script.IndexOf(acts, StringComparison.Ordinal) > guard, acts + " comes before the guard");
        }

        [Fact]
        public void A_silent_install_shows_no_box()
        {
            // Each box is one statement; a trailing backslash carries it on.
            var boxes = Regex.Matches(Template, @"^\s*MessageBox (?:[^\n]*\\\n)*[^\n]*", RegexOptions.Multiline).Select(m => m.Value).ToList();
            Assert.True(boxes.Count >= 5, "found only " + boxes.Count + " boxes");
            Assert.All(boxes, b => Assert.Contains(" /SD ", b));
        }

        [Fact]
        public void It_refuses_32_bit_Windows_and_Windows_10_on_ARM_and_an_NSIS_that_cannot_tell()
        {
            string init = Between(Template, "Function .onInit", "FunctionEnd");
            Assert.Matches(@"^Function \.onInit\s+\$\{IfNot\} \$\{RunningX64\}", init);
            Assert.Matches(@"\$\{If\} \$\{IsNativeARM64\}\s+\$\{AndIfNot\} \$\{AtLeastWin11\}\s+MessageBox [^\n]+\s+Abort", init);
            Assert.Matches(@"!ifndef IsNativeARM64\s+!error", Template);
        }
    }
}
