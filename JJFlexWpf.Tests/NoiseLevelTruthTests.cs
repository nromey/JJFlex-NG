using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// #1553: what a radio level may say, how far it goes, and Backspace. A radio
/// that refuses a level sends the old one back, so the layer waits a moment
/// and then says what the radio holds; End asks for the most the radio takes;
/// Backspace returns one level to its default. Windowless: the noise layer's
/// keys and the controller over <see cref="NoiseFixture"/>'s fakes.
/// </summary>
/// <remarks>What this cannot see: how long a real radio takes to refuse, and whether the short wait is heard as a pause.</remarks>
public sealed class NoiseLevelTruthTests
{
    public NoiseLevelTruthTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Lexicon.Load(Lexicon.Partitions);
    }

    private static (NoiseFixture F, NoiseLayerKeys Keys) On(string engine, int level, int answerMs = 120)
    {
        var f = new NoiseFixture();
        f.Radio.LevelAnswerMs = answerMs;
        f.Radio.Levels[engine] = level;
        var keys = new NoiseLayerKeys(f.Noise);
        Assert.True(keys.Handle(NoiseLayerKeys.EngineKeys.Single(k => k.Value == engine).Key));
        Assert.Equal(engine, f.Noise.CurrentInLayer);
        f.Clock.RunAll();
        f.Radio.Writes.Clear();
        f.Spoken.Clear();
        return (f, keys);
    }

    private const string StandardNr = "radio_nr";
    private static string EngineName(string engine)
    {
        string key = new DenoiseEngineCatalog().Find(engine)!.LabelKey;
        return Lexicon.Get(key);
    }

    private static string Level(string engine, int level) => Lexicon.Get("audio.noise_surface.level",
        ("engine", EngineName(engine)), ("value", level.ToString()));

    private static string Refused => Lexicon.Get("audio.noise_surface.lever_refused", ("lever", Lexicon.Get("audio.noise_surface.lever.level")));

    [Theory]
    [InlineData("radio_nr", 99)]
    [InlineData("radio_anf", 99)]
    [InlineData("radio_nrs", 50)]
    [InlineData("radio_nrl", 100)]
    [InlineData("radio_nb", 100)]
    public void End_asks_for_the_most_the_radio_takes_and_the_last_step_lands_on_it(string engine, int most)
    {
        var (f, keys) = On(engine, 10);
        using (f)
        {
            Assert.True(keys.Handle(Keys.End));
            Assert.Equal(new[] { engine + ".level=" + most }, f.Radio.Writes);
        }
        var (g, step) = On(engine, most - (most % 5 == 0 ? 5 : 4));
        using (g)
        {
            Assert.True(step.Handle(Keys.Up));
            Assert.Equal(new[] { engine + ".level=" + most }, g.Radio.Writes);
        }
    }

    [Fact]
    public void An_accepted_level_is_said_after_the_short_wait_and_nothing_before()
    {
        var (f, keys) = On("radio_nr", 50);
        using (f)
        {
            keys.Handle(Keys.Up);
            Assert.Empty(f.Spoken.Said);
            Assert.Equal(TimeSpan.FromMilliseconds(120), f.Clock.Delays[^1]);
            f.Clock.RunAll();
            Assert.Equal(Level("radio_nr", 55), Assert.Single(f.Spoken.Said).Text);
            f.Clock.RunAll();   // the second look, a second later
            Assert.Single(f.Spoken.Said);
        }
    }

    [Fact]
    public void A_level_the_radio_sends_back_is_not_announced_as_set()
    {
        var (f, keys) = On("radio_nr", 50);
        using (f)
        {
            f.Radio.RefusesLevel = l => l > 50;
            keys.Handle(Keys.Up);
            f.Clock.RunAll();
            string said = string.Join(" ", f.Spoken.Said.Select(s => s.Text));
            Assert.DoesNotContain("55", said);
            Assert.Contains(Refused, said);
            Assert.Contains(Level("radio_nr", 50), said);
            // The next step goes from what the radio holds, not from what it refused.
            f.Radio.Writes.Clear();
            keys.Handle(Keys.Down);
            Assert.Equal(new[] { "radio_nr.level=45" }, f.Radio.Writes);
        }
    }

    [Fact]
    public void A_refusal_that_comes_late_is_still_said()
    {
        var (f, keys) = On("radio_nr", 50);
        using (f)
        {
            keys.Handle(Keys.Up);
            f.Clock.RunAll();
            Assert.Equal(Level("radio_nr", 55), f.Spoken.Last);
            f.Radio.Levels["radio_nr"] = 50;   // a slow link: the old level arrives after the first look
            f.Spoken.Clear();
            f.Clock.RunAll();
            string said = string.Join(" ", f.Spoken.Said.Select(s => s.Text));
            Assert.Contains(Refused, said);
            Assert.Contains(Level("radio_nr", 50), said);
        }
    }

    [Fact]
    public void The_wait_for_a_write_still_queued_is_bounded()
    {
        var (f, keys) = On("radio_nr", 50);
        using (f)
        {
            f.Radio.LevelWriteSent = false;
            f.Clock.Delays.Clear();
            keys.Handle(Keys.Up);
            for (int i = 0; i < 20 && f.Spoken.Said.Count == 0; i++) f.Clock.RunAll();
            Assert.Single(f.Spoken.Said);
            Assert.True(f.Clock.Delays.Where(d => d.TotalMilliseconds == 120).Sum(d => d.TotalMilliseconds) <= 600);
        }
    }

    [Fact]
    public void A_newer_step_or_another_key_is_not_talked_over_by_the_older_level()
    {
        var (f, keys) = On("radio_nr", 50);
        using (f)
        {
            keys.Handle(Keys.Up);
            keys.Handle(Keys.Up);
            f.Clock.RunAll();
            Assert.Equal(Level("radio_nr", 60), Assert.Single(f.Spoken.Said).Text);
            f.Spoken.Clear();
            keys.Handle(Keys.Up);
            f.Noise.NoteOperatorAction("a key");   // the window notes every key pressed
            f.Clock.RunAll();
            Assert.Empty(f.Spoken.Said);
        }
    }

    [Fact]
    public void Backspace_returns_the_level_the_arrows_are_on_and_no_other()
    {
        using var f = new NoiseFixture();
        var keys = new NoiseLayerKeys(f.Noise);
        f.Noise.ChooseSlotEngine(DenoiseFamily.Spectral, "nr4", "test");
        var levers = f.Noise.Levers("nr4", includeAdvanced: true)
            .Where(l => l.Kind == NoiseLeverKind.Floor || l.Descriptor is { Kind: not EngineSettingKind.Choice }).ToList();
        Assert.True(levers.Count >= 2);
        var before = levers.ToDictionary(l => l.Key, l => f.Noise.NumberOf(l));
        foreach (var l in levers) { double? was = f.Noise.NumberOf(l); f.Noise.Adjust(l, +1, "test"); if (f.Noise.NumberOf(l) == was) f.Noise.Adjust(l, -1, "test"); }
        var changed = levers.ToDictionary(l => l.Key, l => f.Noise.NumberOf(l));
        Assert.All(levers, l => Assert.NotEqual(before[l.Key], changed[l.Key]));

        var on = f.Noise.CurrentLever!;
        f.Spoken.Clear();
        Assert.True(keys.Handle(Keys.Back));
        Assert.Equal(before[on.Key], f.Noise.NumberOf(on));
        Assert.All(levers.Where(l => l.Key != on.Key), l => Assert.Equal(changed[l.Key], f.Noise.NumberOf(l)));
        Assert.Contains(f.Noise.ValueText(on), f.Spoken.Last);   // the ordinary answer to a level
    }

    [Fact]
    public void Backspace_on_a_radio_engine_writes_nothing_and_says_why()
    {
        var (f, keys) = On("radio_nr", 50);
        using (f)
        {
            Assert.True(keys.Handle(Keys.Back));
            Assert.Empty(f.Radio.Writes);
            Assert.Equal(Lexicon.Get("audio.noise_surface.defaults_radio", ("engine", EngineName(StandardNr))),
                Assert.Single(f.Spoken.Said).Text);
        }
    }

    [Fact]
    public void Backspace_with_no_engine_chosen_asks_for_one_and_on_transmit_returns_transmits_own_level()
    {
        using var f = new NoiseFixture();
        var keys = new NoiseLayerKeys(f.Noise);
        Assert.True(keys.Handle(Keys.Back));
        Assert.Equal(Lexicon.Get("audio.noise_surface.no_engine_yet"), f.Spoken.Last);
        Assert.Empty(f.Radio.Writes);

        f.Noise.SwitchLayerDirection();
        keys.Handle(Keys.R | Keys.Control);
        var lever = f.Noise.CurrentLever!;
        Assert.Equal(DenoiseDirection.Transmit, lever.Direction);
        double? was = f.Noise.NumberOf(lever);
        f.Noise.Adjust(lever, +1, "test");
        Assert.NotEqual(was, f.Noise.NumberOf(lever));
        Assert.True(keys.Handle(Keys.Back));
        Assert.Equal(was, f.Noise.NumberOf(lever));
    }

    [Fact]
    public void Backspace_in_our_equaliser_returns_the_field_and_leaves_the_noise_engine_alone()
    {
        using var f = new NoiseFixture();
        var keys = new NoiseLayerKeys(f.Noise);
        f.Noise.ChooseSlotEngine(DenoiseFamily.Spectral, "nr4", "test");
        var lever = f.Noise.Levers("nr4", includeAdvanced: false)[0];
        f.Noise.Adjust(lever, +1, "test");
        double? level = f.Noise.NumberOf(lever);

        Assert.True(keys.Handle(NoiseLayerKeys.AddBandKey));
        Assert.True(keys.Handle(Keys.Tab));                 // the band's frequency
        string before = f.Spoken.Last;
        Assert.True(keys.Handle(Keys.Up));
        Assert.NotEqual(before, f.Spoken.Last);
        Assert.True(keys.Handle(Keys.Back));
        Assert.Equal(before + ". " + Lexicon.Get("audio.noise_surface.default_built_in"), f.Spoken.Last);   // and which default it was (#1608)
        Assert.Equal(level, f.Noise.NumberOf(lever));
    }

    [Fact]
    public void An_unsent_level_is_not_said_as_set()
    {
        var (f, keys) = On(StandardNr, 50);
        using (f)
        {
            f.Radio.LevelWriteSent = false;
            f.Radio.RefusesLevel = _ => true;
            keys.Handle(Keys.Up);
            for (int i = 0; i < 5; i++) f.Clock.RunAll();
            // Not "Not allowed" either: the radio was never asked.
            Assert.Equal(Lexicon.Get("audio.noise_surface.level_unknown", ("engine", EngineName(StandardNr))),
                Assert.Single(f.Spoken.Said).Text);
            Assert.Equal(50, f.Noise.NumberOf(f.Noise.CurrentLever!));
        }
    }

    [Fact]
    public void A_second_engine_cannot_cancel_the_first_engines_correction()
    {
        var (f, keys) = On(StandardNr, 50);
        using (f)
        {
            var first = f.Noise.CurrentLever!;
            keys.Handle(Keys.Up);
            f.Clock.RunAll();
            f.Radio.Levels[StandardNr] = 50;
            keys.Handle(NoiseLayerKeys.EngineKeys.Single(k => k.Value == "radio_nb").Key);
            keys.Handle(Keys.Up);
            f.Clock.RunAll();
            Assert.Equal(50, f.Noise.NumberOf(first));
            Assert.Contains(f.Spoken.Said, s => s.Text.Contains(Level(StandardNr, 50)));
        }
    }

    [Fact]
    public void A_level_that_still_reads_as_asked_shows_the_plain_number_everywhere()
    {
        var (f, keys) = On(StandardNr, 50);
        using (f)
        {
            var lever = f.Noise.CurrentLever!;
            string item = Lexicon.Get("audio.noise_surface.active.radio_item", ("engine", EngineName(StandardNr)), ("level", 55));
            keys.Handle(Keys.Up);
            Assert.Equal("55", f.Noise.ValueText(lever));   // while the answer is still awaited
            f.Clock.RunAll();
            Assert.Equal(Level(StandardNr, 55), Assert.Single(f.Spoken.Said).Text);
            Assert.Equal("55", f.Noise.ValueText(lever));
            f.Clock.RunAll();                               // and after the second look
            Assert.Equal("55", f.Noise.ValueText(lever));
            f.Spoken.Clear();
            f.Noise.SpeakActive();
            Assert.Contains(item, f.Spoken.Last);
        }
    }

    [Theory]
    [InlineData(VerbosityLevel.Critical)]
    [InlineData(VerbosityLevel.Terse)]
    [InlineData(VerbosityLevel.Chatty)]
    public void A_correction_heard_on_another_engine_names_its_own(VerbosityLevel verbosity)
    {
        var (f, keys) = On(StandardNr, 50);
        using (f)
        {
            f.Spoken.Verbosity = verbosity;
            keys.Handle(Keys.Up);
            f.Clock.RunAll();
            f.Radio.Levels[StandardNr] = 50;   // the old level arrives late
            keys.Handle(NoiseLayerKeys.EngineKeys.Single(k => k.Value == "radio_nb").Key);
            f.Spoken.Clear();
            f.Clock.RunAll();
            Assert.Contains(f.Spoken.Said, s => s.Text.Contains(Lexicon.Get("audio.noise_surface.level", VerbosityLevel.Chatty,
                ("engine", EngineName(StandardNr)), ("value", "50"))));
        }
    }

    [Fact]
    public void A_correction_is_still_said_after_another_key()
    {
        var (f, keys) = On(StandardNr, 50);
        using (f)
        {
            keys.Handle(Keys.Up);
            f.Noise.NoteOperatorAction("a key");
            f.Radio.Levels[StandardNr] = 50;
            f.Clock.RunAll();
            Assert.Contains(Refused, f.Spoken.Last);
            Assert.Contains(Level(StandardNr, 50), f.Spoken.Last);
        }
    }
}
