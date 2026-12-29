using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #768, step 2: where a runtime installed outside JJ Flexible's folder finds
/// its own helper libraries. Two tiny libraries written here, byte by byte, one
/// needing the other: they hold no code of anybody else's.
/// </summary>
public sealed class NvidiaLoaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "jjnvload-" + Guid.NewGuid().ToString("N"));
    private readonly string _tag = Guid.NewGuid().ToString("N")[..12];

    public NvidiaLoaderTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        // A library that loaded stays loaded, and its file stays with it.
        try { Directory.Delete(_root, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Answer();

    private sealed record Bound(Answer Ask);
    private static Bound Bind(NativeEngineLibrary.Exports e) => new(e.Bind<Answer>("jj_answer"));

    /// <summary>Loaded as NVIDIA's runtime is.</summary>
    private static Bound Apart(string path) => NativeEngineLibrary.LoadApart(path, "t", Bind, NativeEngineLibrary.OnlyBesideItselfOrInSystem32);

    /// <summary>A library in <paramref name="folder"/> that needs a helper named <paramref name="helper"/>.</summary>
    private string Main(string folder, string helper)
    {
        Directory.CreateDirectory(Path.Combine(_root, folder));
        string path = Path.Combine(_root, folder, "main-" + folder + "-" + _tag + ".dll");
        File.WriteAllBytes(path, TinyLibrary.NeedsHelper(helper));
        return path;
    }

    [Fact]
    public void A_helper_beside_the_library_is_found_and_one_from_System32_too()
    {
        string helper = "helper-" + _tag + ".dll";
        string main = Main("beside", helper);
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(main)!, helper), TinyLibrary.Answers(768));
        Assert.Equal(768, Apart(main).Ask());

        // kernel32 is in System32 and has nothing to do with this folder.
        string system = Main("system", "kernel32.dll!GetCurrentProcessId");
        Assert.Equal(Environment.ProcessId, Apart(system).Ask());
    }

    [Fact]
    public void A_helper_on_PATH_is_refused_when_asked_for_and_found_by_every_other_load_as_before()
    {
        string helper = "onpath-" + _tag + ".dll";
        string elsewhere = Path.Combine(_root, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllBytes(Path.Combine(elsewhere, helper), TinyLibrary.Answers(5));
        string main = Main("path", helper);
        string? path = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", elsewhere + ";" + path);
        try
        {
            Assert.Throws<DllNotFoundException>(() => Apart(main));
            Assert.Equal(0, NativeEngineLibrary.BindingCount(main));
            // The same file, loaded as every other engine's library is: Windows' usual order still finds it.
            Assert.Equal(5, NativeEngineLibrary.Load(main, "t", Bind).Ask());
        }
        finally { Environment.SetEnvironmentVariable("PATH", path); }
    }

    [Fact]
    public void A_helper_beside_the_application_is_refused()
    {
        string helper = "beside-app-" + _tag + ".dll";
        // The process's own folder: the one that holds the test host.
        string own = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, helper);
        File.WriteAllBytes(own, TinyLibrary.Answers(6));
        try
        {
            string main = Main("app", helper);
            Assert.Throws<DllNotFoundException>(() => Apart(main));
            Assert.Equal(6, NativeEngineLibrary.Load(main, "t", Bind).Ask());   // positive control
            NativeLibrary.Free(NativeEngineLibrary.HandleOf(main));             // so the helper's file can go
        }
        finally
        {
            try { File.Delete(own); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Another program's software in this process has loaded a library with a helper's name: Windows uses that one. It is written down with its path, and not refused.</summary>
    [Fact]
    public void A_helper_already_loaded_from_another_folder_is_written_down()
    {
        string foreign = "helper-" + _tag + ".dll", own = "own-" + _tag + ".dll";
        string elsewhere = Path.Combine(_root, "somebody-elses");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllBytes(Path.Combine(elsewhere, foreign), TinyLibrary.Answers(5));
        string[] LinesOfLoading(string folder, string helper)
        {
            string main = Main(folder, helper);
            File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(main)!, helper), TinyLibrary.Answers(768));
            using var trace = new HelperTestRig.TraceCapture();
            Assert.Throws<EntryPointNotFoundException>(() => JJFlexWpf.NvidiaAfxApi.From(main));  // it is loaded; it is not NVIDIA's
            return trace.Lines.Where(l => l.StartsWith("NvidiaAfxApi:", StringComparison.Ordinal) && l.Contains(_tag, StringComparison.Ordinal)).ToArray();
        }
        Assert.Empty(LinesOfLoading("all-its-own", own));
        nint other = NativeLibrary.Load(Path.Combine(elsewhere, foreign));
        try { Assert.EndsWith(Path.Combine("somebody-elses", foreign), Assert.Single(LinesOfLoading("not-its-own", foreign)), StringComparison.OrdinalIgnoreCase); }
        finally { NativeLibrary.Free(other); }
    }

    /// <summary>The same when the runtime has no copy of its own: one of the names it is known to need, taken from another folder, is still written down.</summary>
    [Fact]
    public void A_helper_missing_beside_the_runtime_and_loaded_from_another_folder_is_written_down()
    {
        const string helper = "cufft64_11.dll";                 // the name only: the file is one of the tiny ones
        string elsewhere = Path.Combine(_root, "elsewhere-" + _tag);
        Directory.CreateDirectory(elsewhere);
        File.WriteAllBytes(Path.Combine(elsewhere, helper), TinyLibrary.Answers(5));
        nint other = NativeLibrary.Load(Path.Combine(elsewhere, helper));
        try
        {
            string main = Main("without-its-own", helper);
            using var trace = new HelperTestRig.TraceCapture();
            Assert.Throws<EntryPointNotFoundException>(() => JJFlexWpf.NvidiaAfxApi.From(main)); // Windows loaded it, with the other's helper
            Assert.EndsWith(Path.Combine("elsewhere-" + _tag, helper), Assert.Single(trace.Lines, l => l.StartsWith("NvidiaAfxApi:", StringComparison.Ordinal) && l.Contains(_tag, StringComparison.Ordinal)), StringComparison.OrdinalIgnoreCase);
        }
        finally { NativeLibrary.Free(other); }
    }

    /// <summary>A load that does not come back, or whose binding or refusal does not, keeps no other engine from loading or being found.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void While_its_load_hangs_every_other_library_still_loads_and_is_found(bool inTheLoad)
    {
        string slow = Main("slow", "kernel32.dll!GetCurrentProcessId"), other = Main("other", "kernel32.dll!GetCurrentProcessId"), known = Main("known", "kernel32.dll!GetCurrentProcessId");
        var before = NativeEngineLibrary.Load(known, "t", Bind);
        using var inside = new ManualResetEventSlim();
        using var let = new ManualResetEventSlim();
        void Hang() { inside.Set(); let.Wait(); }
        var stuck = Task.Factory.StartNew(() => NativeEngineLibrary.LoadApart(slow, "t",
            e => { if (!inTheLoad) Hang(); return Bind(e); },
            p => { if (inTheLoad) Hang(); return NativeEngineLibrary.OnlyBesideItselfOrInSystem32(p); }), TaskCreationOptions.LongRunning);
        try
        {
            Assert.True(inside.Wait(20_000));
            var others = Task.Factory.StartNew(() =>
            {
                Assert.Same(before, NativeEngineLibrary.Load(known, "t", Bind));
                Assert.Equal(Environment.ProcessId, NativeEngineLibrary.Load(other, "t", Bind).Ask());
                Assert.NotNull(NativeEngineLibrary.TryLoad(other, "second", Bind, out bool loaded));
                Assert.True(loaded);
                Assert.NotEmpty(NativeEngineLibrary.BoundNames);
                Assert.Equal(0, NativeEngineLibrary.BindingCount(slow));
            }, TaskCreationOptions.LongRunning);
            Assert.True(others.Wait(10_000), "another engine's library waited for it");
        }
        finally { let.Set(); }
        Assert.True(stuck.Wait(20_000));
        Assert.Equal(Environment.ProcessId, stuck.Result.Ask());
        Assert.Same(stuck.Result, Apart(slow));
    }

    [Fact]
    public void Two_at_once_get_the_same_one_and_what_is_refused_or_not_kept_is_let_go()
    {
        string main = Main("twice", "kernel32.dll!GetCurrentProcessId");
        using var both = new Barrier(2);
        Bound Load() => NativeEngineLibrary.LoadApart(main, "t", e => { Assert.True(both.SignalAndWait(20_000)); return Bind(e); }, NativeEngineLibrary.OnlyBesideItselfOrInSystem32);
        var one = Task.Factory.StartNew(Load, TaskCreationOptions.LongRunning);
        var two = Task.Factory.StartNew(Load, TaskCreationOptions.LongRunning);
        Assert.True(Task.WaitAll(new Task[] { one, two }, 20_000));
        Assert.Same(one.Result, two.Result);
        Assert.Equal(1, NativeEngineLibrary.BindingCount(main));
        NativeLibrary.Free(NativeEngineLibrary.HandleOf(main));
        File.Delete(main);                                      // it was held once, not twice

        string refused = Main("refused", "kernel32.dll!GetCurrentProcessId");
        Assert.Throws<EntryPointNotFoundException>(() => NativeEngineLibrary.LoadApart(refused, "t", e => e.Bind<Answer>("not_there"), NativeEngineLibrary.OnlyBesideItselfOrInSystem32));
        Assert.Equal(0, NativeEngineLibrary.BindingCount(refused));
        File.Delete(refused);
    }

    [Fact]
    public void Only_NVIDIAs_runtime_is_loaded_that_way_and_nothing_changes_the_search_for_the_whole_process()
    {
        var sources = RepositoryFiles().Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".vb", StringComparison.Ordinal))
            .Where(f => !f.StartsWith("JJFlexWpf.Tests/", StringComparison.Ordinal) && !f.StartsWith("FlexLib_API/", StringComparison.Ordinal)).ToList();
        string Text(string f) => File.ReadAllText(Path.Combine(Root(), f));
        Assert.Equal(new[] { "JJFlexWpf/NativeEngineLibrary.cs", "JJFlexWpf/NvidiaAfxApi.cs" },
            sources.Where(f => Text(f).Contains("OnlyBesideItselfOrInSystem32", StringComparison.Ordinal)).Order());
        foreach (string whole in new[] { "SetDllDirectory", "AddDllDirectory", "SetDefaultDllDirectories" })
            Assert.DoesNotContain(sources.Where(f => f.StartsWith("JJFlexWpf/", StringComparison.Ordinal)), f => Text(f).Contains(whole + "(", StringComparison.Ordinal));
    }

    internal static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }

    /// <summary>What the repository holds, and what is new in this checkout and not ignored.</summary>
    internal static IReadOnlyList<string> RepositoryFiles()
    {
        var files = new List<string>();
        foreach (string arguments in new[] { "ls-files -z", "ls-files -z --others --exclude-standard" })
        {
            using var git = Process.Start(new ProcessStartInfo("git", arguments)
            {
                WorkingDirectory = Root(), RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8,
            })!;
            files.AddRange(git.StandardOutput.ReadToEnd().Split('\0', StringSplitOptions.RemoveEmptyEntries));
            git.WaitForExit();
        }
        return files;
    }

    /// <summary>
    /// The smallest 64-bit library Windows will load: one section holding one
    /// exported function, <c>jj_answer</c>, that gives a number itself or
    /// passes the question to a helper's function.
    /// </summary>
    private static class TinyLibrary
    {
        private const int Section = 0x1000, Raw = 0x200;

        public static byte[] Answers(int number) => Build(null, null, number);

        /// <param name="helper">The helper's file name, and after an exclamation mark its function when that is not <c>jj_answer</c>.</param>
        public static byte[] NeedsHelper(string helper)
        {
            var parts = helper.Split('!');
            return Build(parts[0], parts.Length > 1 ? parts[1] : "jj_answer", 0);
        }

        private static byte[] Build(string? helper, string? function, int number)
        {
            var body = new byte[0x200];
            void U16(int at, int v) => BitConverter.GetBytes((ushort)v).CopyTo(body, at);
            void U32(int at, int v) => BitConverter.GetBytes(v).CopyTo(body, at);
            void Text(int at, string s) => Encoding.ASCII.GetBytes(s).CopyTo(body, at);
            const int Code = 0x00, Export = 0x10, Relocations = 0x70, Import = 0x80, Lookup = 0xB0, Addresses = 0xC0, HintName = 0xD0, HelperName = 0x110;

            if (helper == null) { body[Code] = 0xB8; U32(Code + 1, number); body[Code + 5] = 0xC3; }              // mov eax, number; ret
            else { body[Code] = 0xFF; body[Code + 1] = 0x25; U32(Code + 2, Addresses - (Code + 6)); }             // jmp [the helper's function]

            U32(Export + 12, Section + Export + 0x30);                                                           // the library's name
            U32(Export + 16, 1); U32(Export + 20, 1); U32(Export + 24, 1);                                       // first ordinal, one function, one name
            U32(Export + 28, Section + Export + 0x28); U32(Export + 32, Section + Export + 0x2C); U32(Export + 36, Section + Export + 0x3E);
            U32(Export + 0x28, Section + Code); U32(Export + 0x2C, Section + Export + 0x40);
            Text(Export + 0x30, "tiny.dll"); Text(Export + 0x40, "jj_answer");

            U32(Relocations, Section); U32(Relocations + 4, 12);                                                  // one block of nothing: it may be loaded anywhere

            if (helper != null)
            {
                U32(Import, Section + Lookup); U32(Import + 12, Section + HelperName); U32(Import + 16, Section + Addresses);
                U32(Lookup, Section + HintName); U32(Addresses, Section + HintName);
                Text(HintName + 2, function!); Text(HelperName, helper);
            }

            var file = new byte[Raw + body.Length];
            void F16(int at, int v) => BitConverter.GetBytes((ushort)v).CopyTo(file, at);
            void F32(int at, int v) => BitConverter.GetBytes(v).CopyTo(file, at);
            file[0] = (byte)'M'; file[1] = (byte)'Z'; F32(0x3C, 0x40);
            F32(0x40, 0x4550);
            F16(0x44, 0x8664); F16(0x46, 1); F16(0x54, 0xF0); F16(0x56, 0x2022);                                 // x64, one section, a library
            const int Optional = 0x58;
            F16(Optional, 0x20B); F32(Optional + 4, body.Length); F32(Optional + 20, Section);
            BitConverter.GetBytes(0x180000000L).CopyTo(file, Optional + 24);
            F32(Optional + 32, 0x1000); F32(Optional + 36, 0x200);
            F16(Optional + 40, 6); F16(Optional + 48, 6);
            F32(Optional + 56, 0x2000); F32(Optional + 60, Raw);
            F16(Optional + 68, 3); F16(Optional + 70, 0x160);                                                     // console; may move, no-execute aware
            BitConverter.GetBytes(0x100000L).CopyTo(file, Optional + 72); BitConverter.GetBytes(0x1000L).CopyTo(file, Optional + 80);
            BitConverter.GetBytes(0x100000L).CopyTo(file, Optional + 88); BitConverter.GetBytes(0x1000L).CopyTo(file, Optional + 96);
            F32(Optional + 108, 16);
            F32(Optional + 112, Section + Export); F32(Optional + 116, 0x5A);
            if (helper != null) { F32(Optional + 120, Section + Import); F32(Optional + 124, 40); F32(Optional + 112 + 12 * 8, Section + Addresses); F32(Optional + 116 + 12 * 8, 16); }
            F32(Optional + 112 + 5 * 8, Section + Relocations); F32(Optional + 116 + 5 * 8, 12);
            const int Table = Optional + 0xF0;
            Encoding.ASCII.GetBytes(".tiny").CopyTo(file, Table);
            F32(Table + 8, body.Length); F32(Table + 12, Section); F32(Table + 16, body.Length); F32(Table + 20, Raw);
            F32(Table + 36, unchecked((int)0xE0000060));                                                          // code and data, read, write, execute
            body.CopyTo(file, Raw);
            return file;
        }
    }
}
