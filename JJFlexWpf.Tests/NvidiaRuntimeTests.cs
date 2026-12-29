using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #768, step 1: where NVIDIA's runtime is looked for, and the first reason that
/// keeps NVIDIA noise reduction from running. Over a pretend computer, so the
/// tests mean the same on one with no card; nothing of NVIDIA's is loaded.
/// </summary>
public sealed class NvidiaRuntimeTests
{
    public NvidiaRuntimeTests() => NoiseReductionPerChannelTests.AssertWindowless();

    private static readonly string ProgramFilesFolder = Path.Combine(@"X:\Program Files", "NVIDIA Corporation", "NVIDIA Audio Effects SDK");
    private static Unavailability Reason(NvidiaRuntime r) => r.Look("test").Reason;

    /// <summary>An engine fails, and the look that follows ends.</summary>
    private static Unavailability Failed(NvidiaRuntime r, Unavailability reason, string detail)
    {
        r.NoteFailure(reason, detail);
        Assert.True(SpinWait.SpinUntil(() => !r.AfterLook(() => { }), 10_000));
        return r.Probe();
    }

    [Fact]
    public void Every_rung_gives_its_own_reason_and_putting_it_right_reaches_the_next()
    {
        // Everything wrong at once; then the reasons are put right in order.
        var e = new PretendNvidiaEnvironment { Adapters = new() { new(PretendNvidiaEnvironment.OtherAdapter, "31.0.101.5590") } };
        var r = new NvidiaRuntime(e);
        Assert.Equal(Unavailability.NoSupportedGpu, Reason(r));

        e.Adapters = new() { new(PretendNvidiaEnvironment.OtherAdapter, "31.0.101.5590"), new(PretendNvidiaEnvironment.Card, "32.0.15.7260") };
        Assert.Equal(Unavailability.CardLost, Failed(r, Unavailability.CardLost, "status 14"));
        // The operator asks again: the card is given another chance, and is then found too old.
        AskedAgain(r);
        Assert.Equal(Unavailability.GpuTooOld, Failed(r, Unavailability.GpuTooOld, "status 11"));
        // Asking again does not make a card newer; another card does.
        AskedAgain(r);
        Assert.Equal(Unavailability.GpuTooOld, r.Probe());
        e.Adapters = new() { new(PretendNvidiaEnvironment.Card + "9", "32.0.15.7260") };
        Assert.Equal(Unavailability.DriverTooOld, Reason(r));
        e.Adapters = new() { new(PretendNvidiaEnvironment.Card + "9", "32.0.15.7261") };
        Assert.Equal(Unavailability.RuntimeMissing, Reason(r));
        e.Install(ProgramFilesFolder, "1.6.1.1", model: false);
        Assert.Equal(Unavailability.RuntimeTooOld, Reason(r));
        e.Install(ProgramFilesFolder, "1.6.1.2", model: false);
        Assert.Equal(Unavailability.ModelMissing, Reason(r));
        e.Install(ProgramFilesFolder);
        Assert.Equal(Unavailability.None, Reason(r));
        Assert.Equal(ProgramFilesFolder, r.Last!.Folder);
        // An engine that could not start is the last reason of all, and trying again forgets it.
        Assert.Equal(Unavailability.InitFailed, Failed(r, Unavailability.InitFailed, "status 8"));
        AskedAgain(r);
        Assert.Equal(Unavailability.None, r.Probe());
    }

    private static void AskedAgain(NvidiaRuntime r)
    {
        using var looked = new ManualResetEventSlim();
        r.LookBecauseChosen(looked.Set);
        Assert.True(looked.Wait(10_000));
    }

    // ── No card that fits, and a card that went (ruled 2026-12-28) ──

    private const string OldCard = @"PCI\VEN_10DE&DEV_1C03&SUBSYS_00000000&REV_A1\4&0&0&0008";
    private static DisplayAdapter Fits(bool switchedOff = false) => new(PretendNvidiaEnvironment.Card, PretendNvidiaEnvironment.GoodDriver, switchedOff);

    [Theory]
    [InlineData("0040", true)]
    [InlineData("1C03", true)]    // GTX 10
    [InlineData("1D7F", true)]
    [InlineData("1D81", false)]   // Volta, the first with Tensor Cores
    [InlineData("1E02", false)]   // the first RTX
    [InlineData("1F06", false)]
    [InlineData("1F82", true)]    // GTX 16
    [InlineData("1f82", true)]
    [InlineData("2182", true)]    // GTX 16
    [InlineData("2204", false)]
    [InlineData("2684", false)]
    [InlineData("FFFF", false)]   // not known to anybody yet
    [InlineData("", false)]
    [InlineData("1C", false)]
    public void Only_a_device_number_known_to_be_too_old_reads_so(string device, bool old)
    {
        Assert.Equal(old, new DisplayAdapter(@"PCI\VEN_10DE&DEV_" + device, null).KnownTooOld);
        Assert.False(new DisplayAdapter(@"PCI\VEN_8086&DEV_" + device, null).KnownTooOld);
    }

    [Fact]
    public void A_card_known_to_be_too_old_is_said_before_a_driver_or_a_runtime_that_would_not_help()
    {
        var e = new PretendNvidiaEnvironment { Adapters = new() { new(OldCard, "31.0.15.0001") } };
        var r = new NvidiaRuntime(e);
        Assert.Equal(Unavailability.GpuTooOld, Reason(r));
        Assert.True(r.NotOnThisComputer(r.Probe()));
        // With one beside it that may fit, it is that one's driver and runtime.
        e.Adapters.Add(new(PretendNvidiaEnvironment.Card, PretendNvidiaEnvironment.GoodDriver));
        Assert.Equal(Unavailability.RuntimeMissing, Reason(r));
        Assert.False(r.NotOnThisComputer(r.Probe()));
    }

    /// <summary>What was listed at the start, what is listed now, whether an engine ran in between, and whether that is a card that went.</summary>
    [Theory]
    [InlineData("none", "none", false, false)]
    [InlineData("none", "old", false, false)]
    [InlineData("old", "old", false, false)]
    [InlineData("old", "none", false, false)]
    [InlineData("fits", "none", false, true)]
    [InlineData("fits", "old", false, true)]
    [InlineData("fits", "none", true, true)]
    [InlineData("fits", "old", true, true)]
    [InlineData("off", "off", false, true)]     // the operator can switch it on
    [InlineData("off", "none", false, true)]
    [InlineData("fits", "off", false, true)]
    [InlineData("not told", "none", false, false)]
    [InlineData("not told", "none", true, true)]
    public void A_card_that_was_here_in_this_run_and_went_is_not_a_computer_that_never_had_one(string start, string now, bool ran, bool went)
    {
        static System.Collections.Generic.List<DisplayAdapter>? List(string what) => what switch
        {
            "none" => new() { new(PretendNvidiaEnvironment.OtherAdapter, null) },
            "old" => new() { new(OldCard, null) },
            "fits" => new() { Fits() },
            "off" => new() { Fits(switchedOff: true) },
            _ => null,
        };
        var e = PretendNvidiaEnvironment.Ready();
        e.Adapters = List(start);
        var r = new NvidiaRuntime(e);
        r.Look("test");
        if (ran) r.NoteRunning();
        e.Adapters = List(now);
        var reason = Reason(r);
        Assert.Equal(now == "old" ? Unavailability.GpuTooOld : Unavailability.NoSupportedGpu, reason);
        Assert.Equal(!went, r.NotOnThisComputer(reason));
        Assert.Equal(went, r.StandInsWhen(reason) != null);
        // These two do not turn on it: a card that stops answering was there, and what the operator can mend is his.
        Assert.NotNull(r.StandInsWhen(Unavailability.CardLost));
        Assert.All(Enum.GetValues<Unavailability>().Where(x => x is not (Unavailability.NoSupportedGpu or Unavailability.GpuTooOld)), x => Assert.False(r.NotOnThisComputer(x)));
        Assert.All(Enum.GetValues<Unavailability>().Where(x => x is not (Unavailability.NoSupportedGpu or Unavailability.GpuTooOld or Unavailability.CardLost)), x => Assert.Null(r.StandInsWhen(x)));
    }

    /// <summary>A card nobody knows to be too old, which the runtime refuses: from then on this computer cannot run it, whatever else is missing, and a press does not undo that. Another card does.</summary>
    [Theory]
    [InlineData(Unavailability.GpuTooOld)]
    [InlineData(Unavailability.NoSupportedGpu)]
    public void What_the_runtime_refuses_stays_refused_until_the_adapters_change(Unavailability refusal)
    {
        var e = PretendNvidiaEnvironment.Ready();
        var r = new NvidiaRuntime(e);
        Assert.Equal(Unavailability.None, Reason(r));
        Assert.Equal(refusal, Failed(r, refusal, "refused"));
        Assert.True(r.NotOnThisComputer(refusal));
        Assert.Null(r.StandInsWhen(refusal));
        AskedAgain(r);
        Assert.Equal(refusal, r.Probe());
        e.Files.Clear();                                    // and nothing on NVIDIA's page mends it
        Assert.Equal(refusal, Reason(r));
        Assert.True(r.NotOnThisComputer(r.Probe()));
        // It is taken out: nothing that fitted went with it.
        e.Adapters = new();
        Assert.True(r.NotOnThisComputer(Reason(r)));
        e.Install();
        e.Adapters = new() { new(PretendNvidiaEnvironment.Card + "9", PretendNvidiaEnvironment.GoodDriver) };
        Assert.Equal(Unavailability.None, Reason(r));
    }

    /// <summary>The runtime found no card because it had that moment been pulled out: it is a card that went.</summary>
    [Fact]
    public void A_card_pulled_out_just_before_the_runtime_looked_for_it_went()
    {
        var e = PretendNvidiaEnvironment.Ready();
        var r = new NvidiaRuntime(e);
        r.Look("test");
        e.Adapters = new();
        Assert.Equal(Unavailability.NoSupportedGpu, Failed(r, Unavailability.NoSupportedGpu, "refused"));
        Assert.False(r.NotOnThisComputer(r.Probe()));
        Assert.NotNull(r.StandInsWhen(r.Probe()));
    }

    /// <summary>The runtime says "too old" of the card that is left: the one that was seen has gone, whether what is left is known to be too old or not.</summary>
    [Theory]
    [InlineData(Unavailability.GpuTooOld, OldCard)]
    [InlineData(Unavailability.NoSupportedGpu, OldCard)]
    [InlineData(Unavailability.GpuTooOld, @"PCI\VEN_10DE&DEV_1F09&SUBSYS_00000000&REV_A1\4&0&0&0010")]
    [InlineData(Unavailability.NoSupportedGpu, @"PCI\VEN_10DE&DEV_1F09&SUBSYS_00000000&REV_A1\4&0&0&0010")]
    public void A_refusal_of_the_card_that_is_left_does_not_forget_the_one_that_was_seen(Unavailability refusal, string left)
    {
        var e = PretendNvidiaEnvironment.Ready();
        var r = new NvidiaRuntime(e);
        r.Look("test");
        e.Adapters = new() { new(left, PretendNvidiaEnvironment.GoodDriver) };
        var reason = Failed(r, refusal, "refused");
        Assert.False(r.NotOnThisComputer(reason));
        Assert.NotNull(r.StandInsWhen(reason));
        // It comes back and is itself refused: now it is that one, and nothing went.
        e.Adapters = new() { Fits() };
        Assert.Equal(Unavailability.None, Reason(r));
        e.Adapters = new() { new(left, PretendNvidiaEnvironment.GoodDriver), Fits() };
        r.Look("test");
        reason = Failed(r, refusal, "refused");
        Assert.True(r.NotOnThisComputer(reason));
        Assert.Null(r.StandInsWhen(reason));
    }

    [Fact]
    public void A_refusal_after_it_has_run_is_a_card_that_went()
    {
        var r = new NvidiaRuntime(PretendNvidiaEnvironment.Ready());
        r.Look("test");
        r.NoteRunning();
        Assert.Equal(Unavailability.NoSupportedGpu, Failed(r, Unavailability.NoSupportedGpu, "refused"));
        Assert.False(r.NotOnThisComputer(r.Probe()));
        Assert.NotNull(r.StandInsWhen(r.Probe()));
        AskedAgain(r);                                      // and a press gives it another chance, as before
        Assert.Equal(Unavailability.None, r.Probe());
    }

    [Fact]
    public void A_surface_that_shows_the_reason_is_told_when_it_changes_and_not_otherwise()
    {
        var e = PretendNvidiaEnvironment.Ready();
        var r = new NvidiaRuntime(e);
        var told = new System.Collections.Generic.List<Unavailability>();
        r.ReasonChanged += () => { lock (told) told.Add(r.Probe()); };
        r.Look("test");
        r.Look("test");
        Assert.Empty(told);
        var card = e.Adapters!;
        e.Adapters = new();
        r.Look("test");
        r.Look("test");
        Assert.Equal(new[] { Unavailability.NoSupportedGpu }, told);
        e.Adapters = card;
        r.Look("test");
        Assert.Equal(new[] { Unavailability.NoSupportedGpu, Unavailability.None }, told);
        r.ReasonChanged += () => throw new InvalidOperationException("a listener that fails");
        Failed(r, Unavailability.CardLost, "status 14");
        Assert.Equal(Unavailability.CardLost, told[^1]);    // and one that fails stops nothing
    }

    [Fact]
    public void A_card_that_is_gone_outranks_the_failure_it_caused_and_the_failure_goes_with_it()
    {
        var e = PretendNvidiaEnvironment.Ready();
        var r = new NvidiaRuntime(e);
        Assert.Equal(Unavailability.CardLost, Failed(r, Unavailability.CardLost, "status 14"));
        var card = e.Adapters!;
        e.Adapters = new();
        Assert.Equal(Unavailability.NoSupportedGpu, Reason(r));
        e.Adapters = card;
        Assert.Equal(Unavailability.None, Reason(r));
    }

    [Fact]
    public void What_Windows_does_not_answer_is_passed_over_and_never_reads_as_no_card()
    {
        var e = PretendNvidiaEnvironment.Ready();
        e.Adapters = null;
        Assert.Equal(Unavailability.None, Reason(new NvidiaRuntime(e)));
        e.Adapters = new() { new(PretendNvidiaEnvironment.Card, null) };
        Assert.Equal(Unavailability.None, Reason(new NvidiaRuntime(e)));
        e.Adapters = new() { new(PretendNvidiaEnvironment.Card, "not a version") };
        Assert.Equal(Unavailability.None, Reason(new NvidiaRuntime(e)));
        e.Files[Path.Combine(PretendNvidiaEnvironment.Folder, NvidiaRuntime.LibraryFileName)] = null;   // there, its version not readable
        Assert.Equal(Unavailability.None, Reason(new NvidiaRuntime(e)));
        // The control: Windows answering "none" is a reason.
        e.Adapters = new();
        Assert.Equal(Unavailability.NoSupportedGpu, Reason(new NvidiaRuntime(e)));
    }

    [Theory]
    [InlineData("32.0.15.7261", 57261)]   // 572.61
    [InlineData("32.0.16.2124", 62124)]   // 621.24
    [InlineData("31.0.15.0061", 50061)]   // 500.61: the last part keeps its leading zeros
    [InlineData("27.21.14.5671", 45671)]
    [InlineData("32.0.15", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_Windows_driver_version_reads_as_NVIDIAs_own_number(string? windows, int? nvidia) =>
        Assert.Equal(nvidia, NvidiaRuntime.DriverNumber(windows));

    [Theory]
    [InlineData("1.6.1.2", Unavailability.None)]
    [InlineData("1.6.2.0", Unavailability.None)]
    [InlineData("1.7.0.0", Unavailability.None)]
    [InlineData("1.6.1.1", Unavailability.RuntimeTooOld)]
    [InlineData("0.8.1.0", Unavailability.RuntimeTooOld)]
    [InlineData("2.0.0.0", Unavailability.RuntimeTooOld)]
    public void The_runtime_is_1_6_1_2_or_a_later_1_x(string version, Unavailability expected)
    {
        var e = PretendNvidiaEnvironment.Ready().Install(version: version);
        Assert.Equal(expected, Reason(new NvidiaRuntime(e)));
    }

    [Fact]
    public void The_FILE_version_is_read_and_the_product_version_is_not()
    {
        // The app's own reader, on a library whose two versions differ: whatever it
        // answers is the file's number, not the product's.
        string file = Directory.EnumerateFiles(Environment.SystemDirectory, "*.dll").First(f =>
        {
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(f);
            return info.FileMajorPart > 0 && (info.FileMajorPart != info.ProductMajorPart || info.FileMinorPart != info.ProductMinorPart
                || info.FileBuildPart != info.ProductBuildPart || info.FilePrivatePart != info.ProductPrivatePart);
        });
        var both = System.Diagnostics.FileVersionInfo.GetVersionInfo(file);
        var read = new WindowsNvidiaEnvironment().FileVersion(file);
        Assert.Equal(new Version(both.FileMajorPart, both.FileMinorPart, both.FileBuildPart, both.FilePrivatePart), read);
        Assert.NotEqual(new Version(both.ProductMajorPart, both.ProductMinorPart, both.ProductBuildPart, both.ProductPrivatePart), read);
    }

    [Theory]
    [InlineData(EnvironmentVariableTarget.Process)]
    [InlineData(EnvironmentVariableTarget.Machine)]
    [InlineData(EnvironmentVariableTarget.User)]
    public void Each_place_the_variable_is_kept_works_alone(EnvironmentVariableTarget where)
    {
        var e = new PretendNvidiaEnvironment { Adapters = PretendNvidiaEnvironment.Ready().Adapters, ProgramFiles = null };
        e.Install();
        Assert.Equal(Unavailability.RuntimeMissing, Reason(new NvidiaRuntime(e)));   // the control: nothing points there yet
        e.Set(where, PretendNvidiaEnvironment.Folder);
        var r = new NvidiaRuntime(e);
        Assert.Equal(Unavailability.None, Reason(r));
        Assert.Equal(PretendNvidiaEnvironment.Folder, r.Last!.Folder);
    }

    [Fact]
    public void The_installers_own_folder_works_with_no_variable_at_all()
    {
        var e = new PretendNvidiaEnvironment { Adapters = PretendNvidiaEnvironment.Ready().Adapters };
        e.Install(ProgramFilesFolder);
        var r = new NvidiaRuntime(e);
        Assert.Equal(Unavailability.None, Reason(r));
        Assert.Equal(ProgramFilesFolder, r.Last!.Folder);
    }

    [Fact]
    public void The_variable_is_a_list_and_the_first_absolute_folder_holding_the_library_is_the_one()
    {
        var e = new PretendNvidiaEnvironment { Adapters = PretendNvidiaEnvironment.Ready().Adapters };
        e.Install(@"X:\Second").Install(@"X:\Third").Install(ProgramFilesFolder)
         .Install(Path.GetFullPath("relative")).Install(Path.GetFullPath("C:drive relative"));   // what either would mean if it were followed
        e.Set(EnvironmentVariableTarget.Process, "relative;C:drive relative; ;X:\\Empty;\"X:\\Second\\\";X:\\Third");
        var r = new NvidiaRuntime(e);
        Reason(r);
        Assert.Equal(@"X:\Second", r.Last!.Folder);
        // The process's own value comes before the machine's, and the machine's before the user's.
        e.Set(EnvironmentVariableTarget.Process, @"X:\Empty").Set(EnvironmentVariableTarget.Machine, @"X:\Third").Set(EnvironmentVariableTarget.User, @"X:\Second");
        Reason(r);
        Assert.Equal(@"X:\Third", r.Last!.Folder);
    }

    [Fact]
    public void A_library_in_the_apps_folder_PATH_or_the_current_folder_is_never_the_one()
    {
        // Real files this time, in the three folders, through the app's own way of
        // asking whether a file is there; the adapters stay pretend.
        string root = Directory.CreateTempSubdirectory("jjflex-nvidia-places-").FullName;
        string planted = Path.Combine(AppContext.BaseDirectory, NvidiaRuntime.LibraryFileName);
        string onPath = Path.Combine(root, "on path"), right = Path.Combine(root, "right");
        string? path = Environment.GetEnvironmentVariable("PATH");
        Assert.False(File.Exists(planted));
        try
        {
            foreach (string folder in new[] { onPath, right })
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, NvidiaRuntime.LibraryFileName), "not a library");
            }
            File.WriteAllText(planted, "not a library");
            Environment.SetEnvironmentVariable("PATH", onPath + ";" + path);
            string current = Path.GetFullPath(NvidiaRuntime.LibraryFileName);
            var e = new RealFiles(onPath, right);
            var r = new NvidiaRuntime(e);
            Assert.Equal(Unavailability.RuntimeMissing, Reason(r));
            Assert.DoesNotContain(planted, e.Asked, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain(current, e.Asked, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain(Path.Combine(onPath, NvidiaRuntime.LibraryFileName), e.Asked, StringComparer.OrdinalIgnoreCase);
            // The control: the same file where the variable points is found.
            e.Points = right;
            Reason(r);
            Assert.Equal(right, r.Last!.Folder);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", path);
            File.Delete(planted);
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class RealFiles : INvidiaEnvironment
    {
        private readonly WindowsNvidiaEnvironment _windows = new();
        public RealFiles(params string[] folders) => Folders = folders;
        public string[] Folders { get; }
        public string? Points;
        public System.Collections.Generic.List<string> Asked { get; } = new();
        public System.Collections.Generic.IReadOnlyList<DisplayAdapter>? DisplayAdapters() => PretendNvidiaEnvironment.Ready().Adapters;
        public string? Variable(string name, EnvironmentVariableTarget where) => Points;
        public string? ProgramFiles => null;
        public bool FileExists(string path) { lock (Asked) Asked.Add(path); return _windows.FileExists(path); }
        public Version? FileVersion(string path) => new(1, 6, 1, 2);
        public NvidiaAfxApi LoadRuntime(string libraryPath) => throw new InvalidOperationException("looking for the runtime never loads it");
        public void WatchAdapters(Action changed) { }
    }

    [Fact]
    public void With_no_NVIDIA_card_nobody_asks_for_a_folder_or_a_file_whatever_happens()
    {
        // Everything of NVIDIA's is installed: only the card is not there.
        var e = PretendNvidiaEnvironment.Ready().Install(ProgramFilesFolder);
        var cards = e.Adapters;
        e.Adapters = new() { new(PretendNvidiaEnvironment.OtherAdapter, "31.0.101.5590") };
        var r = new NvidiaRuntime(e);
        r.LookAtStartUp();
        Assert.True(SpinWait.SpinUntil(() => r.Last != null, 10_000));
        AskedAgain(r);
        Assert.Equal(Unavailability.NoSupportedGpu, Failed(r, Unavailability.InitFailed, "status 12"));
        Assert.Equal(Unavailability.NoSupportedGpu, Reason(r));
        Assert.Empty(e.Asked);
        Assert.Equal(0, e.VariablesAsked);
        e.Adapters = cards;                                    // positive control: with a card it does ask
        Assert.Equal(Unavailability.None, Reason(r));
        Assert.NotEmpty(e.Asked);
        Assert.NotEqual(0, e.VariablesAsked);
    }

    /// <summary>Whoever says that an engine failed or runs is not kept waiting for the look, and reads the reason at once.</summary>
    [Fact]
    public void Saying_that_an_engine_failed_or_runs_neither_looks_nor_waits_and_the_truer_reason_follows()
    {
        var e = PretendNvidiaEnvironment.Ready();
        var r = new NvidiaRuntime(e);
        Assert.Equal(Unavailability.None, Reason(r));
        Assert.False(r.AfterLook(() => throw new InvalidOperationException("nothing is being looked at")));
        using var looking = new ManualResetEventSlim();
        int here = Environment.CurrentManagedThreadId, lookedHere = 0;
        e.OnLook = () => { if (Environment.CurrentManagedThreadId == here) lookedHere++; else looking.Wait(); };
        try
        {
            long began = Environment.TickCount64;
            r.NoteFailure(Unavailability.InitFailed, "status 8");
            Assert.Equal(Unavailability.InitFailed, r.Probe());
            r.NoteRunning();
            Assert.Equal(Unavailability.None, r.Probe());
            r.NoteFailure(Unavailability.CardLost, "status 14");
            Assert.Equal(Unavailability.CardLost, r.Probe());
            Assert.InRange(Environment.TickCount64 - began, 0, 2000);
            using var after = new ManualResetEventSlim();
            Assert.True(r.AfterLook(after.Set));
            Assert.False(after.IsSet);
            e.Adapters = new();
            looking.Set();
            Assert.True(after.Wait(10_000));
            Assert.Equal(Unavailability.NoSupportedGpu, r.Probe());
            Assert.Equal(0, lookedHere);
        }
        finally { looking.Set(); }
    }

    /// <summary>Windows never answers the first look: whoever builds an engine is let go, the reason is "could not start", and the next press looks for itself.</summary>
    [Fact]
    public void A_look_that_never_comes_back_holds_nobody_and_the_next_press_looks_again()
    {
        var e = new PretendNvidiaRuntime().Computer(out var computer);
        using var never = new ManualResetEventSlim();
        int looks = 0;
        computer.OnLook = () => { if (Interlocked.Increment(ref looks) == 1) never.Wait(); };
        try
        {
            e.LookAtStartUp();                                  // the one that hangs
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref looks) == 1, 10_000));
            using var after = new ManualResetEventSlim();
            e.LookBecauseChosen(after.Set);
            Assert.True(after.Wait(10_000), "the press waited for the look that hangs");
            Assert.Equal(Unavailability.None, e.Probe());
            Assert.NotNull(e.Last!.Folder);
            var building = Task.Factory.StartNew(() => new NvidiaNoiseEngine(e), TaskCreationOptions.LongRunning);
            Assert.True(building.Wait(20_000), "the engine waited for the look that hangs");
            using var engine = building.Result;
            Assert.True(engine.IsAvailable, engine.UnavailabilityDetail);
        }
        finally { never.Set(); }
    }

    /// <summary>Every look hangs: the engine's constructor is back within the time it may take, and gives the reason.</summary>
    [Fact]
    public void Building_an_engine_is_bounded_though_no_look_ever_comes_back()
    {
        var r = new PretendNvidiaRuntime().Computer(out var computer);
        using var never = new ManualResetEventSlim();
        computer.OnLook = never.Wait;
        try
        {
            long began = Environment.TickCount64;
            var building = Task.Factory.StartNew(() => new NvidiaNoiseEngine(r, null,
                new NvidiaNoiseEngine.Options { Limits = new NvidiaLimits(TimeSpan.FromMilliseconds(300), TimeSpan.FromSeconds(1)) }), TaskCreationOptions.LongRunning);
            Assert.True(building.Wait(10_000), "the constructor never came back");
            Assert.InRange(Environment.TickCount64 - began, 250, 3000);
            using var engine = building.Result;
            Assert.Equal(Unavailability.InitFailed, engine.Unavailability);
            Assert.Equal(Unavailability.InitFailed, r.Probe());
        }
        finally { never.Set(); }
        // It ends after all: nothing newer is known, so what it found is the truth.
        Assert.True(SpinWait.SpinUntil(() => r.Probe() == Unavailability.None, 10_000));
    }

    [Fact]
    public void A_press_that_is_owed_an_answer_gets_one_when_the_look_takes_too_long()
    {
        var e = PretendNvidiaEnvironment.Ready();
        var r = new NvidiaRuntime(e) { LookWait = TimeSpan.FromMilliseconds(200) };
        using var never = new ManualResetEventSlim();
        e.OnLook = never.Wait;
        int answered = 0;
        var reason = Unavailability.None;
        try
        {
            r.LookBecauseChosen(() => { reason = r.Probe(); Interlocked.Increment(ref answered); });
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref answered) == 1, 10_000), "the press was never answered");
            Assert.Equal(Unavailability.InitFailed, reason);
            // The look after a failure is waited for no longer than that either.
            r.NoteFailure(Unavailability.CardLost, "status 14");
            using var after = new ManualResetEventSlim();
            Assert.True(r.AfterLook(after.Set));
            Assert.True(after.Wait(10_000));
            Assert.Equal(Unavailability.CardLost, r.Probe());
            Assert.Equal(Unavailability.CardLost, r.Look("test").Reason);   // and it says more than "in time" would
        }
        finally { never.Set(); }
        Assert.True(SpinWait.SpinUntil(() => !r.AfterLook(() => { }), 10_000));
        Assert.Equal(1, Volatile.Read(ref answered));
    }

    /// <summary>While a look is out, an engine fails, runs, or another look ends: that is newer, and stands however the first one ends.</summary>
    [Theory]
    [InlineData("an engine failed")]
    [InlineData("an engine runs")]
    [InlineData("another look")]
    public void A_look_never_answers_over_something_newer(string newer)
    {
        var e = PretendNvidiaEnvironment.Ready();
        var r = new NvidiaRuntime(e);
        if (newer == "an engine runs") Assert.Equal(Unavailability.InitFailed, Failed(r, Unavailability.InitFailed, "status 8"));
        using var first = new ManualResetEventSlim();
        using var others = new ManualResetEventSlim();
        int asked = 0;
        e.OnFileVersion = () => { if (Interlocked.Increment(ref asked) == 1) first.Wait(); else others.Wait(); };
        try
        {
            var look = Task.Factory.StartNew(() => r.Look("the first"), TaskCreationOptions.LongRunning);
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref asked) == 1, 10_000));
            Unavailability stands;
            switch (newer)
            {
                case "an engine failed": r.NoteFailure(stands = Unavailability.InitFailed, "status 8"); break;
                case "an engine runs": r.NoteRunning(); stands = Unavailability.None; break;
                default:
                    e.Adapters = new();
                    var second = Task.Factory.StartNew(() => r.Look("the second"), TaskCreationOptions.LongRunning);
                    Assert.True(second.Wait(3000), "the second look waited for the first");
                    Assert.Equal(stands = Unavailability.NoSupportedGpu, second.Result.Reason);
                    break;
            }
            Assert.Equal(stands, r.Probe());
            first.Set();
            // The one that asked is told what stands; for a running engine that is also where the runtime is, which it has still to read.
            if (newer != "an engine runs") { Assert.True(look.Wait(10_000)); Assert.Equal(stands, look.Result.Reason); }
            else
            {
                Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref asked) == 3, 10_000));
                Assert.Equal(stands, r.Probe());
                others.Set();
                Assert.True(look.Wait(10_000));
                Assert.Equal(PretendNvidiaEnvironment.Folder, look.Result.Folder);
            }
            Assert.Equal(stands, r.Probe());
        }
        finally { first.Set(); others.Set(); }
    }

    /// <summary>A look that was overtaken by a running engine reads once more where the runtime is: an engine that fails while it reads is newer than that too.</summary>
    [Fact]
    public void A_second_read_does_not_answer_over_a_failure_that_came_in_while_it_read()
    {
        var e = PretendNvidiaEnvironment.Ready();
        var r = new NvidiaRuntime(e);
        Assert.Equal(Unavailability.InitFailed, Failed(r, Unavailability.InitFailed, "status 8"));
        using var first = new ManualResetEventSlim();
        using var others = new ManualResetEventSlim();
        int asked = 0;
        e.OnFileVersion = () => { if (Interlocked.Increment(ref asked) == 1) first.Wait(); else others.Wait(); };
        try
        {
            var look = Task.Factory.StartNew(() => r.Look("the first"), TaskCreationOptions.LongRunning);
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref asked) == 1, 10_000));
            r.NoteRunning();
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref asked) == 2, 10_000));
            first.Set();
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref asked) == 3, 10_000), "it never read again");
            r.NoteFailure(Unavailability.CardLost, "status 14");
            Assert.Equal(Unavailability.CardLost, r.Probe());
            others.Set();
            Assert.True(look.Wait(10_000));
            Assert.Equal(Unavailability.CardLost, look.Result.Reason);
        }
        finally { first.Set(); others.Set(); }
    }

    [Fact]
    public void Asking_answers_at_once_from_what_was_last_known_and_looks_once()
    {
        var e = new PretendNvidiaEnvironment { Adapters = new() };
        var r = new NvidiaRuntime(e);
        // Nothing known yet: not a reason, and the first look has been started.
        r.Probe();
        Assert.True(SpinWait.SpinUntil(() => r.Last != null, 10_000));
        Assert.Equal(Unavailability.NoSupportedGpu, r.Probe());
        int looks = e.Looks;
        for (int i = 0; i < 100; i++) r.Probe();
        Assert.Equal(looks, e.Looks);
        // The computer changed: the last answer stands until somebody looks again.
        e.Adapters = PretendNvidiaEnvironment.Ready().Adapters;
        Assert.Equal(Unavailability.NoSupportedGpu, r.Probe());
        r.Look("test");
        Assert.Equal(Unavailability.RuntimeMissing, r.Probe());
    }

    [Fact]
    public void Every_reason_has_its_own_words_in_all_three_places_and_the_old_numbers_have_not_moved()
    {
        Assert.Equal(new[] { "None", "LibraryMissing", "ModelMissing", "InitFailed", "HelperNotRunning", "HelperMissing", "HelperVersionMismatch",
            "NoSupportedGpu", "GpuTooOld", "NotDownloaded", "LicenceNotAccepted", "NotOn32Bit", "CardLost", "DriverTooOld", "RuntimeMissing", "RuntimeTooOld" },
            Enum.GetValues<Unavailability>().OrderBy(v => (int)v).Select(v => v.ToString()));
        using var f = new NoiseFixture();
        string failed = "", failedLine = "";
        foreach (var reason in new[] { Unavailability.InitFailed, Unavailability.CardLost, Unavailability.DriverTooOld, Unavailability.RuntimeMissing, Unavailability.RuntimeTooOld })
        {
            f.Unavailable["deepfilternet3"] = reason;
            string name = f.Noise.NameOf("deepfilternet3");
            Assert.Equal(Lexicon.Get(DenoiseEngineCatalog.UnavailabilityKey(reason)), f.Noise.Marker("deepfilternet3"));
            string line = f.Noise.ComputerAvailabilityLines().Single(l => l.StartsWith(name + ":"));
            f.Noise.SetOn("deepfilternet3", false, "test");
            f.Spoken.Clear();
            f.Noise.Toggle("deepfilternet3", "test");
            string said = f.Spoken.Last;
            Assert.Contains(name, said);
            if (reason == Unavailability.InitFailed) { failed = said; failedLine = line; continue; }
            // Neither falls to "could not start", and each says the choice is kept: every one of them can be put right.
            Assert.NotEqual(failedLine, line);
            Assert.NotEqual(failed, said);
            Assert.EndsWith(Lexicon.Get("audio.noise_surface.choice_kept"), said);
        }
    }

    [Fact]
    public void The_tests_own_computer_has_no_card_and_no_runtime()
    {
        Assert.IsType<PretendNvidiaEnvironment>(NvidiaRuntime.Default.Environment);
        Assert.Equal(Unavailability.NoSupportedGpu, NvidiaRuntime.Default.Look("test").Reason);
    }

    [Fact]
    public void Windows_own_adapter_list_answers()
    {
        // Whatever this computer has: the reading works, and it answers a list rather than "could not tell".
        var adapters = new WindowsNvidiaEnvironment().DisplayAdapters();
        Assert.NotNull(adapters);
        Assert.All(adapters!, a => Assert.False(string.IsNullOrEmpty(a.InstanceId)));
        Assert.All(adapters!.Where(a => a.IsNvidia), a => Assert.NotNull(NvidiaRuntime.DriverNumber(a.DriverVersion)));
    }
}
