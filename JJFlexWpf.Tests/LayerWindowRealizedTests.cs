using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>The layer window itself (#749), built and read back as a screen reader would.</summary>
/// <remarks>
/// <b>WINDOW-BUILDING. Run it ONLY through <c>tools/deskrun</c>, alone, named
/// in the filter</b>, never in the merge filter's windowless list. It cannot
/// say anything about the foreground or the keyboard focus: a hidden desktop
/// has neither, so those are the bench's.
/// </remarks>
public sealed class LayerWindowRealizedTests
{
    private const string Sentence = "Tuning layer. Test sentence.";

    [Fact]
    public void It_is_titled_with_the_program_and_its_one_element_is_named_by_the_layers_sentence()
    {
        UiThread.RunWithTimeout(() =>
        {
            var window = new LayerWindow(Sentence);
            using var realized = RealizedDialog.Realize(window, Sweep.Strategy);

            Assert.Equal(Lexicon.Get("leader.systemwide.window_title"), window.Title);
            Assert.Equal("JJ Flexible", window.Title);
            Assert.IsNotType<JJFlexDialog>(window, exactMatch: false);
            Assert.Null(window.Owner);

            var element = Assert.IsType<TextBlock>(FocusManager.GetFocusedElement(window));
            var peer = UIElementAutomationPeer.CreatePeerForElement(element);
            Assert.Equal(Sentence, peer.GetName());
            Assert.True(peer.IsKeyboardFocusable());
            Assert.Equal(Sentence, element.Text);

            // The same window for another layer, opened from inside this one.
            window.ShowLayer("Band layer.");
            Assert.Equal("Band layer.", peer.GetName());
            Assert.Equal("Band layer.", element.Text);
            return true;
        }, TimeSpan.FromSeconds(60));
    }

    [Fact]
    public void Its_element_is_the_only_stop_and_it_never_claims_a_focus_it_does_not_have()
    {
        UiThread.RunWithTimeout(() =>
        {
            var window = new LayerWindow(Sentence);
            using var realized = RealizedDialog.Realize(window, Sweep.Strategy);
            ILayerSurface surface = window;
            Assert.Equal(new WindowInteropHelper(window).Handle, surface.Handle);

            surface.TakeFocus();
            UiThread.Drain();
            var element = FocusManager.GetFocusedElement(window);
            Assert.IsType<TextBlock>(element);
            Assert.Same(element, ((UIElement)element).PredictFocus(FocusNavigationDirection.Down));
            // No keyboard focus reaches a hidden desktop: what WPF says and
            // what we say must agree on that.
            Assert.Equal(ReferenceEquals(element, Keyboard.FocusedElement), surface.ElementHasFocus);
            return true;
        }, TimeSpan.FromSeconds(60));
    }

    [Fact]
    public void Warming_up_leaves_no_window_behind()
    {
        UiThread.RunWithTimeout(() =>
        {
            int sources = CountSources();
            LayerWindow.WarmUp();
            LayerWindow.WarmUp();
            UiThread.Drain();
            Assert.Equal(sources, CountSources());
            return true;
        }, TimeSpan.FromSeconds(60));

        static int CountSources()
        {
            int n = 0;
            foreach (PresentationSource s in PresentationSource.CurrentSources)
                if (s.RootVisual is LayerWindow) n++;
            return n;
        }
    }
}
