using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using JJFlexWpf.Controls;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #694 repair round 1: the Audio tab and Per-radio settings together, through the
/// Settings dialog's own handlers on its own controls. The model tests in
/// <see cref="PcAudioChoiceEditsTests"/> were green with every defect below in place,
/// because none of them ran a handler: Codex's two checks of 2026-12-18 found that
/// after Apply the Audio tab's next PC audio choice was lost, that a live checkbox save
/// left the Audio combo showing a choice it had just discarded, that the status line
/// described the saved mode while the combo showed a pending one, and that a save that
/// failed was treated as a save.
/// </summary>
/// <remarks>
/// <para><b>Windowless.</b> The Settings dialog is an uninitialized object
/// (<c>RuntimeHelpers.GetUninitializedObject</c>, as in <c>ModeCycleSettingsTests</c>):
/// its constructor never runs, so no window is built, shown or sourced. Its named
/// controls are plain WPF controls put into its fields by reflection on a private STA
/// thread, never placed in a window, with the XAML's handlers wired to them; the test
/// thread is asserted MTA. The radio is an unconnected <see cref="FlexBase"/> marked
/// connected by its fields, with PC audio marked on by its field, so no audio stream
/// is ever started: every checkbox press here turns PC audio OFF. Speech goes to the
/// silenced speech layer (<see cref="QuietRun"/>). Settings files are written in the
/// test run's own isolated settings root (<see cref="TestSettingsRoot"/>), one fresh
/// serial per test.</para>
/// <para><b>What this cannot see:</b> what a screen reader says as the combo is
/// repainted, and where the focus is. Those are the harness's.</para>
/// </remarks>
[Collection("TuneDoors")]
public sealed class PcAudioAudioTabTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    public PcAudioAudioTabTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
    }

    // ---------------------------------------------------------------- repair 1

    /// <summary>
    /// Codex's sequence (both checks): connected, "then as I leave it" saved; Always on
    /// chosen on Per-radio settings; the Audio tab shows it; Apply pressed while the
    /// Audio tab is showing. Then two choices on the Audio tab without leaving it: each
    /// is saved. Until this round the commit dropped the Audio tab's cached settings and
    /// nothing reloaded them, so the next choice returned at once and the file kept
    /// Always on.
    /// </summary>
    [Fact]
    public void After_Apply_on_the_Audio_tab_the_next_two_Audio_choices_are_saved() => OnSta(() =>
    {
        string a = Serial();
        Seed(a, PcAudioConnectOutcome.OffThenAsLeft);
        var tab = Tab.Open(a, pcAudioOn: false);

        tab.PerRadioChoose(PcAudioConnectOutcome.AlwaysOn);
        tab.AudioTabShown();
        Assert.Equal((int)PcAudioOnConnectModes.AlwaysOn, tab.AudioCombo.SelectedIndex);
        Assert.Contains(Pending, tab.Status.Text);

        Assert.True(tab.Apply());
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, OnFile(a));   // the commit ran and saved (reachability)
        Assert.DoesNotContain(Pending, tab.Status.Text);          // nothing pending after Apply
        Assert.Equal((int)PcAudioOnConnectModes.AlwaysOn, tab.AudioCombo.SelectedIndex);   // the file, read again

        tab.AudioChoose(PcAudioOnConnectModes.AlwaysOff);
        Assert.Equal(PcAudioOnConnectModes.AlwaysOff, RadioConfig.LoadForRadio(a).PcAudioOnConnect);
        tab.AudioChoose(PcAudioOnConnectModes.RememberLast);
        Assert.Equal(PcAudioOnConnectModes.RememberLast, RadioConfig.LoadForRadio(a).PcAudioOnConnect);
        Assert.Equal((int)PcAudioOnConnectModes.RememberLast, tab.AudioCombo.SelectedIndex);
    });

    /// <summary>The same after an Apply that saved PC audio for ANOTHER radio: the commit
    /// dropped the cache on any PC audio save, so the connected radio's next Audio
    /// choice was lost too.</summary>
    [Fact]
    public void After_Apply_saved_another_radio_the_next_Audio_choice_is_saved() => OnSta(() =>
    {
        string a = Serial(), b = Serial();
        Seed(a, PcAudioConnectOutcome.OffThenAsLeft);
        Seed(b, PcAudioConnectOutcome.OffThenAsLeft);
        var tab = Tab.Open(a, pcAudioOn: false);

        tab.MoveTo(b);
        tab.PerRadioChoose(PcAudioConnectOutcome.AlwaysOn);
        tab.AudioTabShown();
        Assert.Equal((int)PcAudioOnConnectModes.RememberLast, tab.AudioCombo.SelectedIndex);   // A's, untouched

        Assert.True(tab.Apply());
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, OnFile(b));    // B saved (reachability)
        Assert.Equal(PcAudioConnectOutcome.OffThenAsLeft, OnFile(a));

        tab.AudioChoose(PcAudioOnConnectModes.AlwaysOff);
        Assert.Equal(PcAudioOnConnectModes.AlwaysOff, RadioConfig.LoadForRadio(a).PcAudioOnConnect);
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, OnFile(b));
    });

    // ---------------------------------------------------------------- repair 2

    /// <summary>
    /// Codex's sequence (both checks): connected, Always off saved, PC audio on now.
    /// "On when it connects, then as I leave it" is chosen on Per-radio settings and the
    /// Audio tab shows it as "As I left it". The live checkbox then turns PC audio off,
    /// which saves the remembered choice: the pending choice it overlaps is dropped (the
    /// later deliberate edit wins), so the Audio combo must say Always off, as Per-radio
    /// settings and the file do. Until this round it went on saying "As I left it".
    /// </summary>
    [Fact]
    public void A_checkbox_save_that_drops_a_pending_choice_repaints_the_Audio_combo() => OnSta(() =>
    {
        string a = Serial();
        Seed(a, PcAudioConnectOutcome.AlwaysOff);
        var tab = Tab.Open(a, pcAudioOn: true);

        tab.PerRadioChoose(PcAudioConnectOutcome.OnThenAsLeft);
        tab.AudioTabShown();
        Assert.Equal((int)PcAudioOnConnectModes.RememberLast, tab.AudioCombo.SelectedIndex);

        tab.CheckOff();
        Assert.False(tab.Rig.PCAudio);                                               // the handler ran (reachability)
        Assert.Equal(PcAudioConnectOutcome.AlwaysOff, tab.PerRadioShown);            // the pending choice was dropped
        Assert.Equal(PcAudioOnConnectModes.AlwaysOff, RadioConfig.LoadForRadio(a).PcAudioOnConnect);
        Assert.Equal((int)PcAudioOnConnectModes.AlwaysOff, tab.AudioCombo.SelectedIndex);
        Assert.DoesNotContain(Pending, tab.Status.Text);

        // The next choice on the Audio tab is still saved.
        tab.AudioChoose(PcAudioOnConnectModes.AlwaysOn);
        Assert.Equal(PcAudioOnConnectModes.AlwaysOn, RadioConfig.LoadForRadio(a).PcAudioOnConnect);
    });

    /// <summary>Control, the ruled overlap rule: a pending Always choice survives a
    /// checkbox save, which records only the remembered on or off, so the Audio combo
    /// keeps showing it, and Apply saves it.</summary>
    [Fact]
    public void Control_a_pending_Always_choice_survives_a_checkbox_save_and_the_Audio_combo_keeps_it() => OnSta(() =>
    {
        string a = Serial();
        Seed(a, PcAudioConnectOutcome.OffThenAsLeft);
        var tab = Tab.Open(a, pcAudioOn: true);

        tab.PerRadioChoose(PcAudioConnectOutcome.AlwaysOn);
        tab.AudioTabShown();
        Assert.Equal((int)PcAudioOnConnectModes.AlwaysOn, tab.AudioCombo.SelectedIndex);

        tab.CheckOff();
        Assert.False(tab.Rig.PCAudio);
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, tab.PerRadioShown);
        Assert.Equal((int)PcAudioOnConnectModes.AlwaysOn, tab.AudioCombo.SelectedIndex);
        Assert.Contains(Pending, tab.Status.Text);

        Assert.True(tab.Apply());
        var saved = RadioConfig.LoadForRadio(a);
        Assert.Equal(PcAudioOnConnectModes.AlwaysOn, saved.PcAudioOnConnect);
        Assert.True(saved.PcAudioLastStateKnown);
        Assert.False(saved.PcAudioLastOn);                                           // the checkbox's remembered off
    });

    // ---------------------------------------------------------------- repair 3

    /// <summary>
    /// The tabs check's sequence: Always off saved, Always on chosen on Per-radio
    /// settings, then the Audio tab. Its combo shows Always on, so its status line says
    /// what Always on does, and that the change is not saved yet. Until this round it
    /// said what the saved Always off does, beside a combo saying Always on.
    /// </summary>
    [Theory]
    [InlineData(PcAudioConnectOutcome.AlwaysOff, PcAudioConnectOutcome.AlwaysOn, "settings.audio.pc_audio_next_every_connect_on", "settings.audio.pc_audio_next_every_connect_off")]
    [InlineData(PcAudioConnectOutcome.AlwaysOn, PcAudioConnectOutcome.OffThenAsLeft, "settings.audio.pc_audio_next_remember_off", "settings.audio.pc_audio_next_every_connect_on")]
    [InlineData(PcAudioConnectOutcome.OnThenAsLeft, PcAudioConnectOutcome.AlwaysOff, "settings.audio.pc_audio_next_every_connect_off", "settings.audio.pc_audio_next_remember_on")]
    [InlineData(PcAudioConnectOutcome.OffThenAsLeft, PcAudioConnectOutcome.OnThenAsLeft, "settings.audio.pc_audio_next_remember_on", "settings.audio.pc_audio_next_remember_off")]
    [InlineData(PcAudioConnectOutcome.NotChosenYet, PcAudioConnectOutcome.OffThenAsLeft, "settings.audio.pc_audio_next_remember_off", "settings.audio.pc_audio_next_automatic")]
    public void The_Audio_status_says_what_the_pending_choice_the_combo_shows_would_do(
        PcAudioConnectOutcome saved, PcAudioConnectOutcome pending, string says, string notSays) => OnSta(() =>
    {
        string a = Serial();
        Seed(a, saved);
        var tab = Tab.Open(a, pcAudioOn: false);

        tab.PerRadioChoose(pending);
        tab.AudioTabShown();
        Assert.Equal((int)PcAudioConnectChoice.ModeOf(pending), tab.AudioCombo.SelectedIndex);
        Assert.Contains(Next(says), tab.Status.Text);
        Assert.DoesNotContain(Next(notSays), tab.Status.Text);
        Assert.Contains(Pending, tab.Status.Text);                                   // and that it is not saved yet
    });

    /// <summary>With nothing pending the status line says what the saved choice will ask
    /// for at the next connection, whatever PC audio is doing now: a remembered on, a
    /// remembered off and nothing remembered are three sentences, though the combo shows
    /// one item for all three. Nothing is said about a change.</summary>
    [Theory]
    [InlineData(PcAudioConnectOutcome.OnThenAsLeft, "settings.audio.pc_audio_next_remember_on")]
    [InlineData(PcAudioConnectOutcome.OffThenAsLeft, "settings.audio.pc_audio_next_remember_off")]
    [InlineData(PcAudioConnectOutcome.NotChosenYet, "settings.audio.pc_audio_next_automatic")]
    [InlineData(PcAudioConnectOutcome.AlwaysOn, "settings.audio.pc_audio_next_every_connect_on")]
    [InlineData(PcAudioConnectOutcome.AlwaysOff, "settings.audio.pc_audio_next_every_connect_off")]
    public void With_nothing_pending_the_Audio_status_says_what_the_saved_choice_will_ask_for(
        PcAudioConnectOutcome saved, string says) => OnSta(() =>
    {
        foreach (bool on in new[] { false, true })
        {
            string a = Serial();
            Seed(a, saved);
            var tab = Tab.Open(a, pcAudioOn: on);

            Assert.Equal((int)PcAudioConnectChoice.ModeOf(saved), tab.AudioCombo.SelectedIndex);
            Assert.StartsWith(Lexicon.Get(on ? "settings.audio.pc_audio_on" : "settings.audio.pc_audio_off"), tab.Status.Text);
            Assert.EndsWith(Next(says), tab.Status.Text);
            Assert.DoesNotContain(Pending, tab.Status.Text);
        }
    });

    /// <summary>A settings file that cannot be read leaves defaults, which are not a
    /// saved choice: the status line says the setting is unavailable, until a choice is
    /// made on Per-radio settings.</summary>
    [Fact]
    public void An_unreadable_file_is_said_as_unavailable_and_a_pending_choice_as_itself() => OnSta(() =>
    {
        string a = Serial();
        Seed(a, PcAudioConnectOutcome.OffThenAsLeft);
        File.WriteAllText(ConfigFile(a), "not a settings file");
        var tab = Tab.Open(a, pcAudioOn: false);
        Assert.EndsWith(Next("settings.audio.pc_audio_next_unavailable"), tab.Status.Text);

        tab.PerRadioChoose(PcAudioConnectOutcome.OnThenAsLeft);
        tab.AudioTabShown();
        Assert.Contains(Next("settings.audio.pc_audio_next_remember_on"), tab.Status.Text);
        Assert.Contains(Pending, tab.Status.Text);
    });

    /// <summary>The radio drops while Settings is open, and the Audio tab is shown again:
    /// the checkbox and the combo are gone, the button to Per-radio settings is there and
    /// the status line agrees. The radio comes back and the tab is shown again: the
    /// checkbox shows what PC audio is doing.</summary>
    [Fact]
    public void Shown_again_after_the_radio_dropped_the_section_offers_the_button_and_after_it_returned_the_checkbox() => OnSta(() =>
    {
        string a = Serial();
        Seed(a, PcAudioConnectOutcome.AlwaysOn);
        var tab = Tab.Open(a, pcAudioOn: true);
        var button = Get<Button>(tab.D, "PcAudioForARadioButton");
        var panel = Get<StackPanel>(tab.D, "PcAudioOnConnectPanel");
        Assert.Equal((Visibility.Visible, Visibility.Collapsed, Visibility.Visible),
            (tab.Check.Visibility, button.Visibility, panel.Visibility));

        typeof(FlexBase).GetField("_IsConnected", Any)!.SetValue(tab.Rig, false);
        tab.AudioTabShown();
        Assert.Equal(Lexicon.Get("settings.audio.pc_audio_no_radio"), tab.Status.Text);
        Assert.Equal((Visibility.Collapsed, Visibility.Visible, Visibility.Collapsed),
            (tab.Check.Visibility, button.Visibility, panel.Visibility));

        typeof(FlexBase).GetField("_IsConnected", Any)!.SetValue(tab.Rig, true);
        tab.AudioTabShown();
        Assert.Equal((Visibility.Visible, Visibility.Collapsed, Visibility.Visible),
            (tab.Check.Visibility, button.Visibility, panel.Visibility));
        Assert.True(tab.Check.IsEnabled);
        Assert.True(tab.Check.IsChecked);
    });

    // ---------------------------------------------------------------- repair 4

    /// <summary>
    /// The model check's example: Always on pending on Per-radio settings, the radio's
    /// settings file held by another writer for longer than a save waits, and Always off
    /// chosen on the Audio tab. The save is refused, so nothing is spent: the pending
    /// Always on and the baseline are as they were, the combo goes back to what it
    /// showed, the failure is said, and once the file is free Apply saves Always on.
    /// Until this round the refused save was treated as a save: the pending choice was
    /// dropped and the file's unread defaults became the baseline.
    /// </summary>
    [Fact]
    public void A_refused_Audio_tab_save_spends_nothing_and_says_so() => OnSta(() =>
    {
        string a = Serial();
        Seed(a, PcAudioConnectOutcome.OffThenAsLeft);
        var tab = Tab.Open(a, pcAudioOn: false);
        tab.PerRadioChoose(PcAudioConnectOutcome.AlwaysOn);
        tab.AudioTabShown();

        List<string> said;
        using (Held(a))
            said = Said(() => tab.AudioChoose(PcAudioOnConnectModes.AlwaysOff));

        Assert.Equal(PcAudioConnectOutcome.OffThenAsLeft, OnFile(a));                // refused (reachability)
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, tab.PerRadioShown);              // still pending
        Assert.Equal(PcAudioConnectOutcome.OffThenAsLeft, tab.Edits.Loaded(a));       // the baseline unmoved
        Assert.False(tab.Edits.Unreadable(a));
        Assert.Equal((int)PcAudioOnConnectModes.AlwaysOn, tab.AudioCombo.SelectedIndex);   // back to what it showed
        Assert.Contains(Pending, tab.Status.Text);
        Assert.Contains(ModeNotSaved, said);

        Assert.True(tab.Apply());
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, OnFile(a));
    });

    /// <summary>Control: the same sequence with the file free. The save lands, the
    /// pending choice is spent, and nothing about a failure is said.</summary>
    [Fact]
    public void Control_a_saved_Audio_tab_choice_spends_the_pending_one() => OnSta(() =>
    {
        string a = Serial();
        Seed(a, PcAudioConnectOutcome.OffThenAsLeft);
        var tab = Tab.Open(a, pcAudioOn: false);
        tab.PerRadioChoose(PcAudioConnectOutcome.AlwaysOn);
        tab.AudioTabShown();

        var said = Said(() => tab.AudioChoose(PcAudioOnConnectModes.AlwaysOff));

        Assert.Equal(PcAudioOnConnectModes.AlwaysOff, RadioConfig.LoadForRadio(a).PcAudioOnConnect);
        Assert.DoesNotContain(ModeNotSaved, said);
        Assert.Equal(PcAudioConnectOutcome.AlwaysOff, tab.PerRadioShown);
        Assert.Equal((int)PcAudioOnConnectModes.AlwaysOff, tab.AudioCombo.SelectedIndex);
        Assert.DoesNotContain(Pending, tab.Status.Text);
    });

    /// <summary>
    /// A radio whose settings file cannot be read: the Audio tab's save of its mode is
    /// refused (a file that cannot be read is never overwritten), so it is still known
    /// as unreadable, its pending choice is kept, the file is untouched, and the failure
    /// is said. Until this round the refused save marked the file readable.
    /// </summary>
    [Fact]
    public void A_refused_save_to_an_unreadable_file_leaves_it_unreadable() => OnSta(() =>
    {
        string a = Serial();
        Seed(a, PcAudioConnectOutcome.OffThenAsLeft);
        File.WriteAllText(ConfigFile(a), "not a settings file");
        var tab = Tab.Open(a, pcAudioOn: false);
        Assert.True(tab.Edits.Unreadable(a));
        tab.PerRadioChoose(PcAudioConnectOutcome.AlwaysOn);
        tab.AudioTabShown();

        var said = Said(() => tab.AudioChoose(PcAudioOnConnectModes.AlwaysOff));

        Assert.Equal("not a settings file", File.ReadAllText(ConfigFile(a)));       // refused (reachability)
        Assert.True(tab.Edits.Unreadable(a));
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, tab.PerRadioShown);
        Assert.Equal((int)PcAudioOnConnectModes.AlwaysOn, tab.AudioCombo.SelectedIndex);
        Assert.Contains(ModeNotSaved, said);
    });

    /// <summary>
    /// The live checkbox, with its remembered on or off refused: PC audio itself still
    /// turns off, but the pending "then as I leave it" choice the save would have
    /// overlapped is kept, and the failure is said after the new state. Its writable
    /// control is <see cref="A_checkbox_save_that_drops_a_pending_choice_repaints_the_Audio_combo"/>.
    /// </summary>
    [Fact]
    public void A_refused_checkbox_save_keeps_the_pending_choice_and_says_so() => OnSta(() =>
    {
        string a = Serial();
        Seed(a, PcAudioConnectOutcome.AlwaysOff);
        var tab = Tab.Open(a, pcAudioOn: true);
        tab.PerRadioChoose(PcAudioConnectOutcome.OnThenAsLeft);
        tab.AudioTabShown();

        List<string> said;
        using (Held(a))
            said = Said(tab.CheckOff);

        Assert.False(tab.Rig.PCAudio);                                               // the live change happened (reachability)
        Assert.False(RadioConfig.LoadForRadio(a).PcAudioLastStateKnown);             // nothing remembered
        Assert.Equal(PcAudioConnectOutcome.OnThenAsLeft, tab.PerRadioShown);
        Assert.Equal(PcAudioConnectOutcome.AlwaysOff, tab.Edits.Loaded(a));
        Assert.Equal((int)PcAudioOnConnectModes.RememberLast, tab.AudioCombo.SelectedIndex);
        Assert.Contains(Pending, tab.Status.Text);
        Assert.Contains(RememberedNotSaved, said);
        Assert.True(said.IndexOf(RememberedNotSaved) > said.IndexOf(Lexicon.Get("settings.audio.pc_audio_now_off")),
            "the failure follows the state it qualifies");
    });

    // ------------------------------------- the connection changes with the tab open

    /// <summary>
    /// Settings is open on its Audio tab with radio A connected, and the program
    /// connects to radio B. The follow shows B in every control of the section, saves
    /// nothing while it repaints, and the next choices are B's. Until then the section
    /// stayed on A, so they were saved to A.
    /// </summary>
    [Fact]
    public void A_radio_replaced_while_the_Audio_tab_is_open_is_shown_and_saved_as_itself() => OnSta(() =>
    {
        string a = Serial(), b = Serial();
        Seed(a, PcAudioConnectOutcome.AlwaysOn);
        Seed(b, PcAudioConnectOutcome.AlwaysOff);
        var tab = Tab.Open(a, pcAudioOn: false);
        using var now = new CurrentRadio(() => tab.Rig);
        Assert.Equal((int)PcAudioOnConnectModes.AlwaysOn, tab.AudioCombo.SelectedIndex);

        var second = Tab.Radio(b, pcAudioOn: true);
        now.Is(() => second);
        tab.Follow(second);

        Assert.Equal((int)PcAudioOnConnectModes.AlwaysOff, tab.AudioCombo.SelectedIndex);
        Assert.True(tab.Check.IsChecked);
        Assert.StartsWith(Lexicon.Get("settings.audio.pc_audio_on"), tab.Status.Text);
        Assert.EndsWith(Next("settings.audio.pc_audio_next_every_connect_off"), tab.Status.Text);
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, OnFile(a));     // the repaint saved nothing
        Assert.Equal(PcAudioConnectOutcome.AlwaysOff, OnFile(b));

        tab.AudioChoose(PcAudioOnConnectModes.RememberLast);
        tab.CheckOff();
        Assert.Equal(PcAudioConnectOutcome.OffThenAsLeft, OnFile(b));
        Assert.False(second.PCAudio);
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, OnFile(a));
        Assert.False(RadioConfig.LoadForRadio(a).PcAudioLastStateKnown);
    });

    /// <summary>The radio drops while the Audio tab is open: the button stands where the
    /// checkbox was, the combo is gone, and the status line agrees.</summary>
    [Fact]
    public void A_radio_lost_while_the_Audio_tab_is_open_leaves_the_button() => OnSta(() =>
    {
        string a = Serial();
        Seed(a, PcAudioConnectOutcome.AlwaysOn);
        var tab = Tab.Open(a, pcAudioOn: true);

        Tab.Connected(tab.Rig, false);
        tab.Follow(tab.Rig);

        Assert.Equal(NoRadioShown, tab.Shown());
        Assert.Equal(Lexicon.Get("settings.audio.pc_audio_no_radio"), tab.Status.Text);
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, OnFile(a));
    });

    /// <summary>Settings opened with no radio, then the first connect: the checkbox and
    /// the combo take the button's place and show that radio.</summary>
    [Fact]
    public void A_first_connect_with_the_Audio_tab_open_shows_the_radio() => OnSta(() =>
    {
        string a = Serial(), b = Serial();
        Seed(a, PcAudioConnectOutcome.OffThenAsLeft);
        Seed(b, PcAudioConnectOutcome.AlwaysOn);
        var tab = Tab.Open(a, pcAudioOn: false);
        Put(tab.D, "_rig", null);
        tab.AudioTabShown();
        Assert.Equal(NoRadioShown, tab.Shown());

        tab.Follow(Tab.Radio(b, pcAudioOn: true));

        Assert.Equal((Visibility.Visible, Visibility.Collapsed, Visibility.Visible), tab.Shown());
        Assert.True(tab.Check.IsEnabled);
        Assert.True(tab.Check.IsChecked);
        Assert.Equal((int)PcAudioOnConnectModes.AlwaysOn, tab.AudioCombo.SelectedIndex);
        Assert.EndsWith(Next("settings.audio.pc_audio_next_every_connect_on"), tab.Status.Text);
    });

    /// <summary>
    /// Between the change and the window's next look the section still shows radio A.
    /// A choice made then belongs to neither radio: nothing is saved, nothing is turned
    /// on or off, the section shows B, and it is said.
    /// </summary>
    [Fact]
    public void A_choice_made_before_the_follow_saves_to_neither_radio() => OnSta(() =>
    {
        string a = Serial(), b = Serial();
        Seed(a, PcAudioConnectOutcome.AlwaysOn);
        Seed(b, PcAudioConnectOutcome.AlwaysOn);
        var tab = Tab.Open(a, pcAudioOn: true);
        var second = Tab.Radio(b, pcAudioOn: true);
        using var now = new CurrentRadio(() => second);

        var said = Said(() => tab.AudioChoose(PcAudioOnConnectModes.AlwaysOff));
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, OnFile(a));
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, OnFile(b));
        Assert.Equal((int)PcAudioOnConnectModes.AlwaysOn, tab.AudioCombo.SelectedIndex);
        Assert.Equal(1, said.Count(s => s == ModeNotSaved));

        now.Is(() => tab.Rig);
        tab.AudioTabShown();       // A again, so the section is stale once more
        now.Is(() => second);
        said = Said(tab.CheckOff);
        Assert.True(tab.Rig.PCAudio);
        Assert.True(second.PCAudio);
        Assert.False(RadioConfig.LoadForRadio(a).PcAudioLastStateKnown);
        Assert.False(RadioConfig.LoadForRadio(b).PcAudioLastStateKnown);
        Assert.True(tab.Check.IsChecked);
        Assert.Contains(tab.Status.Text, said);

        // The section shows B now, so the next press is B's.
        tab.CheckOff();
        Assert.False(second.PCAudio);
        Assert.True(tab.Rig.PCAudio);
        Assert.True(RadioConfig.LoadForRadio(b).PcAudioLastStateKnown);
    });

    /// <summary>The same with the radio gone: no save to the radio that was there, and
    /// the button is what is left.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_choice_made_after_the_radio_was_lost_saves_nothing(bool checkbox) => OnSta(() =>
    {
        string a = Serial();
        Seed(a, PcAudioConnectOutcome.AlwaysOn);
        var tab = Tab.Open(a, pcAudioOn: true);
        Tab.Connected(tab.Rig, false);

        var said = Said(() => { if (checkbox) tab.CheckOff(); else tab.AudioChoose(PcAudioOnConnectModes.AlwaysOff); });

        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, OnFile(a));
        Assert.False(RadioConfig.LoadForRadio(a).PcAudioLastStateKnown);
        Assert.Equal(NoRadioShown, tab.Shown());
        Assert.Contains(checkbox
            ? Lexicon.Get("connect.no_radio.action", ScreenReaderOutput.CurrentVerbosity,
                ("actionLabel", Lexicon.Get("settings.audio.action_toggle_pc_audio")))
            : ModeNotSaved, said);
    });

    /// <summary>Turning PC audio on can open the device picker, and the radio can be
    /// replaced while it is open: the check is made again after it. The stand-in answers
    /// A to the first question and B from then on.</summary>
    [Fact]
    public void The_checkbox_looks_again_after_the_device_picker() => OnSta(() =>
    {
        string a = Serial(), b = Serial();
        Seed(a, PcAudioConnectOutcome.AlwaysOff);
        Seed(b, PcAudioConnectOutcome.AlwaysOff);
        var tab = Tab.Open(a, pcAudioOn: false);
        var second = Tab.Radio(b, pcAudioOn: false);
        int asked = 0;
        using var now = new CurrentRadio(() => asked++ == 0 ? tab.Rig : second);

        tab.Check.IsChecked = true;
        tab.Check.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        Assert.False(tab.Rig.PCAudio);
        Assert.False(second.PCAudio);
        Assert.False(RadioConfig.LoadForRadio(a).PcAudioLastStateKnown);
        Assert.False(RadioConfig.LoadForRadio(b).PcAudioLastStateKnown);
        Assert.False(tab.Check.IsChecked);
    });

    /// <summary>One repaint is about one radio. The program's radio changes while the
    /// section is being redrawn: the checkbox, the choice box and the status line all
    /// show the first, and the next repaint all show the second.</summary>
    [Fact]
    public void One_repaint_shows_one_radio_in_all_three_places() => OnSta(() =>
    {
        string a = Serial(), b = Serial();
        Seed(a, PcAudioConnectOutcome.AlwaysOn);
        Seed(b, PcAudioConnectOutcome.AlwaysOff);
        var tab = Tab.Open(a, pcAudioOn: true);
        var second = Tab.Radio(b, pcAudioOn: false);
        int asked = 0;
        using var now = new CurrentRadio(() => asked++ == 0 ? tab.Rig : second);

        void Shows(bool on, PcAudioOnConnectModes mode, string status, string next)
        {
            Assert.Equal(on, tab.Check.IsChecked);
            Assert.Equal((int)mode, tab.AudioCombo.SelectedIndex);
            Assert.StartsWith(Lexicon.Get(status), tab.Status.Text);
            Assert.EndsWith(Next(next), tab.Status.Text);
        }
        tab.AudioTabShown();
        Shows(true, PcAudioOnConnectModes.AlwaysOn, "settings.audio.pc_audio_on", "settings.audio.pc_audio_next_every_connect_on");
        tab.AudioTabShown();
        Shows(false, PcAudioOnConnectModes.AlwaysOff, "settings.audio.pc_audio_off", "settings.audio.pc_audio_next_every_connect_off");
    });

    /// <summary>The choice box saves by the serial of the settings it holds, so that
    /// serial has to be the connected radio's too, not only the one the checkbox shows.</summary>
    [Fact]
    public void The_choice_box_saves_nothing_through_another_radios_settings() => OnSta(() =>
    {
        string a = Serial(), b = Serial();
        Seed(a, PcAudioConnectOutcome.AlwaysOn);
        Seed(b, PcAudioConnectOutcome.AlwaysOn);
        var tab = Tab.Open(a, pcAudioOn: true);
        Put(tab.D, "_pcAudioRadioCfg", RadioConfig.LoadForRadio(b));
        Put(tab.D, "_pcAudioRadioSerial", b);

        var said = Said(() => tab.AudioChoose(PcAudioOnConnectModes.AlwaysOff));

        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, OnFile(b));
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, OnFile(a));
        Assert.Equal(1, said.Count(s => s == ModeNotSaved));
        tab.AudioChoose(PcAudioOnConnectModes.AlwaysOff);      // redrawn for A, so this one is A's
        Assert.Equal(PcAudioConnectOutcome.AlwaysOff, OnFile(a));
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, OnFile(b));
    });

    private static readonly (Visibility, Visibility, Visibility) NoRadioShown =
        (Visibility.Collapsed, Visibility.Visible, Visibility.Collapsed);

    /// <summary>The program's current radio, for the length of a test.</summary>
    private sealed class CurrentRadio : IDisposable
    {
        private readonly Func<FlexBase?>? _before = CheckYourAudioDialog.RigSource;
        public CurrentRadio(Func<FlexBase?> rig) => Is(rig);
        public void Is(Func<FlexBase?> rig) => CheckYourAudioDialog.RigSource = rig;
        public void Dispose() => CheckYourAudioDialog.RigSource = _before;
    }

    // ---------------------------------------------------------------- the dialog

    /// <summary>The Settings dialog with its named controls, its PC audio handlers wired,
    /// a connected radio and its Per-radio settings and Audio tab loaded.</summary>
    private sealed class Tab
    {
        public SettingsDialog D = null!;
        public FlexBase Rig = null!;
        public ComboBox AudioCombo = null!;
        public CheckBox Check = null!;
        public TextBlock Status = null!;
        public ComboBox PerRadioCombo = null!;
        public ComboBox Picker = null!;

        public static Tab Open(string connected, bool pcAudioOn)
        {
            var d = (SettingsDialog)RuntimeHelpers.GetUninitializedObject(typeof(SettingsDialog));
            var framework = typeof(ComboBox).Assembly;
            foreach (var f in typeof(SettingsDialog).GetFields(Any | BindingFlags.DeclaredOnly))
            {
                var t = f.FieldType;
                if (!typeof(FrameworkElement).IsAssignableFrom(t) || typeof(Window).IsAssignableFrom(t) || t.IsAbstract) continue;
                if (t.Assembly != framework && t != typeof(DecorativeText)) continue;
                if (t.GetConstructor(Type.EmptyTypes) == null) continue;
                f.SetValue(d, Activator.CreateInstance(t));
            }
            Put(d, "_pcAudioEdits", new PcAudioChoiceEdits());
            var pending = Field(d, "_pendingProfileEdits");
            Put(d, "_pendingProfileEdits", Activator.CreateInstance(pending.FieldType, StringComparer.OrdinalIgnoreCase));

            var tab = new Tab
            {
                D = d,
                AudioCombo = Get<ComboBox>(d, "PcAudioOnConnectCombo"),
                Check = Get<CheckBox>(d, "PcAudioCheck"),
                Status = Get<TextBlock>(d, "PcAudioStatusText"),
                PerRadioCombo = Get<ComboBox>(d, "RadioProfilePcAudioCombo"),
                Picker = Get<ComboBox>(d, "RadioProfilePicker"),
            };
            foreach (var words in new[] { "As I left it", "Always on for this radio", "Always off for this radio" })
                tab.AudioCombo.Items.Add(new ComboBoxItem { Content = words });
            tab.AudioCombo.SelectionChanged += (SelectionChangedEventHandler)Handler(typeof(SelectionChangedEventHandler), d, "PcAudioOnConnectCombo_SelectionChanged");
            tab.Check.Click += (RoutedEventHandler)Handler(typeof(RoutedEventHandler), d, "PcAudioCheck_Click");
            tab.Picker.SelectionChanged += (SelectionChangedEventHandler)Handler(typeof(SelectionChangedEventHandler), d, "RadioProfilePicker_SelectionChanged");

            var rig = Radio(connected, pcAudioOn);
            Put(d, "_rig", rig);
            tab.Rig = rig;
            tab.Check.IsChecked = pcAudioOn;

            Invoke(d, "RadioProfileSection_Loaded", d, new RoutedEventArgs());
            Assert.Equal(connected, (string?)Field(d, "_currentProfileRadioId").GetValue(d));   // Per-radio settings loaded the connected radio
            tab.AudioTabShown();
            Assert.Equal(Visibility.Visible, Get<StackPanel>(d, "PcAudioOnConnectPanel").Visibility);
            Assert.Null(PresentationSource.FromVisual(tab.AudioCombo));   // unhosted: nothing on the desk
            return tab;
        }

        /// <summary>A radio marked connected by its fields; nothing is contacted.</summary>
        public static FlexBase Radio(string serial, bool pcAudioOn)
        {
            var rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
            Connected(rig, true);
            typeof(FlexBase).GetField("_connectedSerial", Any)!.SetValue(rig, serial);
            typeof(FlexBase).GetProperty(nameof(FlexBase.SelectedRadioSerial))!.SetValue(rig, serial);
            typeof(FlexBase).GetField("_PCAudio", Any)!.SetValue(rig, pcAudioOn);
            // No audio thread exists: turning PC audio off must not wait for one.
            typeof(FlexBase).GetField("stopRemoteAudio", Any)!.SetValue(rig, true);
            return rig;
        }

        public static void Connected(FlexBase rig, bool connected) =>
            typeof(FlexBase).GetField("_IsConnected", Any)!.SetValue(rig, connected);

        /// <summary>What the window does when its look finds a changed connection: takes
        /// the radio now current and refreshes. (The look itself is a timer of a shown
        /// window; SettingsConnectionFollowTests has its decision.)</summary>
        public void Follow(FlexBase? rig)
        {
            Put(D, "_rig", rig);
            Put(D, "SetupConnectStatus", null);   // Radio Setup is not built here: its refresh returns at once
            Invoke(D, "RefreshForConnectionChange", rig?.IsConnected == true);
        }

        /// <summary>Which of the checkbox, the button and the combo are offered.</summary>
        public (Visibility, Visibility, Visibility) Shown() =>
            (Check.Visibility, Get<Button>(D, "PcAudioForARadioButton").Visibility,
                Get<StackPanel>(D, "PcAudioOnConnectPanel").Visibility);

        /// <summary>The Audio tab's PC audio group is shown (its Loaded handler).</summary>
        public void AudioTabShown() => Invoke(D, "PcAudioGroup_Loaded", D, new RoutedEventArgs());

        public void PerRadioChoose(PcAudioConnectOutcome outcome)
        {
            var item = PerRadioCombo.Items.Cast<ComboBoxItem>().Single(i => (PcAudioConnectOutcome)i.Tag == outcome);
            PerRadioCombo.SelectedItem = item;
        }

        public PcAudioConnectOutcome PerRadioShown =>
            (PcAudioConnectOutcome)((ComboBoxItem)PerRadioCombo.SelectedItem).Tag;

        public void AudioChoose(PcAudioOnConnectModes mode) => AudioCombo.SelectedIndex = (int)mode;

        /// <summary>Turn PC audio off with the live checkbox, as a press does.</summary>
        public void CheckOff()
        {
            Check.IsChecked = false;
            Check.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        /// <summary>Move the Per-radio picker to <paramref name="id"/>, as a selection does.</summary>
        public void MoveTo(string id)
        {
            var row = ((IEnumerable)Picker.ItemsSource).Cast<object>()
                .Single(i => string.Equals((string)i.GetType().GetField("Id")!.GetValue(i)!, id, StringComparison.OrdinalIgnoreCase));
            Picker.SelectedItem = row;
        }

        /// <summary>The Per-radio part of Apply: the dialog's own commit.</summary>
        public bool Apply() => Apply(out _);

        public bool Apply(out List<string> failed)
        {
            var queued = new List<string>();
            var applied = new List<string>();
            failed = new List<string>();
            return (bool)typeof(SettingsDialog).GetMethod("CommitRadioProfiles", Any)!
                .Invoke(D, new object[] { queued, applied, failed })!;
        }

        public PcAudioChoiceEdits Edits => (PcAudioChoiceEdits)Field(D, "_pcAudioEdits").GetValue(D)!;
    }

    // ---------------------------------------------------------------- helpers

    private static string Pending => Lexicon.Get("settings.audio.pc_audio_next_pending").Trim();

    /// <summary>What the status line says the next connection will ask for.</summary>
    private static string Next(string key) => Lexicon.Get(key).Trim();

    private static string ModeNotSaved => Lexicon.Get("settings.audio.pc_audio_mode_not_saved");

    private static string RememberedNotSaved => Lexicon.Get("settings.audio.pc_audio_remembered_not_saved");

    /// <summary>The radio's settings file held open by another writer, as another
    /// instance of the program holds it, for longer than a save waits for it.</summary>
    private static IDisposable Held(string id) =>
        new FileStream(ConfigFile(id), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    /// <summary>What <paramref name="act"/> said, oldest first, through the silenced
    /// speech layer's record.</summary>
    private static List<string> Said(Action act)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        act();
        return ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).Reverse().ToList();
    }

    private static int _next;

    /// <summary>A fresh well-formed serial for each radio, so tests never share a file.</summary>
    private static string Serial()
    {
        int n = Interlocked.Increment(ref _next);
        return $"9694-{Environment.ProcessId % 10000:D4}-8600-{n:D4}";
    }

    private static void Seed(string id, PcAudioConnectOutcome outcome)
    {
        if (File.Exists(ConfigFile(id))) File.Delete(ConfigFile(id));
        Assert.True(RadioConfig.Update(id, cfg => { PcAudioConnectChoice.ApplyTo(cfg, outcome); }));
        Assert.Equal(outcome, OnFile(id));
    }

    private static PcAudioConnectOutcome OnFile(string id) => PcAudioConnectChoice.From(RadioConfig.LoadForRadio(id));

    private static string ConfigFile(string id) =>
        Path.Combine(RadioConfig.ResolvedBaseDirectory!, "radios", id, "config.xml");

    private static FieldInfo Field(object target, string name) =>
        typeof(SettingsDialog).GetField(name, Any)
        ?? throw new InvalidOperationException("SettingsDialog has no field " + name);

    private static T Get<T>(object target, string name) => (T)Field(target, name).GetValue(target)!;

    private static void Put(object target, string name, object? value) => Field(target, name).SetValue(target, value);

    private static object? Invoke(object target, string name, params object?[] args) =>
        (typeof(SettingsDialog).GetMethod(name, Any | BindingFlags.DeclaredOnly)
            ?? throw new InvalidOperationException("SettingsDialog has no " + name)).Invoke(target, args);

    private static Delegate Handler(Type type, object target, string name) =>
        Delegate.CreateDelegate(type, target,
            typeof(SettingsDialog).GetMethod(name, Any)
            ?? throw new InvalidOperationException("SettingsDialog has no " + name));

    private static void OnSta(Action body)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (TargetInvocationException ex) { failure = ex.InnerException ?? ex; }
            catch (Exception ex) { failure = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "The PC audio tab test did not finish.");
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
