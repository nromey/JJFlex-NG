using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using JJFlexWpf.Tests.Infrastructure;
using Radios;
using Radios.StationConnect;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// The mode layer (JJ key M, #518): each letter asks the radio for its mode by
/// the window's own road, a mode the radio does not list is refused, the layer
/// stays open, and Escape puts back the mode the layer opened in.
/// </summary>
/// <remarks>
/// Windowless: an MTA thread, and <see cref="TuningDoorTargetTests.Station"/>'s
/// uninitialized <see cref="MainWindow"/> over the vendored radio on a transport
/// that writes nowhere. What the reader says and the real radio's timing are the
/// bench's.
/// </remarks>
public sealed class ModeLayerTests : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private TuningDoorTargetTests.Station _station = null!;
    private readonly VerbosityLevel _verbosityBefore;
    private readonly string[]? _cycleBefore;
    private int _loggingAsked;

    public ModeLayerTests()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        Assert.True(QuietRun.Silenced, "Refusing: " + QuietRun.Describe());
        Assert.True(TestSettingsRoot.Isolated, "Refusing: " + TestSettingsRoot.Failure);
        Lexicon.Load(Lexicon.Partitions);
        SpeechStateReset.Now();        // a refusal waits behind a safety sentence, so one left by the class before would hold it
        _verbosityBefore = ScreenReaderOutput.CurrentVerbosity;
        ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
        _cycleBefore = AccessibilityConfig.Current.ModeCycleModes;
        AccessibilityConfig.Current.ModeCycleModes = null;   // the cycle as shipped

        UseStation(new TuningDoorTargetTests.Station(split: false));
    }

    private void UseStation(TuningDoorTargetTests.Station station)
    {
        _station?.Dispose();
        _station = station;
        typeof(MainWindow).GetField("_radioPowerOn", Any)!.SetValue(_station.Main, true);
        typeof(FlexBase).GetField("_RXMode", Any)!.SetValue(_station.Rig, "USB");
        Assert.Equal("USB", _station.Rig.Mode);
    }

    public void Dispose()
    {
        ScreenReaderOutput.CurrentVerbosity = _verbosityBefore;
        AccessibilityConfig.Current.ModeCycleModes = _cycleBefore;
        try { _station.Dispose(); } catch { }
    }

    private bool _presenting;

    private KeyCommands Commands() => new(new KeyCommandContext
    {
        GetRigControl = () => _station.Rig,
        GetPower = () => true,
        GetMainWindow = () => _presenting ? null : _station.Main,
    }, setDefault: true) { LayerWindowProbe = () => null };

    private KeyCommands Open()
    {
        var commands = Commands();
        Press(commands, Keys.J | Keys.Control);
        Press(commands, Keys.M);
        Assert.Equal("mode", Assert.Single(commands.LiveValueLayer!.Targets).Id);
        return commands;
    }

    private static void Press(KeyCommands commands, Keys k) => Assert.True(commands.DoCommand(k, fromDialog: false));

    /// <summary>The modes asked of the radio, in order, the slice's own list left as the radio would have it.</summary>
    private List<string> Asked()
    {
        _station.RunQueue();
        string[] lines;
        lock (_station.R.Transport.Written) lines = _station.R.Transport.Written.ToArray();
        return lines.Where(l => l.Contains("|slice set 0 mode=", StringComparison.Ordinal))
            .Select(l => l.Substring(l.IndexOf("mode=", StringComparison.Ordinal) + 5).Trim().ToUpperInvariant()).ToList();
    }

    private static string? SpokenAfter(Action press)
    {
        string marker = "marker " + Guid.NewGuid().ToString("N");
        ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
        press();
        string? first = ScreenReaderOutput.RecentMessages.FirstOrDefault();
        return first == marker ? null : first;
    }

    [Theory]
    [InlineData(Keys.L, "LSB")]
    [InlineData(Keys.C, "CW")]
    [InlineData(Keys.A, "AM")]
    [InlineData(Keys.F, "FM")]
    [InlineData(Keys.S, "SAM")]
    [InlineData(Keys.D, "DIGU")]
    [InlineData(Keys.D | Keys.Shift, "DIGL")]
    [InlineData(Keys.D | Keys.Alt, "DSB")]
    public void Each_letter_asks_for_its_mode_says_it_in_words_and_the_layer_stays(Keys key, string mode)
    {
        var commands = Open();
        string? said = SpokenAfter(() => Press(commands, key));
        Assert.Equal(new[] { mode }, Asked());
        Assert.Equal(ModeWords.Spoken(mode), said);
        Assert.True(commands.LiveValueLayer!.IsLive);

        // U comes back to where the slice was.
        Press(commands, Keys.U);
        Assert.Equal(new[] { mode, "USB" }, Asked());
    }

    [Fact]
    public void A_mode_this_radio_does_not_list_is_refused_and_nothing_is_asked()
    {
        // The 8600's own list has no DSB.
        _station.Slices[0].ModeList = "LSB,USB,AM,CW,DIGL,DIGU,SAM,FM,NFM,DFM,RTTY".Split(',').ToList();
        var radio = _station.R.Radio;
        ((System.Collections.IList)radio.GetType().GetField("_slices", Any)!.GetValue(radio)!).Add(_station.Slices[0]);
        typeof(Flex.Smoothlake.FlexLib.Radio).GetField("_clientHandle", Any)!.SetValue(radio, _station.Slices[0].ClientHandle);
        Assert.DoesNotContain("DSB", ModeCycle.KnownModes(_station.Rig.RadioModeList));

        var commands = Open();
        string? said = SpokenAfter(() => Press(commands, Keys.D | Keys.Alt));
        Assert.Empty(Asked());
        Assert.Equal(Lexicon.Get("settings.mode.not_on_radio", ("mode", "DSB")), said);
        Assert.True(commands.LiveValueLayer!.IsLive);

        // And Escape has nothing to put back.
        Press(commands, Keys.Escape);
        Assert.Empty(Asked());
    }

    [Fact]
    public void The_brackets_step_the_mode_cycle()
    {
        var commands = Open();
        Assert.Equal("LSB", SpokenAfter(() => Press(commands, Keys.Oem6)));
        Assert.Equal(new[] { "LSB" }, Asked());
        Assert.Equal("USB", SpokenAfter(() => Press(commands, Keys.Oem4)));
        Assert.Equal(new[] { "LSB", "USB" }, Asked());
        Assert.True(commands.LiveValueLayer!.IsLive);
    }

    [Fact]
    public void Space_says_the_mode_and_changes_nothing()
    {
        var commands = Open();
        Press(commands, Keys.D);
        Assert.Equal(new[] { "DIGU" }, Asked());
        Assert.Equal("Digital USB", SpokenAfter(() => Press(commands, Keys.Space)));
        Assert.Equal(new[] { "DIGU" }, Asked());
    }

    // ── The slice you are on (#1568) ──

    /// <summary>A real split: receive on slice A in USB, transmit on slice B in LSB, and the radio transmitting.</summary>
    private void SplitTransmitting()
    {
        UseStation(new TuningDoorTargetTests.Station(split: true));
        ModeOf(1, "LSB");
        SetRig("_TXMode", "LSB");
        SetRig("_Transmit", true);
        Assert.Equal("LSB", _station.Rig.Mode);
        Assert.Equal(2, _station.Rig.MyNumSlices);
    }

    private void ModeOf(int slice, string mode) =>
        typeof(Flex.Smoothlake.FlexLib.Slice).GetField("_demodMode", Any)!.SetValue(_station.Slices[slice], mode);

    /// <summary>The radio takes a slice away, by the app's own handler.</summary>
    private void Remove(int slice) => typeof(FlexBase).GetMethod("sliceRemoved", Any)!.Invoke(_station.Rig,
        new object[] { _station.Slices[slice], new ObservationBinding(new object(), new ConnectionAttempt("test-serial")) });

    [Fact]
    public void On_split_while_transmitting_Space_says_the_mode_of_the_slice_you_are_on()
    {
        SplitTransmitting();
        var commands = Open();
        Assert.Equal("USB", SpokenAfter(() => Press(commands, Keys.Space)));
        Assert.Empty(Asked());
    }

    /// <summary>
    /// The brackets step from that slice's mode too. With one mode in the cycle,
    /// and only the transmit slice in it, the answer is that the mode cannot
    /// change while transmitting, not that you are already there.
    /// </summary>
    [Fact]
    public void On_split_while_transmitting_the_brackets_step_from_the_slice_you_are_on()
    {
        SplitTransmitting();
        var commands = Open();
        AccessibilityConfig.Current.ModeCycleModes = new[] { "LSB" };
        Assert.Equal(Lexicon.Get("settings.mode_layer.transmitting"), SpokenAfter(() => Press(commands, Keys.Oem6)));
        Assert.Empty(Asked());
    }

    /// <summary>The rig keeps the last receive mode after its slice is gone. With no slice left there is no mode to say, whoever is transmitting.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_your_last_slice_gone_no_mode_is_said(bool anotherStationTransmits)
    {
        var commands = Open();
        Remove(0);
        SetRig("_Transmit", anotherStationTransmits);   // the radio's Mox, whoever raised it
        Assert.Equal(0, _station.Rig.MyNumSlices);
        Assert.Equal("USB", _station.Rig.RXMode);       // the control: the old mode is still there to be read
        string none = Lexicon.Get("settings.mode_layer.no_slice");
        Assert.Equal(none, SpokenAfter(() => Press(commands, Keys.Space)));

        AccessibilityConfig.Current.ModeCycleModes = new[] { "USB" };
        Assert.Equal(none, SpokenAfter(() => Press(commands, Keys.Oem6)));
        Assert.Equal(none, SpokenAfter(() => Press(commands, Keys.Oem4)));
        Assert.Empty(Asked());
    }

    /// <summary>The slice you were on goes and another of yours takes over: its mode, not the old one's, before the radio says anything new.</summary>
    [Fact]
    public void With_the_slice_you_were_on_gone_Space_says_the_mode_of_the_one_you_are_on_now()
    {
        UseStation(new TuningDoorTargetTests.Station(split: true));
        ModeOf(1, "CW");
        var commands = Open();
        Remove(0);
        Assert.Equal(1, _station.Rig.MyNumSlices);
        Assert.Equal("USB", _station.Rig.RXMode);
        Assert.Equal("CW", SpokenAfter(() => Press(commands, Keys.Space)));
    }

    [Fact]
    public void A_slice_whose_mode_the_radio_has_not_reported_says_that()
    {
        var commands = Open();
        ModeOf(0, "");
        string waiting = Lexicon.Get("settings.mode_layer.not_reported");
        Assert.NotEqual("settings.mode_layer.not_reported", waiting);
        Assert.Equal(waiting, SpokenAfter(() => Press(commands, Keys.Space)));
        AccessibilityConfig.Current.ModeCycleModes = new[] { "USB" };
        Assert.Equal(waiting, SpokenAfter(() => Press(commands, Keys.Oem6)));
        Assert.Empty(Asked());
    }

    /// <summary>
    /// The rows checked in the Slice menu's Mode submenu as it opens: the menu's
    /// own rows, its own refresh, and Windows' own mark. The menu is never shown.
    /// </summary>
    private List<string> CheckedModeRows()
    {
        var menu = new NativeMenuBar(_station.Main);
        IntPtr slice = CreatePopupMenu();
        Assert.NotEqual(IntPtr.Zero, slice);
        try
        {
            typeof(NativeMenuBar).GetMethod("BuildModeItems", Any)!.Invoke(menu, new object[] { slice });
            IntPtr modes = GetSubMenu(slice, 0);
            menu.HandleInitMenuPopup(modes);
            var rows = new List<(string Text, bool Checked)>();
            for (uint at = 0; at < GetMenuItemCount(modes); at++)
            {
                var text = new System.Text.StringBuilder(256);
                GetMenuStringW(modes, at, text, text.Capacity, ByPosition);
                rows.Add((text.ToString().Split('\t')[0], (GetMenuState(modes, at, ByPosition) & Checked) != 0));
            }
            Assert.Contains("USB", rows.Select(r => r.Text));
            Assert.Contains("LSB", rows.Select(r => r.Text));
            return rows.Where(r => r.Checked).Select(r => r.Text).ToList();
        }
        finally { DestroyMenu(slice); }
    }

    private const uint ByPosition = 0x400, Checked = 8;
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetSubMenu(IntPtr menu, int position);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetMenuItemCount(IntPtr menu);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetMenuState(IntPtr menu, uint item, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetMenuStringW(IntPtr menu, uint item, System.Text.StringBuilder text, int count, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr menu);

    [Fact]
    public void The_Slice_menu_checks_the_mode_of_the_slice_you_are_on()
    {
        Assert.Equal(new[] { "USB" }, CheckedModeRows());   // no split, receiving
        SplitTransmitting();
        Assert.Equal(new[] { "USB" }, CheckedModeRows());
        Remove(0);                                          // the transmit slice, in LSB, is the one left
        Assert.Equal(new[] { "LSB" }, CheckedModeRows());
        Remove(1);
        SetRig("_Transmit", false);
        Assert.Equal(0, _station.Rig.MyNumSlices);
        Assert.Equal("USB", _station.Rig.Mode);             // the control: the old mode is still there to be read
        Assert.Empty(CheckedModeRows());
    }

    [Fact]
    public void The_logging_pane_shows_the_mode_of_the_slice_whose_frequency_it_shows()
    {
        SplitTransmitting();
        var pane = _station.Pane();
        Assert.Equal(14_100_000UL, pane.GetRXFrequency!());
        Assert.Equal("USB", pane.GetMode!());
    }

    [Fact]
    public void Escape_goes_back_to_the_mode_the_layer_opened_in()
    {
        var commands = Open();
        Press(commands, Keys.C);
        Press(commands, Keys.A);
        Assert.Equal(Lexicon.Get("settings.mode_layer.restored"), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Null(commands.LiveValueLayer);
        Assert.Equal(new[] { "CW", "AM", "USB" }, Asked());
    }

    [Fact]
    public void Escape_leaves_a_mode_chosen_somewhere_else_since()
    {
        var commands = Open();
        Press(commands, Keys.C);
        Assert.Equal(new[] { "CW" }, Asked());
        ModeOf(0, "FM");   // another client, or the front panel
        Assert.Equal(Lexicon.Get("settings.mode_layer.closed"), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Equal(new[] { "CW" }, Asked());
    }

    [Fact]
    public void Enter_keeps_the_mode()
    {
        var commands = Open();
        Press(commands, Keys.C);
        Press(commands, Keys.Return);
        Assert.Null(commands.LiveValueLayer);
        Assert.Equal(new[] { "CW" }, Asked());
    }

    [Theory]
    [InlineData(Keys.Up)]
    [InlineData(Keys.Home)]
    [InlineData(Keys.D0)]
    [InlineData(Keys.D7)]
    [InlineData(Keys.Z)]
    [InlineData(Keys.Z | Keys.Alt)]
    public void A_key_the_layer_does_not_have_is_refused_in_its_own_words(Keys key)
    {
        var commands = Open();
        string? said = SpokenAfter(() => Press(commands, key));
        Assert.Contains("Mode layer", said);
        Assert.Empty(Asked());
        Assert.True(commands.LiveValueLayer!.IsLive);
    }

    [Fact]
    public void Alt_F_names_F_and_sets_nothing()
    {
        var commands = Open();
        string? said = SpokenAfter(() => Press(commands, Keys.F | Keys.Alt));
        Assert.StartsWith("F: ", said);
        Assert.Empty(Asked());
        Assert.True(commands.LiveValueLayer!.IsLive);
    }

    // ── The direct keys (#362) ──

    [Fact]
    public void Plain_Alt_and_a_letter_sets_no_mode_and_Alt_Shift_does()
    {
        var commands = Commands();
        foreach (Keys letter in new[] { Keys.U, Keys.L, Keys.C, Keys.A, Keys.F, Keys.D })
            commands.DoCommand(letter | Keys.Alt, fromDialog: false);
        commands.DoCommand(Keys.D | Keys.Alt | Keys.Shift, fromDialog: false);
        Assert.Empty(Asked());

        Press(commands, Keys.F | Keys.Alt | Keys.Shift);
        Press(commands, Keys.C | Keys.Alt | Keys.Shift);
        Assert.Equal(new[] { "FM", "CW" }, Asked());
    }

    [Fact]
    public void Ctrl_f1_on_the_Mode_field_explains_every_mode_the_radio_has()
    {
        string help = ModeHelp.ForField("Mode", new[] { "LSB", "USB", "AM", "CW", "DIGL", "DIGU", "SAM", "FM", "NFM", "DFM", "RTTY" });
        Assert.StartsWith(KeyInventory.SpeakTextFor("Mode", "Mode"), help);
        foreach (string mode in new[] { "usb", "lsb", "cw", "am", "sam", "fm", "digu", "digl", "nfm", "dfm", "rtty" })
            Assert.Contains(Lexicon.Get($"settings.mode_help.{mode}"), help);
        Assert.DoesNotContain(Lexicon.Get("settings.mode_help.dsb"), help);
        Assert.DoesNotContain("DIGU", help);

        // With no list reported, the documented nine; and a mode with no
        // explanation is left out rather than read as a key.
        Assert.Contains(Lexicon.Get("settings.mode_help.dsb"), ModeHelp.ForField("Mode", null));
        Assert.Null(ModeHelp.For("NEWMODE"));
    }

    [Theory]
    [InlineData(Keys.Oem4)]
    [InlineData(Keys.Oem6)]
    public void Held_brackets_step_once_until_a_fresh_press(Keys chord)
    {
        var commands = Open();
        Assert.True(commands.OfferKeyToLiveLayerFirst(chord));
        Assert.Single(Asked());
        typeof(MainWindow).GetField("_registryKeyIsRepeat", Any)!.SetValue(_station.Main, true);
        Assert.True(commands.OfferKeyToLiveLayerFirst(chord));
        Assert.Single(Asked());
        typeof(MainWindow).GetField("_registryKeyIsRepeat", Any)!.SetValue(_station.Main, false);
        Assert.True(commands.OfferKeyToLiveLayerFirst(chord));
        Assert.Equal(2, Asked().Count);
    }

    [Theory]
    [InlineData(Keys.L, "transmitting")]
    [InlineData(Keys.Oem6, "transmitting")]
    [InlineData(Keys.C, "no_slice")]
    [InlineData(Keys.Oem4, "no_slice")]
    [InlineData(Keys.L, "stopped")]
    [InlineData(Keys.Oem6, "stopped")]
    public void A_refused_layer_mode_is_explained_and_never_counted(Keys chord, string reason)
    {
        var commands = Open();
        var rig = _station.Rig;
        if (reason == "transmitting")
            typeof(FlexBase).GetField("_Transmit", Any)!.SetValue(rig, true);
        else if (reason == "no_slice")
            ((System.Collections.IList)typeof(FlexBase).GetField("mySlices", Any)!.GetValue(rig)!).Clear();
        else
        {
            object queue = typeof(FlexBase).GetField("q", Any)!.GetValue(rig)!;
            queue.GetType().GetProperty("MainLoop")!.SetValue(queue, false);
        }
        int before = _station.Main.ModeChoices;
        string? said = SpokenAfter(() => Press(commands, chord));
        Assert.Equal(before, _station.Main.ModeChoices);
        string expected = reason switch
        {
            "transmitting" => Lexicon.Get("settings.mode_layer.transmitting"),
            "no_slice" => Lexicon.Get("settings.mode_layer.no_slice"),
            _ => Lexicon.Get("settings.mode_layer.stopped"),
        };
        Assert.Equal(expected, said);
        Assert.Empty(Asked());
        Assert.True(commands.LiveValueLayer!.IsLive);
    }

    // ── Escape when the way back is refused ──

    private void SetRig(string field, object value) => typeof(FlexBase).GetField(field, Any)!.SetValue(_station.Rig, value);

    private void StopTheQueue()
    {
        object queue = typeof(FlexBase).GetField("q", Any)!.GetValue(_station.Rig)!;
        queue.GetType().GetProperty("MainLoop")!.SetValue(queue, false);
    }

    /// <summary>
    /// On split the rig's Mode is the transmit slice's while transmitting, so
    /// the layer has to know its own change by the receive slice.
    /// </summary>
    [Theory]
    [InlineData("transmitting")]
    [InlineData("transmitting on split")]
    [InlineData("stopped")]
    public void Escape_refused_the_way_back_says_why_that_the_mode_stays_and_that_the_layer_closed(string state)
    {
        var commands = Open();
        Press(commands, Keys.L);
        Assert.Equal(new[] { "LSB" }, Asked());
        ModeOf(0, "LSB");   // the radio answered
        if (state == "stopped") StopTheQueue();
        else
        {
            SetRig("_TXMode", state == "transmitting" ? "LSB" : "CW");
            SetRig("_Transmit", true);
            Assert.Equal(state == "transmitting" ? "LSB" : "CW", _station.Rig.Mode);
        }

        string? said = SpokenAfter(() => Press(commands, Keys.Escape));

        string why = state == "stopped" ? Lexicon.Get("settings.mode_layer.stopped") : Lexicon.Get("settings.mode_layer.transmitting");
        Assert.Equal(Lexicon.Get("settings.mode_layer.not_restored", ("reason", why)), said);
        Assert.Contains("stays", said);
        Assert.Contains("closed", said);
        Assert.DoesNotContain("unchanged", said);
        Assert.Null(commands.LiveValueLayer);
        Assert.Equal(new[] { "LSB" }, Asked());
    }

    [Fact]
    public void Escape_while_transmitting_with_nothing_changed_says_only_that()
    {
        var commands = Open();
        SetRig("_Transmit", true);
        Assert.Equal(Lexicon.Get("settings.mode_layer.restored_nothing"), SpokenAfter(() => Press(commands, Keys.Escape)));
        Assert.Empty(Asked());
    }

    // ── The Slice menu's Mode rows, and Next and Previous Mode there ──

    /// <summary>
    /// Run one menu row on a private STA thread the (uninitialized) window
    /// answers to. No menu, no window. Returns what was said at the click, what
    /// was said by the time the menu would have closed, and whether the noise
    /// controller's answer was still held after the click.
    /// </summary>
    private (List<string> AtClick, List<string> After, int Held) FromMenu(Action<NativeMenuBar> row)
    {
        var main = _station.Main;
        var menu = (NativeMenuBar)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(NativeMenuBar));
        typeof(NativeMenuBar).GetField("_window", Any)!.SetValue(menu, main);
        string marker = "marker " + Guid.NewGuid().ToString("N");
        List<string> Since() => ScreenReaderOutput.RecentMessages.TakeWhile(m => m != marker).ToList();
        List<string> atClick = new(), after = new();
        int held = -1;
        Exception? failure = null;
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(dispatcher));
                typeof(System.Windows.Threading.DispatcherObject).GetField("_dispatcher", Any)!.SetValue(main, dispatcher);
                ScreenReaderOutput.Speak(marker, VerbosityLevel.Critical, true);
                row(menu);
                atClick = Since();
                held = (int)typeof(NoiseController).GetField("_modeAnswerHolds", Any)!.GetValue(main.Noise)!;
                var frame = new System.Windows.Threading.DispatcherFrame();
                _ = System.Threading.Tasks.Task.Delay(MenuModeSentence.AfterMenuCloseMs + 700)
                    .ContinueWith(_ => frame.Continue = false);
                System.Windows.Threading.Dispatcher.PushFrame(frame);
                after = Since();
                dispatcher.InvokeShutdown();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "the STA thread did not finish");
        if (failure != null) throw failure;
        return (atClick, after, held);
    }

    [Theory]
    [InlineData("row", "transmitting")]
    [InlineData("row", "stopped")]
    [InlineData("next", "transmitting")]
    [InlineData("next", "stopped")]
    [InlineData("previous", "transmitting")]
    public void A_mode_refused_from_the_menu_is_explained_after_it_closes_and_never_said_as_selected(string item, string reason)
    {
        if (reason == "stopped") StopTheQueue(); else SetRig("_Transmit", true);
        int before = _station.Main.ModeChoices;

        var (atClick, after, held) = FromMenu(menu =>
        {
            if (item == "row") menu.ChooseModeFromMenu("LSB");
            else menu.CycleModeFromMenu(item == "next" ? 1 : -1);
        });

        string why = reason == "stopped" ? Lexicon.Get("settings.mode_layer.stopped") : Lexicon.Get("settings.mode_layer.transmitting");
        Assert.DoesNotContain(why, atClick);          // the closing menu would cut it off
        Assert.Single(after, m => m == why);
        Assert.DoesNotContain(after, m => m.StartsWith(Lexicon.Get("settings.mode.selected", ("m", "LSB")), StringComparison.Ordinal));
        Assert.DoesNotContain("LSB", after);
        Assert.Equal(before, _station.Main.ModeChoices);
        Assert.Equal(0, held);                        // the noise answer is not kept waiting for a sentence that never comes
        Assert.Empty(Asked());
    }

    [Fact]
    public void A_mode_the_menu_did_ask_for_is_counted_and_said_after_it_closes()
    {
        int before = _station.Main.ModeChoices;
        string selected = Lexicon.Get("settings.mode.selected", ("m", "LSB"));
        var (atClick, after, held) = FromMenu(menu => menu.ChooseModeFromMenu("LSB"));
        Assert.DoesNotContain(selected, atClick);
        Assert.Contains(after, m => m.StartsWith(selected, StringComparison.Ordinal));
        Assert.Equal(before + 1, _station.Main.ModeChoices);
        Assert.Equal(1, held);
        Assert.Equal(new[] { "LSB" }, Asked());
    }

    [Fact]
    public void The_list_forwards_the_repeat_of_Enter_and_of_the_key_itself()
    {
        var commands = Open();
        LayerKeyList? list = null;
        KeyLayerHelp.PresentationSink = model => list = model.List;
        _presenting = true;
        try { Press(commands, Keys.H); }
        finally { _presenting = false; KeyLayerHelp.PresentationSink = null; }
        Assert.NotNull(list);
        list.Index = list.Rows.Select((row, index) => (row, index)).Single(x => x.row.Chord == Keys.L).index;
        list.Press(Keys.Return, isRepeat: true);
        Assert.Empty(Asked());
        list.Press(Keys.Return);
        Assert.Equal("LSB", Assert.Single(Asked()));
        list.Press(Keys.Oem6, isRepeat: true);
        Assert.Single(Asked());
        list.Press(Keys.Oem6);
        Assert.Equal(2, Asked().Count);
    }
}
