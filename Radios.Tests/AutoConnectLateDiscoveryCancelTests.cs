#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Flex.Smoothlake.FlexLib;
using Radios;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1405, #1436, repair round 5 (Codex's re-check of round 4): Escape
    /// stops a dial that discovery would start late. The startup walk's
    /// discovery wait had no cancel check, so a radio that arrived after
    /// Escape and before the deadline went straight on to Connect; and a
    /// cancel ended as a "not found" in the connection history.
    /// </summary>
    /// <remarks>
    /// Driven through the real <c>TryAutoConnect</c> on the local leg, with
    /// the rig's API start, its discovery lookup and its dial replaced by
    /// per-rig seams: no discovery runs, no socket is opened, no radio is
    /// dialled, and the dial is counted. Speech is suppressed. The radio's
    /// stored path chain and connection history are kept in this class's own
    /// settings tree (<see cref="RadioConfigStaticsScope"/>).
    /// </remarks>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class AutoConnectLateDiscoveryCancelTests : IDisposable
    {
        private const string Serial = "1405-1436-0005-0001";
        private readonly RadioConfigStaticsScope _scope = new(nameof(AutoConnectLateDiscoveryCancelTests));
        private readonly List<FlexBase> _rigs = new();

        public void Dispose()
        {
            foreach (var rig in _rigs)
            {
                try { rig.Dispose(); } catch { /* disposed already */ }
            }
            ConnectionHistory.Clear(Serial);
            _scope.Dispose();
        }

        private FlexBase NewRig()
        {
            var rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" })
            {
                SuppressSpeech = true,
            };
            rig.ApiInitOverride = _ => { };
            _rigs.Add(rig);
            return rig;
        }

        private sealed class Run
        {
            public bool Connected;
            public int Polls;
            public int Dials;
            public bool SaidItFailed;
            public List<ConnectionAttemptRecord> History = new();
            public ConnectFailureReport? Filed;
            public bool Armed;
        }

        /// <summary>
        /// Codex's two-poll schedule: the first poll finds nothing, the
        /// second finds the radio. <paramref name="escape"/> is called with
        /// the poll number at each poll, before its answer, and is where a
        /// test lands the operator's Escape.
        /// </summary>
        private Run Walk(FlexBase rig, Action<int> escape) => Walk(rig, escape, () => false);

        /// <summary>
        /// As above, with the dial's own answer: <paramref name="dial"/> runs as
        /// the dial (counted), so a test can land Escape while the dial is
        /// under way and choose what the transport then returns (repair round 6).
        /// </summary>
        private Run Walk(FlexBase rig, Action<int> escape, Func<bool> dial)
        {
            var run = new Run();
            Radio arrived = SmartLinkRegistrationReplayTests.WanRadio(Serial);
            rig.AutoConnectDiscoveryForTest = (serial, wantWan, lastLeg) =>
            {
                run.Polls++;
                escape(run.Polls);
                return run.Polls >= 2 ? arrived : null!;
            };
            rig.AutoConnectDialForTest = (serial, lowBw, preferWan) =>
            {
                run.Dials++;
                return dial();     // false by default: a dial that failed, no open armed, nothing spoken
            };
            var config = new AutoConnectConfig
            {
                Enabled = true,
                RadioSerial = Serial,
                RadioName = "Test radio",
                IsRemote = false,
            };
            var stored = RadioConfig.LoadForRadio(Serial);
            var heldChain = stored.PathChain;
            stored.PathChain = new List<ConnectPathKind> { ConnectPathKind.Local };
            Assert.True(stored.SaveForRadio(Serial), "the test could not store the radio's path chain");
            ConnectionHistory.Clear(Serial);
            ConnectionHistory.DiscardPendingOutcome();
            try
            {
                run.Connected = rig.TryAutoConnect(config, 5000);
                run.SaidItFailed = rig.AutoConnectSaidItFailed;
                run.History = ConnectionHistory.Load(Serial);
                run.Filed = rig.LastConnectFailureReport;
                run.Armed = ConnectionHistory.HasPendingOutcome;
                ConnectionHistory.DiscardPendingOutcome();
                return run;
            }
            finally
            {
                var back = RadioConfig.LoadForRadio(Serial);
                back.PathChain = heldChain;
                back.SaveForRadio(Serial);
            }
        }

        private static void AssertNothingDialledOrRecorded(Run run)
        {
            Assert.False(run.Connected);
            Assert.Equal(0, run.Dials);
            Assert.Empty(run.History);                 // no "not_found", no "failed"
            Assert.Null(run.Filed);
            Assert.False(run.SaidItFailed, "a cancelled walk said it could not connect");
        }

        [Fact]
        public void Escape_between_the_two_polls_dials_nothing_and_records_nothing()
        {
            var rig = NewRig();
            var run = Walk(rig, poll => { if (poll == 1) rig.RequestCancel(); });
            AssertNothingDialledOrRecorded(run);
            Assert.Equal(1, run.Polls);                // the wait ended at the next look
        }

        [Fact]
        public void Escape_as_the_radio_arrives_dials_nothing_and_records_nothing()
        {
            var rig = NewRig();
            var run = Walk(rig, poll => { if (poll == 2) rig.RequestCancel(); });
            AssertNothingDialledOrRecorded(run);
            Assert.Equal(2, run.Polls);                // the radio was found: the dial was the next step
        }

        /// <summary>
        /// The attempt's cancel alone, as on a rig built after the Escape,
        /// whose own flag is clear: the walk asks the attempt too.
        /// </summary>
        [Fact]
        public void The_attempts_cancel_alone_stops_the_late_dial()
        {
            var rig = NewRig();
            bool attemptCancelled = false;
            rig.AttemptCancelledByOperator = () => attemptCancelled;
            var run = Walk(rig, poll => { if (poll == 1) attemptCancelled = true; });
            AssertNothingDialledOrRecorded(run);
            Assert.False(rig.CancelRequested, "the test meant the rig's own flag clear");
        }

        [Fact]
        public void Control_with_no_Escape_the_radio_found_on_the_second_poll_is_dialled_once()
        {
            var rig = NewRig();
            bool asked = false;
            rig.AttemptCancelledByOperator = () => { asked = true; return false; };
            var run = Walk(rig, _ => { });
            Assert.Equal(2, run.Polls);
            Assert.Equal(1, run.Dials);
            Assert.True(asked, "the walk never asked the attempt");
            Assert.Single(run.History);                // the failed dial is recorded, as before
            Assert.True(run.SaidItFailed);
        }

        [Fact]
        public void Control_with_no_radio_and_no_Escape_the_wait_still_ends_as_not_found()
        {
            var rig = NewRig();
            var run = new Run();
            rig.AutoConnectDiscoveryForTest = (_, __, ___) => { run.Polls++; return null!; };
            rig.AutoConnectDialForTest = (_, __, ___) => { run.Dials++; return false; };
            var stored = RadioConfig.LoadForRadio(Serial);
            var heldChain = stored.PathChain;
            stored.PathChain = new List<ConnectPathKind> { ConnectPathKind.Local };
            Assert.True(stored.SaveForRadio(Serial));
            ConnectionHistory.Clear(Serial);
            try
            {
                Assert.False(rig.TryAutoConnect(new AutoConnectConfig
                {
                    Enabled = true, RadioSerial = Serial, RadioName = "Test radio", IsRemote = false,
                }, 400));
                var history = ConnectionHistory.Load(Serial);
                Assert.Single(history);
                Assert.Equal("not_found", history[0].Outcome);
                Assert.Equal(0, run.Dials);
            }
            finally
            {
                var back = RadioConfig.LoadForRadio(Serial);
                back.PathChain = heldChain;
                back.SaveForRadio(Serial);
            }
        }

        // ── Repair round 6: Escape while the dial is already under way ──
        // Codex's re-check of round 5: the dial's false was recorded as a failed
        // connection before the cancel was asked, and a LAN transport that came
        // up after Escape armed a pending open and said "Connected".

        [Fact]
        public void Escape_while_the_dial_is_under_way_and_it_then_fails_records_nothing()
        {
            var rig = NewRig();
            var run = Walk(rig, _ => { }, () => { rig.RequestCancel(); return false; });
            Assert.Equal(1, run.Dials);                // control: the dial was under way
            Assert.False(run.Connected);
            Assert.Empty(run.History);                 // no "failed" written after Escape
            Assert.Null(run.Filed);
            Assert.False(run.Armed);
            Assert.False(run.SaidItFailed, "a cancelled walk said it could not connect");
        }

        [Fact]
        public void Escape_while_the_dial_is_under_way_and_it_then_succeeds_arms_no_open_and_is_not_connected()
        {
            var rig = NewRig();
            var run = Walk(rig, _ => { }, () => { rig.RequestCancel(); return true; });
            Assert.Equal(1, run.Dials);
            Assert.False(run.Connected);               // no "Connected to"; the caller's cancel path tears the transport down
            Assert.False(run.Armed);                   // nothing pending for the open to commit
            Assert.Empty(run.History);
            Assert.False(run.SaidItFailed);
        }

        [Fact]
        public void The_attempts_Escape_during_a_dial_that_succeeds_is_heard_too()
        {
            var rig = NewRig();
            bool attemptCancelled = false;
            rig.AttemptCancelledByOperator = () => attemptCancelled;
            var run = Walk(rig, _ => { }, () => { attemptCancelled = true; return true; });
            Assert.Equal(1, run.Dials);
            Assert.False(run.Connected);
            Assert.False(run.Armed);
            Assert.False(rig.CancelRequested, "the test meant the rig's own flag clear");
        }

        [Fact]
        public void Control_with_no_Escape_a_dial_that_succeeds_arms_its_open_and_connects()
        {
            var rig = NewRig();
            var run = Walk(rig, _ => { }, () => true);
            Assert.Equal(1, run.Dials);
            Assert.True(run.Connected);
            Assert.True(run.Armed);                    // the open commits it, as before
            Assert.Empty(run.History);
        }

        // ── The open's outcome, committed after Start, asks the cancel ──

        [Fact]
        public void A_cancelled_open_that_did_not_open_is_not_written_as_open_failed()
        {
            ConnectionHistory.Clear(Serial);
            ConnectionHistory.ArmPendingOutcome(Serial, ConnectPathKind.Local.ToString(), 300);
            ConnectionHistory.CommitPendingOutcome(opened: false, cancelledByOperator: true);
            Assert.False(ConnectionHistory.HasPendingOutcome);
            Assert.Empty(ConnectionHistory.Load(Serial));
        }

        [Fact]
        public void Control_an_uncancelled_failed_open_is_still_written_as_open_failed()
        {
            ConnectionHistory.Clear(Serial);
            ConnectionHistory.ArmPendingOutcome(Serial, ConnectPathKind.Local.ToString(), 300);
            ConnectionHistory.CommitPendingOutcome(opened: false, cancelledByOperator: false);
            var history = ConnectionHistory.Load(Serial);
            Assert.Single(history);
            Assert.Equal(ConnectPathPolicy.OpenFailedOutcome, history[0].Outcome);
        }

        [Fact]
        public void Control_an_open_that_opened_is_written_as_connected_whatever_was_pressed_after()
        {
            ConnectionHistory.Clear(Serial);
            ConnectionHistory.ArmPendingOutcome(Serial, ConnectPathKind.Local.ToString(), 300);
            ConnectionHistory.CommitPendingOutcome(opened: true, cancelledByOperator: true);
            var history = ConnectionHistory.Load(Serial);
            Assert.Single(history);
            Assert.Equal(ConnectPathPolicy.ConnectedOutcome, history[0].Outcome);
        }

        private static string RepoFile(string relative)
        {
            var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "globals.vb"))) dir = dir.Parent;
            Assert.True(dir != null, "the repository root was not found above the test assembly");
            return System.IO.File.ReadAllText(System.IO.Path.Combine(dir!.FullName, relative));
        }

        /// <summary>
        /// Every place the app writes an open's outcome asks whether the
        /// operator cancelled it, and the walk's dial records a failure only
        /// when he did not. Source pins: the VB app runs in no test.
        /// </summary>
        [Fact]
        public void Every_open_outcome_the_app_commits_asks_the_operators_cancel()
        {
            string globals = RepoFile("globals.vb");
            var calls = System.Text.RegularExpressions.Regex.Matches(globals, @"ConnectionHistory\.CommitPendingOutcome\(([^()]*(\([^()]*\))?[^()]*)\)");
            Assert.True(calls.Count >= 6, "the commit sites were not found (" + calls.Count + ")");
            foreach (System.Text.RegularExpressions.Match call in calls)
                Assert.Contains("OperatorCancelledThisConnect(", call.Value);
            Assert.Contains("CommitPendingOutcome(rv, OperatorCancelledThisConnect(startingRig))", globals);
            string leg = SourceMember.VisualBasic(globals, "Private Function RunWalkLeg(walk As Radios.ConnectWalk, ByRef suppressedAuthFailure As Boolean) As Boolean");
            int cancelled = leg.IndexOf("ElseIf OperatorCancelledThisConnect(RigControl) Then", StringComparison.Ordinal);
            int failed = leg.IndexOf("If(RigControl.LastConnectFailureReport?.Class.ToString(), \"failed\")", StringComparison.Ordinal);
            Assert.True(cancelled > 0 && failed > cancelled, "the walk's dial records a failure without asking the cancel first");
        }

        [Fact]
        public void A_failed_Connect_the_operator_cancelled_files_no_failure_on_a_LAN_dial_either()
        {
            string flexBase = RepoFile(System.IO.Path.Combine("Radios", "FlexBase.cs"));
            int failed = flexBase.IndexOf("Tracing.TraceLine(\"Connect failed\", TraceLevel.Error);", StringComparison.Ordinal);
            Assert.True(failed > 0, "Connect's failure branch was not found");
            int cancel = flexBase.IndexOf("if (ConnectEndedByOperatorCancel())", failed, StringComparison.Ordinal);
            int lan = flexBase.IndexOf("Class = ConnectFailureClass.LocalConnectFailed,", failed, StringComparison.Ordinal);
            int remote = flexBase.IndexOf("RecordConnectFailure(BuildRemoteConnectFailureReport(", failed, StringComparison.Ordinal);
            Assert.True(cancel > 0 && cancel < remote && cancel < lan, "a cancelled Connect can still file a failure");
            Assert.DoesNotContain("if (RemoteRig && _cancelRequested)", flexBase);
            Assert.Contains("private bool ConnectEndedByOperatorCancel() => _cancelRequested || AttemptCancelledElsewhere();", flexBase);
        }

        // ── Start: an Escape that landed before it cleared the rig's flag ──

        private static readonly FieldInfo InitialFreeSlices =
            typeof(FlexBase).GetField("initialFreeSlices", BindingFlags.NonPublic | BindingFlags.Instance)!;

        /// <summary>
        /// Start with the slice count already answered (none free), so its
        /// first wait returns at once and the open ends at its first
        /// question: cancelled, or no slices.
        /// </summary>
        private static string? StartWithNoSlices(FlexBase rig)
        {
            Assert.True(InitialFreeSlices != null, "FlexBase.initialFreeSlices is not where this test reaches it.");
            InitialFreeSlices!.SetValue(rig, 0);
            var sw = Stopwatch.StartNew();
            Assert.False(rig.Start());
            Assert.True(sw.ElapsedMilliseconds < 4000, $"Start took {sw.ElapsedMilliseconds} ms");
            return rig.LastStartFailureReason;
        }

        [Fact]
        public void Start_after_the_attempt_was_cancelled_ends_as_cancelled()
        {
            var rig = NewRig();
            rig.AttemptCancelledByOperator = () => true;
            Assert.Equal("Cancelled by user", StartWithNoSlices(rig));
            Assert.True(rig.CancelRequested);
        }

        [Fact]
        public void Control_Start_with_the_attempt_not_cancelled_goes_on_and_clears_the_rigs_old_flag()
        {
            var rig = NewRig();
            rig.RequestCancel();                       // an earlier attempt's cancel, on this rig
            rig.AttemptCancelledByOperator = () => false;
            Assert.Equal("No slices available", StartWithNoSlices(rig));
            Assert.False(rig.CancelRequested);
        }

        /// <summary>
        /// Every rig the app builds asks its connect attempt. Source pin: the
        /// wiring lives in the VB app, which no test runs.
        /// </summary>
        [Fact]
        public void Every_rig_the_app_builds_asks_its_connect_attempt()
        {
            var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "globals.vb"))) dir = dir.Parent;
            Assert.True(dir != null, "the repository root was not found above the test assembly");
            string globals = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!.FullName, "globals.vb"));
            string builder = SourceMember.VisualBasic(globals, "Private Function NewRigControl(why As String) As FlexBase");
            int made = builder.IndexOf("RigControl = New FlexBase(OpenParms)", StringComparison.Ordinal);
            int wired = builder.IndexOf("RigControl.AttemptCancelledByOperator = AddressOf ConnectAttemptCancelled", StringComparison.Ordinal);
            Assert.True(made > 0 && wired > made, "NewRigControl does not hand the new rig its connect attempt");
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(globals, @"New FlexBase\("));
        }
    }
}
