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
        int start = main.IndexOf("RunNetworkTestFlow(\n            NetworkTestLine line", StringComparison.Ordinal);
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

    // ── repair 4: Codex's recheck of repair 2 ──

    private static void Typed(SettingsDialog dlg, string text)
    {
        NameBox(dlg).Text = text;
        Call(dlg, "NoteSetupNameTyped");   // typed with focus inside; focus has since moved on
    }

    private static bool NameEdited(SettingsDialog dlg) =>
        (bool)typeof(SettingsDialog).GetField("_setupNameEdited", Inst)!.GetValue(dlg)!;

    [Fact]
    public void A_name_waiting_when_the_radio_drops_is_said_not_sent_by_OK_and_Apply_and_stays_in_the_box()
    {
        OnSta(() =>
        {
            var rig = Radio("1234-5678", connected: true);
            var dlg = NameStep(rig);
            Typed(dlg, "Shack");
            typeof(FlexBase).GetField("_IsConnected", Inst)!.SetValue(rig, false);   // the drop
            Call(dlg, "RefreshRadioNameField", false);

            var (applied, failed) = CommitName(dlg);
            string notSent = Lexicon.Get("settings.radio.name.not_sent_no_radio");
            Assert.Empty(applied);
            Assert.Equal(new[] { notSent }, failed);
            // Apply keeps the dialog open: the name is still the operator's, in the box.
            Assert.Equal("Shack", NameBox(dlg).Text);
            Assert.True(NameEdited(dlg));

            // The receipt: never "Settings saved." or "Settings applied." over it.
            foreach (bool closing in new[] { true, false })
            {
                var said = SettingsDialog.CommitAnnouncement(closing, false, Array.Empty<string>(),
                    Array.Empty<string>(), applied, failed);
                Assert.StartsWith(notSent, said.Spoken);
                Assert.NotEqual(Lexicon.Get("settings.commit.saved_spoken"), said.Spoken);
                Assert.DoesNotContain(Lexicon.Get(closing ? "settings.commit.saved_spoken" : "settings.commit.applied_spoken"),
                    said.Spoken);
            }

            // Control: the radio back, the same name is tried on it (and fails here: no vendor radio).
            typeof(FlexBase).GetField("_IsConnected", Inst)!.SetValue(rig, true);
            var (_, failedBack) = CommitName(dlg);
            Assert.Equal(new[] { Lexicon.Get("settings.radio.name.rename_failed_note") }, failedBack);
        });
    }

    [Fact]
    public void Control_with_no_name_typed_a_disconnected_commit_files_nothing()
    {
        OnSta(() =>
        {
            var dlg = NameStep(Radio("1234-5678", connected: false));
            var (applied, failed) = CommitName(dlg);
            Assert.Empty(applied);
            Assert.Empty(failed);
        });
    }

    [Fact]
    public void An_address_draft_begun_with_no_radio_belongs_to_the_first_radio_it_meets()
    {
        OnSta(() =>
        {
            var control = new StaticIpControl();
            Assert.Null(PresentationSource.FromVisual(control));
            control.Rig = null;
            control.StaticRadio.IsChecked = true;                        // chosen with no radio known
            Assert.True(control.HasDraft);

            control.Rig = Radio("1234-5678", connected: true);           // radio A arrives
            control.IpBox.Text = "192.168.1.50";                         // and the values are typed for it
            control.GatewayBox.Text = "192.168.1.1";
            control.NetmaskBox.Text = "255.255.255.0";
            Assert.True(control.StaticRadio.IsChecked);                  // the draft is kept for A

            control.Rig = Radio("9999-0000", connected: true);           // radio B: A's draft does not come along
            Assert.False(control.HasDraft);
            Assert.True(control.DhcpRadio.IsChecked);
            Assert.Equal("", control.IpBox.Text);
        });
    }

    [Fact]
    public void An_address_draft_begun_with_no_radio_is_claimed_by_the_first_radio_it_is_shown_against_without_an_edit()
    {
        OnSta(() =>
        {
            var control = new StaticIpControl();
            control.Rig = null;
            control.StaticRadio.IsChecked = true;                        // chosen with no radio known
            control.Rig = Radio("1234-5678", connected: true);           // shown against A, nothing typed
            Assert.True(control.HasDraft);
            Assert.True(control.StaticRadio.IsChecked);
            control.Rig = Radio("9999-0000", connected: true);           // B: the draft stays A's
            Assert.False(control.HasDraft);
            Assert.True(control.DhcpRadio.IsChecked);
        });
    }

    [Fact]
    public void Control_an_address_draft_begun_with_no_radio_is_kept_for_a_reconnect_of_the_radio_that_claimed_it()
    {
        OnSta(() =>
        {
            var control = new StaticIpControl();
            control.Rig = null;
            control.StaticRadio.IsChecked = true;
            control.Rig = Radio("1234-5678", connected: true);
            control.IpBox.Text = "192.168.1.50";
            control.Rig = Radio("1234-5678", connected: false);
            control.Rig = Radio("1234-5678", connected: true);
            Assert.True(control.HasDraft);
            Assert.True(control.StaticRadio.IsChecked);
            Assert.Equal("192.168.1.50", control.IpBox.Text);
        });
    }

    [Fact]
    public void A_name_typed_with_no_radio_known_belongs_to_the_first_radio_it_meets()
    {
        OnSta(() =>
        {
            var dlg = NameStep(Radio("", connected: true));   // no serial known yet
            Typed(dlg, "Shack");

            HoldRadio(dlg, Radio("1234-5678", connected: true));
            Call(dlg, "RefreshRadioNameField", true);
            Assert.Equal("Shack", NameBox(dlg).Text);      // claimed by the first known radio

            HoldRadio(dlg, Radio("9999-0000", connected: true));
            Call(dlg, "RefreshRadioNameField", true);
            Assert.Equal("", NameBox(dlg).Text);           // never offered to the second
            Assert.False(NameEdited(dlg));
            var (applied, failed) = CommitName(dlg);
            Assert.Empty(applied);
            Assert.Empty(failed);
        });
    }

    [Fact]
    public void A_port_edit_begun_with_no_radio_belongs_to_the_first_radio_it_meets()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Filled with no radio, edited, then radio A arrives: kept, and A owns it now.
        var (keep, owner) = SettingsDialog.KeepPortDraft(edited: true, draftFor: null, filledFor: "", current: "1234-5678");
        Assert.True(keep);
        Assert.Equal("1234-5678", owner);
        // A drops (no radio known now): still A's.
        (keep, owner) = SettingsDialog.KeepPortDraft(true, owner, "", "");
        Assert.True(keep);
        Assert.Equal("1234-5678", owner);
        // Radio B: never offered A's edit.
        Assert.Equal((false, (string?)null), SettingsDialog.KeepPortDraft(true, owner, "", "9999-0000"));
        // Controls: a draft filled for A goes on belonging to A; nothing edited is nothing kept.
        Assert.Equal((true, "1234-5678"), SettingsDialog.KeepPortDraft(true, null, "1234-5678", "1234-5678"));
        Assert.Equal((false, (string?)null), SettingsDialog.KeepPortDraft(false, null, "", "1234-5678"));
        Assert.Equal((true, ""), SettingsDialog.KeepPortDraft(true, null, "", ""));   // nobody known yet: unowned still

        // The follow records the owner when it keeps the ports, and a fresh fill forgets it.
        string follow = Source("SettingsDialog.ConnectionFollow.cs");
        Assert.Contains("var (keepPorts, portOwner) = KeepPortDraft(edited, _portDraftFor, _portForwardShownFor, RadioIdentity(_rig));", follow);
        Assert.Contains("_portDraftFor = portOwner;", follow);
        string main = Source("SettingsDialog.xaml.cs");
        int record = main.IndexOf("private void RecordPortForwardShown()", StringComparison.Ordinal);
        Assert.Contains("_portDraftFor = null;", main.Substring(record, 600));
    }

    // ── the addressing control's two confirmations and its replies ──

    private sealed class SentCommands
    {
        public readonly List<(FlexBase rig, string ip, string gateway, string netmask)> Fixed = new();
        public readonly List<FlexBase> Dhcp = new();
        public Action? Accepted;
    }

    private static SentCommands Record(StaticIpControl control)
    {
        var sent = new SentCommands();
        control.SendFixed = (rig, ip, gw, mask, ok, fail) =>
        {
            sent.Fixed.Add((rig, ip, gw, mask));
            sent.Accepted = ok;
            return GuardedOutcome.Done;
        };
        control.SendDhcp = (rig, ok, fail) =>
        {
            sent.Dhcp.Add(rig);
            sent.Accepted = ok;
            return GuardedOutcome.Done;
        };
        return sent;
    }

    private static void CallControl(StaticIpControl control, string method, params object?[] args) =>
        typeof(StaticIpControl).GetMethod(method, Inst)!.Invoke(control, args);

    private static StaticIpControl FixedDraftOn(FlexBase rig)
    {
        var control = new StaticIpControl();
        control.Rig = rig;
        control.StaticRadio.IsChecked = true;
        control.IpBox.Text = "192.168.1.50";
        control.GatewayBox.Text = "192.168.1.1";
        control.NetmaskBox.Text = "255.255.255.0";
        return control;
    }

    [Fact]
    public void A_fixed_address_answered_after_its_radio_changed_is_sent_to_no_radio()
    {
        OnSta(() =>
        {
            var a = Radio("1234-5678", connected: true);
            var control = FixedDraftOn(a);
            var sent = Record(control);
            // While the question is open, Settings follows radio B.
            control.Confirm = _ => { control.Rig = Radio("9999-0000", connected: true); return true; };
            CallControl(control, "ConfirmThenSendFixed", a, "192.168.1.50", "192.168.1.1", "255.255.255.0", null);
            Assert.Empty(sent.Fixed);
            Assert.Equal(Lexicon.Get("connect.network.radio_changed_report"), control.ResultText.Text);

            // And while it is open the radio drops.
            var b = Radio("1234-5678", connected: true);
            var dropped = FixedDraftOn(b);
            var sentDropped = Record(dropped);
            dropped.Confirm = _ => { typeof(FlexBase).GetField("_IsConnected", Inst)!.SetValue(b, false); return true; };
            CallControl(dropped, "ConfirmThenSendFixed", b, "192.168.1.50", "192.168.1.1", "255.255.255.0", null);
            Assert.Empty(sentDropped.Fixed);
        });
    }

    [Fact]
    public void Control_a_fixed_address_answered_for_the_same_radio_sends_the_values_that_were_asked_about()
    {
        OnSta(() =>
        {
            var a = Radio("1234-5678", connected: true);
            var control = FixedDraftOn(a);
            var sent = Record(control);
            StaticIpControl.StaticIpConfirmation? asked = null;
            // A field changed while the question is open is not what was confirmed.
            control.Confirm = ask => { asked = ask; control.IpBox.Text = "10.0.0.9"; return true; };
            CallControl(control, "ConfirmThenSendFixed", a, "192.168.1.50", "192.168.1.1", "255.255.255.0", null);
            Assert.Contains("192.168.1.50", asked!.Body);
            Assert.Equal(new[] { (a, "192.168.1.50", "192.168.1.1", "255.255.255.0") }, sent.Fixed);
        });
    }

    [Fact]
    public void Automatic_addressing_answered_after_its_radio_changed_is_sent_to_no_radio()
    {
        OnSta(() =>
        {
            var a = Radio("1234-5678", connected: true);
            var control = new StaticIpControl();
            control.Rig = a;
            var sent = Record(control);
            control.Confirm = _ => { control.Rig = Radio("9999-0000", connected: true); return true; };
            CallControl(control, "ConfirmThenSendDhcp", a);
            Assert.Empty(sent.Dhcp);
            Assert.Equal(Lexicon.Get("connect.network.radio_changed_report"), control.ResultText.Text);

            // Control: the same radio held, the command goes to it.
            var held = new StaticIpControl();
            held.Rig = a;
            var sentHeld = Record(held);
            held.Confirm = _ => true;
            CallControl(held, "ConfirmThenSendDhcp", a);
            Assert.Equal(new[] { a }, sentHeld.Dhcp);
        });
    }

    [Fact]
    public void The_confirmations_are_owned_by_the_Settings_window_and_asked_through_one_place()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "Controls", "StaticIpControl.xaml.cs"))
            .Replace("\r\n", "\n");
        Assert.Single(Occurrences(src, "new ConfirmActionDialog("));
        int owned = src.IndexOf("private bool ConfirmOwned(", StringComparison.Ordinal);
        Assert.True(owned > 0 && src.IndexOf("new ConfirmActionDialog(", StringComparison.Ordinal) > owned);
        Assert.Contains("var host = Window.GetWindow(this);\n            if (host != null) confirm.Owner = host;", src);
        Assert.Contains("Confirm = ConfirmOwned;", src);
        Assert.Equal(2, Occurrences(src, "if (!Confirm(new StaticIpConfirmation(").Count);
        Assert.Equal(2, Occurrences(src, "if (!StillHolding(target))").Count);
        Assert.DoesNotContain("_rig.ApplyStaticIp(", src);
        Assert.DoesNotContain("_rig.RevertToDhcp(", src);
    }

    [Fact]
    public void A_reply_spends_only_the_draft_its_command_sent()
    {
        OnSta(() =>
        {
            var a = Radio("1234-5678", connected: true);
            var control = FixedDraftOn(a);
            var sent = Record(control);
            control.Confirm = _ => true;
            CallControl(control, "ConfirmThenSendFixed", a, "192.168.1.50", "192.168.1.1", "255.255.255.0", null);
            Assert.Single(sent.Fixed);

            control.IpBox.Text = "192.168.1.60";      // a newer edit while the radio's answer is on its way
            sent.Accepted!();
            Assert.True(control.HasDraft);
            Assert.True(control.StaticRadio.IsChecked);
            Assert.Equal("192.168.1.60", control.IpBox.Text);
        });
    }

    [Fact]
    public void Control_a_reply_with_no_edit_since_spends_the_draft_it_sent()
    {
        OnSta(() =>
        {
            var a = Radio("1234-5678", connected: true);
            var control = FixedDraftOn(a);
            var sent = Record(control);
            control.Confirm = _ => true;
            CallControl(control, "ConfirmThenSendFixed", a, "192.168.1.50", "192.168.1.1", "255.255.255.0", null);
            sent.Accepted!();
            Assert.False(control.HasDraft);

            Assert.True(StaticIpControl.ReplySpendsDraft("1234-5678", 3, "1234-5678", 3));
            Assert.False(StaticIpControl.ReplySpendsDraft("1234-5678", 4, "1234-5678", 3));   // edited since
            Assert.False(StaticIpControl.ReplySpendsDraft("9999-0000", 3, "1234-5678", 3));   // another radio's draft
            Assert.False(StaticIpControl.ReplySpendsDraft(null, 3, "1234-5678", 3));          // nothing to spend
        });
    }

    [Fact]
    public void The_already_automatic_answer_spends_the_draft_it_answered()
    {
        OnSta(() =>
        {
            var control = new StaticIpControl();
            control.Rig = Radio("1234-5678", connected: true);   // no static address: on DHCP
            control.StaticRadio.IsChecked = true;
            control.DhcpRadio.IsChecked = true;                  // the operator's draft: automatic
            Assert.True(control.HasDraft);
            var sent = Record(control);
            CallControl(control, "ApplyAddressButton_Click", null, null);
            Assert.Empty(sent.Dhcp);                             // nothing to send
            Assert.Equal(Lexicon.Get("connect.network.already_automatic_report"), control.ResultText.Text);
            Assert.False(control.HasDraft);
        });
    }

    [Fact]
    public void The_Apply_name_button_never_sends_a_name_typed_for_another_radio()
    {
        OnSta(() =>
        {
            var dlg = NameStep(Radio("1234-5678", connected: true));
            Typed(dlg, "Shack");
            HoldRadio(dlg, Radio("9999-0000", connected: true));   // held before any refresh ran
            Call(dlg, "SetupApplyNameButton_Click", null, null);
            Assert.False(NameEdited(dlg));
            Assert.Equal("", NameBox(dlg).Text);                   // this radio's own name, not "Shack"

            // Control: the same radio, the button tries the rename (it fails here: no vendor radio).
            var same = NameStep(Radio("1234-5678", connected: true));
            Typed(same, "Shack");
            HoldRadio(same, Radio("1234-5678", connected: true));
            Call(same, "SetupApplyNameButton_Click", null, null);
            Assert.True(NameEdited(same));                          // tried and failed: still waiting
            Assert.Equal("Shack", NameBox(same).Text);
        });
    }

    [Fact]
    public void A_network_test_s_result_is_shown_only_while_Settings_still_shows_its_radio()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var tested = Radio("1234-5678", connected: true);
        Assert.True(SettingsDialog.NetworkTestResultShown(tested, "1234-5678", tested));
        Assert.True(SettingsDialog.NetworkTestResultShown(tested, "1234-5678", Radio("1234-5678", connected: true)));   // reconnected
        Assert.False(SettingsDialog.NetworkTestResultShown(tested, "1234-5678", Radio("9999-0000", connected: true))); // another radio
        Assert.False(SettingsDialog.NetworkTestResultShown(tested, "1234-5678", null));
        var dropped = Radio("1234-5678", connected: false);
        Assert.False(SettingsDialog.NetworkTestResultShown(dropped, "1234-5678", dropped));                            // dropped

        // Every word the test puts on a tab after its await goes through that check.
        string main = Source("SettingsDialog.xaml.cs");
        int start = main.IndexOf("RunNetworkTestFlow(\n            NetworkTestLine line", StringComparison.Ordinal);
        int end = main.IndexOf("internal static bool NetworkTestResultShown(", start, StringComparison.Ordinal);
        string body = main.Substring(start, end - start);
        int awaitAt = body.IndexOf("await rig.RunNetworkTestAsync(", StringComparison.Ordinal);
        // Settings having closed is checked once, first, before anything after the await (repair 1 of batch 36's words).
        int closedAt = body.IndexOf("if (_settingsWindowClosed)", awaitAt, StringComparison.Ordinal);
        int failedAt = body.IndexOf("if (failure != null)", awaitAt, StringComparison.Ordinal);
        int guardInFailure = body.IndexOf("if (NetworkTestResultShown(rig, serial, _rig))", failedAt, StringComparison.Ordinal);
        int guard = body.IndexOf("if (!NetworkTestResultShown(rig, serial, _rig))", awaitAt, StringComparison.Ordinal);
        Assert.True(closedAt > awaitAt, "the end does not check whether Settings closed");
        Assert.True(body.IndexOf("RefreshNetworkDiagnosticSections();", awaitAt, StringComparison.Ordinal) > closedAt,
            "the diagnostic is refreshed before the closed check");
        Assert.True(body.IndexOf("show(", awaitAt, StringComparison.Ordinal) > closedAt
            && body.IndexOf("ScreenReaderOutput.Speak(", awaitAt, StringComparison.Ordinal) > closedAt
            && body.IndexOf("SayNetworkTestResultNotShown();", awaitAt, StringComparison.Ordinal) > closedAt,
            "something is said or shown before the closed check");
        Assert.True(failedAt > closedAt && guardInFailure > failedAt && guardInFailure < guard,
            "the failure is shown without the check");
        Assert.True(guard > failedAt, "the result is shown without the check");
        Assert.True(body.IndexOf("show(", guard, StringComparison.Ordinal) > guard);
        Assert.DoesNotContain("await", body.Substring(closedAt));
    }

    // ── repair 6: Codex's recheck of round 4, the network test's running words ──

    private static readonly BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>
    /// Settings with only the Network tab's result line and Radio Setup step
    /// 6's line (unhosted, no presentation source), holding a radio, its
    /// network test held by the dialog's own seam until the test delivers it.
    /// </summary>
    private static (SettingsDialog dlg, TextBlock network, TextBlock setup) TestLines(FlexBase rig,
        Func<FlexBase, System.Threading.Tasks.Task<FlexBase.NetworkTestRun>> held)
    {
        var dlg = (SettingsDialog)RuntimeHelpers.GetUninitializedObject(typeof(SettingsDialog));
        var network = new TextBlock();
        var setup = new TextBlock();
        Assert.Null(PresentationSource.FromVisual(network));
        typeof(SettingsDialog).GetField("NetworkDiagnosticResultText", Inst)!.SetValue(dlg, network);
        typeof(SettingsDialog).GetField("SetupCheckStatus", Inst)!.SetValue(dlg, setup);
        HoldRadio(dlg, rig);
        dlg.NetworkTestForTests = held;
        return (dlg, network, setup);
    }

    /// <summary>
    /// The real flow, on the real line (the Network tab's result line, or Radio
    /// Setup's step 6 line), with the words that host uses. Returns the flow's
    /// own task, so nothing it throws is lost.
    /// </summary>
    private static System.Threading.Tasks.Task StartTest(SettingsDialog dlg, bool setupHost = false)
    {
        object line = typeof(SettingsDialog).GetProperty(setupHost ? "SetupTestLine" : "NetworkTabTestLine", AnyInstance)!.GetValue(dlg)!;
        object words = typeof(SettingsDialog).GetField(setupHost ? "SetupTestWords" : "NetworkTabTestWords",
            BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        return (System.Threading.Tasks.Task)typeof(SettingsDialog).GetMethod("RunNetworkTestFlow", AnyInstance)!
            .Invoke(dlg, new[] { line, words })!;
    }

    private static void Dropped(FlexBase rig) =>
        typeof(FlexBase).GetField("_IsConnected", Inst)!.SetValue(rig, false);

    private static FlexBase.NetworkTestRun Completed(string serial) =>
        new(Radios.SmartLink.NetworkTestGateAnswer.Run, serial, Radios.SmartLink.DiagnosticPairing.None,
            new Radios.SmartLink.NetworkDiagnosticReport { RadioSerial = serial });

    private static FlexBase.NetworkTestRun Incomplete(string serial) =>
        new(Radios.SmartLink.NetworkTestGateAnswer.Run, serial, Radios.SmartLink.DiagnosticPairing.None,
            new Radios.SmartLink.NetworkDiagnosticReport { RadioSerial = serial, ErrorDetail = "no answer in the wait" });

    private static string Probing => Lexicon.Get("settings.network.probing");

    /// <summary>The three ways a held test can end, each delivered after the radio dropped.</summary>
    public static IEnumerable<object[]> Endings() => new[]
    {
        new object[] { "success" },
        new object[] { "exception" },
        new object[] { "incomplete" },
    };

    private static void Deliver(System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun> held, string ending, string serial)
    {
        switch (ending)
        {
            case "success": held.SetResult(Completed(serial)); break;
            case "exception": held.SetException(new InvalidOperationException("the session closed")); break;
            default: held.SetResult(Incomplete(serial)); break;
        }
    }

    [Theory]
    [MemberData(nameof(Endings))]
    public void A_test_whose_radio_dropped_no_longer_says_it_is_running_once_it_ends(string ending)
    {
        OnSta(() =>
        {
            var rig = Radio("1234-5678", connected: true);
            var held = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var (dlg, network, _) = TestLines(rig, _ => held.Task);

            var flow = StartTest(dlg);
            Assert.False(flow.IsCompleted, "the test was never held, so nothing below is measured");
            Assert.Equal(Probing, network.Text);              // positive control: the running words are up

            Dropped(rig);                                     // the radio drops while the test runs
            Deliver(held, ending, "1234-5678");
            Assert.True(flow.IsCompleted);
            flow.GetAwaiter().GetResult();

            Assert.NotEqual(Probing, network.Text);
            Assert.Equal("", network.Text);                   // the line's idle state: as the tab opens
        });
    }

    /// <remarks>
    /// Not "success": a completed report is shown with the radio's own
    /// diagnostic, which this radio object has no account or record behind,
    /// so the failure and the incomplete report are the results shown here.
    /// </remarks>
    [Theory]
    [InlineData("exception")]
    [InlineData("incomplete")]
    public void Control_a_test_whose_radio_is_still_connected_shows_its_real_result(string ending)
    {
        OnSta(() =>
        {
            var rig = Radio("1234-5678", connected: true);
            var held = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var (dlg, network, _) = TestLines(rig, _ => held.Task);

            var flow = StartTest(dlg);
            Assert.Equal(Probing, network.Text);
            Deliver(held, ending, "1234-5678");
            Assert.True(flow.IsCompleted);
            flow.GetAwaiter().GetResult();

            string expected = ending == "exception"
                ? Lexicon.Get("settings.network.probe_failed", ("message", "the session closed"))
                : Lexicon.Get("settings.network.probe_incomplete", ("detail", "no answer in the wait"));
            Assert.Equal(expected, network.Text);
        });
    }

    [Fact]
    public void Radio_Setup_s_check_line_goes_back_to_what_the_step_says_when_its_test_s_result_is_withheld()
    {
        OnSta(() =>
        {
            var rig = Radio("1234-5678", connected: true);
            var held = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var (dlg, _, setup) = TestLines(rig, _ => held.Task);

            var flow = StartTest(dlg, setupHost: true);
            Assert.Equal(Lexicon.Get("settings.radio.check.running"), setup.Text);   // positive control

            Dropped(rig);
            Deliver(held, "exception", "1234-5678");
            flow.GetAwaiter().GetResult();
            Assert.Equal(Lexicon.Get("settings.radio.waiting_on_step_1"), setup.Text);
        });
    }

    [Fact]
    public void A_newer_test_s_running_words_survive_an_older_test_s_withheld_end()
    {
        OnSta(() =>
        {
            var first = Radio("1234-5678", connected: true);
            var second = Radio("9999-0000", connected: true);
            var heldFirst = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var heldSecond = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var (dlg, network, _) = TestLines(first, r => ReferenceEquals(r, first) ? heldFirst.Task : heldSecond.Task);

            var older = StartTest(dlg);
            Dropped(first);
            HoldRadio(dlg, second);                         // Settings now shows another radio
            var newer = StartTest(dlg);                      // and a test is started on it
            Assert.False(newer.IsCompleted);
            Assert.Equal(Probing, network.Text);             // the same words as the older test's: only ownership tells them apart

            heldFirst.SetResult(Completed("1234-5678"));     // the older test ends, its result withheld
            older.GetAwaiter().GetResult();
            Assert.Equal(Probing, network.Text);             // the newer test is still running, and still says so

            // Positive control: the newer test's own end is shown.
            heldSecond.SetResult(Incomplete("9999-0000"));
            newer.GetAwaiter().GetResult();
            Assert.Equal(Lexicon.Get("settings.network.probe_incomplete", ("detail", "no answer in the wait")), network.Text);
        });
    }

    [Fact]
    public void Following_the_connection_away_from_a_running_test_retires_its_words_on_both_lines()
    {
        OnSta(() =>
        {
            var rig = Radio("1234-5678", connected: true);
            var heldNetwork = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var heldSetup = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            int asked = 0;
            var (dlg, network, setup) = TestLines(rig, _ => ++asked == 1 ? heldNetwork.Task : heldSetup.Task);
            var onNetwork = StartTest(dlg);
            var onSetup = StartTest(dlg, setupHost: true);
            Assert.Equal(Probing, network.Text);

            // Control: a reconnect of the same radio (a new radio object, the
            // same serial) can still show the result, so the words stay.
            HoldRadio(dlg, Radio("1234-5678", connected: true));
            Call(dlg, "RetireNetworkTestsNoLongerShown");
            Assert.Equal(Probing, network.Text);
            Assert.Equal(Lexicon.Get("settings.radio.check.running"), setup.Text);

            // The drop, as the follow hands it over: the held radio, not connected.
            Dropped(rig);
            HoldRadio(dlg, rig);
            Call(dlg, "RetireNetworkTestsNoLongerShown");
            Assert.Equal("", network.Text);
            Assert.Equal(Lexicon.Get("settings.radio.waiting_on_step_1"), setup.Text);

            // The tests end later, results withheld; nothing is put back.
            heldNetwork.SetResult(Completed("1234-5678"));
            heldSetup.SetResult(Completed("1234-5678"));
            onNetwork.GetAwaiter().GetResult();
            onSetup.GetAwaiter().GetResult();
            Assert.Equal("", network.Text);
            Assert.Equal(Lexicon.Get("settings.radio.waiting_on_step_1"), setup.Text);
        });
    }

    [Fact]
    public void The_follow_retires_a_running_test_s_words_and_both_buttons_use_their_own_line()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string follow = Source("SettingsDialog.ConnectionFollow.cs");
        int refresh = follow.IndexOf("private void RefreshForConnectionChange(", StringComparison.Ordinal);
        string body = follow.Substring(refresh, follow.IndexOf("private void RefreshNetworkTabKeepingPortEdits(", refresh, StringComparison.Ordinal) - refresh);
        Assert.True(body.IndexOf("RetireNetworkTestsNoLongerShown();", StringComparison.Ordinal)
                    > body.IndexOf("RefreshRadioSetupTab();", StringComparison.Ordinal),
            "the follow does not retire a running test's words after it refreshes the tabs");

        string main = Source("SettingsDialog.xaml.cs");
        Assert.Contains("await RunNetworkTestFlow(NetworkTabTestLine, NetworkTabTestWords);", main);
        Assert.Contains("text => NetworkDiagnosticResultText.Text = text, () => \"\");", main);
        string setup = Source("SettingsDialog.RadioSetup.cs");
        Assert.Contains("await RunNetworkTestFlow(SetupTestLine, SetupTestWords);", setup);

        // Repair 7: step 6's refresh, in both of RefreshSetupStatuses' branches, goes through the line.
        int statuses = setup.IndexOf("private void RefreshSetupStatuses(", StringComparison.Ordinal);
        string statusesBody = setup.Substring(statuses, setup.IndexOf("private void RefreshSetupCheckLine()", statuses, StringComparison.Ordinal) - statuses);
        Assert.Equal(2, Occurrences(statusesBody, "RefreshSetupCheckLine();").Count);
        Assert.Contains("private void RefreshSetupCheckLine() => SetupTestLine.Refresh(_rig);", setup);
    }

    // ── repair 7: Codex's recheck of round 6, every writer through the line ──

    /// <summary>
    /// Every write of the Network tab's result line or Radio Setup step 6's
    /// line, anywhere in the WPF library, is the line owner's own (#1355
    /// repair 7). A receipt written past the owner left a running test owning
    /// the line, and that test's retirement erased the receipt.
    /// </summary>
    [Fact]
    public void No_code_but_the_line_s_owner_writes_either_result_line()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        string root = Path.Combine(RepoRoot(), "JJFlexWpf");
        var files = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                     && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .ToList();
        Assert.True(files.Count > 100, $"only {files.Count} source files found, so the scan proves nothing");

        var write = new System.Text.RegularExpressions.Regex(
            @"\b(NetworkDiagnosticResultText|SetupCheckStatus)\s*\.\s*(Text\s*(\+)?=(?!=)|SetValue\s*\(|SetCurrentValue\s*\(|ClearValue\s*\(|Inlines\b)");
        var found = new List<string>();
        foreach (var file in files)
            foreach (var (text, number) in File.ReadAllLines(file).Select((t, i) => (t, i + 1)))
                if (write.IsMatch(text))
                    found.Add($"{Path.GetFileName(file)}:{number}: {text.Trim()}");

        // Positive control and the whole answer at once: exactly the owner's two writers.
        Assert.Equal(new[]
        {
            "SettingsDialog.xaml.cs: text => NetworkDiagnosticResultText.Text = text, () => \"\");",
            "SettingsDialog.xaml.cs: text => SetupCheckStatus.Text = text, SetupCheckLine);",
        }, found.Select(f => System.Text.RegularExpressions.Regex.Replace(f, @":\d+:", ":")).OrderBy(f => f, StringComparer.Ordinal));
    }

    private static void HoldNoRadio(SettingsDialog dlg) =>
        typeof(SettingsDialog).GetField("_rig", Inst)!.SetValue(dlg, null);

    /// <summary>The test whose running words the line shows, as the line itself records it.</summary>
    private static object? Owner(SettingsDialog dlg, string line)
    {
        object owner = typeof(SettingsDialog).GetProperty(line, AnyInstance)!.GetValue(dlg)!;
        return owner.GetType().GetProperty("Running", AnyInstance)!.GetValue(owner);
    }

    /// <summary>
    /// Copy report and Save report, their no-radio receipts (the branch
    /// reached without the clipboard or a save dialog), written while a test
    /// runs whose radio has gone: the receipt survives the follow's retirement
    /// and the test's withheld end. Their other receipts take the same call,
    /// held by the source scan above and, for Copy's failure, by the realized
    /// class through deskrun.
    /// </summary>
    [Theory]
    [InlineData("CopyNetworkReportButton_Click")]
    [InlineData("SaveNetworkReportButton_Click")]
    public void A_report_receipt_written_while_a_test_runs_survives_that_test_s_retirement_and_its_end(string button)
    {
        OnSta(() =>
        {
            var rig = Radio("1234-5678", connected: true);
            var held = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var (dlg, network, _) = TestLines(rig, _ => held.Task);

            var flow = StartTest(dlg);
            Assert.Equal(Probing, network.Text);
            Assert.NotNull(Owner(dlg, "NetworkTabTestLine"));           // positive control: the test owns the line

            Dropped(rig);
            HoldNoRadio(dlg);                                           // Settings shows no radio
            Call(dlg, button, null, null);
            string receipt = Lexicon.Get("settings.network.diag.test_no_radio");
            Assert.Equal(receipt, network.Text);
            Assert.Null(Owner(dlg, "NetworkTabTestLine"));              // the receipt replaced the running words

            Call(dlg, "RetireNetworkTestsNoLongerShown");               // the follow
            Assert.Equal(receipt, network.Text);

            Deliver(held, "exception", "1234-5678");                    // the test ends, withheld
            flow.GetAwaiter().GetResult();
            Assert.Equal(receipt, network.Text);
        });
    }

    /// <summary>
    /// Step 6's refresh on a reconnect of the same radio while its check runs
    /// (#1355 repair 7, Codex's recommendation): the running words stay, as
    /// on the Network tab, and the check's own end is then shown.
    /// </summary>
    [Fact]
    public void On_a_reconnect_of_the_same_radio_step_6_s_refresh_keeps_its_running_check_s_words()
    {
        OnSta(() =>
        {
            var rig = Radio("1234-5678", connected: true);
            var held = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var (dlg, _, setup) = TestLines(rig, _ => held.Task);

            var flow = StartTest(dlg, setupHost: true);
            string running = Lexicon.Get("settings.radio.check.running");
            Assert.Equal(running, setup.Text);

            HoldRadio(dlg, Radio("1234-5678", connected: true));       // the reconnect: a new radio object, the same serial
            Call(dlg, "RefreshSetupCheckLine");
            Assert.Equal(running, setup.Text);
            Assert.NotNull(Owner(dlg, "SetupTestLine"));

            Deliver(held, "incomplete", "1234-5678");
            flow.GetAwaiter().GetResult();
            Assert.Equal(Lexicon.Get("settings.radio.check.did_not_finish", ("detail", "no answer in the wait")), setup.Text);
        });
    }

    /// <summary>
    /// The controls: with no check running, step 6's refresh shows what the
    /// step says for the radio now shown, as before (this radio object has no
    /// check on record, so "not run"); a running check for a radio Settings no
    /// longer shows connected gives way to the step's words, and its end puts
    /// nothing back.
    /// </summary>
    [Fact]
    public void Control_step_6_s_refresh_shows_the_step_s_own_words_when_no_check_it_would_show_is_running()
    {
        OnSta(() =>
        {
            var rig = Radio("1234-5678", connected: true);
            var (idle, _, idleSetup) = TestLines(rig, _ => new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>().Task);
            idleSetup.Text = "before the refresh";
            Call(idle, "RefreshSetupCheckLine");
            Assert.Equal(Lexicon.Get("settings.radio.check.not_run"), idleSetup.Text);

            var held = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var (dlg, _, setup) = TestLines(Radio("1234-5678", connected: true), _ => held.Task);
            var flow = StartTest(dlg, setupHost: true);
            Assert.Equal(Lexicon.Get("settings.radio.check.running"), setup.Text);

            HoldRadio(dlg, Radio("9999-0000", connected: true));       // another radio
            Call(dlg, "RefreshSetupCheckLine");
            Assert.Equal(Lexicon.Get("settings.radio.check.not_run"), setup.Text);
            Assert.Null(Owner(dlg, "SetupTestLine"));

            var dropped = Radio("9999-0000", connected: false);         // and that one drops
            HoldRadio(dlg, dropped);
            Call(dlg, "RefreshSetupCheckLine");
            Assert.Equal(Lexicon.Get("settings.radio.waiting_on_step_1"), setup.Text);

            Deliver(held, "incomplete", "1234-5678");
            flow.GetAwaiter().GetResult();
            Assert.Equal(Lexicon.Get("settings.radio.waiting_on_step_1"), setup.Text);
        });
    }

    // ── batch 36 words (J5, 2026-12-20): the two paths that were silent ──

    /// <summary>
    /// What was spoken while <paramref name="act"/> ran, oldest first: the
    /// speech history after a marker said first. Terse is admitted for the
    /// duration, as the operator's default Chatty would admit it.
    /// </summary>
    private static List<string> Said(Action act)
    {
        var was = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
        try
        {
            string marker = "marker " + Guid.NewGuid().ToString("N");
            ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
            act();
            return ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToList();
        }
        finally { ScreenReaderOutput.CurrentVerbosity = was; }
    }

    private static string OtherRadioName => Lexicon.Get("settings.radio.name.not_sent_other_radio");
    private static string NotShown => Lexicon.Get("settings.network.test_result_not_shown");

    [Fact]
    public void The_Set_name_now_button_says_once_that_a_name_typed_for_another_radio_was_not_sent()
    {
        OnSta(() =>
        {
            Assert.NotEqual("settings.radio.name.not_sent_other_radio", OtherRadioName);   // the key resolves

            var dlg = NameStep(Radio("1234-5678", connected: true));
            Typed(dlg, "Shack");
            HoldRadio(dlg, Radio("9999-0000", connected: true));   // held before any refresh ran
            var said = Said(() => Call(dlg, "SetupApplyNameButton_Click", null, null));
            Assert.Equal(1, said.Count(m => m == OtherRadioName));
            Assert.False(NameEdited(dlg));
            Assert.Equal("", NameBox(dlg).Text);

            // Control: the same radio, the button tries the rename and says that instead.
            var same = NameStep(Radio("1234-5678", connected: true));
            Typed(same, "Shack");
            HoldRadio(same, Radio("1234-5678", connected: true));
            var sameSaid = Said(() => Call(same, "SetupApplyNameButton_Click", null, null));
            Assert.DoesNotContain(OtherRadioName, sameSaid);
            Assert.Contains(Lexicon.Get("settings.radio.name.rename_failed_spoken"), sameSaid);
        });
    }

    [Fact]
    public void OK_and_Apply_file_a_name_typed_for_another_radio_as_not_sent()
    {
        OnSta(() =>
        {
            var dlg = NameStep(Radio("1234-5678", connected: true));
            Typed(dlg, "Shack");
            HoldRadio(dlg, Radio("9999-0000", connected: true));   // the same guard, reached the same way
            var (applied, failed) = CommitName(dlg);
            Assert.Empty(applied);
            Assert.Equal(new[] { OtherRadioName }, failed);
            Assert.False(NameEdited(dlg));
            Assert.Equal("", NameBox(dlg).Text);

            // The receipt: never "Settings saved." over it.
            var receipt = SettingsDialog.CommitAnnouncement(true, false, Array.Empty<string>(),
                Array.Empty<string>(), applied, failed);
            Assert.StartsWith(OtherRadioName, receipt.Spoken);

            // Control: an emptied box was never a name to send, so nothing is filed.
            var emptied = NameStep(Radio("1234-5678", connected: true));
            Typed(emptied, "");
            HoldRadio(emptied, Radio("9999-0000", connected: true));
            var (_, failedEmpty) = CommitName(emptied);
            Assert.Empty(failedEmpty);
            Assert.False(NameEdited(emptied));
        });
    }

    public static IEnumerable<object[]> HostsAndEndings() =>
        from host in new[] { "network", "setup" }
        from ending in new[] { "success", "exception", "incomplete" }
        select new object[] { host, ending };

    [Theory]
    [MemberData(nameof(HostsAndEndings))]
    public void A_withheld_network_test_result_is_said_once_at_its_end_on_either_host(string host, string ending)
    {
        OnSta(() =>
        {
            Assert.NotEqual("settings.network.test_result_not_shown", NotShown);   // the key resolves
            bool setupHost = host == "setup";
            var rig = Radio("1234-5678", connected: true);
            var held = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var (dlg, network, setup) = TestLines(rig, _ => held.Task);
            var flow = StartTest(dlg, setupHost);
            Assert.False(flow.IsCompleted);

            Dropped(rig);
            // Not at the connection change: a reconnect of the same radio could still show the result.
            Assert.DoesNotContain(NotShown, Said(() => Call(dlg, "RetireNetworkTestsNoLongerShown")));

            var said = Said(() =>
            {
                Deliver(held, ending, "1234-5678");
                flow.GetAwaiter().GetResult();
            });
            Assert.Equal(1, said.Count(m => m == NotShown));
            // Spoken, never shown: neither line carries it.
            Assert.NotEqual(NotShown, network.Text);
            Assert.NotEqual(NotShown, setup.Text);
        });
    }

    [Theory]
    [InlineData("exception")]
    [InlineData("incomplete")]
    public void Control_a_network_test_whose_result_is_shown_does_not_say_it_was_withheld(string ending)
    {
        OnSta(() =>
        {
            var rig = Radio("1234-5678", connected: true);
            var held = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var (dlg, _, _) = TestLines(rig, _ => held.Task);
            var flow = StartTest(dlg);
            var said = Said(() =>
            {
                Deliver(held, ending, "1234-5678");
                flow.GetAwaiter().GetResult();
            });
            Assert.DoesNotContain(NotShown, said);
            Assert.NotEmpty(said);   // its own result was said
        });
    }

    [Fact]
    public void A_withheld_end_after_Settings_closed_says_nothing()
    {
        OnSta(() =>
        {
            var rig = Radio("1234-5678", connected: true);
            var held = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var (dlg, _, _) = TestLines(rig, _ => held.Task);
            var flow = StartTest(dlg);
            Dropped(rig);
            Call(dlg, "SettingsWindowClosed");   // what the window's Closed runs
            Assert.True((bool)typeof(SettingsDialog).GetField("_settingsWindowClosed", Inst)!.GetValue(dlg)!);
            var said = Said(() =>
            {
                Deliver(held, "exception", "1234-5678");
                flow.GetAwaiter().GetResult();
            });
            Assert.DoesNotContain(NotShown, said);

            // That is what the window's Closed runs.
            Assert.Contains("Closed += (_, _) => SettingsWindowClosed();", Source("SettingsDialog.ConnectionFollow.cs"));
        });
    }

    // ── repair 1 of batch 36's words (Codex's check): nothing after Settings closes ──

    /// <summary>
    /// Codex's inherited case: a test whose radio Settings still holds,
    /// connected, ends after the window closed. Its result was admitted by the
    /// radio check alone, so it was said and written to a closed window, and
    /// the refresh after it started a diagnostic watcher the closed window
    /// could no longer stop. Now, on every ending: nothing said, the line and
    /// the diagnostic box untouched, no watcher.
    /// </summary>
    [Theory]
    [MemberData(nameof(Endings))]
    public void An_admitted_result_after_Settings_closed_says_nothing_and_touches_nothing(string ending)
    {
        OnSta(() =>
        {
            var rig = Radio("1234-5678", connected: true);
            var held = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var (dlg, network, _) = TestLines(rig, _ => held.Task);
            var sections = new TextBox { Text = "sections before" };
            typeof(SettingsDialog).GetField("NetworkDiagnosticSectionsText", Inst)!.SetValue(dlg, sections);
            var flow = StartTest(dlg);
            Assert.Equal(Probing, network.Text);

            Call(dlg, "SettingsWindowClosed");   // the radio is still held and connected
            Assert.True(SettingsDialog.NetworkTestResultShown(rig, "1234-5678", rig));

            var said = Said(() =>
            {
                Deliver(held, ending, "1234-5678");
                flow.GetAwaiter().GetResult();
            });
            Assert.Empty(said);
            Assert.Equal(Probing, network.Text);
            Assert.Equal("sections before", sections.Text);
            Assert.Null(typeof(SettingsDialog).GetField("_diagnosticFollower", Inst)!.GetValue(dlg));
        });
    }

    /// <summary>
    /// The control: the same test with Settings still open says its result,
    /// writes the line, and refreshes the diagnostic box. A follower is put in
    /// place first, as an open window would hold one, so the control starts
    /// no watcher of its own.
    /// </summary>
    [Theory]
    [InlineData("exception")]
    [InlineData("incomplete")]
    public void Control_an_admitted_result_with_Settings_open_is_said_and_shown(string ending)
    {
        OnSta(() =>
        {
            var rig = Radio("1234-5678", connected: true);
            var held = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var (dlg, network, _) = TestLines(rig, _ => held.Task);
            var sections = new TextBox { Text = "sections before" };
            typeof(SettingsDialog).GetField("NetworkDiagnosticSectionsText", Inst)!.SetValue(dlg, sections);
            using var follower = new Radios.SmartLink.ConnectRecordFollower(() => null, _ => { }, _ => { }, subscribe: false);
            typeof(SettingsDialog).GetField("_diagnosticFollower", Inst)!.SetValue(dlg, follower);
            var flow = StartTest(dlg);

            var said = Said(() =>
            {
                Deliver(held, ending, "1234-5678");
                flow.GetAwaiter().GetResult();
            });
            Assert.NotEmpty(said);
            Assert.DoesNotContain(NotShown, said);
            Assert.NotEqual(Probing, network.Text);
            Assert.NotEqual("sections before", sections.Text);
        });
    }

    /// <summary>
    /// The window's close takes back its own notice still waiting for the
    /// reader, by the subject the notice was said with, and a close with
    /// nothing said takes back nothing. The delivery itself (a queued first
    /// hand-over withdrawn while a newer result finishes) is measured over the
    /// real arbiter and paced delivery in Radios.Tests'
    /// WithheldNoticeCloseDeliveryTests, which this window cannot reach.
    /// </summary>
    [Fact]
    public void Closing_takes_back_this_window_s_own_notice_by_its_own_subject()
    {
        OnSta(() =>
        {
            var quiet = (SettingsDialog)RuntimeHelpers.GetUninitializedObject(typeof(SettingsDialog));
            Call(quiet, "SettingsWindowClosed");
            Assert.Null(typeof(SettingsDialog).GetField("_networkTestNoticeSubject", Inst)!.GetValue(quiet));

            // Two windows' notices carry two subjects, each the window's own.
            var first = (SettingsDialog)RuntimeHelpers.GetUninitializedObject(typeof(SettingsDialog));
            var second = (SettingsDialog)RuntimeHelpers.GetUninitializedObject(typeof(SettingsDialog));
            Said(() => Call(first, "SayNetworkTestResultNotShown"));
            Said(() => Call(second, "SayNetworkTestResultNotShown"));
            string a = (string)typeof(SettingsDialog).GetField("_networkTestNoticeSubject", Inst)!.GetValue(first)!;
            string b = (string)typeof(SettingsDialog).GetField("_networkTestNoticeSubject", Inst)!.GetValue(second)!;
            Assert.StartsWith(Radios.Speech.SpeechSubject.NetworkTestResultNotShown + ":", a);
            Assert.NotEqual(a, b);

            string main = Source("SettingsDialog.xaml.cs");
            int close = main.IndexOf("private void SettingsWindowClosed()", StringComparison.Ordinal);
            Assert.True(close > 0);
            string closeBody = main.Substring(close, main.IndexOf("\n        }\n", close, StringComparison.Ordinal) - close);
            Assert.Contains("ScreenReaderOutput.Supersede(_networkTestNoticeSubject,", closeBody);
            int say = main.IndexOf("private void SayNetworkTestResultNotShown()", StringComparison.Ordinal);
            string sayBody = main.Substring(say, main.IndexOf("\n        }\n", say, StringComparison.Ordinal) - say);
            Assert.Contains("subject: NetworkTestNoticeSubject,", sayBody);
            Assert.Contains("stillValid: () => !_settingsWindowClosed", sayBody);
        });
    }

    [Fact]
    public void The_withheld_line_leaves_a_Copy_receipt_and_a_newer_test_s_running_words_alone()
    {
        OnSta(() =>
        {
            // A Copy report receipt written while the test runs, after its radio went.
            var rig = Radio("1234-5678", connected: true);
            var held = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var (dlg, network, _) = TestLines(rig, _ => held.Task);
            var flow = StartTest(dlg);
            Dropped(rig);
            HoldNoRadio(dlg);
            Call(dlg, "CopyNetworkReportButton_Click", null, null);
            string receipt = Lexicon.Get("settings.network.diag.test_no_radio");
            Assert.Equal(receipt, network.Text);
            var said = Said(() =>
            {
                Deliver(held, "exception", "1234-5678");
                flow.GetAwaiter().GetResult();
            });
            Assert.Equal(1, said.Count(m => m == NotShown));
            Assert.Equal(receipt, network.Text);

            // A newer test on another radio, running while the older one ends withheld.
            var first = Radio("1234-5678", connected: true);
            var second = Radio("9999-0000", connected: true);
            var heldFirst = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var heldSecond = new System.Threading.Tasks.TaskCompletionSource<FlexBase.NetworkTestRun>();
            var (two, twoNetwork, _) = TestLines(first, r => ReferenceEquals(r, first) ? heldFirst.Task : heldSecond.Task);
            var older = StartTest(two);
            Dropped(first);
            HoldRadio(two, second);
            var newer = StartTest(two);
            var olderSaid = Said(() =>
            {
                heldFirst.SetResult(Completed("1234-5678"));
                older.GetAwaiter().GetResult();
            });
            Assert.Equal(1, olderSaid.Count(m => m == NotShown));
            Assert.Equal(Probing, twoNetwork.Text);
            Assert.NotNull(Owner(two, "NetworkTabTestLine"));

            // And the newer test's own end is still shown and said.
            heldSecond.SetResult(Incomplete("9999-0000"));
            newer.GetAwaiter().GetResult();
            Assert.Equal(Lexicon.Get("settings.network.probe_incomplete", ("detail", "no answer in the wait")), twoNetwork.Text);

            // Queued, never an interrupt: a newer test's result being said is not cut off.
            string main = Source("SettingsDialog.xaml.cs");
            int say = main.IndexOf("private void SayNetworkTestResultNotShown()", StringComparison.Ordinal);
            Assert.True(say > 0);
            string body = main.Substring(say, main.IndexOf("\n        }\n", say, StringComparison.Ordinal) - say);
            Assert.Contains("interrupt: false", body);
        });
    }

    private static List<int> Occurrences(string text, string needle)
    {
        var at = new List<int>();
        for (int i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + 1, StringComparison.Ordinal))
            at.Add(i);
        return at;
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
        Assert.Contains("_portDraftFor = portOwner;\n                RefreshNetworkTabKeepingPortEdits(connected);", follow);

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
        Assert.Contains("var (keepPorts, portOwner) = KeepPortDraft(", follow);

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
