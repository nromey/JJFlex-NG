using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Serialization;
using Radios;
using Xunit;

namespace Radios.Tests;

/// <summary>
/// #1430, repair round 1: the persistence boundary for the retired tuning-mode
/// scopes. The end-to-end load and later save run through the real key map in
/// <c>JJFlexWpf.Tests/OldKeyMapScopesTests</c>; these pin the reader and the
/// settling rules on their own.
/// </summary>
public class RetiredKeyScopesTests
{
    private static KeyConfigType_V1 Deserialize(string xml) =>
        (KeyConfigType_V1)new XmlSerializer(typeof(KeyConfigType_V1)).Deserialize(new StringReader(xml))!;

    private static string Serialize(KeyConfigType_V1 data)
    {
        using var sw = new StringWriter();
        new XmlSerializer(typeof(KeyConfigType_V1)).Serialize(sw, data);
        return sw.ToString();
    }

    private static string FileWith(params (int id, int key, string scope)[] rows) =>
        "<?xml version=\"1.0\" encoding=\"utf-16\"?><KeyConfigType_V1><Items>"
        + string.Concat(rows.Select(r =>
            $"<KeyDefType><key>{r.key}</key><i>{r.id}</i><Scope>{r.scope}</Scope><defaultKey>0</defaultKey></KeyDefType>"))
        + "</Items><Version>5</Version></KeyConfigType_V1>";

    [Theory]
    [InlineData("Classic")]
    [InlineData("Modern")]
    public void Each_retired_name_reads_as_Radio_and_remembers_itself(string name)
    {
        var data = Deserialize(FileWith((1, (int)Keys.F24, name), (96, (int)Keys.F23, "Global")));

        Assert.Equal(KeyScope.Radio, data.Items![0].Scope);
        Assert.Equal(name, data.Items[0].RetiredScopeName);
        Assert.Equal(KeyScope.Global, data.Items[1].Scope);
        Assert.Null(data.Items[1].RetiredScopeName);
        Assert.Equal(Keys.F24, data.Items[0].Key);
    }

    [Fact]
    public void Current_names_read_and_write_exactly_as_the_enum_field_did()
    {
        foreach (KeyScope s in Enum.GetValues(typeof(KeyScope)))
        {
            var data = Deserialize(FileWith((1, (int)Keys.F2, s.ToString())));
            Assert.Equal(s, data.Items![0].Scope);
            Assert.Null(data.Items[0].RetiredScopeName);
            Assert.Contains("<Scope>" + s + "</Scope>", Serialize(data));
        }
    }

    [Fact]
    public void A_retired_row_is_written_back_as_Radio()
    {
        var data = Deserialize(FileWith((1, (int)Keys.F24, "Classic")));
        string xml = Serialize(data);
        Assert.Contains("<Scope>Radio</Scope>", xml);
        Assert.DoesNotContain("Classic", xml);
    }

    [Fact]
    public void Any_other_unknown_name_still_fails_the_read()
    {
        Assert.ThrowsAny<InvalidOperationException>(() => Deserialize(FileWith((1, (int)Keys.F2, "Banana"))));
    }

    private static KeyDefType RowOf(int id, Keys key, string? retired) =>
        new(key, (CommandValues)id, KeyScope.Radio) { RetiredScopeName = retired };

    // The key map's own rule (KeyCommands.ScopesCollide): one scope beside
    // itself, and Global beside everything.
    private static bool LiveTogether(KeyDefType a, KeyDefType b) =>
        a.Scope == b.Scope || a.Scope == KeyScope.Global || b.Scope == KeyScope.Global;

    private static KeyDefType[] Settle(KeyDefType[] rows, string? recorded, List<string>? trace = null) =>
        RetiredKeyScopes.Settle(rows, () => recorded, id => (int)id != 116,
            id => (int)id == 2 ? Keys.F5 : Keys.None, LiveTogether, s => trace?.Add(s), out _);

    [Fact]
    public void A_map_with_no_retired_row_is_returned_untouched_and_never_asks_the_operator_file()
    {
        var rows = new[] { RowOf(1, Keys.F21, null), RowOf(2, Keys.F21, null) };
        bool asked = false;
        var settled = RetiredKeyScopes.Settle(rows, () => { asked = true; return null; },
            _ => true, _ => Keys.None, LiveTogether, _ => { }, out bool settledAny);
        Assert.Same(rows, settled);
        Assert.False(asked);
        Assert.False(settledAny);
    }

    [Theory]
    [InlineData(null, 2)]        // nothing recorded: Modern
    [InlineData("Modern", 2)]
    [InlineData("Classic", 1)]
    public void A_shared_key_stays_with_the_preferred_mode_and_the_other_goes_home(string? recorded, int winner)
    {
        var trace = new List<string>();
        var rows = new[] { RowOf(1, Keys.F21, "Classic"), RowOf(2, Keys.F21, "Modern"), RowOf(3, Keys.F23, null) };

        var settled = Settle(rows, recorded, trace);

        Assert.Equal(3, settled.Length);
        Assert.Equal(Keys.F21, settled.Single(r => (int)r.Id == winner).Key);
        int loser = winner == 1 ? 2 : 1;
        Assert.Equal(loser == 2 ? Keys.F5 : Keys.None, settled.Single(r => (int)r.Id == loser).Key);
        Assert.Equal(Keys.F23, settled.Single(r => (int)r.Id == 3).Key);
        Assert.Contains(trace, t => t.Contains("F21") && t.Contains("Classic") && t.Contains("Modern"));
    }

    [Fact]
    public void A_Radio_row_and_an_old_row_already_collided_and_are_not_settled_here()
    {
        // Radio was live in both old modes, so this pair was a conflict before
        // the sweep too; settling it would invent a decision.
        var rows = new[] { RowOf(1, Keys.F21, "Classic"), RowOf(2, Keys.F21, null) };
        var settled = Settle(rows, null);
        Assert.All(settled, r => Assert.Equal(Keys.F21, r.Key));
    }

    [Theory]
    [InlineData(null, Keys.F20)]
    [InlineData("Classic", Keys.F19)]
    public void One_command_named_twice_keeps_one_row(string? recorded, Keys kept)
    {
        var trace = new List<string>();
        var rows = new[] { RowOf(1, Keys.F19, "Classic"), RowOf(1, Keys.F20, "Modern"), RowOf(3, Keys.F23, null) };

        var settled = Settle(rows, recorded, trace);

        Assert.Equal(2, settled.Length);
        Assert.Equal(kept, settled.Single(r => (int)r.Id == 1).Key);
        Assert.Contains(trace, t => t.Contains("saved twice") && t.Contains("F19") && t.Contains("F20"));
    }

    [Theory]
    [InlineData(1, Keys.F21, 2, Keys.F21, true)]    // one key, two commands
    [InlineData(1, Keys.F19, 1, Keys.F20, true)]    // one command, two rows
    [InlineData(1, Keys.F19, 2, Keys.F20, false)]   // old rows that never met
    public void Settling_says_whether_a_choice_was_made(int idA, Keys keyA, int idB, Keys keyB, bool chose)
    {
        var rows = new[] { RowOf(idA, keyA, "Classic"), RowOf(idB, keyB, "Modern") };

        RetiredKeyScopes.Settle(rows, () => null, _ => true, _ => Keys.None, LiveTogether, _ => { },
            out bool settledAny);

        Assert.Equal(chose, settledAny);
    }

    [Fact]
    public void A_retired_command_takes_no_part()
    {
        var rows = new[] { RowOf(116, Keys.F21, "Classic"), RowOf(2, Keys.F21, "Modern") };
        var settled = Settle(rows, "Classic");
        Assert.Equal(Keys.F21, settled.Single(r => (int)r.Id == 2).Key);
    }

    // Repair round 2 (the sweep recheck's blocker 1): the row that gives way
    // goes home only to a key nobody live beside it already holds.

    [Theory]
    [InlineData(KeyScope.Radio)]
    [InlineData(KeyScope.Global)]
    public void A_loser_whose_built_in_key_is_held_is_left_with_no_key(KeyScope holderScope)
    {
        var trace = new List<string>();
        // Command 2 loses F21 (Classic recorded) and its built-in key is F5,
        // which the operator gave to command 3.
        var rows = new[]
        {
            RowOf(1, Keys.F21, "Classic"), RowOf(2, Keys.F21, "Modern"),
            new KeyDefType(Keys.F5, (CommandValues)3, holderScope),
        };

        var settled = Settle(rows, "Classic", trace);

        Assert.Equal(Keys.F21, settled.Single(r => (int)r.Id == 1).Key);
        Assert.Equal(Keys.None, settled.Single(r => (int)r.Id == 2).Key);
        Assert.Equal(Keys.F5, settled.Single(r => (int)r.Id == 3).Key);
        Assert.Contains(trace, t => t.Contains("F5") && t.Contains("already") && t.Contains("no key")
            && t.Contains("(" + holderScope + ")"));
    }

    [Fact]
    public void A_loser_goes_home_beside_a_row_that_is_never_live_with_it()
    {
        // Logging rows are never live beside Radio rows, so F5 is free for it.
        var rows = new[]
        {
            RowOf(1, Keys.F21, "Classic"), RowOf(2, Keys.F21, "Modern"),
            new KeyDefType(Keys.F5, (CommandValues)3, KeyScope.Logging),
        };

        var settled = Settle(rows, "Classic");

        Assert.Equal(Keys.F5, settled.Single(r => (int)r.Id == 2).Key);
        Assert.Equal(Keys.F5, settled.Single(r => (int)r.Id == 3).Key);
    }

    [Fact]
    public void A_retired_command_on_the_built_in_key_holds_nothing()
    {
        // 116 no longer exists, so its old row does not keep the loser out.
        var rows = new[]
        {
            RowOf(1, Keys.F21, "Classic"), RowOf(2, Keys.F21, "Modern"),
            new KeyDefType(Keys.F5, (CommandValues)116, KeyScope.Radio),
        };

        var settled = Settle(rows, "Classic");

        Assert.Equal(Keys.F5, settled.Single(r => (int)r.Id == 2).Key);
    }

    private static string OperatorFile(bool isDefault, string? uiMode) =>
        "<?xml version=\"1.0\"?><personal_v1><fileName>a.xml</fileName><DefaultFlag>"
        + (isDefault ? "true" : "false") + "</DefaultFlag>"
        + (uiMode == null ? "" : "<UIModeSetting>" + uiMode + "</UIModeSetting>")
        + "<callSign>X</callSign></personal_v1>";

    [Theory]
    [InlineData("0", "Classic")]
    [InlineData("1", "Modern")]
    [InlineData("2", null)]
    [InlineData(null, null)]
    public void The_operator_file_names_its_last_tuning_mode(string? setting, string? expected)
    {
        Assert.Equal(expected, RetiredKeyScopes.ModeRecordedIn(OperatorFile(true, setting)));
    }

    [Fact]
    public void The_default_operator_file_is_the_one_read_and_disagreement_says_nothing()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jjf-retiredscope-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.xml"), OperatorFile(false, "1"));
            File.WriteAllText(Path.Combine(dir, "b.xml"), OperatorFile(true, "0"));
            File.WriteAllText(Path.Combine(dir, "c.xml"), "not xml at all");
            Assert.Equal("Classic", RetiredKeyScopes.ModeRecordedByDefaultOperator(dir));

            File.WriteAllText(Path.Combine(dir, "d.xml"), OperatorFile(true, "1"));
            Assert.Null(RetiredKeyScopes.ModeRecordedByDefaultOperator(dir));

            Assert.Null(RetiredKeyScopes.ModeRecordedByDefaultOperator(Path.Combine(dir, "missing")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
