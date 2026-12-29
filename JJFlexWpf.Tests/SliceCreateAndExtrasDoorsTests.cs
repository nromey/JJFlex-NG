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
    /// <param name="takes">The new slice comes as the one you listen on and transmit on.</param>
    /// <param name="meanwhile">Done as the radio is asked and again once the slice is there, told which.</param>
    private static void Creates(Station s, int arrivals, bool takes = false, Action<bool>? meanwhile = null)
    {
        typeof(Radio).GetField("_model", Any)!.SetValue(s.R.Radio, "FLEX-6600");
        var pans = (List<Panadapter>)typeof(FlexBase).GetField("myPanAdapters", Any)!.GetValue(s.Rig)!;
        Panadapter Pan() => (Panadapter)RuntimeHelpers.GetUninitializedObject(typeof(Panadapter));
        while (pans.Count < s.Rig.MyNumSlices) pans.Add(Pan());
        s.R.Transport.AfterWrite = wire =>
        {
            // One slice transmits and one is listened on: the radio says so of the others at once.
            if (System.Text.RegularExpressions.Regex.Match(wire, @"\|slice set (\d+) (tx|active)=1") is { Success: true } set)
                foreach (Slice other in s.Slices.Where(slice => slice.Index != int.Parse(set.Groups[1].Value)))
                    typeof(Slice).GetField(set.Groups[2].Value == "tx" ? "_isTransmitSlice" : "_active", Any)!.SetValue(other, false);
            if (!wire.Contains("panafall create", StringComparison.Ordinal) || arrivals-- <= 0) return;
            meanwhile?.Invoke(false);
            pans.Add(Pan());
            int index = s.Rig.MyNumSlices;
            foreach (Slice other in takes ? s.Slices : new())   // the radio has one of each
            {
                typeof(Slice).GetField("_isTransmitSlice", Any)!.SetValue(other, false);
                typeof(Slice).GetField("_active", Any)!.SetValue(other, false);
            }
            typeof(Station).GetMethod("Add", Any)!.Invoke(s, new object[] { index, takes, takes, 7.150 });
            meanwhile?.Invoke(true);
        };
    }

    /// <summary>What the radio was told about which slice to listen on ("active") or transmit on ("tx"), in order.</summary>
    private static string[] Told(Station s, string what)
    {
        lock (s.R.Transport.Written)
            return s.R.Transport.Written.Select(w => System.Text.RegularExpressions.Regex.Match(w, @"\|slice set (\d+) " + what + @"=(\d)"))
                .Where(m => m.Success).Select(m => (char)('A' + int.Parse(m.Groups[1].Value)) + (m.Groups[2].Value == "1" ? "" : " off")).ToArray();
    }

    /// <summary>
    /// A choice of slice made after the new one was asked for stands, whenever
    /// it was made and whether or not the new slice came as the one in use; and
    /// nothing older is sent to the radio on the way (#1617).
    /// </summary>
    [Theory]
    [InlineData("tx", "at once", false)]
    [InlineData("tx", "at once", true)]
    [InlineData("tx", "asked", false)]
    [InlineData("tx", "asked", true)]
    [InlineData("tx", "there", false)]
    [InlineData("tx", "there", true)]
    [InlineData("tx", "put back", true)]
    [InlineData("active", "at once", false)]
    [InlineData("active", "at once", true)]
    [InlineData("active", "asked", false)]
    [InlineData("active", "asked", true)]
    [InlineData("active", "there", false)]
    [InlineData("active", "there", true)]
    [InlineData("active", "put back", true)]
    public void A_choice_made_since_stands_and_nothing_older_is_sent(string what, string when, bool takes) => On(2, rx: 0, tx: 0, (s, _) =>
    {
        bool tx = what == "tx";
        void Choose() { if (tx) s.Rig.TXVFO = 1; else s.Rig.RXVFO = 1; }
        Creates(s, arrivals: 1, takes, there => { if (when == (there ? "there" : "asked")) Choose(); });
        CreateDoor(s, 1).Press();
        if (when == "at once") Choose();
        if (when == "put back") { RunOne(s); Choose(); }   // what was put back is on the queue, not sent
        s.RunQueue();
        Assert.Equal(new[] { "B" }, Told(s, what));
        // The other one was not chosen anew: put back if the new slice took it, and otherwise not touched.
        Assert.Equal(takes ? new[] { "A" } : Array.Empty<string>(), Told(s, tx ? "active" : "tx"));
        Assert.Equal(tx ? (0, 1) : (1, 0), (s.Rig.RXVFO, s.Rig.TXVFO));
    });

    /// <summary>Nothing chosen since: what the new slice took is put back, by identity.</summary>
    [Fact]
    public void What_the_new_slice_took_is_put_back_when_nothing_was_chosen_since() => On(2, rx: 1, tx: 0, (s, _) =>
    {
        Creates(s, arrivals: 1, takes: true);
        CreateDoor(s, 1).Press();
        s.RunQueue();
        Assert.Equal(new[] { "B" }, Told(s, "active"));
        Assert.Equal(new[] { "A" }, Told(s, "tx"));
        Assert.Equal((1, 0), (s.Rig.RXVFO, s.Rig.TXVFO));
    });

    /// <summary>Another program moved you, by the radio's own report, to a slice that was there before: the new one did not do that, so it is not undone.</summary>
    [Fact]
    public void What_the_radio_moved_meanwhile_is_left_alone() => On(2, rx: 0, tx: 0, (s, _) =>
    {
        void Reports(int slice, string what, bool on) => typeof(Slice).GetMethod("_Update" + what, Any)!.Invoke(s.Slices[slice], new object[] { on, false });
        Creates(s, arrivals: 1, takes: false, there =>
        {
            if (there) return;
            Reports(0, "IsTransmitSlice", false);
            Reports(1, "IsTransmitSlice", true);
            typeof(FlexBase).GetField("_RXVFO", Any)!.SetValue(s.Rig, 1);
        });
        CreateDoor(s, 1).Press();
        s.RunQueue();
        Assert.Empty(Told(s, "active").Concat(Told(s, "tx")));
        Assert.Equal((1, 1), (s.Rig.RXVFO, s.Rig.TXVFO));
    });

    /// <summary>The new slice itself chosen, before the request is finished with: that is a choice too.</summary>
    [Fact]
    public void The_new_slice_can_be_chosen_as_soon_as_it_is_there() => On(2, rx: 0, tx: 0, (s, _) =>
    {
        Creates(s, arrivals: 1, takes: true, there => { if (there) { s.Rig.RXVFO = 2; s.Rig.TXVFO = 2; } });
        CreateDoor(s, 1).Press();
        s.RunQueue();
        Assert.Empty(Told(s, "active").Concat(Told(s, "tx")));
        Assert.Equal((2, 2), (s.Rig.RXVFO, s.Rig.TXVFO));
    });

    /// <summary>Chosen that no slice transmits, before the request or after it: a new slice does not end that.</summary>
    [Theory]
    [InlineData("before", false)]
    [InlineData("before", true)]
    [InlineData("at once", false)]
    [InlineData("at once", true)]
    [InlineData("asked", false)]
    [InlineData("asked", true)]
    public void No_transmit_slice_stays_chosen(string when, bool takes) => On(2, rx: 0, tx: 0, (s, _) =>
    {
        Creates(s, arrivals: 1, takes, there => { if (!there && when == "asked") s.Rig.ClearTransmitSlice(); });
        if (when == "before") s.Rig.ClearTransmitSlice();
        CreateDoor(s, 1).Press();
        if (when == "at once") s.Rig.ClearTransmitSlice();
        s.RunQueue();
        Assert.DoesNotContain(Told(s, "tx"), t => t.Length == 1);
        Assert.False(s.Rig.HasTransmitSlice);
        Assert.DoesNotContain(s.Slices, slice => slice.IsTransmitSlice);
    });

    /// <summary>The extras of A are asked to go, B transmits, and before the queue runs C or A itself is chosen to transmit.</summary>
    [Theory]
    [InlineData(2)]   // C is going too, so transmit goes to A, which stays
    [InlineData(0)]
    public void Releasing_the_extras_never_sends_transmit_to_one_that_is_going(int chosen) => On(3, rx: 0, tx: 1, (s, _) =>
    {
        ExtrasDoor(s, 1)();
        s.Rig.TXVFO = chosen;
        s.RunQueue();
        Assert.Equal(new[] { "A" }, Told(s, "tx"));
        Assert.Equal((0, 0, 1), (s.Rig.RXVFO, s.Rig.TXVFO, s.Rig.MyNumSlices));
    });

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
