using System;
using System.Linq;
using JJFlexWpf.Dialogs;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Repair round nine (#1444, Codex's twelfth recheck, blocking 1): while a
/// check holds the transmitter, no key but the check's own goes out. Codex's
/// probe: with RF power at 50, an ordinary key asked and still queued when a
/// 10 W Monitor check started went out at 50 W ahead of the check's own power.
/// </summary>
/// <remarks>
/// The same bench as the rest of this class: no window, every body on its own
/// MTA thread, speech recorded and never rendered, nothing reaches a radio.
/// </remarks>
public sealed partial class CheckPowerAcceptedBeforeKeyTests
{
    private const string TenWatts = "transmit set rfpower=10";

    /// <summary>Ask an ordinary key the <paramref name="way"/> way; the returned value undoes what it armed.</summary>
    private static IDisposable AskKey(Bench b, string way)
    {
        switch (way)
        {
            case "transmit":
                b.Rig.Transmit = true;
                return new Undo(() => { });
            case "kill switch":
            {
                var arm = TransmitKillSwitch.Arm(b.Rig, "a key hold test", escapeStops: false);
                TransmitKillSwitch.RaiseCarrier(b.Rig, TransmitKillSwitch.Carrier.Mox);
                return arm;
            }
            case "voice message":
                new FlexBaseVoiceMessageRig(b.Rig).Transmit = true;
                return new Undo(() => { });
            case "box send":
            {
                var owned = BoxSendOwnedRig.Own(b.Rig, new FlexBaseVoiceMessageRig(b.Rig), "a key hold test");
                owned.Transmit = true;
                return owned;
            }
        }
        throw new ArgumentException(way);
    }

    private sealed class Undo : IDisposable
    {
        private readonly Action _undo;
        public Undo(Action undo) => _undo = undo;
        public void Dispose() => _undo();
    }

    [Theory]
    [InlineData("transmit")]
    [InlineData("kill switch")]
    [InlineData("voice message")]
    [InlineData("box send")]
    public void Codexs_queued_key_asked_at_50_before_a_10_W_check_never_goes_out_ahead_of_the_checks_accepted_power(string way)
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            using var asked = AskKey(b, way);
            Assert.DoesNotContain("xmit 1", b.Commands);                // positive control: queued, not yet written
            var trace = new CapturingTrace();
            bool keyed;
            using (trace.Listening()) keyed = b.Start();

            var commands = b.Commands;
            int power = Array.IndexOf(commands, TenWatts);
            int firstKey = Array.IndexOf(commands, "xmit 1");
            Assert.True(power >= 0, "the check's 10 W was never written: " + string.Join(" / ", commands));
            Assert.False(firstKey >= 0 && firstKey < power, way + "'s key went out before the check's accepted power: " + string.Join(" / ", commands));
            Assert.True(commands.Count(c => c == "xmit 1") <= 1, "a second key went out: " + string.Join(" / ", commands));
            Assert.Contains(trace.Lines, l => l.Contains("check-holds-transmitter-key-at-run", StringComparison.Ordinal));
            Assert.True(keyed, "the check did not key: " + string.Join(" / ", commands));
        });
    }

    [Fact]
    public void Push_to_talk_pressed_while_the_check_waits_for_its_power_is_refused_said_and_the_check_keys_alone()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            b.Answers[TenWatts] = Answer.Hold;
            var said = Listen();
            bool transmittingAfterPress = true;

            Assert.True(b.Start(whileWaiting: () =>
            {
                Assert.True(b.RunUntil(() => b.Held.Any(h => h.Command == TenWatts)), "the check's power write never went out");
                Assert.True(b.Rig.CheckHoldsTransmitter);              // positive control: the claim is open
                b.Ptt.PttDown();
                transmittingAfterPress = b.Ptt.IsTransmitting;
                b.R.RunQueued();
                Assert.DoesNotContain("xmit 1", b.Commands);
                b.Ptt.PttUp();
                b.Reply(TenWatts, accept: true);
            }), "the check did not key: " + string.Join(" / ", b.Commands));

            Assert.False(transmittingAfterPress, "push to talk keyed under the check's hold");
            Assert.Contains(NotDuringCheck, said());
            Assert.Equal(1, b.Count("xmit 1"));
        });
    }

    [Fact]
    public void A_second_key_asked_during_a_confirmed_check_is_refused_and_the_hold_still_refuses_Homes_50()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            Assert.True(b.Start(), "the check did not key: " + string.Join(" / ", b.Commands));
            Assert.True(b.Rig.CheckHoldsTransmitter);                   // positive control: a confirmed check
            var checksKey = b.Rig.LatestOwnKey;
            int from = b.Commands.Length;
            var said = Listen();

            b.Rig.Transmit = true;                                       // Codex's replaced record
            b.R.RunQueued();

            Assert.Same(checksKey, b.Rig.LatestOwnKey);
            Assert.True(b.Rig.CheckHoldsTransmitter, "a second key ended the check's hold");
            Assert.True(b.Rig.OperatorWriteRefusedByCheck(() => b.Rig.XmitPower = 50), "Home's 50 was not refused");
            b.R.RunQueued();
            Assert.DoesNotContain(Raised, b.Commands.Skip(from));
            Assert.DoesNotContain("xmit 1", b.Commands.Skip(from));
            Assert.Contains(NotDuringCheck, said());
            Assert.True(b.Ptt.IsTransmitting, "the check's own key was disturbed");
        });
    }

    [Fact]
    public void An_ordinary_key_whose_bytes_meet_a_claim_opened_at_the_gate_is_not_written_and_leaves_FlexLibs_Mox_off()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            object? claim = null;
            b.R.Transport.AtTheGate = msg =>
            {
                // The check's claim opens while the key waits at the transport's
                // write gate, after its run asked and found no hold.
                if (claim == null && msg.Contains("|xmit 1", StringComparison.Ordinal))
                    claim = Activator.CreateInstance(typeof(CheckPowerClaim),
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null,
                        new object?[] { b.Rig, b.R.Radio, b.R.Radio.CurrentCommandConnection, "a claim at the gate" }, null);
            };
            b.Rig.Transmit = true;
            b.R.RunQueued();

            Assert.NotNull(claim);                                        // positive control: the key reached the gate
            Assert.DoesNotContain("xmit 1", b.Commands);
            Assert.Contains("xmit 1", b.R.Transport.Refused.Select(w => w.Substring(w.IndexOf('|') + 1).TrimEnd('\n', '\r')));
            Assert.False(b.R.Radio.Mox, "FlexLib's Mox cache was left on for a key never written");
            Assert.True(b.Rig.LatestOwnKey!.NeverWent);
            typeof(CheckPowerClaim).GetMethod("Close", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(claim, new object[] { false });
        });
    }

    /// <summary>
    /// Repair round ten (Codex's thirteenth recheck, blocking 4b): while the key
    /// waits at the gate, a check's claim opens AND the radio reports a hardware
    /// line transmitting. The key is refused at its bytes; the put-back respects
    /// that newer report, so FlexLib's Mox still reads on, and no xmit 0 is sent.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_refused_keys_Mox_put_back_respects_a_newer_radio_report_and_sends_nothing(bool hardwareKeyedMeanwhile)
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            object? claim = null;
            b.R.Transport.AtTheGate = msg =>
            {
                if (claim == null && msg.Contains("|xmit 1", StringComparison.Ordinal))
                {
                    claim = Activator.CreateInstance(typeof(CheckPowerClaim),
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null,
                        new object?[] { b.Rig, b.R.Radio, b.R.Radio.CurrentCommandConnection, "a claim at the gate" }, null);
                    if (hardwareKeyedMeanwhile)
                        b.R.Interlock(Flex.Smoothlake.FlexLib.InterlockState.Transmitting, "source=RCA");
                }
            };
            b.Rig.Transmit = true;
            b.R.RunQueued();

            Assert.NotNull(claim);                                        // positive control: the key reached the gate
            Assert.DoesNotContain("xmit 1", b.Commands);
            Assert.Equal(hardwareKeyedMeanwhile, b.R.Radio.Mox);           // the newer report stands
            if (hardwareKeyedMeanwhile)
                Assert.Equal(Flex.Smoothlake.FlexLib.InterlockState.Transmitting, b.R.Radio.InterlockState);
            Assert.DoesNotContain("xmit 0", b.Commands);                    // and no second command, written or tried
            Assert.DoesNotContain("xmit 0", b.R.Transport.Refused.Select(w => w.Substring(w.IndexOf('|') + 1).TrimEnd('\n', '\r')));
            typeof(CheckPowerClaim).GetMethod("Close", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(claim, new object[] { false });
        });
    }

    /// <summary>
    /// Repair round eleven (#1444, Codex's fourteenth recheck, blocking 3): the
    /// radio reports a software key TRANSMITTING and then READY while the
    /// check's own xmit 1 waits at the transport's write gate. Round ten marked
    /// the key before that wait, so those two reports read as the check's
    /// carrier risen and ended: the hold was over with the check's own carrier
    /// not yet begun, and Home's 100 went out under it. Marked at the bytes,
    /// they are before the mark: the hold stands, and only the radio's report
    /// after the bytes confirms the key.
    /// </summary>
    [Fact]
    public void Codexs_transmitting_and_ready_reported_while_the_checks_key_waits_at_the_gate_never_end_its_hold()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            b.RadioKeys = null;                                           // the radio's report of this key comes later, below
            bool reportedAtTheGate = false;
            b.R.Transport.AtTheGate = msg =>
            {
                if (reportedAtTheGate || !msg.Contains("|xmit 1", StringComparison.Ordinal)) return;
                reportedAtTheGate = true;
                b.R.Interlock(Flex.Smoothlake.FlexLib.InterlockState.Transmitting, b.OurSoftwareKey);
                b.R.Interlock(Flex.Smoothlake.FlexLib.InterlockState.Ready);
            };
            bool heldAfterTheBytes = false, raisedAfterTheBytes = true;
            bool keyed = b.Start(afterKey: () =>
            {
                heldAfterTheBytes = b.Rig.CheckHoldsTransmitter;
                // Codex's probe: Home's 100, with the radio's own report of the key still to come.
                b.Rig.OperatorWriteRefusedByCheck(() => b.Rig.XmitPower = 100);
                b.R.RunQueued();
                raisedAfterTheBytes = b.Commands.Contains("transmit set rfpower=100");
                // The radio's own report of the check's key, after its bytes.
                b.R.Interlock(Flex.Smoothlake.FlexLib.InterlockState.Transmitting, b.OurSoftwareKey);
            });

            Assert.True(reportedAtTheGate);                                // positive control: the reports came at the gate
            Assert.Equal(1, b.Count("xmit 1"));
            Assert.True(heldAfterTheBytes, "the reports sent while the key waited at the gate ended the check's hold");
            Assert.False(raisedAfterTheBytes, "Home's 100 went out under the check's hold");
            Assert.True(keyed, "the check did not key on the radio's report after its bytes: " + string.Join(" / ", b.Commands));
            Assert.True(b.Rig.CheckHoldsTransmitter);
            Assert.True(b.Rig.OperatorWriteRefusedByCheck(() => b.Rig.XmitPower = 100), "Home's 100 was not refused");
            b.R.RunQueued();
            Assert.DoesNotContain("transmit set rfpower=100", b.Commands);
            // Control: the radio's own report of the carrier ending, after the bytes, does end it.
            b.R.Interlock(Flex.Smoothlake.FlexLib.InterlockState.Ready);
            Assert.False(b.Rig.CheckHoldsTransmitter, "the carrier's own end after its bytes did not end the hold");
        });
    }

    [Fact]
    public void Control_with_no_check_push_to_talk_keys_and_releases()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            Assert.False(b.Rig.CheckHoldsTransmitter);
            b.Ptt.PttDown();
            b.R.RunQueued();
            Assert.True(b.Ptt.IsTransmitting);
            Assert.Contains("xmit 1", b.Commands);
            b.Ptt.PttUp();
            b.R.RunQueued();
            Assert.Contains("xmit 0", b.Commands);
        });
    }
}
