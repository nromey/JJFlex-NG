using System;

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
    /// Moved here from <c>SpokenSeriesTests</c> on 2026-12-12, when
    /// <c>RxLagShifterTests.Writing_rendering_and_splicing_allocate_nothing</c>
    /// failed once in three full runs with 3,384 bytes counted, under 8 KB, the
    /// shape above, and passed every time on its own.
    /// </para>
    /// </summary>
    internal static class AllocationCount
    {
        public static long CountedWithoutCollections(Action work)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                bool region = false;
                for (long size = 16L * 1024 * 1024; size >= 1024 * 1024 && !region; size /= 2)
                {
                    try { region = GC.TryStartNoGCRegion(size); break; }
                    catch (ArgumentOutOfRangeException) { }
                }
                long before = GC.GetAllocatedBytesForCurrentThread();
                work();
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                bool held = System.Runtime.GCSettings.LatencyMode == System.Runtime.GCLatencyMode.NoGCRegion;
                if (held) GC.EndNoGCRegion();
                if (region && held) return bytes;
            }
            throw new InvalidOperationException("no count was held free of collections in three tries");
        }
    }
}
