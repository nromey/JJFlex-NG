#nullable enable
using System;
using System.ComponentModel;
using System.Diagnostics;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios
{
    public partial class FlexBase
    {
        // ---- The transmit power caps: the ceiling, the setter chokepoint and the hold ----
        //
        // The judge is PowerCeiling.For (pure); the state machine is PowerHold (pure).
        // This file is the radio's wiring: what is read, when it is asked, and what is
        // written, said and traced. Design: JJFlex-private planning, transmit-power-caps.md,
        // sections 4.1 to 4.3 and 11.

        private readonly PowerHold _powerHold = new();
        private readonly object _transmitHoldLock = new();

        /// <summary>The radio's two 60 m figures, read from its settings once per
        /// connection and again on <see cref="ReevaluateTransmitHolds"/>; null when not read yet.</summary>
        private PowerCeilingFigures? _ceilingFigures;

        /// <summary>The PA maximum the radio REPORTED on this connection (a change event
        /// was seen, on the radio or on a slice of ours); null when none was.</summary>
        private volatile int _reportedPaMaxWatts;

        /// <summary>The radio reported <c>tx_rf_power_changes_allowed</c> on this connection.
        /// FlexLib's own value starts false, which is not a report.</summary>
        private volatile bool _rfPowerChangesAllowedReported;

        private System.Threading.Timer? _transmitHoldTimer;
        private string _lastTransmitHoldTrace = "";

        /// <summary>The hold's clock (test seam).</summary>
        internal Func<long> TransmitHoldClock { get; set; } = () => Environment.TickCount64;

        /// <summary>Called instead of starting the settle timer (test seam): the time to evaluate again.</summary>
        internal Action<long>? TransmitHoldScheduleForTests { get; set; }

        /// <summary>Every sentence the holds say, before speech (test seam; also raised with speech suppressed).</summary>
        internal event Action<string>? TransmitHoldSaid;

        /// <summary>
        /// The power scale of this radio now: 100 W, or an Aurora's 500 W, or a
        /// larger maximum the radio reported (<see cref="PowerScale.For"/>).
        /// </summary>
        public PowerScale CurrentPowerScale()
        {
            int reported = _reportedPaMaxWatts;
            return PowerScale.For(RadioModel, reported > 0 ? reported : null);
        }

        /// <summary>
        /// The power ceiling that applies now (<see cref="PowerCeiling.For"/>): Dummy
        /// Load mode, then the caps for where our transmit slice is.
        /// </summary>
        public PowerCeiling CurrentPowerCeiling()
        {
            TransmitSliceReading? transmit = null;
            try { transmit = TransmitSliceSignal(); }
            catch (Exception ex) { Tracing.TraceLine("CurrentPowerCeiling: transmit slice unreadable: " + ex.Message, TraceLevel.Warning); }
            return PowerCeiling.For(new PowerCeilingInputs
            {
                DummyLoad = _dummyLoadMode,
                Model = RadioModel,
                Scale = CurrentPowerScale(),
                License = OperatorLicenseNow(),
                Transmit = transmit,
                Figures = CeilingFigures(),
            });
        }

        private LicenseConfig? OperatorLicenseNow()
        {
            try { return Callouts?.OperatorLicense?.Invoke(); }
            catch (Exception ex)
            {
                Tracing.TraceLine("Transmit holds: the operator's licence could not be read: " + ex.Message, TraceLevel.Warning);
                return null;
            }
        }

        private PowerCeilingFigures CeilingFigures()
        {
            var known = _ceilingFigures;
            if (known.HasValue) return known.Value;
            var figures = PowerCeilingFigures.Part97;
            string serial = theRadio?.Serial ?? "";
            if (serial.Length > 0)
            {
                try { figures = PowerCeilingFigures.From(RadioConfig.LoadForRadio(serial)); }
                catch (Exception ex) { Tracing.TraceLine("Transmit holds: figures unreadable, Part 97's used: " + ex.Message, TraceLevel.Warning); }
                _ceilingFigures = figures;
                Tracing.TraceLine("Transmit holds: 60 m figures for " + serial + ": channels "
                    + (figures.ChannelWatts?.ToString() ?? "no cap") + ", segment " + (figures.SegmentWatts?.ToString() ?? "no cap"), TraceLevel.Info);
            }
            return figures;
        }

        /// <summary>
        /// The operator's licence settings or this radio's 60 m figures changed:
        /// read them again and re-evaluate the holds now. Settings calls this after
        /// saving; with no radio connected it does nothing, and the change applies
        /// on the next connect (settings are intents).
        /// </summary>
        public void ReevaluateTransmitHolds(string why)
        {
            _ceilingFigures = null;
            EvaluateTransmitHolds("settings: " + why, null);
        }

        /// <summary>
        /// The setter chokepoint (the reading of 2026-12-15: every power write of
        /// ours is marked, so the hold never sees it): a write above the ceiling
        /// that applies now is written AT the ceiling, and traced. Only ever lowers.
        /// Dummy Load mode's own writes (0, or the floor) are under every ceiling.
        /// </summary>
        private int ClampToPowerCeiling(int value, string setting)
        {
            PowerCeiling ceiling;
            try { ceiling = CurrentPowerCeiling(); }
            catch (Exception ex)
            {
                Tracing.TraceLine("PowerCeiling chokepoint: not judged (" + ex.Message + "); " + setting + " " + value + " written as asked", TraceLevel.Warning);
                return value;
            }
            if (!ceiling.IsExceededBy(value)) return value;
            Tracing.TraceLine("PowerCeiling chokepoint: " + setting + " " + value + " written as " + ceiling.Units
                + " (" + PowerHold.Describe(ceiling) + ")", TraceLevel.Info);
            return ceiling.Units;
        }

        /// <summary>An RFPower or TunePower report arrived: the hold looks only at an
        /// UNMARKED one (a write of ours is marked and already passed the chokepoint).</summary>
        private void PowerHoldOnReport(HeldPower which)
        {
            if (_ourPowerWrites > 0) return;
            EvaluateTransmitHolds("unmarked " + (which == HeldPower.Transmit ? "RFPower" : "TunePower") + " report", which);
        }

        /// <summary>
        /// Re-evaluate the power hold (and, from part 4a, the filter hold) now, and
        /// perform what it decides: writes inside the app's own marks, one sentence,
        /// and a timer for the settle before a put-back.
        /// </summary>
        internal void EvaluateTransmitHolds(string cause, HeldPower? raised, HeldFilter? filterRaised = null)
        {
            if (theRadio == null) return;
            PowerHoldDecision power;
            FilterHoldDecision filter;
            SixtyMeterPlace place = SixtyMeterPlace.OffBand;
            string? mode = null;
            LicenseConfig? license;
            lock (_transmitHoldLock)
            {
                license = OperatorLicenseNow();
                TransmitSliceReading? transmit = null;
                try { transmit = TransmitSliceSignal(); }
                catch (Exception ex) { Tracing.TraceLine("Transmit holds: transmit slice unreadable: " + ex.Message, TraceLevel.Warning); }
                var ceiling = PowerCeiling.For(new PowerCeilingInputs
                {
                    DummyLoad = _dummyLoadMode,
                    Model = RadioModel,
                    Scale = CurrentPowerScale(),
                    License = license,
                    Transmit = transmit,
                    Figures = CeilingFigures(),
                });
                power = _powerHold.Evaluate(new PowerHoldReading
                {
                    Ceiling = ceiling,
                    PlaceKnown = license != null && transmit is TransmitSliceReading t && t.Hz > 0UL,
                    Rf = TransmitPowerReported ? _XmitPower : null,
                    Tune = TunePowerReported ? _TunePower : null,
                    ChangesAllowed = RfPowerChangesAllowedNow(),
                    NowMs = TransmitHoldClock(),
                    Raised = raised,
                });
                // The 60 m filter hold (#1418), on the same reading, in the same pass.
                filter = _filterHold.Evaluate(FilterHoldReadingNow(license, transmit, filterRaised));
                if (transmit is TransmitSliceReading at && license != null)
                {
                    mode = at.Mode;
                    place = SixtyMeterChannels.PlaceOf(license.Country ?? "", at.Hz, at.Mode, at.TxFilterLow, at.TxFilterHigh);
                }
            }
            Perform(cause, power, filter, place, mode, license);
        }

        private bool RfPowerChangesAllowedNow()
        {
            if (!_rfPowerChangesAllowedReported) return true;
            try { return theRadio?.TXRFPowerChangesAllowed ?? true; }
            catch { return true; }
        }

        private void Perform(string cause, PowerHoldDecision d, FilterHoldDecision f, SixtyMeterPlace place,
            string? mode, LicenseConfig? license)
        {
            bool acts = d.WriteRf.HasValue || d.WriteTune.HasValue || d.Say != PowerHoldSay.None
                || f.WriteTx.HasValue || f.WriteRx.HasValue || f.Say != FilterHoldSay.None;
            string trace = string.Join(" | ", d.Trace) + " | " + string.Join(" | ", f.Trace);
            if (acts || trace != _lastTransmitHoldTrace)
            {
                _lastTransmitHoldTrace = trace;
                Tracing.TraceLine("PowerHold (" + cause + "): " + trace, TraceLevel.Info);
            }
            if (d.WriteRf.HasValue || d.WriteTune.HasValue)
            {
                using (AppInitiatedSettingChanges())
                {
                    if (d.WriteRf is int rf) XmitPower = rf;
                    if (d.WriteTune is int tune) TunePower = tune;
                }
            }
            PerformFilterWrites(f, mode);
            // One utterance for the pass: the power sentence and the filter sentence
            // together, each under the operator's off switch only where it is a
            // plain "lowered" or "put back".
            bool sayChanges = license?.SayTransmitHoldChanges ?? true;
            var spoken = new System.Collections.Generic.List<string>();
            bool anyUrgent = false;
            if (d.Say != PowerHoldSay.None && TransmitHoldSentences.ForPower(d, CurrentPowerScale()) is { } ps)
            {
                bool ordinary = d.Say is PowerHoldSay.Lowered or PowerHoldSay.PutBack;
                bool silenced = !sayChanges && ordinary;
                Tracing.TraceLine("PowerHold says" + (silenced ? " (silenced by the operator's setting)" : "") + ": " + ps, TraceLevel.Info);
                if (!silenced) { spoken.Add(ps); anyUrgent |= !ordinary; }
            }
            if (f.Say != FilterHoldSay.None && TransmitHoldSentences.ForFilter(f, place) is { } fs)
            {
                bool ordinary = f.Say is FilterHoldSay.Narrowed or FilterHoldSay.PutBack;
                bool silenced = !sayChanges && ordinary;
                Tracing.TraceLine("FilterHold says" + (silenced ? " (silenced by the operator's setting)" : "") + ": " + fs, TraceLevel.Info);
                if (!silenced) { spoken.Add(fs); anyUrgent |= !ordinary; }
            }
            if (spoken.Count > 0) SayTransmitHold(string.Join(" ", spoken), !anyUrgent);
            long? again = d.EvaluateAgainAtMs is long a1 && f.EvaluateAgainAtMs is long a2 ? Math.Min(a1, a2)
                : d.EvaluateAgainAtMs ?? f.EvaluateAgainAtMs;
            if (again is long at) ScheduleTransmitHoldEvaluation(at);
        }

        private void SayTransmitHold(string sentence, bool ordinary)
        {
            try { TransmitHoldSaid?.Invoke(sentence); } catch { }
            if (SuppressSpeech) return;
            ScreenReaderOutput.Speak(sentence, Speech.SpeechIntent.Queue,
                ordinary ? VerbosityLevel.Terse : VerbosityLevel.Critical,
                subject: Speech.SpeechSubject.TransmitHold);
        }

        private void ScheduleTransmitHoldEvaluation(long atMs)
        {
            var seam = TransmitHoldScheduleForTests;
            if (seam != null) { seam(atMs); return; }
            long delay = Math.Max(50, atMs - TransmitHoldClock());
            var old = System.Threading.Interlocked.Exchange(ref _transmitHoldTimer,
                new System.Threading.Timer(_ =>
                {
                    try { EvaluateTransmitHolds("settle", null); }
                    catch (Exception ex) { Tracing.TraceLine("Transmit holds: settle evaluation failed: " + ex.Message, TraceLevel.Error); }
                }, null, delay, System.Threading.Timeout.Infinite));
            old?.Dispose();
        }

        /// <summary>
        /// The power Dummy Load mode holds, in units: the radio's floor (1 W on a
        /// FLEX-6300), or zero, from the same judge as every other ceiling
        /// (<see cref="PowerCeiling.For"/>); zero through
        /// <see cref="ZeroWattException"/> (Test your microphone).
        /// </summary>
        private int DummyLoadUnitsToHold()
        {
            if (_zeroWattExceptionsOpen > 0) return 0;
            return PowerCeiling.For(new PowerCeilingInputs
            {
                DummyLoad = true,
                Model = RadioModel,
                Scale = CurrentPowerScale(),
            }).Units;
        }

        /// <summary>Dummy Load mode engaged at the radio's floor rather than zero: said
        /// once, never silenced (ruled 2026-12-15 19:36).</summary>
        private void SayDummyLoadHeldAtFloor(int units)
        {
            string sentence = Lexicon.Get("audio.transmit_hold.dummy_load_floor",
                ("watts", TransmitHoldSentences.Watts(units, CurrentPowerScale())));
            Tracing.TraceLine("PowerHold says: " + sentence, TraceLevel.Info);
            SayTransmitHold(sentence, ordinary: false);
        }

        /// <summary>
        /// The power backstop's verdict for a key now (<see cref="TransmitPowerBackstop"/>):
        /// asked by the app's one transmit-rules judge, <c>FreqOutHandlers.JudgeTransmitHere</c>,
        /// with the operator's licence and the transmit slice reading it judged, so every
        /// door that asks the rules asks this too. Fails open: no licence, no reading, the
        /// power not yet reported, or Dummy Load mode admit.
        /// </summary>
        /// <param name="sixtyMeterRule">Whether the 60 m box's reasons (the 60 m caps and the
        /// 30 m limit) are asked, as for the rules themselves.</param>
        public TransmitVerdict TransmitPowerVerdict(LicenseConfig? license, TransmitSliceReading? reading, bool sixtyMeterRule = true)
        {
            if (license == null) return TransmitVerdict.Allowed;
            var scale = CurrentPowerScale();
            var ceiling = PowerCeiling.For(new PowerCeilingInputs
            {
                DummyLoad = _dummyLoadMode,
                Model = RadioModel,
                Scale = scale,
                License = license,
                Transmit = reading,
                Figures = CeilingFigures(),
            });
            var v = TransmitPowerBackstop.Judge(ceiling, scale, _dummyLoadMode, TransmitPowerReported, _XmitPower);
            if (!sixtyMeterRule && v.SixtyMeter != SixtyMeterReason.None)
                v = v.Lockout == LockoutReason.None ? TransmitVerdict.Allowed : v with { SixtyMeter = SixtyMeterReason.None };
            if (!v.IsAllowed)
                Tracing.TraceLine("PowerBackstop: transmit power " + _XmitPower + " units is above "
                    + PowerHold.Describe(ceiling) + "; refused (lockout " + v.Lockout + ", 60 m " + v.SixtyMeter + ")", TraceLevel.Info);
            return v;
        }

        /// <summary>The connection ended or a new one began: the holds' records are the
        /// session's only, and what the old radio reported no longer counts.</summary>
        private void ForgetTransmitHolds()
        {
            lock (_transmitHoldLock)
            {
                _powerHold.Drop();
                _filterHold.Drop();
                _txFilterChangesAllowedReported = false;
                _txFilterHeard = false;
                _ceilingFigures = null;
                _reportedPaMaxWatts = 0;
                _rfPowerChangesAllowedReported = false;
                _lastTransmitHoldTrace = "";
            }
            System.Threading.Interlocked.Exchange(ref _transmitHoldTimer, null)?.Dispose();
        }

        /// <summary>A radio property the holds read changed (the radio property handler's cases).</summary>
        private void NoteTransmitHoldRadioProperty(Radio r, string name)
        {
            switch (name)
            {
                case "TXRFPowerChangesAllowed":
                    _rfPowerChangesAllowedReported = true;
                    Tracing.TraceLine("TXRFPowerChangesAllowed:" + r.TXRFPowerChangesAllowed, TraceLevel.Info);
                    EvaluateTransmitHolds("power changes allowed " + r.TXRFPowerChangesAllowed, null);
                    break;
                case "MaxInternalPaPowerWatts":
                    NoteReportedPaMax(r.MaxInternalPaPowerWatts, "radio");
                    break;
            }
        }

        private void NoteReportedPaMax(int watts, string where)
        {
            _reportedPaMaxWatts = watts;
            Tracing.TraceLine("MaxInternalPaPowerWatts:" + watts + " (" + where + "); power scale now " + CurrentPowerScale().Source, TraceLevel.Info);
            EvaluateTransmitHolds("PA maximum reported", null);
        }

        /// <summary>
        /// A slice of ours changed something the holds read: its frequency, mode,
        /// XIT, transmit offset or transmit designation (and its PA maximum).
        /// Subscribed beside the slice property handler, so the hold's hook is one
        /// line there and can fold into a single "transmit slice may have changed"
        /// signal later.
        /// </summary>
        private void TransmitHoldSliceChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (sender is not Slice s) return;
            try
            {
                switch (e.PropertyName)
                {
                    case "MaxInternalPaPowerWatts":
                        if (myClient(s.ClientHandle)) NoteReportedPaMax(s.MaxInternalPaPowerWatts, "slice " + s.Index);
                        break;
                    case "IsTransmitSlice":
                        if (myClient(s.ClientHandle)) EvaluateTransmitHolds("transmit slice designation", null);
                        break;
                    case "FilterLow":
                    case "FilterHigh":
                        if (_ourFilterWrites == 0 && s.IsTransmitSlice && myClient(s.ClientHandle))
                            EvaluateTransmitHolds("transmit slice " + e.PropertyName, null, HeldFilter.Receive);
                        break;
                    case "Freq":
                    case "DemodMode":
                    case "XITOn":
                    case "XITFreq":
                    case "TXOffsetFreq":
                        if (s.IsTransmitSlice && myClient(s.ClientHandle))
                            EvaluateTransmitHolds("transmit slice " + e.PropertyName, null);
                        break;
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("Transmit holds: slice change not evaluated: " + ex.Message, TraceLevel.Error);
            }
        }
    }
}
