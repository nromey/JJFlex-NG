using System.Collections.Generic;
using System.Linq;
using Radios;

namespace JJFlexWpf
{
    public sealed class ReceiveDenoiseSlotConfig
    {
        public bool Enabled { get; set; }
        // Empty until this slot has actually been turned on. Track E uses
        // this distinction for the first-use default.
        public string EngineId { get; set; } = "";
        public List<DenoiseEngineSettings> Engines { get; set; } = new();
    }

    public static class ReceiveDenoiseConfig
    {
        /// <summary>
        /// The receive chains set from settings that stood in for a file that could not be read. What they hold
        /// is the defaults and whatever was changed since, so it may not be saved over the operator's own setup,
        /// not even through settings that were loaded from the file later in the same session (#1583).
        /// </summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RxAudioPipeline, object> SetWithoutTheFile = new();

        private static readonly ChoiceNotSavedNotice NotSaved = new();

        /// <summary>
        /// The receive choices into <paramref name="config"/>, to be saved with it. That they may not be is said by a
        /// notice of its own: the save of that config lands all the same, and so does the next one of any other
        /// choice, and neither carried this one (#1599).
        /// </summary>
        internal static void TakeForSaving(AudioOutputConfig config, RxAudioPipeline pipeline) => NotSaved.Note(Map(config, pipeline, save: true));

        /// <summary>The single receive mapping, used by both UI call sites and offline tests.</summary>
        /// <returns>False when nothing was taken for saving, because the chain was not set from the operator's file.</returns>
        public static bool Map(AudioOutputConfig config, RxAudioPipeline pipeline, bool save)
        {
            if (save)
            {
                if (!config.StandsInForSavedFile && SetWithoutTheFile.TryGetValue(pipeline, out _))
                {
                    System.Diagnostics.Trace.WriteLine("ReceiveDenoiseConfig: not taken for saving; this receive chain was set while the settings file could not be read");
                    return false;
                }
                config.ReceiveDenoiseVersion = 1;
                config.ReceiveNeural = Export(pipeline.NeuralSlot);
                config.ReceiveSpectral = Export(pipeline.SpectralSlot);
                // Sprint 49 Track I: the receive equaliser, app-wide beside them.
                config.ReceiveEq = pipeline.EqualizerSetup;
                // Dual-write the legacy fields for builds that know only these.
                config.RNNoiseEnabled = pipeline.RnnEnabled;
                config.RNNoiseStrength = pipeline.RnnStrength;
                config.SpectralSubEnabled = pipeline.SpectralEnabled;
                config.SpectralSubStrength = pipeline.SpectralStrength;
                config.SpectralSubFloor = pipeline.SpectralFloor;
                // ReceiveVoiceModesOnly and RNNoiseAutoDisableNonVoice are no
                // longer written: the switch is retired (Sprint 49 Track E), and
                // leaving the loaded values as they are means an older build
                // reading this file behaves exactly as it did before.
                return true;
            }
            SetWithoutTheFile.Remove(pipeline);
            if (config.StandsInForSavedFile) SetWithoutTheFile.Add(pipeline, new object());
            // The cross-fade switch (#873; Settings, Advanced) is app-wide.
            PcDenoiseSlot.CrossFadeEnabled = config.NoiseCrossFade;
            // So are the Mute switch and the helper's receive queue depths (Sprint 49 Track P).
            PcDenoiseSlot.SwitchMuteEnabled = config.NoiseSwitchMute;
            WdspPipelineDepth.SetReceiveDepths(config.HelperQueueDepthStandard, config.HelperQueueDepthPremium);
            if (config.ReceiveDenoiseVersion >= 1)
            {
                Restore(pipeline, pipeline.NeuralSlot, config.ReceiveNeural);
                Restore(pipeline, pipeline.SpectralSlot, config.ReceiveSpectral);
                // ReceiveVoiceModesOnly is read nowhere: per-mode memory has
                // replaced the gate it controlled (ruled 2026-11-07, question 4).
            }
            else
            {
                pipeline.RnnStrength = config.RNNoiseStrength;
                pipeline.SpectralStrength = config.SpectralSubStrength;
                pipeline.SpectralFloor = config.SpectralSubFloor;
                pipeline.RnnEnabled = config.RNNoiseEnabled;
                pipeline.SpectralEnabled = config.SpectralSubEnabled;
            }
            // Sprint 49 Track I: the receive equaliser; nothing saved is off.
            pipeline.SetEqualizer(config.ReceiveEq ?? new ParametricEqSetup());
            // Each slot's first shared-delay plan, from the favourites and the
            // expected figures; the noise controller refines it with measured
            // ones as engines run (#873, Sprint 49 Track P).
            ReceiveSharedDelay.PublishExpected(pipeline, config.NoiseFavourites);
            return true;
        }
        private static ReceiveDenoiseSlotConfig Export(PcDenoiseSlot slot) => new() {
            Enabled = slot.Enabled, EngineId = slot.HasBeenEnabled ? slot.ChosenEngineId : "",
            Engines = slot.ExportSettings().ToList()
        };
        private static void Restore(RxAudioPipeline pipeline, PcDenoiseSlot slot, ReceiveDenoiseSlotConfig? config)
        {
            if (config == null) return;
            slot.RestoreSettings(config.Engines);
            if (!string.IsNullOrEmpty(config.EngineId))
            {
                // Remembered intent remains even if its factory cannot start.
                if (slot.Select(config.EngineId, out _)) slot.RememberUse();
            }
            slot.Enabled = config.Enabled;
        }
    }
}
