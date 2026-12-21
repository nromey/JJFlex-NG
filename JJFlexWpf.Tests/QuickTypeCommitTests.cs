using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// What the two FreqOutHandlers ways onto 60 m — typed entry and the band
/// jump — owe the mode, and every sentence each can assemble for it (#312).
/// Pure static decisions: NO WINDOW, no FreqOutHandlers instance, no WPF
/// object is constructed here, so this class is desk-safe.
/// </summary>
/// <remarks>
/// <para>The third way, the channel rotation, is asserted in Radios.Tests
/// (SixtyMeterModeDeliveryTests), which also drives a real FlexBase's
/// RequestMode and reads the sentence past the speech gate. Here each path's
/// own arrival goes through the same <see cref="SixtyMeterModeDelivery.Compose"/>
/// for each outcome, so all three paths' wording is pinned.</para>
/// <para><b>Ruled 2026-10-20 (round two):</b> sent says "switching" and
/// nothing more; a refusal speaks about the MODE only. Round one's sentences
/// ("..., mode set to CW for digital segment", "..., and nothing was changed
/// because you are transmitting") fail these assertions.</para>
/// <para><b>What this cannot see:</b> that <c>SendTypedTune</c> (a typed change's apply, #1429) and
/// <c>BandJump</c> hand these to <c>SixtyMeterModeDelivery.Deliver</c>; that is
/// read in the source. Bench half: type 5.360 and Enter on the frequency field
/// while on AM, jump to 60 meters on LSB, and listen. Rewritten for the 2026
/// 60 m rule (#1172): CW on a channel and phone in the segment are kept now.</para>
/// </remarks>
public sealed class QuickTypeCommitTests
{
    private static string Say(string arrival, SixtyMeterChannels.ModeCorrection c, ModeRequestOutcome o)
        => SixtyMeterModeDelivery.Compose(arrival, c, o);

    // ---------------- typed entry ----------------

    [Fact]
    public void Typing_a_frequency_inside_the_60m_segment_on_AM_asks_for_USB()
    {
        // Since the 2026 rule (#1172) phone, CW and data are all lawful in the
        // segment; AM is a mode it still corrects.
        var o = FreqOutHandlers.QuickTypeCommitOutcome("US", 5_360_000, "AM", "5.360 megahertz");

        Assert.Equal("USB", o.Correction?.RequiredMode);
        Assert.Equal("Frequency set to 5.360 megahertz", o.Arrival);
        Assert.Equal("Frequency set to 5.360 megahertz, switching to USB",
            Say(o.Arrival, o.Correction!, ModeRequestOutcome.Sent));
        Assert.Equal("Frequency set to 5.360 megahertz, the mode could not be changed to USB while transmitting",
            Say(o.Arrival, o.Correction!, ModeRequestOutcome.RefusedTransmitting));
        Assert.Equal("Frequency set to 5.360 megahertz, the mode could not be changed to USB",
            Say(o.Arrival, o.Correction!, ModeRequestOutcome.RefusedNoSlice));
        Assert.Equal("Frequency set to 5.360 megahertz, the mode could not be changed to USB",
            Say(o.Arrival, o.Correction!, ModeRequestOutcome.RefusedNotRunning));
    }

    [Fact]
    public void Typing_a_60m_channel_on_LSB_asks_for_USB_as_the_band_jump_does()
    {
        var o = FreqOutHandlers.QuickTypeCommitOutcome("US", 5_330_500, "LSB", "5.3305 megahertz");

        Assert.Equal("USB", o.Correction?.RequiredMode);
        Assert.Equal("Frequency set to 5.3305 megahertz, switching to USB",
            Say(o.Arrival, o.Correction!, ModeRequestOutcome.Sent));
    }

    [Theory]
    [InlineData(5_360_000UL, "DIGU")]
    [InlineData(5_360_000UL, "CW")]
    [InlineData(5_360_000UL, "USB")]       // phone in the segment is lawful now
    [InlineData(5_360_000UL, "LSB")]
    [InlineData(5_360_000UL, "RTTY")]
    [InlineData(5_332_000UL, "CW")]        // CW on a channel centre is the rule's own placement
    [InlineData(5_346_500UL, "DIGU")]      // data on a channel is lawful now
    [InlineData(5_330_500UL, "USB")]
    [InlineData(5_332_000UL, "USB")]       // the mode is kept; typed entry never moves the dial (judged at transmit time)
    [InlineData(14_200_000UL, "USB")]
    [InlineData(7_030_000UL, "LSB")]
    public void Anything_already_permitted_or_off_60m_is_unchanged(ulong hz, string mode)
    {
        var o = FreqOutHandlers.QuickTypeCommitOutcome("US", hz, mode, "the frequency");

        Assert.Null(o.Correction);
        Assert.Equal("Frequency set to the frequency", o.Arrival);
    }

    [Fact]
    public void With_no_rig_there_is_no_mode_to_correct()
    {
        var o = FreqOutHandlers.QuickTypeCommitOutcome("US", 5_360_000, null, "5.360 megahertz");

        Assert.Null(o.Correction);
        Assert.Equal("Frequency set to 5.360 megahertz", o.Arrival);
    }

    // ---------------- thousands separator (Noel, 2026-10-25 20:35) ----------------

    [Theory]
    [InlineData("14,225.000", 14.225)]   // his example: grouped thousands are kilohertz
    [InlineData("14,225", 14.225)]
    [InlineData("7,074", 7.074)]
    [InlineData("14,225.5", 14.2255)]
    [InlineData("14.225", 14.225)]       // unchanged: a decimal with no grouping is megahertz
    [InlineData("14.2", 14.2)]
    [InlineData("14225", 14.225)]        // unchanged: plain digits are kilohertz
    [InlineData("0.5", 0.5)]
    public void A_comma_in_a_typed_frequency_is_a_thousands_separator(string typed, double mhz)
    {
        // The one reader of a typed frequency since #1429 step 6.
        Assert.True(Radios.TypedFrequency.TryRead(typed, out ulong hz), typed);
        Assert.Equal(mhz, hz / 1_000_000.0, 6);
    }

    [Fact]
    public void Grouping_never_rescues_a_frequency_out_of_range()
    {
        Assert.False(Radios.TypedFrequency.TryRead("1,000,000", out _));   // a gigahertz
        Assert.False(Radios.TypedFrequency.TryRead("14225.000", out _));   // ungrouped, read as megahertz, as before
    }

    /// <summary>
    /// The field's cleared field reads the old short forms again (Noel's J6,
    /// "B", 2026-12-18), through the reader it is pinned to, and still refuses
    /// a badly grouped number.
    /// </summary>
    [Theory]
    [InlineData("14.25.0", 14_250_000UL)]
    [InlineData(".250", 250_000UL)]
    [InlineData("14.", 14_000_000UL)]
    [InlineData("00014.225", 14_225_000UL)]
    public void The_field_reads_the_old_short_forms(string typed, ulong hz)
    {
        Assert.True(Radios.TypedFrequency.TryRead(typed, out ulong got), typed);
        Assert.Equal(hz, got);
    }

    [Theory]
    [InlineData("1,4225")]
    [InlineData("14,25")]
    [InlineData(".")]
    [InlineData("14.2250000")]
    public void The_field_still_refuses_a_bad_group_and_extra_decimals(string typed)
    {
        Assert.False(Radios.TypedFrequency.TryRead(typed, out _), typed);
    }

    // ---------------- leaving the field (Noel, 2026-10-25 20:49) ----------------

    [Theory]
    [InlineData("Freq", "SMeter", true)]
    [InlineData("Freq", "Slice", true)]
    [InlineData("Freq", null, true)]       // focus left the display altogether
    [InlineData("Freq", "Freq", false)]    // a move within the field keeps the number
    [InlineData("SMeter", "Freq", false)]  // arriving is not leaving
    [InlineData("SMeter", "Mode", false)]
    public void Leaving_the_Frequency_field_ends_an_unfinished_number(string from, string? to, bool ends)
        => Assert.Equal(ends, FreqOutHandlers.LeavingEndsNumberEntry(from, to));

    // ---------------- band jump ----------------

    [Fact]
    public void A_band_jump_to_a_60m_channel_on_LSB_asks_for_USB_and_says_only_what_is_known()
    {
        var o = FreqOutHandlers.BandJumpOutcome("60 meter", "5.3305 megahertz", true, "US", 5_330_500, "LSB");

        Assert.Equal("USB", o.Correction?.RequiredMode);
        Assert.Equal("60 meter band, 5.3305 megahertz", o.Arrival);
        Assert.Equal("60 meter band, 5.3305 megahertz, switching to USB",
            Say(o.Arrival, o.Correction!, ModeRequestOutcome.Sent));
        Assert.Equal("60 meter band, 5.3305 megahertz, the mode could not be changed to USB while transmitting",
            Say(o.Arrival, o.Correction!, ModeRequestOutcome.RefusedTransmitting));
        Assert.Equal("60 meter band, 5.3305 megahertz, the mode could not be changed to USB",
            Say(o.Arrival, o.Correction!, ModeRequestOutcome.RefusedNoSlice));
    }

    [Fact]
    public void A_band_jump_to_a_60m_channel_on_CW_keeps_CW()
    {
        // Until the 2026 rule (#1172) this asked for USB at the centre, which
        // turned a lawful CW carrier into a USB signal half outside the channel.
        var o = FreqOutHandlers.BandJumpOutcome("60 meter", "5.332 megahertz", true, "US", 5_332_000, "CW");
        Assert.Null(o.Correction);
    }

    [Fact]
    public void A_band_jump_that_needs_no_correction_is_the_old_sentence()
    {
        var onChannel = FreqOutHandlers.BandJumpOutcome("60 meter", "5.3305 megahertz", true, "US", 5_330_500, "USB");
        Assert.Null(onChannel.Correction);
        Assert.Equal("60 meter band, 5.3305 megahertz", onChannel.Arrival);

        var elsewhere = FreqOutHandlers.BandJumpOutcome("20 meter", "14.200 megahertz", false, "US", 14_200_000, "LSB");
        Assert.Null(elsewhere.Correction);
        Assert.Equal("20 meter band, 14.200 megahertz", elsewhere.Arrival);
    }

    [Fact]
    public void The_band_jump_snaps_60m_through_the_table_and_no_longer_hardcodes_a_channel()
    {
        // Read in the source: the no-memory default and the snap both come
        // from SixtyMeterChannels, so a remembered 5330.5 USB is not moved to
        // the centre, and no 5_332_000 survives in the jump (#1172). The snap
        // itself is asserted in Radios.Tests' SixtyMeterRotationTests.
        var dir = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        string text = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!.FullName, "JJFlexWpf", "FreqOutHandlers.cs"));
        int jump = text.IndexOf("public void BandJump(Bands.BandNames targetBand, FlexBase.TuneTarget target = FlexBase.TuneTarget.Shown)", System.StringComparison.Ordinal);
        Assert.True(jump > 0);
        int tune = text.IndexOf("if (!TuneTo(targetFreq, target))", jump, System.StringComparison.Ordinal);
        Assert.True(tune > jump);
        string body = text.Substring(jump, tune - jump);
        Assert.Contains("SixtyMeterChannels.DefaultDialHz(", body, System.StringComparison.Ordinal);
        Assert.Contains("targetFreq = SixtyMeterChannels.SnapToDial(", body, System.StringComparison.Ordinal);
        Assert.DoesNotContain("5_332_000", body, System.StringComparison.Ordinal);
        Assert.True(body.IndexOf("SnapToDial(", System.StringComparison.Ordinal)
            > body.IndexOf("BandMem.GetFrequency(", System.StringComparison.Ordinal),
            "the snap must run after the remembered frequency is read");
    }

    // ---------------- J28: a typed frequency waits for the radio ----------------
    // Ruled by Noel 2026-11-06 16:52: "Terse should just do an error beep and
    // say unable to tune this frequency. Heck, maybe both places could say that."

    [Theory]
    [InlineData(VerbosityLevel.Terse)]
    [InlineData(VerbosityLevel.Chatty)]
    public void A_refused_typed_frequency_beeps_and_says_unable_at_terse_and_chatty(VerbosityLevel level)
    {
        var said = FreqOutHandlers.TypedTuneSpeech(FlexBase.TuneAnswer.Refused, level);
        Assert.True(said.Beep);
        Assert.Equal("Unable to tune this frequency", said.Sentence);
        Assert.False(said.Arrived);
    }

    [Fact]
    public void An_accepted_typed_frequency_says_its_arrival_and_nothing_else()
    {
        var said = FreqOutHandlers.TypedTuneSpeech(FlexBase.TuneAnswer.Accepted, VerbosityLevel.Terse);
        Assert.False(said.Beep);
        Assert.Null(said.Sentence);
        Assert.True(said.Arrived);
    }

    [Fact]
    public void A_typed_frequency_with_no_answer_says_so_without_the_refusal_beep()
    {
        var said = FreqOutHandlers.TypedTuneSpeech(FlexBase.TuneAnswer.NoAnswerYet, VerbosityLevel.Terse);
        Assert.False(said.Beep);
        Assert.Equal("No answer from the radio yet", said.Sentence);
        Assert.False(said.Arrived);
    }

    [Fact]
    public void The_commit_no_longer_says_the_frequency_was_set_before_the_radio_answers()
    {
        // Read in the source, as this class reads the delivery: the commit
        // hands its tune to the rig and says nothing about the frequency until
        // the answer comes; the arrival sentence is said only on Accepted.
        var dir = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        string text = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!.FullName, "JJFlexWpf", "FreqOutHandlers.cs"));
        // The commit is SendTypedTune since #1429 (CommitQuickType went with
        // quick-type); the same rules hold for the one tune a typed change sends.
        int commit = text.IndexOf("private void SendTypedTune(ulong freqHz, FlexBase.TuneTarget target)", System.StringComparison.Ordinal);
        int end = text.IndexOf("internal static (SixtyMeterChannels.ModeCorrection? Correction, string Arrival) QuickTypeCommitOutcome(", commit, System.StringComparison.Ordinal);
        Assert.True(commit > 0 && end > commit);
        string body = text.Substring(commit, end - commit);
        Assert.Contains("TuneAwaitingAnswer(freqHz, target,", body, System.StringComparison.Ordinal);
        Assert.DoesNotContain("SetRXFrequency?.Invoke(freqHz)", body, System.StringComparison.Ordinal);
        Assert.DoesNotContain("QuickTypeCommitOutcome(", body.Substring(0, body.IndexOf("TuneAwaitingAnswer(freqHz, target,", System.StringComparison.Ordinal)), System.StringComparison.Ordinal);
        int say = text.IndexOf("private void SayTypedTuneAnswer(", System.StringComparison.Ordinal);
        Assert.True(say > 0, "nothing says the radio's answer to a typed frequency");
        string sayBody = text.Substring(say, 2500);
        int speech = text.IndexOf("private static bool SayTypedTuneSpeech(", System.StringComparison.Ordinal);
        Assert.True(speech > 0);
        Assert.Contains("EarconPlayer.LeaderInvalidTone();", text.Substring(speech, 800), System.StringComparison.Ordinal);
        Assert.True(sayBody.IndexOf("if (!said.Arrived) return;", System.StringComparison.Ordinal)
            < sayBody.IndexOf("QuickTypeCommitOutcome(", System.StringComparison.Ordinal),
            "the arrival is said before the radio accepted the tune");
        // Round five (T1): asked first, as the window runs it; and only the typed tune's own rig is acted on.
        int stale = sayBody.IndexOf("TypedTuneAnswerStale(Rig, tune, answer)", System.StringComparison.Ordinal);
        Assert.True(stale > 0 && stale < sayBody.IndexOf("TypedTuneSpeech(answer", System.StringComparison.Ordinal),
            "the answer is said before it is asked whether it is still about the radio");
        Assert.Contains("var rig = tune.Rig;", sayBody, System.StringComparison.Ordinal);
        // Round six (T2): the side effects only on the slice it was tuned on.
        int onSelected = sayBody.IndexOf("if (!tune.TypedOnTheSelectedSlice)", System.StringComparison.Ordinal);
        Assert.True(onSelected > 0
            && onSelected < sayBody.IndexOf("CheckBandBoundary(freqHz);", System.StringComparison.Ordinal)
            && onSelected < sayBody.IndexOf("SixtyMeterModeDelivery.Deliver(", System.StringComparison.Ordinal),
            "a side effect on the selected slice runs before asking whether that is the slice it was tuned on");
        Assert.DoesNotContain("var rig = Rig;", sayBody, System.StringComparison.Ordinal);
    }

    // ---------------- Round five, Codex's re-check T1: the answer's authority ----------------

    private static FlexBase.TypedTune RefusedTuneOn(FlexBase rig)
    {
        // A rig with no radio refuses at once, and hands back the tune it was for.
        FlexBase.TypedTune? got = null;
        rig.TuneAwaitingAnswer(14_200_000, FlexBase.TuneTarget.Shown, (answer, tune) => got = tune);
        Assert.NotNull(got);
        return got!;
    }

    [Fact]
    public void An_answer_for_a_rig_the_window_no_longer_holds_is_not_said_or_acted_on()
    {
        // Codex's rig-switch schedule: the answer reached the window after its
        // rig had been replaced, and the 60 m correction switched the
        // REPLACEMENT radio to CW.
        var original = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" }) { SuppressSpeech = true };
        var replacement = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" }) { SuppressSpeech = true };
        var tune = RefusedTuneOn(original);
        Assert.Same(original, tune.Rig);
        Assert.Null(FreqOutHandlers.TypedTuneAnswerStale(original, tune, FlexBase.TuneAnswer.Refused));   // control
        Assert.NotNull(FreqOutHandlers.TypedTuneAnswerStale(replacement, tune, FlexBase.TuneAnswer.Refused));
        Assert.NotNull(FreqOutHandlers.TypedTuneAnswerStale(null, tune, FlexBase.TuneAnswer.Refused));
    }
}
