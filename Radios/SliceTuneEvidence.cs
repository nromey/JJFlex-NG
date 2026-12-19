#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// One process-wide order for the safety evidence of our own commands and
    /// the radio's reports of them (#1444, repair round twelve): a command
    /// recorded before its bytes, its write returning, and a report arriving
    /// each take a place, so "this command's write had returned before that
    /// one was recorded" and "this report arrived after that write" are
    /// comparisons of two numbers.
    /// </summary>
    internal static class EvidenceOrder
    {
        private static long _order;

        /// <summary>The next place in the order.</summary>
        internal static long Next() => Interlocked.Increment(ref _order);
    }

    /// <summary>
    /// Every tune of ours WRITTEN to a slice and not yet resolved by the radio,
    /// with the radio's last word on that slice's frequency, and every memory
    /// recall of ours whose destination band is not yet known, per command
    /// connection and slice index (#1444, repair rounds eleven and twelve). The
    /// evidence the band gate (<see cref="FlexBase.TransmitSliceTuneStaysInBand"/>)
    /// reads: every band the slice may be on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Recorded at the write, with the value written.</b> Every raw road
    /// comes through <see cref="FlexBase.SendReplyCommandRecorded"/>, which
    /// records a <c>slice tune N F</c> before its bytes, keeps it only if the
    /// write's own outcome says it was written (the write pin's counter,
    /// MIGRATION.md item 22, never FlexLib's sequence number), and marks when it
    /// was written. A typed tune (FlexLib's <c>Slice.Freq</c> setter, whose reply
    /// FlexLib keeps) is recorded after the setter returns (<see cref="TypedWritten"/>).
    /// </para>
    /// <para>
    /// <b>What resolves a tune: its own outcome, never a matching report</b>
    /// (repair round twelve, Codex's fifteenth recheck, blocking 2):
    /// </para>
    /// <list type="bullet">
    /// <item><b>Its own reply.</b> Accepted: the radio is on its frequency as of
    /// that reply, which becomes the slice's last word. Refused with the
    /// frequency the radio kept: that becomes the last word. Refused with
    /// nothing readable: it is dropped (it changed nothing).</item>
    /// <item><b>A later tune of ours that superseded it</b>: a reply that settles
    /// where the slice is also settles every tune of ours FULLY WRITTEN BEFORE
    /// that reply's own tune was recorded (one connection, run in order). A tune
    /// written concurrently is not settled by it. This is how a typed tune,
    /// whose reply FlexLib keeps, is resolved.</item>
    /// <item><b>A connection change.</b></item>
    /// </list>
    /// <para>
    /// <b>The slice's removal</b> (<c>slice N in_use=0</c>, repair round
    /// sixteen) ends the radio's word on that slice, never a tune of ours still
    /// in flight: the radio runs that on whatever slice holds the index when it
    /// arrives, and a reply to it never becomes the word on a slice created
    /// after the removal (<see cref="Tunes.RemovedAt"/>). Until round sixteen
    /// the removal resolved every tune for the index.
    /// </para>
    /// <para>
    /// <b>A status updates the last word and nothing else.</b> Round eleven let a
    /// status at a tune's exact frequency resolve it, so an older status that
    /// happened to match a tune still in flight erased its token, a second older
    /// status then set the last word back, and the tune's own reply, finding no
    /// token, was ignored: the band gate then saw only the old band.
    /// </para>
    /// <para>
    /// <b>A memory recall's band is unknown until it is settled</b> (repair round
    /// twelve, Step 4). <c>memory apply N</c> names no slice and no frequency:
    /// the radio decides which slice, and FlexLib's cached <c>Memory.Freq</c> is
    /// optimistic and can be stale (Codex). So a recall that is written makes
    /// the band unknown for EVERY slice index on the connection, until, for that
    /// index: the recall's own reply accepted it AND THEN the radio reported
    /// that slice's frequency, after that reply; or a tune of ours to that
    /// slice, recorded after the recall was written, was settled by its own
    /// reply; or the slice was removed after the recall's own yes (repair round
    /// sixteen: a removal before it leaves the question open for a slice created
    /// at the index next). A refused or unwritten recall changed
    /// nothing. A connection change drops it.
    /// </para>
    /// <para>
    /// <b>Only a report after the recall's reply</b> (repair round thirteen,
    /// Codex's sixteenth recheck, blocking 2). The radio sends one ordered
    /// stream per connection, so a report arriving after the recall's own
    /// reply is genuinely newer than the recall. One arriving before the reply
    /// may be the recall's or older: round twelve took any report parsed after
    /// the recall's write returned, and an unrelated report the radio sent
    /// before it ran the recall, parsed late, settled it, so a held tune of the
    /// transmit slice went out on a band the recall may have left. The 8600
    /// capture of 2026-11-24 shows the recall's own status BEFORE its reply on
    /// all four recalls, one radio and one slice; that is not a protocol
    /// guarantee, so the report before the reply is not taken, and the band
    /// stays unknown until a later report or a settled tune of ours. Only a
    /// held transmit-slice tune pays for that; nothing outside a check does.
    /// </para>
    /// <para>
    /// <b>One reading of <c>memory apply</c></b> (<see cref="ParseRecall"/>),
    /// shared with the hold's classifier (<c>CheckPowerClaim.PowerRoute.Classify</c>):
    /// a line one reads as a recall the other reads as one.
    /// </para>
    /// <para>
    /// <b>One coherent snapshot.</b> The slice's last word, its unresolved tunes
    /// and the connection's unsettled recalls are published together, immutable,
    /// with one <see cref="Volatile"/> write, so a reader never sees a tune
    /// resolved without the frequency that resolved it. Read with one read, no
    /// lock, no FlexLib collection, no I/O, so a future write gate (S4) can ask
    /// it at the bytes.
    /// </para>
    /// </remarks>
    internal static class SliceTuneEvidence
    {
        /// <summary>
        /// One tune of ours, written and unresolved. <see cref="Recorded"/> and
        /// <see cref="Done"/> are places in <see cref="EvidenceOrder"/>: recorded
        /// before its bytes, done when its write was really written
        /// (<see cref="long.MaxValue"/> until then).
        /// </summary>
        internal readonly record struct Written(long Token, double Mhz, long Recorded, long Done, string Road);

        /// <summary>One slice index's evidence, immutable.</summary>
        internal sealed class Tunes
        {
            internal static readonly Tunes Empty = new(null, Array.Empty<Written>());
            internal Tunes(double? lastWord, Written[] unresolved, long reportedAt = 0, long settledFrom = 0, long removedAt = 0)
            {
                LastWord = lastWord; Unresolved = unresolved; ReportedAt = reportedAt; SettledFrom = settledFrom; RemovedAt = removedAt;
            }
            /// <summary>
            /// Where, in <see cref="EvidenceOrder"/>, the last slice at this index
            /// was removed (<c>in_use=0</c>); 0 when none has been, or nothing
            /// recorded before it is left (repair round sixteen).
            /// </summary>
            internal long RemovedAt { get; }
            /// <summary>The radio's last word on the slice's frequency on this connection, in MHz: a status, or a tune of ours its reply settled; null before either.</summary>
            internal double? LastWord { get; }
            /// <summary>Tunes of ours written and not yet resolved, oldest first.</summary>
            internal IReadOnlyList<Written> Unresolved { get; }
            /// <summary>Where the radio's last frequency status for the slice arrived, in <see cref="EvidenceOrder"/>; 0 when none.</summary>
            internal long ReportedAt { get; }
            /// <summary>The <see cref="Written.Recorded"/> place of the latest tune of ours whose reply settled the slice; 0 when none.</summary>
            internal long SettledFrom { get; }
            internal bool IsEmpty => LastWord == null && Unresolved.Count == 0 && ReportedAt == 0 && SettledFrom == 0;
        }

        /// <summary>
        /// One memory recall of ours whose destination band is not yet settled
        /// for every slice (repair round twelve, Step 4). <see cref="Done"/> is
        /// where its write was really written (<see cref="long.MaxValue"/> until
        /// then); <see cref="Accepted"/> its own reply's yes, and
        /// <see cref="AnsweredAt"/> where that yes arrived (0 before it);
        /// <see cref="Removed"/> the slice indexes removed since it was recorded.
        /// <see cref="Memory"/> is -1 for a line read as a recall whose memory
        /// number does not read.
        /// </summary>
        internal sealed class Recall
        {
            internal Recall(long token, int memory, long recorded, long done, bool accepted, long answeredAt, int[] removed, string road)
            {
                Token = token; Memory = memory; Recorded = recorded; Done = done; Accepted = accepted; AnsweredAt = answeredAt;
                Removed = removed; Road = road;
            }
            internal long Token { get; }
            internal int Memory { get; }
            internal long Recorded { get; }
            internal long Done { get; }
            internal bool Accepted { get; }
            internal long AnsweredAt { get; }
            internal int[] Removed { get; }
            internal string Road { get; }

            /// <summary>Whether this recall's band is settled for slice <paramref name="index"/>, given that slice's evidence <paramref name="tunes"/>.</summary>
            internal bool SettledFor(int index, Tunes tunes)
            {
                if (Array.IndexOf(Removed, index) >= 0) return true;
                // A tune of ours to that slice, recorded after this recall was
                // written, settled by its own reply: the radio ran the recall first.
                if (Done != long.MaxValue && tunes.SettledFrom > Done) return true;
                // The recall's own yes, and then the radio's word on that slice's
                // frequency, arriving after that yes (repair round thirteen): one
                // ordered stream, so that report is newer than the recall. A
                // report before the yes may be older than the recall, and settles
                // nothing, however late it was parsed.
                return Accepted && AnsweredAt != 0 && tunes.ReportedAt > AnsweredAt;
            }

            internal Recall With(long done, bool accepted, long answeredAt, int[] removed) =>
                new(Token, Memory, Recorded, done, accepted, answeredAt, removed, Road);
        }

        /// <summary>One connection's evidence, published whole and never changed.</summary>
        internal sealed class Snapshot
        {
            internal static readonly Snapshot None = new(new Dictionary<int, Tunes>(), Array.Empty<Recall>());
            private readonly Dictionary<int, Tunes> _byIndex;
            internal Snapshot(Dictionary<int, Tunes> byIndex, Recall[] recalls) { _byIndex = byIndex; Recalls = recalls; }
            /// <summary>Slice <paramref name="index"/>'s evidence; <see cref="Tunes.Empty"/> when none.</summary>
            internal Tunes Of(int index) => _byIndex.TryGetValue(index, out var t) ? t : Tunes.Empty;
            /// <summary>Memory recalls of ours written or being written on this connection, oldest first, settled or not.</summary>
            internal IReadOnlyList<Recall> Recalls { get; }

            /// <summary>
            /// True while a memory recall of ours may have moved slice
            /// <paramref name="index"/> to a band nothing yet says (Step 4): the
            /// slice may be on any band, so a held tune of it is refused.
            /// </summary>
            internal bool BandUnknown(int index)
            {
                if (Recalls.Count == 0) return false;
                var tunes = Of(index);
                foreach (var r in Recalls) if (!r.SettledFor(index, tunes)) return true;
                return false;
            }

            internal Snapshot With(int index, Tunes tunes)
            {
                var copy = new Dictionary<int, Tunes>(_byIndex);
                if (tunes.IsEmpty) copy.Remove(index); else copy[index] = tunes;
                return new Snapshot(copy, (Recall[])Recalls);
            }

            internal Snapshot WithRecalls(Recall[] recalls) => new(_byIndex, recalls);

            internal IEnumerable<int> Indexes => _byIndex.Keys;
        }

        private sealed class Book
        {
            public readonly object Lock = new();
            public Snapshot Current = Snapshot.None;
        }

        private static readonly ConditionalWeakTable<CommandConnection, Book> Books = new();
        private static long _token;

        /// <summary>The evidence on <paramref name="connection"/> now, with one read and no lock; <see cref="Snapshot.None"/> when none (or no connection).</summary>
        internal static Snapshot On(object? connection) =>
            connection is CommandConnection c && Books.TryGetValue(c, out var book) ? Volatile.Read(ref book.Current) : Snapshot.None;

        /// <summary>
        /// <paramref name="command"/> is a <c>slice tune N F</c>: its slice index
        /// and its frequency in MHz, as the radio reads them. THE one reading of
        /// that grammar (repair round twelve, Codex's fifteenth recheck): the
        /// evidence and the band gate's notice
        /// (<c>CheckPowerClaim.PowerRoute.TransmitSliceTuneOn</c>) both ask here,
        /// so their coverage cannot drift apart.
        /// </summary>
        internal static bool ParseTune(string? command, out int index, out double mhz)
        {
            index = -1; mhz = 0;
            if (command == null) return false;
            string[] parts = command.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 4 && string.Equals(parts[0], "slice", StringComparison.OrdinalIgnoreCase)
                && string.Equals(parts[1], "tune", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out index)
                && double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out mhz);
        }

        /// <summary>
        /// <paramref name="command"/> is a <c>memory apply N</c> (FlexLib's
        /// <c>Memory.Select</c> shape): its memory index, or -1 when the number
        /// is missing or does not read. THE one reading of that grammar (repair
        /// round thirteen, Codex's sixteenth recheck): the evidence and the hold's
        /// classifier (<c>CheckPowerClaim.PowerRoute.Classify</c>) both ask here,
        /// so a line one takes as a recall the other takes as one.
        /// </summary>
        /// <remarks>
        /// A malformed recall (the two words, then no readable number) is still a
        /// recall: a power change whatever it writes for the hold, and a band
        /// unknown for the evidence until it is settled. The radio is expected to
        /// refuse it, and a refusal drops it; were it accepted, nothing would say
        /// which memory it applied. Words are separated by any run of spaces and
        /// read without regard to case, as the tune grammar is.
        /// </remarks>
        internal static bool ParseRecall(string? command, out int memory)
        {
            memory = -1;
            if (command == null) return false;
            string[] parts = command.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !string.Equals(parts[0], "memory", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(parts[1], "apply", StringComparison.OrdinalIgnoreCase)) return false;
            if (parts.Length < 3 || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out memory)) memory = -1;
            return true;
        }

        /// <summary>
        /// A raw tune of ours, slice <paramref name="index"/> to
        /// <paramref name="mhz"/>, is about to be handed to the transport: recorded
        /// before its bytes. Returns its token (0 with no connection), for
        /// <see cref="WriteReturned"/>, <see cref="Withdrawn"/> and <see cref="Answered"/>.
        /// </summary>
        internal static long Writing(CommandConnection? connection, int index, double mhz, string road)
        {
            if (connection == null) return 0;
            long token = Interlocked.Increment(ref _token);
            long at = EvidenceOrder.Next();
            Change(connection, index, t => Add(t, new Written(token, mhz, at, long.MaxValue, road)));
            Trace(index, mhz, "about to be written by " + road + ", unresolved until its own reply, a later settled tune of ours"
                + " or a new connection");
            return token;
        }

        /// <summary>
        /// The write of <paramref name="token"/> was really written, its writer
        /// returning at <paramref name="doneAt"/> in <see cref="EvidenceOrder"/>:
        /// its bytes are on the wire, ahead of anything recorded after that.
        /// </summary>
        internal static void WriteReturned(CommandConnection? connection, int index, long token, long doneAt)
        {
            if (connection == null || token == 0) return;
            Change(connection, index, t =>
            {
                var list = new List<Written>(t.Unresolved.Count);
                bool found = false;
                foreach (var w in t.Unresolved)
                {
                    if (w.Token == token) { list.Add(w with { Done = doneAt }); found = true; }
                    else list.Add(w);
                }
                return found ? new Tunes(t.LastWord, list.ToArray(), t.ReportedAt, t.SettledFrom, t.RemovedAt) : t;
            });
        }

        /// <summary><see cref="WriteReturned(CommandConnection?, int, long, long)"/>, dated now.</summary>
        internal static void WriteReturned(CommandConnection? connection, int index, long token) =>
            WriteReturned(connection, index, token, EvidenceOrder.Next());

        /// <summary>The raw tune <paramref name="token"/> was refused or failed: it never reached the radio, and is no evidence.</summary>
        internal static void Withdrawn(CommandConnection? connection, int index, long token)
        {
            if (connection == null || token == 0) return;
            Change(connection, index, t => Remove(t, token, out _) ?? t);
        }

        /// <summary>
        /// A typed tune of ours (FlexLib's <c>Slice.Freq</c> setter) has just
        /// written slice <paramref name="index"/> to <paramref name="mhz"/>: its
        /// bytes are on the wire. FlexLib keeps its reply, so it is resolved only
        /// by a later tune of ours whose reply settles where the slice is, or by
        /// a new connection; never by a matching report, and since repair round
        /// sixteen not by the slice's removal either.
        /// </summary>
        internal static void TypedWritten(CommandConnection? connection, int index, double mhz, string road)
        {
            if (connection == null) return;
            long token = Interlocked.Increment(ref _token);
            long at = EvidenceOrder.Next();
            Change(connection, index, t => Add(t, new Written(token, mhz, at, at, road)));
            Trace(index, mhz, "written by " + road + ", whose reply FlexLib keeps; unresolved until a later settled tune of ours"
                + " or a new connection");
        }

        /// <summary>
        /// The radio answered the raw tune <paramref name="token"/>, on the
        /// receive thread, in order with its statuses: see the class remarks. A
        /// reply whose token is gone changes nothing. <paramref name="text"/> is
        /// the reply's body, which on a refusal can name the frequency the radio kept.
        /// </summary>
        /// <remarks>
        /// <b>A tune recorded before the slice at its index was removed</b>
        /// (repair round sixteen): refused, it changed nothing and is dropped,
        /// whatever frequency the refusal names (that may be the gone slice's);
        /// accepted, it never becomes the word on the slice there now, since it
        /// may have run on the one that is gone. It stays unresolved, one more
        /// band the slice there may be on, until a later tune of ours settles
        /// the slice or the connection changes.
        /// </remarks>
        internal static void Answered(CommandConnection? connection, int index, long token, bool accepted, string? text)
        {
            if (connection == null || token == 0) return;
            Change(connection, index, t =>
            {
                var rest = Remove(t, token, out var answered);
                if (rest == null) return t;
                // Recorded under a slice since removed: never the word on this one.
                if (answered.Recorded < t.RemovedAt) return accepted ? t : rest;
                double? settled = accepted ? answered.Mhz
                    : FlexBase.TryKeptFrequency(text ?? "", out double kept) ? kept : null;
                if (settled is not double at) return rest;
                // Settled: so is every tune of ours fully written before this one was recorded.
                var list = new List<Written>();
                foreach (var w in rest.Unresolved) if (w.Done >= answered.Recorded) list.Add(w);
                return new Tunes(at, list.ToArray(), rest.ReportedAt, Math.Max(rest.SettledFrom, answered.Recorded), rest.RemovedAt);
            });
        }

        /// <summary>
        /// The radio reported slice <paramref name="index"/> at <paramref name="mhz"/>:
        /// its last word, and nothing else. A tune of ours still unresolved stays,
        /// whatever frequency the report names: it may have left the radio before
        /// our tune was run, and only the tune's own outcome answers it.
        /// </summary>
        internal static void Reported(CommandConnection? connection, int index, double mhz)
        {
            if (connection == null) return;
            long at = EvidenceOrder.Next();
            Change(connection, index, t => new Tunes(mhz, (Written[])t.Unresolved, at, t.SettledFrom, t.RemovedAt));
        }

        /// <summary>
        /// Slice <paramref name="index"/> is gone on <paramref name="connection"/>
        /// (repair round sixteen, the transverter book's lifetime rule): the
        /// radio's word on it ends (its last frequency, when that arrived, and
        /// which tune of ours settled it), and the removal's place is kept. A tune
        /// of ours still unresolved stays, one more band the slice at this index
        /// may be on: it is a command to an index, and the radio runs it on
        /// whatever slice holds the index when it arrives. A memory recall's
        /// question for the index is settled by the removal only if the recall's
        /// own yes had already arrived (the radio ran it before the removal);
        /// otherwise it may yet run on a slice created at the index, and stays
        /// open.
        /// </summary>
        /// <remarks>
        /// Until round sixteen the removal dropped everything for the index,
        /// unresolved tunes included, and settled every recall's question for it.
        /// So a tune or a recall in flight that the radio then ran on a slice
        /// re-created at that index was invisible to the band gate, which could
        /// pass a tune of the new transmit slice across a band.
        /// </remarks>
        internal static void Removed(CommandConnection? connection, int index)
        {
            if (connection == null) return;
            var book = Books.GetValue(connection, _ => new Book());
            lock (book.Lock)
            {
                long at = EvidenceOrder.Next();
                var was = book.Current.Of(index);
                var now = book.Current.With(index, new Tunes(null, (Written[])was.Unresolved, 0, 0, was.Unresolved.Count > 0 ? at : 0));
                if (now.Recalls.Count > 0)
                {
                    var recalls = new Recall[now.Recalls.Count];
                    for (int i = 0; i < recalls.Length; i++)
                    {
                        var r = now.Recalls[i];
                        // Run before the removal (its yes is here): the gone slice was
                        // all it could have moved at this index. Otherwise it is still
                        // open for whatever slice holds the index next.
                        if (!r.Accepted || r.AnsweredAt == 0 || Array.IndexOf(r.Removed, index) >= 0) { recalls[i] = r; continue; }
                        var removed = new List<int>(r.Removed) { index };
                        recalls[i] = r.With(r.Done, r.Accepted, r.AnsweredAt, removed.ToArray());
                    }
                    now = now.WithRecalls(recalls);
                }
                Volatile.Write(ref book.Current, now);
            }
        }

        // ── Memory recalls (Step 4) ─────────────────────────────────────────

        /// <summary>
        /// A <c>memory apply</c> of ours is about to be handed to the transport:
        /// recorded before its bytes, the band unknown for every slice index on
        /// the connection from now. Returns its token (0 with no connection).
        /// </summary>
        internal static long RecallWriting(CommandConnection? connection, int memory, string road)
        {
            if (connection == null) return 0;
            long token = Interlocked.Increment(ref _token);
            long at = EvidenceOrder.Next();
            ChangeRecalls(connection, recalls =>
            {
                var list = new List<Recall>(recalls) { new Recall(token, memory, at, long.MaxValue, false, 0, Array.Empty<int>(), road) };
                return list.ToArray();
            });
            Tracing.TraceLine("Slice tune evidence: memory " + memory.ToString(CultureInfo.InvariantCulture) + " about to be recalled by "
                + road + "; every slice's band is unknown until the radio settles it", System.Diagnostics.TraceLevel.Info);
            return token;
        }

        /// <summary>The recall <paramref name="token"/> was really written at <paramref name="doneAt"/>.</summary>
        internal static void RecallWriteReturned(CommandConnection? connection, long token, long doneAt)
        {
            if (connection == null || token == 0) return;
            ChangeRecall(connection, token, r => r.With(doneAt, r.Accepted, r.AnsweredAt, r.Removed));
        }

        /// <summary>The recall <paramref name="token"/> was refused or failed at the transport: it moved nothing.</summary>
        internal static void RecallWithdrawn(CommandConnection? connection, long token)
        {
            if (connection == null || token == 0) return;
            ChangeRecall(connection, token, _ => null);
        }

        /// <summary>
        /// The radio answered the recall <paramref name="token"/>, on the
        /// reader's thread, in order with its reports: refused, it moved nothing;
        /// accepted, its place in <see cref="EvidenceOrder"/> is kept, and a
        /// frequency report for a slice arriving after it settles that slice.
        /// </summary>
        internal static void RecallAnswered(CommandConnection? connection, long token, bool accepted)
        {
            if (connection == null || token == 0) return;
            long at = EvidenceOrder.Next();
            ChangeRecall(connection, token, r => accepted ? r.With(r.Done, true, at, r.Removed) : null);
        }

        /// <summary>
        /// Read a <c>slice N ...</c> status line, <c>slice</c> beginning at
        /// <paramref name="body"/>, from <see cref="InterlockReports"/>' transport
        /// hook after FlexLib's own parser: <c>RF_frequency=</c> is the radio's word
        /// on the slice's frequency, and <c>in_use=0</c> its removal.
        /// </summary>
        internal static void Received(CommandConnection? connection, string text, int body)
        {
            if (connection == null) return;
            string rest = text.Substring(body + "slice ".Length).TrimEnd('\r', '\n');
            int space = rest.IndexOf(' ');
            if (space <= 0) return;
            if (!int.TryParse(rest.Substring(0, space), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index)) return;
            double? reported = null;
            foreach (string token in rest.Substring(space + 1).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (token == "in_use=0") { Removed(connection, index); return; }
                if (token.StartsWith("RF_frequency=", StringComparison.Ordinal)
                    && double.TryParse(token.Substring("RF_frequency=".Length), NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz))
                    reported = mhz;
            }
            if (reported is double at) Reported(connection, index, at);
        }

        private static Tunes Add(Tunes t, Written w)
        {
            var list = new List<Written>(t.Unresolved) { w };
            return new Tunes(t.LastWord, list.ToArray(), t.ReportedAt, t.SettledFrom, t.RemovedAt);
        }

        /// <summary><paramref name="t"/> without <paramref name="token"/>, or null when it does not hold it.</summary>
        private static Tunes? Remove(Tunes t, long token, out Written removed)
        {
            removed = default;
            var list = new List<Written>(t.Unresolved.Count);
            bool found = false;
            foreach (var w in t.Unresolved)
            {
                if (w.Token == token) { removed = w; found = true; continue; }
                list.Add(w);
            }
            return found ? new Tunes(t.LastWord, list.ToArray(), t.ReportedAt, t.SettledFrom, t.RemovedAt) : null;
        }

        private static void Change(CommandConnection connection, int index, Func<Tunes, Tunes> change)
        {
            var book = Books.GetValue(connection, _ => new Book());
            lock (book.Lock)
            {
                var now = book.Current;
                var before = now.Of(index);
                var after = change(before);
                if (!ReferenceEquals(before, after)) Volatile.Write(ref book.Current, now.With(index, after));
            }
        }

        private static void ChangeRecalls(CommandConnection connection, Func<IReadOnlyList<Recall>, Recall[]> change)
        {
            var book = Books.GetValue(connection, _ => new Book());
            lock (book.Lock)
            {
                var now = book.Current;
                Volatile.Write(ref book.Current, now.WithRecalls(change(now.Recalls)));
            }
        }

        /// <summary>Replace recall <paramref name="token"/> by <paramref name="change"/>'s answer, or drop it when that is null.</summary>
        private static void ChangeRecall(CommandConnection connection, long token, Func<Recall, Recall?> change)
        {
            if (!Books.TryGetValue(connection, out var book)) return;
            lock (book.Lock)
            {
                var now = book.Current;
                var list = new List<Recall>(now.Recalls.Count);
                bool found = false;
                foreach (var r in now.Recalls)
                {
                    if (r.Token != token) { list.Add(r); continue; }
                    found = true;
                    if (change(r) is { } kept) list.Add(kept);
                }
                if (found) Volatile.Write(ref book.Current, now.WithRecalls(list.ToArray()));
            }
        }

        private static void Trace(int index, double mhz, string how) =>
            Tracing.TraceLine("Slice tune evidence: slice " + index.ToString(CultureInfo.InvariantCulture) + " "
                + mhz.ToString("0.000000", CultureInfo.InvariantCulture) + " MHz " + how, System.Diagnostics.TraceLevel.Verbose);
    }
}
