using System;
using System.Reflection;
using JJFlexWpf.Dialogs;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #694: PC audio on the Per-radio settings tab, with no window. What a choice is
/// compared with, which edit wins when the Audio tab saves the same radio, a
/// failed save, the spoken summary of an edit on screen, and the commit's
/// receipt through the pure <see cref="SettingsDialog.CommitAnnouncement"/>.
/// </summary>
/// <remarks>Windowless: every test asserts an MTA thread, and nothing builds a
/// dialog, a control or a window, or starts an STA helper. The class under test
/// is plain data; the dialog's own edit record is reached only by reflection.</remarks>
public sealed class PcAudioChoiceEditsTests
{
    private const string A = "1234-5678-8600-0001";
    private const string B = "1234-5678-6300-0002";

    private static void AssertWindowless() => NoiseReductionPerChannelTests.AssertWindowless();

    [Fact]
    public void An_untouched_radio_commits_nothing()
    {
        AssertWindowless();
        var m = new PcAudioChoiceEdits();
        var shown = m.Read(A, PcAudioConnectOutcome.OffThenAsLeft, unreadable: false);
        Assert.Equal(PcAudioConnectOutcome.OffThenAsLeft, shown);
        Assert.False(m.IsChange(A, shown));
        Assert.False(m.IsChange(A, PcAudioConnectOutcome.NotChosenYet));
    }

    [Fact]
    public void A_radio_this_dialog_never_read_has_nothing_to_compare_with_and_saves_nothing()
    {
        AssertWindowless();
        Assert.False(new PcAudioChoiceEdits().IsChange(A, PcAudioConnectOutcome.AlwaysOn));
        Assert.False(new PcAudioChoiceEdits().IsChange("", PcAudioConnectOutcome.AlwaysOn));
    }

    [Fact]
    public void A_choice_moved_back_to_its_loaded_item_commits_nothing()
    {
        AssertWindowless();
        var m = new PcAudioChoiceEdits();
        m.Read(A, PcAudioConnectOutcome.OffThenAsLeft, false);
        Assert.True(m.IsChange(A, PcAudioConnectOutcome.AlwaysOn));
        Assert.False(m.IsChange(A, PcAudioConnectOutcome.OffThenAsLeft));
    }

    /// <summary>After the Audio tab saved for the radio, the loaded item is no longer
    /// what is on file, so returning to it is a real change, never silently dropped.</summary>
    [Fact]
    public void Returning_to_the_old_item_after_the_audio_tab_saved_is_a_real_change()
    {
        AssertWindowless();
        var m = new PcAudioChoiceEdits();
        m.Read(A, PcAudioConnectOutcome.OffThenAsLeft, false);
        var shown = m.AudioTabSaved(A, PcAudioConnectOutcome.AlwaysOn, PcAudioAudioTabSave.Mode, pending: null);
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, shown);
        Assert.True(m.IsChange(A, PcAudioConnectOutcome.OffThenAsLeft));
        Assert.False(m.IsChange(A, PcAudioConnectOutcome.AlwaysOn));
    }

    // ---- cross-tab, both directions: the later deliberate edit wins ----

    [Fact]
    public void A_per_radio_edit_then_an_audio_tab_mode_save_drops_the_per_radio_edit()
    {
        AssertWindowless();
        var m = new PcAudioChoiceEdits();
        m.Read(A, PcAudioConnectOutcome.OffThenAsLeft, false);
        // Codex's counterexample: Always on chosen in Per-radio settings, then Always off on the Audio tab.
        var shown = m.AudioTabSaved(A, PcAudioConnectOutcome.AlwaysOff, PcAudioAudioTabSave.Mode, PcAudioConnectOutcome.AlwaysOn);
        Assert.Equal(PcAudioConnectOutcome.AlwaysOff, shown);   // the view shows the saved value
        Assert.False(m.IsChange(A, shown));                     // and OK puts nothing back
    }

    [Fact]
    public void An_audio_tab_save_then_a_per_radio_edit_commits_the_per_radio_edit()
    {
        AssertWindowless();
        var m = new PcAudioChoiceEdits();
        m.Read(A, PcAudioConnectOutcome.OffThenAsLeft, false);
        m.AudioTabSaved(A, PcAudioConnectOutcome.AlwaysOff, PcAudioAudioTabSave.Mode, pending: null);
        Assert.True(m.IsChange(A, PcAudioConnectOutcome.OnThenAsLeft));
    }

    [Theory]
    [InlineData(PcAudioConnectOutcome.AlwaysOn)]
    [InlineData(PcAudioConnectOutcome.AlwaysOff)]
    public void A_pending_always_edit_survives_a_live_checkbox_toggle(PcAudioConnectOutcome pending)
    {
        AssertWindowless();
        var m = new PcAudioChoiceEdits();
        m.Read(A, PcAudioConnectOutcome.NotChosenYet, false);
        var shown = m.AudioTabSaved(A, PcAudioConnectOutcome.OnThenAsLeft, PcAudioAudioTabSave.RememberedChoice, pending);
        Assert.Equal(pending, shown);
        Assert.True(m.IsChange(A, shown));
    }

    [Theory]
    [InlineData(PcAudioConnectOutcome.OnThenAsLeft)]
    [InlineData(PcAudioConnectOutcome.OffThenAsLeft)]
    public void A_pending_remember_edit_is_dropped_by_a_live_checkbox_toggle(PcAudioConnectOutcome pending)
    {
        AssertWindowless();
        var m = new PcAudioChoiceEdits();
        m.Read(A, PcAudioConnectOutcome.AlwaysOff, false);
        // Under Always off the toggle records the remembered choice; the file still reads Always off.
        var shown = m.AudioTabSaved(A, PcAudioConnectOutcome.AlwaysOff, PcAudioAudioTabSave.RememberedChoice, pending);
        Assert.Equal(PcAudioConnectOutcome.AlwaysOff, shown);
        Assert.False(m.IsChange(A, shown));
    }

    [Fact]
    public void An_audio_tab_save_for_one_radio_leaves_another_radios_edit_alone()
    {
        AssertWindowless();
        var m = new PcAudioChoiceEdits();
        m.Read(A, PcAudioConnectOutcome.NotChosenYet, false);
        m.Read(B, PcAudioConnectOutcome.NotChosenYet, false);
        m.AudioTabSaved(A, PcAudioConnectOutcome.AlwaysOff, PcAudioAudioTabSave.Mode, PcAudioConnectOutcome.AlwaysOn);
        Assert.True(m.IsChange(B, PcAudioConnectOutcome.AlwaysOn));
    }

    // ---- shown again, saved, unreadable, failed ----

    [Fact]
    public void A_radio_shown_again_keeps_a_stashed_change_and_otherwise_rereads_its_file()
    {
        AssertWindowless();
        var m = new PcAudioChoiceEdits();
        m.Read(A, PcAudioConnectOutcome.OffThenAsLeft, false);
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn,
            m.Shown(A, PcAudioConnectOutcome.OffThenAsLeft, false, stashed: PcAudioConnectOutcome.AlwaysOn));
        // Untouched, and the file changed underneath (another instance): the file now.
        Assert.Equal(PcAudioConnectOutcome.AlwaysOff,
            m.Shown(A, PcAudioConnectOutcome.AlwaysOff, false, stashed: PcAudioConnectOutcome.OffThenAsLeft));
        Assert.Equal(PcAudioConnectOutcome.AlwaysOff, m.Loaded(A));
    }

    [Fact]
    public void A_saved_choice_is_the_new_baseline()
    {
        AssertWindowless();
        var m = new PcAudioChoiceEdits();
        m.Read(A, PcAudioConnectOutcome.NotChosenYet, false);
        m.Saved(A, PcAudioConnectOutcome.OffThenAsLeft);
        Assert.False(m.IsChange(A, PcAudioConnectOutcome.OffThenAsLeft));
        // Not chosen yet is no longer the loaded state, so it is no longer offered.
        Assert.DoesNotContain(PcAudioConnectOutcome.NotChosenYet, m.Offered(A));
        Assert.Equal(PcAudioConnectOutcome.OffThenAsLeft, m.Displayed(A, PcAudioConnectOutcome.NotChosenYet));
    }

    [Fact]
    public void After_an_unreadable_load_any_choice_counts_as_a_change()
    {
        AssertWindowless();
        var m = new PcAudioChoiceEdits();
        m.Read(A, PcAudioConnectOutcome.NotChosenYet, unreadable: true);
        Assert.True(m.Unreadable(A));
        foreach (var c in new[] { PcAudioConnectOutcome.OnThenAsLeft, PcAudioConnectOutcome.OffThenAsLeft,
                     PcAudioConnectOutcome.AlwaysOn, PcAudioConnectOutcome.AlwaysOff })
            Assert.True(m.IsChange(A, c));
        Assert.False(m.IsChange(A, PcAudioConnectOutcome.NotChosenYet));
    }

    [Fact]
    public void A_failed_save_keeps_the_choice_pending_until_it_is_saved()
    {
        AssertWindowless();
        var m = new PcAudioChoiceEdits();
        m.Read(A, PcAudioConnectOutcome.NotChosenYet, unreadable: true);
        m.Committing(A);
        m.SaveFailed(A, PcAudioConnectOutcome.AlwaysOff);
        Assert.Contains(A, m.Unsaved);
        // The next reading of the radio's own shows the choice, still a change.
        var shown = m.Read(A, PcAudioConnectOutcome.NotChosenYet, unreadable: true);
        Assert.Equal(PcAudioConnectOutcome.AlwaysOff, shown);
        Assert.True(m.IsChange(A, shown));
        m.Committing(A);
        m.Saved(A, PcAudioConnectOutcome.AlwaysOff);
        Assert.Empty(m.Unsaved);
        Assert.Equal(PcAudioConnectOutcome.NotChosenYet, m.Read(A, PcAudioConnectOutcome.NotChosenYet, false));
    }

    /// <summary>A serial still being typed ("1234-56") is a typed target on Per-radio
    /// settings, and RadioConfig refuses to save it. Its choice is not kept pending:
    /// kept, every later Apply would say "not saved" for a radio that cannot exist,
    /// while the tab dropped its other settings at the same failure. A well-formed
    /// serial's failed save is a transient one, and is kept (the test above).</summary>
    [Theory]
    [InlineData("1234-56")]
    [InlineData("not a serial")]
    public void A_malformed_serials_failed_save_is_not_kept_pending(string serial)
    {
        AssertWindowless();
        var m = new PcAudioChoiceEdits();
        m.Read(serial, PcAudioConnectOutcome.NotChosenYet, false);
        m.Committing(serial);
        m.SaveFailed(serial, PcAudioConnectOutcome.AlwaysOn);
        Assert.Empty(m.Unsaved);
        // Control: the same failure for a well-formed serial is kept.
        m.Read(A, PcAudioConnectOutcome.NotChosenYet, false);
        m.SaveFailed(A, PcAudioConnectOutcome.AlwaysOn);
        Assert.Contains(A, m.Unsaved);
    }

    [Fact]
    public void An_audio_tab_mode_save_spends_a_choice_kept_from_a_failed_save()
    {
        AssertWindowless();
        var m = new PcAudioChoiceEdits();
        m.Read(A, PcAudioConnectOutcome.NotChosenYet, false);
        m.SaveFailed(A, PcAudioConnectOutcome.AlwaysOn);
        m.AudioTabSaved(A, PcAudioConnectOutcome.AlwaysOff, PcAudioAudioTabSave.Mode, PcAudioConnectOutcome.AlwaysOn);
        Assert.Empty(m.Unsaved);
    }

    // ---- the spoken summary describes the edit on screen ----

    [Fact]
    public void The_summary_clause_gives_the_pending_choice_and_says_it_is_not_saved()
    {
        AssertWindowless();
        var m = new PcAudioChoiceEdits();
        // Saved Off; choose On; move to another radio; come back: the clause is from the screen.
        m.Read(A, PcAudioConnectOutcome.OffThenAsLeft, false);
        m.Read(B, PcAudioConnectOutcome.NotChosenYet, false);
        var back = m.Shown(A, PcAudioConnectOutcome.OffThenAsLeft, false, stashed: PcAudioConnectOutcome.OnThenAsLeft);
        string clause = m.SummaryClause(A, back);
        Assert.Equal(Lexicon.Get("settings.profile.describe_pc_audio_on_then_left",
            ("unsaved", Lexicon.Get("settings.profile.describe_pc_audio_not_saved"))), clause);
        Assert.Contains("turn on at the next connection", clause, StringComparison.Ordinal);
        Assert.Contains("not saved yet", clause, StringComparison.Ordinal);
        // As saved: no "not saved yet".
        Assert.Equal(Lexicon.Get("settings.profile.describe_pc_audio_off_then_left", ("unsaved", "")),
            m.SummaryClause(A, PcAudioConnectOutcome.OffThenAsLeft));
        // Nothing chosen: silent, as the summary's other clauses are at their defaults.
        Assert.Equal("", m.SummaryClause(B, PcAudioConnectOutcome.NotChosenYet));
    }

    [Fact]
    public void An_unreadable_radios_clause_says_its_setting_could_not_be_read_until_a_choice_is_made()
    {
        AssertWindowless();
        var m = new PcAudioChoiceEdits();
        m.Read(A, PcAudioConnectOutcome.NotChosenYet, unreadable: true);
        Assert.Equal(Lexicon.Get("settings.profile.describe_pc_audio_unreadable"), m.SummaryClause(A, PcAudioConnectOutcome.NotChosenYet));
        Assert.Contains("not saved yet", m.SummaryClause(A, PcAudioConnectOutcome.AlwaysOn), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_outcome_has_its_own_words_and_the_combo_is_named_for_its_radio()
    {
        AssertWindowless();
        var labels = new System.Collections.Generic.HashSet<string>();
        foreach (PcAudioConnectOutcome o in Enum.GetValues(typeof(PcAudioConnectOutcome)))
            Assert.True(labels.Add(PcAudioChoiceEdits.ItemLabel(o)), o.ToString());
        Assert.Equal(Lexicon.Get("settings.profile.pc_audio_combo_name", ("radio", "Shack FLEX-8600")),
            PcAudioChoiceEdits.ComboName("Shack FLEX-8600"));
        Assert.Contains("Shack FLEX-8600", PcAudioChoiceEdits.ComboName("Shack FLEX-8600"), StringComparison.Ordinal);
        Assert.Equal(Lexicon.Get("settings.profile.pc_audio_combo_name_no_radio"), PcAudioChoiceEdits.ComboName(null));
    }

    // ---- typed serials: PC audio rides the tab's own stash, merge and settle ----

    private static readonly Type EditType =
        typeof(SettingsDialog).GetNestedType("RadioProfileEdit", BindingFlags.NonPublic)!;

    private static object Edit(PcAudioConnectOutcome pc)
    {
        object e = Activator.CreateInstance(EditType, nonPublic: true)!;
        var f = EditType.GetField("PcAudio");
        Assert.NotNull(f);   // the choice is a field of the edit record, so lane B's route carries it
        f!.SetValue(e, pc);
        return e;
    }

    private static PcAudioConnectOutcome Pc(object e) => (PcAudioConnectOutcome)EditType.GetField("PcAudio")!.GetValue(e)!;

    private static object Merged(object screen, object? atTyping, object own) =>
        typeof(SettingsDialog).GetMethod("MergeTypedRadioEdit", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new[] { screen, atTyping, own })!;

    private static (object Shown, object Baseline) Settled(object screen, object atTyping, object own)
    {
        var r = typeof(SettingsDialog).GetMethod("TypedTargetSettled", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new[] { screen, atTyping, own })!;
        return ((object)r.GetType().GetField("Item1")!.GetValue(r)!, r.GetType().GetField("Item2")!.GetValue(r)!);
    }

    private static bool Same(object a, object b) =>
        (bool)typeof(SettingsDialog).GetMethod("SameProfileEdit", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new[] { a, b })!;

    /// <summary>A's choice (Always off) is on screen when B is typed. B's stash is B's
    /// own, Not chosen yet: typing B never moves A's PC audio edit to B.</summary>
    [Fact]
    public void Typing_B_while_A_is_shown_never_moves_As_choice_to_B()
    {
        AssertWindowless();
        object atTyping = Edit(PcAudioConnectOutcome.AlwaysOff);
        object screen = Edit(PcAudioConnectOutcome.AlwaysOff);
        object ownB = Edit(PcAudioConnectOutcome.NotChosenYet);
        Assert.Equal(PcAudioConnectOutcome.NotChosenYet, Pc(Merged(screen, atTyping, ownB)));
        // And settled, the screen shows B's own too.
        Assert.Equal(PcAudioConnectOutcome.NotChosenYet, Pc(Settled(screen, atTyping, ownB).Shown));
    }

    /// <summary>Once B settles, the combo is B's: a choice made then is B's, even
    /// when it equals the value A had (lane B's round 11 shape, for PC audio).</summary>
    [Theory]
    [InlineData(PcAudioConnectOutcome.AlwaysOn)]
    [InlineData(PcAudioConnectOutcome.AlwaysOff)]
    public void A_choice_made_after_the_typed_serial_settles_is_the_typed_radios(PcAudioConnectOutcome chosen)
    {
        AssertWindowless();
        object atTyping = Edit(PcAudioConnectOutcome.AlwaysOff);   // A's value
        object ownB = Edit(PcAudioConnectOutcome.OffThenAsLeft);
        var (shown, baseline) = Settled(Edit(PcAudioConnectOutcome.AlwaysOff), atTyping, ownB);
        Assert.Equal(PcAudioConnectOutcome.OffThenAsLeft, Pc(shown));
        Assert.Equal(PcAudioConnectOutcome.OffThenAsLeft, Pc(baseline));
        Assert.Equal(chosen, Pc(Merged(Edit(chosen), baseline, ownB)));
    }

    /// <summary>An empty list: nothing loaded, so the controls' defaults are the
    /// baseline, and the first typed radio keeps the choice made for it.</summary>
    [Fact]
    public void With_an_empty_list_the_first_typed_radio_keeps_its_choice()
    {
        AssertWindowless();
        object atTyping = Edit(PcAudioConnectOutcome.NotChosenYet);
        object ownB = Edit(PcAudioConnectOutcome.NotChosenYet);
        var (_, baseline) = Settled(Edit(PcAudioConnectOutcome.NotChosenYet), atTyping, ownB);
        Assert.Equal(PcAudioConnectOutcome.OffThenAsLeft, Pc(Merged(Edit(PcAudioConnectOutcome.OffThenAsLeft), baseline, ownB)));
    }

    /// <summary>A PC audio choice alone makes a typed radio's stash differ from its
    /// own, so leaving that serial keeps the choice for it.</summary>
    [Fact]
    public void A_pc_audio_choice_alone_is_an_edit_the_tab_keeps()
    {
        AssertWindowless();
        Assert.False(Same(Edit(PcAudioConnectOutcome.AlwaysOn), Edit(PcAudioConnectOutcome.NotChosenYet)));
        Assert.True(Same(Edit(PcAudioConnectOutcome.AlwaysOn), Edit(PcAudioConnectOutcome.AlwaysOn)));
    }

    // ---- the Audio tab saving a radio Per-radio settings is showing ----

    private static void BringAlong(string serial, PcAudioConnectOutcome now, string? combo, string? current,
        string? typed, object? atTyping, object? screenAtTyping, object? stashed) =>
        typeof(SettingsDialog).GetMethod("BringPcAudioAlong", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new[] { serial, now, combo, current, typed, atTyping, screenAtTyping, stashed });

    /// <summary>A is loaded and connected, B is typed but not settled, so the combo is
    /// still A's. The Audio tab saves A as Always on. B's stash must still be B's own:
    /// A's change is never moved onto the typed radio.</summary>
    [Fact]
    public void An_Audio_tab_save_before_a_typed_serial_settles_stays_the_loaded_radios()
    {
        AssertWindowless();
        object atTyping = Edit(PcAudioConnectOutcome.NotChosenYet);
        object screenAtTyping = Edit(PcAudioConnectOutcome.NotChosenYet);
        object ownB = Edit(PcAudioConnectOutcome.OffThenAsLeft);
        BringAlong("A", PcAudioConnectOutcome.AlwaysOn, combo: "A", current: "A", typed: "B", atTyping, screenAtTyping, null);
        // The combo now shows A's Always on; the typed radio's stash is its own.
        Assert.Equal(PcAudioConnectOutcome.OffThenAsLeft, Pc(Merged(Edit(PcAudioConnectOutcome.AlwaysOn), atTyping, ownB)));
        // And leaving B puts A's saved value back on screen, not the old one.
        Assert.Equal(PcAudioConnectOutcome.AlwaysOn, Pc(screenAtTyping));
    }

    /// <summary>B is typed, settled, and is the connected radio. The Audio tab saves
    /// B: the combo shows the saved value and the baseline is B's own from the settle,
    /// so the next stash keeps the saved value for B.</summary>
    [Fact]
    public void An_Audio_tab_save_after_the_settle_is_the_typed_radios()
    {
        AssertWindowless();
        object baselineB = Edit(PcAudioConnectOutcome.OffThenAsLeft);   // B's own, at the settle
        object stashB = Edit(PcAudioConnectOutcome.OffThenAsLeft);
        object screenAtTyping = Edit(PcAudioConnectOutcome.NotChosenYet);   // A's
        BringAlong("B", PcAudioConnectOutcome.AlwaysOff, combo: "B", current: "A", typed: "B", baselineB, screenAtTyping, stashB);
        Assert.Equal(PcAudioConnectOutcome.OffThenAsLeft, Pc(baselineB));
        Assert.Equal(PcAudioConnectOutcome.AlwaysOff, Pc(stashB));
        Assert.Equal(PcAudioConnectOutcome.NotChosenYet, Pc(screenAtTyping));
        Assert.Equal(PcAudioConnectOutcome.AlwaysOff, Pc(Merged(Edit(PcAudioConnectOutcome.AlwaysOff), baselineB, stashB)));
    }

    // ---- receipts, through the pure commit announcement ----

    private static string Note(PcAudioConnectOutcome o) => PcAudioChoiceEdits.WaitingNote("Shack FLEX-8600", o);

    [Fact]
    public void Connected_radio_only_on_OK_the_waiting_note_is_in_the_advisory()
    {
        AssertWindowless();
        var said = SettingsDialog.CommitAnnouncement(closing: true, pttDropped: false,
            refused: Array.Empty<string>(), queued: new[] { Note(PcAudioConnectOutcome.OffThenAsLeft) },
            applied: Array.Empty<string>());
        Assert.Null(said.Spoken);
        Assert.StartsWith(Lexicon.Get("settings.commit.some_items_wait_lead"), said.Advisory!, StringComparison.Ordinal);
        Assert.Contains(Note(PcAudioConnectOutcome.OffThenAsLeft), said.Advisory!, StringComparison.Ordinal);
        Assert.Contains("at the next connection", said.Advisory!, StringComparison.Ordinal);
    }

    [Fact]
    public void Connected_radio_only_on_Apply_the_note_is_spoken()
    {
        AssertWindowless();
        var said = SettingsDialog.CommitAnnouncement(closing: false, pttDropped: false,
            refused: Array.Empty<string>(), queued: new[] { Note(PcAudioConnectOutcome.AlwaysOn) },
            applied: Array.Empty<string>());
        Assert.Null(said.Advisory);
        Assert.Contains(Note(PcAudioConnectOutcome.AlwaysOn), said.Spoken!, StringComparison.Ordinal);
    }

    [Fact]
    public void A_connected_radio_mixed_with_a_disconnected_one_both_wait_and_neither_is_done_right_away()
    {
        AssertWindowless();
        string connected = Note(PcAudioConnectOutcome.AlwaysOff);
        string other = PcAudioChoiceEdits.WaitingNote("Field 6300", PcAudioConnectOutcome.OnThenAsLeft);
        var said = SettingsDialog.CommitAnnouncement(closing: true, pttDropped: false,
            refused: Array.Empty<string>(), queued: new[] { connected, other },
            applied: new[] { "Radio name saved." });
        string advisory = said.Advisory!;
        int done = advisory.IndexOf(Lexicon.Get("settings.commit.done_right_away_lead"), StringComparison.Ordinal);
        Assert.True(done > 0);
        Assert.InRange(advisory.IndexOf(connected, StringComparison.Ordinal), 0, done);
        Assert.InRange(advisory.IndexOf(other, StringComparison.Ordinal), 0, done);
        Assert.DoesNotContain(connected, advisory.Substring(done), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_saved_note_names_the_radio_and_waits_for_the_next_connect()
    {
        AssertWindowless();
        foreach (var o in new[] { PcAudioConnectOutcome.OnThenAsLeft, PcAudioConnectOutcome.OffThenAsLeft,
                     PcAudioConnectOutcome.AlwaysOn, PcAudioConnectOutcome.AlwaysOff })
        {
            Assert.Contains("Shack FLEX-8600", Note(o), StringComparison.Ordinal);
            bool always = o is PcAudioConnectOutcome.AlwaysOn or PcAudioConnectOutcome.AlwaysOff;
            Assert.Contains(always ? "at every connection" : "at the next connection", Note(o), StringComparison.Ordinal);
        }
    }
}
