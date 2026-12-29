using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Xunit;
using static JJFlexWpf.Tests.DisconnectHomeTests;
using Layout = JJFlexWpf.Tests.MetersReconnectTests.Layout;

namespace JJFlexWpf.Tests;

/// <summary>
/// After a connection falls nobody has closed the radio, so it is still
/// assigned and its power flag still set (#1596). Nothing that asks the radio
/// to do something may take that for a radio that is on (#1619); what ends a
/// transmission goes on as it did.
/// </summary>
/// <remarks>On <see cref="DisconnectHomeTests"/>' Home: no window, and the drop is the radio's own report.</remarks>
public sealed class AfterTheDropTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static string NoRadio => Lexicon.Get("connect.command_needs_radio");

    /// <summary>A push-to-talk controller on this Home, asking what the window's own asks at its power-on.</summary>
    private static void WithPtt(Layout h, Action<PttSafetyController> body)
    {
        var ptt = new PttSafetyController(() => h.Rig, () => h.Main.RadioPowerOn,
            new PttConfig { ChirpEnabled = false, SpeechEnabled = false });
        Put(h, "_pttController", ptt);
        try { body(ptt); }
        finally
        {
            if (ptt.IsTransmitting) ptt.EscapeUnlock();
            ptt.Dispose();
        }
    }

    [Fact]
    public void The_window_no_longer_calls_a_dropped_radio_on_and_does_again_when_it_is_back() => RunOnTheAir((h, transport) =>
    {
        Assert.True(h.Main.RadioPowerOn);
        Falls(transport);
        Assert.False(h.Main.RadioPowerOn);
        Assert.True((bool)Get(h, "_radioPowerOn")!);   // the flag itself stays: a power-on that comes back is no new connect
        transport.Reconnect();
        Layout.Drain();
        Assert.True(h.Main.RadioPowerOn);
    });

    /// <summary>The commands that ask the radio for something say that there is none, as they do on the no-radio Home.</summary>
    [Theory]
    [InlineData("the frequency", "connect.home.no_radio")]
    [InlineData("a mode", "connect.command_needs_radio")]
    [InlineData("the next mode", "connect.command_needs_radio")]
    [InlineData("a 60 meter channel", "connect.command_needs_radio")]
    [InlineData("the transmit lock from any program", "connect.no_radio.plain")]
    [InlineData("push to talk from any program", "connect.no_radio.plain")]
    [InlineData("push to talk in a dialog", "connect.no_radio.plain")]
    public void A_command_after_the_drop_says_there_is_no_radio(string what, string sentence) => RunOnTheAir((h, transport) => WithPtt(h, ptt =>
    {
        h.Main.OpenParms = new FlexBase.OpenParms { ProgramName = "JJFlexTests", FormatFreq = hz => "14.100" };
        Action press = what switch
        {
            "the frequency" => h.Main.SpeakFrequency,
            "a mode" => () => h.Main.SetMode("LSB"),
            "the next mode" => () => h.Main.CycleMode(1),
            "a 60 meter channel" => () => h.Main.SixtyMeterChannelNavigate(1),
            "the transmit lock from any program" => h.Main.HandleSystemWideLockToggle,
            "push to talk from any program" => () => h.Main.HandleSystemWidePttEdge(true),
            _ => () => h.Main.HandleDialogPttEdge(true),
        };
        Falls(transport);
        var said = FrequencyRowRig.Said(press);
        Assert.Equal(new[] { Lexicon.Get(sentence, ScreenReaderOutput.CurrentVerbosity) }, said);
        Assert.False(ptt.IsTransmitting);
    }));

    /// <summary>The control: with the radio there, the frequency is said, not the sentence for none.</summary>
    [Fact]
    public void With_the_radio_there_the_frequency_is_said() => RunOnTheAir((h, _) =>
    {
        h.Main.OpenParms = new FlexBase.OpenParms { ProgramName = "JJFlexTests", FormatFreq = hz => "14.100" };
        var said = FrequencyRowRig.Said(h.Main.SpeakFrequency);
        Assert.NotEmpty(said);
        Assert.DoesNotContain(Lexicon.Get("connect.home.no_radio"), said);
    });

    // ── Home's own keys ──

    [DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] state);

    /// <summary>One key through the window's own handler, the keyboard on the frequency display.</summary>
    private static (bool Taken, List<string> Said) OnHome(Layout h, Key key, ModifierKeys mods = ModifierKeys.None)
    {
        var flags = typeof(UIElement).Assembly.GetType("System.Windows.CoreFlags")!;
        typeof(UIElement).GetMethod("WriteFlag", Any)!.Invoke(h.FreqOut, new[] { Enum.Parse(flags, "IsKeyboardFocusWithinCache"), true });
        Put(h, "FieldsPanel", h.Main.FieldsPanel ?? new JJFlexWpf.Controls.ScreenFieldsPanel());
        var e = FrequencyRowRig.KeyDown(key);
        e.RoutedEvent = Keyboard.PreviewKeyDownEvent;
        var keys = new byte[256];
        if (mods.HasFlag(ModifierKeys.Shift)) keys[0x10] = keys[0xA0] = 0x80;
        if (mods.HasFlag(ModifierKeys.Control)) keys[0x11] = keys[0xA2] = 0x80;
        SetKeyboardState(keys);
        List<string> said;
        try
        {
            said = FrequencyRowRig.Said(() =>
                typeof(MainWindow).GetMethod("MainWindow_PreviewKeyDown", Any)!.Invoke(h.Main, new object[] { h.Main, e }));
        }
        finally { SetKeyboardState(new byte[256]); }
        return (e.Handled, said);
    }

    /// <summary>The keys that would transmit or change the filter, on Home during the wait.</summary>
    [Theory]
    [InlineData(Key.Space, ModifierKeys.Control)]
    [InlineData(Key.Space, ModifierKeys.Shift)]
    [InlineData(Key.OemOpenBrackets, ModifierKeys.None)]
    [InlineData(Key.OemCloseBrackets, ModifierKeys.Shift)]
    public void A_key_on_Home_after_the_drop_says_there_is_no_radio(Key key, ModifierKeys mods) => RunOnTheAir((h, transport) => WithPtt(h, ptt =>
    {
        if (key != Key.Space) Put(h, "_freqOutHandlers", new FreqOutHandlers(h.Main));
        Falls(transport);
        var (taken, said) = OnHome(h, key, mods);
        Assert.True(taken);
        Assert.Equal(new[] { NoRadio }, said);
        Assert.False(ptt.IsTransmitting);
    }));

    // ── What ends a transmission goes on as it did ──

    /// <summary>The fall's own unkey never reached the controller, nor what it remembers of the key.</summary>
    private static void FallsWithTheKeyStillUp(Layout h, ReportingRadio.FakeTransport transport, PttSafetyController ptt)
    {
        var remembers = typeof(MainWindow).GetField("_pttHeldThroughDrop", Any)!;
        Put(h, "_pttController", null);
        Falls(transport);
        Put(h, "_pttController", ptt);
        remembers.SetValue(h.Main, Activator.CreateInstance(remembers.FieldType, nonPublic: true));
    }

    /// <summary>
    /// A transmission still up after the drop, whatever kept it: the lock ends
    /// it at each door that has one.
    /// </summary>
    [Theory]
    [InlineData("from any program")]
    [InlineData("the Transmit button")]
    [InlineData("on Home")]
    [InlineData("Escape on Home")]
    public void The_end_of_a_transmission_is_never_refused_after_the_drop(string door) => RunOnTheAir((h, transport) => WithPtt(h, ptt =>
    {
        h.Call("ToggleTransmit");
        Assert.Equal(PttSafetyController.PttState.Locked, ptt.State);
        FallsWithTheKeyStillUp(h, transport, ptt);
        Assert.Equal(PttSafetyController.PttState.Locked, ptt.State);

        switch (door)
        {
            case "from any program": h.Main.HandleSystemWideLockToggle(); break;
            case "the Transmit button": h.Call("ToggleTransmit"); break;
            case "on Home": OnHome(h, Key.Space, ModifierKeys.Shift); break;
            default: OnHome(h, Key.Escape); break;
        }
        Assert.Equal(PttSafetyController.PttState.Idle, ptt.State);
    }));

    /// <summary>And a held key's own release, from another program.</summary>
    [Fact]
    public void A_held_keys_release_is_never_refused_after_the_drop() => RunOnTheAir((h, transport) => WithPtt(h, ptt =>
    {
        h.Main.HandleSystemWidePttEdge(true);
        Assert.Equal(PttSafetyController.PttState.PttHold, ptt.State);
        FallsWithTheKeyStillUp(h, transport, ptt);
        h.Main.HandleSystemWidePttEdge(false);
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); ptt.IsTransmitting && clock.Elapsed < TimeSpan.FromSeconds(5); System.Threading.Thread.Sleep(10))
            Layout.Drain();
        Assert.False(ptt.IsTransmitting);
    }));

    // ── Show Field Panel ──

    private static List<string> PressShowFieldPanel(Layout h)
    {
        var menu = (NativeMenuBar)RuntimeHelpers.GetUninitializedObject(typeof(NativeMenuBar));
        typeof(NativeMenuBar).GetField("_window", Any)!.SetValue(menu, h.Main);
        return FrequencyRowRig.Said(() =>
        {
            string before = ScreenReaderOutput.RecentMessages.First();
            typeof(NativeMenuBar).GetMethod("ToggleFieldPanel", Any)!.Invoke(menu, null);
            // Said half a second after the menu closes.
            for (var clock = System.Diagnostics.Stopwatch.StartNew();
                ScreenReaderOutput.RecentMessages.First() == before && clock.Elapsed < TimeSpan.FromSeconds(10); System.Threading.Thread.Sleep(10))
                Layout.Drain();
        });
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Show_Field_Panel_after_the_drop_keeps_the_no_radio_Home_and_his_choice(bool chosen, bool pageUp) => RunOnTheAir((h, transport) =>
    {
        h.Main.FieldsPanelUserVisible = chosen;
        h.Main.ApplyUIMode(MainWindow.UIMode.Radio);
        Falls(transport);
        if (pageUp) typeof(MainWindow).GetMethod("RescueGraceTimer_Tick", Any)!.Invoke(h.Main, new object?[] { null, EventArgs.Empty });

        Assert.Equal(new[] { NoRadio }, PressShowFieldPanel(h));
        Assert.Equal(Visibility.Collapsed, h.Fields.Visibility);
        Assert.Equal(chosen, h.Main.FieldsPanelUserVisible);

        transport.Reconnect();
        Layout.Drain();
        Assert.Equal(chosen ? Visibility.Visible : Visibility.Collapsed, h.Fields.Visibility);
    });

    /// <summary>The page of a start with no radio is the same: nothing fell, and there is still no radio for the fields.</summary>
    [Fact]
    public void Show_Field_Panel_on_the_page_of_a_start_with_no_radio_keeps_the_choice() => Run(h =>
    {
        h.Rescue();
        Assert.Equal(new[] { NoRadio }, PressShowFieldPanel(h));
        Assert.Equal((Visibility.Collapsed, true), (h.Fields.Visibility, h.Main.FieldsPanelUserVisible));
    });

    /// <summary>The control: with the radio there the row hides and shows, and the choice is kept.</summary>
    [Fact]
    public void Show_Field_Panel_with_the_radio_there_is_the_choice() => RunOnTheAir((h, _) =>
    {
        PressShowFieldPanel(h);
        Assert.Equal((Visibility.Collapsed, false), (h.Fields.Visibility, h.Main.FieldsPanelUserVisible));
        PressShowFieldPanel(h);
        Assert.Equal((Visibility.Visible, true), (h.Fields.Visibility, h.Main.FieldsPanelUserVisible));
    });

    // ── The session's first power-on comes after the drop ──

    private static int ConnectTones(string transcript) => File.Exists(transcript)
        ? Regex.Matches(ReadShared(transcript), "ConnectSuccessTone").Count : 0;

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return new StreamReader(stream).ReadToEnd();
    }

    /// <summary>
    /// No connect tone, and none of the radio's connect settings, for a radio
    /// that has gone, before its power-on notice or during it, when Home has not
    /// heard of the drop yet; both when it is back, once. And the offer to put
    /// back what a listen-back left, with them.
    /// </summary>
    [Theory]
    [InlineData("before")]
    [InlineData("during")]
    [InlineData("during, and back before Home heard of it")]
    [InlineData("")]
    public void A_first_power_on_after_the_drop_waits_with_the_tone_and_the_connect_settings(string dropped) => RunOnTheAir((h, transport) => DuringAConnect(() =>
    {
        bool drops = dropped.Length > 0;
        int offers = 0;
        Put(h, "_offerRecovery", (Func<FlexBase, System.Threading.Tasks.Task>)(rig => { Assert.True(rig.IsConnected); offers++; return System.Threading.Tasks.Task.CompletedTask; }));
        string transcript = Path.Combine(RadioConfig.AppDataRoot, "after-the-drop-" + Guid.NewGuid().ToString("N") + ".txt");
        typeof(FlexBase).GetProperty(nameof(FlexBase.SelectedRadioSerial))!.GetSetMethod(true)!.Invoke(h.Rig, new object[] { "9999-0000-1619-0001" });
        Assert.Null(h.Rig.PendingListenbackRecovery);   // asked at a connect: anything there would raise its box
        var pcAudio = typeof(FlexBase).GetField("_PCAudio", Any)!;
        pcAudio.SetValue(h.Rig, true);   // as a connect from outside the house leaves it
        string pcOn = Lexicon.Get("audio.pc_audio.on_home");
        Put(h, "_radioPowerOn", false);
        OutputChannelRecorder.Configure(render: false, record: true, explicitPath: transcript);
        try
        {
            if (dropped == "before") transport.Fall();
            var atPowerOn = FrequencyRowRig.Said(() =>
            {
                if (dropped.StartsWith("during", StringComparison.Ordinal))
                {
                    Put(h, "_radioPowerOn", true);   // the notice has got as far as its last step
                    transport.Fall();
                    Call(h, "RadioArrived", true);
                    Assert.Equal(0, ConnectTones(transcript));
                    Call(h, "BriefingEndsWithoutRadio");   // and to its end
                }
                else PowersOnToTheEnd(h);
                if (!dropped.EndsWith("heard of it", StringComparison.Ordinal)) Layout.Drain();
            });
            Assert.Equal(drops ? 0 : 1, ConnectTones(transcript));
            Assert.Equal(drops ? 0 : 1, offers);
            if (!drops) return;
            Assert.DoesNotContain(atPowerOn, s => s.Contains(pcOn, StringComparison.Ordinal));

            var back = FrequencyRowRig.Said(() => { transport.Reconnect(); Layout.Drain(); });
            Assert.Equal(1, ConnectTones(transcript));
            Assert.Contains(back, s => s.Contains(pcOn, StringComparison.Ordinal));
            Assert.Equal(1, offers);

            Falls(transport);   // and a later drop and return is no connect
            var again = FrequencyRowRig.Said(() => { transport.Reconnect(); Layout.Drain(); });
            Assert.Equal(1, ConnectTones(transcript));
            Assert.DoesNotContain(again, s => s.Contains(pcOn, StringComparison.Ordinal));
            Assert.Equal(1, offers);
        }
        finally
        {
            OutputChannelRecorder.Configure(render: false, record: false);
            pcAudio.SetValue(h.Rig, false);
        }
    }));

    /// <summary>The radio went after it had arrived and before the offer had its turn: it is made when the radio is back, once.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_offer_to_put_back_waits_for_a_radio_that_fell_before_its_turn(bool sameRadio) => RunOnTheAir((h, transport) =>
    {
        int offers = 0;
        Put(h, "_offerRecovery", (Func<FlexBase, System.Threading.Tasks.Task>)(rig => { Assert.True(rig.IsConnected); offers++; return System.Threading.Tasks.Task.CompletedTask; }));
        Call(h, "OfferRecoverySoon", h.Rig);
        if (!sameRadio) h.Main.RigControl = null;
        else transport.Fall();
        Layout.Drain();
        Assert.Equal(0, offers);
        if (!sameRadio) { h.Main.RigControl = h.Rig; return; }
        for (int back = 0; back < 2; back++)
        {
            transport.Reconnect();
            Layout.Drain();
            Assert.Equal(1, offers);
            Falls(transport);
        }
    });

    /// <summary>Nor is it lost when the radio is back before Home has heard that it went.</summary>
    [Fact]
    public void The_offer_is_made_too_when_the_radio_is_back_before_Home_heard_of_the_drop() => RunOnTheAir((h, transport) =>
    {
        int offers = 0;
        Put(h, "_offerRecovery", (Func<FlexBase, System.Threading.Tasks.Task>)(rig => { Assert.True(rig.IsConnected); offers++; return System.Threading.Tasks.Task.CompletedTask; }));
        Call(h, "OfferRecoverySoon", h.Rig);
        h.Main.Dispatcher.BeginInvoke(new Action(() => { Assert.Equal(0, offers); transport.Reconnect(); }));
        transport.Fall();   // its notice comes after both of them
        Layout.Drain();
        Assert.Equal(1, offers);
    });

    /// <summary>The Morse sign for "connected", a second after the connect: not for a radio that has gone in that second.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("drops")]
    [InlineData("another radio")]
    public void The_connected_sign_asks_again_when_its_second_is_up(string meanwhile) => RunOnTheAir((h, transport) =>
    {
        int signs = 0;
        var was = ScreenReaderOutput.PlayCwBT;
        ScreenReaderOutput.PlayCwBT = () => { signs++; return System.Threading.Tasks.Task.CompletedTask; };
        try
        {
            var sign = (System.Threading.Tasks.Task)typeof(MainWindow).GetMethod("PlayConnectedSignSoon", Any)!.Invoke(h.Main, new object[] { h.Rig })!;
            if (meanwhile == "drops") transport.Fall();
            else if (meanwhile.Length > 0) h.Main.RigControl = null;
            Assert.True(sign.Wait(TimeSpan.FromSeconds(10)));
        }
        finally { ScreenReaderOutput.PlayCwBT = was; h.Main.RigControl = h.Rig; }
        Assert.Equal(meanwhile.Length == 0 ? 1 : 0, signs);
    });

    // ── Every reader has been decided ──

    /// <summary>
    /// The members that ask the flag alone, each with why it does not matter to
    /// it that the connection fell. Anything else asks
    /// <see cref="MainWindow.RadioPowerOn"/>'s question.
    /// </summary>
    private static readonly Dictionary<string, string> AsksTheFlagAlone = new()
    {
        ["RadioIsOnHome"] = "the question itself",
        ["UpdateStatus"] = "a poll that asks for the connection first, and the note of a failed one",
        ["RadioFellFromHome"] = "the drop: which words the status line gets",
        ["FallenRadioBack"] = "the return: the same line",
        ["DisconnectForOperator"] = "a Disconnect that failed gives back what was there",
        ["RadioStayed"] = "the same",
        ["MainWindow_PreviewKeyDown"] = "Escape out of a mode, and the end of a transmission; what starts one is refused inside",
        ["HandleSystemWideLockToggle"] = "ends a transmission; a start is refused beside it",
        ["PttEdgeFromOutsideHome"] = "the same",
        ["ToggleTransmit"] = "the same",
        ["UnwireRadioEvents"] = "writes it",
        ["ConnectedEventHandler"] = "traces it and turns the power off",
        ["PowerNowOn"] = "writes it, and reads whether it was off; and the meter a drop leaves on screen is kept in the settings in hand",
        ["PowerNowOffInternal"] = "writes it",
        ["AntennaTuneButton_Click"] = "the button is away after a drop, and its press may be a stop",
        ["AntennaTuneButton_MouseEnter"] = "the button is away after a drop",
        ["AntennaTuneButton_MouseLeave"] = "the button is away after a drop",
        ["TuneToggleButton_Click"] = "the button is away after a drop, and its press may be a stop",
        ["SixtyMeterChannelNavigate"] = "silent when off; the drop is answered beside it",
        ["CycleModeQuietly"] = "the same",
        ["SetMode"] = "the same",
        ["AnnounceTuneWhenTheRadioAnswers"] = "asks for the connection too",
        ["WatchAtuStartForRefusal"] = "asks for the connection too",
    };

    [Fact]
    public void Every_reader_of_the_power_flag_has_been_decided()
    {
        string source = File.ReadAllText(Path.Combine(RepoRoot(), "JJFlexWpf", "MainWindow.xaml.cs"));
        var member = new Regex(@"^    (?:\[.*\]\s*)?(?:public|private|internal|protected)[^=;(]*?\b(\w+)\s*(?:\(|=>|\{|$)");
        string current = "";
        var readers = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string line in source.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            if (member.Match(line) is { Success: true } m) current = m.Groups[1].Value;
            string code = line.Split("//")[0];
            if (code.Contains("_radioPowerOn", StringComparison.Ordinal) && !code.Contains("private bool _radioPowerOn;", StringComparison.Ordinal))
                readers.Add(current);
        }
        Assert.Equal(string.Join("\n", AsksTheFlagAlone.Keys.OrderBy(k => k, StringComparer.Ordinal)), string.Join("\n", readers));
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "JJFlexRadio.sln"))) return dir.FullName;
        throw new InvalidOperationException("the repository's root was not found");
    }
}
