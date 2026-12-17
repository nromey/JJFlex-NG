using HamBands;

namespace Radios
{
    /// <summary>
    /// Builds plain-English radio status for speech and status display.
    /// </summary>
    public static class RadioStatusBuilder
    {
        /// <summary>
        /// Build a comprehensive multi-slice status for Ctrl+Shift+S, SPOKEN.
        /// Returns something like:
        ///   "2 slices. Slice A selected, transmit, 14.250 megahertz, USB, pan 50.
        ///    Slice B, 7.150 megahertz, Digital USB, muted, pan 85."
        /// Falls back to single-slice BuildSpokenStatus if only one slice.
        /// </summary>
        /// <remarks>
        /// <para>The mode is said through <see cref="ModeWords.Spoken"/>, so the
        /// status key says "Digital USB" where the mode keys and the Mode
        /// menu already did, rather than the raw DIGU (ruled J41, 2026-11-07).
        /// The Status dialog's Slices rows and its At connect reference are
        /// DISPLAYED and keep the radio's letters: they come from
        /// <see cref="BuildFullSliceStatusForDisplay"/> and
        /// <see cref="BuildConnectCensusForDisplay"/>.</para>
        /// </remarks>
        public static string BuildFullSliceStatus(FlexBase radio) =>
            BuildFullSliceStatus(radio, ModeWords.Spoken);

        /// <summary>
        /// As <see cref="BuildFullSliceStatus(FlexBase)"/>, for the Speak Status
        /// key while our own key is down (#1419, repair round 5; Codex's
        /// re-check of round 4). <paramref name="transmitReported"/> false: the
        /// radio has not yet reported transmitting for that key, so the lead
        /// does not say "Transmitting on" from the Mox cache, which FlexLib sets
        /// on our own write and on the radio's PTT requested echo; it says the
        /// receive form, and push to talk's own status, appended by the caller,
        /// says the transmit is requested.
        /// </summary>
        public static string BuildFullSliceStatus(FlexBase radio, bool transmitReported) =>
            BuildFullSliceStatus(radio, ModeWords.Spoken, transmitReported);

        /// <summary>
        /// The same status as <see cref="BuildFullSliceStatus(FlexBase)"/>
        /// with each mode in the radio's own letters, for a surface that shows
        /// it (the Status dialog's rows). The screen and braille keep the
        /// letters.
        /// </summary>
        public static string BuildFullSliceStatusForDisplay(FlexBase radio) =>
            BuildFullSliceStatus(radio, ModeAsDisplayed);

        /// <summary>
        /// The full slice census a connect keeps for the Status dialog's At
        /// connect section, in the radio's letters.
        /// </summary>
        /// <remarks>
        /// Never spoken: <see cref="ConnectBriefing.Settle"/> keeps it only in
        /// <see cref="ConnectBriefing.Reference"/>, which only the Status dialog
        /// reads, and the spoken lead carries the slice count with no mode. So
        /// it follows the display rule (J41), the same as the Slices rows a few
        /// lines below it in that dialog.
        /// </remarks>
        public static string BuildConnectCensusForDisplay(FlexBase radio, string model, string connType) =>
            Lexicon.Get("connect.home.connected_with_slices",
                ("model", model), ("connType", connType),
                ("status", BuildFullSliceStatusForDisplay(radio)));

        /// <summary>The mode as the screen shows it: the radio's own letters.</summary>
        private static string ModeAsDisplayed(string? mode) => mode ?? "";

        private static string BuildFullSliceStatus(FlexBase radio, System.Func<string?, string> modeText,
            bool transmitReported = true)
        {
            if (radio == null)
                return "No radio connected";

            int numSlices = radio.MyNumSlices;
            if (numSlices == 0)
                return BuildSingleSliceStatus(radio, modeText, transmitReported);

            if (numSlices == 1)
                return BuildSingleSliceStatus(radio, modeText, transmitReported);

            var parts = new System.Collections.Generic.List<string>();
            parts.Add($"{numSlices} slices");

            int rxVfo = radio.RXVFO;
            int txVfo = radio.TXVFO;

            for (int i = 0; i < numSlices; i++)
            {
                var slice = radio.VFOToSlice(i);
                if (slice == null) continue;

                string letter = slice.Letter ?? i.ToString();
                double freqMhz = slice.Freq;
                string mode = modeText(slice.DemodMode);
                bool isMuted = slice.Mute;
                int pan = slice.AudioPan;
                bool isActive = (i == rxVfo);
                bool isTx = (i == txVfo);

                var sb = new System.Text.StringBuilder();
                sb.Append($"Slice {letter}");

                // MultiFlex ownership
                string owner = radio.GetSliceOwnerName(slice.ClientHandle);
                if (owner != null)
                    sb.Append($", {owner}");

                if (isActive) sb.Append(", selected");
                if (isTx) sb.Append(", transmit");

                sb.Append($", {freqMhz:F3} megahertz, {mode}");

                if (isMuted) sb.Append(", muted");

                // Pan as the number, same as the pan sub-layer says. #536,
                // ruled 2026-09-06: the words scale is gone entirely. It used
                // to live here as a hardcoded copy of the bands, then as a
                // shared call on one scale from 2026-08-27 — one vocabulary
                // instead of two. Now it is no vocabulary instead of one,
                // which keeps this line and the control in agreement for the
                // same reason the shared scale did.
                sb.Append($", pan {pan}");

                parts.Add(sb.ToString());
            }

            return string.Join(". ", parts);
        }

        /// <summary>
        /// Build a concise spoken status message, the mode said through
        /// <see cref="ModeWords.Spoken"/>. Home's return status speaks it.
        /// </summary>
        public static string BuildSpokenStatus(FlexBase radio) =>
            BuildSingleSliceStatus(radio, ModeWords.Spoken);

        private static string BuildSingleSliceStatus(FlexBase radio, System.Func<string?, string> modeText,
            bool transmitReported = true)
        {
            if (radio == null)
                return "No radio connected";

            var snap = BuildDetailedStatus(radio);
            // Our key not yet reported by the radio (#1419, repair round 5).
            if (!transmitReported) snap.IsTransmitting = false;
            if (!snap.IsConnected)
                return "No radio connected";

            if (!snap.HasActiveSlice)
            {
                // Assert an ABSENCE only when the slice census has actually
                // arrived. During a connect, slices take a second or two to
                // populate, and this used to return "no active slice" in that
                // window — a sentence that was false within two seconds, spoken
                // to the operator by the post-dialog status path (#348).
                // MyNumSlices > 0 is the same test SpeakConnectStatus applies
                // before trusting slice facts; until it passes, say only what
                // is known: the connection itself.
                return radio.MyNumSlices > 0
                    ? $"Connected to {snap.RadioModel}, no active slice"
                    : $"Connected to {snap.RadioModel}";
            }

            string bandPart = string.IsNullOrEmpty(snap.BandSpoken) ? "" : $", {snap.BandSpoken} band";
            string slicePart = string.IsNullOrEmpty(snap.SliceLetter) ? "" : $", slice {snap.SliceLetter}";

            string mode = modeText(snap.Mode);
            if (snap.IsTransmitting)
            {
                return $"Transmitting on {snap.FrequencySpoken}, {mode}{bandPart}{slicePart}, {snap.SignalDisplay}";
            }
            else
            {
                return $"Listening on {snap.FrequencySpoken}, {mode}{bandPart}{slicePart}";
            }
        }

        /// <summary>
        /// Build a full status snapshot for the status dialog.
        /// </summary>
        public static RadioStatusSnapshot BuildDetailedStatus(FlexBase radio)
        {
            var snap = new RadioStatusSnapshot();
            if (radio == null)
                return snap;

            snap.IsConnected = true;
            snap.RadioModel = radio.RadioModel;
            snap.RadioNickname = radio.RadioNickname;
            snap.IsRemote = radio.RemoteRig;
            snap.IsTransmitting = radio.Transmit;
            snap.HasActiveSlice = radio.HasActiveSlice;

            if (!snap.HasActiveSlice)
                return snap;

            ulong freq = radio.Frequency;
            snap.FrequencyDisplay = FormatFreqDisplay(freq);
            snap.FrequencySpoken = FrequencyToSpoken(freq);
            snap.Mode = radio.Mode;

            snap.SliceLetter = snap.IsTransmitting
                ? radio.TXSliceLetter
                : radio.ActiveSliceLetter;

            // Band lookup
            var band = Bands.Query(freq);
            if (band != null)
            {
                snap.BandName = band.Name;
                snap.BandSpoken = BandToSpoken(band.Name);
            }

            // Signal: S-units when receiving, watts when transmitting
            if (snap.IsTransmitting)
            {
                // Real watts, decimals and all. radio.SMeter truncates on
                // transmit, so sub-watt drive read as "0 watts" — the same
                // thing it says when the radio is not transmitting at all.
                snap.SignalDisplay = FlexBase.FormatForwardPowerSpoken(radio.ForwardPowerWatts);
            }
            else
            {
                // One rule, one place. This was inline here and inline again
                // in the spoken S-meter command, and the two drifted — one
                // multiplied the excess by six, the other by ten. See
                // SMeterReading for why multiplying is always wrong.
                snap.SignalDisplay = SMeterReading.Display(radio.SMeter);
            }

            return snap;
        }

        /// <summary>
        /// Format frequency in Hz to display string like "14.250.000".
        /// Mirrors globals.vb FormatFreqUlong pattern.
        /// </summary>
        internal static string FormatFreqDisplay(ulong freqHz)
        {
            string str = freqHz.ToString();
            // Pad to at least 7 characters
            while (str.Length < 7)
                str = "0" + str;
            int len = str.Length;
            return str.Substring(0, len - 6) + "." + str.Substring(len - 6, 3) + "." + str.Substring(len - 3);
        }

        /// <summary>
        /// Convert frequency in Hz to spoken form like "14.250 megahertz".
        /// </summary>
        internal static string FrequencyToSpoken(ulong freqHz)
        {
            double mhz = freqHz / 1_000_000.0;
            // Format to 3 decimal places (kHz resolution)
            return $"{mhz:F3} megahertz";
        }

        /// <summary>
        /// Convert band name like "20m" to spoken form like "20 meter".
        /// </summary>
        internal static string BandToSpoken(string name)
        {
            if (string.IsNullOrEmpty(name))
                return "";

            // "20m" → "20 meter", "70cm" → "70 centimeter", "6mm" → "6 millimeter"
            if (name.EndsWith("cm"))
                return name.Substring(0, name.Length - 2) + " centimeter";
            if (name.EndsWith("mm"))
                return name.Substring(0, name.Length - 2) + " millimeter";
            if (name.EndsWith("m"))
                return name.Substring(0, name.Length - 1) + " meter";

            return name;
        }
    }
}
