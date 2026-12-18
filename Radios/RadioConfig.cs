using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml.Serialization;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// How JJ Flex should reach this radio over SmartLink.
    /// </summary>
    public enum RadioConnectionPreference
    {
        /// <summary>Follow what the radio reports about itself (forwarded ports,
        /// hole-punch requirement) on each connect. The right answer for almost
        /// everyone; the radio-list message already carries the truth.</summary>
        Auto = 0,

        /// <summary>Always use the forwarded/public ports, never hole punch.</summary>
        ForwardOnly = 1,

        /// <summary>Always hole punch, never rely on forwarded ports.</summary>
        HolePunch = 2,
    }

    /// <summary>
    /// One rung of a radio's connection-path chain — the transports JJ Flex
    /// can reach a radio by. NOT the same thing as
    /// <see cref="RadioConnectionPreference"/>, which chooses HOW the
    /// SmartLink transport crosses the network (forwarded ports vs hole
    /// punch); this enum chooses WHICH transport to try. Numeric values are
    /// stable for saved configs; JJ Flexible Connect joins as a third member
    /// when it exists, without renumbering.
    /// </summary>
    /// <summary>
    /// Which Audio Check preference the operator edited, so only that one is
    /// saved (<see cref="RadioConfig.RecordAudioCheckPref"/>).
    /// </summary>
    public enum AudioCheckPref
    {
        ListenMethod,
        PowerMode,
        LowPowerWatts,
        CompareWithLastTake,
        /// <summary>"Save each playback as a take" (Unified takes, round two).</summary>
        SavePlaybackTakes,
    }

    public enum ConnectPathKind
    {
        /// <summary>The local network — VITA discovery and a direct TCP
        /// connection. The better path whenever it exists.</summary>
        Local = 0,

        /// <summary>FlexRadio's SmartLink service.</summary>
        SmartLink = 1,

        // Connect = 2 is reserved for JJ Flexible Connect.
    }

    /// <summary>
    /// How the Audio Check session lets the operator hear themselves.
    /// Numeric values are stable so a future Loopback tier (or others) can
    /// join the cycle without renumbering saved configs.
    /// </summary>
    public enum AudioCheckListenMethods
    {
        /// <summary>TX monitor — instant, colored (post-DSP, pre-RF tap).
        /// Works on every model. The conservative default.</summary>
        Monitor = 0,

        /// <summary>Slice quick-record, auto-played after unkey. The
        /// recommended path over remote (no delayed-self-hearing) — the
        /// recording carries the full processing chain.</summary>
        RecordPlayback = 1,

        /// <summary>Receive raw IQ, then demodulate and play after unkey.</summary>
        OffAir = 2,

        // #835: new values go at the END, so every saved value keeps its
        // meaning. The order the operator meets them in is
        // AudioCheckMethods.DisplayOrder, not this one.

        /// <summary>"Test your microphone, nothing goes on the air": key at
        /// zero power into the dummy load, measure the microphone across the
        /// keyed window, play nothing back (ruled 2026-10-27 14:57).</summary>
        MicTest = 3,

        /// <summary>"Looped back" (until Unified takes, "Hear your real signal, looped back through the transverter
        /// port"): the Loopback Check, as a method that records its listening
        /// slice and plays it back after you stop. Local only (15:32).</summary>
        Loopback = 4,

        /// <summary>"Is Windows hearing my microphone? No radio involved" (renamed
        /// 2026-10-29 00:45): listen to the PC
        /// microphone through Windows with the Audio Devices check's probe and
        /// words. No radio, nothing keyed; the first step of the escalation, and
        /// the only method offered with no radio connected (ruled by Noel
        /// 2026-10-28 20:30 and 20:34).</summary>
        ComputerMic = 5,

        /// <summary>Hear your own voice through the transmit chain (#262, X7
        /// ruled by Noel 2026-11-19 07:03): record this computer's microphone
        /// with nothing keyed, then play the one take three ways, cleaned, raw
        /// and what was removed, each by its own button and never by itself.
        /// Offered only with a radio connected (the 2026-10-28 20:34 ruling).</summary>
        Audition = 6,
    }

    /// <summary>
    /// What this app knows about one of the radio's slice recordings (#999):
    /// the last take it made in that slice's buffer, or, for a recording it did
    /// not make, the backup it took of one. Trusted only while the radio reports
    /// the same length (<see cref="RadioConfig.TrustedSliceTakeStamp"/>).
    /// </summary>
    /// <remarks>
    /// The fields after <see cref="RecordedSeconds"/> arrived with #999. A config
    /// written before them reads them as 0 and empty, which is honest: those
    /// recordings were never backed up, and nobody wrote down where they were made.
    /// </remarks>
    public sealed class SliceTakeStamp
    {
        public string Letter { get; set; } = "";
        /// <summary>When the recording was made. Unknown (not UTC) for one made outside this app.</summary>
        public DateTime MadeUtc { get; set; }
        public double RecordedSeconds { get; set; }
        /// <summary>The slice's frequency when the recording started, in MHz; 0 when unknown.</summary>
        public double FrequencyMHz { get; set; }
        /// <summary>The slice's mode when the recording started; empty when unknown.</summary>
        public string Mode { get; set; } = "";
        /// <summary>Where the recording came from: one of <see cref="SliceTakeSource"/>'s tokens, or empty for an older stamp.</summary>
        public string Source { get; set; } = "";
        /// <summary>The take folder holding this recording's copy on this computer, or empty.</summary>
        public string BackupTakeDirectory { get; set; } = "";
    }

    /// <summary>
    /// Where a slice recording came from (#999). Schema tokens written into the
    /// radio's config; never spoken.
    /// </summary>
    public static class SliceTakeSource
    {
        /// <summary>The operator's own recording: F11, the JJ key, Home, the Slice menu or the Audio Workshop.</summary>
        public const string F11 = "f11";
        /// <summary>A Radio recording audio check method take, from Check your audio.</summary>
        public const string AudioCheck = "audio-check";
        /// <summary>A recording this app did not make, stamped when it was backed up.</summary>
        public const string Outside = "outside";
    }

    /// <summary>
    /// A waiting "warn before a recording on the radio is overwritten" choice
    /// (#999): the setting, and the radio it is for.
    /// </summary>
    /// <param name="Warn">The setting chosen.</param>
    /// <param name="Target">The serial of the radio the choice is for (#999 N2),
    /// recorded once a save to that radio has been refused; "" when it names no
    /// radio, which is how a choice made while no radio had ever connected waits,
    /// and how one saved by a build before N2 reads. "" means the rule of round 4
    /// decides: the radio last connected, else the first radio that connects
    /// (<see cref="RadioConfig.ApplyPendingWarnBeforeSliceRecordingOverwritten"/>).</param>
    public readonly record struct PendingWarnChoice(bool Warn, string Target)
    {
        private readonly string? _target = Target?.Trim();

        /// <summary>The radio it is for, trimmed; "" for none, never null (a default value included).</summary>
        public string Target { get => _target ?? ""; init => _target = value?.Trim(); }

        /// <summary>True when the choice is for <paramref name="serial"/> by name, not by rule.</summary>
        public bool IsFor(string? serial) =>
            Target.Length > 0 && string.Equals(Target, serial?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// An app-wide place a choice can wait in across a restart, until a radio
    /// connects (#999 round 3, C5a): see
    /// <see cref="RadioConfig.PendingWarnStore"/>. <see cref="Read"/> returns null
    /// when no choice is waiting; <see cref="Write"/> with null clears it, and
    /// returns false when the value did not reach disk. The choice carries the
    /// radio it is for (#999 N2), and a store keeps the two together: a write
    /// replaces both, so a choice never lands beside another choice's radio.
    /// </summary>
    public interface IPendingChoiceStore
    {
        PendingWarnChoice? Read();
        bool Write(PendingWarnChoice? value);
    }

    /// <summary>
    /// What PC audio (radio audio through this computer) should do when this
    /// radio connects (Threads Track, 2026-08-12). Numeric values are stable
    /// for saved configs.
    /// </summary>
    public enum PcAudioOnConnectModes
    {
        /// <summary>Come back the way the operator left it. The adaptive
        /// default — but not sufficient alone, because it faithfully carries
        /// an accident forward: a session where PC audio got switched off by
        /// a hiccup would poison every session after it. The explicit modes
        /// below exist for exactly that.</summary>
        RememberLast = 0,

        /// <summary>Always turn PC audio on for this radio. Survives a bad
        /// night, which is exactly what a remote-only operator needs — over
        /// remote, PC audio is the only way to hear the radio at all.</summary>
        AlwaysOn = 1,

        /// <summary>Always leave PC audio off for this radio.</summary>
        AlwaysOff = 2,
    }

    /// <summary>
    /// What JJ Flex should do about the radio's REM ON remote-power jack when
    /// connecting to this radio (Track C, settings that stick). REM ON is
    /// radio-persistent state, so this is a queued intent: settable with no
    /// radio present, applied at the next connection. Numeric values are
    /// stable for saved configs.
    /// </summary>
    public enum RemOnOnConnectModes
    {
        /// <summary>Leave the radio's REM ON setting alone. The default.</summary>
        LeaveAlone = 0,

        /// <summary>Make sure REM ON is enabled at each connect. The setting a
        /// no-physical-access radio wants — REM ON is the only remote way back
        /// from a powered-off radio. Does nothing physically unless the RCA
        /// jack is wired to a relay.</summary>
        TurnOn = 1,

        /// <summary>Make sure REM ON is disabled at each connect.</summary>
        TurnOff = 2,
    }

    /// <summary>
    /// Whether this radio is meant to be reachable from away (Sprint 30
    /// Track A). An APP-side setting: nothing is written to the radio and
    /// nothing is asked of SmartLink — it records what the OPERATOR intends
    /// for this radio, which is the only place that answer exists.
    ///
    /// <para>It exists because a local connect used to produce a registration
    /// complaint. Not registering is a perfectly good answer for a radio that
    /// lives in the same room as the operator, and an app that keeps asking is
    /// treating a valid choice as an unfinished task. Numeric values are
    /// stable for saved configs.</para>
    ///
    /// <para><b>But the NAMES are what is saved.</b> XmlSerializer writes this
    /// enum by member name — <c>&lt;SmartLinkIntent&gt;LocalOnly&lt;/SmartLinkIntent&gt;</c>
    /// — so renaming a member orphans every stored answer with that name, and
    /// <see cref="RadioConfig.Load"/> answers the unreadable file with
    /// defaults, which asks the operator again as if they had never answered.
    /// To rename one, keep the old name on the wire with
    /// <c>[XmlEnum("OldName")]</c>. <c>SmartLinkIntentSerializationTests</c>
    /// reads a hand-built config in the old shape and fails on a rename
    /// (#352).</para>
    /// </summary>
    public enum SmartLinkIntents
    {
        /// <summary>No answer yet. The default, and the only value that lets
        /// the offer appear.</summary>
        Undecided = 0,

        /// <summary>"I only use this radio on my own network." Registration
        /// advisories stay quiet for this radio, permanently.</summary>
        LocalOnly = 1,

        /// <summary>"I want to reach this radio from away." Registration help
        /// stays on, because now it is help rather than nagging.</summary>
        WantsSmartLink = 2,
    }

    /// <summary>
    /// How the Audio Check handles transmit power (Workshop Track,
    /// 2026-08-11). Numeric values are stable for saved configs.
    /// </summary>
    public enum AudioCheckPowerModes
    {
        /// <summary>Dummy load: zero watts, no RF at all. Not offered on a
        /// radio that cannot run at zero (<see cref="RadioPowerFloor"/>), where
        /// a saved value shows as Low power at the floor and stays saved.
        /// The default —
        /// every meter the check reads (SC_MIC, SW ALC) sits upstream of
        /// the power amplifier, so the measurement is identical with no
        /// RF, and a check with a tone armed must not put a carrier on an
        /// occupied frequency. Proven at the radio 2026-08-11: a tone at
        /// -10 dBFS read -11 on SC_MIC at zero watts.</summary>
        DummyLoad = 0,

        /// <summary>Cap transmit power at <see
        /// cref="RadioConfig.AudioCheckLowPowerWatts"/> for the separate,
        /// deliberate act of confirming RF actually leaves the radio. A
        /// cap only — it never raises power and cannot override an active
        /// dummy load mode, except that a check on a radio that records
        /// nothing at zero never keys at zero
        /// (<see cref="AudioCheckPowerRule"/>).</summary>
        LowPower = 1,
    }

    /// <summary>
    /// Whose radio this is, as the OPERATOR declares it (Sprint 31 Track S,
    /// task #94, ratified 2026-08-19). Numeric values are stable for saved
    /// configs.
    ///
    /// <para><b>This cannot be derived, and the temptation to derive it is the
    /// whole reason the enum exists.</b> Registration was the obvious
    /// candidate — your radio if it is registered to your account — and it
    /// fails on the exact case that raised the question: Noel connected to
    /// Margaret's radio USING MARGARET'S ACCOUNT, so to SmartLink he WAS the
    /// owner. Registration answers who has ACCESS, and access and ownership
    /// diverge the moment anyone helps anyone else, which is most of what a
    /// tester pool does. Two more cases no inference can see: a LAN-only radio
    /// has no registration at all, and Don's 6300 lives at Tony's house —
    /// local to Tony, remote to Don, unambiguously Don's — so physical
    /// location does not settle it either. Discovery or registration may SEED
    /// a suggested answer at the moment of asking; neither may decide.</para>
    ///
    /// <para><b>It is a declaration of intent, not a security control.</b> The
    /// question "how do we stop someone marking a radio that is not theirs?"
    /// has one honest answer: we do not, and we should not try. JJ Flex is not
    /// defending against a malicious operator — it is protecting an honest one
    /// from an accident. Anyone who deliberately marks another person's radio
    /// as theirs has taken that on knowingly. Do not build enforcement on top
    /// of this; enforcement would cost every honest operator friction and buy
    /// nothing against the dishonest one.</para>
    /// </summary>
    public enum RadioOwnership
    {
        /// <summary>Not answered. The DEFAULT, and it means guest behaviour:
        /// nothing new is created on the radio without asking first. Also the
        /// only value that lets the question be raised, so a radio that has
        /// been answered — either way — is never asked about again.</summary>
        Unset = 0,

        /// <summary>"This radio is mine." JJ Flex may create radio-side state
        /// on it as ordinary housekeeping.</summary>
        Mine = 1,

        /// <summary>"This is someone else's radio." A real answer, not a
        /// deferral: the question stops being raised, and any action that
        /// would create new radio-side state says plainly why it is not
        /// offering itself. Reversible from the Radios tab in Settings — an
        /// operator who buys a friend's rig should not have to guess where the
        /// answer went.</summary>
        SomeoneElses = 2,
    }

    /// <summary>One held intent for a radio noise level the radio never reports back (Sprint 49 Track E).</summary>
    public class NoiseLevelIntent
    {
        public string EngineId { get; set; } = "";
        public int Level { get; set; }
    }

    /// <summary>
    /// Per-radio configuration, keyed by radio serial (or, for future non-Flex
    /// rigs, whatever stable identifier the backend provides). Stored at
    /// <c>{BaseConfigDir}\radios\{radioId}\config.xml</c>.
    ///
    /// <para>
    /// This is the first tenant of the serial-keyed store called for by the
    /// 2026-04-28 per-radio-config principle: settings that describe THE RADIO
    /// (how to reach it, its site's network reality) rather than the operator.
    /// Two operators of one radio share this file's meaning; one operator with
    /// two radios has two files. Operator preferences stay in the existing
    /// {opName}_*.xml files.
    /// </para>
    /// </summary>
    public class RadioConfig
    {
        /// <summary>The read error that produced these in-memory defaults, if any.
        /// A missing file is a normal first-use case and leaves this null.</summary>
        [XmlIgnore]
        public string? ReadFailure { get; private set; }

        /// <summary>Schema version for forward-compatible migrations.</summary>
        public int Version { get; set; } = 1;

        /// <summary>Echo of the radio id this file belongs to. Informational —
        /// the directory name is authoritative — but it lets a stray file
        /// identify itself.</summary>
        public string RadioId { get; set; } = "";

        /// <summary>Last known nickname as OBSERVED — the name the radio
        /// broadcasts about itself, refreshed on every sighting and connect.
        /// The operator's chosen label lives in <see cref="UserNickname"/>;
        /// this field is the observation and sightings may overwrite it
        /// freely. Display through <see cref="DisplayName"/>.</summary>
        public string Nickname { get; set; } = "";

        /// <summary>
        /// The operator's CHOSEN name for this radio, as opposed to
        /// <see cref="Nickname"/> which is what discovery observed. Set only
        /// by deliberate action (the Settings Radio Profile tab, a rename
        /// from JJ Flex) and NEVER auto-overwritten by a sighting — the same
        /// choice-versus-observation split <see cref="PreferredAccount"/> and
        /// <see cref="LastSeenViaAccount"/> already document. Empty means no
        /// choice made: display falls through to the observation. Fixes task
        /// #75, where a name set in per-radio settings was clobbered by the
        /// radio's own broadcast name at the first sighting.
        /// </summary>
        public string UserNickname { get; set; } = "";

        /// <summary>The name to SHOW for this radio: the operator's choice
        /// when one exists, otherwise the observed nickname. The operator
        /// typed theirs deliberately and recently — it wins.</summary>
        [XmlIgnore]
        public string DisplayName =>
            !string.IsNullOrWhiteSpace(UserNickname) ? UserNickname : Nickname;

        /// <summary>Connection strategy for this radio. Auto (default) follows
        /// the radio-reported flags each connect.</summary>
        [XmlIgnore]
        public RadioConnectionPreference ConnectionPreference { get => _connectionPreference.Value; set => _connectionPreference.Value = value; }

        /// <summary>The saved text of <see cref="ConnectionPreference"/>, read tolerantly (#847).</summary>
        [XmlElement("ConnectionPreference")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public string ConnectionPreferenceXml { get => _connectionPreference.Text; set => _connectionPreference.Text = value; }
        private readonly TolerantXmlEnum<RadioConnectionPreference> _connectionPreference = new(nameof(ConnectionPreference), RadioConnectionPreference.Auto);

        /// <summary>
        /// The operator's ordered chain of connection paths to try for this
        /// radio: first entry first, walk on failure, announcing each move.
        /// Empty (the default) means no preference has been recorded and the
        /// selector derives the order from live availability, local first —
        /// the historical behaviour, now an explicit default rather than an
        /// emergent one. A one-entry chain means "this path only, never fall
        /// back" — which is what makes force-remote a valid hole-punch test
        /// instrument. Persisted per radio; survives the radio moving
        /// networks, which is the point: the chain is the operator's intent,
        /// where <c>LastSeenRemote</c> is merely history.
        /// </summary>
        [XmlIgnore]
        public List<ConnectPathKind> PathChain { get => _pathChain.Values; set => _pathChain.Values = value ?? new(); }

        /// <summary>The saved text of <see cref="PathChain"/>, read tolerantly
        /// (#847): a path kind a newer build added (Connect is reserved) is kept
        /// for that build instead of failing the whole file. An array, because
        /// XmlSerializer assigns an array through its setter but fills a list
        /// in place through its getter.</summary>
        [XmlArray("PathChain")]
        [XmlArrayItem("ConnectPathKind")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public string[] PathChainXml { get => _pathChain.Texts; set => _pathChain.Texts = value; }
        private readonly TolerantXmlEnumList<ConnectPathKind> _pathChain = new(nameof(PathChain));

        /// <summary>Fixed client hole-punch port for this radio. 0 (default)
        /// means pick a fresh random port per connect, which is the recommended
        /// setting — a fixed port can clash with a stale NAT mapping. Non-zero
        /// exists for testing rigs and routers that need a pinned rule.</summary>
        public int FixedHolePunchPort { get; set; }

        /// <summary>
        /// Owner-declared waiver (Noel, 2026-08-06): allow changing the radio's
        /// SmartLink port settings from a remote connection, where the default
        /// policy demands the primary operator at the radio. The trust model:
        /// a valid SmartLink token for the radio's account is itself the
        /// owner's grant — anyone holding it was given it — so the owner of a
        /// remote-base radio (who is NEVER at it) flips this on rather than
        /// being locked out of their own rig. Default false: conservative,
        /// per-radio, the operator's choice.
        /// </summary>
        public bool AllowRemotePortChanges { get; set; }

        /// <summary>
        /// Owner-declared waiver: allow firmware updates without the
        /// at-the-radio presence challenge. Firmware always travels the local
        /// network, so "remote" here means a VPN path (Tailscale) that makes a
        /// distant operator look local. Stored now; enforced when the firmware
        /// presence challenge (PresenceLevel.ActiveChallenge) ships — that
        /// implementation MUST honor this waiver or remote-base owners can
        /// never update firmware at all. Default false.
        /// </summary>
        public bool AllowRemoteFirmwareUpdates { get; set; }

        /// <summary>
        /// "This radio is operated remotely; I cannot reach its front panel"
        /// (Track C, 2026-08-16). Geography, not networking: deliberately NOT
        /// derived from the connection path, because the failure modes are
        /// asymmetric — wrongly inferring "local" suppresses a warning that
        /// would have saved you, wrongly inferring "remote" merely shows a
        /// prompt you did not need. A safety gate opens because the operator
        /// said so. Consumers: advice text must never offer "power cycle it"
        /// for a flagged radio, firmware-update warnings sharpen, and REM ON
        /// stops being optional.
        /// </summary>
        public bool NoPhysicalAccess { get; set; }

        /// <summary>
        /// True once the operator has explicitly answered the no-physical-
        /// access question for this radio. While false, the UI may pre-populate
        /// the checkbox from the connection-path guess (and say it did), but
        /// nothing treats the guess as a decision.
        /// </summary>
        public bool NoPhysicalAccessDecided { get; set; }

        /// <summary>
        /// Queued intent for the radio's REM ON remote-power jack, applied at
        /// each connection to this radio (Track C). Default LeaveAlone: a
        /// config written before this shipped changes nothing.
        /// </summary>
        [XmlIgnore]
        public RemOnOnConnectModes RemOnOnConnect { get => _remOnOnConnect.Value; set => _remOnOnConnect.Value = value; }

        /// <summary>The saved text of <see cref="RemOnOnConnect"/>, read tolerantly (#847).</summary>
        [XmlElement("RemOnOnConnect")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public string RemOnOnConnectXml { get => _remOnOnConnect.Text; set => _remOnOnConnect.Text = value; }
        private readonly TolerantXmlEnum<RemOnOnConnectModes> _remOnOnConnect = new(nameof(RemOnOnConnect), RemOnOnConnectModes.LeaveAlone);

        /// <summary>
        /// Whether the operator wants this radio reachable from away (Sprint
        /// 30 Track A). App-side and per-radio: one operator can have a shack
        /// rig they will never register and a remote-base rig they must.
        ///
        /// <para>Default Undecided, so a config written before this shipped
        /// behaves exactly as it did — the offer appears once and the answer
        /// sticks from then on. LocalOnly is a real answer, not a deferral:
        /// nothing about SmartLink registration is raised for this radio
        /// again, on any connect, on any run.</para>
        /// </summary>
        [XmlIgnore]
        public SmartLinkIntents SmartLinkIntent { get => _smartLinkIntent.Value; set => _smartLinkIntent.Value = value; }

        /// <summary>The saved text of <see cref="SmartLinkIntent"/>, read tolerantly (#847).</summary>
        [XmlElement("SmartLinkIntent")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public string SmartLinkIntentXml { get => _smartLinkIntent.Text; set => _smartLinkIntent.Text = value; }
        private readonly TolerantXmlEnum<SmartLinkIntents> _smartLinkIntent = new(nameof(SmartLinkIntent), SmartLinkIntents.Undecided);

        // ---------------------------------------------------------------
        // Roster display metadata (queue-burn Track E, 2026-08-07).
        // APPEND-ONLY: these fields exist so the radio selector can present
        // every radio this install has ever seen, whether or not it is
        // discoverable right now. They describe how the radio PRESENTS in a
        // list, never how it is reached — the reachability fields above are a
        // separate concern and must not be folded in here.
        //
        // Absent elements deserialize to their defaults, so a config.xml
        // written before this shipped loads unchanged.
        // ---------------------------------------------------------------

        /// <summary>Last known model string ("FLEX-8600"), refreshed whenever the
        /// radio is seen. Lets an offline row read as a radio rather than a
        /// serial number.</summary>
        public string Model { get; set; } = "";

        /// <summary>User-marked favorite. Favorites sort to the top of the
        /// selector's list. Purely a display preference — it changes no
        /// connection behaviour.</summary>
        public bool IsFavorite { get; set; }

        /// <summary>
        /// The operator asked for this radio to be taken off the list, while
        /// keeping everything configured for it (task #98, the safe scope).
        ///
        /// <para>A flag rather than a deletion, because the whole point of the
        /// safe scope is that the settings survive — and deleting the profile
        /// to hide the row would be the destructive scope wearing the safe
        /// scope's label.</para>
        ///
        /// <para><b>A live sighting clears it.</b> A radio that answers is
        /// real, and a hidden reachable radio is an operator locked out of
        /// their own rig with no explanation anywhere. That is not a
        /// concession, it is the stated behaviour: hiding an ONLINE radio is
        /// nearly a no-op, and the removal UI must not promise otherwise.
        /// Where it earns its keep is the junk roster entry that will never
        /// answer again — which is exactly the case that had no escape but
        /// hand-editing AppData, something a blind operator must never be
        /// asked to do.</para>
        /// </summary>
        public bool HiddenFromList { get; set; }

        /// <summary>When this radio was last seen by discovery (UTC).
        /// <see cref="DateTime.MinValue"/> means "never seen since this field
        /// shipped" and is announced as "last seen unknown", never as 1 AD.</summary>
        public DateTime LastSeenUtc { get; set; }

        /// <summary>True when the last sighting arrived over SmartLink rather
        /// than local discovery. Drives the offline row's "remote via
        /// SmartLink" versus "local network" wording.</summary>
        public bool LastSeenRemote { get; set; }

        /// <summary>SmartLink account (email) that last listed this radio, or
        /// empty for a LAN-only sighting. Answers "which account do I sign in
        /// as to see this radio again?" — the question an offline remote row
        /// otherwise leaves dangling.</summary>
        public string LastSeenViaAccount { get; set; } = "";

        /// <summary>
        /// The operator's CHOICE of SmartLink account for this radio, as
        /// opposed to <see cref="LastSeenViaAccount"/> which is an
        /// observation. Set only by deliberate action (the row's context menu,
        /// the account manager's associations view) and NEVER auto-overwritten
        /// by a sighting — conflating the two lets an incidental listing
        /// destroy a deliberate decision with no event anyone could hear.
        /// Empty means automatic: resolution falls through to the observation,
        /// then to the preferred-account-for-new-connections. Exists for the
        /// radio reachable by TWO accounts (a club rig), where no heuristic
        /// can choose and last-seen-wins would flip-flop.
        /// </summary>
        public string PreferredAccount { get; set; } = "";

        /// <summary>
        /// Audio Check listen method for this radio (2026-08-07 Audio
        /// Workshop). Per-radio because the right answer follows the radio's
        /// situation (a remote rig wants record-and-play, a local one is fine
        /// on monitor). Conservative default: Monitor.
        /// </summary>
        [XmlIgnore]
        public AudioCheckListenMethods AudioCheckListenMethod { get => _audioCheckListenMethod.Value; set => _audioCheckListenMethod.Value = value; }

        /// <summary>The saved text of <see cref="AudioCheckListenMethod"/>, read tolerantly (#847).</summary>
        [XmlElement("AudioCheckListenMethod")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public string AudioCheckListenMethodXml { get => _audioCheckListenMethod.Text; set => _audioCheckListenMethod.Text = value; }
        private readonly TolerantXmlEnum<AudioCheckListenMethods> _audioCheckListenMethod = new(nameof(AudioCheckListenMethod), AudioCheckListenMethods.Monitor);

        /// <summary>
        /// True once the operator has chosen a listen method for this radio
        /// (#835). Lets Check your audio tell a chosen Monitor from the file's
        /// default, so a SmartLink connection can start on its own default,
        /// Record and play back (ruled 2026-10-22 08:08). Files written before
        /// this existed read false; <see cref="AudioCheckMethods.WasChosen"/>
        /// still treats any saved method other than Monitor as chosen.
        /// </summary>
        public bool AudioCheckListenMethodChosen { get; set; }

        /// <summary>App-made slice take times. A time is usable only while the radio
        /// reports the same recorded duration; another client can replace a take.</summary>
        public List<SliceTakeStamp> SliceTakeStamps { get; set; } = new();

        /// <summary>
        /// The operator's intended level for each radio noise level the radio
        /// never reports back (Legacy NR, Spectral NR, NR Filter, Legacy
        /// Auto-Notch), by catalog engine id (Sprint 49 Track E; ruled by Noel
        /// 2026-11-07, question 16). JJ Flexible writes each on connect and
        /// when the slice changes, because it cannot otherwise make a level it
        /// cannot read true. An engine with no entry has never been set, and
        /// nothing is written for it, so a radio nobody touched keeps what it
        /// had. Per radio by serial, never per profile.
        /// </summary>
        public List<NoiseLevelIntent> NoiseLevelIntents { get; set; } = new();

        /// <summary>The intended level for one engine on a radio, or null when never set. Never throws.</summary>
        public static int? NoiseLevelIntentOf(string radioId, string engineId)
        {
            if (string.IsNullOrEmpty(radioId)) return null;
            try
            {
                return LoadForRadio(radioId).NoiseLevelIntents?
                    .LastOrDefault(i => string.Equals(i.EngineId, engineId, StringComparison.Ordinal))?.Level;
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("RadioConfig.NoiseLevelIntentOf: " + ex.Message, System.Diagnostics.TraceLevel.Warning);
                return null;
            }
        }

        /// <summary>Record the operator's intended level for one engine on a radio. Skips the write when unchanged. Never throws.</summary>
        public static bool RecordNoiseLevelIntent(string radioId, string engineId, int level)
        {
            if (string.IsNullOrEmpty(radioId) || string.IsNullOrEmpty(engineId)) return false;
            try
            {
                return Update(radioId, cfg =>
                {
                    cfg.NoiseLevelIntents ??= new();
                    var existing = cfg.NoiseLevelIntents.FirstOrDefault(i => string.Equals(i.EngineId, engineId, StringComparison.Ordinal));
                    if (existing != null && existing.Level == level) return false;
                    if (existing == null) cfg.NoiseLevelIntents.Add(new NoiseLevelIntent { EngineId = engineId, Level = level });
                    else existing.Level = level;
                    return true;
                });
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("RadioConfig.RecordNoiseLevelIntent: " + ex.Message, System.Diagnostics.TraceLevel.Warning);
                return false;
            }
        }

        public DateTime? TrustedSliceTakeTime(string letter, double? radioSeconds)
        {
            var stamp = TrustedSliceTakeStamp(letter, radioSeconds);
            return stamp != null && stamp.MadeUtc.Kind == DateTimeKind.Utc ? stamp.MadeUtc : null;
        }

        /// <summary>How close the radio's reported length must be to a stamp's for the stamp to describe it.</summary>
        public const double SliceTakeLengthTolerance = 0.1;

        /// <summary>
        /// The stamp for this slice letter, only while the radio reports the same
        /// recorded length (within <see cref="SliceTakeLengthTolerance"/>). Another
        /// client, or a Radio recording audio check, can replace the recording; the
        /// length then differs and the stamp no longer describes what the radio holds.
        /// </summary>
        public SliceTakeStamp? TrustedSliceTakeStamp(string letter, double? radioSeconds)
        {
            if (radioSeconds is not double seconds || !double.IsFinite(seconds) || seconds <= 0)
                return null;
            var stamp = SliceTakeStamps?.LastOrDefault(s =>
                string.Equals(s.Letter, letter, StringComparison.OrdinalIgnoreCase));
            return stamp != null && double.IsFinite(stamp.RecordedSeconds) && stamp.RecordedSeconds > 0
                && Math.Abs(stamp.RecordedSeconds - seconds) <= SliceTakeLengthTolerance ? stamp : null;
        }

        /// <summary>
        /// Save the stamp of a take this app just made in a slice's buffer,
        /// replacing whatever that letter held: a new recording is a new
        /// recording, and any backup of the old one no longer describes it.
        /// </summary>
        public static bool RecordSliceTake(string radioId, string letter, double seconds, DateTime madeUtc,
            double frequencyMHz = 0, string mode = "", string source = "")
        {
            if (string.IsNullOrWhiteSpace(letter) || !double.IsFinite(seconds) || seconds <= 0 ||
                madeUtc.Kind != DateTimeKind.Utc) return false;
            return Update(radioId, cfg =>
            {
                cfg.SliceTakeStamps ??= new List<SliceTakeStamp>();
                cfg.SliceTakeStamps.RemoveAll(s => string.Equals(s.Letter, letter, StringComparison.OrdinalIgnoreCase));
                cfg.SliceTakeStamps.Add(new SliceTakeStamp
                {
                    Letter = letter.ToUpperInvariant(), RecordedSeconds = seconds, MadeUtc = madeUtc,
                    FrequencyMHz = double.IsFinite(frequencyMHz) && frequencyMHz > 0 ? frequencyMHz : 0,
                    Mode = mode ?? "", Source = source ?? "",
                });
            });
        }

        /// <summary>
        /// "Warn before a recording on the radio is overwritten" (#999): F11,
        /// and anything else that starts a slice recording, asks first when the
        /// slice already holds one. On by default and saved per radio; the
        /// warning's "don't show this again" box turns this same setting off.
        /// A config written before it reads on.
        /// </summary>
        public bool WarnBeforeSliceRecordingOverwritten { get; set; } = true;

        /// <summary>Save <see cref="WarnBeforeSliceRecordingOverwritten"/> for this radio, changing nothing else.</summary>
        public static bool RecordWarnBeforeSliceRecordingOverwritten(string radioId, bool warn) =>
            Update(radioId, cfg => { cfg.WarnBeforeSliceRecordingOverwritten = warn; });

        private static readonly object PendingWarnGate = new();
        private static PendingWarnChoice? _pendingWarnChoice;

        /// <summary>
        /// Where a pending choice (<see cref="PendingWarnChoiceWaiting"/>)
        /// is kept across a restart (#999 round 3, ruled C5a by Noel 2026-11-08).
        /// Wired once at startup to the app-wide audio settings,
        /// <c>audioConfig.xml</c> under <see cref="AppDataRoot"/>, which already
        /// holds the other Recorder settings; this project cannot reach that type,
        /// hence the seam. Null where nothing wired it (most tests): the choice then
        /// lives only as long as the program, as it did before round 3.
        /// </summary>
        public static IPendingChoiceStore? PendingWarnStore
        {
            get { lock (PendingWarnGate) return _pendingWarnStore; }
            set { lock (PendingWarnGate) { _pendingWarnStore = value; _pendingWarnUnsaved = false; } }
        }
        private static IPendingChoiceStore? _pendingWarnStore;

        /// <summary>
        /// True while the in-memory choice is one the store refused to write (a
        /// locked or read-only file). The getter then answers from memory, not
        /// from the disk it could not change, and tries the write again, so
        /// neither a new choice nor a clear is lost for this run (Codex's check of
        /// round 3, N1).
        /// </summary>
        private static bool _pendingWarnUnsaved;

        /// <summary>
        /// The overwrite warning's setting, chosen in Settings when no radio had
        /// EVER connected (#999: settings are intents, queued and applied), without
        /// the radio it is for. Reads <see cref="PendingWarnChoiceWaiting"/>'s
        /// setting; setting a value makes a choice that names no radio, which is
        /// what Settings makes when no radio has ever connected, and null clears
        /// the choice.
        /// </summary>
        public static bool? PendingWarnBeforeSliceRecordingOverwritten
        {
            get => PendingWarnChoiceWaiting?.Warn;
            set => PendingWarnChoiceWaiting = value is bool warn ? new PendingWarnChoice(warn, "") : null;
        }

        /// <summary>
        /// The waiting overwrite-warning choice and the radio it is for; null when
        /// none waits. Held until a radio ACTUALLY CONNECTS, then saved by
        /// <see cref="ApplyPendingWarnBeforeSliceRecordingOverwritten"/> and cleared.
        /// A radio that was only discovered never receives it.
        /// </summary>
        /// <remarks>
        /// <para><b>Who it is for (#999 round 4, ruled C2 and C3 by Noel
        /// 2026-11-09).</b> Once any radio has connected, Settings no longer makes
        /// a waiting choice: with nothing connected it names the radio last
        /// connected (<see cref="KnownRadioRoster.LastConnectedSerial"/>) and saves
        /// an edit to that radio's own config. So a choice waits for "the first
        /// radio that connects" only when none ever had. One that is found waiting
        /// beside a last-connected radio, naming no radio (left by an older build),
        /// belongs to that radio: Settings shows it against that radio and saves
        /// it there on OK or Apply, and a connect hands it there
        /// (<see cref="ApplyPendingWarnBeforeSliceRecordingOverwritten"/>).</para>
        /// <para><b>The radio is recorded with it (#999 N2, Codex's check of round
        /// 4).</b> When a connect cannot save the choice to the radio it belongs to
        /// (that radio's config locked), the choice keeps waiting AND records that
        /// radio's serial in <see cref="PendingWarnChoice.Target"/>. Every later
        /// door, a connect, the F11 gate's retry or Settings, saves it there and
        /// nowhere else. Without the record, the connect that failed is itself
        /// recorded as the radio last connected, and the next connect handed the
        /// choice to it.</para>
        /// <para>With <see cref="PendingWarnStore"/> wired, the store is the truth: every
        /// read reads it and every change writes it, so a restart keeps the choice
        /// and a second instance sees one the first has already spent. A store
        /// that cannot be read reads as no choice, which leaves every radio on
        /// its own setting; one that cannot be written keeps the change in memory
        /// for this run and says so in the trace.</para>
        /// </remarks>
        public static PendingWarnChoice? PendingWarnChoiceWaiting
        {
            get
            {
                lock (PendingWarnGate)
                {
                    if (_pendingWarnStore == null) return _pendingWarnChoice;
                    if (_pendingWarnUnsaved)
                    {
                        // The disk still holds what the store refused to replace:
                        // memory is the truth for this run. Try the write again.
                        if (TryWritePendingWarn(_pendingWarnChoice)) _pendingWarnUnsaved = false;
                        return _pendingWarnChoice;
                    }
                    try { return _pendingWarnChoice = _pendingWarnStore.Read(); }
                    catch (Exception ex)
                    {
                        Tracing.TraceLine("RadioConfig: the pending overwrite-warning choice could not be read: " + ex.Message,
                            System.Diagnostics.TraceLevel.Warning);
                        return null;
                    }
                }
            }
            set
            {
                lock (PendingWarnGate)
                {
                    _pendingWarnChoice = value;
                    if (_pendingWarnStore == null) return;
                    _pendingWarnUnsaved = !TryWritePendingWarn(value);
                    if (_pendingWarnUnsaved)
                        Tracing.TraceLine(value == null
                            ? "RadioConfig: the spent overwrite-warning choice could not be cleared on disk. It is cleared for this run; the clear is retried at each read, and until one works a restart would find the old choice waiting again."
                            : "RadioConfig: the overwrite-warning choice (" + Describe(value.Value) + ") could not be saved. It holds for this run; the save is retried at each read, and until one works a restart would not find it.",
                            System.Diagnostics.TraceLevel.Warning);
                }
            }
        }

        private static string Describe(PendingWarnChoice choice) =>
            choice.Warn + (choice.Target.Length > 0 ? ", for " + choice.Target : "");

        /// <summary>Write through the store; false when it refused or threw. Call under <see cref="PendingWarnGate"/>.</summary>
        private static bool TryWritePendingWarn(PendingWarnChoice? value)
        {
            try { return _pendingWarnStore?.Write(value) == true; }
            catch (Exception ex)
            {
                Tracing.TraceLine("RadioConfig: the pending overwrite-warning choice could not be written: " + ex.Message,
                    System.Diagnostics.TraceLevel.Warning);
                return false;
            }
        }

        /// <summary>
        /// The radio a waiting choice is saved to: the radio it names
        /// (<see cref="PendingWarnChoice.Target"/>); else, naming none, the radio
        /// last connected before this connect; else, with none ever connected, the
        /// radio connecting now (#999 round 4 and N2).
        /// </summary>
        public static string PendingWarnRadioFor(PendingWarnChoice choice, string connectedId, string lastConnectedBefore) =>
            choice.Target.Length > 0 ? choice.Target
            : !string.IsNullOrWhiteSpace(lastConnectedBefore) ? lastConnectedBefore.Trim()
            : connectedId?.Trim() ?? "";

        /// <summary>
        /// A radio has connected: save a waiting choice to the radio it waits for,
        /// once, and clear it. True when one was saved.
        /// </summary>
        /// <param name="connectedId">The radio that has connected. Call ONLY with a
        /// connected radio: the connect itself (<c>FlexBase</c>, once it has
        /// worked) and the overwrite gate's facts. Never for one that was only
        /// discovered.</param>
        /// <param name="lastConnectedBefore">The radio this program last connected
        /// to BEFORE this connect (<see cref="KnownRadioRoster.LastConnectedSerial"/>,
        /// read before the connect is recorded); "" when no radio ever had.</param>
        /// <remarks>
        /// <para>Ruled C2 and C3 by Noel 2026-11-09 (#999 round 4): a waiting choice
        /// belongs to the radio last connected, and to "the first radio that
        /// connects" only when no radio ever had. So it goes to
        /// <paramref name="connectedId"/> when there was no earlier radio or it was
        /// this one. When an earlier radio was a DIFFERENT one, it goes to THAT
        /// radio's own config, where it takes effect when that radio connects, and
        /// the radio connecting now is untouched.</para>
        /// <para><b>A refused save pins the radio (#999 N2).</b> When that radio's
        /// config cannot be saved (locked), the choice keeps waiting with that
        /// radio's serial recorded beside it, because this connect is about to be
        /// recorded as the radio last connected and the rule above would then
        /// name the wrong radio. A choice that already names its radio goes there
        /// whichever radio connects and whatever was last connected
        /// (<see cref="PendingWarnRadioFor"/>).</para>
        /// </remarks>
        public static bool ApplyPendingWarnBeforeSliceRecordingOverwritten(string connectedId, string lastConnectedBefore)
        {
            if (string.IsNullOrWhiteSpace(connectedId)) return false;
            lock (PendingWarnGate)
            {
                // One lock across read, apply and clear, so two doors cannot both
                // spend the same choice.
                if (PendingWarnChoiceWaiting is not PendingWarnChoice pending) return false;
                string radioId = PendingWarnRadioFor(pending, connectedId, lastConnectedBefore);
                if (!RecordWarnBeforeSliceRecordingOverwritten(radioId, pending.Warn))
                {
                    // Keep it waiting, for THIS radio from now on. A malformed id
                    // is never recorded: no save to it could ever work.
                    if (pending.Target.Length == 0 && IsWellFormedRadioId(radioId))
                    {
                        PendingWarnChoiceWaiting = pending with { Target = radioId };
                        Tracing.TraceLine("RadioConfig: the waiting overwrite-warning choice (" + pending.Warn
                            + ") could not be saved to " + radioId + ". It keeps waiting, for " + radioId + " only.",
                            System.Diagnostics.TraceLevel.Warning);
                    }
                    return false;
                }
                PendingWarnChoiceWaiting = null;
                Tracing.TraceLine("RadioConfig: the waiting overwrite-warning choice (" + pending.Warn + ") is now "
                    + radioId + "'s" + (string.Equals(radioId, connectedId.Trim(), StringComparison.OrdinalIgnoreCase)
                        ? "." : (pending.Target.Length > 0 ? ", the radio it was for; " : ", the radio last connected; ")
                            + connectedId + ", connecting now, is untouched."),
                    System.Diagnostics.TraceLevel.Info);
                return true;
            }
        }

        /// <summary>
        /// A take on this computer now holds a copy of the recording in this
        /// slice's buffer (#999). When the stamp still describes that recording
        /// (the radio reports its length), the take folder is written into it.
        /// When there is no such stamp, the recording was not made by this app,
        /// or was replaced since: a new stamp says so (source
        /// <see cref="SliceTakeSource.Outside"/>, the length the radio reports, no
        /// time), so the backed-up test can pass for it afterwards (ruled S1).
        /// </summary>
        public static bool RecordSliceTakeBackup(string radioId, string letter, double radioSeconds, string takeDirectory)
        {
            if (string.IsNullOrWhiteSpace(letter) || !double.IsFinite(radioSeconds) || radioSeconds <= 0 ||
                string.IsNullOrWhiteSpace(takeDirectory)) return false;
            return Update(radioId, cfg =>
            {
                cfg.SliceTakeStamps ??= new List<SliceTakeStamp>();
                var stamp = cfg.TrustedSliceTakeStamp(letter, radioSeconds);
                if (stamp == null)
                {
                    cfg.SliceTakeStamps.RemoveAll(s => string.Equals(s.Letter, letter, StringComparison.OrdinalIgnoreCase));
                    stamp = new SliceTakeStamp
                    {
                        Letter = letter.ToUpperInvariant(), RecordedSeconds = radioSeconds,
                        Source = SliceTakeSource.Outside,
                    };
                    cfg.SliceTakeStamps.Add(stamp);
                }
                stamp.BackupTakeDirectory = takeDirectory;
            });
        }

        /// <summary>
        /// SUPERSEDED by <see cref="AudioCheckPowerMode"/> (Workshop Track,
        /// 2026-08-11). Retained so configs written before the change still
        /// round-trip; no longer read by the Audio Check. The old meaning:
        /// cap RF power at a hardwired 10 watts while keyed.
        /// </summary>
        public bool AudioCheckLowPower { get; set; } = true;

        /// <summary>
        /// How the Audio Check handles transmit power for this radio.
        /// Default is dummy load — an audio check does not need RF at all
        /// (the meters it reads sit upstream of the power amplifier), and
        /// with a test tone armed a transmitting check puts a steady
        /// carrier on whatever frequency the operator is tuned to.
        /// Low power exists for the separate, deliberate act of confirming
        /// RF actually leaves the radio.
        /// </summary>
        [XmlIgnore]
        public AudioCheckPowerModes AudioCheckPowerMode { get => _audioCheckPowerMode.Value; set => _audioCheckPowerMode.Value = value; }

        /// <summary>The saved text of <see cref="AudioCheckPowerMode"/>, read tolerantly (#847).</summary>
        [XmlElement("AudioCheckPowerMode")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public string AudioCheckPowerModeXml { get => _audioCheckPowerMode.Text; set => _audioCheckPowerMode.Text = value; }
        private readonly TolerantXmlEnum<AudioCheckPowerModes> _audioCheckPowerMode = new(nameof(AudioCheckPowerMode), AudioCheckPowerModes.DummyLoad);

        /// <summary>
        /// The power cap, in watts, used when <see cref="AudioCheckPowerMode"/>
        /// is LowPower (Noel: "a low power output with a combo you can change
        /// so I can change it to 1 if I need to"). A cap: the check drops to
        /// this value when current power exceeds it and never raises power.
        /// Default 10, matching the old hardwired behaviour.
        /// </summary>
        public int AudioCheckLowPowerWatts { get; set; } = 10;

        /// <summary>
        /// The most power, in watts of this radio's own output, the app lets it
        /// transmit on a 60 m channel while the 60 m rules box is on
        /// (<see cref="PowerCeiling"/>). Null means no cap on the channels.
        /// Default 100: Part 97's 100 W ERP for a dipole with no amplifier
        /// (97.313(i)), where output and ERP are the same number; ruled by Noel
        /// 2026-12-12 as the recommendation every radio starts with, which the
        /// operator may change. Per radio, because it describes the station's
        /// antenna, not the person.
        /// </summary>
        public int? SixtyMeterChannelCapWatts { get; set; } = PowerCeilingFigures.Part97ChannelCeilingWatts;

        /// <summary>
        /// The same for the 60 m segment (5351.5 to 5366.5 kHz). Null means no
        /// cap in the segment. Default 9: Part 97's 9.15 W ERP for a dipole with
        /// no amplifier, rounded down.
        /// </summary>
        public int? SixtyMeterSegmentCapWatts { get; set; } = PowerCeilingFigures.Part97SegmentCeilingWatts;

        /// <summary>
        /// Whether the Hear Yourself comparison box, "Tell me how my sound
        /// changed compared to my last take", starts ticked for this radio
        /// (listen-back round 14; Noel, 2026-10-21: "I'd have it remember its
        /// setting yes"). Per radio, beside the other Audio Check choices,
        /// because the comparison only ever runs after an off-air take, and
        /// whether a radio can make one is a fact about the radio (two
        /// receiver sections, a transverter port, reached over the LAN), not
        /// about the operator. Default off: a comparison nobody asked for is
        /// speech nobody asked for. Deliberately NOT the same store as "Test
        /// tone instead of microphone", which is never remembered, so a tone
        /// is never sent in place of a voice by surprise.
        /// </summary>
        public bool AudioCheckCompareWithLastTake { get; set; }

        /// <summary>
        /// "Save each playback as a take" (Unified takes, round two): Radio
        /// recording and Looped back save what the radio plays back to this
        /// computer as a take, muting the other audible slices while it plays
        /// and putting them back. Per radio, as the design and every other
        /// check setting are.
        /// </summary>
        /// <remarks>
        /// <para><b>On by default, for every radio, once (#999, ruled by Noel
        /// 2026-11-08: "Turn on everywhere").</b> It was off until then, on the
        /// reasoning that muting the other slices changes what the operator hears.
        /// The bench of 2026-11-08 measured that the radio itself already
        /// silences the other slices while a slice plays its recording
        /// (<c>for-claude/2026-11-08-999-bench-report.md</c>, all six trials), so
        /// saving the playback changes nothing the operator hears.</para>
        /// <para><b>Why the element is renamed.</b> Earlier builds wrote
        /// <c>&lt;AudioCheckSavePlaybackTakes&gt;</c>, and almost always as false,
        /// because false was the default and every save writes every field. Read
        /// under that name, nearly every existing radio would keep it off. So the
        /// value now lives under <see cref="SavePlaybackTakesElement"/>, and the
        /// old element is simply not read: this class's XmlSerializer has no
        /// UnknownElement or UnknownNode handler, so an element it does not know
        /// is skipped without a read failure (pinned by
        /// <c>UnifiedTakesSettingTests</c>). A file holding only the old element
        /// therefore reads the initializer, true, and the next save writes the new
        /// element. From then on the operator's own choice is what the file holds:
        /// turned off under the new element, it stays off.</para>
        /// </remarks>
        [XmlElement(SavePlaybackTakesElement)]
        public bool AudioCheckSavePlaybackTakes { get; set; } = true;

        /// <summary>
        /// The element <see cref="AudioCheckSavePlaybackTakes"/> is saved under
        /// since it turned on for everyone (#999). Never the old name,
        /// <c>AudioCheckSavePlaybackTakes</c>; see that property's remarks.
        /// </summary>
        internal const string SavePlaybackTakesElement = "AudioCheckSavePlaybackTakesV2";

        // ---------------------------------------------------------------
        // PC audio on connect (Threads Track, 2026-08-12). Before this, PC
        // audio state was persisted nowhere: every connect started with it
        // off (remote connects auto-on), so an operator whose radio is only
        // reachable remotely re-enabled it every single session. Per-radio
        // because the right answer follows the radio's situation, and NOT
        // gated on the connection being remote — a local operator who
        // always listens through the PC gets the same memory.
        // ---------------------------------------------------------------

        /// <summary>
        /// What PC audio should do when this radio connects. Default is
        /// RememberLast; connect-time application announces what it did
        /// rather than silently flipping a switch.
        /// </summary>
        [XmlIgnore]
        public PcAudioOnConnectModes PcAudioOnConnect { get => _pcAudioOnConnect.Value; set => _pcAudioOnConnect.Value = value; }

        /// <summary>The saved text of <see cref="PcAudioOnConnect"/>, read tolerantly (#847).</summary>
        [XmlElement("PcAudioOnConnect")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public string PcAudioOnConnectXml { get => _pcAudioOnConnect.Text; set => _pcAudioOnConnect.Text = value; }
        private readonly TolerantXmlEnum<PcAudioOnConnectModes> _pcAudioOnConnect = new(nameof(PcAudioOnConnect), PcAudioOnConnectModes.RememberLast);

        /// <summary>
        /// True once <see cref="PcAudioLastOn"/> has ever been recorded.
        /// While false, RememberLast expresses no opinion and connect keeps
        /// its historical behaviour (remote connects turn PC audio on,
        /// local connects leave it off) — so a config written before this
        /// shipped changes nothing.
        /// </summary>
        public bool PcAudioLastStateKnown { get; set; }

        /// <summary>
        /// The operator's last deliberate PC audio choice for this radio.
        /// Recorded at the USER toggle surfaces (menu, Settings, hotkey),
        /// never from internal flips — disconnect turns PC audio off
        /// mechanically and a failed start turns it off in error, and
        /// neither is a choice worth remembering.
        /// </summary>
        public bool PcAudioLastOn { get; set; }

        /// <summary>
        /// What connect should set PC audio to, or null for "no opinion,
        /// keep the historical behaviour".
        /// </summary>
        [XmlIgnore]
        public bool? DesiredPcAudioOnConnect => PcAudioOnConnect switch
        {
            PcAudioOnConnectModes.AlwaysOn => true,
            PcAudioOnConnectModes.AlwaysOff => false,
            _ => PcAudioLastStateKnown ? PcAudioLastOn : (bool?)null,
        };

        /// <summary>
        /// Record a deliberate user PC-audio toggle for RememberLast. Call
        /// from the user-facing toggle surfaces with the state the USER asked
        /// for (intent, not outcome): if turning on failed tonight because a
        /// device was missing, the wish to have it on is still the thing
        /// worth carrying to the next session. No-ops on an unknown radio id
        /// and skips the disk write when nothing changed.
        /// </summary>
        public static void RecordPcAudioUserChoice(string radioId, bool on) =>
            TryRecordPcAudioUserChoice(radioId, on);

        /// <summary>
        /// <see cref="RecordPcAudioUserChoice"/>, saying whether it was saved (#694
        /// repair round 1): true when the file holds the choice, already or now;
        /// false when nothing was written, for an empty id or a refused save. The
        /// Settings dialog needs the answer, because only a choice that was saved
        /// may replace an edit pending on its Per-radio settings tab.
        /// </summary>
        public static bool TryRecordPcAudioUserChoice(string radioId, bool on)
        {
            if (string.IsNullOrEmpty(radioId)) return false;
            return Update(radioId, cfg => {
                if (cfg.PcAudioLastStateKnown && cfg.PcAudioLastOn == on) return false;
                cfg.PcAudioLastStateKnown = true;
                cfg.PcAudioLastOn = on;
                return true;
            });
        }

        // Private since the #847 repair, round two: it assigns every value it
        // is given, which is how the Workshop saved displayed fallbacks over
        // real values. RecordAudioCheckPref is the entry point.
        private static bool RecordAudioCheckPrefs(string radioId,
            AudioCheckListenMethods? method, AudioCheckPowerModes? power, int? watts,
            bool? compareWithLastTake = null, bool? savePlaybackTakes = null)
        {
            return Update(radioId, cfg => {
                if (savePlaybackTakes.HasValue) cfg.AudioCheckSavePlaybackTakes = savePlaybackTakes.Value;
                if (method.HasValue)
                {
                    cfg.AudioCheckListenMethod = method.Value;
                    cfg.AudioCheckListenMethodChosen = true;
                }
                if (power.HasValue) cfg.AudioCheckPowerMode = power.Value;
                if (watts.HasValue) cfg.AudioCheckLowPowerWatts = watts.Value;
                if (compareWithLastTake.HasValue)
                    cfg.AudioCheckCompareWithLastTake = compareWithLastTake.Value;
            });
        }

        /// <summary>
        /// Save the ONE Audio Check preference the operator just edited, from
        /// the values the Audio Workshop is showing, and leave the others as
        /// the file holds them.
        /// </summary>
        /// <remarks>
        /// #847 repair, found by the Codex check. The Workshop used to pass
        /// every displayed value on every change, so toggling only "Compare
        /// with previous take" saved the DISPLAYED listen method over the one
        /// in the file. When that file came from a newer build holding a
        /// listen method this build does not know (Loopback), the Workshop
        /// displays its fallback, Monitor, and the neighbouring change would
        /// have overwritten Loopback with Monitor. An edit of the listen
        /// method itself is a decision, and still replaces it.
        /// </remarks>
        public static bool RecordAudioCheckPref(string radioId, AudioCheckPref edited,
            AudioCheckListenMethods shownMethod, AudioCheckPowerModes shownPower,
            int shownWatts, bool shownCompare, bool shownSavePlaybackTakes = false) => edited switch
        {
            AudioCheckPref.ListenMethod => RecordAudioCheckPrefs(radioId, shownMethod, null, null),
            AudioCheckPref.PowerMode => RecordAudioCheckPrefs(radioId, null, shownPower, null),
            AudioCheckPref.LowPowerWatts => RecordAudioCheckPrefs(radioId, null, null, shownWatts),
            AudioCheckPref.CompareWithLastTake => RecordAudioCheckPrefs(radioId, null, null, null, shownCompare),
            AudioCheckPref.SavePlaybackTakes => RecordAudioCheckPrefs(radioId, null, null, null, null, shownSavePlaybackTakes),
            _ => throw new ArgumentOutOfRangeException(nameof(edited), edited, null),
        };

        public static bool RecordPcAudioOnConnect(string radioId, PcAudioOnConnectModes mode) =>
            Update(radioId, cfg => { cfg.PcAudioOnConnect = mode; });

        // ---------------------------------------------------------------
        // Where the operator left this radio (Sprint 35 Track I, #226).
        //
        // Every conventional transceiver comes back on the frequency it was
        // switched off on. A Flex driven through a client does not: it
        // replays its global profile on connect, so the operator lands
        // wherever the profile was last SAVED, and everything since is gone
        // silently. This block is the app-side memory of where the operator
        // actually was — frequency, mode, slice letter — recorded per radio,
        // per install.
        //
        // APP-SIDE AND PER-OPERATOR BY CONSTRUCTION. Nothing here is written
        // to the radio, so the MultiFlex ownership question ("whose state
        // wins") does not arise: two people sharing one radio each carry
        // their own last place in their own install. That is also why this
        // deliberately does NOT feed any automatic restore — the honest
        // first version TELLS the operator where they were and stops there.
        // Restoring is a separate decision with a real MultiFlex hazard
        // (retuning a slice somebody else is using), deferred to the
        // station-state ownership audit (project_operator_state_vs_
        // station_state). Keep this block shaped so an identity-aware
        // answer can replace it rather than migrate it: it is a cache of
        // observation, never a data model anything else depends on.
        //
        // APPEND-ONLY like the blocks around it: absent elements deserialize
        // to defaults, so a config.xml written before this shipped loads
        // unchanged and reads as "no last place known".
        // ---------------------------------------------------------------

        /// <summary>True once a last place has ever been recorded for this
        /// radio. While false, the other LastPlace fields mean nothing.</summary>
        public bool LastPlaceKnown { get; set; }

        /// <summary>Frequency the operator's active slice was on, in Hz.</summary>
        public ulong LastPlaceFrequencyHz { get; set; }

        /// <summary>Demodulation mode the active slice was in ("USB", "CW").</summary>
        public string LastPlaceMode { get; set; } = "";

        /// <summary>Letter of the slice that was active ("A").</summary>
        public string LastPlaceSliceLetter { get; set; } = "";

        /// <summary>When the place last CHANGED (UTC) — unchanged sessions skip
        /// the write, so this is not "when last connected".</summary>
        public DateTime LastPlaceRecordedUtc { get; set; }

        // ---------------------------------------------------------------
        // The owner's station layout (Track G2, 2026-09-22; #590 case 2).
        //
        // Every slice's frequency and mode, in slice order, as the OWNER'S
        // OWN client last saw them on this radio. Recorded only when the
        // radio is declared Mine. This is what "put the owner's saved
        // frequencies on free slices" reads, because the radio cannot be
        // asked for a saved profile's contents: FlexLib's profile parser
        // exposes a profile's name and nothing else, and the radio's only
        // export is an opaque LAN-only file. So the frequencies are the
        // owner's last session's, not the saved profile's; the sentence
        // that announces them says so.
        // ---------------------------------------------------------------

        /// <summary>The layout's slices, in slice order. Empty when never recorded.</summary>
        public List<Radios.StationConnect.SliceLayoutEntry> LastStationLayoutSlices { get; set; } = new();

        /// <summary>The global profile that was selected when the layout was recorded, or empty.</summary>
        public string LastStationLayoutProfile { get; set; } = "";

        public DateTime LastStationLayoutRecordedUtc { get; set; }

        /// <summary>The recorded layout for a radio, or null when none.</summary>
        public static Radios.StationConnect.StationLayout StationLayoutOf(string radioId)
        {
            if (string.IsNullOrEmpty(radioId)) return null;
            try
            {
                var cfg = LoadForRadio(radioId);
                if (cfg.LastStationLayoutSlices == null || cfg.LastStationLayoutSlices.Count == 0) return null;
                return new Radios.StationConnect.StationLayout
                {
                    // Copied whole. This read the frequency and mode only
                    // until 2026-10-18, so a letter and a mute that had
                    // survived the WRITE were dropped on the way back out
                    // (#762) -- the third site with the same defect, and the
                    // one a test caught rather than a reading.
                    Slices = cfg.LastStationLayoutSlices
                        .Select(s => new Radios.StationConnect.SliceLayoutEntry(s)).ToList(),
                    ProfileName = cfg.LastStationLayoutProfile ?? "",
                    RecordedUtc = cfg.LastStationLayoutRecordedUtc,
                };
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("RadioConfig.StationLayoutOf: " + ex.Message, System.Diagnostics.TraceLevel.Warning);
                return null;
            }
        }

        /// <summary>Record the layout; skips the write when unchanged. Never throws.</summary>
        public static void RecordStationLayout(string radioId, Radios.StationConnect.StationLayout layout)
        {
            if (string.IsNullOrEmpty(radioId) || layout == null || layout.IsEmpty) return;
            try
            {
                Update(radioId, cfg => {

                // THE COMPARISON AND THE COPY BOTH NAME EVERY FIELD, and both
                // were a field short until 2026-10-18 (#762). The copy rebuilt
                // each entry from frequency and mode alone, so a letter or a
                // mute populated at the flush was dropped on the way to disk
                // while the trace line printed it correctly -- the feature
                // would have looked done and restored the wrong slices
                // audible. The skip-the-write test had the same gap, so a
                // mute-only change compared equal and was never written at
                // all. Adding a field to SliceLayoutEntry means adding it in
                // BOTH places here.
                bool same = cfg.LastStationLayoutSlices != null
                    && cfg.LastStationLayoutSlices.Count == layout.Slices.Count
                    && cfg.LastStationLayoutSlices.Zip(layout.Slices, (a, b) =>
                           a.FreqHz == b.FreqHz
                           && a.Mode == b.Mode
                           && (a.Letter ?? "") == (b.Letter ?? "")
                           && a.Mute == b.Mute).All(x => x)
                    && (cfg.LastStationLayoutProfile ?? "") == (layout.ProfileName ?? "");
                if (same) return false;
                cfg.LastStationLayoutSlices = layout.Slices
                    .Select(s => new Radios.StationConnect.SliceLayoutEntry(s)).ToList();
                cfg.LastStationLayoutProfile = layout.ProfileName ?? "";
                cfg.LastStationLayoutRecordedUtc = DateTime.UtcNow;
                return true;
                });
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("RadioConfig.RecordStationLayout: " + ex.Message, System.Diagnostics.TraceLevel.Warning);
            }
        }

        /// <summary>
        /// Record where the operator is on a radio. Skips the disk write when
        /// the place has not changed — an evening parked on one frequency
        /// costs one write, not one per debounce tick. No-ops on an unknown
        /// radio id or an empty place, and never throws: losing one place
        /// observation must not be able to hurt anything else.
        /// </summary>
        public static void RecordLastPlace(
            string radioId, ulong frequencyHz, string mode, string sliceLetter)
        {
            if (string.IsNullOrEmpty(radioId)) return;
            if (frequencyHz == 0 || string.IsNullOrEmpty(mode)) return;
            try
            {
                Update(radioId, cfg => {
                if (cfg.LastPlaceKnown
                    && cfg.LastPlaceFrequencyHz == frequencyHz
                    && cfg.LastPlaceMode == mode
                    && cfg.LastPlaceSliceLetter == (sliceLetter ?? ""))
                {
                    return false;
                }
                cfg.LastPlaceKnown = true;
                cfg.LastPlaceFrequencyHz = frequencyHz;
                cfg.LastPlaceMode = mode;
                cfg.LastPlaceSliceLetter = sliceLetter ?? "";
                cfg.LastPlaceRecordedUtc = DateTime.UtcNow;
                return true;
                });
            }
            catch (Exception ex)
            {
                Tracing.TraceLine(
                    "RadioConfig.RecordLastPlace: " + ex.Message,
                    System.Diagnostics.TraceLevel.Warning);
            }
        }

        // ---------------------------------------------------------------
        // Ownership (Sprint 31 Track S, 2026-08-19, task #94).
        //
        // The layer beneath the microphone-profile model: the app had no
        // concept of WHOSE RADIO it was connected to, and two real behaviours
        // needed one. See the RadioOwnership enum for why it cannot be
        // inferred and why it is not a security control.
        //
        // APPEND-ONLY, like the roster block above: an absent element
        // deserialises to Unset, which is the safe guest default, so every
        // config.xml written before this shipped behaves exactly as it did.
        // ---------------------------------------------------------------

        /// <summary>
        /// Whose radio this is, as the operator declared it. Default Unset —
        /// guest behaviour, and the state in which the question may be raised.
        /// </summary>
        [XmlIgnore]
        public RadioOwnership Ownership { get => _ownership.Value; set => _ownership.Value = value; }

        /// <summary>The saved text of <see cref="Ownership"/>, read tolerantly (#847).</summary>
        [XmlElement("Ownership")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public string OwnershipXml { get => _ownership.Text; set => _ownership.Text = value; }
        private readonly TolerantXmlEnum<RadioOwnership> _ownership = new(nameof(Ownership), RadioOwnership.Unset);

        /// <summary>
        /// Whether JJ Flex may CREATE new state on this radio without stopping
        /// to ask: profiles, settings that persist for every client, anything
        /// the operator did not individually request.
        ///
        /// <para><b>Applying an existing binding is deliberately NOT gated on
        /// this.</b> A microphone profile that names a radio-side mic profile
        /// for THIS radio was bound by the operator, on this radio, earlier —
        /// the binding IS the consent, and re-checking it here would break a
        /// working setup on the day the flag shipped. What this gates is
        /// creating radio-side state that does not exist yet, and unrequested
        /// housekeeping writes. (Ratified 2026-08-19; see
        /// docs/planning/design/Mic-Profile-Ownership.md.)</para>
        /// </summary>
        [XmlIgnore]
        public bool MayCreateRadioSideState => Ownership == RadioOwnership.Mine;

        /// <summary>
        /// True when the operator has answered the ownership question for this
        /// radio, either way. The condition for NOT asking again.
        /// </summary>
        [XmlIgnore]
        public bool OwnershipAnswered => Ownership != RadioOwnership.Unset;

        // ---------------------------------------------------------------
        // "Change nothing on this radio" (#403, 2026-08-30).
        //
        // The operator's hold on everything JJ Flex writes to state the
        // radio keeps: profiles created or loaded, settings applied at
        // connect, the radio's name, callsign, network, firmware — anything
        // still there after the session ends. Built for the day a tester's
        // radio was factory-reset and had to be TESTED before anything was
        // reimported: our own connect sequence would have performed the
        // deferred import step invisibly, by creating and loading the
        // operator's profiles on a radio that had to stay clean.
        //
        // STRONGER THAN OWNERSHIP, AND DIFFERENT IN KIND. Ownership answers
        // "may JJ Flex create things here as housekeeping" and is a standing
        // declaration; this is a hold, armed for a reason and lifted when the
        // reason passes. It applies on a radio marked Mine just the same —
        // your own radio can be the one that must not change today.
        //
        // NEVER SILENT. Arming it changes what connecting DOES, so the app
        // says so at each connect and names this setting whenever it refuses
        // something because of it. A protection nobody can hear is how an
        // operator concludes the app is broken when a setting will not stick.
        //
        // APPEND-ONLY like the blocks around it: an absent element
        // deserialises to false, so every config.xml written before this
        // shipped behaves exactly as it did.
        // ---------------------------------------------------------------

        /// <summary>
        /// "Change nothing on this radio." While true, JJ Flex leaves the
        /// radio's own setup alone: no profiles created or loaded, no
        /// settings applied at connect, no changes to its name, network,
        /// registration, or firmware. It covers every AUTOMATIC write and
        /// the admin-type operator writes; the operating surface — levels,
        /// filters, the keyer, the TX interlocks — stays live, because a
        /// radio you cannot operate is not what this promises. Default
        /// false — every radio behaves exactly as it always has until the
        /// operator arms this deliberately.
        /// </summary>
        public bool ChangeNothingOnThisRadio { get; set; }

        /// <summary>
        /// The change-nothing hold for a radio id, without the caller loading
        /// a whole config. Unknown ids read as false — the historical
        /// behaviour. Never throws: a failed read must not be able to turn
        /// into a refused connect.
        /// </summary>
        public static bool ChangeNothingOf(string radioId)
        {
            if (string.IsNullOrEmpty(radioId)) return false;
            try { return LoadForRadio(radioId).ChangeNothingOnThisRadio; }
            catch (Exception ex)
            {
                Tracing.TraceLine(
                    "RadioConfig.ChangeNothingOf: " + ex.Message,
                    System.Diagnostics.TraceLevel.Warning);
                return false;
            }
        }

        // ---------------------------------------------------------------
        // Whose profiles load on this radio, and what gets put back
        // (#450, #451, ruled 2026-09-01).
        //
        // Before this, the operator's default profiles were a single set of
        // NAMES applied to whatever radio connected — global, then transmit,
        // then microphone — CREATING each on the radio when it was absent, and
        // nothing put anything back at disconnect. On a borrowed station that
        // means its owner picks up his hand microphone that evening and
        // transmits through settings meant for somebody else's studio
        // interface, with nothing having told him.
        //
        // Two things live here, and they are deliberately separate. The
        // INTENT is the per-radio opt-in: until the operator answers, this
        // radio's profiles are not touched at all. The three CHOICES are what
        // to load once they have — one per profile type, because the radio
        // stores the three independently and "my microphone profile on my
        // 8600" and "my microphone profile on Don's 6300" are different
        // answers to the same question.
        //
        // NOT AN OWNERSHIP DUPLICATE. Ownership answers "may JJ Flex CREATE
        // things here as housekeeping" and is consulted for exactly that,
        // through MayCreateRadioSideState. This answers "load mine here and
        // put theirs back", which is a different permission with a different
        // blast radius. Collapsing them would make a radio marked Mine
        // silently opt in, which is the inference this whole area exists to
        // refuse.
        //
        // APPEND-ONLY like the blocks around it: absent elements deserialise
        // to NotAnswered and empty strings, so a config.xml written before
        // this shipped reads as "never answered" — and that is a behaviour
        // CHANGE on purpose. A radio that used to have profiles applied
        // silently now has none applied until the operator says so once.
        // ---------------------------------------------------------------

        /// <summary>
        /// Whether JJ Flexible may load the operator's profiles on this radio
        /// and put the radio's own back afterwards. Default NotAnswered — the
        /// first connect to a radio changes nothing, and the question is
        /// raised once.
        /// </summary>
        /// <remarks>
        /// Writing any answer other than <see cref="ProfileGuestIntent.NotAnswered"/>
        /// clears <see cref="ProfileAskAtNextConnect"/> in the same write, so
        /// every writer (the menu, the connect-time ownership question, the
        /// transmit-audio choice, the automatic pre-answer) answers the
        /// question the marker was holding open, and none can leave a marker
        /// behind an answer.
        /// </remarks>
        [XmlIgnore]
        public ProfileGuestIntent ProfileIntent
        {
            get => _profileIntent.Value;
            set
            {
                _profileIntent.Value = value;
                if (value != ProfileGuestIntent.NotAnswered) ProfileAskAtNextConnect = false;
            }
        }

        /// <summary>
        /// The operator chose "ask me at the next connect" under Profiles on
        /// This Radio: the question stays open, and the automatic pre-answer
        /// for a known radio of theirs (<c>ProfileStewardship.PreAnswerForKnownRadio</c>)
        /// does not answer it for them. Means something only while
        /// <see cref="ProfileIntent"/> is <see cref="ProfileGuestIntent.NotAnswered"/>;
        /// any other answer clears it. Changes nothing a connect may DO on a
        /// radio that is not the operator's: the question is already asked
        /// there, and the plan already loads nothing.
        /// </summary>
        /// <remarks>
        /// APPEND-ONLY like the blocks around it: an absent element reads as
        /// false, which is what every config written before it meant. A build
        /// that does not know the element drops it when it rewrites the file,
        /// so an older build cannot leave a marker that bites later.
        /// </remarks>
        public bool ProfileAskAtNextConnect { get; set; }

        /// <summary>The saved text of <see cref="ProfileIntent"/>, read tolerantly (#847).</summary>
        [XmlElement("ProfileIntent")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public string ProfileIntentXml { get => _profileIntent.Text; set => _profileIntent.Text = value; }
        private readonly TolerantXmlEnum<ProfileGuestIntent> _profileIntent = new(nameof(ProfileIntent), ProfileGuestIntent.NotAnswered);

        /// <summary>
        /// True when the saved profile intent is a value a newer build wrote,
        /// which this build reads as <see cref="ProfileGuestIntent.NotAnswered"/>
        /// but must not treat as unanswered: it IS an answer, just one this
        /// build cannot read (#847 repair, round two).
        /// </summary>
        [XmlIgnore]
        public bool ProfileIntentIsFromANewerBuild => _profileIntent.UnknownText != null;

        /// <summary>The global profile to load on THIS radio. Empty means no
        /// per-radio choice; the operator's default list is used instead.</summary>
        public string ProfileChoiceGlobal { get; set; } = "";

        /// <summary>The transmit profile to load on THIS radio.</summary>
        public string ProfileChoiceTransmit { get; set; } = "";

        /// <summary>The microphone profile to load on THIS radio.</summary>
        public string ProfileChoiceMicrophone { get; set; } = "";

        /// <summary>
        /// The per-radio choice for one profile type, or empty when the
        /// operator has expressed none. Callers fall back to the operator's
        /// default list; this method deliberately does not, because "no
        /// per-radio choice" and "the operator's default" are different facts
        /// and only the caller knows the second one.
        /// </summary>
        public string ProfileChoiceFor(ProfileTypes type)
        {
            switch (type)
            {
                case ProfileTypes.global: return ProfileChoiceGlobal ?? "";
                case ProfileTypes.tx: return ProfileChoiceTransmit ?? "";
                case ProfileTypes.mic: return ProfileChoiceMicrophone ?? "";
                default: return "";
            }
        }

        /// <summary>Set the per-radio choice for one profile type. Empty
        /// clears it, restoring the fall-through to the operator's default.
        /// </summary>
        public void SetProfileChoiceFor(ProfileTypes type, string profileName)
        {
            string value = profileName ?? "";
            switch (type)
            {
                case ProfileTypes.global: ProfileChoiceGlobal = value; break;
                case ProfileTypes.tx: ProfileChoiceTransmit = value; break;
                case ProfileTypes.mic: ProfileChoiceMicrophone = value; break;
            }
        }

        // ---------------------------------------------------------------
        // The middle: my own transmit audio, live, nothing else (#499, #501,
        // 2026-09-02).
        //
        // The operator's transmit-audio profile is kept on THIS COMPUTER (an
        // AudioChainPreset in the per-operator store) and applied to the
        // radio's live state. Nothing on the radio is created, selected or
        // saved. Two things are remembered here per radio: WHICH local profile
        // to apply, and whether a session of ours turned the radio's own
        // profile autosave OFF and has not yet turned it back on — the one
        // change a crash can leave behind, and the one any client must be able
        // to detect and offer to reverse in a single press.
        //
        // APPEND-ONLY like the blocks around it: absent elements deserialise
        // to empty and false, which is "no choice" and "we owe nothing".
        // ---------------------------------------------------------------

        /// <summary>The local transmit-audio profile (by name, in the
        /// operator's own store) to apply live on THIS radio when
        /// <see cref="ProfileIntent"/> is
        /// <see cref="ProfileGuestIntent.UseMyTransmitAudio"/>.</summary>
        public string LocalTransmitAudioProfile { get; set; } = "";

        /// <summary>
        /// True while a session of ours has turned this radio's profile
        /// autosave OFF and not yet restored it. Set at the moment the command
        /// goes out — before anything else is changed — and cleared when the
        /// radio confirms autosave is on again. If this is true at the next
        /// connect, that session ended without putting things back.
        /// </summary>
        public bool AutosaveTurnedOffByUs { get; set; }

        /// <summary>When <see cref="AutosaveTurnedOffByUs"/> was set, UTC.
        /// MinValue when it is not set.</summary>
        public DateTime AutosaveTurnedOffUtc { get; set; } = DateTime.MinValue;

        /// <summary>
        /// Record the operator's choice of local transmit-audio profile for a
        /// radio, and with it the intent to use it. One write for both so the
        /// two can never disagree on disk. Empty clears the choice and leaves
        /// the intent as it is — the caller says what the intent becomes.
        /// </summary>
        public static bool RecordLocalTransmitAudioChoice(string radioId, string presetName)
        {
            if (string.IsNullOrEmpty(radioId)) return false;
            string value = presetName ?? "";
            return Update(radioId, cfg => {
                if (string.IsNullOrWhiteSpace(value))
                {
                    // Clearing leaves the intent exactly as it is, by not
                    // assigning it at all: assigning the value just read would
                    // replace an intent a newer build saved with this build's
                    // fallback (#847 repair, round two).
                    if (cfg.LocalTransmitAudioProfile == value) return false;
                    cfg.LocalTransmitAudioProfile = value;
                    Tracing.TraceLine(
                        $"RadioConfig: local transmit-audio profile for {radioId} cleared by the operator.",
                        System.Diagnostics.TraceLevel.Info);
                    return true;
                }
                var intent = ProfileGuestIntent.UseMyTransmitAudio;
                if (cfg.LocalTransmitAudioProfile == value && cfg.ProfileIntent == intent) return false;
                cfg.LocalTransmitAudioProfile = value;
                cfg.ProfileIntent = intent;
                Tracing.TraceLine(
                    $"RadioConfig: local transmit-audio profile for {radioId} set to '{value}' "
                    + $"by the operator (intent {intent}).",
                    System.Diagnostics.TraceLevel.Info);
                return true;
            });
        }

        /// <summary>The local transmit-audio profile chosen for a radio id, or
        /// empty. Never throws.</summary>
        public static string LocalTransmitAudioChoiceOf(string radioId)
        {
            if (string.IsNullOrEmpty(radioId)) return "";
            try { return LoadForRadio(radioId).LocalTransmitAudioProfile ?? ""; }
            catch (Exception ex)
            {
                Tracing.TraceLine(
                    "RadioConfig.LocalTransmitAudioChoiceOf: " + ex.Message,
                    System.Diagnostics.TraceLevel.Warning);
                return "";
            }
        }

        /// <summary>
        /// Remember that a session of ours turned this radio's autosave off
        /// (<paramref name="off"/> true) or gave it back (false). Written
        /// synchronously and BEFORE the next change, because it is the record
        /// a crash leaves behind. Never throws.
        /// </summary>
        public static bool RecordAutosaveTurnedOffByUs(string radioId, bool off)
        {
            if (string.IsNullOrEmpty(radioId)) return false;
            try
            {
                return Update(radioId, cfg => {
                    if (cfg.AutosaveTurnedOffByUs == off) return false;
                    cfg.AutosaveTurnedOffByUs = off;
                    cfg.AutosaveTurnedOffUtc = off ? DateTime.UtcNow : DateTime.MinValue;
                    Tracing.TraceLine(
                        off
                            ? $"RadioConfig: JJ Flexible turned profile autosave OFF on {radioId}; recorded so it can be owed back."
                            : $"RadioConfig: profile autosave on {radioId} is the owner's again; the record is cleared.",
                        System.Diagnostics.TraceLevel.Info);
                    return true;
                });
            }
            catch (Exception ex)
            {
                Tracing.TraceLine(
                    "RadioConfig.RecordAutosaveTurnedOffByUs: " + ex.Message,
                    System.Diagnostics.TraceLevel.Warning);
                return false;
            }
        }

        /// <summary>True when a session of ours owes this radio its autosave
        /// back. Unknown ids read as false. Never throws.</summary>
        public static bool AutosaveTurnedOffByUsOn(string radioId)
        {
            if (string.IsNullOrEmpty(radioId)) return false;
            try { return LoadForRadio(radioId).AutosaveTurnedOffByUs; }
            catch (Exception ex)
            {
                Tracing.TraceLine(
                    "RadioConfig.AutosaveTurnedOffByUsOn: " + ex.Message,
                    System.Diagnostics.TraceLevel.Warning);
                return false;
            }
        }

        /// <summary>
        /// The per-radio directory (<c>{base}\radios\{id}</c>) for files that
        /// belong beside a radio's config — the live transmit-audio snapshot
        /// lives there. Null when there is no config root or the id is
        /// malformed. Does not create it.
        /// </summary>
        public static string? RadioDirectory(string radioId)
        {
            if (!IsWellFormedRadioId(radioId)) return null;
            var dir = ResolveBaseDirectory();
            if (string.IsNullOrEmpty(dir)) return null;
            return Path.Combine(dir, "radios", SanitizeRadioId(radioId));
        }

        /// <summary>
        /// The profile intent for a radio id, without the caller loading a
        /// whole config. Unknown ids read as NotAnswered. An unreadable file
        /// is separate, so it cannot raise an answered question again.
        /// </summary>
        public static ProfileGuestIntent ProfileIntentOf(string radioId)
        {
            if (string.IsNullOrEmpty(radioId)) return ProfileGuestIntent.NotAnswered;
            try
            {
                var cfg = LoadForRadio(radioId);
                return cfg.ReadFailure == null ? cfg.ProfileIntent : ProfileGuestIntent.ReadFailed;
            }
            catch (Exception ex)
            {
                Tracing.TraceLine(
                    "RadioConfig.ProfileIntentOf: " + ex.Message,
                    System.Diagnostics.TraceLevel.Warning);
                return ProfileGuestIntent.ReadFailed;
            }
        }

        /// <summary>
        /// Record the operator's profile answer for a radio. Skips the disk
        /// write when nothing changed. Returns false only when the value could
        /// not reach disk — callers should still honour the answer for this
        /// session, per <see cref="SaveForRadio"/>'s contract.
        /// </summary>
        /// <summary>
        /// The automatic pre-answer (<c>FlexBase.MigrateProfileIntentForKnownRadio</c>):
        /// like <see cref="RecordProfileIntent"/>, but it never replaces an
        /// intent a newer build saved. That build's answer reads here as
        /// NotAnswered, and pre-answering it would overwrite an answer the
        /// operator did give with one nobody gave (#847 repair, round two,
        /// found by the Codex check). Checked inside the locked update, so the
        /// file cannot change between the decision and the write.
        /// </summary>
        public static bool RecordPreAnsweredProfileIntent(string radioId, ProfileGuestIntent value)
        {
            if (string.IsNullOrEmpty(radioId)) return false;
            bool written = false;
            Update(radioId, cfg => {
                if (cfg.ProfileIntentIsFromANewerBuild)
                {
                    Tracing.TraceLine(
                        $"RadioConfig: profile intent for {radioId} was saved by a newer build; "
                        + "not pre-answering over it.",
                        System.Diagnostics.TraceLevel.Info);
                    return false;
                }
                if (cfg.ProfileIntent == value) return false;
                cfg.ProfileIntent = value;
                written = true;
                return true;
            });
            return written;
        }

        /// <summary>
        /// The operator chose "ask me at the next connect": the profile intent
        /// returns to <see cref="ProfileGuestIntent.NotAnswered"/> and the
        /// marker is set, in one write. Also on a radio already at
        /// NotAnswered, where <see cref="RecordProfileIntent"/> would write
        /// nothing, because the marker is what stops the pre-answer. Returns
        /// false only when the value could not reach disk.
        /// </summary>
        public static bool RecordAskProfileQuestionAtNextConnect(string radioId)
        {
            if (string.IsNullOrEmpty(radioId)) return false;
            return Update(radioId, cfg => {
                if (cfg.ProfileIntent == ProfileGuestIntent.NotAnswered
                    && !cfg.ProfileIntentIsFromANewerBuild
                    && cfg.ProfileAskAtNextConnect) return false;
                cfg.ProfileIntent = ProfileGuestIntent.NotAnswered;
                cfg.ProfileAskAtNextConnect = true;
                Tracing.TraceLine(
                    $"RadioConfig: profile question for {radioId} returned to unanswered by the operator; "
                    + "it is asked at the next connect and not pre-answered.",
                    System.Diagnostics.TraceLevel.Info);
                return true;
            });
        }

        /// <summary>
        /// True while the operator's "ask me at the next connect" stands for a
        /// radio id: the marker is set AND the intent is still unanswered.
        /// Unknown or unreadable ids read as false. Never throws.
        /// </summary>
        public static bool ProfileAskAtNextConnectOf(string radioId)
        {
            if (string.IsNullOrEmpty(radioId)) return false;
            try
            {
                var cfg = LoadForRadio(radioId);
                return cfg.ReadFailure == null
                    && cfg.ProfileAskAtNextConnect
                    && cfg.ProfileIntent == ProfileGuestIntent.NotAnswered
                    && !cfg.ProfileIntentIsFromANewerBuild;
            }
            catch (Exception ex)
            {
                Tracing.TraceLine(
                    "RadioConfig.ProfileAskAtNextConnectOf: " + ex.Message,
                    System.Diagnostics.TraceLevel.Warning);
                return false;
            }
        }

        public static bool RecordProfileIntent(string radioId, ProfileGuestIntent value)
        {
            if (string.IsNullOrEmpty(radioId)) return false;
            return Update(radioId, cfg => {
                if (cfg.ProfileIntent == value) return false;
                cfg.ProfileIntent = value;
                Tracing.TraceLine(
                    $"RadioConfig: profile intent for {radioId} declared {value} by the operator.",
                    System.Diagnostics.TraceLevel.Info);
                return true;
            });
        }

        // ---------------------------------------------------------------
        // What unit the S-meter is read in (Sprint 38 Track C, #337).
        //
        // The mode itself is old and was correct; what it never had was a
        // memory. FlexBase.SmeterInDBM was a bare field, flipped by one
        // handler and saved by nothing, so an operator who chose dBm chose it
        // again after every restart — and a blind operator has no readout to
        // tell them which unit they are in until they press the key and hear
        // the answer. Persisting it is what turns "a mode you can be in the
        // wrong one of" into a preference.
        //
        // PER RADIO, not per operator: the answer follows the station. A big
        // rig used for antenna comparison earns dBm; a casual second radio
        // reads more naturally in S-units.
        //
        // APPEND-ONLY like the blocks around it: an absent element
        // deserialises to false, which is S-units, which is what every
        // config written before this shipped meant.
        // ---------------------------------------------------------------

        /// <summary>
        /// True when this radio's S-meter is read in dBm rather than S-units.
        /// Default false (S-units), the historical behaviour.
        /// </summary>
        public bool SmeterInDbm { get; set; }

        /// <summary>
        /// Remember which unit this radio's S-meter is read in. Called from
        /// every surface that flips it — the leader chord, the Operations
        /// menu, Settings — through <see cref="FlexBase.SmeterInDBM"/>, so
        /// the three can never disagree about what was stored. No-ops on an
        /// unknown radio id, skips the disk write when nothing changed, and
        /// never throws: losing one unit preference must not be able to hurt
        /// anything else.
        /// </summary>
        public static void RecordSmeterInDbm(string radioId, bool inDbm)
        {
            if (string.IsNullOrEmpty(radioId)) return;
            try
            {
                Update(radioId, cfg => {
                    if (cfg.SmeterInDbm == inDbm) return false;
                    cfg.SmeterInDbm = inDbm;
                    return true;
                });
            }
            catch (Exception ex)
            {
                Tracing.TraceLine(
                    "RadioConfig.RecordSmeterInDbm: " + ex.Message,
                    System.Diagnostics.TraceLevel.Warning);
            }
        }

        /// <summary>
        /// The stored S-meter unit for a radio id, without the caller loading
        /// a whole config. Unknown ids read as false — S-units, the default.
        /// </summary>
        public static bool SmeterInDbmOf(string radioId)
        {
            if (string.IsNullOrEmpty(radioId)) return false;
            try { return LoadForRadio(radioId).SmeterInDbm; }
            catch (Exception ex)
            {
                Tracing.TraceLine(
                    "RadioConfig.SmeterInDbmOf: " + ex.Message,
                    System.Diagnostics.TraceLevel.Warning);
                return false;
            }
        }

        /// <summary>Ownership for a radio id, without the caller loading a
        /// whole config. Unknown ids read as Unset, which is the safe
        /// answer.</summary>
        public static RadioOwnership OwnershipOf(string radioId)
        {
            if (string.IsNullOrEmpty(radioId)) return RadioOwnership.Unset;
            return LoadForRadio(radioId).Ownership;
        }

        /// <summary>
        /// Record the operator's ownership answer for a radio. Skips the disk
        /// write when nothing changed. Returns false only when the value could
        /// not reach disk — callers should still honour the answer for this
        /// session, per SaveForRadio's contract.
        /// </summary>
        public static bool RecordOwnership(string radioId, RadioOwnership value)
        {
            if (string.IsNullOrEmpty(radioId)) return false;
            return Update(radioId, cfg => {
                if (cfg.Ownership == value) return false;
                cfg.Ownership = value;
                Tracing.TraceLine(
                    $"RadioConfig: ownership of {radioId} declared {value} by the operator.",
                    System.Diagnostics.TraceLevel.Info);
                return true;
            });
        }

        /// <summary>
        /// What to PRE-SELECT when the ownership question is asked — never
        /// what to store. A radio last seen through the operator's own
        /// preferred SmartLink account, or one that has only ever been seen on
        /// the local network, are both weak evidence of "mine"; neither is
        /// proof, and the caller must present the suggestion AS a suggestion.
        /// Returns Unset when nothing worth suggesting is known.
        /// </summary>
        /// <param name="operatorAccount">The SmartLink account the operator
        /// signs in as, or empty when they use none.</param>
        public RadioOwnership SuggestOwnership(string? operatorAccount)
        {
            // Seen over SmartLink through an account that is not the
            // operator's own is the one signal that points AWAY from "mine" —
            // and even that is only a hint, because a shared club account
            // exists and a borrowed login exists. Never returns SomeoneElses:
            // suggesting "not yours" about a radio that IS yours would teach
            // the operator to dismiss this question without reading it.
            if (!string.IsNullOrEmpty(operatorAccount)
                && !string.IsNullOrEmpty(LastSeenViaAccount)
                && !string.Equals(LastSeenViaAccount, operatorAccount,
                                  StringComparison.OrdinalIgnoreCase))
            {
                return RadioOwnership.Unset;
            }

            if (!string.IsNullOrEmpty(operatorAccount)
                && string.Equals(LastSeenViaAccount, operatorAccount,
                                 StringComparison.OrdinalIgnoreCase))
            {
                return RadioOwnership.Mine;
            }

            // Local-only sighting: no registration exists to reason from at
            // all, which is exactly the case that killed the derive-it idea.
            // A radio on your own network, never seen remotely, is still the
            // most likely thing to be yours.
            if (!LastSeenRemote && LastSeenUtc != DateTime.MinValue)
            {
                return RadioOwnership.Mine;
            }

            return RadioOwnership.Unset;
        }

        /// <summary>
        /// App-wide config root, assigned once at startup (ApplicationEvents,
        /// next to the other handler wiring). Static because the Radios layer
        /// has no ambient config-path service and the value never changes for
        /// the life of the process. When unset, LoadForRadio returns defaults
        /// and SaveForRadio declines — callers never need a null check.
        /// </summary>
        public static string? BaseDirectory { get; set; }

        /// <summary>
        /// The app's AppData folder name. Must match <c>InternalName</c> in
        /// globals.vb, which is what startup combines with ApplicationData to
        /// build BaseConfigDir. If these two ever disagree, the fallback below
        /// writes settings to a directory nothing reads — which is worse than
        /// not saving at all, because it looks like success.
        /// </summary>
        private const string AppDataFolderName = "JJFlexRadio";

        /// <summary>
        /// The config root, self-healed if startup never set it.
        ///
        /// An unset <see cref="BaseDirectory"/> is OUR defect, never the
        /// operator's, and it is not hypothetical: on 2026-08-06 the assignment
        /// sat in radio-window wiring instead of startup, so every connect-time
        /// load returned defaults and every save silently declined — the whole
        /// per-radio feature was inert exactly where it mattered, and nothing
        /// said so. Deriving the path costs nothing and cannot be wrong as long
        /// as <see cref="AppDataFolderName"/> tracks globals.vb.
        ///
        /// Traced at Error, not Warning: reaching this means startup ordering
        /// broke and someone should fix it. It must never reach speech, though
        /// — the operator did nothing and can do nothing about it.
        /// </summary>
        private static string? ResolveBaseDirectory()
        {
            var dir = BaseDirectory;
            if (!string.IsNullOrEmpty(dir)) return dir;

            try
            {
                var derived = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    AppDataFolderName);
                Tracing.TraceLine(
                    "RadioConfig: BaseDirectory was never set by startup — deriving "
                    + derived + ". This is a startup-ordering defect; per-radio settings "
                    + "would otherwise have silently stopped persisting.",
                    System.Diagnostics.TraceLevel.Error);
                BaseDirectory = derived;
                return derived;
            }
            catch (Exception ex)
            {
                Tracing.TraceLine(
                    $"RadioConfig: could not derive a config directory: {ex.Message}",
                    System.Diagnostics.TraceLevel.Error);
                return null;
            }
        }

        /// <summary>
        /// The config root actually in use, self-healed exactly as the per-radio
        /// load and save paths do it.
        ///
        /// <para>Exists so that other app-level stores under this root
        /// (<see cref="ConnectPathLearningConfig"/>) read and write the SAME
        /// directory these methods do. Two stores resolving the root two
        /// different ways is the failure that looks like success: the save
        /// reports fine and lands somewhere nothing reads.</para>
        /// </summary>
        public static string? ResolvedBaseDirectory => ResolveBaseDirectory();

        /// <summary>
        /// The environment variable that moves the app's ENTIRE settings tree
        /// somewhere else for one run.
        /// </summary>
        public const string ConfigDirOverrideVariable = "JJFLEX_CONFIG_DIR";

        private static string? _appDataRoot;

        /// <summary>
        /// The one true settings root — <c>%AppData%\JJFlexRadio</c>, or the
        /// throwaway tree when <see cref="ConfigDirOverrideVariable"/> names
        /// one. EVERY app-owned store under that root must come through here.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Read this before writing <c>Environment.GetFolderPath(
        /// SpecialFolder.ApplicationData)</c> anywhere in the app again.</b>
        /// On 2026-08-22 a sweep found twenty places doing exactly that and
        /// appending "JJFlexRadio" themselves. Each worked perfectly and each
        /// was invisible to any attempt to relocate the tree, so the first
        /// isolated run reported "temporary settings in use" — truthfully, for
        /// the one directory it governed — while the rest wrote the operator's
        /// live folder regardless.
        /// </para>
        /// <para>
        /// That is the same defect <see cref="ResolvedBaseDirectory"/> was
        /// written to stop, one layer up: "two stores resolving the root two
        /// different ways is the failure that looks like success."
        /// </para>
        /// <para>
        /// <b>Resolved from the environment, NOT from startup state, and that
        /// is load-bearing.</b> Several callers hold their folder in a
        /// <c>static readonly</c> field evaluated at type-load, which can
        /// happen before startup runs. Anything depending on "GetConfigInfo
        /// already assigned it" would bind the wrong root, sometimes, based on
        /// which type someone touched first — a bug that reproduces on Tuesday
        /// and not on Wednesday. Reading the variable makes order irrelevant.
        /// </para>
        /// <para>
        /// Cached after the first read: a process cannot meaningfully change
        /// its own settings root mid-run, and every store caching a different
        /// snapshot of it would reintroduce the very split this closes.
        /// <see cref="ForgetAppDataRoot"/> exists for tests only.
        /// </para>
        /// </remarks>
        public static string AppDataRoot
        {
            get
            {
                return _appDataRoot ??= ComputeAppDataRoot();
            }
        }

        /// <summary>Drop the cached root. Tests only.</summary>
        internal static void ForgetAppDataRoot() => _appDataRoot = null;

        private static string ComputeAppDataRoot()
        {
            string standard;
            try
            {
                standard = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    AppDataFolderName);
            }
            catch (Exception ex)
            {
                Tracing.TraceLine(
                    "RadioConfig: could not resolve the settings root: " + ex.Message,
                    System.Diagnostics.TraceLevel.Error);
                return "";
            }

            string resolved = ResolveStartupDirectory(
                standard,
                Environment.GetEnvironmentVariable(ConfigDirOverrideVariable),
                out bool isTemporary,
                out string? refusal);

            if (refusal != null)
            {
                Tracing.TraceLine("RadioConfig: " + refusal, System.Diagnostics.TraceLevel.Warning);
            }
            else if (isTemporary)
            {
                Tracing.TraceLine(
                    "RadioConfig: settings root redirected to " + resolved +
                    " by " + ConfigDirOverrideVariable + ".",
                    System.Diagnostics.TraceLevel.Warning);
            }

            return resolved;
        }

        /// <summary>
        /// Decide where this run's settings live: normally
        /// <paramref name="defaultDirectory"/>, or somewhere temporary when
        /// <see cref="ConfigDirOverrideVariable"/> names a place.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Why this exists.</b> Until 2026-08-22 there was no way to point a
        /// SPAWNED build anywhere but the operator's one live
        /// <c>%AppData%\JJFlexRadio</c>. Tests could set
        /// <see cref="BaseDirectory"/> because they run in-process; a launched
        /// exe could not. So every instance, from every build in every
        /// worktree, read and wrote the operator's real settings.
        /// </para>
        /// <para>
        /// On 2026-08-21 a background agent's worktree build rewrote the
        /// operator's <c>KeyDefs.xml</c>, and because no copy existed anywhere,
        /// "did that damage anything?" could not be answered even afterwards.
        /// That is what this closes: an automated run gets its own tree, and
        /// the operator's settings are not in the blast radius.
        /// </para>
        /// <para>
        /// <b>It must never engage by accident, and never engage silently.</b>
        /// Hence the guards below and <paramref name="isTemporary"/>, which the
        /// caller uses to say so out loud. An app quietly running on settings
        /// that are not yours is precisely the failure that looks like success.
        /// </para>
        /// </remarks>
        /// <param name="defaultDirectory">Where settings live normally.</param>
        /// <param name="overrideValue">
        /// The variable's value. Passed in rather than read here so this is
        /// testable without touching process environment.
        /// </param>
        /// <param name="isTemporary">True when the override took effect.</param>
        /// <param name="refusal">
        /// When an override was offered and REFUSED, why. Null otherwise. The
        /// caller must surface this: a rejected override that falls back
        /// silently would run against live settings while the person who set it
        /// believes otherwise, which is worse than either outcome alone.
        /// </param>
        public static string ResolveStartupDirectory(
            string defaultDirectory, string? overrideValue, out bool isTemporary, out string? refusal)
        {
            isTemporary = false;
            refusal = null;

            if (string.IsNullOrWhiteSpace(overrideValue)) return defaultDirectory;

            string candidate = overrideValue!.Trim();

            // A relative path depends on the working directory, which for a
            // spawned process is whatever the launcher happened to be in. That
            // is not a location, it is a guess.
            if (!Path.IsPathRooted(candidate))
            {
                refusal = ConfigDirOverrideVariable + " was set to a relative path (" + candidate +
                          "), which depends on the working directory. Use a full path. " +
                          "Continuing with the normal settings folder.";
                return defaultDirectory;
            }

            string full;
            try
            {
                full = Path.GetFullPath(candidate);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                refusal = ConfigDirOverrideVariable + " was set to something that is not a usable path (" +
                          candidate + "): " + ex.Message + ". Continuing with the normal settings folder.";
                return defaultDirectory;
            }

            // Pointing the override AT the real folder is almost certainly a
            // mistake, and letting it through would report "temporary" while
            // writing the operator's live settings — the exact lie this guards.
            if (!string.IsNullOrEmpty(defaultDirectory) &&
                string.Equals(
                    Path.TrimEndingDirectorySeparator(full),
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(defaultDirectory)),
                    StringComparison.OrdinalIgnoreCase))
            {
                refusal = ConfigDirOverrideVariable + " points at the normal settings folder, so it would " +
                          "not isolate anything. Continuing with the normal settings folder.";
                return defaultDirectory;
            }

            // Inside the normal folder is not isolated either (#1014, repair
            // round 1): the audio settings are kept one folder up from a folder
            // named Radios, so an override of the normal folder's own Radios
            // child wrote the live audioConfig.xml, and any folder inside the
            // normal one shares its tree.
            string fullTrimmed = Path.TrimEndingDirectorySeparator(full);
            if (!string.IsNullOrEmpty(defaultDirectory))
            {
                string normalTrimmed = Path.TrimEndingDirectorySeparator(Path.GetFullPath(defaultDirectory));
                if (fullTrimmed.StartsWith(normalTrimmed + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    refusal = ConfigDirOverrideVariable + " points inside the normal settings folder (" + full +
                              "), so it would not isolate anything. Continuing with the normal settings folder.";
                    return defaultDirectory;
                }
            }

            // And a folder named Radios anywhere: the audio settings would be
            // written to the folder above it, outside the tree that was named.
            if (string.Equals(Path.GetFileName(fullTrimmed), "Radios", StringComparison.OrdinalIgnoreCase))
            {
                refusal = ConfigDirOverrideVariable + " names a folder called Radios (" + full + "); the audio " +
                          "settings would be kept in the folder above it, outside that tree. Name a different " +
                          "folder. Continuing with the normal settings folder.";
                return defaultDirectory;
            }

            isTemporary = true;
            return full;
        }

        private sealed class UpdateGate
        {
            internal int OwnershipRevision;
        }

        private static readonly ConcurrentDictionary<string, UpdateGate> UpdateLocks =
            new(StringComparer.OrdinalIgnoreCase);

        // A destructive write reads ownership from disk in the queue. At
        // the transport only memory can be read. Invalidate that read if
        // this process changes ownership in between, without taking a lock
        // or keeping a second copy of the answer.
        internal static Func<bool> WatchOwnership(string radioId)
        {
            var dir = ResolveBaseDirectory();
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(radioId)) return () => false;
            string key = Path.GetFullPath(GetFilePath(dir, radioId));
            var gate = UpdateLocks.GetOrAdd(key, _ => new UpdateGate());
            int revision = Volatile.Read(ref gate.OwnershipRevision);
            return () => Volatile.Read(ref gate.OwnershipRevision) == revision;
        }

        [ThreadStatic] private static HashSet<string>? _updatesOnThisThread;
        private sealed class RecursiveUpdateException : InvalidOperationException
        {
            public RecursiveUpdateException(string radioId) : base("Recursive radio config update: " + radioId) { }
        }

        public static bool Update(string radioId, Action<RadioConfig> change) =>
            Update(radioId, cfg => { change(cfg); return true; });

        public static bool Update(string configDirectory, string radioId, Action<RadioConfig> change) =>
            Update(configDirectory, radioId, cfg => { change(cfg); return true; });

        /// <summary>
        /// Read, change, and write one radio's config under one lock and one
        /// exclusive file handle. The callback must only change fields: no UI,
        /// radio calls, dispatch, waits, or another config update. A recursive
        /// update of the same radio throws rather than silently deadlocking.
        /// False means nothing was saved. A callback returning false means no
        /// field changed, and is a successful no-op.
        /// </summary>
        public static bool Update(string radioId, Func<RadioConfig, bool> change)
        {
            var dir = ResolveBaseDirectory();
            if (string.IsNullOrEmpty(dir))
            {
                Tracing.TraceLine($"RadioConfig.Update: no config directory for {radioId}",
                    System.Diagnostics.TraceLevel.Error);
                return false;
            }
            return Update(dir, radioId, change);
        }

        /// <summary>Directory-explicit form for isolated settings and tests.</summary>
        public static bool Update(string configDirectory, string radioId, Func<RadioConfig, bool> change)
        {
            if (change == null) throw new ArgumentNullException(nameof(change));
            if (!IsWellFormedRadioId(radioId))
            {
                Tracing.TraceLine($"RadioConfig.Update: refusing malformed radio id '{radioId}'",
                    System.Diagnostics.TraceLevel.Error);
                return false;
            }
            string path = GetFilePath(configDirectory, radioId);
            string key = Path.GetFullPath(path);
            var active = _updatesOnThisThread ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (active.Contains(key)) throw new RecursiveUpdateException(radioId);
            var gate = UpdateLocks.GetOrAdd(key, _ => new UpdateGate());
            if (!Monitor.TryEnter(gate, 400))
            {
                Tracing.TraceLine($"RadioConfig.Update: timed out waiting for {radioId}",
                    System.Diagnostics.TraceLevel.Warning);
                return false;
            }
            active.Add(key);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                bool existed = File.Exists(path);
                FileStream? stream = null;
                var deadline = System.Diagnostics.Stopwatch.StartNew();
                while (stream == null && deadline.ElapsedMilliseconds < 120)
                {
                    try
                    {
                        // FileShare.None holds the cross-process gate from read
                        // through write. A missing file is ordinary first use.
                        stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    }
                    catch (IOException) { Thread.Sleep(25); }
                }
                if (stream == null)
                {
                    Tracing.TraceLine($"RadioConfig.Update: timed out opening {radioId}",
                        System.Diagnostics.TraceLevel.Warning);
                    return false;
                }
                using (stream)
                {
                    // A second process can create the file while we retry
                    // its exclusive handle. Recheck after acquiring it.
                    existed = existed || stream.Length > 0;
                    RadioConfig cfg;
                    if (stream.Length == 0 && !existed)
                    {
                        cfg = new RadioConfig { RadioId = radioId };
                    }
                    else
                    {
                        if (stream.Length == 0) throw new InvalidDataException("Existing config is empty");
                        cfg = (RadioConfig)new XmlSerializer(typeof(RadioConfig)).Deserialize(stream)!;
                        cfg.RadioId = radioId;
                    }
                    var ownership = cfg.Ownership;
                    if (!change(cfg) && existed) return true;
                    if (cfg.Ownership != ownership) Interlocked.Increment(ref gate.OwnershipRevision);
                    if (!RejectImplausibleRadioId(radioId, cfg.Model, existed, "RadioConfig.Update"))
                    {
                        if (!existed)
                        {
                            // The gate rejected creation. Do not leave an
                            // empty config that becomes a phantom roster row.
                            stream.Dispose();
                            File.Delete(path);
                        }
                        return false;
                    }
                    using var bytes = new MemoryStream();
                    new XmlSerializer(typeof(RadioConfig)).Serialize(bytes, cfg);
                    stream.Position = 0;
                    stream.SetLength(0);
                    bytes.Position = 0;
                    bytes.CopyTo(stream);
                    stream.Flush(true);
                    return true;
                }
            }
            catch (RecursiveUpdateException) { throw; }
            catch (Exception ex)
            {
                Tracing.TraceLine($"RadioConfig.Update: {radioId} was not saved: {ex}",
                    System.Diagnostics.TraceLevel.Warning);
                return false;
            }
            finally
            {
                active.Remove(key);
                Monitor.Exit(gate);
            }
        }

        /// <summary>Load via the app-wide <see cref="BaseDirectory"/>.</summary>
        public static RadioConfig LoadForRadio(string radioId)
        {
            var dir = ResolveBaseDirectory();
            return string.IsNullOrEmpty(dir)
                ? new RadioConfig { RadioId = radioId }
                : Load(dir, radioId);
        }

        /// <summary>
        /// Save via the app-wide <see cref="BaseDirectory"/>, self-healing an
        /// unset root and retrying once before admitting failure.
        ///
        /// The retry exists because the realistic transient is a lock, not a
        /// permanent fault: this app supports multiple instances, and an
        /// antivirus scanner opening the file mid-write looks identical. Both
        /// clear in tens of milliseconds. The delay is safe here — every caller
        /// is a UI action or a connect step, never an audio callback.
        ///
        /// **Callers: a false return means the value did not reach disk. It does
        /// NOT mean the operator's choice should be discarded.** Apply it in
        /// memory anyway and say plainly that it may not survive a restart —
        /// refusing an intent because the disk was busy is the disk's problem
        /// being handed to the operator.
        /// </summary>
        // Kept for existing test fixtures. Production updates must use Update;
        // the source guard in RadioConfigUpdateTests enforces that boundary.
        internal bool SaveForRadio(string radioId)
        {
            // Answer a malformed id here, BEFORE the retry. Save would refuse it
            // twice, sleep 50ms in between, and then report "the change is in
            // effect right now, but it will not be there the next time you start
            // JJ Flex" — which describes a busy disk, not a rejected serial, and
            // would be the second dishonest sentence in one defect (task #245).
            if (!IsWellFormedRadioId(radioId))
            {
                Tracing.TraceLine(
                    $"RadioConfig.SaveForRadio: refusing radio id \"{radioId}\" — a Flex "
                    + "serial is four groups of four digits. Nothing was "
                    + "written.",
                    System.Diagnostics.TraceLevel.Error);
                return false;
            }

            if (ReadFailure != null)
            {
                Tracing.TraceLine(
                    $"RadioConfig.SaveForRadio: refusing {radioId} because its config read failed: "
                    + ReadFailure + ". Nothing was written.",
                    System.Diagnostics.TraceLevel.Warning);
                return false;
            }

            var dir = ResolveBaseDirectory();
            if (string.IsNullOrEmpty(dir))
            {
                Tracing.TraceLine(
                    "RadioConfig.SaveForRadio: no config directory available — nothing saved",
                    System.Diagnostics.TraceLevel.Error);
                return false;
            }

            // Same reason as the shape check above, for the other half of the
            // gate: a refusal is a verdict, and retrying a verdict just delays
            // it by 50ms before describing it as a busy disk.
            if (!RejectImplausibleRadioId(
                    radioId, Model, Exists(dir, radioId), "RadioConfig.SaveForRadio"))
            {
                return false;
            }

            if (Save(dir, radioId)) return true;

            System.Threading.Thread.Sleep(50);
            if (Save(dir, radioId))
            {
                Tracing.TraceLine(
                    $"RadioConfig.SaveForRadio: {radioId} succeeded on retry — "
                    + "first attempt hit a transient (likely a file lock).",
                    System.Diagnostics.TraceLevel.Warning);
                return true;
            }

            Tracing.TraceLine(
                $"RadioConfig.SaveForRadio: {radioId} failed twice — the setting is "
                + "live for this session but will not survive a restart.",
                System.Diagnostics.TraceLevel.Error);

            // Offer the operator the evidence, here rather than at the call
            // sites. This is the same reasoning that put the retry here in the
            // first place (#77): every caller shares the failure, so every
            // caller would otherwise have to remember to report it, and the one
            // that forgets is the one that fails silently.
            //
            // Deliberately kind-level rather than per-setting: DiagnosticOffer
            // announces at most one problem per kind per session, so a settings
            // pass that fails on six fields speaks once, not six times. All six
            // are still recorded in the Problems list — the cap is on speech,
            // never on what is kept.
            OperationFailure.Report(
                FailureKind.SettingNotSaved,
                "A radio setting could not be saved",
                "The change is in effect right now, but it will not be there the "
                + "next time you start JJ Flexible Radio Access.");
            return false;
        }

        /// <summary>
        /// Loads the config for a radio, returning defaults when no file exists
        /// or the file is unreadable. An unreadable result carries ReadFailure
        /// so it cannot overwrite the original file. Never throws.
        /// </summary>
        /// <param name="configDirectory">Base config directory (BaseConfigDir).</param>
        /// <param name="radioId">Radio serial or stable identifier.</param>
        public static RadioConfig Load(string configDirectory, string radioId)
        {
            var filePath = GetFilePath(configDirectory, radioId);
            string key = Path.GetFullPath(filePath);
            var gate = UpdateLocks.GetOrAdd(key, _ => new UpdateGate());
            if (!Monitor.TryEnter(gate, 400))
            {
                string failure = "timed out waiting for an in-process config update";
                Tracing.TraceLine($"RadioConfig.Load: {radioId}: {failure}",
                    System.Diagnostics.TraceLevel.Warning);
                return new RadioConfig { RadioId = radioId, ReadFailure = failure };
            }
            try
            {
                var deadline = System.Diagnostics.Stopwatch.StartNew();
                while (true)
                {
                    try
                    {
                        using var stream = File.OpenRead(filePath);
                        var config = (RadioConfig)new XmlSerializer(typeof(RadioConfig)).Deserialize(stream)!;
                        config.RadioId = radioId; // directory name is authoritative
                        return config;
                    }
                    catch (FileNotFoundException) { return new RadioConfig { RadioId = radioId }; }
                    catch (DirectoryNotFoundException) { return new RadioConfig { RadioId = radioId }; }
                    catch (IOException) when (deadline.ElapsedMilliseconds < 120)
                    {
                        // Another instance may hold Update's exclusive file
                        // handle. Do not mistake that brief hold for damage.
                        Thread.Sleep(20);
                    }
                }
            }
            catch (FileNotFoundException)
            {
                return new RadioConfig { RadioId = radioId };
            }
            catch (DirectoryNotFoundException)
            {
                return new RadioConfig { RadioId = radioId };
            }
            catch (Exception ex)
            {
                Tracing.TraceLine(
                    $"RadioConfig.Load: unreadable {filePath}: {ex.Message} — using defaults",
                    System.Diagnostics.TraceLevel.Warning);
                return new RadioConfig { RadioId = radioId, ReadFailure = ex.ToString() };
            }
            finally { Monitor.Exit(gate); }
        }

        /// <summary>
        /// Saves this config. Creates the radios\{id} directory as needed.
        /// Returns false (and traces) on failure rather than throwing.
        /// </summary>
        public bool Save(string configDirectory, string radioId)
        {
            // THE ONE GATE. Every per-radio profile in the app reaches disk
            // through this method, so this is the only place a serial has to be
            // checked for a phantom to become impossible — including the first
            // rewrite of a profile that arrived inside an imported settings zip.
            // Rejecting here rather than at each call site is deliberate: task
            // #245 exists because several code paths each decided for themselves
            // what a radio id was, and only some of them were right.
            if (!RejectImplausibleRadioId(
                    radioId, Model, Exists(configDirectory, radioId), "RadioConfig.Save"))
            {
                return false;
            }

            var filePath = GetFilePath(configDirectory, radioId);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
                RadioId = radioId;
                var serializer = new XmlSerializer(typeof(RadioConfig));
                if (Ownership != RadioOwnership.Mine)
                {
                    var gate = UpdateLocks.GetOrAdd(Path.GetFullPath(filePath), _ => new UpdateGate());
                    Interlocked.Increment(ref gate.OwnershipRevision);
                }
                using var stream = File.Create(filePath);
                serializer.Serialize(stream, this);
                Tracing.TraceLine(
                    $"RadioConfig.Save: {radioId} pref={ConnectionPreference} punchPort={FixedHolePunchPort}",
                    System.Diagnostics.TraceLevel.Info);
                return true;
            }
            catch (Exception ex)
            {
                Tracing.TraceLine(
                    $"RadioConfig.Save: failed for {filePath}: {ex.Message}",
                    System.Diagnostics.TraceLevel.Error);
                return false;
            }
        }

        /// <summary>True when a config file exists for this radio.</summary>
        public static bool Exists(string configDirectory, string radioId)
        {
            return File.Exists(GetFilePath(configDirectory, radioId));
        }

        /// <summary>
        /// Radio ids that have saved config — the offline picker's data source.
        /// </summary>
        public static List<string> ListKnownRadioIds(string configDirectory)
        {
            var root = Path.Combine(configDirectory, "radios");
            if (!Directory.Exists(root))
            {
                return new List<string>();
            }

            var ids = Directory.EnumerateDirectories(root)
                .Where(d => File.Exists(Path.Combine(d, "config.xml")))
                .Select(Path.GetFileName)
                .Where(name => !string.IsNullOrEmpty(name))
                .Select(name => name!)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // Name the phantoms ALREADY on disk, without hiding them.
            //
            // A write can be refused (see Save); a directory that predates the
            // refusal cannot be un-created, and the operator may well want the
            // row so they can delete it — Delete on the radio list is exactly
            // the affordance for that. Filtering here would take that away and,
            // worse, would silently erase a real radio the day our shape rule
            // turned out to be too narrow. So: say it in the trace, change
            // nothing about what is returned.
            foreach (var id in ids)
            {
                if (!IsWellFormedRadioId(id))
                {
                    Tracing.TraceLine(
                        $"RadioConfig.ListKnownRadioIds: \"{id}\" is not a Flex serial "
                        + "(four groups of four digits) but has a config.xml, so it will "
                        + "appear as a radio that can never connect. Written before the "
                        + "write-side check, or by hand. Delete it from the radio list.",
                        System.Diagnostics.TraceLevel.Warning);
                }
            }

            return ids;
        }

        /// <summary>
        /// Every saved per-radio config, loaded. The roster's data source;
        /// <see cref="ListKnownRadioIds"/> gives ids alone when that is all a
        /// caller needs. Never throws — an unreadable file contributes its
        /// defaults rather than aborting the whole enumeration.
        /// </summary>
        public static List<RadioConfig> LoadAllKnown(string configDirectory)
        {
            var result = new List<RadioConfig>();
            if (string.IsNullOrEmpty(configDirectory)) return result;
            foreach (var id in ListKnownRadioIds(configDirectory))
            {
                result.Add(Load(configDirectory, id));
            }
            return result;
        }

        /// <summary>Load every saved per-radio config via the app-wide
        /// <see cref="BaseDirectory"/>. Empty list when the base directory has
        /// not been assigned yet.</summary>
        public static List<RadioConfig> LoadAllKnown()
        {
            var dir = BaseDirectory;
            return string.IsNullOrEmpty(dir) ? new List<RadioConfig>() : LoadAllKnown(dir);
        }

        private static string GetFilePath(string configDirectory, string radioId)
        {
            return Path.Combine(configDirectory, "radios", SanitizeRadioId(radioId), "config.xml");
        }

        // ------------------------------------------------------------------
        // What a radio id is allowed to be (task #245)
        // ------------------------------------------------------------------
        //
        // The roster's data source is DIRECTORY NAMES under radios\ — see
        // ListKnownRadioIds — so any folder that acquires a config.xml becomes
        // a row in the radio picker, with a serial, a nickname, and settings of
        // its own. On 2026-08-25 a row with the serial "2222" and a real
        // radio's nickname sat in that list, took a preferred-account setting,
        // and could never connect to anything. Its origin was never found, and
        // that is precisely the argument for validating at the point of write:
        // a shape rule closes every origin at once, including the ones nobody
        // has thought of.
        //
        // THE SHAPE, grounded rather than guessed. Every per-radio profile on
        // the operator's machine on 2026-08-26 — three real radios plus two
        // deliberate test fixtures — is four groups of four digits: two
        // 6300s and an 8600, and the fixtures
        //
        //     0123-4567-8600-0002   0123-4567-8600-9001
        //
        // and the third group is the model in every one. FlexLib itself
        // asserts nothing: Discovery and WanServer both take the serial as
        // whatever text arrives on the wire (StringHelper.Sanitize and a
        // dictionary lookup respectively), so the shape is the radios'
        // convention, not the library's contract.
        //
        // WHICH IS WHY THE MODEL CROSS-CHECK IS CONDITIONAL, AND MUST STAY SO.
        // It fires only when a Model string is present AND yields a four-digit
        // number. Noel's own delete-test fixtures carry no Model, and an
        // Aurora's model reads "AU-510" — three digits — so we have never seen
        // what an Aurora puts in group three. Asserting a rule about a radio we
        // have never held would refuse to save that operator's settings, which
        // is a worse failure than the phantom this is here to prevent.

        /// <summary>
        /// Whether a string has the shape of a FlexRadio serial: four
        /// dash-separated groups of four digits.
        /// SHAPE ONLY — it says nothing about whether such a radio exists.
        /// </summary>
        public static bool IsWellFormedRadioId(string? radioId)
        {
            if (string.IsNullOrWhiteSpace(radioId)) return false;
            var s = radioId.Trim();
            if (s.Length != 19) return false;
            for (int i = 0; i < s.Length; i++)
            {
                bool wantDash = (i == 4 || i == 9 || i == 14);
                if (wantDash)
                {
                    if (s[i] != '-') return false;
                }
                else if (s[i] < '0' || s[i] > '9')
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// The four-digit model number carried inside a model string
        /// ("FLEX-8600M" gives "8600"), or null when the string holds no
        /// four-digit run. Null for an Aurora ("AU-510"), which is the point:
        /// a model we cannot read is a cross-check we must not run.
        /// </summary>
        internal static string? ModelNumberOf(string? model)
        {
            if (string.IsNullOrWhiteSpace(model)) return null;
            int run = 0;
            for (int i = 0; i < model.Length; i++)
            {
                if (model[i] >= '0' && model[i] <= '9')
                {
                    run++;
                    // A run LONGER than four is not a model number; bail rather
                    // than take its first four digits.
                    if (run > 4) return null;
                }
                else
                {
                    if (run == 4) return model.Substring(i - 4, 4);
                    run = 0;
                }
            }
            return run == 4 ? model.Substring(model.Length - 4, 4) : null;
        }

        /// <summary>
        /// The third group of a well-formed serial — the model, by the
        /// convention every Flex serial we hold follows.
        /// </summary>
        internal static string ModelGroupOf(string radioId) => radioId.Trim().Substring(10, 4);

        /// <summary>
        /// Gate a write. Returns true when <paramref name="radioId"/> may be
        /// used as a radio id; traces at Error and returns false when it may
        /// not.
        /// </summary>
        /// <param name="profileExists">
        /// Whether a config.xml is already on disk for this id. It decides how
        /// far the model cross-check is allowed to go — see below.
        /// </param>
        private static bool RejectImplausibleRadioId(
            string radioId, string? model, bool profileExists, string who)
        {
            if (!IsWellFormedRadioId(radioId))
            {
                Tracing.TraceLine(
                    $"{who}: refusing radio id \"{radioId}\" — a Flex serial is four "
                    + "groups of four digits. Nothing was written; a row "
                    + "with this id would have appeared in the radio list and could "
                    + "never have connected.",
                    System.Diagnostics.TraceLevel.Error);
                return false;
            }

            var expected = ModelNumberOf(model);
            if (expected == null || string.Equals(expected, ModelGroupOf(radioId), StringComparison.Ordinal))
            {
                return true;
            }

            // A mismatch on a profile that ALREADY EXISTS is not a phantom.
            // This install has met this radio, its settings live under this id,
            // and Model is a mutable observation refreshed on every sighting —
            // so the observation is the likelier thing to be wrong. Refusing
            // here would quietly stop that radio's settings persisting, which
            // is the lying-receipt failure the whole file is careful about, and
            // it would be triggered by a bug ELSEWHERE writing a bad Model.
            // Say so loudly and let the write through.
            if (profileExists)
            {
                Tracing.TraceLine(
                    $"{who}: \"{radioId}\" has model group {ModelGroupOf(radioId)} but its "
                    + $"profile says \"{model}\" ({expected}). The profile already exists, so "
                    + "this is a stale or wrong model string rather than a bogus serial — "
                    + "saving anyway. Worth chasing whatever wrote that model.",
                    System.Diagnostics.TraceLevel.Warning);
                return true;
            }

            // CREATING a profile is the phantom's only door. A serial whose own
            // model group contradicts the model we are storing beside it has one
            // of its two halves wrong, and guessing which would attach a radio's
            // settings to a serial it does not own.
            Tracing.TraceLine(
                $"{who}: refusing to CREATE a profile for \"{radioId}\" — its model group "
                + $"says {ModelGroupOf(radioId)} while the model being stored is \"{model}\" "
                + $"({expected}).",
                System.Diagnostics.TraceLevel.Error);
            return false;
        }

        /// <summary>
        /// Flex serials (digits and dashes) pass through unchanged; anything a
        /// future backend supplies gets filesystem-hostile characters replaced
        /// so the id can always be a directory name.
        /// </summary>
        internal static string SanitizeRadioId(string radioId)
        {
            if (string.IsNullOrWhiteSpace(radioId))
            {
                return "_unknown";
            }

            var sb = new StringBuilder(radioId.Length);
            foreach (char c in radioId.Trim())
            {
                sb.Append(char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_');
            }

            // Sprint 33 Track J. '.' is an allowed character, so an id of ".."
            // survived sanitising intact and Path.Combine(base, "radios", "..")
            // resolves to the base directory itself. KnownRadioRoster.Remove
            // does a recursive delete on exactly that path under the
            // destructive scope, which would have taken every radio's settings
            // rather than one radio's. That scope only became selectable in
            // Sprint 32 Track G, so this was newly reachable rather than a
            // long-standing live hazard -- but a directory id that is nothing
            // but dots is never a real radio and has no business round-tripping.
            var sanitized = sb.ToString();
            if (sanitized.Trim('.').Length == 0)
            {
                return "_unknown";
            }
            return sanitized;
        }
    }
}
