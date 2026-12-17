using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using JJFlexWpf.Dialogs;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Sprint 49 words, repair round six (#736): in Settings, Audio, Noise
/// reduction, checking or unchecking an "is a favourite" box keeps that same
/// box, and Move up or Move down in the order list keeps the moved row. Found
/// at the bench on <c>065d501e</c>: Space on a box said "checked", then focus
/// fell to the Settings window and NVDA read the whole dialog, because the
/// refill cleared every box and built them new; Move up left focus on the list
/// itself, because the refill cleared every row.
/// </summary>
/// <remarks>
/// <para>
/// <b>Windowless.</b> The dialog is an uninitialized object
/// (<c>RuntimeHelpers.GetUninitializedObject</c>, as in
/// <c>ModeCycleSettingsTests</c> and <c>AdvancedDepthResetTests</c>): its
/// constructor never runs, so no window is built, shown or sourced. The noise
/// group is built by its own <c>InitializeNoiseSettings</c> into an unhosted
/// panel on a private STA thread with no presentation source. Speech goes to the
/// silenced speech layer (<c>Infrastructure/QuietRun</c>).
/// </para>
/// <para>
/// <b>What this proves, and what it cannot.</b> Keyboard focus needs a visible
/// element in a window, so it cannot be set or read here. What is asserted is
/// what WPF keyboard focus rests on: the element object. The box the operator
/// pressed, and the order row they moved, are the same objects after the change
/// and never leave their parent, so focus has nothing to fall from. Whether NVDA
/// then says only "checked" (and, on a move, only the moved sentence) is the
/// bench's to hear.
/// </para>
/// </remarks>
public sealed class FavouriteCheckFocusKeptTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    public FavouriteCheckFocusKeptTests() => NoiseReductionPerChannelTests.AssertWindowless();

    [Fact]
    public void Checking_a_favourite_box_keeps_every_box_and_the_pressed_one_reads_checked()
    {
        OnSta(() =>
        {
            var (dialog, config, checks, list) = Group("nr2", "nr4");
            var before = checks.Children.Cast<UIElement>().ToList();
            var box = Box(checks, "rnnoise");
            Assert.False(box.IsChecked);
            Assert.Null(PresentationSource.FromVisual(box));

            box.IsChecked = true;   // what Space does: Checked, then AddFavourite and the refill

            Assert.Equal(new[] { "nr2", "nr4", "rnnoise" }, config.NoiseFavourites.Select(f => f.EngineId));
            AssertSameBoxes(before, checks);
            Assert.Same(box, Box(checks, "rnnoise"));
            Assert.True(box.IsChecked);
            Assert.Same(checks, VisualTreeHelper.GetParent(box) ?? LogicalTreeHelper.GetParent(box));
            Assert.Equal(new[] { "1. NR2", "2. NR4", "3. RNNoise" }, Rows(list).Select(Text));
        });
    }

    [Fact]
    public void Unchecking_a_favourite_box_keeps_every_box_and_the_pressed_one_reads_not_checked()
    {
        OnSta(() =>
        {
            var (dialog, config, checks, list) = Group("nr2", "nr4", "rnnoise");
            var before = checks.Children.Cast<UIElement>().ToList();
            var box = Box(checks, "nr4");
            Assert.True(box.IsChecked);

            box.IsChecked = false;  // Unchecked, then RemoveFavourites and the refill

            Assert.Equal(new[] { "nr2", "rnnoise" }, config.NoiseFavourites.Select(f => f.EngineId));
            AssertSameBoxes(before, checks);
            Assert.Same(box, Box(checks, "nr4"));
            Assert.False(box.IsChecked);
            Assert.Equal(new[] { "1. NR2", "2. RNNoise" }, Rows(list).Select(Text));
        });
    }

    [Fact]
    public void A_refill_after_Apply_brought_another_copys_change_keeps_every_box_and_shows_the_change()
    {
        OnSta(() =>
        {
            // Apply took the list on disk with another copy's NNR merged in, then refilled (NativeMenuBar's
            // ShowNoiseFavouritesAgain). The boxes stay; the NNR box now reads checked; the order list matches.
            var (dialog, config, checks, list) = Group("nr2", "nr4");
            var before = checks.Children.Cast<UIElement>().ToList();
            var rowsBefore = Rows(list);
            config.NoiseFavourites = new List<NoiseFavourite>
            {
                new() { EngineId = "nr2" }, new() { EngineId = "nr4" }, new() { EngineId = "nnr", Model = "standard" },
            };

            dialog.ShowNoiseFavouritesAgain();

            AssertSameBoxes(before, checks);
            Assert.True(Box(checks, "nnr").IsChecked);
            Assert.True(Box(checks, "nr2").IsChecked);
            Assert.False(Box(checks, "rnnoise").IsChecked);
            Assert.Equal(3, Rows(list).Count);
            Assert.Same(rowsBefore[0], Rows(list)[0]);
            Assert.Same(rowsBefore[1], Rows(list)[1]);
            Assert.StartsWith("1. NR2", Text(Rows(list)[0]));
            Assert.StartsWith("3. ", Text(Rows(list)[2]));
        });
    }

    [Fact]
    public void Move_up_keeps_the_moved_row_which_never_leaves_the_list_and_stays_selected()
    {
        OnSta(() =>
        {
            var (dialog, config, checks, list) = Group("nr2", "nr4", "rnnoise");
            var rowsBefore = Rows(list);
            var moved = rowsBefore[2];
            list.SelectedIndex = 2;
            var removed = WatchRemovals(list);

            Call(dialog, "MoveSelected", -1);   // Move up (Alt+U)

            Assert.Equal(new[] { "nr2", "rnnoise", "nr4" }, config.NoiseFavourites.Select(f => f.EngineId));
            Assert.Equal(new[] { "1. NR2", "2. RNNoise", "3. NR4" }, Rows(list).Select(Text));
            Assert.Same(moved, Rows(list)[1]);
            Assert.DoesNotContain(moved, removed);
            Assert.Same(moved, list.SelectedItem);
            Assert.Equal(rowsBefore.OrderBy(Id), Rows(list).OrderBy(Id));   // no row was built new
        });
    }

    [Fact]
    public void Move_down_and_a_typed_position_keep_the_moved_row_which_never_leaves_the_list()
    {
        OnSta(() =>
        {
            var (dialog, config, checks, list) = Group("nr2", "nr4", "rnnoise");
            var nr2 = Rows(list)[0];
            list.SelectedIndex = 0;
            var removed = WatchRemovals(list);

            Call(dialog, "MoveSelected", +1);   // Move down

            Assert.Equal(new[] { "1. NR4", "2. NR2", "3. RNNoise" }, Rows(list).Select(Text));
            Assert.Same(nr2, Rows(list)[1]);
            Assert.Same(nr2, list.SelectedItem);
            Assert.DoesNotContain(nr2, removed);

            // A typed position takes RNNoise from third to first: the moved row stays, the others go round it.
            var rnnoise = Rows(list)[2];
            list.SelectedIndex = 2;
            removed.Clear();
            Call(dialog, "MoveTo", 2, 1);

            Assert.Equal(new[] { "1. RNNoise", "2. NR4", "3. NR2" }, Rows(list).Select(Text));
            Assert.Same(rnnoise, Rows(list)[0]);
            Assert.Same(rnnoise, list.SelectedItem);
            Assert.DoesNotContain(rnnoise, removed);
        });
    }

    [Fact]
    public void A_rebuild_finds_the_box_to_focus_by_engine_not_by_place()
    {
        OnSta(() =>
        {
            var (dialog, config, checks, list) = Group("nr2");
            // Put the boxes in another order, as a rebuild with a different engine list would; the box to give
            // focus back to is the same engine's, wherever it now stands.
            var boxes = checks.Children.Cast<CheckBox>().ToList();
            checks.Children.Clear();
            for (int i = boxes.Count - 1; i >= 0; i--) checks.Children.Add(boxes[i]);

            var found = (CheckBox?)typeof(SettingsDialog).GetMethod("FavouriteCheckFor", Private)!.Invoke(dialog, new object?[] { "nr4" });

            Assert.NotNull(found);
            Assert.Same(Box(checks, "nr4"), found);
            Assert.Null(typeof(SettingsDialog).GetMethod("FavouriteCheckFor", Private)!.Invoke(dialog, new object?[] { "no-such-engine" }));
        });
    }

    // ── The group, built windowless ──────────────────────────────────────

    private static (SettingsDialog Dialog, AudioOutputConfig Config, StackPanel Checks, ListBox List) Group(params string[] favourites)
    {
        var dialog = (SettingsDialog)RuntimeHelpers.GetUninitializedObject(typeof(SettingsDialog));
        var config = new AudioOutputConfig
        {
            NoiseFavourites = favourites.Select(id => new NoiseFavourite { EngineId = id }).ToList(),
        };
        Put(dialog, "_audioConfig", config);
        Put(dialog, "AudioTabPanel", new StackPanel());
        Call(dialog, "InitializeNoiseSettings");
        var checks = (StackPanel)Get(dialog, "_noiseFavouriteChecks");
        var list = (ListBox)Get(dialog, "_noiseFavouriteOrder");
        Assert.Null(PresentationSource.FromVisual(list));
        return (dialog, config, checks, list);
    }

    /// <summary>The engine's box, found by the name the operator hears, so the lookup is the same before and after the fix.</summary>
    private static CheckBox Box(StackPanel checks, string engineId)
    {
        var entry = new DenoiseEngineCatalog().Find(engineId) ?? throw new InvalidOperationException("no engine " + engineId);
        string name = Lexicon.Get("audio.noise_settings.favourite_check", ("engine", Lexicon.Get(entry.LabelKey)));
        return checks.Children.OfType<CheckBox>().Single(c => AutomationProperties.GetName(c) == name);
    }

    private static void AssertSameBoxes(List<UIElement> before, StackPanel checks)
    {
        var after = checks.Children.Cast<UIElement>().ToList();
        Assert.Equal(before.Count, after.Count);
        for (int i = 0; i < before.Count; i++)
            Assert.True(ReferenceEquals(before[i], after[i]), $"box {i} was built new by the refill");
    }

    private static List<object> Rows(ListBox list) => list.Items.Cast<object>().ToList();

    private static string Text(object row) => row is ContentControl c ? c.Content as string ?? "" : row as string ?? "";

    private static int Id(object row) => RuntimeHelpers.GetHashCode(row);

    private static List<object> WatchRemovals(ListBox list)
    {
        var removed = new List<object>();
        ((INotifyCollectionChanged)list.Items).CollectionChanged += (s, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset) removed.Add("reset");
            if (e.OldItems != null) foreach (object o in e.OldItems) removed.Add(o);
        };
        return removed;
    }

    private static void OnSta(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (TargetInvocationException ex) { failure = ex.InnerException ?? ex; }
            catch (Exception ex) { failure = ex; }
            finally { try { SpeechStateReset.Now(); } catch { } }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "The test thread did not finish.");
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static object Get(object target, string name) =>
        (typeof(SettingsDialog).GetField(name, Private | BindingFlags.Public)
            ?? throw new InvalidOperationException("SettingsDialog has no field " + name)).GetValue(target)!;

    private static void Put(object target, string name, object? value) =>
        (typeof(SettingsDialog).GetField(name, Private | BindingFlags.Public)
            ?? throw new InvalidOperationException("SettingsDialog has no field " + name)).SetValue(target, value);

    private static void Call(object target, string name, params object[] args) =>
        (typeof(SettingsDialog).GetMethod(name, Private)
            ?? throw new InvalidOperationException("SettingsDialog has no " + name)).Invoke(target, args);
}
