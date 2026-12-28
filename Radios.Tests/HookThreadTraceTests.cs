using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using JJTrace;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1438: the system-wide key hook's callback, and the audio callback's
    /// microphone hold, never write the trace themselves. A direct
    /// <c>Tracing.TraceLine</c> takes the trace listener's lock and the disk;
    /// in the hook a stall past Windows' low-level hook timeout (at most 1000 ms)
    /// silently removes the hook, and push to talk from other programs then dies
    /// with no warning. Both use <see cref="Tracing.TraceLineDeferred(string, TraceLevel)"/>,
    /// which queues the line with its own time and returns.
    /// </summary>
    /// <remarks>
    /// The hook's callback is pinned here in source, as
    /// <see cref="SystemWideFaultPathTests"/> pins its fault paths: this project
    /// does not reference JJFlexWpf. Its behaviour test, a blocked listener that
    /// does not block the callback, is <c>JJFlexWpf.Tests</c>'
    /// <c>HookCallbackTraceTests</c>. The microphone hold's behaviour test is
    /// <see cref="MicHoldBlockedTraceTests"/>.
    /// </remarks>
    public sealed class HookThreadTraceTests
    {
        private static string Keys() => Read("JJFlexWpf", "SystemWideKeys.cs");

        [Theory]
        [InlineData("private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)")]
        [InlineData("private static void Fault(Exception ex)")]
        [InlineData("private static void DropCarrierWithoutWaiting(string source)")]
        [InlineData("private static string DescribeForeground(uint pid)")]
        [InlineData("private static uint ForegroundProcessId()")]
        public void Nothing_the_hook_thread_runs_writes_the_trace_directly_or_looks_up_a_process(string signature)
        {
            string body = Code(MethodBody(Keys(), signature));
            Assert.DoesNotContain("Tracing.TraceLine(", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Trace.WriteLine(", body, StringComparison.Ordinal);
            Assert.DoesNotContain("GetProcessById", body, StringComparison.Ordinal);
            Assert.DoesNotContain("ForegroundName(", body, StringComparison.Ordinal);
        }

        [Fact]
        public void Positive_control_the_callback_still_traces_each_key_it_acts_on_deferred()
        {
            string body = Code(MethodBody(Keys(), "private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)"));
            Assert.Equal(6, Regex.Matches(body, @"Tracing\.TraceLineDeferred\(").Count);
            foreach (string line in new[] { "push to talk DOWN from ", "push to talk UP", "transmit lock toggled from ",
                                            "JJ key from ", "second key ", "it is called off" })
                Assert.Contains(line, body, StringComparison.Ordinal);
            Assert.Contains("Fault(ex)", body, StringComparison.Ordinal);
            Assert.Contains("Post(", body, StringComparison.Ordinal);
        }

        [Fact]
        public void Posts_own_failure_line_is_deferred_and_only_the_posted_action_on_the_UI_thread_writes_directly()
        {
            string body = Code(MethodBody(Keys(), "private static void Post(Action action)"));
            Assert.Contains("Tracing.TraceLineDeferred(\"SystemWideKeys: could not post to the UI dispatcher: \"", body, StringComparison.Ordinal);
            // The one direct line runs inside the posted lambda, on the UI thread.
            Assert.Equal(1, Regex.Matches(body, @"Tracing\.TraceLine\(").Count);
            int lambda = body.IndexOf("new Action(() =>", StringComparison.Ordinal);
            int direct = body.IndexOf("Tracing.TraceLine(", StringComparison.Ordinal);
            int posted = body.IndexOf("}));", StringComparison.Ordinal);
            Assert.True(lambda > 0 && lambda < direct && direct < posted,
                "the only direct trace line in Post must be inside the action it hands to the UI thread");
        }

        [Fact]
        public void The_process_name_is_looked_up_only_on_the_thread_pool()
        {
            string src = Code(Keys());
            Assert.Equal(1, Regex.Matches(src, @"GetProcessById").Count);
            string later = Code(MethodBody(Keys(), "private static void NameTheForegroundLater(uint pid)"));
            int queued = later.IndexOf("ThreadPool.UnsafeQueueUserWorkItem(", StringComparison.Ordinal);
            int lookup = later.IndexOf("GetProcessById", StringComparison.Ordinal);
            Assert.True(queued > 0 && lookup > queued, "the lookup must be inside the queued work item");
            Assert.Contains("Tracing.TraceLineDeferred(", later, StringComparison.Ordinal);
            Assert.DoesNotContain("ForegroundName(", src, StringComparison.Ordinal);   // the old on-thread lookup is gone
        }

        [Fact]
        public void The_microphone_holds_change_line_is_deferred_on_the_audio_callback()
        {
            string body = Code(MethodBody(Read("Radios", "FlexBase.MicFrameHold.cs"), "internal bool MicFrameHeld()"));
            Assert.DoesNotContain("Tracing.TraceLine(", body, StringComparison.Ordinal);
            Assert.Contains("Tracing.TraceLineDeferred(", body, StringComparison.Ordinal);   // positive control: it still traces
            Assert.DoesNotContain("CallsignMissing(", body, StringComparison.Ordinal);       // whose catch traces directly (#1407)
            Assert.DoesNotContain("OperatorCallsignMissing", body, StringComparison.Ordinal);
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
            int arrow = src.IndexOf("=>", at + signature.Length, StringComparison.Ordinal);
            if (arrow > 0 && arrow < open)
            {
                int end = src.IndexOf(";\r\n", arrow, StringComparison.Ordinal);
                if (end < 0) end = src.IndexOf(";\n", arrow, StringComparison.Ordinal);
                return src.Substring(at, end - at + 1);
            }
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
    /// #1438, the microphone hold's half, in behaviour: with the trace
    /// listener blocked for the sending thread, a frame whose hold changes
    /// still returns at once.
    /// </summary>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class MicHoldBlockedTraceTests : IDisposable
    {
        private readonly RadioConfigStaticsScope _scope = new(nameof(MicHoldBlockedTraceTests));
        private readonly CallsignCheckScope _check = new(on: true);
        private readonly bool _onWas = Tracing.On;
        private readonly TraceLevel _levelWas = Tracing.TheSwitch.Level;

        public MicHoldBlockedTraceTests()
        {
            Tracing.On = true;
            Tracing.TheSwitch.Level = TraceLevel.Verbose;
        }

        public void Dispose()
        {
            Tracing.On = _onWas;
            Tracing.TheSwitch.Level = _levelWas;
            _check.Dispose();
            _scope.Dispose();
        }

        [Fact]
        public void A_frame_whose_hold_changes_returns_while_the_trace_listener_is_blocked()
        {
            using var station = new MicHoldStation(() => "");   // no callsign, check on: the first frame engages the hold
            using var listener = new BlockingTraceListener();
            Trace.Listeners.Add(listener);
            try
            {
                // Positive control: the listener really blocks a direct line from
                // the thread it is watching.
                var control = new Thread(() => Tracing.TraceLine("MicHoldBlockedTraceTests: control", TraceLevel.Info)) { IsBackground = true };
                listener.Watch(control);
                control.Start();
                Assert.True(listener.WaitEntered(TimeSpan.FromSeconds(10)), "positive control: the listener saw the direct line");
                Assert.False(control.Join(200), "positive control: the direct line is held by the listener");
                listener.Release();
                Assert.True(control.Join(TimeSpan.FromSeconds(10)));

                listener.Reset();
                int bytes = -1;
                var audio = new Thread(() => bytes = station.SendAndCount(1)) { IsBackground = true };
                listener.Watch(audio);
                audio.Start();
                bool returned = audio.Join(TimeSpan.FromSeconds(2));
                listener.Release();
                Assert.True(returned, "the send waited on the trace listener: the hold's line is written on the audio thread");
                Assert.Equal(0, bytes);                     // the hold did change: the frame was held
                Assert.False(listener.Entered, "the audio thread reached the listener");
            }
            finally
            {
                listener.Release();
                Trace.Listeners.Remove(listener);
            }
        }
    }

    /// <summary>
    /// A trace listener that blocks only the one thread it is told to watch, so
    /// every other test's trace line passes. Released on dispose.
    /// </summary>
    internal sealed class BlockingTraceListener : TraceListener
    {
        private readonly ManualResetEventSlim _release = new(false);
        private readonly ManualResetEventSlim _entered = new(false);
        private volatile int _watched = -1;

        internal bool Entered => _entered.IsSet;
        internal void Watch(Thread t) => _watched = t.ManagedThreadId;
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
            if (Environment.CurrentManagedThreadId != _watched) return;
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
