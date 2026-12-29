using System;
using System.Collections.Generic;
using System.Linq;
using Radios;

namespace JJFlexWpf
{
    /// <summary>
    /// The operator's own default for one noise setting (#1608, Noel
    /// 2026-12-28): what Backspace in the noise layer returns that setting to.
    /// Kept in <see cref="AudioOutputConfig.NoiseOwnDefaults"/>, receive and
    /// transmit apart, and the same on every radio.
    /// </summary>
    public sealed class NoiseOwnDefault
    {
        public DenoiseDirection Direction { get; set; }

        /// <summary>The engine's catalog id, or the stage's name ("equalizer", "radio-equalizer", "deesser" and so on).</summary>
        public string Owner { get; set; } = "";

        /// <summary>The setting's own key within its owner; the band in hertz for the radio's equaliser.</summary>
        public string Setting { get; set; } = "";

        /// <summary>For the settings whose built-in default differs in CW: this one was saved in CW.</summary>
        public bool Cw { get; set; }

        public double Number { get; set; }

        /// <summary>For a setting that is a choice (a model, a band's kind): the option's name. Null for a number.</summary>
        public string? Choice { get; set; }

        private bool IsFor(NoiseSettingId id) => Direction == id.Direction && Cw == id.Cw
            && string.Equals(Owner, id.Owner, StringComparison.Ordinal) && string.Equals(Setting, id.Setting, StringComparison.Ordinal);

        internal static EngineSettingValue? Find(IEnumerable<NoiseOwnDefault>? list, NoiseSettingId id) =>
            list?.FirstOrDefault(d => d.IsFor(id)) is { } d && (d.Choice != null || double.IsFinite(d.Number))
                ? new EngineSettingValue(d.Number, d.Choice) : null;

        /// <summary>The list with one setting's default replaced, or gone when <paramref name="value"/> is null. A new list: two configs never share one.</summary>
        internal static List<NoiseOwnDefault> With(IEnumerable<NoiseOwnDefault>? list, NoiseSettingId id, EngineSettingValue? value)
        {
            var now = (list ?? Enumerable.Empty<NoiseOwnDefault>()).Where(d => !d.IsFor(id)).ToList();
            if (value is { } v)
                now.Add(new NoiseOwnDefault { Direction = id.Direction, Owner = id.Owner, Setting = id.Setting, Cw = id.Cw, Number = v.Number, Choice = v.Choice });
            return now;
        }
    }

    /// <summary>Which noise setting a default is for.</summary>
    internal readonly record struct NoiseSettingId(DenoiseDirection Direction, string Owner, string Setting, bool Cw = false);
}
