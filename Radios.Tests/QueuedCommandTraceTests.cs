#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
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
    /// Where a case needs the app's own handler of FlexLib's property changes,
    /// the production one is attached (<see cref="AttachTheProductionHandler"/>):
    /// FlexLib raises it on this same thread between a stop's two offs, and it
    /// writes lines of its own.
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
        internal static T WhileTheLogIsStalled<T>(Action work, Func<T> measured, out bool finished)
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

        private void AttachTheProductionHandler()
        {
            var handler = typeof(FlexBase).GetMethod("radioPropertyChangedHandler", BindingFlags.Instance | BindingFlags.NonPublic)!;
            _r.Vendor.Radio.PropertyChanged += (s, e) => handler.Invoke(_r.Rig, new object[] { s!, e, _r.Binding });
        }

        private void BothUp()
        {
            _r.Rig.Transmit = true;
            _r.Rig.TxTune = true;
            Drain();
            Assert.Equal(new[] { "xmit 1", "transmit tune 1" }, Written("xmit 1", "transmit tune 1"));   // control: both are up
        }

        private void AskBothOffs()
        {
            TransmitKillSwitch.DropCarrier(_r.Rig, TransmitKillSwitch.Carrier.Mox);
            TransmitKillSwitch.DropCarrier(_r.Rig, TransmitKillSwitch.Carrier.Tune);
        }

        /// <summary>
        /// The whole road between the two offs: xmit 0 makes FlexLib raise its
        /// Mox report on this thread, the app's handler writes two lines and
        /// raises TransmitChange, and whoever listens to that writes its own.
        /// </summary>
        [Fact]
        public void Both_emergency_offs_go_out_while_the_log_is_stalled_with_the_production_handler_attached()
        {
            AttachTheProductionHandler();
            BothUp();
            Assert.True(_r.Rig.Transmit, "control: the handler is attached and heard the key");
            int heard = 0;
            _r.Rig.TransmitChange += (_, on) =>
            {
                if (on) return;
                heard++;
                Tracing.TraceLine("QueuedCommandTraceTests: a listener to the transmit change writes a line", TraceLevel.Info);
            };
            AskBothOffs();

            string[] offs = WhileTheLogIsStalled(Drain, () => Written("xmit 0", "transmit tune 0"), out bool finished);
            Assert.Equal(new[] { "xmit 0", "transmit tune 0" }, offs);
            Assert.True(finished, "the worker is waiting on the log after its offs");
            Assert.Equal(1, heard);
        }

        /// <summary>
        /// The kill's last step stops this computer's own sources on the thread
        /// that asked for the two offs, under a lock the Mox report takes on the
        /// worker between them. Its lines must not hold that lock on the log.
        /// </summary>
        [Fact]
        public void Both_emergency_offs_go_out_while_the_kills_own_thread_is_disarming_with_the_log_stalled()
        {
            AttachTheProductionHandler();
            BothUp();
            AskBothOffs();
            bool workerFinished = false;
            string[] offs = WhileTheLogIsStalled(() => TransmitKillSwitch.DisarmSources(_r.Rig), () =>
            {
                var worker = new Thread(Drain) { IsBackground = true };
                worker.Start();
                workerFinished = worker.Join(TimeSpan.FromSeconds(2));
                return Written("xmit 0", "transmit tune 0");
            }, out bool disarmed);
            Assert.Equal(new[] { "xmit 0", "transmit tune 0" }, offs);
            Assert.True(workerFinished);
            Assert.True(disarmed, "the disarm is waiting on the log");
        }

        /// <summary>Watch the deferred lines while <paramref name="work"/> runs: those naming <paramref name="line"/>, and whether its writer held <paramref name="gate"/>.</summary>
        private static bool[] LinesUnder(object gate, string line, Action work)
        {
            var held = new List<bool>();
            var were = Tracing.DeferredLineProbeForTests;
            Tracing.DeferredLineProbeForTests = s => { if (s.Contains(line)) { bool h = Monitor.IsEntered(gate); lock (held) held.Add(h); } };
            try { work(); }
            finally { Tracing.DeferredLineProbeForTests = were; }
            lock (held) return held.ToArray();
        }

        private static object GateOf(object of, string field) =>
            of.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(of)!;

        /// <summary>
        /// Codex's probe: a source being armed on another thread holds the VOX
        /// pause gate and writes a line. The Mox report takes that gate on the
        /// worker, between the two offs. The reference cannot be armed under a
        /// tune, so the tune comes up after it.
        /// </summary>
        [Theory]
        [InlineData("tone", "TxToneStart: ")]
        [InlineData("reference", "TxFileStart: ")]
        public void Both_emergency_offs_go_out_while_a_source_is_being_armed_with_the_log_stalled(string source, string line)
        {
            AttachTheProductionHandler();
            _r.Rig.TxFilePlayer.Load(new float[4800], 48000, "a test");
            if (source == "tone") BothUp();
            else { _r.Rig.Transmit = true; Drain(); }
            Assert.True(_r.Rig.Transmit, "control: the handler is attached and heard the key");
            bool armed = false, workerFinished = false;
            string[] offs = Array.Empty<string>();
            bool[] underTheGate = LinesUnder(GateOf(_r.Rig, "_voxPauseGate"), line, () =>
                offs = WhileTheLogIsStalled(
                    () => armed = source == "tone" ? _r.Rig.TxToneStart() : _r.Rig.TxReferenceStartAsync().GetAwaiter().GetResult(), () =>
                    {
                        bool Worker()
                        {
                            var worker = new Thread(Drain) { IsBackground = true };
                            worker.Start();
                            return worker.Join(TimeSpan.FromSeconds(2));
                        }
                        if (source != "tone") { _r.Rig.TxTune = true; Worker(); }
                        Assert.Equal(new[] { "xmit 1", "transmit tune 1" }, Written("xmit 1", "transmit tune 1"));   // control: both are up
                        AskBothOffs();
                        workerFinished = Worker();
                        return Written("xmit 0", "transmit tune 0");
                    }, out _));
            Assert.True(armed, "control: the source was armed");
            Assert.Equal(new[] { "xmit 0", "transmit tune 0" }, offs);
            Assert.True(workerFinished);
            Assert.Equal(new[] { true }, underTheGate);                 // control: that line is written holding the gate
        }

        /// <summary>
        /// FlexLib tells its listeners a traced command was answered while it holds
        /// its list of traced commands, and a tune off that is traced takes that list
        /// to be written. So no listener of ours may wait on the log there: the one
        /// that hears a VOX write's answer, the radio's main handler (a line for every
        /// change, at the detailed level), and the push-to-talk source watch.
        /// </summary>
        [Theory]
        [InlineData("VOX", "VOX write reply: ")]
        [InlineData("main handler", "propertyChanged:Radio:TelnetTraceOutput")]
        [InlineData("source watch", "PttSourceWatch: the radio reports source=")]
        public void An_answer_heard_while_the_log_is_stalled_does_not_keep_both_offs(string listener, string line)
        {
            Tracing.TheSwitch.Level = listener == "main handler" ? TraceLevel.Verbose : TraceLevel.Info;
            if (listener == "main handler") _r.Rig.WireStationHandlers(_r.Vendor.Radio);
            using var watch = listener == "source watch" ? _r.Rig.WatchPttSource() : null;
            BothUp();
            _r.Vendor.Radio.SimpleVOXEnable = true;
            _ = _r.Rig.VoxPauses.Acquire(FlexBase.VoxSetting.SimpleVox);
            Drain();
            int at = _r.Vendor.Transport.Commands.ToList().LastIndexOf("transmit set vox_enable=0");
            Assert.True(at >= 0, "control: the VOX write went out, so its answer is traced");
            int seq = _r.Vendor.Transport.SequenceOf(at);
            var radio = _r.Vendor.Radio;
            if (listener == "source watch")   // a report whose own notice the watch did not hear, so the answer's finds it
                lock (radio.TelnetTraceOutput) radio.TelnetTraceOutput.Add("S0|interlock state=TRANSMITTING source=SW");

            string[] offs = Array.Empty<string>();
            bool readerFinished = false;
            bool[] underTheList = LinesUnder(radio.TelnetTraceResponseSeqNums, line, () =>
                offs = WhileTheLogIsStalled(() => _r.Vendor.ReplyOk(seq), () =>
                {
                    AskBothOffs();
                    var worker = new Thread(Drain) { IsBackground = true };
                    worker.Start();
                    worker.Join(TimeSpan.FromSeconds(2));
                    return Written("xmit 0", "transmit tune 0");
                }, out readerFinished));
            Assert.Equal(new[] { "xmit 0", "transmit tune 0" }, offs);
            Assert.True(readerFinished, "the reader is waiting on the log");
            Assert.Contains(true, underTheList);   // control: the line was written, and with the list held
        }

        /// <summary>The connection changed with a VOX restore owed: said by whoever asks next, holding the gate.</summary>
        [Fact]
        public void A_VOX_restore_owed_on_an_old_connection_is_written_up_without_waiting_on_the_log()
        {
            _r.Vendor.Radio.SimpleVOXEnable = true;
            Assert.NotNull(_r.Rig.VoxPauses.Acquire(FlexBase.VoxSetting.SimpleVox));
            typeof(Flex.Smoothlake.FlexLib.Radio).GetField("_commandCommunication", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(_r.Vendor.Radio, new FakeCommandTransport());
            bool finished = false;
            Assert.Equal(new[] { true }, LinesUnder(GateOf(_r.Rig, "_voxPauseGate"), "restore still owed", () =>
                WhileTheLogIsStalled(() => _ = _r.Rig.VoxPauses, () => 0, out finished)));
            Assert.True(finished, "it is waiting on the log");
        }

        /// <summary>
        /// The VOX owner's own lock is taken inside the VOX pause gate, and by
        /// the worker's own VOX writes: every line it writes there is deferred.
        /// </summary>
        [Theory]
        [InlineData("take")]
        [InlineData("give back")]
        [InlineData("a queued write")]
        [InlineData("a retry")]
        [InlineData("a disconnect")]
        public void The_VOX_owner_never_waits_on_the_log_while_it_holds_its_lock(string road)
        {
            bool on = true, takes = true;
            Action? queued = null;
            var owner = new VoxPauseOwner(_ => on, (_, value, _) => { if (takes) on = value; return takes; },
                road == "a queued write" ? a => { queued = a; return true; } : null);
            VoxPauseOwner.Lease? lease = road == "take" ? null : owner.Acquire(FlexBase.VoxSetting.SimpleVox);
            Assert.Equal(road != "take", lease != null);
            takes = false;                                               // nothing is written from here, and each road says so
            if (road == "a retry") { lease!.Release(); Assert.True(owner.HasWithheld, "control: a restore is owed"); }
            bool finished = false;
            bool[] underTheLock = LinesUnder(GateOf(owner, "_gate"), "VoxPauseOwner: ", () => WhileTheLogIsStalled(() =>
            {
                switch (road)
                {
                    case "take": owner.Acquire(FlexBase.VoxSetting.SimpleVox); break;
                    case "give back": lease!.Release(); break;
                    case "a queued write": queued!(); break;
                    case "a retry": owner.RetryWithheld(); break;
                    default: owner.Disconnect(); break;
                }
            }, () => 0, out finished));
            Assert.True(finished, "it is waiting on the log");
            Assert.Equal(new[] { true }, underTheLock);
        }

        /// <summary>
        /// A stop asked while a key-on's own writer is stalled waits a bounded
        /// time for it, says so, and goes on. Until it goes on, neither off is
        /// even queued.
        /// </summary>
        [Fact]
        public void A_stop_that_waited_out_a_stalled_key_on_queues_both_offs_while_the_log_is_stalled()
        {
            using var letTheWriterGo = new ManualResetEventSlim(false);
            using var atTheBytes = new ManualResetEventSlim(false);
            _r.Vendor.Transport.AdmittedBeforeItsOutcome = text =>
            {
                if (text != "xmit 1") return;
                atTheBytes.Set();
                letTheWriterGo.Wait(TimeSpan.FromSeconds(30));
            };
            _r.Rig.Transmit = true;
            var writer = new Thread(Drain) { IsBackground = true };
            writer.Start();
            try
            {
                Assert.True(atTheBytes.Wait(TimeSpan.FromSeconds(10)), "control: the key-on began and its writer is stalled");
                int queued = WhileTheLogIsStalled(AskBothOffs, () => _r.Rig.q.Count, out bool finished);
                Assert.Equal(1, _r.Rig.ReleasesPastAStalledKeyOn);                                           // control: it did wait the bound out
                Assert.Equal(2, queued);
                Assert.True(finished, "the stop is waiting on the log");
            }
            finally
            {
                letTheWriterGo.Set();
                Assert.True(writer.Join(TimeSpan.FromSeconds(10)));
            }
        }

        /// <summary>A queued command that throws is written up, and what is queued behind it still goes out.</summary>
        [Fact]
        public void An_off_behind_a_command_that_throws_goes_out_while_the_log_is_stalled()
        {
            BothUp();
            Assert.True(_r.Rig.q.Enqueue((FlexBase.FunctionDel)(() => throw new InvalidOperationException("on purpose")), "throws"));
            AskBothOffs();
            var said = new List<string>();
            var were = Tracing.DeferredLineProbeForTests;
            Tracing.DeferredLineProbeForTests = s => { if (s.Contains("on purpose")) lock (said) said.Add(s); };
            try
            {
                string[] offs = WhileTheLogIsStalled(() => { while (_r.Rig.q.Count > 0) _r.Rig.RunQueuedItemOrSayWhyNot(_r.Rig.q.Dequeue()); },
                    () => Written("xmit 0", "transmit tune 0"), out _);
                Assert.Equal(new[] { "xmit 0", "transmit tune 0" }, offs);
            }
            finally { Tracing.DeferredLineProbeForTests = were; }
            Assert.StartsWith("mainLoop exception:on purpose", Assert.Single(said));
        }

        /// <summary>
        /// Our tune's end is written up under the tune's own write lock, by the
        /// radio's reader too, and a stop's tune off waits for that lock.
        /// </summary>
        [Fact]
        public void A_tune_written_up_as_ended_does_not_wait_on_the_log()
        {
            BothUp();
            var forget = typeof(FlexBase).GetMethod("ForgetOurTuneOn", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var written = typeof(FlexBase).GetProperty("OurTuneOnWritten", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Assert.True((bool)written.GetValue(_r.Rig)!, "control: our tune is on the air, so its end is said");
            WhileTheLogIsStalled(() => forget.Invoke(_r.Rig, new object[] { "a test" }), () => 0, out bool finished);
            Assert.True(finished, "it is waiting on the log");
            Assert.False((bool)written.GetValue(_r.Rig)!);
        }

        /// <summary>The scope ends with the item: a line written after it goes straight to the log again.</summary>
        [Fact]
        public void Only_the_workers_own_item_is_deferred()
        {
            var listener = new CollectingListener();
            Trace.Listeners.Add(listener);
            try
            {
                Assert.True(_r.Rig.q.Enqueue((FlexBase.FunctionDel)(() =>
                {
                    Tracing.TraceLine("QueuedCommandTraceTests: inside", TraceLevel.Info);
                    var other = new Thread(() => Tracing.TraceLine("QueuedCommandTraceTests: another thread", TraceLevel.Info));
                    other.Start();
                    other.Join();
                    throw new InvalidOperationException("on purpose");
                }), "an item"));
                _r.Rig.RunQueuedItemOrSayWhyNot(_r.Rig.q.Dequeue());
                Tracing.TraceLine("QueuedCommandTraceTests: after", TraceLevel.Info);
            }
            finally { Trace.Listeners.Remove(listener); }
            Assert.Equal(new[] { "another thread", "after" }, listener.Mine());
        }

        private sealed class CollectingListener : TraceListener
        {
            private readonly List<string> _lines = new();
            public override void Write(string? message) { }
            public override void WriteLine(string? message) { lock (_lines) _lines.Add(message ?? ""); }
            internal string[] Mine()
            {
                const string mark = "QueuedCommandTraceTests: ";
                lock (_lines) return _lines.Where(l => l.Contains(mark)).Select(l => l[(l.IndexOf(mark, StringComparison.Ordinal) + mark.Length)..]).ToArray();
            }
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
