using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Flex.Smoothlake.FlexLib;
using Radios;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// Split never leaves the transmit VFO at a position that names no slice.
    /// Measured on an 8600 on 2026-12-18: with slice A the only slice, the
    /// Split field's S key set transmit to position 1, which did not exist, so
    /// no slice transmitted and the remote audio loop looked for that slice on
    /// every pass; split off then saw "not split" and did nothing, so only
    /// closing the app ended it. <see cref="FlexBase.SplitTransmitVFO(bool)"/>
    /// decides where transmit goes, and the app's split setting writes only
    /// what it says.
    /// </summary>
    public sealed class SplitWithOneSliceTests
    {
        private const int None = -1;   // FlexBase's noVFO

        // ── On ───────────────────────────────────────────────────────────────

        [Fact]
        public void With_one_slice_split_on_is_refused()
        {
            Assert.Null(FlexBase.SplitTransmitVFO(on: true, rx: 0, tx: 0, slices: 1));
        }

        [Fact]
        public void With_two_slices_split_on_moves_transmit_to_the_other_one()
        {
            Assert.Equal(1, FlexBase.SplitTransmitVFO(true, rx: 0, tx: 0, slices: 2));
            Assert.Equal(0, FlexBase.SplitTransmitVFO(true, rx: 1, tx: 1, slices: 2));
        }

        [Fact]
        public void Receive_on_a_third_slice_still_splits_onto_position_one()
        {
            Assert.Equal(1, FlexBase.SplitTransmitVFO(true, rx: 2, tx: 2, slices: 3));
        }

        [Fact]
        public void Split_on_when_already_split_changes_nothing()
        {
            Assert.Null(FlexBase.SplitTransmitVFO(true, rx: 0, tx: 1, slices: 2));
        }

        // ── Off ──────────────────────────────────────────────────────────────

        [Fact]
        public void Split_off_brings_transmit_back_to_the_receive_slice()
        {
            Assert.Equal(0, FlexBase.SplitTransmitVFO(false, rx: 0, tx: 1, slices: 2));
        }

        /// <summary>The bench's stuck state: transmit at 1 with one slice. Split off repairs it.</summary>
        [Fact]
        public void Split_off_brings_transmit_back_from_a_position_that_names_no_slice()
        {
            Assert.Equal(0, FlexBase.SplitTransmitVFO(false, rx: 0, tx: 1, slices: 1));
        }

        [Fact]
        public void Split_off_when_not_split_changes_nothing()
        {
            Assert.Null(FlexBase.SplitTransmitVFO(false, rx: 0, tx: 0, slices: 2));
            Assert.Null(FlexBase.SplitTransmitVFO(false, rx: None, tx: None, slices: 0));
        }

        // ── On a radio object ────────────────────────────────────────────────

        [Fact]
        public void A_radio_object_with_one_slice_refuses_and_with_two_splits()
        {
            var rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
            try
            {
                var roster = (List<Slice>)typeof(FlexBase).GetField("mySlices", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(rig)!;
                lock (roster) roster.Add((Slice)RuntimeHelpers.GetUninitializedObject(typeof(Slice)));
                typeof(FlexBase).GetField("_RXVFO", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rig, 0);
                typeof(FlexBase).GetField("_TXVFO", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rig, 0);
                Assert.Null(rig.SplitTransmitVFO(true));

                lock (roster) roster.Add((Slice)RuntimeHelpers.GetUninitializedObject(typeof(Slice)));
                Assert.Equal(1, rig.SplitTransmitVFO(true));
            }
            finally { try { rig.Dispose(); } catch { } }
        }

        // ── The app's split setting ──────────────────────────────────────────

        /// <summary>
        /// globals.vb's SplitVFOs is FlexBase's split and nothing else (#1468
        /// repair 1): the getter reads <see cref="FlexBase.IsSplit"/> and the
        /// setter calls <see cref="FlexBase.ApplySplit"/>, which writes only
        /// what SplitTransmitVFO answers and is driven to the fake command
        /// transport by JJFlexWpf.Tests' <c>SplitKeySentenceTests</c>
        /// (the held Check's refusal, then the designation once it ends).
        /// The app's VB module cannot be driven
        /// from here (it needs the running app's RigControl), so its text is
        /// pinned: the unconditional "TXVFO = 1" and the early return on "not
        /// split" are what made the state reachable and then unrepairable, and
        /// a second road beside ApplySplit would bring them back.
        /// </summary>
        [Fact]
        public void The_app_s_split_setting_writes_only_what_the_decision_answers()
        {
            string globals = File.ReadAllText(Path.Combine(CaptureMeterSetTests.RepoRoot(), "globals.vb"));
            int start = globals.IndexOf("Friend Property SplitVFOs As Boolean", StringComparison.Ordinal);
            Assert.True(start > 0, "globals.vb declares SplitVFOs");
            int end = globals.IndexOf("End Property", start, StringComparison.Ordinal);
            string property = globals.Substring(start, end - start);
            int set = property.IndexOf("Set(value As Boolean)", StringComparison.Ordinal);
            string getter = property.Substring(0, set), setter = property.Substring(set);

            Assert.Contains("RigControl.IsSplit", getter, StringComparison.Ordinal);
            Assert.Contains("RigControl.ApplySplit(value)", setter, StringComparison.Ordinal);
            Assert.Equal(0, Count(setter, "TXVFO"));
            Assert.DoesNotContain("value = SplitVFOs", setter, StringComparison.Ordinal);

            // ApplySplit itself writes TXVFO once, and only from the decision.
            string split = File.ReadAllText(Path.Combine(CaptureMeterSetTests.RepoRoot(), "Radios", "FlexBase.SplitTarget.cs"));
            int apply = split.IndexOf("public void ApplySplit(bool on)", StringComparison.Ordinal);
            Assert.True(apply > 0, "FlexBase.SplitTarget.cs declares ApplySplit");
            string body = split.Substring(apply, split.IndexOf("\n        }", apply, StringComparison.Ordinal) - apply);
            Assert.Contains("SplitTransmitVFO(on)", body, StringComparison.Ordinal);
            Assert.Equal(1, Count(body, "TXVFO ="));
        }

        // ── Never from or to nowhere (#1468 repair 1) ────────────────────────

        /// <summary>The deliberate No Transmit Slice is the operator's choice: split leaves it alone both ways.</summary>
        [Fact]
        public void No_transmit_slice_is_left_alone_both_ways()
        {
            Assert.Null(FlexBase.SplitTransmitVFO(true, rx: 0, tx: None, slices: 2));
            Assert.Null(FlexBase.SplitTransmitVFO(false, rx: 0, tx: None, slices: 2));
        }

        /// <summary>With no receive slice to split from or return to, nothing is chosen.</summary>
        [Fact]
        public void A_receive_position_that_names_no_slice_chooses_nothing()
        {
            Assert.Null(FlexBase.SplitTransmitVFO(true, rx: 3, tx: 0, slices: 2));
            Assert.Null(FlexBase.SplitTransmitVFO(false, rx: 3, tx: 0, slices: 2));
            Assert.Null(FlexBase.SplitTransmitVFO(false, rx: None, tx: 1, slices: 1));
        }

        private static int Count(string text, string what)
        {
            int n = 0;
            for (int i = text.IndexOf(what, StringComparison.Ordinal); i >= 0; i = text.IndexOf(what, i + what.Length, StringComparison.Ordinal)) n++;
            return n;
        }
    }
}
