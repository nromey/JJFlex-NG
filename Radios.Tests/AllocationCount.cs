using System;
using System.Runtime;

namespace Radios.Tests
{
    /// <summary>
    /// Counting what an audio-thread path allocates, without the count picking
    /// up bytes it never allocated.
    /// <para>
    /// A background collection that starts mid-count, set off by another test's
    /// allocations on another thread, retires this thread's allocation block, and
    /// <c>GC.GetAllocatedBytesForCurrentThread</c> then reports up to 8 KB this
    /// thread never allocated (measured by Sprint 49 Track P2 repair 3,
    /// <c>RxContentClassifierTests</c>, whose pattern this follows). Inside a
    /// no-collection region no collection can start, so the count is exact. A
    /// region the runtime refuses, or one a collection ended anyway, is counted
    /// again, up to three tries.
    /// </para>
    /// <para>
    /// The three tries repeat what is counted. Something that allocates only the
    /// first time it happens would then escape the second try, so a count of a
    /// thing that happens once is <see cref="Once"/>, inside a
    /// <see cref="Retried"/> that starts the whole scenario afresh.
    /// </para>
    /// <para>
    /// Moved here from <c>SpokenSeriesTests</c> on 2026-12-12, when
    /// <c>RxLagShifterTests.Writing_rendering_and_splicing_allocate_nothing</c>
    /// failed once in three full runs with 3,384 bytes counted, under 8 KB, the
    /// shape above, and passed every time on its own.
    /// </para>
    /// </summary>
    /// <remarks>One source file, compiled into both test projects.</remarks>
    internal static class AllocationCount
    {
        /// <summary>The bytes <paramref name="work"/> allocates on this thread. It may be run up to three times.</summary>
        public static long CountedWithoutCollections(Action work)
        {
            long bytes = 0;
            Retried(() => bytes = Once(work));
            return bytes;
        }

        /// <summary>
        /// Runs a scenario that counts with <see cref="Once"/>, and starts it again, from
        /// the beginning, when a collection spoiled a count. Three tries.
        /// </summary>
        public static void Retried(Action scenario)
        {
            for (int left = 2; ; left--)
            {
                try { scenario(); return; }
                catch (CountSpoiledException) when (left > 0) { }
            }
        }

        /// <summary>The bytes <paramref name="work"/> allocates on this thread, run once. Throws when a collection spoiled the count.</summary>
        public static long Once(Action work)
        {
            bool region = false;
            for (long size = 16L * 1024 * 1024; size >= 1024 * 1024 && !region; size /= 2)
            {
                try { region = GC.TryStartNoGCRegion(size); break; }
                catch (ArgumentOutOfRangeException) { }
            }
            long bytes;
            bool held;
            try
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                work();
                bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            }
            finally
            {
                held = GCSettings.LatencyMode == GCLatencyMode.NoGCRegion;
                if (held) GC.EndNoGCRegion();
            }
            return region && held ? bytes : throw new CountSpoiledException();
        }

        private sealed class CountSpoiledException()
            : InvalidOperationException("no count was held free of collections in three tries");
    }
}
