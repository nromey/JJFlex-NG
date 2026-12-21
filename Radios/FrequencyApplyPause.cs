using System.Collections.Generic;
using System.Globalization;

namespace Radios
{
    /// <summary>
    /// How long a typed change on the Frequency field waits after the last
    /// key before it applies (#1429, design 7; default ruled by Noel
    /// 2026-12-16 16:17, "1 second is pretty short"). Set on the Settings
    /// Tuning page as named choices, so each is heard whole and nothing has to
    /// be typed. Five seconds is the top because a longer pause brings back
    /// the pending change nobody remembers; there is no "never".
    /// </summary>
    public static class FrequencyApplyPause
    {
        /// <summary>Two seconds.</summary>
        public const int DefaultMs = 2000;

        private static readonly int[] Choices = { 500, 1000, 1500, 2000, 3000, 4000, 5000 };

        /// <summary>The choices offered, shortest first, in milliseconds.</summary>
        public static IReadOnlyList<int> ChoicesMs => Choices;

        /// <summary>
        /// A stored value as one of the choices: zero or less (a settings file
        /// without the value) is the default; anything else is the nearest
        /// choice, the longer one on a tie.
        /// </summary>
        public static int Normalize(int ms)
        {
            if (ms <= 0) return DefaultMs;
            int best = Choices[0];
            foreach (int c in Choices)
                if (System.Math.Abs(c - ms) <= System.Math.Abs(best - ms)) best = c;
            return best;
        }

        /// <summary>A choice as it is shown and said: "Half a second", "1 second", "1.5 seconds".</summary>
        public static string Label(int ms) => ms switch
        {
            500 => Lexicon.Get("settings.tuning.apply_pause_half_second"),
            1000 => Lexicon.Get("settings.tuning.apply_pause_one_second"),
            _ => Lexicon.Get("settings.tuning.apply_pause_seconds",
                ("seconds", (ms / 1000.0).ToString("0.#", CultureInfo.InvariantCulture))),
        };
    }
}
