using System;
using System.Linq;
using JJFlexWpf.Dialogs;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Repair round eight (#1444): the check holds its promise for the key's whole
/// life. From its power claim opening until its key's off is written, nothing
/// this app sends raises the power past the promise or moves the route, and a
/// report from the radio that breaks the promise brings the check's key down.
/// Codex's eleventh recheck: Home's power raised to 50 under a confirmed 10 W
/// Monitor check, and under Test your microphone in Dummy Load, went out.
/// </summary>
/// <remarks>
/// The same bench as the rest of this class: no window, every body on its own
/// MTA thread, speech recorded and never rendered, nothing reaches a radio.
/// </remarks>
public sealed partial class CheckPowerAcceptedBeforeKeyTests
{
    private const string Raised = "transmit set rfpower=50";

    [Theory]
    [InlineData(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, 10)]
    [InlineData(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad, 0)]
    public void Codexs_probe_Homes_power_raised_to_50_under_a_confirmed_check_is_refused_said_and_never_written(
        AudioCheckListenMethods method, AudioCheckPowerModes mode, int held)
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(method, mode, lowPowerWatts: 10);
            Assert.True(b.Start(), "the check did not key: " + string.Join(" / ", b.Commands));
            Assert.True(b.Ptt.IsTransmitting);                       // positive control: a confirmed check
            Assert.True(b.Rig.CheckHoldsTransmitter);
            Assert.Equal(held, b.R.Radio.RFPower);
            int from = b.Commands.Length;
            var said = Listen();

            // Home's transmit power field, as it writes: the operator's write,
            // asked through the one public question its control re-shows on.
            bool refused = b.Rig.OperatorWriteRefusedByCheck(() => b.Rig.XmitPower = 50);
            b.R.RunQueued();

            Assert.True(refused, "Home's raise was not refused");
            Assert.DoesNotContain(Raised, b.Commands.Skip(from));
            Assert.Equal(held, b.R.Radio.RFPower);                   // what the control shows again
            Assert.Contains(NotDuringCheck, said());
            Assert.True(b.Ptt.IsTransmitting, "the check's own key was disturbed");
        });
    }

    [Fact]
    public void During_a_confirmed_check_a_release_a_profile_a_drive_a_route_and_a_designation_write_nothing()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            Assert.True(b.Start(), "the check did not key: " + string.Join(" / ", b.Commands));
            Assert.True(b.Ptt.IsTransmitting);
            Assert.True(b.Rig.DummyLoadMode);                        // the check's own Dummy Load
            int from = b.Commands.Length;

            using (b.Rig.OperatorChoseThisChange())
                Assert.True(b.Rig.OperatorWriteRefusedByCheck(() => b.Rig.DummyLoadMode = false), "the release was not refused");
            Assert.Equal(GuardedOutcome.Refused, b.Rig.SelectProfileGuarded(new Profile_t("Contest", ProfileTypes.global, false)));
            Assert.True(b.Rig.OperatorWriteRefusedByCheck(() => b.Rig.TunePower = 30), "a tune power the check did not write was not refused");
            NoticedRawSend(b, "slice set 0 txant=ANT2");
            NoticedRawSend(b, "slice set 1 tx=1");
            NoticedRawSend(b, "xvtr set 0 max_power=5.00");
            NoticedRawSend(b, "transmit set max_power_level=100");
            NoticedRawSend(b, "transmit bandset 3 rfpower=100");
            b.R.RunQueued();

            var after = b.Commands.Skip(from).ToArray();
            Assert.Empty(after.Where(c => !c.StartsWith("sub ", StringComparison.Ordinal)));
            Assert.True(b.Rig.DummyLoadMode);
            Assert.True(b.Ptt.IsTransmitting, "the check's own key was disturbed");
        });
    }

    [Fact]
    public void Control_during_a_confirmed_check_a_lower_power_every_stop_and_writes_after_the_key_is_released_go_out()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            Assert.True(b.Start(), "the check did not key: " + string.Join(" / ", b.Commands));
            Assert.True(b.Rig.CheckHoldsTransmitter);

            // A lower power keeps the promise and goes.
            Assert.False(b.Rig.OperatorWriteRefusedByCheck(() => b.Rig.XmitPower = 5));
            b.R.RunQueued();
            Assert.Contains("transmit set rfpower=5", b.Commands);

            // A stop of a tune carrier is never refused.
            NoticedRawSend(b, "transmit tune 0");
            Assert.Contains("transmit tune 0", b.Commands);

            // The emergency kill's unkey: the same forced OFF as every unkey.
            TransmitKillSwitch.DropCarrier(b.Rig, TransmitKillSwitch.Carrier.Mox);
            b.R.RunQueued();
            Assert.Contains("xmit 0", b.Commands);
            b.R.Interlock(Flex.Smoothlake.FlexLib.InterlockState.Ready);
            b.R.RunQueued();

            // Once the check's key is released the hold is over: the check's own
            // put-back of the power (an app write, as a restore makes) goes out.
            Assert.True(b.RunUntil(() => !b.Rig.CheckHoldsTransmitter), "the hold outlived the check's key");
            int from = b.Commands.Length;
            using (b.Rig.AppInitiatedSettingChanges()) b.Rig.XmitPower = 50;
            b.R.RunQueued();
            Assert.Contains(Raised, b.Commands.Skip(from));
        });
    }

    [Fact]
    public void Control_with_no_check_Homes_power_goes_out_as_it_always_has()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            Assert.False(b.Rig.CheckHoldsTransmitter);
            var said = Listen();

            Assert.False(b.Rig.OperatorWriteRefusedByCheck(() => b.Rig.XmitPower = 30));
            b.R.RunQueued();

            Assert.Contains("transmit set rfpower=30", b.Commands);
            Assert.DoesNotContain(NotDuringCheck, said());
        });
    }

    [Theory]
    [InlineData(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower)]
    [InlineData(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad)]
    public void The_backstop_a_power_above_the_promise_the_radio_reports_with_no_write_of_ours_brings_the_checks_key_down(
        AudioCheckListenMethods method, AudioCheckPowerModes mode)
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(method, mode, lowPowerWatts: 10);
            Assert.True(b.Start(), "the check did not key: " + string.Join(" / ", b.Commands));
            Assert.True(b.Ptt.IsTransmitting);
            int from = b.Commands.Length;
            var trace = new CapturingTrace();

            using (trace.Listening())
            {
                // Another client, or the front panel, puts the power at 50.
                b.RadioReports("rfpower=50");
                b.R.RunQueued();
            }

            Assert.DoesNotContain(Raised, b.Commands.Skip(from));    // nothing of ours raised it
            Assert.Contains("xmit 0", b.Commands.Skip(from));
            Assert.Contains(trace.Lines, l => l.Contains("check-key-forced-off-promise-broken", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void Control_the_backstop_a_report_at_or_under_the_promise_does_nothing()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            Assert.True(b.Start(), "the check did not key: " + string.Join(" / ", b.Commands));
            int from = b.Commands.Length;

            b.RadioReports("rfpower=10");
            b.RadioReports("rfpower=5");
            b.R.RunQueued();

            Assert.DoesNotContain("xmit 0", b.Commands.Skip(from));
            Assert.True(b.Ptt.IsTransmitting);
        });
    }

    [Fact]
    public void A_power_write_asked_before_the_check_and_still_queued_when_its_claim_opens_is_held_at_its_run()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.Monitor, AudioCheckPowerModes.LowPower, lowPowerWatts: 10);
            // Asked with no check holding anything, so nothing refuses it at the
            // ask; the queue is run by hand, so it is still waiting when the
            // check's claim opens and runs ahead of the check's own writes.
            b.Rig.XmitPower = 60;
            Assert.DoesNotContain("transmit set rfpower=60", b.Commands);  // positive control: not yet run

            Assert.True(b.Start(), "the check did not key: " + string.Join(" / ", b.Commands));

            Assert.DoesNotContain("transmit set rfpower=60", b.Commands);
            Assert.True(b.KeyWritten);
        });
    }
    // ── Step 3: S4's excuse is bound to the zero's own write ──────────────

    /// <summary>A raw command through the noticed raw helper with "whatever it writes" off, as a station step sends one.</summary>
    private static void NoticedStationSend(Bench b, string command)
    {
        var send = typeof(FlexBase).GetMethod("SendReplyCommandNoticed", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Assert.True(send != null, "production member FlexBase.SendReplyCommandNoticed is missing");
        send!.Invoke(null, new object?[] { b.R.Radio, (Flex.Smoothlake.FlexLib.ReplyHandler)((_, _, _) => { }), command, "a station step", false });
    }

    [Fact]
    public void A_transmit_power_0_noticed_from_anything_but_the_zeros_own_write_between_the_tries_stops_the_second_zero()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            OperatorDummyLoadWhoseZeroWasRefused(b);
            // A second zero of the check's, if one were asked, would be accepted
            // and key. The station step's zero is written first, at the gate of
            // the check's first, so the refusal stands for both of those.
            int before = b.Count(ZeroRf);
            var prior = b.R.Transport.AfterWrite;
            b.R.Transport.AfterWrite = written =>
            {
                prior?.Invoke(written);
                if (written.Contains("|" + ZeroRf, StringComparison.Ordinal) && b.Count(ZeroRf) == before + 2)
                    b.Answers.Remove(ZeroRf);
            };
            bool made = false;
            var trace = new CapturingTrace();

            bool started;
            using (trace.Listening())
                started = b.Start(atFirstPowerWrite: () => { if (made) return; made = true; NoticedStationSend(b, ZeroRf); });

            Assert.True(made);
            Assert.False(started, "the second zero was asked after a zero that was not the check's own: "
                + string.Join(" / ", trace.Lines.Where(l => l.Contains("Check power", StringComparison.Ordinal))));
            NeverKeyed(b);
            // The operator's zero, the station step's and the check's first; no second asking of the check's.
            Assert.Equal(before + 2, b.Count(ZeroRf));
            Assert.Contains(trace.Lines, l => l.Contains("not asked again: a power write was sent: " + ZeroRf, StringComparison.Ordinal));
        });
    }

    [Fact]
    public void Control_with_only_the_zeros_own_writes_the_second_zero_is_asked_and_keys()
    {
        OnItsOwnThread(() =>
        {
            using var b = new Bench(AudioCheckListenMethods.MicTest, AudioCheckPowerModes.DummyLoad);
            OperatorDummyLoadWhoseZeroWasRefused(b);
            AcceptFromTheChecksSecondZero(b);

            bool started = b.Start();

            Assert.True(started, "the second zero was not asked: " + string.Join(" / ", b.Commands));
            Assert.Equal(3, b.Count(ZeroRf));   // the operator's, the check's first and its second
            Assert.True(b.KeyWritten);
        });
    }
}
