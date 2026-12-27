using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Flex.Smoothlake.FlexLib;
using JJPortaudio;
using Radios;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// NR2 and NNR on transmit, first time (#1536). The microphone opens before
    /// the helper has reported its cost, so it opens at 10 callbacks a second
    /// even where this machine already holds a pass at 50, and at 10 nearly
    /// every one of the helper's answers comes back late. When the cost arrives
    /// the held pass is used on THIS connection, through the automatic try's own
    /// hand-over: never while keyed, and with nothing left to measure.
    /// Windowless: an unconnected FlexBase whose command queue collects, and
    /// fake streams that open no device.
    /// </summary>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class TxHeldPassHandOverTests : IDisposable
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static readonly TxCaptureIdentity Capture = new("", -1, (int)FlexBase.OpusTxSampleRateSetting, 2);

        private sealed class FakeStream : JJAudioStream
        {
            public int Stops, Starts, Closes;
            public bool Produces = true;
            public Action? AfterFirstBuffer;
            private bool _taken, _withdrawn;
            public override bool StopAudio() { Stops++; return true; }
            public override bool StartAudio() { Starts++; return true; }
            public override void Close() { Closes++; }
            public override bool WaitUntilProducing(int timeoutMs)
            {
                AfterFirstBuffer?.Invoke();
                return Produces;
            }
            public override void RequestTakeOver() { if (!_withdrawn) _taken = true; }
            public override bool HasTakenOver => _taken;
            public override void ForceTakeOver() { if (!_withdrawn) _taken = true; }
            public override bool WithdrawTakeOver() { if (_taken) return false; _withdrawn = true; return true; }
            public override bool TakeOverWithdrawn => _withdrawn;
        }

        private readonly string _root = Path.Combine(Path.GetTempPath(), "jjf-1536-" + Guid.NewGuid().ToString("N"));
        private readonly TxCallbackVerdictStore? _storeWas = TxCallbackRate.StoreForTest;
        private readonly long? _costWas = TxCallbackRate.HelperFrameCostP99Nanos;
        private readonly string _program = API.ProgramName;
        private readonly bool _gui = API.IsGUI;
        private readonly Action<string> _sink = Vita.VitaSocket.TraceSink;
        private readonly int _txRate = FlexBase.TxAudioCallbacksPerSecond, _currentRate = TxCallbackRate.CurrentRate;
        private readonly FlexBase _base;
        private readonly FakeStream _running = new();
        private readonly FlexBase.audioChannelData _channel;
        private int _opens;
        private FakeStream? _fresh = new();

        public TxHeldPassHandOverTests()
        {
            Directory.CreateDirectory(_root);
            TxCallbackRate.StoreForTest = new TxCallbackVerdictStore(_root);
            TxCallbackRate.HelperFrameCostP99Nanos = null;                   // the helper has not said hello yet
            FlexBase.TxAudioCallbacksPerSecond = TxCallbackRate.Shipped;
            _base = new(new FlexBase.OpenParms { ProgramName = "JJFlexTests" }) { SuppressSpeech = true };
            _base.q.MainLoop = true;                                          // collect, do not send
            _channel = (FlexBase.audioChannelData)RuntimeHelpers.GetUninitializedObject(typeof(FlexBase.audioChannelData));
            _channel.PortAudioStream = _running; _channel.Started = true;
            Set("opusInputChannel", _channel);
            Set("opusInputAvailable", true);
            Set("_txCallbackRateThisStream", TxCallbackRate.Shipped);
            Set("_txStreamAlreadyJudged", true);
            _base.TxCaptureWorkerForTest = work => work();                    // the worker, inline
            _base.TxCaptureOpenForTest = rate => { _opens++; Assert.Equal(TxCallbackRate.Fast, rate); return _fresh!; };
        }

        public void Dispose()
        {
            try { Keyed(false); _base.Dispose(); }
            finally
            {
                API.ProgramName = _program; API.IsGUI = _gui; Vita.VitaSocket.TraceSink = _sink;
                FlexBase.TxAudioCallbacksPerSecond = _txRate;
                TxCallbackRate.CurrentRate = _currentRate;
                TxCallbackRate.StoreForTest = _storeWas;
                TxCallbackRate.HelperFrameCostP99Nanos = _costWas;
                try { Directory.Delete(_root, true); } catch { }
            }
        }

        private void Set(string name, object? value) => typeof(FlexBase).GetField(name, Any)!.SetValue(_base, value);
        private object? Get(string name) => typeof(FlexBase).GetField(name, Any)!.GetValue(_base);
        private void Keyed(bool on) => Set("_Transmit", on);
        private void Look() => typeof(FlexBase).GetMethod("TxTryStep", Any)!.Invoke(_base, null);
        private static TxCallbackVerdict? Held => TxCallbackRate.StoreForTest!.Find(Capture, TxCallbackRate.Fast);

        private static void Hold(bool passed, int daysOld = 1) => Assert.True(TxCallbackRate.StoreForTest!.Record(new TxCallbackVerdict
        {
            Device = Capture.Device, HostApi = Capture.HostApi, SampleRate = Capture.SampleRate, Channels = Capture.Channels,
            CallbacksPerSecond = TxCallbackRate.Fast, Passed = passed, MeasuredUtc = DateTime.UtcNow.AddDays(-daysOld),
        }));

        [Fact]
        public void The_helpers_cost_arriving_hands_the_running_microphone_over_when_a_pass_is_held()
        {
            Hold(passed: true);
            Look();
            Assert.Equal(0, _opens);                                          // no cost yet: nothing is asked
            TxCallbackRate.HelperFrameCostP99Nanos = 1_000_000;               // the helper says hello
            Look();
            Assert.Equal(1, _opens);
            Assert.Same(_fresh, _channel.PortAudioStream);
            Assert.Equal(TxCallbackRate.Fast, Get("_txCallbackRateThisStream"));
            Assert.Equal(0, _running.Stops);                                  // make before break: never stopped
            Assert.Equal(1, _running.Closes);
            Look();
            Assert.Equal(1, _opens);                                          // once
        }

        [Fact]
        public void Never_while_keyed_and_asked_again_at_the_unkey()
        {
            Hold(passed: true);
            Keyed(true);
            TxCallbackRate.HelperFrameCostP99Nanos = 1_000_000;
            Look(); Look();
            Assert.Equal(0, _opens);
            Assert.Same(_running, _channel.PortAudioStream);
            Keyed(false);
            Look();
            Assert.Equal(1, _opens);
            Assert.Same(_fresh, _channel.PortAudioStream);
        }

        [Fact]
        public void A_key_down_during_the_open_keeps_the_running_microphone_and_it_is_asked_again()
        {
            Hold(passed: true);
            TxCallbackRate.HelperFrameCostP99Nanos = 1_000_000;
            var first = _fresh;
            _base.TxCaptureOpenForTest = _ => { _opens++; if (_opens == 1) Keyed(true); return _opens == 1 ? first! : _fresh!; };
            Look();
            Assert.Same(_running, _channel.PortAudioStream);
            Assert.Equal(1, first!.Closes);
            _fresh = new FakeStream();
            Look();
            Assert.Equal(1, _opens);                                          // still keyed
            Keyed(false);
            Look();
            Assert.Same(_fresh, _channel.PortAudioStream);
        }

        [Fact]
        public void A_handed_over_microphone_is_not_a_try_so_a_microphone_check_does_not_send_it_back()
        {
            Hold(passed: true);
            TxCallbackRate.HelperFrameCostP99Nanos = 1_000_000;
            Look();
            Assert.Same(_fresh, _channel.PortAudioStream);
            Assert.False((bool)Get("_txTryRunning")!);                        // the pass is already held: nothing to measure
            Assert.False((bool)Get("_txTryFallbackDue")!);
            Assert.False((bool)Get("_txStreamAlreadyJudged")!);               // judged as it closes, as one opened at 50 is
        }

        [Fact]
        public void The_control_with_no_pass_it_is_a_try_that_measures()
        {
            TxCallbackRate.HelperFrameCostP99Nanos = 1_000_000;
            Look();
            Assert.Equal(1, _opens);
            Assert.True((bool)Get("_txTryRunning")!);
        }

        [Theory]
        [InlineData(false)]   // would not open beside the running one
        [InlineData(true)]    // opened and delivered nothing
        public void A_hand_over_that_will_not_open_keeps_the_pass_and_is_not_asked_again_this_connection(bool opensSilent)
        {
            Hold(passed: true);
            _fresh = opensSilent ? new FakeStream { Produces = false } : null;
            TxCallbackRate.HelperFrameCostP99Nanos = 1_000_000;
            Look(); Look();
            Assert.Equal(1, _opens);
            Assert.Same(_running, _channel.PortAudioStream);
            Assert.True(Held!.Passed);                                        // the pass still opens the next connection at 50
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_dead_standby_never_replaces_the_healthy_microphone(bool beforeWorkerReturns)
        {
            Hold(passed: true);
            var audio = new Audio();
            var cb = (Audio.StreamCB)typeof(Audio).GetProperty("CBData", Any)!.GetValue(audio)!;
            var fresh = _fresh!;
            typeof(JJAudioStream).GetField("aud", Any)!.SetValue(fresh, audio);
            try
            {
                Action? worker = null;
                _base.TxCaptureWorkerForTest = work => worker = work;
                if (beforeWorkerReturns) fresh.AfterFirstBuffer = () => cb.Died = true;
                TxCallbackRate.HelperFrameCostP99Nanos = 1_000_000;
                Look();
                worker!();
                Assert.Same(_running, _channel.PortAudioStream);
                Assert.Equal(beforeWorkerReturns, fresh.StreamDied);
                if (!beforeWorkerReturns) cb.Died = true;
                _base.TxCaptureWorkerForTest = work => work();
                Look();
                Assert.Same(_running, _channel.PortAudioStream);
                Assert.False(fresh.HasTakenOver);
                Assert.Equal(0, _running.Closes);
                Assert.Equal(1, fresh.Closes);
                Assert.True(Held!.Passed);
            }
            finally { Audio.queues.Remove((int)typeof(Audio).GetField("qKey", Any)!.GetValue(audio)!); }
        }

        /// <summary>
        /// A first try whose standby delivered and then stopped, seen by the
        /// worker or on the loop: it did open alongside, so nothing is recorded
        /// against this device. Still one try per connection.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_standby_that_delivered_and_then_stopped_earns_no_verdict(bool seenByTheWorker)
        {
            var audio = new Audio();
            var cb = (Audio.StreamCB)typeof(Audio).GetProperty("CBData", Any)!.GetValue(audio)!;
            var fresh = _fresh!;
            typeof(JJAudioStream).GetField("aud", Any)!.SetValue(fresh, audio);
            try
            {
                Action? worker = null;
                _base.TxCaptureWorkerForTest = work => worker = work;
                if (seenByTheWorker) fresh.AfterFirstBuffer = () => cb.Died = true;
                TxCallbackRate.HelperFrameCostP99Nanos = 1_000_000;
                Look();
                worker!();
                cb.Died = true;
                _base.TxCaptureWorkerForTest = work => work();
                Look();
                Assert.Null(Held);
                Assert.Same(_running, _channel.PortAudioStream);
                Assert.Equal(0, _running.Closes);
                Assert.Equal(1, fresh.Closes);
                Look();
                Assert.Equal(1, _opens);                                      // once on this connection
            }
            finally { Audio.queues.Remove((int)typeof(Audio).GetField("qKey", Any)!.GetValue(audio)!); }
        }

        [Fact]
        public void A_standby_that_never_delivered_is_still_a_refusal_to_run_beside_the_other()
        {
            _fresh!.Produces = false;
            TxCallbackRate.HelperFrameCostP99Nanos = 1_000_000;
            Look();
            Assert.True(Held!.CannotOpenAlongside);
        }

        [Theory]
        [InlineData("asked")]
        [InlineData("written")]
        [InlineData("release owed")]
        [InlineData("release unconfirmed")]
        [InlineData("check")]
        public void A_software_key_outlives_the_admission_clock(string phase)
        {
            Hold(passed: true);
            var vendor = new StationConnect.VendorRadioFixture("1111-2222-6300-4444");
            _base.theRadio = vendor.Radio;
            var connection = vendor.Radio.CurrentCommandConnection;
            Assert.True(InterlockReports.Watch(vendor.Radio));
            CheckPowerClaim? claim = null;
            try
            {
                var key = new FlexBase.OwnKey(1, askedOn: connection);
                if (phase == "check")
                    claim = new CheckPowerClaim(_base, vendor.Radio, connection, "capture test");
                else
                {
                    typeof(FlexBase).GetMethod("NoteTxKeyDownAdmitted", Any)!.Invoke(_base, null);
                    Set("_latestOwnKey", key);
                    Set("_txKeyAdmittedTick", Environment.TickCount64 - FlexBase.TxKeyAdmissionFreshMs - 1);
                    if (phase != "asked") Assert.True(key.NoteOnWritten(connection));
                    if (phase.StartsWith("release"))
                        typeof(FlexBase).GetMethod("NoteTxKeyUpRequested", Any)!.Invoke(_base, null);
                    if (phase == "release unconfirmed") Assert.True(key.NoteOffWritten(InterlockReports.Sequence));
                }

                TxCallbackRate.HelperFrameCostP99Nanos = 1_000_000;
                Look();
                Assert.Same(_running, _channel.PortAudioStream);
                Assert.Equal(0, _opens);
                if (claim != null) claim.Close();
                else if (phase == "asked") Assert.True(key.NoteNeverWent());
                else
                {
                    if (phase != "release unconfirmed") Assert.True(key.NoteOffWritten(InterlockReports.Sequence));
                    vendor.Status("interlock state=READY");
                }
                Look();
                Assert.Same(_fresh, _channel.PortAudioStream);
            }
            finally
            {
                if (claim?.IsOpen == true) claim.Close();
                _base.theRadio = null;
            }
        }

        [Fact]
        public void A_held_failure_is_still_never_tried_and_a_dear_helper_changes_nothing()
        {
            Hold(passed: false);
            TxCallbackRate.HelperFrameCostP99Nanos = 1_000_000;
            Look();
            Assert.Equal(0, _opens);
            Hold(passed: true);
            TxCallbackRate.HelperFrameCostP99Nanos = TxCallbackRate.CostBudgetNanos;
            Look();
            Assert.Equal(0, _opens);
        }
    }
}
