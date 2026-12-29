using System;
using System.Diagnostics;
using System.Windows.Threading;
using JJTrace;
using Radios;

namespace JJFlexWpf
{
    /// <summary>
    /// PTT safety state machine — manages TX hold, lock, timeout warnings, and hard kill.
    /// All state transitions require _radioPowerOn and a valid RigControl.
    /// Uses DispatcherTimer for UI-thread warning escalation.
    /// </summary>
    public class PttSafetyController
    {
        public enum PttState
        {
            Idle,
            PttHold,    // Ctrl+Space held down — TX while key is down
            Locked,     // Shift+Space — TX stays on until unlocked
            Warning1,   // 10-second beeps (30s before timeout by default)
            Warning2,   // 5-second beeps (15s before timeout by default)
            OhCrap,     // 1-second beeps (5s before timeout by default)
            HardKill    // Absolute 15-min kill, non-configurable
        }

        public PttState State { get; private set; } = PttState.Idle;

        /// <summary>
        /// This controller's transmissions, counted by RF: the owner-side
        /// identity a safety sentence about a transmission is valid under.
        /// "You are no longer on the air" is true until the operator keys
        /// again; "power is coming back" is true while THIS transmission is
        /// still on the air; an unheard copy of either must not be replayed
        /// into a state where it is false (Astra's Track IJK review, blocker 6;
        /// #617).
        ///
        /// <para><b>Fed from <see cref="SetTx"/> and the external watch, and
        /// from nowhere else</b> — not from the state transitions. The first
        /// build advanced a counter at both <c>SetTx(true)</c> sites, and one
        /// of them is a held PTT becoming a lock, where RF never stops: a
        /// reflected-power warning cut short during the hold, and still true
        /// during the lock, was withdrawn as history (Astra's Track IJK2
        /// review, blocker 1). The rule — advance on the OFF-to-ON edge only
        /// — lives in <see cref="Radios.Speech.TransmitEpisode"/>, where a test can drive
        /// it; this class only reports what it has commanded.</para>
        /// </summary>
        private readonly Radios.Speech.TransmitEpisode _transmitEpisode = new Radios.Speech.TransmitEpisode();

        /// <summary>What this controller last commanded the rig to do with RF.</summary>
        private bool _rfCommandedOn;

        private readonly Func<FlexBase?> _getRigControl;
        private readonly Func<bool> _getRadioPowerOn;
        private readonly Action<string>? _updateStatusDisplay;
        private PttConfig _config;

        /// <summary>
        /// License-aware TX lockout check. When set and returns false,
        /// PTT is blocked with a spoken warning. Set by MainWindow when
        /// FreqOutHandlers are initialized.
        /// </summary>
        public Func<bool>? CanTransmitHereCheck { get; set; }

        /// <summary>
        /// The transmit rules' verdict now, with its reason (#1310): refused
        /// exactly when <see cref="CanTransmitHereCheck"/> says no, as always,
        /// and then asked of the radio's judge (<see cref="FlexBase.TransmitRulesVerdict"/>,
        /// the same judge) for WHY, so the refusal can say what was wrong and which
        /// setting refused it. No check wired admits, as before; a "no" whose reason
        /// cannot be read is the lockout's frequency refusal, with its approved
        /// sentence, exactly what every door said until now.
        /// </summary>
        public TransmitVerdict JudgeTransmitHere()
        {
            var check = CanTransmitHereCheck;
            if (check == null || check()) return TransmitVerdict.Allowed;
            var reasoned = _getRigControl()?.TransmitRulesVerdict(sixtyMeterRule: true) ?? TransmitVerdict.Allowed;
            return reasoned.IsAllowed ? TransmitVerdict.LockoutFrequency : reasoned;
        }

        /// <summary>The sentence a door speaks when the transmit rules refuse a key
        /// now, or null when they do not (<see cref="JudgeTransmitHere"/>).</summary>
        public string? TransmitRulesRefusal() => JudgeTransmitHere().RefusalSentence();

        /// <summary>
        /// Extra line spoken at every key-down (Audio Track C). Static so it
        /// survives controller recreation on operator switch. Set by the Audio
        /// Workshop while the TX test tone is armed and cleared on disarm —
        /// an operator who keys up with the tone still replacing their
        /// microphone must hear that on EVERY transmit path, not just the
        /// workshop's own check. Spoken at Critical regardless of the
        /// operator's PTT speech setting: it is trap-warning, not chrome.
        /// Returns null/empty when there is nothing to say.
        /// </summary>
        public static Func<string?>? KeyDownAnnouncementExtra { get; set; }
        private const string KeyDownExtraSubject = "ptt-key-down-extra";
        /// <summary>
        /// The Audio Check supplies its own short keying narration, for the
        /// keying it made itself and no other.
        /// </summary>
        /// <remarks>
        /// <b>It quiets only the check's own keying</b> (Unified takes, part 7j).
        /// A check sets it for the whole session, from before it keys until it
        /// ends, and until 7j it quieted every key-down and every "Receiving"
        /// in that time. So when the operator unlocked the check's key and
        /// locked again, their own transmission's "Receiving" was swallowed at
        /// release, for as long as the check went on waiting for its playback
        /// (Codex, round five repair 2, B5). Now it applies only while the
        /// transmission is the one the check keyed through
        /// <see cref="KeyForCheck"/> (<see cref="ThisKeyingIsTheChecks"/>).
        /// </remarks>
        public bool AudioCheckNarration { get; set; }

        /// <summary>
        /// Which keying a check made through <see cref="KeyForCheck"/>, by its
        /// <see cref="Keyings"/> number; 0 before any. The same number the
        /// check's session records as its own the moment it keys
        /// (<c>AudioCheckSession._ownKeying</c>), taken here because the
        /// controller decides its own speech and its own warning ladder and
        /// cannot ask the session.
        /// </summary>
        private int _checkKeying;

        /// <summary>
        /// True while the transmission on the air is the one a check keyed
        /// through <see cref="KeyForCheck"/>: no keying since. Every gate that
        /// means "the check's transmission" asks this, never "a check is open"
        /// (part 7j).
        /// </summary>
        private bool ThisKeyingIsTheChecks => _checkKeying != 0 && _checkKeying == Keyings;

        /// <summary>The check narrates this transmission itself, so the controller's own keying lines stay quiet.</summary>
        private bool CheckNarratesThisKeying => AudioCheckNarration && ThisKeyingIsTheChecks;

        /// <summary>Set for the one call of <see cref="EndAfterReference"/>: its unkey says nothing.</summary>
        private bool _endingAfterReference;

        /// <summary>
        /// The first thing a key-down that starts a transmission says. When the
        /// press took a box send over (#835; Noel, 2026-10-28 16:55), that news
        /// leads the line, "cq stopped. Transmitting.", as ONE utterance: it is
        /// the only one spoken before a held key's auto-repeat starts cutting
        /// speech, and a second sentence was heard only after the operator
        /// let go. The takeover part is spoken even with push to talk's own
        /// speech off, because it is about the send, not about keying.
        /// </summary>
        /// <summary>
        /// Set by a door just before it presses push to talk, for that one
        /// key: the key-down line ("Transmitting on slice B") is not said,
        /// because the door says the longer transmit-slice notice instead
        /// (push to talk in a dialog on a new split; ruled by Noel 2026-11-06,
        /// J12). Tones, keying and everything else are unchanged. Consumed by
        /// the next <see cref="PttDown"/> whether or not it keys.
        /// </summary>
        internal bool QuietNextKeyingLine { get; set; }

        /// <summary>
        /// The key-down line, said now: for a door that dropped it for a
        /// notice which then could not be said, so its key is never silent.
        /// Only while a held push to talk is still keyed.
        /// </summary>
        internal void SpeakKeyingLineLate()
        {
            if (State != PttState.PttHold || !_config.SpeechEnabled || CheckNarratesThisKeying) return;
            // Still waiting for the radio's report (#1419): the line is said
            // then, no longer quieted, rather than now ahead of the radio.
            if (_keyingLineOwed is { } owed && owed.Keying == Keyings)
            {
                owed.Quiet = false;
                return;
            }
            ScreenReaderOutput.Speak(TransmittingWords(), VerbosityLevel.Critical, interrupt: false);
        }

        private void SpeakKeyDownFirstLine(string keyingLine, bool quietKeyingLine = false)
        {
            string? takeover = null;
            try { takeover = VoiceMessageSender.TakeOverAtKeyDown(); }
            catch (Exception ex)
            {
                // Never let a send's bookkeeping break keying; the send's own
                // tick still takes it over a moment later.
                Tracing.TraceLine("PTT: send takeover at key-down failed: " + ex.Message, TraceLevel.Warning);
            }
            bool speakKeying = _config.SpeechEnabled && !CheckNarratesThisKeying && !quietKeyingLine;
            if (string.IsNullOrEmpty(takeover))
            {
                if (speakKeying)
                    ScreenReaderOutput.Speak(keyingLine, VerbosityLevel.Critical, interrupt: true);
                return;
            }
            ScreenReaderOutput.Speak(speakKeying ? takeover + " " + keyingLine + "." : takeover,
                Radios.Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical,
                subject: Radios.Speech.SpeechSubject.MessageKey);
        }

        private static void SpeakKeyDownExtra()
        {
            string? extra = null;
            try { extra = KeyDownAnnouncementExtra?.Invoke(); }
            catch { /* never let an announcement hook break keying */ }
            if (!string.IsNullOrEmpty(extra))
                ScreenReaderOutput.Speak(extra, Radios.Speech.SpeechIntent.Queue,
                    VerbosityLevel.Critical, subject: KeyDownExtraSubject);
        }

        /// <summary>
        /// Legacy session-scoped soft-timeout override. Audio Check now owns
        /// its recorder limit and suppresses this warning ladder during checks.
        /// Ordinary transmissions retain the configured warning and hard kill.
        /// </summary>
        public int? SessionTimeoutOverrideSeconds { get; set; }

        /// <summary>
        /// A planned stop that owns this transmission's cut (the Record and
        /// play back check's recorder limit). The warning ladder stands down
        /// ONLY while the planned stop comes before the operator's own
        /// timeout; when the operator's timeout is the shorter leash, it runs
        /// exactly as for any other transmission. Null for every other
        /// transmission, Monitor and off-air checks included.
        /// </summary>
        /// <remarks>
        /// <b>It owns only the check's own keying</b> (part 7j). The check sets
        /// it for the whole session, so until 7j a transmission the operator
        /// keyed while a recording check waited for its playback lost its
        /// timeout warnings too, with nothing planned to stop it: the check
        /// never ends a key that is not its own.
        /// </remarks>
        public int? PlannedStopSeconds { get; set; }

        private double EffectiveTimeoutSeconds =>
            SessionTimeoutOverrideSeconds is int o
                ? Math.Min(o, _config.TimeoutSeconds)
                : _config.TimeoutSeconds;

        // Timers
        private DispatcherTimer? _warningTimer;
        private DispatcherTimer? _beepTimer;
        private DispatcherTimer? _hardKillTimer;
        private DispatcherTimer? _alcTimer;

        // The lock's timeout clock: time held by hand, which stands still while
        // a recording's send rides the lock (#835; Noel, 2026-10-30 00:00).
        // Read only through TransmitClockMs, so time asleep counts.
        private readonly Radios.LockTimeoutClock _lockClock = new();

        /// <summary>
        /// The clock the lock's timeout and the fifteen-minute hard kill read,
        /// in milliseconds, INCLUDING time the computer spent asleep
        /// (<see cref="SleepInclusiveClock"/>; #1271, repair round 1). On
        /// .NET 11 <c>Environment.TickCount64</c> leaves sleep out, so a lock
        /// that slept past its limit woke still counting. Replaced by tests,
        /// which simulate a sleep by moving it without ticking anything.
        /// </summary>
        internal Func<long> TransmitClockMs { get; set; } = SleepInclusiveClock.NowMs;

        /// <summary>
        /// When the fifteen-minute hard kill is due, on
        /// <see cref="TransmitClockMs"/>; <see cref="long.MaxValue"/> when it is
        /// not armed. The kill's DispatcherTimer times itself with
        /// <c>Environment.TickCount</c> inside WPF, so after a sleep it fires
        /// late by the time asleep; the warning tick and the resume check read
        /// this deadline instead and cut at once when it has passed.
        /// </summary>
        private long _hardKillDueMs = long.MaxValue;

        /// <summary>The resume watch, while <see cref="WatchSystemResume"/> has it on.</summary>
        private Microsoft.Win32.PowerModeChangedEventHandler? _resumeHandler;
        private string _rideWhat = "";
        private Func<bool>? _rideStillGoing;

        // ALC zero-signal tracking
        private int _alcZeroConsecutiveSeconds;

        // TX health monitor — warn once per TX session.
        // 2026-08-11 rewrite: judge transmit audio by SC_MIC (universal across
        // the analog mic AND PC audio — see FlexBase) using a peak-hold over the
        // window so speech pauses don't read as silence, and by SW ALC for drive
        // (not HWALC, the external-amp jack the old code used). Thresholds in
        // dBFS; tunable. Silent: even the loudest moment in the window never rose
        // above the floor. Hot: SW ALC pegging near 0 dBFS.
        private const float SilentMicDbfs = -45f;
        private const float AlcHotDbfs = -0.3f;

        // "No transmit signal this second" for the dead-carrier auto-release —
        // SW ALC below this means essentially no modulation. (Old code read
        // HWALC, always ~0, so it treated EVERY transmission as dead and would
        // auto-unkey any lock held past AlcAutoReleaseSeconds.)
        private const float NoSignalDbfs = -50f;
        private bool _healthSilentMicWarned;
        private bool _healthAlcHighWarned;
        private bool _healthReflectedWarned;

        /// <summary>
        /// This transmission's reflected-power state (#453): the forward peak
        /// that sets the floor below which a reflected share means nothing, and
        /// the run of bad judgeable samples the warning needs behind it. Reset
        /// alongside <see cref="_healthReflectedWarned"/>.
        /// </summary>
        private readonly ReflectedPowerRun _reflectedRun = new ReflectedPowerRun();

        /// <summary>
        /// True once THIS transmission has been shown to be carrying audio
        /// (#459) — the peak-hold rose above the floor sentinel, so something
        /// arrived. Latching the SUCCESS is the whole shape of the fix: the old
        /// code latched the FAILURE at five seconds, and because the peak-hold
        /// only ever grows, a verdict of "silent" could be contradicted by the
        /// meter before the sentence finished being spoken.
        /// </summary>
        private bool _healthMicVerified;

        /// <summary>
        /// True once the level advice has been given, so it is said at most
        /// once per transmission.
        /// </summary>
        private bool _healthMicLevelAdvised;

        /// <summary>
        /// True once this transmission has been traced as unjudgeable — the
        /// SC_MIC meter delivered no sample at all — so the trace line is
        /// written once, not every second (#502).
        /// </summary>
        private bool _healthMicTelemetryMissingTraced;

        /// <summary>
        /// Seconds transmitting in ANY state, unlike <c>_healthLockSeconds</c>
        /// which counts only a locked transmission. The reflected-power warning
        /// runs on this one because a held PTT into a dead antenna port is
        /// exactly as bad for the finals as a locked one.
        /// </summary>
        private int _healthTxSeconds;
        private int _healthLockSeconds;

        /// <summary>
        /// The dispatcher every timer above belongs to, captured where they are
        /// created. <see cref="KillTransmitNow"/> may be called from a thread
        /// that is not this one, and <c>DispatcherTimer.Stop</c> is thread-
        /// affine — but the RF has to come off before anything is marshalled
        /// anywhere, so the two halves are deliberately separated.
        /// </summary>
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

        public PttSafetyController(
            Func<FlexBase?> getRigControl,
            Func<bool> getRadioPowerOn,
            PttConfig config,
            Action<string>? updateStatusDisplay = null)
        {
            _getRigControl = getRigControl;
            _getRadioPowerOn = getRadioPowerOn;
            _config = config;
            _updateStatusDisplay = updateStatusDisplay;
            EnsureKillWiring();
            PublishCutSetting();
            PublishHoldGate();
        }

        /// <summary>
        /// Settings that arrived while a transmission was under way, held for
        /// the moment it ends (#1072 repair). Null when nothing is held.
        /// </summary>
        private PttConfig? _heldConfig;

        /// <summary>
        /// Update config (e.g. after operator switch).
        /// </summary>
        /// <remarks>
        /// A transmission keeps every limit it was keyed under (#1072 repair,
        /// the orchestrator's ruling on Codex's B1): the timeout and its
        /// warning ladder, the no-signal release threshold, the reflected-power
        /// cutoff. An operator switch at 175 seconds of a 180-second lock used
        /// to swap in the new operator's 600 and the cut at 180 never came.
        /// So while the controller is anywhere but Idle the new settings are
        /// HELD and applied by <see cref="GoIdle"/> when the transmission ends,
        /// whichever way it ends; a second switch before then replaces the
        /// held ones. Nothing is refused and nothing is ended because of it.
        /// </remarks>
        public void UpdateConfig(PttConfig config)
        {
            if (State != PttState.Idle)
            {
                _heldConfig = config;
                Tracing.TraceLine("PTT: new settings held until this transmission ends (" + State
                    + "); it keeps the limits it was keyed under", TraceLevel.Info);
                return;
            }
            _heldConfig = null;
            _config = config;
            PublishCutSetting();
            Tracing.TraceLine("PTT: new settings in use at once (no transmission under way)", TraceLevel.Info);
        }

        /// <summary>
        /// The transmission has ended: settings held by <see cref="UpdateConfig"/>
        /// while it ran take over now.
        /// </summary>
        private void ApplyHeldConfig()
        {
            var held = _heldConfig;
            if (held == null) return;
            _heldConfig = null;
            _config = held;
            PublishCutSetting();
            Tracing.TraceLine("PTT: the settings held during the transmission are in use now", TraceLevel.Info);
        }

        /// <summary>
        /// Give the kill switch the host-side things it cannot reach from
        /// Radios: the alarm earcon. Idempotent, and called from anywhere that
        /// is about to key outside this controller — the transmit checks open
        /// their dialog whether or not a controller was ever built, and a kill
        /// that cannot make a sound is half a kill.
        /// </summary>
        public static void EnsureKillWiring()
        {
            TransmitKillSwitch.Alarm = EarconPlayer.HardKillTone;
        }

        /// <summary>
        /// The operator's reflected-power cutoff, published to the kill switch
        /// so the checks' live watch reads the SAME setting this controller
        /// does. Never defaulted true by anyone: an app that unilaterally
        /// unkeys a transmitter has taken the station away mid-transmission.
        /// </summary>
        private void PublishCutSetting()
        {
            TransmitKillSwitch.CutOnReflectedAlarm = () => _config.CutTransmitOnReflectedAlarm;
        }

        /// <summary>
        /// Whether the controller is in any transmitting state.
        /// </summary>
        public bool IsTransmitting => State != PttState.Idle;

        // -------------------------------------------------------------------
        // The hold after a reflected-power cut (#571)
        // -------------------------------------------------------------------
        //
        // For ReflectedCutHold.HoldSeconds after the cut, a press that would
        // key the transmitter does not key it, and instead repeats why the
        // transmission was stopped; a change to the transmit setup lifts the
        // hold at once. The rulings, with Noel's words, are on the class.
        //
        // The hold lives in Radios so it can be driven from a test with no
        // dispatcher; this controller owns it, reads the rig for it, and is the
        // one place its refusal is consulted from inside the controller. The
        // doors OUTSIDE the controller — a voice message, a transmit check —
        // consult it through RefuseIfHeldAfterCut and the kill switch's hook.

        private readonly ReflectedCutHold _cutHold = new ReflectedCutHold(() => Environment.TickCount64);
        private readonly object _cutHoldWiring = new object();
        private DispatcherTimer? _cutHoldTimer;
        private FlexBase? _cutHoldRig;
        private int _cutHoldWiredGeneration;

        /// <summary>The hold after a reflected-power cut, for the doors outside this controller and for tests.</summary>
        public ReflectedCutHold CutHold => _cutHold;

        /// <summary>
        /// A press that would key the transmitter has arrived at
        /// <paramref name="door"/>. When the hold after a reflected-power cut
        /// is in force and the transmit setup is still as it was at the cut,
        /// speaks the refusal (the cut's own delivery: alarm tone, Urgent,
        /// Critical, so it is heard at Off) and returns true; the caller must
        /// not key. The setup is re-read first, so a change the operator made a
        /// moment ago lifts the hold and the press keys as normal. Safe from
        /// any thread: the Fixer's and the command loop's doors call it.
        /// </summary>
        public bool RefuseIfHeldAfterCut(string door)
        {
            if (!_cutHold.Holding) return false;
            long now = Environment.TickCount64;
            FlexBase? rig = null;
            try { rig = _getRigControl(); } catch { }
            if (rig != null && _cutHold.Tick(ReflectedCutHold.Snapshot(rig), now)) return false;
            return _cutHold.RefusePress(door, now, _transmitEpisode.NoTransmissionSince());
        }

        /// <summary>
        /// Publish the hold to the doors outside this class, the way
        /// <see cref="PublishCutSetting"/> publishes the cut setting: the kill
        /// switch's carrier gate and its reflected-power cut (a check's cut
        /// starts the same hold, Astra B1), and the rig's CW keying (B5). The
        /// newest controller wins, as there.
        /// </summary>
        private void PublishHoldGate()
        {
            TransmitKillSwitch.TransmitHeld = door => RefuseIfHeldAfterCut(door) ? _cutHold.LastRefusalSentence : null;
            TransmitKillSwitch.ReflectedCutHappened = BeginCutHoldFromKillSwitch;
            // The kill switch speaks its cut sentence AFTER the hold begins, so
            // the hold's VOX note waits for this rather than being flushed by
            // that Urgent sentence (Opus N4).
            TransmitKillSwitch.ReflectedCutSpoken = _cutHold.SpeakPendingVoxNote;
            FlexBase.RefuseIfTransmitHeld = RefuseIfHeldAfterCut;
            FlexBase.IsTransmitHeld = () => _cutHold.Holding;
        }

        /// <summary>
        /// The kill switch's reflected-power cut ended a transmit check (B1):
        /// the same hold, from what the watcher knew. Arrives on the watcher's
        /// or the Fixer's thread; the hold is in force before this returns,
        /// and only the timer is posted to the dispatcher.
        /// </summary>
        private void BeginCutHoldFromKillSwitch(ReflectedCutNotice notice)
        {
            FlexBase? rig = null;
            try { rig = _getRigControl(); } catch { }
            if (rig == null)
            {
                Tracing.TraceLine("PTT: a transmit check's reflected-power cut arrived with no rig to hold (" + notice + ")", TraceLevel.Warning);
                return;
            }
            BeginCutHold(rig, notice, voxNoteNow: false);   // the cut sentence is still to come (N4)
        }

        /// <summary>
        /// The controller's own cut has just ended the transmission (GoIdle has
        /// spoken): start the hold. Internal so
        /// <c>JJFlexWpf.Tests.LockSafetyHoldTests</c> can start a hold on the
        /// real controller without a meter stream; the one production caller
        /// is the cut in <see cref="CheckReflectedPower"/>, which a source pin
        /// holds to.
        /// </summary>
        internal void BeginCutHold(FlexBase rig, TransmitSafety.ReflectedCut cut, in TransmitPowerReading reading, string antenna)
            => BeginCutHold(rig, new ReflectedCutNotice(cut, reading, antenna));

        /// <summary>
        /// Start the hold, pause VOX if it was on, and watch the rig for a
        /// change. Callable from any thread: the hold itself is locked and
        /// generation-stamped, this class's wiring is under its own lock, and
        /// the one dispatcher-bound piece (the poll timer) is posted.
        /// </summary>
        internal void BeginCutHold(FlexBase rig, in ReflectedCutNotice notice, bool voxNoteNow = true)
        {
            long now = Environment.TickCount64;
            lock (_cutHoldWiring)
            {
                // A second cut while a hold is in force: end the first hold
                // HERE, before the new wiring goes on. Its Ended event carries
                // its own generation, so the handler below tears down only what
                // belongs to it.
                _cutHold.Abandon("the controller is starting the next cut's hold", now);
                EndCutHoldWiringLocked();

                _cutHoldRig = rig;
                _cutHold.Ended += OnCutHoldEnded;
                rig.OperatorChangedRadioSetting += OnOperatorChangedDuringCutHold;
                rig.AppInitiatedRadioSettingWritten += OnAppWroteDuringCutHold;
                rig.ModeChanged += OnModeChangedDuringCutHold;

                // The levers write the radio's own setting as an APP-INITIATED
                // change, so NoteOperatorChangedRadioSetting does not fire (the
                // hold would lift itself) and the disconnect save offer is not
                // armed. Which setting was switched off is the hold's to
                // remember (B5).
                _cutHoldWiredGeneration = _cutHold.Begin(notice, ReflectedCutHold.Snapshot(rig), now,
                    ReflectedCutHold.LeversFor(rig, () => EarconPlayer.ToggleTone(false), EarconPlayer.CutHoldEndedTone),
                    refusalTone: EarconPlayer.WarningAlarmTone,
                    voxNoteNow: voxNoteNow);

                if (!_cutHold.Holding) { EndCutHoldWiringLocked(); return; }   // ended inside Begin; nothing to watch
            }

            if (_dispatcher.CheckAccess()) StartCutHoldTimer();
            else _dispatcher.BeginInvoke(new Action(StartCutHoldTimer));
        }

        /// <summary>The poll timer, created on the dispatcher it belongs to.</summary>
        private void StartCutHoldTimer()
        {
            lock (_cutHoldWiring)
            {
                if (!_cutHold.Holding || _cutHoldRig == null) return;
                StopCutHoldTimerLocked();
                _cutHoldTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ReflectedCutHold.SignalPollMs) };
                _cutHoldTimer.Tick += CutHoldTimerTick;
                _cutHoldTimer.Start();
            }
        }

        private void CutHoldTimerTick(object? sender, EventArgs e)
        {
            FlexBase? rig = _cutHoldRig;
            if (rig == null || !_cutHold.Holding) { lock (_cutHoldWiring) EndCutHoldWiringLocked(); return; }
            _cutHold.Tick(ReflectedCutHold.Snapshot(rig), Environment.TickCount64);
        }

        // The hold is thread-safe, so the rig's events go straight to it on
        // whatever thread raised them; nothing here needs the dispatcher.
        private void OnOperatorChangedDuringCutHold(string what) => _cutHold.OperatorChanged(what, Environment.TickCount64);
        private void OnAppWroteDuringCutHold(string what, string value) => _cutHold.AppWrote(what, value);

        /// <summary>
        /// The rig's mode event fires for the ACTIVE slice, which is usually
        /// but not always the TX slice, so the TX slice's mode is re-read
        /// rather than taken from the event (Opus N6). The 250 ms poll remains
        /// the backstop for a TX slice that is not the active one.
        /// </summary>
        private void OnModeChangedDuringCutHold(string mode)
        {
            FlexBase? rig = _cutHoldRig;
            if (rig == null) return;
            string txMode;
            try { txMode = rig.TXModeAsReported ?? ""; } catch { return; }
            _cutHold.NoteMode(txMode, Environment.TickCount64);
        }

        /// <summary>
        /// A hold ended. Only the hold this class is wired to may tear the
        /// wiring down: an older hold's end arriving late, on any thread,
        /// leaves a newer hold's timer and subscriptions alone.
        /// </summary>
        private void OnCutHoldEnded(int generation, ReflectedCutHold.EndReason reason, string detail)
        {
            lock (_cutHoldWiring)
            {
                if (generation != _cutHoldWiredGeneration) return;
                EndCutHoldWiringLocked();
            }
        }

        /// <summary>
        /// The rig is about to be torn down on a path the app controls: the
        /// normal disconnect (<c>CloseTheRadio</c> through
        /// <c>MainWindow.UnwireRadioEvents</c>), the application exit, a
        /// power-off. Ends the hold and puts VOX back NOW, with an immediate
        /// write rather than a queued one, because the command loop is about
        /// to stop and a queued write might never run (Astra B3). Idempotent.
        /// </summary>
        /// <remarks>
        /// Also the end of this controller's lifetime on that connection for a
        /// release still waiting for the radio's receive (task 904, repair 7o):
        /// the teardown generation advances, so a waiting release, and its
        /// "still transmitting" warning if one is retained unheard, retire
        /// silently; and no new wait starts on the connection being torn down,
        /// so a release made while the teardown ends a check speaks at once,
        /// as it did before the wait existed. Normal Disconnect comes through
        /// here and does not dispose this controller, which is why
        /// <see cref="Dispose"/> alone was not enough (Codex, 7n B1).
        /// </remarks>
        public void ReleaseRigForTeardown(string why)
        {
            // The held key's limit is bound to this connection (#1020): it can
            // never act on the next one, held or not.
            EndHoldLimit("the radio is being torn down (" + why + ")");
            EndReleaseLifetime(why);
            _cutHold.Abandon(why, Environment.TickCount64, immediate: true);
            lock (_cutHoldWiring) EndCutHoldWiringLocked();
        }

        /// <summary>Stop watching the rig for the hold. Idempotent; the hold's own state is the hold's.</summary>
        private void EndCutHoldWiringLocked()
        {
            StopCutHoldTimerLocked();
            _cutHold.Ended -= OnCutHoldEnded;
            FlexBase? rig = _cutHoldRig;
            _cutHoldRig = null;
            if (rig != null)
            {
                rig.OperatorChangedRadioSetting -= OnOperatorChangedDuringCutHold;
                rig.AppInitiatedRadioSettingWritten -= OnAppWroteDuringCutHold;
                rig.ModeChanged -= OnModeChangedDuringCutHold;
            }
        }

        /// <summary>DispatcherTimer.Stop is thread-affine; stop it where it lives.</summary>
        private void StopCutHoldTimerLocked()
        {
            DispatcherTimer? t = _cutHoldTimer;
            _cutHoldTimer = null;
            if (t == null) return;
            if (_dispatcher.CheckAccess()) t.Stop();
            else _dispatcher.BeginInvoke(new Action(t.Stop));
        }

        // -------------------------------------------------------------------
        // Every allowed RF source tells the episode (Astra B6)
        // -------------------------------------------------------------------
        //
        // The off-air sentence's validity answer ("no transmission since") is
        // only as good as the episode's knowledge of RF. SetTx and the external
        // watch were its only inputs; the tune carrier, the ATU cycle and a
        // transmission the radio keyed on its own (VOX, a hand mic) were not,
        // so an unheard cut sentence stayed replayable through a legitimate
        // tune. These three say what the radio and the tune controls are doing;
        // NoteRf still decides the edge. The tune carrier stays unheld and keys
        // exactly as before: this is plumbing only.

        private bool _radioReportsTransmit;
        private bool _tuneCarrierOn;
        private bool _atuTuning;

        /// <summary>
        /// The radio's own transmit status changed (MainWindow's
        /// TransmitChangeHandler). "Off" is the radio's word that RF has
        /// stopped, so it also clears the tune flags below: a carrier the
        /// radio's own timeout or another client dropped must not leave a flag
        /// standing that would hide the next off-to-on edge.
        /// </summary>
        /// <param name="on">The radio's transmit state, following FlexLib's Mox.</param>
        /// <param name="rise">For a rise, what it was, judged on the thread that
        /// raised it (<see cref="Radios.FlexBase.JudgeCarrierRise"/>); without
        /// one, a rise plays no transmit beep of its own (#1392).</param>
        public void NoteRadioTransmit(bool on, Radios.FlexBase.CarrierRise rise = default)
        {
            _radioReportsTransmit = on;
            // The radio says it keyed: a VOX send's rising tri-tone, owed to
            // this edge, plays now (#863, ruled 2026-11-04). Its "off" is NOT
            // paid here: this notification follows FlexLib's Mox, which falls
            // the moment our own software key is withdrawn while a hand mic or
            // foot switch still holds the carrier (Codex's second re-check,
            // B1). The falling tone waits for real receive instead.
            bool owedPaid = on && RadioKeyedForOwedStartTone();
            // Otherwise, a transmission this station's radio started on its own
            // (VOX, a foot switch, a hand mic) gets the same beep as one we key
            // (#1392, Noel 2026-12-12).
            if (on && !owedPaid) RadioKeyedItselfTone(rise);
            if (!on) { _tuneCarrierOn = false; _atuTuning = false; }
            NoteRf();
        }

        /// <summary>
        /// The transmit beep for a transmission this station's radio keyed
        /// itself (#1392): VOX, a foot switch or a hand microphone. The same
        /// rising tone push to talk plays, in the family it would choose (the
        /// three notes when the carrier goes out on a slice other than the
        /// selected one), under the same chirp switch; its falling tone is owed
        /// to the radio's real receive, as every falling cue is (ruled
        /// 2026-11-04), never to FlexLib's Mox falling.
        /// </summary>
        /// <remarks>
        /// Never on the momentary Mox inside an unkey (#957: every unkey of
        /// ours on the 8600 reports one), never on our own key's echo, never on
        /// another station's carrier (that has its own notice), and never on a
        /// rise nobody judged. A carrier nothing explains (no hardware source,
        /// VOX off) gets no beep either: the tone claims "the radio went to
        /// transmit on its own", and that claim needs a cause.
        /// </remarks>
        private void RadioKeyedItselfTone(Radios.FlexBase.CarrierRise rise)
        {
            // A rise judged another station's is settled too (#1392, repair
            // round 2, Codex's re-check): the handle it was judged on can be the
            // PREVIOUS carrier's, still cached at Ready, while this line goes
            // on to name our own. The settled decision asks the parsed line.
            if (rise.Kind is not (Radios.FlexBase.CarrierRiseKind.NotAsked or Radios.FlexBase.CarrierRiseKind.AnotherStation)) return;
            if (OurOwnTransmitActivity()) return;
            // The rest is judged from the COMPLETED status line, a moment after
            // the rise (#1392, repair round 1). FlexLib raises Mox inside the
            // interlock line's state token, and when that token comes before
            // tx_client_handle and source, the owner and the cause read at the
            // rise are the previous line's: another station's carrier read as
            // ours (with the handle still zero), and a hardware press read with
            // no source yet. The unkey judgement stays at the rise, where it
            // must be (#957); only owner and cause wait.
            TimeSpan settle = SelfKeyedSettle;
            if (settle <= TimeSpan.Zero) { DecideRadioKeyedItself(rise); return; }
            System.Threading.Tasks.Task.Delay(settle).ContinueWith(_ => DecideRadioKeyedItself(rise),
                System.Threading.Tasks.TaskScheduler.Default);
        }

        /// <summary>
        /// How long after a carrier rise nobody of ours asked for its owner and
        /// cause are read (#1392, repair round 1): long enough for the radio's
        /// interlock line to have been parsed whole, which takes microseconds,
        /// and short enough that the beep still marks the rise. Tests set zero
        /// to decide on the spot.
        /// </summary>
        internal TimeSpan SelfKeyedSettle { get; set; } = DefaultSelfKeyedSettle;

        /// <summary>The settle production uses.</summary>
        internal static readonly TimeSpan DefaultSelfKeyedSettle = TimeSpan.FromMilliseconds(60);

        private int _selfKeyedDecisions;

        /// <summary>For tests: how many settled decisions about a radio-keyed carrier have finished, beep or not.</summary>
        internal int SelfKeyedDecisions => Volatile.Read(ref _selfKeyedDecisions);

        /// <summary>This controller's own RF, whatever the rig's record says: its own key, a send or check it watches, the tune carrier, the tuner.</summary>
        private bool OurOwnTransmitActivity()
        {
            if (State != PttState.Idle || _rfCommandedOn || _externalWatchers > 0 || _tuneCarrierOn || _atuTuning)
            {
                Tracing.TraceLine("PTT: a carrier rise during our own transmit activity; no second transmit beep", TraceLevel.Info);
                return true;
            }
            return false;
        }

        /// <summary>The settled half of <see cref="RadioKeyedItselfTone"/>: owner and cause, from the parsed line. Any thread.</summary>
        private void DecideRadioKeyedItself(Radios.FlexBase.CarrierRise rise)
        {
            try { lock (_selfKeyedGate) DecideRadioKeyedItselfCore(rise); }
            catch (Exception ex)
            {
                Tracing.TraceLine("PTT: a radio-keyed carrier could not be judged (" + ex.GetType().Name + "); no transmit beep", TraceLevel.Warning);
            }
            finally { Interlocked.Increment(ref _selfKeyedDecisions); }
        }

        private void DecideRadioKeyedItselfCore(Radios.FlexBase.CarrierRise rise)
        {
            if (OurOwnTransmitActivity()) return;
            Radios.FlexBase? rig = null;
            try { rig = _getRigControl(); } catch { }
            // A rise judged another station's is overturned only when the
            // parsed line now names a handle that is not another client's
            // (repair round 2): the stale handle of the previous carrier.
            if (rise.Kind == Radios.FlexBase.CarrierRiseKind.AnotherStation)
            {
                bool stillForeign;
                try { stillForeign = rig == null || rig.ReadTuneStanding().AnotherClient; }
                catch { stillForeign = true; }
                if (stillForeign)
                {
                    Tracing.TraceLine("PTT: the carrier the radio reported is still another station's after its line; no transmit beep", TraceLevel.Info);
                    return;
                }
                Tracing.TraceLine("PTT: a rise judged on another station's cached handle; its line names this station, so it is judged again", TraceLevel.Info);
            }
            // Still the carrier that rose: up, and no newer rise since.
            if (rig == null || !rig.Transmit || rig.LastCarrierOrigin != rise.Origin)
            {
                Tracing.TraceLine("PTT: the radio's carrier ended, or another rose, before its owner was read; no transmit beep", TraceLevel.Info);
                return;
            }
            // Another station's carrier, read from the line that reported the
            // rise (#1392, repair round 1): its own notice, no transmit beep.
            if (AnotherStationTransmitting(rig))
            {
                Tracing.TraceLine("PTT: the carrier the radio reported is another station's (its handle arrived after the rise); no transmit beep", TraceLevel.Info);
                return;
            }
            string? cause = rig.WhatKeyedThisStation();
            if (cause == null)
            {
                Tracing.TraceLine("PTT: the radio reported a carrier no key of ours asked for, with no hardware source"
                    + " and VOX off; no transmit beep", TraceLevel.Info);
                return;
            }
            if (!_config.ChirpEnabled)
            {
                Tracing.TraceLine("PTT: the radio keyed itself (" + cause + "); the transmit beep is off", TraceLevel.Info);
                return;
            }
            bool elsewhere = Radios.TransmitSliceNotice.PlaysTones(rig, _config.ChirpEnabled);
            Tracing.TraceLine("PTT: the radio keyed itself (" + cause + "); the transmit "
                + (elsewhere ? "three-note tone" : "beep") + " plays and its falling tone is owed to real receive", TraceLevel.Info);
            Interlocked.Increment(ref _radioKeyedStartTonesPlayed);
            if (elsewhere) EarconPlayer.TxElsewhereStartTone();
            else EarconPlayer.TxStartTone();
            OweStopToneAtRealReceive(elsewhere ? FallingTone.Elsewhere : FallingTone.Chirp, origin: rise.Origin);
        }

        private int _radioKeyedStartTonesPlayed;

        /// <summary>For tests: how many rising tones a transmission the radio keyed itself has played.</summary>
        internal int RadioKeyedStartTonesPlayed => Volatile.Read(ref _radioKeyedStartTonesPlayed);

        /// <summary>The operator's tune carrier (Ctrl+Shift+T, the Transmit menu, the Tune button) went up or down.</summary>
        public void NoteTuneCarrier(bool on) { _tuneCarrierOn = on; NoteRf(); }

        /// <summary>The radio's ATU cycle started or ended, from the ATU status.</summary>
        public void NoteAtuTuning(bool on) { _atuTuning = on; NoteRf(); }

        // -------------------------------------------------------------------
        // External transmit watch (#236)
        // -------------------------------------------------------------------
        //
        // The transmit checks key the radio through their own gate, outside
        // this controller — which meant NO live reflected-power monitoring
        // while their carrier was up: the health tick is started only by this
        // controller's own key-down paths and stops itself at Idle. Verified
        // by reading before acting, as the audit asked. This is the middle
        // option from that audit: the checks keep their own gate for STARTING
        // a transmit, and additionally arm this controller's health
        // monitoring for the duration.
        //
        // ── WHAT THIS ACTUALLY DELIVERS, MEASURED BY READING (Track Q, #236) ──
        //
        // Less than it reads as, and the reason is the thread. StartAlcTimer
        // creates a DispatcherTimer, which ticks only while the WPF dispatcher
        // is pumping. The three transmit-check stages that key run
        // SYNCHRONOUSLY ON THE UI THREAD by design (FixerDialog.RunStage), for
        // between two and roughly twenty-five seconds each. For that entire
        // window the dispatcher is blocked, so this timer's first tick is
        // queued until after the carrier is already down — and the live
        // reflected-power watch it was wired for cannot fire during the one
        // transmission it was wired for.
        //
        // The watch is KEPT rather than removed: it is correct for any external
        // transmit that does not block the dispatcher, it costs nothing, and
        // removing a guard on the strength of today's call graph is how the
        // next one gets missed. What actually watches a check's carrier is
        // Radios.TransmitKillSwitch, which runs the SAME TransmitSafety rules
        // on a thread of its own — one home for the threshold, two schedulers,
        // and only one of them can run when it matters.

        private int _externalWatchers;

        /// <summary>True while an external transmit (a transmit-check probe)
        /// has asked to be watched.</summary>
        public bool ExternalTransmitWatch => _externalWatchers > 0;

        /// <summary>
        /// An external transmit has keyed: run the live reflected-power check
        /// over it. Counted, so overlapping callers cannot strip each other's
        /// watch; safe to call from any state.
        /// </summary>
        public void BeginExternalTransmitWatch()
        {
            _externalWatchers++;
            NoteRf();   // an external transmit is a transmission: its warnings are about it
            if (State == PttState.Idle)
            {
                _healthReflectedWarned = false;
                _reflectedRun.Reset();
                _healthTxSeconds = 0;
                StartAlcTimer();
            }
            Tracing.TraceLine("PTT: external transmit watch on (" + _externalWatchers + ")",
                              TraceLevel.Info);
        }

        /// <summary>
        /// The external transmit is down. Safe to call unmatched — an unkey
        /// notice is the one thing that must never be conditional.
        /// </summary>
        public void EndExternalTransmitWatch()
        {
            if (_externalWatchers > 0) _externalWatchers--;
            NoteRf();
            Tracing.TraceLine("PTT: external transmit watch off (" + _externalWatchers + ")",
                              TraceLevel.Info);
            // The tick stops itself on its next pass once Idle and unwatched.
        }

        // -------------------------------------------------------------------
        // The hard kill, from anywhere (#236)
        // -------------------------------------------------------------------

        /// <summary>
        /// Stop transmitting NOW, whatever is transmitting and whichever thread
        /// is asking.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Everything else in this class is dispatcher-bound, and that is
        /// the gap this closes.</b> The warning ladder, the fifteen-minute hard
        /// kill, the ALC auto-release and the reflected-power cut are all
        /// <c>DispatcherTimer</c> ticks, so none of them can fire while
        /// something is blocking the UI thread — which is exactly what the
        /// transmit checks do for the whole time their carrier is up. So does
        /// every route an operator has: the Fixer page's Stop button and its
        /// Escape arrive as WebView2 messages, and <c>OnPreviewKeyDown</c> is a
        /// WPF event. All three queue behind the blocked stage.
        /// </para>
        /// <para>
        /// So the order here is not stylistic. The carrier comes off on the
        /// CALLING thread first, both carriers, each attempted on its own.
        /// Only the bookkeeping — state, timers, the status line — is marshalled
        /// back, and only when this controller actually owned the transmission.
        /// </para>
        /// <para>
        /// An armed transmit check has its own confirmed announcement, so this
        /// hands the kill to <see cref="TransmitKillSwitch"/> rather than
        /// speaking over it. One kill, one voice.
        /// </para>
        /// </remarks>
        /// <param name="source">Who asked, for the trace.</param>
        public void KillTransmitNow(string source) => KillTransmitNow(source, (string?)null, null);

        /// <summary>
        /// The same kill, with the sentence the operator hears chosen by the
        /// caller. The default sentence says a CHECK was ended, which is the
        /// truth for the transmit checks and a lie for the system-wide push
        /// to talk's watchdog (#307), whose operator pressed nothing of the
        /// kind — so that caller names its own outcome and its own
        /// <c>SpeechSubject</c>, and the default stays what it was for
        /// everybody else.
        /// </summary>
        /// <param name="source">Who asked, for the trace.</param>
        /// <param name="spokenOutcome">What to say once the carrier is off, or null for the default.</param>
        /// <param name="subject">The sentence's <c>SpeechSubject</c>, or null to declare none.</param>
        public void KillTransmitNow(string source, string? spokenOutcome, string? subject)
        {
            _pendingKillOutcome = spokenOutcome;
            _pendingKillSubject = subject;
            bool owned = State != PttState.Idle;
            FlexBase? rig = null;
            try { rig = _getRigControl(); } catch { }

            // Deferred, stamped when queued: a stalled trace listener or disk
            // must not stand between a kill and the carrier-off below. The
            // watchdog calls this from the thread pool when the UI thread is
            // not answering, and that is exactly when nothing may wait.
            Tracing.TraceLineDeferred("PTT: HARD KILL requested by " + source
                              + " (controller state " + State + ")", TraceLevel.Warning);

            // 1. RF off, here, now. Independently, so a throw on one carrier
            //    cannot skip the other.
            TransmitKillSwitch.DropCarrier(rig, TransmitKillSwitch.Carrier.Mox);
            TransmitKillSwitch.DropCarrier(rig, TransmitKillSwitch.Carrier.Tune);

            // 1b. Nothing left armed to key it again (#699). An engaged voice
            //     file or test tone replaces the microphone, and a deliberate
            //     VOX send reaches the radio while receiving — so a kill that
            //     dropped the carrier and left the source engaged either
            //     parked the operator's microphone or handed VOX the thing it
            //     keys on. Same independence as the two drops above.
            TransmitKillSwitch.DisarmSources(rig);

            // The watchdog's sentence, looked up now that both offs are asked
            // and the sources disarmed: a lookup in a lexicon not yet loaded
            // reads files and can trace, and a stalled one must not hold a
            // source that might key again (#1470, repair round 3). A plain
            // lexicon sentence, so it says the same whenever it is looked up.
            Func<string>? outcomeAfterTheOffs = _outcomeAfterTheOffs;
            _outcomeAfterTheOffs = null;
            if (outcomeAfterTheOffs != null)
            {
                try { _pendingKillOutcome = outcomeAfterTheOffs(); }
                catch (Exception ex)
                {
                    Tracing.TraceLineDeferred("PTT: the kill's sentence could not be looked up: " + ex.Message, TraceLevel.Error);
                }
            }

            // 2. If a transmit check is armed, it owns the confirmation and the
            //    words — it is the thing that knows whether a carrier was ever
            //    raised. A no-op when nothing is armed.
            TransmitKillSwitch.Request(TransmitKillSwitch.Source.HostRequest);

            if (!owned) return;

            // 3. Our own bookkeeping, on the thread that owns the timers.
            if (_dispatcher.CheckAccess()) FinishOwnedKill();
            else _dispatcher.BeginInvoke(new Action(FinishOwnedKill));
        }

        /// <summary>
        /// The same kill, with its sentence looked up only once both carriers
        /// have been asked to drop: the system-wide watchdog's, whose sentence
        /// comes from the lexicon, where a first lookup can read files and
        /// write a trace line. Nothing may wait before the offs.
        /// </summary>
        /// <param name="source">Who asked, for the trace.</param>
        /// <param name="spokenOutcomeAfterTheOffs">The sentence to say once the carrier is off, looked up after both offs.</param>
        /// <param name="subject">The sentence's <c>SpeechSubject</c>, or null to declare none.</param>
        public void KillTransmitNow(string source, Func<string> spokenOutcomeAfterTheOffs, string? subject)
        {
            _outcomeAfterTheOffs = spokenOutcomeAfterTheOffs;
            try { KillTransmitNow(source, (string?)null, subject); }
            finally { _outcomeAfterTheOffs = null; }
        }

        /// <summary>
        /// The sentence a kill on this thread looks up once both offs are
        /// asked, or null. Thread-static, so it is the calling thread's own
        /// kill's and no other's; the kill clears it.
        /// </summary>
        [ThreadStatic] private static Func<string>? _outcomeAfterTheOffs;

        /// <summary>
        /// The first step of <see cref="KillTransmitNow(string, string?, string?)"/> and nothing else:
        /// both carriers off, each independently, with no confirmation, no
        /// speech and no bookkeeping. For a caller that must not wait — the
        /// keyboard hook thread, where every keystroke on the machine waits
        /// behind whatever it does (#402) — and for process exit, where a
        /// posted release is lost in a dispatcher that has shut down (#698).
        /// </summary>
        /// <remarks>
        /// Non-blocking by construction: <see cref="FlexBase.Transmit"/> and
        /// <see cref="FlexBase.TxTune"/> enqueue to the radio's command queue.
        /// <see cref="KillTransmitNow"/> is NOT safe from such a caller even
        /// though its remarks say it may run on another thread — that is
        /// thread affinity, not non-blocking: through
        /// <see cref="TransmitKillSwitch.Request"/> it can spend
        /// <see cref="TransmitKillSwitch.ConfirmDownMs"/> in a sleep loop
        /// when a transmit check is armed. A caller that can wait should call
        /// the full kill; this is the one that cannot.
        /// </remarks>
        /// <param name="source">Who asked, for the trace.</param>
        public void DropCarrierNow(string source)
        {
            FlexBase? rig = null;
            try { rig = _getRigControl(); } catch { }
            // Deferred, stamped when queued: this is the drop for a caller that
            // must not wait, so it does not wait on the trace listener either.
            // It says what is asked, not that the carrier dropped: whether it
            // came down is the radio's report, and this line is stamped first.
            Tracing.TraceLineDeferred("PTT: asking the radio to drop both carriers without waiting, by " + source
                              + " (controller state " + State + ")", TraceLevel.Warning);
            TransmitKillSwitch.DropCarrier(rig, TransmitKillSwitch.Carrier.Mox);
            TransmitKillSwitch.DropCarrier(rig, TransmitKillSwitch.Carrier.Tune);
        }

        /// <summary>
        /// The sentence and subject the next <see cref="FinishOwnedKill"/>
        /// speaks, set by the three-argument kill and consumed once. Written
        /// on the killing thread and read on the dispatcher after a post;
        /// a second kill before the first finishes simply wins, which is the
        /// right answer for two sentences about one carrier.
        /// </summary>
        private string? _pendingKillOutcome;
        private string? _pendingKillSubject;

        private void FinishOwnedKill()
        {
            if (State == PttState.Idle) return;
            bool held = State == PttState.PttHold;
            EarconPlayer.HardKillTone();
            string outcome = _pendingKillOutcome ?? Lexicon.Get("audio.ptt.kill_stopped");
            string? subject = _pendingKillSubject;
            _pendingKillOutcome = null;
            _pendingKillSubject = null;
            GoIdle(outcome, forceSpeech: true, subject: subject);
            // #1089: a kill that ends a HELD push to talk ends a hold the
            // operator may still be pressing, exactly as the time limit does
            // (#1020): MainWindow latches it, so a screen reader's next
            // synthetic down keys nothing until a real release. Until this the
            // kill left the key edges believing the hold was still theirs.
            if (held)
            {
                try { HoldEndedByApp?.Invoke("a hard kill ended it"); }
                catch (Exception ex)
                {
                    Tracing.TraceLine("PTT: latching the hold the kill ended failed: " + ex.Message, TraceLevel.Error);
                }
            }
        }

        /// <summary>
        /// Returns a spoken PTT status string for the Speak Status hotkey.
        /// Includes mode (hold/locked) and time remaining when locked.
        /// Returns null when idle (caller uses radio-level TX status instead).
        /// </summary>
        public string? GetSpokenStatus()
        {
            if (State == PttState.Idle)
                return null;

            // Requested, not yet reported (#1419, repair round 4; Codex's
            // re-check): until the radio has reported transmitting for this
            // press, the status says the key is asked for and not reported,
            // never "transmitting". After the report, as before. A key with no
            // radio watch to wait on keeps the old words.
            bool unconfirmed = KeyingUnconfirmed;
            if (State == PttState.PttHold)
                return Lexicon.Get(unconfirmed ? "audio.ptt.status_hold_unconfirmed" : "audio.ptt.status_hold");

            // Locked or warning states — calculate time remaining
            var elapsed = _lockClock.ElapsedSeconds(TransmitClockMs());
            var remaining = Math.Max(0, EffectiveTimeoutSeconds - elapsed);

            string timeLeft;
            if (remaining >= 120)
            {
                int minutes = (int)(remaining / 60);
                int seconds = (int)(remaining % 60);
                timeLeft = seconds > 0
                    ? Lexicon.Get("audio.ptt.remaining_minutes_seconds", ("minutes", minutes), ("seconds", seconds))
                    : Lexicon.Get("audio.ptt.remaining_minutes", ("minutes", minutes));
            }
            else if (remaining >= 60)
            {
                int seconds = (int)(remaining % 60);
                timeLeft = seconds > 0
                    ? Lexicon.Get("audio.ptt.remaining_one_minute_seconds", ("seconds", seconds))
                    : Lexicon.Get("audio.ptt.remaining_one_minute");
            }
            else
            {
                timeLeft = Lexicon.Get("audio.ptt.remaining_seconds", ("seconds", (int)remaining));
            }

            return Lexicon.Get(unconfirmed ? "audio.ptt.status_locked_unconfirmed" : "audio.ptt.status_locked", ("timeLeft", timeLeft));
        }

        /// <summary>
        /// The keying now is one whose line waited for the radio's report, and
        /// the radio has not yet reported transmitting for it (#1419, repair
        /// round 4). False when the key had no radio watch to wait on (the old
        /// words stand) and once it is confirmed.
        /// </summary>
        internal bool KeyingUnconfirmed =>
            State != PttState.Idle && _keyingAskedTheRadio == Keyings && ConfirmedKeying != Keyings;

        /// <summary>The keying whose line was made to wait for the radio's report, 0 for none.</summary>
        private int _keyingAskedTheRadio;

        private bool CanTransmit()
        {
            return _getRadioPowerOn() && _getRigControl() != null;
        }

        /// <summary>
        /// The radio is being torn down and is putting an Audio Check's changes
        /// back (#835, fix round 3): nothing new keys until that has finished.
        /// Only ever refuses a press that would START a transmission; an unkey
        /// is never refused. Said, not silent.
        /// </summary>
        private bool RefusedForTeardown()
        {
            if (_getRigControl()?.TeardownInProgress != true) return false;
            // DRAFT PROSE (#835): awaiting Noel.
            ScreenReaderOutput.Speak(Lexicon.Get("audio.check.teardown_refuses"), VerbosityLevel.Critical, interrupt: true);
            return true;
        }

        /// <summary>Admission for a recording joining an existing transmission; never requests keying.</summary>
        public bool AllowsRecorderPlayback(FlexBase rig) => ReferenceEquals(_getRigControl(), rig) &&
            _getRigControl()?.TeardownInProgress != true &&
            CanTransmit() && !RefuseIfHeldAfterCut("slice playback") &&
            (CanTransmitHereCheck?.Invoke() ?? true);

        // ── Detecting a screen reader that does not deliver held keys (#216) ──
        //
        // JAWS synthesises key-down/key-UP pairs rather than passing a held key
        // through. Measured on Noel's machine 2026-08-24 with Freight Fate's
        // key probe: the pairs arrive roughly 250 ms apart, and the up follows
        // its down almost immediately. NVDA passes an unscripted key straight
        // through, so a hold really is a hold there.
        //
        // If Ctrl+Space is treated that way, a held PTT keys and unkeys about
        // four times a second and the operator — who is holding the key and
        // talking — has no way to know. That is the shape of fault this whole
        // arc has been about: a plausible-looking state rather than an error.
        //
        // DIVISION OF LABOUR, since Sprint 35 Track E: Radios.PttHoldFilter
        // now sits UPSTREAM of this controller (MainWindow's key handlers) and
        // absorbs synthetic pairs before PttUp is ever called — evidence-gated,
        // so a reader that delivers real holds sees no change at all. That
        // filter catches the implausible releases itself, which means THIS
        // detector should now stay at zero forever: it has become the
        // backstop. If it ever fires, a synthetic release got PAST the filter,
        // and that is worth knowing loudly — so it stays, unchanged, as a
        // positive control on the absorber. (Whether JAWS synthesises for the
        // Ctrl+Space chord at all is still unverified; Noel runs JAWS himself
        // when a bug is JAWS-specific, and the filter arms only on evidence,
        // so an unverified machine keeps today's behaviour exactly.)
        private long _pttDownTicks;
        private int _implausibleReleases;

        /// <summary>
        /// Shorter than any human release. A deliberate tap of Ctrl+Space runs
        /// 80 ms or more; a synthetic pair is near zero. Nothing in between is
        /// ambiguous enough to matter.
        /// </summary>
        private const int ImplausibleReleaseMs = 50;

        /// <summary>
        /// How many key-ups arrived too fast to be a human letting go. Zero on
        /// NVDA. Non-zero means the screen reader is synthesising, and every
        /// hold-shaped binding in the app is suspect — not just this one.
        /// </summary>
        public int ImplausiblePttReleases => _implausibleReleases;

        private void NotePttRelease()
        {
            if (_pttDownTicks == 0) return;
            long ms = (Stopwatch.GetTimestamp() - _pttDownTicks) * 1000 / Stopwatch.Frequency;
            _pttDownTicks = 0;
            if (ms >= ImplausibleReleaseMs) return;

            _implausibleReleases++;
            // First occurrence only. If this is real it happens four times a
            // second, and a line per occurrence is the trace flood that has
            // already cost this project two debugging sessions.
            if (_implausibleReleases == 1)
            {
                Tracing.TraceLine("PTT: key-up arrived " + ms + " ms after key-down — too fast to be"
                    + " a human letting go. The screen reader is almost certainly synthesising"
                    + " key-down/key-up pairs rather than passing a held key through (JAWS does"
                    + " this; NVDA does not). Transmit is keying and unkeying while the operator"
                    + " holds the key. Further occurrences counted, not logged.",
                    TraceLevel.Error);
            }
        }

        /// <summary>
        /// The ONE place this controller commands RF. The transmit episode is
        /// told here and only here (plus the external watch), so a transition
        /// that keeps RF on — a held PTT becoming a lock — is the same
        /// transmission by construction, and a future state that calls this
        /// cannot start a new episode by accident.
        /// </summary>
        private void SetTx(bool on) => SetTx(on, safetyStop: false);

        /// <param name="safetyStop">A hard kill or a reflected-power cut
        /// (#1442, repair round 8): the one unkey here that is DELIBERATELY
        /// UNCONDITIONAL, through <see cref="TransmitKillSwitch.DropCarrier"/>,
        /// because a stop for safety must work over a radio report we cannot
        /// trust. It takes the tune carrier down as well as the key (#1492,
        /// ruled by Noel). Every other unkey is our own release of the key
        /// alone, which the rig refuses, then owes, while another station's
        /// carrier is up.</param>
        private void SetTx(bool on, bool safetyStop)
        {
            _rfCommandedOn = on;
            NoteRf();
            var rig = _getRigControl();
            if (rig == null) return;
            // The releases asked so far, as our key goes out (#1419, repair
            // round 2): a later one means the carrier fell because something
            // let go of our key, not because the radio ended it.
            if (on) { try { _releasesAtKey = rig.KeyReleasesAsked; } catch { _releasesAtKey = null; } }
            // A key going out starts a transmission no safety stop has unkeyed.
            if (on) _safetyUnkeyAsked = false;
            // A safety stop asks nothing (the named list in
            // OwnReleaseInventoryTests). A release at teardown or at a dropped
            // connection unkeys only this client's own carrier on the
            // connection it was asked on (#596 N1, #861 B2). Every other unkey
            // is the setter's, our own release on the current connection
            // (#1442, repair round 8).
            if (!on && safetyStop)
            {
                // Both carriers, the key's first (#1492, ruled by Noel, J5:
                // "drop both"): the operator is told they are no longer
                // transmitting, so a tune carrier of ours comes off too, as it
                // does for the emergency kill. The tune's off writes nothing
                // when no tune of ours is up.
                TransmitKillSwitch.DropCarrier(rig, TransmitKillSwitch.Carrier.Mox);
                TransmitKillSwitch.DropCarrier(rig, TransmitKillSwitch.Carrier.Tune);
                _safetyUnkeyAsked = true;
            }
            else if (!on && _unkeyOwnCarrierOnly) rig.UnkeyOwnCarrier("push to talk released at " + _releaseWhy);
            else rig.Transmit = on;
        }

        /// <summary>
        /// A safety stop's unkey, the key's off and then the tune carrier's,
        /// asked BEFORE its trace line, earcon and words:
        /// the time limits and the reflected-power cut. Exactly the unkey
        /// <see cref="GoIdle"/> asks for a safety stop, on the same radio and
        /// thread, so what is unkeyed does not change; nothing that can wait on
        /// the trace listener, the disk or an audio device comes before it.
        /// GoIdle then does not ask it a second time (#1470, repair round 3):
        /// <see cref="_safetyUnkeyAsked"/> tells it this stop's unkey is asked.
        /// </summary>
        private void AskTheSafetyStopsUnkeyFirst() => SetTx(false, safetyStop: true);

        /// <summary>
        /// A safety stop's unkey has been asked since our key last went out:
        /// set where <see cref="SetTx(bool, bool)"/> asks it, cleared when a
        /// key goes out and by every <see cref="GoIdle"/>. A safety stop's
        /// GoIdle that finds it set does its bookkeeping without a second
        /// unconditional off, which would read the rig again and could drop a
        /// new key, or another station's carrier, that came up in between
        /// (both of the round 2 rechecks).
        /// </summary>
        private bool _safetyUnkeyAsked;

        /// <summary>The rig's release count when our key last went out; null when it could not be read.</summary>
        private long? _releasesAtKey;

        /// <summary>A release of our key was asked for since it went out: a kill, a send's release, a teardown (#1419, repair round 2).</summary>
        private bool ReleaseAskedSinceOurKey()
        {
            try { return _releasesAtKey is { } at && _getRigControl() is { } rig && rig.KeyReleasesAsked != at; }
            catch { return false; }
        }

        /// <summary>While set, <see cref="SetTx"/>'s unkey is <see cref="FlexBase.UnkeyOwnCarrier"/>.</summary>
        private bool _unkeyOwnCarrierOnly;
        private string _releaseWhy = "";

        /// <summary>
        /// The application is tearing the radio down (a disconnect, a radio
        /// switch, exit, power-off): to Idle from any state, which drops this
        /// controller's command to transmit and stops its timers, with an
        /// unkey that touches only this client's own carrier (#596 N1, #861
        /// B2). Escape's ordinary unlock is unchanged.
        /// </summary>
        public void ReleaseForTeardown()
        {
            ForgetEdgeTones();
            if (State == PttState.Idle) return;
            _unkeyOwnCarrierOnly = true;
            _releaseWhy = "teardown";
            try { GoIdle(ReceivingWords()); }
            finally { _unkeyOwnCarrierOnly = false; }
        }

        /// <summary>
        /// RF is on when this controller has keyed, an external transmit it
        /// watches is up, the radio reports transmitting, the tune carrier is
        /// up or the ATU is tuning (Astra B6: every allowed RF source). The
        /// episode advances only on the OFF-to-ON edge of that, inside
        /// <see cref="Radios.Speech.TransmitEpisode"/>.
        /// </summary>
        private void NoteRf() => _transmitEpisode.RfIs(_rfCommandedOn || _externalWatchers > 0 || _radioReportsTransmit || _tuneCarrierOn || _atuTuning);

        // -------------------------------------------------------------------
        // Public actions (called from key handlers)
        // -------------------------------------------------------------------

        /// <summary>
        /// Ctrl+Space KeyDown — begin PTT hold (TX on while key held).
        /// </summary>
        public void PttDown()
        {
            // One key only, whatever happens below: a press refused here does
            // not leave the next press quiet.
            bool quietLine = QuietNextKeyingLine;
            QuietNextKeyingLine = false;
            if (!CanTransmit()) return;
            if (State == PttState.Idle && RefusedForTeardown()) return;

            // An Audio Check holds the transmitter (#1444, repair round nine,
            // Codex's twelfth recheck, blocking 1): a press that would key is
            // refused and says why, before "Transmitting" could be said. Only
            // from Idle; a release is never refused. The rig asks again.
            if (State == PttState.Idle && ZeroPowerDoors.RefuseKeyWhileCheckHolds(_getRigControl(), "push to talk")) return;

            // The hold after a reflected-power cut (#571): a press that would
            // start a transmission does not, and says why. Only from Idle —
            // a down while already transmitting keys nothing anyway.
            if (State == PttState.Idle && RefuseIfHeldAfterCut("push to talk")) return;

            // No callsign, no transmit (#335). Only from Idle: a key-down while
            // already transmitting keys nothing, and a release is never refused.
            if (State == PttState.Idle && ZeroPowerDoors.RefuseNoCallsign(_getRigControl(), "push to talk")) return;

            // A rig reading 0 watts (#859). Not the hold: its own rule and state.
            if (State == PttState.Idle && ZeroPowerDoors.RefuseTransmit(_getRigControl(), "push to talk")) return;

            // Another station holds this radio's transmitter (#911): the radio
            // refuses our key, and nothing tells us, so a key now would claim
            // "Transmitting" over someone else's carrier. Refused up front, on
            // a clear reading only. Only from Idle: a release is never refused.
            if (State == PttState.Idle && RefuseWhileAnotherStationTransmits("push to talk")) return;

            // The transmit rules: the TX band lockout's frequency and mode
            // (#1310). The sentence says what was wrong and which setting refused.
            // Only from Idle, like its neighbours (repair round 1): a repeat
            // key-down while held keys nothing, and a refusal said then would
            // be said over a carrier that stays up.
            if (State == PttState.Idle && TransmitRulesRefusal() is { } rulesRefusal)
            {
                ScreenReaderOutput.Speak(rulesRefusal, VerbosityLevel.Critical, interrupt: true,
                    subject: Radios.Speech.SpeechSubject.TransmitKeyRefused);
                EarconPlayer.Warning2Beep();
                return;
            }

            // The radio already says it will not transmit here (#1419, ruled by
            // Noel 2026-12-16 13:59): refused at the press, with the radio's
            // reason, and no key is sent at all. Only from Idle, like its
            // neighbours; a held key is latched, as the watch's release is.
            if (State == PttState.Idle && RefuseFromTheRadiosReading("push to talk", held: true)) return;

            if (State == PttState.Idle)
            {
                _pttDownTicks = Stopwatch.GetTimestamp();   // #216, see NotePttRelease
                Keyings++;
                State = PttState.PttHold;
                // Every owed falling tone is void BEFORE the key is asked for
                // (repair round 5, Codex's #863 N2): a payment already under
                // way finishes first, and none starts after. One the radio's
                // own over still holds is kept aside (#1392, repair round 1).
                SetEdgeTonesAsideForOurKey();
                // The radio may still refuse this key (#1419). Opened BEFORE the
                // write, so a warning the radio sends at once is held for this
                // watch and not said beside it (repair round 1).
                OpenRadioRefusalWatch();
                SetTx(true);   // RF off to on: a new transmission, and every sentence about the last one's end is now history
                NoteKeyOrigin();
                StartFreshAudioSample();
                // The tone acknowledges the press at once; "Transmitting" and the
                // status wait for the radio's own report (#1419, ruled 2026-12-16
                // 13:59), except with no radio to ask.
                KeyDownTone();
                if (!KeyingLineWaitsForTheRadio(quietLine))
                {
                    _updateStatusDisplay?.Invoke(Lexicon.Get("audio.ptt.display_transmitting"));
                    SpeakKeyDownFirstLine(TransmittingWords(), quietLine);
                    if (!CheckNarratesThisKeying) SpeakKeyDownExtra();
                }
                _healthReflectedWarned = false;
                _reflectedRun.Reset();
                _healthTxSeconds = 0;
                // A held PTT used to get NO transmit monitoring at all — the
                // tick returned early and stopped its own timer. That was fine
                // while every check was about an unattended lock, and stops
                // being fine the moment one of them is about the hardware.
                StartAlcTimer();
                // And a held key has the lock's limit now (#1020): warnings
                // 30, 15 and 5 seconds before fifteen minutes from its first
                // press, then the kill.
                BeginHoldLimit();
                Tracing.TraceLine("PTT: Hold started", TraceLevel.Info);
            }
            // If already locked/warning, ignore key-down (don't double-TX)
        }

        /// <summary>
        /// Ctrl+Space KeyUp — end PTT hold (return to RX).
        /// </summary>
        public void PttUp()
        {
            if (State == PttState.PttHold)
            {
                // Record BEFORE going idle: a release too fast to be human
                // means the screen reader is synthesising pairs (#216). The
                // release still happens — detection only, no behaviour change.
                NotePttRelease();
                // A release, so a down inside the hold filter's longest bridge
                // continues this hold's clock (#1020): a screen reader's
                // release-and-press pair is one hold. In a warning or not, a
                // release always unkeys: the hold's warnings are a stage of
                // the hold, never a state of their own, so this branch is
                // the only one a released key needs (trap 1 of #1020).
                _holdSpan.NoteRelease(HoldClockMs());
                _holdStageAtRelease = _holdStage;
                _holdReleasing = true;
                try { GoIdle(ReceivingWords(), confirmReceive: true); }
                finally { _holdReleasing = false; }
            }
            // If locked/warning, key-up does nothing (still locked)
        }

        /// <summary>
        /// Shift+Space — toggle TX lock.
        /// If idle, lock TX on. If locked/warning, unlock.
        /// </summary>
        public void ToggleLock()
        {
            if (!CanTransmit() && State == PttState.Idle) return;
            if (State == PttState.Idle && RefusedForTeardown()) return;

            // An Audio Check holds the transmitter (#1444, repair round nine):
            // the lock would key (from Idle) or ask a new key over a held press,
            // so an operator's lock is refused; the check's own key
            // (_keyingForCheck) is the one key the hold lets through. An unlock
            // is never refused.
            if ((State == PttState.Idle || State == PttState.PttHold) && !_keyingForCheck
                && ZeroPowerDoors.RefuseKeyWhileCheckHolds(_getRigControl(), "the lock key")) return;

            // The hold after a reflected-power cut (#571): from Idle this press
            // would key, so it is refused and repeats why the transmission was
            // stopped. The 2026-10-21 case exactly: the cut had unlocked, and a
            // Shift+Space 149 ms later read as "lock" and keyed 25 W back into
            // the empty port. An unlock (any transmitting state) is never
            // refused — the hold only ever stops RF, never keeps it on.
            if (State == PttState.Idle && RefuseIfHeldAfterCut("the lock key")) return;

            // No callsign, no transmit (#335). NOT exempting a check's own key
            // (_keyingForCheck), unlike the zero-power rule below: Noel ruled
            // that the gate covers the checks too (2026-11-08, nap question
            // J1). A check refused here is told so by its own start path, which
            // already handles a refused KeyForCheck and rolls back. Only from
            // Idle, so an unlock is never refused.
            if (State == PttState.Idle && ZeroPowerDoors.RefuseNoCallsign(_getRigControl(), "the lock key")) return;

            // A rig reading 0 watts (#859). An operator's press only: a check
            // keys through KeyForCheck, and Test your microphone is at zero by
            // ruling. An unlock is never refused.
            if (State == PttState.Idle && !_keyingForCheck
                && ZeroPowerDoors.RefuseTransmit(_getRigControl(), "the lock key")) return;

            // Another station holds this radio's transmitter (#911): the lock
            // said "Transmitting, locked" and went Locked while the radio
            // refused its key. Refused up front, on a clear reading only, and
            // only from Idle, so the operator's own unlock is never refused. A
            // check's own key is left to the check's start path (#910).
            if (State == PttState.Idle && !_keyingForCheck
                && RefuseWhileAnotherStationTransmits("the lock key")) return;

            // The radio already says it will not transmit here (#1419, ruled by
            // Noel 2026-12-16 13:59): refused at the press, no key sent. A
            // check's own key too: it then sees nothing keyed and rolls back.
            if (State == PttState.Idle && RefuseFromTheRadiosReading("the lock key", held: false)) return;

            if (State == PttState.Idle || State == PttState.PttHold)
            {
                EnterLocked();
            }
            else
            {
                // Any TX state — unlock
                GoIdle(ReceivingWords(), confirmReceive: true);
            }
        }

        /// <summary>
        /// Does the radio clearly report another station transmitting on it?
        /// Read-only. Replaced by tests, which have no radio. False whenever
        /// the reading is missing or unclear: unknown is never a refusal.
        /// </summary>
        internal Func<FlexBase?, bool> AnotherStationTransmitting { get; set; } = rig =>
        {
            try { return rig != null && rig.ReadTuneStanding().AnotherStationTransmitting; }
            catch { return false; }
        };

        /// <summary>
        /// One <see cref="FreshPressGate"/> per door for the another-station
        /// refusal, so a held key says it once. Its OWN instances, under its own
        /// door names: ZeroPowerDoors keys its gates by the bare "push to talk"
        /// and "the lock key", and sharing one would silence a different
        /// refusal said within its window.
        /// </summary>
        private readonly Dictionary<string, FreshPressGate> _anotherStationGates = new();

        /// <summary>For tests: the clock presses of the another-station refusal are told apart by.</summary>
        internal Func<long> RefusalClock { get; set; } = () => Environment.TickCount64;

        /// <summary>
        /// For tests: told each door whose another-station refusal is SAID
        /// (tone and sentence). The speech history folds a sentence said twice
        /// into one, so it cannot count them.
        /// </summary>
        internal Action<string>? AnotherStationRefusalSaid { get; set; }

        /// <summary>
        /// Refuse a key from Idle while another station holds the transmitter,
        /// saying why with the warning tone first. True when refused. Keys
        /// nothing, writes nothing to the radio.
        /// </summary>
        /// <remarks>
        /// <b>One press, one answer.</b> A held key reaches here again on every
        /// repeat, and under JAWS a hold arrives as down and up pairs about
        /// 250 ms apart: nine tones and sentences in three seconds, each
        /// cutting the last (#911's harness, #1022 item 2). Every repeat is
        /// still refused; only the tone and the sentence pass the fresh-press
        /// gate, as the zero-power refusal's do. The gate is asked only on the
        /// refusal branch and never decides the return value, so it cannot
        /// delay or block a release or an unlock, which never come here.
        /// </remarks>
        internal bool RefuseWhileAnotherStationTransmits(string door)
        {
            if (!AnotherStationTransmitting(SafeRig())) return false;
            // DRAFT PROSE, awaiting Noel.
            SayRefusedOncePerPress(door, "the radio reports another station transmitting on it, "
                + "so a key from here would be refused by the radio and claim a transmission that is not ours",
                Lexicon.Get("audio.ptt.another_station_transmitting"));
            return true;
        }

        /// <summary>
        /// The tone and the sentence of a refusal <paramref name="door"/> has
        /// made, once per press. Decides nothing. A recorded message refuses on
        /// less than a named station (#1590), and says so through here too.
        /// </summary>
        internal void SayRefusedOncePerPress(string door, string because, string sentence)
        {
            Tracing.TraceLine("PTT: " + door + " refused: " + because, TraceLevel.Warning);
            if (!AnotherStationRefusalIsNew(door)) return;   // refused again, nothing said
            AnotherStationRefusalSaid?.Invoke(door);
            EarconPlayer.Warning2Beep();
            ScreenReaderOutput.Speak(sentence, Radios.Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical,
                subject: Radios.Speech.SpeechSubject.TransmitKeyRefused);
        }

        private bool AnotherStationRefusalIsNew(string door)
        {
            lock (_anotherStationGates)
            {
                if (!_anotherStationGates.TryGetValue(door, out FreshPressGate? gate))
                    _anotherStationGates[door] = gate = new FreshPressGate();
                return gate.NewRefusal(RefusalClock());
            }
        }

        /// <summary>
        /// A check keys: everything the lock key does, except that it is not an
        /// operator's press, so a rig at 0 watts is not a reason to refuse it. A
        /// check decides its own power first, and only Test your microphone
        /// stays at zero, by ruling (<see cref="RadioPowerFloor.IsZeroWattException"/>).
        /// The teardown and the hold after a cut still answer it.
        /// </summary>
        public void KeyForCheck()
        {
            _keyingForCheck = true;
            try { ToggleLock(); }
            finally { _keyingForCheck = false; }
        }

        private bool _keyingForCheck;

        /// <summary>
        /// The radio's connection fell (#596; Noel, 2026-10-18: "if the radio
        /// drops, so should the key"). Whatever this controller was doing,
        /// held, locked or warning, it goes to Idle, and the operator is told
        /// why with the warning tone first, because they are talking into
        /// dead air and the key dropping is the only other cue they get. On a
        /// station with transmit sounds off, that cue is silent and the
        /// sentence carries it all.
        /// </summary>
        /// <param name="sentence">What happened, already worded. The caller
        /// owns it, because the same sentence is said when the radio was keyed
        /// by something other than this controller.</param>
        /// <returns>True when the controller was transmitting and has been
        /// released, which means the sentence has been said.</returns>
        /// <remarks>
        /// <see cref="GoIdle"/>'s unkey write goes to a connection that is
        /// gone, which is harmless: it is an unkey, and the queue that carries
        /// it traps a dead radio's exception.
        /// </remarks>
        public bool DropWithConnection(string sentence)
        {
            ForgetEdgeTones();
            if (State == PttState.Idle) return false;
            Tracing.TraceLine($"PTT: the connection fell while {State}; the key drops with it", TraceLevel.Warning);
            EarconPlayer.WarningAlarmTone();
            // Its unkey is this client's own carrier only (#596 N4): on a
            // radio object reused by a reconnect, a queued xmit 0 must not
            // reach whoever transmits on the new connection.
            _unkeyOwnCarrierOnly = true;
            _releaseWhy = "a dropped connection";
            try
            {
                GoIdle(sentence, forceSpeech: true,
                       subject: Radios.Speech.SpeechSubject.TransmitDroppedWithConnection);
            }
            finally { _unkeyOwnCarrierOnly = false; }
            return true;
        }

        /// <summary>
        /// The key-down tone (#863, ruled by Noel 2026-11-03): the three-note
        /// tone when this transmission goes out on a slice other than the
        /// selected one and the operator has not turned that notice off, the
        /// ordinary rising pair otherwise (under the chirp switch, as before).
        /// The choice is remembered, so the key-up answers in the same family.
        /// </summary>
        private void KeyDownTone()
        {
            _keyedElsewhere = Radios.TransmitSliceNotice.PlaysTones(_getRigControl(), _config.ChirpEnabled);
            // Whether the press joined an over the radio already sounded, read
            // where the press first set the owed tones aside (repair round 2).
            bool joined = _pressJoinedOver;
            _pressJoinedOver = false;
            // This key owns its own key-up tone now, whatever a taken-over
            // send or a VOX send owed (#863 R3); a radio over's is kept aside
            // until this key is known to have gone out (#1392, repair round 1).
            ForgetEdgeTones(carryRadioOver: true);
            // A key on the selected slice ends a remembered split, whichever
            // door it came through (#863, Codex's re-check F1).
            try { Radios.TransmitSliceNotice.KeyedWithoutNotice(_getRigControl()); } catch { }
            // Our press joined a transmission the radio already holds and has
            // already sounded (a hand microphone, a foot switch, VOX): one
            // carrier, one rising tone (#1392, repair round 2, Codex's re-check).
            if (joined)
            {
                Tracing.TraceLine("PTT: our key joins a transmission the radio already holds and has already sounded;"
                    + " no second rising tone", TraceLevel.Info);
                return;
            }
            if (_keyedElsewhere || _config.ChirpEnabled) KeyDownTonesPlayed++;
            if (_keyedElsewhere) EarconPlayer.TxElsewhereStartTone();
            else if (_config.ChirpEnabled) EarconPlayer.TxStartTone();
        }

        /// <summary>For tests: how many rising tones this controller's own keys played.</summary>
        internal int KeyDownTonesPlayed { get; private set; }

        /// <summary>Serialises the settled self-keyed decision with this controller's own key-down (#1392, repair round 2).</summary>
        private readonly object _selfKeyedGate = new();

        /// <summary>The press now keying found an over the radio holds and already sounded (#1392, repair round 2).</summary>
        private bool _pressJoinedOver;

        /// <summary>
        /// A new key of ours sets every owed edge tone aside, BEFORE the key is
        /// asked for (#863 N2), serialised with the settled decision about a
        /// carrier the radio keyed itself (#1392, repair round 2, Codex's
        /// re-check): that decision has either finished, so its rising tone has
        /// played and its falling tone is owed and kept aside here, or it runs
        /// after this, finds our key and stays silent. A debt is never
        /// registered between the two, where the release would lose it.
        /// </summary>
        private void SetEdgeTonesAsideForOurKey()
        {
            lock (_selfKeyedGate) _pressJoinedOver = ForgetEdgeTones(carryRadioOver: true);
        }

        /// <summary>
        /// The key-up in the family the key-down chose, OWED to the radio's own
        /// report that it is back in receive (ruled by Noel 2026-11-04 22:24 and
        /// 22:26, before repair round 4): every falling transmit cue, the
        /// three notes and the ordinary chirp alike, means "really off the
        /// air". Our release only asks the radio to unkey; the tone waits for
        /// its answer, with no delay of our own on top.
        /// </summary>
        private void KeyUpTone()
        {
            bool elsewhere = _keyedElsewhere;
            _keyedElsewhere = false;
            // Owed for THIS key (repair round 9): anchored to its own written ON
            // and OFF, and void once a tune or a send is asked for since. A key
            // that was never asked (refused) transmitted nothing and owes nothing.
            var key = _key;
            _key = null;
            if (!elsewhere && !_config.ChirpEnabled) return;
            if (key == null)
            {
                Tracing.TraceLine("PTT: no falling " + (elsewhere ? "three-note tone" : "chirp")
                    + " is owed: this transmission's key was never asked for, so nothing was transmitted", TraceLevel.Info);
                // A radio over this press joined is still owed its own (#1392, repair round 1).
                FallingTone? over;
                lock (_edgeToneLock) { over = _carriedOverStop; _carriedOverStop = null; }
                if (over is { } family) OweStopToneAtRealReceive(family);
                return;
            }
            OweStopToneAtRealReceive(elsewhere ? FallingTone.Elsewhere : FallingTone.Chirp, ownKey: key);
        }

        /// <summary>Which falling cue a debt plays: the three notes or the ordinary two.</summary>
        private enum FallingTone { Elsewhere, Chirp }

        /// <summary>This transmission's key-down played the three-note tone.</summary>
        private bool _keyedElsewhere;

        // ── The tri-tones on the radio's own edges (#863) ──────────────────
        //
        // ONE owner for a falling tri-tone this controller did not key for
        // itself, and for a rising one owed to a radio edge. Two routes reach
        // it:
        //
        // - A send on another slice taken over by a hand mic or foot switch
        //   (repair round 2, R3). Its carrier stays up under the operator, so
        //   the falling tone is owed to the REAL unkey. Repair round 3 (Codex's
        //   second re-check, B1): round 2 paid it on NoteRadioTransmit(false),
        //   which follows FlexLib's Mox, and Mox falls the moment our own
        //   software key is withdrawn while the hand mic still holds the
        //   carrier. "You stopped transmitting" was then false. It is now paid
        //   only when the radio really receives: our cached Transmit false AND
        //   the interlock out of transmit, on the same connection
        //   (FlexBase.WhenReallyReceiving, the wait the monitor and VOX
        //   releases already use).
        // - A box-off voice message released to VOX (ruled by Noel 2026-11-04
        //   before repair round 3): the rising tone when the radio reports it
        //   keyed, the falling one when it really receives. Nothing waits on
        //   these tones, so VOX is never delayed.
        //
        // A generation voids every older debt: a key this controller makes
        // (KeyDownTone), a drop and a teardown take the tones over or end them.

        // Repair round 4 (ruled by Noel 2026-11-04 22:24 and 22:26): this owner
        // now holds EVERY falling transmit cue, both families, including this
        // controller's own key-up and a send's own end (VoiceMessageSender
        // hands its debt here). One owner per debt: a debt carries its family
        // and its generation, and a newer one voids it.
        //
        // NO REPORT, NO TONE (the design for Noel's review). A falling cue is
        // played only on the radio's own receive report on the connection it
        // was owed on: FlexBase.WhenReallyReceiving, which needs our cached
        // Transmit false AND a recognised receive report on that still-live
        // connection. If the report never comes, nothing plays: the connection
        // ending or being replaced ends the debt silently (traced), a key of
        // this controller's voids it, and a carrier that never falls keeps it
        // waiting, silent. Never a timed tone: a tone on a timer would be a
        // claim the radio has not made.

        private readonly object _edgeToneLock = new();
        private long _edgeToneGeneration;
        private bool _edgeStopOwed;
        private FallingTone _edgeStopFamily;
        /// <summary>The owed falling tone is for a carrier the radio holds, not for a key of ours.</summary>
        private bool _edgeStopForRadioCarrier;
        /// <summary>
        /// A radio-started over's falling tone, kept across a key of ours that
        /// joined that over (#1392, repair round 1): if our key never went out
        /// (the radio was already transmitting, so its ON was never written),
        /// no carrier of ours replaced the over's, and its tone is owed again.
        /// </summary>
        private FallingTone? _carriedOverStop;
        private bool _edgeStartOwed;
        private int _edgeStopTonesPlayed;
        private int _chirpStopTonesPlayed;
        private int _edgeStartTonesPlayed;

        /// <summary>For tests: a falling tri-tone is still owed to the radio's real receive.</summary>
        internal bool ElsewhereStopOwed { get { lock (_edgeToneLock) return _edgeStopOwed; } }

        /// <summary>For tests: a rising tri-tone is owed to the radio's report that it keyed.</summary>
        internal bool ElsewhereStartOwed { get { lock (_edgeToneLock) return _edgeStartOwed; } }

        /// <summary>For tests: how many owed falling tri-tones this controller has played.</summary>
        internal int ElsewhereStopTonesPlayed { get { lock (_edgeToneLock) return _edgeStopTonesPlayed; } }

        /// <summary>For tests: how many owed ordinary falling chirps this controller has played.</summary>
        internal int ChirpStopTonesPlayed { get { lock (_edgeToneLock) return _chirpStopTonesPlayed; } }

        /// <summary>For tests: an ordinary falling chirp is owed to the radio's real receive.</summary>
        internal bool ChirpStopOwed { get { lock (_edgeToneLock) return _edgeStopOwed && _edgeStopFamily == FallingTone.Chirp; } }

        /// <summary>
        /// For tests: when set, every falling tone actually handed to the
        /// earcon player is added here by its earcon's name, in order, at the
        /// call itself, so a test sees the submission and not only the
        /// accounting. Null in production, so nothing grows over a session.
        /// </summary>
        internal System.Collections.Generic.List<string>? FallingTonesSubmitted { get; set; }

        /// <summary>For tests: how many owed rising tri-tones this controller has played.</summary>
        internal int ElsewhereStartTonesPlayed { get { lock (_edgeToneLock) return _edgeStartTonesPlayed; } }

        /// <summary>Every owed edge tone is void: a key of ours, a drop or a teardown has them now.</summary>
        /// <param name="carryRadioOver">A key of ours (push to talk, the lock):
        /// an owed tone for a carrier the RADIO still holds (a hand microphone,
        /// a foot switch, VOX) is kept aside rather than dropped, for
        /// <see cref="PayStopToneCore"/> to owe again if our key never goes
        /// out (#1392, repair round 1). A drop or a teardown passes false and
        /// forgets that too.</param>
        /// <returns>True when a radio over's falling tone was carried (#1392,
        /// repair round 2): our key joins a transmission the radio already
        /// holds and has already sounded.</returns>
        private bool ForgetEdgeTones(bool carryRadioOver = false)
        {
            bool unpaid;
            bool carried = false;
            FallingTone family;
            lock (_edgeToneLock)
            {
                unpaid = _edgeStopOwed;
                family = _edgeStopFamily;
                if (!carryRadioOver) _carriedOverStop = null;
                else if (unpaid && _edgeStopForRadioCarrier && _radioReportsTransmit)
                {
                    _carriedOverStop = family;
                    carried = true;
                }
                _edgeToneGeneration++;
                _edgeStopOwed = false;
                _edgeStopForRadioCarrier = false;
                _edgeStartOwed = false;
            }
            if (carried)
                Tracing.TraceLine("PTT: the falling " + (family == FallingTone.Elsewhere ? "three-note tone" : "chirp")
                    + " of the radio's own transmission is kept: our key joined that transmission, and if our key never"
                    + " goes out it is owed again to the radio's receive", TraceLevel.Info);
            // No report, no tone, and a line saying so (the design for Noel's
            // review): the radio never reported receive for that transmission
            // before a newer key, a drop or a teardown took the tones over.
            else if (unpaid)
                Tracing.TraceLine("PTT: the falling " + (family == FallingTone.Elsewhere ? "three-note tone" : "chirp")
                    + " was NOT played: the radio had not reported receive for that transmission before a newer key,"
                    + " a drop or a teardown", TraceLevel.Info);
            return carried;
        }

        /// <summary>This controller's own key, read back from the rig right after it was asked (repair round 9); null when the ask was refused.</summary>
        private Radios.FlexBase.OwnKey? _key;

        private void NoteKeyOrigin()
        {
            try { _key = _getRigControl()?.KeyAskedOnThisThread; } catch { _key = null; }
            _refusalWatchKey = _key;
        }

        /// <summary>
        /// The key the open refusal watch answers (#1419, repair round 3): its
        /// "Transmitting" is credited only on a Transmitting report that came
        /// after THIS key's own ON was written
        /// (<see cref="FlexBase.RadioReportsTransmittingFor"/>). Kept apart from
        /// <see cref="_key"/>, which the release hands to the falling tone, so a
        /// short press is still answered after its release.
        /// </summary>
        private Radios.FlexBase.OwnKey? _refusalWatchKey;

        /// <summary>A further ask on a transmission already ours: it carries the release's cue, when the rig took it.</summary>
        private void NoteContinuedKey()
        {
            try
            {
                var asked = _getRigControl()?.KeyAskedOnThisThread;
                if (asked != null) _key = _refusalWatchKey = asked;
            }
            catch { }
        }

        /// <summary>
        /// Owe a falling tone to the radio's real receive. When the radio
        /// already really receives, it plays now, so a hand-off after the
        /// carrier fell waits for no further notification.
        /// </summary>
        /// <param name="origin">The count of transmissions asked for at the
        /// ORIGIN of the transmission this debt is about (repair round 7,
        /// Codex's #863 S2): this controller's own key, or, when null, the
        /// rig's latest reported carrier rise. Never the count when the debt
        /// happens to be made: a deferred notification can arrive after a
        /// newer tune or send was asked for, and must not adopt it.</param>
        /// <param name="ownKey">A key WE asked for (repair round 9): the debt is
        /// anchored to its written ON and OFF instead of to report numbers.</param>
        private void OweStopToneAtRealReceive(FallingTone family, long? generation = null, long? origin = null,
            Radios.FlexBase.OwnKey? ownKey = null)
        {
            long gen;
            lock (_edgeToneLock)
            {
                gen = generation ?? ++_edgeToneGeneration;
                if (gen != _edgeToneGeneration) return;
                _edgeStopOwed = true;
                _edgeStopFamily = family;
                _edgeStopForRadioCarrier = ownKey == null;
                // Another radio carrier's debt replaces any kept-aside one;
                // our own key's debt keeps it, for the never-went case.
                if (ownKey == null) _carriedOverStop = null;
            }
            FlexBase? rig = null;
            try { rig = _getRigControl(); } catch { }
            if (rig == null) { PayStopTone(gen, sameConnection: false, submitIfStillReceiving: null); return; }
            // Given up quietly once a newer debt replaces this one, so a carrier
            // held for a long time does not collect waits behind it.
            if (ownKey != null)
            {
                rig.WhenReallyReceiving((same, submitIfStillReceiving) => PayStopTone(gen, same, submitIfStillReceiving, ownKey),
                    () => StillOwed(gen), ownKey);
                return;
            }
            long from = origin ?? rig.LastCarrierOrigin;
            rig.WhenReallyReceiving((same, submitIfStillReceiving) => PayStopTone(gen, same, submitIfStillReceiving), () => StillOwed(gen), from);
        }

        private bool StillOwed(long generation)
        {
            lock (_edgeToneLock) return _edgeStopOwed && generation == _edgeToneGeneration;
        }

        /// <summary>For tests: called when a payment has finished, paid or not, after its submission (repair round 8, Codex's T3).</summary>
        internal Action? AfterFallingTonePaymentForTests { get; set; }

        /// <summary>
        /// The radio reported receive on the connection the tone was owed on
        /// (or that connection went): the owed falling tone plays once, in its
        /// family, unless something newer took it over. A connection that went
        /// first ends it silently, with a trace. Any thread.
        /// </summary>
        /// <param name="submitIfStillReceiving">The wait's final step (repair
        /// rounds 5 and 6): it runs the hand-over only if the radio is still
        /// receiving for this transmission, as one step against every new key
        /// this process asks for and every report the transport publishes.
        /// Null when there is no rig.</param>
        private void PayStopTone(long generation, bool sameConnection, Func<Action, bool>? submitIfStillReceiving,
            Radios.FlexBase.OwnKey? ownKey = null)
        {
            try { PayStopToneCore(generation, sameConnection, submitIfStillReceiving, ownKey); }
            finally { AfterFallingTonePaymentForTests?.Invoke(); }
        }

        private void PayStopToneCore(long generation, bool sameConnection, Func<Action, bool>? submitIfStillReceiving,
            Radios.FlexBase.OwnKey? ownKey)
        {
            // Our ON never went out (round 9): nothing was transmitted, no cue is owed.
            if (ownKey != null && ownKey.NeverWent)
            {
                FallingTone? carried = TakeCarriedOverStop(generation);
                NotPaid(generation, "our key for that transmission never went out, so nothing was transmitted");
                // But the radio's own over that our key joined is still owed
                // its falling tone (#1392, repair round 1): no carrier of ours
                // replaced it. Owed afresh, from now, to the radio's receive.
                if (carried is { } over)
                {
                    long from = 0;
                    try { from = _getRigControl()?.TransmissionsAsked ?? 0; } catch { }
                    Tracing.TraceLine("PTT: our key never went out, so the radio's own transmission it joined is owed its falling "
                        + (over == FallingTone.Elsewhere ? "three-note tone" : "chirp") + " again", TraceLevel.Info);
                    OweStopToneAtRealReceive(over, origin: from);
                }
                return;
            }
            if (!sameConnection || submitIfStillReceiving == null)
            {
                NotPaid(generation, "the connection it was owed on ended before the radio reported receive");
                return;
            }
            // The last check and the hand-over are ONE step (repair round 6,
            // Codex's #863 S1): under the transport's dispatch gate (the radio's
            // reports, our record of them, the connection's changes), the
            // falling cue's gate (every key this process asks for: push to
            // talk, the lock, sends, checks, tune), and this controller's own
            // tone lock (a key-down's void, repair round 5's N2). A new
            // transmission, visible to this process, therefore either fails
            // that check or comes after the tone was handed to the player.
            bool stood;
            try { stood = submitIfStillReceiving(() => HandOverUnderLock(generation)); }
            catch { stood = false; }
            if (!stood)
                NotPaid(generation, "between the radio's receive report and the tone, a new transmission was asked for,"
                    + " the radio reported a carrier again, or its connection went");
        }

        /// <summary>The kept-aside radio over's tone, if this debt is still the current one; taken, so it is owed once.</summary>
        private FallingTone? TakeCarriedOverStop(long generation)
        {
            lock (_edgeToneLock)
            {
                if (!_edgeStopOwed || generation != _edgeToneGeneration) return null;
                var carried = _carriedOverStop;
                _carriedOverStop = null;
                return carried;
            }
        }

        /// <summary>Hand the owed tone to the player, if it is still this debt's, under the tone lock.</summary>
        private void HandOverUnderLock(long generation)
        {
            lock (_edgeToneLock)
            {
                if (!_edgeStopOwed || generation != _edgeToneGeneration) return;
                var family = _edgeStopFamily;
                _edgeStopOwed = false;
                _carriedOverStop = null;   // one falling tone for the one continuous carrier
                if (family == FallingTone.Elsewhere) _edgeStopTonesPlayed++;
                else _chirpStopTonesPlayed++;
                var submitted = FallingTonesSubmitted;
                if (submitted != null)
                    lock (submitted)
                        submitted.Add(family == FallingTone.Elsewhere ? nameof(EarconPlayer.TxElsewhereStopTone) : nameof(EarconPlayer.TxStopTone));
                // Handing a tone to the player only queues it to the mixer;
                // nothing it calls comes back to this controller or the radio.
                if (family == FallingTone.Elsewhere) EarconPlayer.TxElsewhereStopTone();
                else EarconPlayer.TxStopTone();
            }
        }

        /// <summary>The owed tone, if it is still this debt's, ends unplayed, with a trace saying why.</summary>
        private void NotPaid(long generation, string why)
        {
            FallingTone family;
            lock (_edgeToneLock)
            {
                if (!_edgeStopOwed || generation != _edgeToneGeneration) return;
                family = _edgeStopFamily;
                _edgeStopOwed = false;
                _carriedOverStop = null;
            }
            Tracing.TraceLine("PTT: the falling " + (family == FallingTone.Elsewhere ? "three-note tone" : "chirp")
                + " was NOT played: " + why, TraceLevel.Info);
        }

        /// <summary>
        /// The connection is dropping or being torn down (repair round 4):
        /// every falling tone still owed ends here, unplayed, whether or not
        /// this controller was transmitting. A debt must not outlive its
        /// connection, and the wait pinned to it would end it anyway.
        /// </summary>
        public void EndEdgeTonesWithConnection() => ForgetEdgeTones();

        /// <summary>The radio reported it keyed: a rising tri-tone owed to that edge plays, and its falling one is owed. True when it played.</summary>
        private bool RadioKeyedForOwedStartTone()
        {
            long gen;
            lock (_edgeToneLock)
            {
                if (!_edgeStartOwed) return false;
                _edgeStartOwed = false;
                gen = _edgeToneGeneration;
                _edgeStartTonesPlayed++;
            }
            EarconPlayer.TxElsewhereStartTone();
            OweStopToneAtRealReceive(FallingTone.Elsewhere, gen);
            return true;
        }

        /// <summary>
        /// A box-off voice message on another slice has been released to VOX
        /// (#863, ruled by Noel 2026-11-04): its rising tri-tone plays when the
        /// radio reports it keyed, and its falling one when the radio really
        /// receives. The caller has already applied the notice setting and the
        /// chirp switch. Nothing here delays VOX.
        /// </summary>
        public void TonesOnVoxEdges()
        {
            lock (_edgeToneLock)
            {
                _edgeToneGeneration++;
                _edgeStopOwed = false;
                _edgeStartOwed = true;
            }
            bool keyedAlready = _radioReportsTransmit;
            if (!keyedAlready)
            {
                try { keyedAlready = _getRigControl()?.RadioInterlockReportsTransmit == true; } catch { }
            }
            if (keyedAlready) RadioKeyedForOwedStartTone();
        }

        /// <summary>
        /// The VOX send has ended: a rising tone VOX never keyed for is not
        /// owed any more. A falling tone already owed stays owed to the real
        /// receive.
        /// </summary>
        public void EndVoxEdgeTones()
        {
            lock (_edgeToneLock) _edgeStartOwed = false;
        }

        /// <summary>For tests: this transmission's key-up will play the three-note tone.</summary>
        internal bool KeyedElsewhere => _keyedElsewhere;

        /// <summary>
        /// A box send that keyed on a slice other than the selected one has
        /// been taken over and its carrier stays up under the operator (#863,
        /// Codex's re-check R3). The falling tone belongs to the real unkey:
        /// this controller's own, when it is the one now keying (a push to
        /// talk or lock takeover), otherwise the radio's report of receive.
        /// </summary>
        public void TakeOverElsewhereStopTone()
        {
            if (State != PttState.Idle) { _keyedElsewhere = true; return; }
            OweStopToneAtRealReceive(FallingTone.Elsewhere);
        }

        /// <summary>
        /// A send on another slice ended its OWN carrier (repair round 4, ruled
        /// by Noel 2026-11-04 22:24): its falling tri-tone is owed to the
        /// radio's report that it really receives, through this one owner, not
        /// played at the file's end. A key of this controller's takes it over.
        /// </summary>
        public void OweElsewhereStopTone()
        {
            // The send's own carrier is the latest key this rig asked for itself
            // (round 9, Codex's #863 S4): its falling tone is anchored to that
            // key, never to a report that a newer tune's count could relabel.
            Radios.FlexBase.OwnKey? key = null;
            try { key = _getRigControl()?.LatestOwnKey; } catch { }
            OweStopToneAtRealReceive(FallingTone.Elsewhere, ownKey: key);
        }

        /// <summary>
        /// "Play chirp tones on transmit and receive": the one switch both the
        /// two-tone pair and the three-note tones obey (ruled 2026-11-04 06:51),
        /// for a send that keys the radio itself.
        /// </summary>
        public bool ChirpEnabled => _config.ChirpEnabled;

        // The three announcements, with their slice when the operator has
        // asked for it (#496). One reading of the slices per sentence.
        private Radios.SliceRoles CurrentSliceRoles()
        {
            try { return Radios.SliceRoles.Of(_getRigControl()); }
            catch { return default; }
        }

        private string TransmittingWords() =>
            Radios.PttSliceWords.Transmitting(CurrentSliceRoles(), _config.AnnounceTransmitSlice);

        private string ReceivingWords() =>
            Radios.PttSliceWords.Receiving(CurrentSliceRoles(), _config.AnnounceTransmitSlice);

        private string LockedWords() =>
            Radios.PttSliceWords.Locked(CurrentSliceRoles(), _config.AnnounceTransmitSlice);

        /// <summary>
        /// Escape — unlock TX from any state.
        /// </summary>
        public void EscapeUnlock()
        {
            if (State != PttState.Idle)
            {
                GoIdle(ReceivingWords(), confirmReceive: true);
            }
        }

        /// <summary>
        /// A reference recording this transmission carried has finished, and
        /// the app lets go of its own key after the tail (Unified takes, round
        /// three 5b). Everything <see cref="EscapeUnlock"/> does except the
        /// spoken "Receiving": ruled by Noel 2026-11-06 03:13 (C1), the finished
        /// sentence the window has just queued is the only thing said. Until
        /// then "Receiving", at Interrupt, cut that sentence at its first word
        /// and the speech arbiter replayed it whole 600 ms later.
        /// </summary>
        /// <remarks>
        /// The same shape as the Audio Check's own unkey, which says nothing
        /// either (<see cref="CheckNarratesThisKeying"/>), and so the microphone
        /// level advice goes too: what went out was the recording, not the
        /// operator's voice. Held only for this one call, so it cannot quiet a
        /// later transmission's "Receiving"; the window rechecks that this is
        /// still the transmission the reference rode before calling
        /// (<see cref="Keyings"/>). The stop chirp still sounds when chirps are on.
        /// </remarks>
        public void EndAfterReference()
        {
            if (State == PttState.Idle) return;
            _endingAfterReference = true;
            try { GoIdle(ReceivingWords(), confirmReceive: true); }
            finally { _endingAfterReference = false; }
        }

        /// <summary>
        /// How many times this controller has keyed from idle: a push-to-talk
        /// hold or a lock begun with nothing transmitting. A hold becoming a
        /// lock is the same keying. Lets a caller that planned an unkey ask, at
        /// the moment it acts, whether it is still the transmission it planned
        /// for (round five, 7c).
        /// </summary>
        public int Keyings { get; private set; }

        /// <summary>
        /// True when this controller's key keys <paramref name="rig"/>: the radio
        /// it was built to key is that radio now. A caller that planned an unkey
        /// for one radio asks this before acting (round five repair, 7h-1), so
        /// it cannot end a transmission on a different one.
        /// </summary>
        public bool KeysRadio(FlexBase? rig)
        {
            if (rig == null) return false;
            FlexBase? mine = null;
            try { mine = _getRigControl(); } catch { }
            return ReferenceEquals(mine, rig);
        }

        /// <summary>
        /// A recording's send began going out on the operator's transmission
        /// (#835; Noel, 2026-10-30 00:00: <i>"we have a ten minute for longer
        /// recordings, I'm thinking amateur radio news line or another
        /// bulletin"</i>). Under the lock, the timeout's warning ladder stands
        /// down and its clock stands still until <see cref="EndRecordingSendRide"/>;
        /// a warning already sounding stops. The send's own ten-minute limit and
        /// its pause govern it instead, and the 15-minute hard kill is untouched.
        /// Harmless when not locked: a lock begun during the send rides from then.
        /// <paramref name="stillGoing"/> is asked at every tick of the ladder: a
        /// ride whose send has ended without saying so is ended there, so the
        /// lock's timeout can never be left standing down by a lost end.
        /// </summary>
        public void BeginRecordingSendRide(string what, Func<bool>? stillGoing = null)
        {
            if (!_lockClock.BeginSendRide(TransmitClockMs())) return;
            _rideWhat = what;
            _rideStillGoing = stillGoing;
            bool locked = State is PttState.Locked or PttState.Warning1 or PttState.Warning2 or PttState.OhCrap;
            Tracing.TraceLine("PTT: " + what + " rides the transmission"
                + (locked ? "; the lock's timeout stands still while it goes out (its own ten-minute limit governs it)" : ""),
                TraceLevel.Info);
            if (State is PttState.Warning1 or PttState.Warning2 or PttState.OhCrap)
            {
                State = PttState.Locked;
                _beepTimer?.Stop();
                Tracing.TraceLine("PTT: the timeout warnings stand down for the recording", TraceLevel.Info);
            }
        }

        /// <summary>
        /// The recording stopped riding the transmission (sent, stopped, paused,
        /// taken over). The lock's clock carries on from where it stood, so the
        /// operator's own time by hand is counted exactly as before.
        /// </summary>
        public void EndRecordingSendRide(string what)
        {
            long now = TransmitClockMs();
            if (!_lockClock.EndSendRide(now)) return;
            _rideStillGoing = null;
            if (State == PttState.Idle)
            {
                Tracing.TraceLine("PTT: " + what + " no longer rides the transmission", TraceLevel.Info);
                return;
            }
            double left = Math.Max(0, EffectiveTimeoutSeconds - _lockClock.ElapsedSeconds(now));
            Tracing.TraceLine("PTT: " + what + " no longer rides the transmission; the lock's timeout carries on with "
                + left.ToString("F0") + " s left", TraceLevel.Info);
        }

        /// <summary>The planned recorder stop: one cue and one outcome, without the timeout ladder.</summary>
        public void RecorderLimitUnlock()
        {
            if (State == PttState.Idle) return;
            if (!_config.ChirpEnabled) EarconPlayer.ConfirmTone();
            GoIdle("Check stopped at the recorder's two-minute limit.", forceSpeech: true);
        }

        // -------------------------------------------------------------------
        // State transitions
        // -------------------------------------------------------------------

        /// <summary>
        /// Every transmit-audio figure the operator can ask for describes "this
        /// transmit", so every key-down has to start them together. The SC_MIC
        /// peak-hold was already reset here for the locked path; the LUFS
        /// sample now joins it, and both now happen on the hold path too.
        ///
        /// Push-to-talk hold reset neither before, so an operator holding
        /// Ctrl+Space was told about a locked transmit from some minutes ago.
        /// Two figures measured over two different windows is exactly the
        /// disagreement the reading is supposed to resolve.
        ///
        /// A key-down that does not come through here (a foot switch, the
        /// radio's own PTT, CW, another client) is restarted by FlexBase at
        /// the radio's reported rising edge instead, and that edge leaves this
        /// reset alone when it is only the echo of our own key (#651).
        /// </summary>
        private void StartFreshAudioSample()
        {
            var rig = _getRigControl();
            if (rig == null) return;
            rig.ResetScMicMax();
            rig.ResetTxLufsIntegrated();
        }

        private void EnterLocked()
        {
            // The transmit rules (#1310), as at push to talk.
            if (TransmitRulesRefusal() is { } rulesRefusal)
            {
                ScreenReaderOutput.Speak(rulesRefusal, VerbosityLevel.Critical, interrupt: true,
                    subject: Radios.Speech.SpeechSubject.TransmitKeyRefused);
                EarconPlayer.Warning2Beep();
                return;
            }

            bool fromIdle = State == PttState.Idle;
            // A held key becoming the lock leaves the hold's own limit behind
            // (#1020): the lock's ladder and a FRESH fifteen-minute kill start
            // below, as they always have. Locking is a deliberate act, so a
            // hold locked at minute 14 runs up to about 29 minutes in all.
            if (!fromIdle) EndHoldLimit("the held key became the lock");
            if (fromIdle)
            {
                Keyings++;
                // The check's own keying (part 7j): the only one its narration
                // quiets and its planned stop owns.
                if (_keyingForCheck) _checkKeying = Keyings;
            }
            State = PttState.Locked;
            // As at PttDown: owed falling tones are void before the key (#863 N2).
            if (fromIdle) SetEdgeTonesAsideForOurKey();
            // The radio may still refuse this key (#1419), opened before the
            // write (repair round 1). From a held key the hold's own watch goes
            // on answering: it is the same key.
            if (fromIdle) OpenRadioRefusalWatch();
            // From Idle this starts a transmission; from a held PTT it keeps
            // one on, and the episode must NOT change — a reflected-power
            // warning spoken during the hold is still about this RF. SetTx
            // tells the episode what it commanded and the episode decides
            // which of the two this was (Astra's Track IJK2 review, blocker 1).
            SetTx(true);
            // From Idle, this is a new key. From a held press it is the same
            // transmission (round 10, Codex's #863 S6 sibling): the new ask
            // continues the held key's carrier, so the release owes its falling
            // cue to the new ask, which a later count would otherwise supersede.
            if (fromIdle) NoteKeyOrigin();
            else NoteContinuedKey();
            if (fromIdle) KeyDownTone();
            else if (_keyedElsewhere) EarconPlayer.TxElsewhereStartTone();
            else if (_config.ChirpEnabled) EarconPlayer.TxStartTone();
            _lockClock.Start(TransmitClockMs());
            _alcZeroConsecutiveSeconds = 0;
            _healthSilentMicWarned = false;
            _healthAlcHighWarned = false;
            _healthReflectedWarned = false;
            _healthMicVerified = false;
            _healthMicLevelAdvised = false;
            _healthMicTelemetryMissingTraced = false;
            _reflectedRun.Reset();
            _healthTxSeconds = 0;
            _healthLockSeconds = 0;
            StartFreshAudioSample(); // SC_MIC peak-hold and LUFS sample both start here

            // "Transmitting, locked" and the status wait for the radio's own
            // report (#1419, ruled 2026-12-16 13:59). A held key becoming the
            // lock before the radio has answered it keeps waiting, and the line
            // then says locked; one the radio already confirmed says it now.
            bool waits = fromIdle ? KeyingLineWaitsForTheRadio(quietKeyingLine: false) : KeyingLineStillOwed();
            // A held key the watch already closed on unanswered (J5) and the
            // radio has still not reported (repair round 4, Codex's re-check):
            // the lock must not claim a carrier nobody reported. It says the
            // unanswered form, and the radio's later report of this key says
            // the keying line, once, in the lock's words.
            if (!fromIdle && !waits && LateKeyingLineOwed())
            {
                waits = true;
                string unanswered = Lexicon.Get("audio.ptt.locked_not_reported_transmitting");
                _updateStatusDisplay?.Invoke(unanswered);
                if (_config.SpeechEnabled && !CheckNarratesThisKeying)
                    ScreenReaderOutput.Speak(unanswered, VerbosityLevel.Critical, interrupt: true,
                        subject: Radios.Speech.SpeechSubject.TransmitUnconfirmed);
                Tracing.TraceLine("PTT: the held key became the lock with the radio still not reporting it; the lock says so,"
                    + " and the keying line waits for the radio's report", TraceLevel.Info);
            }
            if (!waits)
            {
                _updateStatusDisplay?.Invoke(Lexicon.Get("audio.ptt.display_locked"));
                if (fromIdle) SpeakKeyDownFirstLine(LockedWords());
                else if (_config.SpeechEnabled && !CheckNarratesThisKeying)
                    ScreenReaderOutput.Speak(LockedWords(), VerbosityLevel.Critical, interrupt: true);
                if (!CheckNarratesThisKeying) SpeakKeyDownExtra();
            }
            Tracing.TraceLine("PTT: Locked", TraceLevel.Info);

            StartWarningTimer();
            StartHardKillTimer();
            StartAlcTimer();
        }

        /// <param name="subject">
        /// What the unkey sentence is ABOUT, for the speech arbiter's
        /// supersession — a <c>SpeechSubject</c> constant, or null for the
        /// ordinary unkey, which declares nothing and keeps the word-count
        /// bound. The reflected-power cut passes its own, so an unheard cut
        /// sentence is never binned by its length while the operator is still
        /// wondering why the transmission ended (#503, #571).
        /// </param>
        /// <param name="confirmReceive">
        /// True for the releases whose sentence is "Receiving", or would be but
        /// for the check's narration or a reference's end: the push to talk
        /// release, the lock's unlock, Escape and the check's own stops, and
        /// the unkey after a reference. Their sentence waits for the radio's
        /// own word, and if the radio is still transmitting past
        /// <see cref="RadioReleaseReportMs"/> the ruled "still transmitting"
        /// sentence is said instead (task 904; see <see cref="BeginReleaseWatch"/>).
        /// False for the cuts and the kill, which say their own sentence at
        /// once, as before.
        /// </param>
        /// <param name="noLevelAdvice">True when the microphone level advice is
        /// not about this ending (the radio ended the transmission itself,
        /// #1419 repair round 1).</param>
        /// <param name="safetyStop">A hard kill or a reflected-power cut: the
        /// unkey asks nothing (<see cref="SetTx(bool, bool)"/>; #1442, repair
        /// round 8).</param>
        private void GoIdle(string speechMessage, bool forceSpeech = false, string subject = null, bool confirmReceive = false,
                            bool noLevelAdvice = false, bool safetyStop = false)
        {
            var wasState = State;
            // Asked before anything changes: the check's own keying, or the one
            // quiet unkey after a reference (part 7j).
            bool quiet = _endingAfterReference || CheckNarratesThisKeying;
            // Which form a "still transmitting" takes: the check's own keying
            // is an audio check ending; everything else is the app letting go.
            bool checksOwn = CheckNarratesThisKeying;
            EndReleaseWatch(null);
            _stuckRelease = null;
            State = PttState.Idle;
            // A safety stop asks its unkey first (AskTheSafetyStopsUnkeyFirst),
            // before its trace line and earcon; its GoIdle records RF commanded
            // off, as SetTx would, and asks nothing more.
            if (safetyStop && _safetyUnkeyAsked)
            {
                _rfCommandedOn = false;
                NoteRf();
            }
            else SetTx(false, safetyStop);
            _safetyUnkeyAsked = false;
            // Our transmission is over: a restart of the audio sample it made
            // and no rising edge claimed is retired (#651 follow-up).
            try { _getRigControl()?.RetireOwnAudioSampleClaim(); } catch { }
            ScreenReaderOutput.Supersede(KeyDownExtraSubject, "transmission ended");
            // A where-it-transmits notice still unsaid is about a transmission
            // that has ended (#863; Codex's check of #496 noted push to talk's
            // queued notice outliving a short hold).
            ScreenReaderOutput.Supersede(Radios.Speech.SpeechSubject.TransmitSliceNotice, "transmission ended");
            KeyUpTone();

            // Read the transmission's audio verdict BEFORE the counters below
            // are cleared. Only on an ordinary unkey: forceSpeech marks the
            // three paths that are a safety outcome — timeout, hard kill, ALC
            // release — and an operator who has just been unkeyed by the
            // software does not also need to hear about their microphone gain.
            // Nor after a key the radio is refusing (#1419, repair round 1):
            // nothing went out, so the microphone level is not the matter. A
            // released key whose answer is still owed, on a radio that reads
            // refusing, is that case.
            string levelAdvice = forceSpeech || quiet || noLevelAdvice || RefusalPendingAndRadioRefuses()
                ? "" : MicLevelAdviceOrEmpty(_getRigControl(), wasState);

            StopAllTimers();
            // A key released before the radio answered it is still answered
            // (repair round 1): its watch goes on, on a timer of its own.
            if (_radioRefusalWatch != null) StartRefusalWatchTimer();
            // The held key's limit goes with the transmission (#1020). Only a
            // release (PttUp) leaves its clock for a down inside the hold
            // filter's longest bridge to continue; every other way a hold
            // ends (the kill, Escape, a cut, a teardown) starts the next one
            // afresh.
            _holdStage = PttState.PttHold;
            if (!_holdReleasing)
            {
                _holdSpan.Forget();
                _holdStageAtRelease = PttState.PttHold;
            }
            _lockClock.Reset();
            _alcZeroConsecutiveSeconds = 0;
            _healthSilentMicWarned = false;
            _healthAlcHighWarned = false;
            _healthReflectedWarned = false;
            _healthMicVerified = false;
            _healthMicLevelAdvised = false;
            _healthMicTelemetryMissingTraced = false;
            _reflectedRun.Reset();
            _healthTxSeconds = 0;
            _healthLockSeconds = 0;

            _updateStatusDisplay?.Invoke("");
            // forceSpeech marks the three paths that are NOT a normal unkey:
            // transmit timeout, hard kill, and ALC release. Those are safety
            // outcomes and get the flushing tier; an ordinary release does not
            // need to tear down the queue.
            string unkeyMessage = string.IsNullOrEmpty(levelAdvice)
                ? speechMessage
                : (string.IsNullOrEmpty(speechMessage)
                    ? levelAdvice
                    : speechMessage + ". " + levelAdvice);

            // The safety outcome says the transmission has ENDED and the
            // operator is no longer on the air. That is true until they key
            // again: an unheard copy retained by the speech layer must not be
            // rescued into the next transmission, saying they are off the air
            // while they are on it (Astra's Track IJK review, blocker 6). The
            // episode this sentence is about is captured here, and the speech
            // layer asks before every replay whether it is still the current
            // one. Nothing here guesses what the speech layer will do with the
            // answer. Captured AFTER SetTx(false) above, which is the ended
            // transmission's episode: the answer stays yes until RF next goes
            // on.
            bool speaks = (forceSpeech || (_config.SpeechEnabled && !quiet)) && !string.IsNullOrEmpty(unkeyMessage);
            // Every way a transmission ends comes through here, so settings an
            // operator switch handed over mid-transmission are never stranded
            // (#1072 repair). After the ended one's last word on its own
            // settings, before anything can key again.
            ApplyHeldConfig();
            if (confirmReceive && BeginReleaseWatch(speaks ? unkeyMessage : null, checksOwn))
            {
                Tracing.TraceLine($"PTT: Idle (was {wasState}); the radio still reports transmit, waiting up to "
                    + RadioReleaseReportMs + " ms for its receive", TraceLevel.Info);
                return;
            }
            if (speaks)
                ScreenReaderOutput.Speak(
                    unkeyMessage,
                    forceSpeech
                        ? Radios.Speech.SpeechIntent.Urgent
                        : Radios.Speech.SpeechIntent.Interrupt,
                    VerbosityLevel.Critical,
                    subject: subject,
                    stillValid: forceSpeech ? _transmitEpisode.NoTransmissionSince() : null);

            Tracing.TraceLine($"PTT: Idle (was {wasState})", TraceLevel.Info);
        }

        // -------------------------------------------------------------------
        // The radio's own word after a release (task 904)
        // -------------------------------------------------------------------
        //
        // Ruled by Noel 2026-11-06 17:40 (question C5): when the radio still
        // reports transmit after the app lets go, say so AT ONCE, with no
        // second Stop or Escape. Until then GoIdle said "Receiving" whenever
        // the app released, without asking the radio, so a hardware push to
        // talk line or VOX holding the radio heard "Receiving" while it was
        // still on the air.
        //
        // The radio reports receive some time after the unkey. Measured from
        // the traces on this machine, PTT idle to the interlock's receive:
        // 2 to 55 ms on the LAN (14 releases, 2026-10-22), 126 to 172 ms over
        // SmartLink (7 releases, 2026-11-01); and 100 to 213 ms from the
        // unkey command on the LAN in a check (the bench, 2026-11-06). So a
        // release that finds the radio still transmitting waits for its word:
        // on receive, the release's own sentence is said then; past the bound,
        // the ruled sentence. Nothing is said during the wait. A release that
        // finds the radio already receiving, or no radio to ask, speaks at
        // once, exactly as before.

        /// <summary>
        /// How long the radio gets to report receive after the app lets go of
        /// its key before "still transmitting" is said: about five times the
        /// slowest receive report measured (213 ms), so the radio's own lag on
        /// a slow SmartLink link is not taken for a stuck transmitter. It is
        /// felt only when the radio really is still transmitting; an ordinary
        /// release waits only as long as the radio takes to answer.
        /// </summary>
        public const int RadioReleaseReportMs = 1000;

        /// <summary>How often the wait asks the radio.</summary>
        private const int RadioReleasePollMs = 25;

        /// <summary>
        /// The radio's own transmit report for a rig: true transmitting, false
        /// receiving, null when there is no connected radio to ask
        /// (<see cref="FlexBase.RadioReportsTransmitNow"/>). Replaced by tests,
        /// which have no radio.
        /// </summary>
        internal Func<FlexBase?, bool?> RadioReportsTransmit { get; set; } = rig => rig?.RadioReportsTransmitNow;

        /// <summary>
        /// The wait's clock, in milliseconds, including time asleep
        /// (<see cref="SleepInclusiveClock"/>; #1271, repair round 1): a release
        /// that slept past its one second asks once more on waking and then
        /// says the radio is still transmitting, as on .NET 10. Replaced by tests.
        /// </summary>
        internal Func<long> ReleaseClockMs { get; set; } = SleepInclusiveClock.NowMs;

        // ── Whose release a wait belongs to (repair 7o, Codex 7n B1 and F1) ──
        //
        // A waiting release, and the "still transmitting" warning it may leave
        // retained unheard, belong to ONE release: on one rig, on one command
        // connection, inside one lifetime of this controller, ending one
        // keying. 7n held only the rig and the keying count, so the normal
        // Disconnect (which unwires and does not dispose this controller) left
        // the wait running and its poll then spoke about a radio being torn
        // down; a replaced connection on the same rig was the same wait; and a
        // different rig read as "no radio to ask" and said "Receiving" about a
        // radio nobody had asked. Now any mismatch retires the wait silently:
        // a mismatch is stale work, never evidence about the radio there now.

        /// <summary>
        /// The rig and command connection a release was made on: the rig by
        /// instance, the connection both by the rig's binding
        /// (<see cref="FlexBase.CurrentConnectionBinding"/>, new for every
        /// transport attempt) and by the transport's own current connection
        /// (<see cref="FlexBase.CommandConnectionNow"/>), so a change seen by
        /// either is a different connection.
        /// </summary>
        private sealed class ReleaseConnection
        {
            public readonly FlexBase? Rig;
            public readonly RadioConnectionBinding? Binding;
            public readonly object? Command;

            public ReleaseConnection(FlexBase? rig)
            {
                Rig = rig;
                if (rig == null) return;
                try { Binding = rig.CurrentConnectionBinding; } catch { }
                try { Command = rig.CommandConnectionNow; } catch { }
            }

            public bool SameRig(ReleaseConnection now) => ReferenceEquals(Rig, now.Rig);

            public bool SameConnection(ReleaseConnection now) =>
                ReferenceEquals(Binding, now.Binding) && ReferenceEquals(Command, now.Command);
        }

        private ReleaseConnection ConnectionNow() => new ReleaseConnection(SafeRig());

        private sealed class ReleaseWatch
        {
            public required ReleaseConnection On;
            public int Lifetime;
            public long StartMs;
            public int Keyings;
            public string? Then;
            public bool ChecksOwn;
            public DispatcherTimer? Timer;
        }

        private ReleaseWatch? _releaseWatch;

        /// <summary>
        /// This controller's teardown generation: advanced by
        /// <see cref="ReleaseRigForTeardown"/>, which <see cref="Dispose"/>
        /// also calls. A release made in an earlier generation is not current.
        /// </summary>
        private int _lifetime;

        private bool _disposed;

        /// <summary>
        /// The rig and connection the last teardown began on. No new wait
        /// starts on it: a release made while a teardown ends a check speaks at
        /// once, as before the wait existed. A later connection may wait again.
        /// </summary>
        private ReleaseConnection? _tornDown;

        /// <summary>The release that found the radio still transmitting and said so, until the next release.</summary>
        private ReleaseWatch? _stuckRelease;

        /// <summary>True while a release waits for the radio to report receive.</summary>
        public bool AwaitingRadioReceive => _releaseWatch != null;

        /// <summary>
        /// The last release found the radio still transmitting past
        /// <see cref="RadioReleaseReportMs"/> and said so, and is still current:
        /// the same rig, connection and controller lifetime, with no keying
        /// since. Cleared by the next release. Check your audio's watcher asks
        /// it, so its own hardware warning is not said a second time over the
        /// same transmission, and is said over any other.
        /// </summary>
        public bool LastReleaseFoundRadioTransmitting =>
            _stuckRelease is { } stuck && WhyNotCurrent(stuck) == null;

        /// <summary>
        /// Why a release is no longer the one in force, or null while it is.
        /// Asked by the wait's every look and by its retained warning before
        /// any replay.
        /// </summary>
        private string? WhyNotCurrent(ReleaseWatch w)
        {
            if (_disposed || w.Lifetime != _lifetime) return "the radio was torn down or the controller is gone";
            if (State != PttState.Idle || Keyings != w.Keyings) return "a new transmission began";
            var now = ConnectionNow();
            if (!w.On.SameRig(now)) return "a different radio";
            if (!w.On.SameConnection(now)) return "a different connection";
            return null;
        }

        /// <summary>
        /// The teardown boundary: a new generation, the connection recorded so
        /// nothing waits on it again, and any waiting release retired silently.
        /// </summary>
        private void EndReleaseLifetime(string why)
        {
            _lifetime++;
            _tornDown = ConnectionNow();
            EndReleaseWatch("the radio is being torn down (" + why + "); retired without a word");
        }

        /// <summary>
        /// The sentence for a radio still transmitting after the app let go, at
        /// the operator's verbosity. Ruled by Noel 2026-11-06 17:40 (C5), both
        /// forms: an audio check's own key, and everywhere else.
        /// </summary>
        public static string RadioStillTransmittingSentence(bool audioCheck, VerbosityLevel level) =>
            Lexicon.Get(audioCheck ? "audio.check.radio_still_transmitting" : "audio.ptt.radio_still_transmitting", level);

        /// <summary>
        /// After a release, if the radio still reports transmit, hold the
        /// release's sentence and watch the radio. False when there is nothing
        /// to wait for, and the caller speaks at once.
        /// </summary>
        private bool BeginReleaseWatch(string? then, bool checksOwn)
        {
            if (_disposed) return false;
            var on = ConnectionNow();
            if (RadioReportsTransmit(on.Rig) != true) return false;
            if (_tornDown is { } gone && gone.SameRig(on) && gone.SameConnection(on))
            {
                // The connection is ending: a wait would outlive it. Speak as
                // before the wait existed (for the check's own key that is
                // nothing; its narration owns it).
                Tracing.TraceLine("PTT: the radio still reports transmit, but its connection is being torn down; no wait", TraceLevel.Info);
                return false;
            }
            var watch = new ReleaseWatch
            {
                On = on,
                Lifetime = _lifetime,
                StartMs = ReleaseClockMs(),
                Keyings = Keyings,
                Then = then,
                ChecksOwn = checksOwn,
            };
            try
            {
                watch.Timer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
                {
                    Interval = TimeSpan.FromMilliseconds(RadioReleasePollMs),
                };
                watch.Timer.Tick += (_, _) => PollRadioRelease();
                watch.Timer.Start();
            }
            catch (Exception ex)
            {
                // Without a timer the answer would never come: speak as before.
                Tracing.TraceLine("PTT: the release watch could not start (" + ex.Message + "); speaking at once", TraceLevel.Warning);
                return false;
            }
            _releaseWatch = watch;
            return true;
        }

        /// <summary>
        /// One look at the radio for a waiting release: on receive, or with no
        /// radio left to ask on the same connection, the release's own
        /// sentence; past the bound with the radio still transmitting, the
        /// ruled sentence, once. A release that is no longer current (a new
        /// transmission, a teardown, another rig or connection) ends silently:
        /// a new key-down has spoken for itself, and the old release's
        /// "Receiving" or warning would be about something else. Driven by the
        /// watch's timer, and by tests directly.
        /// </summary>
        internal void PollRadioRelease()
        {
            var w = _releaseWatch;
            if (w == null) return;
            if (WhyNotCurrent(w) is { } stale)
            {
                EndReleaseWatch(stale + "; retired without a word");
                return;
            }
            FlexBase? rig = w.On.Rig;
            bool? report = RadioReportsTransmit(rig);
            if (report == true)
            {
                if (ReleaseClockMs() - w.StartMs < RadioReleaseReportMs) return;
                EndReleaseWatch("the radio still reports transmit");
                _stuckRelease = w;
                // Said whatever the operator's push to talk speech setting, as
                // the cuts are: the operator believes the radio has stopped.
                // Valid only for THIS release (repair 7o, F1): the same rig,
                // connection and controller lifetime, no keying since, and the
                // radio still transmitting without having let go in between.
                // Once a look finds any of that false it stays false: a later
                // transmission is a different one, so an unheard copy is never
                // replayed over it.
                bool over = false;
                ScreenReaderOutput.Speak(
                    RadioStillTransmittingSentence(w.ChecksOwn, ScreenReaderOutput.CurrentVerbosity),
                    Radios.Speech.SpeechIntent.Urgent,
                    VerbosityLevel.Critical,
                    subject: Radios.Speech.SpeechSubject.RadioStillTransmitting,
                    stillValid: () =>
                    {
                        if (over) return false;
                        bool valid = WhyNotCurrent(w) == null && RadioReportsTransmit(rig) == true;
                        if (!valid) over = true;
                        return valid;
                    });
                return;
            }
            EndReleaseWatch(report == false ? "the radio reports receive" : "no radio to ask");
            if (!string.IsNullOrEmpty(w.Then))
                ScreenReaderOutput.Speak(w.Then, Radios.Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical);
        }

        private FlexBase? SafeRig()
        {
            try { return _getRigControl(); } catch { return null; }
        }

        // -------------------------------------------------------------------
        // The radio's answer to our key (#1419)
        // -------------------------------------------------------------------

        private TransmitRefusalWatch? _radioRefusalWatch;
        private FlexBase? _radioRefusalRig;

        /// <summary>For tests: the clock the radio's answer to our key is timed by.</summary>
        internal Func<long> RadioRefusalClock { get; set; } = () => Environment.TickCount64;

        /// <summary>For tests: told each refusal sentence this controller says.</summary>
        internal Action<string>? RadioRefusalSaid { get; set; }

        /// <summary>
        /// The radio's reading before any key (#1419, ruled by Noel 2026-12-16
        /// 13:59): the reading, for its reason, when the radio already says it
        /// will not transmit; null otherwise, or with no radio. Replaced by tests.
        /// </summary>
        internal Func<FlexBase?, TuneReading?> RadioRefusesAtThePress { get; set; } = rig =>
        {
            try { return rig?.RadioRefusesBeforeTheKey(); }
            catch { return null; }
        };

        /// <summary>For tests: how many presses the radio's reading refused before any key.</summary>
        internal int RefusedAtThePress { get; private set; }

        /// <summary>
        /// The last press was refused at the press by the radio's reading, and
        /// its reason said (#1419): a door that asked for the key and sees
        /// nothing keyed adds nothing of its own. Cleared by the next key.
        /// </summary>
        internal bool LastPressRefusedByTheRadio { get; private set; }

        /// <summary>One <see cref="FreshPressGate"/> per door, so a refused key repeated or held is answered once.</summary>
        private readonly Dictionary<string, FreshPressGate> _radioReadingGates = new();

        /// <summary>
        /// Refuse a key from Idle when the radio already says it will not
        /// transmit (ruled by Noel 2026-12-16 13:59, "agreed": refuse at the
        /// press from the radio's own reading, sending no key). The error tone
        /// and the radio's reason, from <see cref="TuneAnswer.NotKeyedSentence"/>,
        /// on the status line too. True when refused. Writes nothing to the radio.
        /// </summary>
        /// <param name="held">A push to talk the operator may still be holding:
        /// latched as the watch's release is (round 1), so a screen reader's
        /// synthetic re-down does not key once the radio stops refusing.</param>
        /// <remarks>One press, one answer, as the another-station refusal: every
        /// repeat is still refused, and only the tone and the sentence pass the
        /// fresh-press gate.</remarks>
        private bool RefuseFromTheRadiosReading(string door, bool held)
        {
            TuneReading? refusing = RadioRefusesAtThePress(SafeRig());
            if (refusing == null) return false;
            RefusedAtThePress++;
            LastPressRefusedByTheRadio = true;
            Tracing.TraceLine("PTT: " + door + " refused at the press: the radio already reads " + refusing.Value
                + ", so no key was sent", TraceLevel.Warning);
            // A short press's answer still owed is the same refusal, said now.
            if (_radioRefusalWatch != null)
            {
                try { _radioRefusalRig?.RefusalNotice.WatchClosed(saidRefusal: true); } catch { }
                _radioRefusalWatch = null;
                _radioRefusalRig = null;
                StopRefusalWatchTimer();
            }
            if (held)
            {
                try { HoldEndedByApp?.Invoke("the radio refuses to transmit"); }
                catch (Exception ex)
                {
                    Tracing.TraceLine("PTT: latching the hold the radio refused failed: " + ex.Message, TraceLevel.Error);
                }
            }
            if (!RadioReadingRefusalIsNew(door)) return true;   // refused again, nothing said
            string sentence = TuneAnswer.NotKeyedSentence(refusing.Value, tune: false);   // a transmission, not a tune (#1462)
            RadioRefusalSaid?.Invoke(sentence);
            EarconPlayer.ATUFailTone();
            _updateStatusDisplay?.Invoke(sentence);
            ScreenReaderOutput.Speak(sentence, Radios.Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical,
                subject: Radios.Speech.SpeechSubject.TransmitRadioRefused);
            return true;
        }

        private bool RadioReadingRefusalIsNew(string door)
        {
            lock (_radioReadingGates)
            {
                if (!_radioReadingGates.TryGetValue(door, out FreshPressGate? gate))
                    _radioReadingGates[door] = gate = new FreshPressGate();
                return gate.NewRefusal(RefusalClock());
            }
        }

        /// <summary>The keying line a key-down owes until the radio reports our key (#1419).</summary>
        private sealed class OwedKeyingLine
        {
            public int Keying;
            public bool Quiet;
            /// <summary>A door's own sentence, said after the line when the radio confirms this key; true when it was said (repair round 3).</summary>
            public Func<bool>? Then;
        }

        /// <summary>
        /// A door's own sentence about this key (push to talk in a dialog's
        /// "Transmitting on slice B, 14.100"), said only when the radio
        /// confirms the key, after the keying line, never at the press (#1419,
        /// repair round 3). <paramref name="say"/> returns true when it was
        /// said; when it was not and the line was quieted for it, the line is
        /// said after all. A key the radio refuses, or never answers, says
        /// neither. False when nothing is waiting for the radio (no radio to
        /// ask), and the door says it at once, as before.
        /// </summary>
        internal bool SayWhenTheRadioConfirms(Func<bool> say)
        {
            if (say == null || !KeyingLineStillOwed()) return false;
            _keyingLineOwed!.Then = say;
            return true;
        }

        private OwedKeyingLine? _keyingLineOwed;

        /// <summary>
        /// "Transmitting" (or "Transmitting, locked") and the transmitting status
        /// wait for the radio's own report of our key (ruled by Noel 2026-12-16
        /// 13:59): true when this key-down's line is now owed to that report,
        /// false when there is no radio watch to wait on, and the caller says
        /// it at once, as before. Measured on the 8600 on the LAN: press to the
        /// radio's Transmitting in about 0.1 s.
        /// </summary>
        private bool KeyingLineWaitsForTheRadio(bool quietKeyingLine)
        {
            _keyingLineOwed = null;
            if (_radioRefusalWatch == null) return false;
            try { if (_radioRefusalRig?.HasRadioToAsk != true) return false; }
            catch { return false; }
            _keyingLineOwed = new OwedKeyingLine { Keying = Keyings, Quiet = quietKeyingLine };
            _keyingAskedTheRadio = Keyings;
            _lateKeyingLine = null;
            _lateLineRig = null;
            _lateLineConnection = null;
            _lateLineLastBlock = null;
            // Nothing stale on the status line while the radio answers.
            _updateStatusDisplay?.Invoke("");
            return true;
        }

        /// <summary>This keying's line is still waiting for the radio's report.</summary>
        private bool KeyingLineStillOwed() => _keyingLineOwed is { } owed && owed.Keying == Keyings;

        /// <summary>For tests: how many keying lines waited for, and were said on, the radio's report.</summary>
        internal int KeyingLinesConfirmed { get; private set; }

        /// <summary>The radio reported our key: the line it owed, in the words of the state we are in now.</summary>
        private void SayOwedKeyingLine()
        {
            OwedKeyingLine? owed = _keyingLineOwed;
            _keyingLineOwed = null;
            if (owed == null || owed.Keying != Keyings || State == PttState.Idle) return;
            KeyingLinesConfirmed++;
            bool held = State == PttState.PttHold;
            Tracing.TraceLineDeferred("PTT: the radio reports our key transmitting; the keying line is said now", TraceLevel.Info);
            _updateStatusDisplay?.Invoke(Lexicon.Get(held ? "audio.ptt.display_transmitting" : "audio.ptt.display_locked"));
            SpeakKeyDownFirstLine(held ? TransmittingWords() : LockedWords(), owed.Quiet);
            if (!CheckNarratesThisKeying) SpeakKeyDownExtra();
            if (owed.Then == null) return;
            bool said;
            try { said = owed.Then(); }
            catch (Exception ex)
            {
                Tracing.TraceLineDeferred("PTT: the door's sentence on the radio's confirmation failed: " + ex.Message, TraceLevel.Warning);
                said = false;
            }
            // Quieted for a sentence that could not be said: the line after all.
            if (owed.Quiet && !said && _config.SpeechEnabled && !CheckNarratesThisKeying)
                ScreenReaderOutput.Speak(held ? TransmittingWords() : LockedWords(), VerbosityLevel.Critical, interrupt: false);
        }

        /// <summary>For tests: the keying whose transmission the radio confirmed, 0 for none yet.</summary>
        internal int ConfirmedKeying { get; private set; }

        /// <summary>
        /// Our key-down from push to talk or the lock is about to go out; the
        /// radio may still refuse it (ruled by Noel 2026-12-15: tell the
        /// operator why). Until this watch, nothing read the interlock after
        /// our key, so "Transmitting on slice A, locked" and the transmit tone
        /// stood while the radio refused, VERIFIED at 29.740 on the 8600.
        /// Stepped every 25 ms by a timer of its own from the press
        /// (<see cref="StartRefusalWatchTimer"/>), so the keying line follows
        /// the radio's report at once and a refusal comes as soon as its window
        /// has passed; and by the transmit health tick (<see cref="AlcTimerTick"/>).
        /// Pinned to this keying, this radio and this connection: a new key, a
        /// different radio or a new connection abandons it silently. A release
        /// does not (repair round 1): a short press is answered too.
        /// </summary>
        /// <remarks>Called BEFORE the keying write (repair round 1), so the
        /// radio's warning, which the 8600 sends about 4 ms after the key, finds
        /// the notice already open.</remarks>
        private void OpenRadioRefusalWatch()
        {
            StopRefusalWatchTimer();
            _keyingLineOwed = null;
            LastPressRefusedByTheRadio = false;
            _refusalWatchKey = null;   // this press's own key is read back after its write is asked
            FlexBase? rig = SafeRig();
            if (rig == null) return;
            // A new key: an unheard refusal of the last one is history.
            ScreenReaderOutput.Supersede(Radios.Speech.SpeechSubject.TransmitRadioRefused, "a new key");
            int keying = Keyings;
            long start = RadioRefusalClock();
            // The connection the key goes out on (repair round 2, Codex's note):
            // a watch must not borrow a reconnect on the same rig to decide an
            // old key, nor read a departed link's cache.
            ReleaseConnection on = ConnectionNow();
            rig.RefusalNotice.WatchOpened(start);
            _radioRefusalRig = rig;
            _radioRefusalConnection = on;
            _radioRefusalWatch = new TransmitRefusalWatch(rig.ReadTuneStanding,
                () => Keyings == keying && ReferenceEquals(SafeRig(), rig) && on.SameConnection(ConnectionNow()),
                () => RadioRefusalClock() - start,
                // "Transmitting", and "the radio ended it", only on evidence tied
                // to this press's own write (repair round 3, Codex's re-check): a
                // quick re-press must not be credited with the last carrier.
                () => rig.RadioReportsTransmittingFor(_refusalWatchKey));
            StartRefusalWatchTimer();
        }

        /// <summary>For tests: how many refusals of our key released it (the ruled release, 2026-12-16).</summary>
        internal int RefusalReleases { get; private set; }

        /// <summary>
        /// One look at the radio's answer to our key. The radio's report of our
        /// key says the keying line it owed; a refusal is said once, with the
        /// radio's reason (<see cref="TuneAnswer.NotKeyedSentence"/>) and the
        /// error tone.
        /// </summary>
        /// <remarks>
        /// <para><b>A refusal releases our key</b>, ruled by Noel 2026-12-16
        /// 08:19: <i>"Why not unlock it if it's refused though, you're not
        /// transmitting so leaving the key down if the person doesn't hear the
        /// warning might be confusing."</i> The lock unlocks, and a held push
        /// to talk drops our transmit request while the key is still held (the
        /// window latches the hold, so the key keys nothing again until it is
        /// really let go). The refusal is the sentence: no "Receiving", and no
        /// microphone advice, because nothing went out.</para>
        /// <para><b>A key already released is still answered</b> (repair round
        /// 1): the refusal is said when its window ends, or, when the radio no
        /// longer reads refusing by then, the radio's own warning that was held
        /// back for this watch.</para>
        /// </remarks>
        internal void StepRadioRefusalWatch()
        {
            TransmitRefusalWatch? watch = _radioRefusalWatch;
            FlexBase? rig = _radioRefusalRig;
            if (watch == null || rig == null)
            {
                // A key the watch closed on unanswered may still be reported
                // by the radio later (repair round 4).
                if (!StepLateKeyingLine()) StopRefusalWatchTimer();
                return;
            }
            RefusalWatchStep step = watch.Step();
            if (step == RefusalWatchStep.Wait) return;
            _radioRefusalWatch = null;
            _radioRefusalRig = null;
            StopRefusalWatchTimer();
            bool refused = step == RefusalWatchStep.Refused;
            TuneReading? heldBack = null;
            if (refused) rig.RefusalNotice.WatchClosed(saidRefusal: true);
            else if (step == RefusalWatchStep.Unanswered && State == PttState.Idle) heldBack = rig.RefusalNotice.WatchClosedUnanswered();
            else rig.RefusalNotice.WatchClosed(saidRefusal: false);
            // Every line the watch on our key writes is deferred, stamped when
            // queued (#1470, repair round 3): it runs first on the health tick,
            // ahead of that tick's reflected-power cut, and on its own timer on
            // the same UI thread, so a stalled trace listener here must hold
            // neither. What it decides and says is unchanged.
            Tracing.TraceLineDeferred("PTT: the radio's answer to our key: " + step + ", it reads " + watch.Last
                + (heldBack != null ? "; its warning held back for this key is said now" : ""), TraceLevel.Info);
            if (step == RefusalWatchStep.Keyed)
            {
                // Our key is on the air, by the radio's own word (#1419).
                ConfirmedKeying = Keyings;
                SayOwedKeyingLine();
                return;
            }
            // Never confirmed: the line it owed is not said (an unanswered key
            // stays as it is; a refusal says why below).
            OwedKeyingLine? owedAtClose = _keyingLineOwed;
            _keyingLineOwed = null;
            if (step == RefusalWatchStep.Unanswered && State != PttState.Idle)
            {
                // The radio may still report this key after the window (repair
                // round 4): its line stays owed to that report, said once then.
                if (owedAtClose != null && owedAtClose.Keying == Keyings)
                {
                    _lateKeyingLine = owedAtClose;
                    _lateLineRig = rig;
                    _lateLineConnection = _radioRefusalConnection;
                    StartRefusalWatchTimer();
                }
                SayNotReportedTransmitting(watch.Last);
                return;
            }
            if (!refused && heldBack == null) return;
            string sentence = TuneAnswer.NotKeyedSentence(refused ? watch.Last : heldBack!.Value, tune: false);   // a transmission (#1462)
            RadioRefusalSaid?.Invoke(sentence);
            EarconPlayer.ATUFailTone();
            if (State != PttState.Idle)
            {
                bool held = State == PttState.PttHold;
                RefusalReleases++;
                Tracing.TraceLineDeferred("PTT: the radio refused our key; the key is released (" + (held ? "a held push to talk" : State.ToString()) + ")", TraceLevel.Info);
                GoIdle(sentence, forceSpeech: true, subject: Radios.Speech.SpeechSubject.TransmitRadioRefused);
                _updateStatusDisplay?.Invoke(sentence);   // the refusal, not a blank, on the status line
                if (held)
                {
                    try { HoldEndedByApp?.Invoke("the radio refused the key"); }
                    catch (Exception ex)
                    {
                        Tracing.TraceLineDeferred("PTT: latching the hold the refusal ended failed: " + ex.Message, TraceLevel.Error);
                    }
                }
                return;
            }
            _updateStatusDisplay?.Invoke(sentence);
            ScreenReaderOutput.Speak(sentence, TuneAnswer.NotKeyedIntent, VerbosityLevel.Critical,
                subject: Radios.Speech.SpeechSubject.TransmitRadioRefused,
                stillValid: _transmitEpisode.NoTransmissionSince());
        }

        /// <summary>For tests: how many keys still down were told the radio had not reported transmitting.</summary>
        internal int UnconfirmedKeysSaid { get; private set; }

        // ── A report after the watch closed unanswered (#1419, repair round 4) ──
        // J5 leaves the key as it is. If the radio then reports transmitting for
        // THIS key (the same write-tied evidence the watch uses), the keying
        // line is said once, in the words of the state then (a hold converted
        // to the lock says locked). A new keying, a release or another radio
        // drops it silently.

        private OwedKeyingLine? _lateKeyingLine;
        private FlexBase? _lateLineRig;

        // The connection the pressed key went out on (repair round 5, Codex's
        // note on round 4): the late look compares it, as the watch does, so a
        // reconnect on the same rig wrapper cannot answer an old key.
        private ReleaseConnection? _radioRefusalConnection;
        private ReleaseConnection? _lateLineConnection;

        /// <summary>
        /// The radio reports THIS key on the air NOW (repair round 5, Codex's
        /// blocker on round 4): the watch's own test
        /// (<see cref="TransmitRefusalWatch.Step"/>), so a late confirmation
        /// cannot be laxer than a timely one. A current Transmitting reading,
        /// no known foreign owner of the transmitter, and a Transmitting report
        /// tied to this key's own write. The write-tied report alone is
        /// history: it stays true after the reading has moved away, and it
        /// does not say whose carrier the radio is reporting.
        /// </summary>
        internal static bool RadioReportsThisKeyNow(TuneReading now, Func<bool> reportTiedToThisKey) =>
            now.Transmitting && !now.AnotherClient && reportTiedToThisKey();

        /// <summary>For tests: keying lines said on a report that came after the watch had closed unanswered.</summary>
        internal int LateKeyingLinesConfirmed { get; private set; }

        private string? _lateLineLastBlock;

        private bool LateKeyingLineOwed() => _lateKeyingLine is { } late && late.Keying == Keyings && State != PttState.Idle;

        /// <summary>One look for a late report of an unanswered key: true while one is still owed.</summary>
        private bool StepLateKeyingLine()
        {
            OwedKeyingLine? late = _lateKeyingLine;
            FlexBase? rig = _lateLineRig;
            if (late == null || rig == null) return false;
            if (!LateKeyingLineOwed() || !ReferenceEquals(SafeRig(), rig)
                || _lateLineConnection is not { } pressedOn || !pressedOn.SameConnection(ConnectionNow()))
            {
                _lateKeyingLine = null;
                _lateLineRig = null;
                _lateLineConnection = null;
                return false;
            }
            bool ours;
            TuneReading now = TuneReading.Unknown;
            try
            {
                now = rig.ReadTuneStanding();
                ours = RadioReportsThisKeyNow(now, () => rig.RadioReportsTransmittingFor(_refusalWatchKey));
            }
            catch { ours = false; }
            if (!ours)
            {
                // Traced once per change of what stands in its way, not each poll.
                string? why = !now.Transmitting ? null : now.AnotherClient ? "another station" : "a carrier not tied to this key";
                if (why != null && why != _lateLineLastBlock)
                    Tracing.TraceLineDeferred("PTT: an unanswered key's late line not said: the radio reports " + why + " transmitting",
                        TraceLevel.Info);
                _lateLineLastBlock = why;
                return true;
            }
            _lateKeyingLine = null;
            _lateLineRig = null;
            _lateLineConnection = null;
            _lateLineLastBlock = null;
            ConfirmedKeying = Keyings;
            LateKeyingLinesConfirmed++;
            Tracing.TraceLineDeferred("PTT: the radio reports our key transmitting after its watch closed unanswered; the keying line is said now, once",
                TraceLevel.Info);
            _keyingLineOwed = late;
            SayOwedKeyingLine();
            return false;
        }

        /// <summary>
        /// Our key is still down and the watch's window has closed with the
        /// radio neither transmitting for it nor refusing (#1419, repair round
        /// 3; ruled by Noel 2026-12-16 15:59, "Yes a short sentence is fine"):
        /// one short sentence, and the key is left as it is. Not when another
        /// station is transmitting on the radio (that has its own sentence and
        /// door), and not while the radio reports a carrier the watch could not
        /// tie to this key, where "has not reported transmitting" would not be
        /// true. Push to talk's own speech switch does not govern it, as it
        /// does not govern a refusal.
        /// </summary>
        private void SayNotReportedTransmitting(TuneReading last)
        {
            if (last.AnotherStationTransmitting || last.Transmitting)
            {
                Tracing.TraceLineDeferred("PTT: no answer to our key in the watch's window, but the radio reports "
                    + (last.AnotherStationTransmitting ? "another station" : "a carrier not tied to this key")
                    + " transmitting; nothing said", TraceLevel.Info);
                return;
            }
            UnconfirmedKeysSaid++;
            string sentence = Lexicon.Get("audio.ptt.not_reported_transmitting");
            Tracing.TraceLineDeferred("PTT: our key is still down and the radio has neither transmitted nor refused; said once, the key left as it is",
                TraceLevel.Info);
            _updateStatusDisplay?.Invoke(sentence);
            int keying = Keyings;
            ScreenReaderOutput.Speak(sentence, VerbosityLevel.Critical, interrupt: false,
                subject: Radios.Speech.SpeechSubject.TransmitUnconfirmed,
                stillValid: () => Keyings == keying && State != PttState.Idle);
        }

        /// <summary>A released key's answer is still owed and the radio reads refusing (#1419, repair round 1).</summary>
        private bool RefusalPendingAndRadioRefuses()
        {
            if (_radioRefusalWatch == null) return false;
            try { return _radioRefusalRig?.ReadTuneStanding().RadioRefuses == true; }
            catch { return false; }
        }

        /// <summary>How often the watch on our key looks at the radio (#1419, repair round 2): the tune answer's own pace.</summary>
        internal const int RefusalWatchPollMs = 25;

        private DispatcherTimer? _refusalWatchTimer;

        /// <summary>
        /// Steps the watch on our key from the press until its answer (repair
        /// round 2; in round 1 only after a release, every 250 ms): the keying
        /// line follows the radio's report within a poll, and a short press is
        /// still answered once the health tick has stopped with the key. Left
        /// running when it already is.
        /// </summary>
        private void StartRefusalWatchTimer()
        {
            if (_refusalWatchTimer != null) return;
            try
            {
                var t = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = TimeSpan.FromMilliseconds(RefusalWatchPollMs) };
                t.Tick += (_, _) => StepRadioRefusalWatch();
                _refusalWatchTimer = t;
                t.Start();
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("PTT: the radio's answer to our key could not be waited for: " + ex.Message, TraceLevel.Error);
            }
        }

        private void StopRefusalWatchTimer()
        {
            var t = _refusalWatchTimer;
            _refusalWatchTimer = null;
            if (t == null) return;
            try
            {
                if (_dispatcher.CheckAccess()) t.Stop();
                else _dispatcher.BeginInvoke(new Action(t.Stop));
            }
            catch { }
        }

        /// <summary>
        /// The radio stopped transmitting while push to talk or the lock still
        /// asked for it (#1419, repair round 1; MainWindow's
        /// RadioStoppedTransmitting). Said as that, not as a bare "Receiving":
        /// on the bench of 2026-12-16 the offset moved the transmit frequency
        /// into the band while locked, the radio dropped our key itself, and
        /// the only word was "Receiving on slice A" with microphone advice. An
        /// ending of our own already on its way (our key withdrawn first, as a
        /// kill does) is the ordinary unlock, as before.
        /// </summary>
        public void RadioEndedTransmission()
        {
            if (State == PttState.Idle) return;
            // Our own ending on its way: our key withdrawn first, or a release
            // asked through the rig since it went out (the kill's own unkey,
            // which can reach here before the kill's bookkeeping; repair round 2).
            if (!_rfCommandedOn || ReleaseAskedSinceOurKey())
            {
                EscapeUnlock();
                return;
            }
            // Repair round 2 (Codex's re-check): "ended on its own" claims a
            // transmission. Said only when the radio reported this key
            // transmitting; otherwise the carrier never went out.
            if (ConfirmedKeying != Keyings)
            {
                if (RefusalPendingAndRadioRefuses())
                {
                    // The radio refused this key: the watch says why, and the
                    // reason is the only sentence.
                    Tracing.TraceLine("PTT: our key's carrier fell before the radio ever reported it transmitting, and the radio"
                        + " reads refusing; released quietly, the refusal watch says why", TraceLevel.Info);
                    GoIdle("", confirmReceive: true, noLevelAdvice: true);
                    return;
                }
                Tracing.TraceLine("PTT: our key's carrier fell before the radio ever reported it transmitting; released as an ordinary"
                    + " receive, not as a transmission the radio ended", TraceLevel.Info);
                GoIdle(ReceivingWords(), confirmReceive: true, noLevelAdvice: true);
                return;
            }
            Tracing.TraceLine("PTT: the radio ended the transmission itself while " + State + " still asked for it", TraceLevel.Info);
            GoIdle(Lexicon.Get("audio.ptt.radio_ended_transmission", ("receiving", ReceivingWords())),
                   subject: Radios.Speech.SpeechSubject.TransmitRadioEnded, confirmReceive: true, noLevelAdvice: true);
        }

        private void EndReleaseWatch(string? why)
        {
            var w = _releaseWatch;
            if (w == null) return;
            _releaseWatch = null;
            // DispatcherTimer.Stop is thread-affine; stop it where it lives,
            // or a teardown off that thread would leave it ticking.
            try
            {
                if (w.Timer is { } t)
                {
                    if (_dispatcher.CheckAccess()) t.Stop();
                    else _dispatcher.BeginInvoke(new Action(t.Stop));
                }
            }
            catch { }
            if (why != null)
                Tracing.TraceLine("PTT: release watch ended after "
                    + (ReleaseClockMs() - w.StartMs) + " ms: " + why, TraceLevel.Info);
        }

        // -------------------------------------------------------------------
        // Warning escalation timer
        // -------------------------------------------------------------------

        private void StartWarningTimer()
        {
            _warningTimer?.Stop();
            _warningTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _warningTimer.Tick += WarningTimerTick;
            _warningTimer.Start();

            // Also start beep timer (initially stopped — starts when entering Warning1)
            _beepTimer?.Stop();
            _beepTimer = new DispatcherTimer();
            _beepTimer.Tick += BeepTimerTick;
        }

        /// <summary>
        /// A planned stop that comes first owns the cut, so the ladder for a
        /// later timeout would only be noise. Only for the check's own keying
        /// (part 7j): a transmission keyed since is the operator's, nothing
        /// plans to stop it, and its warnings run.
        /// </summary>
        private bool PlannedStopOwnsTheCut =>
            PlannedStopSeconds is int planned && ThisKeyingIsTheChecks && EffectiveTimeoutSeconds > planned;

        private void WarningTimerTick(object? sender, EventArgs e)
        {
            if (State == PttState.Idle) { StopAllTimers(); return; }
            // The fifteen-minute hard kill first, on the clock that counts
            // sleep: its own timer fires late after a sleep (#1271, repair
            // round 1), and it runs regardless of everything below.
            if (CutIfHardKillOverdue("the timeout ladder's tick")) return;
            // A planned stop that comes first owns the cut, so the ladder for
            // a later timeout would only be noise. A shorter operator timeout
            // still wins, and the 15-minute hard kill runs regardless.
            if (PlannedStopOwnsTheCut) return;
            // A recording riding the lock is governed by its own ten-minute
            // limit, not the lock's timeout (#835; Noel, 2026-10-30 00:00), and
            // the clock stands still under it. The 15-minute hard kill is its
            // own timer and runs regardless.
            if (_lockClock.SendRiding)
            {
                bool going = true;
                try { going = _rideStillGoing?.Invoke() ?? true; }
                catch { going = false; }
                if (going) return;
                Tracing.TraceLine("PTT: the riding recording ended without saying so; the lock's timeout carries on",
                    TraceLevel.Warning);
                EndRecordingSendRide(_rideWhat);
            }

            var elapsed = _lockClock.ElapsedSeconds(TransmitClockMs());
            var timeout = EffectiveTimeoutSeconds;

            // Check escalation thresholds (most urgent first)
            if (elapsed >= timeout)
            {
                // User-configurable timeout reached
                EnterHardKillFromTimeout();
            }
            else if (elapsed >= timeout - _config.OhCrapSecondsBeforeTimeout && State != PttState.OhCrap)
            {
                EnterOhCrap();
            }
            else if (elapsed >= timeout - _config.Warning2SecondsBeforeTimeout && State < PttState.Warning2)
            {
                EnterWarning2();
            }
            else if (elapsed >= timeout - _config.Warning1SecondsBeforeTimeout && State < PttState.Warning1)
            {
                EnterWarning1();
            }
        }

        private void EnterWarning1()
        {
            State = PttState.Warning1;
            SoundWarning1();
        }

        /// <summary>
        /// The first warning's sentence, trace and beeps: the lock's and, since
        /// #1020, a held key's, which says its own sentence (Codex's words) and
        /// is otherwise delivered the same way.
        /// </summary>
        private void SoundWarning1(bool held = false)
        {
            string sentence = held
                ? Lexicon.Get("audio.ptt.hold_limit_approaching")
                : Lexicon.Get("audio.ptt.timeout_approaching");
            // The time limit's own subject, as the last warning and the end have:
            // at the shortest limit the second warning comes while this one is
            // being said, and without a subject this one was said again after it
            // (#1515). A copy cut by anything else is said again only while this
            // transmission lasts.
            ScreenReaderOutput.Speak(
                sentence, Radios.Speech.SpeechIntent.Queue, VerbosityLevel.Critical,
                subject: Radios.Speech.SpeechSubject.TransmitTimeLimit,
                stillValid: _transmitEpisode.StillThisTransmission());
            Tracing.TraceLine("PTT: Warning1 (10s beeps)", TraceLevel.Info);

            RestartBeeps(TimeSpan.FromSeconds(10));
            EarconPlayer.Warning1Beep();
        }

        private void EnterWarning2()
        {
            State = PttState.Warning2;
            SoundWarning2();
        }

        /// <summary>The second warning's sentence, trace and beeps: the lock's and a held key's, in its own words (#1020).</summary>
        private void SoundWarning2(bool held = false)
        {
            // Was QUEUED, which meant this could wait behind stale slider or
            // meter values while the operator was locked down and had no idea
            // a timeout was coming. A warning that arrives after the thing it
            // warns about is not a warning.
            string sentence = held
                ? Lexicon.Get("audio.ptt.hold_limit_soon")
                : Lexicon.Get("audio.ptt.timeout_soon");
            // It replaces the first one, by the subject they share (#1515).
            ScreenReaderOutput.Speak(
                sentence, Radios.Speech.SpeechIntent.Interrupt, VerbosityLevel.Critical,
                subject: Radios.Speech.SpeechSubject.TransmitTimeLimit,
                stillValid: _transmitEpisode.StillThisTransmission());
            Tracing.TraceLine("PTT: Warning2 (5s beeps)", TraceLevel.Info);

            RestartBeeps(TimeSpan.FromSeconds(5));
            EarconPlayer.Warning2Beep();
        }

        private void EnterOhCrap()
        {
            State = PttState.OhCrap;
            SoundOhCrap();
        }

        /// <summary>The last warning's sentence, trace and beeps: the lock's and a held key's, in its own words (#1020).</summary>
        private void SoundOhCrap(bool held = false)
        {
            // URGENT: interrupt AND flush. Plain interrupt stops what is being
            // spoken but leaves the queue standing, so a stale meter or slider
            // readout could still play out ON TOP of a warning that the radio
            // is about to stop transmitting. This is the one place in the
            // application where that ordering is a safety question rather than
            // a tidiness one.
            // The subject is the time-limit incident, shared with the
            // announcement that the transmission HAS ended (below, through
            // GoIdle). Since an Urgent warning became a protected obligation,
            // a sentence with no subject can be retired by nothing — so this
            // one would have queued behind its own outcome instead of being
            // covered by it.
            // "About to end" is about THIS transmission while it is running;
            // its outcome supersedes it by subject, and a new transmission
            // withdraws an unheard copy the same way the cut's is (blocker 6).
            string sentence = held
                ? Lexicon.Get("audio.ptt.hold_limit_ending")
                : Lexicon.Get("audio.ptt.timeout_ending_now");
            ScreenReaderOutput.Speak(
                sentence, Radios.Speech.SpeechIntent.Urgent, VerbosityLevel.Critical,
                subject: Radios.Speech.SpeechSubject.TransmitTimeLimit,
                stillValid: _transmitEpisode.StillThisTransmission());
            Tracing.TraceLine("PTT: OhCrap (1s beeps)", TraceLevel.Info);

            RestartBeeps(TimeSpan.FromSeconds(1));
            EarconPlayer.OhCrapBeep();
        }

        private void EnterHardKillFromTimeout()
        {
            AskTheSafetyStopsUnkeyFirst();
            Tracing.TraceLine("PTT: Timeout hard kill", TraceLevel.Warning);
            EarconPlayer.HardKillTone();
            // The same owner as the "about to end" warning above: this is that
            // incident's outcome, and it covers the warning's fact rather than
            // queueing behind it.
            GoIdle(Lexicon.Get("audio.ptt.timed_out"), forceSpeech: true,
                   subject: Radios.Speech.SpeechSubject.TransmitTimeLimit, safetyStop: true);
        }

        /// <summary>
        /// The warning beeps at a new interval. The lock's ladder creates the
        /// beep timer when it starts; a held key's never ran that, so it is
        /// made here when it is missing (#1020).
        /// </summary>
        private void RestartBeeps(TimeSpan interval)
        {
            if (_beepTimer == null)
            {
                _beepTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher);
                _beepTimer.Tick += BeepTimerTick;
            }
            _beepTimer.Stop();
            _beepTimer.Interval = interval;
            _beepTimer.Start();
        }

        private void BeepTimerTick(object? sender, EventArgs e)
        {
            if (State == PttState.Idle) return;

            // A held key's warning is a stage of the hold, not a state (#1020).
            switch (State == PttState.PttHold ? _holdStage : State)
            {
                case PttState.Warning1: EarconPlayer.Warning1Beep(); break;
                case PttState.Warning2: EarconPlayer.Warning2Beep(); break;
                case PttState.OhCrap: EarconPlayer.OhCrapBeep(); break;
            }
        }

        // -------------------------------------------------------------------
        // Hard kill timer (absolute 15-min, non-configurable)
        // -------------------------------------------------------------------

        private void StartHardKillTimer()
        {
            _hardKillTimer?.Stop();
            _hardKillDueMs = TransmitClockMs() + PttConfig.HardKillSeconds * 1000L;
            _hardKillTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(PttConfig.HardKillSeconds)
            };
            _hardKillTimer.Tick += (s, e) => HardKillNow();
            _hardKillTimer.Start();
        }

        /// <summary>
        /// How late the hard kill's own timer must be before the overdue check
        /// acts instead. While the computer is awake that timer fires on time,
        /// and a ladder tick landing in the same few milliseconds must not
        /// claim the cut, so awake behaviour is exactly as before. After a
        /// sleep the timer is late by the time asleep, far past this.
        /// </summary>
        private const long HardKillLateMs = 1000;

        /// <summary>
        /// The fifteen-minute hard kill: the timer's own action, and the overdue
        /// check's, which passes <paramref name="late"/> to say why it acted.
        /// The unkey is asked before any line is written, as every limit asks it.
        /// </summary>
        private void HardKillNow(string? late = null)
        {
            _hardKillTimer?.Stop();
            _hardKillDueMs = long.MaxValue;
            if (State != PttState.Idle)
            {
                AskTheSafetyStopsUnkeyFirst();
                Tracing.TraceLine("PTT: HARD KILL (15 min absolute)" + (late == null ? "" : "; " + late), TraceLevel.Warning);
                EarconPlayer.HardKillTone();
                GoIdle(Lexicon.Get("audio.ptt.hard_limit"), forceSpeech: true, safetyStop: true);
            }
        }

        /// <summary>
        /// Runs the hard kill now when its deadline has passed on
        /// <see cref="TransmitClockMs"/>, which counts sleep. True when it cut.
        /// While the computer is awake the kill's own timer gets there first and
        /// this finds nothing; it matters after a sleep, when that timer is
        /// late by the time asleep (#1271, repair round 1).
        /// </summary>
        private bool CutIfHardKillOverdue(string seenBy)
        {
            if (State == PttState.Idle || _hardKillDueMs == long.MaxValue) return false;
            long overdue = TransmitClockMs() - _hardKillDueMs;
            if (overdue < HardKillLateMs) return false;
            // No line of its own: HardKillNow asks the unkey before it writes one.
            HardKillNow("the limit passed " + (overdue / 1000) + " s ago and was seen by " + seenBy
                + ", its timer being late, as after a sleep");
            return true;
        }

        // -------------------------------------------------------------------
        // Waking from sleep (#1271, repair round 1)
        // -------------------------------------------------------------------
        //
        // On .NET 11 a DispatcherTimer's interval does not count time asleep,
        // so after a sleep every limit's timer is late by the time asleep: the
        // one-second ladders by up to a second, the fifteen-minute kill by the
        // whole sleep. The limits' clocks count sleep, so the late tick gets the
        // answer right, but a transmit limit should not wait for a late tick.
        // When Windows reports the resume, every limit is checked at once.

        /// <summary>
        /// Start watching for Windows resuming from sleep; idempotent. The app
        /// calls it on the controller it builds (MainWindow). Tests do not: they
        /// call <see cref="OnSystemResumed"/> directly, and never subscribe a
        /// test process to system power events. Stopped by <see cref="Dispose"/>.
        /// </summary>
        public void WatchSystemResume()
        {
            if (_resumeHandler != null || _disposed) return;
            _resumeHandler = (_, e) =>
            {
                if (e.Mode != Microsoft.Win32.PowerModes.Resume) return;
                try { _dispatcher.BeginInvoke(new Action(OnSystemResumed)); }
                catch (Exception ex)
                {
                    Tracing.TraceLine("PTT: the resume check could not be posted: " + ex.Message, TraceLevel.Error);
                }
            };
            try { Microsoft.Win32.SystemEvents.PowerModeChanged += _resumeHandler; }
            catch (Exception ex)
            {
                _resumeHandler = null;
                Tracing.TraceLine("PTT: the resume watch could not start (" + ex.Message
                    + "); the limits are still checked on their next tick", TraceLevel.Error);
            }
        }

        private void StopWatchingSystemResume()
        {
            var h = _resumeHandler;
            _resumeHandler = null;
            if (h == null) return;
            try { Microsoft.Win32.SystemEvents.PowerModeChanged -= h; } catch { }
        }

        /// <summary>
        /// Windows has resumed from sleep: check every transmit limit now, on
        /// the clocks that counted the sleep, and end the transmission at once
        /// when one has passed. Nothing happens when nothing is keyed, or when
        /// no limit has passed. On the dispatcher thread.
        /// </summary>
        internal void OnSystemResumed()
        {
            if (_disposed || State == PttState.Idle) return;
            // Deferred: a stalled trace listener must not hold the cuts below.
            Tracing.TraceLineDeferred("PTT: the computer resumed from sleep while " + State + "; checking the transmit limits now",
                TraceLevel.Info);
            if (CutIfHardKillOverdue("the resume check")) return;
            if (State == PttState.PttHold)
            {
                if (_holdTimer != null) HoldTimerTick(null, EventArgs.Empty);
                return;
            }
            if (_warningTimer != null) WarningTimerTick(null, EventArgs.Empty);
        }

        // -------------------------------------------------------------------
        // The held key's limit (#1020)
        // -------------------------------------------------------------------
        //
        // Ruled by Noel 2026-11-09 20:27 and 2026-11-11 11:41: every held push
        // to talk (Ctrl+Space on Home, a dialog's hold, the system-wide key)
        // warns 30, 15 and 5 seconds before fifteen minutes and is then ended,
        // counted from its FIRST press, so a screen reader's release-and-press
        // pairs are one hold. The lock's timeout (180 s by default) is the
        // lock's only. Until this, a held key had no limit at all: the ladder
        // and the hard kill started only from EnterLocked.
        //
        // The warnings are a STAGE of the hold (_holdStage), never a state of
        // their own: State stays PttHold, so a release in a warning unkeys
        // through PttUp's one branch, and every reader of "is a hold in
        // flight" (the edges, the dialog door, the system-wide watchdog) still
        // sees one. The sentences and beeps are the lock's, shared.
        //
        // One timer, ticking each second against an injectable clock, so a
        // test reaches minute fifteen without waiting for it. It is bound to
        // the rig, connection and controller lifetime the hold keyed, and
        // stops at teardown, so it can never act on the next connection.

        /// <summary>
        /// The held key's clock, in milliseconds, including time asleep
        /// (<see cref="SleepInclusiveClock"/>; #1271, repair round 1), so a hold
        /// that slept past its fifteen minutes ends when the computer wakes.
        /// Replaced by tests.
        /// </summary>
        internal Func<long> HoldClockMs { get; set; } = SleepInclusiveClock.NowMs;

        /// <summary>
        /// Told when this controller ends a hold the operator may still be
        /// pressing (#1020, its limit): MainWindow latches it as an app-ended
        /// hold (round five, 7a), so a key still down, or a screen reader's
        /// next synthetic down, keys nothing until the hold filter confirms a
        /// real release.
        /// </summary>
        internal Action<string>? HoldEndedByApp { get; set; }

        /// <summary>The held key's warning stage: PttHold before any warning, then Warning1, Warning2, OhCrap; Idle when no hold.</summary>
        internal PttState HoldStage => State == PttState.PttHold ? _holdStage : PttState.Idle;

        private DispatcherTimer? _holdTimer;
        private readonly Radios.PttHoldSpan _holdSpan = new Radios.PttHoldSpan();
        private PttState _holdStage = PttState.PttHold;
        private PttState _holdStageAtRelease = PttState.PttHold;
        private bool _holdReleasing;
        private ReleaseConnection? _holdOn;
        private int _holdLifetime;

        /// <summary>A hold began: count it, from its first press, and start its limit.</summary>
        private void BeginHoldLimit()
        {
            long now = HoldClockMs();
            bool continued = _holdSpan.NoteDown(now);
            _holdStage = continued ? _holdStageAtRelease : PttState.PttHold;
            _holdStageAtRelease = PttState.PttHold;
            _holdOn = ConnectionNow();
            _holdLifetime = _lifetime;
            if (continued)
                Tracing.TraceLine("PTT: this press came inside the hold filter's longest bridge after the last release, "
                    + "so it continues that hold: its limit is still counted from the first press, "
                    + (_holdSpan.HeldMs(now) / 1000) + " s ago", TraceLevel.Info);
            // A continued hold already in a warning keeps its beeps.
            switch (_holdStage)
            {
                case PttState.Warning1: RestartBeeps(TimeSpan.FromSeconds(10)); break;
                case PttState.Warning2: RestartBeeps(TimeSpan.FromSeconds(5)); break;
                case PttState.OhCrap: RestartBeeps(TimeSpan.FromSeconds(1)); break;
            }
            try
            {
                _holdTimer?.Stop();
                _holdTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
                {
                    Interval = TimeSpan.FromSeconds(1),
                };
                _holdTimer.Tick += HoldTimerTick;
                _holdTimer.Start();
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("PTT: the held key's limit could not start: " + ex.Message, TraceLevel.Error);
            }
        }

        /// <summary>
        /// The held key's limit stops without ending anything: the hold became
        /// the lock, or the radio is being torn down. Thread-affine like every
        /// timer here, so stopped where it lives.
        /// </summary>
        private void EndHoldLimit(string why)
        {
            var t = _holdTimer;
            _holdTimer = null;
            _holdSpan.Forget();
            _holdStage = PttState.PttHold;
            _holdStageAtRelease = PttState.PttHold;
            if (t == null) return;
            try
            {
                if (_dispatcher.CheckAccess()) t.Stop();
                else _dispatcher.BeginInvoke(new Action(t.Stop));
            }
            catch { }
            Tracing.TraceLine("PTT: the held key's limit stood down: " + why, TraceLevel.Info);
        }

        /// <summary>
        /// Why the hold this timer counts is no longer this controller's to
        /// end, or null while it is: the same rig, connection and lifetime the
        /// hold keyed on.
        /// </summary>
        private string? WhyHoldNotCurrent()
        {
            if (_disposed || _holdLifetime != _lifetime) return "the radio was torn down or the controller is gone";
            if (_holdOn is not { } on) return "no connection was recorded for the hold";
            var now = ConnectionNow();
            if (!on.SameRig(now)) return "a different radio";
            if (!on.SameConnection(now)) return "a different connection";
            return null;
        }

        private void HoldTimerTick(object? sender, EventArgs e)
        {
            if (State != PttState.PttHold)
            {
                (sender as DispatcherTimer)?.Stop();
                return;
            }
            if (WhyHoldNotCurrent() is { } stale)
            {
                // Never act on a radio this hold did not key: stop, say
                // nothing, unkey nothing (the class of #915, kept out of the
                // held key's own timer).
                (sender as DispatcherTimer)?.Stop();
                Tracing.TraceLine("PTT: the held key's limit stood down without acting: " + stale, TraceLevel.Warning);
                return;
            }

            long held = _holdSpan.HeldMs(HoldClockMs());
            long kill = PttConfig.HardKillSeconds * 1000L;
            if (held >= kill)
            {
                EndHoldAtLimit();
            }
            else if (held >= kill - PttConfig.HeldKeyLastWarningSecondsBeforeKill * 1000L && _holdStage < PttState.OhCrap)
            {
                _holdStage = PttState.OhCrap;
                SoundOhCrap(held: true);
            }
            else if (held >= kill - PttConfig.HeldKeyWarning2SecondsBeforeKill * 1000L && _holdStage < PttState.Warning2)
            {
                _holdStage = PttState.Warning2;
                SoundWarning2(held: true);
            }
            else if (held >= kill - PttConfig.HeldKeyWarning1SecondsBeforeKill * 1000L && _holdStage < PttState.Warning1)
            {
                _holdStage = PttState.Warning1;
                SoundWarning1(held: true);
            }
        }

        /// <summary>
        /// Fifteen minutes from the hold's first press: end it, with the held
        /// key's own limit sentence under the time-limit subject, so it covers the
        /// last warning rather than queueing behind it. Then MainWindow latches
        /// the hold (#1020, trap 2), because the key may still be down.
        /// </summary>
        private void EndHoldAtLimit()
        {
            AskTheSafetyStopsUnkeyFirst();
            Tracing.TraceLine("PTT: HARD KILL (a held push to talk, " + PttConfig.HardKillSeconds
                + " s from its first press)", TraceLevel.Warning);
            EarconPlayer.HardKillTone();
            GoIdle(Lexicon.Get("audio.ptt.hold_limit_released"), forceSpeech: true,
                   subject: Radios.Speech.SpeechSubject.TransmitTimeLimit, safetyStop: true);
            try { HoldEndedByApp?.Invoke("the held push to talk reached its " + (PttConfig.HardKillSeconds / 60) + "-minute limit"); }
            catch (Exception ex)
            {
                Tracing.TraceLine("PTT: latching the hold the limit ended failed: " + ex.Message, TraceLevel.Error);
            }
        }

        // -------------------------------------------------------------------
        // ALC auto-release monitoring
        // -------------------------------------------------------------------

        private void StartAlcTimer()
        {
            _alcTimer?.Stop();
            _alcTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _alcTimer.Tick += AlcTimerTick;
            _alcTimer.Start();
        }

        private void AlcTimerTick(object? sender, EventArgs e)
        {
            if (State == PttState.Idle && !ExternalTransmitWatch)
            {
                // In every state the watch on our key is stepped on this tick:
                // a key released before its answer is abandoned here, on the
                // tick that stops this timer (#1419).
                StepRadioRefusalWatch();
                _alcTimer?.Stop();
                return;
            }

            var rig = _getRigControl();
            if (rig == null) { StepRadioRefusalWatch(); return; }

            _healthTxSeconds++;

            // The reflected-power cut is judged, and when due its unkey asked,
            // BEFORE the watch on our key (#1470, repair round 5). The watch's
            // Keyed answer says the keying line, whose words read the app's
            // slice roster under its lock and whose speech goes through the
            // speech arbiter, which holds its own lock across trace lines; a
            // stall in either, measured by both rechecks, held this cut with
            // speech on and off. A cut ends the transmission: the watch then
            // finds the controller Idle and the keying line it owed is not
            // said, so no "Transmitting" follows the cut's own words. The
            // warning's half stays after the watch, so the warning and the
            // keying line keep their old order.
            bool cutNow = CutOnReflectedPower(rig, out TransmitPowerReading reflectedReading, out bool reflectedTuning);
            StepRadioRefusalWatch();
            if (cutNow) return;   // Idle: nothing below applies
            // The radio refused our key on this tick: released, as before, and
            // nothing more is judged of a transmission that never went out.
            if (State == PttState.Idle && !ExternalTransmitWatch)
            {
                _alcTimer?.Stop();
                return;
            }

            // Runs in EVERY transmit state, held PTT included. Everything below
            // this line is about an unattended LOCK — the auto-release exists
            // because nobody has a finger on the key, and the audio-quality
            // warnings can afford to wait five seconds. Power coming back can
            // not: it is arriving at the finals now, and it does not care which
            // key the operator is holding.
            //
            // AND IT RUNS IN DUMMY LOAD MODE TOO. This line originally read
            // `if (!rig.DummyLoadMode)`, copied from the dead-carrier check
            // below where skipping is correct because drive genuinely behaves
            // differently. For reflected power it is backwards, and backwards
            // in the worst possible way: a declared dummy load is the case where
            // near-zero reflected power is MOST expected, so a high reading
            // there is MORE diagnostic, not less. On 2026-08-22 the fault was
            // precisely a dummy load connected to the port that was not
            // selected — so the original gate would have silenced this warning
            // in the exact scenario it was written for.
            //
            // The cut's half ran above, before the watch on our key; this is
            // the warning's half, on the same sample.
            WarnOnReflectedPower(rig, reflectedReading, reflectedTuning);

            // An EXTERNAL transmit stops here: the watch exists for the live
            // reflected check alone. Everything below is the lock and hold
            // machinery of transmissions this controller owns, and applying
            // it to a transmit-check probe would fight the measurement.
            if (State == PttState.Idle) return;

            // A held PTT stops here. The state machine has always treated hold
            // as the operator's own hand on the key, and this preserves that.
            if (State == PttState.PttHold) return;

            // Skip dead-carrier monitoring in dummy load mode — drive behaves differently
            if (rig.DummyLoadMode) { _alcZeroConsecutiveSeconds = 0; return; }

            // Skip when disabled (0 = disabled)
            if (_config.AlcAutoReleaseSeconds <= 0) return;

            if (rig.SwAlcDb < NoSignalDbfs) // no modulation this second (was HWALC, always ~0)
            {
                _alcZeroConsecutiveSeconds++;
                if (_alcZeroConsecutiveSeconds >= _config.AlcAutoReleaseSeconds)
                {
                    Tracing.TraceLine($"PTT: ALC auto-release after {_alcZeroConsecutiveSeconds}s of zero signal", TraceLevel.Info);
                    GoIdle(Lexicon.Get("audio.ptt.no_signal_release"), forceSpeech: true);
                    return;
                }
            }
            else
            {
                _alcZeroConsecutiveSeconds = 0;
            }

            // TX health monitor
            _healthLockSeconds++;

            // Transmit audio, on its own schedule — see MonitorTransmitAudio.
            MonitorTransmitAudio(rig);

            if (_healthLockSeconds >= 5)
            {
                if (!_healthAlcHighWarned && rig.SwAlcDb > AlcHotDbfs)
                {
                    _healthAlcHighWarned = true;
                    ScreenReaderOutput.Speak(Lexicon.Get("audio.ptt.mic_level_too_high"), VerbosityLevel.Critical);
                    Tracing.TraceLine($"PTT: Health warning — ALC pegging (SW ALC {rig.SwAlcDb:F1} dBFS)", TraceLevel.Info);
                }
            }
        }

        /// <summary>
        /// Everything that decides which path transmit audio takes, as one
        /// comparable string, so a proof taken on one path is never trusted on
        /// another.
        /// </summary>
        /// <remarks>
        /// <b>The Windows capture device is deliberately empty here, and that is
        /// a real gap worth knowing about.</b> Nothing reachable from this class
        /// reports the device the audio engine actually opened — the saved
        /// selection lives in <c>audioDevices.xml</c> and the live one is
        /// internal to JJPortaudio. The operator changing devices through the
        /// audio devices dialog is covered instead by an explicit
        /// <see cref="MicPathVerification.Invalidate"/> there, which is the
        /// route a change is actually made through. What is NOT covered is a
        /// microphone physically unplugged, or swapped in Windows' own sound
        /// settings, part-way through a proven ten minutes. The parameter is
        /// kept so that whoever exposes the live device has one place to put it.
        /// </remarks>
        private static string MicPathSignatureFor(FlexBase rig) =>
            TransmitSafety.MicPathSignature(
                rig.ConnectedSerial, rig.MicSource, rig.PCAudio, audioDeviceId: "");

        /// <summary>
        /// Watch whether transmit audio is arriving, and latch the SUCCESS
        /// (#459).
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>What was here before, and why it fired on a working station.</b>
        /// The check ran on the first tick where the locked window reached five
        /// seconds, asked whether the SC_MIC peak-hold had risen above
        /// <c>-45 dBFS</c>, and latched the answer forever. Two things follow
        /// from that, and both bit a real operator on the air.
        /// </para>
        /// <para>
        /// First, it was a LEVEL test standing in for a PRESENCE test. An
        /// operator measured at -92.59 dBFS while audible on the air and making
        /// contacts sits 47 dB below that threshold, so he was told his
        /// microphone was dead on every transmission. The meter already
        /// distinguishes the two faults: nothing arriving at all reads the
        /// -150 floor sentinel, and -92 is emphatically not -150. So the test
        /// is now "did anything arrive", and the level is a separate, quieter
        /// question answered at the end of the over.
        /// </para>
        /// <para>
        /// Second, it latched the FAILURE. Because the peak-hold only ever
        /// grows, a verdict of "silent" at five seconds could be false by six —
        /// the warning could be contradicted by the meter before the sentence
        /// finished being spoken. An operator who keys up, gathers his thoughts
        /// for five seconds and then talks for four minutes was told his
        /// microphone was dead. Latching the success instead cannot go wrong
        /// that way: once audio has arrived, that answer can never become
        /// false. So the window is watched to its end rather than judged at a
        /// moment, and it is ten seconds rather than five, because five is a
        /// normal amount of time to think before speaking.
        /// </para>
        /// <para>
        /// The proof then outlives the transmission for ten minutes
        /// (<see cref="MicPathVerification"/>), so a working station is not
        /// re-examined on every over — but only for as long as the audio path
        /// is unchanged.
        /// </para>
        /// </remarks>
        private void MonitorTransmitAudio(FlexBase rig)
        {
            if (_healthMicVerified || _healthSilentMicWarned) return;

            string signature = MicPathSignatureFor(rig);

            // Proven recently, on this same path: say nothing and stop looking.
            if (MicPathVerification.Holds(signature))
            {
                _healthMicVerified = true;
                return;
            }

            switch (TransmitSafety.JudgeMicPath(rig.ScMicMaxDb, _healthLockSeconds,
                                                 rig.ScMicReportedSinceReset))
            {
                case TransmitSafety.MicPathVerdict.Verified:
                    _healthMicVerified = true;
                    MicPathVerification.NoteVerified(signature);
                    Tracing.TraceLine(
                        $"PTT: transmit audio is arriving (SC_MIC peak {rig.ScMicMaxDb:F1} dBFS "
                        + $"after {_healthLockSeconds}s) — nothing said, and the path is proven "
                        + "until it changes", TraceLevel.Info);
                    break;

                case TransmitSafety.MicPathVerdict.NothingArrived:
                    _healthSilentMicWarned = true;
                    // Urgent, and worded for the fault it actually is: nothing
                    // reached the radio, which means the device, the profile or
                    // the microphone itself — not a level to nudge.
                    // Its own owner, not a shared safety subject: transmitting
                    // into silence and power coming back are different faults
                    // and neither covers the other.
                    ScreenReaderOutput.Speak(
                        Lexicon.Get("audio.ptt.no_transmit_audio"),
                        Radios.Speech.SpeechIntent.Urgent,
                        VerbosityLevel.Critical,
                        subject: Radios.Speech.SpeechSubject.NoTransmitAudio);
                    Tracing.TraceLine(
                        $"PTT: no transmit audio at all — SC_MIC peak still at the "
                        + $"{TransmitSafety.MicNothingArrivedDbfs:F0} dBFS floor after "
                        + $"{_healthLockSeconds}s, from a meter copy that IS reporting. "
                        + rig.ScMicElectionText, TraceLevel.Warning);
                    break;

                case TransmitSafety.MicPathVerdict.NoTelemetry:
                    // Nothing is said. A floor from a meter that never reported
                    // is not silence, it is not being connected to the
                    // instrument — the warning that fired on Don's working
                    // station on 2026-09-01 (#502). Traced once, with the whole
                    // election, so the person reading the trace can see which
                    // copies exist and that none of them spoke.
                    if (_healthMicTelemetryMissingTraced) break;
                    _healthMicTelemetryMissingTraced = true;
                    Tracing.TraceLine(
                        $"PTT: cannot judge transmit audio — no SC_MIC sample since key-down "
                        + $"after {_healthLockSeconds}s, so the floor is not evidence and nothing is said. "
                        + rig.ScMicElectionText, TraceLevel.Warning);
                    break;
            }
        }

        /// <summary>
        /// The gain-staging advice, if this transmission earned it: audio DID
        /// arrive, so nothing is wrong with the path, but it never got anywhere
        /// near a usable level.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Deliberately at unkey rather than mid-transmission, and deliberately
        /// not urgent (#459). A level is something the operator adjusts next
        /// over; interrupting them to say so is the noise that teaches people to
        /// stop listening to this whole class of warning. Waiting to the end
        /// also means the peak-hold has seen the entire window, so the advice
        /// cannot be contradicted a second after it is given — which is the
        /// same mistake, in miniature, that the silent-mic warning was making.
        /// </para>
        /// <para>
        /// The threshold is still <see cref="SilentMicDbfs"/> and it is still
        /// -45. Noel ruled on 2026-09-01 that the shape is fixed now and the
        /// NUMBER is set later from measurement across both radios: the one
        /// spoken reading we hold came from a window that may have had very
        /// little talking in it, and guessing a second number is how the first
        /// one got here.
        /// </para>
        /// </remarks>
        private string MicLevelAdviceOrEmpty(FlexBase? rig, PttState wasState)
        {
            if (rig == null) return "";
            if (wasState != PttState.Locked) return "";
            if (_healthMicLevelAdvised || !_healthMicVerified) return "";
            // Too short a window to have heard the operator's real peaks.
            if (_healthLockSeconds < 5) return "";
            if (!TransmitSafety.ShouldAdviseMicLevel(rig.ScMicMaxDb, SilentMicDbfs)) return "";

            _healthMicLevelAdvised = true;
            Tracing.TraceLine(
                $"PTT: transmit audio arrived but stayed low (SC_MIC peak {rig.ScMicMaxDb:F1} "
                + $"dBFS over {_healthLockSeconds}s) — level advice at unkey, not an alarm",
                TraceLevel.Info);
            return Lexicon.Get("audio.ptt.mic_level_low");
        }

        /// <summary>
        /// Speaks once per transmission when most of the transmit power is
        /// arriving back instead of leaving.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This exists because on 2026-08-22 the bench 8600 transmitted into an
        /// EMPTY ANT1 connector — the dummy load was sitting on ANT2 — and threw
        /// 76 percent of its output straight back into the finals, while the
        /// radio's own SWR meter reported 1.008 and nothing in the app said a
        /// word. Two full sessions of measurements were taken through that
        /// silence. The operator is blind and cannot read the port labels on the
        /// back of the radio, which is precisely why the software has to be the
        /// thing that notices.
        /// </para>
        /// <para>
        /// It reads forward and reflected power rather than the SWR meter, for
        /// the reason above. It names the transmit antenna, because "check the
        /// antenna" is advice and "check ANT1" is an instruction. And it stands
        /// down while the tuner is running, since a tune cycle transmits into a
        /// deliberately bad match on purpose — a warning that fires on every
        /// routine tune-up is one the operator stops hearing before the day it
        /// matters.
        /// </para>
        /// <para>
        /// Once per transmission, not once per second. A warning that repeats
        /// while the operator is trying to act on it is noise.
        /// </para>
        /// <para>
        /// Two halves, so the health tick can judge and ask the cut before
        /// the watch on our key, and say the warning after it (#1470, repair
        /// round 5): <see cref="CutOnReflectedPower"/>, then
        /// <see cref="WarnOnReflectedPower"/>. Called whole, as here, they run
        /// one after the other on the same sample, exactly as they always did.
        /// </para>
        /// </remarks>
        private void CheckReflectedPower(FlexBase rig)
        {
            if (CutOnReflectedPower(rig, out TransmitPowerReading reading, out bool tuning)) return;
            WarnOnReflectedPower(rig, reading, tuning);
        }

        /// <summary>
        /// The reflected-power cut's half of <see cref="CheckReflectedPower"/>:
        /// one sample read and observed, the cut judged, and when it is due,
        /// its unkey asked before anything else, then its line, earcon, words
        /// and hold. True when it cut. <paramref name="reading"/> and
        /// <paramref name="tuning"/> are the sample the warning's half judges
        /// when it did not.
        /// </summary>
        /// <remarks>
        /// The health tick runs this BEFORE the watch on our key (#1470,
        /// repair round 5): the watch's keying line builds its words from the
        /// app's slice roster and speaks them through the speech arbiter, and a
        /// stall in either held the cut behind it, with no held-key watchdog
        /// behind a locked carrier.
        /// </remarks>
        private bool CutOnReflectedPower(FlexBase rig, out TransmitPowerReading reading, out bool tuning)
        {
            // ONE reading, not two property gets (#453). Forward and reflected
            // arrive as two separate meter callbacks into two separate fields,
            // so reading them one after the other samples two different
            // instants — and on a speech envelope, where forward power plunges
            // toward zero between syllables many times a second, that puts a
            // small forward reading underneath a slightly older, larger
            // reflected one and spikes the ratio. It ended real transmissions
            // on a correctly matched antenna, and only ever on voice, never on
            // a tune: a tune is a steady carrier, so there is no envelope and
            // no skew.
            reading = rig.ReadTransmitPower();

            // Tuning, read FRESH from the radio every tick and remembered by
            // nobody (#453, the manual-tune half). Two things count:
            //
            //  - The radio's own ATU cycle, as before.
            //  - The operator's tune carrier (Ctrl+Shift+T) while THIS
            //    controller owns the transmission. A tester's 6300 has no
            //    internal tuner; he drives a remote one with that carrier, so
            //    the ATU flag never fires on his station. The carrier state
            //    comes from the radio (FlexBase.TxTune reads FlexLib's TXTune)
            //    and NOT from the FlexAntTunerStartStop event, which carries a
            //    start for this path and no stop — the stop is raised only
            //    inside FlexTunerOn, which the carrier toggle does not go
            //    through. A flag latched from that event would silence this
            //    alarm for good the first time a carrier was dropped by the
            //    kill switch, the radio's own timeout or another client. The
            //    radio's state cannot latch: whatever drops the carrier clears
            //    it. Owned transmissions only, because during an external
            //    watch the carrier up is a transmit check's own probe, which
            //    is a measurement and must be judged.
            //
            // Unreadable means NOT tuning: an unknown must never silence a
            // safety alarm.
            bool tuneCarrierUp;
            try { tuneCarrierUp = rig.TxTune; } catch { tuneCarrierUp = false; }
            tuning = rig.ATUTuneInProgress || (State != PttState.Idle && tuneCarrierUp);

            int inconsistentBefore = _reflectedRun.IncoherentSamples;
            _reflectedRun.Observe(reading, _healthTxSeconds);
            // These two lines come before the cut is judged, so they are
            // deferred, stamped when queued: nothing may wait before its unkey.
            if (_reflectedRun.IncoherentSamples == 1 && inconsistentBefore == 0)
                Tracing.TraceLineDeferred(
                    "PTT: declining to judge reflected power — " + reading.WhyNotCoherent,
                    TraceLevel.Info);

            // A sustained bad run that ended in a good sample: the match went
            // from bad to fine while the operator kept transmitting, which is
            // what a remote tuner finding its match looks like from here.
            // Nothing is said; the trace is the corroboration a tester's "my
            // tuner said 1.7" never had (#453).
            if (_reflectedRun.JustRecovered)
                Tracing.TraceLineDeferred(
                    "PTT: reflected power settled — " + _reflectedRun.LastRecovery
                    + " — nothing said; that is what a tuner finding its match looks like",
                    TraceLevel.Info);

            // The CUT (#224), on either of two rungs (#571 tier 1). The SHARE
            // rung: after the alarm has fired, a further bad sample at real
            // power ends the transmission — two distinct bad samples by
            // construction, since the warning latched on an earlier tick and
            // this reads the current one, so a key-down transient can never
            // cut. The WATTS rung: ten watts or more coming back on two
            // coherent samples in a row, whatever the share, because
            // reflected watts is what heats the finals and a voice trough
            // cannot fake it. Both only when the operator turned the setting
            // on. Only for transmissions THIS CONTROLLER owns: during an
            // external watch (a transmit-check probe) the state is Idle. That
            // is no longer a decision not to protect the probe — since #236
            // the checks carry the same cut, through the same TransmitSafety
            // rule, on TransmitKillSwitch's own thread, where it can actually
            // run while the stage blocks this one.
            TransmitSafety.ReflectedCut cut = State == PttState.Idle
                ? TransmitSafety.ReflectedCut.None
                : TransmitSafety.JudgeReflectedCut(
                    _config.CutTransmitOnReflectedAlarm, _healthReflectedWarned,
                    reading, _reflectedRun, tuning);
            if (cut != TransmitSafety.ReflectedCut.None)
            {
                AskTheSafetyStopsUnkeyFirst();
                Tracing.TraceLine(
                    $"PTT: reflected-power CUT on the {cut.ToString().ToLowerInvariant()} rung — "
                    + $"{reading.ReflectedWatts:F1} W back"
                    + (float.IsNaN(reading.ReflectedShare) ? "" : $" ({reading.ReflectedShare * 100f:F0}%)")
                    + $" at {reading.ForwardWatts:F1} W forward, setting is on", TraceLevel.Warning);
                // A blind operator has no visual cue their transmit ended and
                // will keep talking: warning earcon first, then GoIdle's
                // Urgent speech says what happened, why, and that they are no
                // longer on the air — in the rung's own unit, never the
                // other's (#237).
                EarconPlayer.WarningAlarmTone();
                string cutAntenna = rig.TXAntennaName ?? "";
                bool held = State == PttState.PttHold;
                GoIdle(TransmitSafety.ReflectedCutTextFor(cut, reading, cutAntenna,
                           rig.CurrentVoxSettingIfOn() == FlexBase.VoxSetting.SimpleVox),
                       forceSpeech: true,
                       subject: Radios.Speech.SpeechSubject.ReflectedPowerCut, safetyStop: true);
                // A cut that ends a HELD push to talk ends a hold the operator
                // may still be pressing, as the limit (#1020) and the kill
                // (#1089) do: MainWindow latches it, so a screen reader's next
                // synthetic down keys nothing until a real release. Until this
                // that down read as a fresh press, and once the hold below ran
                // out the radio keyed again into the same fault (the second
                // check of #1089, R1).
                if (held)
                {
                    try { HoldEndedByApp?.Invoke("the reflected-power cut ended it"); }
                    catch (Exception ex)
                    {
                        Tracing.TraceLine("PTT: latching the hold the cut ended failed: " + ex.Message, TraceLevel.Error);
                    }
                }
                // And nothing re-keys into the same fault for the next few
                // seconds (#571). After GoIdle on purpose: the cut sentence is
                // Urgent and goes first; the hold's VOX note queues behind it.
                // Only this cut starts a hold — the timeout, the ALC release
                // and the hard kill do not (Noel, 2026-10-22 05:14).
                BeginCutHold(rig, cut, reading, cutAntenna);
                return true;
            }
            return false;
        }

        /// <summary>
        /// The warning's half of <see cref="CheckReflectedPower"/>, on the
        /// sample <see cref="CutOnReflectedPower"/> read and did not cut on:
        /// the settling rule, then the once-per-transmission warning. The
        /// health tick runs it after the watch on our key, where the whole
        /// check used to run, so the warning and the keying line are said in
        /// the order they always were (#1470, repair round 5).
        /// </summary>
        private void WarnOnReflectedPower(FlexBase rig, TransmitPowerReading reading, bool tuning)
        {
            TransmitSafety.ReflectedVerdict verdict = TransmitSafety.JudgeReflected(
                reading, _reflectedRun, _healthTxSeconds, tuning, _healthReflectedWarned);

            // The settling rule (#453): high, sustained, and still MOVING —
            // a tuner hunting, or something else moving the match. The alarm
            // is held off while the share changes, for up to the bound, and
            // then judged on level alone. Said once per streak, at Info, so a
            // bundle shows the alarm was held off on purpose rather than
            // asleep; the two look identical from the operator's chair.
            if (verdict == TransmitSafety.ReflectedVerdict.Deferred)
            {
                // Deferred, as the warning's line below: this runs on the UI
                // tick that judges the next sample's cut (#1470, repair round 3).
                if (_reflectedRun.NoteDeferred() == 1)
                    Tracing.TraceLineDeferred(
                        $"PTT: reflected power is high but still CHANGING ({reading}, {_reflectedRun}) "
                        + "— alarm deferred while it settles, for up to "
                        + $"{TransmitSafety.ReflectedSettleBoundSeconds:F0} s; a tuner hunting looks "
                        + "like this and a bad antenna holds still",
                        TraceLevel.Info);
                return;
            }
            if (verdict != TransmitSafety.ReflectedVerdict.Warn) return;

            _healthReflectedWarned = true;

            float back = reading.ReflectedShare;
            string antenna = rig.TXAntennaName ?? "";

            EarconPlayer.WarningAlarmTone();
            // URGENT, the flushing tier — not a plain Critical utterance.
            //
            // Verified on the bench 2026-08-22, and the transcript is the
            // evidence. Key-down queued three things at 82,040 ms: the TX tone,
            // "Transmitting, locked", and the test-tone notice. This warning
            // arrived at 84,035 ms and had to WAIT for all of it. Noel missed it
            // entirely on the first transmission and had to key a second time,
            // which is a warning that failed at the only job it has.
            //
            // Urgent is what GoIdle already uses for transmit timeout, hard kill
            // and ALC release, on the grounds that a safety outcome outranks
            // whatever is mid-sentence. Power arriving back at the finals is
            // that class of thing. It cuts the preamble off mid-word, on
            // purpose.
            // cutDisarmed: with the operator's cutoff OFF (#224), this warning
            // is the moment the cut would have acted, so the sentence says out
            // loud that no cut is coming — otherwise a safety they disarmed
            // weeks ago is still silently trusted at exactly the wrong moment.
            // ReflectedPowerWarning, and deliberately NOT ReflectedPowerCut:
            // a later warning must not be able to retire an unheard sentence
            // saying the transmission was ended. Successive warnings on the
            // same run do cover one another, which is what this subject is
            // for — only the newest reading is true.
            // "Power is coming back" is a claim about THIS transmission: once it
            // has ended, or a new one begun, an unheard copy is withdrawn
            // rather than replayed (blocker 6). "This transmission" is the RF,
            // not the state: a hold that becomes a lock is the same one, and an
            // external transmit under watch is one even though State is Idle
            // (Astra's Track IJK2 review, blocker 1 and its producer-contract
            // follow-up).
            ScreenReaderOutput.Speak(
                TransmitSafety.ReflectedWarningText(back, antenna, rig.DummyLoadMode,
                    cutDisarmed: !_config.CutTransmitOnReflectedAlarm),
                Radios.Speech.SpeechIntent.Urgent,
                VerbosityLevel.Critical,
                subject: Radios.Speech.SpeechSubject.ReflectedPowerWarning,
                stillValid: _transmitEpisode.StillThisTransmission());
            Tracing.TraceLineDeferred(
                $"PTT: Health warning — reflected power {back * 100f:F0}% "
                + $"({reading}, {_reflectedRun}, "
                + $"computed SWR {rig.ComputedSWR:F2}, meter said {rig.SWRValue:F3}, "
                + $"antenna {(antenna.Length == 0 ? "unknown" : antenna)})",
                TraceLevel.Info);
        }

        // -------------------------------------------------------------------
        // Cleanup
        // -------------------------------------------------------------------

        private void StopAllTimers()
        {
            _holdTimer?.Stop();
            _warningTimer?.Stop();
            _beepTimer?.Stop();
            _hardKillTimer?.Stop();
            _hardKillDueMs = long.MaxValue;
            _alcTimer?.Stop();
        }

        /// <summary>
        /// Call on radio disconnect or app shutdown.
        /// </summary>
        public void Dispose()
        {
            _disposed = true;
            StopWatchingSystemResume();
            EndReleaseWatch("the controller is going away");
            StopRefusalWatchTimer();
            if (State != PttState.Idle)
            {
                // Scoped to this client's own carrier (integration fix 2, Codex's
                // B2): the controller closing is never a reason to unkey another
                // client's transmission. An import, an exit or a power-off all
                // reach here.
                _unkeyOwnCarrierOnly = true;
                _releaseWhy = "the controller closing";
                try { SetTx(false); }
                finally { _unkeyOwnCarrierOnly = false; }
                State = PttState.Idle;
            }
            StopAllTimers();
            // The hold goes with its owner, and VOX comes back if this hold had
            // it off and the rig can still be written (#571) -- immediately,
            // because the command loop may already be stopping. If the rig is
            // already gone, VOX stays off: the accepted, safe-direction failure.
            ReleaseRigForTeardown("the PTT controller is going away");
        }
    }
}
