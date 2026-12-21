using System;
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
    /// 14.250.000. At most six digits after the point, which is one hertz.
    /// Nothing before the point is no megahertz (<c>.250</c> is 250 kHz) and
    /// nothing after it is none to add (<c>14.</c> is 14 MHz), as the old
    /// readers took them (Noel's J6, "B", 2026-12-18).</item>
    /// <item>Two points are megahertz, kilohertz and hertz, as the display
    /// shows them, each group one to three digits padded on the right:
    /// <c>14.225.5</c> is 14.225.500, and <c>14.25.0</c> is 14.250.000, as
    /// the Station Conditions reader had it (J6).</item>
    /// <item>Commas group thousands of kilohertz, before the first point only
    /// (ruled by Noel 2026-10-25 20:35 for typed entry): <c>14,225</c> is
    /// 14.225 MHz and <c>14,225.5</c> is 14,225.5 kHz. A grouped number has
    /// at most one point, and its decimals are hertz (at most three).</item>
    /// <item>Spaces are the operator's, not a refusal, and are ignored. So
    /// are zeros at the very start, which change nothing (<c>00014.225</c>
    /// is 14.225 MHz, J6).</item>
    /// </list>
    /// <para><b>Refused rather than guessed</b>, because the value goes to a
    /// transmitter: an empty group inside a number (<c>14..2</c>,
    /// <c>14.250.</c>, <c>.225.500</c>) and a point with no digit at all, a
    /// comma after the point, a malformed group of thousands (<c>1,4225</c>,
    /// J6), more digits than a group holds, anything that is not a digit,
    /// point, comma or space, and zero. Nothing else is refused here: the
    /// radio's own answer, spoken truthfully, is the judge of the rest
    /// (design 8, "the range, my judgement, to be checked").</para>
    /// <para><b>The ceiling is the caller's.</b> <see cref="TryRead(string?, out ulong)"/>
    /// refuses 1,000 MHz and above, which the Frequency field cannot show; the
    /// field and the tracking notch box read that way, and neither ever took
    /// more. The Ctrl+F box, scans and log import and export read with
    /// <see cref="OldCtrlFCeilingHz"/>, and the memory editor and the Fix
    /// tool with <see cref="NoCeiling"/>, so that the one reader takes
    /// everything their old readers took (J6: the 1,000 MHz ceiling is not
    /// part of the ruling).</para>
    /// <para>Words such as <c>cqtest</c> and calibration references are not
    /// frequencies; they stay with the Ctrl+F box, which checks for them
    /// before it reads (Q17).</para>
    /// </remarks>
    public static class TypedFrequency
    {
        /// <summary>The first frequency the Frequency field cannot show: 1,000 MHz.</summary>
        public const ulong CeilingHz = 1_000_000_000UL;

        /// <summary>
        /// The first frequency the Ctrl+F box's old reader refused: 100,000
        /// MHz, the eleven digits of the radio layer's string form (J6,
        /// 2026-12-18). The box, scans, and log import and export read up to
        /// it, as they did before step 6; with a transverter the radio's
        /// frequency can pass 1,000 MHz.
        /// </summary>
        public const ulong OldCtrlFCeilingHz = 100_000_000_000UL;

        /// <summary>
        /// No ceiling: only a number too large to hold is refused (J6). The
        /// Station Conditions reader, which the memory editor and the Fix tool
        /// use, had none.
        /// </summary>
        public const ulong NoCeiling = ulong.MaxValue;

        /// <summary>
        /// Read <paramref name="text"/> as a frequency below 1,000 MHz. False,
        /// with <paramref name="hz"/> zero, when it does not name one.
        /// </summary>
        public static bool TryRead(string? text, out ulong hz) => TryRead(text, out hz, CeilingHz);

        /// <summary>
        /// Read <paramref name="text"/> as a frequency below
        /// <paramref name="ceilingHz"/>. False, with <paramref name="hz"/>
        /// zero, when it does not name one.
        /// </summary>
        public static bool TryRead(string? text, out ulong hz, ulong ceilingHz)
        {
            hz = 0UL;
            if (text == null) return false;
            string s = DropLeadingZeros(text.Replace(" ", "").Trim());
            if (s.Length == 0 || s.Length > 16) return false;

            foreach (char c in s)
                if (!(c >= '0' && c <= '9') && c != '.' && c != ',') return false;

            int point = s.IndexOf('.');
            string whole = point < 0 ? s : s.Substring(0, point);
            if (point >= 0 && s.IndexOf(',', point) >= 0) return false;

            ulong result;
            try
            {
                checked
                {
                    if (whole.IndexOf(',') >= 0)
                    {
                        // Grouped thousands: kilohertz, the decimals (if any) hertz.
                        if (!ReadGrouped(whole, out ulong khz)) return false;
                        ulong rest = 0UL;
                        if (point >= 0)
                        {
                            // A trailing point adds nothing (J6); otherwise one
                            // to three decimals, which are hertz.
                            string frac = s.Substring(point + 1);
                            if (frac.Length > 3 || frac.IndexOf('.') >= 0) return false;
                            if (frac.Length > 0 && !ReadDigits(frac.PadRight(3, '0'), 3, out rest)) return false;
                        }
                        result = khz * 1_000UL + rest;
                    }
                    else
                    {
                        string[] parts = s.Split('.');
                        switch (parts.Length)
                        {
                            case 1:
                                if (!ReadDigits(parts[0], 16, out ulong khz)) return false;
                                result = khz * 1_000UL;
                                break;
                            case 2:
                                // One point: megahertz. Nothing before it is no
                                // megahertz, nothing after it none to add (J6),
                                // but a point alone is not a number.
                                if (parts[0].Length == 0 && parts[1].Length == 0) return false;
                                ulong mhz = 0UL, micro = 0UL;
                                if (parts[0].Length > 0 && !ReadDigits(parts[0], 16, out mhz)) return false;
                                if (parts[1].Length > 6) return false;
                                if (parts[1].Length > 0 && !ReadDigits(parts[1].PadRight(6, '0'), 6, out micro)) return false;
                                result = mhz * 1_000_000UL + micro;
                                break;
                            case 3:
                                // Megahertz, kilohertz, hertz: each group one to
                                // three digits, padded on the right, as the
                                // display shows them, so 14.25.0 is 14.250.000
                                // (J6, as the Station Conditions reader had it).
                                if (!ReadDigits(parts[0], 16, out ulong m)) return false;
                                if (parts[1].Length == 0 || parts[1].Length > 3) return false;
                                if (parts[2].Length == 0 || parts[2].Length > 3) return false;
                                if (!ReadDigits(parts[1].PadRight(3, '0'), 3, out ulong k)) return false;
                                if (!ReadDigits(parts[2].PadRight(3, '0'), 3, out ulong h)) return false;
                                result = m * 1_000_000UL + k * 1_000UL + h;
                                break;
                            default:
                                return false;
                        }
                    }
                }
            }
            catch (OverflowException)
            {
                return false;   // too large to hold, whatever the ceiling
            }

            if (result == 0UL || result >= ceilingHz) return false;
            hz = result;
            return true;
        }

        /// <summary>The 11-digit form the radio layer's string path takes, or null.</summary>
        public static string? ForRadio(string? text) => ForRadio(text, CeilingHz);

        /// <summary>
        /// The 11-digit form the radio layer's string path takes, read below
        /// <paramref name="ceilingHz"/>, or null.
        /// </summary>
        public static string? ForRadio(string? text, ulong ceilingHz)
            => TryRead(text, out ulong hz, ceilingHz) ? hz.ToString("D11", CultureInfo.InvariantCulture) : null;

        /// <summary>
        /// Zeros at the very start change nothing and are dropped, while a
        /// digit follows them (J6): <c>00014.225</c> reads as <c>14.225</c>,
        /// and <c>0.5</c> and <c>0,225</c> keep their one zero.
        /// </summary>
        private static string DropLeadingZeros(string s)
        {
            int i = 0;
            while (i + 1 < s.Length && s[i] == '0' && s[i + 1] >= '0' && s[i + 1] <= '9') i++;
            return i == 0 ? s : s.Substring(i);
        }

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
            return ReadDigits(whole.Replace(",", ""), 16, out value);   // the ceiling decides how many
        }
    }
}
