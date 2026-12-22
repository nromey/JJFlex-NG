#define CWMonitor
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using JJFlexUpdater.Firmware;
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

            if (WrongFirmwareFamily(path) is string wrongFamily)
            {
                check.BlockReason = wrongFamily;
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

        /// <summary>
        /// The refusal for an image whose file name says it is for another family
        /// of radio than the connected one; null when it matches, or names no
        /// family we know (4.3 step 2 repair 5). FlexLib checks neither, and what a
        /// radio does with the other family's image has not been measured.
        /// </summary>
        private string WrongFirmwareFamily(string path)
        {
            string image = FirmwareCatalog.FamilyOfImage(Path.GetFileName(path));
            string radio = FirmwareCatalog.FamilyForModel(RadioModel, RadioIsBigBend);
            return image.Length == 0 || image == radio
                ? null
                : Lexicon.Get("settings.firmware.wrong_family", ("imageFamily", image), ("radioFamily", radio));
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
        /// <para><b>One attempt per radio at a time</b> (repairs 3 and 4). An
        /// attempt holds its radio from here until FlexLib's send has settled AND
        /// its watch has ended or never started; see <see cref="FirmwareAttempt"/>.
        /// While one does, a second call is refused, said, and changes nothing of
        /// the first. The caller hands <paramref name="attempt"/> to
        /// <see cref="WatchFirmwareUpdateAsync"/>.</para>
        /// </summary>
        /// <param name="path">Firmware image to send.</param>
        /// <param name="attempt">The attempt this call started; null unless it returns Done.</param>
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
        /// <see cref="FirmwareAttempt.Outcome"/> and the watcher, which ends at once.</para>
        /// </param>
        /// <returns>
        /// <see cref="GuardedOutcome.Done"/> if the transfer was started;
        /// <see cref="GuardedOutcome.Refused"/> when the change-nothing hold
        /// declined it and has already said so, so the caller says nothing
        /// more (#486); <see cref="GuardedOutcome.Failed"/> otherwise,
        /// including the SmartLink, wrong-family and attempt-in-progress refusals
        /// below, which speak their own reason (the last two are kept in
        /// <see cref="LastFirmwareStartRefusal"/> for the caller's text).
        /// </returns>
        public GuardedOutcome BeginFirmwareUpdate(string path, out FirmwareAttempt attempt, Action<string> onTransferFault = null)
        {
            attempt = null; LastFirmwareStartRefusal = null;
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

            // Asked again at the write: the radio can have changed since the
            // preflight, which this public method does not depend on (repair 5).
            if (WrongFirmwareFamily(path) is string wrongFamily)
            {
                Tracing.TraceLine($"BeginFirmwareUpdate: refused, {Path.GetFileName(path)} is for another family of radio than {RadioModel}",
                    TraceLevel.Error);
                LastFirmwareStartRefusal = wrongFamily;
                ScreenReaderOutput.Speak(wrongFamily, VerbosityLevel.Critical, interrupt: true,
                    subject: SpeechSubject.FirmwareSendWrongFamily);
                return GuardedOutcome.Failed;
            }

            Radio sending = theRadio;
            if (!TryAdmitFirmwareAttempt(sending, out FirmwareAttempt admitted))
            {
                string busy = Lexicon.Get("settings.firmware.already_in_progress");
                Tracing.TraceLine("BeginFirmwareUpdate: refused, a firmware attempt still holds this radio",
                    TraceLevel.Error);
                LastFirmwareStartRefusal = busy;
                ScreenReaderOutput.Speak(busy, VerbosityLevel.Critical, interrupt: true,
                    subject: SpeechSubject.FirmwareSendAlreadyInProgress);
                return GuardedOutcome.Failed;
            }

            Tracing.TraceLine($"BeginFirmwareUpdate: attempt {admitted.Id} sending {path}", TraceLevel.Info);
            // Before the send, so the restart it causes is never read as a
            // drop. It exempts nothing on its own: FlexLib must ALSO report
            // the radio updating. See _firmwareUpdateSent. Owned by this
            // attempt: only its own settle may clear it (repair 3).
            lock (s_firmwareAttemptGate)
            {
                _firmwareUpdateSentFor = admitted.Id;
                _firmwareUpdateSent = true;
            }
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
            // nothing was said. Pinned by FirmwareSendFailureTests. It is async,
            // so whatever it throws is in the task, never thrown here.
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
            admitted.Outcome = transfer.IsCompleted
                ? Task.FromResult(settleFirmwareSend(sending, admitted, transfer, onTransferFault))
                : transfer.ContinueWith(t => settleFirmwareSend(sending, admitted, t, onTransferFault), TaskScheduler.Default);
            attempt = admitted;
            return GuardedOutcome.Done;
        }

        /// <summary>
        /// One firmware attempt on one radio, from <see cref="BeginFirmwareUpdate"/>
        /// until it lets the radio go (repairs 3 and 4).
        /// </summary>
        /// <remarks>
        /// <para>It holds the radio until FlexLib's send task has settled AND its
        /// watch has ended or never started. Letting go is the LAST thing either
        /// half does, after everything it says and every state it changes, so an
        /// attempt can only speak, write a line or touch the restart exemption
        /// while no other can be admitted on that radio: there is never an older
        /// attempt to tell from a newer one.</para>
        ///
        /// <para><b>No clock frees it.</b> FlexLib's send takes no cancellation
        /// and its two replies have no timeout, so an unsettled task can still
        /// send, however old it is (Codex saw a twenty-one minute old one issue
        /// <c>file upload</c> beside its replacement). A disconnect does not
        /// prove otherwise either. It clears FlexLib's reply table, and a reply
        /// that had not arrived then never will; but <c>ParseReply</c> takes the
        /// handler out of that table before calling it, and the send resumes
        /// through the caller's synchronization context, so a reply already taken
        /// may still be waiting its turn. Resumed after <c>file filename</c>, it
        /// writes <c>file upload</c> to whatever connection the Radio has by
        /// then; resumed after <c>file upload</c>, it opens its own upload
        /// connection and never looks at the command one. Nothing FlexLib shows
        /// tells that from a send stranded for good, so both stay held, and the
        /// refusal says that restarting the app clears it.</para>
        /// </remarks>
        public sealed class FirmwareAttempt
        {
            private static long s_next;

            internal FirmwareAttempt(string radioSerial)
            {
                Id = Interlocked.Increment(ref s_next);
                RadioSerial = radioSerial ?? string.Empty;
            }

            /// <summary>Unique for the process.</summary>
            public long Id { get; }
            /// <summary>The radio it was sent to.</summary>
            public string RadioSerial { get; }
            /// <summary>
            /// The send's outcome. Completes once the send is settled and has said
            /// what it had to; never faults. Already complete, when
            /// <see cref="BeginFirmwareUpdate"/> returns, for a send refused on the spot.
            /// </summary>
            public Task<FirmwareSendOutcome> Outcome { get; internal set; }

            // Both under s_firmwareAttemptGate.
            internal bool Settled, Watched;
        }

        private static readonly object s_firmwareAttemptGate = new object();
        /// <summary>The attempt holding each radio, by serial. A radio not in it is free.</summary>
        private static readonly Dictionary<string, FirmwareAttempt> s_firmwareAttempts =
            new Dictionary<string, FirmwareAttempt>(StringComparer.OrdinalIgnoreCase);

        private static string FirmwareRadioKey(Radio radio)
        {
            try { return radio?.Serial ?? string.Empty; } catch { return string.Empty; }
        }

        /// <summary>
        /// Admit a new attempt on <paramref name="radio"/>, or refuse while one
        /// holds it. By serial, so it holds across a reconnect, and per radio, so
        /// other radios are not held up.
        /// </summary>
        internal static bool TryAdmitFirmwareAttempt(Radio radio, out FirmwareAttempt attempt)
        {
            attempt = new FirmwareAttempt(FirmwareRadioKey(radio));
            lock (s_firmwareAttemptGate)
                if (s_firmwareAttempts.TryAdd(attempt.RadioSerial, attempt)) return true;
            attempt = null;
            return false;
        }

        /// <summary>
        /// A watch starts on <paramref name="attempt"/>, which holds its radio
        /// (again, if its send settled before the watch began) until the watch ends. False if it is
        /// already watched or another attempt has the radio by now.
        /// </summary>
        private static bool TryWatchFirmwareAttempt(FirmwareAttempt attempt)
        {
            lock (s_firmwareAttemptGate)
            {
                if (attempt.Watched) return false;
                if (s_firmwareAttempts.TryGetValue(attempt.RadioSerial, out var holder) && holder != attempt) return false;
                s_firmwareAttempts[attempt.RadioSerial] = attempt;
                return attempt.Watched = true;
            }
        }

        /// <summary>
        /// One half of <paramref name="attempt"/> is over: its send, or its watch.
        /// The radio is free once both are. The last thing that half does.
        /// </summary>
        private static void EndFirmwareAttemptHalf(FirmwareAttempt attempt, bool send)
        {
            lock (s_firmwareAttemptGate)
            {
                if (send) attempt.Settled = true; else attempt.Watched = false;
                if (attempt.Settled && !attempt.Watched) s_firmwareAttempts.Remove(attempt.RadioSerial);
            }
        }

        /// <summary>True while a firmware attempt holds the connected radio; Send stays disabled.</summary>
        public bool FirmwareUpdateInProgress
        {
            get
            {
                Radio radio = theRadio;
                if (radio == null) return false;
                lock (s_firmwareAttemptGate) return s_firmwareAttempts.ContainsKey(FirmwareRadioKey(radio));
            }
        }

        /// <summary>
        /// The sentence said when the last <see cref="BeginFirmwareUpdate"/> was
        /// refused because an attempt still held the radio, or the image is for
        /// another family of radio; null otherwise.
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
        /// uncertain transfer fault, settle the restart exemption, and only then
        /// let go of the radio.
        /// </summary>
        internal FirmwareSendOutcome settleFirmwareSend(Radio sending, FirmwareAttempt attempt, Task transfer, Action<string> onTransferFault)
        {
            bool failed = !transfer.IsCompletedSuccessfully;
            try
            {
                if (!failed) return new FirmwareSendOutcome(FirmwareSendResult.Transferred, null, null);

                Exception thrown = transfer.Exception?.InnerExceptions.Count == 1
                    ? transfer.Exception.InnerException
                    : transfer.Exception;
                string detail = transfer.Exception?.GetBaseException().Message ?? Lexicon.Get("settings.firmware.unknown_error");

                if (NothingCouldHaveReachedTheRadio(thrown))
                {
                    Tracing.TraceLine($"BeginFirmwareUpdate: not sent, failed before the transfer ({thrown?.GetType().Name}): {detail}", TraceLevel.Error);
                    string sentence = Lexicon.Get("settings.firmware.not_sent", ("detail", detail));
                    ScreenReaderOutput.Speak(sentence, VerbosityLevel.Critical, interrupt: true,
                        subject: SpeechSubject.FirmwareSendNotSent);
                    return new FirmwareSendOutcome(FirmwareSendResult.NotSent, detail, sentence);
                }

                Tracing.TraceLine($"BeginFirmwareUpdate: transfer task faulted: {detail}", TraceLevel.Error);
                string spoken = Lexicon.Get("settings.firmware.transfer_fault");
                ScreenReaderOutput.Speak(spoken, VerbosityLevel.Critical, true);
                try { onTransferFault?.Invoke(detail); }
                catch (Exception cbEx) { Tracing.TraceLine($"BeginFirmwareUpdate: fault callback threw: {cbEx.Message}", TraceLevel.Error); }
                return new FirmwareSendOutcome(FirmwareSendResult.TransferFailed, detail, spoken);
            }
            catch (Exception ex)
            {
                // Never leave the outcome faulted: the watcher reads it.
                Tracing.TraceLine($"BeginFirmwareUpdate: settling the send threw: {ex.Message}", TraceLevel.Error);
                return new FirmwareSendOutcome(FirmwareSendResult.TransferFailed, ex.Message, null);
            }
            finally
            {
                try { settleFirmwareExemption(sending, attempt, failed); }
                finally { EndFirmwareAttemptHalf(attempt, send: true); }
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
            if (!faulted && RadioReportsUpdating(sending))
            {
                Tracing.TraceLine(
                    "BeginFirmwareUpdate: transfer finished and FlexLib reports the radio updating — its restart will not be archived as a drop",
                    TraceLevel.Info);
                return;
            }
            // Only the attempt that set the exemption may clear it (repair 3): one
            // sent to another radio since, on this same rig, keeps its own.
            lock (s_firmwareAttemptGate)
            {
                if (!_firmwareUpdateSent || _firmwareUpdateSentFor != attempt.Id) return;
                _firmwareUpdateSent = false;
            }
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
        /// <para>It follows <paramref name="attempt"/>, which holds its radio
        /// until this watch ends. If that send fails before any of the image could
        /// reach the radio, nothing will restart: the watch ends at once, in
        /// whichever phase it is, with a terminal
        /// <see cref="FirmwareUpdatePhase.NotSent"/> carrying the sentence the send
        /// already said, and says nothing more (repairs 2 to 4). A send that failed
        /// during the transfer is uncertain, so discovery keeps watching, over the
        /// fault text the caller already has. Until the send's replies are in, the
        /// first line says the firmware is being sent, never that it was sent;
        /// "sent" follows only a finished transfer. A watch that ends with the send
        /// still pending (it timed out) leaves the radio held: see
        /// <see cref="FirmwareAttempt"/>.</para>
        ///
        /// So instead of waiting to be told, watch the radio. Discovery packets
        /// carry the firmware version and arrive with no connection at all, which
        /// is what makes this work across the reboot — <c>theRadio</c> is useless
        /// once the radio drops, but <c>API.RadioList</c> keeps seeing it come back.
        ///
        /// The shape of a healthy update is: radio answers, radio disappears
        /// (this is the good sign, not a fault), radio reappears on a different
        /// version. Two failures are distinguishable and worth distinguishing:
        /// never disappearing after a finished send means the radio did not take
        /// it, and coming back on the same version means it was rejected. Both are far more
        /// useful than a timeout.
        ///
        /// Runs on a background task and survives the dialog that started it, so
        /// the result still gets announced if the user closes Settings and goes to
        /// make coffee.
        /// </summary>
        /// <param name="attempt">What <see cref="BeginFirmwareUpdate"/> started. It names the radio, and survives the connection dropping.</param>
        /// <param name="previousVersion">Version before the update, for comparison.</param>
        /// <param name="onProgress">Called on every phase change. May be null.</param>
        /// <param name="speakResult">Announce the terminal result at Critical verbosity.</param>
        public Task WatchFirmwareUpdateAsync(
            FirmwareAttempt attempt,
            string previousVersion,
            Action<FirmwareUpdateProgress> onProgress = null,
            bool speakResult = true,
            System.Threading.CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(attempt);
            // Generous ceilings. A normal update is a few minutes; being wrong in
            // the impatient direction means announcing failure on a radio that was
            // going to come back fine.
            TimeSpan maxWaitToLeave = FirmwareWatchMaxWaitToLeave;
            TimeSpan maxWaitToReturn = TimeSpan.FromMinutes(15);
            TimeSpan pollInterval = FirmwareWatchPollInterval;
            string serial = attempt.RadioSerial;
            if (!TryWatchFirmwareAttempt(attempt))
            {
                Tracing.TraceLine($"WatchFirmwareUpdate: attempt {attempt.Id} is already watched, or no longer has its radio; not watching", TraceLevel.Warning);
                return Task.CompletedTask;
            }

            // The token is not handed to Task.Run, so a watch cancelled before it
            // starts still reaches the finally and lets go of the radio.
            return Task.Run(async () =>
            {
                // The send, until its outcome has been taken; then null.
                Task<FirmwareSendOutcome> send = attempt.Outcome;
                bool waitingToLeave = true;
                bool transferred = false;   // the send finished: every byte went

                // The ONE place the send's outcome is taken (repair 4). True when
                // it was proven not sent, and so the watch is over.
                bool SendEndedTheWatch()
                {
                    if (send == null || !send.IsCompleted) return false;
                    Task<FirmwareSendOutcome> done = send;
                    send = null;
                    string refused = NotSentSentence(done);
                    if (refused != null)
                    {
                        // The send already said it; the watch only ends, with its words.
                        Tell(FirmwareUpdatePhase.NotSent, refused, previousVersion, terminal: true, speak: false);
                        return true;
                    }
                    // "Sent" only now the bytes have gone, and only while that
                    // is still news (before the radio has left).
                    transferred = done.Result.Result == FirmwareSendResult.Transferred;
                    if (transferred && waitingToLeave)
                        Tell(FirmwareUpdatePhase.Sending, Lexicon.Get("settings.firmware.sending"));
                    return false;
                }

                // Nothing about the radio is said before the send has been asked.
                // True when the watch is over.
                bool Report(FirmwareUpdatePhase phase, string message, string current = "", bool terminal = false)
                {
                    if (SendEndedTheWatch()) return true;
                    Tell(phase, message, current, terminal);
                    return terminal;
                }

                void Tell(FirmwareUpdatePhase phase, string message, string current = "", bool terminal = false, bool speak = true)
                {
                    var p = new FirmwareUpdateProgress
                    {
                        Phase = phase,
                        Message = message,
                        PreviousVersion = previousVersion,
                        CurrentVersion = current,
                        IsTerminal = terminal,
                    };
                    Tracing.TraceLine($"WatchFirmwareUpdate: {phase} — {message}", TraceLevel.Info);
                    try { onProgress?.Invoke(p); } catch (Exception ex) { Tracing.TraceLine($"WatchFirmwareUpdate: progress callback threw: {ex.Message}", TraceLevel.Error); }

                    if (terminal && speakResult && speak)
                        ScreenReaderOutput.Speak(message, VerbosityLevel.Critical, true);
                }

                // One poll's wait, cut short if the send proves not sent: true then.
                async Task<bool> WaitOnePoll()
                {
                    Task delay = Task.Delay(pollInterval, cancellationToken);
                    if (send != null)
                    {
                        await Task.WhenAny(send, delay).ConfigureAwait(false);
                        if (SendEndedTheWatch()) return true;
                    }
                    await delay.ConfigureAwait(false);
                    return false;
                }

                try
                {
                    // Until the send's replies are in, it is being sent, not sent.
                    if (SendEndedTheWatch()) return;
                    if (send != null) Tell(FirmwareUpdatePhase.Sending, Lexicon.Get("settings.firmware.being_sent"));

                    // Phase 1 — wait for the radio to drop off the network, or for
                    // the send to fail before anything reached it.
                    var start = DateTime.UtcNow;
                    while (waitingToLeave && DateTime.UtcNow - start < maxWaitToLeave)
                    {
                        if (await WaitOnePoll().ConfigureAwait(false)) return;
                        waitingToLeave = FindDiscoveredRadio(serial) != null;
                    }

                    if (waitingToLeave)
                    {
                        // With the send still pending, or broken off partway,
                        // nothing here knows what reached the radio (repair 5).
                        if (SendEndedTheWatch()) return;
                        Report(FirmwareUpdatePhase.TimedOut,
                            transferred
                                ? Lexicon.Get("settings.firmware.never_restarted", ("previousVersion", previousVersion))
                                : Lexicon.Get("settings.firmware.never_restarted_unknown"),
                            previousVersion, terminal: true);
                        return;
                    }

                    if (Report(FirmwareUpdatePhase.RadioRestarting,
                        Lexicon.Get("settings.firmware.restarting"))) return;

                    // Phase 2 — wait for it to come back and tell us its version,
                    // still ending at once if the send proves refused (repair 3).
                    start = DateTime.UtcNow;
                    while (DateTime.UtcNow - start < maxWaitToReturn)
                    {
                        if (await WaitOnePoll().ConfigureAwait(false)) return;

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
                    EndFirmwareAttemptHalf(attempt, send: false);
                }
            });
        }

        /// <summary>How often the watch looks at discovery. Tests shorten it.</summary>
        internal static TimeSpan FirmwareWatchPollInterval = TimeSpan.FromSeconds(5);

        /// <summary>How long the watch waits for the radio to leave the network. Tests shorten it.</summary>
        internal static TimeSpan FirmwareWatchMaxWaitToLeave = TimeSpan.FromMinutes(5);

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
