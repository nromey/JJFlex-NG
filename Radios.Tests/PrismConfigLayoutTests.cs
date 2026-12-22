using System;
using System.IO;
using System.Runtime.InteropServices;
using Radios.Speech;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// The shipped prism.dll and <see cref="PrismConfig"/> agree, proved
    /// without launching the app.
    /// </summary>
    /// <remarks>
    /// <para>A layout mismatch here does not fail a build or a test that never
    /// loads the DLL: prism_config_init returns the struct BY VALUE, through a
    /// hidden pointer, so a managed struct smaller than the native one has its
    /// stack overwritten on the first call and the app vanishes at launch (the
    /// story is in PrismConfig's own comment). At the v1.0.0-rc1 pin
    /// (4f5d359a) PRISM_CONFIG_VERSION went from 3 to 4 and the struct grew
    /// from 48 to 56 bytes on x64, by one trailing pointer.</para>
    /// <para>These tests call prism_config_init and prism_init on the real
    /// DLL under runtimes/win-x64/native, with <see cref="PrismConfig"/> as the
    /// marshalled type. They create a context and no backend, so nothing
    /// speaks, no window is made and no screen reader is contacted.</para>
    /// <para><b>They call a RENAMED COPY, never <see cref="PrismNative"/>'s
    /// DllImports, and that is load-bearing.</b> The test output has no
    /// prism.dll, so in this process <c>DllImport("prism")</c> fails and
    /// ScreenReaderOutput falls back to no backend. The first version of this
    /// class loaded runtimes/win-x64/native/prism.dll by path; Windows then
    /// matched every later <c>DllImport("prism")</c> to that loaded module, the
    /// next test to touch ScreenReaderOutput with render on brought up a LIVE
    /// Prism backend in the test host, and the desk-safety refusals of later
    /// classes failed 3,807 tests (2026-12-21, caught on the first full run).
    /// A module named <c>prism-layout-probe.dll</c> can never satisfy a lookup
    /// for <c>prism.dll</c>, and every test here ends by asserting that no
    /// module called prism.dll is loaded.</para>
    /// </remarks>
    public class PrismConfigLayoutTests
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate PrismConfig ConfigInitFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr InitFn(ref PrismConfig cfg);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void ShutdownFn(IntPtr ctx);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr VersionStringFn();

        private sealed class Probe
        {
            public ConfigInitFn ConfigInit = null!;
            public InitFn Init = null!;
            public ShutdownFn Shutdown = null!;
            public VersionStringFn VersionString = null!;
        }

        private static readonly object LoadGate = new();
        private static Probe? _probe;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr GetModuleHandleW(string name);

        private static Probe LoadShippedPrism()
        {
            lock (LoadGate)
            {
                if (_probe != null) return _probe;
                string shipped = Path.Combine(RepoRoot(), "runtimes", "win-x64", "native", "prism.dll");
                Assert.True(File.Exists(shipped), "prism.dll not found at " + shipped);

                // One folder per DLL content, so runs reuse a copy instead of
                // leaving one per run (a loaded DLL cannot be deleted at exit).
                string sha;
                using (var fs = File.OpenRead(shipped))
                    sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(fs));
                string dir = Path.Combine(Path.GetTempPath(), "jjflex-prism-layout-probe", sha.Substring(0, 16));
                Directory.CreateDirectory(dir);
                string copy = Path.Combine(dir, "prism-layout-probe.dll");
                if (!File.Exists(copy))
                {
                    string staging = copy + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    File.Copy(shipped, staging);
                    try { File.Move(staging, copy); }
                    catch (IOException) { File.Delete(staging); }   // another run put it there first
                }

                IntPtr h = NativeLibrary.Load(copy);
                _probe = new Probe
                {
                    ConfigInit = Bind<ConfigInitFn>(h, "prism_config_init"),
                    Init = Bind<InitFn>(h, "prism_init"),
                    Shutdown = Bind<ShutdownFn>(h, "prism_shutdown"),
                    VersionString = Bind<VersionStringFn>(h, "prism_version_string"),
                };
                return _probe;
            }
        }

        private static T Bind<T>(IntPtr h, string name) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(h, name));

        /// <summary>The thing the rename exists for: no module of the bare name
        /// is in this process, so no DllImport("prism") can reach a real backend.</summary>
        private static void AssertNoPrismDllLoaded() =>
            Assert.Equal(IntPtr.Zero, GetModuleHandleW("prism.dll"));

        [Fact]
        public void The_managed_struct_has_the_native_x64_layout()
        {
            Assert.Equal(8, IntPtr.Size);
            Assert.Equal(56, Marshal.SizeOf<PrismConfig>());
            Assert.Equal(0, Offset(nameof(PrismConfig.Version)));
            Assert.Equal(8, Offset(nameof(PrismConfig.Registry)));
            Assert.Equal(16, Offset(nameof(PrismConfig.AvailabilityCallback)));
            Assert.Equal(24, Offset(nameof(PrismConfig.AvailabilityUserdata)));
            Assert.Equal(32, Offset(nameof(PrismConfig.AvailabilityPollIntervalMs)));
            Assert.Equal(36, Offset(nameof(PrismConfig.AvailabilityDebounceSamples)));
            Assert.Equal(40, Offset(nameof(PrismConfig.AvailabilityBackoffMaxMs)));
            Assert.Equal(44, Offset(nameof(PrismConfig.AvailabilityAutoPowerManage)));
            Assert.Equal(48, Offset(nameof(PrismConfig.AvailabilityBaselineCallback)));
        }

        [Fact]
        public void Config_init_returns_version_4_and_every_other_field_zero()
        {
            var prism = LoadShippedPrism();
            var cfg = prism.ConfigInit();

            Assert.Equal(4, cfg.Version);
            Assert.Equal(IntPtr.Zero, cfg.Registry);
            Assert.Equal(IntPtr.Zero, cfg.AvailabilityCallback);
            Assert.Equal(IntPtr.Zero, cfg.AvailabilityUserdata);
            Assert.Equal(0u, cfg.AvailabilityPollIntervalMs);
            Assert.Equal(0u, cfg.AvailabilityDebounceSamples);
            Assert.Equal(0u, cfg.AvailabilityBackoffMaxMs);
            Assert.False(cfg.AvailabilityAutoPowerManage);
            Assert.Equal(IntPtr.Zero, cfg.AvailabilityBaselineCallback);
            AssertNoPrismDllLoaded();
        }

        [Fact]
        public void Init_accepts_the_version_it_returned_and_refuses_a_newer_one()
        {
            var prism = LoadShippedPrism();
            var cfg = prism.ConfigInit();
            Assert.Equal(4, cfg.Version);

            IntPtr ctx = prism.Init(ref cfg);
            try
            {
                Assert.NotEqual(IntPtr.Zero, ctx);
            }
            finally
            {
                if (ctx != IntPtr.Zero) prism.Shutdown(ctx);
            }

            // Positive control that the version is really checked: prism_init
            // returns null for a version above its own PRISM_CONFIG_VERSION.
            var tooNew = prism.ConfigInit();
            tooNew.Version = 5;
            IntPtr refused = prism.Init(ref tooNew);
            if (refused != IntPtr.Zero) prism.Shutdown(refused);
            Assert.Equal(IntPtr.Zero, refused);
            AssertNoPrismDllLoaded();
        }

        [Fact]
        public void The_dll_reports_the_pinned_version_text()
        {
            var prism = LoadShippedPrism();
            // A convenience, not the record (the pinned SHA is): the text is
            // read from Prism's VERSION file at configure time.
            Assert.Equal("1.0.0-rc1", PrismNative.ReadUtf8(prism.VersionString()));
            AssertNoPrismDllLoaded();
        }

        private static int Offset(string field) => (int)Marshal.OffsetOf<PrismConfig>(field);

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
