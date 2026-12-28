#define CWMonitor
using System;
using System.Reflection;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using JJPortaudio;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// FlexBase, remote audio, with Opus profile and buffering and the TX test tone.
    /// </summary>
    /// <remarks>
    /// Moved unchanged from FlexBase.cs on 2026-10-19 by the Barefoot Balun split
    /// (branch refactor/flexbase-partials): whole regions, no member edited.
    /// </remarks>
    public partial class FlexBase
    {
        private volatile bool _localReceiveMutedForTakePlayback;
        /// <summary>Suppress only decoded live receive sound on this computer during local take playback.</summary>
        public bool LocalReceiveMutedForTakePlayback
        {
            get => _localReceiveMutedForTakePlayback;
            set => _localReceiveMutedForTakePlayback = value;
        }
        // region remote audio
        #region RemoteAudio
        // Note that here input and output refer to input and output from the rig.
        private JJPortaudio.Devices audioSystem;
        private JJPortaudio.Devices.Device remoteInputDevice, remoteOutputDevice;

        /// <summary>
        /// The rate the radio's own audio is decoded at. Fixed, and separate
        /// from the transmit rate below on purpose: this end of the link is
        /// the radio's to set, and an Opus decoder happily decodes any
        /// bitstream to whatever output rate it was built with.
        /// </summary>
        private const uint opusRxSampleRate = 48000;

        /// <summary>
        /// The sample rate the transmit encoder is built at, in hertz.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Track E, 2026-08-16 (#57, bandwidth adaptation). This was a
        /// hardcoded 48000 shared by both directions. Lowering it is the
        /// fallback for a link that cannot carry the full-rate stream — the
        /// frame duration stays 10 ms at every Opus rate, so the radio still
        /// receives the 100 frames a second it expects, and an Opus packet
        /// carries its own rate in the bitstream for the radio's decoder to
        /// follow.
        /// </para>
        /// <para>
        /// <b>It is a request, not a command.</b> The device gets the last word:
        /// <c>Audio.Open</c> settles the rate against the hardware before the
        /// encoder is built, so a 24 kHz request on a device that only does
        /// 48 kHz opens at 48 kHz and the encoder follows the stream, not the
        /// setting. In practice that means the lower rates bite under MME,
        /// which converts, and are usually refused under WASAPI, which does
        /// not. That is the same host-API trade as everything else in this
        /// track, which is why the setting lives next to the audio system in
        /// the Audio Devices dialog rather than off on its own.
        /// </para>
        /// <para>
        /// App-level state, like the PC output volume above: it describes this
        /// computer's link to the radio, not the rig, so it is a static backed
        /// by AudioOutputConfig and is in place before any radio connects.
        /// </para>
        /// </remarks>
        public const uint OpusTxSampleRateDefault = 48000;
        private static uint _opusTxSampleRate = OpusTxSampleRateDefault;

        /// <summary>
        /// The persisted transmit-rate setting. Anything that is not a rate
        /// Opus can encode is refused and the default kept — silently encoding
        /// at a rate the codec has no mode for is the exact defect the rate
        /// negotiation work exists to prevent.
        /// </summary>
        public static uint OpusTxSampleRateSetting
        {
            get { return _opusTxSampleRate; }
            set
            {
                if (!JJPortaudio.JJAudioStream.IsOpusRate(value))
                {
                    Tracing.TraceLine("FlexBase.OpusTxSampleRateSetting: " + value
                        + " Hz is not a rate Opus can encode; keeping "
                        + _opusTxSampleRate + " Hz", TraceLevel.Error);
                    return;
                }
                _opusTxSampleRate = value;
            }
        }

        #region Opus profile and buffering (Sprint 43 Track J, #460 / #462)
        // Everything below is PLUMBING. Every default reproduces the shipped
        // behaviour exactly, and nothing in the application sets any of it yet.
        // That is deliberate: the honest-tx-audio arc established that our wire
        // bytes are indistinguishable from a working client's, on three
        // independent witnesses, and changing an encode parameter casually
        // would undo that with no way to attribute the regression afterwards.
        // These exist so the change can be made ONE knob at a time, each
        // independently measurable.

        private static OpusEncodeProfile _opusTxEncodeProfile = OpusEncodeProfile.Shipped;

        /// <summary>
        /// The Opus encoder settings the transmit stream is built with:
        /// channels, bitrate, encoder bandwidth and frame duration.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>There is no receive counterpart, and that asymmetry is the
        /// finding rather than a gap (#460).</b> All four of these are
        /// properties of an ENCODE. On receive the radio encodes and we decode,
        /// an Opus packet carries its own channel count, bandwidth and frame
        /// size in the TOC byte, and FlexLib offers nothing to ask the radio
        /// for a leaner stream — <c>RequestRXRemoteAudioStream</c> takes one
        /// boolean, compressed or not. So the receive side's only levers are
        /// the decode rate and <see cref="RxAudioCallbacksPerSecond"/>.
        /// </para>
        /// <para>
        /// <b>The width knob is the one to reach for first on transmit.</b>
        /// SuperWideband is 12 kHz of audio bandwidth, and it then meets an SSB
        /// transmit filter at 2.7 to 3 kHz: bits are being spent on audio the
        /// far end is guaranteed to discard. Receive can legitimately want the
        /// width; transmit into an SSB filter cannot use it.
        /// </para>
        /// </remarks>
        public static OpusEncodeProfile OpusTxEncodeProfile
        {
            get { return _opusTxEncodeProfile; }
            set
            {
                if (value == null)
                {
                    Tracing.TraceLine("FlexBase.OpusTxEncodeProfile: refusing null;"
                        + " keeping " + _opusTxEncodeProfile.Describe(), TraceLevel.Error);
                    return;
                }
                Tracing.TraceLine("FlexBase.OpusTxEncodeProfile: " + value.Describe(),
                    TraceLevel.Info);
                _opusTxEncodeProfile = value;
            }
        }

        private static int _txAudioCallbacksPerSecond = JJPortaudio.AudioBuffering.DefaultCallbacksPerSecond;
        // #473: still ten unless JJFLEX_RX_CALLBACKS_PER_SEC says otherwise for
        // this launch. The shipped default does NOT change — see
        // AudioBuffering.RxCallbackRateEnvironmentVariable for why the argument
        // for halving it is sound and the evidence for it does not exist — but
        // measuring 50 ms or 20 ms against 100 ms must not need a rebuild, least
        // of all on a tester's machine.
        private static int _rxAudioCallbacksPerSecond =
            JJPortaudio.AudioBuffering.ConfiguredRxCallbacksPerSecond();

        /// <summary>
        /// Callbacks per second on the transmit capture stream. Ten is a 100 ms
        /// buffer and is what has always shipped.
        /// </summary>
        /// <remarks>
        /// <b>This is the dominant latency term, and until now it was a default
        /// argument no caller had ever passed (#462).</b> Ten callbacks a second
        /// wraps a 100 ms buffer around 10 ms Opus frames — an order of
        /// magnitude more delay than the codec itself contributes, and codec
        /// delay is what discussions of latency usually reach for. Raising this
        /// lowers latency and lowers the tolerance for PC scheduling jitter;
        /// they are the same trade seen from two ends.
        /// </remarks>
        public static int TxAudioCallbacksPerSecond
        {
            get { return _txAudioCallbacksPerSecond; }
            set
            {
                _txAudioCallbacksPerSecond = ValidateCallbackRate(value, "transmit",
                    _txAudioCallbacksPerSecond, OpusTxEncodeProfile.FrameDuration);
            }
        }

        /// <summary>
        /// Callbacks per second on the receive playback stream. Ten is a 100 ms
        /// buffer and is what has always shipped.
        /// </summary>
        /// <remarks>
        /// <b>Separate from the transmit figure on purpose, because the two
        /// fail differently.</b> The playback callback must find a whole
        /// buffer's worth of decoded audio queued at the instant it runs, and
        /// fills the rest with silence when it does not. At 100 ms that is ten
        /// consecutive 10 ms packets that all have to have arrived, and one
        /// late packet costs 100 ms of silence rather than 10. Nothing primes
        /// the queue before playback starts, so the reserve it runs on is
        /// whatever the first moments happened to leave there.
        /// </remarks>
        public static int RxAudioCallbacksPerSecond
        {
            get { return _rxAudioCallbacksPerSecond; }
            set
            {
                // The RADIO's frame duration bounds this one, not ours — see
                // the receive stream's open. Hence the shipped profile here.
                _rxAudioCallbacksPerSecond = ValidateCallbackRate(value, "receive",
                    _rxAudioCallbacksPerSecond, OpusEncodeProfile.Shipped.FrameDuration);
            }
        }

        /// <summary>
        /// Refuse a callback rate that cannot hold one whole Opus frame, or one
        /// below one callback a second. <c>Audio.Open</c> refuses too — this is
        /// the early, nameable refusal, not the only one.
        /// </summary>
        private int _txCallbackRateThisStream;

        /// <summary>
        /// Sprint 49 Track H, item D: pick the transmit capture's callback rate
        /// for the stream about to open, from the bench's override or this
        /// machine's own two measurements (<see cref="TxCallbackRate.Decide"/>),
        /// and say in the trace which and why.
        /// </summary>
        private void ChooseTxCallbackRate()
        {
            // A new stream is about to open: nothing about it is partial yet.
            _txStreamPartialRun = false;
            _txStreamPartialReason = "";
            _txStreamAlreadyJudged = false;
            try
            {
                var capture = ExpectedTxCapture(OpusTxSampleRateSetting);
                var verdict = TxCallbackRate.Store?.Find(capture, TxCallbackRate.Fast);
                var decision = TxCallbackRate.Decide(JJPortaudio.AudioBuffering.ConfiguredTxCallbacksPerSecond(),
                    TxCallbackRate.HelperFrameCostP99Nanos, verdict, DateTime.UtcNow);
                TxAudioCallbacksPerSecond = decision.CallbacksPerSecond;
                _txCallbackRateThisStream = TxAudioCallbacksPerSecond;
                TxCallbackRate.CurrentCapture = capture;
                TxCallbackRate.CurrentRate = _txCallbackRateThisStream;
                Tracing.TraceLine("remoteAudioProc: transmit capture at " + TxAudioCallbacksPerSecond
                    + " callbacks a second: " + decision.Reason, TraceLevel.Info);
            }
            catch (Exception ex)
            {
                _txCallbackRateThisStream = TxAudioCallbacksPerSecond;
                Tracing.TraceLine("remoteAudioProc: transmit callback rate kept at " + TxAudioCallbacksPerSecond
                    + ": " + ex.Message, TraceLevel.Error);
            }
        }

        /// <summary>
        /// Sprint 49 Track H, item D: a capture stream that ran faster than the
        /// shipped rate is judged as it closes, from PortAudio's own dropout
        /// flags over the whole run, and the verdict kept for this machine and
        /// device. The machine's next connect decides from it.
        /// </summary>
        /// <summary>
        /// The capture the transmit stream will open as (repair round 1, R7):
        /// the device, its host API, the requested rate, and mono or stereo. If
        /// the device refuses the rate, the judged stream's identity differs and
        /// no verdict matches, which falls back to the shipped rate.
        /// </summary>
        private TxCaptureIdentity ExpectedTxCapture(uint rate) => new(remoteInputDevice?.Name ?? "",
            remoteInputDevice?.hostApiTypeId ?? -1, (int)rate, remoteInputDevice?.maxInputChannels == 1 ? 1 : 2);

        private void JudgeTxCallbackRate(JJPortaudio.JJAudioStream stream)
        {
            // The automatic try (S13) already judged this stream and said so in
            // its one line; it is not judged twice.
            if (_txStreamAlreadyJudged) return;
            try
            {
                var (callbacks, overflows, underflows) = stream.InputDropouts;
                if (_txTryRunning)
                {
                    // The connection ended while an automatic try was running:
                    // this close is the try's end, and its judgement below is the
                    // try's verdict (or none, under twenty seconds).
                    _txTryRunning = false;
                    Tracing.TraceLine("TxCallbackRate: automatic try at " + TxCallbackRate.Fast
                        + " a second ended with the stream after " + callbacks + " callbacks; judged as it closes",
                        TraceLevel.Info);
                }
                var capture = new TxCaptureIdentity(remoteInputDevice?.Name ?? "", remoteInputDevice?.hostApiTypeId ?? -1,
                    (int)stream.SampleRate, stream.Channels == 1 ? 1 : 2);
                // A run that died part way, or shared the device during an
                // automatic try, earns no verdict either way (rulings round; see
                // TxCallbackRate.Judge). Traced, so its absence is explained.
                bool partial = _txStreamPartialRun;
                var verdict = TxCallbackRate.Judge(capture, _txCallbackRateThisStream,
                    callbacks, overflows, underflows, DateTime.UtcNow, partial);
                if (partial && _txCallbackRateThisStream != TxCallbackRate.Shipped)
                    Tracing.TraceLine("remoteAudioProc: transmit capture at " + _txCallbackRateThisStream
                        + " callbacks a second closed after a partial run (" + _txStreamPartialReason
                        + "); no verdict either way, whatever was held stays", TraceLevel.Info);
                if (verdict == null) return;
                var store = TxCallbackRate.Store;
                bool kept = store != null && store.Record(verdict);
                Tracing.TraceLine("remoteAudioProc: transmit capture at " + verdict.CallbacksPerSecond
                    + " callbacks a second " + (verdict.Passed ? "held" : "dropped audio") + " over "
                    + callbacks + " callbacks (" + overflows + " input overflows, " + underflows
                    + " underflows); " + (kept ? "kept for this machine"
                        : "NOT kept: the verdict could not be saved, so the next connect will not know it"),
                    verdict.Passed && kept ? TraceLevel.Info : TraceLevel.Error);
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("remoteAudioProc: the transmit callback dropout check was not recorded: "
                    + ex.Message, TraceLevel.Error);
            }
        }

        private static int ValidateCallbackRate(int value, string direction, int current,
            POpusCodec.Enums.Delay frameDuration)
        {
            double ceiling = JJPortaudio.AudioBuffering.PacketsPerSecond(frameDuration);
            if (value < 1 || value > ceiling)
            {
                Tracing.TraceLine("FlexBase." + direction + " audio callbacks/second: " + value
                    + " is outside 1 to " + ceiling.ToString("F0")
                    + " (a buffer must hold at least one whole Opus frame); keeping "
                    + current, TraceLevel.Error);
                return current;
            }
            return value;
        }
        #endregion

        /// <summary>
        /// Resolve one end of the PC-audio path, speaking whenever the answer is
        /// not the one the operator configured.
        /// </summary>
        /// <param name="type">input (computer microphone) or output (radio audio playback)</param>
        /// <param name="role">word for this end, used in speech: "microphone" / "playback"</param>
        /// <returns>a usable device, or null when nothing can be used.</returns>
        /// <remarks>
        /// QB Track B, 2026-08-07. Three outcomes, each audible except the one
        /// that means nothing changed:
        ///   - saved device present  → silent. A re-plug into a different USB
        ///     port still resolves here, because identity is name plus host API,
        ///     never the PortAudio index.
        ///   - saved device missing, or never configured → adopt the system
        ///     default, say so, keep going. Blocking the connect would punish the
        ///     ordinary "docked laptop left the USB hub" case.
        ///   - no device at all → say so and stop. The old code left only a trace
        ///     line here, which is how a dead audio path came to look like a
        ///     radio problem.
        /// </remarks>
        private JJPortaudio.Devices.Device ResolveAudioDevice(
            JJPortaudio.Devices.DeviceTypes type, string role)
        {
            var dev = audioSystem.GetConfiguredDevice(type);
            if (dev != null) return dev;

            bool wasConfigured = audioSystem.IsSavedDeviceMissing(type, out string savedName);

            var fallback = audioSystem.AdoptSystemDefault(type);
            if (fallback == null)
            {
                Tracing.TraceLine("ResolveAudioDevice:" + type + " no device available", TraceLevel.Error);
                ScreenReaderOutput.Speak(
                    Lexicon.Get("audio.device.no_usable", ("role", role)),
                    VerbosityLevel.Critical, true);
                return null;
            }

            Tracing.TraceLine("ResolveAudioDevice:" + type + " fell back to system default "
                + fallback.Name, TraceLevel.Error);
            ScreenReaderOutput.Speak(
                (wasConfigured ? Lexicon.Get("audio.device.saved_missing_fallback",
                    ("role", role), ("savedName", savedName), ("fallbackName", fallback.Name)) : Lexicon.Get("audio.device.none_chosen_fallback",
                    ("role", role), ("savedName", savedName), ("fallbackName", fallback.Name))),
                VerbosityLevel.Critical, true);
            return fallback;
        }

        // internal (not private) so Radios.Tests can pin the constructor
        // refusals below without needing a live FlexLib stream.
        internal class audioChannelData
        {
            public string Name;
            private object radioStream; // the radio's stream
            // OpusStream for output
            public RXRemoteAudioStream OpusChannel
            {
                get { return (RXRemoteAudioStream)radioStream; }
                set { radioStream = value; }
            }
            // opus input
            public TXRemoteAudioStream TXOpusChannel
            {
                get { return (TXRemoteAudioStream)radioStream; }
                set { radioStream = value; }
            }
            public bool IsOpus;
            public bool IsInput;
            public JJAudioStream PortAudioStream;
            public bool Started;
            public bool JustStarted; // used by opus to ignore initial data after start

            // audioChannel for Opus output
            public audioChannelData(RXRemoteAudioStream stream, string name)
            {
                // #419: a null here is a programming error in the CALLER —
                // it means somebody waited for a stream, the wait ended for a
                // reason other than arrival, and they constructed the channel
                // anyway. Build 4.1.16.1760 crashed the whole process on the
                // next line's field assignment; a named refusal at least says
                // whose mistake it was.
                if (stream == null) throw new ArgumentNullException(nameof(stream),
                    "audioChannelData: the receive stream never arrived — the caller must "
                    + "check what its wait actually produced before building the channel");
                stream.IsCompressed = true;
                OpusChannel = stream;
                Name = name;
                IsOpus = true;
                IsInput = false;
            }
            // audioChannel for Opus input
            public audioChannelData(TXRemoteAudioStream stream, string name)
            {
                if (stream == null) throw new ArgumentNullException(nameof(stream),
                    "audioChannelData: the transmit stream never arrived — the caller must "
                    + "check what its wait actually produced before building the channel");
                TXOpusChannel = stream;
                Name = name;
                IsOpus = true;
                IsInput = true;
            }
        }
        private audioChannelData opusOutputChannel;

        /// <summary>The receive device rate, available only while computer receive audio runs.</summary>
        public uint ReceiveAudioSampleRate => opusOutputChannel?.PortAudioStream?.SampleRate ?? 0;
        public bool ReceiveAudioRunning => opusOutputChannel?.Started == true;
        private audioChannelData opusInputChannel;
        // False when the microphone stream failed to open. Without it every
        // key-up re-attempts a start that cannot succeed and waits a second for
        // the answer, on the remote-audio thread.
        private bool opusInputAvailable = false;
#if CWMonitor
        private Morse CWMon = null;
        private bool useCWMon { get { return (CWMon != null); } }
#endif

        // for Opus output
        private RXRemoteAudioStream rxStream = null;
        private void opusOutputStreamAddedHandler(RXRemoteAudioStream stream)
        {
            if (!myClient(stream.ClientHandle))
            {
                Tracing.TraceLine("opusOutputStreamAddedHandler:not mine", TraceLevel.Info);
            }
            else
            {
                Tracing.TraceLine("opusOutputStreamAddedHandler:mine", TraceLevel.Info);
                rxStream = stream;
            }
        }

        private TXRemoteAudioStream txStream = null;
        private void opusInputStreamAddedHandler(TXRemoteAudioStream stream)
        {
            Tracing.TraceLine("opusInputStreamAddedHandler:" + stream.ClientHandle + ' ' + stream.StreamID.ToString(), TraceLevel.Info);
            // Sprint 33 Track G: record what the radio agreed to, in its own
            // words. We encode Opus unconditionally, so a stream the radio did
            // not open as opus means every packet we send is being read as raw
            // PCM at the far end — silent transmit with no other symptom. That
            // was a two-day suspect precisely because nothing ever printed this
            // line; it is cheap, it runs once per stream, and it turns an
            // assumption about a radio-side default into an observation.
            Tracing.TraceLine("opusInputStreamAddedHandler:radio opened the TX stream with compression="
                + (stream.CompressionSetting ?? "(the radio sent no compression key)")
                + ", status line was \"" + (stream.LastStatusLine ?? "") + "\"",
                stream.IsCompressed ? TraceLevel.Info : TraceLevel.Error);
            if (!stream.IsCompressed)
            {
                Tracing.TraceLine("opusInputStreamAddedHandler:the radio did NOT open this stream as opus,"
                    + " but every transmit packet we send is Opus — expect silent transmit",
                    TraceLevel.Error);
            }
            txStream = stream;
        }

        /// <summary>
        /// What the radio said when it opened our transmit audio stream — its
        /// own word, unparsed. Empty when no stream is open.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>This was already being observed and only ever written to a trace
        /// file.</b> Sprint 33 Track G added the observation because the
        /// alternative had cost two days: we encode Opus unconditionally, so a
        /// stream the radio opened as anything else means every packet we send
        /// is read as raw PCM at the far end — silent transmit with no other
        /// symptom, no error, and every setting on both sides looking correct.
        /// </para>
        /// <para>
        /// It is exposed here so the transmit chain analyzer can read it.
        /// Stage 7 of <c>tx-chain-rules.txt</c> was marked
        /// <c>not-observable</c> with the words "the radio's answer is held
        /// privately inside the app and is not published anywhere a check can
        /// read it" — true when written, and untrue from the moment Track G
        /// landed. An operator with silent transmit was being told the tool
        /// could not look at the very thing most likely to be wrong.
        /// </para>
        /// </remarks>
        public string TxStreamCompression
        {
            get
            {
                try { return txStream?.CompressionSetting ?? ""; }
                catch { return ""; }
            }
        }

        /// <summary>
        /// Whether the radio opened our transmit stream as Opus. Null when no
        /// transmit stream is open, which is a different answer from "no" and
        /// must stay distinguishable: no stream is a stage-6 problem, a stream
        /// opened uncompressed is a stage-7 problem, and sending an operator
        /// after the wrong one costs them the afternoon.
        /// </summary>
        public bool? TxStreamIsOpus
        {
            get
            {
                try { return txStream == null ? (bool?)null : txStream.IsCompressed; }
                catch { return null; }
            }
        }

        /// <summary>The radio's raw status line for the transmit stream, kept
        /// for the evidence block: a reader at Flex who distrusts our
        /// interpretation can read what their own radio actually said.</summary>
        public string TxStreamStatusLine
        {
            get
            {
                try { return txStream?.LastStatusLine ?? ""; }
                catch { return ""; }
            }
        }

        private Thread remoteAudioThread = null;
        private bool stopRemoteAudio;

        // ── Which PC-audio run is the current one ──
        //
        // An audio thread can outlive its own run: stopRemoteAudioThread
        // ABANDONS the thread when its ten-second join fails, the PCAudio
        // setter returns, and a later switch back to PC audio starts another
        // one. The abandoned thread is still alive and still has its teardown
        // to finish, so anything that teardown writes to the RADIO can land
        // underneath a newer run. Each run is given a number here and carries
        // it as a parameter, so no field can move under it.
        private long _remoteAudioRun;

        // ── A run abandoned by its stop is waited for, whole (Sprint 49 Track H2
        // split, repair 1, Codex's P2 against 828e1a0e) ──
        //
        // When stopRemoteAudioThread's ten-second join fails, the abandoned run
        // is still alive and still has its teardown to do: stream stops and
        // closes, the six-second courtesy wait for its microphone workers, and
        // its audio server's end. A run started after it used to reset the
        // shared audio fields (the channels, the stop flag, the recovery state)
        // and reach Audio.Initialize while that teardown was still running, and
        // the old run's late Audio.Terminate then ended the NEW server.
        //
        // Now the abandoned thread is remembered here. The next run waits for it
        // to end, at the very top of remoteAudioProc, before it touches anything
        // shared, for at most RemoteRunAdmissionMs; if it is still alive then,
        // the new run refuses, says the same sentence as a refused audio server
        // (it is the same condition one level up), and ends without touching
        // anything. An abandoned run also sees itself stopped the moment a newer
        // run is started (RemoteRunStopping), even though starting the newer run
        // clears the shared stop flag, so it leaves its loop and its waits and
        // reaches its teardown rather than carrying on as if it were current.
        // Its server ends only through its own generation (Audio.Terminate).
        private System.Threading.Thread _abandonedRemoteAudioThread;

        // ── The run that owns the receive stream (#1229 repair 2) ──
        //
        // The run AdmitRemoteAudioRun last admitted. Admission is single: a run
        // started while an abandoned one is still alive waits in admission (or
        // is refused) and touches nothing shared, so the admitted run owns
        // opusOutputChannel until it exits, even after a newer run has been
        // REQUESTED. _remoteAudioRun is the newest requested run; it moves the
        // moment a successor starts waiting, which is why it cannot say whose
        // stream this is. Its own feed-end accounting is keyed here instead.
        private long _admittedRemoteAudioRun;

        /// <summary>
        /// How long a run waits for an abandoned earlier run to end before it
        /// refuses. Below stopRemoteAudioThread's ten-second join, so a PC audio
        /// switch-off during the wait never abandons the waiting run too; long
        /// enough for the old run's six-second worker courtesy wait and its
        /// server's one-second end. A field so the windowless tests can shorten it.
        /// </summary>
        internal static int RemoteRunAdmissionMs = 8000;

        /// <summary>Whether run <paramref name="run"/> must stop: told to, or no longer the current run.</summary>
        private bool RemoteRunStopping(long run) =>
            stopRemoteAudio || run != Interlocked.Read(ref _remoteAudioRun);

        /// <summary>
        /// The first thing a run does: wait for an abandoned earlier run to end.
        /// True when there is none, or it ended within
        /// <see cref="RemoteRunAdmissionMs"/>. False when this run was stopped
        /// while it waited (nothing said: the operator turned it off), or the
        /// earlier run is still alive at the bound (said once). Touches nothing
        /// shared but the remembered thread.
        /// </summary>
        internal bool AdmitRemoteAudioRun(long run)
        {
            var earlier = Volatile.Read(ref _abandonedRemoteAudioThread);
            if (earlier == null) { Interlocked.Exchange(ref _admittedRemoteAudioRun, run); return true; }
            long until = Environment.TickCount64 + Math.Max(0, RemoteRunAdmissionMs);
            while (earlier.IsAlive)
            {
                if (RemoteRunStopping(run))
                {
                    Tracing.TraceLine("remoteAudioProc: run " + run + " was stopped while it waited for an abandoned"
                        + " earlier run to end; it began nothing", TraceLevel.Info);
                    return false;
                }
                long left = until - Environment.TickCount64;
                if (left <= 0)
                {
                    Tracing.TraceLine("remoteAudioProc: run " + run + " REFUSED. An abandoned earlier PC audio run is"
                        + " still running " + RemoteRunAdmissionMs + " ms later, so this one does not reset its audio"
                        + " state or start an audio server beside it; nothing was touched", TraceLevel.Error);
                    SayPreviousPcAudioStillEnding();
                    return false;
                }
                earlier.Join((int)Math.Min(left, 50));
            }
            Interlocked.CompareExchange(ref _abandonedRemoteAudioThread, null, earlier);
            Interlocked.Exchange(ref _admittedRemoteAudioRun, run);
            Tracing.TraceLine("remoteAudioProc: the abandoned earlier PC audio run has ended; run " + run + " begins",
                TraceLevel.Warning);
            return true;
        }

        /// <summary>The refused start's one sentence (placeholder), for both refusals: an abandoned run, and an audio server, still ending.</summary>
        private void SayPreviousPcAudioStillEnding()
        {
            if (!SuppressSpeech) ScreenReaderOutput.Speak(Lexicon.Get("audio.pc_audio.previous_still_ending"),
                Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical, subject: Speech.SpeechSubject.PcAudio);
        }

        // ── What the remote-audio loop waits on (#1156) ──
        //
        // Each run makes its own wake in a LOCAL and publishes it here so the
        // signallers that are not the loop (noteRadioMox, stopRemoteAudioThread,
        // the tone and file engage and release) can reach it. A run clears this
        // field only if it still holds that run's own wake, and disposes only
        // its own local, so an abandoned earlier run can never null or dispose
        // the current run's wake. The same discipline as _remoteAudioRun.
        private RemoteAudioWake _remoteAudioWake;

        /// <summary>Wake the current run's loop, if one is running. Never throws.</summary>
        private void SignalRemoteAudioWake() => Volatile.Read(ref _remoteAudioWake)?.Signal();

        /// <summary>
        /// Why a finishing PC-audio run must NOT give the shack speaker back,
        /// or null when it may. Pure, so the interleaving that matters can be
        /// tested without a radio, a thread or any audio hardware.
        /// </summary>
        /// <remarks>
        /// The run identity is asked FIRST. A superseded run is refused for
        /// being superseded — its connection checks all pass, which is exactly
        /// why the connection alone was never enough: a newer run mutes the
        /// speaker on purpose, and an old thread waking up under it would
        /// unmute the speaker the operator is listening past. Abandoning with
        /// no successor is not superseded, and that run does give the speaker
        /// back, because nobody else owns it.
        /// </remarks>
        internal static string ShackSpeakerRestoreRefusal(
            long myRun, long currentRun, bool radioPresent, bool connected, bool disconnecting)
        {
            if (myRun != currentRun)
            {
                return "audio run " + myRun + " finished after run " + currentRun
                    + " started; the speaker belongs to the newer run, which muted it on purpose";
            }
            if (!radioPresent || !connected || disconnecting)
            {
                return "the connection is closing, and a command sent into a closing transport goes nowhere";
            }
            return null;
        }

        /// <summary>The run that muted the shack speaker, and on which radio; null when no run changed it.</summary>
        private sealed class SpeakerMute
        {
            /// <param name="choicesAtMute">The speaker reports on the run's connection, read BEFORE its write.</param>
            public SpeakerMute(long run, Radio radio, object connection, long choicesAtMute)
            { Run = run; Radio = radio; Connection = connection; ChoicesAtMute = choicesAtMute; }
            public long Run { get; }
            public Radio Radio { get; }
            public object Connection { get; }
            public long ChoicesAtMute { get; }
            /// <summary>
            /// Another station has set the speaker since this run muted it (round
            /// four, S1): the radio does not echo THIS property's write to its
            /// writer (measured on the 8600 over LAN, 2026-11-06,
            /// muteechoprobe.log; it does echo a mic input write), so any report
            /// since is someone else's, and the mute is theirs now.
            /// </summary>
            public bool ChoiceReportedSince =>
                InterlockReports.SpeakerChoicesReported(Connection as CommandConnection) != ChoicesAtMute;
        }

        /// <summary>What the current run's start changed on the shack speaker (rulings round two).</summary>
        private volatile SpeakerMute _speakerMutedBy;

        /// <summary>The shack speaker as a local connect found it, before it unmuted it (rulings round three).</summary>
        private sealed class SpeakerAtConnect
        {
            public SpeakerAtConnect(Radio radio, object connection, bool foundMuted)
            {
                Radio = radio; Connection = connection; FoundMuted = foundMuted;
                ChoicesAtRecord = InterlockReports.SpeakerChoicesReported(connection as CommandConnection);
            }
            public Radio Radio { get; }
            public object Connection { get; }
            public bool FoundMuted { get; }
            /// <summary>The speaker reports on <see cref="Connection"/> when the value was found, before the connect's own unmute.</summary>
            public long ChoicesAtRecord { get; }
            /// <summary>
            /// Another station has set the speaker since (round four, Codex's
            /// re-check S1). The radio does not echo a speaker write to its writer
            /// (measured on the 8600 over LAN, 2026-11-06, muteechoprobe.log; a
            /// mic input write IS echoed, micechoprobe.log), so any speaker
            /// report since is someone else's choice, even one that lands on the
            /// 0 the app set: "the radio still reads our 0" cannot tell the two
            /// apart, and this can. The obligation is then retired, for the
            /// disconnect and for every later PC-audio run on the connection.
            /// </summary>
            public bool ChoiceReportedSince =>
                InterlockReports.SpeakerChoicesReported(Connection as CommandConnection) != ChoicesAtRecord;
        }

        private SpeakerAtConnect _speakerAtConnect;   // read with Volatile/Interlocked

        /// <summary>
        /// A local connect is about to unmute the shack speaker (Noel's
        /// 2026-09-22 rule): record what it found first. The second 8600 bench
        /// found it at 1, and the app's own 0 was then taken for the found value.
        /// </summary>
        private void NoteSpeakerFoundAtConnect(Radio radio)
        {
            if (radio == null) return;
            InterlockReports.Watch(radio);
            Volatile.Write(ref _speakerAtConnect, new SpeakerAtConnect(radio, radio.CurrentCommandConnection, radio.IsMuteLocalAudioWhenRemoteOn));
        }

        /// <summary>
        /// The connect's record, while it still describes this radio and
        /// connection AND no other station has set the speaker since (round
        /// four, S1). A record a newer choice has settled is retired here, once.
        /// </summary>
        private SpeakerAtConnect SpeakerConnectRecord(Radio radio)
        {
            var r = Volatile.Read(ref _speakerAtConnect);
            if (r == null || radio == null || !ReferenceEquals(r.Radio, radio)
                || !ReferenceEquals(r.Connection, radio.CurrentCommandConnection)) return null;
            if (!r.ChoiceReportedSince) return r;
            if (ReferenceEquals(Interlocked.CompareExchange(ref _speakerAtConnect, null, r), r))
                Tracing.TraceLine("Speaker: another station has set the shack speaker since the connect found it "
                    + (r.FoundMuted ? "muted" : "unmuted") + "; its choice stands, and the connect's value is not put back",
                    TraceLevel.Info);
            return null;
        }

        /// <summary>
        /// What a PC-audio start counts as found: the value the local connect
        /// found on this connection, when it recorded one (it has since written 0
        /// itself), otherwise what the radio reads now.
        /// </summary>
        private bool SpeakerFoundForRun(Radio radio) =>
            SpeakerConnectRecord(radio)?.FoundMuted ?? radio.IsMuteLocalAudioWhenRemoteOn;

        /// <summary>
        /// At a deliberate disconnect, before the hang-up: a speaker the local
        /// connect found muted and unmuted is muted again, only while no other
        /// station has set the speaker since (round four, S1: the radio does not
        /// echo a speaker write to its writer, measured 2026-11-06, so any
        /// speaker report is theirs), the radio still reads
        /// the 0 the app set (put back only what matches), and PC audio
        /// is not running (its stop has its own put-back, which now starts from the
        /// connect's found value). Never throws.
        /// </summary>
        private void PutBackSpeakerFoundAtConnect(string why)
        {
            try
            {
                var radio = theRadio;
                var r = SpeakerConnectRecord(radio);   // null too when another station has set it since (S1)
                Volatile.Write(ref _speakerAtConnect, null);
                if (r == null || !r.FoundMuted) return;
                if (PCAudio)
                {
                    Tracing.TraceLine("Speaker (" + why + "): PC audio is running; its own stop puts the speaker back", TraceLevel.Info);
                    return;
                }
                if (radio.IsMuteLocalAudioWhenRemoteOn)
                {
                    Tracing.TraceLine("Speaker (" + why + "): already muted as found; nothing to put back", TraceLevel.Info);
                    return;
                }
                // Pinned to the record's connection, and asked "has another
                // station chosen since?" at the write AND at the bytes (round
                // five, Codex's S1 residual): a choice delivered while this waits
                // for the write gate is seen there, not lost behind it.
                if (GuardSkips("IsMuteLocalAudioWhenRemoteOn=true on disconnect, as found at connect")) return;
                string refused = StepOnPinnedTarget(radio, r.Connection, () => { radio.IsMuteLocalAudioWhenRemoteOn = true; NoteOwnSpeaker(radio, true); return null; },
                    () => SpeakerChosenSince(r.ChoiceReportedSince), atTheBytes: () => SpeakerChosenSince(r.ChoiceReportedSince));
                if (refused != null) InterlockReports.ForgetOwnSpeakerWrite(r.Connection as CommandConnection);
                Tracing.TraceLine("Speaker (" + why + "): " + (refused == null
                    ? "muted again, as it was found at the connect"
                    : "NOT muted again - " + refused), refused == null ? TraceLevel.Info : TraceLevel.Warning);
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("Speaker (" + why + "): putting it back threw: " + ex.Message, TraceLevel.Error);
            }
        }

        /// <summary>
        /// PC audio is starting: record what the speaker was found at, then mute
        /// it (see remoteAudioProc for the rulings). The speaker reports on the
        /// connection are read BEFORE the write (round four, Codex's re-check
        /// S1), so any report after it is another station's choice.
        /// </summary>
        private void MuteShackSpeakerForRun(long run)
        {
            bool speakerFoundMuted = SpeakerFoundForRun(theRadio);
            _speakerMutedBy = null;
            InterlockReports.Watch(theRadio);
            var speakerConnection = theRadio.CurrentCommandConnection;
            long speakerChoices = InterlockReports.SpeakerChoicesReported(speakerConnection as CommandConnection);
            if (!GuardSkips("IsMuteLocalAudioWhenRemoteOn=true on remote audio start"))
            {
                theRadio.IsMuteLocalAudioWhenRemoteOn = true;
                NoteOwnSpeaker(theRadio, true);
                if (!speakerFoundMuted) _speakerMutedBy = new SpeakerMute(run, theRadio, speakerConnection, speakerChoices);
            }
        }

        /// <summary>
        /// This app has just written the shack speaker on <paramref name="radio"/>'s
        /// connection (round seven): the radio's repeats of that value are not
        /// another station's choice. Called right after each of the four writes.
        /// </summary>
        private static void NoteOwnSpeaker(Radio radio, bool muted) =>
            InterlockReports.NoteOwnSpeakerWrite(radio?.CurrentCommandConnection as CommandConnection, muted);

        /// <summary>The pinned speaker writes' question at the write and at the bytes (round five, S1).</summary>
        private static string SpeakerChosenSince(bool chosen) =>
            chosen ? "another station has set the shack speaker since; its choice stands" : null;

        /// <summary>
        /// Run <paramref name="run"/> is ending: give the shack speaker back if
        /// it muted it and nobody has chosen since (<see cref="ShackSpeakerKeepFor"/>),
        /// pinned to the run's connection, with "has another station chosen
        /// since?" asked again at the write and at the bytes (round five,
        /// Codex's S1 residual). The caller has already refused a superseded run
        /// or a closing connection.
        /// </summary>
        private void GiveShackSpeakerBack(long run, Radio speakerRadio)
        {
            var mutedBy = _speakerMutedBy;
            string keep = ShackSpeakerKeepFor(run, speakerRadio);
            if (keep != null) { Tracing.TraceLine("remoteAudioProc: the shack speaker is left as it is - " + keep, TraceLevel.Info); return; }
            if (GuardSkips("IsMuteLocalAudioWhenRemoteOn=false on remote audio stop")) return;
            string refused = StepOnPinnedTarget(speakerRadio, mutedBy.Connection, () => { speakerRadio.IsMuteLocalAudioWhenRemoteOn = false; NoteOwnSpeaker(speakerRadio, false); return null; },
                () => SpeakerChosenSince(mutedBy.ChoiceReportedSince), atTheBytes: () => SpeakerChosenSince(mutedBy.ChoiceReportedSince));
            if (refused != null)
            {
                InterlockReports.ForgetOwnSpeakerWrite(mutedBy.Connection as CommandConnection);
                Tracing.TraceLine("remoteAudioProc: the shack speaker was NOT unmuted - " + refused, TraceLevel.Warning);
            }
        }

        /// <summary>
        /// Why run <paramref name="run"/>'s end leaves the shack speaker as it is,
        /// or null to unmute it: <see cref="ShackSpeakerPutBackSkip"/>, and first
        /// whether another station has set the speaker since this run muted it
        /// (round four, Codex's re-check S1). Reads only.
        /// </summary>
        internal string ShackSpeakerKeepFor(long run, Radio speakerRadio)
        {
            var mutedBy = _speakerMutedBy;
            bool ours = mutedBy != null && mutedBy.Run == run && ReferenceEquals(mutedBy.Radio, speakerRadio);
            if (ours && mutedBy.ChoiceReportedSince)
                return "another station has set the shack speaker since this run muted it, so the setting is theirs now";
            return ShackSpeakerPutBackSkip(ours, speakerRadio.IsMuteLocalAudioWhenRemoteOn);
        }

        /// <summary>
        /// Why a finishing run leaves the shack speaker as it is, or null to
        /// unmute it (rulings round two, the 8600 bench's Fail 6). Pure. Only
        /// what this run changed is put back: a speaker found muted when PC
        /// audio started stays muted; one already unmuted is left alone.
        /// </summary>
        internal static string ShackSpeakerPutBackSkip(bool thisRunMutedIt, bool mutedNow)
        {
            if (!thisRunMutedIt) return "it was found muted when PC audio started (or this run did not mute it), so it is left as found";
            if (!mutedNow) return "the shack speaker is already unmuted";
            return null;
        }

        private bool _PCAudio;
        /// <summary>
        /// Audio over PC
        /// </summary>
        public bool PCAudio
        {
            get { return _PCAudio; }
            set
            {
                Tracing.TraceLine("PCAudio:" + value.ToString(), TraceLevel.Info);
                if (_PCAudio != value)
                {
                    if (value)
                    {
                        startRemoteAudioThread();
                    }
                    else
                    {
                        stopRemoteAudioThread();
                    }
                    _PCAudio = value;
                }
            }
        }

        private void startRemoteAudioThread()
        {
            Tracing.TraceLine("startRemoteAudioThread", TraceLevel.Info);
            stopRemoteAudio = false;
            // The run number this thread is, handed to it rather than read
            // from a field: an abandoned predecessor must be able to tell that
            // it is no longer the current run.
            long run = Interlocked.Increment(ref _remoteAudioRun);
            remoteAudioThread = new Thread(() => remoteAudioProc(run));
            remoteAudioThread.Name = "RemoteAudio";
            remoteAudioThread.Priority = ThreadPriority.Highest;
            // Engine Track (2026-08-11): background. When stopRemoteAudioThread's
            // 6 s Join fails it abandons this thread; as a foreground thread the
            // abandoned corpse pinned the whole process alive after the UI
            // exited — the field-confirmed orphan jjflexible.exe hang (four
            // ghosts in four launch/exit cycles, 2026-08-10), and the ghosts
            // then raced the live instance over the shared config file. The
            // orderly path is unchanged: Join still waits, cleanup still runs;
            // background only matters once the thread is already being
            // abandoned, and the alternative to a skipped PortAudio close at
            // process exit is a process that never exits.
            remoteAudioThread.IsBackground = true;
            remoteAudioThread.Start();
        }

        private void stopRemoteAudioThread()
        {
            if (PCAudio & !stopRemoteAudio)
            {
                Tracing.TraceLine("stopRemoteAudioThread", TraceLevel.Info);
                // Sprint 49 Track H2: an automatic try's or re-open's open still
                // on its worker is closed, not left open.
                AbandonTxOpenJob("the remote audio is stopping");
                try
                {
                    stopRemoteAudio = true;
                    // #1156: the loop may be waiting for a packet; end the wait
                    // so it sees the flag now rather than within one timeout.
                    SignalRemoteAudioWake();
                    // Engine Track (2026-08-11): 10 s, up from 6. Teardown's
                    // waits are all bounded now, and the worst legitimate case
                    // (a wedged device: two ~2.2 s stream aborts inside the
                    // audio server, the Finished() polls around them, and a
                    // 1 s Pa_Terminate join) can honestly take 6-8 s.
                    // Abandoning is the ERROR path, not a normal outcome: with
                    // the bounds in place it is only reachable when a native
                    // PortAudio call itself is blocked inside a dead driver —
                    // and the thread is background now, so even then it can no
                    // longer pin an orphan jjflexible.exe alive after exit.
                    if (!remoteAudioThread.Join(10000))
                    {
                        // Thread.Abort() throws PlatformNotSupportedException on .NET 8.
                        // Log and abandon — the (background) thread dies with the
                        // process if its blocking native call never returns.
                        Tracing.TraceLine("stopRemoteAudioThread: thread didn't stop within 10s, abandoning (background thread, cannot pin the process);"
                            + " the next run waits for it to end before it begins", TraceLevel.Error);
                        // Repair 1: remembered, so the next run waits for it whole.
                        Volatile.Write(ref _abandonedRemoteAudioThread, remoteAudioThread);
                    }
                }
                catch(Exception ex)
                {
                    Tracing.TraceLine("stopRemoteAudioThread exception:" + ex.Message, TraceLevel.Error);
                }
                remoteAudioThread = null;
            }
        }

        // ── Receive-continuity meter ──
        //
        // Extracted to Radios.ReceiveContinuityMeter on 2026-09-02 (#473),
        // both so the arithmetic could be tested without a radio and so this
        // file — which four tracks are editing at once — carries three lines
        // of it rather than eighty. That class documents why the old
        // timestamp-differencing form reported 852.7 ms gaps that never
        // happened, and what replaced it.
        //
        // One remoteAudioProc runs at a time, so a plain field is safe.
        private readonly ReceiveContinuityMeter _opusRxContinuity =
            new ReceiveContinuityMeter();

        private void TraceOpusRxContinuitySummary()
        {
            _opusRxContinuity.TraceSummary();
        }

        // ── #419: why a wait for a pending remote-audio stream ended ──
        //
        // remoteAudioProc waits for each stream with a predicate of the shape
        //     (stream != null) || Disconnecting || stopRemoteAudio
        // which has three ways to become true and only ONE of them means the
        // stream arrived. await() collapses all three into `true`, so its
        // return value can only distinguish "timed out" from "something
        // happened" — it cannot say WHAT happened. Build 4.1.16.1760 read
        // `true` as "the stream is here", constructed the channel from a null,
        // and the NullReferenceException on this handler-less background
        // thread took the whole process down. Deterministically: switching PC
        // audio off during the wait ALWAYS satisfied the predicate, so the
        // crash was on demand, not a race.
        //
        // The decision that was missing — did the thing I waited for actually
        // arrive, and if not, why not — is extracted here as a pure function
        // so it can be pinned by tests (PendingStreamWaitTests) without
        // running the wait machinery.
        internal enum PendingStreamWaitOutcome
        {
            /// <summary>The stream is here — proceed.</summary>
            Arrived,
            /// <summary>The operator switched PC audio off. Normal; not a fault.</summary>
            CancelledByOperator,
            /// <summary>The connection is being torn down. Normal; not a fault.</summary>
            Disconnecting,
            /// <summary>The wait expired with nothing. The radio never answered — a fault.</summary>
            NeverArrived,
        }

        /// <summary>
        /// Classify the state a pending-stream wait ended in. Reads the state
        /// AFTER the wait rather than the wait's boolean, because the boolean
        /// cannot distinguish arrival from cancellation (#419).
        /// </summary>
        /// <remarks>
        /// Precedence, and why: an arrived stream wins over everything — if
        /// cancel or disconnect also fired, the main loop and the remoteDone
        /// teardown handle it in order, and building the channel from a real
        /// stream is always safe. Cancellation wins over disconnection when
        /// both are set, because switching PC audio off is the operator's own
        /// direct act and is the truer story in a trace.
        /// </remarks>
        internal static PendingStreamWaitOutcome ClassifyPendingStreamWait(
            bool streamArrived, bool cancelled, bool disconnecting)
        {
            if (streamArrived) return PendingStreamWaitOutcome.Arrived;
            if (cancelled) return PendingStreamWaitOutcome.CancelledByOperator;
            if (disconnecting) return PendingStreamWaitOutcome.Disconnecting;
            return PendingStreamWaitOutcome.NeverArrived;
        }

        /// <summary>
        /// One trace line per non-arrival outcome, at the honest level: the
        /// two normal exits are Info, and only a radio that never answered is
        /// an Error — a log somebody is diagnosing from must not present the
        /// operator switching audio off as a failure.
        /// </summary>
        /// <param name="which">"receive" or "transmit".</param>
        private static void TracePendingStreamWaitOutcome(string which, PendingStreamWaitOutcome outcome)
        {
            switch (outcome)
            {
                case PendingStreamWaitOutcome.CancelledByOperator:
                    Tracing.TraceLine("remoteAudioProc: PC audio was switched off while the " + which
                        + " stream was pending — abandoning audio setup (normal, not a fault)",
                        TraceLevel.Info);
                    break;
                case PendingStreamWaitOutcome.Disconnecting:
                    Tracing.TraceLine("remoteAudioProc: disconnect began while the " + which
                        + " stream was pending — abandoning audio setup (normal, not a fault)",
                        TraceLevel.Info);
                    break;
                case PendingStreamWaitOutcome.NeverArrived:
                    Tracing.TraceLine("remoteAudioProc: the radio never sent the " + which
                        + " stream within the wait — audio setup failed", TraceLevel.Error);
                    break;
            }
        }

        /// <summary>
        /// The receive loop has stopped feeding the receive stream (#1229): its
        /// playback queue counts what it plays from here until the stream stops
        /// as the stream's end, not as gaps. Only for the ADMITTED run, which
        /// owns the stream even when a newer run has been requested and is
        /// waiting for it (repair 2: keyed to "newest requested", an abandoned
        /// run left its own feed unmarked the moment a successor started). A
        /// run never admitted owns nothing and marks nothing. Safe to call more
        /// than once. Writes nothing unless it fails.
        /// </summary>
        internal void MarkReceiveFeedEnded(long run)
        {
            if (run != Interlocked.Read(ref _admittedRemoteAudioRun)) return;
            try { opusOutputChannel?.PortAudioStream?.NoteFeedEnded(); }
            catch (Exception ex)
            {
                Tracing.TraceLine("remoteAudioProc: noting the end of the receive feed failed: " + ex.Message,
                    TraceLevel.Error);
            }
        }

        /// <summary>
        /// Ask the UI layer's pipeline for its closing tallies (#1229), once, at
        /// the admitted run's teardown: on the same terms as
        /// <see cref="MarkReceiveFeedEnded"/>, so a superseded admitted run still
        /// closes the session it ran (repair 2).
        /// </summary>
        internal void CloseReceiveTallies(long run)
        {
            if (run != Interlocked.Read(ref _admittedRemoteAudioRun)) return;
            try { AudioFeedEnded?.Invoke(); }
            catch (Exception ex)
            {
                Tracing.TraceLine("remoteAudioProc: closing the receive tallies failed: " + ex.Message,
                    TraceLevel.Error);
            }
        }

        private void remoteAudioProc(long run)
        {
            // ── #422: the boundary catch for a bare thread ──────────────────
            //
            // This runs on a Thread with no handler above it, so before this
            // guard existed ANY exception here terminated the process — no
            // window, no speech, nothing said. For a blind operator that is
            // strictly less evidence than a spoken error, not more.
            //
            // A catch-all belongs here because the failure domain is cleanly
            // separable: audio dies, and the radio session, the UI and logging
            // all survive. The masking is bounded to one catch with no retry
            // loop, and the thread still exits, so a recurring fault still
            // recurs loudly on every start rather than being swallowed.
            //
            // The catch falls THROUGH to remoteDone, which is why the try ends
            // where it does: that teardown is already defensive and
            // null-guarded, and skipping it would leave PortAudio streams and
            // radio-side streams open with no owner. `goto remoteDone` from
            // inside the try exits it, which C# permits, so every existing exit
            // path is unchanged.
            //
            // THE BODY BELOW IS DELIBERATELY NOT RE-INDENTED. Shifting four
            // hundred lines by four spaces would make every one of them a
            // change in a file three other tracks are editing at the same time,
            // for a purely cosmetic gain. The guard is two inserted lines.
            //
            // #1156: this run's wake, made before anything can signal it and
            // disposed at the very end, after everything that could signal it
            // has been unhooked. The packet subscription is held in locals so
            // the teardown unhooks THIS run's stream even if a newer run has
            // already replaced rxStream and opusOutputChannel.
            //
            // Repair 1 (Codex's P2): before ANY of that, an abandoned earlier
            // run is waited for, whole. Refused, this run ends here: no wake
            // published, no field reset, no teardown (which would close the
            // earlier run's streams and channels under it).
            if (!AdmitRemoteAudioRun(run)) return;
            // The audio server this run starts, which is the only one its
            // teardown may end (0: none was started).
            long serverGeneration = 0;
            var wake = new RemoteAudioWake();
            Volatile.Write(ref _remoteAudioWake, wake);
            RXAudioStream rxForWake = null;
            RXAudioStream.OpusPacketReceivedEventHandler packetWake = wake.Signal;
            // #1155: this run's receive gap state, its one-time Opus census,
            // and the test-only switches, read once per run.
            ReceiveGapTracker rxGaps = null;
            var rxCensus = new ReceiveOpusCensus();
            try
            {
            var rxSwitches = ReceiveTestSwitches.ReadForRun();
            rxGaps = new ReceiveGapTracker(rxSwitches.ConcealEnabled);
            var rxDrop = new ReceiveDropTest(rxSwitches.DropEvery);
            Tracing.TraceLine("remoteAudioProc is WAN=" + RemoteRig.ToString(), TraceLevel.Info);
            BeginRemoteAudioRunMicState(run);
            opusOutputChannel = null;
            opusInputChannel = null;
            opusInputAvailable = false;
            _opusRxContinuity.Reset();
            ResetStreamRecoveryForRun();
#if CWMonitor
            CWMon = null;
#endif

#if zero
            // input is from pc.
            string oldMicInput = theRadio.MicInput;
            theRadio.MicInput = "PC";
            if (!await(() =>
            {
                return theRadio.RemoteTxOn;
            }, 1000))
            {
                Tracing.TraceLine("remoteAudioProc:remote tx should be on", TraceLevel.Error);
            }
#endif

            // QB Track B, 2026-08-07: this used to call GetConfiguredDevice with
            // getNew:true, which popped a modal WinForms picker from THIS thread —
            // a background, non-STA, ownerless audio thread, where the dialog can
            // land behind the main window and focus handoff to NVDA is unreliable.
            // That was the path a first-run machine actually hit at connect time.
            // Now: resolve silently if we can, fall back to the system default
            // with a spoken notice, and only give up — out loud — if there is no
            // sound device at all. Never silence.
            audioSystem = new JJPortaudio.Devices(Callouts.AudioDevicesFile);
            if (!audioSystem.Setup(out var audioEnumStatus, out string audioEnumMessage))
            {
                Tracing.TraceLine("remoteAudioProc:audio setup failed, " + audioEnumStatus, TraceLevel.Error);
                ScreenReaderOutput.Speak(
                    string.IsNullOrEmpty(audioEnumMessage)
                        ? Lexicon.Get("audio.startup.enumeration_failed")
                        : Lexicon.Get("audio.startup.enumeration_failed_detail", ("enumMessage", audioEnumMessage)),
                    VerbosityLevel.Critical, true);
                goto remoteDone;
            }

            remoteInputDevice = ResolveAudioDevice(JJPortaudio.Devices.DeviceTypes.input, Lexicon.Get("audio.device.role_microphone"));
            if (remoteInputDevice == null)
            {
                Tracing.TraceLine("remoteAudioProc:remoteInputDevice setup error", TraceLevel.Error);
                goto remoteDone;
            }
            remoteOutputDevice = ResolveAudioDevice(JJPortaudio.Devices.DeviceTypes.output, Lexicon.Get("audio.device.role_playback"));
            if (remoteOutputDevice == null)
            {
                Tracing.TraceLine("remoteAudioProc:remoteOutputDevice setup error", TraceLevel.Error);
                goto remoteDone;
            }

            // Start the audio subsystem.
            // Note: We're not using DAX any more.
            //
            // Refused when an earlier audio server is still running (Sprint 49
            // Track H2 split, and its repair 1): its run has not ended it yet,
            // or its Terminate stopped waiting for it. A second server beside it
            // would make PortAudio calls from two threads at once. Nothing was
            // replaced, so this run ends here, said once; turning PC audio on
            // again asks again. The generation it gives is the only server this
            // run's teardown ends.
            if (!JJPortaudio.Audio.Initialize(remoteInputDevice, remoteOutputDevice, out serverGeneration))
            {
                Tracing.TraceLine("remoteAudioProc: the audio server could not start, because the previous one has"
                    + " not finished; PC audio is not running", TraceLevel.Error);
                SayPreviousPcAudioStillEnding();
                goto remoteDone;
            }

            // Setup audio channels, output first.
            //
            // #419 follow-on, found in the live reproduction: a run abandoned
            // mid-wait leaves its stream request in flight, and the radio
            // still answers it — the answer can land DURING the next run's
            // setup. The bare `rxStream = null` that used to sit here then
            // clobbered the reference, orphaning that stream on the radio,
            // and the radio never answered this run's own create (one
            // remote_audio_rx per client) — so PC audio failed for the full
            // ten seconds and gave up, on a healthy radio, one toggle after a
            // cancelled start. Close the leftover before asking fresh.
            var staleRx = rxStream;
            if (staleRx != null)
            {
                Tracing.TraceLine("remoteAudioProc: closing the receive stream a previous run's"
                    + " abandoned request left behind, before requesting a fresh one", TraceLevel.Info);
                try { staleRx.Close(); }
                catch (Exception ex)
                {
                    Tracing.TraceLine("remoteAudioProc: closing the leftover receive stream failed: "
                        + ex.Message, TraceLevel.Error);
                }
            }
            rxStream = null;
            theRadio.RequestRXRemoteAudioStream(true); // see opusOutputStreamAddedHandler
            // #419: the wait's boolean is deliberately ignored — it cannot say
            // WHY the wait ended (see ClassifyPendingStreamWait above). This
            // used to branch on it, so switching PC audio off mid-wait read as
            // success and the null rxStream crashed the process one line later.
            await(() =>
                {
                    return (rxStream != null) || Disconnecting || RemoteRunStopping(run);
                }, 10000);
            var rxWait = ClassifyPendingStreamWait(rxStream != null, RemoteRunStopping(run), Disconnecting);
            if (rxWait != PendingStreamWaitOutcome.Arrived)
            {
                TracePendingStreamWaitOutcome("receive", rxWait);
                goto remoteDone;
            }
            // PC audio is starting, so the shack speaker is muted (audit 1.5).
            //
            // RULED by Noel 2026-09-22 21:33, in his words: "mute the shack
            // speaker if you're going PC audio, unmute it if you're not using
            // it. If for some really weird reason you want to have the speaker
            // unmuted while you're PC audio connected, then cool. Why make it
            // complicated."
            //
            // Company on the radio is deliberately not consulted; Track G3's
            // owner gate here is reverted. Someone physically in the shack
            // unmutes at the radio, which was always true. The hold still
            // applies, as it did before Track G3.
            // What was found is recorded first (rulings round two, the 8600
            // bench's Fail 6): the stop puts back only what this run changed, so
            // a speaker found muted is left muted, under the same "put back only
            // what matches" ruling as the mic input (Noel, 2026-11-02).
            MuteShackSpeakerForRun(run);
            opusOutputChannel = new audioChannelData(rxStream, "JJFlexRadio.OpusOutputChan");
            // #1156: a packet's arrival wakes the loop. Stock FlexLib raises
            // this on its network thread after releasing the list lock, once
            // per Opus packet (ListenbackIntegrityTests proves it fires).
            rxForWake = rxStream;
            rxForWake.OpusPacketReceived += packetWake;
            // #1145: the open and wiring now live in buildSpeakerStream, which the
            // speaker's re-open (tier 2) uses too, so the two cannot drift. Its
            // result is ignored here exactly as the inline open's always was:
            // startOpusOutputChannel below is what fails on a stream that did
            // not open.
            buildSpeakerStream(opusOutputChannel, wake);

            if (!startOpusOutputChannel())
            {
                Tracing.TraceLine("remoteAudioProc: opus output channel not started.", TraceLevel.Error);
                goto remoteDone;
            }
            // #473: the playback stream is now running and its callback is
            // filling the device with silence, but NOTHING FEEDS IT until the
            // poll loop far below starts — and everything between here and
            // there is transmit setup. Time that stretch, because it is the
            // real startup gap and nothing has ever measured it.
            long rxPlaybackStartedTick = Environment.TickCount64;

            // Setup the transmit audio, after the rx audio, but don't start the I/O.
            //
            // Same leftover-stream discipline as the receive side above: a
            // previous run's abandoned TX request can be answered into the
            // next run. Close it rather than orphan it.
            var staleTx = txStream;
            if (staleTx != null)
            {
                Tracing.TraceLine("remoteAudioProc: closing the transmit stream a previous run's"
                    + " abandoned request left behind, before requesting a fresh one", TraceLevel.Info);
                try { staleTx.Close(); }
                catch (Exception ex)
                {
                    Tracing.TraceLine("remoteAudioProc: closing the leftover transmit stream failed: "
                        + ex.Message, TraceLevel.Error);
                }
            }
            txStream = null;
            // Sprint 33 Track G, 2026-08-20: declare the compression we are
            // actually going to send. Everything that reaches AddTXData below
            // comes out of the Opus encoder in sendOpusInput, so "opus" is a
            // statement of fact, not a preference. The bare create this used to
            // send left the radio to pick a default we never read back — see
            // the JJFlex patch note on Radio.RequestRemoteAudioTXStream.
            theRadio.RequestRemoteAudioTXStream(true); // see opusInputStreamAddedHandler
            if (!await(() =>
                {
                    return (txStream != null) || Disconnecting || RemoteRunStopping(run);
                }, 10000)
                && !Disconnecting && !RemoteRunStopping(run))
            {
                // Sprint 33 Track G: fall back to the vendor-stock bare create.
                //
                // `stream create` gets no reply handler, so a radio that
                // REFUSES the compression argument refuses it silently — the
                // stream simply never arrives and we land here. The failure
                // path below tears down the whole remote-audio session, receive
                // audio included, so an unaccepted parameter would cost an
                // operator all their audio rather than just transmit.
                //
                // A FLEX-8600 accepts it, but Don is on a 6300 and firmware
                // vintages vary, so this is deliberately not tested by assuming
                // the bench radio speaks for every radio. Retrying bare means
                // the worst case of this patch is exactly the behaviour that
                // shipped before it: whatever default the radio picks.
                Tracing.TraceLine("remoteAudioProc: no TX stream after asking for compression=opus;"
                    + " retrying with the bare create this radio may be expecting", TraceLevel.Error);
#pragma warning disable CS0618 // Deliberate: the point of the retry is to reproduce vendor-stock behaviour exactly.
                theRadio.RequestRemoteAudioTXStream();
#pragma warning restore CS0618
                if (!await(() =>
                    {
                        return (txStream != null) || Disconnecting || RemoteRunStopping(run);
                    }, 10000))
                {
                    Tracing.TraceLine("remoteAudioProc: didn't get RemoteAudioTXStream from radio"
                        + " (neither the explicit-compression nor the bare create was answered)",
                        TraceLevel.Error);
                    goto remoteDone;
                }
                Tracing.TraceLine("remoteAudioProc: this radio answered the bare create but not the"
                    + " explicit-compression one — report it, that is a firmware difference worth knowing",
                    TraceLevel.Error);
            }
            // #419: same discipline as the receive stream — classify what the
            // waits above actually produced, and say which of the three
            // endings it was. This check is what kept the TX path from
            // crashing the way the RX path did; it now names the reason too.
            var txWait = ClassifyPendingStreamWait(txStream != null, RemoteRunStopping(run), Disconnecting);
            if (txWait != PendingStreamWaitOutcome.Arrived)
            {
                TracePendingStreamWaitOutcome("transmit", txWait);
                goto remoteDone;
            }
            opusInputChannel = new audioChannelData(txStream, "JJFlexRadio.OpusInputChan");
            // The result of this open was discarded until 2026-08-13. A
            // microphone that would not open therefore produced no message of
            // any kind: startOpusInputChannel simply traced an error on every
            // key-up — and blocked the remote-audio thread for a second doing
            // it — while the operator transmitted silence and was told nothing.
            // Receive audio is already running by this point and deliberately
            // stays running; losing the radio because the microphone failed is
            // the wrong trade.
            //
            // THROUGH THE ONE TRANSMIT OPEN PATH (Sprint 49 Track H2, the join
            // with the receive-audio track): OpenTxCaptureAt opens, traces the
            // rate the device gave, and wires the source mux, the conditioner,
            // the loudness meter, the key state and this run's death hook. The
            // automatic try, its fall back, the swap's rescue and the re-open
            // after a death come through it too, so no open path can wire a
            // stream differently from another.
            ChooseTxCallbackRate();
            var micStream = OpenTxCaptureAt(TxAudioCallbacksPerSecond, wake);
            opusInputChannel.PortAudioStream = micStream;
            opusInputAvailable = micStream != null;
            if (!opusInputAvailable)
            {
                Tracing.TraceLine("remoteAudioProc:opus input channel did not open;"
                    + " the microphone is unavailable this session; the test tone may still"
                    + " have a source of its own", TraceLevel.Error);
                if (!SuppressSpeech) ScreenReaderOutput.Speak(
                    Lexicon.Get("audio.mic.could_not_open"), VerbosityLevel.Critical, true);
                // The test tone needs no microphone, so it gets a transmit path
                // of its own for this session. Built here and nowhere else: the
                // microphone opens once per session, so a session whose
                // microphone opened never has one, and two encoders can never
                // feed the radio at once.
                _standaloneTx = BuildStandaloneTx();
            }
            Tracing.TraceLine("remoteAudioProc:Opus Input Channel setup", TraceLevel.Info);

#if CWMonitor
            // Also need a cw monitor
            CWMonInit();
#endif

            // #1145: a microphone stream that ends on its own wakes the loop.
            // OpenTxCaptureAt wired that hook above, to this run's wake, as it
            // does for every stream it opens (Sprint 49 Track H2's join).

            // #473: say how long receive audio was silent waiting for the
            // transmit side to finish opening. It is silent for the whole of
            // it: the playback stream started before the transmit setup began
            // and the loop that feeds it starts after.
            //
            // On 2026-09-01 one connect spent 5.36 seconds here — the
            // microphone was a WASAPI device whose shared-mode format offered
            // no Opus-legal rate, so its open ran to the five-second bound and
            // failed, and the operator heard nothing at all until it did. The
            // trace recorded 53 silent device buffers and no reason for them.
            long rxPlaybackWaitMs = Environment.TickCount64 - rxPlaybackStartedTick;
            Tracing.TraceLine("remoteAudioProc: receive playback has been running for "
                + rxPlaybackWaitMs + " ms with nothing feeding it — that is how long the"
                + " transmit setup took, and it is silence the operator hears on every connect",
                rxPlaybackWaitMs > 500 ? TraceLevel.Error : TraceLevel.Info);

            // Main audio loop.
            // It takes at most one receive packet per pass, and when none is
            // waiting it WAITS on this run's wake (#1156) rather than spinning:
            // a packet's arrival, a key edge, a stop request, a generated
            // source engaging or releasing, and a stream that died all signal
            // it, and anything else is noticed within
            // RemoteAudioWake.IdleWakeMilliseconds.
            while (!RemoteRunStopping(run))
            {
                // #1145: a PC-audio stream that ended on its own is restarted
                // here, on this thread, before the gate looks at the
                // microphone. Ignored, and traced once, while tearing down.
                CheckPcAudioStreamDeaths(wake);

                // Idle if disconnecting. Engine Track: this was a bare
                // `continue` — a BUSY spin at Highest priority burning a full
                // core for the whole disconnect window (up to the 30 s radio
                // wait in Disconnect() before it flips PCAudio off). It then
                // slept 10 ms; it now waits 10 ms on the wake, so a stop
                // request ends the wait early. Nothing here is
                // latency-sensitive once we're tearing down.
                if (Disconnecting)
                {
                    // The gate below never runs while disconnecting, so stop
                    // the self-clock here rather than leaving it feeding a
                    // channel that is being torn down. Idempotent, and the
                    // teardown path stops it again — belt and braces on the
                    // one thing that must not outlive the connection.
                    stopSelfClockedTxInput();
                    wake.WaitForWork(RemoteAudioWake.DisconnectingWaitMilliseconds);
                    continue;
                }

                // Join repair 3 (Codex's P2): a re-open back from its worker is
                // published on every pass, whatever producer the gate selects
                // below. It starts nothing.
                TakeReturnedTxReplacement();

                string mode = "";
                lock (mySlices)
                {
                    Slice s = VFOToSlice(TXVFO);
                    if (s != null) mode = s.DemodMode;
                }
                if (mode != "CW")
                {
                    if (Transmit)
                    {
                        // ── INNER GATE: which producer feeds the encoder ──
                        //
                        // A source that generates its own samples — the test
                        // tone, a voice file — has no clock, and until
                        // 2026-08-24 it borrowed the microphone's. That handed
                        // a synthesized signal every property of a device that
                        // contributes nothing to it, including the device's
                        // true rate. A capture device a fraction of a percent
                        // off nominal produces a CONSTANT rate error, and a
                        // constant rate error against the radio's jitter
                        // buffer is heard as a PERIODIC correction — which is
                        // why the fault sounded like a metronome rather than
                        // like something ragged. See #208.
                        //
                        // Idle, not Engaged, and the difference is the ten
                        // milliseconds after a release is requested: the
                        // source is no longer muting the microphone but is
                        // still ramping its own signal down, and cutting that
                        // short is the click the ramps exist to prevent.
                        if (!TxInputSources.Idle)
                        {
                            // Order is load-bearing. Both producers share ONE
                            // Opus encoder and Opus is stateful, so the
                            // capture stream must be fully stopped before the
                            // self-clock starts. StopAudio waits for the
                            // callback to quiesce, so there is no overlap.
                            stopOpusInputChannel();
                            startSelfClockedTxInput();
                        }
                        else
                        {
                            stopSelfClockedTxInput();
                            startOpusInputChannel(); // only starts it once
                        }
                        // Never stream transmit audio into a closed gate
                        // without saying so. Throttled internally.
                        checkPcMicSelection();
                    }
                    else
                    {
                        // ── OUTER GATE: unkey stops the GENERATED source ──
                        //
                        // Ratified by Noel 2026-08-24: transmit stop stops
                        // everything, tone or microphone, no drain and no
                        // tail. **That ruling governs which SOURCE stops, and
                        // it still holds here: a generated source stops hard.**
                        // Its own wording is "whichever source was feeding it"
                        // (see JJAudioStream.StopSelfClockedTx).
                        //
                        // WHAT CHANGED 2026-10-02 (#565): the microphone
                        // capture no longer stops with it, because VOX cannot
                        // work if the radio hears nothing until we have
                        // already keyed. The gate below used to stop capture
                        // too, which meant the radio's VOX detector
                        // thresholded silence and gain was irrelevant — Noel
                        // swept it to 100 with no effect, and Don reported the
                        // same on his 6300.
                        //
                        // THE GATE WAS JIM'S, NOT A CONSEQUENCE OF THE 08-24
                        // RULING. `git log -L` over these lines returns the
                        // 08-24 commit (18769f3c, #208, the tone's clock) and
                        // e68dabc5, the original import — and e68dabc5 already
                        // has the identical `if (Transmit) start; else stop;`
                        // shape. The 08-24 commit added the INNER gate above
                        // and wrote its comment beside a gate already present.
                        //
                        // RULED by Noel 2026-10-02: stream whenever PC audio is
                        // on, REGARDLESS of VOX state. His reason is the
                        // durable half — "that way if we add features, the
                        // stream's always available." The rejected alternative
                        // was a predicate ORing the feature flags (VOX armed,
                        // recording armed, transmitting, …), which fails SILENT
                        // for whichever feature forgets to join it. That is the
                        // defect this change exists to repair, so do not
                        // reintroduce it as an optimisation.
                        //
                        // Cost of streaming while the radio is not listening:
                        // about 8.75 KB/s, the 70 kbps Opus TX profile, plus
                        // one complexity-1 encode. Nothing against the receive
                        // stream.
                        //
                        // A DELIBERATE VOX SEND FLOWS WHILE RECEIVING (Sprint
                        // 48 Track E, #151's 2026-10-05 ruling). The
                        // discriminator is DELIBERATE SEND versus ARMED AND
                        // IDLE, never "is a source engaged": TxFileStartForVox
                        // sets the flag, TxFileStart does not, TxFileStop
                        // clears it. While it holds, the recording is fed to
                        // the radio on the SELF-CLOCK with the microphone
                        // parked — the same producer the transmit branch
                        // above will keep using once VOX keys, so key-down is
                        // not a producer swap and the player sees no stream
                        // gap to read as a cold start. The capture clock was
                        // never a candidate: it is the #208 metronome path the
                        // self-clock was built to escape. The one-producer
                        // rule holds because the capture is stopped before the
                        // self-clock starts, as in the transmit branch.
                        if (TxFileFlowsWhileReceiving)
                        {
                            stopOpusInputChannel();
                            startSelfClockedTxInput();
                        }
                        else
                        {
                            stopSelfClockedTxInput();

                            // AN ARMED GENERATED SOURCE PARKS THE MICROPHONE
                            // (Sprint 48 Track A, #151). Found while measuring
                            // whether TxFileStart's "otherwise at the next
                            // key-down" survived #565, and it had not: the capture
                            // callback hands every buffer to TxFramePipeline.Emit,
                            // which hands it to the source mux, which lets an
                            // engaged source REPLACE the microphone — that is the
                            // pre-#208 borrowed-clock path, and it was harmless
                            // while receiving only because receiving used to stop
                            // the capture. Once #565 kept the capture running, a
                            // file or tone armed from idle started going out
                            // immediately on the capture's clock, into a radio
                            // that was not transmitting, consuming the recording
                            // before any key-down — and with VOX armed, a radio
                            // that would key on it. So while a source is engaged
                            // and the radio is receiving, the capture is parked,
                            // exactly as it was for every receive before #565, and
                            // the source waits for the self-clock at key-down.
                            // Nothing streams while a source is armed: the source
                            // replaces the microphone, so VOX has nothing to hear
                            // by design.
                            //
                            // Otherwise the microphone keeps running. Idempotent —
                            // the loop calls this on every poll.
                            //
                            // ENGAGED, NOT IDLE, AND THE DIFFERENCE IS A STUCK
                            // RAMP. A source released while receiving sits in its
                            // release ramp — not engaged, not idle — and the ramp
                            // only advances when something processes a buffer.
                            // With the capture parked and the self-clock stopped,
                            // nothing does, so a gate that waited for Idle before
                            // starting capture would wait forever and the
                            // microphone would stay parked until the next
                            // key-down. Starting the capture resolves it: the
                            // first callback sees a stream gap and the source
                            // resolves to idle in that frame (TxFilePlayer and
                            // TxToneGenerator both do this). The one-producer rule
                            // still holds because stopSelfClockedTxInput() above
                            // joins the pump thread before returning.
                            if (TxInputSources.Engaged) stopOpusInputChannel();
                            else startOpusInputChannel();
                        }
                    }
                }

                // opus receive polling.
                // get opus data, even during transmit (for QSK).
                byte[] opusBuf = null;
                double consumedTs = -1;
                int consumedSequence = -1;
                int seedSequence = -1;
                double seedTs = -1;
                lock (opusOutputChannel)
                {
                    RXAudioStream stream = opusOutputChannel.OpusChannel;
                    lock (stream.OpusRXListLockObj)
                    {
                        int lastID = stream._opusRXList.Count - 1;
                        // ignore initial packets.
                        if (opusOutputChannel.JustStarted)
                        {
                            // Guarded (Track B, 2026-08-18): with no packet in
                            // the list yet, Keys[-1] throws. Leaving
                            // JustStarted true until the first packet exists
                            // preserves the skip-initial-packets semantics
                            // exactly.
                            if (lastID >= 0)
                            {
                                opusOutputChannel.JustStarted = false;
                                stream.LastOpusTimestampConsumed = stream._opusRXList.Keys[lastID];
                                _opusRxContinuity.Rearm(); // the second we land in is partial
                                // #1155: the next packet follows this one, so it
                                // is not read as a gap.
                                seedSequence = stream._opusRXList.Values[lastID].Header.packet_count;
                                seedTs = stream._opusRXList.Keys[lastID];
                            }
                        }
                        else
                        {
                            for (int i = 0; i < stream._opusRXList.Count; i++)
                            {
                                if (stream.LastOpusTimestampConsumed <
                                    stream._opusRXList.Keys[i])
                                {
                                    opusBuf = stream._opusRXList.Values[i].payload;
                                    consumedTs = stream._opusRXList.Keys[i];
                                    consumedSequence = stream._opusRXList.Values[i].Header.packet_count;
                                    stream.LastOpusTimestampConsumed = consumedTs;
                                    break;
                                }
                            }
                        }
                    }
                }
                if (seedSequence >= 0) rxGaps.Seed(seedSequence, seedTs);
                // JJFLEX_RX_DROP_TEST (#1155, test only): discard the packet
                // before the continuity meter, the recorder and the gap
                // tracker see it, so the drop looks like a real loss to all
                // three. Then look again at once rather than waiting.
                if (opusBuf != null && rxDrop.ShouldDrop())
                {
                    rxGaps.NoteDroppedForTest();
                    continue;
                }
                if (opusBuf != null)
                {
                    // Receive-continuity meter (#29, rewritten for #473): how
                    // much audio never arrived, counted per UTC second rather
                    // than differenced between timestamps. See
                    // ReceiveContinuityMeter for why the difference matters.
                    _opusRxContinuity.Consume(consumedTs);
                    string census = rxCensus.Observe(opusBuf);
                    if (census != null) Tracing.TraceLine("remoteAudioProc: " + census, TraceLevel.Info);
                    // Local take playback owns this computer-side gate. Keep
                    // consuming timestamps while muted; never send a radio
                    // mute command or make the receive stream fall behind.
                    bool rxMuted = LocalReceiveMutedForTakePlayback;
                    var recorder = ComputerRecorder.Current as ComputerFlacRecorder;
                    // #1155: a lost packet used to be SPLICED - the next one
                    // was decoded straight after the last, and the step at the
                    // join is a click. Every consumed packet, muted or not,
                    // updates the gap state; a short gap is made up first,
                    // one frame-length buffer at a time through the same tail
                    // as a real packet, each stamped for the recorder's heard
                    // tap with the sequence the lost packet carried.
                    var gap = rxGaps.Observe(consumedSequence, consumedTs, rxMuted, out int missing);
                    // #1145: a speaker given up keeps consuming, so the meters,
                    // the raw recorder and the gap state stay right, but plays
                    // nothing: its stream is closed.
                    if (gap == ReceiveGapAction.Conceal && !_speakerGivenUp)
                    {
                        int prev = (consumedSequence - missing - 1) & 15;
                        var filled = opusOutputChannel.PortAudioStream.FillGap(opusBuf, missing,
                            i => recorder?.ReceiveConcealed(this, prev + i, consumedTs));
                        rxGaps.NoteFilled(filled.Concealed, filled.Recovered);
                    }
                    // #1155, Sprint 49 Track P2: a gap concealment did not make up (over
                    // the cap, or concealment switched off) is no longer a splice: the
                    // packet after it carries a seam mark, and the playback queue joins
                    // across it with a matched fade, then rebuilds the reserve the gap
                    // spent by playing slightly slow. Only when catch-up is on.
                    if ((gap == ReceiveGapAction.SpliceOverCap || gap == ReceiveGapAction.SpliceSwitchedOff)
                        && !_speakerGivenUp && rxGaps.JoinsSeams)
                    {
                        if (gap == ReceiveGapAction.SpliceOverCap && ReceiveGap.ConcealBeforeSeam)
                        {
                            int prev = (consumedSequence - missing - 1) & 15;
                            var filled = opusOutputChannel.PortAudioStream.FillGap(opusBuf, ReceiveGap.ConcealCapFrames,
                                i => recorder?.ReceiveConcealed(this, prev + i, consumedTs));
                            rxGaps.NoteFilled(filled.Concealed, filled.Recovered);
                        }
                        opusOutputChannel.PortAudioStream.MarkSeam();
                        rxGaps.NoteSeam();
                    }
                    recorder?.Receive(this, opusBuf, consumedSequence, consumedTs, rxMuted);
                    if (!rxMuted && !_speakerGivenUp)
                        opusOutputChannel.PortAudioStream.WriteOpus(opusBuf);
                }
                else
                {
                    // Nothing to play: wait for a packet or another reason
                    // to look again (#1156). This was Thread.Yield(), which
                    // spun at Highest priority on a full core.
                    wake.WaitForWork(RemoteAudioWake.IdleWakeMilliseconds);
                }
            }

            // #1229 repair 1: marked before the line below, because a trace
            // write can block and the receive stream is draining meanwhile.
            MarkReceiveFeedEnded(run);
            Tracing.TraceLine("remoteAudioProc:stopping remote audio", TraceLevel.Info);
            }
            catch (Exception ex)
            {
                // #1229 repair 1: the feed has ended on this path too, before
                // the trace and the announcement below, either of which can block.
                MarkReceiveFeedEnded(run);
                // ToString, not Message: this is the one record that will exist
                // of a fault that used to kill the process silently, and the
                // stack is the whole of its value.
                Tracing.TraceLine("remoteAudioProc: unhandled exception on the audio thread — "
                    + "PC audio is stopping; the radio session is unaffected. " + ex, TraceLevel.Error);

                // Said out loud, because the alternative is audio that simply
                // stops. Critical so it is heard at every verbosity; the
                // operator cannot act on what they were not told.
                try
                {
                    // Keyed pc-audio (#503): this is the newest statement about
                    // PC audio, and a "PC audio on." still queued behind it
                    // must not be rescued behind the line saying it stopped.
                    ScreenReaderOutput.Speak(Lexicon.Get("audio.pc_audio.internal_error"),
                                             Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical,
                                             subject: Speech.SpeechSubject.PcAudio);
                }
                catch (Exception speakEx)
                {
                    Tracing.TraceLine("remoteAudioProc: could not announce the audio failure: "
                        + speakEx.Message, TraceLevel.Error);
                }
            }

            remoteDone:
            // #1229: the feed has ended. Marked first, before anything that
            // takes time, because the receive stream plays on until it is
            // stopped below (about 560 ms later on the 2026-11-19 bench) and its
            // queue runs dry in between: that was being counted as a mid-stream
            // gap on every PC-audio-off. Already marked on the loop's own exits
            // (repair 1); marked here for every goto, and harmless twice. The
            // pipeline's closing tallies are asked for once, here.
            MarkReceiveFeedEnded(run);
            CloseReceiveTallies(run);
            // #1156: unhook the packet wake FIRST, from this run's own locals,
            // before any close that can take seconds. A newer run may already
            // own rxStream and opusOutputChannel, so the fields are not used.
            if (rxForWake != null)
            {
                try { rxForWake.OpusPacketReceived -= packetWake; }
                catch (Exception ex)
                {
                    Tracing.TraceLine("remoteAudioProc: unhooking the packet wake failed: " + ex.Message,
                        TraceLevel.Error);
                }
                rxForWake = null;
            }
            (ComputerRecorder.Current as ComputerFlacRecorder)?.ReceiveEnded(this);
            // Both exits pass through here, so the continuity totals are
            // reported for aborted runs too.
            TraceOpusRxContinuitySummary();
            // #1155: once per run, what the gap path did, and the Opus census
            // if the run ended before its 500th packet.
            if (rxGaps != null && rxCensus.Packets > 0) Tracing.TraceLine("remoteAudioProc: " + rxGaps.Summary(), TraceLevel.Info);
            string lateCensus = rxCensus.Report();
            if (lateCensus != null) Tracing.TraceLine("remoteAudioProc: " + lateCensus, TraceLevel.Info);
            // Note that theRadio may be null here.
#if CWMonitor
            if (useCWMon) CWMonDone();
#endif

            if (opusOutputChannel != null)
            {
                stopOpusOutputChannel();
                if (opusOutputChannel.PortAudioStream != null)
                {
                    opusOutputChannel.PortAudioStream.Close();
                    opusOutputChannel.PortAudioStream = null;
                }
                if (opusOutputChannel.OpusChannel != null)
                {
                    opusOutputChannel.OpusChannel.Close();
                    opusOutputChannel.OpusChannel = null;
                    rxStream = null;
                }
            }
            else if (rxStream != null)
            {
                // #419 follow-on: the stream arrived but the wait had already
                // been abandoned, so no channel ever owned it. Close it here
                // rather than leave it orphaned on the radio, where it blocks
                // the next run's own create.
                Tracing.TraceLine("remoteAudioProc: closing a receive stream that arrived after"
                    + " its wait was abandoned", TraceLevel.Info);
                try { rxStream.Close(); }
                catch (Exception ex)
                {
                    Tracing.TraceLine("remoteAudioProc: closing the unowned receive stream failed: "
                        + ex.Message, TraceLevel.Error);
                }
                rxStream = null;
            }

            // Sprint 49 Track H2 (the join): on EVERY way out of the run,
            // including an exception that reached here without
            // stopRemoteAudioThread, an open still on its worker is abandoned.
            // Only while this run is the current one: an abandoned run finishing
            // late must not abandon a newer run's open.
            if (run == Interlocked.Read(ref _remoteAudioRun))
                AbandonTxOpenJob("the PC audio run ended");

            // The no-microphone tone path goes first, before anything it
            // sends through is closed: stop its clock, clear its encode step,
            // then dispose its encoder (TxStandaloneSource.Dispose keeps that
            // order). sendOpusInput reaches TXOpusChannel with no null check,
            // so nothing may still be pumping when the stream closes below.
            // Every route reaches this point, the catch above included.
            DisposeStandaloneTx("the PC-audio session is ending");

            if (opusInputChannel != null)
            {
                stopOpusInputChannel();
                if (opusInputChannel.PortAudioStream != null)
                {
                    JudgeTxCallbackRate(opusInputChannel.PortAudioStream);
                    opusInputChannel.PortAudioStream.Close();
                    opusInputChannel.PortAudioStream = null;
                }
                if (opusInputChannel.TXOpusChannel != null)
                {
                    opusInputChannel.TXOpusChannel.Close();
                    opusInputChannel.TXOpusChannel = null;
                    txStream = null;
                }
            }
            else if (txStream != null)
            {
                // Same as the receive side: arrived, never owned, close it.
                Tracing.TraceLine("remoteAudioProc: closing a transmit stream that arrived after"
                    + " its wait was abandoned", TraceLevel.Info);
                try { txStream.Close(); }
                catch (Exception ex)
                {
                    Tracing.TraceLine("remoteAudioProc: closing the unowned transmit stream failed: "
                        + ex.Message, TraceLevel.Error);
                }
                txStream = null;
            }

            // No microphone open or close still on a worker may outlive the run
            // into Audio.Terminate or a later run's Audio.Initialize (Sprint 49
            // Track H2, the join). Bounded.
            WaitForTxCaptureWorkers("the PC audio run is ending");
            // Repair 1: only this run's own server, never whichever is live.
            Audio.Terminate(serverGeneration);
            opusOutputChannel = null;
            opusInputChannel = null;
            opusInputAvailable = false;
#if CWMonitor
            CWMon = null;
#endif
#if zero
            // Restore mic input.
            theRadio.MicInput = oldMicInput;
#endif

            // PC audio has stopped, so the shack speaker is given back.
            //
            // RULED by Noel 2026-09-22 21:33: "mute the shack speaker if
            // you're going PC audio, unmute it if you're not using it." The
            // start of this method mutes it; this is the other half, and
            // until now nothing wrote it back — a session that turned PC
            // audio off left the speaker dead for whoever was in the room.
            //
            // Only while the connection is still live and we are not tearing
            // it down: a command sent into a closing transport returns 0
            // without going anywhere, which is how the pre-Track-G3 TNF write
            // came to be dead for years. A deliberate disconnect now stops PC
            // audio BEFORE it sets Disconnecting and closes the link (#600,
            // #861), so it reaches this point with the link up and gives the
            // speaker back; only a DROPPED connection leaves the radio's
            // setting as it stands, and that is #590's put-back executor.
            //
            // And only if THIS run is still the current one (Track G5). The
            // connection checks alone let an abandoned thread from an earlier
            // run unmute the speaker underneath a newer run that had muted it
            // on purpose — every check passed, because they asked about the
            // radio and never about which run was asking.
            var speakerRadio = theRadio;
            string speakerRefusal = ShackSpeakerRestoreRefusal(run, Interlocked.Read(ref _remoteAudioRun),
                speakerRadio != null, IsConnected, Disconnecting);
            if (speakerRefusal == null)
            {
                // Only what THIS run muted, while still muted (Fail 6), and
                // only while no other station has set it since (S1), asked
                // again at the bytes (round five).
                GiveShackSpeakerBack(run, speakerRadio);
            }
            else
            {
                Tracing.TraceLine("remoteAudioProc: the shack speaker is left as it is — "
                    + speakerRefusal, TraceLevel.Info);
            }

            // #1156: retire this run's wake last. The field is cleared only if
            // it still holds THIS run's wake, and only the local is disposed,
            // so an abandoned run finishing late cannot touch a newer run's.
            // A signal racing the disposal is swallowed inside the wake.
            Interlocked.CompareExchange(ref _remoteAudioWake, null, wake);
            wake.Dispose();

            Tracing.TraceLine("remoteAudioProc exiting", TraceLevel.Info);
        }

        // Note:  Called from the audio callback.
        private void sendOpusInput(byte[] data)
        {
            if (MicFrameHeld()) return; // #1385: a transmit refusal holds the microphone here, at the send only (FlexBase.MicFrameHold.cs)
            if (data.Length > 0)
            {
                opusInputChannel.TXOpusChannel.AddTXData(data);
            }
            else { }
        }

        #region TX test tone (Audio Track C)
        // The generator is owned here (one per rig instance) and handed to the
        // Opus input stream when the PC-audio TX channel is created, so it
        // survives channel stop/start across key cycles. When engaged it
        // REPLACES the mic samples at the encoder — the mic is discarded
        // (muted), never mixed — and the tone rides the identical Opus
        // encode-and-send path the mic does.
        private readonly JJPortaudio.TxToneGenerator txToneGen = new JJPortaudio.TxToneGenerator();

        // Sprint 33 Track I: the reference-voice player, owned here for the
        // same reason the tone generator is — it must survive the TX channel
        // stopping and starting across key cycles, because a known file
        // played across two key-downs has to be the same file both times.
        private readonly JJPortaudio.TxFilePlayer txFilePlayer = new JJPortaudio.TxFilePlayer();

        // Both stand in for the microphone at the same point in the input
        // callback, so they share the slot through a mux. The tone is listed
        // first: it is a calibrated reference, and if somebody has both going
        // the calibrated thing is the one that should survive.
        // Built on demand rather than in a field initialiser, which cannot
        // reference the two fields it needs.
        private JJPortaudio.TxInputSourceMux _txInputSources;
        private JJPortaudio.TxInputSourceMux TxInputSources =>
            _txInputSources ??= new JJPortaudio.TxInputSourceMux(txToneGen, txFilePlayer)
            {
                MuteOutput = () => theRadio?.TXTune == true
            };

        // Track I: the TX conditioning chain (noise reduction + gate +
        // residual monitor tap), owned here like the tone generator and the
        // LUFS meter so it survives channel stop/start across key cycles.
        // Handed to the Opus input stream when the PC-audio TX channel is
        // created. The UI assembly plugs the NR engine, the monitor sink and
        // the settings into it via TxConditioner.
        private readonly JJPortaudio.TxAudioConditioner txConditioner = new JJPortaudio.TxAudioConditioner();

        /// <summary>
        /// Track I: the persistent PC-side transmit conditioning chain for
        /// this rig — the gate, the pluggable noise-reduction slot, and the
        /// monitor tap that plays what the chain removed. The UI configures
        /// it here; the audio path picks it up automatically.
        /// </summary>
        public JJPortaudio.TxAudioConditioner TxConditioner => txConditioner;

        /// <summary>
        /// True while the TX test tone is engaged (replacing the microphone
        /// whenever PC TX audio flows).
        /// </summary>
        public bool TxToneEngaged => txToneGen.Engaged;

        /// <summary>
        /// Test tone frequency in hertz. Safe to change live; the generator
        /// is phase-continuous so there is no click.
        /// </summary>
        public float TxToneFrequency
        {
            get { return txToneGen.Frequency; }
            set { txToneGen.Frequency = value; }
        }

        /// <summary>Test tone level in dBFS (-60..0). Default -10.</summary>
        public float TxToneLevelDb
        {
            get { return txToneGen.LevelDb; }
            set { txToneGen.LevelDb = value; }
        }

        /// <summary>
        /// Engage the test tone: the microphone is muted and the tone takes
        /// its place in the TX stream. Takes effect immediately if
        /// transmitting, otherwise at the next key-down.
        /// </summary>
        public bool TxToneStart()
        {
            // #835: no transmit source is armed during an Audio Check teardown.
            if (RefusedForCheckTeardown("test tone")) return false;
            lock (_voxPauseGate)
            {
                using var nothingWaitsOnTheLog = Tracing.DeferLinesOnThisThread();
                if (txToneGen.Engaged) return true;
                if (_toneVoxLease != null || theRadio?.Connected != true || theRadio.SimpleVOXEnable)
                    return false;
                var lease = VoxPauses.Acquire(VoxSetting.SimpleVox);
                if (lease == null) return false;
                _toneVoxLease = lease;
                return StartToneWithLease(lease);
            }
        }

        /// <summary>Wait for the radio to confirm VOX off before a tone can reach its transmit input.</summary>
        public async Task<bool> TxToneStartAsync()
        {
            if (RefusedForCheckTeardown("test tone")) return false;
            Flex.Smoothlake.FlexLib.Radio radio;
            VoxPauseOwner.Lease lease;
            lock (_voxPauseGate)
            {
                using var nothingWaitsOnTheLog = Tracing.DeferLinesOnThisThread();
                if (txToneGen.Engaged) return true;
                if (_toneVoxLease != null) return false;
                radio = theRadio;
                if (radio?.Connected != true) return false;
                if (!radio.SimpleVOXEnable) return TxToneStart();
                lease = VoxPauses.Acquire(VoxSetting.SimpleVox);
                if (lease == null) return false;
                _toneVoxLease = lease;
            }
            try
            {
                // The owner writes on the rig queue. The barrier ensures its
                // reply task exists before we inspect it.
                await IqQueue(() => { }).ConfigureAwait(false);
                if (!await LastVoxWriteReply(VoxSetting.SimpleVox, radio, on: false)
                    .WaitAsync(SliceVoxOffWait).ConfigureAwait(false)) return FailToneArm(lease);
                lock (_voxPauseGate)
                {
                    using var nothingWaitsOnTheLog = Tracing.DeferLinesOnThisThread();
                    if (!ReferenceEquals(radio, theRadio) || radio.SimpleVOXEnable ||
                        !ReferenceEquals(_toneVoxLease, lease)) return FailToneArm(lease);
                    return StartToneWithLease(lease);
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("TxToneStartAsync: " + ex.Message, TraceLevel.Warning);
                return FailToneArm(lease);
            }
        }

        private bool FailToneArm(VoxPauseOwner.Lease lease)
        {
            lock (_voxPauseGate)
            {
                using var nothingWaitsOnTheLog = Tracing.DeferLinesOnThisThread();
                if (ReferenceEquals(_toneVoxLease, lease)) _toneVoxLease = null;
                lease.Dispose();
                return false;
            }
        }

        private bool StartToneWithLease(VoxPauseOwner.Lease lease)
        {
            try
            {
                Tracing.TraceLine("TxToneStart: " + txToneGen.Frequency + " Hz at " + txToneGen.LevelDb + " dBFS", TraceLevel.Info);
                txToneGen.Start();
                // #1156: the transmit gate swaps producers on this; tell the
                // loop now rather than within one idle wait.
                SignalRemoteAudioWake();
                return true;
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("TxToneStart: " + ex.Message, TraceLevel.Warning);
                return FailToneArm(lease);
            }
        }

        /// <summary>Release the test tone and restore the microphone.</summary>
        public bool TxToneStop()
        {
            // As TxFileStop: a kill calls this right after its two offs (#1486).
            using var nothingWaitsOnTheLog = Tracing.DeferLinesOnThisThread();
            lock (_voxPauseGate)
            {
                Tracing.TraceLine("TxToneStop", TraceLevel.Info);
                txToneGen.Stop();
                SignalRemoteAudioWake(); // #1156: the gate reacts to the release
                var lease = _toneVoxLease;
                _toneVoxLease = null;
                if (lease == null) return false;
                bool paused = lease.Paused;
                ReleaseVoxWhenReceive(lease);
                return paused;
            }
        }

        /// <summary>
        /// Plain-language reason nothing this computer generates — the test
        /// tone, a reference recording, a voice message — can reach the
        /// transmitter right now, or the empty string when the path is good.
        /// All of them ride the PC-audio TX path, so it needs PC audio on, the
        /// radio's transmit input set to PC, and a voice mode (the PC TX
        /// stream does not run in CW). Named for the tone because the tone
        /// came first; it is the rig-level answer for every injected source
        /// and must stay the only one.
        /// </summary>
        public string TxTonePathTrouble
        {
            get
            {
                if (!PCAudio)
                    return "PC audio is off. Audio sent from this computer rides the PC audio path; turn on PC audio first.";
                if (!string.Equals(MicSource, "PC", StringComparison.OrdinalIgnoreCase))
                    return "Transmit audio is from the " + MicSource +
                        " input, not this computer. Set transmit audio from to PC first.";
                string mode = Mode ?? "";
                if (mode.StartsWith("CW", StringComparison.OrdinalIgnoreCase))
                    return "The radio is in CW mode, where PC transmit audio does not run. Switch to a voice mode first.";
                return "";
            }
        }

        /// <summary>
        /// Sprint 33 Track I: the reference-voice player that stands in for
        /// the microphone in the transmit stream. The UI loads content into it
        /// and starts and stops it; the audio path picks it up automatically,
        /// exactly as it does the test tone.
        /// </summary>
        /// <remarks>
        /// Exposed as the object rather than mirrored property by property.
        /// The tone generator's surface here is a set of pass-through
        /// properties written before there was a second source, and repeating
        /// that for every future source is how a rig class turns into a
        /// forwarding table. What genuinely belongs to the rig — whether the
        /// path can carry audio at all — is
        /// <see cref="TxTonePathTrouble"/>, and it is already shared.
        /// </remarks>
        public JJPortaudio.TxFilePlayer TxFilePlayer => txFilePlayer;

        /// <summary>
        /// True while a known recording is being transmitted in place of the
        /// microphone.
        /// </summary>
        public bool TxFilePlaying => txFilePlayer.Engaged;

        private long _lastTransmitEndMs = long.MinValue;

        /// <summary>Release a VOX pause after the live transmit capture path has drained.</summary>
        private void ReleaseVoxAfterTransmitDrain(VoxPauseOwner.Lease lease, bool fromNow = false)
        {
            double measuredMs = opusInputChannel?.PortAudioStream?.InputDrainMilliseconds ?? 0;
            // Slice playback can run without a PC transmit input stream. In
            // that case reserve two configured callback buffers for its tail.
            if (fromNow && measuredMs <= 0)
                measuredMs = 2 * (1000.0 / TxAudioCallbacksPerSecond);
            // The measurement includes the device path and callback buffer. A
            // 50 ms margin covers scheduling and the final encoded frames.
            int drainMs = (int)Math.Ceiling(measuredMs + 50);
            long elapsed = fromNow ? 0 : _lastTransmitEndMs == long.MinValue
                ? drainMs : Math.Max(0, Environment.TickCount64 - _lastTransmitEndMs);
            int remaining = (int)Math.Max(0, drainMs - elapsed);
            if (remaining == 0) { lease.Dispose(); return; }
            _ = Task.Run(async () =>
            {
                await Task.Delay(remaining).ConfigureAwait(false);
                lease.Dispose();
            });
        }

        /// <summary>
        /// Give a VOX pause back once the radio is really receiving, then after
        /// the transmit path's drain. Every VOX pause ends here: the test tone,
        /// slice playback, a speaker playback (<see cref="LocalPlaybackVoxPause"/>)
        /// and a box send after a takeover.
        /// </summary>
        /// <remarks>
        /// Until round 1030 this waited on cached <see cref="Transmit"/> alone,
        /// which after a hardware takeover reads receive while the hand mic still
        /// keys the radio, so VOX came back on a keyed radio. It now waits through
        /// <see cref="WhenRadioReallyReceives"/>, the same wait the send's
        /// monitor uses (Codex round 1030, B5 and its sibling; Noel's rule that
        /// VOX is never live while the operator keys the radio). A lost or
        /// replaced connection ends the wait as a disconnect always has.
        /// </remarks>
        private void ReleaseVoxWhenReceive(VoxPauseOwner.Lease lease, bool playbackTail = false) =>
            WhenRadioReallyReceives(_ => ReleaseVoxAfterTransmitDrain(lease, playbackTail),
                beforeWaiting: () => Tracing.TraceLine("VOX pause: the radio is still transmitting (Transmit " + _Transmit
                    + ", interlock " + theRadio?.InterlockState + "); VOX comes back once it receives", TraceLevel.Info));

        /// <summary>The Workshop reference has an active VOX lease.</summary>
        public bool TxReferenceArmed
        {
            get { lock (_voxPauseGate) return _referenceVoxLease != null; }
        }

        /// <summary>Arm a reference only after the radio confirms VOX is off.</summary>
        public async Task<bool> TxReferenceStartAsync()
        {
            Flex.Smoothlake.FlexLib.Radio radio;
            VoxPauseOwner.Lease lease;
            bool waitForOff;
            lock (_voxPauseGate)
            {
                using var nothingWaitsOnTheLog = Tracing.DeferLinesOnThisThread();
                if (_referenceVoxLease != null || theRadio?.Connected != true || !txFilePlayer.HasContent)
                    return false;
                radio = theRadio;
                waitForOff = radio.SimpleVOXEnable;
                lease = VoxPauses.Acquire(VoxSetting.SimpleVox);
                if (lease == null) return false;
                _referenceVoxLease = lease;
            }
            try
            {
                if (waitForOff)
                {
                    await IqQueue(() => { }).ConfigureAwait(false);
                    if (!await LastVoxWriteReply(VoxSetting.SimpleVox, radio, on: false)
                        .WaitAsync(SliceVoxOffWait).ConfigureAwait(false)) return FailReferenceArm(lease);
                }
                lock (_voxPauseGate)
                {
                    using var nothingWaitsOnTheLog = Tracing.DeferLinesOnThisThread();
                    if (!ReferenceEquals(radio, theRadio) || radio.SimpleVOXEnable ||
                        !ReferenceEquals(_referenceVoxLease, lease)) return FailReferenceArm(lease);
                    // A file source cannot reach the air under a tune carrier
                    // (#860). Asked here, after the VOX wait; the arm says why.
                    if (TuningNow) return FailReferenceArm(lease);
                    if (RefusedForCheckTeardown("a recording")) return FailReferenceArm(lease);
                    TxFileStartReference();
                    return true;
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("TxReferenceStartAsync: " + ex.Message, TraceLevel.Warning);
                return FailReferenceArm(lease);
            }
        }

        private bool FailReferenceArm(VoxPauseOwner.Lease lease)
        {
            lock (_voxPauseGate)
            {
                using var nothingWaitsOnTheLog = Tracing.DeferLinesOnThisThread();
                if (ReferenceEquals(_referenceVoxLease, lease)) _referenceVoxLease = null;
                lease.Dispose();
                return false;
            }
        }

        /// <summary>
        /// Start transmitting the loaded recording in place of the
        /// microphone. Takes effect immediately if transmitting, otherwise at
        /// the next key-down.
        /// </summary>
        /// <remarks>
        /// "Otherwise at the next key-down" is true only because the transmit
        /// gate parks the microphone capture while a source is engaged and
        /// the radio is receiving. Between #565 (2026-10-02) and Sprint 48
        /// Track A it was false: the always-on capture consumed the recording
        /// on its own clock before any key-down. See the outer gate in
        /// <c>remoteAudioProc</c>, and <see cref="VoiceMessageSend"/> for the
        /// caller that keys the radio itself rather than waiting — or, with
        /// VOX on, calls <see cref="TxFileStartForVox"/> instead so the radio
        /// can key on the recording.
        /// </remarks>
        public void TxFileStart() => TryStartSendFile(false);

        /// <summary>
        /// What already replaces the microphone, as the sentence that says so, or
        /// null. In the sender's own order (<c>VoiceMessageSender</c>): the silence
        /// after a reference's end first, because the reference still reads armed
        /// there and is not.
        /// </summary>
        private string SourceInTheWayOfASend()
        {
            if (TxReferenceEndSilenceHeld) return Lexicon.Get("audio.check.reference_end_silence_busy");
            if (TxReferenceArmed) return Lexicon.Get("audio.check.reference_already_armed");
            if (TxFilePlaying) return Lexicon.Get("audio.check.send_already_playing");
            return null;
        }

        // Decoding can precede the VOX pause and the spoken notice. Loading
        // stops the current source, so defer it until admission, too.
        internal bool TryStartSendFile(bool vox, float[] samples = null, int rate = 0, string name = null)
        {
            t_sendPassStartedHere = 0;
            if (RefusedForCheckTeardown("a recording")) return false;
            if (vox && RefusedForNoCallsign("a recording for VOX")) return false;
            if (samples != null && SourceInTheWayOfASend() is { } inTheWay)
            {
                // Said here and nowhere after: the sender asks the same questions
                // at its doors, but a recording is loaded after them, and one that
                // came up meanwhile was refused without a word (#1567).
                Tracing.TraceLine("TryStartSendFile: \"" + name + "\" not started: " + inTheWay, TraceLevel.Info);
                ScreenReaderOutput.Speak(inTheWay, Speech.SpeechIntent.Interrupt,
                    VerbosityLevel.Critical, subject: Speech.SpeechSubject.TransmitKeyRefused);
                return false;
            }
            if (CheckOwnsAudio())
            {
                ScreenReaderOutput.Speak(CheckHoldsTransmitterRefusal, Speech.SpeechIntent.Interrupt,
                    VerbosityLevel.Critical, subject: Speech.SpeechSubject.TransmitKeyRefused);
                return false;
            }
            if (samples != null) txFilePlayer.Load(samples, rate, name);
            TxFileStartPass(reference: false, vox);
            return txFilePlayer.Engaged;
        }

        /// <summary>
        /// <see cref="TxFileStart"/> for the Check your audio reference, the one
        /// caller whose pass ends in held silence rather than the microphone
        /// (Unified takes, round four, part 6; Noel 2026-11-05 01:37 and 01:38).
        /// See <see cref="TxReferenceEndSilenceUntilReceive"/>.
        /// </summary>
        private void TxFileStartReference() => TxFileStartPass(reference: true);

        private void TxFileStartPass(bool reference, bool vox = false)
        {
            // The pass and its flag are one step under the gate every stop takes,
            // so a stop of the pass before this one has either finished or finds
            // this one the latest (#1567). The line is written outside it.
            lock (_voxPauseGate)
            {
                _txFileFlowsWhileReceiving = false;
                StaleReferenceSilenceWaits();   // a new pass; no older wait may act for it
                if (reference) txFilePlayer.StartHoldingSilenceAtEnd();
                else t_sendPassStartedHere = txFilePlayer.StartNumbered();
                if (vox) _txFileFlowsWhileReceiving = true;
                SignalRemoteAudioWake(); // #1156: the gate reacts to the engage
            }
            Tracing.TraceLine("TxFileStart: \"" + txFilePlayer.ContentName + "\", "
                + txFilePlayer.ContentSeconds.ToString("F1") + " s at "
                + txFilePlayer.ContentSampleRate + " Hz"
                + (reference ? ", a reference: silence in place of the microphone after its end"
                    : vox ? ", flowing for VOX" : ""), TraceLevel.Info);
        }

        /// <summary>
        /// A DELIBERATE send with VOX on (#151, Noel 2026-10-05: "if vox is on
        /// ... it could use that"): start the loaded recording and let it
        /// reach the radio NOW, keyed or not, so the radio's own VOX detector
        /// keys on it. The recording rides the self-clock from its first
        /// frame, exactly as it does once transmitting, so VOX tripping
        /// changes nothing about which producer feeds the encoder — there is
        /// no producer swap at key-down, hence no stream gap for the player to
        /// read as a cold start and restart the file from the top.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>The discriminator is DELIBERATE SEND versus ARMED AND IDLE, not
        /// "is a source engaged".</b> #151 and this method's one caller say so:
        /// a source sitting armed because somebody pressed Ctrl+J, G earlier
        /// must NOT reach a receiving radio, or a forgotten tone keys the
        /// radio by itself the moment VOX is on; a send the operator just
        /// asked for MUST reach it, or Don's VOX sends silently do nothing.
        /// <see cref="TxFileStart"/> arms; this flows. Only this method sets
        /// the flag, and <see cref="TxFileStop"/> — which the hard kill's
        /// disarm calls (#699) — clears it, so a kill ends the flow in the
        /// same call that releases the player.
        /// </para>
        /// <para>
        /// What the air hears is still governed by the radio's VOX attack,
        /// which is the operator's own setting and the same loss a hand mic
        /// on VOX takes on its first syllable. The recording is delivered to
        /// the radio whole; nothing here pre-rolls or pads it.
        /// </para>
        /// </remarks>
        public void TxFileStartForVox() => TryStartSendFile(true);

        /// <summary>
        /// The player's pass the calling thread's last <see cref="TryStartSendFile"/>
        /// began, or 0 when it began none; told even when that call threw after the
        /// start, as <see cref="KeyAskedOnThisThread"/> tells of a key (#1567).
        /// </summary>
        internal long SendPassStartedOnThisThread => t_sendPassStartedHere;
        [ThreadStatic] private static long t_sendPassStartedHere;

        /// <summary><see cref="TxFileStop"/>, only while the recording going out is the one <paramref name="pass"/> began (#1567).</summary>
        internal void StopSendPass(long pass)
        {
            using var nothingWaitsOnTheLog = Tracing.DeferLinesOnThisThread();   // as TxFileStop
            lock (_voxPauseGate)   // every pass begins under it, so none comes between the question and the stop
            {
                if (txFilePlayer.IsPass(pass)) { TxFileStop(); return; }
                Tracing.TraceLine("StopSendPass: nothing stopped, because "
                    + (pass == 0 ? "this send started no recording" : "its recording is no longer the one playing"), TraceLevel.Info);
            }
        }

        /// <summary>Stop transmitting the recording and restore the microphone.</summary>
        /// <remarks>
        /// Clears the deliberate-send flag FIRST, so the gate's next poll
        /// stops the self-clock before anything else — the 2026-08-24 ruling
        /// that a generated source stops hard, applied to a send that was
        /// flowing while receiving.
        /// </remarks>
        public void TxFileStop()
        {
            // Nothing written while the gate is held waits on the log (#1486): a
            // kill disarms here right after asking for its two offs, and the
            // command worker takes this gate between them, in the Mox report.
            using var nothingWaitsOnTheLog = Tracing.DeferLinesOnThisThread();
            lock (_voxPauseGate)
            {
                Tracing.TraceLine("TxFileStop", TraceLevel.Info);
                _txFileFlowsWhileReceiving = false;
                StaleReferenceSilenceWaits();   // whatever the waits were for has ended here
                txFilePlayer.Stop();
                SignalRemoteAudioWake(); // #1156: the gate reacts to the release
                // A disarm during an owned transmission stops the samples
                // immediately, but VOX remains paused until the radio reports
                // receive. Restoring it on the unkey REQUEST could rekey from
                // the tail of the source before Mox actually falls.
                if (!_Transmit)
                {
                    var lease = _referenceVoxLease;
                    _referenceVoxLease = null;
                    if (lease != null) ReleaseVoxAfterTransmitDrain(lease);
                }
            }
        }

        /// <summary>
        /// True while a deliberate VOX send is reaching the radio with the
        /// radio receiving: the loaded recording is engaged AND it was started
        /// by <see cref="TxFileStartForVox"/>. The transmit gate's receive
        /// branch reads this on every poll. False for an armed-and-idle
        /// source, false after <see cref="TxFileStop"/>, false once the player
        /// has run off its end.
        /// </summary>
        public bool TxFileFlowsWhileReceiving => _txFileFlowsWhileReceiving && txFilePlayer.Engaged;

        /// <summary>
        /// Written on the UI thread by the two file starts and the stop, read
        /// by the remote-audio thread on every poll. Volatile so the poll sees
        /// the clear in the same order as the player's own state word.
        /// </summary>
        private volatile bool _txFileFlowsWhileReceiving;
        #endregion

        // Engine Track (2026-08-11): removed the dead #if opusToFile /
        // #if opusInputToFile debug blocks that hardcoded Jim's old user path
        // (c:\users\jjs\...). They have not compiled since the defines were
        // commented out, and a debug tap that writes to another machine's
        // home directory is not coming back.

        /// <summary>
        /// What the start path changed the mic input FROM, and where (#686,
        /// repair round two). Until then this was a bare <c>string
        /// oldMicInput</c>, and three things went wrong with it, all one
        /// class - per-session mic state outliving its session:
        /// <list type="bullet">
        /// <item>a start whose PortAudio stream never started left it set,
        /// and the owner's radio on PC, because the stop returns early when
        /// the channel never started;</item>
        /// <item>nothing cleared it at a new run or a new connection, so a
        /// later session's stop could write it to a different radio;</item>
        /// <item>(the healer's latch, which had the same lifetime fault; see
        /// <see cref="ResetPcMicSession"/>).</item>
        /// </list>
        /// So the value now carries the Radio object it was read from (which
        /// a reconnect replaces), that radio's serial, and the remote-audio
        /// run it belongs to, and <see cref="PutBackSavedMicInput"/> writes it
        /// only to that radio in that run.
        /// </summary>
        private sealed class MicInputSwap
        {
            /// <summary>For tests that build a debt by hand: what is current now, read now.</summary>
            public MicInputSwap(string saved, Radio radio, long run, bool madeBySwitchBack = false)
            {
                Saved = saved;
                Radio = radio;
                Serial = radio?.Serial ?? "";
                Run = run;
                MadeBySwitchBack = madeBySwitchBack;
                Connection = radio?.CurrentCommandConnection;
                ChoicesAtPc = MicReports.ChoicesReported(Connection as CommandConnection);
            }

            /// <summary>
            /// Built from a capture alone (repair round 12, Codex's #861 B1): the
            /// radio, the command connection, the run, the input and the mic
            /// choices, all as they stood in ONE step (<see cref="FlexBase.CaptureMic"/>).
            /// Nothing is re-read from whatever is current at construction.
            /// </summary>
            public MicInputSwap(MicCapture capture, bool madeBySwitchBack)
            {
                Saved = capture.Input;
                Radio = capture.Radio;
                Serial = capture.Radio?.Serial ?? "";
                Run = capture.Run;
                MadeBySwitchBack = madeBySwitchBack;
                Connection = capture.Connection;
                ChoicesAtPc = capture.Choices;
            }

            /// <summary>
            /// The mic choices the radio had reported on <see cref="Connection"/>
            /// when this value was saved, BEFORE this app wrote its PC (repair
            /// round 10, Codex's #861 N1). Any report after that point that is not
            /// PC is a newer choice and settles the debt, even one followed by PC
            /// again (round 9, B2), and even one that arrived while our own PC
            /// write was still going out. Never rebased: round 9 moved it to the
            /// moment our write returned, which swallowed exactly those choices.
            /// </summary>
            public long ChoicesAtPc { get; }

            /// <summary>A mic choice has been reported on its connection since this app set PC.</summary>
            public bool ChoiceReportedSince =>
                MicReports.ChoicesReported(Connection as CommandConnection) != ChoicesAtPc;

            /// <summary>The interlock report sequence when it went owed (under the mic lock): only a later receive retries it.</summary>
            public long OwedSince { get; set; }
            public string Saved { get; }
            public Radio Radio { get; }
            public string Serial { get; }
            public long Run { get; }

            /// <summary>
            /// The command connection it was saved on (repair round 3): a debt
            /// withheld at its write is kept across a new PC-audio run on the
            /// SAME connection, and only there.
            /// </summary>
            public object Connection { get; }

            /// <summary>
            /// Saved by the Radio menu's Switch Mic Input Back to PC, whose
            /// "mic input PC" goes out on the reply-bearing path and so leaves
            /// FlexLib's cache alone until the radio itself reports PC (#686,
            /// round five). Until then the cache still reads <see cref="Saved"/>
            /// while the radio may already be on PC, so the put-back cannot
            /// lean on "the cache reads PC" alone, and its write must never
            /// overtake the switch's. See <see cref="PutBackAfterSwitchBack"/>.
            /// </summary>
            public bool MadeBySwitchBack { get; }
        }

        private MicInputSwap _micInputSwap;

        /// <summary>
        /// Serialises the switch-back's bookkeeping with every put-back and
        /// the session reset (#686). Held ONLY to read and update that
        /// bookkeeping: nothing is sent to the radio and nothing is spoken
        /// while it is held (round five, Codex's follow-up), and nothing ever
        /// waits for the radio at all (Noel, 09:41 and 12:28). So a stop -
        /// including one the UI waits for, through PCAudio's join - never
        /// waits on a network write or a speech call. Never the receive
        /// channel's own lock, which the receive poll takes every pass.
        /// </summary>
        private readonly object _micSwitchLock = new object();

        /// <summary>
        /// A PC-audio session is open for the switch-back's purposes: set when
        /// the receive channel's start succeeds, cleared by the stop in the
        /// same locked step as its put-back, and by every session reset. The
        /// switch-back asks THIS, under <see cref="_micSwitchLock"/>, rather
        /// than the channel's Started flag, which the stop clears only after
        /// its put-back - so a switch-back that got the lock just after a stop's
        /// put-back could otherwise switch to PC with no session left to put
        /// it back.
        /// </summary>
        private bool _micSessionOpen;

        /// <summary>
        /// Which PC-audio session is open: incremented under
        /// <see cref="_micSwitchLock"/> each time the receive channel's start
        /// succeeds. A Boolean "open" says nothing about WHICH session, and it
        /// goes false at a stop and true again at the next start.
        /// </summary>
        private long _micSessionId;

        /// <summary>
        /// Put the saved mic input back, at most once, and only where it came
        /// from: the same Radio object, in the same remote-audio run, and only
        /// while the radio still reports the PC this app set. Anything else
        /// is a newer choice or a different station, and is left alone with a
        /// trace. Always clears the saved value. Never throws: it runs from a
        /// stop and from a failed start's finally.
        /// </summary>
        /// <param name="when">For the trace.</param>
        /// <param name="sameRunOnly">True for a stop and a failed start, which
        /// belong to the run that saved the value. False only at the start of
        /// the NEXT run, where the value can only be an abandoned stop's
        /// leftover: there the run cannot match by construction, and the
        /// Radio object and serial are what say whether it is still this
        /// station's.</param>
        private void PutBackSavedMicInput(string when, bool sameRunOnly = true)
        {
            Action write;
            lock (_micSwitchLock) write = PutBackSavedMicInputLocked(when, sameRunOnly);
            write?.Invoke();
        }

        /// <summary>
        /// The put-back's decision, made under <see cref="_micSwitchLock"/>:
        /// takes the saved value and returns the write to make once the lock
        /// is released, or null when there is nothing to write. The caller
        /// runs it AFTER releasing the lock, so the lock never spans a send
        /// (#686, round five).
        /// </summary>
        private Action PutBackSavedMicInputLocked(string when, bool sameRunOnly)
        {
            var swap = _micInputSwap;
            _micInputSwap = null;
            StopOwedMicWatch();
            if (swap == null) return null;
            var radio = theRadio;
            long run = Interlocked.Read(ref _remoteAudioRun);
            if (radio == null || !ReferenceEquals(radio, swap.Radio)
                || !string.Equals(radio.Serial ?? "", swap.Serial, StringComparison.Ordinal)
                || (sameRunOnly && swap.Run != run))
            {
                MicDebtAbandoned(swap, when, "it was saved from radio " + swap.Serial + " in run " + swap.Run
                    + ", and this is radio " + (radio?.Serial ?? "(none)") + " in run " + run
                    + "; a value saved from another radio or an earlier run is never written");
                return null;
            }
            // And on the command connection it was saved on, still up (repair
            // round 5, Codex's #861 B1): a value owed on one connection is
            // never written on the next one of the same Radio.
            if (!OnItsOwnLiveConnection(radio, swap))
            {
                MicDebtAbandoned(swap, when, "it was saved on a command connection of radio " + swap.Serial
                    + " that has ended or been replaced; a value owed on one connection is never written on another");
                return null;
            }
            if (swap.MadeBySwitchBack)
            {
                // Pinned to the session being closed, as it is now: the
                // queued write must not land in a later one (round six).
                var pin = new PutBackPin(radio, swap, _micSessionId, run, radio.CurrentCommandConnection);
                _queuedPutBack = pin;   // the one put-back owed, until it runs
                return () => PutBackAfterSwitchBack(radio, swap, pin, when);
            }
            // The returned write carries its radio, connection and run, and
            // checks them again WITH the write (repair round 5): the caller
            // runs it after the lock, and anything may have changed by then.
            return () => PutBackNow(radio, swap, when, run);
        }

        /// <summary>
        /// What a start or a switch-back is about to change, recorded in ONE
        /// step before it changes anything (repair rounds 11 and 12, Codex's
        /// #861 N1, B1 and B2): the radio, its command connection, the run, the
        /// mic input and the mic choices reported on that connection.
        /// </summary>
        internal sealed class MicCapture
        {
            public Radio Radio { get; init; }
            public CommandConnection Connection { get; init; }
            public long Run { get; init; }
            public string Input { get; init; }
            public long Choices { get; init; }

            /// <summary>Read in one step under the report gate. When false, nothing may be changed on its strength.</summary>
            public bool Recorded { get; init; }
        }

        /// <summary>
        /// Capture <paramref name="radio"/>'s mic state in ONE step, under the
        /// transport's dispatch gate, which the reader holds while it parses and
        /// counts a report and the connection changes under: no report and no
        /// connection change can fall between the reads. Reads only, no I/O, and
        /// never under <see cref="_micSwitchLock"/> (the reader takes that lock
        /// inside this gate, for a switch-back's reply). A gate not had within
        /// <see cref="MicSnapshotBoundMs"/> gives a capture that is not
        /// <see cref="MicCapture.Recorded"/>: then the caller changes NOTHING
        /// (round 12, B2), because what it would change could not be recorded.
        /// </summary>
        private MicCapture CaptureMic(Radio radio) => CaptureMicWithin(radio, MicSnapshotBoundMs);

        /// <summary><see cref="CaptureMic"/> with its own bound on the report gate (the healer's is short: it runs on the audio loop).</summary>
        private MicCapture CaptureMicWithin(Radio radio, int boundMs)
        {
            object gate = InterlockReports.ConnectionSyncOf(radio);
            if (radio != null && gate != null && System.Threading.Monitor.TryEnter(gate, boundMs))
            {
                try
                {
                    var connection = radio.CurrentCommandConnection as CommandConnection;
                    return new MicCapture
                    {
                        Radio = radio,
                        Connection = connection,
                        Run = Interlocked.Read(ref _remoteAudioRun),
                        Input = radio.MicInput,
                        Choices = MicReports.ChoicesReported(connection),
                        Recorded = connection != null && connection.State == CommandConnectionState.Connected,
                    };
                }
                finally { System.Threading.Monitor.Exit(gate); }
            }
            Tracing.TraceLine("CaptureMic: the radio's report gate was not had in " + boundMs
                + " ms; the mic input could not be recorded, so it will not be changed", TraceLevel.Warning);
            return new MicCapture { Radio = radio, Recorded = false };
        }

        /// <summary>
        /// Why <paramref name="capture"/> no longer describes this radio,
        /// connection and run, or null. Reads only, takes no lock: asked under
        /// <see cref="_micSwitchLock"/> at installation, and under the reader's
        /// dispatch gate at the transport's write (round 13).
        /// </summary>
        private string CaptureNoLongerCurrent(MicCapture capture)
        {
            if (!capture.Recorded) return "the mic input could not be recorded";
            if (!ReferenceEquals(theRadio, capture.Radio)) return "the radio changed while it was being recorded";
            if (!ReferenceEquals(capture.Radio.CurrentCommandConnection, capture.Connection)
                || capture.Connection.State != CommandConnectionState.Connected)
                return "the radio's command connection changed while it was being recorded";
            if (Interlocked.Read(ref _remoteAudioRun) != capture.Run) return "a newer remote-audio run began while it was being recorded";
            return null;
        }

        /// <summary>
        /// THE way this lane writes PC to the radio's mic input (repair round
        /// 13, Codex's #861 N1): the start's switch, the switch-back's switch
        /// and the healer's re-assert all go through here. One pinned step on
        /// the record's radio and command connection; the record's question,
        /// that its radio, connection and run are all still current (plus the
        /// caller's own, <paramref name="alsoAsk"/>), is asked before the write
        /// and again AT the transport's write, under the reader's dispatch
        /// gate. Refused, nothing was written, so nothing is owed. Returns the
        /// refusal, or null when <paramref name="write"/> ran unrefused.
        /// </summary>
        private string PcUnderRecord(MicCapture record, Func<string> alsoAsk, Action write)
        {
            string StillOurs() => CaptureNoLongerCurrent(record) ?? alsoAsk?.Invoke();
            // And once more AT THE BYTES, under the transport's write gate
            // (rulings round two, Codex's R1; MIGRATION.md item 25): a new run
            // that begins while this write waits for the gate takes the record
            // with it, so the PC must not then go out with nothing owed. Every
            // question here reads memory only.
            return StepOnPinnedTarget(record.Radio, record.Connection, () =>
            {
                string now = StillOurs();
                if (now != null) return now;
                write();
                return null;
            }, StillOurs, atTheBytes: StillOurs);
        }

        /// <summary>How long <see cref="CaptureMic"/> waits for the report gate.</summary>
        internal const int MicSnapshotBoundMs = 1000;

        /// <summary>How long the healer waits for it: it runs on the audio loop (rulings round three).</summary>
        internal const int HealCaptureBoundMs = 50;

        /// <summary>The swap was saved on <paramref name="radio"/>'s current command connection, and that connection is still up.</summary>
        private static bool OnItsOwnLiveConnection(Radio radio, MicInputSwap swap) =>
            swap.Connection is CommandConnection saved && ReferenceEquals(saved, radio.CurrentCommandConnection)
            && saved.State == CommandConnectionState.Connected;

        // ── The mic debt, repair round 9: the smaller machine ─────────────
        //
        // Directed by the coordinator 2026-11-06, after five rounds of new
        // cells: the simplest design that can never write the wrong input to
        // the wrong radio, connection or run. A debt is paid only on its OWN
        // run and connection. One that cannot be is ABANDONED, with a
        // MicPutBackWithheld line (a withheld put-back is logged only, ruled by
        // Noel 2026-11-04): never carried into a newer run, never handed to a
        // successor. The one later attempt left is the next run's start, which
        // makes the old run's put-back before it touches the mic itself (the
        // 2026-10-20 ruling for a stop that never ran), and abandons it if
        // that is refused too. The states and every transition are in the
        // round-9 report.

        /// <summary>
        /// Why the debt is void now, or null: the radio reports something other
        /// than the PC this app set (a newer choice, or the saved input itself),
        /// or it has reported a mic choice since this app set PC, even one
        /// followed by PC again (Codex's #861 B2). Reads only.
        /// </summary>
        private static string MicDebtVoid(Radio radio, MicInputSwap swap)
        {
            string now = radio.MicInput ?? "";
            if (!string.Equals(now, "PC", StringComparison.OrdinalIgnoreCase))
                return string.Equals(now, swap.Saved ?? "", StringComparison.OrdinalIgnoreCase)
                    ? "the radio already reports '" + swap.Saved + "'"
                    : "the mic input is now '" + now + "', not the PC this app set, a newer choice";
            if (swap.ChoiceReportedSince)
                return "the radio has reported another mic choice since this app set PC, which settled it";
            return null;
        }

        /// <summary>
        /// The direct put-back's write, one transition of the mic debt (round
        /// 9): PAID when the saved input really went out; VOID on a newer
        /// choice; otherwise OWED if its own run and connection are still live,
        /// or ABANDONED with a MicPutBackWithheld line. Never throws.
        /// </summary>
        /// <param name="run">The remote-audio run the decision was made in.</param>
        private void PutBackNow(Radio radio, MicInputSwap swap, string when, long run)
        {
            try
            {
                bool withheld = false, written = false, nothingToDo = false;
                string voided = null;
                MicReports.OwnWrite echo = null;   // this put-back's own echo registration (round six)
                // ONE pinned step: the radio and the connection the value was saved
                // on, the run, the input and receive, asked before the write AND at
                // the transport's write (rounds 5 to 9). The write is forced
                // (MIGRATION.md item 22), so FlexLib's cache changes only when it
                // really went out, and never over a newer report.
                string refused = StepOnPinnedTarget(radio, swap.Connection, () =>
                {
                    if (Interlocked.Read(ref _remoteAudioRun) != run) return "a newer remote-audio run has begun since it was decided";
                    voided = MicDebtVoid(radio, swap);
                    if (voided != null) return null;
                    // Saved as PC: the radio was already on PC, nothing to put back.
                    if (string.Equals(swap.Saved ?? "", "PC", StringComparison.OrdinalIgnoreCase)) { nothingToDo = true; return null; }
                    if (MicPutBackWithheld(when, swap.Saved, radio, swap.Connection)) { withheld = true; return null; }
                    // The radio echoes a mic write to its writer: registered for
                    // THIS write, and given its outcome below (rounds five, six).
                    echo = MicReports.Expect(swap.Connection as CommandConnection, swap.Saved);
                    written = radio.SendMicInput(swap.Saved);
                    return null;
                },
                // AT the transport's write, under the reader's dispatch gate. Reads only.
                () =>
                {
                    if (Interlocked.Read(ref _remoteAudioRun) != run) return "a newer remote-audio run has begun since it was decided";
                    string v = MicDebtVoid(radio, swap);
                    if (v != null) { voided = v; return v; }
                    return RestoreRefusedAtWrite(radio, swap.Connection);
                },
                // And once more AT THE BYTES, under the transport's write gate
                // (integration fix 4, Codex's #596 B4; MIGRATION.md item 25): an
                // operator's mic choice the command loop writes meanwhile changes
                // FlexLib's cache before its own write, and that write waits for
                // this gate, so it is never overtaken by this older value.
                atTheBytes: () =>
                {
                    if (Interlocked.Read(ref _remoteAudioRun) != run) return "a newer remote-audio run has begun since it was decided";
                    string v = MicDebtVoid(radio, swap);
                    if (v != null) voided = v;
                    return v;
                });
                // This write's own outcome, for its echo (round six): out only
                // when nothing refused it and the transport took it.
                echo?.Outcome(refused == null && written);

                if (voided != null)
                {
                    MicLeftOnPcSettled(radio);
                    Tracing.TraceLine("PutBackSavedMicInput (" + when + "): NOT writing '" + swap.Saved
                        + "' - " + voided + "; nothing is owed", TraceLevel.Info);
                    return;
                }
                if (refused == null && nothingToDo) return;
                if (refused == null && written)
                {
                    MicLeftOnPcSettled(radio);
                    Tracing.TraceLine("PutBackSavedMicInput (" + when + "): mic input put-back to '"
                        + swap.Saved + "' sent; the radio has not acknowledged it", TraceLevel.Info);
                    return;
                }
                KeepOwedOrAbandon(swap, when, refused ?? (withheld ? "the radio was not reporting receive" : "the transport did not take it"));
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("PutBackSavedMicInput (" + when + "): " + ex.Message, TraceLevel.Error);
            }
        }

        /// <summary>
        /// A put-back not written: OWED, back in the slot, when its own radio,
        /// connection and run are all still live and nothing newer holds the
        /// slot, and then written when the radio next reports receive on that
        /// connection; otherwise ABANDONED with a MicPutBackWithheld line. VOID
        /// when a newer choice has been reported meanwhile. Never throws.
        /// </summary>
        private void KeepOwedOrAbandon(MicInputSwap swap, string when, string why)
        {
            if (swap == null) return;
            string notKept = null, voided = null;
            long run = Interlocked.Read(ref _remoteAudioRun);
            lock (_micSwitchLock)
            {
                var radio = theRadio;
                if (radio == null || !ReferenceEquals(radio, swap.Radio)) notKept = "the radio it was saved from is no longer this one";
                else if (!OnItsOwnLiveConnection(radio, swap)) notKept = "its command connection has ended or been replaced";
                else if (run != swap.Run) notKept = "its remote-audio run " + swap.Run + " is over (run " + run + " has begun)";
                else if (_micInputSwap != null) notKept = "a newer saved mic input holds its place";
                // Not MicDebtVoid: a switch-back's raw put-back legitimately finds
                // the cache still reading the saved input (the radio has not yet
                // reported the switch's PC). Any report since this app set PC,
                // the saved input's included, is counted in ChoiceReportedSince.
                else if (NewerMicChoice(radio.MicInput, swap) || swap.ChoiceReportedSince)
                    voided = "the radio has reported another mic choice since this app set PC, which settled it";
                else
                {
                    swap.OwedSince = InterlockReports.Sequence;
                    _micInputSwap = swap;
                }
            }
            if (voided != null)
            {
                Tracing.TraceLine("PutBackSavedMicInput (" + when + "): NOT writing '" + swap.Saved
                    + "' - " + voided + "; nothing is owed", TraceLevel.Info);
                return;
            }
            if (notKept != null)
            {
                MicDebtAbandoned(swap, when, why + "; and " + notKept);
                return;
            }
            Tracing.TraceLine("MicPutBackWithheld: radio " + swap.Serial + ", PutBackSavedMicInput (" + when
                + "): NOT writing '" + swap.Saved + "' - " + why + ". It is kept as owed on this connection in run "
                + swap.Run + ", and written when the radio next reports receive", TraceLevel.Warning);
            WatchForReceive(swap);
        }

        /// <summary>
        /// A mic debt that cannot be paid on its own run and connection,
        /// abandoned: logged only (ruled by Noel 2026-11-04), never spoken, and
        /// never carried anywhere. No write is made; the line names the last
        /// mic input known for that radio, not a fresh reading (round 10, T1).
        /// </summary>
        private static void MicDebtAbandoned(MicInputSwap swap, string when, string why)
        {
            if (string.Equals(swap.Saved ?? "", "PC", StringComparison.OrdinalIgnoreCase))
            {
                Tracing.TraceLine("PutBackSavedMicInput (" + when + "): nothing owed (the saved input was PC) - " + why, TraceLevel.Info);
                return;
            }
            // What is known, and only that (round 10, Codex's T1): no write was
            // made, and FlexLib's last value for that radio, which is the radio's
            // own last report or our own last write. The current input is not
            // read from the radio here.
            string last;
            try { last = swap.Radio?.MicInput ?? "(none)"; }
            catch { last = "(unreadable)"; }
            Tracing.TraceLine("MicPutBackWithheld: radio " + swap.Serial + ", PutBackSavedMicInput (" + when
                + "): NOT writing '" + swap.Saved + "' - " + why + ". ABANDONED: no write was made, and nothing will"
                + " put it back. The last mic input known for that radio is '" + last + "'", TraceLevel.Warning);
        }

        /// <summary>The watch on the radio's reports for an owed put-back; null when none is owed.</summary>
        private Action<CommandConnection> _owedMicWatch;

        /// <summary>
        /// Retry an owed put-back when the radio reports receive on its own
        /// connection, after it went owed. Runs off the reader. The watch ends
        /// when it fires, when the slot no longer holds this debt, and at every
        /// session reset.
        /// </summary>
        private void WatchForReceive(MicInputSwap swap)
        {
            Action<CommandConnection> watch = null;
            watch = c =>
            {
                if (!ReferenceEquals(c, swap.Connection)) return;
                if (!ReferenceEquals(Volatile.Read(ref _micInputSwap), swap)) { InterlockReports.Reported -= watch; return; }
                var last = InterlockReports.LastOn(c);
                if (last == null || !last.IsReceive || last.Sequence <= swap.OwedSince) return;
                InterlockReports.Reported -= watch;
                _ = Task.Run(() => RetryOwedMicPutBack(swap));
            };
            lock (_micSwitchLock)
            {
                if (!ReferenceEquals(_micInputSwap, swap)) return;
                StopOwedMicWatch();
                _owedMicWatch = watch;
            }
            InterlockReports.Reported += watch;
            // A receive reported between going owed and the watch.
            var now = InterlockReports.LastOn(swap.Connection as CommandConnection);
            if (now != null && now.IsReceive && now.Sequence > swap.OwedSince)
                watch(swap.Connection as CommandConnection);
        }

        /// <summary>End the owed put-back's watch. Call under <see cref="_micSwitchLock"/>.</summary>
        private void StopOwedMicWatch()
        {
            var watch = _owedMicWatch;
            _owedMicWatch = null;
            if (watch != null) InterlockReports.Reported -= watch;
        }

        /// <summary>The radio reported receive: an owed put-back still held makes its write now.</summary>
        private void RetryOwedMicPutBack(MicInputSwap swap)
        {
            Action write;
            lock (_micSwitchLock)
            {
                if (!ReferenceEquals(_micInputSwap, swap)) return;
                write = PutBackSavedMicInputLocked("the radio reported receive after a withheld put-back", sameRunOnly: true);
            }
            write?.Invoke();
        }

        /// <summary>
        /// The put-back of a value the switch-back saved (#686, round five).
        /// Its "mic input PC" went out on the command queue, so this write
        /// goes on the same queue, BEHIND it: the radio takes commands in the
        /// order they are sent, so the put-back can never be overtaken by the
        /// switch it undoes. Enqueuing does not wait. If the queue is not
        /// running (the connection is ending) it is written here instead.
        /// </summary>
        private void PutBackAfterSwitchBack(Radio radio, MicInputSwap swap, PutBackPin pin, string when)
        {
            var queue = q;
            if (queue != null && queue.MainLoop)
                queue.Enqueue((FunctionDel)(() => WriteSwitchBackPutBack(radio, swap, pin, when)),
                    "MicInput put-back after switch-back");
            else
                WriteSwitchBackPutBack(radio, swap, pin, when);
        }

        /// <summary>
        /// Where a queued put-back belongs: the PC-audio session being
        /// closed, the remote-audio run, and the radio's command connection,
        /// all as they were when it was queued (#686, round six, Codex
        /// re-verify 4). A stop followed quickly by a restart on the same
        /// radio opens a NEW session whose start writes PC; the old put-back
        /// running after it would write the old input over that PC and
        /// silence the new session's transmit audio. So when it runs, it
        /// writes only if no newer session has opened and nothing else has
        /// changed.
        /// <para>Since repair round 9 a put-back that finds a newer session is
        /// ABANDONED, with a MicPutBackWithheld line: no restart takes it over
        /// (the round-seven adoption is gone with the rest of the hand-over).</para>
        /// </summary>
        private sealed class PutBackPin
        {
            public PutBackPin(Radio radio, MicInputSwap swap, long session, long run, CommandConnection connection)
            {
                Radio = radio;
                Swap = swap;
                Session = session;
                Run = run;
                Connection = connection;
            }
            public Radio Radio { get; }
            public MicInputSwap Swap { get; }
            public long Session { get; }
            public long Run { get; }
            public CommandConnection Connection { get; }
        }

        /// <summary>The switch-back put-back queued by the last stop and not
        /// yet run; null when none is owed. Read and written only under
        /// <see cref="_micSwitchLock"/> (round seven).</summary>
        private PutBackPin _queuedPutBack;

        private void WriteSwitchBackPutBack(Radio radio, MicInputSwap swap, PutBackPin pin, string when)
        {
            try
            {
                if (!ReferenceEquals(theRadio, radio) || !radio.Connected)
                {
                    Tracing.TraceLine("PutBackSavedMicInput (" + when + "): NOT writing '" + swap.Saved
                        + "' - the radio it was saved from is no longer the one connected",
                        TraceLevel.Warning);
                    return;
                }
                string stale = null;
                lock (_micSwitchLock)
                {
                    if (!ReferenceEquals(_queuedPutBack, pin))
                        stale = "a newer put-back replaced it";
                    else if (_micSessionOpen || _micSessionId != pin.Session)
                        stale = "a newer PC-audio session has opened (session " + _micSessionId
                            + (_micSessionOpen ? ", open" : ", closed") + "; queued for " + pin.Session + ")";
                    else if (Interlocked.Read(ref _remoteAudioRun) != pin.Run)
                        stale = "a newer remote-audio run has begun";
                    else if (!ReferenceEquals(radio.CurrentCommandConnection, pin.Connection))
                        stale = "the radio's command connection has changed";
                    if (stale != null && ReferenceEquals(_queuedPutBack, pin)) _queuedPutBack = null;
                }
                if (stale != null)
                {
                    MicDebtAbandoned(swap, when, stale + ", so this queued put-back belongs to a session that is over");
                    return;
                }
                // A newer choice than both the PC and the saved value is not
                // ours to overwrite and leaves no debt (repair round 4, F3), nor
                // is one reported since this app set PC (round 9, Codex's B2).
                if (NewerMicChoice(radio.MicInput, swap) || swap.ChoiceReportedSince)
                {
                    Tracing.TraceLine("PutBackSavedMicInput (" + when + "): mic input is now '" + (radio.MicInput ?? "")
                        + "', a newer choice than the PC this app set, so it is left there rather than"
                        + " restored to '" + swap.Saved + "'", TraceLevel.Info);
                    return;
                }
                string nowInput = radio.MicInput ?? "";
                if (string.Equals(nowInput, "PC", StringComparison.OrdinalIgnoreCase))
                {
                    // Its own pinned step: identity, run and receive at the write.
                    PutBackNow(radio, swap, when, pin.Run);
                }
                else if (string.Equals(nowInput, swap.Saved, StringComparison.OrdinalIgnoreCase))
                {
                    // The radio has reported nothing since the value the
                    // switch replaced, so it may be on PC without having said
                    // so yet. Send the value anyway: if the radio never
                    // switched, this asks for what it already has. FlexLib's
                    // setter would skip it (its cache already holds this
                    // value), so it goes out raw, the way the switch did.
                    // The identity, the run and the interlock are asked WITH
                    // this send, of this radio and the connection the put-back
                    // was queued on (repair rounds 2 and 5, #861 B1).
                    string command = "mic input " + (swap.Saved ?? "").ToUpperInvariant();
                    string notSent = null;
                    bool withheld = false;
                    bool rawNewer = false;
                    MicReports.OwnWrite echo = null;   // this put-back's own echo registration (round six)
                    string refused = StepOnPinnedTarget(radio, pin.Connection, () =>
                    {
                        if (Interlocked.Read(ref _remoteAudioRun) != pin.Run)
                            return "a newer remote-audio run has begun since it was queued";
                        if (MicPutBackWithheld(when, swap.Saved, radio, pin.Connection)) { withheld = true; return null; }
                        // The radio echoes a mic write to its writer: registered for
                        // THIS write, and given its outcome below (rounds five, six).
                        echo = MicReports.Expect(pin.Connection as CommandConnection, swap.Saved);
                        notSent = SendRadioCommandWithReply(radio, command, reply =>
                            Tracing.TraceLine("PutBackSavedMicInput (" + when + "): " + reply,
                                reply.Acknowledged ? TraceLevel.Info : TraceLevel.Warning));
                        return null;
                    },
                    // At the transport write (round 6, N3): the raw send leaves
                    // FlexLib's cache alone, so it still reads the radio's last
                    // word; a newer report there, or no receive, refuses.
                    () =>
                    {
                        // The run too, at the final decision (round 8, Codex's #861
                        // B4): a run begun since owns the PC; the restart adopted this.
                        if (Interlocked.Read(ref _remoteAudioRun) != pin.Run)
                            return "a newer remote-audio run has begun since it was queued";
                        // Neither the PC the switch set nor the saved value: a
                        // newer choice (round 7, Codex's B3, here too), or any
                        // choice reported since this app set PC (round 9, B2).
                        if (NewerMicChoice(radio.MicInput, swap) || swap.ChoiceReportedSince)
                        {
                            rawNewer = true;
                            return "the radio has reported another mic input since the check";
                        }
                        return RestoreRefusedAtWrite(radio, pin.Connection);
                    },
                    // At the bytes too, under the write gate (integration fix 4,
                    // Codex's #596 B4; MIGRATION.md item 25).
                    atTheBytes: () =>
                    {
                        if (Interlocked.Read(ref _remoteAudioRun) != pin.Run)
                            return "a newer remote-audio run has begun since it was queued";
                        if (!NewerMicChoice(radio.MicInput, swap) && !swap.ChoiceReportedSince) return null;
                        rawNewer = true;
                        return "the mic input has changed since the check";
                    });
                    // This write's own outcome, for its echo (round six).
                    echo?.Outcome(notSent == null && refused == null);
                    if (rawNewer)
                    {
                        MicLeftOnPcSettled(radio);
                        Tracing.TraceLine("PutBackSavedMicInput (" + when + "): NOT writing '" + swap.Saved
                            + "' - " + refused + "; nothing is owed", TraceLevel.Info);
                        return;
                    }
                    // Refused for anything but a newer choice (a carrier, the gate
                    // not had in time, a newer run, another connection): owed on
                    // its own run and connection, or abandoned (round 9).
                    if (withheld || refused != null)
                    {
                        KeepOwedOrAbandon(swap, when, refused ?? "the radio was not reporting receive");
                        return;
                    }
                    if (notSent == null) MicLeftOnPcSettled(radio);
                    Tracing.TraceLine("PutBackSavedMicInput (" + when + "): the radio has not reported the"
                        + " switch-back's PC, so '" + swap.Saved + "' is sent back regardless"
                        + (notSent == null ? "" : " - NOT sent: " + notSent),
                        notSent == null ? TraceLevel.Info : TraceLevel.Warning);
                }
                else
                {
                    Tracing.TraceLine("PutBackSavedMicInput (" + when + "): mic input is now '" + nowInput
                        + "', a newer choice than '" + swap.Saved + "', so it is left there",
                        TraceLevel.Info);
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("PutBackSavedMicInput (" + when + "): " + ex.Message, TraceLevel.Error);
            }
            finally
            {
                lock (_micSwitchLock)
                    if (ReferenceEquals(_queuedPutBack, pin)) _queuedPutBack = null;
            }
        }

        /// <summary>
        /// A PC-audio session boundary: forget every piece of mic state that
        /// belongs to the session before (#686, repair round two). Called at
        /// the start of every remote-audio run and on connect. The saved value
        /// is DISCARDED, not written, and the discard is traced. At a run start
        /// <see cref="BeginRemoteAudioRunMicState"/> has already put back a
        /// value that belongs to the same Radio, so what reaches here is one
        /// from a different radio or connection; on connect it is always a
        /// different connection. The healer's episode latch and our record
        /// of having asked for PC go with it, so a new session's divergence
        /// is reported as new.
        /// </summary>
        /// <summary>
        /// The mic-state half of a remote-audio run's start, called first
        /// thing in <c>remoteAudioProc</c>. A value still saved here means an
        /// earlier run's stop never ran (its thread was abandoned when the
        /// join timed out), and the owner's radio may still be on the PC we
        /// set. Ruled by the coordinator 2026-10-20: put it back, exactly as
        /// that stop would have - same Radio object and serial, and only while
        /// the radio still reports PC - and discard it only when it belongs to
        /// a different radio or connection. Discarding would leave the
        /// owner's radio on PC, the harm #686 exists to prevent.
        /// </summary>
        private void BeginRemoteAudioRunMicState(long run)
        {
            // The earlier run's put-back, made before this run touches the mic,
            // on the same radio and connection only; refused, it is abandoned
            // there (round 9), never carried into this run.
            PutBackSavedMicInput("remote-audio run " + run + " starting, after an earlier run's stop never ran",
                sameRunOnly: false);
            ResetPcMicSession("remote-audio run " + run + " starting");
        }

        internal void ResetPcMicSession(string why)
        {
            MicInputSwap swap;
            lock (_micSwitchLock)
            {
                swap = _micInputSwap;
                // Discarded, never kept (repair round 9): a debt belongs to its
                // own run and connection, and a session boundary ends both. The
                // round-3 keep and the next run's adoption are gone.
                _micInputSwap = null;
                StopOwedMicWatch();
                _micSessionOpen = false;
                _pcSwitchRetry = null;
            }
            if (swap != null)
                MicDebtAbandoned(swap, "ResetPcMicSession (" + why + ")", "saved from radio " + swap.Serial + " in run "
                    + swap.Run + ", and a PC-audio session boundary ends it; it is not carried into a new run or connection");
            _pcMicExpected = false;
            _pcMicDiverged = false;
            Volatile.Write(ref _pcMicSwitchQuietUntil, PcMicNoSwitchQuiet);
        }

        /// <summary>
        /// The radio now reports a microphone input that is neither the PC we
        /// set nor the value we saved: someone chose it since, and their newer
        /// choice wins (repair round 4, Codex's F3; the match-only ruling of
        /// 2026-11-02). A debt to put back the saved value is void then, and
        /// a new PC-audio run saves THIS as the original.
        /// </summary>
        private static bool NewerMicChoice(string nowInput, MicInputSwap swap)
        {
            string now = nowInput ?? "";
            return !string.Equals(now, "PC", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(now, swap.Saved ?? "", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Build the receive playback stream on <paramref name="channel"/>:
        /// construct, publish, open, and wire gain, receive processing, the
        /// recorder's heard tap and the stream-death wake. Used by the first
        /// open in <c>remoteAudioProc</c> and by the speaker's re-open
        /// (#1145, tier 2), so the two cannot drift. True when the stream
        /// opened. Never starts it.
        /// </summary>
        /// <remarks>
        /// The channel object itself is kept, never rebuilt: it carries
        /// <c>Started</c>, which still means "this PC-audio session switched
        /// the radio's mic input and owes it back", and it is the object the
        /// loop locks.
        /// </remarks>
        private bool buildSpeakerStream(audioChannelData channel, RemoteAudioWake wake)
        {
            var stream = new JJAudioStream();
            // Published FIRST, as the inline open always did, so a setter on
            // another thread (AudioPostProcessor, PcOutputVolumeDb) that runs
            // during the open writes to the new stream rather than the old.
            channel.PortAudioStream = stream;
            // Track J (#462): the callback rate is passed rather than defaulted.
            // It was a default argument nobody had ever supplied, which is how
            // the largest term in the latency budget came to be a number no one
            // had chosen. The value is still 10 — a 100 ms buffer, exactly what
            // has always shipped — but it is now named at the call site and
            // settable per direction.
            //
            // The SHIPPED profile here, deliberately, and never the transmit
            // one (#460). The only thing a profile contributes to an output
            // stream is the frame duration it sizes buffers from, and on
            // receive that duration belongs to the RADIO — it sends 10 ms
            // packets and our choice of transmit frame has nothing to say about
            // it. Passing the transmit profile would compile, behave
            // identically today, and quietly make a transmit setting reach into
            // the receive path. Everything else in a profile is an encode
            // parameter, and we do not encode on this side: an Opus packet
            // carries its own channel count, bandwidth and frame size, so the
            // decoder reads all three off the wire.
            bool opened = stream.OpenOpus(Devices.DeviceTypes.output, opusRxSampleRate,
                null, null, RxAudioCallbacksPerSecond, OpusEncodeProfile.Shipped);
            // Boost Opus output to compensate for low remote audio levels.
            // The Opus decode path bypasses FlexLib's RXGain scalar, so decoded audio
            // is at raw codec level which is typically too quiet for laptop speakers
            // (measured raw peaks ~0.02-0.10, about -35 to -20 dBFS).
            // This was a hardcoded 4.0f until Audio Arc Track A (2026-08-11); it is
            // now the operator's PC output volume — Audio menu > PC Audio, the Home
            // audio expander, or Ctrl+J V P. Default +12 dB = the historical 4x.
            //
            // The bypass claim above was VERIFIED against FlexLib, Track B
            // 2026-08-18 (#17), because it looked contradicted elsewhere: the
            // RXGain scalar (RXRemoteAudioStream.RXGain, 0-100 mapped to
            // -20..0 dB) is applied only in RXAudioStream.OnRXDataReady, on
            // the UNCOMPRESSED DataReady path. We never subscribe to
            // DataReady; the remote-audio loop polls _opusRXList — the raw VITA
            // packet payloads, untouched by any gain — and decodes with our
            // own codec. So RXGain genuinely cannot move our level in either
            // direction. Where the level actually comes from: the radio mixes
            // slices into the remote stream at each slice's radio-side
            // audio_level (the AudioGain control, 0-100), and SmartSDR's own
            // client expects to ATTENUATE what arrives (its RXGain spans
            // -20..0 dB) — so a stream that decodes below full scale is the
            // upstream design, not a defect on this side. The honest gain
            // stages are: slice AudioGain at the radio first, PC output
            // volume here second.
            stream.OutputGain = PcOutputGainFactor;
            // Wire PC-side audio processing if a pipeline has been configured
            stream.PostDecodeProcessor = _audioPostProcessor;
            stream.PostOutputObserver =
                samples => (ComputerRecorder.Current as ComputerFlacRecorder)?.ReceiveHeard(this, samples);
            // #1145: a stream that ends on its own wakes this run's loop.
            if (wake != null) stream.StreamDiedHook = wake.Signal;
            // #1145: those two setters may have run on another thread between
            // the publish and the two lines above, and then the older value
            // just written would have overwritten theirs. Read the fields once
            // more; the setters write the field before the stream, so this
            // read sees the newest.
            stream.OutputGain = PcOutputGainFactor;
            stream.PostDecodeProcessor = _audioPostProcessor;
            Tracing.TraceLine("remoteAudioProc:opusOutputChannel:" + channel.Name + " setup, OutputGain=" + stream.OutputGain + ", PostDecodeProcessor=" + (_audioPostProcessor != null ? "yes" : "none")
                + (opened ? "" : ", the stream did NOT open"), TraceLevel.Info);
            return opened;
        }

        /// <summary>
        /// How the receive channel's PortAudio stream is started and stopped.
        /// Fields only so a test can stand in for the device: a start that
        /// returns false, as <c>Audio.Start</c> does on its one-second
        /// timeout, without opening anything or making a sound (#686, repair
        /// round two). Production is exactly the call that stood here.
        /// </summary>
        private Func<audioChannelData, bool> _startOutputAudio = ch => ch.PortAudioStream.StartAudio();
        private Action<audioChannelData> _stopOutputAudio = ch => ch.PortAudioStream.StopAudio();

        private bool startOpusOutputChannel()
        {
            Tracing.TraceLine("startOpusOutputChannel:" +
                opusOutputChannel.Name + ' ' + opusOutputChannel.Started.ToString(), TraceLevel.Info);
            lock (opusOutputChannel)
            {
                opusOutputChannel.JustStarted = true; // set on each call
                opusOutputChannel.OpusChannel.RxMute = false;
                if (opusOutputChannel.Started) return true;
                // A new PC-audio session: whatever the healer reported in the
                // last one does not silence it in this one (#686, round two).
                _pcMicDiverged = false;
                _startPcRetry = null;   // J10: set below only when PC is left to try again
                if (GuardSkips("MicInput=PC for computer transmit audio"))
                {
                    // mic_input is station-global and persists (audit 1.6),
                    // so a guarded radio keeps its own microphone — which
                    // means audio from this computer will NOT modulate. That
                    // is the silent-transmit shape, so it is SAID, Critical,
                    // at the moment PC audio comes up. Nothing is saved: the
                    // stop path restores only what we swapped.
                    if (!SuppressSpeech)
                    {
                        ScreenReaderOutput.Speak(
                            Lexicon.Get("settings.guard.mic_stays"),
                            VerbosityLevel.Critical, true);
                    }
                }
                else
                {
                    // ALWAYS switch, on any radio, local or remote (#686; Noel,
                    // 2026-10-20 08:10, revising his 05:25 ruling): "If you
                    // don't own it and you connect to PC, it's got to switch
                    // it to pc for you to be able to transmit, it just needs
                    // to put it back if you don't own it." The put-back is the
                    // stop's (and a failed start's, and an abandoned run's),
                    // through PutBackSavedMicInput: same radio, same run, and
                    // only while the input is still the PC we set.
                    //
                    // Nothing is adopted from an earlier stop (repair round 9):
                    // a debt is paid in its own run or abandoned there. What the
                    // radio reports now is this run's original.
                    // The input and its history as ONE snapshot, taken before the mic
                    // lock (round 11, Codex's N1): a report that lands after it is
                    // counted after the baseline, and settles the saved value.
                    // And the swap is built from that capture alone, its radio,
                    // connection and run included (round 12, Codex's B1); if the
                    // capture failed, or no longer describes this radio,
                    // connection and run, the mic is NOT switched (round 12, B2):
                    // what could not be recorded is never changed.
                    // The start's own radio, connection and run, read BEFORE the
                    // capture: a retry is bound to these (J10), so a connection
                    // or run that changes during this start ends it rather than
                    // handing it to the replacement.
                    // Until PC is established below, it is left to try again (J10).
                    _startPcRetry = theRadio == null ? null : new PcSwitchRetry(theRadio,
                        theRadio.CurrentCommandConnection, Interlocked.Read(ref _remoteAudioRun), opusOutputChannel)
                    { ChoicesAtArming = Interlocked.Read(ref _micChoicesMade) };
                    var capture = CaptureMic(theRadio);
                    MicInputSwap leftover = null, swap = null;
                    string notChanged;
                    lock (_micSwitchLock)
                    {
                        notChanged = CaptureNoLongerCurrent(capture);
                        if (notChanged == null)
                        {
                            leftover = _micInputSwap;
                            StopOwedMicWatch();
                            swap = new MicInputSwap(capture, madeBySwitchBack: false);
                            _micInputSwap = swap;
                        }
                    }
                    if (leftover != null)
                        MicDebtAbandoned(leftover, "a new PC-audio start", "a new start in the same run saves its own original");
                    if (notChanged != null)
                    {
                        Tracing.TraceLine("startOpusOutputChannel: NOT switching the mic input to PC yet - " + notChanged
                            + "; nothing is owed, and it is tried again once a second until the radio is on PC (J10)",
                            TraceLevel.Warning);
                    }
                    else if (string.Equals(capture.Input ?? "", "PC", StringComparison.OrdinalIgnoreCase))
                    {
                        _pcMicExpected = true;   // already PC: nothing to switch, nothing to put back
                        _startPcRetry = null;
                    }
                    else
                    {
                        // The choice baseline was taken in the capture, before this
                        // PC goes out (round 10, N1). The PC goes to the captured
                        // radio and connection only (round 12, B1).
                        bool written = false;
                        // Under the record's authority AT the write (round 13, N1): a
                        // run begun or a connection replaced since refuses it.
                        string refused = PcUnderRecord(capture, null, () => written = capture.Radio.SendMicInput("PC"));
                        if (refused == null && written)
                        {
                            // Remember that WE asked for PC, so the loop can tell a
                            // silent revert from a deliberate operator choice. See
                            // checkPcMicSelection.
                            _pcMicExpected = true;
                            _startPcRetry = null;
                        }
                        else
                        {
                            // Nothing changed, so nothing is owed.
                            lock (_micSwitchLock)
                                if (ReferenceEquals(_micInputSwap, swap)) _micInputSwap = null;
                            Tracing.TraceLine("startOpusOutputChannel: the switch to PC was NOT written - "
                                + (refused ?? "the transport did not take it") + "; nothing is owed, and it is tried"
                                + " again once a second until the radio is on PC (J10)", TraceLevel.Warning);
                        }
                    }
                }
                // `RXGain = 50` stood here until Track B 2026-08-18 (#17)
                // and was a no-op twice over: 50 is the property's default so
                // the setter's changed-guard did nothing, and the scalar it
                // feeds is applied only on FlexLib's uncompressed DataReady
                // path, which this app never subscribes to (we poll the raw
                // Opus packet list and decode ourselves — see the verified
                // note at the OutputGain setup above). Removed rather than
                // kept, because a line that reads like a volume control and
                // controls nothing is exactly the description drift this
                // codebase hunts.
                // A start that fails - Audio.Start's one-second timeout, or a
                // throw - leaves no PC-audio session, and the stop that
                // remoteDone runs returns early for a channel that never
                // started. So the put-back happens HERE, on the stop's own
                // terms, or the owner's radio is left on PC (#686, round two).
                bool started = false;
                try
                {
                    started = _startOutputAudio(opusOutputChannel);
                }
                finally
                {
                    opusOutputChannel.Started = started;
                    if (!started)
                    {
                        _pcMicExpected = false;
                        PutBackSavedMicInput("PC audio did not start");
                    }
                    else
                    {
                        PcSwitchRetry retry = null;
                        lock (_micSwitchLock)
                        {
                            _micSessionOpen = true;
                            Interlocked.Increment(ref _micSessionId);
                            // J10: a PC this start could not record or write is
                            // tried again, bound to THIS session, run, radio and
                            // connection (ruled by Noel 2026-11-06 11:28).
                            retry = _startPcRetry;
                            _startPcRetry = null;
                            if (retry != null)
                            {
                                retry.Session = _micSessionId;
                                retry.StartedAt = _pcMicCheckClock();
                                _pcSwitchRetry = retry;
                            }
                        }
                        if (retry != null) StartPcSwitchRetry(retry);
                    }
                }
                if (!opusOutputChannel.Started)
                {
                    Tracing.TraceLine("startOpusOutputChannel portAudio didn't start", TraceLevel.Error);
                }
            }
            return opusOutputChannel.Started;
        }

        // ── J10: PC audio keeps trying until the radio is on PC ────────────
        //
        // RULED by Noel 2026-11-06 11:28 (night question J10): "if PC audio
        // starts and it can't record the mic input I'd keep trying until you
        // can verify that the mic is set to PC." It replaces round 12's
        // "change nothing, log a line" for a start.
        //
        // ROUND 12'S REASON IS KEPT, NOT REOPENED. Round 12 (Codex's #861 B2)
        // refused to write PC when the input could not be recorded, because a
        // PC written without a record has no put-back, or a wrong one: the
        // owner's radio left on PC, or an input from another radio or
        // connection written back. So every attempt here is a whole start's
        // switch, from a FRESH record: CaptureMic in one step, the swap built
        // from that capture alone, installed only while its radio, connection
        // and run are current, and PC written only through PcUnderRecord,
        // which asks the record's question again at the transport's write.
        // Nothing is written that was not recorded, on any attempt.
        //
        // BOUNDED by the start it belongs to: it stops when PC audio stops (the
        // session it was armed in closes), when a newer run begins, when the
        // radio or its command connection changes or drops, when the change-
        // nothing hold is armed, or when another route (the Radio menu's switch
        // back) has recorded and switched the input itself. One attempt a
        // second at most, off the audio thread (CaptureMic can wait up to a
        // second for the report gate, which the audio loop must never do), and
        // every attempt traced. Nothing new is spoken while it tries: whether to
        // say anything is a question for Noel.
        //
        // "VERIFIED": a recorded capture that reads PC, or the PC written under
        // the record, which changes FlexLib's reading only once the write really
        // went out (MIGRATION.md item 22) - the same standard as an ordinary
        // start. The healer (checkPcMicSelection) then watches the radio's own
        // reports for the rest of the session, as it does after every start.

        /// <summary>One start's retry of its PC switch (J10), bound to that start.</summary>
        internal sealed class PcSwitchRetry
        {
            public PcSwitchRetry(Radio radio, CommandConnection connection, long run, object channel)
            {
                Channel = channel ?? new object();
                Radio = radio;
                Connection = connection;
                Run = run;
            }
            public Radio Radio { get; }
            public CommandConnection Connection { get; }
            public long Run { get; }
            /// <summary>The PC-audio session it belongs to, set when the start opens it.</summary>
            public long Session { get; set; }
            /// <summary>The receive channel the start and its stop lock; an attempt's switch takes it too.</summary>
            public object Channel { get; }
            /// <summary>Attempts made so far, the start's own not counted.</summary>
            public int Attempts;
            /// <summary>
            /// The operator's deliberate mic choices (<see cref="MicSource"/>) when
            /// it was made (round five, Codex's re-check M1): a choice since ends
            /// it, at any attempt, at the write and at the bytes.
            /// </summary>
            public long ChoicesAtArming { get; set; }
            /// <summary>When it was armed, on the healer's clock (J20's five seconds count from here).</summary>
            public long StartedAt { get; set; }
            /// <summary>J20's sentence has been said for this retry.</summary>
            public bool SaidStillSwitching;
            /// <summary>
            /// Armed by the Radio menu's Switch Mic Input Back to PC (J21), not a
            /// start: PC may already be expected, and its record replaces the one
            /// in force, as the switch back's own does.
            /// </summary>
            public bool FromSwitchBack { get; set; }
        }

        // ── J20, ruled by Noel 2026-11-06 16:34: "Still switching mic to PC" ──
        //
        // Silent for the first five seconds of a retry (J10's or J21's), then
        // said once, in his wording, so a stuck switch is not silent forever.

        /// <summary>How long a retry stays silent before J20's sentence.</summary>
        internal const long PcSwitchStillMs = 5000;

        /// <summary>The last J20 sentence handed to speech, or null. Set before the speech gate. For tests.</summary>
        internal string LastPcSwitchStillReport { get; private set; }

        /// <summary>How many J20 sentences have been handed to speech. For tests.</summary>
        internal int PcSwitchStillReports { get; private set; }

        /// <summary>A retry's attempt will try again: after five seconds, say so once. Never under a lock.</summary>
        private void NoteStillSwitching(PcSwitchRetry retry)
        {
            if (retry.SaidStillSwitching) return;
            if (_pcMicCheckClock() - retry.StartedAt < PcSwitchStillMs) return;
            retry.SaidStillSwitching = true;
            string text = Lexicon.Get("audio.mic.still_switching_to_pc");
            LastPcSwitchStillReport = text;
            PcSwitchStillReports++;
            MicSwitchSpeechProbe?.Invoke(text);
            Tracing.TraceLine("PcSwitchRetry: still not on PC after " + PcSwitchStillMs + " ms; said \"" + text + "\"", TraceLevel.Info);
            if (!SuppressSpeech)
                ScreenReaderOutput.Speak(text, Speech.SpeechIntent.Queue, VerbosityLevel.Critical,
                    subject: Speech.SpeechSubject.PcMicStillSwitching);
        }

        /// <summary>
        /// The operator's deliberate mic choices through JJ Flexible
        /// (<see cref="MicSource"/>), counted (round five, Codex's re-check M1).
        /// A retry carries an older intent and never overrides a newer choice.
        /// </summary>
        private long _micChoicesMade;

        /// <summary>
        /// The operator chose a mic input: any retry armed, or about to be,
        /// is over (round five, M1). Called before the choice's own write is queued.
        /// </summary>
        private void NoteOperatorMicChoice(string value)
        {
            Interlocked.Increment(ref _micChoicesMade);
            PcSwitchRetry ended;
            lock (_micSwitchLock)
            {
                ended = _pcSwitchRetry;
                _pcSwitchRetry = null;
            }
            if (ended != null)
                Tracing.TraceLine("PcSwitchRetry: ended - the operator chose mic input '" + value + "'; nothing more is written for it",
                    TraceLevel.Info);
        }

        /// <summary>The retry in force, or null. Written under <see cref="_micSwitchLock"/>.</summary>
        private PcSwitchRetry _pcSwitchRetry;

        /// <summary>
        /// The retry a start in progress will arm when its session opens: its own
        /// radio, connection and run, read BEFORE its capture, so a connection or
        /// run that changes during the start ends it rather than handing it to the
        /// replacement. Only the start touches it, under the receive channel's lock.
        /// </summary>
        private PcSwitchRetry _startPcRetry;

        /// <summary>How long between attempts. Never less: the retry must not loop hot.</summary>
        internal const int PcSwitchRetryMs = 1000;

        /// <summary>The wait between attempts; tests park it so they can make each attempt themselves.</summary>
        internal Func<int, Task> PcSwitchRetryDelay = ms => Task.Delay(ms);

        /// <summary>The retry's own task, for tests and the trace. Never faults.</summary>
        internal Task PcSwitchRetryTask { get; private set; } = Task.CompletedTask;

        /// <summary>What one attempt did.</summary>
        internal enum PcSwitchAttempt { TryAgain, OnPc, Stopped }

        /// <summary>
        /// J21: arm the J10 retry for a switch back that could not record the
        /// input in time, bound to the session it was pressed in, this radio,
        /// its connection and the run. False when that session is no longer open.
        /// </summary>
        private bool ArmSwitchBackRetry(Radio radio, long pressedInSession, long choicesAtPress)
        {
            PcSwitchRetry retry;
            lock (_micSwitchLock)
            {
                if (!_micSessionOpen || _micSessionId != pressedInSession || !ReferenceEquals(theRadio, radio)) return false;
                retry = new PcSwitchRetry(radio, radio.CurrentCommandConnection, Interlocked.Read(ref _remoteAudioRun),
                    (object)opusOutputChannel ?? new object())
                {
                    // The PRESS's authority, never a count read after the capture's
                    // wait (round six, Codex's re-check M2): a choice made during
                    // that wait ends this retry rather than being adopted by it.
                    ChoicesAtArming = choicesAtPress,
                    Session = pressedInSession,
                    FromSwitchBack = true,
                    StartedAt = _pcMicCheckClock(),
                };
                _pcSwitchRetry = retry;
            }
            StartPcSwitchRetry(retry);
            return true;
        }

        private void StartPcSwitchRetry(PcSwitchRetry retry)
        {
            Tracing.TraceLine("PcSwitchRetry: PC audio started without switching the mic input to PC; trying again every "
                + PcSwitchRetryMs + " ms in session " + retry.Session + ", run " + retry.Run + ", until the radio is on PC",
                TraceLevel.Info);
            PcSwitchRetryTask = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        await PcSwitchRetryDelay(PcSwitchRetryMs).ConfigureAwait(false);
                        if (TryPcSwitchOnce(retry) != PcSwitchAttempt.TryAgain) return;
                    }
                }
                catch (Exception ex)
                {
                    Tracing.TraceLine("PcSwitchRetry: stopped - " + ex.Message, TraceLevel.Error);
                }
            });
        }

        /// <summary>Why <paramref name="retry"/> is over, or null. Reads only; no lock.</summary>
        private string PcSwitchRetryOver(PcSwitchRetry retry)
        {
            if (!ReferenceEquals(Volatile.Read(ref _pcSwitchRetry), retry)) return "PC audio has stopped, a newer start replaced it, or the operator chose a mic input";
            if (Interlocked.Read(ref _micChoicesMade) != retry.ChoicesAtArming) return "the operator has chosen a mic input since it was armed";
            if (!_micSessionOpen || Interlocked.Read(ref _micSessionId) != retry.Session) return "the PC-audio session it was started for has ended";
            if (Interlocked.Read(ref _remoteAudioRun) != retry.Run) return "a newer remote-audio run has begun";
            if (!ReferenceEquals(theRadio, retry.Radio)) return "the radio has changed";
            var connection = retry.Radio.CurrentCommandConnection;
            if (retry.Connection == null || !ReferenceEquals(connection, retry.Connection)
                || connection.State != CommandConnectionState.Connected)
                return "the radio's command connection has dropped or been replaced";
            if (ChangeNothingActive) return "the change-nothing hold is armed";
            return null;
        }

        /// <summary>
        /// One attempt of a start's PC switch (J10): a fresh record, then PC
        /// under it, exactly as the start makes it. Never throws.
        /// </summary>
        internal PcSwitchAttempt TryPcSwitchOnce(PcSwitchRetry retry)
        {
            var result = TryPcSwitchOnceCore(retry);
            if (result == PcSwitchAttempt.TryAgain) NoteStillSwitching(retry);   // J20, outside every lock
            return result;
        }

        private PcSwitchAttempt TryPcSwitchOnceCore(PcSwitchRetry retry)
        {
            int attempt = Interlocked.Increment(ref retry.Attempts);
            string head = "PcSwitchRetry: attempt " + attempt + ": ";
            try
            {
                string over = PcSwitchRetryOver(retry);
                if (over != null) return StopPcSwitchRetry(retry, head + "stopped - " + over);
                var capture = CaptureMic(retry.Radio);
                // The rest under the receive channel's lock, as the start makes
                // its switch and the stop its put-back: a stop cannot read the
                // mic input between this PC going out and FlexLib's reading of
                // it, and so decide its put-back is void while the radio is on
                // PC (self re-check). Never the capture above, which can wait
                // a second for the report gate.
                lock (retry.Channel)
                {
                    MicInputSwap swap = null, replacedBySwitchBack = null;
                    string notRecorded = null;
                    lock (_micSwitchLock)
                    {
                        over = PcSwitchRetryOver(retry);
                        if (over == null)
                        {
                            notRecorded = CaptureNoLongerCurrent(capture);
                            if (notRecorded == null && !ReferenceEquals(capture.Connection, retry.Connection))
                                over = "the record was taken on another command connection";
                            else if (notRecorded == null)
                            {
                                if (retry.FromSwitchBack)
                                {
                                    // J21: the switch back's own retry records as the
                                    // switch back does: its record replaces the one in
                                    // force, which comes back if PC is not written.
                                    replacedBySwitchBack = _micInputSwap;
                                    swap = new MicInputSwap(capture, madeBySwitchBack: true);
                                    _micInputSwap = swap;
                                }
                                // Another route recorded and switched it (the switch back):
                                // its record stands, and this retry is done.
                                else if (_micInputSwap != null || _pcMicExpected)
                                    over = "the mic input has been recorded and switched by another route";
                                else
                                {
                                    swap = new MicInputSwap(capture, madeBySwitchBack: false);
                                    _micInputSwap = swap;
                                }
                            }
                        }
                    }
                    if (over != null) return StopPcSwitchRetry(retry, head + "stopped - " + over);
                    if (notRecorded != null)
                    {
                        if (capture.Recorded)
                            return StopPcSwitchRetry(retry, head + "stopped - " + notRecorded);
                        Tracing.TraceLine(head + notRecorded + "; nothing written; trying again in " + PcSwitchRetryMs + " ms",
                            TraceLevel.Warning);
                        return PcSwitchAttempt.TryAgain;
                    }
                    if (string.Equals(capture.Input ?? "", "PC", StringComparison.OrdinalIgnoreCase))
                    {
                        _pcMicExpected = true;
                        return EndPcSwitchRetry(retry, head + "the radio reports PC; nothing to switch, nothing to put back");
                    }
                    bool written = false;
                    // Its own record must still be the one installed at the bytes:
                    // a new run's put-back takes it (R1).
                    string refused = PcUnderRecord(capture,
                        () => PcSwitchRetryOver(retry)
                              ?? (ReferenceEquals(Volatile.Read(ref _micInputSwap), swap) ? null : "its record has been taken by a newer run's start"),
                        () => written = capture.Radio.SendMicInput("PC"));
                    if (refused == null && written)
                    {
                        _pcMicExpected = true;
                        if (retry.FromSwitchBack)
                        {
                            // A new episode, and the short quiet, as the switch back starts them.
                            _pcMicDiverged = false;
                            Volatile.Write(ref _pcMicSwitchQuietUntil, _pcMicCheckClock() + PcMicSwitchQuietMs);
                        }
                        return EndPcSwitchRetry(retry, head + "mic input '" + capture.Input + "' recorded and PC written; the stop puts '"
                            + capture.Input + "' back");
                    }
                    lock (_micSwitchLock)
                        if (ReferenceEquals(_micInputSwap, swap)) _micInputSwap = replacedBySwitchBack;
                    if (PcSwitchRetryOver(retry) is string gone)
                        return StopPcSwitchRetry(retry, head + "PC NOT written - " + (refused ?? "the transport did not take it")
                            + "; stopped - " + gone);
                    Tracing.TraceLine(head + "PC NOT written - " + (refused ?? "the transport did not take it")
                        + "; nothing is owed; trying again in " + PcSwitchRetryMs + " ms", TraceLevel.Warning);
                    return PcSwitchAttempt.TryAgain;
                }
            }
            catch (Exception ex)
            {
                return StopPcSwitchRetry(retry, head + "stopped - " + ex.Message);
            }
        }

        private PcSwitchAttempt EndPcSwitchRetry(PcSwitchRetry retry, string line)
        {
            lock (_micSwitchLock) if (ReferenceEquals(_pcSwitchRetry, retry)) _pcSwitchRetry = null;
            Tracing.TraceLine(line, TraceLevel.Info);
            return PcSwitchAttempt.OnPc;
        }

        private PcSwitchAttempt StopPcSwitchRetry(PcSwitchRetry retry, string line)
        {
            lock (_micSwitchLock) if (ReferenceEquals(_pcSwitchRetry, retry)) _pcSwitchRetry = null;
            Tracing.TraceLine(line + "; the mic input is not switched", TraceLevel.Warning);
            return PcSwitchAttempt.Stopped;
        }

        /// <summary>What the Radio menu's Switch Mic Input Back to PC did at
        /// the press, and later what its queued half and the radio's answer
        /// did.</summary>
        public enum MicSwitchBackOutcome
        {
            /// <summary>The switch to PC is queued, and then sent. Nothing is
            /// claimed about what the radio then does until it answers.</summary>
            Switching,
            /// <summary>No radio connected.</summary>
            NoRadio,
            /// <summary>The change-nothing hold is armed; the hold spoke. At
            /// the press, or in the queued half when the hold was armed while
            /// the switch waited in the queue.</summary>
            Held,
            /// <summary>Computer audio is not running, so there is nothing to
            /// switch back for.</summary>
            PcAudioNotRunning,
            /// <summary>The radio already reports PC.</summary>
            AlreadyPc,
            /// <summary>Only from the queued write, never at the press: the
            /// PC-audio session the press was made in ended before the write
            /// ran, so nothing was written.</summary>
            SessionChanged,
            /// <summary>Only from the radio's answer: it refused the switch,
            /// or the command could not be sent, and the operator was told
            /// once.</summary>
            RefusedByRadio,
            /// <summary>
            /// Only from the queued write: the mic input could not be recorded
            /// in one step, or the radio or its connection changed while it was
            /// being recorded, so nothing was switched (repair round 12, Codex's
            /// #861 B2).
            /// </summary>
            NotRecorded,
            /// <summary>
            /// Only from the queued write (round six, Codex's re-check M2): the
            /// operator chose a mic input themselves after the press, so the
            /// press no longer has authority; nothing was switched or armed.
            /// </summary>
            ChosenSince,
        }

        /// <summary>The outcome and the sentence to speak for it. The
        /// sentence is null only for <see cref="MicSwitchBackOutcome.Held"/>,
        /// whose refusal the hold has already spoken.</summary>
        public sealed class MicSwitchBackResult
        {
            public MicSwitchBackResult(MicSwitchBackOutcome outcome, string sentence)
            {
                Outcome = outcome;
                Sentence = sentence;
            }
            public MicSwitchBackOutcome Outcome { get; }
            public string Sentence { get; }
        }

        /// <summary>
        /// The PC-audio session open right now, as a token. The Radio menu
        /// reads it ON THE UI THREAD at the press and hands it to
        /// <see cref="SwitchMicInputBackToPc"/>, so the press is bound to the
        /// session it was made in rather than whichever one is open when the
        /// work finally runs (Codex re-verify 2).
        /// </summary>
        public long PcMicSessionToken => Interlocked.Read(ref _micSessionId);

        /// <summary>What the last queued switch-back write did, for the
        /// trace's reader and for tests; null until one has run.</summary>
        internal MicSwitchBackOutcome? LastQueuedMicSwitchBack { get; private set; }

        /// <summary>What the reply callback last did with the radio's answer
        /// to a switch-back, in words, for the trace's reader and for tests;
        /// null until an answer has arrived.</summary>
        internal string LastMicSwitchBackReply { get; private set; }

        /// <summary>
        /// Test seam, null in production: called with each sentence the
        /// switch-back speaks on its own account, immediately before the
        /// <c>SuppressSpeech</c> gate and the Critical speak, so a test can
        /// count what the operator would hear and see which thread state it
        /// was spoken in (#686, round five).
        /// </summary>
        internal Action<string> MicSwitchSpeechProbe { get; set; }

        /// <summary>The command FlexLib's own <c>Radio.MicInput</c> setter
        /// sends for PC: <c>"mic input " + value.ToUpper()</c>.</summary>
        private const string MicInputPcCommand = "mic input PC";

        /// <summary>
        /// One switch-back in flight, pinned the way full duplex pins its
        /// decision: the radio, its command connection and the session it
        /// was made in, plus the bookkeeping it replaced, so a refusal can
        /// put exactly that back.
        /// </summary>
        private sealed class MicSwitchAttempt
        {
            public MicSwitchAttempt(Radio radio, long session, MicInputSwap swap,
                MicInputSwap priorSwap, bool priorExpected)
            {
                Radio = radio;
                Connection = radio?.CurrentCommandConnection;
                Session = session;
                Swap = swap;
                PriorSwap = priorSwap;
                PriorExpected = priorExpected;
            }
            public Radio Radio { get; }
            public CommandConnection Connection { get; }
            public long Session { get; }
            public MicInputSwap Swap { get; }
            public MicInputSwap PriorSwap { get; }
            public bool PriorExpected { get; }
        }

        /// <summary>
        /// Radio menu, Switch Mic Input Back to PC (#686; Noel, 2026-10-20
        /// 07:55, 08:09, 09:41 and 12:28). <b>It is verified the way full
        /// duplex is:</b> "we just do the change and verify later then
        /// automatically speak it." The press answers at once, the switch
        /// goes out on the command queue, and the radio's answer arrives a
        /// second or so later; nothing waits for it.
        /// <list type="bullet">
        /// <item><b>Bound to the session it was pressed in.</b> The caller
        /// passes the session token it read at the press; the queued half
        /// checks it, and if computer audio stopped (and perhaps started
        /// again) in between, it writes nothing and says so.</item>
        /// <item><b>The hold is asked again when the switch runs</b>, because
        /// it can be armed while the switch waits in the queue.</item>
        /// <item><b>Sent with a reply, never through FlexLib's setter.</b> The
        /// setter writes its cache before it sends and discards the radio's
        /// answer, so a refusal would leave the cache reading PC and the
        /// healer blind. Sent on the reply-bearing path, the cache changes
        /// only when the radio's own <c>mic_selection</c> status says so, and
        /// the answer comes back to <see cref="OnMicSwitchBackReply"/>:
        /// silent on acceptance, silent (traced) when it never comes, and
        /// spoken ONCE on a refusal.</item>
        /// <item><b>The restore bookkeeping</b> is updated under
        /// <see cref="_micSwitchLock"/> before the send: the input the switch
        /// replaced becomes the value the stop puts back. A refusal puts the
        /// earlier bookkeeping back, so the stop restores nothing that was
        /// never changed.</item>
        /// </list>
        /// Allowed on a radio not declared Mine, because pressing it is the
        /// operator's own explicit choice; the hold still wins.
        /// </summary>
        /// <param name="pressedInSession">The <see cref="PcMicSessionToken"/>
        /// read at the press.</param>
        public MicSwitchBackResult SwitchMicInputBackToPc(long pressedInSession)
        {
            var radio = theRadio;
            // The command queue drops a write made outside its main loop, so
            // "switching" would be a promise nothing keeps.
            if (radio == null || !IsConnected || q == null || !q.MainLoop)
                return new MicSwitchBackResult(MicSwitchBackOutcome.NoRadio, Lexicon.Get("connect.command_needs_radio"));
            if (GuardRefuses("settings.guard.action.mic_input_pc"))
                return new MicSwitchBackResult(MicSwitchBackOutcome.Held, null);
            lock (_micSwitchLock)
            {
                if (!_micSessionOpen || _micSessionId != pressedInSession)
                    return new MicSwitchBackResult(MicSwitchBackOutcome.PcAudioNotRunning,
                        Lexicon.Get("audio.mic.switch_back_no_pc_audio"));
            }
            if (string.Equals(radio.MicInput ?? "", "PC", StringComparison.OrdinalIgnoreCase))
                return new MicSwitchBackResult(MicSwitchBackOutcome.AlreadyPc,
                    Lexicon.Get("audio.mic.switch_back_already_pc"));

            // The press's authority, read HERE and carried to every later step
            // (round six, Codex's re-check M2).
            long choicesAtPress = Interlocked.Read(ref _micChoicesMade);
            q.Enqueue((FunctionDel)(() => RunQueuedMicSwitchBack(radio, pressedInSession, choicesAtPress)), "MicInput switch-back");
            return new MicSwitchBackResult(MicSwitchBackOutcome.Switching,
                Lexicon.Get("audio.mic.switch_back_switching"));
        }

        /// <summary>The queued half of <see cref="SwitchMicInputBackToPc"/>,
        /// run by the command queue. Decides and updates the bookkeeping
        /// under the lock; sends and speaks after releasing it.</summary>
        private void RunQueuedMicSwitchBack(Radio radio, long pressedInSession, long choicesAtPress)
        {
            MicSwitchBackOutcome outcome;
            MicSwitchAttempt attempt = null;
            string before = null;
            long sessionNow;
            bool sessionOpenNow;
            // The input and its history, radio, connection and run as ONE
            // capture (rounds 11 and 12, Codex's N1, B1 and B2), before the mic
            // lock. Not recorded, or no longer this radio and connection: the
            // switch is not made.
            var capture = CaptureMic(radio);
            string notRecorded = null;
            lock (_micSwitchLock)
            {
                sessionNow = _micSessionId;
                sessionOpenNow = _micSessionOpen;
                if (!_micSessionOpen || _micSessionId != pressedInSession || !ReferenceEquals(theRadio, radio))
                    outcome = MicSwitchBackOutcome.SessionChanged;
                // The operator chose since the press, perhaps while this waited
                // to record (round six, M2): the press has no authority left.
                else if (Interlocked.Read(ref _micChoicesMade) != choicesAtPress)
                    outcome = MicSwitchBackOutcome.ChosenSince;
                else if ((notRecorded = CaptureNoLongerCurrent(capture)) != null)
                    outcome = MicSwitchBackOutcome.NotRecorded;
                // Asked again HERE, together with the bookkeeping: the hold
                // can be armed while the switch waits in the queue (Codex
                // re-verify 3, blocker 1). It is spoken below, once.
                else if (ChangeNothingActive)
                    outcome = MicSwitchBackOutcome.Held;
                else
                {
                    before = capture.Input ?? "";
                    if (string.Equals(before, "PC", StringComparison.OrdinalIgnoreCase))
                        outcome = MicSwitchBackOutcome.AlreadyPc;
                    else
                    {
                        var swap = new MicInputSwap(capture, madeBySwitchBack: true);
                        attempt = new MicSwitchAttempt(radio, pressedInSession, swap, _micInputSwap, _pcMicExpected);
                        _micInputSwap = swap;
                        _pcMicExpected = true;     // intent, as MicSource marks it
                        // A new episode, as MicSource resets it, and a short
                        // quiet while the switch is in flight so the healer
                        // does not announce the same input again as news. The
                        // quiet is a deadline on the healer's own clock, not
                        // a latch, so it cannot stay set (round six): the
                        // radio's answer ends it at once, and nothing waits
                        // on it.
                        _pcMicDiverged = false;
                        Volatile.Write(ref _pcMicSwitchQuietUntil, _pcMicCheckClock() + PcMicSwitchQuietMs);
                        outcome = MicSwitchBackOutcome.Switching;
                    }
                }
                LastQueuedMicSwitchBack = outcome;
            }

            switch (outcome)
            {
                case MicSwitchBackOutcome.ChosenSince:
                    // Their own choice is announced as theirs; nothing more is said here.
                    Tracing.TraceLine("SwitchMicInputBackToPc: the operator chose a mic input after the press"
                        + " - nothing written, no retry", TraceLevel.Info);
                    return;
                case MicSwitchBackOutcome.SessionChanged:
                    Tracing.TraceLine("SwitchMicInputBackToPc: pressed in PC-audio session " + pressedInSession
                        + "; by the time the write ran, session " + sessionNow
                        + (sessionOpenNow ? " is open" : " has closed")
                        + (ReferenceEquals(theRadio, radio) ? "" : " on a different radio")
                        + " - nothing written", TraceLevel.Warning);
                    SpeakMicSwitchBack(Lexicon.Get("audio.mic.switch_back_session_changed"));
                    return;
                case MicSwitchBackOutcome.Held:
                    // GuardRefuses traces and speaks the hold's own refusal,
                    // the same sentence a press under the hold hears. The
                    // press found the hold lifted and spoke nothing, so this
                    // is the only time it is said.
                    if (!GuardRefuses("settings.guard.action.mic_input_pc"))
                        Tracing.TraceLine("SwitchMicInputBackToPc: the hold was armed when the switch ran and"
                            + " lifted a moment later - nothing written", TraceLevel.Warning);
                    return;
                case MicSwitchBackOutcome.AlreadyPc:
                    Tracing.TraceLine("SwitchMicInputBackToPc: already PC when the write ran - nothing written",
                        TraceLevel.Info);
                    return;
                case MicSwitchBackOutcome.NotRecorded:
                    // Round 12 (Codex's B2): what could not be recorded is never
                    // changed. J21 (ruled by Noel 2026-11-06 16:35): when it could not
                    // be recorded IN TIME, the switch back keeps trying as PC audio's
                    // start does (J10), with the same bounds and at-the-bytes checks,
                    // instead of refusing. A radio, connection or run that changed
                    // under it is still refused, as before.
                    if (!capture.Recorded && ArmSwitchBackRetry(radio, pressedInSession, choicesAtPress))
                    {
                        Tracing.TraceLine("SwitchMicInputBackToPc: " + notRecorded + "; nothing written yet, and it is tried"
                            + " again once a second until the radio is on PC (J21)", TraceLevel.Warning);
                        return;
                    }
                    Tracing.TraceLine("SwitchMicInputBackToPc: NOT switching - " + notRecorded + "; nothing written",
                        TraceLevel.Warning);
                    SpeakMicSwitchBack(Lexicon.Get("audio.mic.switch_back_refused"));
                    return;
            }

            // The same text FlexLib's MicInput setter sends, through the
            // reply-bearing path, so the radio's answer comes back and the
            // cache is left for the radio's own status to change.
            // Under the record's authority AT the write (round 13, Codex's N1):
            // the switch-back's PC goes only to the recorded radio and
            // connection, in the recorded run, while the session it was pressed
            // in is still open. Refused at the write, it was not sent.
            string notSent = null;
            string refusedAtWrite = PcUnderRecord(capture,
                () => !_micSessionOpen || _micSessionId != pressedInSession ? "the PC-audio session it was pressed in has ended"
                    : Interlocked.Read(ref _micChoicesMade) != choicesAtPress ? "the operator has chosen a mic input since the press"
                    : null,
                () => notSent = SendRadioCommandWithReply(radio, MicInputPcCommand, reply => OnMicSwitchBackReply(attempt, reply)));
            notSent ??= refusedAtWrite;
            Tracing.TraceLine("SwitchMicInputBackToPc: mic input '" + before + "', "
                + (notSent == null ? "'" + MicInputPcCommand + "' sent at the operator's request; the radio's answer will"
                    + " follow, and the stop will put '" + before + "' back"
                    : "'" + MicInputPcCommand + "' NOT sent: " + notSent),
                notSent == null ? TraceLevel.Info : TraceLevel.Warning);
            if (notSent != null)
            {
                OnMicSwitchBackReply(attempt, null, notSent);
                // Nothing was written, so nothing is owed (round 13): a swap the
                // undo above left in place (its session or radio had changed)
                // is removed too.
                lock (_micSwitchLock)
                    if (ReferenceEquals(_micInputSwap, attempt.Swap)) _micInputSwap = null;
            }
            // No rebase after the send (round 10, Codex's N1): the baseline is the
            // swap's, taken before this PC went out.
        }

        /// <summary>
        /// The radio's answer to a switch-back, on FlexLib's receive thread,
        /// a second or so after the press (#686, round five). Code 0: the
        /// radio accepted, and nothing more is said. Anything else, or a
        /// command that never went out (<paramref name="notSent"/>): if the
        /// same session is still open on the same radio and connection, and
        /// this switch is still the latest, its bookkeeping is undone and the
        /// operator is told ONCE. A late answer for a session, radio or
        /// connection that has gone, or one a newer switch superseded, is
        /// traced and does nothing. An answer that never comes is the trace
        /// of the send alone, as full duplex treats absence.
        /// </summary>
        private void OnMicSwitchBackReply(MicSwitchAttempt attempt, Radios.StationConnect.CommandReply reply, string notSent = null)
        {
            string what = reply?.ToString() ?? ("not sent: " + notSent);
            bool refused = reply == null || !reply.Acknowledged;
            string skipped = null;
            lock (_micSwitchLock)
            {
                var radio = attempt.Radio;
                if (!refused && _micSessionOpen && _micSessionId == attempt.Session
                    && ReferenceEquals(theRadio, radio) && ReferenceEquals(_micInputSwap, attempt.Swap))
                {
                    // Accepted and still current: the quiet ends, and the
                    // healer judges the next report normally (round six).
                    Volatile.Write(ref _pcMicSwitchQuietUntil, PcMicNoSwitchQuiet);
                }
                if (refused)
                {
                    if (!_micSessionOpen || _micSessionId != attempt.Session)
                        skipped = "the PC-audio session it was made in has ended";
                    else if (!ReferenceEquals(theRadio, radio) || !radio.Connected
                             || !ReferenceEquals(attempt.Connection, radio.CurrentCommandConnection))
                        skipped = "the radio or its connection has changed";
                    else if (!ReferenceEquals(_micInputSwap, attempt.Swap))
                        skipped = "a newer switch or a put-back has replaced it";
                    else
                    {
                        // Undo: the stop puts back nothing this switch never
                        // changed. The healer's episode stays reported,
                        // because the sentence below is its report.
                        _micInputSwap = attempt.PriorSwap;
                        _pcMicExpected = attempt.PriorExpected;
                        _pcMicDiverged = true;
                        Volatile.Write(ref _pcMicSwitchQuietUntil, PcMicNoSwitchQuiet);
                        LastQueuedMicSwitchBack = MicSwitchBackOutcome.RefusedByRadio;
                    }
                }
                LastMicSwitchBackReply = !refused ? "accepted: " + what
                    : skipped != null ? "ignored: " + what + "; " + skipped
                    : "refused: " + what;
            }
            Tracing.TraceLine("SwitchMicInputBackToPc: the radio's answer - " + LastMicSwitchBackReply
                + (refused && skipped == null ? "; the saved put-back is undone" : ""),
                refused ? TraceLevel.Warning : TraceLevel.Info);
            if (refused && skipped == null)
                SpeakMicSwitchBack(Lexicon.Get("audio.mic.switch_back_refused"));
        }

        /// <summary>Speak a switch-back sentence on the application's own
        /// account, at Critical, never under <see cref="_micSwitchLock"/>.</summary>
        private void SpeakMicSwitchBack(string sentence)
        {
            MicSwitchSpeechProbe?.Invoke(sentence);
            if (!SuppressSpeech)
                ScreenReaderOutput.Speak(
                    sentence,
                    Speech.SpeechIntent.Interrupt,
                    VerbosityLevel.Critical,
                    subject: Speech.SpeechSubject.PcMicLeftForOwner);
        }

        private void stopOpusOutputChannel()
        {
            Tracing.TraceLine("stopOpusOutputChannel:" +
                opusOutputChannel.Name + ' ' + opusOutputChannel.Started.ToString(), TraceLevel.Info);
            lock (opusOutputChannel)
            {
                opusOutputChannel.OpusChannel.RxMute = true;
                // The session's episode ends with it, started or not (#686,
                // round two). A failed start already put its saved value back.
                _pcMicDiverged = false;
                if (!opusOutputChannel.Started) return;
                _pcMicExpected = false; // we no longer own the mic selection
                try
                {
                    // Restore only what the start path actually swapped: on a
                    // guarded radio it never captured anything, and writing a
                    // null here would be the guard's own teardown breaking
                    // the promise it made.
                    //
                    // And only while the input is still the PC this app set
                    // (#686, Noel 2026-10-20: "then you'd need to restore
                    // back"). If anyone moved it since - the owner at the
                    // radio, another client, the operator through the Audio
                    // Workshop - that is a newer choice than the one captured
                    // at start, and writing the old value over it would undo
                    // it unasked. The Audio Workshop's RestoreInjectionPath
                    // has always restored on the same condition. And only to
                    // the radio, and in the run, it was saved from (round two).
                    // The session closes and the saved value is taken in one
                    // locked step; the write itself is made after the lock
                    // is released (round five).
                    Action write;
                    lock (_micSwitchLock)
                    {
                        _micSessionOpen = false;
                        write = PutBackSavedMicInputLocked("PC audio stopped", sameRunOnly: true);
                    }
                    write?.Invoke();
                }
                // ignore error.
                catch { }
                opusOutputChannel.Started = false;
                _stopOutputAudio(opusOutputChannel);
            }
        }

        // --- mic_selection assertion (Track B, 2026-08-16) --------------------
        //
        // The arc's thesis in one line: never stream transmit audio into a
        // closed gate without saying so.
        //
        // startOpusOutputChannel sets the radio's mic input to PC exactly once.
        // Nothing re-asserts it and nothing checks it, so a profile load
        // afterwards silently hands the transmitter back to the analog mic
        // jack while the PC audio path keeps encoding and sending. The operator
        // transmits, hears their own monitor, sees no warning, and puts out
        // nothing — which is precisely the shape of the 2026-08-14 session.
        //
        // Deliberately NOT a blind re-assert. Choosing the analog mic while PC
        // audio runs is a legitimate configuration (the Audio Workshop offers
        // it, and TxTonePathTrouble describes it as a normal state), so a
        // divergence the operator caused through JJ Flex is respected in
        // silence. _pcMicExpected records only what WE last asked for; it is
        // cleared when the operator picks something else through MicSource, so
        // the warning fires for reverts we did not make and nothing else.
        private volatile bool _pcMicExpected;
        private bool _pcMicDiverged;

        // When checkPcMicSelection last looked, on a 64-BIT clock (#649; the
        // shape H18 gave traceTxMeters' limiter for #625). This was an int
        // compared against Environment.TickCount, starting at 0 and assigned
        // only after the limit passed. TickCount is negative for the second
        // half of every 49.7-day cycle of Windows uptime, so on a machine up
        // between about 24.9 and 49.7 days "now - 0" was negative, always
        // under a second, and the field never advanced: the check never ran
        // once, and an operator could transmit PC audio into a closed gate
        // and be told nothing - the 2026-08-14 shape this check exists for.
        // Read from code, never observed. TickCount64 does not go negative
        // for 292 million years. The clock is a field only so a test can
        // stand the check on the uptime that used to silence it.
        private long _pcMicCheckTime = PcMicNeverChecked;
        private Func<long> _pcMicCheckClock = () => System.Environment.TickCount64;

        /// <summary>
        /// Until when, on <see cref="_pcMicCheckClock"/>, the healer holds its
        /// divergence report because a Switch Mic Input Back to PC is in
        /// flight (#686, round six). The switch sets it one check interval
        /// ahead; the radio's acceptance or refusal ends it at once. A
        /// deadline rather than a latch, so a radio that answers nothing and
        /// reports nothing still cannot mute the healer past it.
        /// </summary>
        private long _pcMicSwitchQuietUntil = PcMicNoSwitchQuiet;
        internal const long PcMicNoSwitchQuiet = long.MinValue;
        internal const long PcMicSwitchQuietMs = 1000;

        /// <summary>The check has not run yet, so the next one is due
        /// whatever the clock says.</summary>
        internal const long PcMicNeverChecked = long.MinValue;

        /// <summary>Whether the once-a-second limit lets the mic-selection
        /// check run now. 64-bit throughout; see <see cref="_pcMicCheckTime"/>.</summary>
        internal static bool PcMicCheckDue(long nowMs, long lastCheckedMs) =>
            lastCheckedMs == PcMicNeverChecked || nowMs - lastCheckedMs >= 1000;

        /// <summary>The sentence last handed to speech because the mic input
        /// left PC on a radio not declared Mine, or null when none has been
        /// (#686). Set before the speech gate, as #777's
        /// <see cref="LastGlobalProfileWriteRefusal"/> is, so a test can read
        /// what the operator would have heard without anything being said.</summary>
        internal string LastPcMicNotOursReport { get; private set; }

        /// <summary>How many times that report has been made this session:
        /// one per divergence episode, never one per check.</summary>
        internal int PcMicNotOursReports { get; private set; }

        /// <summary>
        /// While PC transmit audio is running, verify the radio still has its
        /// mic input set to PC — and if it has drifted behind our back, say so
        /// out loud, and put it back only on a radio declared Mine. On any
        /// other radio the owner's choice stands and the sentence says why
        /// computer audio is going nowhere (#686).
        /// <para>Called from the transmit branch of the remote-audio loop and
        /// throttled to about once a second: the check is a cached property
        /// read, but the recovery is a radio command and the announcement is
        /// speech, neither of which belongs on a per-poll path.</para>
        /// </summary>
        private void checkPcMicSelection()
        {
            // The hold stops the re-assert as well as the original write: a
            // guard armed mid-session must not keep "healing" a selection it
            // would no longer be allowed to make. (When the guard was armed
            // before PC audio started, _pcMicExpected is never set and this
            // is already a no-op.)
            if (!_pcMicExpected || theRadio == null || ChangeNothingActive) return;

            long now = _pcMicCheckClock();
            // A switch-back in flight: hold the check until the radio answers
            // or one check interval passes (#686, rounds six and seven).
            // Before the limiter, so a held check does not use up the
            // interval and push the first real check nearly a second later.
            if (now < Volatile.Read(ref _pcMicSwitchQuietUntil)) return;
            if (!PcMicCheckDue(now, _pcMicCheckTime)) return;
            _pcMicCheckTime = now;

            string current = theRadio.MicInput ?? "";
            if (string.Equals(current, "PC", StringComparison.OrdinalIgnoreCase))
            {
                if (_pcMicDiverged)
                {
                    _pcMicDiverged = false;
                    Tracing.TraceLine("checkPcMicSelection: mic selection is PC again",
                        TraceLevel.Info);
                }
                return;
            }

            if (_pcMicDiverged) return; // already reported this episode

            _pcMicDiverged = true;

            // WHOSE RADIO IS THIS (#686). Noel's invariant: "I can't touch
            // Don's settings and he can't touch mine." The mic input is
            // station-global and outlives the session, so on a radio that is
            // not the operator's, a move away from PC is the owner's (or
            // another client's) legitimate choice - exactly the divergence the
            // comment above this method wants respected, arriving by a route
            // _pcMicExpected cannot see. There we say so and write nothing.
            // Only Mine heals; Unset counts as not Mine, the fail-safe
            // direction #777 took for the same reason (an unanswered question
            // is not permission). Asked once per episode, here, rather than
            // every second, and from the one ownership answer every other
            // shared write asks: RadioConfig.OwnershipOf. The owner's path
            // below is unchanged.
            //
            // The start switches every radio to PC once, because without it
            // the operator cannot transmit (Noel, 2026-10-20 08:10), and the
            // stop puts it back. That is a one-time act with an undo. This is
            // an ongoing override, and the invariant forbids it on someone
            // else's radio: if the owner picks up the hand mic, it stays
            // picked up, and the operator is told, with the Radio menu's
            // Switch Mic Input Back to PC as their own explicit way back.
            var ownership = RadioConfig.OwnershipOf(theRadio.Serial);
            if (ownership != RadioOwnership.Mine)
            {
                Tracing.TraceLine("checkPcMicSelection: radio mic selection is '" + current
                    + "', not PC, while computer transmit audio is running"
                    + " — NOT re-asserting: ownership is " + ownership
                    + ", and on a radio not declared Mine the owner's choice stands",
                    TraceLevel.Warning);
                string report = Lexicon.Get("audio.mic.diverged_not_ours", ("current", current));
                LastPcMicNotOursReport = report;
                PcMicNotOursReports++;
                if (!SuppressSpeech) ScreenReaderOutput.Speak(
                    report,
                    Speech.SpeechIntent.Interrupt,
                    VerbosityLevel.Critical,
                    subject: Speech.SpeechSubject.PcMicLeftForOwner);
                return;
            }

            Tracing.TraceLine("checkPcMicSelection: radio mic selection is '" + current
                + "', not PC, while computer transmit audio is running"
                + " — re-asserting PC", TraceLevel.Warning);
            if (!SuppressSpeech) ScreenReaderOutput.Speak(
                Lexicon.Get("audio.mic.diverged", ("current", current)),
                VerbosityLevel.Critical, true);
            try
            {
                // Not rebased (round 10, Codex's N1): the choice this heal answers
                // was a newer choice, and it has settled the saved original. The
                // stop then puts nothing back, and the mic input stays as the
                // radio reports it.
                // Through the lane's one PC writer (round 13): this radio, its
                // connection and this run, still current at the transport's
                // write, and PC still expected.
                var radio = theRadio;
                // The heal overwrites a value, so it owes that value back (rulings
                // round three, the second bench: after a heal, a disconnect left the
                // radio on PC with nothing owed). Recorded as a start records it,
                // in one step under the report gate, briefly (this is the audio
                // loop); the put-back follows the same rules as the start's: only
                // on its own radio, connection and run, and only while the radio
                // still reads the PC written here with no choice reported since.
                var heal = CaptureMicWithin(radio, HealCaptureBoundMs);
                // The rest under the receive channel's lock (round four, Codex's
                // re-check H1), as the start makes its switch and the J10 retry
                // its own (f75f1466): a stop cannot run between this PC going
                // out and FlexLib's reading of it, and so find nothing owed while
                // the radio is on PC. A stop that came first has cleared PC
                // expected, and the heal then writes nothing. The capture above
                // stays outside: it can wait for the report gate.
                // With no receive channel there is no stop to race (the stop
                // locks that channel), so a private object stands in.
                var channel = opusOutputChannel;
                lock ((object)channel ?? new object())
                {
                if (!_pcMicExpected || !ReferenceEquals(opusOutputChannel, channel))
                {
                    Tracing.TraceLine("checkPcMicSelection: PC audio stopped before the heal; nothing written", TraceLevel.Info);
                    return;
                }
                MicInputSwap healDebt = null, replaced = null;
                if (heal.Recorded && !string.Equals(heal.Input ?? "", "PC", StringComparison.OrdinalIgnoreCase))
                {
                    lock (_micSwitchLock)
                    {
                        var old = _micInputSwap;
                        // An earlier debt still standing is kept; one a choice has
                        // already settled (the case that led here) is replaced.
                        if (CaptureNoLongerCurrent(heal) == null
                            && (old == null || NewerMicChoice(radio.MicInput, old) || old.ChoiceReportedSince))
                        {
                            replaced = old;
                            healDebt = new MicInputSwap(heal, madeBySwitchBack: false);
                            _micInputSwap = healDebt;
                        }
                    }
                }
                else if (!heal.Recorded)
                {
                    // Not recorded in time: heal as before, owing nothing, and say so.
                    Tracing.TraceLine("checkPcMicSelection: the overwritten input could not be recorded in "
                        + HealCaptureBoundMs + " ms; healing without a put-back", TraceLevel.Warning);
                    heal = new MicCapture
                    {
                        Radio = radio,
                        Connection = radio?.CurrentCommandConnection as CommandConnection,
                        Run = Interlocked.Read(ref _remoteAudioRun),
                        Recorded = radio?.CurrentCommandConnection != null,
                    };
                }
                bool healed = false;
                string refused = PcUnderRecord(heal, () => _pcMicExpected ? null : "PC is no longer expected",
                    () => healed = heal.Radio.SendMicInput("PC"));
                if (refused != null || !healed)
                {
                    // Nothing was overwritten, so nothing new is owed.
                    if (healDebt != null)
                        lock (_micSwitchLock)
                            if (ReferenceEquals(_micInputSwap, healDebt)) _micInputSwap = replaced;
                    Tracing.TraceLine("checkPcMicSelection: the re-assert of PC was NOT written - " + (refused ?? "the transport did not take it"),
                        TraceLevel.Warning);
                }
                else if (healDebt != null)
                    Tracing.TraceLine("checkPcMicSelection: '" + heal.Input + "' is owed back at the stop, as a start's input is", TraceLevel.Info);
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("checkPcMicSelection: could not set mic input back to PC, "
                    + ex.Message, TraceLevel.Error);
            }
        }

        private bool _opusInputStartFailed;

        /// <summary>
        /// Start the PC transmit-audio channel. Idempotent — remoteAudioProc's
        /// main loop calls this on every iteration while transmitting.
        /// <para>Every trace here sits BELOW the already-started guard, the way
        /// <see cref="stopOpusInputChannel"/> ten lines down has always had it.
        /// A trace above the guard is one line per poll of a loop that only
        /// yields: on 2026-08-14 that was 3.36 million lines in four minutes,
        /// with trace parts rotating roughly every twenty seconds, which is how
        /// a transmit-audio debugging session ended up with no usable trace.</para>
        /// </summary>
        private bool startOpusInputChannel()
        {
            if (!opusInputAvailable) return false;
            // Sprint 49 Track H2 (the join): an open back from its worker is
            // taken first, on this thread, so a re-open publishes the moment it
            // is back.
            TakeReturnedTxOpen(opusInputChannel);
            // #1145: a microphone stream that died and could not be restarted
            // stays stopped for the rest of the run. Its stream is closed, so
            // a start would only be refused.
            if (_micGivenUp) return false;
            // A re-open on its worker: there is no stream to start yet.
            if (_micReopenPending) return false;
            // S13: the automatic faster-capture try, and its fallback, on this
            // (the loop's) thread. Cheap: it looks at most once a second. Never
            // ahead of a pending tier-1 restart (#1145): that restart is resolved
            // against the stream that died, by the start below, first.
            if (!_micRestartPending) MaybeTryFasterTxCapture();
            // Kept as a guard: the try's swap no longer stops the stream first
            // (the H2 split, repair 1), so it can no longer lose it, but nothing
            // is started while a re-open is pending or the microphone given up.
            if (_micGivenUp || _micReopenPending) return false;
            lock (opusInputChannel)
            {
                if (opusInputChannel.Started) return true;
                if (opusInputChannel.PortAudioStream == null) return false;
                opusInputChannel.Started = opusInputChannel.PortAudioStream.StartAudio();
                // #1145: this start is the tier-1 restart of a stream that died.
                if (_micRestartPending) ResolveMicRestart(opusInputChannel.Started);
                if (opusInputChannel.Started)
                {
                    _opusInputStartFailed = false;
                    Tracing.TraceLine("startOpusInputChannel:" + opusInputChannel.Name
                        + " started", TraceLevel.Info);
                }
                else if (!_opusInputStartFailed)
                {
                    // Only on the transition into failure. A start that keeps
                    // failing is retried on every poll, so an unconditional
                    // error line here is the same flood by another route.
                    _opusInputStartFailed = true;
                    Tracing.TraceLine("startOpusInputChannel:" + opusInputChannel.Name
                        + " portAudio didn't start", TraceLevel.Error);
                }
            }
            return opusInputChannel.Started;
        }

        private bool _selfClockedTxStartFailed;

        /// <summary>
        /// Start the self-clocked transmit source — frames paced by elapsed
        /// time rather than by the capture device (#208). Idempotent; the main
        /// loop calls this on every poll while a generated source is engaged.
        /// </summary>
        /// <remarks>
        /// The caller must have stopped the capture stream first: one Opus
        /// encoder is shared, and Opus is stateful.
        /// </remarks>
        private bool startSelfClockedTxInput()
        {
            // No transmit stream, no transmit audio, whatever is engaged.
            if (opusInputChannel == null) return false;
            // A microphone that did not open: the test tone, and only the
            // tone, goes out on the session's own standalone path. Never the
            // failed stream's StartSelfClockedTx below, even when its encoder
            // survived the failure.
            if (!opusInputAvailable) return startStandaloneToneTx();
            // Join repair 3 (Codex's P2): a re-open back from its worker goes in
            // first, so the self-clock has a stream to run on.
            TakeReturnedTxReplacement();
            JJPortaudio.JJAudioStream stream = opusInputChannel.PortAudioStream;
            if (stream == null) return false;
            // Cheap first, and it is the answer on nearly every pass — the
            // loop runs once per receive packet, about a hundred times a
            // second, plus a pass per wake (#1156; it used to spin on
            // Thread.Yield()).
            if (stream.SelfClockedTxRunning) return true;

            bool started = stream.StartSelfClockedTx();
            if (started)
            {
                _selfClockedTxStartFailed = false;
            }
            else if (!_selfClockedTxStartFailed)
            {
                // Only on the transition into failure. A start that keeps
                // failing is retried on every poll, so an unconditional line
                // here is a trace flood by another route — the same lesson
                // startOpusInputChannel learned on 2026-08-14.
                _selfClockedTxStartFailed = true;
                Tracing.TraceLine("startSelfClockedTxInput: could not start the self-clocked"
                    + " transmit source; a generated source is engaged but nothing is pacing it,"
                    + " so this transmission will be silent", TraceLevel.Error);
            }
            return started;
        }

        /// <summary>
        /// Stop the self-clocked transmit source. Hard and immediate.
        /// Idempotent.
        /// </summary>
        private void stopSelfClockedTxInput()
        {
            // The no-microphone tone path stops wherever the capture's
            // self-clock stops: the Disconnecting branch, the receive branch
            // and the teardown all come through here. Idempotent.
            _standaloneTx?.Stop();
            JJPortaudio.JJAudioStream stream = opusInputChannel?.PortAudioStream;
            if (stream == null || !stream.SelfClockedTxRunning) return;
            stream.StopSelfClockedTx();
        }

        #region The test tone with no microphone
        // The self-clocked tone used to borrow the capture stream's encoder,
        // which exists only when the microphone opens, so a microphone that
        // would not open took the tone with it. A session whose microphone
        // failed now gets a transmit path of its own, built once at that
        // failure and disposed at the session's teardown.

        /// <summary>
        /// This session's transmit path for the tone when the microphone did
        /// not open. Null in every session whose microphone opened.
        /// </summary>
        private JJPortaudio.TxStandaloneSource _standaloneTx;

        /// <summary>
        /// The connection the no-microphone sentence was last said on, so it
        /// is said once per connection rather than once per key-down.
        /// </summary>
        private object _toneWithoutMicSaidFor;

        /// <summary>
        /// Build the standalone path from the rig's own source mux,
        /// conditioning chain and loudness meter, with frames going where the
        /// capture path sends them. Null, with a trace, when it cannot be
        /// built; the tone is then unavailable this session, as it always was.
        /// </summary>
        private JJPortaudio.TxStandaloneSource BuildStandaloneTx()
        {
            try
            {
                var built = JJPortaudio.TxStandaloneSource.Create(OpusTxSampleRateSetting, OpusTxEncodeProfile,
                    TxInputSources, txConditioner.Process, txLufsMeter, sendOpusInput);
                Tracing.TraceLine("remoteAudioProc: the test tone has a transmit path of its own this session,"
                    + " because the microphone did not open", TraceLevel.Info);
                return built;
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("remoteAudioProc: could not build a transmit path for the test tone without"
                    + " a microphone, so the tone cannot transmit this session: " + ex.Message, TraceLevel.Error);
                return null;
            }
        }

        /// <summary>
        /// Stop, clear and dispose the standalone path, in that order (the
        /// order lives in <see cref="JJPortaudio.TxStandaloneSource.Dispose"/>).
        /// Safe when there is none.
        /// </summary>
        private void DisposeStandaloneTx(string why)
        {
            var standalone = _standaloneTx;
            if (standalone == null) return;
            _standaloneTx = null;
            try
            {
                standalone.Dispose();
                Tracing.TraceLine("remoteAudioProc: the test tone's own transmit path is closed, " + why,
                    TraceLevel.Info);
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("remoteAudioProc: closing the test tone's own transmit path failed: "
                    + ex.Message, TraceLevel.Error);
            }
        }

        /// <summary>
        /// May the standalone path carry what is engaged now? It starts only
        /// for the test tone. Once running it keeps running through the tone's
        /// release ramp, so the ramp is not cut into a click, but not when
        /// another source would then be heard: a voice message or a VOX send
        /// still needs the microphone, exactly as before.
        /// </summary>
        internal static bool StandaloneMayCarry(bool running, bool toneEngaged, bool toneIdle, bool otherSourceEngaged)
            => toneEngaged || (running && !toneIdle && !otherSourceEngaged);

        /// <summary>
        /// Is the no-microphone sentence owed on this connection? Once per
        /// connection, and never with no connection to say it about.
        /// </summary>
        internal static bool ToneWithoutMicrophoneOwed(object saidFor, object connection)
            => connection != null && !ReferenceEquals(saidFor, connection);

        /// <summary>
        /// The tone's start when the microphone did not open. Same shape as
        /// the capture path's start: idempotent, and a failure is traced only
        /// on the transition into it.
        /// </summary>
        private bool startStandaloneToneTx()
        {
            var standalone = _standaloneTx;
            if (standalone == null || opusInputChannel?.TXOpusChannel == null) return false;

            if (!StandaloneMayCarry(standalone.Running, txToneGen.Engaged, txToneGen.Idle, txFilePlayer.Engaged))
            {
                if (standalone.Running) standalone.Stop();
                return false;
            }
            // Cheap first: the loop spins on Thread.Yield().
            if (standalone.Running) return true;

            bool started = standalone.Start();
            if (started)
            {
                _selfClockedTxStartFailed = false;
                SayToneWithoutMicrophoneOnce();
            }
            else if (!_selfClockedTxStartFailed)
            {
                _selfClockedTxStartFailed = true;
                Tracing.TraceLine("startSelfClockedTxInput: could not start the test tone's own transmit"
                    + " path; the microphone did not open and nothing is pacing the tone, so this"
                    + " transmission will be silent", TraceLevel.Error);
            }
            return started;
        }

        /// <summary>
        /// Say, once per connection, that the tone's own source started with
        /// no microphone open (a local start, not proof that audio reached the
        /// radio). Queued, not interrupting, so it does not cut the
        /// key-down announcement; the loop that calls this spins, so the
        /// once-per-connection check is what keeps it from repeating.
        /// </summary>
        private void SayToneWithoutMicrophoneOnce()
        {
            object connection = (object)theRadio?.CurrentCommandConnection ?? theRadio;
            if (!ToneWithoutMicrophoneOwed(_toneWithoutMicSaidFor, connection)) return;
            _toneWithoutMicSaidFor = connection;
            Tracing.TraceLine("startSelfClockedTxInput: the test tone's own source started with no microphone open",
                TraceLevel.Info);
            if (!SuppressSpeech) ScreenReaderOutput.Speak(
                Lexicon.Get("audio.mic.tone_without_microphone"), VerbosityLevel.Terse, false,
                subject: Speech.SpeechSubject.ToneWithoutMicrophone);
        }
        #endregion

        private void stopOpusInputChannel()
        {
            if (opusInputChannel == null)
            {
                return;
            }
            lock (opusInputChannel)
            {
                if (!opusInputChannel.Started)
                {
                    return;
                }
                Tracing.TraceLine("stopOpusInputChannel:" +
                    opusInputChannel.Name + ' ' + opusInputChannel.Started.ToString(), TraceLevel.Info);
                opusInputChannel.PortAudioStream.StopAudio();
                opusInputChannel.Started = false;
            }
        }

        #region PC-audio streams that die (#1145)
        // A PortAudio stream can end on its own: its callback returns paAbort
        // (an encoder failure on the microphone), or a failed WASAPI call, a
        // device invalidated or unplugged, or ten seconds with no device event
        // ends the host's processing thread. Before this, nothing noticed:
        // Started stayed true, so the gate never restarted the microphone, and
        // a dead speaker stream meant silence while the playback queue grew by
        // about 384 KB a second. PortAudio's finished callback now sets the
        // stream's died flag (Audio.streamFinished), and this run's loop
        // restarts it here.
        //
        // TIER 1, both directions: restart the same stream. Microphone: the
        // existing stopOpusInputChannel(), and the gate's existing start
        // restarts it. Speaker: _stopOutputAudio then _startOutputAudio, the
        // seams startOpusOutputChannel uses, but NOT that method or its stop,
        // which move the radio's mic input and the stream's RxMute.
        // TIER 2, speaker: close, re-open and re-wire through
        // buildSpeakerStream. TIER 2, microphone (Sprint 49 Track H2, the
        // join): a microphone whose tier-1 restart fails is re-opened through
        // the transmit open path, ON A WORKER (ReopenTxCaptureAfterDeath), and
        // is pending until the new stream publishes; only if that will not open
        // or start does it go to "could not be restarted". The re-open is the
        // escalation of the recovery the cap already counted, never a new one,
        // so the cap still bounds it. Re-enumerating devices (tier 3) is not
        // built.
        //
        // "Started" keeps its old meaning on the receive channel, "this PC-audio
        // session switched the mic input and owes it back": a given-up speaker
        // leaves it true so remoteDone's stop still runs the put-back, and
        // _speakerGivenUp says the stream itself is no longer playing. The
        // stop and close it then reaches are null-safe (f3bb4624).

        private StreamRecoveryPolicy _micRecovery = new StreamRecoveryPolicy();
        private StreamRecoveryPolicy _speakerRecovery = new StreamRecoveryPolicy();
        private bool _micGivenUp;
        private bool _speakerGivenUp;
        private bool _micRestartPending;
        private bool _micRestartAfterReopen;
        private long _micDiedAtMs;
        private bool _micDiedKeyed;
        private bool _micRestartSpeakable;
        private bool _deathIgnoredTraced;

        /// <summary>
        /// The speaker's tier 2, a field only so a test can stand in for the
        /// device as <see cref="_startOutputAudio"/> does. Null means the real
        /// <see cref="reopenSpeakerStream"/>.
        /// </summary>
        private Func<audioChannelData, RemoteAudioWake, bool> _reopenOutputAudio;

        /// <summary>The clock recovery is measured on; a field so a test can move it.</summary>
        private Func<long> _streamRecoveryClock = () => Environment.TickCount64;

        /// <summary>The last stream-recovery sentence handed to speech, set before the speech gate.</summary>
        internal string LastStreamRecoveryReport { get; private set; }

        /// <summary>How long the last speaker recovery held the loop, and so the transmit gate, in milliseconds.</summary>
        internal long LastSpeakerRecoveryMilliseconds { get; private set; }

        private void ResetStreamRecoveryForRun()
        {
            _micRecovery = new StreamRecoveryPolicy();
            _speakerRecovery = new StreamRecoveryPolicy();
            _micGivenUp = false;
            _speakerGivenUp = false;
            _micRestartPending = false;
            _micRestartAfterReopen = false;
            _micReopenPending = false;
            _deathIgnoredTraced = false;
            JJPortaudio.TestStreamAbort.ReadForRun();
        }

        /// <summary>
        /// Called at the top of every loop pass. Cheap when nothing died: two
        /// flag reads per direction.
        /// </summary>
        private void CheckPcAudioStreamDeaths(RemoteAudioWake wake)
        {
            var speaker = opusOutputChannel?.PortAudioStream;
            bool speakerDied = !_speakerGivenUp && speaker != null && speaker.StreamDied;
            var mic = opusInputChannel?.PortAudioStream;
            bool micDied = !_micGivenUp && mic != null && opusInputChannel.Started && mic.StreamDied;
            if (!speakerDied && !micDied) return;
            if (Disconnecting || stopRemoteAudio)
            {
                // A stream ended by a closing connection is not restarted into
                // a closing session.
                if (!_deathIgnoredTraced)
                {
                    _deathIgnoredTraced = true;
                    Tracing.TraceLine("remoteAudioProc: a PC-audio stream ended while PC audio is stopping or the"
                        + " radio is disconnecting; not restarting it", TraceLevel.Info);
                }
                return;
            }
            // Both deaths are dated when they are noticed, before either is
            // handled: a headset that drops both streams at once would
            // otherwise have the microphone's downtime start only after the
            // speaker's recovery, and a long outage would read as a short one
            // (Codex's check of the three-second rule, 2026-11-19).
            long noticedAt = _streamRecoveryClock();
            if (speakerDied) RecoverSpeakerStream(wake);
            if (micDied) RecoverMicStreamNoticedAt(noticedAt);
        }

        /// <summary>A microphone death noticed now. Kept by this name, with no
        /// arguments, for the tests that drive it by reflection.</summary>
        private void RecoverMicStream() => RecoverMicStreamNoticedAt(_streamRecoveryClock());

        /// <param name="now">When the death was noticed, before any other recovery ran.</param>
        private void RecoverMicStreamNoticedAt(long now)
        {
            var decision = _micRecovery.OnDeath(now);
            string detail = opusInputChannel.PortAudioStream.StreamEndDetail;
            // Every death, whatever comes next (Sprint 49 Track H2, the join): an
            // open prepared against this stream is abandoned, the stream earns no
            // rate verdict, and an automatic try on it ends with none. A
            // restarted stream's callback counts span the death.
            NoteTxCaptureDied(detail);
            if (decision.Verdict != StreamRecoveryPolicy.Verdict.Recover)
            {
                Tracing.TraceLine("remoteAudioProc: the microphone stream died again (" + detail + "); "
                    + StreamRecoveryPolicy.MaxRecoveries + " restarts in " + (StreamRecoveryPolicy.WindowMilliseconds / 1000)
                    + " s already, giving up for this session", TraceLevel.Error);
                GiveUpMicStream();
                return;
            }
            Tracing.TraceLine("remoteAudioProc: the microphone stream died on its own (" + detail + ")"
                + (Transmit ? " while keyed" : "") + "; tier 1, recovery " + decision.RecoveryInWindow + " of "
                + StreamRecoveryPolicy.MaxRecoveries + " in " + (StreamRecoveryPolicy.WindowMilliseconds / 1000)
                + " s: stopping it so the transmit gate restarts it", TraceLevel.Error);
            _micDiedAtMs = now;
            _micDiedKeyed = Transmit;
            _micRestartSpeakable = decision.Speakable;
            _micRestartPending = true;
            _micRestartAfterReopen = false;
            stopOpusInputChannel();
        }

        /// <summary>
        /// A tier-2 re-open published its new stream (Sprint 49 Track H2): the
        /// gate's next start starts it, and resolves it as this death's restart.
        /// </summary>
        private void NoteMicReplacementPublished()
        {
            _micRestartPending = true;
            _micRestartAfterReopen = true;
        }

        /// <summary>
        /// The gate's start after a tier-1 stop has run. Until it runs the
        /// restart is pending and nothing is said: in CW mode, or with a
        /// generated source engaged, the gate does not start the microphone,
        /// and that is not a failure.
        /// </summary>
        private void ResolveMicRestart(bool started)
        {
            _micRestartPending = false;
            bool afterReopen = _micRestartAfterReopen;
            _micRestartAfterReopen = false;
            long resolvedAt = _streamRecoveryClock();
            long took = resolvedAt - _micDiedAtMs;
            string tier = afterReopen ? "tier 2, a new stream" : "tier 1";
            if (started)
            {
                bool keyed = _micDiedKeyed || Transmit;
                // One rule for both tiers (Noel, 2026-11-19): said while keyed only
                // when the stream was down 3 s or more, at most once per window.
                bool say = _micRecovery.TakeRestartSentence(new StreamRecoveryPolicy.Decision(
                        StreamRecoveryPolicy.Verdict.Recover, 1, _micRestartSpeakable), keyed, took, resolvedAt);
                Tracing.TraceLine("remoteAudioProc: the microphone stream restarted (" + tier + ") " + took
                    + " ms after it died" + (keyed ? "; the radio was keyed, so part of that transmission was silent" : "")
                    + (keyed && !say && took < StreamRecoveryPolicy.SpokenRestartMinimumMilliseconds
                        ? "; under " + (StreamRecoveryPolicy.SpokenRestartMinimumMilliseconds / 1000) + " s, so not said" : ""),
                    TraceLevel.Error);
                if (say)
                    SayStreamRecovery("audio.pc_audio.mic_stream_restarted", Speech.SpeechSubject.PcMicStream);
                return;
            }
            if (!afterReopen)
            {
                // Tier 2 (Sprint 49 Track H2, the join): a new stream through the
                // transmit open path, opened on a worker; pending until it is back.
                Tracing.TraceLine("remoteAudioProc: the microphone stream did not restart (tier 1 failed, " + took
                    + " ms after it died); opening a new one through the transmit open path (tier 2), off the receive loop",
                    TraceLevel.Error);
                if (ReopenTxCaptureAfterDeath("tier 1 failed: " + opusInputChannel?.PortAudioStream?.StreamEndDetail)) return;
            }
            Tracing.TraceLine("remoteAudioProc: the microphone stream did not restart (" + tier + " failed, " + took
                + " ms after it died); computer transmit audio is stopped for this session", TraceLevel.Error);
            GiveUpMicStream();
        }

        /// <summary>
        /// The microphone's one give-up for the run (#1145), whichever road
        /// reached it: the cap, a failed restart, a re-open that would not open
        /// or start, or a transmit capture swap that lost both streams (Sprint
        /// 49 Track H2). Said once.
        /// </summary>
        private void GiveUpMicStream()
        {
            _micGivenUp = true;
            _micRestartPending = false;
            _micRestartAfterReopen = false;
            _micReopenPending = false;
            AbandonTxOpenJob("the microphone was given up");
            stopOpusInputChannel();
            _micRecovery.GiveUpNow();
            if (_micRecovery.TakeGiveUpSentence())
                SayStreamRecovery("audio.pc_audio.mic_stream_gave_up", Speech.SpeechSubject.PcMicStream);
        }

        /// <summary>
        /// Restart a receive playback stream that died: tier 1, then tier 2.
        /// Runs on the loop, so the transmit gate waits for it; its duration
        /// is traced (the brief's reading, finding 20).
        /// </summary>
        private void RecoverSpeakerStream(RemoteAudioWake wake)
        {
            long t0 = _streamRecoveryClock();
            var decision = _speakerRecovery.OnDeath(t0);
            string detail = opusOutputChannel.PortAudioStream.StreamEndDetail;
            if (decision.Verdict != StreamRecoveryPolicy.Verdict.Recover)
            {
                Tracing.TraceLine("remoteAudioProc: the receive playback stream died again (" + detail + "); "
                    + StreamRecoveryPolicy.MaxRecoveries + " restarts in " + (StreamRecoveryPolicy.WindowMilliseconds / 1000)
                    + " s already, giving up for this session", TraceLevel.Error);
                GiveUpSpeakerStream();
                return;
            }
            bool keyed = Transmit;
            Tracing.TraceLine("remoteAudioProc: the receive playback stream died on its own (" + detail + ")"
                + (keyed ? " while keyed" : "") + "; recovery " + decision.RecoveryInWindow + " of "
                + StreamRecoveryPolicy.MaxRecoveries + " in " + (StreamRecoveryPolicy.WindowMilliseconds / 1000) + " s",
                TraceLevel.Error);
            int tier = 1;
            bool ok = false;
            try
            {
                _stopOutputAudio(opusOutputChannel);
                ok = _startOutputAudio(opusOutputChannel);
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("remoteAudioProc: restarting the receive playback stream threw: " + ex.Message,
                    TraceLevel.Error);
            }
            if (!ok)
            {
                tier = 2;
                try { ok = (_reopenOutputAudio ?? reopenSpeakerStream)(opusOutputChannel, wake); }
                catch (Exception ex)
                {
                    Tracing.TraceLine("remoteAudioProc: re-opening the receive playback stream threw: " + ex.Message,
                        TraceLevel.Error);
                }
            }
            long took = _streamRecoveryClock() - t0;
            LastSpeakerRecoveryMilliseconds = took;
            if (!ok)
            {
                Tracing.TraceLine("remoteAudioProc: the receive playback stream could not be restarted (tiers 1 and 2"
                    + " failed in " + took + " ms; the transmit gate did not run meanwhile)", TraceLevel.Error);
                _speakerRecovery.GiveUpNow();
                GiveUpSpeakerStream();
                return;
            }
            // Playback restarts where the radio is now, not on the backlog
            // FlexLib queued while the loop was here; the gap state is
            // re-seeded from the packet it skips to.
            lock (opusOutputChannel) opusOutputChannel.JustStarted = true;
            bool say = _speakerRecovery.TakeRestartSentence(decision, keyed, took, t0 + took);
            Tracing.TraceLine("remoteAudioProc: the receive playback stream restarted at tier " + tier + " in " + took
                + " ms; the transmit gate did not run meanwhile"
                + (keyed && !say && took < StreamRecoveryPolicy.SpokenRestartMinimumMilliseconds
                    ? "; keyed, but under " + (StreamRecoveryPolicy.SpokenRestartMinimumMilliseconds / 1000) + " s, so not said" : ""),
                TraceLevel.Error);
            if (say)
                SayStreamRecovery("audio.pc_audio.speaker_stream_restarted", Speech.SpeechSubject.PcSpeakerStream);
        }

        /// <summary>
        /// Tier 2 for the speaker: close whatever is left, build a new stream
        /// on the same channel through <see cref="buildSpeakerStream"/>, start
        /// it. True when it is playing.
        /// </summary>
        private bool reopenSpeakerStream(audioChannelData channel, RemoteAudioWake wake)
        {
            var old = channel.PortAudioStream;
            try { old?.Close(); }
            catch (Exception ex)
            {
                Tracing.TraceLine("remoteAudioProc: closing the dead receive playback stream failed: " + ex.Message,
                    TraceLevel.Error);
            }
            if (!buildSpeakerStream(channel, wake)) return false;
            return _startOutputAudio(channel);
        }

        private void GiveUpSpeakerStream()
        {
            _speakerGivenUp = true;
            // The session's Started stays true: remoteDone's stop still owes
            // the radio its mic input back. Only the stream is closed.
            try { opusOutputChannel?.PortAudioStream?.Close(); }
            catch (Exception ex)
            {
                Tracing.TraceLine("remoteAudioProc: closing the given-up receive playback stream failed: " + ex.Message,
                    TraceLevel.Error);
            }
            if (_speakerRecovery.TakeGiveUpSentence())
                SayStreamRecovery("audio.pc_audio.speaker_stream_gave_up", Speech.SpeechSubject.PcSpeakerStream);
        }

        private void SayStreamRecovery(string key, string subject)
        {
            string text = Lexicon.Get(key);
            LastStreamRecoveryReport = text;
            if (SuppressSpeech) return;
            try
            {
                ScreenReaderOutput.Speak(text, Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical, subject: subject);
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("remoteAudioProc: could not announce a stream recovery: " + ex.Message, TraceLevel.Error);
            }
        }
        #endregion

#if CWMonitor
        // Remote CW monitor
        private void CWMonInit()
        {
            Tracing.TraceLine("CWMonInit", TraceLevel.Info);
            CWMon = new Morse();
            CWMonStart();
        }

        private bool CWMonStart()
        {
            Tracing.TraceLine("CWMonStart", TraceLevel.Info);
            lock (CWMon)
            {
                if (CWMon.Start()) // Sets CWMon.Started.
                {
                    CWMon.Frequency = (uint)theRadio.CWPitch;
                    CWMon.Speed = (uint)theRadio.CWSpeed;
                    CWMon.Volume = theRadio.TXCWMonitorGain;
                }
            }
            return CWMon.Started;
        }

        private void CWMonStop()
        {
            Tracing.TraceLine("CWMonStop", TraceLevel.Info);
            lock (CWMon)
            {
                CWMon.Stop();
            }
        }

        private void CWMonDone()
        {
            Tracing.TraceLine("CWMonDone", TraceLevel.Info);
            lock (CWMon)
            {
                CWMonStop();
                CWMon.Close();
            }
        }
#endif
        #endregion
    }
}
