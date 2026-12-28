using System;
using System.Collections.Generic;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// The layer window's way forward and back (#749), on a pretend desktop. What
/// Windows really does with the foreground was measured by the probe of
/// 2026-12-27 and is the bench's to confirm; these are our rules around it.
/// Windowless.
/// </summary>
public sealed class LayerForegroundTests
{
    private static readonly IntPtr Layer = 10, Logger = 20, Elsewhere = 30;

    private sealed class Desktop : ILayerDesktop, ILayerSurface
    {
        public readonly List<string> Did = new();
        public readonly HashSet<IntPtr> Hung = new();
        public readonly HashSet<IntPtr> Windows = new() { Layer, Logger, Elsewhere };
        public bool RaiseWorks = true, RaiseThrows, FocusArrives = true;

        public IntPtr ForegroundWindow { get; set; } = Logger;
        public IntPtr FocusWindow { get; set; }
        public bool ElementHasFocus { get; set; }
        public IntPtr Handle => Layer;

        public bool IsWindow(IntPtr w) => Windows.Contains(w);
        public bool IsHung(IntPtr w) => Hung.Contains(w);
        public bool OwnsOpenWindow(IntPtr w) => false;
        public void RaiseAttached(IntPtr w, Func<bool> stillWanted)
        {
            Did.Add("raise " + w);
            if (RaiseThrows) throw new InvalidOperationException("raise");
            if (RaiseWorks) ForegroundWindow = w;
        }
        public bool SetForeground(IntPtr w)
        {
            Did.Add("foreground " + w);
            ForegroundWindow = w;
            return true;
        }
        public void TakeFocus()
        {
            Did.Add("focus");
            if (ForegroundWindow != Layer || !FocusArrives) return;
            FocusWindow = Layer;
            ElementHasFocus = true;
        }
    }

    public LayerForegroundTests() => NoiseReductionPerChannelTests.AssertWindowless();

    [Fact]
    public void It_is_raised_first_and_focused_after_and_then_has_the_keyboard()
    {
        var d = new Desktop();
        Assert.Equal(LayerForward.HasKeyboard, new LayerForeground(d).Forward(d, () => true));
        Assert.Equal(new[] { "raise 10", "focus" }, d.Did);
    }

    [Fact]
    public void A_window_that_came_forward_by_itself_is_not_raised_over_anything()
    {
        var d = new Desktop { ForegroundWindow = Layer };
        Assert.Equal(LayerForward.HasKeyboard, new LayerForeground(d).Forward(d, () => true));
        Assert.Equal(new[] { "focus" }, d.Did);
    }

    [Fact]
    public void A_hung_program_is_never_attached_to()
    {
        var d = new Desktop();
        d.Hung.Add(Logger);
        Assert.Equal(LayerForward.ProgramHung, new LayerForeground(d).Forward(d, () => true));
        Assert.Empty(d.Did);

        // Only the program in front matters.
        var other = new Desktop();
        other.Hung.Add(Elsewhere);
        Assert.Equal(LayerForward.HasKeyboard, new LayerForeground(other).Forward(other, () => true));
    }

    [Fact]
    public void A_window_nobody_wants_any_more_is_neither_raised_nor_focused()
    {
        var before = new Desktop();
        Assert.Equal(LayerForward.NotYet, new LayerForeground(before).Forward(before, () => false));
        Assert.Empty(before.Did);

        var whileRaising = new Desktop();
        Assert.Equal(LayerForward.NotYet, new LayerForeground(whileRaising).Forward(whileRaising, () => whileRaising.Did.Count == 0));
        Assert.Equal(new[] { "raise 10" }, whileRaising.Did);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_raise_that_did_not_work_is_not_yet_whatever_the_call_did(bool throws)
    {
        var d = new Desktop { RaiseWorks = false, RaiseThrows = throws };
        Assert.Equal(LayerForward.NotYet, new LayerForeground(d).Forward(d, () => true));
    }

    [Fact]
    public void In_front_is_not_enough_until_Windows_focus_and_the_elements_focus_are_ours_too()
    {
        var d = new Desktop { FocusArrives = false };
        var way = new LayerForeground(d);
        Assert.Equal(LayerForward.NotYet, way.Forward(d, () => true));
        d.FocusWindow = Layer;
        Assert.False(way.HasKeyboard(d));
        d.ElementHasFocus = true;
        Assert.True(way.HasKeyboard(d));
        d.FocusWindow = Logger;
        Assert.False(way.HasKeyboard(d));
        d.FocusWindow = Layer;
        d.ForegroundWindow = Logger;
        Assert.False(way.HasKeyboard(d));
    }

    [Fact]
    public void Back_goes_to_the_window_the_door_key_was_pressed_in_by_the_plain_call()
    {
        var d = new Desktop { ForegroundWindow = Layer };
        Assert.True(new LayerForeground(d).Back(d, Logger));
        Assert.Equal(new[] { "foreground 20" }, d.Did);
    }

    [Fact]
    public void Back_does_nothing_once_the_operator_has_gone_elsewhere_or_the_window_is_gone_or_there_was_none()
    {
        var gone = new Desktop { ForegroundWindow = Elsewhere };
        Assert.False(new LayerForeground(gone).Back(gone, Logger));
        Assert.Empty(gone.Did);

        var closed = new Desktop { ForegroundWindow = Layer };
        closed.Windows.Remove(Logger);
        Assert.False(new LayerForeground(closed).Back(closed, Logger));
        Assert.False(new LayerForeground(closed).Back(closed, IntPtr.Zero));
        Assert.Empty(closed.Did);
    }
}
