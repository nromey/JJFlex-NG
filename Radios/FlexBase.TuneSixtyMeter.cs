#nullable enable
using System;
using System.Diagnostics;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// The one transmit rule Tune is asked (ruled by Noel 2026-12-17, night question
    /// J1; junk box batch 34 lane B, repair round 10): on 60 m, with Enforce 60 and
    /// 30 meter transmit rules on, Tune is refused when its carrier would fall outside
    /// every channel and the segment (<see cref="TransmitRules.JudgeTune"/>). Asked at
    /// the tune setter and at <c>TransmitKillSwitch.RaiseCarrier</c> for a tune
    /// carrier, beside the callsign check, so a refusal never comes behind a call that
    /// returned true. Everywhere else Tune stays exempt, as ruled 2026-11-18. The
    /// antenna tuner is not asked (J9's ruling gave it Tune's treatment before J1; this
    /// round leaves it as it was).
    /// </summary>
    public partial class FlexBase
    {
        /// <summary>
        /// The verdict on a Tune now, from the operator's licence settings and our
        /// transmit slice's reading. Allowed when either cannot be read: the rules have
        /// always failed open, never by refusing for a reason the operator cannot see.
        /// </summary>
        public TransmitVerdict TuneRulesVerdict()
        {
            try { return TransmitRules.JudgeTune(OperatorLicenseNow(), TransmitSliceSignal()); }
            catch (Exception ex)
            {
                Tracing.TraceLine("TuneRules: the 60 meter Tune rule could not be judged, so Tune is admitted: "
                    + ex.Message, TraceLevel.Warning);
                return TransmitVerdict.Allowed;
            }
        }

        /// <summary>Null when a Tune may go ahead; otherwise its sentence, traced and
        /// spoken (throttled) in the transmit rules' own words.</summary>
        /// <param name="what">What would have keyed, for the trace.</param>
        internal string? TuneRulesRefusal(string what) => TransmitRulesRefusalFor(TuneRulesVerdict(), what);
    }
}
