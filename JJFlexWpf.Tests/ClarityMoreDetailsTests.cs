using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using JJPortaudio;
using Radios;
using Radios.Listenback;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// JJ Clarity's report, plain first, and More details (Sprint 49 words, round four, ruled by Noel 2026-12-13).
/// The three assembled sample reports in Codex's round four come out of the real <see cref="ClaritySuggestFlow.Report"/>
/// and <see cref="ClaritySuggestFlow.Details"/> word for word, from outcomes carrying the samples' own figures; and the
/// More details button and its text are built the way the window builds them, as unhosted controls.
/// </summary>
/// <remarks>Windowless: every test asserts an MTA thread, and the controls are built on a private STA thread with no presentation source.</remarks>
public sealed class ClarityMoreDetailsTests
{
    // ── Codex's round four, "Complete assembled reports" (plain-first report lines 1369 to 1507), verbatim ──

    private static readonly string[] Sample1Main =
    {
        "JJ Clarity checked your newest off-air take.",
        "Radio for this take, FLEX-8600. Mode, USB. Date and time, Sunday, December 13, 2026, 9:15 AM.",
        "The take includes the sound of your voice through the radio's audio settings.",
        "Your voice sounds a little dull on this take. To help it cut through, the suggestion uses JJ Clarity brightness with its amount set to 94 percent.",
        "On your voice recording, JJ Clarity predicts enough of a change to bring the brighter part of your voice into balance.",
        "Your voice sounds a little thin on this take. To give it more body, the suggestion uses JJ Clarity fullness with its amount set to 27.1 percent.",
        "The preview used your saved transmit settings. The result on the radio can sound different.",
        "Hear Before and Hear After use your saved voice recording.",
        "The two previews may play at different loudness levels.",
        "Compare Hear Before and Hear After. Then choose Keep, Adjust or Discard. Keep also switches on JJ Clarity.",
        "Your settings are as you left them.",
    };

    private static readonly string[] Sample1Details =
    {
        "During the take, the radio's speech processor was on, with level 50. The compander was off, with level 30. The radio's microphone gain was 42. Those settings can affect the balance JJ Clarity measured.",
        "The reference compares each part of your voice with the middle frequencies from 500 to 1250 hertz inside your filter. A minus gap means that part of your voice is above the reference target. JJ Clarity considers a change from a gap of 3 decibels for brightness or 4 decibels for fullness.",
        "The brightness gap is 6 decibels against the reference speech balance. JJ Clarity checks the part of the voice from 1600 to 3150 hertz that fits through your transmit filter.",
        "JJ Clarity brightness uses 94 percent amount, starts at 1600 hertz and uses 23 decibels of drive with even harmonics. It adds upper harmonics that may help the words stand out on the air.",
        "Between 1600 and 2500 hertz, the predicted brightness increase is 6 decibels relative to the middle of your voice. On your voice recording that would bring this part of your voice to about the reference target.",
        "The brightness estimate comes from your voice recording at JJ Clarity's output. The radio's processing can change the result. Make a new off-air take in the Check Your Audio tool to hear how the settings work together.",
        "The fullness gap is 9 decibels against the reference speech balance. JJ Clarity checks the part of the voice from 160 to 315 hertz that fits through your transmit filter.",
        "JJ Clarity fullness uses 27.1 percent amount, works up to 150 hertz and uses 6 decibels of drive with both even and odd harmonics. It adds harmonics from the lower part of your voice, which may give your signal more body.",
        "The setting comes from the balance of your off-air take. The preview checks the peaks on your voice recording. You can compare Hear Before and Hear After to judge the change in body.",
        "JJ Clarity previewed your saved settings at 48 kilohertz. The radio's transmit mode and sample rate can change what you hear on the air.",
        "The saved voice recording for the preview was take-2026-12-13-091200.",
        "The previews play at their rendered levels. A difference in loudness can make the change in tone harder to judge.",
    };

    private static readonly string[] Sample2Main =
    {
        "JJ Clarity checked your newest off-air take.",
        "Radio for this take, FLEX-8600. Mode, USB. Date and time, Sunday, December 13, 2026, 9:15 AM.",
        "The take includes the sound of your voice through the radio's audio settings.",
        "JJ Clarity can't suggest a lower starting frequency to make your voice brighter. The preview showed that the change would raise the peaks too far.",
        "To try again, turn down Compressor makeup gain, then ask JJ Clarity for a new suggestion.",
        "Your voice sounds a little thin on this take. To give it more body, the suggestion uses JJ Clarity fullness with its amount set to 27 percent.",
        "Hear Before and Hear After use your saved voice recording.",
        "Compare Hear Before and Hear After. Then choose Keep, Adjust or Discard.",
        "Your settings are as you left them.",
    };

    private static readonly string[] Sample2Details =
    {
        "During the take, the radio's speech processor was on, with level 50. The compander was off, with level 30. The radio's microphone gain was 42. Those settings can affect the balance JJ Clarity measured.",
        "The reference compares each part of your voice with the middle frequencies from 500 to 1250 hertz inside your filter. A minus gap means that part of your voice is above the reference target. JJ Clarity considers a change from a gap of 3 decibels for brightness or 4 decibels for fullness.",
        "The brightness gap is 6 decibels against the reference speech balance. JJ Clarity checks the part of the voice from 1600 to 3150 hertz that fits through your transmit filter.",
        "At 2000 hertz, the largest predicted brightness increase was 0.3 decibels. The proposed setting at 1600 hertz was predicted to add 1.9 decibels before the peak check. JJ Clarity passed over that setting to avoid raising the peaks too far.",
        "The fullness gap is 9 decibels against the reference speech balance. JJ Clarity checks the part of the voice from 160 to 315 hertz that fits through your transmit filter.",
        "JJ Clarity fullness uses 27 percent amount, works up to 150 hertz and uses 6 decibels of drive with both even and odd harmonics. It adds harmonics from the lower part of your voice, which may give your signal more body.",
        "The setting comes from the balance of your off-air take. The preview checks the peaks on your voice recording. You can compare Hear Before and Hear After to judge the change in body.",
        "The sample peak before the limiter was minus 1.2 dBFS with your current settings and minus 0.4 dBFS in the final comparison.",
        "The preview checked the limiter ceiling of 0 dBFS as well as the number of samples over full scale.",
        "The saved voice recording for the preview was take-2026-12-13-091200.",
    };

    private static readonly string[] Sample3Main =
    {
        "JJ Clarity checked your newest off-air take.",
        "Radio for this take, FLEX-8600. Mode, USB. Date and time, Sunday, December 13, 2026, 9:15 AM.",
        "The take includes the sound of your voice through the radio's audio settings.",
        "Your voice has enough brightness on this take. JJ Clarity suggests keeping your brightness setting.",
        "Your voice has enough body on this take. JJ Clarity suggests keeping your fullness setting.",
        "JJ Clarity suggests keeping your settings for the parts of your voice it could measure.",
        "Your settings are as you left them.",
    };

    private static readonly string[] Sample3Details =
    {
        "During the take, the radio's speech processor was on, with level 50. The compander was off, with level 30. The radio's microphone gain was 42. Those settings can affect the balance JJ Clarity measured.",
        "The reference compares each part of your voice with the middle frequencies from 500 to 1250 hertz inside your filter. A minus gap means that part of your voice is above the reference target. JJ Clarity considers a change from a gap of 3 decibels for brightness or 4 decibels for fullness.",
        "The brightness gap is 1 decibel against the reference speech balance. JJ Clarity checks the part of the voice from 1600 to 3150 hertz that fits through your transmit filter.",
        "The brightness gap falls below the 3 decibels that would prompt another change. Keeping the current setting preserves the balance in your take.",
        "The fullness gap is minus 1 decibel against the reference speech balance. JJ Clarity checks the part of the voice from 160 to 315 hertz that fits through your transmit filter.",
        "The fullness gap falls below the 4 decibels that would prompt another change. Keeping the current setting preserves the body in your take.",
        "JJ Clarity found enough brightness or fullness in every part it could measure. Keeping your settings preserves the balance it measured.",
    };

    private static readonly RadioProcessingFacts SampleRadio = new("True", "50", "False", "30", "42");

    private static readonly DateTimeOffset SampleMade = new(new DateTime(2026, 12, 13, 9, 15, 0, DateTimeKind.Local));

    private static ClarityBand Band(float tune, float drive, float mix, ClarityHarmonics harmonics) => new(true, tune, drive, mix, harmonics);

    private static readonly ClaritySettings Off = new(ClaritySettings.Default.High.WithEnabled(false), ClaritySettings.Default.Low.WithEnabled(false));

    private static ClarityProposal Proposal(ClaritySettings proposed, ClarityJudgement brightness, ClarityJudgement fullness, double presence, double fullnessGap, bool takeMadeWithItOn = true) =>
        new(takeMadeWithItOn ? ClaritySettings.Default : Off, proposed, brightness, fullness, presence, fullnessGap, 0, Array.Empty<BandDeviation>());

    private static ClaritySuggestFlow.Outcome Outcome(ClaritySuggestResult result, bool clarityOn = false, ClarityProposal? offer = null,
        ChainAudition.MatchedPair? pair = null, bool rendered = false, AuditionLiveState? live = null, bool retained = false,
        bool compressorOn = false, float? makeup = null) => new()
    {
        Result = result,
        Current = new TxClaritySetup { Enabled = clarityOn },
        TakeMode = "USB", TakeRadio = "FLEX-8600", TakeMade = SampleMade,
        Retained = retained ? ClaritySuggestFlow.RetainedKind.RecordingsTake : ClaritySuggestFlow.RetainedKind.None,
        RetainedName = retained ? "take-2026-12-13-091200" : "",
        Offer = offer, Pair = pair, Rate = 48000, Rendered = rendered, Live = live,
        CompressorOn = compressorOn, CompressorMakeupDb = makeup,
    };

    /// <summary>Brightness and fullness offered: the generated-audio outcome's figures, no live radio, the previews not level-matched.</summary>
    private static ClaritySuggestFlow.Outcome SampleOne()
    {
        var proposed = ClaritySettings.Default.WithHigh(Band(1600, 23, 94, ClarityHarmonics.Even)).WithLow(Band(150, 6, 27.1f, ClarityHarmonics.Both));
        var offer = Proposal(proposed, ClarityJudgement.Proposed, ClarityJudgement.Proposed, 6, 9, takeMadeWithItOn: false);
        var guard = new ClarityGuardResult(offer, false, false, 0, 0, 0, -3, -2, null);
        var result = new ClaritySuggestResult(true, default, ClaritySuggestSource.OffAirTake, SampleRadio, null!, offer, guard)
        {
            Solved = offer,
            Prediction = new ClarityLiftPrediction(6, 6, 6, 8, ClarityLiftLimit.None, 1600, 2500) { TuneHz = 1600, TunesTried = new[] { 1600f } },
        };
        return Outcome(result, offer: offer, pair: new ChainAudition.MatchedPair(new float[1], new float[1], 0, false), rendered: true, retained: true);
    }

    /// <summary>A lower brightness start refused on peaks, the compressor on with makeup gain to turn down, and a fullness offer; a radio in a voice mode at the preview rate.</summary>
    private static ClaritySuggestFlow.Outcome SampleTwo()
    {
        var proposed = ClaritySettings.Default.WithLow(Band(150, 6, 27, ClarityHarmonics.Both));
        var offer = Proposal(proposed, ClarityJudgement.CannotLiftItMeasurably, ClarityJudgement.Proposed, 6, 9);
        var guard = new ClarityGuardResult(offer, false, false, 0, 0, 0, -1.2, -0.4, 0);
        var result = new ClaritySuggestResult(true, default, ClaritySuggestSource.OffAirTake, SampleRadio, null!, offer, guard)
        {
            Solved = offer,
            Prediction = new ClarityLiftPrediction(6, 0, 0, 1.9, ClarityLiftLimit.PeakGuard, 1600, 2500)
            {
                TuneHz = 2000, MostAtFirstTuneDb = 0.3, RefusedLowerTuneHz = 1600, RefusedLowerLiftDb = 1.9, TunesTried = new[] { 2000f, 1600f },
            },
        };
        var live = new AuditionLiveState(new AuditionLiveGate(true, -40, true), "USB", false) { TransmitRateHz = 48000 };
        return Outcome(result, clarityOn: true, offer: offer, pair: new ChainAudition.MatchedPair(new float[1], new float[1], 0, true), rendered: true,
            live: live, retained: true, compressorOn: true, makeup: 6);
    }

    /// <summary>Both bands judged, nothing needed, no recording to preview: one band 1 decibel short, the other 1 above.</summary>
    private static ClaritySuggestFlow.Outcome SampleThree()
    {
        var proposal = Proposal(ClaritySettings.Default, ClarityJudgement.AlreadyEnough, ClarityJudgement.AlreadyEnough, 1, -1);
        var result = new ClaritySuggestResult(true, default, ClaritySuggestSource.OffAirTake, SampleRadio, null!, proposal, null!);
        return Outcome(result, clarityOn: true);
    }

    /// <summary>
    /// The take's date and time as the operator's own culture writes it. The samples are in US English; the one
    /// difference from Codex's text is that culture's long date and short time, which has no comma before the time
    /// ("Sunday, December 13, 2026 9:15 AM"). The words are the same; reported, not changed.
    /// </summary>
    private static string[] InUsEnglish(Func<IReadOnlyList<string>> report)
    {
        var was = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            return report().ToArray();
        }
        finally { CultureInfo.CurrentCulture = was; }
    }

    private static string[] WithTheCulturesDate(string[] sample) =>
        sample.Select(s => s.Replace("Sunday, December 13, 2026, 9:15 AM", ClaritySuggestFlow.WhenText(SampleMade), StringComparison.Ordinal)).ToArray();

    [Fact]
    public void Sample_one_brightness_and_fullness_offered_comes_out_word_for_word()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var o = SampleOne();
        Assert.Equal(WithTheCulturesDate(Sample1Main), InUsEnglish(() => ClaritySuggestFlow.Report(o)));
        Assert.Equal(Sample1Details, InUsEnglish(() => ClaritySuggestFlow.Details(o)));
    }

    [Fact]
    public void Sample_two_brightness_refused_on_peaks_and_fullness_offered_comes_out_word_for_word()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var o = SampleTwo();
        Assert.True(o.CompressorMakeupAboveMinimum);
        Assert.Equal(WithTheCulturesDate(Sample2Main), InUsEnglish(() => ClaritySuggestFlow.Report(o)));
        Assert.Equal(Sample2Details, InUsEnglish(() => ClaritySuggestFlow.Details(o)));
    }

    [Fact]
    public void Sample_three_nothing_needed_comes_out_word_for_word()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var o = SampleThree();
        Assert.Equal(WithTheCulturesDate(Sample3Main), InUsEnglish(() => ClaritySuggestFlow.Report(o)));
        Assert.Equal(Sample3Details, InUsEnglish(() => ClaritySuggestFlow.Details(o)));
    }

    [Fact]
    public void The_samples_date_differs_only_by_the_cultures_comma()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string ours = InUsEnglish(() => new[] { ClaritySuggestFlow.WhenText(SampleMade) })[0];
        Assert.Equal("Sunday, December 13, 2026, 9:15 AM", ours.Replace(" 9:15", ", 9:15", StringComparison.Ordinal));
    }

    // ── A bypassed live mode (the words repair, Codex's blocker 2): the mode fact always; the listening clause only
    //    when there is something to hear, and More details' Keep clause only when there is something to keep ──

    private static AuditionLiveState Bypassed(string mode = "DIGU") =>
        new(new AuditionLiveGate(true, -40, true), mode, true) { TransmitRateHz = 48000 };

    private static string ListenRow(string mode = "DIGU") => Lexicon.Get("audio.clarity_suggest.stands_aside", ("mode", mode));
    private static string KeepRow(string mode = "DIGU") => Lexicon.Get("audio.clarity_suggest.details.stands_aside", ("mode", mode));
    private static string ModeOnly(string mode = "DIGU") => Lexicon.Get("audio.audition.verdict.mode_stands_aside", ("mode", mode));

    /// <summary>A guard that ran and left nothing to offer: both bands already enough (an already-balanced voice).</summary>
    private static ClaritySuggestFlow.Outcome NothingOffered(AuditionLiveState live)
    {
        var nothing = Proposal(ClaritySettings.Default, ClarityJudgement.AlreadyEnough, ClarityJudgement.AlreadyEnough, 1, -1);
        var guard = new ClarityGuardResult(nothing, false, false, 0, 0, 0, -3, -3, null);
        var result = new ClaritySuggestResult(true, default, ClaritySuggestSource.OffAirTake, SampleRadio, null!, nothing, guard) { Solved = nothing };
        return Outcome(result, rendered: true, live: live, retained: true);
    }

    [Fact]
    public void A_bypassed_mode_with_no_offer_says_the_mode_and_never_that_the_suggestion_can_be_heard()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var o = NothingOffered(Bypassed());
        Assert.False(o.CanKeep);
        // As the window calls it with no offer (no files were written), and with the default.
        foreach (bool playable in new[] { false, true })
        {
            var report = ClaritySuggestFlow.Report(o, playable);
            Assert.DoesNotContain(ListenRow(), report);
            Assert.Contains(ModeOnly(), report);
        }
    }

    [Fact]
    public void A_bypassed_mode_with_a_keepable_offer_whose_files_could_not_be_saved_says_the_mode_and_never_that_it_can_be_heard()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var one = SampleOne();
        var o = Outcome(one.Result, offer: one.Offer, pair: one.Pair, rendered: true, live: Bypassed(), retained: true);
        Assert.True(o.CanKeep);
        var report = ClaritySuggestFlow.Report(o, playable: false);
        Assert.DoesNotContain(ListenRow(), report);
        Assert.Contains(ModeOnly(), report);
        Assert.Contains(Lexicon.Get("audio.clarity_suggest.can_keep_switches_on_without_playback"), report);
        // Keep is there, so More details keeps its sentence about what a kept setting does in this mode.
        Assert.Contains(KeepRow(), ClaritySuggestFlow.Details(o, playable: false));
        // With the files saved, the listening sentence is right, and is said.
        Assert.Contains(ListenRow(), ClaritySuggestFlow.Report(o, playable: true));
        Assert.DoesNotContain(ModeOnly(), ClaritySuggestFlow.Report(o, playable: true));
    }

    [Fact]
    public void More_details_in_a_bypassed_mode_with_nothing_to_keep_never_speaks_of_a_setting_kept_here()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var o = NothingOffered(Bypassed("CW"));
        foreach (bool playable in new[] { false, true })
        {
            var details = ClaritySuggestFlow.Details(o, playable);
            Assert.DoesNotContain(KeepRow("CW"), details);
            Assert.Contains(ModeOnly("CW"), details);
        }
        // The peak refusal state too: both bands withdrawn, nothing to keep.
        var nothing = Proposal(ClaritySettings.Default, ClarityJudgement.WithdrawnByPeakGuard, ClarityJudgement.WithdrawnByPeakGuard, 6, 9);
        var guard = new ClarityGuardResult(nothing, true, true, 3, 0, 0, -0.5, 0.2, 0);
        var withdrawn = Outcome(new ClaritySuggestResult(true, default, ClaritySuggestSource.OffAirTake, SampleRadio, null!, nothing, guard) { Solved = nothing },
            rendered: true, live: Bypassed("CW"), retained: true);
        Assert.False(withdrawn.CanKeep);
        Assert.DoesNotContain(KeepRow("CW"), ClaritySuggestFlow.Details(withdrawn));
        Assert.DoesNotContain(ListenRow("CW"), ClaritySuggestFlow.Report(withdrawn));
    }

    // ── The peak advice (round four, S2): only with the compressor on and makeup gain to take away, once, after the last peak refusal ──

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(true, 6f, true)]
    [InlineData(true, TxCompressorSettings.MinMakeupDb, false)]
    public void Turning_down_makeup_gain_is_advised_only_when_the_preview_ran_the_compressor_with_gain_to_take_away(bool on, float? makeup, bool advised)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var two = SampleTwo();
        var o = Outcome(two.Result, clarityOn: true, offer: two.Offer, pair: two.Pair, rendered: true, live: two.Live, retained: true, compressorOn: on, makeup: makeup);
        var report = ClaritySuggestFlow.Report(o);
        string advice = Lexicon.Get("audio.clarity_suggest.peak_retry_compressor");
        Assert.Equal(advised ? 1 : 0, report.Count(s => s == advice));
        int refusal = report.ToList().IndexOf(Lexicon.Get("audio.clarity_suggest.brightness.lower_refused_by_guard"));
        Assert.True(refusal >= 0);
        if (advised) Assert.Equal(advice, report[refusal + 1]);
    }

    [Fact]
    public void With_both_bands_refused_on_peaks_the_advice_is_said_once_after_the_last_and_the_recap_is_not_repeated()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var nothing = Proposal(ClaritySettings.Default, ClarityJudgement.WithdrawnByPeakGuard, ClarityJudgement.WithdrawnByPeakGuard, 6, 9);
        var guard = new ClarityGuardResult(nothing, true, true, 3, 0, 0, -0.5, 0.2, 0);
        var result = new ClaritySuggestResult(true, default, ClaritySuggestSource.OffAirTake, SampleRadio, null!, nothing, guard) { Solved = nothing };
        var o = Outcome(result, rendered: true, retained: true, compressorOn: true, makeup: 6);
        var report = ClaritySuggestFlow.Report(o).ToList();
        string advice = Lexicon.Get("audio.clarity_suggest.peak_retry_compressor");
        Assert.Equal(1, report.Count(s => s == advice));
        Assert.Equal(report.IndexOf(Lexicon.Get("audio.clarity_suggest.fullness.withdrawn")) + 1, report.IndexOf(advice));
        Assert.True(report.IndexOf(Lexicon.Get("audio.clarity_suggest.brightness.withdrawn")) < report.IndexOf(advice));
        Assert.DoesNotContain(Lexicon.Get("audio.clarity_suggest.guard_withdrawn"), report);
        // The steps and the peak figures are in More details.
        var details = ClaritySuggestFlow.Details(o);
        Assert.Contains(Lexicon.Get("audio.clarity_suggest.details.guard_withdrawn", ("steps", "3")), details);
        Assert.Contains(Lexicon.Get("audio.clarity_suggest.details.peak_comparison", ("before", Lexicon.Get("audio.field.minus") + " 0.5"), ("after", "0.2")), details);
    }

    // ── The no-playback rows (round four): no preview files, so nothing sends the operator to Hear Before and Hear After ──

    [Fact]
    public void With_no_preview_files_the_report_never_sends_the_operator_to_hear_them()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var one = SampleOne();
        var report = InUsEnglish(() => ClaritySuggestFlow.Report(one, playable: false));
        Assert.Contains(Lexicon.Get("audio.clarity_suggest.can_keep_switches_on_without_playback"), report);
        Assert.DoesNotContain(Lexicon.Get("audio.clarity_suggest.can_keep_switches_on"), report);
        Assert.DoesNotContain(Lexicon.Get("audio.clarity_suggest.retained_recording"), report);
        Assert.DoesNotContain(Lexicon.Get("audio.clarity_suggest.not_level_matched"), report);
        var details = ClaritySuggestFlow.Details(one, playable: false);
        Assert.DoesNotContain(Lexicon.Get("audio.clarity_suggest.details.fullness.prediction_scope"), details);
        Assert.DoesNotContain(Lexicon.Get("audio.clarity_suggest.details.not_level_matched"), details);

        // Clarity on: the plain keep row's own no-playback form.
        var two = SampleTwo();
        Assert.Contains(Lexicon.Get("audio.clarity_suggest.can_keep_without_playback"), ClaritySuggestFlow.Report(two, playable: false));
    }

    [Fact]
    public void A_lower_starting_frequency_with_no_preview_files_uses_its_no_playback_rows()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var one = SampleOne();
        var lowered = one.Result with { Prediction = one.Result.Prediction! with { LoweredFromTuneHz = 2000, MostAtFirstTuneDb = 1.2 } };
        var o = Outcome(lowered, offer: one.Offer, pair: one.Pair, rendered: true, retained: true);
        Assert.Contains(Lexicon.Get("audio.clarity_suggest.brightness.tune_lowered"), ClaritySuggestFlow.Report(o));
        Assert.Contains(Lexicon.Get("audio.clarity_suggest.brightness.tune_lowered_without_playback"), ClaritySuggestFlow.Report(o, playable: false));
        Assert.Contains(Lexicon.Get("audio.clarity_suggest.details.brightness.tune_lowered_without_playback", ("from", "2000"),
            ("most_from", "1.2 " + Lexicon.Get("audio.unit.decibels")), ("to", "1600")), ClaritySuggestFlow.Details(o, playable: false));
    }

    // ── Unchecked proposals, the live rate and a failed pass ──

    [Fact]
    public void A_proposal_no_preview_checked_says_so_and_keeps_its_settings_for_more_details_as_preliminary()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var proposed = ClaritySettings.Default.WithHigh(Band(2000, 20, 60, ClarityHarmonics.Odd));
        var rule = Proposal(proposed, ClarityJudgement.Proposed, ClarityJudgement.AlreadyEnough, 5, 1);
        var o = Outcome(new ClaritySuggestResult(true, default, ClaritySuggestSource.OffAirTake, SampleRadio, null!, rule, null!));
        var report = ClaritySuggestFlow.Report(o);
        Assert.Contains(Lexicon.Get("audio.clarity_suggest.brightness.unchecked"), report);
        Assert.Contains(Lexicon.Get("audio.clarity_suggest.recording_needed"), report);
        Assert.DoesNotContain(report, s => s.StartsWith(Lexicon.Get("audio.clarity_suggest.can_keep").Split('.')[0], StringComparison.Ordinal));
        Assert.Contains(Lexicon.Get("audio.clarity_suggest.details.brightness.unchecked", ("mix", "60"), ("tune", "2000"),
            ("drive", "20 " + Lexicon.Get("audio.unit.decibels")), ("harmonics", Lexicon.Get("audio.clarity_suggest.details.harmonics.odd"))), ClaritySuggestFlow.Details(o));
    }

    [Fact]
    public void Another_live_rate_is_plain_in_the_report_and_numeric_in_the_details()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var two = SampleTwo();
        var live = two.Live! with { TransmitRateHz = 24000 };
        var o = Outcome(two.Result, clarityOn: true, offer: two.Offer, pair: two.Pair, rendered: true, live: live, retained: true);
        Assert.Contains(Lexicon.Get("audio.clarity_suggest.other_live_rate"), ClaritySuggestFlow.Report(o));
        Assert.Contains(Lexicon.Get("audio.clarity_suggest.details.other_live_rate", ("rate", "24")), ClaritySuggestFlow.Details(o));
    }

    [Fact]
    public void A_failed_pass_still_has_its_detail()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.Equal(new[] { Lexicon.Get("audio.clarity_suggest.details.failed") }, ClaritySuggestFlow.Details(null));
    }

    // ── The More details button and its text, as the window builds them ──

    private static string RepoRoot()
    {
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    private static void OnSta(Action body)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { failure = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The More details test did not finish.");
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Fact]
    public void More_details_is_named_from_its_row_sits_after_the_report_and_waits_for_a_result()
    {
        OnSta(() =>
        {
            var d = new Dialogs.ClaritySuggestDialog.Details();
            Assert.Null(PresentationSource.FromVisual(d.Panel));   // unhosted: no window
            string label = Lexicon.Get("audio.clarity_suggest.more_details");
            Assert.Equal(label, d.Button.Content);
            Assert.Equal(label, AutomationProperties.GetName(d.Button));
            Assert.Equal(Lexicon.Get("audio.clarity_help.suggest.more_details"), JJFlexHelp.GetText(d.Button));
            Assert.Equal(Lexicon.Get("audio.clarity_help.suggest.details"), JJFlexHelp.GetText(d.Text));
            // Next after the report (TabIndex 0), the text after the button.
            Assert.Equal(1, d.Button.TabIndex);
            Assert.Equal(1, System.Windows.Input.KeyboardNavigation.GetTabIndex(d.Panel));
            Assert.Equal(2, d.Text.TabIndex);
            Assert.Equal(0, d.Panel.Children.IndexOf(d.Button));
            // The text: named "JJ Clarity details", labelled, read-only, hidden until opened.
            string name = Lexicon.Get("audio.clarity_suggest.details_label");
            Assert.Equal(name, AutomationProperties.GetName(d.Text));
            Assert.Equal(name, d.Heading.Content);
            Assert.Same(d.Text, d.Heading.Target);
            Assert.True(d.Text.IsReadOnly);
            Assert.Equal(Visibility.Collapsed, d.Text.Visibility);
            // Nothing to show while the pass runs.
            Assert.False(d.Button.IsEnabled);
        });
    }

    [Fact]
    public void More_details_opens_the_details_as_lines_to_review_and_says_nothing_itself()
    {
        OnSta(() =>
        {
            var d = new Dialogs.ClaritySuggestDialog.Details();
            d.Open();   // nothing yet: stays shut
            Assert.Equal(Visibility.Collapsed, d.Text.Visibility);
            d.Lines = Sample1Details;
            Assert.True(d.Button.IsEnabled);
            Assert.Equal(string.Join(Environment.NewLine, Sample1Details), d.Text.Text);   // one line per row, reviewable line by line
            d.Open();
            Assert.Equal(Visibility.Visible, d.Text.Visibility);
            Assert.Equal(Visibility.Visible, d.Heading.Visibility);
            Assert.Equal(0, d.Text.CaretIndex);
        });
        // Opening the details puts focus in them and speaks nothing: the reader reads what has focus.
        string source = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "JJFlexWpf", "Dialogs", "ClaritySuggestDialog.cs"));
        int open = source.IndexOf("public void Open()", StringComparison.Ordinal);
        string body = source.Substring(open, source.IndexOf('}', source.IndexOf("Text.CaretIndex = 0;", open, StringComparison.Ordinal)) - open);
        Assert.Contains("Text.Focus();", body);
        Assert.DoesNotContain("Say(", body);
        Assert.DoesNotContain("ScreenReaderOutput", body);
        // Escape still closes the window: Discard stays its cancel button.
        Assert.Contains("_discard.IsCancel = true;", source);
    }
}
