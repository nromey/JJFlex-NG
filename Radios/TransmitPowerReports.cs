#nullable enable
using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using Flex.Smoothlake.FlexLib;

namespace Radios
{
    /// <summary>
    /// The transmit and tune power the RADIO reports, read off the command
    /// transport's incoming status lines, per connection (#1444, repair round
    /// four). Never FlexLib's cache, and never its property notification.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why not <c>Radio.PropertyChanged("RFPower")</c>.</b> That notification
    /// is raised by FlexLib's own setter as it caches a value it has only been
    /// ASKED to send, and by the app's synthetic cache update after a raw
    /// restore (<c>FlexLibRestoreCache</c>), as well as by an incoming status.
    /// Codex's seventh recheck held the check's zero, queued the same zero
    /// through the ordinary setter, and the setter's notification was then read
    /// as the radio's report: the radio's 0x50000043 counted as "already set",
    /// and the check keyed, with no status from the radio at all. A status line
    /// on the transport cannot come from anywhere but the radio.
    /// </para>
    /// <para>
    /// <b>Where it is read.</b> On the hook the app already has on the
    /// transport's <c>DataReceived</c> (<see cref="InterlockReports.Watch"/>),
    /// which FlexLib's own parser is subscribed to first, so FlexLib has parsed
    /// a line before this records it. No vendor change. Only the current
    /// power: a <c>transmit band</c> line is a band's memory, not the power
    /// now, and is not a report here.
    /// </para>
    /// </remarks>
    internal static class TransmitPowerReports
    {
        /// <summary>One incoming status line's powers, numbered across every connection in arrival order.</summary>
        internal readonly record struct Report(long Sequence, int? Rf, int? Tune);

        private static long _sequence;

        /// <summary>The number of the last report; a claim records it as it opens, and counts only later ones.</summary>
        internal static long Sequence => Interlocked.Read(ref _sequence);

        // The last transmit power each connection's radio reported (#1444,
        // repair round six, S4): the radio's own word, never the cache.
        private static readonly ConditionalWeakTable<CommandConnection, StrongBox<int>> s_lastRf = new();
        // And its tune power (repair round seven, S4's watch).
        private static readonly ConditionalWeakTable<CommandConnection, StrongBox<int>> s_lastTune = new();

        /// <summary>The tune power the radio last reported on <paramref name="connection"/>, or null when none (repair round seven).</summary>
        internal static int? LastTuneOn(CommandConnection? connection) =>
            connection != null && s_lastTune.TryGetValue(connection, out var box) ? Volatile.Read(ref box.Value) : null;

        /// <summary>
        /// The transmit power the radio last reported on <paramref name="connection"/>,
        /// or null when it has reported none there (#1444, repair round six, S4).
        /// </summary>
        internal static int? LastRfOn(CommandConnection? connection) =>
            connection != null && s_lastRf.TryGetValue(connection, out var box) ? Volatile.Read(ref box.Value) : null;

        /// <summary>A report arrived on a connection, after FlexLib parsed it. On the transport's receive thread.</summary>
        internal static event Action<CommandConnection, Report>? Reported;

        /// <summary>
        /// Read a transmit status line, <c>S&lt;handle&gt;|transmit ...</c>, whose
        /// <c>transmit</c> begins at <paramref name="body"/>: called by
        /// <see cref="InterlockReports"/>' transport hook for every such line.
        /// </summary>
        internal static void Received(CommandConnection? connection, string text, int body)
        {
            if (connection == null) return;
            int? rf = null, tune = null;
            string rest = text.Substring(body + "transmit ".Length).TrimEnd('\r', '\n');
            if (rest.StartsWith("band ", StringComparison.Ordinal)) return;
            foreach (string token in rest.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = token.IndexOf('=');
                if (eq <= 0) continue;
                string key = token.Substring(0, eq);
                if (key != "rfpower" && key != "tunepower") continue;
                // As FlexLib reads it: a whole number, held to 0 to 100; an
                // unreadable one is no report.
                if (!int.TryParse(token.Substring(eq + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)) continue;
                value = Math.Clamp(value, 0, 100);
                if (key == "rfpower") rf = value; else tune = value;
            }
            if (rf == null && tune == null) return;
            if (rf is int reported) Volatile.Write(ref s_lastRf.GetValue(connection, _ => new StrongBox<int>()).Value, reported);
            if (tune is int reportedTune) Volatile.Write(ref s_lastTune.GetValue(connection, _ => new StrongBox<int>()).Value, reportedTune);
            var report = new Report(Interlocked.Increment(ref _sequence), rf, tune);
            try { Reported?.Invoke(connection, report); } catch { }
        }
    }
}
