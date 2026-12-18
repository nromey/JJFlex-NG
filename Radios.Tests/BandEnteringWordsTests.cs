using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1415: the band notice reads "Entering the 10 meter band", with the
    /// article, at every verbosity. Its key keeps its name, so every caller
    /// changes with it.
    /// </summary>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class BandEnteringWordsTests
    {
        [Fact]
        public void The_band_notice_says_entering_the_band()
        {
            Assert.Equal("Entering the 10 meter band", Lexicon.Get("settings.band.entering", ("band", "10 meter")));
        }
    }
}
