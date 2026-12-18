using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// While an Audio Check holds the transmitter, a write that can only lower what
/// the check holds goes, and one that raises it is refused (#1444, repair round
/// nine, Codex's twelfth recheck, blocking 3). A transverter's drive at or under
/// the drive in force goes; tune power at or under the tune power the check
/// holds goes; the Dummy Load's engage (transmit 0, tune 0) goes; its release,
/// which raises the power back, is still refused.
/// </summary>
/// <remarks>
/// On the in-memory 8600 (<see cref="RadioCase"/>) with a real check power
/// claim holding transmit 10 and tune 10, written as the check's own; the queue
/// is drained by hand. Nothing keys a radio.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class CheckHoldDirectionTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private readonly RadioConfigStaticsScope _scope = new(nameof(CheckHoldDirectionTests));
    public void Dispose() => _scope.Dispose();

    private static void Drain(RadioCase c)
    {
        while (c.F.Rig.q.Count > 0) c.F.Rig.RunQueuedItem(c.F.Rig.q.Dequeue());
    }

    private static int Sent(RadioCase c, string command) => c.F.Vendor.Transport.Commands.Count(x => x == command);

    /// <summary>A check's claim holding transmit 10 and tune 10, its own writes, open until disposed.</summary>
    private sealed class Held : IDisposable
    {
        internal readonly CheckPowerClaim Claim;
        internal Held(RadioCase c)
        {
            Claim = new CheckPowerClaim(c.F.Rig, c.F.Vendor.Radio, c.F.Vendor.Radio.CurrentCommandConnection, "direction test");
            Claim.BeginOwnWrites();
            try
            {
                c.F.Rig.XmitPower = 10;
                c.F.Rig.TunePower = 10;
            }
            finally { Claim.EndOwnWrites(); }
            Drain(c);
            Assert.Equal(1, Sent(c, "transmit set rfpower=10"));         // positive control: the check's own writes
            Assert.Equal(1, Sent(c, "transmit set tunepower=10"));
            Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());           // and the hold stands
        }
        public void Dispose() => Claim.Close();
    }

    // ── Tune power ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData(5)]
    [InlineData(0)]
    public void Tune_power_at_or_under_the_checks_goes_while_it_holds(int tune)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        int before = Sent(c, "transmit set tunepower=" + tune);
        c.F.Rig.TunePower = tune;
        Drain(c);
        Assert.Equal(before + 1, Sent(c, "transmit set tunepower=" + tune));
    }

    [Fact]
    public void Tune_power_raised_above_the_checks_is_refused_while_it_holds()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        c.F.Rig.TunePower = 30;
        Drain(c);
        Assert.Equal(0, Sent(c, "transmit set tunepower=30"));
    }

    // ── Transverter drive ───────────────────────────────────────────────────

    /// <summary>One transverter, index 0, its drive in force <paramref name="dbm"/>, the rig's active one.</summary>
    private static Xvtr Transverter(RadioCase c, double dbm)
    {
        var x = new Xvtr(c.F.Vendor.Radio);
        typeof(Xvtr).GetField("_index", Any)!.SetValue(x, 0);
        typeof(Xvtr).GetField("_maxPower", Any)!.SetValue(x, dbm);
        typeof(Radio).GetMethod("AddXvtr", Any)!.Invoke(c.F.Vendor.Radio, new object[] { x });
        var mine = (List<Xvtr>)typeof(FlexBase).GetField("myXvtrs", Any)!.GetValue(c.F.Rig)!;
        lock (mine) mine.Add(x);
        Assert.Same(x, c.F.Rig.ActiveXvtr);                              // positive control: the drive setter's transverter
        Assert.Same(x, c.F.Vendor.Radio.FindXvtrByIndex(0));
        return x;
    }

    [Theory]
    [InlineData(-500, "xvtr set 0 max_power=-5.00")]
    [InlineData(0, "xvtr set 0 max_power=0.00")]
    public void Codexs_transverter_drive_lowered_from_5_dBm_goes_while_the_check_holds(int centiDbm, string command)
    {
        using var c = new RadioCase();
        Transverter(c, 5.0);
        using var held = new Held(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = centiDbm;
        Drain(c);
        Assert.Equal(1, Sent(c, command));
    }

    [Fact]
    public void Codexs_transverter_drive_raised_from_5_to_10_dBm_is_refused_while_the_check_holds()
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        using var held = new Held(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = 1000;
        Drain(c);
        Assert.DoesNotContain(c.F.Vendor.Transport.Commands, s => s.StartsWith("xvtr set 0 max_power=", StringComparison.Ordinal));
        Assert.Equal(5.0, x.MaxPower);
    }

    /// <summary>
    /// Repair round ten (Codex's thirteenth recheck, blocking 2): the claim's
    /// accepted drive is evidence beside FlexLib's cache, and the lower rules.
    /// With the cache at +5 and the check's accepted 0 dBm, +2 is a raise and
    /// refused; -5 is genuinely lower and goes.
    /// </summary>
    [Theory]
    [InlineData(200, false)]
    [InlineData(-500, true)]
    public void A_drive_is_judged_against_the_checks_accepted_drive_when_it_is_under_FlexLibs_cache(int centiDbm, bool goes)
    {
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        using var held = new Held(c);
        held.Claim.OwnDriveAccepted(0, 0.0);
        Assert.Equal(5.0, x.MaxPower);                                   // positive control: the cache still reads +5
        string command = "xvtr set 0 max_power=" + (centiDbm / 100.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        c.F.Rig.XvtrDrivePowerCentiDbm = centiDbm;
        Drain(c);
        Assert.Equal(goes ? 1 : 0, Sent(c, command));
    }

    [Fact]
    public void A_lowered_drive_of_ours_that_went_out_is_the_drive_a_later_change_is_judged_against()
    {
        // Our -5 went out under the hold; FlexLib's setter cached it, then a
        // report of the old +5 already in flight put the cache back. A later +3
        // is a raise from -5, not a lowering from +5.
        using var c = new RadioCase();
        var x = Transverter(c, 5.0);
        using var held = new Held(c);
        c.F.Rig.XvtrDrivePowerCentiDbm = -500;
        Drain(c);
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=-5.00"));         // positive control: the lowering went
        typeof(Xvtr).GetField("_maxPower", Any)!.SetValue(x, 5.0);      // the old report lands
        c.F.Rig.XvtrDrivePowerCentiDbm = 300;
        Drain(c);
        Assert.Equal(0, Sent(c, "xvtr set 0 max_power=3.00"));
    }

    [Fact]
    public void A_raw_drive_on_a_transverter_the_radio_does_not_hold_is_refused_while_the_check_holds()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        Assert.NotNull(c.F.Rig.CheckHoldingTransmitterWhy());
        Assert.NotNull(CheckPowerClaim.TransverterDriveGoingOut(c.F.Vendor.Radio, 3, -10.0, "a direction test"));
    }

    [Fact]
    public void Control_with_no_check_a_raised_drive_goes()
    {
        using var c = new RadioCase();
        Transverter(c, 5.0);
        c.F.Rig.XvtrDrivePowerCentiDbm = 1000;
        Drain(c);
        Assert.Equal(1, Sent(c, "xvtr set 0 max_power=10.00"));
    }

    [Theory]
    [InlineData("xvtr set 2 max_power=-3.50", 2, -3.5)]
    [InlineData("xvtr set 0 max_power=10.00", 0, 10.0)]
    public void A_drive_command_is_classified_with_its_transverter_and_dBm(string command, int index, double dbm)
    {
        var change = CheckPowerClaim.PowerRoute.Classify(command);
        Assert.NotNull(change);
        Assert.Equal(index, change!.Value.DriveIndex);
        Assert.Equal(dbm, change.Value.Drive);
        Assert.Equal("a transverter's drive", change.Value.Other);        // still a power change for an open claim
    }

    // ── The Dummy Load ──────────────────────────────────────────────────────

    [Fact]
    public void Codexs_Dummy_Load_engage_goes_while_the_check_holds()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        c.F.Rig.DummyLoadMode = true;
        Drain(c);
        Assert.True(c.F.Rig.DummyLoadMode);
        Assert.Equal(1, Sent(c, "transmit set rfpower=0"));
        Assert.Equal(1, Sent(c, "transmit set tunepower=0"));
    }

    [Fact]
    public void A_Dummy_Load_release_is_refused_while_the_check_holds_and_goes_after()
    {
        using var c = new RadioCase();
        c.F.Rig.XmitPower = 5;
        c.F.Rig.TunePower = 5;
        Drain(c);
        c.F.Rig.DummyLoadMode = true;                                    // saved 5 and 5, under the check's 10
        Drain(c);
        Assert.True(c.F.Rig.DummyLoadMode);
        using (var held = new Held(c))
        {
            int rf5 = Sent(c, "transmit set rfpower=5");
            c.F.Rig.DummyLoadMode = false;
            Drain(c);
            Assert.True(c.F.Rig.DummyLoadMode);                          // never half applied
            Assert.Equal(rf5, Sent(c, "transmit set rfpower=5"));
        }
        c.F.Rig.DummyLoadMode = false;                                   // control: after the hold it goes
        Drain(c);
        Assert.False(c.F.Rig.DummyLoadMode);
    }
}
