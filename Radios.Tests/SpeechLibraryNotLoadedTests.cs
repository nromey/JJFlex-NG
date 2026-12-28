using System;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1512: the check that no test loads the real speech library sees a library
    /// that IS loaded, blames only the test it appeared in, and runs for every test here.
    /// </summary>
    public sealed class SpeechLibraryNotLoadedTests
    {
        private static MethodInfo Me(string name) => typeof(SpeechLibraryNotLoadedTests).GetMethod(name)!;

        [Fact]
        public void It_blames_the_test_the_library_appeared_in_and_no_later_one()
        {
            // Nothing is loaded to prove this: the answer is the test's own.
            bool there = false;
            var method = Me(nameof(It_blames_the_test_the_library_appeared_in_and_no_later_one));
            var check = new SpeechLibraryNotLoaded("a stand-in that appears.dll", _ => there);

            check.Before(method);
            check.After(method);   // not there: nothing to say
            check.Before(method);
            there = true;
            var told = Assert.Throws<InvalidOperationException>(() => check.After(method));
            Assert.Contains("a stand-in that appears.dll was loaded in the test process while "
                + nameof(SpeechLibraryNotLoadedTests) + "." + method.Name, told.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("not known", told.Message, StringComparison.Ordinal);

            check.Before(method);
            check.After(method);   // the next test is not blamed for it
        }

        /// <summary>Loaded in an earlier test's Dispose, or before any test: the run is
        /// not green, and the test that finds it is not said to have loaded it.</summary>
        [Fact]
        public void A_library_that_was_there_before_the_test_is_not_blamed_on_it()
        {
            // A library every Windows process has, so the real way of looking is shown to see one.
            const string present = "kernel32.dll";
            var method = Me(nameof(A_library_that_was_there_before_the_test_is_not_blamed_on_it));
            var check = new SpeechLibraryNotLoaded(present, SpeechLibraryNotLoaded.Loaded);

            check.Before(method);
            var told = Assert.Throws<InvalidOperationException>(() => check.After(method));
            Assert.Contains(present + " was already loaded in the test process when", told.Message, StringComparison.Ordinal);
            Assert.Contains("by whom is not known", told.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("was loaded in the test process while", told.Message, StringComparison.Ordinal);
            check.Before(method);
            check.After(method);   // said once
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
