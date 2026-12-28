#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Flex.Smoothlake.FlexLib;
using Radios;
using Radios.SmartLink;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1387 with #1388 folded in: a SmartLink pass knows whether its radio
    /// list arrived. Noel's ruling of 2026-12-11: the list outcome comes from
    /// the operation that fetched it, not the transport; a REUSED session that
    /// sends no list is cycled after a short wait; a FRESH session keeps the
    /// full wait; a fresh session that also stays quiet is not live and stays
    /// retryable; a confirmed empty list stays usable.
    /// </summary>
    /// <remarks>
    /// <para>Driven through the real <c>setupRemote</c>, over real session
    /// owners on the mock SmartLink server (this class's harness). The sign-in
    /// is the radio's own saved account with an id token that has not
    /// expired, so no token is refreshed and nothing reaches a network. Every
    /// sign-in window is stood in for (<c>SignInWindowsForTest</c>) and
    /// interactive sign-in is off, so no window can be built. The rig's
    /// speech is suppressed, so nothing can reach a screen reader. The
    /// account file the sign-in stamps is the test process's throwaway tree
    /// (<see cref="TestSettingsRoot"/>).</para>
    /// <para>The field case (2026-11-20 11:11, #1233's session): the pass
    /// reused a held session that was already registered, no list came, the
    /// wait ran the whole ten seconds, then the cycled session had its list
    /// in about 60 ms.</para>
    /// </remarks>
    public sealed partial class SmartLinkSignInPlanTests
    {
        private static readonly MethodInfo SetupRemoteMethod =
            typeof(FlexBase).GetMethod("setupRemote", BindingFlags.NonPublic | BindingFlags.Instance)!;

        /// <summary>The mock server the harness made last for the account, or null before any.</summary>
        private MockWanServer? NewestWan(string account)
        {
            lock (_servers) return _servers.TryGetValue(account, out var w) ? w : null;
        }

        /// <summary>
        /// A three-part token whose payload's <c>exp</c> is an hour away: what
        /// <see cref="SmartLinkAccountManager.IsJwtExpired"/> reads, so the
        /// silent sign-in hands it back without refreshing anything.
        /// </summary>
        private static string UnexpiredToken()
        {
            static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
            long exp = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
            return B64("{\"alg\":\"none\"}") + "." + B64("{\"exp\":" + exp + "}") + ".sig";
        }

        /// <summary>A rig whose pass signs in as <paramref name="account"/> silently and can build no window and say nothing.</summary>
        private (FlexBase rig, SmartLinkAccount account) PassRig(string account)
        {
            var rig = NewRig();
            rig.SuppressSpeech = true;
            rig.SignInWindowsForTest = _ => throw new InvalidOperationException(
                "A sign-in window was asked for; this test signs in silently and must build none.");
            var saved = new SmartLinkAccount
            {
                Email = account,
                FriendlyName = account,
                IdToken = UnexpiredToken(),
                ExpiresAt = DateTime.UtcNow.AddDays(1),
            };
            Assert.False(SmartLinkAccountManager.IsJwtExpired(saved.IdToken), "the harness's token reads as expired");
            return (rig, saved);
        }

        /// <summary>One pass, as the picker's discovery callback runs it: interactive sign-in off.</summary>
        private static bool RunPass(FlexBase rig, SmartLinkAccount account)
        {
            Assert.True(SetupRemoteMethod != null, "FlexBase.setupRemote is not where this test reaches it.");
            return (bool)SetupRemoteMethod!.Invoke(rig, new object?[] { false, account })!;
        }

        /// <summary>
        /// For servers that send nothing: each wait for a radio list is over at
        /// once, its time run out, and its length noted. The waits themselves
        /// run in real time in the tests where a list comes late.
        /// </summary>
        private static List<int> ListWaitsRunOutAtOnce(FlexBase rig)
        {
            var waits = new List<int>();
            rig.RadioListWaitForTest = (answered, ms) => { waits.Add(ms); return answered(); };
            return waits;
        }

        /// <summary>
        /// A held session for the account: connected, its registration already
        /// claimed (presence's auto-register), and no list on this connection.
        /// The server will send it nothing: the reused session of 2026-11-20.
        /// </summary>
        private (IWanSessionOwner session, MockWanServer wan) HeldRegisteredQuiet(string account)
        {
            var (session, wan) = ConnectedNotYetListed(account);
            Assert.True(session.TryClaimRegistration(), "the held session's registration was already claimed");
            return (session, wan);
        }

        /// <summary>
        /// The server answers the NEXT session's registration with this list,
        /// the way a fresh SmartLink session does in the field.
        /// </summary>
        private Task AnswerTheNextSession(string account, MockWanServer? notThis, Radio[] list, int delayMs = 0)
            => Task.Run(() =>
            {
                MockWanServer? next = null;
                WaitUntil(() => (next = NewestWan(account)) != null && !ReferenceEquals(next, notThis)
                                && next.SendRegisterCallCount > 0,
                    "no new session registered for " + account, 30000);
                if (delayMs > 0) Thread.Sleep(delayMs);
                next!.RaiseWanRadioRadioListReceived(list);
            });

        /// <summary>
        /// #1388: a reused session that sends no list is cycled after the
        /// short wait, and the fresh session's list answers the pass. It used
        /// to wait the whole ten seconds first. The pass ends well inside the
        /// full wait, and it did wait (it did not give up at once).
        /// </summary>
        [Fact]
        public async Task A_reused_session_with_no_list_is_cycled_after_the_short_wait()
        {
            var (held, heldWan) = HeldRegisteredQuiet(Operator);
            var (rig, account) = PassRig(Operator);
            var server = AnswerTheNextSession(Operator, heldWan, new[] { WanRadio(Radio6300) });

            var sw = Stopwatch.StartNew();
            bool listed = RunPass(rig, account);
            sw.Stop();
            await server;

            Assert.True(listed, "the cycled session's list did not answer the pass");
            Assert.True(heldWan.DisconnectCallCount > 0, "the quiet reused session was never cycled");
            Assert.False(ReferenceEquals(heldWan, NewestWan(Operator)), "no fresh session was dialled");
            Assert.True(sw.ElapsedMilliseconds >= FlexBase.ReusedSessionListWaitMs - 200,
                $"The pass ended after {sw.ElapsedMilliseconds} ms: it did not wait for the reused session's list at all.");
            Assert.True(sw.ElapsedMilliseconds < FlexBase.FreshSessionListWaitMs - 3000,
                $"The pass took {sw.ElapsedMilliseconds} ms: the reused session was given the full wait before it was cycled (#1388).");
            Assert.Equal(RemotePassOutcome.Live, rig.RemotePassOutcome);
            Assert.Equal(Operator, rig.RemotePassAccount);
        }

        /// <summary>
        /// A session the pass dials itself keeps the full wait: a list that
        /// takes longer than the short wait still answers it, on that same
        /// session, with no cycle. The slow-link case the ruling protects.
        /// </summary>
        [Fact]
        public async Task A_fresh_session_waits_the_full_time_for_a_slow_list()
        {
            var (rig, account) = PassRig(Operator);
            const int slowListMs = FlexBase.ReusedSessionListWaitMs + 1000;
            var server = AnswerTheNextSession(Operator, notThis: null, new[] { WanRadio(Radio6300) }, slowListMs);

            var sw = Stopwatch.StartNew();
            bool listed = RunPass(rig, account);
            sw.Stop();
            await server;

            var wan = NewestWan(Operator)!;
            Assert.True(listed, "the slow list did not answer the pass");
            Assert.Equal(0, wan.DisconnectCallCount);
            Assert.True(sw.ElapsedMilliseconds >= slowListMs, "the list cannot have arrived before it was sent");
            Assert.Equal(RemotePassOutcome.Live, rig.RemotePassOutcome);
        }

        /// <summary>
        /// #1387 repair round 1 (Codex): a session that was already connected
        /// but NOT yet registered is registered by this call, so its first
        /// list is this call's answer and gets the full wait. A list that
        /// takes longer than the short wait answers the pass on that same
        /// session, with no cycle. The registered-and-quiet case above still
        /// cycles at the short wait.
        /// </summary>
        [Fact]
        public async Task A_connected_session_this_call_registers_waits_the_full_time()
        {
            var (_, wan) = ConnectedNotYetListed(Operator);
            Assert.Equal(0, wan.SendRegisterCallCount);   // control: nobody has registered it yet
            var (rig, account) = PassRig(Operator);
            const int slowListMs = FlexBase.ReusedSessionListWaitMs + 1000;
            var server = Task.Run(() =>
            {
                WaitUntil(() => wan.SendRegisterCallCount > 0, "the pass never registered the held session", 30000);
                Thread.Sleep(slowListMs);
                wan.RaiseWanRadioRadioListReceived(new[] { WanRadio(Radio6300) });
            });

            var sw = Stopwatch.StartNew();
            bool listed = RunPass(rig, account);
            sw.Stop();
            await server;

            Assert.True(listed, "the first list of a session this call registered did not answer the pass");
            Assert.True(ReferenceEquals(wan, NewestWan(Operator)), "the session this call registered was cycled before its first list could come");
            Assert.Equal(0, wan.DisconnectCallCount);
            Assert.True(sw.ElapsedMilliseconds >= slowListMs, "the list cannot have arrived before it was sent");
            Assert.Equal(RemotePassOutcome.Live, rig.RemotePassOutcome);
        }

        /// <summary>
        /// #1387: the reused session sends nothing, and the cycled fresh one
        /// connects and stays quiet too. The transport is up, and the pass is
        /// still not live: <see cref="RemotePassOutcome.ListNotArrived"/>, so
        /// Enter on a radio looks again. It used to land Live.
        /// </summary>
        [Fact]
        public void A_fresh_session_that_stays_quiet_too_is_not_live_while_its_transport_is_up()
        {
            var (_, heldWan) = HeldRegisteredQuiet(Operator);
            var (rig, account) = PassRig(Operator);
            var waits = ListWaitsRunOutAtOnce(rig);

            bool listed = RunPass(rig, account);

            Assert.False(listed);
            Assert.Equal(new[] { FlexBase.ReusedSessionListWaitMs, FlexBase.FreshSessionListWaitMs }, waits);
            Assert.False(ReferenceEquals(heldWan, NewestWan(Operator)), "the quiet reused session was never cycled");
            Assert.True(rig.IsSmartLinkSessionLive,
                "Control: the fresh session's transport is up, which is exactly why the transport cannot be what says the list is live.");
            Assert.Equal(RemotePassOutcome.ListNotArrived, rig.RemotePassOutcome);
            Assert.False(RemotePassOutcomes.ListIsLive(rig.RemotePassOutcome));
            Assert.Equal(Operator, rig.RemotePassAccount);
        }

        /// <summary>
        /// A confirmed empty list is an answer: the pass lands live and empty,
        /// not failed and not retried.
        /// </summary>
        [Fact]
        public async Task A_confirmed_empty_list_lands_live_and_empty()
        {
            var (rig, account) = PassRig(Operator);
            var server = AnswerTheNextSession(Operator, notThis: null, Array.Empty<Radio>());

            bool listed = RunPass(rig, account);
            await server;

            Assert.False(listed);
            Assert.Equal(0, NewestWan(Operator)!.DisconnectCallCount);
            Assert.Equal(RemotePassOutcome.LiveEmpty, rig.RemotePassOutcome);
            Assert.True(RemotePassOutcomes.ListIsLive(rig.RemotePassOutcome));
        }

        /// <summary>
        /// One layer owns the empty-list sentence (#1387): setupRemote no
        /// longer speaks it, nor anything else. The picker's landing and the
        /// connect walk's verdict are its callers' own sentences. Structural:
        /// the rig's speech is suppressed in the behavioural tests above, so
        /// this reads the method's body.
        /// </summary>
        [Fact]
        public void The_pass_itself_speaks_no_result_sentence()
        {
            string setup = Body(FlexBasePartials.JoinedText(), "private bool setupRemote(");
            Assert.Contains("goto setupRemoteDone;", setup, StringComparison.Ordinal);   // control: the body was read
            Assert.DoesNotContain("ScreenReaderOutput.Speak(", setup, StringComparison.Ordinal);
            Assert.DoesNotContain("\"connect.smartlink.no_radios\"", setup, StringComparison.Ordinal);
        }

        /// <summary>
        /// The rule itself, on values: the list's fate decides, whatever the
        /// transport says; only a pass that asked for no list falls back to
        /// the session; the operator's cancel decides first.
        /// </summary>
        [Fact]
        public void The_pass_outcome_comes_from_the_list_not_the_transport()
        {
            Assert.Equal(SmartLinkPassList.Listed, FlexBase.PassListFrom(SmartLinkConnectResult.Success));
            Assert.Equal(SmartLinkPassList.ListedEmpty, FlexBase.PassListFrom(SmartLinkConnectResult.NoRadios));
            Assert.Equal(SmartLinkPassList.NotArrived, FlexBase.PassListFrom(SmartLinkConnectResult.ConnectFailed));
            Assert.Equal(SmartLinkPassList.SignInRefused, FlexBase.PassListFrom(SmartLinkConnectResult.AuthFailed));
            Assert.Equal(SmartLinkPassList.NotAsked, FlexBase.PassListFrom(null));

            foreach (bool sessionLive in new[] { true, false })
            {
                Assert.Equal(RemotePassOutcome.Live, RemotePassOutcomes.For(SmartLinkPassList.Listed, sessionLive, false));
                Assert.Equal(RemotePassOutcome.LiveEmpty, RemotePassOutcomes.For(SmartLinkPassList.ListedEmpty, sessionLive, false));
                Assert.Equal(RemotePassOutcome.ListNotArrived, RemotePassOutcomes.For(SmartLinkPassList.NotArrived, sessionLive, false));
                Assert.Equal(RemotePassOutcome.NotLive, RemotePassOutcomes.For(SmartLinkPassList.SignInRefused, sessionLive, false));
                Assert.Equal(RemotePassOutcome.SignInCancelled, RemotePassOutcomes.For(SmartLinkPassList.Listed, sessionLive, true));
            }
            Assert.Equal(RemotePassOutcome.Live, RemotePassOutcomes.For(SmartLinkPassList.NotAsked, true, false));
            Assert.Equal(RemotePassOutcome.NotLive, RemotePassOutcomes.For(SmartLinkPassList.NotAsked, false, false));

            Assert.True(RemotePassOutcomes.ListIsLive(RemotePassOutcome.Live));
            Assert.True(RemotePassOutcomes.ListIsLive(RemotePassOutcome.LiveEmpty));
            Assert.False(RemotePassOutcomes.ListIsLive(RemotePassOutcome.ListNotArrived));
            Assert.False(RemotePassOutcomes.ListIsLive(RemotePassOutcome.NotLive));
            Assert.False(RemotePassOutcomes.ListIsLive(RemotePassOutcome.SignInCancelled));

            Assert.Equal(FlexBase.ReusedSessionListWaitMs, FlexBase.ListWaitFor(true, FlexBase.ReusedSessionListWaitMs));
            Assert.Equal(FlexBase.FreshSessionListWaitMs, FlexBase.ListWaitFor(false, FlexBase.ReusedSessionListWaitMs));
        }
    }
}
