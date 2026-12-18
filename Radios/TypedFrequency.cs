using System.Globalization;

namespace Radios
{
    /// <summary>
    /// The one reader of a frequency an operator types (#1429 step 6; design
    /// section 8, Q15 taken as recommended by Noel 2026-12-16 17:23). The
    /// Ctrl+F box, the Frequency field's cleared field, the Logging pane's
    /// box, the tracking notch box, the memory editor and the Fix tool all
    /// read through it, so "the cleared field reads what is typed exactly as
    /// Ctrl+F does" stays true by construction.
    /// </summary>
    /// <remarks>
    /// <para>Until step 6 there were three readers of this one idea:
    /// <c>globals.FormatFreqForRadio</c> (the Ctrl+F box), the quick-type
    /// parser in <c>FreqOutHandlers</c> (the field, commas, a 100 kHz floor)
    /// and <c>ChainChecks.StationConditions.TryParse</c> (the Logging pane and
    /// the Fix tool). Each accepted something the others refused. This
    /// accepts their union, and refuses what all three would refuse or what
    /// none could have meant:</para>
    /// <list type="bullet">
    /// <item>Digits alone are kilohertz: <c>14225</c> is 14.225 MHz.</item>
    /// <item>One point is megahertz, and the digits not typed after it are
    /// zeros (Noel's Q7, 16:17): <c>7.0</c> is 7.000.000, <c>14.25</c> is
    /// 14.250.000. At most six digits after the point, which is one hertz.</item>
    /// <item>Two points are megahertz, kilohertz and hertz, as the display
    /// shows them: the kilohertz group exactly three digits (the Ctrl+F
    /// box's own rule) and the hertz group one to three, padded on the
    /// right: <c>14.225.5</c> is 14.225.500.</item>
    /// <item>Commas group thousands of kilohertz, before the first point only
    /// (ruled by Noel 2026-10-25 20:35 for typed entry): <c>14,225</c> is
    /// 14.225 MHz and <c>14,225.5</c> is 14,225.5 kHz. A grouped number has
    /// at most one point, and its decimals are hertz (at most three).</item>
    /// <item>Spaces are the operator's, not a refusal, and are ignored.</item>
    /// </list>
    /// <para><b>Refused rather than guessed</b>, because the value goes to a
    /// transmitter: an empty group (<c>14.</c>, <c>.250</c>,
    /// <c>14..2</c>), a comma after the point, a malformed group of thousands
    /// (<c>1,4225</c>), a kilohertz group that is not three digits
    /// (<c>14.25.0</c>), anything that is not a digit, point, comma or space,
    /// zero, and 1,000 MHz or more, which the Frequency field cannot show.
    /// Nothing else is refused here: the radio's own answer, spoken
    /// truthfully, is the judge of the rest (design 8, "the range, my
    /// judgement, to be checked").</para>
    /// <para>Words such as <c>cqtest</c> and calibration references are not
    /// frequencies; they stay with the Ctrl+F box, which checks for them
    /// before it reads (Q17).</para>
    /// </remarks>
    public static class TypedFrequency
    {
        /// <summary>The first frequency the Frequency field cannot show: 1,000 MHz.</summary>
        public const ulong CeilingHz = 1_000_000_000UL;

        /// <summary>
        /// Read <paramref name="text"/> as a frequency. False, with
        /// <paramref name="hz"/> zero, when it does not name one.
        /// </summary>
        public static bool TryRead(string? text, out ulong hz)
        {
            hz = 0UL;
            if (text == null) return false;
            string s = text.Replace(" ", "").Trim();
            if (s.Length == 0 || s.Length > 16) return false;

            foreach (char c in s)
                if (!(c >= '0' && c <= '9') && c != '.' && c != ',') return false;

            int point = s.IndexOf('.');
            string whole = point < 0 ? s : s.Substring(0, point);
            if (point >= 0 && s.IndexOf(',', point) >= 0) return false;

            ulong result;
            if (whole.IndexOf(',') >= 0)
            {
                // Grouped thousands: kilohertz, the decimals (if any) hertz.
                if (!ReadGrouped(whole, out ulong khz)) return false;
                ulong rest = 0UL;
                if (point >= 0)
                {
                    string frac = s.Substring(point + 1);
                    if (frac.Length == 0 || frac.Length > 3 || frac.IndexOf('.') >= 0) return false;
                    rest = ulong.Parse(frac.PadRight(3, '0'), NumberStyles.None, CultureInfo.InvariantCulture);
                }
                result = khz * 1_000UL + rest;
            }
            else
            {
                string[] parts = s.Split('.');
                switch (parts.Length)
                {
                    case 1:
                        if (!ReadDigits(parts[0], 7, out ulong khz)) return false;
                        result = khz * 1_000UL;
                        break;
                    case 2:
                        if (!ReadDigits(parts[0], 4, out ulong mhz)) return false;
                        if (parts[1].Length == 0 || parts[1].Length > 6) return false;
                        if (!ReadDigits(parts[1].PadRight(6, '0'), 6, out ulong micro)) return false;
                        result = mhz * 1_000_000UL + micro;
                        break;
                    case 3:
                        if (!ReadDigits(parts[0], 4, out ulong m)) return false;
                        // The kilohertz group is exactly three digits, as
                        // the display and the Ctrl+F box have always had
                        // it; a shorter one is a slip, not a frequency.
                        if (parts[1].Length != 3) return false;
                        if (parts[2].Length == 0 || parts[2].Length > 3) return false;
                        ulong k = ulong.Parse(parts[1].PadRight(3, '0'), NumberStyles.None, CultureInfo.InvariantCulture);
                        ulong h = ulong.Parse(parts[2].PadRight(3, '0'), NumberStyles.None, CultureInfo.InvariantCulture);
                        result = m * 1_000_000UL + k * 1_000UL + h;
                        break;
                    default:
                        return false;
                }
            }

            if (result == 0UL || result >= CeilingHz) return false;
            hz = result;
            return true;
        }

        /// <summary>The 11-digit form the radio layer's string path takes, or null.</summary>
        public static string? ForRadio(string? text)
            => TryRead(text, out ulong hz) ? hz.ToString("D11", CultureInfo.InvariantCulture) : null;

        private static bool ReadDigits(string digits, int maxLength, out ulong value)
        {
            value = 0UL;
            if (digits.Length == 0 || digits.Length > maxLength) return false;
            foreach (char c in digits)
                if (c < '0' || c > '9') return false;
            value = ulong.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
            return true;
        }

        /// <summary>One to three digits, then groups of exactly three after each comma.</summary>
        private static bool ReadGrouped(string whole, out ulong value)
        {
            value = 0UL;
            string[] groups = whole.Split(',');
            if (groups[0].Length == 0 || groups[0].Length > 3) return false;
            for (int i = 1; i < groups.Length; i++)
                if (groups[i].Length != 3) return false;
            return ReadDigits(whole.Replace(",", ""), 7, out value);
        }
    }
}
