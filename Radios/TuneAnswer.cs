using System;
using Flex.Smoothlake.FlexLib;

namespace Radios
{
    /// <summary>
    /// What the radio itself says about transmitting, at one moment. Nothing
    /// here is our request: <c>Radio.TXTune</c> is left out on purpose, because
    /// FlexLib's setter writes it before the command goes out, so reading it
    /// back only reads ourselves (#164).
    /// </summary>
    /// <param name="Transmitting">The radio's interlock reports TRANSMITTING. On
    /// its own this says RF is up, not whose: another client, a MOX or a
    /// hardware line can be what is transmitting.</param>
    /// <param name="Busy">The interlock is anywhere in a transmission, on the
    /// way up or down as well as at TRANSMITTING.</param>
    /// <param name="TxAllowed">
    /// <c>Radio.TXAllowed</c>, or null until the radio has reported it on this
    /// connection. FlexLib holds false until a status line says otherwise, so a
    /// bare false could be a radio that has said nothing yet.
    /// </param>
    /// <param name="NotReady">The interlock reports it cannot transmit.</param>
    /// <param name="Reason">The interlock's reason, <c>None</c> when it gave none.</param>
    /// <param name="Source">The radio's PTT source, as FlexLib parsed it.</param>
    /// <param name="AnotherClient">The radio names a transmitting client that
    /// is not this one.</param>
    /// <param name="RawSource">The radio's own <c>source=</c> word, for the
    /// trace, or null when none has been read: FlexLib's parse hides a list.</param>
    /// <param name="TxClient">The client handle the radio says is transmitting,
    /// for the trace. Zero when it names none.</param>
    /// <param name="OwnClient">Ours, for the trace.</param>
    public readonly record struct TuneReading(bool Transmitting, bool Busy, bool? TxAllowed, bool NotReady,
                                              InterlockReason Reason, PTTSource Source, bool AnotherClient,
                                              string? RawSource = null, uint TxClient = 0, uint OwnClient = 0)
    {
        /// <summary>No radio to ask.</summary>
        public static TuneReading Unknown => new(false, false, null, false, InterlockReason.None, PTTSource.None, false);

        /// <summary>
        /// The radio has positively said it will not transmit. An unread
        /// <see cref="TxAllowed"/> never counts: unknown is not a refusal.
        /// </summary>
        public bool RadioRefuses => !Transmitting && (TxAllowed == false || NotReady);

        /// <summary>
        /// The radio says, clearly, that another station holds its transmitter:
        /// it names a transmitting client that is not this one, AND its
        /// interlock reports a transmission in progress. Both, because a client
        /// handle on its own could be left over from a transmission that has
        /// ended. False whenever either is unread or unclear: unknown is never
        /// a reason to refuse (#911).
        /// </summary>
        public bool AnotherStationTransmitting => AnotherClient && (Transmitting || Busy);

        /// <summary>
        /// JJ Flexible's own 60 m judge on the transmit slice
        /// (<see cref="SixtyMeterChannels.JudgeTransmission"/>), read when the radio
        /// refuses; <see cref="SixtyMeterReason.None"/> off 60 m, or when nothing
        /// was found. The radio sends an EMPTY interlock reason when it refuses a
        /// signal on 60 m (measured on the 8600, 2026-12-15), so the reason the
        /// operator hears comes from here and never from <see cref="Reason"/>
        /// (#1418 F4). Not positional, so every reading built before it still is.
        /// </summary>
        public SixtyMeterReason SixtyMeter { get; init; }
    }

    /// <summary>Whose transmission is on the air (<see cref="FlexBase.WhoseTransmission"/>).</summary>
    public enum TransmissionOwner
    {
        /// <summary>The radio is not transmitting, nor on its way into or out of it.</summary>
        Nobody,
        /// <summary>This client's: the radio names it, or has named nobody yet and a key of ours is up.</summary>
        Ours,
        /// <summary>The radio names another client.</summary>
        AnotherStation,
        /// <summary>The radio transmits, names nobody, and no key of ours is up.</summary>
        Unnamed,
        /// <summary>No radio, no interlock report from it yet, or the reading failed.</summary>
        Unreadable,
    }

    /// <summary>
    /// What to say about a tune carrier, from what the radio did rather than
    /// from what we asked for (#447). The carrier command goes out regardless:
    /// this decides words and never decides whether to key, because nobody has
    /// yet read what <c>TXAllowed</c> reports on an out-of-band slice.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Noel at 29.800 MHz, past the top of 10 metres: <i>"tuning should not say
    /// tune on and not key."</i> The radio was right to refuse. The sentence
    /// was the defect: the operator waits for RF that is never coming, and on a
    /// real antenna may blame the tuner or the feedline.
    /// </para>
    /// <para>
    /// <b>A refusal waits the whole window.</b> The interlock may already read
    /// not ready at the press, before the radio has answered it, so "not
    /// keyed yet" proves nothing until the time the transmit checks allow a
    /// key-up has passed.
    /// </para>
    /// </remarks>
    public static class TuneAnswer
    {
        /// <summary>How long the radio gets to report the key: the same
        /// allowance the transmit checks give it.</summary>
        public const int WaitMs = ChainChecks.TxTuneProbeRunner.KeyUpTimeoutMs;

        /// <summary>
        /// Queued, not interrupting. An interrupter is never in the speech
        /// ledger, so a meter reading or the next key would cut the reason off
        /// for good, and the reason is the point of the sentence. Queued, a cut
        /// sentence is held and said again (#447). So the host must retire it,
        /// by its subject, the moment it stops being true: tune off, a new
        /// press, a tune that keys, a lost radio, shutdown.
        /// </summary>
        public const Speech.SpeechIntent NotKeyedIntent = Speech.SpeechIntent.Queue;

        /// <summary>
        /// Is what the radio reports THIS tune? It is when the radio is
        /// transmitting, on no other client's account, and names TUNE as the
        /// source. Being on the air is not enough: a hardware key, a MOX or
        /// another client can be what is transmitting.
        /// </summary>
        /// <remarks>
        /// Measured, not assumed: every <c>TXTune:True</c> in the traces is
        /// followed by <c>PTTSource:TUNE</c> within about 130 ms, nine of nine
        /// on a 6300 over SmartLink and four of four on an 8600. An idle-to-SW
        /// fallback stood here until that was read, and it let a stale tune
        /// request claim a later ordinary transmission.
        /// </remarks>
        public static bool ThisTuneKeyed(TuneReading now) =>
            now.Transmitting && !now.AnotherClient && now.Source == PTTSource.TUNE;

        /// <summary>The sentence once the radio has not keyed in time, or has
        /// keyed and we cannot say it was this tune.</summary>
        /// <param name="now">The radio's report.</param>
        /// <param name="tune">True for a tune carrier or the automatic tuner's start
        /// ("Tune refused, ..."); false for any other transmission, push to talk, the
        /// lock and the radio's own warning ("Transmit refused, ..."). Required, with
        /// no default (#1462): while it defaulted to the tune words, the three
        /// transmit callers never said which they were and so said "Tune refused"
        /// for every transmission. Every caller now states its form, and one that
        /// does not will not compile.</param>
        public static string NotKeyedSentence(TuneReading now, bool tune)
        {
            // Never deny what the radio reported: RF is up here, whoever's it is.
            if (now.Transmitting) return Say(tune, "audio.tune.transmitting_unconfirmed", "audio.transmit_answer.transmitting_unconfirmed");
            if (!now.RadioRefuses) return Say(tune, "audio.tune.unconfirmed", "audio.transmit_answer.unconfirmed");

            // #1418 F4: on 60 m the radio refuses with an empty reason (or calls it
            // out of band), so our own judge names what is wrong. Only where the
            // radio's reason says nothing more specific: a bad mode, a range, an
            // inhibit, a transverter, no transmit slice or an amplifier is still
            // that (repair round 2, item 13: the radio's own BAD_MODE wins).
            if (now.Reason is InterlockReason.None or InterlockReason.OUT_OF_BAND
                && SixtyMeterSentence(now.SixtyMeter, tune) is string sixty)
                return sixty;

            switch (now.Reason)
            {
                case InterlockReason.OUT_OF_BAND: return Say(tune, "audio.tune.refused_out_of_band", "audio.transmit_answer.refused_out_of_band");
                case InterlockReason.BAD_MODE: return Say(tune, "audio.tune.refused_bad_mode", "audio.transmit_answer.refused_bad_mode");
                case InterlockReason.PA_RANGE: return Say(tune, "audio.tune.refused_pa_range", "audio.transmit_answer.refused_pa_range");
                case InterlockReason.CLIENT_TX_INHIBIT: return Say(tune, "audio.tune.refused_inhibited", "audio.transmit_answer.refused_inhibited");
                case InterlockReason.XVTR_RX_ONLY: return Say(tune, "audio.tune.refused_rx_only", "audio.transmit_answer.refused_rx_only");
                case InterlockReason.NO_TX_ASSIGNED: return Say(tune, "audio.tune.refused_no_tx_slice", "audio.transmit_answer.refused_no_tx_slice");
                case InterlockReason.TGXL: return Say(tune, "audio.tune.refused_amplifier", "audio.transmit_answer.refused_amplifier");
                // The Power Genius XL holding the interlock. FlexLib named it
                // only after a JJFlex patch (MIGRATION.md item 31); stock
                // FlexLib reported None here.
                case InterlockReason.PGXL: return Say(tune, "audio.tune.refused_power_amplifier", "audio.transmit_answer.refused_power_amplifier");
                // The radio's own reasons, each its own sentence rather than the
                // generic refusal (#1161 repair round 3, item 10). DRAFT words.
                case InterlockReason.TUNED_TOO_FAR: return Say(tune, "audio.tune.refused_tuned_too_far", "audio.transmit_answer.refused_tuned_too_far");
                case InterlockReason.RCA_TXREQ: return Say(tune, "audio.tune.refused_rca_request", "audio.transmit_answer.refused_rca_request");
                case InterlockReason.ACC_TXREQ: return Say(tune, "audio.tune.refused_acc_request", "audio.transmit_answer.refused_acc_request");
                default: return Say(tune, "audio.tune.refused", "audio.transmit_answer.refused");
            }
        }

        /// <summary>The 60 m judge's reason in words, or null when it gave none
        /// (off 60 m, lawful, RTTY let through) or a power reason, which this judge
        /// never returns. DRAFT words (#1418 F4).</summary>
        private static string? SixtyMeterSentence(SixtyMeterReason reason, bool tune) => reason switch
        {
            SixtyMeterReason.Dial => Say(tune, "audio.tune.refused_sixty_dial", "audio.transmit_answer.refused_sixty_dial"),
            SixtyMeterReason.ChannelMode => Say(tune, "audio.tune.refused_sixty_channel_mode", "audio.transmit_answer.refused_sixty_channel_mode"),
            SixtyMeterReason.TooWideMode => Say(tune, "audio.tune.refused_sixty_too_wide_mode", "audio.transmit_answer.refused_sixty_too_wide_mode"),
            SixtyMeterReason.Emission => Say(tune, "audio.tune.refused_sixty_emission", "audio.transmit_answer.refused_sixty_emission"),
            SixtyMeterReason.EmissionCwEstimated => Say(tune, "audio.tune.refused_sixty_cw_edge", "audio.transmit_answer.refused_sixty_cw_edge"),
            SixtyMeterReason.EmissionFilterAssumed => Say(tune, "audio.tune.refused_sixty_filter_assumed", "audio.transmit_answer.refused_sixty_filter_assumed"),
            SixtyMeterReason.Outside => Say(tune, "audio.tune.refused_sixty_outside", "audio.transmit_answer.refused_sixty_outside"),
            _ => null,
        };

        /// <summary>The tune key or the transmit key, each written out in full so the
        /// Lexicon's key scan sees every one.</summary>
        private static string Say(bool tune, string tuneKey, string transmitKey) =>
            Lexicon.Get(tune ? tuneKey : transmitKey);
    }

    /// <summary>
    /// Whether a tune is up, from what the radio reported (#860). What FlexLib
    /// holds in <c>Radio.TXTune</c> is our own request, written before the
    /// command goes out, so on its own it proves nothing: a denied tune can
    /// leave it true while nothing is on the air.
    /// </summary>
    public static class TuneFact
    {
        /// <summary>
        /// The carrier is on the air, and it is this tune's: the radio reports
        /// transmitting, on the terms of <see cref="TuneAnswer.ThisTuneKeyed"/>.
        /// </summary>
        /// <param name="requestFlag"><c>Radio.TXTune</c>.</param>
        /// <param name="now">The radio's report now.</param>
        public static bool CarrierUp(bool requestFlag, TuneReading now) =>
            requestFlag && TuneAnswer.ThisTuneKeyed(now);

        /// <summary>
        /// A tune has been asked for and the radio has had no time to answer. It
        /// counts for a door, because a request queued a moment ago reaches the
        /// radio first. It stops counting at <see cref="TuneAnswer.WaitMs"/>,
        /// the time the radio gets to report the key, so a denied tune cannot go
        /// on refusing an ordinary send.
        /// </summary>
        public static bool Pending(bool requested, long msSinceRequest, TuneReading now) =>
            requested && !now.AnotherClient && msSinceRequest < TuneAnswer.WaitMs;
    }

    /// <summary>What a <see cref="TuneAnswerWatch"/> found this time round.</summary>
    public enum TuneWatchStep
    {
        /// <summary>Nothing to say yet.</summary>
        Wait,

        /// <summary>The radio or the session has gone: say nothing, ever.</summary>
        Abandon,

        /// <summary>This tune keyed.</summary>
        Keyed,

        /// <summary>The window has passed without this tune keying.</summary>
        NotKeyed,
    }

    /// <summary>
    /// One tune's wait for the radio's answer, with no timer and no window of
    /// its own, so the host's tick is all that is left to test on a radio.
    /// Pinned to the radio it was asked of: an answer from a session that has
    /// ended is transmit narration about nothing (#447).
    /// </summary>
    public sealed class TuneAnswerWatch
    {
        private readonly Func<TuneReading> _read;
        private readonly Func<bool> _stillOwed;
        private readonly Func<long> _elapsedMs;

        /// <param name="read">The radio now.</param>
        /// <param name="stillOwed">False once the session the tune belonged to
        /// has ended, however it ended.</param>
        /// <param name="elapsedMs">Time since the press.</param>
        public TuneAnswerWatch(Func<TuneReading> read, Func<bool> stillOwed, Func<long> elapsedMs)
        {
            _read = read;
            _stillOwed = stillOwed;
            _elapsedMs = elapsedMs;
        }

        /// <summary>The reading the last step decided on.</summary>
        public TuneReading Last { get; private set; }

        /// <summary>One look at the radio.</summary>
        public TuneWatchStep Step()
        {
            if (!_stillOwed()) return TuneWatchStep.Abandon;
            Last = _read();
            if (TuneAnswer.ThisTuneKeyed(Last)) return TuneWatchStep.Keyed;
            return _elapsedMs() >= TuneAnswer.WaitMs ? TuneWatchStep.NotKeyed : TuneWatchStep.Wait;
        }
    }
}
