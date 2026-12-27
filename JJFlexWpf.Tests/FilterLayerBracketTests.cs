using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// The filter layer's bracket keys (#778; Noel, 2026-10-21 06:37: brackets move
/// a filter only in the layer that is about filters). The real key handler over
/// the real layer engine, with plain numbers for the two filters.
/// </summary>
/// <remarks>
/// Windowless: every test asserts it. Nothing audible: the layer has no cues
/// here and <see cref="QuietRun"/> silences the held-edge tones.
/// </remarks>
public sealed class FilterLayerBracketTests : IDisposable
{
    private readonly VerbosityLevel _before = ScreenReaderOutput.CurrentVerbosity;
    private readonly Dictionary<string, (int Low, int High)> _filter = new() { ["rx"] = (100, 2800), ["tx"] = (200, 2900) };
    private readonly List<int> _presets = new();
    private readonly ValueSubLayer _layer;

    public FilterLayerBracketTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Lexicon.Load(Lexicon.Partitions);
        SpeechStateReset.Now();        // a refusal waits behind a safety sentence, so one left by the class before would hold it
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;

        var targets = new[] { "rx", "tx" }.SelectMany(Targets).ToList();
        var brackets = new FilterLayerBrackets(targets, _presets.Add);
        ValueSubLayer? layer = null;
        layer = ValueSubLayer.Enter(new ValueSubLayerDefinition
        {
            Id = "filter",
            Selection = ValueLayerSelection.ByModifier,
            Targets = targets,
            GroupKeys = new Dictionary<Keys, string> { [Keys.R] = "receive", [Keys.T] = "transmit" },
            InitialGroup = "receive",
            DescribeGroup = g => g,
            ShiftSideNow = () => ShiftSide.None,
            DescribeClosed = () => "closed",
            DescribeUnknownKey = (_, _) => "not a key here",
            HostKeys = k => layer != null && brackets.Handle(layer, k),
            AltKeys = k => layer != null && brackets.Handle(layer, k),
            LetGoFirst = brackets.LetGoOfEdge,
        });
        _layer = layer;
    }

    public void Dispose()
    {
        _layer.Drop();
        ScreenReaderOutput.CurrentVerbosity = _before;
    }

    private IEnumerable<ValueTarget> Targets(string side)
    {
        string group = side == "rx" ? "receive" : "transmit";
        ValueTarget T(string id, Func<int> read, Action<int> apply) => new()
        {
            Id = side + id, Group = group, Axes = ValueLayerAxes.Both, Min = -24000, Max = 24000, Step = 50, FineStep = 50,
            Read = read, Apply = apply, Number = v => side + id + " " + v,
        };
        yield return T("-low", () => _filter[side].Low, v => _filter[side] = (v, _filter[side].High));
        yield return T("-high", () => _filter[side].High, v => _filter[side] = (_filter[side].Low, v));
        yield return T("-filter", () => _filter[side].Low, v => _filter[side] = (v, v + _filter[side].High - _filter[side].Low));
        yield return T("-width", () => _filter[side].High - _filter[side].Low, v =>
        {
            int centre = (_filter[side].High + _filter[side].Low) / 2;
            _filter[side] = (centre - v / 2, centre + v / 2);
        });
    }

    private const Keys Open = Keys.OemOpenBrackets, Close = Keys.OemCloseBrackets;

    private void Press(Keys k)
    {
        Assert.Equal(ValueLayerKeyResult.Handled, _layer.HandleKey(k));
        Assert.True(_layer.IsLive);
    }

    [Theory]
    [InlineData(Open, 50, 2800)]                      // widen: the lower edge down
    [InlineData(Close, 100, 2850)]                    // widen: the upper edge up
    [InlineData(Open | Keys.Shift, 50, 2750)]         // slide down
    [InlineData(Close | Keys.Shift, 150, 2850)]       // slide up
    [InlineData(Open | Keys.Control, 125, 2775)]      // squeeze
    [InlineData(Close | Keys.Control, 75, 2825)]      // pull
    public void A_bracket_in_the_filter_layer_moves_the_filter_and_says_so(Keys k, int low, int high)
    {
        string marker = "marker " + Guid.NewGuid();
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        Press(k);
        Assert.Equal((low, high), _filter["rx"]);
        Assert.Equal((200, 2900), _filter["tx"]);
        // The value is the arrows' own, so it is paced like theirs.
        var until = DateTime.UtcNow.AddSeconds(10);
        while (ScreenReaderOutput.RecentMessages[0] == marker && DateTime.UtcNow < until) System.Threading.Thread.Sleep(20);
        Assert.StartsWith("rx-", ScreenReaderOutput.RecentMessages[0]);
    }

    [Fact]
    public void After_T_the_brackets_move_the_transmit_filter()
    {
        Press(Keys.T);
        Press(Close);
        Assert.Equal((200, 2950), _filter["tx"]);
        Assert.Equal((100, 2800), _filter["rx"]);
    }

    [Fact]
    public void Ctrl_Shift_and_Ctrl_Alt_are_the_transmit_edges_from_either_side()
    {
        Press(Open | Keys.Control | Keys.Shift);
        Press(Close | Keys.Control | Keys.Alt);
        Assert.Equal((150, 2950), _filter["tx"]);
        Assert.Equal((100, 2800), _filter["rx"]);
    }

    [Fact]
    public void Alt_steps_the_receive_presets_and_is_refused_on_transmit()
    {
        Press(Close | Keys.Alt);
        Press(Open | Keys.Alt);
        Assert.Equal(new[] { +1, -1 }, _presets);

        Press(Keys.T);
        Press(Close | Keys.Alt);
        Assert.Equal(new[] { +1, -1 }, _presets);
        Assert.Equal("not a key here", ScreenReaderOutput.RecentMessages[0]);
    }

    [Fact]
    public void A_held_edge_takes_both_brackets_and_Escape_lets_it_go_before_it_leaves_the_layer()
    {
        Press(Open | Keys.Alt | Keys.Shift);          // hold the low edge
        Press(Close);
        Press(Close);
        Assert.Equal((200, 2800), _filter["rx"]);

        Press(Keys.Escape);                           // lets the edge go, keeps the layer
        Press(Close);
        Assert.Equal((200, 2850), _filter["rx"]);

        Assert.Equal(ValueLayerKeyResult.Closed, _layer.HandleKey(Keys.Escape));
        Assert.Equal((100, 2800), _filter["rx"]);     // and the second one puts it all back
    }
}
