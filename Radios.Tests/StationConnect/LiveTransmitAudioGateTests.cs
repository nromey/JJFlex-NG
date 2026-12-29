using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Radios;
using Radios.StationConnect;
using Xunit;

namespace Radios.Tests.StationConnect
{
    /// <summary>
    /// Track G review, section 1 step 9 and section 6 group 7: the live
    /// transmit-audio path's hardening, tested at each queued setter, at the
    /// snapshot's persistence, and at the deferred-apply rule.
    /// </summary>
    public sealed class LiveTransmitAudioGateTests
    {
        // ── the queue gate: validation inside EVERY queued setter, at its run ──

        [Fact]
        public void AQueuedItemRunsWhenTheGateStillPermitsAtItsRun()
        {
            // The positive control.
            var rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests", StationName = "K5TEST" });
            try
            {
                var q = rig.q;
                q.MainLoop = true;
                int ran = 0;
                using (var gate = QueuedWriteGate.Open(() => null))
                {
                    q.Enqueue((FlexBase.FunctionDel)(() => ran++), "setter");
                    Assert.Equal(0, ran);                             // queued, not run
                    RunQueue(q);
                    Assert.Equal(1, ran);
                    Assert.Equal(1, gate.Ran);
                    Assert.Equal(0, gate.Refused);
                    Assert.True(gate.Complete);
                }
            }
            finally { rig.Dispose(); }
        }

        [Fact]
        public void AQueuedItemIsRefusedWhenTheGateChangesBetweenEnqueueAndRun()
        {
            var rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests", StationName = "K5TEST" });
            try
            {
                var q = rig.q;
                q.MainLoop = true;
                int ran = 0;
                string answer = null;
                using (var gate = QueuedWriteGate.Open(() => answer))
                {
                    q.Enqueue((FlexBase.FunctionDel)(() => ran++), "MicLevel");
                    q.Enqueue((FlexBase.FunctionDel)(() => ran++), "CompanderOn");
                    answer = "another operator joined";                // the world changed
                    RunQueue(q);
                    Assert.Equal(0, ran);
                    Assert.Equal(2, gate.Refused);
                    Assert.Equal("another operator joined", gate.FirstRefusal);
                    Assert.False(gate.Complete);
                }
            }
            finally { rig.Dispose(); }
        }

        [Fact]
        public void TheGateIsPerThreadAndScoped_ItemsQueuedOutsideItAreUngated()
        {
            var rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests", StationName = "K5TEST" });
            try
            {
                var q = rig.q;
                q.MainLoop = true;
                int ran = 0;
                using (QueuedWriteGate.Open(() => "refuse everything")) { }
                q.Enqueue((FlexBase.FunctionDel)(() => ran++), "after the scope");
                RunQueue(q);
                Assert.Equal(1, ran);
                Assert.Null(QueuedWriteGate.Ambient);
            }
            finally { rig.Dispose(); }
        }

        [Fact]
        public void AnItemIsCountedAsRanOnlyAfterItsWorkReturned_AndAThrowIsNotARun()
        {
            // Until Track G3, Ran was incremented BEFORE the work, so a
            // setter that threw (caught by the command loop) still counted
            // as applied (Track G2 re-review, step 9).
            int calls = 0;
            using (var gate = QueuedWriteGate.Open(() => null))
            {
                var ok = gate.Wrap(() => calls++, "ok", null);
                var bad = gate.Wrap(() => { calls++; throw new InvalidOperationException("radio said no"); }, "bad", null);
                ok();
                Assert.Equal(1, gate.Ran);
                Assert.Throws<InvalidOperationException>(() => bad());
                Assert.Equal(2, calls);
                Assert.Equal(1, gate.Ran);
                Assert.Equal(1, gate.Threw);
                Assert.Contains("radio said no", gate.FirstThrow);
                Assert.False(gate.Complete);
            }
        }

        private static void RunQueue(FlexBase.q_t q)
        {
            while (q.Count > 0)
            {
                var item = q.Dequeue();
                if (item.Item is FlexBase.FunctionDel f) f();
            }
        }

        // ── the abort keeps an earlier operation's obligation (Track G3) ──

        [Fact]
        public void AnAbortWithNothingApplied_GivesAutosaveBack()
        {
            var p = LiveAudioAbortPlan.Decide(autosaveTurnedOffThisStep: true, autosaveOwedFromEarlier: false, priorLiveRecordExists: false);
            Assert.True(p.RestoreAutosave);
        }

        [Fact]
        public void AnAbortAfterAnEarlierOperationApplied_KeepsAutosaveOff_AndKeepsTheRecord()
        {
            // The connect applied our chain and recorded the put-back with
            // autosave off; the post-import re-entry aborts on its safety
            // step. Turning autosave on now would commit our chain.
            var p = LiveAudioAbortPlan.Decide(autosaveTurnedOffThisStep: false, autosaveOwedFromEarlier: true, priorLiveRecordExists: true);
            Assert.False(p.RestoreAutosave);
            Assert.Contains("owes a put-back", p.Reason);
        }

        [Fact]
        public void AnAbortWhereAutosaveWasNeverTurnedOff_RestoresNothing()
        {
            var p = LiveAudioAbortPlan.Decide(false, false, false);
            Assert.False(p.RestoreAutosave);
        }

        // ── the capture's receipt set (Track G3) ──

        [Fact]
        public void TheCaptureRequiresEveryChainFieldTheSnapshotRecords_NotMicSourceAlone()
        {
            Assert.Equal(LiveAudioCapture.RequiredFields.Count, LiveAudioCapture.MissingFields(Array.Empty<string>()).Count);
            Assert.Contains("MicLevel", LiveAudioCapture.MissingFields(new[] { "MicInput" }));
            Assert.Empty(LiveAudioCapture.MissingFields(LiveAudioCapture.RequiredFields));
            Assert.DoesNotContain("TXEqEnabled", LiveAudioCapture.RequiredFields);     // captured when reported, not required
            Assert.Equal(new[] { "TXFilterHigh" }, LiveAudioCapture.MissingFields(LiveAudioCapture.RequiredFields.Where(f => f != "TXFilterHigh").ToList()));
        }

        // ── the snapshot's persistence gates the apply ──

        [Fact]
        public void ASnapshotThatDidNotReachDisk_IsNotADurableCapture()
        {
            var preset = new AudioChainPreset("live") { MicGain = 40 };
            string root = Path.Combine(Path.GetTempPath(), "jjflex-g2-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            string blocker = Path.Combine(root, "blocker");
            File.WriteAllText(blocker, "a file where a directory is needed");
            string impossible = Path.Combine(blocker, "snapshot.xml");
            try
            {
                Assert.False(LiveTxSnapshotStore.Persist(impossible, preset));
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [Fact]
        public void ASnapshotThatReachedDisk_ReadsBackEqual()
        {
            var preset = new AudioChainPreset("live") { MicGain = 40, TxFilterLow = 150, TxFilterHigh = 2900 };
            string path = Path.Combine(Path.GetTempPath(), "jjflex-g2-" + Guid.NewGuid().ToString("N"), "snapshot.xml");
            try
            {
                Assert.True(LiveTxSnapshotStore.Persist(path, preset));
                Assert.True(AudioChainPreset.TryLoad(path, out var back));
                Assert.Equal(40, back.MicGain);
                Assert.Equal(150, back.TxFilterLow);
            }
            finally { try { Directory.Delete(Path.GetDirectoryName(path), true); } catch { } }
        }

        // ── the deferred-apply rule, every condition named ──

        private static DeferredLiveAudioFacts Clean() => new DeferredLiveAudioFacts
        {
            ChosenLocalPreset = "Contest", PendingPreset = "Contest",
            SnapshotChainGeneration = 3, ChainGenerationNow = 3,
            RadioIsOurs = false, ReportedAutosave = false,
        };

        [Fact]
        public void TheCleanCase_Permits()
        {
            Assert.Null(DeferredLiveAudioGate.Refusal(Clean()));
        }

        /// <summary>Each condition withdrawn from the clean case, by name, with a piece of the
        /// refusal it must give. The test takes the name alone, so that every row is listed
        /// before a run: code cannot be.</summary>
        private static Dictionary<string, (Action<DeferredLiveAudioFacts> Withdraw, string Fragment)> Withdrawals() => new()
        {
            { "operation ended", (f => { f.OperationLive = false; f.OperationEndReason = "superseded"; }, "operation ended") },
            { "other attempt", (f => f.ApplyAttemptMatches = false, "different connection attempt") },
            { "not connected", (f => f.Connected = false, "not connected") },
            { "hold", (f => f.HoldArmed = true, "hold") },
            { "company", (f => f.StrictRoster = RosterVerdict.OthersPresent, "roster") },
            { "roster unknown", (f => f.StrictRoster = RosterVerdict.Unknown, "roster") },
            { "intent changed", (f => f.Intent = ProfileGuestIntent.LeaveAlone, "intent") },
            { "intent never answered", (f => f.Intent = ProfileGuestIntent.NotAnswered, "intent") },
            { "intent now the operator's own setup", (f => f.Intent = ProfileGuestIntent.LoadMineAndPutBack, "intent") },
            { "intent could not be read", (f => f.Intent = ProfileGuestIntent.ReadFailed, "intent") },
            { "preset choice changed", (f => f.ChosenLocalPreset = "Ragchew", "choice changed") },
            { "another preset held for it", (f => f.PendingPreset = "Ragchew", "choice changed") },
            { "payload not held", (f => f.PendingPayloadHeld = false, "payload") },
            { "no snapshot", (f => f.SnapshotHeld = false, "snapshot") },
            { "snapshot other attempt", (f => f.SnapshotAttemptMatches = false, "snapshot belongs") },
            { "chain changed", (f => f.ChainGenerationNow = 4, "chain changed") },
            { "snapshot from after a chain change", (f => f.SnapshotChainGeneration = 4, "chain changed") },
            { "unsaved work", (f => f.OwnerHasUnsavedWork = true, "unsaved") },
            { "autosave not reported off", (f => f.ReportedAutosave = null, "autosave") },
            { "autosave reported on", (f => f.ReportedAutosave = true, "autosave") },
        };

        public static IEnumerable<object[]> Refusals() => Withdrawals().Keys.Select(what => new object[] { what });

        [Theory]
        [MemberData(nameof(Refusals))]
        public void EachWithdrawnCondition_Refuses(string what)
        {
            (Action<DeferredLiveAudioFacts> withdraw, string fragment) = Withdrawals()[what];
            var f = Clean();
            withdraw(f);
            string refusal = DeferredLiveAudioGate.Refusal(f);
            Assert.NotNull(refusal);
            Assert.Contains(fragment, refusal, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The rows against the program: each fact on its own, at every value that makes the
        /// gate refuse, has a row. A row taken away is missing from the list and from the run
        /// alike, so only this notices it. A new fact fails here too, until it has its row.
        /// </summary>
        [Fact]
        public void EveryFactThatRefuses_HasItsRow()
        {
            // The two facts that refuse nothing by themselves. RadioIsOurs only lifts the
            // autosave condition (OnOurOwnRadio_AutosaveIsTheOperatorsOwn_AndNotRequiredOff),
            // and OperationEndReason is the words said when the operation has ended.
            var refuseNothing = new[] { nameof(DeferredLiveAudioFacts.RadioIsOurs), nameof(DeferredLiveAudioFacts.OperationEndReason) };

            var facts = typeof(DeferredLiveAudioFacts).GetMembers(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m is FieldInfo or PropertyInfo).ToList();
            var problems = new List<string>();
            foreach (MemberInfo fact in facts)
            {
                bool refuses = false;
                foreach (object value in OtherValues(fact))
                {
                    var f = Clean();
                    Set(fact, f, value);
                    if (DeferredLiveAudioGate.Refusal(f) == null) continue;
                    refuses = true;
                    // Text and numbers: any other value stands for all of them.
                    bool any = Get(fact, f) is string or long;
                    bool hasRow = Withdrawals().Values.Any(row =>
                    {
                        var withdrawn = Clean();
                        row.Withdraw(withdrawn);
                        object now = Get(fact, withdrawn);
                        return any ? !Equals(now, Get(fact, Clean())) : Equals(now, value);
                    });
                    if (!hasRow) problems.Add(fact.Name + " refuses at " + (value ?? "nothing reported") + " and no row withdraws it");
                }
                if (!refuses && !refuseNothing.Contains(fact.Name)) problems.Add(fact.Name + " refuses nothing: the gate does not read it");
                if (refuses && refuseNothing.Contains(fact.Name)) problems.Add(fact.Name + " refuses now, and is named here as one that does not");
            }
            Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
            Assert.Empty(refuseNothing.Except(facts.Select(m => m.Name)));
        }

        /// <summary>Every value of the fact but the clean one; for text and numbers, one other.</summary>
        private static IEnumerable<object> OtherValues(MemberInfo fact)
        {
            Type type = fact is FieldInfo field ? field.FieldType : ((PropertyInfo)fact).PropertyType;
            Type inner = Nullable.GetUnderlyingType(type) ?? type;
            object clean = Get(fact, Clean());
            List<object> values =
                inner == typeof(bool) ? new() { false, true }
                : inner.IsEnum ? Enum.GetValues(inner).Cast<object>().ToList()
                : inner == typeof(string) ? new() { clean + " and another" }
                : inner == typeof(long) ? new() { Convert.ToInt64(clean) + 1 }
                : throw new InvalidOperationException(fact.Name + " is a " + type.Name + ". Say here what other value it can have.");
            if (inner != type) values.Add(null);
            return values.Where(v => !Equals(v, clean)).ToList();
        }

        private static object Get(MemberInfo fact, DeferredLiveAudioFacts f)
            => fact is FieldInfo field ? field.GetValue(f) : ((PropertyInfo)fact).GetValue(f);

        private static void Set(MemberInfo fact, DeferredLiveAudioFacts f, object value)
        {
            if (fact is FieldInfo field) field.SetValue(f, value);
            else ((PropertyInfo)fact).SetValue(f, value);
        }

        [Fact]
        public void OnOurOwnRadio_AutosaveIsTheOperatorsOwn_AndNotRequiredOff()
        {
            var f = Clean();
            f.RadioIsOurs = true;
            f.ReportedAutosave = true;
            Assert.Null(DeferredLiveAudioGate.Refusal(f));
        }
    }
}
