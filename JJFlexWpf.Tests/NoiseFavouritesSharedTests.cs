using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// The noise favourites are shared, the same for every radio (Sprint 49 words,
/// night question S2, Noel 2026-12-13). There is one audioConfig.xml at the
/// settings root (<c>AudioOutputConfig.CanonicalDir</c> folds a radio's
/// <c>Radios</c> folder onto it), so two radios never held two lists. What was
/// lost was a change made with no live receive pipeline: Home's change went
/// only through the whole save, which needs the pipeline, and so the next
/// connect's load put the old list back. Every change now writes the list to
/// the root as well, a connect takes the root's list, and Settings' change
/// with no radio reaches the live list the bracket keys read.
/// </summary>
/// <remarks>Windowless: config files in a temporary folder and a noise controller over fakes. Every test asserts it.</remarks>
public sealed class NoiseFavouritesSharedTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "jjf-favourites-" + Guid.NewGuid().ToString("N"));

    public NoiseFavouritesSharedTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>A radio's configuration directory, as the app names it at connect (OpenParms.ConfigDirectory).</summary>
    private string RadioDir => Path.Combine(_root, "Radios");

    /// <summary>What a connect does (MainWindow.PowerOn): load the radio's config, then let the root decide the operator's choices.</summary>
    private AudioOutputConfig Connect()
    {
        var config = AudioOutputConfig.Load(RadioDir);
        config.TakeOperatorChoicesFrom(AudioOutputConfig.Load(_root));
        return config;
    }

    private static string[] Ids(IEnumerable<NoiseFavourite> list) => list.Select(f => f.EngineId + "/" + (f.Model ?? "") + "/" + f.Name).ToArray();

    private NoiseFixture WiredFixture()
    {
        var f = new NoiseFixture();
        f.Noise.PersistFavourites = list => AudioOutputConfig.PersistNoiseFavourites(list, _root);
        return f;
    }

    [Fact]
    public void A_change_on_Home_with_no_receive_pipeline_survives_the_next_connect_of_another_radio()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        using var f = WiredFixture();
        // Connected: a favourite is added; the whole save writes it too.
        f.Noise.ToggleFavourite("nr2", "test");
        f.Config.Save(RadioDir);
        // Disconnected: the pipeline is gone, so the whole save no longer runs (PersistDspSettings returns).
        f.PipelinePresent = false;
        f.Noise.ToggleFavourite("nr4", "test");
        Assert.Equal(new[] { "nr2", "nr4" }, f.Config.NoiseFavourites.Select(x => x.EngineId));

        // Another radio connects: its load and the root's choices.
        var next = Connect();
        Assert.Equal(Ids(f.Config.NoiseFavourites), Ids(next.NoiseFavourites));
    }

    [Fact]
    public void A_move_and_a_rename_land_in_the_one_shared_list_too()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr2", "test");
        f.Noise.ToggleFavourite("nr4", "test");
        f.PipelinePresent = false;
        f.Noise.MoveFavourite(1, 1);
        f.Noise.RenameFavourite(0, "Weak signals");
        var next = Connect();
        Assert.Equal(new[] { "nr4", "nr2" }, next.NoiseFavourites.Select(x => x.EngineId));
        Assert.Equal("Weak signals", next.NoiseFavourites[0].Name);
        Assert.Equal(Ids(f.Config.NoiseFavourites), Ids(next.NoiseFavourites));
    }

    [Fact]
    public void A_change_in_Settings_with_no_radio_survives_the_next_connect()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Settings with no radio edits a copy loaded from the root, and its OK writes the root (PersistUserScope).
        var chosen = AudioOutputConfig.Load(_root);
        chosen.NoiseFavourites.Add(new NoiseFavourite { EngineId = "nnr", Model = "premium_cw", Name = "CW" });
        chosen.NoiseFavourites.Add(new NoiseFavourite { EngineId = "nr2" });
        AudioOutputConfig.PersistUserScope(chosen, _root);

        var next = Connect();
        Assert.Equal(new[] { "nnr/premium_cw/CW", "nr2//" }, Ids(next.NoiseFavourites));
    }

    [Fact]
    public void A_connect_takes_the_roots_list_over_an_older_one_in_the_radios_load()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var older = new AudioOutputConfig();
        older.NoiseFavourites.Add(new NoiseFavourite { EngineId = "nr2" });
        var root = new AudioOutputConfig();
        root.NoiseFavourites.Add(new NoiseFavourite { EngineId = "nr4", Name = "Mine" });

        older.TakeOperatorChoicesFrom(root);

        Assert.Equal(new[] { "nr4//Mine" }, Ids(older.NoiseFavourites));
        // A copy, not the root's own objects: renaming one never renames the other.
        Assert.NotSame(root.NoiseFavourites[0], older.NoiseFavourites[0]);
    }

    [Fact]
    public void Settings_with_no_radio_reaches_the_live_list_the_bracket_keys_read()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // After a disconnect the window still holds the last connection's config, and the noise controller reads it.
        var live = new AudioOutputConfig();
        live.NoiseFavourites.Add(new NoiseFavourite { EngineId = "nr2" });
        var chosen = new AudioOutputConfig();
        chosen.NoiseFavourites.Add(new NoiseFavourite { EngineId = "nr4" });

        AudioOutputConfig.TakeNoiseFavourites(live, chosen);

        Assert.Equal(new[] { "nr4//" }, Ids(live.NoiseFavourites));
        AudioOutputConfig.TakeNoiseFavourites(chosen, chosen);   // the same instance: nothing to do, and nothing lost
        Assert.Equal(new[] { "nr4//" }, Ids(chosen.NoiseFavourites));
    }

    [Fact]
    public void Writing_the_shared_list_changes_nothing_else_in_the_root()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var before = AudioOutputConfig.Load(_root);
        before.FilterWidthUnits = !before.FilterWidthUnits;
        before.Save(_root);
        Assert.True(AudioOutputConfig.PersistNoiseFavourites(new[] { new NoiseFavourite { EngineId = "nr2" } }, _root));
        var after = AudioOutputConfig.Load(_root);
        Assert.Equal(before.FilterWidthUnits, after.FilterWidthUnits);
        Assert.Equal(new[] { "nr2//" }, Ids(after.NoiseFavourites));
        // No root, no write, and no throw.
        Assert.False(AudioOutputConfig.PersistNoiseFavourites(new List<NoiseFavourite>(), ""));
    }

    [Fact]
    public void Escape_putting_the_layers_favourites_back_writes_the_shared_list_too()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr2", "test");
        f.PipelinePresent = false;
        var snap = f.Noise.TakeSnapshot();   // the layer opens
        f.Noise.ToggleFavourite("nr4", "test");
        Assert.Equal(2, Connect().NoiseFavourites.Count);
        f.Noise.RestoreSnapshot(snap, "test");   // Escape
        Assert.Equal(new[] { "nr2" }, Connect().NoiseFavourites.Select(x => x.EngineId));
    }
}
