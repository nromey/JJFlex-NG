using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;
using Keys = System.Windows.Forms.Keys;

namespace JJFlexWpf.Tests;

/// <summary>
/// The window over a layer's key list (#158): the real ShowHelpDialog, shown,
/// with keys raised on the row that has the focus. What <see cref="LayerKeyListTests"/>
/// cannot show: focus follows the list, the groups are UI Automation groups
/// with their names, and a layer's key leaves the window open.
/// </summary>
/// <remarks>
/// <b>WINDOW-BUILDING. Run it ONLY through <c>tools/deskrun</c>, alone, named in
/// the filter</b>, never in a plain <c>dotnet test</c> and never in the merge
/// filter's windowless list.
/// </remarks>
public sealed class LayerKeyListWindowTests
{
    private sealed class FakeLayer : ILayerListHost
    {
        public List<Keys> Pressed { get; } = new();
        public bool On { get; private set; }
        public bool IsLive { get; set; } = true;
        public bool Press(Keys chord, bool isRepeat) { Pressed.Add(chord); if (chord == Keys.N) On = !On; return true; }
        public string? StatedName(Keys chord, string name) => chord == Keys.N ? ValueSubLayer.OnOffName(name, On) : null;
        public void OpenExplorer() { }
    }

    private static void Raise(Key key)
    {
        var target = (UIElement)Keyboard.FocusedElement;
        var source = PresentationSource.FromVisual(target)!;
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
        { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(args);
        if (!args.Handled)
            target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
            { RoutedEvent = Keyboard.KeyDownEvent });
        UiThread.Drain();
    }

    private static ShowHelpDialog Dialog(string context, ILayerListHost? host)
    {
        Lexicon.Load(Lexicon.Partitions);
        var model = KeyLayerHelp.Prepare(context, null, host);
        return new ShowHelpDialog { Title = model.Title, KeyList = model.List };
    }

    [Fact]
    public void Focus_moves_with_the_list_a_layer_key_leaves_it_open_and_Escape_closes_it()
    {
        var layer = new FakeLayer();
        var seen = UiThread.RunWithTimeout(() =>
        {
            var dialog = Dialog(KeyInventory.NoiseLayerContext, layer);
            using var realized = RealizedDialog.Realize(dialog, Sweep.Strategy);
            UiThread.Drain();
            var list = dialog.KeyList!;
            var heard = new List<string> { "start " + FocusedRow() };
            bool closed = false;
            dialog.Closed += (_, _) => closed = true;

            Raise(Key.PageDown);
            heard.Add("page down " + FocusedRow() + " " + list.Index);
            Raise(Key.Up);
            heard.Add("up " + FocusedRow() + " " + list.Index);
            Raise(Key.N);
            heard.Add("n " + FocusedRow() + " " + list.Index + " closed=" + closed);
            Raise(Key.Tab);
            heard.Add("tab reaches the layer=" + layer.Pressed.Contains(Keys.Tab));
            return (heard, rows: list.Rows.Select(r => r.SpokenText).ToList(), realized.LoadedFired);
        }, TimeSpan.FromSeconds(60));

        Assert.True(seen.LoadedFired);
        Assert.Equal("start " + seen.rows[0], seen.heard[0]);
        Assert.Equal("page down " + seen.rows[10] + " 10", seen.heard[1]);
        Assert.Equal("up " + seen.rows[9] + " 9", seen.heard[2]);
        Assert.Equal("n " + seen.rows[9] + " 9 closed=False", seen.heard[3]);
        Assert.Equal("tab reaches the layer=False", seen.heard[4]);
        Assert.Equal(new[] { Keys.N }, layer.Pressed);
    }

    private static string FocusedRow() =>
        Keyboard.FocusedElement is ListBoxItem item ? AutomationProperties.GetName(item) : "not a row: " + Keyboard.FocusedElement;

    [Fact]
    public void The_groups_are_automation_groups_named_as_the_list_names_them_with_their_rows_inside()
    {
        var seen = UiThread.RunWithTimeout(() =>
        {
            var dialog = Dialog(KeyInventory.NoiseLayerContext, new FakeLayer());
            using var realized = RealizedDialog.Realize(dialog, Sweep.Strategy);
            UiThread.Drain();
            var box = (ListBox)dialog.FindName("HelpListBox");
            var peer = UIElementAutomationPeer.CreatePeerForElement(box);
            var groups = peer.GetChildren().Where(p => p.GetAutomationControlType() == AutomationControlType.Group)
                .Select(p => (Name: p.GetName(), Rows: (p.GetChildren() ?? new List<AutomationPeer>())
                    .Where(c => c.GetAutomationControlType() == AutomationControlType.ListItem).Select(c => c.GetName()).ToList()))
                .ToList();
            var expected = dialog.KeyList!.Rows.GroupBy(r => r.GroupName)
                .Select(g => (g.Key, g.Select(r => r.SpokenText).ToList())).ToList();
            return (groups, expected, help: AutomationProperties.GetHelpText(box), how: dialog.KeyList.HowItWorks,
                name: AutomationProperties.GetName(box), count: dialog.KeyList.KeyCount, dialog.Title);
        }, TimeSpan.FromSeconds(60));

        Assert.Equal(seen.expected.Select(g => g.Key), seen.groups.Select(g => g.Name));
        foreach (var (expected, got) in seen.expected.Zip(seen.groups)) Assert.Equal(expected.Item2, got.Rows);
        Assert.Equal(seen.how, seen.help);
        Assert.Contains(seen.count + " items", seen.name);
        Assert.Contains(seen.count + " keys", seen.Title);
    }

    [Fact]
    public void The_per_field_help_on_Home_keeps_its_letter_jump()
    {
        var seen = UiThread.RunWithTimeout(() =>
        {
            var dialog = new ShowHelpDialog
            {
                HelpItems = new List<(string, string)> { ("A", "first"), ("M", "mute"), ("Z", "last") },
            };
            using var realized = RealizedDialog.Realize(dialog, Sweep.Strategy);
            UiThread.Drain();
            Raise(Key.M);
            return ((ListBox)dialog.FindName("HelpListBox")).SelectedIndex;
        }, TimeSpan.FromSeconds(60));
        Assert.Equal(1, seen);
    }
}
