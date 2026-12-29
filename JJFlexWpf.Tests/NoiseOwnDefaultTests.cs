using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1608: the operator's own default for a noise setting. Ctrl+Backspace saves
/// the level in force, Backspace goes to it, Shift+Backspace goes to the
/// built-in one, and every answer says which it was. Windowless: the noise
/// layer's keys over <see cref="NoiseFixture"/>'s fakes. In the transmit
/// conditioning statics collection for the de-esser, compressor and limiter.
/// </summary>
[Collection("Transmit conditioning statics")]
public sealed class NoiseOwnDefaultTests
{
    private const Keys Save = Keys.Back | Keys.Control, BuiltIn = Keys.Back | Keys.Shift;

    public NoiseOwnDefaultTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Lexicon.Load(Lexicon.Partitions);
    }

    private static string Own => Lexicon.Get("audio.noise_surface.default_own");
    private static string TheBuiltIn => Lexicon.Get("audio.noise_surface.default_built_in");

    private static void SaidWith(NoiseFixture f, string which)
    {
        Assert.EndsWith(which, f.Spoken.Last);
        Assert.True(f.Spoken.Last.Length > which.Length, "the level itself was not said");
    }

    private static (NoiseFixture F, NoiseLayerKeys Keys) On(Keys engine, bool transmit = false)
    {
        var f = new NoiseFixture();
        var keys = new NoiseLayerKeys(f.Noise);
        if (transmit) Assert.True(keys.Handle(NoiseLayerKeys.DirectionKey));
        Assert.True(keys.Handle(engine));
        f.Settle();
        f.Spoken.Clear();
        f.Radio.Writes.Clear();
        return (f, keys);
    }

    private static NoiseLever Lever(NoiseFixture f) => f.Noise.CurrentLever!;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Backspace_goes_to_the_operators_own_default_and_Shift_with_it_to_the_built_in_one(bool transmit)
    {
        var (f, keys) = On(Keys.R | Keys.Control, transmit);
        using (f)
        {
            double? builtIn = f.Noise.NumberOf(Lever(f));
            Assert.True(keys.Handle(Keys.Back));
            Assert.Equal(builtIn, f.Noise.NumberOf(Lever(f)));
            SaidWith(f, TheBuiltIn);                       // none of his own saved

            keys.Handle(Keys.Up); keys.Handle(Keys.Up);
            double? his = f.Noise.NumberOf(Lever(f));
            Assert.NotEqual(builtIn, his);
            Assert.True(keys.Handle(Save));
            Assert.Equal(his, f.Noise.NumberOf(Lever(f)));  // saving moves nothing
            Assert.Contains(f.Noise.ValueText(Lever(f)), f.Spoken.Last);

            keys.Handle(Keys.Up);
            Assert.True(keys.Handle(Keys.Back));
            Assert.Equal(his, f.Noise.NumberOf(Lever(f)));
            SaidWith(f, Own);

            Assert.True(keys.Handle(BuiltIn));
            Assert.Equal(builtIn, f.Noise.NumberOf(Lever(f)));
            SaidWith(f, TheBuiltIn);
            keys.Handle(Keys.Back);                        // and his is still saved
            Assert.Equal(his, f.Noise.NumberOf(Lever(f)));
        }
    }

    [Fact]
    public void The_same_key_on_a_level_that_is_already_the_default_clears_it()
    {
        var (f, keys) = On(Keys.R | Keys.Control);
        using (f)
        {
            double? builtIn = f.Noise.NumberOf(Lever(f));
            keys.Handle(Keys.Up);
            keys.Handle(Save);
            string saved = f.Spoken.Last;
            Assert.Single(f.Config.NoiseOwnDefaults);
            keys.Handle(Keys.Up);
            keys.Handle(Save);                             // another level: saved in its place
            Assert.Single(f.Config.NoiseOwnDefaults);
            Assert.True(keys.Handle(Save));                // the same level: cleared
            Assert.Empty(f.Config.NoiseOwnDefaults);
            Assert.NotEqual(saved, f.Spoken.Last);
            keys.Handle(Keys.Back);
            Assert.Equal(builtIn, f.Noise.NumberOf(Lever(f)));
            SaidWith(f, TheBuiltIn);
        }
    }

    [Fact]
    public void A_radio_engine_has_only_the_operators_own_default()
    {
        var (f, keys) = On(Keys.N);
        using (f)
        {
            f.Radio.LevelAnswerMs = 120;
            f.Radio.Levels["radio_nr"] = 40;
            string label = f.Catalog.Find("radio_nr")!.LabelKey;
            string none = Lexicon.Get("audio.noise_surface.defaults_radio", ("engine", Lexicon.Get(label)));
            keys.Handle(Keys.Back);
            Assert.Equal(none, f.Spoken.Last);
            Assert.True(keys.Handle(Save));
            Assert.Empty(f.Radio.Writes);

            keys.Handle(Keys.Up);
            f.Clock.RunAll();
            f.Radio.Writes.Clear();
            keys.Handle(Keys.Back);
            Assert.Equal(new[] { "radio_nr.level=40" }, f.Radio.Writes);
            f.Clock.RunAll();                              // said once the radio has had time to refuse it
            SaidWith(f, Own);

            f.Radio.Writes.Clear();
            Assert.True(keys.Handle(BuiltIn));
            Assert.Equal(none, f.Spoken.Last);
            Assert.Empty(f.Radio.Writes);
            f.Clock.RunAll();
            f.Radio.Levels["radio_nr"] = 40;
            keys.Handle(Save);                             // and it can be cleared here too
            Assert.Empty(f.Config.NoiseOwnDefaults);
        }
    }

    [Fact]
    public void Receive_and_transmit_keep_their_own_and_no_other_setting_moves()
    {
        var (f, keys) = On(Keys.R | Keys.Control);
        using (f)
        {
            keys.Handle(Keys.Up);
            keys.Handle(Save);
            double? receive = f.Noise.NumberOf(Lever(f));
            keys.Handle(NoiseLayerKeys.DirectionKey);
            keys.Handle(Keys.R | Keys.Control);
            double? transmitBuiltIn = f.Noise.NumberOf(Lever(f));
            keys.Handle(Keys.Up);
            keys.Handle(Keys.Back);
            Assert.Equal(DenoiseDirection.Transmit, Lever(f).Direction);
            Assert.Equal(transmitBuiltIn, f.Noise.NumberOf(Lever(f)));
            SaidWith(f, TheBuiltIn);
            Assert.Equal(receive, f.Noise.NumberOf(f.Noise.Levers("rnnoise", includeAdvanced: true).First(l => l.Key == NoiseController.FloorKey)));
        }
    }

    [Fact]
    public void Return_to_defaults_uses_the_built_in_ones_and_leaves_the_operators_own_saved()
    {
        var (f, keys) = On(Keys.R | Keys.Control);
        using (f)
        {
            double? builtIn = f.Noise.NumberOf(Lever(f));
            keys.Handle(Keys.Up);
            keys.Handle(Save);
            Assert.True(keys.Handle(NoiseLayerKeys.DefaultsKey));
            Assert.Equal(builtIn, f.Noise.NumberOf(Lever(f)));
            Assert.Single(f.Config.NoiseOwnDefaults);
        }
    }

    [Fact]
    public void In_CW_the_model_has_its_own_and_an_option_that_is_gone_is_no_default()
    {
        var (f, keys) = On(Keys.N | Keys.Control);
        using (f)
        {
            void ToTheModel() { while (Lever(f).Key != "model") keys.Handle(Keys.Tab); }
            ToTheModel();
            keys.Handle(Save);
            Assert.False(Assert.Single(f.Config.NoiseOwnDefaults).Cw);
            f.Radio.Mode = "CW";
            f.Noise.OnModeChanged("CW");
            ToTheModel();
            keys.Handle(Keys.Back);
            SaidWith(f, TheBuiltIn);
            keys.Handle(Save);
            Assert.Equal(2, f.Config.NoiseOwnDefaults.Count);
            keys.Handle(Keys.Back);
            SaidWith(f, Own);
            f.Config.NoiseOwnDefaults.Single(d => d.Cw).Choice = "no_such_model";
            keys.Handle(Keys.Back);
            SaidWith(f, TheBuiltIn);
        }
    }

    [Fact]
    public void Listen_to_what_was_removed_keeps_no_default()
    {
        var (f, keys) = On(Keys.R | Keys.Control);
        using (f)
        {
            while (Lever(f).Kind != NoiseLeverKind.ListenRemoved) keys.Handle(Keys.Tab);
            Assert.True(keys.Handle(Save));
            Assert.Empty(f.Config.NoiseOwnDefaults);
            Assert.NotEqual("", f.Spoken.Last);
        }
    }

    public enum Stage { OurEqualizer, DeEsser, Compressor, Limiter }

    [Theory]
    [InlineData(Stage.OurEqualizer)]
    [InlineData(Stage.DeEsser)]
    [InlineData(Stage.Compressor)]
    [InlineData(Stage.Limiter)]
    public void The_sound_stages_keep_them_too(Stage stage)
    {
        using var x = new TxGateOwnerTests.Context();
        TxAudioConditioning.ApplySetup(new TxNoiseSetup());
        using var f = new NoiseFixture();
        var keys = new NoiseLayerKeys(f.Noise);
        keys.Handle(NoiseLayerKeys.DirectionKey);
        keys.Handle(stage switch
        {
            Stage.OurEqualizer => NoiseLayerKeys.AddBandKey,
            Stage.DeEsser => NoiseLayerKeys.DeEsserKey,
            Stage.Compressor => NoiseLayerKeys.CompressorKey,
            _ => NoiseLayerKeys.LimiterKey,
        });
        keys.Handle(Keys.Tab);                             // a setting with a number
        keys.Handle(Keys.Back);
        string builtIn = f.Spoken.Last;
        SaidWith(f, TheBuiltIn);
        string Level() => f.Spoken.Last.Replace(Own, "").Replace(TheBuiltIn, "").TrimEnd(' ', '.');

        keys.Handle(Keys.Up); keys.Handle(Keys.Up);
        string his = Level();
        Assert.True(keys.Handle(Save));
        keys.Handle(Keys.Up);
        Assert.NotEqual(his, Level());
        Assert.True(keys.Handle(Keys.Back));
        Assert.Equal(his, Level());
        SaidWith(f, Own);
        Assert.True(keys.Handle(BuiltIn));
        Assert.Equal(builtIn, f.Spoken.Last);
        Assert.Single(f.Config.NoiseOwnDefaults);
    }

    /// <summary>
    /// While transmitting, behind another change held for the unkey: the setting still reads as it was, the
    /// operator heard the new value, and that is the one saved. After the unkey nothing is left to remember.
    /// </summary>
    [Theory]
    [InlineData("an engine's floor")]
    [InlineData("an engine's model")]
    [InlineData("our equaliser")]
    [InlineData("the de-esser")]
    [InlineData("the compressor")]
    [InlineData("the limiter")]
    public void A_value_that_waits_for_the_unkey_is_saved_as_it_was_heard(string kind)
    {
        using var x = new TxGateOwnerTests.Context();
        TxAudioConditioning.ApplySetup(new TxNoiseSetup());
        using var f = new NoiseFixture();
        bool engine = kind.StartsWith("an engine");
        var chain = engine ? f.Transmit : x.Chain;
        chain.KeySource = () => x.Keyed;
        var keys = new NoiseLayerKeys(f.Noise);
        keys.Handle(NoiseLayerKeys.DirectionKey);
        keys.Handle(kind switch
        {
            "our equaliser" => NoiseLayerKeys.AddBandKey,
            "the de-esser" => NoiseLayerKeys.DeEsserKey,
            "the compressor" => NoiseLayerKeys.CompressorKey,
            "the limiter" => NoiseLayerKeys.LimiterKey,
            _ => Keys.R | Keys.Control,
        });
        if (!engine) keys.Handle(Keys.Tab);
        else if (kind.EndsWith("model")) while (Lever(f).Key != "model") keys.Handle(Keys.Tab);
        keys.Handle(Keys.Back);

        x.Keyed = true;
        Assert.Equal(TxChangeTiming.AtUnkey, chain.RunOrDefer(() => { }).Timing);
        f.Spoken.Clear();
        keys.Handle(Keys.Up);
        string heard = f.Spoken.Last;
        Assert.True(keys.Handle(Save));
        var saved = Assert.Single(f.Config.NoiseOwnDefaults);
        (double, string?) was = (saved.Number, saved.Choice);

        x.Keyed = false;
        chain.ApplyDeferred();
        keys.Handle(Save);                                 // what is in force now is what was saved: the key clears it
        Assert.True(f.Config.NoiseOwnDefaults.Count == 0, $"{kind}: heard '{heard}', saved {was}");
    }

    [Fact]
    public void The_radios_equaliser_keeps_one_for_each_band_and_has_no_built_in_one()
    {
        using var f = new NoiseFixture();
        f.Radio.RadioEq[DenoiseDirection.Receive] = new FlexBase.TxEqSettings();
        var keys = new NoiseLayerKeys(f.Noise);
        keys.Handle(NoiseLayerKeys.RadioEqualizerKey);
        int Band(int i) => FlexBase.GetEqBand(f.Radio.RadioEq[DenoiseDirection.Receive], i);
        for (int i = 0; i < 3; i++) keys.Handle(Keys.Up);
        Assert.True(keys.Handle(Save));
        keys.Handle(Keys.Up);
        Assert.True(keys.Handle(BuiltIn));
        Assert.Equal(4, Band(0));                          // none known, nothing moved
        Assert.True(keys.Handle(Keys.Back));
        Assert.Equal(3, Band(0));
        SaidWith(f, Own);
        keys.Handle(NoiseLayerKeys.NextBandKey);
        keys.Handle(Keys.Up);
        keys.Handle(Keys.Back);
        Assert.Equal(1, Band(1));                          // the next band has none of its own
        Assert.Equal(Lexicon.Get("audio.noise_surface.defaults_radio", ("engine", NoiseController.RadioEqualizerBandName(1))), f.Spoken.Last);
    }

    [Fact]
    public void It_is_saved_for_every_radio_and_the_layers_Escape_leaves_it_saved()
    {
        string root = Path.Combine(Path.GetTempPath(), "jjflex-own-default-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var (f, keys) = On(Keys.R | Keys.Control);
            using (f)
            {
                f.Noise.KeepOwnDefault = change => AudioOutputConfig.UpdateSaved(root, change, f.Config);
                double? before = f.Noise.NumberOf(Lever(f));
                var snap = f.Noise.TakeSnapshot();
                keys.Handle(Keys.Up);
                double? his = f.Noise.NumberOf(Lever(f));
                keys.Handle(Save);
                f.Noise.RestoreSnapshot(snap, "noise layer escape");
                Assert.Equal(before, f.Noise.NumberOf(Lever(f)));
                Assert.Equal(his, Assert.Single(f.Config.NoiseOwnDefaults).Number);

                // Another radio's settings, at its connect.
                var other = AudioOutputConfig.Load(Path.Combine(root, "Radios"));
                other.NoiseOwnDefaults.Clear();
                other.TakeOperatorChoicesFrom(AudioOutputConfig.Load(root));
                var kept = Assert.Single(other.NoiseOwnDefaults);
                Assert.Equal((DenoiseDirection.Receive, "rnnoise", NoiseController.FloorKey, his), (kept.Direction, kept.Owner, kept.Setting, (double?)kept.Number));
            }
        }
        finally { try { Directory.Delete(root, recursive: true); } catch (IOException) { } }
    }
}
