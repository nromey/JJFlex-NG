using System;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Dialogs;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Repair round fourteen (#1444, S4 Route A, ruled by Noel 2026-12-18; Codex's
/// thirteenth recheck, blocking 1): a write already past every question of its
/// road, waiting at the transport's write gate while a check's claim opens, is
/// not written. Codex's three histories: Home's Tune ON, the automatic tuner's
/// "atu start", and a memory recall. Each was written at the bytes before this
/// round; now the one admission at the bytes (MIGRATION.md item 35) refuses it,
/// and the road settles its own bookkeeping for a command that never went.
/// </summary>
/// <remarks>
/// The same bench as the rest of this class: no window, every body on its own
/// MTA thread, speech recorded and never rendered, nothing reaches a radio. The
/// fake transport plays the moment at the gate (<c>AtTheGate</c>), between a
/// write's admission and its question at the bytes.
/// </remarks>
public sealed partial class CheckPowerAcceptedBeforeKeyTests
{
    private static object OpenClaimAtTheGate(Bench b, string name) =>
        Activator.CreateInstance(typeof(CheckPowerClaim), BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object?[] { b.Rig, b.R.Radio, b.R.Radio.CurrentCommandConnection, name }, null)!;

    private static void CloseClaim(object? claim) =>
        typeof(CheckPowerClaim).GetMethod("Close", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(claim, new object[] { false });

    private static string[] RefusedCommands(Bench b)
    {
        lock (b.R.Transport.Refused)
            return b.R.Transport.Refused.Select(w => w.Substring(w.IndexOf('|') + 1).TrimEnd('\n', '\r')).ToArray();
    }

    [Fact]
    public void Codexs_tune_on_waiting_at_the_gate_while_a_claim_opens_is_not_written_and_nothing_of_ours_is_left_requested()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            object? claim = null;
            b.R.Transport.AtTheGate = msg =>
            {
                if (claim == null && msg.Contains("|transmit tune 1", StringComparison.Ordinal))
                    claim = OpenClaimAtTheGate(b, "a claim at the tune's gate");
            };
            Assert.False(b.Rig.CheckHoldsTransmitter);                     // positive control: no hold at the ask or the run
            b.Rig.TxTune = true;
            b.R.RunQueued();
            try
            {
                Assert.NotNull(claim);                                    // positive control: the ON reached the gate
                Assert.DoesNotContain("transmit tune 1", b.Commands);
                Assert.Contains("transmit tune 1", RefusedCommands(b));
                Assert.False(b.R.Radio.TXTune, "FlexLib's tune cache was left on for an ON never written");
                Assert.False((bool)typeof(FlexBase).GetField("_ownTuneRequested", Any)!.GetValue(b.Rig)!,
                    "a tune of ours is recorded as requested though it never went");
                Assert.False(b.Rig.TuneAskedOrUp, "the tune still reads as asked or up");
            }
            finally { CloseClaim(claim); }
        });
    }

    [Fact]
    public void Codexs_automatic_tuner_start_waiting_at_the_gate_while_a_claim_opens_is_not_written_and_the_latch_falls()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            typeof(FlexBase).GetField("_FlexTunerType", Any)!.SetValue(b.Rig, FlexBase.FlexTunerTypes.auto);
            object? claim = null;
            b.R.Transport.AtTheGate = msg =>
            {
                if (claim == null && msg.Contains("|atu start", StringComparison.Ordinal))
                    claim = OpenClaimAtTheGate(b, "a claim at the tuner's gate");
            };
            Assert.False(b.Rig.CheckHoldsTransmitter);
            b.Rig.FlexTunerOn = true;
            b.R.RunQueued();
            try
            {
                Assert.NotNull(claim);                                    // positive control: the start reached the gate
                Assert.DoesNotContain("atu start", b.Commands);
                Assert.Contains("atu start", RefusedCommands(b));
                Assert.False(b.Rig.FlexTunerOn, "the tuner's latch still reads on for a start never written");
            }
            finally { CloseClaim(claim); }
        });
    }

    [Fact]
    public void Codexs_memory_recall_waiting_at_the_gate_while_a_claim_opens_is_not_written_and_reports_it_was_not_sent()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            object? claim = null;
            b.R.Transport.AtTheGate = msg =>
            {
                if (claim == null && msg.Contains("|memory apply 3", StringComparison.Ordinal))
                    claim = OpenClaimAtTheGate(b, "a claim at the recall's gate");
            };
            Assert.False(b.Rig.CheckHoldsTransmitter);
            bool sent = b.Rig.RecallMemory(new Memory(b.R.Radio, 3));
            b.R.RunQueued();
            try
            {
                Assert.NotNull(claim);                                    // positive control: the recall reached the gate
                Assert.False(b.Wrote("memory apply 3"), string.Join(" / ", b.Commands));
                Assert.Contains("memory apply 3", RefusedCommands(b));
                Assert.False(sent, "a recall never written was reported sent, so a landing would be promised");
            }
            finally { CloseClaim(claim); }
        });
    }

    [Fact]
    public void Control_with_no_claim_at_the_gate_the_tune_the_tuner_and_the_recall_are_all_written()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            b.Rig.TxTune = true;
            b.R.RunQueued();
            Assert.Contains("transmit tune 1", b.Commands);
            b.Rig.TxTune = false;
            b.R.RunQueued();
            Assert.True(b.Rig.RecallMemory(new Memory(b.R.Radio, 3)));
            b.R.RunQueued();
            Assert.True(b.Wrote("memory apply 3"));
            typeof(FlexBase).GetField("_FlexTunerType", Any)!.SetValue(b.Rig, FlexBase.FlexTunerTypes.auto);
            b.Rig.FlexTunerOn = true;
            b.R.RunQueued();
            Assert.Contains("atu start", b.Commands);
            Assert.Empty(RefusedCommands(b));
        });
    }
}
