#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Radios;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// The version-2 entry envelope: what it accepts, what it refuses, and
    /// every promise it makes to the readers that were already here.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The shape of this file follows the risk.</b> The dangerous failure is
    /// not a parser that rejects something valid — that fails loudly on the
    /// first run. It is a parser that quietly reads a misspelled classification
    /// as a verbosity tier, or a merge that silently drops a safety message's
    /// shelf life, and then ships something that still speaks. Most of what is
    /// below is refusals.
    /// </para>
    /// </remarks>
    // LEXICON_SCANNER_EXEMPT — this file names keys that deliberately do NOT
    // exist, to prove the missing-key fallback still answers rather than
    // throwing. Sweeping it for unresolvable keys would report its own subject
    // as a defect.
    //
    // In the RadioConfig statics collection because it calls Lexicon.Forget()
    // and Lexicon.Load(), which are process-wide. xUnit runs test classes in
    // parallel, so without this it would clear the catalogue underneath another
    // class's sweep and the failure would surface far from its cause.
    [Collection(RadioConfigStaticsCollection.Name)]
    public class LexiconEnvelopeTests
    {
        private static IReadOnlyDictionary<string, LexiconEntry> Parse(string json)
            => LexiconBaseline.Parse(json);

        // ────────────────────────────────────────────────────────────────
        //  Nothing that worked before stops working
        // ────────────────────────────────────────────────────────────────

        [Fact]
        public void APlainStringStillParsesAndIsUnclassified()
        {
            var entries = Parse("""{ "a.b": "Hello" }""");

            Assert.Equal("Hello", entries["a.b"].Resolve(VerbosityLevel.Chatty));
            Assert.False(entries["a.b"].IsLadder);

            // Not "defaulted to forgettable", not "assumed safe". Nobody has
            // said, and the entry says so.
            Assert.Equal(DeliveryClassification.Unclassified, entries["a.b"].Classification);
            Assert.Null(entries["a.b"].Delivery);
        }

        [Fact]
        public void ALegacyLadderStillParsesWithEveryTier()
        {
            var entries = Parse("""
                { "a.b": { "critical": "Cut", "terse": "Transmit cut", "chatty": "Transmit was cut" } }
                """);

            LexiconEntry entry = entries["a.b"];
            Assert.True(entry.IsLadder);
            Assert.Equal("Cut", entry.Resolve(VerbosityLevel.Critical));
            Assert.Equal("Transmit cut", entry.Resolve(VerbosityLevel.Terse));
            Assert.Equal("Transmit was cut", entry.Resolve(VerbosityLevel.Chatty));
            Assert.Equal(DeliveryClassification.Unclassified, entry.Classification);
        }

        [Fact]
        public void TheShippedLaddersStillResolveAtEveryTierTheyDefine()
        {
            // The positive control for the whole migration. An envelope format
            // that handled only strings would damage behaviour that works
            // today, and this is the behaviour.
            int ladders = 0, tiers = 0;
            foreach (string partition in Lexicon.Partitions)
            {
                foreach (var pair in LexiconBaseline.FromShipped(partition))
                {
                    if (!pair.Value.IsLadder) continue;
                    ladders++;
                    foreach (string tier in pair.Value.DefinedTiers)
                    {
                        tiers++;
                        VerbosityLevel level = tier switch
                        {
                            "critical" => VerbosityLevel.Critical,
                            "terse" => VerbosityLevel.Terse,
                            "diagnostic" => VerbosityLevel.Diagnostic,
                            _ => VerbosityLevel.Chatty,
                        };
                        Assert.False(string.IsNullOrWhiteSpace(pair.Value.Resolve(level)),
                            pair.Key + " resolves to nothing at " + tier);
                    }
                }
            }

            // Nine until Track L9, which added the two forms of the picker's
            // last-seen SmartLink row (#619): Noel asked for a terse form
            // that is short, and a ladder is how a key carries one. The test
            // was named for the count; it is named for the rule now.
            // Fifteen from Track L10: Noel's approved terse and chatty pairs
            // for four MultiFlex rows a radio has not confirmed (#634), the
            // SmartLink row with and without a station name, and the local
            // network and unknown-source rows in their pattern.
            // Seventeen from Track L13: Noel's approved pairs for the two
            // no-station companions, local network and unknown source (#634).
            // Eighteen from Sprint 48 Track F: the noise layer's entry
            // sentence, a ladder like the audio and filter layers' (#518).
            // Nineteen from junkbox #693: the JJ key near miss, Noel's ruled
            // Chatty and Terse sentences (2026-10-06).
            // Twenty from the Check your audio Track B fix round (#835): the
            // near miss that names two chords, ruled 2026-10-28 21:25.
            // Twenty-one from the 2026-11-02 junk box rulings round (#861, J3):
            // the mic input left on PC at a disconnect, Noel's Chatty and Terse.
            // Twenty-two from its round two (Codex's R5): the neutral form, when
            // no carrier was established (DRAFT).
            // Twenty-three from its round four (J28): a typed frequency the radio
            // refused, Noel's sentence at Terse and Chatty.
            // Combined at the 2026-11-07 merge of both batches: the 2026-11-02
            // batch added three (above) and the 2026-11-06 batch fifteen (below).
            // Thirty from the 2026-11-06 junk box rulings round (#748): filter
            // edge mode's entry, refusal and step sentences, each Terse plus a
            // Chatty form that says more (Noel's ruling J2). DRAFT prose.
            // Thirty-two: the filter layer's width readouts, Terse and Chatty
            // (#747, J13). DRAFT prose.
            // Thirty-three: the preset announcement (#747 round four).
            // Thirty-four: the preset left unchanged (#747 round five).
            // Thirty-five: the audio preset announcement (#747 round ten, J29).
            // Twenty-two from Unified takes round four: the reference's
            // finished sentence and its push to talk form, Noel's ruled
            // chatty and terse pairs (2026-11-05 01:39 to 01:41).
            // Twenty-four from Unified takes part 7n-2 (task 904): the radio still
            // transmitting after the app let go, an audio check's form and the
            // general one, Noel's ruled Chatty and Terse (2026-11-06 17:40, C5).
            // Forty-two at the merge of Unified takes onto main: main's 38 plus takes' four.
            // Forty-three from junk box batch 14's words (#773): a typed notch
            // frequency the box could not read, Noel's own Chatty and Terse
            // sentences (2026-11-19).
            // Forty-four with junk box batch 13's words (#567) underneath: a
            // power limit above the radio's power, Noel's own Chatty and Terse
            // sentences (2026-11-19). Both sides moved 42 to 43, so the merge
            // took one line and the count was one short.
            // Forty-seven with junk box batch 32 (#1288): the repeater offset
            // said with its size and unit, and Terse shorter (Noel's ruling of
            // 2026-11-24, decision 3), and the size not set or stored.
            // Forty-eight with the approved words of 2026-12-11: Offset off
            // says "simplex" at Chatty, so it became a ladder too.
            // Sprint 49 Track E: the noise surface's ladders, 57 of them, every one
            // with Critical, Terse and Chatty tiers (design part six).
            // Sprint 49 Track H2 words round: Codex's seven transmit ladders, plus the
            // transmit model twin and the transmit no-engine hint (86).
            // Sprint 49 merged into main (2026-12-19): main's change and Sprint 49's,
            // summed from the common base (47, main +1, Sprint 49 +66).
            // 115 with the voice starting point on NNR (#1604).
            Assert.Equal(115, ladders);
            Assert.True(tiers >= 27, "only " + tiers + " ladder tiers were seen");
        }

        // ────────────────────────────────────────────────────────────────
        //  The envelope
        // ────────────────────────────────────────────────────────────────

        private const string Warning = """
            {
              "a.warning": {
                "text": "Reflected power is high, stopping transmit.",
                "delivery": {
                  "shelfLife": "perishable",
                  "validity": "transmit.active",
                  "historyKey": "a.warning.history",
                  "receipt": "warning"
                }
              },
              "a.warning.history": { "text": "A moment ago, transmit was cut.", "delivery": null }
            }
            """;

        [Fact]
        public void AnEnvelopeCarriesItsWordsAndItsContract()
        {
            var entries = Parse(Warning);
            LexiconEntry entry = entries["a.warning"];

            Assert.Equal("Reflected power is high, stopping transmit.", entry.Resolve(VerbosityLevel.Chatty));
            Assert.Equal(DeliveryClassification.Message, entry.Classification);
            Assert.Equal(ShelfLife.Perishable, entry.Delivery!.ShelfLife);
            Assert.Equal("transmit.active", entry.Delivery.Validity);
            Assert.Equal("a.warning.history", entry.Delivery.HistoryKey);
            Assert.Equal(ReceiptPolicy.Warning, entry.Delivery.Receipt);
        }

        [Fact]
        public void AnExplicitNullDeliveryIsAnAnswerAndNotAnAbsence()
        {
            var entries = Parse(Warning);
            LexiconEntry history = entries["a.warning.history"];

            // The difference this test exists for: somebody LOOKED at this
            // string and said it is not a standalone message. That is not the
            // same as nobody having said anything.
            Assert.Equal(DeliveryClassification.TextOnly, history.Classification);
            Assert.Null(history.Delivery);
            Assert.NotEqual(DeliveryClassification.Unclassified, history.Classification);
        }

        [Fact]
        public void AnEnvelopeMayWrapALadder()
        {
            var entries = Parse("""
                {
                  "a.b": {
                    "text": { "critical": "Hot", "terse": "PA hot", "chatty": "The PA is at 70 degrees" },
                    "delivery": {
                      "shelfLife": "persistent",
                      "validity": "pa.temperature",
                      "historyKey": "a.b.history",
                      "receipt": "warning"
                    }
                  }
                }
                """);

            LexiconEntry entry = entries["a.b"];
            Assert.True(entry.IsLadder);
            Assert.Equal("Hot", entry.Resolve(VerbosityLevel.Critical));
            Assert.Equal(ShelfLife.Persistent, entry.Delivery!.ShelfLife);
        }

        [Fact]
        public void AnEnvelopeWithTextAndNoDeliveryFieldIsStillUnclassified()
        {
            var entries = Parse("""{ "a.b": { "text": "Hello" } }""");

            // Saying nothing in an envelope is the same silence as saying
            // nothing in a bare string, and gets the same answer.
            Assert.Equal(DeliveryClassification.Unclassified, entries["a.b"].Classification);
        }

        // ────────────────────────────────────────────────────────────────
        //  Refusals — the half that matters
        // ────────────────────────────────────────────────────────────────

        private static string Refusal(string json)
        {
            JsonException ex = Assert.Throws<JsonException>(() => Parse(json));
            return ex.Message;
        }

        [Fact]
        public void AMisspelledMetadataFieldIsNeverReadAsAVerbosityTier()
        {
            // The specific quiet failure this detection exists to prevent: an
            // object naming 'delivary' would otherwise fall into the ladder
            // reader, which would report an unknown TIER and send whoever is
            // reading the error looking in the wrong place entirely.
            string message = Refusal("""
                { "a.b": { "text": "Hi", "delivary": { "shelfLife": "forgettable" } } }
                """);

            Assert.Contains("unknown envelope field", message, StringComparison.Ordinal);
            Assert.Contains("delivary", message, StringComparison.Ordinal);
        }

        [Fact]
        public void AnEnvelopeWithoutTextIsRefused()
        {
            string message = Refusal("""{ "a.b": { "delivery": null } }""");
            Assert.Contains("no 'text'", message, StringComparison.Ordinal);
        }

        [Fact]
        public void ADuplicateEnvelopeFieldIsRefusedRatherThanResolvedSilently()
        {
            string message = Refusal("""{ "a.b": { "text": "One", "text": "Two" } }""");
            Assert.Contains("more than once", message, StringComparison.Ordinal);
        }

        [Fact]
        public void ADuplicateLadderTierIsRefusedToo()
        {
            string message = Refusal("""{ "a.b": { "chatty": "One", "chatty": "Two" } }""");
            Assert.Contains("more than once", message, StringComparison.Ordinal);
        }

        [Fact]
        public void AMissingShelfLifeIsRefusedAndTheMessageSaysThereIsNoDefault()
        {
            string message = Refusal("""
                { "a.b": { "text": "Hi", "delivery": { "validity": "request-scoped", "receipt": "none" } } }
                """);

            Assert.Contains("no 'shelfLife'", message, StringComparison.Ordinal);
            Assert.Contains("no default", message, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("Perishable")]      // capitalised
        [InlineData("urgent")]          // an importance word, which is the wrong axis
        [InlineData("permanent")]       // a plausible near-miss
        [InlineData("")]
        public void AnythingButTheThreeWordsIsRefused(string value)
        {
            string message = Refusal("""
                { "a.b": { "text": "Hi", "delivery": { "shelfLife": "@", "validity": "request-scoped", "receipt": "none" } } }
                """.Replace("@", value, StringComparison.Ordinal));

            Assert.Contains("perishable, persistent and forgettable", message, StringComparison.Ordinal);
        }

        [Fact]
        public void AForgettableMessageStillHasToNameItsValidityContract()
        {
            // No replay policy makes an obsolete FIRST presentation truthful,
            // so even the class that is never retried names its premise.
            string message = Refusal("""
                { "a.b": { "text": "PC audio on", "delivery": { "shelfLife": "forgettable", "receipt": "none" } } }
                """);

            Assert.Contains("no 'validity'", message, StringComparison.Ordinal);
            Assert.Contains("request-scoped", message, StringComparison.Ordinal);
        }

        [Fact]
        public void ARetainedMessageWithoutAHistoryKeyIsRefused()
        {
            string message = Refusal("""
                { "a.b": { "text": "Hot", "delivery": { "shelfLife": "persistent", "validity": "pa.temperature", "receipt": "warning" } } }
                """);

            Assert.Contains("historyKey", message, StringComparison.Ordinal);
        }

        [Fact]
        public void AForgettableMessageNeedsNoHistoryKey()
        {
            var entries = Parse("""
                { "a.b": { "text": "PC audio on", "delivery": { "shelfLife": "forgettable", "validity": "request-scoped", "receipt": "none" } } }
                """);

            Assert.Equal(ShelfLife.Forgettable, entries["a.b"].Delivery!.ShelfLife);
            Assert.Null(entries["a.b"].Delivery.HistoryKey);
        }

        [Fact]
        public void AMissingReceiptIsRefusedBecauseHavingNoneIsADecision()
        {
            string message = Refusal("""
                { "a.b": { "text": "Hi", "delivery": { "shelfLife": "forgettable", "validity": "request-scoped" } } }
                """);

            Assert.Contains("no 'receipt'", message, StringComparison.Ordinal);
        }

        [Fact]
        public void AnInventedEarconNameIsRefused()
        {
            // The vocabulary is Noel's accessibility decision, so a wording
            // file cannot add to it by naming a sound that does not exist.
            string message = Refusal("""
                { "a.b": { "text": "Hi", "delivery": { "shelfLife": "forgettable", "validity": "request-scoped", "receipt": "klaxon" } } }
                """);

            Assert.Contains("none, warning and capture", message, StringComparison.Ordinal);
            Assert.Contains("accessibility decision", message, StringComparison.Ordinal);
        }

        [Fact]
        public void ATtlFieldIsRefusedAndTheMessageSaysWhy()
        {
            // The ruling in a test. Nothing decides staleness by counting
            // seconds, so a lifetime in a delivery descriptor is not an
            // unsupported field to be ignored — it is the wrong idea, and the
            // refusal says so where somebody will read it.
            string message = Refusal("""
                { "a.b": { "text": "Hi", "delivery": { "shelfLife": "forgettable", "validity": "request-scoped", "receipt": "none", "ttlSeconds": "20" } } }
                """);

            Assert.Contains("unknown delivery field", message, StringComparison.Ordinal);
            Assert.Contains("counting seconds", message, StringComparison.Ordinal);
        }

        [Fact]
        public void AnEmptyStringIsStillRefusedInsideAnEnvelope()
        {
            string message = Refusal("""{ "a.b": { "text": "   " } }""");
            Assert.Contains("no text", message, StringComparison.Ordinal);
        }

        // ────────────────────────────────────────────────────────────────
        //  Cross-entry checks
        // ────────────────────────────────────────────────────────────────

        [Fact]
        public void AHistoryKeyThatNamesNothingIsReported()
        {
            var entries = Parse("""
                { "a.b": { "text": "Cut", "delivery": { "shelfLife": "perishable", "validity": "transmit.active", "historyKey": "a.nowhere", "receipt": "warning" } } }
                """);

            var findings = LexiconSchema.Validate(entries);
            Assert.Single(findings);
            Assert.Contains("not in the catalog", findings[0].Message, StringComparison.Ordinal);
        }

        [Fact]
        public void AHistoryKeyThatIsItselfAMessageIsReported()
        {
            // History is read through the explicit fact-read path. A history
            // key that is a standalone message would be reachable by an
            // automatic current-message route, which is how an old present-
            // tense assurance gets replayed under a history heading.
            var entries = Parse("""
                {
                  "a.b": { "text": "Cut", "delivery": { "shelfLife": "perishable", "validity": "transmit.active", "historyKey": "a.h", "receipt": "warning" } },
                  "a.h": { "text": "It was cut", "delivery": { "shelfLife": "forgettable", "validity": "request-scoped", "receipt": "none" } }
                }
                """);

            var findings = LexiconSchema.Validate(entries);
            Assert.Single(findings);
            Assert.Contains("text-only", findings[0].Message, StringComparison.Ordinal);
        }

        [Fact]
        public void AValidHistoryReferenceReportsNothing()
        {
            // The positive control. A validator that finds a problem in
            // everything has not established that it can see a correct one.
            Assert.Empty(LexiconSchema.Validate(Parse(Warning)));
        }

        [Fact]
        public void AnUnregisteredValidityContractIsReportedOnlyWhenSomethingIsRegistered()
        {
            var entries = Parse(Warning);

            // No registry supplied: no opinion, because in a process where no
            // domain has started, reporting every contract as unknown is noise
            // rather than evidence.
            Assert.Empty(LexiconSchema.Validate(entries, registeredContracts: null));

            var findings = LexiconSchema.Validate(entries, new[] { "something.else" });
            Assert.Single(findings);
            Assert.Contains("no domain owner has registered", findings[0].Message, StringComparison.Ordinal);

            Assert.Empty(LexiconSchema.Validate(entries, new[] { "transmit.active" }));
        }

        [Fact]
        public void TheBuiltInRequestScopedContractNeedsNoRegistration()
        {
            var entries = Parse("""
                { "a.b": { "text": "Hi", "delivery": { "shelfLife": "forgettable", "validity": "request-scoped", "receipt": "none" } } }
                """);

            Assert.Empty(LexiconSchema.Validate(entries, Array.Empty<string>()));
        }

        // ────────────────────────────────────────────────────────────────
        //  The overlay merge — the migration's sharpest edge
        // ────────────────────────────────────────────────────────────────

        private static (Dictionary<string, LexiconEntry> Baseline, List<LexiconProblem> Problems) MergeOverlay(
            string baselineJson, string overlayJson)
        {
            var baseline = new Dictionary<string, LexiconEntry>(Parse(baselineJson), StringComparer.Ordinal);
            var overlay = new Dictionary<string, LexiconEntry>(Parse(overlayJson), StringComparer.Ordinal);
            var problems = new List<LexiconProblem>();
            Lexicon.Merge(baseline, overlay, problems, "test");
            return (baseline, problems);
        }

        [Fact]
        public void AnOverlayThatChangesWordsInheritsTheShippedDeliveryContract()
        {
            // Before the envelope, Merge replaced the whole entry — correct
            // when an entry was only words. Under the new shape that same line
            // would strip a safety message's shelf life, its validity contract,
            // its history key and its receipt, and the result would still
            // speak, so nothing would look broken.
            var (baseline, problems) = MergeOverlay(Warning, """
                { "a.warning": "Too much power is coming back. I stopped transmitting." }
                """);

            LexiconEntry merged = baseline["a.warning"];
            Assert.Equal("Too much power is coming back. I stopped transmitting.",
                merged.Resolve(VerbosityLevel.Chatty));

            Assert.Equal(DeliveryClassification.Message, merged.Classification);
            Assert.Equal(ShelfLife.Perishable, merged.Delivery!.ShelfLife);
            Assert.Equal("transmit.active", merged.Delivery.Validity);
            Assert.Equal("a.warning.history", merged.Delivery.HistoryKey);
            Assert.Equal(ReceiptPolicy.Warning, merged.Delivery.Receipt);
            Assert.Empty(problems);
        }

        [Fact]
        public void AnOverlayLadderAlsoInheritsTheShippedContract()
        {
            var (baseline, _) = MergeOverlay(Warning, """
                { "a.warning": { "critical": "Cut", "terse": "Transmit cut", "chatty": "Transmit was cut" } }
                """);

            LexiconEntry merged = baseline["a.warning"];
            Assert.True(merged.IsLadder);
            Assert.Equal("Cut", merged.Resolve(VerbosityLevel.Critical));
            Assert.Equal(ShelfLife.Perishable, merged.Delivery!.ShelfLife);
        }

        [Fact]
        public void AnOverlayThatTriesToChangeTheContractKeepsItsWordsAndLosesTheChange()
        {
            var (baseline, problems) = MergeOverlay(Warning, """
                { "a.warning": { "text": "Stopped.", "delivery": { "shelfLife": "forgettable", "validity": "request-scoped", "receipt": "none" } } }
                """);

            LexiconEntry merged = baseline["a.warning"];
            Assert.Equal("Stopped.", merged.Resolve(VerbosityLevel.Chatty));

            // Words are his. Lifecycle is not.
            Assert.Equal(ShelfLife.Perishable, merged.Delivery!.ShelfLife);
            Assert.Equal(ReceiptPolicy.Warning, merged.Delivery.Receipt);

            Assert.Single(problems);
            Assert.Contains("delivery classification", problems[0].Message, StringComparison.Ordinal);
        }

        [Fact]
        public void AnOverlayRestatingTheSameContractIsNotAnError()
        {
            var (_, problems) = MergeOverlay(Warning, """
                { "a.warning": { "text": "Stopped.", "delivery": { "shelfLife": "perishable", "validity": "transmit.active", "historyKey": "a.warning.history", "receipt": "warning" } } }
                """);

            Assert.Empty(problems);
        }

        [Fact]
        public void AnOverlayOnlyKeyStaysReadableButCarriesNoAuthority()
        {
            var (baseline, problems) = MergeOverlay(Warning, """
                { "a.invented": { "text": "Something I made up", "delivery": { "shelfLife": "persistent", "validity": "transmit.active", "historyKey": "a.warning.history", "receipt": "warning" } } }
                """);

            // Readable, so nothing an operator added stops working.
            Assert.Equal("Something I made up", baseline["a.invented"].Resolve(VerbosityLevel.Chatty));

            // But a wording file cannot mint a message the application
            // announces on its own account.
            Assert.Equal(DeliveryClassification.Unclassified, baseline["a.invented"].Classification);
            Assert.Null(baseline["a.invented"].Delivery);
            Assert.Single(problems);
        }

        [Fact]
        public void TheOldTwoArgumentMergeStillMergesKeyByKey()
        {
            // The rule this file must not break while changing everything
            // around it: an operator who edits one word does not lose the other
            // four hundred keys in that partition.
            var baseline = new Dictionary<string, LexiconEntry>(StringComparer.Ordinal)
            {
                ["a.one"] = LexiconEntry.Plain("One"),
                ["a.two"] = LexiconEntry.Plain("Two"),
            };
            var overlay = new Dictionary<string, LexiconEntry>(StringComparer.Ordinal)
            {
                ["a.one"] = LexiconEntry.Plain("Uno"),
            };

            Lexicon.Merge(baseline, overlay);

            Assert.Equal("Uno", baseline["a.one"].Resolve(VerbosityLevel.Chatty));
            Assert.Equal("Two", baseline["a.two"].Resolve(VerbosityLevel.Chatty));
        }

        // ────────────────────────────────────────────────────────────────
        //  The typed lookup
        // ────────────────────────────────────────────────────────────────

        [Fact]
        public void TheTypedLookupKeepsTheKeyAndTheArgumentsUnrendered()
        {
            LexiconMessage message = Lexicon.Message("connect.status.not_connected");

            Assert.Equal("connect.status.not_connected", message.Key);
            Assert.True(message.CatalogGeneration > 0);
            Assert.Equal(Lexicon.Get("connect.status.not_connected"), message.Text());
        }

        [Fact]
        public void TheTypedLookupAndThePlainOneNeverDisagreeAboutWords()
        {
            foreach (string key in new[]
                     {
                         "connect.status.not_connected",
                         "audio.audio_layer.entered",          // a shipped ladder
                         "connect.disconnect.announcement",    // a shipped four-tier ladder
                     })
            {
                foreach (VerbosityLevel level in new[]
                         { VerbosityLevel.Critical, VerbosityLevel.Terse, VerbosityLevel.Chatty })
                {
                    Assert.Equal(Lexicon.Get(key, level), Lexicon.Message(key).Text(level));
                }
            }
        }

        [Fact]
        public void AMissingKeyComesBackHandledRatherThanThrowing()
        {
            // A caller that has already admitted a fact must not lose it
            // because a lookup failed. What it may not do is present it.
            LexiconMessage message = Lexicon.Message("nothing.like.this.exists");

            Assert.Equal("nothing.like.this.exists", message.Key);
            Assert.Equal("nothing.like.this.exists", message.Text());
            Assert.Equal(DeliveryClassification.Unclassified, message.Classification);
            Assert.False(message.IsPresentableMessage);
        }

        [Fact]
        public void TheMigrationHasClassifiedExactlyTheFactsSurfaceSoFar()
        {
            // The state of the migration, pinned. Legacy entries carry no
            // classification and are frozen in the manifest; the facts surface
            // is classified, and is the shipped corpus's positive control that
            // an envelope really loads.
            //
            // 2,757, NOT the 2,979 this said until 2026-09-25. The full legacy
            // set is 2,979 — 2,970 strings and nine ladders — and 222 of them
            // are Track I's alarm keys, which are QUARANTINED in the manifest
            // (#627) because Track I is not merged and those keys do not exist
            // in this tree. 2,979 minus 222, plus the three ownership-question strings
            // added under #638, is 2,760.
            //
            // SO THIS TEST FAILING WITH "Expected 2760, Actual 2982" IS THE
            // EXPECTED RESULT WHEN TRACK I MERGES, and it is a third deliberate
            // tripwire for that event alongside
            // LegacyUnclassifiedQuarantineTests. Read it as "the quarantine has
            // ended, put the number back", NOT as the migration going
            // backwards. Restore 2,982 then.
            //
            // The number is pinned so the migration can only shrink. That is
            // still true; the baseline it shrinks from is simply this tree's.
            //
            // 2,809 since the Track H merge (2026-09-29), NOT 2,757: Track H's
            // 52 keys — the fifteen logging.capture.dropped.* strings of the
            // drop window and the thirty-seven logging.recording.health.*
            // strings — were written on a branch that predates the store and
            // arrived unclassified, so they were frozen in the manifest at the
            // merge (#629, the same move as the heartbeat re-freeze) rather
            // than classified there, because classification is a #617 speech
            // decision. So this went UP by 52 for the same reason it will go
            // up by 222 when Track I merges: a branch older than the store
            // landed. When Track I merges, this reads 3,031.
            //
            // Then 2,810 on Track L, and it moves by ONE, not four: bringing
            // integration into Track L added four SmartLink keys L had written
            // and removed three L had renamed away (#629, frozen for the same
            // reason). Whichever of L and I integrates second adds its own
            // delta on top of the other's figure.
            //
            // Then 2,821 on Track L6 (#634): the eleven DRAFT sentences of the
            // MultiFlex client list — reported-by-SmartLink rows, may-have-left,
            // the summary and disconnect-reason lines, the blast-radius caveat,
            // and the two station-name rescue details — are frozen, not
            // classified, because their wording is Noel's and unruled and
            // their classification is a #617 speech decision nobody has made.
            // When Track I merges on top of this, it reads 3,043.
            //
            // Then 2,823 on Track L7 (#634, Sol's review of L6): the two
            // local-network forms of the reported-client row, so a client
            // only a LAN broadcast listed stops saying SmartLink reported it.
            // Frozen as DRAFTS for the same reason as L6's. When Track I
            // merges on top of this, it reads 3,045.
            //
            // Then 2,825 on Track L8 (#634, Sol's review of L7): the two
            // forms of the reported-client row for a client no source was
            // observed reporting — already on the vendor object when the
            // attempt attached — so such a row names no source instead of
            // inferring SmartLink from the object's channel. Frozen as
            // DRAFTS for the same reason. When Track I merges on top of
            // this, it reads 3,047.
            //
            // Then 2,827 on Track L9 (#619, Noel's ruling of 2026-09-30):
            // the two forms of the picker row for a radio last seen on
            // SmartLink and not currently confirmed, each a terse and chatty
            // ladder. Frozen as DRAFTS for the same reason. When Track I
            // merges on top of this, it reads 3,049.
            //
            // Then 2,828 on Track L11 (#634, Sol's scoped review of L9 and
            // L10): the Disconnect reason for a client the radio identified
            // that may have left since, which the approved "until the radio
            // identifies it" states falsely. Frozen as a DRAFT for the same
            // reason. When Track I merges on top of this, it reads 3,050.
            //
            // 3,031 since Track IJK brought Track I in (2026-10-01): the 222
            // alarm keys left quarantine and are frozen live in the manifest,
            // exactly as the paragraph above predicted. Still unclassified,
            // still frozen by fingerprint, because classifying them is a #617
            // speech decision that this merge does not take.
            //
            // 3,037 after Track IJK's fixes to Track I's review findings: six
            // new alarms.validation.* sentences for a number the editor could
            // not read (finding 6), frozen by the gate's own printed lines.
            //
            // 3,039 with two more from the same review's prose qualifications:
            // alarms.summary.not_ready (an enabled alarm that cannot judge its
            // condition yet is said, not hidden under "none active") and
            // alarms.summary.item_last_known (a stopped meter's last value is
            // history, and the sentence says so).
            //
            // 3,043 with the four alarms.point.*.terse keys of Noel's
            // 2026-09-23 ruling (#566: no commas, and the place phrase gets two
            // lengths). The thirteen keys that ruling REWORDED were re-frozen
            // with the gate's printed fingerprints rather than classified,
            // which is the #629 tension taken the same way Tracks H and L took
            // it: classification is a #617 speech decision and not this
            // merge's to make.
            //
            // 3,062 when Track IJK (I, J and K carried forward) merged on top of
            // Track L, 2026-10-01: L's 19 over the 2,809 base (2,828) plus IJK's
            // 234 (the 222 restored alarm keys and twelve new ones, 3,043 on its
            // own branch). Each side's paragraphs above are kept so the figure can
            // be re-derived; the number is the sum, confirmed by running this test
            // on the merged tree rather than by arithmetic alone.
            //
            // 3,063 with alarms.event.silenced (Track IJK2, 2026-10-01): the
            // history row for the operator's Ctrl standing an alarm's warning
            // down, which #617's 2026-09-24 ruling makes a state of its own —
            // not an acknowledgement — lasting until the reading worsens. Frozen
            // with the gate's printed line, not classified (#629 stands).
            //
            // 3,068 after Track IJK3's alarm prose pass (2026-10-01): Noel's
            // 07:17 and 07:18 rulings give the place phrase ONE length, so the
            // four alarms.point.*.terse keys leave (-4), and the terse WARNING
            // gets its own six frames instead, alarms.voltage.*_tx.terse and
            // *_rx.terse (+6). alarms.summary.item_last_known leaves (-1) for
            // alarms.summary.last_known and last_known_no_value (+2), because a
            // last-known alarm is no longer counted active and a meter lost
            // outright has no value to quote; alarms.summary.not_ready_one
            // (+1) is the singular of the new not-ready sentence; and
            // alarms.point.meter (+1) names a meter we have not met. Net +5.
            // Twenty-eight reworded keys were re-frozen with the gate's
            // printed fingerprints, not classified (#629 stands).
            //
            // 3,070 with alarms.meter.still_active_above and _below (Track
            // IJK4, 2026-10-01, Astra's round-two blocker 3): the frame for a
            // re-read level warning whose current reading is inside the clear
            // margin, where "at or above the line" would be false of the
            // number stated. Frozen with the gate's printed lines, not
            // classified (#629 stands).
            //
            // 3,072 with alarms.meter.still_active_above_no_band and
            // _below_no_band (Track IJK5, 2026-10-01, Astra's Track IJK4
            // review, blocker 1): the same frame for an alarm with no clear
            // margin the meter can represent, which clears only strictly past
            // the line, so "at or below" would promise a clearance the monitor
            // never grants. Frozen with the gate's printed lines, not
            // classified (#629 stands).
            //
            // Then 2,831 when integration merged into Track N (#638): the
            // three keys the connect-time ownership question brought with it
            // -- connect.ownership.reason, connect.ownership.silencing, and
            // settings.silenced.ownership, the label the suppression store
            // reads back. Frozen as DRAFTS for the same reason. The
            // arithmetic, because the merge got it wrong once: merge base
            // 2,757 + Track N's 3 + integration's 71. Only one of the three
            // conflicted, so resolving the conflict alone undercounts by two.
            // Whoever merges Track I on top of this adds the same 3.
            // 3,075 when Track N merged into integration (2026-10-01): the three
            // ownership keys named in the paragraph above, on top of Track IJK's
            // 3,072. Base 2,828 + IJK's 244 + Track N's 3. **Confirmed by running
            // this test on the merged tree, not by the arithmetic alone** — the
            // arithmetic was wrong once today, when resolving the single
            // CONFLICTING key was mistaken for counting the merge, and two keys
            // that merged cleanly went uncounted.
            //
            // 3,131 at the Sprint 48 merge (2026-10-05): all three tracks
            // landed, each having recorded the count it would have produced
            // alone. 3,075 + 17 - 1 + 39 + 1. Each track's own note is kept
            // below rather than collapsed, because each says WHICH strings it
            // added and why they were frozen.
            //
            // NOEL RULED 2026-10-05 THAT THESE GET CLASSIFIED RATHER THAN
            // FROZEN — "I'd classify teh keys" — so this number is now a debt
            // with a decision behind it, not a standing state. The ruling and
            // the measured size of the backlog (3,091 before this sprint,
            // across eight lexicon files, with facts.json the only one ever
            // classified) are in #151.
            //
            // Track A (#151, 2026-10-05): seventeen new
            // message-key sentences — what the key said when it sent, stopped,
            // was cut short, ran long, found nothing for the mode, or could not
            // key the radio, plus the editor's payload-kind words — and one key
            // deleted (needs_key_label_and_text, replaced by _payload). Frozen
            // as DRAFTS by the gate's own printed lines, not classified, for
            // the same reason as L6 through L11: the wording is Noel's to rule
            // and the classification is a #617 speech decision this track does
            // not take. Six reworded CW-to-Messages entries re-frozen under the
            // #629 exemption. 3,075 + 17 - 1. Confirmed by running this test.
            //
            // Track B (#307, 2026-10-05): the thirty-nine
            // strings of the system-wide keys — thirty-seven
            // settings.systemwide_keys.* for the dialog and its four-layer
            // conflict report, leader.systemwide.layer_needs_window for a layer
            // asked for from another program, and
            // audio.ptt.systemwide_watchdog_unkeyed for the fail-safe ending a
            // held transmit on its own. Frozen with the gate's printed lines,
            // not classified, for the reason every track above gives: the
            // classification is a #617 speech decision and this track's brief
            // did not carry it. The watchdog sentence is the one that most
            // wants classifying — a safety outcome the operator has no other
            // way of learning — and it is named in the track report for exactly
            // that reason.
            //
            // Track C: one key, leader.explorer.tier.digit,
            // the explorer's label for the JJ key's fifth tier. Frozen in the
            // manifest beside its six sibling tier labels rather than
            // classified alone, because the only classified surface so far is
            // facts.* and this test says so below; the seven tier labels want
            // classifying together, under #629, as the window text they are.
            //
            // Sprint 48 Track F: fourteen keys for the noise layer
            // (audio.noise_layer.*) — the layer's name, its entry ladder,
            // closed, the two restore sentences, the switches-only hint and
            // the eight switch names — frozen in the manifest rather than
            // classified, for the reason Track C gave for its tier label:
            // the only classified surface is facts.*. Two existing hints
            // (audio.noise.capture.turn_spectral_on, spectral_is_off_hint)
            // were reworded and re-frozen, not added. +14.
            //
            // THAT FREEZE IS AGAINST THE RULING ABOVE, and so is Track D's
            // ten (logging.radio_pane.*, settings.atu.memories_cleared,
            // settings.memory.*). Both tracks gave the every-track-so-far
            // precedent as their reason; the ruling names that precedent and
            // overrules it. D's brief never cited #151 and had no route to
            // the ruling; F's cited it, where it sits deep inside an entry
            // about a different subject. The twenty-four are a known debt
            // with a decision already against them, to be classified key by
            // key — never batch-defaulted, which is the expensive mistake
            // #617 names — with the perishable sentences going to Noel,
            // because operator-facing prose is his.
            //
            // Sprint 48 Track E (2026-10-14) FOLLOWED THE RULING, froze
            // nothing, AND CLASSIFIED THE FIRST KEYS OUTSIDE facts.*. Noel's
            // 2026-10-05 ruling above — classify, do not freeze — is applied
            // from that track on: settings.cw.vox_did_not_key, the reason a
            // VOX voice send gives when the radio never keyed (#151's VOX
            // half), ships with a delivery contract (forgettable,
            // request-scoped, a warning receipt) and NOT a manifest line. The
            // classified set below is now ENUMERATED rather than
            // prefix-matched: every classified key is either on the facts
            // surface or named here, with the track that classified it. A key
            // that reaches this list has been looked at; a key that reaches
            // the manifest has been postponed. The wording itself is still
            // Noel's to review.
            //
            // Also that track: the system-wide keys' one master switch became
            // two (Item 4 of Track E, recommended under #689), so
            // settings.systemwide_keys.enabled and enabled_help are retired
            // from the lexicon AND the manifest (-2), and the four strings of
            // the two switches ship classified as window text (delivery null,
            // the facts surface's own classification for labels and help),
            // named below.
            //
            // Sprint 48 Track D (#591, #700, 2026-10-14): ten keys, frozen for
            // the same reason as every track above. Eight for the Memories and
            // ATU Memories dialogs whose mutators were never wired -
            // settings.memory.tone_mode_off / tone_mode_ctcss, offset_minus /
            // offset_simplex / offset_plus (combo labels), add_failed and
            // frequency_rejected (the two outcomes the dialog's own controls
            // cannot convey), and settings.atu.memories_cleared (the Clear
            // button changes nothing visible). Two for the logging layout's
            // radio pane, whose ten hooks were never assigned:
            // logging.radio_pane.frequency_set and tune_step, which until now
            // were literals in RadioPaneControl that nothing had ever spoken.
            // The spoken ones carry SpeechSubject keys (MemoryEdit, AtuMemories,
            // LoggingRadioPane) so supersession works; their shelf life is the
            // #617 decision this brief did not carry.
            //
            // SO THE MERGED NUMBER IS NO TRACK'S OWN. From the same base of
            // 3,131: F alone would have said 3,145, E alone 3,129, D alone
            // 3,141. The value below was recomputed by running this test on
            // the merged tree and pasting what it printed, and the assertion
            // was shown reachable by mutating it one higher and watching it go
            // red — not by adding the three deltas, which would be a
            // prediction wearing a measurement's clothes.
            //
            // 3,144 at the junkbox fold (2026-10-21), three fewer: Noel's Fold 6
            // ruling took the "on it" / "from it" tail off every profile
            // refusal piece, the three shipped legacy fragments
            // settings.guard.action.profile_load, profile_save and
            // profile_delete among them. Rewording a frozen key is exactly what
            // the manifest refuses, so they leave it and are classified below
            // beside their four transmit and microphone siblings, as the
            // fragments they are.
            //
            // One fewer at junkbox #693 (2026-10-25): leader.near_miss left
            // the manifest when Noel's ruled sentences replaced it, and is
            // classified below.
            int unclassified = 0;
            var classified = new List<string>();

            foreach (string partition in Lexicon.Partitions)
            {
                foreach (var pair in LexiconBaseline.FromShipped(partition))
                {
                    if (pair.Value.Classification == DeliveryClassification.Unclassified) unclassified++;
                    else classified.Add(pair.Key);
                }
            }

            var classifiedOutsideFacts = new[]
            {
                "audio.reference.armed", // Round 8: direct answer to the operator's arm request.
                // SmartLink connection tiers, Track A (2026-11-19): the refusals and the
                // one-time tier offer. Codex's words, approved by Noel 2026-11-20, except
                // the three tier_offer questions, which wait on the tiers' names (#1234).
                "connect.failure.smartlink_forward_only_no_ports",
                "connect.failure.smartlink_tier_no_ports",
                "connect.failure.smartlink_tier_punch_always",
                "connect.failure.smartlink_tier_upnp_only",
                "connect.tier_offer.punch",
                "connect.tier_offer.punch_always",
                "connect.tier_offer.title",
                "connect.tier_offer.upnp",
                "connect.smartlink.account.tier_1",
                "connect.smartlink.account.tier_2",
                "connect.smartlink.account.tier_3",
                "settings.network.tier_in_use",
                "settings.network.tier_no_account",
                // Junk box batch 30 (2026-11-25), #1065: manual forwarding on,
                // the external TCP port known and the UDP port not. DRAFT
                // facts for Codex to word; not approved copy.
                "settings.network.advertises_tcp_udp_unknown",
                "settings.network.router_rules_udp_unknown",
                "settings.radio.way_in.ports_udp_unknown",
                "settings.radio.way_in.set_udp_unknown",
                // Junk box batch 30 repair round 1: forwarding on and neither
                // external port known. DRAFT facts for Codex to word.
                "settings.network.forwarding_on_ports_unknown",
                "settings.network.router_rules_ports_unknown",
                "settings.radio.way_in.set_ports_unknown",
                // Junk box batch 30 repair round 2: the port boxes' words when
                // a number in them was supplied by the app. The _label_udp,
                // _name_shared and _name_udp keys are today's words moved out
                // of the layout; the rest are DRAFT facts for Codex to word.
                "settings.network.port_label_shared_suggested",
                "settings.network.port_label_shared_udp_suggested",
                "settings.network.port_label_tcp_only_suggested",
                "settings.network.port_label_udp",
                "settings.network.port_label_udp_suggested",
                "settings.network.port_name_shared",
                "settings.network.port_name_shared_suggested",
                "settings.network.port_name_shared_udp_suggested",
                "settings.network.port_name_tcp_only",
                "settings.network.port_name_tcp_only_suggested",
                "settings.network.port_name_udp",
                "settings.network.port_name_udp_suggested",
                "settings.network.port_help_suggested",
                "settings.network.port_help_udp_copied",
                // Junk box batch 35 repair rounds 2 and 3, #1065: the Network
                // tab's sentence when a current SmartLink list left the radio
                // out, and (round 3) when no list is current at all. Codex's
                // words, approved by Noel 2026-12-19 (J4).
                "settings.network.reachability.not_listed_now",
                "settings.network.reachability.no_current_list",
                // ...and the seven Network tab sentences Codex reworded for
                // batch 35, approved by Noel 2026-12-19 (J4), classified and
                // out of the legacy manifest.
                "settings.network.reachability.forward_not_seen",
                "settings.network.reachability.forward_seen",
                "settings.network.reachability.last_hole_punch_port",
                "settings.network.reachability.needs_hole_punch",
                "settings.network.reachability.no_hole_punch_needed",
                "settings.network.reachability.no_last_hole_punch",
                "settings.network.reachability.public_ports",
                // Junk box batch 36: the Audio tab's item for a saved alert or
                // meter device that is not connected, and what Audio Devices
                // opened from Settings says Settings still has to save. Codex's
                // words, approved by Noel 2026-12-20 (J5), as are the six below.
                "settings.audio.saved_device_missing",
                "audio.device.held_for_settings",
                // Repair 2: Audio Devices from Settings with nothing saved and nothing held.
                "settings.audio.picker_nothing_changed",
                // Repair 4: a device chosen in Settings, not saved, and unplugged before the list is filled again.
                "settings.audio.chosen_device_missing",
                // Repair 4, Settings following the connection: a rename that had
                // no radio to go to, and an address confirmation answered after
                // its radio changed.
                "settings.radio.name.not_sent_no_radio",
                "connect.network.radio_changed_report",
                "connect.network.radio_changed_speak",
                // Batch 36 words (#1355, J5): the two paths that were silent, a
                // name typed for another radio and a network test whose result
                // was withheld. New keys, classified from the start; Codex's
                // words, approved by Noel 2026-12-20.
                "settings.radio.name.not_sent_other_radio",
                "settings.network.test_result_not_shown",
                // Junk box batch 30, #276: the on-demand read closes with one
                // clause for the Routine things running. DRAFT, for Codex.
                "logging.running.routine_clause",
                "logging.running.routine_only",
                "logging.running.routine_clause_terse",
                "logging.running.routine_only_terse",
                // Junk box batch 30, #346: a step with no label of its own,
                // written in the starting labels' style. DRAFT, for Codex.
                "settings.tuning.step_label_hz",
                "settings.tuning.step_label_khz",
                "settings.tuning.step_label_mhz",
                // Junk box batch 30, #314: export and import one filter preset.
                // DRAFT, for Codex.
                "settings.filter_presets.export_button",
                "settings.filter_presets.export_name",
                "settings.filter_presets.export_help",
                "settings.filter_presets.import_button",
                "settings.filter_presets.import_name",
                "settings.filter_presets.import_help",
                "settings.filter_presets.file_filter",
                "settings.filter_presets.exported",
                "settings.filter_presets.export_failed",
                "settings.filter_presets.imported",
                "settings.filter_presets.import_unreadable",
                "settings.profile.choice_would_be_refused",
                // SmartLink connection tiers, Track B (2026-11-20): the names of the
                // SmartLink methods in the walk's move sentence, and the reason a
                // connect gives when the radio's audio and data never arrived.
                // Codex's words, approved by Noel 2026-11-20.
                "connect.walk.leg_smartlink_manual",
                "connect.walk.leg_smartlink_punch",
                "connect.walk.leg_smartlink_upnp",
                "connect.start.no_audio_or_data",
                // Track B repair 1: the connecting window's truthful phase lines.
                "connect.connecting.phase_proof_wait",
                "connect.connecting.phase_radio_answered",
                // SmartLink connection tiers, Codex's words approved by Noel 2026-11-20:
                // the still-waiting heartbeat and seven Settings sentences the tiers
                // made untrue were reworded and classified, leaving the legacy manifest;
                // the two new start reasons replace sentences hardcoded in the attempt walk.
                "connect.connecting.still_waiting_chatty",
                "connect.connecting.still_waiting_terse",
                "connect.start.attempt_cancelled",
                "connect.start.connection_unconfirmed",
                "settings.radio.mode.forward_only",
                "settings.radio.mode.upnp_allowed",
                "settings.radio.mode.hole_punch_allowed",
                "settings.radio.way_in.not_set",
                "settings.network.test_punched_declined",
                "settings.radio.check.punched_declined",
                "settings.profile.mode_automatic",
                // The Profiles window's delete question and receipt (#1557).
                "settings.profile.delete_title",
                "settings.profile.delete_body_with_kind",
                "settings.profile.deleted",
                // SmartLink connection tiers, Track C (2026-11-19): the network diagnostic's
                // three parts, its export and its refusals. Codex's words, approved by Noel
                // 2026-11-20.
                "settings.network.diag.capability_heading",
                "settings.network.diag.capability_not_run",
                "settings.network.diag.capability_timed_out",
                "settings.network.diag.capability_did_not_complete",
                "settings.network.diag.capability_tested_at",
                "settings.network.diag.capability_forwarded",
                "settings.network.diag.capability_upnp",
                "settings.network.diag.capability_punch",
                "settings.network.diag.capability_forwarding_on",
                "settings.network.diag.capability_forwarding_off",
                "settings.network.diag.capability_forwarding_unknown",
                "settings.network.diag.capability_scope",
                "settings.network.diag.summary_reachable_forwarded",
                "settings.network.diag.summary_reachable_upnp",
                "settings.network.diag.summary_possible_punch",
                "settings.network.diag.summary_not_reachable",
                "settings.network.diag.summary_unknown",
                "settings.network.diag.state_reachable",
                "settings.network.diag.state_not_reachable",
                "settings.network.diag.state_unknown",
                "settings.network.diag.state_yes",
                "settings.network.diag.state_no",
                "settings.network.diag.pairing_no_account",
                "settings.network.diag.pairing_not_signed_in",
                "settings.network.diag.policy_now_heading",
                "settings.network.diag.policy_no_account",
                "settings.network.diag.policy_account_chosen",
                "settings.network.diag.policy_account_not_chosen",
                "settings.network.diag.policy_choice",
                "settings.network.diag.policy_ports_unknown",
                "settings.network.diag.policy_advertised",
                "settings.network.diag.policy_advertised_at_last_connect",
                "settings.network.diag.policy_methods",
                "settings.network.diag.policy_punch_withheld",
                "settings.network.diag.policy_refused",
                "settings.network.diag.policy_smartlink_only",
                "settings.network.diag.policy_recorded_heading",
                "settings.network.diag.no_connect_recorded",
                "settings.network.diag.recorded_when",
                "settings.network.diag.recorded_account_chosen",
                "settings.network.diag.recorded_account_not_chosen",
                "settings.network.diag.recorded_choice",
                "settings.network.diag.recorded_forced_path",
                "settings.network.diag.recorded_advertised",
                "settings.network.diag.recorded_methods",
                "settings.network.diag.recorded_punch_withheld",
                "settings.network.diag.recorded_refused",
                "settings.network.diag.recorded_changed_since",
                "settings.network.diag.outcome_heading",
                "settings.network.diag.outcome_refused",
                "settings.network.diag.outcome_no_attempt",
                "settings.network.diag.outcome_attempt_ports",
                "settings.network.diag.outcome_attempt_punch",
                "settings.network.diag.outcome_first_udp",
                "settings.network.diag.outcome_used",
                "settings.network.diag.outcome_none_used",
                "settings.network.diag.outcome_handed_unconfirmed",
                "settings.network.diag.end_pending",
                "settings.network.diag.end_proven",
                "settings.network.diag.end_dialled",
                "settings.network.diag.end_dialled_opened",
                "settings.network.diag.end_dialled_not_opened",
                "settings.network.diag.end_no_handle",
                "settings.network.diag.end_null_handle",
                "settings.network.diag.end_connect_failed",
                "settings.network.diag.end_open_failed",
                "settings.network.diag.end_command_lost",
                "settings.network.diag.end_no_udp",
                "settings.network.diag.end_cancelled",
                "settings.network.diag.end_not_sent",
                "settings.network.diag.end_unknown",
                "settings.network.diag.choice_automatic",
                "settings.network.diag.choice_forward_only",
                "settings.network.diag.choice_hole_punch",
                "settings.network.diag.method_manual",
                "settings.network.diag.method_upnp",
                "settings.network.diag.method_punch",
                "settings.network.diag.method_then",
                "settings.network.diag.pair_forwarded",
                "settings.network.diag.pair_forwarded_none",
                "settings.network.diag.pair_upnp",
                "settings.network.diag.pair_upnp_none",
                "settings.network.diag.reason_punch_always",
                "settings.network.diag.reason_tier",
                "settings.network.diag.reason_tier_no_higher",
                "settings.network.diag.reason_no_ports",
                "settings.network.diag.export_title",
                "settings.network.diag.export_radio",
                "settings.network.diag.export_written",
                "settings.network.diag.export_attempt_detail",
                "settings.network.diag.test_no_radio",
                // Track C: the two replacement status overlays (approved 2026-11-20).
                "connect.session_overlay.radio_site_no_punch",
                "connect.session_overlay.radio_site_upnp_unreachable",
                "settings.cw.vox_did_not_key",                        // Sprint 48 Track E, #151
                "settings.systemwide_keys.leader_enabled",            // Sprint 48 Track E, #307 Item 4
                "settings.systemwide_keys.leader_enabled_help",
                "settings.systemwide_keys.transmit_enabled",
                "settings.systemwide_keys.transmit_enabled_help",
                "settings.keys.editor.systemwide_route",             // Sprint 48 Track E, #307 Item 6
                "settings.systemwide_keys.reset_help",               // Sprint 48 Track E, #307 Item 6
                "settings.systemwide_keys.left_at_start",            // Junk box batch 38, #1578: placeholders for Codex to word
                "settings.systemwide_keys.left_at_start_where",
                "settings.systemwide_keys.role_label_left",         // Junk box batch 39, #1598: placeholders for Codex to word
                "settings.systemwide_keys.saved_some_left",
                "settings.systemwide_keys.save_failed_some_left",
                "settings.systemwide_keys.row_switched_off",         // Junk box batch 40, #1618: placeholder for Codex to word
                "settings.slice.release_while_transmitting",         // Junk box batch 38, #1431: a placeholder too
                "settings.slice.could_not_create",                   // Junk box batch 40, #1617: a placeholder too

                // #726, the capability gate, 2026-10-17. Classified rather
                // than frozen because they were written here, not inherited
                // from a branch older than the store.
                //
                // delivery: null - TextOnly - is an affirmative judgement, not
                // the easy answer. Each of these is spoken ONLY in answer to a
                // press: the three refusals when the operator presses R, S or
                // Ctrl+N on a radio that cannot run them, and the two closing
                // sentences as part of the H list they asked for. The
                // application never says any of them on its own account, so
                // none has a shelf life.
                //
                // Their three older siblings - audio.nr.neural_unsupported,
                // .spectral_unsupported and .filter_unsupported, the hardware
                // half of the same refusals - are legacy bare strings still in
                // the manifest. WHEN THE PASS REACHES THOSE, DECIDE ALL SIX
                // TOGETHER: splitting one family's classification across two
                // judgements is how a surface ends up half-presentable.
                "audio.nr.neural_unsubscribed",
                "audio.nr.spectral_unsubscribed",
                "audio.nr.filter_unsubscribed",
                "audio.noise_layer.gated_keys_unavailable",
                "audio.noise_layer.gated_keys_unsubscribed",

                // #726 item 6, the same day: the textual markers that replaced
                // a collapsed checkbox and a stand-in menu item. These two are
                // LABELS rather than announcements - they are the control's own
                // name, read when focus lands on it - so delivery: null is the
                // plainest case of TextOnly in this group.
                "audio.nr.marker_needs_subscription",
                "audio.nr.marker_not_on_this_radio",

                // The connect-time ownership question's reason, classified
                // 2026-10-18 when Noel reviewed its wording. It had been
                // FROZEN AS A DRAFT since the Track N merge precisely because
                // the review had not happened, and the call site said so in a
                // comment. The review is what makes it classifiable: the
                // migration manifest's own header says a key "cannot be edited
                // and left unclassified", so rewording it and re-fingerprinting
                // it in place was not an option.
                //
                // delivery: null - TextOnly - because this is the dialog's BODY
                // PROSE, read when focus lands in it, and the application never
                // says it on its own account. A sentence this long having a
                // shelf life would mean it could be shortened or dropped by the
                // verbosity machinery, which for a consent question is the one
                // thing that must not happen.
                //
                // Its two siblings from the same merge - connect.ownership.silencing
                // and settings.silenced.ownership - ARE STILL FROZEN. That is
                // deliberate and not an oversight: only the reason text was
                // reviewed. WHEN THE PASS REACHES THEM, DECIDE BOTH WITH THIS
                // ONE IN VIEW, for the reason the audio.nr family's note gives
                // two blocks above.
                "connect.ownership.reason",

                // Junkbox #778, 2026-10-19: the value layers' answer to a key
                // that has nowhere to go and is no near miss, now that such a
                // key stays in the layer instead of leaving it. Classified
                // rather than frozen because it was written here (Noel's
                // 2026-10-05 ruling; #720). delivery: null - TextOnly - on the
                // #726 reasoning two blocks above: it is spoken ONLY in answer
                // to a press, through the engine's own refusal path where #528
                // already decides whether words or the tone are heard, and the
                // application never says it on its own account. Its sibling
                // audio.value_layer.near_miss is legacy and still frozen; WHEN
                // THE PASS REACHES IT, DECIDE BOTH TOGETHER. The wording was
                // RULED by Noel 2026-10-19 14:33 (#778 queue question 2).
                "audio.value_layer.unknown_key",
                // Same track, same reasoning: the line for a bare digit, which
                // a value layer refuses because forwarded it would start
                // frequency entry. RULED by Noel 14:33-14:34 ("just say
                // selected number").
                "audio.value_layer.typed_number",
                "audio.value_layer.no_number_here",
                "audio.value_layer.number_range",
                // Junkbox #693, 2026-10-25: the JJ key layer's near miss, now
                // Noel's ruled ladder (2026-10-06, written into #695's body)
                // with the {pressed} placeholder it never had. Classified, not
                // re-frozen, because rewording a frozen key is what the
                // manifest refuses (#720). delivery: null - TextOnly - on the
                // #726 reasoning: spoken ONLY in answer to the press that
                // missed, through the leader's refusal path where
                // RefusalVoice decides whether words or the tone are heard.
                // Its sibling leader.unknown_key is legacy and still frozen;
                // WHEN THE PASS REACHES IT, DECIDE IT WITH THIS ONE IN VIEW.
                "leader.near_miss",
                // Junkbox #717, 2026-10-25: Manage Messages' empty-state row
                // and the list's help text, which names Tab and Escape.
                // Classified rather than frozen because they were written
                // here (#720). delivery: null - TextOnly - because both are
                // the control's own text, read when focus lands on the list
                // (the #726 item 6 reasoning for labels); the application
                // never says either on its own account. DRAFTS awaiting Noel.
                "settings.cw_message.list_empty",
                "settings.cw_message.list_help",
                // Junk box #691 items 1 and 7 (2026-11-11, batch 6). Rewording
                // a frozen key takes it off the manifest, so both are
                // classified here (as #944 did). delivery: null - TextOnly -
                // for both, because neither is a standalone message. The
                // not-in-list title is the advisory window's title: it IS
                // spoken, on arrival, as a dialog's is by default (AdvisoryDialog
                // keeps SpeaksOwnTitle, so JJFlexDialog's Loaded handler says
                // the Title under SpeechSubject.DialogArrival), but as the
                // window's own name, which is interface identity, not a fact
                // the application reports. The unanswered-check line is Radio
                // Setup's step 2 status text, read where it stands; it is set
                // as the text and not spoken by the application. The status
                // line is Noel's own sentence (2026-10-02); the title follows
                // his example of the shape, and Codex's words round of
                // 2026-11-11 kept it as it is.
                "connect.smartlink.not_in_list_title",
                "settings.radio.register.check_unanswered",
                // Junk box 2026-11-09, second batch: the Fix tool's transmitter
                // check at tune power 0, its answer and its finding's two
                // halves. Page text, never spoken on the application's own
                // account, so delivery null. DRAFTS awaiting Noel.
                "settings.transmit_check.zero_tune_power",
                "settings.transmit_check.zero_tune_power_finding",
                "settings.transmit_check.zero_tune_power_remedy",
                // Same batch: the active filter preset as the Status window
                // shows it, off the verbosity dial (#983). Window text, so
                // delivery null. DRAFT awaiting Noel.
                "settings.filter.preset_displayed",
                // Junkbox #705, 2026-10-25: the Hotkey Editor's reason for a
                // key that can never be assigned (Enter, and Tab or Escape
                // with a modifier). A FRAGMENT that settings.keys.editor.key_reserved
                // wraps, never spoken alone, so TextOnly (the #777
                // reasoning). DRAFT awaiting Noel.
                "settings.keys.editor.navigation_key_reserved",
                "settings.keys.editor.description",
                // Junkbox #753, 2026-10-25: the Home Mode field's spoken
                // label. A LABEL, read when focus lands on the field, so
                // delivery: null - TextOnly (the #726 item 6 reasoning). Its
                // siblings settings.home.field_label_* are legacy and still
                // frozen; WHEN THE PASS REACHES THEM, DECIDE THEM WITH THIS ONE.
                "settings.home.field_label_mode",
                // #778b, same reasoning: the fine-step sentence the engine
                // appends to the digit line where Shift with the arrows really
                // is the fine step. Noel asked for one at 14:33; this wording
                // is a DRAFT awaiting him.
                "audio.value_layer.fine_step",
                // #778b, same reasoning: the three very short sentences for push
                // to talk, the transmit lock and a bracket key pressed while a
                // layer is open where nothing would act on them. Spoken only in
                // answer to that press, and only at Chatty (Noel, 2026-10-19
                // 20:55; below Chatty the refusal tone alone). DRAFTS awaiting Noel.
                "audio.value_layer.ptt_not_here",
                "audio.value_layer.lock_not_here",
                // Junkbox #263, 2026-11-07: the mode cycle setting's section
                // of the Notifications tab, and the two sentences Alt+M says
                // when the cycle is empty or holds only the slice's own mode.
                // Window text, or spoken only in answer to a press, so
                // delivery null. Every one a DRAFT awaiting Noel.
                "settings.mode_cycle.header",
                "settings.mode_cycle.intro",
                "settings.mode_cycle.menu_note_all",
                "settings.mode_cycle.menu_note_except",
                "settings.mode_cycle.menu_note_except_many",
                "settings.mode_cycle.list_name",
                "settings.mode_cycle.list_help",
                "settings.mode_cycle.include",
                "settings.mode_cycle.move_up",
                "settings.mode_cycle.move_up_name",
                "settings.mode_cycle.move_down",
                "settings.mode_cycle.move_down_name",
                "settings.mode_cycle.row_in",
                "settings.mode_cycle.row_in_unavailable",
                "settings.mode_cycle.row_out_unavailable",
                "settings.mode_cycle.none_on_radio_press",
                "settings.mode_cycle.row_out",
                "settings.mode_cycle.moved",
                "settings.mode_cycle.empty_press",
                "settings.mode_cycle.only_one_press",
                "settings.mode_cycle.menu_note_radio_all",
                "settings.mode_cycle.menu_note_radio_except",
                "settings.mode_cycle.menu_note_radio_except_many",
                "settings.mode_cycle.only_one_on_radio_press",
                "settings.pressed_keys.check",
                // Junkbox #124, 2026-11-07: the meter picker's category combo,
                // its entries and the category names. Window text, so delivery
                // null. Every one a DRAFT awaiting Noel.
                "settings.meter_category.label",
                "settings.meter_category.combo_name",
                "settings.meter_category.help",
                "settings.meter_category.every",
                "settings.meter_category.every_one",
                "settings.meter_category.item",
                "settings.meter_category.item_one",
                "settings.meter_category.source_display",
                "settings.meter_category.transmit",
                "settings.meter_category.receive",
                "settings.meter_category.power_and_swr",
                "settings.meter_category.temperature_and_voltage",
                "settings.meter_category.amplifier",
                "settings.meter_category.audio",
                "settings.meter_category.other",

                // Junk box #944 (2026-11-07, third batch): the spoken
                // transcript has one name everywhere (Noel, 2026-11-07
                // 05:58). Rewording a frozen key takes it off the manifest,
                // so both are classified here. delivery: null - TextOnly -
                // because each is spoken only in answer to the operator's own
                // tick of the Diagnostics checkbox. DRAFT PROSE.
                "settings.diagnostics.transcript_on",
                "settings.diagnostics.transcript_off",

                // Junk box #946 (2026-11-07, third batch): the meter slot
                // combo's accessible name says the count as "in use" so a
                // reader cannot hear it as a list position. A control name,
                // read only when the operator lands on the combo: TextOnly.
                // DRAFT PROSE.
                "audio.meters.panel.slot_combo_name",

                // Junk box #942 and #994 (2026-11-07, third batch): how an
                // announcement says a mode a synthesizer mangles (J41), the
                // station check's mode words moved from code unchanged, and
                // the refusal a direct mode key gives for a mode the radio
                // does not list. Fragments, or a sentence spoken only in
                // answer to the operator's own press: TextOnly. DRAFT PROSE
                // except Digital USB and Digital LSB, Noel's ruling of
                // 2026-11-09 (it replaced his option (c), Digital upper and lower).
                "settings.mode.spoken.digu",
                "settings.mode.spoken.digl",
                "settings.mode.spoken.sam",
                "settings.mode.spoken.dfm",
                "settings.mode.spoken.nfm",
                "settings.mode.words.usb",
                "settings.mode.words.lsb",
                "settings.mode.words.digu",
                "settings.mode.words.digl",
                "settings.mode.not_on_radio",

                // Junk box #477 (2026-11-07, third batch): the actions the
                // change-nothing hold refuses in the TX Controls window and
                // Import Profiles. Fragments of settings.guard.refused, so
                // TextOnly (the #777 reasoning). DRAFT PROSE.
                "settings.guard.action.tx_controls",
                "settings.guard.action.profile_import",

                // Junk box #941 (2026-11-07, third batch): the tracking notch
                // list's accessible name, with its count. A control name:
                // TextOnly. DRAFT PROSE.
                "settings.tnf.list_name_none",
                "settings.tnf.list_name_count",

                // Junk box #181 (2026-11-07, third batch): the crash reports
                // waiting for an answer, the dump-removed marker, the spoken
                // transcript's label in a bundle, and what a crash that ends
                // the app says. Control names, row text, file text and
                // sentences said only in answer to the operator or at the
                // crash itself: TextOnly. DRAFT PROSE.
                "logging.crash.pending_list_none",
                "logging.crash.pending_list_count",
                "logging.crash.row_with_dump",
                "logging.crash.row_no_dump",
                "logging.crash.row_dump_removed",
                "logging.crash.dump_removed_note",
                "logging.crash.label_transcript",
                "logging.crash.dismissed_from_list",
                "logging.crash.saved_send_later",

                // Junk box #181 repair one (2026-11-08): what Measure now and
                // the Disk space note say about an older unanswered report,
                // one sentence per retention setting, and the two count
                // sentences reworded off the freeze list. Shown text, and
                // said only in answer to Measure now: TextOnly. DRAFT PROSE.
                "logging.crash.reports_tail_strip_dump",
                "logging.crash.reports_tail_delete",
                // Junk box #181 repair two (2026-11-08): the send question's
                // opening sentence for a report sent from the Diagnostics
                // list. Shown text: TextOnly. DRAFT PROSE.
                "logging.crash.prompt_intro_existing",
                "logging.crash.reports_unresolved_one",
                "logging.crash.reports_unresolved_many",
                "settings.diagnostics.disk_note_keep",
                "settings.diagnostics.disk_note_strip_dump",
                "settings.diagnostics.disk_note_delete",

                // Junk box #477 rulings (2026-11-08): profile import refused
                // over SmartLink. Said only in answer to the operator's
                // press: TextOnly. DRAFT PROSE.
                "settings.flexdb.import_only_lan",

                // Junk box 2026-11-08 (#709): the remote firmware warning,
                // replaced with Noel's approved text and classified. Shown in
                // the profile tab's status line as well as spoken: TextOnly.
                "settings.profile.remote_firmware_allowed_warning",
                // Junk box 2026-11-08 (#938): the capture-start sentence for the
                // JJ key chord names the chord as the way to stop, and a plain
                // one serves any other caller. DRAFT PROSE. Also the status line.
                "logging.capture.started_from_chord",
                "logging.capture.started_plain",
                // Junk box 2026-11-08 (#704): the system-wide push to talk
                // watchdog's two spoken outcomes, replacing the one shared
                // sentence (audio.ptt.systemwide_watchdog_unkeyed, retired) that
                // was false on both. release_not_honoured is Noel's ruled
                // sentence; held_too_long was worded by Codex 2026-11-11.
                "audio.ptt.systemwide_release_not_honoured",
                "audio.ptt.systemwide_held_too_long",
                // Junk box 2026-11-08 (#911): push to talk or the lock refused
                // while another station transmits on the radio. DRAFT PROSE.
                "audio.ptt.another_station_transmitting",
                // Junk box 2026-12-15, batch 34 repair round 1 (#1419): the radio
                // dropped our key itself while push to talk or the lock still
                // asked for it (the bench of 2026-12-16: the offset moved the
                // transmit frequency into the band). DRAFT PROSE.
                "audio.ptt.radio_ended_transmission",
                // Junk box 2026-12-15, batch 34 repair round 3 (#1419): our key
                // still down and the radio neither transmitted nor refused in
                // the watch's window (Noel's ruling of 2026-12-16 15:59). DRAFT
                // PROSE.
                "audio.ptt.not_reported_transmitting",
                // Junk box batch 34 lane A repair round 4: the status while a
                // key is asked for and not reported, and the lock taken from a
                // hold the radio never answered. DRAFT PROSE.
                "audio.ptt.status_hold_unconfirmed",
                "audio.ptt.status_locked_unconfirmed",
                "audio.ptt.locked_not_reported_transmitting",
                // Junk box #1452 (2026-12-17): the radio dropped its tune tone
                // and kept our transmitter keyed; said once, and by the tune
                // reminder while it lasts. DRAFT PROSE.
                "audio.tune.key_stranded",
                // Junk box #1452 repair round 6 (2026-12-18; J1): JJ Flexible
                // unkeyed a stranded key of ours by itself, or could not; said
                // once in place of the stranded warning. DRAFT PROSE.
                "audio.tune.key_stranded_unkeyed",
                "audio.tune.key_stranded_unkey_failed",
                // Junk box 2026-11-11, batch 7 (#210): the test tone started on
                // its own source in a session whose microphone could not be
                // opened, said once per connection. A local start, not proof
                // that audio reached the radio. Written here, so classified
                // (#720). delivery null like audio.ptt.systemwide_held_too_long
                // above: the call site decides its delivery (queued, Terse, its
                // own subject). Worded by Codex.
                "audio.mic.tone_without_microphone",
                // Junk box 2026-11-11, batch 7 (#595): the alarm journal line on
                // Settings, Diagnostics. Displayed status, never spoken by the
                // application: TextOnly. The rate forms fill the recording
                // sentences' {rate} slot. Worded by Codex.
                "settings.diagnostics.alarm_journal.no_radio",
                "settings.diagnostics.alarm_journal.unavailable",
                "settings.diagnostics.alarm_journal.nothing_armed",
                "settings.diagnostics.alarm_journal.recording",
                "settings.diagnostics.alarm_journal.recording_failing",
                "settings.diagnostics.alarm_journal.rate",
                "settings.diagnostics.alarm_journal.rate_not_yet",
                // Junk box 2026-11-09, third batch (#680, defect 2): the
                // receipt for "Ask Me at the Next Connect" under Profiles on
                // This Radio. Said only in answer to the operator's choice:
                // TextOnly. DRAFT PROSE.
                "settings.profile_guest.ask_next_connect",
                // Junk box 2026-11-09, fourth batch: radio setup protection.
                // Eight sentences that named the setting "Change nothing" were
                // reworded to Codex's family B, chosen by Noel, and classified.
                // Each is spoken or shown as the answer to one event: TextOnly.
                "settings.guard.connected",
                "settings.guard.firmware_blocked",
                "settings.guard.layout_save_blocked",
                "settings.guard.mic_stays",
                "settings.profile.describe_change_nothing",
                "settings.profile.rename_held",
                "settings.profile.saved_rem_on_held",
                "settings.restore_export.saved_no_walk",
                // Junk box 2026-11-09, fourth batch, repair two: Enter on a
                // radio list row whose account is only the one the radio was
                // last seen under (every saved list answered without it).
                // Said only in answer to Enter: TextOnly. DRAFT PROSE.
                "connect.selector.switching_to_last_seen_account",
                // Junk box batch 5 (2026-11-10), #1043 F3: a band jump or a
                // 60 m channel stop refused on a locked slice, or while the
                // radio is transmitting, names that cause. Said only in answer
                // to the operator's own press: TextOnly. Worded by Codex.
                "settings.tuning.refused_slice_locked",
                "settings.tuning.refused_transmitting",
                "settings.tuning.refused_key_down",
                // Junk box batch 5, #1043 F4: a choice under Profiles on This
                // Radio that could not be saved, said in place of its receipt.
                // Said only in answer to the operator's choice: TextOnly.
                // Worded by Codex.
                "settings.profile_guest.not_saved",
                // Junk box batch 5, #398: the radio picker's Network identity
                // card for a highlighted radio that is not connected. Card
                // text, read only when the operator reads the card: TextOnly.
                // Worded by Codex.
                "connect.identity.listed_not_connected",
                "connect.identity.not_listed",
                // Repair one: a listed radio whose numbers have not reached
                // the picker. TextOnly, worded by Codex.
                "connect.identity.listed_ports_not_arrived",
                // Repair two: a radio with no current SmartLink listing
                // confirmed, a verdict withheld rather than proof that nothing
                // was asked. TextOnly, worded by Codex.
                "connect.identity.not_asked",
                // Repair two: a radio last seen on SmartLink, in the past
                // tense. TextOnly, wording approved by Noel (J10).
                "connect.identity.last_listed",
                "connect.identity.last_listed_ports_not_arrived",
                // Junk box batch 9 (2026-11-11), #405 J6: a Radio Associations
                // row for a radio no saved account lists right now. Row text,
                // read only when the operator reads the list: TextOnly. The
                // second is a fragment of the first. Wording by Codex.
                "settings.associations.last_seen_under",
                "settings.associations.not_listed_now",
                // Junk box batch 9, #1043 F4 (J9): the "Ask Me at the Next
                // Connect" receipt while radio setup protection is on. Said
                // only in answer to the operator's choice: TextOnly. Wording by Codex.
                "settings.profile_guest.ask_after_protection",
                // Junk box batch 9, #346 part two (J3): the step list editor in
                // the list S opens. Labels, and sentences said only in answer
                // to the operator's own edit: TextOnly. Wording by Codex.
                "settings.tuning.steps_list_new_coarse",
                "settings.tuning.steps_list_new_fine",
                "settings.tuning.steps_list_add_coarse",
                "settings.tuning.steps_list_add_fine",
                "settings.tuning.steps_list_remove_coarse",
                "settings.tuning.steps_list_remove_fine",
                "settings.tuning.steps_list_starting_coarse",
                "settings.tuning.steps_list_starting_fine",
                "settings.tuning.steps_list_added",
                "settings.tuning.steps_list_removed",
                "settings.tuning.steps_list_removed_current",
                "settings.tuning.steps_list_not_in_list",
                "settings.tuning.steps_list_already",
                "settings.tuning.steps_list_not_a_step",
                "settings.tuning.steps_list_coarse_range",
                "settings.tuning.steps_list_fine_range",
                "settings.tuning.steps_list_last_stays",
                "settings.tuning.steps_list_starting_title",
                "settings.tuning.steps_list_starting_coarse_body",
                "settings.tuning.steps_list_starting_fine_body",
                "settings.tuning.steps_list_starting_question",
                "settings.tuning.steps_list_starting_coarse_back",
                "settings.tuning.steps_list_starting_fine_back",
                "settings.tuning.steps_list_not_kept",
                // Junk box batch 10 (#346): the question before a changed list
                // is dropped, and the Remove buttons naming the step. Wording by Codex.
                "settings.tuning.steps_list_drop_title",
                "settings.tuning.steps_list_drop_body",
                "settings.tuning.steps_list_drop_question",
                "settings.tuning.steps_list_drop_yes",
                "settings.tuning.steps_list_drop_no",
                "settings.tuning.steps_list_remove_coarse_named",
                "settings.tuning.steps_list_remove_fine_named",
                // Junk box batch 10 repair (#1088): a failed save of the overwrite
                // warning setting. Wording by Codex.
                "settings.commit.overwrite_warning_not_saved",
                // Junk box batch 10 (#1068): eight route sentences that were
                // still unclassified, reworded to the categories' spoken names,
                // and so classified as they were edited. Wording by Codex.
                "connect.ownership.silencing",
                "connect.presence.port_denied",
                "connect.smartlink.where_to_change",
                "connect.update.skipped_version",
                "leader.windows.last_theft_not_reclaimed",
                "settings.network.authority_denied",
                "settings.network.no_radio_configure_forwarding",
                "settings.silenced.reversible_help",
                // Junk box batch 10 words round (#1088): the Settings commit's
                // advisory title, its lead and the waiting lead, legacy plain
                // strings reworded by Codex and so classified as they were
                // edited. Shown in the advisory or said in answer to OK or
                // Apply: delivery null. Wording by Codex.
                "settings.commit.some_items_wait_title",
                "settings.commit.some_items_wait_lead",
                "settings.commit.waiting_lead",

                // Junk box batch 11 (2026-11-12). Wording by Codex.
                // The license changed in Settings with no radio and no operator
                // to save it for: said only in answer to OK or Apply, with the
                // other things that did not land. TextOnly, delivery null.
                "settings.commit.license_not_saved",
                // A tune press while the tuner latch is already set, so nothing
                // was sent: said only in answer to the press. TextOnly,
                // delivery null.
                "audio.tune.atu_already_tuning",

                // Junk box batch 12 (2026-11-12), wording by Codex. What a
                // tune press out of automatic type asked for: a plain tune
                // carrier, never "ATU tuning" (ruled by Noel 2026-11-12, J4).
                // Said only in answer to the press. TextOnly, delivery null.
                "audio.tune.tune_carrier_sent",

                // Junkbox #571 and #800, 2026-10-22: the hold on keying for
                // five seconds after a reflected-power cut, and the one note
                // that VOX was switched off for it. Classified rather than
                // frozen because they were written here (#720).
                // DRAFT PROSE (#571): awaiting Noel
                //
                // The refusal (and its singular last-second form) is
                // forgettable, request-scoped, receipt warning: it is spoken
                // ONLY in answer to a press that would have keyed, through
                // SpeechIntent.Urgent at Critical so it is heard at Off like
                // the cut sentence it repeats; the warning alarm tone is the
                // cut's own and sounds beside it. Forgettable because the
                // next press inside the window gets a fresh copy with the
                // seconds counted down, and a copy replayed later would claim
                // a hold that may have ended. Its shelf life against a later
                // LEGITIMATE transmission is carried at the call site, not
                // here: the same validity answer the cut sentence carries.
                "audio.ptt.cut_hold_refused",
                "audio.ptt.cut_hold_refused_last_second",
                // The reason clauses and "the antenna" are FRAGMENTS of that
                // sentence, never spoken alone: TextOnly, the only honest
                // classification for a fragment (the #777 reasoning).
                "audio.ptt.cut_hold_reason_share",
                "audio.ptt.cut_hold_reason_watts",
                // Repair round 1 (Astra B1): the reason when a transmit
                // check's cut arrives with no reading in hand. Same fragment
                // classification as its two siblings.
                "audio.ptt.cut_hold_reason_unknown",
                "audio.ptt.cut_hold_the_antenna",

                // Junkbox #777, 2026-10-19: a global-profile write (Save, or
                // Delete since round two) refused because the radio is
                // declared someone else's, or its ownership was never
                // answered; the verb comes from settings.guard.action.* the
                // way settings.guard.refused does it. Classified rather than
                // frozen (#720). delivery: null - TextOnly - on the #726
                // reasoning: each is spoken ONLY in answer to the operator's
                // own press (the menu's Save Station Setup to Radio, or the
                // Profiles dialog's Save or Delete), the application never
                // says either on its own account, and a refusal whose sentence
                // names the remedy must not be shortened by the verbosity
                // machinery. Their siblings settings.guard.layout_save_blocked
                // and .layout_save_roster_unknown are legacy and still frozen;
                // WHEN THE PASS REACHES THEM, DECIDE ALL FOUR TOGETHER. Both
                // wordings were APPROVED by Noel 2026-10-19 (#777 Q4, Q5).
                "settings.guard.profile_write_not_our_radio",
                "settings.guard.profile_write_ownership_unknown",
                // Round three, Noel's 2026-10-19 ruling that transmit and
                // microphone profiles are refused like global ones: the verb
                // and kind the two sentences above take as {action} for those
                // kinds. FRAGMENTS of a sentence, never spoken alone, so
                // TextOnly is the only honest classification. The two
                // sentences above were APPROVED the same day; these four
                // were APPROVED by Noel at the 2026-10-21 fold (Fold 6), with
                // the "on it" / "from it" tail removed.
                "settings.guard.action.tx_profile_create",
                "settings.guard.action.tx_profile_delete",
                "settings.guard.action.mic_profile_create",
                "settings.guard.action.mic_profile_delete",
                // The global fragments, shared with the change-nothing hold's
                // settings.guard.refused. Legacy and frozen until the same
                // fold, when Noel's Fold 6 ruling took the same tail off them
                // so every refusal reads alike ("load the profile", "save the
                // profile", "delete the profile"); a reworded key cannot stay
                // in the manifest, so they are classified here on the
                // reasoning of the four above: fragments, never spoken alone.
                "settings.guard.action.profile_load",
                "settings.guard.action.profile_save",
                "settings.guard.action.profile_delete",
                // Same track, round two (Codex B3): the honest receipt for a
                // save whose command did not go out within its bound, which
                // until then was announced as saved. Spoken only in answer to
                // the press that asked for the save; TextOnly on the same
                // reasoning; the existing receipts settings.profile.saved and
                // settings.station_layout.saved beside them are legacy and
                // still frozen - DECIDE EACH PAIR TOGETHER. APPROVED as
                // written by Noel at the 2026-10-21 fold (Fold 6).
                "settings.profile.save_not_sent",
                "settings.station_layout.save_not_sent",
                // Junkbox #759: the disconnect question's stop-asking box and
                // its F1 text. TextOnly: a control's own label and help, never
                // spoken on the application's own account. DRAFT PROSE.
                "settings.station_layout.disconnect_stop_asking_label",
                "settings.station_layout.disconnect_stop_asking_help",
                // #456: new listenback control labels, dialog body/status prose,
                // and fragments. TextOnly describes these persistent UI values;
                // the dialog echoes its status value through its existing speech
                // path. None is submitted as a standalone fact-delivery message.
                // Draft wording still awaits Noel; the legacy manifest is unchanged.
                "audio.iq.idle",
                "audio.iq.status_label",
                "audio.iq.rate_label",
                "audio.iq.rate_help",
                "audio.iq.separate_pan",
                "audio.iq.full_duplex",
                "audio.iq.antenna_label",
                "audio.iq.antenna_help",
                "audio.iq.antenna_unchanged",
                "audio.iq.diagnostic_start",
                "audio.iq.diagnostic_stop",
                "audio.iq.cancel_start",
                "audio.iq.preflight_button",
                "audio.iq.recovery_button",
                "audio.iq.one_scu",
                "audio.iq.preparing",
                "audio.iq.recording_diagnostic",
                "audio.iq.stop_other",
                "audio.iq.finishing",
                "audio.iq.failed",
                "audio.iq.corrupt",
                "audio.iq.diagnostic_result",
                "audio.iq.unknown",
                "audio.iq.state.clean",
                "audio.iq.state.incomplete",
                "audio.iq.state.corrupt",
                "audio.iq.preflight_running",
                "audio.iq.preflight_clean",
                "audio.iq.preflight_loss",
                "audio.iq.recovery_title",
                "audio.iq.recovery_offer",
                "audio.iq.saved_setting",
                "audio.iq.creation_uncertain",
                "audio.iq.restore_now",
                "audio.iq.restored",
                "audio.iq.recovery_pending",
                "audio.iq.no_recovery",
                "audio.iq.reason.cancelled",
                "audio.iq.reason.unexpected",
                "audio.iq.reason.no-radio",
                "audio.iq.reason.connection-ended",
                "audio.iq.reason.radio-busy",
                "audio.iq.reason.take-already-running",
                "audio.iq.reason.recovery-pending",
                "audio.iq.reason.one-scu-not-confirmed",
                "audio.iq.reason.no-transverter-port",
                "audio.iq.reason.smartlink-iq-unavailable",
                "audio.iq.reason.ssb-only",
                "audio.iq.reason.unsupported-rate",
                "audio.iq.reason.no-free-slice",
                "audio.iq.reason.antenna-change-requires-separate-pan",
                "audio.iq.reason.no-free-iq-channel",
                "audio.iq.reason.pan-iq-in-use",
                "audio.iq.reason.no-transmit-pan",
                "audio.iq.reason.arrangement-refused",
                "audio.iq.reason.listening-pan-not-created",
                "audio.iq.reason.no-other-transverter-input",
                "audio.iq.reason.receive-antenna-unavailable",
                "audio.iq.reason.no-stream-status-within-five-seconds",
                "audio.iq.reason.no-active-stream-at-confirmed-rate",
                "audio.iq.reason.classifier-not-ready",
                "audio.iq.reason.repeating-pattern",
                "audio.iq.reason.constant",
                "audio.iq.reason.non-finite-payload",
                "audio.iq.reason.rate-request-refused",
                "audio.iq.reason.unexpected-payload-endian",
                "audio.iq.reason.stream-state-or-rate-changed",
                "audio.iq.reason.change-nothing",
                "audio.iq.reason.preflight-required",
                "audio.iq.reason.dummy-load-active",
                "audio.iq.setting.full-duplex",
                "audio.iq.setting.slice-mute",
                "audio.iq.setting.ears-antenna",
                "audio.iq.setting.ears-rf-gain",
                "audio.iq.setting.ears-frequency",
                "audio.iq.setting.ears-mode",
                "audio.iq.setting.ears-pan-center",
                "audio.iq.setting.tx-antenna",
                "audio.iq.setting.rf-power",
                "audio.iq.setting.monitor",
                "audio.iq.setting.xvtr-drive",
                "audio.iq.setting.created-pan",
                "audio.iq.setting.created-slice",
                "audio.iq.setting.created-stream",
                "audio.iq.setting.pan-iq-channel",
                "audio.iq.listen_method",
                "audio.iq.listen_method_help",
                "audio.iq.detune_plus",
                "audio.iq.detune_minus",
                "audio.iq.keyed_line",
                "audio.iq.recording_offair",
                "audio.iq.take_result",
                // #456 Round 12: short spoken take result and post-playback comparison.
                "audio.iq.take_summary_short",
                "audio.iq.take_summary_gaps",
                "audio.iq.startup_signature",
                "audio.iq.adding_listener",
                "audio.iq.removing_listener",
                "audio.check.loopback_adding_ears",
                "audio.check.loopback_removing_ears",
                "audio.iq.never_keyed",
                "audio.iq.playing",
                "audio.iq.playing_incomplete",
                "audio.iq.playing_detuned",
                "audio.iq.no_take",
                "audio.iq.reason.keying-refused",
                "audio.iq.reason.unsupported-render",
                "audio.iq.rate24",
                "audio.iq.rate48",
                "audio.iq.rate96",
                "audio.iq.play_sent",
                "audio.iq.compare_previous",
                // Round 11 hear-yourself comparison and copyable measurements.
                "audio.iq.auto_compare",
                "audio.iq.auto_unavailable",
                "audio.iq.auto_result_intro",
                // #456 Round 13: the 0.5 dB audible-change comparison sentences.
                "audio.iq.same_level_tone",
                "audio.iq.level_changed_tone_same",
                "audio.iq.level_same_tone_changed",
                "audio.iq.level_and_tone_changed",
                "audio.iq.all_measures_same",
                "audio.iq.reference_same_level_tone",
                "audio.iq.reference_level_changed_tone_same",
                "audio.iq.reference_level_same_tone_changed",
                "audio.iq.reference_level_and_tone_changed",
                "audio.iq.reference_all_measures_same",
                "audio.iq.punch_same",
                "audio.iq.punch_changed",
                "audio.iq.stopband_same",
                "audio.iq.stopband_changed",
                "audio.iq.rose",
                "audio.iq.fell",
                "audio.iq.statistics_label",
                "audio.iq.statistics_help",
                "audio.iq.statistics_empty",
                "audio.iq.aligned",
                "audio.iq.not_aligned",
                "audio.iq.sent_unavailable",
                "audio.iq.tone_identified",
                "audio.iq.tone_not_identified",
                "audio.iq.playing_sent",
                "audio.iq.louder",
                "audio.iq.quieter",
                "audio.iq.brighter",
                "audio.iq.darker",
                "audio.iq.stronger",
                "audio.iq.weaker",
                "audio.iq.more_compressed",
                "audio.iq.more_peaky",
                "audio.iq.need_two",
                "audio.iq.previous_comparison",
                "audio.iq.unlike_or_unaligned",
                "audio.iq.reason.sent-checksum",
                "audio.iq.reason.arrangement-not-confirmed",
                "audio.iq.reason.tx-antenna-setup-unconfirmed",
                "audio.iq.reason.rf-power-setup-unconfirmed",
                "audio.iq.reason.monitor-setup-unconfirmed",
                "audio.iq.reason.slice-mute-setup-unconfirmed",
                "audio.iq.reason.full-duplex-setup-unconfirmed",
                "audio.iq.reason.xvtr-drive-setup-unconfirmed",
                "audio.iq.reason.arrangement-connection-ended",
                "settings.guard.action.iq_take",
                "audio.iq.reason.command-queue-stalled",
                "audio.iq.unreadable_offer",
                "audio.iq.unreadable_acknowledge",
                "audio.iq.unreadable_archived",
                "audio.iq.reason.listening-state-not-confirmed",
                "audio.iq.recovery_state_unknown",
                "audio.iq.ack.title",
                "audio.iq.ack.offer",
                "audio.iq.ack.clear",
                "audio.iq.ack.cleared",
                "audio.iq.ack.changed",
                "audio.iq.ack.creation_unknown",
                "audio.iq.ack.slice",
                "audio.iq.ack.pan",
                "audio.iq.ack.stream",
                "audio.iq.ack.radio",
                "audio.iq.ack.created",
                "audio.iq.ack.setting",
                "audio.iq.ack.not_recorded",
                "audio.iq.ack.listener_request",
                "audio.iq.ack.antenna_unchanged",
                "audio.iq.heading",
                "audio.iq.no_transmission",
                "audio.iq.ack.present",
                "audio.iq.ack.absent",
                "audio.iq.review_absent",
                "audio.iq.review_present",
                "audio.iq.review_unknown",
                "settings.guard.action.full_duplex",
                "audio.full_duplex.label",
                "audio.full_duplex.command",
                "audio.full_duplex.on",
                "audio.full_duplex.off",
                "audio.full_duplex.not_reported",
                "audio.full_duplex.help",
                "audio.full_duplex.blocked",
                "audio.full_duplex.pending",
                "audio.full_duplex.setting",
                "audio.check.loopback_setup_unconfirmed",
                "audio.check.loopback_no_other_port",
                "audio.check.loopback_restore_unconfirmed",
                "audio.iq.reason.listener-command-refused",
                "audio.iq.reason.listener-command-timeout",
                "audio.iq.reason.full-duplex-refused",
                "audio.full_duplex.disagreed_on",
                "audio.full_duplex.disagreed_off",
                "audio.full_duplex.refused",
                "audio.full_duplex.unconfirmed",

                // #456 Round 8/9: playback fact/limiter, optional local capacity,
                // reply failure, purpose wording, and #787 slice control labels.
                "audio.take.fixed_gain",
                "audio.take.limiter_engaged",
                "audio.iq.stop_slice_record",
                "audio.iq.stop_slice_play",
                "audio.iq.capacity_optional",
                "audio.iq.reason.no-stream-create-reply",
                "audio.iq.reason.stream-create-refused",
                "audio.iq.reason.smartlink-no-iq",
                "audio.iq.listener_added",
                "audio.iq.offair_removing_listener",
                "audio.check.loopback_ears_added",

                // #456 Round 10: off-air live monitoring and the two comparison methods.
                "audio.iq.hear_during_take",
                "audio.iq.setting.ears-mute",
                "audio.iq.compared_aligned",
                "audio.iq.compared_average",

                // #456 Round 14 (#794's header-and-gate half): the three source
                // words, the one-sentence refusal that asks for another take of
                // the same kind, and the setup changes named in front of the
                // numbers (transmit filter, RF power, mic profile, mic input,
                // computer microphone). All DRAFT PROSE awaiting Noel. TextOnly
                // because the dialog speaks them through its existing status
                // path, which already carries the comparison's own subject.
                "audio.iq.source_tone",
                "audio.iq.source_voice",
                "audio.iq.source_reference",
                "audio.iq.unlike_source",
                "audio.iq.setup_filter",
                "audio.iq.setup_power",
                "audio.iq.setup_profile",
                "audio.iq.setup_mic_input",
                "audio.iq.setup_pc_microphone",
                "audio.iq.no_mic_profile",
                // Round 14 bench (Noel, 2026-10-22 07:10): the automatic comparison
                // stays inside this session, and a manual one reaching an older take
                // says which session it came from. DRAFT PROSE, TextOnly as above.
                "audio.iq.first_of_session",
                "audio.iq.earlier_session",
                "audio.iq.when_today",
                "audio.iq.when_yesterday",
                "audio.iq.when_date",

                // #787 Tape Deck track 2: the ONE slice recorder surface's
                // sentences, spoken by every door (Home, the Slice menu, the
                // JJ key, the Workshop's buttons, the Audio Check). All DRAFT
                // PROSE awaiting Noel. TextOnly because each is spoken through
                // RecorderControls.Speak under SpeechSubject.SliceRecorder.
                "audio.recorder.recording",
                "audio.recorder.recording_loopback",
                "audio.recorder.recording_stopped",
                "audio.recorder.already_recording",
                "audio.recorder.playing",
                "audio.recorder.playing_stopped",
                "audio.recorder.play_stopped_by_transmit",
                "audio.recorder.nothing_to_play",
                "audio.recorder.no_slice",
                "audio.recorder.not_your_slice",
                "audio.recorder.record_unconfirmed",
                "audio.recorder.record_stop_unconfirmed",
                "audio.recorder.play_unconfirmed",
                "audio.recorder.play_stop_unconfirmed",
                "audio.recorder.nearly_full",
                // Home's recorder controls and the Slice menu's Recorder rows.
                "audio.recorder.record_button",
                "audio.recorder.stop_record_button",
                "audio.recorder.play_button",
                "audio.recorder.stop_play_button",
                "audio.fields.recorder_slice",
                "audio.fields.recorder_slice_option",
                "audio.fields.recorder_help",
                // The computer recorder's controls (record to file, play
                // from computer) and the stub's refusals until Tape Deck
                // track 3's engine is installed.
                "audio.recorder.failed",
                "audio.recorder.computer_record_unavailable",
                "audio.recorder.computer_play_unavailable",
                "audio.recorder.computer_play_refused_transmitting",
                // The check's power choices, and the refusal on a radio that
                // cannot check at zero (DRAFT, #859).
                "audio.check.power.dummy_load",
                "audio.check.power.low_power",
                "audio.check.power.refused_zero",
                // The low power level reads as a ceiling, and says when it changes nothing (#567):
                // the label is Codex's, the notice Noel's own ladder, approved 2026-11-19.
                "audio.check.power.low_power_level",
                "audio.check.power.cap_above_current",
                "audio.power.refused_zero",
                "audio.power.transmit_at_zero",
                "audio.power.tune_at_zero",
                "audio.power.range_watts_floor",
                "audio.check.power_not_reported",
                "settings.dummy_load.unavailable",
                // The tune reminder (DRAFT, #860).
                "audio.tune.still_on",
                "audio.tune.turn_off_first",
                "audio.tune.wont_go_out",
                // Escape and the tune key in Check your audio (DRAFT, 2026-11-02).
                "audio.tune.tuner_still_tuning",
                "audio.tune.not_during_check",
                "settings.ptt.tune_reminder_help",
                "settings.ptt.tune_reminder_out_of_range",
                "audio.recorder.record_to_file_button",
                "audio.recorder.stop_record_to_file_button",
                "audio.recorder.play_from_computer_button",
                "audio.fields.computer_recorder_help",

                // DRAFT PROSE (#787): pending-start cancellation confirmation.
                "audio.check.start_cancelled",
                "audio.check.start_cancelled_escape",

                // DRAFT PROSE (#787): recorder intent, lengths, and capture options.
                "audio.recorder.play_vox_unconfirmed",
                "audio.recorder.play_intent_changed",
                "audio.recorder.seconds",
                "audio.recorder.length_recorded",
                "audio.recorder.no_recording",
                "audio.recorder.has_recording",
                "audio.recorder.recording_length",
                "audio.recorder.play_length",
                "audio.recorder.play_strip",
                "audio.recorder.stop_strip",
                "audio.recorder.record_heard",
                "audio.recorder.stereo",
                "audio.recorder.options_help",



                // Junkbox #686, 2026-10-20: the microphone healer's report on
                // a radio not declared Mine (Unset or SomeoneElses). There it
                // no longer puts the mic input back to PC, so the legacy
                // audio.mic.diverged ("Setting it back to PC.") would be
                // false; this says the radio will not hear the operator and
                // points at the Radio menu's Switch Mic Input Back to PC, in
                // Noel's own phrase (07:58). Classified rather than frozen
                // (#720). It is a MESSAGE, not TextOnly: nobody asked for it -
                // the application says it on its own account when a
                // divergence starts. Forgettable because that is what its
                // producer actually does: one presentation per divergence
                // episode, no retry, no retained debt. Receipt warning because
                // it reports a transmit that will carry nothing.
                // request-scoped is the one built-in contract and is an
                // APPROXIMATION here: the premise can stop being true, and no
                // domain owner has registered a contract that evaluates it. By
                // #617's own test the honest shelf life is persistent, which
                // needs that contract and a past-tense historyKey in Noel's
                // words - a question for Noel, not a default. Its sibling
                // audio.mic.diverged is legacy and still frozen; DECIDE BOTH
                // TOGETHER. APPROVED by Noel at the 2026-10-21 fold (Fold 4),
                // its second sentence reworded in his words.
                "audio.mic.diverged_not_ours",
                // Same track, repair round one: the start-time sibling. On a
                // radio not declared Mine, from its local network with no
                // NoPhysicalAccess declaration, starting PC audio no longer
                // switches the owner's mic input to PC, and when that input is
                // not PC this says computer audio will not reach the
                // transmitter and names both remedies. Said once per PC-audio
                // start, on the application's own account; classified on the
                // reasoning of the line above, with the same persistent-versus-
                // forgettable question for Noel. DECIDE ALL THREE TOGETHER.
                // DRAFT awaiting Noel.

                // Junkbox #312, repair rounds one and two, 2026-10-20: what a
                // 60 m arrival says about the mode it asked for, replacing
                // "mode set to ..." which could be false. Round two (ruled by
                // Noel): the request went out ("switching", claiming no
                // confirmation, because nothing on the path hears the radio
                // agree), or it was refused while transmitting, or there was
                // no slice of ours or no running command loop. The refusals
                // speak about the MODE only, so they cannot contradict the
                // arrival's frequency in the same sentence. FRAGMENTS appended
                // to an arrival (the band jump's, the rotation's, or typed
                // entry's), never spoken alone, so TextOnly is the only honest
                // classification. Their sibling settings.band.mode_advisory
                // ("mode set to ...") had no caller since round two and was
                // RETIRED, deleted from the lexicon, on Noel's 2026-10-21 07:39
                // ruling ("yes, retire the sentences"). APPROVED as written
                // by Noel at the 2026-10-21 fold (Fold 2).
                "settings.band.mode_not_set",
                "settings.band.mode_not_set_transmitting",
                "settings.band.mode_switching",

                // Junkbox #639, 2026-10-20: the brief clause the connect
                // briefing speaks when the station phase ends Unconfirmed.
                // REWORDED, which is what forced it out of the manifest: it
                // read "Station restore not confirmed; nothing added on top."
                // and Noel said on 2026-10-19 that "'nothing was restored on
                // top' makes no sense to me." It now says what happened and
                // what it cost the operator (the transmit and microphone setup
                // that runs only on a confirmed station was skipped), in a
                // whole sentence. Until the same day it was spoken on EVERY
                // owner connect, because the completion default was the bench
                // B placeholder; it is now reachable only when the evidence
                // genuinely did not arrive. The wording was APPROVED as
                // written by Noel at the 2026-10-21 fold (Fold 3).
                //
                // delivery: forgettable, request-scoped, no receipt. It is a
                // standalone thing the application says on its own account, so
                // not TextOnly. Its premise is what THIS connect's station
                // phase concluded, which cannot stop being true, so
                // request-scoped is the honest contract; and the connect
                // briefing retains it by SpeechSubject.ProfileStationOutcome
                // through its own owed-utterance mechanics, not through this
                // descriptor, so a retained shelf life here would be a second
                // record of one obligation. No receipt: the long form carries
                // the remedy and nothing is alarming about an unconfirmed
                // restore that kept the slices. Its siblings -- the long form
                // settings.profile_station.unconfirmed, and failed_brief and
                // not_restored_brief, which say "nothing else changed" and
                // "nothing changed on top" in the same family -- are legacy and
                // still frozen. WHEN THE PASS REACHES THEM, DECIDE ALL FOUR
                // TOGETHER.
                "settings.profile_station.unconfirmed_brief",

                // Junkbox #469, 2026-10-20: the profile comparison report now
                // refuses while keyed and runs in the background, so it needs
                // its own start sentence (one for a run that loads profiles,
                // one for a radio where the comparison is left out), its own
                // transmit refusal, and its own failure sentence: the restore
                // capture's start sentence named a "restore" capture (since
                // retired, below), and its not_while_transmitting said "this
                // export" and was RETIRED on Noel's 2026-10-21 11:03 ruling.
                // Classified rather than frozen because they were written here
                // (#720). delivery: null - TextOnly - on the #726 reasoning:
                // each is spoken ONLY in answer to the operator's own press of
                // the Tools menu item, the start and refusal at once and the
                // failure as the delayed answer to that press, and the
                // application never says any of them on its own account. Their
                // siblings settings.profile.report_saved and the
                // settings.restore_export.* family are legacy and still frozen;
                // WHEN THE PASS REACHES THEM, DECIDE THE TWO REPORTS' SENTENCES
                // TOGETHER. APPROVED by Noel at the 2026-10-21 fold (Fold 7). The start and
                // refusal sentences were reworded in his words; the failure
                // sentence is as written.
                "settings.profile.report_start",
                "settings.profile.report_start_no_walk",
                "settings.profile.report_not_while_transmitting",
                "settings.profile.report_failed",
                // Repair round one (Codex's four blockers, 2026-10-20), same
                // reasoning and classification as the block above. The start
                // sentence now names what the walk loads, through the three
                // FRAGMENTS settings.profile.report_kinds.*, which are never
                // spoken alone; a fourth start sentence covers a run that has
                // nothing to compare; the transmit refusal names what the run
                // would load. The walker's three lines for a key-up mid-walk
                // are spoken as progress, in answer to the press that started
                // the walk, and the two reports' finished sentences for a walk
                // stopped by a key-up are the delayed answer to that press.
                // Siblings settings.restore_export.saved_* are legacy and
                // frozen; DECIDE THEM WITH THESE. APPROVED by Noel at the 2026-10-21 fold (Fold 7).
                "settings.profile.report_start_nothing_to_compare",
                "settings.profile.report_kinds.global",
                "settings.profile.report_kinds.tx",
                "settings.profile.report_kinds.mic",
                "settings.profile.report_kinds.and",
                "settings.profile_walk.stopped_keyed",
                // Same round, the restore capture's start sentence, which had
                // the comparison's defect one method over: one sentence,
                // "every stored profile is loaded", whatever would load. Three
                // sentences now, chosen from its plan. The legacy
                // settings.restore_export.start was RETIRED, deleted from the
                // lexicon, on Noel's 2026-10-21 07:39 ruling. APPROVED by Noel at the 2026-10-21 fold (Fold 7).
                // The start sentences were reworded in his words.
                "settings.restore_export.start_walk",
                "settings.restore_export.start_nothing_to_walk",
                "settings.restore_export.start_no_walk",
                // Round two, Noel's ruling 2026-10-20 ("I'd say what profile
                // radio's on now"): a walk stopped by a key-up puts NOTHING
                // back, so the wait-and-put-back sentences of round one are
                // gone. What replaces them says which profile the radio is on
                // and that the original was not put back, built from the
                // fragments below, which are never spoken alone; the stop
                // line, both finished sentences and both files use the same
                // words. Also: the list-missing start sentences (an unreadable
                // list is not "nothing to compare") and the restore refusal
                // that names only the kinds it would load. Same classification
                // and reasoning as above. APPROVED by Noel at the 2026-10-21 fold (Fold 7).
                // The list-missing start sentences and the restore refusal
                // were reworded in his words.
                // Round four (Noel, 2026-10-20: stop naming profiles after a
                // transmit stop and claim nothing we cannot prove): every
                // fragment that named a profile after a stop is gone. The stop
                // line (settings.profile_walk.stopped_keyed, classified above)
                // and the two finished sentences now carry one fixed piece of
                // advice instead. APPROVED by Noel at the 2026-10-21 fold (Fold 7).
                // As written.
                "settings.profile.report_saved_stopped",
                "settings.restore_export.saved_stopped",
                "settings.profile.report_start_list_missing",
                "settings.profile.report_start_lists_missing",
                "settings.restore_export.not_while_transmitting_kinds",
                // Round six (Codex reverify5: "sent back" is unprovable too,
                // because Done means queued and FlexLib's setter can skip the
                // send): a run that requested any load ends with the stop
                // line's manual route and claims nothing about what reached the
                // radio; one that requested none says only that it was not
                // moved, which is provable. The legacy
                // settings.restore_export.saved_put_back / saved_not_put_back
                // ("back on", which nothing can prove) were RETIRED, deleted
                // from the lexicon, on Noel's 2026-10-21 07:39 ruling.
                // Same classification and reasoning as above. APPROVED by Noel at the 2026-10-21 fold (Fold 7).
                // As written.
                "settings.profile.report_saved_loaded",
                "settings.restore_export.saved_loaded",
                "settings.restore_export.saved_nothing_moved",
                // Junk box batch 29 (#1292): the finished sentences when a kind
                // the walk moved was not put back name the kind and the profile
                // (Noel 2026-11-24, "select your Default transmit profile").
                // Same classification and reasoning as above: spoken only as
                // the delayed answer to the operator's own press. DRAFT, for
                // Codex; the kind_ entries are fragments never spoken alone.
                "settings.restore_export.saved_not_put_back",
                "settings.profile.report_saved_not_put_back",
                "settings.restore_export.not_put_back.select",
                "settings.restore_export.not_put_back.global_none",
                "settings.restore_export.not_put_back.global_none_unknown",
                "settings.restore_export.not_put_back.none_now_on",
                "settings.restore_export.not_put_back.unknown_now_on",
                "settings.restore_export.not_put_back.unknown",
                "settings.restore_export.not_put_back.kind_global",
                "settings.restore_export.not_put_back.kind_tx",
                "settings.restore_export.not_put_back.kind_mic",

                // Same track, follow-up (Noel 07:55, 08:09): the answers to the
                // Radio menu's Switch Mic Input Back to PC, and the action
                // fragment the change-nothing refusal takes as {action}.
                // TextOnly on the #726 and #777 reasoning: each is spoken ONLY
                // in answer to the operator's own press, never on the
                // application's account, and an answer that says whether the
                // radio did what was asked must not be shortened by the
                // verbosity machinery. The repair round's start-time sentence
                // audio.mic.not_switched_not_ours was RETIRED the same morning,
                // when Noel ruled (08:10) that the start always switches to PC;
                // it never reached main. APPROVED as written by Noel at the
                // 2026-10-21 fold (Fold 4).
                // The confirmed and not-confirmed answers (switch_back_done,
                // switch_back_not_confirmed) were RETIRED the same day, when
                // Noel ruled (09:41) the item should do what a manual change
                // does: queue the write and claim nothing ("switching").
                "audio.mic.switch_back_switching",
                "audio.mic.switch_back_no_pc_audio",
                "audio.mic.switch_back_already_pc",
                // Same reasoning, same day: the answer when the press was made in
                // a computer-audio session that ended before it could act, so a
                // later session's saved value is never touched by it.
                // APPROVED as written by Noel at the 2026-10-21 fold (Fold 4).
                "audio.mic.switch_back_session_changed",
                "settings.guard.action.mic_input_pc",
                // Same track, round five (Noel 12:28: "do it the way we do the
                // full duplex check ... verify later then automatically speak
                // it"): the one late answer to the same press, spoken once
                // when the radio refuses the switch. TextOnly for the same
                // reason as its siblings: it exists only because the operator
                // pressed Switch Mic Input Back to PC, and it says whether the
                // radio did what was asked. APPROVED as written by Noel at
                // the 2026-10-21 fold (Fold 4).
                "audio.mic.switch_back_refused",

                // #787 recorder round 12: Audio Workshop button labels name
                // the active or Loopback Check listening slice. TextOnly because
                // the button's visible text and accessible name carry the words.
                "audio.iq.record_active_slice",
                "audio.iq.record_listening_slice",
                "audio.iq.play_active_slice",
                "audio.iq.play_active_slice_length",
                "audio.iq.play_listening_slice",
                "audio.iq.play_listening_slice_length",

                // #787 Tape Deck track 4: the Recorded QSOs window, its Save As
                // and Prune windows, and the words for rows, positions, trim
                // marks, sizes and refusals. All DRAFT PROSE awaiting Noel.
                // TextOnly because each is a control's own label or is spoken
                // through ScreenReaderOutput under SpeechSubject.RecordedQsos,
                // as track 2's recorder entries are.
                "audio.qsos.title",
                "audio.qsos.description",
                "audio.qsos.list",
                "audio.qsos.list_help",
                "audio.qsos.empty",
                "audio.qsos.unreadable_one",
                "audio.qsos.unreadable_many",
                "audio.qsos.step",
                "audio.qsos.step_help",
                "audio.qsos.step_one_second",
                "audio.qsos.step_seconds",
                "audio.qsos.step_one_minute",
                "audio.qsos.play",
                "audio.qsos.pause",
                "audio.qsos.resume",
                "audio.qsos.stop",
                "audio.qsos.position",
                "audio.qsos.position_value",
                "audio.qsos.set_start",
                "audio.qsos.set_end",
                "audio.qsos.selection_label",
                "audio.qsos.save_as",
                "audio.qsos.delete",
                "audio.qsos.prune",
                "audio.qsos.close",
                "audio.qsos.when_today",
                "audio.qsos.when_yesterday",
                "audio.qsos.when_date",
                "audio.qsos.row",
                "audio.qsos.row_named",
                "audio.qsos.length_unknown",
                "audio.qsos.recording_now",
                "audio.qsos.the_start",
                "audio.qsos.the_end",
                "audio.qsos.at",
                "audio.qsos.at_start",
                "audio.qsos.at_end",
                "audio.qsos.no_position",
                "audio.qsos.playing_from_start",
                "audio.qsos.playing_from",
                "audio.qsos.playing_unknown",
                "audio.qsos.paused",
                "audio.qsos.resumed",
                "audio.qsos.nothing_selected",
                "audio.qsos.move_failed",
                "audio.qsos.marks_cleared",
                "audio.qsos.type_flac",
                "audio.qsos.file_name",
                "audio.qsos.file_name_help",
                "settings.recorder.playback_level_unchanged",
                "settings.recorder.playback_level_lowered6",
                "settings.recorder.playback_level_lowered12",
                "settings.recorder.playback_level_lowered18",
                "settings.recorder.playback_level_lowered24",
                "settings.recorder.playback_level_muted",
                "audio.qsos.still_recording",
                "audio.qsos.play_refused_transmitting",
                "audio.qsos.vox_unconfirmed",
                // #835 fix round 2026-10-30 (Sends): a paused speaker playback
                // carrying on pauses VOX again first, and stays paused when it
                // cannot. Draft prose, awaiting Noel.
                "audio.qsos.resume_refused_transmitting",
                "audio.qsos.resume_vox_unconfirmed",
                "audio.qsos.trim_start_set",
                "audio.qsos.trim_end_set",
                "audio.qsos.trim_start_refused",
                "audio.qsos.trim_end_refused",
                "audio.qsos.whole",
                "audio.qsos.selection",
                "audio.qsos.delete_title",
                "audio.qsos.delete_message",
                "audio.qsos.delete_question",
                "audio.qsos.delete_yes",
                "audio.qsos.delete_no",
                "audio.qsos.deleted_next",
                "audio.qsos.deleted_last",
                "audio.qsos.refused_missing",
                "audio.qsos.refused_no_bin",
                "audio.qsos.refused_bin_off",
                "audio.qsos.refused_too_large",
                "audio.qsos.refused_outside",
                "audio.qsos.refused_failed",
                "audio.qsos.prune_title",
                "audio.qsos.prune_by_count",
                "audio.qsos.prune_by_age",
                "audio.qsos.prune_count",
                "audio.qsos.prune_days",
                "audio.qsos.prune_by_keep",
                "audio.qsos.prune_keep",
                "audio.qsos.prune_preview_label",
                "audio.qsos.prune_list",
                "audio.qsos.prune_preview_one",
                "audio.qsos.prune_preview_many",
                "audio.qsos.prune_preview_none",
                "audio.qsos.prune_in_use",
                "audio.qsos.prune_bad_number",
                "audio.qsos.prune_move_one",
                "audio.qsos.prune_move_many",
                "audio.qsos.prune_cancel",
                "audio.qsos.prune_confirm_title",
                "audio.qsos.prune_confirm_one",
                "audio.qsos.prune_confirm_many",
                "audio.qsos.prune_confirm_question",
                "audio.qsos.pruned",
                "audio.qsos.pruned_one",
                "audio.qsos.pruned_partly",
                "audio.qsos.saveas_title",
                "audio.qsos.saveas_name",
                "audio.qsos.saveas_folder",
                "audio.qsos.saveas_browse",
                "audio.qsos.saveas_type",
                "audio.qsos.saveas_range",
                "audio.qsos.saveas_channels",
                "audio.qsos.saveas_mono",
                "audio.qsos.saveas_stereo",
                "audio.qsos.saveas_bitrate",
                "audio.qsos.saveas_kbps",
                "audio.qsos.saveas_save",
                "audio.qsos.saveas_cancel",
                "audio.qsos.saveas_type_flac",
                "audio.qsos.saveas_type_wav",
                "audio.qsos.saveas_type_mp3",
                "audio.qsos.saveas_type_opus",
                "audio.qsos.saveas_type_m4a",
                "audio.qsos.saveas_range_whole",
                "audio.qsos.saveas_saving",
                "audio.qsos.saveas_saved",
                "audio.qsos.saveas_replace_title",
                "audio.qsos.saveas_replace",
                "audio.qsos.saveas_replace_question",
                "audio.qsos.saveas_failed",
                "audio.qsos.saveas_no_name",
                "audio.qsos.saveas_bad_name",
                "audio.qsos.saveas_same_file",
                "audio.qsos.saveas_no_folder",
                "audio.qsos.saveas_mp3_unavailable",
                "audio.qsos.saveas_m4a_unavailable",
                "audio.qsos.saveas_type_help",
                "audio.qsos.size_kilobytes",
                "audio.qsos.size_megabytes",
                "audio.qsos.size_gigabytes",
                "audio.qsos.being_saved",
                // 2026-10-25 bench rulings (Noel): tenths, clear marks, button help.
                "audio.qsos.clear_selection",
                "audio.qsos.one_second",
                "audio.qsos.n_seconds",
                "audio.qsos.one_minute",
                "audio.qsos.n_minutes",
                "audio.qsos.stopped_to_start",
                "audio.qsos.play_head_start",
                "audio.qsos.whole_length_unknown",
                "audio.qsos.recording_selection",
                "audio.qsos.no_start_mark",
                "audio.qsos.no_end_mark",
                "audio.qsos.start_cleared",
                "audio.qsos.end_cleared",
                "audio.qsos.row_named_saved",
                "audio.qsos.row_saved",
                "audio.qsos.type_wav",
                "audio.qsos.type_mp3",
                "audio.qsos.type_opus",
                "audio.qsos.type_m4a",
                "audio.qsos.saveas_saved_month",
                "audio.qsos.flac_only",
                "audio.qsos.play_help",
                "audio.qsos.stop_help",
                "audio.qsos.position_help",
                "audio.qsos.set_start_help",
                "audio.qsos.set_end_help",
                "audio.qsos.selection_help",
                "audio.qsos.clear_selection_help",
                "audio.qsos.save_as_help",
                "audio.qsos.delete_help",
                "audio.qsos.prune_help",
                "audio.qsos.close_help",
                // DRAFT PROSE (#829): two default keys whose function is not
                // built say so instead of doing nothing in silence. Spoken
                // under SpeechSubject.UnbuiltKey.
                "connect.cluster.not_available",
                "connect.scan.resume_none_paused",
                // Junk box 2026-12-15, batch 34 repair round 3 (#1364): Start
                // pressed in a scan dialog after its connection has gone.
                // DRAFT PROSE.
                "connect.scan.start_connection_gone",
                // DRAFT PROSE (#814): the no-log-file choice and the two
                // standard file dialogs that follow it.
                "logging.no_log_file.body",
                "logging.no_log_file.create_button",
                "logging.no_log_file.create_title",
                "logging.no_log_file.file_filter",
                "logging.no_log_file.heading",
                "logging.no_log_file.open_button",
                "logging.no_log_file.open_title",
                "logging.no_log_file.title",
                // DRAFT PROSE (#810 repair, round two): reworded, because with
                // alert sounds off the warnings still play. Leaves the legacy
                // manifest for that reason.
                "settings.sound.trim_master_off",
                // Reworded by Noel 2026-10-29 (#814/#850 wording), so it is
                // classified and leaves the legacy manifest.
                "logging.full_form.no_log_file",
                // #835, Check your audio (Track A): the five ruled method
                // names, the method's help and status line, the one-sentence
                // reasons a method is missing, Off the air's readings in the
                // reading box, the tone's refusal while the reference is armed,
                // and the Workshop's bench-tools lines. TextOnly on the #456
                // reasoning above: control labels and status values the dialog
                // shows, echoed through its existing speech path where it
                // speaks at all. Draft wording awaits Noel.
                "audio.check.method.mic_test",
                "audio.check.method.monitor",
                "audio.check.method.record",
                "audio.check.method.off_air",
                "audio.check.method.loopback",
                "audio.check.method_help",
                "audio.check.method_status_label",
                "audio.check.status.mic_test",
                "audio.check.status.monitor",
                "audio.check.status.record",
                "audio.check.status.off_air",
                "audio.check.status.loopback",
                "audio.check.missing.smartlink",
                "audio.check.missing.one_receiver",
                "audio.check.missing.no_transverter",
                "audio.check.offair_this_take",
                "audio.check.offair_last_take",
                "audio.check.offair_measures",
                "audio.check.offair_no_take",
                "audio.check.offair_unavailable",
                "audio.check.offair_sent_heard",
                "audio.tone.reference_already_armed",
                "audio.diagnostics.bench_idle",
                "audio.diagnostics.bench_smartlink",
                // Track A fix round 2: a teardown that could not be confirmed
                // before the radio went.
                "audio.check.teardown_unconfirmed",
                // Track A fix round 3: restores withheld because the radio kept
                // transmitting, and the refusal while a teardown holds admission.
                "audio.check.teardown_withheld",
                "audio.check.teardown_refuses",
                // Track A fix round 4: an IQ take refused while a teardown holds admission.
                "audio.iq.reason.teardown-in-progress",
                // Check your audio Track B (#835): the VOX send box and the sends that
                // key the radio with VOX on, including a computer recording to
                // the air (Tape Deck phase 2). Draft prose, awaiting Noel.
                "audio.send.box_label",
                "audio.send.box_help",
                "audio.send.box_on",
                "audio.send.box_off",
                "audio.send.what_computer",
                "audio.send.what_slice",
                "audio.send.sending",
                "audio.send.sent",
                "audio.send.stopped",
                "audio.send.interrupted",
                "audio.send.ran_long",
                "audio.send.taken_over",
                "audio.send.source_stopped",
                "audio.send.not_sent",
                "audio.send.message_taken_over",
                "audio.send.message_source_stopped",
                "audio.send.vox_unconfirmed",
                "audio.send.no_computer_recording",
                "audio.send.not_yet_transmitting",
                "audio.send.command_help",
                // Check your audio Track B, round 2 (#835): the long-send warning,
                // the ten-minute pause, and Play pausing and carrying on a send;
                // and the loader refusing a file rather than shortening it.
                // Draft prose, awaiting Noel.
                "audio.send.file_too_long",
                "audio.send.long_title",
                "audio.send.long_message",
                "audio.send.long_pause_play",
                "audio.send.long_pause_message",
                "audio.send.long_id",
                "audio.send.long_question",
                "audio.send.long_yes",
                "audio.send.long_no",
                "audio.send.cancelled",
                "audio.send.nothing_keys_now",
                "audio.send.resume_play",
                "audio.send.resume_message",
                "audio.send.paused_unkeyed",
                "audio.send.paused_mic",
                "audio.send.paused_id_unkeyed",
                "audio.send.paused_id_mic",
                "audio.send.resuming",
                "audio.send.resume_needs_key",
                "audio.send.resume_refused",
                "audio.send.resume_refused_ended",
                "audio.send.stopped_paused",
                "audio.send.paused_disconnected",
                // Track A, fix round 2026-10-28: the one short sentence the
                // "About this method" line shows per method (ruled 21:20), and
                // how its accessible name joins the label to it.
                "audio.check.about.mic_test",
                "audio.check.about.monitor",
                "audio.check.about.record",
                "audio.check.about.off_air",
                "audio.check.about.loopback",
                "audio.check.about_named",
                // Track A, fix round 2026-10-28: the new first method, checking
                // this computer's microphone (ruled 20:30): its name, its
                // description and short sentence, and the reading box before it runs.
                "audio.check.method.computer_mic",
                "audio.check.status.computer_mic",
                "audio.check.about.computer_mic",
                "audio.check.computer_mic.idle",
                // Track A, fix round 2026-10-28: Ctrl+F1 for every control on
                // the Workshop's Diagnostics page that had none (ruled 20:48:
                // short labels, and Ctrl+F1 explains them).
                "audio.diagnostics.help.diagnostic_take",
                "audio.diagnostics.help.capacity",
                "audio.diagnostics.help.detune_plus",
                "audio.diagnostics.help.detune_minus",
                "audio.diagnostics.help.recovery",
                "audio.diagnostics.help.separate_pan",
                "audio.diagnostics.help.full_duplex",
                "audio.diagnostics.help.bench_status",
                "audio.diagnostics.help.rx_result",
                "audio.diagnostics.help.tx_result",
                "audio.diagnostics.help.evidence",
                "audio.diagnostics.help.bench_smartlink",
                // Track A, fix round 2026-10-28: the Fix tool button in both
                // windows (ruled 21:41 and 21:46), and the three failure
                // sentences that now name it, classified as they changed.
                "audio.fix_tool.label",
                "audio.fix_tool.help",
                "audio.fix_tool.pointer",
                "audio.fix_tool.wait_for_check",
                "audio.check.could_not_start",
                "audio.check.no_recording_available",
                "audio.check.radio_did_not_key",
                // Track A, fix round 2026-10-28: the Check your audio button in
                // Home's Audio and Slice expander (Noel's request, 19:52).
                "audio.fields.check_your_audio",
                "audio.fields.check_your_audio_help",
                // Check your audio Track C, fix round 2026-10-28 (#835): the one
                // countdown, its spoken count and lead-in, and the Countdown group
                // in Settings. Draft prose, awaiting Noel.
                "audio.countdown.count",
                "audio.countdown.lead_in",
                "audio.countdown.method.mic_test",
                "audio.countdown.method.monitor",
                "audio.countdown.method.record",
                "audio.countdown.method.off_air",
                "audio.countdown.method.loopback",
                "audio.countdown.method.other",
                "audio.countdown.method.computer_mic",
                "audio.countdown.group",
                "audio.countdown.enabled_label",
                "audio.countdown.enabled_help",
                "audio.countdown.seconds_label",
                "audio.countdown.seconds_help",
                "audio.countdown.pitch_label",
                "audio.countdown.pitch_preset",
                "audio.countdown.pitch_preset_default",
                "audio.countdown.pitch_custom",
                "audio.countdown.custom_pitch_label",
                "audio.countdown.pitch_help",
                "audio.countdown.pip_ms_label",
                "audio.countdown.pip_ms_help",
                "audio.countdown.lead_in_label",
                "audio.countdown.lead_in_help",
                "audio.countdown.sample_label",
                "audio.countdown.sample_help",
                // Codex round 1: a count whose words could not be delivered stops.
                "audio.countdown.not_heard",
                // Check your audio Track B, fix round 2026-10-28 (#835): push to
                // talk's first line says a box send it took over has stopped.
                // Draft prose, awaiting Noel.
                "audio.send.message_taken_over_ptt",
                "audio.send.taken_over_ptt",
                // The same round: Play from computer pauses on the speakers too,
                // so its Home button says pause or carry on. Draft prose.
                "audio.recorder.pause_play_from_computer_button",
                "audio.recorder.carry_on_play_from_computer_button",
                // The same round: a slipped bare letter with both a Ctrl and an
                // Alt chord names both (ruled 2026-10-28 21:25). TextOnly on
                // leader.near_miss's reasoning, beside which it sits. Draft prose.
                "leader.near_miss_two",
                // Check your audio Track A, fix round 2026-10-29 (#835): a Loopback
                // ending names only what it put back, and a check that did not
                // put the radio back at a disconnect says so again at the next
                // connect. Draft prose, awaiting Noel.
                "audio.check.loopback_ended_partly_restored",
                "audio.check.loopback_ended_nothing_restored",
                // #1529: a put-back on the listening slice itself that the radio refused. WORDING PLACEHOLDERS.
                "audio.check.loopback_ears_antenna_not_restored",
                "audio.check.loopback_ears_gain_not_restored",
                "audio.check.loopback_part.antenna",
                "audio.check.loopback_part.power",
                "audio.check.loopback_part.monitor",
                "audio.check.loopback_part.duplex",
                "audio.check.loopback_part.drive",
                "audio.check.loopback_part.mutes",
                "audio.check.loopback_part.and",
                "audio.check.teardown_withheld_reminder",
                "audio.check.teardown_unconfirmed_reminder",
                // Check your audio put-back track, fix round 1030 (#835): the next
                // connect puts back what the check left and says what it did.
                // Draft prose, awaiting Noel.
                "audio.check.loopback_part.tune_power",
                "audio.check.putback_lead",
                "audio.check.putback_done",
                "audio.check.putback_left",
                "audio.check.putback_not",
                "audio.check.putback_already",
                // Check your audio Track C, fix round 2026-10-29 (#835): the
                // countdown's pip sound, ruled 00:51. Draft prose, awaiting Noel.
                "audio.countdown.pip_sound_label",
                "audio.countdown.pip_sound_default",
                "audio.countdown.pip_sound_help",
                // Check your audio fix round 1030 P2 (#835): the Fix tool's
                // injected stage, keyed with the countdown off, says it is
                // transmitting. Draft prose, awaiting Noel.
                "audio.fixer.inject_now",
                // Sound timing #855, step 4: the alert sound delay, its four
                // choices, the hand-edited one and its Ctrl+F1 text. Window
                // text (delivery null). Draft prose, awaiting Noel.
                "audio.alert_buffer.label",
                "audio.alert_buffer.shortest",
                "audio.alert_buffer.short_default",
                "audio.alert_buffer.medium",
                "audio.alert_buffer.long",
                "audio.alert_buffer.custom",
                "audio.alert_buffer.help",
                // Sprint 49 step zero: catalog/setting labels and a capture-finish fragment.
                "audio.denoise.rnnoise",
                "audio.denoise.deepfilternet3",
                "audio.denoise.nnr",
                "audio.denoise.nr2",
                "audio.denoise.nr4",
                "audio.denoise.spectral_capture",
                "audio.denoise.nvidia_afx",
                "audio.denoise.radio_nr",
                "audio.denoise.radio_nrl",
                "audio.denoise.radio_nrs",
                "audio.denoise.radio_nrf",
                "audio.denoise.radio_rnn",
                "audio.denoise.attenuation_limit_db",
                "audio.denoise.post_filter_beta",
                "audio.denoise.db",
                "audio.denoise.unavailable.none",
                "audio.denoise.unavailable.librarymissing",
                "audio.denoise.unavailable.modelmissing",
                "audio.denoise.unavailable.initfailed",
                "audio.denoise.unavailable.helpernotrunning",
                "audio.denoise.unavailable.helpermissing",
                "audio.denoise.unavailable.helperversionmismatch",
                "audio.denoise.unavailable.nosupportedgpu",
                "audio.denoise.unavailable.gputooold",
                "audio.denoise.unavailable.notdownloaded",
                "audio.denoise.unavailable.licencenotaccepted",
                "audio.denoise.unavailable.noton32bit",
                "audio.denoise.unavailable.cardlost",
                "audio.denoise.unavailable.drivertooold",
                "audio.denoise.unavailable.runtimemissing",
                "audio.denoise.unavailable.runtimetooold",
                // #768: NVIDIA noise reduction's level and the offer of NVIDIA's page. Placeholders, for Codex.
                "audio.denoise.nvidia_afx.strength",
                "audio.noise_help.nvidia_afx.strength",
                "audio.noise_offer.nvidia.title",
                "audio.noise_offer.nvidia.question",
                "audio.noise_offer.nvidia.opened",
                "audio.noise_offer.nvidia.declined",
                "audio.noise_offer.nvidia.transmitting",
                "audio.noise_offer.nvidia.browser_failed",
                "audio.denoise.subtraction_amount",
                "audio.denoise.spectral_floor",
                // Sprint 49 Track C: NR4's setting labels. Draft prose, awaiting Noel.
                "audio.denoise.reduction_db",
                "audio.denoise.smoothing",
                "audio.denoise.whitening",
                "audio.denoise.masking_depth",
                "audio.denoise.suppression",
                "audio.noise.capture.held_by_mode",
                // Sprint 49 Track E: the noise surface, receive (#518, #838). Labels, lever
                // names, the helper's 21 keys and every sentence the noise speaker says.
                // TextOnly: replies to the operator's own press, spoken through
                // NoiseSpeech with a SpeechSubject; draft wording awaiting Noel's ear.
                "audio.denoise.radio_nb",
                "audio.denoise.radio_wnb",
                "audio.denoise.radio_anf",
                "audio.denoise.radio_anfl",
                "audio.denoise.radio_anft",
                "audio.denoise.radio_apf",
                "audio.denoise.nr4.noise_estimator",
                "audio.denoise.nr4.noise_estimator.spp_mmse",
                "audio.denoise.nr4.noise_estimator.brandt",
                "audio.denoise.nr4.noise_estimator.martin",
                "audio.denoise.nr4.transient_protection",
                "audio.denoise.nr4.transient_protection.off",
                "audio.denoise.nr4.transient_protection.on",
                "audio.denoise.nr4.tonal_reduction_db",
                "audio.denoise.nnr.model",
                "audio.denoise.nnr.model.standard",
                "audio.denoise.nnr.model.premium",
                "audio.denoise.nnr.model.standard_cw",
                "audio.denoise.nnr.model.premium_cw",
                "audio.denoise.nnr.mask_floor_db",
                "audio.unit.decibels",
                "audio.denoise.nr2.gain_method",
                "audio.denoise.nr2.gain_method.linear",
                "audio.denoise.nr2.gain_method.log",
                "audio.denoise.nr2.gain_method.gamma",
                "audio.denoise.nr2.gain_method.trained",
                "audio.denoise.nr2.noise_estimator",
                "audio.denoise.nr2.noise_estimator.osms",
                "audio.denoise.nr2.noise_estimator.mmse",
                "audio.denoise.nr2.noise_estimator.nstat",
                "audio.denoise.nr2.artefact_elimination",
                "audio.denoise.nr2.artefact_elimination.off",
                "audio.denoise.nr2.artefact_elimination.on",
                "audio.denoise.nr2.trained_t1",
                "audio.denoise.nr2.trained_t2",
                "audio.noise_surface.on",
                "audio.noise_surface.off",
                "audio.noise_surface.on_replacing",
                "audio.noise_surface.radio_turned_off",
                "audio.noise_surface.phrase_on",
                "audio.noise_surface.phrase_off",
                // Sprint 49 Track E repair round 1 (B3): one moved setting in a
                // preset's spoken summary. TextOnly, as the two above.
                "audio.noise_surface.phrase_setting",
                "audio.noise_surface.and",
                "audio.noise_surface.refused_radio",
                "audio.noise_surface.refused_radio_named",
                "audio.noise_surface.cw_only",
                "audio.noise_surface.not_in_version",
                "audio.noise_surface.pc_audio_off",
                "audio.noise_surface.choice_kept",
                // Track E follow-up C (#1018 item 2): a refusal that still swapped engines names the one it replaced. Placeholder for Codex.
                "audio.noise_surface.replaced_clause",
                "audio.noise_surface.delay_clause",
                "audio.noise_surface.unavailable.none",
                "audio.noise_surface.unavailable.librarymissing",
                "audio.noise_surface.unavailable.modelmissing",
                "audio.noise_surface.unavailable.initfailed",
                "audio.noise_surface.unavailable.helpernotrunning",
                "audio.noise_surface.unavailable.helpermissing",
                "audio.noise_surface.unavailable.helperversionmismatch",
                "audio.noise_surface.unavailable.nosupportedgpu",
                "audio.noise_surface.unavailable.gputooold",
                "audio.noise_surface.unavailable.notdownloaded",
                "audio.noise_surface.unavailable.licencenotaccepted",
                "audio.noise_surface.unavailable.noton32bit",
                "audio.noise_surface.unavailable.cardlost",
                "audio.noise_surface.unavailable.drivertooold",
                "audio.noise_surface.unavailable.runtimemissing",
                "audio.noise_surface.unavailable.runtimetooold",
                "audio.noise_surface.marker.not_on_radio",
                "audio.noise_surface.marker.needs_subscription",
                "audio.noise_surface.marker.not_in_version",
                "audio.noise_surface.lever.level",
                "audio.noise_surface.lever.floor",
                "audio.noise_surface.lever.listen_removed",
                "audio.noise_surface.unit.percent",
                "audio.noise_surface.unlimited",
                "audio.noise_surface.state.on",
                "audio.noise_surface.state.off",
                "audio.noise_surface.level",
                "audio.noise_surface.level_off",
                "audio.noise_surface.lever",
                "audio.noise_surface.lever_off",
                "audio.noise_surface.lever_choice",
                "audio.noise_surface.lever_choice_off",
                "audio.noise_surface.lever_model",
                "audio.noise_surface.lever_most",
                "audio.noise_surface.lever_least",
                "audio.noise_surface.lever_refused",
                "audio.noise_surface.lever_named",
                "audio.noise_surface.no_levers",
                // 4.3 step 2 track B (FlexLib 4.3.19 removed NR Filter's level):
                // what the noise layer says where that level was. WORDING PLACEHOLDER: DRAFT.
                "audio.noise_surface.no_level_in_library",
                "audio.noise_surface.no_engine_yet",
                "audio.noise_surface.listen_on",
                "audio.noise_surface.listen_off",
                "audio.noise_surface.advanced_on",
                "audio.noise_surface.advanced_off",
                "audio.noise_surface.delay",
                "audio.noise_surface.delay_unknown",
                // Follow-up round 5: the delay figure alone, for the Measured
                // delays rows that already name the engine. TextOnly.
                "audio.noise_surface.delay_figure",
                "audio.noise_surface.delay_figure_unknown",
                "audio.noise_surface.active.radio",
                "audio.noise_surface.active.computer",
                "audio.noise_surface.active.none",
                "audio.noise_surface.active.radio_item",
                "audio.noise_surface.active.waiting",
                // Track E follow-up 2 (#1103): the summary says an engine waits for PC audio. Placeholder for Codex.
                "audio.noise_surface.active.stand_in",
                "audio.noise_surface.active.waiting_pc_audio",
                // Track E follow-up E1 (S11): the summary names the model and the noise floor. Placeholders for Codex.
                "audio.noise_surface.active.model",
                "audio.noise_surface.active.floor",
                "audio.noise_surface.zero_off",
                "audio.noise_surface.zero_on",
                "audio.noise_surface.zero_already",
                "audio.noise_surface.favourite_added",
                "audio.noise_surface.favourite_removed",
                "audio.noise_surface.no_favourites",
                "audio.noise_surface.defaults",
                "audio.noise_surface.defaults_radio",
                // Track E follow-up E2 (S11): Return to defaults names the Advanced noise floor it reset. Placeholder for Codex.
                "audio.noise_surface.defaults_floor",
                "audio.noise_surface.defaults_switch",
                "audio.noise_surface.group.voice",
                "audio.noise_surface.group.cw",
                "audio.noise_surface.group.digital",
                "audio.noise_surface.mode_restore",
                "audio.noise_surface.start_voice",
                "audio.noise_surface.start_voice_rnnoise",
                "audio.noise_surface.start_voice_nnr",
                "audio.noise_surface.start_voice_until_ready",
                "audio.noise_surface.start_voice_fell_back",
                "audio.noise_surface.start_cw_fast",
                "audio.noise_surface.start_cw_slow",
                "audio.noise_surface.start_cw_none",
                "audio.noise_surface.default_own",
                "audio.noise_surface.default_built_in",
                "audio.noise_surface.default_saved",
                "audio.noise_surface.default_cleared",
                "audio.noise_surface.default_none_kept",
                "audio.noise_surface.start_cw_unmeasured",
                "audio.noise_surface.start_digital",
                "audio.noise_surface.cw_model",
                "audio.noise_surface.voice_model_back",
                // Sprint 49 Track K2 (X1): the provisional CW model switched after the first measurement. Placeholder, for the words round.
                "audio.noise_surface.cw_model_measured",
                "audio.noise_surface.stand_in_started",
                "audio.noise_surface.stand_in_ended",
                "audio.noise_surface.start_failed",
                "audio.noise_layer.entered",
                "audio.noise_layer.switches_only",
                "audio.noise_menu.on",
                // Track E follow-up D (S10): a noise toggle reads name, state, shortcut.
                "audio.noise_menu.row_state",
                "audio.noise_menu.state_on",
                "audio.noise_menu.state_off",
                "audio.noise_menu.up",
                "audio.noise_menu.down",
                "audio.noise_menu.advanced",
                "audio.noise_menu.defaults",
                "audio.noise_menu.favourite",
                "audio.noise_menu.engine_favourite",
                "audio.noise_menu.presets",
                "audio.noise_menu.capture",
                "audio.noise_menu.profiles",
                "audio.noise_menu.profiles_folder",
                "audio.noise_menu.settings_on_home",
                "audio.noise_menu.blanker_settings_on_home",
                "audio.noise_menu.preset_save",
                "audio.noise_menu.preset_manage",
                "audio.noise_surface.preset_applied",
                "audio.noise_surface.preset_nothing_changed",
                "audio.noise_surface.preset_saved",
                "audio.noise_surface.preset_what.noise",
                "audio.noise_surface.preset_what.chain",
                "audio.noise_surface.preset_what.both",
                "audio.noise_surface.preset_renamed",
                "audio.noise_surface.preset_deleted",
                "audio.noise_surface.no_presets",
                "audio.noise_surface.helper_back",
                // Sprint 49 Track L: the receive keep-up warning and the Workshop speed test. Placeholders, for the words round.
                "audio.noise_surface.cannot_keep_up",
                "audio.diagnostics.speed.section",
                "audio.diagnostics.speed.intro",
                "audio.diagnostics.speed.start",
                "audio.diagnostics.speed.help.start",
                "audio.diagnostics.speed.result_name",
                "audio.diagnostics.speed.help.result",
                "audio.diagnostics.speed.idle",
                "audio.diagnostics.speed.started",
                "audio.diagnostics.speed.busy",
                "audio.diagnostics.speed.finished",
                "audio.diagnostics.speed.test_failed",
                "audio.diagnostics.speed.pair",
                "audio.diagnostics.speed.with_model",
                "audio.diagnostics.speed.keeps_up",
                "audio.diagnostics.speed.tight",
                "audio.diagnostics.speed.falls_behind",
                "audio.diagnostics.speed.helper.keeps_up",
                "audio.diagnostics.speed.helper.tight",
                "audio.diagnostics.speed.helper.falls_behind",
                "audio.diagnostics.speed.helper.not_measured",
                // Track L repair 1: the pairings with a helper half.
                "audio.diagnostics.speed.composed.keeps_up",
                "audio.diagnostics.speed.composed.tight",
                "audio.diagnostics.speed.composed.falls_behind",
                "audio.diagnostics.speed.pair_not_measured",
                "audio.diagnostics.speed.unavailable",
                "audio.diagnostics.speed.failed",
                "audio.diagnostics.speed.defaults_note",
                "audio.diagnostics.speed.helper_pairs_note",
                "audio.diagnostics.speed.competes",
                "audio.noise_home.active",
                "audio.noise_home.side",
                "audio.noise_home.side_radio",
                "audio.noise_home.side_spectral",
                "audio.noise_home.side_neural",
                "audio.noise_home.engine",
                "audio.noise_home.on",
                "audio.noise_home.advanced",
                "audio.noise_home.favourite",
                "audio.noise_home.preset",
                "audio.noise_home.preset_none",
                "audio.noise_home.save_preset",
                "audio.noise_home.capture_length",
                "audio.noise_home.engine_level",
                "audio.noise_presets.save_title",
                "audio.noise_presets.name_label",
                "audio.noise_presets.name",
                "audio.noise_presets.include_noise",
                "audio.noise_presets.include_chain",
                "audio.noise_presets.save_button",
                "audio.noise_presets.save",
                "audio.noise_presets.cancel_button",
                "audio.noise_presets.cancel",
                "audio.noise_presets.need_name",
                "audio.noise_presets.need_section",
                "audio.noise_presets.collision_title",
                "audio.noise_presets.collision",
                "audio.noise_presets.replace_button",
                "audio.noise_presets.replace",
                "audio.noise_presets.keep_both_button",
                "audio.noise_presets.keep_both",
                "audio.noise_presets.manage_title",
                "audio.noise_presets.list_label",
                "audio.noise_presets.list",
                "audio.noise_presets.apply_button",
                "audio.noise_presets.apply",
                "audio.noise_presets.rename_button",
                "audio.noise_presets.rename",
                "audio.noise_presets.delete_button",
                "audio.noise_presets.delete",
                "audio.noise_presets.delete_confirm",
                "audio.noise_presets.close_button",
                "audio.noise_presets.close",
                "audio.noise_presets.noun",
                "audio.noise_presets.rename_taken",
                "audio.noise.capture.spectral_is_using_it",
                "audio.noise.capture.turn_spectral_on",
                "audio.noise.spectral_is_off_hint",
                "audio.nr.neural_unsupported",
                "audio.nr.spectral_unsupported",
                "audio.nr.filter_unsupported",
                "audio.noise_settings.group",
                "audio.noise_settings.favourites_heading",
                "audio.noise_settings.favourite_check",
                "audio.noise_settings.order_label",
                "audio.noise_settings.order",
                "audio.noise_settings.order_item",
                "audio.noise_settings.position_label",
                "audio.noise_settings.position",
                "audio.noise_settings.move_up_button",
                "audio.noise_settings.move_up",
                "audio.noise_settings.move_down_button",
                "audio.noise_settings.move_down",
                "audio.noise_settings.rename_button",
                "audio.noise_settings.rename",
                "audio.noise_settings.favourite_noun",
                "audio.noise_settings.moved",
                "audio.noise_settings.say_delays",
                "audio.noise_help.settings.order",
                "audio.noise_help.settings.position",
                "audio.noise_help.settings.say_delays",
                "audio.noise_advanced.tab",
                "audio.noise_advanced.tab_name",
                "audio.noise_advanced.understood",
                "audio.noise_advanced.crossfade",
                "audio.noise_advanced.delays_label",
                "audio.noise_advanced.delays",
                "audio.noise_advanced.delays_none",
                "audio.noise_advanced.delay_line",
                // Sprint 49 Track P: the Measured delays rows with the shared receive delay (#873). Placeholders, for the words round.
                "audio.noise_advanced.delay_line_shared",
                "audio.noise_advanced.delay_line_outside",
                "audio.noise_advanced.delay_line_outlier",
                // Sprint 49 Track P phase 1: the three engine-change switches and the helper queue depths (#873). Placeholders.
                "audio.noise_settings.switch_speech",
                "audio.noise_settings.switch_beep",
                "audio.noise_settings.switch_mute",
                "audio.noise_help.settings.switch_speech",
                "audio.noise_help.settings.switch_beep",
                "audio.noise_help.settings.switch_mute",
                "audio.noise_advanced.depth_standard_label",
                "audio.noise_advanced.depth_premium_label",
                "audio.noise_help.advanced.depth",
                "audio.noise_advanced.difference_unknown",
                "audio.noise_advanced.defaults_button",
                "audio.noise_advanced.defaults",
                "audio.noise_advanced.defaults_done",
                "audio.noise_help.advanced.understood",
                "audio.noise_help.advanced.crossfade",
                "audio.noise_help.advanced.delays",
                "audio.noise_profiles_window.spectral_engine",
                "audio.noise_profiles_window.spectral_on",
                "audio.noise_profiles_window.spectral_noise_floor",
                "audio.noise_profiles_window.neural_engine",
                "audio.noise_profiles_window.neural_on",
                "audio.noise_profiles_window.neural_noise_floor",
                "audio.noise_profiles_window.captured_amount",
                "audio.noise_profiles_window.captured_floor",
                "audio.noise_availability.heading",
                "audio.noise_availability.line",
                "audio.noise_availability.available_line",
                "audio.noise_availability.available",
                "audio.noise_availability.unavailable",
                "audio.noise_availability.reason.notinversion",
                "audio.noise_availability.reason.librarymissing",
                "audio.noise_availability.reason.modelmissing",
                "audio.noise_availability.reason.initfailed",
                "audio.noise_availability.reason.helpernotrunning",
                "audio.noise_availability.reason.helpermissing",
                "audio.noise_availability.reason.helperversionmismatch",
                "audio.noise_availability.reason.nosupportedgpu",
                "audio.noise_availability.reason.gputooold",
                "audio.noise_availability.reason.notdownloaded",
                "audio.noise_availability.reason.licencenotaccepted",
                "audio.noise_availability.reason.noton32bit",
                "audio.noise_availability.reason.cardlost",
                "audio.noise_availability.reason.drivertooold",
                "audio.noise_availability.reason.runtimemissing",
                "audio.noise_availability.reason.runtimetooold",
                "audio.noise_help.home.active",
                "audio.noise_help.home.side",
                "audio.noise_help.home.engine",
                "audio.noise_help.home.on",
                "audio.noise_help.home.advanced",
                "audio.noise_help.home.delay",
                "audio.noise_help.home.defaults",
                "audio.noise_help.home.favourite",
                "audio.noise_help.home.preset",
                "audio.noise_help.home.save_preset",
                "audio.noise_help.home.capture_length",
                "audio.noise_help.floor",
                "audio.noise_help.listen_removed",
                "audio.noise_help.level.radio_nr",
                "audio.noise_help.level.radio_nrl",
                "audio.noise_help.level.radio_nrs",
                "audio.noise_help.level.radio_nrf",
                "audio.noise_help.level.radio_nb",
                "audio.noise_help.level.radio_wnb",
                "audio.noise_help.level.radio_anf",
                "audio.noise_help.level.radio_anfl",
                "audio.noise_help.level.radio_apf",
                "audio.noise_help.deepfilternet3.attenuation_limit_db",
                "audio.noise_help.deepfilternet3.post_filter_beta",
                "audio.noise_help.nnr.model",
                "audio.noise_help.nr2.gain_method",
                "audio.noise_help.nr2.noise_estimator",
                "audio.noise_help.nr2.artefact_elimination",
                "audio.noise_help.nr2.trained_t1",
                "audio.noise_help.nr2.trained_t2",
                "audio.noise_help.nr4.reduction_db",
                "audio.noise_help.nr4.smoothing",
                "audio.noise_help.nr4.whitening",
                "audio.noise_help.nr4.masking_depth",
                "audio.noise_help.nr4.suppression",
                "audio.noise_help.nr4.noise_estimator",
                "audio.noise_help.nr4.transient_protection",
                "audio.noise_help.nr4.tonal_reduction_db",
                "audio.noise_help.spectral_capture.subtraction_amount",
                "audio.noise_help.spectral_capture.spectral_floor",
                "audio.noise_help.nnr.mask_floor_db",
                "audio.noise_help.presets.name",
                "audio.noise_help.presets.include_noise",
                "audio.noise_help.presets.include_chain",
                // End of Sprint 49 Track E.
                // Sprint 49 Track S (#1019): the noise floor and the RNNoise model.
                // Placeholders for Codex to word, each carrying its marker.
                "audio.denoise.rnnoise.model",
                "audio.denoise.rnnoise.model.main_70f1d256",
                "audio.denoise.rnnoise.model.tag_v02",
                "audio.denoise.rnnoise.model.v011",
                "audio.noise_help.rnnoise.model",
                "audio.noise_availability.model_line",
                // Sprint 49 Track H: transmit noise reduction. Placeholders for Codex,
                // each carrying its marker; spoken with a transmit SpeechSubject.
                "audio.denoise.tx.at_unkey",
                "audio.denoise.tx.setup_moved",
                "audio.denoise.tx.setup_missing",
                "audio.denoise.tx.fell_back",
                // Sprint 49 Track H2: the transmit noise surface (the Transmit menu,
                // Home's Transmission fields, the noise layer's T). Placeholders for
                // Codex, each carrying its marker.
                "audio.noise_surface.tx.layer_transmit",
                "audio.noise_surface.tx.layer_receive",
                "audio.noise_surface.tx.engine",
                "audio.noise_surface.tx.receive_only",
                "audio.noise_surface.tx.delay_clause",
                "audio.noise_surface.tx.zero_off",
                "audio.noise_surface.tx.zero_on",
                "audio.noise_surface.tx.zero_already",
                "audio.noise_surface.tx.active",
                "audio.noise_surface.tx.active.none",
                "audio.noise_surface.tx.active.bypassed",
                "audio.noise_surface.tx.active.gate_auto",
                "audio.noise_surface.tx.active.gate_fixed",
                "audio.noise_surface.tx.gate.margin",
                "audio.noise_surface.tx.gate.threshold",
                "audio.noise_surface.tx.gate.attack",
                "audio.noise_surface.tx.gate.hold",
                "audio.noise_surface.tx.gate.release",
                "audio.noise_surface.tx.gate.depth",
                "audio.noise_surface.tx.gate.monitor_volume",
                "audio.unit.milliseconds",
                "audio.noise_surface.tx.gate_on",
                "audio.noise_surface.tx.gate_off",
                "audio.noise_surface.tx.gate_auto_on",
                "audio.noise_surface.tx.gate_auto_off",
                "audio.noise_surface.tx.gate_lever",
                "audio.noise_surface.tx.gate_defaults",
                "audio.noise_surface.tx.listen.off",
                "audio.noise_surface.tx.listen.out",
                "audio.noise_surface.tx.listen.removed",
                "audio.noise_surface.tx.listen.both",
                "audio.noise_surface.tx.listen",
                "audio.noise_surface.tx.listen_needs_radio",
                "audio.noise_surface.tx.setups_need_radio",
                "audio.noise_surface.tx.setup_applied",
                "audio.noise_surface.tx.setup_name_taken",
                "audio.noise_surface.tx.setup_saved",
                "audio.noise_surface.tx.setup_failed",
                "audio.noise_surface.tx.setup_renamed",
                "audio.noise_surface.tx.setup_deleted",
                "audio.noise_surface.tx.setup_copied",
                "audio.noise_surface.tx.setup_copy_taken",
                // Track H2 repair round 1.
                "audio.noise_surface.tx.delay_clause_short",
                "audio.noise_surface.tx.setup_waiting",
                "audio.noise_surface.tx.setup_rename_undone",
                "audio.noise_surface.tx.setup_rename_half",
                "audio.noise_surface.tx.active.cannot_run",
                "audio.noise_surface.tx.active.at_unkey",
                "audio.noise_surface.tx.active.held",
                "audio.noise_surface.tx.preset_part",
                "audio.noise_surface.tx.phrase_settings",
                "audio.noise_surface.tx.phrase_gate",
                // Track H2 repair round 2.
                "audio.noise_surface.tx.phrase_engine_choice",
                // Track H2 words round: the four source changes Codex found.
                "audio.noise_surface.tx.lever_model",
                "audio.noise_surface.tx.no_engine_yet",
                "audio.noise_layer.tx.switches_only",
                "audio.noise_help.setups.rename",
                // Track H2 split: PC audio refused to start because the previous audio server has not finished (placeholder for Codex).
                "audio.pc_audio.previous_still_ending",
                // Track H2 bench round: one notice for both slots, and the setups' confirmation question (placeholders for Codex).
                "audio.denoise.tx.fell_back_both",
                "audio.noise_setups.confirm_question",
                "audio.noise_surface.preset_what.tx_noise",
                "audio.noise_surface.preset_what.rx_tx_noise",
                "audio.noise_surface.preset_what.tx_noise_chain",
                "audio.noise_surface.preset_what.everything",
                "audio.noise_surface.tx.no_presets",
                "audio.noise_presets.include_tx_noise",
                "audio.noise_help.presets.include_tx_noise",
                "audio.noise_menu.tx.say_active",
                "audio.noise_menu.tx.noise_reduction",
                "audio.noise_menu.tx.settings_on_home",
                "audio.noise_menu.tx.gate",
                "audio.noise_menu.tx.gate_on",
                "audio.noise_menu.tx.setups",
                "audio.noise_menu.tx.setup_save",
                "audio.noise_menu.tx.setup_manage",
                "audio.noise_setups.save_title",
                "audio.noise_setups.name_label",
                "audio.noise_setups.name",
                "audio.noise_setups.save_button",
                "audio.noise_setups.save",
                "audio.noise_setups.cancel_button",
                "audio.noise_setups.cancel",
                "audio.noise_setups.need_name",
                "audio.noise_setups.replace_confirm",
                "audio.noise_setups.manage_title",
                "audio.noise_setups.list_label",
                "audio.noise_setups.list",
                "audio.noise_setups.apply_button",
                "audio.noise_setups.apply",
                "audio.noise_setups.rename_button",
                "audio.noise_setups.rename",
                "audio.noise_setups.delete_button",
                "audio.noise_setups.delete",
                "audio.noise_setups.copy_button",
                "audio.noise_setups.copy",
                "audio.noise_setups.close_button",
                "audio.noise_setups.close",
                "audio.noise_setups.noun",
                "audio.noise_setups.delete_confirm",
                "audio.noise_setups.no_other_radios",
                "audio.noise_setups.copy_replace_confirm",
                "audio.noise_setups.copy_title",
                "audio.noise_setups.copy_list_label",
                "audio.noise_setups.copy_list",
                "audio.noise_help.setups.name",
                "audio.noise_home.tx.active",
                "audio.noise_home.tx.side",
                "audio.noise_home.tx.side_spectral",
                "audio.noise_home.tx.side_neural",
                "audio.noise_home.tx.engine",
                "audio.noise_home.tx.on",
                "audio.noise_home.tx.advanced",
                "audio.noise_home.tx.gate_on",
                "audio.noise_home.tx.gate_advanced",
                "audio.noise_home.tx.gate_auto",
                "audio.noise_home.tx.listen",
                "audio.noise_home.tx.setup",
                "audio.noise_home.tx.setup_none",
                "audio.noise_home.tx.save_setup",
                "audio.noise_home.tx.gate_defaults",
                "audio.noise_help.tx_home.active",
                "audio.noise_help.tx_home.side",
                "audio.noise_help.tx_home.engine",
                "audio.noise_help.tx_home.on",
                "audio.noise_help.tx_home.advanced",
                "audio.noise_help.tx_home.delay",
                "audio.noise_help.tx_home.defaults",
                "audio.noise_help.tx_home.favourite",
                "audio.noise_help.tx_home.gate_on",
                "audio.noise_help.tx_home.gate_advanced",
                "audio.noise_help.tx_home.gate_auto",
                "audio.noise_help.tx_home.listen",
                "audio.noise_help.tx_home.setup",
                "audio.noise_help.tx_home.save_setup",
                "audio.noise_help.tx_home.gate_defaults",
                "audio.noise_help.tx_home.gate.margin",
                "audio.noise_help.tx_home.gate.threshold",
                "audio.noise_help.tx_home.gate.attack",
                "audio.noise_help.tx_home.gate.hold",
                "audio.noise_help.tx_home.gate.release",
                "audio.noise_help.tx_home.gate.depth",
                "audio.noise_help.tx_home.gate.monitor_volume",
                "audio.cleanup.door",
                "audio.cleanup.door_help",
                // The tune answer (#447). Draft prose, awaiting Noel.
                "audio.tune.unconfirmed",
                "audio.tune.transmitting_unconfirmed",
                "audio.tune.refused",
                "audio.tune.refused_out_of_band",
                "audio.tune.refused_bad_mode",
                "audio.tune.refused_pa_range",
                "audio.tune.refused_inhibited",
                "audio.tune.refused_rx_only",
                "audio.tune.refused_no_tx_slice",
                "audio.tune.refused_amplifier",
                // Junk box batch 18 (#1225): a tune the Power Genius XL holds
                // off. Codex's words, approved by Noel 2026-11-20.
                "audio.tune.refused_power_amplifier",
                // Repair round 1 (#596, Codex B4): says only what is known; a lost
                // connection cannot show that RF stopped. DRAFT prose, awaiting Noel.
                "connect.drop.transmit_released",
                // Junk box 2026-11-02 rulings round (#861, J3): a mic input left
                // on PC at a disconnect. Noel's own wording (2026-11-06 11:02,
                // 11:03), DRAFT until he hears it assembled.
                "connect.disconnect.mic_left_on",
                "connect.disconnect.mic_left_on_unconfirmed",
                // The same round (#642, J4): a tune that ended elsewhere says the
                // bare frequency it ended on, Noel's ruling; DRAFT until heard.
                "connect.home.frequency_ended_on",
                // Round four (#642, J24): the slice named when it is not yours. DRAFT.
                "connect.home.frequency_ended_on_slice",
                // Round four (#861, J20): Noel's own wording, 2026-11-06 16:34.
                "audio.mic.still_switching_to_pc",
                // Merge prep (#774): Ctrl+F1 on a list names its Delete key. DRAFT.
                "settings.lists.delete_button_default",
                "settings.lists.delete_removes_help",
                // Round four (#642, J28): Noel's own wording at Terse and Chatty
                // (2026-11-06 16:52); Chatty's slot DRAFT for the keyboard audit.
                // And what is said when the radio has not answered: DRAFT prose.
                "settings.tuning.unable_to_tune",
                "settings.tuning.tune_no_answer",
                // Round two (#496, the bench's Fail 3): Settings with no radio
                // says the PTT changes were not saved. Wording by Codex (junk box
                // batch 10 words round): the PTT outcome only, said beside the others.
                "settings.commit.ptt_not_saved",
                // Junk box 2026-11-09 second batch, repair one (#486): the
                // Settings commit's summary when the change-nothing hold refused
                // a radio change in it, said after the hold's sentence for the
                // settings that were saved; and the Audio Workshop's saved
                // microphone setup when its radio half was refused. DRAFT prose.
                // The two settings.commit keys: wording by Codex (junk box batch
                // 10 words round); the Audio Workshop key is still DRAFT.
                "settings.commit.applied_others_spoken",
                "settings.commit.saved_others_spoken",
                "settings.audio.mic_setup_computer_half_applied",
                // Repair two: the advisory's lead when a change was refused, and
                // a saved setup whose computer half applied only in part. DRAFT.
                // The settings.commit lead: wording by Codex (junk box batch 10
                // words round); the Audio Workshop key is still DRAFT.
                "settings.commit.some_items_wait_lead_refused",
                "settings.audio.mic_setup_computer_half_partly",
                // Junk box 2026-11-09 (#517): Page Up and Page Down on the
                // slice row, and Home on the Slice field, say where pan went
                // instead of panning. Noel ruled the disposition 2026-09-21;
                // the wording is the key-ownership design's proposal. DRAFT.
                "settings.pan.moved_to_audio_layer",
                // Junk box 2026-11-09 (#335): no callsign, no transmit. The one
                // sentence every refused key says, at every door and at the
                // radio's keying chokepoints. Worded by Codex 2026-11-11: it
                // names the requirement, not what was or was not transmitted.
                "settings.operators.no_callsign_transmit",
                // Junk box 2026-11-09 (#480): the Audio Workshop's Reset asks
                // before it writes the live transmit chain, as Delete Preset
                // does. DRAFT, awaiting Noel.
                "settings.audio.reset_tx_audio_body",
                "settings.audio.reset_tx_audio_question",
                "settings.audio.reset_tx_audio_title",
                "settings.audio.reset_tx_audio_yes_label",
                // Junk box 2026-11-02 (#642): F names its slice by role when
                // the transmit slice is not the selected one, and the setting
                // that chooses which. DRAFT prose, awaiting Noel.
                "connect.home.frequency_both",
                "connect.home.frequency_selected",
                "connect.home.frequency_transmit",
                // Junk box batch 29 (#564): Home's status line and power field
                // say what is known about why the radio stopped reading as on,
                // shown text only. DRAFT prose.
                "connect.home.status_disconnected",
                "connect.home.status_not_responding",
                "connect.home.status_field_power_off",
                "connect.home.status_field_power_unknown",
                "settings.speech.frequency_key_both",
                "settings.speech.frequency_key_help",
                "settings.speech.frequency_key_label",
                "settings.speech.frequency_key_selected",
                "settings.speech.frequency_key_transmit",
                // Junk box 2026-11-02 (#496): the transmit and receive
                // announcements name their slice, and the switch for it.
                // DRAFT prose, awaiting Noel.
                "audio.ptt.announce_locked_on",
                "audio.ptt.announce_receiving_on",
                "audio.ptt.announce_transmitting_on",
                "settings.ptt.announce_slice_help",
                "settings.ptt.announce_slice_label",
                // Junk box 2026-11-02 (#863): a door that could not say where it
                // would transmit keys nothing, and says so. DRAFT prose.
                "audio.ptt.transmit_slice_not_heard",
                "audio.ptt.transmit_slice_changed",
                "audio.ptt.transmit_frequency_changed",
                // Repair round 3 (#863): the selected slice alone changed. Its
                // own key; its sentence ruled by Noel 2026-11-04 22:20.
                "audio.ptt.selected_slice_changed",
                // Repair round 1 (#863, ruled 2026-11-03): the notice by verbosity and
                // its three-way setting. DRAFT prose, awaiting Noel.
                "audio.ptt.transmit_elsewhere_terse",
                "audio.ptt.transmit_elsewhere",
                // Junk box batch 34 lane A repair round 4: the advance notice
                // before a door keys elsewhere, a future action. DRAFT PROSE.
                "audio.ptt.transmit_elsewhere_before",
                "settings.ptt.transmit_elsewhere_label",
                "settings.ptt.transmit_elsewhere_speak_and_tone",
                "settings.ptt.transmit_elsewhere_tone_only",
                "settings.ptt.transmit_elsewhere_off",
                "settings.ptt.transmit_elsewhere_help",
                // Sprint 49 Track N repair 1: the noise layer's closing sentence when
                // Escape keeps a change made elsewhere. Placeholders for Codex.
                "audio.noise_layer.restored_kept_elsewhere",
                "audio.noise_layer.restored_nothing_kept_elsewhere",
                // Sprint 49 Track N2 words (2026-11-19, Noel's W1, Codex's set A): the two
                // older closing sentences, reworded with their siblings, so classified.
                "audio.noise_layer.restored",
                "audio.noise_layer.restored_nothing",
                // One name (#851, 2026-12-27): said the full or the retired name, reworded, so classified.
                "connect.client.info_unavailable",
                "connect.disconnect.announcement",
                "connect.multiflex.some_unconfirmed",
                "connect.session.greeting",
                "connect.session.greeting_with_version",
                "connect.smartlink.not_in_list_body",
                "connect.smartlink.reach_from_away_body",
                "connect.startup.first_run_license",
                "connect.status.clipboard_title",
                "leader.systemwide.layer_needs_window",
                "leader.windows.program.ours",
                "logging.crash.manifest_title",
                "logging.crash.prompt_intro",
                "logging.crash.prompt_title",
                "logging.crash.saved_speech",
                "settings.ptt.reflected_cut_help",
                "settings.ptt.reflected_cut_off_spoken",
                // Reworded by the JJ Flex naming sweep (#851), so classified.
                "audio.micprofile.create_reason",
                "audio.micprofile.load_reason",
                "connect.dialog.app_error_title",
                "connect.multiflex.disconnect_body",
                "connect.network.confirm_dhcp_body",
                "connect.network.confirm_fixed_body",
                "connect.network.state_automatic",
                "connect.network.state_fixed",
                "connect.smartlink.account.delete_body",
                "connect.smartlink.account.reset_body",
                "connect.smartlink.setup_body",
                "connect.update.helper_handoff",
                "connect.update.installer_running",
                "connect.update.size_initial",
                "connect.update.while_connected_body",
                "logging.capture.start_failed_detail",
                "settings.diagnostics.log_off",
                "settings.guard.refused",
                "settings.profile.cascade_off_confirm_body",
                "settings.profile.cascade_on_confirm_body",
                "settings.profile.change_nothing_off",
                "settings.profile.change_nothing_on_warning",
                "settings.profile.ownership_mine",
                "settings.profile.ownership_someone_elses",
                "settings.profile.ownership_unanswered",
                "settings.profile.saved_change_nothing_off",
                "settings.profile.saved_change_nothing_on",
                "settings.profile.saved_owned_mine",
                "settings.radio.firmware.bypass_done",
                "settings.radio.firmware.differs_from_library",
                "settings.radio.firmware.matches",
                "settings.radio.firmware.send_confirm_body",
                "settings.radio.firmware.sending",
                "settings.radio.firmware.transfer_fault",
                "settings.radio.register.confirm_body",
                "settings.radio.unregister.confirm_body",
                "settings.radio.way_in.set",
                // Junk box 2026-11-06 (#798): a SmartLink connect says what
                // actually happened when the signed-in account's list is empty,
                // and says at once when no saved account lists the radio.
                // DRAFT prose, awaiting Noel.
                "connect.failure.smartlink_lists_no_radios",
                "connect.failure.smartlink_not_on_any_account",
                "connect.failure.smartlink_not_on_any_account_but_local",
                // Junk box 2026-11-06 (#747): one width formatter; the unit
                // travels with the width, so the two filter reports were
                // reworded and classified, and two unit wordings were added.
                // DRAFT prose, awaiting Noel.
                "audio.filter.rx_report",
                "audio.filter.tx_report",
                "settings.filter.width_hertz_words",
                // Junk box 2026-11-06 (#889): RF gain offered as two settings is
                // an RF preamp switch, named by Noel 2026-11-05. DRAFT prose.
                "audio.fields.rf_preamp",
                "audio.fields.rf_preamp_on",
                "audio.fields.rf_preamp_off",
                // Junk box batch 29 (#1291): RF Gain Up or Down before the
                // panadapter has reported its range steps nothing and says so,
                // in answer to the operator's own menu press. DRAFT prose.
                "audio.fields.rf_gain_range_asked",
                // Junk box 2026-11-06 integration (#747): the unit travels
                // with the width from the shared formatter, so Home's receive
                // filter field is one string (it was a Hz and a kHz pair) and
                // the filter calculator's two width strings lost their fixed
                // " Hz". Home's text reads as before; the calculator now
                // shows "2.75 kHz" where it showed "2750 Hz".
                "audio.fields.rx_filter_width",
                "audio.filter.calculator.all_three",
                "audio.filter.calculator.computed_width",
                // Junk box 2026-11-06 rulings round (#748): Alt+Shift with a
                // bracket grabs a filter edge, the double-tap is retired, and
                // edge mode says which edge is held. "Filter edge mode off" is
                // Noel's wording (it replaced "cancelled"). DRAFT prose.
                "settings.filter.edge_held_high",
                "settings.filter.edge_held_low",
                "settings.filter.edge_mode_off",
                "settings.filter.edge_mode_on_high",
                "settings.filter.edge_mode_on_low",
                "settings.filter.edge_refused_high_pull",
                "settings.filter.edge_refused_high_slide",
                "settings.filter.edge_refused_high_squeeze",
                "settings.filter.edge_refused_low_pull",
                "settings.filter.edge_refused_low_slide",
                "settings.filter.edge_refused_low_squeeze",
                "settings.filter.edge_step_high",
                "settings.filter.edge_step_low",
                // Junk box 2026-11-06 rulings round (#888): the one AGC field
                // is labelled for what it is while AGC is off. DRAFT prose.
                "audio.fields.agc_off_gain",
                // Junk box 2026-11-06 rulings round (#747, Noel's ruling J13):
                // a filter readout's width is "2.75 k" at Terse and, since
                // J15, "width 2750 hertz" at Chatty; the layer's two width
                // readouts became ladders so Chatty says the readout. The
                // kilohertz-words unit went with the style nothing used.
                // DRAFT prose.
                "audio.filter_layer.width",
                "audio.filter_layer.tx_width",
                // Round three (J15): "width 2750 hertz" replaced "2750 hertz
                // wide" at Chatty. DRAFT prose.
                "settings.filter.width_named_hertz",
                // Junk box 2026-11-06 rulings round two (#798, Codex B1-R): a
                // connect whose planned account lost its session before the
                // dial is refused, never dialled through another account.
                // DRAFT prose.
                "connect.failure.smartlink_planned_account_dropped",
                // Round four (#747, J15's scope): every filter preset
                // announcement says the name once, then the filter readout.
                // DRAFT prose.
                "settings.filter.preset_said",
                "settings.filter.active_preset_status",
                // Round five (#747, Codex B2): a preset the mode would not
                // take says the filter is unchanged. DRAFT prose.
                "settings.filter.preset_unchanged",
                // Round six (#747): a receive filter write that FlexLib did not
                // take (FM) says the filter is unchanged. DRAFT prose.
                "settings.filter.unchanged",
                // Round seven (#747): a transmit filter write FlexLib did not
                // take says so. DRAFT prose.
                "audio.tx_filter.unchanged",
                // Round eight (#747, Codex F3): a filter write that could not
                // run says so instead of nothing. DRAFT prose.
                "settings.filter.not_written",
                "settings.filter.preset_not_written",
                "audio.tx_filter.not_written",
                // Round ten (#747, Noel's J29): a stored audio preset is said
                // with "preset" after its name and the J15 filter form. DRAFT.
                "audio.preset.announcement",
                "audio.preset.announcement_tuned_for",
                // Round eleven (#747): the transmit filter speaker joins the
                // edges it must cover into one sentence. DRAFT.
                "audio.tx_filter.clause_joiner",
                // Junk box #570 (2026-11-07): the braille status line's short
                // SWR cell when there is no reading, on displays under 80
                // cells. A cell of the display, never spoken on the
                // application's own account: TextOnly. DRAFT PROSE.
                "connect.home.braille_swr_no_reading",
                // Junk box #452 (2026-11-07): the capture headline's coverage
                // sentence, spoken only when readings went missing, as a part
                // of the headline the operator's own stop press asked for. A
                // FRAGMENT of that utterance, so TextOnly (the #777
                // reasoning). DRAFT PROSE.
                "audio.qso.coverage_gaps",
                // Junk box 2026-11-08 (#939): the same sentence for one gap,
                // which says its figure once. Same reasoning. DRAFT PROSE.
                "audio.qso.coverage_gap_once",
                // Junk box #625 (2026-11-07): the drop window, reworded to
                // Noel's approved text of 2026-09-29, so the nine reworded
                // keys leave the freeze list and are classified (#629). The
                // window's body prose, read when focus lands in it and never
                // said on the application's own account: TextOnly, on the
                // connect.ownership.reason reasoning. what_plain and the two
                // not-recording endings are DRAFTS; the rest are approved.
                "logging.capture.dropped.saved",
                "logging.capture.dropped.saved_tail_uncertain",
                "logging.capture.dropped.tail_uncertain",
                "logging.capture.dropped.tail_uncertain_earlier",
                "logging.capture.dropped.what_named",
                "logging.capture.dropped.what_plain",
                "logging.capture.dropped.what_to_do",
                // Repair round two (2026-11-07): the window's standing-log
                // variants, the complete-capture next steps, and the two
                // not-recording endings split out of the retired combined
                // keys what_to_do_not_recording and what_to_do_stopped_since.
                // Same TextOnly reasoning. All DRAFT PROSE.
                "logging.capture.dropped.ending_not_recording",
                "logging.capture.dropped.ending_stopped_since",
                "logging.capture.dropped.saved_log",
                "logging.capture.dropped.saved_tail_uncertain_log",
                "logging.capture.dropped.tail_uncertain_log",
                "logging.capture.dropped.what_named_log",
                "logging.capture.dropped.what_plain_log",
                "logging.capture.dropped.what_to_do_complete",
                "logging.capture.dropped.what_to_do_log",
                // Junk box #593 (2026-11-07): the frame that carries several
                // alarm warnings in one utterance. A FRAGMENT around the
                // member sentences, which keep their own keys and
                // classification, so TextOnly (the #777 reasoning). DRAFT PROSE.
                "alarms.coalesced",
                // Unified takes part 1: the kind names (ruled) and phrases, and the
                // refusal to detune a playback take. TextOnly: labels and status
                // lines the windows show. Draft wording where not ruled.
                "audio.takes.kind.off_air",
                "audio.takes.kind.radio_recording",
                "audio.takes.kind.looped_back",
                "audio.takes.kind.diagnostic",
                "audio.takes.kind.unknown",
                "audio.takes.kind.damaged",
                "audio.takes.phrase.off_air",
                "audio.takes.phrase.radio_recording",
                "audio.takes.phrase.looped_back",
                "audio.takes.phrase.diagnostic",
                "audio.takes.phrase.unknown",
                "audio.takes.no_detune",
                // Unified takes part 2: the header contract's sentences for mic gain,
                // boost and bias, the compander, the speech processor and the transmit
                // equalizer, and the several-settings warning. Draft prose.
                "audio.takes.setup_mic_gain",
                "audio.takes.setup_mic_boost",
                "audio.takes.setup_mic_bias",
                "audio.takes.setup_compander",
                "audio.takes.setup_processor",
                "audio.takes.setup_eq_switched",
                "audio.takes.setup_eq_bands",
                "audio.takes.setup_eq_bands_off",
                "audio.takes.eq_band",
                "audio.takes.state_on",
                "audio.takes.state_off",
                "audio.takes.state_on_level",
                "audio.takes.state_off_level",
                "audio.takes.and",
                "audio.takes.setup_several",
                // Unified takes part 6: the audio road's comparison sentences. The two
                // mixed-kind sentences follow Noel's ruled structure (2026-11-02 17:31);
                // the rest are draft prose.
                "audio.takes.mixed_tone_only",
                "audio.takes.mixed_nothing_fair",
                "audio.takes.level_withheld_boundary",
                "audio.takes.level_withheld_transport",
                "audio.takes.level_withheld_slice_volume",
                "audio.takes.level_withheld_receive_chain",
                "audio.takes.tone_same",
                "audio.takes.tone_changed",
                "audio.takes.level_and_tone",
                "audio.takes.level_same_tone",
                "audio.takes.setup_radio",
                "audio.takes.refused_kind",
                "audio.takes.refused_source_unknown",
                "audio.takes.refused_mode",
                "audio.takes.refused_tx_antenna",
                "audio.takes.refused_receive_antenna",
                "audio.takes.refused_radio",
                "audio.takes.refused_too_little",
                "audio.takes.refused_unreadable",
                // Unified takes part 7: the Play takes window and its rows, details,
                // actions, refusals and Ctrl+F1 lines, and Check your audio's door to it.
                // Draft prose.
                "audio.takes.row",
                "audio.takes.row_member",
                "audio.takes.row_no_test",
                "audio.takes.row_note",
                "audio.takes.row_damaged",
                "audio.takes.unknown_radio",
                "audio.takes.when_unknown",
                "audio.takes.show_all",
                "audio.takes.details_made",
                "audio.takes.details_state",
                "audio.takes.details_reason",
                "audio.takes.details_provenance",
                "audio.takes.details_boundary_unverified",
                "audio.takes.details_no_figures",
                "audio.takes.details_figures",
                "audio.takes.details_splatter",
                "audio.takes.title",
                "audio.takes.description",
                "audio.takes.show_label",
                "audio.takes.list",
                "audio.takes.empty",
                "audio.takes.unreadable",
                "audio.takes.cannot_read",
                "audio.takes.play",
                "audio.takes.choose_first",
                "audio.takes.compare",
                "audio.takes.details",
                "audio.takes.save_wav",
                "audio.takes.save_flac",
                "audio.takes.delete",
                "audio.takes.note_label",
                "audio.takes.save_note",
                "audio.takes.test_name_label",
                "audio.takes.rename",
                "audio.takes.close",
                "audio.takes.chosen",
                "audio.takes.compare_none",
                "audio.takes.compare_same",
                "audio.takes.note_saved",
                "audio.takes.renamed",
                "audio.takes.rename_empty",
                "audio.takes.rename_too_long",
                "audio.takes.rename_taken",
                "audio.takes.rename_unknown",
                "audio.takes.saved_copy",
                "audio.takes.save_failed",
                "audio.takes.delete_title",
                "audio.takes.delete_message",
                "audio.takes.delete_question",
                "audio.takes.delete_yes",
                "audio.takes.delete_no",
                "audio.takes.deleted",
                "audio.takes.delete_refused_owed",
                "audio.takes.delete_refused_unreadable",
                "audio.takes.delete_refused_busy",
                "audio.takes.delete_failed",
                "audio.takes.failed",
                "audio.takes.help.show",
                "audio.takes.help.list",
                "audio.takes.help.play",
                "audio.takes.help.choose_first",
                "audio.takes.help.compare",
                "audio.takes.help.details",
                "audio.takes.help.save_copy",
                "audio.takes.help.delete",
                "audio.takes.help.note",
                "audio.takes.help.rename",
                "audio.takes.help.close",
                "audio.takes.open_button",
                "audio.takes.help.open_button",
                "audio.takes.admission_title",
                "audio.takes.admission_message_one",
                "audio.takes.admission_message_many",
                "audio.takes.admission_what.mic_input",
                "audio.takes.admission_what.pc_microphone",
                "audio.takes.admission_what.mic_profile",
                "audio.takes.admission_what.radio",
                "audio.takes.admission_question",
                "audio.takes.admission_new",
                "audio.takes.admission_add",
                "audio.takes.admission_backed_out",
                "audio.takes.refused_contaminated",
                "audio.takes.details_contaminated",
                "audio.takes.details_playback_muted",
                "audio.takes.not_saved",
                "audio.takes.not_isolated",
                "audio.takes.no_saved_take",
                "audio.takes.help.play_last",
                "audio.takes.needs_computer_audio",
                "audio.takes.save_playback",
                "audio.takes.help.save_playback",
                "audio.takes.tone_same_chosen",
                "audio.takes.tone_changed_chosen",
                "audio.takes.level_and_tone_chosen",
                "audio.takes.level_same_tone_chosen",
                "audio.takes.earlier_session_chosen",
                "audio.takes.earlier_session_this",
                "audio.takes.add_to_test",
                "audio.takes.help.add_to_test",
                "audio.takes.add_to_test_done",
                // Unified takes, round three (5b): a reference reaching its end
                // ends the transmission (Noel, 2026-11-04), so the finished
                // sentence no longer says the microphone is back; reworded, it
                // leaves the legacy manifest. Today's wording moves to a key of
                // its own for a transmission the app does not hold, and the two
                // users of the transmit file player refuse each other.
                "audio.reference.finished",
                "audio.check.reference_already_armed",
                "audio.check.send_already_playing",
                // Unified takes, round four (part 6): the finished sentence and
                // its push to talk form are Noel's ruled ladders (2026-11-05),
                // the "microphone is back" key is gone because nothing hands the
                // microphone back at a reference's end any more, and an arm
                // during the silence after a pass refuses.
                "audio.reference.finished_release_ptt",
                "audio.check.reference_end_silence_held",
                // Round five (7d, 7e): a send, or the Fixer's injected stage,
                // refused during the silence after a reference's end.
                "audio.check.reference_end_silence_busy",
                "audio.check.fixer_reference_in_the_way",
                // Part 7n-1 (task 903, ruled C6): Play's refusal names whose key is up,
                // replacing the legacy audio.check.still_transmitting.
                "audio.check.play_after_check",
                "audio.check.play_after_transmit",
                // Part 7n-2 (task 904, ruled C5): the radio still transmitting after
                // the app let go, an audio check's form and the general one; they
                // replace Track A fix round 2's draft, audio.check.escape_radio_still_transmitting.
                "audio.check.radio_still_transmitting",
                "audio.ptt.radio_still_transmitting",
                // #999: the radio's slice recordings, shown, warned about and backed up.
                // Every one is a PLACEHOLDER: Codex writes (Noel's ruling 2026-11-07,
                // Claude writes no user-facing wording). The not-backed-up warning's
                // opening line is Noel's own draft, verbatim, still for Codex and Noel.
                "audio.takes.kind.slice_recording",
                "audio.takes.phrase.slice_recording",
                "audio.takes.refused_slice_recording",
                "audio.takes.backup.started",
                "audio.takes.backup.done",
                "audio.takes.backup.nothing",
                "audio.takes.backup.transmitting",
                "audio.takes.backup.busy",
                "audio.takes.backup.slice_busy",
                "audio.takes.backup.stopped",
                "audio.takes.backup.incomplete",
                "audio.takes.backup.changed",
                "audio.takes.backup.needs_computer_audio",
                "audio.takes.backup.failed",
                "audio.recorder.overwrite.title",
                "audio.recorder.overwrite.opening_not_backed_up",
                "audio.recorder.overwrite.opening_backed_up",
                "audio.recorder.overwrite.detail_not_backed_up",
                "audio.recorder.overwrite.detail_backed_up",
                "audio.recorder.overwrite.record",
                "audio.recorder.overwrite.back_up_first",
                "audio.recorder.overwrite.cancel",
                "audio.recorder.overwrite.dont_show",
                "audio.recorder.overwrite.help.record",
                "audio.recorder.overwrite.help.back_up_first",
                "audio.recorder.overwrite.help.cancel",
                "audio.recorder.overwrite.help.dont_show",
                "audio.recorder.listen_refused_transmitting",
                "audio.recorder.overwrite.setting",
                "audio.recorder.overwrite.setting_help",
                "audio.recorder.overwrite.setting_applies_to",
                "audio.recorder.overwrite.setting_applies_next",
                "audio.takes.slice_row",
                "audio.takes.slice_made",
                "audio.takes.slice_made_at",
                "audio.takes.slice_made_check",
                "audio.takes.slice_made_check_at",
                "audio.takes.slice_made_outside",
                "audio.takes.slice_backed_up",
                "audio.takes.slice_not_backed_up",
                "audio.takes.back_up",
                "audio.takes.stop_backup",
                "audio.takes.help.back_up",
                "audio.takes.help.slice_play",
                // #1040: Check your audio did not start because Back up first did not
                // finish. A PLACEHOLDER: Codex writes it; classified when written.
                "audio.check.not_started_backup_unfinished",
                // Junk box batch 17 (#1044): a slice recording did not start
                // because Back up first did not finish. Approved by Noel 2026-11-21.
                "audio.recorder.not_started_backup_unfinished",
                // Junk box #879 (2026-11-11): the keyer speed field on the Tuning
                // tab. The label is Noel's; the rest are worded by Codex.
                "settings.keyer.speed_label",
                "settings.keyer.speed_help",
                "settings.keyer.speed_out_of_range",
                "settings.keyer.speed_waits_for_radio",
                "settings.keyer.speed_not_this_radio",
                "settings.keyer.speed_ownership_unknown",
                "settings.keyer.speed_not_saved",
                // Junk box #979 (2026-11-11): one switch for the word hertz on
                // spoken filter widths. Worded by Codex.
                "settings.filter.width_named",
                "settings.filter.units_label",
                "settings.filter.units_help",
                // Junk box #776 (2026-11-11): the silenced-messages label for the
                // station save's explanation. Worded by Codex.
                "settings.silenced.station_save",
                // Junk box #609 (2026-11-11): the equalizer's one line. Worded by Codex.
                "audio.eq.changes_live",
                // Junk box #1020 (2026-11-11): a held push to talk's own warnings
                // and limit outcome, worded by Codex; the lock keeps its own.
                "audio.ptt.hold_limit_approaching",
                "audio.ptt.hold_limit_soon",
                "audio.ptt.hold_limit_ending",
                "audio.ptt.hold_limit_released",
                // Junk box words round, batches 5 to 7 (2026-11-11): reworded
                // by Codex, so they leave the manifest and are classified. The
                // microphone-open failure is said by its own direct caller,
                // which owns its delivery: TextOnly, like its tone sibling
                // above. The silenced-messages label names the SmartLink radio
                // list problem notice by its title: shown text, TextOnly.
                "audio.mic.could_not_open",
                "settings.silenced.register",
                // Junk box #1136 (2026-11-18, batch 14): the ATU switch is
                // automatic or bypassed, and a change the tuner refused says
                // so. Worded by Codex, approved by Noel 2026-11-19.
                "settings.atu.mode_automatic",
                "settings.atu.mode_bypassed",
                "settings.atu.refused_while_tuning",
                "settings.atu.did_not_change",
                // Junk box #773 (2026-11-18, batch 14): moving a tracking
                // notch, the frequency box's spoken label and its typed-entry
                // refusal. The label is Codex's; the refusal is Noel's own, a
                // chatty and terse ladder, approved 2026-11-19.
                "audio.tnf.frequency_label",
                "audio.tnf.frequency_invalid",
                // Junk box #960 (batch 14 repair round 3): a Filter preset row
                // built for another mode's list refuses. Noel's own words, 2026-11-19.
                "audio.filter.preset_list_changed",
                // Junk box #1173 (2026-11-19, batch 15): the TX band lockout's
                // refusal, shared by push to talk, the lock and voice messages.
                // Codex's words with Noel's edit, approved 2026-11-19.
                "audio.ptt.blocked_by_license",
                // Junk box batch 16 (2026-11-19), approved by Noel 2026-11-21:
                // #1204, an update whose exit the operator cancelled.
                "connect.update.exit_cancelled",
                // Repair 1: Settings could not apply its edits, so nothing launched.
                "connect.update.settings_need_fixing",
                // #1195, an added or edited operator that could not be saved.
                "settings.operator.not_saved",
                // Junk box batch 20 (2026-11-22), #1253: an operator file that
                // could not be read at start-up, and one that is read-only.
                // Codex's words with Noel's edits, approved 2026-11-23.
                "settings.operator.not_loaded",
                "settings.operator.read_only",
                // Repair 2: a Delete that could not remove the file says so,
                // for any reason. Approved by Noel 2026-11-23.
                "settings.operator.delete_failed",
                // #1189 item 2, a typed notch frequency outside the range a notch can go.
                "settings.tnf.frequency_out_of_range",
                // Junk box #1172 (2026-11-19, the 60 m table to the FCC's 2026
                // rule): the segment carries phone now, so "digital" was
                // untrue. Approved by Noel 2026-11-21.
                "connect.home.sixty_meter_digital",
                "settings.band.digital_segment",
                // Junk box batch 21 (2026-11-23), #1249: a 60 m channel stop
                // whose mode changes says the channel and dial, then the mode
                // request's own clause. DRAFT words, for Codex.
                "connect.home.sixty_meter_channel_arriving",
                // Junk box batch 28 (2026-11-24), #1306: the callsign check
                // becomes the operator's choice. DRAFT words, for Codex.
                "settings.license.require_callsign_label",
                "settings.license.require_callsign_help",
                // ...and the way out from a refusal: Check your audio's own
                // sentence, its button, and the button's answers. DRAFT.
                "settings.operators.no_callsign_check_your_audio",
                "settings.operators.callsign_check_off_button",
                "settings.operators.callsign_check_off_help",
                "settings.operators.callsign_check_turned_off",
                "settings.operators.callsign_check_off_not_saved",
                // ...and the startup reminder when no callsign is set, with its
                // line in Messages You Have Silenced. DRAFT.
                "connect.startup.no_callsign_reminder_title",
                "connect.startup.no_callsign_reminder_body",
                "settings.silenced.no_callsign_reminder",
                // Junk box batch 31 (2026-11-26), #1282: the band table's
                // SSB-only division (28.3 to 28.5 MHz, Novice and Technician). DRAFT.
                "settings.band.mode_ssb",
                // ...and #1393: the Band Plans picker's one phone choice. Codex's words, approved by Noel 2026-12-13.
                "settings.band.filter_phone",
                // ...and #1309: Novice and Advanced offered, held but no longer issued. Words approved by Noel 2026-12-11.
                "settings.license.class_advanced_held",
                "settings.license.class_novice_held",
                // ...and #1312: every band's spoken name, and two Band Plans mode words. Words approved by Noel 2026-12-11.
                "settings.band.name_2200m",
                "settings.band.name_630m",
                "settings.band.name_2m",
                "settings.band.name_125m",
                "settings.band.name_70cm",
                "settings.band.name_33cm",
                "settings.band.name_23cm",
                "settings.band.name_13cm",
                "settings.band.name_9cm",
                "settings.band.name_5cm",
                "settings.band.name_3cm",
                "settings.band.name_1_2cm",
                "settings.band.name_6mm",
                "settings.band.name_4mm",
                "settings.band.name_2_5mm",
                "settings.band.name_2mm",
                "settings.band.name_1mm",
                "settings.band.name_above_275ghz",
                "settings.band.mode_mcw",
                "settings.band.mode_60m_data",
                // ...and the two templates that put "band" before the band above
                // 275 gigahertz's name (item 23 of the words approved 2026-12-11).
                "settings.band.entering_band_first",
                "settings.band.jump_band_first",
                // ...and #1415: the band notice reads "Entering the 10 meter band".
                // Ruled by Noel 2026-12-15 13:01 (junk box batch 34).
                "settings.band.entering",
                // ...and #1310: the lockout refusing a mode. Words approved by Noel 2026-12-11.
                "audio.ptt.blocked_by_license_mode",
                // ...and #1161: the 60 m rules' refusals, and its checkbox. Words approved by
                // Noel 2026-12-11, the refusals as reworded after his answers of that night.
                "audio.ptt.blocked_sixty_meter_dial",
                // repair 1: the channel and too-wide-mode refusals replace the old mode one.
                "audio.ptt.blocked_sixty_meter_channel_mode",
                "audio.ptt.blocked_sixty_meter_too_wide_mode",
                "audio.ptt.blocked_sixty_meter_emission",
                // repair 1: an emission refusal that rests on an estimate says so.
                "audio.ptt.blocked_sixty_meter_cw_edge",
                "audio.ptt.blocked_sixty_meter_filter_assumed",
                "audio.ptt.blocked_sixty_meter_outside",
                "audio.ptt.blocked_by_both",
                "settings.license.enforce_tx_rules_label",
                "settings.license.enforce_tx_rules_help",
                // ...and TX band lockout's Ctrl+F1 text, which it never had
                // (#1358; item 22 of the words approved 2026-12-11).
                "settings.license.tx_lockout_help",
                // ...and #1307: VOX or break-in refused by the transmit rules. Words approved by Noel 2026-12-11.
                "audio.ptt.vox_stays_off",
                "audio.ptt.break_in_stays_off",
                // ...and #1307 repair 5 (J3): the Fix tool's transmit rules
                // question into a declared dummy load. Words approved by Noel
                // 2026-12-11, the title and power line as reworded after his answers.
                "audio.fixer.rules_question_title",
                "audio.fixer.rules_question",
                "audio.fixer.rules_question_power",
                "audio.fixer.rules_question_power_unread",
                "audio.fixer.rules_question_yes",
                "audio.fixer.rules_question_yes_help",
                "audio.fixer.rules_question_no",
                "audio.fixer.rules_question_no_help",
                // ...and #1307 repair 6: a declined question refuses the check.
                // Words approved by Noel 2026-12-11.
                "audio.fixer.rules_question_declined",
                // ...and #1161 (junk box batch 34 lane B): what the transmit
                // power hold says.
                "audio.transmit_hold.lowered",
                "audio.transmit_hold.lowered_rule",
                "audio.transmit_hold.lowered_floor",
                "audio.transmit_hold.put_back",
                "audio.transmit_hold.put_back_both",
                "audio.transmit_hold.cannot_hold",
                "audio.transmit_hold.gave_up",
                "audio.transmit_hold.dummy_load_at",
                "audio.transmit_hold.dummy_load_power_at",
                "audio.transmit_hold.dummy_load_power_unknown",
                "audio.transmit_hold.power_transmit",
                "audio.transmit_hold.power_tune",
                "audio.transmit_hold.power_both",
                "audio.transmit_hold.place_channels",
                "audio.transmit_hold.place_segment",
                "audio.transmit_hold.place_sixty",
                "audio.transmit_hold.place_thirty",
                "audio.transmit_hold.place_class",
                "audio.transmit_hold.watts",
                "audio.transmit_hold.one_watt",
                "audio.transmit_hold.no_rf",
                "audio.transmit_hold.limit_zero",
                "audio.transmit_hold.filter_narrowed",
                "audio.transmit_hold.filter_put_back",
                "audio.transmit_hold.filter_widened",
                "audio.transmit_hold.filter_not_taken",
                "audio.transmit_hold.filter_cannot_hold",
                "audio.transmit_hold.filter_gave_up",
                "audio.transmit_hold.filter_transmit",
                "audio.transmit_hold.filter_receive",
                "audio.transmit_hold.filter_both",
                "audio.transmit_hold.dummy_load_floor",
                "audio.transmit_hold.dummy_load_floor_limit",
                "audio.ptt.blocked_sixty_meter_power",
                "audio.ptt.blocked_thirty_meter_power",
                "audio.ptt.blocked_by_license_power",
                "audio.transmit_hold.field_refused",
                "audio.transmit_hold.field_refused_rule",
                "audio.transmit_hold.field_refused_floor",
                "audio.transmit_hold.field_refused_dummy_load",
                "audio.transmit_hold.field_refused_dummy_load_not_held",
                "audio.transmit_hold.field_refused_floor_not_held",
                "audio.transmit_hold.field_refused_dummy_load_unconfirmed",
                "audio.transmit_hold.field_refused_floor_unconfirmed",
                "audio.transmit_hold.filter_not_answered",
                "audio.tune.refused_tuned_too_far",
                "audio.tune.refused_rca_request",
                "audio.tune.refused_acc_request",
                "audio.transmit_answer.refused_tuned_too_far",
                "audio.transmit_answer.refused_rca_request",
                "audio.transmit_answer.refused_acc_request",
                "audio.transmit_hold.field_reason_place",
                "audio.transmit_hold.field_reason_dummy_load",
                "audio.transmit_hold.field_at_cap",
                "audio.transmit_hold.field_above_cap",
                // ...and #1161 B2 piece 7: the amplifier note. DRAFT.
                "audio.transmit_hold.amplifier_note",
                // ...and #1418 F4 and the transmit form (#1161 B2 pieces 8a, 8b). DRAFT.
                "audio.tune.refused_sixty_dial",
                "audio.tune.refused_sixty_channel_mode",
                "audio.tune.refused_sixty_too_wide_mode",
                "audio.tune.refused_sixty_emission",
                "audio.tune.refused_sixty_cw_edge",
                "audio.tune.refused_sixty_filter_assumed",
                "audio.tune.refused_sixty_outside",
                "audio.transmit_answer.unconfirmed",
                "audio.transmit_answer.transmitting_unconfirmed",
                "audio.transmit_answer.refused",
                "audio.transmit_answer.refused_out_of_band",
                "audio.transmit_answer.refused_bad_mode",
                "audio.transmit_answer.refused_pa_range",
                "audio.transmit_answer.refused_inhibited",
                "audio.transmit_answer.refused_rx_only",
                "audio.transmit_answer.refused_no_tx_slice",
                "audio.transmit_answer.refused_amplifier",
                "audio.transmit_answer.refused_power_amplifier",
                "audio.transmit_answer.refused_sixty_dial",
                "audio.transmit_answer.refused_sixty_channel_mode",
                "audio.transmit_answer.refused_sixty_too_wide_mode",
                "audio.transmit_answer.refused_sixty_emission",
                "audio.transmit_answer.refused_sixty_cw_edge",
                "audio.transmit_answer.refused_sixty_filter_assumed",
                "audio.transmit_answer.refused_sixty_outside",
                // ...and #1161 B2 piece 6: the off switch on the License tab, and
                // the 60 m figures on the Per-radio settings tab. DRAFT.
                "settings.license.say_transmit_hold_label",
                "settings.license.say_transmit_hold_help",
                "settings.profile.sixty_power_group",
                "settings.profile.sixty_power_intro",
                "settings.profile.sixty_power_channels_label",
                "settings.profile.sixty_power_channels_name",
                "settings.profile.sixty_power_channels_help",
                "settings.profile.sixty_power_segment_label",
                "settings.profile.sixty_power_segment_name",
                "settings.profile.sixty_power_segment_help",
                "settings.profile.sixty_power_part97_button",
                "settings.profile.sixty_power_part97_help",
                "settings.profile.sixty_power_part97_done",
                "settings.profile.sixty_power_invalid",
                "settings.profile.sixty_power_invalid_spoken",
                "settings.profile.sixty_power_saved",
                "settings.profile.sixty_power_saved_queued",
                "settings.profile.sixty_power_no_limit",
                "settings.profile.sixty_power_below_floor",
                // ...and #1390 (lane B repair round 8): the Transmit menu's Dummy
                // Load receipt no longer claims the power is zero. DRAFT.
                "settings.dummy_load.on",
                // ...and #1449 (lane B repair round 9): the receipt for turning it
                // off no longer claims a power it read before the put-back. DRAFT.
                "settings.dummy_load.off",
                // ...and #1161 (lane B repair round 9): a power setting said as a
                // percent where its watts are not known. DRAFT.
                "audio.transmit_hold.percent",
                // ...and #1418 (lane B repair round 10, J1): Tune refused on 60 m when
                // its carrier would fall outside every channel and the segment. DRAFT.
                "audio.ptt.blocked_sixty_meter_tune_outside",
                // ...and #1233 (junk box batch 32 lane B): the account switch's
                // landing line, and Cancel's name in the accounts window opened
                // from Connect to Radio. Words approved by Noel 2026-12-11, the
                // landing line as reworded after his answers (the account first).
                "connect.selector.switch_landed_none",
                "connect.selector.switch_landed_one",
                "connect.selector.switch_landed_many",
                "connect.smartlink.account.cancel_back_to_connect_name",
                // ...and #1387 (junk box batch 33 lane D): a SmartLink pass
                // whose radio list never came.
                "connect.selector.remote_list_not_arrived",
                // Junk box batch 32 (2026-12-11), #1288: Home's Offset field
                // sets the transmit offset; it says the direction and the size.
                // Words approved by Noel 2026-12-11.
                "settings.offset.off",
                "settings.offset.set",
                "settings.offset.size_cancelled",
                "settings.offset.size_not_set",
                "settings.offset.size_refused",
                "settings.offset.size_set_simplex",
                "settings.offset.word_minus",
                "settings.offset.word_plus",
                "settings.offset.speak_in_label",
                "settings.offset.speak_in_kilohertz",
                "settings.offset.speak_in_megahertz",
                "settings.offset.unit_kilohertz",
                "settings.offset.unit_megahertz",
                // ...and repair 7: a sixth digit, Enter with nothing typed, and a
                // write the app could not hand to the radio. Codex's words,
                // approved by Noel 2026-12-11.
                "settings.offset.size_digit_limit",
                "settings.offset.size_entry_required",
                "settings.offset.write_unavailable",
                // 4.3 repair 3 (2026-12-27), #1547: which slice is active and which
                // transmits, with split. Ruled shapes, for Codex to settle.
                "settings.slice.active_at",
                "settings.slice.at_frequency",
                "settings.slice.split_transmit_on",
                "settings.slice.transceive_at",
                "settings.slice.transmit_at",
                // #890: what Alt+Z did in CW.
                "settings.zerobeat.moved",
                "settings.zerobeat.no_change_reported",
                "settings.zerobeat.nothing_found",
                "settings.zerobeat.refused",
                "settings.split.on_both_sides",
                // Junk box batch 34 (2026-12-15), #1364: a CW message key that
                // would send nothing says so instead of "Sending". DRAFT.
                "settings.cw.not_sent_break_in_off",
                "audio.tune.cw_message_wont_go_out",
                // Repair round 1 (2026-12-16): the cause is the transmit slice,
                // not break-in. DRAFT.
                "settings.cw.not_sent_transmit_slice_not_cw",
                "settings.cw.not_sent_no_transmit_slice",
                // #1145, receive-audio track 2026-11-18: a PC-audio stream that
                // died, restarted or given up. Draft prose, awaiting Noel.
                "audio.pc_audio.mic_stream_restarted",
                "audio.pc_audio.mic_stream_gave_up",
                "audio.pc_audio.speaker_stream_restarted",
                "audio.pc_audio.speaker_stream_gave_up",
                // Sprint 49 Track Q (#262): the audition in Check your audio. Placeholders
                // for Codex, every one "delivery": null.
                "audio.check.method.audition",
                "audio.check.status.audition",
                "audio.check.about.audition",
                "audio.audition.idle",
                "audio.audition.recording",
                // Sprint 49 Track Q3: "Recording", Noel's word (ruled 2026-11-19 20:26), said in full before the microphone opens.
                "audio.audition.recording_now",
                // Track Q3 repair 1: "Recording" not heard in full, so nothing opened. DRAFT PROSE, for Codex.
                "audio.audition.recording_not_heard",
                "audio.audition.another_recording",
                // Sprint 49 Track Q2 repair 2: a radio playback that would not stop keeps the take shut.
                "audio.audition.not_quiet",
                "audio.audition.unreadable",
                "audio.audition.verdict.too_short",
                "audio.audition.verdict.no_speech",
                "audio.audition.verdict.heard",
                "audio.audition.verdict.chain_not_connected",
                "audio.audition.verdict.change",
                "audio.audition.verdict.gate_off",
                "audio.audition.verdict.threshold",
                "audio.audition.verdict.threshold_unknown",
                "audio.audition.verdict.not_level_matched",
                // Track Q repair 1: why there is no change when the aligned comparison cannot measure.
                "audio.audition.verdict.no_comparison_too_short",
                "audio.audition.verdict.no_comparison_no_speech",
                "audio.audition.verdict.no_comparison_nothing_came_out",
                "audio.audition.fault.never_opens",
                "audio.audition.fault.never_closes",
                "audio.audition.fault.chatters",
                "audio.audition.fault.clips_first_syllable",
                "audio.audition.play.cleaned",
                "audio.audition.play.raw",
                "audio.audition.play.removed",
                "audio.audition.play_help.cleaned",
                "audio.audition.play_help.raw",
                "audio.audition.play_help.removed",
                "audio.audition.playing.cleaned",
                "audio.audition.playing.raw",
                "audio.audition.playing.removed",
                "audio.audition.stop_playing",
                "audio.audition.keep",
                "audio.audition.keep_help",
                "audio.audition.kept",
                "audio.audition.keep_failed",
                // Sprint 49 Track Q phase B: the verdict's new clauses (where the threshold came from, the live gate's figure, the transmit mode, nothing on). DRAFT PROSE, for Codex.
                "audio.audition.verdict.threshold_from_take",
                "audio.audition.verdict.threshold_from_live",
                "audio.audition.verdict.threshold_default",
                "audio.audition.verdict.threshold_by_hand",
                "audio.audition.verdict.live_threshold",
                "audio.audition.verdict.live_not_measured",
                "audio.audition.verdict.mode_stands_aside",
                "audio.audition.verdict.nothing_on",
                // Sprint 49 Track Q phase B: why the twin of the transmit chain could not render. DRAFT PROSE, for Codex.
                "audio.audition.verdict.wrong_rate",
                "audio.audition.verdict.engine_unavailable",
                "audio.audition.verdict.engine_not_ready",
                "audio.audition.verdict.engine_failed",
                "audio.audition.verdict.render_incomplete",
                "audio.audition.verdict.render_failed",
                // Sprint 49 Track Q phase B: processing off the window's thread, and Process again. DRAFT PROSE, for Codex.
                "audio.audition.processing",
                "audio.audition.analysis_failed",
                "audio.audition.process_again",
                "audio.audition.process_again_help",
                "audio.countdown.method.audition",
                // Sprint 49 Track I: the downward expander's levers, Learn the room, the
                // de-esser, the parametric equaliser (both sides) and its editor, and the
                // audition's stage names. DRAFT PROSE, for Codex.
                "audio.audition.verdict.stages",
                "audio.audition.stage.noise",
                "audio.audition.stage.expander",
                "audio.audition.stage.gate",
                "audio.audition.stage.eq",
                "audio.audition.stage.deesser",
                "audio.audition.stage.unknown",
                "audio.unit.hertz",
                "audio.noise_surface.tx.gate.strength",
                "audio.noise_surface.tx.gate.strength_ratio",
                "audio.noise_surface.tx.gate.strength_gate",
                "audio.noise_surface.tx.gate.sidechain_low",
                "audio.noise_surface.tx.gate.sidechain_high",
                "audio.noise_surface.tx.gate.lookahead",
                "audio.noise_surface.tx.side_chain_on",
                "audio.noise_surface.tx.side_chain_off",
                "audio.noise_home.tx.side_chain",
                "audio.noise_help.tx_home.side_chain",
                "audio.noise_help.tx_home.gate.strength",
                "audio.noise_help.tx_home.gate.sidechain_low",
                "audio.noise_help.tx_home.gate.sidechain_high",
                "audio.noise_help.tx_home.gate.lookahead",
                "audio.noise_menu.tx.side_chain",
                "audio.noise_menu.tx.learn_room",
                "audio.noise_home.tx.learn_room",
                "audio.noise_help.tx_home.learn_room",
                "audio.noise_surface.tx.learn_started",
                "audio.noise_surface.tx.learn_waits",
                "audio.noise_surface.tx.learn_not_in_mode",
                "audio.noise_surface.tx.learn_no_audio",
                "audio.noise_surface.tx.learn_no_radio",
                "audio.noise_surface.tx.learn_done_auto",
                "audio.noise_surface.tx.learn_done_hand",
                "audio.noise_menu.tx.deesser",
                "audio.noise_menu.tx.deesser_on",
                "audio.noise_home.tx.deesser_on",
                "audio.noise_help.tx_home.deesser_on",
                "audio.noise_help.tx_home.deesser.frequency",
                "audio.noise_help.tx_home.deesser.amount",
                "audio.noise_help.tx_home.deesser.sensitivity",
                "audio.noise_surface.tx.deesser.frequency",
                "audio.noise_surface.tx.deesser.amount",
                "audio.noise_surface.tx.deesser.sensitivity",
                "audio.noise_surface.tx.deesser_on",
                "audio.noise_surface.tx.deesser_off",
                "audio.noise_surface.tx.deesser_clamped",
                "audio.noise_menu.eq",
                "audio.noise_menu.eq_on",
                "audio.noise_menu.eq_edit",
                "audio.noise_menu.eq_say",
                "audio.noise_home.tx.eq_on",
                "audio.noise_home.tx.eq_edit",
                "audio.noise_help.tx_home.eq_on",
                "audio.noise_help.tx_home.eq_edit",
                "audio.noise_help.tx_home.eq_summary",
                "audio.noise_home.eq_on",
                "audio.noise_home.eq_edit",
                "audio.noise_help.home.eq_on",
                "audio.noise_help.home.eq_edit",
                "audio.noise_help.home.eq_summary",
                "audio.eq.side.transmit",
                "audio.eq.side.receive",
                "audio.eq.on",
                "audio.eq.off",
                "audio.eq.preset_loaded",
                "audio.eq.summary_on",
                "audio.eq.summary_off",
                "audio.eq.summary_flat_on",
                "audio.eq.summary_flat_off",
                "audio.eq.band_row",
                "audio.eq.band_row_no_gain",
                "audio.eq.field_value",
                "audio.eq.hertz",
                "audio.eq.kilohertz",
                "audio.eq.decibels",
                "audio.eq.gain_not_used",
                "audio.eq.no_bands",
                "audio.eq.first_band",
                "audio.eq.last_band",
                "audio.eq.band_added",
                "audio.eq.band_removed",
                "audio.eq.band_limit",
                "audio.eq.output_gain",
                "audio.eq.refused",
                "audio.eq.kind.peaking",
                "audio.eq.kind.low_shelf",
                "audio.eq.kind.high_shelf",
                "audio.eq.kind.high_pass",
                "audio.eq.kind.low_pass",
                "audio.eq.kind.notch",
                "audio.eq.kind.unknown",
                "audio.eq.field.kind",
                "audio.eq.field.frequency",
                "audio.eq.field.gain",
                "audio.eq.field.q",
                "audio.eq.preset.flat",
                "audio.eq.preset.presence",
                "audio.eq.preset.low_cut",
                "audio.eq.preset.dx",
                "audio.eq.preset.hiss_cut",
                "audio.eq.preset.rumble_cut",
                "audio.eq.editor.title",
                "audio.eq.editor.side",
                "audio.eq.editor.on",
                "audio.eq.editor.preset",
                "audio.eq.editor.load_preset",
                "audio.eq.editor.bands",
                "audio.eq.editor.add_band",
                "audio.eq.editor.remove_band",
                "audio.eq.editor.output_gain",
                "audio.eq.editor.status",
                "audio.eq.editor.close",
                "audio.eq.editor.cancel",
                "audio.fixer.gate.off",
                "audio.fixer.gate.by_hand",
                "audio.fixer.gate.default",
                "audio.fixer.gate.derived",
                "audio.noise_surface.tx.deesser_transmit_only",
                // Sprint 49 Track I, repair 1: the preset summary's new parts.
                "audio.noise_surface.phrase_eq",
                "audio.noise_surface.tx.phrase_eq",
                "audio.noise_surface.tx.phrase_deesser",
                // Sprint 49 Track I phase 2: WDSP's expander as the expander's mode. DRAFT PROSE, for Codex.
                "audio.expander.tx.wdsp_fell_back",
                "audio.noise_surface.tx.gate.mode",
                "audio.noise_surface.tx.gate.mode_jj",
                "audio.noise_surface.tx.gate.mode_wdsp",
                "audio.noise_surface.tx.gate.mode_wdsp_unavailable",
                "audio.noise_surface.tx.gate.strength_depth",
                "audio.noise_help.tx_home.gate.mode",
                "audio.noise_menu.tx.expander_wdsp",
                // Sprint 49 Track CL (#1278): the compressor, the limiter, their
                // editor, menu and Home rows, the audition's two clauses, and the
                // handoff with the radio's speech processor. All DRAFT PROSE.
                "audio.audition.stage.compressor",
                "audio.audition.stage.limiter",
                "audio.audition.verdict.rendered_at_48k",
                "audio.audition.verdict.compressor_level_matched",
                "audio.unit.dbfs_peak",
                "audio.compressor.ratio_value",
                "audio.compressor.rotator_off",
                "audio.compressor.rotator_stages",
                "audio.compressor.on",
                "audio.compressor.off",
                "audio.compressor.mode_single",
                "audio.compressor.mode_split",
                "audio.compressor.mode_name_single",
                "audio.compressor.mode_name_split",
                "audio.compressor.preset_loaded",
                "audio.compressor.preset_unknown",
                "audio.compressor.preset_none",
                "audio.compressor.preset.plain",
                "audio.compressor.preset.ragchew",
                "audio.compressor.preset.dx",
                "audio.compressor.preset.level",
                "audio.compressor.preset.bass_control",
                "audio.compressor.now_off",
                "audio.compressor.now_not_running",
                "audio.compressor.now",
                "audio.compressor.now_split",
                "audio.compressor.last_over",
                "audio.compressor.lever.threshold",
                "audio.compressor.lever.ratio",
                "audio.compressor.lever.attack",
                "audio.compressor.lever.release",
                "audio.compressor.lever.knee",
                "audio.compressor.lever.makeup",
                "audio.compressor.lever.drive",
                "audio.compressor.lever.rotator",
                "audio.compressor.lever.crossover_low",
                "audio.compressor.lever.crossover_high",
                "audio.compressor.lever.low_threshold",
                "audio.compressor.lever.low_ratio",
                "audio.compressor.lever.low_attack",
                "audio.compressor.lever.low_release",
                "audio.compressor.lever.low_makeup",
                "audio.compressor.lever.mid_threshold",
                "audio.compressor.lever.mid_ratio",
                "audio.compressor.lever.mid_attack",
                "audio.compressor.lever.mid_release",
                "audio.compressor.lever.mid_makeup",
                "audio.compressor.lever.high_threshold",
                "audio.compressor.lever.high_ratio",
                "audio.compressor.lever.high_attack",
                "audio.compressor.lever.high_release",
                "audio.compressor.lever.high_makeup",
                "audio.limiter.on",
                "audio.limiter.off",
                "audio.limiter.now_off",
                "audio.limiter.now_not_running",
                "audio.limiter.now",
                "audio.limiter.last_over_caught",
                "audio.limiter.last_over_clean",
                "audio.limiter.lever.ceiling",
                "audio.limiter.lever.release",
                "audio.limiter.lever.lookahead",
                "audio.processor_handoff.turned_off",
                "audio.processor_handoff.turned_off_shared",
                "audio.processor_handoff.put_back",
                "audio.processor_handoff.put_back_shared",
                "audio.processor_handoff.put_back_at_connect",
                "audio.processor_handoff.still_off_at_connect",
                "audio.processor_handoff.put_back_after_fault",
                "audio.processor_handoff.left_alone_not_yours",
                "audio.processor_handoff.setting_on",
                "audio.processor_handoff.setting_off",
                "audio.noise_surface.tx.phrase_compressor",
                "audio.noise_surface.tx.phrase_limiter",
                "audio.dynamics_menu.compressor",
                "audio.dynamics_menu.compressor_on",
                "audio.dynamics_menu.presets",
                "audio.dynamics_menu.split_band",
                "audio.dynamics_menu.say_compressor",
                "audio.dynamics_menu.handoff",
                "audio.dynamics_menu.edit",
                "audio.dynamics_menu.limiter",
                "audio.dynamics_menu.limiter_on",
                "audio.dynamics_menu.say_limiter",
                "audio.dynamics_home.compressor_on",
                "audio.dynamics_home.preset",
                "audio.dynamics_home.handoff",
                "audio.dynamics_home.limiter_on",
                "audio.dynamics_home.edit",
                "audio.dynamics.editor.title",
                "audio.dynamics.editor.close",
                "audio.dynamics.editor.cancel",
                "audio.dynamics.editor.section_compressor",
                "audio.dynamics.editor.section_split",
                "audio.dynamics.editor.section_low",
                "audio.dynamics.editor.section_mid",
                "audio.dynamics.editor.section_high",
                "audio.dynamics.editor.section_limiter",
                "audio.dynamics.editor.section_status",
                "audio.dynamics.editor.compressor_on",
                "audio.dynamics.editor.limiter_on",
                "audio.dynamics.editor.handoff",
                "audio.dynamics.editor.preset",
                "audio.dynamics.editor.load_preset",
                "audio.dynamics.editor.mode",
                "audio.dynamics.editor.say_compressor",
                "audio.dynamics.editor.say_limiter",
                "audio.dynamics.editor.status",
                "audio.dynamics_help.compressor_on",
                "audio.dynamics_help.preset",
                "audio.dynamics_help.mode",
                "audio.dynamics_help.handoff",
                "audio.dynamics_help.compressor_now",
                "audio.dynamics_help.limiter_on",
                "audio.dynamics_help.limiter_now",
                "audio.dynamics_help.edit",
                "audio.dynamics_help.compressor.threshold",
                "audio.dynamics_help.compressor.ratio",
                "audio.dynamics_help.compressor.attack",
                "audio.dynamics_help.compressor.release",
                "audio.dynamics_help.compressor.knee",
                "audio.dynamics_help.compressor.makeup",
                "audio.dynamics_help.compressor.drive",
                "audio.dynamics_help.compressor.rotator",
                "audio.dynamics_help.compressor.crossover_low",
                "audio.dynamics_help.compressor.crossover_high",
                "audio.dynamics_help.compressor.band_threshold",
                "audio.dynamics_help.compressor.band_ratio",
                "audio.dynamics_help.compressor.band_attack",
                "audio.dynamics_help.compressor.band_release",
                "audio.dynamics_help.compressor.band_makeup",
                "audio.dynamics_help.limiter.ceiling",
                "audio.dynamics_help.limiter.release",
                "audio.dynamics_help.limiter.lookahead",
                // Sprint 49 Track J phase 2 (#736): JJ Clarity's switches, levers,
                // presets, menu, Home rows, editor sections and Ctrl+F1; the
                // suggest pass's window and sentences; the whole-chain summary's
                // new items (#1313). All DRAFT PROSE, for Codex.
                "audio.unit.percent",
                "audio.audition.stage.clarity",
                "audio.noise_surface.tx.active.expander_strength",
                "audio.noise_surface.tx.active.eq",
                "audio.noise_surface.tx.active.deesser",
                "audio.noise_surface.tx.active.clarity_high",
                "audio.noise_surface.tx.active.clarity_low",
                "audio.noise_surface.tx.active.clarity_both",
                "audio.noise_surface.tx.active.clarity_idle",
                "audio.noise_surface.tx.active.compressor",
                "audio.noise_surface.tx.active.compressor_split",
                "audio.noise_surface.tx.active.limiter",
                "audio.noise_surface.tx.phrase_clarity",
                "audio.clarity.on",
                "audio.clarity.off",
                "audio.clarity.band.high",
                "audio.clarity.band.low",
                "audio.clarity.band_on",
                "audio.clarity.band_off",
                "audio.clarity.harmonics.even",
                "audio.clarity.harmonics.odd",
                "audio.clarity.harmonics.both",
                "audio.clarity.harmonics_set",
                "audio.clarity.preset.gentle",
                "audio.clarity.preset.presence",
                "audio.clarity.preset.fuller",
                "audio.clarity.preset.wide",
                "audio.clarity.preset_none",
                "audio.clarity.preset_loaded",
                "audio.clarity.preset_unknown",
                "audio.clarity.now_off",
                "audio.clarity.now_not_running",
                "audio.clarity.now_nothing",
                "audio.clarity.now",
                "audio.clarity.tune_held_high",
                "audio.clarity.tune_held_low",
                "audio.clarity.last_over",
                "audio.clarity.last_over_past_full_scale",
                "audio.clarity.lever.high_mix",
                "audio.clarity.lever.high_tune",
                "audio.clarity.lever.high_drive",
                "audio.clarity.lever.low_mix",
                "audio.clarity.lever.low_tune",
                "audio.clarity.lever.low_drive",
                "audio.clarity_menu.clarity",
                "audio.clarity_menu.on",
                "audio.clarity_menu.suggest",
                "audio.clarity_menu.presets",
                "audio.clarity_menu.high_on",
                "audio.clarity_menu.low_on",
                "audio.clarity_menu.high_harmonics",
                "audio.clarity_menu.low_harmonics",
                "audio.clarity_menu.say_now",
                "audio.clarity_menu.edit",
                "audio.clarity_home.on",
                "audio.clarity_home.suggest",
                "audio.clarity_home.preset",
                "audio.clarity_home.high_on",
                "audio.clarity_home.low_on",
                "audio.clarity_home.edit",
                "audio.clarity.editor.title",
                "audio.clarity.editor.section_clarity",
                "audio.clarity.editor.section_high",
                "audio.clarity.editor.section_low",
                "audio.clarity.editor.on",
                "audio.clarity.editor.preset",
                "audio.clarity.editor.load_preset",
                "audio.clarity.editor.say_now",
                "audio.clarity.editor.high_on",
                "audio.clarity.editor.low_on",
                "audio.clarity.editor.high_harmonics",
                "audio.clarity.editor.low_harmonics",
                "audio.clarity_help.on",
                "audio.clarity_help.suggest",
                "audio.clarity_help.preset",
                "audio.clarity_help.high_on",
                "audio.clarity_help.low_on",
                "audio.clarity_help.high_mix",
                "audio.clarity_help.high_tune",
                "audio.clarity_help.high_drive",
                "audio.clarity_help.high_harmonics",
                "audio.clarity_help.low_mix",
                "audio.clarity_help.low_tune",
                "audio.clarity_help.low_drive",
                "audio.clarity_help.low_harmonics",
                "audio.clarity_help.now",
                "audio.clarity_help.edit",
                "audio.clarity_suggest.title",
                "audio.clarity_suggest.report_label",
                "audio.clarity_suggest.hear_before",
                "audio.clarity_suggest.hear_after",
                "audio.clarity_suggest.keep",
                "audio.clarity_suggest.adjust",
                "audio.clarity_suggest.open_check",
                "audio.clarity_suggest.discard",
                "audio.clarity_suggest.playing_before",
                "audio.clarity_suggest.playing_after",
                "audio.clarity_help.suggest.report",
                "audio.clarity_help.suggest.hear_before",
                "audio.clarity_help.suggest.hear_after",
                "audio.clarity_help.suggest.keep",
                "audio.clarity_help.suggest.adjust",
                "audio.clarity_help.suggest.open_check",
                "audio.clarity_help.suggest.discard",
                "audio.clarity_suggest.working",
                "audio.clarity_suggest.failed",
                "audio.clarity_suggest.refused.no_take",
                "audio.clarity_suggest.refused.not_playable",
                "audio.clarity_suggest.refused.no_clarity_settings",
                "audio.clarity_suggest.refused.no_speech_render",
                "audio.clarity_suggest.refused.too_little_speech",
                "audio.clarity_suggest.refused.passband_holds_no_band",
                "audio.clarity_suggest.refused.no_transmit_filter",
                "audio.clarity_suggest.source_off_air",
                // Track J repair 1 (B2, and the take's own facts): three more drafts.
                "audio.clarity_suggest.measured_take",
                "audio.clarity_suggest.stands_aside",
                "audio.clarity_suggest.no_live_chain",
                "audio.clarity_suggest.source_radio_recorder",
                "audio.clarity_suggest.fact_unknown",
                "audio.clarity_suggest.radio_was",
                "audio.clarity_suggest.brightness.proposed",
                "audio.clarity_suggest.brightness.already_enough",
                "audio.clarity_suggest.brightness.outside_passband",
                "audio.clarity_suggest.brightness.at_most",
                "audio.clarity_suggest.brightness.withdrawn",
                "audio.clarity_suggest.fullness.proposed",
                "audio.clarity_suggest.fullness.already_enough",
                "audio.clarity_suggest.fullness.outside_passband",
                "audio.clarity_suggest.fullness.at_most",
                "audio.clarity_suggest.fullness.withdrawn",
                "audio.clarity_suggest.guard_reduced",
                "audio.clarity_suggest.guard_withdrawn",
                "audio.clarity_suggest.already_past_full_scale",
                "audio.clarity_suggest.recording_needed",
                "audio.clarity_suggest.cannot_render",
                "audio.clarity_suggest.retained_audition",
                "audio.clarity_suggest.retained_recording",
                "audio.clarity_suggest.not_level_matched",
                "audio.clarity_suggest.can_keep",
                "audio.clarity_suggest.can_keep_switches_on",
                "audio.clarity_suggest.nothing_needed",
                "audio.clarity_suggest.changes_nothing",
                "audio.clarity_suggest.kept",
                "audio.clarity_suggest.kept_switched_on",
                "audio.clarity_suggest.next_step",
                // Sprint 49 noise keys (#490, #1252, #1278; ruled 2026-11-26): the radio's
                // own equaliser on Ctrl+E, the transmit-only answers of Ctrl+K, Ctrl+L,
                // Ctrl+P and Shift+Alt+L, and the noise layer's new key list lines.
                // All DRAFT PROSE, for Codex.
                "audio.radio_eq.on",
                "audio.radio_eq.off",
                "audio.radio_eq.fixed_bands",
                "audio.noise_layer.compressor_transmit_only",
                "audio.noise_layer.limiter_transmit_only",
                "audio.noise_layer.handoff_transmit_only",
                "audio.noise_layer.learn_room_transmit_only",
                "audio.noise_layer.row.radio_eq",
                "audio.noise_layer.row.compressor",
                "audio.noise_layer.row.limiter",
                "audio.noise_layer.row.handoff",
                "audio.noise_layer.row.learn_room",
                // Sprint 49 Clarity, 2026-11-26 (#736): the suggest pass's solve says what its
                // brightness offer is expected to lift, and the singular decibel. DRAFT PROSE, for Codex.
                "audio.unit.decibel",
                "audio.clarity_suggest.brightness.cannot_lift",
                "audio.clarity_suggest.brightness.expect",
                "audio.clarity_suggest.brightness.expect_most",
                "audio.clarity_suggest.brightness.expect_guard",
                // Sprint 49 Clarity repair 1, 2026-12-07 (#736, S7): an offer that starts brightness lower names
                // the change, and "cannot lift" says how low it tried. DRAFT PROSE, for Codex.
                "audio.clarity_suggest.brightness.tune_lowered",
                "audio.clarity_suggest.brightness.cannot_lift_lower",
                // Sprint 49 Clarity repair 2, 2026-12-07 (#736, Codex's B2): nothing offered because the peak
                // guard refused a lower starting frequency that could have lifted measurably. DRAFT PROSE, for Codex.
                "audio.clarity_suggest.brightness.lower_refused_by_guard",
                // Sprint 49 Clarity repair 3, 2026-12-07 (#736, Codex's note on recheck 2): the same refusal when
                // brightness is already at the rule's most from the starting frequency first tried. DRAFT PROSE, for Codex.
                "audio.clarity_suggest.brightness.at_most_lower_refused_by_guard",
                // Sprint 49 words, 2026-12-15 (#736, #490, round four "plain first"): the rows round four added,
                // classified with their words: the plain main report's new rows, More details, the expander's
                // reading without a loudness figure and the no-playback rows. fullness.cannot_lift is retired.
                "audio.clarity_suggest.peak_retry_compressor",
                "audio.clarity_suggest.brightness.eq_alternative",
                "audio.clarity_suggest.fullness.eq_alternative",
                "audio.clarity_suggest.filter_new_take",
                "audio.clarity_suggest.brightness.unchecked",
                "audio.clarity_suggest.fullness.unchecked",
                "audio.clarity_suggest.other_live_rate",
                "audio.clarity_suggest.details.brightness.gap",
                "audio.clarity_suggest.details.fullness.gap",
                "audio.clarity_suggest.details.gap_reference",
                "audio.clarity_suggest.details.brightness.proposed",
                "audio.clarity_suggest.details.fullness.proposed",
                "audio.clarity_suggest.details.brightness.unchecked",
                "audio.clarity_suggest.details.fullness.unchecked",
                "audio.clarity_suggest.details.harmonics.even",
                "audio.clarity_suggest.details.harmonics.odd",
                "audio.clarity_suggest.details.harmonics.both",
                "audio.clarity_suggest.details.brightness.expect",
                "audio.clarity_suggest.details.brightness.expect_most",
                "audio.clarity_suggest.details.brightness.expect_guard",
                "audio.clarity_suggest.details.brightness.tune_lowered",
                "audio.clarity_suggest.details.brightness.prediction_scope",
                "audio.clarity_suggest.details.brightness.no_prediction",
                "audio.clarity_suggest.details.fullness.prediction_scope",
                "audio.clarity_suggest.details.brightness.already_enough",
                "audio.clarity_suggest.details.fullness.already_enough",
                "audio.clarity_suggest.details.brightness.outside_passband",
                "audio.clarity_suggest.details.fullness.outside_passband",
                "audio.clarity_suggest.details.filter_edges",
                "audio.clarity_suggest.details.brightness.at_most",
                "audio.clarity_suggest.details.brightness.at_most_settings",
                "audio.clarity_suggest.details.fullness.at_most",
                "audio.clarity_suggest.details.brightness.cannot_lift",
                "audio.clarity_suggest.details.brightness.cannot_lift_lower",
                "audio.clarity_suggest.details.brightness.lower_refused_by_guard",
                "audio.clarity_suggest.details.brightness.at_most_lower_refused_by_guard",
                "audio.clarity_suggest.details.brightness.withdrawn",
                "audio.clarity_suggest.details.brightness.withdrawn_prediction",
                "audio.clarity_suggest.details.fullness.withdrawn",
                "audio.clarity_suggest.details.guard_reduced",
                "audio.clarity_suggest.details.guard_withdrawn",
                "audio.clarity_suggest.details.peak_comparison",
                "audio.clarity_suggest.details.peak_ceiling",
                "audio.clarity_suggest.details.peak_ceiling_off",
                "audio.clarity_suggest.details.already_past_full_scale",
                "audio.clarity_suggest.details.radio_was",
                "audio.clarity_suggest.details.retained_audition",
                "audio.clarity_suggest.details.retained_recording",
                "audio.clarity_suggest.details.no_live_chain",
                "audio.clarity_suggest.details.other_live_rate",
                "audio.clarity_suggest.details.stands_aside",
                "audio.clarity_suggest.details.not_level_matched",
                "audio.clarity_suggest.details.nothing_needed",
                "audio.clarity_suggest.details.refused.no_take",
                "audio.clarity_suggest.details.refused.not_playable",
                "audio.clarity_suggest.details.refused.no_speech_render",
                "audio.clarity_suggest.details.refused.too_little_speech",
                "audio.clarity_suggest.details.refused.passband_holds_no_band",
                "audio.clarity_suggest.details.refused.no_transmit_filter",
                "audio.clarity_suggest.details.recording_needed",
                "audio.clarity_suggest.details.cannot_render.wrong_rate",
                "audio.clarity_suggest.details.cannot_render.engine_unavailable",
                "audio.clarity_suggest.details.cannot_render.engine_not_ready",
                "audio.clarity_suggest.details.cannot_render.engine_failed",
                "audio.clarity_suggest.details.cannot_render.render_incomplete",
                "audio.clarity_suggest.details.cannot_render.render_failed",
                "audio.clarity_suggest.details.failed",
                "audio.clarity_suggest.more_details",
                "audio.clarity_help.suggest.more_details",
                "audio.clarity_help.suggest.details",
                "audio.clarity_suggest.details_label",
                "audio.audition.verdict.threshold_from_take_no_loudness",
                "audio.clarity_suggest.can_keep_without_playback",
                "audio.clarity_suggest.can_keep_switches_on_without_playback",
                // #1539: a band left as it is set starts adding when Keep switches
                // JJ Clarity on. WORDING PLACEHOLDERS, read in the report, never spoken alone.
                "audio.clarity_suggest.brightness.stays_off_with_keep",
                "audio.clarity_suggest.fullness.stays_off_with_keep",
                "audio.clarity_suggest.take_set_differently",
                "audio.clarity_suggest.brightness.already_enough_off",
                "audio.clarity_suggest.fullness.already_enough_off",
                "audio.clarity_suggest.brightness.already_set",
                "audio.clarity_suggest.fullness.already_set",
                "audio.clarity_suggest.brightness.at_most_in_take",
                "audio.clarity_suggest.fullness.at_most_in_take",
                "audio.clarity_suggest.brightness.lower_not_tried",
                "audio.clarity_suggest.details.brightness.tune_lowered_without_playback",
                "audio.clarity_suggest.brightness.tune_lowered_without_playback",
                // #1430 sweep (2026-12-17): the tuning modes went, so the
                // arrival and the Logging-menu stub stop naming a mode, leaving
                // Logging mode no longer names one, and Ctrl+F1 on the
                // Frequency field says the cursor digit and both steps. DRAFT,
                // awaiting Codex's words.
                "connect.home.arrival",
                "connect.home.arrival_no_radio",
                "settings.menu.coming_soon",
                "connect.home.leaving_logging",
                "help.tuning.state_chatty",
                "help.tuning.state_terse",
                "help.tuning.steps_state_chatty",
                "help.tuning.steps_state_terse",
                // #1429 (2026-12-17): the Frequency field's cursor reaches
                // the 100 megahertz place, blank or not, and names it. DRAFT.
                "settings.tuning.step_name_100_megahertz",
                // #1429 (2026-12-17): F's report of an open Frequency entry,
                // and the apply pause's choices on the Settings Tuning page.
                // DRAFT.
                "settings.tuning.entry_pending_report",
                "settings.tuning.apply_pause_half_second",
                "settings.tuning.apply_pause_one_second",
                "settings.tuning.apply_pause_seconds",
                // #1429 step 4: Delete, Backspace and the cleared field. DRAFT.
                "settings.tuning.entry_cleared",
                "settings.tuning.entry_nothing_left",
                "settings.tuning.entry_comma",
                "settings.tuning.entry_so_far",
                "settings.tuning.entry_cleared_report",
                "settings.tuning.entry_cleared_report_empty",
                // #1429 step 5: amounts. DRAFT.
                "settings.tuning.amounts_adding",
                "settings.tuning.amounts_subtracting",
                "settings.tuning.amounts_off",
                "settings.tuning.amount_first_plus",
                "settings.tuning.amount_first_minus",
                // #1429 step 6: the Logging pane's key hint. DRAFT.
                "logging.radio_pane.keys",
                // 4.3 repair lane 5 (#749): the title of the little layer window.
                "leader.systemwide.window_title",
                "leader.systemwide.layer_did_not_open",
                // #1429 step 7: the JJ key's jump to Home, refused. DRAFT.
                "leader.home.needs_window",
                "leader.home.close_window_first",
                "leader.home.not_in_logging",
                // #1429 step 7: the tuning layer (JJ key T), the band layer
                // (JJ key B) and Home's Band field. DRAFT.
                "settings.tuning_layer.entered",
                "settings.tuning_layer.closed",
                "settings.tuning_layer.restored",
                "settings.tuning_layer.restored_nothing",
                "settings.tuning_layer.pick_step",
                "settings.tuning_layer.up_down_only",
                "settings.tuning_layer.speak",
                "settings.band_layer.entered",
                "settings.band_layer.closed",
                "settings.band_layer.restored",
                "settings.band_layer.restored_nothing",
                // The mode layer and what each mode is (#518, #942). PLACEHOLDER.
                "settings.mode_layer.entered",
                "settings.mode_layer.closed",
                "settings.mode_layer.restored",
                "settings.mode_layer.restored_nothing",
                // Mode request refusals (#518) and an unsent level (#1553).
                "settings.mode_layer.transmitting",
                "settings.mode_layer.no_slice",
                "settings.mode_layer.stopped",
                "settings.mode_layer.not_restored",
                "audio.noise_surface.level_unknown",
                "settings.mode_help.usb",
                "settings.mode_help.lsb",
                "settings.mode_help.cw",
                "settings.mode_help.am",
                "settings.mode_help.sam",
                "settings.mode_help.fm",
                "settings.mode_help.digu",
                "settings.mode_help.digl",
                "settings.mode_help.dsb",
                "settings.mode_help.nfm",
                "settings.mode_help.dfm",
                "settings.mode_help.rtty",
                "settings.mode_help.entry",
                "settings.band_layer.bands_picked",
                "settings.band_layer.channels_picked",
                "settings.band_layer.pick_hint",
                "settings.band_layer.up_down_only",
                "settings.band_layer.speak",
                "settings.band_layer.speak_no_band",
                "settings.band.field_label",
                "settings.band.field_no_band",
                "settings.band.field_help",
                // #1429, the steps 6 to 8 repair round (repair 3): what a
                // layer's Escape says when the frequency is not put back, and
                // the tuning layer's steps put back without it. DRAFT.
                "settings.layer_restore.target_changed",
                "settings.layer_restore.moved_elsewhere",
                "settings.layer_restore.refused",
                "settings.layer_restore.no_answer",
                // #1429, the steps 6 to 8 repair round 3 (repair 2): an earlier
                // visit's late success, once its put-back said it had no answer. DRAFT.
                "settings.layer_restore.back_after_no_answer",
                "settings.tuning_layer.steps_restored",
                // FlexLib 4.3.19, track B repair 2: a firmware send that failed
                // before any of the image reached the radio. WORDING PLACEHOLDER;
                // its delivery is provisional for the words pass.
                "settings.firmware.not_sent",
                // Repair 3: a second firmware send while one is live, and the
                // progress line before the send's replies are in. WORDING PLACEHOLDERS.
                "settings.firmware.already_in_progress",
                "settings.firmware.being_sent",
                // Repair 5: an image for another family of radio, a watch that gave
                // up not knowing what arrived, and the reworded transfer failure.
                // WORDING PLACEHOLDERS.
                "settings.firmware.wrong_family",
                "settings.firmware.never_restarted_unknown",
                "settings.firmware.transfer_fault",
                // 4.3 repair lane 1 (#158, #1544): a layer's key list. The
                // row shapes and names are WORDING PLACEHOLDERS for Codex.
                "leader.help.list.row",
                "leader.help.list.name_state",
                "leader.help.list.row_in_layer",
                "leader.help.list.use_in_layer",
                "leader.help.list.press_after_jj",
                "leader.help.list.how",
                "leader.help.list.how_group",
                "leader.help.list.how_leader",
                "leader.help.layer_active",
                "leader.pressed_key.lead",
                "leader.help.group.adjust",
                "leader.help.group.switch",
                "leader.help.group.move",
                "leader.help.group.action",
                "leader.help.name.slice_jump",
                "leader.help.name.leave_keeping",
                "leader.help.name.leave_undoing",
                "leader.help.name.key_list",
                "leader.help.name.explorer",
                "leader.help.name.level",
                "leader.help.name.place",
                "leader.help.name.slice_mute",
                "leader.help.name.pc_audio",
                "leader.help.name.filter_low_edge",
                "leader.help.name.filter_high_edge",
                "leader.help.name.filter_whole",
                "leader.help.name.filter_width",
                "leader.help.name.filter_place",
                "leader.help.name.filter_say",
                "leader.help.name.filter_say_low",
                "leader.help.name.filter_say_high",
                "leader.help.name.filter_transmit",
                "leader.help.name.filter_receive",
                "leader.help.name.filter_wider",
                "leader.help.name.filter_presets",
                "leader.help.name.filter_edge_held",
                "leader.help.name.filter_tx_low",
                "leader.help.name.filter_tx_high",
                "leader.help.name.noise_direction",
                "leader.help.name.noise_radio_eq",
                "leader.help.name.noise_handoff",
                "leader.help.name.noise_learn_room",
                "leader.help.name.noise_band_add",
                "leader.help.name.noise_band_remove",
                "leader.help.name.noise_ends",
                "leader.help.name.noise_favourite",
                "leader.help.name.noise_defaults",
                "leader.help.name.noise_level_default",
                "leader.help.name.noise_level_default_save",
                "leader.help.name.noise_level_default_built_in",
                "leader.help.name.type_number",
                "leader.help.name.noise_say",
                "leader.help.name.tune_coarse",
                "leader.help.name.tune_fine",
                "leader.help.name.tune_say",
                "leader.help.name.tune_round",
                "leader.help.name.band_ends",
                "leader.help.name.band_keys",
                "leader.help.name.band_keys_shift",
                "leader.help.name.band_say",
                "leader.help.group.mode",
                "leader.help.name.mode_step",
                "leader.help.name.mode_say",
                "leader.help.name.jj_pan",
                "leader.help.name.jj_duplex",
                "leader.help.name.jj_test_tone",
                "leader.help.name.jj_slice_record",
                "leader.help.name.jj_slice_play",
                "leader.help.name.jj_meter_tones",
                "leader.help.name.jj_alert_sounds",
                "leader.help.name.jj_analyzer",
                "leader.help.name.jj_smeter_units",
                "leader.help.name.jj_capture",
                "leader.help.name.jj_logging",
                "leader.help.name.jj_noise_capture",
                "leader.help.name.jj_cw_again",
                "leader.help.name.jj_log_statistics",
                "leader.help.name.jj_memories",
                "leader.help.name.jj_still_running",
                "leader.help.name.jj_problems",
                "leader.help.name.jj_version",
                "leader.help.name.jj_check",
                "leader.help.name.jj_copy",
                "leader.help.name.jj_frequency",
                "leader.help.name.jj_home",
                "leader.help.name.jj_leave",
                // #1552: what each noise engine is, Codex's words, approved by
                // Noel 2026-12-27.
                "audio.noise_help.engine.radio_nr",
                "audio.noise_help.engine.radio_nrl",
                "audio.noise_help.engine.radio_rnn",
                "audio.noise_help.engine.radio_nrs",
                "audio.noise_help.engine.radio_nrf",
                "audio.noise_help.engine.radio_nb",
                "audio.noise_help.engine.radio_wnb",
                "audio.noise_help.engine.radio_anf",
                "audio.noise_help.engine.radio_anfl",
                "audio.noise_help.engine.radio_anft",
                "audio.noise_help.engine.radio_apf",
                "audio.noise_help.engine.nr2",
                "audio.noise_help.engine.nr4",
                "audio.noise_help.engine.spectral_capture",
                "audio.noise_help.engine.rnnoise",
                "audio.noise_help.engine.deepfilternet3",
                "audio.noise_help.engine.nnr",
                "audio.noise_help.engine.nvidia_afx",
                "audio.noise_help.group.radio",
                "audio.noise_help.group.radio.detail",
                "audio.noise_help.group.spectral",
                "audio.noise_help.group.spectral.detail",
                "audio.noise_help.group.neural",
                "audio.noise_help.group.neural.detail",
                "audio.noise_help.row.switch",
                "audio.noise_help.row.group_member",
                "audio.noise_help.row.unavailable",
                "audio.noise_help.row.selected",
                "audio.noise_help.row.unselected",
                // Junk box #694 (2026-12-18): PC audio set for a radio with no
                // radio connected, on Per-radio settings, and the Audio tab's
                // route to it. DRAFT.
                "settings.profile.pc_audio_group",
                "settings.profile.pc_audio_label",
                "settings.profile.pc_audio_item_on_then_left",
                "settings.profile.pc_audio_item_off_then_left",
                "settings.profile.pc_audio_item_always_on",
                "settings.profile.pc_audio_item_always_off",
                "settings.profile.pc_audio_item_not_chosen",
                "settings.profile.pc_audio_combo_name",
                "settings.profile.pc_audio_combo_name_no_radio",
                "settings.profile.pc_audio_combo_help",
                "settings.profile.pc_audio_unreadable_note",
                "settings.profile.describe_pc_audio_on_then_left",
                "settings.profile.describe_pc_audio_off_then_left",
                "settings.profile.describe_pc_audio_always_on",
                "settings.profile.describe_pc_audio_always_off",
                "settings.profile.describe_pc_audio_not_saved",
                "settings.profile.describe_pc_audio_unreadable",
                "settings.profile.saved_pc_audio_on_then_left",
                "settings.profile.saved_pc_audio_off_then_left",
                "settings.profile.saved_pc_audio_always_on",
                "settings.profile.saved_pc_audio_always_off",
                "settings.audio.pc_audio_choose_radio_button",
                "settings.audio.pc_audio_choose_radio_help",
                "settings.audio.pc_audio_no_radio",
                "settings.audio.pc_audio_next_pending",
                // The connected status line, by outcome (#694 words, 2026-12-28).
                // WORDING PLACEHOLDERS.
                "settings.audio.pc_audio_next_remember_on",
                "settings.audio.pc_audio_next_remember_off",
                "settings.audio.pc_audio_next_automatic",
                "settings.audio.pc_audio_next_every_connect_on",
                "settings.audio.pc_audio_next_every_connect_off",
                "settings.audio.pc_audio_next_unavailable",
                // An audio choice that could not be saved (#1380, 2026-12-28).
                // WORDING PLACEHOLDER.
                "settings.audio.choice_not_saved",
                // Settings' OK or Apply could not write them (#1445, 2026-12-28).
                // WORDING PLACEHOLDER.
                "settings.audio.settings_not_saved",
                // The audio settings file was damaged at start (#1445, 2026-12-28).
                // WORDING PLACEHOLDERS.
                "connect.startup.audio_settings_damaged_defaults",
                "connect.startup.audio_settings_damaged_older_copy",
                // The diagnostic log stopping at a limit (#1471, 2026-12-28).
                // WORDING PLACEHOLDERS.
                "logging.recording.health.limit_reason_size",
                "logging.recording.health.limit_reason_space",
                "logging.recording.health.snapshot_sink_stopped_at_limit",
                "logging.recording.health.status_stopped_at_limit",
                "logging.recording.health.stopped_at_limit_detail",
                "logging.recording.health.stopped_at_limit_what",
                // Repair round 1 (2026-12-18): a PC audio choice on the Audio
                // tab whose save was refused. DRAFT.
                "settings.audio.pc_audio_mode_not_saved",
                "settings.audio.pc_audio_remembered_not_saved",
            };

            // 3095: the naming sweep classified 38 reworded entries, from
            // 3,133: main's junk box classified two (3,140 to 3,138) and Check
            // your audio five (3,140 to 3,135); the two sets are disjoint.
            // 3093 since the 2026-11-06 junk box classified the two reworded
            // filter reports (#747). 3089 since its integration pass removed
            // Home's Hz/kHz width pair and classified the calculator's two
            // width strings (#747). 3085 since its rulings round removed the
            // four edge-mode strings the double-tap and "cancelled" used (#748).
            // 3083 since the same round classified the filter layer's two
            // width readouts (#747, J13).
            // 3082 since its round two removed the edge-mode timeout's
            // "Filter edge mode ended" (#748; every exit says off).
            // 3079 since round four replaced the preset announcement's two
            // wrappers and reworded the active-preset status (#747).
            // And nine more (3079 to 3070 on the merge): junk box 2026-11-07 (#625) reworded and classified nine
            // logging.capture.dropped.* keys.
            // 3094: Unified takes round three reworded audio.reference.finished.
            // 3093: part 7n-1 retired audio.check.still_transmitting (task 903).
            // 3068 at the merge of Unified takes onto main: main's 3070 less takes' two.
            // Combined at the 2026-11-08 merge of the third 2026-11-07 junk box batch:
            // takes' two (3070 to 3068) plus the batch's five below, 3063.
            // Two fewer (3070 to 3068): junk box #944 (2026-11-07, third batch)
            // reworded and classified settings.diagnostics.transcript_on and _off.
            // One fewer (3068 to 3067): junk box #946 reworded and classified
            // audio.meters.panel.slot_combo_name.
            // Two fewer (3067 to 3065): junk box #181 repair one reworded and
            // classified logging.crash.reports_unresolved_one and _many.
            // One fewer (3063 to 3062): junk box 2026-11-08 (#709) replaced and
            // classified settings.profile.remote_firmware_allowed_warning.
            // One fewer (3062 to 3061): junk box 2026-11-08 (#704) retired
            // audio.ptt.systemwide_watchdog_unkeyed, replaced by two classified keys.
            // Eight fewer (3061 to 3053): junk box 2026-11-09, fourth batch, reworded
            // and classified the radio setup protection sentences.
            // One fewer (3053 to 3052): the same batch retired
            // settings.auto_connect.radio_name_accessible, a direct name write
            // StatusTextName's label-then-value mode replaced.
            // Two fewer (3052 to 3050): junk box #691 (2026-11-11, batch 6)
            // reworded and classified connect.smartlink.not_in_list_title and
            // settings.radio.register.check_unanswered.
            // Two fewer (3050 to 3048): the junk box words round for batches
            // 5 to 7 (2026-11-11) reworded and classified audio.mic.could_not_open
            // and settings.silenced.register.
            // Eight fewer (3048 to 3040): junk box batch 10 (#1068) reworded and
            // classified eight route sentences to the Settings categories'
            // spoken names (connect.ownership.silencing, presence.port_denied,
            // smartlink.where_to_change, update.skipped_version;
            // leader.windows.last_theft_not_reclaimed; settings.network.
            // authority_denied, no_radio_configure_forwarding;
            // settings.silenced.reversible_help).
            // Three fewer (3040 to 3037): the batch 10 words round reworded and
            // classified settings.commit.some_items_wait_title,
            // some_items_wait_lead and waiting_lead (#1088).
            // Two fewer (3037 to 3035): junk box batch 15's words (#1173)
            // reworded and classified audio.ptt.blocked_by_license and its
            // companion settings.band.tx_lockout_message.
            // Twelve fewer (3035 to 3023), both reductions together: two from the 60 m
            // table to the 2026 rule (junk box, 2026-11-19), and ten from the SmartLink
            // tiers words (approved by Noel 2026-11-20). The tiers comment, kept:
            // Ten fewer (3035 to 3025): the SmartLink tiers words (approved by
            // Noel 2026-11-20) reworded and classified nine legacy entries
            // (connect.connecting.still_waiting_chatty and _terse, settings.radio.
            // mode.forward_only, upnp_allowed and hole_punch_allowed, settings.radio.
            // way_in.not_set, settings.network.test_punched_declined, settings.radio.
            // check.punched_declined, settings.profile.mode_automatic) and removed
            // connect.connecting.phase_slice_wait, which had no caller.
            // Three fewer (3023 to 3020): junk box batch 29 (#990) removed
            // audio.check.line_transmitting, audio.fields.atu_mode_none and
            // settings.atu.mode, which nothing called.
            // Three fewer (3020 to 3017): junk box batch 32 (#1288) replaced
            // settings.offset.direction, minus and plus with classified
            // settings.offset entries that say the direction and the size.
            // One fewer (3017 to 3016): junk box batch 34 (#1415) reworded and
            // classified settings.band.entering ("Entering the {band} band").
            // Two fewer (3016 to 3014): junk box batch 34 lane B repair rounds 8
            // and 9 (#1390, #1449) reworded and classified settings.dummy_load.on
            // and settings.dummy_load.off.
            // Sprint 49 Track E: 8 unclassified entries reworded and classified, 8 retired.
            // Sprint 49 Track N2 words (2026-11-19, W1): audio.noise_layer.restored and
            // restored_nothing reworded to Codex's set A and classified (3,079 to 3,077).
            // Sprint 49 merged into main (2026-12-19): main's change and Sprint 49's,
            // summed from the common base (3017, main -3, Sprint 49 -18).
            // Seven fewer (3014 to 3007): junk box batch 35 (#1065) reworded and
            // classified seven settings.network.reachability sentences, in the
            // words Noel approved 2026-12-19 (J4).
            // Merged onto main with Sprint 49 (2026-12-19): 2996 less batch 35's seven.
            // One fewer (3014 to 3013): junk box batch 36 removed
            // settings.license.class_advanced, which nothing called since the
            // held-class words.
            // Merged onto the side branch with batch 35 (2026-12-19): 2989 less batch 36's one.
            // Twenty-three fewer (3016 to 2993): the #1430 sweep removed the
            // twenty unclassified tuning-mode strings (the mode names, the four
            // tuning hints, the step suffix Modern's F added, the Try Modern
            // title, the Classic and Modern help-state and switch sentences,
            // and the Logging-mode answer to Ctrl+Shift+M) and reworded and
            // classified three (connect.home.arrival, arrival_no_radio and
            // settings.menu.coming_soon), which stop naming a tuning mode.
            // Two fewer (2993 to 2991): #1429 retired the quick-type entry's
            // one-second prompt and its invalid-prompt sentence; a typed
            // change applies after its pause, it does not ask.
            // Four fewer (2991 to 2987): #1429 retired the step multiplier's
            // four sentences (step entry, plus only, the multiplier, reset);
            // amounts replace it.
            // Three fewer (2987 to 2984): #1429 step 6 retired the Ctrl+F
            // box's early "Tuned to" (connect.tune.tuned_to; the box waits for
            // the radio's answer now) and the Logging pane's "Frequency set"
            // and "Tune step" (its private step list and its own box went).
            // One fewer (2984 to 2983): #1429 step 8 retired
            // connect.home.returning_to_mode, which nothing read once the
            // tuning modes went; for the words pass to confirm.
            // The tuning build merged onto main (2026-12-20): main's 2988 less
            // exactly the thirty-three the tuning side moved above (3016 to 2983),
            // summed from the common base 3016 (main -28, the tuning build -33).
            // Batch 36's approved words (2026-12-20, J5) left the count unchanged:
            // the reworded keys were already classified and the two new keys are
            // classified from the start.
            // One fewer (2955 to 2954): FlexLib 4.3.19 track B repair 5 reworded
            // and classified settings.firmware.transfer_fault.
            // Five fewer (2954 to 2949): #1547 retired settings.slice.active,
            // split_rx_tx, transceive and transmit, and settings.split.on, for
            // sentences that carry the frequency and are classified from the start.
            // One fewer (2949 to 2948): #890 retired settings.zerobeat.done, said
            // whether or not anything was found.
            // Seventeen fewer (2948 to 2931): #851 made the program's name JJ Flexible
            // in seventeen legacy entries, so they are classified.
            // Six fewer (2931 to 2925): #1431 retired settings.slice.maximum_reached,
            // cannot_release_only and release_failed, audio.fields.slice_released_one
            // and _many, and audio.fields.release_slice_name with the second pair of
            // slice rows and the button's wrong slice. No user is left.
            // Three fewer (2925 to 2922): #1617 retired audio.fields.only_one_slice,
            // released_extra_one and _many, word for word the settings.slice ones,
            // when the doors to "Release all extra slices" became one.
            Assert.Equal(2922, unclassified);
            Assert.All(classified, key =>
                Assert.True(key.StartsWith("facts.", StringComparison.Ordinal)
                            || Array.IndexOf(classifiedOutsideFacts, key) >= 0,
                    key + " is classified but is neither on the facts surface nor named in this test. "
                    + "Classifying is the ruled direction (Noel, 2026-10-05); add it to the list with "
                    + "the track that classified it, so the set stays enumerated."));
            foreach (string key in classifiedOutsideFacts)
                Assert.Contains(key, classified);
            Assert.True(classified.Count > 30,
                "only " + classified.Count + " classified entries were found");
        }

        [Fact]
        public void TheFactsSurfaceIsAffirmativelyTextAndNotAccidentallySilent()
        {
            // Every one of these is "delivery": null — somebody looked and said
            // a window's own labels are text. The distinction that matters is
            // that none of them is UNCLASSIFIED, which would mean nobody had
            // looked at all.
            foreach (var pair in LexiconBaseline.FromShipped(Lexicon.FactsSurface))
            {
                Assert.Equal(DeliveryClassification.TextOnly, pair.Value.Classification);
                Assert.Null(pair.Value.Delivery);
            }
        }

        [Fact]
        public void ATextOnlyEntryIsNotAPresentableMessage()
        {
            // "An explicit text-only entry passed to the new standalone message
            // API is a classification error, not implicit forgettable speech."
            var entries = Parse(Warning);
            LexiconEntry history = entries["a.warning.history"];

            var message = new LexiconMessage("a.warning.history", history,
                Array.Empty<(string, object?)>(), 1);

            Assert.False(message.IsPresentableMessage);
            Assert.Equal(DeliveryClassification.TextOnly, message.Classification);
        }

        // ────────────────────────────────────────────────────────────────
        //  The baseline reader
        // ────────────────────────────────────────────────────────────────

        [Fact]
        public void TheTextProjectionSeesEveryTierRatherThanSkippingLadders()
        {
            var entries = Parse("""
                {
                  "a.plain": "One",
                  "a.ladder": { "critical": "C", "terse": "T", "chatty": "Ch" },
                  "a.envelope": { "text": "E", "delivery": null }
                }
                """);

            var rows = LexiconBaseline.TextProjection(entries).ToList();

            // One plain, three tiers, one envelope. The old readers saw two of
            // these five and reported success.
            Assert.Equal(5, rows.Count);
            Assert.Contains(rows, r => r.Key == "a.ladder" && r.Tier == "critical" && r.Text == "C");
            Assert.Contains(rows, r => r.Key == "a.envelope" && r.Text == "E");
        }

        [Fact]
        public void TheBaselineReaderNeverTouchesTheProcessWideCatalog()
        {
            long before = Lexicon.CatalogGeneration;
            int count = Lexicon.Count;

            foreach (string partition in Lexicon.Partitions) LexiconBaseline.FromShipped(partition);

            Assert.Equal(before, Lexicon.CatalogGeneration);
            Assert.Equal(count, Lexicon.Count);
        }

        [Fact]
        public void TheCatalogGenerationAdvancesWhenTheWordingReloads()
        {
            long before = Lexicon.CatalogGeneration;
            Lexicon.Forget();
            Lexicon.Load(Lexicon.Partitions);

            // A plan prepared under an older generation renders from one
            // coherent catalogue or not at all.
            Assert.True(Lexicon.CatalogGeneration > before);
        }
    }
}
