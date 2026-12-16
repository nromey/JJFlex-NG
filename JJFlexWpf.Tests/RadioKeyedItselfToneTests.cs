using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1392: a transmission this station's radio keys on its own (VOX, a foot
/// switch, a hand microphone) gets the same transmit beep as one we key, under
/// the same chirp switch, and its falling tone at the radio's real receive.
/// The traps: the momentary Mox inside every unkey (#957), our own key's echo,
/// and another station's carrier, none of which may beep.
/// </summary>
/// <remarks>
/// <b>Windowless.</b> Every test asserts
/// <see cref="NoiseReductionPerChannelTests.AssertWindowless"/>, that the run is
/// silenced and that settings are isolated. The controller is real, with speech
/// off; the radio is a vendored <see cref="Radio"/> on a fake transport that
/// writes nowhere (<see cref="ReportingRadio"/>). Each rise is judged where
/// production judges it, right after the rig's own Mox bridge on the same
/// thread, and handed to the controller afterwards, as the main window's
/// handler hands it to the UI thread.
/// </remarks>
public sealed class RadioKeyedItselfToneTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private readonly ReportingRadio _r = new();
    private readonly PttSafetyController _controller;

    public RadioKeyedItselfToneTests() : this(chirps: true) { }

    private RadioKeyedItselfToneTests(bool chirps)
    {
        _controller = new PttSafetyController(() => _r.Rig, () => true,
            new PttConfig { ChirpEnabled = chirps, SpeechEnabled = false })
        {
            FallingTonesSubmitted = new(),
            // Decided on the spot, where each test hands the rise over after
            // the radio's line; the settled decision has its own tests below.
            SelfKeyedSettle = TimeSpan.Zero,
        };
        _r.QueueByHand();
    }

    public void Dispose()
    {
        if (_controller.IsTransmitting) _controller.EscapeUnlock();
        _controller.Dispose();
        _r.Dispose();
    }

    private static void AssertTheDeskIsSafe()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
    }

    private string[] Submitted()
    {
        var submitted = _controller.FallingTonesSubmitted!;
        lock (submitted) return submitted.ToArray();
    }

    private static bool Within(int ms, Func<bool> condition)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            if (condition()) return true;
            Thread.Sleep(2);
        }
        return condition();
    }

    private void Vox(bool on) => typeof(Radio).GetField("_simpleVOXEnable", Any)!.SetValue(_r.Radio, on);

    private void Source(PTTSource source) => typeof(Radio).GetField("_pttSource", Any)!.SetValue(_r.Radio, source);

    private void TxClient(uint handle) => typeof(Radio).GetField("_txClientHandle", Any)!.SetValue(_r.Radio, handle);

    private void OurClient(uint handle) => typeof(FlexBase).GetField("clientHandle", Any)!.SetValue(_r.Rig, handle);

    /// <summary>The radio reports a carrier rise, judged where production judges it.</summary>
    private FlexBase.CarrierRise RadioRises()
    {
        _r.VendorMox(true);
        return _r.Rig.JudgeCarrierRise();
    }

    /// <summary>A carrier the radio keyed and let go, with its receive reported after.</summary>
    private void ItEndsAtRealReceive()
    {
        _r.VendorMox(false);
        _r.Interlock(InterlockState.Ready);
        _controller.NoteRadioTransmit(false);
    }

    [Fact]
    public void A_VOX_transmission_beeps_once_and_its_falling_tone_waits_for_real_receive()
    {
        AssertTheDeskIsSafe();
        Vox(true);
        _r.Interlock(InterlockState.Ready);
        var rise = RadioRises();
        Assert.Equal(FlexBase.CarrierRiseKind.NotAsked, rise.Kind);
        _r.Interlock(InterlockState.Transmitting);
        _controller.NoteRadioTransmit(true, rise);

        Assert.Equal(1, _controller.RadioKeyedStartTonesPlayed);
        Assert.True(_controller.ChirpStopOwed, "the falling tone is not owed");
        Thread.Sleep(150);
        Assert.Empty(Submitted());                            // nothing falls while it transmits

        ItEndsAtRealReceive();
        Assert.True(Within(2000, () => Submitted().Length == 1), "the falling tone never played at real receive");
        Assert.Equal(new[] { nameof(EarconPlayer.TxStopTone) }, Submitted());
        Assert.Equal(1, _controller.RadioKeyedStartTonesPlayed);
    }

    [Fact]
    public void A_hand_microphone_or_foot_switch_transmission_beeps_with_VOX_off()
    {
        AssertTheDeskIsSafe();
        Vox(false);
        Source(PTTSource.Mic);
        _r.Interlock(InterlockState.Ready);
        var rise = RadioRises();
        _r.Interlock(InterlockState.Transmitting);
        _controller.NoteRadioTransmit(true, rise);
        Assert.Equal(1, _controller.RadioKeyedStartTonesPlayed);

        ItEndsAtRealReceive();
        Assert.True(Within(2000, () => Submitted().Length == 1));
    }

    [Fact]
    public void The_momentary_Mox_inside_an_unkey_never_beeps_even_when_handled_after_the_radio_is_ready()
    {
        // #957: the radio's unkey batch reads UnkeyRequested, then a momentary
        // Mox:True, Ready, Mox:False. The notification reaches the UI after the
        // Ready, so only a judgement made at the rise can tell.
        AssertTheDeskIsSafe();
        Vox(true);                                            // a cause would be there if it were asked
        _r.Interlock(InterlockState.UnkeyRequested);
        var rise = RadioRises();
        _r.Interlock(InterlockState.Ready);
        _r.VendorMox(false);
        Assert.Equal(FlexBase.CarrierRiseKind.InsideAnUnkey, rise.Kind);
        _controller.NoteRadioTransmit(true, rise);
        _controller.NoteRadioTransmit(false);

        Assert.Equal(0, _controller.RadioKeyedStartTonesPlayed);
        Assert.False(_controller.ChirpStopOwed);
        Thread.Sleep(150);
        Assert.Empty(Submitted());
    }

    [Fact]
    public void Our_own_press_beeps_once_and_the_blip_at_its_unkey_adds_nothing()
    {
        AssertTheDeskIsSafe();
        Vox(true);
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();                                // its own rising chirp, from its own door
        _r.RunQueued();                                       // our ON, written
        var rise = RadioRises();
        Assert.Equal(FlexBase.CarrierRiseKind.OurOwn, rise.Kind);
        _r.Interlock(InterlockState.Transmitting);
        _controller.NoteRadioTransmit(true, rise);

        _controller.PttUp();
        _r.RunQueued();                                       // our OFF, written
        _r.VendorMox(false);
        _r.Interlock(InterlockState.UnkeyRequested);          // the radio's unkey batch
        var blip = RadioRises();
        _r.Interlock(InterlockState.Ready);
        _r.VendorMox(false);
        _controller.NoteRadioTransmit(true, blip);
        _controller.NoteRadioTransmit(false);

        Assert.Equal(0, _controller.RadioKeyedStartTonesPlayed);
        Assert.True(Within(2000, () => Submitted().Length == 1), "our own key-up chirp did not play");
        Thread.Sleep(200);
        Assert.Equal(new[] { nameof(EarconPlayer.TxStopTone) }, Submitted());   // one falling chirp, not two
    }

    [Fact]
    public void Another_stations_carrier_gets_no_transmit_beep()
    {
        AssertTheDeskIsSafe();
        Vox(true);
        Source(PTTSource.Mic);
        OurClient(0x11111111);
        TxClient(0x22222222);
        _r.Interlock(InterlockState.Ready);
        var rise = RadioRises();
        Assert.Equal(FlexBase.CarrierRiseKind.AnotherStation, rise.Kind);
        _controller.NoteRadioTransmit(true, rise);
        Assert.Equal(0, _controller.RadioKeyedStartTonesPlayed);
        Assert.False(_controller.ChirpStopOwed);
    }

    [Fact]
    public void The_same_carrier_on_our_own_client_handle_does_beep()
    {
        // Control for the test above: only the handle differs.
        AssertTheDeskIsSafe();
        Vox(true);
        Source(PTTSource.Mic);
        OurClient(0x11111111);
        TxClient(0x11111111);
        _r.Interlock(InterlockState.Ready);
        var rise = RadioRises();
        _controller.NoteRadioTransmit(true, rise);
        Assert.Equal(1, _controller.RadioKeyedStartTonesPlayed);
    }

    [Fact]
    public void A_carrier_nothing_explains_gets_no_beep()
    {
        AssertTheDeskIsSafe();
        Vox(false);
        Source(PTTSource.SW);
        _r.Interlock(InterlockState.Ready);
        var rise = RadioRises();
        Assert.Equal(FlexBase.CarrierRiseKind.NotAsked, rise.Kind);
        _controller.NoteRadioTransmit(true, rise);
        Assert.Equal(0, _controller.RadioKeyedStartTonesPlayed);
        Assert.False(_controller.ChirpStopOwed);
    }

    [Fact]
    public void A_rise_nobody_judged_gets_no_beep()
    {
        AssertTheDeskIsSafe();
        Vox(true);
        _r.Interlock(InterlockState.Ready);
        _r.VendorMox(true);
        _controller.NoteRadioTransmit(true);
        Assert.Equal(0, _controller.RadioKeyedStartTonesPlayed);
    }

    [Fact]
    public void With_the_transmit_beep_off_the_radio_keying_itself_is_silent()
    {
        AssertTheDeskIsSafe();
        using var quiet = new RadioKeyedItselfToneTests(chirps: false);
        quiet.Vox(true);
        quiet._r.Interlock(InterlockState.Ready);
        var rise = quiet.RadioRises();
        quiet._controller.NoteRadioTransmit(true, rise);
        Assert.Equal(0, quiet._controller.RadioKeyedStartTonesPlayed);
        Assert.False(quiet._controller.ChirpStopOwed);
    }

    /// <summary>
    /// The radio's interlock line, through FlexLib's own parser, with the
    /// app's Mox bridge and the rise's judgement on the parser's thread at the
    /// Mox notification, as production has them (repair round 1). When
    /// <paramref name="midLine"/> is set, the rise is also handed to the
    /// controller right there, before the rest of the line is parsed: the UI
    /// thread running ahead of the reader.
    /// </summary>
    private FlexBase.CarrierRise ParseInterlockLine(string line, bool midLine = false)
    {
        FlexBase.CarrierRise rise = FlexBase.CarrierRise.NotJudged;
        System.ComponentModel.PropertyChangedEventHandler onMox = (_, e) =>
        {
            if (e.PropertyName != "Mox") return;
            typeof(FlexBase).GetMethod("noteRadioMox", Any)!.Invoke(_r.Rig, new object[] { _r.Radio.Mox });
            if (!_r.Radio.Mox) return;
            rise = _r.Rig.JudgeCarrierRise();
            if (midLine) _controller.NoteRadioTransmit(true, rise);
        };
        _r.Radio.PropertyChanged += onMox;
        try
        {
            typeof(Radio).GetMethod("ParseInterlockStatus", Any)!.Invoke(_r.Radio, new object[] { line });
        }
        finally { _r.Radio.PropertyChanged -= onMox; }
        return rise;
    }

    [Fact]
    public void Another_stations_carrier_whose_handle_follows_its_state_gets_no_transmit_beep()
    {
        // Repair round 1, Codex's first blocker: the line says state before
        // tx_client_handle, so FlexLib raises Mox while the handle still reads
        // zero, and the rise is judged NotAsked. The handle is read again from
        // the parsed line before any beep.
        AssertTheDeskIsSafe();
        _controller.SelfKeyedSettle = PttSafetyController.DefaultSelfKeyedSettle;
        Vox(true);                                            // a cause would be there if it were asked
        OurClient(0x11111111);
        _r.Interlock(InterlockState.Ready);
        var rise = ParseInterlockLine("state=TRANSMITTING tx_client_handle=0x22222222 source=SW");
        Assert.Equal(FlexBase.CarrierRiseKind.NotAsked, rise.Kind);   // the trap: judged before the handle
        _controller.NoteRadioTransmit(true, rise);
        Assert.True(Within(2000, () => _controller.SelfKeyedDecisions == 1), "the settled decision never ran");
        Assert.Equal(0, _controller.RadioKeyedStartTonesPlayed);
        Assert.False(_controller.ChirpStopOwed);
    }

    [Fact]
    public void A_rise_handed_over_before_its_line_is_parsed_waits_for_the_owner()
    {
        // The UI thread can run before the reader reaches tx_client_handle.
        // The settle covers it: here the rise is handed over INSIDE the parse.
        AssertTheDeskIsSafe();
        _controller.SelfKeyedSettle = PttSafetyController.DefaultSelfKeyedSettle;
        Vox(true);
        OurClient(0x11111111);
        _r.Interlock(InterlockState.Ready);
        ParseInterlockLine("state=TRANSMITTING tx_client_handle=0x22222222 source=SW", midLine: true);
        Assert.True(Within(2000, () => _controller.SelfKeyedDecisions == 1), "the settled decision never ran");
        Assert.Equal(0, _controller.RadioKeyedStartTonesPlayed);
    }

    [Fact]
    public void The_same_line_order_on_our_own_handle_does_beep_when_handed_over_mid_line()
    {
        // Control for the two above: only the handle differs.
        AssertTheDeskIsSafe();
        _controller.SelfKeyedSettle = PttSafetyController.DefaultSelfKeyedSettle;
        Vox(true);
        OurClient(0x11111111);
        _r.Interlock(InterlockState.Ready);
        ParseInterlockLine("state=TRANSMITTING tx_client_handle=0x11111111 source=SW", midLine: true);
        Assert.True(Within(2000, () => _controller.SelfKeyedDecisions == 1), "the settled decision never ran");
        Assert.Equal(1, _controller.RadioKeyedStartTonesPlayed);
        Assert.True(_controller.ChirpStopOwed);
    }

    [Fact]
    public void A_push_to_talk_press_inside_a_hand_microphone_over_keeps_that_overs_falling_tone()
    {
        // Repair round 1, Codex's second blocker: the press found the radio
        // already transmitting, so its ON was never written and its key never
        // went. The over's falling tone was cleared at the press and could not
        // be paid by our key, so the radio's receive came with no tone.
        AssertTheDeskIsSafe();
        Vox(false);
        Source(PTTSource.Mic);
        _r.Interlock(InterlockState.Ready);
        var rise = RadioRises();
        _r.Interlock(InterlockState.Transmitting);
        _controller.NoteRadioTransmit(true, rise);
        Assert.Equal(1, _controller.RadioKeyedStartTonesPlayed);
        Assert.True(_controller.ChirpStopOwed);

        _controller.PttDown();
        Assert.Equal(0, _controller.KeyDownTonesPlayed);      // one carrier, one rising tone (repair round 2)
        _r.RunQueued();                                       // our ON: the radio already transmits
        _controller.PttUp();
        _r.RunQueued();                                       // our OFF
        Thread.Sleep(150);
        Assert.Empty(Submitted());                            // the hand mic still holds the carrier

        ItEndsAtRealReceive();
        Assert.True(Within(2000, () => Submitted().Length == 1), "the over's falling tone never played at real receive");
        Thread.Sleep(200);
        Assert.Equal(new[] { nameof(EarconPlayer.TxStopTone) }, Submitted());   // one, not two
    }

    [Fact]
    public void A_VOX_send_with_its_own_owed_tone_does_not_beep_twice()
    {
        AssertTheDeskIsSafe();
        Vox(true);
        _r.Interlock(InterlockState.Ready);
        _controller.TonesOnVoxEdges();                        // a send released to VOX owes its own tone
        var rise = RadioRises();
        _controller.NoteRadioTransmit(true, rise);
        Assert.Equal(1, _controller.ElsewhereStartTonesPlayed);
        Assert.Equal(0, _controller.RadioKeyedStartTonesPlayed);
    }

    // ── Repair round 2 (Codex's re-check of #1392) ──

    [Fact]
    public void Control_a_press_with_no_over_up_plays_its_own_rising_tone()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        Assert.Equal(1, _controller.KeyDownTonesPlayed);
        _controller.PttUp();
    }

    [Fact]
    public void A_press_inside_an_over_nothing_sounded_still_plays_its_rising_tone()
    {
        // An over the radio keyed that got no beep of its own (nothing explains
        // it: no hardware source, VOX off) has no carried tone; our press is
        // then the only rising tone the operator hears.
        AssertTheDeskIsSafe();
        Vox(false);
        _r.Interlock(InterlockState.Ready);
        var rise = RadioRises();
        _r.Interlock(InterlockState.Transmitting);
        _controller.NoteRadioTransmit(true, rise);
        Assert.Equal(0, _controller.RadioKeyedStartTonesPlayed);
        _controller.PttDown();
        Assert.Equal(1, _controller.KeyDownTonesPlayed);
    }

    [Fact]
    public void A_local_rise_judged_on_a_stale_foreign_handle_still_beeps_once_its_line_names_us()
    {
        // The previous carrier was another station's; its handle is still cached
        // at Ready when our own hand-mic line arrives, state before handle.
        AssertTheDeskIsSafe();
        _controller.SelfKeyedSettle = PttSafetyController.DefaultSelfKeyedSettle;
        Vox(true);
        OurClient(0x11111111);
        TxClient(0x22222222);
        _r.Interlock(InterlockState.Ready);
        var rise = ParseInterlockLine("state=TRANSMITTING tx_client_handle=0x11111111 source=SW");
        Assert.Equal(FlexBase.CarrierRiseKind.AnotherStation, rise.Kind);   // the stale handle, read at the state token
        _controller.NoteRadioTransmit(true, rise);
        Assert.True(Within(2000, () => _controller.SelfKeyedDecisions == 1), "the settled decision never ran");
        Assert.Equal(1, _controller.RadioKeyedStartTonesPlayed);
        Assert.True(_controller.ChirpStopOwed);
    }
}
