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
}
