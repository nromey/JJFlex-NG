#nullable enable
using System;
using HamBands;

namespace Radios
{
    /// <summary>Why a power ceiling applies (<see cref="PowerCeiling.For"/>).</summary>
    public enum PowerCeilingReason
    {
        /// <summary>No ceiling: power is the operator's.</summary>
        None = 0,
        /// <summary>Dummy Load mode: the lowest power this radio allows.</summary>
        DummyLoad,
        /// <summary>The transmit slice is on a 60 m channel: the radio's channel figure.</summary>
        SixtyMeterChannel,
        /// <summary>The transmit slice is in the 60 m segment: the radio's segment figure.</summary>
        SixtyMeterSegment,
        /// <summary>On 60 m, but on no channel and outside the segment: the lower of the two figures
        /// (the safe direction; the 60 m rule refuses the key anyway).</summary>
        SixtyMeterOutside,
        /// <summary>30 m, 200 W for every class (97.313(c)(1)).</summary>
        ThirtyMeter,
        /// <summary>Novice and Technician, 200 W on their HF segments (97.313(c)(2)).</summary>
        ClassSegment,
    }

    /// <summary>
    /// What a 0 to 100 power setting means on this radio: units of the PA's
    /// maximum. One conversion, shared by the hold, the setter chokepoint, the
    /// key-down backstop and the power fields, so they all compare in units.
    /// </summary>
    /// <param name="MaxWatts">The PA's maximum, in watts: a setting of 100.</param>
    /// <param name="Source">Where the maximum came from, for the trace.</param>
    /// <remarks>
    /// <para><b>FLEX-6000 and FLEX-8000:</b> 100 W, so a setting of N is N watts
    /// (FlexLib's own documentation).</para>
    /// <para><b>Aurora (an <c>AU-</c> model):</b> the setting is a percentage of
    /// the band's maximum, 500 W on HF (ruled by Noel 2026-12-12, Q8, and the
    /// research since). No cap in this design lives on 6 m, so no 6 m branch
    /// exists: a stale 200 W maximum carried to HF would allow 2.5 times the
    /// power.</para>
    /// <para><b>A reported maximum may only RAISE the model's.</b> FlexLib's
    /// <c>Radio.MaxInternalPaPowerWatts</c> starts at 100 and changes only on a
    /// report, so reading it cannot tell a report from the default; the hold
    /// passes a value only once a change event was seen. A larger maximum gives
    /// fewer units for the same watts, which is the safe direction for a cap; a
    /// smaller one is ignored for the same reason.</para>
    /// <para><b>Units round DOWN.</b> On an Aurora a figure under 5 W is 0
    /// units, which is no RF at all; whoever says so must say that, not a
    /// lowering to that many watts.</para>
    /// </remarks>
    public readonly record struct PowerScale(int MaxWatts, string Source)
    {
        /// <summary>The FLEX-6000 and FLEX-8000 PA, and the scale with no model known.</summary>
        public const int StandardPaCeilingWatts = 100;

        /// <summary>An Aurora's HF maximum.</summary>
        public const int AuroraPaCeilingWatts = 500;

        /// <summary>Whether <paramref name="model"/> is an Aurora (AU-510, AU-520 and their M forms).</summary>
        public static bool IsAurora(string? model) =>
            model != null && model.Trim().StartsWith("AU-", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The scale for <paramref name="model"/>, with the radio's reported
        /// maximum when one was REPORTED (a change event seen), else null.
        /// </summary>
        public static PowerScale For(string? model, int? reportedMaxWatts)
        {
            bool aurora = IsAurora(model);
            int modelMax = aurora ? AuroraPaCeilingWatts : StandardPaCeilingWatts;
            if (reportedMaxWatts is int reported && reported > modelMax)
                return new PowerScale(reported, "reported " + reported.ToString(System.Globalization.CultureInfo.InvariantCulture) + " W");
            return new PowerScale(modelMax, (aurora ? "Aurora model " : "model ")
                + modelMax.ToString(System.Globalization.CultureInfo.InvariantCulture) + " W"
                + (reportedMaxWatts is int r ? ", report of " + r.ToString(System.Globalization.CultureInfo.InvariantCulture) + " W not lower" : ""));
        }

        /// <summary>The scale with no model known: 100 W, a setting of N is N watts.</summary>
        public static PowerScale Standard => new(StandardPaCeilingWatts, "model 100 W");

        /// <summary>The setting, 0 to 100, that holds at most <paramref name="watts"/>; rounded down.</summary>
        public int UnitsFor(int watts)
        {
            if (watts <= 0 || MaxWatts <= 0) return 0;
            long units = (long)watts * 100 / MaxWatts;
            return (int)Math.Min(100, units);
        }

        /// <summary>The nominal watts a setting of <paramref name="units"/> gives.</summary>
        public double WattsAt(int units) => Math.Max(0, units) * (double)MaxWatts / 100.0;
    }

    /// <summary>
    /// The radio's two 60 m figures, in watts of the radio's own output: null
    /// means no cap for that place (design 4.6, "it's up to the op").
    /// </summary>
    /// <remarks>
    /// <para>The defaults are Part 97's recommendation for a dipole with no
    /// amplifier, where the radio's output and the ERP are the same number
    /// (97.313(i)): 100 W ERP on the channels and 9.15 W ERP in the segment,
    /// so 100 and 9 (ruled by Noel 2026-12-12, Q2).</para>
    /// <para><b>The seam for a helper.</b> A future calculator that works the
    /// figures out from an antenna and an amplifier (an ERP helper, not built
    /// here) fills these two numbers and nothing else: the judge, the hold and
    /// the fields read only this pair.</para>
    /// </remarks>
    public readonly record struct PowerCeilingFigures(int? ChannelWatts, int? SegmentWatts)
    {
        /// <summary>Part 97's channel figure for a dipole with no amplifier.</summary>
        public const int Part97ChannelCeilingWatts = 100;

        /// <summary>Part 97's segment figure for a dipole with no amplifier, 9.15 W ERP rounded down.</summary>
        public const int Part97SegmentCeilingWatts = 9;

        /// <summary>The Part 97 figures, which every radio starts with.</summary>
        public static PowerCeilingFigures Part97 => new(Part97ChannelCeilingWatts, Part97SegmentCeilingWatts);

        /// <summary>The figures a radio's settings hold.</summary>
        public static PowerCeilingFigures From(RadioConfig config) =>
            new(config.SixtyMeterChannelCapWatts, config.SixtyMeterSegmentCapWatts);

        /// <summary>The largest figure Settings takes, in watts: the largest PA among
        /// the radios supported, an Aurora's 500 W.</summary>
        public const int FigureCeilingWatts = PowerScale.AuroraPaCeilingWatts;

        /// <summary>
        /// A figure as typed in Settings: empty is no cap for that place (null), and a
        /// whole number of watts from 0 to <see cref="FigureCeilingWatts"/> is that figure.
        /// Anything else is refused, so a figure is never guessed at.
        /// </summary>
        public static bool TryParseFigure(string? text, out int? watts)
        {
            watts = null;
            string t = (text ?? "").Trim();
            if (t.Length == 0) return true;
            if (!int.TryParse(t, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int w)
                || w > FigureCeilingWatts) return false;
            watts = w;
            return true;
        }

        /// <summary>A figure as Settings shows it: empty for no cap.</summary>
        public static string FigureText(int? watts) =>
            watts?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }

    /// <summary>Everything <see cref="PowerCeiling.For"/> judges, as one reading.</summary>
    public sealed record PowerCeilingInputs
    {
        /// <summary>Dummy Load mode is on. Judged before everything else, and
        /// independent of the rules boxes and of the transmit slice.</summary>
        public bool DummyLoad { get; init; }

        /// <summary>Dummy Load mode engaged at zero through the one way there on a
        /// radio with a floor (Test your microphone): the ceiling stays at zero
        /// until Dummy Load mode is released, not only while it engages (repair
        /// round 2, item 5).</summary>
        public bool DummyLoadAtZero { get; init; }

        /// <summary>The radio's model, for its power floor (<see cref="RadioPowerFloor"/>).</summary>
        public string? Model { get; init; }

        /// <summary>The radio's power scale (<see cref="PowerScale.For"/>).</summary>
        public PowerScale Scale { get; init; } = PowerScale.Standard;

        /// <summary>The operator's licence settings: the 60 m and 30 m caps ride
        /// <see cref="LicenseConfig.EnforceTxRules"/>, the class limit rides
        /// <see cref="LicenseConfig.TxLockout"/>. Null: no operator, no cap but Dummy Load mode.</summary>
        public LicenseConfig? License { get; init; }

        /// <summary>The transmit slice of ours (<see cref="FlexBase.TransmitSliceSignal"/>).
        /// Never the selected slice. Null: none of ours transmits, so no cap but Dummy Load mode.</summary>
        public TransmitSliceReading? Transmit { get; init; }

        /// <summary>The radio's two 60 m figures.</summary>
        public PowerCeilingFigures Figures { get; init; } = PowerCeilingFigures.Part97;
    }

    /// <summary>
    /// The power ceiling that applies now, and why: one pure judge for the
    /// hold, the setter chokepoint, the key-down backstop and the power fields
    /// (the transmit power caps design, section 4.1).
    /// </summary>
    /// <param name="Reason">Why it applies; <see cref="PowerCeilingReason.None"/> for no ceiling.</param>
    /// <param name="Watts">The ceiling's figure in watts, as the operator set it or the rule gives it.</param>
    /// <param name="Units">The highest 0 to 100 setting allowed (<see cref="PowerScale.UnitsFor"/>).</param>
    /// <param name="AtFloor">The figure is under the radio's power floor, so the ceiling is the floor.</param>
    public readonly record struct PowerCeiling(PowerCeilingReason Reason, int Watts, int Units, bool AtFloor = false)
    {
        /// <summary>No ceiling.</summary>
        public static PowerCeiling None => new(PowerCeilingReason.None, 0, 100);

        /// <summary>A ceiling applies.</summary>
        public bool Applies => Reason != PowerCeilingReason.None;

        /// <summary>One of the 60 m caps, governed by the 60 m rules box.</summary>
        public bool IsSixtyMeter => Reason is PowerCeilingReason.SixtyMeterChannel
            or PowerCeilingReason.SixtyMeterSegment or PowerCeilingReason.SixtyMeterOutside;

        /// <summary>Whether a setting of <paramref name="units"/> is above this ceiling.</summary>
        public bool IsExceededBy(int units) => Applies && units > Units;

        /// <summary>The 30 m and class limits: Part 97's own fixed figure, transmitter PEP.</summary>
        public const int ClassCeilingWatts = 200;

        /// <summary>
        /// The ceiling that applies now: the lowest of every cap that applies,
        /// or none.
        /// </summary>
        /// <remarks>
        /// <para><b>Dummy Load mode first</b> (ruled by Noel 2026-12-15 19:36): the
        /// lowest power this radio allows, 0 where the radio runs at 0 and its
        /// floor where one applies (<see cref="RadioPowerFloor"/>). It needs no
        /// rules box and no transmit slice, and nothing lower exists, so it is the
        /// hold's target: every other cap is floored at the same floor, so Dummy
        /// Load mode's is never above it and the stricter wins. That makes this the
        /// HOLD's ceiling only. The key-down backstop asks
        /// <see cref="IndependentOfDummyLoad"/>, because Dummy Load mode never
        /// refuses on its own account and must not hide a limit that does
        /// (repair round 6, item 1).</para>
        /// <para><b>Only the transmit slice is judged,</b> never the selected one:
        /// a split with the receive slice in the segment and the transmit slice on
        /// 20 m does not lower 20 m power. With no transmit slice of ours (another
        /// client holds transmit, or <c>TXFrequency</c> reads 0) there is no cap
        /// but Dummy Load mode.</para>
        /// <para><b>The 60 m caps ride the 60 m rules box</b>
        /// (<see cref="LicenseConfig.EnforceTxRules"/>): the place is
        /// <see cref="SixtyMeterChannels.PlaceOf"/>, so the power judge and the rule
        /// agree about where a signal is, and RTTY (let through by the rule) is
        /// capped like any other mode. A figure left empty is no cap for that place.
        /// On 60 m but on no channel and outside the segment, the lower figure.</para>
        /// <para><b>30 m, 200 W for every class, rides the same box;</b> Novice and
        /// Technician, 200 W on 3.525 to 3.600, 7.025 to 7.125, 21.025 to 21.200 and
        /// 28.000 to 28.500 MHz, ride the TX band lockout. Both are Part 97's, so
        /// both apply only to an operator whose country is the US. That placement
        /// is the orchestrator's reading of Noel's "no objection" (Q6), not his
        /// ruling. On a 100 W radio they never bind; they act on an Aurora.</para>
        /// <para><b>Every frequency the transmit slice may use is judged</b>
        /// (<see cref="TransmitSliceReading.AlsoJudgeHz"/> and
        /// <see cref="TransmitSliceReading.ThirdJudgeHz"/>), and the lowest ceiling
        /// wins.</para>
        /// <para><b>The floor wins over a cap</b> on a radio that cannot run lower
        /// (<see cref="RadioPowerFloor"/>): the ceiling is the floor and says so
        /// (<see cref="AtFloor"/>).</para>
        /// </remarks>
        public static PowerCeiling For(PowerCeilingInputs inputs)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            var scale = inputs.Scale;
            int floorWatts = RadioPowerFloor.Watts(inputs.Model);
            int floorUnits = floorWatts <= 0 ? 0 : Math.Max(1, scale.UnitsFor(floorWatts));

            if (inputs.DummyLoad && inputs.DummyLoadAtZero)
                return new PowerCeiling(PowerCeilingReason.DummyLoad, 0, 0);
            if (inputs.DummyLoad)
                return new PowerCeiling(PowerCeilingReason.DummyLoad, floorWatts, floorUnits, AtFloor: floorWatts > 0);

            var license = inputs.License;
            if (license == null || inputs.Transmit is not TransmitSliceReading t || t.Hz == 0UL)
                return None;

            var best = None;
            foreach (ulong hz in Frequencies(t))
            {
                var here = AtOne(hz, t, license, inputs.Figures);
                if (here.Reason != PowerCeilingReason.None && (!best.Applies || here.Watts < best.Watts))
                    best = here;
            }
            if (!best.Applies) return None;

            int units = scale.UnitsFor(best.Watts);
            if (units < floorUnits)
                return best with { Units = floorUnits, AtFloor = true };
            return best with { Units = units };
        }

        /// <summary>
        /// The ceiling every limit beside Dummy Load mode gives (the 60 and 30
        /// meter figures and the licence class), judged as if Dummy Load mode were
        /// off. What the key-down backstop judges (repair round 6, item 1).
        /// </summary>
        /// <remarks>
        /// Codex's re-check of round 5: on a FLEX-8600 at 80 W with Dummy Load mode
        /// on and power changes not allowed, a move into the 60 meter segment with
        /// its 9 W figure was admitted at the key, because <see cref="For"/> answers
        /// Dummy Load mode before it looks at a band or a class, and the backstop
        /// admitted that reason unconditionally. With Dummy Load mode off the same
        /// reading was refused. Both rulings hold here: Dummy Load mode never
        /// refuses on its own account ("I'd lower it to the lowest possible power,
        /// tell the user what it is on 'dummy load' mode and keep going", 2026-12-15
        /// 19:36), and a configured cap keeps its key-down backstop ("Hodl it down",
        /// Q1; and the design's "no exemption for a dummy load").
        /// </remarks>
        public static PowerCeiling IndependentOfDummyLoad(PowerCeilingInputs inputs)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            return For(inputs with { DummyLoad = false, DummyLoadAtZero = false });
        }

        private static System.Collections.Generic.IEnumerable<ulong> Frequencies(TransmitSliceReading t)
        {
            yield return t.Hz;
            if (t.AlsoJudgeHz is ulong also && also != 0UL) yield return also;
            if (t.ThirdJudgeHz is ulong third && third != 0UL) yield return third;
        }

        /// <summary>The lowest cap at one frequency, in watts; units are the caller's.</summary>
        private static PowerCeiling AtOne(ulong hz, TransmitSliceReading t, LicenseConfig license, PowerCeilingFigures figures)
        {
            var best = None;
            void Consider(PowerCeilingReason reason, int? watts)
            {
                if (watts is not int w) return;
                if (w < 0) w = 0;
                if (!best.Applies || w < best.Watts) best = new PowerCeiling(reason, w, 0);
            }

            bool part97 = IsPart97(license);
            if (license.EnforceTxRules)
            {
                switch (SixtyMeterChannels.PlaceOf(license.Country, hz, t.Mode, t.TxFilterLow, t.TxFilterHigh))
                {
                    case SixtyMeterPlace.Channel:
                        Consider(PowerCeilingReason.SixtyMeterChannel, figures.ChannelWatts);
                        break;
                    case SixtyMeterPlace.Segment:
                        Consider(PowerCeilingReason.SixtyMeterSegment, figures.SegmentWatts);
                        break;
                    case SixtyMeterPlace.Outside:
                        Consider(PowerCeilingReason.SixtyMeterOutside, LowerOf(figures.ChannelWatts, figures.SegmentWatts));
                        break;
                }
                if (part97 && InRange(hz, ThirtyMeterLowHz, ThirtyMeterHighHz))
                    Consider(PowerCeilingReason.ThirtyMeter, ClassCeilingWatts);
            }
            if (license.TxLockout && part97 && IsNoviceOrTechnician(license) && InClassSegment(hz))
                Consider(PowerCeilingReason.ClassSegment, ClassCeilingWatts);
            return best;
        }

        /// <summary>
        /// The capped place the transmit slice is at whatever the 60 m figures are,
        /// so a figure cleared in place is told apart from a move (repair round 2,
        /// item 16): the reason <see cref="For"/> gives with both figures at zero.
        /// <see cref="PowerCeilingReason.None"/> where no cap could apply.
        /// </summary>
        public static PowerCeilingReason PlaceOf(PowerCeilingInputs inputs) =>
            For(inputs with { Figures = new PowerCeilingFigures(0, 0) }).Reason;

        private static int? LowerOf(int? a, int? b) =>
            a is int x && b is int y ? Math.Min(x, y) : a ?? b;

        private static bool IsPart97(LicenseConfig license) =>
            string.Equals((license.Country ?? "").Trim(), "US", StringComparison.OrdinalIgnoreCase);

        private static bool IsNoviceOrTechnician(LicenseConfig license) =>
            LicenseConfig.JudgedClass(license.LicenseClass) is Bands.Licenses.novice or Bands.Licenses.technition;

        private static bool InRange(ulong hz, ulong low, ulong high) => hz >= low && hz <= high;

        /// <summary>30 m (97.313(c)(1)): 10.100 to 10.150 MHz.</summary>
        internal const ulong ThirtyMeterLowHz = 10_100_000, ThirtyMeterHighHz = 10_150_000;

        /// <summary>The Novice and Technician HF segments with the 200 W limit (97.313(c)(2)).</summary>
        internal static readonly (ulong Low, ulong High)[] ClassSegments =
        {
            (3_525_000, 3_600_000),
            (7_025_000, 7_125_000),
            (21_025_000, 21_200_000),
            (28_000_000, 28_500_000),
        };

        private static bool InClassSegment(ulong hz)
        {
            foreach (var (low, high) in ClassSegments)
                if (InRange(hz, low, high)) return true;
            return false;
        }
    }
}
