using System;
using System.Collections.Generic;
using System.Text;

namespace Radios
{
    /// <summary>
    /// Composes the Ctrl+F1 explanation for the Home Frequency field (#184).
    ///
    /// The text leads with STATE — the digit under the cursor, which is the
    /// step plain Up and Down tune by, and the two step sizes Ctrl and Shift
    /// with the arrows tune by — then reads the field's key map, then the keys
    /// every Home field shares.
    ///
    /// <para>There were two key maps, Classic and Modern, and this text led
    /// with which was live and ended by naming the switch to the other. The
    /// tuning modes went with #1430 (ruled 2026-12-16: one tuning model, no
    /// setting, no way back), and the mode sentence and the switch sentence
    /// went with them.</para>
    ///
    /// SINGLE SOURCE: the key rows are passed in VERBATIM from
    /// KeyInventory (JJFlexWpf), the same table that drives the '?' handler,
    /// the per-field help dialog, the Keys dialog, the Command Finder and the
    /// exported key manifest. This class adds no key knowledge of its own —
    /// it may only say the live values. Writing a key name or a key meaning
    /// into this file (or its lexicon strings) would create the third
    /// hand-maintained copy of the map that #184 exists to prevent. See #274
    /// for what the second copy cost.
    ///
    /// Lives in Radios rather than JJFlexWpf so Radios.Tests can assert the
    /// assembled sentences directly — help resolution is a pure lookup and is
    /// tested without constructing a window.
    /// </summary>
    public static class TuningContextHelp
    {
        /// <summary>
        /// Assemble the spoken Ctrl+F1 answer for the Frequency field.
        /// </summary>
        /// <param name="chatty">True at Chatty verbosity. Chatty adds connective
        /// coaching; the key rows themselves are identical at every level,
        /// because the keys are what the operator asked for.</param>
        /// <param name="coarseStep">Spoken coarse step, e.g. "5 kilohertz".</param>
        /// <param name="fineStep">Spoken fine step, e.g. "100 hertz".</param>
        /// <param name="cursorStepName">Spoken name of the digit under the cursor,
        /// e.g. "1 kilohertz"; null omits the cursor from the sentence.</param>
        /// <param name="liveKeys">The field's map, verbatim inventory rows.</param>
        public static string ComposeFrequencyField(
            bool chatty,
            string coarseStep,
            string fineStep,
            string? cursorStepName,
            IReadOnlyList<(string Key, string Description)> liveKeys,
            string? anywhereInHome = null)
        {
            var sb = new StringBuilder();

            // State first: what plain Up and Down act on, and what Ctrl and
            // Shift with them act on. DRAFT wording (help.tuning.state_*),
            // awaiting Codex.
            if (!string.IsNullOrWhiteSpace(cursorStepName))
            {
                sb.Append(Lexicon.Get(
                    chatty ? "help.tuning.state_chatty" : "help.tuning.state_terse",
                    ("digit", cursorStepName), ("coarse", coarseStep), ("fine", fineStep)));
            }
            else
            {
                // Defensive: the cursor name should always resolve on the Freq
                // field, but a missing value must degrade to a true sentence,
                // not a sentence with a hole in it.
                sb.Append(Lexicon.Get(
                    chatty ? "help.tuning.steps_state_chatty" : "help.tuning.steps_state_terse",
                    ("coarse", coarseStep), ("fine", fineStep)));
            }

            // The field's map, one row per sentence, inventory text verbatim.
            foreach (var (key, description) in liveKeys)
            {
                sb.Append(' ').Append(Lexicon.Get("help.tuning.key_row",
                    ("key", key), ("description", description)));
            }

            // The keys every Home field shares, as the '?' key says them, so
            // Ctrl+F1 here names the same universal keys as on any other field.
            if (!string.IsNullOrWhiteSpace(anywhereInHome))
                sb.Append(' ').Append(anywhereInHome);

            // Chatty closes with the door to the rest of the field's keys.
            // Supplementary wayfinding, so it follows the verbosity doctrine:
            // hints live at Chatty.
            if (chatty)
                sb.Append(' ').Append(Lexicon.Get("help.tuning.more_keys"));

            return sb.ToString();
        }
    }
}
