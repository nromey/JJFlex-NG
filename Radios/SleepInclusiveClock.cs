using System.Runtime.InteropServices;

namespace Radios
{
    /// <summary>
    /// Milliseconds since Windows started, COUNTING the time the computer
    /// spent asleep or hibernating. Every transmit safety deadline reads this
    /// clock: the lock's timeout, the fifteen-minute hard kill, the held key's
    /// limit, and the wait for the radio to report receive after a release.
    /// </summary>
    /// <remarks>
    /// <para><b>Why not <c>Environment.TickCount64</c>.</b> On .NET 10 it called
    /// <c>GetTickCount64</c>. On .NET 11 it calls
    /// <c>QueryUnbiasedInterruptTime</c>, which leaves sleep out (the .NET 11
    /// breaking change "Environment.TickCount made consistent with Windows
    /// timeout behavior": "They no longer include sleep or hibernation time as
    /// part of the elapsed time measured"). A transmit limit on that clock
    /// stops counting while the computer sleeps. A 180-second lock that sleeps
    /// for 300 seconds wakes with about 20 seconds counted, still keyed if the
    /// radio's connection survived the sleep. That is not a contract anybody
    /// gives us, so the limit must not depend on it (#1271, repair round 1).</para>
    /// <para><b>Why this clock includes sleep.</b> Microsoft's .NET 11
    /// breaking-change page says <c>GetTickCount64</c> "included the time the
    /// system spent in sleep, hibernation, or other low-power states". The
    /// Win32 page for <c>GetTickCount64</c> says: "To obtain the time the
    /// system has spent in the working state since it was started, use the
    /// QueryUnbiasedInterruptTime function". The page for
    /// <c>QueryUnbiasedInterruptTime</c> says its count "is not 'biased' by time
    /// the system spends in sleep or hibernation". Not measured on a real sleep
    /// here: the build machine had not slept since its last boot, and the two
    /// counts agreed to the millisecond on 2026-12-21.</para>
    /// <para><b>Why not wall-clock time.</b> <c>DateTime.UtcNow</c> includes
    /// sleep too, but the operator or the time service can move it, and a
    /// clock set back would stretch a transmit limit. <c>GetTickCount64</c>
    /// only goes forward, and the time service does not adjust it ("The
    /// resolution of the GetTickCount64 function is not affected by
    /// adjustments made by the GetSystemTimeAdjustment function").</para>
    /// <para>Its resolution is the system timer's, 10 to 16 ms, exactly what
    /// every one of these limits had on .NET 10. Ordinary transmit timing
    /// while the computer is awake is therefore unchanged.</para>
    /// <para><b>What a clock cannot do on its own.</b> A WPF
    /// <c>DispatcherTimer</c> times its own interval with
    /// <c>Environment.TickCount</c>, so after a sleep it fires late by the
    /// time asleep. This clock makes the next check give the right answer;
    /// <c>PttSafetyController</c> also re-checks at once when
    /// Windows reports the resume.</para>
    /// </remarks>
    public static class SleepInclusiveClock
    {
        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();

        /// <summary>Milliseconds since Windows started, including time asleep. Never goes back.</summary>
        public static long NowMs() => (long)GetTickCount64();
    }
}
