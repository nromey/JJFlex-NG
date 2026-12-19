using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using Radios.Tests.StationConnect;
using Xunit;
using Xunit.Abstractions;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// The one admission at the bytes (#1444, repair round fourteen, S4 Route A,
/// ruled by Noel 2026-12-18: "yes A, and it wouldn't be the only time we've
/// fixed flexlib"; MIGRATION.md item 35). Every command line FlexLib writes is
/// asked one question under the adapter's write gate, immediately before its
/// writer, and an Audio Check's hold answers it from published snapshots.
/// </summary>
/// <remarks>
/// One test or more per condition of the brief: (1) never an OFF, (2) never a
/// wait, (3) the sender is told, (4) the optimistic setters learn the outcome,
/// (6) fail closed only where safe, (7) the keepalive and the disconnect byte
/// are left alone. Condition 5 (the app's bookkeeping) is in JJFlexWpf.Tests'
/// <c>CheckPowerAcceptedBeforeKeyTests.LineHold.cs</c>. On the in-memory 8600
/// (<see cref="RadioCase"/>) and on the REAL TCP adapter with an in-memory
/// writer; no socket, no radio, nothing keys.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed partial class CommandLineHoldTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private readonly RadioConfigStaticsScope _scope = new(nameof(CommandLineHoldTests));
    private readonly ITestOutputHelper _out;
    public CommandLineHoldTests(ITestOutputHelper output) => _out = output;
    public void Dispose()
    {
        FlexBase.ReinstallCommandLineHoldForTests();
        _scope.Dispose();
    }

    private static void Drain(RadioCase c)
    {
        while (c.F.Rig.q.Count > 0) c.F.Rig.RunQueuedItem(c.F.Rig.q.Dequeue());
    }

    /// <summary>FlexLib's own <c>Radio.SendCommand(string)</c> (internal): its sequence number, 0 when not sent.</summary>
    private static int Send(Radio radio, string command) =>
        (int)typeof(Radio).GetMethod("SendCommand", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(string) }, null)!
            .Invoke(radio, new object[] { command })!;

    private static int Sent(RadioCase c, string command) => c.F.Vendor.Transport.Commands.Count(x => x == command);

    /// <summary>A check's claim holding transmit 10 and tune 10, its own writes, open until disposed.</summary>
    private sealed class Held : IDisposable
    {
        internal readonly CheckPowerClaim Claim;
        internal Held(RadioCase c)
        {
            Claim = new CheckPowerClaim(c.F.Rig, c.F.Vendor.Radio, c.F.Vendor.Radio.CurrentCommandConnection, "line hold test");
            Claim.BeginOwnWrites();
            try
            {
                c.F.Rig.XmitPower = 10;
                c.F.Rig.TunePower = 10;
            }
            finally { Claim.EndOwnWrites(); }
            Drain(c);
            Assert.Equal(1, Sent(c, "transmit set rfpower=10"));         // positive control: the check's own writes went
            Assert.Equal(1, Sent(c, "transmit set tunepower=10"));
            Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());           // and the hold stands
        }
        public void Dispose() => Claim.Close();
    }

    /// <summary>A line as the adapter builds it before the gate.</summary>
    private static CommandLine Line(CommandConnection? connection, string command, object? authority = null,
        bool urgent = false, bool unkey = false, int? senderThread = null) =>
        (CommandLine)Activator.CreateInstance(typeof(CommandLine), BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object?[] { connection, "C77|" + command + "\n", authority, urgent, unkey, senderThread ?? Environment.CurrentManagedThreadId }, null)!;

    private static CommandConnection Connection(RadioCase c) => c.F.Vendor.Radio.CurrentCommandConnection!;

    private static string? Ask(in CommandLine line) => FlexBase.CommandLineHoldRefusal(in line);

    private static void Within(int ms, Action body, string what)
    {
        var task = Task.Run(body);
        if (!task.Wait(ms)) throw new Xunit.Sdk.XunitException("timed out: " + what + " did not return within " + ms + " ms");
        task.GetAwaiter().GetResult();
    }

    private static Xvtr Transverter(RadioCase c, double dbm)
    {
        var x = new Xvtr(c.F.Vendor.Radio);
        typeof(Xvtr).GetField("_index", Any)!.SetValue(x, 0);
        typeof(Xvtr).GetField("_maxPower", Any)!.SetValue(x, dbm);
        typeof(Radio).GetMethod("AddXvtr", Any)!.Invoke(c.F.Vendor.Radio, new object[] { x });
        var mine = (List<Xvtr>)typeof(FlexBase).GetField("myXvtrs", Any)!.GetValue(c.F.Rig)!;
        lock (mine) mine.Add(x);
        Assert.Same(x, c.F.Vendor.Radio.FindXvtrByIndex(0));
        return x;
    }

    // ── Condition 1: never an OFF ───────────────────────────────────────────

    [Theory]
    [InlineData("xmit 0")]
    [InlineData("xmit off")]
    [InlineData("transmit tune 0")]
    [InlineData("transmit tune=0")]
    [InlineData("atu bypass")]
    [InlineData("cw key 0")]
    [InlineData("cw ptt 0")]
    [InlineData("cwx clear")]
    [InlineData("transmit set rfpower=0")]
    [InlineData("transmit set tunepower=0")]
    public void Every_stop_and_every_lowering_goes_while_a_claim_holds(string command)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        Assert.NotNull(Ask(Line(Connection(c), "transmit set rfpower=50")));   // positive control: a raise is refused here
        Assert.Null(Ask(Line(Connection(c), command)));
        int before = Sent(c, command);
        Send(c.F.Vendor.Radio, command);
        Assert.Equal(before + 1, Sent(c, command));
    }

    [Fact]
    public void A_forced_OFF_of_Mox_and_of_tune_goes_while_a_claim_holds()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        Assert.True(c.F.Vendor.Radio.SendMoxOff());
        Assert.True(c.F.Vendor.Radio.SendTuneOff());
        Assert.Equal(1, Sent(c, "xmit 0"));
        Assert.Equal(1, Sent(c, "transmit tune 0"));
    }

    [Fact]
    public void An_admission_that_throws_never_stops_an_OFF_and_refuses_a_held_raise()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var mine = Connection(c);
        var real = CommandCommunicationBase.LineAdmission!;
        Assert.NotNull(real);                                            // positive control: the app's admission is installed
        CommandCommunicationBase.LineAdmission = (in CommandLine l) =>
            ReferenceEquals(l.Connection, mine) ? throw new InvalidOperationException("test throw") : real(in l);
        try
        {
            Send(c.F.Vendor.Radio, "xmit 0");
            Send(c.F.Vendor.Radio, "transmit tune 0");
            Assert.True(c.F.Vendor.Radio.SendMoxOff());                 // urgent
            Send(c.F.Vendor.Radio, "transmit set rfpower=50");
            Send(c.F.Vendor.Radio, "slice set 1 nr=1");           // fail closed while something may hold
            Assert.Equal(2, Sent(c, "xmit 0"));
            Assert.Equal(1, Sent(c, "transmit tune 0"));
            Assert.Equal(0, Sent(c, "transmit set rfpower=50"));
            Assert.Equal(0, Sent(c, "slice set 1 nr=1"));
        }
        finally { CommandCommunicationBase.LineAdmission = real; }
    }

    // ── Condition 2: never a wait ───────────────────────────────────────────

    [Fact]
    public void The_fast_path_allocates_nothing_and_returns_at_once()
    {
        using var c = new RadioCase();
        FlexBase.InstallCommandLineHold();                               // as the first claim installs it
        var line = Line(Connection(c), "transmit set rfpower=50");
        var none = Array.Empty<CheckPowerClaim>();
        var noKeys = Array.Empty<KeyValuePair<FlexBase.OwnKey, CheckPowerClaim>>();
        // The fast path itself, on empty snapshots: deterministic whatever other
        // classes running alongside hold at this moment.
        for (int i = 0; i < 1000; i++) FlexBase.CommandLineHoldRefusalFrom(none, noKeys, in line);
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++) Assert.Null(FlexBase.CommandLineHoldRefusalFrom(none, noKeys, in line));
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - bytes);
        const int n = 1_000_000;
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < n; i++) FlexBase.CommandLineHoldRefusalFrom(none, noKeys, in line);
        sw.Stop();
        double ns = sw.Elapsed.TotalMilliseconds * 1e6 / n;
        Assert.True(ns < 1000, "the fast path took " + ns + " ns a call");
        _out.WriteLine("fast path on empty snapshots: " + ns.ToString("0.0") + " ns per call, 0 bytes over 10,000 calls");

        // And the installed question end to end, when an instant comes with no
        // claim anywhere (other classes may hold one; then this part is skipped).
        var claims = typeof(FlexBase).GetField("s_lineClaims", Any)!;
        var keys = typeof(FlexBase).GetField("s_lineKeys", Any)!;
        bool Quiet() => ((Array)claims.GetValue(null)!).Length == 0 && ((Array)keys.GetValue(null)!).Length == 0;
        var admission = CommandCommunicationBase.LineAdmission!;
        Assert.NotNull(admission);
        for (int attempt = 0; attempt < 50; attempt++)
        {
            if (!Quiet()) { Thread.Sleep(20); continue; }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10_000; i++) admission(in line);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            var sw2 = Stopwatch.StartNew();
            for (int i = 0; i < n; i++) admission(in line);
            sw2.Stop();
            if (!Quiet()) continue;
            Assert.Equal(0, allocated);
            _out.WriteLine("installed question with nothing held: " + (sw2.Elapsed.TotalMilliseconds * 1e6 / n).ToString("0.0") + " ns per call");
            return;
        }
        _out.WriteLine("installed question not measured: claims were open throughout");
    }

    [Fact]
    public void The_held_path_answers_while_every_lock_it_must_not_take_is_held_elsewhere()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5);
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var locks = new List<object>
        {
            typeof(CheckPowerClaim).GetField("s_live", Any)!.GetValue(null)!,
            typeof(CheckPowerClaim).GetField("_gate", Any)!.GetValue(held.Claim)!,
            typeof(Radio).GetField("_slices", Any)!.GetValue(radio)!,
            typeof(Radio).GetField("_xvtrs", Any)!.GetValue(radio)!,
            c.F.Vendor.Transport.ConnectionSync,
            typeof(FlexBase).GetField("s_lineKeysSync", Any)!.GetValue(null)!,
            typeof(Radio).GetField("_reportedCacheSync", Any)!.GetValue(radio)!,
        };
        using var taken = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            foreach (var l in locks) Monitor.Enter(l);
            taken.Set();
            release.Wait(10_000);
            for (int i = locks.Count - 1; i >= 0; i--) Monitor.Exit(locks[i]);
        }) { IsBackground = true };
        holder.Start();
        Assert.True(taken.Wait(5000));
        try
        {
            var connection = Connection(c);
            string? raise = null, start = null, drive = null, tune = null, ordinary = "unset", lower = "unset";
            var sw = Stopwatch.StartNew();
            Within(2000, () =>
            {
                raise = Ask(Line(connection, "transmit set rfpower=50"));
                start = Ask(Line(connection, "xmit 1"));
                drive = Ask(Line(connection, "xvtr set 0 max_power=9.00"));
                tune = Ask(Line(connection, "slice tune 1 7.100000"));
                ordinary = Ask(Line(connection, "slice set 1 nr=1"));
                lower = Ask(Line(connection, "xvtr set 0 max_power=2.00"));
            }, "the held path under every lock");
            sw.Stop();
            Assert.NotNull(raise);
            Assert.NotNull(start);
            Assert.NotNull(drive);
            Assert.NotNull(tune);
            Assert.Null(ordinary);
            Assert.Null(lower);
            _out.WriteLine("held path: six answers in " + sw.Elapsed.TotalMilliseconds.ToString("0.00") + " ms with every lock held elsewhere");
        }
        finally { release.Set(); holder.Join(5000); }
        GC.KeepAlive(x);
    }

    // ── Condition 3: the sender is told ─────────────────────────────────────

    [Fact]
    public void A_refused_reply_command_returns_zero_says_why_leaves_no_reply_entry_and_is_reported_once()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var table = (Hashtable)typeof(Radio).GetField("_replyTable", Any)!.GetValue(radio)!;
        var notSent = new List<string>();
        Action<Radio, string, string> watch = (r, command, why) => { if (ReferenceEquals(r, radio)) lock (notSent) notSent.Add(command); };
        Radio.CommandNotSent += watch;
        try
        {
            int entries;
            lock (table) entries = table.Count;
            bool called = false;
            int seq = radio.SendReplyCommand((_, _, _) => called = true, "transmit set rfpower=50", out string refused);
            Assert.Equal(0, seq);
            Assert.NotNull(refused);
            Assert.Contains("transmit power 50", refused);
            lock (table) Assert.Equal(entries, table.Count);
            Assert.False(called);
            Assert.Equal(0, Sent(c, "transmit set rfpower=50"));
            lock (notSent) Assert.Equal(new[] { "transmit set rfpower=50" }, notSent.Select(s => s.Trim()).ToArray());
            // Control: an ordinary reply command is written.
            seq = radio.SendReplyCommand((_, _, _) => { }, "slice set 1 nr=1", out refused);
            Assert.NotEqual(0, seq);
            Assert.Null(refused);
            Assert.Equal(1, Sent(c, "slice set 1 nr=1"));
        }
        finally { Radio.CommandNotSent -= watch; }
    }

    [Fact]
    public async Task A_refused_async_command_finishes_at_once_with_a_local_refusal_never_a_firmware_code()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var task = c.F.Vendor.Radio.SendCommandAsync("transmit set rfpower=50");
        Assert.True(task.IsCompleted, "the caller of a command that never went was left waiting");
        var ex = await Assert.ThrowsAsync<CommandNotSentException>(() => task);
        Assert.Equal("transmit set rfpower=50", ex.Command);
        Assert.Contains("transmit power 50", ex.Why);
        Assert.Equal(0, Sent(c, "transmit set rfpower=50"));
    }

    [Fact]
    public void The_SendCommand_answer_is_zero_and_no_bytes_are_counted_for_a_refused_line()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var count = typeof(Radio).GetField("_countTXCommand", Any)!;
        long before = (long)count.GetValue(radio)!;
        Assert.Equal(0, Send(radio, "transmit set rfpower=50"));
        Assert.Equal(before, (long)count.GetValue(radio)!);
        Assert.NotEqual(0, Send(radio, "slice set 1 nr=1"));        // control
        Assert.True((long)count.GetValue(radio)! > before);
    }

    [Fact]
    public void A_line_on_a_replaced_or_closed_connection_is_judged_by_that_connections_holders()
    {
        using var c = new RadioCase();
        var held = new Held(c);
        var old = Connection(c);
        Assert.NotNull(Ask(Line(old, "transmit set rfpower=50")));
        c.F.Vendor.Transport.Reconnect();
        var replaced = Connection(c);
        Assert.NotSame(old, replaced);
        Assert.NotNull(Ask(Line(old, "transmit set rfpower=50")));       // the claim still holds its own connection
        Assert.Null(Ask(Line(replaced, "transmit set rfpower=50")));     // and nothing else, as the hold always has
        Assert.Null(Ask(Line(null, "transmit set rfpower=50")));         // no attempt: nothing is written anyway
        held.Dispose();
        Assert.Null(Ask(Line(old, "transmit set rfpower=50")));          // a closed claim holds nothing
    }

    [Fact]
    public void On_the_real_TCP_adapter_a_held_raise_is_not_written_sync_or_async_and_ordinary_lines_are()
    {
        using var c = new RadioCase();
        var tcp = new TcpCommandCommunication();
        var begin = typeof(TcpCommandCommunication).GetMethod("BeginAttempt", Any)!;
        object attempt;
        lock (tcp.ConnectionSync) attempt = begin.Invoke(tcp, new object[] { System.Net.IPAddress.Loopback, 4992, 0 })!;
        var writer = new RecordingWriter();
        attempt.GetType().GetField("Writer")!.SetValue(attempt, writer);
        var connection = (CommandConnection)attempt.GetType().GetProperty("Connection")!.GetValue(attempt)!;
        Assert.True((bool)typeof(CommandCommunicationBase).GetMethod("PublishConnected", Any)!.Invoke(tcp, new object[] { connection })!);
        var claim = new CheckPowerClaim(c.F.Rig, c.F.Vendor.Radio, connection, "line hold on tcp");
        try
        {
            CommandCommunicationBase.BeginLineOutcome();
            tcp.Write("C10|transmit set rfpower=50\n");
            Assert.Equal(CommandLineOutcome.NotWritten, CommandCommunicationBase.TakeLineOutcome(out string? why));
            Assert.NotNull(why);
            // WriteAsync's line is built on this thread before its first await, so
            // its authority and urgency are the caller's; its outcome is noted on
            // whichever thread finishes it, and only the wire is asserted here.
            tcp.WriteAsync("C11|xmit 1\n").GetAwaiter().GetResult();
            CommandCommunicationBase.BeginLineOutcome();   // a line's outcome is its own sender's (repair round fifteen)
            tcp.Write("C12|slice set 1 nr=1\n");
            Assert.Equal(CommandLineOutcome.Written, CommandCommunicationBase.TakeLineOutcome(out _));
            tcp.WriteAsync("C13|xmit 0\n").GetAwaiter().GetResult();
            using (CommandWriteAuthority.Grant(claim))
                tcp.WriteAsync("C14|xmit 1\n").GetAwaiter().GetResult();       // the holder's own key
            Assert.Equal(new[] { "slice set 1 nr=1", "xmit 0", "xmit 1" }, writer.Commands);
        }
        finally { claim.Close(); }
    }

    private sealed class RecordingWriter : StreamWriter
    {
        private readonly List<string> _commands = new();
        public RecordingWriter() : base(new MemoryStream()) { AutoFlush = true; }
        public string[] Commands { get { lock (_commands) return _commands.ToArray(); } }
        public override void Write(string? value)
        {
            string line = value ?? "";
            lock (_commands) _commands.Add(line[(line.IndexOf('|') + 1)..].Trim());
        }
        public override Task WriteAsync(string? value) { Write(value); return Task.CompletedTask; }
    }

    // ── The check's own writes ──────────────────────────────────────────────

    [Fact]
    public void The_holders_own_key_and_own_writes_go_and_another_holders_authority_does_not_count()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var connection = Connection(c);
        Assert.Null(Ask(Line(connection, "xmit 1", authority: held.Claim)));
        Assert.Null(Ask(Line(connection, "transmit set rfpower=50", authority: held.Claim)));
        Assert.NotNull(Ask(Line(connection, "xmit 1")));
        Assert.NotNull(Ask(Line(connection, "xmit 1", authority: new object())));
        Assert.NotNull(Ask(Line(connection, "cwx send \"CQ\"")));
        Assert.NotNull(Ask(Line(connection, "cw key 1")));
        Assert.NotNull(Ask(Line(connection, "transmit tune 1")));
        Assert.NotNull(Ask(Line(connection, "atu start")));
        // While collecting, the collecting thread's own writes go by its thread, as at the setter.
        held.Claim.BeginOwnWrites();
        try { Assert.Null(Ask(Line(connection, "transmit set rfpower=50"))); }
        finally { held.Claim.EndOwnWrites(); }
        Assert.NotNull(Ask(Line(connection, "transmit set rfpower=50")));
    }

    [Fact]
    public void The_checks_queued_own_power_carries_its_claim_to_the_bytes()
    {
        using var c = new RadioCase();
        var claim = new CheckPowerClaim(c.F.Rig, c.F.Vendor.Radio, Connection(c), "queued own writes");
        try
        {
            claim.BeginOwnWrites();
            try { c.F.Rig.XmitPower = 40; c.F.Rig.TunePower = 30; }
            finally { claim.EndOwnWrites(); }
            Drain(c);                                                    // after EndOwnWrites: only the authority lets them pass
            Assert.Equal(1, Sent(c, "transmit set rfpower=40"));
            Assert.Equal(1, Sent(c, "transmit set tunepower=30"));
        }
        finally { claim.Close(); }
    }

    // ── Condition 4: the optimistic setters learn the outcome ───────────────

    [Fact]
    public void Refused_FlexLib_setters_put_back_their_own_value_and_announce_nothing()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5);
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        typeof(Radio).GetField("_profileTXSelection", Any)!.SetValue(radio, "Mine");
        var changed = new List<string>();
        PropertyChangedEventHandler note = (_, e) => { lock (changed) changed.Add(e.PropertyName ?? ""); };
        radio.PropertyChanged += note;
        x.PropertyChanged += note;
        c.Tx.PropertyChanged += note;
        try
        {
            radio.Mox = true;
            radio.TXTune = true;
            x.MaxPower = 9;
            radio.ProfileTXSelection = "Loud";
            c.Tx.Freq = 7.1;
            Assert.False(radio.Mox);
            Assert.False(radio.TXTune);
            Assert.Equal(5, x.MaxPower);
            Assert.Equal("Mine", radio.ProfileTXSelection);
            Assert.Equal(14.2, c.Tx.Freq, 6);
            Assert.DoesNotContain(c.F.Vendor.Transport.Commands, s => s is "xmit 1" or "transmit tune 1" or "xvtr set 0 max_power=9.00"
                || s.StartsWith("profile tx load", StringComparison.Ordinal) || s.StartsWith("slice tune 1 7.1", StringComparison.Ordinal));
            lock (changed)
                Assert.DoesNotContain(changed, p => p is "Mox" or "TXTune" or "MaxPower" or "ProfileTXSelection" or "Freq");
            // Control: the same setters write when nothing holds.
        }
        finally
        {
            radio.PropertyChanged -= note;
            x.PropertyChanged -= note;
            c.Tx.PropertyChanged -= note;
        }
    }

    [Fact]
    public void A_report_that_lands_while_the_refused_write_waits_is_kept_over_the_put_back()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var mine = Connection(c);
        var parse = typeof(Radio).GetMethod("ParseStatus", Any)!;
        var real = CommandCommunicationBase.LineAdmission!;
        CommandCommunicationBase.LineAdmission = (in CommandLine l) =>
        {
            if (ReferenceEquals(l.Connection, mine))
            {
                string command = l.Command.Trim();
                // The radio's genuine word arrives between the setter's cache and its refusal.
                if (command == "transmit tune 1") parse.Invoke(radio, new object[] { "S0|transmit tune=1" });
                if (command.StartsWith("slice tune 1 7.1", StringComparison.Ordinal)) parse.Invoke(radio, new object[] { "S0|slice 1 RF_frequency=14.250000" });
            }
            return real(in l);
        };
        try
        {
            Within(10_000, () =>
            {
                radio.TXTune = true;
                c.Tx.Freq = 7.1;
            }, "the setters with a report at their gate");
            Assert.True(radio.TXTune, "the put-back overwrote the radio's own later report of tune on");
            Assert.Equal(14.25, c.Tx.Freq, 6);
            Assert.Equal(0, Sent(c, "transmit tune 1"));
        }
        finally { CommandCommunicationBase.LineAdmission = real; }
    }

    [Fact]
    public void A_drive_raise_and_a_band_change_waiting_at_the_gate_while_a_claim_opens_are_judged_against_the_radios_values()
    {
        // FlexLib's own setters cache only after the line is written (repair round
        // fourteen), so a raise past every earlier question, waiting at the gate
        // while a claim opens, is judged at the bytes against the drive and the
        // band the radio holds, never against the setter's own unsent value.
        using var c = new RadioCase();
        var x = Transverter(c, 5);
        CheckPowerClaim? claim = null;
        c.F.Vendor.Transport.BeforeAdmission = text =>
        {
            if (claim == null && (text.StartsWith("xvtr set 0 max_power=9", StringComparison.Ordinal)
                                  || text.StartsWith("slice tune 1 7.1", StringComparison.Ordinal)))
                claim = new CheckPowerClaim(c.F.Rig, c.F.Vendor.Radio, Connection(c), "a claim at the gate");
        };
        try
        {
            x.MaxPower = 9;
            Assert.NotNull(claim);                                       // positive control: the raise reached the gate
            Assert.Equal(0, Sent(c, "xvtr set 0 max_power=9.00"));
            Assert.Equal(5, x.MaxPower);
            claim!.Close();
            claim = null;
            c.Tx.Freq = 7.1;
            Assert.NotNull(claim);
            Assert.DoesNotContain(c.F.Vendor.Transport.Commands, s => s.StartsWith("slice tune 1 7.1", StringComparison.Ordinal));
            Assert.Equal(14.2, c.Tx.Freq, 6);
        }
        finally { c.F.Vendor.Transport.BeforeAdmission = null; claim?.Close(); }
    }

    [Fact]
    public void Control_with_no_hold_the_same_setters_write_and_keep_their_value()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5);
        var radio = c.F.Vendor.Radio;
        radio.TXTune = true;
        x.MaxPower = 9;
        c.Tx.Freq = 14.25;
        Assert.True(radio.TXTune);
        Assert.Equal(9, x.MaxPower);
        Assert.Equal(14.25, c.Tx.Freq, 6);
        Assert.Equal(1, Sent(c, "transmit tune 1"));
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=9.00"));
    }

    // ── Condition 6: fail closed only where safe ────────────────────────────

    [Theory]
    [InlineData("slice tune 1 not-a-number", false)]
    [InlineData("slice tune 1 7.100000", false)]
    [InlineData("transmit set rfpower=5\ntransmit set rfpower=90", false)]
    [InlineData("transmit set rfpower=abc", false)]
    [InlineData("profile global load \"Contest\"", false)]
    [InlineData("slice tune 1 14.250000", true)]
    [InlineData("slice tune 0 7.100000", true)]
    [InlineData("slice tune 5 7.100000", false)]
    [InlineData("slice set 1 nr=1", true)]
    [InlineData("sub slice all", true)]
    [InlineData("display pan set 0x40000000 center=14.2", true)]
    [InlineData("info", true)]
    public void A_hold_sensitive_line_that_cannot_be_read_is_refused_and_check_free_traffic_passes(string command, bool goes)
    {
        using var c = new RadioCase();
        c.Add(0, 14.1);                  // a receive slice; slice 5 is in no roster (repair round fifteen: refused while held)
        using var held = new Held(c);
        string? why = Ask(Line(Connection(c), command));
        if (goes) Assert.Null(why);
        else Assert.NotNull(why);
    }

    // ── Condition 7: the keepalive and the disconnect byte ──────────────────

    [Fact]
    public void The_TLS_keepalive_and_the_disconnect_byte_are_not_asked()
    {
        string root = RepoRoot();
        string tcp = File.ReadAllText(Path.Combine(root, "FlexLib_API", "FlexLib", "TcpCommandCommunication.cs"));
        string tls = File.ReadAllText(Path.Combine(root, "FlexLib_API", "FlexLib", "TlsCommandCommunication.cs"));
        string ssl = File.ReadAllText(Path.Combine(root, "FlexLib_API", "FlexLib", "SslClientTls12.cs"));
        string Body(string src, string marker)
        {
            int at = src.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(at >= 0, marker);
            int open = src.IndexOf('{', at), depth = 0, i = open;
            for (; i < src.Length; i++) { if (src[i] == '{') depth++; else if (src[i] == '}' && --depth == 0) break; }
            return src.Substring(open, i - open + 1);
        }
        foreach (var body in new[] { Body(tcp, "public override void Disconnect()"), Body(tls, "public override void Disconnect()"), Body(ssl, "private void PingEvent(") })
        {
            Assert.DoesNotContain("AdmitAtTheBytes", body);
            Assert.DoesNotContain("LineFor", body);
            Assert.DoesNotContain("LineAdmission", body);
        }
        Assert.Contains("\"\\x04\"", Body(tcp, "public override void Disconnect()"));
        Assert.Contains("\"\\x04\"", Body(tls, "public override void Disconnect()"));
    }

    // ── Item 35's structure ─────────────────────────────────────────────────

    [Fact]
    public void Every_adapter_write_asks_the_line_built_before_admission_and_the_app_registers_one_admission()
    {
        string root = RepoRoot();
        string tcp = File.ReadAllText(Path.Combine(root, "FlexLib_API", "FlexLib", "TcpCommandCommunication.cs"));
        string tls = File.ReadAllText(Path.Combine(root, "FlexLib_API", "FlexLib", "TlsCommandCommunication.cs"));
        Assert.Equal(2, Count(tcp, "var line = LineFor("));
        Assert.Equal(1, Count(tls, "var line = LineFor("));
        Assert.True(tcp.IndexOf("var line = LineFor(", StringComparison.Ordinal) < tcp.IndexOf("AdmitWrite(", StringComparison.Ordinal));
        var registered = Directory.EnumerateFiles(Path.Combine(root, "Radios"), "*.cs", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains("CommandCommunicationBase.LineAdmission = ", StringComparison.Ordinal)).ToArray();
        Assert.Single(registered);
        Assert.EndsWith("FlexBase.CommandLineHold.cs", registered[0]);
    }

    private static int Count(string s, string what)
    {
        int n = 0;
        for (int at = s.IndexOf(what, StringComparison.Ordinal); at >= 0; at = s.IndexOf(what, at + what.Length, StringComparison.Ordinal)) n++;
        return n;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
