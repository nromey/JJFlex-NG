using System;
using Radios.Speech;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// Task #321: when <c>prism.dll</c> does not load the application goes
    /// silent, and it reported that only in the trace, on Help &gt; About, and
    /// in crash bundles — all three of which are things you READ. The operator
    /// this fires for is a blind operator whose application has just stopped
    /// speaking.
    ///
    /// <para>These pin the decision, which is the part with a wrong answer. The
    /// two acts of telling — the ungated alarm earcon and the ownerless dialog
    /// — live in the startup path, where a test would have to build audio
    /// devices and put a window on the operator's desktop.</para>
    /// </summary>
    public sealed class SpeechFailureAlertTests
    {
        /// <summary>The condition it exists for: speech is gone on a real run.</summary>
        [Fact]
        public void AlertsWhenTheAppCanRenderButCannotSpeak()
        {
            Assert.True(SpeechFailureAlert.ShouldAlert(renderEnabled: true, speechAvailable: false));
        }

        /// <summary>An ordinary healthy launch says nothing.</summary>
        [Fact]
        public void StaysQuietWhenSpeechIsWorking()
        {
            Assert.False(SpeechFailureAlert.ShouldAlert(renderEnabled: true, speechAvailable: true));
        }

        /// <summary>
        /// The silent verification channel (<c>--render-off</c>) has no speech
        /// on purpose. An alarm there is a FALSE alarm, and a false alarm is
        /// how a real one gets ignored — the same reasoning the speech
        /// verbosity rules apply to spoken output.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void NeverAlertsOnADeliberatelySilentRun(bool speechAvailable)
        {
            Assert.False(SpeechFailureAlert.ShouldAlert(renderEnabled: false, speechAvailable));
        }

        // ------------------------------------------------------------------
        // The words. Drafted, pending Noel's review — these pin the properties
        // that make them usable, not the wording itself.
        // ------------------------------------------------------------------

        /// <summary>
        /// Read aloud, start to finish, by whatever reader is running. It has
        /// to say what happened, that the reader itself is fine, and what to do
        /// — and it must not be empty, which is the failure mode a lexicon miss
        /// would produce.
        /// </summary>
        [Fact]
        public void TheDialogSaysWhatHappenedAndWhatToDo()
        {
            string message = SpeechFailureAlert.AlertMessage(NoSpeechCause.LibraryNotLoaded, logOpen: true);

            Assert.False(string.IsNullOrWhiteSpace(message));
            Assert.False(string.IsNullOrWhiteSpace(SpeechFailureAlert.AlertTitle));

            // Names the file, so the operator can hand a helper something
            // actionable rather than "it does not talk".
            Assert.Contains("prism.dll", message, StringComparison.OrdinalIgnoreCase);

            // Says the screen reader is not the broken part. Without this the
            // obvious conclusion is "my screen reader has failed", and the
            // operator goes and reinstalls the wrong thing.
            Assert.Contains("screen reader", message, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// No bullet or table characters. This text is spoken, and the audience
        /// is screen reader users — the same rule that governs everything else
        /// user-facing in this project.
        /// </summary>
        [Theory]
        [InlineData(NoSpeechCause.LibraryNotLoaded)]
        [InlineData(NoSpeechCause.LibraryFailed)]
        [InlineData(NoSpeechCause.NothingToSpeakWith)]
        public void TheDialogHasNoListOrTableMarkup(NoSpeechCause cause)
        {
            string message = SpeechFailureAlert.AlertMessage(cause, logOpen: true);

            Assert.DoesNotContain("|", message, StringComparison.Ordinal);
            Assert.DoesNotContain("\t", message, StringComparison.Ordinal);
            Assert.DoesNotContain("* ", message, StringComparison.Ordinal);
            Assert.DoesNotContain("- ", message, StringComparison.Ordinal);
        }

        /// <summary>
        /// The trace line records that the operator was TOLD, which is the fact
        /// #321 is about — distinct from the backend line the factory already
        /// writes, which only records that speech failed. It used to carry the
        /// number #321 itself; task numbers are kept out of trace text now,
        /// because the trace travels in the bundle an operator sends.
        /// </summary>
        [Fact]
        public void TheTraceLineRecordsThatTheOperatorWasTold()
        {
            Assert.Contains("alarm earcon sounded", SpeechFailureAlert.TraceLine, StringComparison.Ordinal);
            Assert.Contains("no-speech dialog raised", SpeechFailureAlert.TraceLine, StringComparison.Ordinal);
        }

        // ------------------------------------------------------------------
        // #1591: which of the two causes it is, and a log to point at.
        // ------------------------------------------------------------------

        /// <summary>Every file is in place and there was no reader and no sound: nobody is told to
        /// install again, and no file is blamed.</summary>
        [Fact]
        public void WithNothingToSpeakWith_TheDialogBlamesNoFile()
        {
            string message = SpeechFailureAlert.AlertMessage(NoSpeechCause.NothingToSpeakWith, logOpen: true);

            Assert.DoesNotContain("prism.dll", message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("could not load", message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Reinstalling", message, StringComparison.Ordinal);
            Assert.Contains("no need to reinstall", message, StringComparison.Ordinal);
            Assert.Contains("screen reader", message, StringComparison.Ordinal);
            Assert.Contains("sound", message, StringComparison.Ordinal);
        }

        /// <summary>A library that would not load keeps its words.</summary>
        [Fact]
        public void WithTheLibraryNotLoaded_TheDialogSaysSoAndThatInstallingAgainPutsItBack()
        {
            Assert.Equal("JJ Flexible started, but it could not load the library it uses to speak, so it will not announce "
                + "anything by itself this session.\r\n\r\nYour screen reader is fine. It is still running, and it will read this "
                + "window and the program's controls as usual \u2014 it is only the program's own announcements that are missing."
                + "\r\n\r\nThe file is prism.dll, and it belongs in the runtimes folder inside the program folder. Reinstalling "
                + "puts it back. Help, then About, has the details, and so does the diagnostic log.",
                SpeechFailureAlert.AlertMessage(NoSpeechCause.LibraryNotLoaded, logOpen: true));
        }

        /// <summary>The operator can have the log switched off. The box then does not send them to it.</summary>
        [Theory]
        [InlineData(NoSpeechCause.LibraryNotLoaded)]
        [InlineData(NoSpeechCause.LibraryFailed)]
        [InlineData(NoSpeechCause.NothingToSpeakWith)]
        public void TheDialogPointsAtTheLogOnlyWhenThereIsOne(NoSpeechCause cause)
        {
            Assert.EndsWith("and so does the diagnostic log.", SpeechFailureAlert.AlertMessage(cause, logOpen: true), StringComparison.Ordinal);
            string without = SpeechFailureAlert.AlertMessage(cause, logOpen: false);
            Assert.DoesNotContain("diagnostic log", without, StringComparison.Ordinal);
            Assert.EndsWith("Help, then About, has the details.", without, StringComparison.Ordinal);
        }

        [Fact]
        public void TheLogSaysWhichCauseItWas()
        {
            string missing = SpeechFailureAlert.CauseLine(NoSpeechCause.LibraryNotLoaded);
            string nothing = SpeechFailureAlert.CauseLine(NoSpeechCause.NothingToSpeakWith);
            string failed = SpeechFailureAlert.CauseLine(NoSpeechCause.LibraryFailed);

            Assert.Contains("prism.dll could not be loaded", missing, StringComparison.Ordinal);
            Assert.Contains("prism.dll loaded, and nothing it tried would start", nothing, StringComparison.Ordinal);
            Assert.Contains("No file is missing", nothing, StringComparison.Ordinal);
            Assert.Contains("prism.dll loaded, and then failed", failed, StringComparison.Ordinal);
        }

        /// <summary>The real first cause: this folder of tests holds no prism.dll.</summary>
        [Fact]
        public void ALibraryThatIsNotThere_IsReportedAsNotLoaded()
        {
            Assert.False(System.Runtime.InteropServices.NativeLibrary.TryLoad("prism.dll", typeof(SpeechFailureAlert).Assembly, null, out _),
                "This computer finds a prism.dll for the tests, so this cannot be shown here.");

            var reader = Assert.IsType<NullScreenReader>(ScreenReaderFactory.Create());
            Assert.Equal(NoSpeechCause.LibraryNotLoaded, reader.Why);
        }

        /// <summary>Each way to come up without a voice, and its cause. What was found and cannot be used is not
        /// "nothing to speak with": a reader or a voice was there.</summary>
        [Theory]
        [InlineData("everything works", NoSpeechCause.None)]
        [InlineData("the library is missing", NoSpeechCause.LibraryNotLoaded)]
        [InlineData("the library is for another processor", NoSpeechCause.LibraryNotLoaded)]
        [InlineData("the library lacks a function", NoSpeechCause.LibraryNotLoaded)]
        [InlineData("the library does not start", NoSpeechCause.LibraryFailed)]
        [InlineData("the search breaks", NoSpeechCause.LibraryFailed)]
        [InlineData("nothing is found", NoSpeechCause.NothingToSpeakWith)]
        [InlineData("what is found cannot speak", NoSpeechCause.LibraryFailed)]
        [InlineData("what is found breaks", NoSpeechCause.LibraryFailed)]
        public void EachWayToHaveNoVoice_HasItsOwnCause(string what, NoSpeechCause cause)
        {
            bool Step(string no, string breaks) => what == breaks ? throw new InvalidOperationException(what) : what != no;
            Assert.Equal(cause, PrismScreenReader.BringUp(
                () => what switch
                {
                    "the library is missing" => throw new DllNotFoundException(what),
                    "the library is for another processor" => throw new BadImageFormatException(what),
                    "the library lacks a function" => throw new EntryPointNotFoundException(what),
                    _ => what != "the library does not start",
                },
                () => Step("nothing is found", "the search breaks"),
                () => Step("what is found cannot speak", "what is found breaks")));
        }

        /// <summary>A library that is there and did not work is not called missing.</summary>
        [Fact]
        public void WithALibraryThatFailed_TheDialogDoesNotSayAFileIsMissing()
        {
            string message = SpeechFailureAlert.AlertMessage(NoSpeechCause.LibraryFailed, logOpen: true);
            Assert.DoesNotContain("could not load", message, StringComparison.Ordinal);
            Assert.DoesNotContain("prism.dll", message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("nothing to speak with", message, StringComparison.Ordinal);
            Assert.Contains("start it again", message, StringComparison.Ordinal);
        }

        /// <summary>The start-up code opens a real window, so its order is read from the source: the log is
        /// open and says why, and only then is there a box that points at it.</summary>
        [Fact]
        public void TheLogIsOpenBeforeTheBox()
        {
            string globals = Source("globals.vb");
            int opened = globals.IndexOf("ReportTraceTransition(TraceCoordinator.Begin(BootTraceFileName, bootLevel", StringComparison.Ordinal);
            int why = globals.IndexOf("Radios.ScreenReaderOutput.TraceBackend()", opened, StringComparison.Ordinal);
            int box = globals.IndexOf("DiagnosticLogOpened?.Invoke()", opened, StringComparison.Ordinal);
            Assert.True(opened > 0 && why > opened && box > why);

            string startup = Source("ApplicationEvents.vb");
            int wired = startup.IndexOf("DiagnosticLogOpened = AddressOf ShowSpeechFailureBoxIfNeeded", StringComparison.Ordinal);
            int logs = startup.IndexOf("            InitializeApplication()\n", StringComparison.Ordinal);
            Assert.True(wired > 0 && logs > wired);
            Assert.Equal(2, startup.Split("ShowSpeechFailureBoxIfNeeded()").Length);   // its own line, and no call of its own
        }

        private static string Source(params string[] path)
        {
            var folder = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
            while (folder != null && !System.IO.File.Exists(System.IO.Path.Combine(folder.FullName, "JJFlexRadio.sln"))) folder = folder.Parent;
            Assert.NotNull(folder);
            return System.IO.File.ReadAllText(System.IO.Path.Combine(folder!.FullName, System.IO.Path.Combine(path))).Replace("\r\n", "\n", StringComparison.Ordinal);
        }
    }
}
