using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Radios.Tests
{
    /// <summary>
    /// Where the app's own build puts <c>jjflexible.dll</c>, read from
    /// <c>JJFlexRadio.vbproj</c> rather than typed. Seventeen tests load the
    /// built app; until 4.3 each spelled <c>bin\x64\{config}\net10.0-windows\win-x64</c>
    /// itself, so a framework move had to find all seventeen (#1271). The
    /// folder is MSBuild's own layout for a project with a platform and a
    /// runtime identifier: <c>bin\{Platforms}\{config}\{TargetFramework}\{RuntimeIdentifier}</c>.
    /// Each property must appear in the project exactly once; a second
    /// framework, platform or runtime is refused here in words, rather than
    /// guessed at.
    /// </summary>
    internal static class BuiltApp
    {
        private const string ProjectFile = "JJFlexRadio.vbproj";

        /// <summary>The built <c>jjflexible.dll</c> for one configuration (Debug or Release), whether or not it exists.</summary>
        public static string AssemblyPath(string root, string configuration)
        {
            XDocument project = XDocument.Load(Path.Combine(root, ProjectFile));
            return Path.Combine(root, "bin",
                Single(project, "Platforms"),
                configuration,
                Single(project, "TargetFramework"),
                Single(project, "RuntimeIdentifier"),
                Single(project, "AssemblyName") + ".dll");
        }

        private static string Single(XDocument project, string property)
        {
            var values = project.Descendants().Where(e => e.Name.LocalName == property)
                .Select(e => e.Value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (values.Count != 1 || values[0].Length == 0 || values[0].Contains(';'))
                throw new InvalidOperationException(
                    ProjectFile + " must state " + property + " exactly once with one value to find the built app; it states: "
                    + (values.Count == 0 ? "nothing" : string.Join(" | ", values)) + ".");
            return values[0];
        }
    }
}
