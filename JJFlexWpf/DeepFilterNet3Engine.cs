using System;
using System.Diagnostics;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace JJFlexWpf
{
    /// <summary>
    /// DeepFilterNet3 (Hendrik Schröter et al., MIT OR Apache-2.0) as a mono
    /// engine, through DeepFilterNet's own C API in <c>deepfilter.dll</c>.
    /// Full-band 48 kHz, 480-sample frames.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Phase one of #731: built, tested and benched, NOT selectable.</b>
    /// RNNoise is still the only engine the app runs. This class is reachable
    /// from code and from <c>tools/nrbench</c>; putting it in front of an
    /// operator waits on Noel's rulings.
    /// </para>
    /// <para>
    /// <b>The binary and the model are pinned</b>, and how they were built is in
    /// <c>runtimes/win-x64/native/README.md</c>: upstream <c>main</c> at
    /// <c>7b14b895</c> (the code is unchanged since 2024-10-17; the model is
    /// byte-identical to tag <c>v0.5.6</c>'s). The C API needs a path to the
    /// model archive; there is no embedded default reachable from C, so the
    /// archive ships beside the DLL.
    /// </para>
    /// <para>
    /// <b>Why the model's hash is checked before anything is handed to the
    /// library.</b> The C API reports failure by panicking, and the DLL is built
    /// with panics set to abort, so a missing, truncated or wrong model file
    /// would not return an error: it would end the whole process. The hash
    /// check turns every one of those into <see cref="IsAvailable"/> = false
    /// with a reason, before the library is called at all.
    /// </para>
    /// <para>
    /// <b>Loaded by absolute path</b>, bound by name from the handle, never
    /// through the Windows search order. In the app the path comes from
    /// <c>NativeLoader.vb</c> (via <see cref="LibraryLocator"/>), which owns
    /// where native libraries live; tests and the bench pass a path.
    /// </para>
    /// </remarks>
    public sealed class DeepFilterNet3Engine : IDenoiseEngine
    {
        /// <summary>The shipped file name (built as <c>df.dll</c> upstream, renamed).</summary>
        public const string LibraryFileName = "deepfilter.dll";

        /// <summary>The attenuation limit's stops, in decibels: fine at the gentle end (Noel, 2026-10-17). 100 is shown as "unlimited".
        /// The engine owns them (#1016): they used to live in DenoiseEngineCatalog, which needs the radio layer, so the noise bench
        /// tool could not compile this file on its own. Declared before SettingDescriptors, which reads it during static initialisation.</summary>
        public static readonly IReadOnlyList<double> LimitStops = new double[] { 0, 3, 6, 9, 12, 15, 18, 24, 30, 40, 60, 100 };

        /// <summary>Upstream's DeepFilterNet3 model archive, shipped beside the DLL unchanged.</summary>
        public const string ModelFileName = "DeepFilterNet3_onnx.tar.gz";

        /// <summary>
        /// SHA-256 of <see cref="ModelFileName"/> at upstream tag v0.5.6
        /// (<c>models/DeepFilterNet3_onnx.tar.gz</c>, 7,983,136 bytes), and
        /// byte-identical at the current pin, <c>main</c> at 7b14b895 (same git
        /// blob, 1c4f4ffe). Bump with the pin.
        /// </summary>
        public const string ModelSha256 = "c94d91f70911001c946e0fabb4aa9adc37045f45a03b56008cb0c8244cb63616";

        /// <summary>Upstream's default attenuation limit: 100 dB, which means no limit.</summary>
        public const float DefaultAttenuationLimitDb = 100f;

        /// <summary>
        /// Where the app's copy of <see cref="LibraryFileName"/> lives. Set by
        /// <c>NativeLoader.Initialize</c>; when unset (tests, the bench) the
        /// default is <c>runtimes\win-{arch}\native</c> under the app base directory.
        /// </summary>
        public static Func<string?>? LibraryLocator { get; set; }

        private readonly string? _libraryPath;
        private readonly string? _modelPath;
        private Api? _api;
        private IntPtr _state;
        private sealed record Parameters(float Attenuation, float Beta);
        private Parameters _pending;
        private Parameters? _applied;
        private readonly float[] _in = new float[480];
        private readonly float[] _out = new float[480];

        /// <param name="attenuationLimitDb">Most the engine may take off, in dB. 100 = unlimited.</param>
        /// <param name="libraryPath">Absolute path to the DLL, or null for the app's copy.</param>
        /// <param name="modelPath">Absolute path to the model archive, or null for the one beside the DLL.</param>
        public DeepFilterNet3Engine(float attenuationLimitDb = DefaultAttenuationLimitDb,
                                    string? libraryPath = null, string? modelPath = null)
        {
            _pending = new Parameters(attenuationLimitDb, 0);
            _libraryPath = libraryPath;
            _modelPath = modelPath;
            Start();
        }

        public string Id => "deepfilternet3";

        public int SampleRate => 48000;

        /// <summary>Reported by the library (480 for this model); 480 if it never loaded.</summary>
        public int FrameLength { get; private set; } = 480;

        public bool IsAvailable => _state != IntPtr.Zero;

        /// <summary>
        /// 1,440 samples (30 ms) for this model: the analysis window overhangs
        /// the hop by one frame (fft_size 960 minus hop_size 480) and the model
        /// looks two frames ahead (df_lookahead = 2, conv_lookahead = 2, both
        /// from the model's config.ini at the pinned tag). Measured, not just
        /// derived: <c>EngineLatencyTests</c> finds it by cross-correlation, and
        /// tools/nrbench reports the same 30.0 ms.
        /// </summary>
        public int LatencySamples => LatencyAtFrame(FrameLength);

        /// <summary>The delay at a frame length, before an engine exists: the catalog's expected figure (Sprint 49 Track H2 bench round, item 4).</summary>
        public static int LatencyAtFrame(int frameLength) => (960 - frameLength) + 2 * frameLength;

        /// <summary>Why <see cref="IsAvailable"/> is false, in plain words; empty when it is true.</summary>
        public Unavailability Unavailability { get; private set; }
        public string UnavailabilityDetail { get; private set; } = "";
        public static IReadOnlyList<EngineSettingDescriptor> SettingDescriptors { get; } = new[] {
            // Stops, not a step (Sprint 49 Track E): fine at the gentle end, where
            // Noel heard the difference (2026-10-17), coarse above. 100 is spoken
            // as "unlimited". A stored value between stops snaps to the nearest
            // one on load (PcDenoiseSlot.RestoreSettings), never to the default.
            new EngineSettingDescriptor("attenuation_limit_db", "audio.denoise.attenuation_limit_db", EngineSettingKind.Number,
                new EngineSettingValue(9), 0, 100, 1, "audio.denoise.db", Stops: LimitStops),
            new EngineSettingDescriptor("post_filter_beta", "audio.denoise.post_filter_beta", EngineSettingKind.Number,
                new EngineSettingValue(0), 0, 0.05, 0.001, Advanced: true)
        };
        public IReadOnlyList<EngineSettingDescriptor> Settings => SettingDescriptors;
        public EngineSettingValue GetSetting(string name) => name switch {
            "attenuation_limit_db" => new EngineSettingValue(Volatile.Read(ref _pending).Attenuation),
            "post_filter_beta" => new EngineSettingValue(Volatile.Read(ref _pending).Beta),
            _ => throw new ArgumentException("Unknown setting", nameof(name))
        };
        public bool TrySetSetting(string name, EngineSettingValue value)
        {
            EngineSettingDescriptor? descriptor = null;
            for (int i = 0; i < Settings.Count; i++)
                if (Settings[i].Name == name) { descriptor = Settings[i]; break; }
            if (descriptor == null || !descriptor.Accepts(value)) return false;
            Parameters before, after;
            do {
                before = Volatile.Read(ref _pending);
                float next = (float)value.Number;
                if ((name == "attenuation_limit_db" ? before.Attenuation : before.Beta) == next) return true;
                after = name == "attenuation_limit_db" ? before with { Attenuation = (float)value.Number }
                    : before with { Beta = (float)value.Number };
            } while (Interlocked.CompareExchange(ref _pending, after, before) != before);
            return true;
        }

        /// <summary>The DLL actually loaded, or the path that was tried.</summary>
        public string LibraryPath { get; private set; } = "";

        /// <summary>The local SNR, in dB, the model reported for the most recent frame.</summary>
        public float LastFrameSnrDb { get; private set; }

        /// <summary>Frames processed since creation or <see cref="Reset"/>.</summary>
        public long FramesProcessed { get; private set; }

        /// <summary>Sum of every reported per-frame SNR, for a mean.</summary>
        public double SnrSumDb { get; private set; }

        public bool ProcessFrame(ReadOnlySpan<float> input, Span<float> output)
        {
            if (_state == IntPtr.Zero)
                throw new InvalidOperationException("DeepFilterNet3 is not available: " + UnavailabilityDetail);
            if (input.Length != FrameLength || output.Length != FrameLength)
                throw new ArgumentException($"DeepFilterNet3 frames are exactly {FrameLength} samples.");

            // Copied in and out: the C signature takes a mutable input pointer,
            // and nothing outside this class should have to trust that it is
            // never written.
            var pending = Volatile.Read(ref _pending);
            if (!ReferenceEquals(pending, _applied)) {
                _api!.SetAttenLim(_state, pending.Attenuation);
                _api.SetPostFilterBeta(_state, pending.Beta);
                _applied = pending;
            }
            input.CopyTo(_in);
            float snr = _api!.ProcessFrame(_state, _in, _out);
            _out.AsSpan(0, FrameLength).CopyTo(output);

            LastFrameSnrDb = snr;
            SnrSumDb += snr;
            FramesProcessed++;
            return true;
        }

        public void Reset()
        {
            Stop();
            FramesProcessed = 0;
            SnrSumDb = 0;
            LastFrameSnrDb = 0;
            Start();
        }

        public void Dispose() => Stop();

        private void Stop()
        {
            if (_state != IntPtr.Zero)
            {
                _api!.Free(_state);
                _state = IntPtr.Zero;
            }
        }

        private void Start()
        {
            string lib = _libraryPath ?? LocateLibrary();
            LibraryPath = lib;

            if (!File.Exists(lib))
            {
                Unavailable(Unavailability.LibraryMissing, $"{LibraryFileName} was not found at {lib}.");
                return;
            }

            string model = _modelPath ?? Path.Combine(Path.GetDirectoryName(lib) ?? "", ModelFileName);
            string? modelProblem = CheckModel(model);
            if (modelProblem != null)
            {
                Unavailable(Unavailability.ModelMissing, modelProblem);
                return;
            }

            var api = Api.Load(lib, out string? loadProblem);
            if (api == null)
            {
                Unavailable(Unavailability.InitFailed, loadProblem ?? $"{LibraryFileName} would not load.");
                return;
            }
            _api = api;

            IntPtr pathUtf8 = Marshal.StringToCoTaskMemUTF8(model);
            try
            {
                _state = api.Create(pathUtf8, Volatile.Read(ref _pending).Attenuation);
            }
            finally
            {
                Marshal.FreeCoTaskMem(pathUtf8);
            }

            if (_state == IntPtr.Zero)
            {
                Unavailable(Unavailability.InitFailed, "DeepFilterNet3 did not initialise its model.");
                return;
            }

            int frame = checked((int)api.GetFrameLength(_state));
            if (frame != _in.Length)
            {
                // The buffers are sized for this model; a different one is a
                // different pin and must be reviewed, not absorbed.
                Stop();
                Unavailable(Unavailability.InitFailed, $"DeepFilterNet3 reported a {frame}-sample frame; this build expects {_in.Length}.");
                return;
            }
            FrameLength = frame;
            Unavailability = Unavailability.None;
            UnavailabilityDetail = "";
            _applied = null;
        }

        private void Unavailable(Unavailability reasonCode, string reason)
        {
            Unavailability = reasonCode;
            UnavailabilityDetail = reason;
            Trace.WriteLine("DeepFilterNet3Engine: unavailable: " + reason);
        }

        private static string LocateLibrary()
        {
            try
            {
                string? fromLoader = LibraryLocator?.Invoke();
                if (!string.IsNullOrEmpty(fromLoader)) return fromLoader;
            }
            catch (Exception ex)
            {
                Trace.WriteLine("DeepFilterNet3Engine: library locator failed: " + ex.Message);
            }
            return DefaultLibraryPath();
        }

        /// <summary><c>runtimes\win-{arch}\native\deepfilter.dll</c> under the app base directory.</summary>
        public static string DefaultLibraryPath()
        {
            string arch = Environment.Is64BitProcess ? "x64" : "x86";
            return Path.Combine(AppContext.BaseDirectory, "runtimes", $"win-{arch}", "native", LibraryFileName);
        }

        /// <summary>Null when the model file is the pinned one; otherwise what is wrong with it.</summary>
        private static string? CheckModel(string path)
        {
            try
            {
                if (!File.Exists(path))
                    return $"The DeepFilterNet3 model was not found at {path}.";
                using var fs = File.OpenRead(path);
                string hash = Convert.ToHexString(SHA256.HashData(fs));
                if (!hash.Equals(ModelSha256, StringComparison.OrdinalIgnoreCase))
                    return $"The DeepFilterNet3 model at {path} is not the pinned file (SHA-256 {hash}).";
                return null;
            }
            catch (Exception ex)
            {
                return $"The DeepFilterNet3 model at {path} could not be read: {ex.Message}";
            }
        }

        /// <summary>
        /// The C API at upstream <c>main</c> 7b14b895, bound by name from one
        /// loaded handle. Signatures from <c>libDF/src/capi.rs</c> at that commit;
        /// <c>extern "C"</c> is cdecl on x86. The float arrays are blittable,
        /// so the marshaller pins them and passes the pointer.
        /// <para>
        /// <b><c>df_create</c> takes THREE arguments here</b>, where v0.5.6 took
        /// two: <c>(const char *path, float atten_lim, const char *log_level)</c>.
        /// A two-argument binding against this DLL leaves the third register
        /// undefined, and the library reads it as a C string whenever it is not
        /// null. We pass null, which upstream maps to "no logger", so
        /// <c>df_next_log_msg</c> and <c>df_free_log_msg</c> (new exports) are
        /// not bound. A v0.5.6 DLL ignores the extra argument.
        /// </para>
        /// </summary>
        private sealed class Api
        {
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate IntPtr CreateFn(IntPtr pathUtf8, float attenLim, IntPtr logLevelUtf8);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate UIntPtr GetFrameLengthFn(IntPtr st);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate void SetFloatFn(IntPtr st, float value);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate float ProcessFrameFn(IntPtr st, [In] float[] input, [Out] float[] output);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate void FreeFn(IntPtr st);

            private CreateFn _create = null!;
            private GetFrameLengthFn _frame = null!;
            private SetFloatFn _atten = null!;
            private SetFloatFn _beta = null!;
            private ProcessFrameFn _process = null!;
            private FreeFn _free = null!;

            // No logger: a null log_level makes df_create skip DfLogger::build.
            public IntPtr Create(IntPtr pathUtf8, float attenLim) => _create(pathUtf8, attenLim, IntPtr.Zero);
            public ulong GetFrameLength(IntPtr st) => _frame(st).ToUInt64();
            public void SetAttenLim(IntPtr st, float db) => _atten(st, db);
            public void SetPostFilterBeta(IntPtr st, float beta) => _beta(st, beta);
            public float ProcessFrame(IntPtr st, float[] input, float[] output) => _process(st, input, output);
            public void Free(IntPtr st) => _free(st);

            /// <summary>
            /// One handle per process, through the shared loader (#1016, Sprint 49
            /// Track S; NativeEngineLibrary). The checks and the two problems they
            /// report are unchanged, in the same order: the file will not load,
            /// then the file loads but lacks the C API. A handle refused for a
            /// missing export is now freed rather than kept.
            /// </summary>
            public static Api? Load(string path, out string? problem)
            {
                problem = null;
                var api = NativeEngineLibrary.TryLoad(path, "deepfilter", exports =>
                {
                    var create = exports.TryBind<CreateFn>("df_create");
                    var frame = exports.TryBind<GetFrameLengthFn>("df_get_frame_length");
                    var atten = exports.TryBind<SetFloatFn>("df_set_atten_lim");
                    var beta = exports.TryBind<SetFloatFn>("df_set_post_filter_beta");
                    var process = exports.TryBind<ProcessFrameFn>("df_process_frame");
                    var free = exports.TryBind<FreeFn>("df_free");
                    if (create == null || frame == null || atten == null || beta == null || process == null || free == null) return null;
                    return new Api { _create = create, _frame = frame, _atten = atten, _beta = beta, _process = process, _free = free };
                }, out bool loaded);
                if (api != null) return api;
                problem = loaded
                    ? $"{path} loaded but does not export DeepFilterNet's C API."
                    : $"{path} exists but would not load (wrong architecture, or a missing dependency).";
                return null;
            }
        }
    }
}
