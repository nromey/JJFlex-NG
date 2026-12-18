using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios.ChainChecks
{
    /// <summary>
    /// Keys the radio's own tune carrier and samples the transmit meters
    /// through it. The half of <see cref="TxTuneProbe"/> that touches FlexLib.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Kept apart from <see cref="TxTuneProbe"/> for the same reason
    /// <see cref="TxDifferentialCapture"/> is kept apart from
    /// <see cref="TxDifferential"/>: the part that decides what an operator is
    /// told must be testable without a radio in the room, and this part cannot
    /// be. Everything here is plumbing and safety; every judgement lives next
    /// door and has thirty tests over it.
    /// </para>
    /// <para>
    /// <b>This transmits.</b> Nothing in here runs without a declared load
    /// (#180), and the carrier is dropped in a finally on every path out —
    /// success, early stop, cancellation, or an exception nobody predicted. A
    /// diagnostic that leaves a transmitter keyed is worse than no diagnostic.
    /// </para>
    /// </remarks>
    public static class TxTuneProbeRunner
    {
        /// <summary>How often to read the meters while the carrier is up.</summary>
        /// <remarks>
        /// The transmit meters arrive with the transmit chain and refresh a few
        /// times a second — measured on the bench 8600 2026-08-20, eleven meters
        /// with no client connected and thirty-five once the chain is up. 150 ms
        /// samples faster than they update, which is deliberate: an unchanged
        /// reading is still a reading, and the early-stop rule counts
        /// consecutive bad samples rather than elapsed time.
        /// </remarks>
        public const int SampleEveryMs = 150;

        /// <summary>
        /// How long to wait for the radio to actually key before giving up on
        /// it. <c>FlexBase.TxTune</c> is QUEUED, not immediate — the setter
        /// enqueues a command rather than writing the radio directly — so
        /// "I set it" is not "it happened", and a probe that assumed otherwise
        /// would measure the moment before anything occurred.
        /// </summary>
        public const int KeyUpTimeoutMs = 1500;

        /// <summary>
        /// Run the probe. Blocking; call it off the UI thread.
        /// </summary>
        /// <param name="rig">The radio.</param>
        /// <param name="loadDeclared">
        /// Has the operator declared what is on the antenna port? FALSE refuses
        /// to transmit. This is a parameter rather than something read from
        /// config on purpose: the caller must have asked, and passing a literal
        /// true here should look as deliberate in a diff as it is in effect.
        /// </param>
        /// <param name="cancel">Stops the carrier and reports Cancelled.</param>
        /// <param name="antennaPort">
        /// Which port to key into, or null to use whatever is selected. The
        /// parameter exists for #190, which walks every port in turn; switching
        /// is NOT implemented here yet, and a non-null value that differs from
        /// the current port is refused rather than silently ignored.
        /// </param>
        /// <param name="onKeyConfirmed">
        /// Called once, when the RADIO confirms it is transmitting — not when
        /// the setter returned. The host uses this to start charging key-down
        /// time, so a grant the radio never honoured is never billed for.
        /// </param>
        /// <param name="onUnkeyed">
        /// Called after the carrier is down, on every path out including a
        /// throw. Safe to receive without a matching key-confirmed: the host's
        /// accounting is written to tolerate that, because an unkey notice is
        /// the one thing that must never be conditional.
        /// </param>
        public static TxTuneProbe.Result Run(FlexBase rig,
                                             bool loadDeclared,
                                             CancellationToken cancel = default,
                                             string antennaPort = null,
                                             Action onKeyConfirmed = null,
                                             Action onUnkeyed = null)
        {
            // --- refusals, before anything is keyed ---
            //
            // The DECISION lives in TxTuneProbe.CheckPreconditions and is
            // tested exhaustively without a radio. This gathers the facts and
            // acts on the answer; it does not decide anything itself.

            bool alreadyTransmitting = false;
            if (rig != null)
            {
                try { alreadyTransmitting = rig.Transmit || rig.TxTune; }
                catch (Exception ex)
                {
                    return Refuse(TxTuneProbe.SkipReason.RadioNotReachable,
                                  "could not read transmit state: " + ex.Message);
                }
            }

            TxTuneProbe.SkipReason refusal = TxTuneProbe.CheckPreconditions(
                haveRadio: rig != null,
                loadDeclared: loadDeclared,
                alreadyTransmitting: alreadyTransmitting,
                cancelled: cancel.IsCancellationRequested);

            if (refusal != TxTuneProbe.SkipReason.None)
                return Refuse(refusal, "precondition");

            if (antennaPort != null)
            {
                string current = StationConditions.Antenna(rig);
                if (!string.Equals(antennaPort, current, StringComparison.OrdinalIgnoreCase))
                    return Refuse(TxTuneProbe.SkipReason.RadioNotReachable,
                                  "port switching is not implemented yet (asked for "
                                  + antennaPort + ", radio is on " + current + ")");
            }

            // --- key, sample, and drop the carrier whatever happens ---

            // The setting, for the record. Whether a 0 here is a READING is
            // decided at the verdict, below (repair one).
            int tunePower = rig.TunePower;
            var meters = new List<TxTuneProbe.Reading>(TxTuneProbe.Watched.Length);
            double lastComputedSwr = double.NaN;
            bool stoppedEarly = false;
            bool everKeyed = false;
            PaTemperatureSpan paTemperature = null;

            Tracing.TraceLine("TxTuneProbeRunner: keying tune carrier, power "
                + tunePower.ToString(CultureInfo.InvariantCulture)
                + ", antenna " + StationConditions.Antenna(rig), TraceLevel.Info);

            // Armed BEFORE the carrier, and for the whole keyed block: while
            // this is armed the operator's Escape reaches the transmitter on a
            // thread of its own, which is the only route that survives this
            // probe being run synchronously on the UI thread (#236).
            using (TransmitKillSwitch.Arm(rig, "the transmitter check"))
            {
                try
                {
                    // The one write in this file that raises RF. It refuses if
                    // the arm above is somehow not in place, so a keying site
                    // that lost its kill route does not transmit at all.
                    if (!TransmitKillSwitch.RaiseCarrier(rig, TransmitKillSwitch.Carrier.Tune))
                    {
                        // The sentence the raise refused with (held after a reflected-power
                        // cut, #571; no callsign; Tune's 60 m rule, J1) is the one the
                        // operator just heard, and it is the stage's readable result too
                        // (repair round 11, repair 2): it was traced here and dropped, so
                        // the result said only that the step was not run.
                        string said = TransmitKillSwitch.LastRaiseRefusal;
                        return Refuse(TxTuneProbe.SkipReason.RefusedByHost,
                            said ?? "the tune carrier was not raised, because no way to stop it "
                                  + "was in place",
                            said);
                    }

                    // The write is queued. Wait for the radio to say it happened
                    // rather than believing the setter — and if it never does, that
                    // is itself the finding, not a reason to keep waiting.
                    everKeyed = WaitForKeyUp(rig, cancel);
                    if (everKeyed) Witness(onKeyConfirmed, "onKeyConfirmed");
                    // PA temperature at key-down (#236): read, reported and
                    // traced, judged by nothing.
                    if (everKeyed)
                        paTemperature = PaTemperatureSpan.Begin("the transmitter check",
                            () => PaTemperatureSpan.ReadFrom(rig));
                    if (!everKeyed)
                    {
                        Tracing.TraceLine("TxTuneProbeRunner: radio never reported transmitting "
                            + "within " + KeyUpTimeoutMs + " ms", TraceLevel.Warning);
                    }

                    var elapsed = Stopwatch.StartNew();
                    int consecutiveBad = 0;

                    while (elapsed.ElapsedMilliseconds < TxTuneProbe.TuneMs)
                    {
                        // The operator's own stop, polled between samples. The
                        // token above cannot carry it — the boundary calls this
                        // with default(CancellationToken) — and even a real one
                        // would have to be cancelled by the UI thread this probe
                        // is blocking.
                        if (TransmitKillSwitch.KillRequested)
                            return Refuse(TxTuneProbe.SkipReason.Cancelled,
                                          "stopped by the operator mid-carrier");

                        if (cancel.IsCancellationRequested)
                            return Refuse(TxTuneProbe.SkipReason.Cancelled, "cancelled mid-carrier");

                        meters = ReadMeters(rig);
                        lastComputedSwr = SafeComputedSwr(rig);
                        double reflectedPercent = ReflectedPercent(meters);

                        if (TxTuneProbe.ShouldStopEarly(lastComputedSwr, reflectedPercent,
                                                        consecutiveBad))
                        {
                            stoppedEarly = true;
                            Tracing.TraceLine("TxTuneProbeRunner: stopping early at "
                                + elapsed.ElapsedMilliseconds + " ms — computed SWR "
                                + Show(lastComputedSwr) + ", reflected "
                                + Show(reflectedPercent) + " percent", TraceLevel.Warning);
                            break;
                        }

                        consecutiveBad = TxTuneProbe.LooksBad(lastComputedSwr, reflectedPercent)
                            ? consecutiveBad + 1 : 0;

                        cancel.WaitHandle.WaitOne(SampleEveryMs);
                    }
                }
                catch (Exception ex)
                {
                    Tracing.TraceLine("TxTuneProbeRunner: failed mid-carrier — " + ex.Message,
                                      TraceLevel.Error);
                    throw;
                }
                finally
                {
                    // Every path out lands here, including the throw above and the
                    // early returns inside the loop. The PA temperature's second
                    // reading first, while still keyed (it never throws); then
                    // unkey, and confirm it took.
                    paTemperature?.End(() => PaTemperatureSpan.ReadFrom(rig));
                    Unkey(rig);

                    // The witness is told AFTER the carrier is down, never before:
                    // its whole purpose is to record that transmitting stopped, and
                    // a witness notified first would be recording an intention.
                    Witness(onUnkeyed, "onUnkeyed");
                }
            }

            // A radio that never reported transmitting produced no measurement.
            // Say that rather than reading its silent meters as zeros.
            if (!everKeyed && !HasAnyReading(meters))
                return Refuse(TxTuneProbe.SkipReason.RadioNotReachable,
                              "the radio never reported transmitting and no meters read");

            // Only a zero the radio has confirmed routes to "not judged at 0"
            // (repair one). TunePower cannot fail to read, so the old
            // "unreadable is not 0" guard guarded nothing; the real unknown
            // zero is the tunepower=0 placeholder the radio sends for up to
            // about 3.3 s after a connect (FlexBase.PowerReports.cs). An
            // unconfirmed zero takes the ordinary path, as before the batch.
            TxTuneProbe.Verdict verdict = TxTuneProbe.Assess(meters, lastComputedSwr,
                tunePowerSetToZero: TunePowerIsAReadZero(rig.TunePower, rig.TunePowerReported));

            var result = TxTuneProbe.Result.Ran(verdict, DateTime.UtcNow, meters, tunePower,
                                                lastComputedSwr, stoppedEarly,
                                                // Read HERE, at the moment of the
                                                // measurement, through the one
                                                // reader every transmit condition
                                                // now goes through (#399).
                                                StationConditions.Frequency(rig),
                                                StationConditions.Mode(rig),
                                                StationConditions.Antenna(rig),
                                                paTemperature);

            Tracing.TraceLine("TxTuneProbeRunner: " + verdict
                + (stoppedEarly ? " (stopped early)" : "")
                + " — " + Describe(meters) + ", computed SWR " + Show(lastComputedSwr),
                TraceLevel.Info);

            return result;
        }

        /// <summary>
        /// Tell a witness something happened, and never let it break the run.
        /// </summary>
        /// <remarks>
        /// These callbacks exist so the host can account for key-down time and
        /// hold its own record of what the radio actually did — see
        /// <c>FixerTransmitGate</c>. One of them fires inside the unkey
        /// <c>finally</c>, so an exception escaping here would replace whatever
        /// actually went wrong with a failure to keep a note, and could do it
        /// while a carrier was on its way down. Swallow, trace, carry on.
        /// </remarks>
        private static void Witness(Action a, string which)
        {
            if (a == null) return;
            try { a(); }
            catch (Exception ex)
            {
                Tracing.TraceLine("TxTuneProbeRunner: " + which
                    + " threw and was ignored — " + ex.Message, TraceLevel.Warning);
            }
        }

        // -------- keying --------

        private static bool WaitForKeyUp(FlexBase rig, CancellationToken cancel)
        {
            var w = Stopwatch.StartNew();
            while (w.ElapsedMilliseconds < KeyUpTimeoutMs)
            {
                if (TransmitKillSwitch.KillRequested) return false;
                if (cancel.IsCancellationRequested) return false;
                try { if (rig.Transmit || rig.TxTune) return true; }
                catch { return false; }
                cancel.WaitHandle.WaitOne(25);
            }
            return false;
        }

        /// <summary>
        /// Drop the carrier and confirm. Never throws: this runs in a finally,
        /// and an exception escaping here would replace whatever actually went
        /// wrong with a failure to tidy up.
        /// </summary>
        private static void Unkey(FlexBase rig)
        {
            // Through the switch, which never throws: our own release, which
            // never goes out over another station's carrier (#1442, repair
            // round 8). The kill's unconditional drop is for safety stops.
            TransmitKillSwitch.ReleaseCarrier(rig, TransmitKillSwitch.Carrier.Tune);

            // The unkey is queued like the key was, so confirm rather than
            // assume. If it will not drop, that is worth an Error line in the
            // log whether or not anyone is watching right now.
            var w = Stopwatch.StartNew();
            while (w.ElapsedMilliseconds < KeyUpTimeoutMs)
            {
                try { if (!rig.Transmit && !rig.TxTune) return; }
                catch { return; }
                Thread.Sleep(25);
            }

            Tracing.TraceLine("TxTuneProbeRunner: RADIO STILL REPORTS TRANSMITTING after "
                + KeyUpTimeoutMs + " ms — unkey may not have taken", TraceLevel.Error);
        }

        // -------- reading --------

        private static List<TxTuneProbe.Reading> ReadMeters(FlexBase rig)
        {
            var meters = new List<TxTuneProbe.Reading>(TxTuneProbe.Watched.Length);
            MeterInventory inv = SafeInventory(rig);

            foreach (string name in TxTuneProbe.Watched)
            {
                MeterReading r = null;
                try { r = inv?.Find(name); }
                catch (Exception ex)
                {
                    Tracing.TraceLine("TxTuneProbeRunner: could not read " + name
                        + " — " + ex.Message, TraceLevel.Warning);
                }

                // Absent and never-reported are the same fact for a verdict:
                // there is no number here. They must not read as zero.
                bool reported = r != null && r.HasReading;
                meters.Add(reported
                    ? ToProbeReading(name, r.Value, r.Units)
                    : TxTuneProbe.Reading.Missing(name));
            }
            return meters;
        }

        /// <summary>
        /// One inventory reading as the probe judges it: forward and reflected
        /// power in WATTS, converted once, here, by the units the radio
        /// declared for that meter. Pure, so the conversion is tested without
        /// a radio.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Why.</b> The 8600 declares FWDPWR and REFPWR in dBm, and this
        /// copied the number across unconverted, while every judgement after it
        /// (<see cref="ReflectedPercent"/>, <see cref="TxTuneProbe.Assess(IReadOnlyList{TxTuneProbe.Reading}, double, bool)"/>,
        /// <see cref="TxTuneProbe.LooksBad"/>) reads watts. At tune power 0
        /// the harness saw forward 18.23 dBm (about 66 mW) and reflected
        /// 13.43 dBm read as 18.23 W and 13.43 W: "reflected 73.68 percent",
        /// an early stop and a "large share came back" for a load the radio's
        /// own SWR put at 1.01. The rig itself already converts
        /// (<c>FlexBase.ForwardPowerWatts</c>); this reuses its arithmetic,
        /// <see cref="FlexBase.DBmToWatts"/>, rather than writing a second.
        /// </para>
        /// <para>
        /// dBm converts and keeps the raw number for the evidence; watts pass
        /// through. Any other unit, including <c>None</c> (FlexLib leaves a
        /// meter at None until its unit arrives, and then passes the raw
        /// number unscaled), is treated as not reported, and traced: a number
        /// in unknown units is not a power. Every other meter (SWR, ALC, the
        /// PA temperature) passes through untouched.
        /// </para>
        /// <para>
        /// <b>Not converted, on purpose:</b> <c>TxDifferential</c> records
        /// FWDPWR too, and its <c>SignificantDelta</c> of 3.0 is three
        /// decibels, which is right in dBm and would be wrong in watts.
        /// </para>
        /// </remarks>
        internal static TxTuneProbe.Reading ToProbeReading(string name, double value, MeterUnits units)
        {
            bool power = string.Equals(name, "FWDPWR", StringComparison.OrdinalIgnoreCase)
                      || string.Equals(name, "REFPWR", StringComparison.OrdinalIgnoreCase);
            if (!power) return TxTuneProbe.Reading.Got(name, value, units.ToString());

            switch (units)
            {
                case MeterUnits.Dbm:
                    return TxTuneProbe.Reading.Converted(name, FlexBase.DBmToWatts((float)value),
                        MeterUnits.Watts.ToString(), value, units.ToString());
                case MeterUnits.Watts:
                    return TxTuneProbe.Reading.Got(name, value, units.ToString());
                default:
                    Tracing.TraceLine("TxTuneProbeRunner: " + name + " reported "
                        + value.ToString("0.##", CultureInfo.InvariantCulture) + " in units "
                        + units + ", which are neither dBm nor watts; treated as not reported",
                        TraceLevel.Warning);
                    return TxTuneProbe.Reading.Missing(name);
            }
        }

        /// <summary>
        /// Reflected power as a percentage of forward, through the SAME
        /// arithmetic as the live PTT warning — one home for the ratio (#237).
        /// </summary>
        /// <remarks>
        /// This was a private <c>(rev / fwd) * 100</c> without the low-forward
        /// guard, which meant the early-stop fallback could count "bad" samples
        /// off a meter wandering around zero watts — the exact reading
        /// <see cref="TransmitSafety.ReflectedFractionOf"/> refuses to turn
        /// into a ratio. Now NaN below the one forward-power floor
        /// (<see cref="TransmitSafety.ForwardFloorWatts"/>), so a ramping PA's
        /// first meaningless samples cannot walk the probe toward an abort;
        /// genuinely bad loads still read far above every threshold once real
        /// power flows. The consequence to know: a probe whose carrier never
        /// reaches that floor cannot stop early on its share, and its SWR is
        /// NaN for the same reason — which is a watt into whatever is on the
        /// port, a power the register calls harmless, and the verdict then
        /// says in words that the load was not judged.
        /// </remarks>
        private static double ReflectedPercent(IReadOnlyList<TxTuneProbe.Reading> meters)
        {
            double fwd = ValueOf(meters, "FWDPWR");
            double rev = ValueOf(meters, "REFPWR");
            return 100.0 * TransmitSafety.ReflectedFractionOf((float)fwd, (float)rev);
        }

        private static double ValueOf(IReadOnlyList<TxTuneProbe.Reading> meters, string name)
        {
            for (int i = 0; i < meters.Count; i++)
                if (string.Equals(meters[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return meters[i].Reported ? meters[i].Value : double.NaN;
            return double.NaN;
        }

        /// <summary>
        /// Did any TRANSMIT meter read? The PA temperature is left out: the
        /// radio reports it keyed or not, so counting it would turn "the radio
        /// never transmitted and nothing read" into a verdict (#236: a PA
        /// temperature reading, present or missing, decides nothing).
        /// </summary>
        internal static bool HasAnyReading(IReadOnlyList<TxTuneProbe.Reading> meters)
        {
            for (int i = 0; i < meters.Count; i++)
                if (meters[i].Reported
                    && !string.Equals(meters[i].Name, PaTemperatureSpan.Meter, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        // -------- defensive accessors --------
        //
        // Conditions travel with the measurement so a reader can reproduce them
        // rather than take our word (#217), and because a reading with no
        // recorded antenna port is a number a support engineer cannot use
        // (#188). A condition we cannot name says so; it never guesses, and it
        // never takes the run down with it.

        /// <param name="why">The probe's own reason.</param>
        /// <param name="detail">For the trace only: often our own words, never the operator's.</param>
        /// <param name="operatorSentence">A sentence the operator has just heard, carried as the
        /// result's detail so the stage says why (repair round 11, repair 2); null keeps the
        /// reason's own words.</param>
        private static TxTuneProbe.Result Refuse(TxTuneProbe.SkipReason why, string detail, string operatorSentence = null)
        {
            Tracing.TraceLine("TxTuneProbeRunner: not run — " + why + ": " + detail,
                              TraceLevel.Info);
            return TxTuneProbe.Result.NotRun(why, operatorSentence);
        }

        private static MeterInventory SafeInventory(FlexBase rig)
        {
            try { return rig?.MeterInventory; } catch { return null; }
        }

        /// <summary>
        /// Whether the tune power is a setting of 0 the radio has reported:
        /// 0, and <see cref="FlexBase.TunePowerReported"/>. Pure, so the
        /// routing can be tested without a radio.
        /// </summary>
        internal static bool TunePowerIsAReadZero(int tunePower, bool tunePowerReported)
            => tunePower == 0 && tunePowerReported;

        private static double SafeComputedSwr(FlexBase rig)
        {
            try
            {
                float s = rig?.ComputedSWR ?? float.NaN;
                return float.IsNaN(s) ? double.NaN : s;
            }
            catch { return double.NaN; }
        }

        // Frequency, mode and antenna are read through StationConditions. The
        // three readers that used to sit here were byte-identical to the three
        // in TxDifferentialCapture, which is how a run could record the
        // frequency in one stage's evidence and not in another's (#399).

        private static string Show(double v)
            => double.IsNaN(v) ? "not derivable"
                               : v.ToString("0.##", CultureInfo.InvariantCulture);

        private static string Describe(IReadOnlyList<TxTuneProbe.Reading> meters)
        {
            var parts = new List<string>(meters.Count);
            for (int i = 0; i < meters.Count; i++) parts.Add(meters[i].ToString());
            return string.Join(", ", parts);
        }
    }
}
