using System;
using System.Linq;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// Noel's ruling, 2026-10-25 20:51: "I'd allow it to work anywhere if it
    /// applies i.e. if it's in the correct tuning mode. In classic mode, it'd
    /// say shift s does nothing." It applied in Modern tuning only, and so in
    /// Classic it fell to the dead-key answer. The tuning modes went with
    /// #1430 (ruled 2026-12-16), every operator has the two steps, so it
    /// applies everywhere: Shift+S speaks both step sizes from any Home field.
    /// These were rewritten on purpose from the two-mode form.
    /// MenuShortcutAgreementTests holds the menu's "Speak Current Step,
    /// Shift+S" to this same branch.
    /// </summary>
    /// <remarks>
    /// From source and the field-map scan, because the handlers need a WPF key
    /// event. Pressing Shift+S on S Meter is the bench's.
    /// </remarks>
    public sealed class HomeShiftSStepsTests
    {
        private static string Body(string source, string signature) =>
            SourceMember.CSharpBlock(source, signature);

        [Fact]
        public void Shift_S_is_a_universal_Home_key_with_no_mode_test()
        {
            string src = FieldKeyMapScan.ReadSource(FieldKeyMapScan.HandlersFile);
            string universal = Body(src, "private bool TryHandleUniversalHomeKey(KeyEventArgs e, bool numberEntryActive = false)");
            const string branch = "if (key == Key.S && Keyboard.Modifiers == ModifierKeys.Shift)";
            int at = universal.IndexOf(branch, StringComparison.Ordinal);
            Assert.True(at >= 0, "Shift+S is no longer a universal Home key");
            Assert.Contains("SpeakCurrentStepFromMenu();", SourceMember.CSharpAt(universal, at));
            Assert.DoesNotContain("IsModernMode", universal);

            // One home: the Frequency field keeps no copy of its own.
            string freq = Body(src, "public void AdjustFreq(FrequencyDisplay.DisplayField field, KeyEventArgs e)");
            Assert.DoesNotContain("key == Key.S && Keyboard.Modifiers == ModifierKeys.Shift", freq);
            Assert.Contains("TryHandleUniversalHomeKey(e, numberEntryActive: _inQuickType);", freq);
        }

        [Fact]
        public void Every_field_claims_Shift_S_and_none_behind_a_state()
        {
            // The scan saw the claim gated by the window's tuning mode on every
            // field until #1430; ungated now, on every field.
            var fields = FieldKeyMapScan.ScanRepository().Fields;
            Assert.True(fields.Count >= 15);
            foreach (var f in fields)
                Assert.Contains(f.Claims, c => c.Binding.Display == "Shift+S" && !c.StateGated);

            string inventory = FieldKeyMapScan.ReadSource(FieldKeyMapScan.InventoryFile);
            Assert.Contains("new(\"Home\", \"Any Home field\", \"Shift+S\"", inventory);
            // The Frequency field keeps its own row too (orchestrator, 2026-10-25): its help reads the step values beside it.
            Assert.Contains("new(\"Freq\", \"Frequency field\", \"Shift+S\"", inventory);
        }
    }
}
