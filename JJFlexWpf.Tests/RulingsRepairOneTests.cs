using System;
using System.IO;
using System.Text.RegularExpressions;
using JJFlexWpf.Tests.Infrastructure;
using Radios.Tests;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Sprint 49 Track H2, rulings repair 1: #1177, the doors that release the
/// slice you are on, and #1149, no allocation a buffer on the transmit callback
/// path. A source check and an allocation count; no window, no radio.
/// </summary>
public sealed class RulingsRepairOneTests
{
    /// <summary>
    /// #1149: the transmit callback path allocates nothing a buffer. One frame
    /// through the pipeline every producer uses (injection, the conditioner with
    /// the noise chain as its reducer, the meter's slot, encode, send), unkeyed
    /// and keyed, chain off. Measured on this thread with the runtime's own
    /// count of bytes allocated. (The h2-join record also drove a held unkey's
    /// drain through it; the hold is not on this branch.)
    /// </summary>
    [Fact]
    public void The_transmit_callback_path_allocates_nothing_a_buffer()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var chain = new TxNoiseChain(TxNoiseChainTests.Catalog());
        bool keyed = false;
        var c = new JJPortaudio.TxAudioConditioner();
        Func<bool> key = () => keyed;
        c.KeySource = key;
        chain.KeySource = key;
        c.NoiseReducer = (b, n, r) => chain.Process(b, n, r, c.Keyed);
        c.NoiseReducerAppliedLatencySamples = () => chain.AppliedLatencySamples;
        var encoded = new byte[40];
        var pipeline = new JJPortaudio.TxFramePipeline
        {
            Conditioner = c.Process,
            KeySource = key,
            Encode = _ => encoded,
            Handler = _ => { },
        };
        var buffer = new float[960];
        void Run(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                for (int s = 0; s < buffer.Length; s++) buffer[s] = 0.25f;
                pipeline.Emit(buffer, buffer.Length, 48000);
            }
        }
        long Measure(int frames)
        {
            // The first frames size the scratch buffers. Run past 400 ms too
            // (40 frames of 10 ms): the room floor's first block ends there with
            // an in-place Array.Sort of doubles, and the FIRST such sort in a
            // process makes the runtime's sort helper once, 24 bytes. With 5
            // frames this test passed only when an earlier test in the same
            // process had sorted doubles, and failed alone (tuning merge, repair
            // 1, 2026-12-20). Once per process is not per buffer, which is what
            // #1149 forbids, and every later block sorts without allocating.
            Run(45);
            return AllocationCount.CountedWithoutCollections(() => Run(frames));
        }

        Assert.Equal(0, Measure(101));     // unkeyed (receiving), the case #1149 measured
        keyed = true;
        Assert.Equal(0, Measure(101));     // keyed
        keyed = false;
        Assert.Equal(0, Measure(101));     // and back to receive
    }

    [Fact]
    public void Every_door_that_releases_the_slice_you_are_on_asks_the_rig_for_all_of_it()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // The Slice menu's own "Release Slice" row is gone (#1431): it let go the last slice, not yours.
        foreach (var (file, door) in new[]
        {
            ("NativeMenuBar.cs", "AddWired(selSub, \"Release Active Slice\""),
            (Path.Combine("Controls", "ScreenFieldsPanel.xaml.cs"), "_releaseSliceButton.Click +="),
            ("FreqOutHandlers.cs", "private void ReleaseActiveSliceAndAnnounce()"),
        })
        {
            string src = File.ReadAllText(Path.Combine(RepoPaths.RequireRoot(), "JJFlexWpf", file));
            int at = src.IndexOf(door, System.StringComparison.Ordinal);
            Assert.True(at > 0, door + " not found");
            string body = src.Substring(at, 2200);
            Assert.Matches(@"ig\.ReleaseActiveSlice\(out string \w+\)", body);
            // What moves where, and what is put back, is the rig's (SliceReleaseDoorsTests).
            Assert.DoesNotMatch(new Regex(@"ig\.(RXVFO|TXVFO)\s*="), body);
        }
        // And nobody releases a slice by its position.
        foreach (string file in Directory.GetFiles(Path.Combine(RepoPaths.RequireRoot(), "JJFlexWpf"), "*.cs", SearchOption.AllDirectories))
            if (!file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
                Assert.DoesNotMatch(@"\.RemoveSlice\(", File.ReadAllText(file));
    }
}
