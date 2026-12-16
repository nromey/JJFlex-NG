using System;
using System.Collections.Generic;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1419: when the radio refuses our push to talk or our lock, the operator
/// is told why, once, instead of "Transmitting" and the transmit tone
/// standing. The radio's own warning is said for a key nothing of ours
/// answers, and never beside our own answer.
/// </summary>
/// <remarks>
/// <b>Windowless.</b> Every test asserts
/// <see cref="NoiseReductionPerChannelTests.AssertWindowless"/>, that the run
/// is silenced and that settings are isolated. The controller is real, with
/// speech off; the radio is a vendored <see cref="Radio"/> on a fake transport
/// that writes nowhere (<see cref="ReportingRadio"/>). The transmit health
/// tick that steps the watch is a dispatcher timer, so the tests step it by
/// hand, on a clock they move.
/// </remarks>
public sealed class RadioRefusalWatchTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private readonly ReportingRadio _r = new();
    private readonly PttSafetyController _controller;
    private readonly List<string> _said = new();
    private readonly List<string> _radioSaid = new();
    private readonly List<string> _status = new();
    private long _offset;

    public RadioRefusalWatchTests()
    {
        Lexicon.Load(Lexicon.Partitions);
        _controller = new PttSafetyController(() => _r.Rig, () => true,
            new PttConfig { ChirpEnabled = false, SpeechEnabled = false }, _status.Add)
        {
            // Real time plus what the test has waited: the rig's own warning is
            // timed by the real clock, and both must agree.
            RadioRefusalClock = () => Environment.TickCount64 + _offset,
            RadioRefusalSaid = _said.Add,
        };
        _r.Rig.SuppressSpeech = true;
        _r.Rig.RadioRefusalSaid = _radioSaid.Add;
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

    private void Reason(InterlockReason reason) =>
        typeof(Radio).GetProperty(nameof(Radio.InterlockReason))!.GetSetMethod(nonPublic: true)!.Invoke(_r.Radio, new object[] { reason });

    private void TxClient(uint handle) => typeof(Radio).GetField("_txClientHandle", Any)!.SetValue(_r.Radio, handle);

    /// <summary>The 8600's refusal at 29.740: the interlock not ready, out of band.</summary>
    private void TheRadioRefuses()
    {
        _r.Interlock(InterlockState.NotReady);
        Reason(InterlockReason.OUT_OF_BAND);
    }

    /// <summary>The transmit health tick, <paramref name="ms"/> after the last.</summary>
    private void TickAfter(int ms)
    {
        _offset += ms;
        _controller.StepRadioRefusalWatch();
    }

    /// <summary>The radio's own message, through the rig's production handler.</summary>
    private void TheRadioWarns() =>
        typeof(FlexBase).GetMethod("messageReceivedHandler", Any)!
            .Invoke(_r.Rig, new object[] { MessageSeverity.Warning, "Interlock is preventing transmission" });

    private static string OutOfBand => Lexicon.Get("audio.tune.refused_out_of_band");

    [Fact]
    public void Push_to_talk_the_radio_refuses_says_why_once()
    {
        AssertTheDeskIsSafe();
        TheRadioRefuses();
        _controller.PttDown();
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);   // control: the key went out

        TickAfter(1000);
        Assert.Empty(_said);                         // NotReady at the press proves nothing yet
        TickAfter(1000);
        Assert.Equal(new[] { OutOfBand }, _said);
        Assert.Equal(OutOfBand, _status[^1]);        // "Transmitting" no longer stands on the status line
        TickAfter(1000);
        Assert.Equal(new[] { OutOfBand }, _said);    // once
    }

    [Fact]
    public void The_lock_the_radio_refuses_says_why()
    {
        AssertTheDeskIsSafe();
        TheRadioRefuses();
        _controller.ToggleLock();
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);
        TickAfter(2000);
        Assert.Equal(new[] { OutOfBand }, _said);
    }

    [Fact]
    public void A_key_the_radio_takes_says_nothing_more()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        _r.Interlock(InterlockState.Transmitting);
        TickAfter(2000);
        Assert.Empty(_said);
    }

    [Fact]
    public void Another_stations_carrier_is_not_a_refusal_of_ours()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        TxClient(0x7777);                            // another client's carrier came up after our press
        _r.Interlock(InterlockState.Transmitting);
        TickAfter(1000);
        TickAfter(1000);
        Assert.Empty(_said);
    }

    [Fact]
    public void A_key_released_before_the_answer_is_not_answered()
    {
        AssertTheDeskIsSafe();
        TheRadioRefuses();
        _controller.PttDown();
        _controller.PttUp();
        TickAfter(2000);
        Assert.Empty(_said);
    }

    [Fact]
    public void The_radios_warning_waits_for_our_answer_and_is_not_said_beside_it()
    {
        AssertTheDeskIsSafe();
        TheRadioRefuses();
        _controller.PttDown();
        TheRadioWarns();                             // the 8600 sends it a few milliseconds after the key
        Assert.Empty(_radioSaid);
        TickAfter(2000);
        Assert.Equal(new[] { OutOfBand }, _said);
        TheRadioWarns();                             // and repeats it while the key is held
        Assert.Empty(_radioSaid);
    }

    [Fact]
    public void A_refusal_of_a_key_nothing_of_ours_answers_is_said_once_while_it_stands()
    {
        AssertTheDeskIsSafe();
        TheRadioRefuses();                           // a foot switch on a refused frequency
        TheRadioWarns();
        Assert.Equal(new[] { OutOfBand }, _radioSaid);
        TheRadioWarns();
        Assert.Equal(new[] { OutOfBand }, _radioSaid);

        // The refusal ends (the rig's interlock handler reports it; the fixture
        // does not wire that handler, so the report is made here as it does).
        _r.Interlock(InterlockState.Ready);
        Reason(InterlockReason.None);
        _r.Rig.RefusalNotice.InterlockReported(_r.Rig.ReadTuneStanding());
        TheRadioRefuses();
        TheRadioWarns();
        Assert.Equal(new[] { OutOfBand, OutOfBand }, _radioSaid);
        Assert.Empty(_said);
    }

    [Fact]
    public void A_message_that_is_not_about_the_interlock_is_not_a_refusal()
    {
        AssertTheDeskIsSafe();
        TheRadioRefuses();
        typeof(FlexBase).GetMethod("messageReceivedHandler", Any)!
            .Invoke(_r.Rig, new object[] { MessageSeverity.Warning, "PA temperature is high" });
        Assert.Empty(_radioSaid);
    }

    [Fact]
    public void Our_Mox_alone_is_not_the_radio_confirming_our_key()
    {
        AssertTheDeskIsSafe();
        _r.MoxCache(true);
        _r.Interlock(InterlockState.NotReady);
        Assert.True(_r.Rig.Transmit);                // control: our own echo says keyed
        Assert.False(_r.Rig.RadioConfirmsOurKey);
        _r.Interlock(InterlockState.Transmitting);
        Assert.True(_r.Rig.RadioConfirmsOurKey);
        _r.MoxCache(false);
        Assert.False(_r.Rig.RadioConfirmsOurKey);
    }
}
