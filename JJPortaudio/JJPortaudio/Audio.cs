using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using JJTrace;
using POpusCodec;
using PortAudioSharp;

namespace JJPortaudio
{
    static unsafe class AudioAnchor
    {
        public static Devices.Device inDevice, outDevice;
        private static Thread server;

        internal enum workItems
        {
            negotiate,
            open,
            close,
            terminate,
            start,
            stop
        }
        internal class workItem
        {
            public workItems Type;
            public Audio.StreamCB StreamBlock;
            public workItem(workItems type)
            {
                Type = type;
            }
            public workItem(workItems type, Audio.StreamCB cb)
            {
                Type = type;
                StreamBlock = cb;
            }
        }
        static internal BlockingCollection<workItem> work;

        // ── A server that has not retired (Sprint 49 Track H2 split; Codex's
        // P2 against a4018dfb) ──
        //
        // Term waits one second for the server to finish and then returns,
        // because the app must be able to close with a wedged driver. Until
        // this, that timed-out server was simply forgotten: the next Init
        // replaced the process-global work queue and device fields while it
        // was still alive, and since serverProc read the static `work` on every
        // pass, the old server went on to take items from the NEW queue
        // alongside the new server, and its own terminate (and Pa_Terminate)
        // was never processed. Two threads making PortAudio calls at once is
        // exactly what the single server exists to prevent.
        //
        // So each server now owns its own queue (serverProc is handed it), a
        // server that did not retire at its Term is remembered, and no Init
        // makes another while it is alive. The bounded wait in Term stays, so
        // closing the app is never held.
        //
        // REPAIR 1 (Codex's P2 against 828e1a0e): remembering a server only
        // after its Term timed out missed the server whose run had not even
        // REACHED Term: a run abandoned by its ten-second stop join still owns
        // a live, assigned server, and the next run's Init used to replace it.
        // So an earlier server blocks Init for its whole life, whether it is
        // still assigned (its run has not ended it yet) or was left running by
        // its Term. Audio.Initialize waits for it, OUTSIDE the server gate so
        // that its own run's Terminate can still take the gate and end it, for
        // at most PreviousServerRetireMs, and then refuses with nothing
        // replaced. And Audio.Terminate ends only the server whose generation
        // the caller was given, so a late end can never reach a newer server.
        private static Thread s_unretired;

        /// <summary>
        /// How long <see cref="Audio.Initialize"/> waits for an earlier audio
        /// server that is still alive (still assigned to a run that has not ended
        /// it, or left running by its <see cref="Term"/>) before refusing to
        /// start another. Long enough for one operation the old server is inside
        /// to finish (the audio server's own waits are five seconds). A field so
        /// the windowless tests can shorten it.
        /// </summary>
        internal static int PreviousServerRetireMs = 5000;

        /// <summary>
        /// The earlier audio server that must end before another is made, or
        /// null when there is none: the assigned server if its thread is still
        /// alive (its run has not ended it), otherwise the one a timed-out
        /// <see cref="Term"/> left running, if still alive. A remembered server
        /// that has finished is forgotten here. Called under the server gate.
        /// </summary>
        internal static Thread EarlierServerStillAlive()
        {
            var assigned = server;
            if (assigned != null && assigned.IsAlive) return assigned;
            var old = s_unretired;
            if (old == null) return null;
            if (old.IsAlive) return old;
            s_unretired = null;
            Tracing.TraceLine("AudioAnchor: the previous audio server has finished, after its Terminate had stopped waiting for it", TraceLevel.Warning);
            return null;
        }

        /// <summary>Tests only: makes the server thread Init starts, unstarted, for its queue, so no test ever reaches PortAudio. Null in the app.</summary>
        internal static Func<BlockingCollection<workItem>, Thread> ServerThreadForTest;

        /// <summary>Tests only: the server Term last stopped waiting for, or null.</summary>
        internal static Thread UnretiredServerForTest => s_unretired;

        /// <summary>Tests only: put a stand-in where the live server and its queue go, without starting PortAudio. Returns what was there.</summary>
        internal static (Thread Server, BlockingCollection<workItem> Work, Thread Unretired) SwapServerForTest(Thread stand, BlockingCollection<workItem> queue, Thread unretired)
        {
            var was = (server, work, s_unretired);
            server = stand; work = queue; s_unretired = unretired;
            return was;
        }

        /// <summary>The refusal's trace line, said once per refused start by whoever refuses.</summary>
        internal static void TraceRefusal(Thread earlier)
        {
            bool assigned = ReferenceEquals(earlier, server);
            Tracing.TraceLine("AudioAnchor.init: REFUSED. The previous audio server is still running "
                + PreviousServerRetireMs + " ms later ("
                + (assigned ? "its run has not ended it yet" : "its Terminate stopped waiting for it")
                + "), so a second one is not started alongside it; nothing was replaced", TraceLevel.Error);
        }

        /// <summary>
        /// Start the audio server. False, with nothing replaced, when an earlier
        /// server is still alive (<see cref="EarlierServerStillAlive"/>): this
        /// never waits; <see cref="Audio.Initialize"/> does the bounded wait,
        /// outside the server gate, before it calls this under the gate.
        /// </summary>
        public static bool Init(Devices.Device inDev, Devices.Device outDev)
        {
            Tracing.TraceLine("AudioAnchor.init:" +
                (string)((inDev != null) ? inDev.Name : "") + ' ' +
                (string)((outDev != null) ? outDev.Name : ""), TraceLevel.Info);
            var earlier = EarlierServerStillAlive();
            if (earlier != null)
            {
                TraceRefusal(earlier);
                return false;
            }
            if (server != null)
                Tracing.TraceLine("AudioAnchor.init: the previous audio server ended on its own before its run ended it;"
                    + " a new one is made, and that run's end cannot reach it (it ends only its own generation)", TraceLevel.Warning);
            inDevice = inDev;
            outDevice = outDev;
            var queue = new BlockingCollection<workItem>();
            work = queue;
            var forTest = ServerThreadForTest;
            server = forTest != null ? forTest(queue) : new Thread(() => serverProc(queue));
            server.Name = "AudioServer";
            server.Priority = ThreadPriority.Normal;
            // Engine Track (2026-08-11): background, so a wedged PortAudio
            // close can no longer pin the whole process alive after the UI
            // exits — the field-confirmed orphan jjflexible.exe hang. The
            // orderly path is unchanged: Term() still drains the work queue
            // through Pa_Terminate before the process goes down; background
            // only matters when that path is already stuck, and the old
            // outcome was a ghost process racing the next instance for the
            // config file.
            server.IsBackground = true;
            server.Start();
            // Note the server does the Pa_Initialize().
            Thread.Yield();
            return true;
        }

        /// <summary>
        /// End the audio server: its terminate goes on ITS queue, and this waits
        /// one second for it (after <see cref="Audio.Terminate"/> has waited for
        /// any operation in progress under the server gate, so one second is not
        /// Terminate's whole bound). A server still running after that is
        /// remembered, not forgotten, so the next start waits for it rather than
        /// starting a second server beside it. Nothing to end (never started, or
        /// already ended, or its Init was refused) does nothing.
        /// </summary>
        public static void Term()
        {
            Tracing.TraceLine("AudioAnchor.Terminate", TraceLevel.Info);
            var ending = server;
            var queue = work;
            if (ending == null)
            {
                Tracing.TraceLine("AudioAnchor.Terminate: no audio server is running; nothing to end", TraceLevel.Info);
                return;
            }
            server = null;
            try
            {
                workItem item = new workItem(workItems.terminate);
                queue.Add(item);
                if (!ending.Join(1000))
                {
                    s_unretired = ending;
                    Tracing.TraceLine("AudioAnchor.Terminate:server didn't terminate within 1000 ms; it is"
                        + " remembered, and the next start waits for it before making another", TraceLevel.Error);
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("AudioAnchor.Terminate exception:" + ex.Message, TraceLevel.Error);
            }
        }

        /// <summary>
        /// The PaStreamParameters for a stream block. Shared by negotiate and
        /// open so the format the rate was checked against is byte-for-byte the
        /// format the stream is opened with — a rate accepted for one channel
        /// count or latency is not evidence about another.
        /// </summary>
        private static PortAudio.PaStreamParameters deviceParams(Audio.StreamCB cb)
        {
            PortAudio.PaStreamParameters p = new PortAudio.PaStreamParameters();
            p.device = cb.Device.DevinfoID;
            // The device's own channel count, not a hardcoded 2. This was
            // `p.channelCount = 2` unconditionally, which PortAudio must reject
            // on a one-channel device — so a mono microphone could not be used
            // at all, and the only workaround (gang two interface inputs, pan
            // both to centre) needed a multi-channel interface to perform. A
            // single mono USB headset mic had no workaround whatever, and a
            // mono device is frequently somebody's only microphone.
            p.channelCount = channelsFor(cb.Device);
            p.sampleFormat = PortAudio.PaSampleFormat.paFloat32;
            p.suggestedLatency = (cb.Device.Type == Devices.DeviceTypes.input) ?
                cb.Device.defaultLowInputLatency : cb.Device.defaultLowOutputLatency;
            // Zero normally. Non-zero only when negotiation engaged the
            // WASAPI shared-mode converter as a last resort (#12) — and
            // because this function is the one source of stream parameters,
            // the format the rate was checked against and the format the
            // stream opens with carry the identical stream info, preserving
            // the byte-for-byte invariant this function exists for.
            p.hostApiSpecificStreamInfo = cb.WasapiAutoConvertInfo;
            return p;
        }

        /// <summary>
        /// Log what PortAudio reports about a freshly opened stream: the
        /// driver's own latency claim, and the rate it really settled on.
        /// </summary>
        /// <remarks>
        /// Track J, 2026-09-01 (#462). Our side of the latency budget is
        /// arithmetic and can be read off the source; the driver's side cannot,
        /// and PortAudio has been offering it through <c>Pa_GetStreamInfo</c>
        /// all along with nothing calling it. Logged once per open, so a
        /// session's trace carries the figure without anyone having to
        /// reproduce anything.
        /// <para>
        /// Reported latency is a CLAIM, not a measurement — WASAPI and MME
        /// derive it differently and neither is obliged to be right. The
        /// callback-timing figures in the close summary are the measurement;
        /// this is what the driver said it would be.
        /// </para>
        /// </remarks>
        private static void traceStreamLatency(Audio.StreamCB cb)
        {
            try
            {
                PortAudio.PaStreamInfo info = PortAudio.Pa_GetStreamInfo(cb.Stream);
                bool isInput = (cb.Device.Type == Devices.DeviceTypes.input);
                double reported = isInput ? info.inputLatency : info.outputLatency;
                cb.ReportedDeviceLatency = reported;
                Tracing.TraceLine("audio " + (isInput ? "input" : "output")
                    + " stream latency: PortAudio reports "
                    + (reported * 1000).ToString("F1") + " ms for the device,"
                    + " on top of our own "
                    + AudioBuffering.BufferMilliseconds(cb.BufferSize, cb.SampleRate).ToString("F1")
                    + " ms buffer (stream rate " + info.sampleRate.ToString("F0") + " Hz)",
                    TraceLevel.Info);
            }
            catch (Exception ex)
            {
                // Never fail an open over a diagnostic.
                Tracing.TraceLine("audio stream latency: Pa_GetStreamInfo failed, "
                    + ex.Message, TraceLevel.Info);
            }
        }

        /// <summary>
        /// Channels to open on a saved device: stereo when it has two or more,
        /// mono when it genuinely has one. Mirrors
        /// <see cref="Devices.DeviceInfo.OpenChannels"/> for the persisted
        /// shape, which is what the engine holds.
        /// </summary>
        internal static int channelsFor(Devices.Device d)
        {
            if (d == null) return Devices.StreamChannels;
            int native = (d.Type == Devices.DeviceTypes.input)
                ? d.maxInputChannels : d.maxOutputChannels;
            return (native >= Devices.StreamChannels) ? Devices.StreamChannels : 1;
        }

        /// <summary>
        /// The host API a device index actually belongs to, read from
        /// PortAudio inside the server's own initialisation.
        /// </summary>
        /// <remarks>
        /// Track E, 2026-08-16. The engine logged device name and sample rate
        /// and never the host API — and the name is identical across all four
        /// APIs, so the trace could not distinguish an MME open from a WASAPI
        /// one. For a stream whose host API decides whether its reported rate
        /// is genuine or quietly resampled, that was the single most useful
        /// fact missing from the log. Read live rather than taken from the
        /// saved device record, because the record can be an older file and
        /// the point of the line is what really happened.
        /// </remarks>
        private static string hostApiOf(int devInfoId)
        {
            try
            {
                PortAudio.PaDeviceInfo info = PortAudio.Pa_GetDeviceInfo(devInfoId);
                return PortAudio.Pa_GetHostApiInfo(info.hostApi).name ?? "unknown host API";
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("hostApiOf(" + devInfoId + ") failed: " + ex.Message, TraceLevel.Info);
                return "unknown host API";
            }
        }

        /// <summary>
        /// True when a device index belongs to WASAPI — the one host API
        /// whose shared-mode rate refusal has a caller-side remedy (#12).
        /// Read live for the same reason hostApiOf is.
        /// </summary>
        private static bool isWasapiDevice(int devInfoId)
        {
            try
            {
                PortAudio.PaDeviceInfo info = PortAudio.Pa_GetDeviceInfo(devInfoId);
                return PortAudio.Pa_GetHostApiInfo(info.hostApi).type
                    == PortAudio.PaHostApiTypeId.paWASAPI;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// The host API TYPE a device index belongs to, read live, or null
        /// when PortAudio will not say. For the WASAPI-only state handler
        /// (#1145), which must never be registered on any other stream.
        /// </summary>
        private static PortAudio.PaHostApiTypeId? hostApiTypeOf(int devInfoId)
        {
            try
            {
                PortAudio.PaDeviceInfo info = PortAudio.Pa_GetDeviceInfo(devInfoId);
                return PortAudio.Pa_GetHostApiInfo(info.hostApi).type;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Ask PortAudio to tell us when this stream ends (#1145). Called on
        /// this thread right after a successful open, while the stream is
        /// stopped, which is when PortAudio accepts it. Both answers are
        /// checked and a refusal traced as an Error: a detector that failed to
        /// register looks exactly like a healthy one otherwise.
        /// </summary>
        private static void watchStreamEnd(Audio.StreamCB cb)
        {
            try
            {
                PortAudio.PaError erv = StreamEndNative.SetStreamFinishedCallback(cb.Stream, Audio.finishedCallback);
                cb.FinishedCallbackRegistered = (erv == PortAudio.PaError.paNoError);
                if (!cb.FinishedCallbackRegistered)
                {
                    Tracing.TraceLine("audio " + cb.StreamName + " stream: PortAudio refused the stream-finished"
                        + " callback (" + PortAudio.Pa_GetErrorText(erv) + "); a stream that dies on its own"
                        + " will only be noticed if its callback stops", TraceLevel.Error);
                }
                PortAudio.PaHostApiTypeId? type = hostApiTypeOf(cb.Device.DevinfoID);
                if (type.HasValue && StreamEnd.WasapiStateHandlerAllowed(type.Value))
                {
                    erv = StreamEndNative.SetWasapiStreamStateHandler(cb.Stream, Audio.wasapiStateCallback,
                        (IntPtr)cb.CBUser);
                    if (erv != PortAudio.PaError.paNoError)
                    {
                        Tracing.TraceLine("audio " + cb.StreamName + " stream: PortAudio refused the WASAPI state"
                            + " handler (" + PortAudio.Pa_GetErrorText(erv) + "); a death will be traced without"
                            + " its HRESULT", TraceLevel.Error);
                    }
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("audio " + cb.StreamName + " stream: could not watch for the stream ending: "
                    + ex.Message, TraceLevel.Error);
            }
        }

        /// <summary>
        /// True for the five rates Opus can encode. There is no 44.1 kHz mode,
        /// which is exactly why a device that insists on 44100 cannot simply be
        /// accommodated by opening the stream and hoping.
        /// </summary>
        internal static bool isOpusRate(uint rate)
        {
            return rate == 8000 || rate == 12000 || rate == 16000
                || rate == 24000 || rate == 48000;
        }

        /// <summary>
        /// The server thread's body: PortAudio's initialisation, then this
        /// server's OWN queue (<paramref name="queue"/>), never the static
        /// <see cref="work"/>, which a later Init replaces (the H2 split).
        /// </summary>
        private static void serverProc(BlockingCollection<workItem> queue)
        {
            PortAudio.PaError erv;
            erv = PortAudio.Pa_Initialize();
            if (erv < 0)
            {
                Tracing.TraceLine("Init error:" + PortAudio.Pa_GetErrorText(erv), TraceLevel.Error);
                return;
            }
            ServeQueue(queue);
        }

        /// <summary>
        /// Take and run the items of one server's own queue until its terminate
        /// completes it. Bound to that queue: a server left running by a timed
        /// out Term can never take a later server's items.
        /// </summary>
        internal static void ServeQueue(BlockingCollection<workItem> queue)
        {
            PortAudio.PaError erv;
            while (!queue.IsAddingCompleted)
            {
                workItem item;
                try { item = queue.Take(); }
                catch (InvalidOperationException)
                {
                    break;
                }

                // #1145 backstop. Every case but terminate dereferences the
                // stream block, and this thread has no handler: a null here
                // used to throw on the AudioServer thread and end the process.
                // Audio.Start, Stop and Finished now refuse a closed stream
                // before posting, so reaching this is a bug, said loudly and
                // survived.
                if (item.StreamBlock == null && item.Type != workItems.terminate)
                {
                    Tracing.TraceLine("AudioServer: a " + item.Type + " work item arrived for a stream that is"
                        + " already closed; skipped", TraceLevel.Error);
                    continue;
                }

                switch (item.Type)
                {
                    case workItems.negotiate:
                        {
                            // Settle the sample rate BEFORE the caller derives
                            // anything from it. This check used to live in the
                            // open case below, which runs long after Audio.Open
                            // has sized its buffers and built the Opus encoder
                            // from the rate it *asked* for — so a device that
                            // refused 48 kHz got a stream at its own rate
                            // feeding a codec still convinced it was 48 kHz.
                            // Nothing failed and nothing was logged: the input
                            // callback simply fired 9.19 times a second instead
                            // of 10, and we emitted ~92 Opus frames per second
                            // where the radio expects 100. That reads as
                            // periodic gaps, not as a broken feature, which is
                            // why it survived.
                            var cb = item.StreamBlock;
                            PortAudio.PaStreamParameters devParms = deviceParams(cb);
                            PortAudio.PaStreamParameters* nullParms = null;
                            PortAudio.PaStreamParameters* p1 = (cb.Device.Type == Devices.DeviceTypes.input) ?
                                &devParms : nullParms;
                            PortAudio.PaStreamParameters* p2 = (cb.Device.Type == Devices.DeviceTypes.output) ?
                                &devParms : nullParms;

                            uint requested = cb.SampleRate;
                            // The host API is named on every one of these lines
                            // because it is what decides whether the answer is
                            // genuine: MME resamples on the way through and will
                            // accept almost anything, so "accepts 48 kHz" from
                            // MME is a statement about MME rather than about the
                            // hardware. WASAPI's answer is about the hardware.
                            string negApi = hostApiOf(cb.Device.DevinfoID);
                            if (requested > 0
                                && PortAudio.Pa_IsFormatSupported(ref *p1, ref *p2, (double)requested) == 0)
                            {
                                Tracing.TraceLine("server:negotiate:" + cb.Device.Name
                                    + " [" + negApi + ", " + devParms.channelCount + " ch]"
                                    + " accepts the requested " + requested + " Hz", TraceLevel.Info);
                            }
                            else
                            {
                                // Candidates: the device's own default first —
                                // it is the rate the hardware is most likely
                                // actually running — then the usual ladder.
                                var candidates = new List<uint>();
                                uint dflt = (uint)cb.Device.defaultSampleRate;
                                if (dflt > 0) candidates.Add(dflt);
                                foreach (uint r in new uint[] { 48000, 44100, 32000, 24000, 16000, 12000, 8000 })
                                {
                                    if (!candidates.Contains(r)) candidates.Add(r);
                                }
                                // An Opus stream may only consider rates Opus
                                // can encode. Accepting 44100 here because the
                                // device likes it would put us straight back
                                // into the mismatch this work item exists to
                                // prevent — the codec has no 44.1 kHz mode to
                                // follow the device into.
                                if (cb.UseOpus) candidates.RemoveAll(r => !isOpusRate(r));

                                uint settled = 0;
                                foreach (uint cand in candidates)
                                {
                                    if (cand == requested) continue; // already refused
                                    if (PortAudio.Pa_IsFormatSupported(ref *p1, ref *p2, (double)cand) == 0)
                                    {
                                        settled = cand;
                                        break;
                                    }
                                }

                                if (settled != 0)
                                {
                                    Tracing.TraceLine("server:negotiate:" + cb.Device.Name
                                        + " [" + negApi + ", " + devParms.channelCount + " ch]"
                                        + " refused " + requested + " Hz, using " + settled
                                        + " Hz" + (cb.UseOpus ? " (Opus-legal)" : ""), TraceLevel.Error);
                                    cb.SampleRate = settled;
                                }
                                else
                                {
                                    // Nothing was accepted natively. For an
                                    // Opus stream on a WASAPI device there is
                                    // one more honest move before giving up
                                    // (#12): the endpoint's shared-mode format
                                    // is a rate Opus cannot encode — 44.1 kHz
                                    // being the usual one — and the ladder
                                    // legally cannot follow the device there.
                                    // Engage WASAPI's own shared-mode
                                    // converter (paWinWasapiAutoConvert) and
                                    // keep the requested rate: the codec gets
                                    // the cadence it needs, Windows bridges
                                    // the rates, and the trace says plainly
                                    // that resampling is happening — the
                                    // native-first ordering above means every
                                    // device that CAN run without conversion
                                    // still does.
                                    bool rescued = false;
                                    if (cb.UseOpus && isWasapiDevice(cb.Device.DevinfoID))
                                    {
                                        cb.WasapiAutoConvertInfo = WasapiAutoConvert.Allocate();
                                        devParms.hostApiSpecificStreamInfo = cb.WasapiAutoConvertInfo;
                                        if (PortAudio.Pa_IsFormatSupported(ref *p1, ref *p2, (double)requested) == 0)
                                        {
                                            rescued = true;
                                            Tracing.TraceLine("server:negotiate:" + cb.Device.Name
                                                + " [" + negApi + ", " + devParms.channelCount + " ch]"
                                                + " offers no Opus-legal rate natively (device default "
                                                + cb.Device.defaultSampleRate + " Hz); opening at "
                                                + requested + " Hz with the WASAPI shared-mode "
                                                + "converter engaged — Windows resamples between the "
                                                + "stream and the device's own rate. Native, "
                                                + "conversion-free audio needs the device set to "
                                                + requested + " Hz in Windows Sound settings.",
                                                TraceLevel.Error);
                                        }
                                        else
                                        {
                                            WasapiAutoConvert.Release(ref cb.WasapiAutoConvertInfo);
                                            devParms.hostApiSpecificStreamInfo = IntPtr.Zero;
                                        }
                                    }
                                    if (!rescued)
                                    {
                                        // Keep the requested rate and let
                                        // Pa_OpenStream produce the real error
                                        // text — PortAudio's own answer is
                                        // worth more to whoever reads the
                                        // trace than a rate invented here.
                                        // With the AutoConvert rescue above,
                                        // reaching this under WASAPI means
                                        // even the converter was refused;
                                        // under other host APIs it means what
                                        // it always did.
                                        Tracing.TraceLine("server:negotiate:" + cb.Device.Name
                                            + " [" + negApi + ", " + devParms.channelCount + " ch]"
                                            + " reported no usable rate (device default "
                                            + cb.Device.defaultSampleRate + " Hz); leaving " + requested
                                            + " Hz for the open to fail on. Set the device to 48000 Hz in "
                                            + "Windows Sound settings, or choose MME as the audio system, "
                                            + "which converts rates for you.", TraceLevel.Error);
                                    }
                                }
                            }
                            cb.RateSettled = true;
                        }
                        break;
                    case workItems.open:
                        {
                            Tracing.TraceLine("server:open:" + item.StreamBlock.Device.Name
                                + " [" + hostApiOf(item.StreamBlock.Device.DevinfoID) + "] "
                                + item.StreamBlock.SampleRate + " Hz, "
                                + item.StreamBlock.Channels + " channel(s)"
                                + (item.StreamBlock.WasapiAutoConvertInfo != IntPtr.Zero
                                    ? ", WASAPI shared-mode converter engaged" : ""), TraceLevel.Info);
                            PortAudio.PaStreamParameters devParms = deviceParams(item.StreamBlock);
                            PortAudio.PaStreamParameters* nullParms = null;
                            PortAudio.PaStreamParameters* p1 = (item.StreamBlock.Device.Type == Devices.DeviceTypes.input) ?
                                &devParms : nullParms;
                            PortAudio.PaStreamParameters* p2 = (item.StreamBlock.Device.Type == Devices.DeviceTypes.output) ?
                                &devParms : nullParms;

                            erv = PortAudio.Pa_IsFormatSupported(ref *p1, ref *p2, (double)item.StreamBlock.SampleRate);
                            if (erv != 0)
                            {
                                // The rate was negotiated against this exact
                                // format moments ago, so a refusal now means
                                // the device changed underneath us. Opening
                                // anyway and rewriting the rate — which is what
                                // this code used to do — would reintroduce the
                                // encoder/stream split, so fail instead. The
                                // caller sees the false return Open always
                                // promised.
                                Tracing.TraceLine("server:open:device no longer accepts "
                                    + item.StreamBlock.SampleRate + " Hz ("
                                    + PortAudio.Pa_GetErrorText(erv) + "); not opening",
                                    TraceLevel.Error);
                            }
                            else
                            {
                                // framesPerBuffer, not sample count. BufferSize
                                // counts samples of the STEREO path the codec
                                // and the queues work in, so frames are always
                                // BufferSize / 2 — the device's own channel
                                // count does not enter into it. A mono device
                                // hands back half as many samples for the same
                                // number of frames, which is what the callbacks
                                // walk (see data.Channels there).
                                erv = PortAudio.Pa_OpenStream(
                                    out item.StreamBlock.Stream,
                                    ref *p1,
                                    ref *p2,
                                    item.StreamBlock.SampleRate,
                                    item.StreamBlock.BufferSize / Devices.StreamChannels,
                                    PortAudio.PaStreamFlags.paNoFlag,
                                    item.StreamBlock.CB,
                                    (IntPtr)item.StreamBlock.CBUser);
                                if (erv < 0)
                                {
                                    Tracing.TraceLine("open error:" + PortAudio.Pa_GetErrorText(erv), TraceLevel.Error);
                                }
                                else
                                {
                                    item.StreamBlock.Open = true;
                                    traceStreamLatency(item.StreamBlock);
                                    // #1145: only a stream that opened is watched.
                                    watchStreamEnd(item.StreamBlock);
                                    // Track RT: its callbacks' lines are written off the audio thread from now on.
                                    item.StreamBlock.Lines.Attach();
                                }
                            }
                        }
                        break;
                    case workItems.start:
                        {
                            Tracing.TraceLine("server:start", TraceLevel.Info);
                            if (item.StreamBlock.Open & !item.StreamBlock.Started)
                            {
                                // #1145: a fresh start is alive until it ends on
                                // its own again; and the test-only abort switch,
                                // if armed, is armed afresh for each start.
                                item.StreamBlock.Died = false;
                                item.StreamBlock.TestAbortDueTick = TestStreamAbort.DueTickFor(
                                    item.StreamBlock.Device.Type == Devices.DeviceTypes.input,
                                    item.StreamBlock.UseOpus, Environment.TickCount64);
                                // Track RT: a new run, whose summary is still to come.
                                item.StreamBlock.Lines.BeginRun();
                                erv = PortAudio.Pa_StartStream(item.StreamBlock.Stream);
                                item.StreamBlock.Active = (erv >= 0);
                                if (item.StreamBlock.Active)
                                {
                                    // Clear out any prior stuff in the queue (output only).
                                    if (item.StreamBlock.Q != null)
                                    {
                                        item.StreamBlock.Q.Clear();
                                    }
                                    Tracing.TraceLine("server:start channel started", TraceLevel.Info);
                                    item.StreamBlock.Started = true;
                                }
                                else
                                {
                                    Tracing.TraceLine("start error:" + PortAudio.Pa_GetErrorText(erv), TraceLevel.Error);
                                }
                            }
                            else Tracing.TraceLine("start error:stream not open or start/stop error", TraceLevel.Error);
                        }
                        break;
                    case workItems.stop:
                    case workItems.close:
                        {
                            Tracing.TraceLine("serverProc:stop or close", TraceLevel.Info);
                            if (item.StreamBlock.Open && item.StreamBlock.Started)
                            {
                                item.StreamBlock.Active = false;
                                // Wait for the callback to complete the stream —
                                // BOUNDED (Engine Track, 2026-08-11). This wait
                                // was unbounded; a stuck device or driver left
                                // the AudioServer thread here forever, every
                                // later work item (including the input stream's
                                // close) queued behind it, Audio.Finished()
                                // waiting on that close forever, and the whole
                                // process pinned — the orphan-shutdown chain.
                                int activeWait = 20; // ~2.2 s at 110 ms/poll
                                while ((int)PortAudio.Pa_IsStreamActive(item.StreamBlock.Stream) == 1
                                    && activeWait-- > 0) Thread.Sleep(110);
                                Tracing.TraceLine("serverProc:stop or close:wait done", TraceLevel.Info);
                                if ((int)PortAudio.Pa_IsStreamActive(item.StreamBlock.Stream) == 1)
                                {
                                    // The callback never completed: error path.
                                    // Abort discards pending buffers instead of
                                    // waiting for a driver that already isn't
                                    // answering.
                                    Tracing.TraceLine("serverProc:stream still active after 2.2s, aborting stream", TraceLevel.Error);
                                    erv = PortAudio.Pa_AbortStream(item.StreamBlock.Stream);
                                }
                                else
                                {
                                    erv = PortAudio.Pa_StopStream(item.StreamBlock.Stream);
                                }
                                Tracing.TraceLine("serverProc:stop or close:stop done", TraceLevel.Info);
                                if (erv < 0)
                                {
                                    Tracing.TraceLine("stop error:" + PortAudio.Pa_GetErrorText(erv), TraceLevel.Error);
                                }
                                // Track RT (#1232): the stream has stopped, so no
                                // callback runs. Its summary is written now unless
                                // the off-audio writer already wrote it after the
                                // completing callback; exactly once either way, and
                                // also when no callback completed (the abort above,
                                // a device that died), which wrote none before.
                                item.StreamBlock.Lines.EndRun();
                                item.StreamBlock.Started = false;
                            }
                            if (item.Type == workItems.close)
                            {
                                Tracing.TraceLine("serverProc:close", TraceLevel.Info);
                                if (item.StreamBlock.Open)
                                {
                                    erv = PortAudio.Pa_CloseStream(item.StreamBlock.Stream);
                                    if (erv != 0) Tracing.TraceLine("close of stream returned: " + PortAudio.Pa_GetErrorText(erv), TraceLevel.Error);
                                    else item.StreamBlock.Open = false;
                                }
                                if (item.StreamBlock.opusPool != null) item.StreamBlock.opusPool.Done();
                                if (item.StreamBlock.Encoder != null)
                                {
                                    OpusEncoder enc = item.StreamBlock.Encoder;
                                    // Null it FIRST — the setter drops the
                                    // pipeline's encode delegate with it, so a
                                    // frame arriving late finds nothing to
                                    // encode rather than a disposed encoder.
                                    item.StreamBlock.Encoder = null;
                                    enc.Dispose();
                                }
                                if (item.StreamBlock.Decoder != null) item.StreamBlock.Decoder.Dispose();
                                WasapiAutoConvert.Release(ref item.StreamBlock.WasapiAutoConvertInfo);
                                // Track RT: what is left written, and the stream's lines no longer drained.
                                item.StreamBlock.Lines.Detach();
                                Audio.queues.Remove(item.StreamBlock.CBUser);
                            }
                        }
                        break;
                    case workItems.terminate:
                        {
                            Tracing.TraceLine("Audio server terminating portaudio", TraceLevel.Info);
                            erv = PortAudio.Pa_Terminate();
                            if (erv == 0) Tracing.TraceLine("AudioServer:portAudio terminated", TraceLevel.Info);
                            else Tracing.TraceLine("Pa_Terminate returned: " + PortAudio.Pa_GetErrorText(erv), TraceLevel.Error);
                            queue.CompleteAdding(); // exit the loop
                        }
                        break;
                }
            }
            Tracing.TraceLine("Audioserver done", TraceLevel.Info);
        }
    }

    public unsafe class Audio
    {
        private const uint defaultBufsize = 115200;
        private IntPtr stream = (IntPtr)0;

        internal Devices.Device inDevice { get { return AudioAnchor.inDevice; } }
        internal Devices.Device outDevice { get { return AudioAnchor.outDevice; } }

        private static PortAudio.PaStreamCallbackDelegate inCallback = new PortAudio.PaStreamCallbackDelegate(inputCallback);
        private static PortAudio.PaStreamCallbackDelegate outCallback = new PortAudio.PaStreamCallbackDelegate(outputCallback);
        // #1145: held here for the same reason as the two above. Native code
        // keeps these pointers for the life of each stream, so the collector
        // must never be able to take them.
        internal static readonly StreamEndNative.StreamFinishedCallback finishedCallback =
            new StreamEndNative.StreamFinishedCallback(streamFinished);
        internal static readonly StreamEndNative.WasapiStreamStateCallback wasapiStateCallback =
            new StreamEndNative.WasapiStreamStateCallback(wasapiStateChanged);

        public delegate void WavCallback(float[] data);
        public delegate void OpusCallback(byte[] data);
        public delegate void AudioSentCallback();

        /// <summary>
        /// Make before break for a transmit capture swap (Sprint 49 Track H2
        /// split, repair 1). Two capture streams on one device share one of
        /// these while one replaces the other, and exactly one of them, the
        /// <see cref="Active"/> one, feeds the transmit chain (source mux,
        /// conditioner, meter, encoder, send). The replacement is STARTED while
        /// the running stream carries on, standing by: its callbacks feed
        /// nothing. Once it is producing, the swap asks for it (<see cref="Next"/>),
        /// and the running stream's own callback hands over at the END of the
        /// buffer it is processing, so the replacement's next buffer is the
        /// first it feeds and the microphone is never stopped first. If the
        /// running stream has stopped producing, the swap takes over by force.
        /// <para>
        /// Repair 2: this object says only WHICH stream may feed the chain. It
        /// no longer keeps the two callbacks apart; the chain's own
        /// <see cref="TxChainGate"/> does that, for every callback of each
        /// stream's life, including one already inside when this was made
        /// (Codex's re-check). And a hand-over now has an outcome,
        /// <see cref="State"/>: it completes once, or it is withdrawn once,
        /// never both. A key-down withdraws it (the running stream simply
        /// carries on), and so does a running stream that finds the radio keyed
        /// at the end of its buffer, so no hand-over completes while keyed and
        /// no captured audio is fed twice into an over.
        /// </para>
        /// No allocation on the callback.
        /// </summary>
        internal sealed class TxCaptureHandover
        {
            /// <summary>Nobody has asked yet.</summary>
            public const int Idle = 0;
            /// <summary><see cref="Next"/> asks to take over at the end of <see cref="Active"/>'s next buffer.</summary>
            public const int Requested = 1;
            /// <summary>Done: <see cref="Active"/> is (or, for a moment, is about to be) the replacement.</summary>
            public const int TookOver = 2;
            /// <summary>Withdrawn before it completed (a key-down, or the radio keyed): <see cref="Active"/> carries on, for good.</summary>
            public const int Withdrawn = 3;

            /// <summary>The one stream whose callback may feed the chain.</summary>
            public StreamCB Active;
            /// <summary>The replacement asking to take over; null when nobody is asking.</summary>
            public StreamCB Next;
            /// <summary><see cref="Idle"/>, <see cref="Requested"/>, <see cref="TookOver"/> or <see cref="Withdrawn"/>; moved only by compare-and-swap, so exactly one outcome wins.</summary>
            public int State;
        }

        internal class StreamCB
        {
            public Devices.Device Device;
            public bool Open = false;
            public bool Active = false;
            public bool Started = false; // true if started and out of start/stop code.
            public IntPtr Stream;
            // ── #1145: a stream that ends on its own ──
            /// <summary>Set by PortAudio's finished callback when the stream ended while still Active. Cleared at each start.</summary>
            public volatile bool Died;
            public long LastInputTick;
            public int InputTimeoutMs;

            // The worker saw a first buffer, but the hand-over may run much later.
            // Use the same three periods plus slack as the old stream's hand-over.
            public bool InputStopped => Died || (InputTimeoutMs > 0 &&
                (!System.Threading.Volatile.Read(ref Active) ||
                 Environment.TickCount64 - System.Threading.Volatile.Read(ref LastInputTick) >= InputTimeoutMs));
            /// <summary>Called on PortAudio's thread when <see cref="Died"/> is set. Must only signal; it must not block or call PortAudio.</summary>
            public volatile Action DiedHook;
            public bool FinishedCallbackRegistered;
            /// <summary>The last WASAPI state report, WASAPI streams only. Zero reports means none arrived.</summary>
            public volatile int WasapiStateReports;
            public uint WasapiStateFlags;
            public uint WasapiErrorId;
            /// <summary>JJFLEX_TEST_STREAM_ABORT: when this start aborts, on Environment.TickCount64; 0 for never.</summary>
            public long TestAbortDueTick;
            /// <summary>
            /// The capture hand-over this stream shares with the stream it is
            /// replacing or was replaced by (the H2 split, repair 1), or null for
            /// a stream that never took part in a swap. Read once per callback.
            /// </summary>
            public TxCaptureHandover Handover;
            public bool IsAlive
            {
                get { return ((int)PortAudio.Pa_IsStreamActive(Stream) == 1); }
            }
            public bool UseOpus = false;
            public uint OpusFrameSZ;
            public bufPool opusPool;
            /// <summary>
            /// The shared transmit tail — injection, conditioning, metering,
            /// encode, send — written once so the capture callback and the
            /// self-clocked source cannot drift apart. See TxFramePipeline.
            /// </summary>
            public readonly TxFramePipeline TxPipeline = new TxFramePipeline();
            private OpusEncoder _encoder;
            /// <summary>
            /// Setting this rebinds the pipeline's encode step in the same
            /// breath, so there is no window in which the stream holds one
            /// encoder and the pipeline encodes through another — including at
            /// close, where a null here nulls the pipeline's too and a frame
            /// arriving late cannot reach a disposed encoder.
            /// </summary>
            public OpusEncoder Encoder
            {
                get { return _encoder; }
                set
                {
                    _encoder = value;
                    // Track J, 2026-09-01 (#460): the encode step is now built
                    // from the encoder rather than being its Encode method
                    // directly, because a MONO encoder needs the pipeline's
                    // interleaved-stereo frame folded first. The choice is
                    // derived from the encoder's own InputChannels, so a stereo
                    // encoder still gets exactly value.Encode and the two can
                    // never disagree about which shape is in flight.
                    TxPipeline.Encode = OpusEncodeProfile.BuildEncodeStep(value);
                }
            }
            public OpusDecoder Decoder;

            /// <summary>
            /// This stream's answer to the pipeline's teardown question,
            /// cached once. The input callback passes it a hundred times a
            /// second and must not allocate a closure per frame.
            /// </summary>
            public readonly Func<bool> IsActive;

            public StreamCB()
            {
                IsActive = () => Active;
                Lines = new StreamLines(this);
            }
            /// <summary>
            /// The buffers waiting for the output callback. A single-producer
            /// ring the callback reads with no lock and no allocation (Track RT,
            /// #1232, item 6); it was <c>Queue.Synchronized</c>, whose lock the
            /// receive loop's enqueue shares with the callback.
            /// </summary>
            public RxBufferQueue Q = new RxBufferQueue();
            /// <summary>
            /// What the callbacks record for the trace, and the stream's closing
            /// summaries, written off the audio thread (Track RT, #1232).
            /// </summary>
            public readonly StreamLines Lines;
            /// <summary>
            /// What this stream is FOR, in the words a trace reader needs:
            /// "receive", "transmit", "CW monitor". Every line the callbacks
            /// write names it.
            /// </summary>
            /// <remarks>
            /// <b>Every output line said "audio output stream" until 2026-09-02,
            /// and a connected session has TWO output streams</b> — the receive
            /// audio and the CW monitor, both opened on the same device by
            /// remoteAudioProc. The 2026-09-01 captures therefore carry pairs of
            /// summaries such as "1277 silent fill(s), of which 0 were mid-stream
            /// starvation" (the CW monitor, which is fed only while somebody is
            /// keying) sitting beside "8 silent fill(s), of which 6 were
            /// mid-stream starvation" (the receive stream), with nothing in the
            /// line to say which was which. Attributing a starvation to the wrong
            /// stream is the whole cost of that.
            /// </remarks>
            public string StreamName = "output";
            /// <summary>
            /// The playback queue's policy and meters, on output streams only
            /// (#473). Null on input streams.
            /// </summary>
            public RxPlaybackQueue Playback;
            public uint Offset = 0; // outputCallback's buffer offset
            public float[] Buffer; // for output data
            public uint BufferSize;
            public uint SampleRate;
            /// <summary>
            /// Channels the PortAudio stream was opened with: 2 normally, 1 on
            /// a genuinely mono device. The rest of the engine — the Opus
            /// codec, the queues, BufferSize — is stereo throughout, so this
            /// is read in exactly two places: the input callback, which
            /// duplicates a mono capture onto both channels, and the output
            /// callback, which mixes the stereo pair down for a mono device.
            /// </summary>
            public int Channels = Devices.StreamChannels;
            /// <summary>
            /// Unmanaged PaWasapiStreamInfo carrying paWinWasapiAutoConvert,
            /// or zero (the normal case). Set by negotiation as a LAST
            /// resort when a WASAPI endpoint's shared-mode format offers no
            /// Opus-legal rate (#12); deviceParams feeds it to both
            /// Pa_IsFormatSupported and Pa_OpenStream; freed at close.
            /// </summary>
            public IntPtr WasapiAutoConvertInfo = IntPtr.Zero;
            // Set by the AudioServer thread when workItems.negotiate has
            // written the answer into SampleRate. Audio.Open waits on this
            // before it sizes a buffer or builds a codec, because everything
            // downstream of the rate has to agree with the rate the device
            // actually accepted — see the negotiate case in serverProc.
            public bool RateSettled = false;
            public PortAudio.PaStreamCallbackDelegate CB;
            public int CBUser;
            public WavCallback WavInputHandler;
            public OpusCallback OpusInputHandler
            {
                get { return TxPipeline.Handler; }
                set { TxPipeline.Handler = value; }
            }
            public AudioSentCallback AudioSent;
            public bool SilentPeriod = false;
            // Audio Track C: optional TX injection source. When engaged, its
            // samples REPLACE the mic capture in inputCallback ahead of the
            // Opus encode (the mic is discarded, never mixed).
            // Sprint 33 Track I: this was typed TxToneGenerator. The slot was
            // never really about tones — it is the one place anything can
            // stand in for the microphone — so it is now ITxInputSource,
            // shared by the test tone and the reference-file player.
            //
            // 2026-08-24: these three, and the encoder and handler above, now
            // live in TxPipeline rather than here. They are still reachable by
            // their old names because two dozen call sites use them and the
            // rename would be churn, but there is only ONE copy of each, and
            // the self-clocked source sees the same one the capture callback
            // does. That is the point: the promise that an injected tone rides
            // the identical path as a voice is now structural.
            public ITxInputSource ToneSource
            {
                get { return TxPipeline.Source; }
                set { TxPipeline.Source = value; }
            }
            // Track I: optional TX conditioning processor (NR + gate), run
            // AFTER the tone injection point and BEFORE the meter, so the
            // meter still measures what genuinely goes to the encoder.
            public TxAudioProcessorCallback InputProcessor
            {
                get { return TxPipeline.Conditioner; }
                set { TxPipeline.Conditioner = value; }
            }
            // Engine Track: optional LUFS meter, fed in inputCallback AFTER
            // the tone injection point so it measures whatever is actually
            // being transmitted, tone or mic.
            public LufsMeter InputMeter
            {
                get { return TxPipeline.Meter; }
                set { TxPipeline.Meter = value; }
            }
            // Engine Track: end-of-stream callback diagnostics. These were
            // static across ALL streams (meaningless with an input and an
            // output stream open at once); now per-stream.
            public int diagBufCount;
            public long diagByteCount;
            // Threads Track (2026-08-12): PortAudio status-flag glitch
            // instrumentation. statusFlags is PortAudio's own per-buffer
            // glitch report — paInputOverflow / paOutputUnderflow are set
            // exactly when audio was dropped — and until now both callbacks
            // received it and threw it away. Logging is per FLAG TRANSITION
            // and per stream close, never per buffer: a per-buffer line
            // floods exactly like the old startOpusInputChannel bug did
            // (tens of lines per millisecond, a 268 MB trace).
            public PortAudio.PaStreamCallbackFlags SeenStatusFlags;
            public long StatusCallbackCount;    // callbacks observed on this stream
            public long FlaggedCallbackCount;   // callbacks carrying any status flag
            public readonly long[] StatusFlagCounts = new long[5]; // per flag, bit order
            // Track B, 2026-08-18 (#29) and #196, 2026-08-23: the output-queue
            // silence instrumentation used to live here as six fields walked by
            // hand inside the callback. It moved into RxPlaybackQueue on
            // 2026-09-02 (#473) so the arithmetic could be driven by a test
            // rather than by a radio, and so the shortfall could be measured in
            // milliseconds instead of counted in events. See Playback above.
            //
            // Track J, 2026-09-01 (#462): the device half of the latency
            // budget, measured rather than assumed.
            //
            // PortAudio hands every callback a PaStreamCallbackTimeInfo, and
            // both callbacks discarded it. It carries the only figure this
            // side of the link cannot compute: how far ahead of the DAC we are
            // writing (output), or how long ago the ADC captured what we are
            // reading (input). Our own buffer arithmetic is exact and knowable
            // from the source; the driver's is not.
            //
            // Min and max only, accumulated with two comparisons per callback
            // and reported in the close summary. A per-callback line here is
            // the trace flood that has cost this project two sessions.
            public double DeviceLatencyMin = double.MaxValue;
            public double DeviceLatencyMax;
            public long DeviceLatencySamples;
            // What PortAudio reported for the stream at open, in seconds. This
            // is the driver's own claim about its buffering, separate from what
            // the callback timing measures — the two disagreeing is itself
            // worth seeing.
            public double ReportedDeviceLatency;
        }
        internal class staticQueues
        {
            // Engine Track (2026-08-11): this table is written by UI /
            // remote-audio threads (Add), the AudioServer thread (Remove), and
            // read from the PortAudio callback threads (getQ). It was a bare
            // Dictionary — a concurrent Add/Remove against a callback's
            // TryGetValue is undefined behaviour. ConcurrentDictionary makes
            // every path safe without adding a lock to the audio callback.
            private readonly ConcurrentDictionary<int, StreamCB> Qs =
                new ConcurrentDictionary<int, StreamCB>();
            private readonly Random rand = new Random();
            public int Add()
            {
                int key;
                do
                {
                    // Locked (Sprint 49 Track H2, rulings repair 1): System.Random
                    // is not thread-safe, and two threads in Next at once can
                    // corrupt it into returning 0 forever, which would spin this
                    // loop. The transmit capture's automatic try now opens a
                    // stream on a worker thread while other threads may open
                    // theirs.
                    lock (rand) key = rand.Next();
                } while (!Qs.TryAdd(key, new StreamCB()));
                return key;
            }
            public void Remove(int key)
            {
                Qs.TryRemove(key, out _);
            }
            public StreamCB getQ(int key)
            {
                StreamCB rv = null;
                Qs.TryGetValue(key, out rv);
                return rv;
            }
        }
        internal static staticQueues queues = new staticQueues();
        private int qKey;
        /// <summary>
        /// stream control block
        /// </summary>
        private StreamCB CBData { get { return queues.getQ(qKey); } }
        /// <summary>
        /// true if stream is active
        /// </summary>
        internal bool IsActive { get { return CBData.IsAlive; } }

        /// <summary>
        /// The producer has stopped feeding this output stream for good, ahead
        /// of the stream being stopped (#1229). See
        /// <see cref="RxPlaybackQueue.NoteFeedEnded"/>. Safe on a closed stream.
        /// </summary>
        internal void NoteFeedEnded()
        {
            CBData?.Playback?.NoteFeedEnded();
        }

        /// <summary>This stream's playback queue, for the receive chain's class and seam marks (Track P2). Null on an input stream or once closed.</summary>
        internal RxPlaybackQueue Playback => CBData?.Playback;
        /// <summary>
        /// buffer size in use
        /// </summary>
        public uint BufferSize
        {
            get { return CBData.BufferSize; }
            internal set { CBData.BufferSize = value; }
        }
        /// <summary>
        /// The rate the stream is actually running at, which is not necessarily
        /// the rate that was asked for — see workItems.negotiate. Read this,
        /// never the requested rate, when reporting to an operator.
        /// </summary>
        public uint SampleRate { get { return CBData?.SampleRate ?? 0; } }
        /// <summary>
        /// This stream's callbacks so far, and how many of them PortAudio
        /// flagged as an input overflow (input samples dropped) or underflow.
        /// The dropout check for a faster transmit callback rate (Sprint 49
        /// Track H, item D) reads these when the stream closes. Indexes follow
        /// <c>statusFlagBits</c>: 0 input underflow, 1 input overflow.
        /// </summary>
        // ── Make before break (the H2 split, repair 1): see TxCaptureHandover ──

        /// <summary>
        /// Make this (opened, not yet started) stream the replacement of
        /// <paramref name="running"/>: from its start it stands by, feeding
        /// nothing, while <paramref name="running"/> carries on feeding the chain.
        /// A null or closed <paramref name="running"/> leaves nobody to hand over,
        /// and <see cref="ForceTakeOver"/> is then the only way in.
        /// <para>
        /// Repair 2: the two must feed one chain, so they must share its
        /// <see cref="TxChainGate"/>. This stream is not started yet, so it
        /// takes the running stream's gate here; a running stream with NO gate
        /// was opened outside the transmit open path, its callbacks have never
        /// taken one, and nothing done now could cover a callback of it already
        /// in flight. That refuses (false), and the swap leaves it running.
        /// </para>
        /// </summary>
        internal bool StandBeside(Audio running)
        {
            var cb = CBData;
            if (cb == null) return false;
            var runningCb = running?.CBData;
            if (runningCb != null)
            {
                var gate = runningCb.TxPipeline.Gate;
                if (gate == null)
                {
                    Tracing.TraceLine("audio: a capture stream cannot stand beside one that is not on a guarded transmit chain;"
                        + " the running stream is left as it is", TraceLevel.Error);
                    return false;
                }
                cb.TxPipeline.Gate = gate;
            }
            var handover = new TxCaptureHandover { Active = runningCb };
            if (runningCb != null) System.Threading.Volatile.Write(ref runningCb.Handover, handover);
            System.Threading.Volatile.Write(ref cb.Handover, handover);
            return true;
        }

        /// <summary>Ask the running stream to hand over at the end of its next buffer. A hand-over already withdrawn stays withdrawn.</summary>
        internal void RequestTakeOver()
        {
            var cb = CBData;
            var handover = cb?.Handover;
            if (handover == null || ReferenceEquals(System.Threading.Volatile.Read(ref handover.Active), cb)) return;
            System.Threading.Volatile.Write(ref handover.Next, cb);
            System.Threading.Interlocked.CompareExchange(ref handover.State, TxCaptureHandover.Requested, TxCaptureHandover.Idle);
        }

        /// <summary>
        /// Withdraw this stream's take-over before it completes (repair 2: a
        /// key-down was admitted). True when it will now never complete (this
        /// call withdrew it, or it was withdrawn already); false when it had
        /// already completed, so this stream is the one feeding the chain.
        /// One compare-and-swap; never waits.
        /// </summary>
        internal bool WithdrawTakeOver() => WithdrawStandby(CBData);

        private static bool WithdrawStandby(StreamCB cb)
        {
            var handover = cb?.Handover;
            if (handover == null) return false;
            while (true)
            {
                int s = System.Threading.Volatile.Read(ref handover.State);
                if (s == TxCaptureHandover.Withdrawn) return true;
                if (s == TxCaptureHandover.TookOver) return false;
                if (System.Threading.Interlocked.CompareExchange(ref handover.State, TxCaptureHandover.Withdrawn, s) == s)
                {
                    System.Threading.Interlocked.CompareExchange(ref handover.Next, null, cb);
                    return true;
                }
            }
        }

        /// <summary>True once this stream's take-over was withdrawn: it will never feed the chain.</summary>
        internal bool TakeOverWithdrawn
        {
            get
            {
                var handover = CBData?.Handover;
                return handover != null && System.Threading.Volatile.Read(ref handover.State) == TxCaptureHandover.Withdrawn;
            }
        }

        /// <summary>True once this stream is the one feeding the chain (always, for a stream that never stood by).</summary>
        internal bool TakenOver
        {
            get
            {
                var cb = CBData;
                if (cb == null) return false;
                var handover = cb.Handover;
                return handover == null || ReferenceEquals(System.Threading.Volatile.Read(ref handover.Active), cb);
            }
        }

        /// <summary>
        /// Take over without the running stream's hand-over, because it has
        /// stopped producing. Never two in the chain: a callback of the other
        /// stream still inside holds the chain's <see cref="TxChainGate"/>, and
        /// every buffer of this stream that arrives meanwhile finds it taken and
        /// feeds nothing. That is as many buffers as the other callback stays
        /// inside, NOT one (repair 2, Codex's characterization): the wait before
        /// a force is bounded, the gap after it is not. A hand-over already
        /// withdrawn is not forced.
        /// </summary>
        internal void ForceTakeOver()
        {
            var cb = CBData;
            var handover = cb?.Handover;
            if (handover == null) return;
            while (true)
            {
                int s = System.Threading.Volatile.Read(ref handover.State);
                if (s == TxCaptureHandover.Withdrawn || s == TxCaptureHandover.TookOver) return;
                if (cb.InputStopped) { WithdrawTakeOver(); return; }
                if (System.Threading.Interlocked.CompareExchange(ref handover.State, TxCaptureHandover.TookOver, s) == s) break;
            }
            System.Threading.Volatile.Write(ref handover.Next, null);
            System.Threading.Volatile.Write(ref handover.Active, cb);
        }

        internal (long Callbacks, long Overflows, long Underflows) InputDropouts
        {
            get
            {
                var cb = CBData;
                if (cb == null) return (0, 0, 0);
                return (System.Threading.Interlocked.Read(ref cb.StatusCallbackCount),
                    System.Threading.Interlocked.Read(ref cb.StatusFlagCounts[1]),
                    System.Threading.Interlocked.Read(ref cb.StatusFlagCounts[0]));
            }
        }

        /// <summary>Measured input device delay plus this stream's callback buffer, in milliseconds.</summary>
        public double InputDrainMilliseconds
        {
            get
            {
                var cb = CBData;
                if (cb == null || cb.SampleRate == 0) return 0;
                double device = System.Threading.Volatile.Read(ref cb.DeviceLatencySamples) > 0
                    ? System.Threading.Volatile.Read(ref cb.DeviceLatencyMax)
                    : cb.ReportedDeviceLatency;
                return device * 1000 + AudioBuffering.BufferMilliseconds(cb.BufferSize, cb.SampleRate);
            }
        }
        /// <summary>
        /// Channels the stream actually opened with — 1 on a mono device, 2
        /// otherwise. Everything downstream is stereo either way; this is the
        /// fact about the hardware, for reporting and tracing.
        /// </summary>
        public int Channels { get { return CBData?.Channels ?? Devices.StreamChannels; } }
        internal OpusDecoder Decoder { get { return CBData?.Decoder; } }
        /// <summary>The playback queue, or null once the stream is closed.</summary>
        internal RxBufferQueue TheQ { get { return CBData?.Q; } }

        /// <summary>
        /// True while this stream is still in the table and PortAudio opened
        /// it. False after a failed open, and after a close: a start that
        /// fails calls <see cref="Finished"/>, which removes the stream, so a
        /// later start, stop or close would find nothing to act on (#1145).
        /// </summary>
        internal bool IsOpen { get { var cb = CBData; return cb != null && cb.Open; } }

        /// <summary>True when the stream ended on its own since it last started (#1145).</summary>
        internal bool Died { get { var cb = CBData; return cb != null && cb.Died; } }
        internal bool InputStopped => CBData?.InputStopped ?? true;
        public static int HandoverWaitMs(int callbacksPerSecond) =>
            3000 / Math.Max(1, callbacksPerSecond > 0 ? callbacksPerSecond : AudioBuffering.DefaultCallbacksPerSecond) + 50;

        /// <summary>What to call, on PortAudio's thread, when the stream dies. Signal only.</summary>
        internal Action DiedHook
        {
            set { var cb = CBData; if (cb != null) cb.DiedHook = value; }
        }

        /// <summary>What is known about how the stream ended, for the trace.</summary>
        internal string EndDetail
        {
            get
            {
                var cb = CBData;
                if (cb == null) return "the stream is closed";
                string wasapi = StreamEnd.DescribeWasapiState(cb.WasapiStateReports, cb.WasapiStateFlags, cb.WasapiErrorId);
                return (cb.FinishedCallbackRegistered ? "PortAudio reported the stream finished" : "no finished callback was registered")
                    + (wasapi.Length > 0 ? "; " + wasapi : "");
            }
        }

        // One trace line per stream for refusals of a closed stream, not one
        // per call: a gate retrying a start every pass would flood.
        private bool _closedRefusalTraced;
        private bool RefuseClosed(StreamCB cb, string what)
        {
            if (cb != null) return false;
            if (!_closedRefusalTraced)
            {
                _closedRefusalTraced = true;
                Tracing.TraceLine("Audio." + what + ":qkey:" + qKey + " refused, the stream is already closed"
                    + " (a failed start closes it); further refusals on this stream are not traced",
                    TraceLevel.Error);
            }
            return true;
        }
        internal WavCallback WavInputHandler
        {
            get { return CBData.WavInputHandler; }
            set { CBData.WavInputHandler = value; }
        }
        internal OpusCallback OpusInputHandler
        {
            get { return CBData.OpusInputHandler; }
            set { CBData.OpusInputHandler = value; }
        }
        internal AudioSentCallback AudioSent
        {
            get { return CBData.AudioSent; }
            set { CBData.AudioSent = value; }
        }
        internal TxFramePipeline TransmitPipeline => CBData?.TxPipeline;

        internal ITxInputSource ToneSource
        {
            get { return CBData?.ToneSource; }
            set { var cb = CBData; if (cb != null) cb.ToneSource = value; }
        }
        internal LufsMeter InputMeter
        {
            get { return CBData?.InputMeter; }
            set { var cb = CBData; if (cb != null) cb.InputMeter = value; }
        }
        internal TxAudioProcessorCallback InputProcessor
        {
            get { return CBData?.InputProcessor; }
            set { var cb = CBData; if (cb != null) cb.InputProcessor = value; }
        }

        internal Audio()
        {
            qKey = queues.Add();
            Tracing.TraceLine("audio:qkey:" + qKey, TraceLevel.Info);
        }

        /// <summary>
        /// Initialize: start the audio server.
        /// </summary>
        /// <param name="inDev">the input Devices.Device to use</param>
        /// <param name="outDev">the output Devices.Device to use</param>
        /// <param name="generation">
        /// The generation of the server this started, which the caller owns and
        /// hands to <see cref="Terminate"/> to end it; 0 when refused.
        /// </param>
        /// <returns>
        /// False when it was refused, with nothing replaced: an earlier server is
        /// still alive <see cref="AudioAnchor.PreviousServerRetireMs"/> later,
        /// whether its run has not ended it yet or its Terminate stopped waiting
        /// for it (the H2 split, and its repair 1). The generation moves only
        /// when a server was started.
        /// </returns>
        public static bool Initialize(Devices.Device inDev, Devices.Device outDev, out long generation)
        {
            generation = 0;
            long until = Environment.TickCount64 + Math.Max(0, AudioAnchor.PreviousServerRetireMs);
            while (true)
            {
                Thread earlier;
                lock (s_serverGate)
                {
                    earlier = AudioAnchor.EarlierServerStillAlive();
                    if (earlier == null)
                    {
                        if (!AudioAnchor.Init(inDev, outDev)) return false;
                        generation = Interlocked.Increment(ref s_serverGeneration);
                        return true;
                    }
                }
                // Waited OUTSIDE the gate: the run that owns that server ends it
                // through Terminate, which takes the gate.
                long left = until - Environment.TickCount64;
                if (left <= 0)
                {
                    AudioAnchor.TraceRefusal(earlier);
                    return false;
                }
                earlier.Join((int)Math.Min(left, 100));
            }
        }

        /// <summary>
        /// End the audio server of <paramref name="generation"/>, the one the
        /// caller's <see cref="Initialize"/> gave it, and only that one. When it
        /// is no longer the live server (already ended, or the caller never
        /// started one: 0), nothing is posted anywhere, so an abandoned run's
        /// late end can never reach a newer run's server (repair 1, Codex's P2).
        /// </summary>
        public static void Terminate(long generation)
        {
            lock (s_serverGate)
            {
                long live = Interlocked.Read(ref s_serverGeneration);
                if (generation <= 0 || generation != live)
                {
                    Tracing.TraceLine("Audio.Terminate: server generation " + generation + " is not the live one ("
                        + live + "); nothing ended", TraceLevel.Info);
                    return;
                }
                Interlocked.Increment(ref s_serverGeneration);
                AudioAnchor.Term();
            }
        }

        // ── The audio server's lifetime as a barrier (Sprint 49 Track H2, join
        // repair 3, Codex's P2) ──
        //
        // The server (AudioAnchor's thread and work queue) is process-global and
        // replaced at every Initialize. Work that runs OFF the thread that owns
        // the server's lifetime (the transmit microphone's opens and closes on
        // their workers) must never post into a server that has been terminated,
        // or into a later run's server. A timed wait for those workers is not a
        // barrier: a worker left behind at its bound could start another open
        // after the teardown had returned.
        //
        // So the server has a generation, bumped at Initialize and at Terminate,
        // and one gate. Initialize and Terminate hold the gate; so does every
        // piece of such work, for the length of one operation, and it runs only
        // if the server it was started under is still the live one. Work already
        // in progress therefore finishes, or closes what it opened, on its own
        // server before that server can be terminated or a new one made; work
        // not yet begun finds the generation moved and does nothing.
        private static readonly object s_serverGate = new object();
        private static long s_serverGeneration;

        /// <summary>
        /// The live audio server's generation: read it where the work is asked
        /// for, and hand it to <see cref="RunOnServer"/> when the work runs.
        /// Moves at every <see cref="Initialize"/> and <see cref="Terminate"/>.
        /// </summary>
        public static long ServerGeneration => Interlocked.Read(ref s_serverGeneration);

        /// <summary>Tests only: what Terminate does to the gate and the generation, without touching a server.</summary>
        internal static void MoveServerGenerationForTest()
        {
            lock (s_serverGate) Interlocked.Increment(ref s_serverGeneration);
        }

        /// <summary>
        /// Run one operation against the audio server, but only if
        /// <paramref name="generation"/> is still the live server and
        /// <paramref name="stillWanted"/> (asked under the gate, immediately
        /// before) says yes. Holds the server's gate for the operation, so
        /// <see cref="Terminate"/> and <see cref="Initialize"/> wait for it.
        /// False when it did not run.
        /// </summary>
        public static bool RunOnServer(long generation, Func<bool> stillWanted, Action operation)
        {
            lock (s_serverGate)
            {
                if (Interlocked.Read(ref s_serverGeneration) != generation) return false;
                if (stillWanted != null && !stillWanted()) return false;
                operation();
                return true;
            }
        }

        /// <summary>
        /// Setup specified device for i/o.
        /// </summary>
        /// <param name="inOut">input/output</param>
        /// <param name="rate">sample rate</param>
        /// <param name="useOpus">(optional) true if for opus input</param>
        /// <param name="outputCallback">(optional) output callback</param>
        /// <param name="cbPerSec">(optional) callbacks per sec, default 10</param>
        /// <param name="profile">
        /// (optional) the Opus ENCODER settings for this stream. Null means
        /// <see cref="OpusEncodeProfile.Shipped"/>, which reproduces exactly
        /// what this method built before the profile existed.
        /// </param>
        /// <returns>new Device, null on failure</returns>
        internal bool Open(Devices.DeviceTypes inOut, uint rate, bool useOpus=false,
            PortAudio.PaStreamCallbackDelegate outputCallback = null,
            int cbPerSec = AudioBuffering.DefaultCallbacksPerSecond,
            OpusEncodeProfile profile = null,
            string streamName = null)
        {
            CBData.Device = (inOut == Devices.DeviceTypes.input) ?
                inDevice : outDevice;
            // Name the stream before anything can trace about it. A connected
            // session has two OUTPUT streams — receive audio and the CW monitor
            // — and until 2026-09-02 every line either of them wrote said only
            // "audio output stream" (#473).
            CBData.StreamName = !string.IsNullOrWhiteSpace(streamName) ? streamName
                : (inOut == Devices.DeviceTypes.input
                    ? (useOpus ? "transmit" : "capture")
                    : (useOpus ? "receive" : "output"));
            CBData.Channels = AudioAnchor.channelsFor(CBData.Device);
            // The host API belongs on this line. It was absent, and the device
            // NAME is identical under all four APIs, so nothing in the trace
            // could tell an MME open from a WASAPI one — on a stream where the
            // API is what decides whether the rate below is genuine or silently
            // resampled. The name here comes from the saved device record; the
            // server logs what PortAudio actually reports for the index it
            // opens, which is the authoritative one if the two ever disagree.
            Tracing.TraceLine("Audio.Open:" + CBData.Device.Name
                + " [" + (string.IsNullOrEmpty(CBData.Device.hostApiName)
                            ? "host API not recorded in audioDevices.xml"
                            : CBData.Device.hostApiName) + "]"
                + " requested " + rate + " Hz, " + CBData.Channels + " channel(s)"
                + (CBData.Channels == 1 ? " (mono device, duplicated to stereo)" : "")
                + ", opus=" + useOpus.ToString(), TraceLevel.Info);
            CBData.SampleRate = (rate == 0) ? (uint)CBData.Device.defaultSampleRate : rate;
            // UseOpus must be set before negotiating: it decides whether 44.1 kHz
            // is a candidate at all.
            CBData.UseOpus = useOpus;

            // Settle the rate with the device before building anything from it.
            // Every size and every codec below reads openRate, never the `rate`
            // parameter — the whole point of this round-trip is that the two can
            // differ, and every consumer must follow the device rather than the
            // request. See workItems.negotiate.
            CBData.RateSettled = false;
            AudioAnchor.work.Add(new AudioAnchor.workItem(AudioAnchor.workItems.negotiate, CBData));
            if (!Tracing.await(() => { var cb = CBData; return cb != null && cb.RateSettled; }, 5000))
            {
                Tracing.TraceLine("Audio.Open:sample rate negotiation did not complete within 5s",
                    TraceLevel.Error);
                return false;
            }
            uint openRate = CBData.SampleRate;
            if (openRate != rate)
            {
                Tracing.TraceLine("Audio.Open:opening at " + openRate
                    + " Hz rather than the requested " + rate + " Hz", TraceLevel.Info);
            }

            if (outputCallback != null) CBData.CB = outputCallback;
            else
            {
                // Use the default callback defined here.
                CBData.CB = (CBData.Device.Type == Devices.DeviceTypes.input) ? inCallback : outCallback;
            }
            CBData.CBUser = qKey;
            uint bufSZ;
            if (useOpus)
            {
                // The rate table lives in OpusEncodeProfile.TryGetSamplingRate
                // now, so the no-microphone transmit path builds its encoder
                // through the same one rather than a copy.
                if (!OpusEncodeProfile.TryGetSamplingRate(openRate, out POpusCodec.Enums.SamplingRate oRate))
                {
                    // Was a silent fall-through to 48 kHz. Negotiation only
                    // ever hands back an Opus-legal rate, so arriving here
                    // means the device accepted nothing at all — and
                    // encoding at a rate the stream is not running is the
                    // defect, not the fallback.
                    Tracing.TraceLine("Audio.Open:" + openRate
                        + " Hz is not a rate Opus can encode; refusing to open",
                        TraceLevel.Error);
                    return false;
                }
                // Track J, 2026-09-01 (#460): every encoder decision now comes
                // from one profile instead of three literals written here.
                // Passing null gives OpusEncodeProfile.Shipped, which builds
                // the identical encoder these three lines did — stereo,
                // SuperWideband, 10 ms frames, application Audio, no bitrate
                // set. The old form constructed at 20 ms and then reassigned
                // EncoderDelay; the state it left behind is the same state the
                // four-argument constructor reaches directly.
                var opusProfile = profile ?? OpusEncodeProfile.Shipped;
                // always create the encoder to get values for bufSZ.
                CBData.Encoder = opusProfile.CreateEncoder(oRate);
                // The PIPELINE's frame, not the codec's: the transmit chain is
                // interleaved stereo end to end whatever the encoder's channel
                // count is, and a mono encoder is fed by folding at the encode
                // step (see OpusEncodeProfile.BuildEncodeStep). Writing
                // Devices.StreamChannels rather than a bare 2 says which of the
                // two channel counts this one is — the value is unchanged.
                CBData.OpusFrameSZ = (uint)CBData.Encoder.FrameSizePerChannel
                    * (uint)Devices.StreamChannels;
                // The buffer that holds cbPerSec callbacks' worth of that.
                // Extracted to AudioBuffering, float arithmetic and all, so the
                // dominant latency term is nameable and testable (#462).
                bufSZ = AudioBuffering.OpusBufferFloats(
                    openRate, CBData.Encoder.FrameSizePerChannel, cbPerSec);
                if (bufSZ < CBData.OpusFrameSZ)
                {
                    // Below one whole Opus frame per callback the arithmetic
                    // above truncates toward zero, and a stream opened with a
                    // buffer of nothing is an absent audio path rather than a
                    // degraded one. Refuse, and say which number caused it.
                    Tracing.TraceLine("Audio.Open:" + cbPerSec + " callbacks/second leaves "
                        + bufSZ + " floats per buffer, less than the " + CBData.OpusFrameSZ
                        + " one Opus frame needs at " + openRate + " Hz; refusing to open",
                        TraceLevel.Error);
                    CBData.Encoder.Dispose();
                    CBData.Encoder = null;
                    return false;
                }
                // What the encoder ACTUALLY settled on, read back from libopus
                // rather than assumed (Track J, #460 / #462). Two figures that
                // have only ever been quoted from documentation:
                //   - the bitrate nobody sets, which is where the ~70 kbps in
                //     the register comes from and which nothing in this tree
                //     has ever confirmed on a real machine;
                //   - the lookahead, the codec's delay on top of the frame
                //     duration, quotable as 2.5 to 6.5 ms from the specification
                //     and knowable exactly from the encoder itself.
                // Read HERE, above the branch, because the output path disposes
                // this encoder — it exists only to size the buffer — and the
                // figures are the same either way.
                string codecFacts;
                try
                {
                    var enc = CBData.Encoder;
                    codecFacts = "libopus settled on " + enc.Bitrate + " bps, lookahead "
                        + enc.Lookahead + " samples ("
                        + (enc.Lookahead * 1000.0 / openRate).ToString("F1") + " ms)";
                }
                catch (Exception ex)
                {
                    codecFacts = "libopus would not report its bitrate or lookahead: " + ex.Message;
                }
                // We'll use bufSZ for input and output.
                if (inOut == Devices.DeviceTypes.input)
                {
                    CBData.opusPool = new bufPool(CBData.OpusFrameSZ, 200);
                }
                else
                {
                    CBData.Encoder.Dispose();
                    CBData.Encoder = null;
                    // The decoder stays STEREO regardless of the profile, and
                    // that is not an oversight (#460). Channel count is a
                    // property of an encode: an Opus packet is self-describing
                    // and a stereo decoder upmixes a mono packet transparently,
                    // so this number describes the shape of OUR playback path —
                    // the queue and the output callback are interleaved stereo —
                    // and not anything about the wire. Making it mono would
                    // halve every decoded buffer and desynchronise the queue.
                    CBData.Decoder = new OpusDecoder(oRate, POpusCodec.Enums.Channels.Stereo);
                }
                Tracing.TraceLine("Audio.Open:opus "
                    + ((inOut == Devices.DeviceTypes.input) ? "encode" : "decode")
                    + " at " + openRate + " Hz, " + opusProfile.Describe()
                    + "; " + codecFacts
                    + "; " + cbPerSec + " callback(s)/second = "
                    + AudioBuffering.BufferMilliseconds(bufSZ, openRate).ToString("F1")
                    + " ms of buffer, "
                    + AudioBuffering.PacketsPerSecond(opusProfile.FrameDuration).ToString("F0")
                    + " packets/second carrying "
                    + (AudioBuffering.HeaderBitsPerSecond(opusProfile.FrameDuration) / 1000).ToString("F1")
                    + " kbps of header before any audio", TraceLevel.Info);
            }
            else
            {
                // not opus, set bufSZ to call callback every .1 seconds.
                // openRate, not rate: with rate 0 (meaning "device default")
                // this computed a buffer size of zero.
                bufSZ = (openRate * 2) / (uint)cbPerSec;
                if (inOut == Devices.DeviceTypes.input)
                {
                    // input buffer cache
                    CBData.opusPool = new bufPool(bufSZ, 10);
                }
            }
            Tracing.TraceLine("Audio.Open buffer size set to:" + bufSZ, TraceLevel.Info);
            CBData.BufferSize = bufSZ;
            CBData.InputTimeoutMs = HandoverWaitMs(cbPerSec);

            // ── #473: the playback queue gets a policy, not just a meter ──
            //
            // Output streams only, and OPUS output streams only. The CW monitor
            // is the other output stream in a connected session, and it is fed
            // on demand rather than continuously: holding its first buffers back
            // to build a reserve would delay the sidetone, which is the one
            // thing that must not be delayed. It still gets the meters — it is
            // the stream whose 1,277 silent fills were being read as receive
            // audio starving — it just never primes.
            if (inOut == Devices.DeviceTypes.output)
            {
                int buffersPerCallback = 1;
                double bufferMs = 0;
                double reserveMs = 0;
                if (useOpus && CBData.OpusFrameSZ > 0)
                {
                    buffersPerCallback = (int)Math.Max(1, bufSZ / CBData.OpusFrameSZ);
                    bufferMs = AudioBuffering.BufferMilliseconds(CBData.OpusFrameSZ, openRate);
                    reserveMs = RxPlaybackQueue.ConfiguredReserveMilliseconds();
                }
                CBData.Playback = new RxPlaybackQueue(CBData.StreamName, buffersPerCallback,
                    bufferMs > 0 ? bufferMs : AudioBuffering.BufferMilliseconds(bufSZ, openRate),
                    openRate, reserveMs);
                Tracing.TraceLine("Audio.Open:" + CBData.StreamName + " playback queue primes to "
                    + CBData.Playback.PrimeTarget + " buffer(s) ("
                    + CBData.Playback.ReserveBuffers + " of reserve) and trims above "
                    + CBData.Playback.DrainCeiling, TraceLevel.Info);
            }

            AudioAnchor.work.Add(new AudioAnchor.workItem(AudioAnchor.workItems.open, CBData));

            // Await the open — BOUNDED (Engine Track, 2026-08-11). The old
            // code retried a 500 ms await in a while loop forever, so a failed
            // Pa_OpenStream (device unplugged mid-connect, exclusive-mode
            // grab) hung the calling thread — the remote-audio thread —
            // permanently. 5 s covers a slow driver; after that we report the
            // failure the return value always promised.
            if (!Tracing.await(() => { var cb = CBData; return cb != null && cb.Open; }, 5000))
            {
                Tracing.TraceLine("Audio.Open:open did not complete within 5s", TraceLevel.Error);
            }

            return (CBData?.Open == true) ? true : false;
        }

        /// <summary>
        /// Start a device.
        /// </summary>
        /// <returns>true on success</returns>
        internal bool Start()
        {
            // #1145: a start after a failed one used to post a null stream
            // block, which the AudioServer dereferenced on a thread with no
            // handler, ending the process. Refuse instead, and wait on the
            // block captured here, never on CBData, which a close can null.
            StreamCB cb = CBData;
            if (RefuseClosed(cb, "Start")) return false;
            Tracing.TraceLine("Audio.Start:qkey:" + qKey, TraceLevel.Info);
            AudioAnchor.workItem item = new AudioAnchor.workItem(AudioAnchor.workItems.start, cb);
            AudioAnchor.work.Add(item);
            return Tracing.await(() => { return cb.Started; }, 1000);
        }

        internal void Stop()
        {
            StreamCB cb = CBData;
            if (RefuseClosed(cb, "Stop")) return;
            Tracing.TraceLine("Audio.Stop:qkey:" + qKey, TraceLevel.Info);
            AudioAnchor.workItem item = new AudioAnchor.workItem(AudioAnchor.workItems.stop, cb);
            AudioAnchor.work.Add(item);
            Tracing.await(() => { return !cb.Started; }, 5000);
        }

        #region Self-clocked transmit (#208)
        // The tone's own clock. Built on first use and kept, so the encoder,
        // the source and the meter are the SAME objects the capture path uses
        // — the pipeline is shared, only the thing supplying frames differs.
        private TxSelfClockedSource _selfClockedTx;

        /// <summary>True while transmit frames are coming from the self-clock.</summary>
        internal bool SelfClockedTxRunning => _selfClockedTx != null && _selfClockedTx.Running;

        /// <summary>
        /// Start producing transmit frames from elapsed time rather than from
        /// the capture device.
        /// </summary>
        /// <remarks>
        /// The caller must have stopped the PortAudio capture stream first.
        /// Two producers sharing one Opus encoder would corrupt the bitstream
        /// into something the radio renders as noise rather than as an error —
        /// see the thread model on TxFramePipeline.
        /// </remarks>
        internal bool StartSelfClockedTx()
        {
            StreamCB cb = CBData;
            if (cb == null)
            {
                Tracing.TraceLine("Audio.StartSelfClockedTx: no stream", TraceLevel.Error);
                return false;
            }
            if (!cb.UseOpus || cb.Encoder == null || cb.OpusFrameSZ == 0)
            {
                Tracing.TraceLine("Audio.StartSelfClockedTx: this stream has no Opus encoder,"
                    + " so there is nothing to pace", TraceLevel.Error);
                return false;
            }

            // Interleaved stereo: OpusFrameSZ counts floats across both
            // channels, the clock counts samples per channel.
            //
            // Read from the encoder rather than divided out of OpusFrameSZ
            // (Track J, 2026-09-01). Identical today and it stays identical
            // under a mono profile, because the fold to mono happens at the
            // encode step and the pipeline this clock feeds is stereo either
            // way — whereas dividing by a literal 2 would have quietly become
            // a claim about the CODEC's channel count rather than the
            // pipeline's.
            int samplesPerFrame = cb.Encoder.FrameSizePerChannel;

            // Noel, 2026-08-24: "make sure that the sample rate doesn't
            // change." A kept clock that no longer matches the stream would
            // keep confidently producing a hundred frames a second of the
            // wrong thing — healthy-looking and wrong, the worst shape a fault
            // can take here. Rebuild rather than adapt; the clock has no rate
            // setter precisely so this is the only available answer.
            if (_selfClockedTx != null && !_selfClockedTx.Matches(cb.SampleRate, samplesPerFrame))
            {
                Tracing.TraceLine("Audio.StartSelfClockedTx: "
                    + _selfClockedTx.Pump.Clock.DescribeMismatch((int)cb.SampleRate, samplesPerFrame),
                    TraceLevel.Warning);
                _selfClockedTx.Stop();
                _selfClockedTx = null;
            }

            _selfClockedTx ??= new TxSelfClockedSource(cb.TxPipeline, cb.SampleRate, samplesPerFrame);
            return _selfClockedTx.Start();
        }

        /// <summary>Stop the self-clock. Hard and immediate; see TxSelfClockedSource.Stop.</summary>
        internal void StopSelfClockedTx()
        {
            _selfClockedTx?.Stop();
        }
        #endregion

        internal void Finished()
        {
            // Nothing may still be feeding the encoder when the stream closes
            // and the encoder is disposed underneath it.
            StopSelfClockedTx();
            // #1145: a stream already closed (a failed start closes it) has
            // nothing to close, and posting its null block would end the
            // process on the AudioServer thread.
            StreamCB cb = CBData;
            if (RefuseClosed(cb, "Finished")) return;
            Tracing.TraceLine("Audio.Finished", TraceLevel.Info);
            AudioAnchor.workItem item = new AudioAnchor.workItem(AudioAnchor.workItems.close, cb);
            AudioAnchor.work.Add(item);
            Tracing.TraceLine("Audio.Finished:waiting for close", TraceLevel.Info);
            // Engine Track (2026-08-11): this "timeout loop" could never time
            // out. It read:
            //     int smallWait = 200;
            //     int longWait = smallWait * 25;      // 5000 ITERATIONS, not 5 s
            //     while (longWait-- != 0)
            //         while (CBData != null) Thread.Sleep(smallWait);  // UNBOUNDED
            // The inner while blocked forever whenever the AudioServer never
            // processed the close (wedged driver, stuck earlier work item), so
            // the outer countdown was unreachable — and the caller is the
            // remote-audio thread, whose 6 s Join in FlexBase then failed,
            // abandoning a foreground thread that pinned the process: the
            // field-confirmed orphan jjflexible.exe shutdown hang. Now: one
            // flat, bounded wait. CBData goes null when the server removes
            // this stream from the queue table at the end of close.
            const int pollMs = 200;
            int remainingMs = 5000;
            while (CBData != null && remainingMs > 0)
            {
                Thread.Sleep(pollMs);
                remainingMs -= pollMs;
            }
            if (CBData != null)
            {
                Tracing.TraceLine("audio.Finished:didn't stop within 5s, abandoning wait", TraceLevel.Error);
            }
        }

        internal class bufPool
        {
            public Queue Q = Queue.Synchronized(new Queue());
            private uint bufferSZ;
            private int initialCount;
            private bool needMore
            {
                get { return (Q.Count < (initialCount / 2)); }
            }
            private Thread allocater;
            public bufPool(uint bufSZ, int startCt)
            {
                bufferSZ = bufSZ;
                initialCount = startCt;
                for(int i = 0; i < startCt; i++)
                {
                    float[] buf = new float[bufSZ];
                    Q.Enqueue(buf);
                }

                allocater = new Thread(allocProc);
                allocater.Name = "bufferAllocater";
                // Engine Track: background. This thread lives until Done(),
                // which only runs on the orderly close path — if close never
                // happens, a foreground allocater pins the process (part of
                // the orphan-shutdown chain).
                allocater.IsBackground = true;
                allocater.Start();
            }

            public float[] getBuf()
            {
                return (Q.Count == 0) ? null : (float[])Q.Dequeue();
            }

            private void allocProc()
            {
                try
                {
                    while (true)
                    {
                        if (needMore)
                        {
                            int ct = initialCount - Q.Count;
                            for (int i = 0; i < ct; i++)
                            {
                                float[] buf = new float[bufferSZ];
                                Q.Enqueue(buf);
                            }
                        }
                        else Thread.Sleep(100);
                    }
                }
                catch(ThreadInterruptedException) { }
            }

            public void Done()
            {
                allocater.Interrupt();
                // Engine Track: bounded. The old spin-until-dead loop ran on
                // the AudioServer thread and would wedge it forever if the
                // allocater failed to exit; a wedged server is the head of the
                // orphan-shutdown chain. One second is generous — the thread
                // only sleeps 100 ms at a time.
                if (!allocater.Join(1000))
                {
                    Tracing.TraceLine("bufPool.Done:allocater didn't stop within 1s", TraceLevel.Error);
                }
            }
        }

        // ── Threads Track (2026-08-12): status-flag instrumentation ──
        // The five PaStreamCallbackFlags bits, in bit order, with the
        // plain-language meaning of the two that report dropped audio.
        // paInputOverflow: the device produced audio faster than we consumed
        // it — input samples were DROPPED (heard as a click or gap in what
        // we encode and send). paOutputUnderflow: we failed to supply output
        // samples in time — the device played a gap (heard as a click).
        private static readonly PortAudio.PaStreamCallbackFlags[] statusFlagBits =
        {
            PortAudio.PaStreamCallbackFlags.paInputUnderflow,
            PortAudio.PaStreamCallbackFlags.paInputOverflow,
            PortAudio.PaStreamCallbackFlags.paOutputUnderflow,
            PortAudio.PaStreamCallbackFlags.paOutputOverflow,
            PortAudio.PaStreamCallbackFlags.paPrimingOutput,
        };

        private static string describeStatusFlag(PortAudio.PaStreamCallbackFlags flag)
        {
            switch (flag)
            {
                case PortAudio.PaStreamCallbackFlags.paInputOverflow:
                    return "input samples were dropped before we could read them";
                case PortAudio.PaStreamCallbackFlags.paOutputUnderflow:
                    return "output samples were not supplied in time, the device played a gap";
                case PortAudio.PaStreamCallbackFlags.paInputUnderflow:
                    return "the input stream ran dry";
                case PortAudio.PaStreamCallbackFlags.paOutputOverflow:
                    return "output data was discarded";
                default:
                    return "the output stream is priming";
            }
        }

        /// <summary>
        /// Record this buffer's PortAudio status flags. A flag's FIRST
        /// appearance on this stream is recorded (which flag, at which
        /// callback) and its line, with what it means, is written off the
        /// audio thread (<see cref="StreamLines"/>, Track RT); every occurrence
        /// is counted silently. Runs on the PortAudio callback thread, both
        /// input and output: counters and a record copy, no formatting, no
        /// trace, no allocation.
        /// </summary>
        private static void noteStatusFlags(StreamCB data,
            PortAudio.PaStreamCallbackFlags statusFlags, string streamName)
        {
            data.StatusCallbackCount++;
            if (statusFlags == 0) return;
            data.FlaggedCallbackCount++;
            for (int i = 0; i < statusFlagBits.Length; i++)
            {
                var bit = statusFlagBits[i];
                if ((statusFlags & bit) == 0) continue;
                data.StatusFlagCounts[i]++;
                if ((data.SeenStatusFlags & bit) == 0)
                {
                    data.SeenStatusFlags |= bit;
                    data.Lines.RecordFirstFlag(i, data.StatusCallbackCount);
                }
            }
        }

        /// <summary>The first-appearance line for <see cref="statusFlagBits"/>[<paramref name="index"/>], exactly as the callback used to write it.</summary>
        private static string describeFirstFlag(string streamName, int index, long callback)
        {
            var bit = statusFlagBits[index];
            return "audio " + streamName + " stream: PortAudio reports "
                + bit + " at callback " + callback + " — "
                + describeStatusFlag(bit)
                + ". Further occurrences are counted silently; totals logged when the stream closes.";
        }

        /// <summary>
        /// What a stream's callbacks have recorded for the trace, and the
        /// stream's closing summaries, written OFF the audio thread (Sprint 49
        /// Track RT, #1232).
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Why.</b> The callbacks used to write these lines themselves:
        /// a flag's first appearance, the test-only abort, and on the
        /// completing callback the status-flag summary, the latency summary and
        /// the playback queue's whole summary. Each <c>Tracing.TraceLine</c>
        /// reads clocks, takes the listeners' lock and flushes, so a slow
        /// listener held the audio thread: Codex drove <c>outputCallback</c>
        /// with one and saw it wait. Now the callback copies numbers into a
        /// ring and sets flags; this work writes them on the off-audio writer's
        /// period, and also drains the playback queue's own lines, so a muted
        /// stream's lines are written without waiting for a packet.
        /// </para>
        /// <para>
        /// <b>The summary is written exactly once per start.</b> The callback
        /// that completes the stream records that it did, as its last write.
        /// Whichever comes first writes the summary: this work's next drain,
        /// or the audio server's stop path (<see cref="EndRun"/>), which runs
        /// after the stream has stopped, under the same lock. The stop path
        /// also covers the endings with no completing callback, which wrote no
        /// summary at all before: the server's abort of a stream still active
        /// after 2.2 s, and a device that died under the stream. A restart
        /// cannot overtake it, because the server handles the stop before the
        /// next start.
        /// </para>
        /// <para>
        /// <b>Order, unchanged:</b> the recorded lines (first flags, the abort)
        /// first, then the status-flag summary, the latency summary and the
        /// queue's summary, whose own recorded lines precede its totals. A
        /// draining pass with no summary due writes the queue's lines alone.
        /// </para>
        /// </remarks>
        internal sealed class StreamLines : OffAudioWork
        {
            private enum Kind : byte { FirstFlag, TestAbort }

            private struct Line
            {
                public Kind Kind;
                public byte Flag;
                public long Callback;
            }

            /// <summary>Five flags' first appearances and an abort per start: sixteen is ample, and a loss is counted and said.</summary>
            internal const int Capacity = 16;

            private readonly StreamCB _cb;
            private readonly RecordRing<Line> _ring = new RecordRing<Line>(Capacity);
            private IOffAudioScheduler _scheduler = OffAudioDrainer.Shared;
            private int _attached;
            private int _run;            // 0 running or not started, 1 the callback completed, 2 this run's summary is written
            private int _endRequested;   // the server's stop path: write the summary now, completed or not
            private long _summaries;

            public StreamLines(StreamCB cb) { _cb = cb; }

            /// <summary>Where this stream's lines are drained: the shared writer, unless a test gives its own before <see cref="Attach"/>.</summary>
            public IOffAudioScheduler Scheduler
            {
                get { return _scheduler; }
                set
                {
                    if (Volatile.Read(ref _attached) != 0) throw new InvalidOperationException("the stream's lines are already attached");
                    _scheduler = value ?? OffAudioDrainer.Shared;
                }
            }

            /// <summary>Summaries written so far (tests: exactly one per start).</summary>
            public long Summaries { get { return Interlocked.Read(ref _summaries); } }

            /// <summary>Tests only: the ring's own array, to prove it is not a large object.</summary>
            internal object StorageForTest { get { return _ring.Storage; } }

            /// <summary>Tests only: sees every line this work writes, beside the trace, on the thread that writes it.</summary>
            internal Action<string> LineObserverForTest { get; set; }

            /// <summary>Write one of this stream's lines: the trace, and a test's observer.</summary>
            internal void Write(string line, TraceLevel level)
            {
                OffAudioLines.Write(line, level, LineObserverForTest);
            }

            // ── The callback's side: copies and flags only ──

            /// <summary>Callback: a status flag's first appearance on this stream.</summary>
            public void RecordFirstFlag(int index, long callback)
            {
                var l = new Line { Kind = Kind.FirstFlag, Flag = (byte)index, Callback = callback };
                _ring.TryRecord(in l);
                Signal();
            }

            /// <summary>Callback: the test-only abort switch fired.</summary>
            public void RecordTestAbort()
            {
                var l = new Line { Kind = Kind.TestAbort };
                _ring.TryRecord(in l);
                Signal();
            }

            /// <summary>Callback: this callback is the stream's last. Its LAST write before it returns.</summary>
            public void RecordCompleted()
            {
                Interlocked.CompareExchange(ref _run, 1, 0);
                Signal();
            }

            // ── The audio server's side ──

            /// <summary>The stream opened: its lines are drained from now on.</summary>
            public void Attach()
            {
                if (Interlocked.Exchange(ref _attached, 1) == 0) _scheduler.Register(this);
            }

            /// <summary>The stream is about to start: a new run, with a summary of its own to come.</summary>
            public void BeginRun()
            {
                Volatile.Write(ref _run, 0);
            }

            /// <summary>
            /// The stream has stopped (or been aborted): write what is left and
            /// this run's summary now, unless it is already written. On the
            /// server's thread, never the callback's.
            /// </summary>
            public void EndRun()
            {
                Volatile.Write(ref _endRequested, 1);
                Drain();
            }

            /// <summary>The stream is closing: write what is left, and stop being drained.</summary>
            public void Detach()
            {
                Drain();
                if (Interlocked.Exchange(ref _attached, 0) != 0) _scheduler.Unregister(this);
            }

            public override bool Pending
            {
                get
                {
                    if (base.Pending || _ring.Pending) return true;
                    if (Volatile.Read(ref _run) == 1 || Volatile.Read(ref _endRequested) != 0) return true;
                    var playback = _cb.Playback;
                    return playback != null && playback.LinesPending;
                }
            }

            protected override void DrainCore()
            {
                string name = _cb.StreamName;
                // Whether this pass ends the run is read FIRST (repair 1, N1). The
                // callback publishes its records before it marks completion, so once
                // completion is seen every record it made is in the ring, and this
                // pass writes ALL of them before the totals. Read after the ring, a
                // record and the completion could both land between the two reads,
                // and that record's line came after the totals.
                bool ending = Interlocked.Exchange(ref _endRequested, 0) != 0;
                int run = Volatile.Read(ref _run);
                bool summaryDue = run != 2 && (run == 1 || ending);
                _ring.TakePending();
                long lost = _ring.TakeLost();
                if (lost > 0)
                {
                    Write(OffAudioLines.Lost("audio " + name + " stream: ", lost, "callback"), TraceLevel.Error);
                }
                // Ending: everything there is. Otherwise what was there when this pass
                // began; anything later is the next pass's.
                for (int n = summaryDue ? int.MaxValue : _ring.Count; n > 0 && _ring.TryTake(out Line l); n--)
                {
                    if (l.Kind == Kind.FirstFlag)
                        Write(describeFirstFlag(name, l.Flag, l.Callback), TraceLevel.Error);
                    else
                        Write("audio " + name + " stream: " + TestStreamAbort.Variable
                            + " aborts it now", TraceLevel.Error);
                }
                if (run != 2 && (run == 1 || ending))
                {
                    WriteSummary(name);
                    Volatile.Write(ref _run, 2);
                    Interlocked.Increment(ref _summaries);
                }
                else
                {
                    _cb.Playback?.DrainLines();
                }
            }

            /// <summary>The closing summaries, in the order the completing callback used to write them.</summary>
            private void WriteSummary(string name)
            {
                // Threads Track: the glitch totals for the stream's whole life.
                traceStatusFlagSummary(_cb, name);
                traceLatencySummary(_cb, name);
                long dropped = _cb.Q?.Dropped ?? 0;
                if (dropped > _droppedSaid)
                {
                    Write("audio " + name + " stream: " + (dropped - _droppedSaid) + " buffer(s) were dropped "
                        + "because the playback queue was full (" + _cb.Q.Capacity + " buffers waiting)", TraceLevel.Error);
                    _droppedSaid = dropped;
                }
                // Track B (#29): the queue-side companion summaries. Zero
                // starvation is evidence too — with statusFlags also clean it
                // acquits the whole playback side and points the click hunt
                // upstream (see the receive-continuity meter in FlexBase).
                // Its recorded lines first, then its totals, and nothing after.
                _cb.Playback?.TraceSummary();
            }

            private long _droppedSaid;
        }

        /// <summary>
        /// One-line status-flag summary, logged when a stream's callback
        /// completes. Zero-flag streams say so — a clean run is evidence too.
        /// </summary>
        private static void traceStatusFlagSummary(StreamCB data, string streamName)
        {
            if (data.FlaggedCallbackCount == 0)
            {
                data.Lines.Write("audio " + streamName + " stream summary: "
                    + data.StatusCallbackCount + " callbacks, no PortAudio status flags (no glitches reported)",
                    TraceLevel.Info);
                return;
            }
            var sb = new StringBuilder();
            sb.Append("audio ").Append(streamName).Append(" stream summary: ")
              .Append(data.StatusCallbackCount).Append(" callbacks, ")
              .Append(data.FlaggedCallbackCount).Append(" carried PortAudio status flags:");
            for (int i = 0; i < statusFlagBits.Length; i++)
            {
                if (data.StatusFlagCounts[i] == 0) continue;
                sb.Append(' ').Append(statusFlagBits[i]).Append('=').Append(data.StatusFlagCounts[i]);
            }
            data.Lines.Write(sb.ToString(), TraceLevel.Error);
        }

        /// <summary>
        /// Record the device-path latency PortAudio reports for THIS callback
        /// (#462). Two comparisons and a counter; nothing is logged here.
        /// </summary>
        /// <remarks>
        /// <para>
        /// On output, <c>outputBufferDacTime - currentTime</c> is how far ahead
        /// of the converter we are writing. On input,
        /// <c>currentTime - inputBufferAdcTime</c> is how long ago the oldest
        /// sample in this buffer was captured. Together with our own buffer
        /// size — which is arithmetic, and exact — they are the whole of the
        /// PC-side latency budget.
        /// </para>
        /// <para>
        /// <b>Not every host API fills this in.</b> A zero, a negative or a
        /// non-finite value means "not supplied", and is skipped rather than
        /// averaged in: an instrument that quietly reports zero latency because
        /// the driver declined to answer is worse than no instrument. The
        /// summary says how many callbacks actually carried a figure.
        /// </para>
        /// </remarks>
        private static void noteDeviceLatency(StreamCB data,
            ref PortAudio.PaStreamCallbackTimeInfo timeInfo, bool isInput)
        {
            double seconds = isInput
                ? timeInfo.currentTime - timeInfo.inputBufferAdcTime
                : timeInfo.outputBufferDacTime - timeInfo.currentTime;
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds <= 0) return;
            if (seconds < data.DeviceLatencyMin) data.DeviceLatencyMin = seconds;
            if (seconds > data.DeviceLatencyMax) data.DeviceLatencyMax = seconds;
            data.DeviceLatencySamples++;
        }

        /// <summary>
        /// The latency companion to <see cref="traceStatusFlagSummary"/>,
        /// logged when a stream's callback completes.
        /// </summary>
        /// <remarks>
        /// Reports the measured device path, our own buffer, and their sum —
        /// which is this computer's entire contribution to the delay an
        /// operator hears. What it deliberately does NOT claim is an end-to-end
        /// figure: the network and the radio are the other half, and neither is
        /// visible from here. See the track report for the bench measurement
        /// that closes the loop.
        /// </remarks>
        private static void traceLatencySummary(StreamCB data, string streamName)
        {
            double ourBufferMs = AudioBuffering.BufferMilliseconds(data.BufferSize, data.SampleRate);
            if (data.DeviceLatencySamples == 0)
            {
                data.Lines.Write("audio " + streamName + " latency summary: this host API"
                    + " supplied no callback timing, so only our own buffer is known — "
                    + ourBufferMs.ToString("F1") + " ms, plus a device path PortAudio claimed"
                    + " would be " + (data.ReportedDeviceLatency * 1000).ToString("F1") + " ms",
                    TraceLevel.Info);
                return;
            }
            double minMs = data.DeviceLatencyMin * 1000;
            double maxMs = data.DeviceLatencyMax * 1000;
            data.Lines.Write("audio " + streamName + " latency summary: device path measured "
                + minMs.ToString("F1") + " to " + maxMs.ToString("F1") + " ms over "
                + data.DeviceLatencySamples + " callbacks (PortAudio claimed "
                + (data.ReportedDeviceLatency * 1000).ToString("F1") + " ms at open); our buffer "
                + ourBufferMs.ToString("F1") + " ms; this computer contributes "
                + (minMs + ourBufferMs).ToString("F1") + " to "
                + (maxMs + ourBufferMs).ToString("F1")
                + " ms, network and radio excluded", TraceLevel.Info);
        }

        /// <summary>
        /// PortAudio's finished callback, on PortAudio's own thread (#1145).
        /// Sets the died flag and signals; it calls nothing in PortAudio, and
        /// nothing may escape it: an exception thrown into native code here is
        /// fatal. <paramref name="userData"/> is the stream table key, as for
        /// the stream callbacks; a stream already removed is ignored.
        /// </summary>
        private static void streamFinished(IntPtr userData)
        {
            try
            {
                StreamCB data = queues.getQ((int)userData);
                if (data == null) return;
                if (!StreamEnd.IsDeath(finishedFired: true, active: data.Active)) return;
                // Retire a dying standby through the same decision as a key
                // withdrawal. Death of the running stream must still allow a force.
                var handover = System.Threading.Volatile.Read(ref data.Handover);
                if (handover != null && !ReferenceEquals(System.Threading.Volatile.Read(ref handover.Active), data))
                    WithdrawStandby(data);
                data.Died = true;
                data.DiedHook?.Invoke();
            }
            catch
            {
                // Nothing may escape into PortAudio. The loop still polls Died.
            }
        }

        /// <summary>
        /// PortAudio's WASAPI state handler, WASAPI streams only (#1145):
        /// records which state and HRESULT ended the stream, for the trace.
        /// Records only; nothing may escape.
        /// </summary>
        private static void wasapiStateChanged(IntPtr stream, uint stateFlags, uint errorId, IntPtr userData)
        {
            try
            {
                StreamCB data = queues.getQ((int)userData);
                if (data == null) return;
                data.WasapiStateFlags = stateFlags;
                if (errorId != 0) data.WasapiErrorId = errorId;
                data.WasapiStateReports++;
            }
            catch
            {
            }
        }

        /// <summary>
        /// A capture callback's way into the transmit chain (the H2 split,
        /// repairs 1 and 2). With a hand-over (its stream takes part in a swap):
        /// only the hand-over's Active stream. With a gate (every stream the
        /// transmit open path opens, for its whole life): only while it holds
        /// the gate. A stream standing by, or retired after handing over, or
        /// meeting another producer inside the chain, gets false and feeds
        /// nothing. Both null: true, nothing to share. No allocation.
        /// </summary>
        internal static bool EnterTxChain(TxCaptureHandover handover, TxChainGate gate, StreamCB data)
        {
            if (handover != null && !ReferenceEquals(System.Threading.Volatile.Read(ref handover.Active), data)) return false;
            if (gate != null && !gate.TryEnter()) return false;
            if (handover == null || ReferenceEquals(System.Threading.Volatile.Read(ref handover.Active), data)) return true;
            gate?.Leave();
            return false;
        }

        /// <summary>
        /// The way out, for a callback <see cref="EnterTxChain"/> let in. When
        /// <paramref name="mayHandOver"/> (the buffer ended normally) and a
        /// replacement is asking, the hand-over is decided HERE, at the end of
        /// this buffer and still holding the gate, by one compare-and-swap that
        /// a key-down's withdrawal races fairly: if the radio is keyed now (this
        /// stream's own key source: our Mox or the interlock), it is withdrawn
        /// and this stream carries on; otherwise the replacement is made Active,
        /// so its next buffer is the first it feeds. Then the gate is given back.
        /// </summary>
        internal static void LeaveTxChain(TxCaptureHandover handover, TxChainGate gate, StreamCB data, bool mayHandOver)
        {
            if (handover != null && mayHandOver
                && System.Threading.Volatile.Read(ref handover.State) == TxCaptureHandover.Requested)
            {
                bool keyed = false;
                var keySource = data?.TxPipeline.KeySource;
                if (keySource != null)
                {
                    try { keyed = keySource(); }
                    catch { keyed = true; }
                }
                var next = System.Threading.Volatile.Read(ref handover.Next);
                if (keyed || next == null || next.InputStopped)
                {
                    System.Threading.Interlocked.CompareExchange(ref handover.State, TxCaptureHandover.Withdrawn, TxCaptureHandover.Requested);
                }
                else if (System.Threading.Interlocked.CompareExchange(ref handover.State, TxCaptureHandover.TookOver, TxCaptureHandover.Requested)
                         == TxCaptureHandover.Requested)
                {
                    System.Threading.Volatile.Write(ref handover.Next, null);
                    System.Threading.Volatile.Write(ref handover.Active, next);
                }
            }
            gate?.Leave();
        }

        internal static PortAudio.PaStreamCallbackResult inputCallback(IntPtr inbuf,
                IntPtr outbuf,
                uint frameCount,
                ref PortAudio.PaStreamCallbackTimeInfo timeInfo,
                PortAudio.PaStreamCallbackFlags statusFlags,
                IntPtr userData)
        {
            StreamCB data = queues.getQ((int)userData);
            // Stream already removed from the table (close raced a late
            // callback): tell PortAudio to stop calling us.
            if (data == null) return PortAudio.PaStreamCallbackResult.paAbort;

            // Count standby deliveries too, before the producer gate can return.
            System.Threading.Volatile.Write(ref data.LastInputTick, Environment.TickCount64);
            noteStatusFlags(data, statusFlags, data.StreamName);
            noteDeviceLatency(data, ref timeInfo, true);

            PortAudio.PaStreamCallbackResult rv = PortAudio.PaStreamCallbackResult.paContinue;
            // The H2 split, repairs 1 and 2: a stream taking part in a capture
            // swap feeds the transmit chain only while it is the hand-over's
            // Active one, and EVERY stream on a shared chain only while it holds
            // the chain's gate, for the whole buffer. The gate was put on this
            // stream's pipeline when it was opened, before its first callback,
            // so no buffer of its life is outside it (repair 2: a guard made
            // per swap missed a callback already inside). Standing by, retired,
            // or meeting another producer inside, its buffer feeds nothing.
            // Counted above, so a standing-by stream can be seen producing.
            TxCaptureHandover handover = System.Threading.Volatile.Read(ref data.Handover);
            TxChainGate gate = data.TxPipeline.Gate;
            bool chainHeld = false;
            if (handover != null || gate != null)
            {
                chainHeld = EnterTxChain(handover, gate, data);
                if (!chainHeld)
                {
                    if (data.Active) return rv;
                    rv = PortAudio.PaStreamCallbackResult.paComplete;
                    goto inCallbackDone;
                }
            }
            // JJFLEX_TEST_STREAM_ABORT (#1145, test only): the encoder-failure
            // abort, on demand. Off, this costs one read of a static field.
            // The Audio Processing window's microphone re-open round reuses
            // this hook rather than adding a second.
            if (TestStreamAbort.Armed && TestStreamAbort.Due(ref data.TestAbortDueTick))
            {
                // Recorded, and written off the audio thread (Track RT).
                data.Lines.RecordTestAbort();
                rv = PortAudio.PaStreamCallbackResult.paAbort;
                goto inCallbackDone;
            }
            if (!data.Active)
            {
                Tracing.TraceLine("audio.inputCallback done", TraceLevel.Info);
                rv = PortAudio.PaStreamCallbackResult.paComplete;
                goto inCallbackDone;
            }

            // A mono device delivers half the samples for the same number of
            // frames, so this walks half the buffer and duplicates each sample
            // onto both channels below. Same expansion MicProbe has always done
            // to feed its loudness meter — copied, not reinvented, so a mono
            // microphone measures and transmits through the identical shape.
            bool mono = (data.Channels == 1);
            float* inPtr = (float*)inbuf;
            float* endPtr = inPtr + (mono ? data.BufferSize / 2 : data.BufferSize);
            if (data.UseOpus)
            {
                try
                {
                    do
                    {
                        float[] buf = data.opusPool.getBuf();
                        if (buf == null)
                        {
                            Tracing.TraceLine("InputCallback:no buffer", TraceLevel.Error);
                            goto inCallbackDone;
                        }
                        if (mono)
                        {
                            // OpusFrameSZ is FrameSizePerChannel * 2, always
                            // even, so this fills the frame exactly.
                            for (int i = 0; i < data.OpusFrameSZ; i += 2)
                            {
                                float s = *(inPtr++);
                                buf[i] = s;
                                buf[i + 1] = s;
                            }
                        }
                        else
                        {
                            for (int i = 0; i < data.OpusFrameSZ; i++)
                            {
                                buf[i] = *(inPtr++);
                            }
                        }
                        // Inject, condition, meter, encode, send — all five in
                        // TxFramePipeline, which is also what the self-clocked
                        // transmit source calls.
                        //
                        // This used to be written out here, and it was the only
                        // definition of a transmit frame's journey. Once a
                        // second producer existed (2026-08-24, the tone that
                        // paces itself instead of borrowing the microphone's
                        // clock), one definition in one place stopped being a
                        // tidiness question: two copies would drift, and they
                        // would drift SILENTLY, because a tone that skipped the
                        // meter or the conditioner still sounds like a tone.
                        //
                        // Emit returns false when the frame was abandoned at
                        // teardown or the encode failed. Both mean stop, which
                        // is exactly what the old `if (!data.Active) break;`
                        // between encode and send did — it moved into the
                        // pipeline as StillRunning so both producers honour it.
                        if (!data.TxPipeline.Emit(buf, (int)data.OpusFrameSZ, data.SampleRate, data.IsActive))
                        {
                            // False has two causes and they need different
                            // answers. Teardown: Active is already false and
                            // the loop condition below turns it into
                            // paComplete, the ordinary path. Encode failure
                            // while still active: the stream cannot recover —
                            // this used to throw out of Encode into the catch
                            // below and abort, and it must still abort, or a
                            // broken encoder becomes silence with no complaint.
                            if (data.Active) rv = PortAudio.PaStreamCallbackResult.paAbort;
                            break;
                        }
                        data.diagBufCount++;
                        data.diagByteCount += buf.Length;
                    } while (data.Active && (inPtr != endPtr));
                    if (!data.Active) rv = PortAudio.PaStreamCallbackResult.paComplete;
                }
                catch (Exception ex)
                {
                    Tracing.TraceLine("inCallback exception:" + ex.Message, TraceLevel.Error);
                    rv = PortAudio.PaStreamCallbackResult.paAbort;
                }
            }
            else
            {
                data.diagBufCount++;
                try
                {
                    float[] buf = data.opusPool.getBuf();
                    if (buf == null)
                    {
                        Tracing.TraceLine("InputCallback:no buffer", TraceLevel.Error);
                        goto inCallbackDone;
                    }
                    int offset = 0;
                    if (mono)
                    {
                        // Same duplication as the Opus path above: what the
                        // handler receives is always stereo, whatever the
                        // device supplied.
                        while (inPtr != endPtr)
                        {
                            float s = *(inPtr++);
                            buf[offset++] = s;
                            buf[offset++] = s;
                        }
                    }
                    else
                    {
                        while (inPtr != endPtr)
                        {
                            buf[offset++] = *(inPtr++);
                        }
                    }
                    // Engine Track: meter uncompressed input too, same
                    // pre-handler tap as the Opus path.
                    data.InputMeter?.Process(buf, (int)data.BufferSize, data.SampleRate);
                    if (data.Active) data.WavInputHandler(buf);
                    data.diagByteCount += (int)data.BufferSize;
                }
                catch (Exception ex)
                {
                    Tracing.TraceLine("inCallback exception:" + ex.Message, TraceLevel.Error);
                    rv = PortAudio.PaStreamCallbackResult.paAbort;
                }
            }

            inCallbackDone:
            if (chainHeld) LeaveTxChain(handover, gate, data, rv == PortAudio.PaStreamCallbackResult.paContinue);
            if (rv != PortAudio.PaStreamCallbackResult.paContinue)
            {
                if (data.UseOpus) data.OpusInputHandler(new byte[0]);
                else data.WavInputHandler(new float[0]);
                Tracing.TraceLine("InputCallback:" + data.diagBufCount + ' ' + data.diagByteCount, TraceLevel.Verbose);
                // Threads Track: the stream is completing. Its glitch and
                // latency totals are written off the audio thread now (Track
                // RT): recorded here as this callback's last write.
                data.Lines.RecordCompleted();
            }
            return rv;
        }

        internal static PortAudio.PaStreamCallbackResult outputCallback(IntPtr inbuf,
            IntPtr outbuf,
            uint frameCount,
            ref PortAudio.PaStreamCallbackTimeInfo timeInfo,
            PortAudio.PaStreamCallbackFlags statusFlags,
            IntPtr userData)
        {
            StreamCB data = queues.getQ((int)userData);
            // Stream already removed from the table (close raced a late
            // callback): tell PortAudio to stop calling us.
            if (data == null) return PortAudio.PaStreamCallbackResult.paAbort;

            // Threads Track: read the glitch report before anything else —
            // a final callback can carry flags too.
            noteStatusFlags(data, statusFlags, data.StreamName);
            noteDeviceLatency(data, ref timeInfo, false);

            PortAudio.PaStreamCallbackResult rv = PortAudio.PaStreamCallbackResult.paContinue;
            // JJFLEX_TEST_STREAM_ABORT (#1145, test only). Off, one static read.
            if (TestStreamAbort.Armed && TestStreamAbort.Due(ref data.TestAbortDueTick))
            {
                // Recorded, and written off the audio thread (Track RT).
                data.Lines.RecordTestAbort();
                float* silent = (float*)outbuf;
                float* silentEnd = silent + ((data.Channels == 1) ? data.BufferSize / 2 : data.BufferSize);
                while (silent != silentEnd) *(silent++) = 0f;
                rv = PortAudio.PaStreamCallbackResult.paAbort;
                goto outCallbackDone;
            }
            if (!data.Active)
            {
                rv = PortAudio.PaStreamCallbackResult.paComplete;
                goto outCallbackDone;
            }
            data.SilentPeriod = false;

            // A mono playback device takes half the samples for the same number
            // of frames, so the queued stereo pair is mixed down to one. The
            // same argument as mono capture applies: refusing to play through
            // somebody's only speaker because it has one channel is not a
            // policy, it is a missing few lines.
            bool monoOut = (data.Channels == 1);
            float* outptr = (float*)outbuf;
            float* endptr = outptr + (monoOut ? data.BufferSize / 2 : data.BufferSize);

            // ── #473, and #873 phase 2 / #1154 (Sprint 49 Track P2): the queue renders ──
            //
            // The decision and the copy moved into the playback queue
            // (RxPlaybackQueue.RenderCallback), so a test can drive the real render
            // path with no device. On today's path (no reserve: the CW monitor and
            // JJFLEX_RX_PRIME_MS=0; or JJFLEX_RX_CATCHUP=off) it is exactly the
            // code that stood here: read the standing depth before a buffer is
            // dequeued (#462), hold while the reserve builds, trim a backlog past
            // the ceiling, play what is queued and measure any shortfall. With
            // catch-up on, the callback no longer only copies: it renders through
            // the lag shifter, which can play a backlog slightly FASTER than
            // nominal, so a backlog is caught up instead of discarded and a low
            // queue is stretched over. Nothing here allocates or waits.
            RxPlaybackQueue queue = data.Playback;
            var output = new Span<float>(outptr, (int)(endptr - outptr));
            if (queue != null) queue.RenderCallback(data.Q, ref data.Buffer, ref data.Offset, output, monoOut, Devices.StreamChannels, data.IsActive);
            else RxPlaybackQueue.RenderToday(null, data.Q, ref data.Buffer, ref data.Offset, output, monoOut, Devices.StreamChannels, data.IsActive);

            outCallbackDone:
            if (rv == PortAudio.PaStreamCallbackResult.paContinue) rv = (data.Active) ? PortAudio.PaStreamCallbackResult.paContinue : PortAudio.PaStreamCallbackResult.paComplete;
            // AudioSent: dead wiring today. Nothing in the app sets it (the CW
            // monitor is built with no callback, and its only writer is compiled
            // out), so this costs two reads; left as it was (Track RT).
            if ((rv == PortAudio.PaStreamCallbackResult.paContinue) &
                (data.Q.Count == 0) & (data.Playback == null || data.Playback.RingEmpty))
            {
                // Only call once per silent period.
                if (!data.SilentPeriod & (data.AudioSent != null))
                {
                    data.SilentPeriod = true;
                    data.AudioSent();
                }
            }
            else data.SilentPeriod = false;
            // Threads Track and Track B (#29): a completing stream's glitch,
            // latency and queue summaries for its whole life. Since Track RT
            // (#1232) they are written off the audio thread
            // (StreamLines): this callback only records that it completed, as
            // its LAST write, so everything it changed is in place for the
            // writer that reads it.
            if (rv != PortAudio.PaStreamCallbackResult.paContinue) data.Lines.RecordCompleted();
            return rv;
        }
    }
}
