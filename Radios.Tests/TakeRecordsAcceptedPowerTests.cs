using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using Flex.Smoothlake.Vita;
using Radios.Listenback;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// A take's header names the power its setup had accepted, not the setting from
/// before (#1482).
/// </summary>
/// <remarks>
/// A radio may accept <c>transmit set rfpower=1</c> and send no report of it.
/// FlexLib's reading then stays at the operator's own setting, 50 here, and
/// both take producers wrote that reading: the take said 50 where 1 went out.
/// The fake radio accepts and stays silent about power only when
/// <c>_echoPower</c> is off; everything else it answers as a real one does.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class TakeRecordsAcceptedPowerTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(TakeRecordsAcceptedPowerTests));
    private readonly RadioCase _c = new();
    private bool _echoPower;
    private bool _refusePower;

    public TakeRecordsAcceptedPowerTests()
    {
        var c = _c; var radio = c.F.Vendor.Radio;
        c.F.Rig.ListenbackUnkeyWait = TimeSpan.FromMilliseconds(40);
        Field(c.Tx.Panadapter, "_rx_antenna_list", new[] { "ANT1", "XVT-A", "XVT-B" });
        // The rig hears FlexLib's changes as it does when connected, so the
        // radio's reports reach its own record of the power.
        var binding = new ObservationBindingFor(radio).Binding;
        var handler = typeof(FlexBase).GetMethod("radioPropertyChangedHandler", BindingFlags.Instance | BindingFlags.NonPublic)!;
        radio.PropertyChanged += (s, e) => handler.Invoke(c.F.Rig, new object[] { s!, e, binding });
        c.F.Vendor.Status("transmit rfpower=50 sb_monitor=0");
        Assert.Equal(50, radio.RFPower);
        c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith("transmit set rfpower=", StringComparison.Ordinal) && _refusePower)
                c.F.Vendor.Reply(c.F.Vendor.LastSequence, 0x50000016, "rejected (test)");
            else if (command.StartsWith("transmit set rfpower=", StringComparison.Ordinal) && !_echoPower)
                c.F.Vendor.ReplyOk(c.F.Vendor.LastSequence);
            else if (command == "sub tx all" && !_echoPower)
                c.F.Vendor.ReplyOk(c.F.Vendor.LastSequence);
            else if (command.StartsWith("display panafall create", StringComparison.Ordinal))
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
                c.F.Vendor.Status($"slice 0 RF_frequency=14.200000 mode={c.Tx.DemodMode} rxant=XVT-B");
                c.F.Vendor.Status($"stream 0x20000000 type=dax_iq client_handle=0x{radio.ClientHandle:X} daxiq_channel=1 daxiq_rate=24000 active=1 pan=0x{c.Ears!.Panadapter.StreamID:X} payload_endian=little");
            }
            else if (command.StartsWith("display pan rfgain_info 0x", StringComparison.Ordinal))
                c.F.Vendor.Reply(c.F.Vendor.LastSequence, 0, "0,32,8");
            else
            {
                c.Respond(command);
                if (command == "slice tune 0 14.200000") c.F.Vendor.Status("slice 0 RF_frequency=14.200000 mode=USB rxant=XVT-B");
                if (c.Ears != null && command == $"display pan set 0x{c.Ears.Panadapter.StreamID:X} daxiq_channel=1")
                    FeedIq(radio.DAXIQStreamList.Single());
            }
        };
    }

    public void Dispose() { _c.Dispose(); _scope.Dispose(); }

    /// <summary>Two packets of noise, as ListenbackRoundThreeTests feeds them.</summary>
    private static void FeedIq(object stream)
    {
        var random = new Random(81);
        var packet = new VitaIFDataPacket { StreamId = ((DAXIQStream)stream).StreamID, TimestampInt = 100,
            payload = Enumerable.Range(0, 16384).Select(_ => random.Next(-30, 31) * 16f / 32768).ToArray() };
        packet.ClassId.PacketClassCode = 0x02e3;
        var add = typeof(RXAudioStream).GetMethod("AddRXData", BindingFlags.Instance | BindingFlags.NonPublic, null,
            new[] { typeof(VitaIFDataPacket) }, null)!;
        add.Invoke(stream, new object[] { packet });
        packet.Header.packet_count = 1;
        packet.TimestampFrac += (ulong)Math.Round(8192 * 1e12 / 24000);
        add.Invoke(stream, new object[] { packet });
    }

    private Task<ListenbackRun> Start(bool offAir) => _c.Pump(_c.F.Rig.StartListenbackAsync(
        new ListenbackOptions(SeparatePan: true, ReceiveAntenna: "XVT-B", OffAir: offAir), default));

    private async Task Stop(ListenbackRun run)
    {
        await _c.Pump(StopRun(run));
        static async Task<bool> StopRun(ListenbackRun r) { await r.StopAsync("dialog-closed"); return r.Restored; }
    }

    private static string? Header(string directory, string key)
    {
        using var stream = new FileStream(Path.Combine(directory, "take.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r'))
            .LastOrDefault(l => l.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..];
    }

    private string? Playback(string key) => _c.F.Rig
        .PlaybackTakeFacts(TakeKind.RadioRecording, SliceRecorderTarget.TransmitSlice, "record-playback")
        .LastOrDefault(f => f.Key == key).Value;

    [Theory]
    [InlineData(false)]   // accepted, and no report follows
    [InlineData(true)]    // control: the radio reports it, as today
    public async Task An_off_air_take_records_the_power_its_setup_had_accepted(bool echo)
    {
        _echoPower = echo;
        var run = await Start(offAir: true);
        try
        {
            Assert.Contains("transmit set rfpower=1", _c.F.Vendor.Transport.Commands);
            Assert.Equal(echo ? 1 : 50, _c.F.Vendor.Radio.RFPower);   // FlexLib's reading, which the take no longer trusts
            Assert.Equal("1", Header(run.DirectoryPath, TakePowerFacts.SettingKey));
            // The transverter route records the setting, not watts.
            Assert.Equal(TakePowerFacts.Transverter, Header(run.DirectoryPath, TakePowerFacts.RouteKey));
            Assert.Equal(TakePowerFacts.Setting, Header(run.DirectoryPath, TakePowerFacts.UnitKey));
            Assert.Equal("1", Header(run.DirectoryPath, "rf-power"));
        }
        finally { await Stop(run); }
    }

    [Fact]
    public async Task After_a_put_back_with_no_report_the_next_take_records_the_power_put_back()
    {
        var run = await Start(offAir: true);
        Assert.Equal("1", Playback(TakePowerFacts.SettingKey));   // accepted, never reported
        await Stop(run);
        Assert.True(run.Restored);
        Assert.Contains("transmit set rfpower=50", _c.F.Vendor.Transport.Commands);
        Assert.Equal("50", Playback(TakePowerFacts.SettingKey));
        Assert.Equal("50", Playback("rf-power"));
    }

    [Fact]
    public async Task A_setup_the_radio_refused_leaves_no_take_that_claims_its_power()
    {
        _refusePower = true;
        string takes = Path.Combine(RadioConfig.AppDataRoot, "Recordings", "takes");
        string[] Takes() => Directory.Exists(takes) ? Directory.GetDirectories(takes) : Array.Empty<string>();
        var before = Takes();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Start(offAir: true));
        Assert.Contains("transmit set rfpower=1", _c.F.Vendor.Transport.Commands);
        string refused = Assert.Single(Takes().Except(before));
        Assert.Null(Header(refused, TakePowerFacts.SettingKey));
        Assert.Null(Header(refused, "rf-power"));
        Assert.Equal("50", Playback(TakePowerFacts.SettingKey));
    }

    [Fact]
    public async Task An_off_air_setting_whose_claim_has_broken_is_not_recorded()
    {
        // A later power of the operator's, reported by the radio, breaks the
        // claim: a take must not go on naming the setup's 1.
        var run = await Start(offAir: true);
        try
        {
            var setting = typeof(FlexBase).GetMethod("OffAirTakePowerSetting", BindingFlags.Instance | BindingFlags.NonPublic)!;
            int Now() => (int)setting.Invoke(_c.F.Rig, new object[] { _c.F.Vendor.Radio })!;
            Assert.Equal(1, Now());
            _c.F.Vendor.Status("transmit rfpower=20");
            Assert.NotNull(_c.F.Rig.LoopbackPowerClaim!.Broken);
            Assert.Equal(20, Now());
        }
        finally { await Stop(run); }
    }

    [Fact]
    public async Task Control_a_receive_only_take_records_the_radios_setting_as_before()
    {
        var run = await Start(offAir: false);
        try
        {
            Assert.DoesNotContain(_c.F.Vendor.Transport.Commands, x => x.StartsWith("transmit set rfpower=", StringComparison.Ordinal));
            Assert.Equal("50", Header(run.DirectoryPath, TakePowerFacts.SettingKey));
        }
        finally { await Stop(run); }
    }

    [Fact]
    public void Control_a_playback_take_records_the_reported_setting()
    {
        _c.F.Vendor.Status("transmit rfpower=20");
        Assert.Equal("20", Playback(TakePowerFacts.SettingKey));
    }
}
