#nullable enable
using System;
using System.Globalization;

namespace Radios
{
    /// <summary>
    /// What the transmit holds say (the transmit power caps design, section 6):
    /// one sentence per change the app actually made. Every word is a DRAFT
    /// Lexicon key, for Codex and Noel; nothing here is final wording.
    /// </summary>
    internal static class TransmitHoldSentences
    {
        /// <summary>The power hold's sentence for <paramref name="d"/>, or null when it says nothing.</summary>
        /// <param name="d">The hold's decision.</param>
        /// <param name="scale">The caps' scale, for a LIMIT said in watts (a lowering):
        /// every cap lives on HF or is zero, where it is right.</param>
        /// <param name="words">What a SETTING is in watts on the band the transmit slice
        /// is on now, for a power that is not a limit: what was put back on leaving a
        /// capped place, and what the radio is at when Dummy Load mode could not hold
        /// (repair round 9: an Aurora's 20 is 40 W on 6 meters, where the caps' scale
        /// says 100). Null takes <paramref name="scale"/>, as before.</param>
        public static string? ForPower(PowerHoldDecision d, PowerScale scale, PowerWordsScale? words = null)
        {
            PowerWordsScale w = words ?? new PowerWordsScale(scale.MaxWatts, scale.Source);
            switch (d.Say)
            {
                case PowerHoldSay.Lowered:
                {
                    int units = d.WriteRf ?? d.WriteTune ?? d.Ceiling.Units;
                    string power = PowerWords(d.WriteRf.HasValue, d.WriteTune.HasValue);
                    string watts = Watts(units, scale);
                    string place = PlaceWords(d.Ceiling);
                    return Lexicon.Get(d.Ceiling.AtFloor ? "audio.transmit_hold.lowered_floor"
                        : d.Ceiling.IsSixtyMeter ? "audio.transmit_hold.lowered"
                        : "audio.transmit_hold.lowered_rule",
                        ("power", power), ("watts", watts), ("place", place));
                }
                case PowerHoldSay.PutBack:
                {
                    if (d.WriteRf is int rf && d.WriteTune is int tune && rf != tune)
                        return Lexicon.Get("audio.transmit_hold.put_back_both",
                            ("rf", Said(rf, w)), ("tune", Said(tune, w)));
                    int units = d.WriteRf ?? d.WriteTune ?? 0;
                    return Lexicon.Get("audio.transmit_hold.put_back",
                        ("power", PowerWords(d.WriteRf.HasValue, d.WriteTune.HasValue)), ("watts", Said(units, w)));
                }
                case PowerHoldSay.CannotHold:
                    return Lexicon.Get("audio.transmit_hold.cannot_hold", ("place", PlaceWords(d.Ceiling)));
                case PowerHoldSay.GaveUp:
                    return Lexicon.Get("audio.transmit_hold.gave_up", ("place", PlaceWords(d.Ceiling)));
                case PowerHoldSay.DummyLoadAt:
                    // Each power on its own, and one the radio has not reported
                    // said as not known, never as zero (repair round 1, item 2).
                    return Lexicon.Get("audio.transmit_hold.dummy_load_at",
                        ("rf", PowerAt(true, d.ActualRf, w)), ("tune", PowerAt(false, d.ActualTune, w)));
                default:
                    return null;
            }
        }

        /// <summary>The filter hold's sentence for <paramref name="f"/> (#1418 F3), or null
        /// when it says nothing. <paramref name="place"/> is where the transmit slice is.</summary>
        public static string? ForFilter(FilterHoldDecision f, SixtyMeterPlace place)
        {
            string which = Lexicon.Get(f.SaysTx && f.SaysRx ? "audio.transmit_hold.filter_both"
                : f.SaysRx ? "audio.transmit_hold.filter_receive" : "audio.transmit_hold.filter_transmit");
            string where = Lexicon.Get(place == SixtyMeterPlace.Channel ? "audio.transmit_hold.place_channels"
                : place == SixtyMeterPlace.Segment ? "audio.transmit_hold.place_segment" : "audio.transmit_hold.place_sixty");
            return f.Say switch
            {
                FilterHoldSay.Narrowed => Lexicon.Get("audio.transmit_hold.filter_narrowed", ("which", which), ("place", where)),
                FilterHoldSay.PutBack => Lexicon.Get("audio.transmit_hold.filter_put_back", ("which", which)),
                FilterHoldSay.Widened => Lexicon.Get("audio.transmit_hold.filter_widened", ("which", which), ("place", where)),
                FilterHoldSay.CannotHold => Lexicon.Get("audio.transmit_hold.filter_cannot_hold", ("place", where)),
                FilterHoldSay.GaveUp => Lexicon.Get("audio.transmit_hold.filter_gave_up", ("place", where)),
                _ => null,
            };
        }

        /// <summary>A filter write of the hold's the radio refused or never answered
        /// (repair round 2, item 8): said, never silenced, so it is not taken as done.</summary>
        internal static string FilterNotTaken(bool tx, bool rx) => Lexicon.Get("audio.transmit_hold.filter_not_taken",
            ("which", Lexicon.Get(tx && rx ? "audio.transmit_hold.filter_both"
                : rx ? "audio.transmit_hold.filter_receive" : "audio.transmit_hold.filter_transmit")));

        /// <summary>A filter write of the hold's the radio never answered (repair round 3,
        /// item 7): not said as refused, since only the reply is missing.</summary>
        internal static string FilterNotAnswered(bool tx, bool rx) => Lexicon.Get("audio.transmit_hold.filter_not_answered",
            ("which", Lexicon.Get(tx && rx ? "audio.transmit_hold.filter_both"
                : rx ? "audio.transmit_hold.filter_receive" : "audio.transmit_hold.filter_transmit")));

        /// <summary>"Transmit power", "Tune power", or both.</summary>
        internal static string PowerWords(bool rf, bool tune) =>
            Lexicon.Get(rf && tune ? "audio.transmit_hold.power_both"
                : tune ? "audio.transmit_hold.power_tune" : "audio.transmit_hold.power_transmit");

        /// <summary>"Transmit power is at 100 watts." or "Tune power is not known yet."</summary>
        private static string PowerAt(bool rf, int? units, PowerWordsScale words) => units is int u
            ? Lexicon.Get("audio.transmit_hold.dummy_load_power_at", ("power", PowerWords(rf, !rf)), ("watts", Said(u, words)))
            : Lexicon.Get("audio.transmit_hold.dummy_load_power_unknown", ("power", PowerWords(rf, !rf)));

        /// <summary>The place a ceiling names, in words.</summary>
        internal static string PlaceWords(PowerCeiling c) => Lexicon.Get(c.Reason switch
        {
            PowerCeilingReason.SixtyMeterChannel => "audio.transmit_hold.place_channels",
            PowerCeilingReason.SixtyMeterSegment => "audio.transmit_hold.place_segment",
            PowerCeilingReason.SixtyMeterOutside => "audio.transmit_hold.place_sixty",
            PowerCeilingReason.ThirtyMeter => "audio.transmit_hold.place_thirty",
            PowerCeilingReason.ClassSegment => "audio.transmit_hold.place_class",
            _ => "audio.transmit_hold.place_sixty",
        });

        /// <summary>
        /// A setting in words, as the watts it nominally gives: "9 watts", "1 watt",
        /// and for 0 "zero, so nothing is transmitted" (on an Aurora a figure under
        /// 5 W rounds to 0 units, which is no RF at all, and the sentence must say so).
        /// </summary>
        /// <summary>
        /// A LIMIT in words (repair round 4, item 2): as <see cref="Watts"/>, except
        /// that zero is plain "zero", with no promise that nothing goes out. A limit
        /// is not the radio's power: a power field says the assurance only once the
        /// radio has confirmed zero, and a Settings figure of zero is not a promise
        /// on a rig that cannot run at zero.
        /// </summary>
        internal static string LimitWatts(int units, PowerScale scale) =>
            units <= 0 ? Lexicon.Get("audio.transmit_hold.limit_zero") : Watts(units, scale);

        internal static string Watts(int units, PowerScale scale)
        {
            if (units <= 0) return Lexicon.Get("audio.transmit_hold.no_rf");
            return WattsWords(scale.WattsAt(units));
        }

        /// <summary>
        /// A SETTING in words on the band it is used on (repair round 9): as
        /// <see cref="Watts"/>, on <paramref name="words"/>; and where the band's
        /// watts are not known (an Aurora with no transmit slice of ours), the setting
        /// as the percentage it is, never a guess at the watts.
        /// </summary>
        internal static string Said(int units, PowerWordsScale words)
        {
            if (units <= 0) return Lexicon.Get("audio.transmit_hold.no_rf");
            return words.WattsAt(units) is double w
                ? WattsWords(w)
                : Lexicon.Get("audio.transmit_hold.percent", ("setting", units.ToString(CultureInfo.InvariantCulture)));
        }

        private static string WattsWords(double w)
        {
            if (Math.Abs(w - 1.0) < 0.001) return Lexicon.Get("audio.transmit_hold.one_watt");
            string n = Math.Abs(w - Math.Round(w)) < 0.001
                ? ((int)Math.Round(w)).ToString(CultureInfo.InvariantCulture)
                : w.ToString("0.#", CultureInfo.InvariantCulture);
            return Lexicon.Get("audio.transmit_hold.watts", ("watts", n));
        }
    }
}
