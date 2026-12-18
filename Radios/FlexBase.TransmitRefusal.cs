#nullable enable
using System;
using System.Diagnostics;
using Flex.Smoothlake.FlexLib;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// When the radio refuses to transmit, the operator is told, once (#1419;
    /// ruled by Noel 2026-12-15: <i>"tell the user why"</i>, and transmit
    /// fails gracefully with a short message). This part holds the rig's side:
    /// the one decider of whether the radio's own warning is spoken, the
    /// warning itself, and the honest "the radio confirmed our key" reading
    /// the Fix tool's audit uses.
    /// </summary>
    /// <remarks>
    /// Every sentence is <see cref="Radios.TuneAnswer.NotKeyedSentence"/>'s: the
    /// radio's reason when FlexLib knows it. The watches that answer our own
    /// keys are <see cref="TransmitRefusalWatch"/>, in the push to talk
    /// controller and the automatic tuner's start.
    /// </remarks>
    public partial class FlexBase
    {
        /// <summary>The one decider of whether a refusal is said (see <see cref="TransmitRefusalNotice"/>).</summary>
        public TransmitRefusalNotice RefusalNotice { get; } = new();

        /// <summary>
        /// Called with the sentence when the radio's own refusal warning is
        /// spoken. The main window plays the error tone here, as the tune's
        /// refusal does; a test records it. Called on FlexLib's reader thread.
        /// </summary>
        public Action<string>? RadioRefusalSaid { get; set; }

        /// <summary>
        /// The radio itself confirms our key: our Mox (<see cref="Transmit"/>,
        /// which FlexLib sets on our own write, before any status) AND the
        /// radio's interlock reading Transmitting, on no other client's account.
        /// Our Mox alone is our own echo: on 2026-12-15 at 5.340 the 8600
        /// refused with its interlock NotReady the whole time while Mox read
        /// true, and the Fix tool's audit said "the radio confirmed
        /// transmitting" (#1419).
        /// </summary>
        /// <remarks>
        /// Not the busy reading (<see cref="RadioInterlockReportsTransmit"/>):
        /// that admits PTTRequested and UnkeyRequested, which the radio reports
        /// before RF and during the unkey, and FlexLib sets Mox in both, so a
        /// poll landing on either confirmed a key the radio never carried
        /// (repair round 1, Codex's blocker).
        /// </remarks>
        public bool RadioConfirmsOurKey
        {
            get
            {
                if (!Transmit) return false;
                TuneReading now = ReadTuneStanding();
                return now.Transmitting && !now.AnotherClient;
            }
        }

        /// <summary>
        /// The radio's Transmitting belongs to <paramref name="key"/> (#1419,
        /// repair round 3; Codex's re-check): its ON was written (or it continues
        /// a carrier of ours whose ON was), the connection that ON went out on is
        /// still up, and the radio has reported TRANSMITTING there AFTER that
        /// write. A carrier still reported from before (a quick re-press before
        /// the previous carrier's receive) is not this key's, and neither is a
        /// key still waiting in the queue. Read-only.
        /// </summary>
        public bool RadioReportsTransmittingFor(OwnKey? key)
        {
            if (key == null || key.State != OwnKey.OnWritten) return false;
            return InterlockReports.TransmittingReportedAfter(key.Connection, key.OnMark);
        }

        /// <summary>
        /// There is a radio whose interlock can be read: without one, nothing
        /// will report a key of ours, so nothing waits for that report (#1419).
        /// </summary>
        public bool HasRadioToAsk => theRadio != null;

        /// <summary>
        /// The radio already says it will not transmit, before any key of ours
        /// (<see cref="TransmitRefusalWatch.RefusesBeforeTheKey"/>): the reading,
        /// for its reason, when it does; null when it does not, or with no radio
        /// (#1419, ruled by Noel 2026-12-16 13:59). Read-only.
        /// </summary>
        public TuneReading? RadioRefusesBeforeTheKey()
        {
            Radio radio = theRadio;
            if (radio == null) return null;
            TuneReading now = ReadTuneStanding();
            return TransmitRefusalWatch.RefusesBeforeTheKey(radio.InterlockState, now) ? now : null;
        }

        /// <summary>
        /// The radio's own message (<c>messageReceivedHandler</c>). A refusal
        /// warning, one naming the interlock, is spoken when the notice allows
        /// it; anything else stays in the trace only, as before.
        /// </summary>
        private void NoteRadioMessage(MessageSeverity severity, string message)
        {
            if (string.IsNullOrEmpty(message)
                || message.IndexOf("interlock", StringComparison.OrdinalIgnoreCase) < 0) return;
            TuneReading now = ReadTuneStanding();
            if (!RefusalNotice.RadioWarningShouldSpeak(now, Environment.TickCount64, out string why))
            {
                Tracing.TraceLine("Radio refusal warning not spoken: " + why + "; the radio reads " + now, TraceLevel.Info);
                return;
            }
            string sentence = Radios.TuneAnswer.NotKeyedSentence(now, tune: false);   // VOX, a foot switch or a hand microphone: a transmission (#1462)
            Tracing.TraceLine("Radio refusal warning spoken: '" + sentence + "' (" + severity + "); the radio reads " + now, TraceLevel.Info);
            try { RadioRefusalSaid?.Invoke(sentence); }
            catch (Exception ex) { Tracing.TraceLine("Radio refusal warning: the hook threw " + ex.Message, TraceLevel.Error); }
            if (!SuppressSpeech)
                ScreenReaderOutput.Speak(sentence, Radios.TuneAnswer.NotKeyedIntent, VerbosityLevel.Critical,
                    subject: Speech.SpeechSubject.TransmitRadioRefused);
        }

        /// <summary>The radio's interlock or its transmit permission changed:
        /// a reading that no longer refuses ends the refusal the notice holds.</summary>
        private void NoteInterlockForRefusals()
        {
            try
            {
                TuneReading now = ReadTuneStanding();
                RefusalNotice.InterlockReported(now);
                // A refusal sentence not yet heard is retired once the radio no
                // longer refuses (repair round 1): a cut copy must not come back
                // after the operator has moved into the band, or while the radio
                // transmits.
                if (!now.RadioRefuses)
                    ScreenReaderOutput.Supersede(Speech.SpeechSubject.TransmitRadioRefused, "the radio no longer refuses");
            }
            catch (Exception ex) { Tracing.TraceLine("NoteInterlockForRefusals: " + ex.Message, TraceLevel.Error); }
        }
    }
}
