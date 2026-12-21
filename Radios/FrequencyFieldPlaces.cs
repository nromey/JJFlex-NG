using System.Collections.Generic;

namespace Radios
{
    /// <summary>
    /// The Frequency field's nine digit places (#1429, design 4.1). The field
    /// is twelve characters, right-aligned, and reads like "  14.195.000":
    /// characters 1, 2, 3, 5, 6, 7, 9, 10 and 11 are the 100 MHz to 1 Hz
    /// places, 4 and 8 are the separators, and 0 is never used.
    /// </summary>
    /// <remarks>
    /// <para>Every rule here is written on the caret's offset within the
    /// field, never on what the field shows, so a blank leading place is a
    /// place like any other and holds zero (on 7.150.000 the 10 MHz and
    /// 100 MHz places are blank). The old reckoning counted the digits to the
    /// right of the caret, which named both blank places "10 megahertz".</para>
    /// <para>Pure: no window, no radio. The caret, its memory and the keys
    /// live in <c>FrequencyDisplay</c>; the step a key tunes by lives in
    /// <c>FreqOutHandlers.AdjustFreq</c>; both ask here.</para>
    /// </remarks>
    public static class FrequencyFieldPlaces
    {
        /// <summary>The field's width in characters.</summary>
        public const int FieldWidth = 12;

        /// <summary>The 100 MHz place, the leftmost.</summary>
        public const int FirstPlace = 1;

        /// <summary>The 1 Hz place, the rightmost.</summary>
        public const int LastPlace = 11;

        /// <summary>The 1 kHz place: where the cursor starts after a radio connects.</summary>
        public const int KilohertzPlace = 7;

        private static readonly int[] PlaceOffsets = { 1, 2, 3, 5, 6, 7, 9, 10, 11 };

        /// <summary>The nine places, leftmost first.</summary>
        public static IReadOnlyList<int> Places => PlaceOffsets;

        /// <summary>Whether the caret may rest at this offset in the field.</summary>
        public static bool IsPlace(int offset) => Exponent(offset) >= 0;

        /// <summary>The power of ten a place is worth, or -1 for an offset that is not a place.</summary>
        public static int Exponent(int offset) => offset switch
        {
            1 => 8,
            2 => 7,
            3 => 6,
            5 => 5,
            6 => 4,
            7 => 3,
            9 => 2,
            10 => 1,
            11 => 0,
            _ => -1,
        };

        /// <summary>What one step at this place tunes by, in hertz; 0 for an offset that is not a place.</summary>
        public static ulong PlaceValueHz(int offset)
        {
            int exponent = Exponent(offset);
            if (exponent < 0) return 0;
            ulong value = 1;
            for (int i = 0; i < exponent; i++) value *= 10;
            return value;
        }

        /// <summary>The place's spoken name ("1 kilohertz"), or null for an offset that is not a place.</summary>
        public static string? PlaceName(int offset) => Exponent(offset) switch
        {
            8 => Lexicon.Get("settings.tuning.step_name_100_megahertz"),
            7 => Lexicon.Get("settings.tuning.step_name_10_megahertz"),
            6 => Lexicon.Get("settings.tuning.step_name_1_megahertz"),
            5 => Lexicon.Get("settings.tuning.step_name_100_kilohertz"),
            4 => Lexicon.Get("settings.tuning.step_name_10_kilohertz"),
            3 => Lexicon.Get("settings.tuning.step_name_1_kilohertz"),
            2 => Lexicon.Get("settings.tuning.step_name_100_hertz"),
            1 => Lexicon.Get("settings.tuning.step_name_10_hertz"),
            0 => Lexicon.Get("settings.tuning.step_name_1_hertz"),
            _ => null,
        };

        /// <summary>
        /// The digit a place holds: the one shown, or '0' when the place shows
        /// nothing (a blank leading place, or a field not yet written).
        /// </summary>
        public static char DigitAt(string? fieldText, int offset)
        {
            if (fieldText == null || offset < 0 || offset >= fieldText.Length) return '0';
            char c = fieldText[offset];
            return c >= '0' && c <= '9' ? c : '0';
        }

        /// <summary>
        /// The next place in <paramref name="direction"/> (above zero is
        /// right), stepping over a separator; null when the walk would leave
        /// the field.
        /// </summary>
        public static int? Next(int offset, int direction)
        {
            int at = System.Array.IndexOf(PlaceOffsets, Snap(offset));
            int next = at + (direction > 0 ? 1 : -1);
            return next >= 0 && next < PlaceOffsets.Length ? PlaceOffsets[next] : null;
        }

        /// <summary>
        /// The place a caret at any offset is read as: itself if it is a place,
        /// otherwise the place to its left (offset 8 is read as 1 kHz, as the
        /// old count read it), the first place before the field's start and the
        /// last after its end.
        /// </summary>
        public static int Snap(int offset)
        {
            if (offset <= FirstPlace) return FirstPlace;
            if (offset >= LastPlace) return LastPlace;
            while (!IsPlace(offset)) offset--;
            return offset;
        }
    }
}
