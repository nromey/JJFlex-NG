#nullable enable
using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using Flex.Smoothlake.FlexLib;

namespace Radios
{
    /// <summary>
    /// The transmit ROUTE the radio reports for a slice, read off the command
    /// transport's incoming status lines, per connection (#1444, repair round
    /// five): the slice's transmit antenna (<c>txant=</c>), whether it is the
    /// transmit slice (<c>tx=</c>), and its removal (<c>in_use=0</c>). Never
    /// FlexLib's cache, and never its property notification, for the reason
    /// <see cref="TransmitPowerReports"/> gives: FlexLib's <c>Slice.TXAnt</c>
    /// setter caches the value and raises the notification before the radio
    /// has said a word, so a refused selection still reads as made.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why a check needs it.</b> A power setting means a share of whatever
    /// the setting drives: on a transverter port, of that port's drive; on the
    /// amplifier, of the amplifier's maximum. Loopback and the off-air take
    /// hold setting 1 as a setting only because they transmit on an XVT port,
    /// so the port is part of what the radio must have confirmed, and moving
    /// it must break the check's power claim (<see cref="CheckPowerClaim"/>).
    /// </para>
    /// <para>
    /// Read on the same transport hook as the interlock and the power reports
    /// (<see cref="InterlockReports.Watch"/>), after FlexLib's own parser.
    /// A slice line with none of the three keys is not a report here.
    /// </para>
    /// </remarks>
    internal static class TransmitRouteReports
    {
        /// <summary>
        /// One slice status line's route facts, numbered across every
        /// connection in arrival order. Null where the line said nothing of it.
        /// </summary>
        /// <remarks>
        /// <c>Owner</c> (repair round six): the GUI client the slice belongs to,
        /// by the radio's <c>client_handle=</c> on this line or the last line
        /// for this slice on this connection that carried one; null when the
        /// radio has never said. Every client sees every slice's status, and in
        /// MultiFlex each GUI client designates its own transmit slice, so
        /// another client's <c>tx=1</c> says nothing about ours.
        /// </remarks>
        internal readonly record struct Report(long Sequence, int Slice, string? TxAnt, bool? Transmit, bool Removed, uint? Owner = null);

        /// <summary>Each connection's last reported owner per slice index (repair round six).</summary>
        private static readonly ConditionalWeakTable<CommandConnection, ConcurrentDictionary<int, uint>> Owners = new();

        /// <summary>
        /// THE one ownership rule for a competing transmit designation (#1444,
        /// repair round seven): true only on positive evidence that ANOTHER
        /// client owns the slice. That is a non-zero <c>client_handle</c> the
        /// radio reported for it (<paramref name="reportedOwner"/>, from this
        /// record: on the claim's connection, and since the slice's last
        /// removal, which clears it), that differs from this client's own
        /// known, non-zero handle (<paramref name="ours"/>). Zero, never
        /// reported, or our own handle unknown: not another client's, so the
        /// caller treats the slice as ours and refuses.
        /// </summary>
        /// <remarks>
        /// Asked at the report path (<c>CheckPowerClaim.OnRouteReport</c>, with
        /// the report's own <see cref="Report.Owner"/>) and at the roster path
        /// (<c>CheckPowerClaim.DesignationRefusalNow</c>, with
        /// <see cref="OwnerOf"/> for the slice's index, plus FlexLib's own
        /// cached handle for that slice object agreeing, which binds the record
        /// to the object's lifetime). Both read this record; the roster only
        /// adds a condition, so it can refuse where the report path would not,
        /// never the other way.
        /// </remarks>
        internal static bool IsAnotherClients(uint? reportedOwner, uint ours) =>
            reportedOwner is uint owner && owner != 0
            && ours != 0 && ours != FlexBase.NoClientHandle && owner != ours;

        /// <summary>The owner the radio last reported for slice <paramref name="index"/> on <paramref name="connection"/>, or null.</summary>
        internal static uint? OwnerOf(CommandConnection? connection, int index) =>
            connection != null && Owners.TryGetValue(connection, out var owners) && owners.TryGetValue(index, out uint owner)
                ? owner : null;

        private static long _sequence;

        /// <summary>The number of the last report; a claim marks it at a send, and counts only later ones.</summary>
        internal static long Sequence => Interlocked.Read(ref _sequence);

        /// <summary>A report arrived on a connection, after FlexLib parsed it. On the transport's receive thread.</summary>
        internal static event Action<CommandConnection, Report>? Reported;

        /// <summary>
        /// Read a slice status line, <c>S&lt;handle&gt;|slice N ...</c>, whose
        /// <c>slice</c> begins at <paramref name="body"/>: called by
        /// <see cref="InterlockReports"/>' transport hook for every such line.
        /// </summary>
        internal static void Received(CommandConnection? connection, string text, int body)
        {
            if (connection == null) return;
            string rest = text.Substring(body + "slice ".Length).TrimEnd('\r', '\n');
            int space = rest.IndexOf(' ');
            if (space <= 0) return;
            if (!int.TryParse(rest.Substring(0, space), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index)) return;
            string? txant = null;
            bool? transmit = null;
            bool removed = false;
            uint? handle = null;
            foreach (string token in rest.Substring(space + 1).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = token.IndexOf('=');
                if (eq <= 0) continue;
                string key = token.Substring(0, eq), value = token.Substring(eq + 1);
                switch (key)
                {
                    case "txant": txant = value; break;
                    case "tx": transmit = value == "1"; break;
                    case "in_use": if (value == "0") removed = true; break;
                    case "client_handle": handle = Hex(value); break;
                }
            }
            var owners = Owners.GetValue(connection, _ => new ConcurrentDictionary<int, uint>());
            // A zero handle is no owner (repair round seven): FlexLib's own
            // default is zero, so the radio saying zero is not evidence of any
            // client, and it withdraws whatever owner was recorded before.
            if (handle is uint h)
            {
                if (h == 0) owners.TryRemove(index, out _);
                else owners[index] = h;
            }
            uint? owner = owners.TryGetValue(index, out uint known) ? known : null;
            // A removed slice's number is free for anyone's next slice.
            if (removed) owners.TryRemove(index, out _);
            if (txant == null && transmit == null && !removed) return;
            var report = new Report(Interlocked.Increment(ref _sequence), index, txant, transmit, removed, owner);
            try { Reported?.Invoke(connection, report); } catch { }
        }

        /// <summary>A <c>client_handle=</c> value, <c>0x</c>-prefixed hex as the radio sends it, or null.</summary>
        private static uint? Hex(string value)
        {
            if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) value = value.Substring(2);
            return uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint h) ? h : null;
        }
    }
}
