using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using JJFlexWpf.Controls;
using JJFlexWpf.Tests.Infrastructure;
using JJFlexWpf.Dialogs;
using Radios;
using Xunit;
using Shown = JJFlexWpf.Dialogs.SettingsDialog.PortForwardShown;
using Step = JJFlexWpf.Dialogs.SettingsDialog.ConnectionFollowStep;

namespace JJFlexWpf.Tests;

/// <summary>
/// An open Settings window follows the radio connecting and disconnecting:
/// the Network tab and Radio Setup are refilled for the radio now current,
/// port fields the operator edited are kept with their snapshot, and nothing
/// refreshes during the port-forward commit or while an owned window (its
/// confirmation) is open.
/// </summary>
/// <remarks>
/// <b>Windowless and silent.</b> The test thread is MTA throughout. The radios
/// and the dialog are uninitialized objects (no constructor, no window, no
/// connection); repair 2's draft tests build the addressing control and bare
/// text boxes unhosted on a private STA thread, with no presentation source;
/// the rest is pure methods and source text. The route from a real
/// notification to the words on a real tab is
/// <c>SettingsConnectionFollowRealizedTests</c>, which builds the window and
/// runs only through <c>tools/deskrun</c>.
/// </remarks>
public sealed class SettingsConnectionFollowTests
{
    private static FlexBase Radio() => (FlexBase)RuntimeHelpers.GetUninitializedObject(typeof(FlexBase));

    [Fact]
    public void The_same_radio_with_the_same_connection_is_no_change()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var rig = Radio();
        Assert.Equal(Step.NoChange, SettingsDialog.NextConnectionStep(rig, true, rig, true, busy: false));
        Assert.Equal(Step.NoChange, SettingsDialog.NextConnectionStep(null, false, null, false, busy: true));
    }

    [Fact]
    public void A_drop_a_connect_or_a_new_radio_object_refreshes()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var held = Radio();
        var reconnected = Radio();
        Assert.Equal(Step.Refresh, SettingsDialog.NextConnectionStep(held, true, held, false, busy: false));      // the drop
        Assert.Equal(Step.Refresh, SettingsDialog.NextConnectionStep(held, false, null, false, busy: false));     // the radio closed
        Assert.Equal(Step.Refresh, SettingsDialog.NextConnectionStep(null, false, reconnected, true, busy: false)); // opened with no radio
        Assert.Equal(Step.Refresh, SettingsDialog.NextConnectionStep(held, false, reconnected, true, busy: false)); // a reconnect builds a new one
    }

    [Fact]
    public void A_change_during_the_commit_or_its_confirmation_waits()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var held = Radio();
        Assert.Equal(Step.Defer, SettingsDialog.NextConnectionStep(held, true, held, false, busy: true));
        Assert.Equal(Step.Defer, SettingsDialog.NextConnectionStep(held, true, Radio(), true, busy: true));
    }

    [Fact]
    public void Edited_port_fields_are_kept_whatever_forwarding_is_set_to()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var shown = new Shown(false, 4992, 4992);
        Assert.False(SettingsDialog.PortFieldsEdited(shown, false, "4992", "4992"));   // control: untouched
        Assert.True(SettingsDialog.PortFieldsEdited(shown, true, "4992", "4992"));     // checkbox
        Assert.True(SettingsDialog.PortFieldsEdited(shown, false, "25678", "4992"));   // a port typed with forwarding off
        Assert.True(SettingsDialog.PortFieldsEdited(shown, false, "4992", ""));        // a box emptied
        // PortForwardChanged, which decides what to send, ignores the typed
        // port while forwarding is off; keeping the fields must not.
        Assert.False(SettingsDialog.PortForwardChanged(shown, false, 25678, 4992, false, 4992, 4992));
        Assert.False(SettingsDialog.PortFieldsEdited(null, true, "1", "2"));          // nothing recorded, nothing to keep
    }

    // ── repair 2: the drafts ──

    [Fact]
    public void The_separate_ports_tick_is_part_of_the_draft()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var shown = new Shown(true, 4992, 4992);
        // Codex's B3: ticked, no number changed yet.
        Assert.True(SettingsDialog.PortFieldsEdited(shown, true, "4992", "4992", separateShown: false, separate: true));
        Assert.True(SettingsDialog.PortFieldsEdited(shown, true, "4992", "4992", separateShown: true, separate: false));
        Assert.False(SettingsDialog.PortFieldsEdited(shown, true, "4992", "4992", separateShown: true, separate: true));   // control
    }

    [Fact]
    public void A_draft_belongs_to_its_own_radio_and_to_none_other()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(SettingsDialog.DraftBelongsTo("1234-5678", "1234-5678"));   // a reconnect of the same radio
        Assert.False(SettingsDialog.DraftBelongsTo("1234-5678", "9999-0000"));  // a different radio
        Assert.True(SettingsDialog.DraftBelongsTo("", "9999-0000"));            // made with no radio known
        Assert.True(SettingsDialog.DraftBelongsTo("1234-5678", ""));            // no radio now
        Assert.Equal("", SettingsDialog.RadioIdentity(null));
        Assert.Equal("1234-5678", SettingsDialog.RadioIdentity(Radio("1234-5678", connected: false)));
    }

    /// <summary>An unconnected radio object with a serial and a connection bit, nothing else.</summary>
    private static FlexBase Radio(string serial, bool connected)
    {
        var rig = Radio();
        typeof(FlexBase).GetField("<SelectedRadioSerial>k__BackingField", Inst)!.SetValue(rig, serial);
        typeof(FlexBase).GetField("_IsConnected", Inst)!.SetValue(rig, connected);
        return rig;
    }

    [Fact]
    public void A_fixed_address_draft_survives_a_drop_and_a_reconnect_of_the_same_radio()
    {
        OnSta(() =>
        {
            var control = new StaticIpControl();
            Assert.Null(PresentationSource.FromVisual(control));
            control.Rig = Radio("1234-5678", connected: true);          // on DHCP
            Assert.True(control.DhcpRadio.IsChecked);

            control.StaticRadio.IsChecked = true;                       // the operator's draft
            control.IpBox.Text = "192.168.1.50";
            control.GatewayBox.Text = "192.168.1.1";
            control.NetmaskBox.Text = "255.255.255.0";
            Assert.True(control.HasDraft);

            control.Rig = Radio("1234-5678", connected: false);         // the drop, as Settings' refresh hands it over
            Assert.True(control.StaticRadio.IsChecked);
            Assert.Equal("192.168.1.50", control.IpBox.Text);
            Assert.Equal("192.168.1.1", control.GatewayBox.Text);
            Assert.Equal("255.255.255.0", control.NetmaskBox.Text);
            Assert.False(control.ApplyAddressButton.IsEnabled);         // availability follows the connection

            control.Rig = Radio("1234-5678", connected: true);          // a reconnect builds a new radio object
            Assert.True(control.StaticRadio.IsChecked);
            Assert.Equal("192.168.1.50", control.IpBox.Text);
            Assert.True(control.ApplyAddressButton.IsEnabled);
        });
    }

    [Fact]
    public void Control_a_different_radio_is_not_offered_the_old_radio_s_address_draft()
    {
        OnSta(() =>
        {
            var control = new StaticIpControl();
            control.Rig = Radio("1234-5678", connected: true);
            control.StaticRadio.IsChecked = true;
            control.IpBox.Text = "192.168.1.50";

            control.Rig = Radio("9999-0000", connected: true);          // another radio, on DHCP
            Assert.False(control.HasDraft);
            Assert.True(control.DhcpRadio.IsChecked);
            Assert.Equal("", control.IpBox.Text);

            // And with no draft, a refresh still shows the radio, as before.
            control.Rig = Radio("9999-0000", connected: false);
            Assert.True(control.DhcpRadio.IsChecked);
        });
    }

    /// <summary>Settings with only Radio Setup's name box and its button, holding a radio.</summary>
    private static SettingsDialog NameStep(FlexBase rig)
    {
        var dlg = (SettingsDialog)RuntimeHelpers.GetUninitializedObject(typeof(SettingsDialog));
        typeof(SettingsDialog).GetField("SetupRadioNameBox", Inst)!.SetValue(dlg, new TextBox());
        typeof(SettingsDialog).GetField("SetupApplyNameButton", Inst)!.SetValue(dlg, new Button());
        typeof(SettingsDialog).GetField("_setupNameFor", Inst)!.SetValue(dlg, "");
        typeof(SettingsDialog).GetField("_rig", Inst)!.SetValue(dlg, rig);
        return dlg;
    }

    private static void HoldRadio(SettingsDialog dlg, FlexBase rig) =>
        typeof(SettingsDialog).GetField("_rig", Inst)!.SetValue(dlg, rig);

    private static TextBox NameBox(SettingsDialog dlg) =>
        (TextBox)typeof(SettingsDialog).GetField("SetupRadioNameBox", Inst)!.GetValue(dlg)!;

    private static (List<string> applied, List<string> failed) CommitName(SettingsDialog dlg)
    {
        var applied = new List<string>();
        var failed = new List<string>();
        Call(dlg, "CommitSetupRadioNameIfDirty", applied, failed);
        return (applied, failed);
    }

    [Fact]
    public void A_radio_name_typed_and_left_by_Tab_survives_a_drop_and_is_committed_to_its_radio()
    {
        OnSta(() =>
        {
            var dlg = NameStep(Radio("1234-5678", connected: true));
            NameBox(dlg).Text = "Shack";
            Call(dlg, "NoteSetupNameTyped");              // typed with focus inside; focus has since moved on

            Call(dlg, "RefreshRadioNameField", false);   // the drop
            Assert.Equal("Shack", NameBox(dlg).Text);
            Assert.False(NameBox(dlg).IsEnabled);

            HoldRadio(dlg, Radio("1234-5678", connected: true));   // the same radio back
            Call(dlg, "RefreshRadioNameField", true);
            Assert.Equal("Shack", NameBox(dlg).Text);

            // OK or Apply still tries the rename on that radio. This radio
            // object has no vendor radio behind it, so the rename reports
            // failed: the attempt is what is measured.
            var (applied, failed) = CommitName(dlg);
            Assert.Empty(applied);
            Assert.Single(failed);
        });
    }

    [Fact]
    public void Control_a_name_typed_for_one_radio_is_not_offered_to_another()
    {
        OnSta(() =>
        {
            var dlg = NameStep(Radio("1234-5678", connected: true));
            NameBox(dlg).Text = "Shack";
            Call(dlg, "NoteSetupNameTyped");

            HoldRadio(dlg, Radio("9999-0000", connected: true));
            Call(dlg, "RefreshRadioNameField", true);
            Assert.Equal("", NameBox(dlg).Text);          // the new radio's own name (none on this object)
            var (applied, failed) = CommitName(dlg);
            Assert.Empty(applied);
            Assert.Empty(failed);                          // never tried
        });
    }

    [Fact]
    public void The_fill_records_its_own_radio_and_connection_and_Loaded_does_not_resample_them()
    {
        OnSta(() =>
        {
            var dlg = (SettingsDialog)RuntimeHelpers.GetUninitializedObject(typeof(SettingsDialog));
            var rig = Radio("1234-5678", connected: true);
            // The window's own dispatcher, which a constructed window would have; no window is made.
            typeof(DispatcherObject).GetField("_dispatcher", Inst)!.SetValue(dlg, Dispatcher.CurrentDispatcher);
            typeof(SettingsDialog).GetField("_rig", Inst)!.SetValue(dlg, rig);
            Call(dlg, "NoteFilledFrom", rig);                     // the Rig setter's fill saw it connected
            typeof(FlexBase).GetField("_IsConnected", Inst)!.SetValue(rig, false);   // dropped before Loaded

            Call(dlg, "StartFollowingTheConnection");              // Loaded
            try
            {
                var filled = (FlexBase?)typeof(SettingsDialog).GetField("_filledRig", Inst)!.GetValue(dlg);
                bool filledConnected = (bool)typeof(SettingsDialog).GetField("_filledConnected", Inst)!.GetValue(dlg)!;
                Assert.Same(rig, filled);
                Assert.True(filledConnected);
                Assert.Equal(Step.Refresh, SettingsDialog.NextConnectionStep(filled, filledConnected, rig, rig.IsConnected, busy: false));
            }
            finally { Call(dlg, "StopFollowingTheConnection"); }
        });
    }

    [Fact]
    public void The_network_test_reads_its_report_from_the_radio_that_ran_it()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string main = Source("SettingsDialog.xaml.cs");
        int start = main.IndexOf("RunNetworkTestFlow(\n            Action<string> show", StringComparison.Ordinal);
        Assert.True(start > 0);
        int end = main.IndexOf("private void RefreshNetworkDiagnosticSections()", start, StringComparison.Ordinal);
        string body = main.Substring(start, end - start);
        int capture = body.IndexOf("FlexBase? rig = _rig;", StringComparison.Ordinal);
        Assert.True(capture > 0, "the test no longer holds its radio");
        string after = body.Substring(capture + "FlexBase? rig = _rig;".Length);
        Assert.DoesNotContain("_rig.", after);
        Assert.Contains("await rig.RunNetworkTestAsync(", after);
        Assert.Contains("rig.NetworkDiagnosticFor(run.Serial)", after);
    }

    private static void OnSta(Action body)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (TargetInvocationException ex) when (ex.InnerException != null) { failure = ex.InnerException; }
            catch (Exception ex) { failure = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The draft test did not finish.");
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    // ── the subscription ──

    private static readonly BindingFlags Inst = BindingFlags.Instance | BindingFlags.NonPublic;

    private static Delegate? Listeners(FlexBase rig) =>
        (Delegate?)typeof(FlexBase).GetField("ConnectionStateChanged", Inst)!.GetValue(rig);

    private static void Call(SettingsDialog dlg, string method, params object?[] args) =>
        typeof(SettingsDialog).GetMethod(method, Inst)!.Invoke(dlg, args);

    [Fact]
    public void The_window_listens_to_the_radio_it_follows_and_stops_when_it_closes()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var dlg = (SettingsDialog)RuntimeHelpers.GetUninitializedObject(typeof(SettingsDialog));
        var first = Radio();
        var second = Radio();

        Call(dlg, "Follow", first);
        Assert.Single(Listeners(first)!.GetInvocationList());

        Call(dlg, "Follow", second);                       // a reconnect's new radio object
        Assert.Null(Listeners(first));
        Assert.Single(Listeners(second)!.GetInvocationList());

        Call(dlg, "Follow", second);                       // the same radio again adds nothing
        Assert.Single(Listeners(second)!.GetInvocationList());

        Call(dlg, "StopFollowingTheConnection");           // Closed
        Assert.Null(Listeners(second));
    }

    // ── the wiring, by source ──

    private static string Source(string file) =>
        File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "Dialogs", file)).Replace("\r\n", "\n");

    [Fact]
    public void The_dialog_follows_from_its_own_constructor_and_refreshes_on_its_own_thread()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string main = Source("SettingsDialog.xaml.cs");
        string follow = Source("SettingsDialog.ConnectionFollow.cs");

        int ctor = main.IndexOf("public SettingsDialog(", StringComparison.Ordinal);
        int init = main.IndexOf("InitializeConnectionFollow();", StringComparison.Ordinal);
        Assert.True(ctor > 0 && init > ctor, "the constructor no longer starts the follow");

        Assert.Contains("Loaded += (_, _) => StartFollowingTheConnection();", follow);
        Assert.Contains("Closed += (_, _) => StopFollowingTheConnection();", follow);
        Assert.Contains("Dispatcher.BeginInvoke(new Action(FollowConnection))", follow);
        Assert.Contains("new DispatcherTimer(DispatcherPriority.Background, Dispatcher)", follow);
        Assert.Contains("busy: _portForwardCommitting || OwnedWindows.Count > 0", follow);
        Assert.Contains("if (keepPorts) RefreshNetworkTabKeepingPortEdits(connected);", follow);

        // The version that keeps edits never touches the fields or the snapshot.
        int keep = follow.IndexOf("private void RefreshNetworkTabKeepingPortEdits(", StringComparison.Ordinal);
        string keepBody = follow.Substring(keep);
        Assert.DoesNotContain("RecordPortForwardShown()", keepBody);
        Assert.DoesNotContain("PortForwardTcpBox", keepBody);
        Assert.DoesNotContain("PortForwardEnabledCheck", keepBody);
        // Repair 2: the port words follow this connection's evidence, by #1065's own two doors.
        Assert.Contains("ShowPortFieldWords(_rig.PortForwardingTcpPort, _rig.PortForwardingUdpPort);", keepBody);
        Assert.Contains("else ShowPortFieldWordsWithNoRadio();", keepBody);
        // And a port edit made for another radio is not kept.
        Assert.Contains("bool keepPorts = edited && sameRadio;", follow);

        // The commit, confirmation included, holds the follow off.
        int commit = main.IndexOf("private bool CommitPortForwardIfDirty(", StringComparison.Ordinal);
        string commitHead = main.Substring(commit, main.IndexOf("private bool CommitPortForwardIfDirtyNow(", commit, StringComparison.Ordinal) - commit);
        Assert.Contains("_portForwardCommitting = true;", commitHead);
        Assert.Contains("finally { _portForwardCommitting = false; }", commitHead);

        // NativeMenuBar is not where this lives.
        Assert.DoesNotContain("ConnectionFollow", File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "NativeMenuBar.cs")));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }
}
