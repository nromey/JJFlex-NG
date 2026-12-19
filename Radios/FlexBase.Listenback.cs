using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using Radios.Listenback;

namespace Radios;

public partial class FlexBase
{
    private readonly SemaphoreSlim _iqLease = new(1, 1);
    // A successful reply-only restore can leave FlexLib's status cache at the
    // arrangement value. Keep the reply-proven value for this connection only.
    private RadioRecoverySnapshot _lastReplyRestoredTake;
    private Radio _lastReplyRestoredRadio;
    private CommandConnection _lastReplyRestoredConnection;
    private Dictionary<string, object> _lastReplyRestoredIdentities;
    private Dictionary<string, object> _pendingListenbackIdentities;
    private string _pendingListenbackDirectory;
    private CommandConnection _pendingListenbackConnection;

    private string ListenbackPrior(string name, string cached, object identity = null)
    {
        var snapshot = _lastReplyRestoredTake;
        if (snapshot == null || !ReferenceEquals(theRadio, _lastReplyRestoredRadio) ||
            !ReferenceEquals(theRadio?.CurrentCommandConnection, _lastReplyRestoredConnection)) return cached;
        var saved = snapshot.Settings.FirstOrDefault(s => s.Name == name);
        if (saved?.RequestedValue != cached) return cached;
        if (identity != null && (!_lastReplyRestoredIdentities.TryGetValue(name, out var original) ||
            !ReferenceEquals(identity, original))) return cached;
        return saved.Value;
    }

    private bool ListenbackPriorMute(Slice slice) =>
        ListenbackPrior("slice-mute-" + slice.Index.ToString(CultureInfo.InvariantCulture),
            slice.Mute ? "1" : "0", slice) == "1";

    /// <summary>
    /// The radio's own report of a slice's mute, from a fresh "sub slice all",
    /// or null when it does not answer. FlexLib parses the same report, so this
    /// also brings Slice.Mute up to date.
    /// </summary>
    private async Task<bool?> ReadSliceMuteAsync(Radio radio, CommandConnection connection, Slice slice)
    {
        string prefix = "slice " + slice.Index.ToString(CultureInfo.InvariantCulture) + " ";
        static string Body(string line) { int bar = line.IndexOf('|'); return bar < 0 ? line : line[(bar + 1)..]; }
        try
        {
            string raw = await ReadStatusAsync(radio, connection, "sub slice all", line =>
                Body(line).StartsWith(prefix, StringComparison.Ordinal) &&
                RadioStatusTap.Values(Body(line)).ContainsKey("audio_mute")).ConfigureAwait(false);
            return RadioStatusTap.Values(Body(raw))["audio_mute"] == "1";
        }
        catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException)
        {
            JJTrace.Tracing.TraceLine($"Slice {slice.Index} mute readback: {ex.Message}", System.Diagnostics.TraceLevel.Warning);
            return null;
        }
    }

    /// <summary>
    /// A slice's mute before an arrangement changes it. Bench 2026-10-25: after
    /// one Loopback Check, FlexLib still said slice A was muted although the
    /// radio had acknowledged unmuting it, so the next check left A audible and
    /// muted it on stop. The radio's report wins; the cache is the fallback.
    /// </summary>
    private async Task<bool> PriorSliceMuteAsync(Radio radio, CommandConnection connection, Slice slice)
    {
        bool cached = ListenbackPriorMute(slice);
        bool? read = await ReadSliceMuteAsync(radio, connection, slice).ConfigureAwait(false);
        if (read == null)
            JJTrace.Tracing.TraceLine($"Loopback prior mute: slice {slice.Index} unread; using the cached {cached}", System.Diagnostics.TraceLevel.Warning);
        else if (read.Value != cached)
            JJTrace.Tracing.TraceLine($"Loopback prior mute: slice {slice.Index} cache said {cached}, radio says {read.Value}", System.Diagnostics.TraceLevel.Info);
        return read ?? cached;
    }

    /// <summary>
    /// Make <paramref name="back"/> (or, if it has gone, the transmit slice) the
    /// active slice again so the listening slice can be removed. Silent: the
    /// operator did not ask to change slices, so the CW slice identity must not
    /// play (Noel, 2026-10-25).
    /// </summary>
    /// <remarks>A check restore (the Loopback ending): its send is refused while
    /// the radio transmits, and Retry says so (Codex round 2, R2-B1).</remarks>
    private async Task<RestoreOutcome> ReturnFromListeningSliceAsync(Radio radio, CommandConnection connection,
        Slice listening, Slice back)
    {
        Slice target;
        lock (mySlices)
            target = back != null && mySlices.Contains(back) && !ReferenceEquals(back, listening)
                ? back : mySlices.FirstOrDefault(s => !ReferenceEquals(s, listening) && ReferenceEquals(s, SliceForTransmitSetting()));
        if (target == null) return RestoreOutcome.Failed;
        SilenceNextActivation(target);
        try
        {
            var sent = await LoopbackSliceSendAsync(radio, connection, target,
                $"slice set {target.Index} active=1", "return from the listening slice", asRestore: true).ConfigureAwait(false);
            if (sent != RestoreOutcome.Done) return sent;
        }
        catch (InvalidOperationException ex)
        {
            JJTrace.Tracing.TraceLine("Loopback return from the listening slice: " + ex.Message, System.Diagnostics.TraceLevel.Error);
            return RestoreOutcome.Failed;
        }
        var deadline = DateTime.UtcNow + ListenbackConfirmationWait;
        while (ReferenceEquals(VFOToSlice(RXVFO), listening) && DateTime.UtcNow < deadline)
            await Task.Delay(25).ConfigureAwait(false);
        bool moved = !ReferenceEquals(VFOToSlice(RXVFO), listening);
        JJTrace.Tracing.TraceLine($"Loopback return from the listening slice: slice {target.Index} {(moved ? "active" : "not confirmed active")}",
            moved ? System.Diagnostics.TraceLevel.Info : System.Diagnostics.TraceLevel.Error);
        return moved ? RestoreOutcome.Done : RestoreOutcome.Failed;
    }

    private RadioRecoveryStore IqRecovery =>new(Path.Combine(RadioConfig.AppDataRoot, "listenback-recovery"));
    /// <summary>The off-air take being arranged and its store, while its setup runs:
    /// the record its power setup keeps true (repair round 2, item 1).</summary>
    private (RadioRecoverySnapshot Snapshot, RadioRecoveryStore Store)? _offAirPowerRecord;

    /// <summary>
    /// The off-air take's power setup, formed on the queue where it is sent: 1
    /// unit, or the power ceiling that applies then when it is lower (repair round
    /// 2, item 1). The recovery record names the value requested; when that is not
    /// the value about to be sent (the ceiling changed after the record was made),
    /// the record is rewritten first, so no mutating command precedes its durable
    /// write and a crash recovery never compares the radio with a value it was not
    /// asked for. <paramref name="requested"/> is the setting the take's power
    /// claim asks for (#1444, repair round five; 1 unless the radio's scale says
    /// otherwise), formed here so the claim marks the very value sent.
    /// </summary>
    private string OffAirSetupPowerAtSend(int requested = 1)
    {
        string value = ClampToPowerCeiling(requested, "off-air take setup XmitPower at its send", rf: true).ToString(CultureInfo.InvariantCulture);
        if (_offAirPowerRecord is { } record)
        {
            var (snapshot, store) = record;
            int at = snapshot.Settings.FindIndex(s => s.Name == "rf-power");
            if (at >= 0 && snapshot.Settings[at].RequestedValue != value)
            {
                JJTrace.Tracing.TraceLine("Off-air take: the power setup is " + value + ", not the " + snapshot.Settings[at].RequestedValue
                    + " recorded; the recovery record is rewritten before it is sent", System.Diagnostics.TraceLevel.Info);
                snapshot.Settings[at] = snapshot.Settings[at] with { RequestedValue = value };
                store.Save(snapshot);
            }
        }
        return value;
    }

    public RadioRecoverySnapshot PendingListenbackRecovery => theRadio == null ? null : IqRecovery.Find(theRadio.Serial);
    public Func<RadioRecoverySnapshot> CaptureListenbackRecoveryReader()
    {
        string serial = theRadio?.Serial;
        var store = IqRecovery;
        // A close can be delivered after the radio reference has been cleared.
        // Pin the store/serial, then read the file when the notice is delivered.
        return () => serial == null ? null : store.Find(serial);
    }
    public string[] ListenbackReceiveAntennas => SliceForTransmitSetting()?.Panadapter?.RXAntennaList ?? Array.Empty<string>();
    // Keep this exact selection shared by the off-air take and Loopback Check.
    internal static string OtherTransverterReceiveInput(IEnumerable<string> receiveAntennas, string transmitAntenna) =>
        receiveAntennas?.FirstOrDefault(a => a.StartsWith("XVT", StringComparison.OrdinalIgnoreCase) && a != transmitAntenna);
    public string OffAirListenbackRefusalReason => theRadio == null ? "no-radio" :
        RemoteRig ? "smartlink-iq-unavailable" :
        !theRadio.DiversityIsAllowed ? "one-scu-not-confirmed" :
        !TXAntennaList.Any(a => a.StartsWith("XVT", StringComparison.OrdinalIgnoreCase)) ? "no-transverter-port" : "";
    public bool OffAirListenbackSupported => OffAirListenbackRefusalReason.Length == 0;

    private Guid _listenbackPreflightConnection;
    private string _listenbackPreflightResult = "not run";
    public bool HasCleanListenbackPreflight => theRadio?.CurrentCommandConnection?.Id == _listenbackPreflightConnection;

    public async Task<bool> RunListenbackPreflightAsync(CancellationToken cancellation)
    {
        if (RemoteRig) throw new InvalidOperationException("smartlink-iq-unavailable");
        var connection = theRadio?.CurrentCommandConnection;
        _listenbackPreflightConnection = Guid.Empty;
        var run = await StartListenbackAsync(new ListenbackOptions(), cancellation).ConfigureAwait(false);
        bool clean = false;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), cancellation).ConfigureAwait(false);
            var health = run.Capture.Writer.Health();
            clean = !run.HasRadioKeying && !Transmit && health.Seconds >= 9 && health.Age < 1 &&
                health.Gaps == (run.Capture.Writer.StartupSignatureDetected ? 1 : 0) &&
                health.Fill == (run.Capture.Writer.StartupSignatureDetected ? 4 : 0) &&
                run.Capture.DroppedPackets == 0 && Math.Abs(health.Ratio - 1) <= .01 && !run.Capture.Ended.IsCompleted;
            _listenbackPreflightResult = FormattableString.Invariant($"clean={clean}; seconds={health.Seconds:F3}; ratio={health.Ratio:F6}; gaps={health.Gaps}; fill={health.Fill}; maximum-jitter-seconds={health.Jitter:F6}");
            run.Capture.Writer.Header.Write("preflight", _listenbackPreflightResult);
        }
        finally { await run.StopAsync(cancellation.IsCancellationRequested ? "cancelled" : "operator-stop").ConfigureAwait(false); }
        clean &= run.Restored;
        if (clean && ReferenceEquals(connection, theRadio?.CurrentCommandConnection)) _listenbackPreflightConnection = connection.Id;
        return clean;
    }

    internal TimeSpan ListenbackQueueWait { get; set; } = TimeSpan.FromSeconds(10);
    private async Task IqQueue(Action action)
    {
        if (!q.MainLoop) throw new InvalidOperationException("connection-ended");
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var expiry = new CancellationTokenSource(ListenbackQueueWait);
        q.Enqueue((FunctionDel)(() =>
        {
            if (expiry.IsCancellationRequested) return;
            try { action(); done.TrySetResult(true); }
            catch (Exception ex) { done.TrySetException(ex); }
        }), "Listenback");
        try { await done.Task.WaitAsync(expiry.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (expiry.IsCancellationRequested) { throw new TimeoutException("command-queue-stalled"); }
    }

    /// <summary>
    /// Why a listenback take records no sent audio, or null when it records
    /// it. The sent track is copied from the PC microphone's transmit
    /// pipeline, so it exists only when the microphone is the PC's and that
    /// pipeline opened. A session whose microphone could not open still has
    /// the pipeline object, so it used to get a sent writer that recorded
    /// nothing and said nothing: its test tone, if it has one, goes out on a
    /// transmit path of its own that this take does not copy.
    /// </summary>
    // DRAFT wording, for Codex: the two "did not open" reasons. The first two
    // reasons are unchanged.
    internal static string SentAbsentReason(string micSource, bool pipelinePresent,
        bool microphoneOpened, bool toneHasOwnPath)
    {
        if (micSource != "PC") return "radio microphone jack; DAX MIC is outside this build";
        if (!pipelinePresent) return "PC pipeline unavailable";
        if (!microphoneOpened)
            return toneHasOwnPath
                ? "PC microphone did not open this session; the test tone transmits on a path of its own, which this take does not record"
                : "PC microphone did not open this session, and the test tone has no transmit path of its own";
        return null;
    }

    /// <summary>
    /// The listening pan's entries in a take's recovery record: for a pan and
    /// slice the take CREATED, their removal; and always, the pan's prior IQ
    /// channel. Restored in reverse, so the IQ channel is put back before the
    /// slice and then the pan are removed.
    /// </summary>
    /// <remarks>
    /// A pan the take created has no prior binding to put back, so its prior
    /// IQ channel is recorded as 0 (#870), never read off the pan. The radio
    /// can hand a new pan back already bound (it restores a client's saved pan,
    /// IQ channel included). Read off the pan, that binding became the "prior":
    /// the restore then kept it, and the created-pan removal refused a pan
    /// still bound ("pan-has-stream-binding-or-slice"), leaving it on the radio.
    /// Recorded as 0, the restore unbinds it and the existing removal runs.
    /// A pan the take did NOT create keeps its real prior, read off the pan,
    /// and gets no removal entry.
    /// </remarks>
    internal static void AddListeningPanRestore(RadioRecoverySnapshot snapshot, Dictionary<string, object> identities,
        Panadapter pan, Slice created, int channel)
    {
        if (created != null)
        {
            // Restore in reverse: unbind, remove slice, then its pan.
            snapshot.Settings.Add(new("created-pan", "removed", $"display pan remove 0x{pan.StreamID:X}",
                $"display pan 0x{pan.StreamID:X}", "", "pan", pan.StreamID, RequestedValue: "created"));
            snapshot.Settings.Add(new("created-slice", "removed", $"slice remove {created.Index}",
                $"slice {created.Index}", "", "slice", (uint)created.Index, RequestedValue: "created"));
            identities["created-pan"] = pan;
            identities["created-slice"] = created;
        }
        string prior = created != null ? "0" : pan.DAXIQChannel.ToString(CultureInfo.InvariantCulture);
        snapshot.Settings.Add(new("pan-iq-channel", prior,
            $"display pan set 0x{pan.StreamID:X} daxiq_channel={prior}", $"display pan 0x{pan.StreamID:X}", "daxiq_channel", "pan", pan.StreamID, RequestedValue: channel.ToString(CultureInfo.InvariantCulture)));
        identities["pan-iq-channel"] = pan;
    }

    public async Task<ListenbackRun> StartListenbackAsync(ListenbackOptions options, CancellationToken cancellation)
    {
        // #835: no IQ take starts while an Audio Check teardown holds admission.
        if (TeardownInProgress) throw new InvalidOperationException("teardown-in-progress");
        // A teardown that begins while this is setting up waits for it to
        // finish, its own rollback included (fix round 4).
        using var startTracking = CheckRestorations.TrackStart("IQ take start");
        if (!await _iqLease.WaitAsync(0, cancellation).ConfigureAwait(false)) throw new InvalidOperationException("take-already-running");
        Radio radio = theRadio;
        var connection = radio?.CurrentCommandConnection;
        RadioRecoverySnapshot snapshot = null;
        IqTakeWriter writer = null;
        SentAudioWriter sent = null;
        var pipeline = opusInputChannel?.PortAudioStream?.TransmitPipeline;
        RadioCarrierMarks edge = null;
        bool heardKeying = false;
        ListenbackRun run = null;
        var identities = new Dictionary<string, object>();
        IqRadioCapture capture = null;
        Slice created = null;
        LoopbackSliceResources ownedLoopback = null;
        List<Slice> offAirMuted = null;
        (string Root, string TestId)? joined = null;
        bool leaseTransferred = false;
        var store = IqRecovery;
        using var setupStatus = radio == null ? null : new RadioStatusTap(radio);
        var setupEvidence = new List<string>();
        if (setupStatus != null) setupStatus.Status += raw => { lock (setupEvidence) { if (setupEvidence.Count < 8192) setupEvidence.Add(raw); } };
        bool SameConnection() => radio != null && ReferenceEquals(theRadio, radio) && radio.Connected
            && ReferenceEquals(connection, radio.CurrentCommandConnection);
        try
        {
            if (!SameConnection()) throw new InvalidOperationException("no-radio");
            if (GuardRefuses("settings.guard.action.iq_take")) throw new InvalidOperationException("change-nothing");
            if (store.Find(radio.Serial) != null) throw new InvalidOperationException("recovery-pending");
            var tx = SliceForTransmitSetting();
            string expectedLoopbackAntenna = TXAntennaList.Find(a => a.StartsWith("XVT", StringComparison.OrdinalIgnoreCase));
            if (tx?.Panadapter == null) throw new InvalidOperationException("no-transmit-pan");
            // The transmit slice's ONE value (#642, repair round 6): a tune still
            // on its way is where this take transmits, so the listener goes
            // there and the take records it. FlexLib's own number is only what
            // the radio last reported.
            double txMhz = LongFreqToLibFreq(ValueOf(tx));
            if (Transmit || LoopbackArranged) throw new InvalidOperationException("radio-busy");
            if (options.OffAir && DummyLoadMode) throw new InvalidOperationException("dummy-load-active");
            if (options.OffAir && OffAirListenbackRefusalReason is { Length: > 0 } refusal)
                throw new InvalidOperationException(refusal);
            if (options.OffAir && tx.DemodMode is not ("USB" or "LSB")) throw new InvalidOperationException("ssb-only");
            if (options.OffAir && string.IsNullOrEmpty(LoopbackOtherReceivePort(expectedLoopbackAntenna)))
                throw new InvalidOperationException("no-other-transverter-input");
            if (!(ModelInfo.GetModelInfoForModel(radio.Model)?.DaxIqSampleRates.Contains(options.Rate) ?? false)) throw new InvalidOperationException("unsupported-rate");
            bool separate = options.OffAir || options.SeparatePan;
            if (separate && radio.SliceList.Count >= TotalMaxSlices) throw new InvalidOperationException("no-free-slice");
            if (!separate && !string.IsNullOrEmpty(options.ReceiveAntenna) && options.ReceiveAntenna != tx.Panadapter.RXAnt)
                throw new InvalidOperationException("antenna-change-requires-separate-pan");
            int maxChannels = ModelInfo.GetModelInfoForModel(radio.Model)?.MaxDaxIqChannels ?? 0;
            int channel = Enumerable.Range(1, maxChannels).FirstOrDefault(n =>
                !radio.PanadapterList.Any(p => p.DAXIQChannel == n) && !radio.DAXIQStreamList.Any(s => s.DAXIQChannel == n));
            if (channel == 0) throw new InvalidOperationException("no-free-iq-channel");
            if (!separate && tx.Panadapter.DAXIQChannel != 0) throw new InvalidOperationException("pan-iq-in-use");
            bool priorFullDuplex = false;
            if (options.FullDuplex || options.OffAir)
                priorFullDuplex = FullDuplexState(radio, connection);
            string directory = Path.Combine(RadioConfig.AppDataRoot, "Recordings", "takes",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..8]);
            snapshot = new RadioRecoverySnapshot { Serial = radio.Serial, ClientHandle = radio.ClientHandle,
                TakeDirectory = directory, ResourceCreationPending = separate, ConnectionId = connection.Id,
                GuiClientId = radio.GUIClientID, PriorActiveSlice = VFOToSlice(RXVFO)?.Index, CreationEvidenceVersion = 1 };
            if (options.FullDuplex || options.OffAir) snapshot.Settings.Add(new("full-duplex", priorFullDuplex ? "1" : "0",
                "radio set full_duplex_enabled=" + (priorFullDuplex ? "1" : "0"), "radio", "full_duplex_enabled", RequestedValue: "1"));
            if (options.OffAir)
            {
                string priorAntenna = ListenbackPrior("tx-antenna", tx.TXAnt, tx);
                snapshot.Settings.Add(new("tx-antenna", priorAntenna, $"slice set {tx.Index} txant={priorAntenna}", $"slice {tx.Index}", "txant", "slice", (uint)tx.Index, RequestedValue: expectedLoopbackAntenna))
                ; identities["tx-antenna"] = tx;
                // The shared arrangement mutes every previously audible owned slice.
                // Persist those prior values before it sends its first radio write.
                lock (mySlices)
                    foreach (var slice in mySlices.Where(s => !ListenbackPriorMute(s)))
                    {
                        string name = "slice-mute-" + slice.Index.ToString(CultureInfo.InvariantCulture);
                        snapshot.Settings.Add(new(name, "0", $"slice set {slice.Index} audio_mute=0",
                            $"slice {slice.Index}", "audio_mute", "slice", (uint)slice.Index, RequestedValue: "1"));
                        snapshot.Resources.Add(DescribeRecoveryResource(slice));
                        identities[name] = slice;
                    }
                string priorPower = ListenbackPrior("rf-power", radio.RFPower.ToString(CultureInfo.InvariantCulture));
                string priorMonitor = ListenbackPrior("monitor", radio.TXMonitor ? "1" : "0");
                // The take's setup writes 1, or the power ceiling when that is
                // lower (a 60 m cap below one unit), so the value requested is that one.
                string requestedPower = ClampToPowerCeiling(1, "off-air take record XmitPower", rf: true).ToString(CultureInfo.InvariantCulture);
                snapshot.Settings.Add(new("rf-power", priorPower, $"transmit set rfpower={priorPower}", "transmit", "rfpower", RequestedValue: requestedPower));
                snapshot.Settings.Add(new("monitor", priorMonitor, "transmit set mon=" + priorMonitor, "transmit", "sb_monitor", RequestedValue: "0"));
                var band = findAnyValidXvtr();
                if (band != null)
                {
                    string priorDrive = ListenbackPrior("xvtr-drive", band.MaxPower.ToString(CultureInfo.InvariantCulture));
                    snapshot.Settings.Add(new("xvtr-drive", priorDrive,
                        $"xvtr set {band.Index} max_power={priorDrive}", $"xvtr {band.Index}", "max_power", RequestedValue: "-10"));
                }
            }
            snapshot.ResourceNotes.Add("preexisting-pan-ids=" + string.Join(",", radio.PanadapterList.Select(p => p.StreamID)));
            snapshot.ResourceNotes.Add("preexisting-slice-indices=" + string.Join(",", radio.SliceList.Select(s => s.Index)));
            store.Save(snapshot); // No mutating command precedes this durable write.
            _pendingListenbackIdentities = identities;
            _pendingListenbackDirectory = directory;
            _pendingListenbackConnection = connection;
            writer = new IqTakeWriter(directory, options.Rate, new Dictionary<string, string> {
                ["serial"] = radio.Serial, ["kind"] = options.OffAir ? "off-air" : "receive-only-diagnostic" });
            writer.Header.Event("prior-radio-state", snapshot);
            // Unified takes, part 4g: an off-air or diagnostic take joins the
            // active test too, its number held in its own sidecar.
            joined = JoinActiveTest(directory);
            string sentAbsent = SentAbsentReason(MicSource, pipeline != null, opusInputAvailable, _standaloneTx != null);
            if (sentAbsent == null) sent = new SentAudioWriter(pipeline, directory);
            else writer.Header.Write("sent-absent-reason", sentAbsent);
            // The radio keyed only by its own interlock report (#1444, repair
            // round six): TRANSMITTING for this client, until its next report
            // of any other state. FlexLib's transmit edge rose on PTT_REQUESTED
            // and can fall under a carrier still up, so it no longer marks a
            // span radio-keyed. The scheme is said in the header for readers.
            writer.Header.Write(RadioCarrierMarks.EvidenceKey, RadioCarrierMarks.EvidenceInterlock);
            edge = new RadioCarrierMarks(connection, () => OwnClientHandle, keyed =>
            {
                if (keyed) { heardKeying = true; run?.NoteRadioKeying(); }
                writer.Mark(RadioCarrierMarks.Source, keyed);
                // What fed the transmitter at the keying edge: the tone, and
                // since round 14 the reference recording (TxFilePlaying is true
                // from the moment it is armed; it starts at this key-down). A
                // comparison refuses to put a number on two takes with
                // different sources, which it can only do if both wrote this.
                if (keyed) { writer.MarkTone(TxToneEngaged, TxToneFrequency); writer.MarkReference(TxFilePlaying); }
            });
            var before = radio.SliceList.ToArray();
            var beforePans = radio.PanadapterList.ToArray();
            var diagnosticResources = new LoopbackSliceResources(before, beforePans);
            if (options.OffAir)
            {
                bool arranged;
                _offAirPowerRecord = (snapshot, store);
                try { arranged = await ArrangeLoopbackAsync(priorFullDuplex, earsAudible: false).ConfigureAwait(false); }
                finally { _offAirPowerRecord = null; }
                if (!arranged)
                {
                    snapshot.ResourceCreationPending = false; store.Save(snapshot);
                    throw new InvalidOperationException(_lbSetupFailure ?? "arrangement-refused");
                }
                ownedLoopback = _lbResources;
                // The slices the arrangement muted: the station layout keeps their
                // own mutes until this take's restore has run (Unified takes).
                offAirMuted = _lbSavedMutes?.Select(m => m.Slice).ToList();
                if (ownedLoopback?.Slice != null)
                {
                    var ears = ownedLoopback.Slice;
                    var earsPan = ownedLoopback.Pan;
                    string savedFrequency = ownedLoopback.SavedFrequency.ToString("F6", CultureInfo.InvariantCulture);
                    string savedCenter = ownedLoopback.SavedPanCenter.ToString("F6", CultureInfo.InvariantCulture);
                    snapshot.Settings.Add(new("ears-pan-center", savedCenter,
                        $"display pan set 0x{earsPan.StreamID:X} center={savedCenter}", $"display pan 0x{earsPan.StreamID:X}",
                        "center", "pan", earsPan.StreamID, RequestedValue: txMhz.ToString("F6", CultureInfo.InvariantCulture)));
                    snapshot.Settings.Add(new("ears-frequency", savedFrequency,
                        $"slice tune {ears.Index} {savedFrequency}", $"slice {ears.Index}",
                        "RF_frequency", "slice", (uint)ears.Index, RequestedValue: ears.Freq.ToString("F6", CultureInfo.InvariantCulture)));
                    snapshot.Settings.Add(new("ears-mode", ownedLoopback.SavedMode,
                        $"slice set {ears.Index} mode={ownedLoopback.SavedMode}", $"slice {ears.Index}",
                        "mode", "slice", (uint)ears.Index, RequestedValue: ears.DemodMode));
                    snapshot.Settings.Add(new("ears-antenna", ownedLoopback.SavedRxAnt,
                        $"slice set {ears.Index} rxant={ownedLoopback.SavedRxAnt}", $"slice {ears.Index}",
                        "rxant", "slice", (uint)ears.Index, RequestedValue: ears.RXAnt));
                    snapshot.Settings.Add(new("ears-rf-gain", ownedLoopback.SavedRFGain.ToString(CultureInfo.InvariantCulture),
                        $"slice set {ears.Index} rfgain={ownedLoopback.SavedRFGain}", $"slice {ears.Index}",
                        "rfgain", "slice", (uint)ears.Index,
                        RequestedValue: ownedLoopback.EarsRFGain.ToString(CultureInfo.InvariantCulture)));
                    bool desiredEarsMute = !options.HearSelfDuringOffAir;
                    if (ownedLoopback.SavedMute != desiredEarsMute)
                    {
                        snapshot.Settings.Add(new("ears-mute", ownedLoopback.SavedMute ? "1" : "0",
                            $"slice set {ears.Index} audio_mute={(ownedLoopback.SavedMute ? 1 : 0)}",
                            $"slice {ears.Index}", "audio_mute", "slice", (uint)ears.Index,
                            RequestedValue: desiredEarsMute ? "1" : "0"));
                        identities["ears-mute"] = ears;
                    }
                    identities["ears-antenna"] = ears;
                    identities["ears-rf-gain"] = ears;
                    identities["ears-frequency"] = ears;
                    identities["ears-mode"] = ears;
                    identities["ears-pan-center"] = earsPan;
                    store.Save(snapshot);
                    if (ownedLoopback.SavedMute != desiredEarsMute &&
                        !await LoopbackSliceCommandAsync(radio, connection, ears,
                            $"slice set {ears.Index} audio_mute={(desiredEarsMute ? 1 : 0)}",
                            "off-air ears mute setup").ConfigureAwait(false))
                        throw new InvalidOperationException("arrangement-refused");
                }
                if (ownedLoopback?.Slice != null)
                    lock (_sliceSettleLock) _diagnosticSlices[ownedLoopback.Slice] = DiagnosticSlicePurpose.OffAir;
            }
            else if (separate && !NewSlice(diagnosticResources, DiagnosticSlicePurpose.Listenback)) throw new InvalidOperationException("no-free-slice");
            if (separate)
            {
                await IqQueue(() =>
                {
                    if (!SameConnection()) throw new InvalidOperationException("connection-ended");
                    if (options.OffAir) created = _lbResources?.Slice;
                    else if (diagnosticResources.Capture(radio.SliceList.Where(s => s.ClientHandle == radio.ClientHandle), radio.PanadapterList))
                        created = diagnosticResources.Slice;
                    if (created?.Panadapter == null || ReferenceEquals(created, tx)) throw new InvalidOperationException("listening-pan-not-created");
                }).ConfigureAwait(false);

            }
            Panadapter pan = created?.Panadapter ?? tx.Panadapter;
            snapshot.ResourceCreationPending = false;
            AddListeningPanRestore(snapshot, identities, pan, created, channel);
            store.Save(snapshot);
            string rxAnt = options.ReceiveAntenna;
            if (options.OffAir)
                rxAnt = OtherTransverterReceiveInput(pan.RXAntennaList, tx.TXAnt);
            if (options.OffAir && string.IsNullOrEmpty(rxAnt)) throw new InvalidOperationException("no-other-transverter-input");
            if (!string.IsNullOrEmpty(rxAnt) && !(pan.RXAntennaList?.Contains(rxAnt) ?? false)) throw new InvalidOperationException("receive-antenna-unavailable");
            double receiveFrequency = txMhz;
            string receiveMode = tx.DemodMode;
            if (created != null)
            {
                snapshot.ListenerRequest = new((uint)created.Index, pan.StreamID, receiveFrequency, receiveMode, rxAnt);
                store.Save(snapshot); // Requested details are not identity evidence.
            }
            if (options.FullDuplex && !options.OffAir && !priorFullDuplex &&
                !await SetFullDuplexConfirmedAsync(true, radio, connection,
                    note => writer.Header.Write("full-duplex-setup", note)).ConfigureAwait(false))
                throw new InvalidOperationException("arrangement-not-confirmed");

            int listenerEvidenceStart = 0;
            if (created != null) lock (setupEvidence) listenerEvidenceStart = setupEvidence.Count;

            async Task SendListenerCommandAsync(string item, string command)
            {
                var reply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                await IqQueue(() =>
                {
                    if (!SameConnection()) throw new InvalidOperationException("connection-ended");
                    // Recorded (#1444, repair round eleven): the listener's tune is
                    // evidence of where that slice may be until the radio answers it.
                    int sequence = SendReplyCommandRecorded(radio, (seq, code, response) =>
                    {
                        writer.Header.Event("listener-command-reply", new { Item = item, Command = command,
                            Sequence = seq, Code = code.ToString("X8"), Text = response });
                        reply.TrySetResult(code == 0);
                    }, command, "the Listenback listener's " + item);
                    writer.Header.Event("listener-command-sent", new { Item = item, Command = command, Sequence = sequence });
                }).ConfigureAwait(false);
                using var timeout = new CancellationTokenSource(ListenbackConfirmationWait);
                try
                {
                    if (!await reply.Task.WaitAsync(timeout.Token).ConfigureAwait(false))
                        throw new InvalidOperationException("listener-command-refused");
                }
                catch (OperationCanceledException)
                {
                    writer.Header.Event("listener-command-timeout", new { Item = item, Command = command });
                    throw new InvalidOperationException("listener-command-timeout");
                }
            }
            if (created != null)
            {
                string freq = receiveFrequency.ToString("F6", CultureInfo.InvariantCulture);
                await SendListenerCommandAsync("slice-frequency", $"slice tune {created.Index} {freq}").ConfigureAwait(false);
                await SendListenerCommandAsync("pan-frequency", $"display pan set 0x{pan.StreamID:X} center={freq}").ConfigureAwait(false);
            }
            await IqQueue(() =>
            {
                if (!SameConnection()) throw new InvalidOperationException("connection-ended");
                if (created != null)
                {
                    created.DemodMode = receiveMode;
                    if (!string.IsNullOrEmpty(rxAnt)) pan.RXAnt = rxAnt;
                }
            }).ConfigureAwait(false);
            if (created != null)
            {
                // The vendor setters cache their requested value and may skip
                // an equal request. Demand fresh resource reports after the raw
                // tune replies before the identity/frequency confirmation.
                foreach (string sub in new[] { "sub slice all", "sub pan all" })
                    await IqQueue(() =>
                    {
                        if (!SameConnection()) throw new InvalidOperationException("connection-ended");
                        int sequence = radio.SendReplyCommand((seq, code, response) =>
                            writer.Header.Event("listener-readback-reply", new { Command = sub, Sequence = seq,
                                Code = code.ToString("X8"), Text = response }), sub);
                        writer.Header.Event("listener-readback-sent", new { Command = sub, Sequence = sequence });
                    }).ConfigureAwait(false);
            }
            var provenance = new Dictionary<string, string>
            {
                ["model"] = radio.Model, ["serial"] = radio.Serial, ["nickname"] = radio.Nickname,
                ["firmware"] = Flex.Util.FlexVersion.ToString(radio.Version),
                ["transport"] = RemoteRig ? "SmartLink" : "LAN",
                ["diversity-allowed"] = radio.DiversityIsAllowed.ToString(),
                ["daxiq-available"] = radio.DAXIQAvailable.ToString(CultureInfo.InvariantCulture),
                ["daxiq-capacity"] = radio.DAXIQCapacity.ToString(CultureInfo.InvariantCulture),
                ["pan-id"] = pan.StreamID.ToString("X"), ["receive-antenna"] = pan.RXAnt,
                ["rf-gain"] = pan.RFGain.ToString(CultureInfo.InvariantCulture),
                ["tx-frequency-mhz"] = txMhz.ToString("R", CultureInfo.InvariantCulture), ["mode"] = tx.DemodMode,
                ["tx-antenna"] = tx.TXAnt,
                ["dummy-load"] = DummyLoadMode.ToString(), ["tx-filter-low"] = TXFilterLow.ToString(CultureInfo.InvariantCulture),
                ["tx-filter-high"] = TXFilterHigh.ToString(CultureInfo.InvariantCulture), ["mic-input"] = MicSource,
                ["pc-microphone-device"] = remoteInputDevice?.Name ?? "unavailable",
                // Round 14 (#794): the two facts a comparison names when they
                // differ. The profile is the radio's own selection; the
                // reference flag is the armed state at take start, with the
                // keying-edge record (reference-at-keying) preferred by readers.
                ["mic-profile"] = CurrentMicProfileName ?? "",
                ["reference-audio"] = TxFilePlaying.ToString(),
                ["mic-gain"] = MicGain.ToString(CultureInfo.InvariantCulture), ["compander"] = Compander.ToString(),
                ["compander-level"] = CompanderLevel.ToString(CultureInfo.InvariantCulture),
                ["application"] = typeof(FlexBase).Assembly.GetName().Version?.ToString() ?? "unknown",
                ["udp-receive-buffer-requested"] = "750000",
                ["udp-receive-buffer-granted"] = "not exposed by FlexLib",
                ["scu-count-model"] = radio.DiversityIsAllowed ? "2" : "1",
                ["tone-engaged"] = TxToneEngaged.ToString(),
                ["tone-hz"] = TxToneFrequency.ToString(CultureInfo.InvariantCulture),
                ["tone-level-db"] = TxToneLevelDb.ToString(CultureInfo.InvariantCulture),
                ["processor"] = radio.SpeechProcessorEnable.ToString(),
                ["processor-level"] = radio.SpeechProcessorLevel.ToString(CultureInfo.InvariantCulture),
                // Sprint 49 Track CL (CL8): what the COMPUTER's transmit chain was
                // doing, beside the radio's own processor above: the named setup,
                // the stages on, the compressor and the limiter. A comparison of
                // our compressor against the radio's processor reads both lines.
                ["pc-chain"] = PcTransmitChain.DescribeNow(),
                ["render-scale"] = "1/32768; fixed; no normalization; no AGC",
                ["preflight"] = RemoteRig ? _listenbackPreflightResult : "LAN; not required",
                ["kind"] = options.OffAir ? "off-air" : "receive-only-diagnostic"
            };
            // The transmit power with what it is a power OF (#1444, repair round
            // six): on the off-air take's XVT route the radio's setting, marked
            // a setting; on the amplifier, watts on the model's scale. This key
            // carried the bare setting on every route until now, while the
            // playback take carried watts, and the two were compared as one.
            TakePowerFacts.Write((key, value) => provenance[key] = value, TakePowerFactsFor(tx, radio.RFPower));
            // The pan centre is written only once the radio has REPORTED it
            // (#835, fix round 2026-10-28). It was read here from FlexLib's
            // cache, which for a pan we had just moved could still hold the
            // radio-chosen creation frequency: the radio reported the move 668 ms
            // after the tune on the failed bench take and 23 ms after on a good
            // one. The renderer demodulates at tx-frequency minus pan-centre, so
            // the take played static on 15 m and detuned on 40 m. A take on the
            // transmit pan, which nothing moved, keeps the cached centre.
            if (created == null)
            {
                provenance["pan-centre-mhz"] = pan.CenterFreq.ToString("R", CultureInfo.InvariantCulture);
                provenance["pan-centre-source"] = "unmoved-transmit-pan";
            }
            foreach (var fact in provenance) writer.Header.Write(fact.Key, fact.Value);
            // Read ONCE (Unified takes, design section 7): ten separate reads
            // could each see a different snapshot if a report arrived between
            // them. The record's shape is TakeSetup's, shared with playback takes.
            var txEq = GetTxEq();
            writer.Header.Event("tx-equalizer", txEq == null ? null : TakeSetup.TxEqualizerRecord(txEq.Enabled,
                txEq.Hz32, txEq.Hz63, txEq.Hz125, txEq.Hz250, txEq.Hz500, txEq.Hz1000, txEq.Hz2000, txEq.Hz4000, txEq.Hz8000));
            snapshot.ResourceCreationPending = true; // stream ID is not known until status arrives
            store.Save(snapshot);
            writer.Header.Event("prior-radio-state", snapshot);
            capture = new IqRadioCapture(radio, pan, channel, options.Rate, directory, provenance, IqQueue, writer, stream =>
            {
                snapshot.Settings.Add(new("created-stream", "removed", $"stream remove 0x{stream.StreamID:X}",
                    $"stream 0x{stream.StreamID:X}", "", "stream", stream.StreamID, RequestedValue: "created"));
                snapshot.Resources.Add(new("stream", stream.StreamID, stream.ClientHandle, stream.Pan?.StreamID ?? 0, 0, "", ""));
                identities["created-stream"] = stream;
                snapshot.ResourceCreationPending = false;
                store.Save(snapshot);
                writer.Header.Event("owned-radio-state", snapshot);
            }, manageRadioResources: false, beforeFinish: () => sent?.StopAsync(writer.Header,
                ReferenceEquals(pipeline, opusInputChannel?.PortAudioStream?.TransmitPipeline)) ?? Task.CompletedTask);
            await capture.StartAsync(cancellation).ConfigureAwait(false);
            if (created != null)
            {
                // The pan setter does not update Slice.RXAnt. Wait for both
                // resources' reported state, including partial status lines.
                using var confirmation = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                confirmation.CancelAfter(ListenbackConfirmationWait);
                string lastObservation = null;
                while (true)
                {
                    if (!SameConnection()) throw new InvalidOperationException("connection-ended");
                    RecoveryResource sliceReport, panReport;
                    string sliceProblem, panProblem;
                    string[] sliceLines, panLines;
                    lock (setupEvidence)
                    {
                        var fresh = setupEvidence.Skip(listenerEvidenceStart).ToArray();
                        sliceReport = ListenbackCreationEvidence.Read("slice", (uint)created.Index, fresh, out sliceProblem, out sliceLines);
                        panReport = ListenbackCreationEvidence.Read("pan", pan.StreamID, fresh, out panProblem, out panLines);
                    }
                    string Mismatch(RecoveryResource r, string problem)
                    {
                        if (r == null) return problem;
                        var clauses = new List<string>();
                        if (r.Owner != radio.ClientHandle) clauses.Add("owner");
                        if (r.PanId != pan.StreamID) clauses.Add("pan-id");
                        if (Math.Abs(r.Frequency - receiveFrequency) >= .0000001) clauses.Add("frequency");
                        if (!string.IsNullOrEmpty(rxAnt) && r.Antenna != rxAnt) clauses.Add("receive-antenna");
                        if (r.Kind == "slice" && r.Mode != receiveMode) clauses.Add("mode");
                        return string.Join(",", clauses);
                    }
                    sliceProblem = Mismatch(sliceReport, sliceProblem); panProblem = Mismatch(panReport, panProblem);
                    string observation = System.Text.Json.JsonSerializer.Serialize(new { Expected = snapshot.ListenerRequest,
                        Owner = radio.ClientHandle, Slice = sliceReport, Pan = panReport, SliceMismatch = sliceProblem,
                        PanMismatch = panProblem, SliceLines = sliceLines, PanLines = panLines });
                    if (observation != lastObservation) { writer.Header.Write("listener-confirmation", observation); lastObservation = observation; }
                    if (sliceProblem.Length == 0 && panProblem.Length == 0)
                    {
                        // The centre the radio reported for the pan it moved,
                        // which the frequency clause above has just matched to
                        // the transmit frequency. Nothing keys before this:
                        // the caller keys only once this start has returned.
                        writer.Header.Write("pan-centre-mhz", panReport.Frequency.ToString("R", CultureInfo.InvariantCulture));
                        writer.Header.Write("pan-centre-source", "radio-report");
                        snapshot.Resources.Add(sliceReport); snapshot.Resources.Add(panReport);
                        store.Save(snapshot);
                        writer.Header.Event("confirmed-created-resources", snapshot.Resources);
                        break;
                    }
                    try { await Task.Delay(20, confirmation.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
                    { writer.Header.Write("listener-confirmation-timeout", lastObservation); throw new InvalidOperationException("listening-state-not-confirmed"); }
                }
            }
            if (options.OffAir)
            {
                // Each setup command above has a successful reply from this
                // connection. Cache differences here are diagnostic: a prior
                // raw restore may have received no status echo.
                writer.Header.Write("arrangement-cache-observation", new {
                    TxAntenna = tx.TXAnt, TxAntennaMatches = tx.TXAnt == expectedLoopbackAntenna,
                    RfPower = radio.RFPower, RfPowerMatches = radio.RFPower == 1,
                    FullDuplex = FullDuplexState(radio, connection),
                    FullDuplexMatches = FullDuplexState(radio, connection),
                    Monitor = radio.TXMonitor, MonitorMatches = !radio.TXMonitor });
                if (!SameConnection()) throw new InvalidOperationException("arrangement-connection-ended");
                if (!FullDuplexState(radio, connection)) throw new InvalidOperationException("full-duplex-setup-unconfirmed");
            }
            // The restore may run more than once (#835, round 1030 repair TD): a
            // first attempt the radio's transmit held back is tried again by the
            // restore owner at receive. The take's lease goes with the first
            // attempt, exactly once; the record it leaves still blocks a new take.
            int leaseReleased = 0;
            run = new ListenbackRun(capture, async () =>
            {
                try
                {
                    var outcome = SameConnection()
                        ? await RestoreListenbackSnapshotOutcomeAsync(snapshot, true, identities).ConfigureAwait(false)
                        : RestoreOutcome.Failed;
                    // Put back, or never to be on this connection: the layout reads
                    // the slices again. A restore held by transmit keeps them held.
                    if (outcome != RestoreOutcome.Retry) ReleaseTemporaryMutes(offAirMuted);
                    return outcome;
                }
                finally { if (Interlocked.Exchange(ref leaseReleased, 1) == 0) _iqLease.Release(); }
            }, () =>
            {
                edge.Dispose();
                // The take's 1 W keys nothing more once it stops (#1444, repair
                // round three), released before its capture stops and its restore
                // runs: until then only an arrangement's own end let it go.
                if (options.OffAir) ReleaseOffAirPowerClaim("the off-air take stopped");
                if (ownedLoopback != null && ReferenceEquals(_lbResources, ownedLoopback)) { _loopbackArranged = false; _lbResources = null; _lbDriveBand = null; }
            });
            if (heardKeying) run.NoteRadioKeying();
            if (joined is { } member)
            {
                string takeFolder = directory;
                _ = run.Stopped.ContinueWith(t => MarkJoinedTake(member, takeFolder, t.IsCompletedSuccessfully), TaskScheduler.Default);
            }
            leaseTransferred = true;
            return run;
        }
        catch
        {
            if (joined is { } member && writer != null) MarkJoinedTake(member, writer.DirectoryPath, made: false);
            edge?.Dispose();
            try
            {
                if (capture != null) await capture.StopAsync("start-failed").ConfigureAwait(false);
                else
                {
                    try { if (sent != null) await sent.StopAsync(writer.Header, true).ConfigureAwait(false); }
                    finally { writer?.Finish("start-failed"); }
                }
            }
            finally
            {
                // A start that failed holds no 1 W for a key either (repair round three).
                if (options.OffAir) ReleaseOffAirPowerClaim("the off-air take's start was rolled back");
                if (ownedLoopback != null && ReferenceEquals(_lbResources, ownedLoopback)) { _loopbackArranged = false; _lbResources = null; _lbDriveBand = null; }
                if (snapshot != null)
                {
                    // The rollback's own answer reaches the restore owner (fix
                    // round 5): a start whose rollback failed leaves a failure a
                    // later teardown must report, not a joined attempt that
                    // reads as success.
                    bool restored = false;
                    try { restored = SameConnection() && await RestoreListenbackSnapshotAsync(snapshot, true, identities).ConfigureAwait(false); }
                    catch (Exception rollback) { JJTrace.Tracing.TraceLine("StartListenbackAsync rollback: " + rollback, System.Diagnostics.TraceLevel.Error); }
                    // A rollback that did not finish leaves the take's own record
                    // on disk, never deleted unconfirmed: that record is what is
                    // owed, and the next connect takes it (round 1030 repair TD).
                    if (!restored) DescribeCheckRestoreOwedElsewhere(CheckRestorations.RecordFailure("IQ take start rollback"),
                        () => IqRecovery.Find(snapshot.Serial) != null);
                }
                ReleaseTemporaryMutes(offAirMuted);
            }
            throw;
        }
        finally { if (!leaseTransferred) _iqLease.Release(); }
    }

    internal TimeSpan ListenbackConfirmationWait { get; set; } = TimeSpan.FromSeconds(4);
    internal TimeSpan ListenbackUnkeyWait { get; set; } = TimeSpan.FromSeconds(5);
    public bool AcknowledgeUnreadableListenbackRecovery(RadioRecoverySnapshot snapshot, bool operatorApproved) =>
        IqRecovery.ArchiveUnreadable(snapshot, operatorApproved);

    private static RecoveryResource DescribeRecoveryResource(Slice slice) => new("slice", (uint)slice.Index,
        slice.ClientHandle, slice.Panadapter?.StreamID ?? 0, slice.Freq, slice.DemodMode, slice.RXAnt);
    private static RecoveryResource DescribeRecoveryResource(Panadapter pan) => new("pan", pan.StreamID,
        pan.ClientHandle, pan.StreamID, pan.CenterFreq, "", pan.RXAnt);

    public Task<bool> RestoreListenbackSnapshotAsync(RadioRecoverySnapshot snapshot, bool operatorApproved) =>
        RestoreListenbackSnapshotAsync(snapshot, operatorApproved,
            snapshot?.TakeDirectory == _pendingListenbackDirectory &&
            ReferenceEquals(theRadio?.CurrentCommandConnection, _pendingListenbackConnection)
                ? _pendingListenbackIdentities : null);

    private async Task<bool> RestoreListenbackSnapshotAsync(RadioRecoverySnapshot snapshot, bool operatorApproved,
        Dictionary<string, object> identities) =>
        await RestoreListenbackSnapshotOutcomeAsync(snapshot, operatorApproved, identities).ConfigureAwait(false) == RestoreOutcome.Done;

    /// <summary>
    /// Put a take's snapshot back. Done when every item is confirmed and the
    /// record cleared; Retry when the radio was transmitting, so nothing more
    /// was written and the record stays, on a connection still live (the
    /// restore owner tries again at receive); Failed otherwise.
    /// </summary>
    /// <remarks>
    /// <b>The transmit question is the restore owner's own, asked before the
    /// restore starts, before each item and again when each queued write runs</b>
    /// (#835, round 1030 repair TD, D1): our Mox OR the radio's interlock
    /// (<see cref="RestoreRefusalAtRun"/>), as every Loopback restore asks since
    /// round 1030. Until this it asked only our cached Mox. On Noel's bench
    /// 2026-10-30 06:11 a hand mic (PTT source RCA) held the 8600 keyed through
    /// a Disconnect, Mox stayed false, and this restore switched the transmit
    /// antenna, raised the power, turned the monitor on and dropped full duplex
    /// under RF, while the restore owner's entry for the same take was rightly
    /// withheld: the window's own stop runs this directly, not through the owner.
    /// <para>
    /// Once the radio is found transmitting, no later item is sent either, the
    /// take's receive-side objects included (its stream, pan, listening slice and
    /// the mutes). Those are not transmit settings, but the mutes would let the
    /// operator's receiver into the room during a full-duplex transmission, the
    /// active-slice move a removal makes is a station change, and nothing is lost
    /// by waiting: the restore owner runs the whole set again at receive, every
    /// item is safe to repeat, and if the connection ends first the radio removes
    /// a client's slices, pans and streams itself. The Loopback ending's listening
    /// slice removal waits the same way (Codex round 2, R2-B1).
    /// </para>
    /// </remarks>
    private async Task<RestoreOutcome> RestoreListenbackSnapshotOutcomeAsync(RadioRecoverySnapshot snapshot, bool operatorApproved,
        Dictionary<string, object> identities)
    {
        var trace = new ListenbackRestoreTrace(snapshot);
        RestoreOutcome Refuse(string reason, RestoreOutcome outcome = RestoreOutcome.Failed)
        {
            foreach (var item in snapshot.Settings) trace.Write("verdict", new { item.Name, Sent = false, Confirmed = false, Reason = reason });
            return outcome;
        }
        if (!operatorApproved || snapshot.UnreadableHash != null) return Refuse("not-approved-or-unreadable");
        var radio = theRadio;
        var connection = radio?.CurrentCommandConnection;
        bool Connected() => radio != null && radio.Connected && snapshot.Serial == radio.Serial &&
            ReferenceEquals(radio, theRadio) && ReferenceEquals(connection, radio.CurrentCommandConnection) &&
            connection?.State == CommandConnectionState.Connected;
        if (!Connected()) return Refuse("connection-ended");
        // ForceEnd sends unkey but cannot synchronously receive its status.
        // Wait only for radio-reported state; never send another keying command.
        // Both signals must say receive (round 1030 repair TD): a hand mic keys
        // the radio with our Mox false, and only the interlock reports it.
        long deadline = Environment.TickCount64 + (long)ListenbackUnkeyWait.TotalMilliseconds;
        while (RestoreRefusalAtRun() != null && Connected() && Environment.TickCount64 < deadline) await Task.Delay(20).ConfigureAwait(false);
        if (!Connected()) return Refuse("connection-ended");
        if (RestoreRefusalAtRun() is string keyed)
        {
            JJTrace.Tracing.TraceLine("Listenback restore: held, nothing written: " + keyed + "; the take's record is kept", System.Diagnostics.TraceLevel.Warning);
            return Refuse("still-transmitting; held for receive", RestoreOutcome.Retry);
        }
        // Set the first time any item, or any queued write at its run, meets a
        // transmitting radio; from then on nothing more is sent.
        bool heldByTransmit = false;
        bool Live() => Connected() && RestoreRefusalAtRun() == null;
        bool HoldIfTransmitting()
        {
            if (!Connected() || RestoreRefusalAtRun() is not string why) return false;
            if (!heldByTransmit)
                JJTrace.Tracing.TraceLine("Listenback restore: held at a write, nothing more written: " + why + "; the take's record is kept",
                    System.Diagnostics.TraceLevel.Warning);
            heldByTransmit = true;
            return true;
        }
        using var status = new RadioStatusTap(radio);
        bool WasPreexisting(string kind, uint id)
        {
            string prefix = kind == "slice" ? "preexisting-slice-indices=" : "preexisting-pan-ids=";
            return snapshot.ResourceNotes.Where(n => n.StartsWith(prefix, StringComparison.Ordinal))
                .SelectMany(n => n[prefix.Length..].Split(',')).Contains(id.ToString(CultureInfo.InvariantCulture));
        }
        object Current(SavedRadioSetting setting) => setting.ResourceKind switch
        {
            "slice" => radio.SliceList.FirstOrDefault(s => s.Index == setting.ResourceId),
            "pan" => radio.PanadapterList.FirstOrDefault(p => p.StreamID == setting.ResourceId),
            "stream" => radio.DAXIQStreamList.FirstOrDefault(s => s.StreamID == setting.ResourceId),
            _ => null
        };
        bool Ours(SavedRadioSetting setting, object current)
        {
            if (identities != null && snapshot.ConnectionId == connection.Id)
                return identities.TryGetValue(setting.Name, out var original) && ReferenceEquals(original, current);
            uint owner = current switch { Slice s => s.ClientHandle, Panadapter p => p.ClientHandle, DAXIQStream s => s.ClientHandle, _ => uint.MaxValue };
            if (owner != radio.ClientHandle) return false;
            bool sameConnection = snapshot.ConnectionId == connection.Id && snapshot.ClientHandle == radio.ClientHandle;
            if (!sameConnection && (string.IsNullOrEmpty(snapshot.GuiClientId) || snapshot.GuiClientId != radio.GUIClientID)) return false;
            // The operator may tune or change mode/receive antenna freely.
            // Their existing TX resources are identified by role and ownership,
            // not the mutable signal settings of a take-created listener.
            if (setting.Name == "tx-antenna")
                return current is Slice tx && tx.IsTransmitSlice && WasPreexisting("slice", (uint)tx.Index);
            if (setting.Name.StartsWith("slice-mute-", StringComparison.Ordinal))
                return sameConnection && current is Slice savedSlice &&
                    WasPreexisting("slice", (uint)savedSlice.Index) &&
                    snapshot.Resources.Any(r => r.Kind == "slice" && r.Id == savedSlice.Index &&
                        r.PanId == savedSlice.Panadapter?.StreamID);
            if (setting.Name.StartsWith("ears-", StringComparison.Ordinal))
                return sameConnection && snapshot.Resources.Any(r => r.Kind == setting.ResourceKind &&
                    r.Id == setting.ResourceId && r.Owner == radio.ClientHandle &&
                    (current is Slice earSlice && r.PanId == earSlice.Panadapter?.StreamID ||
                     current is Panadapter earPan && r.PanId == earPan.StreamID));
            if (setting.Name == "pan-iq-channel" && WasPreexisting("pan", setting.ResourceId))
                return current is Panadapter txPan && radio.SliceList.Any(s => s.ClientHandle == radio.ClientHandle &&
                    s.IsTransmitSlice && ReferenceEquals(s.Panadapter, txPan));
            var guard = snapshot.Resources.FirstOrDefault(r => r.Kind == setting.ResourceKind && r.Id == setting.ResourceId);
            if (guard == null)
            {
                // Compatibility with round-one records on their original
                // connection. The recorded roster distinguishes old/new IDs.
                if (!sameConnection || snapshot.CreationEvidenceVersion > 0) return false;
                if (setting.Name == "tx-antenna") return WasPreexisting("slice", setting.ResourceId);
                if (setting.Name.StartsWith("created-", StringComparison.Ordinal))
                    return setting.ResourceKind == "stream" || !WasPreexisting(setting.ResourceKind, setting.ResourceId);
                return setting.Name == "pan-iq-channel";
            }
            var now = current switch { Slice s => DescribeRecoveryResource(s), Panadapter p => DescribeRecoveryResource(p), _ => null };
            if (now == null) return sameConnection; // streams are reaped on disconnect; never delete a reused reconnect ID
            return now.PanId == guard.PanId && Math.Abs(now.Frequency - guard.Frequency) < .0000001 &&
                now.Mode == guard.Mode && now.Antenna == guard.Antenna;
        }
        bool AlreadyRestored(SavedRadioSetting setting, object current)
        {
            if (setting.ResourceKind != "" && current == null) return true;
            string value = setting.Name switch
            {
                "full-duplex" => FullDuplexState(radio, connection) ? "1" : "0",
                "rf-power" => radio.RFPower.ToString(CultureInfo.InvariantCulture),
                "monitor" => radio.TXMonitor ? "1" : "0",
                "tx-antenna" => (current as Slice)?.TXAnt,
                "pan-iq-channel" => (current as Panadapter)?.DAXIQChannel.ToString(CultureInfo.InvariantCulture),
                "xvtr-drive" => int.TryParse(setting.StatusPrefix.Split(' ').Last(), out int xvtrIndex) ? radio.FindXvtrByIndex(xvtrIndex)?.MaxPower.ToString(CultureInfo.InvariantCulture) : null,
                _ => null
            };
            return value != null && (value == setting.Value ||
                (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double a) &&
                 double.TryParse(setting.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double b) && a == b));
        }
        async Task<bool> SendAndConfirm(SavedRadioSetting setting, Func<bool> stillSafe)
        {
            var evidence = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var reply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Seen(string raw)
            {
                if (!raw.Contains("|" + setting.StatusPrefix, StringComparison.OrdinalIgnoreCase)) return;
                bool matches = Live() && ListenbackRestoreEvidence.Matches(setting, raw);
                trace.Write("evidence", new { setting.Name, Raw = raw, Matches = matches });
                if (matches) evidence.TrySetResult(true);
            }
            status.Status += Seen;
            try
            {
                await IqQueue(() =>
                {
                    // Asked again at the write's run (round 1030 repair TD): a key
                    // that lands after the item's own question still stops it.
                    if (heldByTransmit || !Live())
                    {
                        if (heldByTransmit || HoldIfTransmitting())
                            trace.Write("no-command", new { setting.Name, Reason = "transmitting-at-the-writes-run; held for receive" });
                        reply.TrySetResult(false);
                        return;
                    }
                    if (!RequiresWriteProof(setting) && !NeedsReadback(setting) && AlreadyRestored(setting, Current(setting)))
                    {
                        trace.Write("no-command", new { setting.Name, Reason = "already-restored-at-send" });
                        evidence.TrySetResult(true); reply.TrySetResult(true); return;
                    }
                    if (!stillSafe()) { trace.Write("no-command", new { setting.Name, Reason = "identity-or-dependency-changed" }); reply.TrySetResult(false); return; }
                    // A slice we remove by raw command is marked first, on this
                    // queue, so a tune of it queued after this is not sent to the
                    // index the radio is about to free (#642, repair round 7).
                    // The mark lasts only while the removal is outstanding
                    // (repair round 8): a rejected or unsent removal clears
                    // it, so a slice that survives can be tuned again.
                    Slice leaving = setting.ResourceKind == "slice"
                        && setting.RestoreCommand.StartsWith("slice remove ", StringComparison.Ordinal)
                        ? Current(setting) as Slice : null;
                    long leavingMark = leaving != null ? NoteRemovingSlice(leaving) : 0;
                    // The power restore is a raw command, so it passes the power
                    // ceiling here, at the write's run, as the setter does: a
                    // value above the ceiling that applies now is restored AT
                    // the ceiling (#1161 repair 1).
                    if (setting.Name == "rf-power" && int.TryParse(setting.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int priorRf))
                    {
                        int cappedRf = ClampToPowerCeiling(priorRf, "off-air restore XmitPower", rf: true);
                        if (cappedRf != priorRf)
                        {
                            string capped = cappedRf.ToString(CultureInfo.InvariantCulture);
                            trace.Write("capped", new { setting.Name, From = setting.Value, To = capped });
                            setting = setting with { Value = capped, RestoreCommand = "transmit set rfpower=" + capped };
                        }
                    }
                    trace.Write("sending", new { setting.Name, Command = setting.RestoreCommand });
                    // #835, 2026-10-29 item 1: what FlexLib's cache held just
                    // before this restore, so the reply can tell whether anything
                    // else wrote the cache while the command was out.
                    string cachedBefore = FlexLibRestoreCache.Read(radio, setting);
                    var ticket = PowerWriteGoingOut(setting);
                    // A take's restore is never a check's own power write (#1444,
                    // repairs three and four): a power it sends breaks any claim,
                    // whatever value it writes, noticed from the very string sent.
                    int sequence = SendReplyCommandNoticed(radio, (sequence, code, text) =>
                    {
                        trace.Write("reply", new { setting.Name, Sequence = sequence, Code = code.ToString("X8"), Text = text });
                        if (code == 0) NoteRadioTookPower(setting, ticket);
                        else NotePowerWriteAnswered(ticket);
                        if (code != 0 && leaving != null) ClearRemovingSlice(leaving, leavingMark);
                        if (code == 0 && setting.Name == "full-duplex")
                            AcceptFullDuplexReply(radio, connection, setting.Value == "1");
                        // The radio accepted it but may never echo it to us: put
                        // the value into FlexLib's cache, as the echo would have,
                        // so the next send reads the monitor (and every other
                        // restored setting) as it really is.
                        if (code == 0 && setting.StatusKey != "" && Connected())
                            trace.Write("cache", new { setting.Name,
                                Note = PublishIntoFlexLibCache(radio, setting, cachedBefore) });
                        reply.TrySetResult(code == 0);
                    }, setting.RestoreCommand, "a take's raw restore", whateverItWrites: true);
                    if (sequence == 0) NotePowerWriteAnswered(ticket);
                    if (sequence == 0 && leaving != null) ClearRemovingSlice(leaving, leavingMark);
                    trace.Write("sent", new { setting.Name, Sequence = sequence, Command = setting.RestoreCommand });
                }).ConfigureAwait(false);
                using var timeout = new CancellationTokenSource(ListenbackConfirmationWait);
                if (!await reply.Task.WaitAsync(timeout.Token).ConfigureAwait(false)) return false;
                if (NeedsReadback(setting))
                    return await ReadSettingAsync(radio, connection, setting,
                        note => trace.Write("readback", new { setting.Name, Note = note })).ConfigureAwait(false);
                if (RequiresWriteProof(setting))
                {
                    trace.Write("confirmation", new { setting.Name,
                        Basis = evidence.Task.IsCompleted ? "reply-and-echo" : "reply-only" });
                    return true;
                }
                return await evidence.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                trace.Write("timeout", new { setting.Name, ReplySeen = reply.Task.IsCompleted, EvidenceSeen = evidence.Task.IsCompleted });
                return false;
            }
            catch (Exception ex) { trace.Write("exception", new { setting.Name, Error = ex.ToString() }); return false; }
            finally { status.Status -= Seen; }
        }
        bool streamRemovalConfirmed = true;
        bool NeedsReadback(SavedRadioSetting item) => item.Name == "xvtr-drive";
        bool RequiresWriteProof(SavedRadioSetting item) => item.Name is "full-duplex" or "tx-antenna" or "rf-power" or "monitor" ||
            item.Name.StartsWith("slice-mute-", StringComparison.Ordinal) || item.Name.StartsWith("ears-", StringComparison.Ordinal);
        bool PanBusy(Panadapter pan) => !streamRemovalConfirmed || radio.DAXIQStreamList.Any(s =>
            ReferenceEquals(s.Pan, pan) || (pan.DAXIQChannel != 0 && s.DAXIQChannel == pan.DAXIQChannel));
        bool restored = await IqRecovery.RestoreAsync(snapshot, async setting =>
        {
            bool Verdict(bool result, string reason)
            {
                if (setting.Name == "created-stream") streamRemovalConfirmed &= result;
                trace.Write("verdict", new { setting.Name, Confirmed = result, Reason = reason });
                return result;
            }
            trace.Write("item", new { setting.Name, setting.RestoreCommand, setting.Value, setting.ResourceKind, setting.ResourceId });
            if (heldByTransmit) return Verdict(false, "held for receive; not sent");
            if (!Live()) return Verdict(false, HoldIfTransmitting() ? "transmitting; held for receive" : "connection-ended");
            object current = Current(setting);
            if (setting.Name.StartsWith("ears-", StringComparison.Ordinal) && current == null)
                return Verdict(true, "created-listener-already-removed; no surviving ears setting");
            if (NeedsReadback(setting) && AlreadyRestored(setting, current))
            {
                try
                {
                    if (await ReadSettingAsync(radio, connection, setting,
                        note => trace.Write("readback", new { setting.Name, Note = note })).ConfigureAwait(false))
                        return Verdict(true, "fresh-readback-already-restored; no command");
                }
                catch (Exception ex) { trace.Write("readback-unavailable", new { setting.Name, Error = ex.Message }); }
            }
            // A no-op needs no command/echo. In particular, a removed pan has
            // no surviving IQ binding, and a prior antenna already in place
            // can be confirmed without claiming ownership of a replacement.
            if (setting.Name == "tx-antenna" && AlreadyRestored(setting, current) && !Ours(setting, current))
                return Verdict(true, "prior antenna already present; no unowned slice command");
            if (!NeedsReadback(setting) && !RequiresWriteProof(setting) && AlreadyRestored(setting, current)) return Verdict(true, "already-restored-or-absent; no command");
            if (setting.ResourceKind != "" && !Ours(setting, current)) return Verdict(false, "ownership-unproven; no command");
            if (current is Slice slice && setting.Name == "created-slice")
            {
                if (slice.Panadapter != null && PanBusy(slice.Panadapter)) return Verdict(false, "stream-still-present-or-unconfirmed; no command");
                if (ReferenceEquals(slice, SliceForTransmitSetting()) || slice.IsTransmitSlice) return Verdict(false, "transmit-slice; no command");
                if (ReferenceEquals(slice, VFOToSlice(RXVFO)) || slice.Active)
                {
                    var prior = radio.SliceList.FirstOrDefault(s => s.ClientHandle == radio.ClientHandle &&
                        !ReferenceEquals(s, slice) && WasPreexisting("slice", (uint)s.Index) &&
                        (snapshot.PriorActiveSlice == null || s.Index == snapshot.PriorActiveSlice));
                    if (prior == null) return Verdict(false, "prior-active-slice-unavailable; no command");
                    var active = new SavedRadioSetting("active", "1", $"slice set {prior.Index} active=1", $"slice {prior.Index}", "active");
                    SilenceNextActivation(prior);
                    if (!await SendAndConfirm(active, () => radio.SliceList.Contains(prior)).ConfigureAwait(false)) return Verdict(false, "prior-active-not-confirmed");
                    if (slice.Active)
                    {
                        var inactive = new SavedRadioSetting("inactive", "0", $"slice set {slice.Index} active=0", $"slice {slice.Index}", "active");
                        if (!await SendAndConfirm(inactive, () => radio.SliceList.Contains(slice) && prior.Active && !slice.IsTransmitSlice).ConfigureAwait(false)) return Verdict(false, "listener-inactive-not-confirmed");
                    }
                }
            }
            if (current is Panadapter pan && setting.Name == "created-pan" &&
                (PanBusy(pan) || pan.DAXIQChannel != 0 || radio.SliceList.Any(s => ReferenceEquals(s.Panadapter, pan))))
                return Verdict(false, "pan-has-stream-binding-or-slice; no command");
            bool confirmed = await SendAndConfirm(setting, () => setting.ResourceKind == "" ||
                (ReferenceEquals(current, Current(setting)) && Ours(setting, current) &&
                 !(setting.Name == "created-slice" && current is Slice target && (target.Active || target.IsTransmitSlice)) &&
                 !(setting.Name == "created-pan" && current is Panadapter targetPan &&
                    (PanBusy(targetPan) || targetPan.DAXIQChannel != 0 || radio.SliceList.Any(s => ReferenceEquals(s.Panadapter, current)))))).ConfigureAwait(false);
            return Verdict(confirmed, confirmed ?
                (RequiresWriteProof(setting) ? "reply-confirmed; see confirmation basis" : "reply-and-status-confirmed")
                : heldByTransmit ? "transmitting at its write; held for receive" : "command-not-confirmed");
        }, true).ConfigureAwait(false);
        bool held = !restored && heldByTransmit && Connected();
        trace.Write("complete", new { Confirmed = restored, HeldForReceive = held, snapshot.ResourceCreationPending });
        if (restored && identities != null && Connected())
        {
            _lastReplyRestoredRadio = radio;
            _lastReplyRestoredConnection = connection;
            _lastReplyRestoredTake = snapshot;
            _lastReplyRestoredIdentities = new Dictionary<string, object>(identities);
        }
        return restored ? RestoreOutcome.Done : held ? RestoreOutcome.Retry : RestoreOutcome.Failed;
    }

    /// <summary>
    /// Give an IQ take's restore to this radio's restore owner, held until the
    /// window that started the take lets it go, so a teardown still stops the
    /// take and waits for its restore after the window has closed (#835, fix
    /// round 3). The owner runs it only while the radio reports receive; a
    /// restore the radio's transmit held back is run again there (round 1030
    /// repair TD, D1), and <paramref name="restoredLater"/> is told when that
    /// later attempt puts the take back. What it owes after a disconnect is the
    /// take's own record, which the next connect takes over, so it is
    /// described as owed elsewhere for as long as the take is not restored (D2).
    /// </summary>
    public CheckRestorations.Entry TrackListenbackRunRestore(ListenbackRun run, string name, Action restoredLater = null)
    {
        var entry = CheckRestorations.Register(name, async () =>
        {
            // The stop is idempotent: a window's own stop and this one share one run.
            await run.StopAsync("connection-ending").ConfigureAwait(false);
            bool wasHeld = run.RestoreHeldByTransmit;
            var outcome = await run.RestoreAgainIfHeldAsync().ConfigureAwait(false);
            if (wasHeld && outcome == RestoreOutcome.Done)
            {
                JJTrace.Tracing.TraceLine("Listenback restore: " + name + " put back once the radio received", System.Diagnostics.TraceLevel.Info);
                try { restoredLater?.Invoke(); }
                catch (Exception ex) { JJTrace.Tracing.TraceLine("Listenback restore: the later notice threw: " + ex.Message, System.Diagnostics.TraceLevel.Error); }
            }
            return outcome;
        }, held: true);
        DescribeCheckRestoreOwedElsewhere(entry, () => !run.Restored);
        return entry;
    }

    /// <summary>
    /// The window stopped the take itself. A take the radio confirmed restored
    /// leaves the owner as done, with no transmit question still to come (round
    /// 1030 repair TD, D2: a key landing before the owner reached it read as
    /// "withheld" at a disconnect, and the next connect said power and antenna
    /// were not put back after the radio had confirmed both). Anything else is
    /// released to the owner, which puts it back at receive.
    /// </summary>
    public void ListenbackRunStoppedByItsWindow(CheckRestorations.Entry entry, ListenbackRun run)
    {
        if (entry == null) return;
        if (run?.Restored == true) CheckRestorations.PutBackElsewhere(entry);
        else CheckRestorations.Release(entry);
    }
}
