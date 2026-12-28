using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using JJFlexWpf.Controls;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;
using UIMode = JJFlexWpf.MainWindow.UIMode;

namespace JJFlexWpf.Tests;

/// <summary>
/// Actual disconnect/restore methods and actual meters toggle, without a Window,
/// radio, keyboard hook or presentation source. MainWindow's constructor installs
/// global hooks, so use the uninitialized-host precedent in DialogTransmitKeysTests
/// and supply real unhosted controls only. No remembered meters field is set here.
/// QuietRun and TestSettingsRoot must both have succeeded before constructing any
/// control. This tests layout, not physical Tab navigation or screen-reader delivery.
/// </summary>
public sealed class MetersReconnectTests
{
    // Four cases, Classic and Modern by either route, until the tuning modes
    // went (#1430); the radio keys are one state now.
    [Theory]
    [InlineData(false, UIMode.Radio)]
    [InlineData(true, UIMode.Radio)]
    public void Open_meters_return_silently_by_either_reconnect_route(bool rescue, UIMode mode)
        => Run(h =>
        {
            h.Main.ApplyUIMode(mode);
            h.Toggle(open: true);
            h.Drop();
            if (rescue) h.Rescue();
            h.Reconnect();
            h.AssertMeters(open: true);
            Assert.Equal(Visibility.Visible, h.Fields.Visibility);
            Assert.Equal(Visibility.Collapsed, h.Panadapter.Visibility);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Closed_meters_stay_closed(bool rescue)
        => Run(h =>
        {
            h.Toggle(open: true);
            h.Toggle(open: false);
            h.Drop();
            if (rescue) h.Rescue();
            h.Reconnect();
            h.AssertMeters(open: false);
        });

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 1)]
    [InlineData(true, true, 1)]
    [InlineData(false, true, 2)]
    [InlineData(true, true, 2)]
    public void Ctrl_M_while_gone_preserves_the_pre_disconnect_choice(bool rescue, bool initiallyOpen, int presses)
        => Run(h =>
        {
            if (initiallyOpen) h.Toggle(open: true);
            h.Drop();
            if (rescue) h.Rescue();
            for (int i = 0; i < presses; i++) h.ToggleDisconnected();
            if (rescue) h.Main.ApplyUIMode(h.Main.ActiveUIMode); // rescue hides it again
            h.Reconnect();
            h.AssertMeters(open: initiallyOpen);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Repeated_disconnect_and_rescue_collapses_keep_the_original_choice(bool rescue)
        => Run(h =>
        {
            h.Toggle(open: true);
            h.Drop();
            h.Drop();
            if (rescue)
            {
                h.Rescue();
                h.Main.ApplyUIMode(UIMode.Radio);
            }
            h.Reconnect();
            h.AssertMeters(open: true);
        });

    [Fact]
    public void A_mode_change_during_grace_does_not_reopen_the_hidden_meters()
        => Run(h =>
        {
            h.Toggle(open: true);
            h.Drop();
            h.Main.ApplyUIMode(UIMode.Radio);
            Assert.Equal(Visibility.Collapsed, h.Meters.Visibility);
            h.Reconnect();
            h.AssertMeters(open: true);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Each_disconnect_takes_a_fresh_choice_and_fields_preference_still_applies(bool rescue)
        => Run(h =>
        {
            h.Main.FieldsPanelUserVisible = false;
            h.Toggle(open: true);
            h.Drop();
            if (rescue) h.Rescue();
            h.Reconnect();
            h.AssertMeters(open: true);
            Assert.Equal(Visibility.Collapsed, h.Fields.Visibility);
            h.Toggle(open: false);
            h.Drop();
            if (rescue) h.Rescue();
            h.Reconnect();
            h.AssertMeters(open: false);
            Assert.Equal(Visibility.Collapsed, h.Fields.Visibility);
            Assert.Equal(Visibility.Collapsed, h.Panadapter.Visibility);
        });

    [Fact]
    public void A_cold_connect_and_startup_rescue_do_not_invent_an_open_panel()
        => Run(h =>
        {
            h.Reconnect();
            h.AssertMeters(open: false);
            h.Rescue();
            h.Main.ApplyUIMode(UIMode.Radio);
            h.Reconnect();
            h.AssertMeters(open: false);
        });

    [Fact]
    public void A_visible_but_folded_expander_keeps_its_state_without_a_new_expand_earcon()
        => Run(h =>
        {
            h.Toggle(open: true);
            h.Expander.IsExpanded = false; // the operator folds the header, not Ctrl+M
            int expanded = 0;
            h.Expander.Expanded += (_, _) => expanded++;
            h.Drop();
            h.Rescue();
            h.Reconnect();
            Assert.Equal(Visibility.Visible, h.Meters.Visibility);
            Assert.False(h.Expander.IsExpanded);
            Assert.Equal(0, expanded);
        });

    internal static void Run(Action<Layout> body)
    {
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var h = new Layout();
                body(h);
            }
            catch (Exception ex) { failure = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Unhosted layout test did not finish.");
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>Home's real panels, unhosted, over a real MainWindow whose constructor did not run. <see cref="DisconnectHomeTests"/> drives it too.</summary>
    internal sealed class Layout : IDisposable
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        public readonly MainWindow Main = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        public readonly MetersPanel Meters = new() { Visibility = Visibility.Collapsed };
        public readonly ScreenFieldsPanel Fields = new();
        public readonly Grid Panadapter = new() { Visibility = Visibility.Visible };
        private readonly StackPanel _rescue = new() { Visibility = Visibility.Collapsed };
        public readonly StackPanel RadioControls = new();
        public readonly Grid Logging = new();
        public readonly FrequencyDisplay FreqOut = new();
        public readonly Button ConnectButton = new();
        public readonly Button AntTune = new(), Transmit = new();
        public readonly ToggleButton TuneCarrier = new();
        public StackPanel RescuePage => _rescue;
        public FlexBase Rig => _fakeRig;
        private readonly FlexBase _fakeRig = (FlexBase)RuntimeHelpers.GetUninitializedObject(typeof(FlexBase));
        private readonly VerbosityLevel _oldVerbosity;
        private int _inputPosts, _focusReturns;
        public Expander Expander => (Expander)Meters.FindName("MetersExpander");

        public Layout()
        {
            Lexicon.Load(Lexicon.Partitions);
            _oldVerbosity = ScreenReaderOutput.CurrentVerbosity;
            ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
            Put("MetersPanel", Meters);
            Put("FieldsPanel", Fields);
            Put("PanadapterPanel", Panadapter);
            Put("RadioControlsPanel", RadioControls);
            Put("ContentArea", new Grid());
            Put("LoggingPanel", Logging);
            Put("RescuePanel", _rescue);
            Put("RescueConnectButton", ConnectButton);
            Put("AntennaTuneButton", AntTune);
            Put("TuneToggleButton", TuneCarrier);
            Put("TransmitButton", Transmit);
            Put("StatusText", new TextBlock());
            Put("FreqOut", FreqOut);
            Put("ReceiveLabel", new TextBlock());
            Put("SendLabel", new TextBlock());
            Put("ReceivedTextBox", new TextBox());
            Put("SentTextBox", new TextBox());
            Main.RigControl = _fakeRig;
            Main.FieldsPanelUserVisible = true;
            Main.ApplyUIMode(UIMode.Radio);
            Meters.ReturnFocusToFreqOut = () => _focusReturns++;
            Dispatcher.CurrentDispatcher.Hooks.OperationPosted += OnPosted;
            Assert.Null(PresentationSource.FromVisual(Meters));
            Assert.Null(Window.GetWindow(Meters));
            Assert.False(SystemWideKeys.Installed);
        }

        private void OnPosted(object? sender, DispatcherHookEventArgs e)
        {
            if (e.Operation.Priority == DispatcherPriority.Input) _inputPosts++;
        }

        public void Toggle(bool open)
        {
            int inputBefore = _inputPosts, returnBefore = _focusReturns;
            Main.ToggleMetersPanel(); // real panel TogglePanelVisibility, never a memory-field write
            AssertMeters(open);
            Assert.Equal(Lexicon.Get(open ? "audio.meters.panel.opened" : "audio.meters.panel.closed"),
                ScreenReaderOutput.RecentMessages.First());
            Assert.Equal(inputBefore + (open ? 1 : 0), _inputPosts);
            Assert.Equal(returnBefore + (open ? 0 : 1), _focusReturns);
            Drain(); // finish the operator's queued focus request before testing automatic restore
        }

        public void ToggleDisconnected()
        {
            int inputBefore = _inputPosts, returnBefore = _focusReturns;
            Main.ToggleMetersPanel();
            Assert.Equal(Visibility.Collapsed, Meters.Visibility);
            Assert.Equal("Meters aren't available when you aren't connected to a radio.",
                ScreenReaderOutput.RecentMessages.First());
            Assert.Equal(inputBefore, _inputPosts);
            Assert.Equal(returnBefore, _focusReturns);
        }

        public void Drop()
        {
            Call("RestoreNoRadioShell");
            Main.RigControl = null;
            Assert.Equal(Visibility.Collapsed, Meters.Visibility);
            Assert.Equal(Visibility.Collapsed, Fields.Visibility);
            Assert.Equal(Visibility.Collapsed, Panadapter.Visibility);
            Assert.True((bool)typeof(MainWindow).GetField("_disconnectShellUp", Any)!.GetValue(Main)!);
            var timer = (DispatcherTimer?)typeof(MainWindow).GetField("_rescueGraceTimer", Any)!.GetValue(Main);
            Assert.NotNull(timer); // proves the catch in RestoreNoRadioShell did not hide a fixture failure
            Assert.True(timer!.IsEnabled);
        }

        public void Rescue()
        {
            // Existing production entry sets rescue state and calls the same visibility
            // method as expiry. No manual _rescueMode or meters-memory assignment.
            Main.RigControl = null;
            Main.EnterRescueModeIfNoRadio();
            Assert.True(Main.InRescueMode);
            Assert.Equal(Visibility.Visible, _rescue.Visibility);
            Assert.Equal(Visibility.Collapsed, Meters.Visibility);
            Assert.Equal(Visibility.Collapsed, Fields.Visibility);
            Assert.Equal(Visibility.Collapsed, Panadapter.Visibility);
        }

        public void Reconnect()
        {
            Main.RigControl = _fakeRig;
            string marker = "meters reconnect marker " + Guid.NewGuid().ToString("N");
            ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
            Assert.Equal(marker, ScreenReaderOutput.RecentMessages.First());
            int inputBefore = _inputPosts, returnBefore = _focusReturns;
            IInputElement? focusBefore = Keyboard.FocusedElement;
            Main.ExitRescueMode();
            Drain();
            Assert.Equal(marker, ScreenReaderOutput.RecentMessages.First());
            Assert.Equal(inputBefore, _inputPosts);
            Assert.Equal(returnBefore, _focusReturns);
            Assert.Same(focusBefore, Keyboard.FocusedElement);
            Assert.False(Main.InRescueMode);
            Assert.Equal(Visibility.Collapsed, _rescue.Visibility);
            Assert.Null(PresentationSource.FromVisual(Meters));
            Assert.False(SystemWideKeys.Installed);
        }

        public void AssertMeters(bool open)
        {
            Assert.Equal(open ? Visibility.Visible : Visibility.Collapsed, Meters.Visibility);
            Assert.Equal(open, Expander.IsExpanded);
        }

        internal DispatcherTimer? Countdown => (DispatcherTimer?)typeof(MainWindow).GetField("_rescueGraceTimer", Any)!.GetValue(Main);

        private void Put(string name, object value) => typeof(MainWindow).GetField(name, Any)!.SetValue(Main, value);
        internal void Call(string name) => typeof(MainWindow).GetMethod(name, Any)!.Invoke(Main, null);
        internal static void Drain()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }

        public void Dispose()
        {
            Call("CancelRescueCountdown");
            Meters.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            // ScreenFieldsPanel builds this static subscription even before Loaded.
            NoiseCaptureNarrator.StateChanged -= (Action)typeof(ScreenFieldsPanel)
                .GetMethod("UpdateCaptureButtonLabel", Any)!.CreateDelegate(typeof(Action), Fields);
            Dispatcher.CurrentDispatcher.Hooks.OperationPosted -= OnPosted;
            ScreenReaderOutput.CurrentVerbosity = _oldVerbosity;
        }
    }
}
