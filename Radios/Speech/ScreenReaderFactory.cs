using System;
using System.Diagnostics;
using JJTrace;

namespace Radios.Speech
{
    /// <summary>
    /// Brings the speech backend up. Prism, or nothing.
    ///
    /// Prism handles the no-screen-reader case itself by acquiring SAPI, so a
    /// failure here means prism.dll is missing or broken, or that no screen
    /// reader runs and Windows has no voice that starts, as with no working
    /// sound. Which one is traced loudly and reported on every launch by
    /// <see cref="ScreenReaderOutput.TraceBackend"/>.
    /// </summary>
    public static class ScreenReaderFactory
    {
        public static IScreenReader Create()
        {
            var prism = new PrismScreenReader();
            if (prism.Initialize())
            {
                Tracing.TraceLine(
                    $"Speech backend: Prism (reader: {prism.DetectedReader ?? "unknown"}, "
                    + $"braille={prism.HasBraille}).",
                    TraceLevel.Info);
                return prism;
            }

            var why = prism.WhyNot;
            prism.Dispose();

            // Traced at Error deliberately. This is not a degraded mode, it is
            // an application that cannot talk to the person using it.
            Tracing.TraceLine(SpeechFailureAlert.CauseLine(why), TraceLevel.Error);
            return new NullScreenReader(why);
        }
    }
}
