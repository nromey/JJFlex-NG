using System;
using System.Runtime;
using Xunit;

namespace Radios.Tests
{
    /// <summary>The count that the audio path's "allocates nothing" tests stand on (#1561).</summary>
    public class AllocationCountTests
    {
        private static object? _kept;

        [Fact]
        public void One_small_object_is_seen_and_no_object_is_no_bytes()
        {
            Assert.True(AllocationCount.CountedWithoutCollections(() => _kept = new object()) > 0);
            Assert.Equal(0, AllocationCount.CountedWithoutCollections(() => { }));
        }

        [Fact]
        public void Something_allocated_only_the_first_time_is_still_seen_when_a_collection_spoils_the_first_try()
        {
            int tries = 0;
            long bytes = 0;
            AllocationCount.Retried(() =>
            {
                bool happened = false;   // a fresh scenario each time, whose one thing allocates once
                bytes = AllocationCount.Once(() =>
                {
                    if (!happened) { happened = true; _kept = new object(); }
                    if (++tries == 1) GC.Collect();
                });
            });
            Assert.Equal(2, tries);
            Assert.True(bytes > 0);
        }

        [Fact]
        public void A_count_that_a_collection_always_spoils_is_a_failure_and_never_a_number()
        {
            int tries = 0;
            Assert.ThrowsAny<InvalidOperationException>(() => AllocationCount.CountedWithoutCollections(() => { tries++; GC.Collect(); }));
            Assert.Equal(3, tries);
        }

        [Fact]
        public void Work_that_throws_leaves_collections_running_again()
        {
            Assert.Throws<ArgumentException>(() => AllocationCount.Once(() => throw new ArgumentException("planted")));
            Assert.NotEqual(GCLatencyMode.NoGCRegion, GCSettings.LatencyMode);
        }
    }
}
