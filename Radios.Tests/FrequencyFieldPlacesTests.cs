using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// The Frequency field's nine digit places (design 4.1, #1429): where the
    /// cursor may rest, what each place is worth, what it is called, and what
    /// it holds when it shows nothing. Pure lookup, no window.
    /// </summary>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class FrequencyFieldPlacesTests : IDisposable
    {
        private readonly RadioConfigStaticsScope _scope = new(nameof(FrequencyFieldPlacesTests));

        public FrequencyFieldPlacesTests() => Lexicon.Load(Lexicon.Partitions);

        public void Dispose() => _scope.Dispose();

        [Fact]
        public void The_nine_places_skip_the_two_separators_and_the_unused_first_character()
        {
            Assert.Equal(new[] { 1, 2, 3, 5, 6, 7, 9, 10, 11 }, FrequencyFieldPlaces.Places.ToArray());
            Assert.Equal(1, FrequencyFieldPlaces.FirstPlace);
            Assert.Equal(11, FrequencyFieldPlaces.LastPlace);
            Assert.Equal(7, FrequencyFieldPlaces.KilohertzPlace);
            foreach (int separator in new[] { 0, 4, 8, 12, -1 })
                Assert.False(FrequencyFieldPlaces.IsPlace(separator), separator + " is not a place");
        }

        [Theory]
        [InlineData(1, 100_000_000UL)]
        [InlineData(2, 10_000_000UL)]
        [InlineData(3, 1_000_000UL)]
        [InlineData(5, 100_000UL)]
        [InlineData(6, 10_000UL)]
        [InlineData(7, 1_000UL)]
        [InlineData(9, 100UL)]
        [InlineData(10, 10UL)]
        [InlineData(11, 1UL)]
        public void Each_place_is_worth_its_power_of_ten_whatever_the_field_shows(int place, ulong hz)
        {
            Assert.Equal(hz, FrequencyFieldPlaces.PlaceValueHz(place));
        }

        /// <summary>
        /// The old reckoning counted the digits to the right of the cursor, so
        /// a blank leading place on 7.150.000 was called 10 megahertz whether
        /// it was the 10 or the 100 megahertz place. Position decides now.
        /// </summary>
        [Fact]
        public void A_blank_leading_place_is_named_by_its_position_not_by_the_digits_beside_it()
        {
            Assert.Equal("100 megahertz", FrequencyFieldPlaces.PlaceName(1));
            Assert.Equal("10 megahertz", FrequencyFieldPlaces.PlaceName(2));
            Assert.Equal("1 kilohertz", FrequencyFieldPlaces.PlaceName(7));
            Assert.Equal("1 hertz", FrequencyFieldPlaces.PlaceName(11));
            Assert.Null(FrequencyFieldPlaces.PlaceName(4));
        }

        [Fact]
        public void A_blank_place_holds_zero_and_a_written_place_its_digit()
        {
            const string text = "   7.150.000";
            Assert.Equal('0', FrequencyFieldPlaces.DigitAt(text, 1));
            Assert.Equal('0', FrequencyFieldPlaces.DigitAt(text, 2));
            Assert.Equal('7', FrequencyFieldPlaces.DigitAt(text, 3));
            Assert.Equal('5', FrequencyFieldPlaces.DigitAt(text, 6));
            Assert.Equal('0', FrequencyFieldPlaces.DigitAt("", 5));
        }

        [Fact]
        public void A_walk_steps_over_the_separators_and_says_when_it_would_leave_the_field()
        {
            Assert.Equal(5, FrequencyFieldPlaces.Next(3, +1));
            Assert.Equal(3, FrequencyFieldPlaces.Next(5, -1));
            Assert.Equal(9, FrequencyFieldPlaces.Next(7, +1));
            Assert.Equal(2, FrequencyFieldPlaces.Next(3, -1));
            Assert.Null(FrequencyFieldPlaces.Next(1, -1));
            Assert.Null(FrequencyFieldPlaces.Next(11, +1));
        }

        /// <summary>
        /// A caret that is somewhere other than a place (an old saved
        /// position, a click) is read as the place to its left, which is what
        /// the old count gave: the separator at 8 stepped 1 kilohertz.
        /// </summary>
        [Fact]
        public void A_caret_off_a_place_is_read_as_the_place_to_its_left()
        {
            Assert.Equal(7, FrequencyFieldPlaces.Snap(8));
            Assert.Equal(3, FrequencyFieldPlaces.Snap(4));
            Assert.Equal(1, FrequencyFieldPlaces.Snap(0));
            Assert.Equal(11, FrequencyFieldPlaces.Snap(40));
            Assert.Equal(6, FrequencyFieldPlaces.Snap(6));
        }

        // ────────────────────────────────────────────────────────────────
        //  Where the app uses them (source: the field's handler and the
        //  window's connect cannot run here without a radio)
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// Up and Down tune by the place under the cursor, by position. The
        /// old count of the digits to the right gave the blank 100 MHz place
        /// 10 MHz.
        /// </summary>
        [Fact]
        public void The_Frequency_fields_arrows_tune_by_the_places_value()
        {
            string body = SourceMember.CSharpBlock(Read("JJFlexWpf", "FreqOutHandlers.cs"),
                "public void AdjustFreq(FrequencyDisplay.DisplayField field, KeyEventArgs e)");
            Assert.Contains("FrequencyFieldPlaces.PlaceValueHz(Radios.FrequencyFieldPlaces.Snap(posInField))", body);
            Assert.DoesNotContain("digitsToRight", body);
            Assert.Contains("TuneFreq(step);", body);   // control: the arrows still tune by that step
        }

        /// <summary>
        /// Each time a radio connects the place goes back to 1 kHz, and only
        /// then: a re-raised power event is not a connect.
        /// </summary>
        [Fact]
        public void A_connect_resets_the_place_and_the_field_has_no_fixed_landing()
        {
            string window = Read("JJFlexWpf", "MainWindow.xaml.cs");
            string powerOn = SourceMember.CSharpBlock(window, "private void PowerNowOn()");
            Assert.Contains("if (wasOff) FreqOut.ResetFrequencyPlace();", powerOn);
            Assert.True(powerOn.IndexOf("FreqOut.ResetFrequencyPlace()", StringComparison.Ordinal)
                < powerOn.IndexOf("SetupFreqout();", StringComparison.Ordinal), "the reset must come before the row is rebuilt");

            string setup = SourceMember.CSharpBlock(window, "private void SetupFreqout()");
            string freqLine = setup.Split('\n').Single(l => l.Contains("DisplayField(\"Freq\"", StringComparison.Ordinal));
            Assert.DoesNotContain("DefaultCursorOffset", freqLine);
            Assert.Contains(setup.Split('\n'), l => l.Contains("DisplayField(\"RIT\"", StringComparison.Ordinal)
                && l.Contains("DefaultCursorOffset", StringComparison.Ordinal));   // control: the scan sees an offset where one is
        }

        private static string Read(params string[] parts) =>
            File.ReadAllText(Path.Combine(new[] { FieldKeyMapScan.RepoRoot() }.Concat(parts).ToArray())).Replace("\r\n", "\n");
    }
}
