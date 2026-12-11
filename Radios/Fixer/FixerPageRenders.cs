using System;
using System.Diagnostics;
using System.Globalization;
using JJTrace;

namespace Radios.Fixer
{
    /// <summary>
    /// Which rendering of the Fix tool's page is on screen, and which run
    /// requests it may still make (#1376).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The defect this exists to end.</b> The page posts one message per
    /// activation of Run or Run this test again, and WebView2 delivers its
    /// messages one at a time, in order. So a second activation of the same
    /// control, posted before the first one's work began, is delivered only
    /// after the first message's handler has returned, and by then every guard
    /// that is up only WHILE something runs (a stage in progress, the transmit
    /// rules question on screen) has dropped. Codex replayed exactly that
    /// through the real run engine: the first message offered the rules
    /// question and was declined, the verdict turned Allowed while it was open,
    /// and the second message, the operator's own double press, ran a fresh
    /// check with no question and keyed after its countdown. A "No, do not
    /// transmit" was followed by a transmission.
    /// </para>
    /// <para>
    /// <b>The fix is identity, not timing.</b> The host stamps every render
    /// with a generation number (<see cref="BodyAttribute"/> on the page's
    /// body); the page's script sends it back as <see cref="WireField"/> on
    /// every message. A run request is admitted only when it comes from the
    /// render now on screen AND that render has not already started a run. A
    /// request with no stamp, an unreadable one, one from a render that has
    /// since been replaced, or a second one from a render whose run already
    /// started is refused, and the host traces it. The operator's genuine press
    /// on the page rendered with the result carries the new stamp, so it runs.
    /// </para>
    /// <para>
    /// <b>Run this test again's gate clearance rides the admission.</b> That
    /// kind clears the gate's once-per-stage charge (<see
    /// cref="FixerTransmitGate.AllowReRun"/>), which is the gate's only defence
    /// against a double fire of a stage that has transmitted. Clearing it for a
    /// message that is then refused would leave the gate open for nothing, so
    /// <see cref="TakeRun"/> calls the clearance the host hands it, and only for
    /// an admitted request.
    /// </para>
    /// <para>
    /// One per dialog, used on the dialog's own thread only: every message
    /// handler and every render runs there.
    /// </para>
    /// </remarks>
    public sealed class FixerPageRenders
    {
        /// <summary>The body attribute that carries the render's stamp.</summary>
        public const string BodyAttribute = "data-render";

        /// <summary>The message field the page's script sends the stamp back in.</summary>
        public const string WireField = "render";

        private long _shown;     // the stamp of the render on screen; 0 before the first
        private long _started;   // the stamp of the render whose run has started; 0 for none

        /// <summary>The stamp of the render on screen, 0 before the first.</summary>
        public long Shown => _shown;

        /// <summary>The stamp the next render must carry.</summary>
        public long Upcoming => _shown + 1;

        /// <summary>
        /// The host has put the render stamped <paramref name="stamp"/> on screen.
        /// Called only once the page was handed to the browser, so a render that
        /// failed leaves the page that is still showing usable. From now on every
        /// request from an earlier render is refused as replaced.
        /// </summary>
        public void Showing(long stamp)
        {
            if (stamp <= _shown)
                throw new ArgumentOutOfRangeException(nameof(stamp),
                    "a render's stamp must be newer than the one on screen (" + _shown + ")");
            _shown = stamp;
        }

        /// <summary>Why a run request was or was not admitted.</summary>
        public enum Admission
        {
            /// <summary>Not a run request at all; nothing was decided.</summary>
            NotARun = 0,
            /// <summary>From the render on screen, whose run had not started: run it.</summary>
            Admitted,
            /// <summary>The request carried no render stamp.</summary>
            NoIdentity,
            /// <summary>The stamp was not a render this host made.</summary>
            Unreadable,
            /// <summary>From a render that has since been replaced.</summary>
            Replaced,
            /// <summary>From the render on screen, which has already started a run.</summary>
            AlreadyStarted,
        }

        /// <summary>
        /// Decide a Run or Run this test again request from the page. On
        /// admission the render is marked as having started its run, and for
        /// Run this test again <paramref name="allowReRun"/> is called with its
        /// stage: the host passes <see cref="FixerTransmitGate.AllowReRun"/>, so
        /// the gate's once-per-stage charge is cleared for an admitted request
        /// and never for a refused one (null, for a host with no gate). A
        /// delegate rather than the gate itself, because this decides which
        /// request may run and keys nothing. A refusal is traced here
        /// (<see cref="RefusalTrace"/>) and changes nothing; the caller simply
        /// does not run it.
        /// </summary>
        public Admission TakeRun(FixerPageMessage m, Action<string> allowReRun)
        {
            if (m.What != FixerPageMessage.Kind.RunStage && m.What != FixerPageMessage.Kind.RunStageAgain)
                return Admission.NotARun;

            Admission a = Judge(m.Render);
            if (a != Admission.Admitted)
            {
                Tracing.TraceLine(RefusalTrace(m, a), TraceLevel.Warning);
                return a;
            }

            _started = _shown;
            if (m.What == FixerPageMessage.Kind.RunStageAgain) allowReRun?.Invoke(m.StageId);
            return Admission.Admitted;
        }

        private Admission Judge(string render)
        {
            if (string.IsNullOrEmpty(render)) return Admission.NoIdentity;
            if (!long.TryParse(render, NumberStyles.None, CultureInfo.InvariantCulture, out long stamp)
                || stamp <= 0 || stamp > _shown)
                return Admission.Unreadable;
            if (stamp < _shown) return Admission.Replaced;
            if (_started == _shown) return Admission.AlreadyStarted;
            return Admission.Admitted;
        }

        /// <summary>
        /// The trace line for a refused request: which request, which render it
        /// came from, which render is on screen, and that nothing ran. Never
        /// shown to the operator.
        /// </summary>
        public string RefusalTrace(FixerPageMessage m, Admission a)
        {
            string kind = m.What == FixerPageMessage.Kind.RunStageAgain ? "Run this test again" : "Run";
            string from = m.Render.Length == 0 ? "no render" : "render " + m.Render;
            string why;
            switch (a)
            {
                case Admission.NoIdentity: why = "it carried no render stamp"; break;
                case Admission.Unreadable: why = "its render stamp is not one this page was given"; break;
                case Admission.Replaced: why = "that render has since been replaced"; break;
                case Admission.AlreadyStarted: why = "that render has already started a run"; break;
                default: why = a.ToString(); break;
            }
            return "FixerPageRenders: refused a " + kind + " request for " + m.StageId + " from " + from
                 + " (render " + _shown.ToString(CultureInfo.InvariantCulture) + " is on screen), because "
                 + why + "; nothing was run";
        }
    }
}
