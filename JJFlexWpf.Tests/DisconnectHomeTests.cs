using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Radios;
using Xunit;
using Layout = JJFlexWpf.Tests.MetersReconnectTests.Layout;
using UIMode = JJFlexWpf.MainWindow.UIMode;

namespace JJFlexWpf.Tests;

/// <summary>
/// What Home is once the radio has gone (#1337, ruled by Noel 2026-12-07, J6):
/// after the operator's own Disconnect the page that offers a connection is up
/// at once; after a drop it still waits three minutes, and Ant Tune, Tune
/// carrier and Transmit are not offered meanwhile.
/// </summary>
/// <remarks>
/// Driven through the Radio menu's own Disconnect on <see cref="Layout"/>:
/// nothing here is hosted, so no window, no hook and no real keyboard focus.
/// Where Home ASKED for the focus is read from the focus scope of the panel it
/// asked in, and whether Home had the focus is the flag WPF keeps for it.
/// </remarks>
public sealed class DisconnectHomeTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static void Run(Action<Layout> body) => MetersReconnectTests.Run(h =>
    {
        h.RescuePage.Children.Add(h.ConnectButton);
        h.RadioControls.Children.Add(h.FreqOut);
        FocusManager.SetIsFocusScope(h.RescuePage, true);
        FocusManager.SetIsFocusScope(h.RadioControls, true);
        typeof(DispatcherObject).GetField("_dispatcher", Any)!.SetValue(h.Main, Dispatcher.CurrentDispatcher);
        typeof(MainWindow).GetField("_enableDisableControls", Any)!.SetValue(h.Main, new List<UIElement>());
        HomeHasFocus(h, true);
        body(h);
    });

    /// <summary>The flag WPF keeps while the keyboard focus is somewhere inside Home.</summary>
    private static void HomeHasFocus(Layout h, bool on)
    {
        var flags = typeof(UIElement).Assembly.GetType("System.Windows.CoreFlags")!;
        typeof(UIElement).GetMethod("WriteFlag", Any)!.Invoke(h.Main,
            new[] { Enum.Parse(flags, "IsKeyboardFocusWithinCache"), on });
        Assert.Equal(on, h.Main.IsKeyboardFocusWithin);
    }

    private static bool FocusAskedOnTheFrequencyDisplay(Layout h) => FocusManager.GetFocusedElement(h.RadioControls) != null;
    private static bool FocusAskedOnConnect(Layout h) => ReferenceEquals(FocusManager.GetFocusedElement(h.RescuePage), h.ConnectButton);

    /// <summary>What CloseTheRadio does to Home, in its order.</summary>
    private static void Teardown(Layout h, Action? during = null)
    {
        h.Call("RestoreNoRadioShell");
        during?.Invoke();
        h.Main.RigControl = null;
    }

    /// <summary>Radio, Disconnect: the menu row's own handler, to its end.</summary>
    private static void PressDisconnect(Layout h, Action? during = null)
    {
        var menu = (NativeMenuBar)RuntimeHelpers.GetUninitializedObject(typeof(NativeMenuBar));
        typeof(NativeMenuBar).GetField("_window", Any)!.SetValue(menu, h.Main);
        h.Main.CloseRadioCallback = () => Teardown(h, during);
        typeof(NativeMenuBar).GetMethod("DisconnectAndSaySo", Any)!.Invoke(menu, null);
        var inFlight = typeof(NativeMenuBar).GetField("_disconnectInFlight", Any)!;
        var clock = Stopwatch.StartNew();
        while ((bool)inFlight.GetValue(menu)!)
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), "the disconnect never finished");
            Layout.Drain();
            Thread.Sleep(5);
        }
    }

    private static void AssertRadioButtons(Layout h, Visibility antTune, Visibility others)
    {
        Assert.Equal(antTune, h.AntTune.Visibility);
        Assert.Equal(others, h.TuneCarrier.Visibility);
        Assert.Equal(others, h.Transmit.Visibility);
    }

    // ── The operator's own Disconnect ──

    [Fact]
    public void His_own_disconnect_puts_the_connect_page_up_at_once_and_says_disconnected_last() => Run(h =>
    {
        string? saidWhenThePageCame = null;
        DependencyPropertyDescriptor.FromProperty(UIElement.VisibilityProperty, typeof(UIElement))
            .AddValueChanged(h.RescuePage, (_, _) => saidWhenThePageCame = ScreenReaderOutput.RecentMessages.First());

        PressDisconnect(h);

        Assert.True(h.Main.InRescueMode);
        Assert.Equal(Visibility.Visible, h.RescuePage.Visibility);
        Assert.Equal(Visibility.Collapsed, h.RadioControls.Visibility);
        Assert.False(h.Countdown?.IsEnabled ?? false);
        Assert.True(FocusAskedOnConnect(h));
        Assert.False(FocusAskedOnTheFrequencyDisplay(h));   // no landing on the display on the way
        Assert.Equal(Lexicon.Get("connect.disconnecting_plain"), saidWhenThePageCame);
        Assert.Equal(Lexicon.Get("connect.disconnected_plain"), ScreenReaderOutput.RecentMessages.First());
        Assert.Equal("Home, no radio connected", System.Windows.Automation.AutomationProperties.GetName(h.RescuePage));
    });

    /// <summary>The focus was in a field group: the shell hides it and WPF lets the focus go before the page is up.</summary>
    [Fact]
    public void Focus_lost_with_a_hidden_field_group_still_lands_on_the_page() => Run(h =>
    {
        PressDisconnect(h, during: () => HomeHasFocus(h, false));
        Assert.True(FocusAskedOnConnect(h));
    });

    [Fact]
    public void A_disconnect_while_Home_has_no_focus_takes_none() => Run(h =>
    {
        HomeHasFocus(h, false);
        PressDisconnect(h);
        Assert.Equal(Visibility.Visible, h.RescuePage.Visibility);
        Assert.False(FocusAskedOnConnect(h));
        Assert.False(FocusAskedOnTheFrequencyDisplay(h));
    });

    [Fact]
    public void In_Logging_mode_his_disconnect_leaves_the_log_alone_and_leaving_Logging_mode_shows_the_page() => Run(h =>
    {
        h.Main.ApplyUIMode(UIMode.Logging);
        PressDisconnect(h);
        Assert.Equal(Visibility.Visible, h.Logging.Visibility);
        Assert.Equal(Visibility.Collapsed, h.RescuePage.Visibility);
        Assert.Equal(Visibility.Collapsed, h.RadioControls.Visibility);
        Assert.False(FocusAskedOnConnect(h));
        Assert.False(FocusAskedOnTheFrequencyDisplay(h));

        h.Main.ApplyUIMode(UIMode.Radio);
        Assert.Equal(Visibility.Visible, h.RescuePage.Visibility);
        Assert.Equal(Visibility.Collapsed, h.RadioControls.Visibility);
    });

    /// <summary>The mark is his disconnect's alone: a radio that goes on its own afterwards still waits.</summary>
    [Fact]
    public void A_drop_after_a_reconnect_waits_again() => Run(h =>
    {
        h.Toggle(open: true);
        PressDisconnect(h);
        h.Reconnect();
        h.AssertMeters(open: true);
        Assert.Equal(Visibility.Visible, h.Fields.Visibility);
        h.Drop();
        Assert.False(h.Main.InRescueMode);
        Assert.Equal(Visibility.Collapsed, h.RescuePage.Visibility);
    });

    /// <summary>A teardown that fails leaves no mark behind, and Home waits as after a drop.</summary>
    [Fact]
    public void A_teardown_that_throws_ends_his_disconnect_and_waits() => Run(h =>
    {
        h.Main.CloseRadioCallback = () => { h.Call("RestoreNoRadioShell"); throw new InvalidOperationException("teardown"); };
        Assert.Throws<InvalidOperationException>(h.Main.DisconnectForOperator);
        Assert.False(h.Main.InRescueMode);
        Assert.True(h.Countdown!.IsEnabled);
        h.Drop();   // the next one lands and waits as any drop does
        Assert.True(FocusAskedOnTheFrequencyDisplay(h));
    });

    /// <summary>Choosing another radio closes this one without the menu's Disconnect: the page must not flash between them.</summary>
    [Fact]
    public void Closing_the_radio_to_open_another_never_shows_the_page() => Run(h =>
    {
        int shown = 0;
        DependencyPropertyDescriptor.FromProperty(UIElement.VisibilityProperty, typeof(UIElement))
            .AddValueChanged(h.RescuePage, (_, _) => shown++);
        Teardown(h);
        h.Reconnect();
        Assert.Equal(0, shown);
    });

    // ── A drop ──

    [Fact]
    public void After_a_drop_the_three_radio_buttons_are_gone_and_the_frequency_display_stays() => Run(h =>
    {
        h.Drop();
        AssertRadioButtons(h, Visibility.Collapsed, Visibility.Collapsed);
        Assert.Equal(Visibility.Visible, h.RadioControls.Visibility);
        Assert.Equal(Visibility.Visible, h.FreqOut.Visibility);
        Assert.True(FocusAskedOnTheFrequencyDisplay(h));

        // Into Logging mode and out again during the wait: still gone.
        h.Main.ApplyUIMode(UIMode.Logging);
        h.Main.ApplyUIMode(UIMode.Radio);
        Assert.Equal(Visibility.Visible, h.RadioControls.Visibility);
        AssertRadioButtons(h, Visibility.Collapsed, Visibility.Collapsed);
    });

    /// <summary>A reconnect brings them back by the rule they always had: Transmit and Tune carrier only on a radio that transmits by hand, Ant Tune on any.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void The_buttons_come_back_with_the_radio(bool transmitsByHand, bool hisOwn) => Run(h =>
    {
        if (hisOwn) PressDisconnect(h); else h.Drop();
        AssertRadioButtons(h, Visibility.Collapsed, Visibility.Collapsed);
        var caps = new RigCaps(transmitsByHand ? new[] { RigCaps.Caps.ManualTransmit } : Array.Empty<RigCaps.Caps>());
        var member = typeof(FlexBase).GetMember("MyCaps", Any).Single();
        if (member is FieldInfo f) f.SetValue(h.Rig, caps); else ((PropertyInfo)member).SetValue(h.Rig, caps);
        Assert.Equal(transmitsByHand, h.Rig.MyCaps.HasCap(RigCaps.Caps.ManualTransmit));
        h.Reconnect();
        h.Call("ConfigureVariableControls");
        AssertRadioButtons(h, Visibility.Visible, transmitsByHand ? Visibility.Visible : Visibility.Collapsed);
        Assert.Equal(Visibility.Visible, h.RadioControls.Visibility);
    });

    // ── The two neighbours ──

    /// <summary>A connect started from the page and failed: the page is still what Home is, and nothing shows behind it.</summary>
    [Fact]
    public void A_failed_connect_from_the_page_leaves_only_the_page() => Run(h =>
    {
        h.Rescue();
        h.Main.RigControl = h.Rig;
        Teardown(h);
        Assert.Equal(Visibility.Visible, h.RescuePage.Visibility);
        Assert.Equal(Visibility.Collapsed, h.RadioControls.Visibility);
        Assert.True(FocusAskedOnConnect(h));   // unhosted, the button cannot take it, so the display is asked too; hosted it is not
    });

    [Fact]
    public void A_drop_in_Logging_mode_leaves_the_log_alone_and_still_counts_down() => Run(h =>
    {
        h.Main.ApplyUIMode(UIMode.Logging);
        h.Drop();
        Assert.Equal(Visibility.Visible, h.Logging.Visibility);
        Assert.Equal(Visibility.Collapsed, h.RadioControls.Visibility);
        Assert.False(FocusAskedOnTheFrequencyDisplay(h));
        h.Main.ApplyUIMode(UIMode.Radio);
        Assert.Equal(Visibility.Visible, h.RadioControls.Visibility);
        AssertRadioButtons(h, Visibility.Collapsed, Visibility.Collapsed);
    });
}
