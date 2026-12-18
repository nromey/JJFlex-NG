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
    /// What this client has WRITTEN to a radio's transverter drive, and what the
    /// radio has said of it, per command connection (#1444, repair rounds eleven
    /// and twelve). The evidence an Audio Check's hold judges a drive change
    /// against, beside FlexLib's cache.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why it lives on the connection</b> (round eleven, Codex's fourteenth
    /// recheck, blocking 1): a drive of ours written BEFORE a check's claim
    /// opened must still bound a later drive, so the evidence has the lifetime
    /// of what it describes: from the write until the radio resolves it, or the
    /// connection changes, whoever was holding the transmitter at the time.
    /// </para>
    /// <para>
    /// <b>Tied to the command that made it</b> (round twelve, Codex's fifteenth
    /// recheck, blockings 1 and 2). Every drive of ours is a reply-bearing
    /// command recorded by <see cref="FlexBase.SendReplyCommandRecorded"/>: the
    /// value it carries is recorded before its bytes, kept only if the write's
    /// own outcome says it was written (the write pin's counter, MIGRATION.md
    /// item 22), and resolved only by:
    /// </para>
    /// <list type="bullet">
    /// <item><b>its own reply</b>: accepted, its value is the radio's last word
    /// (where the radio stands as of that reply); refused, it changed nothing
    /// and is dropped;</item>
    /// <item><b>a later command of ours that superseded it</b>: one recorded
    /// after this one's write had returned, whose reply accepted it, so the
    /// radio ran this one first and the later one's value is where it
    /// stands;</item>
    /// <item><b>a connection change</b>, which leaves the old book behind.</item>
    /// </list>
    /// <para>
    /// <b>A status updates the last word and nothing else.</b> Round eleven let
    /// a report at or under a write resolve it, so an older report that happened
    /// to match a write still in flight erased its token, a second older report
    /// then set the last word above it, and the write's own reply, finding no
    /// token, was ignored (Codex's probe: -10 dBm in flight, reports of -10 then
    /// +5, then the -10's acceptance; a -5 went out under the hold). A matching
    /// value is a candidate current value, never an answer.
    /// </para>
    /// <para>
    /// <b>The bound is conservative.</b> The lowest of the last word and every
    /// written command still unresolved (<see cref="Drive.Bound"/>): the radio
    /// may be at any of them.
    /// </para>
    /// <para>
    /// <b>Keyed by the connection and the transverter's index.</b> FlexLib gives
    /// a transverter no identity beyond its index (<c>Radio.ParseStatus</c>, case
    /// <c>xvtr</c>), so a transverter removed and re-created at the same index
    /// cannot be told from the first; a removal drops nothing, which refuses
    /// more and never less.
    /// </para>
    /// <para>
    /// <b>Read without a lock.</b> Every change publishes a new immutable
    /// <see cref="Snapshot"/> for the connection (<see cref="Volatile"/>), so a
    /// reader, including a future write gate (S4), takes it with one read: no
    /// claim lock, no FlexLib collection lock, no UI, no I/O. Writers take the
    /// connection's own private lock, never across a send.
    /// </para>
    /// </remarks>
    internal static class TransverterDriveEvidence
    {
        /// <summary>
        /// One drive of ours, recorded before its bytes and not yet resolved.
        /// <see cref="Recorded"/> and <see cref="Done"/> are places in
        /// <see cref="EvidenceOrder"/>: recorded before its bytes, done when its
        /// write was really written (<see cref="long.MaxValue"/> until then).
        /// </summary>
        internal readonly record struct Written(long Token, double Dbm, long Recorded, long Done, string Road);

        /// <summary>One transverter index's evidence, immutable.</summary>
        internal sealed class Drive
        {
            internal static readonly Drive Empty = new(null, Array.Empty<Written>());

            internal Drive(double? lastWord, Written[] pending) { LastWord = lastWord; Pending = pending; }

            /// <summary>The radio's last word on this connection: its last status, or a drive of ours its reply accepted; null before either.</summary>
            internal double? LastWord { get; }
            /// <summary>Drives of ours recorded and not yet resolved, oldest first.</summary>
            internal IReadOnlyList<Written> Pending { get; }

            /// <summary>The lowest of the last word and every pending drive; null when there is no evidence at all.</summary>
            internal double? Bound
            {
                get
                {
                    double? low = LastWord;
                    foreach (var w in Pending) if (low == null || w.Dbm < low) low = w.Dbm;
                    return low;
                }
            }
        }

        /// <summary>One connection's evidence, published whole and never changed.</summary>
        internal sealed class Snapshot
        {
            internal static readonly Snapshot None = new(new Dictionary<int, Drive>());

            private readonly Dictionary<int, Drive> _byIndex;
            internal Snapshot(Dictionary<int, Drive> byIndex) { _byIndex = byIndex; }

            /// <summary>Transverter <paramref name="index"/>'s evidence; <see cref="Drive.Empty"/> when none.</summary>
            internal Drive Of(int index) => _byIndex.TryGetValue(index, out var d) ? d : Drive.Empty;

            /// <summary>The transverter indexes with evidence.</summary>
            internal IEnumerable<int> Indexes => _byIndex.Keys;

            /// <summary>The lowest drive the evidence says transverter <paramref name="index"/> may be at; null when there is none.</summary>
            internal double? Bound(int index) => Of(index).Bound;

            internal Snapshot With(int index, Drive drive)
            {
                var copy = new Dictionary<int, Drive>(_byIndex) { [index] = drive };
                return new Snapshot(copy);
            }
        }

        private sealed class Book
        {
            public readonly object Lock = new();
            public Snapshot Current = Snapshot.None;
        }

        private static readonly ConditionalWeakTable<CommandConnection, Book> Books = new();
        private static long _token;

        /// <summary>
        /// The evidence on <paramref name="connection"/> now, with one read and no
        /// lock: <see cref="Snapshot.None"/> when none has been recorded (or no
        /// connection). A new connection starts with none.
        /// </summary>
        internal static Snapshot On(object? connection) =>
            connection is CommandConnection c && Books.TryGetValue(c, out var book) ? Volatile.Read(ref book.Current) : Snapshot.None;

        /// <summary>The evidence on <paramref name="radio"/>'s current command connection.</summary>
        internal static Snapshot OnCurrent(Radio? radio) => On(radio?.CurrentCommandConnection);

        /// <summary>
        /// A drive of ours, <paramref name="dbm"/> on transverter
        /// <paramref name="index"/>, is about to be handed to the transport: the
        /// value the command carries, recorded BEFORE its bytes so its reply
        /// cannot arrive ahead of it. Returns its token, for
        /// <see cref="WriteReturned"/>, <see cref="Withdrawn"/> and
        /// <see cref="Answered"/>; 0 when there is no connection. FlexLib's own
        /// floor of -10 dBm is applied, as the radio applies it.
        /// </summary>
        internal static long Writing(CommandConnection? connection, int index, double dbm, string road)
        {
            if (connection == null) return 0;
            double value = Math.Max(-10.0, dbm);
            long token = Interlocked.Increment(ref _token);
            long at = EvidenceOrder.Next();
            Change(connection, index, d => Add(d, new Written(token, value, at, long.MaxValue, road)));
            Trace(index, value, "about to be written by " + road + ", unresolved until its own reply, a later drive of ours"
                + " the radio accepted, or a new connection");
            return token;
        }

        /// <summary>
        /// The write of <paramref name="token"/> was really written, its writer
        /// returning at <paramref name="doneAt"/> in <see cref="EvidenceOrder"/>:
        /// from now on a later drive of ours, once accepted, supersedes it.
        /// </summary>
        internal static void WriteReturned(CommandConnection? connection, long token, long doneAt)
        {
            if (connection == null || token == 0) return;
            ChangeEach(connection, d =>
            {
                var list = new List<Written>(d.Pending.Count);
                bool found = false;
                foreach (var w in d.Pending)
                {
                    if (w.Token == token) { list.Add(w with { Done = doneAt }); found = true; }
                    else list.Add(w);
                }
                return found ? new Drive(d.LastWord, list.ToArray()) : d;
            });
        }

        /// <summary><see cref="WriteReturned(CommandConnection?, long, long)"/>, dated now.</summary>
        internal static void WriteReturned(CommandConnection? connection, long token) =>
            WriteReturned(connection, token, EvidenceOrder.Next());

        /// <summary>The write of <paramref name="token"/> was refused or failed: it never reached the radio, and is no evidence.</summary>
        internal static void Withdrawn(CommandConnection? connection, long token)
        {
            if (connection == null || token == 0) return;
            ChangeEach(connection, d => Without(d, token, out _) ?? d);
        }

        /// <summary>
        /// The radio answered the drive <paramref name="token"/>, on the receive
        /// thread, in order with its statuses. A reply whose token is gone (it
        /// was superseded, withdrawn, or its connection replaced) changes
        /// nothing. Accepted: its value is the radio's last word, and every drive
        /// of ours fully written before it was recorded is resolved by it.
        /// Refused: it alone is dropped. True when its value became the last word.
        /// </summary>
        internal static bool Answered(CommandConnection? connection, long token, bool accepted)
        {
            if (connection == null || token == 0) return false;
            bool became = false;
            ChangeEach(connection, d =>
            {
                var rest = Without(d, token, out var answered);
                if (rest == null) return d;
                if (!accepted) return rest;
                became = true;
                // Superseded: written in full before this one was recorded, so run first.
                var list = new List<Written>(rest.Pending.Count);
                foreach (var w in rest.Pending) if (w.Done >= answered.Recorded) list.Add(w);
                return new Drive(answered.Dbm, list.ToArray());
            });
            return became;
        }

        /// <summary>
        /// The radio reported transverter <paramref name="index"/>'s drive as
        /// <paramref name="dbm"/> on <paramref name="connection"/>: its last word,
        /// and nothing else. A drive of ours still pending stays pending, whatever
        /// the report says: it may have left the radio before our write was run,
        /// and only the write's own reply answers it.
        /// </summary>
        internal static void Reported(CommandConnection? connection, int index, double dbm)
        {
            if (connection == null) return;
            Change(connection, index, d => new Drive(dbm, (Written[])d.Pending));
        }

        /// <summary>
        /// Read an <c>xvtr N ...</c> status line, <c>xvtr</c> beginning at
        /// <paramref name="body"/>: called by <see cref="InterlockReports"/>'
        /// transport hook, after FlexLib's own parser. A line with no
        /// <c>max_power=</c> is not a drive report. <c>in_use=0</c> drops
        /// nothing (a re-created transverter is treated as the first).
        /// </summary>
        internal static void Received(CommandConnection? connection, string text, int body)
        {
            if (connection == null) return;
            string rest = text.Substring(body + "xvtr ".Length).TrimEnd('\r', '\n');
            int space = rest.IndexOf(' ');
            if (space <= 0) return;
            if (!int.TryParse(rest.Substring(0, space), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index)) return;
            foreach (string token in rest.Substring(space + 1).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!token.StartsWith("max_power=", StringComparison.Ordinal)) continue;
                if (double.TryParse(token.Substring("max_power=".Length), NumberStyles.Float, CultureInfo.InvariantCulture, out double dbm))
                    Reported(connection, index, dbm);
                return;
            }
        }

        private static Drive Add(Drive d, Written w)
        {
            var list = new List<Written>(d.Pending) { w };
            return new Drive(d.LastWord, list.ToArray());
        }

        /// <summary><paramref name="d"/> without <paramref name="token"/>, or null when it does not hold it.</summary>
        private static Drive? Without(Drive d, long token, out Written removed)
        {
            removed = default;
            bool found = false;
            var list = new List<Written>(d.Pending.Count);
            foreach (var w in d.Pending)
            {
                if (w.Token == token) { found = true; removed = w; continue; }
                list.Add(w);
            }
            return found ? new Drive(d.LastWord, list.ToArray()) : null;
        }

        private static void Change(CommandConnection connection, int index, Func<Drive, Drive> change)
        {
            var book = Books.GetValue(connection, _ => new Book());
            lock (book.Lock)
            {
                var now = book.Current;
                Volatile.Write(ref book.Current, now.With(index, change(now.Of(index))));
            }
        }

        /// <summary>Apply <paramref name="change"/> to every index's evidence on the connection (a token's index is not carried).</summary>
        private static void ChangeEach(CommandConnection connection, Func<Drive, Drive> change)
        {
            if (!Books.TryGetValue(connection, out var book)) return;
            lock (book.Lock)
            {
                var now = book.Current;
                var next = now;
                foreach (int index in now.Indexes)
                {
                    var before = now.Of(index);
                    var after = change(before);
                    if (!ReferenceEquals(before, after)) next = next.With(index, after);
                }
                if (!ReferenceEquals(next, now)) Volatile.Write(ref book.Current, next);
            }
        }

        private static void Trace(int index, double dbm, string how) =>
            Tracing.TraceLine("Transverter drive evidence: transverter " + index.ToString(CultureInfo.InvariantCulture) + " "
                + dbm.ToString("0.00", CultureInfo.InvariantCulture) + " dBm " + how, System.Diagnostics.TraceLevel.Info);
    }
}
