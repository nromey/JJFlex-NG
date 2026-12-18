using System.Windows.Input;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1429, repair round 1: amounts end when the Frequency field is left,
/// whether or not an entry is pending (Q6, ruled 2026-12-16 17:23). Only a
/// pending entry is cancelled with words.
/// </summary>
/// <remarks>
/// The Codex check of 2026-12-18 found the window's departure hook returned
/// early with nothing pending, so plus then leave, or an amount that had
/// already applied, left the mode on: back on the field, the next digit added
/// instead of overtyping. Through the real row and handler
/// (<see cref="FrequencyRowRig"/>): the departure is the display's own, a
/// Right arrow walking off the last place. Windowless.
/// </remarks>
[Collection("TuneDoors")]
public sealed class FrequencyAmountsLeaveTests : System.IDisposable
{
    private readonly VerbosityLevel _verbosityWas;

    public FrequencyAmountsLeaveTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityWas = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
    }

    public void Dispose() => ScreenReaderOutput.CurrentVerbosity = _verbosityWas;

    private static readonly string Cancelled = Lexicon.Get("settings.tuning.quick_type_cancelled");

    /// <summary>Walk off the last place and back on, as a Right then a Left do.</summary>
    private static System.Collections.Generic.List<string> RoundTrip(FrequencyRowRig rig)
    {
        rig.Put("Freq", 11);
        var said = FrequencyRowRig.Said(() => rig.Press(Key.Right));
        Assert.Equal("SMeter", rig.Where.Field);
        rig.Press(Key.Left);
        Assert.Equal(("Freq", 11), rig.Where);
        return said;
    }

    [Fact]
    public void Plus_with_no_digit_then_leaving_turns_amounts_off_without_a_word()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(7_150_000);
            rig.Put("Freq", 11);
            rig.Press(Key.Add);
            Assert.Equal(1, rig.Entry!.AmountSign);

            var said = RoundTrip(rig);

            Assert.Equal(0, rig.Entry!.AmountSign);
            Assert.DoesNotContain(Cancelled, said);
            rig.Press(Key.D5);                         // back on the field, a digit overtypes
            Assert.True(rig.Entry!.Pending);
            Assert.False(rig.Entry!.AmountPending);
            Assert.Equal(7_150_005UL, rig.Entry!.WorkingHz);
        });
    }

    [Fact]
    public void An_amount_that_already_applied_then_leaving_turns_amounts_off()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(7_150_000);
            rig.Put("Freq", 7);
            rig.Press(Key.Add);
            rig.Press(Key.D5);                         // plus 5 kHz pending
            Assert.True(rig.Entry!.AmountPending);
            rig.Press(Key.Up);                         // applies, with a step (Q10)
            Assert.Single(rig.Sent);
            Assert.False(rig.Entry!.Pending);
            Assert.Equal(1, rig.Entry!.AmountSign);    // still on until the field is left
            rig.ShowRadio();

            var said = RoundTrip(rig);

            Assert.Equal(0, rig.Entry!.AmountSign);
            Assert.DoesNotContain(Cancelled, said);
        });
    }

    [Fact]
    public void A_pending_entry_left_is_cancelled_with_words_and_amounts_end()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(7_150_000);
            rig.Put("Freq", 7);
            rig.Press(Key.Add);
            rig.Press(Key.D5);
            Assert.True(rig.Entry!.Pending);

            var said = FrequencyRowRig.Said(() => rig.Press(Key.Right));
            rig.Put("Freq", 11);
            said.AddRange(FrequencyRowRig.Said(() => rig.Press(Key.Right)));

            Assert.Equal("SMeter", rig.Where.Field);
            Assert.False(rig.Entry!.Pending);
            Assert.Equal(0, rig.Entry!.AmountSign);
            Assert.Contains(Cancelled, said);
            Assert.Empty(rig.Sent);
        });
    }

    [Fact]
    public void Moving_within_the_field_keeps_amounts_on()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(7_150_000);
            rig.Put("Freq", 7);
            rig.Press(Key.Add);
            rig.Press(Key.Left);
            Assert.Equal(("Freq", 6), rig.Where);
            Assert.Equal(1, rig.Entry!.AmountSign);
        });
    }
}
