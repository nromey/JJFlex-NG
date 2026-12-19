using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// Repair round fifteen (#1444, Codex's eighteenth recheck at e4e5a27d): Codex's
/// probes, brought into the tree as real tests. Each runs on the REAL TCP and
/// TLS adapters with an in-memory writer, or on the in-memory 8600; no socket,
/// no radio, nothing keys.
/// </summary>
public sealed partial class CommandLineHoldTests
{
    // ── Codex's three gate histories on both real adapters (green on e4e5a27d) ──

    [Theory]
    [InlineData(false, "transmit tune 1")]
    [InlineData(false, "atu start")]
    [InlineData(false, "memory apply 1")]
    [InlineData(true, "transmit tune 1")]
    [InlineData(true, "atu start")]
    [InlineData(true, "memory apply 1")]
    public void Codexs_line_admitted_before_a_claim_and_waiting_at_the_real_gate_is_not_written(bool tls, string command)
    {
        using var c = new RadioCase();
        var (adapter, connection, writer) = RealAdapter(tls);
        var gate = (CommandWriteGate)typeof(CommandCommunicationBase).GetField("_writeGate", Any)!.GetValue(adapter)!;
        using var beforeGate = new ManualResetEventSlim();
        CommandLineOutcome outcome = CommandLineOutcome.None;
        gate.Enter(false);
        var task = Task.Run(() =>
        {
            using var pin = CommandWritePin.Pin(connection, () => { beforeGate.Set(); return null; });
            CommandCommunicationBase.BeginLineOutcome();
            adapter.Write("C70|" + command + "\n");
            outcome = CommandCommunicationBase.TakeLineOutcome(out _);
        });
        CheckPowerClaim? claim = null;
        try
        {
            Assert.True(beforeGate.Wait(5000));
            Assert.False(task.IsCompleted);
            claim = new CheckPowerClaim(c.F.Rig, c.F.Vendor.Radio, connection, "a claim while a line waits at the gate");
        }
        finally { gate.Exit(); }
        try
        {
            Assert.True(task.Wait(5000));
            Assert.Empty(writer.Commands);
            Assert.Equal(CommandLineOutcome.NotWritten, outcome);
        }
        finally { claim?.Close(); }
        adapter.Write("C71|" + command + "\n");                          // control: with the claim closed it goes
        Assert.Equal(new[] { command }, writer.Commands);
    }

    [Fact]
    public void Codexs_urgent_OFF_goes_before_an_ordinary_line_waiting_at_the_real_TCP_gate()
    {
        using var c = new RadioCase();
        var (adapter, connection, writer) = RealAdapter(false);
        var tcp = (TcpCommandCommunication)adapter;
        var gate = (CommandWriteGate)typeof(CommandCommunicationBase).GetField("_writeGate", Any)!.GetValue(adapter)!;
        var claim = new CheckPowerClaim(c.F.Rig, c.F.Vendor.Radio, connection, "urgent priority");
        gate.Enter(false);
        Task? ordinary = null, urgent = null;
        try
        {
            ordinary = tcp.WriteAsync("C70|info\n");
            Assert.False(ordinary.IsCompleted);
            using (CommandWritePin.UrgentWrites()) urgent = tcp.WriteAsync("C71|xmit 0\n");
            Assert.False(urgent.IsCompleted);
            Assert.Equal(1, gate.UrgentWaiting);
        }
        finally { gate.Exit(); }
        try
        {
            Assert.True(Task.WaitAll(new[] { ordinary!, urgent! }, 5000));
            Assert.Equal(new[] { "xmit 0", "info" }, writer.Commands);
        }
        finally { claim.Close(); }
    }

    // ── Blocking 1: the vendor's immediate CW stop (red on e4e5a27d) ─────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Codexs_immediate_CW_stop_is_written_while_a_claim_holds_and_the_immediate_key_is_not(bool tls)
    {
        using var c = new RadioCase();
        var (adapter, connection, writer) = RealAdapter(tls);
        var claim = new CheckPowerClaim(c.F.Rig, c.F.Vendor.Radio, connection, "the immediate CW stop");
        try
        {
            adapter.Write("C70|cw key immediate 1\n");
            Assert.Empty(writer.Commands);                                // the immediate key is held
            adapter.Write("C71|cw key 0\n");
            Assert.Equal(new[] { "cw key 0" }, writer.Commands);         // positive control: the timed stop goes
            adapter.Write("C72|cw key immediate 0\n");
            Assert.Equal(new[] { "cw key 0", "cw key immediate 0" }, writer.Commands);
        }
        finally { claim.Close(); }
    }

    // ── Blocking 3: a stop never authorises a second command (red on e4e5a27d) ──

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Codexs_CW_stop_carrying_a_second_framed_command_is_not_written_while_a_claim_holds(bool tls)
    {
        using var c = new RadioCase();
        var (adapter, connection, writer) = RealAdapter(tls);
        var claim = new CheckPowerClaim(c.F.Rig, c.F.Vendor.Radio, connection, "a stop and a second command");
        try
        {
            adapter.Write("C70|cw key 0 time=0x1 index=1\n");
            Assert.Single(writer.Commands);                               // positive control: the single stop goes
            adapter.Write("C71|cw key 0 time=0x2 index=2\nC72|xmit 1\n");
            Assert.Single(writer.Commands);
        }
        finally { claim.Close(); }
    }

    // ── Step 3: a send's outcome belongs to that send (red on e4e5a27d) ──────

    [Fact]
    public void Codexs_nested_send_in_a_refusal_callback_leaves_the_outer_reply_refused_and_unregistered()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var table = (Hashtable)typeof(Radio).GetField("_replyTable", Any)!.GetValue(radio)!;
        int count;
        lock (table) count = table.Count;
        int nested = 0;
        using var pin = CommandWritePin.Pin(Connection(c), onRefused: _ => nested = Send(radio, "info"));
        int result = radio.SendReplyCommand((_, _, _) => { }, "xmit 1", out string refused);
        Assert.NotEqual(0, nested);                                       // positive control: the nested send went
        Assert.Equal(1, Sent(c, "info"));
        Assert.Equal(0, Sent(c, "xmit 1"));
        Assert.Equal(0, result);
        Assert.NotNull(refused);
        lock (table) Assert.Equal(count, table.Count);
    }

    // ── Blocking 2: the roster lives as long as the key (red on e4e5a27d) ────

    [Fact]
    public void Codexs_written_key_hold_roster_follows_a_new_transverter_so_a_genuine_lowering_goes()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        try
        {
            using (c.F.Rig.KeyBoundToPowerClaim(held.Claim)) c.F.Rig.Transmit = true;
            Drain(c);
            Assert.Equal(1, Sent(c, "xmit 1"));
            c.F.Vendor.Status("interlock state=TRANSMITTING source=SW tx_client_handle=0x" + RigOnVendorRadio.OurHandle.ToString("X8"));
            Assert.True(c.F.Rig.CheckHoldsTransmitter);                   // the written key holds
            Assert.False(held.Claim.IsOpen);                              // and the claim itself is closed
            var x = Transverter(c, 5);
            c.F.Vendor.Status("xvtr 0 max_power=5.00");
            Assert.Equal(5, x.MaxPower);
            Assert.Equal(5, TransverterDriveEvidence.On(Connection(c)).Bound(0));
            Assert.Equal(0, Send(c.F.Vendor.Radio, "xvtr set 0 max_power=9.00"));        // a raise is still held
            Assert.NotEqual(0, Send(c.F.Vendor.Radio, "xvtr set 0 max_power=2.00"));     // a genuine lowering goes
        }
        finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    // ── Step 1: one grammar for stop and start, one command per line ────────

    /// <summary>Every OFF spelling FlexLib builds, with the vendor method that builds it.</summary>
    public static readonly TheoryData<string, string> OffSpellings = new()
    {
        { "xmit 0", "Radio.Mox = false, Radio.SendMoxOff" },
        { "transmit tune 0", "Radio.TXTune = false, Radio.SendTuneOff" },
        { "atu bypass", "Radio.ATUTuneBypass" },
        { "cw key 0 time=0x1F2E index=7 client_handle=0x12345678", "Radio.CWKey(false, ...)" },
        { "cw ptt 0 time=0x1F2E index=8 client_handle=0x12345678", "Radio.CWPTT(false, ...)" },
        { "cw key immediate 0", "Radio.CWKeyImmediate(false)" },
        { "cwx clear", "CWX.ClearBuffer" },
        { "cwx erase 3", "CWX.Erase(int)" },
        { "cwx erase 3 1", "CWX.Erase(int, int)" },
        { "transmit set inhibit=1", "Radio.TXInhibit = true" },
        { "transmit bandset 5 inhibit=1", "TxBandSettings.IsPttInhibit = true" },
    };

    /// <summary>Every ON spelling FlexLib builds, with the vendor method that builds it.</summary>
    public static readonly TheoryData<string, string> OnSpellings = new()
    {
        { "xmit 1", "Radio.Mox = true" },
        { "transmit tune 1", "Radio.TXTune = true" },
        { "atu start", "Radio.ATUTuneStart" },
        { "cw key 1 time=0x1F2E index=7 client_handle=0x12345678", "Radio.CWKey(true, ...)" },
        { "cw ptt 1 time=0x1F2E index=8 client_handle=0x12345678", "Radio.CWPTT(true, ...)" },
        { "cw key immediate 1", "Radio.CWKeyImmediate(true)" },
        { "cwx send \"CQ\u007fCQ\"", "CWX.Send(string)" },
        { "cwx send \"CQ\" 4", "CWX.Send(string, int)" },
        { "cwx macro send 2", "CWX.SendMacro" },
        { "cwx insert 0 \"CQ\" 4", "CWX.Insert" },
        { "tgxl autotune handle=0x1A2B", "Tuner.AutoTune" },
    };

    [Theory]
    [MemberData(nameof(OffSpellings))]
    public void Every_OFF_spelling_FlexLib_builds_goes_while_a_claim_holds_and_through_a_throwing_admission(string command, string builtBy)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        Assert.NotNull(Ask(Line(Connection(c), "xmit 1")));            // positive control: a key is held here
        Assert.Equal(CarrierCommand.Stop, CommandGrammar.Of(command));
        Assert.True(CommandLine.StopCommand(command), builtBy);
        Assert.False(FlexBase.IsCarrierStart(command), builtBy);
        Assert.Null(Ask(Line(Connection(c), command)));
        int before = Sent(c, command);
        Assert.NotEqual(0, Send(c.F.Vendor.Radio, command));
        Assert.Equal(before + 1, Sent(c, command));
        var mine = Connection(c);
        var real = CommandCommunicationBase.LineAdmission!;
        CommandCommunicationBase.LineAdmission = (in CommandLine l) =>
            ReferenceEquals(l.Connection, mine) ? throw new InvalidOperationException("test throw") : real(in l);
        try
        {
            Assert.Equal(0, Send(c.F.Vendor.Radio, "xmit 1"));          // positive control: the thrower refuses a start
            Assert.NotEqual(0, Send(c.F.Vendor.Radio, command));
            Assert.Equal(before + 2, Sent(c, command));
        }
        finally { CommandCommunicationBase.LineAdmission = real; }
    }

    [Theory]
    [MemberData(nameof(OnSpellings))]
    public void Every_ON_spelling_FlexLib_builds_is_held_while_a_claim_holds_and_through_a_throwing_admission(string command, string builtBy)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        Assert.Equal(CarrierCommand.Start, CommandGrammar.Of(command));
        Assert.True(FlexBase.IsCarrierStart(command), builtBy);
        Assert.False(CommandLine.StopCommand(command), builtBy);
        Assert.NotNull(Ask(Line(Connection(c), command)));
        Assert.Null(Ask(Line(Connection(c), command, authority: held.Claim)));   // the holder's own still goes
        Assert.Equal(0, Send(c.F.Vendor.Radio, command));
        var mine = Connection(c);
        var real = CommandCommunicationBase.LineAdmission!;
        CommandCommunicationBase.LineAdmission = (in CommandLine l) =>
            ReferenceEquals(l.Connection, mine) ? throw new InvalidOperationException("test throw") : real(in l);
        try { Assert.Equal(0, Send(c.F.Vendor.Radio, command)); }
        finally { CommandCommunicationBase.LineAdmission = real; }
        Assert.Equal(0, Sent(c, command));
    }

    [Fact]
    public void The_vendors_own_immediate_key_methods_and_inhibit_are_read_by_the_one_grammar_at_the_bytes()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        radio.CWKeyImmediate(true);
        radio.CWKeyImmediate(false);
        radio.ATUTuneStart();
        radio.ATUTuneBypass();
        radio.TXInhibit = true;
        Assert.Equal(0, Sent(c, "cw key immediate 1"));
        Assert.Equal(1, Sent(c, "cw key immediate 0"));
        Assert.Equal(0, Sent(c, "atu start"));
        Assert.Equal(1, Sent(c, "atu bypass"));
        Assert.Equal(1, Sent(c, "transmit set inhibit=1"));
    }

    [Theory]
    [InlineData("XMIT  0", CarrierCommand.Stop)]
    [InlineData("xmit\t1", CarrierCommand.Start)]
    [InlineData("xmit", CarrierCommand.Start)]
    [InlineData("xmit 2", CarrierCommand.Start)]
    [InlineData("transmit tune", CarrierCommand.Start)]
    [InlineData("transmit tune=off", CarrierCommand.Stop)]
    [InlineData("cw key immediate", CarrierCommand.Start)]
    [InlineData("cw key", CarrierCommand.Start)]
    [InlineData("cw pitch 600", CarrierCommand.Other)]
    [InlineData("cw break_in 1", CarrierCommand.Other)]
    [InlineData("cwx wpm 25", CarrierCommand.Other)]
    [InlineData("cwx macro save 1 \"CQ\"", CarrierCommand.Other)]
    [InlineData("cwx frobnicate", CarrierCommand.Start)]
    [InlineData("atu clear", CarrierCommand.Other)]
    [InlineData("atu set memories_enabled=1", CarrierCommand.Other)]
    [InlineData("atu", CarrierCommand.Start)]
    [InlineData("tgxl set handle=0x1A2B bypass=1", CarrierCommand.Other)]
    [InlineData("transmit set inhibit=0", CarrierCommand.Other)]
    [InlineData("transmit set inhibit=1 rfpower=100", CarrierCommand.Other)]
    [InlineData("transmit set tune_mode=two_tone", CarrierCommand.Other)]
    [InlineData("slice set 1 tx=1", CarrierCommand.Other)]
    [InlineData("cw key 0\nxmit 0", CarrierCommand.Stop)]
    [InlineData("cw key 0 time=0x2 index=2\nC72|xmit 1", CarrierCommand.Start)]
    [InlineData("xmit 0\nslice set 1 nr=1", CarrierCommand.Other)]
    [InlineData("xmit 0\r\nC5|", CarrierCommand.Other)]
    public void Stop_and_start_are_one_reading_of_one_grammar(string command, CarrierCommand kind)
    {
        Assert.Equal(kind, CommandGrammar.Of(command));
        Assert.Equal(kind == CarrierCommand.Stop, CommandLine.StopCommand(command));
        Assert.Equal(kind == CarrierCommand.Start, FlexBase.IsCarrierStart(command));
    }

    [Theory]
    [InlineData("cw key 0\nxmit 0", false, false, true)]
    [InlineData("C1|xmit 0\nC2|transmit tune 0", false, false, true)]
    [InlineData("xmit 0\nslice set 1 nr=1", false, false, false)]
    [InlineData("xmit 0\nxmit 1", false, false, false)]
    [InlineData("cw key 0 time=0x2 index=2\nC72|xmit 1", false, false, false)]
    [InlineData("xmit 0\r\nC5|", false, false, false)]
    [InlineData("xmit 0\nxmit 1", true, false, false)]
    [InlineData("xmit 0\nxmit 1", false, true, false)]
    [InlineData("xmit 0\ntransmit tune 0", true, false, true)]
    public void A_compound_line_goes_while_held_only_when_every_command_in_it_is_a_stop(string command, bool urgent, bool unkey, bool goes)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var line = Line(Connection(c), command, urgent: urgent, unkey: unkey);
        Assert.True(line.IsCompound);
        if (goes) Assert.Null(Ask(line));
        else Assert.NotNull(Ask(line));
        Assert.Equal(goes, line.GoesWhateverTheAnswer);                  // FlexLib's own catch reads the same rule
        // A compound line is never refused outside a hold.
        using var other = new RadioCase();
        Assert.Null(Ask(Line(Connection(other), command, urgent: urgent, unkey: unkey)));
    }

    [Fact]
    public void Control_with_no_hold_ordinary_traffic_a_single_stop_and_a_compound_line_are_untouched()
    {
        using var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        foreach (var command in new[] { "info", "slice set 1 nr=1", "cw key immediate 1", "cw key immediate 0", "xmit 0",
                                        "tgxl autotune handle=0x1A2B", "cwx erase 3" })
        {
            int before = Sent(c, command);
            Assert.NotEqual(0, Send(radio, command));
            Assert.Equal(before + 1, Sent(c, command));
        }
        var (adapter, _, writer) = RealAdapter(false);
        adapter.Write("C80|cw key 0 time=0x2 index=2\nC81|xmit 1\n");    // no claim on this connection
        Assert.Single(writer.Commands);
    }

    // ── Step 2: the rosters live as long as any holder that reads them ──────

    private static Xvtr[] XvtrRoster(CheckPowerClaim claim) =>
        (Xvtr[]?)typeof(CheckPowerClaim).GetField("_xvtrRoster", Any)!.GetValue(claim) ?? Array.Empty<Xvtr>();

    private static Slice[] SliceRoster(CheckPowerClaim claim) =>
        (Slice[]?)typeof(CheckPowerClaim).GetField("_sliceRoster", Any)!.GetValue(claim) ?? Array.Empty<Slice>();

    /// <summary>The check's own key bound, written and reported on the air: the claim is closed and the key holds.</summary>
    private static void IntoTheWrittenKeyPhase(RadioCase c, Held held)
    {
        using (c.F.Rig.KeyBoundToPowerClaim(held.Claim)) c.F.Rig.Transmit = true;
        Drain(c);
        Assert.Equal(1, Sent(c, "xmit 1"));
        c.F.Vendor.Status("interlock state=TRANSMITTING source=SW tx_client_handle=0x" + RigOnVendorRadio.OurHandle.ToString("X8"));
        Assert.True(c.F.Rig.CheckHoldsTransmitter);
        Assert.False(held.Claim.IsOpen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_rosters_follow_a_transverter_and_a_slice_added_removed_and_recreated_in_either_phase(bool writtenKey)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var connection = Connection(c);
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            else Assert.True(held.Claim.IsOpen);

            // A transverter the radio adds: the roster holds it, a lowering goes, a raise is held.
            c.F.Vendor.Status("xvtr 2 max_power=5.00");
            var first = radio.FindXvtrByIndex(2);
            Assert.NotNull(first);
            Assert.Same(first, XvtrRoster(held.Claim).Single(x => x.Index == 2));
            Assert.Null(Ask(Line(connection, "xvtr set 2 max_power=2.00")));
            Assert.NotNull(Ask(Line(connection, "xvtr set 2 max_power=9.00")));
            // Removed: out of the roster, and the radio's word on it ended with it
            // (repair round sixteen): nothing is on the air at index 2 to lower,
            // so every drive there is refused. Round fifteen let the dead
            // transverter's +5 authorise this +2 (Codex's nineteenth recheck).
            c.F.Vendor.Status("xvtr 2 in_use=0");
            Assert.Null(radio.FindXvtrByIndex(2));
            Assert.DoesNotContain(XvtrRoster(held.Claim), x => x.Index == 2);
            Assert.NotNull(Ask(Line(connection, "xvtr set 2 max_power=2.00")));
            Assert.NotNull(Ask(Line(connection, "xvtr set 2 max_power=9.00")));
            // Re-created lower: the roster holds the NEW transverter, and its drive is the new one.
            c.F.Vendor.Status("xvtr 2 max_power=3.00");
            var second = radio.FindXvtrByIndex(2);
            Assert.NotNull(second);
            Assert.NotSame(first, second);
            Assert.Same(second, XvtrRoster(held.Claim).Single(x => x.Index == 2));
            Assert.NotNull(Ask(Line(connection, "xvtr set 2 max_power=4.00")));
            Assert.Null(Ask(Line(connection, "xvtr set 2 max_power=3.00")));

            // A slice the radio adds: a receive slice's tune goes anywhere. Its
            // statuses say tx=0 outright (repair round eighteen): a receive slice
            // is one the radio reported as receive, never FlexLib's default.
            c.F.Vendor.Status("slice 6 in_use=1 RF_frequency=14.100000 mode=USB tx=0");
            var six = radio.SliceList.Single(s => s.Index == 6);
            Assert.Same(six, SliceRoster(held.Claim).Single(s => s.Index == 6));
            Assert.Null(Ask(Line(connection, "slice tune 6 7.100000")));
            // Newly the transmit slice in FlexLib's view: its tune is judged by its band.
            typeof(Slice).GetField("_isTransmitSlice", Any)!.SetValue(six, true);
            Assert.NotNull(Ask(Line(connection, "slice tune 6 7.100000")));
            Assert.Null(Ask(Line(connection, "slice tune 6 14.200000")));
            // Removed: an index in no roster is refused while held, never passed.
            c.F.Vendor.Status("slice 6 in_use=0");
            Assert.DoesNotContain(SliceRoster(held.Claim), s => s.Index == 6);
            Assert.NotNull(Ask(Line(connection, "slice tune 6 14.200000")));
            // Re-created as a receive slice: the roster holds the new one, not the old designation.
            c.F.Vendor.Status("slice 6 in_use=1 RF_frequency=14.100000 mode=USB tx=0");
            var again = radio.SliceList.Single(s => s.Index == 6);
            Assert.NotSame(six, again);
            Assert.Same(again, SliceRoster(held.Claim).Single(s => s.Index == 6));
            Assert.Null(Ask(Line(connection, "slice tune 6 7.100000")));
            Assert.True(c.F.Rig.CheckHoldsTransmitter || !writtenKey);   // the hold stood throughout
        }
        finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    [Fact]
    public void The_setter_and_the_bytes_read_one_drive_so_a_transverter_the_roster_has_not_seen_is_judged_by_its_evidence()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        // Added behind the roster's back (no event): FlexLib's list has it, the roster does not.
        var x = new Xvtr(c.F.Vendor.Radio);
        typeof(Xvtr).GetField("_index", Any)!.SetValue(x, 3);
        typeof(Xvtr).GetField("_maxPower", Any)!.SetValue(x, 5.0);
        var list = (List<Xvtr>)typeof(Radio).GetField("_xvtrs", Any)!.GetValue(c.F.Vendor.Radio)!;
        lock (list) list.Add(x);
        Assert.Same(x, c.F.Vendor.Radio.FindXvtrByIndex(3));                   // positive control: FlexLib has it
        Assert.DoesNotContain(XvtrRoster(held.Claim), v => v.Index == 3);
        var connection = Connection(c);
        // No evidence at all: both readers refuse every drive.
        var lower = CheckPowerClaim.PowerRoute.TransverterDriveTo(3, 2);
        Assert.NotNull(held.Claim.HoldRefusal(lower, false));
        Assert.NotNull(Ask(Line(connection, "xvtr set 3 max_power=2.00")));
        // The radio's word on the connection: both readers let the lowering go and hold the raise.
        c.F.Vendor.Status("xvtr 3 max_power=5.00");
        Assert.Null(held.Claim.HoldRefusal(lower, false));
        Assert.Null(Ask(Line(connection, "xvtr set 3 max_power=2.00")));
        Assert.NotNull(held.Claim.HoldRefusal(CheckPowerClaim.PowerRoute.TransverterDriveTo(3, 9), false));
        Assert.NotNull(Ask(Line(connection, "xvtr set 3 max_power=9.00")));
    }

    [Fact]
    public void The_rosters_are_retired_when_the_last_holder_settles()
    {
        using var c = new RadioCase();
        // A claim closed with no key: retired at its close.
        var alone = new CheckPowerClaim(c.F.Rig, c.F.Vendor.Radio, Connection(c), "a claim with no key");
        Assert.Equal(1, alone.RosterHoldersForTests);
        alone.Close();
        Assert.Equal(0, alone.RosterHoldersForTests);
        var frozen = XvtrRoster(alone);
        c.F.Vendor.Status("xvtr 4 max_power=1.00");
        Assert.Same(frozen, XvtrRoster(alone));                              // no longer following the radio

        // A claim whose key was written: held by the key past the close, retired at the key's OFF.
        using var held = new Held(c);
        Assert.Equal(1, held.Claim.RosterHoldersForTests);
        IntoTheWrittenKeyPhase(c, held);
        Assert.Equal(1, held.Claim.RosterHoldersForTests);                   // the key's hold, the claim's gone
        c.F.Rig.Transmit = false;
        Drain(c);
        Assert.False(c.F.Rig.CheckHoldsTransmitter);
        Assert.Equal(0, held.Claim.RosterHoldersForTests);
        frozen = XvtrRoster(held.Claim);
        c.F.Vendor.Status("xvtr 5 max_power=1.00");
        Assert.Same(frozen, XvtrRoster(held.Claim));
    }

    [Fact]
    public void A_written_keys_hold_on_the_rosters_ends_at_a_connection_change()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        try
        {
            IntoTheWrittenKeyPhase(c, held);
            Assert.Equal(1, held.Claim.RosterHoldersForTests);
            c.F.Vendor.Transport.Reconnect();
            Assert.Equal(0, held.Claim.RosterHoldersForTests);
        }
        finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    // ── Step 3: a send's outcome belongs to that send ───────────────────────

    [Fact]
    public void A_send_nested_in_a_written_callback_neither_takes_nor_overwrites_the_outer_sends_outcome()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        int nested = -1;
        string? nestedWhy = null;
        int outer;
        string? outerWhy;
        using (var pin = CommandWritePin.Pin(Connection(c)))
        {
            pin.OnWritten = () =>
            {
                if (nested != -1) return;
                nested = 0;
                nested = radio.SendReplyCommand((_, _, _) => { }, "xmit 1", out nestedWhy);   // refused inside the outer's written callback
            };
            outer = radio.SendReplyCommand((_, _, _) => { }, "info", out outerWhy);
        }
        Assert.Equal(1, Sent(c, "info"));
        Assert.Equal(0, Sent(c, "xmit 1"));
        Assert.Equal(0, nested);                         // the nested send's own result: refused
        Assert.NotNull(nestedWhy);
        Assert.NotEqual(0, outer);                       // the outer's: written, untouched by the nested refusal
        Assert.Null(outerWhy);
        // And the other way round: a written nested send inside a refused outer one.
        using (var pin = CommandWritePin.Pin(Connection(c), onRefused: _ => nested = Send(radio, "info")))
            outer = radio.SendReplyCommand((_, _, _) => { }, "xmit 1", out outerWhy);
        Assert.NotEqual(0, nested);
        Assert.Equal(0, outer);
        Assert.NotNull(outerWhy);
        // And a raw write in the refusal callback, with no sender scope of its
        // own: written, and still not the outer send's line.
        int before = Sent(c, "info");
        using (var pin = CommandWritePin.Pin(Connection(c), onRefused: _ => c.F.Vendor.Transport.Write("C94|info\n")))
            outer = radio.SendReplyCommand((_, _, _) => { }, "xmit 1", out outerWhy);
        Assert.Equal(before + 1, Sent(c, "info"));
        Assert.Equal(0, outer);
        Assert.NotNull(outerWhy);
    }

    [Fact]
    public void A_scope_closed_by_a_throwing_write_does_not_leave_the_next_send_reading_it()
    {
        using var c = new RadioCase();
        c.F.Vendor.Transport.BeforeAdmission = text => { if (text == "info boom") throw new InvalidOperationException("test"); };
        Assert.ThrowsAny<Exception>(() => Send(c.F.Vendor.Radio, "info boom"));
        var scope = CommandCommunicationBase.BeginLineOutcome();
        Assert.NotEqual(0, Send(c.F.Vendor.Radio, "info"));
        Assert.Equal(CommandLineOutcome.None, CommandCommunicationBase.TakeLineOutcome(scope, out _));   // its own scope saw no line of its own
        Assert.Equal(CommandLineOutcome.None, CommandCommunicationBase.TakeLineOutcome(out _));          // and none is left open
    }

    [Fact]
    public void First_line_watches_nest_and_each_reads_its_own_first_line()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        CommandLineOutcome inner = CommandLineOutcome.None;
        string? outerWhy;
        CommandLineOutcome outer;
        using (var pin = CommandWritePin.Pin(Connection(c), onRefused: _ =>
               {
                   using var watch = CommandCommunicationBase.WatchFirstLine();   // a handler's own watch
                   Send(radio, "info");
                   inner = watch.Outcome(out _);
               }))
        using (var watch = CommandCommunicationBase.WatchFirstLine())
        {
            Send(radio, "xmit 1");
            Send(radio, "slice set 0 nr=1");                                      // a later line is not the first
            outer = watch.Outcome(out outerWhy);
        }
        Assert.Equal(CommandLineOutcome.Written, inner);
        Assert.Equal(CommandLineOutcome.NotWritten, outer);
        Assert.NotNull(outerWhy);
        Assert.Equal(1, Sent(c, "info"));
        Assert.Equal(0, Sent(c, "xmit 1"));
        // An un-Begun write in the outer's callbacks is not the outer's first line either.
        using (var pin = CommandWritePin.Pin(Connection(c), onRefused: _ => c.F.Vendor.Transport.Write("C90|info\n")))
        using (var watch = CommandCommunicationBase.WatchFirstLine())
        {
            Send(radio, "xmit 1");
            Assert.Equal(CommandLineOutcome.NotWritten, watch.Outcome(out _));
        }
        Assert.Equal(2, Sent(c, "info"));
    }

    [Fact]
    public void An_asynchronous_write_is_its_watchs_first_line_and_not_a_later_synchronous_one()
    {
        using var c = new RadioCase();
        var (adapter, connection, writer) = RealAdapter(false);
        var tcp = (TcpCommandCommunication)adapter;
        using var claim = new ClaimScope(new CheckPowerClaim(c.F.Rig, c.F.Vendor.Radio, connection, "async watch"));
        using (var watch = CommandCommunicationBase.WatchFirstLine())
        {
            tcp.WriteAsync("C91|slice set 1 nr=1\n").GetAwaiter().GetResult();   // written, reported on whichever thread finished it
            adapter.Write("C92|xmit 1\n");                                       // refused, but not the first line
            Assert.Equal(CommandLineOutcome.Written, watch.Outcome(out _));
        }
        Assert.Equal(new[] { "slice set 1 nr=1" }, writer.Commands);
    }

    private sealed class ClaimScope : IDisposable
    {
        private readonly CheckPowerClaim _claim;
        internal ClaimScope(CheckPowerClaim claim) { _claim = claim; }
        public void Dispose() => _claim.Close();
    }

    [Fact]
    public void A_TLS_client_with_no_writer_while_connected_is_not_written_rather_than_failed()
    {
        var (adapter, connection, writer) = RealAdapter(true);
        Assert.Equal(CommandConnectionState.Connected, connection.State);
        var session = typeof(TlsCommandCommunication).GetField("_session", Any)!.GetValue(adapter)!;
        var client = (SslClientTls12)session.GetType().GetProperty("Client", Any)!.GetValue(session)!;
        typeof(SslClientTls12).GetField("_writer", Any)!.SetValue(client, null);
        CommandLineOutcome outcome;
        string? why;
        string? refusal = null;
        bool written = false;
        using (var pin = CommandWritePin.Pin(connection, onRefused: r => refusal = r))
        {
            pin.OnWritten = () => written = true;
            var scope = CommandCommunicationBase.BeginLineOutcome();
            adapter.Write("C93|info\n");
            outcome = CommandCommunicationBase.TakeLineOutcome(scope, out why);
        }
        Assert.Equal(CommandLineOutcome.NotWritten, outcome);
        Assert.Equal("the TLS client had no writer", why);
        Assert.Equal("the TLS client had no writer", refusal);   // the pin's own meaning unchanged: refused, never written
        Assert.False(written);
        Assert.Empty(writer.Commands);
    }

    [Fact]
    public void A_CW_line_refused_before_any_byte_does_not_mark_the_connection_as_having_sent_CW()
    {
        using var c = new RadioCase();
        var rig = c.F.Rig;
        var mark = typeof(FlexBase).GetField("_cwSentThisConnection", Any)!;
        var cwx = (CWX)Activator.CreateInstance(typeof(CWX), BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { c.F.Vendor.Radio }, null)!;
        typeof(FlexBase).GetField("cwx", Any)!.SetValue(rig, cwx);
        typeof(FlexBase).GetField("_Transmit", Any)!.SetValue(rig, true);
        var sendString = typeof(FlexBase).GetMethod("sendCWString", Any)!;
        c.F.Vendor.Transport.RefuseBeforeWriterOf = "cwx send";
        sendString.Invoke(rig, new object[] { "TEST" });
        Assert.Equal(0, c.F.Vendor.Transport.Commands.Count(x => x.StartsWith("cwx send", StringComparison.Ordinal)));
        Assert.False((bool)mark.GetValue(rig)!);
        c.F.Vendor.Transport.RefuseBeforeWriterOf = null;
        sendString.Invoke(rig, new object[] { "TEST" });
        Assert.Equal(1, c.F.Vendor.Transport.Commands.Count(x => x.StartsWith("cwx send", StringComparison.Ordinal)));
        Assert.True((bool)mark.GetValue(rig)!);
    }

    // ── The real adapters, with an in-memory writer ─────────────────────────

    private static (CommandCommunicationBase Adapter, CommandConnection Connection, MemoryWriter Writer) RealAdapter(bool tls)
    {
        var writer = new MemoryWriter();
        CommandCommunicationBase adapter;
        object attempt;
        if (tls)
        {
            var ssl = new SslClientTls12("127.0.0.1", "4992", startPingThread: false);
            typeof(SslClientTls12).GetField("_writer", Any)!.SetValue(ssl, writer);
            adapter = new TlsCommandCommunication();
            attempt = typeof(TlsCommandCommunication).GetMethod("StartClient", Any)!.Invoke(adapter, new object[] { ssl })!;
        }
        else
        {
            adapter = new TcpCommandCommunication();
            lock (adapter.ConnectionSync)
                attempt = typeof(TcpCommandCommunication).GetMethod("BeginAttempt", Any)!.Invoke(adapter, new object[] { System.Net.IPAddress.Loopback, 4992, 0 })!;
            attempt.GetType().GetField("Writer")!.SetValue(attempt, writer);
        }
        var connection = (CommandConnection)attempt.GetType().GetProperty("Connection")!.GetValue(attempt)!;
        Assert.True((bool)typeof(CommandCommunicationBase).GetMethod("PublishConnected", Any)!.Invoke(adapter, new object[] { connection })!);
        return (adapter, connection, writer);
    }

    /// <summary>Records each line handed to it, without its framing.</summary>
    private sealed class MemoryWriter : StreamWriter
    {
        private readonly List<string> _commands = new();
        internal MemoryWriter() : base(new MemoryStream()) { }
        internal string[] Commands { get { lock (_commands) return _commands.ToArray(); } }
        public override void Write(string? value)
        {
            string line = value ?? "";
            lock (_commands) _commands.Add(line[(line.IndexOf('|') + 1)..].Trim());
        }
        public override void WriteLine(string? value) => Write(value);
        public override Task WriteAsync(string? value) { Write(value); return Task.CompletedTask; }
    }
}
