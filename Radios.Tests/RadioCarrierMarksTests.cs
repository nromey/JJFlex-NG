#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Radios.Listenback;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// The off-air take's "radio keyed" marker comes from the radio's own interlock
/// report (#1444, repair round six, blocking 4): up at TRANSMITTING naming this
/// client, down at the next report of any other state. FlexLib's transmit edge
/// rose on PTT_REQUESTED, before anything was on the air, so a start the radio
/// only acknowledged was marked, and its span measured, as keyed.
/// </summary>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class RadioCarrierMarksTests
{
    private const uint Other = 0x0BADBEEF;
    private static uint Ours => Radios.Tests.StationConnect.RigOnVendorRadio.OurHandle;

    private static string Interlock(string state, uint handle) =>
        "interlock state=" + state + " source=SW tx_client_handle=0x" + handle.ToString("X8");

    private sealed class Marks : IDisposable
    {
        internal readonly RadioCase C = new("carrier-" + Guid.NewGuid().ToString("N"));
        internal readonly List<bool> Edges = new();
        internal readonly RadioCarrierMarks Watch;

        internal Marks()
        {
            Assert.Equal(Ours, C.F.Rig.OwnClientHandle);   // positive control: the rig knows its handle
            Watch = new RadioCarrierMarks(C.F.Vendor.Radio.CurrentCommandConnection, () => C.F.Rig.OwnClientHandle,
                keyed => { lock (Edges) Edges.Add(keyed); });
        }

        internal void Report(string status) => C.F.Vendor.Status(status);

        public void Dispose() { Watch.Dispose(); C.Dispose(); }
    }

    [Fact]
    public void A_start_the_radio_only_acknowledged_with_PTT_REQUESTED_is_never_marked_keyed()
    {
        using var m = new Marks();
        m.Report(Interlock("PTT_REQUESTED", Ours));
        m.Report(Interlock("UNKEY_REQUESTED", Ours));
        m.Report("interlock state=READY");
        Assert.Empty(m.Edges);
        Assert.False(m.Watch.Up);
    }

    [Fact]
    public void Our_TRANSMITTING_rises_and_the_next_report_of_any_other_state_falls()
    {
        using var m = new Marks();
        m.Report(Interlock("PTT_REQUESTED", Ours));
        Assert.Empty(m.Edges);
        m.Report(Interlock("TRANSMITTING", Ours));
        Assert.Equal(new[] { true }, m.Edges);
        m.Report(Interlock("TRANSMITTING", Ours));   // the same carrier, said again
        Assert.Equal(new[] { true }, m.Edges);
        m.Report(Interlock("UNKEY_REQUESTED", Ours));
        m.Report("interlock state=READY");
        Assert.Equal(new[] { true, false }, m.Edges);
    }

    [Fact]
    public void Another_clients_TRANSMITTING_never_rises_and_ends_a_span_of_ours()
    {
        using var m = new Marks();
        m.Report(Interlock("TRANSMITTING", Other));
        Assert.Empty(m.Edges);
        m.Report("interlock state=READY");
        m.Report(Interlock("TRANSMITTING", Ours));
        m.Report(Interlock("TRANSMITTING", Other));
        Assert.Equal(new[] { true, false }, m.Edges);
    }

    // ── The readers: one keying marker per take ───────────────────────────

    private static TakeInspection Take(bool evidence, params (string Source, bool Keyed, long At)[] marks)
    {
        var fields = new List<KeyValuePair<string, string>>();
        if (evidence) fields.Add(new(RadioCarrierMarks.EvidenceKey, RadioCarrierMarks.EvidenceInterlock));
        foreach (var (source, keyed, at) in marks)
            fields.Add(new("keying", System.Text.Json.JsonSerializer.Serialize(new { Source = source, Keyed = keyed, AtPair = at })));
        return new TakeInspection("clean", "", fields);
    }

    /// <summary>
    /// Repair round seven, step 3: the marker asks the one confirmation
    /// predicate, so a TRANSMITTING keyed by a hardware line or a tune carrier,
    /// or a line naming no source, never marks the take radio-keyed, even
    /// naming this client.
    /// </summary>
    [Theory]
    [InlineData("interlock state=TRANSMITTING source=RCA tx_client_handle=0x00000000")]
    [InlineData("interlock state=TRANSMITTING source=RCA")]
    [InlineData("interlock state=TRANSMITTING source=MIC tx_client_handle=OURS")]
    [InlineData("interlock state=TRANSMITTING source=TUNE tx_client_handle=OURS")]
    [InlineData("interlock state=TRANSMITTING tx_client_handle=OURS")]
    public void A_TRANSMITTING_not_keyed_by_the_software_key_never_rises(string line)
    {
        using var m = new Marks();
        m.Report(line.Replace("OURS", "0x" + Ours.ToString("X8")));
        m.Report("interlock state=READY source=");
        Assert.Empty(m.Edges);
        Assert.False(m.Watch.Up);
    }

    [Fact]
    public void A_new_take_whose_radio_never_said_TRANSMITTING_has_no_keyed_span_whatever_the_app_commanded()
    {
        var take = Take(true, ("application-PTT-command", true, 100), ("application-PTT-command", false, 900));
        Assert.Empty(TakeTimeline.KeyedSpans(take, 1000));
    }

    [Fact]
    public void A_new_take_reads_only_the_radios_carrier_marker_and_never_the_legacy_one()
    {
        var take = Take(true,
            (RadioCarrierMarks.LegacySource, true, 50), (RadioCarrierMarks.LegacySource, false, 950),
            (RadioCarrierMarks.Source, true, 200), (RadioCarrierMarks.Source, false, 800));
        var span = Assert.Single(TakeTimeline.KeyedSpans(take, 1000));
        Assert.Equal(200, span.Start);
        Assert.Equal(800, span.End);
    }

    [Fact]
    public void An_old_take_with_no_evidence_fact_is_still_read_by_its_legacy_marker()
    {
        var take = Take(false, (RadioCarrierMarks.LegacySource, true, 50), (RadioCarrierMarks.LegacySource, false, 950));
        var span = Assert.Single(TakeTimeline.KeyedSpans(take, 1000));
        Assert.Equal(50, span.Start);
        Assert.Equal(950, span.End);
    }

    private static async Task<bool> StopAndSay(ListenbackRun run) { await run.StopAsync("test"); return true; }

    // ── On a real off-air take ────────────────────────────────────────────

    /// <summary>
    /// The off-air take itself (#1444, repair round six): the radio only
    /// acknowledges the start, PTT_REQUESTED and then READY, and never says
    /// TRANSMITTING. Before this round FlexLib's transmit edge rose on the
    /// PTT_REQUESTED and the take recorded a radio-keyed span. Created state:
    /// a real off-air take on the in-memory radio, stopped and closed.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // the control: the radio says TRANSMITTING for us
    public async Task An_off_air_take_marks_radio_keyed_only_on_the_radios_TRANSMITTING_for_this_client(bool transmitting)
    {
        using var scope = new RadioConfigStaticsScope(nameof(RadioCarrierMarksTests));
        using var c = new RadioCase();
        var run = await OffAirTakeRestoreOwnerTests.StartOffAir(c);
        c.F.Vendor.Status(Interlock("PTT_REQUESTED", Ours));
        if (transmitting) c.F.Vendor.Status(Interlock("TRANSMITTING", Ours));
        c.F.Vendor.Status(Interlock("UNKEY_REQUESTED", Ours));
        c.F.Vendor.Status("interlock state=READY");
        await c.Pump(StopAndSay(run));

        Assert.Equal(transmitting, run.HasRadioKeying);
        var take = TakeReader.Inspect(run.DirectoryPath);
        long pairs = long.Parse(take.Get("pairs-written") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        if (!transmitting) Assert.Empty(TakeTimeline.KeyedSpans(take, Math.Max(pairs, 1)));
        Assert.Equal(RadioCarrierMarks.EvidenceInterlock, take.Get(RadioCarrierMarks.EvidenceKey));
        var marks = take.Fields.Where(f => f.Key == "keying").Select(f => f.Value).ToList();
        Assert.DoesNotContain(marks, m => m.Contains(RadioCarrierMarks.LegacySource, StringComparison.Ordinal));
        Assert.Equal(transmitting, marks.Any(m => m.Contains(RadioCarrierMarks.Source, StringComparison.Ordinal)
            && m.Contains("\"Keyed\":true", StringComparison.Ordinal)));
    }
}
