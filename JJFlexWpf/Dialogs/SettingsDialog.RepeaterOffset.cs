using System.Windows.Automation;
using Radios;

namespace JJFlexWpf.Dialogs
{
    /// <summary>
    /// Settings, Accessibility, "Speak offset in" (#1288): the unit Home's
    /// Offset field speaks a repeater offset's size in, kilohertz or megahertz.
    /// </summary>
    /// <remarks>
    /// Ruled by Noel 2026-11-24 (decision 3): <i>"Setting could be 'speak
    /// offset in (khz, mhz)'."</i> Kept in the operator's accessibility file
    /// beside the slice field settings, and committed with them, so the tab
    /// saves or does not save together. The size is always typed in kilohertz;
    /// this governs only what is said. The words are in the Lexicon, approved 2026-12-11.
    /// </remarks>
    public partial class SettingsDialog
    {
        /// <summary>Header, choices and names from the Lexicon, and the saved choice.</summary>
        private void LoadRepeaterOffsetUnit()
        {
            string label = Lexicon.Get("settings.offset.speak_in_label");
            RepeaterOffsetUnitGroup.Header = label;
            AutomationProperties.SetName(RepeaterOffsetUnitGroup, label);
            string khz = Lexicon.Get("settings.offset.speak_in_kilohertz");
            string mhz = Lexicon.Get("settings.offset.speak_in_megahertz");
            RepeaterOffsetKilohertzRadio.Content = khz;
            AutomationProperties.SetName(RepeaterOffsetKilohertzRadio, khz);
            RepeaterOffsetMegahertzRadio.Content = mhz;
            AutomationProperties.SetName(RepeaterOffsetMegahertzRadio, mhz);
            if (AccessibilityConfig.Current.RepeaterOffsetSpokenIn == RepeaterOffsetUnit.Megahertz)
                RepeaterOffsetMegahertzRadio.IsChecked = true;
            else
                RepeaterOffsetKilohertzRadio.IsChecked = true;
        }

        /// <summary>The choice shown; kilohertz unless megahertz is checked.</summary>
        private RepeaterOffsetUnit SelectedRepeaterOffsetUnit() =>
            RepeaterOffsetMegahertzRadio?.IsChecked == true ? RepeaterOffsetUnit.Megahertz : RepeaterOffsetUnit.Kilohertz;
    }
}
