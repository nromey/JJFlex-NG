using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using Xunit;
using static Radios.Tests.ListenbackRoundTwoTests;

namespace Radios.Tests;

/// <summary>
/// #1455, the mirror of #1452: a tune flag rise we did not ask for is not ours
/// until the interlock names our handle. Another client's Tune sets our
/// Radio.TXTune (FlexLib's gate is always open for us); on the 8600 it started
/// our tune bookkeeping and was once judged our own key-down, because its
/// `tune=1` line arrived about 30 ms before the interlock line naming it
/// (for-claude/2026-12-17-1452-measurements-bench.md, M3).
/// </summary>
/// <remarks>
/// The real FlexBase on the vendor radio fixture, hearing the radio's property
/// changes as a connection wires it. The Mox rise is judged where the app
/// judges it, on the thread FlexLib raises Mox on, after FlexLib has raised
/// InterlockState (it raises that first).
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public sealed class UnaskedTuneRiseTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private readonly RadioConfigStaticsScope _scope = new(nameof(UnaskedTuneRiseTests));
    private readonly RadioCase _c = new();
    private readonly List<string> _tunerStatus = new();
    private readonly List<FlexBase.CarrierRiseKind> _moxRises = new();
    private int _falls;

    public UnaskedTuneRiseTests()
    {
        var radio = _c.F.Vendor.Radio;
        var binding = new StationConnect.ObservationBindingFor(radio).Binding;
        var handler = typeof(FlexBase).GetMethod("radioPropertyChangedHandler", Any)!;
        radio.PropertyChanged += (s, e) => handler.Invoke(_c.F.Rig, new object[] { s!, e, binding });
        // After the app's handler, as TransmitChange follows it: the Mox rise judged where the app judges it.
        radio.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == "Mox" && radio.Mox) _moxRises.Add(Rig.JudgeCarrierRise().Kind);
        };
        Rig.FlexAntTunerStartStop += arg => _tunerStatus.Add(arg.Status);
        Rig.TuneCarrierFell += _ => _falls++;
    }

    public void Dispose()
    {
        _c.Dispose();
        _scope.Dispose();
    }

    private FlexBase Rig => _c.F.Rig;

    private void Drain()
    {
        while (Rig.q.Count > 0)
            if (Rig.q.Dequeue().Item is FlexBase.FunctionDel action) action();
    }

    private void Status(string body) => _c.F.Vendor.Status(body);

    private static string Hex(uint handle) => "0x" + handle.ToString("X8");

    private const uint Ours = StationConnect.RigOnVendorRadio.OurHandle;
    private const uint Theirs = 0x7679C3EB;

    private bool CycleOpen => (bool)typeof(FlexBase).GetField("_tuneCycleActive", Any)!.GetValue(Rig)!;

    private void Interlock(string state, uint client, string source = "TUNE") =>
        Status("interlock tx_client_handle=" + Hex(client) + " state=" + state + " reason= source=" + source);

    private void TheirTuneFlag(bool on) => Status("transmit tune=" + (on ? "1" : "0"));

    private int Sent(string command) => _c.F.Vendor.Transport.Commands.Count(x => x == command);

    // ---- with history: our own tune before theirs (repair round 2, Codex's unasked check B2) ----

    /// <summary>
    /// Our own Tune, keyed on our handle, then ended BY THE RADIO with no off
    /// of ours (its timeout, a fold, a tuner end): the interlock first, or the
    /// tune flag first. Its release debt outlives it on purpose; its ownership
    /// must not.
    /// </summary>
    private void OurTuneEndedByTheRadio(bool interlockFirst)
    {
        Rig.TxTune = true;
        Drain();
        Assert.Equal(1, Sent("transmit tune 1"));            // control: our ON at the bytes
        Interlock("TRANSMITTING", Ours);
        Assert.True(CycleOpen, "control: our tune's cycle opened");
        Assert.Equal(new[] { FlexBase.CarrierRiseKind.OurOwn }, _moxRises);
        if (interlockFirst)
        {
            Interlock("UNKEY_REQUESTED", Ours);
            Interlock("READY", Ours, "");
            TheirTuneFlag(false);
        }
        else
        {
            TheirTuneFlag(false);
            Interlock("UNKEY_REQUESTED", Ours);
            Interlock("READY", Ours, "");
        }
        Assert.False(CycleOpen, "control: our tune ended on the radio's side");
        Assert.Equal(0, Sent("transmit tune 0"));            // control: no off of ours
        Assert.False(Rig.TuneKeyStranded);
        _moxRises.Clear();
        _tunerStatus.Clear();
    }

    private void AnotherClientsTune()
    {
        TheirTuneFlag(true);
        Assert.True(_c.F.Vendor.Radio.TXTune, "control: their tune set our flag");
        Interlock("PTT_REQUESTED", Theirs);
        Interlock("TRANSMITTING", Theirs);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void After_the_radio_ended_our_tune_another_clients_tune_is_not_ours(bool interlockFirst)
    {
        OurTuneEndedByTheRadio(interlockFirst);
        AnotherClientsTune();
        Assert.True(Rig.TuneRiseHeldAsNotOurs);
        Assert.False(CycleOpen);                              // our cycle did not reopen
        Assert.Empty(_tunerStatus);                           // no FlexAntTunerStartStop of ours
        Assert.Equal(new[] { FlexBase.CarrierRiseKind.AnotherStation }, _moxRises);
    }

    /// <summary>The control: our own explicit off ends our tune, and their Tune after it is not ours.</summary>
    [Fact]
    public void After_our_own_tune_off_another_clients_tune_is_not_ours()
    {
        Rig.TxTune = true;
        Drain();
        Interlock("TRANSMITTING", Ours);
        Rig.TxTune = false;
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));
        Interlock("UNKEY_REQUESTED", Ours);
        Interlock("READY", Ours, "");
        Assert.False(CycleOpen);
        _moxRises.Clear();
        _tunerStatus.Clear();

        AnotherClientsTune();
        Assert.True(Rig.TuneRiseHeldAsNotOurs);
        Assert.False(CycleOpen);
        Assert.Empty(_tunerStatus);
        Assert.Equal(new[] { FlexBase.CarrierRiseKind.AnotherStation }, _moxRises);
    }

    // ---- their tune is not ours to show or stop (repair round 2, Codex's unasked check B1) ----

    private void TheirTuneIsNotOursToShow()
    {
        Assert.True(Rig.TuneRiseHeldAsNotOurs, "control: held as theirs");
        Assert.True(_c.F.Vendor.Radio.TXTune, "control: the radio-wide flag is up");
        Assert.False(Rig.TuneCarrierUp, "control: no carrier of ours");
        Assert.False(Rig.TuneAskedOrUp);
        Assert.Equal(false, Rig.TuneAskedOrUpWithoutWaiting);
        Assert.True(Rig.TuneUpIsAnotherStations);
    }

    [Fact]
    public void Another_clients_tune_with_its_flag_first_is_not_our_tune_to_show_or_stop()
    {
        TheirTuneFlag(true);
        Interlock("TRANSMITTING", Theirs);
        TheirTuneIsNotOursToShow();
    }

    [Fact]
    public void Another_clients_tune_with_the_interlock_first_is_not_our_tune_to_show_or_stop()
    {
        Interlock("PTT_REQUESTED", Theirs);
        TheirTuneFlag(true);
        Interlock("TRANSMITTING", Theirs);
        TheirTuneIsNotOursToShow();
    }

    /// <summary>The window between their flag and the interlock naming them (about 30 ms on the 8600): not ours there either.</summary>
    [Fact]
    public void Another_clients_tune_before_the_interlock_names_anyone_is_not_our_tune_to_show()
    {
        TheirTuneFlag(true);
        Assert.True(Rig.TuneRiseHeldAsNotOurs, "control: held");
        Assert.False(Rig.TuneAskedOrUp);
        Assert.Equal(false, Rig.TuneAskedOrUpWithoutWaiting);
    }

    /// <summary>The control: our own tune is still ours to show and stop, and a held rise the interlock gives us becomes ours.</summary>
    [Fact]
    public void Our_own_tune_and_an_adopted_rise_are_ours_to_show()
    {
        TheirTuneFlag(true);
        Interlock("TRANSMITTING", Ours);
        Assert.False(Rig.TuneRiseHeldAsNotOurs, "control: adopted");
        Assert.True(Rig.TuneAskedOrUp);
        Assert.Equal(true, Rig.TuneAskedOrUpWithoutWaiting);
        Assert.False(Rig.TuneUpIsAnotherStations);
    }

    // ---- their tune's fall is not ours (repair round 2, Codex's unasked check N1) ----

    [Fact]
    public void Another_clients_tune_ending_raises_no_fall_of_ours()
    {
        AnotherClientsTune();
        Assert.True(Rig.TuneRiseHeldAsNotOurs, "control: held as theirs");
        TheirTuneFlag(false);
        Assert.False(_c.F.Vendor.Radio.TXTune, "control: the flag fell");
        Assert.False(Rig.TuneRiseHeldAsNotOurs);
        Assert.Equal(0, _falls);                              // no TuneCarrierFell
        Interlock("UNKEY_REQUESTED", Theirs);
        Interlock("READY", Theirs, "");
        Assert.Equal(0, _falls);
    }

    /// <summary>An ask of ours made while their tune is up survives their fall: its request stands and its ON still goes out.</summary>
    [Fact]
    public void Another_clients_tune_ending_leaves_an_overlapping_ask_of_ours_standing()
    {
        AnotherClientsTune();
        Rig.TxTune = true;                                    // asked, still in the queue
        Assert.True(Asked(), "control: our ask stands");
        TheirTuneFlag(false);
        Assert.True(Asked());
        Assert.Equal(0, _falls);
        Drain();
        Assert.Equal(1, Sent("transmit tune 1"));            // our ON went out once their tune was gone
    }

    /// <summary>The control: our own tune's fall is still our fall.</summary>
    [Fact]
    public void Our_own_tunes_fall_is_still_our_fall()
    {
        Rig.TxTune = true;
        Drain();
        Rig.TxTune = false;
        Drain();
        Assert.Equal(1, _falls);
    }

    /// <summary>The debt itself is kept (#1442, #596): a radio-ended tune leaves its owed-release marker, which only stops counting as ownership.</summary>
    [Fact]
    public void A_radio_ended_tune_keeps_its_release_debt()
    {
        OurTuneEndedByTheRadio(interlockFirst: true);
        Assert.True((bool)typeof(FlexBase).GetField("_ownTuneRequested", Any)!.GetValue(Rig)!);
    }

    // ---- a request that never reached the radio grants nothing (repair round 3, Codex's unasked recheck) ----

    private bool Asked() => (bool)typeof(FlexBase).GetField("_tuneRequested", Any)!.GetValue(Rig)!;

    /// <summary>The next station's ordinary Tune, judged where the app judges it: held, no cycle of ours, their key.</summary>
    private void TheNextStationsTuneIsTheirs()
    {
        _moxRises.Clear();
        _tunerStatus.Clear();
        AnotherClientsTune();
        Assert.True(Rig.TuneRiseHeldAsNotOurs);
        Assert.False(CycleOpen);
        Assert.Empty(_tunerStatus);
        Assert.False(Rig.TuneAskedOrUp);
        Assert.Equal(new[] { FlexBase.CarrierRiseKind.AnotherStation }, _moxRises);
    }

    /// <summary>
    /// Codex's first probe: our Tune press queued, its NotKeyed answer revoking
    /// it before it wrote (#1442), the queue drained with nothing sent. The
    /// request ended there, so the next station's ordinary Tune is theirs.
    /// </summary>
    [Fact]
    public void A_tune_revoked_before_its_bytes_makes_no_later_tune_ours()
    {
        Rig.TxTune = true;
        Assert.True(Asked(), "control: asked");
        Rig.RevokeTuneOnsThrough(Rig.TuneOnsAsked, "the tune's answer was NotKeyed");
        Assert.False(Asked());                                // ended at its revocation
        Drain();
        Assert.Equal(0, Sent("transmit tune 1"));            // control: nothing went out
        Assert.False(Rig.TuneAskedOrUp);
        Interlock("READY", 0, "");
        TheNextStationsTuneIsTheirs();
    }

    /// <summary>Codex's second probe: our Tune still queued when the other station's flag and interlock arrive. An ask not yet at its bytes is not the radio's key.</summary>
    [Fact]
    public void A_tune_still_queued_does_not_make_another_stations_tune_ours()
    {
        Rig.TxTune = true;
        Assert.Equal(0, Sent("transmit tune 1"));            // control: queued, not written
        Assert.True(Asked(), "control: asked");
        AnotherClientsTune();
        Assert.True(Rig.TuneRiseHeldAsNotOurs);
        Assert.False(CycleOpen);
        Assert.Empty(_tunerStatus);
        Assert.Equal(new[] { FlexBase.CarrierRiseKind.AnotherStation }, _moxRises);

        Drain();                                              // their flag still up: FlexLib's setter writes nothing
        Assert.Equal(0, Sent("transmit tune 1"));
        Assert.False(Asked());                                // the no-op is not a successful ON
        Assert.False(Rig.TuneAskedOrUp);
    }

    /// <summary>Codex's third probe: our ask queued over their held Tune, drained while it is still up (a no-op), then their Tune ends. The next one is theirs too.</summary>
    [Fact]
    public void A_no_op_tune_over_their_tune_makes_no_later_tune_ours()
    {
        AnotherClientsTune();
        Assert.True(Rig.TuneRiseHeldAsNotOurs, "control: held as theirs");
        Rig.TxTune = true;
        Assert.True(Rig.TuneAskedOrUp, "control: our ask queued");
        Drain();
        Assert.Equal(0, Sent("transmit tune 1"));
        TheirTuneFlag(false);
        Interlock("UNKEY_REQUESTED", Theirs);
        Interlock("READY", 0, "");
        Drain();
        Assert.False(Rig.TuneAskedOrUp);
        Assert.Equal(0, Sent("transmit tune 1"));
        Assert.False(Asked());
        TheNextStationsTuneIsTheirs();
    }

    /// <summary>The control: an ON that reached the radio still makes its own rise and key ours, and a NotKeyed answer that came after its bytes leaves its request to the writer.</summary>
    [Fact]
    public void A_written_tune_on_is_still_ours_after_a_late_revocation()
    {
        Rig.TxTune = true;
        Drain();
        Assert.Equal(1, Sent("transmit tune 1"));            // control: at the bytes
        Rig.RevokeTuneOnsThrough(Rig.TuneOnsAsked, "the tune's answer was NotKeyed");
        Assert.True(Asked());                                 // not ended: it reached the radio
        Assert.True(CycleOpen);
        Interlock("TRANSMITTING", Ours);
        Assert.Equal(new[] { FlexBase.CarrierRiseKind.OurOwn }, _moxRises);
    }

    /// <summary>The control: our ask still queued with no other client named is not overruled; only a positive identity of another client outranks it.</summary>
    [Fact]
    public void A_queued_ask_with_no_other_client_named_still_judges_a_key_as_ours()
    {
        Rig.TxTune = true;
        Assert.Equal(0, Sent("transmit tune 1"));
        Interlock("TRANSMITTING", Ours, "SW");
        Assert.Equal(new[] { FlexBase.CarrierRiseKind.OurOwn }, _moxRises);
        Drain();
    }

    /// <summary>
    /// #1442's owed release (repair round 4, both of Codex's round 3
    /// rechecks, the unasked one's four-step replay): our tune ended by the
    /// radio, our off and a fresh Tune both queued, another station's Tune
    /// arriving before either runs. Our off is refused over their carrier and
    /// owed; the fresh Tune is a no-op over their flag. That no-op continues
    /// nothing of ours, so the earlier off stays owed and goes out once their
    /// carrier has gone, and never while it is up. The control revokes the
    /// fresh Tune before its writer, which never credited anything.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_no_op_tune_over_their_tune_leaves_an_earlier_owed_off_owed(bool revokeTheFreshTune)
    {
        OurTuneEndedByTheRadio(interlockFirst: true);
        Rig.TxTune = false;                                   // our off, queued
        Rig.TxTune = true;                                    // a fresh Tune, queued behind it
        Assert.Equal(2, Rig.q.Count);
        AnotherClientsTune();
        Assert.True(Rig.TuneRiseHeldAsNotOurs, "control: held as theirs");

        Rig.RunQueuedItem(Rig.q.Dequeue());                   // our off: refused over their carrier
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.Equal(1, Rig.OwedOwnReleases);                 // control: a real owed off
        if (revokeTheFreshTune) Rig.RevokeTuneOnsThrough(Rig.TuneOnsAsked, "the tune's answer was NotKeyed");
        Rig.RunQueuedItem(Rig.q.Dequeue());                   // the fresh Tune: their flag up, FlexLib writes nothing
        Assert.Equal(1, Sent("transmit tune 1"));            // only our earlier one, ever
        Assert.Equal(0, Sent("transmit tune 0"));            // nothing over their carrier
        Assert.False(Asked());
        Assert.Equal(1, Rig.OwedOwnReleases);

        TheirTuneFlag(false);
        Interlock("UNKEY_REQUESTED", Theirs);
        Assert.Equal(0, Sent("transmit tune 0"));            // still theirs
        Interlock("READY", 0, "");
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));            // the owed off, once their carrier has gone
        Assert.Equal(1, Sent("transmit tune 1"));
    }

    /// <summary>
    /// The same with no new rise of the flag (#1455 repair round 5, Codex's
    /// unasked recheck 4's replay): the radio ended our tune with its
    /// interlock and never lowered the flag, so the cache still reads high
    /// when another station keys its Tune over it, and there is no rising
    /// edge to hold as theirs. The interlock positively names them keyed, so
    /// the fresh Tune's no-op is over their carrier: it continues nothing of
    /// ours, and the earlier off stays owed and goes out once they have gone.
    /// </summary>
    [Fact]
    public void A_no_op_tune_over_their_carrier_with_no_new_flag_rise_leaves_an_earlier_owed_off_owed()
    {
        Rig.TxTune = true;
        Drain();
        Assert.Equal(1, Sent("transmit tune 1"));            // control: our ON at the bytes
        Interlock("TRANSMITTING", Ours);
        Interlock("UNKEY_REQUESTED", Ours);
        Interlock("READY", Ours, "");
        Assert.True(_c.F.Vendor.Radio.TXTune, "control: the flag was never lowered");
        Assert.Equal(0, Sent("transmit tune 0"));
        Rig.TxTune = false;                                   // our off, queued
        Rig.TxTune = true;                                    // a fresh Tune, queued behind it
        Assert.Equal(2, Rig.q.Count);
        Interlock("PTT_REQUESTED", Theirs);
        TheirTuneFlag(true);                                  // repeated: no edge
        Interlock("TRANSMITTING", Theirs);
        Assert.False(Rig.TuneRiseHeldAsNotOurs, "control: no rise to hold");
        Assert.NotNull(Rig.AnotherStationsCarrier(_c.F.Vendor.Radio));   // control: positively theirs

        Rig.RunQueuedItem(Rig.q.Dequeue());                   // our off: refused over their carrier
        Assert.Equal(0, Sent("transmit tune 0"));
        Assert.Equal(1, Rig.OwedOwnReleases);                 // control: a real owed off
        Rig.RunQueuedItem(Rig.q.Dequeue());                   // the fresh Tune: the flag up, FlexLib writes nothing
        Assert.Equal(1, Sent("transmit tune 1"));            // only our earlier one, ever
        Assert.Equal(0, Sent("transmit tune 0"));            // nothing over their carrier
        Assert.False(Asked());
        Assert.Equal(1, Rig.OwedOwnReleases);

        TheirTuneFlag(false);
        Interlock("UNKEY_REQUESTED", Theirs);
        Assert.Equal(0, Sent("transmit tune 0"));            // still theirs
        Interlock("READY", 0, "");
        Drain();
        Assert.Equal(1, Sent("transmit tune 0"));            // the owed off, once their carrier has gone
        Assert.Equal(1, Sent("transmit tune 1"));
    }

    /// <summary>
    /// A Tune the command queue refuses, or accepts and then drops unrun when
    /// it closes (repair round 4, Codex's unasked recheck 3): neither runs
    /// the item, so its request ends here, by its ON's number. Nothing was
    /// sent, nothing is asked, and nothing shows a tune of ours.
    /// </summary>
    [Theory]
    [InlineData("admission closed")]
    [InlineData("queue closed after acceptance")]
    public void A_tune_the_queue_refuses_or_drops_ends_its_request(string how)
    {
        try
        {
            if (how == "admission closed")
            {
                Rig.q.MainLoop = false;                       // the queue takes no work
                Rig.TxTune = true;
            }
            else
            {
                Rig.TxTune = true;
                Assert.Equal(1, Rig.q.Count);                 // control: accepted
                Assert.True(Asked(), "control: asked");
                Rig.CloseCommandQueue();                      // dropped unrun
            }
            Assert.Equal(0, Rig.q.Count);
            Assert.Equal(0, Sent("transmit tune 1"));
            Assert.False(Asked());
            Assert.False(Rig.TuneAskedOrUp);
            Assert.False(Rig.TuneAskedOrUpWithoutWaiting);
        }
        finally { Rig.q.MainLoop = true; }
        // The next station's Tune is theirs: no ask of ours stands to claim it.
        TheNextStationsTuneIsTheirs();
    }

    /// <summary>The control: an older Tune's drop, told after a newer Tune was asked, leaves the newer ask and its queued ON standing.</summary>
    [Fact]
    public void An_older_tunes_drop_leaves_a_newer_ask_standing()
    {
        Rig.TxTune = true;
        var older = Rig.q.Dequeue();                          // the older ON, taken off the queue unrun
        Rig.TxTune = true;                                    // a newer Tune, queued
        older.OnDropped!();                                   // the older one's drop is told now
        Assert.True(Asked(), "the newer ask stands");
        Assert.True(Rig.TuneAskedOrUp, "the newer ON is still queued");
        Drain();
        Assert.Equal(1, Sent("transmit tune 1"));            // and it goes out
    }

    // ---- another client's Tune, in either order ----

    /// <summary>The order measured on the 8600: their `tune=1` first, the interlock naming them about 30 ms later.</summary>
    [Fact]
    public void Another_clients_tune_with_its_flag_first_is_not_ours()
    {
        TheirTuneFlag(true);
        Assert.True(_c.F.Vendor.Radio.TXTune, "control: their tune set our flag");
        Assert.True(Rig.TuneRiseHeldAsNotOurs);
        Assert.False(CycleOpen);                              // no tuneStart
        Assert.Empty(_tunerStatus);                           // no FlexAntTunerStartStop

        Interlock("PTT_REQUESTED", Theirs);
        Interlock("TRANSMITTING", Theirs);
        Assert.False(CycleOpen);
        Assert.Empty(_tunerStatus);
        Assert.Equal(new[] { FlexBase.CarrierRiseKind.AnotherStation }, _moxRises);

        TheirTuneFlag(false);
        Interlock("UNKEY_REQUESTED", Theirs);
        Interlock("READY", Theirs, "");
        Assert.False(Rig.TuneRiseHeldAsNotOurs);
        Assert.False(CycleOpen);                              // no tuneResult
        Assert.Empty(_tunerStatus);
        Assert.False(Rig.TuneKeyStranded);
    }

    [Fact]
    public void Another_clients_tune_with_the_interlock_first_is_not_ours()
    {
        Interlock("PTT_REQUESTED", Theirs);
        TheirTuneFlag(true);
        Interlock("TRANSMITTING", Theirs);
        Assert.False(CycleOpen);
        Assert.Empty(_tunerStatus);
        Assert.Equal(new[] { FlexBase.CarrierRiseKind.AnotherStation }, _moxRises);
        TheirTuneFlag(false);
        Assert.False(CycleOpen);
    }

    // ---- a rise the radio keyed for us is ours, in either order ----

    [Fact]
    public void An_unasked_rise_becomes_ours_when_the_interlock_names_our_handle_keyed()
    {
        TheirTuneFlag(true);
        Assert.False(CycleOpen, "control: held");
        Interlock("PTT_REQUESTED", Ours);
        Assert.False(Rig.TuneRiseHeldAsNotOurs);
        Assert.True(CycleOpen);
        Assert.Equal(new[] { "InProgress" }, _tunerStatus);
        Assert.Equal(new[] { FlexBase.CarrierRiseKind.OurOwn }, _moxRises);   // judged with our cycle open
        Interlock("TRANSMITTING", Ours);
        Assert.Single(_tunerStatus);                          // once
    }

    [Fact]
    public void An_unasked_rise_with_the_interlock_already_naming_us_keyed_is_ours_at_once()
    {
        Interlock("TRANSMITTING", Ours);
        TheirTuneFlag(true);
        Assert.False(Rig.TuneRiseHeldAsNotOurs);
        Assert.True(CycleOpen);
        Assert.Equal(new[] { "InProgress" }, _tunerStatus);
    }

    [Fact]
    public void Our_handle_named_while_not_keyed_does_not_make_it_ours()
    {
        TheirTuneFlag(true);
        Interlock("READY", Ours, "");
        Assert.True(Rig.TuneRiseHeldAsNotOurs);
        Assert.False(CycleOpen);
    }

    // ---- a held rise ends ----

    [Fact]
    public void After_the_flag_falls_our_later_key_does_not_adopt_it()
    {
        TheirTuneFlag(true);
        TheirTuneFlag(false);
        Assert.False(Rig.TuneRiseHeldAsNotOurs);
        Interlock("TRANSMITTING", Ours, "SW");
        Assert.False(CycleOpen);
        Assert.Empty(_tunerStatus);
    }

    [Fact]
    public void The_connection_going_ends_it()
    {
        TheirTuneFlag(true);
        typeof(FlexBase).GetMethod("ForgetTuneWrites", Any)!.Invoke(Rig, null);
        Assert.False(Rig.TuneRiseHeldAsNotOurs);
        Interlock("TRANSMITTING", Ours);
        Assert.False(CycleOpen);
    }

    // ---- our own Tune is untouched ----

    /// <summary>Our ON: FlexLib's cache rises at our own write, before any interlock line, and our bookkeeping starts there as it always did.</summary>
    [Fact]
    public void Our_own_tune_starts_its_bookkeeping_at_our_write()
    {
        Rig.TxTune = true;
        Drain();
        Assert.Contains("transmit tune 1", _c.F.Vendor.Transport.Commands);
        Assert.False(Rig.TuneRiseHeldAsNotOurs);
        Assert.True(CycleOpen);
        Assert.Equal(new[] { "InProgress" }, _tunerStatus);
        Interlock("PTT_REQUESTED", Ours);
        Assert.Equal(new[] { FlexBase.CarrierRiseKind.OurOwn }, _moxRises);
    }

    /// <summary>Our own automatic tuner start: the radio reports a tune carrier for the cycle we asked (the 8600 bench at b4016bba), and it is ours with no interlock line yet.</summary>
    [Fact]
    public void Our_own_antenna_tuner_starts_carrier_is_ours()
    {
        typeof(FlexBase).GetField("_FlexTunerType", Any)!.SetValue(Rig, FlexBase.FlexTunerTypes.auto);
        Rig.FlexTunerOn = true;
        TheirTuneFlag(true);
        Assert.False(Rig.TuneRiseHeldAsNotOurs);
        Assert.True(CycleOpen);
        Assert.Contains("InProgress", _tunerStatus);
    }

    /// <summary>Our tune's echo from the radio, after our write, is asked too.</summary>
    [Fact]
    public void Our_own_tunes_echo_is_ours()
    {
        Rig.TxTune = true;
        Drain();
        TheirTuneFlag(true);                                  // the radio's own line for our tune
        Assert.False(Rig.TuneRiseHeldAsNotOurs);
        Assert.True(CycleOpen);
    }
}
