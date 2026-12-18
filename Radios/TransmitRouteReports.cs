#nullable enable
using System;
using System.Globalization;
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
        internal readonly record struct Report(long Sequence, int Slice, string? TxAnt, bool? Transmit, bool Removed);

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
                }
            }
            if (txant == null && transmit == null && !removed) return;
            var report = new Report(Interlocked.Increment(ref _sequence), index, txant, transmit, removed);
            try { Reported?.Invoke(connection, report); } catch { }
        }
    }
}
