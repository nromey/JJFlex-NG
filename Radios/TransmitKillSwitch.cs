using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// The emergency stop for a transmit the operator is not holding a key for:
    /// the transmit checks. Drops the carrier from any thread, without a
    /// dispatcher, a message pump, or a window.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why this exists rather than reusing the PTT safety controller's
    /// timers.</b> Every guard that controller owns — the warning ladder, the
    /// fifteen-minute hard kill, the ALC auto-release, the reflected-power
    /// warning and cut — hangs off a <c>DispatcherTimer</c>, so all of them
    /// tick only while the WPF dispatcher is pumping. The transmit checks that
    /// key the radio run SYNCHRONOUSLY ON THE UI THREAD on purpose (see
    /// <c>FixerDialog.RunStage</c>), which means that for the whole time their
    /// carrier is up the dispatcher is blocked and not one of those timers can
    /// fire. The controller is not weakened here and nothing is moved out of
    /// it; what is added is a route that does not depend on the thread the
    /// check is busy blocking.
    /// </para>
    /// <para>
    /// <b>The same applies to every route an operator has today.</b> The page's
    /// Stop button and its Escape both arrive as WebView2 messages, and the
    /// dialog's own <c>OnPreviewKeyDown</c> is a WPF event: all three are
    /// dispatcher deliveries and all three are queued behind the blocked stage.
    /// So the watcher thread below asks Windows directly whether Escape is down
    /// — the same technique, and the same reasoning, as
    /// <see cref="PhysicalKeyState"/> uses for #216. It is the only question
    /// that can be asked and answered while the UI thread is inside a keyed
    /// measurement.
    /// </para>
    /// <para>
    /// <b>A silent stop is indistinguishable from a stop that failed</b>, and
    /// here the difference is measured in RF. So every kill says which of the
    /// three things happened: the carrier came down, nothing had been keyed
    /// yet, or the radio still reports transmitting. The last one is the
    /// sentence that matters, and it is never allowed to be the same sentence
    /// as the first.
    /// </para>
    /// <para>
    /// <b>Never throws, and an unkey is never conditional.</b>
    /// <see cref="RaiseCarrier"/> refuses when no kill route is armed —
    /// deliberately, so a keying site added later without arming does not
    /// transmit at all rather than transmitting unstoppably.
    /// <see cref="DropCarrier"/> refuses nothing.
    /// </para>
    /// </remarks>
    public static class TransmitKillSwitch
    {
        /// <summary>Where a kill request came from. Recorded so the trace can
        /// say which route actually worked — Escape reaching us through a
        /// blocked UI thread is exactly the claim that needs evidence.</summary>
        public enum Source
        {
            /// <summary>The watcher thread saw Escape held.</summary>
            EscapeKey,

            /// <summary>Our keyboard hook kept an Escape from Windows (#749).
            /// Stops only while an arm that was live at that press still is.</summary>
            EscapeKept,

            /// <summary>The host asked — the page's Stop, its Escape, or the
            /// window closing, all of which reach us only when the dispatcher
            /// is free.</summary>
            HostRequest,

            /// <summary>Power was coming back and the operator's reflected-power
            /// cutoff is on.</summary>
            ReflectedPower,
        }

        /// <summary>Which carrier a call is talking about. The kill drops both,
        /// always, because a check that keyed one and a fault that raised the
        /// other look identical from here.</summary>
        public enum Carrier
        {
            /// <summary>MOX — the transmit-audio stages.</summary>
            Mox,

            /// <summary>The radio's own tune carrier — the transmitter probe.</summary>
            Tune,
        }

        /// <summary>Virtual-key code for Escape.</summary>
        public const int VkEscape = 0x1B;

        /// <summary>
        /// How often the watcher asks Windows whether Escape is down. Fast
        /// enough that the delay between the press and the carrier dropping is
        /// below what anyone can hear, cheap enough to be irrelevant: this
        /// thread lives only for the few seconds a check is keyed.
        /// </summary>
        public const int KeyPollMs = 25;

        /// <summary>
        /// How often the watcher reads the transmit meters. Slower than the key
        /// poll on purpose — the meters refresh a few times a second, so asking
        /// forty times a second would return the same number thirty-six times.
        /// </summary>
        public const int MeterPollMs = 250;

        /// <summary>
        /// How long to wait for the radio to confirm the carrier is down before
        /// telling the operator it did not. Matches the probe's own key-up
        /// timeout: MOX and TXTune are queued writes, so "I set it" is not "it
        /// happened".
        /// </summary>
        public const int ConfirmDownMs = 1500;

        private static readonly object Gate = new object();

        private static int _arms;

        /// <summary>One <see cref="Arm(FlexBase, string, bool)"/> that Escape stops, for as long as it lasts.</summary>
        private sealed class EscapeArm
        {
            /// <summary>Our keyboard hook kept an Escape while this was armed.</summary>
            internal volatile bool Kept;
        }

        /// <summary>The live ones. Never changed in place: replaced under <see cref="Gate"/>, read by the hook without it.</summary>
        private static volatile EscapeArm[] _escapeArms = Array.Empty<EscapeArm>();

        private static FlexBase _rig;
        private static string _what = "";
        private static bool _carrierRaised;
        // The radio a check raised a TUNE carrier on, until it drops it or
        // disarms. Bookkeeping beside the write; nothing keys or unkeys on it.
        private static volatile FlexBase _tuneRaisedOn;
        private static bool _reflectedWarned;

        /// <summary>
        /// This armed transmission's reflected-power state: the forward peak
        /// that sets the floor, and the run of bad judgeable samples the
        /// warning needs behind it (#453). Reset wherever
        /// <see cref="_reflectedWarned"/> is, or a previous transmission's peak
        /// sets this one's floor. Guarded by <see cref="Gate"/>.
        /// </summary>
        private static readonly ReflectedPowerRun _run = new ReflectedPowerRun();

        private static Stopwatch _armedFor;

        private static volatile bool _killRequested;
        private static long _killCount;

        /// <summary>
        /// Which armed transmission this is: advanced under <see cref="Gate"/>
        /// when the first arm begins one and when the last arm ends it, so a
        /// reflected-power warning still being said off the watcher's thread
        /// can tell that the check it was judged on has ended or been replaced
        /// (#1470, repair round 5).
        /// </summary>
        private static long _armEpisode;

        /// <summary>
        /// Advanced under <see cref="Gate"/> in the same step that latches a
        /// kill, so the warning's capture and a kill's latch are ordered by
        /// one lock. <see cref="_killCount"/> is counted after that lock, and a
        /// warning that read it there could take a kill that had already
        /// latched for its own starting count (#1470, repair round 5).
        /// </summary>
        private static long _killEpoch;

        private static volatile bool _watching;
        private static int _watchGeneration;

        /// <summary>
        /// The alarm sound, wired by the UI assembly (the earcon player lives
        /// there). Optional: speech is the guaranteed channel and the earcon is
        /// the fast one, so a kill with no alarm wired is quieter but never
        /// silent.
        /// </summary>
        public static Action Alarm { get; set; }

        /// <summary>
        /// The operator's reflected-power cutoff setting, read live. Absent
        /// means OFF — an app that unilaterally unkeys a transmitter has taken
        /// the station away mid-transmission, and that must never happen
        /// because a hook was not wired.
        /// </summary>
        public static Func<bool> CutOnReflectedAlarm { get; set; }

        /// <summary>
        /// The hold after a reflected-power cut (#571), published by the PTT
        /// safety controller the way <see cref="CutOnReflectedAlarm"/> is.
        /// Asked at every <see cref="RaiseCarrier"/> with the door's name; it
        /// speaks the refusal itself and returns the sentence it spoke when
        /// keying is held, or null when it is not. Absent means NOT held: a
        /// transmit check must not be refused because a hook was never wired,
        /// which is the direction Noel's "I don't want to get into a situation
        /// where I can't transmit" points.
        /// </summary>
        public static Func<string, string> TransmitHeld { get; set; }

        /// <summary>
        /// The sentence the last refused <see cref="RaiseCarrier"/> ON THIS
        /// THREAD spoke because of the hold, for the check's own detail line,
        /// so the check does not report a missing kill route when the truth
        /// is a held transmitter. Null after a raise that was not refused that
        /// way. Thread-static so two checks raising at once cannot read each
        /// other's sentence: every caller reads it on the thread that called
        /// <see cref="RaiseCarrier"/>, which is what makes it per-attempt.
        /// </summary>
        public static string LastRaiseRefusal => _lastRaiseRefusal;
        [ThreadStatic] private static string _lastRaiseRefusal;

        /// <summary>
        /// A reflected-power cut ended a transmit check (#571, Astra B1). The
        /// PTT safety controller publishes this the way it publishes
        /// <see cref="TransmitHeld"/>, and starts the same hold it starts for
        /// its own cut, VOX pause included — Noel ruled the cut starts a hold,
        /// whoever owned the transmission. Invoked from <see cref="Request"/>
        /// for <see cref="Source.ReflectedPower"/>, after RF is off and before
        /// anything waits, on the requesting thread.
        /// </summary>
        public static Action<ReflectedCutNotice> ReflectedCutHappened { get; set; }

        /// <summary>
        /// The reflected-power cut's sentence has been handed to the speech
        /// layer (#571, Opus N4). <see cref="Request"/> raises this after its
        /// Urgent sentence for <see cref="Source.ReflectedPower"/>, whichever
        /// of the three outcomes it spoke, so the hold's VOX-paused note —
        /// which is Queue and would be flushed by that Urgent sentence — can
        /// be given after it rather than cut off by it.
        /// </summary>
        public static Action ReflectedCutSpoken { get; set; }

        /// <summary>
        /// What the watcher knew when it cut, handed to <see cref="Request"/>
        /// through this field so the notice carries the rung and the reading
        /// rather than a sentence. Null when Request is called for a
        /// reflected-power cut by anyone but the watcher; the notice then
        /// carries no reading and the hold's reason says so in words.
        /// </summary>
        private static ReflectedCutNotice? _pendingCut;

        /// <summary>
        /// True from the moment a kill is asked for until the last armed
        /// transmit has finished. Every sampling loop inside a keyed check
        /// polls this, which is how a kill ends a measurement that is midway
        /// through an eight-second listen instead of at the end of it.
        /// </summary>
        public static bool KillRequested => _killRequested;

        /// <summary>
        /// True while a check holds a tune carrier it raised here on this
        /// radio. Being armed is not this: an ordinary box send is armed too.
        /// </summary>
        public static bool HoldsTuneCarrier(FlexBase rig) => rig != null && ReferenceEquals(_tuneRaisedOn, rig);

        /// <summary>True while at least one transmit is armed for killing.</summary>
        public static bool Armed { get { lock (Gate) { return _arms > 0; } } }

        /// <summary>
        /// True while at least one armed transmit wants Escape, pressed
        /// anywhere, to stop it: the transmit checks, which block the UI
        /// thread. A box send (#835) arms without it, because its Escape is the
        /// main window's and Escape pressed in the operator's logger must not
        /// end their message.
        /// </summary>
        public static bool WatchesEscape { get { lock (Gate) { return _escapeArms.Length > 0; } } }

        /// <summary>
        /// How many kills have fired in this process. Reported in the check
        /// evidence and watched on the bench: like the controller's implausible
        /// release counter, a number that is expected to stay at zero is only
        /// worth anything if somebody can see it.
        /// </summary>
        public static long KillCount => Interlocked.Read(ref _killCount);

        /// <summary>
        /// How many times every transmit source has been disarmed by a kill
        /// (<see cref="DisarmSources"/>, which every kill route calls). A send
        /// that is still getting ready to key — the VOX send box waiting for the radio
        /// to confirm VOX off (#835) — reads this at the press and refuses to
        /// key if it has moved: a kill cancels every key after it, including
        /// one not yet made.
        /// </summary>
        public static long DisarmGeneration => Interlocked.Read(ref _disarmGeneration);
        private static long _disarmGeneration;

        /// <summary>What is currently armed, in words, or empty.</summary>
        public static string WhatIsArmed { get { lock (Gate) { return _what; } } }

        // ------------------------------------------------------------------
        // Arming
        // ------------------------------------------------------------------

        /// <summary>
        /// Arm the kill for a transmit that is about to happen, and keep it
        /// armed until the returned registration is disposed.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Arm BEFORE the carrier goes up, not after the radio confirms.</b>
        /// The gate's <c>NoteKeyed</c> fires only once the radio has reported
        /// transmitting, which can be a second and a half later and may never
        /// happen at all — and a radio that is transmitting while telling us it
        /// is not is precisely the transmit that most needs a way out. Arming
        /// early also covers the countdown, so Escape during the count stops the
        /// check before any RF rather than after.
        /// </para>
        /// <para>
        /// Counted, so overlapping callers cannot strip each other's arm, and
        /// disposing twice is harmless.
        /// </para>
        /// </remarks>
        /// <param name="rig">The radio that is about to key. Null arms nothing
        /// and returns a registration that does nothing — there is no carrier
        /// to drop and no meters to read.</param>
        /// <param name="what">What is transmitting, in the operator's words,
        /// for the trace.</param>
        public static IDisposable Arm(FlexBase rig, string what) => Arm(rig, what, escapeStops: true);

        /// <summary>
        /// <see cref="Arm(FlexBase, string)"/>, saying whether Escape pressed
        /// ANYWHERE stops this transmit. The transmit checks need that, because
        /// they block the UI thread. A send keyed from the UI thread with the
        /// dispatcher free (the VOX send box, #835) passes false: its Escape is the main
        /// window's, and the process-wide poll would let Escape in another
        /// program end it. Everything else is identical: the reflected-power
        /// watch and its cut, the hold after it, and the refusal to raise a
        /// carrier once a stop has been asked for.
        /// </summary>
        public static IDisposable Arm(FlexBase rig, string what, bool escapeStops)
        {
            if (rig == null) return new Registration(false, null);
            EscapeArm escape = escapeStops ? new EscapeArm() : null;

            lock (Gate)
            {
                if (_arms == 0)
                {
                    _rig = rig;
                    _what = string.IsNullOrWhiteSpace(what) ? "a transmit check" : what.Trim();
                    _carrierRaised = false;
                    _reflectedWarned = false;
                    _run.Reset();
                    _killRequested = false;
                    _armedFor = Stopwatch.StartNew();
                    _armEpisode++;
                }
                _arms++;
                if (escape != null) _escapeArms = _escapeArms.Append(escape).ToArray();
            }

            StartWatcher();
            Tracing.TraceLine("TransmitKillSwitch: armed for " + WhatIsArmed
                              + (escapeStops ? " — Escape stops it, from anywhere"
                                             : " — reflected-power cut armed; Escape is the window's"), TraceLevel.Info);
            return new Registration(true, escape);
        }

        private static void Release(EscapeArm escape)
        {
            bool last;
            lock (Gate)
            {
                _escapeArms = _escapeArms.Where(a => a != escape).ToArray();
                if (_arms > 0) _arms--;
                last = _arms == 0;
                if (last)
                {
                    _rig = null;
                    _what = "";
                    _carrierRaised = false;
                    _tuneRaisedOn = null;
                    _reflectedWarned = false;
                    _run.Reset();
                    _killRequested = false;
                    _armedFor = null;
                    _armEpisode++;
                }
            }
            if (last)
            {
                _watching = false;
                Tracing.TraceLine("TransmitKillSwitch: disarmed", TraceLevel.Info);
            }
        }

        private sealed class Registration : IDisposable
        {
            private bool _live;
            private readonly EscapeArm _escape;
            internal Registration(bool live, EscapeArm escape) { _live = live; _escape = escape; }

            public void Dispose()
            {
                if (!_live) return;
                _live = false;
                Release(_escape);
            }
        }

        // ------------------------------------------------------------------
        // Keying
        // ------------------------------------------------------------------

        /// <summary>
        /// Raise a carrier for a transmit check. THE ONLY WRITE IN THE TRANSMIT
        /// CHECKS THAT PUTS RF ON THE AIR.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>It refuses when nothing is armed, and that refusal is the point.</b>
        /// A gate nothing consults is not a gate — the failure this whole tool
        /// was built to expose, turned on the tool itself. Routing that covers
        /// most keying sites is routing that will be trusted and then surprise
        /// somebody, so a site added later without arming does not transmit at
        /// all rather than transmitting with no way to stop it. A refusal costs
        /// a measurement; the alternative costs a carrier nobody can drop.
        /// </para>
        /// <para>
        /// <c>TransmitKillSwitchRoutingTests</c> reads the source of
        /// <c>Radios/ChainChecks</c> and fails if any file there writes
        /// <c>Transmit</c> or <c>TxTune</c> directly, so bypassing this is a
        /// red test rather than a quiet one.
        /// </para>
        /// </remarks>
        /// <returns>True when the carrier was asked for. False means nothing
        /// was written to the radio.</returns>
        public static bool RaiseCarrier(FlexBase rig, Carrier carrier) => RaiseCarrier(rig, carrier, null);

        /// <summary>
        /// <see cref="RaiseCarrier(FlexBase, Carrier)"/> for a send that took an
        /// admission at its press (<see cref="FlexBase.TransmitAdmissionNow"/>):
        /// the key is pinned to that radio and command connection at its write
        /// (repair round 5, #596 B7), not to whatever is current when it is
        /// queued. Null is the ordinary key.
        /// </summary>
        public static bool RaiseCarrier(FlexBase rig, Carrier carrier, object admission)
            => RaiseCarrier(rig, carrier, admission, rulesYes: null);

        /// <summary>
        /// <see cref="RaiseCarrier(FlexBase, Carrier, object)"/> for the Fix tool's
        /// one key the operator said Yes to (#1307, ruled by Noel 2026-12-11,
        /// question J3; repair round 5 of junk box batch 31): the transmit rules are
        /// still asked here and at <c>EnqueueKeyOn</c>, silently, and refuse at
        /// neither. Everything else this raise refuses (the hold after a
        /// reflected-power cut, the callsign, no kill route, a stop already asked)
        /// it still refuses. <paramref name="rulesYes"/> null is the ordinary raise.
        /// A send's <paramref name="admission"/> and a rules Yes together never
        /// happen; if they did, the send's key would be asked the rules as usual.
        /// </summary>
        internal static bool RaiseCarrier(FlexBase rig, Carrier carrier, object admission,
                                          TransmitRulesAdmission rulesYes)
        {
            if (rig == null) return false;

            // The hold after a reflected-power cut (#571), consulted before the
            // gate and outside its lock, because the hook speaks. A check's
            // carrier into the same fault is RF like any other; the check's
            // detail line gets the same sentence the operator just heard.
            _lastRaiseRefusal = null;

            // An Audio Check holding the transmitter refuses a tune carrier
            // (#1444, repair round seven), first, so the Fix tool's tune check
            // says the true reason. A MOX carrier is refused the same way (repair
            // round nine, Codex's twelfth recheck, blocking 1): the check keys
            // through its own window's controller, never through this raise, so
            // every MOX raised here (the Fix tool's, a box send's) is not the
            // check's own key. EnqueueKeyOn asks again.
            if (rig.RefusedForCheckHoldingTransmitter("the " + carrier + " carrier", key: carrier == Carrier.Mox))
            {
                _lastRaiseRefusal = FlexBase.CheckHoldsTransmitterRefusal;
                return false;
            }

            string held = HeldAfterCut();
            if (held != null)
            {
                _lastRaiseRefusal = held;
                Tracing.TraceLine("TransmitKillSwitch: refused to raise the " + carrier
                    + " carrier — keying is held after a reflected-power cut. Nothing was transmitted.",
                    TraceLevel.Warning);
                return false;
            }

            // No callsign, no transmit (#335), beside the hold and for the same
            // reason: the radio's own chokepoint would refuse the write below
            // anyway, but behind a call that returned true, so a check waiting
            // for the radio to key would report a radio that "never reported
            // transmitting". Refused here, false is returned and the check's
            // detail line carries the sentence the operator heard.
            string noCallsign = RefusedForNoCallsign(rig, "the " + carrier + " carrier");
            if (noCallsign != null)
            {
                _lastRaiseRefusal = noCallsign;
                return false;
            }

            // A tune carrier is asked one rule, here for the same reason (ruled by Noel
            // 2026-12-17, night question J1): on 60 m, refused when its carrier would
            // fall outside every channel and the segment. Nothing else asks it.
            if (carrier == Carrier.Tune)
            {
                string tuneRule = rig.TuneRulesRefusal("the " + carrier + " carrier");
                if (tuneRule != null)
                {
                    _lastRaiseRefusal = tuneRule;
                    return false;
                }
            }

            // The transmit rules (#1307), for MOX only: a tune carrier is asked only
            // the 60 m rule above (J1), never these. Here, before the lock block records the
            // carrier as raised, for the reason the callsign is asked here: a
            // refusal inside EnqueueKeyOn would come behind a call that returned
            // true. The Fix tool's admitted key (J3, repair 5) is asked silently
            // and refused nothing here: the operator has just heard the reason
            // and answered Yes.
            if (carrier == Carrier.Mox && rulesYes != null)
                rulesYes.NoteAtTheRaise(rig.TransmitRulesVerdict(sixtyMeterRule: true),
                                        ChainChecks.FixerTransmitBoundary.ReadTransmitPowerWatts(rig, tuneCarrier: false),
                                        ChainChecks.FixerTransmitBoundary.ReadPowerScale(rig));
            else if (carrier == Carrier.Mox)
            {
                string rules = RefusedByTransmitRules(rig, "the " + carrier + " carrier");
                if (rules != null)
                {
                    _lastRaiseRefusal = rules;
                    return false;
                }
            }

            lock (Gate)
            {
                if (_arms == 0 || !ReferenceEquals(_rig, rig))
                {
                    Tracing.TraceLine(
                        "TransmitKillSwitch: REFUSED to raise the " + carrier
                        + " carrier — no kill route is armed for this radio, so the "
                        + "operator would have had no way to stop it. Nothing was "
                        + "transmitted. Wrap the keyed block in TransmitKillSwitch.Arm.",
                        TraceLevel.Error);
                    return false;
                }

                if (_killRequested)
                {
                    Tracing.TraceLine("TransmitKillSwitch: refused to raise the " + carrier
                        + " carrier — a stop has already been asked for", TraceLevel.Warning);
                    return false;
                }

                // Recorded BEFORE the write, and the direction is deliberate.
                // If the write throws, this over-claims — a later kill says
                // "transmit stopped" when nothing ever went out, which costs a
                // slightly wrong sentence. Recording it after the write would
                // under-claim, and "nothing was transmitted" spoken over a live
                // carrier is the sentence this whole file exists to prevent.
                _carrierRaised = true;
                if (carrier == Carrier.Tune) _tuneRaisedOn = rig;
            }

            try
            {
                if (carrier == Carrier.Mox && admission != null) rig.TransmitAdmitted(admission, true, "a send's key");
                else if (carrier == Carrier.Mox && rulesYes != null)
                {
                    // The leg to EnqueueKeyOn: a thread-static marker around this
                    // ONE assignment, as the antenna tuner's key is marked, so no
                    // other key can carry it. The key is still Transmit = true.
                    FlexBase.KeyAdmittedPastTransmitRules = rulesYes;
                    try { rig.Transmit = true; }
                    finally { FlexBase.KeyAdmittedPastTransmitRules = null; }
                }
                else if (carrier == Carrier.Mox) rig.Transmit = true;
                else rig.TxTune = true;
                return true;
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("TransmitKillSwitch: could not raise the " + carrier
                                  + " carrier — " + ex.Message, TraceLevel.Error);
                return false;
            }
        }

        /// <summary>
        /// No callsign, no transmit (#335), for a keying that does not start at
        /// one of the operator's doors: the Fix tool's transmit stages ask this
        /// before their gate is asked and before their countdown, and
        /// <see cref="RaiseCarrier(FlexBase, Carrier, object)"/> asks it again at
        /// the key. Null when the operator has a callsign (or the radio was
        /// handed no way to ask); otherwise the refusal is traced and spoken, by
        /// the radio's own admission boundary, and its sentence returned for the
        /// caller's detail line, so the page says what the operator heard.
        /// </summary>
        /// <param name="rig">The radio. None reads as not refused: the caller's
        /// own no-radio refusal answers that.</param>
        /// <param name="what">What would have keyed, for the trace.</param>
        public static string RefusedForNoCallsign(FlexBase rig, string what)
        {
            if (rig == null || !rig.RefusedForNoCallsign(what)) return null;
            return FlexBase.NoCallsignRefusal;
        }

        /// <summary>
        /// The transmit rules (#1307: the TX band lockout and the 60 m rules) for a
        /// keying that does not start at one of the operator's doors: the Fix
        /// tool's injected and spoken transmit checks ask this before their gate
        /// and countdown, and <see cref="RaiseCarrier(FlexBase, Carrier, object)"/>
        /// asks it again for MOX. Never for tune: the Fix tool's tune check does
        /// not ask it. Null when allowed (or the radio was handed no way to ask);
        /// otherwise the refusal is traced and spoken by the radio's admission
        /// boundary, and its sentence returned for the caller's detail line.
        /// </summary>
        /// <param name="rig">The radio. None reads as not refused.</param>
        /// <param name="what">What would have keyed, for the trace.</param>
        public static string RefusedByTransmitRules(FlexBase rig, string what)
        {
            if (rig == null) return null;
            return rig.TransmitRulesRefusal(what);
        }

        /// <summary>
        /// Disarm every transmit SOURCE this computer generates — the voice
        /// file and the test tone — beside the carrier drops and for the same
        /// reason they are separate from each other: a safety stop that leaves
        /// armed the one thing which can key the radio again is not a stop
        /// (#699).
        /// </summary>
        /// <remarks>
        /// <para>
        /// Found by the Sprint 48 integration pass and visible from no single
        /// track: Track A made an engaged source replace the microphone and
        /// wait for the key; Track B's watchdog drops the carrier from the
        /// pool thread and tells the operator they are off the air; the VOX
        /// half of the voice send then lets a deliberate send reach the radio
        /// while receiving. Drop the carrier and leave the file engaged, and
        /// the operator's microphone stays parked until the UI thread ticks
        /// the send — or, from any key-down that bypasses our UI thread, the
        /// whole recording goes out from the top instead of their voice. With
        /// a VOX send flowing, the radio simply keys again.
        /// </para>
        /// <para>
        /// Independent of the carriers and of each other, non-blocking (each
        /// stop flips a state word the audio thread reads), idempotent (a
        /// player already releasing returns early), and never throws.
        /// <see cref="FlexBase.TxFileStop"/> also clears the deliberate-send
        /// flag that lets a VOX send flow while receiving, so after this call
        /// nothing this computer generates can reach the radio until somebody
        /// starts it again on purpose.
        /// </para>
        /// </remarks>
        public static void DisarmSources(FlexBase rig)
        {
            // First, and even with no rig: a send still getting ready to key
            // (the VOX send box, #835) must find the kill when it next looks.
            Interlocked.Increment(ref _disarmGeneration);
            if (rig == null) return;
            try { rig.CancelSlicePlayback(); }
            catch (Exception ex)
            {
                Tracing.TraceLineDeferred("TransmitKillSwitch: COULD NOT STOP slice playback — " + ex.Message, TraceLevel.Error);
            }
            try { rig.TxFileStop(); }
            catch (Exception ex)
            {
                Tracing.TraceLineDeferred("TransmitKillSwitch: COULD NOT DISARM the voice file — " + ex.Message, TraceLevel.Error);
            }
            try { rig.TxToneStop(); }
            catch (Exception ex)
            {
                Tracing.TraceLineDeferred("TransmitKillSwitch: COULD NOT DISARM the test tone — " + ex.Message, TraceLevel.Error);
            }
        }

        /// <summary>
        /// Drop a carrier. Refuses nothing, needs no arm, and never throws — an
        /// unkey is the one step that must never be conditional on anything.
        /// </summary>
        /// <remarks>
        /// DELIBERATELY UNCONDITIONAL, and so for the safety stops ONLY (#1442,
        /// repair round 8). It never asks whose carrier is up: the emergency
        /// kill (<see cref="Request"/>), the push to talk controller's hard
        /// kills (its kill, its carrier drop from the keyboard hook, its time
        /// limits) and the reflected-power cuts must work over anything, a
        /// radio report we cannot trust included. Every other release is our
        /// own and goes through the <see cref="FlexBase.Transmit"/> and
        /// <see cref="FlexBase.TxTune"/> setters, which refuse it, then owe
        /// it, while another station's carrier is up. The callers are a named
        /// list in <c>Radios.Tests/OwnReleaseInventoryTests</c>, which fails
        /// on any other.
        /// </remarks>
        public static void DropCarrier(FlexBase rig, Carrier carrier)
        {
            if (rig == null) return;
            if (carrier == Carrier.Tune && ReferenceEquals(_tuneRaisedOn, rig)) _tuneRaisedOn = null;
            try
            {
                rig.DropCarrierUnconditionally(tune: carrier == Carrier.Tune);
            }
            catch (Exception ex)
            {
                // Deferred, stamped when queued: the caller goes straight on
                // to the other carrier, and a stalled trace listener must not
                // hold that drop back.
                Tracing.TraceLineDeferred("TransmitKillSwitch: COULD NOT UNKEY the " + carrier
                                  + " carrier — " + ex.Message, TraceLevel.Error);
            }
        }

        /// <summary>
        /// Release a carrier this computer raised, at the ordinary end of its
        /// use (a Fix tool step finishing, a probe's tune ending, the Fix tool's
        /// own stop): our own release, which never goes out over another
        /// station's carrier and is owed until that carrier is reported gone
        /// (#1442, repair round 8; the setters ask). Needs no arm and never
        /// throws. A stop for safety is <see cref="DropCarrier"/>.
        /// </summary>
        public static void ReleaseCarrier(FlexBase rig, Carrier carrier)
        {
            if (rig == null) return;
            if (carrier == Carrier.Tune && ReferenceEquals(_tuneRaisedOn, rig)) _tuneRaisedOn = null;
            try
            {
                if (carrier == Carrier.Mox) rig.Transmit = false;
                else rig.TxTune = false;
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("TransmitKillSwitch: COULD NOT RELEASE the " + carrier
                                  + " carrier — " + ex.Message, TraceLevel.Error);
            }
        }

        // ------------------------------------------------------------------
        // The kill
        // ------------------------------------------------------------------

        /// <summary>
        /// Stop the armed transmit NOW. Callable from any thread, and it does
        /// its work on the calling one — nothing is posted anywhere, because the
        /// thread that could run a post is the thread that is busy.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Order is deliberate. RF comes off FIRST, both carriers, each
        /// attempted independently so a throw on one cannot skip the other.
        /// Then the alarm, which is immediate feedback that the stop was heard
        /// at all. Only then does anything wait, and what it waits for is the
        /// radio confirming — so the sentence the operator hears reports what
        /// the radio actually did, not what we asked it to do.
        /// </para>
        /// <para>
        /// A no-op when nothing is armed. Silence is correct there: saying
        /// "transmit stopped" when nothing was transmitting teaches an operator
        /// that the sentence means nothing.
        /// </para>
        /// </remarks>
        /// <param name="source">Which route asked.</param>
        /// <param name="spokenOverride">A sentence that replaces the plain
        /// "transmit stopped" — used by the reflected-power cut, which has its
        /// own wording explaining why. Ignored when the carrier does NOT come
        /// down: that case has exactly one sentence and it is not optional.</param>
        public static void Request(Source source, string spokenOverride = null)
        {
            FlexBase rig;
            bool raised;
            string what;

            lock (Gate)
            {
                if (_arms == 0) return;
                if (_killRequested) return;   // a held Escape is one kill, not forty
                // Asked in the same step that latches the kill, so it cannot
                // be true of one check and stop the next.
                if (source == Source.EscapeKept && !_escapeArms.Any(a => a.Kept)) return;
                _killRequested = true;
                _killEpoch++;   // under the latch's own lock: a warning's capture is ordered with it
                rig = _rig;
                raised = _carrierRaised;
                what = _what;
            }

            Interlocked.Increment(ref _killCount);
            // Deferred, stamped when queued: the latch above is already
            // set, so a second Request returns at it, and a stalled trace
            // listener or disk here would hold both carrier-offs below.
            Tracing.TraceLineDeferred("TransmitKillSwitch: KILL requested from " + source
                              + " during " + what + " (carrier had been raised: "
                              + raised + ")", TraceLevel.Warning);

            // 1. RF off. Both carriers, independently.
            DropCarrier(rig, Carrier.Mox);
            DropCarrier(rig, Carrier.Tune);

            // The watcher's cut: what its sentence says, worked out now that
            // both offs are asked. Only the VOX reading comes before the
            // disarm below, because the disarm can give back a VOX pause and
            // the sentence must say what it said when it was built before the
            // offs; the antenna, the notice and the words come after it, so a
            // stalled lookup cannot hold a source that might key again (#699;
            // #1470, repair round 3).
            Func<bool> readVox = _voxBeforeTheDisarm;
            Func<bool?, string> build = _sentenceAfterTheDisarm;
            _voxBeforeTheDisarm = null;
            _sentenceAfterTheDisarm = null;
            bool? voxOn = null;
            if (build != null && readVox != null && spokenOverride == null)
            {
                try { voxOn = readVox(); }
                catch (Exception ex)
                {
                    Tracing.TraceLineDeferred("TransmitKillSwitch: the cut's sentence could not be built — "
                                              + ex.Message, TraceLevel.Error);
                }
            }

            // 1b. And nothing left armed to key it again (#699). The transmit
            //     check's own boundary stops its source in a finally, on its
            //     own thread; this does not wait for that thread to be alive.
            DisarmSources(rig);

            if (build != null && spokenOverride == null)
            {
                try { spokenOverride = build(voxOn); }
                catch (Exception ex)
                {
                    Tracing.TraceLineDeferred("TransmitKillSwitch: the cut's sentence could not be built — "
                                              + ex.Message, TraceLevel.Error);
                }
            }

            // 1c. A reflected-power cut starts the hold (#571), here, before
            //     the alarm and before the 1,500 ms confirm wait below: the
            //     next press must find keying held, not find a gap while this
            //     thread sleeps. The notice carries what the watcher knew; a
            //     Request made for this source by anyone else carries no
            //     reading, and the hold says so in words.
            if (source == Source.ReflectedPower)
            {
                ReflectedCutNotice notice;
                lock (Gate)
                {
                    notice = _pendingCut ?? ReflectedCutNotice.WithoutReading(AntennaOrEmpty(rig));
                    _pendingCut = null;
                }
                NotifyReflectedCut(notice);
            }

            // 2. The alarm, before anything that waits. A blind operator has no
            //    TX light; this is the first thing that tells them the press
            //    landed.
            try { Alarm?.Invoke(); }
            catch (Exception ex)
            {
                Tracing.TraceLine("TransmitKillSwitch: the alarm earcon failed — "
                                  + ex.Message, TraceLevel.Warning);
            }

            // 3. What actually happened, and it is never assumed.
            if (!raised)
            {
                Say(Lexicon.Get("audio.ptt.kill_before_key"));
                Tracing.TraceLine("TransmitKillSwitch: stopped before anything keyed",
                                  TraceLevel.Info);
                if (source == Source.ReflectedPower) NotifyReflectedCutSpoken();
                return;
            }

            if (ConfirmDown(rig))
            {
                // The reflected-power cut declares its subject so an unheard
                // cut sentence is retired by the next cut and never by its own
                // word count (#503); the other sources keep the default.
                Say(string.IsNullOrWhiteSpace(spokenOverride)
                        ? Lexicon.Get("audio.ptt.kill_stopped")
                        : spokenOverride,
                    source == Source.ReflectedPower
                        ? Speech.SpeechSubject.ReflectedPowerCut
                        : null);
                Tracing.TraceLine("TransmitKillSwitch: carrier confirmed down",
                                  TraceLevel.Info);
                if (source == Source.ReflectedPower) NotifyReflectedCutSpoken();
                return;
            }

            // The one outcome that must never sound like success.
            Say(Lexicon.Get("audio.ptt.kill_not_stopped"));
            Tracing.TraceLine("TransmitKillSwitch: RADIO STILL REPORTS TRANSMITTING after "
                              + ConfirmDownMs + " ms — the stop did not take", TraceLevel.Error);
            if (source == Source.ReflectedPower) NotifyReflectedCutSpoken();
        }

        /// <summary>
        /// The watcher's cut, handed to a <see cref="Request(Source, string)"/>
        /// on this thread: the VOX reading it takes once both carrier-offs are
        /// asked and before the sources are disarmed, and the notice and
        /// sentence it builds after the disarm from that reading (null when
        /// the reading failed, which gives the plain sentence). Null when the
        /// request is anyone else's. Thread-static, so they are the calling
        /// thread's own request's and no other's; Request clears them.
        /// </summary>
        [ThreadStatic] private static Func<bool> _voxBeforeTheDisarm;
        [ThreadStatic] private static Func<bool?, string> _sentenceAfterTheDisarm;

        /// <summary>
        /// <see cref="Request(Source, string)"/> for the reflected-power
        /// watch's cut, with nothing of its sentence worked out before both
        /// carrier-offs are asked: its VOX reading takes the slice list's lock
        /// and can write a trace line, and its antenna reading takes FlexLib's
        /// own slice lock. Nothing may wait before the offs (#1470).
        /// </summary>
        private static void Request(Source source, Func<bool> voxBeforeTheDisarm, Func<bool?, string> sentenceAfterTheDisarm)
        {
            _voxBeforeTheDisarm = voxBeforeTheDisarm;
            _sentenceAfterTheDisarm = sentenceAfterTheDisarm;
            try { Request(source); }
            finally
            {
                _voxBeforeTheDisarm = null;
                _sentenceAfterTheDisarm = null;
            }
        }

        /// <summary>After the cut's own sentence: the hold may give its queued note now (N4).</summary>
        private static void NotifyReflectedCutSpoken()
        {
            try { ReflectedCutSpoken?.Invoke(); }
            catch (Exception ex)
            {
                Tracing.TraceLine("TransmitKillSwitch: the reflected-cut-spoken hook threw — " + ex.Message, TraceLevel.Error);
            }
        }

        private static bool ConfirmDown(FlexBase rig)
        {
            if (rig == null) return true;
            var w = Stopwatch.StartNew();
            while (w.ElapsedMilliseconds < ConfirmDownMs)
            {
                try { if (!rig.Transmit && !rig.TxTune) return true; }
                catch { return false; }   // unreadable is not proof it stopped
                Thread.Sleep(25);
            }
            return false;
        }

        private static void Say(string message, string subject = null)
        {
            if (string.IsNullOrEmpty(message)) return;
            lock (SpeechOrder)
            {
                try
                {
                    // Urgent — the flushing tier. The same one GoIdle uses for the
                    // transmit timeout, the hard kill and the ALC release, on the
                    // grounds that a safety outcome outranks whatever is mid-
                    // sentence. A kill that queues behind a meter readout is a kill
                    // the operator does not hear.
                    ScreenReaderOutput.Speak(message, Speech.SpeechIntent.Urgent,
                                             VerbosityLevel.Critical, subject: subject);
                }
                catch (Exception ex)
                {
                    Tracing.TraceLine("TransmitKillSwitch: could not speak — " + ex.Message,
                                      TraceLevel.Warning);
                }
            }
        }

        // ------------------------------------------------------------------
        // The watcher
        // ------------------------------------------------------------------

        private static void StartWatcher()
        {
            int mine;
            lock (Gate)
            {
                if (_watching) return;
                _watching = true;
                // Generation, not just a flag. A run that disarms and re-arms
                // within a few milliseconds — which is exactly what two
                // transmitting stages back to back look like — would otherwise
                // leave the previous thread alive long enough for its own exit
                // to clear the new one's flag, and the second stage would key
                // with a watcher that had just switched itself off.
                mine = ++_watchGeneration;
            }

            var t = new Thread(() => Watch(mine))
            {
                IsBackground = true,
                Name = "TransmitKillSwitch",
                Priority = ThreadPriority.AboveNormal,
            };
            t.Start();
        }

        /// <summary>
        /// Our keyboard hook has kept an Escape from every program (#749), so
        /// Windows will never call it down and the watcher has to be told. It
        /// counts for the transmits armed at this moment and for no later one.
        /// From inside the hook: takes no lock, and leaves the stopping to the
        /// watcher.
        /// </summary>
        public static void EscapeKeptFromWindows()
        {
            foreach (EscapeArm arm in _escapeArms) arm.Kept = true;
        }

        /// <summary>
        /// Asks Windows whether Escape is down, and reads the transmit meters,
        /// on a thread of its own.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Why a thread and not a hook or a hotkey.</b> A low-level keyboard
        /// hook is delivered to the thread that installed it and needs that
        /// thread to be pumping messages; <c>RegisterHotKey</c> posts WM_HOTKEY
        /// into a message queue. Both are the same dead end as the page's Stop
        /// button — they arrive on the thread the check is blocking. Polling the
        /// asynchronous key state is the one question that can be answered while
        /// the UI thread is inside a keyed measurement.
        /// </para>
        /// <para>
        /// <b>It is process-wide, and that is accepted.</b> Escape pressed in
        /// another application during the few seconds a check is keyed will stop
        /// the check. The cost is a re-run; the alternative is a carrier the
        /// operator cannot drop. The source is traced so a bench sitting can say
        /// how often it actually happens.
        /// </para>
        /// </remarks>
        private static void Watch(int generation)
        {
            int sinceMeters = 0;
            try
            {
                while (true)
                {
                    lock (Gate)
                    {
                        if (!_watching || _watchGeneration != generation) break;
                    }

                    if (WatchesEscape && PhysicalKeyState.IsDown(VkEscape))
                        Request(Source.EscapeKey);
                    Request(Source.EscapeKept);   // it asks whether there was one

                    sinceMeters += KeyPollMs;
                    if (sinceMeters >= MeterPollMs)
                    {
                        sinceMeters = 0;
                        WatchReflectedPower();
                    }

                    Thread.Sleep(KeyPollMs);
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("TransmitKillSwitch: the watcher stopped — " + ex.Message,
                                  TraceLevel.Error);
            }
            finally
            {
                lock (Gate) { if (_watchGeneration == generation) _watching = false; }
            }
        }

        /// <summary>
        /// The live reflected-power watch, over a carrier the checks raised.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>The rule is not re-implemented here.</b> Both decisions come from
        /// <see cref="TransmitSafety"/>, the same functions the live PTT warning
        /// calls, so there is one home for the threshold and one place a test
        /// can put numbers in and read a verdict out. What is different is only
        /// the SCHEDULER: the controller's runs on a <c>DispatcherTimer</c>,
        /// which cannot tick while a check blocks the UI thread, and this one
        /// runs on a thread that can.
        /// </para>
        /// <para>
        /// <b>Note what the cut can and cannot reach at check powers, and that
        /// it is not this file's decision.</b> The cut's share rung has a
        /// forward-power floor of ten watts, strictly above
        /// (<see cref="TransmitSafety"/>), while <c>FixerTransmitGate</c> holds
        /// a low-power ceiling of ten watts or below for the loads it caps.
        /// Wherever the gate caps, the two meet exactly and that rung is
        /// unreachable by construction. The watts rung (#571 tier 1) needs
        /// ten watts COMING BACK, which cannot happen under a ten-watt forward
        /// cap by physics, so it meets the same ceiling at the same place —
        /// leaving the WARNING as the guard that acts, which is right, since
        /// ten watts into a bad match damages nothing. Either rung can only
        /// ever fire where the gate does NOT cap.
        /// </para>
        /// <para>
        /// <b>WHICH loads those are is the gate's ruling and it moves.</b> It
        /// has covered a declared antenna and a declared amplifier, and the
        /// load-declaration work extends the cap to a declaration made over a
        /// remote session — including a remote "dummy load", which previously
        /// permitted full power into whatever is really on a distant station's
        /// socket. Do not restate that list here; read the gate. What is stated
        /// here is only the relationship, because the relationship is what
        /// makes the two numbers meet, and a reader who knows it will notice
        /// when a future ceiling stops meeting the floor.
        /// </para>
        /// <para>
        /// <b>The precondition and this are two halves, not two copies.</b> The
        /// gate decides whether a transmit may START, once, before any RF. This
        /// covers the window afterwards — and that window has its own faults:
        /// a load can be disconnected under a check that is already keyed, and
        /// no precondition evaluated beforehand can see it.
        /// </para>
        /// </remarks>
        private static void WatchReflectedPower()
        {
            FlexBase rig;
            bool warned;
            double seconds;

            lock (Gate)
            {
                if (_arms == 0 || !_carrierRaised || _killRequested) return;
                rig = _rig;
                warned = _reflectedWarned;
                seconds = _armedFor?.Elapsed.TotalSeconds ?? 0;
            }
            if (rig == null) return;

            TransmitPowerReading reading;
            bool tuning;
            bool dummy;
            try
            {
                // ONE reading, not two property gets (#453). See
                // TransmitPowerReading for why two gets of two independently
                // updated fields is not a sample of one instant, and why on
                // speech it is not a rare edge case.
                reading = rig.ReadTransmitPower();
                // The radio's ATU cycle only — deliberately NOT the tune
                // carrier, unlike the PTT controller. A transmit check's own
                // probe IS a tune carrier (RaiseCarrier(Carrier.Tune) above),
                // raised precisely to measure what the antenna does with
                // power; standing down on it would switch this watch off for
                // every tune probe, and a load disconnected under a keyed
                // check is exactly what it exists to catch. The settling rule
                // in JudgeReflected covers a remote tuner hunting under a
                // probe without any flag at all.
                tuning = rig.ATUTuneInProgress;
                // The antenna is NOT read here (#1470, repair round 3). It
                // goes through FlexLib's slice lock and can write a trace
                // line, it is an input to the words and not to the verdict,
                // and this is the thread that polls Escape: the cut reads it
                // after both offs, the warning on the thread that says it.
                dummy = rig.DummyLoadMode;
            }
            catch { return; }   // a meter that cannot be read judges nothing

            bool firstDecline;
            bool recovered;
            lock (Gate)
            {
                int before = _run.IncoherentSamples;
                _run.Observe(reading, seconds);
                firstDecline = _run.IncoherentSamples == 1 && before == 0;
                recovered = _run.JustRecovered;
            }
            // Every line this watch writes is deferred, stamped when queued: it
            // runs on the thread that polls Escape, and its cut asks for both
            // carrier-offs, so a stalled trace listener or disk must stop
            // neither the cut nor the next Escape poll.
            //
            // Say so ONCE per armed transmission when the two meters do not
            // arrive together. A guard that silently declines to judge is
            // indistinguishable from one that is watching and seeing nothing
            // wrong, and if some radio ever delivers these meters in separate
            // bursts this is the only thing that would say the alarm had
            // stopped working.
            if (firstDecline)
                Tracing.TraceLineDeferred(
                    "TransmitKillSwitch: declining to judge reflected power — "
                    + reading.WhyNotCoherent, TraceLevel.Info);

            // A sustained bad run that ended in a good sample: the match went
            // from bad to fine under the carrier, which is what a remote tuner
            // finding its match looks like from here. Nothing is said to the
            // operator; the trace is the corroboration a tester's "my tuner
            // said 1.7" never had (#453).
            if (recovered)
                Tracing.TraceLineDeferred(
                    "TransmitKillSwitch: reflected power settled during " + WhatIsArmed
                    + " — " + _run.LastRecovery + " — nothing said; that is what a tuner "
                    + "finding its match looks like", TraceLevel.Info);

            // Both rungs of the cut (#224, #571 tier 1): the share rung, which
            // needs the warning to have fired, and the watts rung, which needs
            // ten watts back on two coherent samples in a row and nothing
            // else. One decision, so neither caller can consult one rung and
            // forget the other.
            TransmitSafety.ReflectedCut cut;
            bool cutoff;
            lock (Gate)
            {
                cutoff = CutEnabled();
                cut = TransmitSafety.JudgeReflectedCut(cutoff, warned, reading, _run, tuning);
            }
            if (cut != TransmitSafety.ReflectedCut.None)
            {
                float back = reading.ReflectedShare;
                Tracing.TraceLineDeferred(
                    "TransmitKillSwitch: reflected-power CUT on the "
                    + cut.ToString().ToLowerInvariant() + " rung during " + WhatIsArmed + " — "
                    + reading.ReflectedWatts.ToString("F1") + " W back"
                    + (float.IsNaN(back) ? "" : " (" + (back * 100f).ToString("F0") + "%)")
                    + " at " + reading.ForwardWatts.ToString("F1")
                    + " W forward", TraceLevel.Warning);
                // In the rung's own unit, never the other's (#237).
                // Its sentence reads the VOX setting, which takes the slice
                // list's lock and can write a trace line, and the antenna,
                // which takes FlexLib's: Request reads the VOX once both offs
                // are asked, then, after the sources are disarmed, the antenna.
                // What the hold will say (#571), the rung, the reading and the
                // antenna, goes to Request through the pending notice, set
                // there before the hold reads it.
                Request(Source.ReflectedPower,
                        () => rig.CurrentVoxSettingIfOn() == FlexBase.VoxSetting.SimpleVox,
                        voxOn =>
                        {
                            string antenna = AntennaOrEmpty(rig);
                            lock (Gate) { _pendingCut = new ReflectedCutNotice(cut, reading, antenna); }
                            return voxOn is bool on ? TransmitSafety.ReflectedCutTextFor(cut, reading, antenna, on) : null;
                        });
                return;
            }

            TransmitSafety.ReflectedVerdict verdict;
            int deferrals = 0;
            WarningCapture capture = default;
            lock (Gate)
            {
                verdict = TransmitSafety.JudgeReflected(reading, _run, seconds, tuning, warned);
                if (verdict == TransmitSafety.ReflectedVerdict.Deferred)
                    deferrals = _run.NoteDeferred();
                else if (verdict == TransmitSafety.ReflectedVerdict.Warn)
                {
                    // Latched here, on the watcher, whatever becomes of the
                    // words: the share rung needs it. What the warning is
                    // about is captured in the same step, under the lock a
                    // kill latches under (#1470, repair round 5): this armed
                    // transmission, its radio, the kills so far, and the
                    // cutoff the verdict was judged with. A kill already
                    // latched, or an arm already gone, makes it a warning
                    // never to be said.
                    _reflectedWarned = true;
                    capture = new WarningCapture(_armEpisode, rig, _killEpoch, cutoff,
                        bornValid: _arms > 0 && !_killRequested && ReferenceEquals(_rig, rig));
                }
            }

            // The settling rule (#453): high, sustained, and still MOVING.
            // Said once per streak, at Info, so a bundle shows the alarm was
            // held off on purpose rather than asleep — the two look identical
            // from the operator's chair.
            if (verdict == TransmitSafety.ReflectedVerdict.Deferred)
            {
                if (deferrals == 1)
                    Tracing.TraceLineDeferred(
                        "TransmitKillSwitch: reflected power is high but still CHANGING during "
                        + WhatIsArmed + " (" + reading + ", " + _run + ") — alarm deferred while "
                        + "it settles, for up to " + TransmitSafety.ReflectedSettleBoundSeconds.ToString("F0")
                        + " s; a tuner hunting looks like this and a bad antenna holds still",
                        TraceLevel.Info);
                return;
            }
            if (verdict != TransmitSafety.ReflectedVerdict.Warn) return;

            // The warning is said on a thread of its own (#1470, repair round
            // 3): its alarm, its antenna reading, its words and its speech can
            // each wait, and this thread polls Escape and takes the next
            // sample the cut is judged on. The warning is already latched
            // above, so the share rung's need for a prior warning is met
            // whether or not it has finished being said.
            float share = reading.ReflectedShare;
            string what = WhatIsArmed;
            string run;
            lock (Gate) { run = _run.ToString(); }
            try { WarningLatchedForTests?.Invoke(); } catch { }
            _ = Task.Run(() => SayReflectedWarning(rig, reading, share, dummy, what, run, capture));
        }

        /// <summary>
        /// Tests only: called on the watcher's thread after a warning is
        /// latched and captured and before it is handed to its own thread,
        /// where the kill count used to be read (#1470, repair round 5). Null
        /// in production.
        /// </summary>
        internal static Action WarningLatchedForTests;

        /// <summary>
        /// What a reflected-power warning was judged about, captured under
        /// <see cref="Gate"/> in the step that latched it (#1470, repair round 5).
        /// </summary>
        private readonly struct WarningCapture
        {
            public readonly long ArmEpisode;
            public readonly FlexBase Rig;
            public readonly long KillEpoch;
            public readonly bool Cutoff;
            public readonly bool BornValid;

            public WarningCapture(long armEpisode, FlexBase rig, long killEpoch, bool cutoff, bool bornValid)
            {
                ArmEpisode = armEpisode;
                Rig = rig;
                KillEpoch = killEpoch;
                Cutoff = cutoff;
                BornValid = bornValid;
            }
        }

        /// <summary>
        /// The warning is still about the transmission now armed: the same arm
        /// and radio, no kill latched since its capture, and the cutoff setting
        /// its words state unchanged. Gate is held only for the comparison;
        /// never across an alarm or speech.
        /// </summary>
        private static bool WarningStillValid(in WarningCapture w)
        {
            if (!w.BornValid) return false;
            bool cutoffNow = CutEnabled();
            lock (Gate)
            {
                return _arms > 0 && _armEpisode == w.ArmEpisode && ReferenceEquals(_rig, w.Rig)
                    && !_killRequested && _killEpoch == w.KillEpoch && cutoffNow == w.Cutoff;
            }
        }

        /// <summary>
        /// The watch's reflected-power warning: the alarm, the sentence and its
        /// line, off the watcher's thread. Said only while it is still about
        /// the transmission it was judged on (<see cref="WarningStillValid"/>),
        /// checked before the alarm and again before the speech (#1470, repair
        /// round 5): not after its arm has ended or a new check has begun, not
        /// after a kill has latched since its capture (that kill says its own
        /// words, and <see cref="SpeechOrder"/> keeps the two from crossing),
        /// and not once the cutoff its words state has changed.
        /// </summary>
        private static void SayReflectedWarning(FlexBase rig, TransmitPowerReading reading, float share, bool dummy,
                                                string what, string run, WarningCapture capture)
        {
            string antenna = AntennaOrEmpty(rig);
            if (WarningStillValid(capture))
            {
                try { Alarm?.Invoke(); } catch { }
                // cutDisarmed: with the cutoff off — the operator's setting, or a
                // hook nobody wired, which cuts nothing just the same — this
                // warning is the moment the cut would have acted, so it says out
                // loud that no cut is coming (#224). The setting the verdict was
                // judged with, which the check before the speech holds equal to
                // the setting now. Looked up before the speech order is taken,
                // so a slow lookup holds no kill's sentence.
                string words = TransmitSafety.ReflectedWarningText(share, antenna, dummy,
                    cutDisarmed: !capture.Cutoff);
                lock (SpeechOrder)
                {
                    if (WarningStillValid(capture)) Say(words);
                }
            }
            Tracing.TraceLineDeferred(
                "TransmitKillSwitch: reflected power " + (share * 100f).ToString("F0")
                + "% during " + what + " (" + reading + ", " + run + ", antenna "
                + (antenna.Length == 0 ? "unknown" : antenna) + ")", TraceLevel.Info);
        }

        /// <summary>
        /// Held across every sentence this switch speaks, so the watch's
        /// warning, said on a thread of its own, can never land after a kill's
        /// sentence and cut it off: the warning checks for a kill inside it.
        /// </summary>
        private static readonly object SpeechOrder = new object();

        private static bool CutEnabled()
        {
            try { return CutOnReflectedAlarm != null && CutOnReflectedAlarm(); }
            catch { return false; }   // unreadable setting never cuts
        }

        private static string AntennaOrEmpty(FlexBase rig)
        {
            try { return rig?.TXAntennaName ?? ""; } catch { return ""; }
        }

        private static void NotifyReflectedCut(ReflectedCutNotice notice)
        {
            Action<ReflectedCutNotice> hook = ReflectedCutHappened;
            if (hook == null)
            {
                Tracing.TraceLine("TransmitKillSwitch: reflected-power cut with no hold subscriber — nothing holds keying",
                                  TraceLevel.Warning);
                return;
            }
            try { hook(notice); }
            catch (Exception ex)
            {
                Tracing.TraceLine("TransmitKillSwitch: the reflected-cut hold hook threw — " + ex.Message, TraceLevel.Error);
            }
        }

        /// <summary>
        /// The hold's answer for a transmit check, or null. A hook that throws
        /// reads as not held and says so in the trace: the hold is five seconds
        /// and self-limiting, and a check refused by a broken hook would be the
        /// "cannot transmit because an alarm hasn't cleared" Noel ruled against.
        /// </summary>
        internal static string HeldAfterCut()
        {
            Func<string, string> ask = TransmitHeld;
            if (ask == null) return null;
            try { return ask("a transmit check"); }
            catch (Exception ex)
            {
                Tracing.TraceLine("TransmitKillSwitch: the transmit-hold hook threw, so the check is NOT held — "
                                  + ex.Message, TraceLevel.Error);
                return null;
            }
        }

        // ------------------------------------------------------------------

        /// <summary>
        /// Put the switch back to its start state. FOR TESTS ONLY — the live
        /// path disarms by disposing its registration, which is the only way
        /// the arm count and the watcher stay in step.
        /// </summary>
        internal static void ResetForTests()
        {
            lock (Gate)
            {
                _arms = 0;
                _escapeArms = Array.Empty<EscapeArm>();
                _rig = null;
                _what = "";
                _carrierRaised = false;
                _reflectedWarned = false;
                _run.Reset();
                _killRequested = false;
                _armedFor = null;
                _watching = false;
                _armEpisode++;
                _killEpoch++;
            }
            Interlocked.Exchange(ref _killCount, 0);
            WarningLatchedForTests = null;
            Alarm = null;
            CutOnReflectedAlarm = null;
            TransmitHeld = null;
            ReflectedCutHappened = null;
            ReflectedCutSpoken = null;
            _pendingCut = null;
            _lastRaiseRefusal = null;
        }
    }
}
