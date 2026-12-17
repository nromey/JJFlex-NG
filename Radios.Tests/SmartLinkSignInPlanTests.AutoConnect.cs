#nullable enable

using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using Radios;
using Radios.SmartLink;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1405: the startup auto-connect over SmartLink gets #1387's treatment.
    /// A held session that is already registered and sends no list is given
    /// the short wait and then cycled to a fresh session, as the picker's pass
    /// does. Before, the auto-connect gave it the full ten seconds and then
    /// failed with no cycle.
    /// </summary>
    /// <remarks>
    /// Driven through the real <c>TryAutoConnectRemote</c>, on the same mock
    /// SmartLink server harness as the picker's tests (ListArrival). The rig
    /// is marked as already holding FlexLib's API, so <c>apiInit</c> starts no
    /// local discovery and opens no socket. The account is saved into the
    /// process's throwaway settings tree for the run and removed after; its id
    /// token has not expired and it has no refresh token, so nothing is
    /// refreshed and no sign-in window can be asked for (each is replaced
    /// with one that throws). The rig's speech is suppressed.
    /// </remarks>
    public sealed partial class SmartLinkSignInPlanTests
    {
        private static readonly MethodInfo TryAutoConnectRemoteMethod =
            typeof(FlexBase).GetMethod("TryAutoConnectRemote", BindingFlags.NonPublic | BindingFlags.Instance)!;

        /// <summary>One startup auto-connect for the account, as the startup walk's last leg runs it.</summary>
        private static bool RunAutoConnect(FlexBase rig, SmartLinkAccount account)
        {
            Assert.True(TryAutoConnectRemoteMethod != null, "FlexBase.TryAutoConnectRemote is not where this test reaches it.");
            // No local discovery: this rig's API start is replaced (repair round
            // 1). It used to set the process-wide _apiInit flag, which another
            // rig's constructor or Dispose could reset or act on meanwhile.
            rig.ApiInitOverride = _ => { };
            var config = new AutoConnectConfig
            {
                Enabled = true,
                RadioSerial = Radio6300,
                RadioName = "Test 6300",
                SmartLinkAccountEmail = account.Email,
            };
            try
            {
                FlexBase.SharedAccountManager.SaveAccount(account);
                return (bool)TryAutoConnectRemoteMethod!.Invoke(rig, new object?[] { config, 30000, false })!;
            }
            finally
            {
                FlexBase.SharedAccountManager.DeleteAccount(account.FriendlyName);
            }
        }

        [Fact]
        public async Task The_startup_auto_connect_cycles_a_quiet_reused_session_after_the_short_wait()
        {
            var (_, heldWan) = HeldRegisteredQuiet(Operator);
            var (rig, account) = PassRig(Operator);
            var server = AnswerTheNextSession(Operator, heldWan, new[] { WanRadio(Radio6300) });

            var sw = Stopwatch.StartNew();
            bool connected = RunAutoConnect(rig, account);
            sw.Stop();
            await server;

            Assert.True(connected, "the cycled session's list did not answer the auto-connect");
            Assert.True(heldWan.DisconnectCallCount > 0, "the quiet reused session was never cycled");
            Assert.False(ReferenceEquals(heldWan, NewestWan(Operator)), "no fresh session was dialled");
            Assert.True(sw.ElapsedMilliseconds >= FlexBase.ReusedSessionListWaitMs - 200,
                $"The auto-connect ended after {sw.ElapsedMilliseconds} ms: it did not wait for the reused session's list at all.");
            Assert.True(sw.ElapsedMilliseconds < FlexBase.FreshSessionListWaitMs - 3000,
                $"The auto-connect took {sw.ElapsedMilliseconds} ms: the reused session was given the full wait before it was cycled.");
        }

        /// <summary>
        /// Which way the startup path ends when the cycled session stays quiet
        /// too (reported for #1406): the fresh session gets the full wait, the
        /// connect fails as a session setup failure, and the auto-connect
        /// returns false so the startup walk moves on or ends. Its sentence is
        /// unchanged ("SmartLink connection failed", suppressed here).
        /// </summary>
        [Fact]
        public void When_the_cycled_session_stays_quiet_too_the_auto_connect_fails_as_session_setup()
        {
            var (_, heldWan) = HeldRegisteredQuiet(Operator);
            var (rig, account) = PassRig(Operator);

            var sw = Stopwatch.StartNew();
            bool connected = RunAutoConnect(rig, account);
            sw.Stop();

            Assert.False(connected);
            Assert.True(heldWan.DisconnectCallCount > 0, "the quiet reused session was never cycled");
            Assert.True(sw.ElapsedMilliseconds >= FlexBase.FreshSessionListWaitMs,
                $"The fresh session after the cycle was not given the full wait ({sw.ElapsedMilliseconds} ms).");
            Assert.Equal(ConnectFailureClass.SessionSetupFailed, rig.LastConnectFailureReport?.Class);
        }

        /// <summary>
        /// Repair round 1 (Codex's blocker): Escape on the Connecting window
        /// during the first, stalled wait. The wait still runs out, but the
        /// leg ends as cancelled: no cycle, no second dial, no failure filed.
        /// It used to cycle and dial a fresh session after the cancel.
        /// </summary>
        [Fact]
        public void Escape_during_the_first_wait_ends_the_leg_with_no_cycle_and_no_second_dial()
        {
            var (_, heldWan) = HeldRegisteredQuiet(Operator);
            var (rig, account) = PassRig(Operator);
            // Its own thread, not the pool: a busy pool can run a delayed
            // cancel after the whole connect is over.
            long cancelledAt = -1;
            var sw = Stopwatch.StartNew();
            var escape = new System.Threading.Thread(() =>
            {
                System.Threading.Thread.Sleep(500);
                rig.RequestCancel();
                cancelledAt = sw.ElapsedMilliseconds;
            }) { IsBackground = true };
            escape.Start();

            bool connected = RunAutoConnect(rig, account);
            sw.Stop();
            Assert.True(escape.Join(5000), "the cancel thread never finished");

            Assert.True(cancelledAt >= 0 && cancelledAt < FlexBase.ReusedSessionListWaitMs,
                $"the cancel landed at {cancelledAt} ms, not during the first wait; this run proves nothing");
            Assert.False(connected);
            Assert.Equal(0, heldWan.DisconnectCallCount);
            Assert.True(ReferenceEquals(heldWan, NewestWan(Operator)), "a fresh session was dialled after the cancel");
            Assert.True(sw.ElapsedMilliseconds < FlexBase.FreshSessionListWaitMs,
                $"The cancelled leg took {sw.ElapsedMilliseconds} ms: it went on to a second wait.");
            Assert.Null(rig.LastConnectFailureReport);
        }

        /// <summary>
        /// The cancel asked again after the cycle and its silent sign-in work:
        /// a cancel that lands there dials nothing.
        /// </summary>
        [Fact]
        public void A_cancel_after_the_cycle_dials_no_second_session()
        {
            var (held, heldWan) = HeldRegisteredQuiet(Operator);
            _coordinator.SetActiveSession(held.SessionId);    // as the first connect leaves it
            var (rig, _) = PassRig(Operator);
            int asked = 0;
            Func<bool> cancelled = () => ++asked >= 2;         // not yet before the cycle; cancelled after it
            MethodInfo cycle = typeof(FlexBase).GetMethod("CycleAndRetrySmartLink", BindingFlags.NonPublic | BindingFlags.Instance)!;
            Assert.True(cycle != null, "FlexBase.CycleAndRetrySmartLink is not where this test reaches it.");

            var sw = Stopwatch.StartNew();
            object result = cycle!.Invoke(rig, new object?[] { UnexpiredToken(), cancelled })!;
            sw.Stop();

            Assert.Equal("ConnectFailed", result.ToString());
            Assert.Equal(2, asked);
            Assert.True(heldWan.DisconnectCallCount > 0, "the session was not cycled before the second question");
            // No second dial: nothing registered on any session made after the
            // cycle, and no list wait was run (a dial waits up to ten seconds).
            System.Threading.Thread.Sleep(300);
            var newest = NewestWan(Operator);
            Assert.True(ReferenceEquals(newest, heldWan) || newest!.SendRegisterCallCount == 0,
                "a session made after the cycle was registered: the retry dialled after the cancel");
            Assert.True(sw.ElapsedMilliseconds < 2000, $"the cancelled retry waited {sw.ElapsedMilliseconds} ms");
        }

        /// <summary>
        /// The fixture no longer touches the process-wide API flag: the rig's
        /// own seam stands in for the API start.
        /// </summary>
        [Fact]
        public void The_auto_connect_fixture_leaves_the_process_wide_api_flag_alone()
        {
            FieldInfo apiStarted = typeof(FlexBase).GetField("_apiInit", BindingFlags.NonPublic | BindingFlags.Static)!;
            var (_, heldWan) = HeldRegisteredQuiet(Operator);
            var (rig, account) = PassRig(Operator);
            var server = AnswerTheNextSession(Operator, heldWan, new[] { WanRadio(Radio6300) });
            bool before = (bool)apiStarted.GetValue(null)!;
            int seamCalls = 0;
            rig.ApiInitOverride = _ => seamCalls++;

            Assert.True(RunAutoConnectThroughTheSeam(rig, account));
            server.Wait(30000);

            Assert.Equal(1, seamCalls);
            Assert.Equal(before, (bool)apiStarted.GetValue(null)!);
        }

        // ── Repair round 2 (#1405): the whole startup walk, not just its leg ──

        /// <summary>
        /// The startup walk itself, <c>TryAutoConnect</c>, with the radio's
        /// stored path chain as given (an empty one means the derived chain,
        /// SmartLink first then local, for a remote radio), and Escape on the
        /// Connecting window during the leg's first, stalled wait. The chain is
        /// put back afterwards. Counts the local leg's API starts.
        /// </summary>
        private (bool connected, bool saidItFailed, int localStarts, long cancelledAt, long walkMs) RunTheWalkAndCancel(
            FlexBase rig, SmartLinkAccount account, System.Collections.Generic.List<ConnectPathKind> chain)
        {
            int localStarts = 0;
            rig.ApiInitOverride = force => { if (force) localStarts++; };
            var config = new AutoConnectConfig
            {
                Enabled = true,
                RadioSerial = Radio6300,
                RadioName = "Test 6300",
                IsRemote = true,
                SmartLinkAccountEmail = account.Email,
            };
            var stored = RadioConfig.LoadForRadio(Radio6300);
            var heldChain = stored.PathChain;
            stored.PathChain = chain;
            Assert.True(stored.SaveForRadio(Radio6300), "the test could not store the radio's path chain");
            long cancelledAt = -1;
            var sw = Stopwatch.StartNew();
            var escape = new System.Threading.Thread(() =>
            {
                System.Threading.Thread.Sleep(500);
                rig.RequestCancel();
                cancelledAt = sw.ElapsedMilliseconds;
            }) { IsBackground = true };
            try
            {
                FlexBase.SharedAccountManager.SaveAccount(account);
                escape.Start();
                bool connected = rig.TryAutoConnect(config, 3000);
                long walkMs = sw.ElapsedMilliseconds;
                Assert.True(escape.Join(5000), "the cancel thread never finished");
                return (connected, rig.AutoConnectSaidItFailed, localStarts, cancelledAt, walkMs);
            }
            finally
            {
                FlexBase.SharedAccountManager.DeleteAccount(account.FriendlyName);
                var back = RadioConfig.LoadForRadio(Radio6300);
                back.PathChain = heldChain;
                back.SaveForRadio(Radio6300);
            }
        }

        [Fact]
        public void Escape_on_the_only_SmartLink_leg_ends_the_walk_with_no_failure_verdict()
        {
            HeldRegisteredQuiet(Operator);
            var (rig, account) = PassRig(Operator);

            var run = RunTheWalkAndCancel(rig, account, new() { ConnectPathKind.SmartLink });

            Assert.True(run.cancelledAt >= 0 && run.cancelledAt < FlexBase.ReusedSessionListWaitMs,
                $"the cancel landed at {run.cancelledAt} ms, not during the first wait; this run proves nothing");
            Assert.False(run.connected);
            Assert.True(run.walkMs > run.cancelledAt, $"the walk ended at {run.walkMs} ms, before the cancel at {run.cancelledAt} ms; this run proves nothing");
            Assert.True(rig.CancelRequested, "positive control: the walk saw the cancel");
            Assert.False(run.saidItFailed, "a cancelled walk said it could not connect");
            Assert.Equal(0, run.localStarts);
        }

        [Fact]
        public void Escape_on_a_SmartLink_leg_with_another_leg_after_it_ends_the_walk_there_and_quietly()
        {
            HeldRegisteredQuiet(Operator);
            var (rig, account) = PassRig(Operator);

            var run = RunTheWalkAndCancel(rig, account, new());     // derived: SmartLink, then local

            Assert.True(run.cancelledAt >= 0 && run.cancelledAt < FlexBase.ReusedSessionListWaitMs,
                $"the cancel landed at {run.cancelledAt} ms, not during the first wait; this run proves nothing");
            Assert.False(run.connected);
            Assert.True(run.walkMs > run.cancelledAt, $"the walk ended at {run.walkMs} ms, before the cancel at {run.cancelledAt} ms; this run proves nothing");
            Assert.False(run.saidItFailed);
            Assert.Equal(0, run.localStarts);                        // the local leg is never walked
        }

        // ── Repair round 3 (#1405, Codex's blocker): Escape during sign-in preparation ──

        /// <summary>A token whose payload's <c>exp</c> is an hour gone.</summary>
        private static string ExpiredToken()
        {
            static string B64(string s) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(s))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
            long exp = DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds();
            return B64("{\"alg\":\"none\"}") + "." + B64("{\"exp\":" + exp + "}") + ".sig";
        }

        /// <summary>
        /// The startup leg with an expired id token, the operator's cancel
        /// already set or not when the refresh returns (no refresh token, so
        /// the refresh is skipped and the leg is where it would be the moment a
        /// real one came back). Counts sign-in windows asked for and API
        /// starts; every sign-in window ends as the operator's own Cancel.
        /// </summary>
        private (bool connected, int signIns, int apiStarts) RunExpiredLeg(bool escapeDuringRefresh)
        {
            var (rig, account) = PassRig(Operator);
            account.IdToken = ExpiredToken();
            Assert.True(SmartLinkAccountManager.IsJwtExpired(account.IdToken), "the expired token reads as unexpired");
            int signIns = 0, apiStarts = 0;
            rig.SignInWindowsForTest = _ => { signIns++; return (System.Windows.Forms.DialogResult.Cancel, null, false); };
            if (escapeDuringRefresh) rig.RequestCancel();
            rig.ApiInitOverride = _ => apiStarts++;
            bool connected = RunAutoConnectThroughTheSeam(rig, account);
            Assert.Null(rig.LastConnectFailureReport);
            return (connected, signIns, apiStarts);
        }

        [Fact]
        public void Escape_during_the_refresh_asks_for_no_sign_in_window_and_dials_nothing()
        {
            var run = RunExpiredLeg(escapeDuringRefresh: true);
            Assert.False(run.connected);
            Assert.Equal(0, run.signIns);
            Assert.Equal(0, run.apiStarts);
        }

        [Fact]
        public void Control_with_no_Escape_an_expired_token_asks_for_the_sign_in_window()
        {
            var run = RunExpiredLeg(escapeDuringRefresh: false);
            Assert.False(run.connected);          // the window was cancelled
            Assert.Equal(1, run.signIns);         // but it was reached: the test's road is the real one
            Assert.Equal(0, run.apiStarts);
        }

        [Fact]
        public void Escape_during_the_refresh_with_a_good_token_dials_nothing()
        {
            var (rig, account) = PassRig(Operator);
            int apiStarts = 0;
            rig.ApiInitOverride = _ => apiStarts++;
            rig.RequestCancel();
            Assert.False(RunAutoConnectThroughTheSeam(rig, account));
            Assert.Equal(0, apiStarts);
            Assert.Null(rig.LastConnectFailureReport);
        }

        /// <summary>
        /// The automatic retries after a failed open are quiet after a cancel
        /// (#1436, repair round 3, Codex's note), as the startup pass and Try
        /// Again are: the Connecting window has said the attempt was cancelled.
        /// Source pin: the retries live in the VB app, which no test runs.
        /// </summary>
        [Fact]
        public void The_retries_after_a_failed_open_say_no_failure_after_a_cancel()
        {
            string globals = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "globals.vb"));
            // Each verdict's own trace line opens the branch that speaks it.
            foreach (string verdict in new[] { "OpenTheRadio:retry also failed", "OpenTheRadio:all retry attempts failed" })
            {
                int said = globals.IndexOf(verdict, StringComparison.Ordinal);
                Assert.True(said > 0, $"the verdict traced as '{verdict}' is not where this test reads it");
                int quiet = globals.LastIndexOf("If Not rv AndAlso WalkCancelled() Then", said, StringComparison.Ordinal);
                int elseIf = globals.LastIndexOf("ElseIf Not rv Then", said, StringComparison.Ordinal);
                Assert.True(quiet > 0 && elseIf > quiet && said - quiet < 1200,
                    $"the verdict traced as '{verdict}' is not behind a cancel check");
            }
        }

        private static string RepoRoot()
        {
            var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "globals.vb"))) dir = dir.Parent;
            Assert.True(dir != null, "the repository root was not found above the test assembly");
            return dir!.FullName;
        }

        /// <summary>As <see cref="RunAutoConnect"/>, keeping a seam the test set itself.</summary>
        private static bool RunAutoConnectThroughTheSeam(FlexBase rig, SmartLinkAccount account)
        {
            var config = new AutoConnectConfig
            {
                Enabled = true,
                RadioSerial = Radio6300,
                RadioName = "Test 6300",
                SmartLinkAccountEmail = account.Email,
            };
            try
            {
                FlexBase.SharedAccountManager.SaveAccount(account);
                return (bool)TryAutoConnectRemoteMethod!.Invoke(rig, new object?[] { config, 30000, false })!;
            }
            finally
            {
                FlexBase.SharedAccountManager.DeleteAccount(account.FriendlyName);
            }
        }
    }
}
