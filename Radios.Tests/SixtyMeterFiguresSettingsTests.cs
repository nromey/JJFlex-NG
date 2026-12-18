#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Radios;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// #1161 lane B, B2 pieces 6 and 8c: each radio's two 60 meter power figures
/// in Settings, the per-operator switch for the hold's sentences, and Settings
/// asking the connected radio's holds to look again after a commit.
/// </summary>
/// <remarks>
/// The dialog itself is a window, so its wiring is read from source here (the
/// pattern <see cref="SpokenNameContainsLabelTests"/> uses); the figures' rules
/// are pure and tested directly. What a re-evaluation may DO when a figure
/// changes in place is the hold's business, and is held by PowerHoldTests and
/// PowerHoldRigTests (a higher figure saved while staying in the segment is
/// never written; a lower one is).
/// </remarks>
[Collection(RadioConfigStaticsCollection.Name)]
public class SixtyMeterFiguresSettingsTests
{
    private static string Source(string file) =>
        Regex.Replace(File.ReadAllText(Path.Combine(FieldKeyMapScan.RepoRoot(), "JJFlexWpf", "Dialogs", file)), @"\s+", " ");

    [Theory]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("0", 0)]
    [InlineData("9", 9)]
    [InlineData(" 100 ", 100)]
    [InlineData("500", 500)]
    public void A_figure_is_empty_for_no_limit_or_whole_watts_up_to_an_Auroras_500(string text, int? watts)
    {
        Assert.True(PowerCeilingFigures.TryParseFigure(text, out int? parsed));
        Assert.Equal(watts, parsed);
    }

    [Theory]
    [InlineData("501")]
    [InlineData("-1")]
    [InlineData("9.15")]
    [InlineData("9 W")]
    [InlineData("nine")]
    [InlineData("+9")]
    public void Anything_else_is_refused_and_never_guessed_at(string text)
    {
        Assert.False(PowerCeilingFigures.TryParseFigure(text, out int? parsed));
        Assert.Null(parsed);
    }

    [Fact]
    public void A_figure_shows_as_its_number_or_empty_and_reads_back_the_same()
    {
        foreach (int? w in new int?[] { null, 0, 9, 100, 500 })
        {
            Assert.True(PowerCeilingFigures.TryParseFigure(PowerCeilingFigures.FigureText(w), out int? back));
            Assert.Equal(w, back);
        }
    }

    [Fact]
    public void The_receipt_says_watts_or_no_limit()
    {
        Lexicon.Load(Lexicon.Partitions);
        Assert.Equal("9 watts", PowerFieldLimits.FigureWords(9));
        Assert.Equal(Lexicon.Get("settings.profile.sixty_power_no_limit"), PowerFieldLimits.FigureWords(null));
    }

    /// <summary>
    /// Repair round 5, item 4 (Codex's re-check of round 4): the floor note is worked
    /// out from the model and the figures alone, so it says what the limit becomes
    /// and never that power is held there. And the key-down refusal says a zero
    /// limit as a limit: it is said exactly when power is above it, so "zero, so
    /// nothing goes out" there was false.
    /// </summary>
    [Fact]
    public void The_floor_note_and_the_power_refusal_say_a_limit_never_a_held_power()
    {
        Lexicon.Load(Lexicon.Partitions);
        string note = PowerFieldLimits.BelowFloorNote("FLEX-6300", new PowerCeilingFigures(100, 0))!;
        Assert.DoesNotContain("held", note, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("1 watt", note, StringComparison.Ordinal);
        foreach (var (reason, sixty, lockout) in new[]
        {
            (PowerCeilingReason.SixtyMeterSegment, SixtyMeterReason.PowerAboveCap, LockoutReason.None),
            (PowerCeilingReason.SixtyMeterChannel, SixtyMeterReason.PowerAboveCap, LockoutReason.None),
            (PowerCeilingReason.ThirtyMeter, SixtyMeterReason.PowerAboveThirtyMeterLimit, LockoutReason.None),
            (PowerCeilingReason.ClassSegment, SixtyMeterReason.None, LockoutReason.PowerAboveClassLimit),
        })
        {
            var zero = new TransmitVerdict(lockout, sixty) { PowerCap = new PowerCeiling(reason, 0, 0), PowerScale = PowerScale.Standard };
            string said = zero.RefusalSentence()!;
            Assert.DoesNotContain("nothing goes out", said, StringComparison.Ordinal);
            Assert.Contains("above " + Lexicon.Get("audio.transmit_hold.limit_zero"), said, StringComparison.Ordinal);
            // Control: a limit above zero is said in watts, as before.
            var nine = new TransmitVerdict(lockout, sixty) { PowerCap = new PowerCeiling(reason, 9, 9), PowerScale = PowerScale.Standard };
            Assert.Contains("above 9 watts", nine.RefusalSentence()!, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_figure_under_what_the_rig_can_run_at_says_the_limit_becomes_the_floor()
    {
        Lexicon.Load(Lexicon.Partitions);
        string? note = PowerFieldLimits.BelowFloorNote("FLEX-6300", new PowerCeilingFigures(100, 0));
        Assert.NotNull(note);
        Assert.Contains("1 watt", note!, StringComparison.Ordinal);
        // Control: at the floor, empty, or a radio with no floor says nothing.
        Assert.Null(PowerFieldLimits.BelowFloorNote("FLEX-6300", new PowerCeilingFigures(100, 1)));
        Assert.Null(PowerFieldLimits.BelowFloorNote("FLEX-6300", new PowerCeilingFigures(null, null)));
        Assert.Null(PowerFieldLimits.BelowFloorNote("FLEX-8600", new PowerCeilingFigures(100, 0)));
    }

    /// <summary>Repair round 3, item 11: the changelog piece gives Part 97's limits as
    /// the register records them (100 W and 9.15 W ERP), never calls the app's 9 W
    /// starting figure Part 97's own, and makes no promise for the 6300 while the
    /// Transmit menu there still refuses Dummy Load mode.</summary>
    [Fact]
    public void The_changelog_piece_gives_Part_97s_figures_as_ERP_and_the_9_watts_as_ours()
    {
        string piece = File.ReadAllText(Path.Combine(FieldKeyMapScan.RepoRoot(), "docs", "changelog.d", "junkbox-1161-power-caps.md"));
        Assert.Contains("9.15 watts", piece, StringComparison.Ordinal);
        Assert.Contains("effective radiated power", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("Part 97's figures for a dipole", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("1 watt on a 6300", piece, StringComparison.Ordinal);
    }

    /// <summary>Repair round 4, item 12: the piece promises no more than the holds do.
    /// A limit is not a guarantee (the radio's own lowest power, a radio refusing power
    /// changes, the hold giving up), the switch changes only what is heard, the filter's
    /// put-back waits on the radio allowing filter changes, off a channel's dial the
    /// radio may still transmit, and the amplifier reminder is for an amplifier the
    /// radio reports.</summary>
    [Fact]
    public void The_changelog_piece_promises_no_more_than_the_holds_do()
    {
        string piece = File.ReadAllText(Path.Combine(FieldKeyMapScan.RepoRoot(), "docs", "changelog.d", "junkbox-1161-power-caps.md"));
        Assert.Contains("not a guarantee", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("The limits still hold", piece, StringComparison.Ordinal);
        Assert.Contains("changes only what you hear, not what is held", piece, StringComparison.Ordinal);
        Assert.Contains("once it allows them again", piece, StringComparison.Ordinal);
        Assert.Contains("and the radio allows filter changes", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("so the radio's own refusal is what you hear", piece, StringComparison.Ordinal);
        Assert.Contains("the radio may still transmit", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("With an external amplifier in operate", piece, StringComparison.Ordinal);
        Assert.Contains("An amplifier the radio does not report gets no reminder", piece, StringComparison.Ordinal);
        // Repair round 5, item 12 (Codex's re-check of round 4): the lowering is heard
        // only with the announcements on; a limit under the radio's lowest power
        // becomes that power, and a radio refusing changes can leave power above even
        // that; the Novice and Technician limit carries the same exceptions; the filter
        // narrowing and every put-back are requests the radio can refuse; and the 60
        // meter answer gives JJ Flexible's reading, not the radio's reason.
        // (Repair round 7 drops the lowering's "unless you have turned those
        // announcements off" with the promise it qualified; see below.)
        Assert.DoesNotContain("holds the power at that lowest setting", piece, StringComparison.Ordinal);
        Assert.Contains("even above that lowest setting", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("power is held to 200 watts", piece, StringComparison.Ordinal);
        Assert.Contains("with the same exceptions as the other limits", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("your transmit filter is narrowed", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("your own filter is put back", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("your filter is put back", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("it is put back the next time you connect", piece, StringComparison.Ordinal);
        Assert.Contains("The radio can refuse either request or not answer it", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("often says why", piece, StringComparison.Ordinal);
        Assert.Contains("not the radio's reason", piece, StringComparison.Ordinal);
        // Repair round 6, item 4 (Codex's DRAFT blockers on round 5), said less rather
        // than qualified: the floor is said only when JJ Flexible knows the model and
        // lowers to it; a refused or unanswered filter request is said only for the
        // narrowing and the leave put-back, not for the disconnect, reconnect or
        // permission-return put-backs; and Dummy Load mode says "not known yet" when a
        // power is not known, so it does not always tell you the power it is at.
        Assert.DoesNotContain("and you are told what it is", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("and then you hear so", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("even with the announcements turned off", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("what power the radio is really at", piece, StringComparison.Ordinal);
        // Repair round 7, item 4 (Codex's words re-check of round 6), said less: the
        // lowering and the amplifier reminder go through JJ Flexible's speech, which
        // speech verbosity Off also holds back, so neither is promised outright; Dummy
        // Load mode's warning comes once each time the mode is turned on, not every
        // time it cannot hold; and with the mode on, a key above a 60 meter, 30 meter
        // or license limit is still refused when the power could not be lowered.
        Assert.DoesNotContain("When your power is lowered to fit, you hear it", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("you hear it once", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("tells you plainly when it cannot hold it", piece, StringComparison.Ordinal);
        Assert.Contains("it is not said in Dummy Load mode or while your speech verbosity is set to Off", piece, StringComparison.Ordinal);
        Assert.DoesNotContain("the first time on each connection", piece, StringComparison.Ordinal);
        Assert.Contains("once each time you turn the mode on", piece, StringComparison.Ordinal);
        Assert.Contains("pressing to transmit is still refused above a 60 meter, 30 meter or license limit", piece, StringComparison.Ordinal);
    }

    [Fact]
    public void The_Part_97_button_fills_in_100_and_9()
    {
        string src = Source("SettingsDialog.PowerCaps.cs");
        Assert.Contains("SixtyMeterChannelCapBox.Text = PowerCeilingFigures.FigureText(PowerCeilingFigures.Part97ChannelCeilingWatts);", src, StringComparison.Ordinal);
        Assert.Contains("SixtyMeterSegmentCapBox.Text = PowerCeilingFigures.FigureText(PowerCeilingFigures.Part97SegmentCeilingWatts);", src, StringComparison.Ordinal);
        Assert.Equal(100, PowerCeilingFigures.Part97ChannelCeilingWatts);
        Assert.Equal(9, PowerCeilingFigures.Part97SegmentCeilingWatts);
    }

    [Fact]
    public void The_figures_ride_the_per_radio_stash_validation_and_commit_with_no_radio_needed()
    {
        string profile = Source("SettingsDialog.RadioProfile.cs");
        // Stashed when the picker moves, loaded as saved or stashed.
        Assert.Contains("SixtyChannelText = SixtyMeterChannelCapBox.Text?.Trim() ?? \"\",", profile, StringComparison.Ordinal);
        Assert.Contains("SixtySegmentText = SixtyMeterSegmentCapBox.Text?.Trim() ?? \"\",", profile, StringComparison.Ordinal);
        Assert.Contains("LoadSixtyMeterFigures(cfg, stashed);", profile, StringComparison.Ordinal);
        // Validated before anything is committed, with the punch port.
        Assert.Contains("if (!SixtyMeterFiguresValid(radioId, edit)) return false;", profile, StringComparison.Ordinal);
        // Committed through the same per-radio update as every other choice,
        // with the before-and-after copy, so a concurrent writer is not undone.
        Assert.Contains("CommitSixtyMeterFigures(cfg, edit, connected, disp, notesQueued, notesApplied)", profile, StringComparison.Ordinal);
        Assert.Contains("cfg.SixtyMeterChannelCapWatts, cfg.SixtyMeterSegmentCapWatts);", profile, StringComparison.Ordinal);
        Assert.Contains("if (before.SixtyMeterChannelCapWatts != cfg.SixtyMeterChannelCapWatts) fresh.SixtyMeterChannelCapWatts = cfg.SixtyMeterChannelCapWatts;", profile, StringComparison.Ordinal);
        Assert.Contains("if (before.SixtyMeterSegmentCapWatts != cfg.SixtyMeterSegmentCapWatts) fresh.SixtyMeterSegmentCapWatts = cfg.SixtyMeterSegmentCapWatts;", profile, StringComparison.Ordinal);
        // Not gated on a connection: the commit's receipt says queued or applied.
        string caps = Source("SettingsDialog.PowerCaps.cs");
        Assert.Contains("connected ? \"settings.profile.sixty_power_saved\" : \"settings.profile.sixty_power_saved_queued\"", caps, StringComparison.Ordinal);
    }

    [Fact]
    public void The_switch_is_loaded_and_saved_with_the_licence_and_never_needs_a_radio()
    {
        string main = Source("SettingsDialog.xaml.cs");
        Assert.Contains("LoadTransmitHoldSettings();", main, StringComparison.Ordinal);
        Assert.Contains("SaveTransmitHoldSwitch();", main, StringComparison.Ordinal);
        string caps = Source("SettingsDialog.PowerCaps.cs");
        Assert.Contains("SayTransmitHoldChangesCheckbox.IsChecked = _licenseConfig.SayTransmitHoldChanges;", caps, StringComparison.Ordinal);
        Assert.Contains("_licenseConfig.SayTransmitHoldChanges = SayTransmitHoldChangesCheckbox.IsChecked != false;", caps, StringComparison.Ordinal);
    }

    // ---- repair round 2, item 12: a typed serial keeps its own figures ----

    /// <summary>Codex's finding: with the 8600 selected at 50 and 80, typing a new
    /// serial and pressing Apply gave the new radio 50 and 80. It starts at its own
    /// (the defaults for a radio never seen) unless the boxes were edited after typing.</summary>
    [Fact]
    public void A_typed_serial_starts_at_its_own_figures_not_the_selected_radios()
    {
        var defaults = (PowerCeilingFigures.FigureText(PowerCeilingFigures.Part97ChannelCeilingWatts),
            PowerCeilingFigures.FigureText(PowerCeilingFigures.Part97SegmentCeilingWatts));
        // Typed, boxes untouched since: the new radio's own.
        Assert.Equal(defaults, TypedSerialFigures.For(("50", "80"), ("50", "80"), defaults));
        // No typing seen at all: its own too.
        Assert.Equal(defaults, TypedSerialFigures.For(("50", "80"), null, defaults));
    }

    [Fact]
    public void Control_boxes_edited_after_typing_the_serial_are_the_new_radios()
    {
        var defaults = ("100", "100");
        Assert.Equal(("40", ""), TypedSerialFigures.For(("40", ""), ("50", "80"), defaults));
    }

    [Fact]
    public void The_dialog_shows_the_typed_radios_figures_and_applies_the_rule_to_the_typed_radio()
    {
        string caps = Source("SettingsDialog.PowerCaps.cs");
        Assert.Contains("RadioProfilePicker.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,", caps, StringComparison.Ordinal);
        // Repair round 3, item 8: the boxes are retargeted to the typed serial's own figures.
        Assert.Contains("var (show, baseline) = TypedSerialFigures.Retarget(SixtyBoxesNow(), _sixtyTextAtTyping, OwnSixtyFiguresText(id!));", caps, StringComparison.Ordinal);
        Assert.Contains("SetSixtyBoxes(show);", caps, StringComparison.Ordinal);
        Assert.Contains("TypedSerialFigures.For(SixtyBoxesNow(), _sixtyTextAtTyping, _sixtyTextAtTyping ?? own);", caps, StringComparison.Ordinal);
        // The shown radio's edits are stashed under it before the boxes change.
        int text = caps.IndexOf("private void RadioProfilePickerText_Changed(", StringComparison.Ordinal);
        int stash = caps.IndexOf("if (_typedProfileRadioId == null) { StashCurrentProfileEdit();", text, StringComparison.Ordinal);
        int retarget = caps.IndexOf("TypedSerialFigures.Retarget(", text, StringComparison.Ordinal);
        Assert.True(text > 0 && stash > text && retarget > stash, "the loaded radio's edits are stashed before the boxes show the typed one's");
        string profile = Source("SettingsDialog.RadioProfile.cs");
        int helper = profile.IndexOf("private void StashProfileEditFor(string? radioId)", StringComparison.Ordinal);
        Assert.True(helper > 0);
        string body = profile[helper..profile.IndexOf("private void LoadRadioProfileIntoUi(", helper, StringComparison.Ordinal)];
        Assert.True(body.IndexOf("StashCurrentProfileEdit();", body.IndexOf("_currentProfileRadioId = radioId;", StringComparison.Ordinal), StringComparison.Ordinal)
            < body.IndexOf("TypedRadioKeepsItsOwnFigures(radioId!);", StringComparison.Ordinal));
        // Repair round 4, item 10: only what the operator changed since typing; the
        // rest is the typed radio's own (JJFlexWpf.Tests/TypedRadioOwnSettingsTests).
        int merge = body.IndexOf("MergeTypedRadioEdit(_pendingProfileEdits[radioId!], _profileEditAtTyping,", StringComparison.Ordinal);
        Assert.True(merge > body.IndexOf("_currentProfileRadioId = hold;", StringComparison.Ordinal)
            && merge < body.IndexOf("TypedRadioKeepsItsOwnFigures(radioId!);", StringComparison.Ordinal), "the typed radio's stash is merged before its figures are settled");
        Assert.Contains("_profileEditAtTyping = _profileScreenAtTyping.Copy();", caps, StringComparison.Ordinal);
        int endTyped = caps.IndexOf("private void EndTypedSerial()", StringComparison.Ordinal);
        Assert.Contains("_profileEditAtTyping = null;", caps[endTyped..caps.IndexOf("}", endTyped, StringComparison.Ordinal)], StringComparison.Ordinal);
        int typed = profile.IndexOf("StashProfileEditFor(typedId);", StringComparison.Ordinal);
        int validate = profile.IndexOf("if (!SixtyMeterFiguresValid(radioId, edit)) return false;", StringComparison.Ordinal);
        Assert.True(typed > 0 && validate > typed, "the typed radio's figures are settled before they are checked");
        // A refusal for a typed serial shows that radio, its refused figures from its
        // stash, as the radio loaded (repair round 4, item 11, replacing round 3's
        // kept baseline): a retry then stashes exactly what is on screen.
        int valid = caps.IndexOf("private bool SixtyMeterFiguresValid(", StringComparison.Ordinal);
        Assert.Contains("ShowProfileRadio(radioId);", caps[valid..], StringComparison.Ordinal);
        Assert.DoesNotContain("_sixtyTextAtTyping = SixtyBoxesNow();", caps, StringComparison.Ordinal);
    }

    // ---- repair round 5, item 9: the first typed radio keeps its edits ----

    /// <summary>
    /// Codex's re-check of round 4: with no known or connected radio, type a serial,
    /// choose Hole Punch and a fixed port, edit a figure, Apply. Nothing was loaded,
    /// so the baseline was null and the typed radio took its own defaults for every
    /// control but the figures: Hole Punch and the port were lost, and a bad port
    /// escaped the refusal. The baseline is what is on screen when typing begins,
    /// loaded radio or not (the merge itself: JJFlexWpf.Tests/TypedRadioOwnSettingsTests).
    /// </summary>
    [Fact]
    public void The_first_typed_radio_takes_its_baseline_from_the_screen_with_no_radio_loaded()
    {
        string caps = Source("SettingsDialog.PowerCaps.cs");
        int text = caps.IndexOf("private void RadioProfilePickerText_Changed(", StringComparison.Ordinal);
        int begins = caps.IndexOf("if (_typedProfileRadioId == null) { StashCurrentProfileEdit();", text, StringComparison.Ordinal);
        int screen = caps.IndexOf("_profileScreenAtTyping = ProfileEditFromScreen();", begins, StringComparison.Ordinal);
        int baseline = caps.IndexOf("_profileEditAtTyping = _profileScreenAtTyping.Copy();", screen, StringComparison.Ordinal);
        int retarget = caps.IndexOf("TypedSerialFigures.Retarget(", text, StringComparison.Ordinal);
        Assert.True(text > 0 && begins > text && screen > begins && baseline > screen && retarget > baseline,
            "the screen when typing begins is the baseline, with or without a loaded radio");
        Assert.DoesNotContain("_currentProfileRadioId!, out var atTyping", caps, StringComparison.Ordinal);
        string profile = Source("SettingsDialog.RadioProfile.cs");
        int read = profile.IndexOf("private RadioProfileEdit ProfileEditFromScreen()", StringComparison.Ordinal);
        int stash = profile.IndexOf("private void StashCurrentProfileEdit()", StringComparison.Ordinal);
        Assert.True(read > 0 && stash > 0, "one reading of the screen");
        Assert.Contains("_pendingProfileEdits[_currentProfileRadioId] = ProfileEditFromScreen();", profile, StringComparison.Ordinal);
        int end = caps.IndexOf("private void EndTypedSerial()", StringComparison.Ordinal);
        Assert.Contains("_profileScreenAtTyping = null;", caps[end..caps.IndexOf("}", end, StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    // ---- repair round 5, item 10: replacing a typed serial keeps each radio's edits ----

    /// <summary>
    /// Codex's re-check of round 4: A, type B, enter 40 W and a port, replace the
    /// whole text with C in one edit, Apply: B's edits landed in C. Through a blank
    /// picker instead, B's port stayed on screen for A's next stash. Both now leave B
    /// first: its edits stashed under it, the screen back to the controls as typing
    /// began, and the new serial's boxes at its own figures.
    /// </summary>
    [Fact]
    public void Leaving_a_typed_serial_stashes_its_edits_under_it_and_puts_the_screen_back()
    {
        string caps = Source("SettingsDialog.PowerCaps.cs");
        int text = caps.IndexOf("private void RadioProfilePickerText_Changed(", StringComparison.Ordinal);
        string handler = caps[text..caps.IndexOf("private void EndTypedSerial()", text, StringComparison.Ordinal)];
        int undone = handler.IndexOf("if (!typing) {", StringComparison.Ordinal);
        int leaveOnClear = handler.IndexOf("if (_typedProfileRadioId != null) LeaveTypedTarget();", undone, StringComparison.Ordinal);
        int endOnClear = handler.IndexOf("EndTypedSerial();", leaveOnClear, StringComparison.Ordinal);
        Assert.True(undone > 0 && leaveOnClear > undone && endOnClear > leaveOnClear, "a cleared picker leaves the typed radio before ending the edit");
        Assert.DoesNotContain("SetSixtyBoxes(OwnSixtyFiguresText(_currentProfileRadioId!));", handler, StringComparison.Ordinal);
        int replaced = handler.IndexOf("else { // Another serial replaces the typed one", StringComparison.Ordinal);
        int leave = handler.IndexOf("LeaveTypedTarget();", replaced, StringComparison.Ordinal);
        int retarget = handler.IndexOf("TypedSerialFigures.Retarget(", StringComparison.Ordinal);
        Assert.True(replaced > 0 && leave > replaced && retarget > leave, "another serial leaves the outgoing one before the boxes are retargeted");
        string profile = Source("SettingsDialog.RadioProfile.cs");
        int at = profile.IndexOf("private void LeaveTypedTarget()", StringComparison.Ordinal);
        Assert.True(at > 0, "LeaveTypedTarget exists");
        string body = profile[at..profile.IndexOf("private static (RadioProfileEdit? Stash, RadioProfileEdit Screen) LeaveTypedEdit(", at, StringComparison.Ordinal)];
        int stash = body.IndexOf("StashProfileEditFor(outgoing);", StringComparison.Ordinal);
        int judged = body.IndexOf("LeaveTypedEdit(_pendingProfileEdits[outgoing], own, hadStash, atTyping);", stash, StringComparison.Ordinal);
        int screen = body.IndexOf("ShowProfileEditOnScreen(screen,", judged, StringComparison.Ordinal);
        int boxes = body.IndexOf("SetSixtyBoxes((screen.SixtyChannelText, screen.SixtySegmentText));", screen, StringComparison.Ordinal);
        int figures = body.IndexOf("_sixtyTextAtTyping = null;", boxes, StringComparison.Ordinal);
        int baseline = body.IndexOf("_profileEditAtTyping = screen.Copy();", figures, StringComparison.Ordinal);
        Assert.True(stash > 0 && judged > stash && screen > judged && boxes > screen && figures > boxes && baseline > figures,
            "stashed under the outgoing radio, then the screen and the baseline put back");
        // The load and the put-back write the screen one way.
        int load = profile.IndexOf("private void LoadRadioProfileIntoUi(", StringComparison.Ordinal);
        Assert.Contains("ShowProfileEditOnScreen(shown, cfg);", profile[load..profile.IndexOf("private void ShowProfileEditOnScreen(", load, StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    // ---- repair round 5, item 11: No physical access judges the radio being edited ----

    /// <summary>Codex's re-check of round 4: with A set up for remote operation and B
    /// typed, checking No physical access read A's controls and said the safeguards
    /// were in place for B. The typed radio's three are shown before either cascade
    /// reads them (the rule itself: JJFlexWpf.Tests/TypedRadioOwnSettingsTests).</summary>
    [Fact]
    public void No_physical_access_reads_the_typed_radios_settings_before_the_cascade()
    {
        string profile = Source("SettingsDialog.RadioProfile.cs");
        int click = profile.IndexOf("private void RadioProfileNoPhysicalAccess_Click(", StringComparison.Ordinal);
        int show = profile.IndexOf("ShowTypedTargetsCascadeSettings();", click, StringComparison.Ordinal);
        int on = profile.IndexOf("RunNoPhysicalAccessCascadeOn();", click, StringComparison.Ordinal);
        int off = profile.IndexOf("RunNoPhysicalAccessCascadeOff();", click, StringComparison.Ordinal);
        Assert.True(click > 0 && show > click && on > show && off > show, "the typed radio's settings are shown before either cascade reads the controls");
        int helper = profile.IndexOf("private void ShowTypedTargetsCascadeSettings()", StringComparison.Ordinal);
        string body = profile[helper..profile.IndexOf("private static void AlignCascadeSettingsWithTarget(", helper, StringComparison.Ordinal)];
        Assert.Contains("AlignCascadeSettingsWithTarget(screen, atTyping, own);", body, StringComparison.Ordinal);
        Assert.Contains("RadioProfileRemOnCombo.SelectedIndex = (int)screen.RemOn;", body, StringComparison.Ordinal);
    }

    // ---- repair round 3, items 8 and 9: box by box, and the right radio's stash ----

    /// <summary>Codex: from a saved profile at 50 and 50, type an unknown serial,
    /// edit only the channel figure to 40, Apply: the new radio got 40 and 50, not 40
    /// and its own 9 W default.</summary>
    [Fact]
    public void A_one_box_edit_for_a_typed_serial_changes_only_that_box()
    {
        var defaults = (PowerCeilingFigures.FigureText(PowerCeilingFigures.Part97ChannelCeilingWatts),
            PowerCeilingFigures.FigureText(PowerCeilingFigures.Part97SegmentCeilingWatts));
        // Typing begins: the boxes show the typed radio's own.
        var (show, baseline) = TypedSerialFigures.Retarget(("50", "50"), null, defaults);
        Assert.Equal(defaults, show);
        // The operator edits only the channel box.
        var boxes = ("40", show.Item2);
        Assert.Equal(("40", defaults.Item2), TypedSerialFigures.For(boxes, baseline, baseline));
        // Even judged against the old, whole-pair baseline of the radio shown before.
        Assert.Equal(("40", defaults.Item2), TypedSerialFigures.For(("40", "50"), ("50", "50"), defaults));
    }

    [Fact]
    public void Another_keystroke_keeps_an_edited_box_and_retargets_the_other()
    {
        var (show, baseline) = TypedSerialFigures.Retarget(("50", "50"), null, ("9", "100"));
        Assert.Equal(("9", "100"), show);
        // Channel edited to 40; one more character typed, a radio whose own are 7 and 60.
        var again = TypedSerialFigures.Retarget(("40", "100"), baseline, ("7", "60"));
        Assert.Equal(("40", "60"), again.Show);
        Assert.Equal(("9", "60"), again.Baseline);   // the channel box still reads as edited
        Assert.Equal(("40", "60"), TypedSerialFigures.For(again.Show, again.Baseline, again.Baseline));
    }

    /// <summary>The refused retry: the typed radio's figures were refused (a bad
    /// channel figure, a good segment edit). Fixing the channel keeps the segment edit.</summary>
    [Fact]
    public void A_refused_retry_keeps_the_other_boxs_edit()
    {
        var baseline = ("9", "100");                 // the typed radio's own, as first shown
        var afterFix = ("30", "40");                 // channel fixed; segment edited to 40 before the refusal
        Assert.Equal(("30", "40"), TypedSerialFigures.For(afterFix, baseline, baseline));
    }

    /// <summary>Codex, noted: a connected radio's figure change was marked for the
    /// holds before its profile write, so a write that failed still asked them to look
    /// again at figures that were never saved.</summary>
    [Fact]
    public void A_connected_figure_change_is_marked_only_after_its_profile_write_succeeds()
    {
        string caps = Source("SettingsDialog.PowerCaps.cs");
        int commit = caps.IndexOf("private bool CommitSixtyMeterFigures(", StringComparison.Ordinal);
        Assert.DoesNotContain("FiguresSavedForConnected", caps[commit..], StringComparison.Ordinal);
        string profile = Source("SettingsDialog.RadioProfile.cs");
        int update = profile.IndexOf("if (RadioConfig.Update(radioId, fresh => {", StringComparison.Ordinal);
        int saved = profile.IndexOf("anySaved = true;", update, StringComparison.Ordinal);
        int mark = profile.IndexOf("if (figuresChanged && connected) _holdsLedger?.FiguresSavedForConnected();", update, StringComparison.Ordinal);
        int failed = profile.IndexOf("settings.profile.save_failed", update, StringComparison.Ordinal);
        Assert.True(update > 0 && saved > update && mark > saved && failed > mark, "marked in the success branch only");
        Assert.Single(Regex.Matches(profile + caps, @"FiguresSavedForConnected\(\)"));
    }

    /// <summary>Codex: load A, type B, edit a figure for B, choose C: the boxes were
    /// stashed under A.</summary>
    [Fact]
    public void The_stash_belongs_to_the_radio_being_edited()
    {
        Assert.Equal("B", TypedSerialFigures.StashOwner("A", "B"));
        Assert.Equal("A", TypedSerialFigures.StashOwner("A", null));
        string profile = Source("SettingsDialog.RadioProfile.cs");
        int changed = profile.IndexOf("private void RadioProfilePicker_SelectionChanged(", StringComparison.Ordinal);
        int stash = profile.IndexOf("StashProfileEditFor(TypedSerialFigures.StashOwner(_currentProfileRadioId, _typedProfileRadioId));", changed, StringComparison.Ordinal);
        int end = profile.IndexOf("EndTypedSerial();", changed, StringComparison.Ordinal);
        int load = profile.IndexOf("LoadRadioProfileIntoUi(item.Id, announce: true);", changed, StringComparison.Ordinal);
        Assert.True(changed > 0 && stash > changed && end > stash && load > end);
    }

    // ---- repair round 4, items 8, 9 and 11: the radio shown is the radio being edited ----

    /// <summary>The one way the tab shows a radio after a reload or a refusal: it ends
    /// the typed edit before loading, so the picker, the loaded radio and the edit
    /// target name the same radio.</summary>
    private static string ShowProfileRadioBody()
    {
        string profile = Source("SettingsDialog.RadioProfile.cs");
        int show = profile.IndexOf("private void ShowProfileRadio(string? radioId)", StringComparison.Ordinal);
        Assert.True(show > 0, "ShowProfileRadio exists");
        string body = profile[show..profile.IndexOf("private void RadioProfilePicker_SelectionChanged(", show, StringComparison.Ordinal)];
        int end = body.IndexOf("EndTypedSerial();", StringComparison.Ordinal);
        int text = body.IndexOf("RadioProfilePicker.Text = radioId;", StringComparison.Ordinal);
        int load = body.IndexOf("LoadRadioProfileIntoUi(item?.Id ?? radioId!, announce: false);", StringComparison.Ordinal);
        Assert.True(end > 0 && text > end && load > text, "typing ended, an unlisted serial put in the picker, then its controls loaded");
        return body;
    }

    /// <summary>Codex: load A, type B, edit B, Apply: the picker went back to A and A
    /// was reloaded, but B stayed the typed target, so the next stash put A's
    /// controls under B. A successful Apply ends the typed edit and shows the radio
    /// being edited.</summary>
    [Fact]
    public void A_successful_Apply_ends_the_typed_edit_and_shows_the_radio_being_edited()
    {
        ShowProfileRadioBody();
        string profile = Source("SettingsDialog.RadioProfile.cs");
        int commit = profile.IndexOf("private bool CommitRadioProfiles(", StringComparison.Ordinal);
        string body = profile[commit..];
        int keep = body.IndexOf("string? keep = TypedSerialFigures.StashOwner(_currentProfileRadioId, _typedProfileRadioId);", StringComparison.Ordinal);
        int clear = body.IndexOf("_pendingProfileEdits.Clear();", StringComparison.Ordinal);
        int populate = body.IndexOf("PopulateRadioProfilePicker();", StringComparison.Ordinal);
        int shown = body.IndexOf("ShowProfileRadio(keep ?? (RadioProfilePicker.SelectedItem as RadioProfileItem)?.Id);", StringComparison.Ordinal);
        int typedOnly = body.IndexOf("else if (_typedProfileRadioId != null)", StringComparison.Ordinal);
        Assert.True(keep > 0 && clear > keep && populate > clear && shown > populate && typedOnly > shown,
            "the radio being edited is taken before the stash is cleared and shown after every repopulation");
        Assert.DoesNotContain("LoadRadioProfileIntoUi(keep!", body, StringComparison.Ordinal);
    }

    /// <summary>Codex: load A, type B, edit B's figures, switch tabs and come back: the
    /// return stashed B's edits under A, then showed the connected radio. They are
    /// stashed under the radio being edited, and that radio is shown again.</summary>
    [Fact]
    public void A_tab_round_trip_keeps_the_typed_radios_edits_its_own()
    {
        ShowProfileRadioBody();
        string profile = Source("SettingsDialog.RadioProfile.cs");
        int loaded = profile.IndexOf("private void RadioProfileSection_Loaded(", StringComparison.Ordinal);
        string body = profile[loaded..profile.IndexOf("private void PopulateRadioProfilePicker()", loaded, StringComparison.Ordinal)];
        int owner = body.IndexOf("string? editing = TypedSerialFigures.StashOwner(_currentProfileRadioId, _typedProfileRadioId);", StringComparison.Ordinal);
        int stash = body.IndexOf("StashProfileEditFor(editing);", StringComparison.Ordinal);
        int populate = body.IndexOf("PopulateRadioProfilePicker();", StringComparison.Ordinal);
        int shown = body.IndexOf("ShowProfileRadio(editing ?? (RadioProfilePicker.SelectedItem as RadioProfileItem)?.Id);", StringComparison.Ordinal);
        Assert.True(owner > 0 && stash > owner && populate > stash && shown > populate,
            "stashed under the radio being edited before the reload, and that radio shown after it");
        Assert.DoesNotContain("StashCurrentProfileEdit();", body, StringComparison.Ordinal);
    }

    /// <summary>Codex: type B, give it a figure of 501, choose C, Apply: the refusal
    /// named B but the focus landed on C's box. The refused radio is shown in the
    /// picker and its boxes, listed or not, before the focus goes, on both refusal paths.</summary>
    [Fact]
    public void A_refused_Apply_shows_the_refused_radio_before_the_focus_goes()
    {
        ShowProfileRadioBody();
        string caps = Source("SettingsDialog.PowerCaps.cs");
        int valid = caps.IndexOf("private bool SixtyMeterFiguresValid(", StringComparison.Ordinal);
        string figures = caps[valid..caps.IndexOf("private bool CommitSixtyMeterFigures(", valid, StringComparison.Ordinal)];
        int tab = figures.IndexOf("SelectTabByHeader(\"Per-radio settings\");", StringComparison.Ordinal);
        int shown = figures.IndexOf("ShowProfileRadio(radioId);", StringComparison.Ordinal);
        int focus = figures.IndexOf(".Focus();", StringComparison.Ordinal);
        Assert.True(tab > 0 && shown > tab && focus > shown, "the 60 m refusal shows the radio, then focuses its box");
        Assert.Contains("|| _typedProfileRadioId != null) ShowProfileRadio(radioId);", figures, StringComparison.Ordinal);
        Assert.DoesNotContain("RadioProfilePicker.SelectedItem = item;", figures, StringComparison.Ordinal);
        string profile = Source("SettingsDialog.RadioProfile.cs");
        int validate = profile.IndexOf("private bool ValidateRadioProfileEdits()", StringComparison.Ordinal);
        string port = profile[validate..profile.IndexOf("if (!SixtyMeterFiguresValid(radioId, edit)) return false;", validate, StringComparison.Ordinal)];
        int portShown = port.IndexOf("ShowProfileRadio(radioId);", StringComparison.Ordinal);
        int portFocus = port.IndexOf("RadioProfilePunchPortBox.Focus();", StringComparison.Ordinal);
        Assert.True(portShown > 0 && portFocus > portShown, "the port refusal shows the radio, then focuses its box");
        Assert.DoesNotContain("RadioProfilePicker.SelectedItem = item;", port, StringComparison.Ordinal);
    }

    // ---- repair round 2, item 11: Apply is all or nothing ----

    /// <summary>The operator checks the rules box and types a bad port: Apply refuses.
    /// The old baseline was the live licence at the start of the next Apply, which the
    /// refused one had already changed, so the retry asked nothing of the holds and
    /// the box's change never reached them. The ledger moves only on a commit.</summary>
    [Fact]
    public void A_refused_Apply_then_a_good_retry_asks_the_holds_to_look_again()
    {
        var ledger = new TransmitHoldSettingsLedger("Extra|US|True|False|True");
        // The refused Apply commits nothing: Committed is not called.
        Assert.Equal("licence", ledger.Committed("Extra|US|True|True|True", radioConnected: true));
        Assert.Null(ledger.Committed("Extra|US|True|True|True", radioConnected: true));   // nothing new since
    }

    [Fact]
    public void A_figure_change_is_passed_on_once_and_a_retry_judges_against_what_was_committed()
    {
        var ledger = new TransmitHoldSettingsLedger("k1");
        ledger.FiguresSavedForConnected();
        Assert.Equal("60 meter figures", ledger.Committed("k1", radioConnected: true));
        Assert.Null(ledger.Committed("k1", radioConnected: true));
        ledger.FiguresSavedForConnected();
        Assert.Equal("licence and 60 meter figures", ledger.Committed("k2", radioConnected: true));
        // With no radio, nothing is asked, but the baseline still moves.
        Assert.Null(ledger.Committed("k3", radioConnected: false));
        Assert.Null(ledger.Committed("k3", radioConnected: true));
    }

    [Fact]
    public void The_commit_checks_the_per_radio_edits_without_saving_before_the_licence_is_written()
    {
        string profile = Source("SettingsDialog.RadioProfile.cs");
        int validate = profile.IndexOf("private bool ValidateRadioProfileEdits()", StringComparison.Ordinal);
        int commit = profile.IndexOf("private bool CommitRadioProfiles(", StringComparison.Ordinal);
        Assert.True(validate > 0 && commit > validate);
        string body = profile[validate..commit];
        Assert.Contains("SixtyMeterFiguresValid(radioId, edit)", body, StringComparison.Ordinal);
        Assert.DoesNotContain("RadioConfig.Update(", body, StringComparison.Ordinal);
        Assert.Contains("if (!ValidateRadioProfileEdits()) return false;", profile[commit..], StringComparison.Ordinal);
    }

    /// <summary>
    /// Piece 8c: every licence-box, class, figure and switch change asks the
    /// connected radio's holds to look again, after the licence is live.
    /// </summary>
    [Fact]
    public void A_commit_that_changed_what_the_holds_read_asks_them_to_look_again()
    {
        string main = Source("SettingsDialog.xaml.cs");
        int validate = main.IndexOf("if (!ValidateBeforeAnythingIsSaved()) return false;", StringComparison.Ordinal);
        int save = main.IndexOf("if (!SaveSettings()) return false;", StringComparison.Ordinal);
        int applied = main.IndexOf("SettingsApplied?.Invoke();", StringComparison.Ordinal);
        int again = main.IndexOf("ReevaluateTransmitHoldsIfChanged();", StringComparison.Ordinal);
        Assert.True(validate > 0 && validate < save, "everything a commit can refuse is checked before anything is written");
        Assert.True(again > applied, "the holds look again after the licence is live");
        // Repair round 2, item 11: the baseline is the ledger's, taken when the tab
        // loads and moved only by a commit, never the live values at Apply's start.
        Assert.DoesNotContain("string holdsBefore", main, StringComparison.Ordinal);

        string caps = Source("SettingsDialog.PowerCaps.cs");
        var key = Regex.Match(caps, @"private string TransmitHoldSettingsKey\(\) => string\.Join\(""\|"", (.*?)\);").Groups[1].Value;
        foreach (var field in new[] { "LicenseClass", "Country", "TxLockout", "EnforceTxRules", "SayTransmitHoldChanges" })
            Assert.Contains("_licenseConfig." + field, key, StringComparison.Ordinal);
        Assert.Contains("if (figuresChanged && connected) _holdsLedger?.FiguresSavedForConnected();", Source("SettingsDialog.RadioProfile.cs"), StringComparison.Ordinal);
        Assert.Contains("_holdsLedger = new TransmitHoldSettingsLedger(TransmitHoldSettingsKey());", caps, StringComparison.Ordinal);
        Assert.Contains("ValidateRadioProfileEdits() && PortForwardPortsValid(out _, out _);", caps, StringComparison.Ordinal);
        Assert.Contains("_rig!.ReevaluateTransmitHolds(why);", caps, StringComparison.Ordinal);
    }
}
