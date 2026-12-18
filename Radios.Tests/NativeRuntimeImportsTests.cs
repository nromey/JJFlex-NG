using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// No native DLL we ship may need a C runtime Windows does not carry
    /// (#1266). <c>libopus.dll</c> imported <c>VCRUNTIME140.dll</c>, which the
    /// installer never installs, so on a machine without the Visual C++
    /// redistributable Opus, and remote audio with it, would fail to load.
    /// This machine never showed it because the redistributable is installed
    /// for other programs.
    /// </summary>
    /// <remarks>
    /// <para>Reads each DLL's IMPORT TABLE (and its delay-load table), not its
    /// bytes: a string scan also finds a runtime's name in a message or a
    /// manifest. Covers every <c>runtimes/*/native/*.dll</c>.</para>
    /// <para>Allowed: the Windows system DLLs, including the universal C
    /// runtime's <c>api-ms-win-crt-*</c> set and <c>ucrtbase.dll</c>, which are
    /// part of Windows 10 and 11. Refused: the redistributable's own DLLs,
    /// <c>VCRUNTIME*</c>, <c>MSVCP*</c>, the older numbered <c>MSVCRnnn</c>,
    /// <c>VCOMP*</c> and <c>CONCRT*</c>. (<c>msvcrt.dll</c> itself is a system
    /// DLL and passes.)</para>
    /// <para>The fix for a DLL this refuses is to rebuild it with the static
    /// runtime; Opus's recipe is <c>tools/native-build/build-opus.bat</c>.</para>
    /// </remarks>
    public class NativeRuntimeImportsTests
    {
        private static readonly Regex NonSystemRuntime = new(
            @"^(vcruntime\d.*|msvcp\d.*|msvcr\d+[a-z_]*|vcomp\d.*|concrt\d.*)\.dll$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Whether <paramref name="dll"/> is a C runtime DLL Windows does not carry.</summary>
        internal static bool IsNonSystemRuntime(string dll) => NonSystemRuntime.IsMatch(dll.Trim());

        [Theory]
        [InlineData("VCRUNTIME140.dll", true)]
        [InlineData("vcruntime140_1.dll", true)]
        [InlineData("MSVCP140.dll", true)]
        [InlineData("msvcp140_atomic_wait.dll", true)]
        [InlineData("MSVCR120.dll", true)]
        [InlineData("VCOMP140.DLL", true)]
        [InlineData("concrt140.dll", true)]
        [InlineData("KERNEL32.dll", false)]
        [InlineData("api-ms-win-crt-heap-l1-1-0.dll", false)]
        [InlineData("api-ms-win-crt-runtime-l1-1-0.dll", false)]
        [InlineData("ucrtbase.dll", false)]
        [InlineData("msvcrt.dll", false)]
        [InlineData("USER32.dll", false)]
        [InlineData("WINMM.dll", false)]
        public void The_rule_refuses_only_the_redistributables_runtime(string dll, bool refused)
            => Assert.Equal(refused, IsNonSystemRuntime(dll));

        [Fact]
        public void No_shipped_native_DLL_imports_a_C_runtime_Windows_does_not_carry()
        {
            var dlls = ShippedNativeDlls();
            // A floor, so a moved folder is not a quiet pass: six per arch on 2026-12-15.
            Assert.True(dlls.Count >= 10, "found only " + dlls.Count + " native DLLs under runtimes/*/native");

            var offenders = new List<string>();
            foreach (string path in dlls)
            {
                var imports = ImportedDlls(path);
                // Positive control that the table was really read: every one
                // of these imports something from KERNEL32.
                Assert.Contains(imports, d => d.Equals("KERNEL32.dll", StringComparison.OrdinalIgnoreCase));
                foreach (string d in imports.Where(IsNonSystemRuntime))
                    offenders.Add(Relative(path) + " imports " + d);
            }
            Assert.True(offenders.Count == 0,
                "these native DLLs need the Visual C++ redistributable, which the installer does not install; "
                + "rebuild them with the static C runtime:\n" + string.Join("\n", offenders));
        }

        /// <summary>
        /// Every DLL named in <paramref name="path"/>'s import table and
        /// delay-load import table.
        /// </summary>
        internal static List<string> ImportedDlls(string path)
        {
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            var headers = pe.PEHeaders;
            Assert.True(headers.PEHeader != null, path + " has no PE optional header");
            var names = new List<string>();

            // IMAGE_IMPORT_DESCRIPTOR: 20 bytes, the name's RVA at offset 12; ends at an all-zero entry.
            var imports = headers.PEHeader!.ImportTableDirectory;
            if (imports.RelativeVirtualAddress != 0)
                for (int at = imports.RelativeVirtualAddress; ; at += 20)
                {
                    int nameRva = ReadInt32(pe, at + 12);
                    if (nameRva == 0 && ReadInt32(pe, at) == 0 && ReadInt32(pe, at + 16) == 0) break;
                    names.Add(ReadAscii(pe, nameRva));
                }

            // ImgDelayDescr: 32 bytes, attributes at 0, the name at 4 (an RVA when
            // bit 0 of the attributes is set, which every current linker writes).
            var delay = headers.PEHeader.DelayImportTableDirectory;
            if (delay.RelativeVirtualAddress != 0)
                for (int at = delay.RelativeVirtualAddress; ; at += 32)
                {
                    int attributes = ReadInt32(pe, at);
                    int name = ReadInt32(pe, at + 4);
                    if (name == 0) break;
                    Assert.True((attributes & 1) == 1, path + " has an old-style delay-load descriptor this test cannot read");
                    names.Add(ReadAscii(pe, name));
                }
            return names;
        }

        private static int ReadInt32(PEReader pe, int rva)
        {
            var block = pe.GetSectionData(rva);
            Assert.True(block.Length >= 4, "RVA 0x" + rva.ToString("X") + " is outside every section");
            return block.GetReader().ReadInt32();
        }

        private static string ReadAscii(PEReader pe, int rva)
        {
            var reader = pe.GetSectionData(rva).GetReader();
            var sb = new StringBuilder();
            for (byte b; reader.RemainingBytes > 0 && (b = reader.ReadByte()) != 0;) sb.Append((char)b);
            return sb.ToString();
        }

        private static List<string> ShippedNativeDlls()
        {
            string runtimes = Path.Combine(RepoRoot(), "runtimes");
            Assert.True(Directory.Exists(runtimes), "runtimes/ not found at " + runtimes);
            return Directory.GetDirectories(runtimes)
                .Select(d => Path.Combine(d, "native"))
                .Where(Directory.Exists)
                .SelectMany(d => Directory.GetFiles(d, "*.dll"))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static string Relative(string path) => Path.GetRelativePath(RepoRoot(), path).Replace('\\', '/');

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) return dir.FullName;
                dir = dir.Parent;
            }
            return AppContext.BaseDirectory;
        }
    }
}
