#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// A scan ends with its radio (#1364, repair round 1). The radio-power flag
    /// made Start scan and Use a saved scan live again, and the scan's timer is
    /// the main window's, so it outlived the radio: every tick after a
    /// disconnect wrote to no radio and threw into the crash reporter, and
    /// after a reconnect it tuned the new radio with the old scan's settings.
    /// Now <c>CloseTheRadio</c> stops any scan before the radio goes, and every
    /// tick asks whether the radio in hand is still the one its scan started
    /// on, stopping the scan instead of writing when it is not.
    /// </summary>
    /// <remarks>
    /// The tick runs in VB, on a WinForms form, against the app's global
    /// radio, so no windowless test can run it. What runs: the ownership rule
    /// itself (<c>scan.ScanMayTouch</c>), called from the built app assembly in
    /// a collectible context as <see cref="OperatorAddSaveFirstTests"/> calls
    /// its step; and source pins for where it is asked and where the owner is
    /// set and cleared. Needs <c>JJFlexRadio.vbproj</c> built first.
    /// </remarks>
    [Collection(BuiltAppAssemblyCollection.Name)]
    public sealed class ScanEndsWithItsRadioTests
    {
        [Fact]
        public void A_tick_may_touch_only_the_radio_its_scan_started_on()
        {
            object started = new object();
            object since = new object();
            var answers = Ask(new (object?, object?)[]
            {
                (started, started),   // the same connection: the scan runs
                (started, since),     // a radio connected since: it must not be tuned
                (started, null),      // no radio: nothing to write to
                (null, since),        // a scan with no owner recorded: it stops
            });
            Assert.Equal(new[] { true, false, false, false }, answers);
        }

        [Fact]
        public void CloseTheRadio_stops_a_scan_before_it_lets_go_of_the_radio()
        {
            string close = Member(Vb("globals.vb"), "Friend Sub CloseTheRadio()", "End Sub");
            int stop = close.IndexOf("If scanstate <> scans.none Then scan.StopScan()", StringComparison.Ordinal);
            Assert.True(stop > 0, "CloseTheRadio no longer stops a running scan");
            int dispose = close.IndexOf("RigControl.Dispose()", StringComparison.Ordinal);
            int cleared = close.IndexOf("RigControl = Nothing", StringComparison.Ordinal);
            Assert.True(dispose > stop && cleared > stop, "the scan must stop before the radio is disposed and cleared");
        }

        [Fact]
        public void Every_tick_asks_whose_radio_it_is_before_either_kind_of_scan_runs()
        {
            string events = Vb("ApplicationEvents.vb");
            int handler = events.IndexOf("AddHandler WpfMainWindow.ScanTimerTick,", StringComparison.Ordinal);
            Assert.True(handler > 0, "the scan tick's dispatcher moved");
            string body = events.Substring(handler, events.IndexOf("End Sub", handler, StringComparison.Ordinal) - handler);
            int ask = body.IndexOf("If Not scan.ScanMayTouch(scanRadio, RigControl) Then", StringComparison.Ordinal);
            int stop = body.IndexOf("scan.StopScan()", StringComparison.Ordinal);
            int ret = body.IndexOf("Return", StringComparison.Ordinal);
            int linear = body.IndexOf("scan.ScanTimer_Tick(s, args)", StringComparison.Ordinal);
            int memory = body.IndexOf("MemoryScan.ScanTimer_Tick(s, args)", StringComparison.Ordinal);
            Assert.True(ask > 0, "the tick no longer asks whose radio it is");
            Assert.True(stop > ask && ret > stop, "a stale tick must stop the scan and return");
            Assert.True(linear > ret && memory > ret, "both kinds of scan run only after the question");
        }

        [Fact]
        public void A_scan_records_its_radio_when_it_starts_and_forgets_it_when_it_stops()
        {
            string scan = Vb("scan.vb");
            string start = Member(scan, "Friend Sub StartLinearScan(", "End Sub");
            int stopFirst = start.IndexOf("StopScan()", StringComparison.Ordinal);
            int owner = start.IndexOf("scanRadio = RigControl", StringComparison.Ordinal);
            int timer = start.IndexOf("scanTimer.Start()", StringComparison.Ordinal);
            Assert.True(stopFirst > 0 && owner > stopFirst && timer > owner,
                "a linear scan records its radio after the old scan stops and before its timer starts");

            string stopScan = Member(scan, "Friend Sub StopScan()", "End Sub");
            Assert.Contains("scanRadio = Nothing", stopScan, StringComparison.Ordinal);

            // The memory scan's dialog starts its timer before it returns, so
            // the owner is recorded before the dialog opens.
            string globals = Vb("globals.vb");
            int memOwner = globals.IndexOf("scanRadio = RigControl\n                            MemoryScan.ShowDialog()", StringComparison.Ordinal);
            Assert.True(memOwner > 0, "the memory scan records its radio before its dialog opens");
        }

        private static string Vb(string name) =>
            File.ReadAllText(Path.Combine(FieldKeyMapScan.RepoRoot(), name)).Replace("\r\n", "\n");

        private static string Member(string src, string signature, string end)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, signature + " is missing");
            return src.Substring(start, src.IndexOf(end, start, StringComparison.Ordinal) - start);
        }

        private static bool[] Ask((object?, object?)[] pairs)
        {
            string? app = BuiltAppAssembly();
            Assert.True(app != null,
                "Build JJFlexRadio.vbproj (Debug, x64) first: this test calls the scan's ownership rule "
                + "from the built app assembly.");
            bool[] result = Array.Empty<bool>();
            WeakReference unloaded = AskInIsolatedContext(app!, pairs, r => result = r);
            for (int i = 0; unloaded.IsAlive && i < 20; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            return result;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference AskInIsolatedContext(string app, (object?, object?)[] pairs, Action<bool[]> report)
        {
            var context = new AssemblyLoadContext("scan-owner", isCollectible: true);
            string folder = Path.GetDirectoryName(app)!;
            context.Resolving += (ctx, name) =>
            {
                string candidate = Path.Combine(folder, name.Name + ".dll");
                return File.Exists(candidate) ? ctx.LoadFromAssemblyPath(candidate) : null;
            };
            try
            {
                Assembly assembly = context.LoadFromAssemblyPath(app);
                Type scan = assembly.GetTypes().Single(t => t.Name == "scan");
                MethodInfo? rule = scan.GetMethod("ScanMayTouch", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.True(rule != null, "scan.ScanMayTouch is missing");
                report(pairs.Select(p => (bool)rule!.Invoke(null, new[] { p.Item1, p.Item2 })!).ToArray());
            }
            finally
            {
                context.Unload();
            }
            return new WeakReference(context);
        }

        private static string? BuiltAppAssembly()
        {
            string root = FieldKeyMapScan.RepoRoot();
            foreach (string config in new[] { "Debug", "Release" })
            {
                string path = Path.Combine(root, "bin", "x64", config, "net10.0-windows", "win-x64", "jjflexible.dll");
                if (File.Exists(path)) return path;
            }
            return null;
        }
    }
}
