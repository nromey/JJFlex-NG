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
    /// <b>Keyed by the connection, the transverter's index, and the object's
    /// life at that index</b> (repair round sixteen, Codex's nineteenth
    /// recheck). FlexLib gives a transverter no identity beyond its index, and
    /// ends one object's life with <c>xvtr N in_use=0</c>: its parser removes
    /// the object, and the next status for that index creates a new one
    /// (<c>Radio.ParseStatus</c>, case <c>xvtr</c>). The same line ends the
    /// object's evidence here (<see cref="Removed"/>), told from inside
    /// FlexLib's parse of it before the object leaves the list or any
    /// subscriber runs (<see cref="InstallLifetimeHook"/>, repair round
    /// seventeen): the radio's word about
    /// it is gone, and the place of the removal is kept
    /// (<see cref="Drive.RemovedAt"/>), so a reply to a drive recorded before
    /// it can never become the new object's word. Until round sixteen a
    /// removal dropped nothing, which was safe only while a transverter
    /// absent from the roster was never judged by this book: round fifteen's
    /// fallback then let a dead object's +5 authorise a +2 to an index with
    /// no transverter at all.
    /// </para>
    /// <para>
    /// <b>A drive of ours still in flight outlives the removal, as a lowerer
    /// only.</b> It is a command to an index, not to an object: the radio runs
    /// it on whatever object holds the index when it arrives, a re-created one
    /// included. So it still lowers every bound read for that index, which
    /// refuses more and never less, and it never authorises anything: what
    /// lets a drive go is FlexLib's cache of a transverter the roster holds,
    /// or, for one it does not, the radio's settled word on the current object
    /// (<see cref="Snapshot.SettledBound"/>). Dropping it at the removal could
    /// leave the bound above a drive the radio is really running.
    /// </para>
    /// <para>
    /// <b>A command never vouches for itself</b> (round sixteen). The bytes
    /// read every bound without the entry of the line being judged
    /// (<see cref="Snapshot.Bound(int, long)"/>): the recorded send hands its
    /// token to its own line (<c>FlexBase.RecordedLine</c>).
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

            internal Drive(double? lastWord, Written[] pending, long removedAt = 0)
            {
                LastWord = lastWord; Pending = pending; RemovedAt = removedAt;
            }

            /// <summary>
            /// The radio's last word on this connection about the transverter now
            /// at this index: its last status, or a drive of ours its reply
            /// accepted; null before either, and from the object's removal until
            /// the radio speaks of the next one (repair round sixteen).
            /// </summary>
            internal double? LastWord { get; }
            /// <summary>Drives of ours recorded and not yet resolved, oldest first, whichever object they were recorded under.</summary>
            internal IReadOnlyList<Written> Pending { get; }
            /// <summary>
            /// Where, in <see cref="EvidenceOrder"/>, the last object at this index
            /// was removed (<c>in_use=0</c>); 0 when none has been (repair round
            /// sixteen). A drive recorded before it was recorded under an object
            /// that is gone.
            /// </summary>
            internal long RemovedAt { get; }

            /// <summary>The lowest of the last word and every pending drive; null when there is no evidence at all.</summary>
            internal double? Bound => BoundWithout(0);

            /// <summary>
            /// <see cref="Bound"/> without the pending drive <paramref name="own"/>
            /// (repair round sixteen): the bound a line reads at its own bytes,
            /// where its own record is never evidence for it. 0 excludes nothing.
            /// </summary>
            internal double? BoundWithout(long own)
            {
                double? low = LastWord;
                foreach (var w in Pending)
                    if ((own == 0 || w.Token != own) && (low == null || w.Dbm < low)) low = w.Dbm;
                return low;
            }

            /// <summary>
            /// The bound a drive to a transverter the roster does not hold is
            /// judged by (repair round sixteen): the radio's settled word on the
            /// current object, lowered by every other pending drive; null, so
            /// refused, when the radio has said nothing of the current object.
            /// A pending drive lowers it and never stands in for that word.
            /// </summary>
            internal double? SettledBoundWithout(long own) => LastWord is double ? BoundWithout(own) : null;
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

            /// <summary><see cref="Bound(int)"/> without the pending drive <paramref name="own"/>, the line being judged (repair round sixteen).</summary>
            internal double? Bound(int index, long own) => Of(index).BoundWithout(own);

            /// <summary>
            /// The bound for transverter <paramref name="index"/> when the roster
            /// does not hold it (repair round sixteen): null unless the radio has a
            /// word on the current object (<see cref="Drive.SettledBoundWithout"/>).
            /// </summary>
            internal double? SettledBound(int index, long own) => Of(index).SettledBoundWithout(own);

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
                return found ? new Drive(d.LastWord, list.ToArray(), d.RemovedAt) : d;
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
        /// <remarks>
        /// <b>A drive recorded before the object at its index was removed</b>
        /// (repair round sixteen): refused, it changed nothing and is dropped;
        /// accepted, it never becomes the word on the object there now, since
        /// it may have run on the one that is gone. It stays pending, as a
        /// lowerer only (it may equally have run on the new one), until a later
        /// drive of ours supersedes it or the connection changes.
        /// </remarks>
        internal static bool Answered(CommandConnection? connection, long token, bool accepted)
        {
            if (connection == null || token == 0) return false;
            bool became = false;
            ChangeEach(connection, d =>
            {
                var rest = Without(d, token, out var answered);
                if (rest == null) return d;
                if (!accepted) return rest;
                // Recorded under an object since removed: never the word on this one.
                if (answered.Recorded < d.RemovedAt) return d;
                became = true;
                // Superseded: written in full before this one was recorded, so run first.
                var list = new List<Written>(rest.Pending.Count);
                foreach (var w in rest.Pending) if (w.Done >= answered.Recorded) list.Add(w);
                return new Drive(answered.Dbm, list.ToArray(), d.RemovedAt);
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
            Change(connection, index, d => new Drive(dbm, (Written[])d.Pending, d.RemovedAt));
        }

        /// <summary>
        /// The transverter at <paramref name="index"/> is gone on
        /// <paramref name="connection"/> (repair round sixteen): the radio's word
        /// about it ends here, and the removal's place is kept, so nothing said
        /// of the dead object judges whatever is created at the index next. A
        /// drive of ours still pending stays, as a lowerer only (see the class
        /// remarks).
        /// </summary>
        /// <remarks>
        /// <b>Told in one place: FlexLib's parse of the removal</b> (repair round
        /// seventeen, Codex's twentieth recheck, blocking 2), through
        /// <c>Radio.XvtrLifeEnding</c> (<see cref="InstallLifetimeHook"/>): the
        /// moment the parser reads <c>in_use=0</c> for the index, right AFTER it
        /// marks the object ended (<c>Xvtr.EndLife</c>, so
        /// <c>Xvtr.LifeEnded</c> already reads true here), before the object
        /// leaves FlexLib's list, and before any <c>XvtrRemoved</c> subscriber
        /// runs, the rig's own included; and for an index FlexLib's list does not
        /// hold. End, then tell: the object is unknown to the check before its
        /// word ends, so neither can authorise a drive in between. (This said
        /// "before it marks the object ended" until repair round eighteen,
        /// Codex's twenty-first recheck; the code and MIGRATION.md item 35 have
        /// always ended first.) Round sixteen told it from a holding claim's <c>XvtrRemoved</c>
        /// handler and again from <see cref="Received"/>, which closed the window
        /// only for subscribers after the claim's. A second telling for one
        /// removal is still a no-op while nothing has been said or recorded since.
        /// </remarks>
        internal static void Removed(CommandConnection? connection, int index)
        {
            if (connection == null) return;
            long at = EvidenceOrder.Next();
            bool again = false;
            Change(connection, index, d =>
            {
                if (d.LastWord is null && d.RemovedAt != 0 && Array.TrueForAll((Written[])d.Pending, w => w.Recorded < d.RemovedAt)) { again = true; return d; }
                return new Drive(null, (Written[])d.Pending, at);
            });
            if (again) return;
            Tracing.TraceLine("Transverter drive evidence: transverter " + index.ToString(CultureInfo.InvariantCulture)
                + " removed; the radio's word on it ends, and nothing said of it judges the next transverter at that index",
                System.Diagnostics.TraceLevel.Info);
        }

        /// <summary>
        /// Read an <c>xvtr N ...</c> status line, <c>xvtr</c> beginning at
        /// <paramref name="body"/>: called by <see cref="InterlockReports"/>'
        /// transport hook, after FlexLib's own parser. A line with no
        /// <c>max_power=</c> is not a drive report. A line carrying
        /// <c>in_use=0</c>, by FlexLib's own test (<c>s.Contains("in_use=0")</c>),
        /// is a removal, and its word was already ended in FlexLib's parse of
        /// this same line (<see cref="InstallLifetimeHook"/>, repair round
        /// seventeen), so here it is not a report and nothing more.
        /// </summary>
        internal static void Received(CommandConnection? connection, string text, int body)
        {
            if (connection == null) return;
            string rest = text.Substring(body + "xvtr ".Length).TrimEnd('\r', '\n');
            int space = rest.IndexOf(' ');
            if (space <= 0) return;
            if (!int.TryParse(rest.Substring(0, space), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index)) return;
            // A removal: ended in FlexLib's parse of this line (repair round seventeen).
            if (rest.IndexOf("in_use=0", StringComparison.Ordinal) >= 0) return;
            foreach (string token in rest.Substring(space + 1).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!token.StartsWith("max_power=", StringComparison.Ordinal)) continue;
                if (double.TryParse(token.Substring("max_power=".Length), NumberStyles.Float, CultureInfo.InvariantCulture, out double dbm))
                    Reported(connection, index, dbm);
                return;
            }
        }

        private static int s_lifetimeHook;

        // The hook is in place before anything can be recorded here: the first
        // touch of this book installs it, so no word (a status read, or a reply
        // accepting a recorded drive, with or without a claim or a watch) is
        // ever recorded that a removal could not end.
        static TransverterDriveEvidence() => InstallLifetimeHook();

        /// <summary>
        /// Install the one place a transverter's word ends (repair round
        /// seventeen, MIGRATION.md item 35): FlexLib's <c>Radio.XvtrLifeEnding</c>,
        /// told inside its parse of <c>xvtr N in_use=0</c> after the object is
        /// ended and before it leaves the list or any <c>XvtrRemoved</c>
        /// subscriber runs. Installed once: by this book's first use, and by
        /// <see cref="InterlockReports.Watch"/> before it subscribes the reader
        /// that feeds this book.
        /// </summary>
        internal static void InstallLifetimeHook()
        {
            if (Interlocked.Exchange(ref s_lifetimeHook, 1) != 0) return;
            Radio.XvtrLifeEnding = (_, connection, index) => Removed(connection, index);
        }

        private static Drive Add(Drive d, Written w)
        {
            var list = new List<Written>(d.Pending) { w };
            return new Drive(d.LastWord, list.ToArray(), d.RemovedAt);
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
            return found ? new Drive(d.LastWord, list.ToArray(), d.RemovedAt) : null;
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
