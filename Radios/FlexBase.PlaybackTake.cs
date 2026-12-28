using System;
using System.Collections.Generic;
using System.Globalization;
using Flex.Smoothlake.FlexLib;
using Radios.Listenback;

namespace Radios;

public partial class FlexBase
{
    /// <summary>The computer's microphone device feeding PC audio, named as the off-air take's header names it.</summary>
    public string PcMicrophoneDeviceName => remoteInputDevice?.Name ?? "unavailable";

    /// <summary>
    /// What fed the transmitter right now, in the take header's words: the
    /// test tone, the reference recording, or the voice. The tone wins when
    /// both read engaged, as <see cref="TakeSetup.Source"/> reads an IQ take.
    /// Ask at the keying edge, never at the later playback.
    /// </summary>
    public string PlaybackTakeSource => TxToneEngaged ? TakeSetup.Tone : TxFilePlaying ? TakeSetup.Reference : TakeSetup.Voice;

    /// <summary>
    /// An off-air or diagnostic IQ take joins the active test (design section
    /// 6, part 4g): its number is reserved in its own sidecar beside take.txt,
    /// which is never touched. Null when the registry cannot be written; the
    /// take is made either way, exactly as before tests existed.
    /// </summary>
    private static (string Root, string TestId)? JoinActiveTest(string takeFolder)
    {
        string root = System.IO.Path.GetDirectoryName(takeFolder);
        try { return (root, TakeSession.Series.Reserve(root, takeFolder).Test.Id); }
        catch (Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or InvalidOperationException
                                      or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            JJTrace.Tracing.TraceLine("IQ take test reservation: " + ex.Message, System.Diagnostics.TraceLevel.Warning);
            return null;
        }
    }

    private static void MarkJoinedTake((string Root, string TestId) member, string takeFolder, bool made)
    {
        try { TakeSession.MarkReservation(member.Root, member.TestId, takeFolder, made ? TakeReservation.Made : TakeReservation.Failed); }
        catch (Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or InvalidOperationException
                                      or UnauthorizedAccessException or System.Text.Json.JsonException)
        { JJTrace.Tracing.TraceLine("IQ take test mark: " + ex.Message, System.Diagnostics.TraceLevel.Warning); }
    }

    /// <summary>The facts the "start a new test or add to this one" question compares (Q7, D5).</summary>
    public TakeAdmissionFacts TakeAdmissionFactsNow() =>
        new(theRadio?.Serial ?? SelectedRadioSerial ?? "", CurrentMicProfileName ?? "", MicSource ?? "", PcMicrophoneDeviceName);

    /// <summary>
    /// The facts a playback take records about the recording, captured at
    /// RECORDING admission (Unified takes, design sections 1 and 7, part 4b):
    /// the transmit chain as it was when the radio recorded the content, not
    /// at the later playback, so yesterday's slot never claims today's profile.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The set round one listed: <see cref="TakeSetup.Snapshot"/> (never
    /// <c>ApplyTo</c>; nothing here touches the radio); model, serial,
    /// nickname, firmware and transport; mode, tx-frequency-mhz, tx-antenna,
    /// receive-antenna and dummy-load; slice-audio-gain; the provenance tokens
    /// with <c>boundary-basis=status-arrival</c> and
    /// <c>boundary-quality=unverified</c>. The source is written separately, at
    /// the keying edge (<see cref="PlaybackTakeSource"/>).
    /// </para>
    /// <para>
    /// Added beside that set, each read by something: the recording's identity
    /// (check method, slice index and letter, connection) for the bench
    /// measurement and the trace; and for Looped back the listening receiver's
    /// RF gain, AGC and filter, which <c>LevelWithheld</c> compares before it
    /// will ever compare loudness between two Looped back takes.
    /// </para>
    /// <para>
    /// No IQ fact is invented: no <c>rate-echoed</c>, <c>pan-centre-mhz</c> or
    /// <c>render-scale</c>. A value the radio has not given is left out, never
    /// guessed.
    /// </para>
    /// </remarks>
    /// <param name="kind"><see cref="TakeKind.RadioRecording"/> or <see cref="TakeKind.LoopedBack"/>.</param>
    /// <param name="recorded">The slice that records, and later plays, the take.</param>
    /// <param name="method">The check method, as a token (<c>record-playback</c> or <c>loopback</c>).</param>
    /// <summary>
    /// A take's power facts for <paramref name="setting"/> on the route
    /// <paramref name="tx"/> transmits on (#1444, repair round six): a
    /// transverter port, or a check's held XVT route, records the setting as a
    /// setting; the amplifier records watts on the model's scale, marked a
    /// ceiling on an Aurora's 6 m. One reading for every take producer.
    /// </summary>
    internal TakePowerFacts.Facts TakePowerFactsFor(Slice tx, int setting)
    {
        bool transverter = TakePowerFacts.IsTransverterPort(tx?.TXAnt) || LoopbackPowerClaim?.RouteHeld == true;
        bool ceiling = tx != null && TakePowerFacts.IsCeiling(theRadio?.Model ?? RadioModel, tx.Freq);
        return TakePowerFacts.For(transverter, setting, CurrentPowerScale(), ceiling);
    }

    /// <summary>
    /// The radio's transmit power setting, for a take's header: the one the
    /// radio last reported or accepted, which FlexLib's reading misses when a
    /// raw write was accepted with no report after it. While the radio has said
    /// nothing, the reading there is. Never the highest the radio may be at:
    /// that is a limit, not what was set.
    /// </summary>
    private int TakePowerSetting(Radio radio) =>
        PowerTheRadioConfirmed(tune: false) ?? radio?.RFPower ?? XmitPower;

    /// <summary>
    /// The setting an off-air take keys at: what its own setup sent and had
    /// accepted, while the claim that holds it still stands. A claim that was
    /// refused or has broken holds no power, and the take then records the
    /// radio's setting as any other take does.
    /// </summary>
    private int OffAirTakePowerSetting(Radio radio) =>
        LoopbackPowerClaim is { Broken: null, Watts: int accepted } ? accepted : TakePowerSetting(radio);

    public IReadOnlyList<KeyValuePair<string, string>> PlaybackTakeFacts(string kind, SliceRecorderTarget recorded, string method)
    {
        var radio = theRadio;
        var facts = new List<KeyValuePair<string, string>>();
        void Add(string key, string value) { if (value != null) facts.Add(new(key, value)); }
        string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

        Add("check-method", method);
        Add("model", radio?.Model ?? RadioModel);
        Add("serial", radio?.Serial ?? SelectedRadioSerial);
        Add("nickname", radio?.Nickname ?? "");
        if (radio != null) Add("firmware", Flex.Util.FlexVersion.ToString(radio.Version));
        Add("transport", RemoteRig ? "SmartLink" : "LAN");
        Add("connection-id", radio?.CurrentCommandConnection?.Id.ToString() ?? "");
        Add("application", typeof(FlexBase).Assembly.GetName().Version?.ToString() ?? "unknown");

        var tx = SliceForTransmitSetting();
        Slice slice = ResolveSliceRecorderTarget(recorded);
        if (slice != null)
        {
            Add("recorded-slice-index", slice.Index.ToString(CultureInfo.InvariantCulture));
            Add("recorded-slice-letter", LetterOf(slice));
        }
        if (kind == TakeKind.SliceRecording)
        {
            AddSliceRecordingFacts(facts, slice);
            return facts;
        }
        Add("mode", tx?.DemodMode);
        if (tx != null) Add("tx-frequency-mhz", Number(tx.Freq));
        Add("tx-antenna", tx?.TXAnt);
        Add("receive-antenna", slice?.RXAnt);
        Add("dummy-load", DummyLoadMode.ToString());
        if (slice != null) Add("slice-audio-gain", slice.AudioGain.ToString(CultureInfo.InvariantCulture));
        if (kind == TakeKind.LoopedBack && slice != null)
        {
            Add("rf-gain", slice.RFGain.ToString(CultureInfo.InvariantCulture));
            Add("agc-mode", slice.AGCMode.ToString());
            Add("agc-threshold", slice.AGCThreshold.ToString(CultureInfo.InvariantCulture));
            Add("rx-filter-low", slice.FilterLow.ToString(CultureInfo.InvariantCulture));
            Add("rx-filter-high", slice.FilterHigh.ToString(CultureInfo.InvariantCulture));
        }

        // The transmit chain, through the one registry (design section 7).
        string device = PcMicrophoneDeviceName;
        // In watts on the amplifier, as the result sentence speaks it (#1444,
        // repair round five): the setting converted on the model's scale, so an
        // Aurora's 2 is 10 W. On a transverter port (Loopback's held XVT route)
        // the setting itself, marked a setting (repair round six), with the
        // route and unit beside it so no reader compares the two as one kind.
        var power = TakePowerFactsFor(tx, TakePowerSetting(radio));
        foreach (var fact in TakeSetup.Snapshot(new TakeSetup.SetupSource(
                     AudioChainPreset.CaptureFrom(this, "playback take", device), CurrentMicProfileName ?? "", power.Power, device)))
            facts.Add(fact);
        TakePowerFacts.WriteInto(facts, power);
        // The tone and reference as at admission; the keying edge's source wins.
        Add("tone-engaged", TxToneEngaged.ToString());
        Add("tone-hz", TxToneFrequency.ToString(CultureInfo.InvariantCulture));
        Add("reference-audio", TxFilePlaying.ToString());

        // Provenance: what this audio is, said once as schema tokens (design section 1).
        Add(AudioTakeFields.CaptureTap, "pre-pc-output-processing");
        Add(AudioTakeFields.WireCodec, "opus");
        Add(AudioTakeFields.Provenance, "radio-playback-after-network-codec");
        Add(AudioTakeFields.CaptureScope, "radio-receive-mix");
        Add(AudioTakeFields.BoundaryBasis, "status-arrival");
        Add(AudioTakeFields.BoundaryQuality, AudioTakeFields.Unverified);
        return facts;
    }

    /// <summary>
    /// A slice recording's backup (#999): what the slice's stamp knows about the
    /// recording (where, how and when it was made, and where it came from), the
    /// slice as it is now, and the provenance. No transmit chain: the recording is
    /// whatever the slice heard, and nothing here says what fed a transmitter.
    /// </summary>
    private void AddSliceRecordingFacts(List<KeyValuePair<string, string>> facts, Slice slice)
    {
        void Add(string key, string value) { if (!string.IsNullOrEmpty(value)) facts.Add(new(key, value)); }
        string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        if (slice != null)
        {
            Add("receive-antenna", slice.RXAnt);
            Add("slice-audio-gain", slice.AudioGain.ToString(CultureInfo.InvariantCulture));
            double? seconds = ReportedSliceRecordingSeconds(slice);
            if (seconds is double length) Add(SliceRecordingFields.RadioSeconds, Number(length));
            string serial = theRadio?.Serial;
            var stamp = string.IsNullOrEmpty(serial) ? null
                : RadioConfig.LoadForRadio(serial).TrustedSliceTakeStamp(LetterOf(slice), seconds);
            Add(SliceRecordingFields.Source, stamp == null ? SliceTakeSource.Outside
                : string.IsNullOrEmpty(stamp.Source) ? SliceTakeSource.F11 : stamp.Source);
            if (stamp != null)
            {
                if (stamp.MadeUtc.Kind == DateTimeKind.Utc)
                    Add(SliceRecordingFields.MadeUtc, stamp.MadeUtc.ToString("O", CultureInfo.InvariantCulture));
                if (stamp.FrequencyMHz > 0) Add(SliceRecordingFields.FrequencyMHz, Number(stamp.FrequencyMHz));
                // "mode" is the header's own word; the stamp's mode is the recording's.
                Add("mode", stamp.Mode);
            }
        }
        Add(AudioTakeFields.CaptureTap, "pre-pc-output-processing");
        Add(AudioTakeFields.WireCodec, "opus");
        Add(AudioTakeFields.Provenance, "radio-playback-after-network-codec");
        Add(AudioTakeFields.CaptureScope, "radio-receive-mix");
        Add(AudioTakeFields.BoundaryBasis, "status-arrival");
        Add(AudioTakeFields.BoundaryQuality, AudioTakeFields.Unverified);
    }
}
