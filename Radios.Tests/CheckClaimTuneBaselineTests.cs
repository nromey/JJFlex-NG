using System;
using System.Collections.Generic;
using Flex.Smoothlake.FlexLib;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// The check's power claim takes its tune baseline from the radio's own word
/// (#1444, repair round five). It used to take FlexLib's cached tune power as
/// it opened, which can be stale, or a value a setter cached before the radio
/// answered: so a tune write EQUAL to that cache passed as "the power it
/// holds", although nothing says the radio was ever at it. Now, until the
/// radio reports its tune power on the claim's connection, any tune write
/// breaks the claim; once it has, a write of the reported value does not.
/// </summary>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class CheckClaimTuneBaselineTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(CheckClaimTuneBaselineTests));
    public void Dispose() => _scope.Dispose();

    /// <summary>An accepted, armed claim at transmit power 1, opened on a radio whose FlexLib cache says tune power 10.</summary>
    private static (RadioCase C, CheckPowerClaim Claim) Opened()
    {
        var c = new RadioCase("tune-" + Guid.NewGuid().ToString("N"));
        c.F.Vendor.Status("transmit rfpower=50 tunepower=10");
        Assert.Equal(10, c.F.Vendor.Radio.TunePower);   // the cache the old baseline read
        var claim = new CheckPowerClaim(c.F.Rig, c.F.Vendor.Radio, c.F.Vendor.Radio.CurrentCommandConnection, "tune baseline test");
        claim.OwnPowerSent(1);
        claim.Arm(readingMustAgree: false);
        Assert.Null(c.F.Rig.CheckPowerClaimRefusal(claim));
        return (c, claim);
    }

    private static void Drain(RadioCase c)
    {
        while (c.F.Rig.q.Count > 0) if (c.F.Rig.q.Dequeue().Item is FlexBase.FunctionDel action) action();
    }

    [Fact]
    public void A_tune_write_equal_to_FlexLibs_stale_cache_breaks_the_claim()
    {
        var (c, claim) = Opened();
        using var _ = c;

        // The app's own write, as another of its features makes one (the
        // setter outside any scope only notes an operator change; FlexLib then
        // skips a value equal to its cache, so nothing would be sent at all).
        using (c.F.Rig.AppInitiatedSettingChanges()) c.F.Rig.TunePower = 10;
        Drain(c);

        Assert.NotNull(c.F.Rig.CheckPowerClaimRefusal(claim));
        claim.Close();
    }

    [Fact]
    public void A_raw_tune_command_equal_to_the_cache_breaks_the_claim()
    {
        var (c, claim) = Opened();
        using var _ = c;

        FlexBase.SendReplyCommandNoticed(c.F.Vendor.Radio, (_, _, _) => { }, "transmit set tunepower=10", "a raw tune command");

        Assert.NotNull(c.F.Rig.CheckPowerClaimRefusal(claim));
        claim.Close();
    }

    [Fact]
    public void Control_once_the_radio_reports_its_tune_power_a_write_of_that_value_keeps_the_claim()
    {
        var (c, claim) = Opened();
        using var _ = c;
        c.F.Vendor.Status("transmit tunepower=10");   // the radio's own word, after the claim opened

        FlexBase.SendReplyCommandNoticed(c.F.Vendor.Radio, (_, _, _) => { }, "transmit set tunepower=10", "the same tune power");

        Assert.Null(c.F.Rig.CheckPowerClaimRefusal(claim));
        FlexBase.SendReplyCommandNoticed(c.F.Vendor.Radio, (_, _, _) => { }, "transmit set tunepower=11", "another tune power");
        Assert.NotNull(c.F.Rig.CheckPowerClaimRefusal(claim));   // and a different one still breaks it
        claim.Close();
    }
}
