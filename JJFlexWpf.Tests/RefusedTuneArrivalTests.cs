using System;
using System.IO;
using System.Linq;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// A tune the radio was not given is never announced as an arrival (#790's
/// first bullet, #1023's 60 m leftover). The band jump, band navigation
/// (which jumps) and the 60 m channel stop say where they landed, move the
/// band memory and ask for a mode ONLY when the tune was admitted; refused,
/// they say "Unable to tune this frequency", the typed entry's refusal.
/// </summary>
/// <remarks>
/// <b>Desk safety.</b> Pure decisions and the source only, on an MTA thread,
/// asserted in every test. The admission itself is pinned in Radios.Tests
/// (<c>TuningReceiptTests</c>); these pin that the three paths ask it.
/// </remarks>
public sealed class RefusedTuneArrivalTests
{
    public RefusedTuneArrivalTests() => Lexicon.Load(Lexicon.Partitions);

    private static void AssertWindowless() => NoiseReductionPerChannelTests.AssertWindowless();

    [Fact]
    public void A_refused_jump_says_the_typed_entrys_refusal_and_nothing_about_a_band()
    {
        AssertWindowless();
        var said = FreqOutHandlers.TypedTuneSpeech(FlexBase.TuneAnswer.Refused, VerbosityLevel.Terse);
        Assert.True(said.Beep);
        Assert.False(said.Arrived);
        Assert.Equal(Lexicon.Get("settings.tuning.unable_to_tune", VerbosityLevel.Terse), said.Sentence);
    }

    /// <summary>
    /// #1043 F3: a jump or a 60 m stop refused on a locked slice, or while the
    /// radio is transmitting, names that cause; every other cause keeps the
    /// typed entry's refusal word for word.
    /// </summary>
    [Fact]
    public void A_jump_refused_on_a_locked_slice_or_while_transmitting_names_that_cause()
    {
        AssertWindowless();
        var locked = FreqOutHandlers.RefusedTuneSpeech(FlexBase.TuneRefusal.SliceLocked, VerbosityLevel.Terse);
        Assert.True(locked.Beep);
        Assert.False(locked.Arrived);
        Assert.Equal(Lexicon.Get("settings.tuning.refused_slice_locked"), locked.Sentence);
        var keyed = FreqOutHandlers.RefusedTuneSpeech(FlexBase.TuneRefusal.Transmitting, VerbosityLevel.Terse);
        Assert.True(keyed.Beep);
        Assert.False(keyed.Arrived);
        Assert.Equal(Lexicon.Get("settings.tuning.refused_transmitting"), keyed.Sentence);
        Assert.NotEqual(locked.Sentence, keyed.Sentence);
        foreach (var other in new[] { FlexBase.TuneRefusal.Other, FlexBase.TuneRefusal.None })
            Assert.Equal(FreqOutHandlers.TypedTuneSpeech(FlexBase.TuneAnswer.Refused, VerbosityLevel.Terse),
                FreqOutHandlers.RefusedTuneSpeech(other, VerbosityLevel.Terse));
    }

    /// <summary>
    /// #1444, repair round nine: a jump or a 60 m stop that would move the
    /// transmit slice to another band while an Audio Check holds the
    /// transmitter says the check's own sentence, and a memory recall is refused
    /// at its door before any landing is promised.
    /// </summary>
    [Fact]
    public void A_jump_refused_while_a_check_holds_the_transmitter_says_the_checks_sentence()
    {
        AssertWindowless();
        var held = FreqOutHandlers.RefusedTuneSpeech(FlexBase.TuneRefusal.CheckHoldsTransmitter, VerbosityLevel.Terse);
        Assert.True(held.Beep);
        Assert.False(held.Arrived);
        Assert.Equal(Lexicon.Get("audio.tune.not_during_check"), held.Sentence);

        string window = Source("JJFlexWpf", "MainWindow.xaml.cs");
        int door = window.IndexOf("ZeroPowerDoors.RefuseBandChangeWhileCheckHolds(RigControl, \"memory recall\")", StringComparison.Ordinal);
        int landing = window.IndexOf("_pendingRecall = new Radios.PendingRecall(", StringComparison.Ordinal);
        int recall = window.IndexOf("RigControl.RecallMemory(mem)", StringComparison.Ordinal);
        Assert.True(door > 0 && door < recall && recall < landing, "the memory recall's door is asked first");
    }

    [Fact]
    public void The_refusal_reads_the_cause_the_radio_recorded_at_the_set()
    {
        AssertWindowless();
        string body = Method(Source("JJFlexWpf", "FreqOutHandlers.cs"), "internal void SayTuneRefused(");
        Assert.Contains("Rig?.TuneRefusedBecause", body, StringComparison.Ordinal);
        Assert.Contains("SayTypedTuneSpeech(RefusedTuneSpeech(why,", body, StringComparison.Ordinal);
    }

    [Fact]
    public void The_band_jump_asks_the_admission_before_anything_it_says_or_saves()
    {
        AssertWindowless();
        string body = Method(Source("JJFlexWpf", "FreqOutHandlers.cs"), "public void BandJump(");
        int tune = body.IndexOf("if (!TuneTo(targetFreq, target))", StringComparison.Ordinal);
        Assert.True(tune > 0, "the band jump tunes through TuneTo, which reads the admission");
        Assert.DoesNotContain("SetRXFrequency(targetFreq);", body, StringComparison.Ordinal);
        string refused = body.Substring(tune, body.IndexOf("return;", tune, StringComparison.Ordinal) - tune);
        Assert.Contains("SayTuneRefused(", refused, StringComparison.Ordinal);
        foreach (string after in new[] { "_lastBand = targetBand;", "BandJumpOutcome(", "BandBoundaryBeep()", "SaveBandMemory();" })
            Assert.True(body.IndexOf(after, StringComparison.Ordinal) > tune, after + " comes only after an admitted tune");
        // The current frequency saved BEFORE the jump stays: it is true.
        Assert.True(body.IndexOf("SaveCurrentToBandMemory(target);", StringComparison.Ordinal) < tune);
    }

    [Fact]
    public void Band_navigation_jumps_through_the_same_door()
    {
        AssertWindowless();
        string body = Method(Source("JJFlexWpf", "FreqOutHandlers.cs"), "public void BandNavigate(");
        Assert.Contains("BandJump(FlexBands[nextIndex], target);", body, StringComparison.Ordinal);
        Assert.DoesNotContain("SetRXFrequency", body, StringComparison.Ordinal);
    }

    [Fact]
    public void A_refused_60_meter_stop_moves_no_rotation_mode_or_memory_and_names_no_channel()
    {
        AssertWindowless();
        string body = Method(Source("JJFlexWpf", "MainWindow.xaml.cs"), "public void SixtyMeterChannelNavigate(");
        int write = body.IndexOf("RigControl.Frequency = stop.FrequencyHz;", StringComparison.Ordinal);
        int ask = body.IndexOf("if (RigControl.TuneAdmittedHere == false)", StringComparison.Ordinal);
        Assert.True(write > 0 && ask > write, "the admission is read right after the write");
        string refused = body.Substring(ask, body.IndexOf("return;", ask, StringComparison.Ordinal) - ask);
        Assert.Contains("SayTuneRefused(", refused, StringComparison.Ordinal);
        foreach (string after in new[] { "_sixtyMeterChannelIndex = stop.Index;", "FollowChannelStop(",
                                         "RigControl.Mode = stop.ChannelMode", "stop.Arrival", "SixtyMeterModeDelivery.Deliver(" })
            Assert.True(body.IndexOf(after, StringComparison.Ordinal) > ask, after + " comes only after an admitted stop");
    }

    [Fact]
    public void A_single_refused_step_on_a_locked_slice_stays_silent()
    {
        AssertWindowless();
        // As a step refused on a locked slice always has: TuneTo answers false
        // and the step says nothing, unless the radio is transmitting (#1419,
        // repair round 1: below).
        string src = Source("JJFlexWpf", "FreqOutHandlers.cs");
        // A plain step (no typed change pending) keeps the convention; only
        // the one tune that ends a typed change says every refusal (#1429,
        // repair round 1, FrequencyEntryRefusedStepTests).
        string tuneFreqTo = Method(src, "private void TuneFreqTo(");
        Assert.Contains("if (sayEveryRefusal) SayTuneRefused(\"the tuning step that ended a typed change\");", tuneFreqTo, StringComparison.Ordinal);
        Assert.Contains("else SayStepRefusedWhileTransmitting();", tuneFreqTo, StringComparison.Ordinal);
        Assert.Contains("TuneFreqTo(current, newFreq, target: target);", Method(src, "private void TuneFreq("), StringComparison.Ordinal);
        string tuneTo = Method(src, "private bool TuneTo(");
        // The admission is the rig's own; since the steps 6 to 8 repair round
        // it is also noted as the window's own tune before it is returned.
        Assert.Contains("bool admitted = Rig?.TuneAdmittedHere != false;", tuneTo, StringComparison.Ordinal);
        Assert.Contains("return admitted;", tuneTo, StringComparison.Ordinal);
        Assert.DoesNotContain("Speak", tuneTo, StringComparison.Ordinal);
        string say = Method(src, "private void SayStepRefusedWhileTransmitting(");
        Assert.Contains("if (Rig?.TuneRefusedBecause != FlexBase.TuneRefusal.Transmitting) return;", say, StringComparison.Ordinal);
        Assert.Contains("SayTuneRefused(\"a tuning step\");", say, StringComparison.Ordinal);
    }

    /// <summary>
    /// #1419, repair round 1: the bench of 2026-12-16 found the arrows refused
    /// in silence while locked. A step refused while transmitting is said once
    /// per press: a held arrow's key repeats (about every 30 to 50 ms after
    /// the first half second) and a screen reader's synthesised pairs (about
    /// 250 ms apart) stay one burst; a press after a pause is a new one.
    /// </summary>
    [Fact]
    public void A_step_refused_while_transmitting_is_said_once_per_press_burst()
    {
        AssertWindowless();
        long last = long.MinValue / 2;
        Assert.True(FreqOutHandlers.StepRefusalStartsABurst(ref last, 10_000));    // the first press is said
        Assert.False(FreqOutHandlers.StepRefusalStartsABurst(ref last, 10_500));   // the repeat delay
        for (long t = 10_540; t < 14_000; t += 40)
            Assert.False(FreqOutHandlers.StepRefusalStartsABurst(ref last, t));     // held: one burst however long
        long next = last + FreqOutHandlers.StepRefusalBurstGapMs;
        Assert.False(FreqOutHandlers.StepRefusalStartsABurst(ref last, next - 1));  // control: just inside the gap
        Assert.True(FreqOutHandlers.StepRefusalStartsABurst(ref last, next - 1 + FreqOutHandlers.StepRefusalBurstGapMs));   // a new press
    }

    private static string Method(string src, string signature)
    {
        int at = src.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at >= 0, signature + " has moved");
        int open = src.IndexOf('{', at);
        int depth = 0;
        for (int i = open; i < src.Length; i++)
        {
            if (src[i] == '{') depth++;
            else if (src[i] == '}' && --depth == 0) return src.Substring(at, i - at + 1);
        }
        throw new Xunit.Sdk.XunitException(signature + " does not close");
    }

    private static string Source(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray()));
    }
}
