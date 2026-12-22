#nullable enable
using System;
using System.Diagnostics;
using System.IO;

namespace Radios
{
    /// <summary>
    /// Where the app's own native libraries live: <c>runtimes\win-x64\native</c>
    /// under the app's base directory. The one place the folder is spelled for
    /// code in Radios and JJFlexWpf.
    /// </summary>
    /// <remarks>
    /// JJ Flexible ships 64-bit only from 4.3 (#1260, ruled 2026-11-21), so
    /// there is one folder, not one per architecture. A 32-bit process cannot
    /// load any library in it. Nothing we build can start 32-bit (the app is a
    /// self-contained win-x64 executable), so <see cref="ProcessCanLoad"/> is a
    /// guard for the impossible case: it says so in the trace, once per caller,
    /// rather than letting every library fail to load with a bare
    /// BadImageFormatException.
    /// </remarks>
    public static class NativeRuntimeFolder
    {
        /// <summary>The runtime identifier the app is built for.</summary>
        public const string RuntimeIdentifier = "win-x64";

        /// <summary><c>runtimes\win-x64\native</c> under <paramref name="baseDirectory"/>.</summary>
        public static string Under(string baseDirectory) =>
            Path.Combine(baseDirectory, "runtimes", RuntimeIdentifier, "native");

        /// <summary>The app's own native folder.</summary>
        public static string App => Under(AppContext.BaseDirectory);

        /// <summary>A file in the app's own native folder.</summary>
        public static string AppFile(string fileName) => Path.Combine(App, fileName);

        /// <summary>
        /// True in a 64-bit process. False, with one Error line in the trace
        /// naming <paramref name="who"/>, in a 32-bit one.
        /// </summary>
        public static bool ProcessCanLoad(string who)
        {
            if (Environment.Is64BitProcess) return true;
            // System.Diagnostics.Trace rather than JJTrace, so the tools that
            // link the engines' source (tools/nrbench) can link this file too.
            Trace.WriteLine(
                "ERROR " + who + ": this is a 32-bit process, and JJ Flexible ships 64-bit native libraries only ("
                + RuntimeIdentifier + "). Nothing in " + App + " can load here.");
            return false;
        }
    }
}
