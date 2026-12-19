namespace Radios
{
    /// <summary>
    /// When the Connecting window may close after the operator cancels.
    /// </summary>
    /// <remarks>
    /// <para>The window hands the foreground to the shell as it closes, and it
    /// can only do that once the shell owns it. On the route where the shell is
    /// not shown until the connect is under way, the shell adopts the window
    /// about three quarters of a second after it appears. An Escape before that
    /// used to close the window on its own 250 ms timer while it had no owner,
    /// so the foreground fell to whatever window was behind the app (a terminal,
    /// on the bench) and nothing of ours could take it back.</para>
    /// <para>So a cancelled window that has no owner yet stays up, showing that
    /// the attempt was cancelled, until the shell adopts it, and then closes onto
    /// the shell. The ceiling keeps a window nobody adopts from staying up: every
    /// route also closes the window itself once the cancelled open unwinds, so
    /// the ceiling is a backstop, not the usual way out.</para>
    /// </remarks>
    public static class ConnectingCancelClose
    {
        /// <summary>The first look, as before: time for the open to see the cancel and unwind.</summary>
        public const int FirstLookMs = 250;

        /// <summary>How often a cancelled window with no owner looks again.</summary>
        public const int RecheckMs = 50;

        /// <summary>How long a cancelled window waits for an owner before it closes anyway.</summary>
        public const int OwnerWaitCeilingMs = 2000;

        /// <summary>
        /// True when the cancelled window should close now: no owner is coming
        /// (a window that is not a connect, or one created owned), it has an
        /// owner to hand the foreground to, or it has waited as long as it may.
        /// </summary>
        /// <param name="ownerExpected">The window is a connect's, created before
        /// the shell had a window, so the shell will adopt it.</param>
        /// <param name="owned">The window has an owner now.</param>
        /// <param name="msSinceCancel">Time since the cancel won.</param>
        public static bool CloseNow(bool ownerExpected, bool owned, long msSinceCancel) =>
            !ownerExpected || owned || msSinceCancel >= OwnerWaitCeilingMs;
    }
}
