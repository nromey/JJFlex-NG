using System;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1497: the run turned speech and sound off before any test. Asserted on the
    /// initializer's own record, because many tests turn render off themselves, so
    /// render being off now would prove nothing.
    /// </summary>
    public sealed class QuietRunTests
    {
        [Fact]
        public void This_run_turned_speech_and_sound_off_before_any_test()
            => Assert.True(QuietRun.Silenced, QuietRun.Failure ?? "the initializer never ran");

        /// <summary>
        /// What it is for: whichever test speaks first, the speech history keeps
        /// what was said. Run alone, this test is that first speaker.
        /// </summary>
        [Fact]
        public void The_speech_history_keeps_what_is_said()
        {
            string probe = "quiet run probe " + Guid.NewGuid().ToString("N");
            ScreenReaderOutput.Speak(probe, VerbosityLevel.Critical, true);
            Assert.Equal("diverted", ScreenReaderOutput.BackendName);
            Assert.Contains(probe, ScreenReaderOutput.RecentMessages);
        }
    }
}
