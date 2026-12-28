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

        /// <summary>The value of that last report. The radio repeats
        /// <c>tx_rf_power_changes_allowed=1</c> in ordinary transmit status, so a
        /// refused write is asked again only when the permission CHANGES to allowed
        /// (repair round 3, item 4), not on every repeat.</summary>
        private volatile bool _rfPowerChangesAllowedLastWord;

        private System.Threading.Timer? _transmitHoldTimer;

        /// <summary>The app's confirmed power writes out and not yet answered
        /// (<see cref="WritePowerConfirmed"/>), per setting; reset with the connection.</summary>
        private int _rfWritesInFlight, _tuneWritesInFlight, _powerWriteGeneration;

        /// <summary>The last filter sentence the hold said, and when, so the rest of one
        /// change is not said twice (<see cref="FilterHoldDecision.Repeat"/>).</summary>
        private string? _filterSaidText;
        private long _filterSaidMs;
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
        /// What a power setting is in watts at <paramref name="hz"/> in
        /// <paramref name="mode"/> on this radio, FOR WORDS ONLY
        /// (<see cref="PowerWordsScale.For"/>): the published figures, on an Aurora 500 W
        /// on HF and 200 W on 6 meters and not known in AM, on a 100 W radio 100 W
        /// anywhere. The radio's own PA maximum report does not feed it (repair round 10).
        /// Never read by a cap, a gate or the hold, which use <see cref="CurrentPowerScale"/>.
        /// </summary>
        public PowerWordsScale PowerWordsScaleAt(ulong? hz, string? mode) => PowerWordsScale.For(RadioModel, hz, mode);

        /// <summary>
        /// What a power <paramref name="setting"/> is in watts for the Fix tool's 10 watt
        /// limit (<see cref="PublishedPowerFigures.WattsForTheLowPowerLimit"/>; ruled by
        /// Noel 2026-12-17, night question J7): on an Aurora the setting's share of the
        /// published figure on our transmit slice's band, the highest of every frequency
        /// the slice is judged at, and the HF figure where the band cannot be read; on a
        /// 100 W radio the setting itself. Never throws, and never below the setting.
        /// </summary>
        public int WattsForTheLowPowerLimit(int setting)
        {
            if (setting < 0) return setting;
            string? model = RadioModel;
            var judged = new System.Collections.Generic.List<ulong?>();
            try
            {
                if (TransmitSliceSignal() is TransmitSliceReading t)
                {
                    judged.Add(t.Hz);
                    if (t.AlsoJudgeHz is ulong also) judged.Add(also);
                    if (t.ThirdJudgeHz is ulong third) judged.Add(third);
                }
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("WattsForTheLowPowerLimit: the transmit slice could not be read, so the "
                    + "highest published figure is used: " + ex.Message, TraceLevel.Warning);
                judged.Clear();
            }
            if (judged.Count == 0) judged.Add(null);
            int most = setting;
            foreach (ulong? hz in judged)
                most = Math.Max(most, PublishedPowerFigures.WattsForTheLowPowerLimit(model, hz, setting));
            return most;
        }

        /// <summary>
        /// <see cref="PowerWordsScaleAt"/> on the band our transmit slice is on (the one
        /// a key, a tune or the Fix tool transmits on), FOR WORDS ONLY. With no transmit
        /// slice of ours, a frequency of 0, a reading that cannot be taken, or frequencies
        /// judged on two bands at once (an FM offset across a band edge), the band is not
        /// known: an Aurora's setting is then said as a percent, and a 100 W radio's as its
        /// own watts. The transmit slice's mode goes with it, so an Aurora in AM is said as
        /// a percent too (repair round 10). Never throws.
        /// </summary>
        public PowerWordsScale TransmitPowerWordsScale()
        {
            try
            {
                var (hz, mode) = TransmitPlaceForWords();
                return PowerWordsScaleAt(hz, mode);
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("TransmitPowerWordsScale: the transmit slice could not be read: " + ex.Message, TraceLevel.Warning);
                try { return PowerWordsScaleAt(null, null); }
                catch { return PowerWordsScale.Unknown("transmit slice unreadable"); }
            }
        }

        /// <summary>
        /// Where, and in what mode, our transmit slice's power is said
        /// (<see cref="TransmitPowerWordsScale"/>'s own inputs): the frequency the slice
        /// transmits at (<see cref="TransmitSliceSignal"/>: the dial with XIT and an FM
        /// offset applied), null when the band is not known (no transmit slice of ours, a
        /// frequency of 0, or frequencies judged on two bands at once), and the
        /// designated transmit slice's OWN mode, empty with no transmit slice of ours.
        /// </summary>
        /// <remarks>
        /// <b>Never <see cref="Mode"/> (repair round 11, repair 1).</b> Unkeyed,
        /// <see cref="Mode"/> is the RECEIVE mode, and a Fix tool stage has always
        /// unkeyed by the time it is recorded: on a split, an Aurora transmitting AM
        /// beside a receive slice in USB was recorded as USB and said as watts. The Fix
        /// tool's fingerprint reads its mode and its words' placement here, so a record
        /// says what the live words said. May throw; the callers guard it.
        /// </remarks>
        public (ulong? Hz, string Mode) TransmitPlaceForWords()
        {
            TransmitSliceReading? t = TransmitSliceSignal();
            if (t is not TransmitSliceReading reading) return (null, "");
            PowerWordsBand band = PowerWordsScale.BandOf(reading.Hz);
            foreach (ulong? other in new[] { reading.AlsoJudgeHz, reading.ThirdJudgeHz })
                if (other is ulong o && PowerWordsScale.BandOf(o) != band) return (null, reading.Mode ?? "");
            return (reading.Hz, reading.Mode ?? "");
        }

        /// <summary>
        /// The power ceiling that applies now (<see cref="PowerCeiling.For"/>): Dummy
        /// Load mode, then the caps for where our transmit slice is.
        /// </summary>
        public PowerCeiling CurrentPowerCeiling() => CurrentPowerCeiling(rf: false);

        /// <summary>
        /// The ceiling that applies now to one of the two powers: transmit power
        /// (<paramref name="rf"/>) is held at zero while Test your microphone owns
        /// the key under Dummy Load mode (<see cref="CheckOwnsZeroTransmitPower"/>,
        /// repair round 3, item 2); otherwise both share <see cref="CurrentPowerCeiling()"/>.
        /// </summary>
        internal PowerCeiling CurrentPowerCeiling(bool rf)
        {
            var c = CurrentPowerCeilingForBoth();
            return rf && c.Reason == PowerCeilingReason.DummyLoad && c.Units > 0 && CheckOwnsZeroTransmitPower()
                ? new PowerCeiling(PowerCeilingReason.DummyLoad, 0, 0) : c;
        }

        /// <summary>
        /// Test your microphone owns the key with transmit power at zero (repair
        /// round 3, item 2; Noel 2026-12-15 19:38, "Set it to 0 if it can be done"):
        /// a check's change that set transmit power to zero is registered and still
        /// held, which it is from the check's write until it unkeys or tears down
        /// (<see cref="CheckRestorations.Release"/>). The dialog's own record of the
        /// change (<see cref="DescribeCheckPutBack"/>) is the evidence, so this holds
        /// whoever started the Dummy Load episode, the operator or the check.
        /// </summary>
        /// <remarks>
        /// Only a method allowed zero ever asks the check for a zero under Dummy
        /// Load mode (<see cref="AudioCheckPowerRule.Plan"/>), and on a radio with
        /// no floor Dummy Load mode is at zero anyway, so this changes something
        /// only on a floored radio during Test your microphone. Released first and
        /// put back after, so the operator's floor returns with the check's put-back.
        /// </remarks>
        private bool CheckOwnsZeroTransmitPower()
        {
            lock (_checkPutBackGate)
            {
                foreach (var (entry, item) in _checkPutBackPlan)
                    if (entry._held && !entry.Finished && item.Setting == CheckPutBack.RfPower && item.CheckSet == "0")
                        return true;
                // And a zero the check asked for while the display already read zero
                // (repair round 4, item 3): nothing to put back, the same zero to keep.
                foreach (var entry in _checkZeroAlreadyThere)
                    if (entry._held && !entry.Finished) return true;
            }
            return false;
        }

        private PowerCeiling CurrentPowerCeilingForBoth()
        {
            TransmitSliceReading? transmit = null;
            try { transmit = TransmitSliceSignal(); }
            catch (Exception ex) { Tracing.TraceLine("CurrentPowerCeiling: transmit slice unreadable: " + ex.Message, TraceLevel.Warning); }
            return PowerCeiling.For(new PowerCeilingInputs
            {
                DummyLoad = _dummyLoadMode,
                DummyLoadAtZero = _dummyLoadAtZero,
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
        private int ClampToPowerCeiling(int value, string setting, bool rf)
        {
            PowerCeiling ceiling;
            try { ceiling = CurrentPowerCeiling(rf); }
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

        /// <summary>
        /// The power setters' one write (repair round 2, item 1). The command is
        /// formed where it is sent, and the ceiling is asked again there: a write
        /// queued under an earlier, higher ceiling (an operator's press, a Dummy
        /// Load release, a check's restore) goes out at the ceiling that applies
        /// when it runs. Inside a check's restore, or a hold's confirmed write, it
        /// carries its own reply (round 1030 repairs; repair round 1, item 4).
        /// </summary>
        /// <remarks>
        /// Every other power write carries its reply too (repair round 2, item 2),
        /// through the same reply-bearing send. FlexLib's cache still moves as the
        /// write goes out, as FlexLib's own setter moves it, so a field the operator
        /// is sweeping reads its new value at once; but the radio's word, which the
        /// key-down backstop reads, moves only when the radio accepts, and a write
        /// the radio refuses (or that never goes out) puts the cache back to the
        /// radio's word.
        /// <para>
        /// While an Audio Check holds the transmitter (#1444, repair rounds eight
        /// and fourteen; merged with Sprint 49): an ordinary write is asked again
        /// at its run, silently, with the value it would send, and withheld when
        /// the hold refuses it, unless it is the check's own write
        /// (<paramref name="ownBy"/>). The check's own write carries its claim to
        /// the bytes as their authority (<see cref="CommandWriteAuthority"/>),
        /// where the line's admission passes the holder's own write. Every send
        /// here is noticed in the exact form sent (SendRadioCommandWithReplyAs).
        /// </para>
        /// </remarks>
        private void EnqueuePowerWrite(HeldPower which, int asked, CheckPowerClaim? ownBy = null)
        {
            var replies = RestoreWriteReplies.Ambient;
            bool rf = which == HeldPower.Transmit;
            q.Enqueue((FunctionDel)(() =>
            {
                int value = ClampToPowerCeiling(asked, (rf ? "XmitPower" : "TunePower") + " at its send", rf);
                if (replies != null && !replies.ForHold)
                    value = PutBackAtLeastDummyLoadsFloor(value, rf);
                int clamped = Math.Clamp(value, 0, 100);
                string v = clamped.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (replies == null && ownBy == null && HeldAtRunWhileCheckHolds(rf ? "rf-power" : "tune-power",
                        rf ? new CheckPowerClaim.PowerRoute.Change(clamped, null, null)
                           : new CheckPowerClaim.PowerRoute.Change(null, clamped, null)))
                    return;
                using (ownBy != null ? CommandWriteAuthority.Grant(ownBy) : null)
                {
                    if (replies != null)
                    {
                        SendRestoreWrite(replies, rf
                            ? RadioWrite("rf-power", "transmit set rfpower=" + v, "transmit", "rfpower", v)
                            : RadioWrite("tune-power", "transmit set tunepower=" + v, "transmit", "tunepower", v));
                        return;
                    }
                    SendOrdinaryPowerWrite(rf, value, v, checksOwn: ownBy != null);
                }
            }));
        }

        /// <summary>
        /// A check's put-back while the operator's Dummy Load mode holds a floor
        /// (repair round 5, item 5): never below that floor. Codex's re-check of
        /// round 4: on a FLEX-6300 under the operator's own Dummy Load mode with
        /// transmit power displaying zero, Test your microphone saved that zero and
        /// put it back, so its end left zero behind rather than the floor Dummy Load
        /// mode holds there. At the send the check has released its zero, so the
        /// ceiling is the floor again, and the put-back goes out at it. Off Dummy
        /// Load mode, on a radio with no floor, and while Test your microphone still
        /// owns zero, the value is written as asked.
        /// </summary>
        private int PutBackAtLeastDummyLoadsFloor(int value, bool rf)
        {
            PowerCeiling ceiling;
            try { ceiling = CurrentPowerCeiling(rf); }
            catch { return value; }
            if (ceiling.Reason != PowerCeilingReason.DummyLoad || ceiling.Units <= 0 || value >= ceiling.Units) return value;
            Tracing.TraceLine("PowerCeiling: a check's put-back of " + (rf ? "transmit" : "tune") + " power " + value
                + " written as " + ceiling.Units + ", the floor Dummy Load mode holds (" + PowerHold.Describe(ceiling) + ")", TraceLevel.Info);
            return ceiling.Units;
        }

        /// <summary>On the command loop: an ordinary power write, with its reply (repair round 2, item 2).</summary>
        /// <param name="checksOwn">An Audio Check's own power write, sent under its claim's
        /// authority (#1444, repair round fourteen): the claim learned the value at the
        /// setter, as it did when this went through FlexLib's setter, so it is sent
        /// recorded rather than noticed. A noticed send asks the check's hold, which
        /// does not read the authority and refused the check's own setting before any
        /// byte (Sprint 49's merge into main).</param>
        private void SendOrdinaryPowerWrite(bool rf, int value, string v, bool checksOwn = false)
        {
            var radio = theRadio;
            if (radio == null) return;
            int cached = rf ? radio.RFPower : radio.TunePower;
            // Nothing to write only when the radio itself is at the value, with no
            // write of ours otherwise possibly on it (repair round 5, item 5). FlexLib's
            // own setter skips a value equal to its cache, which can read our own
            // write still unanswered or a placeholder, so a check's zero asked over a
            // displayed zero never reached the radio.
            if (cached == Math.Clamp(value, 0, 100) && PowerConfirmedAt(rf, cached)) return;
            var write = rf
                ? RadioWrite("rf-power", "transmit set rfpower=" + v, "transmit", "rfpower", v)
                : RadioWrite("tune-power", "transmit set tunepower=" + v, "transmit", "tunepower", v);
            var ticket = PowerWriteGoingOut(write);
            using (OurPowerWrite())
            {
                // The cache moves now, as FlexLib's setter moves it: ours, not a report.
                PublishIntoFlexLibCache(radio, write, cached.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Action<StationConnect.CommandReply> answered = r =>
                {
                    if (r.Acknowledged) NoteRadioTookPower(write, ticket);
                    else { NotePowerWriteAnswered(ticket); PowerWriteNotTaken(radio, write, WriteRejected(write.RestoreCommand, r)); }
                };
                string? refusal = SendRadioCommandWithReplyAs(radio, write.RestoreCommand, answered, checksOwn, out bool mayHaveGone);
                // A send that threw may have reached the radio, so the write stays
                // counted as possibly on it, and the cache stays where it was moved,
                // as for any write still waiting for its answer. A late reply
                // settles both, through the handler above.
                if (refusal != null && mayHaveGone)
                    Tracing.TraceLine("Power write may be on the radio (" + refusal + "); kept until the radio answers or a newer write is accepted", TraceLevel.Warning);
                else if (refusal != null) { NotePowerWriteAnswered(ticket); PowerWriteNotTaken(radio, write, WriteNotSent(write.RestoreCommand, refusal, mayHaveGone: false)); }
            }
        }

        /// <summary>
        /// An ordinary power write was refused or never went out: FlexLib's cache,
        /// which moved as it was sent, goes back to the radio's word when it still
        /// reads the write's value, and the holds look again at what the radio is
        /// really at (repair round 2, item 2).
        /// </summary>
        private void PowerWriteNotTaken(Radio radio, Listenback.SavedRadioSetting write, string why)
        {
            bool rf = write.StatusKey == "rfpower";
            int? word = rf ? RfPowerRadioWord : TunePowerRadioWord;
            string note = "the radio's word is not known, so the cache is left";
            if (word is int w && ReferenceEquals(theRadio, radio))
            {
                string back = w.ToString(System.Globalization.CultureInfo.InvariantCulture);
                note = PublishIntoFlexLibCache(radio, write with { Value = back }, write.Value);
                note = "the cache back to the radio's " + back + ": " + note;
            }
            Tracing.TraceLine("Power write NOT taken (" + why + "); " + note, TraceLevel.Warning);
            if (ReferenceEquals(theRadio, radio)) EvaluateTransmitHolds("a power write was not taken", null);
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
                // One lookup of the transmit slice for the whole pass (repair round 2,
                // item 9): the filter hold's receive owner is the slice this reading is of.
                Slice? txSlice = null;
                try { txSlice = DesignatedTransmitSlice(); transmit = TransmitSliceSignalOf(txSlice); }
                catch (Exception ex) { Tracing.TraceLine("Transmit holds: transmit slice unreadable: " + ex.Message, TraceLevel.Warning); }
                var inputs = new PowerCeilingInputs
                {
                    DummyLoad = _dummyLoadMode,
                    DummyLoadAtZero = _dummyLoadAtZero,
                    Model = RadioModel,
                    Scale = CurrentPowerScale(),
                    License = license,
                    Transmit = transmit,
                    Figures = CeilingFigures(),
                };
                var ceiling = PowerCeiling.For(inputs);
                power = _powerHold.Evaluate(new PowerHoldReading
                {
                    Ceiling = ceiling,
                    Place = PowerCeiling.PlaceOf(inputs),
                    PlaceKnown = license != null && transmit is TransmitSliceReading t && t.Hz > 0UL,
                    // The cache, or a write of ours that may be on the radio and is
                    // higher (repair round 4, item 1).
                    Rf = PowerTheHoldReads(rf: true),
                    Tune = PowerTheHoldReads(rf: false),
                    // A capped place judges the backstop's reading and records the
                    // radio's confirmed power to give back (repair round 5, item 3).
                    RfJudged = PowerTheHoldJudges(rf: true),
                    TuneJudged = PowerTheHoldJudges(rf: false),
                    RfGivesBack = PowerTheHoldGivesBack(rf: true),
                    TuneGivesBack = PowerTheHoldGivesBack(rf: false),
                    ChangesAllowed = RfPowerChangesAllowedNow(),
                    NowMs = TransmitHoldClock(),
                    Raised = raised,
                    RfWriteInFlight = System.Threading.Volatile.Read(ref _rfWritesInFlight) > 0,
                    TuneWriteInFlight = System.Threading.Volatile.Read(ref _tuneWritesInFlight) > 0,
                    DummyLoadRfZero = ceiling.Reason == PowerCeilingReason.DummyLoad && ceiling.Units > 0 && CheckOwnsZeroTransmitPower(),
                });
                // The 60 m filter hold (#1418), on the same reading, in the same pass.
                // Stood down once a disconnect has put the operator's filter back.
                filter = _filterHoldStoodDown ? FilterHoldDecision.Nothing
                    : _filterHold.Evaluate(FilterHoldReadingNow(license, transmit, txSlice, filterRaised));
                // A transmit filter an earlier connection left narrowed (ruled 2026-12-16).
                if (theRadio is Radio owedOn) ConsiderOwedFilterPutBackLocked(owedOn, license, transmit);
                // One obligation (repair round 4, item 4): a stay that narrowed the pair
                // a debt left narrowed displaced that debt's own filter. After the debt
                // is read, so a connection's first pass is covered too.
                CarryOwedOriginalLocked();
                if (transmit is TransmitSliceReading at && license != null)
                {
                    mode = at.Mode;
                    place = SixtyMeterChannels.PlaceOf(license.Country ?? "", at.Hz, at.Mode, at.TxFilterLow, at.TxFilterHigh);
                }
            }
            Perform(cause, power, filter, place, mode, license);
            SyncFilterPutBackRecord();
            ConsiderAmplifierNote(power.Ceiling, cause);
        }

        // ---- The amplifier note (B2 piece 7) ----

        /// <summary>1 once the amplifier note has been said this connection; reset by
        /// <see cref="ForgetTransmitHolds"/>.</summary>
        private int _amplifierNoteSaid;

        /// <summary>1 once <see cref="OnAmplifierChangedForNote"/> is on the inventory,
        /// which lives as long as the rig, so it is hooked once.</summary>
        private int _amplifierNoteHooked;

        /// <summary>Test seam: whether an amplifier is in operate, in place of the
        /// radio's amplifier list. Null in production.</summary>
        internal Func<bool>? AmplifierInOperateForTests;

        /// <summary>
        /// Once per connection, the first time the transmit slice is at a place with
        /// a power limit while an external amplifier is in operate: the limit holds
        /// the radio's own output, which drives the amplifier, never the amplifier's
        /// (Noel's "yes" to the note, 2026-12-15). Never for Dummy Load mode, and
        /// never under the switch for the hold's sentences.
        /// </summary>
        /// <remarks>
        /// Read outside the hold's lock: the inventory takes FlexLib's amplifier
        /// list lock, and taking ours first would invite the deadlock the inventory
        /// warns about. The inventory is built on first need (it answers with the
        /// current truth whenever it is asked) and its Changed event brings the note
        /// back here, on the thread pool, for an amplifier put in operate while the
        /// slice sits at a limit.
        /// </remarks>
        private void ConsiderAmplifierNote(PowerCeiling ceiling, string cause)
        {
            if (!AmplifierCapNote.Applies(ceiling) || System.Threading.Volatile.Read(ref _amplifierNoteSaid) != 0) return;
            bool inOperate;
            var seam = AmplifierInOperateForTests;
            if (seam != null) inOperate = seam();
            else
            {
                var inventory = Amplifiers;
                if (System.Threading.Interlocked.Exchange(ref _amplifierNoteHooked, 1) == 0)
                    inventory.Changed += OnAmplifierChangedForNote;
                inOperate = inventory.ActiveAmplifier?.IsOperate == true;
            }
            if (!inOperate) return;
            // Spent only when it is heard (repair round 7, item 1): at a speech
            // verbosity that holds it back, the once is kept for a later pass at this
            // limit, so a first visit at Off does not lose it for the connection.
            if (!TransmitHoldWouldBeHeard(ordinary: true))
            {
                Tracing.TraceLine("PowerHold amplifier note (" + cause + "): not said and not spent; speech verbosity holds it back", TraceLevel.Info);
                return;
            }
            if (System.Threading.Interlocked.Exchange(ref _amplifierNoteSaid, 1) != 0) return;
            string sentence = AmplifierCapNote.Sentence(ceiling);
            Tracing.TraceLine("PowerHold amplifier note (" + cause + ", " + PowerHold.Describe(ceiling) + "): " + sentence, TraceLevel.Info);
            SayTransmitHold(sentence, ordinary: true);
        }

        private void OnAmplifierChangedForNote(object? sender, EventArgs e)
        {
            // The callback carries the connection it was started for and does nothing
            // on another (repair round 2, item 16): a change queued in one session
            // must not say the note in the next, nor spend that session's once.
            // The radio and the session's generation (stepped at every disconnect, so
            // a reconnect to the same radio object is still another connection).
            var startedFor = theRadio;
            int generation = System.Threading.Volatile.Read(ref _powerWriteGeneration);
            if (System.Threading.Volatile.Read(ref _amplifierNoteSaid) != 0 || startedFor == null) return;
            System.Threading.ThreadPool.QueueUserWorkItem(_ => AmplifierNoteFor(startedFor, generation));
        }

        /// <summary>The amplifier note's queued work, for the connection it was queued
        /// on (<paramref name="startedFor"/> in session <paramref name="generation"/>);
        /// nothing when that is no longer the connection.</summary>
        internal void AmplifierNoteFor(Radio startedFor, int generation)
        {
            if (!ReferenceEquals(theRadio, startedFor) || System.Threading.Volatile.Read(ref _powerWriteGeneration) != generation)
            {
                Tracing.TraceLine("Transmit holds: an amplifier change from another connection; no note", TraceLevel.Info);
                return;
            }
            try { ConsiderAmplifierNote(CurrentPowerCeiling(), "amplifier changed"); }
            catch (Exception ex) { Tracing.TraceLine("Transmit holds: amplifier note failed: " + ex.Message, TraceLevel.Error); }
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
            var written = PerformFilterWrites(f, mode);
            // One utterance for the pass: the power sentence and the filter sentence
            // together, each under the operator's off switch only where it is a
            // plain "lowered" or "put back". Each is said only once its writes have
            // met the radio: the power's when the radio answers (repair round 1, item
            // 4), the filter's once its queued writes have run, naming only a filter
            // whose write was not withheld (item 10).
            bool sayChanges = license?.SayTransmitHoldChanges ?? true;
            var scale = CurrentPowerScale();
            // A power that is not a limit (a put-back, Dummy Load mode's actual power)
            // is said on the band the transmit slice is on (repair round 9).
            var words = TransmitPowerWordsScale();
            string? FilterSentence(out bool urgent)
            {
                urgent = false;
                if (f.Say == FilterHoldSay.None) return null;
                var said = f;
                // A write the radio refused or never answered is said as not taken,
                // never as done (repair round 2, item 8), and never silenced.
                // One the radio never answered is said as unanswered, not as refused
                // (repair round 3, item 7).
                bool txRefused = f.SaysTx && written.TxRefused && !written.TxUnanswered;
                bool rxRefused = f.SaysRx && written.RxRefused && !written.RxUnanswered;
                bool txUnanswered = f.SaysTx && written.TxRefused && written.TxUnanswered;
                bool rxUnanswered = f.SaysRx && written.RxRefused && written.RxUnanswered;
                string? refusedWords = txRefused || rxRefused ? TransmitHoldSentences.FilterNotTaken(txRefused, rxRefused) : null;
                string? unansweredWords = txUnanswered || rxUnanswered ? TransmitHoldSentences.FilterNotAnswered(txUnanswered, rxUnanswered) : null;
                string? notTaken = refusedWords != null && unansweredWords != null ? refusedWords + " " + unansweredWords
                    : refusedWords ?? unansweredWords;
                if (f.Say is FilterHoldSay.Narrowed or FilterHoldSay.PutBack or FilterHoldSay.Widened)
                {
                    said = f with { SaysTx = f.SaysTx && !written.TxWithheld, SaysRx = f.SaysRx && !written.RxWithheld };
                    if (!said.SaysTx && !said.SaysRx)
                    {
                        Tracing.TraceLine("FilterHold: nothing said as done, the write did not land", TraceLevel.Info);
                        if (notTaken == null) return null;
                        Tracing.TraceLine("FilterHold says: " + notTaken, TraceLevel.Info);
                        urgent = true;
                        return notTaken;
                    }
                }
                if (TransmitHoldSentences.ForFilter(said, place) is not { } fs) return null;
                if (notTaken != null) fs = fs + " " + notTaken;
                long now = TransmitHoldClock();
                lock (_transmitHoldLock)
                {
                    if (said.Repeat && fs == _filterSaidText && now - _filterSaidMs < HoldSlot<int>.WarCoalesceMs)
                    {
                        Tracing.TraceLine("FilterHold: the rest of one change, already said", TraceLevel.Info);
                        return null;
                    }
                    _filterSaidText = fs;
                    _filterSaidMs = now;
                }
                bool ordinary = said.Say is FilterHoldSay.Narrowed or FilterHoldSay.PutBack or FilterHoldSay.Widened;
                bool silenced = !sayChanges && ordinary && notTaken == null;
                Tracing.TraceLine("FilterHold says" + (silenced ? " (silenced by the operator's setting)" : "") + ": " + fs, TraceLevel.Info);
                if (silenced) return null;
                urgent = !ordinary || notTaken != null;
                return fs;
            }
            void Say(PowerHoldDecision said)
            {
                var spoken = new System.Collections.Generic.List<string>();
                bool anyUrgent = false;
                // The real power as it is when the sentence is said, not as the
                // decision read it before its writes (repair round 2, item 4).
                if (said.Say == PowerHoldSay.DummyLoadAt)
                    said = said with { ActualRf = PowerTheRadioIsSurelyAt(rf: true), ActualTune = PowerTheRadioIsSurelyAt(rf: false) };
                if (said.Say != PowerHoldSay.None && TransmitHoldSentences.ForPower(said, scale, words) is { } ps)
                {
                    bool ordinary = said.Say is PowerHoldSay.Lowered or PowerHoldSay.PutBack;
                    bool silenced = !sayChanges && ordinary;
                    Tracing.TraceLine("PowerHold says" + (silenced ? " (silenced by the operator's setting)" : "") + ": " + ps, TraceLevel.Info);
                    if (!silenced) { spoken.Add(ps); anyUrgent |= !ordinary; }
                }
                if (FilterSentence(out bool filterUrgent) is { } filterSentence) { spoken.Add(filterSentence); anyUrgent |= filterUrgent; }
                if (spoken.Count > 0) SayTransmitHold(string.Join(" ", spoken), !anyUrgent);
            }
            // One utterance once both halves have settled (repair round 2, item 8): the
            // power's writes answered, and the filter's writes answered by the radio.
            object partsGate = new();
            int parts = ((d.WriteRf.HasValue || d.WriteTune.HasValue) ? 1 : 0) + (written.Queued ? 1 : 0);
            PowerHoldDecision toSay = d;
            void Part(PowerHoldDecision? power)
            {
                lock (partsGate)
                {
                    if (power != null) toSay = power;
                    if (--parts > 0) return;
                }
                Say(toSay);
            }
            if (written.Queued) written.WhenSettled(() => Part(null));
            if (d.WriteRf.HasValue || d.WriteTune.HasValue)
            {
                bool dlFailed = false;
                // The hold claims only what the radio accepted (repair round 1,
                // item 4): the writes carry their replies, FlexLib's cache moves
                // only on acceptance, and the sentence waits for the answer. The
                // filter writes were queued first, so they have run by then.
                WritePowerConfirmed(d.WriteRf, d.WriteTune, "PowerHold", notLanded: (which, why, refused) =>
                {
                    // Repair round 2, items 1 and 3: the slot gets its record back,
                    // and a write withheld at its run (a lower limit by then, power
                    // changes not allowed, the power changed first) is decided again
                    // now, after the item that withheld it.
                    string t;
                    lock (_transmitHoldLock)
                    {
                        t = _powerHold.WriteNotLanded(which, which == HeldPower.Transmit ? d.RfTicket : d.TuneTicket, refused);
                        // Dummy Load mode's own (repair round 2, item 4): spaced out from
                        // here, and the warning owed through the episode's latch.
                        if (refused && d.Ceiling.Reason == PowerCeilingReason.DummyLoad)
                        {
                            _powerHold.DummyLoadWriteFailed(which, TransmitHoldClock());
                            t = "Dummy Load mode's write did not land; " + t;
                        }
                    }
                    Tracing.TraceLine("PowerHold: " + t + " (" + why + ")", TraceLevel.Info);
                    if (!refused) q.Enqueue((FunctionDel)(() => EvaluateTransmitHolds("a hold write withheld at its run", null)), "TransmitHold again");
                    else if (d.Ceiling.Reason == PowerCeilingReason.DummyLoad) dlFailed = true;
                }, settled: failure =>
                {
                    if (failure == null)
                    {
                        // Accepted, but a newer report from the radio came before the
                        // answer and says another power (repair round 3, item 4): the
                        // acceptance is older news, so the change is not said; the hold
                        // decides again from the radio's word.
                        if (NewerReportReplacedHoldWrite(d) is string newer)
                        {
                            Tracing.TraceLine("PowerHold: the radio accepted the hold's write, but " + newer + ", so it is not said", TraceLevel.Info);
                            Part(d with { Say = PowerHoldSay.None });
                            EvaluateTransmitHolds("a newer power report came before the hold write's answer", null);
                            return;
                        }
                        Part(d);
                        return;
                    }
                    // Dummy Load mode never speaks from here (repair round 2, item 4):
                    // the hold evaluates again, which says the real power once
                    // through the episode's latch, with the readings as they are
                    // then, and asks to write again when the guard allows.
                    if (dlFailed || d.Ceiling.Reason == PowerCeilingReason.DummyLoad)
                    {
                        Part(d with { Say = PowerHoldSay.None });
                        EvaluateTransmitHolds("a Dummy Load write did not land", null);
                        return;
                    }
                    // Not accepted: say what is true instead. The power the radio
                    // reports is unchanged, so the backstop still sees it.
                    var instead = d.Say == PowerHoldSay.PutBack ? d with { Say = PowerHoldSay.None }
                        : d with { Say = PowerHoldSay.CannotHold };
                    Part(instead);
                });
            }
            else if (!written.Queued) Say(d);
            long? again = d.EvaluateAgainAtMs is long a1 && f.EvaluateAgainAtMs is long a2 ? Math.Min(a1, a2)
                : d.EvaluateAgainAtMs ?? f.EvaluateAgainAtMs;
            if (again is long at) ScheduleTransmitHoldEvaluation(at);
        }

        private const string PowerChangedFirst = "the power changed before the write ran";

        /// <summary>
        /// A hold write the radio accepted, where the radio's own word is now another
        /// value: a genuine report arrived between the send and the answer, and the
        /// acceptance did not overwrite it (<see cref="NoteRadioTookPower"/>). Null
        /// when the radio's word is what the hold wrote, or when it has none.
        /// </summary>
        private string? NewerReportReplacedHoldWrite(PowerHoldDecision d)
        {
            if (d.WriteRf is int rf && RfPowerRadioWord is int rfWord && rfWord != rf)
                return "the radio reported transmit power " + rfWord + " before answering the write of " + rf;
            if (d.WriteTune is int tune && TunePowerRadioWord is int tuneWord && tuneWord != tune)
                return "the radio reported tune power " + tuneWord + " before answering the write of " + tune;
            return null;
        }

        /// <summary>
        /// Write transmit and tune power the way a check's restore does, through
        /// the reply-bearing path (<see cref="RestoreWriteReplies.OpenForHold"/>), so
        /// FlexLib's cache, and with it <see cref="XmitPower"/> and the key-down
        /// backstop, move only when the radio accepts (repair round 1, item 4: a
        /// setter caches before the radio answers and discards the answer). Then
        /// <paramref name="settled"/> is told once, with null when every write was
        /// accepted, or why not: a rejection, a write not sent, or no answer within
        /// <see cref="RestoreWriteWait"/>. A connection that changed meanwhile is
        /// traced and not reported.
        /// </summary>
        /// <param name="notLanded">The hold's own writes only (repair round 2, items 1 and
        /// 3): told, per setting, of a write that did not land, with why and whether the
        /// radio refused it or never answered (true) as against a write withheld at its
        /// run (false). A write withheld at its run is then said as nothing at all: the
        /// hold decides again. Without it, a withheld write is a failure, as before.</param>
        private void WritePowerConfirmed(int? rf, int? tune, string who, Action<string?> settled,
            Action<HeldPower, string, bool>? notLanded = null)
        {
            int owed = (rf.HasValue ? 1 : 0) + (tune.HasValue ? 1 : 0);
            if (owed == 0) { settled(null); return; }
            var radio = theRadio;
            var connection = radio?.CurrentCommandConnection;
            object gate = new();
            string? failure = null;
            bool done = false, superseded = false;
            System.Threading.Timer? timer = null;
            // Each setting's write is "on its way" until it is answered, for the
            // hold's next reading (PowerHoldReading.RfWriteInFlight).
            int generation = _powerWriteGeneration;
            bool rfOut = rf.HasValue, tuneOut = tune.HasValue;
            if (rfOut) System.Threading.Interlocked.Increment(ref _rfWritesInFlight);
            if (tuneOut) System.Threading.Interlocked.Increment(ref _tuneWritesInFlight);
            void Landed(bool isRf)
            {
                lock (gate)
                {
                    if (isRf ? !rfOut : !tuneOut) return;
                    if (isRf) rfOut = false; else tuneOut = false;
                }
                if (generation != _powerWriteGeneration) return;   // the counts were reset with the connection
                if (isRf) System.Threading.Interlocked.Decrement(ref _rfWritesInFlight);
                else System.Threading.Interlocked.Decrement(ref _tuneWritesInFlight);
            }
            // Each setting's not-landed is told once.
            bool rfTold = false, tuneTold = false;
            void Tell(bool isRf, string why, bool refused)
            {
                if (notLanded == null) return;
                lock (gate)
                {
                    if (isRf ? rfTold : tuneTold) return;
                    if (isRf) rfTold = true; else tuneTold = true;
                }
                if (!ReferenceEquals(theRadio, radio)) return;
                try { notLanded(isRf ? HeldPower.Transmit : HeldPower.Tune, why, refused); }
                catch (Exception ex) { Tracing.TraceLine(who + ": not-landed handler threw: " + ex.Message, TraceLevel.Error); }
            }
            void Finish(string? why)
            {
                bool rfStillOut, tuneStillOut;
                lock (gate)
                {
                    if (done) return;
                    done = true;
                    rfStillOut = rfOut; tuneStillOut = tuneOut;
                }
                timer?.Dispose();
                // A write still out when the wait ends was never answered.
                if (why != null && rfStillOut) Tell(true, why, refused: true);
                if (why != null && tuneStillOut) Tell(false, why, refused: true);
                Landed(true); Landed(false);
                if (!ReferenceEquals(theRadio, radio) || radio?.Connected != true
                    || !ReferenceEquals(radio.CurrentCommandConnection, connection))
                {
                    Tracing.TraceLine(who + ": power write outcome after the connection changed, not reported: " + (why ?? "accepted"), TraceLevel.Info);
                    return;
                }
                if (superseded && why == null)
                {
                    // Something else changed the power first; its own report evaluates afresh.
                    Tracing.TraceLine(who + ": a power write was superseded before its run, so nothing is said", TraceLevel.Info);
                    return;
                }
                if (why != null) Tracing.TraceLine(who + ": power write NOT accepted, so nothing is claimed: " + why, TraceLevel.Warning);
                try { settled(why); }
                catch (Exception ex) { Tracing.TraceLine(who + ": power write outcome threw: " + ex.Message, TraceLevel.Error); }
            }
            void Observe(string command, StationConnect.CommandReply? reply, string? notSent) => Answered(command, reply, notSent, false);
            void Answered(string command, StationConnect.CommandReply? reply, string? notSent, bool overtaken)
            {
                string? why = overtaken ? null : notSent != null ? notSent
                    : reply is { } r && !r.Acknowledged ? WriteRejected(command, r) : null;
                bool isRf = command.StartsWith("transmit set rfpower", StringComparison.Ordinal);
                if (overtaken) Tell(isRf, notSent ?? "withheld", refused: false);
                else if (why != null) Tell(isRf, why, refused: true);
                Landed(isRf);
                bool last;
                lock (gate)
                {
                    failure ??= why;
                    superseded |= overtaken;
                    last = --owed == 0;
                }
                if (last) Finish(failure);
            }
            // Each write asks again when the command loop reaches it (repair round
            // 1, item 6): the same connection, power changes still allowed, and
            // the power still what this decision read. Anything else changed the
            // power meanwhile, and its own report evaluates the hold afresh.
            // And the ceiling where the command goes out (repair round 2, item 1): a
            // write decided under an earlier, higher limit (a put-back queued on a
            // channel, then a return to the segment before the queue reached it) is
            // not sent above the limit that applies when it runs.
            int expectRf = _XmitPower, expectTune = _TunePower;
            Func<string?> AtRun(bool isRf, string command, int value)
            {
                bool told = false;
                return () =>
                {
                    string? why = !ReferenceEquals(theRadio, radio) || radio?.Connected != true
                            || !ReferenceEquals(radio.CurrentCommandConnection, connection) ? "the connection changed"
                        : !RfPowerChangesAllowedNow() ? "the radio does not allow power changes now"
                        : (isRf ? _XmitPower != expectRf : _TunePower != expectTune) ? PowerChangedFirst
                        : CurrentPowerCeiling(isRf) is var c && c.IsExceededBy(value) ? "the limit is lower now (" + PowerHold.Describe(c) + ")"
                        : null;
                    if (why != null && !told)
                    {
                        told = true;
                        Tracing.TraceLine(who + ": '" + command + "' withheld at its run: " + why, TraceLevel.Info);
                        // The hold decides again on a withheld write, so nothing is said
                        // for it; a caller with no such second decision hears a failure.
                        bool quiet = why == PowerChangedFirst || (notLanded != null && why != "the connection changed");
                        Answered(command, null, quiet ? why : WriteNotSent(command, why, mayHaveGone: false), overtaken: quiet);
                    }
                    return why;
                };
            }
            var replies = RestoreWriteReplies.OpenForHold(Observe);
            try
            {
                using (AppInitiatedSettingChanges())
                {
                    if (rf is int r)
                        using (StationConnect.QueuedWriteGate.Open(AtRun(true, "transmit set rfpower=" + r, r)!)) XmitPower = r;
                    if (tune is int t)
                        using (StationConnect.QueuedWriteGate.Open(AtRun(false, "transmit set tunepower=" + t, t)!)) TunePower = t;
                }
            }
            finally { replies.Dispose(); }
            var wait = RestoreWriteWait;
            timer = new System.Threading.Timer(_ => Finish("the radio did not answer the power write within "
                + (int)wait.TotalMilliseconds + " ms"), null, wait, System.Threading.Timeout.InfiniteTimeSpan);
            lock (gate) if (done) timer.Dispose();
        }

        /// <summary>Test seam: the speech verbosity gate, in place of
        /// <see cref="ScreenReaderOutput.Admits"/>, so a test can hold one rig's
        /// sentences back without the process-wide setting. Null in production.</summary>
        internal Func<VerbosityLevel, bool>? TransmitHoldAdmitsForTests;

        /// <summary>Whether a hold sentence said now at this weight passes the
        /// operator's speech verbosity: the same level <see cref="SayTransmitHold"/>
        /// speaks it at, asked of the same gate.</summary>
        private bool TransmitHoldWouldBeHeard(bool ordinary)
        {
            var level = ordinary ? VerbosityLevel.Terse : VerbosityLevel.Critical;
            var seam = TransmitHoldAdmitsForTests;
            return seam != null ? seam(level) : ScreenReaderOutput.Admits(level);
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
        /// once, never silenced (ruled 2026-12-15 19:36). Says the power is HELD only
        /// when the radio's own word on both powers is the floor; otherwise it says the
        /// limit and claims nothing (repair round 6, item 3).</summary>
        /// <remarks>Codex's re-check of round 5: the floor's write was accepted after
        /// the radio reported 80, so the acceptance is unsettled and the radio's last
        /// word is 80, yet "power is held at 1 watt" was said from the acceptance
        /// alone. Inside a check's restore the sentence comes before any answer, so
        /// it says the limit there too.</remarks>
        private void SayDummyLoadHeldAtFloor(int units)
        {
            int? rf = PowerTheRadioIsSurelyAt(rf: true), tune = PowerTheRadioIsSurelyAt(rf: false);
            bool held = rf == units && tune == units;
            if (!held)
                Tracing.TraceLine("DummyLoadMode: the floor of " + units + " units is not said as held: the radio's word is transmit "
                    + (rf?.ToString() ?? "not known") + ", tune " + (tune?.ToString() ?? "not known"), TraceLevel.Info);
            var scale = CurrentPowerScale();
            string sentence = held
                ? Lexicon.Get("audio.transmit_hold.dummy_load_floor", ("watts", TransmitHoldSentences.Watts(units, scale)))
                : Lexicon.Get("audio.transmit_hold.dummy_load_floor_limit", ("watts", TransmitHoldSentences.LimitWatts(units, scale)));
            Tracing.TraceLine("PowerHold says: " + sentence, TraceLevel.Info);
            SayTransmitHold(sentence, ordinary: false);
        }

        /// <summary>Dummy Load mode turned on and the radio did not accept its power
        /// writes: what transmit and tune power the radio is really at (never silenced).
        /// Said through the hold, so through the episode's once-only latch, with the
        /// readings as they are then; the hold writes again when its guard allows
        /// (repair round 2, item 4).</summary>
        private void SayDummyLoadNotHeld()
        {
            lock (_transmitHoldLock)
            {
                long now = TransmitHoldClock();
                _powerHold.DummyLoadWriteFailed(HeldPower.Transmit, now);
                _powerHold.DummyLoadWriteFailed(HeldPower.Tune, now);
            }
            EvaluateTransmitHolds("Dummy Load mode's own writes did not land", null);
        }

        /// <summary>
        /// The power backstop's verdict for a key now (<see cref="TransmitPowerBackstop"/>):
        /// asked by the app's one transmit-rules judge, <c>FreqOutHandlers.JudgeTransmitHere</c>,
        /// with the operator's licence and the transmit slice reading it judged, so every
        /// door that asks the rules asks this too. Fails open: no licence, no reading, or the
        /// power not yet reported admit. Dummy Load mode's own ceiling never refuses, and
        /// never stands in for another limit: the 60 and 30 meter figures and the class
        /// limit are judged as if it were off (repair round 6, item 1).
        /// </summary>
        /// <param name="sixtyMeterRule">Whether the 60 m box's reasons (the 60 m caps and the
        /// 30 m limit) are asked, as for the rules themselves.</param>
        public TransmitVerdict TransmitPowerVerdict(LicenseConfig? license, TransmitSliceReading? reading, bool sixtyMeterRule = true)
        {
            if (license == null) return TransmitVerdict.Allowed;
            var scale = CurrentPowerScale();
            // Codex's re-check of round 5: with Dummy Load mode on and the radio not
            // allowing power changes, the 60 m segment admitted a key at 80 W, because
            // the Dummy Load reason came first and the backstop admitted it. The hold
            // still targets Dummy Load mode's lower ceiling; the key is judged on the rest.
            var ceiling = PowerCeiling.IndependentOfDummyLoad(new PowerCeilingInputs
            {
                DummyLoad = _dummyLoadMode,
                DummyLoadAtZero = _dummyLoadAtZero,
                Model = RadioModel,
                Scale = scale,
                License = license,
                Transmit = reading,
                Figures = CeilingFigures(),
            });
            // The radio's word, never FlexLib's cache (repair round 2, item 2): a write
            // the radio refused leaves the cache at the refused value. And the highest
            // the radio may be at (repair round 3, item 1): a write of ours not yet
            // answered may already be on it, and a newer acceptance is never lost.
            int units = RfPowerMayBeAt ?? _XmitPower;
            var v = TransmitPowerBackstop.Judge(ceiling, scale, TransmitPowerReported, units);
            if (!sixtyMeterRule && v.SixtyMeter != SixtyMeterReason.None)
                v = v.Lockout == LockoutReason.None ? TransmitVerdict.Allowed : v with { SixtyMeter = SixtyMeterReason.None };
            if (!v.IsAllowed)
                Tracing.TraceLine("PowerBackstop: transmit power " + units + " units is above "
                    + PowerHold.Describe(ceiling) + "; refused (lockout " + v.Lockout + ", 60 m " + v.SixtyMeter + ")"
                    + (_dummyLoadMode ? "; Dummy Load mode is on, above its own limit too, and does not set this one aside" : ""), TraceLevel.Info);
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
                ForgetFilterPutBack();
                _txFilterChangesAllowedReported = false;
                _txFilterHeard = false;
                _ceilingFigures = null;
                _reportedPaMaxWatts = 0;
                _rfPowerChangesAllowedReported = false;
                _rfPowerChangesAllowedLastWord = false;
                _txFilterChangesAllowedLastWord = false;
                _lastTransmitHoldTrace = "";
                System.Threading.Interlocked.Exchange(ref _amplifierNoteSaid, 0);
                System.Threading.Interlocked.Increment(ref _powerWriteGeneration);
                System.Threading.Interlocked.Exchange(ref _rfWritesInFlight, 0);
                System.Threading.Interlocked.Exchange(ref _tuneWritesInFlight, 0);
            }
            System.Threading.Interlocked.Exchange(ref _transmitHoldTimer, null)?.Dispose();
        }

        /// <summary>A radio property the holds read changed (the radio property handler's cases).</summary>
        private void NoteTransmitHoldRadioProperty(Radio r, string name)
        {
            switch (name)
            {
                case "TXRFPowerChangesAllowed":
                {
                    bool allowed = r.TXRFPowerChangesAllowed;
                    // Allowed now, and not allowed (or not said) before: the first report
                    // of a connection counts, a repeat of "allowed" does not.
                    bool becameAllowed = allowed && !(_rfPowerChangesAllowedReported && _rfPowerChangesAllowedLastWord);
                    _rfPowerChangesAllowedReported = true;
                    _rfPowerChangesAllowedLastWord = allowed;
                    Tracing.TraceLine("TXRFPowerChangesAllowed:" + allowed + (becameAllowed ? " (changed)" : ""), TraceLevel.Info);
                    // A write the radio refused may be asked again once permission
                    // changes to allowed (repair round 2, item 3; round 3, item 4).
                    if (becameAllowed) lock (_transmitHoldLock) _powerHold.AskRefusedAgain();
                    EvaluateTransmitHolds("power changes allowed " + allowed, null);
                    break;
                }
                case "MaxInternalPaPowerWatts":
                    NoteReportedPaMax(r.MaxInternalPaPowerWatts, "radio");
                    break;
            }
        }

        /// <param name="watts">The maximum the radio reported. The caps' scale takes it
        /// (<see cref="CurrentPowerScale"/>); the words do not (repair round 10).</param>
        /// <param name="where">What carried it, for the trace.</param>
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
        /// <summary>
        /// Our transmit slice ARRIVED (repair round 1, item 6). A slice arrives with
        /// its status already parsed, so no property change says it is ours and
        /// transmitting: at connect the radio answers <c>sub tx all</c> before
        /// <c>sub slice all</c>, the power report found no transmit slice, and
        /// nothing evaluated the holds again until something changed. Called from
        /// <c>sliceAdded</c> once the slice's caches are in place.
        /// </summary>
        private void TransmitHoldSliceArrived(Slice s)
        {
            try
            {
                if (!s.IsTransmitSlice || !myClient(s.ClientHandle)) return;
                if (s.MaxInternalPaPowerWatts > 0 && s.MaxInternalPaPowerWatts != _reportedPaMaxWatts)
                    NoteReportedPaMax(s.MaxInternalPaPowerWatts, "slice " + s.Index + " arrived");
                else EvaluateTransmitHolds("transmit slice arrived", null);
            }
            catch (Exception ex)
            {
                Tracing.TraceLine("Transmit holds: slice arrival not evaluated: " + ex.Message, TraceLevel.Error);
            }
        }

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
                        // The slice's own report of a receive filter write (repair round 4, item 7).
                        // Never our own set of the slice's filter (repair round 5, item 8).
                        if (_ourFilterWrites == 0 && _localFilterSets == 0)
                            NoteFilterWriteConfirmations(s, e.PropertyName, s.FilterLow, s.FilterHigh, theRadio?.CurrentCommandConnection);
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
