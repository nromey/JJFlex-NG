namespace Radios
{
    /// <summary>
    /// How a SmartLink account pass the radio picker started ended: the
    /// answer its discovery and refresh callbacks hand back (#1244, #1387).
    /// </summary>
    /// <remarks>
    /// <para>This was a Boolean, "is the SmartLink session live", and a
    /// Boolean cannot tell the operator closing the sign-in window from
    /// SmartLink being unreachable. So a pending connect (Enter on a
    /// remembered remote radio before the remote list was live) heard "Login
    /// cancelled" and then "Could not reach SmartLink to look for" the
    /// radio: the failure the cancel was meant to replace.</para>
    /// <para>Only the operator closing a sign-in window is
    /// <see cref="SignInCancelled"/>. An error, a refused sign-in or a
    /// missing token stays <see cref="NotLive"/>.</para>
    /// <para><b>The list, not the transport (#1387).</b> Whether the list is
    /// live is read from the operation that asked SmartLink for it, never
    /// from whether a session happens to be connected: a session can stay
    /// connected while the list it was asked for never comes, and that pass
    /// used to land as <see cref="Live"/>, so the picker said "No radios
    /// online" and Enter would not look again. Read the list's state with
    /// <see cref="RemotePassOutcomes.ListIsLive"/>, not by comparing with
    /// <see cref="Live"/>.</para>
    /// </remarks>
    public enum RemotePassOutcome
    {
        /// <summary>The account's radio list arrived and lists at least one radio.</summary>
        Live,

        /// <summary>The pass failed: no session, for any reason but the operator's cancel, and no list was asked for.</summary>
        NotLive,

        /// <summary>The operator closed a sign-in window during the pass. Nothing failed; the pass was abandoned.</summary>
        SignInCancelled,

        /// <summary>
        /// The account's radio list arrived and is empty: a confirmed answer,
        /// so the list is live and usable, it simply holds none of the
        /// account's radios (#1387).
        /// </summary>
        LiveEmpty,

        /// <summary>
        /// The list was asked for and never came, a fresh session included,
        /// whether or not a session stayed connected (#1387). Not live, so
        /// Enter on a SmartLink radio looks again.
        /// </summary>
        ListNotArrived,
    }

    /// <summary>
    /// What the SmartLink operation that fetched a pass's radio list found
    /// (#1387): the fact a <see cref="RemotePassOutcome"/> is made from.
    /// </summary>
    public enum SmartLinkPassList
    {
        /// <summary>No list was asked for: no token, or the account choice was cancelled.</summary>
        NotAsked,

        /// <summary>The list arrived and carries at least one radio.</summary>
        Listed,

        /// <summary>The list arrived and is empty.</summary>
        ListedEmpty,

        /// <summary>The list was asked for and did not come, or the server could not be reached.</summary>
        NotArrived,

        /// <summary>SmartLink refused the sign-in the list was asked with.</summary>
        SignInRefused,
    }

    /// <summary>The rule that turns a pass's facts into its <see cref="RemotePassOutcome"/>.</summary>
    public static class RemotePassOutcomes
    {
        /// <summary>
        /// The operator's cancel decides first: they said stop, so a pending
        /// connect ends quietly even if some session happens to be live.
        /// Otherwise a live session is <see cref="RemotePassOutcome.Live"/>
        /// and anything else is <see cref="RemotePassOutcome.NotLive"/>.
        /// </summary>
        /// <remarks>
        /// The rule for a pass that asked for no list. A pass that did ask is
        /// judged by <see cref="For(SmartLinkPassList, bool, bool)"/>.
        /// </remarks>
        public static RemotePassOutcome For(bool sessionLive, bool signInCancelledByOperator) =>
            signInCancelledByOperator ? RemotePassOutcome.SignInCancelled
            : sessionLive ? RemotePassOutcome.Live
            : RemotePassOutcome.NotLive;

        /// <summary>
        /// The outcome of a pass from what its list operation found (#1387).
        /// The operator's cancel still decides first. A list that arrived is
        /// live, empty or not; a list that never came is
        /// <see cref="RemotePassOutcome.ListNotArrived"/> even with a session
        /// connected; a refused sign-in is not live. Only a pass that asked for
        /// no list falls back to the session's state, as before.
        /// </summary>
        public static RemotePassOutcome For(SmartLinkPassList list, bool sessionLive, bool signInCancelledByOperator)
        {
            if (signInCancelledByOperator) return RemotePassOutcome.SignInCancelled;
            switch (list)
            {
                case SmartLinkPassList.Listed: return RemotePassOutcome.Live;
                case SmartLinkPassList.ListedEmpty: return RemotePassOutcome.LiveEmpty;
                case SmartLinkPassList.NotArrived: return RemotePassOutcome.ListNotArrived;
                case SmartLinkPassList.SignInRefused: return RemotePassOutcome.NotLive;
                default: return For(sessionLive, signInCancelledByOperator: false);
            }
        }

        /// <summary>
        /// True when the pass leaves the remote list live: it arrived, with
        /// radios or confirmed empty (#1387). The one test of "is the list
        /// live" for every reader of an outcome.
        /// </summary>
        public static bool ListIsLive(RemotePassOutcome outcome) =>
            outcome == RemotePassOutcome.Live || outcome == RemotePassOutcome.LiveEmpty;
    }
}
