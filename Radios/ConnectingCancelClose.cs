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
        /// <param name="routeClosesIt">The route that raised the window closes
        /// it itself onto its successor once the cancelled connect unwinds
        /// (startup auto-connect and its Try Again, repair 1): there the shell
        /// is not shown until the walk returns, so the ceiling would close the
        /// window onto nobody first. Such a window closes on its own only onto
        /// a VISIBLE owner, with no ceiling, whatever it was made with (repair
        /// 2): a shell that already had a handle when the window was made, but
        /// is still hidden, is no successor. The SmartLink tier offer is a
        /// message box owned by the hidden shell, which creates the shell's
        /// handle without showing it, and its Yes makes the Try Again's window
        /// with that handle. The route's own close is the way out.</param>
        public static bool CloseNow(bool ownerExpected, bool owned, long msSinceCancel, bool routeClosesIt = false) =>
            routeClosesIt
                ? owned
                : !ownerExpected || owned || msSinceCancel >= OwnerWaitCeilingMs;

        /// <summary>
        /// Whether a Connecting window expects the shell to adopt it: a
        /// connect's window (it has a cancel) made before the shell had a
        /// handle. The ONE place the window's constructor works this out, so a
        /// test feeds <see cref="CloseNow"/> exactly what production does.
        /// </summary>
        /// <param name="createdWithOwnerHandle">The shell's handle was nonzero
        /// when the window was made. Says nothing about whether the shell is
        /// visible.</param>
        /// <param name="cancellable">The window has a cancel (a connect's).</param>
        public static bool OwnerExpected(bool createdWithOwnerHandle, bool cancellable) =>
            !createdWithOwnerHandle && cancellable;

        /// <summary>
        /// Whether a startup auto-connect (or its Try Again) ended because the
        /// operator asked it to: Escape on the Connecting window, a SmartLink
        /// sign-in they cancelled, or a cancel the rig or its SmartLink leg
        /// heard (#1244, #1436). The ONE answer both the window's close and the
        /// route's "cancelled, no failure box" decision read, so they cannot
        /// disagree.
        /// </summary>
        public static bool StartupConnectEndedByOperator(bool attemptCancelled, bool signInCancelled,
                                                         bool cancelRequested, bool smartLinkLegCancelled) =>
            attemptCancelled || signInCancelled || cancelRequested || smartLinkLegCancelled;

        /// <summary>
        /// Where the foreground goes when a startup auto-connect's Connecting
        /// window closes without a connection (repair 1). Cancelled by the
        /// operator: the shell, shown and made the owner first, because nothing
        /// else of ours follows. Failed: the dialog that follows a failure (the
        /// Auto-Connect Failed dialog or the SmartLink tier offer; after a Try
        /// Again, the tier offer or the radio picker), which must come up
        /// BEFORE the shell is shown (#545: the shell's arrival would pull
        /// activation out of that modal), so that close stays plain, unchanged.
        /// </summary>
        public static StartupCloseSuccessor StartupSuccessor(bool endedByOperator) =>
            endedByOperator ? StartupCloseSuccessor.TheShell : StartupCloseSuccessor.TheFailureDialog;
    }

    /// <summary>What a startup auto-connect's Connecting window closes onto.</summary>
    public enum StartupCloseSuccessor
    {
        /// <summary>The operator cancelled: close onto the shell.</summary>
        TheShell,
        /// <summary>A genuine failure: the dialog that follows it comes before the shell.</summary>
        TheFailureDialog,
    }
}
