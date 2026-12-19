#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// The off-air take's raw power setup (<c>RawCheckPowerAsync</c>, sent through
/// <c>LoopbackRadioCommandAsync</c>) on lane B's power ledger (Sprint 49's merge
/// into main, repair 1). Codex's check of the candidate merge: the raw setup's
/// <c>transmit set rfpower=1</c>, accepted by a radio that never echoed it, left
/// the ledger at the radio's earlier 0, so a power limit lowered to 0 afterwards
/// sent no lowering, the check's claim still held, and its key went out at 1.
/// </summary>
/// <remarks>
/// The same rig as <see cref="PowerHoldRigTests"/>: a real FlexBase over the
/// vendored radio, its property handler subscribed so a status line takes the
/// production path. The fake radio here replies to a power write WITHOUT echoing
/// it unless a test says otherwise, which is the history that hid the gap.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class OffAirSetupPowerTicketTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(OffAirSetupPowerTicketTests));
    private readonly RadioCase _c;
    private readonly LicenseConfig _license = new() { Country = "US", EnforceTxRules = true, TxLockout = false };
    private long _now = 100_000;

    public OffAirSetupPowerTicketTests()
    {
        // A well-formed serial, so this radio's 60 m figures can be saved.
        var digits = new Random();
        _c = new RadioCase(string.Join("-", Enumerable.Range(0, 4).Select(_ => digits.Next(0, 10000).ToString("0000"))));
        var radio = _c.F.Vendor.Radio;
        var binding = new ObservationBindingFor(radio).Binding;
        var handler = typeof(FlexBase).GetMethod("radioPropertyChangedHandler", BindingFlags.Instance | BindingFlags.NonPublic)!;
        radio.PropertyChanged += (s, e) => handler.Invoke(_c.F.Rig, new object[] { s!, e, binding });
        _c.F.Rig.Callouts.OperatorLicense = () => _license;
        _c.F.Rig.TransmitHoldClock = () => _now;
        _c.F.Rig.TransmitHoldScheduleForTests = _ => { };
        _c.F.Rig.TransmitHoldAdmitsForTests = _ => false;
        _c.F.Vendor.Status("transmit rfpower=100 tunepower=10");
        Drain();
        _c.F.Vendor.Transport.Written.Clear();
    }

    public void Dispose()
    {
        _c.Dispose();
        _scope.Dispose();
    }

    private FlexBase Rig => _c.F.Rig;

    private void Drain()
    {
        while (Rig.q.Count > 0) if (Rig.q.Dequeue().Item is FlexBase.FunctionDel action) action();
    }

    private void TransmitSliceTo(double mhz) => VendorRadioFixture.SetFrequencyCache(_c.Tx, mhz);

    private TransmitVerdict KeyVerdict() => Rig.TransmitPowerVerdict(_license, Rig.TransmitSliceSignal());

    private IEnumerable<string> RfPowerCommands => _c.F.Vendor.Transport.Commands
        .Where(c => c.StartsWith("transmit set rfpower=", StringComparison.Ordinal));

    /// <summary>The radio at <paramref name="rf"/> on its own report, a reading rather than a placeholder.</summary>
    private void RadioReportsRf(int rf)
    {
        _c.F.Vendor.Status("transmit rfpower=" + rf + " tunepower=0");
        Drain();
        Assert.True(Rig.TransmitPowerReported);
        Assert.Equal(rf, Rig.PowerTheRadioConfirmed(tune: false));
        Assert.Equal(rf, Rig.PowerTheRadioMayBeAt(tune: false));
    }

    /// <summary>The raw setup itself, as the off-air arrangement calls it.</summary>
    private Task<bool> RawSetup(CheckPowerClaim claim, int setting = 1)
    {
        var radio = _c.F.Vendor.Radio;
        var method = typeof(FlexBase).GetMethod("RawCheckPowerAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (Task<bool>)method.Invoke(Rig, new object[] { claim, radio, radio.CurrentCommandConnection, setting, "ledger test" })!;
    }

    private CheckPowerClaim NewClaim(string name)
    {
        var radio = _c.F.Vendor.Radio;
        return new CheckPowerClaim(Rig, radio, radio.CurrentCommandConnection, name);
    }

    /// <summary>The fake radio accepts every power write and echoes none of them; it notes what the ledger said at the bytes.</summary>
    private void AcceptWithoutEcho(List<int?>? mayBeAtTheBytes = null) =>
        _c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith("transmit set rfpower=", StringComparison.Ordinal))
                mayBeAtTheBytes?.Add(Rig.PowerTheRadioMayBeAt(tune: false));
            _c.F.Vendor.ReplyOk(_c.F.Vendor.LastSequence);
        };

    // ---- the setup's own reply settles its ticket ----

    [Fact]
    public async Task Setup_accepted_with_no_echo_moves_the_ledger_to_the_value_sent()
    {
        TransmitSliceTo(14.2);
        RadioReportsRf(0);
        var atTheBytes = new List<int?>();
        AcceptWithoutEcho(atTheBytes);
        var claim = NewClaim("ledger: accepted, no echo");
        try
        {
            Assert.True(await _c.Pump(RawSetup(claim)));
            Assert.Equal(new[] { "transmit set rfpower=1" }, RfPowerCommands);
            // Possibly on the radio from before its bytes, as an ordinary write is.
            Assert.Equal(new int?[] { 1 }, atTheBytes);
            // Accepted with no report between: the radio's word is the value sent.
            Assert.Equal(1, Rig.PowerTheRadioConfirmed(tune: false));
            Assert.Equal(1, Rig.PowerTheRadioMayBeAt(tune: false));
            // The setup's own record is unchanged: the claim holds the 1 it was told.
            Assert.Null(Rig.CheckPowerClaimRefusal(claim));
        }
        finally { claim.Close(); }
    }

    [Fact]
    public async Task Setup_rejected_keeps_the_radios_word()
    {
        TransmitSliceTo(14.2);
        RadioReportsRf(0);
        _c.F.Vendor.Transport.CommandWritten = command =>
        {
            if (command.StartsWith("transmit set rfpower=", StringComparison.Ordinal))
                _c.F.Vendor.Reply(_c.F.Vendor.LastSequence, 0x50000016, "rejected (test)");
            else _c.F.Vendor.ReplyOk(_c.F.Vendor.LastSequence);
        };
        var claim = NewClaim("ledger: rejected");
        try
        {
            Assert.False(await _c.Pump(RawSetup(claim)));
            Assert.Equal(new[] { "transmit set rfpower=1" }, RfPowerCommands);
            Assert.Equal(0, Rig.PowerTheRadioConfirmed(tune: false));
            Assert.Equal(0, Rig.PowerTheRadioMayBeAt(tune: false));
        }
        finally { claim.Close(); }
    }

    [Fact]
    public async Task Setup_refused_at_the_bytes_keeps_the_radios_word_and_the_setup_fails()
    {
        TransmitSliceTo(14.2);
        RadioReportsRf(0);
        Rig.ListenbackConfirmationWait = TimeSpan.FromMilliseconds(300);
        AcceptWithoutEcho();
        _c.F.Vendor.Transport.RefuseBeforeWriterOf = "transmit set rfpower=";
        var claim = NewClaim("ledger: refused at the bytes");
        try
        {
            Assert.False(await _c.Pump(RawSetup(claim)));
            Assert.Empty(RfPowerCommands);   // nothing reached the wire
            Assert.Equal(0, Rig.PowerTheRadioConfirmed(tune: false));
            Assert.Equal(0, Rig.PowerTheRadioMayBeAt(tune: false));
        }
        finally { claim.Close(); }
    }

    [Fact]
    public async Task Setup_refused_at_the_bytes_fails_the_arrangement()
    {
        // The same refusal through the arrangement that calls it: the setup's
        // failure word, and no claim held for a key.
        TransmitSliceTo(14.2);
        RadioReportsRf(0);
        Rig.ListenbackConfirmationWait = TimeSpan.FromMilliseconds(300);
        AcceptWithoutEcho();
        _c.F.Vendor.Transport.RefuseBeforeWriterOf = "transmit set rfpower=";
        var radio = _c.F.Vendor.Radio;
        var arrange = typeof(FlexBase).GetMethod("ArrangeRouteAndPowerAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var task = (Task<string?>)arrange.Invoke(Rig, new object?[]
            { "ledger: arrangement refused at the bytes", radio, radio.CurrentCommandConnection, null, null, true })!;
        Assert.Equal("rf-power-setup-unconfirmed", await _c.Pump(task));
        Assert.Empty(RfPowerCommands);
        Assert.Equal(0, Rig.PowerTheRadioMayBeAt(tune: false));
    }

    [Fact]
    public async Task Setup_whose_writer_failed_stays_possibly_on_the_radio_until_its_reply()
    {
        // A writer that failed after its bytes: the line may be on the radio, so
        // the ledger keeps it as possibly there (never as the radio's word), as
        // lane B keeps an ordinary write whose outcome is not known. Its own
        // late reply then settles it.
        TransmitSliceTo(14.2);
        RadioReportsRf(0);
        Rig.ListenbackConfirmationWait = TimeSpan.FromMilliseconds(300);
        _c.F.Vendor.Transport.CommandWritten = null;
        _c.F.Vendor.Transport.FailAfterBytesOf = "transmit set rfpower=";
        var claim = NewClaim("ledger: writer failed");
        try
        {
            Assert.False(await _c.Pump(RawSetup(claim)));
            Assert.Equal(new[] { "transmit set rfpower=1" }, RfPowerCommands);
            Assert.Equal(0, Rig.PowerTheRadioConfirmed(tune: false));
            Assert.Equal(1, Rig.PowerTheRadioMayBeAt(tune: false));
            int at = _c.F.Vendor.Transport.Commands.LastIndexOf("transmit set rfpower=1");
            _c.F.Vendor.ReplyOk(_c.F.Vendor.Transport.SequenceOf(at));
            Assert.Equal(1, Rig.PowerTheRadioConfirmed(tune: false));
            Assert.Equal(1, Rig.PowerTheRadioMayBeAt(tune: false));
        }
        finally { claim.Close(); }
    }

    // ---- Codex's consequence history: a limit lowered after the setup's acceptance ----

    /// <summary>
    /// A fake 8600 in the 60 m segment under its 9 W figure, the radio at 0; the
    /// raw setup's 1 accepted (echoed or not); then the segment figure is changed
    /// to 0 and the holds drained. Returns the claim, still open.
    /// </summary>
    private async Task<CheckPowerClaim> SetupAcceptedThenLimitLoweredToZero(bool echo)
    {
        TransmitSliceTo(5.357);
        RadioReportsRf(0);
        Assert.Equal(9, Rig.CurrentPowerCeiling().Units);
        AcceptWithoutEcho();
        var claim = NewClaim("ledger: limit lowered after the setup");
        Assert.True(await _c.Pump(RawSetup(claim)));
        Assert.Equal(new[] { "transmit set rfpower=1" }, RfPowerCommands);
        Assert.Null(Rig.CheckPowerKeepsPromise(claim, new AudioCheckPowerPromise(1, 1)));
        if (echo) _c.F.Vendor.Status("transmit rfpower=1");
        Assert.True(RadioConfig.Update(_c.F.Vendor.Radio.Serial, cfg => cfg.SixtyMeterSegmentCapWatts = 0));
        Rig.ReevaluateTransmitHolds("ledger test: the segment figure lowered to zero");
        Drain();
        Assert.Equal(0, Rig.CurrentPowerCeiling().Units);
        return claim;
    }

    [Theory]
    [InlineData(false)]   // Codex's history: accepted with no echo
    [InlineData(true)]    // control: the same history with the radio's echo
    public async Task A_limit_lowered_after_the_setups_acceptance_is_written_and_breaks_the_claim(bool echo)
    {
        var claim = await SetupAcceptedThenLimitLoweredToZero(echo);
        try
        {
            // The lowering went out, and the claim no longer holds the check's power.
            Assert.Equal(new[] { "transmit set rfpower=1", "transmit set rfpower=0" }, RfPowerCommands);
            Assert.NotNull(Rig.CheckPowerClaimRefusal(claim));
            // So the check's key bound to it never reaches the wire.
            Rig.Callouts.JudgeTransmitHere = _ => KeyVerdict();
            using (Rig.KeyBoundToPowerClaim(claim)) Rig.Transmit = true;
            Drain();
            Assert.DoesNotContain("xmit 1", _c.F.Vendor.Transport.Commands);
        }
        finally { claim.Close(); }
    }

    [Fact]
    public void Control_the_ordinary_setter_moves_the_ledger_on_an_acceptance_with_no_echo()
    {
        // Lane B's own write of the same value with the same reply: the ledger the
        // raw setup now matches.
        TransmitSliceTo(14.2);
        RadioReportsRf(0);
        AcceptWithoutEcho();
        Rig.XmitPower = 1;
        Drain();
        Assert.Equal(new[] { "transmit set rfpower=1" }, RfPowerCommands);
        Assert.Equal(1, Rig.PowerTheRadioConfirmed(tune: false));
        Assert.Equal(1, Rig.PowerTheRadioMayBeAt(tune: false));
    }

    // ---- the raw sender's grammar ----

    [Theory]
    [InlineData("transmit set rfpower=1", "rfpower:1")]
    [InlineData("transmit set tunepower=7", "tunepower:7")]
    [InlineData("transmit set rfpower=3 tunepower=4", "rfpower:3|tunepower:4")]
    [InlineData("transmit set mon=0", "")]
    [InlineData("xvtr set 0 max_power=-10.00", "")]
    [InlineData("slice set 1 txant=XVT-A", "")]
    [InlineData("transmit set rfpower=x", "")]
    public void The_raw_senders_tickets_are_read_from_the_line_itself(string command, string expected)
    {
        var read = typeof(FlexBase).GetMethod("PowerWritesIn", BindingFlags.Static | BindingFlags.NonPublic)!;
        var writes = (System.Collections.IEnumerable)read.Invoke(null, new object[] { command })!;
        var got = string.Join("|", writes.Cast<object>().Select(w =>
        {
            var t = w.GetType();
            return t.GetProperty("StatusKey")!.GetValue(w) + ":" + t.GetProperty("Value")!.GetValue(w);
        }));
        Assert.Equal(expected, got);
    }
}
