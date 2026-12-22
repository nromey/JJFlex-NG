using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Radios.ChainChecks;
using Radios.Fixer;
using Xunit;
using static Radios.Tests.IntegrationPass;

namespace Radios.Tests
{
    /// <summary>
    /// The standing rules of the integration pass: invariants that hold across
    /// the whole tree and that no single track can see.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each rule DISCOVERS its subjects rather than listing them. A curated
    /// list of "the three reflected-power thresholds" is right until somebody
    /// adds a fourth, and then it is a check that reports clean about a tree it
    /// has stopped describing — the same shape as the keyboard audit grepping
    /// for a symbol nobody ever wrote.
    /// </para>
    /// <para>
    /// Each rule therefore also carries a POSITIVE CONTROL: something the sweep
    /// must find before its silence about everything else means anything. A
    /// detector that never fires and a clean tree produce identical output.
    /// </para>
    /// </remarks>
    [Collection(BuiltAppAssemblyCollection.Name)]
    public class IntegrationPassRuleTests
    {
        // ═══════════════════════════════════════════════════════════════
        //  Reflected power: one SWR ladder, and the two consumers of its
        //  warn rung required by their own comments to agree
        // ═══════════════════════════════════════════════════════════════

        /// <summary>
        /// The two thresholds that say in prose they must never disagree.
        /// </summary>
        /// <remarks>
        /// <c>TransmitSafety.ReflectedWarnFraction</c>'s own remarks read
        /// "Deliberately the same figure as the power-coming-back rule in
        /// tx-chain-rules.txt ... If one moves, move the other." That sentence
        /// was the entire enforcement. An operator who hears the live warning
        /// and then runs the transmit chain check must not be given two
        /// different answers about the same station.
        /// </remarks>
        [Fact]
        public void The_live_warning_and_the_chain_rule_agree_about_power_coming_back()
        {
            double live = TransmitSafety.ReflectedWarnFraction * 100.0;
            double rule = PowerComingBackThresholdPercent();

            Assert.True(Math.Abs(live - rule) < 0.001,
                "TransmitSafety.ReflectedWarnFraction is " + live.ToString("0.##", CultureInfo.InvariantCulture)
                + " percent and the power-coming-back rule in tx-chain-rules.txt fires above "
                + rule.ToString("0.##", CultureInfo.InvariantCulture) + " percent. Their own comments "
                + "require these to be the same figure, because an operator hears one live and "
                + "reads the other in the report about the same transmission.");
        }

        /// <summary>
        /// Every reflected-power threshold in the tree, measured against the
        /// diagnostic SWR ladder: each must be one of its rungs.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Discovery, not a list: any constant in the Radios assembly whose
        /// name speaks of a reflected fraction or percentage, any numeric
        /// constant whose name speaks of SWR, plus every
        /// <c>reflected-percent</c> test in the shipped rule file. A fourth
        /// threshold added tomorrow is found tomorrow.
        /// </para>
        /// <para>
        /// <b>Changed on purpose 2026-11-02 (#237).</b> This rule used to
        /// require every reflected threshold to EQUAL the live warning's, which
        /// the ruled ladder contradicts by design: suspect, warn and abort are
        /// three different numbers with three different jobs. What the ruling
        /// forbids is a threshold that belongs to NO rung, a free-standing
        /// literal in either unit, and that is what this now finds. The
        /// protective cut is in watts and is not on this ladder at all; the
        /// forward-floor rule below sorts it as a rung of its own.
        /// </para>
        /// </remarks>
        [Fact]
        public void Every_reflected_power_threshold_derives_from_the_swr_ladder()
        {
            double[] rungs = { SwrLadder.Suspect, SwrLadder.Warn, SwrLadder.Abort };
            var percents = new List<(string Where, double Percent)>();
            var swrs = new List<(string Where, double Swr)>();

            foreach (Type t in typeof(TransmitSafety).Assembly.GetTypes())
            {
                if (t.IsEnum) continue;
                foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic
                                                    | BindingFlags.Static | BindingFlags.FlattenHierarchy))
                {
                    object? raw = ConstantValue(f);   // const decimal too (repair round eight)
                    if (raw == null || raw is string || raw is bool || raw is char) continue;
                    double v = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                    string where = t.Name + "." + f.Name;

                    switch (ClassifyThreshold(f.Name))
                    {
                        case ThresholdUnit.Percent: percents.Add((where, v)); break;
                        case ThresholdUnit.Fraction: percents.Add((where, v * 100.0)); break;
                        case ThresholdUnit.Swr: swrs.Add((where, v)); break;
                    }
                }
            }

            // Every swr and reflected-percent condition in EVERY rule of the
            // shipped file, not just power-coming-back's: high-swr sat at SWR 3
            // for a day after the ladder was ruled because nothing read it.
            foreach (var (where, fact, value) in ShippedRuleThresholds())
            {
                if (fact == "swr") swrs.Add((where, value));
                else percents.Add((where, value));
            }

            // POSITIVE CONTROLS. If a rename empties this sweep it must say
            // so, not report that every threshold is on the ladder.
            Assert.True(percents.Count >= 3,
                "Only " + percents.Count + " reflected-power percentage(s) were discovered, so this rule "
                + "is no longer describing the tree it is meant to police. Found: "
                + string.Join(", ", percents.Select(s => s.Where)));
            Assert.Contains(percents, s => s.Where == "TransmitSafety.ReflectedWarnFraction");
            Assert.Contains(percents, s => s.Where == "TxTuneProbe.ReflectedAbortPercent");
            Assert.Contains(swrs, s => s.Where == "TxTuneProbe.SwrAbort");
            Assert.Contains(percents, s => s.Where == "tx-chain-rules.txt/power-coming-back");
            Assert.Contains(swrs, s => s.Where == "tx-chain-rules.txt/high-swr");
            // The name classifier must see an SWR however it is written,
            // including inside a Reflected name, and must not count watts.
            Assert.Equal(ThresholdUnit.Swr, ClassifyThreshold("ReflectedSwrAbort"));
            Assert.Equal(ThresholdUnit.Swr, ClassifyThreshold("SWRUnexpected"));
            Assert.Equal(ThresholdUnit.Swr, ClassifyThreshold("SwrUnexpected"));
            Assert.Equal(ThresholdUnit.Percent, ClassifyThreshold("ReflectedWarnPercent"));
            Assert.Equal(ThresholdUnit.Fraction, ClassifyThreshold("ReflectedWarnFraction"));
            Assert.Equal(ThresholdUnit.None, ClassifyThreshold("ReflectedCutWatts"));
            Assert.Equal(ThresholdUnit.None, ClassifyThreshold("SWRNoReading"));
            // And the matcher must be able to say no: the old free-standing
            // percentages, 20, 40 and 50, and the old suspect SWR of 3, are
            // exactly what this rule exists to find.
            foreach (double old in new[] { 20.0, 40.0, 50.0 })
                Assert.False(OnLadderPercent(old, rungs), old + " percent reads as a ladder rung");
            Assert.False(OnLadderSwr(3.0, rungs), "SWR 3 reads as a ladder rung");

            var findings = percents
                .Where(s => !OnLadderPercent(s.Percent, rungs))
                .Select(s => new Finding(Rules.ReflectedThreshold, s.Where,
                    s.Where + " fires at " + s.Percent.ToString("0.##", CultureInfo.InvariantCulture)
                    + " percent reflected, which is no rung of the SWR ladder ("
                    + string.Join(", ", rungs.Select(r => "SWR " + r.ToString("0.##", CultureInfo.InvariantCulture)
                        + " = " + SwrLadder.ReflectedPercentAt(r).ToString("0.##", CultureInfo.InvariantCulture) + " percent"))
                    + "). Derive it from SwrLadder, or nothing connects it to the others."))
                .Concat(swrs
                .Where(s => !OnLadderSwr(s.Swr, rungs))
                .Select(s => new Finding(Rules.ReflectedThreshold, s.Where,
                    s.Where + " is SWR " + s.Swr.ToString("0.##", CultureInfo.InvariantCulture)
                    + ", which is no rung of the SWR ladder. Derive it from SwrLadder.")));

            Gate(Rules.ReflectedThreshold,
                 "Reflected power is one physical quantity. Every threshold on it should be a rung "
                 + "of the one SWR ladder, or the radio gets judged by two different rulers.",
                 findings);
        }

        internal enum ThresholdUnit { None, Percent, Fraction, Swr }

        /// <summary>
        /// What a constant's NAME says its number is. A name ending Percent or
        /// Fraction is a reflected share; otherwise any spelling of SWR is a
        /// ratio, inside a Reflected name too (the first version of this sweep
        /// let the Reflected branch win and so skipped <c>ReflectedSwrAbort</c>).
        /// Watts, seconds and counts are other quantities.
        /// </summary>
        internal static ThresholdUnit ClassifyThreshold(string name)
        {
            // A sentinel is not a threshold: SWRNoReading (-25) is what the radio
            // publishes to mean "no reading", and judging it against the ladder
            // would be judging a non-answer.
            if (name.IndexOf("NoReading", StringComparison.OrdinalIgnoreCase) >= 0) return ThresholdUnit.None;
            bool reflected = name.IndexOf("Reflected", StringComparison.OrdinalIgnoreCase) >= 0;
            bool swr = name.IndexOf("Swr", StringComparison.OrdinalIgnoreCase) >= 0;
            if (reflected || swr)
            {
                if (name.EndsWith("Percent", StringComparison.Ordinal)) return ThresholdUnit.Percent;
                if (name.EndsWith("Fraction", StringComparison.Ordinal)) return ThresholdUnit.Fraction;
            }
            return swr ? ThresholdUnit.Swr : ThresholdUnit.None;
        }

        /// <summary>
        /// Every numeric swr and reflected-percent condition, needs and
        /// broken-when alike, in every rule of the shipped transmit-chain file.
        /// </summary>
        private static IEnumerable<(string Where, string Fact, double Value)> ShippedRuleThresholds() =>
            RuleThresholds(RuleSetLoader.TxChain());

        /// <summary>
        /// The collector itself, over any rule set (junk box repair round 3,
        /// Codex's #237 follow-ups): a synthetic rule goes through exactly what
        /// the shipped file goes through. Fact names compare case-insensitively,
        /// as production's fact lookup does (<c>DiagnosticFacts.Find</c>), and
        /// come back lowercase so the unit is chosen the same way.
        /// </summary>
        private static IEnumerable<(string Where, string Fact, double Value)> RuleThresholds(DiagnosticRuleSet set)
        {
            foreach (DiagnosticRule rule in set.Rules)
                foreach (Condition c in rule.Needs.Concat(rule.BrokenWhen))
                {
                    string fact = (c.FactName ?? "").ToLowerInvariant();
                    if (fact != "swr" && fact != "reflected-percent") continue;
                    if (!TryNumberAsParsed(c, out double value)) continue;
                    yield return ("tx-chain-rules.txt/" + rule.Id, fact, value);
                }
        }

        /// <summary>The finding the sweep makes for one collected threshold, by its own unit, or null when it is on the ladder.</summary>
        private static string? OffLadder((string Where, string Fact, double Value) t, double[] rungs) =>
            t.Fact == "swr"
                ? (OnLadderSwr(t.Value, rungs) ? null : t.Where)
                : (OnLadderPercent(t.Value, rungs) ? null : t.Where);

        [Theory]
        [InlineData("swr above 4e1", false)]
        [InlineData("reflected-percent above .36", false)]
        [InlineData("SWR above 3", false)]
        [InlineData("REFLECTED-PERCENT above 40", false)]
        [InlineData("swr above 4", true)]
        [InlineData("Swr above 5", true)]
        [InlineData("reflected-percent above 36", true)]
        public void A_rule_with_any_spelling_goes_through_the_collector_and_is_judged_by_its_own_unit(string condition, bool onLadder)
        {
            // Junk box repair round 3, Codex's #237 follow-ups: the theory below
            // tested the number helper, not the collector that must call it,
            // and the collector skipped a mixed-case fact name production reads.
            var set = DiagnosticRuleSet.Parse(
                "ruleset: test\n\nrule: synthetic\nin-stage: 12\nneeds: transmitting is yes\nbroken-when: " + condition
                + "\nverdict: test\nfix: test\n", "test");
            var found = RuleThresholds(set).ToList();
            Assert.Single(found);
            var rungs = new[] { SwrLadder.Suspect, SwrLadder.Warn, SwrLadder.Abort };
            Assert.Equal(onLadder, OffLadder(found[0], rungs) == null);
        }

        /// <summary>
        /// The number a numeric condition compares against, AS THE PRODUCTION
        /// PARSER READ IT (junk box repair round 2, Codex's re-check of #237):
        /// a regex over the text read "swr above 4e1" as 4 and "reflected-percent
        /// above .36" as 36, while the rule compares against 40 and 0.36.
        /// </summary>
        private static bool TryNumberAsParsed(Condition c, out double value)
        {
            const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var op = typeof(Condition).GetField("_op", Hidden)!.GetValue(c)!.ToString();
            value = (double)typeof(Condition).GetField("_number", Hidden)!.GetValue(c)!;
            return op is "Below" or "Above" or "AtMost" or "AtLeast";
        }

        [Theory]
        [InlineData("swr above 4e1", 40.0)]
        [InlineData("reflected-percent above .36", 0.36)]
        [InlineData("swr above 4", 4.0)]
        [InlineData("reflected-percent above 36", 36.0)]
        public void The_sweep_reads_each_threshold_as_the_rule_compares_it(string text, double expected)
        {
            Condition c = Condition.Parse(text, out string problem);
            Assert.Null(problem);
            Assert.True(TryNumberAsParsed(c, out double value));
            Assert.Equal(expected, value, 6);
            // And an off-ladder spelling is off the ladder.
            if (expected is 40.0 or 0.36)
                Assert.False(OnLadderSwr(value, new[] { SwrLadder.Suspect, SwrLadder.Warn, SwrLadder.Abort })
                             && OnLadderPercent(value, new[] { SwrLadder.Suspect, SwrLadder.Warn, SwrLadder.Abort }));
        }

        private static bool OnLadderPercent(double percent, double[] rungs)
            => rungs.Any(r => Math.Abs(SwrLadder.ReflectedPercentAt(r) - percent) < 0.001);

        private static bool OnLadderSwr(double swr, double[] rungs)
            => rungs.Any(r => Math.Abs(r - swr) < 0.000001);

        // ═══════════════════════════════════════════════════════════════
        //  Forward power: one floor in watts, discovered, never a literal
        // ═══════════════════════════════════════════════════════════════
        //
        // The sibling rule above polices reflected THRESHOLDS by matching
        // names ending in Fraction or Percent. It could not see the three
        // absolute forward-power FLOORS that contradicted each other for a
        // month — 0.05 W, 0.25 W and 1 W for one physical question — because
        // those are named in watts, and one of them was not named at all: a
        // bare 0.05f behind a comment claiming it was measured (#571).

        /// <summary>
        /// Every constant in the Radios assembly with <c>Watts</c> anywhere in
        /// its name, sorted into the physical question it answers by a word
        /// in that name; every one that is a forward-power FLOOR must be the
        /// one floor.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The families, by name: <c>Floor</c> or <c>Min</c> is a floor and
        /// must equal <c>TransmitSafety.ForwardFloorWatts</c>; <c>Cut</c> is a
        /// protective rung, each its own ruling, listed and not equated;
        /// <c>Ceiling</c> is a cap on what may be transmitted;
        /// <c>NoPower</c> is "did the transmitter do anything". A watts
        /// constant that fits none of these is a FINDING, not a skip: the
        /// author has to name it into a family or declare a new one here,
        /// which is the visible decision a fourth silent floor never got.
        /// </para>
        /// </remarks>
        [Fact]
        public void Every_forward_power_floor_is_the_same_number()
        {
            float canonical = TransmitSafety.ForwardFloorWatts;
            var floors = new List<(string Where, double Watts)>();
            var rungs = new List<string>();
            var others = new List<string>();
            var findings = new List<Finding>();

            SortWattsConstants(typeof(TransmitSafety).Assembly.GetTypes(), floors, rungs, others, findings);

            // POSITIVE CONTROL for the numbers-only filter (#1444, repair
            // round seven): a numeric watts constant in no family is still a
            // finding, and a string one naming the unit is not a power at all.
            var plantedFindings = new List<Finding>();
            SortWattsConstants(new[] { typeof(PlantedWattsConstants) }, new(), new(), new(), plantedFindings);
            Assert.Contains(plantedFindings, x => x.Where == "PlantedWattsConstants.StrayWatts");
            // And a C# const decimal in no family (repair round eight, Step 3).
            Assert.Contains(plantedFindings, x => x.Where == "PlantedWattsConstants.StrayDecimalWatts");
            Assert.DoesNotContain(plantedFindings, x => x.Where.Contains("UnitWatts", StringComparison.Ordinal));
            Assert.DoesNotContain(plantedFindings, x => x.Where.Contains("ReadonlyDecimalWatts", StringComparison.Ordinal));
            Assert.Equal(2, plantedFindings.Count);

            // POSITIVE CONTROLS. The sweep must find the one floor, both
            // rungs, and enough of the population to be describing the tree.
            Assert.Contains(floors, x => x.Where == "TransmitSafety.ForwardFloorWatts");
            Assert.Contains("TransmitSafety.ReflectedCutWatts", rungs);
            Assert.Contains("TransmitSafety.ReflectedCutMinForwardWatts", rungs);
            Assert.Contains("TxTuneProbe.NoPowerWatts", others);
            Assert.True(floors.Count + rungs.Count + others.Count + findings.Count >= 5,
                "only " + (floors.Count + rungs.Count + others.Count + findings.Count)
                + " watts constants were discovered, so this rule is no longer describing the tree.");

            foreach (var (where, watts) in floors)
                if (Math.Abs(watts - canonical) >= 0.0001)
                    findings.Add(new Finding(Rules.ForwardFloor, where,
                        where + " floors at " + watts.ToString("0.###", CultureInfo.InvariantCulture)
                        + " W while TransmitSafety.ForwardFloorWatts is "
                        + canonical.ToString("0.###", CultureInfo.InvariantCulture)
                        + " W. The coupler has one resolution floor, and #238 will measure it once; "
                        + "a second number is a second answer nobody will notice diverging."));

            Gate(Rules.ForwardFloor,
                 "The forward power below which a reading is not believed is one physical fact "
                 + "about the coupler. Every constant that floors on it must be the one floor, and "
                 + "every watts constant must say which question it answers.",
                 findings);
        }

        /// <summary>
        /// Sort every watts constant among <paramref name="types"/> into the
        /// families the rule above names. Only NUMERIC constants are counted
        /// (#1444, repair round seven): this rule is about numbers of watts,
        /// and a string constant whose name says Watts names the unit, as
        /// <c>TakePowerFacts.Watts</c> = "watts" does, not a power. For the
        /// same reason enums are skipped: <c>ReflectedCut.Watts</c> is a rung's
        /// NAME. Booleans and characters are not powers either.
        /// </summary>
        private static void SortWattsConstants(IEnumerable<Type> types, List<(string Where, double Watts)> floors,
            List<string> rungs, List<string> others, List<Finding> findings)
        {
            foreach (Type t in types)
            {
                // An enum's members are literal static fields too, and
                // ReflectedCut.Watts is a rung's NAME, not a number of watts.
                if (t.IsEnum) continue;

                foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic
                                                    | BindingFlags.Static | BindingFlags.FlattenHierarchy))
                {
                    object? raw = ConstantValue(f);   // const decimal too (repair round eight, Step 3)
                    if (raw == null) continue;
                    // Anywhere in the name, not only at the end. The first
                    // draft of this rule matched EndsWith, and the break
                    // proof that re-added FlexBase.MinForwardWattsAbsolute —
                    // the very constant that had hidden — sailed through it.
                    if (!f.Name.Contains("Watts", StringComparison.Ordinal)) continue;

                    if (raw is string || raw is bool || raw is char) continue;
                    double v = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                    string where = t.Name + "." + f.Name;

                    // Cut before Min: the share rung's forward floor is named
                    // with both, and it is the rung's reach, not the coupler's.
                    if (f.Name.Contains("Cut", StringComparison.Ordinal)) rungs.Add(where);
                    else if (f.Name.Contains("Floor", StringComparison.Ordinal)
                             || f.Name.Contains("Min", StringComparison.Ordinal)) floors.Add((where, v));
                    else if (f.Name.Contains("Ceiling", StringComparison.Ordinal)
                             || f.Name.Contains("NoPower", StringComparison.Ordinal)) others.Add(where);
                    else
                        findings.Add(new Finding(Rules.ForwardFloor, where,
                            where + " is a watts constant that names no physical question — not a "
                            + "Floor, a Cut, a Ceiling or NoPower. If it is the power below which a "
                            + "reading is not believed, it is a floor and there is already one: "
                            + "TransmitSafety.ForwardFloorWatts. Name it into a family, or declare "
                            + "the new family in this rule so the decision is visible."));
                }
            }
        }

        /// <summary>
        /// A field's compile-time constant, or null when it is none (#1444,
        /// repair round eight, Step 3). A literal field's raw value; and a C#
        /// <c>const decimal</c>, which is no literal field at all: it compiles
        /// to a static readonly field carrying its value in a
        /// <see cref="System.Runtime.CompilerServices.DecimalConstantAttribute"/>,
        /// so a filter on <c>IsLiteral</c> alone dropped it unseen. A static
        /// readonly decimal WITHOUT that attribute is a field, not a constant.
        /// Both constant sweeps in this class read through this one question.
        /// </summary>
        internal static object? ConstantValue(FieldInfo f)
        {
            if (f.IsLiteral && !f.IsInitOnly) return f.GetRawConstantValue();
            if (f.IsInitOnly && f.IsStatic && f.FieldType == typeof(decimal)
                && f.GetCustomAttribute<System.Runtime.CompilerServices.DecimalConstantAttribute>() is { } dec)
                return dec.Value;
            return null;
        }

        [Fact]
        public void A_const_decimal_is_read_as_a_constant_and_a_readonly_decimal_is_not()
        {
            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            Type t = typeof(PlantedWattsConstants);
            Assert.Equal(2.5m, ConstantValue(t.GetField(nameof(PlantedWattsConstants.StrayDecimalWatts), any)!));
            Assert.Equal(3.0, ConstantValue(t.GetField(nameof(PlantedWattsConstants.StrayWatts), any)!));
            Assert.Null(ConstantValue(t.GetField(nameof(PlantedWattsConstants.ReadonlyDecimalWatts), any)!));
        }

        /// <summary>The forward-floor rule's planted pair: one number in no family, one unit name.</summary>
        private static class PlantedWattsConstants
        {
            public const double StrayWatts = 3.0;
            public const decimal StrayDecimalWatts = 2.5m;   // repair round eight: a const decimal is a constant too
            public const string UnitWatts = "watts";
            public static readonly decimal ReadonlyDecimalWatts = 4.5m;   // and a readonly one is not
        }

        /// <summary>
        /// No authored source compares a forward-power quantity against a
        /// bare numeric literal. A floor written as a literal is invisible
        /// to the rule above — which is exactly how 0.05 W hid.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Matches an identifier that reads as a forward-power quantity —
        /// anything containing <c>watts</c> or <c>forward</c>, or the
        /// <c>fwd</c>, <c>pf</c> and <c>pr</c> spellings the SWR arithmetic
        /// uses — compared with <c>&lt;</c>, <c>&lt;=</c>, <c>&gt;</c> or
        /// <c>&gt;=</c> against a number. Zero is allowed: comparing against
        /// zero asks whether a value is KNOWN, not whether it is enough. A
        /// line that also contains a string literal is allowed: a comparison
        /// that chooses how to RENDER a number is formatting, not a
        /// judgement, and <c>FlexBase</c> renders under half a milliwatt as
        /// "0".
        /// </para>
        /// <para>
        /// The two-letter spellings count only in a file that mentions
        /// watts at all: <c>pf</c> is a partial frequency in the tone
        /// generator and a forward power in the SWR arithmetic, and the file
        /// is what tells them apart. Only one direction of comparison is
        /// matched, identifier first. That is the shape every offender has
        /// taken; a reversed literal would slip through, and the positive
        /// control below is what says whether the matcher still sees the
        /// shape that hid.
        /// </para>
        /// </remarks>
        [Fact]
        public void No_forward_power_floor_is_written_as_a_literal()
        {
            var literalFloor = new Regex(
                @"\b(?<id>(?:\w*[Ww]atts\w*|\w*[Ff]orward\w*|fwd\w*|pf|pr)(?:\.Value)?)\s*(?:<=?|>=?)\s*(?<num>\d+(?:\.\d+)?)[fFdD]?\b",
                RegexOptions.Compiled);

            // POSITIVE CONTROLS on the matcher itself, before the tree means
            // anything. The first is the exact line that hid until 2026-09-07.
            Assert.True(IsLiteralFloor(literalFloor, "            if (pf < 0.05f) return float.NaN;"));
            Assert.True(IsLiteralFloor(literalFloor, "if (forwardWatts < 0.05f) return float.NaN;"));
            Assert.True(IsLiteralFloor(literalFloor, "if (fwd.Value <= 0.5) return Verdict.NoPower;"));
            Assert.False(IsLiteralFloor(literalFloor, "if (forwardPeakWatts <= 0f) return x;"),
                "zero asks whether a value is known, not whether it is enough");
            Assert.False(IsLiteralFloor(literalFloor, "if (watts < 0.0005f) return \"0\";"),
                "a comparison that picks a rendering is formatting");
            Assert.False(IsLiteralFloor(literalFloor, "if (problems > 0) parts.Add(x);"),
                "pr must match only as a whole word");
            Assert.False(IsLiteralFloor(literalFloor, "if (fwd.Value < TransmitSafety.ForwardFloorWatts)"),
                "a named constant is the point");

            var findings = new List<Finding>();
            int examined = 0;
            foreach (string file in IntegrationPassTree.AuthoredSource)
            {
                if (IntegrationPassTree.IsTest(file)) continue;
                if (IntegrationPassTree.IsVendor(file)) continue;
                if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) continue;
                examined++;

                string text = IntegrationPassTree.Read(file);
                bool mentionsWatts = text.Contains("Watts", StringComparison.Ordinal);
                string[] lines = text.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    string code = line.TrimStart();
                    if (code.StartsWith("//", StringComparison.Ordinal)) continue;
                    if (!IsLiteralFloor(literalFloor, line)) continue;

                    string id = literalFloor.Match(line).Groups["id"].Value;
                    if ((id == "pf" || id == "pr") && !mentionsWatts) continue;

                    findings.Add(new Finding(Rules.LiteralForwardFloor,
                        Path.GetFileName(file) + "/" + id,
                        "in " + IntegrationPassTree.Relative(file) + " line " + (i + 1) + ": "
                        + code.Trim() + " — a forward-power floor as a bare number. Name it: "
                        + "TransmitSafety.ForwardFloorWatts if it is the believability floor, "
                        + "or a constant whose name says which question it answers."));
                }
            }

            Assert.True(examined > 100,
                "only " + examined + " authored source files were examined, so this rule looked at "
                + "a fraction of the tree and its silence means nothing.");

            Gate(Rules.LiteralForwardFloor,
                 "A forward-power floor written as a number is invisible to the rule that keeps "
                 + "the floors in step. Every one must be a named constant.",
                 findings);
        }

        private static bool IsLiteralFloor(Regex literalFloor, string line)
        {
            if (line.IndexOf('"') >= 0) return false;
            Match m = literalFloor.Match(line);
            if (!m.Success) return false;
            return double.Parse(m.Groups["num"].Value, CultureInfo.InvariantCulture) != 0.0;
        }

        private static double PowerComingBackThresholdPercent()
        {
            DiagnosticRuleSet set = RuleSetLoader.TxChain();
            DiagnosticRule? rule = set.Rules.FirstOrDefault(r => r.Id == "power-coming-back");
            Assert.True(rule != null,
                "the power-coming-back rule is gone from tx-chain-rules.txt, so this check has "
                + "nothing to compare against and would otherwise pass by default");

            Condition? c = rule!.BrokenWhen.FirstOrDefault(x => x.FactName == "reflected-percent");
            Assert.True(c != null,
                "the power-coming-back rule no longer tests reflected-percent");

            Match m = Regex.Match(c!.Text, @"(\d+(?:\.\d+)?)");
            Assert.True(m.Success,
                "could not read a number out of the power-coming-back condition \"" + c.Text + "\"");
            return double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        // ═══════════════════════════════════════════════════════════════
        //  Radios.X shadowing System.X
        // ═══════════════════════════════════════════════════════════════

        /// <summary>
        /// No namespace under <c>Radios</c> may take a name the framework
        /// already uses.
        /// </summary>
        /// <remarks>
        /// <para>
        /// In VB, a <c>Radios.X</c> namespace SHADOWS <c>System.X</c> for every
        /// VB file that imports <c>Radios</c> — and the main application does,
        /// broadly. Creating <c>Radios.Diagnostics</c> on 2026-08-19 broke
        /// <c>PersonalData.vb</c>, a file the track had never opened, while the
        /// Radios project itself compiled perfectly. The folder is called
        /// ChainChecks for exactly this reason, and Radios.csproj says so at
        /// the point of decision.
        /// </para>
        /// <para>
        /// <b>The rule was written down and nothing enforced it.</b> That is
        /// the whole reason this file exists: the natural name for a subsystem
        /// is very often a <c>System.</c> child — Threading, Text, IO, Timers,
        /// Net, Security, Runtime, Globalization, Collections, Reflection,
        /// Media, Windows, Xml, Linq.
        /// </para>
        /// </remarks>
        [Fact]
        public void No_Radios_namespace_shadows_a_framework_one()
        {
            IReadOnlySet<string> reserved = FrameworkChildNames();

            // POSITIVE CONTROL. Diagnostics is the word that actually caused
            // the breakage; if the detector cannot see it, its silence about
            // every other word means nothing.
            Assert.Contains("Diagnostics", reserved);
            Assert.True(reserved.Count > 15,
                "only " + reserved.Count + " framework namespace names were discovered, which is "
                + "too few to be the real set — this rule would then pass by ignorance.");

            var ours = new SortedSet<string>(StringComparer.Ordinal);
            foreach (Type t in typeof(FixerRun).Assembly.GetTypes())
            {
                string ns = t.Namespace ?? "";
                if (!ns.StartsWith("Radios.", StringComparison.Ordinal)) continue;
                ours.Add(ns.Substring("Radios.".Length).Split('.')[0]);
            }

            Assert.True(ours.Count > 0,
                "no Radios.X namespaces were found at all, so this check looked at nothing.");
            Assert.Contains("ChainChecks", ours);   // the one renamed to dodge the trap

            var findings = ours.Where(reserved.Contains).Select(x => new Finding(
                Rules.ShadowedNamespace, "Radios." + x,
                "Radios." + x + " shadows System." + x + " for every VB file that imports Radios. "
                + "The Radios project will compile; the failure appears in VB files nobody "
                + "touched, naming types nobody changed. Pick another word, as ChainChecks did."));

            Gate(Rules.ShadowedNamespace,
                 "A namespace under Radios may not take a name System already uses — VB resolves "
                 + "the nearer one and the breakage lands somewhere else entirely.",
                 findings);
        }

        /// <summary>
        /// Second-level names the framework already owns: every
        /// <c>System.&lt;X&gt;</c> namespace reachable in this process, plus
        /// the top-level types in <c>System</c> and in
        /// <c>Microsoft.VisualBasic</c>, which VB also resolves unqualified.
        /// </summary>
        private static IReadOnlySet<string> FrameworkChildNames()
        {
            var names = new HashSet<string>(StringComparer.Ordinal);

            // Microsoft.VisualBasic is auto-imported by the VB compiler, so its
            // top-level types shadow just as namespaces do — Radios.Strings
            // would collide with Microsoft.VisualBasic.Strings. Loaded by name
            // because nothing here references VB code.
            Assembly? vb = null;
            try { vb = Assembly.Load("Microsoft.VisualBasic.Core"); }
            catch (Exception) { /* reported below rather than silently narrowed */ }

            Assert.True(vb != null,
                "Microsoft.VisualBasic.Core did not load, so this rule cannot see the names VB "
                + "auto-imports and would be weaker than it claims to be.");

            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies().Append(vb!).Distinct())
            {
                Type[] types;
                try { types = a.GetTypes(); }
                catch (ReflectionTypeLoadException e) { types = e.Types.OfType<Type>().ToArray(); }
                catch (Exception) { continue; }

                foreach (Type t in types)
                {
                    // A nested type's Namespace is its declaring type's, and
                    // asking throws when that one cannot load. WebView2's WPF
                    // assembly has such a type (its composition control needs
                    // the Windows SDK projection, which we do not ship), and
                    // from 1.0.4402.50 a nested one survives the scan above.
                    string ns;
                    try { ns = t.Namespace ?? ""; }
                    catch (Exception e) when (e is FileNotFoundException or TypeLoadException) { continue; }
                    if (ns.StartsWith("System.", StringComparison.Ordinal))
                        names.Add(ns.Substring("System.".Length).Split('.')[0]);
                    else if (ns == "System" || ns == "Microsoft.VisualBasic")
                        names.Add(t.Name);
                }
            }

            return names;
        }

        // ═══════════════════════════════════════════════════════════════
        //  Check boxes that only hear a press
        // ═══════════════════════════════════════════════════════════════

        /// <summary>
        /// A CheckBox wired to <c>Click</c> and nothing else.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>Click</c> fires when the control is pressed. <c>Checked</c> and
        /// <c>Unchecked</c> fire whenever <c>IsChecked</c> changes, by any
        /// route — a binding, a settings reload, a line of code putting the box
        /// back where it was. A Click-only box therefore has no single place
        /// that reacts to its own state, and every other path has to remember
        /// to call the handler by hand.
        /// </para>
        /// <para>
        /// <c>RadioOutputMute_Click</c> is the tell: it carries
        /// <c>_suppressRadioOutputEvents</c>, a re-entrancy guard, and sets
        /// <c>IsChecked</c> inside it. That guard is machinery for
        /// Checked/Unchecked semantics. Wired to Click it can never be needed —
        /// which means whoever wrote it believed the handler fired on
        /// programmatic change. It does not.
        /// </para>
        /// </remarks>
        [Fact]
        public void No_check_box_is_wired_to_Click_alone()
        {
            var findings = new List<Finding>();
            int examined = 0;
            int declared = 0;

            var element = new Regex(@"<(CheckBox|ToggleButton|RadioButton)\b[^>]*?(/>|>)",
                                    RegexOptions.Singleline);
            foreach (string file in IntegrationPassTree.AllFiles)
            {
                if (!file.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)) continue;
                if (IntegrationPassTree.IsVendor(file)) continue;

                string text = IntegrationPassTree.Read(file);
                foreach (Match m in element.Matches(text))
                {
                    examined++;
                    string el = m.Value;
                    bool click = Regex.IsMatch(el, @"(^|\s)Click\s*=");
                    bool changed = Regex.IsMatch(el, @"(^|\s)(Checked|Unchecked)\s*=");
                    if (!click || changed) continue;

                    Match name = Regex.Match(el, @"x:Name=""([^""]+)""");
                    string where = Path.GetFileName(file) + "/"
                                 + (name.Success ? name.Groups[1].Value
                                                 : "line " + (text.Take(m.Index).Count(c => c == '\n') + 1));
                    findings.Add(new Finding(Rules.ClickOnlyCheckBox, where,
                        "in " + IntegrationPassTree.Relative(file) + ": handles Click and neither "
                        + "Checked nor Unchecked, so a state change that did not come from a press "
                        + "never reaches the handler."));
                }
            }

            // The half no XAML scan can see. A control built in code and wired
            // with `+= handler` has the identical defect and leaves no element
            // to match, so the rule was reporting a population it had only half
            // enumerated — which reads exactly like a population that is clean.
            foreach (string file in IntegrationPassTree.AuthoredSource)
            {
                if (IntegrationPassTree.IsTest(file)) continue;
                if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) continue;

                string text = IntegrationPassTree.Read(file);
                foreach (string field in ToggleFields(text))
                {
                    declared++;
                    string esc = Regex.Escape(field);
                    if (!Regex.IsMatch(text, @"\b" + esc + @"\s*(\.|\?\.)\s*Click\s*\+=")) continue;
                    if (Regex.IsMatch(text, @"\b" + esc + @"\s*(\.|\?\.)\s*(Checked|Unchecked)\s*\+=")) continue;

                    findings.Add(new Finding(Rules.ClickOnlyCheckBox,
                        Path.GetFileName(file) + "/" + field,
                        "in " + IntegrationPassTree.Relative(file) + ": built in code and wired to "
                        + "Click and neither Checked nor Unchecked, so a state change that did not "
                        + "come from a press never reaches the handler."));
                }
            }

            // POSITIVE CONTROLS, one per corpus. A pattern that matches nothing
            // reports a clean tree, and the two scans fail independently.
            Assert.True(examined > 40,
                "only " + examined + " CheckBox/ToggleButton/RadioButton elements were examined "
                + "across the whole tree, so the XAML matcher has stopped working and this rule "
                + "proves nothing.");
            Assert.True(declared > 15,
                "only " + declared + " toggle-typed fields were found in code across the whole "
                + "tree, so the code matcher has stopped working and the half of this rule that "
                + "no XAML scan can see proves nothing.");

            Gate(Rules.ClickOnlyCheckBox,
                 "A check box, toggle button or radio button should hear its own state change "
                 + "however it happens, not only when somebody presses it.",
                 findings);
        }

        /// <summary>
        /// Names of fields and locals whose declared type is a WPF toggle.
        /// </summary>
        /// <remarks>
        /// Deliberately narrow: a declaration, not a use. Matching every
        /// identifier that ever appears beside <c>.Click +=</c> would flag every
        /// button in the app, and the rule is about controls that carry a
        /// CHECKED STATE somebody can move without pressing them.
        /// </remarks>
        private static IEnumerable<string> ToggleFields(string text)
        {
            var decl = new Regex(
                @"\b(CheckBox|ToggleButton|RadioButton)\s*\??\s+(?<name>[A-Za-z_]\w*)\s*(=|;|,|\))",
                RegexOptions.Compiled);

            return decl.Matches(text)
                       .Select(m => m.Groups["name"].Value)
                       .Distinct(StringComparer.Ordinal)
                       .ToList();
        }

        // ═══════════════════════════════════════════════════════════════
        //  A keying path that cannot say it is keying
        // ═══════════════════════════════════════════════════════════════

        /// <summary>
        /// Anything that consults the transmit gate can announce itself.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>The gate marks the keying path.</b> <c>FixerTransmitGate</c> is
        /// consulted by exactly the code that is about to key a radio — that is
        /// its entire purpose, and a gate nothing consults is not a gate. So
        /// "takes a FixerTransmitGate" is a structural way of asking "is this
        /// about to transmit", without a naming convention and without reading
        /// the host.
        /// </para>
        /// <para>
        /// These stages block the UI thread while they run, so the page cannot
        /// render anything until they are over and NOTHING else can speak for
        /// them. If the keying path itself holds no way to say "transmitting
        /// now" and "finished", the operator gets silence across a live
        /// transmission. That is the shape of the 2026-08-25 finding, where the
        /// <c>speakNow</c>/<c>speakDone</c> pair existed and had been wired to
        /// one stage of the three that key.
        /// </para>
        /// <para>
        /// <b>What this does NOT prove:</b> that the host passed a delegate, or
        /// that anything was spoken. It proves the capability exists at the
        /// point where it would have to be used. The stages that block WITHOUT
        /// keying — the four-second microphone listen — carry no gate and are
        /// out of this rule's reach; they are the countdown work.
        /// </para>
        /// </remarks>
        [Fact]
        public void Every_path_that_consults_the_transmit_gate_can_announce_itself()
        {
            var gated = new List<MethodBase>();
            var findings = new List<Finding>();

            foreach (Type t in typeof(FixerTransmitGate).Assembly.GetTypes())
            {
                IEnumerable<MethodBase> members =
                    t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance
                                 | BindingFlags.DeclaredOnly)
                     .Cast<MethodBase>()
                     .Concat(t.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic
                                               | BindingFlags.Instance));

                foreach (MethodBase m in members)
                {
                    ParameterInfo[] ps = m.GetParameters();
                    if (!ps.Any(p => p.ParameterType == typeof(FixerTransmitGate))) continue;
                    if (t == typeof(FixerTransmitGate)) continue;   // the gate's own surface

                    gated.Add(m);

                    bool canSpeak = ps.Any(p => p.ParameterType == typeof(Action)
                                             && (p.Name ?? "").IndexOf("speak", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (canSpeak) continue;

                    string where = t.Name + "." + (m is ConstructorInfo ? "ctor" : m.Name);
                    findings.Add(new Finding(Rules.SilentKeying, where,
                        where + " takes a FixerTransmitGate — so it is on the path that keys the "
                        + "radio — and takes no delegate it could use to say so. A keyed stage "
                        + "blocks the UI thread, so nothing else can speak for it."));
                }
            }

            // POSITIVE CONTROL: the sweep must have found the keying path at
            // all, and must recognise the one member that does carry speech.
            Assert.True(gated.Count >= 2,
                "only " + gated.Count + " gate-taking member(s) were found, so this rule is no "
                + "longer looking at the transmit path.");
            Assert.Contains(gated, m => m.DeclaringType == typeof(FixerTransmitAudioBoundary));
            Assert.DoesNotContain(findings,
                f => f.Where.StartsWith("FixerTransmitAudioBoundary.Create", StringComparison.Ordinal));

            Gate(Rules.SilentKeying,
                 "Code that keys the radio must hold some way of saying it is doing so, because "
                 + "while it runs nothing else can.",
                 findings);
        }
    }
}
