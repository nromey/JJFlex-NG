using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using JJTrace;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// The last-resort carrier drops never wait on the trace listener before
    /// they ask the radio to unkey. A direct <c>Tracing.TraceLine</c> takes the
    /// trace listener's lock and the disk; on these paths a stall there delayed
    /// both carrier-off requests: the push to talk controller's drop for a
    /// caller that must not wait (the key hook's fault), its full kill (the
    /// watchdog's, from the thread pool when the UI thread is not answering),
    /// and the kill switch's own catch between the two carriers. Each now
    /// queues its line with <see cref="Tracing.TraceLineDeferred(string, TraceLevel)"/>,
    /// stamped with its own time, as the key hook's callback does since
    /// <see cref="HookThreadTraceTests"/>.
    /// </summary>
    /// <remarks>
    /// The controller and the hook are in JJFlexWpf, which this project does
    /// not reference, so they are pinned here in source; their behaviour tests,
    /// a blocked listener that does not stop the carrier-off, are
    /// <c>JJFlexWpf.Tests</c>' <c>ControllerDropBlockedTraceTests</c>. The kill
    /// switch's catch is in Radios and is driven here in behaviour.
    /// </remarks>
    public sealed class CarrierDropTraceSourceTests
    {
        private static string Controller() => Read("JJFlexWpf", "PttSafetyController.cs");
        private static string Keys() => Read("JJFlexWpf", "SystemWideKeys.cs");

        [Fact]
        public void The_drop_for_a_caller_that_must_not_wait_traces_nothing_directly()
        {
            string body = Code(MethodBody(Controller(), "public void DropCarrierNow(string source)"));
            Assert.DoesNotContain("Tracing.TraceLine(", body, StringComparison.Ordinal);
            // Positive control: it still says what it asks, deferred, before the drops.
            int line = body.IndexOf("Tracing.TraceLineDeferred(\"PTT: asking the radio to drop both carriers without waiting, by \"", StringComparison.Ordinal);
            Assert.True(line > 0, "the drop's own line is gone");
            Assert.True(line < body.IndexOf("TransmitKillSwitch.DropCarrier(", StringComparison.Ordinal));
            // It says what was asked; whether the carrier dropped is the radio's report.
            Assert.DoesNotContain("carrier dropped", body, StringComparison.Ordinal);
        }

        [Fact]
        public void The_kill_requests_line_is_deferred_and_nothing_before_the_drops_writes_directly()
        {
            string body = Code(MethodBody(Read("Radios", "TransmitKillSwitch.cs"), "public static void Request(Source source, string spokenOverride = null)"));
            int tune = body.IndexOf("DropCarrier(rig, Carrier.Tune);", StringComparison.Ordinal);
            Assert.True(tune > 0, "the kill no longer drops the tune carrier here; re-anchor this rule");
            string beforeTheDrops = body.Substring(0, tune);
            Assert.DoesNotContain("Tracing.TraceLine(", beforeTheDrops, StringComparison.Ordinal);
            Assert.Contains("Tracing.TraceLineDeferred(\"TransmitKillSwitch: KILL requested from \"", beforeTheDrops, StringComparison.Ordinal);
            // The watcher's cut sentence is worked out after both offs: its VOX
            // reading before the sources are disarmed (the disarm can give back
            // a VOX pause), its antenna, notice and words after (#1470, repair
            // round 3), so a slow lookup cannot hold a source that may key again.
            int vox = body.IndexOf("voxOn = readVox();", StringComparison.Ordinal);
            int disarm = body.IndexOf("DisarmSources(rig);", StringComparison.Ordinal);
            int words = body.IndexOf("spokenOverride = build(voxOn);", StringComparison.Ordinal);
            Assert.True(vox > tune, "the cut's VOX reading comes before both offs");
            Assert.True(disarm > vox, "the sources are disarmed before the cut's VOX reading");
            Assert.True(words > disarm, "the cut's words are looked up before the sources are disarmed");
        }

        [Fact]
        public void The_reflected_power_watch_writes_no_line_directly()
        {
            // It runs on the thread that polls Escape, and its cut asks both offs.
            string ks = Read("Radios", "TransmitKillSwitch.cs");
            string body = Code(MethodBody(ks, "private static void WatchReflectedPower()"));
            Assert.DoesNotContain("Tracing.TraceLine(", body, StringComparison.Ordinal);
            Assert.Equal(4, Regex.Matches(body, @"Tracing\.TraceLineDeferred\(").Count);
            // The antenna is not read before the verdict (#1470, repair round
            // 3): it takes FlexLib's slice lock and is an input to the words.
            Assert.DoesNotContain("TXAntennaName", body, StringComparison.Ordinal);
            Assert.DoesNotContain("AntennaOrEmpty(", body.Substring(0, body.IndexOf("Request(Source.ReflectedPower,", StringComparison.Ordinal)), StringComparison.Ordinal);
            // The cut's sentence reads the VOX setting and the antenna, so
            // Request works it out after the offs, never as an argument before them.
            int request = body.IndexOf("Request(Source.ReflectedPower,", StringComparison.Ordinal);
            Assert.True(request > 0, "the watch's cut no longer calls Request; re-anchor this rule");
            Assert.Contains("() => rig.CurrentVoxSettingIfOn()", body.Substring(request), StringComparison.Ordinal);
            Assert.Contains("private static void Request(Source source, Func<bool> voxBeforeTheDisarm, Func<bool?, string> sentenceAfterTheDisarm)", ks, StringComparison.Ordinal);
            // The warning is said off the thread that polls Escape: no alarm,
            // words or speech here, and its own line is deferred.
            Assert.DoesNotContain("Alarm?.Invoke()", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Say(", body, StringComparison.Ordinal);
            Assert.DoesNotContain("ReflectedWarningText(", body, StringComparison.Ordinal);
            Assert.Contains("_ = Task.Run(() => SayReflectedWarning(", body, StringComparison.Ordinal);
            string warning = Code(MethodBody(ks, "private static void SayReflectedWarning("));
            Assert.DoesNotContain("Tracing.TraceLine(", warning, StringComparison.Ordinal);
            Assert.Single(Regex.Matches(warning, @"Tracing\.TraceLineDeferred\("));
        }

        [Fact]
        public void Disarming_the_sources_writes_its_failures_deferred()
        {
            // One source's throw must not stall disarming the next.
            string body = Code(MethodBody(Read("Radios", "TransmitKillSwitch.cs"), "public static void DisarmSources(FlexBase rig)"));
            Assert.DoesNotContain("Tracing.TraceLine(", body, StringComparison.Ordinal);
            Assert.Equal(3, Regex.Matches(body, @"Tracing\.TraceLineDeferred\(").Count);
        }

        [Theory]
        [InlineData("private void EnterHardKillFromTimeout()")]
        [InlineData("private void HardKillNow(string? late = null)")]   // the kill timer's body, moved (#1271)
        [InlineData("private void EndHoldAtLimit()")]
        public void A_time_limit_asks_its_unkey_before_its_line_and_its_earcon(string signature)
        {
            string body = Code(MethodBody(Controller(), signature));
            int ask = body.IndexOf("AskTheSafetyStopsUnkeyFirst();", StringComparison.Ordinal);
            Assert.True(ask > 0, "the limit no longer asks its unkey first");
            Assert.True(ask < body.IndexOf("Tracing.TraceLine(", StringComparison.Ordinal), "its line comes before its unkey");
            Assert.True(ask < body.IndexOf("EarconPlayer.HardKillTone()", StringComparison.Ordinal), "its earcon comes before its unkey");
            Assert.True(ask < body.IndexOf("GoIdle(", StringComparison.Ordinal));
        }

        [Fact]
        public void The_late_hard_kill_check_writes_no_line_before_the_kill_asks_its_unkey()
        {
            // #1271, repair round 1: after a sleep the fifteen-minute kill is run
            // by an overdue check; its reason travels into the kill's own line,
            // which the kill writes after asking the unkey.
            string body = Code(MethodBody(Controller(), "private bool CutIfHardKillOverdue(string seenBy)"));
            Assert.Contains("HardKillNow(", body, StringComparison.Ordinal);   // positive control: it is the kill's route
            Assert.DoesNotContain("Tracing.TraceLine", body, StringComparison.Ordinal);
            string timer = Code(MethodBody(Controller(), "private void StartHardKillTimer()"));
            Assert.Contains("HardKillNow()", timer, StringComparison.Ordinal);
            Assert.DoesNotContain("Tracing.TraceLine", timer, StringComparison.Ordinal);
        }

        [Fact]
        public void The_resume_check_writes_no_line_directly_before_the_limits_are_cut()
        {
            // #1271, repair round 3: waking from sleep is a new way into the
            // same cuts, so a stalled trace listener must not hold them here.
            string body = Code(MethodBody(Controller(), "internal void OnSystemResumed()"));
            Assert.DoesNotContain("Tracing.TraceLine(", body, StringComparison.Ordinal);
            Assert.Contains("Tracing.TraceLineDeferred(\"PTT: the computer resumed from sleep while \"", body, StringComparison.Ordinal);
            Assert.Contains("CutIfHardKillOverdue(", body, StringComparison.Ordinal);   // positive control: it is the way into the cuts
        }

        [Fact]
        public void The_controllers_reflected_power_cut_asks_its_unkey_before_its_line_and_its_earcon()
        {
            // The cut's half of CheckReflectedPower (#1470, repair round 5).
            string body = Code(MethodBody(Controller(), "private bool CutOnReflectedPower(FlexBase rig, out TransmitPowerReading reading, out bool tuning)"));
            int cut = body.IndexOf("if (cut != TransmitSafety.ReflectedCut.None)", StringComparison.Ordinal);
            Assert.True(cut > 0, "re-anchor this rule");
            // Nothing before the cut is judged writes directly.
            Assert.DoesNotContain("Tracing.TraceLine(", body.Substring(0, cut), StringComparison.Ordinal);
            string inTheCut = body.Substring(cut);
            int ask = inTheCut.IndexOf("AskTheSafetyStopsUnkeyFirst();", StringComparison.Ordinal);
            Assert.True(ask > 0, "the cut no longer asks its unkey first");
            Assert.True(ask < inTheCut.IndexOf("Tracing.TraceLine(", StringComparison.Ordinal));
            Assert.True(ask < inTheCut.IndexOf("EarconPlayer.WarningAlarmTone()", StringComparison.Ordinal));
            Assert.True(ask < inTheCut.IndexOf("CurrentVoxSettingIfOn()", StringComparison.Ordinal));
            // Positive control: the unkey asked first is GoIdle's own safety stop.
            Assert.Contains("private void AskTheSafetyStopsUnkeyFirst() => SetTx(false, safetyStop: true);", Controller(), StringComparison.Ordinal);
        }

        [Fact]
        public void The_watch_on_our_key_writes_no_line_directly()
        {
            // #1470, repair round 3: the health tick steps this watch before it
            // judges the reflected-power cut, and its own timer runs on the same
            // UI thread. Its behaviour is JJFlexWpf.Tests'
            // ControllerDropBlockedTraceTests.
            string ctl = Controller();
            foreach (string member in new[]
                     {
                         "internal void StepRadioRefusalWatch()", "private void SayOwedKeyingLine()",
                         "private bool StepLateKeyingLine()", "private void SayNotReportedTransmitting(TuneReading last)",
                     })
            {
                string body = Code(MethodBody(ctl, member));
                Assert.DoesNotContain("Tracing.TraceLine(", body, StringComparison.Ordinal);
                Assert.Contains("Tracing.TraceLineDeferred(", body, StringComparison.Ordinal);   // positive control: it still traces
            }
            // The cut's warning and still-changing lines, on the same tick (the
            // warning's half, after the watch since repair round 5).
            string check = Code(MethodBody(ctl, "private void WarnOnReflectedPower(FlexBase rig, TransmitPowerReading reading, bool tuning)"));
            Assert.Contains("Tracing.TraceLineDeferred(\n                        $\"PTT: reflected power is high but still CHANGING".Replace("\n", NewlineOf(ctl)), check, StringComparison.Ordinal);
            Assert.Contains("Tracing.TraceLineDeferred(\n                $\"PTT: Health warning".Replace("\n", NewlineOf(ctl)), check, StringComparison.Ordinal);
        }

        [Fact]
        public void A_safety_stops_goidle_does_not_ask_its_unkey_a_second_time()
        {
            // #1470, repair round 3: the stop asked it first; GoIdle records RF
            // commanded off and asks nothing more.
            string ctl = Controller();
            string goIdle = Code(MethodBody(ctl, "private void GoIdle(string speechMessage"));
            int skip = goIdle.IndexOf("if (safetyStop && _safetyUnkeyAsked)", StringComparison.Ordinal);
            Assert.True(skip > 0, "GoIdle no longer knows a safety stop's unkey was asked; re-anchor this rule");
            Assert.True(skip < goIdle.IndexOf("else SetTx(false, safetyStop);", StringComparison.Ordinal));
            string setTx = Code(MethodBody(ctl, "private void SetTx(bool on, bool safetyStop)"));
            Assert.Contains("_safetyUnkeyAsked = true;", setTx, StringComparison.Ordinal);
            Assert.Contains("if (on) _safetyUnkeyAsked = false;", setTx, StringComparison.Ordinal);
        }

        private static string NewlineOf(string text) => text.Contains("\r\n") ? "\r\n" : "\n";

        [Fact]
        public void The_watchdogs_sentences_are_looked_up_after_the_kill()
        {
            // A lookup in a lexicon not yet loaded reads files and can trace.
            string body = Code(MethodBody(Keys(), "private static void WatchTick(object? _)"));
            Assert.Equal(2, Regex.Matches(body, @"Lexicon\.Get\(").Count);
            Assert.Equal(2, Regex.Matches(body, @"\(\)\s*=>\s*Lexicon\.Get\(").Count);
            string kill = Code(MethodBody(Controller(), "public void KillTransmitNow(string source, string? spokenOutcome, string? subject)"));
            int tune = kill.IndexOf("TransmitKillSwitch.DropCarrier(rig, TransmitKillSwitch.Carrier.Tune);", StringComparison.Ordinal);
            Assert.True(tune > 0 && kill.IndexOf("_outcomeAfterTheOffs", StringComparison.Ordinal) > tune,
                "the kill looks up its sentence before both offs are asked");
        }

        [Fact]
        public void The_playback_stop_writes_nothing_directly_before_its_first_wait()
        {
            // The emergency drop calls it before it asks the radio to unkey.
            string body = Code(MethodBody(Read("Radios", "FlexBase.SliceRecorder.cs"),
                "private async Task StopPlayingForTransmitAsync(SliceRecorderState state, long generation, PlaybackIntent only = null)"));
            int stop = body.IndexOf("StopAndReportAsync(state, \"play\")", StringComparison.Ordinal);
            Assert.True(stop > 0, "re-anchor this rule");
            Assert.DoesNotContain("Tracing.TraceLine(", body.Substring(0, stop), StringComparison.Ordinal);
            Assert.Contains("Tracing.TraceLineDeferred($\"Slice recorder: playback intent ended, stopping slice ", body, StringComparison.Ordinal);
        }

        [Fact]
        public void The_full_kill_traces_nothing_directly_before_both_carriers_are_dropped()
        {
            string body = Code(MethodBody(Controller(), "public void KillTransmitNow(string source, string? spokenOutcome, string? subject)"));
            int lastDrop = body.LastIndexOf("TransmitKillSwitch.DropCarrier(", StringComparison.Ordinal);
            Assert.True(lastDrop > 0, "the kill no longer drops a carrier here; re-anchor this rule");
            Assert.Equal(2, Regex.Matches(body, @"TransmitKillSwitch\.DropCarrier\(").Count);
            string beforeTheDrops = body.Substring(0, lastDrop);
            Assert.DoesNotContain("Tracing.TraceLine(", beforeTheDrops, StringComparison.Ordinal);
            Assert.Contains("Tracing.TraceLineDeferred(\"PTT: HARD KILL requested by \"", beforeTheDrops, StringComparison.Ordinal);
        }

        [Fact]
        public void The_kill_switchs_drop_traces_its_failure_deferred()
        {
            string body = Code(MethodBody(Read("Radios", "TransmitKillSwitch.cs"), "public static void DropCarrier(FlexBase rig, Carrier carrier)"));
            Assert.DoesNotContain("Tracing.TraceLine(", body, StringComparison.Ordinal);
            Assert.Contains("Tracing.TraceLineDeferred(\"TransmitKillSwitch: COULD NOT UNKEY the \"", body, StringComparison.Ordinal);
            Assert.Contains("rig.DropCarrierUnconditionally(", body, StringComparison.Ordinal);
        }

        [Fact]
        public void The_watchdog_poll_writes_no_line_directly()
        {
            // Two of its verdicts drop the carrier from this thread; the
            // layer's expiry line comes before them in the same tick.
            string body = Code(MethodBody(Keys(), "private static void WatchTick(object? _)"));
            Assert.DoesNotContain("Tracing.TraceLine(", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Trace.WriteLine(", body, StringComparison.Ordinal);
            // Positive control: the verdicts that drop the carrier still trace,
            // and still reach the kill.
            foreach (string line in new[] { "a push to talk release was posted ", "push to talk has been held for ",
                                            "the JJ key layer waited ", "watch tick failed: " })
                Assert.Contains(line, body, StringComparison.Ordinal);
            Assert.Equal(5, Regex.Matches(body, @"Tracing\.TraceLineDeferred\(").Count);
            Assert.Equal(2, Regex.Matches(body, @"KillTransmitNow\(").Count);
        }

        [Fact]
        public void The_hook_threads_install_writes_no_line_directly()
        {
            string body = Code(MethodBody(Keys(), "private static void InstallOnHookThread()"));
            Assert.DoesNotContain("Tracing.TraceLine(", body, StringComparison.Ordinal);
            Assert.Equal(3, Regex.Matches(body, @"Tracing\.TraceLineDeferred\(").Count);
            Assert.Contains("SetWindowsHookEx(", body, StringComparison.Ordinal);
        }

        // ── machinery ───────────────────────────────────────────────────

        private static string Read(params string[] parts)
        {
            string path = Path.Combine(IntegrationPassTree.Root, Path.Combine(parts));
            Assert.True(File.Exists(path), path + " has moved; this rule is scanning nothing.");
            return File.ReadAllText(path);
        }

        /// <summary>The text with every line comment removed, so a pin cannot
        /// be satisfied, or broken, by a comment.</summary>
        private static string Code(string text) => Regex.Replace(text, @"//[^\n]*", "");

        private static string MethodBody(string src, string signature)
        {
            int at = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "Could not find '" + signature + "'. Re-anchor this rule rather than letting it pass on nothing.");
            int open = src.IndexOf('{', at + signature.Length);
            int depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}' && --depth == 0)
                    return src.Substring(at, i - at + 1);
            }
            Assert.Fail("Unbalanced braces after '" + signature + "'.");
            return string.Empty;
        }
    }

    /// <summary>
    /// The kill switch's drop, in behaviour: with the trace listener blocked
    /// for the dropping thread and the key's drop throwing, the tune carrier's
    /// off is still asked at once.
    /// </summary>
    /// <remarks>
    /// The rig is an unconnected <see cref="FlexBase"/> whose command queue is
    /// marked running and never drained, so the tune off is counted where it
    /// would go out and nothing reaches a radio. The key's drop is made to
    /// throw by taking away the slice recorder table its first step locks.
    /// </remarks>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class CarrierDropBlockedTraceTests : IDisposable
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        private readonly RadioConfigStaticsScope _scope = new(nameof(CarrierDropBlockedTraceTests));
        private readonly bool _onWas = Tracing.On;
        private readonly TraceLevel _levelWas = Tracing.TheSwitch.Level;
        private readonly FlexBase _rig = new(new FlexBase.OpenParms { ProgramName = "JJFlexTests" }) { SuppressSpeech = true };
        // The list the key drop's first step reads (#1470, repair round 3: no
        // longer the dictionary, which another thread can hold across a wait).
        private readonly FieldInfo _recorders = typeof(FlexBase).GetField("_sliceRecorderList", Private)!;
        private readonly object _recordersWere;

        public CarrierDropBlockedTraceTests()
        {
            Tracing.On = true;
            Tracing.TheSwitch.Level = TraceLevel.Verbose;
            Assert.NotNull(_recorders);
            _recordersWere = _recorders.GetValue(_rig)!;
            _rig.q.MainLoop = true;   // admitted and counted, never run
        }

        public void Dispose()
        {
            _recorders.SetValue(_rig, _recordersWere);
            _rig.q.MainLoop = false;
            Tracing.On = _onWas;
            Tracing.TheSwitch.Level = _levelWas;
            TransmitKillSwitch.ResetForTests();
            _rig.Dispose();
            _scope.Dispose();
        }

        [Fact]
        public void A_key_drop_that_throws_does_not_hold_the_tune_drop_behind_the_trace_listener()
        {
            using var listener = new BlockingTraceListener();
            Trace.Listeners.Add(listener);
            try
            {
                // Positive control: the listener really blocks a direct line
                // from the thread it is watching.
                var control = new Thread(() => Tracing.TraceLine("CarrierDropBlockedTraceTests: control", TraceLevel.Info)) { IsBackground = true };
                listener.Watch(control);
                control.Start();
                Assert.True(listener.WaitEntered(TimeSpan.FromSeconds(10)), "positive control: the listener saw the direct line");
                Assert.False(control.Join(200), "positive control: the direct line is held by the listener");
                listener.Release();
                Assert.True(control.Join(TimeSpan.FromSeconds(10)));
                listener.Reset();

                // The key's drop throws: its first step reads the slice recorder list.
                _recorders.SetValue(_rig, null);
                long releasesBefore = _rig.KeyReleasesAsked;
                int queuedBefore = _rig.q.Count;

                var dropper = new Thread(() =>
                {
                    TransmitKillSwitch.DropCarrier(_rig, TransmitKillSwitch.Carrier.Mox);
                    TransmitKillSwitch.DropCarrier(_rig, TransmitKillSwitch.Carrier.Tune);
                }) { IsBackground = true };
                listener.Watch(dropper);
                dropper.Start();
                bool returned = dropper.Join(TimeSpan.FromSeconds(2));
                int queuedWhileBlocked = _rig.q.Count;
                listener.Release();
                Assert.True(dropper.Join(TimeSpan.FromSeconds(10)));
                _recorders.SetValue(_rig, _recordersWere);

                Assert.True(returned, "the drops waited on the trace listener: the key drop's failure line is written on the dropping thread");
                Assert.False(listener.Entered, "the dropping thread reached the trace listener");
                // The key's drop really threw before its off was asked...
                Assert.Equal(releasesBefore, _rig.KeyReleasesAsked);
                // ...and the tune's off was asked while the listener was blocked.
                Assert.Equal(queuedBefore + 1, queuedWhileBlocked);
            }
            finally
            {
                listener.Release();
                Trace.Listeners.Remove(listener);
            }
        }

        [Fact]
        public void Positive_control_an_unbroken_key_drop_asks_its_off()
        {
            long releasesBefore = _rig.KeyReleasesAsked;
            int queuedBefore = _rig.q.Count;
            TransmitKillSwitch.DropCarrier(_rig, TransmitKillSwitch.Carrier.Mox);
            TransmitKillSwitch.DropCarrier(_rig, TransmitKillSwitch.Carrier.Tune);
            Assert.Equal(releasesBefore + 1, _rig.KeyReleasesAsked);
            Assert.Equal(queuedBefore + 2, _rig.q.Count);
        }
    }

    /// <summary>
    /// The transmit kill switch's own safety stops, in behaviour: its kill
    /// (Escape during an armed check, the host's stop) and its reflected-power
    /// watch's cut each ask both carrier-offs while the trace listener is
    /// blocked for the thread doing the stop. Both used to write a line
    /// directly first: the kill after latching itself, so a second request
    /// returned at the latch and could not rescue it; the watch on the very
    /// thread that polls Escape.
    /// </summary>
    /// <remarks>
    /// The rig is an unconnected <see cref="FlexBase"/> whose command queue is
    /// marked running and never drained, so the offs are counted where they
    /// would go out and nothing reaches a radio. The watch is the switch's own
    /// watcher thread, armed with Escape left to the window (so it never reads
    /// the keyboard), fed a reading through the fields the meter callbacks
    /// write. Speech render is off and the backend is asserted silent.
    /// </remarks>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class KillSwitchBlockedTraceTests : IDisposable
    {
        private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;
        private const string WatcherThread = "TransmitKillSwitch";

        private readonly RadioConfigStaticsScope _scope;
        private readonly bool _onWas = Tracing.On;
        private readonly TraceLevel _levelWas = Tracing.TheSwitch.Level;
        private readonly FlexBase _rig;

        public KillSwitchBlockedTraceTests()
        {
            OutputChannelRecorder.Configure(render: false, record: false);
            AssertTheDeskIsSafe();
            // Taken only once the desk is safe: a constructor that throws is
            // never disposed, and would keep the scope from every later class.
            _scope = new RadioConfigStaticsScope(nameof(KillSwitchBlockedTraceTests));
            _rig = NewRig();
            TransmitKillSwitch.ResetForTests();
            Tracing.On = true;
            Tracing.TheSwitch.Level = TraceLevel.Verbose;
            _rig.q.MainLoop = true;   // admitted and counted, never run
        }

        public void Dispose()
        {
            TransmitKillSwitch.ResetForTests();
            _rig.q.MainLoop = false;
            Tracing.On = _onWas;
            Tracing.TheSwitch.Level = _levelWas;
            _rig.Dispose();
            _scope.Dispose();
        }

        [Fact]
        public void A_kill_request_asks_both_offs_while_the_trace_listener_is_blocked()
        {
            using var arm = TransmitKillSwitch.Arm(_rig, "a test transmit", escapeStops: false);
            Assert.True(TransmitKillSwitch.Armed);   // positive control: there is something to kill

            Thread? caller = null;
            using var listener = new ThreadBlockingTraceListener(() => caller != null && Environment.CurrentManagedThreadId == caller.ManagedThreadId);
            Trace.Listeners.Add(listener);
            try
            {
                PositiveControl(listener, t => caller = t);

                long releasesBefore = _rig.KeyReleasesAsked;
                int queuedBefore = _rig.q.Count;
                caller = new Thread(() => TransmitKillSwitch.Request(TransmitKillSwitch.Source.HostRequest)) { IsBackground = true };
                caller.Start();
                WaitForBothOffs(releasesBefore, queuedBefore, () => caller!.IsAlive);
                long released = _rig.KeyReleasesAsked - releasesBefore;
                int queued = _rig.q.Count - queuedBefore;
                listener.Release();
                Assert.True(caller.Join(TimeSpan.FromSeconds(10)), "the kill never finished after the listener let go");

                Assert.True(TransmitKillSwitch.KillRequested);
                Assert.Equal(1, released);   // the key's off
                Assert.Equal(2, queued);     // the key's off and the tune's off
            }
            finally
            {
                listener.Release();
                Trace.Listeners.Remove(listener);
            }
        }

        [Fact]
        public void The_reflected_power_watchs_cut_asks_both_offs_while_the_trace_listener_is_blocked()
        {
            ReflectedCutNotice? notice = null;
            TransmitKillSwitch.CutOnReflectedAlarm = () => true;
            TransmitKillSwitch.ReflectedCutHappened = n => notice = n;

            using var listener = new ThreadBlockingTraceListener(() => Thread.CurrentThread.Name == WatcherThread);
            Trace.Listeners.Add(listener);
            try
            {
                PositiveControl(listener, t => t.Name = WatcherThread);

                using var arm = TransmitKillSwitch.Arm(_rig, "a test transmit", escapeStops: false);
                // The check's carrier is up, as RaiseCarrier records it.
                lock (typeof(TransmitKillSwitch).GetField("Gate", PrivateStatic)!.GetValue(null)!)
                    typeof(TransmitKillSwitch).GetField("_carrierRaised", PrivateStatic)!.SetValue(null, true);

                long releasesBefore = _rig.KeyReleasesAsked;
                int queuedBefore = _rig.q.Count;
                // 100 W out, 20 W back: the watts rung, on two coherent samples.
                var until = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < until
                       && !(_rig.KeyReleasesAsked - releasesBefore >= 1 && _rig.q.Count - queuedBefore >= 2))
                {
                    FeedPower(_rig, forwardDbm: 50f, reflectedDbm: 43f);
                    Thread.Sleep(20);
                }
                long released = _rig.KeyReleasesAsked - releasesBefore;
                int queued = _rig.q.Count - queuedBefore;
                bool killed = TransmitKillSwitch.KillRequested;
                listener.Release();

                Assert.True(killed, "the watch never cut: re-check the reading this test feeds");
                Assert.Equal(1, released);
                Assert.Equal(2, queued);
                // And the hold was told, after the offs, once the listener let go.
                var wait = DateTime.UtcNow.AddSeconds(10);
                while (notice == null && DateTime.UtcNow < wait) Thread.Sleep(10);
                Assert.True(notice.HasValue, "the cut's hold was never told");
            }
            finally
            {
                listener.Release();
                Trace.Listeners.Remove(listener);
            }
        }

        /// <summary>
        /// #1470, repair round 3: the watch read the transmit antenna before it
        /// judged every sample, and that read takes FlexLib's slice lock, which
        /// another thread (a slice report, a slice removal's callbacks) can
        /// hold across a trace line. With that lock held on another thread, the
        /// watch still cuts and both offs are asked; the antenna is read after
        /// them, for the notice and the words.
        /// </summary>
        [Fact]
        public void The_reflected_power_watchs_cut_asks_both_offs_while_another_thread_holds_flexlibs_slice_lock()
        {
            using var c = new ListenbackRoundTwoTests.RadioCase();
            ReflectedCutNotice? notice = null;
            TransmitKillSwitch.CutOnReflectedAlarm = () => true;
            TransmitKillSwitch.ReflectedCutHappened = n => notice = n;
            object slices = typeof(Flex.Smoothlake.FlexLib.Radio).GetField("_slices", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(c.F.Vendor.Radio)!;

            using var holding = new ManualResetEventSlim(false);
            using var letGo = new ManualResetEventSlim(false);
            var holder = new Thread(() =>
            {
                lock (slices) { holding.Set(); letGo.Wait(TimeSpan.FromSeconds(15)); }
            }) { IsBackground = true };
            Thread? probe = null;
            try
            {
                holder.Start();
                Assert.True(holding.Wait(TimeSpan.FromSeconds(10)));
                // Positive control: the antenna read the watch used to make
                // first really waits on the lock the holder has.
                probe = new Thread(() => _ = c.F.Rig.TXAntennaName) { IsBackground = true };
                probe.Start();
                Assert.False(probe.Join(200), "positive control: reading the transmit antenna waits on FlexLib's slice lock");

                using var arm = TransmitKillSwitch.Arm(c.F.Rig, "a test transmit", escapeStops: false);
                lock (typeof(TransmitKillSwitch).GetField("Gate", PrivateStatic)!.GetValue(null)!)
                    typeof(TransmitKillSwitch).GetField("_carrierRaised", PrivateStatic)!.SetValue(null, true);

                long releasesBefore = c.F.Rig.KeyReleasesAsked;
                int queuedBefore = c.F.Rig.q.Count;
                // 100 W out, 20 W back: the watts rung, on two coherent samples.
                var until = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < until
                       && !(c.F.Rig.KeyReleasesAsked - releasesBefore >= 1 && c.F.Rig.q.Count - queuedBefore >= 2))
                {
                    FeedPower(c.F.Rig, forwardDbm: 50f, reflectedDbm: 43f);
                    Thread.Sleep(20);
                }
                long released = c.F.Rig.KeyReleasesAsked - releasesBefore;
                int queued = c.F.Rig.q.Count - queuedBefore;
                bool killed = TransmitKillSwitch.KillRequested;
                bool stillHeld = holder.IsAlive && probe.IsAlive;
                letGo.Set();

                Assert.True(stillHeld, "the slice lock was let go before the cut was measured, so this proves nothing");
                Assert.True(killed, "the watch never cut while another thread held the slice lock");
                Assert.Equal(1, released);
                Assert.Equal(2, queued);
                // The notice, with the antenna read after the offs, reaches the hold once the lock is free.
                var wait = DateTime.UtcNow.AddSeconds(10);
                while (notice == null && DateTime.UtcNow < wait) Thread.Sleep(10);
                Assert.True(notice.HasValue, "the cut's hold was never told");
                Assert.Equal("ANT1", notice!.Value.Antenna);
            }
            finally
            {
                letGo.Set();
                holder.Join(TimeSpan.FromSeconds(10));
                probe?.Join(TimeSpan.FromSeconds(10));
            }
        }

        /// <summary>
        /// #1470, repair round 3: the watch's warning played its alarm, looked
        /// up its words and spoke on the thread that polls Escape and takes the
        /// next sample. With the warning's alarm held, the next sample still
        /// cuts on the share rung (which needs that warning) and both offs are
        /// asked.
        /// </summary>
        [Fact]
        public void A_held_reflected_power_warning_does_not_hold_the_next_samples_cut()
        {
            TransmitKillSwitch.CutOnReflectedAlarm = () => true;
            using var letGo = new ManualResetEventSlim(false);
            using var alarmed = new ManualResetEventSlim(false);
            string? firstAlarmThread = null;
            TransmitKillSwitch.Alarm = () =>
            {
                if (firstAlarmThread == null) { firstAlarmThread = Thread.CurrentThread.Name ?? "(unnamed)"; alarmed.Set(); }
                letGo.Wait(TimeSpan.FromSeconds(15));
            };
            try
            {
                using var arm = TransmitKillSwitch.Arm(_rig, "a test transmit", escapeStops: false);
                lock (typeof(TransmitKillSwitch).GetField("Gate", PrivateStatic)!.GetValue(null)!)
                    typeof(TransmitKillSwitch).GetField("_carrierRaised", PrivateStatic)!.SetValue(null, true);

                long releasesBefore = _rig.KeyReleasesAsked;
                int queuedBefore = _rig.q.Count;
                // 20 W out and 8 W back, steady: a 40 percent share, above the
                // warning's (SWR 4, 36 percent) and below the watts rung's ten
                // watts. Sustained and settled it warns; the next such sample,
                // with the warning latched, cuts on the share rung.
                bool alarmHeldAtCut = false;
                var until = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < until
                       && !(_rig.KeyReleasesAsked - releasesBefore >= 1 && _rig.q.Count - queuedBefore >= 2))
                {
                    FeedPower(_rig, forwardDbm: 43.01f, reflectedDbm: 39.03f);
                    Thread.Sleep(20);
                }
                long released = _rig.KeyReleasesAsked - releasesBefore;
                int queued = _rig.q.Count - queuedBefore;
                bool killed = TransmitKillSwitch.KillRequested;
                alarmHeldAtCut = alarmed.IsSet && !letGo.IsSet;
                letGo.Set();

                Assert.True(alarmed.IsSet, "positive control: the warning was given and its alarm reached");
                Assert.NotEqual(WatcherThread, firstAlarmThread);   // the warning's alarm is held off the watcher's thread
                Assert.True(alarmHeldAtCut, "the warning's alarm was let go before the cut was measured, so this proves nothing");
                Assert.True(killed, "the next sample never cut while the warning was held");
                Assert.Equal(1, released);
                Assert.Equal(2, queued);
            }
            finally
            {
                letGo.Set();
                TransmitKillSwitch.Alarm = null;
            }
        }

        // ── machinery ───────────────────────────────────────────────────

        internal static FlexBase NewRig() =>
            new(new FlexBase.OpenParms { ProgramName = "JJFlexTests" }) { SuppressSpeech = true };

        internal static void AssertTheDeskIsSafe()
        {
            Assert.False(OutputChannelRecorder.RenderEnabled, "Refusing: render is on, so speech could reach the screen reader");
            string backend = ScreenReaderOutput.BackendName;
            Assert.True(backend == "diverted" || backend == "none",
                "Refusing: the live speech backend is '" + backend + "', which could reach the screen reader");
        }

        /// <summary>The listener really holds a direct line from a thread it blocks.</summary>
        private static void PositiveControl(ThreadBlockingTraceListener listener, Action<Thread> make)
        {
            var control = new Thread(() => Tracing.TraceLine("KillSwitchBlockedTraceTests: control", TraceLevel.Info)) { IsBackground = true };
            make(control);
            control.Start();
            Assert.True(listener.WaitEntered(TimeSpan.FromSeconds(10)), "positive control: the listener saw the direct line");
            Assert.False(control.Join(200), "positive control: the direct line is held by the listener");
            listener.Release();
            Assert.True(control.Join(TimeSpan.FromSeconds(10)));
            listener.Reset();
        }

        private void WaitForBothOffs(long releasesBefore, int queuedBefore, Func<bool> stillRunning)
        {
            var until = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < until
                   && !(_rig.KeyReleasesAsked - releasesBefore >= 1 && _rig.q.Count - queuedBefore >= 2)
                   && stillRunning())
                Thread.Sleep(2);
        }

        internal static void FeedPower(FlexBase rig, float forwardDbm, float reflectedDbm)
        {
            const BindingFlags Field = BindingFlags.NonPublic | BindingFlags.Instance;
            var t = typeof(FlexBase);
            object gate = t.GetField("_powerPairLock", Field)!.GetValue(rig)!;
            lock (gate)
            {
                long now = Stopwatch.GetTimestamp();
                t.GetField("_PowerDBM", Field)!.SetValue(rig, forwardDbm);
                t.GetField("_ReflectedPower", Field)!.SetValue(rig, reflectedDbm);
                t.GetField("_forwardStamp", Field)!.SetValue(rig, now);
                t.GetField("_reflectedStamp", Field)!.SetValue(rig, now);
            }
        }

        /// <summary>A trace listener that blocks only the threads its rule picks.</summary>
        private sealed class ThreadBlockingTraceListener : TraceListener
        {
            private readonly Func<bool> _blocks;
            private readonly ManualResetEventSlim _release = new(false);
            private readonly ManualResetEventSlim _entered = new(false);

            internal ThreadBlockingTraceListener(Func<bool> blocks) => _blocks = blocks;
            internal bool WaitEntered(TimeSpan within) => _entered.Wait(within);
            internal void Release() => _release.Set();
            internal void Reset()
            {
                _entered.Reset();
                _release.Reset();
            }

            public override void Write(string? message) => Block();
            public override void WriteLine(string? message) => Block();

            private void Block()
            {
                if (!_blocks()) return;
                _entered.Set();
                _release.Wait(TimeSpan.FromSeconds(15));
            }

            protected override void Dispose(bool disposing)
            {
                _release.Set();
                base.Dispose(disposing);
            }
        }
    }

    /// <summary>
    /// The kill switch's reflected-power warning is said only for the
    /// transmission it was judged on (#1470, repair round 5): not after its
    /// check ended, nor after a kill that latched while it waited; and, the
    /// control, still said while its check runs.
    /// </summary>
    /// <remarks>
    /// <para><b>Why these listen to the transcript, not the speech
    /// history</b> (repair round 6). They were written in
    /// <see cref="KillSwitchBlockedTraceTests"/> against
    /// <see cref="ScreenReaderOutput.RecentMessages"/>, passed alone, and
    /// failed in every whole-project run that reached them with the
    /// marker's own check finding the history empty. Nothing ran beside them
    /// (this assembly runs one test at a time, <c>TestParallelism.cs</c>).
    /// The history keeps only what a backend took, and the backend is bound
    /// once per process, by the first test that speaks:
    /// <see cref="OutputChannelRecorder.RenderEnabled"/> starts true, so if
    /// that test had not turned render off, the factory found no prism.dll
    /// beside the tests and bound the backend that takes nothing ("none",
    /// which the desk check rightly allows). From then on nothing reached the
    /// history in that process. The transcript records every utterance the
    /// speech layer hands toward the reader, whichever backend is bound,
    /// which is how the other speech tests listen
    /// (<c>ReflectedCutHoldTests</c>, <c>SixtyMeterModeDeliveryTests</c>).
    /// Each test runs with the backend the process bound and again with none
    /// bound, so the whole run's condition is tested here, every time.</para>
    /// <para>Same rig, watcher and feed as
    /// <see cref="KillSwitchBlockedTraceTests"/>; render off and the backend
    /// asserted silent.</para>
    /// </remarks>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class KillSwitchWarningSpeechTests : IDisposable
    {
        private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;
        private const string WatcherThread = "TransmitKillSwitch";

        private readonly RadioConfigStaticsScope _scope;
        private readonly bool _onWas = Tracing.On;
        private readonly TraceLevel _levelWas = Tracing.TheSwitch.Level;
        private readonly FlexBase _rig;
        private readonly string _path;

        public KillSwitchWarningSpeechTests()
        {
            string dir = Path.Combine(Path.GetTempPath(), "jjflex-kill-switch-warning-tests");
            Directory.CreateDirectory(dir);
            _path = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".jsonl");
            OutputChannelRecorder.Configure(render: false, record: true, explicitPath: _path);
            ScreenReaderOutput.ResetTransientSpeechStateForTest();
            KillSwitchBlockedTraceTests.AssertTheDeskIsSafe();
            // After the desk check, as in KillSwitchBlockedTraceTests.
            _scope = new RadioConfigStaticsScope(nameof(KillSwitchWarningSpeechTests));
            _rig = KillSwitchBlockedTraceTests.NewRig();
            TransmitKillSwitch.ResetForTests();
            Tracing.On = true;
            Tracing.TheSwitch.Level = TraceLevel.Verbose;
            _rig.q.MainLoop = true;   // admitted and counted, never run
        }

        public void Dispose()
        {
            TransmitKillSwitch.ResetForTests();
            _rig.q.MainLoop = false;
            Tracing.On = _onWas;
            Tracing.TheSwitch.Level = _levelWas;
            _rig.Dispose();
            ScreenReaderOutput.ResetTransientSpeechStateForTest();
            OutputChannelRecorder.Configure(render: false, record: false);
            try { File.Delete(_path); } catch { }
            _scope.Dispose();
        }

        /// <summary>
        /// The instrument, under the condition that broke the history: with no
        /// backend bound the history takes nothing (the positive control that
        /// the condition is real), and the transcript still hears the marker.
        /// </summary>
        [Fact]
        public void With_no_speech_backend_bound_the_transcript_still_hears_what_is_said()
        {
            using (NoSpeechBackend.Bind())
            {
                Assert.Equal("none", ScreenReaderOutput.BackendName);
                string probe = "history probe " + Guid.NewGuid().ToString("N");
                ScreenReaderOutput.Speak(probe, VerbosityLevel.Critical, true);
                Assert.DoesNotContain(probe, ScreenReaderOutput.RecentMessages);
                Assert.Equal(probe, Said().LastOrDefault());
                Mark();
            }
        }

        /// <summary>
        /// The second recheck's probe: the cutoff off, 20 W out and 8 W back,
        /// the warning's alarm held, and the check's arm ended while it is
        /// held. The warning checked only the kill count, and an ordinary end
        /// of the arm counts no kill, so it was said after the check had ended.
        /// Now it is not.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_warning_whose_arm_ended_while_it_waited_is_not_said(bool withNoSpeechBackend)
        {
            using var unbound = withNoSpeechBackend ? NoSpeechBackend.Bind() : null;
            TransmitKillSwitch.CutOnReflectedAlarm = () => false;
            using var letGo = new ManualResetEventSlim(false);
            using var alarmed = new ManualResetEventSlim(false);
            using var alarmReturned = new ManualResetEventSlim(false);
            TransmitKillSwitch.Alarm = () =>
            {
                if (alarmed.IsSet) return;
                alarmed.Set();
                letGo.Wait(TimeSpan.FromSeconds(15));
                alarmReturned.Set();
            };
            try
            {
                string marker = Mark();
                var arm = TransmitKillSwitch.Arm(_rig, "a test transmit", escapeStops: false);
                RaiseCarrierForTheWatch();
                long killsBefore = TransmitKillSwitch.KillCount;
                FeedUntil(() => alarmed.IsSet, forwardDbm: 43.01f, reflectedDbm: 39.03f);
                Assert.True(alarmed.IsSet, "positive control: the warning was given and its alarm reached");
                arm.Dispose();                                          // the check ends, as a check does
                Assert.False(TransmitKillSwitch.Armed);
                Assert.Equal(killsBefore, TransmitKillSwitch.KillCount);   // no kill: an ordinary end
                letGo.Set();
                Assert.True(alarmReturned.Wait(TimeSpan.FromSeconds(10)));
                Thread.Sleep(SettleMs);
                Assert.DoesNotContain(SaidSince(marker), IsTheWarning);
            }
            finally
            {
                letGo.Set();
                TransmitKillSwitch.Alarm = null;
            }
        }

        /// <summary>
        /// A kill that latched just after the warning latched, where the
        /// warning used to read the kill count: it took that kill for its own
        /// starting count and could be said after the kill's words. Now its
        /// capture is taken in the step that latched it, and it is not said;
        /// nor is its alarm played.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_kill_latched_between_the_warnings_latch_and_its_old_capture_is_not_followed_by_the_warning(bool withNoSpeechBackend)
        {
            using var unbound = withNoSpeechBackend ? NoSpeechBackend.Bind() : null;
            TransmitKillSwitch.CutOnReflectedAlarm = () => false;
            int alarmsOffTheWatcher = 0;
            TransmitKillSwitch.Alarm = () => { if (Thread.CurrentThread.Name != WatcherThread) Interlocked.Increment(ref alarmsOffTheWatcher); };
            int hooked = 0;
            TransmitKillSwitch.WarningLatchedForTests = () =>
            {
                if (Interlocked.Exchange(ref hooked, 1) == 0)
                    TransmitKillSwitch.Request(TransmitKillSwitch.Source.HostRequest);
            };
            try
            {
                string marker = Mark();
                using var arm = TransmitKillSwitch.Arm(_rig, "a test transmit", escapeStops: false);
                RaiseCarrierForTheWatch();
                long killsBefore = TransmitKillSwitch.KillCount;
                FeedUntil(() => Volatile.Read(ref hooked) == 1 && TransmitKillSwitch.KillCount > killsBefore,
                          forwardDbm: 43.01f, reflectedDbm: 39.03f);
                Assert.Equal(1, Volatile.Read(ref hooked));                          // positive control: the warning latched
                Assert.True(TransmitKillSwitch.KillRequested, "positive control: the kill latched");
                Thread.Sleep(SettleMs);
                string[] said = SaidSince(marker);
                // Positive control: the kill said its own words (this unconnected
                // rig never reads its key down, so the not-stopped sentence).
                Assert.True(said.Any(s => s == Lexicon.Get("audio.ptt.kill_stopped") || s == Lexicon.Get("audio.ptt.kill_not_stopped")),
                    "the kill's own words were not said: " + string.Join(" | ", said));
                Assert.DoesNotContain(said, IsTheWarning);
                Assert.Equal(0, Volatile.Read(ref alarmsOffTheWatcher));
            }
            finally
            {
                TransmitKillSwitch.WarningLatchedForTests = null;
                TransmitKillSwitch.Alarm = null;
            }
        }

        /// <summary>Control: a warning still about its armed transmission is said, its alarm off the watcher's thread.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Control_a_warning_still_about_its_armed_transmission_is_said(bool withNoSpeechBackend)
        {
            using var unbound = withNoSpeechBackend ? NoSpeechBackend.Bind() : null;
            TransmitKillSwitch.CutOnReflectedAlarm = () => false;
            int alarmsOffTheWatcher = 0;
            TransmitKillSwitch.Alarm = () => { if (Thread.CurrentThread.Name != WatcherThread) Interlocked.Increment(ref alarmsOffTheWatcher); };
            try
            {
                string marker = Mark();
                using var arm = TransmitKillSwitch.Arm(_rig, "a test transmit", escapeStops: false);
                RaiseCarrierForTheWatch();
                var latched = Stopwatch.StartNew();
                FeedUntil(() => Volatile.Read(ref alarmsOffTheWatcher) > 0, forwardDbm: 43.01f, reflectedDbm: 39.03f);
                Assert.Equal(1, Volatile.Read(ref alarmsOffTheWatcher));
                var until = DateTime.UtcNow.AddMilliseconds(SettleMs);
                while (DateTime.UtcNow < until && !SaidSince(marker).Any(IsTheWarning)) Thread.Sleep(5);
                string[] said = SaidSince(marker);
                Assert.Contains(said, IsTheWarning);   // within the settle the two tests above wait
                Assert.Contains(said, s => s.EndsWith(Lexicon.Get("audio.ptt.reflected_cutoff_is_off"), StringComparison.Ordinal));   // the captured cutoff, off
            }
            finally
            {
                TransmitKillSwitch.Alarm = null;
            }
        }

        /// <summary>How long a warning, once its alarm has returned, is given to be said; the control is said well inside it.</summary>
        private const int SettleMs = 1000;

        private static readonly string WarningLead = TransmitSafety.ReflectedWarningText(0.4f, "").Substring(0, 12);

        private static bool IsTheWarning(string s) => s.StartsWith(WarningLead, StringComparison.Ordinal);

        /// <summary>
        /// A marker handed to the speech layer, and found as the newest
        /// utterance in the transcript: the positive control that what this
        /// class reads hears what is said.
        /// </summary>
        private string Mark()
        {
            string marker = "marker " + Guid.NewGuid().ToString("N");
            ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
            Assert.Equal(marker, Said().LastOrDefault());
            return marker;
        }

        /// <summary>What was handed to the reader after <paramref name="marker"/>, newest first.</summary>
        private string[] SaidSince(string marker)
        {
            string[] said = Said();
            int at = Array.LastIndexOf(said, marker);
            Assert.True(at >= 0, "the marker is no longer in the transcript");
            return said.Skip(at + 1).Reverse().ToArray();
        }

        /// <summary>
        /// Every utterance the transcript records past the verbosity gate and
        /// unsuppressed, oldest first: what the speech layer handed toward the
        /// reader, whichever backend this process bound.
        /// </summary>
        private string[] Said()
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd()
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => JsonDocument.Parse(l).RootElement)
                .Where(e => e.GetProperty("event").GetString() == "speech"
                            && !e.GetProperty("gated").GetBoolean()
                            && !e.GetProperty("suppressed").GetBoolean())
                .Select(e => e.GetProperty("text").GetString() ?? "")
                .ToArray();
        }

        /// <summary>The check's carrier is up, as RaiseCarrier records it.</summary>
        private static void RaiseCarrierForTheWatch()
        {
            lock (typeof(TransmitKillSwitch).GetField("Gate", PrivateStatic)!.GetValue(null)!)
                typeof(TransmitKillSwitch).GetField("_carrierRaised", PrivateStatic)!.SetValue(null, true);
        }

        private void FeedUntil(Func<bool> done, float forwardDbm, float reflectedDbm)
        {
            var until = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < until && !done())
            {
                KillSwitchBlockedTraceTests.FeedPower(_rig, forwardDbm, reflectedDbm);
                Thread.Sleep(20);
            }
        }

        /// <summary>
        /// Binds the backend a whole run can end up with ("none": it takes
        /// nothing, so nothing reaches the history) until disposed, then puts
        /// back what was bound. Never loads Prism and never makes a sound.
        /// </summary>
        private sealed class NoSpeechBackend : IDisposable
        {
            private static readonly Type Output = typeof(ScreenReaderOutput);
            private readonly object? _backend;
            private readonly bool _available;
            private readonly bool _initialized;

            private NoSpeechBackend()
            {
                lock (Field("_backendLock").GetValue(null)!)
                {
                    _backend = Field("_backend").GetValue(null);
                    _available = (bool)Field("_available").GetValue(null)!;
                    _initialized = (bool)Field("_initialized").GetValue(null)!;
                    Field("_backend").SetValue(null, new Speech.NullScreenReader());
                    Field("_available").SetValue(null, false);
                    Field("_initialized").SetValue(null, true);
                }
            }

            internal static NoSpeechBackend Bind() => new();

            public void Dispose()
            {
                lock (Field("_backendLock").GetValue(null)!)
                {
                    Field("_backend").SetValue(null, _backend);
                    Field("_available").SetValue(null, _available);
                    Field("_initialized").SetValue(null, _initialized);
                }
            }

            private static FieldInfo Field(string name) =>
                Output.GetField(name, BindingFlags.Static | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("ScreenReaderOutput." + name + " is gone; this helper no longer binds anything");
        }
    }
}
