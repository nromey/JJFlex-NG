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
/// Repair round sixteen (#1444, Codex's nineteenth recheck at ea68c7c6, cut off
/// part way): drive evidence belongs to the transverter it came from and never
/// vouches for itself. First Codex's probe file, brought in as real tests: its
/// three new probes were red on ea68c7c6 and its nine regression controls
/// green. Then this round's own tests. In-memory 8600 and the real TCP and TLS
/// adapters with an in-memory writer; no socket, no radio, nothing keys.
/// </summary>
public sealed partial class CommandLineHoldTests
{
    // ── Codex's nineteenth recheck, as written (Review19_*) ────────────────
    //
    // One line differs from Codex's file: in the deleted-transverter probe, the
    // precondition after the removal read Assert.Equal(5, ...Bound(0)), which
    // pinned the defect itself (the dead transverter's +5 still in the book).
    // On ea68c7c6 it held and the probe went red at its final assertion; from
    // round sixteen the removal ends that word, so the line reads Assert.Null.

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Review19_prior_immediate_cw_stop_must_pass(bool tls)
    {
        using var c = new RadioCase();
        var (adapter, connection, writer) = Review19Adapter(tls);
        var claim = new CheckPowerClaim(c.F.Rig, c.F.Vendor.Radio, connection, "review18 CW stop"); try {
        adapter.Write("C70|cw key immediate 1\n");
        Assert.Empty(writer.Commands);
        adapter.Write("C71|cw key 0\n");
        Assert.Equal(new[] { "cw key 0" }, writer.Commands);
        adapter.Write("C72|cw key immediate 0\n");
        Assert.Equal(new[] { "cw key 0", "cw key immediate 0" }, writer.Commands); } finally { claim.Close(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Review19_prior_multiline_stop_must_not_authorize_second_line(bool tls)
    {
        using var c = new RadioCase();
        var (adapter, connection, writer) = Review19Adapter(tls);
        var claim = new CheckPowerClaim(c.F.Rig, c.F.Vendor.Radio, connection, "review18 multiline"); try {
        adapter.Write("C70|cw key 0 time=0x1 index=1\n");
        Assert.Single(writer.Commands);
        adapter.Write("C71|cw key 0 time=0x2 index=2\nC72|xmit 1\n");
        Assert.Single(writer.Commands); } finally { claim.Close(); }
    }

    [Fact]
    public void Review19_prior_nested_refusal_callback_keeps_outer_reply_registration_clean()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var table = (Hashtable)typeof(Radio).GetField("_replyTable", Any)!.GetValue(radio)!;
        int count = table.Count;
        int nested = 0;
        using var pin = CommandWritePin.Pin(Connection(c), onRefused: _ => nested = Send(radio, "info"));
        int result = radio.SendReplyCommand((_,_,_) => {}, "xmit 1", out string refused);
        Assert.NotEqual(0, nested);
        Assert.Equal(1, Sent(c, "info"));
        Assert.Equal(0, Sent(c, "xmit 1"));
        Assert.Equal(0, result);
        Assert.NotNull(refused);
        Assert.Equal(count, table.Count);
    }

    private static (CommandCommunicationBase Adapter, CommandConnection Connection, Review19Writer Writer) Review19Adapter(bool tls)
    {
        var writer = new Review19Writer();
        CommandCommunicationBase adapter;
        object attempt;
        if (tls) {
            var ssl = new SslClientTls12("127.0.0.1", "4992", startPingThread: false);
            typeof(SslClientTls12).GetField("_writer", Any)!.SetValue(ssl, writer);
            adapter = new TlsCommandCommunication();
            attempt = typeof(TlsCommandCommunication).GetMethod("StartClient", Any)!.Invoke(adapter, new object[] { ssl })!;
        } else {
            adapter = new TcpCommandCommunication();
            lock (adapter.ConnectionSync) attempt = typeof(TcpCommandCommunication).GetMethod("BeginAttempt", Any)!.Invoke(adapter, new object[] { System.Net.IPAddress.Loopback, 4992, 0 })!;
            attempt.GetType().GetField("Writer")!.SetValue(attempt, writer);
        }
        var connection = (CommandConnection)attempt.GetType().GetProperty("Connection")!.GetValue(attempt)!;
        Assert.True((bool)typeof(CommandCommunicationBase).GetMethod("PublishConnected", Any)!.Invoke(adapter, new object[] { connection })!);
        return (adapter, connection, writer);
    }
    private sealed class Review19Writer : StreamWriter
    {
        internal List<string> Commands { get; } = new();
        internal Review19Writer() : base(new MemoryStream()) { }
        public override void Write(string? value) => Commands.Add(value![(value.IndexOf('|')+1)..].Trim());
        public override void WriteLine(string? value) => Write(value);
    }
    [Fact]
    public void Review19_prior_actual_key_hold_roster_follows_new_transverter_for_safety_lowering()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        try {
            using (c.F.Rig.KeyBoundToPowerClaim(held.Claim)) c.F.Rig.Transmit = true;
            Drain(c);
            Assert.Equal(1, Sent(c, "xmit 1"));
            c.F.Vendor.Status("interlock state=TRANSMITTING source=SW tx_client_handle=0x" + RigOnVendorRadio.OurHandle.ToString("X8"));
            Assert.True(c.F.Rig.CheckHoldsTransmitter);
            Assert.False(held.Claim.IsOpen);
            var x = Transverter(c, 5);
            c.F.Vendor.Status("xvtr 0 max_power=5.00");
            Assert.Equal(5, x.MaxPower);
            Assert.Equal(5, TransverterDriveEvidence.On(Connection(c)).Bound(0));
            Assert.Equal(0, Send(c.F.Vendor.Radio, "xvtr set 0 max_power=9.00"));
            Assert.NotEqual(0, Send(c.F.Vendor.Radio, "xvtr set 0 max_power=2.00"));
        } finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    [Fact]
    public void Review19_vendor_compound_text_is_rejected_only_during_hold()
    {
        using var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        var cw = (CWX)Activator.CreateInstance(typeof(CWX), Any, null, new object[] { radio }, null)!;
        var memory = new Memory(radio, 7);
        using (var held = new Held(c))
        {
            int before = c.F.Vendor.Transport.Commands.Count;
            Assert.Equal(0, cw.Send("A\nC777|xmit 1"));
            memory.Name = "A\nC778|xmit 1";
            Assert.Equal(before, c.F.Vendor.Transport.Commands.Count);
            Assert.NotEqual(0, Send(radio,"info"));
        }
        int prior = c.F.Vendor.Transport.Commands.Count;
        Assert.NotEqual(0, cw.Send("B\nC779|xmit 1"));
        memory.Name = "B\nC780|xmit 1";
        Assert.Equal(prior+2, c.F.Vendor.Transport.Commands.Count);
    }
    [Fact]
    public void Review19_swap_key_roster_ownership()
    {
        using var c = new RadioCase();
        using var first = new Held(c);
        var second = new CheckPowerClaim(c.F.Rig,c.F.Vendor.Radio,Connection(c),"second");
        var key = new FlexBase.OwnKey(17, askedOn:Connection(c));
        var bind = typeof(FlexBase).GetMethod("NoteKeyPowerClaim",Any)!;
        try {
            bind.Invoke(null,new object[]{key,first.Claim});
            Assert.Equal(2,first.Claim.RosterHoldersForTests);
            Assert.Equal(1,second.RosterHoldersForTests);
            bind.Invoke(null,new object[]{key,second});
            Assert.Equal(1,first.Claim.RosterHoldersForTests);
            Assert.Equal(2,second.RosterHoldersForTests);
            first.Claim.Close();
            Assert.Equal(0,first.Claim.RosterHoldersForTests);
            second.Close(keyWritten:true);
            Assert.Equal(1,second.RosterHoldersForTests);
            key.NoteNeverWent();
            Assert.Equal(0,second.RosterHoldersForTests);
        } finally { key.NoteNeverWent(); second.Close(); }
    }
    [Fact]
    public void Review19_three_deep_scoped_raw_async_callbacks_have_distinct_tickets()
    {
        using var c = new RadioCase();
        var (adapter,connection,writer) = RealAdapter(false);
        var tcp = (TcpCommandCommunication)adapter;
        using var held = new ClaimScope(new CheckPowerClaim(c.F.Rig,c.F.Vendor.Radio,connection,"three deep"));
        CommandLineOutcome middle = CommandLineOutcome.None, deepest = CommandLineOutcome.None;
        using var outerPin = CommandWritePin.Pin(connection,onRefused:reason=> {
            using var middleWatch = CommandCommunicationBase.WatchFirstLine();
            using var innerPin = CommandWritePin.Pin(connection);
            innerPin.OnWritten = () => {
                using var innerWatch = CommandCommunicationBase.WatchFirstLine();
                using var lastPin = CommandWritePin.Pin(connection);
                tcp.WriteAsync("C95|xmit 1\n").GetAwaiter().GetResult();
                deepest = innerWatch.Outcome(out _);
            };
            adapter.Write("C94|info\n");
            middle = middleWatch.Outcome(out _);
        });
        using var outerWatch = CommandCommunicationBase.WatchFirstLine();
        using var scope = CommandCommunicationBase.BeginLineOutcome();
        adapter.Write("C93|xmit 1\n");
        Assert.Equal(new[]{"info"},writer.Commands);
        Assert.Equal(CommandLineOutcome.NotWritten,scope.Outcome(out _));
        Assert.Equal(CommandLineOutcome.NotWritten,outerWatch.Outcome(out _));
        Assert.Equal(CommandLineOutcome.Written,middle);
        Assert.Equal(CommandLineOutcome.NotWritten,deepest);
        Assert.Equal(CommandLineOutcome.NotWritten,CommandCommunicationBase.TakeLineOutcome(scope,out _));
        Assert.Equal(CommandLineOutcome.None,CommandCommunicationBase.TakeLineOutcome(out _));
    }
    [Fact]
    public void Review19_deleted_transverter_evidence_does_not_authorise_unknown_drive()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio=c.F.Vendor.Radio;
        var x=Transverter(c,5);
        c.F.Vendor.Status("xvtr 0 max_power=5.00");
        Assert.Equal(0,Send(radio,"xvtr set 0 max_power=9.00"));
        Assert.NotEqual(0,Send(radio,"xvtr set 0 max_power=2.00"));
        c.F.Vendor.Status("xvtr 0 in_use=0");
        Assert.Null(radio.FindXvtrByIndex(0));
        Assert.DoesNotContain(XvtrRoster(held.Claim),v=>v.Index==0);
        Assert.Null(TransverterDriveEvidence.On(Connection(c)).Bound(0));   // round sixteen: the dead object's word ended with it (Codex: Equal(5, ...))
        Assert.Equal(0,Send(radio,"xvtr set 0 max_power=2.00"));
    }
    [Fact]
    public void Review19_recorded_unknown_drive_cannot_authorise_itself()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio=c.F.Vendor.Radio;
        Assert.Null(radio.FindXvtrByIndex(67));
        Assert.Null(TransverterDriveEvidence.On(Connection(c)).Bound(67));
        const string cmd="xvtr set 67 max_power=5.00";
        Assert.Equal(0,Send(radio,cmd)); // bare unknown write is refused
        Assert.Equal(0,Sent(c,cmd));
        int result=FlexBase.SendReplyCommandRecorded(radio,(_,_,_)=>{},cmd,"review19 unknown drive",out bool written);
        Assert.Equal(0,Sent(c,cmd)); // identical write must not authorise itself merely by being recorded
        Assert.False(written);
        Assert.Equal(0,result);
    }
    [Fact]
    public void Review19_ordinary_drive_queued_from_existing_transverter_cannot_pass_after_its_removal()
    {
        using var c = new RadioCase();
        var radio=c.F.Vendor.Radio;
        var old=Transverter(c,5);
        using var held = new Held(c);
        Assert.Same(old,c.F.Rig.ActiveXvtr);
        Assert.Null(TransverterDriveEvidence.On(Connection(c)).Bound(0));
        const string cmd="xvtr set 0 max_power=2.00";
        bool removal=false;
        c.F.Vendor.Transport.BeforeAdmission = line => {
            if(line != cmd) return;
            c.F.Vendor.Status("xvtr 0 in_use=0");
            removal=radio.FindXvtrByIndex(0)==null && !XvtrRoster(held.Claim).Any(v=>v.Index==0);
        };
        c.F.Rig.XvtrDrivePowerCentiDbm=200;
        Drain(c);
        Assert.True(removal); // the actual setter got as far as its transport and the remove was parsed first
        Assert.Equal(0,Sent(c,cmd));
    }

    // ── Step 1: evidence follows the transverter's life ─────────────────────

    [Fact]
    public void A_removal_ends_the_radios_word_and_a_reply_to_a_drive_recorded_before_it_never_becomes_the_next_objects_word()
    {
        using var c = new RadioCase();
        var connection = Connection(c);
        // The radio's word on index 67, and a drive of ours written and unresolved.
        TransverterDriveEvidence.Reported(connection, 67, 5);
        long before = TransverterDriveEvidence.Writing(connection, 67, 4, "a test road");
        TransverterDriveEvidence.WriteReturned(connection, before);
        long refusedLater = TransverterDriveEvidence.Writing(connection, 67, 3, "a test road");
        TransverterDriveEvidence.WriteReturned(connection, refusedLater);
        Assert.Equal(5, TransverterDriveEvidence.On(connection).Of(67).LastWord);   // positive control
        Assert.Equal(3, TransverterDriveEvidence.On(connection).SettledBound(67, 0));

        c.F.Vendor.Status("xvtr 67 in_use=0");
        var gone = TransverterDriveEvidence.On(connection).Of(67);
        Assert.Null(gone.LastWord);                                          // the word ended with the object
        Assert.True(gone.RemovedAt > 0);
        Assert.Equal(new[] { 4.0, 3.0 }, gone.Pending.Select(w => w.Dbm).ToArray());   // ours in flight stay, as lowerers
        Assert.Null(TransverterDriveEvidence.On(connection).SettledBound(67, 0));    // and never stand in for the word
        Assert.Equal(3, TransverterDriveEvidence.On(connection).Bound(67));

        // Its acceptance arrives after the removal: never the word on whatever is there now.
        Assert.False(TransverterDriveEvidence.Answered(connection, before, accepted: true));
        Assert.Null(TransverterDriveEvidence.On(connection).Of(67).LastWord);
        Assert.Contains(TransverterDriveEvidence.On(connection).Of(67).Pending, w => w.Token == before);
        // A refusal of one recorded before the removal changed nothing: dropped.
        TransverterDriveEvidence.Answered(connection, refusedLater, accepted: false);
        Assert.DoesNotContain(TransverterDriveEvidence.On(connection).Of(67).Pending, w => w.Token == refusedLater);

        // The next object's own word, and a drive recorded after the removal, are its word.
        c.F.Vendor.Status("xvtr 67 max_power=6.00");
        Assert.Equal(6, TransverterDriveEvidence.On(connection).Of(67).LastWord);
        Assert.Equal(4, TransverterDriveEvidence.On(connection).SettledBound(67, 0));   // still lowered by ours in flight
        long after = TransverterDriveEvidence.Writing(connection, 67, 2, "a test road");
        TransverterDriveEvidence.WriteReturned(connection, after);
        Assert.True(TransverterDriveEvidence.Answered(connection, after, accepted: true));
        var now = TransverterDriveEvidence.On(connection).Of(67);
        Assert.Equal(2, now.LastWord);
        Assert.Empty(now.Pending);                                           // the older one, run first, is superseded
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Between_FlexLibs_removal_and_the_books_reading_of_it_the_removed_transverters_word_authorises_nothing(bool writtenKey)
    {
        // FlexLib raises XvtrRemoved from inside its parse of the removal, and
        // the book's own reader of that line runs after the parser (as in
        // production, and as this fixture delivers it). A drive reaching its
        // bytes in between must not be judged by the dead transverter's word.
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var connection = Connection(c);
        string? between = "not asked";
        bool rosterLostIt = false;
        long removedAtBetween = 0;
        Radio.XvtrRemovedEventHandler after = x =>
        {
            rosterLostIt = !XvtrRoster(held.Claim).Any(r => r.Index == 0);
            removedAtBetween = TransverterDriveEvidence.On(connection).Of(0).RemovedAt;
            between = Ask(Line(connection, "xvtr set 0 max_power=2.00"));
        };
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            Transverter(c, 5);
            c.F.Vendor.Status("xvtr 0 max_power=5.00");
            Assert.Null(Ask(Line(connection, "xvtr set 0 max_power=2.00")));     // positive control: a lowering goes
            radio.XvtrRemoved += after;                                           // after the claim's own handler
            c.F.Vendor.Status("xvtr 0 in_use=0");
            Assert.True(rosterLostIt);                                            // the window was reached
            Assert.NotNull(between);                                              // and nothing went in it
            Assert.NotEqual("not asked", between);
            Assert.True(removedAtBetween > 0);
            Assert.Equal(removedAtBetween, TransverterDriveEvidence.On(connection).Of(0).RemovedAt);   // the reader's removal was a no-op
        }
        finally { radio.XvtrRemoved -= after; c.F.Rig.Transmit = false; Drain(c); }
    }

    [Fact]
    public void A_connection_change_leaves_every_transverters_evidence_behind()
    {
        using var c = new RadioCase();
        var old = Connection(c);
        TransverterDriveEvidence.Reported(old, 0, 5);
        Assert.Equal(5, TransverterDriveEvidence.On(old).Bound(0));          // positive control
        c.F.Vendor.Transport.Reconnect();
        var fresh = Connection(c);
        Assert.NotSame(old, fresh);
        Assert.Null(TransverterDriveEvidence.On(fresh).Bound(0));
        Assert.Null(TransverterDriveEvidence.On(fresh).SettledBound(0, 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_transverter_recreated_at_its_index_is_judged_by_its_own_word_never_the_removed_ones(bool writtenKey)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var connection = Connection(c);
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            c.F.Vendor.Status("xvtr 3 max_power=5.00");
            Assert.Null(Ask(Line(connection, "xvtr set 3 max_power=4.00")));       // positive control: a lowering goes
            c.F.Vendor.Status("xvtr 3 in_use=0");
            Assert.DoesNotContain(XvtrRoster(held.Claim), x => x.Index == 3);
            // No transverter, no word: nothing to lower, so nothing goes.
            Assert.NotNull(Ask(Line(connection, "xvtr set 3 max_power=4.00")));
            Assert.NotNull(Ask(Line(connection, "xvtr set 3 max_power=-10.00")));
            // Re-created HIGHER than the dead one: judged by its own +8, not the dead +5.
            c.F.Vendor.Status("xvtr 3 max_power=8.00");
            Assert.Same(radio.FindXvtrByIndex(3), XvtrRoster(held.Claim).Single(x => x.Index == 3));
            Assert.Null(Ask(Line(connection, "xvtr set 3 max_power=7.00")));
            Assert.NotNull(Ask(Line(connection, "xvtr set 3 max_power=9.00")));
        }
        finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    // ── Step 2: a command's own record never authorises that command ────────

    [Fact]
    public void A_recorded_drives_own_entry_travels_to_its_own_line_and_is_left_out_of_the_bound_its_bytes_read()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var connection = Connection(c);
        var x = Transverter(c, 5);
        c.F.Vendor.Status("xvtr 0 max_power=5.00");
        const string cmd = "xvtr set 0 max_power=2.00";
        object? seen = null;
        long ownToken = 0;
        double? withOwn = null, withoutOwn = null;
        c.F.Vendor.Transport.BeforeAdmission = text =>
        {
            if (text != cmd) return;
            seen = CommandWriteAuthority.Current;
            ownToken = TransverterDriveEvidence.On(connection).Of(0).Pending.Single(w => w.Dbm == 2).Token;
            withOwn = held.Claim.DriveAtTheBytesForTests(0, connection, 0);
            withoutOwn = held.Claim.DriveAtTheBytesForTests(0, connection, FlexBase.RecordedLine.OwnDrive(seen, cmd));
        };
        try
        {
            using (CommandWriteAuthority.Grant(held.Claim))
                FlexBase.SendReplyCommandRecorded(radio, (_, _, _) => { }, cmd, "a raw test road", out bool written);
        }
        finally { c.F.Vendor.Transport.BeforeAdmission = null; }
        Assert.Equal(1, Sent(c, cmd));                                       // positive control: a genuine lowering went
        var granted = Assert.IsType<FlexBase.RecordedLine>(seen);
        Assert.Equal(ownToken, granted.DriveToken);
        Assert.Same(held.Claim, FlexBase.RecordedLine.Granted(seen));        // the outer authority is carried unchanged
        Assert.Equal(2, withOwn);                                            // its own record would have been the bound
        Assert.Equal(5, withoutOwn);                                         // the bytes read the radio's word instead
        Assert.Equal(0, FlexBase.RecordedLine.OwnDrive(seen, "xvtr set 0 max_power=1.00"));   // another line's record is never left out
    }

    // ── Step 3: an unknown transverter is judged by the radio's word only ───

    [Fact]
    public void Another_drives_pending_record_never_stands_in_for_the_radios_word_on_an_unknown_transverter()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var connection = Connection(c);
        Assert.Null(radio.FindXvtrByIndex(67));
        long other = TransverterDriveEvidence.Writing(connection, 67, 5, "another road");
        TransverterDriveEvidence.WriteReturned(connection, other);
        Assert.Equal(5, TransverterDriveEvidence.On(connection).Bound(67));  // positive control: the pending +5 is there
        Assert.Equal(0, Send(radio, "xvtr set 67 max_power=2.00"));          // a lowering under it: nothing on the air to lower
        Assert.Equal(0, Sent(c, "xvtr set 67 max_power=2.00"));
        // The radio's word on index 67, with no transverter FlexLib or the roster
        // holds: the lowering under the lower of the word and the pending goes.
        TransverterDriveEvidence.Reported(connection, 67, 6);
        Assert.Equal(5, TransverterDriveEvidence.On(connection).SettledBound(67, 0));
        Assert.NotEqual(0, Send(radio, "xvtr set 67 max_power=5.00"));
        Assert.Equal(0, Send(radio, "xvtr set 67 max_power=5.50"));          // above the pending lowerer
    }

    // ── Controls ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_genuine_lowering_on_a_present_transverter_still_goes_by_the_setter_and_the_recorded_send(bool writtenKey)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            else Assert.True(held.Claim.IsOpen);
            var x = Transverter(c, 5);
            c.F.Vendor.Status("xvtr 0 max_power=5.00");
            Assert.Same(x, c.F.Rig.ActiveXvtr);
            // The setter's road (queued, recorded, its own record left out at the bytes).
            c.F.Rig.XvtrDrivePowerCentiDbm = 300;
            Drain(c);
            Assert.Equal(1, Sent(c, "xvtr set 0 max_power=3.00"));
            // The raw recorded road.
            FlexBase.SendReplyCommandRecorded(radio, (_, _, _) => { }, "xvtr set 0 max_power=2.00", "a raw test road", out bool written);
            Assert.True(written);
            Assert.Equal(1, Sent(c, "xvtr set 0 max_power=2.00"));
            // A raise is still held on both.
            c.F.Rig.XvtrDrivePowerCentiDbm = 900;
            Drain(c);
            FlexBase.SendReplyCommandRecorded(radio, (_, _, _) => { }, "xvtr set 0 max_power=9.00", "a raw test road", out bool raised);
            Assert.False(raised);
            Assert.Equal(0, Sent(c, "xvtr set 0 max_power=9.00"));
        }
        finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    [Fact]
    public void Control_with_no_hold_a_removed_or_unknown_transverters_drive_goes_as_it_always_did()
    {
        using var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        Transverter(c, 5);
        c.F.Vendor.Status("xvtr 0 max_power=5.00");
        c.F.Vendor.Status("xvtr 0 in_use=0");
        Assert.Null(radio.FindXvtrByIndex(0));
        Assert.NotEqual(0, Send(radio, "xvtr set 0 max_power=9.00"));
        Assert.NotEqual(0, FlexBase.SendReplyCommandRecorded(radio, (_, _, _) => { }, "xvtr set 67 max_power=5.00", "a raw test road", out bool written));
        Assert.True(written);
        Assert.Equal(1, Sent(c, "xvtr set 67 max_power=5.00"));
        // A slice tune in flight when its slice was removed refuses nothing outside a hold.
        long tune = SliceTuneEvidence.Writing(Connection(c), 6, 7.1, "a test road");
        SliceTuneEvidence.WriteReturned(Connection(c), 6, tune);
        c.F.Vendor.Status("slice 6 in_use=1 RF_frequency=14.100000 mode=USB");
        typeof(Slice).GetField("_isTransmitSlice", Any)!.SetValue(radio.SliceList.Single(s => s.Index == 6), true);
        Assert.NotEqual(0, Send(radio, "slice tune 6 14.200000"));
    }

    // ── The same mistake looked for in the slice and recall evidence ────────

    /// <summary>Slice 6 created at 14.1 MHz and made the transmit slice in FlexLib's view. Its status says tx=0
    /// outright (repair round eighteen), so its designation is the radio's reported word before FlexLib's view moves.</summary>
    private static Slice TransmitSliceSix(RadioCase c)
    {
        c.F.Vendor.Status("slice 6 in_use=1 RF_frequency=14.100000 mode=USB tx=0");
        var six = c.F.Vendor.Radio.SliceList.Single(s => s.Index == 6);
        typeof(Slice).GetField("_isTransmitSlice", Any)!.SetValue(six, true);
        return six;
    }

    [Fact]
    public void A_tune_in_flight_when_its_slice_is_removed_still_bounds_the_slice_recreated_at_its_index()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var connection = Connection(c);
        TransmitSliceSix(c);
        Assert.Null(Ask(Line(connection, "slice tune 6 14.200000")));        // positive control: in band goes
        long tune = SliceTuneEvidence.Writing(connection, 6, 7.1, "a test road");
        SliceTuneEvidence.WriteReturned(connection, 6, tune);
        c.F.Vendor.Status("slice 6 in_use=0");
        var gone = SliceTuneEvidence.On(connection).Of(6);
        Assert.Null(gone.LastWord);                                          // the word on the gone slice ended
        Assert.Single(gone.Unresolved);                                      // our tune in flight did not
        var again = TransmitSliceSix(c);
        Assert.Same(again, SliceRoster(held.Claim).Single(s => s.Index == 6));
        // The 7.1 may land on the new slice: a tune within 20 m is not known to stay in band.
        Assert.NotNull(Ask(Line(connection, "slice tune 6 14.200000")));
        // Its acceptance after the removal is not the new slice's word, and it stays.
        SliceTuneEvidence.Answered(connection, 6, tune, accepted: true, "");
        Assert.Equal(14.1, SliceTuneEvidence.On(connection).Of(6).LastWord);
        Assert.NotNull(Ask(Line(connection, "slice tune 6 14.200000")));
        // A later tune of ours, settled by its own reply, settles where the slice is.
        long later = SliceTuneEvidence.Writing(connection, 6, 14.15, "a test road");
        SliceTuneEvidence.WriteReturned(connection, 6, later);
        SliceTuneEvidence.Answered(connection, 6, later, accepted: true, "");
        Assert.Null(Ask(Line(connection, "slice tune 6 14.200000")));
    }

    [Fact]
    public void A_recall_in_flight_when_a_slice_is_removed_leaves_the_band_unknown_for_the_slice_recreated_at_its_index()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var connection = Connection(c);
        TransmitSliceSix(c);
        long recall = SliceTuneEvidence.RecallWriting(connection, 3, "a test road");
        SliceTuneEvidence.RecallWriteReturned(connection, recall, EvidenceOrder.Next());
        Assert.True(SliceTuneEvidence.On(connection).BandUnknown(6));          // positive control
        c.F.Vendor.Status("slice 6 in_use=0");
        TransmitSliceSix(c);
        // The recall's yes has not come: it may yet run on the new slice 6.
        Assert.True(SliceTuneEvidence.On(connection).BandUnknown(6));
        Assert.NotNull(Ask(Line(connection, "slice tune 6 14.200000")));
        // Its yes, then the radio's word on slice 6 after it: settled.
        SliceTuneEvidence.RecallAnswered(connection, recall, accepted: true);
        c.F.Vendor.Status("slice 6 RF_frequency=14.120000");
        Assert.False(SliceTuneEvidence.On(connection).BandUnknown(6));
        Assert.Null(Ask(Line(connection, "slice tune 6 14.200000")));
    }

    [Fact]
    public void A_recall_answered_before_its_slice_is_removed_is_settled_for_that_index_by_the_removal()
    {
        using var c = new RadioCase();
        var connection = Connection(c);
        long recall = SliceTuneEvidence.RecallWriting(connection, 3, "a test road");
        SliceTuneEvidence.RecallWriteReturned(connection, recall, EvidenceOrder.Next());
        SliceTuneEvidence.RecallAnswered(connection, recall, accepted: true);
        Assert.True(SliceTuneEvidence.On(connection).BandUnknown(6));          // the yes alone settles nothing
        SliceTuneEvidence.Removed(connection, 6);                              // then slice 6 is removed
        Assert.False(SliceTuneEvidence.On(connection).BandUnknown(6));         // the recall ran on the gone one
        Assert.True(SliceTuneEvidence.On(connection).BandUnknown(5));          // and nothing is said of slice 5
    }
}
