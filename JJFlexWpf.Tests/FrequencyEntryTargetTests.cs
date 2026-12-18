using System.Windows.Input;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1429, repair round 1: a typed change belongs to its tuning target, and
/// ends with "Cancelled" when any part of it changes, even at an equal
/// frequency: T (receive or transmit shown), a transmit designation change, an
/// active slice change or replacement, a reconnect.
/// </summary>
/// <remarks>
/// The Codex check of 2026-12-18 found the entry keyed only by the rig
/// wrapper, the receive slice's position and the frequency: with split set up
/// on one frequency, a digit typed over the receive frequency and then T sent
/// the typed change to the transmit slice. Through the real row and handler
/// (<see cref="FrequencyRowRig"/>), with the production hooks: T is the key,
/// the poll is <c>WatchFrequencyEntry</c>, a connect is
/// <c>FrequencyEntryConnected</c>. The stand-in radio's slices are
/// uninitialized FlexLib objects; nothing is connected or sent. Windowless.
/// </remarks>
[Collection("TuneDoors")]
public sealed class FrequencyEntryTargetTests : System.IDisposable
{
    private readonly VerbosityLevel _verbosityWas;

    public FrequencyEntryTargetTests()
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

    /// <summary>A rig on 14.195.000 with two slices, and 2 typed over the 100 kHz place: 14.295.000 pending.</summary>
    private static FrequencyRowRig Typed(out System.Collections.Generic.List<Flex.Smoothlake.FlexLib.Slice> slices)
    {
        var rig = new FrequencyRowRig(14_195_000);
        slices = rig.GiveSlices(2);
        rig.Put("Freq", 5);
        rig.Press(Key.D2);
        Assert.True(rig.Entry!.Pending);
        Assert.Equal(14_295_000UL, rig.Entry!.WorkingHz);
        return rig;
    }

    private static void AssertEndedWithCancelled(FrequencyRowRig rig, System.Collections.Generic.List<string> said)
    {
        Assert.False(rig.Entry!.Pending);
        Assert.Contains(Cancelled, said);
        Assert.Empty(rig.Sent);
        rig.Press(Key.Up);                              // and the next step is a plain one from the radio,
        Assert.Equal(new[] { 14_195_000UL + 10_000UL }, rig.Sent);   // by the place the cursor moved on to
    }

    [Fact]
    public void T_at_an_equal_frequency_ends_the_entry()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = Typed(out _);
            var said = FrequencyRowRig.Said(() => rig.Press(Key.T));
            Assert.True(rig.Rig.ShowingXmitFrequency);
            AssertEndedWithCancelled(rig, said);
        });
    }

    [Fact]
    public void A_transmit_designation_change_ends_the_entry_at_the_next_poll()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = Typed(out _);
            rig.SetRigField("_TXVFO", 1);
            var said = FrequencyRowRig.Said(rig.Handlers.WatchFrequencyEntry);
            AssertEndedWithCancelled(rig, said);
        });
    }

    [Fact]
    public void A_slice_replaced_at_the_same_position_ends_the_entry()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = Typed(out var slices);
            slices[0] = (Flex.Smoothlake.FlexLib.Slice)System.Runtime.CompilerServices.RuntimeHelpers
                .GetUninitializedObject(typeof(Flex.Smoothlake.FlexLib.Slice));
            var said = FrequencyRowRig.Said(rig.Handlers.WatchFrequencyEntry);
            AssertEndedWithCancelled(rig, said);
        });
    }

    [Fact]
    public void An_active_slice_change_ends_the_entry()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = Typed(out _);
            rig.SetRigField("_RXVFO", 1);
            var said = FrequencyRowRig.Said(rig.Handlers.WatchFrequencyEntry);
            rig.SetRigField("_RXVFO", 0);
            AssertEndedWithCancelled(rig, said);
        });
    }

    [Fact]
    public void A_reconnect_on_the_same_rig_ends_the_entry()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = Typed(out _);
            rig.SetRigField("_connectionFalls", 1L);      // the connection fell and came back
            var said = FrequencyRowRig.Said(rig.Handlers.FrequencyEntryConnected);
            AssertEndedWithCancelled(rig, said);
        });
    }

    [Fact]
    public void With_nothing_changed_the_entry_holds_and_a_tuning_key_sends_it_once()
    {
        // Control: the token compares equal to itself, so the binding does not
        // end every entry.
        FrequencyRowRig.OnSta(() =>
        {
            var rig = Typed(out _);
            rig.Handlers.WatchFrequencyEntry();
            Assert.True(rig.Entry!.Pending);
            rig.Press(Key.Up);
            Assert.Equal(new[] { 14_295_000UL + 10_000UL }, rig.Sent);
        });
    }
}
