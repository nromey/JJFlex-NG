using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Flex.Smoothlake.FlexLib;
using Radios.Tests.StationConnect;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// Repair round eighteen (#1444, Codex's twenty-first recheck at 44a3d83f): a
/// slice's safety field is known only when the radio has positively reported
/// that key in the object's life. FlexLib's object holds a default until then
/// (receive, 0 MHz, no antenna, owner 0), and the radio's first line for a
/// slice is often partial: on the 8600 (bench 2026-11-08, control-hold.log,
/// 08:24:48.674) slice 0's first line carried mode, filter and AGC only, and
/// the full line with tx=1 came 19 ms later; four probe999 captures began with
/// "pan=0x40000000 mode=CW qsk=1 tx=1" and no frequency, owner or antenna. So
/// FlexLib records which of the four keys each line from the radio carried
/// (Slice.Reported), once the whole line is applied; a line a subscriber
/// interrupts leaves every field it carried unknown; and the check at the bytes
/// and the key's route question read only reported fields. First Codex's probe
/// files as written (red on 44a3d83f: the partial first status in both phases,
/// the throwing status and the real partial first report at the route
/// question; green: the nested, waveform, transverter roster and remove-all
/// controls), then the 8600's real partial-then-complete orders in both
/// phases. In memory only; nothing keys.
/// </summary>
public sealed partial class CommandLineHoldTests
{
    // ── Codex's twenty-first recheck, as written (Review21_*) ───────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Review21_partial_first_status_has_no_designation(bool writtenKey)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        const string cmd = "slice tune 6 7.100000";
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            Assert.Equal(0, Send(radio, cmd));
            c.F.Vendor.Status("slice 6 RF_frequency=14.100000 mode=USB");
            var slice = radio.FindSliceByIndex(6);
            Assert.NotNull(slice);
            Assert.False(slice.IsTransmitSlice);
            var admitted = Send(radio, cmd);
            c.F.Vendor.Status("slice 6 in_use=1 RF_frequency=14.100000 tx=1 txant=ANT1");
            Assert.True(slice.IsTransmitSlice);
            Assert.Equal(0, Send(radio, cmd));
            Assert.Equal(0, admitted);
        }
        finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    [Fact]
    public void Review21_nested_and_overlapping_status_stays_unknown()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        c.F.Vendor.Status("slice 6 in_use=1 RF_frequency=14.100000 tx=0 mode=USB");
        var slice = radio.FindSliceByIndex(6);
        Assert.NotNull(slice);
        Assert.True(CheckPowerClaim.SettledRead(slice, s => s.IsTransmitSlice, out _));
        bool nested = false, concurrent = false;
        System.ComponentModel.PropertyChangedEventHandler callback = (_, e) =>
        {
            if (e.PropertyName != "Freq") return;
            Assert.True(slice.StatusBeingApplied);
            slice.StatusUpdate("tx=1");
            nested = !CheckPowerClaim.SettledRead(slice, s => s.IsTransmitSlice, out _);
            System.Threading.Tasks.Task.Run(() => slice.StatusUpdate("tx=0")).GetAwaiter().GetResult();
            concurrent = !CheckPowerClaim.SettledRead(slice, s => s.IsTransmitSlice, out _);
        };
        slice.PropertyChanged += callback;
        try { slice.StatusUpdate("RF_frequency=14.200000 tx=1"); }
        finally { slice.PropertyChanged -= callback; }
        Assert.True(nested);
        Assert.True(concurrent);
        Assert.False(slice.StatusBeingApplied);
        Assert.Equal(0, slice.StatusSequence & 1);
        Assert.True(CheckPowerClaim.SettledRead(slice, s => s.IsTransmitSlice, out bool tx));
        Assert.True(tx);
    }

    [Fact]
    public void Review21_throwing_existing_status_leaves_partial_word()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        c.F.Vendor.Status("slice 6 in_use=1 RF_frequency=14.100000 tx=0 mode=USB");
        var slice = radio.FindSliceByIndex(6);
        System.ComponentModel.PropertyChangedEventHandler callback = (_, e) =>
        {
            if (e.PropertyName == "Freq") throw new InvalidOperationException("probe status interruption");
        };
        slice.PropertyChanged += callback;
        try { Assert.Throws<InvalidOperationException>(() => slice.StatusUpdate("RF_frequency=14.200000 tx=1")); }
        finally { slice.PropertyChanged -= callback; }
        Assert.False(slice.StatusBeingApplied);
        Assert.False(slice.IsTransmitSlice);
        Assert.False(CheckPowerClaim.SettledRead(slice, s => s.IsTransmitSlice, out _));
    }

    [Fact]
    public void Review21_waveform_first_status_stays_pending()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        c.F.Vendor.Status("slice 6 waveform_status=probe");
        var slice = c.F.Vendor.Radio.FindSliceByIndex(6);
        Assert.NotNull(slice);
        Assert.True(slice.FirstStatusPending);
        Assert.False(slice.StatusBeingApplied);
        Assert.False(CheckPowerClaim.SettledRead(slice, s => s.IsTransmitSlice, out _));
    }

    [Fact]
    public void Review21_real_partial_first_report_is_not_positive_route_evidence()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        HoldRouteOn(held.Claim, c.Tx);
        Assert.Null(RouteRefusalNow(held.Claim));
        // The opening keys of the archived 8600 control-hold.log first slice report, 08:24:48.674.
        // Re-indexed to a newly observed slice; the later complete report supplies our handle.
        c.F.Vendor.Status("slice 6 mode=USB filter_lo=100 filter_hi=2800 agc_mode=med agc_threshold=60 agc_off_level=10 qsk=1 step=100");
        var slice = radio.FindSliceByIndex(6);
        Assert.NotNull(slice);
        var why = RouteRefusalNow(held.Claim);
        c.F.Vendor.Status("slice 6 in_use=1 RF_frequency=14.100000 client_handle=0x" + RigOnVendorRadio.OurHandle.ToString("X8") + " txant=ANT1 tx=1");
        Assert.NotNull(RouteRefusalNow(held.Claim));
        Assert.NotNull(why);
    }

    [Fact]
    public void Review21_ended_and_recreated_transverter_roster_uses_only_living_cache()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        c.F.Vendor.Status("xvtr 3 max_power=5.00");
        var dead = radio.FindXvtrByIndex(3);
        c.F.Vendor.Status("xvtr 3 in_use=0");
        c.F.Vendor.Status("xvtr 3 max_power=-5.00");
        var living = radio.FindXvtrByIndex(3);
        Assert.True(dead.LifeEnded);
        Assert.False(living.LifeEnded);
        var field = typeof(CheckPowerClaim).GetField("_xvtrRoster", Any)!;
        var old = field.GetValue(held.Claim);
        try
        {
            foreach (var roster in new[] { new[] { dead, living }, new[] { living, dead } })
            {
                field.SetValue(held.Claim, roster);
                Assert.Equal(0, Send(radio, "xvtr set 3 max_power=2.00"));
                Assert.NotEqual(0, Send(radio, "xvtr set 3 max_power=-6.00"));
            }
        }
        finally { field.SetValue(held.Claim, old); }
    }

    [Fact]
    public void Review21_remove_all_slices_ends_every_object_and_route()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        HoldRouteOn(held.Claim, c.Tx);
        Assert.Null(RouteRefusalNow(held.Claim));
        var before = radio.SliceList.ToArray();
        Assert.NotEmpty(before);
        var ended = new List<bool>();
        Radio.SliceRemovedEventHandler onRemoved = slice => ended.Add(slice.LifeEnded);
        radio.SliceRemoved += onRemoved;
        try { typeof(Radio).GetMethod("RemoveAllSlices", Any)!.Invoke(radio, null); }
        finally { radio.SliceRemoved -= onRemoved; }
        Assert.Equal(before.Length, ended.Count);
        Assert.All(ended, mark => Assert.True(mark));
        Assert.Empty(radio.SliceList);
        Assert.NotNull(RouteRefusalNow(held.Claim));
    }

    // ── The radio's real partial-then-complete orders ───────────────────────

    /// <summary>Another GUI client's handle, as CheckRouteClaimTests uses.</summary>
    private const uint AnotherClient = 0x0BADBEEF;

    /// <summary>
    /// The 8600's opening lines for a slice (bench 2026-11-08,
    /// control-hold.log, 08:24:48.674 to .676), re-indexed to slice 6 and
    /// trimmed of the noise-reduction keys: mode, filter and AGC, then the
    /// filter's post-demodulation edges, the FM keys and qsk. None carries tx,
    /// RF_frequency, txant or client_handle.
    /// </summary>
    private static readonly string[] EightSixHundredOpening =
    {
        "slice 6 mode=USB filter_lo=100 filter_hi=2800 agc_mode=med agc_threshold=60 agc_off_level=10 qsk=1 step=100 step_list=1,10,50,100,500,1000,2000,3000 nr=0 nr_level=50",
        "slice 6 filter_lo=100 filter_hi=2800 post_demod_low=300 post_demod_high=3300",
        "slice 6 fm_tone_mode=OFF fm_tone_value=67.0 fm_repeater_offset_freq=0.000000 tx_offset_freq=0.000000 repeater_offset_dir=SIMPLEX fm_tone_burst=0 fm_deviation=5000 dfm_pre_de_emphasis=0 post_demod_low=300 post_demod_high=3300 post_demod_bypass=0",
        "slice 6 qsk=0",
    };

    /// <summary>
    /// The 8600's full line that followed 19 ms later (08:24:48.693), re-indexed
    /// and trimmed to the keys FlexLib's slice applies without other objects
    /// (no pan, no active): in_use, RF_frequency, client_handle, txant and tx
    /// among them. <paramref name="owner"/> stands in for the bench's own
    /// handle, so a transmit line here does not also break the claim's report
    /// path.
    /// </summary>
    private static string EightSixHundredFull(int tx, double mhz = 14.1, uint owner = AnotherClient) =>
        "slice 6 in_use=1 sample_rate=24000 RF_frequency=" + mhz.ToString("F6", CultureInfo.InvariantCulture)
        + " client_handle=0x" + owner.ToString("X8", CultureInfo.InvariantCulture)
        + " index_letter=G rit_on=0 rit_freq=0 xit_on=0 xit_freq=0 rxant=ANT1 mode=USB wide=0 filter_lo=100 filter_hi=2800 step=100"
        + " agc_mode=med agc_threshold=65 agc_off_level=10 txant=ANT1 loopa=0 loopb=0 qsk=0 dax_iq_channel=0 dax=0 dax_clients=0 lock=0"
        + " tx=" + tx.ToString(CultureInfo.InvariantCulture) + " audio_level=50 audio_pan=50 audio_mute=0";

    /// <summary>The probe999 captures' first slice line (08:36:17.874 and three more), re-indexed: tx=1, and no frequency, owner or antenna.</summary>
    private const string Probe999Opening = "slice 6 pan=0x40000000 mode=CW qsk=1 tx=1";

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    public void The_8600s_partial_first_lines_refuse_a_tune_while_partial_and_it_is_judged_on_the_radios_word_once_complete(bool writtenKey, int tx)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        var connection = Connection(c);
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            foreach (var line in EightSixHundredOpening)
            {
                c.F.Vendor.Status(line);
                var six = radio.FindSliceByIndex(6);
                Assert.NotNull(six);                                                   // the window: the slice is listed
                Assert.False(six.IsTransmitSlice);                                     // with FlexLib's default
                Assert.Equal(SliceReported.None, six.Reported);
                Assert.Equal(0, Send(radio, "slice tune 6 21.200000"));               // a receive slice's tune would go: refused
                Assert.Equal(0, Send(radio, "slice tune 6 14.150000"));
                Assert.NotNull(Ask(Line(connection, "slice tune 6 21.200000")));
            }
            c.F.Vendor.Status(EightSixHundredFull(tx));
            var slice = radio.FindSliceByIndex(6);
            Assert.Equal(SliceReported.Designation | SliceReported.Frequency | SliceReported.TransmitAntenna | SliceReported.Owner, slice.Reported);
            Assert.Equal(tx == 1, slice.IsTransmitSlice);
            if (tx == 1)
            {
                Assert.Equal(0, Send(radio, "slice tune 6 7.100000"));                 // the transmit slice, another band
                Assert.NotEqual(0, Send(radio, "slice tune 6 14.150000"));             // its own band goes
            }
            else
                Assert.NotEqual(0, Send(radio, "slice tune 6 21.200000"));             // a reported receive slice tunes freely
            Assert.Equal(tx == 1 ? 0 : 1, Sent(c, "slice tune 6 21.200000"));         // nothing refused above reached the radio
        }
        finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_probe999_first_line_names_a_transmit_slice_with_no_frequency_and_even_an_in_band_tune_waits_for_the_frequency(bool writtenKey)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            c.F.Vendor.Status(Probe999Opening);
            var six = radio.FindSliceByIndex(6);
            Assert.NotNull(six);
            Assert.True(six.IsTransmitSlice);                                          // the designation is the radio's word
            Assert.Equal(SliceReported.Designation, six.Reported);                     // and nothing else is
            Assert.Equal(0, Send(radio, "slice tune 6 14.150000"));                   // its band is not known: refused
            // FlexLib's 0 MHz default is in no band, so it refuses by itself; a
            // tune reply's cache is in one, and it is still not the radio's report.
            six.AcceptTuneReply(14.1);
            Assert.Equal(14.1, six.Freq);
            Assert.Equal(SliceReported.Designation, six.Reported);
            Assert.Equal(0, Send(radio, "slice tune 6 14.150000"));
            c.F.Vendor.Status(EightSixHundredFull(1));
            Assert.NotEqual(0, Send(radio, "slice tune 6 14.150000"));                 // complete: judged on the radio's word
            Assert.Equal(0, Send(radio, "slice tune 6 7.100000"));
        }
        finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_slice_recreated_at_an_index_starts_with_nothing_reported_whatever_the_old_object_had(bool writtenKey)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            c.F.Vendor.Status(EightSixHundredFull(0));
            var old = radio.FindSliceByIndex(6);
            Assert.NotEqual(0, Send(radio, "slice tune 6 21.200000"));                 // positive control: reported receive
            c.F.Vendor.Status("slice 6 in_use=0");
            c.F.Vendor.Status(EightSixHundredOpening[0]);
            var again = radio.FindSliceByIndex(6);
            Assert.NotSame(old, again);
            Assert.Equal(SliceReported.None, again.Reported);
            Assert.Equal(0, Send(radio, "slice tune 6 21.200000"));
        }
        finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    // ── The key's route question ────────────────────────────────────────────

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    public void The_keys_route_question_refuses_while_another_slices_designation_or_owner_is_unreported_then_judges_the_radios_word(bool writtenKey, int tx)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            HoldRouteOn(held.Claim, c.Tx);
            Assert.Null(RouteRefusalNow(held.Claim));                                  // positive control: the route stands
            foreach (var line in EightSixHundredOpening)
            {
                c.F.Vendor.Status(line);
                var why = RouteRefusalNow(held.Claim);
                Assert.True(why != null && why.Contains("designation is not yet known"), "the route stood with slice 6's designation unreported: " + why);
            }
            if (tx == 1)
            {
                // The probe999 order: the designation reported, the owner not yet.
                c.F.Vendor.Status(Probe999Opening);
                var why = RouteRefusalNow(held.Claim);
                Assert.True(why != null && why.Contains("not proven another client's"), "an unowned transmit slice was read as another client's: " + why);
            }
            c.F.Vendor.Status(EightSixHundredFull(tx));
            Assert.Null(RouteRefusalNow(held.Claim));                                  // another client's slice, or a receive one: ordinary
            // And the same complete line naming this client is ours: the transmitter may have moved.
            c.F.Vendor.Status(EightSixHundredFull(tx, owner: RigOnVendorRadio.OurHandle));
            if (tx == 1) Assert.NotNull(RouteRefusalNow(held.Claim));
            else Assert.Null(RouteRefusalNow(held.Claim));
        }
        finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_route_slices_own_designation_and_antenna_must_be_reported_for_the_route_to_stand(bool writtenKey)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        const SliceReported all = SliceReported.Designation | SliceReported.Frequency | SliceReported.TransmitAntenna | SliceReported.Owner;
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            HoldRouteOn(held.Claim, c.Tx);
            Assert.Null(RouteRefusalNow(held.Claim));                                  // positive control: the route stands
            VendorRadioFixture.MarkReported(c.Tx, all & ~SliceReported.TransmitAntenna);
            Assert.Equal("XVTA", c.Tx.TXAnt);                                          // the value is right; it is not the radio's word
            Assert.NotNull(RouteRefusalNow(held.Claim));
            c.F.Vendor.Status("slice 1 txant=XVTA");
            Assert.Null(RouteRefusalNow(held.Claim));
            VendorRadioFixture.MarkReported(c.Tx, all & ~SliceReported.Designation);
            Assert.True(c.Tx.IsTransmitSlice);
            Assert.NotNull(RouteRefusalNow(held.Claim));
            c.F.Vendor.Status("slice 1 tx=1");
            Assert.Null(RouteRefusalNow(held.Claim));
        }
        finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_interrupted_line_that_carried_the_owner_leaves_another_clients_transmit_slice_unproven_until_the_owner_is_reported_again(bool writtenKey)
    {
        // The owner book and the object's cached handle still agree after the
        // interruption (the handle was applied, the book read the earlier line),
        // so only the object's own evidence can say the handle is not the
        // radio's whole word any more.
        using var c = new RadioCase();
        using var held = new Held(c);
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            HoldRouteOn(held.Claim, c.Tx);
            c.F.Vendor.Status(EightSixHundredFull(1, 7.1));
            var six = c.F.Vendor.Radio.FindSliceByIndex(6);
            Assert.Null(RouteRefusalNow(held.Claim));                                  // positive control: another client's, ordinary
            PropertyChangedEventHandler interrupt = (_, e) =>
            {
                if (e.PropertyName == "Freq") throw new InvalidOperationException("a subscriber interrupts the status");
            };
            six.PropertyChanged += interrupt;
            try { Assert.ThrowsAny<Exception>(() => c.F.Vendor.Status("slice 6 client_handle=0x" + AnotherClient.ToString("X8") + " RF_frequency=7.150000")); }
            finally { six.PropertyChanged -= interrupt; }
            Assert.Equal(AnotherClient, six.ClientHandle);                             // the handle the book also holds
            Assert.Equal(SliceReported.Designation | SliceReported.TransmitAntenna, six.Reported);
            var why = RouteRefusalNow(held.Claim);
            Assert.True(why != null && why.Contains("not proven another client's"), "an owner the radio's word no longer vouches for was trusted: " + why);
            c.F.Vendor.Status("slice 6 client_handle=0x" + AnotherClient.ToString("X8"));
            Assert.Null(RouteRefusalNow(held.Claim));
        }
        finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    // ── A status a subscriber interrupts ────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_radio_line_a_subscriber_interrupts_leaves_every_field_it_carried_unknown_until_the_radio_reports_it_again(bool writtenKey)
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        try
        {
            if (writtenKey) IntoTheWrittenKeyPhase(c, held);
            c.F.Vendor.Status(EightSixHundredFull(0));
            var six = radio.FindSliceByIndex(6);
            Assert.NotEqual(0, Send(radio, "slice tune 6 21.200000"));                 // positive control: reported receive
            PropertyChangedEventHandler interrupt = (_, e) =>
            {
                if (e.PropertyName == "Freq") throw new InvalidOperationException("a subscriber interrupts the status");
            };
            six.PropertyChanged += interrupt;
            try { Assert.ThrowsAny<Exception>(() => c.F.Vendor.Status("slice 6 RF_frequency=7.100000 tx=1")); }
            finally { six.PropertyChanged -= interrupt; }
            // The span came back down, and the object is torn: the frequency applied, the designation not.
            Assert.False(six.StatusBeingApplied);
            Assert.Equal(0, six.StatusSequence & 1);
            Assert.Equal(7.1, six.Freq);
            Assert.False(six.IsTransmitSlice);
            // Every field the line carried is unknown; the two it did not carry are still the radio's word.
            Assert.Equal(SliceReported.TransmitAntenna | SliceReported.Owner, six.Reported);
            Assert.Equal(0, Send(radio, "slice tune 6 21.200000"));                   // the torn "receive" is not read
            c.F.Vendor.Status("slice 6 tx=1");
            Assert.Equal(0, Send(radio, "slice tune 6 7.150000"));                    // designation again; frequency still not
            c.F.Vendor.Status("slice 6 RF_frequency=7.100000");                       // equal to the cache, and still a report
            Assert.NotEqual(0, Send(radio, "slice tune 6 7.150000"));
            Assert.Equal(0, Send(radio, "slice tune 6 21.200000"));
        }
        finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    [Fact]
    public void A_new_slices_first_line_interrupted_leaves_it_with_nothing_reported()
    {
        using var c = new RadioCase();
        using var held = new Held(c);
        var radio = c.F.Vendor.Radio;
        Slice? created = null;
        PropertyChangedEventHandler interrupt = (_, e) =>
        {
            if (e.PropertyName == "Freq") throw new InvalidOperationException("a subscriber interrupts the first status");
        };
        PropertyChangedEventHandler onList = (_, e) =>
        {
            if (e.PropertyName != "SliceList" || created != null) return;
            created = radio.SliceList.FirstOrDefault(s => s.Index == 6);
            if (created != null) created.PropertyChanged += interrupt;
        };
        radio.PropertyChanged += onList;
        try { Assert.ThrowsAny<Exception>(() => c.F.Vendor.Status(EightSixHundredFull(0))); }
        finally { radio.PropertyChanged -= onList; if (created != null) created.PropertyChanged -= interrupt; }
        Assert.NotNull(created);
        Assert.False(created!.StatusBeingApplied);
        Assert.Equal(SliceReported.None, created.Reported);
        Assert.Equal(0, Send(radio, "slice tune 6 21.200000"));
    }

    // ── What is not a radio report ──────────────────────────────────────────

    [Fact]
    public void Optimistic_caches_a_tune_reply_and_a_status_applied_outside_the_parser_never_make_a_field_known()
    {
        using var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        c.F.Vendor.Status(EightSixHundredOpening[0] + " lock=0");   // FlexLib's setters refuse a locked slice, its default
        var six = radio.FindSliceByIndex(6);
        Assert.Equal(SliceReported.None, six.Reported);
        // No echo: the fixture's radio would otherwise report each "slice set" back.
        var respond = c.F.Vendor.Transport.CommandWritten;
        c.F.Vendor.Transport.CommandWritten = null;
        try
        {
            six.Freq = 14.2;                                       // the Freq setter's after-write cache
            Assert.Equal(1, c.F.Vendor.Transport.Commands.Count(x => x.StartsWith("slice tune 6 14.200000")));   // positive control: it was written
            Assert.Equal(14.2, six.Freq);                          // and cached after its write
            six.AcceptTuneReply(14.25);                            // a tune's accepted reply
            six.IsTransmitSlice = false;                           // the designation setter's cache
            six.TXAnt = "ANT1";                                    // the antenna setter's cache
            six.StatusUpdate("tx=0 RF_frequency=14.250000 txant=ANT1 client_handle=0x" + AnotherClient.ToString("X8"));   // a status applied by a caller, not the parser
            Assert.Equal(14.25, six.Freq);
            Assert.Equal(SliceReported.None, six.Reported);
        }
        finally { c.F.Vendor.Transport.CommandWritten = respond; }
        using var held = new Held(c);
        try
        {
            Assert.Equal(0, Send(radio, "slice tune 6 21.200000"));
            c.F.Vendor.Status("slice 6 tx=0");                      // the radio's own word
            Assert.Equal(SliceReported.Designation, six.Reported);
            Assert.NotEqual(0, Send(radio, "slice tune 6 21.200000"));
        }
        finally { c.F.Rig.Transmit = false; Drain(c); }
    }

    [Fact]
    public void FlexLibs_evidence_is_read_from_the_line_as_the_vendor_reads_it_and_recorded_only_once_the_line_is_applied()
    {
        // Positive controls for the evidence itself, so a test above cannot be
        // passing because a bit is never set, or always set.
        using var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        Slice? created = null;
        var inside = new List<SliceReported>();
        PropertyChangedEventHandler during = (_, e) => inside.Add(created!.Reported);
        PropertyChangedEventHandler onList = (_, e) =>
        {
            if (e.PropertyName != "SliceList" || created != null) return;
            created = radio.SliceList.FirstOrDefault(s => s.Index == 6);
            if (created != null) created.PropertyChanged += during;
        };
        radio.PropertyChanged += onList;
        try { c.F.Vendor.Status(EightSixHundredFull(1)); }
        finally { radio.PropertyChanged -= onList; if (created != null) created.PropertyChanged -= during; }
        Assert.NotEmpty(inside);
        Assert.All(inside, r => Assert.Equal(SliceReported.None, r));          // nothing known while the line is applied
        Assert.Equal(SliceReported.Designation | SliceReported.Frequency | SliceReported.TransmitAntenna | SliceReported.Owner, created!.Reported);
        // Each key alone, as the vendor accepts it; invalid values and words after waveform_status are no report.
        (string Line, SliceReported Expected)[] cases =
        {
            ("tx=0", SliceReported.Designation),
            ("tx=2", SliceReported.None),
            ("TX=1", SliceReported.Designation),
            ("RF_frequency=7.100000", SliceReported.Frequency),
            ("RF_frequency=fast", SliceReported.None),
            ("txant=XVTA", SliceReported.TransmitAntenna),
            ("client_handle=0x0BADBEEF", SliceReported.Owner),
            ("client_handle=nobody", SliceReported.None),
            ("tx=1 waveform_status RF_frequency=7.100000 txant=ANT1", SliceReported.Designation),
            ("mode=USB qsk=1", SliceReported.None),
        };
        int index = 10;
        foreach (var (line, expected) in cases)
        {
            c.F.Vendor.Status("slice " + (index++).ToString(CultureInfo.InvariantCulture) + " " + line);
            Assert.True(expected == radio.FindSliceByIndex(index - 1).Reported, "after \"" + line + "\"");
        }
    }

    // ── Controls ────────────────────────────────────────────────────────────

    [Fact]
    public void Control_outside_a_hold_a_slice_the_radio_has_reported_nothing_of_tunes_as_it_always_did()
    {
        using var c = new RadioCase();
        var radio = c.F.Vendor.Radio;
        c.F.Vendor.Status(EightSixHundredOpening[0]);
        Assert.Equal(SliceReported.None, radio.FindSliceByIndex(6).Reported);
        Assert.NotEqual(0, Send(radio, "slice tune 6 21.200000"));
        c.F.Vendor.Status(Probe999Opening.Replace("slice 6", "slice 7"));
        Assert.NotEqual(0, Send(radio, "slice tune 7 21.200000"));
    }
}
