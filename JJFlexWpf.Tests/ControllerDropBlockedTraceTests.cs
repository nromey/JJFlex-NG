using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using JJFlexWpf.Tests.Infrastructure;
using JJTrace;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// The push to talk controller's last-resort drops, in behaviour: with the
/// trace listener blocked for the calling thread, both carrier-off requests
/// are still asked at once. Its drop for a caller that must not wait (the key
/// hook's fault), its full kill, and the system-wide watchdog's poll, which
/// runs that kill from the thread pool when the UI thread is not answering,
/// each used to write a trace line directly before either carrier came off,
/// so a stalled listener or disk held the carrier up. The pins in source are
/// <c>Radios.Tests</c>' <c>CarrierDropTraceSourceTests</c>.
/// </summary>
/// <remarks>
/// <para><b>What counts as asked.</b> The rig is an unconnected
/// <see cref="FlexBase"/> whose command queue is marked running and never
/// drained: the key's off is counted by <see cref="FlexBase.KeyReleasesAsked"/>
/// and both offs land in the queue, where they would go out to a radio, and
/// none ever runs.</para>
/// <para><b>Desk safety.</b> No window: an MTA thread, where WPF refuses to
/// build any element; the controller has chirps and speech off;
/// <see cref="QuietRun"/> has render off; no hook is installed, and the
/// watchdog's poll is called directly rather than started on its timer. The
/// push to talk key for the poll is F24, a key no keyboard here has, and the
/// original keys are put back after.</para>
/// </remarks>
public sealed class ControllerDropBlockedTraceTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;

    private readonly FlexBase _rig;
    private readonly PttSafetyController _controller;
    private readonly object _queue;
    private readonly SystemWideKeySet _keysWere = SystemWideKeys.Current;
    private readonly Func<PttSafetyController?>? _sourceWas = SystemWideKeys.PttControllerSource;
    private readonly bool _onWas = Tracing.On;
    private readonly TraceLevel _levelWas = Tracing.TheSwitch.Level;

    public ControllerDropBlockedTraceTests()
    {
        AssertTheDeskIsSafe();
        Assert.False(SystemWideKeys.Installed, "precondition: no hook is installed in the test process");
        Lexicon.Load(Lexicon.Partitions);
        Tracing.On = true;
        Tracing.TheSwitch.Level = TraceLevel.Verbose;
        _rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
        _controller = new PttSafetyController(() => _rig, () => true,
            new PttConfig { ChirpEnabled = false, SpeechEnabled = false });
        _queue = typeof(FlexBase).GetField("q", Any)!.GetValue(_rig)!;
        SetMainLoop(true);   // admitted and counted, never run
    }

    public void Dispose()
    {
        Watch().Reset();
        SystemWideKeys.PttControllerSource = _sourceWas;
        SystemWideKeys.Apply(_keysWere);
        if (_controller.IsTransmitting) _controller.EscapeUnlock();
        _controller.Dispose();
        SetMainLoop(false);
        _rig.Dispose();
        Tracing.On = _onWas;
        Tracing.TheSwitch.Level = _levelWas;
    }

    [Fact]
    public void The_drop_for_a_caller_that_must_not_wait_asks_both_offs_while_the_trace_listener_is_blocked()
    {
        AssertTheDeskIsSafe();
        Blocked(() => _controller.DropCarrierNow("test"), true, out bool returned, out long released, out int queued, out bool entered);
        Assert.True(returned, "the drop waited on the trace listener");
        Assert.False(entered, "the dropping thread reached the trace listener");
        Assert.Equal(1, released);   // the key's off
        Assert.Equal(2, queued);     // the key's off and the tune's off
    }

    [Fact]
    public void The_full_kill_asks_both_offs_while_the_trace_listener_is_blocked()
    {
        AssertTheDeskIsSafe();
        // What comes after both offs (disarming the sources) may still write
        // directly; only the offs are asked of it here.
        Blocked(() => _controller.KillTransmitNow("test"), false, out _, out long released, out int queued, out _);
        Assert.Equal(1, released);
        Assert.Equal(2, queued);
    }

    [Fact]
    public void The_watchdogs_release_not_honoured_verdict_asks_both_offs_while_the_trace_listener_is_blocked()
    {
        AssertTheDeskIsSafe();
        SystemWideKeys.Apply(new SystemWideKeySet(false, true, System.Windows.Forms.Keys.None,
                                                  System.Windows.Forms.Keys.F24, System.Windows.Forms.Keys.None));
        SystemWideKeys.PttControllerSource = () => _controller;
        _controller.PttDown();
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);   // positive control: the controller holds

        // A hold whose release was posted a grace and more ago, with the
        // controller still reporting it: the verdict that runs the full kill.
        long now = Environment.TickCount64;
        var watch = Watch();
        watch.Reset();
        watch.NoteDown(now - 10_000);
        watch.NoteUp(now - SystemWidePttWatch.ReleaseGraceMs - 1_000);

        MethodInfo tick = typeof(SystemWideKeys).GetMethod("WatchTick", Any)!;
        Assert.NotNull(tick);
        Blocked(() => tick.Invoke(null, new object?[] { null }), false, out _, out long released, out int queued, out _);
        Assert.Equal(1, released);
        Assert.Equal(2, queued);
    }

    // ── machinery ───────────────────────────────────────────────────

    private static void AssertTheDeskIsSafe()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
    }

    private static SystemWidePttWatch Watch() =>
        (SystemWidePttWatch)typeof(SystemWideKeys).GetField("_watch", Any)!.GetValue(null)!;

    private void SetMainLoop(bool on) => _queue.GetType().GetProperty("MainLoop")!.SetValue(_queue, on);

    private int QueueCount() => (int)_queue.GetType().GetProperty("Count")!.GetValue(_queue)!;

    /// <summary>
    /// Run <paramref name="action"/> on a thread the listener blocks, after a
    /// positive control that the listener really holds a direct line from the
    /// thread it watches; report what was asked while it was still blocked.
    /// </summary>
    private void Blocked(Action action, bool waitForReturn, out bool returned, out long released, out int queued, out bool entered)
    {
        using var listener = new BlockingListener();
        Trace.Listeners.Add(listener);
        try
        {
            var control = new Thread(() => Tracing.TraceLine("ControllerDropBlockedTraceTests: control", TraceLevel.Info)) { IsBackground = true };
            listener.Watch(control);
            control.Start();
            Assert.True(listener.WaitEntered(TimeSpan.FromSeconds(10)), "positive control: the listener saw the direct line");
            Assert.False(control.Join(200), "positive control: the direct line is held by the listener");
            listener.Release();
            Assert.True(control.Join(TimeSpan.FromSeconds(10)));
            listener.Reset();

            long releasesBefore = _rig.KeyReleasesAsked;
            int queuedBefore = QueueCount();
            var caller = new Thread(() => action()) { IsBackground = true };
            listener.Watch(caller);
            caller.Start();
            // Both offs asked, or two seconds, whichever is first, with the
            // listener still blocked.
            var until = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < until
                   && !(_rig.KeyReleasesAsked - releasesBefore >= 1 && QueueCount() - queuedBefore >= 2)
                   && caller.IsAlive)
                Thread.Sleep(2);
            released = _rig.KeyReleasesAsked - releasesBefore;
            queued = QueueCount() - queuedBefore;
            // Only the drop for a caller that must not wait is asked to return
            // as well: the full kill goes on past its offs, and may still write.
            returned = waitForReturn && caller.Join(TimeSpan.FromSeconds(2));
            entered = listener.Entered;
            listener.Release();
            Assert.True(caller.Join(TimeSpan.FromSeconds(10)), "the caller never finished after the listener let go");
        }
        finally
        {
            listener.Release();
            Trace.Listeners.Remove(listener);
        }
    }

    /// <summary>A trace listener that blocks only the one thread it watches.</summary>
    private sealed class BlockingListener : TraceListener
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
