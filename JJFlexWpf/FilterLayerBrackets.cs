using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Radios;

namespace JJFlexWpf
{
    /// <summary>
    /// The filter layer's bracket keys: what each one does on Home, done to
    /// the pair the layer is holding, so Escape puts a bracket's work back
    /// with everything else.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ruled by Noel 2026-10-21 06:37: "When you're in a layer, brackets
    /// shouldn't adjust filters unless you're in a layer that could adjust the
    /// filters ... a random layer shouldn't do filters." This is the one layer
    /// that does; every other layer refuses a bracket it does not bind.
    /// </para>
    /// <para>
    /// The grammar is Home's own (<see cref="FilterBracketKeys.Decide"/>), and
    /// every move is a step of one of the layer's targets, so the step, the
    /// ends, the spoken value and the undo are the arrows' own. The plain,
    /// Shift and Ctrl forms work on the filter the layer is on: receive, or
    /// transmit after T. Ctrl+Shift and Ctrl+Alt are the transmit edges, as
    /// they are everywhere.
    /// </para>
    /// </remarks>
    internal sealed class FilterLayerBrackets
    {
        private readonly IReadOnlyList<ValueTarget> _targets;
        private readonly Action<int> _stepPreset;
        private FilterEdge _held = FilterEdge.None;

        /// <param name="targets">The layer's targets, by their ids.</param>
        /// <param name="stepPreset">The next (+1) or previous (-1) receive preset.</param>
        internal FilterLayerBrackets(IReadOnlyList<ValueTarget> targets, Action<int> stepPreset)
        {
            _targets = targets;
            _stepPreset = stepPreset;
        }

        internal bool Handle(ValueSubLayer layer, Keys k)
        {
            Keys code = k & Keys.KeyCode;
            if (code != Keys.OemOpenBrackets && code != Keys.OemCloseBrackets) return false;

            bool close = code == Keys.OemCloseBrackets;
            bool shift = (k & Keys.Shift) != 0, ctrl = (k & Keys.Control) != 0, alt = (k & Keys.Alt) != 0;
            bool onTransmit = layer.CurrentGroup == "transmit";
            string side = onTransmit ? "tx" : "rx";
            var level = ScreenReaderOutput.CurrentVerbosity;

            bool Step(string id)
            {
                layer.Nudge(_targets.First(t => t.Id == id), close ? +1 : -1, fine: false);
                return true;
            }

            var decided = FilterBracketKeys.Decide(_held, close, shift, ctrl, alt);
            switch (decided.Action)
            {
                case BracketAction.Widen:
                    return Step(side + (close ? "-high" : "-low"));
                case BracketAction.Slide:
                    return Step(side + "-filter");
                case BracketAction.Squeeze:
                case BracketAction.Pull:
                    return Step(side + "-width");
                case BracketAction.MoveHeldEdge:
                    return Step(side + (_held == FilterEdge.Low ? "-low" : "-high"));
                case BracketAction.PresetCycle:
                    // The presets are receive filters; the transmit filter has none.
                    if (onTransmit) return false;
                    _stepPreset(close ? +1 : -1);
                    return true;
                case BracketAction.GrabEdge:
                    _held = decided.Edge;
                    EarconPlayer.FilterEdgeEnterTone();
                    Say(FilterBracketKeys.EntrySentence(decided.Edge, level));
                    return true;
                case BracketAction.SwitchEdge:
                    _held = decided.Edge;
                    Say(FilterBracketKeys.HeldSentence(decided.Edge));
                    return true;
                case BracketAction.RefusedWhileHeld:
                    Say(FilterBracketKeys.RefusalSentence(decided.Edge, decided.WouldHaveDone, level));
                    return true;
                case BracketAction.LeaveEdgeMode:
                    return LetGoOfEdge();
                default:
                    return ctrl && shift != alt && Step(shift ? "tx-low" : "tx-high");
            }
        }

        /// <summary>Let go of a held edge. False when none is held, so Escape goes on to cancel the layer.</summary>
        internal bool LetGoOfEdge()
        {
            if (_held == FilterEdge.None) return false;
            _held = FilterEdge.None;
            EarconPlayer.FilterEdgeExitTone();
            Say(FilterBracketKeys.OffSentence());
            return true;
        }

        private static void Say(string text) => ScreenReaderOutput.Speak(text, VerbosityLevel.Terse, true);
    }
}
