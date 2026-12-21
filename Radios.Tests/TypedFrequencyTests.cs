using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// The one reader of a typed frequency (#1429 step 6, design 8, Q15):
    /// what it reads, what it refuses, and that every door that takes a
    /// typed frequency reads through it rather than keeping a reader of its
    /// own. Pure, no window.
    /// </summary>
    public sealed class TypedFrequencyTests
    {
        [Theory]
        // Digits alone are kilohertz.
        [InlineData("14225", 14_225_000UL)]
        [InlineData("7150", 7_150_000UL)]
        [InlineData("50313", 50_313_000UL)]
        [InlineData("136", 136_000UL)]
        // One point is megahertz; the digits not typed after it are zeros (Q7).
        [InlineData("14.225", 14_225_000UL)]
        [InlineData("14.25", 14_250_000UL)]
        [InlineData("7.0", 7_000_000UL)]
        [InlineData("7.074000", 7_074_000UL)]
        [InlineData("0.5", 500_000UL)]
        [InlineData("144.2", 144_200_000UL)]
        // Two points: megahertz, kilohertz, hertz, each padded on the right.
        [InlineData("14.225.000", 14_225_000UL)]
        [InlineData("3.573.100", 3_573_100UL)]
        [InlineData("14.225.5", 14_225_500UL)]
        // Commas group thousands of kilohertz, before the point (2026-10-25).
        [InlineData("14,225", 14_225_000UL)]
        [InlineData("14,225.000", 14_225_000UL)]
        [InlineData("14,225.5", 14_225_500UL)]
        [InlineData("7,074", 7_074_000UL)]
        [InlineData("144,200", 144_200_000UL)]
        // Spaces are the operator's.
        [InlineData("  14.250  ", 14_250_000UL)]
        [InlineData("14 225", 14_225_000UL)]
        // The top of what the field shows.
        [InlineData("999.999.999", 999_999_999UL)]
        // The old short forms, each with one reading (Noel's J6, "B", 2026-12-18).
        [InlineData("14.25.0", 14_250_000UL)]      // as the Station Conditions reader had it
        [InlineData("14.21.000", 14_210_000UL)]
        [InlineData("7.0.1", 7_000_100UL)]
        [InlineData(".250", 250_000UL)]            // a leading point: no megahertz
        [InlineData(".5", 500_000UL)]
        [InlineData("14.", 14_000_000UL)]          // a trailing point: nothing to add
        [InlineData("14,225.", 14_225_000UL)]
        [InlineData("00014.225", 14_225_000UL)]    // leading zeros change nothing
        [InlineData("00014225", 14_225_000UL)]
        [InlineData("0014,225", 14_225_000UL)]
        [InlineData("00014.225.500", 14_225_500UL)]
        [InlineData("000.5", 500_000UL)]
        [InlineData("0,225", 225_000UL)]
        public void A_frequency_an_operator_would_type_is_read(string typed, ulong hz)
        {
            Assert.True(TypedFrequency.TryRead(typed, out ulong got), typed);
            Assert.Equal(hz, got);
            Assert.Equal(hz.ToString("D11"), TypedFrequency.ForRadio(typed));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("twenty metres")]
        [InlineData("cqtest")]           // a word for the Ctrl+F box, not a frequency (Q17)
        [InlineData(".")]                // a point with no digit is not a number
        [InlineData("14..2")]            // an empty group inside a number is refused, never guessed
        [InlineData("14.250.")]
        [InlineData(".225.500")]
        [InlineData("14.225.")]
        [InlineData("14.250.000.1")]     // four groups is not a frequency
        [InlineData("14.2500000")]       // more than six decimal places of megahertz
        [InlineData("14.250.0000")]      // a hertz group wider than three digits
        [InlineData("14.2500.000")]      // a kilohertz group wider than three digits
        [InlineData("14.225,5")]         // a comma after the point
        [InlineData("1,4225")]           // a malformed group of thousands (J6: stays refused)
        [InlineData("14,25")]
        [InlineData("0014,25")]          // leading zeros do not rescue a bad group
        [InlineData(",225")]
        [InlineData("14,225.5.1")]       // a grouped number has one point at most
        [InlineData("14,225.5000")]      // and three decimals (hertz) at most
        [InlineData("-14.225")]
        [InlineData("1e3")]
        [InlineData("0")]
        [InlineData("0.0")]
        [InlineData("0000")]             // zeros alone are still zero
        [InlineData(".0")]
        [InlineData("00.000.000")]
        [InlineData("14.2250000")]       // extra decimals stay refused (J6), leading zeros or not
        [InlineData("00014.2250000")]
        [InlineData("1000.0")]           // the field cannot show 1,000 MHz
        [InlineData("1,000,000")]        // a gigahertz, grouping or not
        [InlineData("1000000")]
        [InlineData("14225.000")]        // ungrouped, read as megahertz: too high
        public void Anything_that_is_not_a_frequency_is_refused_rather_than_guessed(string? typed)
        {
            Assert.False(TypedFrequency.TryRead(typed, out ulong got), typed ?? "null");
            Assert.Equal(0UL, got);
            Assert.Null(TypedFrequency.ForRadio(typed));
        }

        /// <summary>
        /// The field's old floor of 100 kHz was its own; the Ctrl+F box had
        /// none. The one reader leaves the low end to the radio, whose answer
        /// is spoken truthfully (design 8).
        /// </summary>
        [Fact]
        public void A_low_frequency_is_left_to_the_radio_to_answer()
        {
            Assert.True(TypedFrequency.TryRead("50", out ulong hz));
            Assert.Equal(50_000UL, hz);
        }

        // ---------------- the ceiling is the caller's (J6) ----------------

        /// <summary>
        /// The Ctrl+F box, scans and log import and export read up to the
        /// eleven digits their old reader took (J6: the 1,000 MHz ceiling is
        /// not part of the ruling), so a transverter's frequency still reads.
        /// </summary>
        [Theory]
        [InlineData("1296.1", 1_296_100_000UL)]
        [InlineData("10368.100.000", 10_368_100_000UL)]
        [InlineData("14225.000", 14_225_000_000UL)]   // five digits of megahertz, as the old box took
        [InlineData("1,296,100", 1_296_100_000UL)]
        [InlineData("1000.0", 1_000_000_000UL)]
        [InlineData("99999.999999", 99_999_999_999UL)]
        [InlineData("00014.225", 14_225_000UL)]
        [InlineData("14.25.0", 14_250_000UL)]
        public void The_ctrl_f_box_scans_and_log_files_read_what_they_always_took(string typed, ulong hz)
        {
            if (hz >= TypedFrequency.CeilingHz) Assert.False(TypedFrequency.TryRead(typed, out _), typed);   // the field still cannot show it
            Assert.True(TypedFrequency.TryRead(typed, out ulong got, TypedFrequency.OldCtrlFCeilingHz), typed);
            Assert.Equal(hz, got);
            Assert.Equal(hz.ToString("D11"), TypedFrequency.ForRadio(typed, TypedFrequency.OldCtrlFCeilingHz));
        }

        [Theory]
        [InlineData("100000.0")]            // twelve digits: the old box refused it
        [InlineData("100,000,000")]
        [InlineData("1,4225")]
        [InlineData("14.2250000")]
        [InlineData("0")]
        public void The_ctrl_f_box_still_refuses_what_it_always_refused(string typed)
        {
            Assert.False(TypedFrequency.TryRead(typed, out ulong got, TypedFrequency.OldCtrlFCeilingHz), typed);
            Assert.Equal(0UL, got);
            Assert.Null(TypedFrequency.ForRadio(typed, TypedFrequency.OldCtrlFCeilingHz));
        }

        /// <summary>
        /// The memory editor and the Fix tool read through Station Conditions,
        /// which had no ceiling; only a number too large to hold is refused.
        /// </summary>
        [Fact]
        public void With_no_ceiling_only_a_number_too_large_to_hold_is_refused()
        {
            Assert.True(TypedFrequency.TryRead("241000.000", out ulong hz, TypedFrequency.NoCeiling));
            Assert.Equal(241_000_000_000UL, hz);
            Assert.True(TypedFrequency.TryRead("9999999999999999", out hz, TypedFrequency.NoCeiling));
            Assert.Equal(9_999_999_999_999_999_000UL, hz);
            Assert.False(TypedFrequency.TryRead("99999999999999.9", out hz, TypedFrequency.NoCeiling));   // would overflow
            Assert.Equal(0UL, hz);
            Assert.False(TypedFrequency.TryRead("1,4225", out _, TypedFrequency.NoCeiling));
        }

        // ---------------- every door reads through it ----------------

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        private static string Read(params string[] path) => File.ReadAllText(Path.Combine(new[] { RepoRoot() }.Concat(path).ToArray()));

        [Fact]
        public void The_ctrl_f_box_reads_through_the_one_reader()
        {
            string globals = Read("globals.vb");
            int at = globals.IndexOf("Friend Function FormatFreqForRadio(", StringComparison.Ordinal);
            Assert.True(at >= 0, "FormatFreqForRadio is gone; the Ctrl+F box must still read through TypedFrequency");
            int end = globals.IndexOf("End Function", at, StringComparison.Ordinal);
            string body = globals.Substring(at, end - at);
            // Up to the eleven digits the box always took (J6).
            Assert.Contains("Radios.TypedFrequency.ForRadio(str, Radios.TypedFrequency.OldCtrlFCeilingHz)", body);
            Assert.DoesNotContain("Split(", body);
        }

        [Fact]
        public void The_cleared_field_reads_through_the_one_reader()
        {
            string handlers = Read("JJFlexWpf", "FreqOutHandlers.cs");
            Assert.Contains("ReadTyped = text => Radios.TypedFrequency.TryRead(text, out ulong hz) ? hz : null", handlers);
            Assert.DoesNotContain("ParseQuickTypeFreq", handlers);
        }

        [Fact]
        public void The_station_conditions_reader_and_the_notch_box_read_through_the_one_reader()
        {
            string station = Read("Radios", "ChainChecks", "StationConditions.cs");
            int at = station.IndexOf("public static bool TryParse(string text, out ulong hz)", StringComparison.Ordinal);
            Assert.True(at >= 0);
            string body = station.Substring(at, Math.Min(400, station.Length - at));
            // With no ceiling, as the Station Conditions reader had none (J6).
            Assert.Contains("TypedFrequency.TryRead(text, out hz, Radios.TypedFrequency.NoCeiling)", body);

            string tnf = Read("JJFlexWpf", "Dialogs", "TNFDialog.xaml.cs");
            Assert.Contains("Radios.TypedFrequency.TryRead(text, out ulong hz)", tnf);
            Assert.DoesNotContain("ParseQuickTypeFreq", tnf);
        }

        // ---------------- one truth about the answer (design 8, Q15) ----------------

        private static string Between(string text, string start, string end)
        {
            int a = text.IndexOf(start, StringComparison.Ordinal);
            Assert.True(a >= 0, "not found: " + start);
            int b = text.IndexOf(end, a + start.Length, StringComparison.Ordinal);
            Assert.True(b > a, "not found after it: " + end);
            return text.Substring(a, b - a);
        }

        /// <summary>
        /// The Ctrl+F box sends its frequency through the path that waits for
        /// the radio's answer, as the field does; nothing says "Tuned to"
        /// before the radio has answered.
        /// </summary>
        [Fact]
        public void The_ctrl_f_box_waits_for_the_radio_before_it_says_anything()
        {
            string globals = Read("globals.vb");
            string box = Between(globals, ".WriteFreq = Sub()", ".GotoReceive = Sub()");
            Assert.Contains("handlers.TuneTypedFrequency(CULng(input))", box);
            Assert.DoesNotContain("WriteFreq(input)", box);
            Assert.DoesNotContain("ConfirmTone", box);
            Assert.DoesNotContain("Friend Function WriteFreq(", globals);
            Assert.DoesNotContain("connect.tune.tuned_to", globals);

            string handlers = Read("JJFlexWpf", "FreqOutHandlers.cs");
            // The box tunes the receive slice, as it did before step 6 (the
            // steps 6 to 8 repair round, the entry check's blocker 1).
            Assert.Contains("public void TuneTypedFrequency(ulong freqHz) => SendTypedTune(freqHz, FlexBase.TuneTarget.Receive);", handlers);
        }

        /// <summary>
        /// The Logging pane tunes through the one Home tuning path and opens the
        /// Ctrl+F box itself; it writes the radio's frequency nowhere.
        /// </summary>
        [Fact]
        public void The_logging_pane_tunes_through_the_one_path_and_the_one_box()
        {
            string window = Read("JJFlexWpf", "MainWindow.xaml.cs");
            string wiring = Between(window, "private void WireLoggingRadioPane()", "/// Show the WPF RadioInfoDialog");
            // The pane tunes the receive slice it shows (the steps 6 to 8 repair
            // round, the entry check's blocker 1; TuningDoorTargetTests drives it).
            Assert.Contains("pane.TuneByStep = (coarse, direction) => FreqHandlers?.TuneByStep(coarse, direction, FlexBase.TuneTarget.Receive);", wiring);
            Assert.Contains("pane.EnterFrequency = () => KeyCommandsRef?.Context.WriteFreq();", wiring);
            Assert.DoesNotContain("RigControl.RXFrequency =", wiring);   // no direct write to the radio
            Assert.DoesNotContain("FreqInputDialog", wiring);

            string pane = Read("JJFlexWpf", "Controls", "RadioPaneControl.xaml.cs");
            Assert.DoesNotContain("TuneStepList", pane);
            Assert.DoesNotContain("SetRXFrequency", pane);
            Assert.DoesNotContain("SetFrequencyManual", pane);
        }
    }
}
