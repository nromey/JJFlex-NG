using System.Collections.Generic;
using System.Windows.Input;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1429, repair round 1: moving the caret out of the Frequency field by
/// pointer is leaving it (Q8, "yes cancel", 2026-12-16 17:30). The entry ends
/// exactly as Tab ends it; the row's own rebuilds, which move the caret and put
/// it back, are not a departure.
/// </summary>
/// <remarks>
/// The Codex check of 2026-12-18 found that a click on another field of the
/// one text box changed the caret but not the keyboard focus, so nothing
/// ended the entry: its pause still applied, and a cleared field stayed
/// pending indefinitely. Here the caret is set on the real control as a
/// pointer sets it, and the row and handler are the real ones
/// (<see cref="FrequencyRowRig"/>). Windowless.
/// </remarks>
[Collection("TuneDoors")]
public sealed class FrequencyPointerLeaveTests : System.IDisposable
{
    private readonly VerbosityLevel _verbosityWas;

    public FrequencyPointerLeaveTests()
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

    [Fact]
    public void A_pointer_move_to_another_field_cancels_a_typed_change()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(14_195_000);
            rig.Put("Freq", 5);
            rig.Press(Key.D2);
            Assert.True(rig.Entry!.Pending);

            var said = FrequencyRowRig.Said(() => rig.Put("SMeter", 1));

            Assert.False(rig.Entry!.Pending);
            Assert.Contains(Cancelled, said);
            Assert.Empty(rig.Sent);
            Assert.Equal("SMeter", rig.Where.Field);       // the caret stays where it was put
        });
    }

    [Fact]
    public void A_pointer_move_out_of_a_cleared_field_ends_it()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(14_195_000);
            rig.Put("Freq", 6);
            rig.Press(Key.Delete);
            rig.Press(Key.Delete);                         // well inside any double-tap tolerance
            Assert.True(rig.Entry!.Cleared);
            rig.Press(Key.D7);

            var said = FrequencyRowRig.Said(() => rig.Put("Slice", 0));

            Assert.False(rig.Entry!.Pending);
            Assert.False(rig.Entry!.Cleared);
            Assert.Contains(Cancelled, said);
            Assert.Empty(rig.Sent);
        });
    }

    [Fact]
    public void A_key_that_walks_out_raises_the_departure_once()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(14_195_000);
            var left = new List<(string, string?)>();
            rig.Row.FieldLeft += (from, to) => left.Add((from.Key, to?.Key));
            rig.Put("Freq", 11);
            rig.Press(Key.Right);
            Assert.Equal(new[] { ("Freq", (string?)"SMeter") }, left);
        });
    }

    [Fact]
    public void A_pointer_move_within_the_field_moves_the_entry_and_does_not_cancel()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(14_195_000);
            rig.Put("Freq", 5);
            rig.Press(Key.D2);
            rig.Put("Freq", 9);
            Assert.True(rig.Entry!.Pending);
            Assert.Equal(9, rig.Entry!.Cursor);
        });
    }

    [Fact]
    public void The_rows_own_rebuild_during_a_typed_change_is_not_a_departure()
    {
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(14_195_000);
            var left = new List<string>();
            rig.Row.FieldLeft += (from, _) => left.Add(from.Key);
            rig.Put("Freq", 5);
            rig.Press(Key.D2);
            rig.Row.Write("SMeter", "S7");
            rig.Row.Display();                             // a meter update rebuilds the row
            Assert.True(rig.Entry!.Pending);
            Assert.Empty(left);
        });
    }

    [Fact]
    public void A_pointer_move_between_other_fields_raises_nothing()
    {
        // Only the Frequency field's departure is new here; the other fields
        // keep the key-only rule they had (the Offset field included).
        FrequencyRowRig.OnSta(() =>
        {
            var rig = new FrequencyRowRig(14_195_000);
            var left = new List<string>();
            rig.Row.FieldLeft += (from, _) => left.Add(from.Key);
            rig.Put("Slice", 0);
            rig.Put("SMeter", 0);
            Assert.Empty(left);
        });
    }
}
