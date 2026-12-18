using System;
using System.Linq;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Dialogs;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Repair round nine (#1444, Codex's twelfth recheck, blocking 4): while a check
/// holds the transmitter, a memory recall is refused, because the radio applies
/// it to its active slice and a band change recalls that band's power. Codex's
/// probe: on the off-air arrangement, with the key written, a recall delivered
/// "memory apply 3" while the check held the transmitter.
/// </summary>
/// <remarks>
/// The same bench as the rest of this class: no window, every body on its own
/// MTA thread, speech recorded and never rendered, nothing reaches a radio.
/// </remarks>
public sealed partial class CheckPowerAcceptedBeforeKeyTests
{
    [Fact]
    public void Codexs_memory_recall_on_the_off_air_arrangement_with_the_key_written_is_not_sent()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.OffAir, AudioCheckPowerModes.LowPower, lowPowerWatts: 1, loopback: true);
            Assert.True(RunArrangement(b, "ArrangeLoopbackPowerAsync", "loopback arrangement: 1 W"));
            Assert.NotNull(LoopbackClaim(b));
            Assert.True(b.Rig.CheckHoldsTransmitter);                       // positive control: the arrangement holds it

            b.Rig.RecallMemory(new Memory(b.R.Radio, 3));                   // with the claim open
            b.R.RunQueued();
            Assert.False(b.Wrote("memory apply 3"));

            Assert.True(b.Start());
            b.R.RunQueued();
            Assert.True(b.KeyWritten, "the check must key: " + string.Join(" / ", b.Commands));
            Assert.True(b.Rig.CheckHoldsTransmitter);

            b.Rig.RecallMemory(new Memory(b.R.Radio, 3));                   // Codex's probe: the key written
            b.R.RunQueued();
            Assert.False(b.Wrote("memory apply 3"), string.Join(" / ", b.Commands));
        });
    }

    [Fact]
    public void Control_with_no_check_a_memory_recall_is_sent()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.OffAir, AudioCheckPowerModes.LowPower, lowPowerWatts: 1, loopback: true);
            Assert.False(b.Rig.CheckHoldsTransmitter);
            b.Rig.RecallMemory(new Memory(b.R.Radio, 3));
            b.R.RunQueued();
            Assert.True(b.Wrote("memory apply 3"), string.Join(" / ", b.Commands));
        });
    }
}
