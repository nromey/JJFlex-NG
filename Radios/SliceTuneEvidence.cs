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
    /// with the radio's last word on that slice's frequency, per command
    /// connection and slice index (#1444, repair round eleven, Codex's
    /// fourteenth recheck, blocking 2). The evidence the band gate
    /// (<see cref="FlexBase.TransmitSliceTuneStaysInBand"/>) reads: every band
    /// the slice may be on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why it is not the echo guard's any more.</b> Round ten counted the
    /// echo guard's written, unanswered requests, which the guard forgot after
    /// ten seconds, or (asked and not yet written) past the newest 64, and which
    /// only the guarded tune road ever reached. Codex showed all three: a clock
    /// past the bound, 65 queued requests, and a raw <c>slice tune</c> sent past
    /// the guard each left a cross-band tune possibly on the radio and uncounted.
    /// The guard keeps its reader model (what to show as the slice's one value,
    /// and when to give up on that); this keeps the safety evidence, which has
    /// no timeout and no cap.
    /// </para>
    /// <para>
    /// <b>Recorded at the write, with the value written.</b> Every raw road
    /// comes through <see cref="FlexBase.SendReplyCommandRecorded"/>, which
    /// records a <c>slice tune N F</c> before its bytes and marks it written when
    /// FlexLib's synchronous write returns. A typed tune (FlexLib's
    /// <c>Slice.Freq</c> setter, whose reply FlexLib keeps) is recorded after the
    /// setter returns (<see cref="TypedWritten"/>).
    /// </para>
    /// <para>
    /// <b>What resolves it: the radio, never time.</b>
    /// </para>
    /// <list type="bullet">
    /// <item><b>Its own reply.</b> Accepted: the radio is on its frequency as of
    /// that reply, which becomes the slice's last word. Refused with the
    /// frequency the radio kept: that becomes the last word. Refused with
    /// nothing readable: it is dropped (it changed nothing).</item>
    /// <item><b>A reply that settles where the slice is also settles every tune
    /// of ours FULLY WRITTEN BEFORE that reply's own tune was recorded</b>: those
    /// bytes were on the wire first, so the radio ran them first (one
    /// connection, run in order), and the later tune's outcome is where the
    /// slice is after them. A tune written concurrently is not settled by it.
    /// This is how a typed tune, whose reply FlexLib keeps, is resolved.</item>
    /// <item><b>A status reporting the slice at exactly a tune's frequency</b>
    /// resolves that tune; nothing is lost, since the last word then names the
    /// same band. A status reporting any other frequency resolves nothing: it
    /// may have left the radio before our tune was run.</item>
    /// <item><b>A connection change drops all of it, and so does the slice's
    /// removal</b> (<c>slice N in_use=0</c>), after which its index may be
    /// another slice's.</item>
    /// </list>
    /// <para>
    /// <b>One coherent snapshot.</b> The slice's last word and its unresolved
    /// tunes are published together, immutable, with one <see cref="Volatile"/>
    /// write, so a reader never sees a tune resolved without the frequency that
    /// resolved it: never neither. Read with one read, no lock, no FlexLib
    /// collection, no I/O, so a future write gate (S4) can ask it at the bytes.
    /// </para>
    /// </remarks>
    internal static class SliceTuneEvidence
    {
        /// <summary>
        /// One tune of ours, written and unresolved. <see cref="Recorded"/> and
        /// <see cref="Done"/> are places in one process-wide order: recorded
        /// before its bytes, done when its write returned
        /// (<see cref="long.MaxValue"/> until then).
        /// </summary>
        internal readonly record struct Written(long Token, double Mhz, long Recorded, long Done, string Road);

        /// <summary>One slice index's evidence, immutable.</summary>
        internal sealed class Tunes
        {
            internal static readonly Tunes Empty = new(null, Array.Empty<Written>());
            internal Tunes(double? lastWord, Written[] unresolved) { LastWord = lastWord; Unresolved = unresolved; }
            /// <summary>The radio's last word on the slice's frequency on this connection, in MHz: a status, or a tune of ours its reply settled; null before either.</summary>
            internal double? LastWord { get; }
            /// <summary>Tunes of ours written and not yet resolved, oldest first.</summary>
            internal IReadOnlyList<Written> Unresolved { get; }
        }

        /// <summary>One connection's evidence, published whole and never changed.</summary>
        internal sealed class Snapshot
        {
            internal static readonly Snapshot None = new(new Dictionary<int, Tunes>());
            private readonly Dictionary<int, Tunes> _byIndex;
            internal Snapshot(Dictionary<int, Tunes> byIndex) { _byIndex = byIndex; }
            /// <summary>Slice <paramref name="index"/>'s evidence; <see cref="Tunes.Empty"/> when none.</summary>
            internal Tunes Of(int index) => _byIndex.TryGetValue(index, out var t) ? t : Tunes.Empty;
            internal Snapshot With(int index, Tunes tunes)
            {
                var copy = new Dictionary<int, Tunes>(_byIndex);
                if (tunes.LastWord == null && tunes.Unresolved.Count == 0) copy.Remove(index); else copy[index] = tunes;
                return new Snapshot(copy);
            }
        }

        private sealed class Book
        {
            public readonly object Lock = new();
            public Snapshot Current = Snapshot.None;
        }

        private static readonly ConditionalWeakTable<CommandConnection, Book> Books = new();
        private static long _order;
        private static long _token;

        /// <summary>The evidence on <paramref name="connection"/> now, with one read and no lock; <see cref="Snapshot.None"/> when none (or no connection).</summary>
        internal static Snapshot On(object? connection) =>
            connection is CommandConnection c && Books.TryGetValue(c, out var book) ? Volatile.Read(ref book.Current) : Snapshot.None;

        /// <summary>
        /// <paramref name="command"/> is a <c>slice tune N F</c>: its slice index
        /// and its frequency in MHz, as the radio reads them.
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
        /// A raw tune of ours, slice <paramref name="index"/> to
        /// <paramref name="mhz"/>, is about to be handed to the transport: recorded
        /// before its bytes. Returns its token (0 with no connection), for
        /// <see cref="WriteReturned"/>, <see cref="Withdrawn"/> and <see cref="Answered"/>.
        /// </summary>
        internal static long Writing(CommandConnection? connection, int index, double mhz, string road)
        {
            if (connection == null) return 0;
            long token = Interlocked.Increment(ref _token);
            Change(connection, index, t => Add(t, new Written(token, mhz, Interlocked.Increment(ref _order), long.MaxValue, road)));
            Trace(index, mhz, "about to be written by " + road + ", unresolved until the radio answers it");
            return token;
        }

        /// <summary>FlexLib's write of <paramref name="token"/> returned: its bytes are on the wire, ahead of anything recorded from now.</summary>
        internal static void WriteReturned(CommandConnection? connection, int index, long token)
        {
            if (connection == null || token == 0) return;
            long done = Interlocked.Increment(ref _order);
            Change(connection, index, t =>
            {
                var list = new List<Written>(t.Unresolved.Count);
                bool found = false;
                foreach (var w in t.Unresolved)
                {
                    if (w.Token == token) { list.Add(w with { Done = done }); found = true; }
                    else list.Add(w);
                }
                return found ? new Tunes(t.LastWord, list.ToArray()) : t;
            });
        }

        /// <summary>The raw tune <paramref name="token"/> never reached the transport: no evidence.</summary>
        internal static void Withdrawn(CommandConnection? connection, int index, long token)
        {
            if (connection == null || token == 0) return;
            Change(connection, index, t => Remove(t, token, out _) ?? t);
        }

        /// <summary>
        /// A typed tune of ours (FlexLib's <c>Slice.Freq</c> setter) has just
        /// written slice <paramref name="index"/> to <paramref name="mhz"/>: its
        /// bytes are on the wire. Resolved by a status at its frequency, or by a
        /// later tune of ours whose reply settles where the slice is.
        /// </summary>
        internal static void TypedWritten(CommandConnection? connection, int index, double mhz, string road)
        {
            if (connection == null) return;
            long token = Interlocked.Increment(ref _token);
            long at = Interlocked.Increment(ref _order);
            Change(connection, index, t => Add(t, new Written(token, mhz, at, at, road)));
            Trace(index, mhz, "written by " + road + ", whose reply FlexLib keeps; unresolved until the radio settles the slice");
        }

        /// <summary>
        /// The radio answered the raw tune <paramref name="token"/>, on the
        /// receive thread, in order with its statuses: see the class remarks.
        /// <paramref name="text"/> is the reply's body, which on a refusal can name
        /// the frequency the radio kept.
        /// </summary>
        internal static void Answered(CommandConnection? connection, int index, long token, bool accepted, string? text)
        {
            if (connection == null || token == 0) return;
            Change(connection, index, t =>
            {
                var rest = Remove(t, token, out var answered);
                if (rest == null) return t;
                double? settled = accepted ? answered.Mhz
                    : FlexBase.TryKeptFrequency(text ?? "", out double kept) ? kept : null;
                if (settled is not double at) return rest;
                // Settled: so is every tune of ours fully written before this one was recorded.
                var list = new List<Written>();
                foreach (var w in rest.Unresolved) if (w.Done >= answered.Recorded) list.Add(w);
                return new Tunes(at, list.ToArray());
            });
        }

        /// <summary>
        /// The radio reported slice <paramref name="index"/> at <paramref name="mhz"/>:
        /// its last word, and a tune of ours at exactly that frequency is resolved.
        /// </summary>
        internal static void Reported(CommandConnection? connection, int index, double mhz)
        {
            if (connection == null) return;
            Change(connection, index, t =>
            {
                var list = new List<Written>();
                foreach (var w in t.Unresolved) if (Hz(w.Mhz) != Hz(mhz)) list.Add(w);
                return new Tunes(mhz, list.ToArray());
            });
        }

        /// <summary>Slice <paramref name="index"/> is gone on <paramref name="connection"/>: its evidence with it.</summary>
        internal static void Removed(CommandConnection? connection, int index)
        {
            if (connection == null) return;
            Change(connection, index, _ => Tunes.Empty);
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

        private static long Hz(double mhz) => (long)Math.Round(mhz * 1_000_000.0);

        private static Tunes Add(Tunes t, Written w)
        {
            var list = new List<Written>(t.Unresolved) { w };
            return new Tunes(t.LastWord, list.ToArray());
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
            return found ? new Tunes(t.LastWord, list.ToArray()) : null;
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

        private static void Trace(int index, double mhz, string how) =>
            Tracing.TraceLine("Slice tune evidence: slice " + index.ToString(CultureInfo.InvariantCulture) + " "
                + mhz.ToString("0.000000", CultureInfo.InvariantCulture) + " MHz " + how, System.Diagnostics.TraceLevel.Verbose);
    }
}
