using System.Windows.Input;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1429, repair round 1: a tuning key during a typed change on a locked or
/// refusing slice says why. The key ends the change and sends one tune (Q10);
/// when that tune is refused the operator hears the refusal, the locked-slice
/// sentence or the refusal the step path says for other causes. A plain step
/// with nothing pending keeps its convention: refused on a locked slice, it
/// stays silent.
/// </summary>
/// <remarks>
/// The Codex check of 2026-12-18 found the typed change lost in silence: the
/// entry ended, the one tune was refused, and the step's refusal speech spoke
/// only for a transmitting radio. Through the real row and handler
/// (<see cref="FrequencyRowRig"/>); the refusal is the stand-in radio's,
/// reported on this thread exactly as the rig's own setter reports it.
/// Windowless; nothing is sent to any radio.
/// </remarks>
[Collection("TuneDoors")]
public sealed class FrequencyEntryRefusedStepTests : System.IDisposable
{
    private readonly VerbosityLevel _verbosityWas;

    public FrequencyEntryRefusedStepTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _verbosityWas = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
    }

    public void Dispose() => ScreenReaderOutput.CurrentVerbosity = _verbosityWas;

    private static readonly string Locked = Lexicon.Get("settings.tuning.refused_slice_locked");

    [Fact]
    public void A_typed_change_stepped_on_a_locked_slice_says_the_slice_is_locked()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(14_195_000) { RefuseTunes = FlexBase.TuneRefusal.SliceLocked };
            rig.Put("Freq", 5);
            rig.Press(Key.D2);
            Assert.True(rig.Entry!.Pending);

            var said = FrequencyRowRig.Said(() => rig.Press(Key.Up));

            Assert.False(rig.Entry!.Pending);
            Assert.Equal(new[] { 14_295_000UL + 10_000UL }, rig.Sent);   // the one tune, refused
            Assert.Equal(14_195_000UL, rig.RadioHz);
            Assert.Contains(Locked, said);
        });
    }

    [Fact]
    public void A_typed_change_stepped_and_refused_for_another_cause_says_it_could_not_tune()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(14_195_000) { RefuseTunes = FlexBase.TuneRefusal.Other };
            rig.Put("Freq", 5);
            rig.Press(Key.D2);
            var said = FrequencyRowRig.Said(() => rig.Press(Key.Up));
            Assert.Contains(Lexicon.Get("settings.tuning.unable_to_tune", VerbosityLevel.Terse), said);
        });
    }

    [Fact]
    public void A_plain_step_on_a_locked_slice_stays_silent_as_it_always_has()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(14_195_000) { RefuseTunes = FlexBase.TuneRefusal.SliceLocked };
            rig.Put("Freq", 5);
            var said = FrequencyRowRig.Said(() => rig.Press(Key.Up));
            Assert.Single(rig.Sent);
            Assert.DoesNotContain(Locked, said);
            Assert.Empty(said);
        });
    }

    [Fact]
    public void An_admitted_step_that_ends_a_typed_change_says_no_refusal()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(14_195_000);
            rig.Put("Freq", 5);
            rig.Press(Key.D2);
            var said = FrequencyRowRig.Said(() => rig.Press(Key.Up));
            Assert.Equal(14_305_000UL, rig.RadioHz);
            Assert.DoesNotContain(Locked, said);
        });
    }

    [Fact]
    public void The_tuning_key_that_applies_a_typed_change_puts_the_cursor_back_where_typing_began()
    {
        // Design 4.4, as after Enter or the pause (repair round 1). Admitted
        // or refused, the cursor goes back.
        foreach (var refuse in new FlexBase.TuneRefusal?[] { null, FlexBase.TuneRefusal.SliceLocked })
        {
            FrequencyRowRig.OnSta(() =>
            {
                var rig = new FrequencyRowRig(14_195_000) { RefuseTunes = refuse };
                rig.Put("Freq", 5);
                rig.Press(Key.D2);
                Assert.Equal(("Freq", 6), rig.Where);         // the digit moved the cursor on
                rig.Press(Key.Up);
                Assert.False(rig.Entry!.Pending);
                Assert.Equal(("Freq", 5), rig.Where);
            });
        }
    }
}
