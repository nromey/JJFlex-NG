using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using JJFlexWpf.Controls;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1429 step 6 (design 11, Q11 "keep it minimal"): the Logging pane tunes
/// with the two chords through the one Home tuning path, Ctrl+F opens the
/// Ctrl+F box, and plain arrows are no longer the pane's: they read the
/// focused read-only box. Until step 6 plain Up and Down tuned by a private
/// step, Shift by ten of them, and Left and Right changed that step.
/// </summary>
/// <remarks>
/// The pane is an uninitialized object: no XAML is loaded, no window or
/// presentation source exists, and its hooks record what they were asked.
/// Windowless.
/// </remarks>
public sealed class LoggingPaneTuningKeysTests
{
    private sealed class Calls
    {
        public readonly List<string> Seen = new();
    }

    private static (RadioPaneControl Pane, Calls Calls) Pane()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var pane = (RadioPaneControl)RuntimeHelpers.GetUninitializedObject(typeof(RadioPaneControl));
        var calls = new Calls();
        pane.TuneByStep = (coarse, direction) => calls.Seen.Add((coarse ? "coarse " : "fine ") + direction);
        pane.EnterFrequency = () => calls.Seen.Add("box");
        return (pane, calls);
    }

    [Theory]
    [InlineData(Key.Up, ModifierKeys.Control, "coarse 1")]
    [InlineData(Key.Down, ModifierKeys.Control, "coarse -1")]
    [InlineData(Key.Up, ModifierKeys.Shift, "fine 1")]
    [InlineData(Key.Down, ModifierKeys.Shift, "fine -1")]
    [InlineData(Key.F, ModifierKeys.Control, "box")]
    public void The_two_chords_tune_through_the_one_path_and_ctrl_f_opens_the_box(Key key, ModifierKeys modifiers, string expected)
    {
        var (pane, calls) = Pane();
        Assert.True(pane.HandlePaneKey(key, modifiers));
        Assert.Equal(new[] { expected }, calls.Seen);
    }

    [Theory]
    [InlineData(Key.Up, ModifierKeys.None)]
    [InlineData(Key.Down, ModifierKeys.None)]
    [InlineData(Key.Left, ModifierKeys.None)]
    [InlineData(Key.Right, ModifierKeys.None)]
    [InlineData(Key.Left, ModifierKeys.Shift)]
    [InlineData(Key.Right, ModifierKeys.Control)]
    [InlineData(Key.F, ModifierKeys.None)]
    [InlineData(Key.Up, ModifierKeys.Control | ModifierKeys.Shift)]
    [InlineData(Key.Up, ModifierKeys.Alt)]
    public void Plain_arrows_and_other_keys_are_left_to_the_read_only_box(Key key, ModifierKeys modifiers)
    {
        var (pane, calls) = Pane();
        Assert.False(pane.HandlePaneKey(key, modifiers));
        Assert.Empty(calls.Seen);
    }
}
