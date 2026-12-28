#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using JJTrace;
using Radios.Tests.StationConnect;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1486: the worker that writes queued commands to the radio does not wait
    /// for the diagnostic log round each one. It wrote a line directly before
    /// every command, the emergency offs included, and another after it, so a
    /// stalled log listener or disk held the off back: the callers were
    /// repaired by #1470, and its tests keep the queue stopped, so they could
    /// not see the worker.
    /// </summary>
    /// <remarks>
    /// The radio is a vendored one on a fake transport that writes nowhere
    /// (<see cref="RigOnVendorRadio"/>); the queue is drained by a worker thread
    /// of this test through the production dispatch,
    /// <see cref="FlexBase.RunQueuedItem"/>, in the main loop's own order. The
    /// main loop's method itself opens a station first, which needs a radio.
    /// The app's handler of FlexLib's own property changes is not attached here:
    /// it still writes "Mox:" directly on this same thread once xmit 0 is out,
    /// and the tune write's own bookkeeping writes directly after its command.
    /// Those are the rest of #1486, not repaired here.
    /// </remarks>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class QueuedCommandTraceTests : IDisposable
    {
        private readonly RadioConfigStaticsScope _scope = new(nameof(QueuedCommandTraceTests));
        private readonly bool _onWas = Tracing.On;
        private readonly TraceLevel _levelWas = Tracing.TheSwitch.Level;
        private readonly RigOnVendorRadio _r;

        public QueuedCommandTraceTests()
        {
            OutputChannelRecorder.Configure(render: false, record: false);
            Tracing.On = true;
            Tracing.TheSwitch.Level = TraceLevel.Verbose;
            _r = new RigOnVendorRadio("1486-0000-0000-0001");
            _r.Rig.q.MainLoop = true;
        }

        public void Dispose()
        {
            _r.Rig.q.MainLoop = false;
            _r.Dispose();
            Tracing.On = _onWas;
            Tracing.TheSwitch.Level = _levelWas;
            _scope.Dispose();
        }

        private void Drain()
        {
            while (_r.Rig.q.Count > 0) _r.Rig.RunQueuedItem(_r.Rig.q.Dequeue());
        }

        private string[] Written(params string[] of) =>
            _r.Vendor.Transport.Commands.Where(c => of.Contains(c)).ToArray();

        /// <summary>
        /// Run <paramref name="work"/> on a thread the listener blocks, after a
        /// positive control that it holds a direct line; wait up to two seconds
        /// for it to finish, then read <paramref name="measured"/> with the
        /// listener still blocked.
        /// </summary>
        private static T WhileTheLogIsStalled<T>(Action work, Func<T> measured, out bool finished)
        {
            using var listener = new BlockingTraceListener();
            Trace.Listeners.Add(listener);
            try
            {
                var control = new Thread(() => Tracing.TraceLine("QueuedCommandTraceTests: control", TraceLevel.Info)) { IsBackground = true };
                listener.Watch(control);
                control.Start();
                Assert.True(listener.WaitEntered(TimeSpan.FromSeconds(10)), "positive control: the listener saw the direct line");
                Assert.False(control.Join(200), "positive control: the direct line is held by the listener");
                listener.Release();
                Assert.True(control.Join(TimeSpan.FromSeconds(10)));
                listener.Reset();

                Exception? failed = null;
                var worker = new Thread(() => { try { work(); } catch (Exception ex) { failed = ex; } }) { IsBackground = true };
                listener.Watch(worker);
                worker.Start();
                finished = worker.Join(TimeSpan.FromSeconds(2));
                T now = measured();
                listener.Release();
                Assert.True(worker.Join(TimeSpan.FromSeconds(20)), "the worker never finished after the listener let go");
                Assert.Null(failed);
                return now;
            }
            finally
            {
                listener.Release();
                Trace.Listeners.Remove(listener);
            }
        }

        [Fact]
        public void The_worker_writes_both_emergency_offs_while_the_log_is_stalled()
        {
            _r.Rig.Transmit = true;
            _r.Rig.TxTune = true;
            Drain();
            Assert.Equal(new[] { "xmit 1", "transmit tune 1" }, Written("xmit 1", "transmit tune 1"));   // control: both are up

            TransmitKillSwitch.DropCarrier(_r.Rig, TransmitKillSwitch.Carrier.Mox);
            TransmitKillSwitch.DropCarrier(_r.Rig, TransmitKillSwitch.Carrier.Tune);
            Assert.Empty(Written("xmit 0", "transmit tune 0"));                                           // control: nothing out yet

            string[] offs = WhileTheLogIsStalled(Drain, () => Written("xmit 0", "transmit tune 0"), out _);
            Assert.Equal(new[] { "xmit 0", "transmit tune 0" }, offs);
        }

        [Fact]
        public void Each_command_still_has_its_line_before_and_after_it_in_order()
        {
            var order = new List<string>();
            Action<string> probe = s => { if (s.StartsWith("mainLoop:", StringComparison.Ordinal)) lock (order) order.Add(s); };
            var were = Tracing.DeferredLineProbeForTests;
            Tracing.DeferredLineProbeForTests = probe;
            try
            {
                Assert.True(_r.Rig.q.Enqueue((FlexBase.FunctionDel)(() => { lock (order) order.Add("one runs"); }), "one"));
                Assert.True(_r.Rig.q.Enqueue((FlexBase.FunctionDel)(() => { lock (order) order.Add("two runs"); }), "two"));
                Drain();
            }
            finally { Tracing.DeferredLineProbeForTests = were; }
            Assert.Equal(new[] { "mainLoop:one", "one runs", "mainLoop:done one", "mainLoop:two", "two runs", "mainLoop:done two" }, order);
        }

        [Fact]
        public void A_command_refused_because_the_loop_has_stopped_is_refused_while_the_log_is_stalled()
        {
            _r.Rig.q.MainLoop = false;
            bool? accepted = null;
            WhileTheLogIsStalled(() => accepted = _r.Rig.q.Enqueue((FlexBase.FunctionDel)(() => { }), "late"), () => 0, out bool finished);
            Assert.True(finished, "the caller is waiting on the log");
            Assert.False(accepted);
        }
    }
}
