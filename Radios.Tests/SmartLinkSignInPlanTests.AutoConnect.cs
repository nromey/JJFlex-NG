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
            // No local discovery: the API counts as already started. The flag is
            // static, so its value is put back after the run.
            FieldInfo apiStarted = typeof(FlexBase).GetField("_apiInit", BindingFlags.NonPublic | BindingFlags.Static)!;
            bool wasStarted = (bool)apiStarted.GetValue(null)!;
            apiStarted.SetValue(null, true);
            var config = new AutoConnectConfig
            {
                Enabled = true,
                RadioSerial = Radio6300,
                RadioName = "Test 6300",
                SmartLinkAccountEmail = account.Email,
            };
            FlexBase.SharedAccountManager.SaveAccount(account);
            try
            {
                return (bool)TryAutoConnectRemoteMethod!.Invoke(rig, new object?[] { config, 30000, false })!;
            }
            finally
            {
                FlexBase.SharedAccountManager.DeleteAccount(account.FriendlyName);
                apiStarted.SetValue(null, wasStarted);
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
    }
}
