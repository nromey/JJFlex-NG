using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace JJFlexWpf
{
    /// <summary>
    /// The functions of NVIDIA's Audio Effects runtime that JJ Flexible calls,
    /// and no others (#768). Written from NVIDIA's public 1.x guide. A table
    /// rather than imports, so a test hands the engine a pretend one and never
    /// loads the runtime. Every function returns a status, 0 for success.
    /// </summary>
    /// <remarks>
    /// <b>The runtime's own reset, NvAFX_Reset, is left out on purpose, so that
    /// nobody can call it.</b> In runtime 1.6.1.2 it is faulty (seen on a real card,
    /// 2026-12-28): each call answers success and makes the effect's delay a frame
    /// longer for good, and after a few the process dies inside NvAFX_Run. Noise
    /// through the effect pushes the old sound out instead (<see cref="NvidiaNoiseEngine"/>).
    /// </remarks>
    internal sealed class NvidiaAfxApi
    {
        // Statuses worth telling apart.
        public const int Success = 0;
        public const int CardNotSupported = 11;
        public const int NoSupportedCard = 12;
        public const int GraphicsFault = 14;

        // The effect and its settings, by the guide's names.
        public const string Denoiser = "denoiser";
        public const string ModelPath = "model_path";
        public const string Intensity = "intensity_ratio";
        public const string UseDefaultGpu = "use_default_gpu";
        public const string SampleRate = "input_sample_rate";
        public const string FrameLength = "num_input_samples_per_frame";
        public const string Channels = "num_input_channels";

        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
        public delegate int CreateEffect(string selector, out IntPtr effect);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int OnEffect(IntPtr effect);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
        public delegate int SetText(IntPtr effect, string name, string value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        public delegate int SetWhole(IntPtr effect, string name, uint value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        public delegate int GetWhole(IntPtr effect, string name, out uint value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        public delegate int SetReal(IntPtr effect, string name, float value);
        /// <summary>One frame: <paramref name="input"/> and <paramref name="output"/> each point at an array of one pointer per channel.</summary>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int RunFrame(IntPtr effect, IntPtr input, IntPtr output, uint samples, uint channels);

        public required CreateEffect Create { get; init; }
        public required OnEffect Destroy { get; init; }
        public required OnEffect Load { get; init; }
        public required SetText SetString { get; init; }
        public required SetWhole SetU32 { get; init; }
        public required GetWhole GetU32 { get; init; }
        public required SetReal SetFloat { get; init; }
        public required RunFrame Run { get; init; }

        /// <summary>
        /// The installed runtime's own functions. Its helper libraries are
        /// looked for beside it and then in Windows' own folder, nowhere else,
        /// so a file left beside the app or on PATH is never picked up instead.
        /// Loaded apart, so a load that hangs keeps no other engine waiting.
        /// </summary>
        public static NvidiaAfxApi From(string libraryPath) =>
            NativeEngineLibrary.LoadApart(libraryPath, "nvidia-afx", e =>
            {
                TraceHelpersFromElsewhere(libraryPath);
                return Bound(e);
            }, NativeEngineLibrary.OnlyBesideItselfOrInSystem32);

        private static NvidiaAfxApi Bound(NativeEngineLibrary.Exports e) => new()
        {
            Create = e.Bind<CreateEffect>("NvAFX_CreateEffect"),
            Destroy = e.Bind<OnEffect>("NvAFX_DestroyEffect"),
            Load = e.Bind<OnEffect>("NvAFX_Load"),
            SetString = e.Bind<SetText>("NvAFX_SetString"),
            SetU32 = e.Bind<SetWhole>("NvAFX_SetU32"),
            GetU32 = e.Bind<GetWhole>("NvAFX_GetU32"),
            SetFloat = e.Bind<SetReal>("NvAFX_SetFloat"),
            Run = e.Bind<RunFrame>("NvAFX_Run"),
        };

        /// <summary>The helpers runtime 1.6.1.2 has beside it: one that is missing there can still come from elsewhere.</summary>
        internal static readonly string[] HelperNames =
            { "cublas64_12.dll", "cublasLt64_12.dll", "cufft64_11.dll", "libcrypto-3-x64.dll", "nvinfer_10.dll", "nvrtc64_120_0.dll" };

        /// <summary>
        /// A helper library somebody else's software had already loaded into this
        /// process is used in place of the one beside the runtime: Windows goes by
        /// the name alone. That is not refused, only written down, so a fault it
        /// caused can be told from the runtime's own.
        /// </summary>
        private static void TraceHelpersFromElsewhere(string libraryPath)
        {
            try
            {
                string folder = Path.GetDirectoryName(libraryPath)!;
                var helpers = new HashSet<string>(HelperNames, StringComparer.OrdinalIgnoreCase);
                foreach (string file in Directory.EnumerateFiles(folder, "*.dll")) helpers.Add(Path.GetFileName(file));
                helpers.Remove(Path.GetFileName(libraryPath));
                using var process = Process.GetCurrentProcess();
                foreach (ProcessModule module in process.Modules)
                    if (module.FileName is { } path && helpers.Contains(Path.GetFileName(path))
                        && !string.Equals(Path.GetDirectoryName(path), folder, StringComparison.OrdinalIgnoreCase))
                        Trace.WriteLine("NvidiaAfxApi: a helper library is loaded from a folder other than the runtime's: " + path);
            }
            catch (Exception ex) { Trace.WriteLine("NvidiaAfxApi: where the helper libraries came from could not be read: " + ex.Message); }
        }
    }
}
