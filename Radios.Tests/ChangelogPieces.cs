#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Radios.Tests
{
    /// <summary>
    /// One piece of the changelog waiting in <c>docs/changelog.d</c>, split
    /// into its front matter and the ham-facing text below it (#1383).
    /// </summary>
    internal sealed class ChangelogPiece
    {
        public string Name { get; init; } = "";
        public bool HasFrontMatter { get; init; }
        public string Body { get; init; } = "";
        public List<int> Tasks { get; } = new();
        public List<string> Settings { get; } = new();
        public List<string> Keys { get; } = new();
        public List<string> Spoken { get; } = new();
        public List<string> Menus { get; } = new();
        public string? Confirmed { get; set; }

        /// <summary>What is wrong with the front matter's SHAPE, before any name is looked up.</summary>
        public List<string> FormatProblems { get; } = new();
    }

    /// <summary>One recorded setting: <c>Type.Property = default</c>.</summary>
    internal sealed record PieceSetting(string TypeName, string Property, string Default);

    /// <summary>
    /// Reads and checks the front matter every changelog piece opens with
    /// (#1383, ruled by Noel 2026-12-11 13:55: a header to track each piece,
    /// "typical markdown front matter stuff", never shown in the public log).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why the pieces carry it.</b> A piece is written when its work lands,
    /// and nothing tied it to the task, the setting, the key or the spoken line
    /// it describes. A later ruling on the task, a changed default or a renamed
    /// key left the piece saying something no longer true, and the tester list
    /// and the public changelog are built from these pieces. The front matter
    /// names what the piece depends on so a check can notice when it moves.
    /// </para>
    /// <para>
    /// <b>The shape is deliberately narrow</b>: a subset of YAML, one
    /// <c>name: value</c> per line, lists only in flow style
    /// (<c>tasks: [1297, 1306]</c>). A block list's <c>- item</c> lines look
    /// exactly like the changelog's own bullets to anything that splits a piece
    /// on bullet lines, which is how the review sheet reads pieces.
    /// </para>
    /// <para>
    /// Compiled into Radios.Tests and linked into JJFlexWpf.Tests, so the two
    /// halves of the check read one parser: Radios.Tests checks every name it
    /// can reach (Radios types, CommandValues, the JJ key's inventory, the
    /// Lexicon); JJFlexWpf.Tests reads the defaults of settings whose owner
    /// lives in JJFlexWpf, which Radios.Tests cannot load.
    /// </para>
    /// </remarks>
    internal static class ChangelogPieces
    {
        public static readonly string[] Fields = { "tasks", "settings", "keys", "spoken", "menus", "confirmed" };

        /// <summary>A JJ key chord in <c>keys:</c>: <c>JJ key, Alt+O</c>.</summary>
        public const string JjKeyPrefix = "JJ key, ";

        /// <summary>
        /// A header that passes every check, built from real names, so the hint
        /// below can be copied as it stands. A test parses it and checks every
        /// name in it; if one of these names is renamed, that test says so.
        /// </summary>
        public const string ExampleHeader =
            "---\n" +
            "tasks: [1306]\n" +
            "settings: [AudioOutputConfig.RequireCallsignToTransmit = false]\n" +
            "keys: [ATUTune, \"JJ key, Alt+O\"]\n" +
            "spoken: [settings.license.require_callsign_label]\n" +
            "menus: [\"Radio, Operators\"]\n" +
            "confirmed: 2026-12-12\n" +
            "---\n";

        /// <summary>
        /// What a piece needs, said in every failure so whoever adds or edits a
        /// piece (an agent at a merge, the words pass) can act on the message
        /// alone without finding this file.
        /// </summary>
        public const string WhatAPieceNeeds =
            "\nEvery docs/changelog.d/*.md piece opens with front matter between two lines of three dashes, " +
            "then its ham-facing text unchanged (no task numbers in the text). One 'name: value' per line; " +
            "lists in flow style only, in square brackets, comma separated, an item double-quoted if it holds a comma. " +
            "For example:\n" + ExampleHeader +
            "tasks: the register numbers the piece describes; required, at least one, written bare. " +
            "settings: Type.Property = its default in code, the owner a class in Radios or JJFlexWpf. " +
            "keys: CommandValues names, or a JJ key chord written 'JJ key, <letters>' as KeyInventory lists it. " +
            "spoken: Lexicon keys. menus: menu paths, recorded and not checked. " +
            "confirmed: required with settings, the day the recorded defaults were checked against the text. " +
            "Omit a field that does not apply; never write an empty list. When a recorded default no longer matches " +
            "the code, read the piece's text against the new default, send any wrong sentence to the words pass, " +
            "then record the new default and set confirmed: to that day.";

        public static string Folder(string repoRoot) => Path.Combine(repoRoot, "docs", "changelog.d");

        /// <summary>Every piece in the repository's folder, in file-name order.</summary>
        public static List<ChangelogPiece> LoadAll(string repoRoot) => LoadFolder(Folder(repoRoot));

        /// <summary>
        /// Every piece in a folder, in file-name order. A fold can consume every
        /// piece, and git does not keep an empty folder, so an absent folder is
        /// an empty corpus, not an error.
        /// </summary>
        public static List<ChangelogPiece> LoadFolder(string folder)
        {
            if (!Directory.Exists(folder)) return new List<ChangelogPiece>();
            return Directory.GetFiles(folder, "*.md")
                .OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal)
                .Select(p => Parse(Path.GetFileName(p), File.ReadAllText(p)))
                .ToList();
        }

        /// <summary>
        /// The pieces git says the folder holds: tracked or new and not ignored,
        /// less any deleted in the working tree. The reader must find exactly
        /// these, so a misread corpus fails whatever its size, and a fold that
        /// leaves few pieces or none still passes.
        /// </summary>
        public static List<string> PieceNamesGitKnows(string repoRoot)
        {
            static List<string> Git(string repoRoot, params string[] args)
            {
                var psi = new System.Diagnostics.ProcessStartInfo("git")
                {
                    WorkingDirectory = repoRoot,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                psi.ArgumentList.Add("-c");
                psi.ArgumentList.Add("core.quotepath=off");
                foreach (string a in args) psi.ArgumentList.Add(a);
                using var p = System.Diagnostics.Process.Start(psi)!;
                string output = p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) throw new InvalidOperationException("git " + string.Join(" ", args) + " failed with exit code " + p.ExitCode);
                return output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).ToList();
            }

            const string folder = "docs/changelog.d/";
            var listed = Git(repoRoot, "ls-files", "--cached", "--others", "--exclude-standard", "--", folder);
            var deleted = new HashSet<string>(Git(repoRoot, "ls-files", "--deleted", "--", folder), StringComparer.Ordinal);
            return listed
                .Where(l => !deleted.Contains(l))
                .Where(l => l.StartsWith(folder, StringComparison.Ordinal) && l.IndexOf('/', folder.Length) < 0 && l.EndsWith(".md", StringComparison.Ordinal))
                .Select(l => l.Substring(folder.Length))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();
        }

        public static ChangelogPiece Parse(string name, string text)
        {
            text = text.TrimStart('﻿').Replace("\r\n", "\n");
            string[] lines = text.Split('\n');
            bool opens = lines.Length > 0 && lines[0] == "---";
            int close = -1;
            if (opens)
            {
                for (int i = 1; i < lines.Length; i++)
                    if (lines[i] == "---") { close = i; break; }
            }

            if (!opens || close < 0)
            {
                var none = new ChangelogPiece { Name = name, HasFrontMatter = false, Body = text };
                none.FormatProblems.Add(opens
                    ? "its front matter has no closing line of three dashes"
                    : "it has no front matter: the first line must be three dashes");
                return none;
            }

            var piece = new ChangelogPiece
            {
                Name = name,
                HasFrontMatter = true,
                Body = string.Join("\n", lines.Skip(close + 1)),
            };

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 1; i < close; i++)
            {
                string line = lines[i];
                var m = Regex.Match(line, @"^([a-z]+): (.+)$");
                if (!m.Success)
                {
                    piece.FormatProblems.Add("front matter line " + i + " is not 'name: value': \"" + line + "\"");
                    continue;
                }
                string field = m.Groups[1].Value;
                string value = m.Groups[2].Value.Trim();
                if (Array.IndexOf(Fields, field) < 0)
                {
                    piece.FormatProblems.Add("unknown field '" + field + "' (the fields are " + string.Join(", ", Fields) + ")");
                    continue;
                }
                if (!seen.Add(field))
                {
                    piece.FormatProblems.Add("field '" + field + "' appears twice");
                    continue;
                }

                if (field == "confirmed")
                {
                    if (!DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                        piece.FormatProblems.Add("confirmed: must be a date written yyyy-MM-dd, not \"" + value + "\"");
                    else piece.Confirmed = value;
                    continue;
                }

                List<string>? items = FlowList(value, out string? listProblem);
                if (items == null)
                {
                    piece.FormatProblems.Add(field + ": " + listProblem);
                    continue;
                }
                if (items.Count == 0)
                {
                    piece.FormatProblems.Add(field + ": is an empty list; leave the field out instead");
                    continue;
                }

                switch (field)
                {
                    case "tasks":
                        foreach (string item in items)
                        {
                            if (Regex.IsMatch(item, @"^[1-9][0-9]*$")) piece.Tasks.Add(int.Parse(item, CultureInfo.InvariantCulture));
                            else piece.FormatProblems.Add("tasks: \"" + item + "\" is not a register number (write 1297, not #1297)");
                        }
                        break;
                    case "settings":
                        foreach (string item in items)
                        {
                            if (SplitSetting(item) == null)
                                piece.FormatProblems.Add("settings: \"" + item + "\" is not 'Type.Property = default'");
                            else piece.Settings.Add(item);
                        }
                        break;
                    case "keys":
                        foreach (string item in items)
                        {
                            bool command = Regex.IsMatch(item, @"^[A-Za-z_][A-Za-z0-9_]*$");
                            bool chord = item.StartsWith(JjKeyPrefix, StringComparison.Ordinal) && item.Length > JjKeyPrefix.Length;
                            if (command || chord) piece.Keys.Add(item);
                            else piece.FormatProblems.Add("keys: \"" + item + "\" is neither a CommandValues name nor 'JJ key, <letters>'");
                        }
                        break;
                    case "spoken":
                        foreach (string item in items)
                        {
                            if (Regex.IsMatch(item, @"^[A-Za-z0-9_]+(\.[A-Za-z0-9_]+)+$")) piece.Spoken.Add(item);
                            else piece.FormatProblems.Add("spoken: \"" + item + "\" is not a Lexicon key");
                        }
                        break;
                    case "menus":
                        piece.Menus.AddRange(items);
                        break;
                }
            }

            if (!seen.Contains("tasks"))
                piece.FormatProblems.Add("it names no task: tasks: is required, with at least one register number");
            if (piece.Settings.Count > 0 && piece.Confirmed == null && !piece.FormatProblems.Any(p => p.StartsWith("confirmed:", StringComparison.Ordinal)))
                piece.FormatProblems.Add("it records settings but has no confirmed: date");
            if (string.IsNullOrWhiteSpace(piece.Body))
                piece.FormatProblems.Add("it has front matter but no text below it");

            // CLAUDE.md's changelog rule: the reader never sees a task number.
            var number = Regex.Match(piece.Body, @"(?<![\w&])#[0-9]+");
            if (number.Success)
                piece.FormatProblems.Add("its text names a task number (" + number.Value + "); task numbers belong in tasks:, never in the text");

            return piece;
        }

        /// <summary>
        /// A flow-style list, <c>[a, "b, c", d]</c>. Null (and a reason) when the
        /// value is not one: a bare scalar, unbalanced quotes, an empty item.
        /// </summary>
        public static List<string>? FlowList(string value, out string? problem)
        {
            problem = null;
            if (!value.StartsWith("[", StringComparison.Ordinal) || !value.EndsWith("]", StringComparison.Ordinal))
            {
                problem = "must be a flow-style list in square brackets, such as [1297, 1306]";
                return null;
            }
            string inner = value.Substring(1, value.Length - 2);
            var items = new List<string>();
            if (inner.Trim().Length == 0) return items;

            int i = 0;
            while (i <= inner.Length)
            {
                while (i < inner.Length && inner[i] == ' ') i++;
                string item;
                if (i < inner.Length && inner[i] == '"')
                {
                    int end = inner.IndexOf('"', i + 1);
                    if (end < 0) { problem = "has an unclosed double quote"; return null; }
                    item = inner.Substring(i + 1, end - i - 1);
                    i = end + 1;
                    while (i < inner.Length && inner[i] == ' ') i++;
                    if (i < inner.Length && inner[i] != ',') { problem = "has text after a quoted item: \"" + inner + "\""; return null; }
                }
                else
                {
                    int end = inner.IndexOf(',', i);
                    if (end < 0) end = inner.Length;
                    item = inner.Substring(i, end - i).Trim();
                    if (item.Contains('"')) { problem = "has a stray double quote in \"" + item + "\""; return null; }
                    i = end;
                }
                if (item.Length == 0) { problem = "has an empty item"; return null; }
                items.Add(item);
                if (i >= inner.Length) break;
                i++; // the comma
                if (i >= inner.Length) { problem = "ends with a comma"; return null; }
            }
            return items;
        }

        /// <summary><c>Type.Property = default</c>, or null when the item is not that shape.</summary>
        public static PieceSetting? SplitSetting(string item)
        {
            var m = Regex.Match(item, @"^([A-Za-z_][A-Za-z0-9_]*)\.([A-Za-z_][A-Za-z0-9_]*) = (.+)$");
            return m.Success ? new PieceSetting(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value) : null;
        }

        /// <summary>
        /// The one written form of a default, so the recorded text and the code's
        /// value compare as strings: <c>true</c>/<c>false</c>, an enum's member
        /// name, a number in invariant culture, a string as itself (an empty one
        /// as <c>""</c>), <c>null</c>.
        /// </summary>
        public static string Written(object? value)
        {
            switch (value)
            {
                case null: return "null";
                case bool b: return b ? "true" : "false";
                case string s: return s.Length == 0 ? "\"\"" : s;
                case Enum e: return e.ToString();
                case float f: return f.ToString("R", CultureInfo.InvariantCulture);
                case double d: return d.ToString("R", CultureInfo.InvariantCulture);
                case IFormattable n: return n.ToString(null, CultureInfo.InvariantCulture);
                default: return value.ToString() ?? "null";
            }
        }

        /// <summary>
        /// The default a setting has in code: the property's value on a freshly
        /// constructed owner (or the static property's value). Null and a reason
        /// when the property cannot be found or read.
        /// </summary>
        public static string? DefaultInCode(Type owner, string property, out string? problem)
        {
            problem = null;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
            PropertyInfo? prop = owner.GetProperty(property, flags);
            if (prop == null || prop.GetMethod == null)
            {
                problem = owner.Name + " has no public property " + property;
                return null;
            }
            object? target = null;
            if (!prop.GetMethod.IsStatic)
            {
                try { target = Activator.CreateInstance(owner, nonPublic: true); }
                catch (Exception ex)
                {
                    problem = owner.Name + " could not be constructed to read its default (" + ex.GetType().Name + ": " + ex.Message + ")";
                    return null;
                }
            }
            try { return Written(prop.GetValue(target)); }
            catch (Exception ex)
            {
                problem = owner.Name + "." + property + " could not be read (" + ex.GetType().Name + ")";
                return null;
            }
        }

        /// <summary>
        /// The checks for one recorded setting against an owner type that has
        /// been found: the property exists and its default is the recorded one.
        /// </summary>
        public static string? CheckSetting(ChangelogPiece piece, PieceSetting s, Type owner)
        {
            string? inCode = DefaultInCode(owner, s.Property, out string? problem);
            if (inCode == null) return piece.Name + ": setting " + s.TypeName + "." + s.Property + ": " + problem;
            if (!string.Equals(inCode, s.Default, StringComparison.Ordinal))
                return piece.Name + ": " + s.TypeName + "." + s.Property + " defaults to " + inCode + " in code, but the piece recorded " +
                       s.Default + " (confirmed " + (piece.Confirmed ?? "never") + "). Re-read the piece's text against the new default, " +
                       "then record " + inCode + " and set confirmed: to today.";
            return null;
        }

        /// <summary>
        /// The one type by this simple name among the given assemblies' types, or
        /// null with a reason (none, or more than one).
        /// </summary>
        public static Type? FindType(string simpleName, IEnumerable<Assembly> assemblies, out string? problem)
        {
            problem = null;
            var found = assemblies.Distinct()
                .SelectMany(LoadableTypes)
                .Where(t => t.Name == simpleName && !t.IsGenericTypeDefinition)
                .Distinct()
                .ToList();
            if (found.Count == 1) return found[0];
            problem = found.Count == 0
                ? "no type named " + simpleName
                : "more than one type is named " + simpleName + " (" + string.Join(", ", found.Select(t => t.FullName)) + ")";
            return null;
        }

        private static IEnumerable<Type> LoadableTypes(Assembly assembly)
        {
            try { return assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null).Select(t => t!); }
        }
    }
}
