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
    /// <param name="goes">Which slices leave our list once the radio is told to remove them; all of them when null.</param>
    internal static void On(int slices, int rx, int tx, Action<TuningDoorTargetTests.Station, Button> body, Func<Slice, bool>? goes = null) => FrequencyRowRig.OnSta(() =>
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
        s.RemovalsLand(goes);
        lock (s.R.Transport.Written) s.R.Transport.Written.Clear();
        var panel = new ScreenFieldsPanel();
        typeof(ScreenFieldsPanel).GetField("_rig", Any)!.SetValue(panel, s.Rig);
        body(s, Get<Button>(panel, "_releaseSliceButton"));
    });

    internal static List<string> Press(Button button) =>
        FrequencyRowRig.Said(() => button.RaiseEvent(new System.Windows.RoutedEventArgs(ButtonBase.ClickEvent)));

    /// <summary>The slices the radio was told to remove.</summary>
    internal static int[] Removed(TuningDoorTargetTests.Station s)
    {
        s.RunQueue();
        lock (s.R.Transport.Written)
            return s.R.Transport.Written.Select(w => Regex.Match(w, @"\|slice r(?:emove)? (\d+)")).Where(m => m.Success)
                .Select(m => int.Parse(m.Groups[1].Value)).ToArray();
    }

    /// <summary>Only the command at the head of the queue.</summary>
    internal static void RunOne(TuningDoorTargetTests.Station s)
    {
        object q = typeof(FlexBase).GetField("q", Any)!.GetValue(s.Rig)!;
        typeof(FlexBase).GetMethod("RunQueuedItem", Any)!.Invoke(s.Rig, new[] { q.GetType().GetMethod("Dequeue")!.Invoke(q, null)! });
    }

    /// <summary>What is said once the radio is asked, which is when the queue runs: never at the press (#1597).</summary>
    internal static List<string> ThenSaid(TuningDoorTargetTests.Station s) => FrequencyRowRig.Said(s.RunQueue);

    [Theory]
    [InlineData(0, "B", "Slice A released, 2 active")]   // on A: A goes, not C
    [InlineData(1, "A", "Slice B released, 2 active")]
    [InlineData(2, "A", "Slice C released, 2 active")]   // the last slice, while it is the active one
    public void Homes_button_releases_the_slice_you_are_on(int rx, string landsOn, string expected) => On(3, rx, tx: rx, (s, button) =>
    {
        Assert.Empty(Press(button));
        Assert.Equal(new[] { expected }, ThenSaid(s));
        Assert.Equal(new[] { rx }, Removed(s));
        Assert.Equal(landsOn, s.Rig.VFOToLetter(s.Rig.RXVFO));
        Assert.Equal(landsOn, s.Rig.VFOToLetter(s.Rig.TXVFO));
    });

    // ── "released" is said when the slice has gone, and only then (#1597) ──

    /// <summary>The comma key and Home's button; the menu's row needs a window and is held from source below.</summary>
    private static (Func<List<string>> Press, string Failed)[] Doors(TuningDoorTargetTests.Station s, Button button) => new[]
    {
        ((Func<List<string>>)(() => Press(button)), Lexicon.Get("audio.fields.could_not_release_slice")),
        (() => Comma(s, "ReleaseActiveSliceAndAnnounce"), Lexicon.Get("settings.slice.cannot_release")),
    };

    /// <summary>The count is the one when the slice has gone: another went by itself meanwhile.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void The_count_is_what_is_left_when_the_slice_has_gone(int door) => On(3, rx: 0, tx: 1, (s, button) =>
    {
        Assert.Empty(Doors(s, button)[door].Press());
        typeof(Radio).GetMethod("RemoveSlice", Any)!.Invoke(s.R.Radio, new object[] { s.Slices[2] });
        Assert.Equal(new[] { "Slice A released, 1 active. Split off" }, ThenSaid(s));
    });

    /// <summary>The radio is told, and three seconds later the slice is still there.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_slice_that_does_not_go_is_said_as_a_failure(int door) => On(3, rx: 0, tx: 1, (s, button) =>
    {
        Assert.Empty(Doors(s, button)[door].Press());
        Assert.Equal(new[] { Doors(s, button)[door].Failed }, ThenSaid(s));
        Assert.Equal(new[] { 0 }, Removed(s));
    }, goes: _ => false);

    /// <summary>Two on the queue, and only the first goes: that one's going is no answer for the second.</summary>
    [Fact]
    public void Each_release_is_answered_for_its_own_slice() => On(3, rx: 0, tx: 2, (s, button) =>
    {
        Press(button);     // A
        Press(button);     // and the one it landed on
        Assert.Equal(new[] { "Slice A released, 2 active", Lexicon.Get("audio.fields.could_not_release_slice") },
            ThenSaid(s).Select(said => said.Split('.')[0]));
    }, goes: slice => slice.Letter == "A");

    // â”€â”€ where you are when it did not go, and when several go at once (#1617) â”€â”€

    /// <summary>Quick releases one after another never put you on a slice that is itself on its way out.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_second_release_does_not_land_on_the_slice_the_first_one_lets_go(int door) => On(3, rx: 0, tx: 2, (s, button) =>
    {
        Doors(s, button)[door].Press();
        Assert.Equal("B", s.Rig.VFOToLetter(s.Rig.RXVFO));
        Doors(s, button)[door].Press();
        Assert.Equal("C", s.Rig.VFOToLetter(s.Rig.RXVFO));
        Assert.Equal(new[] { 0, 1 }, Removed(s));
        Assert.Equal(("C", 1), (s.Rig.VFOToLetter(s.Rig.RXVFO), s.Rig.MyNumSlices));
    });

    /// <summary>With two slices the second quick release has nowhere to go: refused at once, and one slice stays.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_second_release_does_not_let_the_last_slice_go(int door) => On(2, rx: 0, tx: 1, (s, button) =>
    {
        Doors(s, button)[door].Press();
        Assert.Equal(new[] { Doors(s, button)[door].Failed }, Doors(s, button)[door].Press());
        Assert.Equal(new[] { 0 }, Removed(s));
        Assert.Equal(1, s.Rig.MyNumSlices);
    });

    /// <summary>A slice that did not go in its three seconds may be landed on again.</summary>
    [Fact]
    public void A_slice_that_stayed_can_be_moved_to_again() => On(2, rx: 0, tx: 1, (s, button) =>
    {
        Press(button);
        ThenSaid(s);
        Assert.Empty(Press(button));
        Assert.Equal("A", s.Rig.VFOToLetter(s.Rig.RXVFO));
    }, goes: _ => false);

    /// <summary>A key came before the radio was told anything: the slice stays, and you are on it, as before the press.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Refused_as_the_queue_runs_it_you_are_back_on_the_slice(int door) => On(3, rx: 0, tx: 0, (s, button) =>
    {
        Doors(s, button)[door].Press();
        Keyed(s, "the radio transmits");
        Assert.Equal(new[] { Lexicon.Get(WhileTransmitting) }, ThenSaid(s));
        Assert.Equal((0, 0, 3), (s.Rig.RXVFO, s.Rig.TXVFO, s.Rig.MyNumSlices));
    });

    /// <summary>But not when you have gone elsewhere since, nor when transmit had moved already: you stay with it.</summary>
    [Fact]
    public void You_are_not_moved_back_from_where_you_went_since() => On(3, rx: 0, tx: 0, (s, button) =>
    {
        Press(button);
        s.Rig.RXVFO = 2;
        Keyed(s, "the radio transmits");
        ThenSaid(s);
        Assert.Equal(2, s.Rig.RXVFO);
    });

    /// <summary>Nor when you went elsewhere and came back to the slice the release put you on: that is a choice (#1617).</summary>
    [Fact]
    public void Nor_from_the_slice_it_put_you_on_once_you_chose_it() => On(3, rx: 0, tx: 0, (s, button) =>
    {
        Press(button);
        s.Rig.RXVFO = 2;
        s.Rig.RXVFO = 1;
        s.Rig.TXVFO = 2;
        s.Rig.TXVFO = 1;
        Keyed(s, "the radio transmits");
        RunOne(s);   // the release's own move of transmit, refused
        Assert.Equal((1, 1), (s.Rig.RXVFO, s.Rig.TXVFO));
        ThenSaid(s);
        Assert.Equal((1, 1), (s.Rig.RXVFO, s.Rig.TXVFO));
    });

    /// <summary>
    /// You released A, which transmits, and chose C to transmit before the queue
    /// ran: transmit goes from A to C, and never to B on the way.
    /// </summary>
    [Fact]
    public void Transmit_goes_to_the_slice_chosen_since_and_to_no_other_first() => On(3, rx: 0, tx: 0, (s, button) =>
    {
        Press(button);
        s.Rig.TXVFO = 2;
        s.RunQueue();
        lock (s.R.Transport.Written)
            Assert.Equal(new[] { "slice set 2 tx=1" }, s.R.Transport.Written.Where(w => w.Contains(" tx=", StringComparison.Ordinal)).Select(w => w[(w.IndexOf('|') + 1)..].TrimEnd()));
        Assert.Equal(new[] { 0 }, Removed(s));
        Assert.Equal(("B", "C"), (s.Rig.VFOToLetter(s.Rig.RXVFO), s.Rig.VFOToLetter(s.Rig.TXVFO)));
    });

    /// <summary>The same with no slice chosen to transmit.</summary>
    [Fact]
    public void Transmit_goes_to_no_slice_when_that_was_chosen_since() => On(3, rx: 0, tx: 0, (s, button) =>
    {
        Press(button);
        s.Rig.ClearTransmitSlice();
        s.RunQueue();
        lock (s.R.Transport.Written) Assert.DoesNotContain(s.R.Transport.Written, w => w.Contains(" tx=1", StringComparison.Ordinal));
        Assert.False(s.Rig.HasTransmitSlice);
        Assert.Equal(new[] { 0 }, Removed(s));
    });

    [Fact]
    public void Nor_away_from_the_transmit_slice_that_had_moved() => On(3, rx: 0, tx: 0, (s, button) =>
    {
        Press(button);
        s.R.Transport.AfterWrite = wire => { if (wire.Contains(" tx=1", StringComparison.Ordinal)) Keyed(s, "the radio transmits"); };
        Assert.Equal(new[] { Lexicon.Get(WhileTransmitting) }, ThenSaid(s));
        Assert.Equal((1, 1), (s.Rig.RXVFO, s.Rig.TXVFO));
    });

    /// <summary>The removal was sent, and the slice may still go: you are not put back on it.</summary>
    [Fact]
    public void Nor_onto_a_slice_whose_removal_was_sent() => On(3, rx: 0, tx: 1, (s, button) =>
    {
        Press(button);
        ThenSaid(s);
        Assert.Equal(1, s.Rig.RXVFO);
    }, goes: _ => false);

    /// <summary>An Audio Check takes the transmitter, on this very slice, between the press and the radio.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_removal_a_check_refuses_as_the_queue_runs_it_is_said_as_a_failure(int door) => On(3, rx: 0, tx: 1, (s, button) =>
    {
        Doors(s, button)[door].Press();
        var claim = (CheckPowerClaim)Activator.CreateInstance(typeof(CheckPowerClaim), Any, null,
            new object?[] { s.Rig, s.R.Radio, s.R.Radio.CurrentCommandConnection, "a release while a check holds" }, null)!;
        typeof(CheckPowerClaim).GetField("_routeSlice", Any)!.SetValue(claim, s.Slices[0]);
        typeof(CheckPowerClaim).GetField("_routeAnt", Any)!.SetValue(claim, "ANT1");
        typeof(CheckPowerClaim).GetMethod("PublishRulesLocked", Any)!.Invoke(claim, null);
        try
        {
            Assert.Equal(new[] { Doors(s, button)[door].Failed }, ThenSaid(s));
            Assert.Empty(Removed(s));
            Assert.Equal(3, s.Rig.MyNumSlices);
        }
        finally { s.Rig.ReleaseCheckPowerClaim(claim); }
    });

    [Fact]
    public void Nothing_is_said_of_a_slice_whose_radio_went_first() => On(3, rx: 0, tx: 1, (s, button) =>
    {
        Press(button);
        typeof(FlexBase).GetField("_IsConnected", Any)!.SetValue(s.Rig, false);
        Assert.Empty(ThenSaid(s));
    });

    /// <summary>The menu's row: the one place it says "released" is told the slice has gone, and a failure does not go the way a later key can drop.</summary>
    [Fact]
    public void The_menus_row_says_it_from_the_answer_too()
    {
        string menu = File.ReadAllText(Path.Combine(RepoPaths.RequireRoot(), "JJFlexWpf", "NativeMenuBar.cs")).Replace("\r\n", "\n");
        int at = menu.IndexOf("AddWired(selSub, \"Release Active Slice\"", StringComparison.Ordinal);
        string row = menu.Substring(at, menu.IndexOf("Transmit Slice submenu", at, StringComparison.Ordinal) - at);
        Assert.Contains("rig.ReleaseActiveSlice(out string asked, (came, letter) => Say(came, letter, atThePress: false));", row);
        Assert.Contains("if (answer != Radios.SliceReleaseAnswer.Asked) Say(answer, asked, atThePress: true);", row);
        // Both ways it is said later ask the connection again (the next test), and a slice that went by itself is not claimed.
        Assert.True(row.IndexOf("var stillUp = rig.ConnectionStillUp();", StringComparison.Ordinal) is > 0 and var asks
            && asks < row.IndexOf("rig.ReleaseActiveSlice(", StringComparison.Ordinal));
        Assert.Contains("wasSplit), rig, noiseAnswer, stillUp);", row);
        Assert.Contains("atThePress ? null : stillUp, ", row);
        Assert.True(row.IndexOf("came == Radios.SliceReleaseAnswer.GoneBefore) return;", StringComparison.Ordinal) is > 0 and var by
            && by < row.IndexOf("SpeakAfterMenuClose(came == ", StringComparison.Ordinal));
        int gone = row.IndexOf("if (came == Radios.SliceReleaseAnswer.Released)", StringComparison.Ordinal);
        int said = row.IndexOf("SaySliceAfterMenuClose(SliceSentence.Released(", StringComparison.Ordinal);
        int failed = row.IndexOf("SpeakAfterMenuClose(came == Radios.SliceReleaseAnswer.WhileTransmitting", StringComparison.Ordinal);
        Assert.True(gone > 0 && said > gone && failed > said);
    }

    /// <summary>
    /// It dropped and came back before the queue ran: the same radio, and
    /// another connection. The answer belonged to the one that ended.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Nothing_is_said_when_the_radio_dropped_and_came_back_meanwhile(int door) => On(3, rx: 0, tx: 1, (s, button) =>
    {
        Doors(s, button)[door].Press();
        s.R.Transport.Reconnect();
        Assert.True(s.Rig.IsConnected);
        Assert.Empty(ThenSaid(s));
    }, goes: _ => false);

    /// <summary>
    /// The connection has ended and the rig has not been told yet: FlexLib marks
    /// the connection first and tells after.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Nothing_is_said_from_the_moment_the_connection_itself_has_ended(int door) => On(3, rx: 0, tx: 1, (s, button) =>
    {
        Doors(s, button)[door].Press();
        s.R.Transport.Fall();
        Assert.True(s.Rig.IsConnected);
        Assert.Empty(ThenSaid(s));
    }, goes: _ => false);

    private sealed class NoNoise : IModeAnswerHold
    {
        public bool Ended;
        public (string Text, VerbosityLevel Level)? TakeJoined(string subject) => null;
        public bool OutlivedByANewerAnswer => false;
        public void Dispose() => Ended = true;
    }

    /// <summary>
    /// The menu's two late ways to say it, with the connection ending while the
    /// menu closes: by a drop, and by a drop the radio came back from.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("drops")]
    [InlineData("drops and comes back")]
    [InlineData("drops, and the rig is not told yet")]
    public void The_menus_row_says_nothing_of_a_connection_that_ended_while_it_closed(string meanwhile) => On(3, rx: 0, tx: 1, (s, _) =>
    {
        var main = (MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        typeof(System.Windows.Threading.DispatcherObject).GetField("_dispatcher", Any)!.SetValue(main, System.Windows.Threading.Dispatcher.CurrentDispatcher);
        main.RigControl = s.Rig;
        var menu = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(NativeMenuBar));
        typeof(NativeMenuBar).GetField("_window", Any)!.SetValue(menu, main);
        var hold = new NoNoise();
        Func<bool> stillUp = s.Rig.ConnectionStillUp();
        Assert.True(stillUp());

        var said = FrequencyRowRig.Said(() =>
        {
            typeof(NativeMenuBar).GetMethod("SaySliceAfterMenuClose", Any)!.Invoke(menu, new object[] { "it went", s.Rig, hold, stillUp });
            typeof(NativeMenuBar).GetMethod("SpeakAfterMenuClose", Any)!.Invoke(menu, new object?[] { "it stayed", VerbosityLevel.Critical, stillUp, null });
            if (meanwhile == "drops") typeof(FlexBase).GetField("_IsConnected", Any)!.SetValue(s.Rig, false);
            else if (meanwhile == "drops and comes back") s.R.Transport.Reconnect();
            else if (meanwhile.Length > 0) { s.R.Transport.Fall(); Assert.True(s.Rig.IsConnected); }
            var frame = new System.Windows.Threading.DispatcherFrame();
            var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(3 * MenuModeSentence.AfterMenuCloseMs) };
            wait.Tick += (_, _) => { wait.Stop(); frame.Continue = false; };
            wait.Start();
            System.Threading.SynchronizationContext.SetSynchronizationContext(
                new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        });
        Assert.Equal(meanwhile.Length == 0 ? new[] { "it stayed", "it went" } : Array.Empty<string>(), said.Order());
        Assert.True(hold.Ended);   // said or not, the noise answer is let go
    });

    /// <summary>You listen on A and transmit on B: A goes, transmit stays on B, and split is off because you are on B now.</summary>
    [Fact]
    public void In_split_the_slice_you_listen_on_goes_and_transmit_stays() => On(3, rx: 0, tx: 1, (s, button) =>
    {
        Press(button);
        Assert.Equal(new[] { "Slice A released, 2 active. Split off" }, ThenSaid(s));
        Assert.Equal(new[] { 0 }, Removed(s));
        Assert.Equal("B", s.Rig.VFOToLetter(s.Rig.RXVFO));
        Assert.Equal("B", s.Rig.VFOToLetter(s.Rig.TXVFO));
    });

    // ── never the transmit slice from under a transmission (repair 1) ──

    private const string WhileTransmitting = "settings.slice.release_while_transmitting";

    internal static void Keyed(TuningDoorTargetTests.Station s, string how)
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

    internal static List<string> Comma(TuningDoorTargetTests.Station s, string door) =>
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
        Press(button);
        Assert.Equal(new[] { "Slice A released, 2 active. Split off" }, ThenSaid(s));
        Assert.Equal(new[] { 0 }, Removed(s));
        Assert.Equal("B", s.Rig.VFOToLetter(s.Rig.TXVFO));
    });

    /// <summary>
    /// The key comes after the press: before the radio was told anything, or
    /// between the move of transmit and the removal. Either way the slice
    /// stays, and this is the only answer (#1597).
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
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    public void A_slice_that_went_after_the_press_is_not_removed_again_nor_claimed(bool replaced, int door) => On(3, rx: 0, tx: 1, (s, button) =>
    {
        Doors(s, button)[door].Press();
        Gone(s, 0, replaced);
        if (replaced)
        {
            typeof(Slice).GetField("_isTransmitSlice", Any)!.SetValue(s.Slices[0], true);
            typeof(FlexBase).GetField("_TXVFO", Any)!.SetValue(s.Rig, 0);
            Keyed(s, "the radio transmits");
        }
        Assert.Empty(ThenSaid(s));   // it went by itself: not our doing, and the count says that a slice went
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
        Assert.Equal(new[] { Lexicon.Get("audio.fields.could_not_release_slice") }, ThenSaid(s));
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
