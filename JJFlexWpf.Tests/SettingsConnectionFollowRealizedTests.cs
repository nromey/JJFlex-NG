using System;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Controls;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Settings following the radio, from the notification to the words on the
/// tabs (#1355 repair 2, Codex's check B1 to B4): the real dialog, realized,
/// holding a vendored radio with no connection behind it; the radio's own
/// <see cref="FlexBase.ConnectionStateChanged"/> raised; the dispatcher
/// pumped; and the controls the operator meets read back.
/// </summary>
/// <remarks>
/// <b>WINDOW-BUILDING. Run it ONLY through <c>tools/deskrun</c>, alone, named
/// in the filter, never in a plain <c>dotnet test</c> and never in the merge
/// filter's windowless list.</b> It constructs and shows the production
/// Settings window (off screen, not activated, on deskrun's hidden desktop).
/// Nothing keys and nothing connects: the radios are
/// <see cref="ReportingRadio"/>s, whose transport writes nowhere.
/// </remarks>
public sealed class SettingsConnectionFollowRealizedTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    /// <summary>A vendored radio with a serial, connected or not as FlexBase reports it.</summary>
    private static ReportingRadio RadioWithSerial(string serial, bool connected)
    {
        var radio = new ReportingRadio();
        typeof(Radio).GetField("_serial", Any)!.SetValue(radio.Radio, serial);
        SetConnected(radio, connected);
        return radio;
    }

    private static ReportingRadio Named(ReportingRadio radio, string nickname)
    {
        typeof(Radio).GetField("_nickname", Any)!.SetValue(radio.Radio, nickname);
        return radio;
    }

    private static void SetConnected(ReportingRadio radio, bool connected) =>
        typeof(FlexBase).GetField("_IsConnected", Any)!.SetValue(radio.Rig, connected);

    /// <summary>The radio's own notification, as FlexBase raises it, then the dispatcher pumped.</summary>
    private static void Notify(ReportingRadio radio, bool connected)
    {
        SetConnected(radio, connected);
        var listeners = (Delegate?)typeof(FlexBase).GetField("ConnectionStateChanged", Any)!.GetValue(radio.Rig);
        Assert.True(listeners != null, "Settings is not listening to the radio; nothing below would be measured.");
        listeners!.DynamicInvoke(connected);
        UiThread.Drain();
    }

    private static SettingsDialog Open(FlexBase rig) =>
        new SettingsDialog(new PttConfig(), 10, 1, licenseConfig: null, audioConfig: new AudioOutputConfig()) { Rig = rig };

    private static T Named<T>(Window window, string name) where T : class =>
        window.FindName(name) as T ?? throw new InvalidOperationException(name + " not found");

    private static string PortName(TextBox box) => AutomationProperties.GetName(box);

    /// <summary>
    /// The operator's drafts on the Network and Radio Setup tabs: TCP 5000,
    /// the separate-ports tick, a fixed address, and a radio name typed and
    /// left by Tab.
    /// </summary>
    private static void MakeDrafts(SettingsDialog dialog)
    {
        Named<TextBox>(dialog, "PortForwardTcpBox").Text = "5000";
        Named<CheckBox>(dialog, "PortForwardSeparatePortsCheck").IsChecked = true;

        var address = Named<StaticIpControl>(dialog, "SetupStaticIpControl");
        address.StaticRadio.IsChecked = true;
        address.IpBox.Text = "192.168.1.50";
        address.GatewayBox.Text = "192.168.1.1";
        address.NetmaskBox.Text = "255.255.255.0";

        Assert.True(dialog.SelectTabByHeader("Radio Setup"), "no Radio Setup tab");
        UiThread.Drain();
        var name = Named<TextBox>(dialog, "SetupRadioNameBox");
        Keyboard.Focus(name);
        UiThread.Drain();
        Assert.True(name.IsKeyboardFocusWithin, "focus never reached the name box, so the typed-name path is not exercised");
        name.Text = "Shack";
        Keyboard.Focus(Named<Button>(dialog, "SetupApplyNameButton"));   // Tab away
        UiThread.Drain();
        Assert.False(name.IsKeyboardFocusWithin);
    }

    [Fact]
    public void A_drop_and_a_reconnect_of_the_same_radio_keep_every_draft_and_the_port_words_follow()
    {
        using var radio = RadioWithSerial("1234-5678", connected: true);

        var outcome = UiThread.RunWithTimeout(() =>
        {
            var dialog = Open(radio.Rig);
            using var realized = RealizedDialog.Realize(dialog, Sweep.Strategy);
            UiThread.Drain();
            MakeDrafts(dialog);
            var tcp = Named<TextBox>(dialog, "PortForwardTcpBox");
            var udp = Named<TextBox>(dialog, "PortForwardUdpBox");
            var separate = Named<CheckBox>(dialog, "PortForwardSeparatePortsCheck");
            var address = Named<StaticIpControl>(dialog, "SetupStaticIpControl");
            var name = Named<TextBox>(dialog, "SetupRadioNameBox");

            Notify(radio, connected: false);
            var dropped = (Tcp: tcp.Text, Separate: separate.IsChecked == true, TcpName: PortName(tcp),
                Static: address.StaticRadio.IsChecked == true, Ip: address.IpBox.Text, Gateway: address.GatewayBox.Text,
                Mask: address.NetmaskBox.Text, Name: name.Text);
            string droppedExpected = SettingsDialog.ShownPortFieldWords(false, true, true, true).TcpName;

            Notify(radio, connected: true);
            var back = (Tcp: tcp.Text, Separate: separate.IsChecked == true, TcpName: PortName(tcp),
                Static: address.StaticRadio.IsChecked == true, Ip: address.IpBox.Text, Name: name.Text,
                Edited: (bool)typeof(SettingsDialog).GetField("_setupNameEdited", Any)!.GetValue(dialog)!);
            string backExpected = SettingsDialog.ShownPortFieldWords(true, true,
                SettingsDialog.PortBoxReported(radio.Rig.PortForwardingTcpPort, tcp.Text),
                SettingsDialog.PortBoxReported(radio.Rig.PortForwardingUdpPort, udp.Text)).TcpName;

            return (realized.LoadedFired, dropped, droppedExpected, back, backExpected);
        }, TimeSpan.FromSeconds(60));

        Assert.True(outcome.LoadedFired, "Loaded never fired, so Settings never started following and this proves nothing.");
        // The two word sets differ here, so following the connection is a visible change.
        Assert.NotEqual(outcome.droppedExpected, outcome.backExpected);

        Assert.Equal("5000", outcome.dropped.Tcp);
        Assert.True(outcome.dropped.Separate);
        Assert.Equal(outcome.droppedExpected, outcome.dropped.TcpName);
        Assert.True(outcome.dropped.Static);
        Assert.Equal("192.168.1.50", outcome.dropped.Ip);
        Assert.Equal("192.168.1.1", outcome.dropped.Gateway);
        Assert.Equal("255.255.255.0", outcome.dropped.Mask);
        Assert.Equal("Shack", outcome.dropped.Name);

        Assert.Equal("5000", outcome.back.Tcp);
        Assert.True(outcome.back.Separate);
        Assert.Equal(outcome.backExpected, outcome.back.TcpName);
        Assert.True(outcome.back.Static);
        Assert.Equal("192.168.1.50", outcome.back.Ip);
        Assert.Equal("Shack", outcome.back.Name);
        Assert.True(outcome.back.Edited, "the typed name is no longer waiting for OK or Apply");
    }

    [Fact]
    public void Control_when_Settings_follows_a_different_radio_none_of_the_drafts_comes_along()
    {
        using var first = RadioWithSerial("1234-5678", connected: true);
        using var second = RadioWithSerial("9999-0000", connected: true);
        var before = CheckYourAudioDialog.RigSource;

        try
        {
            var outcome = UiThread.RunWithTimeout(() =>
            {
                var dialog = Open(first.Rig);
                using var realized = RealizedDialog.Realize(dialog, Sweep.Strategy);
                UiThread.Drain();
                MakeDrafts(dialog);

                // The main window now holds another radio; the first one's drop is what Settings hears.
                CheckYourAudioDialog.RigSource = () => second.Rig;
                Notify(first, connected: false);

                var address = Named<StaticIpControl>(dialog, "SetupStaticIpControl");
                return (realized.LoadedFired,
                    Tcp: Named<TextBox>(dialog, "PortForwardTcpBox").Text,
                    Static: address.StaticRadio.IsChecked == true,
                    Ip: address.IpBox.Text,
                    Name: Named<TextBox>(dialog, "SetupRadioNameBox").Text,
                    Edited: (bool)typeof(SettingsDialog).GetField("_setupNameEdited", Any)!.GetValue(dialog)!,
                    Held: typeof(SettingsDialog).GetField("_rig", Any)!.GetValue(dialog));
            }, TimeSpan.FromSeconds(60));

            Assert.True(outcome.LoadedFired, "Loaded never fired, so Settings never started following and this proves nothing.");
            Assert.Same(second.Rig, outcome.Held);
            Assert.NotEqual("5000", outcome.Tcp);
            Assert.False(outcome.Static);
            Assert.Equal("", outcome.Ip);
            Assert.NotEqual("Shack", outcome.Name);
            Assert.False(outcome.Edited);
        }
        finally
        {
            CheckYourAudioDialog.RigSource = before;
        }
    }

    /// <summary>
    /// Repair 6, Codex's recheck of round 4: the Network tab's Test network
    /// is running, held by the dialog's seam, when the radio drops. The
    /// result line stopped saying the test was running only when another
    /// action wrote it. Now the drop's own notification puts it back to its
    /// idle state (empty, as the tab opens), the reconnect leaves it there,
    /// and the test's end, once Settings shows its radio connected again, is
    /// shown. Positive control: Radio Setup's step 6 line changes at the drop.
    /// </summary>
    [Fact]
    public void A_drop_during_a_network_test_takes_the_running_words_off_the_result_line()
    {
        using var radio = RadioWithSerial("1234-5678", connected: true);

        var outcome = UiThread.RunWithTimeout(() =>
        {
            var dialog = Open(radio.Rig);
            using var realized = RealizedDialog.Realize(dialog, Sweep.Strategy);
            UiThread.Drain();
            var held = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            dialog.NetworkTestForTests = _ => held.Task;
            var result = Named<TextBlock>(dialog, "NetworkDiagnosticResultText");
            var check = Named<TextBlock>(dialog, "SetupCheckStatus");

            object line = typeof(SettingsDialog).GetProperty("NetworkTabTestLine", Any)!.GetValue(dialog)!;
            object words = typeof(SettingsDialog).GetField("NetworkTabTestWords", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            var flow = (System.Threading.Tasks.Task)typeof(SettingsDialog).GetMethod("RunNetworkTestFlow", Any)!
                .Invoke(dialog, new[] { line, words })!;
            UiThread.Drain();
            string running = result.Text;
            string checkBefore = check.Text;
            bool heldThen = !flow.IsCompleted;

            Notify(radio, connected: false);
            string afterDrop = result.Text;
            string checkAfterDrop = check.Text;

            Notify(radio, connected: true);
            string afterReconnect = result.Text;

            held.SetResult(new FlexBase.NetworkTestRun(Radios.SmartLink.NetworkTestGateAnswer.Run, "1234-5678",
                Radios.SmartLink.DiagnosticPairing.None,
                new Radios.SmartLink.NetworkDiagnosticReport { RadioSerial = "1234-5678", ErrorDetail = "no answer in the wait" }));
            UiThread.Drain();
            bool ended = flow.IsCompleted;
            if (ended) flow.GetAwaiter().GetResult();

            return (realized.LoadedFired, heldThen, running, checkBefore, afterDrop, checkAfterDrop, afterReconnect,
                ended, Final: result.Text);
        }, TimeSpan.FromSeconds(60));

        Assert.True(outcome.LoadedFired, "Loaded never fired, so Settings never started following and this proves nothing.");
        Assert.True(outcome.heldThen, "the test was never held, so the drop did not happen during it");
        Assert.Equal(Lexicon.Get("settings.network.probing"), outcome.running);
        Assert.NotEqual(outcome.checkBefore, outcome.checkAfterDrop);   // positive control: the follow ran at the drop
        Assert.Equal("", outcome.afterDrop);
        Assert.Equal("", outcome.afterReconnect);
        Assert.True(outcome.ended);
        Assert.Equal(Lexicon.Get("settings.network.probe_incomplete", ("detail", "no answer in the wait")), outcome.Final);
    }

    /// <summary>Start the real test flow on a host's own line with that host's words, held by the seam.</summary>
    private static System.Threading.Tasks.Task StartTest(SettingsDialog dialog, bool setupHost)
    {
        object line = typeof(SettingsDialog).GetProperty(setupHost ? "SetupTestLine" : "NetworkTabTestLine", Any)!.GetValue(dialog)!;
        object words = typeof(SettingsDialog).GetField(setupHost ? "SetupTestWords" : "NetworkTabTestWords",
            BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        return (System.Threading.Tasks.Task)typeof(SettingsDialog).GetMethod("RunNetworkTestFlow", Any)!
            .Invoke(dialog, new[] { line, words })!;
    }

    /// <summary>
    /// Repair 7, Codex's recheck of round 6, his probe made permanent: a test
    /// is running, held, when the operator presses Copy report. Deskrun's job
    /// denies the clipboard, so the real handler takes its real failure door
    /// and writes its receipt; nothing reaches the clipboard. Then the radio
    /// drops (its own notification, the real follow) and the held test ends
    /// with its result withheld. The receipt survives both: until this round
    /// the receipt was written past the line's owner, so the test still owned
    /// the line and its retirement at the drop erased the receipt.
    /// </summary>
    [Fact]
    public void A_Copy_report_receipt_written_during_a_test_survives_the_drop_and_the_test_s_end()
    {
        using var radio = RadioWithSerial("1234-5678", connected: true);

        var outcome = UiThread.RunWithTimeout(() =>
        {
            var dialog = Open(radio.Rig);
            using var realized = RealizedDialog.Realize(dialog, Sweep.Strategy);
            UiThread.Drain();
            var held = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            dialog.NetworkTestForTests = _ => held.Task;
            var result = Named<TextBlock>(dialog, "NetworkDiagnosticResultText");

            var flow = StartTest(dialog, setupHost: false);
            UiThread.Drain();
            string running = result.Text;
            bool heldThen = !flow.IsCompleted;

            typeof(SettingsDialog).GetMethod("CopyNetworkReportButton_Click", Any)!.Invoke(dialog, new object?[] { null, null });
            UiThread.Drain();
            string receipt = result.Text;

            Notify(radio, connected: false);
            string afterDrop = result.Text;

            held.SetException(new InvalidOperationException("the session closed"));
            UiThread.Drain();
            bool ended = flow.IsCompleted;
            if (ended) flow.GetAwaiter().GetResult();

            return (realized.LoadedFired, heldThen, running, receipt, afterDrop, ended, Final: result.Text);
        }, TimeSpan.FromSeconds(60));

        Assert.True(outcome.LoadedFired, "Loaded never fired, so Settings never started following and this proves nothing.");
        Assert.True(outcome.heldThen, "the test was never held, so the receipt was not written during it");
        Assert.Equal(Lexicon.Get("settings.network.probing"), outcome.running);

        // The copy failure's own words, around whatever message the clipboard refusal carried.
        const string marker = "\u0001";
        string[] around = Lexicon.Get("settings.network.copy_failed", ("message", marker)).Split(marker);
        Assert.True(outcome.receipt.StartsWith(around[0], StringComparison.Ordinal)
                    && outcome.receipt.EndsWith(around[1], StringComparison.Ordinal)
                    && outcome.receipt.Length > around[0].Length + around[1].Length,
            "the Copy handler did not take its failure door, so this run is not deskrun's: " + outcome.receipt);

        Assert.Equal(outcome.receipt, outcome.afterDrop);
        Assert.True(outcome.ended);
        Assert.Equal(outcome.receipt, outcome.Final);
    }

    /// <summary>
    /// Repair 7, Codex's recommendation on round 6: Radio Setup's step 6 check
    /// is running, held, when Settings follows a reconnect of the same radio
    /// (a new radio object, the same serial). The whole Radio Setup refresh
    /// runs, and step 6 keeps its running words, as the Network tab's line
    /// does; the check's own end is then shown there. Until this round the
    /// refresh wrote the radio's last check over the running words.
    /// </summary>
    [Fact]
    public void On_a_reconnect_of_the_same_radio_step_6_keeps_saying_its_check_is_running()
    {
        using var first = RadioWithSerial("1234-5678", connected: true);
        using var reconnected = RadioWithSerial("1234-5678", connected: true);
        var before = CheckYourAudioDialog.RigSource;

        try
        {
            var outcome = UiThread.RunWithTimeout(() =>
            {
                var dialog = Open(first.Rig);
                using var realized = RealizedDialog.Realize(dialog, Sweep.Strategy);
                UiThread.Drain();
                var held = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
                dialog.NetworkTestForTests = _ => held.Task;
                var check = Named<TextBlock>(dialog, "SetupCheckStatus");
                string beforeTest = check.Text;

                var flow = StartTest(dialog, setupHost: true);
                UiThread.Drain();
                string running = check.Text;
                bool heldThen = !flow.IsCompleted;

                CheckYourAudioDialog.RigSource = () => reconnected.Rig;
                Notify(first, connected: false);
                bool followed = ReferenceEquals(typeof(SettingsDialog).GetField("_rig", Any)!.GetValue(dialog), reconnected.Rig);
                string afterReconnect = check.Text;

                held.SetResult(new FlexBase.NetworkTestRun(Radios.SmartLink.NetworkTestGateAnswer.Run, "1234-5678",
                    Radios.SmartLink.DiagnosticPairing.None,
                    new Radios.SmartLink.NetworkDiagnosticReport { RadioSerial = "1234-5678", ErrorDetail = "no answer in the wait" }));
                UiThread.Drain();
                bool ended = flow.IsCompleted;
                if (ended) flow.GetAwaiter().GetResult();

                return (realized.LoadedFired, beforeTest, heldThen, running, followed, afterReconnect, ended, Final: check.Text);
            }, TimeSpan.FromSeconds(60));

            Assert.True(outcome.LoadedFired, "Loaded never fired, so Settings never started following and this proves nothing.");
            Assert.True(outcome.heldThen, "the check was never held, so the reconnect did not happen during it");
            string running = Lexicon.Get("settings.radio.check.running");
            Assert.Equal(running, outcome.running);
            Assert.NotEqual(running, outcome.beforeTest);     // the running words are the check's, not the step's
            Assert.True(outcome.followed, "Settings never followed the reconnect, so the refresh never ran");
            Assert.Equal(running, outcome.afterReconnect);
            Assert.True(outcome.ended);
            Assert.Equal(Lexicon.Get("settings.radio.check.did_not_finish", ("detail", "no answer in the wait")), outcome.Final);
        }
        finally
        {
            CheckYourAudioDialog.RigSource = before;
        }
    }

    /// <summary>
    /// Repair 4, Codex's recheck: focus sits in the name box, nothing typed,
    /// when Settings follows a different radio. The box must show the new
    /// radio's name, not keep the old one's in a clean box (where the Apply
    /// name button would then send it to the new radio). With the same radio,
    /// a focused box is left alone, as before (the control).
    /// </summary>
    [Fact]
    public void A_different_radio_s_name_replaces_the_old_one_in_a_clean_box_even_with_focus_in_it()
    {
        using var first = Named(RadioWithSerial("1234-5678", connected: true), "Attic");
        using var second = Named(RadioWithSerial("9999-0000", connected: true), "Basement");
        // A reconnect of the first radio: a new radio object, the same serial,
        // and a name that differs only so a refill would be visible.
        using var reconnected = Named(RadioWithSerial("1234-5678", connected: true), "Attic again");
        var before = CheckYourAudioDialog.RigSource;

        try
        {
            var outcome = UiThread.RunWithTimeout(() =>
            {
                var dialog = Open(first.Rig);
                using var realized = RealizedDialog.Realize(dialog, Sweep.Strategy);
                UiThread.Drain();
                Assert.True(dialog.SelectTabByHeader("Radio Setup"), "no Radio Setup tab");
                UiThread.Drain();
                var name = Named<TextBox>(dialog, "SetupRadioNameBox");
                string atOpen = name.Text;
                Keyboard.Focus(name);
                UiThread.Drain();
                bool focused = name.IsKeyboardFocusWithin;

                // Control first: a reconnect of the same radio is followed, focus
                // in the box, nothing typed; the focused box is left alone.
                CheckYourAudioDialog.RigSource = () => reconnected.Rig;
                Notify(first, connected: false);
                bool followedReconnect = ReferenceEquals(
                    typeof(SettingsDialog).GetField("_rig", Any)!.GetValue(dialog), reconnected.Rig);
                string sameRadio = name.Text;

                // Then the main window holds the other radio.
                CheckYourAudioDialog.RigSource = () => second.Rig;
                Notify(reconnected, connected: true);
                return (realized.LoadedFired, atOpen, focused, followedReconnect, sameRadio,
                    StillFocused: name.IsKeyboardFocusWithin, After: name.Text,
                    Edited: (bool)typeof(SettingsDialog).GetField("_setupNameEdited", Any)!.GetValue(dialog)!,
                    Held: typeof(SettingsDialog).GetField("_rig", Any)!.GetValue(dialog));
            }, TimeSpan.FromSeconds(60));

            Assert.True(outcome.LoadedFired, "Loaded never fired, so Settings never started following and this proves nothing.");
            Assert.True(outcome.focused, "focus never reached the name box, so the focused refill is not exercised");
            Assert.Equal("Attic", outcome.atOpen);
            Assert.True(outcome.followedReconnect, "Settings never followed the reconnect, so the control proves nothing");
            Assert.Equal("Attic", outcome.sameRadio);
            Assert.Same(second.Rig, outcome.Held);
            Assert.True(outcome.StillFocused, "focus left the box, so the refill was not made with focus in it");
            Assert.Equal("Basement", outcome.After);
            Assert.False(outcome.Edited, "the refill was taken for typing");
        }
        finally
        {
            CheckYourAudioDialog.RigSource = before;
        }
    }
}
