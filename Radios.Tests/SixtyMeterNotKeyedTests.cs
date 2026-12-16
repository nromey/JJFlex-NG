using System;
using Flex.Smoothlake.FlexLib;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #1418 F4 and the transmit form (#1161 lane B, B2 pieces 8a and 8b): when
    /// the radio will not key on 60 m it sends no reason, so the sentence names
    /// what our own 60 m judge found; and every sentence has a "Transmit refused"
    /// form for push to talk, the lock and the radio's own warning, while the
    /// default keeps today's tune words.
    /// </summary>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class SixtyMeterNotKeyedTests
    {
        public SixtyMeterNotKeyedTests() => Lexicon.Load(Lexicon.Partitions);

        private static TuneReading Refused(InterlockReason reason = InterlockReason.None,
                                           SixtyMeterReason sixty = SixtyMeterReason.None)
            => TuneReading.Unknown with { NotReady = true, Reason = reason, SixtyMeter = sixty };

        [Theory]
        [InlineData(SixtyMeterReason.Dial, "audio.tune.refused_sixty_dial", "audio.transmit_answer.refused_sixty_dial")]
        [InlineData(SixtyMeterReason.ChannelMode, "audio.tune.refused_sixty_channel_mode", "audio.transmit_answer.refused_sixty_channel_mode")]
        [InlineData(SixtyMeterReason.TooWideMode, "audio.tune.refused_sixty_too_wide_mode", "audio.transmit_answer.refused_sixty_too_wide_mode")]
        [InlineData(SixtyMeterReason.Emission, "audio.tune.refused_sixty_emission", "audio.transmit_answer.refused_sixty_emission")]
        [InlineData(SixtyMeterReason.EmissionCwEstimated, "audio.tune.refused_sixty_cw_edge", "audio.transmit_answer.refused_sixty_cw_edge")]
        [InlineData(SixtyMeterReason.EmissionFilterAssumed, "audio.tune.refused_sixty_filter_assumed", "audio.transmit_answer.refused_sixty_filter_assumed")]
        [InlineData(SixtyMeterReason.Outside, "audio.tune.refused_sixty_outside", "audio.transmit_answer.refused_sixty_outside")]
        public void An_empty_or_out_of_band_refusal_on_60_meters_names_our_judges_reason(SixtyMeterReason sixty, string tuneKey, string transmitKey)
        {
            // BAD_MODE is no longer here (repair round 2, item 13): it pinned the wrong
            // precedence, our judge's words over the radio's own reason.
            foreach (var radioSaid in new[] { InterlockReason.None, InterlockReason.OUT_OF_BAND })
            {
                Assert.Equal(Lexicon.Get(tuneKey), TuneAnswer.NotKeyedSentence(Refused(radioSaid, sixty)));
                Assert.Equal(Lexicon.Get(transmitKey), TuneAnswer.NotKeyedSentence(Refused(radioSaid, sixty), tune: false));
            }
            Assert.StartsWith("Tune refused on 60 meters", Lexicon.Get(tuneKey), StringComparison.Ordinal);
            Assert.StartsWith("Transmit refused on 60 meters", Lexicon.Get(transmitKey), StringComparison.Ordinal);
        }

        [Fact]
        public void The_dial_and_outside_sentences_say_what_to_check_because_we_never_move_the_dial_or_XIT()
        {
            foreach (var key in new[] { "audio.tune.refused_sixty_dial", "audio.tune.refused_sixty_outside",
                                        "audio.transmit_answer.refused_sixty_dial", "audio.transmit_answer.refused_sixty_outside" })
                Assert.Contains("Check the dial, XIT and split.", Lexicon.Get(key), StringComparison.Ordinal);
        }

        [Fact]
        public void Control_with_no_60_meter_reason_the_words_are_todays()
        {
            Assert.Equal(Lexicon.Get("audio.tune.refused_out_of_band"), TuneAnswer.NotKeyedSentence(Refused(InterlockReason.OUT_OF_BAND)));
            Assert.Equal(Lexicon.Get("audio.tune.refused"), TuneAnswer.NotKeyedSentence(Refused()));
            // A power reason is never the judge's, and is never said here.
            Assert.Equal(Lexicon.Get("audio.tune.refused"), TuneAnswer.NotKeyedSentence(Refused(sixty: SixtyMeterReason.PowerAboveCap)));
        }

        /// <summary>Repair round 2, item 13: our stricter-than-the-radio findings (the
        /// filter, CW's edge, the assumed width) never read as the radio's reason.</summary>
        [Theory]
        [InlineData("audio.tune.refused_sixty_emission")]
        [InlineData("audio.tune.refused_sixty_cw_edge")]
        [InlineData("audio.tune.refused_sixty_filter_assumed")]
        [InlineData("audio.transmit_answer.refused_sixty_emission")]
        [InlineData("audio.transmit_answer.refused_sixty_cw_edge")]
        [InlineData("audio.transmit_answer.refused_sixty_filter_assumed")]
        public void A_finding_stricter_than_the_radio_is_said_as_ours_not_the_radios(string key)
        {
            string s = Lexicon.Get(key);
            Assert.Contains("by JJ Flexible's 60 meter rules", s, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("the radio may allow more", s, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(InterlockReason.BAD_MODE, "audio.tune.refused_bad_mode")]
        [InlineData(InterlockReason.PA_RANGE, "audio.tune.refused_pa_range")]
        [InlineData(InterlockReason.CLIENT_TX_INHIBIT, "audio.tune.refused_inhibited")]
        [InlineData(InterlockReason.XVTR_RX_ONLY, "audio.tune.refused_rx_only")]
        [InlineData(InterlockReason.NO_TX_ASSIGNED, "audio.tune.refused_no_tx_slice")]
        [InlineData(InterlockReason.TGXL, "audio.tune.refused_amplifier")]
        [InlineData(InterlockReason.PGXL, "audio.tune.refused_power_amplifier")]
        public void Control_a_specific_reason_from_the_radio_is_still_said_on_60_meters(InterlockReason reason, string key)
        {
            Assert.Equal(Lexicon.Get(key), TuneAnswer.NotKeyedSentence(Refused(reason, SixtyMeterReason.Dial)));
        }

        [Fact]
        public void A_reason_is_never_said_unless_the_radio_refused()
        {
            var keyed = TuneReading.Unknown with { Transmitting = true, Busy = true, SixtyMeter = SixtyMeterReason.Dial };
            Assert.Equal(Lexicon.Get("audio.tune.transmitting_unconfirmed"), TuneAnswer.NotKeyedSentence(keyed));
            var silent = TuneReading.Unknown with { SixtyMeter = SixtyMeterReason.Dial };
            Assert.Equal(Lexicon.Get("audio.tune.unconfirmed"), TuneAnswer.NotKeyedSentence(silent));
        }

        /// <summary>8b: the optional parameter's default is today's tune words, and the
        /// transmit form says "Transmit" for every reason the radio gives.</summary>
        [Theory]
        [InlineData(InterlockReason.None, "audio.tune.refused", "audio.transmit_answer.refused")]
        [InlineData(InterlockReason.OUT_OF_BAND, "audio.tune.refused_out_of_band", "audio.transmit_answer.refused_out_of_band")]
        [InlineData(InterlockReason.BAD_MODE, "audio.tune.refused_bad_mode", "audio.transmit_answer.refused_bad_mode")]
        [InlineData(InterlockReason.PA_RANGE, "audio.tune.refused_pa_range", "audio.transmit_answer.refused_pa_range")]
        [InlineData(InterlockReason.CLIENT_TX_INHIBIT, "audio.tune.refused_inhibited", "audio.transmit_answer.refused_inhibited")]
        [InlineData(InterlockReason.XVTR_RX_ONLY, "audio.tune.refused_rx_only", "audio.transmit_answer.refused_rx_only")]
        [InlineData(InterlockReason.NO_TX_ASSIGNED, "audio.tune.refused_no_tx_slice", "audio.transmit_answer.refused_no_tx_slice")]
        [InlineData(InterlockReason.TGXL, "audio.tune.refused_amplifier", "audio.transmit_answer.refused_amplifier")]
        [InlineData(InterlockReason.PGXL, "audio.tune.refused_power_amplifier", "audio.transmit_answer.refused_power_amplifier")]
        public void Every_refusal_has_a_transmit_form_and_the_default_is_the_tune_form(InterlockReason reason, string tuneKey, string transmitKey)
        {
            Assert.Equal(Lexicon.Get(tuneKey), TuneAnswer.NotKeyedSentence(Refused(reason)));
            Assert.Equal(Lexicon.Get(tuneKey), TuneAnswer.NotKeyedSentence(Refused(reason), tune: true));
            string transmit = TuneAnswer.NotKeyedSentence(Refused(reason), tune: false);
            Assert.Equal(Lexicon.Get(transmitKey), transmit);
            Assert.StartsWith("Transmit refused", transmit, StringComparison.Ordinal);
            Assert.DoesNotContain("Tune", transmit, StringComparison.Ordinal);
            Assert.DoesNotContain("tune carrier", transmit, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void The_unconfirmed_sentences_have_a_transmit_form_too()
        {
            var keyed = TuneReading.Unknown with { Transmitting = true, Busy = true };
            Assert.Equal(Lexicon.Get("audio.transmit_answer.transmitting_unconfirmed"), TuneAnswer.NotKeyedSentence(keyed, tune: false));
            Assert.Equal(Lexicon.Get("audio.transmit_answer.unconfirmed"), TuneAnswer.NotKeyedSentence(TuneReading.Unknown, tune: false));
        }

        /// <summary>Repair round 2, item 14: a caller that only watched the radio sent
        /// nothing, so the transmit form never says a transmit was sent.</summary>
        [Fact]
        public void The_transmit_forms_are_true_for_a_caller_that_only_observed()
        {
            foreach (var key in new[] { "audio.transmit_answer.unconfirmed", "audio.transmit_answer.transmitting_unconfirmed" })
            {
                string s = Lexicon.Get(key);
                Assert.DoesNotContain("sent", s, StringComparison.OrdinalIgnoreCase);
                Assert.StartsWith("The radio", s, StringComparison.Ordinal);
            }
        }
    }
}
