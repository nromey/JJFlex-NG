using System;
using System.Threading;

namespace JJPortaudio
{
    /// <summary>
    /// Plays a known recording down the transmit path in place of the
    /// microphone (Sprint 33 Track I).
    /// </summary>
    /// <remarks>
    /// <para>
    /// WHY THIS EXISTS. Every transmit-audio measurement taken up to now has
    /// been of a human talking into a microphone, and a human is a different
    /// signal every time — different level, different distance, different
    /// words, different timing. Two such measurements cannot be compared, so
    /// "did that change help?" has never had an evidence-based answer. A known
    /// file removes the variable: the same audio, every run, forever.
    /// </para>
    /// <para>
    /// WHERE IT SITS, AND WHY THAT MATTERS. It occupies the same injection
    /// slot as <see cref="TxToneGenerator"/> — the PortAudio input callback,
    /// ahead of the conditioning chain, the loudness meter and the Opus
    /// encoder. That is the exact point the microphone reaches. A file played
    /// anywhere else (a virtual audio cable, a media player, the radio's own
    /// voice keyer) travels a DIFFERENT chain than the one under test, and
    /// measuring a different chain is worse than not measuring, because the
    /// numbers still look like answers.
    /// </para>
    /// <para>
    /// Because it is not a calibrated reference tone but a voice, it does NOT
    /// bypass the conditioning chain — see
    /// <see cref="BypassesConditioning"/>. The gate and the noise reducer run
    /// on it exactly as they run on speech, which is the whole point.
    /// </para>
    /// <para>
    /// Replacement, never mixing, is inherited from the tone generator's
    /// contract and matters more here: a reference file summed with live room
    /// audio is no longer a reference file. The same six-state ramp machine
    /// keeps the swap click-free (about 10 ms per ramp), and the same
    /// stream-gap detection restarts cleanly when the transmit stream stops at
    /// unkey and starts again at the next key-down.
    /// </para>
    /// <para>
    /// Samples are held as MONO and duplicated to both channels, which is how
    /// the transmit stream carries a mono microphone. The player will resample
    /// by linear interpolation if it is handed a stream rate its content does
    /// not match, but that is a fallback with an audible cost: load content at
    /// the stream's rate (the app layer resamples properly when loading) and
    /// this path never runs.
    /// </para>
    /// <para>
    /// Thread model matches the tone generator's: Process runs on the
    /// PortAudio callback thread, every setter runs on a UI thread, shared
    /// fields are volatile, and there are no locks in the audio path. Loading
    /// swaps a whole array in one reference store, so the audio thread either
    /// sees the old content or the new one, never a half-filled buffer.
    /// </para>
    /// </remarks>
    public class TxFilePlayer : ITxInputSource
    {
        // States, mirroring TxToneGenerator so the two behave identically at
        // the swap boundary. The audio thread advances fades forward; the UI
        // thread only requests engage (-> MicFadeOut) or release (-> FileFadeOut).
        private const int StIdle = 0;        // mic passes untouched
        private const int StMicFadeOut = 1;  // mic ramping to silence (mic only)
        private const int StFileFadeIn = 2;  // file ramping up (mic discarded)
        private const int StFile = 3;        // file at level (mic discarded)
        private const int StFileFadeOut = 4; // file ramping down (mic discarded)
        private const int StMicFadeIn = 5;   // mic ramping back (mic only)
        // Unified takes, round four (part 6): a reference recording that ran
        // off its end holds SILENCE here, mic discarded, until Stop. Only a
        // pass begun by StartHoldingSilenceAtEnd ever reaches it.
        private const int StEndSilence = 6;  // past the end: silence (mic discarded) until Stop

        private const float FadeSeconds = 0.010f; // 10 ms ramps
        private const long StreamGapMs = 100;     // gap => stream was stopped
        // The TX input stream is opened stereo interleaved; identical samples
        // go to both channels, as a mono microphone does.
        private const int Channels = 2;

        private volatile int _state = StIdle;

        /// <summary>The loaded content. Swapped whole; never mutated in place.</summary>
        private volatile float[] _samples = Array.Empty<float>();
        private volatile int _contentRate = 48000;

        // Playback position as a double so a rate mismatch can interpolate.
        // Audio thread only.
        private double _pos;
        private float _fade;
        private long _lastProcessMs;

        private volatile bool _loop;
        private volatile float _gain = 1f;
        private volatile bool _reachedEnd;
        private volatile bool _restartOnNextBuffer;
        // A disarm's fade, asked for by Stop and taken by the audio thread at
        // the start of its next buffer, where the ramp's level is known.
        private volatile bool _stopFadeOnNextBuffer;
        // The state the audio thread left its last buffer in. Audio thread
        // only: Stop overwrites _state, so this is what the thread was really
        // doing when the disarm came.
        private int _bufferEndState = StIdle;
        private volatile bool _holdSilenceAtEnd;
        private volatile int _playedFrames;

        /// <summary>
        /// A short human-readable name for whatever is loaded, so a surface
        /// can say what it is about to transmit without holding the path.
        /// Empty when nothing is loaded.
        /// </summary>
        public string ContentName { get; private set; } = "";

        /// <summary>Seconds of content loaded; zero when nothing is loaded.</summary>
        public double ContentSeconds
        {
            get
            {
                float[] s = _samples;
                int rate = _contentRate;
                return (s.Length == 0 || rate <= 0) ? 0.0 : (double)s.Length / rate;
            }
        }

        /// <summary>Sample rate the loaded content is held at.</summary>
        public int ContentSampleRate => _contentRate;

        /// <summary>True when content is loaded and ready to play.</summary>
        public bool HasContent => _samples.Length > 0;

        /// <summary>
        /// Play the content over and over rather than stopping at the end.
        /// Useful for a long adjustment session; off by default, because a
        /// measurement wants one known pass, not an unknown number of them.
        /// </summary>
        public bool Loop
        {
            get { return _loop; }
            set { _loop = value; }
        }

        /// <summary>
        /// Playback trim in dB, default 0 — content plays at exactly the level
        /// it was stored at.
        /// </summary>
        /// <remarks>
        /// Deliberately defaulted to no change. The level of a reference file
        /// is part of what makes it a reference; a player that quietly
        /// normalises would make the same file measure differently on two
        /// machines. The trim exists for the case where an operator's own
        /// recording came out quiet and they want to hear it through the chain
        /// anyway, and it is reported wherever it is non-zero.
        /// </remarks>
        public float TrimDb
        {
            get { return (float)(20.0 * Math.Log10(Math.Max(_gain, 1e-6f))); }
            set
            {
                float db = Math.Clamp(value, -40f, 20f);
                _gain = (float)Math.Pow(10.0, db / 20.0);
            }
        }

        /// <summary>
        /// True once playback has run off the end of the content. Cleared by
        /// <see cref="Start"/>. A UI polls this to announce that the pass
        /// finished rather than having to time it.
        /// </summary>
        public bool ReachedEnd => _reachedEnd;

        /// <summary>Frames played since the last <see cref="Start"/>.</summary>
        public int PlayedFrames => _playedFrames;

        /// <summary>Seconds played since the last <see cref="Start"/>.</summary>
        public double PlayedSeconds
        {
            get
            {
                int rate = _contentRate;
                return rate > 0 ? (double)_playedFrames / rate : 0.0;
            }
        }

        /// <inheritdoc/>
        public bool Engaged
        {
            get
            {
                int s = _state;
                return s == StMicFadeOut || s == StFileFadeIn || s == StFile;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// False through FileFadeOut and MicFadeIn as well as while playing:
        /// the release ramp still needs buffers, and a self-clocked source must
        /// not stop supplying them until this reads true.
        /// </remarks>
        public bool Idle => _state == StIdle;

        /// <summary>
        /// True while a pass begun by <see cref="StartHoldingSilenceAtEnd"/>
        /// has run off its end and the player is sending silence in place of
        /// the microphone. Neither <see cref="Engaged"/> nor <see cref="Idle"/>:
        /// the recording is over, so whatever polls for the end still sees it,
        /// but the microphone does not come back until <see cref="Stop"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>THE one definition of "a reference pass whose end must stay
        /// silent"</b> (Unified takes, round four repair, part 6e). True from
        /// the moment the file runs off its end, THROUGH the final 10 ms fade,
        /// until <see cref="Stop"/>. Every reader that decides whether the
        /// microphone may come back after a reference asks this, and nothing
        /// decides it separately: the stream-gap branch in <see cref="Process"/>,
        /// a start's choice of ramp, <c>FlexBase.noteRadioMox</c>'s Mox-fall
        /// guard, the receive wait, and the arm's refusal through
        /// <c>FlexBase.TxReferenceEndSilenceHeld</c>.
        /// </para>
        /// <para>
        /// It read only the final state until then, and the fade in front of it
        /// was a ten-millisecond hole: there neither this nor
        /// <see cref="Engaged"/> was true, so a stall in the audio thread
        /// returned the microphone (Codex's round four check, B1), and a Mox
        /// fall stopped the player and let the lease go, both with the radio
        /// still transmitting. The fade is silence already: past the end there
        /// is nothing left to ramp, so it ramps zero.
        /// </para>
        /// </remarks>
        public bool HoldingEndSilence => HoldsReferenceEnd(_state);

        /// <summary>
        /// The definition behind <see cref="HoldingEndSilence"/>, for a state
        /// the caller has already read (the audio thread reads its state once
        /// per buffer). A pass that holds, past its end, in its final fade or
        /// its final silence. A <see cref="Stop"/> clears the hold first, so a
        /// fade that Stop asked for is never in it.
        /// </summary>
        private bool HoldsReferenceEnd(int state) =>
            (state == StFileFadeOut || state == StEndSilence) && _reachedEnd && _holdSilenceAtEnd;

        /// <inheritdoc/>
        /// <remarks>
        /// Always false. A voice file must travel the conditioning chain, or
        /// it is measuring a chain the operator's voice never uses.
        /// </remarks>
        public bool BypassesConditioning => false;

        /// <summary>
        /// Hand the player its content: mono samples in the range −1..1, the
        /// rate they are held at, and a name to say out loud.
        /// </summary>
        /// <remarks>
        /// Loading while playing is allowed and stops playback first — the
        /// alternative is a swap mid-word, which sounds like a fault.
        /// </remarks>
        public void Load(float[] monoSamples, int sampleRate, string name)
        {
            Stop();
            _samples = monoSamples ?? Array.Empty<float>();
            _contentRate = sampleRate > 0 ? sampleRate : 48000;
            ContentName = name ?? "";
            _pos = 0.0;
            _reachedEnd = false;
            _playedFrames = 0;
        }

        /// <summary>Forget the content. Playback stops first.</summary>
        public void Unload()
        {
            Stop();
            _samples = Array.Empty<float>();
            ContentName = "";
            _pos = 0.0;
            _reachedEnd = false;
            _playedFrames = 0;
        }

        /// <summary>
        /// Engage playback from the beginning: the mic ramps out, then the
        /// file ramps in. If transmit audio is not flowing yet, playback
        /// simply starts clean at the next key-down with no mic bleed at all.
        /// Does nothing when no content is loaded.
        /// </summary>
        public void Start() => StartPass(holdSilenceAtEnd: false);

        /// <summary>
        /// <see cref="Start"/>, saying which pass it began: a number no other pass
        /// has, or 0 when it began none (nothing loaded, or a pass already
        /// playing). With <see cref="IsPass"/> a caller can tell its own pass from
        /// one another caller started since (#1567).
        /// </summary>
        public long StartNumbered() => StartPass(holdSilenceAtEnd: false);

        /// <summary>The latest pass begun is the one <see cref="StartNumbered"/> numbered <paramref name="pass"/>. Never true of 0.</summary>
        public bool IsPass(long pass) => pass != 0 && Interlocked.Read(ref _passes) == pass;

        /// <summary>Passes begun so far, a reference's included: up by one with each.</summary>
        private long _passes;

        /// <summary>
        /// <see cref="Start"/>, for a reference recording (Unified takes, round
        /// four, part 6): when this pass runs off its end the player holds
        /// SILENCE in place of the microphone, rather than ramping the
        /// microphone back in, until <see cref="Stop"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Ruled by Noel 2026-11-05 01:37 and 01:38:</b> after a reference
        /// the transmitter carries silence until the radio is receiving, both
        /// while a hardware push to talk is still held and for the moment the
        /// app takes to unkey. <b>A reference only:</b> a recorded send, Play
        /// from computer and the Fixer start with <see cref="Start"/> and hand
        /// the microphone back at their end exactly as before.
        /// </para>
        /// <para>
        /// The silence can never key or hold a transmitter. It decides only
        /// what the encoder is handed; what keys the radio is the radio's
        /// business and the app's key, neither of which reads this state.
        /// The caller owns its end: whoever starts a pass this way must call
        /// <see cref="Stop"/> once the radio is receiving, and on every way
        /// out (<c>FlexBase.TxReferenceEndSilenceUntilReceive</c>).
        /// </para>
        /// <para>
        /// A stream gap does not release it, unlike every other state that
        /// is not engaged: a stall in the audio thread while the radio is
        /// still transmitting would otherwise put the microphone on the air.
        /// That holds from the end itself, through the final fade; see
        /// <see cref="HoldingEndSilence"/>.
        /// </para>
        /// </remarks>
        public void StartHoldingSilenceAtEnd() => StartPass(holdSilenceAtEnd: true);

        private long StartPass(bool holdSilenceAtEnd)
        {
            if (_samples.Length == 0) return 0;
            int s = _state;
            if (s == StMicFadeOut || s == StFileFadeIn || s == StFile) return 0;
            // From any file fade (a send's or a disarm's as well as a held
            // reference's), and from held silence, there is no microphone to
            // fade out: it is already off the encoder, and ramping it would
            // let it back in at full level for 10 ms. Asked before the hold
            // below is overwritten.
            bool micOffTheEncoder = s == StFileFadeOut || HoldsReferenceEnd(s);
            _holdSilenceAtEnd = holdSilenceAtEnd;
            _pos = 0.0;
            _reachedEnd = false;
            _playedFrames = 0;
            _fade = 0f;
            _stopFadeOnNextBuffer = false;   // a disarm before this start is superseded by it
            long pass = Interlocked.Increment(ref _passes);
            _state = micOffTheEncoder ? StFileFadeIn : StMicFadeOut;
            return pass;
        }

        /// <summary>Keep an armed source engaged but begin its next keyed pass at the start.</summary>
        /// <remarks>
        /// <b>A pass that has reached its end is never started again this way</b>
        /// (round three: a finished pass stands the arm down, so no second pass
        /// happens silently). The test here is only the cheap early refusal;
        /// <see cref="Process"/> asks the same question again when it takes the
        /// request, because only the audio thread knows whether the end came
        /// first (round four repair, 6e-2).
        /// </remarks>
        public void RestartOnNextBuffer()
        {
            if (Engaged && !_reachedEnd) _restartOnNextBuffer = true;
        }

        /// <summary>
        /// Release playback: the file ramps out, then the mic ramps back in.
        /// If transmit audio is not flowing, the release resolves instantly at
        /// the next stream start.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The state moves to the file's fade-out here, at once, because
        /// callers read <see cref="Engaged"/> straight after. The fade's
        /// LEVEL is the audio thread's to set, at the start of its next
        /// buffer (<see cref="TakeStopFade"/>): from a file at full level the
        /// fade starts at full level and lasts 10 ms. Until 2026-11-19 the
        /// fade carried on from the counter the file's ramp in had left at 1,
        /// so a file at full level was cut in one frame, a click on the air.
        /// </para>
        /// <para>
        /// This is a disarm while the transmission continues. An unkey is
        /// not slowed by it: the unkey stops the self-clock hard, whatever
        /// this player is doing (the 2026-08-24 ruling, no drain and no
        /// tail), so no buffer of this fade is produced after an unkey.
        /// </para>
        /// </remarks>
        public void Stop()
        {
            _restartOnNextBuffer = false;
            _holdSilenceAtEnd = false;
            // Store, then load: the audio thread does the mirror image when it
            // enters held silence (see Process), so between the two of them a
            // Stop can never be lost to a pass entering silence at that moment.
            Thread.MemoryBarrier();
            int s = _state;
            if (s == StEndSilence)
            {
                ReleaseEndSilence();
                return;
            }
            if (s == StIdle || s == StFileFadeOut || s == StMicFadeIn) return;
            // The request first, then the state: an audio thread that reads
            // the fade-out state then sees the request with it, and never runs
            // a buffer of the fade at the stale level.
            _stopFadeOnNextBuffer = true;
            _state = StFileFadeOut;
        }

        /// <summary>
        /// A disarm's fade, taken on the audio thread (see <see cref="Stop"/>).
        /// Starts the fade from the level this thread's last buffer ended at.
        /// </summary>
        /// <remarks>
        /// From the file at level, the file fades out from full. From the
        /// file's ramp in at f, the file fades out from f. From the
        /// microphone's ramp out (no file sample yet sent), there is no file
        /// to fade: the microphone ramps back in from where it had got to.
        /// From the microphone or silence (a start and a stop between two
        /// buffers), the microphone comes back from that level.
        /// Reading this thread's own last state, not <c>_state</c>, also
        /// closes the race where a stop lands in the buffer the file's ramp
        /// in completes in, and that buffer then writes the file at level over
        /// the stop: the request outlives the overwrite.
        /// </remarks>
        private int TakeStopFade(int state)
        {
            _stopFadeOnNextBuffer = false;
            switch (_bufferEndState)
            {
                case StFile:
                    _fade = 0f;
                    state = StFileFadeOut;
                    break;
                case StFileFadeIn:
                    _fade = Math.Clamp(1f - _fade, 0f, 1f);
                    state = StFileFadeOut;
                    break;
                case StMicFadeOut:
                    _fade = Math.Clamp(1f - _fade, 0f, 1f);
                    state = StMicFadeIn;
                    break;
                case StIdle:
                    _fade = 1f;
                    state = StMicFadeIn;
                    break;
                case StEndSilence:
                    _fade = 0f;
                    state = StMicFadeIn;
                    break;
                default:
                    // Already fading the file out or the microphone in: that
                    // ramp goes on from where it is.
                    return state;
            }
            _state = state;
            return state;
        }

        /// <summary>Held silence to the microphone: nothing is left to fade out, so the mic ramps back from zero.</summary>
        private void ReleaseEndSilence()
        {
            _fade = 0f;
            _state = StMicFadeIn;
        }

        /// <summary>
        /// Called from the PortAudio input callback with one Opus frame of
        /// interleaved stereo mic samples, before the Opus encode. Depending
        /// on state this passes the buffer untouched, ramps it, or overwrites
        /// it entirely with the file.
        /// </summary>
        public void Process(float[] buffer, int count, uint sampleRate)
        {
            // Stamp the clock on EVERY call, idle passthrough included, or an
            // engage while mic audio is flowing reads as a cold stream start
            // and hard-cuts the mic instead of fading it. Same lesson the tone
            // generator learned from the numerical harness, 2026-08-11.
            long now = Environment.TickCount64;
            long last = _lastProcessMs;
            _lastProcessMs = now;

            int state = _state;
            if (_stopFadeOnNextBuffer) state = TakeStopFade(state);
            if (state == StIdle) { _bufferEndState = StIdle; return; }

            if (_restartOnNextBuffer)
            {
                _restartOnNextBuffer = false;
                // A pass that has run off its end is finished, and a finished
                // pass never restarts on a re-key: that needs a fresh arm. The
                // request can arrive here past the end when it was asked for
                // in the last buffer, as the end was reached on this thread
                // (RestartOnNextBuffer's own test is on the UI thread). For a
                // reference that would replay it over its held silence.
                if (!_reachedEnd)
                {
                    _pos = 0.0;
                    _playedFrames = 0;
                    _reachedEnd = false;
                    _fade = 0f;
                    state = StFileFadeIn;
                    _state = state;
                }
            }

            float[] samples = _samples;
            if (samples.Length == 0)
            {
                // Content vanished under us. Let the mic back rather than
                // transmitting a buffer of whatever was there.
                _state = StIdle;
                _bufferEndState = StIdle;
                return;
            }

            // Stream-gap detection: if the input stream stopped at unkey and
            // has just restarted, there is no established mic audio to ramp
            // against and nothing in flight — resolve transition states now
            // and restart engaged playback from silence.
            bool cold = (now - last) > StreamGapMs;
            if (cold)
            {
                if (state == StMicFadeOut || state == StFileFadeIn || state == StFile)
                {
                    // Engaged across a stream stop: start the file AGAIN from
                    // the beginning rather than resuming where it was. An
                    // operator who unkeyed and keyed again wants another pass,
                    // and a pass that picks up mid-word is not a repeatable
                    // stimulus — which is the only reason a known file exists.
                    state = StFileFadeIn;
                    _fade = 0f;
                    _pos = 0.0;
                    _reachedEnd = false;
                    _playedFrames = 0;
                    _state = state;
                }
                else if (HoldsReferenceEnd(state))
                {
                    // Held silence is released by Stop, never by a gap: see
                    // StartHoldingSilenceAtEnd. Its final fade too, which goes
                    // on ramping zero below and then into the silence itself.
                }
                else
                {
                    _state = StIdle;
                    _bufferEndState = StIdle;
                    return;
                }
            }

            if (sampleRate == 0) sampleRate = 48000;
            float fadeStep = 1f / (FadeSeconds * sampleRate); // per frame
            // Advance through the content at whatever ratio the stream rate
            // demands. Normally exactly 1.0 — the loader resamples properly.
            double step = (double)_contentRate / sampleRate;
            float gain = _gain;
            int frames = count / Channels;
            int i = 0;
            int played = _playedFrames;

            for (int f = 0; f < frames; f++)
            {
                switch (state)
                {
                    case StMicFadeOut:
                        {
                            // Mic only, ramping down. No file yet — never mixed.
                            float g = 1f - _fade;
                            buffer[i] *= g;
                            buffer[i + 1] *= g;
                            _fade += fadeStep;
                            if (_fade >= 1f)
                            {
                                state = StFileFadeIn;
                                _state = state;
                                _fade = 0f;
                            }
                        }
                        break;

                    case StFileFadeIn:
                        {
                            float s = NextSample(samples, step, gain, ref played);
                            s *= _fade;
                            buffer[i] = s;
                            buffer[i + 1] = s;
                            _fade += fadeStep;
                            if (_fade >= 1f)
                            {
                                state = StFile;
                                _state = state;
                            }
                            if (_reachedEnd) { state = StFileFadeOut; _state = state; _fade = 0f; }
                        }
                        break;

                    case StFile:
                        {
                            float s = NextSample(samples, step, gain, ref played);
                            buffer[i] = s;
                            buffer[i + 1] = s;
                            if (_reachedEnd) { state = StFileFadeOut; _state = state; _fade = 0f; }
                        }
                        break;

                    case StFileFadeOut:
                        {
                            // Past the end there is nothing left to fade, so
                            // ramp silence rather than reading off the array.
                            float s = _reachedEnd ? 0f : NextSample(samples, step, gain, ref played);
                            s *= (1f - _fade);
                            buffer[i] = s;
                            buffer[i + 1] = s;
                            _fade += fadeStep;
                            if (_fade >= 1f)
                            {
                                // A reference that ran off its end holds
                                // silence; anything else hands the mic back.
                                state = (_reachedEnd && _holdSilenceAtEnd) ? StEndSilence : StMicFadeIn;
                                _state = state;
                                _fade = 0f;
                                if (state == StEndSilence)
                                {
                                    // The mirror of Stop's store-then-load: a
                                    // Stop that cleared the hold just now is
                                    // seen here, or sees our state there.
                                    Thread.MemoryBarrier();
                                    if (!_holdSilenceAtEnd) { state = StMicFadeIn; _state = state; }
                                }
                            }
                        }
                        break;

                    case StEndSilence:
                        // Past the end of a reference: silence, mic discarded.
                        buffer[i] = 0f;
                        buffer[i + 1] = 0f;
                        break;

                    case StMicFadeIn:
                        {
                            // File gone; mic ramping back. Mic only — never mixed.
                            buffer[i] *= _fade;
                            buffer[i + 1] *= _fade;
                            _fade += fadeStep;
                            if (_fade >= 1f)
                            {
                                state = StIdle;
                                _state = state;
                            }
                        }
                        break;

                    case StIdle:
                        // Released mid-buffer: remaining mic samples pass untouched.
                        _playedFrames = played;
                        _bufferEndState = StIdle;
                        return;
                }
                i += Channels;
            }

            _playedFrames = played;
            _bufferEndState = state;
        }

        /// <summary>
        /// One mono sample from the content, advancing the position. Linear
        /// interpolation covers a rate mismatch; at the normal 1:1 ratio it
        /// degenerates to a plain array read.
        /// </summary>
        private float NextSample(float[] samples, double step, float gain, ref int played)
        {
            double p = _pos;
            int n = samples.Length;

            if (p >= n)
            {
                if (_loop)
                {
                    p -= n;
                    if (p < 0 || p >= n) p = 0.0;
                }
                else
                {
                    _reachedEnd = true;
                    _pos = n;
                    return 0f;
                }
            }

            int idx = (int)p;
            float a = samples[idx];
            int next = idx + 1;
            float b;
            if (next < n) b = samples[next];
            else if (_loop) b = samples[0];
            else b = a;
            float frac = (float)(p - idx);
            float s = a + (b - a) * frac;

            _pos = p + step;
            played++;
            return s * gain;
        }
    }
}
