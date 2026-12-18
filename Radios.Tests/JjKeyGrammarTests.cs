using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// Holds the JJ key's switch to the four-tier grammar (#515): what a chord
    /// MEANS, tier by tier, rather than whether it exists.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why the existing checks could not catch #504.</b>
    /// <see cref="LeaderLayerConsistencyTests"/> compares the chords the switch
    /// handles against the chords the inventory advertises, and
    /// <see cref="LeaderDocCoverageTests"/> compares the inventory against both
    /// help pages — all four directions, and every one of them passed while
    /// slice F was unreachable. They compare SETS. Shift+F was in every set:
    /// the switch handled it, the inventory advertised it, both pages
    /// documented it. It was the RX filter readout in all four places, and only
    /// the comment above the slice row — "Shift+A through Shift+H" — said
    /// otherwise. A set check cannot see a comment lie, and it cannot see that
    /// a row which claims to be complete is missing a member whose chord is
    /// bound to something else.
    /// </para>
    /// <para>
    /// <b>The grammar is the claim that can be checked.</b> Noel's ruling
    /// (#515, 2026-09-02): a plain letter OPENS A LAYER; Shift plus a letter
    /// JUMPS TO THAT SLICE, from anywhere, in any layer; Ctrl plus a letter
    /// TOGGLES; Alt is everything else. Each tier has one meaning, so each tier
    /// can be read out of the switch's arms and held to it — a Shift+letter arm
    /// that is not a slice jump is a violation, not a style choice. That is the
    /// check that would have gone red on the day the slice row was written
    /// without F.
    /// </para>
    /// <para>
    /// <b>The debt lists are the honest part.</b> The plain-letter one-shots
    /// predate the grammar and keep working until Noel walks each letter, one
    /// at a time. They are recorded here with a reason, and the list is checked
    /// in BOTH directions: an entry whose chord has stopped being a one-shot is
    /// stale and fails, and a one-shot that is not on the list is undeclared and
    /// fails. So the list can only shrink, and it shrinks by somebody deleting
    /// a line here on the day the letter moves — the same discipline
    /// <c>_unboundNotes</c> already applies to the registry.
    /// </para>
    /// <para>
    /// <b>The four debt lists audit LETTERS, and a fifth list declares the rest.</b>
    /// Every tier check here is scoped to A through Z, which is correct for what
    /// the lists describe — and leaves digits, function keys and punctuation
    /// with no rule at all. <c>NonLetterArms</c> closes that: every switch arm
    /// whose key is not a letter must be declared with the tier it belongs to,
    /// in both directions, so the next chord bound outside the alphabet is seen
    /// the day it is bound (Sprint 48 Track F).
    /// </para>
    /// <para>
    /// It reads SOURCE, in the <see cref="LeaderSourceScan"/> family, because
    /// Radios.Tests cannot load the WPF assembly and because the thing being
    /// verified is literal code written by people. A layer entry is recognised
    /// by its call — <c>EnterVolumeMode()</c>, <c>EnterPanMode()</c>, and
    /// whatever <c>Enter…Layer()</c> the filter and audio layers publish; a
    /// layer whose entry is named some other way fails here by name, which is
    /// the right failure: the merge then chooses the name or widens the
    /// pattern, out loud.
    /// </para>
    /// </remarks>
    public class JjKeyGrammarTests
    {
        // ────────────────────────────────────────────────────────────────
        //  The recorded debt — every line is a letter Noel has not walked
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// Plain letters that still carry a one-shot command. Under the grammar
        /// a plain letter opens a layer; these predate it. Delete a line the
        /// day its letter moves — the check below fails if the letter is still
        /// a one-shot with no line here, and if a line is here for a letter
        /// that is no longer a one-shot.
        /// </summary>
        private static readonly Dictionary<Keys, string> PlainTierDebt = new()
        {
            // Sprint 48 Track C paid eleven lines of this list: B, G, N, R, T
            // and W went to the Ctrl tier on their own initials, and E, K, L,
            // M, O and Q to the Alt tier. Sprint 48 Track F paid three more:
            // C into the audio layer beside its level, and P and S into the
            // noise layer (#518). #1429 step 7 paid the last line: D, tuning
            // speech debounce, is the tuning layer's Ctrl+D now (Q5, ruled
            // 2026-12-16 17:32). EMPTY, and meant to stay so: a line
            // reappearing here is a one-shot on a plain letter.
        };

        /// <summary>
        /// Shift+letter chords that are not slice jumps. Under the grammar
        /// Shift means jump to that slice and nothing else; these are the
        /// "other one of the pair" toggles from before it. Same two-way
        /// discipline as <see cref="PlainTierDebt"/>. None of these letters
        /// is A to H, so no slice is blocked — the debt is grammatical, not
        /// functional, which is why it could wait for the noise layer.
        /// </summary>
        private static readonly Dictionary<Keys, string> ShiftTierDebt = new()
        {
            // EMPTY since Sprint 48 Track F, and meant to stay so. The four
            // Shift squatters — the NR filter, the speech processor and the
            // two PC-side NR twins — went into the noise layer and the audio
            // layer (#518). Shift+letter now means "jump to that slice" at the
            // top level as well as inside every layer, which is the first time
            // the rule has been true everywhere it is stated. A line
            // reappearing here is a squatter, not debt.
        };

        /// <summary>
        /// Alt+letter chords that open a layer. Alt is the leftovers tier —
        /// actions that are neither a layer nor a toggle — so a layer here is
        /// debt. Pan landed inside the audio layer (#514, Sprint 44 Track I);
        /// this door is a courtesy to the fingers that learned pan mode, and
        /// whether it is retired is Noel's call (#513: a courtesy, not a
        /// commitment).
        /// </summary>
        private static readonly Dictionary<Keys, string> AltTierLayerDebt = new()
        {
            [Keys.P | Keys.Alt] = "a second door to the audio layer, landing on pan — a courtesy alias, retirement is Noel's",
        };

        /// <summary>
        /// Ctrl+letter chords that are NOT toggles, kept on purpose. Ctrl is
        /// the toggle tier, and these are actions; each has a reason the
        /// grammar yields. Checked in ONE direction only — an entry whose
        /// chord has gone fails — because whether an arm toggles cannot be
        /// read out of source: Ctrl+S and Ctrl+P are toggles whose handlers
        /// carry no "Toggle" in their names. The other direction is a
        /// reader's job at the switch, where every Ctrl arm says what it is.
        /// </summary>
        private static readonly Dictionary<Keys, string> CtrlTierActionDebt = new()
        {
            [Keys.C | Keys.Control] = "copy what was said — Ctrl+C is copy everywhere in Windows (#433), and that rule outranks ours",
            [Keys.F | Keys.Control] = "enter a frequency — the grammar would put it on Alt+F, which was held for #515's UNRULED 'Alt means speak it' proposal and was spent on Recorded QSOs (Noel, 2026-10-24 15:50), so it has nowhere on the Alt tier to go",
        };

        /// <summary>
        /// Plain letters RULED for layers whose layer is being built. Neither
        /// may carry a one-shot again, ever: a one-shot re-appearing on one of
        /// these is the exact regression the grammar forbids.
        /// </summary>
        private static readonly Dictionary<Keys, string> RuledLayerLetters = new()
        {
            [Keys.A] = "the audio layer (#514, #515)",
            [Keys.F] = "the filter layer (#512, #516)",
            [Keys.N] = "the noise layer (#518, ruled 2026-10-05)",
            [Keys.T] = "the tuning layer (#518, ruled 2026-11-09 20:42; #1429 step 7)",
            [Keys.B] = "the band layer (#1429 step 7, ruled 2026-12-16 17:32, Q5)",
        };

        /// <summary>
        /// Every arm of the switch whose key is NOT a letter, and the tier it
        /// belongs to. The four debt lists above are letter audits —
        /// <see cref="IsTier"/> is an A-to-Z range check, on purpose, because
        /// that is what those lists describe — so until Sprint 48 Track F
        /// nothing examined a digit, a function key or a punctuation key at
        /// all. Not false, not true: no rule there. That is one step worse
        /// than the Shift squatters' shape (a rule true inside every layer
        /// and false at the top level), because a chord no test examines is
        /// exactly how the next squatter arrives.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Checked in BOTH directions, like the debt lists: a non-letter arm
        /// with no line here is undeclared and fails; a line here for a chord
        /// the switch no longer handles is stale and fails. Unlike the debt
        /// lists this one is not meant to shrink — it is a DECLARATION, and
        /// the digit arms (#151, held) will land here as ten lines on the
        /// digit tier when they land, which is the grammar decision being
        /// recorded rather than assumed. <see cref="DigitTierFaults"/> holds
        /// what a digit arm must DO; this holds that it was declared at all.
        /// </para>
        /// <para>
        /// Do not widen <see cref="IsTier"/> to cover these instead. That would
        /// pull the two slash arms into the plain and Shift audits, where
        /// they are not declared, and turn the suite red for a reason that has
        /// nothing to do with any squatter.
        /// </para>
        /// </remarks>
        private static readonly Dictionary<Keys, string> NonLetterArms = new()
        {
            // The two help doors (#514, #519): the slash key opens the JJ key
            // explorer. "?" is Shift+/ on a US keyboard, so it arrives as
            // Oem2 | Shift, and the bare Oem2 case alone never matched it
            // (#183) — one physical key, two arrival forms, one meaning.
            [Keys.Oem2] = "help tier — the slash key opens the JJ key explorer",
            [Keys.Oem2 | Keys.Shift] = "help tier — the same key with Shift held, which is how ? arrives",
            // #1429 step 7 (design 6; Q5, ruled 2026-12-16 17:32): the JJ key,
            // then the Home key, goes Home. Named by the key, not by a tier.
            [Keys.Home] = "navigation — the Home key goes Home, F2's Go to Home on the JJ key",
        };

        /// <summary>
        /// Ctrl+Shift+letter chords, each with the Ctrl+letter chord it is the
        /// VARIANT of. #515's ruling of 2026-10-05 admitted Ctrl+Shift to the
        /// grammar with one meaning — "Ctrl is the feature, Ctrl+Shift is its
        /// variant" — for true siblings that share an initial. A tier with one
        /// meaning can be checked, so this is checked: every Ctrl+Shift+letter
        /// arm must be declared here, every line here must still be handled,
        /// and the Ctrl chord it is a variant of must exist. "Whichever of the
        /// two lost the coin toss" is not a meaning, and a Ctrl+Shift chord
        /// with no Ctrl twin is exactly that.
        /// </summary>
        /// <remarks>
        /// Until Tape Deck track 2 (#787) no Ctrl+Shift arm existed, and no
        /// test examined that tier at all: <see cref="IsTier"/> matches the
        /// modifier set exactly, so Ctrl+Shift+R is invisible to the Ctrl
        /// audits. Same blind-spot shape as <see cref="NonLetterArms"/>.
        /// </remarks>
        private static readonly Dictionary<Keys, (Keys Of, string Why)> CtrlShiftVariants = new()
        {
            [Keys.R | Keys.Control | Keys.Shift] = (Keys.R | Keys.Control,
                "record to file — the computer's recorder, beside the radio's (Ctrl+R) (#787)"),
            [Keys.P | Keys.Control | Keys.Shift] = (Keys.P | Keys.Control,
                "play from computer — the computer's playback, beside the slice's (Ctrl+P) (#787)"),
        };

        private static readonly Regex LayerEntry = new(@"\bEnter\w*(?:Mode|Layer)\s*\(", RegexOptions.Compiled);
        private static readonly Regex SliceJump = new(@"\bJumpToSlice\s*\(\s*(\d+)\s*\)", RegexOptions.Compiled);

        /// <summary>
        /// What a digit arm must do: call something about a message. The fifth
        /// tier (Sprint 48) has one meaning — JJ key 1 sends message 1 — and
        /// this is the loosest pattern that still says so, because the method
        /// that sends is Track A's to name. A digit arm that calls nothing
        /// with "Message" in its name is a digit meaning something else.
        /// </summary>
        private static readonly Regex MessageCall = new(@"\b\w*Message\w*\s*\(", RegexOptions.Compiled);

        // ────────────────────────────────────────────────────────────────
        //  Prove the instruments before trusting their silence
        // ────────────────────────────────────────────────────────────────

        private const string Sample = @"
            private bool DoLeaderCommand(Keys k)
            {
                var rig = Get();
                switch (k)
                {
                    case Keys.N:
                        if (rig == null) NoRadio();
                        else Toggle(""x"", () => rig.A, v => rig.A = v);
                        break;
                    case Keys.V:
                        EnterVolumeMode();
                        break;
                    case Keys.Q | Keys.Control:
                        {
                            // a nested block with a nested switch, which must not split the arm
                            switch (rig.Mode) { case ""CW"": Cw(); break; default: Other(); break; }
                        }
                        break;
                    case Keys.Oem2:
                    case Keys.Oem2 | Keys.Shift:
                        OpenKeyExplorer();
                        break;
                    case Keys.H:
                        LeaderKeyHelp();
                        break;
                    case Keys.A | Keys.Shift: JumpToSlice(0); break;
                    case Keys.B | Keys.Shift: JumpToSlice(1); break;
                    case Keys.C | Keys.Shift: JumpToSlice(2); break;
                    case Keys.D | Keys.Shift: JumpToSlice(3); break;
                    case Keys.E | Keys.Shift: JumpToSlice(4); break;
                    case Keys.G | Keys.Shift: JumpToSlice(6); break;
                    case Keys.H | Keys.Shift: JumpToSlice(7); break;
                    default:
                        Unknown();
                        break;
                }
                return true;
            }";

        [Fact]
        public void The_arm_scanner_groups_labels_and_keeps_each_body_whole()
        {
            var arms = LeaderSourceScan.SwitchArms(Sample, "DoLeaderCommand");

            // Twelve arms: N, V, Ctrl+Q, the two-label slash arm, H, and seven
            // slice jumps. The default arm is not one.
            Assert.Equal(12, arms.Count);

            var slash = arms.Single(a => a.Labels.Contains(Keys.Oem2));
            Assert.Equal(new[] { Keys.Oem2, Keys.Oem2 | Keys.Shift }, slash.Labels);
            Assert.Contains("OpenKeyExplorer(", slash.Body);

            // The nested switch stayed INSIDE the Ctrl+Q arm rather than
            // splitting it, and its labels were not read as this switch's.
            var q = arms.Single(a => a.Labels.Contains(Keys.Q | Keys.Control));
            Assert.Contains("Other()", q.Body);
            Assert.DoesNotContain(arms, a => a.Labels.Count == 0);

            Assert.True(LayerEntry.IsMatch(arms.Single(a => a.Labels.Contains(Keys.V)).Body));
            Assert.False(LayerEntry.IsMatch(arms.Single(a => a.Labels.Contains(Keys.N)).Body));
        }

        [Fact]
        public void A_planted_gap_in_the_slice_row_is_reported_by_letter()
        {
            // The positive control: the sample above IS the pre-Sprint-44 row,
            // A to H without F. The check must name F, and nothing else.
            var arms = LeaderSourceScan.SwitchArms(Sample, "DoLeaderCommand");

            Assert.Equal(new[] { "Shift+F" }, SliceRowFaults(arms));
        }

        [Fact]
        public void A_planted_slice_arm_with_the_wrong_index_is_reported()
        {
            // The letter IS the index. A row that binds Shift+F to slice G's
            // index would pass a presence check and jump to the wrong slice.
            string wrong = Sample.Replace("case Keys.G | Keys.Shift: JumpToSlice(6); break;",
                                          "case Keys.F | Keys.Shift: JumpToSlice(6); break;\n"
                                        + "case Keys.G | Keys.Shift: JumpToSlice(6); break;");
            var arms = LeaderSourceScan.SwitchArms(wrong, "DoLeaderCommand");

            Assert.Contains("Shift+F", SliceRowFaults(arms).Single());
        }

        [Fact]
        public void A_planted_plain_letter_one_shot_outside_the_debt_list_is_reported()
        {
            var arms = LeaderSourceScan.SwitchArms(Sample, "DoLeaderCommand");
            var debt = new Dictionary<Keys, string>();   // nothing declared

            var undeclared = UndeclaredOneShots(arms, Keys.None, debt, exempt: new[] { Keys.H });

            Assert.Equal(new[] { Keys.N }, undeclared);   // V opens a layer; H is help
        }

        [Fact]
        public void A_planted_stale_debt_entry_is_reported()
        {
            var arms = LeaderSourceScan.SwitchArms(Sample, "DoLeaderCommand");
            var debt = new Dictionary<Keys, string> { [Keys.N] = "real", [Keys.Z] = "stale" };

            Assert.Equal(new[] { Keys.Z }, StaleDebt(arms, Keys.None, debt));
        }

        // ────────────────────────────────────────────────────────────────
        //  The Shift tier — jump to that slice, all eight, and nothing else
        // ────────────────────────────────────────────────────────────────

        [Fact]
        public void Every_slice_letter_A_to_H_jumps_to_its_own_index()
        {
            // #504. The row claims A through H; the letter is the radio's
            // slice index; so every one of the eight must be present, alone
            // on its arm, and bound to its own index. Only a six-slice radio —
            // a 6700 or 6700R — can reach F, so no bench session here will
            // ever press it: this check is the only thing standing in for
            // that radio.
            var faults = SliceRowFaults(LeaderSourceScan.RealSwitchArms());

            Assert.True(faults.Count == 0,
                "The slice row (JJ key Shift+A through Shift+H) is not what it claims: "
                + string.Join("; ", faults)
                + ". Shift+<letter> is that slice, from anywhere, and means nothing else (#515). "
                + "If a Shift+letter chord was needed for something else, that something else "
                + "belongs on another tier — this row is complete by construction.");
        }

        [Fact]
        public void Shift_plus_a_letter_means_jump_to_that_slice_beyond_the_recorded_debt()
        {
            var arms = LeaderSourceScan.RealSwitchArms();

            var undeclared = arms
                .Where(a => a.Labels.Any(l => IsTier(l, Keys.Shift)) && !SliceJump.IsMatch(a.Body))
                .SelectMany(a => a.Labels.Where(l => IsTier(l, Keys.Shift)))
                .Where(l => !ShiftTierDebt.ContainsKey(l))
                .Select(Name).OrderBy(s => s, StringComparer.Ordinal).ToList();

            Assert.True(undeclared.Count == 0,
                "Shift+letter chords that are not slice jumps and are not recorded as debt: "
                + string.Join(", ", undeclared)
                + ". Under #515 the Shift tier means jump to that slice and nothing else — this "
                + "is the exact collision that made slice F unreachable (#504). Put the command "
                + "on the Ctrl tier if it toggles, the Alt tier if it acts, or inside a layer.");

            var stale = StaleDebt(arms, Keys.Shift, ShiftTierDebt,
                isOneShot: a => !SliceJump.IsMatch(a.Body));
            Assert.True(stale.Count == 0,
                "ShiftTierDebt lists chords that are no longer non-slice one-shots — delete "
                + "their lines, the debt is paid: " + string.Join(", ", stale.Select(Name)));
        }

        // ────────────────────────────────────────────────────────────────
        //  The plain tier — a letter opens a layer
        // ────────────────────────────────────────────────────────────────

        [Fact]
        public void A_plain_letter_opens_a_layer_beyond_the_recorded_debt()
        {
            var arms = LeaderSourceScan.RealSwitchArms();

            // H is exempt by ruling, not by debt: every layer answers H with
            // its own list (#514), so H is the one plain letter that is
            // supposed to be a command.
            var undeclared = UndeclaredOneShots(arms, Keys.None, PlainTierDebt, exempt: new[] { Keys.H });

            Assert.True(undeclared.Count == 0,
                "Plain letters bound to a one-shot command and not recorded as debt: "
                + string.Join(", ", undeclared.Select(Name))
                + ". Under #515 a plain letter OPENS A LAYER. A new toggle goes on the Ctrl "
                + "tier (its own initial), a new action on the Alt tier, and a common toggle "
                + "gets both a layer home and a Ctrl chord — one idea, two doors. If this "
                + "letter genuinely must stay a one-shot for now, record it in PlainTierDebt "
                + "with the reason, so the list Noel walks is complete.");
        }

        [Fact]
        public void The_plain_tier_debt_is_still_owed()
        {
            // Two directions, or the list would drift into a mirror: an entry
            // for a letter that has since become a layer, or been unbound, is
            // paid debt still on the books.
            var stale = StaleDebt(LeaderSourceScan.RealSwitchArms(), Keys.None, PlainTierDebt);

            Assert.True(stale.Count == 0,
                "PlainTierDebt lists letters that are no longer plain one-shots — delete their "
                + "lines, the debt is paid: " + string.Join(", ", stale.Select(Name)));
        }

        [Fact]
        public void The_letters_ruled_for_layers_carry_no_one_shot()
        {
            // A and F are ruled (#514, #512) and their layers are being built.
            // Until a layer's entry lands its letter is unbound on purpose;
            // once it lands the arm is a layer entry. A one-shot on either is
            // the regression the grammar forbids, whatever it does.
            var arms = LeaderSourceScan.RealSwitchArms();
            var offenders = new List<string>();

            foreach (var (letter, layer) in RuledLayerLetters)
            {
                foreach (var arm in arms.Where(a => a.Labels.Contains(letter)))
                {
                    if (!LayerEntry.IsMatch(arm.Body))
                        offenders.Add($"{Name(letter)} is bound to a one-shot but is ruled for {layer}");
                }
            }

            Assert.True(offenders.Count == 0, string.Join("; ", offenders));
        }

        // ────────────────────────────────────────────────────────────────
        //  The Ctrl and Alt tiers — never a layer
        // ────────────────────────────────────────────────────────────────

        [Fact]
        public void Ctrl_and_Alt_chords_do_not_open_layers_beyond_the_recorded_debt()
        {
            var arms = LeaderSourceScan.RealSwitchArms();

            var layersOnCtrl = arms
                .Where(a => LayerEntry.IsMatch(a.Body))
                .SelectMany(a => a.Labels.Where(l => IsTier(l, Keys.Control)))
                .Select(Name).ToList();
            Assert.True(layersOnCtrl.Count == 0,
                "Ctrl+letter chords that open a layer: " + string.Join(", ", layersOnCtrl)
                + ". Ctrl is the toggle tier (#515); a layer is a plain letter.");

            var layersOnAlt = arms
                .Where(a => LayerEntry.IsMatch(a.Body))
                .SelectMany(a => a.Labels.Where(l => IsTier(l, Keys.Alt)))
                .Where(l => !AltTierLayerDebt.ContainsKey(l))
                .Select(Name).ToList();
            Assert.True(layersOnAlt.Count == 0,
                "Alt+letter chords that open a layer and are not recorded as debt: "
                + string.Join(", ", layersOnAlt)
                + ". Alt is the leftovers tier (#515); a layer is a plain letter.");

            var stale = StaleDebt(arms, Keys.Alt, AltTierLayerDebt, isOneShot: a => LayerEntry.IsMatch(a.Body));
            Assert.True(stale.Count == 0,
                "AltTierLayerDebt lists chords that no longer open a layer — delete their lines: "
                + string.Join(", ", stale.Select(Name)));
        }

        [Fact]
        public void Every_ctrl_shift_chord_is_the_declared_variant_of_a_ctrl_chord_that_exists()
        {
            var arms = LeaderSourceScan.RealSwitchArms();
            var handled = arms.SelectMany(a => a.Labels).ToHashSet();
            var ctrlShift = handled.Where(l => IsTier(l, Keys.Control | Keys.Shift)).ToList();

            var undeclared = ctrlShift.Where(l => !CtrlShiftVariants.ContainsKey(l)).Select(Name).ToList();
            Assert.True(undeclared.Count == 0,
                "Ctrl+Shift+letter chords handled by DoLeaderCommand and not declared in "
                + "CtrlShiftVariants: " + string.Join(", ", undeclared)
                + ". Under #515 Ctrl+Shift is the VARIANT of the Ctrl feature with the same initial; "
                + "declare which Ctrl chord this is the variant of, or put it on another tier.");

            var stale = CtrlShiftVariants.Keys.Where(k => !handled.Contains(k)).Select(Name).ToList();
            Assert.True(stale.Count == 0,
                "CtrlShiftVariants declares chords DoLeaderCommand no longer handles — delete their "
                + "lines: " + string.Join(", ", stale));

            var orphans = CtrlShiftVariants.Where(kv => !handled.Contains(kv.Value.Of))
                .Select(kv => Name(kv.Key) + " (variant of the unbound " + Name(kv.Value.Of) + ")").ToList();
            Assert.True(orphans.Count == 0,
                "Ctrl+Shift chords whose Ctrl twin is not bound: " + string.Join(", ", orphans)
                + ". A variant of nothing is a coin toss, not a meaning (#515, 2026-10-05).");

            var mismatched = CtrlShiftVariants
                .Where(kv => (kv.Key & Keys.KeyCode) != (kv.Value.Of & Keys.KeyCode)
                             || (kv.Value.Of & Keys.Modifiers) != Keys.Control)
                .Select(kv => Name(kv.Key)).ToList();
            Assert.True(mismatched.Count == 0,
                "CtrlShiftVariants lines whose twin is not the same letter on the plain Ctrl tier: "
                + string.Join(", ", mismatched));
        }

        [Theory]
        [InlineData(Keys.Control | Keys.R, "RecordActiveSliceHandler")]
        [InlineData(Keys.Control | Keys.P, "PlayActiveSliceHandler")]
        [InlineData(Keys.Control | Keys.Shift | Keys.R, "RecordToFileHandler")]
        [InlineData(Keys.Control | Keys.Shift | Keys.P, "PlayFromComputerHandler")]
        public void Recorder_chords_route_to_their_declared_actions(Keys chord, string handler)
        {
            var arm = LeaderSourceScan.RealSwitchArms().Single(a => a.Labels.Contains(chord));
            var calls = Regex.Matches(arm.Body, @"\b(\w+Handler)\s*\(")
                .Select(m => m.Groups[1].Value).ToArray();
            Assert.Equal(new[] { handler }, calls);
        }

        [Fact]
        public void The_ctrl_shift_audit_can_see_the_tier_it_audits()
        {
            // Positive control: IsTier must match Ctrl+Shift exactly, or the
            // audit above is blind to the very chords it exists for, and the
            // real switch must actually hold some, or a pass means nothing.
            Assert.True(IsTier(Keys.Q | Keys.Control | Keys.Shift, Keys.Control | Keys.Shift));
            Assert.False(IsTier(Keys.Q | Keys.Control, Keys.Control | Keys.Shift));
            Assert.False(IsTier(Keys.Q | Keys.Control | Keys.Shift, Keys.Control));
            var seen = LeaderSourceScan.RealSwitchArms().SelectMany(a => a.Labels)
                .Count(l => IsTier(l, Keys.Control | Keys.Shift));
            Assert.Equal(CtrlShiftVariants.Count, seen);
        }

        [Fact]
        public void The_ctrl_tier_exceptions_are_still_owed()
        {
            // One direction only, by design (see CtrlTierActionDebt): an
            // entry whose chord has left the switch, or has become a layer,
            // is paid debt still on the books.
            var stale = StaleDebt(LeaderSourceScan.RealSwitchArms(), Keys.Control, CtrlTierActionDebt);

            Assert.True(stale.Count == 0,
                "CtrlTierActionDebt lists chords that are no longer bound on the Ctrl tier — delete "
                + "their lines, the debt is paid: " + string.Join(", ", stale.Select(Name)));
        }

        // ────────────────────────────────────────────────────────────────
        //  The digit tier — JJ key 1 sends message 1, bare, and nothing else
        // ────────────────────────────────────────────────────────────────

        private const string DigitSample = @"
            private bool DoLeaderCommand(Keys k)
            {
                switch (k)
                {
                    case Keys.D1: SendMessageSlot(1); break;
                    case Keys.D2: SendMessageSlot(2); break;
                    case Keys.D3 | Keys.Control: EditMessageSlot(3); break;
                    case Keys.D4: ToggleSomething(); break;
                    case Keys.D5:
                    case Keys.D6: SendMessageSlot(5); break;
                    case Keys.H: LeaderKeyHelp(); break;
                    default: break;
                }
                return true;
            }";

        [Fact]
        public void Planted_digit_arms_that_break_the_tier_are_each_reported()
        {
            // The positive control for the digit rules, before trusting their
            // silence on a switch that has no digit arms yet. Three planted
            // breaks: a MODIFIED digit (a second meaning on the tier), a digit
            // that does not send a message, and two digits sharing one arm
            // (two slots, one message — the slice row's own fault, #504, on a
            // different tier). D1 and D2 are the well-formed controls.
            var faults = DigitTierFaults(LeaderSourceScan.SwitchArms(DigitSample, "DoLeaderCommand"));

            Assert.Equal(3, faults.Count);
            Assert.Contains(faults, f => f.StartsWith("Ctrl+D3", StringComparison.Ordinal));
            Assert.Contains(faults, f => f.StartsWith("D4", StringComparison.Ordinal));
            Assert.Contains(faults, f => f.Contains("shares its arm", StringComparison.Ordinal));
        }

        [Fact]
        public void A_digit_after_the_JJ_key_is_bare_and_sends_that_message()
        {
            // The fifth tier, decided in Sprint 48 Track C and recorded in
            // #515's terms: a bare digit after the JJ key sends the message
            // in that slot (Noel, 2026-10-05: "JJ 1 through 7 would do the
            // transmit key"). One meaning, like every other tier — so a
            // modified digit means nothing, and a digit arm does one thing.
            // Vacuously green until Track A lands the arms; the planted test
            // above is what makes that silence trustworthy.
            var faults = DigitTierFaults(LeaderSourceScan.RealSwitchArms());

            Assert.True(faults.Count == 0,
                "The digit tier (JJ key 1 through 9) is not what it claims: " + string.Join("; ", faults)
                + ". A digit after the JJ key is bare and sends that message slot, and means nothing "
                + "else. Ctrl, Alt or Shift on a digit is a second meaning on a one-meaning tier; "
                + "an edit or a preview belongs in the message library's own dialog.");
        }

        /// <summary>
        /// Every way a digit arm can fail the tier: a modifier on the digit,
        /// a body that sends no message, or an arm shared between digits.
        /// </summary>
        private static List<string> DigitTierFaults(List<LeaderSourceScan.SwitchArm> arms)
        {
            var faults = new List<string>();
            foreach (var arm in arms)
            {
                var digits = arm.Labels.Where(l => IsDigit(l & Keys.KeyCode)).ToList();
                if (digits.Count == 0) continue;

                foreach (var d in digits.Where(d => (d & Keys.Modifiers) != Keys.None))
                    faults.Add($"{Name(d)} carries a modifier — the digit tier is bare digits only");

                if (digits.Count > 1)
                    faults.Add($"{string.Join(" and ", digits.Select(Name))} shares its arm — one digit, one message");

                if (!MessageCall.IsMatch(arm.Body))
                    faults.Add($"{Name(digits[0])} does not send a message");
            }
            return faults;
        }

        private static bool IsDigit(Keys code) => code >= Keys.D0 && code <= Keys.D9;

        // ────────────────────────────────────────────────────────────────
        //  Everything that is not a letter — declared, or it is invisible
        // ────────────────────────────────────────────────────────────────

        private const string NonLetterSample = @"
            private bool DoLeaderCommand(Keys k)
            {
                switch (k)
                {
                    case Keys.N: EnterNoiseLayer(); break;
                    case Keys.Oem2:
                    case Keys.Oem2 | Keys.Shift: OpenKeyExplorer(); break;
                    case Keys.F7: SpeakSomething(); break;
                    case Keys.D1 | Keys.Alt: SendMessageSlot(1); break;
                    case Keys.H: LeaderKeyHelp(); break;
                    default: break;
                }
                return true;
            }";

        [Fact]
        public void Planted_non_letter_arms_outside_the_declaration_are_each_reported()
        {
            // The positive control. The sample carries the two slash arms
            // (declared below, as in the real list), one letter arm (not this
            // check's business), and two non-letter arms nobody declared: a
            // function key and a modified digit. Both must be named, by chord,
            // and nothing else may be.
            var arms = LeaderSourceScan.SwitchArms(NonLetterSample, "DoLeaderCommand");
            var declared = new Dictionary<Keys, string>
            {
                [Keys.Oem2] = "help",
                [Keys.Oem2 | Keys.Shift] = "help",
            };

            var undeclared = UndeclaredNonLetters(arms, declared);

            Assert.Equal(new[] { "Alt+D1", "F7" }, undeclared.Select(Name).OrderBy(s => s, StringComparer.Ordinal));
        }

        [Fact]
        public void A_planted_stale_non_letter_declaration_is_reported()
        {
            var arms = LeaderSourceScan.SwitchArms(NonLetterSample, "DoLeaderCommand");
            var declared = new Dictionary<Keys, string>
            {
                [Keys.Oem2] = "help",
                [Keys.Oem2 | Keys.Shift] = "help",
                [Keys.F7] = "real",
                [Keys.D1 | Keys.Alt] = "real",
                [Keys.F9] = "stale — nothing handles it",
            };

            Assert.Equal(new[] { Keys.F9 }, StaleNonLetters(arms, declared));
        }

        [Fact]
        public void Every_non_letter_arm_is_declared_with_its_tier()
        {
            // Sprint 48 Track F. The letter audits above cannot see these: a
            // digit is below Keys.A, a function key and every punctuation key
            // are above Keys.Z, and IsTier is a range check. So every case
            // label whose key code falls outside A to Z must have a line in
            // NonLetterArms saying which tier it belongs to — and the day
            // somebody binds JJ key F7 without recording that, this is the
            // test that says so, in the file where the grammar is written down.
            var arms = LeaderSourceScan.RealSwitchArms();

            var undeclared = UndeclaredNonLetters(arms, NonLetterArms);
            Assert.True(undeclared.Count == 0,
                "Non-letter chords handled by DoLeaderCommand and not declared in NonLetterArms: "
                + string.Join(", ", undeclared.Select(Name))
                + ". Every arm whose key is not a letter must say which tier it belongs to — the "
                + "help tier for the slash key, the digit tier for a message slot (#151), or a new "
                + "tier that #515 has ruled. Add a line to NonLetterArms with the tier and the reason; "
                + "do not widen IsTier to make the letter audits swallow it.");

            var stale = StaleNonLetters(arms, NonLetterArms);
            Assert.True(stale.Count == 0,
                "NonLetterArms declares chords that DoLeaderCommand no longer handles — delete their "
                + "lines: " + string.Join(", ", stale.Select(Name)));
        }

        [Fact]
        public void The_non_letter_sweep_actually_saw_the_slash_arms()
        {
            // Positive control on the real switch, not the sample: the two
            // slash arms are the non-letter chords that exist today, and the
            // declaration must hold exactly them so an empty dictionary and
            // an empty sweep cannot agree about nothing.
            var arms = LeaderSourceScan.RealSwitchArms();
            var nonLetters = arms.SelectMany(a => a.Labels).Where(l => !IsLetter(l & Keys.KeyCode)).Distinct().ToList();

            Assert.Contains(Keys.Oem2, nonLetters);
            Assert.Contains(Keys.Oem2 | Keys.Shift, nonLetters);
            Assert.Contains(Keys.Oem2, NonLetterArms.Keys);
            Assert.Contains(Keys.Oem2 | Keys.Shift, NonLetterArms.Keys);
        }

        private static bool IsLetter(Keys code) => code >= Keys.A && code <= Keys.Z;

        /// <summary>
        /// Every case label whose key code is outside A to Z and which the
        /// declaration does not name. Modifiers are part of the chord: a
        /// declared bare F7 does not declare Ctrl+F7.
        /// </summary>
        private static List<Keys> UndeclaredNonLetters(List<LeaderSourceScan.SwitchArm> arms,
            Dictionary<Keys, string> declared)
        {
            return arms
                .SelectMany(a => a.Labels)
                .Where(l => !IsLetter(l & Keys.KeyCode) && !declared.ContainsKey(l))
                .Distinct()
                .OrderBy(k => k)
                .ToList();
        }

        /// <summary>Declared non-letter chords that no arm of the switch handles.</summary>
        private static List<Keys> StaleNonLetters(List<LeaderSourceScan.SwitchArm> arms,
            Dictionary<Keys, string> declared)
        {
            return declared.Keys
                .Where(k => !arms.Any(a => a.Labels.Contains(k)))
                .OrderBy(k => k)
                .ToList();
        }

        // ────────────────────────────────────────────────────────────────
        //  The two help doors every layer has
        // ────────────────────────────────────────────────────────────────

        [Fact]
        public void H_lists_and_the_slash_key_explores_from_the_open_layer_and_the_armed_one()
        {
            // #514 and #519: H is this layer's list; the slash key, with or
            // without Shift, is the explorer. They must be bound in the
            // switch AND offered identically by the help-armed dispatch after
            // an unknown key (#303), or the layer would answer the same key
            // two ways depending on how it was reached.
            var arms = LeaderSourceScan.RealSwitchArms();

            var h = arms.Single(a => a.Labels.Contains(Keys.H));
            Assert.Equal(new[] { Keys.H }, h.Labels);
            Assert.Contains("LeaderKeyHelp(", h.Body);

            var slash = arms.Single(a => a.Labels.Contains(Keys.Oem2));
            Assert.Contains(Keys.Oem2 | Keys.Shift, slash.Labels);
            Assert.Contains("OpenKeyExplorer(", slash.Body);
            Assert.DoesNotContain("LeaderKeyHelp(", slash.Body);

            string src = LeaderSourceScan.ReadSource(Path.Combine("JJFlexWpf", "KeyCommands.cs"));
            int from = src.IndexOf("=== LEADER HELP-ARMED DISPATCH", StringComparison.Ordinal);
            int to = src.IndexOf("Check for leader key trigger", from, StringComparison.Ordinal);
            Assert.True(from >= 0 && to > from, "the help-armed dispatch block was not found in DoCommand");
            string armed = LeaderSourceScan.BlankStringsAndComments(src.Substring(from, to - from));
            Assert.Contains("LeaderKeyHelp()", armed);
            Assert.Contains("OpenKeyExplorer()", armed);
        }

        [Fact]
        public void The_sweep_actually_saw_the_layer()
        {
            // Positive control on the sweep itself: an empty arm list makes
            // every "no offenders" assertion above pass vacuously.
            var arms = LeaderSourceScan.RealSwitchArms();
            Assert.True(arms.Count >= 30, $"only {arms.Count} arms read out of DoLeaderCommand — the scanner is broken");
            Assert.Contains(arms, a => a.Labels.Contains(Keys.V) && LayerEntry.IsMatch(a.Body));   // a known layer
            Assert.Contains(arms, a => a.Labels.Contains(Keys.F | Keys.Shift));                    // slice F itself
        }

        // ────────────────────────────────────────────────────────────────
        //  The checks, as functions over arms, so the planted samples above
        //  exercise exactly the code the real sweep runs
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// Every way the slice row can fail its own claim: a letter A to H with
        /// no Shift arm, an arm shared with another chord, or an arm bound to
        /// an index other than the letter's own.
        /// </summary>
        private static List<string> SliceRowFaults(List<LeaderSourceScan.SwitchArm> arms)
        {
            var faults = new List<string>();
            for (int i = 0; i < 8; i++)
            {
                Keys chord = (Keys)('A' + i) | Keys.Shift;
                var arm = arms.FirstOrDefault(a => a.Labels.Contains(chord));
                if (arm == null) { faults.Add(Name(chord)); continue; }

                if (arm.Labels.Count != 1)
                    faults.Add($"{Name(chord)} shares its arm with {string.Join(", ", arm.Labels.Where(l => l != chord).Select(Name))}");

                var jump = SliceJump.Match(arm.Body);
                if (!jump.Success)
                    faults.Add($"{Name(chord)} is bound to something other than a slice jump");
                else if (int.Parse(jump.Groups[1].Value) != i)
                    faults.Add($"{Name(chord)} jumps to slice index {jump.Groups[1].Value}, not {i}");
            }
            return faults;
        }

        /// <summary>
        /// Chords on the given tier whose arm is a one-shot (not a layer entry)
        /// and which the debt list does not declare.
        /// </summary>
        private static List<Keys> UndeclaredOneShots(List<LeaderSourceScan.SwitchArm> arms, Keys tier,
            Dictionary<Keys, string> debt, Keys[] exempt)
        {
            return arms
                .Where(a => !LayerEntry.IsMatch(a.Body))
                .SelectMany(a => a.Labels)
                .Where(l => IsTier(l, tier) && !debt.ContainsKey(l) && !exempt.Contains(l))
                .Distinct()
                .OrderBy(k => k)
                .ToList();
        }

        /// <summary>
        /// Debt entries whose chord no longer has a one-shot arm on that tier
        /// — either it became a layer, moved tiers, or was unbound.
        /// </summary>
        private static List<Keys> StaleDebt(List<LeaderSourceScan.SwitchArm> arms, Keys tier,
            Dictionary<Keys, string> debt, Func<LeaderSourceScan.SwitchArm, bool>? isOneShot = null)
        {
            isOneShot ??= a => !LayerEntry.IsMatch(a.Body);
            return debt.Keys
                .Where(k => IsTier(k, tier))
                .Where(k => !arms.Any(a => a.Labels.Contains(k) && isOneShot(a)))
                .OrderBy(k => k)
                .ToList();
        }

        /// <summary>A letter chord carrying exactly the given modifier set (None for plain).</summary>
        private static bool IsTier(Keys chord, Keys modifiers)
        {
            Keys code = chord & Keys.KeyCode;
            return code >= Keys.A && code <= Keys.Z && (chord & Keys.Modifiers) == modifiers;
        }

        private static string Name(Keys chord)
        {
            string mods = "";
            if ((chord & Keys.Control) != 0) mods += "Ctrl+";
            if ((chord & Keys.Alt) != 0) mods += "Alt+";
            if ((chord & Keys.Shift) != 0) mods += "Shift+";
            return mods + (chord & Keys.KeyCode);
        }

        [Fact]
        public void The_debt_lists_have_shrunk_to_what_the_grammar_cannot_place()
        {
            // The count is the finding. Sprint 44 Track J recorded sixteen
            // plain-letter one-shots and five Shift toggles; Sprint 48 Track C
            // paid every line the grammar could derive a chord for, and what
            // is left is one collision of initials per line. If this number
            // goes UP, a one-shot was added on a plain or Shift letter instead
            // of on its tier — read the failure in the test above, not this
            // one. If it goes down, a layer landed: lower the number here too.
            // Sprint 48 Track F paid C and Shift+P into the audio layer, and
            // P, S, Shift+N, Shift+R and Shift+S into the noise layer (#518).
            // The Shift tier's debt is ZERO: the slice-jump rule holds at the
            // top level for the first time.
            // #1429 step 7 paid the last plain-letter line (D, into the tuning
            // layer's Ctrl+D): the plain tier's debt is ZERO too.
            Assert.Equal(0, PlainTierDebt.Count);
            Assert.Equal(0, ShiftTierDebt.Count);
            Assert.Equal(1, AltTierLayerDebt.Count);
            Assert.Equal(2, CtrlTierActionDebt.Count);
        }
    }
}
