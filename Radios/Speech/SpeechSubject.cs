#nullable enable
namespace Radios.Speech
{
    /// <summary>
    /// What an utterance is ABOUT — the identity the arbiter uses to decide
    /// whether a newer announcement has made an unheard older one worthless.
    ///
    /// <para><b>Why a subject and not a timer.</b> Until #503 the ledger
    /// expired a rescued utterance by a bound derived from its own word count:
    /// twice the estimated time to say it. That made lifetime a function of
    /// LENGTH, and length is inversely related to how long a message stays
    /// true. <c>SWR 1.7</c> — seven characters, the answer to a question the
    /// operator asked by keying up — got 1.6 seconds; a 300-character courtesy
    /// paragraph about mic profiles got thirty. Measured across 2026-09-01: 89
    /// drops, 52 of them never re-spoken even once, and the one keypress that
    /// discarded the SWR reading was the operator pressing Tune AGAIN because
    /// they had heard nothing — the retry a silent system invites was the
    /// event that guaranteed the silence.</para>
    ///
    /// <para><b>The discriminator is supersession, not age.</b> Some of those
    /// 89 were dropped correctly: the digits <c>1</c> and <c>5</c> typed into a
    /// field are worthless once <c>Tune Power 15</c> has been said, and a
    /// progress line is worthless the moment the next one exists. What makes
    /// them worthless is not that they are old — it is that something newer
    /// covers the same subject. <c>SWR 1.7</c> is covered by nothing: no later
    /// announcement says what the tune measured, so it stays worth hearing
    /// until the next tune says otherwise.</para>
    ///
    /// <para><b>The emitter declares the subject; the arbiter never infers
    /// it.</b> Pattern-matching message text to guess what it is about is the
    /// description-drift defect this project loses days to — the words change
    /// and the guess silently stops matching. The call site is the only place
    /// that knows what the announcement is about, so the call site says so.
    /// Utterances sharing a subject replace one another: before emission for
    /// <see cref="SpeechIntent.Latest"/> (coalescing, the existing
    /// <c>coalesceKey</c>), and in the salvage ledger for everything else
    /// (supersession). One idea, two stages.</para>
    ///
    /// <para><b>An unkeyed utterance keeps the word-count bound.</b> Most
    /// emitters declare nothing today, and for those the arbiter cannot know
    /// what would supersede them — so it keeps the conservative bound rather
    /// than keeping everything, because a stale "Muted" re-spoken after an
    /// unheard "Unmuted" is a lie, and the old bound at least kills those
    /// quickly. Declaring a subject is the emitter saying "this remains true
    /// until something with the same subject replaces it", and that is a
    /// statement only the emitter can make. The drop trace says "no subject
    /// declared" so each remaining stale drop names its own fix.</para>
    ///
    /// <para><b>The constants here are the vocabulary.</b> A subject is a
    /// plain string so that parameterised identities (a value field by its
    /// label, a slice by its letter) can be expressed, but every spelling
    /// lives in this one class so two emitters cannot invent two names for
    /// one thing. Add a constant here rather than a literal at a call site.</para>
    /// </summary>
    public static class SpeechSubject
    {
        /// <summary>
        /// The narration of a slow operation — "Searching for radios", "Still
        /// searching", "Connected to X. Waiting for slice...". Only the newest
        /// line is ever worth hearing, and none of them once the operation has
        /// ended, which <see cref="ProgressVoice"/> declares through
        /// <see cref="ScreenReaderOutput.Supersede"/> when it stops.
        /// </summary>
        public const string Progress = "progress";

        /// <summary>
        /// Whether radio audio is playing through this computer. "PC audio
        /// on." is true until "PC audio off" or "could not start" replaces it,
        /// and nothing else replaces it — a tune, a band change or a focus
        /// move leaves it exactly as true as it was.
        /// </summary>
        public const string PcAudio = "pc-audio";

        /// <summary>
        /// The SWR measured by the tune that just ended. The answer to a
        /// question the operator asked by keying up; covered only by the next
        /// tune's reading. Pressing Tune again is NOT what covers it — that
        /// press is the retry a lost answer provokes, and it must deliver the
        /// answer rather than destroy it (#503, the 2026-09-01 case).
        /// <para>Narrowed by #1127 (batch 12 repair round 2): a press that
        /// STARTS a new carrier retires an unheard reading, because said inside
        /// the new carrier it reads as that carrier's answer; the new carrier
        /// gives its own when it ends. A press that starts nothing retires
        /// nothing. See <see cref="TuneCarrierAnswers"/>.</para>
        /// </summary>
        public const string SwrAfterTune = "swr-after-tune";

        /// <summary>
        /// The reflected-power cut ended the transmission — which rung, how
        /// much came back, and that the operator is no longer on the air
        /// (#224, #571). A safety outcome the operator has no other way of
        /// learning; covered only by the next cut, never by the ordinary
        /// transmit and receive announcements, because "why did that stop"
        /// stays a live question until it has been answered once.
        /// </summary>
        public const string ReflectedPowerCut = "reflected-power-cut";

        // ── The other three transmit-safety owners ────────────────────────
        //
        // Added 2026-09-23. Three `PttSafetyController` Urgent calls declared
        // NO subject, and an urgent warning became a protected obligation the
        // day before — so those three could be retired by nothing at all. That
        // is the safe direction and the wrong one: the owner's own later
        // episode is the one lifecycle event allowed to retire an unheard
        // warning, and without a subject the owner cannot reach its own
        // sentence. An accumulating set of unretirable warnings then competes
        // for release slots with the one that matters.
        //
        // **Deliberately three separate owners, not one safety subject.** A
        // broad "transmit safety" subject would let the missing-microphone
        // warning retire the reflected-power cut, which says nothing about it:
        // a replacement must come from the same owner about the same
        // condition, or it is not a replacement at all.

        /// <summary>
        /// The transmit time limit: the warning that the transmission is about
        /// to be ended, and the announcement that it HAS been ended, are one
        /// incident with one owner.
        ///
        /// <para>Sharing the subject is the point and is the only pairing of
        /// this kind here. "You are about to be cut off" is worth nothing once
        /// "you have been cut off" is true, and the outcome explicitly covers
        /// the warning's fact — so if the warning is still unheard when the
        /// stop happens, the stop retires it rather than queueing behind it.
        /// Every other transmit-safety condition keeps its own subject,
        /// because no other pair stands in that relation.</para>
        /// </summary>
        public const string TransmitTimeLimit = "transmit-time-limit";

        /// <summary>
        /// Nothing at all is reaching the radio from the microphone path
        /// (#571). Its own owner: the operator is transmitting into silence,
        /// which is a different fault from the power coming back and is not
        /// covered by it. Retired by a later verdict from the same check.
        /// </summary>
        public const string NoTransmitAudio = "no-transmit-audio";

        /// <summary>
        /// The test tone started with no microphone open: the microphone could
        /// not be opened this session, and the tone has a source of its own.
        /// A local start, not proof that audio reached the radio. Said once per
        /// connection, the first time that source starts. Nothing else says
        /// it, so nothing else retires it.
        /// </summary>
        public const string ToneWithoutMicrophone = "tone-without-microphone";

        /// <summary>
        /// A transmit key pressed in a dialog while something else owns the
        /// transmitter (#778c): an Audio Check session is running, so the
        /// dialog door refuses push to talk and the lock with the layer's own
        /// very short sentences. One of these is true at a time, and the next
        /// refused press retires an unheard earlier one; it says nothing a
        /// value layer's status says, so it does not share that subject.
        /// </summary>
        public const string TransmitKeyRefused = "transmit-key-refused";

        /// <summary>
        /// The answer to Check your audio's "Turn off the callsign check"
        /// button (#1306): the check is off for everyone on this computer, or
        /// off only until the program closes because the change could not be
        /// saved. Said once per press, after focus has moved back to Start.
        /// The next press, or the check started again, retires an unheard one.
        /// </summary>
        public const string CallsignCheckTurnedOff = "callsign-check-turned-off";

        /// <summary>
        /// The radio did not key for the tune carrier (#447): it refused with
        /// a reason, or the time for it to report has passed. Critical, so it
        /// reaches every verbosity: the operator is waiting for RF that is not
        /// coming. A later tune's answer retires an unheard earlier one.
        /// </summary>
        public const string TuneNotKeyed = "tune-not-keyed";

        /// <summary>
        /// The radio refused a key of ours or one of its own (#1419): push to
        /// talk or the lock answered by its refusal watch, or the radio's own
        /// interlock warning for a key nothing of ours answers (a foot switch,
        /// a hand microphone, VOX). Critical, with the radio's reason, said once
        /// while the refusal stands. A later refusal retires an unheard one.
        /// </summary>
        public const string TransmitRadioRefused = "transmit-radio-refused";

        /// <summary>
        /// The radio dropped a key of ours itself while push to talk or the
        /// lock still asked for it (#1419, repair round 1): the sentence that
        /// says so in place of a bare "Receiving". Critical, like the unkey it
        /// replaces.
        /// </summary>
        public const string TransmitRadioEnded = "transmit-radio-ended";

        /// <summary>
        /// Our push to talk or lock is still down, and in the watch's window
        /// the radio neither reported transmitting nor refused (#1419, repair
        /// round 3; ruled by Noel 2026-12-16 15:59, "a short sentence is
        /// fine"). Said once; the key is left as it is. A new key retires an
        /// unheard one.
        /// </summary>
        public const string TransmitUnconfirmed = "transmit-unconfirmed";

        /// <summary>
        /// A scan's Start was pressed after the connection its dialog was
        /// opened on had gone (#1364, repair round 3): nothing was tuned and
        /// no scan started. Critical; said once per press.
        /// </summary>
        public const string ScanStartRefused = "scan-start-refused";

        /// <summary>
        /// The tune reminder (#860): the carrier has been up the set length.
        /// Critical, because a carrier left on is RF nobody means to be sending.
        /// Tune going off, however it goes, retires one still unheard, and a
        /// later reminder replaces an earlier one.
        /// </summary>
        public const string TuneStillOn = "tune-still-on";

        /// <summary>
        /// A recorder or send door turned away while tune is up (#860): the
        /// answer to the key just pressed, out of date the moment tune goes off.
        /// </summary>
        public const string TuneRefused = "tune-refused";

        /// <summary>
        /// A tune press while the tuner latch is already set, so nothing was sent:
        /// the answer to the key just pressed. A later press replaces an
        /// unheard earlier one.
        /// </summary>
        public const string TuneAlreadyTuning = "tune-already-tuning";

        /// <summary>
        /// What a tune press sent (#1127): the ATU's tune in automatic type, a
        /// plain tune carrier otherwise. The answer to the key just pressed; a
        /// later press replaces an unheard earlier one.
        /// </summary>
        public const string TunePressSent = "tune-press-sent";

        /// <summary>
        /// The radio keyed the tune carrier we asked for: "Tune on" (#1127,
        /// batch 12 repair round 2). True only while THAT carrier is up, so its
        /// owner, <see cref="TuneCarrierAnswers"/>, retires an unheard one the
        /// moment the carrier ends, by any road, or a later one starts. Until
        /// then it had no subject, and a held tune key's first repeat turned the
        /// carrier off while "Tune on" waited: the arbiter rescued it behind
        /// "Tune off" and it was the last thing said, with nothing on the air.
        /// </summary>
        public const string TuneKeyed = "tune-keyed";

        /// <summary>
        /// A press that would key was refused because the rig reads 0 watts.
        /// True until the operator sets a power, and the next refusal says the
        /// same thing.
        /// </summary>
        public const string ZeroPowerRefused = "zero-power-refused";

        /// <summary>
        /// Reflected power is high enough to warn about, whether or not a cut
        /// follows (#224, #571).
        ///
        /// <para><b>Not the same subject as
        /// <see cref="ReflectedPowerCut"/>.</b> A warning that power is coming
        /// back and an announcement that the transmission was ENDED are
        /// different facts about the same meter, and the operator needs the
        /// second whether or not they heard the first. Sharing one subject
        /// would let a later warning retire an unheard cut — a sentence saying
        /// the station is off the air, retired by one saying it might be in
        /// trouble.</para>
        /// </summary>
        public const string ReflectedPowerWarning = "reflected-power-warning";

        /// <summary>
        /// The one note that VOX has been switched off for the hold after a
        /// reflected-power cut (#571; Noel, 2026-10-22 05:38: "tell them/tone
        /// based on settings"). Said once, only when VOX was on, at the
        /// operator's verbosity; nothing is said when VOX comes back. Its own
        /// subject, and deliberately NOT <see cref="ReflectedPowerCut"/>: it
        /// is a statement about a setting the app changed on the operator's
        /// behalf, not about the transmission that ended, and a later cut
        /// sentence must not be able to retire it or be retired by it. Covered
        /// only by the next such note.
        /// </summary>
        public const string VoxPausedAfterCut = "vox-paused-after-cut";

        /// <summary>
        /// The receipt that a change will not survive disconnect unless the
        /// profile is saved (#442). One reminder outstanding at a time: the
        /// newest change's receipt covers every earlier one.
        /// </summary>
        public const string ProvisionalReceipt = "provisional-receipt";

        /// <summary>
        /// What this application decided to do about the PROFILES on the radio
        /// just connected to — applied the operator's transmit audio, loaded
        /// their whole set, left everything alone, or could not and why.
        ///
        /// <para><b>Exactly one of these is true at a time</b>, which is what
        /// makes them one subject: a later verdict does not merely follow the
        /// earlier one, it REPLACES it. "Your transmit audio is applied" and
        /// "this radio's profiles were left alone" cannot both describe the
        /// same connection, so an unheard one is worthless the moment the
        /// other exists.</para>
        ///
        /// <para><b>Keyed after the Sprint 44 integration pass, not by the
        /// track that wrote them.</b> Track D authored seven of these against
        /// the API as it stood before Track A landed, so they were unkeyed —
        /// and one of them, "This radio's profiles were left alone…", is a
        /// message the 2026-09-01 traces show being DROPPED three times. The
        /// sprint that fixed the channel would otherwise have shipped seven
        /// new emitters that did not use the fix, which is exactly the
        /// confound it existed to remove: an announcement that goes missing
        /// during a guest-radio test must not leave the operator unable to
        /// tell a broken feature from a dropped sentence.</para>
        ///
        /// <para>These fire at connect, in a burst, across window changes —
        /// the worst case the arbiter has.</para>
        /// </summary>
        public const string ProfileGuestOutcome = "profile-guest-outcome";

        /// <summary>
        /// The station-first connect's verdict when it is NOT healthy: the
        /// restore could not be confirmed, or the station came up incomplete
        /// (Sprint 45 Track G; #563, #579, #588). Says what is kept, that
        /// nothing was layered on top, and how to retry. One sentence per
        /// connect; a healthy outcome says nothing under this subject.
        /// Distinct from <see cref="ProfileGuestOutcome"/> because it is about
        /// the operator's OWN station, not a guest's stewardship, and the two
        /// can both be true of one connect.
        /// </summary>
        public const string ProfileStationOutcome = "profile-station-outcome";

        /// <summary>
        /// That the connect added NO slices, and why: the end of the radio's
        /// own initial setup is not yet knowable (bench question D), so no
        /// fresh allocation ran. Its own subject because it is true
        /// independently of the restore verdict, and because it is the one
        /// sentence that turns "every slice key is silent" from a broken
        /// application into a described state. Covered only by the next
        /// connect.
        /// </summary>
        public const string ProfileStationSlices = "profile-station-slices";

        /// <summary>
        /// The owner connected and found another operator on their radio
        /// (ruled 2026-09-22, #590 case 2): the profile was NOT loaded over
        /// them, the owner's frequencies were put on whatever slices were
        /// free (or could not be, and why), and the operator may change the
        /// transmit slice or remove the other client themselves. Its own
        /// subject because it is a different fact from the restore verdict —
        /// nothing failed; a choice was made on the operator's behalf and
        /// must be heard as one. Covered only by the next connect's answer
        /// to the same question.
        /// </summary>
        public const string ProfileStationCompany = "profile-station-company";

        /// <summary>
        /// Another operator arriving on or leaving the radio, as the RADIO'S
        /// OWN status reported it — "{who} connected", "{who} disconnected".
        /// One subject for both directions, because the later of the two is
        /// the current state of that company and the earlier one is
        /// worthless once it is heard: an arrival announced after the same
        /// client's departure would describe a roster that no longer exists.
        /// Emitted only for a report on this connection's command transport;
        /// a client that appears in SmartLink's list or a discovery broadcast
        /// is shown, labelled as reported, and never spoken under this subject
        /// (#634, Track L6).
        /// </summary>
        public const string ClientPresence = "client-presence";

        /// <summary>
        /// The radio the operator is on, as stated by the connect briefing's
        /// lead — "Connected to FLEX-8600, SmartLink, 4 slices." One
        /// connection at a time, so the next connect's lead replaces an
        /// unheard one. Emitted by <see cref="ConnectBriefing"/> at the
        /// settle moment, never by a call site of its own (#510).
        /// </summary>
        public const string ConnectLead = "connect-lead";

        /// <summary>
        /// "Login cancelled", said when the operator closes a SmartLink sign-in
        /// window (JJ Flexible's own form, or the browser page) without
        /// signing in (#1244). Only the newest close is worth hearing.
        /// </summary>
        public const string SignInCancelled = "sign-in-cancelled";

        /// <summary>
        /// Which SmartLink account Connect to Radio's list now shows, said when
        /// the live list for an account the operator has just switched to
        /// arrives (#1233). Only the newest switch is true: a line about an
        /// account switched away from again is not worth hearing.
        /// </summary>
        public const string AccountSwitch = "account-switch";

        /// <summary>
        /// What a SmartLink list pass in Connect to Radio found when it was not
        /// a switch's: the account's list arrived empty, or never came (#1387).
        /// Only the newest pass's result is worth hearing.
        /// </summary>
        public const string RemoteListResult = "remote-list-result";

        /// <summary>
        /// Where the operator is — the Home arrival ("JJ Flexible Home,
        /// Modern tuning mode") and the Home landing prefix ("JJ Flexible
        /// Home, slice, 14.100.000"). Only the newest is true: an arrival
        /// still unheard when a landing prefix speaks is covered by it.
        /// Dialog titles are deliberately NOT here — see the #503 notes on
        /// why "where focus is" across every window is a design of its own.
        /// </summary>
        public const string WhereYouAre = "where-you-are";

        /// <summary>
        /// The title a dialog speaks for itself as it opens — the one line in
        /// <c>JJFlexDialog</c> that 74 dialogs inherit, kept because NVDA may
        /// read the focused control instead of the window.
        ///
        /// <para><b>Deliberately its own subject, and deliberately not
        /// <see cref="WhereYouAre"/></b>, whose remarks say why: "where focus
        /// is" across every window is a design of its own, and folding a
        /// dialog title into Home's arrival would let either retire the
        /// other. What this subject buys is narrower and real — the line
        /// cannot outlive the window it names. A title still queued when its
        /// dialog closes is taken back rather than spoken over whatever
        /// replaced it, and a newer dialog's title retires an unheard older
        /// one, because only one window is in front of the operator at a
        /// time.</para>
        ///
        /// <para><b>What this is NOT.</b> It does not stop the duplication
        /// Astra found — this line is a third producer of the window's name,
        /// beside the progress voice and NVDA's own narration, and removing it
        /// is the architectural direction. That removal needs every affected
        /// arrival checked for a real named focus destination, at the
        /// keyboard, because a dialog that announces nothing is worse than one
        /// that announces twice (#551, #606).</para>
        /// </summary>
        public const string DialogArrival = "dialog-arrival";

        /// <summary>
        /// The radio's own mic-profile selection at connect — repaired by
        /// loading one, or found empty and warned about. Two verdicts on one
        /// radio cannot both be true, so the newer replaces the older.
        /// </summary>
        public const string MicProfileOnRadio = "mic-profile-on-radio";

        /// <summary>
        /// Instrumentation running that the operator cannot see — "Recording
        /// is on." (#194 by way of #253). Superseded by the next notice about
        /// what is running.
        /// </summary>
        public const string RunningInstrumentation = "running-instrumentation";

        /// <summary>
        /// The foreground watchdog's explanation after it takes the keyboard
        /// back from another program (#529): "Microsoft Teams had taken the
        /// keyboard. You are back in Select Radio." Only the newest is worth
        /// hearing — a second reclaim's sentence covers the first — and
        /// nothing else covers it, because nothing else tells the operator
        /// why their dialog just announced itself again. Spoken a beat after
        /// the grab, deliberately, so the reader's own window announcement
        /// cannot flush it (see <see cref="StrandedFocusSentinel.ReclaimAnnounceDelayMs"/>).
        /// </summary>
        public const string KeyboardReclaimed = "keyboard-reclaimed";

        /// What the JJ key offers from here — the command list behind
        /// <c>JJ key H</c>, the explorer behind <c>JJ key slash</c>, and the
        /// layer's own answers to a key it did not know (the near miss, the
        /// unknown-key sentence). One subject because they answer one
        /// question, "what can I press?", and only the newest answer is worth
        /// hearing: an operator who presses H twice wants the list from the
        /// top, not the tail of the first reading and then the second, and an
        /// unknown-key sentence still queued when the list starts has done
        /// its job. Nothing else supersedes it — a toggle, a slice jump or a
        /// tune leaves the map exactly as true as it was.
        /// </summary>
        public const string JjKeyHelp = "jj-key-help";

        /// <summary>
        /// What the message key just did (Sprint 48 Track A, #151) — "Sending
        /// CQ", "CQ sent", "CQ stopped", "CQ not sent" and why, or "CQ has no
        /// recording, and the radio is in USB". One subject because every one
        /// of them answers the same question, "did my message go out?", and
        /// only the newest answer is true: an unheard "Sending CQ" is
        /// worthless once "CQ sent" exists, and a refusal must replace a
        /// stale success rather than queue behind it. Nothing outside the
        /// message keys covers it — a tune, a slice jump or a mode change
        /// leaves the last send exactly as sent as it was.
        ///
        /// <para>The message keys are a contest surface: pressed every few
        /// seconds, from a logger, by an operator who cannot see the radio.
        /// A send that went out and was never confirmed is the retry a lost
        /// answer provokes, which here costs RF.</para>
        /// </summary>
        public const string MessageKey = "message-key";

        /// <summary>
        /// What just happened to the tracking notch list — a notch placed, a
        /// notch removed, or the radio declining to do either (#482). One
        /// subject because they are successive answers to one question, "is
        /// the notch there or not?", and only the newest is true: an unheard
        /// "Notch added at 14.235" is worthless once "Notch removed" is the
        /// state of the radio.
        ///
        /// <para>The refusals share it deliberately. A tracking notch is
        /// created by the RADIO, not by us, so Add can succeed, fail, or fail
        /// slowly — and without sight those three are the same silence. The
        /// refusal sentence is the only thing that distinguishes them, so it
        /// must be as durable as the success it replaces, not expired by being
        /// a few words longer.</para>
        ///
        /// <para>Nothing outside the notch list covers it: a band change, a
        /// tune or a slice jump leaves a placed notch exactly as placed as it
        /// was, and a permanent notch survives a power cycle.</para>
        /// </summary>
        public const string TrackingNotch = "tracking-notch";

        /// <summary>
        /// One operator alarm's current warning (#566) — its firing, its
        /// reminders, a further step in the bad direction, and the loss of its
        /// reading. One subject per alarm because each of these restates the
        /// same question, "what is this meter doing and what should I do", and
        /// only the newest answer is true: an unheard "61 degrees" is worthless
        /// once "63 degrees" exists. Nothing outside the alarm covers it — a
        /// tune, a slice jump or a focus change leaves the PA exactly as hot as
        /// it was. Deliberately NOT one subject for all alarms: a supply
        /// warning must not retire a temperature warning it says nothing about.
        /// </summary>
        public static string OperatorAlarm(string alarmId) => "operator-alarm:" + alarmId;

        /// <summary>
        /// The state of the alarms as a whole, volunteered — a clearance, or a
        /// requested status or summary. Only the newest statement of state is
        /// worth hearing, and a warning never covers it (it is not on this
        /// subject), because "cleared" must not be able to retire "63 degrees".
        /// </summary>
        public const string OperatorAlarmStatus = "operator-alarm-status";

        /// <summary>
        /// Where the diagnostic recording went after a connection drop archived
        /// it — the confirmation that its path is now on the clipboard (Sprint
        /// 45 Track H, #566's bridge). One subject because the only utterances
        /// on it are successive answers to "have I got the path?", and only the
        /// newest is true: an unheard "Path copied" is worthless once a second
        /// press has copied it again, and a failure sentence must replace a
        /// success rather than queue behind it.
        ///
        /// <para>Nothing outside this window covers it. The radio reconnecting
        /// does not un-copy a path, and the operator is mid-errand — they
        /// pressed a button to get something they intend to paste somewhere
        /// else.</para>
        /// </summary>
        public const string CaptureArchivedPath = "capture-archived-path";

        /// <summary>
        /// The value of one field, named by its label — the committed value
        /// and the swept value share it, so a committed value still queued
        /// when the operator starts sweeping is covered by the sweep. This is
        /// also the field's Latest coalesce key, on purpose: they were always
        /// the same identity.
        /// </summary>
        public static string ValueField(string label) => "value-field:" + label;

        /// <summary>
        /// The keystrokes of a value being typed into one field — the digit
        /// echoes, the point, the sign, a delete. Emitted ADDITIVE, because a
        /// digit must not supersede the digit before it: interrupted
        /// mid-entry, the operator needs "1, 5" again, not a lone "5" over a
        /// field that reads 15. Deliberately not <see cref="ValueField"/>
        /// either, so retiring the entry cannot retire a committed value that
        /// is still true. The echoes are retired together, by the field
        /// calling <see cref="ScreenReaderOutput.Supersede"/> when the entry
        /// ends — in a value, a rejection or a cancel — which is what makes
        /// "1" and "5" worthless once "Tune Power 15" is said.
        /// </summary>
        public static string ValueEntry(string label) => "value-entry:" + label;

        /// <summary>
        /// One target inside a value sub-layer (<see cref="ValueSubLayer"/>),
        /// named by the layer and the target — the audio layer's pan, the
        /// filter layer's low edge. Every nudge, every selection announcement
        /// and every spoken answer about that target share it, so a held
        /// arrow settles to the tail value and the answer to "S" is covered
        /// by the next move. This is also the target's Latest coalesce key,
        /// for the same reason <see cref="ValueField"/> is: they were always
        /// one identity. A single-value layer passes an empty target and
        /// gets the layer's own name.
        /// </summary>
        public static string ValueLayer(string layerId, string targetId = "")
            => string.IsNullOrEmpty(targetId)
                ? "value-layer:" + layerId
                : "value-layer:" + layerId + ":" + targetId;

        /// <summary>
        /// The state of a value sub-layer as a whole — entered, which group
        /// is active, the in-layer help, closed, restored. One of these is
        /// true at a time: "Audio layer closed" makes an unheard entry
        /// sentence worthless, and the help re-states everything the entry
        /// said. Kept apart from <see cref="ValueLayer"/> so closing the layer
        /// cannot retire a value announcement that is still true.
        /// </summary>
        public static string ValueLayerStatus(string layerId) => "value-layer-status:" + layerId;

        // ── The system-wide keys (#307, Sprint 48 Track B) ───────────────

        /// <summary>
        /// What the system-wide keys dialog last said about a chord — the
        /// assignment, the four-layer conflict report, a refusal. Each report
        /// is about the key the operator just pressed and is covered by the
        /// next one; an unheard report about a chord they have since changed
        /// is worthless.
        /// </summary>
        public const string SystemWideKeyPicker = "system-wide-key-picker";

        /// <summary>
        /// The system-wide JJ key was asked to open a layer from another
        /// program, and the layer needs this window. One sentence, true until
        /// the operator presses the JJ key again; the next JJ key press
        /// covers it.
        /// </summary>
        public const string SystemWideLeaderRefusal = "system-wide-leader-refusal";

        /// <summary>
        /// The fail-safe behind the system-wide push to talk ended a transmit
        /// on its own — the release was missed, or posted and never honoured,
        /// or the hold ran past the ceiling. A safety outcome the operator has
        /// no other way of learning, and the only thing that covers it is the
        /// next such outcome. Kept apart from the in-window transmit subjects
        /// for the reason those are kept apart from each other: a replacement
        /// must come from the same owner about the same condition.
        /// </summary>
        public const string SystemWidePttWatchdog = "system-wide-ptt-watchdog";

        /// <summary>
        /// What the logging layout's radio pane said about the operator's own
        /// action on it — the tune step they just chose, or that a typed
        /// frequency took. Each is covered by the next: an unheard "Tune step
        /// 1 kHz" is worthless once Right has been pressed again and it is 5.
        /// Nothing outside the pane covers it; the Home display speaks about
        /// the same frequency in its own words, and a replacement must come
        /// from the same owner about the same condition. Sprint 48 Track D
        /// (#483, #591): the pane's ten hooks were never assigned, so these
        /// sentences had never been heard before.
        /// <para><b>Nothing speaks under it since #1429 step 6.</b> The pane's
        /// step list and its own box went: it tunes through the one Home
        /// tuning path and its Ctrl+F opens the Ctrl+F box, which speak under
        /// their own subjects. Kept, not deleted, because a subject is a shared
        /// symbol; retiring it is the keyboard audit's call to report.</para>
        /// </summary>
        public const string LoggingRadioPane = "logging-radio-pane";

        /// <summary>
        /// The answer to an edit of a tuning step list in the list S opens
        /// (#346 part two): a step added, removed, refused, or the starting
        /// list put back. Each is covered by the next edit's answer, from the
        /// same dialog about the same list.
        /// </summary>
        public const string TuningStepListEdit = "tuning-step-list-edit";

        /// <summary>
        /// The answer to exporting or importing one filter preset in the
        /// filter preset editor (#314): written, imported, or refused. Each is
        /// covered by the next such answer from the same editor.
        /// </summary>
        public const string FilterPresetFile = "filter-preset-file";

        /// <summary>
        /// The outcome of an edit in the Memories dialog that the dialog's own
        /// controls cannot convey — the radio did not add a memory, or a typed
        /// frequency was refused and the old one kept. Covered by the next such
        /// outcome. Sprint 48 Track D (#700): every mutator on that dialog was
        /// unwired, so until then there was no outcome to report.
        /// </summary>
        public const string MemoryEdit = "memory-edit";

        /// <summary>
        /// The ATU Memories dialog reporting that the tuner's stored solutions
        /// were cleared. The Clear button changes no visible state, so without
        /// this a blind operator pressing it hears nothing, which is
        /// indistinguishable from nothing having happened. Covered only by the
        /// next clear.
        /// </summary>
        public const string AtuMemories = "atu-memories";

        /// <summary>
        /// The radio's own recorder on one slice, named by the slice's letter
        /// (#787): recording started or stopped, playback started or stopped,
        /// a refusal, the two-minute warning. One subject per slice because
        /// each of those states what that slice's recorder is doing now, and
        /// only the newest is true: an unheard "Slice A is recording" is
        /// worthless once "Slice A stopped recording" exists. Deliberately NOT
        /// one subject for every slice: recording slice B must not retire the
        /// unheard news that slice A started playing, which is still true.
        /// Every door shares it (Home, the Slice menu, the JJ key, the Audio
        /// Workshop's buttons and the Audio Check), so two doors cannot leave
        /// two stale sentences queued about the same slice.
        /// </summary>
        public static string SliceRecorder(string letter) => "slice-recorder:" + letter;

        /// <summary>
        /// The recording made on this computer (#787: "record to file" and
        /// "play from computer"). One subject for both because there is one
        /// computer recorder: whether it is recording, whether it is playing,
        /// or why it refused. The slice recorders never cover it, and it never
        /// covers them.
        /// </summary>
        public const string ComputerRecorder = "computer-recorder";

        /// <summary>
        /// The recordings dialog's own answers (#787, Tape Deck track 4): where
        /// a preview is, the trim marks, Save As, delete and prune. One subject,
        /// because each answer replaces the last: an unheard "you are at one
        /// minute" is worthless once the next step has said where you are now.
        /// The computer recorder's own start and stop keep
        /// <see cref="ComputerRecorder"/>.
        /// </summary>
        public const string RecordedQsos = "recorded-qsos";
        /// <summary>
        /// The Play takes window's own answers (Unified takes): a comparison's
        /// result, a note saved, a test renamed, a copy saved, a delete done or
        /// refused. One subject, because each answer replaces the last.
        /// </summary>
        public const string PlayTakes = "play-takes";
        /// <summary>
        /// Check your audio's notices about saving a playback as a take (Unified
        /// takes, round two): the new-test question backed out, a take that could
        /// not be saved or could not keep your other slices out. One subject,
        /// because each notice is about the take now being made and replaces the
        /// last. The slice mutes a saved playback makes and puts back say nothing.
        /// </summary>
        public const string PlaybackTake = "playback-take";
        /// <summary>
        /// A slice recording's backup (#999): started, and how it ended. One
        /// subject, because only one backup runs at a time and its ending
        /// replaces an unheard "backing up".
        /// </summary>
        public const string SliceRecordingBackup = "slice-recording-backup";
        /// <summary>
        /// Check your audio's Play refusing while something transmits (task
        /// 903): wait for the check to complete, or for the radio to stop. One
        /// of them is true at a time, and the next refused press replaces an
        /// unheard earlier one.
        /// </summary>
        public const string CheckPlayRefused = "check-play-refused";
        /// <summary>
        /// The radio still reports transmit after the app let go of its key
        /// (task 904): said once the radio has had its time to report receive,
        /// and again by a second Stop or Escape in Check your audio. One fact,
        /// one owner: the newer replaces an unheard older one, and it is
        /// withdrawn rather than replayed once the radio lets go.
        /// </summary>
        public const string RadioStillTransmitting = "radio-still-transmitting";
        /// <summary>
        /// The reference recording's own notices in Check your audio (Unified
        /// takes, round three): that it played to its end, which since Noel's
        /// 2026-11-04 ruling also ends the transmission, and that it was not
        /// armed because a recording was already being sent. One subject,
        /// because each is about the reference now and the newer replaces an
        /// unheard older one.
        /// </summary>
        public const string ReferenceAudio = "reference-audio";
        /// A global-profile write refused because the radio is not declared
        /// the operator's, or its ownership is not yet answered (junkbox
        /// #777). Spoken from the funnel every global save passes through,
        /// in answer to the operator's own press on the Profiles dialog's
        /// Save, so the next such press covers it. Its own subject because it
        /// is a statement about WHOSE radio this is, not about the hold or the
        /// roster, and the operator's remedy — Settings, under Radios — is
        /// different from either. The menu route speaks the same sentence
        /// through the menu-close path, which carries no subject today.
        /// </summary>
        public const string GlobalProfileWriteRefusal = "global-profile-write-refusal";

        /// <summary>
        /// The radio's microphone input left PC while computer transmit audio
        /// was running, on a radio NOT declared the operator's, so JJ Flex left
        /// the owner's choice alone and said so instead of putting it back
        /// (junkbox #686). Spoken once per divergence episode by
        /// <c>checkPcMicSelection</c>; the next episode's report covers it.
        /// Its own subject because it is a statement about where the transmit
        /// audio is going on somebody else's radio, not a refusal of anything
        /// the operator pressed, so <see cref="GlobalProfileWriteRefusal"/>
        /// says nothing about it and must not retire it.
        /// </summary>
        public const string PcMicLeftForOwner = "pc-mic-left-for-owner";

        /// <summary>
        /// Where the 60m channel rotation (Alt+Shift+Up / Alt+Shift+Down) just
        /// landed — a channel, or the digital segment with any mode it set
        /// (junkbox #312). True until the next press of the rotation moves the
        /// radio again, which says the same kind of thing about the new stop, so
        /// the newer stop covers an unheard older one.
        /// </summary>
        public const string SixtyMeterStop = "sixty-meter-stop";

        /// <summary>
        /// A default key whose function is not built yet saying so, rather
        /// than doing nothing in silence (#829): the DX cluster key, and the
        /// resume-scan key when no scan is paused. True until the next press of
        /// such a key, which says the same kind of thing, so the newer covers an
        /// unheard older one.
        /// </summary>
        public const string UnbuiltKey = "unbuilt-key";

        /// <summary>
        /// The contact log saying no log file is open after the operator
        /// cancelled the open-or-create choice (#814). True until a log file is
        /// chosen; a repeat on the next field jump says the same thing, so the
        /// newer covers an unheard older one.
        /// </summary>
        public const string NoLogFile = "no-log-file";

        /// <summary>
        /// Whether the VOX send box is ticked (#835): with VOX on, sends key the radio
        /// themselves. Spoken when the operator toggles it from Home, Settings
        /// or the command. The next toggle's answer covers an unheard one, and
        /// nothing else says anything about the box, so no other subject retires
        /// it. What a send DID is <see cref="MessageKey"/>'s, not this.
        /// </summary>
        public const string VoxSendBox = "vox-send-box";

        /// <summary>
        /// The spoken countdown before a check keys (#835): the lead-in and the
        /// numbers. Each is queued, not interrupting, so no number cuts the one
        /// before it, and ADDITIVE (Codex round 1): a number extends the count
        /// rather than restating it, so a new one never retires, or pulls out
        /// of the delivery queue, one not yet said. The count itself waits for
        /// each to be said before the next, so none can be left behind. All of
        /// it is withdrawn, through <see cref="ScreenReaderOutput.Supersede"/>
        /// on this subject, when the count is called off. See
        /// <see cref="CountdownSpeech"/>.
        /// </summary>
        public const string CheckCountdown = "check-countdown";

        /// <summary>
        /// An audio check could not put the power and antenna settings back
        /// because the radio was still transmitting when it was disconnected
        /// (#835, 2026-10-29). Said at the disconnect, and again at the next
        /// connect to that radio, because a window change at the disconnect can
        /// flush it unheard. The newer saying covers an unheard older one, and
        /// nothing else speaks to it.
        /// </summary>
        public const string CheckSettingsNotRestored = "check-settings-not-restored";

        /// <summary>
        /// The Fix tool's injected transmit stage has keyed with the countdown
        /// switched off (#835, fix round 1030 P2): it is transmitting, and
        /// nothing is wanted of the operator. With the count on, the count's
        /// landing marks the key and this is not said. The next such saying
        /// covers an unheard older one.
        /// </summary>
        public const string FixToolInjectedKeyed = "fix-tool-injected-keyed";

        /// <summary>
        /// The radio's connection fell while it was transmitting, and our side
        /// of the transmission was released with it (#596). It says only what
        /// is known: a lost connection cannot show that RF stopped. True until
        /// the operator keys again; nothing else covers it.
        /// </summary>
        public const string TransmitDroppedWithConnection = "transmit-dropped-with-connection";

        /// <summary>
        /// Where a door is about to transmit, when that is not the selected
        /// slice (#863): said before a check or a send keys, and waited for
        /// WHOLE. Its own subject, not the countdown's, so skipping the count
        /// cannot take it back. A newer notice covers an unheard older one.
        /// </summary>
        public const string TransmitSliceNotice = "transmit-slice-notice";

        /// <summary>
        /// A deliberate disconnect could not put the radio's mic input back,
        /// because the radio was still transmitting, so it is left on PC (#861,
        /// J3, ruled by Noel 2026-11-06). Said once, after the hang-up, queued;
        /// true until the operator next connects to that radio and chooses an
        /// input. Nothing else speaks to it.
        /// </summary>
        public const string MicInputLeftOnPc = "mic-input-left-on-pc";

        /// <summary>
        /// The compact status said when Home is returned to ("Listening on 21.260
        /// megahertz, USB, 15 meter band, slice B"). True only while the selected
        /// slice and its frequency stay as they were: a change of either retires
        /// an unheard copy (rulings round three, the bench's 4.1 replay).
        /// </summary>
        public const string ReturnStatus = "return-status";

        /// <summary>
        /// A retried switch to PC (PC audio's start, or the Radio menu's switch
        /// back) is still not done after five seconds (#861, J20, ruled by Noel
        /// 2026-11-06 16:34): "Still switching mic to PC", said once per retry.
        /// </summary>
        public const string PcMicStillSwitching = "pc-mic-still-switching";

        /// <summary>
        /// The radio's answer to a frequency typed on Home (#642, J28, ruled by
        /// Noel 2026-11-06 16:52): "Frequency set to ..." only once the radio
        /// accepted it, "Unable to tune this frequency" when it refused, and
        /// "No answer from the radio yet" when it has not answered in time.
        /// </summary>
        public const string TypedTuneAnswer = "typed-tune-answer";

        /// <summary>
        /// Subjects that are stale status: what a sentence that must be heard next
        /// (the transmit notice) may retire from our own backlog (rulings round
        /// three, Codex's F1). Required notices and refusals are never in it.
        /// </summary>
        public static readonly string[] StaleStatus = { ReturnStatus };

        /// <summary>
        /// A tune ended somewhere other than the frequency spoken for it (J4,
        /// ruled by Noel 2026-11-06): refused, clamped, given up, or another
        /// client's move held back during it. The bare frequency it ended on,
        /// queued after the step's own readback. A newer correction covers an
        /// unheard older one.
        /// </summary>
        public const string TuneEndedElsewhere = "tune-ended-elsewhere";

        /// <summary>
        /// What a full duplex press came to (on, off, unconfirmed, refused by
        /// the radio), queued after the return to Home so the arriving focus
        /// announcement neither cuts it nor is cut by it.
        /// </summary>
        public const string FullDuplexOutcome = "full-duplex-outcome";

        /// <summary>
        /// What Home's Offset field set (#1288): the repeater offset's
        /// direction and size, or that the size is not set. A newer setting of
        /// the offset covers an unheard older one.
        /// </summary>
        public const string RepeaterOffset = "repeater-offset";

        /// <summary>
        /// Leaving Logging mode for the radio keys (#1430: there is one radio
        /// state now, so the sentence no longer names a tuning mode). A newer
        /// change of mode covers an unheard older one.
        /// </summary>
        public const string OperatingModeChange = "operating-mode-change";

        /// <summary>
        /// The echo of a key typed into a Frequency field entry (#1429): a
        /// digit as it is typed. One subject, so a later echo covers an
        /// unheard earlier one and every echo has one place to be switched off.
        /// </summary>
        public const string FrequencyEntryEcho = "frequency-entry-echo";

        /// <summary>
        /// What happened to a Frequency field entry (#1429): cancelled, refused
        /// before it was sent, and what F reports while one is open. A newer
        /// state covers an unheard older one.
        /// </summary>
        public const string FrequencyEntryState = "frequency-entry-state";

        /// <summary>
        /// The JJ key's jump to Home (#1429 step 7) was refused: Home is behind
        /// another of our windows, or hidden in Logging mode. One sentence, true
        /// until the next press; a newer one covers it.
        /// </summary>
        public const string HomeJumpRefusal = "home-jump-refusal";

        /// <summary>
        /// A tuning step at the end of its list (#1429 steps 7 and 8): the
        /// tuning layer's Home and End on a picked step say the smallest or the
        /// largest. True until the step next changes; a newer one covers it.
        /// </summary>
        public const string TuningStepEnd = "tuning-step-end";

        /// <summary>
        /// The band list's end (#1429 steps 7 and 8): Home or End in the band
        /// layer or on the Band field, already on 160 or 6 meters, says so
        /// instead of jumping. A newer one covers it.
        /// </summary>
        public const string BandListEnd = "band-list-end";
    }
}
