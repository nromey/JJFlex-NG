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
            foreach (string f in Staged.Where(f => !f.EndsWith("SOURCE.txt"))) Assert.Matches("^[0-9a-f]{64}$", Pin(Regex.Escape(f)));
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

        /// <summary>
        /// The real script over a throwaway tree with a pin of its own, because no
        /// test can make a file with the real helper's hash.
        /// </summary>
        [Fact]
        public void Check_compares_every_file_with_the_pin_and_believes_nothing_in_the_output()
        {
            string tree = Path.Combine(_scratch, "tree"), folder = Path.Combine(_scratch, "out", Native);
            Directory.CreateDirectory(Path.Combine(tree, "scripts"));
            Directory.CreateDirectory(Path.Combine(tree, Native));
            Directory.CreateDirectory(folder);
            foreach (string f in new[] { "stage-wdsp-helper.ps1", "wdsp-helper-source-notice.txt" })
                File.Copy(Path.Combine(Root, "scripts", f), Path.Combine(tree, "scripts", f));
            var hashed = Staged.Where(f => !f.EndsWith("SOURCE.txt")).ToList();
            string commit = new string('a', 40);
            File.WriteAllText(Path.Combine(tree, Native, "wdsp-helper-pin.txt"), "# a comment=ignored\nrepository=https://example.invalid/helper\ncommit=" + commit + "\n"
                + string.Concat(hashed.Select(f => f + "=" + Sha("good " + f) + "\n")));
            string Source(string exeHash) => File.ReadAllText(Path.Combine(Root, "scripts", "wdsp-helper-source-notice.txt")).Trim()
                + "\r\n\r\nRepository: https://example.invalid/helper\r\nCommit: " + commit + "\r\nSource: https://example.invalid/helper/tree/" + commit
                + "\r\nSHA-256: " + exeHash + "\r\n";
            void Whole()
            {
                foreach (string f in hashed) File.WriteAllText(Path.Combine(folder, f), "good " + f);
                File.WriteAllText(Path.Combine(folder, "jjflex-wdsp-helper.SOURCE.txt"), Source(Sha("good " + Helper)));
            }
            (int Exit, string Output) Check() => ScriptAt(tree, "-Mode", "Check", "-OutputDir", Path.Combine(_scratch, "out"));

            Assert.Equal(7, Check().Exit);
            Whole();
            var good = Check();
            Assert.True(good.Exit == 0, good.Output);

            foreach (string f in Staged)
            {
                Whole();
                File.WriteAllText(Path.Combine(folder, f), "");
                var emptied = Check();
                Assert.True(emptied.Exit == 8, f + " emptied: exit " + emptied.Exit);
                Assert.Contains(f, emptied.Output);
                File.Delete(Path.Combine(folder, f));
                Assert.Equal(7, Check().Exit);
            }

            // Another program with a SOURCE file that vouches for it.
            Whole();
            File.WriteAllText(Path.Combine(folder, Helper), "another program");
            File.WriteAllText(Path.Combine(folder, "jjflex-wdsp-helper.SOURCE.txt"), Source(Sha("another program")));
            Assert.Equal(8, Check().Exit);
        }

        private static string Sha(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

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

        [Fact]
        public void The_debug_zip_gets_the_helpers_source_before_it_is_made_and_refuses_without_it()
        {
            string text = Read("build-debug.bat").Replace("\r\n", "\n");
            var source = Regex.Match(text, @"stage-wdsp-helper\.ps1"" -Mode Source -OutputDir ""%CD%\\%BIN_DIR%"" \|\| \(\n(?:    echo[^\n]*\n)+    exit /b 12\n\)");
            Assert.True(source.Success, "build-debug.bat does not refuse with exit code 12 when the source is not there");
            int manifest = text.IndexOf(@"%~dp0generate-install-manifest.ps1"" -OutputDir", StringComparison.Ordinal), notes = text.LastIndexOf(@"\build-debug-notes.ps1"" -Version", StringComparison.Ordinal);
            int zipped = text.IndexOf(@"scripts\build-debug-zip.ps1"" -SourceDir", StringComparison.Ordinal);
            Assert.True(source.Index < notes && notes < manifest && manifest < zipped, "the manifest is written again after everything is in the folder, then zipped");
        }

        /// <summary>The real script and real git, over a throwaway helper with a pin of its own.</summary>
        [Fact]
        public void Source_writes_the_whole_pinned_commit_and_refuses_anything_less()
        {
            string tree = Path.Combine(_scratch, "tree"), repo = Path.Combine(_scratch, "helper"), dest = Path.Combine(_scratch, "out");
            string zip = Path.Combine(dest, "jjflex-wdsp-helper-source.zip");
            foreach (string d in new[] { Path.Combine(tree, "scripts"), Path.Combine(tree, Native), Path.Combine(repo, "src"), dest }) Directory.CreateDirectory(d);
            foreach (string f in new[] { "stage-wdsp-helper.ps1", "wdsp-helper-source-notice.txt" })
                File.Copy(Path.Combine(Root, "scripts", f), Path.Combine(tree, "scripts", f));
            string Commit()
            {
                Assert.Equal(0, Run("git", repo, "add", "-A").Exit);
                var c = Run("git", repo, "-c", "user.name=test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "t");
                Assert.True(c.Exit == 0, c.Output);
                return Run("git", repo, "rev-parse", "HEAD").Output.Trim();
            }
            void PinTo(string commit) => File.WriteAllText(Path.Combine(tree, Native, "wdsp-helper-pin.txt"), "repository=https://example.invalid/helper\ncommit=" + commit + "\n"
                + string.Concat(Staged.Where(f => !f.EndsWith("SOURCE.txt")).Select(f => f + "=" + Sha(f) + "\n")));
            (int Exit, string Output) Source() => ScriptAt(tree, "-Mode", "Source", "-OutputDir", dest, "-HelperRepo", repo);

            Assert.Equal(0, Run("git", repo, "init", "-q").Exit);
            File.WriteAllText(Path.Combine(repo, "COPYING"), "licence");
            File.WriteAllText(Path.Combine(repo, "src", "main.c"), "pinned\n");
            File.WriteAllText(Path.Combine(repo, "build.cmd"), "@echo off\necho hello\n");
            byte[] data = Enumerable.Range(0, 70000).Select(i => (byte)(i * 7 % 256)).ToArray();
            File.WriteAllBytes(Path.Combine(repo, "model.bin"), data);
            File.WriteAllText(Path.Combine(repo, ".gitattributes"), "*.cmd text eol=crlf\n");
            string pinned = Commit();
            File.WriteAllText(Path.Combine(repo, "src", "main.c"), "later\n");
            string later = Commit();
            PinTo(pinned);
            // git answers with the later commit when asked for the pinned one, unless it is told not to.
            Assert.Equal(0, Run("git", repo, "replace", pinned, later).Exit);
            Assert.Equal("later", Run("git", repo, "show", pinned + ":src/main.c").Output.Trim());
            var good = Source();
            Assert.True(good.Exit == 0, good.Output);
            using (var archive = System.IO.Compression.ZipFile.OpenRead(zip))
            {
                Assert.Equal(new[] { ".gitattributes", "COPYING", "build.cmd", "model.bin", "src/main.c" }, archive.Entries.Select(e => e.FullName).Where(n => !n.EndsWith('/')).OrderBy(n => n, StringComparer.Ordinal));
                using var reader = new StreamReader(archive.GetEntry("src/main.c")!.Open());
                Assert.Equal("pinned\n", reader.ReadToEnd());
                using var batch = new StreamReader(archive.GetEntry("build.cmd")!.Open());
                Assert.Equal("@echo off\r\necho hello\r\n", batch.ReadToEnd());
                using var model = new MemoryStream();
                using (var from = archive.GetEntry("model.bin")!.Open()) from.CopyTo(model);
                Assert.Equal(data, model.ToArray());
            }

            // A filter in this computer's git settings changes one source file on its way into the zip; so does a line ending rule.
            string attributes = Path.Combine(_scratch, "attributes");
            Assert.Equal(0, Run("git", repo, "config", "core.attributesFile", attributes.Replace('\\', '/')).Exit);
            Assert.Equal(0, Run("git", repo, "config", "filter.review.smudge", "sed s/pinned/changed/").Exit);
            foreach (string rule in new[] { "src/main.c filter=review\n", "*.c text eol=crlf\n" })
            {
                File.WriteAllText(attributes, rule);
                var changed = Source();
                Assert.True(changed.Exit == 9, rule + changed.Output);
                Assert.Contains("src/main.c", changed.Output);
                Assert.False(File.Exists(zip));
            }
            File.WriteAllText(attributes, "");
            Assert.Equal(0, Source().Exit);

            // A commit git leaves a file out of when it archives, then a commit that is not there. Neither leaves the last zip behind.
            File.WriteAllText(Path.Combine(repo, ".gitattributes"), "src/main.c export-ignore\n");
            PinTo(Commit());
            Assert.Equal(9, Source().Exit);
            Assert.False(File.Exists(zip));
            PinTo(new string('a', 40));
            Assert.Equal(9, Source().Exit);
            Assert.False(File.Exists(zip));
        }

        private static (int Exit, string Output) Script(params string[] args) => ScriptAt(Root, args);

        private static (int Exit, string Output) ScriptAt(string tree, params string[] args) =>
            Run(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"), Root,
                new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(tree, "scripts", "stage-wdsp-helper.ps1") }.Concat(args).ToArray());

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
