using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Linq;
using System.Xml.Serialization;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class KeyDefsPathCollection
{
    /// <summary>
    /// Tests that point <see cref="KeyConfigType_V1.PathName"/>, a process-wide
    /// static, at a file of their own. Run alone so no other test writes there.
    /// </summary>
    public const string Name = "KeyDefs.xml path";
}

/// <summary>
/// #1430, repair round 1: a key map saved before the one tuning model, carrying
/// rows under the retired scopes Classic and Modern, loads with every key the
/// operator chose, and a later ordinary save keeps them.
/// </summary>
/// <remarks>
/// Before the repair one such row made the whole file unreadable; the session
/// ran on the defaults and the next rebind wrote the defaults over every custom
/// key (the Codex check of 2026-12-18, reproduced here as the
/// <c>..._survives_a_later_save</c> cases). Everything runs through the real
/// <see cref="KeyCommands"/> load and save against a temporary file. No window
/// is built: each test asserts an MTA thread.
/// </remarks>
[Collection(KeyDefsPathCollection.Name)]
public sealed class OldKeyMapScopesTests : IDisposable
{
    private readonly string _dir;
    private readonly string _oldPath;

    public OldKeyMapScopesTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(TestSettingsRoot.Isolated, TestSettingsRoot.Failure);
        _dir = Path.Combine(Path.GetTempPath(), "jjf-oldkeymap-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _oldPath = KeyConfigType_V1.PathName;
        KeyConfigType_V1.PathName = Path.Combine(_dir, "KeyDefs.xml");
    }

    public void Dispose()
    {
        KeyConfigType_V1.PathName = _oldPath;
        try { Directory.Delete(_dir, true); } catch { }
    }

    /// <summary>
    /// A version 5 file shaped as the app writes it: every current command with
    /// its saved default, ShowFreq on F24 and SpeakContextHelp on F23 (both
    /// customised), plus the retired command 116 on its old Ctrl+Shift+M.
    /// </summary>
    private static XDocument CurrentShapedFile()
    {
        var keys = new KeyCommands(new KeyCommandContext(), setDefault: true);
        var rows = keys.CurrentKeys().Select(e =>
        {
            var d = keys.GetDefaultKey(e.KeyDef.Id);
            var key = e.KeyDef.Id == CommandValues.ShowFreq ? Keys.F24
                : e.KeyDef.Id == CommandValues.SpeakContextHelp ? Keys.F23
                : e.KeyDef.Key;
            return new KeyDefType(key, e.KeyDef.Id, e.KeyDef.Scope)
            {
                SavedDefaultKey = d?.Key ?? Keys.None,
            };
        }).ToList();
        rows.Add(new KeyDefType(Keys.M | Keys.Control | Keys.Shift, (CommandValues)116, KeyScope.Radio)
        {
            SavedDefaultKey = Keys.M | Keys.Control | Keys.Shift,
        });
        var data = new KeyConfigType_V1 { Items = rows.ToArray(), Version = 5 };
        var xs = new XmlSerializer(typeof(KeyConfigType_V1));
        using var sw = new StringWriter();
        xs.Serialize(sw, data);
        return XDocument.Parse(sw.ToString());
    }

    private static XElement Row(XDocument doc, CommandValues id) =>
        doc.Descendants("KeyDefType").Single(r => (int?)r.Element("i") == (int)id);

    private static void SetScope(XDocument doc, CommandValues id, string scope) =>
        Row(doc, id).Element("Scope")!.Value = scope;

    private static void SetKey(XDocument doc, CommandValues id, Keys key) =>
        Row(doc, id).Element("key")!.Value = ((int)key).ToString();

    private void Save(XDocument doc) => doc.Save(KeyConfigType_V1.PathName);

    private static KeyConfigType_V1 ReadBack()
    {
        using var f = File.OpenRead(KeyConfigType_V1.PathName);
        return (KeyConfigType_V1)new XmlSerializer(typeof(KeyConfigType_V1)).Deserialize(f)!;
    }

    private static Keys KeyOnDisk(KeyConfigType_V1 data, CommandValues id) =>
        data.Items!.Single(r => r.Id == id).Key;

    private readonly System.Collections.Generic.List<string> _trace = new();

    private KeyCommands Load(string? recordedMode = null) =>
        new KeyCommands(new KeyCommandContext
        {
            GetRetiredTuningMode = () => recordedMode,
            Trace = s => { lock (_trace) _trace.Add(s); },
        });

    [Theory]
    [InlineData("Classic")]
    [InlineData("Modern")]
    public void An_old_scope_row_keeps_every_custom_key(string oldScope)
    {
        var doc = CurrentShapedFile();
        SetScope(doc, CommandValues.ShowFreq, oldScope);
        Save(doc);

        var keys = Load();

        Assert.Equal(Keys.F24, keys.Lookup(CommandValues.ShowFreq)!.KeyDef.Key);
        Assert.Equal(KeyScope.Radio, keys.Lookup(CommandValues.ShowFreq)!.KeyDef.Scope);
        Assert.Equal(Keys.F23, keys.Lookup(CommandValues.SpeakContextHelp)!.KeyDef.Key);
        Assert.Null(keys.Lookup((CommandValues)116));
    }

    [Theory]
    [InlineData("Classic")]
    [InlineData("Modern")]
    [InlineData("Radio")]
    public void Every_custom_key_survives_a_later_save(string scope)
    {
        var doc = CurrentShapedFile();
        SetScope(doc, CommandValues.ShowFreq, scope);
        Save(doc);

        var keys = Load();
        Assert.True(keys.ApplyBinding(CommandValues.ToggleLoggingMode, Keys.F22, false));

        var onDisk = ReadBack();
        Assert.Equal(Keys.F24, KeyOnDisk(onDisk, CommandValues.ShowFreq));
        Assert.Equal(Keys.F23, KeyOnDisk(onDisk, CommandValues.SpeakContextHelp));
        Assert.Equal(Keys.F22, KeyOnDisk(onDisk, CommandValues.ToggleLoggingMode));
        Assert.Equal(KeyScope.Radio, onDisk.Items!.Single(r => r.Id == CommandValues.ShowFreq).Scope);
        Assert.DoesNotContain("Classic", File.ReadAllText(KeyConfigType_V1.PathName));
        Assert.DoesNotContain("Modern", File.ReadAllText(KeyConfigType_V1.PathName));
    }

    [Fact]
    public void A_load_that_needs_nothing_leaves_the_file_byte_for_byte()
    {
        var doc = CurrentShapedFile();
        Save(doc);
        byte[] before = File.ReadAllBytes(KeyConfigType_V1.PathName);
        var stamp = File.GetLastWriteTimeUtc(KeyConfigType_V1.PathName);

        var keys = Load();

        Assert.Equal(Keys.F24, keys.Lookup(CommandValues.ShowFreq)!.KeyDef.Key);
        Assert.True(before.SequenceEqual(File.ReadAllBytes(KeyConfigType_V1.PathName)),
            "The load rewrote the file. Trace:\n" + string.Join("\n", _trace));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(KeyConfigType_V1.PathName));
    }

    [Theory]
    [InlineData(null, CommandValues.ShowMemory)]      // nothing recorded: the Modern row
    [InlineData("Modern", CommandValues.ShowMemory)]
    [InlineData("Classic", CommandValues.ShowFreq)]
    public void One_key_the_old_modes_kept_apart_stays_with_one_command(string? recorded, CommandValues winner)
    {
        var doc = CurrentShapedFile();
        SetKey(doc, CommandValues.ShowFreq, Keys.F21);
        SetScope(doc, CommandValues.ShowFreq, "Classic");
        SetKey(doc, CommandValues.ShowMemory, Keys.F21);
        SetScope(doc, CommandValues.ShowMemory, "Modern");
        Save(doc);

        var keys = Load(recorded);

        var loser = winner == CommandValues.ShowFreq ? CommandValues.ShowMemory : CommandValues.ShowFreq;
        Assert.Equal(Keys.F21, keys.Lookup(winner)!.KeyDef.Key);
        Assert.NotEqual(Keys.F21, keys.Lookup(loser)!.KeyDef.Key);
        Assert.Equal(winner, keys.Lookup(Keys.F21)!.KeyDef.Id);
        // The custom key that took no part is untouched.
        Assert.Equal(Keys.F23, keys.Lookup(CommandValues.SpeakContextHelp)!.KeyDef.Key);
    }

    [Theory]
    [InlineData(null, Keys.F20)]       // the Modern row
    [InlineData("Classic", Keys.F19)]
    public void One_command_saved_under_both_old_modes_keeps_one_row(string? recorded, Keys expected)
    {
        var doc = CurrentShapedFile();
        var row = Row(doc, CommandValues.ShowFreq);
        row.Element("Scope")!.Value = "Classic";
        row.Element("key")!.Value = ((int)Keys.F19).ToString();
        var twin = new XElement(row);
        twin.Element("Scope")!.Value = "Modern";
        twin.Element("key")!.Value = ((int)Keys.F20).ToString();
        row.AddAfterSelf(twin);
        Save(doc);

        var keys = Load(recorded);

        Assert.Equal(expected, keys.Lookup(CommandValues.ShowFreq)!.KeyDef.Key);
        Keys other = expected == Keys.F19 ? Keys.F20 : Keys.F19;
        Assert.Null(keys.Lookup(other));
        Assert.Equal(Keys.F23, keys.Lookup(CommandValues.SpeakContextHelp)!.KeyDef.Key);
    }
    // ── Repair round 2, blocker 1 of the sweep recheck ──────────────────
    // A row that gives way goes back to its built-in key only when nothing
    // live beside it holds that key, and nothing puts it back later.

    /// <summary>
    /// Every command the table shows on a key is the one the dispatch map holds
    /// there, so what the Keys editor and the saved file say is what runs.
    /// </summary>
    private static void AssertTableAgreesWithDispatch(KeyCommands keys)
    {
        foreach (var e in keys.CurrentKeys())
        {
            if (e.KeyDef.Key == Keys.None) continue;
            Assert.True(keys.KeyDictionary.TryGetValue(e.KeyDef.Key, out var held)
                    && held.Any(h => h.KeyDef.Id == e.KeyDef.Id),
                e.KeyDef.Id + " is shown on " + e.KeyDef.Key + " but does not run from it.");
        }
    }

    private XDocument OldModesOnF21WithSetFreqOnF2(Keys showFreqKey = Keys.F21, bool setFreqOnF2 = true)
    {
        var doc = CurrentShapedFile();
        SetKey(doc, CommandValues.ShowFreq, showFreqKey);
        SetScope(doc, CommandValues.ShowFreq, "Classic");
        SetKey(doc, CommandValues.ShowMemory, showFreqKey);
        SetScope(doc, CommandValues.ShowMemory, "Modern");
        // ShowFreq's built-in key is F2. In both old modes F2 was free, since
        // ShowFreq sat on F21, so the operator gave it to SetFreq.
        if (setFreqOnF2) SetKey(doc, CommandValues.SetFreq, Keys.F2);
        return doc;
    }

    [Theory]
    [InlineData("Modern")]
    [InlineData(null)]
    public void A_loser_never_takes_a_key_the_operator_gave_another_command(string? recorded)
    {
        Save(OldModesOnF21WithSetFreqOnF2());

        var keys = Load(recorded);

        Assert.Equal(CommandValues.ShowMemory, keys.Lookup(Keys.F21)!.KeyDef.Id);
        Assert.Equal(CommandValues.SetFreq, keys.Lookup(Keys.F2)!.KeyDef.Id);
        Assert.Equal(Keys.None, keys.Lookup(CommandValues.ShowFreq)!.KeyDef.Key);
        Assert.Equal(Keys.F23, keys.Lookup(CommandValues.SpeakContextHelp)!.KeyDef.Key);
        AssertTableAgreesWithDispatch(keys);
    }

    [Fact]
    public void A_loser_left_with_no_key_stays_so_through_a_save_and_a_reload()
    {
        Save(OldModesOnF21WithSetFreqOnF2());

        var keys = Load("Modern");
        Assert.True(keys.ApplyBinding(CommandValues.ToggleLoggingMode, Keys.F22, false));

        var onDisk = ReadBack();
        Assert.Equal(Keys.F2, KeyOnDisk(onDisk, CommandValues.SetFreq));
        Assert.Equal(Keys.None, KeyOnDisk(onDisk, CommandValues.ShowFreq));
        Assert.Equal(Keys.F21, KeyOnDisk(onDisk, CommandValues.ShowMemory));
        Assert.Single(onDisk.Items!, r => r.Key == Keys.F2);

        _trace.Clear();
        var again = Load();
        Assert.Equal(CommandValues.SetFreq, again.Lookup(Keys.F2)!.KeyDef.Id);
        Assert.Equal(Keys.None, again.Lookup(CommandValues.ShowFreq)!.KeyDef.Key);
        Assert.Equal(CommandValues.ShowMemory, again.Lookup(Keys.F21)!.KeyDef.Id);
        Assert.Contains(_trace, t => t.Contains("ShowFreq") && t.Contains("held by SetFreq"));
        AssertTableAgreesWithDispatch(again);
    }

    [Fact]
    public void A_loser_never_shadows_a_Global_key_the_operator_chose()
    {
        // A Global row is live beside a Radio row. Were ShowFreq (Radio) put
        // back on F2, the Radio row would win F2 over the operator's Global key.
        var doc = OldModesOnF21WithSetFreqOnF2();
        SetKey(doc, CommandValues.SetFreq, Keys.F | Keys.Control);
        SetKey(doc, CommandValues.SpeakContextHelp, Keys.F2);
        Save(doc);

        var keys = Load("Modern");

        Assert.Equal(CommandValues.SpeakContextHelp, keys.Lookup(Keys.F2)!.KeyDef.Id);
        Assert.Equal(Keys.None, keys.Lookup(CommandValues.ShowFreq)!.KeyDef.Key);
        AssertTableAgreesWithDispatch(keys);

        Assert.True(keys.ApplyBinding(CommandValues.ToggleLoggingMode, Keys.F22, false));
        var again = Load();
        Assert.Equal(CommandValues.SpeakContextHelp, again.Lookup(Keys.F2)!.KeyDef.Id);
        Assert.Equal(Keys.None, again.Lookup(CommandValues.ShowFreq)!.KeyDef.Key);
        AssertTableAgreesWithDispatch(again);
    }

    [Fact]
    public void A_loser_whose_built_in_key_is_the_winners_stays_unbound()
    {
        // Both old rows on F2, ShowFreq's own built-in key. SetFreq (Modern)
        // keeps it; the guard that restores an empty row's default must not
        // give it back to ShowFreq, which comes first in the file.
        var doc = CurrentShapedFile();
        SetKey(doc, CommandValues.ShowFreq, Keys.F2);
        SetScope(doc, CommandValues.ShowFreq, "Classic");
        SetKey(doc, CommandValues.SetFreq, Keys.F2);
        SetScope(doc, CommandValues.SetFreq, "Modern");
        Save(doc);

        var keys = Load("Modern");

        Assert.Equal(CommandValues.SetFreq, keys.Lookup(Keys.F2)!.KeyDef.Id);
        Assert.Equal(Keys.None, keys.Lookup(CommandValues.ShowFreq)!.KeyDef.Key);
        AssertTableAgreesWithDispatch(keys);
    }

    [Fact]
    public void A_settled_key_the_untracked_default_rule_strips_is_never_left_dead()
    {
        // The winner here, ShowMemory, has no built-in key, and SmartMergeDefaults
        // already clears such a command from another command's built-in key on
        // every load (main does the same). Which command ends on F2 is that
        // older rule's, filed for the register; this pins only that F2 is not
        // left running nothing and that what the table shows is what runs.
        Save(OldModesOnF21WithSetFreqOnF2(showFreqKey: Keys.F2, setFreqOnF2: false));

        var keys = Load("Modern");

        Assert.NotNull(keys.Lookup(Keys.F2));
        AssertTableAgreesWithDispatch(keys);
        var again = Load();
        Assert.NotNull(again.Lookup(Keys.F2));
        AssertTableAgreesWithDispatch(again);
    }

    [Fact]
    public void A_built_in_key_free_again_is_still_given_back()
    {
        // Positive control for the guard: an empty row whose built-in key
        // nobody holds gets it back, exactly as before.
        var doc = CurrentShapedFile();
        SetKey(doc, CommandValues.SetFreq, Keys.None);
        Save(doc);

        var keys = Load();

        Assert.Equal(Keys.F | Keys.Control, keys.Lookup(CommandValues.SetFreq)!.KeyDef.Key);
        Assert.Equal(CommandValues.SetFreq, keys.Lookup(Keys.F | Keys.Control)!.KeyDef.Id);
    }

    [Fact]
    public void A_key_taken_in_the_Keys_editor_stays_taken_after_a_restart()
    {
        // The same guard, reached without any old row: taking ShowFreq's F2
        // for SetFreq leaves ShowFreq with no key, and a restart keeps it so.
        var doc = CurrentShapedFile();
        SetKey(doc, CommandValues.ShowFreq, Keys.F2);
        Save(doc);
        var keys = Load();
        Assert.Equal(CommandValues.ShowFreq, keys.Lookup(Keys.F2)!.KeyDef.Id);
        Assert.True(keys.ApplyBinding(CommandValues.SetFreq, Keys.F2, stealConflicts: true));
        Assert.Equal(Keys.None, keys.Lookup(CommandValues.ShowFreq)!.KeyDef.Key);

        var again = Load();

        Assert.Equal(CommandValues.SetFreq, again.Lookup(Keys.F2)!.KeyDef.Id);
        Assert.Equal(Keys.None, again.Lookup(CommandValues.ShowFreq)!.KeyDef.Key);
        AssertTableAgreesWithDispatch(again);
    }
    // ── Repair round 2, blocker 2 of the sweep recheck ──────────────────
    // The choice rests on the retired tuning mode in the default operator's
    // file, which the next ordinary operator save drops. A load that settles
    // writes the map once, so the choice outlives that evidence.

    private XDocument OldModesSharingF21()
    {
        var doc = CurrentShapedFile();
        SetKey(doc, CommandValues.ShowFreq, Keys.F21);
        SetScope(doc, CommandValues.ShowFreq, "Classic");
        SetKey(doc, CommandValues.ShowMemory, Keys.F21);
        SetScope(doc, CommandValues.ShowMemory, "Modern");
        return doc;
    }

    private int WritesInTrace() { lock (_trace) return _trace.Count(t => t == "KeyCommands write"); }

    [Fact]
    public void A_settlement_keeps_its_command_after_the_recorded_mode_is_gone()
    {
        Save(OldModesSharingF21());

        var first = Load("Classic");
        Assert.Equal(CommandValues.ShowFreq, first.Lookup(Keys.F21)!.KeyDef.Id);

        // An ordinary operator save has since dropped UIModeSetting: nothing
        // is recorded any more, which on its own would choose Modern.
        var second = Load(null);

        Assert.Equal(CommandValues.ShowFreq, second.Lookup(Keys.F21)!.KeyDef.Id);
        Assert.NotEqual(Keys.F21, second.Lookup(CommandValues.ShowMemory)!.KeyDef.Key);
        Assert.Equal(Keys.F23, second.Lookup(CommandValues.SpeakContextHelp)!.KeyDef.Key);
        AssertTableAgreesWithDispatch(second);
    }

    [Fact]
    public void A_load_that_settles_writes_the_map_once_under_current_scopes()
    {
        Save(OldModesSharingF21());

        Load("Classic");

        Assert.Equal(1, WritesInTrace());
        string xml = File.ReadAllText(KeyConfigType_V1.PathName);
        Assert.DoesNotContain("Classic", xml);
        Assert.DoesNotContain("Modern", xml);
        var onDisk = ReadBack();
        Assert.Equal(Keys.F21, KeyOnDisk(onDisk, CommandValues.ShowFreq));
        Assert.NotEqual(Keys.F21, KeyOnDisk(onDisk, CommandValues.ShowMemory));
        Assert.Equal(Keys.F23, KeyOnDisk(onDisk, CommandValues.SpeakContextHelp));

        // The settled file is now an ordinary one: the next load leaves it be.
        byte[] before = File.ReadAllBytes(KeyConfigType_V1.PathName);
        _trace.Clear();
        Load(null);
        Assert.Equal(0, WritesInTrace());
        Assert.True(before.SequenceEqual(File.ReadAllBytes(KeyConfigType_V1.PathName)));
    }

    [Fact]
    public void A_load_that_settles_and_already_wrote_does_not_write_again()
    {
        // An empty row with a free built-in key is restored and written by
        // the load already; that write carries the settled rows too.
        var doc = OldModesSharingF21();
        SetKey(doc, CommandValues.ToggleLoggingMode, Keys.None);
        Save(doc);

        var keys = Load("Classic");

        Assert.Equal(1, WritesInTrace());
        Assert.Equal(CommandValues.ShowFreq, keys.Lookup(Keys.F21)!.KeyDef.Id);
        Assert.DoesNotContain("Classic", File.ReadAllText(KeyConfigType_V1.PathName));
        Assert.Equal(CommandValues.ShowFreq, Load(null).Lookup(Keys.F21)!.KeyDef.Id);
    }

    [Fact]
    public void Old_rows_that_never_met_are_read_and_the_file_is_left_alone()
    {
        // Control: retired rows with no collision involve no choice, so the
        // load is read-only, as round 1 left it.
        var doc = CurrentShapedFile();
        SetScope(doc, CommandValues.ShowFreq, "Classic");
        SetScope(doc, CommandValues.SpeakContextHelp, "Modern");
        Save(doc);
        byte[] before = File.ReadAllBytes(KeyConfigType_V1.PathName);

        var keys = Load("Classic");

        Assert.Equal(Keys.F24, keys.Lookup(CommandValues.ShowFreq)!.KeyDef.Key);
        Assert.Equal(0, WritesInTrace());
        Assert.True(before.SequenceEqual(File.ReadAllBytes(KeyConfigType_V1.PathName)));
    }
}
