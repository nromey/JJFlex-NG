using System;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;
using Radios.Tests.StationConnect;

namespace Radios.Tests;

/// <summary>
/// FlexLib's Mox cache, put back after an ordinary key of ours whose bytes
/// were refused, respects a newer radio report (#1444, repair round ten,
/// Codex's thirteenth recheck, blocking 4b). See <c>FlexBase.MoxPutBack.cs</c>.
/// </summary>
/// <remarks>
/// On the in-memory 8600 (<see cref="RadioCase"/>). The setter's cache-on is
/// stood in for by writing FlexLib's own field, as its setter does before it
/// sends; nothing is written to a radio.
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class MoxPutBackTests : IDisposable
{
    private readonly RadioConfigStaticsScope _scope = new(nameof(MoxPutBackTests));
    public void Dispose() => _scope.Dispose();

    private static void CacheMoxOn(Radio radio) =>
        typeof(Radio).GetField("_mox", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(radio, true);

    [Fact]
    public void Every_FlexLib_private_the_put_back_reads_is_present()
    {
        // If a FlexLib update renames one, the put-back leaves the cache on and
        // says so; this is where that is found first.
        Assert.True(FlexBase.MoxPutBackReady);
    }

    [Fact]
    public void With_no_report_since_the_cache_goes_back_to_off_and_nothing_is_sent()
    {
        using var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        long before = FlexBase.MoxReportsOf(radio);
        Assert.True(before >= 0);
        CacheMoxOn(radio);
        int written = c.F.Vendor.Transport.Commands.Count;
        string done = FlexBase.PutMoxCacheBack(radio, before);
        Assert.False(radio.Mox, done);
        Assert.Equal(written, c.F.Vendor.Transport.Commands.Count);
    }

    [Theory]
    [InlineData("interlock state=TRANSMITTING source=RCA", true)]       // a hardware line keyed: the radio's word, on
    [InlineData("interlock state=TRANSMITTING source=SW", true)]
    [InlineData("interlock state=READY", false)]                        // unchanged state, skipped by FlexLib: still off
    public void A_report_since_stands_as_the_radios_word(string report, bool on)
    {
        using var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        long before = FlexBase.MoxReportsOf(radio);
        CacheMoxOn(radio);
        c.F.Vendor.Status(report);
        Assert.True(FlexBase.MoxReportsOf(radio) > before);              // positive control: FlexLib counted it
        Assert.True(radio.Mox);                                          // and the cache reads on either way
        int written = c.F.Vendor.Transport.Commands.Count;
        string done = FlexBase.PutMoxCacheBack(radio, before);
        Assert.Equal(on, radio.Mox);
        Assert.Contains("newer radio report", done);
        Assert.Equal(written, c.F.Vendor.Transport.Commands.Count);
    }

    [Fact]
    public void An_unreadable_count_leaves_the_cache_on_and_says_so()
    {
        using var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        CacheMoxOn(radio);
        string done = FlexBase.PutMoxCacheBack(radio, -1);
        Assert.True(radio.Mox);
        Assert.Contains("left as it was", done);
    }
}
