using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Flex.Smoothlake.FlexLib;
using JJTrace;
using Radios;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// A slice lookup that finds nothing is traced as a state, not per call.
    /// On 2026-12-18, split turned on with one slice left the transmit VFO at
    /// a position naming no slice, and the remote audio loop asks for that
    /// slice on every pass: a warning per miss wrote about 2.5 GB of trace in
    /// two minutes. Now a run of misses for a position writes one line where
    /// it starts and one where it ends.
    /// </summary>
    public sealed class SliceLookupMissTraceTests
    {
        // ── The decision, on its own ─────────────────────────────────────────

        [Fact]
        public void Many_misses_in_a_row_earn_one_line()
        {
            var misses = new SliceLookupMisses();
            Assert.NotNull(misses.Note(1, found: false, slices: 1));
            for (int i = 0; i < 10_000; i++) Assert.Null(misses.Note(1, found: false, slices: 1));
        }

        [Fact]
        public void The_hit_that_ends_a_run_earns_one_line_with_the_count_and_a_new_miss_starts_a_new_run()
        {
            var misses = new SliceLookupMisses();
            misses.Note(1, false, 1);
            misses.Note(1, false, 1);
            misses.Note(1, false, 1);
            string ended = misses.Note(1, found: true, slices: 2);
            Assert.Contains("vfo=1", ended, StringComparison.Ordinal);
            Assert.Contains("after 3 lookups", ended, StringComparison.Ordinal);
            Assert.Null(misses.Note(1, true, 2));              // more hits say nothing
            Assert.NotNull(misses.Note(1, false, 1));          // a miss again: one more line
            Assert.Null(misses.Note(1, false, 1));
        }

        [Fact]
        public void A_hit_with_no_run_open_says_nothing()
        {
            var misses = new SliceLookupMisses();
            for (int i = 0; i < 100; i++) Assert.Null(misses.Note(0, true, 1));
        }

        [Fact]
        public void Each_position_has_its_own_run()
        {
            var misses = new SliceLookupMisses();
            Assert.NotNull(misses.Note(1, false, 1));
            Assert.NotNull(misses.Note(2, false, 1));
            Assert.Null(misses.Note(1, false, 1));
            Assert.Null(misses.Note(2, false, 1));
            Assert.Null(misses.Note(0, true, 1));              // a hit elsewhere ends neither
            Assert.Null(misses.Note(1, false, 1));
            Assert.NotNull(misses.Note(2, true, 3));
            Assert.Null(misses.Note(1, false, 1));             // position 1's run is still open
        }

        [Fact]
        public void An_open_run_is_traced_again_when_the_slice_count_changes()
        {
            var misses = new SliceLookupMisses();
            misses.Note(3, false, 1);
            misses.Note(3, false, 1);
            string again = misses.Note(3, false, 2);
            Assert.NotNull(again);
            Assert.Contains("slices=2", again, StringComparison.Ordinal);
            Assert.Null(misses.Note(3, false, 2));
        }

        /// <summary>
        /// The record is bounded (#1468 repair 1): 10,000 distinct positions,
        /// each missed three times, keep 32 runs open and write 33 lines, one
        /// per tracked run and one where the overflow begins. The tracked run
        /// that ends next says how many lookups the overflow counted
        /// ((10,000 - 32) x 3 = 29,904), its slot is free, and the next new
        /// miss takes it.
        /// </summary>
        [Fact]
        public void Distinct_positions_past_the_cap_are_counted_not_tracked_and_the_count_is_said_when_a_run_ends()
        {
            var misses = new SliceLookupMisses();
            int lines = 0;
            for (int vfo = 0; vfo < 10_000; vfo++)
                for (int i = 0; i < 3; i++)
                    if (misses.Note(vfo, found: false, slices: 1) != null) lines++;
            Assert.Equal(SliceLookupMisses.MaxOpenRuns, misses.OpenRuns);
            Assert.Equal(32, misses.OpenRuns);
            Assert.Equal(33, lines);

            string ended = misses.Note(0, found: true, slices: 2);
            Assert.Contains("after 3 lookups", ended, StringComparison.Ordinal);
            Assert.Contains("29904 lookups at other positions", ended, StringComparison.Ordinal);
            Assert.Equal(31, misses.OpenRuns);

            Assert.NotNull(misses.Note(20_000, found: false, slices: 1));
            Assert.Equal(32, misses.OpenRuns);
        }

        // ── Through VFOToSlice itself ────────────────────────────────────────

        private static List<Slice> Roster(FlexBase rig) =>
            (List<Slice>)typeof(FlexBase).GetField("mySlices", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(rig)!;

        private static Slice AnySlice() => (Slice)RuntimeHelpers.GetUninitializedObject(typeof(Slice));

        /// <summary>
        /// The bench's shape, at a position no other test asks for: thousands
        /// of lookups of a missing position write one line, the lookup that
        /// finds it writes one, and a miss after that writes one more. Each
        /// lookup still answers as before: null for a miss, the slice for a hit.
        /// </summary>
        [Fact]
        public void VFOToSlice_traces_a_run_of_misses_once_and_still_answers_every_call()
        {
            const int vfo = 7;
            var captured = new List<string>();
            var listener = new CaptureMeterSetTests.CapturingListener(captured);
            Trace.Listeners.Add(listener);
            bool wasOn = Tracing.On;
            var savedSwitch = Tracing.TheSwitch;
            FlexBase rig = null;
            try
            {
                Tracing.TheSwitch = new TraceSwitch("sliceMisses", "sliceMisses") { Level = TraceLevel.Info };
                Tracing.On = true;
                rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
                var roster = Roster(rig);
                lock (roster) roster.Add(AnySlice());

                for (int i = 0; i < 5_000; i++) Assert.Null(rig.VFOToSlice(vfo));

                Slice eighth;
                lock (roster)
                {
                    for (int i = 0; i < 6; i++) roster.Add(AnySlice());
                    eighth = AnySlice();
                    roster.Add(eighth);
                }
                Assert.Same(eighth, rig.VFOToSlice(vfo));
                Assert.Same(eighth, rig.VFOToSlice(vfo));

                lock (roster) roster.RemoveRange(1, 7);
                for (int i = 0; i < 5_000; i++) Assert.Null(rig.VFOToSlice(vfo));
            }
            finally
            {
                Tracing.On = wasOn;
                Tracing.TheSwitch = savedSwitch;
                Trace.Listeners.Remove(listener);
                try { rig?.Dispose(); } catch { }
            }

            List<string> lines;
            lock (captured) lines = captured.Where(l => l.Contains("VFOToSlice", StringComparison.Ordinal)
                                                     && l.Contains("vfo=" + vfo, StringComparison.Ordinal)).ToList();
            Assert.Equal(3, lines.Count);
            Assert.Contains("VFOToSlice:null for vfo=7 slices=1", lines[0], StringComparison.Ordinal);
            Assert.Contains("names a slice again", lines[1], StringComparison.Ordinal);
            Assert.Contains("after 5000 lookups", lines[1], StringComparison.Ordinal);
            Assert.Contains("VFOToSlice:null for vfo=7 slices=1", lines[2], StringComparison.Ordinal);
        }
    }
}
