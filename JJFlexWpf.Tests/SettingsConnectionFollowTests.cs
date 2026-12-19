using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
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
/// <b>Windowless and silent.</b> MTA thread throughout. The radios and the
/// dialog are uninitialized objects (no constructor, no window, no
/// connection); the rest is pure methods and source text. The route from a
/// real notification to the words on a real tab needs a built dialog and is
/// not reached here.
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
