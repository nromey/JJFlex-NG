using System;
using System.Runtime.CompilerServices;

namespace Radios.Tests
{
    /// <summary>
    /// Speech and sound are diverted for this whole assembly from the moment it
    /// loads, as <c>JJFlexWpf.Tests/Infrastructure/QuietRun.cs</c> does for that
    /// project.
    /// </summary>
    /// <remarks>
    /// <para><b>Why (#1497).</b> The speech backend is bound once per process, by
    /// the first test that speaks, and <see cref="OutputChannelRecorder.RenderEnabled"/>
    /// starts true. If that test had not turned it off, a backend that takes
    /// nothing was bound and <see cref="ScreenReaderOutput.RecentMessages"/> stayed
    /// empty for the rest of the run: a test reading it passed alone and failed in
    /// the whole run. With render off from the start the diverted backend is bound,
    /// whichever test speaks first.</para>
    /// <para>A test may still set render itself; this is only the starting value.</para>
    /// </remarks>
    internal static class QuietRun
    {
        /// <summary>True once the initializer ran and render read back as off.
        /// Its own record: another test's own setting cannot make it true.</summary>
        internal static bool Silenced { get; private set; }

        /// <summary>What went wrong, or null.</summary>
        internal static string? Failure { get; private set; }

        [ModuleInitializer]
        internal static void Silence()
        {
            try
            {
                OutputChannelRecorder.Configure(render: false, record: false);
                Silenced = !OutputChannelRecorder.RenderEnabled;
                if (!Silenced) Failure = "render was still on after it was turned off";
            }
            catch (Exception ex)
            {
                Failure = ex.GetType().Name + ": " + ex.Message;
            }
            if (Failure != null) Console.Error.WriteLine("QuietRun: THIS RUN MAY MAKE SOUND. " + Failure);
        }
    }
}
