using System;
using NAudio.Dsp;

namespace JJFlexWpf
{
    /// <summary>
    /// How far a noise engine's output runs behind its input, found by lining
    /// the two up (#768). NVIDIA's engine does not say, and what this computer
    /// measures is never written into the source, so it is measured each time
    /// the engine is built.
    /// </summary>
    internal static class EngineDelayFinder
    {
        /// <summary>Samples of speech compared, in each of two halves that must agree.</summary>
        public const int HalfSamples = 24000;

        /// <summary>The longest delay looked for: 200 ms at 48 kHz.</summary>
        public const int LongestDelay = 9600;

        /// <summary>Samples of input, and of output, <see cref="Find"/> needs.</summary>
        public const int SamplesNeeded = 2 * HalfSamples + LongestDelay;

        /// <summary>How alike the lined-up signals must be. Cleaned speech stays far above it; two unrelated signals stay far below.</summary>
        private const double LeastLikeness = 0.5;

        private const int FftPower = 16;

        /// <summary>
        /// The delay in samples, or null when it cannot be told: the output is
        /// silent, does not resemble the input, or the two halves of the speech
        /// give different answers. Null is never guessed around.
        /// </summary>
        public static int? Find(ReadOnlySpan<float> input, ReadOnlySpan<float> output)
        {
            if (input.Length < SamplesNeeded || output.Length < SamplesNeeded) return null;
            var first = Half(input[..HalfSamples], output[..(HalfSamples + LongestDelay)]);
            var second = Half(input.Slice(HalfSamples, HalfSamples), output.Slice(HalfSamples, HalfSamples + LongestDelay));
            if (first is not { } a || second is not { } b || Math.Abs(a.Delay - b.Delay) > 1) return null;
            return a.Likeness >= b.Likeness ? a.Delay : b.Delay;
        }

        private static (int Delay, double Likeness)? Half(ReadOnlySpan<float> input, ReadOnlySpan<float> output)
        {
            int n = 1 << FftPower;
            var x = new Complex[n];
            var y = new Complex[n];
            double inputEnergy = 0;
            for (int i = 0; i < input.Length; i++) { x[i].X = input[i]; inputEnergy += (double)input[i] * input[i]; }
            for (int i = 0; i < output.Length; i++) y[i].X = output[i];
            if (inputEnergy <= 0) return null;
            FastFourierTransform.FFT(true, FftPower, x);
            FastFourierTransform.FFT(true, FftPower, y);
            for (int i = 0; i < n; i++)
            {
                float re = x[i].X * y[i].X + x[i].Y * y[i].Y;
                float im = x[i].X * y[i].Y - x[i].Y * y[i].X;
                x[i].X = re;
                x[i].Y = im;
            }
            FastFourierTransform.FFT(false, FftPower, x);

            double outputEnergy = 0;
            for (int i = 0; i < input.Length; i++) outputEnergy += (double)output[i] * output[i];
            int best = -1;
            double likeness = 0;
            for (int lag = 0; lag <= LongestDelay; lag++)
            {
                // The forward transform divides by its length, once for each signal, and the way back undoes one.
                double alike = outputEnergy <= inputEnergy * 1e-9 ? 0 : x[lag].X * (double)n / Math.Sqrt(inputEnergy * outputEnergy);
                if (alike > likeness) { likeness = alike; best = lag; }
                if (lag < LongestDelay)
                {
                    double gone = output[lag], comes = output[lag + input.Length];
                    outputEnergy = Math.Max(0, outputEnergy + comes * comes - gone * gone);
                }
            }
            return best >= 0 && likeness >= LeastLikeness ? (best, likeness) : null;
        }
    }
}
