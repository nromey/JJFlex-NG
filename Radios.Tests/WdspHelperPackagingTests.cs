using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// The WDSP helper goes into every build and the installer, and is never
    /// committed (#1522). Nothing else would notice its absence: the app builds
    /// without it and says three engines are missing. Reads files and runs the
    /// staging script on throwaway folders; opens no window.
    /// </summary>
    public sealed class WdspHelperPackagingTests : IDisposable
    {
        private const string Native = @"runtimes\win-x64\native\";
        private const string Helper = "jjflex-wdsp-helper.exe";
        private static readonly string[] Staged =
        {
            Helper, "jjflex-wdsp-helper.SOURCE.txt", "jjflex-wdsp-helper.COPYING.txt", "jjflex-wdsp-helper.WDSP-NOTICE.txt",
            "jjflex-wdsp-helper.FFTW-COPYRIGHT.txt", "jjflex-wdsp-helper.FFTW-AUTHORS.txt",
        };

        private readonly string _scratch = Path.Combine(Path.GetTempPath(), "jjflex-wdsp-pack-" + Guid.NewGuid().ToString("N"));

        public WdspHelperPackagingTests() => Directory.CreateDirectory(_scratch);

        public void Dispose()
        {
            foreach (string f in Directory.EnumerateFiles(_scratch, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(_scratch, recursive: true);
        }

        private static string Root => CaptureMeterSetTests.RepoRoot();
        private static string Read(string name) => File.ReadAllText(Path.Combine(Root, name));

        private static string Pin(string key)
        {
            var m = Regex.Match(Read(Native + "wdsp-helper-pin.txt"), "^" + key + @"=(\S+)\s*$", RegexOptions.Multiline);
            Assert.True(m.Success, "the pin names no " + key);
            return m.Groups[1].Value;
        }

        [Fact]
        public void The_project_copies_the_helper_and_its_notices_and_the_app_looks_where_they_land()
        {
            var items = XDocument.Parse(Read("JJFlexRadio.vbproj")).Descendants().Where(e => e.Name.LocalName == "Content"
                && (string?)e.Attribute("Include") == Native + "jjflex-wdsp-helper.*").ToList();
            var item = Assert.Single(items);
            Assert.Equal("PreserveNewest", (string?)item.Attribute("CopyToOutputDirectory"));
            Assert.Equal(Native + "%(Filename)%(Extension)", (string?)item.Attribute("Link"));
            Assert.Contains("HelperFileName = \"" + Helper + "\"", Read(@"JJFlexWpf\WdspHelperEngine.cs"));
            Assert.All(Staged, f => Assert.StartsWith("jjflex-wdsp-helper.", f));
        }

        [Fact]
        public void The_pin_names_one_public_commit()
        {
            Assert.Matches("^[0-9a-f]{40}$", Pin("commit"));
            Assert.Equal("https://github.com/nromey/jjflex-wdsp-helper", Pin("repository"));
        }

        [Fact]
        public void Git_ignores_every_staged_file_and_tracks_none()
        {
            foreach (string f in Staged)
                Assert.Equal(0, Run("git", Root, "check-ignore", "-q", Native.Replace('\\', '/') + f).Exit);
            Assert.Equal("", Run("git", Root, "ls-files", "*jjflex-wdsp-helper.*", "*libfftw3*").Output.Trim());
            // Positive control: the pin beside them is not ignored.
            Assert.Equal(1, Run("git", Root, "check-ignore", "-q", Native.Replace('\\', '/') + "wdsp-helper-pin.txt").Exit);
        }

        [Fact]
        public void The_installer_leaves_nothing_of_the_helper_out_and_the_uninstaller_agrees()
        {
            string line = Assert.Single(Read("install template.nsi").Split('\n'), l => l.TrimStart().StartsWith("File /r ", StringComparison.Ordinal));
            var left = Regex.Matches(line, "/x \"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
            string list = Regex.Match(Read("generate-deletelist.ps1"), @"\$ExcludePatterns = @\(([^)]*)\)").Groups[1].Value;
            var kept = Regex.Matches(list, "'([^']+)'").Select(m => m.Groups[1].Value).ToList();
            Assert.NotEmpty(left);
            Assert.Equal(left, kept);
            Assert.DoesNotContain(left, p => p.Contains("wdsp", StringComparison.OrdinalIgnoreCase) || p.Contains("fftw", StringComparison.OrdinalIgnoreCase));
        }

        [Theory]
        [InlineData("install.bat", "\"%MAKENSIS%\" install.nsi")]
        [InlineData("build-debug.bat", @"scripts\build-debug-zip.ps1"" -SourceDir")]
        public void A_packager_checks_the_helper_first_and_refuses(string script, string packs)
        {
            string text = Read(script).Replace("\r\n", "\n");
            var check = Regex.Match(text, @"stage-wdsp-helper\.ps1"" -Mode Check -OutputDir ""[^""]+"" \|\| \(\n(?:    echo[^\n]*\n)+    exit /b 12\n\)");
            Assert.True(check.Success, script + " does not refuse with exit code 12 when the helper check fails");
            Assert.True(check.Index < text.IndexOf(packs, StringComparison.Ordinal), script + " packages before it checks the helper");
        }

        [Theory]
        [InlineData("build-debug.bat", "\ndotnet build JJFlexRadio.sln")]
        [InlineData("build-installers.bat", "\n    dotnet build JJFlexRadio.vbproj")]
        public void A_packaging_build_stages_the_helper_before_it_builds(string script, string builds)
        {
            string text = Read(script).Replace("\r\n", "\n");
            int stage = text.IndexOf("\\stage-wdsp-helper.ps1\" || (", StringComparison.Ordinal), build = text.IndexOf(builds, StringComparison.Ordinal);
            Assert.True(stage > 0 && build > 0 && stage < build, script + ": staged at " + stage + ", builds at " + build);
        }

        [Fact]
        public void Check_passes_a_whole_staged_set_and_refuses_a_missing_file_a_swapped_exe_and_another_commit()
        {
            string folder = Path.Combine(_scratch, Native);
            Directory.CreateDirectory(folder);
            Assert.Equal(7, Script("-Mode", "Check", "-OutputDir", _scratch).Exit);

            foreach (string f in Staged) File.WriteAllText(Path.Combine(folder, f), "x");
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("x"))).ToLowerInvariant();
            string source = Path.Combine(folder, "jjflex-wdsp-helper.SOURCE.txt");
            File.WriteAllText(source, "Commit: " + Pin("commit") + "\r\nSHA-256: " + hash + "\r\n");
            var good = Script("-Mode", "Check", "-OutputDir", _scratch);
            Assert.True(good.Exit == 0, good.Output);

            File.Delete(Path.Combine(folder, "jjflex-wdsp-helper.COPYING.txt"));
            var missing = Script("-Mode", "Check", "-OutputDir", _scratch);
            Assert.Equal(7, missing.Exit);
            Assert.Contains("COPYING", missing.Output);
            File.WriteAllText(Path.Combine(folder, "jjflex-wdsp-helper.COPYING.txt"), "x");

            File.WriteAllText(Path.Combine(folder, Helper), "another build");
            Assert.Equal(8, Script("-Mode", "Check", "-OutputDir", _scratch).Exit);
            File.WriteAllText(Path.Combine(folder, Helper), "x");

            File.WriteAllText(source, "Commit: " + new string('0', 40) + "\r\nSHA-256: " + hash + "\r\n");
            Assert.Equal(8, Script("-Mode", "Check", "-OutputDir", _scratch).Exit);
        }

        [Fact]
        public void Stage_refuses_an_absent_helper_a_dirty_tree_and_a_build_that_is_not_the_pin_and_stages_nothing()
        {
            string repo = Path.Combine(_scratch, "helper"), native = Path.Combine(_scratch, "native");
            Directory.CreateDirectory(repo);
            Directory.CreateDirectory(native);
            Assert.Equal(2, Script("-HelperRepo", repo, "-NativeDir", native).Exit);

            string build = Path.Combine(repo, "build", "x64-Release");
            Directory.CreateDirectory(build);
            File.WriteAllText(Path.Combine(build, Helper), "no version in here");
            File.WriteAllText(Path.Combine(repo, ".gitignore"), "/build/\n");
            Assert.Equal(0, Run("git", repo, "init", "-q").Exit);
            Assert.Equal(4, Script("-HelperRepo", repo, "-NativeDir", native).Exit);

            Assert.Equal(0, Run("git", repo, "add", ".gitignore").Exit);
            var commit = Run("git", repo, "-c", "user.name=test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "t");
            Assert.True(commit.Exit == 0, commit.Output);
            Assert.Equal(3, Script("-HelperRepo", repo, "-NativeDir", native).Exit);
            Assert.Empty(Directory.GetFiles(native));
        }

        private static (int Exit, string Output) Script(params string[] args) =>
            Run(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"), Root,
                new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(Root, "scripts", "stage-wdsp-helper.ps1") }.Concat(args).ToArray());

        private static (int Exit, string Output) Run(string file, string folder, params string[] args)
        {
            var psi = new ProcessStartInfo(file)
            { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (string a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var error = p.StandardError.ReadToEndAsync();
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return (p.ExitCode, output + error.Result);
        }
    }
}
