using System;
using System.Collections.Generic;

namespace Radios
{
    /// <summary>
    /// The 60 meter band as the US rule stands since 2026-02-13 (FCC 25-60,
    /// ET Docket 23-120, 91 FR 1405): four channels and one segment, and the
    /// three decisions every way onto 60 m shares: where a stop tunes, which
    /// modes are corrected, and what counts as a valid dial.
    /// </summary>
    /// <remarks>
    /// <para><b>The rule, 47 CFR 97.303(h)(3), 97.305(c), 97.307(f)(14) and
    /// 97.313(i).</b> Four channels, centred on 5332, 5348, 5373 and 5405 kHz
    /// (the fifth, 5358.5, was deleted: it now lies inside the segment), and
    /// the segment 5351.5 to 5366.5 kHz. Phone, RTTY, data and CW on both,
    /// never wider than 2.8 kHz. On a channel the CW carrier IS the centre; a
    /// phone, data or RTTY carrier sits 1.5 kHz below it, so the upper
    /// sideband fills the 2.8 kHz channel. Power is radiated power (ERP):
    /// 100 W on the channels, 9.15 W in the segment.</para>
    /// <para><b>Choices within the rule (orchestrator's, within Noel's ruling
    /// of 2026-11-19, not the rule itself).</b> On a channel: USB, DIGU and
    /// CW are kept; LSB becomes USB and DIGL becomes DIGU, because the only
    /// placement the rule describes for phone and data is the upper sideband
    /// one; the radio's RTTY mode becomes DIGU, because the RTTY the rule
    /// names on a channel is the PSK31-class 60H0J2B designator, sent as
    /// upper sideband data; everything else becomes USB. In the segment: USB,
    /// LSB, CW, DIGU, DIGL and RTTY are kept; AM, SAM, DSB, the FM modes and
    /// FreeDV become USB.</para>
    /// <para><b>At transmit time</b> (#1161): <see cref="JudgeTransmission"/>
    /// judges a transmission against this table, including the 2.8 kHz width of
    /// the real transmit filter, for the "Enforce transmit rules" box. Nothing in
    /// this class keys or limits power: it says where a signal is
    /// (<see cref="PlaceOf"/>) and what transmit filter fits there
    /// (<see cref="TransmitFilterWindowFor"/>), and <see cref="PowerCeiling"/> and
    /// the radio's hold act on those answers.</para>
    /// </remarks>
    public static class SixtyMeterChannels
    {
        /// <summary>
        /// A channel: its centre, its radiated power limit, and its name.
        /// </summary>
        /// <param name="CentreMHz">The channel centre, which is the CW carrier.
        /// A phone or data dial is <see cref="CarrierBelowCentreHz"/> lower.</param>
        /// <param name="MaxErpW">Effective radiated power, watts: transmitter
        /// PEP times the antenna's gain over a dipole. A check that reads only
        /// the radio's output power cannot judge it.</param>
        /// <param name="Label">How the channel is named when spoken.</param>
        public record Channel(double CentreMHz, double MaxErpW, string Label)
        {
            /// <summary>The centre in hertz: the CW carrier.</summary>
            public ulong CentreHz => ToHz(CentreMHz);
        }

        /// <summary>
        /// The contiguous segment: its edges, the one dial the rotation stops
        /// on, and its radiated power limit (ERP, as <see cref="Channel.MaxErpW"/>).
        /// </summary>
        public record Segment(double StartMHz, double EndMHz, double StopMHz, double MaxErpW)
        {
            public ulong StartHz => ToHz(StartMHz);
            public ulong EndHz => ToHz(EndMHz);
            public ulong StopHz => ToHz(StopMHz);
        }

        /// <summary>
        /// A phone, data or RTTY carrier sits this far below a channel's
        /// centre (97.303(h)(3)): 5330.5, 5346.5, 5371.5 and 5403.5 kHz.
        /// </summary>
        public const ulong CarrierBelowCentreHz = 1_500;

        /// <summary>
        /// US channels (97.303(h)(3), US23). The labels are the ARRL's
        /// numbering, 1 to 4 (approved by Noel 2026-11-21).
        /// </summary>
        public static readonly Channel[] USChannels =
        {
            new(5.3320, 100, "Channel 1"),
            new(5.3480, 100, "Channel 2"),
            new(5.3730, 100, "Channel 3"),
            new(5.4050, 100, "Channel 4"),
        };

        /// <summary>
        /// The US segment, 5351.5 to 5366.5 kHz, 9.15 W ERP (97.313(i)). Its
        /// stop, 5357.0 kHz, keeps every allowed mode's nominal emission inside
        /// the edges (5354.0 to 5360.0 at its widest), so the stop does not move
        /// when the operator changes mode.
        /// </summary>
        public static readonly Segment USSegment = new(5.3515, 5.3665, 5.3570, 9.15);

        /// <summary>
        /// Country allocations keyed by country code.
        /// Future: add UK, Canada, etc. with their specific allocations.
        /// </summary>
        private static readonly Dictionary<string, (Channel[] Channels, Segment? Segment)> CountryAllocations = new()
        {
            ["US"] = (USChannels, USSegment),
        };

        /// <summary>Get the allocation for a country code, or null if not in table.</summary>
        public static (Channel[] Channels, Segment? Segment)? GetAllocation(string countryCode)
        {
            if (string.IsNullOrEmpty(countryCode)) return null;
            return CountryAllocations.TryGetValue(countryCode.ToUpperInvariant(), out var alloc)
                ? alloc
                : null;
        }

        /// <summary>Total navigation stops (channels + the segment if present).</summary>
        public static int GetNavigationStopCount(string countryCode)
        {
            var alloc = GetAllocation(countryCode);
            if (alloc == null) return 0;
            return alloc.Value.Channels.Length + (alloc.Value.Segment != null ? 1 : 0);
        }

        /// <summary>How the segment is named when spoken (a correction, a boundary notice).</summary>
        public static string SegmentLabel => Lexicon.Get("settings.band.digital_segment");

        // ---------------- modes ----------------

        /// <summary>Upper case, trimmed; null and blank become "".</summary>
        private static string Norm(string? mode) => (mode ?? "").Trim().ToUpperInvariant();

        /// <summary>
        /// The mode a slice ends in on a channel: USB, DIGU and CW are kept,
        /// LSB becomes USB, DIGL and RTTY become DIGU, anything else USB.
        /// </summary>
        public static string ChannelFinalMode(string? mode)
        {
            string m = Norm(mode);
            return m switch
            {
                "USB" or "DIGU" or "CW" => m,
                "DIGL" or "RTTY" => "DIGU",
                _ => "USB",
            };
        }

        /// <summary>
        /// The mode a slice ends in in the segment: USB, LSB, CW, DIGU, DIGL
        /// and RTTY are kept; anything else (AM, SAM, DSB, the FM modes,
        /// FreeDV, an unknown mode) becomes USB.
        /// </summary>
        public static string SegmentFinalMode(string? mode)
        {
            string m = Norm(mode);
            return m is "USB" or "LSB" or "CW" or "DIGU" or "DIGL" or "RTTY" ? m : "USB";
        }

        /// <summary>
        /// The nominal emission of <paramref name="mode"/> relative to the
        /// dial, in hertz: USB and DIGU from the dial to 3 kHz above it, LSB
        /// and DIGL from 3 kHz below it to the dial, CW and RTTY 500 Hz
        /// centred on the dial. Null for a mode the segment does not keep.
        /// </summary>
        /// <remarks>
        /// <para>Nominal on purpose: this judges where a stop or a remembered
        /// dial may sit, with no slice to read. The transmitted signal itself
        /// (the slice's own filter, which an operator may widen) is the
        /// transmit-time check's to judge.</para>
        /// <para><b>Why 3 kHz and not the rule's 2.8.</b> 2.8 kHz is a WIDTH,
        /// not an offset. The app's default transmit filter
        /// (<see cref="AudioChainPreset.TxFilterLow"/> to
        /// <see cref="AudioChainPreset.TxFilterHigh"/>, 100 to 2,900 Hz) is
        /// 2.8 kHz wide but reaches 2.9 kHz from the dial, so a sideband judged
        /// as 0 to 2,800 Hz let a snap to a segment edge put the default signal
        /// 100 Hz outside the segment (found by both checkers of the first
        /// round). The sideband is the default filter plus 100 Hz of margin on
        /// the outer edge, so every snap and every validity judgement here keeps
        /// the default signal at least 100 Hz inside both edges. If the default
        /// filter ever widens, widen this with it.</para>
        /// </remarks>
        public static (long Low, long High)? NominalEmission(string? mode) => Norm(mode) switch
        {
            "USB" or "DIGU" => (0, 3_000),
            "LSB" or "DIGL" => (-3_000, 0),
            "CW" or "RTTY" => (-250, 250),
            _ => null,
        };

        /// <summary>
        /// The dial for <paramref name="finalMode"/> on <paramref name="ch"/>:
        /// the centre for CW, 1.5 kHz below it for everything else a channel
        /// keeps (USB and DIGU).
        /// </summary>
        public static ulong ChannelDialHz(Channel ch, string finalMode) =>
            Norm(finalMode) == "CW" ? ch.CentreHz : ch.CentreHz - CarrierBelowCentreHz;

        // ---------------- places ----------------

        /// <summary>
        /// A dial counts as on a channel within this of the centre or of the
        /// phone and data dial. Recognition only: VALIDITY is exact.
        /// </summary>
        private const ulong RecognitionHz = 100;

        private static ulong Distance(ulong a, ulong b) => a > b ? a - b : b - a;

        private static Channel? ChannelAt((Channel[] Channels, Segment? Segment) alloc, ulong hz)
        {
            foreach (var ch in alloc.Channels)
            {
                if (Distance(hz, ch.CentreHz) <= RecognitionHz
                    || Distance(hz, ch.CentreHz - CarrierBelowCentreHz) <= RecognitionHz)
                    return ch;
            }
            return null;
        }

        private static bool InSegment(Segment seg, ulong hz) => hz >= seg.StartHz && hz <= seg.EndHz;

        /// <summary>
        /// True when the dial <paramref name="frequencyHz"/> lies inside the
        /// country's segment. A place, for the boundary notice; whether a mode
        /// fits there is <see cref="IsValidSixtyMeterFrequency"/>'s question.
        /// </summary>
        public static bool IsInSegment(string countryCode, ulong frequencyHz)
        {
            var alloc = GetAllocation(countryCode);
            return alloc?.Segment is { } seg && InSegment(seg, frequencyHz);
        }

        // ---------------- the three decisions ----------------

        /// <summary>
        /// Determines if the current mode is appropriate for a 60m frequency.
        /// Returns (requiredMode, segmentLabel) if a mode change is needed,
        /// (null, segmentLabel) if mode is already correct,
        /// or null if the frequency is not on a recognized 60m allocation.
        /// </summary>
        /// <remarks>
        /// About the MODE only. A dial on a channel's centre in USB keeps its
        /// mode here and is judged by <see cref="IsValidSixtyMeterFrequency"/>:
        /// no mode change can repair a dial.
        /// </remarks>
        public static (string? RequiredMode, string SegmentLabel)? GetModeAdvisory(
            string countryCode, ulong frequencyHz, string currentMode)
        {
            var alloc = GetAllocation(countryCode);
            if (alloc == null) return null;

            string current = Norm(currentMode);

            if (ChannelAt(alloc.Value, frequencyHz) is { } ch)
            {
                string final = ChannelFinalMode(current);
                return (final == current ? null : final, ch.Label);
            }

            if (alloc.Value.Segment is { } seg && InSegment(seg, frequencyHz))
            {
                string final = SegmentFinalMode(current);
                return (final == current ? null : final, SegmentLabel);
            }

            return null;
        }

        /// <summary>
        /// A mode the radio must be moved to on arrival at a 60m frequency, and
        /// the label of what requires it (the segment's name, "Channel 1").
        /// </summary>
        /// <remarks>
        /// Carries no sentence (#312, repair round two): what may be SAID
        /// depends on whether the request left, which only
        /// <see cref="SixtyMeterModeDelivery"/> knows.
        /// </remarks>
        public sealed record ModeCorrection(string RequiredMode, string SegmentLabel);

        /// <summary>
        /// <see cref="GetModeAdvisory"/> turned into what every arrival path acts
        /// on: null when nothing has to change (not a 60m allocation, or already
        /// on a permitted mode), otherwise the mode to ask for and why (#312).
        /// </summary>
        /// <remarks>
        /// One decision for every path that can land on 60m — the band jump,
        /// the channel rotation and typed frequency entry — and one way of
        /// saying it, <see cref="SixtyMeterModeDelivery"/>. The band jump had
        /// this inline and was, until #312, the only path that applied it at
        /// all.
        /// </remarks>
        public static ModeCorrection? GetModeCorrection(
            string countryCode, ulong frequencyHz, string? currentMode)
        {
            var advisory = GetModeAdvisory(countryCode, frequencyHz, currentMode ?? "");
            if (advisory?.RequiredMode is not { } required) return null;
            return new ModeCorrection(required, advisory.Value.SegmentLabel);
        }

        /// <summary>
        /// One stop of the Alt+Shift+Up / Alt+Shift+Down rotation: where to tune,
        /// <c>ChannelMode</c> (always null now: <see cref="Rotate"/> never fills
        /// it, and a channel stop that changes the mode says so through
        /// <c>Correction</c> like the segment does), the correction a stop owes
        /// (null when the mode is already permitted), and the arrival sentence
        /// WITHOUT any correction clause.
        /// </summary>
        /// <remarks>
        /// The correction clause is not here on purpose (#312, repair round one):
        /// whether "mode set to CW" is true depends on whether the radio took
        /// the write, which a pure planner cannot know.
        /// <see cref="SixtyMeterModeDelivery"/> appends the clause that is true.
        /// </remarks>
        public sealed record RotationStop(int Index, ulong FrequencyHz, string? ChannelMode,
            ModeCorrection? Correction, string Arrival);

        /// <summary>
        /// The next stop of the 60m rotation — the channels, then the
        /// segment — from <paramref name="currentIndex"/> in
        /// <paramref name="direction"/>, wrapping. Null when the country has no
        /// allocation or the allocation has no stops.
        /// </summary>
        /// <remarks>
        /// <para><b>The dial follows the FINAL mode</b>, the mode the slice ends
        /// in. A channel stop keeps USB, DIGU or CW and asks for
        /// <see cref="ChannelFinalMode"/> otherwise; CW tunes the carrier to the
        /// centre, USB and DIGU tune the dial 1.5 kHz below it. A kept mode's
        /// arrival names the dial and the mode. A mode that changes comes back
        /// as a <see cref="ModeCorrection"/>, never as <c>ChannelMode</c>, with an
        /// arrival that names only the channel and the dial, so the caller says
        /// it through <see cref="SixtyMeterModeDelivery"/> as the segment does:
        /// "switching to" the mode, never the mode as done (#1249).
        /// <c>ChannelMode</c> is therefore always null now; the caller's use of
        /// it stays until its own lines can change. Until the 2026 rule was applied every channel stop
        /// tuned the centre in USB, which put the signal 1.5 kHz high, half of it
        /// outside the channel.</para>
        /// <para><b>The segment stop</b> is <see cref="Segment.StopMHz"/> for every
        /// mode, and sets a mode only when the current one is not kept there,
        /// through <see cref="GetModeCorrection"/>; the caller says so through
        /// <see cref="SixtyMeterModeDelivery"/> (#312).</para>
        /// <para>Pure: the caller tunes, requests the mode and speaks. Pulled out of
        /// <c>MainWindow.SixtyMeterChannelNavigate</c> so the decision can be
        /// tested without a window or a radio.</para>
        /// </remarks>
        public static RotationStop? Rotate(
            string countryCode, int currentIndex, int direction, string? currentMode)
        {
            var alloc = GetAllocation(countryCode);
            if (alloc == null) return null;

            int stopCount = alloc.Value.Channels.Length + (alloc.Value.Segment != null ? 1 : 0);
            if (stopCount == 0) return null;

            int index = ((currentIndex + direction) % stopCount + stopCount) % stopCount;

            if (index < alloc.Value.Channels.Length)
            {
                var ch = alloc.Value.Channels[index];
                string finalMode = ChannelFinalMode(currentMode);
                ulong dial = ChannelDialHz(ch, finalMode);
                string freq = $"{dial / 1_000_000.0:F4}";
                if (finalMode == Norm(currentMode))
                    return new RotationStop(index, dial, null, null,
                        Lexicon.Get("connect.home.sixty_meter_channel",
                            ("label", ch.Label), ("freq", freq), ("mode", ModeWords.Spoken(finalMode))));
                // The mode changes: asked for and said the way the segment's
                // is, through SixtyMeterModeDelivery ("switching to"), so the
                // arrival never names a mode the slice is not yet in (#1249).
                // The dial is still the one for the mode it ends in.
                return new RotationStop(index, dial, null, new ModeCorrection(finalMode, ch.Label),
                    Lexicon.Get("connect.home.sixty_meter_channel_arriving",
                        ("label", ch.Label), ("freq", freq)));
            }

            var seg = alloc.Value.Segment!;
            ulong freqHz = seg.StopHz;
            string arrival = Lexicon.Get("connect.home.sixty_meter_digital", ("freq", $"{seg.StopMHz:F4}"));
            return new RotationStop(index, freqHz, null,
                GetModeCorrection(countryCode, freqHz, currentMode), arrival);
        }

        private static ulong ToHz(double mhz) => (ulong)(mhz * 1_000_000.0 + 0.5);

        /// <summary>
        /// Whether <paramref name="frequencyHz"/> is a lawful dial for
        /// <paramref name="mode"/> as the mode stands: on a channel, exactly the
        /// centre for CW or exactly 1.5 kHz below it for USB and DIGU (no other
        /// mode is valid on a channel); in the segment, a kept mode whose
        /// nominal emission (<see cref="NominalEmission"/>) lies wholly inside
        /// the edges. True for a country with no allocation.
        /// </summary>
        /// <remarks>
        /// So a USB dial at a channel centre is NOT valid, nor a CW dial at a
        /// USB dial point, nor 5358.5 kHz as a channel (it is a segment
        /// frequency now). The bandwidth of the real transmit filter is not
        /// judged here.
        /// </remarks>
        public static bool IsValidSixtyMeterFrequency(string countryCode, ulong frequencyHz, string? mode)
        {
            var alloc = GetAllocation(countryCode);
            if (alloc == null) return true; // No rules = no restrictions

            string m = Norm(mode);

            if (ChannelAt(alloc.Value, frequencyHz) is { } ch)
                return m is "USB" or "DIGU" or "CW" && frequencyHz == ChannelDialHz(ch, m);

            if (alloc.Value.Segment is { } seg && SegmentFinalMode(m) == m
                && NominalEmission(m) is { } e)
            {
                long low = (long)frequencyHz + e.Low;
                long high = (long)frequencyHz + e.High;
                return low >= (long)seg.StartHz && high <= (long)seg.EndHz;
            }

            return false;
        }

        // ---------------- at transmit time (#1161) ----------------

        /// <summary>
        /// The 60 m rules at transmit time (#1161, ruled by Noel 2026-11-19 and
        /// 2026-11-26): whether a transmission at <paramref name="carrierHz"/> in
        /// <paramref name="mode"/> is lawful under this table, and if not, why.
        /// </summary>
        /// <param name="txFilterLow">The radio's transmit filter low edge, hertz, as
        /// FlexLib reports it (unsigned; the mode gives the side). 0 with
        /// <paramref name="txFilterHigh"/> 0 means not reported.</param>
        /// <param name="txFilterHigh">Its high edge.</param>
        /// <param name="rttyLetThrough">True when an RTTY transmission on 60 m was
        /// let through unjudged (see the remarks); the caller traces it.</param>
        /// <remarks>
        /// <para><b>Only a signal on the 60 m band is judged.</b>
        /// <see cref="IsValidSixtyMeterFrequency"/> answers false for every
        /// frequency off 60 m, so it is asked only once the signal is found to
        /// touch the band (5.300 to 5.500 MHz, the table's own 60 m band). A
        /// signal that straddles the band's edge from below is judged here, and
        /// refused as outside the channels and segment, which it is.</para>
        /// <para><b>This judge has its own legality table and emission model</b>
        /// (repair round 1 of junk box batch 31). It never consults
        /// <see cref="SegmentFinalMode"/>: that is the conservative ARRIVAL choice of
        /// #1172 (what a slice is switched to), not a statement of what is lawful,
        /// and judging by it refused lawful AM and FreeDV in the segment with a
        /// sentence saying the mode was not allowed.</para>
        /// <para><b>On a channel</b> (the dial within 100 Hz of the centre or the
        /// phone dial; for USB, Digital USB and CW also a signal reaching into the
        /// channel's 2.8 kHz; for any other mode a signal lying wholly inside it):
        /// USB and Digital USB on the dial 1.5 kHz below the centre (2K80J3E and
        /// 2K80J2D), CW on the centre (150HA1A), RTTY let through, and the whole
        /// emission inside the centre plus and minus 1.4 kHz. Every other mode is
        /// refused with <see cref="SixtyMeterReason.ChannelMode"/>: 97.303(h)(3)
        /// names those designators for the channels and whether the list is
        /// exhaustive is not established, so JJ Flexible takes the conservative
        /// reading (the orchestrator's decision for repair round 1; night question
        /// J8 asks Noel). <b>In the segment</b> 97.303(h)(3) lists no designators,
        /// so every phone, data and CW signal is judged by its EXTENT, never refused
        /// for being its mode: the whole emission inside 5351.5 to 5366.5 kHz and
        /// never wider than 2.8 kHz (97.303(h)(3), 97.307(f)(14)). The FM modes
        /// and D-STAR are far wider than 2.8 kHz and are refused as
        /// <see cref="SixtyMeterReason.TooWideMode"/>. A signal in a gap (between a
        /// channel and the segment) is outside, whatever its mode.</para>
        /// <para><b>The emission is the radio's real transmit filter</b>, placed on
        /// the mode's side of the carrier (USB, Digital USB and FreeDV upper above
        /// it; LSB, Digital LSB and FreeDV lower below it; AM, SAM and DSB either
        /// side, the carrier plus and minus the filter's high edge). A filter the
        /// operator widened is exactly what this rule exists to catch (#1172's
        /// report: "the transmit-time check must judge the real filter"). CW is
        /// 150 Hz centred on the carrier, and a filter the radio has not reported
        /// is taken as the app's default; a refusal resting on either says it was
        /// estimated (<see cref="SixtyMeterReason.EmissionCwEstimated"/>,
        /// <see cref="SixtyMeterReason.EmissionFilterAssumed"/>), never that the
        /// operator's transmit filter caused it.</para>
        /// <para><b>RTTY is let through, not judged</b>, on a channel and in the
        /// segment: what a Flex RTTY slice frequency means (mark, centre or
        /// something else) is not established, so a judgement could refuse a
        /// lawful signal. The orchestrator's decision for junk box batch 31.</para>
        /// <para><b>No mode, or one the lockout's mode table does not know</b>, is
        /// judged on frequency alone: the dial on a channel or in the segment.
        /// Never refused for its mode alone. A country with no allocation is never
        /// refused.</para>
        /// </remarks>
        public static SixtyMeterReason JudgeTransmission(string countryCode, ulong carrierHz, string? mode,
            int txFilterLow, int txFilterHigh, out bool rttyLetThrough)
        {
            rttyLetThrough = false;
            var alloc = GetAllocation(countryCode);
            if (alloc == null) return SixtyMeterReason.None;

            string m = Norm(mode);
            bool known = TransmitBandLockout.KindOf(m) != null;
            var placements = TransmittedEmission(carrierHz, known ? m : "", txFilterLow, txFilterHigh);

            // Not on 60 m: never judged here. The signal touches the band when any
            // placement of it does.
            if (!TouchesTheBand(placements)) return SixtyMeterReason.None;

            if (m == "RTTY") { rttyLetThrough = true; return SixtyMeterReason.None; }

            var seg = alloc.Value.Segment;
            if (!known)
            {
                bool onPlace = ChannelAt(alloc.Value, carrierHz) != null || (seg != null && InSegment(seg, carrierHz));
                return onPlace ? SixtyMeterReason.None : SixtyMeterReason.Outside;
            }

            // A FreeDV mode whose side is not established is judged both ways,
            // and refused when either placement is.
            foreach (var e in placements)
            {
                var reason = JudgePlaced(countryCode, alloc.Value, carrierHz, m, e.Low, e.High, e.Estimate);
                if (reason != SixtyMeterReason.None) return reason;
            }
            return SixtyMeterReason.None;
        }

        /// <summary>Whether any placement of a signal touches the 60 m band (5.300 to
        /// 5.500 MHz, the band table's own): the one test of "on 60 m" that the rule,
        /// the power ceiling (<see cref="PlaceOf"/>) and the filter window share.</summary>
        private static bool TouchesTheBand(List<(long Low, long High, Estimate Estimate)> placements)
        {
            var band = HamBands.Bands.Query(HamBands.Bands.BandNames.m60);
            if (band == null) return false;
            foreach (var e in placements)
                if (e.High >= (long)band.Low && e.Low <= (long)band.High) return true;
            return false;
        }

        // ---------------- Tune ----------------

        /// <summary>
        /// Whether a Tune carrier at the dial <paramref name="dialHz"/> in
        /// <paramref name="mode"/> would fall outside every channel and the segment, the
        /// one 60 m rule Tune is asked (ruled by Noel 2026-12-17, night question J1:
        /// "refuse Tune on 60 meters only when its carrier would fall outside every
        /// channel and the segment; otherwise keep it exempt"). False off 60 m, and in a
        /// country with no allocation.
        /// </summary>
        /// <remarks>
        /// <para><b>Where the Tune carrier sits is not established.</b> FlexLib says only
        /// that Tune is a single or a two tone (<c>transmit set tune_mode</c>); nothing in
        /// it, in our code or in the register measures the carrier's offset from the dial
        /// in each mode. FlexRadio staff say Tune greys out when the transmit filter
        /// exceeds a channel, which suggests the radio judges Tune by the transmit
        /// passband, but that is the radio's own check, not a measurement.</para>
        /// <para><b>So the carrier is taken to be anywhere it could be</b>: at the dial,
        /// or anywhere in the transmitted signal as <see cref="TransmittedEmission"/>
        /// places it (above the dial in the upper sideband modes, below it in the lower,
        /// either side in AM, 150 Hz centred for CW). Tune is refused only when ALL of
        /// that is outside every channel's 2.8 kHz and outside the segment. A carrier that
        /// could be on a channel or in the segment is let through: the ruling's "only".
        /// The other reading, refusing when any part could be outside, would refuse Tune
        /// at a USB channel dial (5330.5 kHz is outside channel 1's 2.8 kHz, which starts
        /// at 5330.6) wherever the carrier really sits at the dial.</para>
        /// </remarks>
        public static bool TuneCarrierOutside(string countryCode, ulong dialHz, string? mode,
            int txFilterLow, int txFilterHigh)
        {
            var alloc = GetAllocation(countryCode);
            if (alloc == null || dialHz == 0) return false;
            string m = Norm(mode);
            bool known = TransmitBandLockout.KindOf(m) != null;
            var placements = TransmittedEmission(dialHz, known ? m : "", txFilterLow, txFilterHigh);
            long low = (long)dialHz, high = (long)dialHz;
            foreach (var e in placements)
            {
                if (e.Low < low) low = e.Low;
                if (e.High > high) high = e.High;
            }
            var extent = new List<(long Low, long High, Estimate Estimate)> { (low, high, Estimate.Measured) };
            if (!TouchesTheBand(extent)) return false;
            foreach (var ch in alloc.Value.Channels)
            {
                long edgeLow = (long)ch.CentreHz - MaxWidthHz / 2, edgeHigh = (long)ch.CentreHz + MaxWidthHz / 2;
                if (high >= edgeLow && low <= edgeHigh) return false;
            }
            if (alloc.Value.Segment is { } seg && high >= (long)seg.StartHz && low <= (long)seg.EndHz) return false;
            return true;
        }

        // ---------------- the power ceiling's place, and the filter window ----------------

        /// <summary>
        /// Where a transmission sits for the 60 m power caps
        /// (<see cref="PowerCeiling.For"/>): off the band, on a channel, in the
        /// segment, or on 60 m but on neither. Judged at the DIAL, the place the
        /// rule's own <see cref="JudgeTransmission"/> names first (a recognised
        /// channel dial, else the segment when the dial is inside it), so the
        /// power judge and the rule never disagree about where a signal is.
        /// </summary>
        /// <remarks>
        /// <para>"On 60 m" is the rule's own test: any placement of the emission
        /// touches the band (<see cref="TouchesTheBand"/>), with the mode's
        /// filter as <see cref="JudgeTransmission"/> places it. RTTY is placed
        /// here like any other mode: the rule lets RTTY through unjudged, but the
        /// power cap applies to it.</para>
        /// <para>A country with no allocation is off the band: no cap.</para>
        /// </remarks>
        public static SixtyMeterPlace PlaceOf(string countryCode, ulong carrierHz, string? mode,
            int txFilterLow, int txFilterHigh)
        {
            var alloc = GetAllocation(countryCode);
            if (alloc == null || carrierHz == 0) return SixtyMeterPlace.OffBand;
            string m = Norm(mode);
            bool known = TransmitBandLockout.KindOf(m) != null;
            if (!TouchesTheBand(TransmittedEmission(carrierHz, known ? m : "", txFilterLow, txFilterHigh)))
                return SixtyMeterPlace.OffBand;
            if (ChannelAt(alloc.Value, carrierHz) != null) return SixtyMeterPlace.Channel;
            if (alloc.Value.Segment is { } seg && InSegment(seg, carrierHz)) return SixtyMeterPlace.Segment;
            return SixtyMeterPlace.Outside;
        }

        /// <summary>
        /// The lawful transmit-filter window for a transmission at
        /// <paramref name="carrierHz"/> in <paramref name="mode"/>, in FlexLib's
        /// own units (audio offsets from the carrier, both 0 or more, the mode
        /// giving the side); null where no window applies.
        /// </summary>
        /// <remarks>
        /// <para>Built on this class's own arithmetic, never a copy of the edges:
        /// the place is <see cref="ChannelAt"/> then the segment, as
        /// <see cref="JudgePlaced"/> names it, and the edges are the channel's
        /// centre plus and minus half of <see cref="MaxWidthHz"/> or the segment's
        /// own.</para>
        /// <para><b>On a channel, USB and Digital USB:</b> the whole emission
        /// inside the centre plus and minus 1.4 kHz. At the lawful dial, 1.5 kHz
        /// below the centre, that is low at least 100 Hz and high at most 2,900.
        /// Every other mode has no window on a channel: CW is judged at its 150 Hz,
        /// not by the filter, and the rest are refused by the rule.</para>
        /// <para><b>In the segment, the sideband modes</b> (USB, Digital USB and
        /// FreeDV upper above the carrier; LSB, Digital LSB and FreeDV lower below
        /// it, mirrored): both RF edges inside 5351.5 to 5366.5 kHz, and never
        /// wider than 2.8 kHz (97.303(h)(3), 97.307(f)(14)(i)). CW, RTTY (let
        /// through unjudged by the rule), the AM and FM families and a FreeDV mode
        /// whose side is not established have no window.</para>
        /// <para><b>On a channel, only at its dial</b> (ruled by Noel 2026-12-16): a
        /// USB or Digital USB dial recognised as on the channel but not exactly on its
        /// dial (<see cref="IsValidSixtyMeterFrequency"/>) has no window, so the hold
        /// never makes an unlawful frequency fit, and the radio's refusal stands.</para>
        /// <para>Null too when the place leaves no room for a 50 Hz filter (the
        /// radio's own minimum): near a segment edge the dial is what is wrong, and
        /// the rule refuses.</para>
        /// </remarks>
        public static TransmitFilterWindow? TransmitFilterWindowFor(string countryCode, ulong carrierHz, string? mode)
        {
            var alloc = GetAllocation(countryCode);
            if (alloc == null || carrierHz == 0) return null;
            string m = Norm(mode);
            long c = (long)carrierHz;
            long lowMin, highMax;
            if (ChannelAt(alloc.Value, carrierHz) is { } ch)
            {
                if (m is not ("USB" or "DIGU")) return null;
                // Only on the channel's own dial (ruled by Noel 2026-12-16): off it,
                // the frequency itself is unlawful, and the radio's refusal and the
                // dial sentence must stand rather than a filter that makes it fit.
                if (carrierHz != ChannelDialHz(ch, m)) return null;
                lowMin = (long)ch.CentreHz - MaxWidthHz / 2 - c;
                highMax = (long)ch.CentreHz + MaxWidthHz / 2 - c;
            }
            else if (alloc.Value.Segment is { } seg && InSegment(seg, carrierHz))
            {
                switch (m)
                {
                    case "USB":
                    case "DIGU":
                    case "FDVU":
                        lowMin = (long)seg.StartHz - c;
                        highMax = (long)seg.EndHz - c;
                        break;
                    case "LSB":
                    case "DIGL":
                    case "FDVL":
                        lowMin = c - (long)seg.EndHz;
                        highMax = c - (long)seg.StartHz;
                        break;
                    default:
                        return null;
                }
            }
            else return null;

            if (lowMin < 0) lowMin = 0;
            if (highMax - lowMin < MinimumFilterGapHz) return null;
            return new TransmitFilterWindow((int)lowMin, (int)highMax, (int)MaxWidthHz);
        }

        /// <summary>
        /// True when the transmit slice is on 60 m in a sideband mode that the filter
        /// hold would keep inside a window, and there is no window it fits: the place
        /// leaves less than 50 Hz (near a segment edge), or the dial is on 60 m but on
        /// no channel and outside the segment. That is not leaving 60 m (repair round
        /// 1, item 8): the hold neither narrows nor puts back there, and the key-down
        /// judge refuses and explains. A mode with no window at all (CW, AM, FM,
        /// RTTY, and LSB on a channel) is not this case.
        /// </summary>
        public static bool TransmitFilterHasNoRoom(string countryCode, ulong carrierHz, string? mode,
            int txFilterLow, int txFilterHigh)
        {
            if (TransmitFilterWindowFor(countryCode, carrierHz, mode) != null) return false;
            string m = Norm(mode);
            bool sideband = m is "USB" or "DIGU" or "FDVU" or "LSB" or "DIGL" or "FDVL";
            return PlaceOf(countryCode, carrierHz, mode, txFilterLow, txFilterHigh) switch
            {
                // On a channel's dial there is always a window; off the dial is
                // treated as leaving, so a narrowing is put back (ruled 2026-12-16).
                SixtyMeterPlace.Channel => false,
                SixtyMeterPlace.Segment => sideband,
                SixtyMeterPlace.Outside => sideband,
                _ => false,
            };
        }

        /// <summary>The narrowest transmit filter the radio takes: FlexLib keeps its two
        /// edges at least this far apart (<c>Radio.TXFilterLow</c> and <c>TXFilterHigh</c>).</summary>
        internal const int MinimumFilterGapHz = 50;

        /// <summary>
        /// The 60 m rule for one placement of the emission
        /// (<paramref name="low"/> to <paramref name="high"/>, hertz) of a known
        /// mode <paramref name="m"/> (not RTTY) at <paramref name="carrierHz"/>.
        /// The judge's own legality table: see <see cref="JudgeTransmission"/>.
        /// </summary>
        private static SixtyMeterReason JudgePlaced(string countryCode, (Channel[] Channels, Segment? Segment) alloc,
            ulong carrierHz, string m, long low, long high, Estimate estimate)
        {
            var seg = alloc.Segment;
            bool channelMode = m is "USB" or "DIGU" or "CW";
            // The emission reason says what was measured: the radio's own filter,
            // or an estimate (CW's 150 Hz, or the default filter assumed).
            var emission = estimate switch
            {
                Estimate.Cw => SixtyMeterReason.EmissionCwEstimated,
                Estimate.FilterAssumed => SixtyMeterReason.EmissionFilterAssumed,
                _ => SixtyMeterReason.Emission,
            };

            // The dial names its place first: a recognised channel dial, else the
            // segment when the dial is inside it, else a channel the signal is on.
            var ch = ChannelAt(alloc, carrierHz);
            if (ch == null && !(seg != null && InSegment(seg, carrierHz)))
                ch = channelMode ? ChannelReachedBy(alloc, low, high) : ChannelHolding(alloc, low, high);
            if (ch != null)
            {
                if (!channelMode) return SixtyMeterReason.ChannelMode;
                if (!IsValidSixtyMeterFrequency(countryCode, carrierHz, m)) return SixtyMeterReason.Dial;
                if (high - low > MaxWidthHz) return emission;
                long edgeLow = (long)ch.CentreHz - MaxWidthHz / 2, edgeHigh = (long)ch.CentreHz + MaxWidthHz / 2;
                return low >= edgeLow && high <= edgeHigh ? SixtyMeterReason.None : emission;
            }

            if (seg != null && high >= (long)seg.StartHz && low <= (long)seg.EndHz)
            {
                if (IsFmFamily(m)) return SixtyMeterReason.TooWideMode;
                if (high - low > MaxWidthHz) return emission;
                return low >= (long)seg.StartHz && high <= (long)seg.EndHz ? SixtyMeterReason.None : emission;
            }

            // Refused, as outside. The REASON only (repair round 2 of junk box batch
            // 31): a mode the channels do not take, dialled inside a channel's
            // centre plus and minus 1.4 kHz, is told what JJ Flexible allows on a
            // channel rather than that it is outside the channels. Placed here, at
            // the last line, so no verdict changes: reaching it already means the
            // verdict is Outside. Never by widening ChannelAt, which the snap, the
            // arrival code and the unknown-mode admission share.
            if (!channelMode && ChannelSpanning(alloc, carrierHz) != null) return SixtyMeterReason.ChannelMode;
            return SixtyMeterReason.Outside;
        }

        /// <summary>The channel whose 2.8 kHz (centre plus and minus 1.4 kHz) holds the dial, for a reason only.</summary>
        private static Channel? ChannelSpanning((Channel[] Channels, Segment? Segment) alloc, ulong carrierHz)
        {
            foreach (var ch in alloc.Channels)
            {
                long edgeLow = (long)ch.CentreHz - MaxWidthHz / 2, edgeHigh = (long)ch.CentreHz + MaxWidthHz / 2;
                if ((long)carrierHz >= edgeLow && (long)carrierHz <= edgeHigh) return ch;
            }
            return null;
        }

        /// <summary>The FM modes and D-STAR: far wider than 2.8 kHz whatever the filter.</summary>
        private static bool IsFmFamily(string m) => m is "FM" or "NFM" or "DFM" or "DSTR";

        /// <summary>The widest emission allowed on 60 m, and a channel's width (97.303(h)(3), 97.307(f)(14)).</summary>
        private const long MaxWidthHz = 2_800;

        /// <summary>What an emission's extent rests on.</summary>
        private enum Estimate
        {
            /// <summary>The radio's own reported transmit filter.</summary>
            Measured,
            /// <summary>CW, judged as 150 Hz centred on the carrier.</summary>
            Cw,
            /// <summary>The transmit filter was not reported, so the app's default was assumed.</summary>
            FilterAssumed,
        }

        /// <summary>
        /// CW's width, centred on the carrier: 150HA1A, the designator 97.303(h)(3)
        /// gives for CW on the channels. Using it in the segment too is an
        /// extrapolation, the orchestrator's decision (repair round 1 of junk box
        /// batch 31). Never the 500 Hz of <see cref="NominalEmission"/>, which is a
        /// navigation margin and refused lawful CW 100 Hz inside the segment.
        /// Shared with the TX band lockout, which judges CW at this width on every
        /// band (<see cref="TransmitBandLockout.JudgedEdges"/>, repair round 2).
        /// </summary>
        internal const long CwWidthHz = 150;

        /// <summary>
        /// Where the transmitted signal sits, the judge's own emission model:
        /// one placement for every mode but a FreeDV mode whose side is not
        /// established, which has two.
        /// </summary>
        /// <remarks>
        /// <para>USB, Digital USB, FreeDV and FreeDV upper: the transmit filter
        /// above the carrier. LSB, Digital LSB and FreeDV lower: below it. AM,
        /// SAM, DSB and AME: the carrier plus and minus the filter's high edge. With
        /// the filter not reported (both edges 0), the app's default transmit
        /// filter, 100 to 2,900 Hz (<see cref="TransmitBandLockout.TransmitFilterOrDefault"/>),
        /// marked as assumed.</para>
        /// <para>CW: 150 Hz centred on the carrier, marked as estimated. RTTY
        /// (let through, never judged): 500 Hz centred, only to ask whether it
        /// touches 60 m. The FM modes and a mode with no entry: the filter's high
        /// edge either side, again only to ask whether the signal touches 60 m.</para>
        /// <para>None of this is <see cref="NominalEmission"/>, which the snap and
        /// the arrival use and this judge must not change.</para>
        /// </remarks>
        private static List<(long Low, long High, Estimate Estimate)> TransmittedEmission(ulong carrierHz, string m, int txLow, int txHigh)
        {
            long c = (long)carrierHz;
            var (lo, hi, assumed) = TransmitBandLockout.TransmitFilterOrDefault(txLow, txHigh);
            var filter = assumed ? Estimate.FilterAssumed : Estimate.Measured;
            (long, long, Estimate) upper = (c + lo, c + hi, filter);
            (long, long, Estimate) lower = (c - hi, c - lo, filter);
            var list = new List<(long Low, long High, Estimate Estimate)>(2);
            switch (m)
            {
                case "USB":
                case "DIGU":
                case "FDV":
                case "FDVU":
                    list.Add(upper);
                    break;
                case "LSB":
                case "DIGL":
                case "FDVL":
                    list.Add(lower);
                    break;
                case "AM":
                case "SAM":
                case "DSB":
                case "AME":   // FlexLib's other AM-family mode (repair round 2), judged like AM
                    list.Add((c - hi, c + hi, filter));
                    break;
                case "CW":
                    list.Add((c - CwWidthHz / 2, c + CwWidthHz / 2, Estimate.Cw));
                    break;
                case "RTTY":
                    list.Add((c - 250, c + 250, Estimate.Measured));
                    break;
                default:
                    if (m.StartsWith("FDV", StringComparison.Ordinal))
                    {
                        list.Add(upper);
                        list.Add(lower);
                        break;
                    }
                    list.Add((c - hi, c + hi, filter));
                    break;
            }
            return list;
        }

        /// <summary>The channel whose 2.8 kHz holds the whole signal, for a mode the
        /// channels do not take: such a signal is on that channel, while one that only
        /// reaches into it from a gap is outside.</summary>
        private static Channel? ChannelHolding((Channel[] Channels, Segment? Segment) alloc, long low, long high)
        {
            foreach (var ch in alloc.Channels)
            {
                long edgeLow = (long)ch.CentreHz - MaxWidthHz / 2, edgeHigh = (long)ch.CentreHz + MaxWidthHz / 2;
                if (low >= edgeLow && high <= edgeHigh) return ch;
            }
            return null;
        }

        /// <summary>The channel whose 2.8 kHz the signal reaches into, when the dial is
        /// not one <see cref="ChannelAt"/> recognises: a signal on a channel at the
        /// wrong dial is a wrong dial, not "outside the channels".</summary>
        private static Channel? ChannelReachedBy((Channel[] Channels, Segment? Segment) alloc, long low, long high)
        {
            foreach (var ch in alloc.Channels)
            {
                long edgeLow = (long)ch.CentreHz - MaxWidthHz / 2, edgeHigh = (long)ch.CentreHz + MaxWidthHz / 2;
                if (high >= edgeLow && low <= edgeHigh) return ch;
            }
            return null;
        }

        /// <summary>
        /// The lawful dial nearest <paramref name="frequencyHz"/> for the mode
        /// the slice will end in there. Unchanged when it is already lawful.
        /// Used by band memory and the band jump; typed entry does not snap.
        /// </summary>
        /// <remarks>
        /// <para>The place is the channel the dial is on (its centre or its
        /// phone and data dial, within 100 Hz), else the segment when the dial is
        /// inside it, else whichever channel or the segment is nearest. On a
        /// channel the answer is <see cref="ChannelDialHz"/> for
        /// <see cref="ChannelFinalMode"/>; in the segment it is the nearest dial
        /// at which the final mode's nominal emission fits inside the edges.</para>
        /// <para>So every operator's remembered 60 m USB at 5332.0 kHz, written
        /// by the old channel stops, comes back as 5330.5, and a correct 5330.5
        /// stays where it is. A country with no allocation is left alone.</para>
        /// </remarks>
        public static ulong SnapToDial(string countryCode, ulong frequencyHz, string? mode)
        {
            var alloc = GetAllocation(countryCode);
            if (alloc == null) return frequencyHz;

            Channel? ch = ChannelAt(alloc.Value, frequencyHz);
            bool toSegment = false;
            if (ch == null)
            {
                var seg0 = alloc.Value.Segment;
                if (seg0 != null && InSegment(seg0, frequencyHz))
                {
                    toSegment = true;
                }
                else
                {
                    ulong best = ulong.MaxValue;
                    foreach (var c in alloc.Value.Channels)
                    {
                        ulong d = System.Math.Min(Distance(frequencyHz, c.CentreHz),
                            Distance(frequencyHz, c.CentreHz - CarrierBelowCentreHz));
                        if (d < best) { best = d; ch = c; }
                    }
                    if (seg0 != null)
                    {
                        ulong d = frequencyHz < seg0.StartHz ? seg0.StartHz - frequencyHz : frequencyHz - seg0.EndHz;
                        if (d < best) { ch = null; toSegment = true; }
                    }
                }
            }

            if (ch != null) return ChannelDialHz(ch, ChannelFinalMode(mode));
            if (!toSegment) return frequencyHz;

            var seg = alloc.Value.Segment!;
            var e = NominalEmission(SegmentFinalMode(mode))!.Value;
            long lowest = (long)seg.StartHz - e.Low;
            long highest = (long)seg.EndHz - e.High;
            long f = (long)frequencyHz;
            if (f < lowest) f = lowest;
            if (f > highest) f = highest;
            return (ulong)f;
        }

        /// <summary>
        /// Where 60 m starts with nothing remembered: the first channel's dial
        /// for the mode the slice will end in there (5330.5 kHz in USB, 5332.0
        /// in CW). A country with no allocation uses the US table, as before.
        /// </summary>
        public static ulong DefaultDialHz(string countryCode, string? mode)
        {
            var alloc = GetAllocation(countryCode) ?? GetAllocation("US")!;
            return ChannelDialHz(alloc.Value.Channels[0], ChannelFinalMode(mode));
        }
    }
    /// <summary>Where a transmission sits for the 60 m power caps (<see cref="SixtyMeterChannels.PlaceOf"/>).</summary>
    public enum SixtyMeterPlace
    {
        /// <summary>Not on 60 m, or in a country with no 60 m allocation.</summary>
        OffBand,
        /// <summary>The dial on one of the channels.</summary>
        Channel,
        /// <summary>The dial inside the segment.</summary>
        Segment,
        /// <summary>On 60 m, but the dial is on no channel and outside the segment: the rule refuses it.</summary>
        Outside,
    }

    /// <summary>
    /// The lawful transmit filter on 60 m for one place and mode
    /// (<see cref="SixtyMeterChannels.TransmitFilterWindowFor"/>), in FlexLib's
    /// units: <c>Radio.TXFilterLow</c> and <c>TXFilterHigh</c>, hertz from the
    /// carrier, both 0 or more.
    /// </summary>
    /// <param name="LowMin">The low edge may not be under this.</param>
    /// <param name="HighMax">The high edge may not be over this.</param>
    /// <param name="MaxWidth">High minus low may not be over this (2,800 Hz).</param>
    public readonly record struct TransmitFilterWindow(int LowMin, int HighMax, int MaxWidth)
    {
        /// <summary>Whether a filter already lies inside the window.</summary>
        public bool Holds(int low, int high) => low >= LowMin && high <= HighMax && high - low <= MaxWidth;

        /// <summary>
        /// The filter narrowed into the window, moving the OUTER edge: the high
        /// edge comes down to the window and to the width; the low edge rises
        /// only when it is under the window. In every sideband mode the high edge
        /// is the outer one (RF high in USB, RF low in LSB), so the operator's
        /// low cut is kept wherever the window allows. Null when the filter and the
        /// window share less than the radio's 50 Hz minimum: there is no part of
        /// the filter to keep, and nothing is chosen in its place.
        /// </summary>
        /// <remarks>
        /// Until repair round 1 (item 8) a filter with no room fell back to the
        /// whole window, which could widen it (0 to 100 Hz on a channel became 100
        /// to 2,900) or open its inner edge. A narrowing never does either; the
        /// key-down judge explains a filter that does not fit.
        /// </remarks>
        public (int Low, int High)? Narrow(int low, int high)
        {
            int l = low < LowMin ? LowMin : low;
            int h = high > HighMax ? HighMax : high;
            if (h - l > MaxWidth) h = l + MaxWidth;
            if (h - l < SixtyMeterChannels.MinimumFilterGapHz) return null;
            return (l, h);
        }
    }
}
