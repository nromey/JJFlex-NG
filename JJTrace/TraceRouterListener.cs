using System;
using System.Diagnostics;
using System.Threading;

namespace JJTrace
{
    /// <summary>
    /// Sentences said to the operator that must not be written where they can be
    /// shared as they were said, and what to write instead (#768).
    ///
    /// <para>What is said is written down in many places: a dozen trace lines
    /// quote it, most of them only its beginning, and so does the output
    /// transcript. Rather than teach each of them, whoever says such a sentence
    /// gives it here first, and the two places everything passes through on its
    /// way to a file, <see cref="TraceRouterListener"/> and the transcript's
    /// writer, ask <see cref="Shared"/>.</para>
    /// </summary>
    public static class WithheldText
    {
        private sealed class Entry
        {
            public string Spoken, Start, Shared;
            /// <summary>Where the part that is not to be shared begins.</summary>
            public int From;
        }

        /// <summary>The newest this many are kept: far more than are said before their lines are written.</summary>
        internal const int Most = 128;

        /// <summary>A sentence is looked for by this much of its start.</summary>
        private const int StartLength = 24;

        // Replaced whole, never changed, so a line being written needs no lock.
        private static Entry[] _entries = Array.Empty<Entry>();
        private static readonly object _gate = new object();

        /// <summary>
        /// <paramref name="spoken"/> is about to be said, and from
        /// <paramref name="from"/> on it may not be shared: write
        /// <paramref name="shared"/> instead of as much of it as a line quotes.
        /// </summary>
        public static void Withhold(string spoken, int from, string shared)
        {
            if (string.IsNullOrEmpty(spoken) || from < 0 || from >= spoken.Length) return;
            var entry = new Entry
            {
                Spoken = spoken, From = from, Shared = shared ?? "",
                Start = spoken.Substring(0, Math.Min(StartLength, Math.Min(spoken.Length, from + 1))),
            };
            lock (_gate)
            {
                foreach (var e in _entries) if (e.Spoken == spoken) return;
                int keep = Math.Min(_entries.Length, Most - 1);
                var next = new Entry[keep + 1];
                Array.Copy(_entries, _entries.Length - keep, next, 0, keep);
                next[keep] = entry;
                Volatile.Write(ref _entries, next);
            }
        }

        /// <summary><paramref name="text"/> as it may be written: itself, unless it quotes a withheld sentence far enough to give any of the withheld part.</summary>
        public static string Shared(string text)
        {
            var entries = Volatile.Read(ref _entries);
            if (entries.Length == 0 || string.IsNullOrEmpty(text)) return text;
            int at = 0;
            while (at < text.Length)
            {
                // The earliest place any of them starts, and there the one quoted furthest.
                int first = -1, run = 0;
                Entry best = null;
                foreach (var e in entries)
                {
                    int i = text.IndexOf(e.Start, at, StringComparison.Ordinal);
                    if (i < 0 || (first >= 0 && i > first)) continue;
                    int n = 0;
                    while (n < e.Spoken.Length && i + n < text.Length && e.Spoken[n] == text[i + n]) n++;
                    if (first >= 0 && i == first && n <= run) continue;
                    first = i; run = n; best = e;
                }
                if (best == null) break;
                if (run > best.From)
                {
                    text = text.Substring(0, first) + best.Shared + text.Substring(first + run);
                    at = first + best.Shared.Length;
                }
                else at = first + 1;
            }
            return text;
        }
    }

    /// <summary>
    /// The one listener that stays in <c>Trace.Listeners</c> for the life of
    /// the process. It writes nothing itself; it passes every line through the
    /// coordinator's gate to whichever sink owns the current session.
    ///
    /// <para><b>Why the listener set stops changing.</b> The old design added a
    /// file listener when tracing came on and removed it when tracing went off,
    /// and closing a session called process-wide <c>Trace.Close</c>. Two things
    /// follow from that and both are defects. Between the remove and the add
    /// there are zero listeners, so lines written by anything that calls
    /// <c>System.Diagnostics.Trace.WriteLine</c> directly — which JJFlexWpf does
    /// in dozens of places, and FlexLib's panadapter does at frame rate —
    /// evaporate. And <c>Trace.Close</c> is process-wide: a caller closing ITS
    /// session closed everyone's, including a session that had replaced it
    /// moments earlier.</para>
    ///
    /// <para><b>Close is deliberately a no-op.</b> A process-lifetime router is
    /// never closed. Sessions are closed by the coordinator, on the sink it
    /// owns, under the gate. If anything in the process calls
    /// <c>Trace.Close()</c> it now costs nothing rather than taking the live
    /// trace with it.</para>
    ///
    /// <para><b>Lock order:</b> framework trace dispatch, then this gate, then
    /// the sink's own synchronisation. A lifecycle transition starts at the
    /// gate and calls only the owned sink's internal methods — never
    /// <c>Trace.WriteLine</c>, <c>Trace.Flush</c>, <c>Trace.Close</c>, never a
    /// change to <c>Trace.Listeners</c>, never a user callback and never a wait
    /// on a task. That is what keeps the two locks in one order.</para>
    /// </summary>
    internal sealed class TraceRouterListener : TraceListener
    {
        public override void Write(string message)
        {
            TraceCoordinator.RouteWrite(WithheldText.Shared(message));
        }

        public override void WriteLine(string message)
        {
            TraceCoordinator.RouteWriteLine(WithheldText.Shared(message));
        }

        public override void Flush()
        {
            TraceCoordinator.RouteFlush();
        }

        public override void Close()
        {
            // Nothing. See the class remarks: a process-wide Close must never
            // be able to take a session's sink down.
        }

        protected override void Dispose(bool disposing)
        {
            // Same reasoning as Close.
            base.Dispose(disposing);
        }
    }
}
