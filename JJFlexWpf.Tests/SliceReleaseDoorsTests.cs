using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Controls;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// One way to make a slice and one to let it go on the Slice menu, and Home's
/// Release Slice button lets go the slice you are on (#1431). Both release
/// buttons let go the last slice until then, whichever one you were on.
/// </summary>
/// <remarks>Windowless, as <see cref="SplitStateSentenceTests"/> is: a real panel that is never hosted, over a real FlexBase and a fake transport.</remarks>
public sealed class SliceReleaseDoorsTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    private readonly VerbosityLevel _verbosityWas = ScreenReaderOutput.CurrentVerbosity;

    public SliceReleaseDoorsTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
    }

    public void Dispose() => ScreenReaderOutput.CurrentVerbosity = _verbosityWas;

    private static T Get<T>(object o, string field) => (T)o.GetType().GetField(field, Any)!.GetValue(o)!;

    /// <summary>Slice A on 14.100, B on 21.200 and, when asked for, C on 7.150; the panel's button in hand.</summary>
    private static void On(int slices, int rx, int tx, Action<TuningDoorTargetTests.Station, Button> body) => FrequencyRowRig.OnSta(() =>
    {
        using var s = new TuningDoorTargetTests.Station(split: slices > 1);
        typeof(FlexBase).GetProperty(nameof(FlexBase.CanTransmit))!.GetSetMethod(true)!.Invoke(s.Rig, new object[] { true });
        if (slices > 2)
            typeof(TuningDoorTargetTests.Station).GetMethod("Add", Any)!.Invoke(s, new object[] { 2, false, false, 7.150 });
        typeof(FlexBase).GetField("_RXVFO", Any)!.SetValue(s.Rig, rx);
        typeof(FlexBase).GetField("_TXVFO", Any)!.SetValue(s.Rig, tx);
        for (int i = 0; i < s.Slices.Count; i++)   // and the radio agrees which one transmits
            typeof(Slice).GetField("_isTransmitSlice", Any)!.SetValue(s.Slices[i], i == tx);
        s.RunQueue();
        lock (s.R.Transport.Written) s.R.Transport.Written.Clear();
        var panel = new ScreenFieldsPanel();
        typeof(ScreenFieldsPanel).GetField("_rig", Any)!.SetValue(panel, s.Rig);
        body(s, Get<Button>(panel, "_releaseSliceButton"));
    });

    private static List<string> Press(Button button) =>
        FrequencyRowRig.Said(() => button.RaiseEvent(new System.Windows.RoutedEventArgs(ButtonBase.ClickEvent)));

    /// <summary>The slices the radio was told to remove.</summary>
    private static int[] Removed(TuningDoorTargetTests.Station s)
    {
        s.RunQueue();
        lock (s.R.Transport.Written)
            return s.R.Transport.Written.Select(w => Regex.Match(w, @"\|slice r(?:emove)? (\d+)")).Where(m => m.Success)
                .Select(m => int.Parse(m.Groups[1].Value)).ToArray();
    }

    [Theory]
    [InlineData(0, 1, "Slice A released, 2 active")]   // on A: A goes, not C
    [InlineData(1, 0, "Slice B released, 2 active")]
    [InlineData(2, 0, "Slice C released, 2 active")]   // the last slice, while it is the active one
    public void Homes_button_releases_the_slice_you_are_on(int rx, int landsOn, string expected) => On(3, rx, tx: rx, (s, button) =>
    {
        Assert.Equal(new[] { expected }, Press(button));
        Assert.Equal(new[] { rx }, Removed(s));
        Assert.Equal(landsOn, s.Rig.RXVFO);
        Assert.Equal(landsOn, s.Rig.TXVFO);
    });

    /// <summary>You listen on A and transmit on B: A goes, transmit stays on B, and split is off because you are on B now.</summary>
    [Fact]
    public void In_split_the_slice_you_listen_on_goes_and_transmit_stays() => On(3, rx: 0, tx: 1, (s, button) =>
    {
        Assert.Equal(new[] { "Slice A released, 2 active. Split off" }, Press(button));
        Assert.Equal(new[] { 0 }, Removed(s));
        Assert.Equal(1, s.Rig.RXVFO);
        Assert.Equal(1, s.Rig.TXVFO);
    });

    // ── never the transmit slice from under a transmission (repair 1) ──

    private const string WhileTransmitting = "settings.slice.release_while_transmitting";

    private static void Keyed(TuningDoorTargetTests.Station s, string how)
    {
        switch (how)
        {
            case "the radio transmits":
                typeof(Radio).GetField("_interlockState", Any)!.SetValue(s.R.Radio, InterlockState.Transmitting);
                break;
            case "a key just asked for":
                typeof(FlexBase).GetMethod("NoteTxKeyDownAdmitted", Any)!.Invoke(s.Rig, null);
                break;
            case "a tune asked for":
                typeof(FlexBase).GetField("_tuneOnQueued", Any)!.SetValue(s.Rig, true);
                break;
            case "Morse going out":
                typeof(FlexBase).GetMethod("NoteCwSending", Any)!.Invoke(s.Rig, null);
                break;
            default: throw new ArgumentException(how);
        }
    }

    private static string[] Written(TuningDoorTargetTests.Station s)
    {
        s.RunQueue();
        lock (s.R.Transport.Written) return s.R.Transport.Written.ToArray();
    }

    private static List<string> Comma(TuningDoorTargetTests.Station s, string door) =>
        FrequencyRowRig.Said(() => typeof(FreqOutHandlers).GetMethod(door, Any)!.Invoke(s.Tuning, null));

    [Theory]
    [InlineData("the radio transmits")]
    [InlineData("a key just asked for")]
    [InlineData("a tune asked for")]
    [InlineData("Morse going out")]
    public void The_transmit_slice_is_not_released_in_an_over(string how) => On(3, rx: 0, tx: 0, (s, button) =>
    {
        Keyed(s, how);
        foreach (var said in new[] { Press(button), Comma(s, "ReleaseActiveSliceAndAnnounce") })
        {
            Assert.Equal(new[] { Lexicon.Get(WhileTransmitting) }, said);
            Assert.Empty(Written(s));
            Assert.Equal((0, 0, 3), (s.Rig.RXVFO, s.Rig.TXVFO, s.Rig.MyNumSlices));
        }
    });

    /// <summary>The extras of A are B, which transmits, and C.</summary>
    [Fact]
    public void Nor_is_it_released_as_one_of_the_extras() => On(3, rx: 0, tx: 1, (s, _) =>
    {
        Keyed(s, "the radio transmits");
        var panel = new ScreenFieldsPanel();
        typeof(ScreenFieldsPanel).GetField("_rig", Any)!.SetValue(panel, s.Rig);
        var all = ((StackPanel)panel.FindName("AudioContent")).Children.OfType<Button>()
            .Single(b => (string?)b.Content == Lexicon.Get("audio.fields.release_all_button"));
        foreach (var said in new[] { Press(all), Comma(s, "ReleaseAllExtraSlicesAndAnnounce") })
        {
            Assert.Equal(new[] { Lexicon.Get(WhileTransmitting) }, said);
            Assert.Empty(Written(s));
            Assert.Equal((0, 1, 3), (s.Rig.RXVFO, s.Rig.TXVFO, s.Rig.MyNumSlices));
        }
        Assert.False(s.Rig.ReleaseAllExtraSlices());   // asked inside too, for a door that forgets
        Assert.Empty(Written(s));
    });

    /// <summary>In split the slice you listen on is not the one that transmits, and may go while it does.</summary>
    [Fact]
    public void The_slice_you_only_listen_on_may_go_in_an_over() => On(3, rx: 0, tx: 1, (s, button) =>
    {
        Keyed(s, "the radio transmits");
        Assert.Equal(new[] { "Slice A released, 2 active. Split off" }, Press(button));
        Assert.Equal(new[] { 0 }, Removed(s));
        Assert.Equal(1, s.Rig.TXVFO);
    });

    /// <summary>
    /// The key comes after the press: before the radio was told anything, or
    /// between the move of transmit and the removal. Either way the slice
    /// stays, and since "released" has been said, so is this.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_key_between_the_press_and_the_radio_keeps_the_slice(bool beforeTransmitMoved) => On(3, rx: 0, tx: 0, (s, button) =>
    {
        Press(button);
        if (beforeTransmitMoved) Keyed(s, "the radio transmits");
        else s.R.Transport.AfterWrite = wire => { if (wire.Contains(" tx=1", StringComparison.Ordinal)) Keyed(s, "the radio transmits"); };
        var said = FrequencyRowRig.Said(() => Written(s));
        Assert.Equal(new[] { Lexicon.Get(WhileTransmitting) }, said);
        Assert.Empty(Removed(s));
        Assert.Equal(beforeTransmitMoved ? 0 : 1, Written(s).Count(w => w.Contains(" tx=1", StringComparison.Ordinal)));
        Assert.Equal(beforeTransmitMoved ? 0 : 1, s.Rig.TXVFO);   // our record is what the radio was told
        Assert.Equal(3, s.Rig.MyNumSlices);
    });

    /// <summary>The queue takes nothing more, so nothing was asked: you are where you were, and transmit too.</summary>
    [Fact]
    public void A_release_refused_at_once_puts_receive_and_transmit_back() => On(3, rx: 1, tx: 1, (s, button) =>
    {
        object queue = typeof(FlexBase).GetField("q", Any)!.GetValue(s.Rig)!;
        queue.GetType().GetProperty("MainLoop")!.SetValue(queue, false);
        Assert.Equal(new[] { Lexicon.Get("audio.fields.could_not_release_slice") }, Press(button));
        Assert.Equal((1, 1), (s.Rig.RXVFO, s.Rig.TXVFO));
        Assert.Equal(new[] { Lexicon.Get("settings.slice.cannot_release") }, Comma(s, "ReleaseActiveSliceAndAnnounce"));
        Assert.Equal((1, 1), (s.Rig.RXVFO, s.Rig.TXVFO));
    });

    // ── a slice that is gone, or whose number another slice has by now (repair 2) ──

    /// <summary>
    /// Our own list already holds another slice under its number, or FlexLib
    /// has ended it and our list does not know yet. Each by itself, so that
    /// each is asked about.
    /// </summary>
    private static void Gone(TuningDoorTargetTests.Station s, int index, bool replaced)
    {
        if (replaced) s.Replace(index, 10.100);
        else typeof(Slice).GetField("_lifeEnded", Any)!.SetValue(s.Slices[index], true);
    }

    /// <summary>Listening on A, transmitting on B. The slice that has A's number by then transmits, and is not ours to remove.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_slice_that_went_after_the_press_is_not_removed_again(bool replaced) => On(3, rx: 0, tx: 1, (s, button) =>
    {
        Press(button);
        Gone(s, 0, replaced);
        if (replaced)
        {
            typeof(Slice).GetField("_isTransmitSlice", Any)!.SetValue(s.Slices[0], true);
            typeof(FlexBase).GetField("_TXVFO", Any)!.SetValue(s.Rig, 0);
            Keyed(s, "the radio transmits");
        }
        Assert.Empty(FrequencyRowRig.Said(() => Written(s)));   // it is gone, as he was told
        Assert.Empty(Removed(s));
    });

    /// <summary>Transmit was to move from A to B, and B went first: nothing is sent, A stays and still transmits.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_nowhere_to_move_transmit_the_slice_stays(bool replaced) => On(3, rx: 0, tx: 0, (s, button) =>
    {
        Press(button);
        Gone(s, 1, replaced);
        Assert.Equal(new[] { Lexicon.Get("settings.slice.cannot_release") }, FrequencyRowRig.Said(() => Written(s)));
        Assert.Empty(Written(s));
        Assert.Equal(0, s.Rig.TXVFO);
        Assert.True(s.Slices[0].IsTransmitSlice);
    });

    [Fact]
    public void Receive_and_transmit_are_not_put_back_on_a_slice_that_is_gone() => On(3, rx: 1, tx: 1, (s, button) =>
    {
        object queue = typeof(FlexBase).GetField("q", Any)!.GetValue(s.Rig)!;
        queue.GetType().GetProperty("MainLoop")!.SetValue(queue, false);
        Gone(s, 1, replaced: false);
        Press(button);
        Assert.Equal((0, 0), (s.Rig.RXVFO, s.Rig.TXVFO));
    });

    /// <summary>A connection that cannot transmit has no transmit slice to move.</summary>
    [Fact]
    public void With_no_transmit_only_receive_moves() => On(3, rx: 1, tx: 1, (s, button) =>
    {
        typeof(FlexBase).GetProperty(nameof(FlexBase.CanTransmit))!.GetSetMethod(true)!.Invoke(s.Rig, new object[] { false });
        Press(button);
        Assert.Equal((0, 1), (s.Rig.RXVFO, s.Rig.TXVFO));
        Assert.DoesNotContain(Written(s), w => w.Contains(" tx=", StringComparison.Ordinal));
        Assert.Equal(new[] { 1 }, Removed(s));
    });

    [Fact]
    public void The_only_slice_stays() => On(1, rx: 0, tx: 0, (s, button) =>
    {
        Assert.Equal(new[] { Lexicon.Get("audio.fields.cannot_release_only_slice") }, Press(button));
        Assert.Empty(Removed(s));
    });

    /// <summary>The button's name must not say it lets go the last slice.</summary>
    [Fact]
    public void The_buttons_name_is_its_text() => On(1, rx: 0, tx: 0, (_, button) =>
        Assert.Equal((string)button.Content, AutomationProperties.GetName(button)));

    /// <summary>The menu's rows are built only for a window, so they are held from source.</summary>
    [Fact]
    public void The_slice_menu_has_one_row_to_make_a_slice_and_one_to_let_it_go()
    {
        string menu = File.ReadAllText(Path.Combine(RepoPaths.RequireRoot(), "JJFlexWpf", "NativeMenuBar.cs"));
        int Rows(string pattern) => Regex.Matches(menu, @"AddWired\(\w+, """ + pattern + @"""").Count;
        Assert.Equal(1, Rows("(New|Create) Slice"));
        Assert.Equal(1, Rows("Release( Active)? Slice"));
        Assert.Equal(1, Rows("New Slice"));
        // The release row stands behind "we have more than one slice".
        int row = menu.IndexOf("AddWired(selSub, \"Release Active Slice\"", StringComparison.Ordinal);
        Assert.Contains("if (Rig.MyNumSlices > 1)", menu.Substring(row - 120, 120), StringComparison.Ordinal);
    }
}
