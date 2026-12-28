using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using JJFlexWpf.Dialogs;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Settings, Notifications, Mode Cycle: the list shows the cycle first in its
/// order and every other mode after it, the checkbox and the two buttons act
/// on the selected mode, and only OK or Apply writes the cycle.
/// </summary>
/// <remarks>
/// <para>
/// <b>Windowless.</b> The Settings dialog is an uninitialized object
/// (<c>RuntimeHelpers.GetUninitializedObject</c>, as in
/// <c>CheckYourAudioCtrlF1Tests</c>): its constructor never runs, so no window
/// is built, shown or sourced. The section's six controls are real WPF
/// controls put into its fields by reflection and never placed in a window,
/// with the XAML's three handlers wired to them. The thread is STA because WPF
/// elements require it. The one spoken line goes to the silenced speech layer
/// (<c>Infrastructure/QuietRun</c>).
/// </para>
/// <para>
/// <b>What this cannot see:</b> the section inside the real tab, the tab
/// order, and what NVDA reads on each control. Those are a probe's or the
/// bench's.
/// </para>
/// </remarks>
public sealed class ModeCycleSettingsTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void The_cycle_comes_first_in_its_order_then_every_other_mode_and_DSB_and_SAM_are_offered()
    {
        WithOperatorConfig(null, () =>
        {
            var (dialog, list, check, up, down) = Section();
            Assert.Equal(new[] { "USB", "LSB", "CW", "DIGU", "DIGL", "AM", "FM", "DSB", "SAM" }, Rows(list));
            Assert.Contains("in the cycle", Text(list, 0));
            Assert.Contains("not in the cycle", Text(list, 7));
            Assert.DoesNotContain("nabled", Text(list, 7));

            // In words, never the radio's codes (#942).
            Assert.StartsWith("Digital USB, ", Text(list, 3));
            for (int i = 0; i < list.Items.Count; i++)
            {
                Assert.DoesNotContain("DIGU", Text(list, i));
                Assert.DoesNotContain("DIGL", Text(list, i));
            }

            // Untouched: OK writes nothing, so the setting stays "as shipped".
            Invoke(dialog, "CommitModeCycle");
            Assert.Null(AccessibilityConfig.Current.ModeCycleModes);
        });
    }

    /// <summary>#778: on until turned off, and OK alone writes the choice.</summary>
    [Fact]
    public void Speak_function_when_key_is_pressed_starts_on_and_OK_keeps_it_turned_off()
    {
        bool before = AccessibilityConfig.Current.SpeakPressedKeys;
        try
        {
            WithOperatorConfig(null, () =>
            {
                Assert.True(new AccessibilityConfig().SpeakPressedKeys);
                AccessibilityConfig.Current.SpeakPressedKeys = true;
                var (dialog, _, _, _, _) = Section();
                var box = (CheckBox)Field(dialog, "SpeakPressedKeysCheck");
                Assert.True(box.IsChecked);
                Assert.Equal(Lexicon.Get("settings.pressed_keys.check"), box.Content);

                box.IsChecked = false;
                Assert.True(AccessibilityConfig.Current.SpeakPressedKeys);   // nothing until OK
                Invoke(dialog, "CommitModeCycle");
                Assert.False(AccessibilityConfig.Current.SpeakPressedKeys);
            });
        }
        finally { AccessibilityConfig.Current.SpeakPressedKeys = before; }
    }

    private static readonly string[] Radio8600 =
        { "LSB", "USB", "AM", "CW", "DIGL", "DIGU", "SAM", "FM", "NFM", "DFM", "RTTY" };

    /// <summary>
    /// Found on the 8600 at the bench, 2026-11-07: it reports no DSB, and the
    /// page offered DSB anyway. Once the radio has reported its list, the page
    /// offers that list; a saved mode it does not hold stays in the cycle,
    /// reads "not available on this radio", and is still in the file after OK.
    /// </summary>
    [Fact]
    public void On_a_radio_without_DSB_the_page_offers_its_modes_and_keeps_a_saved_DSB()
    {
        WithOperatorConfig(new[] { "USB", "LSB", "CW", "SAM", "DSB" }, () =>
        {
            var (dialog, list, check, _, _) = Section();
            Assert.Contains("DSB", Rows(list));   // before the radio's list: the full set

            InvokeWith(dialog, "ApplyRadioModes", (IReadOnlyList<string>)Radio8600);

            var rows = Rows(list);
            Assert.Equal(new[] { "USB", "LSB", "CW", "SAM", "DSB" }, rows.Take(5));
            Assert.Contains("not available on this radio", Text(list, 4));   // the saved DSB
            Assert.DoesNotContain("not available", Text(list, 3));          // SAM, which it has
            Assert.Equal(Radio8600.Length + 1, rows.Length);                // its eleven, plus the saved DSB
            Assert.Contains("RTTY", rows);
            string note = ((TextBlock)Field(dialog, "ModeCycleMenuNote")).Text;
            Assert.DoesNotContain("DSB", note);     // not offered as a cycle-only route on this radio
            // Since #994 the Mode menu is built from the radio's own list, so
            // RTTY, which the old fixed table lacked, is in it too.
            Assert.Equal(Lexicon.Get("settings.mode_cycle.menu_note_radio_all"), note);

            // An unrelated change, then OK: DSB is still in the operator's file.
            Select(list, "DIGU");
            check.IsChecked = true;
            Invoke(dialog, "CommitModeCycle");
            Assert.Equal(new[] { "USB", "LSB", "CW", "SAM", "DSB", "DIGU" }, AccessibilityConfig.Current.ModeCycleModes);
            Assert.Contains("<Mode>DSB</Mode>", File.ReadAllText(OperatorFile));
        });
    }

    /// <summary>
    /// Codex B1 on 4ffb2106: with a saved DSB marked "not available on this
    /// radio", the note said "Every mode here except RTTY is also in the
    /// Slice menu", which took in DSB. On a radio that reported its list the
    /// note speaks of that radio's modes only; with no radio, the old wording.
    /// Since #994 (2026-11-07) the Mode menu is built from the radio's own
    /// list, so DSB with no radio, and RTTY on the 8600, are in it: this test
    /// pinned the old fixed table's gaps and changed with it.
    /// </summary>
    [Fact]
    public void With_a_saved_mode_this_radio_lacks_the_note_speaks_only_of_this_radios_modes()
    {
        WithOperatorConfig(new[] { "USB", "DSB" }, () =>
        {
            var (dialog, _, _, _, _) = Section();
            var note = (TextBlock)Field(dialog, "ModeCycleMenuNote");
            Assert.Equal(Lexicon.Get("settings.mode_cycle.menu_note_all"), note.Text);   // no radio: DSB is offered and in the menu

            InvokeWith(dialog, "ApplyRadioModes", (IReadOnlyList<string>)Radio8600);
            Assert.Equal(Lexicon.Get("settings.mode_cycle.menu_note_radio_all"), note.Text);
            Assert.DoesNotContain("DSB", note.Text);
            Assert.DoesNotContain("Every mode here", note.Text);
        });
    }

    /// <summary>
    /// The except form still has work: a saved mode no list knows (RTTY, with
    /// no radio reporting) is offered and is in no menu, and the note names it.
    /// </summary>
    [Fact]
    public void A_saved_mode_no_list_knows_is_named_as_cycle_only()
    {
        WithOperatorConfig(new[] { "USB", "RTTY" }, () =>
        {
            var (dialog, _, _, _, _) = Section();
            var note = (TextBlock)Field(dialog, "ModeCycleMenuNote");
            Assert.StartsWith("Every mode here except RTTY", note.Text);
        });
    }

    [Fact]
    public void On_a_radio_without_DSB_a_cycle_without_it_does_not_offer_it()
    {
        WithOperatorConfig(null, () =>
        {
            var (dialog, list, _, _, _) = Section();
            InvokeWith(dialog, "ApplyRadioModes", (IReadOnlyList<string>)Radio8600);
            Assert.DoesNotContain("DSB", Rows(list));
            Assert.All(Enumerable.Range(0, list.Items.Count), i => Assert.DoesNotContain("not available", Text(list, i)));
        });
    }

    private static void InvokeWith(object target, string name, object arg) =>
        (typeof(SettingsDialog).GetMethod(name, Private | BindingFlags.DeclaredOnly)
            ?? throw new InvalidOperationException("SettingsDialog has no " + name)).Invoke(target, new[] { arg });

    [Fact]
    public void The_page_promises_only_the_routes_that_exist()
    {
        // Codex B2 on 908aa3da: the page said a mode left out "is still there
        // in the Mode menu and on its own key". DSB was offered and was in
        // neither, and only seven modes have a key. The note names every
        // offered mode the Mode menu does not list, worked out from the list
        // the menu is built from, and nothing promises a key. Since #994
        // (2026-11-07) the menu is built from ModeCycle.KnownModes, so with no
        // radio every offered mode, DSB among them, is in it.
        WithOperatorConfig(null, () =>
        {
            var (dialog, list, _, _, _) = Section();
            string intro = ((TextBlock)Field(dialog, "ModeCycleIntro")).Text;
            string note = ((TextBlock)Field(dialog, "ModeCycleMenuNote")).Text;

            Assert.DoesNotContain("own key", intro + " " + note);
            Assert.DoesNotContain("DSB", note);
            Assert.True(ModeCycle.Contains(ModeCycle.KnownModes(null), "DSB"));   // positive control: DSB is offered, and in the menu
            foreach (string mode in Rows(list))
            {
                bool inMenu = ModeCycle.Contains(ModeCycle.KnownModes(null), mode);
                Assert.True(inMenu || note.Contains(mode),
                    mode + " is not in the Mode menu and the note does not say so");
                if (inMenu) Assert.DoesNotContain(" " + mode + " ", " " + note.Replace(",", " ").Replace(".", " ") + " ");
            }
        });
    }

    [Fact]
    public void Checking_SAM_adds_it_to_the_end_of_the_cycle_and_OK_saves_it()
    {
        WithOperatorConfig(null, () =>
        {
            var (dialog, list, check, up, down) = Section();
            Select(list, "SAM");
            Assert.False(check.IsChecked);
            Assert.False(up.IsEnabled);     // reordering is for cycle members
            Assert.False(down.IsEnabled);

            check.IsChecked = true;

            Assert.Equal("SAM", Rows(list)[7]);
            Assert.Equal("SAM", Rows(list)[list.SelectedIndex]);   // the selection followed it
            Assert.True(up.IsEnabled);
            Assert.False(down.IsEnabled);

            Invoke(dialog, "CommitModeCycle");
            Assert.Equal(new[] { "USB", "LSB", "CW", "DIGU", "DIGL", "AM", "FM", "SAM" },
                AccessibilityConfig.Current.ModeCycleModes);

            // ...and into the operator file the application loads, not only
            // the object in memory (Codex B1 on 908aa3da).
            string onDisk = File.ReadAllText(OperatorFile);
            Assert.Contains("<Mode>SAM</Mode>", onDisk);
        });
    }

    [Fact]
    public void Move_up_and_unchecking_change_the_saved_order()
    {
        WithOperatorConfig(new[] { "USB", "LSB", "CW" }, () =>
        {
            var (dialog, list, check, up, down) = Section();
            Select(list, "CW");
            up.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(new[] { "USB", "CW", "LSB" }, Rows(list).Take(3));
            Assert.Equal("CW", Rows(list)[list.SelectedIndex]);

            Select(list, "USB");
            check.IsChecked = false;
            Assert.Equal(new[] { "CW", "LSB" }, Rows(list).Take(2));

            Invoke(dialog, "CommitModeCycle");
            Assert.Equal(new[] { "CW", "LSB" }, AccessibilityConfig.Current.ModeCycleModes);
        });
    }

    [Fact]
    public void Without_OK_nothing_is_written()
    {
        WithOperatorConfig(new[] { "CW" }, () =>
        {
            var (_, list, check, _, _) = Section();
            Select(list, "USB");
            check.IsChecked = true;
            // Cancel never calls CommitModeCycle.
            Assert.Equal(new[] { "CW" }, AccessibilityConfig.Current.ModeCycleModes);
        });
    }

    private static (SettingsDialog Dialog, ListBox List, CheckBox Check, Button Up, Button Down) Section()
    {
        var dialog = (SettingsDialog)RuntimeHelpers.GetUninitializedObject(typeof(SettingsDialog));
        var list = new ListBox();
        var check = new CheckBox();
        var up = new Button();
        var down = new Button();
        Put(dialog, "SpeakPressedKeysCheck", new CheckBox());
        Put(dialog, "ModeCycleGroup", new GroupBox());
        Put(dialog, "ModeCycleIntro", new TextBlock());
        Put(dialog, "ModeCycleMenuNote", new TextBlock());
        Put(dialog, "ModeCycleList", list);
        Put(dialog, "ModeCycleIncludeCheck", check);
        Put(dialog, "ModeCycleMoveUpButton", up);
        Put(dialog, "ModeCycleMoveDownButton", down);

        list.SelectionChanged += (SelectionChangedEventHandler)Handler(typeof(SelectionChangedEventHandler), dialog, "ModeCycleList_SelectionChanged");
        var toggled = (RoutedEventHandler)Handler(typeof(RoutedEventHandler), dialog, "ModeCycleIncludeCheck_Changed");
        check.Checked += toggled;
        check.Unchecked += toggled;
        up.Click += (RoutedEventHandler)Handler(typeof(RoutedEventHandler), dialog, "ModeCycleMoveUpButton_Click");
        down.Click += (RoutedEventHandler)Handler(typeof(RoutedEventHandler), dialog, "ModeCycleMoveDownButton_Click");

        Invoke(dialog, "InitializeModeCycle");
        return (dialog, list, check, up, down);
    }

    private static string[] Rows(ListBox list) =>
        list.Items.Cast<ListBoxItem>().Select(i => (string)i.Tag).ToArray();

    private static string Text(ListBox list, int i) => (string)((ListBoxItem)list.Items[i]).Content;

    private static void Select(ListBox list, string mode) =>
        list.SelectedIndex = Array.IndexOf(Rows(list), mode);

    [ThreadStatic] private static string? _operatorFile;
    private static string OperatorFile => _operatorFile ?? throw new InvalidOperationException("no operator file");

    /// <summary>
    /// Give the run an operator file in a temporary folder, loaded through the
    /// application's own load, so a commit writes where start-up reads.
    /// </summary>
    private static void WithOperatorConfig(string[]? cycle, Action body)
    {
        var current = typeof(AccessibilityConfig).GetProperty(nameof(AccessibilityConfig.Current))!;
        var saved = current.GetValue(null);
        string dir = Path.Combine(Path.GetTempPath(), "jjflex-modecycle-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            ForgetHome();
            new AccessibilityConfig { ModeCycleModes = cycle }.Save(dir, "op");
            AccessibilityConfig.Load(dir, "op");
            string file = Directory.GetFiles(dir).Single();
            Run(() => { _operatorFile = file; body(); });
        }
        finally
        {
            ForgetHome();
            current.SetValue(null, saved);
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static void ForgetHome() =>
        typeof(AccessibilityConfig).GetMethod("ForgetHomeForTests", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, null);

    private static void Run(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (TargetInvocationException ex) { failure = ex.InnerException ?? ex; }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "The test thread did not finish.");
        if (failure != null) throw failure;
    }

    private static Delegate Handler(Type type, object target, string name) =>
        Delegate.CreateDelegate(type, target,
            typeof(SettingsDialog).GetMethod(name, Private)
            ?? throw new InvalidOperationException("SettingsDialog has no " + name));

    private static object Field(object target, string name) =>
        (typeof(SettingsDialog).GetField(name, Private | BindingFlags.Public)
            ?? throw new InvalidOperationException("SettingsDialog has no field " + name)).GetValue(target)!;

    private static void Put(object target, string name, object? value) =>
        (typeof(SettingsDialog).GetField(name, Private | BindingFlags.Public)
            ?? throw new InvalidOperationException("SettingsDialog has no field " + name)).SetValue(target, value);

    private static void Invoke(object target, string name) =>
        (typeof(SettingsDialog).GetMethod(name, Private | BindingFlags.DeclaredOnly)
            ?? throw new InvalidOperationException("SettingsDialog has no " + name)).Invoke(target, null);
}
