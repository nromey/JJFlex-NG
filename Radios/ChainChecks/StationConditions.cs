using System;
using System.Globalization;

namespace Radios.ChainChecks
{
    /// <summary>
    /// The one place that reads and states the conditions a transmit
    /// measurement was taken under: frequency, mode and antenna port.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why this exists (#399).</b> Every transmit stage of the 2026-08-29 run
    /// on Don's radio recorded the frequency as unknown, and two of the three
    /// keying stages recorded no frequency at all. <i>A document describing an
    /// on-air transmission that cannot say where it transmitted is a defect in
    /// its own right</i>, and it is worse into a real antenna than into a dummy
    /// load.
    /// </para>
    /// <para>
    /// <b>It is also a dedup.</b> <see cref="TxTuneProbeRunner"/> and
    /// <see cref="TxDifferentialCapture"/> each carried their own byte-identical
    /// <c>SafeFrequency</c>, <c>SafeMode</c> and <c>SafeAntenna</c>. Two homes
    /// for one idea is this project's dominant defect, and it is what made the
    /// gap below need fixing twice. One home now, and every reader of a transmit
    /// condition goes through it.
    /// </para>
    /// <para>
    /// <b>The fallback, and why it is labelled rather than silent.</b>
    /// <c>FlexBase.TXFrequency</c> is a cached echo, filled from the transmit
    /// slice at connect and on every change, and it asks the slice itself when
    /// the echo is empty. So it reads zero only with no transmit slice to ask —
    /// and zero, formatted, is "0.000000 MHz", which is a plausible-looking lie.
    /// Zero therefore falls
    /// back to the receive slice, <b>and says so in the same breath</b>. On a
    /// station that is not split those are the same slice and the number is the
    /// right one; on a split station they are not, and the reader has been told
    /// which one they are holding. What must never happen is a bare number whose
    /// provenance nobody can recover afterwards.
    /// </para>
    /// <para>
    /// <b>Never throws.</b> A condition that cannot be read says so; it never
    /// guesses, and it never takes the measurement down with it.
    /// </para>
    /// </remarks>
    public static class StationConditions
    {
        /// <summary>What a reader sees when the radio simply has no value.</summary>
        public const string NotReported = "not reported";

        /// <summary>What a reader sees when asking the radio threw.</summary>
        public const string CouldNotBeRead = "could not be read";

        /// <summary>
        /// Hertz as an operator says a frequency: six decimal places of
        /// megahertz. Invariant, because this string is read by a support desk
        /// as often as by the operator and a comma decimal separator would be
        /// read as a thousands separator.
        /// </summary>
        public static string Format(ulong hz)
            => (hz / 1_000_000.0).ToString("0.000000", CultureInfo.InvariantCulture) + " MHz";

        /// <summary>
        /// The transmit frequency, in words, with the receive-slice fallback
        /// named when it is used. Never empty.
        /// </summary>
        public static string Frequency(FlexBase rig)
        {
            ulong tx;
            try { tx = rig?.TXFrequency ?? 0UL; }
            catch { return CouldNotBeRead; }

            if (tx != 0UL) return Format(tx);

            ulong rx;
            try { rx = rig?.RXFrequency ?? 0UL; }
            catch { return NotReported; }

            if (rx == 0UL) return NotReported;

            // Named, not substituted. See the class remarks: a bare number here
            // would be indistinguishable from a transmit-slice reading, and on a
            // split station it would be the wrong one.
            return Format(rx)
                 + " (the receive slice — the radio has not reported a transmit "
                 + "slice frequency this session)";
        }

        /// <summary>The transmit frequency in hertz, or 0 when it is not known.
        /// For callers that need the number rather than the sentence — the
        /// frequency hand-off pre-fills its box from this.</summary>
        public static ulong FrequencyHz(FlexBase rig)
        {
            try
            {
                ulong tx = rig?.TXFrequency ?? 0UL;
                if (tx != 0UL) return tx;
                return rig?.RXFrequency ?? 0UL;
            }
            catch { return 0UL; }
        }

        /// <summary>The transmit mode, in words. Never empty.</summary>
        public static string Mode(FlexBase rig)
        {
            try
            {
                string m = rig?.TXMode;
                return string.IsNullOrWhiteSpace(m) ? NotReported : m;
            }
            catch { return CouldNotBeRead; }
        }

        /// <summary>The transmit antenna port, in words. Never empty.</summary>
        public static string Antenna(FlexBase rig)
        {
            try
            {
                string a = rig?.TXAntennaName;
                return string.IsNullOrWhiteSpace(a) ? NotReported : a;
            }
            catch { return CouldNotBeRead; }
        }

        // ------------------------------------------------------------------
        //  Changing a condition mid-run: the shared refusal and confirmation
        //  vocabulary (#399, #411).
        // ------------------------------------------------------------------
        //
        // The Fixer's frequency hand-off and its mode hand-off make the same
        // promise — refuse while keyed, then report what the radio NOW says
        // rather than what was asked for (#164: the ack is not proof). The
        // frequency hand-off carried these sentences inline, and the Sprint 42
        // integration pass found that inlined vocabulary is exactly how the
        // Fixer grew a second frequency parser beside the one Home already
        // had. So the words live here, once, and both hand-offs read them.

        /// <summary>
        /// Whether the radio is keyed, FAILING CLOSED: a rig that cannot be
        /// asked — null, torn down mid-read, mid-disconnect — reads as keyed,
        /// because the cost of wrongly allowing a change under a live carrier
        /// is RF, and the cost of wrongly refusing one is a second press.
        /// </summary>
        public static bool KeyedFailClosed(FlexBase rig)
        {
            try { return rig == null || rig.Transmit || rig.TxTune; }
            catch { return true; }
        }

        /// <summary>
        /// The refusal a hand-off speaks when <see cref="KeyedFailClosed"/>
        /// says no. Spoken rather than silently ignored: a button that does
        /// nothing reads as a broken button.
        /// </summary>
        public static string RefusedWhileKeyed(string what)
            => "The radio is transmitting. Wait until it stops, then change the "
             + what + ".";

        /// <summary>
        /// A transmit mode in WORDS, for anything a screen reader will read
        /// aloud. Returns the token unchanged when it is not one we know.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Noel, 2026-08-30, reading the Fixer's confirmations: <i>"expand the
        /// mode"</i>. The reason is sharper than tidiness. A reader says
        /// <c>USB</c> as three letters, and the one dialog these sentences are
        /// spoken in is the transmit-audio walk — where the operator's
        /// microphone is very often plugged into a USB interface, and where
        /// half the surrounding prose is about USB devices. "The radio now
        /// reports U S B" is a genuine collision, in the one place it can least
        /// afford one.
        /// </para>
        /// <para>
        /// Returns the BARE phrase, because Noel's own two examples need
        /// different endings — "set to upper sideband" reads naturally, while
        /// "reports upper sideband" does not and wants the noun: "reports
        /// upper sideband mode". So the caller adds "mode" where its sentence
        /// needs it. That noun is what finally kills the cable reading, so a
        /// caller writing a bare-sounding sentence should include it.
        /// </para>
        /// <para>
        /// Unknown tokens pass through as themselves rather than being
        /// swallowed or guessed at. The radio may report a mode this build has
        /// never heard of — saying it back verbatim is honest, and saying
        /// nothing is not.
        /// </para>
        /// <para>The words live in <see cref="ModeWords.InWords"/>, beside the
        /// short spoken forms every other mode announcement uses, so there is
        /// one source of mode words.</para>
        /// </remarks>
        public static string ModeInWords(string mode) => ModeWords.InWords(mode);

        // ── The confirmation vocabulary, said in as few words as it takes ──
        //
        // Ruled by Noel 2026-08-31, reading the long forms these replaced:
        // "Again, too many words. Just 'mode change not accepted'. It already
        // shows what the mode is." And: "This is stuff that a ham, being techie
        // people that we are, don't need to be told simple stuff like this like
        // we're five."
        //
        // The value is deliberately NOT repeated back. The dialog already
        // displays the mode and the frequency; saying them again spends the
        // operator's time telling them something on screen in front of them.
        // What they cannot see is whether the RADIO agreed, and that is the
        // whole content of these three lines.
        //
        // "accepted" is doing precise work and is not a synonym for "sent".
        // #164: the radio acks transmit writes it does not apply, so every
        // sentence here is built from what the radio REPORTS afterwards.
        // There is deliberately no sentence in this vocabulary for "we sent
        // the command" — that is the sentence the frequency hand-off shipped
        // with once, and it told an operator they had moved when they had not.

        /// <summary>"Mode change accepted." — the radio's own report agrees
        /// with what was asked for.</summary>
        public static string ChangeAccepted(string what)
            => Capitalize(what) + " change accepted.";

        /// <summary>"Mode change not accepted." — the radio answered with
        /// something else. What it reports instead is on screen.</summary>
        public static string ChangeNotAccepted(string what)
            => Capitalize(what) + " change not accepted.";

        /// <summary>
        /// The radio is reporting nothing at all for this condition. Three
        /// extra words, and they earn their place: every other line here is
        /// short because the display carries the value, and THIS is the case
        /// where the display has nothing to carry.
        /// </summary>
        public static string ChangeNotAcceptedNothingReported(string what)
            => Capitalize(what) + " change not accepted. No " + (what ?? "").ToLowerInvariant()
             + " reported.";

        private static string Capitalize(string s)
            => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        /// <summary>
        /// One evidence line naming all three, for a stage that keyed the
        /// transmitter. Read AT THE MOMENT OF THE MEASUREMENT, never afterwards
        /// — the operator may retune between stages, and the whole point of
        /// recording this per stage is that a run measured at two frequencies
        /// says which stage ran where (#399).
        /// </summary>
        public static string Line(FlexBase rig)
            => "Frequency: " + Frequency(rig) + Environment.NewLine
             + "Mode: " + Mode(rig) + Environment.NewLine
             + "Transmit antenna: " + Antenna(rig) + Environment.NewLine;

        /// <summary>
        /// " on 14.250000 MHz in USB", or as much of it as is actually known —
        /// for a sentence that tells an operator what pressing Run will do.
        /// Empty when nothing is known, because an empty clause is better than
        /// a clause that says nothing twice.
        /// </summary>
        public static string OnInPhrase(string frequency, string mode)
        {
            string s = "";
            if (!string.IsNullOrWhiteSpace(frequency)
                && frequency != NotReported && frequency != CouldNotBeRead)
                s += " on " + frequency.Trim();
            if (!string.IsNullOrWhiteSpace(mode)
                && mode != NotReported && mode != CouldNotBeRead)
                s += " in " + mode.Trim();
            return s;
        }

        /// <summary>
        /// Read a frequency the way an operator types one, through the one
        /// reader every door that takes a typed frequency shares
        /// (<see cref="Radios.TypedFrequency"/>, #1429 step 6, design 8).
        /// </summary>
        /// <remarks>
        /// This kept a reader of its own until step 6, and so did the Ctrl+F
        /// box and the Frequency field; each refused something the others
        /// read. It accepted the dotted MHz.kHz.Hz grouping, one point as
        /// megahertz and bare kilohertz, and those still read exactly as
        /// they did. What changed is that a comma now groups thousands of
        /// kilohertz before the point, as Noel ruled for typed entry on
        /// 2026-10-25. It reads with no ceiling, as it always did (Noel's J6,
        /// 2026-12-18: the 1,000 MHz ceiling is not part of the ruling), so
        /// the memory editor and the Fix tool take every frequency they took.
        /// </remarks>
        /// <returns>True when <paramref name="text"/> named a frequency; false
        /// leaves <paramref name="hz"/> at zero and the caller refuses.</returns>
        public static bool TryParse(string text, out ulong hz)
            => Radios.TypedFrequency.TryRead(text, out hz, Radios.TypedFrequency.NoCeiling);
    }
}
