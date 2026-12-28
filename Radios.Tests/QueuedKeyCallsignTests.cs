using System;
using System.Linq;
using System.Reflection;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// #1477: a key asked under one operator does not go out under one with no
/// callsign. #335's gate was asked only at the ask, so with the callsign check
/// on, a key still waiting in the command queue went out after the operator had
/// changed to one with no callsign. Every queued start is asked again when it
/// runs, and the keys, tune and CW once more at their bytes. An off is never
/// asked. That #335's rule covers a queued key is the orchestrator's decision,
/// not a ruling.
/// </summary>
/// <remarks>
/// On the in-memory 8600 (<see cref="RadioCase"/>), the queue drained by hand
/// through the production dispatch. The operator changes as the operator list
/// changes it: the callsign first, then the one notice. Nothing keys a radio.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class QueuedKeyCallsignTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private const string Fake = "N0CALL";

    private readonly RadioConfigStaticsScope _scope = new(nameof(QueuedKeyCallsignTests));
    private readonly CallsignCheckScope _checkOn = new(on: true);
    private readonly Func<string>? _sourceWas = FlexBase.MicHoldCallsignSource;
    private readonly RadioCase _c = new();
    private string _call = Fake;

    public QueuedKeyCallsignTests()
    {
        OutputChannelRecorder.Configure(render: false, record: false);
        _c.F.Rig.Callouts.GetOperatorCallsign = () => _call;
        FlexBase.MicHoldCallsignSource = () => _call;   // as the application hands it in, with a reading at once
        typeof(FlexBase).GetField("cwx", Any)!.SetValue(_c.F.Rig, _c.F.Vendor.Radio.GetCWX());
    }

    public void Dispose()
    {
        _c.F.Vendor.Transport.BeforeTheBytes = null;
        _c.Dispose();
        FlexBase.MicHoldCallsignSource = _sourceWas;
        _checkOn.Dispose();
        _scope.Dispose();
    }

    private FlexBase Rig => _c.F.Rig;

    /// <summary>The operator changes: the list first, then its notice.</summary>
    private void Operator(string call)
    {
        _call = call;
        FlexBase.NoteTransmitRefusalMayHaveChanged();
    }

    private void Drain()
    {
        while (Rig.q.Count > 0) Rig.RunQueuedItem(Rig.q.Dequeue());
    }

    private int Sent(string command) =>
        _c.F.Vendor.Transport.Commands.Count(x => x.Contains(command, StringComparison.OrdinalIgnoreCase));

    private bool OwnKeyRequested => (bool)typeof(FlexBase).GetField("_ownKeyRequested", Any)!.GetValue(Rig)!;

    private void TunerType(FlexBase.FlexTunerTypes type) =>
        typeof(FlexBase).GetField("_FlexTunerType", Any)!.SetValue(Rig, type);

    private void CwReady()
    {
        Field(_c.Tx, "_demodMode", "CW");
        _c.F.Vendor.Radio.CWBreakIn = true;
        Assert.False(Rig.CwSendWouldBeDropped);   // control: CW would go out
    }

    /// <summary>Every start this app queues, and the command it sends.</summary>
    public static TheoryData<string, string> Starts => new()
    {
        { "transmit", "xmit 1" },
        { "tune", "transmit tune 1" },
        { "manual tuner", "transmit tune 1" },
        { "automatic tuner", "atu start" },
        { "VOX", "vox_enable=1" },
        { "break-in", "break_in 1" },
        { "CW message", "cwx send" },
        { "CW typing", "cwx send" },
        { "check's own key", "xmit 1" },
    };

    private IDisposable? Ask(string start)
    {
        switch (start)
        {
            case "transmit": Rig.Transmit = true; break;
            case "tune": Rig.TxTune = true; break;
            case "manual tuner": TunerType(FlexBase.FlexTunerTypes.manual); Rig.FlexTunerOn = true; break;
            case "automatic tuner": TunerType(FlexBase.FlexTunerTypes.auto); Rig.FlexTunerOn = true; break;
            case "VOX": Rig.Vox = FlexBase.OffOnValues.on; break;
            case "break-in": Field(_c.Tx, "_demodMode", "CW"); Rig.Vox = FlexBase.OffOnValues.on; break;
            case "CW message": CwReady(); Assert.True(Rig.SendCW("TEST")); break;
            case "CW typing": CwReady(); Assert.True(Rig.SendCW('E')); break;
            case "check's own key":
            {
                var claim = new CheckPowerClaim(Rig, _c.F.Vendor.Radio, _c.F.Vendor.Radio.CurrentCommandConnection, "a queued key test");
                using (Rig.KeyBoundToPowerClaim(claim)) Rig.Transmit = true;
                return new Closing(claim);
            }
            default: throw new ArgumentException(start);
        }
        return null;
    }

    private sealed class Closing : IDisposable
    {
        private readonly CheckPowerClaim _claim;
        internal Closing(CheckPowerClaim claim) => _claim = claim;
        public void Dispose() => _claim.Close();
    }

    private void NothingOfOursIsUp()
    {
        Assert.False(Rig.Transmit, "the app reads as transmitting");
        Assert.False(_c.F.Vendor.Radio.Mox, "FlexLib's Mox cache was left on");
        Assert.False(_c.F.Vendor.Radio.TXTune, "FlexLib's tune flag was left on");
        Assert.False(OwnKeyRequested, "our own key request was left set");
        Assert.False(Rig.FlexTunerOn, "the tuner still reads as tuning");
    }

    // ── Asked with a callsign, run under an operator with none ───────────

    [Theory]
    [MemberData(nameof(Starts))]
    public void A_start_asked_with_a_callsign_is_dropped_when_it_runs_under_an_operator_with_none(string start, string command)
    {
        using var after = Ask(start);
        int before = Sent(command);
        Assert.True(Rig.q.Count > 0, "control: the start is queued");
        Operator("");
        Drain();
        Assert.Equal(before, Sent(command));
        Assert.Equal(0, Sent("xmit 1"));
        NothingOfOursIsUp();
        if (start is "transmit" or "check's own key") Assert.True(Rig.LatestOwnKey!.NeverWent, "the dropped key was not settled as never gone out");

        // And the next key, with a callsign, goes out.
        after?.Dispose();
        Operator(Fake);
        Rig.Transmit = true;
        Drain();
        Assert.Equal(1, Sent("xmit 1"));
    }

    [Theory]
    [MemberData(nameof(Starts))]
    public void Control_with_a_callsign_throughout_it_goes_out_once(string start, string command)
    {
        using var after = Ask(start);
        int before = Sent(command);
        Operator(Fake);                      // a change of operator to one with a callsign stops nothing
        Drain();
        Assert.Equal(before + 1, Sent(command));
    }

    [Theory]
    [MemberData(nameof(Starts))]
    public void Control_with_the_check_off_it_goes_out(string start, string command)
    {
        FlexBase.CallsignCheckOn = false;
        using var after = Ask(start);
        int before = Sent(command);
        Operator("");
        Drain();
        Assert.Equal(before + 1, Sent(command));
    }

    /// <summary>The operator is changing and the new callsign is not read yet: held, as the microphone is.</summary>
    [Fact]
    public void A_key_run_while_the_new_operators_callsign_is_still_being_read_is_dropped()
    {
        Rig.Transmit = true;
        long reading = FlexBase.BeginCallsignReading();
        try { Drain(); }
        finally { FlexBase.KeepCallsignReading(reading, missing: false); }
        Assert.Equal(0, Sent("xmit 1"));
        NothingOfOursIsUp();
    }

    /// <summary>
    /// What asking at the run adds to asking at the bytes: the start never goes to
    /// the transport at all. A key waiting there is one FlexLib already reads as
    /// transmitting, until its refusal puts that back.
    /// </summary>
    [Theory]
    [MemberData(nameof(Starts))]
    public void A_start_dropped_when_it_runs_never_reaches_the_transport(string start, string command)
    {
        int reached = 0;
        bool moxReadOn = false;
        using var after = Ask(start);
        _c.F.Vendor.Transport.BeforeTheBytes = text =>
        {
            if (!text.Contains(command, StringComparison.OrdinalIgnoreCase)) return;
            reached++;
            moxReadOn |= _c.F.Vendor.Radio.Mox;
        };
        Operator("");
        Drain();
        Assert.Equal(0, reached);
        Assert.False(moxReadOn);

        after?.Dispose();
        Operator(Fake);
        using var again = Ask(start);
        Drain();
        Assert.True(reached > 0, "control: one that goes out passes this point");
    }

    // ── The operator changes while the command waits at the transport ────

    [Theory]
    [InlineData("transmit", "xmit 1")]
    [InlineData("tune", "transmit tune 1")]
    [InlineData("manual tuner", "transmit tune 1")]
    [InlineData("CW message", "cwx send")]
    [InlineData("CW typing", "cwx send")]
    [InlineData("check's own key", "xmit 1")]
    public void A_start_whose_operator_changes_before_its_bytes_is_not_written(string start, string command)
    {
        using var after = Ask(start);
        bool reached = false;
        _c.F.Vendor.Transport.BeforeTheBytes = text =>
        {
            if (reached || !text.StartsWith(command, StringComparison.OrdinalIgnoreCase)) return;
            reached = true;
            Operator("");
        };
        Drain();
        Assert.True(reached, "control: the command reached the transport");
        Assert.Equal(0, Sent(command));
        NothingOfOursIsUp();

        after?.Dispose();
        _c.F.Vendor.Transport.BeforeTheBytes = null;
        Operator(Fake);
        Rig.Transmit = true;
        Drain();
        Assert.Equal(1, Sent("xmit 1"));
    }

    // ── The automatic tuner's two writes ─────────────────────────────────

    [Fact]
    public void The_automatic_tuners_start_and_its_key_are_both_dropped_when_the_operator_changes_between_them()
    {
        TunerType(FlexBase.FlexTunerTypes.auto);
        Rig.FlexTunerOn = true;
        Rig.RunQueuedItem(Rig.q.Dequeue());                  // its first write: the tuner's key is queued
        Assert.Equal(2, Rig.q.Count);                          // control: "atu start", then the key
        Operator("");
        Drain();
        Assert.Equal(0, Sent("atu start"));
        Assert.Equal(0, Sent("xmit 1"));
        NothingOfOursIsUp();
    }

    [Fact]
    public void The_tuners_key_is_dropped_at_its_bytes_and_the_tuner_reads_off()
    {
        TunerType(FlexBase.FlexTunerTypes.auto);
        Rig.FlexTunerOn = true;
        bool reached = false;
        _c.F.Vendor.Transport.BeforeTheBytes = text =>
        {
            if (reached || text != "xmit 1") return;
            reached = true;
            Operator("");
        };
        Drain();
        Assert.True(reached, "control: the tuner's key reached the transport");
        Assert.Equal(0, Sent("xmit 1"));
        NothingOfOursIsUp();
    }

    // ── A refused start does not hold an off behind it on the log ────────

    /// <summary>
    /// An emergency off queued behind the start, of the carrier that does not
    /// itself revoke it: a tune off revokes a queued tune, a key off a queued key.
    /// </summary>
    private (TransmitKillSwitch.Carrier Carrier, string Command) TheOffBehind(string start)
    {
        bool mox = start is "tune" or "manual tuner";
        typeof(FlexBase).GetField(mox ? "_ownKeyRequested" : "_ownTuneRequested", Any)!.SetValue(Rig, true);   // so the off is written
        return mox ? (TransmitKillSwitch.Carrier.Mox, "xmit 0") : (TransmitKillSwitch.Carrier.Tune, "transmit tune 0");
    }

    private void WithTracingOn(Action work)
    {
        bool on = JJTrace.Tracing.On;
        var level = JJTrace.Tracing.TheSwitch.Level;
        JJTrace.Tracing.On = true;
        JJTrace.Tracing.TheSwitch.Level = System.Diagnostics.TraceLevel.Verbose;
        try { work(); }
        finally { JJTrace.Tracing.On = on; JJTrace.Tracing.TheSwitch.Level = level; }
    }

    [Theory]
    [MemberData(nameof(Starts))]
    public void An_off_behind_a_start_dropped_at_its_run_goes_out_while_the_log_is_stalled(string start, string command)
    {
        WithTracingOn(() =>
        {
            using var after = Ask(start);
            int before = Sent(command);
            var off = TheOffBehind(start);
            TransmitKillSwitch.DropCarrier(Rig, off.Carrier);
            Operator("");
            int offs = QueuedCommandTraceTests.WhileTheLogIsStalled(Drain, () => Sent(off.Command), out _);
            Assert.Equal(1, offs);
            Assert.Equal(before, Sent(command));           // control: the start was refused
        });
    }

    [Theory]
    [InlineData("transmit", "xmit 1")]
    [InlineData("tune", "transmit tune 1")]
    [InlineData("manual tuner", "transmit tune 1")]
    [InlineData("CW message", "cwx send")]
    [InlineData("CW typing", "cwx send")]
    [InlineData("check's own key", "xmit 1")]
    public void An_off_behind_a_start_dropped_at_its_bytes_goes_out_while_the_log_is_stalled(string start, string command)
    {
        WithTracingOn(() =>
        {
            using var after = Ask(start);
            var off = TheOffBehind(start);
            TransmitKillSwitch.DropCarrier(Rig, off.Carrier);
            bool reached = false;
            _c.F.Vendor.Transport.BeforeTheBytes = text =>
            {
                if (reached || !text.StartsWith(command, StringComparison.OrdinalIgnoreCase)) return;
                reached = true;
                // On a thread of its own: the change of operator is not the worker's work.
                var change = new System.Threading.Thread(() => Operator("")) { IsBackground = true };
                change.Start();
                change.Join();
            };
            int offs = QueuedCommandTraceTests.WhileTheLogIsStalled(Drain, () => Sent(off.Command), out _);
            Assert.True(reached, "control: the start reached the transport");
            Assert.Equal(1, offs);
            Assert.Equal(0, Sent(command));                // control: the start was refused
        });
    }

    // ── An off is never refused, held or delayed ─────────────────────────

    [Fact]
    public void Every_off_goes_out_under_an_operator_with_no_callsign()
    {
        Rig.Transmit = true;
        Rig.TxTune = true;
        Drain();
        Assert.Equal(1, Sent("xmit 1"));
        Assert.Equal(1, Sent("transmit tune 1"));             // controls: both are up
        _c.F.Vendor.Radio.SimpleVOXEnable = true;
        int voxOff = Sent("vox_enable=0");

        Rig.Transmit = false;
        Rig.TxTune = false;
        Rig.Vox = FlexBase.OffOnValues.off;
        Operator("");
        Drain();
        Assert.Equal(1, Sent("xmit 0"));
        Assert.Equal(1, Sent("transmit tune 0"));
        Assert.Equal(voxOff + 1, Sent("vox_enable=0"));
    }

    [Theory]
    [InlineData(TransmitKillSwitch.Carrier.Mox, "xmit 0")]
    [InlineData(TransmitKillSwitch.Carrier.Tune, "transmit tune 0")]
    public void A_safety_stops_off_goes_out_under_an_operator_with_no_callsign(TransmitKillSwitch.Carrier carrier, string command)
    {
        if (carrier == TransmitKillSwitch.Carrier.Mox) Rig.Transmit = true; else Rig.TxTune = true;
        Drain();
        Operator("");
        TransmitKillSwitch.DropCarrier(Rig, carrier);
        Drain();
        Assert.Equal(1, Sent(command));
    }

    [Fact]
    public void The_CW_stop_and_break_in_off_go_out_under_an_operator_with_no_callsign()
    {
        CwReady();
        Assert.True(Rig.SendCW("TEST"));
        Drain();
        Assert.Equal(1, Sent("cwx send"));                    // control: CW of ours is in the radio
        int offs = Sent("break_in 0");
        Operator("");
        Rig.StopCW();
        Rig.Vox = FlexBase.OffOnValues.off;
        Drain();
        Assert.True(Sent("cwx clear") >= 1);
        Assert.Equal(offs + 1, Sent("break_in 0"));
    }

    [Theory]
    [InlineData(FlexBase.FlexTunerTypes.auto, "xmit 0")]
    [InlineData(FlexBase.FlexTunerTypes.manual, "transmit tune 0")]
    public void Turning_the_tuner_off_goes_out_under_an_operator_with_no_callsign(FlexBase.FlexTunerTypes type, string command)
    {
        TunerType(type);
        Rig.FlexTunerOn = true;
        Drain();
        Operator("");
        Rig.FlexTunerOn = false;
        // The manual tuner's off is queued once its SWR has settled, off this thread.
        Assert.True(System.Threading.SpinWait.SpinUntil(() => { Drain(); return Sent(command) >= 1; }, TimeSpan.FromSeconds(10)),
            "the tuner's off never went out");
        Assert.False(Rig.FlexTunerOn);
    }
}
