using System;
using System.Linq;
using Radios;
using Radios.Speech;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// Sprint 49 Track E, E6: per-mode memory replaces the "Voice Modes Only"
/// gate. Windowless.
/// </summary>
public sealed class NoiseModeMemoryTests
{
    public NoiseModeMemoryTests() => NoiseReductionPerChannelTests.AssertWindowless();

    [Theory]
    [InlineData("USB", NoiseModeGroup.Voice)]
    [InlineData("LSB", NoiseModeGroup.Voice)]
    [InlineData("AM", NoiseModeGroup.Voice)]
    [InlineData("FM", NoiseModeGroup.Voice)]
    [InlineData("CW", NoiseModeGroup.Cw)]
    [InlineData("CWL", NoiseModeGroup.Cw)]
    [InlineData("DIGU", NoiseModeGroup.Digital)]
    [InlineData("DIGL", NoiseModeGroup.Digital)]
    [InlineData("FDM", NoiseModeGroup.Digital)]
    [InlineData("RTTY", NoiseModeGroup.Digital)]
    [InlineData("", NoiseModeGroup.Voice)]
    public void Modes_fall_into_three_groups(string mode, NoiseModeGroup group) =>
        Assert.Equal(group, NoiseModeRules.GroupOf(mode));

    // ── Premium CW (question 11; question 4 ruled 21:10: unmeasured is Premium) ──

    [Theory]
    [InlineData(null, "premium_cw", false)]
    [InlineData(4.9, "premium_cw", true)]
    [InlineData(5.0, "standard_cw", true)]
    [InlineData(12.0, "standard_cw", true)]
    [InlineData(double.NaN, "premium_cw", false)]
    public void Premium_CW_is_chosen_when_measured_under_five_milliseconds_and_while_unmeasured(double? cost, string model, bool measured)
    {
        var (chosen, wasMeasured, _) = NoiseModeRules.ChooseCwModel(new NoiseFixture.CwCost { PremiumCw99thPercentileMs = cost });
        Assert.Equal(model, chosen);
        Assert.Equal(measured, wasMeasured);
        Assert.Equal("premium_cw", NoiseModeRules.UnmeasuredCwModel);
    }

    // ── Starting points ──

    [Fact]
    public void Turning_the_neural_slot_on_the_first_time_in_voice_starts_NNR()
    {
        using var f = new NoiseFixture();
        f.Noise.Attach("USB");
        f.Noise.SetSlotOn(DenoiseFamily.Neural, true, "home");
        // Ruled 2026-12-28 (#1604): NNR, as it stands in the slot (standard, 25 decibels), in place of DeepFilterNet3.
        Assert.True(f.Noise.IsOn("nnr"));
        Assert.Equal("standard", f.Pipeline.NeuralSlot.GetSetting("nnr", "model").Choice);
        Assert.Equal(-25, f.Pipeline.NeuralSlot.GetSetting("nnr", "mask_floor_db").Number);
        Assert.Contains("first time in a voice mode; NNR is on with the depth at 25 decibels.", f.Spoken.Last);
        // What is heard while the helper starts is said, so the change to NNR is no surprise.
        Assert.EndsWith(Lexicon.Get("audio.noise_surface.start_voice_until_ready", ("other", "RNNoise"), ("engine", "NNR")), f.Spoken.Last);
        Assert.Equal(SpeechSubject.NoiseModeStart, f.Spoken.Said[^1].Subject);
        Assert.True(f.Config.NoiseModeMemory.Voice.Known);
        // The second time it is the operator's own choice.
        f.Noise.SetSlotOn(DenoiseFamily.Neural, false, "home");
        f.Noise.Toggle("rnnoise", "home");
        f.Noise.SetSlotOn(DenoiseFamily.Neural, false, "home");
        f.Noise.SetSlotOn(DenoiseFamily.Neural, true, "home");
        Assert.True(f.Noise.IsOn("rnnoise"));
    }

    [Fact]
    public void Where_NNRs_helper_cannot_run_voice_starts_DeepFilterNet3_and_says_why()
    {
        using var f = new NoiseFixture();
        f.Unavailable["nnr"] = Unavailability.HelperMissing;
        f.Noise.Attach("USB");
        f.Noise.SetSlotOn(DenoiseFamily.Neural, true, "home");
        Assert.True(f.Noise.IsOn("deepfilternet3"));
        Assert.Contains("DeepFilterNet3 is on with the limit at 9 decibels, because NNR cannot run here.", f.Spoken.Last);
        // The operator chose nothing, so nothing is said about a choice.
        Assert.DoesNotContain(f.Spoken.Said, s => s.Text.Contains(Lexicon.Get("audio.noise_surface.choice_kept")));
        Assert.Equal("deepfilternet3", f.Config.NoiseModeMemory.Voice.Neural.EngineId);
    }

    /// <summary>
    /// The helper's file is there, so the probe says NNR can run, and then it does
    /// not start (blocked, or it keeps failing). The operator did not choose NNR:
    /// the next engine takes over and that is said, in place of unprocessed audio.
    /// </summary>
    [Theory]
    [InlineData(true, "deepfilternet3", "DeepFilterNet3")]
    [InlineData(false, "rnnoise", "RNNoise")]
    public void A_voice_starting_point_whose_helper_does_not_start_falls_back_and_says_so(bool dfnRuns, string id, string name)
    {
        using var f = new NoiseFixture();
        f.Noise.Attach("CW");
        f.Noise.Toggle("rnnoise", "test");
        f.Radio.Mode = "USB"; f.Noise.OnModeChanged("USB");
        Assert.True(f.Noise.IsOn("nnr"));
        if (!dfnRuns) f.Unavailable["deepfilternet3"] = Unavailability.LibraryMissing;
        f.Spoken.Clear();
        f.Noise.OnSelectionResult(StartFailed);
        Assert.True(f.Noise.IsOn(id));
        Assert.Equal(id, f.Config.NoiseModeMemory.Voice.Neural.EngineId);
        Assert.Equal(Lexicon.Get("audio.noise_surface.start_voice_fell_back", ("engine", "NNR"), ("other", name)), Assert.Single(f.Spoken.Said).Text);
        Assert.Contains(0, f.Spoken.SaidAfter);
        Assert.Contains(f.Spoken.Retired, r => r.Subject == SpeechSubject.NoiseModeStart);   // "NNR is on" is untrue now
    }

    /// <summary>Once NNR has run, or the operator has chosen it, a stop is said as any chosen engine's is, and the choice stays.</summary>
    [Theory]
    [InlineData("it had run")]
    [InlineData("the operator chose it")]
    public void NNR_stopping_later_or_when_the_operator_chose_it_keeps_the_choice(string how)
    {
        using var f = new NoiseFixture();
        f.Noise.Attach("USB");
        f.Noise.SetSlotOn(DenoiseFamily.Neural, true, "home");
        if (how == "it had run") f.Noise.OnSelectionResult(new DenoiseSelectionResult(DenoiseDirection.Receive, DenoiseFamily.Neural, "nnr", true));
        else { f.Noise.Toggle("rnnoise", "test"); f.Noise.Toggle("nnr", "test"); }
        f.Spoken.Clear();
        f.Noise.OnSelectionResult(StartFailed);
        Assert.True(f.Noise.IsOn("nnr"));
        Assert.Equal(Lexicon.Get("audio.noise_surface.start_failed"), Assert.Single(f.Spoken.Said).Text);
    }

    private static DenoiseSelectionResult StartFailed =>
        new(DenoiseDirection.Receive, DenoiseFamily.Neural, "nnr", false, "the helper did not start") { SlotStopped = true };

    /// <summary>Leaving CW, NNR has its voice model back before it is put in the slot, and that is not said a second time.</summary>
    [Fact]
    public void Coming_from_CW_to_an_unused_voice_mode_starts_NNR_on_the_voice_model_it_had()
    {
        using var f = new NoiseFixture();
        f.Pipeline.NeuralSlot.TrySetSetting("nnr", "model", new(0, "premium"));
        f.Noise.Attach("CW");
        f.Noise.Toggle("nnr", "test");
        Assert.Equal("premium_cw", f.Pipeline.NeuralSlot.GetSetting("nnr", "model").Choice);
        f.Spoken.Clear();
        f.Radio.Mode = "USB"; f.Noise.OnModeChanged("USB");
        Assert.True(f.Noise.IsOn("nnr"));
        Assert.Equal("premium", f.Pipeline.NeuralSlot.GetSetting("nnr", "model").Choice);
        string said = Assert.Single(f.Spoken.Said).Text;
        Assert.Contains("NNR is on with the depth at", said);
        Assert.DoesNotContain(Lexicon.Get("audio.noise_surface.voice_model_back", ("model", Lexicon.Get("audio.denoise.nnr.model.premium"))), said);
    }

    [Fact]
    public void Where_neither_NNR_nor_DeepFilterNet3_can_run_voice_starts_RNNoise()
    {
        using var f = new NoiseFixture();
        f.Unavailable["nnr"] = Unavailability.HelperMissing;
        f.Unavailable["deepfilternet3"] = Unavailability.ModelMissing;
        f.Noise.Attach("LSB");
        f.Noise.SetSlotOn(DenoiseFamily.Neural, true, "home");
        Assert.True(f.Noise.IsOn("rnnoise"));
        Assert.Contains("RNNoise is on, because NNR and DeepFilterNet3 cannot run here.", f.Spoken.Last);
    }

    [Fact]
    public void The_first_time_in_CW_starts_NNR_on_Premium_CW_while_unmeasured_and_turns_spectral_off()
    {
        using var f = new NoiseFixture();
        f.Noise.Attach("USB");
        f.Noise.Toggle("rnnoise", "test");
        f.Noise.Toggle("nr2", "test");
        f.Spoken.Clear();
        f.Radio.Mode = "CW";
        f.Noise.OnModeChanged("CW");
        Assert.True(f.Noise.IsOn("nnr"));
        Assert.Equal("premium_cw", f.Pipeline.NeuralSlot.GetSetting("nnr", "model").Choice);
        Assert.False(f.Pipeline.SpectralSlot.Enabled);
        Assert.Contains(f.Spoken.Said, s => s.Text.StartsWith("First time in CW: NNR Premium CW is on. This computer's speed has not been measured yet."));
        Assert.True(f.Config.NoiseModeMemory.Cw.Known);
    }

    [Fact]
    public void A_measured_slow_computer_starts_CW_on_Standard_CW_and_says_why()
    {
        using var f = new NoiseFixture();
        f.Cost.PremiumCw99thPercentileMs = 8;
        f.Noise.Attach("USB");
        f.Noise.Toggle("rnnoise", "test");
        f.Noise.OnModeChanged("CW");
        Assert.Equal("standard_cw", f.Pipeline.NeuralSlot.GetSetting("nnr", "model").Choice);
        Assert.Contains(f.Spoken.Said, s => s.Text.Contains("measured too slow for Premium CW"));
    }

    /// <summary>
    /// #1603, heard on the 8600: the app put NNR in for CW, its helper was missing,
    /// and the sentence ended "Your choice is saved" though the operator had made
    /// none. It says what CW is left with. The operator's own press still hears it.
    /// </summary>
    [Fact]
    public void Going_to_CW_with_the_helper_missing_says_CW_has_none_and_claims_no_choice()
    {
        string none = Lexicon.Get("audio.noise_surface.start_cw_none", ("engine", "NNR")), kept = Lexicon.Get("audio.noise_surface.choice_kept");
        using var f = new NoiseFixture();
        f.Unavailable["nnr"] = Unavailability.HelperMissing;
        f.Noise.Attach("USB");
        f.Noise.Toggle("rnnoise", "test");
        f.Spoken.Clear();
        f.Radio.Mode = "CW"; f.Noise.OnModeChanged("CW");
        string said = Assert.Single(f.Spoken.Said).Text;
        Assert.Contains(Lexicon.Get("audio.noise_surface.unavailable.helpermissing", ("engine", "NNR")), said);
        Assert.Contains(Lexicon.Get("audio.noise_surface.replaced_clause", ("other", "RNNoise")), said);
        Assert.EndsWith(none, said);
        Assert.DoesNotContain(kept, said);

        f.Noise.SetOn("nnr", false, "test");
        f.Noise.SetOn("nnr", true, "test");
        Assert.Contains(kept, f.Spoken.Last);
        Assert.DoesNotContain(none, f.Spoken.Last);
    }

    /// <summary>Home's On in an unused CW with the spectral engine running: CW does have noise reduction, so nothing says it has none.</summary>
    [Fact]
    public void Turning_the_neural_slot_on_in_CW_beside_a_spectral_engine_does_not_say_CW_has_none()
    {
        using var f = new NoiseFixture();
        f.Unavailable["nnr"] = Unavailability.HelperMissing;
        f.Noise.Attach("CW");
        f.Pipeline.SpectralSlot.Enabled = true;
        f.Noise.SetSlotOn(DenoiseFamily.Neural, true, "home");
        Assert.True(f.Pipeline.SpectralSlot.Enabled);
        Assert.Equal(Lexicon.Get("audio.noise_surface.unavailable.helpermissing", ("engine", "NNR")), f.Spoken.Last);
    }

    [Fact]
    public void The_first_time_in_digital_turns_the_computers_engines_off_and_says_so()
    {
        using var f = new NoiseFixture();
        f.Noise.Attach("USB");
        f.Noise.Toggle("rnnoise", "test");
        f.Noise.Toggle("nr4", "test");
        f.Noise.OnModeChanged("DIGU");
        Assert.False(f.Pipeline.NeuralSlot.Enabled);
        Assert.False(f.Pipeline.SpectralSlot.Enabled);
        Assert.StartsWith("First time in a digital mode", f.Spoken.Last);
        // And anything the operator turns on in digital is allowed.
        f.Noise.Toggle("rnnoise", "test");
        Assert.True(f.Noise.IsOn("rnnoise"));
    }

    [Fact]
    public void Entering_a_group_with_nothing_on_applies_nothing_and_says_nothing()
    {
        using var f = new NoiseFixture();
        f.Noise.Attach("USB");
        f.Spoken.Clear();
        f.Noise.OnModeChanged("CW");
        Assert.Empty(f.Spoken.Said);
        Assert.False(f.Config.NoiseModeMemory.Cw.Known);
    }

    // ── Restore on return ──

    [Fact]
    public void Each_group_remembers_what_was_last_used_in_it_and_says_only_what_changed()
    {
        using var f = new NoiseFixture();
        f.Noise.Attach("USB");
        f.Noise.Toggle("rnnoise", "test");           // voice: RNNoise
        f.Noise.OnModeChanged("CW");                 // CW: starting point, NNR
        f.Noise.Toggle("nr4", "test");               // CW: NR4 too
        f.Spoken.Clear();
        f.Noise.OnModeChanged("USB");
        Assert.True(f.Noise.IsOn("rnnoise"));
        Assert.False(f.Pipeline.SpectralSlot.Enabled);
        // RNNoise replaces NNR in the neural slot: since repair round 1 of the Track E
        // follow-up the engine it pushes out is named too (#1018 item 2).
        Assert.Equal("Back in a voice mode: NR4 off, NNR off, RNNoise on.", f.Spoken.Last);
        f.Noise.OnModeChanged("CW");
        Assert.True(f.Noise.IsOn("nnr"));
        Assert.True(f.Noise.IsOn("nr4"));
        // A change within the same group says nothing.
        f.Spoken.Clear();
        f.Noise.OnModeChanged("CWL");
        Assert.Empty(f.Spoken.Said);
    }

    // ── NNR's CW models, NR2's tracking ──

    [Fact]
    public void Entering_CW_with_a_voice_NNR_model_swaps_to_a_CW_model_and_leaving_gives_the_voice_model_back()
    {
        using var f = new NoiseFixture();
        f.Noise.Attach("USB");
        f.Pipeline.NeuralSlot.TrySetSetting("nnr", "model", new(0, "premium"));
        f.Noise.Toggle("nnr", "test");
        f.Noise.OnModeChanged("CW");          // the first time: CW's starting point, on a CW model
        Assert.Equal("premium_cw", f.Pipeline.NeuralSlot.GetSetting("nnr", "model").Choice);
        f.Noise.OnModeChanged("USB");         // the voice model comes back
        Assert.Equal("premium", f.Pipeline.NeuralSlot.GetSetting("nnr", "model").Choice);
        f.Spoken.Clear();
        f.Noise.OnModeChanged("CW");          // remembered now: the swap is said on its own
        Assert.Equal("premium_cw", f.Pipeline.NeuralSlot.GetSetting("nnr", "model").Choice);
        Assert.Contains(f.Spoken.Said, s => s.Text == "NNR switched to Premium CW for CW; the voice model comes back when you leave CW.");
        // In CW the model lever offers only the CW models.
        var model = f.Noise.Levers("nnr", false).Single(l => l.Key == "model");
        Assert.Equal(new[] { "standard_cw", "premium_cw" }, f.Noise.OptionsFor(model).Select(o => o.Name));
        f.Noise.OnModeChanged("USB");
        Assert.Equal("premium", f.Pipeline.NeuralSlot.GetSetting("nnr", "model").Choice);
        Assert.Equal(4, f.Noise.OptionsFor(model).Count);
    }

    [Fact]
    public void NR2_tracks_Steady_in_CW_and_the_operators_own_choice_sticks_per_side()
    {
        using var f = new NoiseFixture();
        f.Noise.Attach("USB");
        Assert.Equal("osms", f.Pipeline.SpectralSlot.GetSetting("nr2", "noise_estimator").Choice);
        f.Noise.OnModeChanged("CW");
        Assert.Equal("nstat", f.Pipeline.SpectralSlot.GetSetting("nr2", "noise_estimator").Choice);
        var tracking = f.Noise.Levers("nr2", true).Single(l => l.Key == "noise_estimator");
        f.Noise.Set(tracking, null, "mmse", "test");
        f.Noise.OnModeChanged("USB");
        Assert.Equal("osms", f.Pipeline.SpectralSlot.GetSetting("nr2", "noise_estimator").Choice);
        f.Noise.OnModeChanged("CW");
        Assert.Equal("mmse", f.Pipeline.SpectralSlot.GetSetting("nr2", "noise_estimator").Choice);
        // Return to defaults in CW goes to Steady.
        f.Noise.ReturnToDefaults("nr2", "test");
        Assert.Equal("nstat", f.Pipeline.SpectralSlot.GetSetting("nr2", "noise_estimator").Choice);
    }

    // ── The upgrade path (question 6, ruled 21:18) ──

    [Fact]
    public void An_operator_upgrading_from_a_version_1_receive_config_gets_each_groups_starting_point_once()
    {
        using var f = new NoiseFixture();
        var old = new AudioOutputConfig
        {
            ReceiveDenoiseVersion = 1,
            ReceiveVoiceModesOnly = true,
            ReceiveNeural = new ReceiveDenoiseSlotConfig { Enabled = true, EngineId = "rnnoise" },
        };
        ReceiveDenoiseConfig.Map(old, f.Pipeline, save: false);
        f.Config.ReceiveNeural = old.ReceiveNeural;
        Assert.True(f.Noise.IsOn("rnnoise"));
        Assert.False(f.Config.NoiseModeMemory.Cw.Known);
        f.Radio.Mode = "CW";
        f.Noise.Attach("CW");
        Assert.True(f.Noise.IsOn("nnr"));
        Assert.True(f.Config.NoiseModeMemory.Cw.Known);
        Assert.Contains(f.Spoken.Said, s => s.Text.StartsWith("First time in CW"));
        // Nobody hears RNNoise in CW after an upgrade; digital switches the engines off.
        f.Noise.OnModeChanged("DIGU");
        Assert.False(f.Pipeline.NeuralSlot.Enabled);
    }

    [Theory]
    [InlineData("USB")]
    [InlineData("CW")]
    [InlineData("DIGU")]
    [InlineData("RTTY")]
    public void No_mode_holds_a_computer_engine_back(string mode)
    {
        // Replaces the retired gate's test: RNNoise (the fake halves the
        // audio) and NR4 both process in every mode, even from a config that
        // had "Voice Modes Only" on.
        using var f = new NoiseFixture();
        ReceiveDenoiseConfig.Map(new AudioOutputConfig { ReceiveDenoiseVersion = 1, ReceiveVoiceModesOnly = true,
            ReceiveNeural = new ReceiveDenoiseSlotConfig { Enabled = true, EngineId = "rnnoise" },
            ReceiveSpectral = new ReceiveDenoiseSlotConfig { Enabled = true, EngineId = "nr4" } }, f.Pipeline, save: false);
        f.Pipeline.SetCurrentMode(mode);
        f.Pipeline.NeuralSlot.SetStrength("rnnoise", 1);
        f.Settle();
        var audio = Enumerable.Repeat(0.4f, 960).ToArray();
        f.Pipeline.Process(audio);
        Assert.All(audio, v => Assert.Equal(0.1f, v, 4)); // 0.4 halved twice
    }
}
