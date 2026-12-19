using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using JJTrace;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1438, in behaviour: the system-wide key hook's callback returns at once
/// while the trace listener is blocked. Windows silently removes a low-level
/// hook whose callback stalls past its timeout (at most 1000 ms), and push to
/// talk from other programs then dies with no warning, so nothing the callback
/// does may wait on the trace listener's lock or the disk.
/// </summary>
/// <remarks>
/// <para>Windowless, proved: an MTA thread, no dispatcher handed to the hook (so
/// its posts go nowhere), and NO hook installed. The callback is called
/// directly, as Windows would call it, with a key record built in memory; its
/// pass-through to the next hook (<c>CallNextHookEx</c>) is made from a thread
/// that installed none, so it reaches nothing. The key is F24, a key no
/// keyboard here has, assigned to push to talk for the test only, and the
/// original keys are put back after. The pins in source are
/// <c>Radios.Tests</c>' <c>HookThreadTraceTests</c>.</para>
/// </remarks>
public sealed class HookCallbackTraceTests : IDisposable
{
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const uint VkF24 = 0x87;
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;

    private readonly SystemWideKeySet _keysWere = SystemWideKeys.Current;
    private readonly bool _onWas = Tracing.On;
    private readonly TraceLevel _levelWas = Tracing.TheSwitch.Level;

    public HookCallbackTraceTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.False(SystemWideKeys.Installed, "precondition: no hook is installed in the test process");
        Tracing.On = true;
        Tracing.TheSwitch.Level = TraceLevel.Verbose;
        SystemWideKeys.Apply(new SystemWideKeySet(false, true, System.Windows.Forms.Keys.None,
                                                  System.Windows.Forms.Keys.F24, System.Windows.Forms.Keys.None));
    }

    public void Dispose()
    {
        SystemWideKeys.Apply(_keysWere);
        Tracing.On = _onWas;
        Tracing.TheSwitch.Level = _levelWas;
    }

    [Fact]
    public void A_push_to_talk_press_and_release_return_while_the_trace_listener_is_blocked()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        using var listener = new BlockingListener();
        Trace.Listeners.Add(listener);
        try
        {
            // Positive control: the listener really holds a direct line from
            // the thread it watches.
            var control = new Thread(() => Tracing.TraceLine("HookCallbackTraceTests: control", TraceLevel.Info)) { IsBackground = true };
            listener.Watch(control);
            control.Start();
            Assert.True(listener.WaitEntered(TimeSpan.FromSeconds(10)), "positive control: the listener saw the direct line");
            Assert.False(control.Join(200), "positive control: the direct line is held by the listener");
            listener.Release();
            Assert.True(control.Join(TimeSpan.FromSeconds(10)));
            listener.Reset();

            IntPtr down = IntPtr.Zero, up = IntPtr.Zero;
            bool heldAfterDown = false, heldAfterUp = true;
            var hook = new Thread(() =>
            {
                down = Callback(WmKeyDown);
                heldAfterDown = PttHeld();
                up = Callback(WmKeyUp);
                heldAfterUp = PttHeld();
            }) { IsBackground = true };
            listener.Watch(hook);
            hook.Start();
            bool returned = hook.Join(TimeSpan.FromSeconds(2));
            listener.Release();
            Assert.True(returned, "the hook callback waited on the trace listener");
            Assert.False(listener.Entered, "the hook thread reached the trace listener");

            // The press was decided as push to talk and swallowed, so the push
            // to talk lines were reached: not a pass-through that traced nothing.
            Assert.Equal((IntPtr)1, down);
            Assert.True(heldAfterDown, "positive control: the press was taken as push to talk");
            Assert.Equal((IntPtr)1, up);
            Assert.False(heldAfterUp, "the release let push to talk go");
        }
        finally
        {
            listener.Release();
            Trace.Listeners.Remove(listener);
        }
    }

    private static IntPtr Callback(int message)
    {
        IntPtr record = Marshal.AllocHGlobal(32);
        try
        {
            for (int i = 0; i < 32; i += 4) Marshal.WriteInt32(record, i, 0);
            Marshal.WriteInt32(record, 0, (int)VkF24);                 // vkCode
            Marshal.WriteInt32(record, 12, Environment.TickCount);    // time
            MethodInfo cb = typeof(SystemWideKeys).GetMethod("HookCallback", Any)!;
            return (IntPtr)cb.Invoke(null, new object[] { 0, (IntPtr)message, record })!;
        }
        finally { Marshal.FreeHGlobal(record); }
    }

    private static bool PttHeld()
    {
        var decider = (SystemWideKeyDecider)typeof(SystemWideKeys).GetField("_decider", Any)!.GetValue(null)!;
        return decider.PttHeld;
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
