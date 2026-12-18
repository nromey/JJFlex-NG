using System.Windows.Input;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1429, repair round 1: the caret never rests off a digit place on the
/// Frequency field (design 4.1). A placement on the unused first character or
/// a separator, by pointer, automation or code, snaps to the place it reads as
/// and names it, before any key acts on it.
/// </summary>
/// <remarks>
/// Found by the Codex check of 2026-12-18: a caret set to offset 0 of
/// 7.150.000 stayed there, and the next Up stepped 100 MHz with nothing said
/// about which place it was on. Through the real row and handler
/// (<see cref="FrequencyRowRig"/>); windowless, serial with the other
/// speech-reading classes.
/// </remarks>
[Collection("TuneDoors")]
public sealed class FrequencyCaretOffPlaceTests : System.IDisposable
{
    private readonly VerbosityLevel _verbosityWas;

    public FrequencyCaretOffPlaceTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityWas = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
    }

    public void Dispose() => ScreenReaderOutput.CurrentVerbosity = _verbosityWas;

    private static string Named(char digit, string step) =>
        Lexicon.Get("settings.home.digit_and_step", ("digit", digit), ("step", step));

    [Theory]
    [InlineData(0, 1, '0', "100 megahertz", 100_000_000UL)]
    [InlineData(4, 3, '7', "1 megahertz", 1_000_000UL)]
    [InlineData(8, 7, '0', "1 kilohertz", 1_000UL)]
    public void A_caret_set_off_a_place_snaps_to_the_place_it_reads_as_and_names_it(
        int offset, int place, char digit, string step, ulong upStep)
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(7_150_000);
            rig.Put("SMeter", 0);

            var said = FrequencyRowRig.Said(() => rig.Put("Freq", offset));

            Assert.Equal(("Freq", place), rig.Where);
            Assert.Equal(new[] { Named(digit, step) }, said);
            Assert.Equal(place, rig.Row.RememberedFrequencyPlace);

            rig.Press(Key.Up);                       // the key acts on the named place
            Assert.Equal(new[] { 7_150_000UL + upStep }, rig.Sent);
            Assert.Equal(("Freq", place), rig.Where);
        });
    }

    [Fact]
    public void A_caret_set_on_a_place_stays_and_says_nothing()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(7_150_000);
            rig.Put("SMeter", 0);
            var said = FrequencyRowRig.Said(() => rig.Put("Freq", 5));
            Assert.Equal(("Freq", 5), rig.Where);
            Assert.Empty(said);
        });
    }

    [Fact]
    public void A_cleared_field_keeps_its_caret_after_the_typed_text()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(7_150_000);
            rig.Row.FrequencyTextIsFree = () => true;   // as the window wires it while the field is cleared
            rig.Put("Freq", 4);
            Assert.Equal(("Freq", 4), rig.Where);
        });
    }

    [Fact]
    public void A_rebuild_after_the_cleared_field_ends_puts_the_caret_on_a_place_without_a_word()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(7_150_000);
            bool free = true;
            rig.Row.FrequencyTextIsFree = () => free;
            rig.Put("Freq", 8);
            Assert.Equal(("Freq", 8), rig.Where);
            free = false;                                // the cleared field ended
            var said = FrequencyRowRig.Said(rig.ShowRadio);
            Assert.Equal(("Freq", 7), rig.Where);
            Assert.Empty(said);
        });
    }

    [Fact]
    public void The_window_wires_the_cleared_field_question_to_the_handler()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(7_150_000);
            Assert.NotNull(rig.Row.FrequencyTextIsFree);
            Assert.False(rig.Row.FrequencyTextIsFree!());
        });
    }
}
