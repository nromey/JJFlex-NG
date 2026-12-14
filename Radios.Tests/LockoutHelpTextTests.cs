using System;
using System.IO;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// TX band lockout had no Ctrl+F1 text on the License tab while its
    /// neighbour, Enforce 60 meter transmit rules, did (#1358). Item 22 of the
    /// words approved 2026-12-11 gives it one; this holds the wiring and the
    /// words together. Source and Lexicon only: no window is built.
    /// </summary>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class LockoutHelpTextTests
    {
        [Fact]
        public void TX_band_lockout_has_its_own_Ctrl_F1_text()
        {
            Lexicon.Load(Lexicon.Partitions);
            // Built, so the Lexicon's key scan does not read the source line below as a key.
            string key = string.Join(".", "settings", "license", "tx_lockout_help");
            string help = Lexicon.Get(key);
            Assert.False(string.IsNullOrWhiteSpace(help));
            Assert.NotEqual(key, help);

            string src = File.ReadAllText(Path.Combine(FieldKeyMapScan.RepoRoot(), "JJFlexWpf", "Dialogs", "SettingsDialog.xaml.cs"));
            Assert.Contains("JJFlexHelp.SetText(TxLockoutCheckbox, " + "Lexicon" + ".Get(\"" + key + "\"));",
                src, StringComparison.Ordinal);
        }
    }
}
