using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace JJFlex.TestGroups
{
    /// <summary>
    /// Reads a test project's <c>test-groups.txt</c> and holds it to the test
    /// assembly. The list says which process each test class runs in when
    /// <c>tools/run-tests</c> runs the suites side by side, so a class missing
    /// from it is a class that would never run there.
    /// </summary>
    /// <remarks>One source file, compiled into both test projects.</remarks>
    internal static class TestGroupList
    {
        public const string FileName = "test-groups.txt";

        /// <summary>The one group the side-by-side run leaves out, and so the only one of the kind never.</summary>
        public const string NeverRun = "needs-a-window";
        public const string NeverRunProject = "JJFlexWpf.Tests";

        /// <summary>What is wrong with the list, one plain sentence each; empty when nothing is.</summary>
        public static List<string> Problems(string project, string list, IEnumerable<string> testClasses)
        {
            var problems = new List<string>();
            var groups = new HashSet<string>(StringComparer.Ordinal);
            var listed = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string raw in list.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                if (line.StartsWith("group ", StringComparison.Ordinal))
                {
                    string[] parts = line.Substring(6).Split('|');
                    string group = parts[0].Trim();
                    string kind = parts.Length > 1 ? parts[1].Trim() : "";
                    if (!groups.Add(group)) problems.Add($"The group {group} is there twice.");
                    if (kind is not ("beside" or "alone" or "never")) problems.Add($"The group {group} is not beside, alone or never.");
                    else if ((kind == "never") != (group == NeverRun) || (group == NeverRun && project != NeverRunProject))
                        problems.Add($"The group {group} is {kind}: only {NeverRunProject} has a group {NeverRun}, and only that group is never run.");
                    continue;
                }

                int colon = line.IndexOf(':', StringComparison.Ordinal);
                string name = (colon < 0 ? line : line.Substring(0, colon)).Trim();
                string its = colon < 0 ? "" : line.Substring(colon + 1).Trim();
                if (!groups.Contains(its)) problems.Add($"{name} is in \"{its}\", which is not a group in this file.");
                if (listed.TryGetValue(name, out string? first)) problems.Add($"{name} is listed twice, in {first} and in {its}.");
                else listed.Add(name, its);
            }

            var built = new HashSet<string>(testClasses, StringComparer.Ordinal);
            problems.AddRange(built.Where(c => !listed.ContainsKey(c)).OrderBy(c => c, StringComparer.Ordinal)
                .Select(c => $"{c} is in no group. Give it a line in {FileName}."));
            problems.AddRange(listed.Keys.Where(c => !built.Contains(c)).OrderBy(c => c, StringComparer.Ordinal)
                .Select(c => $"{c} is listed, but there is no such test class."));
            return problems;
        }

        /// <summary>Every class in the assembly that xUnit would run a test from.</summary>
        public static List<string> TestClassesIn(Assembly assembly) =>
            assembly.GetTypes()
                .Where(t => t is { IsClass: true, IsAbstract: false } && (t.IsPublic || t.IsNestedPublic))
                .Where(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
                    .Any(m => m.GetCustomAttributes<FactAttribute>(inherit: true).Any()))
                .Select(t => t.FullName!)
                .ToList();

        public static string Read(string project)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) dir = dir.Parent;
            Assert.True(dir != null, "the repository root was not found above " + AppContext.BaseDirectory);
            return File.ReadAllText(Path.Combine(dir!.FullName, project, FileName));
        }
    }
}
