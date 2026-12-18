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
    /// radio has said of it, per command connection (#1444, repair round eleven,
    /// Codex's fourteenth recheck, blocking 1). The evidence an Audio Check's
    /// hold judges a drive change against, beside FlexLib's cache.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why it lives on the connection.</b> Round ten kept the evidence in each
    /// check's power claim, from the claim's opening. Codex's two probes showed
    /// what that misses: a drive of ours written BEFORE the claim opened (a
    /// typed -5 dBm whose cache an older +5 report then put back; a raw
    /// -10 dBm answered by a reply with no status, which never reaches FlexLib's
    /// cache) was not seen, so a later +3 or -5 read as a lowering from +5 and
    /// went out as a raise. Evidence has the lifetime of what it describes: a
    /// written drive is evidence until the radio resolves it or the connection
    /// changes, whoever was holding the transmitter at the time.
    /// </para>
    /// <para>
    /// <b>Keyed by the connection and the transverter's index.</b> FlexLib gives
    /// a transverter no identity beyond its index and the object it builds for
    /// that index (<c>Radio.ParseStatus</c>, case <c>xvtr</c>: found by index,
    /// built anew when missing, removed on <c>in_use=0</c>), so a transverter
    /// removed and re-created at the same index cannot be told from the first.
    /// That is treated conservatively: a removal drops nothing, so a lowering
    /// written to the old one still bounds the new one until the radio reports
    /// a drive at or under it, or the connection changes.
    /// </para>
    /// <para>
    /// <b>Per index it holds three things</b>, and the hold's bound is the lowest
    /// of them, beside FlexLib's cache (<see cref="Snapshot.Bound"/>):
    /// </para>
    /// <list type="bullet">
    /// <item><b>The radio's last word</b>: the last <c>max_power=</c> its
    /// status reported on this connection, or a raw drive of ours its reply
    /// accepted (replies and statuses arrive in order on one connection, so a
    /// reply's acceptance is where the radio stands as of that reply).</item>
    /// <item><b>The lowest unresolved typed write</b>: FlexLib's
    /// <c>Xvtr.MaxPower</c> setter sends with no reply handler, so a typed
    /// write is resolved only by a status reporting a drive at or under it.
    /// Only the lowest is kept: a status that resolves it resolves every typed
    /// write above it too, and one that does not leaves it the lowest, so the
    /// bound is the same as with every write kept.</item>
    /// <item><b>Every unresolved raw write</b>, each by its own token, resolved
    /// by its reply (accepted: it becomes the radio's last word; refused: it
    /// is dropped) or by a status reporting a drive at or under it.</item>
    /// </list>
    /// <para>
    /// <b>A status ABOVE an unresolved write does not resolve it</b>: it may have
    /// left the radio before our write was run (Codex's probe: our -5, then an
    /// older +5 report; a +3 after that is a raise). That qualifies the brief's
    /// "a status resolves it". A raw write's acceptance does resolve it, and a
    /// status after the acceptance is then a later change, so the radio's own
    /// later raise is believed and a genuine lowering from it goes.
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
        /// <summary>One raw drive of ours, written and not yet answered.</summary>
        internal readonly record struct RawWrite(long Token, double Dbm, string Road);

        /// <summary>One transverter index's evidence, immutable.</summary>
        internal sealed class Drive
        {
            internal static readonly Drive Empty = new(null, null, Array.Empty<RawWrite>());

            internal Drive(double? lastWord, double? typedLowest, RawWrite[] raw)
            {
                LastWord = lastWord; TypedLowest = typedLowest; Raw = raw;
            }

            /// <summary>The radio's last word on this connection: its status, or a raw write of ours it accepted; null before either.</summary>
            internal double? LastWord { get; }
            /// <summary>The lowest typed drive of ours written and not yet resolved by a status at or under it; null when none.</summary>
            internal double? TypedLowest { get; }
            /// <summary>Raw drives of ours written and not yet answered or resolved, oldest first.</summary>
            internal IReadOnlyList<RawWrite> Raw { get; }

            /// <summary>The lowest of the three; null when there is no evidence at all.</summary>
            internal double? Bound
            {
                get
                {
                    double? low = LastWord;
                    if (TypedLowest is double t && (low == null || t < low)) low = t;
                    foreach (var w in Raw) if (low == null || w.Dbm < low) low = w.Dbm;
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

        /// <summary>How close two drives in dBm must be to count as the same (the radio speaks hundredths).</summary>
        private const double Same = 0.005;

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
        /// A typed drive of ours (FlexLib's <c>Xvtr.MaxPower</c> setter) has just
        /// written <paramref name="dbm"/> on transverter <paramref name="index"/>:
        /// the value the setter wrote, after its clamp. Called after the setter,
        /// which caches the value before it sends, so FlexLib's cache covers the
        /// moment between the bytes and this record.
        /// </summary>
        internal static void TypedWritten(CommandConnection? connection, int index, double dbm, string road)
        {
            if (connection == null) return;
            Change(connection, index, d =>
                d.TypedLowest is double was && was <= dbm + Same ? d : new Drive(d.LastWord, dbm, (RawWrite[])d.Raw));
            Trace(index, dbm, "written by " + road + ", unresolved until the radio reports a drive at or under it");
        }

        /// <summary>
        /// A raw drive of ours, <paramref name="dbm"/> on transverter
        /// <paramref name="index"/>, is about to be handed to the transport.
        /// Recorded BEFORE the bytes, so its reply cannot arrive ahead of it.
        /// Returns its token, for <see cref="Answered"/> or <see cref="Withdrawn"/>;
        /// 0 when there is no connection. The value is FlexLib's own floor of
        /// -10 dBm applied, as the radio would: a lower ask is recorded where the
        /// radio can be, never below it.
        /// </summary>
        internal static long RawWriting(CommandConnection? connection, int index, double dbm, string road)
        {
            if (connection == null) return 0;
            double value = Math.Max(-10.0, dbm);
            long token = Interlocked.Increment(ref _token);
            Change(connection, index, d =>
            {
                var raw = new List<RawWrite>(d.Raw) { new RawWrite(token, value, road) };
                return new Drive(d.LastWord, d.TypedLowest, raw.ToArray());
            });
            Trace(index, value, "about to be written raw by " + road + ", unresolved until its reply or a report at or under it");
            return token;
        }

        /// <summary>The raw write <paramref name="token"/> never reached the transport: it is no evidence.</summary>
        internal static void Withdrawn(CommandConnection? connection, long token)
        {
            if (connection == null || token == 0) return;
            ChangeEach(connection, d => Without(d, token, out _).Drive);
        }

        /// <summary>
        /// The radio answered the raw write <paramref name="token"/>: accepted, it
        /// is the radio's last word (where it stands as of this reply); refused,
        /// it changed nothing and is dropped.
        /// </summary>
        internal static void Answered(CommandConnection? connection, long token, bool accepted)
        {
            if (connection == null || token == 0) return;
            ChangeEach(connection, d =>
            {
                var (rest, found) = Without(d, token, out double dbm);
                if (!found) return d;
                return accepted ? new Drive(dbm, rest.TypedLowest, (RawWrite[])rest.Raw) : rest;
            });
        }

        /// <summary>
        /// The radio reported transverter <paramref name="index"/>'s drive as
        /// <paramref name="dbm"/> on <paramref name="connection"/>: its last word,
        /// and every write of ours at or above it is resolved. A write below it
        /// stays: the report may have left the radio before that write was run.
        /// </summary>
        internal static void Reported(CommandConnection? connection, int index, double dbm)
        {
            if (connection == null) return;
            Change(connection, index, d =>
            {
                double? typed = d.TypedLowest is double t && t >= dbm - Same ? null : d.TypedLowest;
                var raw = new List<RawWrite>();
                foreach (var w in d.Raw) if (w.Dbm < dbm - Same) raw.Add(w);
                return new Drive(dbm, typed, raw.ToArray());
            });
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

        private static (Drive Drive, bool Found) Without(Drive d, long token, out double dbm)
        {
            dbm = 0;
            bool found = false;
            var raw = new List<RawWrite>(d.Raw.Count);
            foreach (var w in d.Raw)
            {
                if (w.Token == token) { found = true; dbm = w.Dbm; continue; }
                raw.Add(w);
            }
            return (found ? new Drive(d.LastWord, d.TypedLowest, raw.ToArray()) : d, found);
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
