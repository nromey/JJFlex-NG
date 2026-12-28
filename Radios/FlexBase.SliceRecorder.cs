using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using JJTrace;
using Radios.Listenback;

namespace Radios;

/// <summary>
/// Which slice a recorder control acts on (#787). The flat keys and the JJ
/// key act on the ACTIVE slice (Noel, 2026-10-21 08:59); Home and the Slice
/// menu can name a slice by its letter, so a slice you are not listening to
/// can be recorded (11:00); the Audio Workshop's Loopback Check records on its
/// own listening slice.
/// </summary>
public readonly struct SliceRecorderTarget : IEquatable<SliceRecorderTarget>
{
    private enum Kind { Active, LoopbackEars, Letter, Transmit }

    private readonly Kind _kind;
    private readonly char _letter;

    private SliceRecorderTarget(Kind kind, char letter) { _kind = kind; _letter = letter; }

    /// <summary>Whatever slice is active when the command runs.</summary>
    public static SliceRecorderTarget ActiveSlice => new(Kind.Active, '\0');
    public static SliceRecorderTarget TransmitSlice => new(Kind.Transmit, '\0');
    public bool IsTransmitSlice => _kind == Kind.Transmit;

    /// <summary>The Loopback Check's listening slice, while it is arranged; otherwise the active slice.</summary>
    public static SliceRecorderTarget LoopbackEars => new(Kind.LoopbackEars, '\0');

    /// <summary>The slice with this letter, A to H, whether or not it is the active one.</summary>
    public static SliceRecorderTarget Letter(char letter) => new(Kind.Letter, char.ToUpperInvariant(letter));

    public bool IsActiveSlice => _kind == Kind.Active;
    public bool IsLoopbackEars => _kind == Kind.LoopbackEars;
    public char NamedLetter => _kind == Kind.Letter ? _letter : '\0';

    public bool Equals(SliceRecorderTarget other) => _kind == other._kind && _letter == other._letter;
    public override bool Equals(object obj) => obj is SliceRecorderTarget t && Equals(t);
    public override int GetHashCode() => ((int)_kind * 397) ^ _letter;
    public override string ToString() => _kind == Kind.Letter ? "slice " + _letter : _kind.ToString();
    public static bool operator ==(SliceRecorderTarget a, SliceRecorderTarget b) => a.Equals(b);
    public static bool operator !=(SliceRecorderTarget a, SliceRecorderTarget b) => !a.Equals(b);
}

/// <summary>
/// What a recorder control did, as a sentence to speak and the subject to
/// speak it under. One shape for the radio's slice recorder and the
/// computer recorder, so every door speaks the same way.
/// </summary>
/// <param name="Success">True when the requested state now holds.</param>
/// <param name="Message">A complete sentence, already worded from the lexicon.</param>
/// <param name="Subject">The <see cref="Speech.SpeechSubject"/> it belongs to.</param>
/// <param name="AlreadyInState">True when nothing needed changing: the recorder was already doing what was asked.</param>
public enum RecorderCue { None, Start, Stop, PlayStart, PlayStop, TuneRefused }
public sealed record RecorderOutcome(bool Success, string Message, string Subject,
    bool AlreadyInState = false, RecorderCue Cue = RecorderCue.None);

/// <summary>
/// The radio's own per-slice recorder (#787): one reply-and-status-checked surface that
/// every door uses — the Audio Check's "Record and play back", the Audio
/// Workshop's Record slice and Play recording buttons, JJ Flexible Home, the
/// Slice menu and the JJ key.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why one surface.</b> Until Tape Deck track 2 there were two. The Audio
/// Check drove <c>SliceRecordOn</c> and <c>SlicePlayOn</c>, setters that
/// enqueued <c>slice set N record=</c> and checked no reply, and nothing
/// refused playback while transmitting. Round 8 of #456 then added
/// <c>ToggleWorkshopSliceRecordAsync</c> and <c>ToggleWorkshopSlicePlayAsync</c>,
/// which did check replies and did refuse — so one recorder was reached through
/// two code paths that disagreed about safety. Those setters are gone; this is
/// the only code that sets a slice's <c>record</c> or <c>play</c>, and
/// <c>SliceRecorderOneSurfaceTests</c> holds the tree to that.
/// </para>
/// <para>
/// <b>Recorder behavior.</b> The buffer keeps the most recent 120 seconds.
/// Recordings are kept per slice. The recorder captures received audio and
/// transmit audio after the transmit filter, with the monitor off. Playback
/// replaces the slice's live audio. The radio offers no recording download.
/// </para>
/// <para>
/// <b>Per-slice state.</b> Each slice has its own recorder in the radio, so
/// each slice has its own state here: recording slice B does not stop slice A
/// playing. On ONE slice, record and play are exclusive — starting either
/// stops the other first, which is what an operator means by "record that,
/// now play it back".
/// </para>
/// <para>
/// <b>Intent is fixed at the press.</b> A local listen pauses VOX and
/// stops on a transmit edge. On-air playback joins only our existing
/// transmission and ends when that transmission ends. Play never requests keying.
/// </para>
/// <para>
/// <b>A running recording can always be stopped</b>, whoever started it — the
/// radio front panel, an earlier session, or a crash. Stopping destroys
/// nothing; the buffer stays playable. Round 8's buttons refused to touch a
/// recording they had not started; that refusal protected nothing and left an
/// operator with no way to stop it from here.
/// </para>
/// </remarks>
public partial class FlexBase
{
    /// <summary>The radio's record buffer, in seconds.</summary>
    public const int SliceRecordBufferSeconds = 120;

    /// <summary>
    /// How long into a recording the "nearly full" warning speaks: ten seconds
    /// before the cap, the same moment the Audio Check has always warned at.
    /// Settable for tests only.
    /// </summary>
    internal TimeSpan SliceRecordWarningAfter { get; set; } = TimeSpan.FromSeconds(SliceRecordBufferSeconds - 10);

    /// <summary>How long Play waits for the radio to report a recording after stopping one. Settable for tests.</summary>
    internal TimeSpan SlicePlayableWait { get; set; } = TimeSpan.FromSeconds(2);

    internal TimeSpan SliceRecorderConfirmationWait { get; set; } = TimeSpan.FromSeconds(4);
    internal TimeSpan SliceVoxOffWait { get; set; } = TimeSpan.FromSeconds(1.5);

    // Per-instance output seam keeps deterministic failure tests silent.
    internal Action<RecorderOutcome> RecorderStopFailureOutput { get; set; } = outcome =>
        ScreenReaderOutput.Speak(outcome.Message, Speech.SpeechIntent.Queue,
            VerbosityLevel.Critical, subject: outcome.Subject);

    private sealed class SliceRecorderState
    {
        internal Slice Slice;
        internal Radio Radio;
        internal CommandConnection Connection;
        internal bool Recording, Playing;
        internal volatile bool Retired;
        internal readonly SemaphoreSlim Gate = new(1, 1);
        internal Radio.SliceRemovedEventHandler Removed;
        // Which door started what this slice is doing, or null for a door
        // that does not need to clean up after itself (Home, the menus, the
        // keys). The Audio Workshop tags its buttons' work so that closing the
        // Workshop stops what the Workshop started and nothing else.
        internal object Owner;
        internal Timer CapWarning;
        internal PropertyChangedEventHandler Status;
        internal PropertyChangedEventHandler RadioStatus;
        internal PlaybackIntent Intent;
        internal VoxPauseOwner.Lease PlaybackVoxLease;
        // The transmit monitor held while a playback goes to the AIR (#835,
        // 2026-10-28 16:47: every send is heard through the monitor). Given
        // back with the VOX lease, on every road out (ReleasePlaybackVox).
        internal IDisposable PlaybackMonitor;
        internal double? RecordStarted, RecordedSeconds;
        internal double? RadioRecordedSeconds;
        internal bool AppRecording;
        internal int TakeGeneration;
        internal DateTime? AppTakeAt;
        internal double? AppTakeSeconds;
        // What the stamp of this app's take records besides its time and
        // length (#999): read when the recording starts, written when it stops.
        internal double TakeFrequencyMHz;
        internal string TakeMode = "";
        internal string TakeSource = SliceTakeSource.F11;
        internal bool PlayStopRequested;
        // #999 repair round 1: whether this app asked the radio to stop the
        // slice's current or last playback, from any door, since it started.
        // A playback that ended with none asked for reached its natural end.
        internal bool PlayStopCommanded;
        internal bool PlayStartedOnce;
        internal bool RecordRefusedUnderTune;
        internal bool PlayRefusedForCheck;
    }

    // The command worker takes this for a playback's own stop, which an emergency
    // stop queues ahead of its two offs, so nothing written while it is held may
    // wait on the log (#1486): a body that can write a line opens
    // Tracing.DeferLinesOnThisThread just inside it.
    private readonly Dictionary<Slice, SliceRecorderState> _sliceRecorders = new(ReferenceEqualityComparer.Instance);
    // The same states, republished under _sliceRecorders at its one add
    // (StateFor) and its one remove (DropStateLocked), and read WITHOUT it by
    // CancelSlicePlayback alone. Every emergency key drop goes through that
    // method before it asks the radio to unkey, and the dictionary lock is
    // held by the radio's status thread across trace lines, a monitor's
    // put-back and lexicon lookups; a stall in any of those must not hold the
    // drop (#1470, repair round 3). A new array per change, never edited.
    private volatile SliceRecorderState[] _sliceRecorderList = Array.Empty<SliceRecorderState>();
    private readonly Dictionary<int, string> _sliceRecordTimeLogged = new();
    private Radio _sliceRecorderTapRadio;
    public event Action<RecorderOutcome> SlicePlaybackFinished;
    private TransmitChangeDel _sliceRecorderKeyed;
    private long _slicePlaybackGeneration;
    internal Func<double> SliceRecorderClock { get; set; } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    /// <summary>The host's common PTT admission check. Missing or throwing means no on-air playback.</summary>
    public Func<bool> SlicePlaybackTransmitAllowed { get; set; }

    /// <param name="UnderTune">
    /// Pressed under a tune carrier, where the operator is told it will not go
    /// out. Such a playback must end with the tune, whatever follows: a hardware
    /// line holding the radio keyed would otherwise carry the same play=1 into a
    /// real transmission (#860).
    /// </param>
    /// <param name="ListenOnly">
    /// A listen that must never reach the air (#999: Play takes and the slice
    /// recording backup). Every admission condition is read again where the
    /// play command leaves, not just at the press: the radio's transmitting
    /// interlock, which FlexLib publishes BEFORE its Mox cache, a hardware key,
    /// and a tune that began after the press (repair round 2).
    /// </param>
    private sealed record PlaybackIntent(bool OnAir, long Generation, Radio Radio, Slice Transmitter, bool UnderTune,
        bool ListenOnly = false);

    private PlaybackIntent CapturePlaybackIntent()
    {
        EnsureKeyedWatch();
        // Sample the epoch first: an edge during the following state reads
        // must invalidate this press, not lend it the next transmission's epoch.
        long generation = Interlocked.Read(ref _slicePlaybackGeneration);
        return new(Transmit || theRadio?.Mox == true, generation,
            theRadio, theRadio?.TransmitSlice, TuningNow);
    }

    private bool LocalPlaybackVoxOff(Radio radio)
    {
        if (radio == null) return false;
        return radio.TransmitSlice?.DemodMode == "CW" ? !radio.CWBreakIn : !radio.SimpleVOXEnable;
    }

    private bool PlaybackIntentIsCurrent(PlaybackIntent intent, bool requireLocalVoxOff = true)
    {
        if (intent == null || intent.Generation != Interlocked.Read(ref _slicePlaybackGeneration) ||
            !ReferenceEquals(intent.Radio, theRadio) || theRadio?.Connected != true) return false;
        if (intent.UnderTune && !TuningNow) return false;
        bool keyed = Transmit || theRadio.Mox;
        if (intent.ListenOnly && (keyed || RadioInterlockReportsTransmit || TuningNow)) return false;
        if (!intent.OnAir) return !keyed && (!requireLocalVoxOff || LocalPlaybackVoxOff(theRadio));
        if (CheckOwnsAudio() || !keyed || !CanTransmit || intent.Transmitter == null ||
            !ReferenceEquals(intent.Transmitter, theRadio.TransmitSlice) ||
            theRadio.TXClientHandle != theRadio.ClientHandle || !SliceRecorderTargetIsOurs(intent.Transmitter)) return false;
        try { return SlicePlaybackTransmitAllowed?.Invoke() == true; }
        catch { return false; }
    }

    /// <summary>Invalidate pending plays immediately, then stop running sources through the recorder queue.</summary>
    public void CancelSlicePlayback()
    {
        long generation = Interlocked.Increment(ref _slicePlaybackGeneration);
        // The candidates come from the published list, not the dictionary: no
        // other thread can hold this read across a wait, so the emergency drop
        // that calls this before its unkey never waits for the status thread.
        // The increment above is a full fence, so the reads below are as fresh
        // as they were under the lock.
        foreach (var state in _sliceRecorderList)
            if (state.Playing || state.Intent != null) _ = StopPlayingForTransmitAsync(state, generation);
    }

    /// <summary>
    /// Say where the recording this target slice is making came from (#999),
    /// for the stamp written when it stops. Check your audio calls it once its
    /// recorder has armed, so a Radio recording audio check method take is
    /// stamped <see cref="SliceTakeSource.AudioCheck"/> rather than as the
    /// operator's own. Does nothing unless this app is recording on that slice.
    /// </summary>
    public void MarkSliceTakeSource(SliceRecorderTarget target, string source)
    {
        var slice = ResolveSliceRecorderTarget(target);
        if (!SliceRecorderTargetIsOurs(slice) || string.IsNullOrEmpty(source)) return;
        lock (_sliceRecorders)
            if (_sliceRecorders.TryGetValue(slice, out var state) && StateIsLive(state) && state.AppRecording)
                state.TakeSource = source;
    }

    /// <summary>
    /// The radio this program had last connected to before the current connect
    /// (<see cref="KnownRadioRoster.LastConnectedSerial"/>, read by
    /// <see cref="ApplyChoicesWaitingForAConnect"/> before the connect is
    /// recorded); "" when none ever had, null before any connect of this rig.
    /// The overwrite gate's facts retry a waiting choice against it, so the retry
    /// follows the same rule as the connect.
    /// </summary>
    private string _lastConnectedBeforeThisConnect;

    /// <summary>
    /// The connect has succeeded: a choice made in Settings while no radio had
    /// ever connected is saved to the radio it waits for (#999 round 4, ruled C2
    /// and C3: <see cref="RadioConfig.ApplyPendingWarnBeforeSliceRecordingOverwritten"/>).
    /// Called from the connect and the retried connect, right after each works
    /// and BEFORE <see cref="RecordConnectedRadioForCache"/> records it, so the
    /// radio last connected is still the one before this; and from nowhere that
    /// only discovers a radio. Never throws.
    /// </summary>
    internal void ApplyChoicesWaitingForAConnect(string serial)
    {
        try
        {
            string before = KnownRadioRoster.LastConnectedSerial();
            _lastConnectedBeforeThisConnect = before;
            RadioConfig.ApplyPendingWarnBeforeSliceRecordingOverwritten(serial, before);
        }
        catch (Exception ex)
        {
            Tracing.TraceLine("ApplyChoicesWaitingForAConnect: " + ex.Message, TraceLevel.Warning);
        }
    }

    /// <summary>
    /// The facts <see cref="SliceOverwriteGate"/> decides on, for the slice a
    /// recorder target resolves to now; null when there is no such slice of
    /// ours, so nothing can be overwritten from here.
    /// </summary>
    public SliceOverwriteFacts SliceOverwriteFactsFor(SliceRecorderTarget target)
    {
        var slice = ResolveSliceRecorderTarget(target);
        if (!SliceRecorderTargetIsOurs(slice)) return null;
        string serial = theRadio?.Serial ?? "";
        string letter = LetterOf(slice);
        double? seconds = ReportedSliceRecordingSeconds(slice);
        // A recording is there only when the radio has REPORTED one: play
        // enabled AND a length. FlexLib's PlayEnabled starts true before any
        // status arrives, so on its own it would warn about an empty slice.
        bool has = slice.PlayEnabled && seconds != null;
        if (string.IsNullOrEmpty(serial)) return new(serial, letter, has, seconds, null, true);
        // A choice made in Settings while no radio had ever connected is saved
        // now, if the connect could not save it, by the connect's own rule (this
        // radio is connected: it has a slice of ours). A choice the connect
        // could not save names its radio by now (#999 N2), and goes there.
        if (_lastConnectedBeforeThisConnect is string before)
            RadioConfig.ApplyPendingWarnBeforeSliceRecordingOverwritten(serial, before);
        var config = RadioConfig.LoadForRadio(serial);
        var stamp = config.SliceTakeStamps?.LastOrDefault(s =>
            string.Equals(s.Letter, letter, StringComparison.OrdinalIgnoreCase));
        return new(serial, letter, has, seconds, stamp, config.WarnBeforeSliceRecordingOverwritten);
    }

    /// <summary>The radio's recorded duration, with local timing as fallback.</summary>
    public double? SliceRecordingSeconds(SliceRecorderTarget target)
    {
        var slice = ResolveSliceRecorderTarget(target);
        if (!SliceRecorderTargetIsOurs(slice)) return null;
        var observed = StateFor(slice);
        lock (_sliceRecorders)
        {
            var state = observed;
            if (!StateIsLive(state)) return null;
            if (state.RadioRecordedSeconds is double radioSeconds)
                return slice.PlayEnabled || state.Recording ? radioSeconds : null;
            if (state.RecordStarted is double start)
                return Math.Clamp(SliceRecorderClock() - start, 0, SliceRecordBufferSeconds);
            return slice.PlayEnabled ? state.RecordedSeconds : null;
        }
    }

    /// <summary>Time of this app's take only if this radio still reports its duration.</summary>
    public DateTime? SliceTakeTime(SliceRecorderTarget target)
    {
        var slice = ResolveSliceRecorderTarget(target);
        if (!SliceRecorderTargetIsOurs(slice) || !slice.PlayEnabled) return null;
        string serial = theRadio?.Serial;
        if (string.IsNullOrEmpty(serial)) return null;
        double? seconds = ReportedSliceRecordingSeconds(slice);
        lock (_sliceRecorders)
            if (_sliceRecorders.TryGetValue(slice, out var state) && state.AppTakeAt is DateTime made &&
                seconds is double current && state.AppTakeSeconds is double recorded &&
                Math.Abs(current - recorded) <= 0.1) return made;
        return RadioConfig.LoadForRadio(serial).TrustedSliceTakeTime(LetterOf(slice), seconds);
    }

    private static double? ReportedSliceRecordingSeconds(Slice slice) =>
        double.TryParse(slice.RecordTimeRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) &&
        double.IsFinite(seconds) && seconds > 0 ? Math.Min(seconds, SliceRecordBufferSeconds) : null;

    private void SaveSliceTakeStamp(SliceRecorderState state)
    {
        int generation = state.TakeGeneration;
        string letter = LetterOf(state.Slice);
        string serial = state.Radio.Serial;
        DateTime madeUtc = DateTime.UtcNow;
        double frequency = state.TakeFrequencyMHz;
        string mode = state.TakeMode, source = state.TakeSource;
        _ = Task.Run(async () =>
        {
            // record_time and play-enabled can follow the record=0 status.
            for (int attempt = 0; attempt < 20; attempt++)
            {
                if (state.Retired || state.TakeGeneration != generation || state.Slice.RecordOn) return;
                if (state.Slice.PlayEnabled && ReportedSliceRecordingSeconds(state.Slice) is double seconds)
                {
                    lock (_sliceRecorders)
                    {
                        if (state.Retired || state.TakeGeneration != generation) return;
                        state.AppTakeAt = madeUtc;
                        state.AppTakeSeconds = seconds;
                    }
                    if (!RadioConfig.RecordSliceTake(serial, letter, seconds, madeUtc, frequency, mode, source))
                        Tracing.TraceLine($"Slice {letter} take time not saved for {serial}", TraceLevel.Warning);
                    return;
                }
                await Task.Delay(50).ConfigureAwait(false);
            }
            Tracing.TraceLine($"Slice {letter} take time not saved: radio did not report record_time", TraceLevel.Warning);
        });
    }

    private void NoteRecording(SliceRecorderState state, bool recording)
    {
        state.Recording = recording;
        if (!recording && state.RecordStarted is double start)
        {
            state.RecordedSeconds = Math.Clamp(SliceRecorderClock() - start, 0, SliceRecordBufferSeconds);
            state.RecordStarted = null;
        }
    }

    internal void AttachSliceRecorderStatus(Radio radio)
    {
        if (ReferenceEquals(_sliceRecorderTapRadio, radio)) return;
        _sliceRecorderTapRadio = radio;
        lock (_sliceRecorders) _sliceRecordTimeLogged.Clear();
        AnnounceVoxPauseAfterReconnect(radio);
        // Slice.RecordTimeRaw is parsed from normal status by the JJFlex FlexLib
        // patch. Recorder observation never enables telnet tracing.
    }

    private void ObserveSliceRecorderStatus(Radio radio, Slice slice)
    {
        string raw = slice.RecordTimeRaw;
        if (raw == null) return;
        lock (_sliceRecorders)
        {
            using var nothingWaitsOnTheLog = Tracing.DeferLinesOnThisThread();
            if (!ReferenceEquals(_sliceRecorderTapRadio, radio)) return;
            if (!_sliceRecordTimeLogged.TryGetValue(slice.Index, out string previous) || previous != raw)
            {
                _sliceRecordTimeLogged[slice.Index] = raw;
                Tracing.TraceLine($"Slice {slice.Index} record_time={raw}", TraceLevel.Info);
            }
            double? seconds = double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
                double.IsFinite(parsed) && parsed >= 0 ? Math.Min(parsed, SliceRecordBufferSeconds) : null;
            foreach (var state in _sliceRecorders.Values)
                if (ReferenceEquals(state.Radio, radio) && ReferenceEquals(state.Slice, slice))
                    state.RadioRecordedSeconds = seconds;
        }
    }

    /// <summary>Raised with the slice letter when a recording is ten seconds from the buffer's cap.</summary>
    public event Action<string> SliceRecordingNearlyFull;

    // ── Resolving a target ──────────────────────────────────────────────

    private Slice ResolveSliceRecorderTarget(SliceRecorderTarget target)
    {
        var radio = theRadio;
        if (radio == null) return null;
        if (target.IsTransmitSlice) return radio.TransmitSlice;
        if (target.IsLoopbackEars && _loopbackArranged && _lbResources?.Slice != null) return _lbResources.Slice;
        if (target.IsActiveSlice || target.IsLoopbackEars) return radio.ActiveSlice;
        return SliceByLetter(target.NamedLetter);
    }

    /// <summary>
    /// Our slice with this letter. The radio's own letter wins; the index
    /// arithmetic <see cref="LetterToVFO"/> uses is the fallback for a slice
    /// whose letter has not been reported yet.
    /// </summary>
    private Slice SliceByLetter(char letter)
    {
        string wanted = letter.ToString();
        lock (mySlices)
        {
            var named = mySlices.FirstOrDefault(s => string.Equals(s.Letter, wanted, StringComparison.OrdinalIgnoreCase));
            if (named != null) return named;
        }
        int vfo = LetterToVFO(letter);
        return vfo < 0 ? null : VFOToSlice(vfo);
    }

    private bool SliceRecorderTargetIsOurs(Slice slice) => slice != null && theRadio != null && theRadio.Connected &&
        slice.ClientHandle == theRadio.ClientHandle && theRadio.SliceList.Contains(slice) && mySlices.Contains(slice);

    private static string LetterOf(Slice slice) =>
        string.IsNullOrEmpty(slice?.Letter) ? ((char)('A' + Math.Max(0, slice?.Index ?? 0))).ToString() : slice.Letter;

    private static string Say(string key, string letter) => Lexicon.Get(key, ("letter", letter));

    private static RecorderOutcome Outcome(bool success, string key, string letter, bool already = false)
    {
        string message = Say(key, letter);
        if (success && ScreenReaderOutput.CurrentVerbosity != VerbosityLevel.Chatty)
            message = key switch
            {
                "audio.recorder.recording" => $"{letter} recording",
                "audio.recorder.playing" => $"{letter} playing",
                "audio.recorder.recording_stopped" or "audio.recorder.playing_stopped" => $"{letter} stopped",
                _ => message
            };
        var cue = key switch
        {
            "audio.recorder.recording" => RecorderCue.Start,
            "audio.recorder.recording_stopped" => RecorderCue.Stop,
            "audio.recorder.playing" => RecorderCue.PlayStart,
            "audio.recorder.playing_stopped" => RecorderCue.PlayStop,
            _ => RecorderCue.None
        };
        return new(success, message, Speech.SpeechSubject.SliceRecorder(letter), already, cue);
    }

    private static RecorderOutcome UnconfirmedPlayStop(string letter, bool onAir)
    {
        var outcome = Outcome(false, "audio.recorder.play_stop_unconfirmed", letter);
        return onAir ? outcome : outcome with
        {
            Message = outcome.Message + " VOX remains off until playback stops."
        };
    }

    /// <summary>The letters of this app's own slices on the connected radio (#999: Play takes lists their recordings).</summary>
    public IReadOnlyList<string> SliceRecorderLetters()
    {
        if (theRadio == null || !theRadio.Connected) return Array.Empty<string>();
        lock (mySlices) return mySlices.Where(SliceRecorderTargetIsOurs).Select(LetterOf).Distinct().ToList();
    }

    /// <summary>The letter of the slice this target resolves to now, or empty when none does.</summary>
    public string SliceRecorderLetter(SliceRecorderTarget target)
    {
        var slice = ResolveSliceRecorderTarget(target);
        return slice == null ? "" : LetterOf(slice);
    }

    /// <summary>True while the target slice is recording, as far as this app or the radio knows.</summary>
    public bool IsSliceRecording(SliceRecorderTarget target)
    {
        var slice = ResolveSliceRecorderTarget(target);
        if (!SliceRecorderTargetIsOurs(slice)) return false;
        lock (_sliceRecorders)
            if (_sliceRecorders.TryGetValue(slice, out var state) && StateIsLive(state)) return state.Recording || slice.RecordOn;
        return slice.RecordOn;
    }

    /// <summary>True while the target slice is playing its recording.</summary>
    public bool IsSlicePlaying(SliceRecorderTarget target)
    {
        var slice = ResolveSliceRecorderTarget(target);
        if (!SliceRecorderTargetIsOurs(slice)) return false;
        lock (_sliceRecorders)
            if (_sliceRecorders.TryGetValue(slice, out var state) && StateIsLive(state)) return state.Playing;
        return slice.PlayOn;
    }

    /// <summary>
    /// True when the target slice's last playback has ended because the radio
    /// reported it finished, with no stop asked for by this app, from any door,
    /// since it started (#999, repair round 1). A stop sent by another client is
    /// not visible here; the length check beside this catches what it can.
    /// </summary>
    public bool SlicePlaybackEndedOnItsOwn(SliceRecorderTarget target)
    {
        var slice = ResolveSliceRecorderTarget(target);
        if (!SliceRecorderTargetIsOurs(slice)) return false;
        lock (_sliceRecorders)
            return _sliceRecorders.TryGetValue(slice, out var state) && StateIsLive(state) && state.PlayStartedOnce
                && !state.PlayStopCommanded && !state.Playing && !slice.PlayOn;
    }

    /// <summary>True when the radio reports a playable recording on the target slice.</summary>
    public bool SliceHasRecording(SliceRecorderTarget target)
    {
        var slice = ResolveSliceRecorderTarget(target);
        return SliceRecorderTargetIsOurs(slice) && slice.PlayEnabled;
    }

    // ── Wire ────────────────────────────────────────────────────────────

    private bool StateIsLive(SliceRecorderState state) => !state.Retired && state.Radio != null &&
        ReferenceEquals(theRadio, state.Radio) && state.Radio.Connected &&
        ReferenceEquals(state.Connection, state.Radio.CurrentCommandConnection) &&
        state.Connection?.State == CommandConnectionState.Connected;

    private SliceRecorderState StateFor(Slice slice)
    {
        lock (_sliceRecorders)
        {
            using var nothingWaitsOnTheLog = Tracing.DeferLinesOnThisThread();
            // A state left over from an earlier connection describes a radio
            // that is gone; nothing it says about recording is true any more.
            foreach (var stale in _sliceRecorders.Where(p => !StateIsLive(p.Value)).Select(p => p.Key).ToList())
                DropStateLocked(stale);
            if (!_sliceRecorders.TryGetValue(slice, out var state))
            {
                state = new SliceRecorderState
                {
                    Slice = slice, Radio = theRadio, Connection = theRadio?.CurrentCommandConnection,
                };
                state.Status = (_, args) => OnRecorderSliceStatus(state, args.PropertyName);
                slice.PropertyChanged += state.Status;
                state.RadioStatus = (_, args) =>
                {
                    if (args.PropertyName is nameof(Radio.TXClientHandle) or nameof(Radio.TransmitSlice) or
                        nameof(Radio.SimpleVOXEnable) or nameof(Radio.CWBreakIn) or nameof(Radio.Connected) or nameof(Radio.SliceList))
                    {
                        if (state.Intent != null && !PlaybackIntentIsCurrent(state.Intent)) CancelSlicePlayback();
                    }
                    // Only this playback, and only one pressed under tune, ends
                    // with the tune: no transmit edge comes if the radio stays
                    // keyed, so this is the one place that sees it (#860).
                    if (args.PropertyName is nameof(Radio.TXTune) or nameof(Radio.ATUTuneStatus)
                        && state.Intent is { UnderTune: true } underTune && !TuningNow)
                        _ = StopPlayingForTransmitAsync(state, long.MaxValue, underTune);
                };
                state.Radio.PropertyChanged += state.RadioStatus;
                state.Removed = removed =>
                {
                    if (!ReferenceEquals(removed, slice)) return;
                    // FlexLib raises this event while holding its slice-list
                    // lock during disconnect. Retire now so queries and the
                    // warning cannot use the removed slice. Do the cleanup
                    // after the event returns; it must not wait for our lock.
                    state.Retired = true;
                    ObserveSlicePlayback(state, false, "slice-retired");
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        using var nothingWaitsOnTheLog = Tracing.DeferLinesOnThisThread();
                        lock (_sliceRecorders)
                            if (_sliceRecorders.TryGetValue(slice, out var current) && ReferenceEquals(current, state))
                                DropStateLocked(slice);
                    });
                };
                state.Radio.SliceRemoved += state.Removed;
                _sliceRecorders[slice] = state;
                PublishSliceRecorderListLocked();
                ObserveSliceRecorderStatus(state.Radio, slice);
            }
            return state;
        }
    }

    private void DropStateLocked(Slice slice)
    {
        if (!_sliceRecorders.TryGetValue(slice, out var state)) return;
        state.Retired = true;
        state.Recording = state.Playing = false;
        state.CapWarning?.Dispose();
        state.CapWarning = null;
        if (state.Status != null) slice.PropertyChanged -= state.Status;
        state.Status = null;
        if (state.Removed != null) state.Radio.SliceRemoved -= state.Removed;
        if (state.RadioStatus != null) state.Radio.PropertyChanged -= state.RadioStatus;
        state.RadioStatus = null;
        state.Intent = null;
        ReleasePlaybackVox(state);
        state.Removed = null;
        state.Owner = null;
        _sliceRecorders.Remove(slice);
        PublishSliceRecorderListLocked();
    }

    /// <summary>Republish <see cref="_sliceRecorderList"/>; called with _sliceRecorders held, after each add or remove.</summary>
    private void PublishSliceRecorderListLocked() => _sliceRecorderList = _sliceRecorders.Values.ToArray();

    private void OnRecorderSliceStatus(SliceRecorderState state, string property)
    {
        if (property == nameof(Slice.RecordTimeRaw))
            ObserveSliceRecorderStatus(state.Radio, state.Slice);
        // The doors poll the queries above (Home at its 100 ms poll, the
        // Workshop on its meter tick, the menu when it opens), so there is no
        // change event to raise; a hook nobody wires is a defect class here.
        RecorderOutcome finished = null;
        lock (_sliceRecorders)
        {
            using var nothingWaitsOnTheLog = Tracing.DeferLinesOnThisThread();
            // The radio finished the buffer on its own, or something else
            // stopped it: our state follows the radio's.
            if (state.Retired) return;
            if (property == nameof(Slice.RecordOn) && state.Slice.RecordOn && !state.Recording)
            {
                state.RecordedSeconds = null;
                state.RecordStarted = null;
                state.Recording = true;
            }
            if (property == nameof(Slice.PlayOn))
            {
                bool wasPlaying = state.Playing;
                state.Playing = state.Slice.PlayOn;
                if (!state.Playing)
                {
                    state.Intent = null;
                    ReleasePlaybackVox(state);
                    if (wasPlaying && !state.PlayStopRequested && StateIsLive(state))
                        finished = Outcome(true, "audio.recorder.playing_stopped", LetterOf(state.Slice));
                }
            }
            if (property == nameof(Slice.RecordOn) && !state.Slice.RecordOn && state.Recording)
            {
                NoteRecording(state, false);
                if (state.AppRecording) { state.AppRecording = false; SaveSliceTakeStamp(state); }
                state.CapWarning?.Dispose();
                state.CapWarning = null;
            }
        }
        // Outside the lock: a subscriber (a playback take's capture) must never
        // run disk work or wait under _sliceRecorders.
        if (property == nameof(Slice.PlayOn) && !state.Retired)
            ObserveSlicePlayback(state, state.Slice.PlayOn, "radio-status");
        if (finished != null)
            try { SlicePlaybackFinished?.Invoke(finished); }
            catch (Exception ex) { Tracing.TraceLine("Slice playback finished output: " + ex.Message, TraceLevel.Warning); }
    }

    // ── Raw playback edges (Unified takes, design section 5) ──
    //
    // IsSlicePlaying is NOT a radio report: StartPlayLockedAsync sets Playing
    // before the command goes out. A playback take's capture starts and ends
    // on what the radio REPORTED, so it subscribes here, before asking for the
    // playback, and every edge carries its monotonic arrival time. Every edge
    // is also traced, because the bench measurement of where the playback's
    // audio really starts and ends (LAN and SmartLink) reads these lines
    // against the audio packets' own timestamps.

    private long _slicePlaybackObservationOrdinal;

    /// <summary>
    /// Every raw PlayOn edge the radio reports for one of our slices, and a
    /// stop when the slice is retired. Raised outside the recorder lock.
    /// </summary>
    public event Action<SlicePlaybackObservation> SlicePlaybackObserved;

    private void ObserveSlicePlayback(SliceRecorderState state, bool playing, string cause)
    {
        var observation = new SlicePlaybackObservation(state.Slice.Index, LetterOf(state.Slice), playing,
            Stopwatch.GetTimestamp(), Interlocked.Increment(ref _slicePlaybackObservationOrdinal), cause,
            state.Connection?.Id.ToString() ?? "");
        Tracing.TraceLine(string.Create(CultureInfo.InvariantCulture,
            $"SlicePlaybackEdge: slice={observation.SliceLetter} index={observation.SliceIndex} playOn={(playing ? 1 : 0)} arrivalTicks={observation.ArrivalTicks} tickFrequency={Stopwatch.Frequency} ordinal={observation.Ordinal} cause={cause}"),
            TraceLevel.Info);
        try { SlicePlaybackObserved?.Invoke(observation); }
        catch (Exception ex) { Tracing.TraceLine("Slice playback observation output: " + ex.Message, TraceLevel.Warning); }
    }

    /// <summary>The slice index a recorder target resolves to right now, or null.</summary>
    public int? SliceIndexFor(SliceRecorderTarget target) => ResolveSliceRecorderTarget(target)?.Index;

    private async Task<bool> SliceRecorderCommandAsync(SliceRecorderState state, string property, bool enabled)
    {
        var slice = state.Slice;
        string command = $"slice set {slice.Index} {property}={(enabled ? 1 : 0)}";
        var radio = state.Radio;
        var connection = state.Connection;
        var reply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var statusSeen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Slice raises these properties from its normal status parser. Using
        // them avoids FlexLib's telnet trace, which can throw on a concurrent
        // space-less command and retains every traced line indefinitely.
        bool sentCommand = false;
        bool? reported = null;
        PropertyChangedEventHandler onStatus = (_, args) =>
        {
            if (property == "record" && args.PropertyName != nameof(Slice.RecordOn)) return;
            if (property == "play" && args.PropertyName is not (nameof(Slice.PlayOn) or nameof(Slice.PlayEnabled))) return;
            bool value = property == "record" ? slice.RecordOn : slice.PlayOn;
            if (property == "play" && !slice.PlayEnabled) value = false;
            if (args.PropertyName == nameof(Slice.PlayEnabled) && value != enabled) return;
            lock (_sliceRecorders)
            {
                if (!sentCommand || !StateIsLive(state)) return;
                reported = value;
                if (property == "record") NoteRecording(state, reported.Value);
                else state.Playing = reported.Value;
                statusSeen.TrySetResult(true);
            }
        };
        slice.PropertyChanged += onStatus;
        try
        {
            await IqQueue(() =>
            {
                bool toAir = property == "play" && enabled && state.Intent?.OnAir == true;
                string CheckRefusal()
                {
                    if (!CheckOwnsAudio()) return null;
                    state.PlayRefusedForCheck = true;
                    return "check owns the carrier";
                }
                if (toAir && CheckRefusal() != null) throw new InvalidOperationException("slice-play-refused");
                if (!StateIsLive(state) || !ReferenceEquals(radio, theRadio) || !ReferenceEquals(connection, radio.CurrentCommandConnection) ||
                    (property == "play" && enabled && (!PlaybackIntentIsCurrent(state.Intent) || !slice.PlayEnabled)))
                    throw new InvalidOperationException("slice-recorder-connection-or-state-changed");
                // The last read before record=1 leaves (#860): a tune queued
                // ahead of this command reaches the radio first. Nothing has
                // gone out, so there is nothing for the caller to put back.
                if (property == "record" && enabled && TuningNow)
                {
                    state.RecordRefusedUnderTune = true;
                    throw new InvalidOperationException("slice-recorder-tune-up");
                }
                lock (_sliceRecorders)
                {
                    sentCommand = true;
                    if (property == "record" && enabled)
                    {
                        state.RecordedSeconds = null;
                        state.RadioRecordedSeconds = null;
                        state.RecordStarted = SliceRecorderClock();
                    }
                }
                int sent = 0;
                string Send()
                {
                    sent = radio.SendReplyCommand((sequence, code, text) =>
                    {
                        Tracing.TraceLine($"Slice recorder reply: sequence={sequence} code={code:X8} text={text} command={command}", TraceLevel.Info);
                        reply.TrySetResult(code == 0);
                    }, command);
                    return null;
                }
                if (toAir)
                {
                    if (StepOnPinnedTarget(radio, connection, Send, atTheBytes: CheckRefusal) != null)
                        throw new InvalidOperationException("slice-play-refused");
                }
                else Send();
                Tracing.TraceLine($"Slice recorder sent: sequence={sent} command={command}", TraceLevel.Info);
            }).ConfigureAwait(false);
            using var timeout = new CancellationTokenSource(SliceRecorderConfirmationWait);
            if (!await reply.Task.WaitAsync(timeout.Token).ConfigureAwait(false)) return false;
            await statusSeen.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            lock (_sliceRecorders) return StateIsLive(state) && reported == enabled;
        }
        catch (OperationCanceledException)
        {
            Tracing.TraceLine($"Slice recorder reply/status timeout: {command}", TraceLevel.Warning);
            return false;
        }
        finally { slice.PropertyChanged -= onStatus; }
    }

    private async Task<bool> SendSafelyAsync(SliceRecorderState state, string property, bool enabled)
    {
        if (property == "play" && !enabled) { state.PlayStopRequested = true; state.PlayStopCommanded = true; }
        try { return await SliceRecorderCommandAsync(state, property, enabled).ConfigureAwait(false); }
        catch (Exception ex)
        {
            Tracing.TraceLine($"Slice recorder {property}={(enabled ? 1 : 0)}: {ex.Message}", TraceLevel.Warning);
            return false;
        }
        finally { if (property == "play" && !enabled) state.PlayStopRequested = false; }
    }

    // ── The two-minute warning ──────────────────────────────────────────

    private async Task<bool> StopAndReportAsync(SliceRecorderState state, string property)
    {
        bool stopped = await SendSafelyAsync(state, property, false).ConfigureAwait(false);
        if (!stopped && !state.Retired)
        {
            string letter = LetterOf(state.Slice);
            RecorderStopFailureOutput(Outcome(false, property == "record" ? "audio.recorder.record_stop_unconfirmed" :
                "audio.recorder.play_stop_unconfirmed", letter));
        }
        return stopped;
    }

    private async Task<RecorderOutcome> WithRecorderAsync(SliceRecorderTarget target,
        Func<SliceRecorderState, Task<RecorderOutcome>> action)
    {
        var slice = ResolveSliceRecorderTarget(target);
        if (!SliceRecorderTargetIsOurs(slice)) return Unreachable(target, slice);
        var state = StateFor(slice);
        await state.Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!StateIsLive(state)) return Unreachable(target, null);
            return await action(state).ConfigureAwait(false);
        }
        finally { state.Gate.Release(); }
    }

    private void ArmCapWarning(SliceRecorderState state)
    {
        state.CapWarning?.Dispose();
        string letter = LetterOf(state.Slice);
        state.CapWarning = new Timer(_ =>
        {
            lock (_sliceRecorders)
            {
                if (!state.Recording || !_sliceRecorders.TryGetValue(state.Slice, out var current) || !ReferenceEquals(current, state)) return;
            }
            // A recording on a radio that has since disconnected is not
            // ten seconds from anything this operator can act on.
            if (!StateIsLive(state)) return;
            Tracing.TraceLine($"Slice recorder: slice {letter} is ten seconds from the {SliceRecordBufferSeconds}-second buffer cap", TraceLevel.Info);
            // DRAFT PROSE (#787): awaiting Noel
            ScreenReaderOutput.Speak(Say("audio.recorder.nearly_full", letter), Speech.SpeechIntent.Queue,
                VerbosityLevel.Terse, subject: Speech.SpeechSubject.SliceRecorder(letter));
            try { SliceRecordingNearlyFull?.Invoke(letter); }
            catch (Exception ex) { Tracing.TraceLine("SliceRecordingNearlyFull handler: " + ex, TraceLevel.Warning); }
        }, null, SliceRecordWarningAfter, Timeout.InfiniteTimeSpan);
    }

    // ── Keying stops playback ───────────────────────────────────────────

    private void EnsureKeyedWatch()
    {
        if (_sliceRecorderKeyed != null) return;
        _sliceRecorderKeyed = (_, keyed) =>
        {
            CancelSlicePlayback();
        };
        TransmitChange += _sliceRecorderKeyed;
    }

    /// <param name="only">
    /// The one playback this stop is for, when it is not for a generation. A
    /// tune ending moves no generation, so a newer playback on the same key
    /// carries the same number as the old one, and only the object tells them
    /// apart (#860).
    /// </param>
    private async Task StopPlayingForTransmitAsync(SliceRecorderState state, long generation, PlaybackIntent only = null)
    {
        await state.Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (only != null && !ReferenceEquals(state.Intent, only)) return;
            // A delayed stop belongs to the invalidated press, not to a new
            // press admitted after that edge or safety cut.
            if (state.Intent?.Generation >= generation) return;
            // With the gate free this also runs on the dropping thread before
            // its unkey, so whatever the stop still held is given back off it:
            // a monitor's put-back and a VOX release can each write a trace.
            if (!state.Playing && !state.Slice.PlayOn) { state.Intent = null; ReleasePlaybackVoxOffThisThread(state); return; }
            // Deferred, stamped when queued. With the recorder's gate free this
            // runs on the caller's thread before its first real wait, and the
            // emergency drop calls it before it asks the radio to unkey, so a
            // stalled trace listener or disk here would hold the carrier up.
            Tracing.TraceLineDeferred($"Slice recorder: playback intent ended, stopping slice {LetterOf(state.Slice)}", TraceLevel.Info);
            if (await StopAndReportAsync(state, "play").ConfigureAwait(false))
            {
                state.Playing = false;
                state.Intent = null;
                ReleasePlaybackVox(state);
            }
        }
        finally { state.Gate.Release(); }
    }

    // ── Record ──────────────────────────────────────────────────────────

    /// <summary>Start recording on the target slice, or say why not.</summary>
    public Task<RecorderOutcome> StartSliceRecordAsync(SliceRecorderTarget target, object owner = null) =>
        WithRecorderAsync(target, state => StartRecordLockedAsync(state, target, owner));

    /// <summary>Stop recording on the target slice, whoever started it.</summary>
    public Task<RecorderOutcome> StopSliceRecordAsync(SliceRecorderTarget target, object owner = null) =>
        WithRecorderAsync(target, state => StopRecordLockedAsync(state, target, owner));

    /// <summary>Record on the target slice, or stop the recording it is making.</summary>
    public Task<RecorderOutcome> ToggleSliceRecordAsync(SliceRecorderTarget target, object owner = null) =>
        WithRecorderAsync(target, state => (state.Recording || state.Slice.RecordOn) ? StopRecordLockedAsync(state, target, owner) : StartRecordLockedAsync(state, target, owner));

    private RecorderOutcome Unreachable(SliceRecorderTarget target, Slice slice)
    {
        if (theRadio == null || !theRadio.Connected)
            return new(false, Lexicon.Get("audio.no_radio_connected"), Speech.SpeechSubject.SliceRecorder(""));
        if (target.NamedLetter != '\0' && slice == null)
            return Outcome(false, "audio.recorder.not_your_slice", target.NamedLetter.ToString());
        if (slice != null && !SliceRecorderTargetIsOurs(slice))
            return Outcome(false, "audio.recorder.not_your_slice", LetterOf(slice));
        return new(false, Lexicon.Get("audio.recorder.no_slice"), Speech.SpeechSubject.SliceRecorder(""));
    }

    private async Task<RecorderOutcome> StartRecordLockedAsync(SliceRecorderState state, SliceRecorderTarget target, object owner = null)
    {
        var slice = state.Slice;
        if (!SliceRecorderTargetIsOurs(slice)) return Unreachable(target, slice);
        string letter = LetterOf(slice);
        if (state.Recording || slice.RecordOn)
        {
            // Never blind-toggle a recorder that is already running: a re-arm
            // could otherwise overwrite the take the operator is making.
            return Outcome(true, "audio.recorder.already_recording", letter, already: true);
        }
        if (state.Playing || slice.PlayOn)
        {
            if (!await SendSafelyAsync(state, "play", false).ConfigureAwait(false))
                return Outcome(false, "audio.recorder.play_stop_unconfirmed", letter);
            state.Playing = false;
        }
        state.Owner = owner;
        state.Recording = true;
        bool started = await SendSafelyAsync(state, "record", true).ConfigureAwait(false);
        if (state.RecordRefusedUnderTune)
        {
            state.RecordRefusedUnderTune = false;
            state.Recording = false;
            return TuneRefusedRecording();
        }
        // A lost start reply leaves the radio's state unknown, so a
        // compensating stop is sent even though the start was not confirmed.
        if (!started)
        {
            if (!await SendSafelyAsync(state, "record", false).ConfigureAwait(false))
                return Outcome(false, "audio.recorder.record_stop_unconfirmed", letter);
            state.Recording = false;
            return Outcome(false, "audio.recorder.record_unconfirmed", letter);
        }
        state.TakeGeneration++;
        state.AppRecording = true;
        state.AppTakeAt = null;
        state.AppTakeSeconds = null;
        // #999: where and how it was made. Every door is the operator's own
        // recording; Check your audio says otherwise once its recorder is armed
        // (MarkSliceTakeSource).
        state.TakeFrequencyMHz = double.IsFinite(slice.Freq) ? slice.Freq : 0;
        state.TakeMode = slice.DemodMode ?? "";
        state.TakeSource = SliceTakeSource.F11;
        lock (_sliceRecorders)
            if (StateIsLive(state)) ArmCapWarning(state);
        // DRAFT PROSE (#787): awaiting Noel
        bool ears = target.IsLoopbackEars && _loopbackArranged && ReferenceEquals(slice, _lbResources?.Slice);
        return Outcome(true, ears ? "audio.recorder.recording_loopback" : "audio.recorder.recording", letter);
    }

    // DRAFT PROSE (#860): awaiting Noel.
    private static RecorderOutcome TuneRefusedRecording() => new(false, Lexicon.Get("audio.tune.turn_off_first"),
        Speech.SpeechSubject.TuneRefused, Cue: RecorderCue.TuneRefused);

    private async Task<RecorderOutcome> StopRecordLockedAsync(SliceRecorderState state, SliceRecorderTarget target, object owner = null)
    {
        var slice = state.Slice;
        if (!SliceRecorderTargetIsOurs(slice)) return Unreachable(target, slice);
        string letter = LetterOf(slice);
        if (!state.Recording && !slice.RecordOn)
            return Outcome(true, "audio.recorder.recording_stopped", letter, already: true);
        if (!await SendSafelyAsync(state, "record", false).ConfigureAwait(false))
            return Outcome(false, "audio.recorder.record_stop_unconfirmed", letter);
        if (state.AppRecording) { state.AppRecording = false; SaveSliceTakeStamp(state); }
        state.Recording = false;
        state.CapWarning?.Dispose();
        state.CapWarning = null;
        return Outcome(true, "audio.recorder.recording_stopped", letter);
    }

    // ── Play ────────────────────────────────────────────────────────────

    /// <summary>Play locally or into the existing transmission, as chosen at the press. Never requests keying.</summary>
    public Task<RecorderOutcome> StartSlicePlayAsync(SliceRecorderTarget target, object owner = null)
    {
        var intent = CapturePlaybackIntent();
        return WithRecorderAsync(target, state => StartPlayLockedAsync(state, target, intent, owner));
    }

    /// <summary>Stop the target slice's playback.</summary>
    public Task<RecorderOutcome> StopSlicePlayAsync(SliceRecorderTarget target, object owner = null) =>
        WithRecorderAsync(target, state => StopPlayLockedAsync(state, target, owner));

    /// <summary>Play the target slice's recording, or stop the playback running on it.</summary>
    public Task<RecorderOutcome> ToggleSlicePlayAsync(SliceRecorderTarget target, object owner = null)
    {
        var intent = CapturePlaybackIntent();
        return WithRecorderAsync(target, state => (state.Playing || state.Slice.PlayOn) ? StopPlayLockedAsync(state, target, owner) : StartPlayLockedAsync(state, target, intent, owner));
    }

    /// <summary>
    /// Play the target slice's recording to the LISTENER only, never into a
    /// transmission (#999, repair round 1): Play takes' Play and the slice
    /// recording backup. Additive beside <see cref="StartSlicePlayAsync"/>, whose
    /// callers are unchanged.
    /// </summary>
    /// <remarks>
    /// Refused at the press while the radio reports transmit, a hardware key or a
    /// tune. Otherwise the intent is fixed as LOCAL at the press, so a key that
    /// starts afterwards cannot turn it into a send:
    /// <see cref="PlaybackIntentIsCurrent"/> refuses a local intent while keyed,
    /// and is read again on the radio queue just before <c>play=1</c> leaves, and
    /// a transmit edge during the playback stops it, as for every local listen.
    /// </remarks>
    public Task<RecorderOutcome> StartSliceListenAsync(SliceRecorderTarget target, object owner = null)
    {
        var intent = ListenIntent();
        if (ListenRefused(intent)) return Task.FromResult(ListenRefusedWhileTransmitting(target));
        return WithRecorderAsync(target, state => StartPlayLockedAsync(state, target, intent, owner));
    }

    /// <summary>A local-only intent, fixed at the press, re-checked at the play command (repair round 2).</summary>
    private PlaybackIntent ListenIntent() => CapturePlaybackIntent() with { ListenOnly = true };

    /// <summary>The admission conditions a listen is refused on, at the press and again where the command leaves.</summary>
    private bool ListenRefused(PlaybackIntent intent) => intent.OnAir || intent.UnderTune || RadioInterlockReportsTransmit;

    /// <summary>
    /// <see cref="StartSliceListenAsync"/>, or stop the playback running on the
    /// slice. Stopping is always allowed, keyed or not.
    /// </summary>
    /// <remarks>
    /// Start or stop is decided INSIDE the recorder's gate, as
    /// <see cref="ToggleSlicePlayAsync"/> decides (repair round 2): a second press
    /// while the first is still arming waits for it, then stops it. The local-only
    /// intent is still fixed at the press. A press refused while transmitting is
    /// answered at once when nothing is playing, since a refusal starts nothing.
    /// </remarks>
    public Task<RecorderOutcome> ToggleSliceListenAsync(SliceRecorderTarget target, object owner = null)
    {
        var intent = ListenIntent();
        if (ListenRefused(intent) && !IsSlicePlaying(target)) return Task.FromResult(ListenRefusedWhileTransmitting(target));
        return WithRecorderAsync(target, state => (state.Playing || state.Slice.PlayOn)
            ? StopPlayLockedAsync(state, target, owner)
            : ListenRefused(intent) ? Task.FromResult(ListenRefusedWhileTransmitting(target))
            : StartPlayLockedAsync(state, target, intent, owner));
    }

    // PLACEHOLDER: Codex writes (#999).
    private RecorderOutcome ListenRefusedWhileTransmitting(SliceRecorderTarget target)
    {
        string letter = SliceRecorderLetter(target);
        return new(false, Lexicon.Get("audio.recorder.listen_refused_transmitting", ("letter", letter)),
            Speech.SpeechSubject.SliceRecorder(letter));
    }

    private void ReleasePlaybackVox(SliceRecorderState state)
    {
        // The on-air playback's transmit monitor goes with it. Its put-back is
        // a queued radio write, so this is safe under the dictionary lock.
        // The VOX pause is given back even when the monitor's put-back throws
        // (#1470, repair round 5): a throw there must not keep VOX paused.
        try { Interlocked.Exchange(ref state.PlaybackMonitor, null)?.Dispose(); }
        finally
        {
            var lease = Interlocked.Exchange(ref state.PlaybackVoxLease, null);
            if (lease != null)
            {
                // FlexLib status and slice retirement hold _sliceRecorders. A release
                // takes the VOX owner's gate, whose queued write can synchronously
                // re-enter slice status. Dispose after the dictionary lock is gone.
                if (System.Threading.Monitor.IsEntered(_sliceRecorders))
                    _ = Task.Run(() => ReleaseVoxWhenReceive(lease, playbackTail: true));
                else ReleaseVoxWhenReceive(lease, playbackTail: true);
            }
        }
    }

    /// <summary>
    /// <see cref="ReleasePlaybackVox"/> for a caller that must not wait: the
    /// monitor and the lease are taken from the state here, so nobody else
    /// gives them back twice, and given back on the thread pool. The monitor's
    /// put-back and the VOX release can each write a trace line, and this is
    /// reached on the emergency drop's own thread before it asks the radio to
    /// unkey (#1470, repair round 3).
    /// </summary>
    private void ReleasePlaybackVoxOffThisThread(SliceRecorderState state)
    {
        var monitor = Interlocked.Exchange(ref state.PlaybackMonitor, null);
        var lease = Interlocked.Exchange(ref state.PlaybackVoxLease, null);
        if (monitor == null && lease == null) return;
        _ = Task.Run(() =>
        {
            // The lease is given back even when the monitor's put-back throws
            // (#1470, repair round 5): a throw there, a throwing trace listener
            // included, must not keep VOX paused for good.
            try { monitor?.Dispose(); }
            catch (Exception ex)
            {
                Tracing.TraceLineDeferred("SliceRecorder: a stopped playback's transmit monitor could not be given back: "
                    + ex.Message, TraceLevel.Warning);
            }
            finally
            {
                if (lease != null) ReleaseVoxWhenReceive(lease, playbackTail: true);
            }
        });
    }

    private async Task<RecorderOutcome> StartPlayLockedAsync(SliceRecorderState state, SliceRecorderTarget target, PlaybackIntent intent, object owner = null)
    {
        var slice = state.Slice;
        if (!SliceRecorderTargetIsOurs(slice)) return Unreachable(target, slice);
        string letter = LetterOf(slice);
        if (intent?.OnAir == true && CheckOwnsAudio())
            return new RecorderOutcome(false, CheckHoldsTransmitterRefusal, Speech.SpeechSubject.TransmitKeyRefused);
        if (!PlaybackIntentIsCurrent(intent, requireLocalVoxOff: false))
            return Outcome(false, "audio.recorder.play_intent_changed", letter);
        if (state.Playing && slice.PlayOn) return Outcome(true, "audio.recorder.playing", letter, already: true);
        VoxPauseOwner.Lease lease = null;
        try
        {
            if (!intent.OnAir)
            {
                var setting = intent.Radio.TransmitSlice?.DemodMode == "CW"
                    ? VoxSetting.CwBreakIn : VoxSetting.SimpleVox;
                bool needsOffReport = !LocalPlaybackVoxOff(intent.Radio);
                lease = VoxPauses.Acquire(setting);
                if (lease == null) return Outcome(false, "audio.recorder.play_vox_unconfirmed", letter);
                if (needsOffReport)
                {
                    // The owner queues its write. A barrier on the same queue
                    // makes its reply task visible before this waiter reads it.
                    await IqQueue(() => { }).ConfigureAwait(false);
                    var offReply = LastVoxWriteReply(setting, intent.Radio, on: false);
                    try
                    {
                        if (!await offReply.WaitAsync(SliceVoxOffWait).ConfigureAwait(false))
                            return Outcome(false, "audio.recorder.play_vox_unconfirmed", letter);
                    }
                    catch (TimeoutException)
                    {
                        return Outcome(false, "audio.recorder.play_vox_unconfirmed", letter);
                    }
                }
                if (!PlaybackIntentIsCurrent(intent, requireLocalVoxOff: false))
                    return Outcome(false, "audio.recorder.play_intent_changed", letter);
                if (!LocalPlaybackVoxOff(intent.Radio))
                    return Outcome(false, "audio.recorder.play_vox_unconfirmed", letter);
            }
            if (state.Recording || slice.RecordOn)
            {
                // "Record that, now play it back": stop the recording first.
                if (!await SendSafelyAsync(state, "record", false).ConfigureAwait(false))
                    return Outcome(false, "audio.recorder.record_stop_unconfirmed", letter);
                if (state.AppRecording) { state.AppRecording = false; SaveSliceTakeStamp(state); }
                state.Recording = false;
                state.CapWarning?.Dispose();
                state.CapWarning = null;
                var until = DateTime.UtcNow + SlicePlayableWait;
                while (!slice.PlayEnabled && DateTime.UtcNow < until) await Task.Delay(50).ConfigureAwait(false);
            }
            if (!slice.PlayEnabled) return Outcome(false, "audio.recorder.nothing_to_play", letter);
            if (!PlaybackIntentIsCurrent(intent)) return Outcome(false, "audio.recorder.play_intent_changed", letter);
            EnsureKeyedWatch();
            state.Owner = owner;
            state.Intent = intent;
            state.Playing = true;
            state.PlaybackVoxLease = lease;
            // On the air, the operator hears it through the transmit monitor,
            // switched on silently if it was off and put back when the playback
            // ends (#835, 2026-10-28 16:47). Taken before "play" so the first
            // syllable is heard.
            if (intent.OnAir && state.PlaybackMonitor == null)
                state.PlaybackMonitor = HoldMonitorForSend("slice " + letter + "'s recording on the air");
            state.PlayStopCommanded = false;
            state.PlayRefusedForCheck = false;
            bool started = await SendSafelyAsync(state, "play", true).ConfigureAwait(false);
            if (state.PlayRefusedForCheck)
            {
                // No play command left. A stop could silence another source.
                state.Playing = false;
                ReleasePlaybackVox(state);
                return new RecorderOutcome(false, CheckHoldsTransmitterRefusal, Speech.SpeechSubject.TransmitKeyRefused);
            }
            if (started) state.PlayStartedOnce = true;
            if (!started)
            {
                if (!await SendSafelyAsync(state, "play", false).ConfigureAwait(false))
                    return UnconfirmedPlayStop(letter, intent.OnAir);
                state.Playing = false;
                ReleasePlaybackVox(state);
                return Outcome(false, "audio.recorder.play_unconfirmed", letter);
            }
            if (!PlaybackIntentIsCurrent(intent))
            {
                // The transmission or permission changed while the command was in flight.
                if (!await SendSafelyAsync(state, "play", false).ConfigureAwait(false))
                    return UnconfirmedPlayStop(letter, intent.OnAir);
                state.Playing = false;
                ReleasePlaybackVox(state);
                return Outcome(false, "audio.recorder.play_intent_changed", letter);
            }
            return Outcome(true, "audio.recorder.playing", letter);
        }
        finally
        {
            // A confirmed start belongs to the slice state until the radio
            // reports play off. Every earlier exit gives the lease back here.
            if (!ReferenceEquals(state.PlaybackVoxLease, lease)) lease?.Dispose();
        }
    }

    private async Task<RecorderOutcome> StopPlayLockedAsync(SliceRecorderState state, SliceRecorderTarget target, object owner = null)
    {
        var slice = state.Slice;
        if (!SliceRecorderTargetIsOurs(slice)) return Unreachable(target, slice);
        string letter = LetterOf(slice);
        if (!state.Playing && !slice.PlayOn)
        {
            ReleasePlaybackVox(state);
            return Outcome(true, "audio.recorder.playing_stopped", letter, already: true);
        }
        if (!await SendSafelyAsync(state, "play", false).ConfigureAwait(false))
            return Outcome(false, "audio.recorder.play_stop_unconfirmed", letter);
        state.Playing = false;
        ReleasePlaybackVox(state);
        return Outcome(true, "audio.recorder.playing_stopped", letter);
    }

    /// <summary>
    /// Stop everything this target slice's recorder is doing — playback and
    /// recording. Used when a door is closing over a slice that is about to
    /// go away (the Loopback Check's listening slice).
    /// </summary>
    public async Task<bool> StopSliceRecorderAsync(SliceRecorderTarget target)
    {
        if (!SliceRecorderTargetIsOurs(ResolveSliceRecorderTarget(target))) return true;
        var outcome = await WithRecorderAsync(target, async state =>
        {
            bool ok = true;
            if (state.Playing || state.Slice.PlayOn) ok &= (await StopPlayLockedAsync(state, target).ConfigureAwait(false)).Success;
            if (state.Recording || state.Slice.RecordOn) ok &= (await StopRecordLockedAsync(state, target).ConfigureAwait(false)).Success;
            return new RecorderOutcome(ok, "", "");
        }).ConfigureAwait(false);
        return outcome.Success;
    }

    /// <summary>
    /// Stop whatever the given door started — playback and recording, on any
    /// slice — and leave everything else alone. The Audio Workshop calls this
    /// when it closes or its radio changes, so a take does not outlive the
    /// window that started it, while a recording made from Home carries on.
    /// </summary>
    public async Task<bool> StopSliceRecorderOwnedByAsync(object owner)
    {
        if (owner == null) return true;
        List<SliceRecorderState> owned;
        lock (_sliceRecorders) owned = _sliceRecorders.Values.Where(v => ReferenceEquals(v.Owner, owner)).ToList();
        var results = await Task.WhenAll(owned.Select(StopOwnedAsync)).ConfigureAwait(false);
        return results.All(ok => ok);

        async Task<bool> StopOwnedAsync(SliceRecorderState state)
        {
            await state.Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (state.Retired || !ReferenceEquals(state.Owner, owner)) return true;
                bool ok = true;
                if (state.Playing) ok &= await StopAndReportAsync(state, "play").ConfigureAwait(false);
                if (state.Recording) ok &= await StopAndReportAsync(state, "record").ConfigureAwait(false);
                if (ok)
                {
                    state.CapWarning?.Dispose();
                    state.CapWarning = null;
                    state.Owner = null;
                }
                return ok;
            }
            finally { state.Gate.Release(); }
        }
    }
}
