// ****************************************************************************
///*!	\file Alert.cs
// *	\brief Client-facing operator alert model and message catalog
// *
// *	\copyright	Copyright 2026 FlexRadio Systems.  All Rights Reserved.
// *				Unauthorized use, duplication or distribution of this software is
// *				strictly prohibited by law.
// *
// *	\date 2026-07-06
// */
// ****************************************************************************

using System;


namespace Flex.Smoothlake.FlexLib
{
    /// <summary>
    /// Severity of an operator alert ordered most to least urgent.
    /// </summary>
    /// <remarks>
    /// This is intentionally separate from <see cref="Radio.MessageSeverity"/>,
    /// which models messages pushed by the radio.
    /// </remarks>
    public enum AlertSeverity
    {
        Failure = 0,
        Warning = 1,
        Info    = 2,
    }

    /// <summary>
    /// An immutable definition of a single operator-facing alert: what it says and
    /// how it behaves, independent of any UI framework. Clients wrap this in their
    /// own view-model / presentation layer.
    /// </summary>
    /// <remarks>
    /// An alert is treated equal to another alert if and only if both alerts share the same key.
    /// This is to say separate alerts should never be defined with the same key.
    /// </remarks>
    public record Alert(
        string        Key,
        AlertSeverity Severity,
        string        Title,
        string        Description   = null,
        bool          IsDismissable = true)
   {
        public virtual bool Equals(Alert? other) =>
            other is not null && Key == other.Key;

        public override int GetHashCode() =>
            Key?.GetHashCode() ?? 0;
   };

    /// <summary>
    /// Canonical catalog of the operator alerts that clients generate. Centralizing
    /// the text and severity here keeps the language consistent across clients.
    /// </summary>
    public static class AlertCatalog
    {
        public const string LinkDropNotConfirmedKey = "drop-link-unconfirmed";
        public const string LinkedInAmdKey = "ale-linked-amd";
        public const string SelectedStationDroppedKey = "selected-station-dropped";
        public const string AutoSoundNotConfirmedKey = "auto-sound-unconfirmed";
        public const string ManualLinkDiscardedKey = "manual-link-discarded";
        public const string InvalidManualAddressKey = "invalid-manual-address";
        public const string SliceModeRefusedKey = "slice-mode-refused";
        public const string MicrophoneDeviceLostKey = "microphone-device-lost";
        public const string TransmitAudioFailureKey = "transmit-audio-failure";

        /// <summary>
        /// The radio never acknowledged an ALE link-drop request. Raised as a
        /// non-dismissable failure so the operator is prompted to retry the unlink.
        /// </summary>
        public static Alert LinkDropNotConfirmed() =>
            new Alert(
                LinkDropNotConfirmedKey,
                AlertSeverity.Failure,
                "Link drop not confirmed",
                "The radio did not acknowledge the drop. Try unlinking again.",
                IsDismissable: false);

        /// <summary>
        /// The radio refused a slice mode change, so the client rolled the mode back to what the
        /// radio is actually running. Raised as a dismissable warning naming the refused mode.
        /// </summary>
        public static Alert SliceModeRefused(string mode = null) =>
            new Alert(
                SliceModeRefusedKey,
                AlertSeverity.Warning,
                "Mode change refused",
                string.IsNullOrEmpty(mode)
                    ? "The radio would not accept the mode. It was left unchanged."
                    : $"The radio would not accept {mode}. The mode was left unchanged.");

        /// <summary>
        /// The radio never published a config update confirming an auto-sound change. Raised as a
        /// dismissable warning; the client resets the panel to the radio's last-known settings.
        /// </summary>
        public static Alert AutoSoundNotConfirmed() =>
            new Alert(
                AutoSoundNotConfirmedKey,
                AlertSeverity.Warning,
                "Auto-sound configuration not confirmed",
                "The radio did not confirm the automatic sounding change. Try configuring again");

        /// <summary>
        /// The operator is linked while AMD is available. When known,
        /// linkedStation is surfaced in the detail line; pass null or empty to omit it.
        /// </summary>
        public static Alert LinkedInAmd(string linkedStation = null) =>
            new Alert(
                LinkedInAmdKey,
                AlertSeverity.Info,
                "Linked in AMD mode",
                string.IsNullOrEmpty(linkedStation) ? null : $"Linked to {linkedStation}.");

        /// <summary>
        /// A manual/wildcard call attempt ended without linking, so its ad-hoc destination entry was
        /// removed. Informational and dismissable; when known, the discarded address is surfaced in
        /// the detail line.
        /// </summary>
        public static Alert ManualLinkDiscarded(string address = null) =>
            new Alert(
                ManualLinkDiscardedKey,
                AlertSeverity.Info,
                "Manual call not established",
                string.IsNullOrEmpty(address)
                    ? "The manual call did not link. The entry was removed."
                    : $"The call to {address} did not link. The manual entry was removed.",
                IsDismissable: true);

        /// <summary>
        /// A manually-typed destination failed generation-specific address validation (2G's
        /// ASCII-38 format or 3G's numeric OTA range) and was rejected before becoming an ad-hoc
        /// entry or link attempt. When known, the rejected input is surfaced in the detail line.
        /// </summary>
        public static Alert InvalidManualAddress(string address = null) =>
            new Alert(
                InvalidManualAddressKey,
                AlertSeverity.Warning,
                "Invalid station address",
                string.IsNullOrEmpty(address)
                    ? "The entered address is not valid."
                    : $"\"{address}\" is not a valid station address.",
                IsDismissable: true);

        /// <summary>
        /// The operator selected a station that has become unavailable to the radio before the call attempt.
        /// </summary>
        public static Alert SelectedStationDropped() =>
            new Alert(
                SelectedStationDroppedKey,
                AlertSeverity.Info,
                "Selected station(s) unavailable",
                "Selected station(s) dropped before call attempt. Dropped stations were removed from selection.",
                IsDismissable:true);

        /// <summary>
        /// The audio input device in use for TX mic capture disconnected while transmitting.
        /// The client stops keying immediately; dismissable since the underlying event is instantaneous.
        /// </summary>
        public static Alert MicrophoneDeviceLost() =>
            new Alert(
                MicrophoneDeviceLostKey,
                AlertSeverity.Failure,
                "Audio input device lost",
                "The audio input device in use was unexpectedly disconnected.",
                IsDismissable: true);

        /// <summary>
        /// An unexpected error in the TX mic-audio pipeline forced the client to stop transmitting.
        /// Raised as a dismissable failure; the pipeline has already been torn down by the time this shows.
        /// </summary>
        public static Alert TransmitAudioFailure() =>
            new Alert(
                TransmitAudioFailureKey,
                AlertSeverity.Failure,
                "Transmit audio stopped unexpectedly",
                "An error interrupted microphone transmission. Transmission was stopped.",
                IsDismissable: true);
    }
}
