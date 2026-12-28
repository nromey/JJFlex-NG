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
    /// Applied to the whole assembly: the test during which the real speech library
    /// appears fails, by name.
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
    /// <para>Looked at before the test as well as after, because <see cref="After"/>
    /// runs before the test class is disposed: a load in one test's
    /// <c>Dispose</c>, or before any test, is only seen by the next one, which did
    /// not do it. That one still fails, so the run is not green, and says that the
    /// library was there already and that who loaded it is not known.</para>
    /// <para>One load goes unseen: in the <c>Dispose</c> of the last test of the run.
    /// xUnit 2 offers nothing after that short of a test framework of our own.</para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Assembly)]
    internal sealed class SpeechLibraryNotLoaded : BeforeAfterTestAttribute
    {
        internal const string Prism = "prism.dll";

        private static readonly HashSet<string> s_blamed = new(StringComparer.OrdinalIgnoreCase);
        private readonly string _library;
        private readonly Func<string, bool> _loaded;
        private bool _thereBefore;

        public SpeechLibraryNotLoaded() : this(Prism, Loaded) { }

        /// <summary>For the proof: another library, and another way to look for it.</summary>
        internal SpeechLibraryNotLoaded(string library, Func<string, bool> loaded)
        {
            _library = library;
            _loaded = loaded;
        }

        /// <summary>The test this last looked at, so its wiring can be checked.</summary>
        internal static MethodInfo? LastStarted { get; private set; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr GetModuleHandleW(string name);

        internal static bool Loaded(string library) => GetModuleHandleW(library) != IntPtr.Zero;

        public override void Before(MethodInfo methodUnderTest)
        {
            LastStarted = methodUnderTest;
            _thereBefore = _loaded(_library);
        }

        public override void After(MethodInfo methodUnderTest)
        {
            if (!_loaded(_library)) return;
            lock (s_blamed) { if (!s_blamed.Add(_library)) return; }
            string test = methodUnderTest.DeclaringType?.Name + "." + methodUnderTest.Name;
            throw new InvalidOperationException((_thereBefore
                ? _library + " was already loaded in the test process when " + test + " began. It was loaded earlier,"
                  + " by a test's Dispose or before any test ran, and by whom is not known."
                : _library + " was loaded in the test process while " + test + " ran.")
                + " The rest of this run could speak through the operator's screen"
                + " reader. Load a renamed copy, as PrismConfigLayoutTests does.");
        }
    }
}
