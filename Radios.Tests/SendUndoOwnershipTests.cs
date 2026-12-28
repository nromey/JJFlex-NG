#nullable enable
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using JJTrace;
using Radios.Tests.StationConnect;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1567: a send that fails as it begins undoes what THIS send did, and
    /// nothing else. It lets go of the key it asked for itself, not of whichever
    /// key is the newest, and it stops the recording it started itself, not
    /// whatever now replaces the microphone.
    /// </summary>
    /// <remarks>
    /// The production rigs over a vendored radio on a fake transport that writes
    /// nowhere (<see cref="RigOnVendorRadio"/>), with an error put in at the four
    /// places a send's beginning can fail (<see cref="FaultRig"/>). The queue is
    /// drained by the test through the production dispatch. The operator's own key
    /// is the plain <see cref="FlexBase.Transmit"/> setter, as push to talk's is.
    /// </remarks>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class SendUndoOwnershipTests : IDisposable
    {
        private readonly RadioConfigStaticsScope _scope = new(nameof(SendUndoOwnershipTests));
        private readonly RigOnVendorRadio _r;

        public SendUndoOwnershipTests()
        {
            OutputChannelRecorder.Configure(render: false, record: false);
            _r = new RigOnVendorRadio("1567-0000-0000-0001");
            _r.Rig.q.MainLoop = true;
        }

        public void Dispose()
        {
            _r.Rig.TxFileStop();
            _r.Rig.q.MainLoop = false;
            _r.Dispose();
            _scope.Dispose();
        }

        /// <summary>The production rig of a send, with something happening just before or just after its start and its key.</summary>
        private sealed class FaultRig : IVoiceMessageRig
        {
            private readonly IVoiceMessageRig _inner;
            public FaultRig(IVoiceMessageRig inner) => _inner = inner;
            public Action? BeforeStart, AfterStart, BeforeKey, AfterKey;
            public bool Transmit
            {
                get => _inner.Transmit;
                set
                {
                    if (value) BeforeKey?.Invoke();
                    _inner.Transmit = value;
                    if (value) AfterKey?.Invoke();
                }
            }
            public bool FilePlaying => _inner.FilePlaying;
            public bool FileReachedEnd => _inner.FileReachedEnd;
            public double FileSeconds => _inner.FileSeconds;
            public bool TryFileStart(bool vox)
            {
                BeforeStart?.Invoke();
                bool started = _inner.TryFileStart(vox);
                AfterStart?.Invoke();
                return started;
            }
            public void FileStart() => _inner.FileStart();
            public void FileStartForVox() => _inner.FileStartForVox();
            public void FileStop() => _inner.FileStop();
            public void StopOwnStart() => _inner.StopOwnStart();
            public void LetGoOfOwnKey() => _inner.LetGoOfOwnKey();
            public bool VoxOn => _inner.VoxOn;
        }

        private void Drain()
        {
            while (_r.Rig.q.Count > 0) _r.Rig.RunQueuedItem(_r.Rig.q.Dequeue());
        }

        private string[] Keys() => _r.Vendor.Transport.Commands.Where(c => c.StartsWith("xmit ")).ToArray();

        private static void Fail() => throw new InvalidOperationException("on purpose");

        /// <summary>The operator's own key, from a thread of its own as a key press is, or from this one.</summary>
        private void TheOperatorKeys(bool onThisThread = false)
        {
            if (onThisThread) { _r.Rig.Transmit = true; return; }
            var press = new Thread(() => _r.Rig.Transmit = true) { IsBackground = true };
            press.Start();
            Assert.True(press.Join(TimeSpan.FromSeconds(10)));
        }

        /// <summary>Begin a send that fails: the error that comes out is the one put in, whatever the undoing met.</summary>
        private void AFailingSend(string road, Action<FaultRig> faults)
        {
            var file = new FlexBaseVoiceMessageRig(_r.Rig, new float[48000], 48000, "a send");
            using var owned = road == "box" ? BoxSendOwnedRig.Own(_r.Rig, file, "a test") : null;
            var rig = new FaultRig((IVoiceMessageRig?)owned ?? file);
            faults(rig);
            var error = Assert.Throws<InvalidOperationException>(() => road == "box"
                ? VoiceMessageSend.BeginKeyed(rig, "CQ", 0, new KeyedSendOptions())
                : VoiceMessageSend.Begin(rig, "CQ", 0));
            Assert.Equal("on purpose", error.Message);
        }

        /// <summary>Codex's probe: the operator keys in the gap, and the send fails before asking for a key of its own.</summary>
        [Theory]
        [InlineData("plain", false)]
        [InlineData("plain", true)]
        [InlineData("box", false)]
        [InlineData("box", true)]
        public void A_send_that_fails_before_asking_for_its_key_sends_no_off(string road, bool onThisThread)
        {
            AFailingSend(road, f => f.BeforeKey = () =>
            {
                Assert.True(_r.Rig.TxFilePlaying, "control: the send's recording had started");
                TheOperatorKeys(onThisThread);
                Drain();
                Assert.Equal(new[] { "xmit 1" }, Keys());                    // control: the operator is keyed
                Fail();
            });
            Drain();
            Assert.Equal(new[] { "xmit 1" }, Keys());
            Assert.False(_r.Rig.TxFilePlaying, "the send's own recording is still going out");
        }

        /// <summary>
        /// The send's key was asked for, and the operator's own key is up as well,
        /// pressed before it or after it: the send lets its own go and theirs stays
        /// up until they let it go. <paramref name="written"/>: the send's key had
        /// got as far as the radio before the failure.
        /// </summary>
        [Theory]
        [InlineData("plain", "before", false)]
        [InlineData("plain", "before", true)]
        [InlineData("plain", "after", false)]
        [InlineData("plain", "after", true)]
        [InlineData("box", "before", false)]
        [InlineData("box", "before", true)]
        [InlineData("box", "after", false)]
        [InlineData("box", "after", true)]
        public void A_send_that_fails_after_its_key_leaves_the_operators_key_up(string road, string pressed, bool written)
        {
            FlexBase.OwnKey? operators = null;
            AFailingSend(road, f =>
            {
                if (pressed == "before") f.BeforeKey = () => { TheOperatorKeys(); operators = _r.Rig.LatestOwnKey; Drain(); };
                f.AfterKey = () =>
                {
                    if (written) Drain();
                    if (pressed == "after") TheOperatorKeys();
                    if (written) Drain();
                    Fail();
                };
            });
            Drain();
            Assert.Equal(new[] { "xmit 1" }, Keys());
            Assert.False(_r.Rig.TxFilePlaying, "the send's own recording is still going out");

            _r.Rig.Transmit = false;                                         // control: the operator's release still ends it
            Drain();
            Assert.Equal(new[] { "xmit 1", "xmit 0" }, Keys());
            // The send's key, let go before it ran, never took the operator's
            // carrier over: their release is recorded as the end of THEIR key.
            if (pressed == "before" && !written) Assert.Equal(FlexBase.OwnKey.OffWritten, operators!.State);
        }

        /// <summary>
        /// The send's key was refused before it became a key at all, and the send
        /// fails after that. The last key this thread asked for is the operator's.
        /// </summary>
        [Fact]
        public void A_send_whose_key_was_refused_does_not_let_the_operators_go()
        {
            var file = new FlexBaseVoiceMessageRig(_r.Rig, new float[48000], 48000, "a send");
            var owned = BoxSendOwnedRig.Own(_r.Rig, file, "a test");
            var rig = new FaultRig(owned)
            {
                BeforeKey = () => { owned.Dispose(); TheOperatorKeys(onThisThread: true); Drain(); },   // no kill route now, so the switch refuses the send's key
                AfterKey = Fail,
            };
            Assert.Throws<InvalidOperationException>(() => VoiceMessageSend.BeginKeyed(rig, "CQ", 0, new KeyedSendOptions()));
            Assert.True(owned.KeyRefused, "control: the send's key was refused");
            Drain();
            Assert.Equal(new[] { "xmit 1" }, Keys());
        }

        /// <summary>Let go of between its run and its bytes, the send's key does not go out either, and FlexLib is not left reading keyed.</summary>
        [Fact]
        public void A_sends_key_let_go_at_its_bytes_is_not_written()
        {
            var rig = new FlexBaseVoiceMessageRig(_r.Rig, new float[48000], 48000, "a send") { Transmit = true };
            int asked = 0;
            _r.Vendor.Transport.BeforeTheBytes = c => { if (c == "xmit 1") { asked++; rig.LetGoOfOwnKey(); } };
            Drain();
            Assert.Equal(1, asked);                                          // control: the ON had got that far
            Assert.Empty(Keys());
            Assert.False(_r.Vendor.Radio.Mox);
            _r.Rig.Transmit = false;                                         // and no off is owed for it
            Drain();
            Assert.Empty(Keys());
        }

        /// <summary>
        /// Run the queue while something that listens to FlexLib throws on its "Mox is on",
        /// which FlexLib raises once the bytes are written. The error is the listener's.
        /// </summary>
        private void DrainWhileAMoxListenerThrows()
        {
            int threw = 0;
            void Listener(object? sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName != "Mox" || !_r.Vendor.Radio.Mox) return;
                threw++;
                throw new ApplicationException("a listener");
            }
            _r.Vendor.Radio.PropertyChanged += Listener;
            try { Assert.Equal("a listener", Assert.Throws<ApplicationException>(Drain).Message); }
            finally { _r.Vendor.Radio.PropertyChanged -= Listener; }
            Assert.Equal(1, threw);
        }

        /// <summary>
        /// Codex's probe: the send's ON went out and a listener threw just after it.
        /// The key is up at the radio, so its off is still owed, and still goes once.
        /// </summary>
        [Theory]
        [InlineData("plain")]
        [InlineData("box")]
        public void A_send_whose_key_went_out_as_a_listener_threw_lets_it_go(string road)
        {
            AFailingSend(road, f => f.AfterKey = () =>
            {
                DrainWhileAMoxListenerThrows();
                Assert.Equal(new[] { "xmit 1" }, Keys());                    // control: the ON is at the radio
                Assert.True(_r.Rig.LatestOwnKey!.OwnOnMayBeOut);
                Fail();
            });
            Assert.False(_r.Rig.TxFilePlaying);
            Drain();
            Assert.Equal(new[] { "xmit 1", "xmit 0" }, Keys());

            _r.Rig.Transmit = false;                                         // nothing is owed after it
            Drain();
            Assert.Equal(new[] { "xmit 1", "xmit 0" }, Keys());
        }

        /// <summary>And the other way about: it is the operator's newer key a listener threw on. It is up, so the send's release leaves it, and their own ends it.</summary>
        [Fact]
        public void An_operators_key_a_listener_threw_on_is_not_dropped_by_the_send()
        {
            AFailingSend("plain", f => f.AfterKey = () =>
            {
                Drain();
                _r.Vendor.Radio.Mox = false;                                 // so that FlexLib writes the operator's ON too
                TheOperatorKeys();
                DrainWhileAMoxListenerThrows();
                Fail();
            });
            string[] before = Keys();
            Assert.Equal("xmit 1", before.Last());                           // control: the operator's ON went out last
            Drain();
            Assert.Equal(before, Keys());
            _r.Rig.Transmit = false;
            Drain();
            Assert.Equal(before.Append("xmit 0"), Keys());
        }

        /// <summary>
        /// Codex's probe: the failed send's stop has found its own recording still
        /// playing, and another one is started before it stops. The new one waits
        /// for the stop and then plays on, flowing for VOX when it was started so.
        /// </summary>
        [Theory]
        [InlineData("plain", false)]
        [InlineData("plain", true)]
        [InlineData("box", false)]
        [InlineData("box", true)]
        public void A_recording_started_as_the_sends_own_is_stopped_plays_on(string road, bool vox)
        {
            using var checkOff = new CallsignCheckScope(on: false);
            Thread? starts = null;
            long theirs = 0;
            int stops = 0;
            int failing = Environment.CurrentManagedThreadId;
            bool onWas = Tracing.On;
            var levelWas = Tracing.TheSwitch.Level;
            try
            {
                Tracing.On = true;
                Tracing.TheSwitch.Level = TraceLevel.Info;
                AFailingSend(road, f => f.AfterKey = () =>
                {
                    Tracing.DeferredLineProbeForTests = line =>
                    {
                        if (line != "TxFileStop" || Environment.CurrentManagedThreadId != failing || ++stops != 1) return;
                        starts = new Thread(() =>
                        {
                            _r.Rig.TxFilePlayer.Load(new float[48000], 48000, "another recording");
                            if (vox) _r.Rig.TxFileStartForVox(); else _r.Rig.TxFileStart();
                            theirs = _r.Rig.SendPassStartedOnThisThread;
                        }) { IsBackground = true };
                        starts.Start();
                        starts.Join(TimeSpan.FromMilliseconds(500));         // long enough to start it, unless it has to wait for this stop
                    };
                    Fail();
                });
            }
            finally
            {
                Tracing.DeferredLineProbeForTests = null;
                Tracing.On = onWas;
                Tracing.TheSwitch.Level = levelWas;
            }
            Assert.Equal(1, stops);                                          // control: the stop was under way
            Assert.True(starts!.Join(TimeSpan.FromSeconds(10)));
            Assert.True(theirs != 0 && _r.Rig.TxFilePlayer.IsPass(theirs), "control: the other recording started, and is the latest");
            Assert.True(_r.Rig.TxFilePlaying, "the other recording was stopped");
            Assert.Equal(vox, _r.Rig.TxFileFlowsWhileReceiving);
        }

        /// <summary>A writer that failed after its bytes went out: the send's key may be up at the radio, so its off follows.</summary>
        [Fact]
        public void A_sends_key_whose_writer_failed_is_let_go()
        {
            var rig = new FlexBaseVoiceMessageRig(_r.Rig, new float[48000], 48000, "a send") { Transmit = true };
            _r.Vendor.Transport.FailAfterBytesOf = "xmit 1";
            Drain();
            rig.LetGoOfOwnKey();
            Drain();
            Assert.Equal(new[] { "xmit 1", "xmit 0" }, Keys());
        }

        /// <summary>With no other key about, the send's own is let go: an ON at the radio is followed by its off, and one still waiting never goes out.</summary>
        [Theory]
        [InlineData("plain", false)]
        [InlineData("plain", true)]
        [InlineData("box", false)]
        [InlineData("box", true)]
        public void A_send_that_fails_after_its_key_lets_its_own_go(string road, bool written)
        {
            AFailingSend(road, f => f.AfterKey = () => { if (written) Drain(); Fail(); });
            Drain();
            Assert.Equal(written ? new[] { "xmit 1", "xmit 0" } : Array.Empty<string>(), Keys());
            Assert.False(_r.Rig.TxFilePlaying);

            TheOperatorKeys();                                               // control: a key pressed next goes out
            Drain();
            Assert.Equal("xmit 1", Keys().Last());
        }

        /// <summary>A newer key that never reached the radio holds nothing up, so the send's own is still let go.</summary>
        [Fact]
        public void A_newer_key_that_never_went_out_does_not_keep_the_sends_key_up()
        {
            using var checkOn = new CallsignCheckScope(on: true);
            string call = "N0CALL";
            var sourceWas = FlexBase.MicHoldCallsignSource;
            _r.Rig.Callouts.GetOperatorCallsign = () => call;
            FlexBase.MicHoldCallsignSource = () => call;
            try
            {
                AFailingSend("plain", f => f.AfterKey = () =>
                {
                    Drain();
                    TheOperatorKeys();
                    call = "";                                               // the newer key is refused when it runs
                    FlexBase.NoteTransmitRefusalMayHaveChanged();
                    Fail();
                });
                Drain();
                Assert.True(_r.Rig.LatestOwnKey!.NeverWent, "control: the newer key never went out");
                Assert.Equal(new[] { "xmit 1", "xmit 0" }, Keys());
            }
            finally { FlexBase.MicHoldCallsignSource = sourceWas; }
        }

        private void AnotherSourceIsArmed()
        {
            _r.Rig.TxFilePlayer.Load(new float[48000], 48000, "a reference");
            Assert.True(_r.Rig.TxReferenceStartAsync().GetAwaiter().GetResult());
            Assert.True(_r.Rig.TxReferenceArmed && _r.Rig.TxFilePlaying, "control: the reference is armed");
        }

        /// <summary>
        /// Codex's probe: a reference is armed in the gap, and the send fails before
        /// its own recording starts. And the same once the send's recording has been
        /// replaced by it: the recording going out is no longer the send's.
        /// </summary>
        [Theory]
        [InlineData("plain", false)]
        [InlineData("plain", true)]
        [InlineData("box", false)]
        [InlineData("box", true)]
        public void A_send_that_fails_leaves_another_source_playing(string road, bool afterItsOwn)
        {
            AFailingSend(road, f =>
            {
                if (!afterItsOwn) f.BeforeStart = () => { AnotherSourceIsArmed(); Fail(); };
                else f.AfterKey = () =>
                {
                    Assert.True(_r.Rig.TxFilePlaying, "control: the send's recording had started");
                    _r.Rig.TxFileStop();
                    AnotherSourceIsArmed();
                    Fail();
                };
            });
            Assert.True(_r.Rig.TxFilePlaying, "the reference was stopped");
            Assert.True(_r.Rig.TxReferenceArmed, "the reference was disarmed");
        }

        /// <summary>The recording this send started is stopped when the start fails just after it.</summary>
        [Theory]
        [InlineData("plain")]
        [InlineData("box")]
        public void A_send_that_fails_just_after_its_recording_starts_stops_it(string road)
        {
            AFailingSend(road, f => f.AfterStart = () =>
            {
                Assert.True(_r.Rig.TxFilePlaying, "control: the send's recording had started");
                Fail();
            });
            Assert.False(_r.Rig.TxFilePlaying);
            Drain();
            Assert.Empty(Keys());
        }

        private sealed class RefusingLog : TraceListener
        {
            public int Refused;
            public override void Write(string? message) { }
            public override void WriteLine(string? message)
            {
                if (message == null || !message.Contains("TxFileStart: ")) return;
                Refused++;
                SendUndoOwnershipTests.Fail();
            }
        }

        /// <summary>The start itself throws, after the recording is going out: which recording it began is still known.</summary>
        [Fact]
        public void A_start_that_throws_once_its_recording_plays_is_stopped()
        {
            bool onWas = Tracing.On;
            var levelWas = Tracing.TheSwitch.Level;
            using var log = new RefusingLog();
            Trace.Listeners.Add(log);
            try
            {
                Tracing.On = true;
                Tracing.TheSwitch.Level = TraceLevel.Info;
                AFailingSend("plain", _ => { });
            }
            finally
            {
                Trace.Listeners.Remove(log);
                Tracing.On = onWas;
                Tracing.TheSwitch.Level = levelWas;
            }
            Assert.Equal(1, log.Refused);                                    // control: it was the start's own line, written once it plays
            Assert.False(_r.Rig.TxFilePlaying);
        }
    }
}
