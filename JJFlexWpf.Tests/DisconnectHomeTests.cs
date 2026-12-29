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
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;
using Layout = JJFlexWpf.Tests.MetersReconnectTests.Layout;
using UIMode = JJFlexWpf.MainWindow.UIMode;

namespace JJFlexWpf.Tests;

/// <summary>
/// What Home is once its radio has been closed (#1337, ruled by Noel
/// 2026-12-07, J6): after the operator's own Disconnect the page that offers a
/// connection is up at once; after any other close it still waits three
/// minutes, and Ant Tune, Tune carrier and Transmit are not offered meanwhile.
/// </summary>
/// <remarks>
/// A connection that falls on its own does not close the radio: the last part
/// of this file, from the radio's own report of the fall (#1596).
/// <see cref="Layout.Drop"/> is not that: it is the shell and the lost radio
/// together, as a close leaves them.
/// Driven through the Radio menu's own Disconnect on <see cref="Layout"/>:
/// nothing here is hosted, so no window, no hook and no real keyboard focus.
/// Where Home ASKED for the focus is read from the focus scope of the panel it
/// asked in, and whether Home had the focus is the flag WPF keeps for it.
/// </remarks>
public sealed class DisconnectHomeTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    internal static void Run(Action<Layout> body) => MetersReconnectTests.Run(h =>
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

    /// <summary>The same Home over the vendored radio on a fake transport, for a teardown that asks the radio things.</summary>
    private static void RunWithARadio(Action<Layout> body) => Run(h =>
    {
        using var station = new TuningDoorTargetTests.Station(split: false);
        typeof(Layout).GetField("_fakeRig", Any)!.SetValue(h, station.Rig);
        h.Main.RigControl = station.Rig;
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
    internal static void PressDisconnect(Layout h, Action? during = null)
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

    internal static object? Get(Layout h, string field) => typeof(MainWindow).GetField(field, Any)!.GetValue(h.Main);
    internal static void Put(Layout h, string field, object? value) => typeof(MainWindow).GetField(field, Any)!.SetValue(h.Main, value);
    internal static void Call(Layout h, string method, params object[] args) => typeof(MainWindow).GetMethod(method, Any)!.Invoke(h.Main, args);
    private static bool PowerOn(Layout h) => (bool)Get(h, "_radioPowerOn")!;
    private static void RadioIs(Layout h, bool connected) => typeof(FlexBase).GetField("_IsConnected", Any)!.SetValue(h.Rig, connected);

    private static void GiveCaps(Layout h, bool transmitsByHand)
    {
        var caps = new RigCaps(transmitsByHand ? new[] { RigCaps.Caps.ManualTransmit } : Array.Empty<RigCaps.Caps>());
        var member = typeof(FlexBase).GetMember("MyCaps", Any).Single();
        if (member is FieldInfo f) f.SetValue(h.Rig, caps); else ((PropertyInfo)member).SetValue(h.Rig, caps);
        Assert.Equal(transmitsByHand, h.Rig.MyCaps.HasCap(RigCaps.Caps.ManualTransmit));
    }

    /// <summary>How often the window's handler stands in the radio's own events, read from the events themselves.</summary>
    private static int TimesSubscribed(Layout h, string handler) => typeof(FlexBase).GetFields(Any)
        .Where(f => !f.IsStatic && typeof(Delegate).IsAssignableFrom(f.FieldType))
        .SelectMany(f => ((Delegate?)f.GetValue(h.Rig))?.GetInvocationList() ?? Array.Empty<Delegate>())
        .Count(d => ReferenceEquals(d.Target, h.Main) && d.Method.Name == handler);

    private static void RaiseTransmitChange(Layout h, bool transmit)
    {
        var raised = (Delegate?)typeof(FlexBase).GetField("TransmitChange", Any)!.GetValue(h.Rig);
        raised?.DynamicInvoke(h.Rig, transmit);
        Layout.Drain();
    }

    /// <summary>The window as a connected, powered radio has it, by the two connect steps' own subscriptions.</summary>
    private static void WireAsConnected(Layout h)
    {
        // The window's constructor does not run here; these are its field initializers' values.
        foreach (string field in new[] { "_connectQuiet", "_powerOffCauses",
                     "_pttHeldThroughDrop", "_lockPairDetector", "_comboControls" })
            Put(h, field, Activator.CreateInstance(typeof(MainWindow).GetField(field, Any)!.FieldType, nonPublic: true));
        Put(h, "_pttHoldFilter", new PttHoldFilter());
        Put(h, "_strandedTuneNotice", new StrandedTuneNotice());
        Put(h, "_tuneReminder", new TuneReminder());
        Put(h, "_radioPowerOn", true);
        h.Call("SubscribeToRadio");
        h.Call("SubscribeToPoweredRadio");
        Assert.Equal(1, TimesSubscribed(h, "TransmitChangeHandler"));
        Assert.Equal(1, TimesSubscribed(h, "PowerStatusHandler"));
    }

    /// <summary>His Disconnect, failing after the window's own real teardown has run to its end.</summary>
    private static void TearDownAndThrow(Layout h)
    {
        WireAsConnected(h);
        h.Main.CloseRadioCallback = () =>
        {
            h.Main.UnwireRadioEvents();
            Assert.False(PowerOn(h));
            Assert.Equal(0, TimesSubscribed(h, "TransmitChangeHandler"));
            AssertRadioButtons(h, Visibility.Collapsed, Visibility.Collapsed);
            throw new InvalidOperationException("teardown");
        };
        Assert.Throws<InvalidOperationException>(h.Main.DisconnectForOperator);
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

    /// <summary>The mark is his disconnect's alone: a close that is not his afterwards still waits.</summary>
    [Fact]
    public void Another_close_after_a_reconnect_waits_again() => Run(h =>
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

    /// <summary>
    /// A teardown that fails leaves no mark behind. The radio is still there,
    /// so what keys it and what releases it are both back.
    /// </summary>
    [Theory]
    [InlineData(true, UIMode.Radio)]
    [InlineData(false, UIMode.Radio)]
    [InlineData(true, UIMode.Logging)]
    public void A_teardown_that_throws_ends_his_disconnect_and_gives_the_buttons_back(bool transmitsByHand, UIMode mode) => RunWithARadio(h =>
    {
        h.Main.ApplyUIMode(mode);
        GiveCaps(h, transmitsByHand);
        RadioIs(h, connected: true);
        TearDownAndThrow(h);

        Assert.False(h.Main.InRescueMode);
        AssertRadioButtons(h, Visibility.Visible, transmitsByHand ? Visibility.Visible : Visibility.Collapsed);
        // In Logging mode the log stays in front of them.
        Assert.Equal(mode == UIMode.Logging ? Visibility.Collapsed : Visibility.Visible, h.RadioControls.Visibility);

        // The next teardown is an ordinary one: it takes them away again.
        h.Call("RestoreNoRadioShell");
        AssertRadioButtons(h, Visibility.Collapsed, Visibility.Collapsed);
        Assert.True(h.Countdown!.IsEnabled);
    });

    /// <summary>It failed after the radio had gone: nothing to key, and nothing is offered.</summary>
    [Fact]
    public void A_teardown_that_throws_once_the_radio_is_gone_offers_nothing() => RunWithARadio(h =>
    {
        GiveCaps(h, true);
        RadioIs(h, connected: false);
        TearDownAndThrow(h);
        AssertRadioButtons(h, Visibility.Collapsed, Visibility.Collapsed);
        Assert.False(PowerOn(h));
        Assert.True(h.Countdown!.IsEnabled);
    });

    /// <summary>
    /// The failed teardown had already let go of the radio's events and called
    /// it off. Afterwards the button locks and unlocks, a held key releases,
    /// and the radio's own end of a transmission lets our key go.
    /// </summary>
    [Fact]
    public void After_a_teardown_that_throws_every_release_still_works() => RunWithARadio(h =>
    {
        GiveCaps(h, true);
        RadioIs(h, connected: true);
        var ptt = new PttSafetyController(() => h.Rig, () => PowerOn(h),
            new PttConfig { ChirpEnabled = false, SpeechEnabled = false });
        Put(h, "_pttController", ptt);
        try { EveryReleaseWorks(h, ptt); }
        finally
        {
            if (ptt.IsTransmitting) ptt.EscapeUnlock();
            ptt.Dispose();
        }
    });

    private static void EveryReleaseWorks(Layout h, PttSafetyController ptt)
    {
        TearDownAndThrow(h);

        Assert.True(PowerOn(h));
        h.Call("ToggleTransmit");
        Assert.Equal(PttSafetyController.PttState.Locked, ptt.State);
        h.Call("ToggleTransmit");
        Assert.Equal(PttSafetyController.PttState.Idle, ptt.State);

        Call(h, "HandleSystemWidePttEdge", true);
        Assert.Equal(PttSafetyController.PttState.PttHold, ptt.State);
        Call(h, "HandleSystemWidePttEdge", false);
        // A release this soon after its press waits to see whether it was the screen reader's.
        for (var clock = Stopwatch.StartNew(); ptt.IsTransmitting && clock.Elapsed < TimeSpan.FromSeconds(5); Thread.Sleep(10))
            Layout.Drain();
        Assert.False(ptt.IsTransmitting);

        h.Call("ToggleTransmit");
        Assert.True(ptt.IsTransmitting);
        RaiseTransmitChange(h, false);
        Assert.Equal(PttSafetyController.PttState.Idle, ptt.State);
        // Once each, or one report from the radio would be acted on twice.
        foreach (string handler in new[] { "TransmitChangeHandler", "PowerStatusHandler", "NoSliceErrorHandler", "ConnectedEventHandler" })
            Assert.Equal(1, TimesSubscribed(h, handler));
        Assert.Same(h.Rig, Get(h, "_dropHandlerRig"));
        Assert.Same(h.Rig, Get(h, "_connectionWatched"));
    }

    /// <summary>The menu silences the radio's own speech for the teardown. The radio stayed, so its refusals are heard again.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void After_a_teardown_that_throws_the_radios_own_speech_is_as_it_was(bool suppressedBefore) => RunWithARadio(h =>
    {
        GiveCaps(h, true);
        RadioIs(h, connected: true);
        WireAsConnected(h);
        h.Rig.SuppressSpeech = suppressedBefore;
        bool? during = null;
        PressDisconnect(h, () => { during = h.Rig.SuppressSpeech; throw new InvalidOperationException("teardown"); });
        Assert.True(during);
        Assert.Same(h.Rig, h.Main.RigControl);
        Assert.Equal(suppressedBefore, h.Rig.SuppressSpeech);
    });

    /// <summary>It threw before it let go of anything: nothing is subscribed a second time.</summary>
    [Fact]
    public void A_teardown_that_throws_at_once_subscribes_nothing_twice() => RunWithARadio(h =>
    {
        GiveCaps(h, true);
        RadioIs(h, connected: true);
        WireAsConnected(h);
        h.Main.CloseRadioCallback = () => throw new InvalidOperationException("teardown");
        Assert.Throws<InvalidOperationException>(h.Main.DisconnectForOperator);
        Assert.True(PowerOn(h));
        Assert.Equal(1, TimesSubscribed(h, "TransmitChangeHandler"));
        Assert.Equal(1, TimesSubscribed(h, "PowerStatusHandler"));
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

    // ── A close that is not his Disconnect ──

    [Fact]
    public void After_another_close_the_three_radio_buttons_are_gone_and_the_frequency_display_stays() => Run(h =>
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
        GiveCaps(h, transmitsByHand);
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
    public void Another_close_in_Logging_mode_leaves_the_log_alone_and_still_counts_down() => Run(h =>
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

    // ── The connection falls on its own (#1596) ──

    /// <summary>
    /// A radio that has been on Home, over a fake transport whose connection
    /// reports reach the rig as FlexLib delivers them. Nothing below closes the
    /// radio, so it stays assigned, as after a real drop.
    /// </summary>
    internal static void RunOnTheAir(Action<Layout, ReportingRadio.FakeTransport> body) => Run(h =>
    {
        using var station = new TuningDoorTargetTests.Station(split: false);
        // A connect looks for a recovery record by the radio's serial number, and
        // without one it raises a real box to say that it could not look.
        typeof(Flex.Smoothlake.FlexLib.Radio).GetField("_serial", Any)!.SetValue(station.R.Radio, "9999-0000-1619-0001");
        typeof(Layout).GetField("_fakeRig", Any)!.SetValue(h, station.Rig);
        h.Main.RigControl = station.Rig;
        GiveCaps(h, true);
        var reports = typeof(FlexBase).GetMethod("onCommandConnectionChanged", Any)!;
        station.R.Transport.ConnectionChanged += report =>
            reports.Invoke(station.Rig, new object[] { station.R.Radio, report });
        station.R.Transport.Reconnect();   // the rig binds to a connection that can fall
        Assert.True(station.Rig.IsConnected);
        Put(h, "_sessionTitle", new SessionTitle());
        WireAsConnected(h);
        PowersOn(h);
        Put(h, "_disconnectShellUp", false);
        h.Main.ApplyUIMode(UIMode.Radio);
        h.Panadapter.Visibility = Visibility.Visible;
        body(h, station.R.Transport);
    });

    /// <summary>The radio's own power-on notice, as far as this unbuilt window carries it.</summary>
    internal static void PowersOn(Layout h)
    {
        var notice = (Delegate)typeof(FlexBase).GetField("PowerStatus", Any)!.GetValue(h.Rig)!;
        try { notice.DynamicInvoke(h.Rig, true); }
        catch (TargetInvocationException) { /* the window's constructor did not run; the marks are made before its controls are used */ }
        Assert.True(PowerOn(h));
    }

    internal static void Falls(ReportingRadio.FakeTransport transport)
    {
        transport.Fall();
        Layout.Drain();
    }

    /// <summary>The three minutes are up: the timer's own handler.</summary>
    private static void TheWaitEnds(Layout h) => Call(h, "RescueGraceTimer_Tick", null!, EventArgs.Empty);

    [Fact]
    public void A_radio_that_drops_leaves_the_no_radio_Home_waits_and_then_offers_a_connection() => RunOnTheAir((h, transport) =>
    {
        h.Toggle(open: true);
        Falls(transport);

        Assert.Same(h.Rig, h.Main.RigControl);   // nobody closed it
        Assert.False(h.Rig.IsConnected);
        AssertRadioButtons(h, Visibility.Collapsed, Visibility.Collapsed);
        Assert.Equal(Visibility.Collapsed, h.Fields.Visibility);
        Assert.Equal(Visibility.Collapsed, h.Meters.Visibility);
        Assert.Equal(Visibility.Collapsed, h.Panadapter.Visibility);
        Assert.Equal(Visibility.Visible, h.RadioControls.Visibility);
        Assert.True(FocusAskedOnTheFrequencyDisplay(h));
        Assert.False(h.Main.InRescueMode);
        Assert.True(h.Countdown!.IsEnabled);
        Assert.Equal(TimeSpan.FromMinutes(3), h.Countdown.Interval);

        TheWaitEnds(h);
        Assert.True(h.Main.InRescueMode);
        Assert.Equal(Visibility.Visible, h.RescuePage.Visibility);
        Assert.Equal(Visibility.Collapsed, h.RadioControls.Visibility);
        Assert.True(FocusAskedOnConnect(h));
    });

    /// <summary>It does not have to be waited out: Radio, Radio Rescue opens the page over a radio that dropped.</summary>
    [Fact]
    public void The_page_can_be_asked_for_during_the_wait() => RunOnTheAir((h, transport) =>
    {
        h.Main.EnterRescueMode("");
        Assert.False(h.Main.InRescueMode);   // a radio that is there still refuses it
        Falls(transport);
        h.Main.EnterRescueMode("");
        Assert.True(h.Main.InRescueMode);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_same_radio_back_by_itself_gives_Home_back(bool pageUp) => RunOnTheAir((h, transport) =>
    {
        h.Toggle(open: true);
        Falls(transport);
        if (pageUp) TheWaitEnds(h);
        transport.Reconnect();
        Layout.Drain();

        Assert.True(h.Rig.IsConnected);
        Assert.False(h.Main.InRescueMode);
        Assert.False(h.Countdown!.IsEnabled);
        Assert.Equal(Visibility.Collapsed, h.RescuePage.Visibility);
        Assert.Equal(Visibility.Visible, h.Fields.Visibility);
        h.AssertMeters(open: true);
        AssertRadioButtons(h, Visibility.Visible, Visibility.Visible);

        TheWaitEnds(h);   // a tick already on its way finds the radio there
        Assert.False(h.Main.InRescueMode);

        Falls(transport);   // and the next drop is a drop again
        AssertRadioButtons(h, Visibility.Collapsed, Visibility.Collapsed);
        Assert.True(h.Countdown.IsEnabled);
    });

    [Fact]
    public void A_drop_in_Logging_mode_leaves_the_log_and_the_focus_alone() => RunOnTheAir((h, transport) =>
    {
        h.Main.ApplyUIMode(UIMode.Logging);
        Falls(transport);
        TheWaitEnds(h);
        Assert.Equal(Visibility.Visible, h.Logging.Visibility);
        Assert.Equal(Visibility.Collapsed, h.RadioControls.Visibility);
        Assert.Equal(Visibility.Collapsed, h.RescuePage.Visibility);
        Assert.False(FocusAskedOnTheFrequencyDisplay(h));
        Assert.False(FocusAskedOnConnect(h));
        h.Main.ApplyUIMode(UIMode.Radio);
        Assert.Equal(Visibility.Visible, h.RescuePage.Visibility);
    });

    /// <summary>Out of Logging mode while the three minutes still run: the no-radio Home, not the dead radio's fields.</summary>
    [Fact]
    public void Leaving_Logging_mode_during_the_wait_shows_the_no_radio_Home() => RunOnTheAir((h, transport) =>
    {
        h.Toggle(open: true);
        h.Main.ApplyUIMode(UIMode.Logging);
        Falls(transport);
        object display = DisplayFields(h);
        h.Main.ApplyUIMode(UIMode.Radio);

        Assert.True(h.Countdown!.IsEnabled);
        Assert.Equal(Visibility.Visible, h.RadioControls.Visibility);
        AssertNoRadioHome(h);
        Assert.Same(display, DisplayFields(h));   // and the display is not built again from a radio that has gone

        transport.Reconnect();
        Layout.Drain();
        Assert.Equal(Visibility.Visible, h.Fields.Visibility);
        h.AssertMeters(open: true);
        AssertRadioButtons(h, Visibility.Visible, Visibility.Visible);
        Assert.NotSame(display, DisplayFields(h));
    });

    /// <summary>A Disconnect that failed leaves the radio there: leaving Logging mode still brings its fields.</summary>
    [Fact]
    public void Leaving_Logging_mode_with_the_radio_still_there_shows_its_fields() => RunWithARadio(h =>
    {
        GiveCaps(h, true);
        RadioIs(h, connected: true);
        TearDownAndThrow(h);
        h.Main.ApplyUIMode(UIMode.Logging);
        h.Main.ApplyUIMode(UIMode.Radio);
        Assert.Equal(Visibility.Visible, h.Fields.Visibility);
    });

    private static void AssertNoRadioHome(Layout h)
    {
        Assert.Equal(Visibility.Collapsed, h.Fields.Visibility);
        Assert.Equal(Visibility.Collapsed, h.Meters.Visibility);
        Assert.Equal(Visibility.Collapsed, h.Panadapter.Visibility);
        AssertRadioButtons(h, Visibility.Collapsed, Visibility.Collapsed);
    }

    /// <summary>The frequency display's fields: a new set each time it is built for a radio.</summary>
    private static object DisplayFields(Layout h) => typeof(JJFlexWpf.Controls.FrequencyDisplay).GetField("_fields", Any)!.GetValue(h.FreqOut)!;

    // ── The radio goes between its power-on and the end of the connect (#1596) ──

    /// <summary>
    /// The end of a connect, on the word of a start that had succeeded. The
    /// window's constructor did not run, so it stops at the first control that
    /// is not there; the layout has been decided by then.
    /// </summary>
    private static void TheConnectEnds(Layout h)
    {
        try { h.Main.OnRadioStarted(); }
        catch (NullReferenceException) { }
        Layout.Drain();
    }

    /// <param name="heard">Whether the window has been told of the drop before the connect ends, or hears of it after.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_drop_before_the_connect_ends_is_not_undone_by_its_end(bool heard) => RunOnTheAir((h, transport) =>
    {
        if (heard) Falls(transport); else transport.Fall();
        TheConnectEnds(h);
        Assert.False(h.Rig.IsConnected);
        Assert.True(h.Countdown?.IsEnabled ?? false);
        AssertNoRadioHome(h);
        h.Call("HomeWaitsForPowerOn");   // the end of the same step
        Assert.Equal(Lexicon.Get("connect.home.status_ready_no_radio"), ((System.Windows.Controls.TextBlock)Get(h, "StatusText")!).Text);

        PowersOn(h);                     // its power-on notice was still on its way
        AssertNoRadioHome(h);

        TheWaitEnds(h);
        Assert.True(h.Main.InRescueMode);

        transport.Reconnect();
        Layout.Drain();
        Assert.False(h.Main.InRescueMode);
        Assert.Equal(Visibility.Visible, h.Fields.Visibility);
        AssertRadioButtons(h, Visibility.Visible, Visibility.Visible);
    });

    /// <summary>The page was up when he chose the radio: the end of a connect that lost it again leaves the page.</summary>
    [Fact]
    public void A_connect_from_the_page_that_loses_its_radio_leaves_the_page() => RunOnTheAir((h, transport) =>
    {
        Put(h, "_rescueMode", true);
        h.Main.ApplyUIMode(UIMode.Radio);
        transport.Fall();
        TheConnectEnds(h);
        Assert.True(h.Main.InRescueMode);
        Assert.Equal(Visibility.Visible, h.RescuePage.Visibility);
        Assert.Equal(Visibility.Collapsed, h.RadioControls.Visibility);
    });

    /// <summary>Control: the radio is there at the end of the connect, and Home is given back as ever.</summary>
    [Fact]
    public void A_connect_that_ends_with_its_radio_there_ends_the_wait() => RunOnTheAir((h, transport) =>
    {
        h.Call("RestoreNoRadioShell");
        Assert.True(h.Countdown!.IsEnabled);
        TheConnectEnds(h);
        Assert.False(h.Countdown.IsEnabled);
        Assert.Equal(Visibility.Visible, h.Fields.Visibility);
    });

    // ── A power-on notice after the drop, and the connect's summing up (#1596) ──

    /// <summary>
    /// The radio's own power-on notice, to its end: this Home has what the whole
    /// of that road touches, and nothing thrown on the way is let pass.
    /// </summary>
    internal static void PowersOnToTheEnd(Layout h)
    {
        foreach (string field in new[] { "StatusPower", "StatusMemory" })
            Put(h, field, new System.Windows.Controls.TextBlock());
        Put(h, "_brailleEngine", new BrailleStatusEngine());
        var notice = (Delegate)typeof(FlexBase).GetField("PowerStatus", Any)!.GetValue(h.Rig)!;
        notice.DynamicInvoke(h.Rig, true);
    }

    private static string Status(Layout h) => ((System.Windows.Controls.TextBlock)Get(h, "StatusText")!).Text;

    /// <summary>The briefing is the process's own: each test opens the flight of its connect, and leaves none open.</summary>
    internal static void DuringAConnect(Action body)
    {
        Assert.False(ConnectBriefing.Current.InFlight);
        ConnectBriefing.Current.RadioChosen();
        try { body(); }
        finally
        {
            ConnectBriefing.Current.RadioGone();
            ConnectBriefing.Current.FlowEndedWithoutRadio();
            Assert.False(ConnectBriefing.Current.InFlight);
        }
    }

    /// <summary>Said between now and the moment the connect's delayed summing up has had its turn.</summary>
    private static List<string> SaidWhileItIsSummedUp(Action first) => FrequencyRowRig.Said(() =>
    {
        first();
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(2.5); Thread.Sleep(20))
            Layout.Drain();
    });

    /// <summary>The summing up as it would open for this radio, up to its slice count.</summary>
    private static string TheLead(Layout h) => Lexicon.Get("connect.briefing.lead_no_slices",
        ("model", h.Rig.RadioModel), ("connType", Lexicon.Get("connect.home.link_local"))).TrimEnd('.', ' ');

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_power_on_notice_after_the_drop_says_nothing_of_a_connected_radio(bool heard) => RunOnTheAir((h, transport) => DuringAConnect(() =>
    {
        if (heard) Falls(transport); else transport.Fall();
        var said = SaidWhileItIsSummedUp(() =>
        {
            PowersOnToTheEnd(h);
            Assert.False(ConnectBriefing.Current.InFlight);   // not even begun
        });
        Assert.Equal("On", ((System.Windows.Controls.TextBlock)Get(h, "StatusPower")!).Text);   // it ran its road
        Assert.Equal(Lexicon.Get("connect.home.status_ready_no_radio"), Status(h));
        Assert.DoesNotContain(said, s => s.Contains(TheLead(h), StringComparison.Ordinal));
        Assert.False(ConnectBriefing.Current.InFlight);   // over, so Home speaks for itself again
        Assert.True(h.Countdown!.IsEnabled);
        AssertNoRadioHome(h);
    }));

    /// <summary>The radio powered on and went in the second and a half before the connect is summed up.</summary>
    [Fact]
    public void A_connect_is_not_summed_up_when_its_radio_has_gone_meanwhile() => RunOnTheAir((h, transport) => DuringAConnect(() =>
    {
        var said = SaidWhileItIsSummedUp(() =>
        {
            PowersOnToTheEnd(h);
            Assert.Equal(Lexicon.Get("connect.home.status_power_on"), Status(h));
            Assert.True(ConnectBriefing.Current.InFlight);
            Falls(transport);
        });
        Assert.DoesNotContain(said, s => s.Contains(TheLead(h), StringComparison.Ordinal));
        Assert.False(ConnectBriefing.Current.InFlight);
        Assert.Equal(Lexicon.Get("connect.home.status_ready_no_radio"), Status(h));
    }));

    /// <summary>Summed up, but parked behind a startup notice the operator was reading when the radio went.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_summing_up_parked_behind_a_notice_is_dropped_when_the_radio_goes(bool goes) => RunOnTheAir((h, transport) => DuringAConnect(() =>
    {
        Put(h, "_pendingSettle", ((string, string?)?)("the lead", null));
        if (goes) Falls(transport);
        var said = FrequencyRowRig.Said(() => h.Call("ReplayParkedBringUp"));
        Assert.Equal(!goes, said.Any(s => s.Contains("the lead", StringComparison.Ordinal)));
        Assert.False(ConnectBriefing.Current.InFlight);
    }));

    /// <summary>Control: the radio is there, so the line says it and the connect is summed up.</summary>
    [Fact]
    public void A_power_on_with_its_radio_there_says_so_and_is_summed_up() => RunOnTheAir((h, _) => DuringAConnect(() =>
    {
        var said = SaidWhileItIsSummedUp(() => PowersOnToTheEnd(h));
        Assert.Equal(Lexicon.Get("connect.home.status_power_on"), Status(h));
        Assert.Contains(said, s => s.Contains(TheLead(h), StringComparison.Ordinal));
        Assert.False(ConnectBriefing.Current.InFlight);
    }));

    /// <summary>A drop can come under a dialog or another program, and must not take the operator out of it.</summary>
    [Fact]
    public void A_drop_while_Home_has_no_focus_takes_none() => RunOnTheAir((h, transport) =>
    {
        HomeHasFocus(h, false);
        Falls(transport);
        TheWaitEnds(h);
        Assert.Equal(Visibility.Visible, h.RescuePage.Visibility);
        Assert.False(FocusAskedOnTheFrequencyDisplay(h));
        Assert.False(FocusAskedOnConnect(h));
    });

    /// <summary>A profile import calls the radio off while it stays connected: that is no drop.</summary>
    [Fact]
    public void A_profile_imports_power_off_leaves_Home_as_it_is() => RunOnTheAir((h, transport) =>
    {
        // The import's own road, up to the point where it sends its file.
        typeof(FlexBase).GetField("_importPowerOffPending", Any)!.SetValue(h.Rig, 1);
        var notice = (Delegate)typeof(FlexBase).GetField("PowerStatus", Any)!.GetValue(h.Rig)!;
        try { notice.DynamicInvoke(h.Rig, false); }
        catch (TargetInvocationException) { /* controls this window never built */ }
        Assert.False(PowerOn(h));
        Layout.Drain();
        AssertRadioButtons(h, Visibility.Visible, Visibility.Visible);
        Assert.False(h.Countdown?.IsEnabled ?? false);

        // It really drops while it is off: a drop like any other.
        Falls(transport);
        Assert.True(h.Countdown!.IsEnabled);
    });

    /// <summary>A connect that fails before the radio was ever on is the connect's own to report.</summary>
    [Fact]
    public void A_radio_that_falls_before_it_was_on_changes_nothing() => RunOnTheAir((h, transport) =>
    {
        // The start of a connect: the window is told of the radio before it starts.
        h.Main.UnwireRadioEvents();
        h.Call("CancelRescueCountdown");
        Call(h, "RestoreConnectedHomeLayout");
        try
        {
            h.Main.WireRadioEvents();
            Falls(transport);
            Assert.False(h.Countdown!.IsEnabled);
            Assert.Equal(Visibility.Visible, h.Fields.Visibility);
            TheWaitEnds(h);
            Assert.False(h.Main.InRescueMode);
        }
        finally
        {
            // The start of a connect opened the process's one briefing: leave none open for the next class.
            ConnectBriefing.Current.RadioGone();
            ConnectBriefing.Current.FlowEndedWithoutRadio();
            Assert.False(ConnectBriefing.Current.InFlight);
        }
    });

    /// <summary>The key falls with the connection exactly as before: once, and said.</summary>
    [Fact]
    public void A_drop_while_transmitting_releases_the_key_and_says_so() => RunOnTheAir((h, transport) =>
    {
        var ptt = new PttSafetyController(() => h.Rig, () => PowerOn(h),
            new PttConfig { ChirpEnabled = false, SpeechEnabled = false });
        Put(h, "_pttController", ptt);
        try
        {
            h.Call("ToggleTransmit");
            Assert.True(ptt.IsTransmitting);
            int listening = TimesSubscribed(h, "TransmitChangeHandler");
            Assert.True(listening > 0);
            Falls(transport);
            Assert.Equal(PttSafetyController.PttState.Idle, ptt.State);
            Assert.Equal(1, ScreenReaderOutput.RecentMessages.Count(m => m == Lexicon.Get("connect.drop.transmit_released")));
            Assert.True(h.Countdown!.IsEnabled);
            Assert.Equal(listening, TimesSubscribed(h, "TransmitChangeHandler"));   // the radio's own end of a transmission still reaches the window
        }
        finally
        {
            if (ptt.IsTransmitting) ptt.EscapeUnlock();
            ptt.Dispose();
        }
    });

    /// <summary>He disconnects a radio that has dropped: the page is up at once, as for any Disconnect.</summary>
    [Fact]
    public void His_own_disconnect_during_the_wait_puts_the_page_up_at_once() => RunOnTheAir((h, transport) =>
    {
        Falls(transport);
        PressDisconnect(h);
        Assert.True(h.Main.InRescueMode);
        Assert.False(h.Countdown!.IsEnabled);
    });
}
