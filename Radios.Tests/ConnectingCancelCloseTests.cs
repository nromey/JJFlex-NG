using System;
using System.IO;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// After Escape cancels a connect, the foreground goes to JJ Flexible's own
    /// window and not to the window behind it. On the bench (2026-12-17 21:57:40)
    /// the Escape came 3 ms after the Connecting window appeared, on the route
    /// where the shell is shown mid-connect. The window's own 250 ms close ran
    /// before the shell adopted it (the adoption comes about 750 ms in), so it
    /// closed with no owner, handed the foreground to nobody, and the trace held
    /// none of the hand-over lines every successful connect that evening wrote.
    /// </summary>
    public class ConnectingCancelCloseTests
    {
        [Fact]
        public void A_cancelled_window_whose_owner_is_still_coming_waits_for_it()
        {
            Assert.False(ConnectingCancelClose.CloseNow(ownerExpected: true, owned: false, msSinceCancel: ConnectingCancelClose.FirstLookMs));
            Assert.False(ConnectingCancelClose.CloseNow(ownerExpected: true, owned: false, msSinceCancel: 760));
            Assert.True(ConnectingCancelClose.CloseNow(ownerExpected: true, owned: true, msSinceCancel: 760));
        }

        [Fact]
        public void Control_a_window_with_an_owner_or_none_coming_closes_at_the_first_look()
        {
            Assert.True(ConnectingCancelClose.CloseNow(ownerExpected: false, owned: true, msSinceCancel: ConnectingCancelClose.FirstLookMs));
            // The SmartLink pass window: no connect behind it, and maybe no picker to own it.
            Assert.True(ConnectingCancelClose.CloseNow(ownerExpected: false, owned: false, msSinceCancel: ConnectingCancelClose.FirstLookMs));
        }

        [Fact]
        public void A_window_nobody_adopts_still_closes_at_the_ceiling()
        {
            Assert.False(ConnectingCancelClose.CloseNow(true, false, ConnectingCancelClose.OwnerWaitCeilingMs - 1));
            Assert.True(ConnectingCancelClose.CloseNow(true, false, ConnectingCancelClose.OwnerWaitCeilingMs));
            // The ceiling has to sit past the adoption: shell shown about 250 ms
            // after the window, then a 500 ms settle before the adoption.
            Assert.True(ConnectingCancelClose.OwnerWaitCeilingMs >= 1500);
            Assert.True(ConnectingCancelClose.RecheckMs < ConnectingCancelClose.FirstLookMs);
        }

        [Fact]
        public void The_window_asks_the_rule_before_it_closes_and_says_when_it_has_no_owner()
        {
            string form = File.ReadAllText(Path.Combine(CaptureMeterSetTests.RepoRoot(), "ConnectingForm.vb")).Replace("\r\n", "\n");

            string cancel = Member(form, "Private Sub RequestCancel(announcement As String)");
            int ask = cancel.IndexOf("Radios.ConnectingCancelClose.CloseNow(_ownerExpected, owned, waited)", StringComparison.Ordinal);
            int close = cancel.IndexOf("Try : Close() : Catch : End Try", StringComparison.Ordinal);
            Assert.True(ask > 0 && close > ask, "the cancel's close no longer asks whether the window's owner has arrived");
            Assert.Contains("owned = _ownerHandle <> IntPtr.Zero", cancel, StringComparison.Ordinal);

            // Expected only for a connect's window created with no owner.
            Assert.Contains("_ownerExpected = ownerHandle = IntPtr.Zero AndAlso cancelCallback IsNot Nothing", form, StringComparison.Ordinal);

            // An unowned close is said, not silent: its silence is what hid this on the bench.
            string hand = Member(form, "Private Sub HandForegroundToOwner()");
            Assert.Contains("closing with no owner", hand, StringComparison.Ordinal);
            Assert.DoesNotContain("If _ownerHandle = IntPtr.Zero OrElse Not IsHandleCreated Then Return", hand, StringComparison.Ordinal);
        }

        private static string Member(string source, string header)
        {
            int at = source.IndexOf(header, StringComparison.Ordinal);
            Assert.True(at >= 0, "not found: " + header);
            int stop = source.IndexOf("\n    End Sub", at, StringComparison.Ordinal);
            Assert.True(stop > at, "no end: " + header);
            return source.Substring(at, stop - at);
        }
    }
}
