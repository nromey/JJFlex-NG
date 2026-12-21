using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using JJFlexWpf.Dialogs;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// The Command Finder finds a row when every word of the search is somewhere
/// in it, each word in any field, rather than only when the whole search is
/// one piece of one field: "go home" found nothing although "go" found the row
/// whose keywords are "go" and "home". Rows holding the whole search as typed
/// are listed first. A one-word search is matched and ordered as before.
/// </summary>
/// <remarks>
/// <b>Windowless.</b> MTA thread; the matcher and the ordering are called as
/// static methods, and the real key table is built from a default-only
/// <see cref="KeyCommands"/> with an empty context, as
/// <see cref="CommandFinderDigitalRowsTests"/> does. No dialog is constructed.
/// </remarks>
public sealed class CommandFinderWordsTests
{
    private const BindingFlags Statics = BindingFlags.Static | BindingFlags.NonPublic;

    private static void AssertTheDeskIsSafe()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
    }

    private static bool Matches(CommandFinderItem item, string query)
    {
        var m = typeof(CommandFinderDialog).GetMethod("MatchesQuery", Statics);
        Assert.NotNull(m);
        return (bool)m!.Invoke(null, new object[] { item, query })!;
    }

    private static List<CommandFinderItem> Ordered(List<CommandFinderItem> rows, string query)
    {
        var m = typeof(CommandFinderDialog).GetMethod("PhraseMatchesFirst", Statics);
        Assert.NotNull(m);
        return (List<CommandFinderItem>)m!.Invoke(null, new object[] { rows, query })!;
    }

    /// <summary>The row the harness bench searched for, as it was built there.</summary>
    private static CommandFinderItem GoHome() => new()
    {
        Description = "Go to Home's Frequency field, as F2 does",
        Group = "Navigation",
        Keywords = new[] { "home", "go", "jump", "frequency", "field", "f2", "back", "return", "leader" },
    };

    [Theory]
    [InlineData("go home")]
    [InlineData("home go")]
    [InlineData("Go  Home")]
    [InlineData("frequency f2")]
    [InlineData("go home's")]   // "home's" is in the description, "go" in the keywords
    public void Every_word_found_somewhere_in_the_row_finds_it(string query)
    {
        AssertTheDeskIsSafe();
        Assert.True(Matches(GoHome(), query), "\"" + query + "\" did not find the row");
    }

    [Theory]
    [InlineData("go")]
    [InlineData("f2")]
    [InlineData("home")]
    [InlineData("frequency field")]   // the whole phrase, inside the description
    public void A_search_that_found_the_row_before_still_finds_it(string query)
    {
        AssertTheDeskIsSafe();
        Assert.True(Matches(GoHome(), query), "\"" + query + "\" no longer finds the row");
    }

    [Theory]
    [InlineData("go transmit")]
    [InlineData("amplitude")]
    [InlineData("home amplitude")]
    public void A_word_the_row_does_not_carry_still_keeps_it_out(string query)
    {
        AssertTheDeskIsSafe();
        Assert.False(Matches(GoHome(), query), "\"" + query + "\" found a row missing one of its words");
    }

    [Fact]
    public void A_real_row_is_found_by_two_of_its_keywords()
    {
        AssertTheDeskIsSafe();
        var commands = new KeyCommands(new KeyCommandContext(), setDefault: true);
        var kt = commands.CurrentKeys().Single(k => k.KeyDef.Id == CommandValues.BandJump40);
        var row = new CommandFinderItem
        {
            Description = kt.HelpText,
            Scope = kt.Scope.ToString(),
            Group = kt.Group.ToString(),
            MenuText = kt.MenuText,
            Keywords = kt.Keywords,
            Tag = kt.KeyDef.Id,
        };
        Assert.True(Matches(row, "jump 40"), "the 40 meter row is not found by \"jump 40\"");
        Assert.False(Matches(row, "jump 80"), "control: the 40 meter row was found by a word it does not carry");
    }

    /// <summary>
    /// The harness bench's own search (FAIL 3 at <c>c46ab06fd</c>), against the
    /// REAL row now that the tuning build and #1469 are on one tree: the JJ key's
    /// Home chord as <see cref="KeyInventory.CommandFinderItems"/> builds it, which
    /// is the list <c>ApplicationEvents.vb</c> adds to the finder (pinned below).
    /// The other tests here use a hand-built copy of the row, because the row did
    /// not exist on main when #1469 was built.
    /// </summary>
    [Theory]
    [InlineData("go home")]
    [InlineData("home go")]
    [InlineData("GO HOME")]
    public void Go_home_finds_the_JJ_key_Home_row_in_the_finder_s_own_list(string query)
    {
        AssertTheDeskIsSafe();
        var all = KeyInventory.CommandFinderItems();
        var row = all.Single(r => r.Description.StartsWith("Go to Home's Frequency field", StringComparison.Ordinal));
        Assert.Equal("Radio", row.Scope);   // shown in Radio mode without "show all"

        var found = Ordered(all.Where(r => Matches(r, query)).ToList(), query);
        Assert.Contains(row, found);
        // Control: the matcher is not answering yes to everything.
        Assert.True(found.Count < all.Count, "\"" + query + "\" matched every row");
    }

    [Fact]
    public void The_finder_s_list_includes_the_inventory_rows()
    {
        AssertTheDeskIsSafe();
        string vb = File.ReadAllText(Path.Combine(Repo(), "ApplicationEvents.vb"));
        int at = vb.IndexOf("GetCommandFinderItemsCallback = Function()", StringComparison.Ordinal);
        Assert.True(at > 0, "the Command Finder's row builder has moved");
        int end = vb.IndexOf("End Function", at, StringComparison.Ordinal);
        Assert.True(end > at);
        Assert.Contains("result.AddRange(JJFlexWpf.KeyInventory.CommandFinderItems())", vb.Substring(at, end - at));
    }

    [Fact]
    public void Rows_holding_the_whole_search_come_first_and_the_rest_keep_their_order()
    {
        AssertTheDeskIsSafe();
        var wordsOnlyA = new CommandFinderItem { Description = "A", Keywords = new[] { "go", "home" } };
        var phrase = new CommandFinderItem { Description = "Go home now" };
        var wordsOnlyB = new CommandFinderItem { Description = "B", Keywords = new[] { "home", "go" } };
        var ordered = Ordered(new List<CommandFinderItem> { wordsOnlyA, phrase, wordsOnlyB }, "go home");
        Assert.Equal(new[] { phrase, wordsOnlyA, wordsOnlyB }, ordered);
    }

    [Fact]
    public void A_one_word_search_keeps_the_order_it_had()
    {
        AssertTheDeskIsSafe();
        var a = new CommandFinderItem { Description = "A", Keywords = new[] { "go" } };
        var b = new CommandFinderItem { Description = "go first" };
        var rows = new List<CommandFinderItem> { a, b };
        Assert.Equal(new[] { a, b }, Ordered(rows, "go"));
    }

    [Fact]
    public void The_list_shown_is_the_ordered_list()
    {
        AssertTheDeskIsSafe();
        string src = File.ReadAllText(Path.Combine(Repo(), "JJFlexWpf", "Dialogs", "CommandFinderDialog.xaml.cs"));
        int at = src.IndexOf("private void FilterResults(string query)", StringComparison.Ordinal);
        Assert.True(at > 0, "FilterResults has moved");
        string body = src.Substring(at, src.IndexOf("ResultsListView.ItemsSource = filtered;", at, StringComparison.Ordinal) - at);
        Assert.Contains("filtered = PhraseMatchesFirst(filtered, query);", body);
    }

    private static string Repo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "JJFlexRadio.sln"))) d = d.Parent;
        Assert.NotNull(d);
        return d!.FullName;
    }
}
