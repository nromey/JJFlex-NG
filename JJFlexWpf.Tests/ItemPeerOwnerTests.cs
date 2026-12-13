using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using JJFlexWpf.Tests.Infrastructure;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Task #1297: the dialog sweep's tree walk reads item peers truthfully. An
/// ItemsControl's children in the automation tree are ITEM peers, not its
/// containers' own peers, so before this every tab, list row and tree node
/// read "not reachable by walking the tree from the window": About's four
/// tabs, and 108 more on the 2026-12-12 sweep, the Settings category list a
/// screen reader walks every day among them.
/// </summary>
/// <remarks>
/// <b>Desk safety.</b> Controls built unhosted on a private STA thread, measured
/// and arranged by hand, with no window and no presentation source (asserted);
/// the test thread is asserted MTA and <see cref="QuietRun"/> silenced. The
/// realized-dialog record the invariant reads is an uninitialized object: no
/// window is built.
/// </remarks>
public sealed class ItemPeerOwnerTests
{
    [Fact]
    public void A_tab_reached_through_its_tab_control_counts_as_reached() => OnSta(() =>
    {
        var tabs = new TabControl();
        foreach (var header in new[] { "Radio", "System", "Diagnostics", "About" })
            tabs.Items.Add(new TabItem { Header = header, Content = new TextBox { Text = header + " text" } });
        var (root, snapshot) = Walked(tabs);

        foreach (TabItem tab in tabs.Items)
            Assert.Contains(tab, snapshot.PeerOwners);
        Assert.Empty(Unreachable(root, snapshot));
    });

    [Fact]
    public void A_generated_list_row_counts_as_reached() => OnSta(() =>
    {
        // Data items, not containers: the ListBox generates a ListBoxItem for
        // each, so the item peer's Item is the string and only the generator
        // knows the row (the Settings category list and the tuning step lists).
        var list = new ListBox();
        foreach (var name in new[] { "Audio", "PTT", "Tuning" }) list.Items.Add(name);
        var (root, snapshot) = Walked(list);

        var rows = Rows(list);
        Assert.Equal(3, rows.Count);
        foreach (var row in rows) Assert.Contains(row, snapshot.PeerOwners);
        Assert.Empty(Unreachable(root, snapshot));
    });

    [Fact]
    public void A_list_view_row_counts_as_reached() => OnSta(() =>
    {
        var view = new ListView();
        foreach (var name in new[] { "F1", "F2" }) view.Items.Add(name);
        var (root, snapshot) = Walked(view);

        var rows = Enumerable.Range(0, view.Items.Count)
            .Select(i => view.ItemContainerGenerator.ContainerFromIndex(i)).OfType<ListViewItem>().ToList();
        Assert.Equal(2, rows.Count);
        foreach (var row in rows) Assert.Contains(row, snapshot.PeerOwners);
        Assert.Empty(Unreachable(root, snapshot));
    });

    [Fact]
    public void A_nested_tree_node_counts_as_reached() => OnSta(() =>
    {
        // The Key Explorer's shape: a node's owner is its parent node, so the
        // container comes from the parent's generator, not the tree's.
        var tree = new TreeView();
        var top = new TreeViewItem { Header = "Global", IsExpanded = true };
        var middle = new TreeViewItem { Header = "Radio", IsExpanded = true };
        middle.Items.Add(new TreeViewItem { Header = "Tune up" });
        middle.Items.Add("Tune down");
        top.Items.Add(middle);
        tree.Items.Add(top);
        var (root, snapshot) = Walked(tree);

        var nodes = TreeWalk.VisualDescendantsAndSelf(tree).OfType<TreeViewItem>().ToList();
        Assert.Equal(4, nodes.Count);
        foreach (var node in nodes) Assert.Contains(node, snapshot.PeerOwners);
        Assert.Empty(Unreachable(root, snapshot));
    });

    /// <summary>
    /// The positive control the brief asks for: a list whose automation peer
    /// hides its rows. The rows are focusable and have peers of their own, and
    /// no walk from the window reaches them, so the sweep must still say so.
    /// A harness that stops reporting is worse than a noisy one.
    /// </summary>
    [Fact]
    public void A_row_no_walk_reaches_is_still_reported() => OnSta(() =>
    {
        var hidden = new RowHidingListBox();
        foreach (var name in new[] { "One", "Two" }) hidden.Items.Add(name);
        var shown = new ListBox();
        shown.Items.Add("Three");
        var (root, snapshot) = Walked(hidden, shown);

        var hiddenRows = Rows(hidden);
        Assert.Equal(2, hiddenRows.Count);
        foreach (var row in hiddenRows) Assert.DoesNotContain(row, snapshot.PeerOwners);
        Assert.Contains(hidden, snapshot.PeerOwners);   // the list itself is walked

        var findings = Unreachable(root, snapshot);
        Assert.Equal(2, findings.Count);
        Assert.All(findings, f => Assert.StartsWith("ListBoxItem", f.Control, StringComparison.Ordinal));
        Assert.All(findings, f => Assert.Contains("not reachable by walking the tree", f.Detail, StringComparison.Ordinal));
        Assert.DoesNotContain(findings, f => f.Control.Contains("Three", StringComparison.Ordinal));
    });

    /// <summary>An item with no container gives no owner, and nothing throws.</summary>
    [Fact]
    public void An_item_with_no_container_is_not_an_owner() => OnSta(() =>
    {
        var list = new ListBox();
        list.Items.Add("Laid out");
        var (_, _) = Walked(list);
        var listPeer = (SelectorAutomationPeer)UIElementAutomationPeer.CreatePeerForElement(list);

        // An item the list does not hold, and one it holds but never laid out.
        Assert.Null(TreeWalk.ContainerOf(new ListBoxItemAutomationPeer("Not in the list", listPeer)));
        var unlaid = new ListBox();
        unlaid.Items.Add("Never measured");
        var unlaidPeer = (SelectorAutomationPeer)UIElementAutomationPeer.CreatePeerForElement(unlaid);
        Assert.Null(TreeWalk.ContainerOf(new ListBoxItemAutomationPeer("Never measured", unlaidPeer)));
        Assert.Null(TreeWalk.OwnerOf(new ListBoxItemAutomationPeer("Never measured", unlaidPeer)));
    });

    /// <summary>
    /// Invariant 5 counts controls, not descriptions. Two rows with no name and
    /// no text describe alike; once item peers resolve to their rows, keying on
    /// the description would merge them and hide the shared id.
    /// </summary>
    [Fact]
    public void Two_rows_sharing_an_automation_id_are_reported() => OnSta(() =>
    {
        var list = new ListBox();
        var first = new ListBoxItem();
        var second = new ListBoxItem();
        AutomationProperties.SetAutomationId(first, "row");
        AutomationProperties.SetAutomationId(second, "row");
        list.Items.Add(first);
        list.Items.Add(second);
        var (_, snapshot) = Walked(list);

        Assert.Contains(first, snapshot.PeerOwners);
        Assert.Contains(second, snapshot.PeerOwners);
        var finding = Assert.Single(InvariantChecks.UniqueAutomationIds("Test", snapshot));
        Assert.Equal("AutomationId \"row\"", finding.Control);
    });

    /// <summary>The control for the test above: distinct ids give no finding.</summary>
    [Fact]
    public void Rows_with_their_own_automation_ids_are_not_reported() => OnSta(() =>
    {
        var list = new ListBox();
        var first = new ListBoxItem();
        var second = new ListBoxItem();
        AutomationProperties.SetAutomationId(first, "row1");
        AutomationProperties.SetAutomationId(second, "row2");
        list.Items.Add(first);
        list.Items.Add(second);
        var (_, snapshot) = Walked(list);

        Assert.Empty(InvariantChecks.UniqueAutomationIds("Test", snapshot));
    });

    /// <summary>The control every mutation leaves green: an ordinary button is reached as before.</summary>
    [Fact]
    public void A_plain_button_is_reached_as_before() => OnSta(() =>
    {
        var button = new Button { Content = "Check for Updates" };
        var (root, snapshot) = Walked(button);
        Assert.Contains(button, snapshot.PeerOwners);
        Assert.Empty(Unreachable(root, snapshot));
    });

    // ------------------------------------------------------------------ helpers

    private sealed class RowHidingListBox : ListBox
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new RowHidingPeer(this);
    }

    private sealed class RowHidingPeer : FrameworkElementAutomationPeer
    {
        public RowHidingPeer(FrameworkElement owner) : base(owner) { }
        protected override List<AutomationPeer>? GetChildrenCore() => null;
        protected override string GetClassNameCore() => "RowHidingListBox";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;
        protected override string GetNameCore() => "Hidden rows";
    }

    private static List<ListBoxItem> Rows(ListBox list)
        => Enumerable.Range(0, list.Items.Count)
            .Select(i => list.ItemContainerGenerator.ContainerFromIndex(i)).OfType<ListBoxItem>().ToList();

    /// <summary>The controls laid out under one root with a peer of its own, and the root walked.</summary>
    private static (UserControl Root, TreeSnapshot Snapshot) Walked(params FrameworkElement[] controls)
    {
        var panel = new StackPanel();
        foreach (var control in controls) panel.Children.Add(control);
        var root = new UserControl { Content = panel };
        root.Measure(new Size(600, 800));
        root.Arrange(new Rect(0, 0, 600, 800));
        root.UpdateLayout();
        Assert.Null(PresentationSource.FromVisual(root));   // unhosted: nothing on the desk
        return (root, TreeWalk.Walk(root));
    }

    /// <summary>Invariant 2's unreachable-control findings, read through the sweep's own check.</summary>
    private static List<Finding> Unreachable(UserControl root, TreeSnapshot snapshot)
        => InvariantChecks.AutomationSubtreeComplete("Test", Loaded(), snapshot)
            .Where(f => f.Detail.Contains("not reachable by walking the tree", StringComparison.Ordinal))
            .ToList();

    /// <summary>
    /// The realized-dialog record, as an uninitialized object with Loaded marked
    /// fired, so the check judges the tree rather than excusing it. No window.
    /// </summary>
    private static RealizedDialog Loaded()
    {
        var realized = (RealizedDialog)RuntimeHelpers.GetUninitializedObject(typeof(RealizedDialog));
        var field = typeof(RealizedDialog).GetField("<LoadedFired>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!;
        field.SetValue(realized, true);
        Assert.True(realized.LoadedFired);
        return realized;
    }

    private static void OnSta(Action body)
    {
        Assert.Equal(ApartmentState.MTA, Thread.CurrentThread.GetApartmentState());
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { failure = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The item peer test did not finish.");
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
