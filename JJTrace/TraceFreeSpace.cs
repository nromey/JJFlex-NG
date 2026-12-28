using System;
using System.IO;
using System.Threading;

namespace JJTrace
{
    /// <summary>
    /// How much space the drive holding the live log has, asked on a pool thread
    /// and kept, so that no thread writing a line ever waits for a disk to answer.
    /// Lines are written on the command and audio threads too, and any one of them
    /// can be the line that fills a part.
    /// </summary>
    /// <remarks>
    /// Asked when a log opens and every 30 seconds while one is open. A figure
    /// older than two minutes (a drive that has stopped answering) is not used:
    /// not knowing means carry on, as it always has.
    /// </remarks>
    internal static class TraceFreeSpace
    {
        internal const int AskEveryMs = 30_000;
        internal const int UsableForMs = 120_000;

        private sealed record Figure(string Root, long Bytes, long AskedAt);

        private static volatile Figure _last;
        private static volatile string _path;
        private static int _asking;
        private static readonly Timer _timer = new Timer(_ => Ask(), null, Timeout.Infinite, Timeout.Infinite);

        /// <summary>The live log is at <paramref name="path"/>, or null for none.
        /// Does no disk work: the first question goes to the pool at once.</summary>
        internal static void Watch(string path)
        {
            _path = path;
            _timer.Change(path == null ? Timeout.Infinite : 0, path == null ? Timeout.Infinite : AskEveryMs);
        }

        /// <summary>Ask the drive. The timer's work; a test calls it to be sure of a figure.</summary>
        internal static void Ask()
        {
            if (Interlocked.Exchange(ref _asking, 1) != 0) return;
            try
            {
                string path = _path;
                if (path == null) return;
                long now = Environment.TickCount64;
                _last = new Figure(RootOf(path), Tracing.FreeBytesAt(path), now);
            }
            catch { _last = null; }
            finally { Volatile.Write(ref _asking, 0); }
        }

        /// <summary>The last figure for the drive <paramref name="path"/> is on, or
        /// <see cref="long.MaxValue"/> when there is none recent enough. Never asks.</summary>
        internal static long LastKnownAt(string path)
        {
            Figure last = _last;
            return last != null && Environment.TickCount64 - last.AskedAt <= UsableForMs
                && string.Equals(last.Root, RootOf(path), StringComparison.OrdinalIgnoreCase)
                ? last.Bytes : long.MaxValue;
        }

        /// <summary>Tests only: a figure asked for this long ago, and nobody asking
        /// again, or a question still on its way would replace it with a fresh one.</summary>
        internal static void AgeForTests(int ms)
        {
            Watch(null);
            SpinWait.SpinUntil(() => Volatile.Read(ref _asking) == 0, 10_000);
            if (_last is { } last) _last = last with { AskedAt = last.AskedAt - ms };
        }

        /// <summary>Tests only: no figure, and no question still being asked.</summary>
        internal static void ForgetForTests()
        {
            SpinWait.SpinUntil(() => Volatile.Read(ref _asking) == 0, 10_000);
            _last = null;
        }

        private static string RootOf(string path) => Path.GetPathRoot(Path.GetFullPath(path));
    }
}
