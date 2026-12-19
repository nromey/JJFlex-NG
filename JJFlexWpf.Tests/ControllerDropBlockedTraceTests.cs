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

    // ── The controller's own safety stops: the time limits and the cut ──
    //
    // Each asks the unkey GoIdle(safetyStop: true) asks, the key's off and only
    // that (the tune carrier is not this controller's), BEFORE its trace line,
    // earcon and words. With the listener blocking the calling thread, the
    // key's off must already be asked.

    [Fact]
    public void The_lock_timeout_asks_the_unkey_while_the_trace_listener_is_blocked()
    {
        AssertTheDeskIsSafe();
        _controller.ToggleLock();
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);   // positive control: locked
        MethodInfo kill = Private("EnterHardKillFromTimeout");
        Blocked(() => kill.Invoke(_controller, null), false, out _, out long released, out int queued, out _, offs: 1);
        Assert.Equal(1, released);
        Assert.Equal(1, queued);
    }

    [Fact]
    public void The_fifteen_minute_limit_asks_the_unkey_while_the_trace_listener_is_blocked()
    {
        AssertTheDeskIsSafe();
        _controller.ToggleLock();
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);
        // The absolute limit's own tick, as its timer would raise it.
        var timer = (System.Windows.Threading.DispatcherTimer?)typeof(PttSafetyController).GetField("_hardKillTimer", Any)!.GetValue(_controller);
        Assert.NotNull(timer);   // positive control: locking started the fifteen-minute timer
        var tick = (EventHandler?)typeof(System.Windows.Threading.DispatcherTimer).GetField("Tick", Any)!.GetValue(timer);
        Assert.NotNull(tick);
        Blocked(() => tick!(timer, EventArgs.Empty), false, out _, out long released, out int queued, out _, offs: 1);
        Assert.Equal(1, released);
        Assert.Equal(1, queued);
    }

    [Fact]
    public void The_held_keys_limit_asks_the_unkey_while_the_trace_listener_is_blocked()
    {
        AssertTheDeskIsSafe();
        _controller.PttDown();
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);
        MethodInfo end = Private("EndHoldAtLimit");
        Blocked(() => end.Invoke(_controller, null), false, out _, out long released, out int queued, out _, offs: 1);
        Assert.Equal(1, released);
        Assert.Equal(1, queued);
    }

    [Fact]
    public void The_reflected_power_cut_asks_the_unkey_while_the_trace_listener_is_blocked()
    {
        AssertTheDeskIsSafe();
        _controller.ToggleLock();
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);
        // 100 W forward and 40 W back on one coherent pair, after the warning,
        // with the cut setting on (the default): the share rung cuts. The
        // meter fields are set on the bare rig by name, as the radio's meter
        // callbacks would (the shape of EscapeKillHeldKeyTests.ReflectedCutNow).
        long now = Stopwatch.GetTimestamp();
        foreach (var (field, value) in new (string, object)[]
                 { ("_PowerDBM", 50f), ("_ReflectedPower", 46.02f), ("_forwardStamp", now), ("_reflectedStamp", now) })
            typeof(FlexBase).GetField(field, Any)!.SetValue(_rig, value);
        typeof(PttSafetyController).GetField("_healthReflectedWarned", Any)!.SetValue(_controller, true);
        MethodInfo check = Private("CheckReflectedPower");
        Blocked(() => check.Invoke(_controller, new object[] { _rig }), false, out _, out long released, out int queued, out _, offs: 1);
        Assert.Equal(1, released);
        Assert.Equal(1, queued);
    }

    [Fact]
    public void The_watchdogs_sentence_is_looked_up_only_after_both_offs_are_asked()
    {
        AssertTheDeskIsSafe();
        long releasesBefore = _rig.KeyReleasesAsked;
        int queuedBefore = QueueCount();
        long releasedWhenLookedUp = -1;
        int queuedWhenLookedUp = -1;
        _controller.KillTransmitNow("test", () =>
        {
            releasedWhenLookedUp = _rig.KeyReleasesAsked - releasesBefore;
            queuedWhenLookedUp = QueueCount() - queuedBefore;
            return "a test sentence";
        }, null);
        Assert.Equal(1, releasedWhenLookedUp);   // looked up, and after the key's off...
        Assert.Equal(2, queuedWhenLookedUp);     // ...and the tune's
    }

    // ── Repair round 3 (#1470) ──────────────────────────────────────

    /// <summary>
    /// The health tick steps the watch on our key FIRST, then judges the
    /// reflected-power cut. The watch's Keyed answer wrote its lines directly,
    /// so a stalled listener held the cut behind it. With the listener blocked
    /// for the tick's thread, the real tick, its watch answering Keyed, still
    /// asks the key's off.
    /// </summary>
    [Fact]
    public void The_health_tick_asks_the_cuts_unkey_while_the_trace_listener_is_blocked_after_the_watch_answers_keyed()
    {
        AssertTheDeskIsSafe();
        _controller.ToggleLock();
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);
        // The watch on our key, answering Keyed: the radio reports this key
        // transmitting, for this client.
        var keyed = new TuneReading(Transmitting: true, Busy: false, TxAllowed: true, NotReady: false,
            Reason: default, Source: default, AnotherClient: false);
        var watch = new TransmitRefusalWatch(() => keyed, () => true, () => 0, () => true);
        Assert.Equal(RefusalWatchStep.Keyed, new TransmitRefusalWatch(() => keyed, () => true, () => 0, () => true).Step());   // positive control: this watch answers Keyed
        typeof(PttSafetyController).GetField("_radioRefusalWatch", Any)!.SetValue(_controller, watch);
        typeof(PttSafetyController).GetField("_radioRefusalRig", Any)!.SetValue(_controller, _rig);
        ReflectedCutReading();
        MethodInfo tick = Private("AlcTimerTick");
        Blocked(() => tick.Invoke(_controller, new object?[] { null, EventArgs.Empty }), false,
            out _, out long released, out int queued, out _, offs: 1);
        Assert.Equal(1, released);
        Assert.Equal(1, queued);
        // The watch was stepped on that tick and answered: consumed, and the
        // key it confirmed recorded, as before.
        Assert.Null(typeof(PttSafetyController).GetField("_radioRefusalWatch", Any)!.GetValue(_controller));
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
    }

    /// <summary>
    /// A safety stop asks its unkey before its trace line and earcon; its
    /// GoIdle then asked the same unconditional off a second time, which reads
    /// the rig again and could drop a new key or another station's carrier
    /// that came up in between. Now one ask, and GoIdle's state afterwards is
    /// the state it left when it asked twice.
    /// </summary>
    [Fact]
    public void A_safety_stop_asks_its_unkey_once_and_goidle_leaves_the_same_state()
    {
        AssertTheDeskIsSafe();
        _controller.ToggleLock();
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);
        long releasesBefore = _rig.KeyReleasesAsked;
        int queuedBefore = QueueCount();
        Private("EnterHardKillFromTimeout").Invoke(_controller, null);
        Assert.Equal(1, _rig.KeyReleasesAsked - releasesBefore);   // the key's off, asked once
        Assert.Equal(1, QueueCount() - queuedBefore);

        // The comparison: the same stop on its own radio, with GoIdle made to
        // ask its unkey again, as it did before this round (the early ask, then
        // the flag cleared, then GoIdle with the timeout's own arguments).
        var rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
        var queue = typeof(FlexBase).GetField("q", Any)!.GetValue(rig)!;
        queue.GetType().GetProperty("MainLoop")!.SetValue(queue, true);
        var twice = new PttSafetyController(() => rig, () => true, new PttConfig { ChirpEnabled = false, SpeechEnabled = false });
        try
        {
            twice.ToggleLock();
            Assert.Equal(PttSafetyController.PttState.Locked, twice.State);
            long twiceBefore = rig.KeyReleasesAsked;
            Private("AskTheSafetyStopsUnkeyFirst").Invoke(twice, null);
            typeof(PttSafetyController).GetField("_safetyUnkeyAsked", Any)!.SetValue(twice, false);
            Private("GoIdle").Invoke(twice, new object?[]
                { Lexicon.Get("audio.ptt.timed_out"), true, Radios.Speech.SpeechSubject.TransmitTimeLimit, false, false, true });
            Assert.Equal(2, rig.KeyReleasesAsked - twiceBefore);   // positive control: this is the two-ask path

            Assert.Equal(twice.State, _controller.State);
            Assert.Equal(twice.IsTransmitting, _controller.IsTransmitting);
            var differ = new System.Collections.Generic.List<string>();
            foreach (FieldInfo f in typeof(PttSafetyController).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            {
                Type t = f.FieldType;
                if (!(t.IsPrimitive || t.IsEnum || t == typeof(string))) continue;
                object? a = f.GetValue(_controller), b = f.GetValue(twice);
                if (!Equals(a, b)) differ.Add(f.Name + ": " + a + " against " + b);
            }
            Assert.True(differ.Count == 0, string.Join("; ", differ));
            foreach (string timer in new[] { "_alcTimer", "_hardKillTimer", "_refusalWatchTimer" })
            {
                FieldInfo f = typeof(PttSafetyController).GetField(timer, Any)!;
                var a = f.GetValue(_controller) as System.Windows.Threading.DispatcherTimer;
                var b = f.GetValue(twice) as System.Windows.Threading.DispatcherTimer;
                Assert.Equal(b?.IsEnabled, a?.IsEnabled);
            }
        }
        finally
        {
            twice.Dispose();
            queue.GetType().GetProperty("MainLoop")!.SetValue(queue, false);
            rig.Dispose();
        }
    }

    /// <summary>
    /// The watchdog's sentence is looked up after the sources are disarmed,
    /// as well as after both offs: a stalled lookup must not hold a voice file,
    /// a test tone or a VOX send that might key again.
    /// </summary>
    [Fact]
    public void The_watchdogs_sentence_is_looked_up_only_after_the_sources_are_disarmed()
    {
        AssertTheDeskIsSafe();
        long before = TransmitKillSwitch.DisarmGeneration;
        long atLookup = before;
        _controller.KillTransmitNow("test", () => { atLookup = TransmitKillSwitch.DisarmGeneration; return "a test sentence"; }, null);
        Assert.True(atLookup > before, "the sentence was looked up before the sources were disarmed");
    }

    // ── machinery ───────────────────────────────────────────────────

    /// <summary>100 W forward and 40 W back on one coherent pair, after the
    /// warning: the share rung cuts (as the reflected-power cut test above).</summary>
    private void ReflectedCutReading()
    {
        long now = Stopwatch.GetTimestamp();
        foreach (var (field, value) in new (string, object)[]
                 { ("_PowerDBM", 50f), ("_ReflectedPower", 46.02f), ("_forwardStamp", now), ("_reflectedStamp", now) })
            typeof(FlexBase).GetField(field, Any)!.SetValue(_rig, value);
        typeof(PttSafetyController).GetField("_healthReflectedWarned", Any)!.SetValue(_controller, true);
    }

    private static MethodInfo Private(string name)
    {
        MethodInfo? m = typeof(PttSafetyController).GetMethod(name, Any);
        Assert.True(m != null, "production entry PttSafetyController." + name + " is missing");
        return m!;
    }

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
    private void Blocked(Action action, bool waitForReturn, out bool returned, out long released, out int queued, out bool entered,
                         int offs = 2)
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
            // What the caller does once the listener lets go is not this test's
            // subject, and a throw on a plain thread would end the test host.
            var caller = new Thread(() => { try { action(); } catch (Exception) { } }) { IsBackground = true };
            listener.Watch(caller);
            caller.Start();
            // Both offs asked, or two seconds, whichever is first, with the
            // listener still blocked.
            var until = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < until
                   && !(_rig.KeyReleasesAsked - releasesBefore >= 1 && QueueCount() - queuedBefore >= offs)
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
