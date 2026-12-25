using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// What the installer does about a copy that is already there (#1506), and
    /// where it refuses to install. Reads the template; runs nothing. The
    /// behaviour itself is proved in Windows Sandbox (tools/install-sandbox).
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
            Assert.Matches(new Regex("ReadRegStr \\$R9 HKLM \"SOFTWARE\\\\MYPGM\" \"Install_Dir\"[\\s\\S]*Call CopyKind\\s+Pop \\$R8\\s+\\$\\{If\\} \\$R8 == \"64\"\\s+StrCpy \\$INSTDIR \\$R9"), init);
        }

        [Fact]
        public void An_old_32_bit_copy_is_removed_before_the_section_writes_anything()
        {
            string section = Between(Template, "Section \"MYPGM (required)\"", "SectionEnd");
            int remove = section.IndexOf("!insertmacro EachOldFolder RemoveOldCopy", StringComparison.Ordinal);
            Assert.True(remove > 0);
            foreach (string writes in new[] { "SetOutPath", "File /r", "WriteRegStr", "WriteUninstaller" })
                Assert.True(section.IndexOf(writes, StringComparison.Ordinal) > remove, writes + " comes before the old copy is removed");
            string removal = Between(Template, "Function RemoveOldCopy", "FunctionEnd");
            Assert.Contains("ExecWait '\"$R0\\uninstall.exe\" /S _?=$R0'", removal);
        }

        [Fact]
        public void The_old_folder_is_never_removed_by_force_and_no_name_leaves_it()
        {
            Assert.DoesNotContain("RMDir /r", Template);
            var lines = Read("old-32bit-files.nsh").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != ';').ToList();
            Assert.All(lines, l => Assert.Matches("^(Delete|RMDir) \"\\$R0\\\\[^\"*?]+\"$", l));
            Assert.DoesNotContain(lines, l => l.Contains(".."));
            Assert.Contains("Delete \"$R0\\JJFlexRadio.exe\"", lines);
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
