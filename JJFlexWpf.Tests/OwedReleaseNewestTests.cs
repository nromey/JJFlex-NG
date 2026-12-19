using System;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1442, repair round 9: an owed release is never lost to a later stop, or
/// to a request that never went out. Codex's re-check of round 8 proved four
/// schedules on this fake transport. Two Tune stops during one other
/// station's transmission wrote no tune off after Ready. A second F12 after
/// new CW text wrote no clear. A Tune asked and revoked before its writer
/// voided an owed xmit 0. And a Tune asked while a revoked tune's clean-up was
/// queued voided that clean-up although it wrote nothing itself, leaving the
/// Tune carrier button reading a stale cache as ours. The rule now: the
/// newest obligation is kept, and only a request that reached the bytes
/// voids one.
/// </summary>
/// <remarks>
/// <b>Windowless.</b> Every test asserts
/// <see cref="NoiseReductionPerChannelTests.AssertWindowless"/>, that the run
/// is silenced and that settings are isolated. The radio is a vendored
/// <see cref="Radio"/> on a fake transport that writes nowhere
/// (<see cref="ReportingRadio"/>), its queue run by hand. No window, dialog
/// or button is built.
/// </remarks>
public sealed class OwedReleaseNewestTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const uint OtherStation = 0x7777;

    private readonly ReportingRadio _r = new();

    public OwedReleaseNewestTests()
    {
        Lexicon.Load(Lexicon.Partitions);
        _r.Rig.SuppressSpeech = true;
        _r.QueueByHand();
    }

    public void Dispose() => _r.Dispose();

    private static void AssertTheDeskIsSafe()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
    }

    private void TxClient(uint handle) => typeof(Radio).GetField("_txClientHandle", Any)!.SetValue(_r.Radio, handle);

    private void AnotherStationReportsTransmitting()
    {
        TxClient(OtherStation);
        _r.Interlock(InterlockState.Transmitting);
    }

    private void TheOtherCarrierEnds()
    {
        TxClient(0);
        _r.Interlock(InterlockState.Ready);
    }

    private static string Command(string written) => written.Substring(written.IndexOf('|') + 1).Trim();

    private int WrittenCount(string command)
    {
        lock (_r.Transport.Written)
            return _r.Transport.Written.Count(w => Command(w) == command);
    }

    private int IndexOf(string command)
    {
        lock (_r.Transport.Written)
            return _r.Transport.Written.FindIndex(w => Command(w) == command);
    }

    private int Owed => (int)typeof(FlexBase).GetProperty("OwedOwnReleases", Any)!.GetValue(_r.Rig)!;

    // ── Schedule 1: two Tune stops during one other station's transmission ──

    private void OurTuneIsUp()
    {
        _r.Interlock(InterlockState.Ready);
        _r.Rig.TxTune = true;
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("transmit tune 1"));                    // control: our tune went out
    }

    [Fact]
    public void Two_tune_stops_during_one_other_stations_carrier_still_send_the_tune_off()
    {
        AssertTheDeskIsSafe();
        OurTuneIsUp();
        AnotherStationReportsTransmitting();
        _r.Rig.TxTune = false;                                                // the first stop: refused, owed
        _r.RunQueued();
        Assert.Equal(1, Owed);
        _r.Rig.TxTune = false;                                                // a second stop, the same report holding
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("transmit tune 0"));
        Assert.Equal(1, Owed);                                                // one debt, the newest
        TheOtherCarrierEnds();
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("transmit tune 0"));                    // round 8 wrote none here
        Assert.Equal(0, Owed);
    }

    [Fact]
    public void Control_one_tune_stop_during_the_other_stations_carrier_sends_its_off_once()
    {
        AssertTheDeskIsSafe();
        OurTuneIsUp();
        AnotherStationReportsTransmitting();
        _r.Rig.TxTune = false;
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("transmit tune 0"));
        TheOtherCarrierEnds();
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("transmit tune 0"));
    }

    // ── Schedule 2: a new CW send, then a second F12 ──

    private void CwSentThisConnection()
    {
        typeof(FlexBase).GetField("cwx", Any)!.SetValue(_r.Rig, _r.Radio.GetCWX());
        typeof(FlexBase).GetField("_cwSentThisConnection", Any)!.SetValue(_r.Rig, true);
    }

    /// <summary>The real CW sender, its transmit prerequisite supplied: new text goes out to the fake transport.</summary>
    private void NewCwTextGoesOut(string text)
    {
        _r.MoxCache(true);                                                     // "send only if in transmit mode or VOX is on"
        try { typeof(FlexBase).GetMethod("sendCWString", Any)!.Invoke(_r.Rig, new object[] { text }); }
        finally { _r.MoxCache(false); }
        lock (_r.Transport.Written)
            Assert.Contains(_r.Transport.Written, w => Command(w).StartsWith("cwx send", StringComparison.Ordinal));   // control: it really went
    }

    [Fact]
    public void A_second_F12_after_new_cw_text_still_clears_the_queue()
    {
        AssertTheDeskIsSafe();
        CwSentThisConnection();
        AnotherStationReportsTransmitting();
        _r.Rig.StopCW();                                                      // F12: refused, owed
        _r.RunQueued();
        Assert.Equal(1, Owed);
        NewCwTextGoesOut("TEST");
        _r.Rig.StopCW();                                                      // F12 again, for the new text
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("cwx clear"));
        TheOtherCarrierEnds();
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("cwx clear"));                          // round 8 wrote none here
    }

    [Fact]
    public void Control_new_cw_text_after_a_single_owed_clear_voids_that_clear()
    {
        AssertTheDeskIsSafe();
        CwSentThisConnection();
        AnotherStationReportsTransmitting();
        _r.Rig.StopCW();
        _r.RunQueued();
        NewCwTextGoesOut("TEST");
        TheOtherCarrierEnds();
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("cwx clear"));                          // the new text is what the operator wants sent
    }

    [Fact]
    public void Cw_text_that_never_went_out_does_not_void_an_owed_clear()
    {
        // Only a request that reached the bytes voids one: CW text whose
        // writer failed (a link's socket error) never followed the clear.
        AssertTheDeskIsSafe();
        CwSentThisConnection();
        AnotherStationReportsTransmitting();
        _r.Rig.StopCW();
        _r.RunQueued();
        Assert.Equal(1, Owed);
        _r.Transport.AtTheBytes = m =>
        {
            if (Command(m).StartsWith("cwx send", StringComparison.Ordinal)) throw new System.IO.IOException("test: the link's writer failed");
        };
        _r.MoxCache(true);
        try { typeof(FlexBase).GetMethod("sendCWString", Any)!.Invoke(_r.Rig, new object[] { "TEST" }); }
        catch (TargetInvocationException) { }
        finally { _r.MoxCache(false); _r.Transport.AtTheBytes = null; }
        lock (_r.Transport.Written)
            Assert.DoesNotContain(_r.Transport.Written, w => Command(w).StartsWith("cwx send", StringComparison.Ordinal));   // control: nothing went
        TheOtherCarrierEnds();
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("cwx clear"));                          // round 8 counted the text at its hand-on, and wrote none
    }

    [Fact]
    public void An_owed_cw_clear_is_void_once_a_later_clear_has_gone_out()
    {
        // Codex's source-only window: a later clear finishing ahead of the
        // owed one's queued retry. The retry would clear a second time.
        AssertTheDeskIsSafe();
        CwSentThisConnection();
        AnotherStationReportsTransmitting();
        _r.Rig.StopCW();
        _r.RunQueued();
        Assert.Equal(1, Owed);
        _r.Rig.StopCW();                                                      // queued, not yet run
        TheOtherCarrierEnds();                                                // the owed clear's retry is queued behind it
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("cwx clear"));                          // round 8 wrote two
    }

    // ── Schedule 3: a newer Tune revoked before its writer ──

    private void OurReleaseIsOwed()
    {
        _r.Interlock(InterlockState.Ready);
        _r.Rig.Transmit = true;
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("xmit 1"));                             // control: our key went out
        AnotherStationReportsTransmitting();
        _r.Rig.Transmit = false;
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("xmit 0"));
        Assert.Equal(1, Owed);
    }

    [Fact]
    public void A_newer_tune_revoked_before_its_writer_leaves_an_owed_unkey_standing()
    {
        AssertTheDeskIsSafe();
        OurReleaseIsOwed();
        _r.Rig.TxTune = true;                                                 // asked, and counted as asked
        _r.Rig.RevokeTuneOnsThrough(_r.Rig.TuneOnsAsked, "test: its NotKeyed answer, before its writer ran");
        TheOtherCarrierEnds();
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("transmit tune 1"));                    // control: the newer tune never went out
        Assert.Equal(1, WrittenCount("xmit 0"));                             // round 8 wrote neither
    }

    [Fact]
    public void Control_a_newer_tune_that_really_goes_out_drops_the_owed_unkey()
    {
        AssertTheDeskIsSafe();
        OurReleaseIsOwed();
        _r.Rig.TxTune = true;
        TheOtherCarrierEnds();
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("transmit tune 1"));
        Assert.Equal(0, WrittenCount("xmit 0"));                             // the tune is not cut by the old key's debt
        _r.Rig.TxTune = false;
        _r.RunQueued();
    }

    // ── Schedule 4: a Tune asked while a revoked tune's clean-up is queued ──

    /// <summary>
    /// Our tune ON, revoked at its bytes by its NotKeyed answer, as another
    /// station's report lands: never written, its clean-up off withheld and
    /// owed, and FlexLib's cache reading on for a line never written.
    /// </summary>
    private void ARevokedTuneWhoseCleanUpIsWithheld()
    {
        _r.Interlock(InterlockState.Ready);
        _r.Rig.TxTune = true;
        long thisTune = _r.Rig.TuneOnsAsked;
        bool reached = false;
        _r.Transport.BeforeTheBytes = m =>
        {
            if (reached || Command(m) != "transmit tune 1") return;
            reached = true;
            _r.Rig.RevokeTuneOnsThrough(thisTune, "test: its NotKeyed answer");
            AnotherStationReportsTransmitting();
        };
        try { _r.RunQueued(); }
        finally { _r.Transport.BeforeTheBytes = null; }
        Assert.True(reached, "control: the ON reached its bytes");
        Assert.Equal(0, WrittenCount("transmit tune 1"));
        Assert.Equal(0, WrittenCount("transmit tune 0"));
        // Since Sprint 49's merge into main, FlexLib's own setter puts its tune
        // flag back when its line is refused before any byte (MIGRATION.md item
        // 35), unless a report of the flag arrived since, so this refused ON no
        // longer leaves the cache on by itself. A report that lands between
        // still does, and that stale on is what this guards against, so it is
        // planted in FlexLib's own field.
        _r.Radio.GetType().GetField("_txTune", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_r.Radio, true);
        Assert.True(_r.Radio.TXTune, "control: FlexLib's cache reads on for a line never written");
        Assert.Equal(1, Owed);
    }

    [Fact]
    public void A_tune_asked_while_the_clean_up_is_queued_really_goes_out_after_it()
    {
        AssertTheDeskIsSafe();
        ARevokedTuneWhoseCleanUpIsWithheld();
        TheOtherCarrierEnds();                                                // the clean-up's retry is queued
        _r.Rig.TxTune = true;                                                 // a fresh tune, before the queue drains
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("transmit tune 0"));                    // the clean-up went
        Assert.Equal(1, WrittenCount("transmit tune 1"));                    // and so did the fresh tune; round 8 wrote neither
        Assert.True(IndexOf("transmit tune 0") < IndexOf("transmit tune 1"), "the clean-up first, then the fresh tune");
        Assert.Equal(true, _r.Rig.TuneAskedOrUpWithoutWaiting);              // and it reads as ours because it is
        _r.Rig.TxTune = false;
        _r.RunQueued();
    }

    [Fact]
    public void A_tune_that_wrote_nothing_over_the_stale_cache_does_not_read_as_ours()
    {
        AssertTheDeskIsSafe();
        ARevokedTuneWhoseCleanUpIsWithheld();
        _r.Rig.TxTune = true;                                                 // asked while the other carrier is still up
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("transmit tune 1"));                    // FlexLib's setter saw its own stale cache
        Assert.Equal(false, _r.Rig.TuneAskedOrUpWithoutWaiting);             // round 8 read it as ours
        TheOtherCarrierEnds();
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("transmit tune 0"));                    // the clean-up still stands, and goes
        Assert.Equal(false, _r.Rig.TuneAskedOrUpWithoutWaiting);
    }

    // ── Round 10: a request that never reached its writer continues nothing ──
    //
    // Codex's re-check of round 9: a Tune revoked as NotKeyed while it waited
    // for its writer returned early, and the settle in its finally block then
    // credited it with the EARLIER Tune's ON still up, moving the bytes mark
    // past that Tune's owed off. The off was lost. The same credit was given
    // to a key held before its write. A request continues a carrier of ours
    // only when its own setter ran and nothing refused its bytes.

    [Fact]
    public void A_newer_tune_revoked_before_its_writer_leaves_the_earlier_tunes_owed_off_standing()
    {
        AssertTheDeskIsSafe();
        OurTuneIsUp();
        AnotherStationReportsTransmitting();
        _r.Rig.TxTune = false;                                                // tune A's stop: refused, owed
        _r.RunQueued();
        Assert.Equal(1, Owed);                                                // control: the debt exists before B
        long asked = _r.Rig.TuneOnsAsked;
        _r.Rig.TxTune = true;                                                 // tune B, waiting for its writer
        Assert.Equal(asked + 1, _r.Rig.TuneOnsAsked);                        // control: B was really asked
        _r.Rig.RevokeTuneOnsThrough(_r.Rig.TuneOnsAsked, "test: B's NotKeyed answer, before its writer ran");
        TheOtherCarrierEnds();
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("transmit tune 1"));                    // control: B wrote no second ON
        Assert.Equal(1, WrittenCount("transmit tune 0"));                    // round 9 wrote none: A's off was lost
        Assert.Equal(0, Owed);
    }

    [Fact]
    public void Control_a_newer_tune_whose_setter_ran_over_our_tune_continues_it_and_the_old_off_is_not_sent()
    {
        // The other side of the rule: B reaches its setter, FlexLib's cache
        // still reads our tune A on, so B writes nothing and continues A's
        // carrier, which is what the operator last asked for. A's owed off
        // would cut it.
        AssertTheDeskIsSafe();
        OurTuneIsUp();
        AnotherStationReportsTransmitting();
        _r.Rig.TxTune = false;
        _r.RunQueued();
        Assert.Equal(1, Owed);
        _r.Rig.TxTune = true;                                                 // tune B, not revoked
        TheOtherCarrierEnds();
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("transmit tune 1"));                    // B's setter saw our tune still on
        Assert.Equal(0, WrittenCount("transmit tune 0"));                    // A's off does not cut B
        Assert.Equal(0, Owed);
        _r.Rig.TxTune = false;
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("transmit tune 0"));                    // and B's own stop ends it
    }

    [Fact]
    public void A_newer_key_held_before_its_write_leaves_the_earlier_keys_owed_unkey_standing()
    {
        AssertTheDeskIsSafe();
        OurReleaseIsOwed();
        _r.Rig.Transmit = true;                                               // key B, queued
        _r.Rig.BeginCheckTeardown();                                          // held at its run, never written
        try { _r.RunQueued(); }
        finally { _r.Rig.EndCheckTeardown(); }
        Assert.Equal(1, Owed);                                                // control: A's debt still waits
        TheOtherCarrierEnds();
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("xmit 1"));                             // control: B wrote no ON
        Assert.Equal(1, WrittenCount("xmit 0"));                             // round 9 credited B with A's carrier, and wrote none
        Assert.Equal(0, Owed);
    }

    [Fact]
    public void Control_a_newer_key_released_before_its_write_still_ends_the_carrier_once()
    {
        // The key route kept on purpose: B, stopped by a release of ours
        // before its write, stands for A's carrier (the takeover's falling
        // tone rests on it), and that release's own debt ends the carrier.
        AssertTheDeskIsSafe();
        OurReleaseIsOwed();
        _r.Rig.Transmit = true;                                               // key B
        _r.Rig.Transmit = false;                                              // released before its write
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("xmit 1"));                             // control: B wrote no ON
        Assert.Equal(0, WrittenCount("xmit 0"));                             // the release is refused too, and owed
        TheOtherCarrierEnds();
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("xmit 0"));
        Assert.Equal(0, Owed);
    }

    [Fact]
    public void Control_a_newer_key_whose_setter_ran_over_our_key_continues_it_and_the_old_unkey_is_not_sent()
    {
        // The key's continuation, as the Tune's above: B runs while the other
        // station's report still holds, FlexLib's cache still reads our key A
        // on, and B writes nothing and continues A's carrier.
        AssertTheDeskIsSafe();
        OurReleaseIsOwed();
        _r.Rig.Transmit = true;                                               // key B, reaches its setter
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("xmit 1"));                             // FlexLib's cache still read our key on
        TheOtherCarrierEnds();
        _r.RunQueued();
        Assert.Equal(0, WrittenCount("xmit 0"));                             // A's owed unkey does not cut B
        Assert.Equal(0, Owed);
        _r.Rig.Transmit = false;
        _r.RunQueued();
        Assert.Equal(1, WrittenCount("xmit 0"));                             // and B's own release ends it
    }
}
