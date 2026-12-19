using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// The Signal strength unit control's Ctrl+F1 help no longer sends the
    /// reader to the retired Operations menu, and the chord it names is the
    /// chord the key inventory gives the S-meter's unit. Read from source: the
    /// control is on the Per-radio settings tab of the Settings dialog, which
    /// this project does not build.
    /// </summary>
    public sealed class SmeterUnitHelpRouteTests
    {
        private static string Read(params string[] parts)
        {
            string path = Path.Combine(IntegrationPassTree.Root, Path.Combine(parts));
            Assert.True(File.Exists(path), path + " has moved; this rule is scanning nothing.");
            return File.ReadAllText(path);
        }

        private static string ComboHelp()
        {
            string xaml = Read("JJFlexWpf", "Dialogs", "SettingsDialog.xaml");
            int at = xaml.IndexOf("x:Name=\"RadioProfileSmeterUnitsCombo\"", StringComparison.Ordinal);
            Assert.True(at > 0, "the Signal strength unit combo has moved");
            int end = xaml.IndexOf('>', at);
            Match help = Regex.Match(xaml.Substring(at, end - at), "local:JJFlexHelp\\.Text=\"([^\"]*)\"");
            Assert.True(help.Success, "the Signal strength unit combo has no Ctrl+F1 text");
            return help.Groups[1].Value;
        }

        [Fact]
        public void The_combos_help_names_no_retired_menu()
        {
            string help = ComboHelp();
            Assert.DoesNotContain("Operations", help, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Per-radio settings", help, StringComparison.Ordinal);
        }

        [Fact]
        public void The_chord_the_help_names_is_the_inventorys_chord_for_the_unit()
        {
            Assert.Contains("Ctrl+J then Ctrl+S", ComboHelp(), StringComparison.Ordinal);
            string inventory = Read("JJFlexWpf", "KeyInventory.cs");
            Assert.Matches(new Regex("new\\(\"Leader\", \"JJ key\", \"Ctrl\\+J, Ctrl\\+S\",\\s*\"Switch the S-meter between S-units and dBm"), inventory);
        }

        [Fact]
        public void The_code_comments_name_no_retired_menu_as_a_live_route()
        {
            string cs = Read("JJFlexWpf", "Dialogs", "SettingsDialog.RadioProfile.cs");
            Assert.DoesNotContain("the Operations menu write", cs, StringComparison.Ordinal);
            Assert.DoesNotContain("the leader chord and the Operations menu", cs, StringComparison.Ordinal);
        }
    }
}
