using System;
using System.Linq;
using System.Reflection;
using JJFlexWpf.Dialogs;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1161 repair round 4, item 10: a serial typed into the Per-radio settings picker
/// got every control's value copied from the radio loaded before it (its connection
/// preference and fixed port among them), because only the 60 m boxes are
/// retargeted to the typed radio. Its stash now takes from the screen only what the
/// operator changed since the typing began, and is otherwise the typed radio's own.
/// </summary>
/// <remarks>Windowless: an MTA thread throughout, and only the dialog's plain edit
/// record, reached by reflection. No SettingsDialog, control or window is built.</remarks>
public sealed class TypedRadioOwnSettingsTests
{
    private static readonly Type EditType =
        typeof(SettingsDialog).GetNestedType("RadioProfileEdit", BindingFlags.NonPublic)!;

    private static readonly MethodInfo Merge =
        typeof(SettingsDialog).GetMethod("MergeTypedRadioEdit", BindingFlags.NonPublic | BindingFlags.Static)!;

    private static object Edit(Action<dynamic>? set = null)
    {
        object e = Activator.CreateInstance(EditType, nonPublic: true)!;
        set?.Invoke(new EditSetter(e));
        return e;
    }

    private static object? Field(object e, string name) => EditType.GetField(name)!.GetValue(e);

    private static object Merged(object screen, object? atTyping, object own) =>
        Merge.Invoke(null, new[] { screen, atTyping, own })!;

    /// <summary>A's settings at typing: hole punch on a fixed port. B's own: automatic,
    /// no port. Nothing changed since typing: B keeps its own.</summary>
    [Fact]
    public void Switching_rows_does_not_copy_the_loaded_radios_settings_into_the_typed_one()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        object a = Edit(e => { e.Preference = RadioConnectionPreference.HolePunch; e.PunchPortText = "4999"; e.AllowRemotePort = true; });
        object screen = Edit(e => { e.Preference = RadioConnectionPreference.HolePunch; e.PunchPortText = "4999"; e.AllowRemotePort = true; });
        object b = Edit(e => { e.Preference = RadioConnectionPreference.Auto; e.PunchPortText = ""; e.AllowRemotePort = false; });
        object m = Merged(screen, a, b);
        Assert.Equal(RadioConnectionPreference.Auto, Field(m, "Preference"));
        Assert.Equal("", Field(m, "PunchPortText"));
        Assert.Equal(false, Field(m, "AllowRemotePort"));
    }

    [Fact]
    public void Control_a_setting_changed_after_typing_is_the_typed_radios()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        object a = Edit(e => { e.Preference = RadioConnectionPreference.HolePunch; e.NicknameText = "Shack"; e.LoadedNickname = "Shack"; });
        object screen = Edit(e => { e.Preference = RadioConnectionPreference.ForwardOnly; e.NicknameText = "Field"; e.LoadedNickname = "Shack"; });
        object b = Edit(e => { e.Preference = RadioConnectionPreference.Auto; e.NicknameText = ""; e.LoadedNickname = ""; });
        object m = Merged(screen, a, b);
        Assert.Equal(RadioConnectionPreference.ForwardOnly, Field(m, "Preference"));
        Assert.Equal("Field", Field(m, "NicknameText"));
        Assert.Equal("", Field(m, "LoadedNickname"));   // dirty against the typed radio's own name
    }

    [Fact]
    public void With_no_typing_seen_the_typed_radio_keeps_all_its_own()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        object screen = Edit(e => e.Preference = RadioConnectionPreference.HolePunch);
        object b = Edit(e => e.Preference = RadioConnectionPreference.Auto);
        Assert.Equal(RadioConnectionPreference.Auto, Field(Merged(screen, null, b), "Preference"));
    }

    /// <summary>
    /// Repair round 5, item 9: with no radio loaded, the screen when typing begins
    /// (here the defaults) is the baseline, so Hole Punch and a port chosen after
    /// typing are the typed radio's, and a bad port reaches the refusal.
    /// </summary>
    [Fact]
    public void The_first_typed_radio_keeps_the_settings_chosen_for_it_and_a_bad_port_reaches_the_refusal()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        object atTyping = Edit();                      // nothing loaded: the controls' defaults
        object own = Edit();                           // a radio never seen
        object screen = Edit(e => { e.Preference = RadioConnectionPreference.HolePunch; e.PunchPortText = "4999"; });
        object m = Merged(screen, atTyping, own);
        Assert.Equal(RadioConnectionPreference.HolePunch, Field(m, "Preference"));
        Assert.Equal("4999", Field(m, "PunchPortText"));
        object bad = Edit(e => e.PunchPortText = "99");
        Assert.Equal("99", Field(Merged(bad, atTyping, own), "PunchPortText"));
    }

    private static readonly MethodInfo Leave =
        typeof(SettingsDialog).GetMethod("LeaveTypedEdit", BindingFlags.NonPublic | BindingFlags.Static)!;

    private static (object? Stash, object Screen) Left(object merged, object own, bool hadStash, object atTyping)
    {
        Assert.NotNull(Leave);
        var r = Leave.Invoke(null, new[] { merged, own, hadStash, atTyping })!;
        var t = r.GetType();
        return (t.GetField("Item1")!.GetValue(r), t.GetField("Item2")!.GetValue(r)!);
    }

    /// <summary>
    /// Repair round 5, item 10, Codex's sequence: A loaded on a fixed port 5000; type
    /// B, enter port 4999 for it; replace the whole serial with C. B keeps 4999 as its
    /// own, the screen goes back to A's 5000 as the new baseline, and C, untouched
    /// since, gets its own settings, not B's.
    /// </summary>
    [Fact]
    public void Replacing_a_typed_serial_keeps_each_radios_edits_its_own()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        object atTyping = Edit(e => { e.Preference = RadioConnectionPreference.HolePunch; e.PunchPortText = "5000"; });
        object ownB = Edit(), ownC = Edit(e => e.PunchPortText = "6000");
        object screenB = Edit(e => { e.Preference = RadioConnectionPreference.HolePunch; e.PunchPortText = "4999"; });
        object mergedB = Merged(screenB, atTyping, ownB);
        var (stash, screen) = Left(mergedB, ownB, false, atTyping);
        Assert.NotNull(stash);
        Assert.Equal("4999", Field(stash!, "PunchPortText"));
        Assert.Equal("5000", Field(screen, "PunchPortText"));
        object c = Merged(screen, screen, ownC);
        Assert.Equal("6000", Field(c, "PunchPortText"));
        Assert.Equal(RadioConnectionPreference.Auto, Field(c, "Preference"));
    }

    /// <summary>Control: a serial passed through on the way to another (one more
    /// keystroke, nothing entered for it) leaves no stash behind.</summary>
    [Fact]
    public void Control_a_typed_serial_left_with_nothing_entered_for_it_is_not_stashed()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        object atTyping = Edit(e => e.PunchPortText = "5000");
        object own = Edit();
        object merged = Merged(atTyping, atTyping, own);
        Assert.Null(Left(merged, own, false, atTyping).Stash);
        Assert.NotNull(Left(merged, own, true, atTyping).Stash);   // a stash it had stays
    }

    private static readonly MethodInfo Align =
        typeof(SettingsDialog).GetMethod("AlignCascadeSettingsWithTarget", BindingFlags.NonPublic | BindingFlags.Static)!;

    private static void Aligned(object screen, object atTyping, object own)
    {
        Assert.NotNull(Align);
        Align.Invoke(null, new[] { screen, atTyping, own });
    }

    /// <summary>
    /// Repair round 5, item 11, Codex's sequence: A loaded with REM ON set to turn on
    /// and both remote-admin waivers on; B typed, its own all off. Checking No
    /// physical access read A's three and said they were in place. Aligned, the
    /// screen shows B's three, so the cascade finds all three needed; once it sets
    /// them, they are B's on Apply.
    /// </summary>
    [Fact]
    public void No_physical_access_judges_the_typed_radio_not_the_loaded_one()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Action<dynamic> remote = e => { e.RemOn = RemOnOnConnectModes.TurnOn; e.AllowRemotePort = true; e.AllowRemoteFirmware = true; };
        object atTyping = Edit(remote), screen = Edit(remote), ownB = Edit();
        Aligned(screen, atTyping, ownB);
        Assert.NotEqual(RemOnOnConnectModes.TurnOn, Field(screen, "RemOn"));
        Assert.Equal(false, Field(screen, "AllowRemotePort"));
        Assert.Equal(false, Field(screen, "AllowRemoteFirmware"));
        // The cascade sets all three on the screen; Apply merges them into B's.
        EditType.GetField("RemOn")!.SetValue(screen, RemOnOnConnectModes.TurnOn);
        EditType.GetField("AllowRemotePort")!.SetValue(screen, true);
        EditType.GetField("AllowRemoteFirmware")!.SetValue(screen, true);
        object m = Merged(screen, atTyping, ownB);
        Assert.Equal(RemOnOnConnectModes.TurnOn, Field(m, "RemOn"));
        Assert.Equal(true, Field(m, "AllowRemotePort"));
        Assert.Equal(true, Field(m, "AllowRemoteFirmware"));
    }

    /// <summary>Control: a setting the operator changed for the typed radio since
    /// typing stays as they set it.</summary>
    [Fact]
    public void Control_a_cascade_setting_changed_for_the_typed_radio_is_kept()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        object atTyping = Edit(e => e.AllowRemotePort = true);
        object screen = Edit(e => e.AllowRemotePort = false);   // unticked for B after typing
        object ownB = Edit(e => e.AllowRemotePort = true);
        Aligned(screen, atTyping, ownB);
        Assert.Equal(false, Field(screen, "AllowRemotePort"));
        Assert.Equal(false, Field(Merged(screen, atTyping, ownB), "AllowRemotePort"));
    }

    /// <summary>The class, not the list: every field of the edit record except the
    /// figures (settled box by box elsewhere) and the loaded name is judged by the
    /// rule, so a field added later cannot be copied from the loaded radio unnoticed.</summary>
    [Fact]
    public void Every_setting_on_the_record_follows_the_rule()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var exempt = new[] { "SixtyChannelText", "SixtySegmentText", "LoadedNickname", "NoPhysicalAccessTouched" };
        var fields = EditType.GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => !exempt.Contains(f.Name)).ToList();
        Assert.True(fields.Count >= 11, "the scan sees the record's fields");
        foreach (var f in fields)
        {
            object at = Edit(), own = Edit(), screen = Edit();
            object v1 = Sample(f.FieldType, 1), v2 = Sample(f.FieldType, 2);
            f.SetValue(at, v1); f.SetValue(screen, v1); f.SetValue(own, v2);
            Assert.True(Equals(v2, f.GetValue(Merged(screen, at, own))), f.Name + ": unchanged since typing, so the typed radio's own");
            f.SetValue(screen, v2); f.SetValue(own, v1);
            Assert.True(Equals(v2, f.GetValue(Merged(screen, at, own))), f.Name + ": changed since typing, so the operator's");
        }
    }

    // ------------------------------------------------------------------
    // Junk box batch 34 lane B, repair round 10, repair 5 (ruled by Noel 2026-12-17,
    // night question J3, "agreed with recommendation"): once the typing settles or the
    // picker closes, every control on the tab shows the typed radio's own settings.

    private static readonly MethodInfo Settle =
        typeof(SettingsDialog).GetMethod("TypedTargetSettled", BindingFlags.NonPublic | BindingFlags.Static)!;

    private static (object Shown, object Baseline) Settled(object screen, object atTyping, object own)
    {
        Assert.NotNull(Settle);
        object pair = Settle.Invoke(null, new[] { screen, atTyping, own })!;
        var t = pair.GetType();
        return (t.GetField("Item1")!.GetValue(pair)!, t.GetField("Item2")!.GetValue(pair)!);
    }

    /// <summary>A loaded: hole punch on port 4999, remote port allowed. B typed, its own:
    /// automatic, no port, nothing allowed. The operator chose Forward only after typing
    /// B. Settled, the tab shows B's port and B's remote-port box, and Forward only.</summary>
    [Fact]
    public void Settling_shows_the_typed_radios_own_settings_on_every_control_but_one_changed_for_it()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        object a = Edit(e => { e.Preference = RadioConnectionPreference.HolePunch; e.PunchPortText = "4999"; e.AllowRemotePort = true; e.NicknameText = "Shack"; e.LoadedNickname = "Shack"; });
        object screen = Edit(e => { e.Preference = RadioConnectionPreference.ForwardOnly; e.PunchPortText = "4999"; e.AllowRemotePort = true; e.NicknameText = "Shack"; e.LoadedNickname = "Shack"; });
        object b = Edit(e => { e.Preference = RadioConnectionPreference.Auto; e.PunchPortText = ""; e.AllowRemotePort = false; e.NicknameText = "Field"; e.LoadedNickname = "Field"; });
        var (shown, _) = Settled(screen, a, b);
        Assert.Equal(RadioConnectionPreference.ForwardOnly, Field(shown, "Preference"));
        Assert.Equal("", Field(shown, "PunchPortText"));
        Assert.Equal(false, Field(shown, "AllowRemotePort"));
        Assert.Equal("Field", Field(shown, "NicknameText"));
        Assert.Equal("Field", Field(shown, "LoadedNickname"));
    }

    /// <summary>Nothing is saved under the wrong radio: for every setting on the record, a
    /// stash taken after the settle (from what the screen then shows, against the moved
    /// baseline) is what it was without the settle, and an edit made after the settle is
    /// still the operator's choice for the typed radio.</summary>
    [Fact]
    public void A_stash_after_settling_takes_exactly_what_it_took_before_and_a_later_edit_is_the_operators()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var exempt = new[] { "SixtyChannelText", "SixtySegmentText", "LoadedNickname", "NoPhysicalAccessTouched" };
        var fields = EditType.GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => !exempt.Contains(f.Name)).ToList();
        Assert.True(fields.Count >= 11, "the scan sees the record's fields");
        foreach (var f in fields)
        {
            foreach (bool changedBeforeSettle in new[] { false, true })
            {
                object at = Edit(), own = Edit(), screen = Edit();
                object v1 = Sample(f.FieldType, 1), v2 = Sample(f.FieldType, 2);
                f.SetValue(at, v1); f.SetValue(own, v2);
                f.SetValue(screen, changedBeforeSettle ? v2 : v1);
                if (changedBeforeSettle) f.SetValue(own, v1);   // the operator's v2 against B's own v1
                object without = Merged(screen, at, own);
                var (shown, baseline) = Settled(screen, at, own);
                Assert.True(Equals(f.GetValue(without), f.GetValue(shown)), f.Name + ": the screen after the settle is what the stash takes");
                Assert.True(Equals(f.GetValue(without), f.GetValue(Merged(shown, baseline, own))),
                    f.Name + (changedBeforeSettle ? ": changed before the settle, still the operator's" : ": untouched, still the typed radio's own"));
                // A value neither shown nor the baseline's, the loaded radio's own first:
                // set for the typed radio after the settle, it is the operator's choice
                // and must not read as "unchanged since typing" (a two-valued setting
                // changed before the settle has none: going back is an undo, judged above).
                // The baseline after the settle is the typed radio's own, for a setting changed
                // before it as for an untouched one (repair round 11, repair 3: until then a
                // changed setting kept the loaded radio's value, and an edit back to it was lost).
                object? movedBaseline = f.GetValue(own);
                Assert.True(Equals(movedBaseline, f.GetValue(baseline)), f.Name + ": the baseline moves with the screen");
                object? later = new[] { f.GetValue(at) }.Concat(Enumerable.Range(1, 6).Select(n => Sample(f.FieldType, n)))
                    .FirstOrDefault(v => !Equals(v, f.GetValue(shown)) && !Equals(v, movedBaseline));
                if (later == null) continue;
                f.SetValue(shown, later);
                Assert.True(Equals(later, f.GetValue(Merged(shown, baseline, own))), f.Name + ": changed after the settle, so the operator's");
            }
        }
    }

    /// <summary>
    /// Repair round 11, repair 3, Codex's reproduction exactly: A loaded with fixed port
    /// 4999, B typed (its own port 1234), the port changed to 5678 before the settle.
    /// After the settle the operator sets the port to 4999, which happens to be A's: the
    /// next stash, and a second settle, keep 4999 for B. Until this round the baseline
    /// still held A's 4999, so the edit read as "unchanged since typing" and B got 1234.
    /// </summary>
    [Fact]
    public void A_later_edit_back_to_the_loaded_radios_value_is_the_operators_choice_for_the_typed_radio()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        object a = Edit(e => { e.PunchPortText = "4999"; });
        object b = Edit(e => { e.PunchPortText = "1234"; });
        object screen = Edit(e => { e.PunchPortText = "5678"; });
        var (shown, baseline) = Settled(screen, a, b);
        Assert.Equal("5678", Field(shown, "PunchPortText"));

        EditType.GetField("PunchPortText")!.SetValue(shown, "4999");
        Assert.Equal("4999", Field(Merged(shown, baseline, b), "PunchPortText"));
        var (again, _) = Settled(shown, baseline, b);
        Assert.Equal("4999", Field(again, "PunchPortText"));

        // Control: back to B's own after the settle is B's own either way.
        EditType.GetField("PunchPortText")!.SetValue(shown, "1234");
        Assert.Equal("1234", Field(Merged(shown, baseline, b), "PunchPortText"));
    }

    /// <summary>The same for every setting on the record: changed before the settle, then
    /// set after it to exactly the loaded radio's value, the stash and a second settle keep
    /// that value for the typed radio.</summary>
    [Fact]
    public void Every_setting_changed_before_the_settle_keeps_a_later_edit_back_to_the_loaded_radios_value()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var exempt = new[] { "SixtyChannelText", "SixtySegmentText", "LoadedNickname", "NoPhysicalAccessTouched" };
        var fields = EditType.GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => !exempt.Contains(f.Name)).ToList();
        Assert.True(fields.Count >= 11, "the scan sees the record's fields");
        foreach (var f in fields)
        {
            object v1 = Sample(f.FieldType, 1);
            object v2 = Enumerable.Range(2, 6).Select(n => Sample(f.FieldType, n)).First(v => !Equals(v, v1));
            object v3 = Enumerable.Range(2, 6).Select(n => Sample(f.FieldType, n)).FirstOrDefault(v => !Equals(v, v1) && !Equals(v, v2)) ?? v2;
            object at = Edit(), own = Edit(), screen = Edit();
            f.SetValue(at, v1); f.SetValue(own, v2); f.SetValue(screen, v3);   // changed for the typed radio before the settle
            var (shown, baseline) = Settled(screen, at, own);
            Assert.True(Equals(v3, f.GetValue(shown)), f.Name + ": changed before the settle, shown as the operator's");
            f.SetValue(shown, v1);                                            // ...then set to the loaded radio's value
            Assert.True(Equals(v1, f.GetValue(Merged(shown, baseline, own))), f.Name + ": the later edit is lost from the stash");
            Assert.True(Equals(v1, f.GetValue(Settled(shown, baseline, own).Shown)), f.Name + ": the later edit is lost at a second settle");
        }
    }

    /// <summary>The settle runs when the typing pauses, when the picker closes and when
    /// the focus leaves the picker, never on each keystroke (which would redraw the tab).</summary>
    [Fact]
    public void The_settle_runs_on_a_pause_a_closed_picker_or_the_focus_leaving_not_on_each_keystroke()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        string src = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!.FullName, "JJFlexWpf", "Dialogs", "SettingsDialog.PowerCaps.cs")).Replace("\r\n", "\n");
        Assert.Contains("_typedSerialPause.Tick += (_, _) => { _typedSerialPause.Stop(); ShowTypedTargetsOwnSettings(); };", src, StringComparison.Ordinal);
        Assert.Contains("RadioProfilePicker.DropDownClosed += (_, _) => ShowTypedTargetsOwnSettings();", src, StringComparison.Ordinal);
        Assert.Contains("if (e.NewValue is false) ShowTypedTargetsOwnSettings();", src, StringComparison.Ordinal);
        int handler = src.IndexOf("private void RadioProfilePickerText_Changed(", StringComparison.Ordinal);
        int end = src.IndexOf("internal static readonly System.TimeSpan TypedSerialPause", handler, StringComparison.Ordinal);
        Assert.True(handler > 0 && end > handler, "the picker's text handler was not found");
        string body = src.Substring(handler, end - handler);
        Assert.Contains("_typedSerialPause?.Start();", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowTypedTargetsOwnSettings()", body, StringComparison.Ordinal);
        Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(src, "ShowTypedTargetsOwnSettings\\(").Count);
    }

    private static object Sample(Type t, int n) =>
        t == typeof(string) ? "s" + n
        : t == typeof(bool) ? n == 2
        : t.IsEnum ? Enum.GetValues(t).GetValue(n % Enum.GetValues(t).Length)!
        : throw new InvalidOperationException("no sample for " + t);

    private sealed class EditSetter : System.Dynamic.DynamicObject
    {
        private readonly object _e;
        public EditSetter(object e) => _e = e;
        public override bool TrySetMember(System.Dynamic.SetMemberBinder binder, object? value)
        {
            EditType.GetField(binder.Name)!.SetValue(_e, value);
            return true;
        }
    }
}
