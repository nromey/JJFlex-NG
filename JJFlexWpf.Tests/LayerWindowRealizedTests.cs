using System;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using JJFlexWpf.Dialogs;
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

    /// <summary>A pretend foreground around the real window; which windows it owns is asked of Windows.</summary>
    private sealed class Desktop : ILayerDesktop
    {
        public nint Front = 20, Back;
        public nint ForegroundWindow => Front;
        public nint FocusWindow => Front;
        public bool IsWindow(nint w) => true;
        public bool IsHung(nint w) => false;
        public void RaiseAttached(nint w, Func<bool> stillWanted) => Front = w;
        public bool SetForeground(nint w) { Front = Back = w; return true; }
        public bool OwnsOpenWindow(nint w) => LayerForeground.RealDesktop.OwnsOpenWindow(w);
    }

    private static readonly SystemWideKeyDecider Decider = (SystemWideKeyDecider)typeof(SystemWideKeys)
        .GetField("_decider", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    /// <summary>The audio layer opened from "another program" in a real window, with the real routing of every window's keys.</summary>
    private static T InALayerWindow<T>(Func<KeyCommands, LayerWindow, Desktop, T> body) => UiThread.RunWithTimeout(() =>
    {
        Lexicon.Load(Lexicon.Partitions);
        using var rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
        var commands = new KeyCommands(new KeyCommandContext { GetRigControl = () => rig, GetPower = () => true }, setDefault: true);
        typeof(KeyCommands).GetMethod("InstallGlobalWindowRouting", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(commands, null);
        typeof(KeyCommands).GetField("_globalRoutingOwner", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, commands);
        var desktop = new Desktop();
        LayerWindow? window = null;
        commands.LayerWindowParts = new LayerWindowParts
        {
            Desktop = desktop,
            NewWindow = sentence => window = new LayerWindow(sentence) { ShowInTaskbar = false },
        };
        var edge = DialogTransmitKeys.PttEdge;
        var keysDown = SystemWideKeys.KeysDownNow;
        SystemWideKeys.KeysDownNow = Array.Empty<uint>;   // never the keyboard at the desk
        // The first window of a cold test process can take longer than the
        // half second a layer has to open, so no time passes in here.
        var clock = SystemWideKeys.BridgeClockMs;
        long stopped = clock();
        SystemWideKeys.BridgeClockMs = () => stopped;
        try
        {
            SystemWideKeys.HoldKeysForLayerWindow();
            Decider.Set = SystemWideKeySet.Defaults;
            Key(System.Windows.Forms.Keys.J, new SystemWideModifiers(true, false, true));
            var door = Key(System.Windows.Forms.Keys.A, default);
            Key(System.Windows.Forms.Keys.Space, default, lift: false);
            commands.RunSystemWideLeaderKey(System.Windows.Forms.Keys.A, fromOutside: true, door.Request);
            for (int i = 0; i < 20 && commands.LayerWindowOpen is { Ready: false }; i++) UiThread.Drain();
            Assert.True(commands.LayerWindowOpen is { Ready: true }, "precondition: the window never had WPF's focus");
            return body(commands, window!, desktop);
        }
        finally
        {
            DialogTransmitKeys.PttEdge = edge;
            SystemWideKeys.KeysDownNow = keysDown;
            SystemWideKeys.BridgeClockMs = clock;
            Decider.Reset();
            SpeechStateReset.Now();
        }

        static SystemWideDecision Key(System.Windows.Forms.Keys key, SystemWideModifiers held, bool lift = true)
        {
            long now = SystemWideKeys.BridgeClockMs();
            Decider.NoteMoment(now, true, ShiftSide.None, 20);
            var d = Decider.Decide((uint)key, true, held);
            if (lift) Decider.Decide((uint)key, false, default);
            return d;
        }
    }, TimeSpan.FromSeconds(60));

    private static bool Raise(Window window, Key key, RoutedEvent preview)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, key)
        { RoutedEvent = preview };
        ((UIElement)FocusManager.GetFocusedElement(window)).RaiseEvent(args);
        return args.Handled;
    }

    [Fact]
    public void A_key_pressed_in_it_takes_the_road_of_every_window_and_Enter_ends_the_visit()
    {
        InALayerWindow((commands, window, desktop) =>
        {
            bool closed = false;
            window.Closed += (_, _) => closed = true;
            Assert.Equal(new WindowInteropHelper(window).Handle, LayerWindow.OnScreen);

            Assert.True(Raise(window, System.Windows.Input.Key.X, Keyboard.PreviewKeyDownEvent));
            Assert.Equal("vox-gain", commands.LiveValueLayer!.CurrentTarget?.Id);
            UiThread.Drain();
            Assert.False(closed);

            Assert.True(Raise(window, System.Windows.Input.Key.Enter, Keyboard.PreviewKeyDownEvent));
            Assert.True(closed);
            Assert.Equal(20, desktop.Back);
            Assert.Equal(0, LayerWindow.OnScreen);
            Assert.Null(commands.LiveValueLayer);
            return true;
        });
    }

    [Fact]
    public void A_Space_held_since_before_it_opened_does_nothing_in_it_until_it_has_come_up()
    {
        InALayerWindow((commands, window, _) =>
        {
            int edges = 0;
            DialogTransmitKeys.PttEdge = _ => edges++;
            Assert.True(Raise(window, System.Windows.Input.Key.Space, Keyboard.PreviewKeyDownEvent));
            Assert.True(Raise(window, System.Windows.Input.Key.Space, Keyboard.PreviewKeyUpEvent));
            Assert.Equal(0, edges);
            Assert.NotNull(commands.LiveValueLayer);

            Decider.Decide((uint)System.Windows.Forms.Keys.Space, false, default);   // it really comes up
            Raise(window, System.Windows.Input.Key.Space, Keyboard.PreviewKeyUpEvent);
            Assert.Equal(1, edges);   // positive control: this road does reach push to talk
            return true;
        });
    }

    [Fact]
    public void The_operator_closing_it_closes_the_layer_once_and_gives_the_foreground_back()
    {
        InALayerWindow((commands, window, desktop) =>
        {
            window.Close();   // what Alt+F4 and the close button come to
            Assert.Null(commands.LiveValueLayer);
            Assert.Null(commands.LayerWindowOpen);
            Assert.Equal(20, desktop.Back);
            Assert.Equal(0, LayerWindow.OnScreen);
            return true;
        });
    }

    [Fact]
    public void A_key_list_opened_from_it_is_owned_by_it_and_holds_it_open()
    {
        InALayerWindow((commands, window, _) =>
        {
            nint layer = new WindowInteropHelper(window).Handle;
            Assert.False(LayerForeground.RealDesktop.OwnsOpenWindow(layer));

            var list = new ShowHelpDialog { Title = "keys", ShowInTaskbar = false };
            Assert.Equal(layer, new WindowInteropHelper(list).Owner);
            list.Show();
            Assert.True(LayerForeground.RealDesktop.OwnsOpenWindow(layer));
            UiThread.Drain();
            Assert.NotNull(commands.LiveValueLayer);

            list.Close();
            UiThread.Drain();
            Assert.False(LayerForeground.RealDesktop.OwnsOpenWindow(layer));
            Assert.NotNull(commands.LiveValueLayer);
            window.Close();
            Assert.NotEqual(layer, new WindowInteropHelper(new ShowHelpDialog()).Owner);
            return true;
        });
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
