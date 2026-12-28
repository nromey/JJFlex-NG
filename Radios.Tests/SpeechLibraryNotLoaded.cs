using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Xunit.Sdk;

// #1512: no test in this assembly may leave the real speech library in the process.
[assembly: Radios.Tests.SpeechLibraryNotLoaded]

namespace Radios.Tests
{
    /// <summary>
    /// Applied to the whole assembly: the test that loads the real speech library
    /// fails, by name.
    /// </summary>
    /// <remarks>
    /// <para><b>Why (#1512).</b> Once a module called <c>prism.dll</c> is in the
    /// process, whoever loaded it, the app's own calls reach it, and the next test
    /// that speaks may talk through the operator's screen reader. One test did that
    /// by path and two whole runs had a live backend.</para>
    /// <para>By NAME, because that is how the app's calls find it.
    /// <see cref="PrismConfigLayoutTests"/> loads a renamed copy, which none of
    /// them can reach, and stays allowed.</para>
    /// <para>Only the first test to end with it loaded fails: a library cannot be
    /// taken back out, and blaming every later test would bury the one name that
    /// matters.</para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Assembly)]
    internal sealed class SpeechLibraryNotLoaded : BeforeAfterTestAttribute
    {
        internal const string Prism = "prism.dll";

        private static readonly HashSet<string> s_blamed = new(StringComparer.OrdinalIgnoreCase);
        private readonly string _library;

        public SpeechLibraryNotLoaded() : this(Prism) { }

        /// <summary>For the proof: ask about another library.</summary>
        internal SpeechLibraryNotLoaded(string library) => _library = library;

        /// <summary>The test this last looked at, so its wiring can be checked.</summary>
        internal static MethodInfo? LastStarted { get; private set; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr GetModuleHandleW(string name);

        internal static bool Loaded(string library) => GetModuleHandleW(library) != IntPtr.Zero;

        public override void Before(MethodInfo methodUnderTest) => LastStarted = methodUnderTest;

        public override void After(MethodInfo methodUnderTest)
        {
            if (!Loaded(_library)) return;
            lock (s_blamed) { if (!s_blamed.Add(_library)) return; }
            throw new InvalidOperationException(
                methodUnderTest.DeclaringType?.Name + "." + methodUnderTest.Name + " ended with " + _library
                + " loaded in the test process. The rest of this run could speak through the operator's screen"
                + " reader. Load a renamed copy, as PrismConfigLayoutTests does.");
        }
    }
}
