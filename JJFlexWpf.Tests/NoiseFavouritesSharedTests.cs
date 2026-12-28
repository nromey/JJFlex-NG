using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Radios;
using Xunit;
using Keys = System.Windows.Forms.Keys;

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
    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public NoiseFavouritesSharedTests(Xunit.Abstractions.ITestOutputHelper output)
    {
        _output = output;
        Directory.CreateDirectory(_root);
    }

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
        f.Noise.PersistFavourites = (before, after) => AudioOutputConfig.WriteNoiseFavourites(_root, before, after);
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
        // Settings with no radio edits a copy loaded from the root, and its OK writes the root: the rest
        // through PersistUserScope, the favourites through CommitSettingsFavourites (what NativeMenuBar runs).
        var chosen = AudioOutputConfig.Load(_root);
        var atOpen = AudioOutputConfig.CopyNoiseFavourites(chosen.NoiseFavourites);
        chosen.NoiseFavourites.Add(new NoiseFavourite { EngineId = "nnr", Model = "premium_cw", Name = "CW" });
        chosen.NoiseFavourites.Add(new NoiseFavourite { EngineId = "nr2" });
        AudioOutputConfig.PersistUserScope(chosen, _root);
        Assert.NotNull(AudioOutputConfig.CommitSettingsFavourites(chosen, atOpen, _root));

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
        Assert.NotNull(AudioOutputConfig.WriteNoiseFavourites(_root, before.NoiseFavourites, new[] { new NoiseFavourite { EngineId = "nr2" } }));
        var after = AudioOutputConfig.Load(_root);
        Assert.Equal(before.FilterWidthUnits, after.FilterWidthUnits);
        Assert.Equal(new[] { "nr2//" }, Ids(after.NoiseFavourites));
        // No root, no write, and no throw.
        Assert.Null(AudioOutputConfig.WriteNoiseFavourites("", new List<NoiseFavourite>(), new[] { new NoiseFavourite { EngineId = "nr4" } }));
    }

    [Fact]
    public void A_stale_whole_config_save_from_a_second_instance_keeps_a_newer_favourites_list()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // The second instance connected first and still holds that config.
        var older = Connect();
        // The first instance adds a favourite, written where every radio reads it.
        OtherInstanceSets("nr4");
        // The second instance changes PC output volume: a whole-config save through the radio's folder.
        older.PcOutputVolumeDb = -6;
        older.Save(RadioDir);
        var after = AudioOutputConfig.Load(_root);
        Assert.Equal(-6, after.PcOutputVolumeDb);
        Assert.Equal(new[] { "nr4//" }, Ids(after.NoiseFavourites));
    }

    /// <summary>Another running instance edits the shared list: what is on disk becomes these engines, in this order.</summary>
    private void OtherInstanceSets(params string[] engines) =>
        Assert.NotNull(AudioOutputConfig.WriteNoiseFavourites(_root, AudioOutputConfig.Load(_root).NoiseFavourites,
            engines.Select(e => new NoiseFavourite { EngineId = e }).ToList()));

    private string[] OnDisk() => AudioOutputConfig.Load(_root).NoiseFavourites.Select(x => x.EngineId).ToArray();

    [Fact]
    public void Settings_Apply_that_did_not_edit_the_favourites_keeps_a_newer_list_on_disk()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2");
        // Settings opens with no radio: a copy loaded from the root.
        var chosen = AudioOutputConfig.Load(_root);
        // Meanwhile the other instance adds a favourite.
        OtherInstanceSets("nr2", "nr4");
        // Settings' Apply changes something else.
        chosen.FilterWidthUnits = !chosen.FilterWidthUnits;
        AudioOutputConfig.PersistUserScope(chosen, _root);
        Assert.Equal(chosen.FilterWidthUnits, AudioOutputConfig.Load(_root).FilterWidthUnits);
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
    }

    [Fact]
    public void Escape_takes_back_only_the_layers_own_favourite_change_and_keeps_another_instances()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr2", "test");
        f.PipelinePresent = false;
        var snap = f.Noise.TakeSnapshot();   // the layer opens
        OtherInstanceSets("nr2", "nr4");     // another instance adds nr4
        f.Noise.ToggleFavourite("nnr", NoiseController.LayerSource);   // the layer's own change
        f.Noise.RestoreSnapshot(snap, NoiseController.LayerSource);    // Escape
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
    }

    [Fact]
    public void Escape_keeps_a_favourite_changed_from_Home_while_the_layer_was_open()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr2", "test");
        f.PipelinePresent = false;
        var snap = f.Noise.TakeSnapshot();   // the layer opens
        f.Noise.ToggleFavourite("nr4", "home");                       // not the layer's
        f.Noise.ToggleFavourite("nnr", NoiseController.LayerSource);  // the layer's
        f.Noise.RestoreSnapshot(snap, NoiseController.LayerSource);   // Escape
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
        Assert.Equal(new[] { "nr2", "nr4" }, f.Config.NoiseFavourites.Select(x => x.EngineId));
        Assert.True(f.Noise.LastRestoreKeptOutsideChanges);
    }

    [Fact]
    public void Escape_putting_the_layers_favourites_back_writes_the_shared_list_too()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr2", "test");
        f.PipelinePresent = false;
        var snap = f.Noise.TakeSnapshot();   // the layer opens
        f.Noise.ToggleFavourite("nr4", NoiseController.LayerSource);   // the layer's own change
        Assert.Equal(2, Connect().NoiseFavourites.Count);
        f.Noise.RestoreSnapshot(snap, "test");   // Escape
        Assert.Equal(new[] { "nr2" }, Connect().NoiseFavourites.Select(x => x.EngineId));
    }

    [Fact]
    public void Settings_Apply_that_edited_the_favourites_writes_only_its_change_onto_a_newer_list()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2", "nr4");
        var chosen = AudioOutputConfig.Load(_root);                     // Settings opens
        var atOpen = AudioOutputConfig.CopyNoiseFavourites(chosen.NoiseFavourites);
        OtherInstanceSets("nr2", "nr4", "nnr");                          // another instance adds nnr
        chosen.NoiseFavourites.RemoveAll(x => x.EngineId == "nr2");      // Settings takes nr2 out
        chosen.NoiseFavourites[0].Name = "Hiss";                         // and renames nr4
        AudioOutputConfig.PersistUserScope(chosen, _root);
        var onDisk = AudioOutputConfig.CommitSettingsFavourites(chosen, atOpen, _root);
        Assert.Equal(new[] { "nr4//Hiss", "nnr//" }, Ids(AudioOutputConfig.Load(_root).NoiseFavourites));
        Assert.Equal(new[] { "nr4//Hiss", "nnr//" }, Ids(onDisk!.After));
        // A second Apply with nothing more changed writes nothing.
        Assert.Null(AudioOutputConfig.CommitSettingsFavourites(chosen, AudioOutputConfig.CopyNoiseFavourites(chosen.NoiseFavourites), _root));
    }

    [Fact]
    public void A_favourite_edit_from_an_instance_holding_an_older_list_keeps_the_newer_entries()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr2", "test");
        OtherInstanceSets("nr2", "nr4");                 // this instance never read nr4
        f.Noise.ToggleFavourite("nnr", "test");          // it adds nnr from its older list
        Assert.Equal(new[] { "nr2", "nr4", "nnr" }, OnDisk());
        // And it takes the list that resulted as its own, so its bracket keys see nr4 too.
        Assert.Equal(new[] { "nr2", "nr4", "nnr" }, f.Config.NoiseFavourites.Select(x => x.EngineId));
    }

    [Fact]
    public void A_whole_config_save_writes_its_list_where_no_file_exists_yet_and_never_changes_its_own_copy()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // A first save, with no file at all, writes what the config holds.
        var first = new AudioOutputConfig();
        first.NoiseFavourites.Add(new NoiseFavourite { EngineId = "nr2" });
        first.Save(_root);
        Assert.Equal(new[] { "nr2" }, OnDisk());
        // A later whole save of a config whose list differs keeps the file's list, and leaves the config's own list
        // as it was: Settings' connected Apply saves the whole config before it commits its favourites edit.
        var editing = new AudioOutputConfig();
        editing.NoiseFavourites.Add(new NoiseFavourite { EngineId = "nr4" });
        editing.Save(_root);
        Assert.Equal(new[] { "nr2" }, OnDisk());
        Assert.Equal(new[] { "nr4" }, editing.NoiseFavourites.Select(x => x.EngineId));
    }

    // ── Repair round two (Codex's recheck of 31ebfd24): Escape owns only what the layer's own writes changed on disk ──

    [Fact]
    public void Escape_never_takes_out_a_favourite_another_instance_added_first_and_the_layer_added_again()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        using var a = WiredFixture();
        using var b = WiredFixture();
        var snap = b.Noise.TakeSnapshot();                           // B's layer opens; nnr is not a favourite
        a.Noise.ToggleFavourite("nnr", "home");                      // A adds nnr, in the model it is set to
        var added = Ids(AudioOutputConfig.Load(_root).NoiseFavourites);
        Assert.Single(added);
        b.Noise.ToggleFavourite("nnr", NoiseController.LayerSource); // B's layer adds the same favourite: already there
        Assert.Equal(added, Ids(AudioOutputConfig.Load(_root).NoiseFavourites));
        b.Noise.RestoreSnapshot(snap, NoiseController.LayerSource);  // B's Escape
        Assert.Equal(added, Ids(AudioOutputConfig.Load(_root).NoiseFavourites));
        Assert.Equal(added, Ids(b.Config.NoiseFavourites));
    }

    [Fact]
    public void Escape_keeps_a_favourite_Home_took_out_and_put_back_after_the_layer_added_it()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr2", "test");
        var snap = f.Noise.TakeSnapshot();                           // the layer opens
        f.Noise.ToggleFavourite("nr4", NoiseController.LayerSource); // the layer adds nr4
        f.Noise.ToggleFavourite("nr4", "home");                      // Home takes it out
        f.Noise.ToggleFavourite("nr4", "home");                      // and puts it back
        f.Noise.RestoreSnapshot(snap, NoiseController.LayerSource);  // Escape
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
        Assert.Equal(new[] { "nr2", "nr4" }, f.Config.NoiseFavourites.Select(x => x.EngineId));
    }

    [Fact]
    public void Escape_still_takes_back_the_layers_own_distinct_add_beside_another_instances()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Positive control for the two above: an add that really changed the list is the layer's to take back.
        using var a = WiredFixture();
        using var b = WiredFixture();
        var snap = b.Noise.TakeSnapshot();                           // B's layer opens on an empty list
        a.Noise.ToggleFavourite("nr2", "home");                      // A adds nr2
        b.Noise.ToggleFavourite("nr4", NoiseController.LayerSource); // B's layer adds nr4
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
        Assert.True(b.Noise.RestoreSnapshot(snap, NoiseController.LayerSource));
        Assert.Equal(new[] { "nr2" }, OnDisk());
        Assert.Equal(new[] { "nr2" }, b.Config.NoiseFavourites.Select(x => x.EngineId));
        Assert.Equal("audio.noise_layer.restored_kept_elsewhere", b.Noise.RestoreClosingKey(true));
    }

    [Fact]
    public void Escape_puts_back_a_favourite_the_layer_took_out_with_its_name_and_its_place()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr2", "test");
        f.Noise.ToggleFavourite("nr4", "test");
        f.Noise.ToggleFavourite("rnnoise", "test");
        f.Noise.RenameFavourite(1, "Hiss");
        var snap = f.Noise.TakeSnapshot();
        f.Noise.ToggleFavourite("nr4", NoiseController.LayerSource);   // the layer takes the named one out
        Assert.Equal(new[] { "nr2", "rnnoise" }, OnDisk());
        Assert.True(f.Noise.RestoreSnapshot(snap, NoiseController.LayerSource));
        var back = AudioOutputConfig.Load(_root).NoiseFavourites;
        Assert.Equal(new[] { "nr2", "nr4", "rnnoise" }, back.Select(x => x.EngineId));
        Assert.Equal("Hiss", back[1].Name);
    }

    [Fact]
    public void A_favourite_Settings_changed_is_no_longer_the_layers_to_take_back()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();                            // the layer opens on an empty list
        f.Noise.ToggleFavourite("nr4", NoiseController.LayerSource);  // the layer adds nr4
        // Settings in this instance takes nr4 out and applies, then puts it back and applies; each Apply is
        // reported to the controller, as NativeMenuBar does.
        var chosen = AudioOutputConfig.Load(_root);
        var atOpen = AudioOutputConfig.CopyNoiseFavourites(chosen.NoiseFavourites);
        chosen.NoiseFavourites.Clear();
        f.Noise.NoteFavouritesWrittenElsewhere(AudioOutputConfig.CommitSettingsFavourites(chosen, atOpen, _root)!);
        atOpen = AudioOutputConfig.CopyNoiseFavourites(chosen.NoiseFavourites);
        chosen.NoiseFavourites.Add(new NoiseFavourite { EngineId = "nr4" });
        f.Noise.NoteFavouritesWrittenElsewhere(AudioOutputConfig.CommitSettingsFavourites(chosen, atOpen, _root)!);
        f.Noise.RestoreSnapshot(snap, NoiseController.LayerSource);   // Escape
        Assert.Equal(new[] { "nr4" }, OnDisk());
    }

    // ── Repair round two: Escape's closing sentence is chosen from the list on disk after the put-back ──

    [Fact]
    public void Escape_that_touched_no_favourite_says_settings_stay_changed_when_another_instance_added_one()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        using var a = WiredFixture();
        using var b = WiredFixture();
        var snap = b.Noise.TakeSnapshot();      // B's layer opens
        a.Noise.ToggleFavourite("nr2", "home"); // A adds a favourite; B's layer touches none
        bool restored = b.Noise.RestoreSnapshot(snap, NoiseController.LayerSource);
        Assert.False(restored);
        Assert.Equal("audio.noise_layer.restored_nothing_kept_elsewhere", b.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void Escape_that_touched_no_favourite_says_only_closed_when_the_list_on_disk_is_back_as_it_was()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        using var b = WiredFixture();
        var snap = b.Noise.TakeSnapshot();      // B's layer opens on an empty list
        b.Noise.ToggleFavourite("nr2", "home"); // Home adds a favourite
        OtherInstanceSets();                    // another instance takes it out again: the list is as it was
        bool restored = b.Noise.RestoreSnapshot(snap, NoiseController.LayerSource);
        Assert.False(restored);
        Assert.Equal("audio.noise_layer.restored_nothing", b.Noise.RestoreClosingKey(restored));
        Assert.Empty(b.Config.NoiseFavourites);  // and this instance's copy is the list on disk again
    }

    [Fact]
    public void Escape_that_took_back_the_layers_own_favourite_and_nothing_else_changed_never_says_settings_stay_changed()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Control: the layer's own add is taken back, nothing else moved.
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr2", "test");
        var snap = f.Noise.TakeSnapshot();
        f.Noise.ToggleFavourite("nr4", NoiseController.LayerSource);
        bool restored = f.Noise.RestoreSnapshot(snap, NoiseController.LayerSource);
        Assert.True(restored);
        Assert.Equal(new[] { "nr2" }, OnDisk());
        Assert.Equal("audio.noise_layer.restored", f.Noise.RestoreClosingKey(restored));
    }

    // ── Repair round two: a reorder carries only the moves its writer made ──

    [Fact]
    public void Two_Settings_windows_reordering_different_pairs_keep_both_moves()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2", "nr4", "rnnoise", "nnr");
        // Two Settings windows open (no radio: each a copy loaded from the root).
        var first = AudioOutputConfig.Load(_root);
        var firstAtOpen = AudioOutputConfig.CopyNoiseFavourites(first.NoiseFavourites);
        var second = AudioOutputConfig.Load(_root);
        var secondAtOpen = AudioOutputConfig.CopyNoiseFavourites(second.NoiseFavourites);
        // The first swaps nr2 and nr4 and applies.
        (first.NoiseFavourites[0], first.NoiseFavourites[1]) = (first.NoiseFavourites[1], first.NoiseFavourites[0]);
        AudioOutputConfig.PersistUserScope(first, _root);
        Assert.NotNull(AudioOutputConfig.CommitSettingsFavourites(first, firstAtOpen, _root));
        Assert.Equal(new[] { "nr4", "nr2", "rnnoise", "nnr" }, OnDisk());
        // The second swaps rnnoise and nnr and applies.
        (second.NoiseFavourites[2], second.NoiseFavourites[3]) = (second.NoiseFavourites[3], second.NoiseFavourites[2]);
        AudioOutputConfig.PersistUserScope(second, _root);
        Assert.NotNull(AudioOutputConfig.CommitSettingsFavourites(second, secondAtOpen, _root));
        Assert.Equal(new[] { "nr4", "nr2", "nnr", "rnnoise" }, OnDisk());
    }

    [Theory]
    // before | after | current | expected
    [InlineData("a,b,c,d", "b,a,c,d", "a,b,d,c", "b,a,d,c")]  // disjoint swaps: both stand
    [InlineData("a,b,c", "b,a,c", "a,c,b", "b,a,c")]          // moves that cannot both stand (b before a here, c before b there, a before c kept): this writer's
    [InlineData("b,a", "a,b", "x,b,a", "x,a,b")]              // a pair this writer moved takes its order whatever the list says: the later writer wins
    [InlineData("a,b", "b,a", "b,a", "b,a")]                  // the same move twice: once
    [InlineData("a,b", "b,a", "a,x,b", "b,x,a")]              // an entry the writer never saw keeps its place
    public void A_reorder_carries_only_the_pairs_its_writer_moved(string before, string after, string current, string expected)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        static List<NoiseFavourite> L(string s) => s.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(e => new NoiseFavourite { EngineId = e }).ToList();
        var result = NoiseFavouritesMerge.Merge(L(before), L(after), L(current));
        Assert.Equal(expected, string.Join(",", result.Select(x => x.EngineId)));
    }

    [Fact]
    public void A_removal_wins_over_a_rename_of_the_same_favourite_in_either_order()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Kept from Codex's passing checks, now that the reorder changed: neither order resurrects or doubles it.
        var start = new List<NoiseFavourite> { new() { EngineId = "nr2" }, new() { EngineId = "nr4" } };
        var removed = new List<NoiseFavourite> { new() { EngineId = "nr4" } };
        var renamed = new List<NoiseFavourite> { new() { EngineId = "nr2", Name = "Weak" }, new() { EngineId = "nr4" } };
        var removeThenRename = NoiseFavouritesMerge.Merge(start, renamed, NoiseFavouritesMerge.Merge(start, removed, start));
        var renameThenRemove = NoiseFavouritesMerge.Merge(start, removed, NoiseFavouritesMerge.Merge(start, renamed, start));
        Assert.Equal(new[] { "nr4//" }, Ids(removeThenRename));
        Assert.Equal(new[] { "nr4//" }, Ids(renameThenRemove));
    }

    // ── Repair round two: Settings' Apply leaves the merged list in memory ──

    [Fact]
    public void Settings_Apply_on_the_connected_config_leaves_the_list_on_disk_in_memory()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2");
        // Connected: Settings edits the window's own config (NativeMenuBar makes it CurrentAudioConfig).
        var live = Connect();
        var atOpen = AudioOutputConfig.CopyNoiseFavourites(live.NoiseFavourites);
        OtherInstanceSets("nr2", "nr4");          // another instance adds nr4 while Settings is open
        live.NoiseFavourites[0].Name = "Weak";    // Settings renames nr2
        // Apply, as NativeMenuBar runs it: the whole save (ApplySettingsChanges), the root's choices, the favourites.
        live.Save(RadioDir);
        AudioOutputConfig.PersistUserScope(live, _root);
        AudioOutputConfig.ApplySettingsFavourites(live, ref atOpen, live, _root);
        var merged = new[] { "nr2//Weak", "nr4//" };
        Assert.Equal(merged, Ids(AudioOutputConfig.Load(_root).NoiseFavourites));
        Assert.Equal(merged, Ids(live.NoiseFavourites));   // what Settings and Home show, and the next edit starts from
        Assert.Equal(merged, Ids(atOpen));

        // An Apply that changed no favourite takes another instance's change too.
        var onDisk = AudioOutputConfig.Load(_root).NoiseFavourites;
        Assert.NotNull(AudioOutputConfig.WriteNoiseFavourites(_root, onDisk,
            onDisk.Append(new NoiseFavourite { EngineId = "nnr" }).ToList()));   // another instance adds nnr
        live.Save(RadioDir);
        AudioOutputConfig.PersistUserScope(live, _root);
        AudioOutputConfig.ApplySettingsFavourites(live, ref atOpen, live, _root);
        Assert.Equal(new[] { "nr2//Weak", "nr4//", "nnr//" }, Ids(live.NoiseFavourites));
        Assert.Equal(new[] { "nr2//Weak", "nr4//", "nnr//" }, Ids(atOpen));
    }

    [Fact]
    public void Settings_Apply_with_no_radio_leaves_the_list_on_disk_in_both_configs()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2");
        var live = Connect();                       // the window's config, left from the last connection
        var chosen = AudioOutputConfig.Load(_root); // Settings with no radio edits a copy from the root
        var atOpen = AudioOutputConfig.CopyNoiseFavourites(chosen.NoiseFavourites);
        OtherInstanceSets("nr2", "nr4");
        chosen.NoiseFavourites.Add(new NoiseFavourite { EngineId = "nnr" });
        AudioOutputConfig.PersistUserScope(chosen, _root);
        AudioOutputConfig.ApplySettingsFavourites(chosen, ref atOpen, live, _root);
        var merged = new[] { "nr2//", "nr4//", "nnr//" };
        Assert.Equal(merged, Ids(chosen.NoiseFavourites));
        Assert.Equal(merged, Ids(live.NoiseFavourites));
        Assert.Equal(merged, Ids(atOpen));
    }

    [Theory]
    // before | after | current | expected
    [InlineData("a,b", "a,b,c", "a,b", "a,b,c")]           // nothing underneath: the writer's list
    [InlineData("a,b", "a,b,c", "a,b,x", "a,b,x,c")]        // an add lands at the end, the outside entry kept
    [InlineData("a,b", "a", "a,b,x", "a,x")]                // a removal takes out only that entry
    [InlineData("a,b", "a,b", "x", "x")]                    // a writer that changed nothing changes nothing
    [InlineData("a,b,c", "c,a,b", "a,x,b,c", "c,x,a,b")]    // a move: its entries in its order, x keeps its place
    [InlineData("a,c", "b,a,c", "a,c,x", "b,a,c,x")]        // Escape putting b back goes back before its neighbour
    [InlineData("a,b", "a,b", "", "")]                      // and never resurrects what another instance took out
    [InlineData("a,b,c", "a,b", "a,c", "a")]                // a removal another instance already made is no error
    public void The_merge_applies_only_the_writers_change(string before, string after, string current, string expected)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        static List<NoiseFavourite> L(string s) => s.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(e => new NoiseFavourite { EngineId = e }).ToList();
        var result = NoiseFavouritesMerge.Merge(L(before), L(after), L(current));
        Assert.Equal(expected, string.Join(",", result.Select(x => x.EngineId)));
    }

    [Fact]
    public void The_merge_carries_a_rename_and_keys_a_favourite_by_engine_and_model()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var before = new List<NoiseFavourite> { new() { EngineId = "nnr", Model = "a" }, new() { EngineId = "nnr", Model = "b" } };
        var after = new List<NoiseFavourite> { new() { EngineId = "nnr", Model = "a", Name = "Voice" }, new() { EngineId = "nnr", Model = "b" } };
        var current = new List<NoiseFavourite> { new() { EngineId = "nr2" }, new() { EngineId = "nnr", Model = "b" }, new() { EngineId = "nnr", Model = "a" } };
        var result = NoiseFavouritesMerge.Merge(before, after, current);
        Assert.Equal(new[] { "nr2//", "nnr/b/", "nnr/a/Voice" }, Ids(result));
        // The inputs are untouched.
        Assert.Equal("", current[2].Name);
    }
    // ── Repair round three (Codex's second recheck of 9846b368): Escape puts back the order the layer disturbed ──
    // Every sequence below is the noise layer's own keys (an engine key points the cursor, Shift+Alt+F is the
    // favourite key) through the one shared-file writer, in ONE instance unless another is named.

    private const string Layer = NoiseController.LayerSource;

    /// <summary>The layer's favourite key on the engine an engine key points at.</summary>
    private static void LayerFavourite(NoiseLayerKeys keys, Keys engine, int presses = 1)
    {
        Assert.True(keys.Handle(engine));
        for (int i = 0; i < presses; i++) Assert.True(keys.HandleShiftAlt(NoiseLayerKeys.FavouriteKey));
    }

    private static string[] Engines(IEnumerable<NoiseFavourite> list) => list.Select(x => x.EngineId).ToArray();

    [Fact]
    public void Escape_puts_two_favourites_the_layer_took_out_back_in_their_order()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2", "nr4", "rnnoise");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();                     // the layer opens
        var keys = new NoiseLayerKeys(f.Noise);
        LayerFavourite(keys, Keys.D4 | Keys.Control);         // NR4 out
        LayerFavourite(keys, Keys.D2 | Keys.Control);         // then NR2 out: both had RNNoise next
        Assert.Equal(new[] { "rnnoise" }, OnDisk());
        bool restored = f.Noise.RestoreSnapshot(snap, Layer); // Escape
        Assert.Equal(new[] { "nr2", "nr4", "rnnoise" }, OnDisk());
        Assert.Equal(new[] { "nr2", "nr4", "rnnoise" }, Engines(f.Config.NoiseFavourites));
        Assert.False(f.Noise.LastRestoreKeptOutsideChanges);
        Assert.Equal("audio.noise_layer.restored", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void Escape_puts_two_favourites_back_in_their_order_whichever_the_layer_took_out_first()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2", "nr4", "rnnoise");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        var keys = new NoiseLayerKeys(f.Noise);
        LayerFavourite(keys, Keys.D2 | Keys.Control);         // NR2 out
        LayerFavourite(keys, Keys.D4 | Keys.Control);         // then NR4 out
        Assert.Equal(new[] { "rnnoise" }, OnDisk());
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "nr2", "nr4", "rnnoise" }, OnDisk());
        Assert.False(f.Noise.LastRestoreKeptOutsideChanges);
        Assert.Equal("audio.noise_layer.restored", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void Escape_after_the_layer_took_a_favourite_out_and_put_it_back_at_the_end_puts_it_back_in_its_place()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2", "nr4");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        var keys = new NoiseLayerKeys(f.Noise);
        LayerFavourite(keys, Keys.D2 | Keys.Control, presses: 2);   // NR2 out, and back in at the end
        Assert.Equal(new[] { "nr4", "nr2" }, OnDisk());
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
        Assert.Equal(new[] { "nr2", "nr4" }, Engines(f.Config.NoiseFavourites));
        Assert.False(f.Noise.LastRestoreKeptOutsideChanges);
        Assert.Equal("audio.noise_layer.restored", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void Escape_after_the_layer_took_a_named_favourite_out_and_put_it_back_restores_its_name_and_its_place()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.NotNull(AudioOutputConfig.WriteNoiseFavourites(_root, new List<NoiseFavourite>(), new List<NoiseFavourite>
            { new() { EngineId = "nr2", Name = "Weak" }, new() { EngineId = "nr4" } }));
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        var keys = new NoiseLayerKeys(f.Noise);
        LayerFavourite(keys, Keys.D2 | Keys.Control, presses: 2);   // out, and back in at the end with no name
        Assert.Equal(new[] { "nr4//", "nr2//" }, Ids(AudioOutputConfig.Load(_root).NoiseFavourites));
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "nr2//Weak", "nr4//" }, Ids(AudioOutputConfig.Load(_root).NoiseFavourites));
        Assert.False(f.Noise.LastRestoreKeptOutsideChanges);
        Assert.Equal("audio.noise_layer.restored", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void Escape_after_the_layer_put_a_last_favourite_back_where_it_was_leaves_another_copys_swap_of_it()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Rewritten in repair round four. Round three pinned "a remove and re-add that leaves the list as it was
        // owns nothing", so another instance's later move of it stood. Ownership is now per favourite with no
        // history (Noel 2026-12-16 16:14): a favourite the layer changed and changed back stays owned.
        // Since repair round seven another copy's move ends the claim (Noel 2026-12-17, S1). Round seven read a
        // swap of two neighbours as no move (the narrow reading), so Escape put NR4 back. Since repair round
        // fourteen a swap is a move of both (Noel 2026-12-18, S1, "agreed with recommendation"): another copy's
        // one-step move ends NR4's claim, Escape leaves the swap standing, and says some settings stay changed.
        OtherInstanceSets("nr2", "nr4");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        var keys = new NoiseLayerKeys(f.Noise);
        LayerFavourite(keys, Keys.D4 | Keys.Control, presses: 2);   // NR4 out, and back in at the end: where it was
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
        OtherInstanceSets("nr4", "nr2");                              // another instance moves it first
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "nr4", "nr2" }, OnDisk());
        Assert.True(f.Noise.LastRestoreKeptOutsideChanges);
        // The layer's favourite key also chose NR4 as the engine, which Escape still puts back, so the close is the
        // "undoing, and some stay changed" sentence.
        Assert.Equal("audio.noise_layer.restored_kept_elsewhere", f.Noise.RestoreClosingKey(restored));
    }

    // ── Repair round three: the kept-settings notice, with another instance's change beside the layer's ──

    [Fact]
    public void Escape_after_the_layer_took_two_favourites_out_never_says_settings_stay_changed()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Step 1's first case, for the notice alone: only the layer changed anything.
        OtherInstanceSets("nr2", "nr4", "rnnoise");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        var keys = new NoiseLayerKeys(f.Noise);
        LayerFavourite(keys, Keys.D4 | Keys.Control);
        LayerFavourite(keys, Keys.D2 | Keys.Control);
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal("audio.noise_layer.restored", f.Noise.RestoreClosingKey(restored));
        Assert.False(f.Noise.LastRestoreKeptOutsideChanges);
    }

    [Fact]
    public void Escape_after_the_layer_took_a_favourite_out_and_put_it_back_never_says_settings_stay_changed()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Step 1's second case, for the notice alone.
        OtherInstanceSets("nr2", "nr4");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        var keys = new NoiseLayerKeys(f.Noise);
        LayerFavourite(keys, Keys.D2 | Keys.Control, presses: 2);
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal("audio.noise_layer.restored", f.Noise.RestoreClosingKey(restored));
        Assert.False(f.Noise.LastRestoreKeptOutsideChanges);
    }

    [Fact]
    public void Escape_keeps_another_instances_new_favourite_beside_the_layers_two_put_back_and_says_so()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2", "nr4", "rnnoise");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        var keys = new NoiseLayerKeys(f.Noise);
        LayerFavourite(keys, Keys.D4 | Keys.Control);
        LayerFavourite(keys, Keys.D2 | Keys.Control);
        OtherInstanceSets("rnnoise", "nnr");                  // another instance adds NNR: membership
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "nr2", "nr4", "rnnoise", "nnr" }, OnDisk());
        Assert.True(f.Noise.LastRestoreKeptOutsideChanges);
        Assert.Equal("audio.noise_layer.restored_kept_elsewhere", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void Escape_keeps_another_instances_move_beside_the_layers_two_put_back_and_says_so()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2", "nr4", "rnnoise", "nnr");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        var keys = new NoiseLayerKeys(f.Noise);
        LayerFavourite(keys, Keys.D4 | Keys.Control);
        LayerFavourite(keys, Keys.D2 | Keys.Control);
        OtherInstanceSets("nnr", "rnnoise");                  // another instance moves NNR first: order only
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        // The layer's two go back in their order before RNNoise; the other instance's move stands.
        Assert.Equal(new[] { "nnr", "nr2", "nr4", "rnnoise" }, OnDisk());
        Assert.True(f.Noise.LastRestoreKeptOutsideChanges);
        Assert.Equal("audio.noise_layer.restored_kept_elsewhere", f.Noise.RestoreClosingKey(restored));
    }

    // ── Repair round three: an add and a reorder in one stale Settings Apply ──

    [Fact]
    public void A_stale_Settings_Apply_that_adds_and_reorders_puts_the_new_favourite_where_it_was_placed()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2", "nr4");
        var chosen = AudioOutputConfig.Load(_root);                      // Settings opens with no radio
        var atOpen = AudioOutputConfig.CopyNoiseFavourites(chosen.NoiseFavourites);
        OtherInstanceSets("nr2", "nr4", "nnr");                           // another instance adds NNR
        chosen.NoiseFavourites.Add(new NoiseFavourite { EngineId = "rnnoise" });   // RNNoise checked
        var nr2 = chosen.NoiseFavourites[0];                              // arranged nr4, rnnoise, nr2
        chosen.NoiseFavourites.RemoveAt(0);
        chosen.NoiseFavourites.Insert(2, nr2);
        Assert.Equal(new[] { "nr4", "rnnoise", "nr2" }, Engines(chosen.NoiseFavourites));
        AudioOutputConfig.PersistUserScope(chosen, _root);
        Assert.NotNull(AudioOutputConfig.ApplySettingsFavourites(chosen, ref atOpen, null, _root));
        Assert.Equal(new[] { "nr4", "rnnoise", "nr2", "nnr" }, OnDisk());
    }

    [Theory]
    // before | after | current | expected
    [InlineData("a,b", "b,c,a", "a,b,x", "b,c,a,x")]       // an add placed between two entries the writer swapped
    [InlineData("a,b,c", "c,d,b,a", "a,b,c", "c,d,b,a")]    // nothing underneath: exactly the writer's list
    [InlineData("a,b", "d,b,a", "a,x,b", "d,b,x,a")]        // the add goes before the entry that follows it, after the move
    public void An_add_in_a_reordering_write_lands_where_the_writer_placed_it(string before, string after, string current, string expected)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        static List<NoiseFavourite> L(string s) => s.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(e => new NoiseFavourite { EngineId = e }).ToList();
        Assert.Equal(expected, string.Join(",", NoiseFavouritesMerge.Merge(L(before), L(after), L(current)).Select(x => x.EngineId)));
    }

    // ── Repair round three: a write that failed is not a baseline ──

    private string ConfigFile => Path.Combine(_root, "audioConfig.xml");

    /// <summary>Another handle that lets the file be read and refuses every write, as Codex's probe held it.</summary>
    private FileStream HoldForReadingOnly() => new(ConfigFile, FileMode.Open, FileAccess.Read, FileShare.Read);

    [Fact]
    public void A_failed_Settings_Apply_keeps_the_baseline_at_the_list_on_disk_and_the_next_Apply_saves_the_edit()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2");
        var live = Connect();                                // the window's config (no radio: a separate one)
        var chosen = AudioOutputConfig.Load(_root);
        var atOpen = AudioOutputConfig.CopyNoiseFavourites(chosen.NoiseFavourites);
        chosen.NoiseFavourites.Add(new NoiseFavourite { EngineId = "rnnoise" });   // RNNoise checked
        using (HoldForReadingOnly())
        {
            AudioOutputConfig.PersistUserScope(chosen, _root);
            Assert.Null(AudioOutputConfig.ApplySettingsFavourites(chosen, ref atOpen, live, _root));
            Assert.Equal(new[] { "nr2" }, OnDisk());
            Assert.Equal(new[] { "nr2//" }, Ids(atOpen));                 // the baseline is still what is on disk
            Assert.Equal(new[] { "nr2//" }, Ids(live.NoiseFavourites));   // and so is what the bracket keys read
            Assert.Equal(new[] { "nr2//", "rnnoise//" }, Ids(chosen.NoiseFavourites));   // the window keeps the edit
        }
        // The lock is gone: the next Apply tries the edit again.
        Assert.NotNull(AudioOutputConfig.ApplySettingsFavourites(chosen, ref atOpen, live, _root));
        Assert.Equal(new[] { "nr2", "rnnoise" }, OnDisk());
        Assert.Equal(new[] { "nr2//", "rnnoise//" }, Ids(atOpen));
        Assert.Equal(new[] { "nr2//", "rnnoise//" }, Ids(live.NoiseFavourites));
    }

    [Fact]
    public void A_failed_connected_Settings_Apply_keeps_the_baseline_at_the_list_on_disk_and_the_next_Apply_saves_the_edit()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2");
        var live = Connect();                                // connected: Settings edits the window's own config
        var atOpen = AudioOutputConfig.CopyNoiseFavourites(live.NoiseFavourites);
        live.NoiseFavourites.Add(new NoiseFavourite { EngineId = "rnnoise" });
        using (HoldForReadingOnly())
        {
            Assert.Null(AudioOutputConfig.ApplySettingsFavourites(live, ref atOpen, live, _root));
            Assert.Equal(new[] { "nr2" }, OnDisk());
            Assert.Equal(new[] { "nr2//" }, Ids(atOpen));
            Assert.Equal(new[] { "nr2//", "rnnoise//" }, Ids(live.NoiseFavourites));
        }
        Assert.NotNull(AudioOutputConfig.ApplySettingsFavourites(live, ref atOpen, live, _root));
        Assert.Equal(new[] { "nr2", "rnnoise" }, OnDisk());
        Assert.Equal(new[] { "nr2//", "rnnoise//" }, Ids(atOpen));
    }

    [Fact]
    public void A_failed_Settings_Apply_never_lets_a_later_Apply_delete_another_instances_same_favourite()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2");
        var chosen = AudioOutputConfig.Load(_root);
        var atOpen = AudioOutputConfig.CopyNoiseFavourites(chosen.NoiseFavourites);
        chosen.NoiseFavourites.Add(new NoiseFavourite { EngineId = "rnnoise" });   // RNNoise checked
        using (HoldForReadingOnly())
            Assert.Null(AudioOutputConfig.ApplySettingsFavourites(chosen, ref atOpen, null, _root));
        OtherInstanceSets("nr2", "rnnoise");                 // another instance adds RNNoise, and saves
        chosen.NoiseFavourites.RemoveAll(x => x.EngineId == "rnnoise");   // the operator abandons the draft
        AudioOutputConfig.ApplySettingsFavourites(chosen, ref atOpen, null, _root);
        Assert.Equal(new[] { "nr2", "rnnoise" }, OnDisk());
        Assert.Equal(new[] { "nr2", "rnnoise" }, Engines(chosen.NoiseFavourites));
    }

    [Fact]
    public void A_favourite_change_that_failed_to_save_is_tried_again_with_the_next_change()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr2", "home");
        using (HoldForReadingOnly())
            f.Noise.ToggleFavourite("nr4", "home");          // the write fails; this copy still shows NR4
        Assert.Equal(new[] { "nr2" }, OnDisk());
        f.Noise.ToggleFavourite("nnr", "home");              // the next change carries the one that failed
        Assert.Equal(new[] { "nr2", "nr4", "nnr" }, OnDisk());
        Assert.Equal(new[] { "nr2", "nr4", "nnr" }, Engines(f.Config.NoiseFavourites));
    }

    [Fact]
    public void A_favourite_change_that_failed_to_save_never_lets_a_later_one_delete_another_instances_same_favourite()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr2", "home");
        using (HoldForReadingOnly())
            f.Noise.ToggleFavourite("nr4", "home");          // fails; this copy shows NR4
        OtherInstanceSets("nr2", "nr4");                      // another instance adds NR4, and saves
        f.Noise.ToggleFavourite("nr4", "home");              // this copy takes its unsaved NR4 back out
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
        Assert.Equal(new[] { "nr2", "nr4" }, Engines(f.Config.NoiseFavourites));
    }

    // ── Repair round four (Codex's third recheck of 244325f6; Noel 2026-12-16 16:14): Escape restores from the
    // list at the layer's entry. Every favourite the layer itself changed, that nobody else has touched since,
    // goes back to how the entry list held it, placed by the entry list's order; everything else stays as it
    // stands. The order of the presses no longer matters.

    [Fact]
    public void Escape_after_the_layer_took_two_favourites_out_and_put_one_back_restores_their_order()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Codex's reproduction: NR4 out, NR2 out, NR4 back in, then Escape.
        OtherInstanceSets("nr2", "nr4");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        var keys = new NoiseLayerKeys(f.Noise);
        LayerFavourite(keys, Keys.D4 | Keys.Control);         // NR4 out
        LayerFavourite(keys, Keys.D2 | Keys.Control);         // NR2 out
        LayerFavourite(keys, Keys.D4 | Keys.Control);         // NR4 back in
        Assert.Equal(new[] { "nr4" }, OnDisk());
        bool restored = f.Noise.RestoreSnapshot(snap, Layer); // Escape
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
        Assert.Equal(new[] { "nr2", "nr4" }, Engines(f.Config.NoiseFavourites));
        Assert.False(f.Noise.LastRestoreKeptOutsideChanges);
        Assert.Equal("audio.noise_layer.restored", f.Noise.RestoreClosingKey(restored));
    }

    [Theory]
    // on disk | at the layer's entry | owned | expected (a name follows a slash)
    [InlineData("rnnoise,nr2,spec", "nr2,rnnoise,nr4,spec", "nr4", "rnnoise,nr4,nr2,spec")]   // after the nearest entry favourite before it, wherever it now is
    [InlineData("spec", "nr2,nr4,spec", "nr2,nr4", "nr2,nr4,spec")]                          // none before it: before the nearest after it, then after that
    [InlineData("x", "a,b", "a,b", "a,b,x")]                                                // none before or after: at the front
    [InlineData("a,d", "a,b,c", "c,d", "a,c")]                                              // an owned favourite the entry list lacked stays out
    [InlineData("b,a/New", "a/Old,b", "a", "a/Old,b")]                                      // back with its entry name, in its entry place
    [InlineData("b,c,a", "a,b,c", "a,c", "a,b,c")]                                         // owned favourites back in the entry order between them
    public void Escape_puts_each_owned_favourite_back_by_the_entry_lists_order(string onDisk, string atEntry, string owned, string expected)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        static List<NoiseFavourite> L(string s) => s.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.Split('/')).Select(p => new NoiseFavourite { EngineId = p[0], Name = p.Length > 1 ? p[1] : "" }).ToList();
        var keys = owned.Split(',').Select(e => (e, "")).ToHashSet();
        var result = NoiseController.PutBackFromEntry(L(onDisk), L(atEntry), keys);
        Assert.Equal(expected, string.Join(",", result.Select(x => x.Name.Length > 0 ? x.EngineId + "/" + x.Name : x.EngineId)));
    }

    [Fact]
    public void Escape_puts_the_layers_favourite_after_its_entry_neighbour_where_another_instance_moved_it()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // The layer takes NR4 out; another instance moves RNNoise, NR4's entry neighbour before it, to the front.
        // Escape puts NR4 back after RNNoise, where RNNoise now is, and the move stands.
        Assert.NotNull(AudioOutputConfig.WriteNoiseFavourites(_root, new List<NoiseFavourite>(), SweepEntry()));
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        f.Noise.ToggleFavourite("nr4", Layer);
        var seen = AudioOutputConfig.Load(_root).NoiseFavourites;   // another instance's view, names and all
        Assert.NotNull(AudioOutputConfig.WriteNoiseFavourites(_root, seen,
            seen.Where(x => x.EngineId == "rnnoise").Concat(seen.Where(x => x.EngineId != "rnnoise")).ToList()));
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "rnnoise", "nr4", "nr2", "spectral_capture" }, OnDisk());
        Assert.Equal("audio.noise_layer.restored_kept_elsewhere", f.Noise.RestoreClosingKey(restored));
    }

    // ── Repair round four, Step 3: a favourite change that failed to save, tried again with the next one ──
    // Codex's four edges from the third recheck, each as it described it.

    [Fact]
    public void A_retried_Home_add_beside_the_layers_own_add_is_Homes_and_Escape_keeps_it()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Edge 1: Home's add fails under the lock, the layer's add after it carries it. Escape takes back the
        // layer's add only.
        OtherInstanceSets("nr2");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        using (HoldForReadingOnly())
            f.Noise.ToggleFavourite("nr4", "home");                  // fails
        f.Noise.ToggleFavourite("spectral_capture", Layer);          // the layer's add, and Home's tried again
        Assert.Equal(new[] { "nr2", "nr4", "spectral_capture" }, OnDisk());
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
        Assert.Equal("audio.noise_layer.restored_kept_elsewhere", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void A_retried_layer_add_beside_Homes_own_add_is_the_layers_and_Escape_takes_it_back()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Edge 1 reversed: the layer's add fails, Home's add after it carries it. Escape takes back the layer's
        // add and keeps Home's.
        OtherInstanceSets("nr2");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        using (HoldForReadingOnly())
            f.Noise.ToggleFavourite("nr4", Layer);                   // fails
        f.Noise.ToggleFavourite("spectral_capture", "home");         // Home's add, and the layer's tried again
        Assert.Equal(new[] { "nr2", "nr4", "spectral_capture" }, OnDisk());
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "nr2", "spectral_capture" }, OnDisk());
        Assert.Equal("audio.noise_layer.restored_kept_elsewhere", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void A_layer_removal_that_failed_and_the_re_add_after_it_go_back_to_the_entry_list_at_Escape()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Edge 2, without the rename: the retry no longer becomes one order-only write that owns nothing. The
        // removal and the re-add are written as the two changes they were, NR2 is the layer's, and Escape puts it
        // back first, saying nothing stays changed.
        OtherInstanceSets("nr2", "nr4");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        using (HoldForReadingOnly())
            f.Noise.ToggleFavourite("nr2", Layer);                   // NR2 out: fails
        f.Noise.ToggleFavourite("nr2", Layer);                       // NR2 back in, the removal tried first
        Assert.Equal(new[] { "nr4", "nr2" }, OnDisk());
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
        Assert.Equal("audio.noise_layer.restored", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void A_retried_layer_removal_never_owns_its_neighbour_so_another_copys_rename_leaves_the_order_alone()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Edge 2 as Codex described it: after the failed removal and the re-add, another copy renames NR2. That
        // ends the layer's claim on NR2, and NR4 was never the layer's, so Escape moves nothing.
        OtherInstanceSets("nr2", "nr4");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        using (HoldForReadingOnly())
            f.Noise.ToggleFavourite("nr2", Layer);
        f.Noise.ToggleFavourite("nr2", Layer);
        var seen = AudioOutputConfig.Load(_root).NoiseFavourites;
        var renamed = AudioOutputConfig.CopyNoiseFavourites(seen);
        renamed.Single(x => x.EngineId == "nr2").Name = "Other";
        Assert.NotNull(AudioOutputConfig.WriteNoiseFavourites(_root, seen, renamed));
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "nr4//", "nr2//Other" }, Ids(AudioOutputConfig.Load(_root).NoiseFavourites));
        Assert.Equal("audio.noise_layer.restored_nothing_kept_elsewhere", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void A_Home_change_after_Settings_adopted_an_identical_list_still_reaches_the_disk()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Edge 3: Home's add fails; another copy saves the same favourite; Settings (with no radio, its own copy)
        // applies with no favourite edits, which leaves the window's identical list in place. Home's uncheck of
        // NR4 must take it off the disk.
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr2", "home");
        using (HoldForReadingOnly())
            f.Noise.ToggleFavourite("nr4", "home");                  // fails; this copy shows NR4
        OtherInstanceSets("nr2", "nr4");                              // another copy saves NR4
        var chosen = AudioOutputConfig.Load(_root);
        var atOpen = AudioOutputConfig.CopyNoiseFavourites(chosen.NoiseFavourites);
        var listBefore = f.Config.NoiseFavourites;
        Assert.Null(AudioOutputConfig.ApplySettingsFavourites(chosen, ref atOpen, f.Config, _root));
        Assert.Same(listBefore, f.Config.NoiseFavourites);            // the same list object, as Codex found
        f.Noise.ToggleFavourite("nr4", "home");                      // Home unchecks NR4
        Assert.Equal(new[] { "nr2" }, OnDisk());
        Assert.Equal(new[] { "nr2" }, Engines(f.Config.NoiseFavourites));
    }

    [Fact]
    public void Home_unchecking_a_connected_Settings_draft_that_failed_to_save_keeps_another_copys_same_favourite()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Edge 4: connected, Settings edits the window's own config. Its add of NR4 fails to save; another copy
        // then adds NR4; Home unchecks the NR4 it shows from Settings' draft. Nothing this copy saved put NR4 on
        // the disk, so the uncheck takes back only the draft, and the other copy's NR4 stays.
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr2", "home");                      // the list on disk is NR2, and this copy knows it
        var atOpen = AudioOutputConfig.CopyNoiseFavourites(f.Config.NoiseFavourites);
        f.Config.NoiseFavourites.Add(new NoiseFavourite { EngineId = "nr4" });   // Settings checks NR4
        using (HoldForReadingOnly())
            Assert.Null(AudioOutputConfig.ApplySettingsFavourites(f.Config, ref atOpen, f.Config, _root));
        OtherInstanceSets("nr2", "nr4");                              // another copy adds NR4
        f.Noise.ToggleFavourite("nr4", "home");                      // Home unchecks the drafted NR4
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
        Assert.Equal(new[] { "nr2", "nr4" }, Engines(f.Config.NoiseFavourites));
    }

    [Fact]
    public void A_connect_and_a_load_know_the_list_on_disk_and_forget_it_when_the_list_is_replaced()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // The baseline Edge 4 needs, on the app's real route: a connect's config knows the list on disk from the
        // root it took it from; an edit in place keeps that knowledge; a list put in from anywhere else is not known.
        OtherInstanceSets("nr2");
        var live = Connect();
        Assert.Equal(new[] { "nr2//" }, Ids(live.NoiseFavouritesKnownOnDisk!));
        live.NoiseFavourites.Add(new NoiseFavourite { EngineId = "nr4" });
        Assert.Equal(new[] { "nr2//" }, Ids(live.NoiseFavouritesKnownOnDisk!));
        live.NoiseFavourites = new List<NoiseFavourite> { new() { EngineId = "nnr" } };
        Assert.Null(live.NoiseFavouritesKnownOnDisk);
        Assert.Null(new AudioOutputConfig().NoiseFavouritesKnownOnDisk);
    }

    // ── Repair round five, Step 1 (Codex's fourth recheck of d1e847d0): a file that cannot be read is never read
    // as an empty list. A failed read is unknown: no claim ends, nothing is written from it, no baseline moves.

    /// <summary>Another handle that refuses every read and every write, as Codex's probe held it.</summary>
    private FileStream HoldExclusively() => new(ConfigFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    /// <summary>The file cut off part way, as a reader can find it while another instance is still writing it.</summary>
    private void CutTheFileShort()
    {
        var bytes = File.ReadAllBytes(ConfigFile);
        File.WriteAllBytes(ConfigFile, bytes.Take(bytes.Length / 2).ToArray());
    }

    [Fact]
    public void Escape_while_the_file_cannot_be_read_says_settings_stay_changed_and_leaves_the_layers_add()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Codex's case: an empty entry list, the layer's add of NR4 saved, the file held with exclusive sharing,
        // Escape during the hold. The read is unknown, so the layer's NR4 cannot be taken back, and "Noise layer
        // closed." alone would be false: NR4 is still on disk.
        OtherInstanceSets("nr2");
        OtherInstanceSets();                                          // the file exists and holds no favourite
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        f.Noise.ToggleFavourite("nr4", Layer);                       // the layer's NR4 in, saved
        Assert.Equal(new[] { "nr4" }, OnDisk());
        bool restored;
        using (HoldExclusively())
            restored = f.Noise.RestoreSnapshot(snap, Layer);         // Escape during the hold
        Assert.Equal(new[] { "nr4" }, OnDisk());
        Assert.Equal(new[] { "nr4" }, Engines(f.Config.NoiseFavourites));
        Assert.Equal(new[] { "nr4//" }, Ids(f.Config.NoiseFavouritesKnownOnDisk!));   // the baseline did not move
        Assert.True(f.Noise.LastRestoreKeptOutsideChanges);
        Assert.Equal("audio.noise_layer.restored_nothing_kept_elsewhere", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void Escape_after_a_failed_read_never_writes_from_this_copy_even_when_the_file_reads_again()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // The layer adds NR4; another instance renames it, which ends the layer's claim. Escape's read fails, and
        // the file is readable again a moment later. Judging the claim from this copy (which still shows NR4 as
        // the layer left it) and writing the put-back would erase the other instance's renamed NR4.
        OtherInstanceSets("nr2");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        f.Noise.ToggleFavourite("nr4", Layer);
        var seen = AudioOutputConfig.Load(_root).NoiseFavourites;
        var renamed = AudioOutputConfig.CopyNoiseFavourites(seen);
        renamed.Single(x => x.EngineId == "nr4").Name = "Other";
        Assert.NotNull(AudioOutputConfig.WriteNoiseFavourites(_root, seen, renamed));
        bool failNext = true;
        f.Noise.PersistFavourites = (before, after) =>
        {
            if (failNext) { failNext = false; return null; }         // Escape's read finds the file unreadable
            return AudioOutputConfig.WriteNoiseFavourites(_root, before, after);
        };
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "nr2//", "nr4//Other" }, Ids(AudioOutputConfig.Load(_root).NoiseFavourites));
        Assert.Equal("audio.noise_layer.restored_nothing_kept_elsewhere", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void A_favourite_change_over_a_file_cut_short_writes_nothing_and_is_tried_again_once_it_reads()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // A read that fails for a reason other than a lock, with a write that would succeed: the writer must not
        // take the defaults it fell back to as the list on disk and write them, with the rest of the config, over
        // the file.
        var root = AudioOutputConfig.Load(_root);
        root.PcOutputVolumeDb = -6;
        root.Save(_root);
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr2", "home");                      // NR2 in, saved: this copy knows the disk
        Assert.Equal(new[] { "nr2" }, OnDisk());
        var good = File.ReadAllBytes(ConfigFile);
        CutTheFileShort();
        var cut = File.ReadAllBytes(ConfigFile);
        f.Noise.ToggleFavourite("nr4", "home");                      // cannot read: writes nothing
        Assert.Equal(cut, File.ReadAllBytes(ConfigFile));
        Assert.Equal(new[] { "nr2", "nr4" }, Engines(f.Config.NoiseFavourites));
        File.WriteAllBytes(ConfigFile, good);                         // the other writer finishes
        f.Noise.ToggleFavourite("nnr", "home");                      // the change that could not be written is tried again
        Assert.Equal(new[] { "nr2", "nr4", "nnr" }, OnDisk());
        Assert.Equal(-6, AudioOutputConfig.Load(_root).PcOutputVolumeDb);
    }

    [Fact]
    public void The_writer_refuses_a_file_it_cannot_read_and_a_load_does_not_know_its_list()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2");
        CutTheFileShort();
        var cut = File.ReadAllBytes(ConfigFile);
        Assert.Null(AudioOutputConfig.WriteNoiseFavourites(_root, new List<NoiseFavourite>(), new[] { new NoiseFavourite { EngineId = "nr4" } }));
        Assert.Null(AudioOutputConfig.ReadNoiseFavourites(_root));
        Assert.Equal(cut, File.ReadAllBytes(ConfigFile));
        using (HoldExclusively())
            Assert.Null(AudioOutputConfig.Load(_root).NoiseFavouritesKnownOnDisk);   // the defaults are not the list on disk
        // A load that can keep and replace the damaged file does (#1445), and then its empty list is the one there.
        Assert.Empty(AudioOutputConfig.Load(_root).NoiseFavouritesKnownOnDisk!);
        Assert.Empty(AudioOutputConfig.ReadNoiseFavourites(_root)!);
        // With no file at all there is nothing to fail to read: the empty list is the truth.
        File.Delete(ConfigFile);
        Assert.NotNull(AudioOutputConfig.ReadNoiseFavourites(_root));
        Assert.NotNull(AudioOutputConfig.Load(_root).NoiseFavouritesKnownOnDisk);
    }

    [Fact]
    public void Settings_Apply_while_the_file_cannot_be_read_moves_nothing()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Settings (no radio, its own copy) opened on NR2; Home since saved NR4. Settings applies with no favourite
        // edit while the file cannot be read: neither copy may take an empty list, or Settings' older one.
        OtherInstanceSets("nr2");
        var chosen = AudioOutputConfig.Load(_root);
        var atOpen = AudioOutputConfig.CopyNoiseFavourites(chosen.NoiseFavourites);
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr4", "home");                      // the window's copy takes the list on disk: NR2, NR4
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
        var liveList = f.Config.NoiseFavourites;
        using (HoldExclusively())
            Assert.Null(AudioOutputConfig.ApplySettingsFavourites(chosen, ref atOpen, f.Config, _root));
        Assert.Same(liveList, f.Config.NoiseFavourites);
        Assert.Equal(new[] { "nr2", "nr4" }, Engines(f.Config.NoiseFavourites));
        Assert.Equal(new[] { "nr2//", "nr4//" }, Ids(f.Config.NoiseFavouritesKnownOnDisk!));
        Assert.Equal(new[] { "nr2" }, Engines(chosen.NoiseFavourites));
    }

    [Fact]
    public void The_layers_entry_while_the_file_cannot_be_read_keeps_this_copys_list()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2");
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr4", "home");
        NoiseSnapshot snap;
        using (HoldExclusively())
            snap = f.Noise.TakeSnapshot();
        Assert.Equal(new[] { "nr2", "nr4" }, Engines(snap.Favourites));
        Assert.Equal(new[] { "nr2", "nr4" }, Engines(f.Config.NoiseFavourites));
        Assert.Equal(new[] { "nr2//", "nr4//" }, Ids(f.Config.NoiseFavouritesKnownOnDisk!));
    }

    // ── Repair round five, Step 2 (Codex's fourth recheck): an announced re-add is never lost in a net retry. After
    // a retry, every favourite whose last asked-for change was to be present is present on disk, whatever the disk
    // did in between; a local add taken back out before it reached the disk still never removes another copy's.

    [Fact]
    public void A_layer_re_add_after_a_failed_removal_and_another_copys_removal_is_on_disk()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Codex's case: NR2, NR4. The layer takes NR2 out while a read-compatible lock blocks the save. The lock
        // goes; another copy takes NR2 out and saves. The layer puts NR2 back in, and says so: it must be on disk.
        OtherInstanceSets("nr2", "nr4");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        using (HoldForReadingOnly())
            f.Noise.ToggleFavourite("nr2", Layer);                   // out: fails
        OtherInstanceSets("nr4");                                     // another copy takes NR2 out
        f.Noise.ToggleFavourite("nr2", Layer);                       // back in, announced as added
        Assert.Equal(new[] { "nr4", "nr2" }, OnDisk());
        Assert.Equal(new[] { "nr4", "nr2" }, Engines(f.Config.NoiseFavourites));
        // The layer's put-back of NR2 is its own latest change to it, so Escape returns NR2 to the entry list's
        // state and place (Noel 2026-12-16 16:14).
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
        Assert.Equal("audio.noise_layer.restored", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void A_Home_re_add_that_restores_the_list_it_started_from_is_on_disk_after_another_copys_removal()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // The same class with no move at all: the last favourite out and back in leaves this copy's list exactly
        // as it started, so the net change reads as nothing.
        OtherInstanceSets("nr2", "nr4");
        using var f = WiredFixture();
        f.Noise.ToggleFavourite("nr4", "home");                      // an add already there: this copy takes NR2, NR4
        Assert.Equal(new[] { "nr2", "nr4" }, Engines(f.Config.NoiseFavourites));
        using (HoldForReadingOnly())
            f.Noise.ToggleFavourite("nr4", "home");                  // the last one out: fails
        OtherInstanceSets("nr2");                                     // another copy takes NR4 out
        f.Noise.ToggleFavourite("nr4", "home");                      // back in at the end, announced as added
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
        Assert.Equal(new[] { "nr2", "nr4" }, Engines(f.Config.NoiseFavourites));
    }

    [Fact]
    public void A_re_add_whose_own_write_then_fails_is_tried_again_with_the_next_change()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        OtherInstanceSets("nr2", "nr4");
        using var f = WiredFixture();
        var real = f.Noise.PersistFavourites!;
        f.Noise.ToggleFavourite("nr4", "home");                      // an add already there: this copy takes NR2, NR4
        using (HoldForReadingOnly())
            f.Noise.ToggleFavourite("nr4", "home");                  // out: fails
        OtherInstanceSets("nr2");                                     // another copy takes NR4 out
        int calls = 0;
        f.Noise.PersistFavourites = (before, after) => ++calls == 2 ? null : real(before, after);
        f.Noise.ToggleFavourite("nr4", "home");                      // the net write lands; putting NR4 back fails
        Assert.Equal(2, calls);
        Assert.Equal(new[] { "nr2" }, OnDisk());
        Assert.Equal(new[] { "nr2", "nr4" }, Engines(f.Config.NoiseFavourites));
        f.Noise.PersistFavourites = real;
        f.Noise.ToggleFavourite("nnr", "home");                      // the next change carries it
        Assert.Equal(new[] { "nr2", "nr4", "nnr" }, OnDisk());
        Assert.Equal(new[] { "nr2", "nr4", "nnr" }, Engines(f.Config.NoiseFavourites));
    }

    [Fact]
    public void A_layer_add_that_failed_and_its_own_removal_still_keep_another_copys_same_favourite()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Control, round three's protection in the layer: the add never reached the disk, so its removal asks
        // nothing of the disk, and another copy's NR4 stays.
        OtherInstanceSets("nr2");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        using (HoldForReadingOnly())
            f.Noise.ToggleFavourite("nr4", Layer);                   // in: fails
        OtherInstanceSets("nr2", "nr4");                              // another copy adds NR4
        f.Noise.ToggleFavourite("nr4", Layer);                       // the layer takes its unsaved NR4 back out
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
        f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "nr2", "nr4" }, OnDisk());
    }

    [Fact]
    public void A_queued_layer_removal_still_wins_over_another_copys_rename_made_before_the_retry()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Control, Codex's second noted case, pinned as it stands: whether it should is Noel's question on #736.
        // NR2; the layer's removal of NR2 fails; another copy renames NR2 "Outside"; the layer adds NR4. The retry
        // takes the renamed NR2 out; Escape puts NR2 back with its entry name and takes NR4 out.
        OtherInstanceSets("nr2");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        using (HoldForReadingOnly())
            f.Noise.ToggleFavourite("nr2", Layer);                   // out: fails
        var seen = AudioOutputConfig.Load(_root).NoiseFavourites;
        var renamed = AudioOutputConfig.CopyNoiseFavourites(seen);
        renamed.Single(x => x.EngineId == "nr2").Name = "Outside";
        Assert.NotNull(AudioOutputConfig.WriteNoiseFavourites(_root, seen, renamed));
        f.Noise.ToggleFavourite("nr4", Layer);
        Assert.Equal(new[] { "nr4//" }, Ids(AudioOutputConfig.Load(_root).NoiseFavourites));
        f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "nr2//" }, Ids(AudioOutputConfig.Load(_root).NoiseFavourites));
    }

    // ── Repair round four, Step 2: the notice says settings stay changed exactly when another writer's change stands ──
    // Its absence in every one-instance case is the sweep below (341 sequences); these are the controls for its presence.

    [Fact]
    public void Escape_says_settings_stay_changed_when_another_instance_renamed_a_favourite_the_layer_does_not_own()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.NotNull(AudioOutputConfig.WriteNoiseFavourites(_root, new List<NoiseFavourite>(), SweepEntry()));
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        f.Noise.ToggleFavourite("nr4", Layer);                       // the layer takes NR4 out
        f.Noise.ToggleFavourite("nr2", Layer);                       // and NR2
        var seen = AudioOutputConfig.Load(_root).NoiseFavourites;
        var renamed = AudioOutputConfig.CopyNoiseFavourites(seen);
        renamed.Single(x => x.EngineId == "rnnoise").Name = "Other"; // another instance renames RNNoise
        Assert.NotNull(AudioOutputConfig.WriteNoiseFavourites(_root, seen, renamed));
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "nr2//Weak", "rnnoise//Other", "nr4//", "spectral_capture//" }, Ids(AudioOutputConfig.Load(_root).NoiseFavourites));
        Assert.Equal("audio.noise_layer.restored_kept_elsewhere", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void Escape_says_settings_stay_changed_when_Settings_put_favourites_the_layer_does_not_own_in_another_order()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.NotNull(AudioOutputConfig.WriteNoiseFavourites(_root, new List<NoiseFavourite>(), SweepEntry()));
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        f.Noise.ToggleFavourite("nr4", Layer);                       // the layer takes NR4 out
        // Settings in this instance swaps RNNoise and Spectral capture and applies, reported as NativeMenuBar does.
        var chosen = AudioOutputConfig.Load(_root);
        var atOpen = AudioOutputConfig.CopyNoiseFavourites(chosen.NoiseFavourites);
        var r = chosen.NoiseFavourites.FindIndex(x => x.EngineId == "rnnoise");
        var s = chosen.NoiseFavourites.FindIndex(x => x.EngineId == "spectral_capture");
        (chosen.NoiseFavourites[r], chosen.NoiseFavourites[s]) = (chosen.NoiseFavourites[s], chosen.NoiseFavourites[r]);
        f.Noise.NoteFavouritesWrittenElsewhere(AudioOutputConfig.ApplySettingsFavourites(chosen, ref atOpen, f.Config, _root)!);
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        // NR4 goes back after RNNoise, its entry neighbour before it, wherever RNNoise now stands; the swap stands.
        Assert.Equal(new[] { "nr2", "spectral_capture", "rnnoise", "nr4" }, OnDisk());
        Assert.Equal("audio.noise_layer.restored_kept_elsewhere", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void Escape_never_says_settings_stay_changed_when_only_the_layer_wrote_whatever_it_did()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // A long one-instance sequence beyond the sweep's four presses: every entry favourite out, the extra one in
        // and out, then all back in another order.
        Assert.NotNull(AudioOutputConfig.WriteNoiseFavourites(_root, new List<NoiseFavourite>(), SweepEntry()));
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        foreach (var id in new[] { "spectral_capture", "nr2", "deepfilternet3", "nr4", "nr2", "deepfilternet3", "spectral_capture", "nr4", "nr2", "nr2" })
            f.Noise.ToggleFavourite(id, Layer);
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.True(NoiseFavouritesMerge.Same(SweepEntry(), AudioOutputConfig.Load(_root).NoiseFavourites));
        Assert.Equal("audio.noise_layer.restored", f.Noise.RestoreClosingKey(restored));
    }

    // ── Repair round seven: another copy's move ends the layer's claim (Noel 2026-12-17, night question S1) ──
    // "The favourite that moved" is the broad reading since repair round fourteen (Noel 2026-12-18, night question
    // S1, "agreed with recommendation"): one SOME fewest-moves explanation of the new order moves (left out of at
    // least one longest common subsequence of the two orders), so a swap of two neighbours moves both. Round seven
    // built the narrow reading (in no longest common subsequence). MayHaveMovedByHand below is the broad reading
    // by brute force.

    /// <summary>The layer's favourite toggle, <paramref name="times"/> times, with no engine key (an engine key changes the engine too, which Escape also puts back).</summary>
    private static void Toggle(NoiseFixture f, string id, int times)
    {
        for (int i = 0; i < times; i++) f.Noise.ToggleFavourite(id, Layer);
    }

    [Fact]
    public void Escape_leaves_a_favourite_the_layer_changed_where_another_copy_moved_it_and_says_so()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // The ruling's case. The layer takes NR2 out and puts it back (at the end); another copy moves NR2 to
        // second place, past Spectral capture and NR4. Escape leaves it there and says some settings stay changed.
        OtherInstanceSets("nr2", "rnnoise", "nr4", "spectral_capture");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        Toggle(f, "nr2", 2);           // NR2 out, and back in at the end
        Assert.Equal(new[] { "rnnoise", "nr4", "spectral_capture", "nr2" }, OnDisk());
        OtherInstanceSets("rnnoise", "nr2", "nr4", "spectral_capture");     // another copy moves NR2
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "rnnoise", "nr2", "nr4", "spectral_capture" }, OnDisk());
        Assert.Equal(new[] { "rnnoise", "nr2", "nr4", "spectral_capture" }, Engines(f.Config.NoiseFavourites));
        Assert.True(f.Noise.LastRestoreKeptOutsideChanges);
        Assert.Equal("audio.noise_layer.restored_nothing_kept_elsewhere", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void Escape_leaves_the_layers_new_favourite_where_another_copy_moved_it_and_still_takes_back_the_rest()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // The layer adds DeepFilterNet 3 and takes NR4 out; another copy moves DeepFilterNet 3 to the front.
        // DeepFilterNet 3 stays where that copy put it; NR4, still the layer's, goes back in its entry place.
        OtherInstanceSets("nr2", "rnnoise", "nr4");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        f.Noise.ToggleFavourite("deepfilternet3", Layer);
        f.Noise.ToggleFavourite("nr4", Layer);
        Assert.Equal(new[] { "nr2", "rnnoise", "deepfilternet3" }, OnDisk());
        OtherInstanceSets("deepfilternet3", "nr2", "rnnoise");
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "deepfilternet3", "nr2", "rnnoise", "nr4" }, OnDisk());
        Assert.Equal("audio.noise_layer.restored_kept_elsewhere", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void Another_copys_move_of_a_different_favourite_never_ends_the_layers_claim_though_its_place_shifts()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // The narrowness case. The layer takes NR4 out and puts it back (at the end); another copy moves NR2 from
        // the front to the end, past three favourites. NR4's place in the list shifts, but only NR2 moved (no
        // fewest-moves explanation moves NR4, so this holds under round fourteen's broad reading too),
        // so NR4 is still the layer's: Escape puts it back after RNNoise, its entry neighbour, and NR2's move stands.
        OtherInstanceSets("nr2", "rnnoise", "nr4", "spectral_capture");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        Toggle(f, "nr4", 2);
        Assert.Equal(new[] { "nr2", "rnnoise", "spectral_capture", "nr4" }, OnDisk());
        OtherInstanceSets("rnnoise", "spectral_capture", "nr4", "nr2");
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "rnnoise", "nr4", "spectral_capture", "nr2" }, OnDisk());
        Assert.Equal("audio.noise_layer.restored_kept_elsewhere", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void A_move_and_a_move_back_by_another_copy_between_two_looks_leave_the_claim_standing()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // The move back, decided: between two looks at the disk the two lists are the same, so nothing moved that
        // anyone could tell (as with a favourite taken out and put back exactly as it was). The claim stands, and
        // Escape puts NR2 back in its entry place with nothing said to stay changed.
        OtherInstanceSets("nr2", "rnnoise", "nr4", "spectral_capture");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        Toggle(f, "nr2", 2);
        OtherInstanceSets("nr2", "rnnoise", "nr4", "spectral_capture");     // another copy moves NR2 to the front
        OtherInstanceSets("rnnoise", "nr4", "spectral_capture", "nr2");     // and back
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "nr2", "rnnoise", "nr4", "spectral_capture" }, OnDisk());
        Assert.Equal("audio.noise_layer.restored", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void A_move_seen_before_another_copy_moved_it_back_has_already_ended_the_claim()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // The move back, the other half: when this instance looked at the disk between the two moves (the layer's
        // next favourite key), the first move ended the claim there, and moving it back does not give it back.
        // Escape leaves NR2 where the other copy last put it, takes the layer's DeepFilterNet 3 back out, and says
        // some settings stay changed.
        OtherInstanceSets("nr2", "rnnoise", "nr4", "spectral_capture");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        Toggle(f, "nr2", 2);           // rnnoise, nr4, spectral_capture, nr2
        OtherInstanceSets("nr2", "rnnoise", "nr4", "spectral_capture");     // another copy moves NR2 to the front
        f.Noise.ToggleFavourite("deepfilternet3", Layer);                    // a look: NR2's claim ends here
        OtherInstanceSets("rnnoise", "nr4", "spectral_capture", "nr2", "deepfilternet3");   // and moves it back
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "rnnoise", "nr4", "spectral_capture", "nr2" }, OnDisk());
        Assert.Equal("audio.noise_layer.restored_kept_elsewhere", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void This_instances_own_move_in_Settings_still_leaves_the_layers_claim_standing()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Only another copy's move ends a claim. Settings in this instance moves NR2, the layer's, past two
        // favourites and applies, reported as NativeMenuBar does: the claim stands, as before, and Escape puts NR2
        // back in its entry place. The next look must not read that move as another copy's.
        OtherInstanceSets("nr2", "rnnoise", "nr4", "spectral_capture");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        Toggle(f, "nr2", 2);           // rnnoise, nr4, spectral_capture, nr2
        var chosen = AudioOutputConfig.Load(_root);
        var atOpen = AudioOutputConfig.CopyNoiseFavourites(chosen.NoiseFavourites);
        var nr2 = chosen.NoiseFavourites.Single(x => x.EngineId == "nr2");
        chosen.NoiseFavourites.Remove(nr2);
        chosen.NoiseFavourites.Insert(1, nr2);                               // rnnoise, nr2, nr4, spectral_capture
        f.Noise.NoteFavouritesWrittenElsewhere(AudioOutputConfig.ApplySettingsFavourites(chosen, ref atOpen, f.Config, _root)!);
        f.Noise.ToggleFavourite("deepfilternet3", Layer);                    // a look after this instance's move
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "nr2", "rnnoise", "nr4", "spectral_capture" }, OnDisk());
        Assert.Equal("audio.noise_layer.restored", f.Noise.RestoreClosingKey(restored));
    }

    [Fact]
    public void Another_copys_one_step_move_of_a_neighbour_also_ends_the_claim_on_the_layers_favourite_it_swapped_with()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Repair round fourteen (Noel 2026-12-18, S1, "agreed with recommendation"): a swap of two neighbours is a
        // move of both. The layer takes NR2 out and puts it back (at the end); another copy moves Spectral capture
        // down one place, past NR2. Two lists cannot tell that from NR2 moving up one, so NR2's claim ends too, and
        // Escape leaves the list as that copy left it. This is the cost the ruling accepts: under round seven's
        // narrow reading Escape put NR2 back at the front.
        OtherInstanceSets("nr2", "rnnoise", "nr4", "spectral_capture");
        using var f = WiredFixture();
        var snap = f.Noise.TakeSnapshot();
        Toggle(f, "nr2", 2);           // rnnoise, nr4, spectral_capture, nr2
        OtherInstanceSets("rnnoise", "nr4", "nr2", "spectral_capture");     // another copy moves Spectral capture down one
        bool restored = f.Noise.RestoreSnapshot(snap, Layer);
        Assert.Equal(new[] { "rnnoise", "nr4", "nr2", "spectral_capture" }, OnDisk());
        Assert.True(f.Noise.LastRestoreKeptOutsideChanges);
        Assert.Equal("audio.noise_layer.restored_nothing_kept_elsewhere", f.Noise.RestoreClosingKey(restored));
    }

    [Theory]
    // before | after | moved (letters are favourites; a comma-free list is one letter each)
    [InlineData("abcd", "bcda", "a")]      // one moved past three: it alone
    [InlineData("abcd", "acbd", "bc")]     // two neighbours swapped: either could have moved, so both did (round seven: neither)
    [InlineData("ab", "ba", "ab")]         // the same with two favourites (round seven: neither)
    [InlineData("abcd", "bacd", "ab")]     // a one-place move up or down is a swap of neighbours (round seven: neither)
    [InlineData("abcde", "cdeab", "ab")]   // two moved together past three
    [InlineData("abcd", "dcba", "abcd")]   // reversed: every favourite is moved by some fewest-moves explanation (round seven: none)
    [InlineData("abcd", "badc", "abcd")]   // two separate swaps: all four (round seven: none)
    [InlineData("abcd", "cdab", "abcd")]   // two moved past two: either pair could be the one that moved (round seven: none)
    [InlineData("abcd", "acdb", "b")]      // one moved past two is still the only one: its neighbours keep their claims
    [InlineData("abcd", "abcd", "")]       // nothing moved
    [InlineData("abxcd", "bcad", "a")]     // a removal and an add beside it are not moves
    public void A_favourite_moved_when_some_fewest_moves_explanation_moves_it(string before, string after, string moved)
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        static List<NoiseFavourite> L(string s) => s.Select(c => new NoiseFavourite { EngineId = c.ToString() }).ToList();
        var got = NoiseController.MayHaveMoved(L(before), L(after)).Select(k => k.Engine).OrderBy(x => x);
        Assert.Equal(string.Concat(moved.OrderBy(c => c)), string.Concat(got));
        Assert.Equal(string.Concat(moved.OrderBy(c => c)), string.Concat(MayHaveMovedByHand(L(before), L(after)).OrderBy(x => x)));
    }

    [Fact]
    public void The_moved_rule_agrees_with_a_brute_force_reading_for_every_pair_of_orders_of_five()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        static IEnumerable<string> Orders(string s) => s.Length <= 1 ? new[] { s } : s.SelectMany((c, i) => Orders(s.Remove(i, 1)).Select(r => c + r));
        static List<NoiseFavourite> L(string s) => s.Select(c => new NoiseFavourite { EngineId = c.ToString() }).ToList();
        var orders = Orders("abcde").ToList();
        int ran = 0, wrong = 0;
        string? first = null;
        foreach (var before in orders)
            foreach (var after in orders)
            {
                ran++;
                var got = string.Concat(NoiseController.MayHaveMoved(L(before), L(after)).Select(k => k.Engine).OrderBy(x => x));
                var want = string.Concat(MayHaveMovedByHand(L(before), L(after)).OrderBy(x => x));
                if (got != want) { wrong++; first ??= before + " -> " + after + ": " + got + " not " + want; }
            }
        Assert.Equal(14400, ran);
        Assert.True(wrong == 0, wrong + " of " + ran + " pairs differ; first: " + first);
    }

    /// <summary>
    /// The broad reading of "the favourite another copy moved" (repair round fourteen, Noel 2026-12-18, S1), written
    /// out by brute force and apart from <c>NoiseController.MayHaveMoved</c>: of the favourites both lists hold, find
    /// every largest set that stands in the same order in both (the favourites a fewest-moves explanation leaves in
    /// place); a favourite moved when at least one of them leaves it out. (Round seven's narrow reading asked for
    /// none of them to hold it.)
    /// </summary>
    private static HashSet<string> MayHaveMovedByHand(IReadOnlyList<NoiseFavourite> before, IReadOnlyList<NoiseFavourite> after)
    {
        var a = before.Select(x => x.EngineId).Where(id => after.Any(y => y.EngineId == id)).ToList();
        var b = after.Select(x => x.EngineId).Where(a.Contains).ToList();
        int best = -1;
        var stayers = new List<HashSet<string>>();
        for (int mask = 0; mask < 1 << a.Count; mask++)
        {
            var kept = a.Where((_, i) => (mask & 1 << i) != 0).ToHashSet();
            if (!a.Where(kept.Contains).SequenceEqual(b.Where(kept.Contains))) continue;
            if (kept.Count > best) { best = kept.Count; stayers.Clear(); }
            if (kept.Count == best) stayers.Add(kept);
        }
        return a.Where(id => stayers.Any(s => !s.Contains(id))).ToHashSet();
    }

    // ── Repair round four: a generated sweep over every sequence of up to four layer toggles ──
    // The entry list is NR2 (named "Weak"), RNNoise, NR4, Spectral capture. The layer toggles NR2, NR4, Spectral
    // capture and DeepFilterNet 3 (which the entry list does not hold); it never touches RNNoise, so RNNoise is
    // always one favourite the layer does not own. Another instance's add is NVIDIA's.

    private static readonly string[] SweepToggles = { "nr2", "nr4", "spectral_capture", "deepfilternet3" };

    private static List<NoiseFavourite> SweepEntry() => new()
    {
        new() { EngineId = "nr2", Name = "Weak" }, new() { EngineId = "rnnoise" }, new() { EngineId = "nr4" }, new() { EngineId = "spectral_capture" },
    };

    /// <summary>Every sequence of toggles over <paramref name="alphabet"/> symbols, of length 0 to <paramref name="longest"/>.</summary>
    private static IEnumerable<int[]> Sequences(int alphabet, int longest)
    {
        for (int length = 0; length <= longest; length++)
        {
            int count = (int)Math.Pow(alphabet, length);
            for (int n = 0; n < count; n++)
            {
                var seq = new int[length];
                for (int i = 0, rest = n; i < length; i++, rest /= alphabet) seq[i] = rest % alphabet;
                yield return seq;
            }
        }
    }

    private static string Show(int[] seq) => seq.Length == 0 ? "(no toggles)" : string.Join(" ", seq.Select(i => SweepToggles[i]));

    /// <summary>
    /// The shared list in memory, written by exactly the rule <see cref="AudioOutputConfig.WriteNoiseFavourites"/>
    /// applies to the file (the merge, and the list before and after), so the interleaved sweep's thousands of
    /// sequences need no file. The sweep with no outside write runs against the real file.
    /// </summary>
    private sealed class SharedListInMemory
    {
        public List<NoiseFavourite> List { get; set; } = new();

        public NoiseFavouritesWrite Write(IReadOnlyList<NoiseFavourite> before, IReadOnlyList<NoiseFavourite> after)
        {
            var was = AudioOutputConfig.CopyNoiseFavourites(List);
            if (NoiseFavouritesMerge.Same(before, after)) return new NoiseFavouritesWrite(was, AudioOutputConfig.CopyNoiseFavourites(was));
            List = NoiseFavouritesMerge.Merge(before, after, List);
            return new NoiseFavouritesWrite(was, AudioOutputConfig.CopyNoiseFavourites(List));
        }
    }

    /// <summary>
    /// The kinds of another instance's write. <see cref="Move"/> moves RNNoise, which the layer never touches;
    /// <see cref="MoveLayers"/> (repair round seven, S1) moves one of the layer's own favourites, the first it toggled
    /// that the list holds, by the same rule, or RNNoise when the list holds none of them yet.
    /// </summary>
    private enum OutsideWrite { Add, Remove, Rename, Move, MoveLayers }

    /// <summary>
    /// Another instance's write onto the shared list: its whole view, with one change. <paramref name="layerToggled"/>
    /// is what the layer has toggled so far, in order (for <see cref="OutsideWrite.MoveLayers"/>).
    /// </summary>
    private static void ApplyOutside(SharedListInMemory shelf, OutsideWrite kind, IEnumerable<string> layerToggled)
    {
        var view = AudioOutputConfig.CopyNoiseFavourites(shelf.List);
        var want = AudioOutputConfig.CopyNoiseFavourites(view);
        int u = want.FindIndex(x => x.EngineId == "rnnoise");
        switch (kind)
        {
            case OutsideWrite.Add: want.Add(new NoiseFavourite { EngineId = "nvidia_afx" }); break;
            case OutsideWrite.Remove: want.RemoveAt(u); break;
            case OutsideWrite.Rename: want[u].Name = "Other"; break;
            case OutsideWrite.Move:
            case OutsideWrite.MoveLayers:
                // RNNoise (or, for MoveLayers, the layer's first toggled favourite the list holds) to the front, or
                // to the end when it is already first: order only. From second place that is a swap of neighbours.
                int m = kind == OutsideWrite.Move ? u
                    : layerToggled.Select(id => want.FindIndex(x => x.EngineId == id)).Where(i => i >= 0).DefaultIfEmpty(u).First();
                var r = want[m];
                want.RemoveAt(m);
                if (m == 0) want.Add(r); else want.Insert(0, r);
                break;
        }
        shelf.Write(view, want);
    }

    private static bool KeptKey(string key) => key is "audio.noise_layer.restored_kept_elsewhere" or "audio.noise_layer.restored_nothing_kept_elsewhere";

    [Fact]
    public void Escape_puts_back_the_entry_list_exactly_after_every_sequence_of_up_to_four_layer_toggles()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // One instance, the real file, no other writer: whatever the layer did, in whatever order, Escape leaves
        // the entry list exactly, names and order, and never says some settings stay changed.
        var entry = SweepEntry();
        var failures = new List<string>();
        int ran = 0;
        using var f = WiredFixture();
        foreach (var seq in Sequences(SweepToggles.Length, 4))
        {
            Assert.NotNull(AudioOutputConfig.WriteNoiseFavourites(_root, AudioOutputConfig.Load(_root).NoiseFavourites, entry));
            var snap = f.Noise.TakeSnapshot();
            foreach (var i in seq) f.Noise.ToggleFavourite(SweepToggles[i], Layer);
            var atEscape = AudioOutputConfig.Load(_root).NoiseFavourites;
            bool restored = f.Noise.RestoreSnapshot(snap, Layer);
            f.Noise.EndSnapshot();
            ran++;
            var disk = AudioOutputConfig.Load(_root).NoiseFavourites;
            string closing = f.Noise.RestoreClosingKey(restored);
            if (!NoiseFavouritesMerge.Same(disk, entry) || !NoiseFavouritesMerge.Same(f.Config.NoiseFavourites, entry) || KeptKey(closing))
                failures.Add(Show(seq) + " -> " + string.Join(", ", Ids(disk)) + " / " + closing);
            // A positive control for the interleaved sweep's placement oracle: with no other writer, it must give
            // the entry list too.
            if (!NoiseFavouritesMerge.Same(RuledRestore(atEscape, entry, Toggled(seq)), entry))
                failures.Add(Show(seq) + ": the placement oracle does not give the entry list");
        }
        Assert.Equal(341, ran);
        Assert.True(failures.Count == 0, failures.Count + " of " + ran + " sequences failed; first: " + string.Join(" | ", failures.Take(5)));
    }

    [Fact]
    public void Escape_keeps_another_instances_add_removal_rename_or_move_made_anywhere_among_up_to_four_layer_toggles()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        // Every sequence of up to four layer toggles, with one write by another instance at every point among
        // them, of each kind. The layer's own favourites go back to the entry list; the other instance's change
        // stands; and the notice says settings stay changed exactly when the list on disk is not the entry list.
        // Repair round seven (S1): a fifth kind, another instance moving one of the layer's own favourites. Which
        // favourites are still the layer's at Escape comes from the brute-force reading (MayHaveMovedByHand, the
        // broad reading since repair round fourteen): every one it toggled, less any it toggled before the outside
        // write that the write may have moved, unless it toggled that one again afterwards.
        var entry = SweepEntry();
        var shelf = new SharedListInMemory();
        var failures = new List<string>();
        int ran = 0, placement = 0, claimsEnded = 0, swapsEnded = 0, claimsKept = 0, neighboursEnded = 0;
        using var f = new NoiseFixture();
        f.Noise.PersistFavourites = shelf.Write;
        foreach (OutsideWrite kind in Enum.GetValues<OutsideWrite>())
            foreach (var seq in Sequences(SweepToggles.Length, 4))
                for (int at = 0; at <= seq.Length; at++)
                {
                    shelf.List = AudioOutputConfig.CopyNoiseFavourites(entry);
                    var snap = f.Noise.TakeSnapshot();
                    List<NoiseFavourite>? outsideLeft = null, outsideFound = null;
                    var toggledBefore = seq.Take(at).Select(i => SweepToggles[i]).Distinct().ToList();
                    for (int i = 0; i <= seq.Length; i++)
                    {
                        if (i == at)
                        {
                            outsideFound = AudioOutputConfig.CopyNoiseFavourites(shelf.List);
                            ApplyOutside(shelf, kind, toggledBefore);
                            outsideLeft = AudioOutputConfig.CopyNoiseFavourites(shelf.List);
                        }
                        if (i < seq.Length) f.Noise.ToggleFavourite(SweepToggles[seq[i]], Layer);
                    }
                    var atEscape = AudioOutputConfig.CopyNoiseFavourites(shelf.List);
                    bool restored = f.Noise.RestoreSnapshot(snap, Layer);
                    f.Noise.EndSnapshot();
                    ran++;
                    var disk = shelf.List;
                    string closing = f.Noise.RestoreClosingKey(restored);
                    var ended = MayHaveMovedByHand(outsideFound!, outsideLeft!).Intersect(toggledBefore).ToHashSet();
                    var owned = toggledBefore.Except(ended).Concat(seq.Skip(at).Select(i => SweepToggles[i])).ToHashSet();
                    string? wrong = null;
                    var swap = NeighbourSwap(outsideFound!, outsideLeft!);
                    // Narrowness: a move of RNNoise, which the layer never owns, ends a claim on another favourite
                    // only when it was a swap of neighbours, and then only on the neighbour it swapped with.
                    if (kind == OutsideWrite.Move && ended.Any(id => swap is not { } p || (p.A != "rnnoise" && p.B != "rnnoise") || (id != p.A && id != p.B)))
                        wrong = "a move of RNNoise moved " + string.Join(", ", ended);
                    // The ruling's cost, reached: RNNoise swapped with a neighbour the layer owns ends that claim too.
                    if (kind == OutsideWrite.Move && ended.Count > 0) neighboursEnded++;
                    if (kind == OutsideWrite.MoveLayers)
                    {
                        if (ended.Count > 0) claimsEnded++;
                        // The swap rule's own side: a one-step move, which round seven's narrow reading said ended nothing.
                        if (ended.Count > 0 && swap != null) swapsEnded++;
                        // The other side: a favourite of the layer's that the list held kept its claim, though the move
                        // shifted its place.
                        if (toggledBefore.Any(id => !ended.Contains(id) && outsideFound!.Any(x => x.EngineId == id))) claimsKept++;
                    }
                    wrong ??= SweepVerdict(kind, owned, entry, outsideLeft!, disk, closing);
                    if (wrong == null && !NoiseFavouritesMerge.Same(f.Config.NoiseFavourites, disk)) wrong = "this copy is not the list on disk";
                    // Repair round five, Step 3 (Codex's fourth recheck): the exact list, every favourite in its place,
                    // from the ruled rule written out separately below. Every favourite the layer still owns at Escape
                    // goes back; since repair round seven, one another instance moved is no longer the layer's.
                    var expected = RuledRestore(atEscape, entry, owned);
                    if (wrong == null && !NoiseFavouritesMerge.Same(disk, expected))
                    {
                        wrong = "exact placement, expected " + string.Join(", ", Ids(expected));
                        placement++;
                    }
                    if (wrong != null)
                        failures.Add(kind + " after " + at + ": " + Show(seq) + " -> " + string.Join(", ", Ids(disk)) + " / " + closing + " (" + wrong + ")");
                }
        Assert.Equal(5 * 1593, ran);
        Assert.True(failures.Count == 0, failures.Count + " of " + ran + " sequences failed (" + placement + " on exact placement alone); first: "
                                         + string.Join(" | ", failures.Take(5)));
        // The fifth kind reaches both sides of the rule: claims a move ended (among them, swaps of neighbours,
        // which round seven's narrow reading left standing), and claims on the layer's other favourites that a move
        // shifted and did not end.
        // And the swap rule's cost: a swap of RNNoise with one of the layer's favourites ends that favourite's claim.
        Assert.True(claimsEnded > 0 && swapsEnded > 0 && claimsKept > 0 && neighboursEnded > 0,
            "claims ended " + claimsEnded + ", by a swap " + swapsEnded + ", claims kept " + claimsKept + ", neighbours ended " + neighboursEnded);
        _output.WriteLine("Interleaved sweep: " + ran + " cases; the layer's own favourite moved: " + claimsEnded + " ended a claim ("
                          + swapsEnded + " of them swaps of neighbours), " + claimsKept + " left another of the layer's claims standing; "
                          + neighboursEnded + " swaps of RNNoise ended the claim on the layer's neighbour");
    }

    /// <summary>
    /// The two favourites another instance's write swapped, when its whole change, of the favourites both lists hold,
    /// is one swap of neighbours (one Move up or Move down); otherwise null.
    /// </summary>
    private static (string A, string B)? NeighbourSwap(IReadOnlyList<NoiseFavourite> before, IReadOnlyList<NoiseFavourite> after)
    {
        var a = before.Select(x => x.EngineId).Where(id => after.Any(y => y.EngineId == id)).ToList();
        var b = after.Select(x => x.EngineId).Where(a.Contains).ToList();
        for (int i = 0; i + 1 < a.Count; i++)
        {
            var swapped = a.ToList();
            (swapped[i], swapped[i + 1]) = (swapped[i + 1], swapped[i]);
            if (swapped.SequenceEqual(b)) return (a[i], a[i + 1]);
        }
        return null;
    }

    /// <summary>The favourites a sequence of layer toggles touched.</summary>
    private static HashSet<string> Toggled(int[] seq) => seq.Select(i => SweepToggles[i]).ToHashSet();

    /// <summary>
    /// What Escape must leave, by the ruled rule (Noel 2026-12-16 16:14), written out plainly and apart from
    /// <c>NoiseController.PutBackFromEntry</c> so that the sweep can compare the two. Start from the list on disk at
    /// Escape with the layer's favourites taken out. Then, in the entry list's order, put back each of the layer's
    /// favourites the entry list held, with its entry name: after the nearest favourite before it in the entry list
    /// that is already in the result; if there is none, before the nearest favourite after it in the entry list that
    /// is in the result; if there is none, at the front. The layer's favourites the entry list lacked stay out.
    /// Every other favourite keeps its name and its place on disk.
    /// </summary>
    private static List<NoiseFavourite> RuledRestore(IEnumerable<NoiseFavourite> diskAtEscape, List<NoiseFavourite> entry, HashSet<string> layers)
    {
        static NoiseFavourite Clone(NoiseFavourite x) => new() { EngineId = x.EngineId, Model = x.Model, Name = x.Name };
        var result = diskAtEscape.Where(x => !layers.Contains(x.EngineId)).Select(Clone).ToList();
        int Where(string id) => result.FindIndex(x => x.EngineId == id);
        for (int e = 0; e < entry.Count; e++)
        {
            if (!layers.Contains(entry[e].EngineId)) continue;
            int position = -1;
            for (int before = e - 1; before >= 0 && position < 0; before--)
                if (Where(entry[before].EngineId) is int found && found >= 0) position = found + 1;
            for (int after = e + 1; after < entry.Count && position < 0; after++)
                if (Where(entry[after].EngineId) is int found && found >= 0) position = found;
            if (position < 0) position = 0;
            result.Insert(position, Clone(entry[e]));
        }
        return result;
    }

    /// <summary>What is wrong with one interleaved sequence's result, or null. <paramref name="owned"/> is what the layer still owns at Escape.</summary>
    private static string? SweepVerdict(OutsideWrite kind, HashSet<string> owned, List<NoiseFavourite> entry, List<NoiseFavourite> outsideLeft,
                                        List<NoiseFavourite> disk, string closing)
    {
        // The notice follows the list on disk against the entry list, with order.
        if (KeptKey(closing) == NoiseFavouritesMerge.Same(disk, entry)) return "the notice";
        List<NoiseFavourite> expected;
        switch (kind)
        {
            case OutsideWrite.Add:
                expected = AudioOutputConfig.CopyNoiseFavourites(entry);
                expected.Add(new NoiseFavourite { EngineId = "nvidia_afx" });
                return NoiseFavouritesMerge.Same(disk, expected) ? null : "the add";
            case OutsideWrite.Remove:
                expected = entry.Where(x => x.EngineId != "rnnoise").ToList();
                return NoiseFavouritesMerge.Same(disk, expected) ? null : "the removal";
            case OutsideWrite.Rename:
                expected = AudioOutputConfig.CopyNoiseFavourites(entry);
                expected.Single(x => x.EngineId == "rnnoise").Name = "Other";
                return NoiseFavouritesMerge.Same(disk, expected) ? null : "the rename";
            default:
                // Order only. Every favourite the layer still owns is back as the entry list held it (DeepFilterNet 3,
                // which it does not hold, is out); and every other favourite, including one of the layer's that the
                // other instance moved (repair round seven, S1), stands as and in the order the other instance left it.
                foreach (var id in owned)
                {
                    var was = entry.FirstOrDefault(x => x.EngineId == id);
                    var now = disk.FirstOrDefault(x => x.EngineId == id);
                    if ((was == null) != (now == null) || (was != null && was.Name != now!.Name)) return "the layer's " + id;
                }
                var untouchedNow = disk.Where(x => !owned.Contains(x.EngineId)).ToList();
                var untouchedLeft = outsideLeft.Where(x => !owned.Contains(x.EngineId)).ToList();
                return NoiseFavouritesMerge.Same(untouchedNow, untouchedLeft) ? null : "the move";
        }
    }
}
