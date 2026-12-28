using System;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1512: the check that no test loads the real speech library sees a library
    /// that IS loaded, names the test, and runs after every test here.
    /// </summary>
    public sealed class SpeechLibraryNotLoadedTests
    {
        private static MethodInfo Me(string name) => typeof(SpeechLibraryNotLoadedTests).GetMethod(name)!;

        [Fact]
        public void It_fails_the_first_test_that_ends_with_the_library_loaded_and_names_it()
        {
            // A library every Windows process has stands in for the speech one, which
            // must not be loaded to prove this.
            const string present = "kernel32.dll";
            Assert.True(SpeechLibraryNotLoaded.Loaded(present));
            var method = Me(nameof(It_fails_the_first_test_that_ends_with_the_library_loaded_and_names_it));
            var check = new SpeechLibraryNotLoaded(present);

            var told = Assert.Throws<InvalidOperationException>(() => check.After(method));
            Assert.Contains(nameof(SpeechLibraryNotLoadedTests) + "." + method.Name, told.Message, StringComparison.Ordinal);
            Assert.Contains(present, told.Message, StringComparison.Ordinal);
            check.After(method);   // the next test is not blamed for it
        }

        [Fact]
        public void It_runs_for_every_test_and_asks_about_the_real_speech_library()
        {
            var method = Me(nameof(It_runs_for_every_test_and_asks_about_the_real_speech_library));
            Assert.Equal(method, SpeechLibraryNotLoaded.LastStarted);   // nothing on this class asked for it
            var applied = typeof(SpeechLibraryNotLoadedTests).Assembly.GetCustomAttributesData()
                .Single(a => a.AttributeType == typeof(SpeechLibraryNotLoaded));
            Assert.Empty(applied.ConstructorArguments);
            Assert.False(SpeechLibraryNotLoaded.Loaded(SpeechLibraryNotLoaded.Prism));
            new SpeechLibraryNotLoaded().After(method);
        }
    }
}
