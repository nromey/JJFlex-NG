using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Controls;
using Flex.Smoothlake.FlexLib;
using JJFlexWpf.Controls;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;
using static JJFlexWpf.Tests.SliceReleaseDoorsTests;
using Station = JJFlexWpf.Tests.TuningDoorTargetTests.Station;

namespace JJFlexWpf.Tests;

/// <summary>
/// Creating a slice and releasing all the extra ones: what happened is said when
/// it has happened, at every door (#1617). At the press nothing has.
/// </summary>
/// <remarks>Windowless, on <see cref="SliceReleaseDoorsTests"/>' station; the menu's rows need a window and are held from source.</remarks>
public sealed class SliceCreateAndExtrasDoorsTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    private readonly VerbosityLevel _verbosityWas = ScreenReaderOutput.CurrentVerbosity;

    public SliceCreateAndExtrasDoorsTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
    }

    public void Dispose() => ScreenReaderOutput.CurrentVerbosity = _verbosityWas;

    private static Button HomeButton(Station s, string text)
    {
        var panel = new ScreenFieldsPanel();
        typeof(ScreenFieldsPanel).GetField("_rig", Any)!.SetValue(panel, s.Rig);
        return ((StackPanel)panel.FindName("AudioContent")).Children.OfType<Button>().Single(b => (string?)b.Content == Lexicon.Get(text));
    }

    /// <summary>
    /// A radio that answers a request for a slice, or not: each request brings
    /// the next letter, up to <paramref name="arrivals"/> of them.
    /// </summary>
    private static void Creates(Station s, int arrivals)
    {
        typeof(Radio).GetField("_model", Any)!.SetValue(s.R.Radio, "FLEX-6600");
        var pans = (List<Panadapter>)typeof(FlexBase).GetField("myPanAdapters", Any)!.GetValue(s.Rig)!;
        Panadapter Pan() => (Panadapter)RuntimeHelpers.GetUninitializedObject(typeof(Panadapter));
        while (pans.Count < s.Rig.MyNumSlices) pans.Add(Pan());
        s.R.Transport.AfterWrite = wire =>
        {
            if (!wire.Contains("panafall create", StringComparison.Ordinal) || arrivals-- <= 0) return;
            pans.Add(Pan());
            int index = s.Rig.MyNumSlices;
            typeof(Station).GetMethod("Add", Any)!.Invoke(s, new object[] { index, false, false, 7.150 });
        };
    }

    /// <summary>Home's button and the period key, with each one's own words.</summary>
    private static (Func<List<string>> Press, Func<int, string> Created, string Full) CreateDoor(Station s, int door)
    {
        if (door == 1)
            return (() => Comma(s, "CreateSliceAndAnnounce"), n => $"Slice created, {n} active", Lexicon.Get("settings.slice.max_reached"));
        var button = HomeButton(s, "audio.fields.create_slice_button");
        return (() => Press(button), n => $"Slice created, {n} slices active", Lexicon.Get("audio.fields.max_slices"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Created_is_said_when_the_slice_is_there_and_counts_it(int door) => On(2, rx: 1, tx: 1, (s, _) =>
    {
        Creates(s, arrivals: 1);
        var (press, created, _) = CreateDoor(s, door);
        Assert.Empty(press());
        Assert.Equal(new[] { created(3) }, ThenSaid(s));
        Assert.Equal((1, 1), (s.Rig.RXVFO, s.Rig.TXVFO));
    });

    /// <summary>Asked, and three seconds later no slice has come.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_slice_that_does_not_come_is_said_as_a_failure(int door) => On(2, rx: 0, tx: 1, (s, _) =>
    {
        Creates(s, arrivals: 0);
        var press = CreateDoor(s, door).Press;
        Assert.Empty(press());
        Assert.Equal(new[] { Lexicon.Get("settings.slice.could_not_create") }, ThenSaid(s));
    });

    /// <summary>Two on the queue, and only the first comes: its coming is no answer for the second.</summary>
    [Fact]
    public void Each_request_is_answered_for_itself() => On(1, rx: 0, tx: 0, (s, _) =>
    {
        Creates(s, arrivals: 1);
        var (press, created, _) = CreateDoor(s, 1);
        press();
        press();
        Assert.Equal(new[] { created(2), Lexicon.Get("settings.slice.could_not_create") }, ThenSaid(s));
    });

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_radio_with_no_slice_left_says_so_at_the_press(int door) => On(2, rx: 0, tx: 1, (s, _) =>
    {
        Creates(s, arrivals: 1);
        typeof(Radio).GetField("_model", Any)!.SetValue(s.R.Radio, "FLEX-6300");
        var (press, _, full) = CreateDoor(s, door);
        Assert.Equal(new[] { full }, press());
        Assert.Empty(ThenSaid(s));
    });

    /// <summary>The queue takes nothing, so nothing is asked.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_request_that_cannot_be_made_is_said_as_a_failure_at_the_press(int door) => On(2, rx: 0, tx: 1, (s, _) =>
    {
        Creates(s, arrivals: 1);
        object queue = typeof(FlexBase).GetField("q", Any)!.GetValue(s.Rig)!;
        queue.GetType().GetProperty("MainLoop")!.SetValue(queue, false);
        Assert.Equal(new[] { Lexicon.Get("settings.slice.could_not_create") }, CreateDoor(s, door).Press());
    });

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Nothing_is_said_of_a_slice_asked_for_on_a_connection_that_ended(int door) => On(2, rx: 0, tx: 1, (s, _) =>
    {
        Creates(s, arrivals: 0);
        CreateDoor(s, door).Press();
        s.R.Transport.Reconnect();
        Assert.Empty(ThenSaid(s));
    });

    // â”€â”€ release all extra slices â”€â”€

    /// <summary>Home's button and the Slice field's Shift+comma.</summary>
    private static Func<List<string>> ExtrasDoor(Station s, int door)
    {
        if (door == 1) return () => Comma(s, "ReleaseAllExtraSlicesAndAnnounce");
        var button = HomeButton(s, "audio.fields.release_all_button");
        return () => Press(button);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void The_extras_are_said_as_released_when_they_have_gone(int door) => On(3, rx: 1, tx: 1, (s, _) =>
    {
        Assert.Empty(ExtrasDoor(s, door)());
        Assert.Equal(new[] { "Released 2 extra slices, slice B active" }, ThenSaid(s));
        Assert.Equal(new[] { 0, 2 }, Removed(s));
    });

    /// <summary>One went and one did not: how many went, and that one could not be released.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Only_those_that_went_are_counted(int door) => On(3, rx: 0, tx: 0, (s, _) =>
    {
        Assert.Empty(ExtrasDoor(s, door)());
        Assert.Equal(new[] { "Released 1 extra slice, slice A active. " + Lexicon.Get("audio.fields.could_not_release_slice") }, ThenSaid(s));
    }, goes: slice => slice.Letter == "B");

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void When_none_went_only_the_failure_is_said(int door) => On(2, rx: 0, tx: 0, (s, _) =>
    {
        Assert.Empty(ExtrasDoor(s, door)());
        Assert.Equal(new[] { Lexicon.Get("audio.fields.could_not_release_slice") }, ThenSaid(s));
    }, goes: _ => false);

    /// <summary>A key came after the press: B, which transmits, stays, and C goes.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_transmit_slice_kept_by_a_key_is_said_as_that(int door) => On(3, rx: 0, tx: 1, (s, _) =>
    {
        ExtrasDoor(s, door)();
        Keyed(s, "the radio transmits");
        string said = Assert.Single(ThenSaid(s));
        Assert.StartsWith("Released 1 extra slice, slice A active. ", said);
        Assert.EndsWith(Lexicon.Get("settings.slice.release_while_transmitting"), said);
        Assert.Equal(new[] { 2 }, Removed(s));
    });

    /// <summary>One that went by itself first is not claimed, and the slice count says that it went.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void One_that_went_by_itself_is_not_counted(int door) => On(3, rx: 0, tx: 0, (s, _) =>
    {
        ExtrasDoor(s, door)();
        typeof(Radio).GetMethod("RemoveSlice", Any)!.Invoke(s.R.Radio, new object[] { s.Slices[1] });
        Assert.Equal(new[] { "Released 1 extra slice, slice A active" }, ThenSaid(s));
    });

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Nothing_is_said_of_extras_on_a_connection_that_ended(int door) => On(3, rx: 0, tx: 0, (s, _) =>
    {
        ExtrasDoor(s, door)();
        s.R.Transport.Reconnect();
        Assert.Empty(ThenSaid(s));
    }, goes: _ => false);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Extras_that_cannot_be_asked_for_are_said_as_a_failure_at_the_press(int door) => On(2, rx: 0, tx: 0, (s, _) =>
    {
        object queue = typeof(FlexBase).GetField("q", Any)!.GetValue(s.Rig)!;
        queue.GetType().GetProperty("MainLoop")!.SetValue(queue, false);
        Assert.Equal(new[] { Lexicon.Get("audio.fields.could_not_release_slice") }, ExtrasDoor(s, door)());
    });

    [Fact]
    public void The_answer_to_a_press_cuts_in_and_a_later_one_and_the_refusal_in_an_over_do_not()
    {
        Assert.True(new SliceDoors.Answer("", VerbosityLevel.Terse, null).CutsIn);
        Assert.False(new SliceDoors.Answer("", VerbosityLevel.Terse, () => true).CutsIn);
        Assert.False(new SliceDoors.Answer("", VerbosityLevel.Critical, null) { InAnOver = true }.CutsIn);
    }

    /// <summary>No door asks the radio itself: three create, four release the extras.</summary>
    [Fact]
    public void Every_door_goes_the_one_road()
    {
        string folder = Path.Combine(RepoPaths.RequireRoot(), "JJFlexWpf");
        var sources = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\"))
            .Select(f => (Name: Path.GetFileName(f), Text: File.ReadAllText(f))).ToList();
        string[] With(string call) => sources.Where(x => x.Text.Contains(call, StringComparison.Ordinal)).Select(x => x.Name).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "FreqOutHandlers.cs", "NativeMenuBar.cs", "ScreenFieldsPanel.xaml.cs" }, With("SliceDoors.Create("));
        Assert.Equal(new[] { "FreqOutHandlers.cs", "KeyCommands.cs", "NativeMenuBar.cs", "ScreenFieldsPanel.xaml.cs" }, With("SliceDoors.ReleaseExtras("));
        Assert.Equal(new[] { "SliceDoors.cs" }, With("ig.ReleaseAllExtraSlices("));
        Assert.Empty(With("ig.NewSlice("));
        Assert.Equal(new[] { "SliceDoors.cs" }, With("ig.CreateSlice("));
    }
}
