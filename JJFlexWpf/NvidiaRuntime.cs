using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace JJFlexWpf
{
    /// <summary>One display adapter Windows lists: its PCI vendor and the driver's Windows version, or null when Windows did not say.</summary>
    internal readonly record struct DisplayAdapter(string InstanceId, string? DriverVersion)
    {
        /// <summary>Whether this is an NVIDIA adapter, by the PCI vendor in its Windows instance id.</summary>
        public bool IsNvidia => InstanceId.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Everything <see cref="NvidiaRuntime"/> asks of the computer, in one place a
    /// test can replace (#768). A test run must mean the same with and without a
    /// card in the computer, and must never load NVIDIA's runtime, so the test
    /// project replaces the app's own before its first test.
    /// </summary>
    internal interface INvidiaEnvironment
    {
        /// <summary>The display adapters Windows can use now, or null when it could not be asked. Null is never "no card".</summary>
        IReadOnlyList<DisplayAdapter>? DisplayAdapters();

        /// <summary>An environment variable as this process sees it, or as the registry holds it for the machine or the user.</summary>
        string? Variable(string name, EnvironmentVariableTarget where);

        /// <summary>The 64-bit Program Files folder.</summary>
        string? ProgramFiles { get; }

        bool FileExists(string path);

        /// <summary>A file's FILE version, read as a resource without loading the file; null when it cannot be read.</summary>
        Version? FileVersion(string path);

        /// <summary>The functions of the runtime's library at this path, loading it. Throws when it will not load.</summary>
        NvidiaAfxApi LoadRuntime(string libraryPath);
    }

    /// <summary>What was found, and why NVIDIA noise reduction cannot run when it cannot. The detail is for the trace, never spoken.</summary>
    internal sealed record NvidiaAnswer(Unavailability Reason, string? Folder, string Detail)
    {
        public string? LibraryPath => Folder == null ? null : Path.Combine(Folder, NvidiaRuntime.LibraryFileName);
        public string? ModelPath => Folder == null ? null : NvidiaRuntime.ModelPathIn(Folder);
    }

    /// <summary>
    /// Where NVIDIA's free Audio Effects runtime is on this computer, and the
    /// first thing that keeps NVIDIA noise reduction from running (#768). The
    /// operator installs the runtime; JJ Flexible ships nothing of NVIDIA's.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Asking is free.</b> <see cref="Probe"/> answers at once from what was
    /// last known, as every noise engine's probe does, and loads nothing. The
    /// looking (<see cref="Look"/>) reads Windows' adapter list, three places for
    /// one environment variable, and one file's version; it runs off the UI
    /// thread, at start-up, when the engine is chosen, and when it fails.
    /// </para>
    /// <para>
    /// <b>The first reason that matches wins</b>, in the order an operator would
    /// have to put them right: a card, one that answers, one new enough, its
    /// driver, the runtime, its version, its model. Two of those cannot be seen
    /// by looking: that a card stopped answering, and that it is too old, are
    /// known only from an engine that tried (<see cref="NoteFailure"/>).
    /// </para>
    /// <para>
    /// <b>"Could not tell" is never "not there".</b> What Windows does not answer
    /// is passed over, and loading the runtime decides.
    /// </para>
    /// </remarks>
    internal sealed class NvidiaRuntime
    {
        public const string EngineId = "nvidia_afx";
        public const string LibraryFileName = "NVAudioEffects.dll";
        public const string ModelsFolderName = "models";
        public const string ModelFileName = "denoiser_48k.trtpkg";
        public const string FolderVariable = "NVAFX_SDK_DIR";

        /// <summary>NVIDIA's own page for the runtime, the only thing JJ Flexible ever opens for it, and only when the operator says yes.</summary>
        public const string DownloadPage = "https://www.nvidia.com/en-us/geforce/broadcasting/broadcast-sdk/resources/";

        /// <summary>The oldest runtime used, by FILE version: the DLL's product version is numbered differently and is not read.</summary>
        public static readonly Version LeastRuntime = new(1, 6, 1, 2);

        /// <summary>The oldest driver, as NVIDIA numbers it times a hundred: 572.61.</summary>
        public const int LeastDriver = 57261;

        private static NvidiaRuntime s_default = new(new WindowsNvidiaEnvironment());

        /// <summary>The app's one answer, asked by the live catalog and by every engine built from it.</summary>
        public static NvidiaRuntime Default => Volatile.Read(ref s_default);

        /// <summary>Tests only: replace the app's answer. The test project does it before its first test.</summary>
        internal static void ReplaceDefaultForTests(NvidiaRuntime runtime) => Volatile.Write(ref s_default, runtime);

        private readonly object _looking = new();
        private NvidiaAnswer? _last, _traced;
        private Failure? _failure;
        private Task? _noted;
        private int _lookedOrLooking;

        /// <summary>One look waits this long for another to end, and then answers with what is known.</summary>
        private static readonly TimeSpan LookWait = TimeSpan.FromSeconds(5);

        /// <summary>
        /// A failure an engine reported, and the adapters Windows listed at the
        /// first look after it (null until then): when those change, the failure is
        /// about another computer.
        /// </summary>
        private sealed record Failure(Unavailability Reason, string Detail, string? Adapters);

        public NvidiaRuntime(INvidiaEnvironment environment) => Environment = environment ?? throw new ArgumentNullException(nameof(environment));

        public INvidiaEnvironment Environment { get; }

        /// <summary>What was last found, or null when nobody has looked yet.</summary>
        public NvidiaAnswer? Last => Volatile.Read(ref _last);

        /// <summary>
        /// The catalog's probe: the last answer, at once. With nothing known yet
        /// it starts the first look and answers None, because not knowing is not
        /// a reason; whoever then tries is told the true one.
        /// </summary>
        public Unavailability Probe()
        {
            if (Last is { } last) return last.Reason;
            LookAtStartUp();
            return Last?.Reason ?? Unavailability.None;
        }

        /// <summary>The first look, off the caller's thread, once however often it is asked.</summary>
        public void LookAtStartUp()
        {
            if (Interlocked.Exchange(ref _lookedOrLooking, 1) == 0) _ = Task.Run(() => Look("start-up"));
        }

        /// <summary>
        /// The operator asked for the engine. A remembered failure that trying
        /// again may put right is forgotten at once, so the engine about to be
        /// built really tries; then it looks again on another thread and calls
        /// <paramref name="then"/> there. A card known to be too old stays so
        /// until the adapters change.
        /// </summary>
        public void LookBecauseChosen(Action? then)
        {
            Interlocked.Exchange(ref _lookedOrLooking, 1);
            var failure = Volatile.Read(ref _failure);
            if (failure != null && failure.Reason != Unavailability.GpuTooOld) Interlocked.CompareExchange(ref _failure, null, failure);
            _ = Task.Run(() =>
            {
                try { Look("the engine was chosen"); }
                finally { then?.Invoke(); }
            });
        }

        /// <summary>
        /// An engine failed. Its reason is what every surface reads from now on;
        /// this neither looks nor waits, so any thread may say it. The look that may
        /// find a truer reason (a card that has gone altogether outranks the failure
        /// it caused) is made on a thread of its own: <see cref="AfterLook"/>.
        /// </summary>
        public void NoteFailure(Unavailability reason, string detail)
        {
            Volatile.Write(ref _failure, new Failure(reason, detail, null));
            Volatile.Write(ref _last, new NvidiaAnswer(reason, null, detail));
            Volatile.Write(ref _noted, Task.Run(() => Look("the engine failed")));
        }

        /// <summary>An engine ran: whatever failed before is over. Neither looks nor waits, as <see cref="NoteFailure"/>.</summary>
        public void NoteRunning()
        {
            if (Interlocked.Exchange(ref _failure, null) == null) return;
            Volatile.Write(ref _last, new NvidiaAnswer(Unavailability.None, null, "an engine runs"));
            _ = Task.Run(() => Look("the engine is running"));
        }

        /// <summary>
        /// The look after a failure is still to end: call <paramref name="then"/>,
        /// on another thread, when it has, or when it has taken too long. False when
        /// there is none to wait for, and then nothing is called.
        /// </summary>
        public bool AfterLook(Action then)
        {
            if (Volatile.Read(ref _noted) is not { IsCompleted: false } look) return false;
            _ = Task.WhenAny(look, Task.Delay(LookWait)).ContinueWith(_ => then(), TaskScheduler.Default);
            return true;
        }

        /// <summary>Look now, on the caller's thread, which is never the UI's, an audio one or the off-audio writer's. One look at a time; the answer is the newest.</summary>
        public NvidiaAnswer Look(string why)
        {
            if (!Monitor.TryEnter(_looking, LookWait))
                return Last ?? new NvidiaAnswer(Unavailability.None, null, "another look has not ended");
            try
            {
                Interlocked.Exchange(ref _lookedOrLooking, 1);
                var adapters = SafeAdapters();
                string listed = Signature(adapters);
                while (true)
                {
                    var failure = Volatile.Read(ref _failure);
                    if (failure != null && !string.Equals(failure.Adapters, listed, StringComparison.Ordinal))
                    {
                        // The first look after it: these are the adapters it is about. A later one: they have changed, and it is over.
                        var now = failure.Adapters == null ? failure with { Adapters = listed } : null;
                        if (!ReferenceEquals(Interlocked.CompareExchange(ref _failure, now, failure), failure)) continue;
                        failure = now;
                    }
                    NvidiaAnswer answer;
                    try { answer = Judge(adapters, failure); }
                    catch (Exception ex)
                    {
                        // Not knowing is not a reason: loading the runtime decides.
                        answer = new NvidiaAnswer(Unavailability.None, null, "could not look (" + ex.GetType().Name + ": " + ex.Message + ")");
                    }
                    Volatile.Write(ref _last, answer);
                    // An engine that failed or ran while this looked is newer than what was found.
                    if (!ReferenceEquals(Volatile.Read(ref _failure), failure)) continue;
                    if (_traced != answer) Trace.WriteLine($"NvidiaRuntime: {answer.Reason} ({answer.Detail}); looked because: {why}");
                    _traced = answer;
                    return answer;
                }
            }
            finally { Monitor.Exit(_looking); }
        }

        private IReadOnlyList<DisplayAdapter>? SafeAdapters()
        {
            try { return Environment.DisplayAdapters(); }
            catch (Exception ex) { Trace.WriteLine("NvidiaRuntime: Windows' display adapters could not be read: " + ex.Message); return null; }
        }

        private static string Signature(IReadOnlyList<DisplayAdapter>? adapters) => adapters == null ? "?"
            : string.Join("|", adapters.Where(a => a.IsNvidia).Select(a => a.InstanceId + "=" + a.DriverVersion).OrderBy(s => s, StringComparer.OrdinalIgnoreCase));

        private NvidiaAnswer Judge(IReadOnlyList<DisplayAdapter>? adapters, Failure? failure)
        {
            var cards = adapters?.Where(a => a.IsNvidia).ToList();
            // Looked for only when everything before it is right: on a computer with
            // no NVIDIA card nobody asks for a file or a folder.
            string? folder = null;
            NvidiaAnswer Is(Unavailability reason, string detail) => new(reason, folder, detail);

            if (cards is { Count: 0 }) return Is(Unavailability.NoSupportedGpu, "Windows lists no NVIDIA display adapter it can use");
            if (failure is { Reason: Unavailability.CardLost or Unavailability.GpuTooOld }) return Is(failure.Reason, failure.Detail);

            // Every NVIDIA card runs on the one installed driver, so the newest
            // version listed is the one in use; a version Windows does not give,
            // or that does not read as one of NVIDIA's, is passed over.
            int? driver = cards?.Max(c => DriverNumber(c.DriverVersion));
            if (driver is int d && d < LeastDriver) return Is(Unavailability.DriverTooOld, "driver " + DriverText(d) + ", older than " + DriverText(LeastDriver));

            string found = "driver " + (driver is int known ? DriverText(known) : "not known");
            folder = FindFolder();
            if (folder == null) return Is(Unavailability.RuntimeMissing, found + "; the runtime's library is in none of the places it is looked for");
            string library = Path.Combine(folder, LibraryFileName);
            var version = Environment.FileVersion(library);
            if (version != null && !Accepts(version)) return Is(Unavailability.RuntimeTooOld, "runtime " + version + " in " + folder + ", not " + LeastRuntime + " or a later 1.x");
            if (!Environment.FileExists(ModelPathIn(folder))) return Is(Unavailability.ModelMissing, ModelFileName + " is not in " + folder);
            if (failure != null) return Is(failure.Reason, failure.Detail);
            return Is(Unavailability.None, found + "; runtime " + (version?.ToString() ?? "of unknown version") + " in " + folder);
        }

        public static string ModelPathIn(string folder) => Path.Combine(folder, ModelsFolderName, ModelFileName);

        /// <summary>1.6.1.2 and any later 1.x. Another major version is refused: NVIDIA has changed the interface between them.</summary>
        internal static bool Accepts(Version version) => version.Major == LeastRuntime.Major && version >= LeastRuntime;

        /// <summary>
        /// The runtime's folder: the variable as this process has it, then as the
        /// registry has it now (the operator may install while JJ Flexible runs),
        /// then the folder NVIDIA's installer uses. The variable may be a list;
        /// the first absolute folder that holds the library is the one. The app's
        /// own folder, PATH and the current folder are never looked in, so a file
        /// left in one of them is never loaded.
        /// </summary>
        private string? FindFolder()
        {
            foreach (var where in new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.Machine, EnvironmentVariableTarget.User })
            {
                string? list;
                try { list = Environment.Variable(FolderVariable, where); }
                catch (Exception ex) { Trace.WriteLine($"NvidiaRuntime: {FolderVariable} ({where}) could not be read: {ex.Message}"); continue; }
                foreach (string raw in (list ?? "").Split(';'))
                    if (Holds(raw.Trim().Trim('"').Trim()) is { } folder) return folder;
            }
            string? programFiles = Environment.ProgramFiles;
            return string.IsNullOrWhiteSpace(programFiles) ? null
                : Holds(Path.Combine(programFiles, "NVIDIA Corporation", "NVIDIA Audio Effects SDK"));
        }

        private string? Holds(string folder)
        {
            if (folder.Length == 0 || !Path.IsPathFullyQualified(folder)) return null;
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            return Environment.FileExists(Path.Combine(full, LibraryFileName)) ? full : null;
        }

        /// <summary>
        /// NVIDIA's own number for a Windows driver version, times a hundred, or
        /// null when it does not read as one: the last digit of the third part
        /// and the fourth part, so 32.0.15.7261 is 572.61.
        /// </summary>
        internal static int? DriverNumber(string? windowsVersion)
        {
            if (!Version.TryParse(windowsVersion, out var v) || v.Build < 10 || v.Revision is < 0 or > 9999) return null;
            return (v.Build - 10) * 10000 + v.Revision;
        }

        private static string DriverText(int number) => (number / 100) + "." + (number % 100).ToString("00");
    }
}
