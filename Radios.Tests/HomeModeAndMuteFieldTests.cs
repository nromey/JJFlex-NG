using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #753, ruled by Noel 2026-10-17 at the radio: Mode and Mute join the
    /// Modern Home slice row, readable by arrowing and changeable in place
    /// (one slice row for everyone since #1430).
    /// Mute was readable in Modern only by CHANGING it - the M universal key
    /// toggles - so learning the state cost two changes. The key-by-key
    /// reconciliation of each field's handler against the inventory is
    /// <see cref="FieldKeyMapTests"/>; this holds the rest from source: the
    /// fields exist in both setups, the Modern dispatch routes them, the
    /// display writes Mode, and Mode changes go through the existing
    /// mode-change path and never a write of their own.
    /// </summary>
    public sealed class HomeModeAndMuteFieldTests
    {
        private static string Source(string file) =>
            File.ReadAllText(Path.Combine(FieldKeyMapScan.RepoRoot(), file));

        private static string Body(string source, string signature) =>
            SourceMember.CSharpBlock(source, signature);

        // Rewritten for the one slice row (#1430): these held the Mode, Mute
        // and Volume fields in BOTH setups and in the Modern dispatch block.
        // There is one setup and one dispatch now, and the same facts hold
        // there: Mode after S Meter, Mute then Volume at the end of the row,
        // each routed to its own handler.

        [Fact]
        public void The_one_slice_row_carries_Mode_and_Mute()
        {
            string main = Source("JJFlexWpf/MainWindow.xaml.cs");
            string row = Body(main, "private void SetupFreqout()");

            Assert.Contains("new FrequencyDisplay.DisplayField(\"Mode\"", row);
            Assert.Contains("new FrequencyDisplay.DisplayField(\"Mute\"", row);
            Assert.Contains("HelpItemsFor(\"Mode\")", row);
            Assert.Contains("HelpItemsFor(\"Mute\")", row);
            Assert.DoesNotContain("private void SetupFreqoutModern()", main);
            Assert.DoesNotContain("private void SetupFreqoutClassic()", main);

            // After S Meter, so the Freq to S Meter path is uninterrupted.
            Assert.True(row.IndexOf("DisplayField(\"SMeter\"", StringComparison.Ordinal)
                < row.IndexOf("DisplayField(\"Mode\"", StringComparison.Ordinal));
        }

        [Fact]
        public void The_one_dispatch_routes_both_fields_to_their_handlers()
        {
            string dispatch = Body(Source("JJFlexWpf/MainWindow.xaml.cs"),
                "private void FreqOut_FieldKeyDown(FrequencyDisplay.DisplayField field, System.Windows.Input.KeyEventArgs e)");
            Assert.DoesNotContain("UIMode.Modern", dispatch);

            Assert.Contains("case \"Mode\":", dispatch);
            Assert.Contains("_freqOutHandlers.AdjustMode(field, e);", dispatch);
            Assert.Contains("case \"Mute\":", dispatch);
            Assert.Contains("_freqOutHandlers.AdjustMute(field, e);", dispatch);
        }

        [Fact]
        public void The_Mode_field_shows_the_mode_and_changes_it_through_CycleMode()
        {
            string main = Source("JJFlexWpf/MainWindow.xaml.cs");
            Assert.Contains("FreqOut.Write(\"Mode\", RigControl.ReceiveSliceMode ?? \"\");", main);

            string handler = Body(Source("JJFlexWpf/FreqOutHandlers.cs"),
                "public void AdjustMode(FrequencyDisplay.DisplayField field, KeyEventArgs e)");
            Assert.Contains("_window.CycleMode(1);", handler);
            Assert.Contains("_window.CycleMode(-1);", handler);
            // Never a raw write: the existing path owns the mode list and the
            // spoken answer.
            Assert.DoesNotContain(".Mode =", handler);
            Assert.DoesNotContain("SendCommand", handler);

            string display = Source("JJFlexWpf/Controls/FrequencyDisplay.xaml.cs");
            Assert.Contains("\"Mode\" => Radios.Lexicon", display);
        }

        [Fact]
        public void Volume_ends_the_row_right_after_Mute_routed_to_its_handler()
        {
            // Noel's bench ruling, 2026-10-25 19:35: Volume right after Mute,
            // the end of the row. Up and Down ride AdjustVolume, the one volume
            // field handler there is; the field reads the level that
            // ShowFrequency writes into it.
            string main = Source("JJFlexWpf/MainWindow.xaml.cs");
            string row = Body(main, "private void SetupFreqout()");
            Assert.Contains("new FrequencyDisplay.DisplayField(\"Volume\"", row);
            Assert.Contains("HelpItemsFor(\"Volume\")", row);
            int mute = row.IndexOf("DisplayField(\"Mute\"", StringComparison.Ordinal);
            int volume = row.IndexOf("DisplayField(\"Volume\"", StringComparison.Ordinal);
            Assert.True(mute >= 0 && volume > mute, "Volume must come after Mute");
            Assert.True(row.IndexOf("DisplayField(", volume + 1, StringComparison.Ordinal) < 0,
                "nothing may sit between Mute and Volume or after Volume: it is the end of the row");

            string dispatch = Body(main,
                "private void FreqOut_FieldKeyDown(FrequencyDisplay.DisplayField field, System.Windows.Input.KeyEventArgs e)");
            Assert.Contains("case \"Volume\":", dispatch);
            Assert.Contains("_freqOutHandlers.AdjustVolume(field, e);", dispatch);

            Assert.Contains("FreqOut.Write(\"Volume\", vol.ToString());", main);
            Assert.DoesNotContain("Volume field (Classic only)", Source("JJFlexWpf/KeyInventory.cs"));
        }

        [Fact]
        public void The_inventory_no_longer_calls_Mute_Classic_only()
        {
            string inventory = Source("JJFlexWpf/KeyInventory.cs");
            Assert.DoesNotContain("Mute field (Classic only)", inventory);
            Assert.True(inventory.Split('\n').Count(l => l.Contains("new(\"Mode\", \"Mode field\"", StringComparison.Ordinal)) >= 2,
                "the Mode field declares fewer than two key rows");
        }
    }
}
