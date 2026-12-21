#nullable enable
using System;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// When Home's landing may say a cancelled connect's carried sentence
    /// (#1453, repair 2). Every caller in the shell comes through
    /// <see cref="TrySay"/>, so the checks cannot be skipped by one of them.
    /// </summary>
    /// <remarks>
    /// <para><b>Codex's check of 136035d11.</b> The flow's finish, and a
    /// backstop behind it, took the sentence on the shell's thread while the
    /// Connecting window, on its own thread, could still be closing: posting a
    /// close to one thread and then posting to another orders nothing between
    /// the two windows, and a window change flushes what was said before it.
    /// The backstop also skipped the foreground check that makes the landing
    /// stand down while the Connecting window still holds the foreground.</para>
    /// <para><b>So, in order:</b> the window that carried the sentence must be
    /// reported gone by its own thread
    /// (<see cref="ConnectBriefing.ConnectingWindowGone"/>); Home must have
    /// been welcomed; no connect flow, startup notice or other window of ours
    /// may have the floor; and keyboard focus must be in Home once the caller
    /// has repaired it. Anything short of that is <see cref="Result.Waiting"/>,
    /// and the shell tries again on an event (the window reported gone, focus
    /// coming back to Home), never on a delay.</para>
    /// <para>Lives in Radios, with the shell's facts passed in, so the decision
    /// and its order are tested without a window.</para>
    /// </remarks>
    public static class CarriedLanding
    {
        /// <summary>What a landing found.</summary>
        public enum Result
        {
            /// <summary>Nothing is carried.</summary>
            Nothing,
            /// <summary>Something is carried and Home has not really landed yet; try again on the next event.</summary>
            Waiting,
            /// <summary>Said, now, by this call.</summary>
            Said,
        }

        /// <summary>The shell's state, read at the moment of the landing.</summary>
        /// <param name="HomeWelcomed">Home's welcome has run.</param>
        /// <param name="FlowOpen">A connect flow's quiet scope is open.</param>
        /// <param name="NoticeUp">A startup notice (an advisory, the callsign reminder) has the floor.</param>
        /// <param name="AnotherOwnWindowForeground">A window of ours other than the shell holds the foreground.</param>
        public readonly record struct Floor(bool HomeWelcomed, bool FlowOpen, bool NoticeUp, bool AnotherOwnWindowForeground);

        /// <summary>
        /// Why the carried sentence may not be said yet, in words for the trace;
        /// null when the floor is Home's. Focus is checked separately, after the
        /// caller's repair.
        /// </summary>
        public static string? WhyNotYet(ConnectBriefing.CarriedEndingState state, Floor floor) =>
            state == ConnectBriefing.CarriedEndingState.None ? "nothing is carried"
            : state == ConnectBriefing.CarriedEndingState.WindowStillUp ? "its Connecting window is not yet gone"
            : !floor.HomeWelcomed ? "Home has not been welcomed yet"
            : floor.FlowOpen ? "a connect flow is still open"
            : floor.NoticeUp ? "a startup notice has the floor"
            : floor.AnotherOwnWindowForeground ? "another window of ours holds the foreground"
            : null;

        /// <summary>
        /// Say the carried sentence if Home has really landed.
        /// </summary>
        /// <param name="briefing">The briefing holding the sentence.</param>
        /// <param name="floor">Reads the shell's state; asked only when something is carried.</param>
        /// <param name="landFocus">Repairs keyboard focus into Home if it escaped, then answers whether it is there.
        /// Called only once every other check has passed, so a landing that stands down moves nothing.</param>
        /// <param name="by">Who is saying it, for the trace.</param>
        public static Result TrySay(ConnectBriefing briefing, Func<Floor> floor, Func<bool> landFocus, string by)
        {
            if (briefing == null) throw new ArgumentNullException(nameof(briefing));
            if (floor == null) throw new ArgumentNullException(nameof(floor));
            if (landFocus == null) throw new ArgumentNullException(nameof(landFocus));

            var state = briefing.CarriedState;
            if (state == ConnectBriefing.CarriedEndingState.None) return Result.Nothing;

            string? wait = WhyNotYet(state, floor());
            if (wait == null && !landFocus()) wait = "keyboard focus has not reached Home";
            if (wait == null && briefing.SayCarriedAtLanding(by)) return Result.Said;

            wait ??= "it was taken or dropped meanwhile";
            Tracing.TraceLine($"CarriedLanding: not yet ({by}) - {wait}; tried again when that changes",
                System.Diagnostics.TraceLevel.Info);
            return briefing.CarriedState == ConnectBriefing.CarriedEndingState.None ? Result.Nothing : Result.Waiting;
        }
    }
}
