#define CWMonitor
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using JJTrace;
using Radios.Speech;

namespace Radios
{
    /// <summary>
    /// FlexBase, firmware update, with its watcher.
    /// </summary>
    /// <remarks>
    /// Moved unchanged from FlexBase.cs on 2026-10-19 by the Barefoot Balun split
    /// (branch refactor/flexbase-partials): whole regions, no member edited.
    /// </remarks>
    public partial class FlexBase
    {
        #region Firmware update (Sprint 29 Phase D)

        /// <summary>
        /// Result of the pre-flight checks that run before a firmware image is sent.
        /// Deliberately separate from the upload itself so the UI can show the user
        /// exactly what it found — file size, computed hash, who else is connected —
        /// and let them confirm before anything touches the radio.
        /// </summary>
        public sealed class FirmwareUpdateCheck
        {
            /// <summary>True when nothing blocks the upload. Warnings may still be set.</summary>
            public bool CanProceed { get; set; }

            /// <summary>Why the upload is blocked. Empty when CanProceed is true.</summary>
            public string BlockReason { get; set; } = string.Empty;

            /// <summary>Non-blocking things the user should know before confirming.</summary>
            public List<string> Warnings { get; } = new List<string>();

            /// <summary>Size of the image on disk, in bytes.</summary>
            public long SizeBytes { get; set; }

            /// <summary>SHA256 of the image as found on disk, lower-case hex.</summary>
            public string ActualSha256 { get; set; } = string.Empty;

            /// <summary>File name that will be sent to the radio.</summary>
            public string FileName { get; set; } = string.Empty;
        }

        /// <summary>
        /// Verify a firmware image and the radio's state before uploading. Never
        /// modifies anything — safe to call as often as the UI likes.
        ///
        /// The integrity check has to live here rather than in FlexLib: the vendor's
        /// upload path carries a "TODO: verify file integrity" that was never
        /// implemented. Its send reports a failed transfer (through
        /// <c>SendUpdateFileOrThrow</c>, 4.3.19) but nothing says whether the radio
        /// INSTALLED the image, so everything we can check has to be checked first.
        ///
        /// <para>It also refuses while another firmware attempt on this radio is
        /// still live (4.3 step 2 repair 3): see
        /// <see cref="FirmwareUpdateInProgress"/>.</para>
        /// </summary>
        /// <param name="path">Full path to the .ssdr image.</param>
        /// <param name="expectedSha256">
        /// Known-good SHA256 (hex, case-insensitive). Pass null or empty to skip the
        /// comparison — the hash is still computed and reported so the caller can show it.
        /// </param>
        public FirmwareUpdateCheck PreflightFirmwareUpdate(string path, string expectedSha256 = null)
        {
            var check = new FirmwareUpdateCheck();

            if (theRadio == null || !IsConnected)
            {
                check.BlockReason = "No radio is connected.";
                return check;
            }

            // The hold blocks firmware in the PREFLIGHT, where the UI reads
            // its reason out, as well as at BeginFirmwareUpdate — the audit's
            // finding (2.10) is that a disabled button was the only thing
            // standing in front of the highest-consequence write there is.
            if (ChangeNothingActive)
            {
                check.BlockReason = Lexicon.Get("settings.guard.firmware_blocked");
                return check;
            }

            // #404. Firmware CANNOT travel over SmartLink — the transfer opens
            // a separate connection SmartLink does not carry — and until now
            // the only thing that said so was three lines of button enablement
            // in RefreshFirmwareStatus.
            //
            // That is a UI-state protection standing in for a transport fact,
            // and UI state goes stale: RefreshFirmwareStatus runs on tab setup
            // and twice more, and NOT on a connection change. Paint the Setup
            // tab while local, reconnect over SmartLink, and three enabled
            // buttons sat in front of a click path that had nothing in it.
            //
            // A real refusal also gives the operator the reason. The disabled
            // button announced "unavailable" and no more; the reason lived in
            // a separate polite live region that never fires for someone who
            // tabs onto the button later in the session. This travels back as
            // BlockReason, which the callers already speak.
            if (IsWanConnection)
            {
                check.BlockReason = Lexicon.Get("settings.radio.firmware.smartlink_cannot_carry");
                return check;
            }

            if (FirmwareUpdateInProgress)
            {
                check.BlockReason = Lexicon.Get("settings.firmware.already_in_progress");
                return check;
            }

            if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
            {
                check.BlockReason = "The firmware file could not be found.";
                return check;
            }

            try
            {
                var info = new System.IO.FileInfo(path);
                check.FileName = info.Name;
                check.SizeBytes = info.Length;

                if (info.Length == 0)
                {
                    check.BlockReason = "The firmware file is empty.";
                    return check;
                }

                // Hash the whole file. On a ~60 MB image this is fast, and it doubles
                // as proof the file is readable end to end before FlexLib re-reads it.
                using (var sha = System.Security.Cryptography.SHA256.Create())
                using (var fs = System.IO.File.OpenRead(path))
                {
                    byte[] hash = sha.ComputeHash(fs);
                    check.ActualSha256 = Convert.ToHexString(hash).ToLowerInvariant();
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLine($"PreflightFirmwareUpdate: {ex.Message}", TraceLevel.Error);
                check.BlockReason = "The firmware file could not be read: " + ex.Message;
                return check;
            }

            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                string expected = expectedSha256.Trim().ToLowerInvariant();
                if (!string.Equals(expected, check.ActualSha256, StringComparison.Ordinal))
                {
                    check.BlockReason =
                        "The firmware file does not match its expected checksum. " +
                        "Do not send it to the radio — download it again.";
                    return check;
                }
            }
            else
            {
                check.Warnings.Add(
                    "No expected checksum was supplied, so the file's integrity could not be confirmed.");
            }

            // Transmitting during an update is a bad idea and easy to rule out.
            try
            {
                if (theRadio.Mox)
                {
                    check.BlockReason = "The radio is transmitting. Stop transmitting before updating firmware.";
                    return check;
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLine($"PreflightFirmwareUpdate: Mox read failed: {ex.Message}", TraceLevel.Error);
            }

            // Other clients don't block the update, but the user should know they're
            // about to take the radio away from someone.
            var others = OtherConnectedStations;
            if (others.Count > 0)
            {
                check.Warnings.Add(
                    "Other stations are connected and will lose the radio: " + string.Join(", ", others));
            }
            // Only clients the radio has confirmed are named above; the ones a
            // list or a broadcast reported are named here instead, as possibly
            // affected, and never in both (#634, Track L7).
            var companyCaveat = UnconfirmedCompanyCaveat;
            if (companyCaveat != null) check.Warnings.Add(companyCaveat);

            check.CanProceed = true;
            return check;
        }

        /// <summary>The firmware version the radio is currently running.</summary>
        public string RadioFirmwareVersion
        {
            get
            {
                try
                {
                    if (theRadio == null || theRadio.Version == 0) return string.Empty;
                    return Flex.Util.FlexVersion.ToString(theRadio.Version);
                }
                catch { return string.Empty; }
            }
        }

        /// <summary>
        /// The firmware version in the vendored FlexLib's generated
        /// <c>FirmwareRequiredVersion</c>.
        ///
        /// FlexLib demands an <b>exact</b> match — `_version != _req_version` sets
        /// UpdateRequired — so this is not a floor, it is a specific build. It is
        /// a vendor constant, NOT a statement of what this app needs: it reads
        /// 3.3.32.8203 and did not move when main vendored FlexLib 4.2.20 on
        /// 2026-08-11 (the file has one commit, the v4.0.1 drop). Do not read it
        /// as "behind because main vendors an older FlexLib"; that was this
        /// comment's explanation until #438 and stopped being true that day.
        /// Radio Setup names it as what the library's own version check looks
        /// for, never as a firmware this app was made against (#1071; until
        /// then its sentence said "this build ... was made against firmware",
        /// which this comment already called untrue). The comparison stays,
        /// because it is what decides whether the suppress button is shown and
        /// FlexLib really does mark any difference as needing an update. The
        /// Fixer report no longer prints it.
        /// </summary>
        public static string LibraryExpectedFirmwareVersion
        {
            get
            {
                try { return Flex.Util.FlexVersion.ToString(FirmwareRequiredVersion.RequiredVersion); }
                catch { return string.Empty; }
            }
        }

        /// <summary>
        /// True when the radio's firmware differs from what this build of FlexLib
        /// expects.
        ///
        /// Important: this does <b>not</b> block connecting. FlexLib only uses the
        /// mismatch to set <c>ConnectedState</c> to "Update" — nothing in
        /// <c>Connect()</c> refuses, and JJ Flex does not gate on it either. So a
        /// mismatch is worth reporting and is not worth panicking about.
        /// </summary>
        public bool FirmwareDiffersFromLibraryExpectation
        {
            get
            {
                try
                {
                    return theRadio != null
                        && theRadio.Version != 0
                        && theRadio.Version != FirmwareRequiredVersion.RequiredVersion;
                }
                catch { return false; }
            }
        }

        /// <summary>
        /// True when FlexRadio's own developer bypass file is present, which makes
        /// FlexLib skip the exact-version check entirely.
        ///
        /// The file is a marker only — its contents are never read. Path:
        /// <c>%APPDATA%\FlexRadio Systems\smoothlake_dev</c>. Surfaced so the UI can
        /// explain why a version mismatch is or is not being reported.
        /// </summary>
        public static bool FirmwareVersionCheckBypassed
        {
            get
            {
                try { return Radio.SmoothlakeDevFileExists(); }
                catch { return false; }
            }
        }

        /// <summary>
        /// Create FlexRadio's developer bypass file so FlexLib stops flagging a
        /// firmware mismatch. Returns the path on success, empty on failure.
        ///
        /// This suppresses a label, not a safety check — FlexLib never refused to
        /// connect on version mismatch in the first place. It exists so a radio
        /// running newer firmware than the vendored library expects stops presenting
        /// itself as needing an update.
        /// </summary>
        public static string CreateFirmwareVersionCheckBypass()
        {
            try
            {
                string dir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "FlexRadio Systems");
                System.IO.Directory.CreateDirectory(dir);
                string path = System.IO.Path.Combine(dir, "smoothlake_dev");
                if (!System.IO.File.Exists(path)) System.IO.File.WriteAllText(path, string.Empty);
                Tracing.TraceLine($"CreateFirmwareVersionCheckBypass: {path}", TraceLevel.Info);
                return path;
            }
            catch (Exception ex)
            {
                Tracing.TraceLine($"CreateFirmwareVersionCheckBypass: {ex.Message}", TraceLevel.Error);
                return string.Empty;
            }
        }

        /// <summary>
        /// Send a firmware image to the radio. Call
        /// <see cref="PreflightFirmwareUpdate"/> first and only call this when it
        /// reports CanProceed.
        ///
        /// Returns as soon as the transfer has been handed to FlexLib — the vendor
        /// provides no completion callback (4.1.x ran it on its own thread; 4.2.x
        /// and later return a Task, but it resolves ~5 seconds after the bytes are
        /// sent, not when the radio has applied anything). Track real progress with
        /// <see cref="WatchFirmwareUpdateAsync"/>, which watches discovery across
        /// the reboot.
        ///
        /// <para>Sent through FlexLib's <c>SendUpdateFileOrThrow</c>, the
        /// reporting entry point FlexLib 4.3.19 added. Its older
        /// <c>SendUpdateFile</c> now wraps that one and swallows every failure,
        /// including the radio refusing <c>file filename</c> or
        /// <c>file upload</c>, which 4.2.20 still let fault the task; on it a
        /// refused update was never announced (4.3 step 2 repair 1). A task that
        /// completes is still not evidence the radio installed anything:
        /// discovery remains the completion check.</para>
        ///
        /// <para><b>One attempt per radio at a time</b> (repair 3). An attempt
        /// lives from here until its watch ends, or, if nobody watches it, while
        /// its transfer runs and for <see cref="UnwatchedAttemptLife"/>; a send
        /// that fails before any of the image could reach the radio ends it at
        /// once, so a retry is possible. While one lives, a second call is
        /// refused, said, and changes nothing of the first. Each attempt owns its
        /// own settle, restart exemption, fault callback and watch lines, so an
        /// older one can never clear or overwrite a newer one's.</para>
        /// </summary>
        /// <param name="path">Firmware image to send.</param>
        /// <param name="onTransferFault">
        /// Called if the transfer fails once the image may have started to move
        /// (on a worker thread; or on the calling thread, before this returns, if
        /// FlexLib's task had already failed when it came back): the upload connection or the copy itself fails
        /// (e.g. the radio resets the socket mid-upload while entering update
        /// mode), so whether the radio installed anything is uncertain and
        /// discovery keeps watching. The argument is the low-level exception
        /// message. The announcement is spoken here either way; the callback is
        /// for UI text.
        /// <para>NOT called for a send that failed before any of the image could
        /// reach the radio (4.3 step 2 repair 2): the image is missing, the radio
        /// refuses <c>file filename</c> or <c>file upload</c>, the command never
        /// leaves this machine, or the radio's upload port will not parse. That is
        /// said here in its own words, and reported as
        /// <see cref="FirmwareSendResult.NotSent"/> through
        /// <see cref="LastFirmwareSend"/> and the watcher, which ends at once.</para>
        /// </param>
        /// <returns>
        /// <see cref="GuardedOutcome.Done"/> if the transfer was started;
        /// <see cref="GuardedOutcome.Refused"/> when the change-nothing hold
        /// declined it and has already said so, so the caller says nothing
        /// more (#486); <see cref="GuardedOutcome.Failed"/> otherwise,
        /// including the SmartLink refusal and the attempt-in-progress refusal
        /// below, which speak their own reason (the latter is kept in
        /// <see cref="LastFirmwareStartRefusal"/> for the caller's text).
        /// </returns>
        public GuardedOutcome BeginFirmwareUpdate(string path, Action<string> onTransferFault = null)
        {
            _lastFirmwareSend = null; _lastFirmwareAttempt = null; LastFirmwareStartRefusal = null;
            if (theRadio == null || !IsConnected)
            {
                Tracing.TraceLine("BeginFirmwareUpdate: no radio connected", TraceLevel.Error);
                return GuardedOutcome.Failed;
            }
            // Belt to the preflight's braces: this method is public and the
            // preflight is advisory, so the write refuses on its own.
            if (GuardRefuses("settings.guard.action.firmware")) return GuardedOutcome.Refused;

            // #404, same reasoning as the preflight's WAN block. This method is
            // public and the preflight can be skipped, so the transport fact is
            // asserted at the write too. Spoken as well as traced: a refusal
            // the operator cannot hear is indistinguishable from a click that
            // did not register.
            if (IsWanConnection)
            {
                string why = Lexicon.Get("settings.radio.firmware.smartlink_cannot_carry");
                Tracing.TraceLine("BeginFirmwareUpdate: refused, connection is over SmartLink",
                    TraceLevel.Error);
                ScreenReaderOutput.Speak(why, VerbosityLevel.Critical, interrupt: true);
                return GuardedOutcome.Failed;
            }

            Radio sending = theRadio;
            if (!TryAdmitFirmwareAttempt(sending, out FirmwareAttempt attempt))
            {
                string busy = Lexicon.Get("settings.firmware.already_in_progress");
                Tracing.TraceLine("BeginFirmwareUpdate: refused, a firmware attempt on this radio is still live",
                    TraceLevel.Error);
                LastFirmwareStartRefusal = busy;
                ScreenReaderOutput.Speak(busy, VerbosityLevel.Critical, interrupt: true,
                    subject: SpeechSubject.FirmwareSendAlreadyInProgress);
                return GuardedOutcome.Failed;
            }

            try
            {
                Tracing.TraceLine($"BeginFirmwareUpdate: attempt {attempt.Id} sending {path}", TraceLevel.Info);
                // Before the send, so the restart it causes is never read as a
                // drop. It exempts nothing on its own: FlexLib must ALSO report
                // the radio updating. See _firmwareUpdateSent. Owned by this
                // attempt: only its own settle may clear it (repair 3).
                _firmwareUpdateSentFor = attempt.Id;
                _firmwareUpdateSent = true;
                // FlexLib 4.2.x made this async Task where 4.1.x was fire-and-forget
                // void. Completion is still watched via discovery, not this task —
                // but a faulted transfer must be said out loud instead of letting
                // the UI sit on "sending" (live run 2026-08-05: radio RST the
                // upload socket 1.4s in and the flow sailed on to "waiting for
                // restart"). A fault does not by itself prove the image never
                // arrived: one during the transfer leaves that uncertain, which is
                // why discovery keeps watching (repair 2).
                //
                // SendUpdateFileOrThrow, never SendUpdateFile: from 4.3.19 the
                // latter catches EVERYTHING its strict twin throws, so a radio
                // refusing the file commands completed the task successfully and
                // nothing was said. Pinned by FirmwareSendFailureTests.
                //
                // One settle for EVERY outcome, not only a fault: a task that
                // completes successfully is not evidence the radio installed
                // anything, and each completion has to settle the exemption flag.
                //
                // A task that has ALREADY failed when it comes back (a missing
                // image, a command refused on this machine) is settled here,
                // before this returns, so the caller can see the send was refused
                // before it says "sending" over the refusal (repair 2, Codex's
                // finding 3). Anything still running is settled on the pool, never
                // inline on whichever thread completes it (a radio reply arrives
                // on the command reader).
                Task transfer = sending.SendUpdateFileOrThrow(path);
                Task<FirmwareSendOutcome> outcome = transfer.IsCompleted
                    ? Task.FromResult(settleFirmwareSend(sending, attempt, transfer, onTransferFault))
                    : transfer.ContinueWith(t => settleFirmwareSend(sending, attempt, t, onTransferFault), TaskScheduler.Default);
                attempt.Outcome = outcome;
                _lastFirmwareAttempt = attempt;
                _lastFirmwareSend = outcome;
                _firmwareTransferSettled = outcome;
                return GuardedOutcome.Done;
            }
            catch (Exception ex)
            {
                // Nothing was sent, so nothing is restarting, and the attempt is over.
                if (_firmwareUpdateSentFor == attempt.Id) _firmwareUpdateSent = false;
                attempt.MarkSettled(notSent: true);
                Tracing.TraceLine($"BeginFirmwareUpdate: {ex.Message}", TraceLevel.Error);
                return GuardedOutcome.Failed;
            }
        }

        /// <summary>
        /// One firmware attempt on one radio, from <see cref="BeginFirmwareUpdate"/>
        /// to the end of its watch (repair 3). Its identity is what lets every
        /// late callback ask "is this still mine?".
        /// </summary>
        public sealed class FirmwareAttempt
        {
            private static long s_next;
            private readonly object _gate = new object();
            private bool _settled, _notSent, _watched, _watchEnded;

            internal FirmwareAttempt(string radioKey, DateTime begunUtc)
            {
                Id = Interlocked.Increment(ref s_next);
                RadioKey = radioKey ?? string.Empty;
                BegunUtc = begunUtc;
            }

            /// <summary>Unique for the process.</summary>
            public long Id { get; }
            internal string RadioKey { get; }
            internal DateTime BegunUtc { get; }
            /// <summary>The send's outcome, completing when it is settled.</summary>
            public Task<FirmwareSendOutcome> Outcome { get; internal set; }

            internal void MarkSettled(bool notSent) { lock (_gate) { _settled = true; _notSent |= notSent; } }
            /// <summary>A watch now follows this attempt; false if one already did.</summary>
            internal bool MarkWatched() { lock (_gate) { bool first = !_watched; _watched = true; return first; } }
            internal void MarkWatchEnded() { lock (_gate) _watchEnded = true; }

            /// <summary>
            /// True while this attempt may still send or install: its watch runs,
            /// or its transfer has not settled, or nobody watches it yet. A send
            /// that failed before anything moved is never live. The last two are
            /// bounded by <see cref="UnwatchedAttemptLife"/>, so a transfer that
            /// never answers cannot hold the radio forever.
            /// </summary>
            internal bool IsLiveAt(DateTime nowUtc)
            {
                lock (_gate)
                {
                    if (_notSent) return false;
                    if (_watched && !_watchEnded) return true;
                    bool young = nowUtc - BegunUtc < UnwatchedAttemptLife;
                    if (!_settled) return young;
                    return !_watched && young;
                }
            }
        }

        /// <summary>
        /// How long an attempt nobody watches, or whose transfer never settles,
        /// holds its radio: the watch's own two ceilings (five minutes to leave,
        /// fifteen to return).
        /// </summary>
        internal static readonly TimeSpan UnwatchedAttemptLife = TimeSpan.FromMinutes(20);

        private static readonly object s_firmwareAttemptGate = new object();
        /// <summary>The newest attempt per radio serial, live or not.</summary>
        private static readonly Dictionary<string, FirmwareAttempt> s_latestFirmwareAttempt =
            new Dictionary<string, FirmwareAttempt>(StringComparer.OrdinalIgnoreCase);

        private static string FirmwareRadioKey(Radio radio)
        {
            try { return radio?.Serial ?? string.Empty; } catch { return string.Empty; }
        }

        /// <summary>
        /// Admit a new attempt on <paramref name="radio"/>, or refuse while the
        /// newest one there is live. Keyed by serial, so it holds across a
        /// reconnect, and per radio, so other radios are not held up.
        /// </summary>
        internal static bool TryAdmitFirmwareAttempt(Radio radio, out FirmwareAttempt attempt)
        {
            string key = FirmwareRadioKey(radio);
            DateTime now = DateTime.UtcNow;
            lock (s_firmwareAttemptGate)
            {
                if (s_latestFirmwareAttempt.TryGetValue(key, out var newest) && newest.IsLiveAt(now))
                {
                    attempt = null;
                    return false;
                }
                attempt = new FirmwareAttempt(key, now);
                s_latestFirmwareAttempt[key] = attempt;
                return true;
            }
        }

        /// <summary>True while <paramref name="attempt"/> is the newest on its radio.</summary>
        internal static bool IsNewestFirmwareAttempt(FirmwareAttempt attempt)
        {
            if (attempt == null) return true;
            lock (s_firmwareAttemptGate)
                return s_latestFirmwareAttempt.TryGetValue(attempt.RadioKey, out var newest)
                    && ReferenceEquals(newest, attempt);
        }

        /// <summary>True while a firmware attempt on the connected radio is live; Send stays disabled.</summary>
        public bool FirmwareUpdateInProgress
        {
            get
            {
                Radio radio = theRadio;
                if (radio == null) return false;
                lock (s_firmwareAttemptGate)
                    return s_latestFirmwareAttempt.TryGetValue(FirmwareRadioKey(radio), out var newest)
                        && newest.IsLiveAt(DateTime.UtcNow);
            }
        }

        private FirmwareAttempt _lastFirmwareAttempt;

        /// <summary>The attempt the last <see cref="BeginFirmwareUpdate"/> started; null if it started none.</summary>
        public FirmwareAttempt LastFirmwareAttempt => _lastFirmwareAttempt;

        /// <summary>
        /// The sentence said when the last <see cref="BeginFirmwareUpdate"/> was
        /// refused because an attempt was still live; null otherwise.
        /// </summary>
        public string LastFirmwareStartRefusal { get; private set; }

        /// <summary>How a firmware send ended, as far as this machine can know.</summary>
        public enum FirmwareSendResult
        {
            /// <summary>FlexLib finished the transfer. Discovery says whether the radio installed it.</summary>
            Transferred,
            /// <summary>Failed before any of the image could reach the radio: nothing changed on it.</summary>
            NotSent,
            /// <summary>Failed once the image may have started to move: what the radio did is uncertain.</summary>
            TransferFailed,
        }

        /// <summary>The outcome of one firmware send.</summary>
        public sealed class FirmwareSendOutcome
        {
            public FirmwareSendOutcome(FirmwareSendResult result, string detail, string sentence)
            {
                Result = result;
                Detail = detail ?? string.Empty;
                Sentence = sentence ?? string.Empty;
            }
            public FirmwareSendResult Result { get; }
            /// <summary>The low-level reason, empty when nothing failed.</summary>
            public string Detail { get; }
            /// <summary>What was said for it, empty when nothing was.</summary>
            public string Sentence { get; }
        }

        /// <summary>
        /// Cleared first thing in every <see cref="BeginFirmwareUpdate"/>, so a
        /// start that sends nothing leaves no outcome behind for a watcher to
        /// mistake for its own.
        /// </summary>
        private Task<FirmwareSendOutcome> _lastFirmwareSend;

        /// <summary>
        /// The most recent firmware send's outcome, completing when it is
        /// settled; null when the last <see cref="BeginFirmwareUpdate"/> did not
        /// start a send. Read straight after a Done start, it is already
        /// complete for a send refused on the spot.
        /// </summary>
        public Task<FirmwareSendOutcome> LastFirmwareSend => _lastFirmwareSend;

        /// <summary>
        /// The sentence already said for <paramref name="send"/> if it is known
        /// to have failed before any of the image could reach the radio; null
        /// while it is running or for any other outcome.
        /// </summary>
        public static string NotSentSentence(Task<FirmwareSendOutcome> send) =>
            send != null && send.Status == TaskStatus.RanToCompletion
                && send.Result?.Result == FirmwareSendResult.NotSent
                ? send.Result.Sentence
                : null;

        /// <summary>FlexLib's own message for a radio that names no usable upload port, thrown before the transfer.</summary>
        internal const string FlexLibNoUploadPortMessage = "Radio did not return a usable upload port";

        /// <summary>
        /// True when <paramref name="thrown"/> is one FlexLib's
        /// <c>SendUpdateFileOrThrow</c> raises BEFORE it sets its updating flag
        /// and opens the upload connection, so none of the image can have
        /// reached the radio. Anything not recognised counts as uncertain: a
        /// wrong "nothing changed" is worse than a cautious "watching".
        /// </summary>
        internal static bool NothingCouldHaveReachedTheRadio(Exception thrown) => thrown switch
        {
            FileNotFoundException => true,
            SmartSdrCommandErrorException => true,
            CommandNotSentException => true,
            // The transfer's own failure is an IOException WITH the cause
            // inside; the unusable port is one without, in FlexLib's words.
            IOException io => io.InnerException == null
                && io.Message.StartsWith(FlexLibNoUploadPortMessage, StringComparison.Ordinal),
            _ => false,
        };

        /// <summary>
        /// Settle one firmware send: say how it ended, tell the caller of an
        /// uncertain transfer fault, and settle the restart exemption.
        /// </summary>
        internal FirmwareSendOutcome settleFirmwareSend(Radio sending, FirmwareAttempt attempt, Task transfer, Action<string> onTransferFault)
        {
            try
            {
                if (!transfer.IsFaulted)
                {
                    attempt?.MarkSettled(notSent: false);
                    settleFirmwareExemption(sending, attempt, false);
                    return new FirmwareSendOutcome(FirmwareSendResult.Transferred, null, null);
                }

                Exception thrown = transfer.Exception?.InnerExceptions.Count == 1
                    ? transfer.Exception.InnerException
                    : transfer.Exception;
                string detail = transfer.Exception?.GetBaseException().Message ?? Lexicon.Get("settings.firmware.unknown_error");

                if (NothingCouldHaveReachedTheRadio(thrown))
                {
                    Tracing.TraceLine($"BeginFirmwareUpdate: not sent, failed before the transfer ({thrown?.GetType().Name}): {detail}", TraceLevel.Error);
                    string sentence = Lexicon.Get("settings.firmware.not_sent", ("detail", detail));
                    // Ended before it is said, so the retry it invites is admitted.
                    attempt?.MarkSettled(notSent: true);
                    ScreenReaderOutput.Speak(sentence, VerbosityLevel.Critical, interrupt: true,
                        subject: SpeechSubject.FirmwareSendNotSent);
                    settleFirmwareExemption(sending, attempt, true);
                    return new FirmwareSendOutcome(FirmwareSendResult.NotSent, detail, sentence);
                }

                attempt?.MarkSettled(notSent: false);
                Tracing.TraceLine($"BeginFirmwareUpdate: transfer task faulted: {detail}", TraceLevel.Error);
                string spoken = Lexicon.Get("settings.firmware.transfer_fault");
                ScreenReaderOutput.Speak(spoken, VerbosityLevel.Critical, true);
                // Only for the attempt the caller is still showing (repair 3).
                try { if (IsNewestFirmwareAttempt(attempt)) onTransferFault?.Invoke(detail); }
                catch (Exception cbEx) { Tracing.TraceLine($"BeginFirmwareUpdate: fault callback threw: {cbEx.Message}", TraceLevel.Error); }
                settleFirmwareExemption(sending, attempt, true);
                return new FirmwareSendOutcome(FirmwareSendResult.TransferFailed, detail, spoken);
            }
            catch (Exception ex)
            {
                // Never leave the outcome faulted: the watcher reads it.
                Tracing.TraceLine($"BeginFirmwareUpdate: settling the send threw: {ex.Message}", TraceLevel.Error);
                try { attempt?.MarkSettled(notSent: false); settleFirmwareExemption(sending, attempt, true); } catch { }
                return new FirmwareSendOutcome(FirmwareSendResult.TransferFailed, ex.Message, null);
            }
        }

        /// <summary>
        /// The firmware transfer's task has completed, one way or another.
        /// Keep the exemption only if FlexLib confirms the radio is updating;
        /// otherwise nothing is restarting and a later fall of this connection
        /// is a drop (Sol's review of H3, finding 6).
        ///
        /// <para>Through <c>SendUpdateFileOrThrow</c> (FlexLib 4.3.19) a missing
        /// file, a refused file command, an upgrade port it cannot parse and a
        /// failed transfer all FAULT the task — the last after FlexLib clears
        /// its own updating flag. Until 4.3.19 the app called
        /// <c>SendUpdateFile</c>, whose task completed SUCCESSFULLY on most of
        /// those, which is why the success branch still checks FlexLib's flag
        /// rather than trusting the completion. Only a real transfer leaves that
        /// flag set, and then the restart that follows spends the exemption in
        /// <see cref="archiveIfOurConnectionDropped"/>.</para>
        /// </summary>
        private void settleFirmwareExemption(Radio sending, FirmwareAttempt attempt, bool faulted)
        {
            // Only the attempt that set the exemption may clear it (repair 3): an
            // older attempt settling late must not unprotect a newer one's restart.
            if (attempt != null && _firmwareUpdateSentFor != attempt.Id)
            {
                Tracing.TraceLine($"BeginFirmwareUpdate: attempt {attempt.Id} settled, the exemption belongs to attempt {_firmwareUpdateSentFor}; left as it is",
                    TraceLevel.Info);
                return;
            }
            if (!faulted && RadioReportsUpdating(sending))
            {
                Tracing.TraceLine(
                    "BeginFirmwareUpdate: transfer finished and FlexLib reports the radio updating — its restart will not be archived as a drop",
                    TraceLevel.Info);
                return;
            }
            if (!_firmwareUpdateSent) return;
            _firmwareUpdateSent = false;
            Tracing.TraceLine(
                "BeginFirmwareUpdate: the transfer ended without an update in progress ("
                + (faulted ? "it faulted" : "FlexLib returned without an update in progress")
                + ") — a later loss of this connection is a drop again",
                TraceLevel.Warning);
        }

        /// <summary>
        /// True for the larger 8000-series radios, which take the FLEX-9600
        /// firmware image rather than the common FLEX-6x00 one. "BigBend" is
        /// FlexRadio's own internal codename for the platform.
        /// </summary>
        public bool RadioIsBigBend
        {
            get { try { return theRadio != null && theRadio.IsBigBend; } catch { return false; } }
        }

        #region Firmware update watcher

        /// <summary>Where an in-progress firmware update has got to.</summary>
        public enum FirmwareUpdatePhase
        {
            /// <summary>Image handed to FlexLib; radio still answering.</summary>
            Sending,
            /// <summary>The radio has dropped off the network. This is the expected, healthy sign that it took the image.</summary>
            RadioRestarting,
            /// <summary>The radio is back and reporting a version.</summary>
            RadioReturned,
            /// <summary>Back on a new version. Done.</summary>
            Verified,
            /// <summary>Back on the same version it started with — the update did not take.</summary>
            VersionUnchanged,
            /// <summary>Never left, or never came back, inside the time allowed.</summary>
            TimedOut,
            /// <summary>
            /// The send failed before any of the image could reach the radio, so
            /// nothing will restart. Terminal, and already said by the send.
            /// </summary>
            NotSent,
        }

        public sealed class FirmwareUpdateProgress
        {
            public FirmwareUpdatePhase Phase { get; set; }
            public string Message { get; set; } = string.Empty;
            /// <summary>Version the radio was running before the update.</summary>
            public string PreviousVersion { get; set; } = string.Empty;
            /// <summary>Version now reported, once it is back.</summary>
            public string CurrentVersion { get; set; } = string.Empty;
            public bool IsTerminal { get; set; }
        }

        /// <summary>
        /// Watch a firmware update through to a verified answer.
        ///
        /// This exists because FlexLib's send cannot say whether the radio
        /// INSTALLED anything. Its task resolves about five seconds after the
        /// bytes go, and through <c>SendUpdateFileOrThrow</c> (4.3.19) it faults
        /// when the send fails, but a completed task only means the bytes left.
        /// (Until 4.3.19 the app called <c>SendUpdateFile</c>: in 4.2.20 a refused
        /// <c>file filename</c> or <c>file upload</c> faulted it, while a missing
        /// file, an unusable upload port and a failed transfer were swallowed.)
        /// Without this the honest thing the UI could say was "sent, good luck".
        ///
        /// <para>It follows the attempt <see cref="BeginFirmwareUpdate"/> started
        /// last (<see cref="LastFirmwareAttempt"/>), so start it straight after a
        /// Done start; the attempt then lives until this watch ends. If that send
        /// fails before any of the image could reach the radio, nothing will
        /// restart: the watch ends at once, in whichever phase it is, with a
        /// terminal <see cref="FirmwareUpdatePhase.NotSent"/> carrying the
        /// sentence the send already said, and says nothing more (repairs 2 and
        /// 3). A send that failed during the transfer is uncertain, so discovery
        /// keeps watching. Until the send's replies are in, the first line says
        /// the firmware is being sent, never that it was sent; "sent" follows
        /// only a finished transfer. A watch whose attempt is no longer the newest
        /// on its radio reports nothing more and ends.</para>
        ///
        /// So instead of waiting to be told, watch the radio. Discovery packets
        /// carry the firmware version and arrive with no connection at all, which
        /// is what makes this work across the reboot — <c>theRadio</c> is useless
        /// once the radio drops, but <c>API.RadioList</c> keeps seeing it come back.
        ///
        /// The shape of a healthy update is: radio answers, radio disappears
        /// (this is the good sign, not a fault), radio reappears on a different
        /// version. Two failures are distinguishable and worth distinguishing:
        /// never disappearing means the upload silently did nothing, and coming
        /// back on the same version means it was rejected. Both are far more
        /// useful than a timeout.
        ///
        /// Runs on a background task and survives the dialog that started it, so
        /// the result still gets announced if the user closes Settings and goes to
        /// make coffee.
        /// </summary>
        /// <param name="serial">Radio serial to watch. Survives the connection dropping.</param>
        /// <param name="previousVersion">Version before the update, for comparison.</param>
        /// <param name="onProgress">Called on every phase change. May be null.</param>
        /// <param name="speakResult">Announce the terminal result at Critical verbosity.</param>
        public Task WatchFirmwareUpdateAsync(
            string serial,
            string previousVersion,
            Action<FirmwareUpdateProgress> onProgress = null,
            bool speakResult = true,
            System.Threading.CancellationToken cancellationToken = default)
            // The attempt this watch follows, taken now: the caller starts the
            // watch straight after BeginFirmwareUpdate returned Done.
            => watchFirmwareAttempt(_lastFirmwareAttempt, serial, previousVersion, onProgress, speakResult, cancellationToken);

        /// <summary>How often the watch looks at discovery. Tests shorten it.</summary>
        internal static TimeSpan FirmwareWatchPollInterval = TimeSpan.FromSeconds(5);

        /// <summary>
        /// The watch of one attempt (repair 3). Null <paramref name="attempt"/>
        /// watches discovery alone, as before attempts existed.
        /// </summary>
        internal Task watchFirmwareAttempt(
            FirmwareAttempt attempt,
            string serial,
            string previousVersion,
            Action<FirmwareUpdateProgress> onProgress,
            bool speakResult,
            System.Threading.CancellationToken cancellationToken)
        {
            // Generous ceilings. A normal update is a few minutes; being wrong in
            // the impatient direction means announcing failure on a radio that was
            // going to come back fine.
            TimeSpan maxWaitToLeave = TimeSpan.FromMinutes(5);
            TimeSpan maxWaitToReturn = TimeSpan.FromMinutes(15);
            TimeSpan pollInterval = FirmwareWatchPollInterval;
            Task<FirmwareSendOutcome> send = attempt?.Outcome;
            // From here the attempt lives until this watch ends (in the finally
            // below, which always runs: the token is not handed to Task.Run, so a
            // watch cancelled before it starts still ends its attempt).
            attempt?.MarkWatched();

            return Task.Run(async () =>
            {
                bool ended = false;

                void Report(FirmwareUpdatePhase phase, string message, string current = "", bool terminal = false, bool speak = true)
                {
                    // Only the newest attempt on the radio may write the line or
                    // speak: an older watch going on late must never cover a newer
                    // attempt's words (repair 3).
                    if (!IsNewestFirmwareAttempt(attempt))
                    {
                        Tracing.TraceLine($"WatchFirmwareUpdate: attempt {attempt.Id} is no longer the newest on its radio; {phase} not reported", TraceLevel.Info);
                        ended = true;
                        return;
                    }
                    var p = new FirmwareUpdateProgress
                    {
                        Phase = phase,
                        Message = message,
                        PreviousVersion = previousVersion,
                        CurrentVersion = current,
                        IsTerminal = terminal,
                    };
                    // Ended BEFORE anyone hears of it, so a caller re-enabling Send
                    // on the terminal line finds the radio free.
                    if (terminal) { ended = true; attempt?.MarkWatchEnded(); }
                    Tracing.TraceLine($"WatchFirmwareUpdate: {phase} — {message}", TraceLevel.Info);
                    try { onProgress?.Invoke(p); } catch (Exception ex) { Tracing.TraceLine($"WatchFirmwareUpdate: progress callback threw: {ex.Message}", TraceLevel.Error); }

                    if (terminal && speakResult && speak)
                        ScreenReaderOutput.Speak(message, VerbosityLevel.Critical, true);
                }

                // The send already said it; the watch only ends, with its words.
                void ReportNotSent(string sentence) =>
                    Report(FirmwareUpdatePhase.NotSent, sentence, previousVersion, terminal: true, speak: false);

                bool saidSent = false;

                // One poll's wait, watching the send as well (in EVERY phase):
                // true when the send turned out refused before anything moved and
                // the watch must end, or when the watch lost its attempt.
                async Task<bool> WaitOnePoll(bool waitingToLeave)
                {
                    Task delay = Task.Delay(pollInterval, cancellationToken);
                    if (send != null && !send.IsCompleted)
                        await Task.WhenAny(send, delay).ConfigureAwait(false);
                    if (send != null && send.IsCompleted)
                    {
                        string refused = NotSentSentence(send);
                        if (refused != null) { ReportNotSent(refused); return true; }
                        bool transferred = send.Status == TaskStatus.RanToCompletion
                            && send.Result?.Result == FirmwareSendResult.Transferred;
                        send = null;
                        // "Sent" only now the bytes have gone, and only while that
                        // is still news (before the radio has left).
                        if (transferred && !saidSent && waitingToLeave)
                        {
                            saidSent = true;
                            Report(FirmwareUpdatePhase.Sending, Lexicon.Get("settings.firmware.sending"));
                        }
                    }
                    if (ended) return true;
                    await delay.ConfigureAwait(false);
                    return ended;
                }

                try
                {
                    string refusedAtOnce = NotSentSentence(send);
                    if (refusedAtOnce != null) { ReportNotSent(refusedAtOnce); return; }

                    // Until the send's replies are in, it is being sent, not sent;
                    // a transfer that already failed keeps the words it said.
                    FirmwareSendOutcome known = send != null && send.Status == TaskStatus.RanToCompletion ? send.Result : null;
                    bool sentAlready = send == null || known?.Result == FirmwareSendResult.Transferred;
                    saidSent = sentAlready || known != null;
                    Report(FirmwareUpdatePhase.Sending,
                        known?.Result == FirmwareSendResult.TransferFailed && !string.IsNullOrEmpty(known.Sentence)
                            ? known.Sentence
                            : Lexicon.Get(sentAlready ? "settings.firmware.sending" : "settings.firmware.being_sent"));
                    if (ended) return;
                    if (send != null && send.IsCompleted) send = null;

                    // Phase 1 — wait for the radio to drop off the network, or for
                    // the send to fail before anything reached it.
                    var start = DateTime.UtcNow;
                    bool left = false;
                    while (DateTime.UtcNow - start < maxWaitToLeave)
                    {
                        if (cancellationToken.IsCancellationRequested) return;
                        if (await WaitOnePoll(waitingToLeave: true).ConfigureAwait(false)) return;
                        if (FindDiscoveredRadio(serial) == null) { left = true; break; }
                    }

                    if (!left)
                    {
                        Report(FirmwareUpdatePhase.TimedOut,
                            Lexicon.Get("settings.firmware.never_restarted", ("previousVersion", previousVersion)),
                            previousVersion, terminal: true);
                        return;
                    }

                    Report(FirmwareUpdatePhase.RadioRestarting,
                        Lexicon.Get("settings.firmware.restarting"));
                    if (ended) return;

                    // Phase 2 — wait for it to come back and tell us its version,
                    // still ending at once if the send proves refused (repair 3).
                    start = DateTime.UtcNow;
                    while (DateTime.UtcNow - start < maxWaitToReturn)
                    {
                        if (cancellationToken.IsCancellationRequested) return;
                        if (await WaitOnePoll(waitingToLeave: false).ConfigureAwait(false)) return;

                        var found = FindDiscoveredRadio(serial);
                        if (found == null) continue;

                        string current = string.Empty;
                        try
                        {
                            if (found.Version != 0) current = Flex.Util.FlexVersion.ToString(found.Version);
                        }
                        catch { }

                        // Seen again but not yet reporting a version — keep waiting
                        // rather than declaring an unknown result.
                        if (string.IsNullOrEmpty(current)) continue;

                        if (!string.IsNullOrEmpty(previousVersion)
                            && string.Equals(current, previousVersion, StringComparison.OrdinalIgnoreCase))
                        {
                            Report(FirmwareUpdatePhase.VersionUnchanged,
                                Lexicon.Get("settings.firmware.version_unchanged", ("current", current)),
                                current, terminal: true);
                            return;
                        }

                        Report(FirmwareUpdatePhase.Verified,
                            Lexicon.Get("settings.firmware.verified", ("current", current)),
                            current, terminal: true);
                        return;
                    }

                    Report(FirmwareUpdatePhase.TimedOut,
                        Lexicon.Get("settings.firmware.not_returned"),
                        terminal: true);
                }
                catch (OperationCanceledException)
                {
                    Tracing.TraceLine("WatchFirmwareUpdate: cancelled", TraceLevel.Info);
                }
                catch (Exception ex)
                {
                    Tracing.TraceLine($"WatchFirmwareUpdate: {ex.Message}", TraceLevel.Error);
                }
                finally
                {
                    attempt?.MarkWatchEnded();
                }
            });
        }

        /// <summary>
        /// Look for a radio by serial in FlexLib's discovery list. Works with no
        /// connection — discovery packets carry the version, which is the whole
        /// reason the watcher can see across a reboot.
        /// </summary>
        private static Radio FindDiscoveredRadio(string serial)
        {
            try
            {
                foreach (var r in API.RadioList)
                {
                    if (r != null && string.Equals(r.Serial, serial, StringComparison.OrdinalIgnoreCase))
                        return r;
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLine($"FindDiscoveredRadio: {ex.Message}", TraceLevel.Error);
            }
            return null;
        }

        #endregion

        /// <summary>
        /// True when the radio reports it is in the middle of applying an update, or
        /// has fallen into recovery after a failed one. Recovery is retryable by
        /// sending the same image again — no physical access required, which is the
        /// whole reason it's surfaced.
        /// </summary>
        public bool IsInRecoveryState
        {
            get
            {
                try
                {
                    return theRadio != null
                        && string.Equals(theRadio.ConnectedState, "Update", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(theRadio.Status, "Recovery", StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                    return false;
                }
            }
        }

        #endregion
    }
}
