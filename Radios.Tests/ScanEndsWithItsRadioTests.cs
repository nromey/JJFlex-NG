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
            object link = new object();
            object linkSince = new object();
            var answers = Ask(new (object?, object?, object?, object?, bool)[]
            {
                (started, started, link, link, true),        // the same radio and connection, up: the scan runs
                (started, since, link, link, true),          // a radio connected since: it must not be tuned
                (started, null, link, null, false),          // no radio: nothing to write to
                (null, since, null, linkSince, true),        // a scan with no owner recorded: it stops
                // Repair round 2 (#1364): the radio object outlives an unexpected drop.
                (started, started, link, link, false),       // the same radio, its link down: it stops
                (started, started, link, linkSince, true),   // the same radio, reconnected since: it stops
            });
            Assert.Equal(new[] { true, false, false, false, false, false }, answers);
        }

        [Fact]
        public void A_scan_running_or_paused_ends_when_its_radios_connection_falls()
        {
            // Repair round 2 (#1364): not only on a deliberate disconnect.
            string events = Vb("ApplicationEvents.vb");
            int hook = events.IndexOf("WpfMainWindow.ConnectionFellCallback =", StringComparison.Ordinal);
            Assert.True(hook > 0, "the connection-fell hook is not wired");
            string body = events.Substring(hook, events.IndexOf("End Sub", hook, StringComparison.Ordinal) - hook);
            Assert.Contains("If scanstate <> scans.none Then", body, StringComparison.Ordinal);
            Assert.Contains("scan.StopScan()", body, StringComparison.Ordinal);

            string window = File.ReadAllText(Path.Combine(FieldKeyMapScan.RepoRoot(), "JJFlexWpf", "MainWindow.xaml.cs"));
            int changed = window.IndexOf("private void ConnectionChanged(FlexBase rig)", StringComparison.Ordinal);
            Assert.True(changed > 0, "ConnectionChanged moved");
            string changedBody = window.Substring(changed, window.IndexOf("\n    }", changed, StringComparison.Ordinal) - changed);
            Assert.Contains("if (!rig.IsConnected) ConnectionFell();", changedBody, StringComparison.Ordinal);

            // A paused scan asks before it resumes, and the rule binds the link too.
            string scan = Vb("scan.vb");
            string resume = Member(scan, "Friend Sub resumeScan()", "End Sub");
            int ask = resume.IndexOf("If Not ScanMayTouchNow() Then", StringComparison.Ordinal);
            int start = resume.IndexOf("scanTimer.Start()", StringComparison.Ordinal);
            Assert.True(ask > 0 && start > ask, "a paused scan must ask whose connection it is before it resumes");
            string globals = Vb("globals.vb");
            Assert.Contains("Return scan.ScanMayTouch(scanRadio, RigControl, scanLink, ScanLinkNow(),\n"
                + "                                 RigControl IsNot Nothing AndAlso RigControl.IsConnected)", globals, StringComparison.Ordinal);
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
            int ask = body.IndexOf("If Not ScanMayTouchNow() Then", StringComparison.Ordinal);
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
            string start = Member(scan, "Friend Function StartLinearScan(", "End Function");
            int stopFirst = start.IndexOf("StopScan()", StringComparison.Ordinal);
            int owner = start.IndexOf("scanRadio = RigControl", StringComparison.Ordinal);
            int link = start.IndexOf("scanLink = ScanLinkNow()", StringComparison.Ordinal);
            Assert.True(link > stopFirst && link < start.IndexOf("scanTimer.Start()", StringComparison.Ordinal),
                "a linear scan records its connection before its timer starts (#1364, repair round 2)");
            int timer = start.IndexOf("scanTimer.Start()", StringComparison.Ordinal);
            Assert.True(stopFirst > 0 && owner > stopFirst && timer > owner,
                "a linear scan records its radio after the old scan stops and before its timer starts");

            string stopScan = Member(scan, "Friend Sub StopScan()", "End Sub");
            Assert.Contains("scanRadio = Nothing", stopScan, StringComparison.Ordinal);
            Assert.Contains("scanLink = Nothing", stopScan, StringComparison.Ordinal);

            // The memory scan's dialog starts its timer before it returns, so
            // the owner is recorded before the dialog opens.
            string globals = Vb("globals.vb");
            int memOwner = globals.IndexOf("scanLink = ScanLinkNow()\n                            scanRadio = RigControl\n                            MemoryScan.ShowDialog()", StringComparison.Ordinal);
            Assert.True(memOwner > 0, "the memory scan records its radio before its dialog opens");
        }

        [Fact]
        public void Start_asks_whether_its_connection_is_still_the_live_one_before_it_writes_anything()
        {
            // Repair round 3 (Codex's re-check of #1364): both Starts wrote the
            // Running status and tuned before any question, so a Start pressed
            // after the radio dropped tuned no radio, or a radio connected since.
            string scan = Vb("scan.vb");
            string linear = Member(scan, "Friend Function StartLinearScan(", "End Function");
            int ask = linear.IndexOf("If ScanStartRefused(scanOpenedOn, scanOpenedLink, \"Linear scan\") Then Return False", StringComparison.Ordinal);
            Assert.True(ask > 0, "the linear Start no longer asks");
            foreach (string write in new[] { "StopScan()", "scanLink = ScanLinkNow()", "StatusBox.Write(\"Scan\", Running)",
                                             "RigControl.Frequency = curScanFreq", "scanTimer.Start()" })
                Assert.True(linear.IndexOf(write, StringComparison.Ordinal) > ask, write + " comes before the question");
            string button = Member(scan, "Private Sub StartButton_Click(", "End Sub");
            Assert.Contains("If Not StartLinearScan(low, high, incstr, Speed.Text) Then", button, StringComparison.Ordinal);

            string memory = Member(Vb("MemoryScan.vb"), "Private Sub StartButton_Click(", "End Sub");
            int memAsk = memory.IndexOf("If ScanStartRefused(scanRadio, scanLink, \"Memory scan\") Then", StringComparison.Ordinal);
            Assert.True(memAsk > 0, "the memory Start no longer asks");
            foreach (string write in new[] { "scanstate = scans.memory", "StatusBox.Write(\"Scan\", Running)",
                                             "RigControl.SelectMemoryByName(memories(memoryID))", "scanTimer.Start()" })
                Assert.True(memory.IndexOf(write, StringComparison.Ordinal) > memAsk, write + " comes before the question");

            // The rule is the ticks' own, on the connection the dialog was opened on.
            string globals = Vb("globals.vb");
            string refused = Member(globals, "Friend Function ScanStartRefused(", "End Function");
            Assert.Contains("If scan.ScanMayTouch(startedOn, RigControl, startedLink, ScanLinkNow(),", refused, StringComparison.Ordinal);
            Assert.Equal(3, CountOf(globals, "NoteScanDialogOpening()"));        // its definition and both linear dialog doors
            Assert.True(globals.IndexOf("NoteScanDialogOpening()\n                        scan.ShowDialog()", StringComparison.Ordinal) > 0);
        }

        [Fact]
        public void A_scan_dialog_whose_connection_has_gone_refuses_before_any_field_check_and_says_so_after_it_has_closed()
        {
            // Repair round 4 (Codex's re-check of #1364): both Starts judged
            // the fields first, so a dialog whose radio had gone answered "the
            // ending frequency must exceed the starting frequency"; and the
            // refusal was spoken inside a dialog that was closing, where the
            // window change flushes it.
            string scan = Vb("scan.vb");
            string button = Member(scan, "Private Sub StartButton_Click(", "End Sub");
            int linearAsk = button.IndexOf("If ScanStartRefused(scanOpenedOn, scanOpenedLink, \"Linear scan\") Then", StringComparison.Ordinal);
            Assert.True(linearAsk > 0, "the linear Start's button no longer asks first");
            Assert.True(button.IndexOf("If Not checkScan(low, high, incstr) Then", StringComparison.Ordinal) > linearAsk,
                "the linear Start judges its fields before the connection");
            Assert.Contains("DialogResult = DialogResult.Cancel", button.Substring(linearAsk, 160), StringComparison.Ordinal);

            string memory = Member(Vb("MemoryScan.vb"), "Private Sub StartButton_Click(", "End Sub");
            int memAsk = memory.IndexOf("If ScanStartRefused(scanRadio, scanLink, \"Memory scan\") Then", StringComparison.Ordinal);
            Assert.True(memAsk > 0, "the memory Start no longer asks");
            foreach (string check in new[] { "GroupsCheckBox.CheckedIndices.Count = 0", "MsgBox(scan.SpeedError)", "MsgBox(noMemories)" })
                Assert.True(memory.IndexOf(check, StringComparison.Ordinal) > memAsk, check + " is judged before the connection");

            // Said after the dialog, never inside it.
            string globals = Vb("globals.vb");
            string refused = Member(globals, "Friend Function ScanStartRefused(", "End Function");
            Assert.DoesNotContain("Speak(", refused, StringComparison.Ordinal);
            Assert.Contains("scanStartRefusalOwed = which", refused, StringComparison.Ordinal);
            string say = Member(globals, "Friend Sub SayOwedScanStartRefusal()", "\n    End Sub");
            Assert.Contains("connect.scan.start_connection_gone", say, StringComparison.Ordinal);   // its own DRAFT sentence
            Assert.Contains("DispatcherPriority.ApplicationIdle", say, StringComparison.Ordinal);
            Assert.Contains("Task.Delay(ScanRefusalSettleMs)", say, StringComparison.Ordinal);
            int closed = say.IndexOf("its dialog has closed", StringComparison.Ordinal);
            int saidNow = say.IndexOf("said now, after its dialog closed", StringComparison.Ordinal);
            Assert.True(closed > 0 && saidNow > closed, "the trace shows the close, then the sentence");
            Assert.True(CountOf(globals, "SayOwedScanStartRefusal()") == 4, "its definition and the three doors");
            Assert.True(globals.IndexOf("scan.ShowDialog()\n                        SayOwedScanStartRefusal()", StringComparison.Ordinal) > 0);
            Assert.True(globals.IndexOf("scan.doPreset(sd, True)\n                                SayOwedScanStartRefusal()", StringComparison.Ordinal) > 0);
            Assert.True(globals.IndexOf("If scanstate = scans.none Then scanRadio = Nothing\n                            SayOwedScanStartRefusal()", StringComparison.Ordinal) > 0);

            // The saved scan door records its connection before its picker opens.
            string useSaved = Member(globals, ".UseSavedScan = Sub(name)", "End Sub,");
            int note = useSaved.IndexOf("NoteScanDialogOpening()", StringComparison.Ordinal);
            int picker = useSaved.IndexOf("SelectScan.ShowDialog()", StringComparison.Ordinal);
            Assert.True(note > 0 && picker > note, "the saved scan's connection is taken when its picker returns");
        }

        private static int CountOf(string src, string what)
        {
            int n = 0;
            for (int i = src.IndexOf(what, StringComparison.Ordinal); i >= 0; i = src.IndexOf(what, i + 1, StringComparison.Ordinal)) n++;
            return n;
        }

        private static string Vb(string name) =>
            File.ReadAllText(Path.Combine(FieldKeyMapScan.RepoRoot(), name)).Replace("\r\n", "\n");

        private static string Member(string src, string signature, string end)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, signature + " is missing");
            return src.Substring(start, src.IndexOf(end, start, StringComparison.Ordinal) - start);
        }

        private static bool[] Ask((object?, object?, object?, object?, bool)[] pairs)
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
        private static WeakReference AskInIsolatedContext(string app, (object?, object?, object?, object?, bool)[] pairs, Action<bool[]> report)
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
                report(pairs.Select(p => (bool)rule!.Invoke(null, new[] { p.Item1, p.Item2, p.Item3, p.Item4, (object?)p.Item5 })!).ToArray());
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
