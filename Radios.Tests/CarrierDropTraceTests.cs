using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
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
            // Positive control: it still says what it did, deferred, before the drops.
            int line = body.IndexOf("Tracing.TraceLineDeferred(\"PTT: carrier dropped without waiting, by \"", StringComparison.Ordinal);
            Assert.True(line > 0, "the drop's own line is gone");
            Assert.True(line < body.IndexOf("TransmitKillSwitch.DropCarrier(", StringComparison.Ordinal));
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
        private readonly FieldInfo _recorders = typeof(FlexBase).GetField("_sliceRecorders", Private)!;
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

                // The key's drop throws: its first step locks the slice recorder table.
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
}
