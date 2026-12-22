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
    /// <para>These tests call prism_config_init and prism_init through
    /// <see cref="PrismNative"/>'s own declarations, on the real DLL under
    /// runtimes/win-x64/native. They create a context and no backend, so
    /// nothing speaks, no window is made and no screen reader is contacted.
    /// The DLL is loaded by absolute path first, so the DllImport by name
    /// resolves to that already-loaded module rather than to whatever the
    /// search order would find.</para>
    /// </remarks>
    public class PrismConfigLayoutTests
    {
        private static readonly object LoadGate = new();
        private static IntPtr _prism;

        private static void LoadShippedPrism()
        {
            lock (LoadGate)
            {
                if (_prism != IntPtr.Zero) return;
                string path = Path.Combine(RepoRoot(), "runtimes", "win-x64", "native", "prism.dll");
                Assert.True(File.Exists(path), "prism.dll not found at " + path);
                _prism = NativeLibrary.Load(path);
            }
        }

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
            LoadShippedPrism();
            var cfg = PrismNative.prism_config_init();

            Assert.Equal(4, cfg.Version);
            Assert.Equal(IntPtr.Zero, cfg.Registry);
            Assert.Equal(IntPtr.Zero, cfg.AvailabilityCallback);
            Assert.Equal(IntPtr.Zero, cfg.AvailabilityUserdata);
            Assert.Equal(0u, cfg.AvailabilityPollIntervalMs);
            Assert.Equal(0u, cfg.AvailabilityDebounceSamples);
            Assert.Equal(0u, cfg.AvailabilityBackoffMaxMs);
            Assert.False(cfg.AvailabilityAutoPowerManage);
            Assert.Equal(IntPtr.Zero, cfg.AvailabilityBaselineCallback);
        }

        [Fact]
        public void Init_accepts_the_version_it_returned_and_refuses_a_newer_one()
        {
            LoadShippedPrism();
            var cfg = PrismNative.prism_config_init();
            Assert.Equal(4, cfg.Version);

            IntPtr ctx = PrismNative.prism_init(ref cfg);
            try
            {
                Assert.NotEqual(IntPtr.Zero, ctx);
            }
            finally
            {
                if (ctx != IntPtr.Zero) PrismNative.prism_shutdown(ctx);
            }

            // Positive control that the version is really checked: prism_init
            // returns null for a version above its own PRISM_CONFIG_VERSION.
            var tooNew = PrismNative.prism_config_init();
            tooNew.Version = 5;
            IntPtr refused = PrismNative.prism_init(ref tooNew);
            if (refused != IntPtr.Zero) PrismNative.prism_shutdown(refused);
            Assert.Equal(IntPtr.Zero, refused);
        }

        [Fact]
        public void The_dll_reports_the_pinned_version_text()
        {
            LoadShippedPrism();
            // A convenience, not the record (the pinned SHA is): the text is
            // read from Prism's VERSION file at configure time.
            Assert.Equal("1.0.0-rc1", PrismNative.ReadUtf8(PrismNative.prism_version_string()));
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
