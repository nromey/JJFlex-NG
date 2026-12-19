using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1419: when the radio refuses our push to talk or our lock, the operator
/// is told why, once, instead of "Transmitting" and the transmit tone
/// standing, and the key is released (ruled by Noel 2026-12-16 08:19). The
/// radio's own warning is said for a key nothing of ours answers, and never
/// beside our own answer. A short press is answered after its release.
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
    private readonly List<string> _holdEnded = new();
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
            HoldEndedByApp = _holdEnded.Add,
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

    /// <summary>Push to talk, the lock and the radio's own warning are transmissions, and say the transmit form (#1462).</summary>
    private static string OutOfBand => Lexicon.Get("audio.transmit_answer.refused_out_of_band");

    [Fact]
    public void Push_to_talk_the_radio_refuses_says_why_once_and_drops_our_request()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);   // control: the key went out
        TheRadioRefuses();                           // what the press could not foresee (repair round 2)

        TickAfter(1000);
        Assert.Empty(_said);                         // NotReady at the press proves nothing yet
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);
        TickAfter(1000);
        Assert.Equal(new[] { OutOfBand }, _said);
        Assert.Equal(OutOfBand, _status[^1]);        // "Transmitting" no longer stands on the status line
        // Ruled 2026-12-16: the key is released while still held, and the
        // window latches the hold so the held key keys nothing again.
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
        Assert.False(_controller.IsTransmitting);
        Assert.Equal(1, _controller.RefusalReleases);
        Assert.Equal(new[] { "the radio refused the key" }, _holdEnded);
        TickAfter(1000);
        Assert.Equal(new[] { OutOfBand }, _said);    // once
    }

    [Fact]
    public void The_lock_the_radio_refuses_says_why_and_unlocks()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.ToggleLock();
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);
        TheRadioRefuses();
        TickAfter(2000);
        Assert.Equal(new[] { OutOfBand }, _said);
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
        Assert.Empty(_holdEnded);                    // a lock holds no key down
    }

    [Fact]
    public void A_key_the_radio_takes_says_nothing_more_and_stays_keyed()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        _r.Interlock(InterlockState.Transmitting);
        TickAfter(2000);
        Assert.Empty(_said);
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);
        Assert.Equal(0, _controller.RefusalReleases);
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
    public void A_key_still_down_that_the_radio_never_answers_is_told_so_once_and_left_as_it_is()
    {
        // Repair round 3, Noel's ruling of 2026-12-16 15:59 ("Yes a short
        // sentence is fine"): the watch closed with our key down and the radio
        // neither transmitting nor refusing, and nothing was said.
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());
        TickAfter(1000);
        Assert.Equal(0, _controller.UnconfirmedKeysSaid);                     // not inside the window
        TickAfter(1000);
        Assert.Equal(1, _controller.UnconfirmedKeysSaid);
        Assert.Equal(NotReported, _status[^1]);
        Assert.Empty(_said);                                                   // not a refusal
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State); // the key left as it is
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());
        TickAfter(1000);
        Assert.Equal(1, _controller.UnconfirmedKeysSaid);                     // once
    }

    [Fact]
    public void Control_the_lock_unanswered_is_told_too_but_not_over_another_stations_carrier()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.ToggleLock();
        TickAfter(2000);
        Assert.Equal(1, _controller.UnconfirmedKeysSaid);                     // the lock, likewise
        _controller.ToggleLock();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);

        _controller.PttDown();
        TxClient(0x7777);                                                      // another station's carrier
        _r.Interlock(InterlockState.Transmitting);
        TickAfter(2000);
        Assert.Equal(1, _controller.UnconfirmedKeysSaid);                     // its own door, not this sentence
        _controller.PttUp();

        // A released key is not told: nothing of ours is down any more.
        TxClient(0);
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        _controller.PttUp();
        TickAfter(2000);
        Assert.Equal(1, _controller.UnconfirmedKeysSaid);
    }

    private static string NotReported => Lexicon.Get("audio.ptt.not_reported_transmitting");

    // ── Repair round 4: nothing claims "transmitting" before the radio reports it ──
    // Codex's re-check: the Speak Status keys said "transmitting, hold" with the
    // ON still queued and nothing confirmed, and a hold that became the lock
    // after the unanswered sentence said the locked words with nothing ever
    // reported.

    [Fact]
    public void The_status_of_a_key_the_radio_has_not_reported_says_requested_and_after_the_report_says_transmitting()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();                                                // the ON still queued
        Assert.True(_controller.KeyingUnconfirmed);
        Assert.Equal(Lexicon.Get("audio.ptt.status_hold_unconfirmed"), _controller.GetSpokenStatus());
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());
        TickAfter(25);
        Assert.Equal(Lexicon.Get("audio.ptt.status_hold_unconfirmed"), _controller.GetSpokenStatus());   // written, not reported
        _r.Interlock(InterlockState.Transmitting);
        TickAfter(25);
        Assert.Equal(1, _controller.KeyingLinesConfirmed);
        Assert.Equal(Lexicon.Get("audio.ptt.status_hold"), _controller.GetSpokenStatus());              // control: as before, once reported
        _controller.PttUp();

        _r.Interlock(InterlockState.Ready);
        _controller.ToggleLock();
        string locked = _controller.GetSpokenStatus()!;
        Assert.StartsWith(Lexicon.Get("audio.ptt.status_locked_unconfirmed", ("timeLeft", "")).Split(',')[0], locked, StringComparison.Ordinal);
        Assert.Contains("not reported", locked, StringComparison.Ordinal);
        KeysWritten();
        _r.Interlock(InterlockState.Transmitting);
        TickAfter(25);
        Assert.DoesNotContain("not reported", _controller.GetSpokenStatus()!, StringComparison.Ordinal);
        Assert.Equal(Lexicon.Get("audio.ptt.status_locked", ("timeLeft", "")).Split(',')[0], _controller.GetSpokenStatus()!.Split(',')[0]);
    }

    [Fact]
    public void A_hold_that_becomes_the_lock_after_the_unanswered_sentence_does_not_say_locked_until_the_radio_reports_it()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());
        _r.Interlock(InterlockState.PTTRequested);                            // asked, never reported
        TickAfter(TuneAnswer.WaitMs + 25);
        Assert.Equal(1, _controller.UnconfirmedKeysSaid);                     // J5, once
        _controller.ToggleLock();                                             // the held key becomes the lock
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());                      // the lock continues the hold's carrier
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);
        Assert.Equal(Lexicon.Get("audio.ptt.locked_not_reported_transmitting"), _status[^1]);
        Assert.DoesNotContain(LockedStatus, _status);
        Assert.Equal(0, _controller.KeyingLinesConfirmed);
        Assert.Contains("not reported", _controller.GetSpokenStatus()!, StringComparison.Ordinal);
        TickAfter(500);
        Assert.Equal(0, _controller.KeyingLinesConfirmed);                    // still nothing reported
        _r.Interlock(InterlockState.Transmitting);                            // a genuine report, after our ON
        TickAfter(25);
        Assert.Equal(LockedStatus, _status[^1]);                              // the locked line, now
        Assert.Equal(1, _controller.KeyingLinesConfirmed);
        Assert.Equal(1, _controller.LateKeyingLinesConfirmed);
        TickAfter(1000);
        Assert.Equal(1, _controller.KeyingLinesConfirmed);                    // once
        Assert.Equal(1, _controller.UnconfirmedKeysSaid);
    }

    [Fact]
    public void Control_a_hold_left_unanswered_that_the_radio_reports_later_says_transmitting_once()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        KeysWritten();
        _r.Interlock(InterlockState.PTTRequested);
        TickAfter(TuneAnswer.WaitMs + 25);
        Assert.Equal(1, _controller.UnconfirmedKeysSaid);
        Assert.Equal(NotReported, _status[^1]);
        _r.Interlock(InterlockState.Transmitting);
        TickAfter(25);
        Assert.Equal(TransmittingStatus, _status[^1]);
        Assert.Equal(1, _controller.LateKeyingLinesConfirmed);
        TickAfter(1000);
        Assert.Equal(1, _controller.KeyingLinesConfirmed);
        _controller.PttUp();
        // A later press is its own: the old key's late line does not carry over.
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        Assert.True(_controller.KeyingUnconfirmed);
    }

    // ── Repair round 5: a late answer is ours only when the radio says it is ours ──
    // Codex's re-check of round 4: after J5, with the operator still holding,
    // a Transmitting report with a known foreign owner was taken as our key:
    // one late confirmation, Transmitting on the status line, and the Speak
    // Status keys said "transmitting, hold".

    /// <summary>Push to talk held, the radio at PTTRequested through J5: the late line is owed.</summary>
    private void AHeldKeyTheRadioLeftUnanswered()
    {
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());
        _r.Interlock(InterlockState.PTTRequested);
        TickAfter(TuneAnswer.WaitMs + 25);
        Assert.Equal(1, _controller.UnconfirmedKeysSaid);                     // control: J5 was said
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);
    }

    [Fact]
    public void After_J5_another_stations_Transmitting_report_is_not_taken_as_our_key()
    {
        AssertTheDeskIsSafe();
        AHeldKeyTheRadioLeftUnanswered();
        TxClient(0x7777);                                                     // another station takes the transmitter
        _r.Interlock(InterlockState.Transmitting);                            // a NEW report, after our ON
        Assert.True(_r.Rig.ReadTuneStanding().AnotherStationTransmitting, "control: the radio names the other station");
        TickAfter(25);
        TickAfter(500);
        Assert.Equal(0, _controller.LateKeyingLinesConfirmed);
        Assert.Equal(0, _controller.KeyingLinesConfirmed);
        Assert.Equal(0, _controller.ConfirmedKeying);
        Assert.True(_controller.KeyingUnconfirmed);
        Assert.DoesNotContain(TransmittingStatus, _status);
        Assert.Equal(Lexicon.Get("audio.ptt.status_hold_unconfirmed"), _controller.GetSpokenStatus());

        // Positive control: the other station lets go and the radio then
        // reports our own key transmitting: the line, once.
        TxClient(0);
        _r.Interlock(InterlockState.PTTRequested);
        _r.Interlock(InterlockState.Transmitting);
        TickAfter(25);
        Assert.Equal(1, _controller.LateKeyingLinesConfirmed);
        Assert.Equal(TransmittingStatus, _status[^1]);
        Assert.Equal(Lexicon.Get("audio.ptt.status_hold"), _controller.GetSpokenStatus());
        TickAfter(1000);
        Assert.Equal(1, _controller.KeyingLinesConfirmed);                    // once
    }

    [Fact]
    public void After_J5_a_Transmitting_report_the_reading_has_already_moved_away_from_is_not_a_confirmation()
    {
        AssertTheDeskIsSafe();
        AHeldKeyTheRadioLeftUnanswered();
        _r.Interlock(InterlockState.Transmitting);                            // reported after our ON...
        _r.Interlock(InterlockState.PTTRequested);                            // ...and gone again before the next look
        TickAfter(25);
        TickAfter(500);
        Assert.Equal(0, _controller.LateKeyingLinesConfirmed);                // history is not "now"
        Assert.True(_controller.KeyingUnconfirmed);
        Assert.DoesNotContain(TransmittingStatus, _status);

        _r.Interlock(InterlockState.Transmitting);                            // control: a report that stands
        TickAfter(25);
        Assert.Equal(1, _controller.LateKeyingLinesConfirmed);
        Assert.Equal(TransmittingStatus, _status[^1]);
    }

    [Fact]
    public void The_late_look_asks_the_watchs_own_question_and_the_pressed_keys_connection()
    {
        AssertTheDeskIsSafe();
        var not = new TuneReading(Transmitting: true, Busy: true, TxAllowed: true, NotReady: false,
            Reason: InterlockReason.None, Source: PTTSource.SW, AnotherClient: true, RawSource: "SW", TxClient: 0x7777, OwnClient: 1);
        Assert.False(PttSafetyController.RadioReportsThisKeyNow(not, () => true));                       // foreign owner
        Assert.False(PttSafetyController.RadioReportsThisKeyNow(not with { AnotherClient = false, Transmitting = false }, () => true)); // history only
        Assert.False(PttSafetyController.RadioReportsThisKeyNow(not with { AnotherClient = false }, () => false));       // not tied to this key
        Assert.True(PttSafetyController.RadioReportsThisKeyNow(not with { AnotherClient = false }, () => true));         // ours, now

        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRootForSource(), "JJFlexWpf", "PttSafetyController.cs"));
        int start = src.IndexOf("private bool StepLateKeyingLine()", StringComparison.Ordinal);
        int end = src.IndexOf("private void SayNotReportedTransmitting(", start, StringComparison.Ordinal);
        string body = src.Substring(start, end - start);
        Assert.Contains("RadioReportsThisKeyNow(now,", body, StringComparison.Ordinal);
        Assert.Contains("pressedOn.SameConnection(ConnectionNow())", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ours = rig.RadioReportsTransmittingFor(", body, StringComparison.Ordinal);
    }

    // ── Repair round 5: the full Speak Status agrees with itself ──
    // Codex's re-check of round 4: with one active slice, the lock on and the
    // radio not yet reporting it, Ctrl+Shift+S led with "Transmitting on ..."
    // from the Mox cache and then appended "transmit requested, locked, the
    // radio has not reported transmitting". The test assembles the whole
    // sentence as SpeakStatusHandler does, with the real builder and the real
    // controller, on one transmit slice planted in the vendored radio.

    private const uint OwnHandle = 0x5A5A0042;

    private void OneTransmitSlice()
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(FlexBase).GetField("clientHandle", Private)!.SetValue(_r.Rig, OwnHandle);
        var slice = (Slice)Activator.CreateInstance(typeof(Slice), Private, binder: null, args: new object[] { _r.Radio }, culture: null)!;
        typeof(Slice).GetProperty(nameof(Slice.Index))!.GetSetMethod(nonPublic: true)!.Invoke(slice, new object[] { 0 });
        typeof(Slice).GetProperty(nameof(Slice.ClientHandle))!.GetSetMethod(nonPublic: true)!.Invoke(slice, new object[] { OwnHandle });
        typeof(Slice).GetField("_freq", Private)!.SetValue(slice, 14.200);
        typeof(Slice).GetField("_demodMode", Private)!.SetValue(slice, "USB");
        typeof(Slice).GetField("_lock", Private)!.SetValue(slice, false);
        typeof(Slice).GetField("_letter", Private)!.SetValue(slice, "A");
        typeof(Slice).GetField("_isTransmitSlice", Private)!.SetValue(slice, true);
        typeof(Slice).GetField("_active", Private)!.SetValue(slice, true);
        typeof(FlexBase).GetMethod("sliceAdded", Private)!.Invoke(_r.Rig, new object[]
            { slice, new Radios.StationConnect.ObservationBinding(new object(), new Radios.StationConnect.ConnectionAttempt("test-serial")) });
        var list = (System.Collections.IList)typeof(Radio).GetField("_slices", Private)!.GetValue(_r.Radio)!;
        list.Add(slice);
        typeof(FlexBase).GetField("_RXVFO", Private)!.SetValue(_r.Rig, 0);
        Assert.Equal(1, _r.Rig.MyNumSlices);
        Assert.True(_r.Rig.HasActiveSlice, "control: the slice is the active one");
    }

    private string WholeStatus() => KeyCommands.SpeakStatusRadioAndKey(_r.Rig, _controller);

    [Fact]
    public void The_whole_Speak_Status_does_not_lead_with_Transmitting_before_the_radio_reports_the_key()
    {
        AssertTheDeskIsSafe();
        OneTransmitSlice();
        _r.Interlock(InterlockState.Ready);

        // Receiving: as before, and no push to talk part.
        string receiving = WholeStatus();
        Assert.StartsWith("Listening on 14.200 megahertz", receiving, StringComparison.Ordinal);
        Assert.Equal(RadioStatusBuilder.BuildFullSliceStatus(_r.Rig), receiving);

        // The lock, its ON written, the Mox cache up, the radio at PTT requested.
        _controller.ToggleLock();
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());
        _r.MoxCache(true);
        _r.Interlock(InterlockState.PTTRequested);
        Assert.True(_r.Rig.Transmit, "control: the Mox cache says transmitting");
        Assert.StartsWith("Transmitting on", RadioStatusBuilder.BuildFullSliceStatus(_r.Rig), StringComparison.Ordinal);  // the lead the key used to take
        Assert.True(_controller.KeyingUnconfirmed);
        string requested = WholeStatus();
        Assert.DoesNotContain("Transmitting", requested, StringComparison.Ordinal);
        Assert.StartsWith("Listening on 14.200 megahertz", requested, StringComparison.Ordinal);
        Assert.Contains(", " + _controller.GetSpokenStatus(), requested, StringComparison.Ordinal);
        Assert.Contains("not reported", requested, StringComparison.Ordinal);

        // Still unreported past the watch's window: the same.
        TickAfter(TuneAnswer.WaitMs + 25);
        Assert.DoesNotContain("Transmitting", WholeStatus(), StringComparison.Ordinal);

        // Confirmed: the lead says Transmitting and the suffix agrees.
        _r.Interlock(InterlockState.Transmitting);
        TickAfter(25);
        Assert.Equal(1, _controller.KeyingLinesConfirmed);
        string confirmed = WholeStatus();
        Assert.StartsWith("Transmitting on 14.200 megahertz", confirmed, StringComparison.Ordinal);
        Assert.DoesNotContain("not reported", confirmed, StringComparison.Ordinal);
        _controller.ToggleLock();
        _r.MoxCache(false);
    }

    [Fact]
    public void A_short_press_released_before_the_answer_is_still_answered()
    {
        // Repair round 1 (the second check's N1): a press shorter than the
        // answer used to be abandoned at its release, and the radio's warning,
        // held for the watch, was lost with it. Nothing was said at all.
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        TheRadioRefuses();
        TheRadioWarns();                             // about 4 ms after the key: held for the watch
        _controller.PttUp();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
        TickAfter(1000);
        Assert.Empty(_said);
        TickAfter(1000);
        Assert.Equal(new[] { OutOfBand }, _said);
        Assert.Equal(OutOfBand, _status[^1]);
        Assert.Empty(_radioSaid);                    // not said twice
        Assert.Empty(_holdEnded);                    // the key was already up
        Assert.Equal(0, _controller.RefusalReleases);
        TheRadioWarns();                             // the copy at our unkey
        Assert.Empty(_radioSaid);
    }

    [Fact]
    public void A_short_press_whose_reading_cleared_still_says_the_warning_held_for_it()
    {
        // The radio's reading no longer refuses when the window ends, with no
        // interlock report between (the fixture does not wire that handler; a
        // report that the refusal ended drops the held warning, pinned in
        // Radios.Tests): the warning held back for this key is said.
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        TheRadioRefuses();
        TheRadioWarns();
        _controller.PttUp();
        _r.Interlock(InterlockState.Ready);
        Reason(InterlockReason.None);
        TickAfter(2000);
        Assert.Equal(new[] { OutOfBand }, _said);
        Assert.Empty(_radioSaid);
    }

    [Fact]
    public void A_short_press_the_radio_took_says_nothing()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        _controller.PttUp();
        TickAfter(2000);
        Assert.Empty(_said);
    }

    [Fact]
    public void A_new_press_abandons_the_last_ones_answer()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        TheRadioRefuses();
        _controller.PttUp();
        _r.Interlock(InterlockState.Ready);
        Reason(InterlockReason.None);
        _controller.PttDown();                       // the next press owns the answer
        _r.Interlock(InterlockState.Transmitting);
        TickAfter(2000);
        Assert.Empty(_said);
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);
    }

    [Fact]
    public void The_radios_warning_waits_for_our_answer_and_is_not_said_beside_it()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        TheRadioRefuses();
        TheRadioWarns();                             // the 8600 sends it a few milliseconds after the key
        Assert.Empty(_radioSaid);
        TickAfter(2000);
        Assert.Equal(new[] { OutOfBand }, _said);
        TheRadioWarns();                             // and sends it again at our unkey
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

    [Fact]
    public void A_key_the_radio_is_still_asking_for_or_ending_is_not_confirmed()
    {
        // Repair round 1 (Codex's blocker): FlexLib sets Mox in PTTRequested and
        // in UnkeyRequested, and the busy reading admits both, so a poll landing
        // on either confirmed a key the radio never carried.
        AssertTheDeskIsSafe();
        _r.MoxCache(true);
        foreach (var state in new[] { InterlockState.PTTRequested, InterlockState.UnkeyRequested })
        {
            _r.Interlock(state);
            Assert.True(_r.Rig.RadioInterlockReportsTransmit, state + ": control, the busy reading says keyed");
            Assert.False(_r.Rig.RadioConfirmsOurKey, state + " confirmed our key");
        }
        _r.Interlock(InterlockState.Transmitting);
        TxClient(0x7777);                            // another client's carrier
        Assert.False(_r.Rig.RadioConfirmsOurKey);
    }

    [Fact]
    public void An_automatic_tuner_start_whose_latch_cleared_first_still_has_its_refusal()
    {
        // Repair round 1 (the second check's N4): an ATU status arriving before
        // the answer cleared the tuner latch, the watch abandoned, and the
        // refusal went unsaid. What the window's abandon now asks.
        AssertTheDeskIsSafe();
        TheRadioRefuses();
        _r.Rig.RefusalNotice.WatchOpened(Environment.TickCount64);
        Assert.Equal(_r.Rig.ReadTuneStanding(), MainWindow.AtuRefusalAfterTheLatch(_r.Rig));   // still refusing: said

        _r.Rig.RefusalNotice.WatchOpened(Environment.TickCount64);
        TheRadioWarns();                             // held back for the watch
        Assert.Empty(_radioSaid);
        var refusing = _r.Rig.ReadTuneStanding();
        _r.Interlock(InterlockState.Ready);
        Reason(InterlockReason.None);
        Assert.Equal(refusing, MainWindow.AtuRefusalAfterTheLatch(_r.Rig));                    // its warning: said

        _r.Rig.RefusalNotice.WatchOpened(Environment.TickCount64);
        Assert.Null(MainWindow.AtuRefusalAfterTheLatch(_r.Rig));                               // control: an ordinary stop says nothing
    }

    [Fact]
    public void The_radio_ending_our_lock_itself_says_so_without_microphone_advice()
    {
        // The bench of 2026-12-16: the offset moved the transmit frequency into
        // the band while locked, the radio dropped our key itself, and all that
        // was said was "Receiving on slice A" and the microphone advice.
        AssertTheDeskIsSafe();
        var speaking = new PttSafetyController(() => _r.Rig, () => true,
            new PttConfig { ChirpEnabled = false, SpeechEnabled = true }, _ => { });
        try
        {
            _r.Interlock(InterlockState.Ready);
            speaking.ToggleLock();
            Assert.Equal(PttSafetyController.PttState.Locked, speaking.State);   // control
            _r.RunQueued();                                                      // our ON is written (repair round 3)
            _r.Interlock(InterlockState.Transmitting);                           // the radio really transmitted for us (repair round 2)
            speaking.StepRadioRefusalWatch();
            _r.Interlock(InterlockState.Receive);
            speaking.RadioEndedTransmission();
            Assert.Equal(PttSafetyController.PttState.Idle, speaking.State);
            string said = ScreenReaderOutput.RecentMessages.FirstOrDefault() ?? "";
            string ended = Lexicon.Get("audio.ptt.radio_ended_transmission", ("receiving", "")).Trim();
            Assert.StartsWith(ended, said);
            Assert.DoesNotContain("microphone", said, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (speaking.IsTransmitting) speaking.EscapeUnlock();
            speaking.Dispose();
        }
    }

    // ── Repair round 2: refuse at the press, and "Transmitting" only on the radio's word ──
    // Ruled by Noel 2026-12-16 13:59 ("agreed"): refuse at the press from the
    // radio's own reading, sending no key; otherwise the press tone at once and
    // "Transmitting" only when the radio confirms; the watch stays as the backstop.

    private string[] KeysWritten()
    {
        _r.RunQueued();
        // Each command goes out as "C<sequence>|xmit 1"; the sequence is the transport's.
        lock (_r.Transport.Written)
            return _r.Transport.Written.Where(w => w.Contains("|xmit ", StringComparison.Ordinal))
                .Select(w => w.Substring(w.IndexOf('|') + 1).Trim()).ToArray();
    }

    private static string TransmittingStatus => Lexicon.Get("audio.ptt.display_transmitting");
    private static string LockedStatus => Lexicon.Get("audio.ptt.display_locked");

    [Fact]
    public void Push_to_talk_on_a_frequency_the_radio_already_refuses_sends_nothing_and_says_why_once()
    {
        AssertTheDeskIsSafe();
        TheRadioRefuses();                           // the 8600 out of band, long before any press
        _controller.PttDown();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
        Assert.Empty(KeysWritten());                 // no key at all on the fake transport
        Assert.Equal(new[] { OutOfBand }, _said);
        Assert.Equal(OutOfBand, _status[^1]);
        Assert.DoesNotContain(TransmittingStatus, _status);
        Assert.Equal(new[] { "the radio refuses to transmit" }, _holdEnded);   // latched like the watch's release
        _controller.PttDown();                       // the next down of the same press: refused, not said again
        Assert.Equal(new[] { OutOfBand }, _said);
        Assert.Equal(2, _controller.RefusedAtThePress);
        Assert.Empty(KeysWritten());
        Assert.True(_controller.LastPressRefusedByTheRadio);
    }

    [Fact]
    public void The_lock_on_a_frequency_the_radio_already_refuses_sends_nothing()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.NotReady);
        Reason(InterlockReason.PA_RANGE);
        _controller.ToggleLock();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
        Assert.Empty(KeysWritten());
        Assert.Equal(new[] { Lexicon.Get("audio.transmit_answer.refused_pa_range") }, _said);
        Assert.Empty(_holdEnded);                    // a lock holds no key down
    }

    [Fact]
    public void A_radio_that_is_ready_is_not_refused_at_the_press_and_says_transmitting_only_on_its_report()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());                      // control: the key went out
        Assert.DoesNotContain(TransmittingStatus, _status);                   // not claimed at the press
        Assert.Equal(0, _controller.KeyingLinesConfirmed);
        TickAfter(25);
        _r.Interlock(InterlockState.PTTRequested);                            // on its way: not yet
        TickAfter(25);
        Assert.DoesNotContain(TransmittingStatus, _status);
        _r.Interlock(InterlockState.Transmitting);
        TickAfter(25);
        Assert.Equal(TransmittingStatus, _status[^1]);
        Assert.Equal(1, _controller.KeyingLinesConfirmed);
        TickAfter(2000);
        Assert.Equal(1, _controller.KeyingLinesConfirmed);                    // said once
        Assert.Empty(_said);
        Assert.Equal(0, _controller.RefusedAtThePress);
    }

    [Fact]
    public void A_key_the_radio_takes_late_is_said_when_it_comes_and_ends_as_usual()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());   // the write goes out ahead of the radio's report
        _r.Interlock(InterlockState.PTTRequested);
        TickAfter(1200);                             // a slow link: still asking
        Assert.DoesNotContain(TransmittingStatus, _status);
        _r.Interlock(InterlockState.Transmitting);
        TickAfter(100);
        Assert.Equal(TransmittingStatus, _status[^1]);
        _controller.PttUp();
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
        Assert.Equal(new[] { "xmit 1", "xmit 0" }, KeysWritten());
        Assert.Empty(_said);
    }

    [Fact]
    public void A_hold_that_becomes_the_lock_before_the_radio_answers_says_locked_once_on_its_report()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        _controller.ToggleLock();                    // held key becomes the lock, still unanswered
        Assert.Equal(PttSafetyController.PttState.Locked, _controller.State);
        Assert.DoesNotContain(LockedStatus, _status);
        // Repair round 3 (Codex's re-check): this test supplied Transmitting
        // with no ON written, so it accepted the weakest evidence. The ON goes
        // out first; the radio's Transmitting after it answers the key.
        TickAfter(25);
        Assert.Equal(0, _controller.KeyingLinesConfirmed);
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());                      // the hold's ON; the lock continues it
        _r.Interlock(InterlockState.Transmitting);
        TickAfter(25);
        Assert.Equal(LockedStatus, _status[^1]);
        Assert.Equal(1, _controller.KeyingLinesConfirmed);
        Assert.DoesNotContain(TransmittingStatus, _status);
    }

    [Fact]
    public void A_doors_own_transmitting_sentence_waits_for_the_radios_report_of_this_key()
    {
        // Repair round 3: push to talk in a dialog said "Transmitting on slice
        // B, 14.100" at the press, and Check your audio its "Transmitting",
        // before the radio had answered. Both now wait with the keying line.
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        int said = 0;
        _controller.QuietNextKeyingLine = true;
        _controller.PttDown();
        Assert.True(_controller.SayWhenTheRadioConfirms(() => { said++; return true; }));
        TickAfter(25);
        Assert.Equal(0, said);                                                // not at the press
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());                      // our ON goes out
        TickAfter(25);
        Assert.Equal(0, said);                                                // not on the write either
        _r.Interlock(InterlockState.Transmitting);
        TickAfter(25);
        Assert.Equal(1, said);                                                // on the radio's report
        Assert.Equal(1, _controller.KeyingLinesConfirmed);
        TickAfter(25);
        Assert.Equal(1, said);                                                // once
        // Nothing waiting any more: the door says it at once, as before.
        Assert.False(_controller.SayWhenTheRadioConfirms(() => true));
    }

    [Fact]
    public void A_doors_own_transmitting_sentence_is_never_said_for_a_key_the_radio_refuses()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        int said = 0;
        _controller.PttDown();
        Assert.True(_controller.SayWhenTheRadioConfirms(() => { said++; return true; }));
        TheRadioRefuses();
        TickAfter(2000);
        Assert.Equal(new[] { OutOfBand }, _said);                             // control: refused and said why
        Assert.Equal(0, said);
    }

    [Fact]
    public void A_quick_re_press_is_not_credited_with_the_last_carriers_transmitting()
    {
        // Repair round 3, Codex's second-press probe: released and pressed again
        // before the previous carrier's receive, with the queue held, the new
        // watch saw the old Transmitting and said "Transmitting" for a key that
        // was still waiting in the queue.
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());
        _r.Interlock(InterlockState.Transmitting);
        TickAfter(25);
        Assert.Equal(1, _controller.KeyingLinesConfirmed);                    // control: the first press is confirmed
        _controller.PttUp();
        _controller.PttDown();                                                // its OFF and the new ON both still queued
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);
        TickAfter(25);
        TickAfter(25);
        Assert.Equal(1, _controller.KeyingLinesConfirmed);                    // the old carrier is not this press's answer
        Assert.NotEqual(TransmittingStatus, _status[^1]);
        Assert.Equal(new[] { "xmit 1", "xmit 0", "xmit 1" }, KeysWritten());
        TickAfter(25);
        Assert.Equal(1, _controller.KeyingLinesConfirmed);                    // written, but the radio has not answered it yet
        _r.Interlock(InterlockState.Transmitting);
        TickAfter(25);
        Assert.Equal(2, _controller.KeyingLinesConfirmed);                    // the radio's answer to the new ON
        Assert.Equal(TransmittingStatus, _status[^1]);
    }

    // ── Repair round 4 (Codex's note): a fast genuine report is this press's ──

    [Fact]
    public void A_Transmitting_report_parsed_while_the_ON_is_being_written_is_credited_to_this_press()
    {
        // The mark was taken when the writer returned, so a quick radio's
        // Transmitting parsed between the bytes going out and that callback was
        // rejected, and J5 then said "has not reported transmitting" while the
        // radio was transmitting.
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _r.Transport.AtTheBytes = m => { if (m.Contains("|xmit 1", StringComparison.Ordinal)) _r.Interlock(InterlockState.Transmitting); };
        _controller.PttDown();
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());
        _r.Transport.AtTheBytes = null;
        TickAfter(25);
        Assert.Equal(1, _controller.KeyingLinesConfirmed);
        Assert.Equal(TransmittingStatus, _status[^1]);
        TickAfter(2000);
        Assert.Equal(0, _controller.UnconfirmedKeysSaid);
    }

    [Fact]
    public void Control_a_Transmitting_reported_before_the_ON_s_bytes_began_is_not_this_press_s_answer()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _r.Transport.BeforeTheBytes = m => { if (m.Contains("|xmit 1", StringComparison.Ordinal)) _r.Interlock(InterlockState.Transmitting); };
        _controller.PttDown();
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());
        _r.Transport.BeforeTheBytes = null;
        TickAfter(25);
        TickAfter(25);
        Assert.Equal(0, _controller.KeyingLinesConfirmed);                    // older than our bytes
        _r.Interlock(InterlockState.Transmitting);                            // the radio's own answer, after them
        TickAfter(25);
        Assert.Equal(1, _controller.KeyingLinesConfirmed);
    }

    [Fact]
    public void A_key_the_radio_refuses_after_the_press_never_says_transmitting()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.ToggleLock();
        TheRadioRefuses();
        TickAfter(2000);
        Assert.Equal(new[] { OutOfBand }, _said);
        Assert.DoesNotContain(LockedStatus, _status);
        Assert.Equal(0, _controller.KeyingLinesConfirmed);
    }

    // ── Repair round 2: a released or refused key never keys the radio late ──
    // At the fake transport, the queue held and then drained: before this, a
    // press released (or a lock the watch released) before its ON was written
    // still wrote "xmit 1", then "xmit 0".

    [Fact]
    public void A_press_released_before_its_key_reached_the_radio_sends_nothing()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        _controller.PttUp();                         // the queue has not run: no ON has gone out
        Assert.Empty(KeysWritten());                 // no xmit 1, and no xmit 0 for a carrier never asked
        Assert.False(_r.Radio.Mox);
    }

    [Fact]
    public void A_lock_the_watch_released_before_its_key_went_out_never_keys_when_the_radio_turns_ready()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.ToggleLock();
        TheRadioRefuses();
        TickAfter(TuneAnswer.WaitMs);                // refused: said and released
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
        Assert.Equal(new[] { OutOfBand }, _said);
        _r.Interlock(InterlockState.Ready);          // the radio would take a key now
        Assert.Empty(KeysWritten());
    }

    [Fact]
    public void Control_a_key_already_written_is_still_released_and_a_new_press_after_a_release_still_keys()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());
        _controller.PttUp();
        Assert.Equal(new[] { "xmit 1", "xmit 0" }, KeysWritten());     // the OFF still goes out

        _r.Transport.Written.Clear();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        _controller.PttUp();
        _controller.PttDown();                       // released and pressed again before the queue ran
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());                // the latest press keys, once
        Assert.Equal(PttSafetyController.PttState.PttHold, _controller.State);
    }

    // ── Repair round 3: the release and the ON's last admission are one decision at the bytes ──
    // Codex's re-check held the ON in the fake adapter between the app's own
    // check and the adapter's question at the bytes, let push to talk come up,
    // then let the adapter go on: it wrote "xmit 1", then "xmit 0".

    [Fact]
    public void A_release_between_the_apps_check_and_the_bytes_keys_nothing()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        bool releasedThere = false;
        _r.Transport.BeforeTheBytes = m =>
        {
            if (releasedThere || !m.Contains("|xmit 1", StringComparison.Ordinal)) return;
            releasedThere = true;
            _controller.PttUp();                     // the key comes up while the ON waits for the write gate
            Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);
        };
        string[] keys = KeysWritten();
        Assert.True(releasedThere, "control: the ON reached the window between the app's check and the bytes");
        Assert.DoesNotContain("xmit 1", keys);
    }

    [Fact]
    public void Control_an_ON_written_just_before_the_release_is_followed_by_its_OFF()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        bool releasedThere = false;
        _r.Transport.AfterWrite = m =>
        {
            if (releasedThere || !m.Contains("|xmit 1", StringComparison.Ordinal)) return;
            releasedThere = true;
            _controller.PttUp();                     // the bytes went out a moment before the release
        };
        Assert.Equal(new[] { "xmit 1", "xmit 0" }, KeysWritten());
        Assert.True(releasedThere);
    }

    [Fact]
    public void A_release_while_an_ON_is_at_its_bytes_returns_only_after_those_bytes_went_out()
    {
        AssertTheDeskIsSafe();
        var waitField = typeof(FlexBase).GetField("KeyReleaseWaitMs", BindingFlags.Static | BindingFlags.NonPublic)!;
        int oldWait = (int)waitField.GetValue(null)!;
        waitField.SetValue(null, 10_000);            // the guarantee, not the bound, is under test here
        using var atTheBytes = new System.Threading.ManualResetEventSlim();
        using var go = new System.Threading.ManualResetEventSlim();
        try
        {
            _r.Interlock(InterlockState.Ready);
            _controller.PttDown();                   // queued only
            _r.Transport.AtTheBytes = m =>
            {
                if (!m.Contains("|xmit 1", StringComparison.Ordinal)) return;
                atTheBytes.Set();
                go.Wait(10_000);                     // admitted at the bytes, the writer held
            };
            var writer = System.Threading.Tasks.Task.Run(() => _r.RunQueued());
            Assert.True(atTheBytes.Wait(10_000), "control: the ON reached its bytes");
            var release = System.Threading.Tasks.Task.Run(() => { _r.Rig.Transmit = false; });
            Assert.False(release.Wait(200), "the release returned while an ON it could not stop was still to be written");
            go.Set();
            Assert.True(release.Wait(10_000));
            lock (_r.Transport.Written)
                Assert.Contains(_r.Transport.Written, w => w.Contains("|xmit 1", StringComparison.Ordinal));   // written before the release returned
            Assert.True(writer.Wait(10_000));
            Assert.Equal(new[] { "xmit 1", "xmit 0" }, KeysWritten());                                      // and its OFF follows
            Assert.Equal(1, (int)typeof(FlexBase).GetProperty("ReleasesThatWaitedForAKeyOn", Any)!.GetValue(_r.Rig)!);
        }
        finally
        {
            go.Set();
            waitField.SetValue(null, oldWait);
        }
    }

    // ── Repair round 4: the production bound, and a writer stalled past it ──
    // Codex's re-check held the writer after admission with the real 250 ms
    // bound: the release returned with nothing recorded, then "xmit 1",
    // "xmit 0". The round 3 test above raised the bound to 10 s, so it never
    // reached the expiry. This one keeps the production bound, synchronises on
    // the ON's admission at its bytes, and records what had BEGUN (the writer
    // entered) and what was WRITTEN (the writer returned), before and after the
    // release returns. Nothing can take back a line already handed to a
    // writer, so the release either finds the ON not yet begun (and it never
    // goes: the round 3 test above) or begun, and then its OFF follows it.

    private static string[] Keys(System.Collections.Generic.List<string> lines)
    {
        lock (lines)
            return lines.Where(w => w.Contains("|xmit ", StringComparison.Ordinal))
                .Select(w => w.Substring(w.IndexOf('|') + 1).Trim()).ToArray();
    }

    private int RigCount(string name) => (int)typeof(FlexBase).GetProperty(name, Any)!.GetValue(_r.Rig)!;

    [Fact]
    public void A_release_past_a_stalled_ON_at_the_production_bound_returns_and_that_begun_ON_is_followed_by_its_OFF()
    {
        AssertTheDeskIsSafe();
        int bound = (int)typeof(FlexBase).GetField("KeyReleaseWaitMs", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        Assert.Equal(250, bound);                                             // the production bound, untouched
        using var admitted = new System.Threading.ManualResetEventSlim();
        using var go = new System.Threading.ManualResetEventSlim();
        try
        {
            _r.Interlock(InterlockState.Ready);
            _controller.PttDown();                                            // queued only
            _r.Transport.AtTheBytes = m =>
            {
                if (!m.Contains("|xmit 1", StringComparison.Ordinal)) return;
                admitted.Set();                                               // synchronised on admission
                go.Wait(10_000);                                              // the writer stalls on its link
            };
            var writer = System.Threading.Tasks.Task.Run(() => _r.RunQueued());
            Assert.True(admitted.Wait(10_000), "control: the ON was admitted at its bytes");
            Assert.Equal(new[] { "xmit 1" }, Keys(_r.Transport.Begun));       // it has begun
            Assert.Empty(Keys(_r.Transport.Written));                         // and is not out
            Assert.Equal(1, RigCount("KeyOnsBegun"));

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var release = System.Threading.Tasks.Task.Run(() => { _r.Rig.Transmit = false; });
            Assert.True(release.Wait(5_000), "the release waited without bound for a stalled writer");
            sw.Stop();
            Assert.True(sw.ElapsedMilliseconds >= bound - 25, "the release did not wait its bound (" + sw.ElapsedMilliseconds + " ms)");

            // At the release's return: the stalled ON had begun before the
            // release was counted, and nothing else has begun.
            Assert.Equal(new[] { "xmit 1" }, Keys(_r.Transport.Begun));
            Assert.Empty(Keys(_r.Transport.Written));                         // Codex's observation, stated, not hidden
            Assert.Equal(1, RigCount("KeyOnsBegun"));
            Assert.Equal(1, RigCount("ReleasesThatWaitedForAKeyOn"));
            Assert.Equal(1, RigCount("ReleasesPastAStalledKeyOn"));

            go.Set();                                                         // the link moves
            Assert.True(writer.Wait(10_000));
            _r.RunQueued();
            // After: the begun ON goes out and its OFF is the next key write.
            Assert.Equal(new[] { "xmit 1", "xmit 0" }, Keys(_r.Transport.Begun));
            Assert.Equal(new[] { "xmit 1", "xmit 0" }, Keys(_r.Transport.Written));
            Assert.Equal(1, RigCount("KeyOnsBegun"));
        }
        finally { go.Set(); }
    }

    // ── Repair round 4 (#1442): a carrier tune answered NotKeyed never goes out afterwards ──
    // Codex's re-check: the queue held across the tune's 1.5 s answer, NotReady
    // at the answer (said), then Ready, and the real queue wrote
    // "transmit tune 1". MainWindow's NotKeyed branch now revokes the tune's
    // own ON, by the number it read when the tune was asked.

    private string[] TunesWritten()
    {
        lock (_r.Transport.Written)
            return _r.Transport.Written.Where(w => w.Contains("|transmit tune ", StringComparison.Ordinal))
                .Select(w => w.Substring(w.IndexOf('|') + 1).Trim()).ToArray();
    }

    /// <summary>The tune's answer, driven as MainWindow drives it, to NotKeyed with the radio refusing.</summary>
    private void TheTuneIsAnsweredNotKeyed(bool revoke, long thisTune)
    {
        long elapsed = 0;
        var answer = new TuneAnswerWatch(_r.Rig.ReadTuneStanding, () => true, () => elapsed);
        Assert.Equal(TuneWatchStep.Wait, answer.Step());
        TheRadioRefuses();
        elapsed = TuneAnswer.WaitMs;
        Assert.Equal(TuneWatchStep.NotKeyed, answer.Step());
        Assert.True(answer.Last.RadioRefuses, "control: the answer is the radio's refusal");
        if (revoke) _r.Rig.RevokeTuneOnsThrough(thisTune, "test: the NotKeyed answer was said");
    }

    [Fact]
    public void A_tune_answered_NotKeyed_while_its_ON_was_still_queued_never_goes_out_when_the_radio_turns_ready()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _r.Rig.TxTune = true;                                                 // queued only: the queue is held
        long thisTune = _r.Rig.TuneOnsAsked;
        Assert.True(_r.Rig.TuneAskedOrUp);
        TheTuneIsAnsweredNotKeyed(revoke: true, thisTune);
        Assert.False(_r.Rig.TuneAskedOrUp);                                   // no longer counted as on its way
        _r.Interlock(InterlockState.Ready);                                   // the radio would take it now
        _r.RunQueued();
        Assert.Empty(TunesWritten());
        Assert.False(_r.Radio.TXTune);
        Assert.Equal(1, RigCount("TuneOnsDroppedAfterTheirAnswer"));
    }

    [Fact]
    public void Control_without_the_revocation_Codexs_schedule_writes_the_tune_after_its_refusal()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _r.Rig.TxTune = true;
        TheTuneIsAnsweredNotKeyed(revoke: false, _r.Rig.TuneOnsAsked);
        _r.Interlock(InterlockState.Ready);
        _r.RunQueued();
        Assert.Equal(new[] { "transmit tune 1" }, TunesWritten());           // the bug, reproduced
        _r.Rig.TxTune = false;
        _r.RunQueued();
    }

    [Fact]
    public void A_tune_revoked_while_its_ON_waits_for_the_bytes_is_refused_there_and_left_off()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _r.Rig.TxTune = true;
        long thisTune = _r.Rig.TuneOnsAsked;
        bool revokedThere = false;
        _r.Transport.BeforeTheBytes = m =>
        {
            if (revokedThere || !m.Contains("|transmit tune 1", StringComparison.Ordinal)) return;
            revokedThere = true;
            _r.Rig.RevokeTuneOnsThrough(thisTune, "test: answered while the ON waited for the write gate");
        };
        _r.RunQueued();
        Assert.True(revokedThere, "control: the ON reached the window before its bytes");
        Assert.DoesNotContain("transmit tune 1", TunesWritten());
        Assert.Equal(new[] { "transmit tune 0" }, TunesWritten());           // the cache the vendor set is put back
        Assert.False(_r.Radio.TXTune);
        Assert.False(_r.Rig.TuneAskedOrUp);
    }

    [Fact]
    public void A_tune_asked_after_a_revocation_still_keys()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _r.Rig.TxTune = true;
        TheTuneIsAnsweredNotKeyed(revoke: true, _r.Rig.TuneOnsAsked);
        _r.RunQueued();
        Assert.Empty(TunesWritten());
        _r.Interlock(InterlockState.Ready);
        _r.Rig.TxTune = true;                                                 // a new press
        _r.RunQueued();
        Assert.Equal(new[] { "transmit tune 1" }, TunesWritten());
        _r.Rig.TxTune = false;
        _r.RunQueued();
    }

    // ── Repair round 5 (#1442): an ON whose writer was already running when its answer came ──
    // Codex's re-check of round 4: the fake writer held after admission, the
    // real TuneAnswerWatch driven to NotKeyed with the radio NotReady, the
    // revocation as MainWindow's NotKeyed branch makes it, the radio back to
    // Ready, the writer let go: the wire held only "transmit tune 1", the
    // vendor tune cache stayed on and no OFF followed.

    /// <summary>Codex's schedule. Returns after the writer has been let go and the queue drained.</summary>
    private void TheTuneIsAnsweredWhileItsWriterRuns(bool revoke)
    {
        using var admitted = new System.Threading.ManualResetEventSlim();
        using var go = new System.Threading.ManualResetEventSlim();
        try
        {
            _r.Interlock(InterlockState.Ready);
            _r.Rig.TxTune = true;                                             // queued only
            long thisTune = _r.Rig.TuneOnsAsked;
            _r.Transport.AtTheBytes = m =>
            {
                if (!m.Contains("|transmit tune 1", StringComparison.Ordinal)) return;
                admitted.Set();                                               // past admission: the writer is entered
                go.Wait(10_000);                                              // and stalls on its link
            };
            var writer = System.Threading.Tasks.Task.Run(() => _r.RunQueued());
            Assert.True(admitted.Wait(10_000), "control: the ON passed its last question at the bytes");
            Assert.Empty(TunesWritten());                                     // nothing recorded yet

            TheTuneIsAnsweredNotKeyed(revoke, thisTune);                      // the real watch, NotReady at 1.5 s
            Assert.Empty(TunesWritten());                                     // the refusal is said with the wire empty
            _r.Interlock(InterlockState.Ready);                               // the radio recovers

            _r.Transport.AtTheBytes = null;
            go.Set();                                                         // the writer finishes
            Assert.True(writer.Wait(10_000));
            _r.RunQueued();
        }
        finally { go.Set(); _r.Transport.AtTheBytes = null; }
    }

    [Fact]
    public void A_tune_whose_writer_was_running_when_its_NotKeyed_answer_came_is_followed_at_once_by_its_OFF()
    {
        AssertTheDeskIsSafe();
        TheTuneIsAnsweredWhileItsWriterRuns(revoke: true);
        Assert.Equal(new[] { "transmit tune 1", "transmit tune 0" }, TunesWritten());
        Assert.False(_r.Radio.TXTune);                                        // the vendor cache is put back
        Assert.False(_r.Rig.TuneAskedOrUp);
        Assert.Equal(1, RigCount("TuneOnsTurnedOffAfterTheirAnswer"));
        Assert.Equal(0, RigCount("TuneOnsDroppedAfterTheirAnswer"));         // not the queued or at-the-bytes road
        // The OFF is the very next write behind the ON: nothing between.
        string[] all;
        lock (_r.Transport.Written) all = _r.Transport.Written.Select(w => w.Substring(w.IndexOf('|') + 1).Trim()).ToArray();
        int on = Array.IndexOf(all, "transmit tune 1");
        Assert.Equal("transmit tune 0", all[on + 1]);
    }

    [Fact]
    public void Control_without_the_revocation_a_tune_whose_writer_was_running_is_left_on()
    {
        AssertTheDeskIsSafe();
        TheTuneIsAnsweredWhileItsWriterRuns(revoke: false);
        Assert.Equal(new[] { "transmit tune 1" }, TunesWritten());           // nothing answered it: the tune stands
        Assert.True(_r.Radio.TXTune);
        Assert.Equal(0, RigCount("TuneOnsTurnedOffAfterTheirAnswer"));
        _r.Rig.TxTune = false;
        _r.RunQueued();
    }

    [Fact]
    public void After_a_tune_turned_off_behind_its_answer_a_fresh_tune_still_keys()
    {
        AssertTheDeskIsSafe();
        TheTuneIsAnsweredWhileItsWriterRuns(revoke: true);
        Assert.Equal(new[] { "transmit tune 1", "transmit tune 0" }, TunesWritten());
        _r.Interlock(InterlockState.Ready);
        _r.Rig.TxTune = true;                                                 // a new press
        _r.RunQueued();
        Assert.Equal(new[] { "transmit tune 1", "transmit tune 0", "transmit tune 1" }, TunesWritten());
        Assert.True(_r.Radio.TXTune);
        _r.Rig.TxTune = false;
        _r.RunQueued();
        Assert.Equal("transmit tune 0", TunesWritten().Last());
    }

    // ── Repair round 6 (#1442): our tune off asks whose carrier it is at the bytes too ──
    // Codex's re-check of round 5: the OFF behind an ON answered while its
    // writer ran passed the transport's admission with the radio naming no
    // transmitter; a Transmitting report naming another station then arrived
    // before the bytes, and the OFF still went out. The question was asked at
    // the admission only.

    /// <summary>Another station takes the transmitter: its report on this connection.</summary>
    private void AnotherStationReportsTransmitting()
    {
        TxClient(0x7777);
        _r.Interlock(InterlockState.Transmitting);
    }

    /// <summary>
    /// Codex's schedule: the ON answered while its writer ran (round 5), and at
    /// the compensating OFF, between its admission and its bytes,
    /// <paramref name="foreign"/> decides whether another station's report lands.
    /// Returns whether the OFF reached that window at all (the control).
    /// </summary>
    private bool TheOffMeetsAReportBetweenItsAdmissionAndItsBytes(bool foreign)
    {
        bool reached = false, otherAtAdmission = true;
        _r.Transport.BeforeTheBytes = m =>
        {
            if (reached || !m.Contains("|transmit tune 0", StringComparison.Ordinal)) return;
            reached = true;
            otherAtAdmission = _r.Rig.ReadTuneStanding().AnotherStationTransmitting;
            if (foreign) AnotherStationReportsTransmitting();
        };
        try { TheTuneIsAnsweredWhileItsWriterRuns(revoke: true); }
        finally { _r.Transport.BeforeTheBytes = null; }
        Assert.False(reached && otherAtAdmission, "control: the OFF's admission saw no other station");
        return reached;
    }

    [Fact]
    public void Another_stations_report_between_the_tune_offs_admission_and_its_bytes_keeps_the_off_off_the_wire()
    {
        AssertTheDeskIsSafe();
        Assert.True(TheOffMeetsAReportBetweenItsAdmissionAndItsBytes(foreign: true), "control: the OFF reached the window before its bytes");
        Assert.True(_r.Rig.ReadTuneStanding().AnotherStationTransmitting, "control: the radio names the other station");
        Assert.Equal(new[] { "transmit tune 1" }, TunesWritten());           // no tune off over the other station's carrier
        Assert.Equal(1, RigCount("TuneOnsTurnedOffAfterTheirAnswer"));       // the attempt is counted; the bytes refused it
    }

    [Fact]
    public void Control_with_no_other_stations_report_the_tune_off_still_follows_at_once()
    {
        AssertTheDeskIsSafe();
        Assert.True(TheOffMeetsAReportBetweenItsAdmissionAndItsBytes(foreign: false), "control: the OFF reached the window before its bytes");
        Assert.Equal(new[] { "transmit tune 1", "transmit tune 0" }, TunesWritten());
        Assert.False(_r.Radio.TXTune);
        Assert.False(_r.Rig.TuneAskedOrUp);
    }

    [Fact]
    public void A_tune_off_whose_other_station_was_already_reported_is_not_written_either()
    {
        AssertTheDeskIsSafe();
        // The same schedule with the other station named before the OFF begins:
        // the question before the write refuses it (the earlier checks).
        using var admitted = new System.Threading.ManualResetEventSlim();
        using var go = new System.Threading.ManualResetEventSlim();
        try
        {
            _r.Interlock(InterlockState.Ready);
            _r.Rig.TxTune = true;
            long thisTune = _r.Rig.TuneOnsAsked;
            _r.Transport.AtTheBytes = m =>
            {
                if (!m.Contains("|transmit tune 1", StringComparison.Ordinal)) return;
                admitted.Set();
                go.Wait(10_000);
            };
            var writer = System.Threading.Tasks.Task.Run(() => _r.RunQueued());
            Assert.True(admitted.Wait(10_000));
            TheTuneIsAnsweredNotKeyed(revoke: true, thisTune);
            AnotherStationReportsTransmitting();
            _r.Transport.AtTheBytes = null;
            go.Set();
            Assert.True(writer.Wait(10_000));
            _r.RunQueued();
        }
        finally { go.Set(); _r.Transport.AtTheBytes = null; }
        Assert.Equal(new[] { "transmit tune 1" }, TunesWritten());
    }

    /// <summary>
    /// The ON refused at its bytes (round 4's road): its NotKeyed answer comes
    /// while it waits for the write gate. At its cache clean-up OFF,
    /// <paramref name="foreign"/> decides whether another station's report
    /// lands between that OFF's admission and its bytes.
    /// </summary>
    private bool TheCleanupOffMeetsAReport(bool foreign)
    {
        _r.Interlock(InterlockState.Ready);
        _r.Rig.TxTune = true;
        long thisTune = _r.Rig.TuneOnsAsked;
        bool revoked = false, reached = false;
        _r.Transport.BeforeTheBytes = m =>
        {
            if (!revoked && m.Contains("|transmit tune 1", StringComparison.Ordinal))
            {
                revoked = true;
                _r.Rig.RevokeTuneOnsThrough(thisTune, "test: answered while the ON waited for the write gate");
            }
            else if (revoked && !reached && m.Contains("|transmit tune 0", StringComparison.Ordinal))
            {
                reached = true;
                if (foreign) AnotherStationReportsTransmitting();
            }
        };
        try { _r.RunQueued(); }
        finally { _r.Transport.BeforeTheBytes = null; }
        Assert.True(revoked, "control: the ON reached the window before its bytes");
        Assert.DoesNotContain("transmit tune 1", TunesWritten());
        return reached;
    }

    [Fact]
    public void The_cache_clean_up_off_behind_a_refused_tune_is_kept_off_another_stations_carrier()
    {
        AssertTheDeskIsSafe();
        Assert.True(TheCleanupOffMeetsAReport(foreign: true), "control: the clean-up OFF reached the window before its bytes");
        Assert.Empty(TunesWritten());                                         // neither our ON nor an OFF over theirs
    }

    [Fact]
    public void Control_the_cache_clean_up_off_with_no_other_station_still_goes()
    {
        AssertTheDeskIsSafe();
        Assert.True(TheCleanupOffMeetsAReport(foreign: false));
        Assert.Equal(new[] { "transmit tune 0" }, TunesWritten());
        Assert.False(_r.Radio.TXTune);
    }

    // ── The Tune carrier button follows the flag down (#1442, repair round 6) ──
    // Codex: the button the press checked stayed checked after the tune off
    // behind a refused tune had cleared the rig's flag.

    /// <summary>The window's own handler on an uninitialized window, its button unhosted on a private STA thread.</summary>
    private bool? TheTuneButtonAfterTheFlagFalls(bool aTuneStillAsked)
    {
        bool? shown = null;
        Exception? failure = null;
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                var button = new System.Windows.Controls.Primitives.ToggleButton { IsChecked = true };   // the press checked it
                Assert.Null(System.Windows.PresentationSource.FromVisual(button));                   // no window, no presentation source
                var main = (MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
                typeof(MainWindow).GetField("TuneToggleButton", Any)!.SetValue(main, button);
                main.RigControl = _r.Rig;
                if (aTuneStillAsked) _r.Rig.TxTune = true;                    // a new press, still queued
                main.TuneToggleFollowsTheFlag();
                shown = button.IsChecked;
            }
            catch (Exception ex) { failure = ex; }
            finally { System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "the button test did not finish");
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        return shown;
    }

    [Fact]
    public void The_Tune_carrier_button_is_unchecked_when_the_tune_off_behind_a_refused_tune_clears_the_flag()
    {
        AssertTheDeskIsSafe();
        TheTuneIsAnsweredWhileItsWriterRuns(revoke: true);
        Assert.False(_r.Rig.TuneAskedOrUp, "control: the flag is down");
        Assert.Equal(false, TheTuneButtonAfterTheFlagFalls(aTuneStillAsked: false));
    }

    [Fact]
    public void Control_the_Tune_carrier_button_stays_checked_while_a_tune_of_ours_is_asked()
    {
        AssertTheDeskIsSafe();
        TheTuneIsAnsweredWhileItsWriterRuns(revoke: true);
        Assert.Equal(true, TheTuneButtonAfterTheFlagFalls(aTuneStillAsked: true));
        _r.Rig.TxTune = false;
        _r.RunQueued();
    }

    [Fact]
    public void The_tune_flags_fall_reaches_the_Tune_carrier_button()
    {
        AssertTheDeskIsSafe();
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRootForSource(), "JJFlexWpf", "MainWindow.xaml.cs"));
        int start = src.IndexOf("private void TuneCarrierFellHandler(long episode)", StringComparison.Ordinal);   // the episode it ends (#1452 repair round 5)
        int end = src.IndexOf("internal void TuneToggleFollowsTheFlag()", start, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        Assert.Contains("TuneToggleFollowsTheFlag();", src.Substring(start, end - start));
        Assert.Contains("RigControl.TuneCarrierFell += TuneCarrierFellHandler;", src);
    }

    [Fact]
    public void MainWindows_NotKeyed_tune_answer_revokes_the_ON_it_was_asked_for_before_it_speaks()
    {
        AssertTheDeskIsSafe();
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRootForSource(), "JJFlexWpf", "MainWindow.xaml.cs"));
        int start = src.IndexOf("private void AnnounceTuneWhenTheRadioAnswers()", StringComparison.Ordinal);
        int end = src.IndexOf("private DispatcherTimer? _tuneAnswerWatch;", start, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        string body = src.Substring(start, end - start);
        int asked = body.IndexOf("long thisTuneOn = rig.TuneOnsAsked;", StringComparison.Ordinal);
        int watch = body.IndexOf("new Radios.TuneAnswerWatch(", StringComparison.Ordinal);
        int notKeyed = body.IndexOf("else if (step == Radios.TuneWatchStep.NotKeyed)", StringComparison.Ordinal);
        int revoke = body.IndexOf("rig.RevokeTuneOnsThrough(thisTuneOn,", StringComparison.Ordinal);
        int speak = body.IndexOf("Radios.TuneAnswer.NotKeyedSentence(answer.Last, tune: true)", StringComparison.Ordinal);
        Assert.True(asked > 0 && asked < watch, "the tune's number is read at the press, before its watch");
        Assert.True(notKeyed > 0 && revoke > notKeyed && revoke < speak, "the NotKeyed branch revokes before it speaks");
    }

    // ── Repair round 2: "ended on its own" only for a real transmission the radio ended ──

    private void WithSpeakingController(Action<PttSafetyController> run)
    {
        var speaking = new PttSafetyController(() => _r.Rig, () => true,
            new PttConfig { ChirpEnabled = false, SpeechEnabled = true }, _ => { })
        {
            RadioRefusalClock = () => Environment.TickCount64 + _offset,
            RadioRefusalSaid = _said.Add,
        };
        try { run(speaking); }
        finally
        {
            if (speaking.IsTransmitting) speaking.EscapeUnlock();
            speaking.Dispose();
        }
    }

    private static string EndedOnItsOwn => Lexicon.Get("audio.ptt.radio_ended_transmission", ("receiving", "")).Trim();

    [Fact]
    public void A_carrier_that_falls_before_the_radio_ever_transmitted_is_not_said_to_have_been_ended_by_the_radio()
    {
        AssertTheDeskIsSafe();
        WithSpeakingController(speaking =>
        {
            _r.Interlock(InterlockState.Ready);
            speaking.ToggleLock();
            _r.Interlock(InterlockState.Receive);    // the radio never reported Transmitting for this key
            string marker = "marker " + Guid.NewGuid().ToString("N");
            ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
            speaking.RadioEndedTransmission();
            Assert.Equal(PttSafetyController.PttState.Idle, speaking.State);
            Assert.DoesNotContain(ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker),
                m => m.StartsWith(EndedOnItsOwn, StringComparison.Ordinal));
        });
    }

    [Fact]
    public void A_refused_key_whose_carrier_falls_is_released_quietly_and_the_reason_is_the_one_sentence()
    {
        AssertTheDeskIsSafe();
        WithSpeakingController(speaking =>
        {
            _r.Interlock(InterlockState.Ready);
            speaking.ToggleLock();
            TheRadioRefuses();
            string marker = "marker " + Guid.NewGuid().ToString("N");
            ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
            speaking.RadioEndedTransmission();
            Assert.Equal(PttSafetyController.PttState.Idle, speaking.State);
            Assert.Equal(marker, ScreenReaderOutput.RecentMessages.FirstOrDefault());   // nothing said at the fall
            _offset += TuneAnswer.WaitMs;
            speaking.StepRadioRefusalWatch();
            Assert.Equal(new[] { OutOfBand }, _said);                                   // the watch says why, once
        });
    }

    [Fact]
    public void A_carrier_that_falls_because_something_let_go_of_our_key_is_not_said_to_have_been_ended_by_the_radio()
    {
        // The hard kill drops the carrier through the rig itself, and the
        // carrier's report can reach the window before the kill's bookkeeping.
        AssertTheDeskIsSafe();
        WithSpeakingController(speaking =>
        {
            _r.Interlock(InterlockState.Ready);
            speaking.ToggleLock();
            _r.Interlock(InterlockState.Transmitting);
            speaking.StepRadioRefusalWatch();         // confirmed
            _r.Rig.Transmit = false;                   // the kill's own unkey, as TransmitKillSwitch.DropCarrier writes it
            _r.Interlock(InterlockState.Receive);
            string marker = "marker " + Guid.NewGuid().ToString("N");
            ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
            speaking.RadioEndedTransmission();
            Assert.Equal(PttSafetyController.PttState.Idle, speaking.State);
            Assert.DoesNotContain(ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker),
                m => m.StartsWith(EndedOnItsOwn, StringComparison.Ordinal));
        });
    }

    [Fact]
    public void An_arrow_refused_while_our_key_is_down_and_the_radio_is_not_transmitting_says_the_key_is_down()
    {
        AssertTheDeskIsSafe();
        var keyDown = FreqOutHandlers.RefusedTuneSpeech(FlexBase.TuneRefusal.Transmitting, VerbosityLevel.Terse, keyDownOnly: true);
        Assert.True(keyDown.Beep);
        Assert.False(keyDown.Arrived);
        Assert.Equal(Lexicon.Get("settings.tuning.refused_key_down"), keyDown.Sentence);
        // Control: the radio really transmitting keeps its own sentence.
        Assert.Equal(Lexicon.Get("settings.tuning.refused_transmitting"),
            FreqOutHandlers.RefusedTuneSpeech(FlexBase.TuneRefusal.Transmitting, VerbosityLevel.Terse).Sentence);
        // A locked slice is the slice, whatever the key.
        Assert.Equal(Lexicon.Get("settings.tuning.refused_slice_locked"),
            FreqOutHandlers.RefusedTuneSpeech(FlexBase.TuneRefusal.SliceLocked, VerbosityLevel.Terse, keyDownOnly: true).Sentence);
        // And the refusal asks the radio's own interlock which one it is.
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRootForSource(), "JJFlexWpf", "FreqOutHandlers.cs"));
        int say = src.IndexOf("internal void SayTuneRefused(", StringComparison.Ordinal);
        int end = src.IndexOf("internal static (bool Beep, string? Sentence, bool Arrived) RefusedTuneSpeech(", say, StringComparison.Ordinal);
        string body = src.Substring(say, end - say);
        Assert.Contains("why == FlexBase.TuneRefusal.Transmitting && !RadioReportsTransmitting()", body, StringComparison.Ordinal);
        Assert.Contains("Rig?.ReadTuneStanding().Transmitting == true", body, StringComparison.Ordinal);
        Assert.Contains("RefusedTuneSpeech(why, Radios.ScreenReaderOutput.CurrentVerbosity, keyDownOnly)", body, StringComparison.Ordinal);
    }

    // ── The Tune carrier button shows the truth (#1442, repair round 7) ──
    // Codex's re-check of round 6: a refresh that could not read the tune
    // write lock read "unknown" as "stopped" and unchecked a fresh tune of
    // ours; and a NotKeyed answer that revoked a still-queued ON left the
    // button checked, because a dropped ON raises no flag and so no fall.

    /// <summary>
    /// <paramref name="run"/> on a private STA thread, with the window's own
    /// handler on an uninitialized window and its button unhosted (no
    /// presentation source), checked as the press left it.
    /// </summary>
    private void OnAnUnhostedTuneButton(Action<MainWindow, System.Windows.Controls.Primitives.ToggleButton> run)
    {
        Exception? failure = null;
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                var button = new System.Windows.Controls.Primitives.ToggleButton { IsChecked = true };
                Assert.Null(System.Windows.PresentationSource.FromVisual(button));
                var main = (MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
                typeof(MainWindow).GetField("TuneToggleButton", Any)!.SetValue(main, button);
                main.RigControl = _r.Rig;
                run(main, button);
            }
            catch (Exception ex) { failure = ex; }
            finally { System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "the button test did not finish");
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>The tune write lock, held by another thread until the returned action lets it go.</summary>
    private Action HoldTheTuneWriteLock()
    {
        object gate = typeof(FlexBase).GetField("_tuneWriteGate", Any)!.GetValue(_r.Rig)!;
        var held = new System.Threading.ManualResetEventSlim();
        var release = new System.Threading.ManualResetEventSlim();
        var holder = new System.Threading.Thread(() =>
        {
            lock (gate) { held.Set(); release.Wait(30_000); }
        }) { IsBackground = true };
        holder.Start();
        Assert.True(held.Wait(10_000), "control: the lock was taken");
        return () => { release.Set(); Assert.True(holder.Join(10_000)); };
    }

    [Fact]
    public void A_refresh_during_a_fresh_tunes_write_leaves_the_button_checked_and_the_tune_keeps_it()
    {
        AssertTheDeskIsSafe();
        // Codex's schedule: the fresh ON in its writer, holding the tune write
        // lock across its bytes, when a refresh posted by an earlier fall reads.
        using var admitted = new System.Threading.ManualResetEventSlim();
        using var go = new System.Threading.ManualResetEventSlim();
        System.Threading.Tasks.Task? writer = null;
        try
        {
            _r.Interlock(InterlockState.Ready);
            _r.Rig.TxTune = true;
            _r.Transport.AtTheBytes = m =>
            {
                if (!m.Contains("|transmit tune 1", StringComparison.Ordinal)) return;
                admitted.Set();
                go.Wait(10_000);
            };
            writer = System.Threading.Tasks.Task.Run(() => _r.RunQueued());
            Assert.True(admitted.Wait(10_000), "control: the fresh ON is in its writer");
            Assert.Null(_r.Rig.TuneAskedOrUpWithoutWaiting);                   // unknown while it writes
            bool? whileWriting = null, pending = null, afterwards = null;
            OnAnUnhostedTuneButton((main, button) =>
            {
                main.TuneToggleFollowsTheFlag();
                whileWriting = button.IsChecked;
                pending = main.TuneToggleSettlePending;
                _r.Transport.AtTheBytes = null;
                go.Set();
                Assert.True(writer.Wait(10_000));
                main.TuneToggleFollowsTheFlag();                                  // the settle timer's own call
                afterwards = button.IsChecked;
                Assert.False(main.TuneToggleSettlePending);
            });
            Assert.Equal(true, whileWriting);                                   // unknown is not stopped
            Assert.Equal(true, pending);                                        // asked again once the write lets go
            Assert.Equal(true, afterwards);                                     // the fresh tune is up
            Assert.Equal(new[] { "transmit tune 1" }, TunesWritten());
        }
        finally
        {
            go.Set();
            _r.Transport.AtTheBytes = null;
            writer?.Wait(10_000);
            _r.Rig.TxTune = false;
            _r.RunQueued();
        }
    }

    [Fact]
    public void A_real_fall_read_while_a_tune_write_holds_the_lock_unchecks_the_button_once_it_lets_go()
    {
        AssertTheDeskIsSafe();
        Assert.False(_r.Rig.TuneAskedOrUp, "control: no tune of ours");
        bool? whileHeld = null, afterwards = null;
        OnAnUnhostedTuneButton((main, button) =>
        {
            var letGo = HoldTheTuneWriteLock();
            main.TuneToggleFollowsTheFlag();
            whileHeld = button.IsChecked;
            Assert.True(main.TuneToggleSettlePending);
            letGo();
            main.TuneToggleFollowsTheFlag();                                      // the settle timer's own call
            afterwards = button.IsChecked;
        });
        Assert.Equal(true, whileHeld);
        Assert.Equal(false, afterwards);
    }

    [Fact]
    public void A_NotKeyed_answer_that_revokes_a_queued_ON_unchecks_the_button()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _r.Rig.TxTune = true;                                                     // queued only
        long thisTune = _r.Rig.TuneOnsAsked;
        TheTuneIsAnsweredNotKeyed(revoke: true, thisTune);
        bool? shown = null;
        OnAnUnhostedTuneButton((main, button) => { main.TuneToggleFollowsTheFlag(); shown = button.IsChecked; });
        Assert.Equal(false, shown);
        _r.RunQueued();
        Assert.Empty(TunesWritten());
    }

    [Fact]
    public void Control_without_the_revocation_a_queued_ON_keeps_the_button_checked()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _r.Rig.TxTune = true;
        bool? shown = null;
        OnAnUnhostedTuneButton((main, button) => { main.TuneToggleFollowsTheFlag(); shown = button.IsChecked; });
        Assert.Equal(true, shown);
        _r.Rig.TxTune = false;
        _r.RunQueued();
    }

    [Fact]
    public void A_revocation_that_found_the_lock_busy_still_lets_the_button_uncheck()
    {
        AssertTheDeskIsSafe();
        // The revocation could not clear the queued flag (the lock was busy),
        // so the queue drops the ON later, raising nothing: the display does
        // not count a revoked ON.
        _r.Interlock(InterlockState.Ready);
        _r.Rig.TxTune = true;
        long thisTune = _r.Rig.TuneOnsAsked;
        var letGo = HoldTheTuneWriteLock();
        _r.Rig.RevokeTuneOnsThrough(thisTune, "test: answered while the lock was busy");
        letGo();
        Assert.True(_r.Rig.TuneAskedOrUp, "control: the doors still count it until the queue drops it");
        bool? shown = null;
        OnAnUnhostedTuneButton((main, button) => { main.TuneToggleFollowsTheFlag(); shown = button.IsChecked; });
        Assert.Equal(false, shown);
        _r.RunQueued();
        Assert.Empty(TunesWritten());
    }

    [Fact]
    public void MainWindows_NotKeyed_tune_answer_updates_the_button_after_it_revokes()
    {
        AssertTheDeskIsSafe();
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRootForSource(), "JJFlexWpf", "MainWindow.xaml.cs"));
        int start = src.IndexOf("private void AnnounceTuneWhenTheRadioAnswers()", StringComparison.Ordinal);
        int end = src.IndexOf("private DispatcherTimer? _tuneAnswerWatch;", start, StringComparison.Ordinal);
        string body = src.Substring(start, end - start);
        int revoke = body.IndexOf("rig.RevokeTuneOnsThrough(thisTuneOn,", StringComparison.Ordinal);
        int follow = body.IndexOf("TuneToggleFollowsTheFlag();", revoke, StringComparison.Ordinal);
        Assert.True(revoke > 0 && follow > revoke, "the NotKeyed branch updates the button after it revokes");
        // And a refresh that cannot read the lock is not read as stopped.
        int method = src.IndexOf("internal void TuneToggleFollowsTheFlag()", StringComparison.Ordinal);
        string refresh = src.Substring(method, src.IndexOf("private DispatcherTimer? _tuneToggleSettle;", method, StringComparison.Ordinal) - method);
        Assert.DoesNotContain("TuneAskedOrUpWithoutWaiting ?? false", refresh);
        Assert.Contains("SettleTuneToggleLater(button, rig);", refresh);
    }

    // ── #1462: a transmit refusal says the transmit form, never "Tune refused" ──
    // Lane B (#1418) gave the refusal sentence a transmit form for push to
    // talk, the lock and the radio's own warning, "switched at the merge"; the
    // switch was never made, so each of them said "Tune refused". Every test
    // here goes through the caller itself: the press refusal, the watch after
    // our key, the warning held back for a short press, and the rig's own
    // warning for a key nothing of ours answers.

    private static string TransmitSixtyDial => Lexicon.Get("audio.transmit_answer.refused_sixty_dial");
    private const string TransmitSixtyLead = "Transmit refused on 60 meters";

    /// <summary>
    /// One transmit slice of ours on 60 m, 5.332 USB, 1.5 kHz above channel 1's
    /// dial, and an operator licence for the US with the rules box off, so
    /// nothing of ours refuses before the radio does; the radio's refusal
    /// carries no reason, as the 8600's does there (#1418 F4).
    /// </summary>
    private void OneTransmitSliceOnSixtyMeters()
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        OneTransmitSlice();
        var slice = _r.Radio.SliceList.Single();
        typeof(Slice).GetField("_freq", Private)!.SetValue(slice, 5.332);
        typeof(FlexBase).GetField("_TXVFO", Private)!.SetValue(_r.Rig, 0);
        _r.Rig.Callouts.OperatorLicense = () => new LicenseConfig { Country = "US", EnforceTxRules = false, TxLockout = false };
    }

    /// <summary>The radio refuses on 60 m with an empty reason, and our own judge names the dial (the positive control that the 60 m branch is reached).</summary>
    private void TheRadioRefusesOnSixtyMeters()
    {
        _r.Interlock(InterlockState.NotReady);
        Reason(InterlockReason.None);
        Assert.Equal(SixtyMeterReason.Dial, _r.Rig.ReadTuneStanding().SixtyMeter);
    }

    private static void AssertNoTuneWords(IEnumerable<string> said) =>
        Assert.DoesNotContain(said, s => s.StartsWith("Tune", StringComparison.Ordinal));

    [Fact]
    public void Push_to_talk_refused_at_the_press_says_the_transmit_form()
    {
        AssertTheDeskIsSafe();
        TheRadioRefuses();
        _controller.PttDown();
        Assert.Empty(KeysWritten());                                   // control: refused at the press
        Assert.Equal(new[] { OutOfBand }, _said);
        Assert.Equal(OutOfBand, _status[^1]);
        AssertNoTuneWords(_said);
    }

    [Fact]
    public void The_lock_refused_at_the_press_says_the_transmit_form()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.NotReady);
        Reason(InterlockReason.PA_RANGE);
        _controller.ToggleLock();
        Assert.Empty(KeysWritten());
        Assert.Equal(new[] { Lexicon.Get("audio.transmit_answer.refused_pa_range") }, _said);
        AssertNoTuneWords(_said);
    }

    [Fact]
    public void Push_to_talk_refused_at_the_press_on_60_meters_says_transmit_refused_on_60_meters()
    {
        AssertTheDeskIsSafe();
        OneTransmitSliceOnSixtyMeters();
        TheRadioRefusesOnSixtyMeters();
        _controller.PttDown();
        Assert.Empty(KeysWritten());
        Assert.Equal(new[] { TransmitSixtyDial }, _said);
        Assert.StartsWith(TransmitSixtyLead, _said[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Push_to_talk_the_radio_refuses_after_the_key_says_the_transmit_form()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());                // control: the key went out
        TheRadioRefuses();
        TickAfter(2000);
        Assert.Equal(new[] { OutOfBand }, _said);
        Assert.Equal(OutOfBand, _status[^1]);
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);   // the ruled release, unchanged
        AssertNoTuneWords(_said);
    }

    [Fact]
    public void The_lock_the_radio_refuses_after_the_key_on_60_meters_says_transmit_refused_on_60_meters()
    {
        AssertTheDeskIsSafe();
        OneTransmitSliceOnSixtyMeters();
        _r.Interlock(InterlockState.Ready);
        _controller.ToggleLock();
        Assert.Equal(new[] { "xmit 1" }, KeysWritten());
        TheRadioRefusesOnSixtyMeters();
        TickAfter(2000);
        Assert.Equal(new[] { TransmitSixtyDial }, _said);
        Assert.StartsWith(TransmitSixtyLead, _said[0], StringComparison.Ordinal);
        Assert.Equal(PttSafetyController.PttState.Idle, _controller.State);   // the lock unlocks, as ruled
    }

    [Fact]
    public void A_short_press_answered_by_the_warning_held_back_for_it_says_the_transmit_form()
    {
        AssertTheDeskIsSafe();
        _r.Interlock(InterlockState.Ready);
        _controller.PttDown();
        TheRadioRefuses();
        TheRadioWarns();                                               // held back for the watch
        _controller.PttUp();
        _r.Interlock(InterlockState.Ready);                            // no longer refusing at the window's end
        Reason(InterlockReason.None);
        TickAfter(2000);
        Assert.Equal(new[] { OutOfBand }, _said);              // the held-back reading, said by the watch's host
        Assert.Empty(_radioSaid);
    }

    [Fact]
    public void The_radios_own_warning_for_a_key_nothing_of_ours_answers_says_the_transmit_form()
    {
        AssertTheDeskIsSafe();
        TheRadioRefuses();                                             // VOX, a foot switch or a hand microphone
        TheRadioWarns();
        Assert.Equal(new[] { OutOfBand }, _radioSaid);
        AssertNoTuneWords(_radioSaid);
    }

    [Fact]
    public void The_radios_own_warning_on_60_meters_says_transmit_refused_on_60_meters()
    {
        AssertTheDeskIsSafe();
        OneTransmitSliceOnSixtyMeters();
        TheRadioRefusesOnSixtyMeters();
        TheRadioWarns();
        Assert.Equal(new[] { TransmitSixtyDial }, _radioSaid);
        Assert.StartsWith(TransmitSixtyLead, _radioSaid[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Control_the_tune_and_tuner_answers_in_the_main_window_still_say_the_Tune_form()
    {
        // MainWindow's three answers (the tune carrier's, and the automatic
        // tuner's start, early and late) are Tune presses and keep the Tune
        // words. The form is stated at each call, so it cannot drift by default.
        AssertTheDeskIsSafe();
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRootForSource(), "JJFlexWpf", "MainWindow.xaml.cs"));
        string[] calls = System.Text.RegularExpressions.Regex.Matches(src, @"TuneAnswer\.NotKeyedSentence\(([^()]*)\)")
            .Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(new[] { "answer.Last, tune: true", "late, tune: true", "answer.Last, tune: true" }, calls);
        // And what that form says, beside the transmit form, for the reading these tests use.
        var refused = new TuneReading(false, false, false, true, InterlockReason.OUT_OF_BAND, PTTSource.None, false);
        Assert.Equal(Lexicon.Get("audio.tune.refused_out_of_band"), TuneAnswer.NotKeyedSentence(refused, tune: true));
        Assert.Equal(OutOfBand, TuneAnswer.NotKeyedSentence(refused, tune: false));
    }

    private static string RepoRootForSource()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "JJFlexRadio.sln"))) dir = System.IO.Path.GetDirectoryName(dir);
        Assert.True(dir != null, "repository root not found");
        return dir!;
    }
}
