#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using Flex.Smoothlake.Vita;
using Radios.Listenback;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// The power ceiling on the three raw power commands that never passed the
/// setters (#1161, repair round 1, item 1, found by both checkers): the check's
/// put-back at connect, the off-air take's restore, and the off-air take's
/// own 1 W setup. Each now passes the ceiling at the write's run, keeping its
/// reply and its recovery record.
/// </summary>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class PowerCeilingRawWritesTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(PowerCeilingRawWritesTests));
    private readonly LicenseConfig _license = new() { Country = "US", EnforceTxRules = true, TxLockout = false };
    public void Dispose() => _scope.Dispose();

    private static IEnumerable<string> PowerCommands(RadioCase c) => c.F.Vendor.Transport.Commands
        .Where(x => x.StartsWith("transmit set rfpower=", StringComparison.Ordinal)
                 || x.StartsWith("transmit set tunepower=", StringComparison.Ordinal));

    private static int Value(string command) => int.Parse(command[(command.IndexOf('=') + 1)..]);

    private static void TransmitSliceTo(Slice tx, double mhz)
    {
        VendorRadioFixture.SetFrequencyCache(tx, mhz);
        Field(tx, "_demodMode", "USB");
    }

    // ---- the check's put-back at connect ----

    private static void RunQueue(RadioCase c)
    {
        while (c.F.Rig.q.Count > 0) if (c.F.Rig.q.Dequeue().Item is FlexBase.FunctionDel a) a();
    }

    private async Task<RadioCase> PutBackAt(double mhz)
    {
        string serial = "raw-putback-" + Guid.NewGuid().ToString("N");
        var store = new CheckRestoreReminderStore(Path.Combine(RadioConfig.AppDataRoot, "raw-putback-" + Guid.NewGuid().ToString("N")));
        store.AddPutBacks(serial, new[] { CheckPutBack.Power(80, 1), CheckPutBack.Tune(80, 1) });
        store.Add(serial, FlexBase.CheckRestoreWithheld);
        var c = new RadioCase(serial);
        c.F.Rig.CheckRestoreRemindersOverride = store;
        c.F.Rig.CheckRestoreBriefingOverride = new ConnectBriefing(_ => { }, () => { });
        c.F.Rig.SuppressSpeech = true;
        c.F.Rig.RestoreWriteWait = TimeSpan.FromSeconds(2);
        c.F.Rig.Callouts.OperatorLicense = () => _license;
        // The radio still holds the check's values.
        Field(c.F.Vendor.Radio, "_rfPower", 1);
        Field(c.F.Vendor.Radio, "_tunePower", 1);
        TransmitSliceTo(c.Tx, mhz);
        c.F.Vendor.Transport.Written.Clear();
        typeof(FlexBase).GetMethod("AnnounceCheckRestoreReminder", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(c.F.Rig, null);
        Task task = c.F.Rig.CheckPutBackTask;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!task.IsCompleted && DateTime.UtcNow < deadline) { RunQueue(c); await Task.Delay(5); }
        await task.WaitAsync(TimeSpan.FromSeconds(1));
        RunQueue(c);
        return c;
    }

    [Fact]
    public async Task The_checks_put_back_inside_the_60_metre_segment_is_written_at_the_cap()
    {
        using var c = await PutBackAt(5.357);
        Assert.Contains("transmit set rfpower=9", PowerCommands(c));
        Assert.Contains("transmit set tunepower=9", PowerCommands(c));
        Assert.DoesNotContain(PowerCommands(c), x => Value(x) > 9);
        Assert.Equal(9, c.F.Vendor.Radio.RFPower);
    }

    [Fact]
    public async Task Control_the_checks_put_back_off_60_metres_writes_the_operators_power()
    {
        // The positive control: the same put-back is reached, and writes 80.
        using var c = await PutBackAt(14.2);
        Assert.Contains("transmit set rfpower=80", PowerCommands(c));
        Assert.Contains("transmit set tunepower=80", PowerCommands(c));
    }

    // ---- the off-air take's restore ----

    [Fact]
    public async Task The_off_air_takes_power_restore_inside_the_segment_is_written_at_the_cap()
    {
        using var c = new RadioCase();
        var s = c.Snapshot();   // its rf-power record restores 20
        c.F.Rig.Callouts.OperatorLicense = () => _license;
        TransmitSliceTo(c.Tx, 5.357);
        Assert.True(await c.Pump(c.F.Rig.RestoreListenbackSnapshotAsync(c.F.Rig.PendingListenbackRecovery, true)));
        Assert.Contains("transmit set rfpower=9", c.F.Vendor.Transport.Commands);
        Assert.DoesNotContain("transmit set rfpower=20", c.F.Vendor.Transport.Commands);
        Assert.Null(c.Store.Find(s.Serial));
    }

    [Fact]
    public async Task Control_the_off_air_takes_power_restore_off_60_metres_writes_the_prior_power()
    {
        using var c = new RadioCase();
        c.Snapshot();
        c.F.Rig.Callouts.OperatorLicense = () => _license;
        Assert.True(await c.Pump(c.F.Rig.RestoreListenbackSnapshotAsync(c.F.Rig.PendingListenbackRecovery, true)));
        Assert.Contains("transmit set rfpower=20", c.F.Vendor.Transport.Commands);
    }

    // ---- the off-air take's own setup ----

    private async Task<(RadioCase C, ListenbackRun Run)> OffAirTake(bool underOneUnit, bool capArrivesDuringSetup = false)
    {
        var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        Field(c.Tx.Panadapter, "_rx_antenna_list", new[] { "ANT1", "XVT-A", "XVT-B" });
        // An off-air take is refused under Dummy Load mode, so the only ceiling
        // below its 1 unit is a 60 m figure under one unit of the scale: on an
        // Aurora, a segment figure under 5 W is 0 units.
        Property(radio, "Model", "AU-520");
        c.F.Rig.Callouts.OperatorLicense = () => _license;
        if (underOneUnit)
        {
            Field(c.F.Rig, "_ceilingFigures", (PowerCeilingFigures?)new PowerCeilingFigures(100, 4));
            TransmitSliceTo(c.Tx, 5.357);
        }
        else if (capArrivesDuringSetup)
        {
            // In the segment with a figure of 100 W, 20 units on an Aurora: no cap under 1.
            Field(c.F.Rig, "_ceilingFigures", (PowerCeilingFigures?)new PowerCeilingFigures(100, 100));
            TransmitSliceTo(c.Tx, 5.357);
        }
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith("display panafall create", StringComparison.Ordinal))
            {
                c.Ears = c.Add(0, 1.8);
                Field(c.Ears.Panadapter, "_rx_antenna_list", new[] { "ANT1", "XVT-A", "XVT-B" });
                c.F.Vendor.Status($"slice 0 in_use=1 client_handle=0x{radio.ClientHandle:X} pan=0x40000000 RF_frequency=1.8 mode=USB rxant=ANT1");
                c.F.Vendor.Status($"display pan 0x40000000 client_handle=0x{radio.ClientHandle:X} center=1.8 rxant=ANT1");
                Field(c.F.Rig, "_RXVFO", 1); Field(c.F.Rig, "_TXVFO", 1);
                c.F.Vendor.Reply(c.F.Vendor.LastSequence, 0, "0x40000000,0x42000000");
            }
            else if (command.StartsWith("stream create type=dax_iq", StringComparison.Ordinal))
            {
                c.F.Vendor.ReplyOk(c.F.Vendor.LastSequence);
                c.F.Vendor.Status($"slice 0 RF_frequency={c.Tx.Freq.ToString("F6", System.Globalization.CultureInfo.InvariantCulture)} mode={c.Tx.DemodMode} rxant=XVT-B");
                c.F.Vendor.Status($"stream 0x20000000 type=dax_iq client_handle=0x{radio.ClientHandle:X} daxiq_channel=1 daxiq_rate=24000 active=1 pan=0x{c.Ears!.Panadapter.StreamID:X} payload_endian=little");
            }
            else if (command.StartsWith("display pan rfgain_info 0x", StringComparison.Ordinal))
                c.F.Vendor.Reply(c.F.Vendor.LastSequence, 0, "0,32,8");
            else
            {
                // The cap starts to apply after the take's record was made and before
                // its power setup is sent (repair round 2, item 1).
                // (The segment figure is lowered under the take: a figure saved in Settings.)
                if (capArrivesDuringSetup && command.Contains(" txant=", StringComparison.Ordinal))
                    Field(c.F.Rig, "_ceilingFigures", (PowerCeilingFigures?)new PowerCeilingFigures(100, 4));
                c.Respond(command);
                if (command == "slice tune 0 1.800000") c.F.Vendor.Status("slice 0 RF_frequency=1.800000");
                if (c.Ears != null && command == $"display pan set 0x{c.Ears.Panadapter.StreamID:X} daxiq_channel=1")
                {
                    // As ListenbackRoundThreeTests feeds it: two packets of noise.
                    var stream = radio.DAXIQStreamList.Single();
                    var random = new Random(81);
                    var packet = new VitaIFDataPacket { StreamId = stream.StreamID, TimestampInt = 100,
                        payload = Enumerable.Range(0, 16384).Select(_ => random.Next(-30, 31) * 16f / 32768).ToArray() };
                    packet.ClassId.PacketClassCode = 0x02e3;
                    var add = typeof(RXAudioStream).GetMethod("AddRXData", BindingFlags.Instance | BindingFlags.NonPublic, null,
                        new[] { typeof(VitaIFDataPacket) }, null)!;
                    add.Invoke(stream, new object[] { packet });
                    packet.Header.packet_count = 1;
                    packet.TimestampFrac += (ulong)Math.Round(8192 * 1e12 / 24000);
                    add.Invoke(stream, new object[] { packet });
                }
            }
        };
        c.F.Vendor.Transport.Written.Clear();
        var run = await c.Pump(c.F.Rig.StartListenbackAsync(new ListenbackOptions(SeparatePan: true,
            ReceiveAntenna: "XVT-B", OffAir: true, HearSelfDuringOffAir: false), CancellationToken.None));
        return (c, run);
    }

    private static async Task Stop(RadioCase c, ListenbackRun run)
    {
        Field(c.F.Rig, "_Transmit", false);
        await c.Pump(StopRun(run));
        static async Task<bool> StopRun(ListenbackRun r) { await r.StopAsync("dialog-closed"); return r.Restored; }
    }

    [Fact]
    public async Task Under_a_60_metre_cap_of_0_units_the_off_air_take_is_set_up_at_the_cap_not_at_1()
    {
        var (c, run) = await OffAirTake(underOneUnit: true);
        using (c)
        {
            try
            {
                Assert.Contains("transmit set rfpower=0", c.F.Vendor.Transport.Commands);
                Assert.DoesNotContain("transmit set rfpower=1", c.F.Vendor.Transport.Commands);
                Assert.Equal("0", c.F.Rig.PendingListenbackRecovery!.Settings.Single(s => s.Name == "rf-power").RequestedValue);
            }
            finally { await Stop(c, run); }
        }
    }

    [Fact]
    public async Task Control_off_60_metres_the_off_air_take_is_set_up_at_1()
    {
        var (c, run) = await OffAirTake(underOneUnit: false);
        using (c)
        {
            try
            {
                Assert.Contains("transmit set rfpower=1", c.F.Vendor.Transport.Commands);
                Assert.Equal("1", c.F.Rig.PendingListenbackRecovery!.Settings.Single(s => s.Name == "rf-power").RequestedValue);
            }
            finally { await Stop(c, run); }
        }
    }

    [Fact]
    public async Task A_cap_that_starts_during_the_setup_is_what_is_sent_and_what_the_record_names()
    {
        var (c, run) = await OffAirTake(underOneUnit: false, capArrivesDuringSetup: true);
        using (c)
        {
            try
            {
                Assert.Contains("transmit set rfpower=0", c.F.Vendor.Transport.Commands);
                Assert.DoesNotContain("transmit set rfpower=1", c.F.Vendor.Transport.Commands);
                Assert.Equal("0", c.F.Rig.PendingListenbackRecovery!.Settings.Single(s => s.Name == "rf-power").RequestedValue);
            }
            finally { await Stop(c, run); }
        }
    }
}
