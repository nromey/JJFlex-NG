#nullable enable
using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// What the radio has actually SAID about its interlock on one command
    /// connection (#861 R3, repair round 3, Codex's second re-check). Kept
    /// outside FlexLib, which is not edited.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why FlexLib's own answer is not evidence.</b> <c>Radio.InterlockState</c>
    /// starts at Ready before the radio has said anything, and FlexLib's parser
    /// ignores a state it does not recognise, so the cache keeps its previous
    /// Ready. "The cache reads Ready" therefore cannot tell "the radio said
    /// READY" from "the radio has said nothing" or "the radio said something
    /// we do not understand". A put-back of the transmit chain may only go
    /// ahead on the first.
    /// </para>
    /// <para>
    /// <b>How the report is seen.</b> Every line the radio sends arrives
    /// through the command transport's <c>DataReceived</c>, with the
    /// <see cref="CommandConnection"/> it came on. FlexLib subscribes to the
    /// same event to parse it; this subscribes beside it and reads only
    /// <c>interlock</c> status lines that carry a <c>state=</c>. The transport
    /// is reached through the Radio's private field, the one reflection here;
    /// <c>TeardownMechanismTests</c> pins that it is found on the vendored
    /// Radio, so a FlexLib upgrade that moves it fails a test instead of
    /// silently withholding every put-back.
    /// </para>
    /// <para>
    /// <b>Per connection.</b> The record is keyed by the connection the line
    /// came on, so a reconnect starts with nothing reported, and a line from an
    /// old connection says nothing about the new one.
    /// </para>
    /// <para>
    /// <b>Cheap on purpose.</b> The handler runs on the transport's reader
    /// under its dispatch lock: string checks and one reference write.
    /// </para>
    /// </remarks>
    internal static class InterlockReports
    {
        /// <summary>The last interlock state the radio reported on one connection.</summary>
        internal sealed class Report
        {
            public Report(string state, bool recognised, long sequence = 0, uint? handle = null, string? source = null)
            {
                State = state; Recognised = recognised; Sequence = sequence; Handle = handle; Source = source;
            }
            /// <summary>The <c>tx_client_handle=</c> this line carried, as the radio sent it; null when it carried none or one that is not a handle (#1452, repair round 7).</summary>
            public uint? Handle { get; }
            /// <summary>
            /// The <c>source=</c> this line carried, its raw token as the radio
            /// sent it (#1452, repair round 7); null when the line carried no
            /// source. FlexLib's parser keeps its previous value for a token it
            /// does not know, a composite one included, so its cache cannot
            /// tell "this line said TUNE" from "this line said something else,
            /// or nothing": this can.
            /// </summary>
            public string? Source { get; }
            /// <summary>
            /// Where this report falls among every interlock report this
            /// process has read (repair round 5, #863 N1): later reports have
            /// larger numbers, on any connection.
            /// </summary>
            public long Sequence { get; }
            /// <summary>The radio's own word, as sent.</summary>
            public string State { get; }
            /// <summary>One of the states FlexLib's parser knows.</summary>
            public bool Recognised { get; }
            /// <summary>Receive, ready or not ready: the radio is not transmitting.</summary>
            public bool IsReceive => Recognised && State is "RECEIVE" or "READY" or "NOT_READY";
        }

        private sealed class WatchState
        {
            public bool Installed;
        }

        private static readonly ConditionalWeakTable<Radio, WatchState> Watches = new();
        /// <summary>
        /// One connection's record, immutable and replaced whole: its last
        /// report, and the sequence of its last report that was not receive.
        /// Internal since repair round twelve, so a check key's mark and its
        /// earlier-carrier question are both read from ONE of these
        /// (<see cref="AtTheBytesOn"/>).
        /// </summary>
        internal sealed class Record
        {
            public Record(Report last, long lastNotReceive, long lastTransmitting = 0, uint? transmittingHandle = null,
                string? transmittingSource = null, long lastReceive = 0, long receiveBeforeTransmitting = 0, long count = 0,
                long endedTransmitting = 0)
            {
                Last = last; LastNotReceive = lastNotReceive;
                LastTransmitting = lastTransmitting; TransmittingHandle = transmittingHandle;
                TransmittingSource = transmittingSource;
                LastReceive = lastReceive; ReceiveBeforeTransmitting = receiveBeforeTransmitting;
                Count = count;
                EndedTransmitting = endedTransmitting;
            }
            /// <summary>The last TRANSMITTING report a recognised receive report has followed (#1590); 0 when none. The end of a carrier, kept when a later one begins.</summary>
            public long EndedTransmitting { get; }
            /// <summary>How many interlock reports this connection had numbered when this record was published (repair round twelve).</summary>
            public long Count { get; }
            /// <summary>The sequence of the connection's last recognised receive report (repair round eleven); 0 when none.</summary>
            public long LastReceive { get; }
            /// <summary>The <see cref="LastReceive"/> standing when the last TRANSMITTING arrived (repair round eleven): the receive it followed.</summary>
            public long ReceiveBeforeTransmitting { get; }
            public Report Last { get; }
            /// <summary>The sequence of the connection's last TRANSMITTING report (#1444, repair round five; #1419, repair round 3); 0 when none.</summary>
            public long LastTransmitting { get; }
            /// <summary>That report's <c>tx_client_handle</c>; null when it named none.</summary>
            public uint? TransmittingHandle { get; }
            /// <summary>That report's <c>source=</c>, as the radio sent it (repair round seven); null when the line carried none.</summary>
            public string? TransmittingSource { get; }
            /// <summary>The <see cref="Report.Sequence"/> of the last report on this connection that was not a receive state; zero when none.</summary>
            public long LastNotReceive { get; }
        }

        /// <summary>
        /// One connection's published record, and how many reports it has
        /// numbered (repair round twelve). The reader numbers a report BEFORE it
        /// takes its sequence and publishes the record AFTER, so a count ahead of
        /// the published record's says a report is being published right now.
        /// </summary>
        private sealed class Book
        {
            public Record? Current;
            public long Numbered;
        }

        private static readonly ConditionalWeakTable<CommandConnection, Book> Reports = new();

        /// <summary>The published record on <paramref name="connection"/>, with one read and no lock; null when none.</summary>
        internal static Record? RecordOn(CommandConnection? connection) =>
            connection != null && Reports.TryGetValue(connection, out var book) ? Volatile.Read(ref book.Current) : null;

        /// <summary>
        /// What a check key's bytes read (#1444, repair round twelve, Codex's
        /// fifteenth recheck, blocking 3): one published record, the mark taken
        /// after it, and whether the record holds every report numbered at or
        /// before the mark on this connection.
        /// </summary>
        internal readonly record struct AtTheBytes(Record? Record, long Mark, bool Settled);

        /// <summary>For tests only: runs between reading the record and taking the mark at a check key's bytes. Never set in production.</summary>
        internal static Action? BetweenRecordAndMarkForTests;

        /// <summary>
        /// The reports on <paramref name="connection"/> as a check key's bytes
        /// see them (repair round twelve): the record, read first; the mark,
        /// read after it, so no report is ever counted after the mark that the
        /// record already holds; and <see cref="AtTheBytes.Settled"/>, true only
        /// when no report on this connection was numbered and not yet in the
        /// record by the time the mark was taken. Not settled means a report was
        /// being published between the reads, and the caller decides
        /// conservatively. Memory only, no lock: asked under the write gate,
        /// where the report dispatch lock must not be taken (MIGRATION.md items
        /// 21 and 25).
        /// </summary>
        /// <remarks>
        /// Why <c>Settled</c> proves the record complete up to the mark: the reader
        /// increments the connection's count, then the global sequence, then
        /// publishes. Here the record is read, then the global sequence, then the
        /// count, each a full fence. A report on this connection numbered at or
        /// before the mark took its count before its sequence, so before the
        /// count is read here; if it is not in the record, the count read here
        /// is ahead of the record's, and it is not settled.
        /// </remarks>
        internal static AtTheBytes AtTheBytesOn(CommandConnection? connection)
        {
            if (connection == null) return new AtTheBytes(null, Sequence, false);
            Reports.TryGetValue(connection, out var book);
            var record = book == null ? null : Volatile.Read(ref book.Current);
            BetweenRecordAndMarkForTests?.Invoke();
            long mark = Sequence;
            if (book == null && !Reports.TryGetValue(connection, out book))
                return new AtTheBytes(null, mark, true);   // no report ever numbered here: none can be in flight
            long numbered = Interlocked.Read(ref book.Numbered);
            return new AtTheBytes(record, mark, (record?.Count ?? 0) == numbered);
        }

        /// <summary>The raw <c>source=</c> token of the last interlock line on one connection that carried one, with or without a state (#1452, repair round 7).</summary>
        private sealed class NamedSource
        {
            public NamedSource(string source, bool sinceWholeLine = false) { Source = source; SinceWholeLine = sinceWholeLine; }
            public string Source { get; }

            /// <summary>
            /// A state-free line has named a source other than TUNE since the
            /// connection's last line with a state (#1452 repair round 9,
            /// Codex's stranded recheck 8): a later state-free TUNE does not
            /// bring that whole line back. Only a new line with a state clears it.
            /// </summary>
            public bool SinceWholeLine { get; }
        }

        private static readonly ConditionalWeakTable<CommandConnection, NamedSource> NamedSources = new();

        /// <summary>
        /// The raw <c>source=</c> token of the last interlock line on
        /// <paramref name="connection"/> that carried one, a state-free line
        /// included (#1452, repair round 7); null when none has.
        /// </summary>
        internal static string? LastNamedSource(CommandConnection? connection) =>
            connection != null && NamedSources.TryGetValue(connection, out var named) ? named.Source : null;

        /// <summary>
        /// True when the radio's last interlock report on
        /// <paramref name="connection"/> is TRANSMITTING, naming
        /// <paramref name="handle"/>, with a single raw <c>TUNE</c> as its
        /// source, carried on that same line, and no later interlock line has
        /// named another source (#1452, repair round 7). A missing source, an
        /// empty one, a composite or an unknown token is not this.
        /// </summary>
        internal static bool LastLineNamesTransmittingTune(CommandConnection? connection, uint handle)
        {
            var last = LastOn(connection);
            return last != null && last.State == "TRANSMITTING" && last.Handle == handle && last.Source == "TUNE"
                && connection != null && NamedSources.TryGetValue(connection, out var named)
                && named.Source == "TUNE" && !named.SinceWholeLine;
        }

        /// <summary>One connection's shack-speaker reports (round four, S1; round seven).</summary>
        private sealed class SpeakerReports
        {
            /// <summary>Reports counted as another station's choice.</summary>
            public long Choices;
            /// <summary>The value this app last wrote on the connection, or null.</summary>
            public bool? OurLast;
            /// <summary>A value other than <see cref="OurLast"/> has been reported since it was written.</summary>
            public bool DifferentSince;
        }

        private static readonly ConditionalWeakTable<CommandConnection, SpeakerReports> SpeakerChoiceCounts = new();

        /// <summary>
        /// This app has just written the shack speaker as <paramref name="muted"/>
        /// on <paramref name="connection"/> (round seven, the third bench). The
        /// radio does not echo this write to its writer (muteechoprobe.log), but
        /// it does repeat its status: three reports of our own 0 arrived within a
        /// second of the connect's unmute, with one change on the radio. So a
        /// report of THIS value, with no different value reported since, is not
        /// another station's choice. A matching value is ambiguous in general;
        /// this is the narrow rule, not a general attribution.
        /// </summary>
        internal static void NoteOwnSpeakerWrite(CommandConnection? connection, bool muted)
        {
            if (connection == null) return;
            var st = SpeakerChoiceCounts.GetValue(connection, _ => new SpeakerReports());
            lock (st) { st.OurLast = muted; st.DifferentSince = false; }
        }

        /// <summary>The write noted by <see cref="NoteOwnSpeakerWrite"/> did not go out.</summary>
        internal static void ForgetOwnSpeakerWrite(CommandConnection? connection)
        {
            if (connection == null || !SpeakerChoiceCounts.TryGetValue(connection, out var st)) return;
            lock (st) { st.OurLast = null; st.DifferentSince = false; }
        }

        /// <summary>
        /// How many times the radio has reported the shack speaker's setting
        /// (<c>mute_local_audio_when_remote=</c>) on <paramref name="connection"/>
        /// (round four, Codex's re-check S1). WHETHER THE RADIO ECHOES A WRITE
        /// TO ITS WRITER DEPENDS ON THE PROPERTY (measured on the 8600 over LAN
        /// with a raw client, 2026-11-06, bench-2026-11-06-xmit0/muteechoprobe.log
        /// and micechoprobe.log): <c>radio set mute_local_audio_when_remote</c>
        /// gets only its reply, never a status, so EVERY speaker report here is
        /// another station's choice, even one that lands on the value this app
        /// set. <c>mic input</c> IS echoed, so the mic count does not lean on
        /// this; see <see cref="MicReports"/>.
        /// </summary>
        internal static long SpeakerChoicesReported(CommandConnection? connection)
        {
            if (connection == null || !SpeakerChoiceCounts.TryGetValue(connection, out var st)) return 0;
            lock (st) return st.Choices;
        }

        /// <summary>The sequence of the last report read, on any connection; zero before the first.</summary>
        private static long _sequence;

        /// <summary>
        /// Where the reports stand now (repair round 5, #863 N1): a report
        /// read after this moment has a larger <see cref="Report.Sequence"/>.
        /// </summary>
        internal static long Sequence => Interlocked.Read(ref _sequence);

        private static readonly FieldInfo? TransportField =
            typeof(Radio).GetField("_commandCommunication", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>
        /// Start reading <paramref name="radio"/>'s interlock reports. Idempotent.
        /// True when the watch is in place; false (traced once) when the
        /// transport cannot be reached, and then nothing this radio says can
        /// confirm receive.
        /// </summary>
        internal static bool Watch(Radio? radio)
        {
            if (radio == null) return false;
            // The drive book's one end of a transverter's word (repair round
            // seventeen): installed before the reader that feeds the book.
            TransverterDriveEvidence.InstallLifetimeHook();
            var watch = Watches.GetValue(radio, _ => new WatchState());
            lock (watch)
            {
                if (watch.Installed) return true;
                if (TransportField?.GetValue(radio) is not CommandCommunicationBase transport)
                {
                    Tracing.TraceLine("InterlockReports: the radio's command transport could not be reached, so its "
                        + "interlock reports cannot be read; nothing will be put back on its word", TraceLevel.Error);
                    return false;
                }
                transport.DataReceived += Received;
                // A connection's start or end, so evidence about a connection can
                // be retired when it ends rather than at a later report that may
                // never come (repair round twelve).
                transport.ConnectionChanged += Changed;
                watch.Installed = true;
                return true;
            }
        }

        /// <summary>
        /// A watched radio's command connection began, connected or ended
        /// (repair round twelve). Raised on whichever thread the transport
        /// changed state, under its connection lock; keep handlers cheap and
        /// lock-free.
        /// </summary>
        internal static event Action<CommandConnection>? ConnectionChanged;

        private static void Changed(CommandConnectionChanged change)
        {
            try { ConnectionChanged?.Invoke(change.Connection); }
            catch (Exception ex)
            {
                Tracing.TraceLine("InterlockReports: a connection change handler threw: " + ex.Message, TraceLevel.Error);
            }
        }

        /// <summary>
        /// A new interlock report was recorded on the connection given
        /// (repair round 4): a wait for the radio's receive wakes on it rather
        /// than polling. Raised on the transport's reader; keep handlers cheap.
        /// </summary>
        internal static event Action<CommandConnection>? Reported;

        /// <summary>
        /// The command transport's dispatch gate for <paramref name="radio"/>:
        /// the lock its reader holds while the vendor parses a line and this
        /// record is written, and while a connection begins or ends (repair
        /// round 6, #863 S1; see <see cref="FallingCueGate"/>). Null when the
        /// transport cannot be reached.
        /// </summary>
        internal static object? ConnectionSyncOf(Radio? radio) =>
            radio == null ? null : (TransportField?.GetValue(radio) as CommandCommunicationBase)?.ConnectionSync;

        /// <summary>The radio's last interlock report on <paramref name="connection"/>, or null when it has sent none.</summary>
        internal static Report? LastOn(CommandConnection? connection)
        {
            return RecordOn(connection)?.Last;
        }

        /// <summary>
        /// True only when <paramref name="connection"/> is still up and the
        /// radio's last report on it is a recognised receive state that belongs
        /// to the transmission being ended (repair round 5, Codex's #863 N1):
        /// either it arrived after the release (<paramref name="releaseMark"/>),
        /// or a transmit-side report came on this connection after the
        /// transmission began (<paramref name="episodeMark"/>), so this receive
        /// follows that carrier's own report. A READY from before the key
        /// satisfies neither, so it never confirms the end of this key.
        /// </summary>
        internal static bool ConfirmsReceiveFor(CommandConnection? connection, long releaseMark, long episodeMark)
        {
            if (connection == null || connection.State != CommandConnectionState.Connected) return false;
            if (RecordOn(connection) is not { } record || !record.Last.IsReceive) return false;
            return record.Last.Sequence > releaseMark || record.LastNotReceive > episodeMark;
        }

        /// <summary>
        /// True when <paramref name="connection"/> is still up and the radio has
        /// reported TRANSMITTING on it after <paramref name="mark"/> (#1419,
        /// repair round 3): a report numbered after our own ON was written is
        /// the radio's answer to THAT ON, not a carrier still reported from
        /// before it.
        /// </summary>
        internal static bool TransmittingReportedAfter(CommandConnection? connection, long mark)
        {
            if (connection == null || connection.State != CommandConnectionState.Connected) return false;
            return RecordOn(connection) is { } record && record.LastTransmitting > mark;
        }

        /// <summary>
        /// True only when the radio's own last report on its current connection
        /// was a recognised receive state, AND that connection is still up.
        /// Never reported, or something unrecognised since, is not receive.
        /// Nor is a report on a connection that has ended (repair round 4,
        /// Codex's F4): FlexLib keeps the ended connection as the current one,
        /// so its old READY would otherwise outlive it, and a write sent into
        /// the dead link would count as run.
        /// </summary>
        internal static bool ConfirmsReceive(Radio? radio)
        {
            if (radio == null) return false;
            Watch(radio);
            var connection = radio.CurrentCommandConnection;
            if (connection == null || connection.State != CommandConnectionState.Connected) return false;
            return LastOn(connection)?.IsReceive == true;
        }

        private static void Received(CommandDataReceived data)
        {
            try
            {
                string? text = data?.Text;
                if (text == null || text.Length < 2 || text[0] != 'S') return;
                int bar = text.IndexOf('|');
                if (bar < 0 || bar + 11 > text.Length) return;
                // The radio's own mic input reports, counted per connection
                // (repair round 7): a transmit status carrying mic_selection=.
                if (string.CompareOrdinal(text, bar + 1, "transmit ", 0, 9) == 0)
                {
                    // The radio's own transmit and tune power, per connection
                    // (#1444, repair round four): the one report a check's power
                    // claim believes, never FlexLib's cache notification.
                    TransmitPowerReports.Received(data!.Connection, text, bar + 1);
                    int at = text.IndexOf("mic_selection=", bar, StringComparison.Ordinal);
                    if (at < 0) return;
                    int from = at + 14, end = text.IndexOf(' ', from);
                    string value = (end < 0 ? text.Substring(from) : text.Substring(from, end - from)).TrimEnd('\r', '\n');
                    // Its owner decides what it is: our echo, or a choice (round six).
                    MicReports.Reported(data!.Connection, value);
                    return;
                }
                // The shack speaker's setting, counted per connection (round
                // four, S1): a radio status carrying mute_local_audio_when_remote=.
                if (string.CompareOrdinal(text, bar + 1, "radio ", 0, 6) == 0)
                {
                    int at = text.IndexOf(" mute_local_audio_when_remote=", bar, StringComparison.Ordinal);
                    if (at < 0) return;
                    int from = at + 30;
                    bool? reported = from < text.Length ? text[from] == '1' ? true : text[from] == '0' ? false : null : null;
                    var st = SpeakerChoiceCounts.GetValue(data!.Connection, _ => new SpeakerReports());
                    lock (st)
                    {
                        // A repeat of the value we last wrote, nothing else in
                        // between: the radio restating our own write (round seven).
                        if (st.OurLast is bool ours && reported == ours && !st.DifferentSince) return;
                        if (st.OurLast is bool our && reported != our) st.DifferentSince = true;
                        st.Choices++;
                    }
                    return;
                }
                // A slice's transmit route, per connection (#1444, repair round
                // five): the antenna and transmit slice a check's power claim
                // holds, on the radio's own word.
                if (string.CompareOrdinal(text, bar + 1, "slice ", 0, 6) == 0)
                {
                    TransmitRouteReports.Received(data!.Connection, text, bar + 1);
                    // And its frequency and removal (repair round eleven): the
                    // radio's word that resolves a tune of ours.
                    SliceTuneEvidence.Received(data!.Connection, text, bar + 1);
                    return;
                }
                // A transverter's drive, per connection (#1444, repair round
                // eleven): the radio's word that resolves a drive of ours.
                if (string.CompareOrdinal(text, bar + 1, "xvtr ", 0, 5) == 0)
                {
                    TransverterDriveEvidence.Received(data!.Connection, text, bar + 1);
                    return;
                }
                if (string.CompareOrdinal(text, bar + 1, "interlock ", 0, 10) != 0) return;
                // Its raw source, whatever FlexLib made of it (#1452, repair round 7).
                string? source = TokenIn(text, bar + 11, "source=");
                string? state = StateIn(text, bar + 11);
                if (source != null)
                {
                    // A state-free line naming another source taints the last
                    // whole line until a new line with a state (repair round 9):
                    // MIC,SW then a state-free TUNE is not that whole TUNE again.
                    bool sinceWholeLine = state == null
                        && (source != "TUNE" || (NamedSources.TryGetValue(data!.Connection, out var before) && before.SinceWholeLine));
                    NamedSources.AddOrUpdate(data!.Connection, new NamedSource(source, sinceWholeLine));
                }
                if (state == null) return;   // a configuration line: says nothing about the state
                bool recognised = state is "RECEIVE" or "READY" or "NOT_READY" or "PTT_REQUESTED" or "TRANSMITTING"
                    or "TX_FAULT" or "TIMEOUT" or "STUCK_INPUT" or "UNKEY_REQUESTED";
                // This line's own tx_client_handle, read once with the one handle reader
                // (merge of #1452 into Sprint 49, as round 7's merge note asks): kept on
                // the Report for the stranded Tune, and on the Record for a TRANSMITTING line.
                uint? handle = HandleIn(text, bar + 11);
                // Numbered, and the connection's last non-receive report kept
                // (repair round 5, #863 N1). One reader per connection, so the
                // read and the update below are not raced by another line.
                // Counted on the connection BEFORE it is numbered, and published
                // after (repair round twelve), so a check key's bytes can tell a
                // report half published from one not yet begun (AtTheBytesOn).
                var book = Reports.GetValue(data!.Connection, _ => new Book());
                var previous = Volatile.Read(ref book.Current);
                long count = Interlocked.Increment(ref book.Numbered);
                long sequence = Interlocked.Increment(ref _sequence);
                var report = new Report(state, recognised, sequence, handle, source);
                long lastNotReceive = report.IsReceive ? (previous?.LastNotReceive ?? 0) : sequence;
                // The last TRANSMITTING, with whose it was (#1444, repair round
                // five): the one report that says the radio is transmitting.
                bool transmitting = state == "TRANSMITTING";
                long lastTransmitting = transmitting ? sequence : previous?.LastTransmitting ?? 0;
                uint? transmittingHandle = transmitting ? handle : previous?.TransmittingHandle;
                // And what keyed it (repair round seven): only the software
                // key's own SW is ours to confirm.
                string? transmittingSource = transmitting
                    ? PttSourceReading.SourceFromInterlockStatus(text)?.TrimEnd('\r', '\n')
                    : previous?.TransmittingSource;
                // The last receive, and the receive the last TRANSMITTING
                // followed (repair round eleven): a check key whose earlier
                // carrier was still unreported at its bytes counts only a
                // TRANSMITTING that follows a receive after its mark.
                long lastReceive = report.IsReceive ? sequence : previous?.LastReceive ?? 0;
                long receiveBeforeTransmitting = transmitting ? previous?.LastReceive ?? 0 : previous?.ReceiveBeforeTransmitting ?? 0;
                long endedTransmitting = report.IsReceive ? lastTransmitting : previous?.EndedTransmitting ?? 0;
                Volatile.Write(ref book.Current,
                    new Record(report, lastNotReceive, lastTransmitting, transmittingHandle, transmittingSource,
                        lastReceive, receiveBeforeTransmitting, count, endedTransmitting));
                // After the record is written, so a waiter woken here reads it.
                try { Reported?.Invoke(data.Connection); } catch { }
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("InterlockReports: could not read a status line: " + ex.Message, TraceLevel.Warning);
            }
        }

        /// <summary>
        /// THE one reading of "the radio is transmitting" for a key of ours
        /// (#1444, repair round five, ruled by Noel 2026-12-16 under #1419): true
        /// only when the radio has reported <c>interlock state=TRANSMITTING</c>
        /// on <paramref name="connection"/> after <paramref name="mark"/> (a
        /// <see cref="Sequence"/> taken just before our key went out), naming our
        /// client (<paramref name="ourHandle"/>) or no client at all, and keyed
        /// by the software key itself: <c>source=SW</c> (repair round seven).
        /// <c>PTT_REQUESTED</c> is not it: FlexLib's Mox rises on that request,
        /// before the radio has transmitted anything.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>The source (repair round seven, Codex's tenth recheck).</b> A
        /// microphone, ACC or rear RCA PTT, or a TUNE carrier, transmitting after
        /// our key went out is not our key on the air, whatever handle it names:
        /// a hardware line or a tune carrier the operator raised could otherwise
        /// confirm a check's xmit 1 the radio never acted on. A list such as
        /// <c>RCA,SW</c> is not ours alone and does not confirm either.
        /// </para>
        /// <para>
        /// <b>A TRANSMITTING line with no <c>source</c> field does not confirm.</b>
        /// It is not the shape the radio sends: on the 8600 bench of 2026-12-17
        /// every one of about 126 interlock lines carrying a state carried
        /// <c>source=</c> (empty on the receive states) and
        /// <c>tx_client_handle=</c>, and FlexLib's own parser treats the field as
        /// the report of what keyed. A line without it says nothing about who
        /// keyed, so it is read as not ours.
        /// </para>
        /// <b>MERGE NOTE (lane A, <c>junkbox/2026-12-15-batch-34</c>):</b> lane A
        /// builds the same reading as <c>TransmittingReportedAfter(CommandConnection,
        /// long)</c> on a <c>Record.LastTransmitting</c> of its own, asked by its
        /// <c>OwnKey.RadioReportsTransmittingFor</c> and <c>TransmitRefusalWatch</c>
        /// (1.5 s), and its round three gave Check Your Audio its own wait. Keep ONE:
        /// this one also refuses another client's TRANSMITTING. Fold lane A's
        /// callers onto it (or lane A's name onto this body), and delete the other
        /// record field; the duplicate <c>LastTransmitting</c> is the build error.
        /// </remarks>
        internal static bool TransmittingReportedSince(CommandConnection? connection, long mark, uint ourHandle)
        {
            if (RecordOn(connection) is not { } record) return false;
            return OursTransmittingSince(record, mark, ourHandle);
        }

        /// <summary>
        /// <see cref="TransmittingReportedSince"/>, and that TRANSMITTING followed
        /// a recognised receive report also after <paramref name="mark"/> (#1444,
        /// repair round eleven): for a check key marked at its bytes while an
        /// earlier carrier on the connection had not been reported ended. The
        /// radio names no carrier in its interlock lines, so a TRANSMITTING after
        /// the mark may be that earlier carrier's late report; once a receive has
        /// been reported after the mark, every earlier carrier's reports are in
        /// (one connection, in order), and a TRANSMITTING after it is this key's.
        /// </summary>
        internal static bool TransmittingAfterReceiveSince(CommandConnection? connection, long mark, uint ourHandle)
        {
            if (RecordOn(connection) is not { } record) return false;
            return OursTransmittingSince(record, mark, ourHandle) && record.ReceiveBeforeTransmitting > mark;
        }

        /// <summary>
        /// THE one test of "our software key reported TRANSMITTING since
        /// <paramref name="mark"/>" on a connection's record (#1444, repair round
        /// ten, Codex's thirteenth recheck, minor): the last TRANSMITTING is newer
        /// than the mark, its <c>source=</c> is SW, and its handle is ours, zero,
        /// or absent. Pure, on one record read once. <see cref="TransmittingReportedSince"/>
        /// is exactly this; <see cref="CarrierEndedSince"/> is this plus its own
        /// last-receive requirement, so the two can no longer drift apart.
        /// </summary>
        private static bool OursTransmittingSince(Record record, long mark, uint ourHandle)
        {
            if (record.LastTransmitting <= mark) return false;
            if (!string.Equals(record.TransmittingSource, "SW", StringComparison.OrdinalIgnoreCase)) return false;
            return record.TransmittingHandle is not uint handle || handle == 0 || handle == ourHandle;
        }

        /// <summary>
        /// True when the radio has reported, on <paramref name="connection"/>, the
        /// carrier of our key that went out at <paramref name="mark"/> ended
        /// (#1444, repair round nine): our software key reported TRANSMITTING
        /// since the mark (<see cref="TransmittingReportedSince"/>), and the last
        /// report since then a recognised receive state. A receive with no
        /// TRANSMITTING of ours before it never counts, so a receive report already
        /// in flight when the key went out cannot end the check's hold.
        /// </summary>
        internal static bool CarrierEndedSince(CommandConnection? connection, long mark, uint ourHandle)
        {
            // One record, read once: the shared test, then the end's own requirement.
            if (RecordOn(connection) is not { } record) return false;
            return OursTransmittingSince(record, mark, ourHandle)
                && record.Last.IsReceive && record.Last.Sequence > record.LastTransmitting;
        }

        /// <summary>The <c>tx_client_handle=0x...</c> in the body from <paramref name="from"/>, or null.</summary>
        internal static uint? HandleIn(string text, int from)
        {
            int at = text.IndexOf("tx_client_handle=", from, StringComparison.Ordinal);
            if (at < 0) return null;
            int start = at + 17, end = text.IndexOf(' ', start);
            string value = (end < 0 ? text.Substring(start) : text.Substring(start, end - start)).TrimEnd('\r', '\n');
            if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) value = value.Substring(2);
            return uint.TryParse(value, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var h)
                ? h : null;
        }

        /// <summary>The value of the <c>state=</c> token in the body starting at <paramref name="from"/>, or null.</summary>
        internal static string? StateIn(string text, int from)
        {
            int at = from;
            while (at < text.Length)
            {
                int end = text.IndexOf(' ', at);
                if (end < 0) end = text.Length;
                if (end - at > 6 && string.CompareOrdinal(text, at, "state=", 0, 6) == 0)
                    return text.Substring(at + 6, end - at - 6).TrimEnd('\r', '\n');
                at = end + 1;
            }
            return null;
        }

        /// <summary>
        /// The raw value of the <paramref name="name"/> token (for example
        /// <c>source=</c>) in the body starting at <paramref name="from"/>,
        /// with a line ending trimmed; an empty value as empty; null when the
        /// body carries no such token (#1452, repair round 7).
        /// </summary>
        internal static string? TokenIn(string text, int from, string name)
        {
            int at = from;
            while (at < text.Length)
            {
                int end = text.IndexOf(' ', at);
                if (end < 0) end = text.Length;
                if (end - at >= name.Length && string.CompareOrdinal(text, at, name, 0, name.Length) == 0)
                    return text.Substring(at + name.Length, end - at - name.Length).TrimEnd('\r', '\n');
                at = end + 1;
            }
            return null;
        }
    }
}
