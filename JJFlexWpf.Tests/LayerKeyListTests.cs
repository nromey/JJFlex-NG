using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;
using Answer = JJFlexWpf.LayerKeyList.Answer;

namespace JJFlexWpf.Tests;

/// <summary>
/// A layer's key list works the layer (#158, #1544, #1552; ruled by Noel
/// 2026-12-27 10:46 to 13:04): the layer's keys and Enter act from the list
/// and leave it open, the rows are named, grouped and carry each switch's
/// state, the page keys move by ten and by group, Ctrl+F1 explains a row, and
/// "layer active" is the last thing said when the list closes.
/// </summary>
/// <remarks>
/// Windowless: H is pressed down the operator's own road and stopped at
/// <see cref="KeyLayerHelp.PresentationSink"/>, which hands over the same
/// <see cref="LayerKeyList"/> the window draws and sends every key to. What the
/// window adds (focus, UI Automation groups) is
/// <see cref="LayerKeyListWindowTests"/>.
/// </remarks>
public sealed class LayerKeyListTests : IDisposable
{
    private readonly FlexBase _rig;
    private readonly NoiseFixture _noise;
    private readonly VerbosityLevel _verbosityBefore;
    private readonly List<string> _said = new();
    private KeyLayerHelp.HelpPresentation? _presented;

    public LayerKeyListTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        _rig = new FlexBase(new FlexBase.OpenParms { ProgramName = "JJFlexTests" });
        _noise = new NoiseFixture();
        _verbosityBefore = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
        KeyCommands.NoiseLayerGateOverride = _ => CapabilityBlock.None;
        KeyLayerHelp.PresentationSink = model => _presented = model;
    }

    public void Dispose()
    {
        KeyLayerHelp.PresentationSink = null;
        KeyCommands.NoiseLayerGateOverride = null;
        ScreenReaderOutput.CurrentVerbosity = _verbosityBefore;
        _noise.Dispose();
        _rig.Dispose();
    }

    private KeyCommands Commands() => new(new KeyCommandContext
    {
        GetRigControl = () => _rig,
        GetPower = () => true,
    }, setDefault: true);

    private LayerKeyList PressH(KeyCommands commands)
    {
        _presented = null;
        Assert.True(commands.DoCommand(Keys.H));
        var list = _presented?.List;
        Assert.NotNull(list);
        list!.Say = _said.Add;
        return list;
    }

    private (KeyCommands Commands, LayerKeyList List) NoiseList()
    {
        var commands = Commands();
        commands.EnterNoiseLayer(_noise.Noise);
        return (commands, PressH(commands));
    }

    private static int RowNamed(LayerKeyList list, string name)
        => list.Rows.Select((r, i) => (r, i)).Single(x => x.r.Name == name).i;

    // ── A layer's key and Enter act ──

    [Fact]
    public void Enter_on_Standard_NR_switches_it_says_so_once_and_leaves_the_list_open()
    {
        var (commands, list) = NoiseList();
        list.Index = RowNamed(list, "Standard NR");
        Assert.Equal("Standard NR, off, N", list.Rows[list.Index].Text);
        _noise.Spoken.Clear();

        Assert.Equal(Answer.Handled, list.Press(Keys.Return));

        Assert.True(_noise.Noise.IsOn("radio_nr"));
        Assert.Single(_noise.Spoken.Said);
        Assert.Empty(_said);   // the layer says the result; the list adds nothing
        Assert.NotNull(commands.LiveValueLayer);
        Assert.Equal("Standard NR, on, N", list.Rows[list.Index].Text);
    }

    /// <summary>
    /// #1316: the row's key is the layer's key, so Enter on the row and the key
    /// itself, with Shift or without, all add a band.
    /// </summary>
    [Fact]
    public void Enter_on_Add_an_equaliser_band_adds_one_as_the_equals_key_does()
    {
        var (_, list) = NoiseList();
        int Bands() => _noise.Noise.EqualizerSetup(DenoiseDirection.Receive).Bands.Count;
        list.Index = RowNamed(list, Lexicon.Get("leader.help.name.noise_band_add"));
        Assert.Equal("=", list.Rows[list.Index].KeyText);
        Assert.Equal(NoiseLayerKeys.AddBandKey, list.Rows[list.Index].Chord);

        Assert.Equal(Answer.Handled, list.Press(Keys.Return));
        Assert.Equal(1, Bands());
        Assert.Empty(_said);
        Assert.Equal(Answer.Handled, list.Press(Keys.Oemplus));
        Assert.Equal(Answer.Handled, list.Press(Keys.Oemplus | Keys.Shift));
        Assert.Equal(3, Bands());
    }

    [Fact]
    public void The_plain_letter_acts_from_any_row_and_moves_nothing()
    {
        var (commands, list) = NoiseList();
        int at = RowNamed(list, "Standard NR");
        list.Index = at;

        // "pressing l to find legacy nr if it jumps to the list should jsut
        // freaking toggle it" (Noel, 2026-12-27 10:54).
        Assert.Equal(Answer.Handled, list.Press(Keys.L));

        Assert.True(_noise.Noise.IsOn("radio_nrl"));
        Assert.Equal(at, list.Index);
        Assert.NotNull(commands.LiveValueLayer);
        Assert.Equal("Legacy NR, on, L", list.Rows[RowNamed(list, "Legacy NR")].Text);

        Assert.Equal(Answer.Handled, list.Press(Keys.L));
        Assert.False(_noise.Noise.IsOn("radio_nrl"));
    }

    [Fact]
    public void The_row_you_are_on_keeps_its_spoken_name_until_you_leave_it()
    {
        // A reader speaks a rename of the row it is on, and the layer has just
        // said the result; the row reads right when the operator comes back.
        var (_, list) = NoiseList();
        int at = RowNamed(list, "Standard NR");
        list.Index = at;
        list.Press(Keys.Return);
        Assert.Equal("Standard NR, off, N", list.Rows[at].SpokenText);

        list.Press(Keys.Up);
        list.Press(Keys.Down);
        Assert.Equal(at, list.Index);
        Assert.Equal("Standard NR, on, N", list.Rows[at].SpokenText);
    }

    [Fact]
    public void A_Shift_Alt_key_the_layer_binds_acts_and_another_Alt_chord_is_the_windows()
    {
        var (_, list) = NoiseList();
        Assert.Equal(Answer.Handled, list.Press(NoiseLayerKeys.LegacyAutoNotchKey));
        Assert.True(_noise.Noise.IsOn("radio_anfl"));
        Assert.Equal(Answer.LeaveAlone, list.Press(Keys.C | Keys.Alt));   // Close
        Assert.Equal(Answer.LeaveAlone, list.Press(Keys.X | Keys.Alt));   // Explore
        Assert.Equal(Answer.Close, list.Press(Keys.J | Keys.Control));
    }

    [Fact]
    public void The_audio_layers_switches_say_their_state_and_its_letters_pick()
    {
        var commands = Commands();
        commands.EnterAudioLayer(onPan: false);
        var list = PressH(commands);
        Assert.Equal(Answer.Handled, list.Press(Keys.M));
        Assert.Equal(Keys.M, commands.LiveValueLayer!.CurrentTarget!.SelectKey);
        foreach (string key in new[] { "Ctrl+M", "Ctrl+P", "Ctrl+B", "Ctrl+C", "Ctrl+S" })
        {
            var row = list.Rows.Single(r => r.KeyText == key);
            Assert.True(row.Text.Contains(", on, ") || row.Text.Contains(", off, "), row.Text);
        }
    }

    // ── What the list keeps ──

    [Fact]
    public void The_keys_the_list_keeps_never_reach_the_layer()
    {
        var (commands, list) = NoiseList();
        _noise.Noise.Toggle("radio_nr", "test");
        _noise.Radio.Writes.Clear();
        foreach (var k in new[] { Keys.Up, Keys.Down, Keys.Home, Keys.End, Keys.PageUp, Keys.PageDown,
                                  Keys.PageUp | Keys.Control, Keys.PageDown | Keys.Control, Keys.F1 | Keys.Control })
            Assert.NotEqual(Answer.LeaveAlone, list.Press(k));
        foreach (var k in new[] { Keys.Tab, Keys.Tab | Keys.Shift, Keys.Escape })
            Assert.Equal(Answer.LeaveAlone, list.Press(k));
        Assert.Empty(_noise.Radio.Writes);
        Assert.NotNull(commands.LiveValueLayer);
    }

    [Fact]
    public void Enter_on_a_range_or_a_key_the_list_keeps_names_the_key_and_runs_nothing()
    {
        var (commands, list) = NoiseList();
        foreach (string key in new[] { "Shift+A through Shift+H", "Up / Down", "Enter", "Escape", "Tab / Shift+Tab" })
        {
            _said.Clear();
            list.Index = list.Rows.Select((r, i) => (r, i)).Single(x => x.r.KeyText == key).i;
            Assert.Equal(Answer.Handled, list.Press(Keys.Return));
            Assert.Contains(key, Assert.Single(_said));
            Assert.Contains("Noise layer", _said[0]);
        }
        Assert.NotNull(commands.LiveValueLayer);
    }

    [Fact]
    public void The_rows_of_kept_keys_say_to_use_them_in_the_layer()
    {
        var (_, list) = NoiseList();
        string words = Lexicon.Get("leader.help.list.row_in_layer", ("name", ""), ("key", ""));
        foreach (string key in new[] { "Up / Down", "Tab / Shift+Tab", "Home / End", "Enter", "Escape" })
            Assert.EndsWith(words.TrimStart(' ', ','), list.Rows.Single(r => r.KeyText == key).Text);
        Assert.False(list.Rows.Single(r => r.KeyText == "Left / Right").UseInLayer);
    }

    [Fact]
    public void H_and_the_question_mark_open_no_second_list()
    {
        var (_, list) = NoiseList();
        _presented = null;
        Assert.Equal(Answer.Handled, list.Press(Keys.H));
        Assert.Null(_presented);
        Assert.Equal(list.HowItWorks, Assert.Single(_said));
        Assert.Equal(Answer.CloseToExplorer, list.Press(Keys.Oem2 | Keys.Shift));
        Assert.Null(_presented);
    }

    // ── Moving ──

    [Fact]
    public void Page_Down_moves_ten_rows_and_Page_Up_back()
    {
        var (_, list) = NoiseList();
        Assert.Equal(Answer.Move, list.Press(Keys.PageDown));
        Assert.Equal(10, list.Index);
        list.Press(Keys.PageDown);
        Assert.Equal(20, list.Index);
        list.Press(Keys.PageUp);
        Assert.Equal(10, list.Index);
        list.Press(Keys.PageUp);
        Assert.Equal(0, list.Index);
        Assert.Equal(Answer.Handled, list.Press(Keys.PageUp));
        list.Press(Keys.End);
        Assert.Equal(list.Rows.Count - 1, list.Index);
    }

    [Fact]
    public void Ctrl_Page_Down_and_Up_land_on_a_groups_first_row()
    {
        var (_, list) = NoiseList();
        var starts = list.Rows.Select((r, i) => (r, i))
            .Where(x => x.i == 0 || list.Rows[x.i - 1].GroupId != x.r.GroupId).Select(x => x.i).ToList();
        Assert.True(starts.Count >= 4, "the noise layer has " + starts.Count + " groups");
        foreach (int start in starts.Skip(1))
        {
            Assert.Equal(Answer.Move, list.Press(Keys.PageDown | Keys.Control));
            Assert.Equal(start, list.Index);
        }
        Assert.Equal(Answer.Handled, list.Press(Keys.PageDown | Keys.Control));
        list.Press(Keys.Down);   // off the first row, so "previous" is shown not to mean "this one"
        foreach (int start in starts.AsEnumerable().Reverse().Skip(1))
        {
            Assert.Equal(Answer.Move, list.Press(Keys.PageUp | Keys.Control));
            Assert.Equal(start, list.Index);
        }
    }

    // ── What a row says ──

    public static IEnumerable<object[]> EveryList() => new[]
    {
        KeyLayerHelp.LeaderContext, KeyInventory.AudioLayerContext, KeyInventory.FilterLayerContext,
        KeyInventory.NoiseLayerContext, KeyInventory.TuningLayerContext, KeyInventory.BandLayerContext,
        KeyInventory.ModeLayerContext,
    }.Select(c => new object[] { c });

    [Theory]
    [MemberData(nameof(EveryList))]
    public void Every_list_is_in_groups_alphabetical_and_every_row_explains_itself(string context)
    {
        var list = KeyLayerHelp.Prepare(context).List!;
        list.Say = _said.Add;
        Assert.Equal(KeyLayerHelp.Rows(context).Count, list.KeyCount);

        var groups = list.Rows.Select(r => r.GroupId).ToList();
        Assert.Equal(groups.Distinct().Count(), groups.Where((g, i) => i == 0 || groups[i - 1] != g).Count());
        Assert.Equal("help", context == KeyLayerHelp.LeaderContext ? "help" : groups[^1]);
        foreach (var group in list.Rows.GroupBy(r => r.GroupId))
        {
            Assert.False(string.IsNullOrWhiteSpace(group.First().GroupName));
            var names = group.Select(r => r.Name).ToList();
            Assert.Equal(names.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase), names);
        }

        for (int i = 0; i < list.Rows.Count; i++)
        {
            _said.Clear();
            list.Index = i;
            Assert.StartsWith(list.Rows[i].Name, list.Rows[i].Text);
            Assert.Equal(Answer.Handled, list.Press(Keys.F1 | Keys.Control));
            Assert.False(string.IsNullOrWhiteSpace(Assert.Single(_said)), list.Rows[i].Text);
            Assert.False(Lexicon.LooksLikeKey(_said[0]), _said[0]);
        }
    }

    [Fact]
    public void No_row_starts_with_a_verb()
    {
        // Noel, 2026-12-27 13:04: "of course I wouldn't want to put the verbs
        // first".
        var verbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Add", "Adjust", "Arm", "Capture", "Close", "Copy", "Enter", "Go", "Jump", "Keep", "List", "Mute", "Open",
            "Place", "Put", "Read", "Re-send", "Remove", "Return", "Round", "Run", "Say", "Send", "Set", "Slide", "Speak",
            "Start", "Switch", "Switches", "Toggle", "Tune", "Turn", "Walk", "Widen", "Work",
        };
        foreach (string context in EveryList().Select(c => (string)c[0]))
        {
            foreach (var row in KeyLayerHelp.Prepare(context).List!.Rows)
                Assert.False(verbs.Contains(row.Name.Split(' ', ',')[0]), context + ": " + row.Text);
        }
    }

    [Fact]
    public void Ctrl_F1_on_a_noise_engine_reads_the_engines_own_entry()
    {
        var (_, list) = NoiseList();
        foreach (string id in NoiseLayerKeys.EngineKeys.Values)
            Assert.Contains(list.Rows, r => r.Explanation == Lexicon.Get($"audio.noise_help.engine.{id}"));
    }

    [Fact]
    public void Ctrl_F1_again_on_a_row_reads_what_its_engine_group_has_in_common()
    {
        var (_, list) = NoiseList();
        foreach (var (engine, group) in new[] { ("Standard NR", "radio"), ("NR4", "spectral"), ("RNNoise", "neural") })
        {
            list.Index = RowNamed(list, engine);
            _said.Clear();
            for (int i = 0; i < 3; i++) list.Press(Keys.F1 | Keys.Control);
            string row = list.Rows[list.Index].Explanation;
            Assert.Equal(new[] { row, Lexicon.Get($"audio.noise_help.group.{group}.detail"), row }, _said);
            list.Press(Keys.Down);
        }
    }

    [Fact]
    public void A_computer_engine_is_selected_or_unselected_and_a_choice_not_running_yet_says_so()
    {
        var (_, list) = NoiseList();
        string Row(string name) => list.Rows[RowNamed(list, name)].Text;
        Assert.Equal("NR4, unselected, Ctrl+4", Row("NR4"));
        Assert.Equal("NVIDIA noise reduction, unselected, Ctrl+G", Row("NVIDIA noise reduction"));
        using (var older = new NoiseFixture(nvidiaNotBuilt: true))
        {
            var other = Commands();
            other.EnterNoiseLayer(older.Noise);
            var without = PressH(other);
            Assert.Equal("NVIDIA noise reduction, unavailable in this version, Ctrl+G", without.Rows[RowNamed(without, "NVIDIA noise reduction")].Text);
        }

        list.Press(Keys.D4 | Keys.Control);
        list.Press(Keys.D2 | Keys.Control);
        Assert.Equal("NR4, unselected, Ctrl+4", Row("NR4"));   // NR2 took its place
        // Nothing has run in this rig, so today's words for that, not "selected".
        Assert.Equal(Lexicon.Get("audio.noise_surface.active.waiting", ScreenReaderOutput.CurrentVerbosity, ("engine", "NR2")) + ", Ctrl+2", Row("NR2"));
        Assert.Contains(Lexicon.Get("audio.noise_surface.active.waiting", ScreenReaderOutput.CurrentVerbosity, ("engine", "NR2")), _noise.Noise.ActiveSummary());
    }

    [Fact]
    public void The_closing_sentence_is_a_row_and_not_a_key()
    {
        KeyCommands.NoiseLayerGateOverride = c => c == RadioCapability.NoiseReductionNeural
            ? CapabilityBlock.Hardware : CapabilityBlock.None;
        var (_, list) = NoiseList();
        Assert.Equal(_presented!.ClosingLine, list.Rows[^1].Text);
        Assert.Equal(list.Rows.Count - 1, list.KeyCount);
        Assert.Equal(KeyLayerHelp.ListTitle(KeyInventory.NoiseLayerContext, list.KeyCount), _presented.Title);
    }

    // ── The JJ key's own list ──

    [Fact]
    public void The_JJ_keys_own_list_names_the_key_and_runs_nothing()
    {
        var list = KeyLayerHelp.Prepare(KeyLayerHelp.LeaderContext).List!;
        list.Say = _said.Add;
        Assert.False(list.RunsKeys);
        list.Index = list.Rows.Select((r, i) => (r, i)).Single(x => x.r.KeyText == "Ctrl+G").i;   // the test tone
        Assert.Equal(Answer.Handled, list.Press(Keys.Return));
        Assert.Contains("Ctrl+G", Assert.Single(_said));
        Assert.Equal(Answer.LeaveAlone, list.Press(Keys.G | Keys.Control));
        Assert.Equal(Answer.LeaveAlone, list.Press(Keys.V));
    }

    // ── The layer behind it ──

    [Fact]
    public void The_layer_says_it_is_active_last_when_its_list_closes()
    {
        var commands = Commands();
        commands.EnterAudioLayer(onPan: false);
        Assert.NotNull(commands.LiveValueLayer);
        KeyLayerHelp.PresentationSink = _ => ScreenReaderOutput.Speak("the list closed", VerbosityLevel.Critical, true);

        Assert.True(commands.DoCommand(Keys.H));

        Assert.Equal(Lexicon.Get("leader.help.layer_active", ("layer", "Audio layer")),
            ScreenReaderOutput.RecentMessages.FirstOrDefault());
        Assert.NotNull(commands.LiveValueLayer);
    }

    [Fact]
    public void A_layer_that_ended_behind_its_list_says_nothing_and_takes_the_list_with_it()
    {
        var (commands, list) = NoiseList();
        commands.LiveValueLayer!.Drop();
        Assert.Equal(Answer.Close, list.Press(Keys.L));
        Assert.False(_noise.Noise.IsOn("radio_nrl"));
    }

    [Fact]
    public void The_JJ_key_closes_the_list_and_arms_the_next_layer()
    {
        var (commands, list) = NoiseList();
        Assert.Equal(Answer.Close, list.Press(Keys.J | Keys.Control));
        Assert.Null(commands.LiveValueLayer);
        Assert.True(commands.DoCommand(Keys.A));
        Assert.Contains(commands.LiveValueLayer!.Targets, t => t.Id == "mic");
    }
}
