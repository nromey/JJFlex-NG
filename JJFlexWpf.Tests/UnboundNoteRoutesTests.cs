using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Every menu route an unbound command's note names exists in the menus
/// NativeMenuBar builds. The notes go out verbatim in the key list the
/// operator exports, and five of them named routes that had moved: "Radio
/// menu, ATU Memories" (it is under Slice, Antenna), "Radio menu, Audio,
/// Audio Devices" (the Audio menu), "the Operations menu" (there is none),
/// PC audio "on the Radio menu under Audio", and "the Radio menu's TX Filter
/// submenu" (it is under Radio, Transmit).
/// </summary>
/// <remarks>
/// <para>
/// <b>How a route is read.</b> A note names a route as "Slice menu, Antenna,
/// ATU Memories": a top-level menu, then each item in turn, separated by
/// commas, ending at a full stop, a semicolon or a bracket. Any other
/// "X menu" in a note must at least name a top-level menu.
/// </para>
/// <para>
/// <b>How the menus are read.</b> From the source of NativeMenuBar, without
/// building a menu (no window, no menu handle): the top-level popups each bar
/// builder adds, and under each one the items added to it, the submenus it
/// opens and the <c>Build...Items</c> methods it calls, followed into their
/// bodies. The Audio menu's rows are data (<see cref="AudioMenuLayout"/>) and
/// are read from there. The menus are read whole, whatever the connection
/// state, because a note names where a command lives, not whether it is
/// greyed today.
/// </para>
/// </remarks>
public sealed class UnboundNoteRoutesTests
{
    private static void AssertWindowless() => NoiseReductionPerChannelTests.AssertWindowless();

    // ---- the menus, from the source ----

    private sealed class MenuModel
    {
        private readonly string _src;
        private readonly Dictionary<string, (string Param, string Body)> _builders = new(StringComparer.Ordinal);
        public readonly Dictionary<string, List<(string Body, string Var)>> Top = new(StringComparer.OrdinalIgnoreCase);

        public MenuModel(string src)
        {
            _src = WithoutComments(src.Replace("\r\n", "\n"));
            foreach (Match m in Regex.Matches(_src, @"private (?:void|IntPtr) (Build\w+)\((?:IntPtr (\w+))?[^)]*\)"))
                _builders[m.Groups[1].Value] = (m.Groups[2].Value, BodyAfter(m.Index + m.Length));
            foreach (var (_, body) in _builders.Values)
                foreach (Match m in Regex.Matches(body, @"var (\w+) = AddPopup\(\s*\w+\s*,\s*(""(?:[^""\\]|\\.)*""|\w+)\s*\)"))
                {
                    string label = m.Groups[2].Value.StartsWith('"')
                        ? m.Groups[2].Value.Trim('"')
                        : LabelOfVariable(body, m.Groups[2].Value);
                    string name = Clean(label);
                    if (!Top.TryGetValue(name, out var scopes)) Top[name] = scopes = new();
                    scopes.Add((body, m.Groups[1].Value));
                }
        }

        /// <summary>The source with every comment removed and every string and character literal kept.</summary>
        private static string WithoutComments(string src)
        {
            var sb = new StringBuilder(src.Length);
            for (int i = 0; i < src.Length; i++)
            {
                char c = src[i];
                char next = i + 1 < src.Length ? src[i + 1] : '\0';
                if (c == '/' && next == '/')
                {
                    int end = src.IndexOf('\n', i);
                    i = end < 0 ? src.Length : end;
                    sb.Append('\n');
                    continue;
                }
                if (c == '/' && next == '*') { i = src.IndexOf("*/", i + 2, StringComparison.Ordinal) + 1; continue; }
                if (c == '"' || c == '\'')
                {
                    int start = i;
                    for (i++; i < src.Length && src[i] != c; i++)
                    {
                        if (src[i] == '\\') i++;
                    }
                    sb.Append(src, start, i - start + 1);
                    continue;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>A label held in a local, such as the Slice menu's "&amp;Slice" with its occupancy: its plain literal.</summary>
        private static string LabelOfVariable(string body, string id)
        {
            var m = Regex.Match(body, @"string " + Regex.Escape(id) + @"\s*=[^;]*?""([^""{}]+)""\s*;");
            return m.Success ? m.Groups[1].Value : id;
        }

        /// <summary>The body of the method whose signature ends at <paramref name="at"/>, braces in strings skipped.</summary>
        private string BodyAfter(int at)
        {
            int open = _src.IndexOf('{', at);
            int depth = 0;
            for (int i = open; i < _src.Length; i++)
            {
                char c = _src[i];
                if (c == '"')
                {
                    for (i++; i < _src.Length && _src[i] != '"'; i++)
                    {
                        if (_src[i] == '\\') i++;
                    }
                    continue;
                }
                if (c == '\'')
                {
                    for (i++; i < _src.Length && _src[i] != '\''; i++)
                    {
                        if (_src[i] == '\\') i++;
                    }
                    continue;
                }
                if (c == '{') depth++;
                else if (c == '}' && --depth == 0) return _src.Substring(open, i - open + 1);
            }
            throw new InvalidOperationException("unbalanced method body");
        }

        public static string Clean(string label) =>
            label.Split('\t')[0].Replace("\\t", "\t").Split('\t')[0].Replace("&", "").Trim();

        /// <summary>Every item directly under the popup held in <paramref name="var"/> within <paramref name="body"/>.</summary>
        public List<(string Label, List<(string Body, string Var)> Scopes, string? Host)> Children(string body, string var, int depth = 0)
        {
            var found = new List<(string, List<(string, string)>, string?)>();
            if (depth > 8) return found;
            string v = Regex.Escape(var);
            foreach (Match m in Regex.Matches(body, @"\bAdd(?!Submenu\b|Popup\b|Sep\b)\w*\(\s*" + v + @"\s*,\s*\$?""((?:[^""\\]|\\.)*)"""))
                found.Add((Clean(m.Groups[1].Value), new(), null));
            foreach (Match m in Regex.Matches(body, @"var (\w+) = AddSubmenu\(\s*" + v + @"\s*,\s*""((?:[^""\\]|\\.)*)""\s*\)"))
                found.Add((Clean(m.Groups[2].Value), new() { (body, m.Groups[1].Value) }, null));
            foreach (Match m in Regex.Matches(body, @"\b(Build\w+)\(\s*" + v + @"\b\s*(?:,\s*([^)]*))?\)"))
            {
                string builder = m.Groups[1].Value;
                if (builder == "BuildAudioItems")
                {
                    string hostName = m.Groups[2].Value.Split('.').Last().Trim();
                    var host = Enum.Parse<AudioMenuHost>(hostName);
                    foreach (var e in AudioMenuLayout.EntriesFor(host))
                        if (e.Kind != AudioMenuEntryKind.Separator) found.Add((Clean(e.Label), new(), hostName));
                    continue;
                }
                if (_builders.TryGetValue(builder, out var b) && b.Param.Length > 0)
                    found.AddRange(Children(b.Body, b.Param, depth + 1));
            }
            return found;
        }

        /// <summary>Walk a route; null when it resolves, otherwise what failed.</summary>
        public string? Resolve(IReadOnlyList<string> route)
        {
            if (!Top.TryGetValue(route[0], out var scopes))
                return "no top-level menu named '" + route[0] + "' (there are: " + string.Join(", ", Top.Keys) + ")";
            for (int k = 1; k < route.Count; k++)
            {
                var children = scopes.SelectMany(s => Children(s.Body, s.Var)).ToList();
                var match = children.Where(c => string.Equals(c.Label, route[k], StringComparison.OrdinalIgnoreCase)).ToList();
                if (match.Count == 0)
                    return "'" + string.Join(", ", route.Take(k)) + "' has no item '" + route[k] + "' (it has: "
                        + string.Join(", ", children.Select(c => c.Label).Distinct()) + ")";
                scopes = match.SelectMany(c => c.Scopes).ToList();
                if (k + 1 < route.Count && scopes.Count == 0)
                    return "'" + route[k] + "' is an item, not a submenu";
            }
            return null;
        }
    }

    private static MenuModel Menus() =>
        new(File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "NativeMenuBar.cs")));

    // ---- the routes, from the notes ----

    private static readonly Regex MenuWord = new(@"\b([A-Z][A-Za-z]*) menu\b");
    private static readonly Regex Route = new(@"\b([A-Z][A-Za-z]*) menu, ([^.;()]+)");

    private static List<string> RoutesIn(string detail) =>
        Route.Matches(detail).Select(m => m.Value).ToList();

    private static List<string> Segments(string route)
    {
        var m = Route.Match(route);
        var list = new List<string> { m.Groups[1].Value };
        list.AddRange(m.Groups[2].Value.Split(", ").Select(s => s.Trim()).Where(s => s.Length > 0));
        return list;
    }

    private static IEnumerable<(CommandValues Id, string Detail)> Notes() =>
        Enum.GetValues<CommandValues>()
            .Select(id => (id, note: KeyCommands.GetUnboundNote(id)))
            .Where(x => x.note != null)
            .Select(x => (x.id, x.note!.Detail));

    [Fact]
    public void The_instrument_finds_a_real_route_and_refuses_the_old_wrong_ones()
    {
        AssertWindowless();
        var menus = Menus();
        // Positive controls: routes that exist, through a submenu, a builder
        // and the Audio menu's data.
        Assert.Null(menus.Resolve(new[] { "Radio", "Transmit", "TX Filter", "Read TX Filter" }));
        Assert.Null(menus.Resolve(new[] { "Slice", "Antenna", "ATU Memories" }));
        Assert.Null(menus.Resolve(new[] { "Audio", "Audio Devices" }));
        Assert.Null(menus.Resolve(new[] { "Log", "Log Statistics" }));
        Assert.Null(menus.Resolve(new[] { "Radio", "Reboot Radio" }));
        // The routes the notes used to give.
        Assert.NotNull(menus.Resolve(new[] { "Radio", "ATU Memories" }));
        Assert.NotNull(menus.Resolve(new[] { "Radio", "Audio", "Audio Devices" }));
        Assert.NotNull(menus.Resolve(new[] { "Operations" }));
        Assert.NotNull(menus.Resolve(new[] { "Radio", "TX Filter" }));
        Assert.NotNull(menus.Resolve(new[] { "Logging" }));
        // The route reader splits a sentence the way the notes write it.
        Assert.Equal(new[] { "Slice", "Antenna", "ATU Memories" },
            Segments(RoutesIn("Slice menu, Antenna, ATU Memories (on a radio with an antenna tuner).").Single()));
    }

    [Fact]
    public void Every_menu_route_an_unbound_note_names_exists()
    {
        AssertWindowless();
        var menus = Menus();
        var failures = new List<string>();
        int routes = 0;
        foreach (var (id, detail) in Notes())
        {
            foreach (string route in RoutesIn(detail))
            {
                routes++;
                string? why = menus.Resolve(Segments(route));
                if (why != null) failures.Add(id + ": \"" + route + "\": " + why);
            }
        }
        Assert.True(routes >= 6, "only " + routes + " routes found in the notes; the reader has stopped seeing them");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void Every_menu_an_unbound_note_mentions_is_a_real_top_level_menu()
    {
        AssertWindowless();
        var menus = Menus();
        var failures = Notes()
            .SelectMany(n => MenuWord.Matches(n.Detail).Select(m => (n.Id, Name: m.Groups[1].Value)))
            .Where(x => !menus.Top.ContainsKey(x.Name))
            .Select(x => x.Id + ": the " + x.Name + " menu")
            .ToList();
        Assert.True(failures.Count == 0, string.Join("\n", failures)
            + "\nTop-level menus: " + string.Join(", ", menus.Top.Keys));
    }

    [Fact]
    public void The_log_statistics_note_no_longer_calls_the_menu_item_a_stub()
    {
        AssertWindowless();
        string detail = KeyCommands.GetUnboundNote(CommandValues.LogStats)!.Detail;
        Assert.DoesNotContain("not yet implemented", detail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("stub", detail, StringComparison.OrdinalIgnoreCase);
        string src = File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "NativeMenuBar.cs"));
        Assert.Contains("AddCommand(log, \"Log Statistics\\tCtrl+J, Alt+L\", Radios.CommandValues.LogStats);", src, StringComparison.Ordinal);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }
}
