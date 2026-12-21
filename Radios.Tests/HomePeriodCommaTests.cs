using System;
using System.Linq;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// Period creates a slice and comma releases one, from every field on the
    /// Home slice row (Noel, 2026-10-25 19:31), except the Frequency field,
    /// where they do nothing (ruled by Noel 2026-12-16 17:23, correcting the
    /// #1429 design's 4.9): they are not slice keys there and not number keys.
    /// The cleared field, a later step, is the one place on Frequency where a
    /// period is the decimal point.
    /// </summary>
    /// <remarks>
    /// Read from source, with the same Roslyn scan <see cref="FieldKeyMapTests"/>
    /// uses, because the handlers take a WPF <c>KeyEventArgs</c> and this suite
    /// builds no window. Neither replaces pressing period on S Meter and on
    /// Frequency at the bench.
    /// </remarks>
    public sealed class HomePeriodCommaTests
    {
        private const string Handlers = "JJFlexWpf/FreqOutHandlers.cs";
        private const string FreqHandler = "public void AdjustFreq(FrequencyDisplay.DisplayField field, KeyEventArgs e)";

        private static string Body(string source, string signature) =>
            SourceMember.CSharpBlock(source, signature);

        [Fact]
        public void A_period_or_comma_on_any_other_slice_row_field_is_a_slice_key_S_Meter_included()
        {
            var result = FieldKeyMapScan.ScanRepository();
            Assert.Contains(result.Fields, f => f.FieldKey == "SMeter");
            Assert.True(result.Fields.Count >= 15, "only " + result.Fields.Count + " Home fields scanned");

            foreach (var field in result.Fields.Where(f => f.FieldKey != "Freq"))
            {
                // Ungated, and the universal keys' claim: the slice create and release.
                Assert.True(field.Claims.Any(c => c.Binding.Display == "." && !c.StateGated && c.Method == "TryHandleUniversalHomeKey"),
                    field.Where + " does not take a bare period as a slice key");
                Assert.True(field.Claims.Any(c => c.Binding.Display == "," && !c.StateGated && c.Method == "TryHandleUniversalHomeKey"),
                    field.Where + " does not take a bare comma as a slice key");
            }

            string universal = Body(FieldKeyMapScan.ReadSource(Handlers), "private bool TryHandleUniversalHomeKey(KeyEventArgs e)");
            int period = universal.IndexOf("if (ch == '.')", StringComparison.Ordinal);
            int comma = universal.IndexOf("if (ch == ',')", StringComparison.Ordinal);
            Assert.True(period >= 0 && comma > period, "the universal period and comma have moved");
            Assert.True(universal.IndexOf("CreateSliceAndAnnounce();", period, StringComparison.Ordinal) < comma,
                "the universal period does not create a slice");
            Assert.Contains("ReleaseActiveSliceAndAnnounce();", universal.Substring(comma));
        }

        /// <summary>
        /// On Frequency the field takes both keys itself, before the universal
        /// keys can, and hands them only to the typed change, which does
        /// nothing with them outside the cleared field
        /// (FrequencyFieldClearTests holds that).
        /// </summary>
        [Fact]
        public void On_Frequency_period_and_comma_do_nothing()
        {
            string body = Body(FieldKeyMapScan.ReadSource(Handlers), FreqHandler);
            const string take = "if (ch == '.' || ch == ',')\n        {\n            Entry.Punctuation(ch);\n            e.Handled = true;\n            return;\n        }";
            int taken = body.Replace("\r\n", "\n").IndexOf(take, StringComparison.Ordinal);
            Assert.True(taken >= 0, "the Frequency field no longer takes period and comma to do nothing");
            int universal = body.Replace("\r\n", "\n").IndexOf("TryHandleUniversalHomeKey(e);", StringComparison.Ordinal);
            Assert.True(universal > taken, "the universal slice keys run before the Frequency field takes period and comma");

            var freq = FieldKeyMapScan.ScanRepository().Fields.Single(f => f.FieldKey == "Freq");
            Assert.Contains(freq.Claims, c => c.Binding.Display == "." && !c.StateGated && c.Method == "AdjustFreq");
            Assert.DoesNotContain("numberEntryActive", FieldKeyMapScan.ReadSource(Handlers));
        }

        [Fact]
        public void Leaving_the_Frequency_field_cancels_a_typed_change()
        {
            // Q8, ruled by Noel 2026-12-16 17:30. The decision is held in
            // FrequencyFieldEntryTests; this holds the wiring, which needs a
            // window to run.
            string display = FieldKeyMapScan.ReadSource("JJFlexWpf/Controls/FrequencyDisplay.xaml.cs");
            string preview = Body(display, "private void DisplayBox_PreviewKeyDown(object sender, KeyEventArgs e)");
            Assert.Contains("RouteKey(e);", preview);
            Assert.Contains("FieldLeft?.Invoke(before, after);", preview);
            string lost = Body(display, "private void DisplayBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)");
            Assert.Contains("FieldLeft?.Invoke(field, null);", lost);
            // A pointer leaving the field is a departure too (repair round 1;
            // behaviour in JJFlexWpf.Tests/FrequencyPointerLeaveTests).
            Assert.Contains("FieldLeft?.Invoke(was, now);", Body(display, "private void NoteCaretField()"));
            Assert.Contains("LostKeyboardFocus=\"DisplayBox_LostKeyboardFocus\"",
                FieldKeyMapScan.ReadSource("JJFlexWpf/Controls/FrequencyDisplay.xaml"));

            Assert.Contains("FreqOut.FieldLeft += (from, to) => _freqOutHandlers?.FieldLeft(from.Key, to?.Key);",
                FieldKeyMapScan.ReadSource(FieldKeyMapScan.DispatchFile));

            string left = Body(FieldKeyMapScan.ReadSource(Handlers), "public void FieldLeft(string fromKey, string? toKey)");
            Assert.Contains("LeavingEndsNumberEntry(fromKey, toKey)", left);
            Assert.Contains("_entry.FieldLeft();", left);
        }

        [Fact]
        public void The_Slice_field_keeps_no_copy_of_its_own()
        {
            // One home for the pair. A second copy on the Slice field would
            // drift from the universal one.
            string slice = Body(FieldKeyMapScan.ReadSource(Handlers),
                "public void AdjustSlice(FrequencyDisplay.DisplayField field, KeyEventArgs e)");
            Assert.DoesNotContain("case '.':", slice);
            Assert.DoesNotContain("case ',':", slice);
            Assert.DoesNotContain("Rig.NewSlice()", slice);
            Assert.Contains("TryHandleUniversalHomeKey(e);", slice);
        }
    }
}
