#nullable enable
using System;
using System.Globalization;
using System.Windows.Forms;

namespace Radios
{
    /// <summary>
    /// What a typed number sets in a value layer (#778, ruled by Noel
    /// 2026-12-27 13:03): the least and the most it may be, whether it has
    /// decimals, and the write, which says the result as an arrow does.
    /// </summary>
    public sealed class TypedNumberTarget
    {
        public double Min;
        public double Max;
        public bool Decimals;
        public Action<double> Set = _ => { };
    }

    /// <summary>
    /// The number being typed in a value layer: the text so far and the keys
    /// that build it. A minus sign is taken only at the start and only where
    /// the value goes below zero, a point only where it has decimals.
    /// <see cref="ValueSubLayer"/> owns what Enter, Escape and every other key
    /// do to it.
    /// </summary>
    internal sealed class TypedLayerNumber
    {
        /// <summary>Longer than any value a layer has.</summary>
        internal const int MostCharacters = 9;

        private string _text = "";

        internal TypedLayerNumber(TypedNumberTarget target) => Target = target;

        internal TypedNumberTarget Target { get; }
        internal bool Empty => _text.Length == 0;

        /// <summary>The character a plain key types, from either row, or null.</summary>
        internal static char? CharOf(Keys k) => k switch
        {
            >= Keys.D0 and <= Keys.D9 => (char)('0' + (k - Keys.D0)),
            >= Keys.NumPad0 and <= Keys.NumPad9 => (char)('0' + (k - Keys.NumPad0)),
            Keys.OemPeriod or Keys.Decimal => '.',
            Keys.OemMinus or Keys.Subtract => '-',
            _ => null,
        };

        /// <summary>Add a character; false, and nothing changes, when it cannot stand there.</summary>
        internal bool Take(char c)
        {
            bool fits = c switch
            {
                '-' => Empty && Target.Min < 0,
                '.' => Target.Decimals && !_text.Contains('.'),
                _ => true,
            };
            if (!fits || _text.Length >= MostCharacters) return false;
            _text += c;
            return true;
        }

        internal void TakeBack() => _text = _text.Substring(0, _text.Length - 1);

        /// <summary>The number typed, or null when it is not one yet (a lone minus).</summary>
        internal double? Value =>
            double.TryParse(_text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double v)
                ? v : null;

        internal static string Text(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
