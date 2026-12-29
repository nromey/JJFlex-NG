using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace JJFlexWpf
{
    /// <summary>One display adapter Windows lists: its PCI vendor and device, the driver's Windows version, or null when Windows did not say, and whether it is switched off in Device Manager.</summary>
    internal readonly record struct DisplayAdapter(string InstanceId, string? DriverVersion, bool SwitchedOff = false)
    {
        /// <summary>Whether this is an NVIDIA adapter, by the PCI vendor in its Windows instance id.</summary>
        public bool IsNvidia => InstanceId.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// An NVIDIA card known, by the PCI device number in its instance id, to
        /// have no Tensor Cores, which the runtime needs: everything before Volta,
        /// and the two chips of the GTX 16 family (TU117 and TU116). The numbers are
        /// those of the public PCI ID list, version 2026.12.27. Any other number is
        /// not known to be too old, and only the runtime can say so.
        /// </summary>
        public bool KnownTooOld
        {
            get
            {
                const string mark = "DEV_";
                int at = IsNvidia ? InstanceId.IndexOf(mark, StringComparison.OrdinalIgnoreCase) : -1;
                return at >= 0 && at + mark.Length + 4 <= InstanceId.Length
                    && int.TryParse(InstanceId.AsSpan(at + mark.Length, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int device)
                    && device is < 0x1D80 or >= 0x1F80 and < 0x2000 or >= 0x2180 and < 0x2200;
            }
        }
    }

    /// <summary>
    /// Everything <see cref="NvidiaRuntime"/> asks of the computer, in one place a
    /// test can replace (#768). A test run must mean the same with and without a
    /// card in the computer, and must never load NVIDIA's runtime, so the test
    /// project replaces the app's own before its first test.
    /// </summary>
    internal interface INvidiaEnvironment
    {
        /// <summary>The display adapters in the computer now, those switched off in Device Manager among them, or null when Windows could not be asked. Null is never "no card".</summary>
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

        /// <summary>Call this, on any thread, each time a display adapter comes or goes, for as long as the app runs.</summary>
        void WatchAdapters(Action changed);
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
    /// one environment variable, and one file's version; it runs on a thread of
    /// its own, at start-up, when the engine is chosen, when it fails, and when a
    /// display adapter comes or goes, and nobody waits for it longer than <see cref="LookWait"/>.
    /// </para>
    /// <para>
    /// <b>The first reason that matches wins</b>, in the order an operator would
    /// have to put them right: a card, one that answers, one new enough, its
    /// driver, the runtime, its version, its model. That a card stopped answering
    /// is known only from an engine that tried (<see cref="NoteFailure"/>), and so
    /// is that one is too old whose number does not say so
    /// (<see cref="DisplayAdapter.KnownTooOld"/>).
    /// </para>
    /// <para>
    /// <b>No card and a card that went are two things</b> (ruled 2026-12-28):
    /// <see cref="NotOnThisComputer"/> is the first, and the engine is then
    /// unavailable; <see cref="StandInsWhen"/> is the second, and another runs in
    /// its place.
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

        // Everything below is read and written together under this, which is held
        // only for that and never while the computer is asked anything.
        private readonly object _state = new();
        private NvidiaAnswer? _last, _traced;
        private Failure? _failure;
        /// <summary>Looks and what engines report are numbered in one order; <see cref="_asOf"/> is the number of what <see cref="_last"/> rests on, and nothing older replaces it.</summary>
        private long _number, _asOf;
        private Task? _noted;
        private int _lookedOrLooking;

        /// <summary>How long anybody waits for a look. Windows, or a file on a drive that has gone, can keep one for ever: it is left alone then, and the next look does not wait for it.</summary>
        internal TimeSpan LookWait { get; init; } = TimeSpan.FromSeconds(5);

        /// <summary>
        /// A failure an engine reported, and the adapters Windows listed at the
        /// first look after it (null until then): when those change, the failure is
        /// about another computer.
        /// </summary>
        private sealed record Failure(Unavailability Reason, string Detail, string? Adapters);

        /// <summary>A look that was begun: its number, and what it found, for whoever asked.</summary>
        private readonly record struct Begun(long Number, Task<NvidiaAnswer> Answer);

        public NvidiaRuntime(INvidiaEnvironment environment) => Environment = environment ?? throw new ArgumentNullException(nameof(environment));

        public INvidiaEnvironment Environment { get; }

        /// <summary>What was last found, or null when nobody has looked yet.</summary>
        public NvidiaAnswer? Last => Volatile.Read(ref _last);

        /// <summary>
        /// The catalog's probe: the last answer, at once. With nothing known yet
        /// it starts the first look and answers None, because not knowing is not
        /// a reason; whoever then tries is told the true one.
        /// <see cref="ReasonChanged"/> says when the answer is another.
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
            if (Interlocked.Exchange(ref _lookedOrLooking, 1) == 0) Begin("start-up");
        }

        /// <summary>
        /// The operator asked for the engine. A remembered failure that trying
        /// again may put right is forgotten at once, so the engine about to be
        /// built really tries; then it looks again on another thread and calls
        /// <paramref name="then"/>, once, on another thread too: when it has looked,
        /// or when that has taken too long (<see cref="Overdue"/>). A card the runtime
        /// has refused stays refused until the adapters change, or a row would be
        /// available again at every press. With no <paramref name="then"/> it is a slot
        /// that asks, because they have.
        /// <para>
        /// When there was no card that fits and now there is one, nobody was told
        /// that it came: the slots are, as when Windows says so, because one of them
        /// may hold a choice that waits for it.
        /// </para>
        /// </summary>
        public void LookBecauseChosen(Action? then)
        {
            Interlocked.Exchange(ref _lookedOrLooking, 1);
            bool none = Last is { } before && NotOnThisComputer(before.Reason);
            lock (_state)
                if (_failure is { Reason: not Unavailability.GpuTooOld } failure && (failure.Reason != Unavailability.NoSupportedGpu || _ran || then == null))
                {
                    _failure = null;
                    _asOf = ++_number;
                }
            var look = Begin("the engine was chosen");
            _ = Task.WhenAny(look.Answer, Task.Delay(LookWait)).ContinueWith(_ =>
            {
                if (!look.Answer.IsCompleted) Overdue(look.Number);
                else if (none && Last is { } now && !NotOnThisComputer(now.Reason)) TellListeners(now.Reason);
                then?.Invoke();
            }, TaskScheduler.Default);
        }

        /// <summary>
        /// Nothing is known of this computer yet: look, and call <paramref name="then"/>,
        /// on another thread, when that has ended or has taken too long. False once
        /// something is known, and then nothing is called.
        /// </summary>
        public bool AfterFirstLook(Action then)
        {
            if (Last != null) return false;
            LookBecauseChosen(then);
            return true;
        }

        /// <summary>
        /// An engine failed. Its reason is what every surface reads from now on;
        /// this neither looks nor waits, so any thread may say it. The look that may
        /// find a truer reason (a card that has gone altogether outranks the failure
        /// it caused) is made on a thread of its own: <see cref="AfterLook"/>.
        /// </summary>
        public void NoteFailure(Unavailability reason, string detail)
        {
            lock (_state)
            {
                _failure = new Failure(reason, detail, null);
                _last = new NvidiaAnswer(reason, null, detail);
                _asOf = ++_number;
            }
            Volatile.Write(ref _noted, Begin("the engine failed").Answer);
        }

        /// <summary>An engine ran: whatever failed before is over. Neither looks nor waits, as <see cref="NoteFailure"/>.</summary>
        public void NoteRunning()
        {
            lock (_state)
            {
                _ran = true;
                if (_failure == null) return;
                _failure = null;
                _last = new NvidiaAnswer(Unavailability.None, null, "an engine runs");
                _asOf = ++_number;
            }
            Begin("the engine is running");
        }

        // ── A card that went, and no card that fits at all ──

        /// <summary>An engine ran in this run of the app.</summary>
        private bool _ran;

        /// <summary>By their Windows names: the cards not known to be too old that were seen in this run and that the runtime has not refused; and those listed, and not switched off, at the last look.</summary>
        private readonly HashSet<string> _fitted = new(StringComparer.OrdinalIgnoreCase), _listed = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The two reasons that are about which card there is.</summary>
        private static bool IsRefusal(Unavailability reason) => reason is Unavailability.NoSupportedGpu or Unavailability.GpuTooOld;

        /// <summary>
        /// A card that fits was here in this run and is not now, or there is one
        /// that is switched off. While it is still listed and has never run, the
        /// runtime's refusal is about that one, and nothing went.
        /// </summary>
        private bool Went { get { lock (_state) return _ran || !_fitted.IsSubsetOf(_listed); } }

        /// <summary>
        /// This computer cannot run it, and there is nothing the operator can put
        /// right while it stands: no NVIDIA card, or one that is too old, and no
        /// better one seen since the app started. An arriving card changes the answer.
        /// </summary>
        public bool NotOnThisComputer(Unavailability reason) => IsRefusal(reason) && !Went;

        /// <summary>The engines that stand in, best first, while the card is gone or has stopped answering; null for any other reason, which the operator puts right, and on a computer that never had one.</summary>
        public IReadOnlyList<string>? StandInsWhen(Unavailability reason) =>
            reason == Unavailability.CardLost || (IsRefusal(reason) && Went) ? s_standIns : null;
        private static readonly string[] s_standIns = { "deepfilternet3", "rnnoise" };

        /// <summary>What <see cref="Probe"/> answers has changed since this was last called, for a surface that shows it all the time. Called on the thread that looked.</summary>
        public event Action? ReasonChanged;
        private Unavailability _toldReason;

        private void TellReasonChanged()
        {
            lock (_state)
            {
                if (_last is not { } last || last.Reason == _toldReason) return;
                _toldReason = last.Reason;
            }
            try { ReasonChanged?.Invoke(); }
            catch (Exception ex) { Trace.WriteLine("NvidiaRuntime: that the reason changed could not be passed on: " + ex); }
        }

        // ── The adapters come and go ──

        /// <summary>How long the adapters must have been quiet before they are looked at: one card coming back is several events, and its driver starts among them.</summary>
        internal TimeSpan AdapterSettle { get; init; } = TimeSpan.FromSeconds(3);

        private int _watching;
        private long _adapterEvents;
        private readonly List<WeakReference<IDenoiseHardwareListener>> _listeners = new();

        /// <summary>Tell this one what is found each time the adapters have changed, for as long as it lives; it is not kept alive by it.</summary>
        public void Tell(IDenoiseHardwareListener listener)
        {
            lock (_listeners)
            {
                _listeners.RemoveAll(l => !l.TryGetTarget(out _));
                _listeners.Add(new WeakReference<IDenoiseHardwareListener>(listener));
            }
        }

        private void EnsureWatching()
        {
            if (Interlocked.Exchange(ref _watching, 1) != 0) return;
            try { Environment.WatchAdapters(AdaptersChanged); }
            catch (Exception ex) { Trace.WriteLine("NvidiaRuntime: display adapters coming and going cannot be watched: " + ex.Message); }
        }

        private void AdaptersChanged()
        {
            long now = Interlocked.Increment(ref _adapterEvents);
            _ = Task.Delay(AdapterSettle).ContinueWith(_ => { if (Interlocked.Read(ref _adapterEvents) == now) LookAtChangedAdapters(); }, TaskScheduler.Default);
        }

        /// <summary>
        /// A failure is about the adapters as they were, so it is forgotten, as
        /// when the operator asks again; a card that fails once more says so itself,
        /// and then waits for the operator or for the next change.
        /// </summary>
        private void LookAtChangedAdapters()
        {
            lock (_state)
                if (_failure is { Reason: not Unavailability.GpuTooOld }) { _failure = null; _asOf = ++_number; }
            TellListeners(Look("a display adapter came or went").Reason);
        }

        /// <summary>Every slot is told what keeps the engine from running now: a choice that stopped, or never started, is tried again when nothing does.</summary>
        private void TellListeners(Unavailability reason)
        {
            IDenoiseHardwareListener[] listeners;
            lock (_listeners) listeners = _listeners.Select(l => l.TryGetTarget(out var one) ? one : null).OfType<IDenoiseHardwareListener>().ToArray();
            foreach (var one in listeners)
            {
                try { one.HardwareChanged(EngineId, reason); }
                catch (Exception ex) { Trace.WriteLine("NvidiaRuntime: what the adapters' change means could not be passed on: " + ex); }
            }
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

        /// <summary>
        /// Look now, and wait for the answer: no longer than <see cref="LookWait"/>,
        /// or than <paramref name="limit"/> when that is shorter. The caller's thread
        /// is never the UI's, an audio one or the off-audio writer's.
        /// </summary>
        public NvidiaAnswer Look(string why, TimeSpan? limit = null)
        {
            var look = Begin(why);
            return look.Answer.Wait(limit is { } less && less < LookWait ? less : LookWait) ? look.Answer.Result : Overdue(look.Number);
        }

        /// <summary>Begin a look on a thread of its own, which nobody else's look waits for.</summary>
        private Begun Begin(string why)
        {
            Interlocked.Exchange(ref _lookedOrLooking, 1);
            long number;
            Failure? failure;
            lock (_state) { number = ++_number; failure = _failure; }
            return new Begun(number, Task.Factory.StartNew(() => Inspect(number, failure, why), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
        }

        /// <summary>
        /// A look has taken too long: whoever waited is told that the engine could
        /// not start, and so is everybody else until something newer is known, which
        /// may be this same look if it ends after all.
        /// </summary>
        private NvidiaAnswer Overdue(long number)
        {
            var answer = new NvidiaAnswer(Unavailability.InitFailed, null, "Windows did not answer in time");
            lock (_state)
            {
                // What an engine reported says more than this does; so does a newer look.
                if (_last != null && (_failure != null || _asOf > number)) return _last is { Reason: Unavailability.None, Folder: null } ? answer : _last;
                _last = answer;
                _traced = null;
                _asOf = number;
            }
            Trace.WriteLine("NvidiaRuntime: a look at the computer has not ended, and is left alone");
            TellReasonChanged();
            return answer;
        }

        private NvidiaAnswer Inspect(long number, Failure? failure, string why)
        {
            EnsureWatching(); // before the adapters are read, so no change falls between
            var all = SafeAdapters();
            var adapters = all?.Where(a => !a.SwitchedOff).ToList();
            string listed = Signature(adapters);
            // The first look after a failure: these are the adapters it is about. A later one: they have changed, and it is over.
            var now = failure == null ? null
                : failure.Adapters == null ? failure with { Adapters = listed }
                : string.Equals(failure.Adapters, listed, StringComparison.Ordinal) ? failure : null;
            var answer = SafeJudge(adapters, now);
            NvidiaAnswer? newer = null;
            bool changed = false;
            lock (_state)
            {
                if (_asOf > number) newer = _last;
                else
                {
                    _failure = now;
                    _last = answer;
                    _asOf = number;
                    if (all != null)
                    {
                        _listed.Clear();
                        _listed.UnionWith(adapters!.Where(MayFit).Select(a => a.InstanceId));
                        // One that is switched off counts: the operator can switch it on.
                        // One the runtime refuses while Windows lists it never fitted; one
                        // that is not listed is not the one that was refused.
                        if (now is not { } known || !IsRefusal(known.Reason)) _fitted.UnionWith(all.Where(MayFit).Select(a => a.InstanceId));
                        else _fitted.ExceptWith(_listed);
                    }
                    changed = _traced != answer;
                    _traced = answer;
                }
            }
            TellReasonChanged();
            // Something newer is known, and it stands. When that is that an engine
            // runs, this one's asker still has to be told where the runtime is.
            if (newer is { Reason: Unavailability.None, Folder: null })
            {
                var read = SafeJudge(adapters, null);
                // An engine may have failed while that was read.
                lock (_state) return _last is { Reason: not Unavailability.None } failed ? failed : read;
            }
            if (newer != null) return newer;
            if (changed) Trace.WriteLine($"NvidiaRuntime: {answer.Reason} ({answer.Detail}); looked because: {why}");
            return answer;
        }

        private NvidiaAnswer SafeJudge(IReadOnlyList<DisplayAdapter>? adapters, Failure? failure)
        {
            try { return Judge(adapters, failure); }
            // Not knowing is not a reason: loading the runtime decides.
            catch (Exception ex) { return new NvidiaAnswer(Unavailability.None, null, "could not look (" + ex.GetType().Name + ": " + ex.Message + ")"); }
        }

        private IReadOnlyList<DisplayAdapter>? SafeAdapters()
        {
            try { return Environment.DisplayAdapters(); }
            catch (Exception ex) { Trace.WriteLine("NvidiaRuntime: Windows' display adapters could not be read: " + ex.Message); return null; }
        }

        private static bool MayFit(DisplayAdapter a) => a.IsNvidia && !a.KnownTooOld;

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
            if (cards != null && cards.All(c => c.KnownTooOld)) return Is(Unavailability.GpuTooOld, "every NVIDIA display adapter Windows lists is older than the runtime needs");
            if (failure is { Reason: Unavailability.CardLost or Unavailability.GpuTooOld }) return Is(failure.Reason, failure.Detail);

            // Every NVIDIA card runs on the one installed driver, so the newest
            // version listed is the one in use; a version Windows does not give,
            // or that does not read as one of NVIDIA's, is passed over.
            int? driver = cards?.Max(c => DriverNumber(c.DriverVersion));
            if (driver is int d && d < LeastDriver) return Is(Unavailability.DriverTooOld, "driver " + DriverText(d) + ", older than " + DriverText(LeastDriver));

            // The runtime finds no card it can use: nothing on NVIDIA's page mends that.
            if (failure is { Reason: Unavailability.NoSupportedGpu }) return Is(failure.Reason, failure.Detail);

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
