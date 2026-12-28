#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// #1481: a power command whose sending THREW may still have reached the radio.
/// The three writers that keep a record of the power that may be on the radio
/// (the ordinary write, a check's restore, and the put-back at connect) keep that
/// record, and only a command refused before any byte withdraws it. Read through
/// <see cref="FlexBase.PowerTheRadioMayBeAt"/>, which the key-down backstop reads.
/// </summary>
/// <remarks>
/// The throw comes from the fake transport after it has recorded the bytes. The
/// control refuses before the writer is called, as a real transport refuses.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class ThrownPowerSendTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(ThrownPowerSendTests));
    private readonly LicenseConfig _license = new() { Country = "US", EnforceTxRules = true, TxLockout = false };
    private readonly RadioCase _c;
    private readonly string _serial = "thrown-power-" + Guid.NewGuid().ToString("N");

    public ThrownPowerSendTests()
    {
        _c = new RadioCase(_serial);
        var radio = _c.F.Vendor.Radio;
        var binding = _c.F.Rig.BindingFor(radio);
        var handler = typeof(FlexBase).GetMethod("radioPropertyChangedHandler", BindingFlags.Instance | BindingFlags.NonPublic)!;
        radio.PropertyChanged += (s, e) => handler.Invoke(_c.F.Rig, new object[] { s!, e, binding });
        _c.F.Rig.Callouts.OperatorLicense = () => _license;
        VendorRadioFixture.SetFrequencyCache(_c.Tx, 14.2);
        _c.F.Vendor.Status("transmit rfpower=21 tunepower=21");
        _c.F.Vendor.Status("transmit rfpower=20 tunepower=20");
        Drain();
        _c.F.Vendor.Transport.Written.Clear();
    }

    public void Dispose()
    {
        _c.Dispose();
        _scope.Dispose();
    }

    private static string Key(bool tune) => tune ? "tunepower" : "rfpower";
    private int Cached(bool tune) => tune ? _c.F.Vendor.Radio.TunePower : _c.F.Vendor.Radio.RFPower;
    private int? MayBeAt(bool tune) => _c.F.Rig.PowerTheRadioMayBeAt(tune);
    private int? Confirmed(bool tune) => _c.F.Rig.PowerTheRadioConfirmed(tune);

    private void Drain()
    {
        while (_c.F.Rig.q.Count > 0) if (_c.F.Rig.q.Dequeue().Item is FlexBase.FunctionDel action) action();
    }

    /// <summary>The bytes of a command starting with this are recorded, and then its writer throws.</summary>
    private void ThrowsAfterBytesOf(string prefix)
    {
        var answer = _c.F.Vendor.Transport.CommandWritten;
        _c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith(prefix, StringComparison.Ordinal)) throw new IOException("the link broke while writing (test)");
            answer!(command);
        };
    }

    private void Write(bool tune, int value)
    {
        if (tune) _c.F.Rig.TunePower = value; else _c.F.Rig.XmitPower = value;
        Drain();
    }

    private int SequenceOfTheOnly(string command)
    {
        var all = _c.F.Vendor.Transport.Commands;
        Assert.Single(all, command);
        return _c.F.Vendor.Transport.SequenceOf(all.IndexOf(command));
    }

    // ---- the ordinary write ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_raise_whose_send_threw_after_its_bytes_may_be_on_the_radio(bool tune)
    {
        ThrowsAfterBytesOf("transmit set " + Key(tune));
        Write(tune, 80);
        Assert.Contains("transmit set " + Key(tune) + "=80", _c.F.Vendor.Transport.Commands);
        Assert.Equal(80, MayBeAt(tune));
        Assert.Equal(20, Confirmed(tune));   // never claimed as accepted
        Assert.Equal(80, Cached(tune));      // as for any write still waiting for its answer
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_lowering_whose_send_threw_does_not_lower_the_record(bool tune)
    {
        ThrowsAfterBytesOf("transmit set " + Key(tune));
        Write(tune, 5);
        Assert.Contains("transmit set " + Key(tune) + "=5", _c.F.Vendor.Transport.Commands);
        Assert.Equal(20, MayBeAt(tune));
        Assert.Equal(20, Confirmed(tune));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Control_a_send_refused_before_any_byte_withdraws_the_record(bool tune)
    {
        _c.F.Vendor.Transport.RefuseBeforeWriterOf = "transmit set " + Key(tune);
        Write(tune, 80);
        Assert.Empty(_c.F.Vendor.Transport.Commands);
        Assert.Equal(20, MayBeAt(tune));
        Assert.Equal(20, Cached(tune));      // the cache back to the radio's word
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_late_acceptance_settles_a_thrown_send_once(bool tune)
    {
        ThrowsAfterBytesOf("transmit set " + Key(tune));
        Write(tune, 80);
        int seq = SequenceOfTheOnly("transmit set " + Key(tune) + "=80");
        _c.F.Vendor.ReplyOk(seq);
        Assert.Equal(80, Confirmed(tune));
        Assert.Equal(80, MayBeAt(tune));
        // Settled: a later report of the radio's is the whole truth, and a
        // repeated reply brings nothing back.
        _c.F.Vendor.Status("transmit " + Key(tune) + "=7");
        Assert.Equal(7, MayBeAt(tune));
        _c.F.Vendor.ReplyOk(seq);
        Assert.Equal(7, MayBeAt(tune));
        Assert.Equal(7, Confirmed(tune));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_late_rejection_withdraws_a_thrown_send(bool tune)
    {
        ThrowsAfterBytesOf("transmit set " + Key(tune));
        Write(tune, 80);
        _c.F.Vendor.Reply(SequenceOfTheOnly("transmit set " + Key(tune) + "=80"), 0x50000016, "refused");
        Assert.Equal(20, MayBeAt(tune));
        Assert.Equal(20, Cached(tune));
    }

    // ---- a check's restore ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_restore_whose_send_threw_is_not_done_and_its_power_may_be_on_the_radio(bool tune)
    {
        ThrowsAfterBytesOf("transmit set " + Key(tune));
        var outcome = await _c.Pump(_c.F.Rig.RestoreWritesAtReceiveAsync("power",
            () => { if (tune) _c.F.Rig.TunePower = 80; else _c.F.Rig.XmitPower = 80; }));
        Assert.Contains("transmit set " + Key(tune) + "=80", _c.F.Vendor.Transport.Commands);
        Assert.Equal(RestoreOutcome.Failed, outcome);
        Assert.Equal(80, MayBeAt(tune));
    }

    /// <summary>The log says of each what is known: a throw may have gone, a refusal did not.</summary>
    [Theory]
    [InlineData(true, "' may not have been sent: ")]
    [InlineData(false, "' was not sent: ")]
    public async Task The_trace_of_a_restore_never_says_a_thrown_send_was_not_sent(bool threw, string words)
    {
        if (threw) ThrowsAfterBytesOf("transmit set rfpower");
        else _c.F.Vendor.Transport.RefuseBeforeWriterOf = "transmit set rfpower";
        string name = "power " + Guid.NewGuid().ToString("N");
        var lines = new System.Collections.Generic.List<string>();
        var listener = new CaptureMeterSetTests.CapturingListener(lines);
        bool wasOn = JJTrace.Tracing.On;
        var level = JJTrace.Tracing.TheSwitch.Level;
        System.Diagnostics.Trace.Listeners.Add(listener);
        JJTrace.Tracing.On = true;
        JJTrace.Tracing.TheSwitch.Level = System.Diagnostics.TraceLevel.Info;
        try { await _c.Pump(_c.F.Rig.RestoreWritesAtReceiveAsync(name, () => _c.F.Rig.XmitPower = 80)); }
        finally { JJTrace.Tracing.On = wasOn; JJTrace.Tracing.TheSwitch.Level = level; System.Diagnostics.Trace.Listeners.Remove(listener); }
        string mine;
        lock (lines) mine = Assert.Single(lines, l => l.Contains(name) && l.Contains("NOT restored"));
        Assert.Contains("'transmit set rfpower=80" + words, mine);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Control_a_restore_refused_before_any_byte_is_not_done_and_leaves_no_record(bool tune)
    {
        _c.F.Vendor.Transport.RefuseBeforeWriterOf = "transmit set " + Key(tune);
        var outcome = await _c.Pump(_c.F.Rig.RestoreWritesAtReceiveAsync("power",
            () => { if (tune) _c.F.Rig.TunePower = 80; else _c.F.Rig.XmitPower = 80; }));
        Assert.Equal(RestoreOutcome.Failed, outcome);
        Assert.Equal(20, MayBeAt(tune));
    }

    // ---- the put-back at connect ----

    private async Task<string[]> PutBackAtConnect()
    {
        var store = new CheckRestoreReminderStore(Path.Combine(RadioConfig.AppDataRoot, "thrown-" + Guid.NewGuid().ToString("N")));
        store.AddPutBacks(_serial, new[] { CheckPutBack.Power(80, 20), CheckPutBack.Tune(80, 20) });
        store.Add(_serial, FlexBase.CheckRestoreWithheld);
        _c.F.Rig.CheckRestoreRemindersOverride = store;
        _c.F.Rig.CheckRestoreBriefingOverride = new ConnectBriefing(_ => { }, () => { });
        _c.F.Rig.SuppressSpeech = true;
        _c.F.Rig.RestoreWriteWait = TimeSpan.FromSeconds(2);
        typeof(FlexBase).GetMethod("AnnounceCheckRestoreReminder", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_c.F.Rig, null);
        Task task = _c.F.Rig.CheckPutBackTask;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!task.IsCompleted && DateTime.UtcNow < deadline) { Drain(); await Task.Delay(5); }
        await task.WaitAsync(TimeSpan.FromSeconds(1));
        Drain();
        return store.PutBacksFor(_serial).Select(p => p.Setting).ToArray();
    }

    [Fact]
    public async Task A_put_back_at_connect_whose_send_threw_is_still_owed_and_may_be_on_the_radio()
    {
        ThrowsAfterBytesOf("transmit set ");
        var owed = await PutBackAtConnect();
        Assert.Contains("transmit set rfpower=80", _c.F.Vendor.Transport.Commands);
        Assert.Contains("transmit set tunepower=80", _c.F.Vendor.Transport.Commands);
        Assert.Contains(CheckPutBack.RfPower, owed);
        Assert.Contains(CheckPutBack.TunePower, owed);
        Assert.Equal(80, MayBeAt(tune: false));
        Assert.Equal(80, MayBeAt(tune: true));
    }

    [Fact]
    public async Task Control_a_put_back_at_connect_refused_before_any_byte_leaves_no_record()
    {
        _c.F.Vendor.Transport.RefuseBeforeWriterOf = "transmit set ";
        var owed = await PutBackAtConnect();
        Assert.Contains(CheckPutBack.RfPower, owed);
        Assert.Equal(20, MayBeAt(tune: false));
        Assert.Equal(20, MayBeAt(tune: true));
    }
}
